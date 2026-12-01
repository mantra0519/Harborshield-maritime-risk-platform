from __future__ import annotations

import json
from dataclasses import dataclass

import numpy as np

from harborshield_ml.features import FEATURE_NAMES

LOG_FEATURES = frozenset(
    {
        "duration_h",
        "path_km",
        "net_km",
        "max_gap_min",
        "median_gap_min",
        "max_implied_speed_kn",
        "max_speed_mismatch_kn",
        "mean_speed_mismatch_kn",
        "max_accel_kn_per_min",
        "gyration_km",
    }
)
_LOG_MASK = np.array([name in LOG_FEATURES for name in FEATURE_NAMES])


@dataclass
class Standardizer:
    mean: np.ndarray
    scale: np.ndarray

    @classmethod
    def fit(cls, features: np.ndarray) -> Standardizer:
        x = transform_raw(features)
        median = np.median(x, axis=0)
        iqr = np.subtract(*np.percentile(x, [75, 25], axis=0))
        return cls(median.astype(np.float32), np.where(iqr > 1e-6, iqr, 1.0).astype(np.float32))

    def __call__(self, features: np.ndarray) -> np.ndarray:
        return ((transform_raw(features) - self.mean) / self.scale).astype(np.float32)

    def to_json(self) -> dict:
        return {"mean": self.mean.tolist(), "scale": self.scale.tolist(), "features": list(FEATURE_NAMES)}

    @classmethod
    def from_json(cls, data: dict) -> Standardizer:
        if tuple(data["features"]) != FEATURE_NAMES:
            raise ValueError("Feature schema mismatch between artifact and code")
        return cls(np.asarray(data["mean"], np.float32), np.asarray(data["scale"], np.float32))

    def dumps(self) -> str:
        return json.dumps(self.to_json())


def transform_raw(features: np.ndarray) -> np.ndarray:
    x = features.astype(np.float64).copy()
    x[:, _LOG_MASK] = np.log1p(np.clip(x[:, _LOG_MASK], 0, None))
    return np.clip(x, -1e6, 1e6)
