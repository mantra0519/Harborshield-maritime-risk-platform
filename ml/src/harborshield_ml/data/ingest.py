from __future__ import annotations

import json
import zipfile
from pathlib import Path

import pandas as pd

from harborshield_ml.config import PATHS, SEED, TRACK
from harborshield_ml.data.clean import RAW_COLUMNS, QualityReport, clean_positions, resample, segment
from harborshield_ml.data.windows import build_windows, check_contract

DTYPES = {
    "MMSI": "int64",
    "LAT": "float64",
    "LON": "float64",
    "SOG": "float64",
    "COG": "float64",
    "VesselType": "float64",
}


def read_day(path: Path) -> pd.DataFrame:
    with zipfile.ZipFile(path) as archive:
        member = next(n for n in archive.namelist() if n.endswith(".csv"))
        return pd.read_csv(archive.open(member), usecols=RAW_COLUMNS, dtype=DTYPES)


def build_dataset(raw_dir: Path = PATHS.raw, out_dir: Path = PATHS.processed) -> dict:
    out_dir.mkdir(parents=True, exist_ok=True)
    report = QualityReport()
    frames = []
    for path in sorted(raw_dir.glob("AIS_*.zip")):
        day = clean_positions(read_day(path), report)
        frames.append(resample(day, TRACK.resample_minutes))

    positions = pd.concat(frames, ignore_index=True).sort_values(["mmsi", "ts"])
    positions = positions.drop_duplicates(["mmsi", "ts"])
    positions = segment(positions, TRACK.segment_gap_hours, report)

    windows = build_windows(positions, TRACK, seed=SEED)
    check_contract(windows)
    windows.save(out_dir / "windows.npz")

    summary = {
        "quality": report.to_dict(),
        "resampled_rows": int(len(positions)),
        "segments": int(positions["segment"].nunique()),
        "windows": len(windows),
        "vessels_with_windows": int(len(set(windows.mmsi.tolist()))),
    }
    (out_dir / "dataset_summary.json").write_text(json.dumps(summary, indent=2))
    return summary
