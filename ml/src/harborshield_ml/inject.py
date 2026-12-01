from __future__ import annotations

from dataclasses import dataclass

import numpy as np

ANOMALY_TYPES = ("position_jump", "dark_gap", "speed_spoof", "erratic_course")
KM_PER_DEG_LAT = 111.0


@dataclass
class InjectedSet:
    tracks: np.ndarray
    is_anomaly: np.ndarray
    anomaly_type: np.ndarray


def _position_jump(track: np.ndarray, rng: np.random.Generator) -> np.ndarray:
    k = rng.integers(len(track) // 3, len(track) - 1)
    distance_km = rng.uniform(8, 60)
    bearing = rng.uniform(0, 2 * np.pi)
    lat0 = np.radians(track[k, 1])
    track[k:, 1] += distance_km * np.cos(bearing) / KM_PER_DEG_LAT
    track[k:, 2] += distance_km * np.sin(bearing) / (KM_PER_DEG_LAT * max(np.cos(lat0), 0.1))
    return track


def _dark_gap(track: np.ndarray, rng: np.random.Generator) -> np.ndarray:
    k = rng.integers(len(track) // 4, len(track) - 2)
    track[k:, 0] += rng.uniform(1.5, 8.0) * 3600
    return track


def _speed_spoof(track: np.ndarray, rng: np.random.Generator) -> np.ndarray:
    k = rng.integers(0, len(track) // 2)
    span = rng.integers(len(track) // 3, len(track) - k + 1)
    sl = slice(k, k + span)
    if np.median(track[:, 3]) > 3:
        track[sl, 3] = rng.uniform(0.0, 0.8, size=track[sl, 3].shape)
    else:
        track[sl, 3] = rng.uniform(14, 22, size=track[sl, 3].shape)
    return track


def _erratic_course(track: np.ndarray, rng: np.random.Generator) -> np.ndarray:
    k = rng.integers(0, len(track) // 2)
    span = rng.integers(len(track) // 3, len(track) - k + 1)
    sl = slice(k, k + span)
    n = track[sl].shape[0]
    offsets_km = rng.normal(0, rng.uniform(0.6, 2.0), size=(n, 2))
    track[sl, 1] += offsets_km[:, 0] / KM_PER_DEG_LAT
    track[sl, 2] += offsets_km[:, 1] / (KM_PER_DEG_LAT * np.maximum(np.cos(np.radians(track[sl, 1])), 0.1))
    track[sl, 4] = (track[sl, 4] + rng.uniform(-120, 120, size=n)) % 360
    return track


INJECTORS = {
    "position_jump": _position_jump,
    "dark_gap": _dark_gap,
    "speed_spoof": _speed_spoof,
    "erratic_course": _erratic_course,
}


def inject(tracks: np.ndarray, rate: float, seed: int) -> InjectedSet:
    rng = np.random.default_rng(seed)
    out = tracks.copy()
    is_anomaly = rng.random(len(tracks)) < rate
    kinds = np.full(len(tracks), "none", dtype=object)
    for i in np.flatnonzero(is_anomaly):
        kind = ANOMALY_TYPES[rng.integers(len(ANOMALY_TYPES))]
        out[i] = INJECTORS[kind](out[i].copy(), rng)
        kinds[i] = kind
    return InjectedSet(out, is_anomaly, kinds)
