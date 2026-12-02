# HarborShield architecture

## 1. Problem framing

Port operators, insurers and charterers need to know when a vessel is behaving in a way that warrants a second look: switching its transponder off, broadcasting a false position, reporting a speed that does not match its movement, or claiming to be one kind of ship while moving like another. The raw signal is AIS: an unauthenticated broadcast that is noisy, incomplete and easy to spoof.

That turns into four concrete requirements:

| Requirement | Consequence for the design |
|---|---|
| Hard constraints (restricted areas, physically impossible jumps) must never be missed | Deterministic rules stay authoritative and run on every position |
| Softer behavioural patterns should be caught without hand-writing a rule for each | A learned anomaly model scores each track window |
| Analysts have a fixed alert budget | Model thresholds are set at a fixed false-alarm rate on validation data, not by eye |
| Ingestion is bursty and clients retry | Writes are idempotent; heavy work is asynchronous and survives crashes |

## 2. High-level design

```mermaid
flowchart LR
    subgraph clients[Clients]
        feeds[AIS feeds / partners]
        analyst[Analyst browser]
        agent[MCP client, e.g. Claude Desktop]
    end

    subgraph edge[Edge]
        caddy[Caddy: TLS, compression]
    end

    subgraph dotnet[.NET 10]
        api[Api: REST, chart UI, MCP endpoint]
        worker[Worker: queue consumers]
    end

    subgraph py[Python]
        ml[Track model service: FastAPI + ONNX Runtime]
    end

    pg[(PostgreSQL 16: PostGIS, pgvector)]
    vendor[Sanctions vendor]
    hooks[Customer webhooks]

    feeds -->|positions, Idempotency-Key| caddy
    analyst --> caddy
    agent -->|streamable HTTP| caddy
    caddy --> api
    api <--> pg
    worker <--> pg
    pg -. LISTEN/NOTIFY .-> worker
    worker -->|score track| ml
    api -->|model card, drift| ml
    worker --> vendor
    worker -->|HMAC-signed| hooks
```

Two deployables share one codebase (Domain → Application → Infrastructure), plus a separate Python service for models. That keeps the domain logic in one language while letting the ML side use the Python ecosystem it needs.

**Why a modular monolith, not microservices.** The write path (positions) and the read path (chart, cases) touch the same tables, and a single Postgres instance handles the expected load several times over. Splitting now would add network hops, distributed transactions and deployment overhead without solving a real bottleneck. The boundaries are already in place (each worker owns one queue, and the model sits behind an interface), so extraction is mechanical when load justifies it.

**Why Postgres as the queue.** Each piece of work is a row: an unprocessed position, an unscreened vessel, a pending webhook. Claiming with `FOR UPDATE SKIP LOCKED` inside a transaction gives at-least-once processing with no duplicate side effects, because the side effects (new cases, outbox rows) commit in the same transaction as the "processed" mark. A broker would add a second source of truth and a dual-write problem. Triggers issue `pg_notify` on insert, so workers wake in milliseconds instead of polling.

## 3. Low-level design

### 3.1 Position → risk case

```mermaid
sequenceDiagram
    autonumber
    participant C as Client
    participant A as Api
    participant DB as Postgres
    participant W as AnomalyDetectionWorker
    participant M as Track model

    C->>A: POST /api/vessels/{id}/positions (Idempotency-Key)
    A->>DB: INSERT idempotency_records (InProgress) [unique (client, key)]
    A->>DB: INSERT vessel_position_events
    DB-->>W: NOTIFY hs_positions
    A->>DB: UPDATE idempotency_records (Completed, response)
    A-->>C: 202 Accepted

    W->>DB: BEGIN, then SELECT ... FOR UPDATE SKIP LOCKED LIMIT 50
    loop each claimed position
        W->>DB: previous position for vessel
        W->>W: rules (zones, implied speed, gaps)
        W->>DB: first position per 5-min bucket, current voyage, up to 32
        opt window is full and this position opens a new bucket
            W->>M: POST /v1/tracks/score (timeout 2s, circuit breaker)
            M-->>W: score, threshold, top features, predicted type
        end
        W->>DB: skip if same case type opened for vessel in last 6h
        W->>DB: INSERT risk_cases + webhook_deliveries (outbox)
        W->>DB: UPDATE position SET processed_at
    end
    W->>DB: COMMIT
```

If the model call fails or the breaker is open, the worker continues with rules only and records the degraded call as a metric. A model outage never blocks ingestion or hides a rule-based finding.

### 3.2 Idempotency

| Situation | Response |
|---|---|
| First request with key K | Reserve `(client, K)` row as InProgress, run handler, store 2xx response |
| Retry with K after success | Replay stored status and body, `Idempotent-Replayed: true` |
| Retry with K while first is still running | `409 Conflict`, `Retry-After: 1` |
| K reused with a different body or path | `422 Unprocessable Entity` |
| Handler fails (non-2xx or exception) | Reservation deleted so the client can retry |

