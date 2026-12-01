from __future__ import annotations

import json
from collections import deque
from pathlib import Path
from threading import Lock

import numpy as np
import onnxruntime as ort

from harborshield_ml.config import TRACK
from harborshield_ml.drift import population_stability_index
from harborshield_ml.features import FEATURE_NAMES, sequence_inputs, track_features
from harborshield_ml.preprocessing import Standardizer
from harborshield_ml.serving.schemas import (
    DriftReport,
    FeatureContribution,
    FeatureDrift,
    ScoreRequest,
    ScoreResponse,
)

PSI_WARN, PSI_ALERT = 0.1, 0.25
DRIFT_BUFFER = 2000
MIN_DRIFT_SAMPLES = 200


class TrackModel:
    def __init__(self, artifacts: Path) -> None:
        self.manifest = json.loads((artifacts / "manifest.json").read_text())
        self.version: str = self.manifest["version"]
        anomaly = self.manifest["anomaly"]
        self.anomaly_kind: str = anomaly["model"]
        self.threshold = float(anomaly["threshold"])
        self.standardize = Standardizer.from_json(json.loads((artifacts / anomaly["standardizer"]).read_text()))

        options = ort.SessionOptions()
        options.intra_op_num_threads = 1
        options.graph_optimization_level = ort.GraphOptimizationLevel.ORT_ENABLE_ALL
        self.anomaly_session = ort.InferenceSession(str(artifacts / anomaly["file"]), options)

        vessel_type = self.manifest["vessel_type"]
        self.classes: list[str] = vessel_type["classes"]
        self.type_input: str = vessel_type["input"]
        self.type_session = ort.InferenceSession(str(artifacts / vessel_type["file"]), options)

        self._recent: deque[np.ndarray] = deque(maxlen=DRIFT_BUFFER)
        self._lock = Lock()

    def score(self, request: ScoreRequest) -> ScoreResponse:
        track = _to_track(request)
        if len(track) < TRACK.window_points:
            raise ValueError(
                f"need {TRACK.window_points} positions at {TRACK.resample_minutes}-minute spacing, got {len(track)}; "
                "the model was trained on full windows only"
            )
        features = track_features(track)
        x = self.standardize(features)

        score, contributions = self._anomaly(x)
        predicted, confidence = self._vessel_type(track, features)

        with self._lock:
            self._recent.append(features[0])

        order = np.argsort(contributions)[::-1][:5]
        return ScoreResponse(
            model_version=self.version,
            anomaly_score=round(score, 6),
            threshold=round(self.threshold, 6),
            is_anomalous=score >= self.threshold,
            top_features=[
                FeatureContribution(
                    feature=FEATURE_NAMES[i],
                    value=float(features[0, i]),
                    contribution=round(float(contributions[i]), 4),
                )
                for i in order
            ],
            predicted_type=predicted,
            type_confidence=confidence,
            points_used=len(track),
        )

    def _anomaly(self, x: np.ndarray) -> tuple[float, np.ndarray]:
        if self.anomaly_kind == "autoencoder":
            recon = self.anomaly_session.run(None, {"input": x})[0]
            errors = (recon - x)[0] ** 2
            return float(errors.mean()), errors / max(errors.sum(), 1e-12)

        score = float(-self.anomaly_session.run(["scores"], {"input": x})[0].ravel()[0])
        deviation = np.abs(x[0])
        return score, deviation / max(deviation.sum(), 1e-12)

    def _vessel_type(self, track: np.ndarray, features: np.ndarray) -> tuple[str | None, float | None]:
        if features[0, FEATURE_NAMES.index("mean_sog_kn")] < TRACK.underway_min_sog:
            return None, None

        if self.type_input == "features":
            proba = self.type_session.run(["probabilities"], {"input": features})[0][0]
        else:
            logits = self.type_session.run(None, {"input": sequence_inputs(track)})[0][0]
            proba = np.exp(logits - logits.max())
            proba /= proba.sum()

        best = int(np.argmax(proba))
        return self.classes[best], round(float(proba[best]), 4)

    def drift(self) -> DriftReport:
        with self._lock:
            recent = np.array(self._recent)

        if len(recent) < MIN_DRIFT_SAMPLES:
            return DriftReport(
                model_version=self.version, window_size=len(recent), status="insufficient_data", features=[]
            )

        reference = self.manifest["drift_reference"]
        rows = []
        for i, name in enumerate(FEATURE_NAMES):
            psi = population_stability_index(reference[name], recent[:, i])
            status = "alert" if psi >= PSI_ALERT else "warn" if psi >= PSI_WARN else "ok"
            rows.append(FeatureDrift(feature=name, psi=round(psi, 4), status=status))

        worst = (
            "alert"
            if any(r.status == "alert" for r in rows)
            else "warn"
            if any(r.status == "warn" for r in rows)
            else "ok"
        )
        return DriftReport(model_version=self.version, window_size=len(recent), status=worst, features=rows)


def _to_track(request: ScoreRequest) -> np.ndarray:
    points = sorted(request.points, key=lambda p: p.timestamp)
    bucket_seconds = TRACK.resample_minutes * 60
    by_bucket: dict[int, list[float]] = {}
    for p in points:
        t = p.timestamp.timestamp()
        row = [t, p.latitude, p.longitude, p.speed_knots, p.course_degrees % 360]
        by_bucket.setdefault(int(t // bucket_seconds), row)
    rows = [by_bucket[k] for k in sorted(by_bucket)][-TRACK.window_points :]
    if len(rows) < 2:
        rows = [
            [p.timestamp.timestamp(), p.latitude, p.longitude, p.speed_knots, p.course_degrees % 360] for p in points
        ][-2:]
    return np.asarray(rows, dtype=np.float64)
