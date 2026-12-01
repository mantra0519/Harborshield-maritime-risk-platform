import numpy as np
import pytest


def straight_track(
    n: int = 32,
    sog: float = 12.0,
    course: float = 90.0,
    start_lat: float = 29.0,
    start_lon: float = -90.0,
    step_min: float = 5.0,
) -> np.ndarray:
    t = 1_700_000_000 + np.arange(n) * step_min * 60
    km_per_step = sog * 1.852 * step_min / 60
    lon = start_lon + np.arange(n) * km_per_step / (111.0 * np.cos(np.radians(start_lat)))
    lat = np.full(n, start_lat)
    return np.column_stack([t, lat, lon, np.full(n, sog), np.full(n, course)]).astype(np.float64)


@pytest.fixture
def track() -> np.ndarray:
    return straight_track()
