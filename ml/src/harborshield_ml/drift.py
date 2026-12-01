from __future__ import annotations

import numpy as np

from harborshield_ml.features import FEATURE_NAMES

BINS = 10


def reference_profile(features: np.ndarray) -> dict:
    profile = {}
    for i, name in enumerate(FEATURE_NAMES):
        edges = np.unique(np.quantile(features[:, i], np.linspace(0, 1, BINS + 1)))
        counts, _ = np.histogram(features[:, i], bins=edges)
        profile[name] = {"edges": edges.tolist(), "proportions": (counts / max(counts.sum(), 1)).tolist()}
    return profile


def population_stability_index(reference: dict, values: np.ndarray) -> float:
    edges = np.asarray(reference["edges"])
    expected = np.asarray(reference["proportions"])
    clipped = np.clip(values, edges[0], edges[-1])
    counts, _ = np.histogram(clipped, bins=edges)
    actual = counts / max(counts.sum(), 1)
    expected, actual = np.clip(expected, 1e-4, None), np.clip(actual, 1e-4, None)
    return float(np.sum((actual - expected) * np.log(actual / expected)))