Keys are scoped to the authenticated client, so two customers can't collide or read each other's responses. Records expire after 24 hours and a janitor purges them.

### 3.3 Webhook delivery

Deliveries are written to `webhook_deliveries` in the same transaction as the event that caused them (transactional outbox). The worker claims due rows, posts them with `X-HarborShield-Signature = HMAC-SHA256(secret, "{timestamp}.{body}")` and `X-HarborShield-Timestamp`, and on failure schedules the next attempt at `15s × 2^(n-1)` with ±50% jitter, capped at one hour. After eight attempts a delivery is dead-lettered. `GET /api/webhook-deliveries?status=DeadLettered` lists them and `POST /api/webhook-deliveries/{id}/replay` re-queues one.

### 3.4 Data model (core tables)

```mermaid
erDiagram
    vessels ||--o{ vessel_position_events : reports
    vessels ||--o{ risk_cases : "subject of"
    risk_cases ||--o| risk_case_embeddings : "embedded as"
    webhook_endpoints ||--o{ webhook_deliveries : receives

    vessels {
        uuid Id PK
        text ImoNumber UK
        int Mmsi UK
        text DeclaredType
        timestamptz ScreenedAt
    }
    vessel_position_events {
        uuid Id PK
        uuid VesselId FK
        geography Position
        float SpeedKnots
        timestamptz RecordedAt
        timestamptz ProcessedAt
    }
    risk_cases {
        uuid Id PK
        uuid VesselId FK
        text CaseType
        text Severity
        text Source
        text ModelVersion
        text_arr Reasons
        text Status
    }
    risk_case_embeddings {
        uuid RiskCaseId PK
        vector Embedding
    }
    webhook_deliveries {
        uuid Id PK
        text Status
        int Attempts
        timestamptz NextAttemptAt
        jsonb PayloadJson
    }
    idempotency_records {
        uuid Id PK
        text ClientId
        text Key
        text RequestHash
        text Status
        timestamptz ExpiresAt
    }
```

Indexes that matter: GiST on `Position`; `(VesselId, RecordedAt)` for history lookups; a partial index on `webhook_deliveries(NextAttemptAt) WHERE Status = 'Pending'` so the due-work scan stays small as delivered rows pile up; unique `(ClientId, Key)` for idempotency.

### 3.5 Track model service

```mermaid
flowchart LR
    raw[NOAA AIS CSV, 23.8M rows] --> clean[clean: MMSI MID check, sentinel values, duplicates]
    clean --> rs[resample to 5 min]
    rs --> seg[split voyages at gaps over 2 h]
    seg --> win[32-point windows, at most 24 per vessel]
    win --> feat[17 track features]
    feat --> iso[IsolationForest]
    feat --> ae[Autoencoder, PyTorch]
    feat --> hgb[Gradient boosting]
    win --> gru[Bi-GRU, PyTorch]
    iso & ae & hgb & gru --> onnx[ONNX export + parity check]
    onnx --> api2[FastAPI + onnxruntime]
```

* **Serving builds the window the model was trained on.** Training floors timestamps to 5-minute buckets, keeps the first report in each, and splits voyages at gaps over 2 hours. The worker asks Postgres for the same thing (`DISTINCT ON (date_bin('5 minutes', ...))`, newest 32 buckets, cut at the last gap over 2 hours) and calls the model only when all 32 buckets exist and the current report opens a new one. Dense AIS (a report every few seconds) therefore costs one model call per vessel per 5 minutes, not one per report. Tracks with a gap over 2 hours are left to the gap rule until 32 new buckets accumulate. A test pins the service's bucketing to the training code.
* **One feature implementation.** `features.track_features` runs both in training and inside the service, so training and serving cannot compute features differently. The standardizer artifact records the feature list and refuses to load if the code's list changes.
* **Evaluation without labels.** There is no ground truth for "suspicious" in AIS, so evaluation injects four controlled kinds of tampering (position jump, dark gap, speed spoof, erratic course) into 10% of windows from held-out vessels, and measures detectors on recovering them. Splits are by vessel hash, so no vessel appears in two splits.
* **Thresholds from a budget.** Each detector's threshold is the 98th percentile of its scores on clean validation windows (a 2% false-alarm budget), and model selection uses validation PR-AUC. Test numbers are reported once.
* **Ship what you measured.** Metrics are computed by running the exported ONNX graphs, and the run records the maximum absolute difference between ONNX and framework outputs.
* **Serving footprint.** The service image contains numpy, onnxruntime and FastAPI: no PyTorch, no scikit-learn. It starts in about a second and fits in under 256 MB.
* **Drift.** The service keeps the last 2,000 scored feature vectors and computes a population stability index per feature against the training distribution (`/v1/drift`, also exported to Prometheus). A PSI above 0.25 marks a feature as drifting.

### 3.6 MCP server

