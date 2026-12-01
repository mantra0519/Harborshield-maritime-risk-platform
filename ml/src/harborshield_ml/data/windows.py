from __future__ import annotations

from dataclasses import dataclass
from typing import TYPE_CHECKING

import numpy as np

from harborshield_ml.config import TRACK, TrackSpec

if TYPE_CHECKING:
    import pandas as pd

CHANNELS = ("t", "lat", "lon", "sog", "cog")


@dataclass
class WindowSet:
    tracks: np.ndarray
    mmsi: np.ndarray
    vessel_type: np.ndarray

    def __len__(self) -> int:
        return len(self.tracks)

    def subset(self, mask: np.ndarray) -> WindowSet:
        return WindowSet(self.tracks[mask], self.mmsi[mask], self.vessel_type[mask])

    def save(self, path) -> None:
        np.savez_compressed(path, tracks=self.tracks, mmsi=self.mmsi, vessel_type=self.vessel_type)

    @classmethod
    def load(cls, path) -> WindowSet:
        z = np.load(path)
        return cls(z["tracks"], z["mmsi"], z["vessel_type"])


def epoch_seconds(ts: pd.Series) -> np.ndarray:
    import pandas as pd

    return ((ts - pd.Timestamp(0, tz="UTC")) / pd.Timedelta(seconds=1)).to_numpy(np.float64)


def check_contract(windows: WindowSet, spec: TrackSpec = TRACK) -> None:
    steps = np.diff(windows.tracks[:, :, 0], axis=1)
    median_step = float(np.median(steps))
    expected = spec.resample_minutes * 60
    if not (0.5 * expected <= median_step <= 3 * expected):
        raise ValueError(f"median step {median_step:.1f}s does not match {expected}s resampling; check timestamp units")
    if (steps <= 0).any():
        raise ValueError("timestamps within a window must be strictly increasing")
    if np.abs(windows.tracks[:, :, 1]).max() > 90 or np.abs(windows.tracks[:, :, 2]).max() > 180:
        raise ValueError("coordinates out of range")


def build_windows(df: pd.DataFrame, spec: TrackSpec = TRACK, seed: int = 0) -> WindowSet:
    rng = np.random.default_rng(seed)
    w = spec.window_points
    t = epoch_seconds(df["ts"])
    values = np.column_stack([t.astype(np.float64), df[["lat", "lon", "sog", "cog"]].to_numpy(np.float64)])
    seg = df["segment"].to_numpy()
    mmsi = df["mmsi"].to_numpy()
    vtype = df["vessel_type"].to_numpy()

    boundaries = np.flatnonzero(np.diff(seg)) + 1
    starts = np.concatenate([[0], boundaries])
    ends = np.concatenate([boundaries, [len(df)]])

    per_vessel: dict[int, list[int]] = {}
    window_starts: list[int] = []
    for s, e in zip(starts, ends, strict=True):
        for k in range(s, e - w + 1, w):
            per_vessel.setdefault(int(mmsi[k]), []).append(len(window_starts))
            window_starts.append(k)

    keep: list[int] = []
    for idx in per_vessel.values():
        if len(idx) > spec.max_windows_per_vessel:
            idx = rng.choice(idx, spec.max_windows_per_vessel, replace=False).tolist()
        keep.extend(idx)

    chosen = np.array(sorted(window_starts[i] for i in keep), dtype=np.int64)
    gather = chosen[:, None] + np.arange(w)[None, :]
    return WindowSet(values[gather], mmsi[chosen], vtype[chosen])


def points_to_track(points: list[dict], spec: TrackSpec = TRACK) -> np.ndarray:
    import pandas as pd

    frame = pd.DataFrame(points)
    frame["ts"] = pd.to_datetime(frame["timestamp"], utc=True)
    frame = frame.sort_values("ts").drop_duplicates("ts")
    frame["mmsi"] = 0
    frame = frame.rename(columns={"latitude": "lat", "longitude": "lon", "speed_knots": "sog", "course_degrees": "cog"})
    bucket = frame["ts"].dt.floor(f"{spec.resample_minutes}min")
    frame = frame.assign(bucket=bucket).drop_duplicates("bucket", keep="last").tail(spec.window_points)
    t = epoch_seconds(frame["ts"])
    return np.column_stack([t.astype(np.float64), frame[["lat", "lon", "sog", "cog"]].to_numpy(np.float64)])
