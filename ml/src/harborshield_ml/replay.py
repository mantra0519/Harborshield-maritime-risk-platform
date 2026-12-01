from __future__ import annotations

import hashlib
import time
from dataclasses import dataclass

import httpx
import numpy as np

from harborshield_ml.config import PATHS, TRACK
from harborshield_ml.data.splits import split_by_vessel
from harborshield_ml.data.windows import WindowSet
from harborshield_ml.inject import INJECTORS
from harborshield_ml.labels import vessel_class

FLAG_BY_MID = {range(338, 339): "US", range(366, 370): "US", range(316, 317): "CA", range(345, 346): "MX"}


@dataclass
class ReplaySummary:
    vessels: int
    positions: int
    injected: dict[str, int]


def replay(api: str, api_key: str, vessels: int = 40, anomaly_share: float = 0.25, seed: int = 11) -> ReplaySummary:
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

    injected: dict[str, int] = {}
    positions = 0
    anchor = int(time.time()) // 3600 * 3600
    bucket = TRACK.resample_minutes * 60
    headers = {"X-Api-Key": api_key}

    with httpx.Client(base_url=api, headers=headers, timeout=15) as client:
        for i in picks:
            mmsi = int(test.mmsi[i])
            track = test.tracks[i].copy()
            if rng.random() < anomaly_share:
                kind = list(INJECTORS)[rng.integers(len(INJECTORS))]
                track = INJECTORS[kind](track, rng)
                injected[kind] = injected.get(kind, 0) + 1

            shift = anchor - track[-1, 0] - rng.uniform(0, 3600)
            track[:, 0] += shift // bucket * bucket
            vessel_id = _register(client, mmsi, vessel_class(test.vessel_type[i]))

            for t, lat, lon, sog, cog in track:
                key = hashlib.sha1(f"{anchor}:{mmsi}:{int(t)}".encode()).hexdigest()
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

    return ReplaySummary(len(picks), positions, injected)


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
