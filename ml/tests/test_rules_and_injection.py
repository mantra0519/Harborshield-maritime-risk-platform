import numpy as np
from conftest import straight_track

from harborshield_ml.inject import ANOMALY_TYPES, INJECTORS, inject
from harborshield_ml.rules import rule_flags


def test_clean_track_passes_rules(track):
    assert not rule_flags(track[None])[0]


def test_position_jump_trips_route_rule(track):
    jumped = INJECTORS["position_jump"](track.copy(), np.random.default_rng(1))
    assert rule_flags(jumped[None])[0]


def test_long_gap_trips_rule(track):
    gapped = track.copy()
    gapped[10:, 0] += 5 * 3600
    assert rule_flags(gapped[None])[0]


def test_injection_rate_and_types_are_reproducible():
    tracks = np.stack([straight_track() for _ in range(2000)])
    a, b = inject(tracks, 0.1, seed=3), inject(tracks, 0.1, seed=3)
    np.testing.assert_array_equal(a.is_anomaly, b.is_anomaly)
    assert 0.07 < a.is_anomaly.mean() < 0.13
    assert set(a.anomaly_type[a.is_anomaly]) == set(ANOMALY_TYPES)
    np.testing.assert_array_equal(a.tracks[~a.is_anomaly], tracks[~a.is_anomaly])


def test_epoch_seconds_is_unit_safe():
    import pytest

    pd = pytest.importorskip("pandas")

    from harborshield_ml.data.windows import epoch_seconds

    for unit in ("s", "ms", "us", "ns"):
        ts = pd.Series(pd.to_datetime(["2023-01-01T00:00:00Z", "2023-01-01T00:05:00Z"], utc=True)).dt.as_unit(unit)
        assert list(epoch_seconds(ts)) == [1672531200.0, 1672531500.0]


def test_contract_rejects_wrong_time_units():
    import pytest

    from harborshield_ml.data.windows import WindowSet, check_contract

    tracks = np.stack([straight_track() for _ in range(4)])
    check_contract(WindowSet(tracks, np.zeros(4), np.zeros(4)))
    tracks[:, :, 0] /= 1000
    with pytest.raises(ValueError):
        check_contract(WindowSet(tracks, np.zeros(4), np.zeros(4)))