The Api exposes `/mcp` (streamable HTTP, stateless, behind the same API-key auth and rate limits). Its tools are thin adapters over the Mediator queries and commands the REST API uses: `list_open_cases`, `get_case`, `get_vessel_track`, `score_vessel_track`, `explain_case` and `resolve_case`. Read-only tools are annotated as such, so a client can auto-approve them while still asking a human before `resolve_case`.

## 4. Decision records

| # | Decision | Alternatives | Why |
|---|---|---|---|
| 1 | Postgres-backed queues with SKIP LOCKED and NOTIFY | RabbitMQ, SQS | One source of truth, transactional side effects, no dual write; latency is in milliseconds |
| 2 | Rules plus model, not model only | Model only | Rules give guarantees and explanations for hard limits; the model covers patterns too costly to enumerate. The worker suppresses a model finding when a rule already explains the movement |
| 3 | ONNX for serving | Pickled scikit-learn, TorchServe | Language-neutral, small runtime, no arbitrary code on load, and the same file is evaluated and served |
| 4 | Thresholds at a fixed false-alarm rate | Maximise F1 | Alert fatigue is the real constraint for analysts; F1-optimal thresholds drift with prevalence |
| 5 | Coalesce same-type cases per vessel for 6 hours | Open a case per position | A vessel inside a zone reports every few minutes; one notice per episode is what an analyst wants |
| 6 | Per-client API keys, token-bucket limits per client | Per-IP limits | Clients behind NAT share IPs; fairness should follow the customer, not the network |
| 7 | Separate Python model service | Run models inside .NET via ONNX Runtime | Keeps feature code in one place (Python) and lets the model iterate and deploy independently; the circuit breaker contains its failures |

## 5. Failure modes

| Failure | Behaviour |
|---|---|
| Model service down or slow | 2 s timeout and circuit breaker; rules-only scoring continues; `harborshield.model.calls{outcome="degraded"}` rises |
| Worker crashes mid-batch | Transaction rolls back; rows are unlocked and claimed again; no partial cases |
| Two worker replicas | SKIP LOCKED gives disjoint batches |
| Sanctions vendor flapping | Retry with backoff, circuit breaker, per-vessel transaction; vessel stays unscreened and is retried |
| Customer endpoint down for hours | Exponential backoff up to 1 h, dead-letter after 8 attempts, manual replay |
| Client retries a POST | Idempotent replay; no duplicate positions |
| Notification connection drops | Listener reconnects with backoff; workers fall back to a 30 s poll |
| API container restarts (deploy, crash) | Caddy holds and retries requests for up to 20 s and probes `/alive` every 5 s; a restart test returned 30 of 30 requests with 200 and none over 1 s |
| Deploy produces an unhealthy API | `deploy.sh` polls `/health` through Caddy for 150 s, then redeploys the previous image tag and fails the pipeline |
| Base image or apt repository retired | `images` builds every Dockerfile on each PR, so the break shows up before merge; Dependabot proposes base image updates weekly |

## 6. Delivery pipeline

```mermaid
flowchart LR
    pr[Pull request] --> dotnet[.NET format, build, unit tests]
    pr --> integ[Integration tests on Testcontainers Postgres]
    pr --> ml[ML ruff and pytest]
    pr --> cfg[Compose config and shellcheck]
    pr --> images[Build api, worker, ml, postgres images]
    dotnet & integ & ml & cfg & images --> gate{CI passed}
    gate -->|required check| merge[Merge to main]
    merge --> push[Same pipeline, images pushed to GHCR by commit sha]
    push --> promote[Retag the tested sha as latest]
    push --> deploy[Deploy job, production environment]
    deploy --> ec2[EC2 via SSM: pull sha images, compose up, health check, roll back on failure]
```

* `main` is protected by a ruleset that requires the single `CI passed` check. That job depends on every other job and fails unless all of them succeeded, so adding a job never needs a settings change, and a skipped or cancelled job cannot let a merge through.
* Pull requests build every image without pushing it. A Dockerfile that no longer builds fails the PR, not the deploy.
* Image builds run in parallel with the tests instead of after them, so a run takes as long as its slowest job rather than the sum of tests and builds. On `main` images are pushed only under the commit SHA; `latest` is moved to that SHA by a registry-side retag after `CI passed`, so a failing commit can never become `latest`.
* The server never builds. It pulls the images tagged with the commit SHA that passed CI, so production runs exactly what was tested, and a t3.small does not have to compile .NET.
* Deploy runs only when the `AWS_DEPLOY_ROLE_ARN` repository variable is set, behind the `production` environment, and one at a time. The job assumes an IAM role through GitHub OIDC and runs the deploy with SSM Run Command, so no AWS keys or SSH keys are stored and the host has no port 22 open (see [AWS](aws.md)). `scripts/deploy.sh` records the last good SHA and rolls back to it if the API does not report healthy.
* Rollback is image-only. The Worker applies EF migrations at startup, so a migration that is not backward compatible would survive a rollback. Migrations have to stay additive (expand, then contract in a later release).
