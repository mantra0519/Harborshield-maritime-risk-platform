from __future__ import annotations

import numpy as np

CLASSES = ("cargo", "tanker", "fishing", "passenger", "tug", "pleasure")


def vessel_class(code: float) -> str | None:
    if np.isnan(code):
        return None
    c = int(code)
    if c == 30:
        return "fishing"
    if c in (31, 32, 52):
        return "tug"
    if c in (36, 37):
        return "pleasure"
    if 60 <= c <= 69:
        return "passenger"
    if 70 <= c <= 79:
        return "cargo"
    if 80 <= c <= 89:
        return "tanker"
    return None


def encode(codes: np.ndarray) -> np.ndarray:
    index = {name: i for i, name in enumerate(CLASSES)}
    return np.array([index.get(vessel_class(c), -1) for c in codes], dtype=np.int64)
