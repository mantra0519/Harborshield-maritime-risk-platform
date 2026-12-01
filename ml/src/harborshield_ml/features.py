from __future__ import annotations

import warnings

import numpy as np

EARTH_RADIUS_KM = 6371.0088
KM_PER_NM = 1.852

FEATURE_NAMES = (
    "duration_h",
    "mean_sog_kn",
    "std_sog_kn",
    "max_sog_kn",
    "frac_stationary",
    "path_km",
    "net_km",
    "straightness",
    "mean_turn_deg",
    "std_turn_deg",
    "max_gap_min",
    "median_gap_min",
    "max_implied_speed_kn",
    "max_speed_mismatch_kn",
    "mean_speed_mismatch_kn",
    "max_accel_kn_per_min",
    "gyration_km",
)


def haversine_km(lat1, lon1, lat2, lon2):
    lat1, lon1, lat2, lon2 = map(np.radians, (lat1, lon1, lat2, lon2))
    a = np.sin((lat2 - lat1) / 2) ** 2 + np.cos(lat1) * np.cos(lat2) * np.sin((lon2 - lon1) / 2) ** 2
    return 2 * EARTH_RADIUS_KM * np.arcsin(np.sqrt(np.clip(a, 0, 1)))


def angle_diff(a, b):
    return (b - a + 180.0) % 360.0 - 180.0


def track_features(tracks: np.ndarray) -> np.ndarray:
    if tracks.ndim == 2:
        tracks = tracks[None]
    t, lat, lon, sog, cog = (tracks[..., i] for i in range(5))

    dt_s = np.maximum(np.diff(t, axis=1), 1.0)
    dt_h = dt_s / 3600.0
    step_km = haversine_km(lat[:, :-1], lon[:, :-1], lat[:, 1:], lon[:, 1:])
    implied_kn = step_km / KM_PER_NM / dt_h
    reported_kn = (sog[:, :-1] + sog[:, 1:]) / 2
    mismatch = implied_kn - reported_kn

    moving = (sog[:, :-1] > 1.0) & (sog[:, 1:] > 1.0)
    turn = np.abs(angle_diff(cog[:, :-1], cog[:, 1:]))
    turn = np.where(moving, turn, np.nan)
    with warnings.catch_warnings():
        warnings.simplefilter("ignore", RuntimeWarning)
        mean_turn = np.nan_to_num(np.nanmean(turn, axis=1))
        std_turn = np.nan_to_num(np.nanstd(turn, axis=1))

    path_km = step_km.sum(axis=1)
    net_km = haversine_km(lat[:, 0], lon[:, 0], lat[:, -1], lon[:, -1])
    straightness = np.where(path_km > 0.05, net_km / np.maximum(path_km, 1e-9), 1.0)

    clat, clon = lat.mean(axis=1, keepdims=True), lon.mean(axis=1, keepdims=True)
    gyration = np.sqrt((haversine_km(lat, lon, clat, clon) ** 2).mean(axis=1))

    accel = np.abs(np.diff(sog, axis=1)) / (dt_s / 60.0)

    features = np.column_stack(
        [
            (t[:, -1] - t[:, 0]) / 3600.0,
            sog.mean(axis=1),
            sog.std(axis=1),
            sog.max(axis=1),
            (sog < 0.5).mean(axis=1),
            path_km,
            net_km,
            np.clip(straightness, 0, 1),
            mean_turn,
            std_turn,
            dt_s.max(axis=1) / 60.0,
            np.median(dt_s, axis=1) / 60.0,
            implied_kn.max(axis=1),
            np.clip(mismatch, 0, None).max(axis=1),
            np.abs(mismatch).mean(axis=1),
            accel.max(axis=1),
            gyration,
        ]
    )
    return features.astype(np.float32)


def sequence_inputs(tracks: np.ndarray) -> np.ndarray:
    if tracks.ndim == 2:
        tracks = tracks[None]
    t, lat, lon, sog, cog = (tracks[..., i] for i in range(5))
    dt_min = np.diff(t, axis=1, prepend=t[:, :1]) / 60.0
    step_km = np.concatenate(
        [np.zeros_like(lat[:, :1]), haversine_km(lat[:, :-1], lon[:, :-1], lat[:, 1:], lon[:, 1:])], axis=1
    )
    dcog = np.radians(angle_diff(np.concatenate([cog[:, :1], cog[:, :-1]], axis=1), cog))
    rad = np.radians(cog)
    seq = np.stack(
        [
            np.log1p(dt_min),
            np.log1p(step_km),
            sog / 20.0,
            np.sin(rad),
            np.cos(rad),
            np.sin(dcog),
            np.cos(dcog),
        ],
        axis=-1,
    )
    return seq.astype(np.float32)
