from __future__ import annotations

from datetime import datetime

from pydantic import BaseModel, Field, field_validator


class TrackPoint(BaseModel):
    timestamp: datetime
    latitude: float = Field(ge=-90, le=90)
    longitude: float = Field(ge=-180, le=180)
    speed_knots: float = Field(ge=0, le=102.2)
    course_degrees: float = Field(ge=0, le=360)


class ScoreRequest(BaseModel):
    vessel_ref: str = Field(min_length=1, max_length=64)
    declared_type: str | None = None
    points: list[TrackPoint] = Field(min_length=2, max_length=512)

    @field_validator("points")
    @classmethod
    def distinct_timestamps(cls, points: list[TrackPoint]) -> list[TrackPoint]:
        if len({p.timestamp for p in points}) < 2:
            raise ValueError("track needs at least two distinct timestamps")
        return points


class FeatureContribution(BaseModel):
    feature: str
    value: float
    contribution: float


class ScoreResponse(BaseModel):
    model_version: str
    anomaly_score: float
    threshold: float
    is_anomalous: bool
    top_features: list[FeatureContribution]
    predicted_type: str | None
    type_confidence: float | None
    points_used: int


class FeatureDrift(BaseModel):
    feature: str
    psi: float
    status: str


class DriftReport(BaseModel):
    model_version: str
    window_size: int
    status: str
    features: list[FeatureDrift]
