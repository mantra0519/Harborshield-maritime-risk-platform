from __future__ import annotations

import json
import os
import time
from contextlib import asynccontextmanager
from pathlib import Path

from fastapi import FastAPI, HTTPException, Request, Response
from fastapi.responses import FileResponse
from prometheus_client import CONTENT_TYPE_LATEST, Counter, Gauge, Histogram, generate_latest

from harborshield_ml.serving.model import TrackModel
from harborshield_ml.serving.schemas import DriftReport, ScoreRequest, ScoreResponse

ARTIFACTS = Path(os.getenv("HSML_ARTIFACTS", Path(__file__).resolve().parents[3] / "artifacts"))
REPORTS = Path(os.getenv("HSML_REPORTS", Path(__file__).resolve().parents[3] / "reports"))

REQUESTS = Counter("hsml_score_requests_total", "Scoring requests", ["outcome"])
LATENCY = Histogram(
    "hsml_score_latency_seconds", "Scoring latency", buckets=(0.001, 0.0025, 0.005, 0.01, 0.025, 0.05, 0.1, 0.25)
)
ANOMALIES = Counter("hsml_anomalies_total", "Tracks scored above threshold")
DRIFT = Gauge("hsml_feature_psi", "Population stability index vs training data", ["feature"])
MODEL_INFO = Gauge("hsml_model_info", "Loaded model", ["version", "anomaly_model"])


@asynccontextmanager
async def lifespan(app: FastAPI):
    model = TrackModel(ARTIFACTS)
    app.state.model = model
    MODEL_INFO.labels(model.version, model.anomaly_kind).set(1)
    yield


app = FastAPI(title="HarborShield track model", version="1.0", lifespan=lifespan)


@app.middleware("http")
async def timing(request: Request, call_next):
    started = time.perf_counter()
    response = await call_next(request)
    response.headers["Server-Timing"] = f"app;dur={(time.perf_counter() - started) * 1000:.1f}"
    return response


@app.post("/v1/tracks/score", response_model=ScoreResponse)
def score(request: ScoreRequest) -> ScoreResponse:
    model: TrackModel = app.state.model
    with LATENCY.time():
        try:
            result = model.score(request)
        except ValueError as exc:
            REQUESTS.labels("rejected").inc()
            raise HTTPException(status_code=422, detail=str(exc)) from exc
    REQUESTS.labels("ok").inc()
    if result.is_anomalous:
        ANOMALIES.inc()
    return result


@app.get("/v1/drift", response_model=DriftReport)
def drift() -> DriftReport:
    report: DriftReport = app.state.model.drift()
    for row in report.features:
        DRIFT.labels(row.feature).set(row.psi)
    return report


@app.get("/v1/model")
def model_card() -> dict:
    model: TrackModel = app.state.model
    metrics_path = REPORTS / "metrics.json"
    return {
        "version": model.version,
        "anomaly_model": model.anomaly_kind,
        "threshold": model.threshold,
        "vessel_type_model": model.manifest["vessel_type"]["model"],
        "classes": model.classes,
        "metrics": json.loads(metrics_path.read_text()) if metrics_path.exists() else None,
    }


@app.get("/v1/reports/figures/{name}")
def figure(name: str) -> FileResponse:
    path = (REPORTS / "figures" / name).resolve()
    if path.parent != (REPORTS / "figures").resolve() or not path.is_file() or path.suffix != ".png":
        raise HTTPException(status_code=404)
    return FileResponse(path, media_type="image/png", headers={"Cache-Control": "public, max-age=3600"})


@app.get("/healthz")
def healthz() -> dict:
    return {"status": "ok"}


@app.get("/metrics")
def metrics() -> Response:
    return Response(generate_latest(), media_type=CONTENT_TYPE_LATEST)
