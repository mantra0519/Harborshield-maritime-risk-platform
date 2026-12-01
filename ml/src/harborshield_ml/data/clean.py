from __future__ import annotations

from dataclasses import asdict, dataclass, field

import numpy as np
import pandas as pd

RAW_COLUMNS = ["MMSI", "BaseDateTime", "LAT", "LON", "SOG", "COG", "VesselType"]
SOG_NOT_AVAILABLE = 102.3
COG_NOT_AVAILABLE = 360.0
MIN_MID, MAX_MID = 201, 775


@dataclass
class QualityReport:
    rows_in: int = 0
    steps: dict[str, int] = field(default_factory=dict)
    rows_out: int = 0
    vessels_out: int = 0

    def drop(self, step: str, before: int, after: int) -> None:
        self.steps[step] = self.steps.get(step, 0) + before - after

    def to_dict(self) -> dict:
        return asdict(self)


def valid_mmsi(mmsi: pd.Series) -> pd.Series:
    mid = mmsi // 1_000_000
    return mmsi.between(100_000_000, 999_999_999) & mid.between(MIN_MID, MAX_MID)


def clean_positions(df: pd.DataFrame, report: QualityReport | None = None) -> pd.DataFrame:
    report = report or QualityReport()
    report.rows_in += len(df)
    df = df[RAW_COLUMNS].rename(
        columns={
            "MMSI": "mmsi",
            "BaseDateTime": "ts",
            "LAT": "lat",
            "LON": "lon",
            "SOG": "sog",
            "COG": "cog",
            "VesselType": "vessel_type",
        }
    )

    n = len(df)
    df = df[valid_mmsi(df["mmsi"])]
    report.drop("invalid_mmsi", n, len(df))

    n = len(df)
    df = df[df["lat"].between(-90, 90) & df["lon"].between(-180, 180)]
    df = df[~((df["lat"] == 0) & (df["lon"] == 0))]
    report.drop("invalid_position", n, len(df))

    df = df.assign(
        ts=pd.to_datetime(df["ts"], utc=True, errors="coerce"),
        sog=df["sog"].where((df["sog"] >= 0) & (df["sog"] < SOG_NOT_AVAILABLE)),
        cog=df["cog"].where((df["cog"] >= 0) & (df["cog"] < COG_NOT_AVAILABLE)),
    )

    n = len(df)
    df = df.dropna(subset=["ts", "sog"])
    report.drop("missing_time_or_speed", n, len(df))

    n = len(df)
    df = df.sort_values(["mmsi", "ts"]).drop_duplicates(["mmsi", "ts"], keep="first")
    report.drop("duplicate_reports", n, len(df))

    df["vessel_type"] = df.groupby("mmsi")["vessel_type"].transform(_mode_or_nan)
    df["cog"] = df.groupby("mmsi")["cog"].ffill()
    df["cog"] = df["cog"].fillna(0.0)
    return df.reset_index(drop=True)


def _mode_or_nan(s: pd.Series) -> float:
    s = s[s > 0]
    return float(s.mode().iloc[0]) if not s.empty else np.nan


def resample(df: pd.DataFrame, minutes: int) -> pd.DataFrame:
    bucket = df["ts"].dt.floor(f"{minutes}min")
    return df.assign(bucket=bucket).drop_duplicates(["mmsi", "bucket"], keep="first").drop(columns="bucket")


def segment(df: pd.DataFrame, gap_hours: float, report: QualityReport | None = None) -> pd.DataFrame:
    gap = df.groupby("mmsi")["ts"].diff().dt.total_seconds().div(3600)
    new_segment = gap.isna() | (gap > gap_hours)
    df = df.assign(segment=new_segment.cumsum())

    if report is not None:
        report.rows_out = len(df)
        report.vessels_out = int(df["mmsi"].nunique())
    return df
