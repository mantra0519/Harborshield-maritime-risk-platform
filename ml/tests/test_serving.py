from datetime import UTC, datetime, timedelta
from pathlib import Path

import pytest
from fastapi.testclient import TestClient

ARTIFACTS = Path(__file__).resolve().parents[1] / "artifacts" / "manifest.json"
pytestmark = pytest.mark.skipif(not ARTIFACTS.exists(), reason="trained artifacts not present")


def payload(n=32, sog=12.0, jump_at=None):
    start = datetime(2026, 1, 1, tzinfo=UTC)
    points = []
    for i in range(n):
        lon = -90 + i * 0.0115
        if jump_at is not None and i >= jump_at:
            lon += 0.6
        points.append(
            {
                "timestamp": (start + timedelta(minutes=5 * i)).isoformat(),
                "latitude": 29.0,
                "longitude": lon,
                "speed_knots": sog,
                "course_degrees": 90.0,
            }
        )
    return {"vessel_ref": "367000001", "declared_type": "cargo", "points": points}


@pytest.fixture(scope="module")
def client():
    from harborshield_ml.serving.app import app

    with TestClient(app) as c:
        yield c


def test_normal_track_scores_below_jump(client):
    normal = client.post("/v1/tracks/score", json=payload()).json()
    jumped = client.post("/v1/tracks/score", json=payload(jump_at=20)).json()
    assert jumped["anomaly_score"] > normal["anomaly_score"]
    assert jumped["is_anomalous"]
    assert len(jumped["top_features"]) == 5
    assert normal["points_used"] == 32


def test_vessel_type_only_when_underway(client):
    assert client.post("/v1/tracks/score", json=payload()).json()["predicted_type"] is not None
    assert client.post("/v1/tracks/score", json=payload(sog=0.0)).json()["predicted_type"] is None


def test_short_windows_are_rejected_not_scored(client):
    response = client.post("/v1/tracks/score", json=payload(n=12))
    assert response.status_code == 422
    assert "full windows" in response.json()["detail"]


def test_validation_rejects_bad_points(client):
    bad = payload()
    bad["points"][0]["latitude"] = 123
    assert client.post("/v1/tracks/score", json=bad).status_code == 422


def test_ops_endpoints(client):
    assert client.get("/healthz").json() == {"status": "ok"}
    assert "hsml_score_requests_total" in client.get("/metrics").text
    assert client.get("/v1/drift").json()["status"] == "insufficient_data"
    assert client.get("/v1/reports/figures/../manifest.json").status_code == 404


def test_serving_buckets_match_training_resample():
    pd = pytest.importorskip("pandas")
    from harborshield_ml.data.clean import resample
    from harborshield_ml.serving.model import _to_track
    from harborshield_ml.serving.schemas import ScoreRequest

    start = datetime(2026, 1, 1, 0, 3, 17, tzinfo=UTC)
    stamps = [start + timedelta(seconds=37 * i) for i in range(300)]
    points = [
        {
            "timestamp": t.isoformat(),
            "latitude": 29.0 + i * 1e-4,
            "longitude": -90.0,
            "speed_knots": 10.0,
            "course_degrees": 0.0,
        }
        for i, t in enumerate(stamps)
    ]
    served = _to_track(ScoreRequest(vessel_ref="1", declared_type=None, points=points))

    frame = pd.DataFrame({"mmsi": 1, "ts": pd.to_datetime(stamps, utc=True), "lat": [p["latitude"] for p in points]})
    trained = resample(frame, 5).tail(32)

    assert len(served) == 32
    assert served[:, 1].tolist() == trained["lat"].tolist()
