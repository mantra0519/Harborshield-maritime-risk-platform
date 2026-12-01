import numpy as np
import pytest

from harborshield_ml.drift import population_stability_index, reference_profile
from harborshield_ml.features import FEATURE_NAMES
from harborshield_ml.preprocessing import Standardizer


def test_standardizer_roundtrip():
    x = np.abs(np.random.default_rng(0).normal(size=(500, len(FEATURE_NAMES)))).astype(np.float32)
    s = Standardizer.fit(x)
    restored = Standardizer.from_json(s.to_json())
    np.testing.assert_allclose(s(x), restored(x))


def test_standardizer_rejects_schema_change():
    data = Standardizer.fit(np.ones((10, len(FEATURE_NAMES)), np.float32)).to_json()
    data["features"] = data["features"][::-1]
    with pytest.raises(ValueError):
        Standardizer.from_json(data)


def test_psi_detects_shift():
    rng = np.random.default_rng(0)
    ref = reference_profile(rng.normal(size=(5000, len(FEATURE_NAMES))))
    name = FEATURE_NAMES[0]
    assert population_stability_index(ref[name], rng.normal(size=2000)) < 0.05
    assert population_stability_index(ref[name], rng.normal(loc=1.5, size=2000)) > 0.25
