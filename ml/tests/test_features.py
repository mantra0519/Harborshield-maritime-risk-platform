import numpy as np
from conftest import straight_track

from harborshield_ml.features import FEATURE_NAMES, haversine_km, sequence_inputs, track_features


def test_haversine_one_degree_latitude():
    assert abs(haversine_km(0.0, 0.0, 1.0, 0.0) - 111.19) < 0.1


def test_straight_track_is_straight_and_consistent(track):
    f = dict(zip(FEATURE_NAMES, track_features(track)[0], strict=True))
    assert f["straightness"] > 0.99
    assert abs(f["mean_sog_kn"] - 12.0) < 1e-6
    assert abs(f["max_implied_speed_kn"] - 12.0) < 0.3
    assert f["max_speed_mismatch_kn"] < 0.3
    assert f["mean_turn_deg"] == 0.0
    assert abs(f["median_gap_min"] - 5.0) < 1e-6


def test_stationary_track_has_no_nans():
    f = track_features(straight_track(sog=0.0))
    assert np.isfinite(f).all()


def test_batch_and_single_agree(track):
    batch = np.stack([track, straight_track(sog=5)])
    np.testing.assert_allclose(track_features(batch)[0], track_features(track)[0])


def test_sequence_inputs_shape(track):
    assert sequence_inputs(track).shape == (1, 32, 7)
