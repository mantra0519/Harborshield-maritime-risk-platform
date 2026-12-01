from __future__ import annotations

import numpy as np

from harborshield_ml.features import KM_PER_NM, haversine_km

MAX_PLAUSIBLE_SPEED_KN = 40.0
IMPLIED_SPEED_MULTIPLIER = 2.5
MIN_DISTANCE_KM = 1.0
MIN_IMPLIED_SPEED_KN = 5.0
TRACKING_GAP_H = 4.0


def rule_flags(tracks: np.ndarray) -> np.ndarray:
    t, lat, lon, sog = tracks[..., 0], tracks[..., 1], tracks[..., 2], tracks[..., 3]
    dt_h = np.maximum(np.diff(t, axis=1), 1.0) / 3600.0
    km = haversine_km(lat[:, :-1], lon[:, :-1], lat[:, 1:], lon[:, 1:])
    implied = km / KM_PER_NM / dt_h
    reported = sog[:, 1:]

    speed = (sog > MAX_PLAUSIBLE_SPEED_KN).any(axis=1)
    route = (
        (km > MIN_DISTANCE_KM) & (implied > reported * IMPLIED_SPEED_MULTIPLIER) & (implied > MIN_IMPLIED_SPEED_KN)
    ).any(axis=1)
    gap = (dt_h > TRACKING_GAP_H).any(axis=1)
    return speed | route | gap
