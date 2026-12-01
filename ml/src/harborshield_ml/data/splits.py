from __future__ import annotations

import hashlib

import numpy as np


def split_by_vessel(mmsi: np.ndarray) -> np.ndarray:
    bucket = np.array([int(hashlib.sha1(str(m).encode()).hexdigest()[:8], 16) % 100 for m in mmsi])
    return np.select([bucket < 70, bucket < 85], ["train", "val"], "test")
