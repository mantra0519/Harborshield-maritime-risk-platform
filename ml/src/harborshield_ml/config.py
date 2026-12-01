from dataclasses import dataclass
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]


@dataclass(frozen=True)
class Paths:
    raw: Path = ROOT / "data" / "raw"
    interim: Path = ROOT / "data" / "interim"
    processed: Path = ROOT / "data" / "processed"
    artifacts: Path = ROOT / "artifacts"
    reports: Path = ROOT / "reports"


@dataclass(frozen=True)
class TrackSpec:
    resample_minutes: int = 5
    window_points: int = 32
    min_points: int = 8
    segment_gap_hours: float = 2.0
    max_windows_per_vessel: int = 24
    underway_min_sog: float = 1.0


PATHS = Paths()
TRACK = TrackSpec()
SEED = 7
