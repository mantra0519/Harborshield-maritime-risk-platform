from __future__ import annotations

import hashlib
import time
from collections import Counter
from dataclasses import dataclass

import httpx
import numpy as np

from harborshield_ml.config import PATHS, TRACK
from harborshield_ml.data.splits import split_by_vessel
from harborshield_ml.data.windows import WindowSet
from harborshield_ml.inject import INJECTORS
from harborshield_ml.labels import vessel_class

FLAG_BY_MID = {range(338, 339): "US", range(366, 370): "US", range(316, 317): "CA", range(345, 346): "MX"}


MOVEMENT_CASES = ("RouteDeviation", "TrackingGap", "BehaviouralAnomaly")


@dataclass
class ReplaySummary:
    vessels: int
    positions: int
    injected: dict[str, int]


@dataclass
class PlannedTrack:
    mmsi: int
    declared_type: str | None
    track: np.ndarray
    tampering: str | None
    offset_seconds: float


def plan(vessels: int = 40, anomaly_share: float = 0.25, seed: int = 11) -> list[PlannedTrack]:
    rng = np.random.default_rng(seed)
    test = load_replay_tracks()
    labelled = np.array([vessel_class(c) is not None for c in test.vessel_type])
    moving = test.tracks[:, :, 3].mean(axis=1) >= 1.0
    candidates = np.flatnonzero(labelled & moving)

    picks, seen = [], set()
    for i in rng.permutation(candidates):
        if test.mmsi[i] not in seen:
            picks.append(i)
            seen.add(test.mmsi[i])
        if len(picks) == vessels:
            break

    planned = []
    for i in picks:
        track = test.tracks[i].copy()
        tampering = None
        if rng.random() < anomaly_share:
            tampering = list(INJECTORS)[rng.integers(len(INJECTORS))]
            track = INJECTORS[tampering](track, rng)
        offset = rng.uniform(0, 3600)
        planned.append(PlannedTrack(int(test.mmsi[i]), vessel_class(test.vessel_type[i]), track, tampering, offset))
    return planned


def replay(api: str, api_key: str, vessels: int = 40, anomaly_share: float = 0.25, seed: int = 11) -> ReplaySummary:
    tracks = plan(vessels, anomaly_share, seed)
    anchor = int(time.time()) // 3600 * 3600
    bucket = TRACK.resample_minutes * 60
    positions = 0

    with httpx.Client(base_url=api, headers={"X-Api-Key": api_key}, timeout=15) as client:
        for planned in tracks:
            track = planned.track.copy()
            shift = anchor - track[-1, 0] - planned.offset_seconds
            track[:, 0] += shift // bucket * bucket
            vessel_id = _register(client, planned.mmsi, planned.declared_type)

            for t, lat, lon, sog, cog in track:
                key = hashlib.sha1(f"{anchor}:{planned.mmsi}:{int(t)}".encode()).hexdigest()
                response = _post(
                    client,
                    f"/api/vessels/{vessel_id}/positions",
                    headers={"Idempotency-Key": key},
                    json={
                        "latitude": round(float(lat), 6),
                        "longitude": round(float(lon), 6),
                        "speedKnots": round(float(sog), 2),
                        "headingDegrees": round(float(cog), 1),
                        "recordedAt": time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime(t)),
                    },
                )
                response.raise_for_status()
                positions += 1

    injected = Counter(p.tampering for p in tracks if p.tampering)
    return ReplaySummary(len(tracks), positions, dict(injected))


def evaluate_replay(api: str, api_key: str, vessels: int = 40, anomaly_share: float = 0.25, seed: int = 11) -> dict:
    truth = {p.mmsi: p.tampering for p in plan(vessels, anomaly_share, seed)}
    with httpx.Client(base_url=api, headers={"X-Api-Key": api_key}, timeout=30) as client:
        mmsi_by_id = {v["id"]: v.get("mmsi") for v in client.get("/api/vessels").raise_for_status().json()}
        cases = client.get("/api/risk-cases").raise_for_status().json()

    raised: dict[int, set[tuple[str, str]]] = {m: set() for m in truth}
    for case in cases:
        mmsi = mmsi_by_id.get(case["vesselId"])
        if mmsi in raised:
            raised[mmsi].add((case["source"], case["caseType"]))

    tampered = {m for m, kind in truth.items() if kind}
    clean = set(truth) - tampered
    flagged = {m for m, found in raised.items() if any(t in MOVEMENT_CASES for _, t in found)}

    detectors = sorted({d for found in raised.values() for d in found})
    return {
        "vessels": len(truth),
        "tampered": len(tampered),
        "clean": len(clean),
        "tampered_raised": len(flagged & tampered),
        "clean_flagged": len(flagged & clean),
        "recall_by_tampering": {
            kind: f"{sum(m in flagged for m, k in truth.items() if k == kind)}/{sum(k == kind for k in truth.values())}"
            for kind in sorted({k for k in truth.values() if k})
        },
        "by_detector": {
            f"{source}:{case_type}": {
                "on_tampered": sum((source, case_type) in raised[m] for m in tampered),
                "on_clean": sum((source, case_type) in raised[m] for m in clean),
            }
            for source, case_type in detectors
        },
    }


DEMO_TRACKS = PATHS.raw.parents[1] / "demo" / "replay_tracks.npz"


def load_replay_tracks() -> WindowSet:
    processed = PATHS.processed / "windows.npz"
    if processed.exists():
        windows = WindowSet.load(processed)
        return windows.subset(split_by_vessel(windows.mmsi) == "test")
    return WindowSet.load(DEMO_TRACKS)


def export_demo_tracks(vessels: int = 400, seed: int = 5) -> int:
    windows = WindowSet.load(PATHS.processed / "windows.npz")
    test = windows.subset(split_by_vessel(windows.mmsi) == "test")
    rng = np.random.default_rng(seed)
    labelled = np.array([vessel_class(c) is not None for c in test.vessel_type])
    moving = test.tracks[:, :, 3].mean(axis=1) >= 1.0
    chosen, seen = [], set()
    for i in rng.permutation(np.flatnonzero(labelled & moving)):
        if test.mmsi[i] not in seen:
            chosen.append(i)
            seen.add(test.mmsi[i])
        if len(chosen) == vessels:
            break
    DEMO_TRACKS.parent.mkdir(parents=True, exist_ok=True)
    test.subset(np.array(sorted(chosen))).save(DEMO_TRACKS)
    return len(chosen)


def _post(client: httpx.Client, url: str, headers: dict, json: dict, attempts: int = 6) -> httpx.Response:
    for attempt in range(attempts):
        response = client.post(url, headers=headers, json=json)
        if response.status_code != 429:
            return response
        time.sleep(float(response.headers.get("Retry-After", 2**attempt)))
    return response


def _register(client: httpx.Client, mmsi: int, declared: str | None) -> str:
    body = {
        "imoNumber": f"AIS{mmsi}",
        "name": f"MMSI {mmsi}",
        "flagCountry": _flag(mmsi),
        "declaredType": declared,
        "mmsi": mmsi,
    }
    response = client.post("/api/vessels", json=body, headers={"Idempotency-Key": f"register-{mmsi}"})
    if response.status_code == 409:
        listing = client.get("/api/vessels").json()
        return next(v["id"] for v in listing if v.get("mmsi") == mmsi)
    response.raise_for_status()
    return response.json()["id"]


def _flag(mmsi: int) -> str:
    mid = mmsi // 1_000_000
    return next((flag for r, flag in FLAG_BY_MID.items() if mid in r), str(mid))
