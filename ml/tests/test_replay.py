import httpx
import pytest

from harborshield_ml import replay


def test_plan_is_deterministic_per_seed():
    first = replay.plan(vessels=20, seed=3)
    second = replay.plan(vessels=20, seed=3)
    assert [p.mmsi for p in first] == [p.mmsi for p in second]
    assert [p.tampering for p in first] == [p.tampering for p in second]
    assert len({p.mmsi for p in first}) == 20


def test_evaluate_counts_tampered_and_clean_vessels(monkeypatch: pytest.MonkeyPatch):
    planned = replay.plan(vessels=20, seed=3)
    tampered = [p for p in planned if p.tampering]
    clean = [p for p in planned if not p.tampering]
    assert tampered and len(clean) >= 2

    vessels = [{"id": f"v{p.mmsi}", "mmsi": p.mmsi} for p in planned]
    cases = [
        {"vesselId": f"v{tampered[0].mmsi}", "source": "Model", "caseType": "BehaviouralAnomaly"},
        {"vesselId": f"v{clean[0].mmsi}", "source": "Rule", "caseType": "RouteDeviation"},
        {"vesselId": f"v{clean[1].mmsi}", "source": "Model", "caseType": "IdentityMismatch"},
    ]

    def handler(request: httpx.Request) -> httpx.Response:
        return httpx.Response(200, json=vessels if request.url.path == "/api/vessels" else cases)

    real_client = httpx.Client
    monkeypatch.setattr(replay.httpx, "Client", lambda **kw: real_client(transport=httpx.MockTransport(handler), **kw))

    result = replay.evaluate_replay("http://api", "key", vessels=20, seed=3)

    assert result["tampered_raised"] == 1
    assert result["clean_flagged"] == 1
    assert result["by_detector"]["Model:IdentityMismatch"] == {"on_tampered": 0, "on_clean": 1}
