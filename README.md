# HarborShield

Detects suspicious ship movement in real AIS data with hard rules and a trained model, and measures how well it does.

[![CI/CD](https://github.com/mantra0519/Harborshield-maritime-risk-platform/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/mantra0519/Harborshield-maritime-risk-platform/actions/workflows/ci.yml)

![The chart: replayed vessels, restricted areas and open notices](docs/images/chart.png)

**Live:** https://3-150-185-175.sslip.io/ · [API docs](https://3-150-185-175.sslip.io/scalar) · [model report](https://3-150-185-175.sslip.io/Model)

## At a glance

* **What it does.** Ships report their position over AIS, an unauthenticated radio broadcast that is easy to switch off or fake. HarborShield ingests those reports through an idempotent API, scores every vessel with physical rules and a PyTorch model served from ONNX, and opens a case with the evidence when the movement looks wrong. An MCP endpoint lets an AI assistant investigate cases with the same permissions as the API.
* **How well.** On held-out vessels, rules alone catch 67% of injected tampering; rules plus the model catch 92% at a 3% false-alarm rate. End to end through the running system, 13 of 15 tampered vessels raised a case and 6 of 45 clean vessels were flagged.
* **How it is built.** A .NET 10 API and workers on Postgres (queues, transactional outbox, idempotency), a Python model service, Docker Compose behind Caddy on one EC2 host defined in CloudFormation (see [AWS](docs/aws.md)), and a CI pipeline that blocks merges on any failing job and deploys through SSM.
* **What broke.** Six bugs found while building and running it, what exposed each one, and what changed. See [What went wrong](#what-went-wrong-and-what-it-changed).

## How it works

```mermaid
flowchart LR
    subgraph ingest ["Ingest"]
        direction TB
        ais["AIS position report"] --> api["API, idempotent POST"]
        api --> db[("Postgres queue")]
    end
    subgraph score ["Score"]
        direction LR
        worker["Worker"] --> rules["Rules<br/>gaps, speed, zones"]
        worker --> model["Track model<br/>32 five-minute fixes"]
    end
    subgraph act ["Act"]
        direction TB
        case["Case with evidence"] --> out["Chart UI<br/>Signed webhooks<br/>MCP tools"]
    end
    ingest -->|"pg_notify"| score
    score --> act
```

Every position report is checked by rules (a tracking gap, a speed the positions cannot explain, entering a restricted area) and, once the vessel has 32 five-minute fixes in its current voyage, by the track model. Either one can open a case. A case records who raised it, the score against the threshold and the features that moved it, so an analyst can see why without trusting a black box.

![A case raised by the model: score against threshold, the features behind it, and the track](docs/images/case.png)

*A case raised by the model on a vessel whose course was tampered with in the replay. The bars are the features that contributed most to the score; the track shows the erratic section.*

## Problem

AIS is the only near-real-time picture of who is where at sea, and it is an unauthenticated radio broadcast. Ships switch transponders off, report positions they are not at, report speeds that do not match their movement, and declare themselves as one type of vessel while operating as another.

Hand-written rules catch the physically impossible cases well. They miss anything subtler, and every new pattern means another rule. A learned model generalises better but gives no hard guarantees and is harder to explain. The aim was a system that uses both, measured honestly on real traffic, within a fixed alert budget an analyst team could live with.

## Approach

1. **Data.** Three days of US coastal AIS from NOAA MarineCadastre: 23.8M raw reports from about 19,000 vessels. The pipeline validates MMSIs against the ITU country-code range, drops "not available" sentinel values (speed 102.3, course 360, heading 511), removes duplicate reports, resamples to 5-minute fixes, splits voyages at gaps over 2 hours, and cuts 32-point windows (at most 24 per vessel, so busy ferries don't dominate). Result: 266,553 windows from 15,955 vessels. A data contract fails the build if timestamp units, ordering or coordinate ranges are wrong. It exists because a pandas upgrade once changed the internal time unit and silently broke every time feature (see *What went wrong* below).
2. **Features.** 17 track features (speed statistics, turn rates, gaps, path straightness, implied-versus-reported speed, radius of gyration), implemented once and imported by both training and serving.
3. **Evaluation without labels.** There is no labelled "suspicious" set for AIS, so held-out vessels get four kinds of controlled tampering injected into 10% of their windows: position jumps, dark gaps, speed spoofing and erratic course. Splits are by vessel hash, so no vessel appears in two splits. Thresholds are set on the validation split at a **2% false-alarm budget**. Test numbers are reported once.
4. **Models.** Anomaly detection compares the existing rules, an IsolationForest and a PyTorch autoencoder. Vessel type from movement alone compares gradient boosting on features against a bidirectional GRU on raw sequences. Selection is automatic on validation metrics.
5. **Shipping.** Every model is exported to ONNX and evaluated *from the exported file*, with a recorded parity check against the framework output (max difference 5e-6). The serving container has onnxruntime, numpy and FastAPI only.

```mermaid
flowchart LR
    subgraph data ["Data"]
        direction TB
        raw["NOAA AIS, 23.8M reports"] --> clean["Clean: MMSI, sentinels,<br/>duplicates"]
        clean --> win["5-minute fixes, voyages,<br/>266,553 windows"]
    end
    subgraph models ["Models"]
        direction TB
        feat["17 track features"] --> train["Autoencoder,<br/>IsolationForest,<br/>boosting, bi-GRU"]
        train --> onnx["ONNX export<br/>+ parity check"]
    end
    subgraph use ["Measure and serve"]
        direction TB
        inject["Inject tampering<br/>into held-out vessels"] --> eval["Score at a 2%<br/>false-alarm budget"]
        eval ~~~ serve["Serve with FastAPI<br/>+ onnxruntime"]
    end
    data --> models
    models --> use
```

## Results (held-out vessels)

| Detector | Precision | Recall | False alarms | Jump | Dark gap | Speed spoof | Erratic |
|---|---|---|---|---|---|---|---|
| Rules (original system) | 0.81 | 0.67 | 1.8% | 1.00 | 0.63 | 0.07 | 0.99 |
| IsolationForest | 0.81 | 0.76 | 2.0% | 0.99 | 0.15 | 0.96 | 0.96 |
| Autoencoder (shipped) | 0.82 | 0.78 | 1.9% | 0.94 | 0.19 | 1.00 | 0.99 |
| **Rules + autoencoder (production)** | 0.78 | **0.92** | 3.0% | 1.00 | 0.68 | 1.00 | 1.00 |

<p>
  <img src="ml/reports/figures/anomaly_pr_curves.png" width="49%" alt="Precision-recall curves on held-out vessels" />
  <img src="ml/reports/figures/anomaly_recall_by_type.png" width="49%" alt="Recall by tampering type for rules, IsolationForest and autoencoder" />
</p>

The two are complementary. Rules are near-perfect on jumps and long gaps and blind to speed spoofing; the model is the reverse. Running both lifts recall from 0.67 to 0.92 for 1.2 extra points of false alarms. Neither is good at *short* dark gaps (under the 4-hour rule threshold); that is the next thing to work on.

| Vessel type from movement | Macro F1 | Vessel-level F1 | Accuracy when confidence ≥ 0.8 |
|---|---|---|---|
| Gradient boosting, 17 features (shipped) | 0.64 | 0.66 | 0.91 on 43% of windows |
| Bi-GRU on raw sequence | 0.60 | 0.65 | 0.94 on 25% of windows |

<img src="ml/reports/figures/vessel_type_confusion.png" width="49%" align="right" alt="Confusion matrix for vessel type from movement" />

The simpler model won. Cargo ships and tankers are the main confusion; they genuinely move alike, which is why identity-mismatch notices are only raised above 80% confidence and only while a vessel is underway.

The same tables, figures and live drift are served by the running system on the `/Model` page ([screenshot](docs/images/model.png)), and the full metric file is in [`ml/reports`](ml/reports).

<br clear="right" />

### End to end through the running system

The offline numbers score windows. This scores vessels after the whole path: API, queue, worker, rules, model service and case coalescing. 60 held-out vessels were replayed, 15 of them with one injected tampering, and every open case was compared with what was injected (`hsml replay-eval`).

| Raised a case | Tampered vessels (15) | Clean vessels (45) |
|---|---|---|
| Any movement case | **13** (87%) | **6** (13%) |
| Rule: speed mismatch | 8 | 3 |
| Rule: tracking gap | 4 | 0 |
| Model: behavioural anomaly | 7 | 3 |

By tampering type: position jump 2/2, erratic course 3/3, speed spoof 4/4, dark gap 4/6. The two misses are short dark gaps, the same weakness as offline. The clean-vessel rate is per vessel across 32 reports, so it is higher than the 2% per-window budget. 60 vessels is a small sample, so read these as a sanity check of the deployed path rather than a second benchmark. Two identity-mismatch cases on clean vessels are not counted, because the replay has no ground truth for vessel type.

### What went wrong, and what it changed

* **Time units.** The first training run used timestamps that pandas 3 stores in microseconds, while my conversion assumed nanoseconds, so every duration in training was 1,000× too small. Serving computed real seconds. The rules looked like they had a 15% false-alarm rate on real traffic, which is what gave it away. The fix was a unit-safe conversion, a regression test for every pandas time unit, and the data contract above.
* **Short windows.** In the first end-to-end replay the model flagged 59% of tracks. Vessels with fewer than 32 positions produced shorter windows than anything in training, and window duration became the top "anomalous" feature. The model is now only called on full windows, and the service rejects anything shorter instead of scoring it.
* **Serving windows were not training windows.** The worker sent a vessel's last 32 raw reports; the model was trained on 32 five-minute buckets. With the replay's irregular spacing, 21 of 60 scoring calls (35%) were rejected and silently fell back to rules, and with real AIS (a report every few seconds) almost every call would have been. The worker now asks Postgres for one report per 5-minute bucket within the current voyage, the service keeps the first report per bucket as training does, and a test checks the two agree. After the fix: 54 of 54 calls scored, 0 fallbacks; the 6 vessels not scored are the 6 with an injected dark gap, which the gap rule handles.
* **A lock made ingestion wait on a slow vendor.** Some position POSTs took 5 to 12 seconds. The sanctions worker held `FOR UPDATE` on a newly registered vessel while calling the vendor, and every position insert for that vessel needs a `FOR KEY SHARE` lock for its foreign key, which `FOR UPDATE` blocks. Claiming with `FOR NO KEY UPDATE` removed the wait: the 60-vessel replay went from 73 s to 17 s with no request over 1 s.
* **A red pipeline got merged.** The upgrade PR was merged while CI was failing, because `main` had no required checks. The failure itself came from the Postgres image: `postgis/postgis:16-3.4` is built on Debian bullseye, whose repositories were retired after it reached end of life, so `apt-get update` broke a build that had passed in July. The image now starts from `postgres:16-bookworm`, every Dockerfile is built on each PR, and `main` requires a single aggregate `CI passed` check (see [delivery pipeline](docs/architecture.md#6-delivery-pipeline)).
* **Health checks only existed in Development.** The Aspire defaults mapped `/health` and `/alive` only in Development, while Caddy actively probes `/alive` in production. A 404 there makes Caddy mark the API as down and answer every request with 503. The endpoints are now always mapped, and Caddy keeps them off the public internet.

## Architecture

Detail, sequence diagrams, failure modes and decision records: **[docs/architecture.md](docs/architecture.md)**.

```mermaid
flowchart TB
    client["Users, API clients,<br/>AI assistants"] --> caddy["Caddy: TLS, retries"]
    caddy --> api["API: REST, chart UI, /mcp"]
    api <--> pg[("PostgreSQL 16<br/>PostGIS, pgvector")]
    pg -->|"NOTIFY"| worker["Worker: queue consumers"]
    api --> llm["Local LLM<br/>Qwen 0.5B, bge-small"]
    worker --> llm
    worker -->|"2 s timeout,<br/>circuit breaker"| ml["Track model service<br/>FastAPI + onnxruntime"]
    worker --> vendor["Sanctions vendor"]
    worker --> hooks["Customer webhooks"]
```

* **Queues in Postgres.** Workers claim rows with `FOR UPDATE SKIP LOCKED` inside a transaction, so a crash rolls back cleanly and replicas never collide. Insert triggers send `pg_notify`, so work starts in milliseconds without polling.
* **Transactional outbox** for webhooks, with HMAC-SHA256 signatures over `timestamp.body`, exponential backoff with jitter, dead-lettering after 8 attempts, and a replay endpoint.
* **Idempotency** keyed per API client, with request hashing (`422` when a key is reused with a different body), in-flight detection (`409` + `Retry-After`), and 24-hour expiry.
* **Graceful degradation.** The model call has a 2-second timeout and a circuit breaker. If it fails, rules keep running and a `degraded` metric increments.
* **Case coalescing.** One notice per vessel per case type per 6 hours, instead of one per position report.
* **Provenance.** Every case records whether a rule, the model, the sanctions vendor or an analyst raised it, plus the model version.
* **Observability.** OpenTelemetry traces and metrics (`harborshield.*` meter), Prometheus metrics and per-feature population stability index on the model service, and correlation IDs in every log line.

## Using it from an AI assistant (MCP)

`/mcp` is a streamable-HTTP MCP server with tools `list_open_cases`, `get_case`, `get_vessel_track`, `score_vessel_track`, `explain_case` and `resolve_case`. They are thin adapters over the same Mediator handlers as the REST API, so the assistant gets the same validation, auth and rate limits.

```json
{
  "mcpServers": {
    "harborshield": {
      "type": "http",
      "url": "http://localhost:8080/mcp",
      "headers": { "X-Api-Key": "<your key>" }
    }
  }
}
```

## Running locally

```bash
cp .env.example .env
```
```bash
./scripts/download-models.sh
```
```bash
docker compose up -d --build
```

The UI is at http://localhost (through Caddy). To load real tracks (a sample of 400 held-out vessels ships with the repo):

```bash
docker compose exec ml hsml replay --api http://api:8080 --vessels 60
```

Then score what the system raised against what was injected:

```bash
docker compose exec ml hsml replay-eval --api http://api:8080 --vessels 60
```

Reproducing the models (downloads about 900 MB of NOAA data):

```bash
cd ml && mkdir -p data/raw && for d in 01 02 03; do curl -fLo data/raw/AIS_2023_01_$d.zip https://coast.noaa.gov/htdata/CMSP/AISDataHandler/2023/AIS_2023_01_$d.zip; done
```
```bash
uv run hsml dataset && uv run hsml train --track
```

Training takes about 5 minutes on 4 CPU cores. MLflow runs are written to `ml/mlruns`.

## Tests

```bash
dotnet test HarborShield/HarborShield.UnitTests
```
```bash
cd ml && uv run pytest -q
```

Integration tests use Testcontainers (a real Postgres with PostGIS and pgvector per run) and WireMock for the sanctions vendor; CI runs them on every push.

## Stack

.NET 10 (ASP.NET Core, EF Core, Mediator, FluentValidation, Polly, OpenTelemetry, Serilog, ModelContextProtocol SDK) · PostgreSQL 16 with PostGIS and pgvector · Python 3.12 (pandas, NumPy, scikit-learn, PyTorch, ONNX Runtime, FastAPI, MLflow, uv, ruff, pytest) · LLamaSharp with Qwen2.5-0.5B and bge-small for case narratives · D3 for the chart · Docker Compose, Caddy, GitHub Actions publishing images to GHCR · AWS EC2.

## Limitations

* The injected tampering is a proxy for real deception. It measures sensitivity to known patterns, not discovery of new ones.
* Three days of US waters is a narrow slice. Seasonal and regional behaviour (for example fishing seasons) is not represented, and the drift monitor is there to show when that matters.
* Case narratives come from a 0.5B model on CPU, take 15 to 20 seconds, and are not reliable. In a local test the narrative stated the wrong severity. They are a convenience for the analyst, never an input to scoring, and the evidence above them on the case page is what counts.
* Restricted areas marked *simulated* are fictional, and the sanctions vendor is a stub that fails on purpose to exercise the resilience path.
