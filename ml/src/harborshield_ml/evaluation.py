from __future__ import annotations

import numpy as np
from sklearn.metrics import (
    average_precision_score,
    balanced_accuracy_score,
    confusion_matrix,
    f1_score,
    precision_recall_curve,
    precision_score,
    recall_score,
)

from harborshield_ml.inject import ANOMALY_TYPES


def threshold_for_fpr(clean_scores: np.ndarray, fpr: float) -> float:
    return float(np.quantile(clean_scores, 1 - fpr))


def detector_report(flags: np.ndarray, y: np.ndarray, kinds: np.ndarray, scores: np.ndarray | None = None) -> dict:
    report = {
        "precision": float(precision_score(y, flags, zero_division=0)),
        "recall": float(recall_score(y, flags, zero_division=0)),
        "f1": float(f1_score(y, flags, zero_division=0)),
        "false_positive_rate": float(flags[~y].mean()),
        "recall_by_type": {k: float(flags[kinds == k].mean()) for k in ANOMALY_TYPES if (kinds == k).any()},
    }
    if scores is not None:
        report["pr_auc"] = float(average_precision_score(y, scores))
    return report


def pr_curve(y: np.ndarray, scores: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
    precision, recall, _ = precision_recall_curve(y, scores)
    return precision, recall


def classifier_report(y_true: np.ndarray, proba: np.ndarray, classes: tuple[str, ...], groups: np.ndarray) -> dict:
    pred = proba.argmax(axis=1)
    labels = list(range(len(classes)))
    per_class = f1_score(y_true, pred, labels=labels, average=None, zero_division=0)
    vessel_true, vessel_pred = _vessel_vote(y_true, proba, groups)
    confident = proba.max(axis=1) >= 0.8
    return {
        "window_macro_f1": float(f1_score(y_true, pred, average="macro")),
        "window_balanced_accuracy": float(balanced_accuracy_score(y_true, pred)),
        "per_class_f1": {c: float(f) for c, f in zip(classes, per_class, strict=True)},
        "vessel_macro_f1": float(f1_score(vessel_true, vessel_pred, average="macro")),
        "high_confidence_coverage": float(confident.mean()),
        "high_confidence_accuracy": float((pred[confident] == y_true[confident]).mean()) if confident.any() else None,
        "expected_calibration_error": expected_calibration_error(y_true, proba),
        "confusion_matrix": confusion_matrix(y_true, pred, labels=labels).tolist(),
    }


def expected_calibration_error(y_true: np.ndarray, proba: np.ndarray, bins: int = 10) -> float:
    confidence = proba.max(axis=1)
    correct = proba.argmax(axis=1) == y_true
    edges = np.linspace(0, 1, bins + 1)
    ece = 0.0
    for lo, hi in zip(edges[:-1], edges[1:], strict=True):
        mask = (confidence > lo) & (confidence <= hi)
        if mask.any():
            ece += mask.mean() * abs(correct[mask].mean() - confidence[mask].mean())
    return float(ece)


def _vessel_vote(y: np.ndarray, proba: np.ndarray, groups: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
    truth, pred = [], []
    for g in np.unique(groups):
        m = groups == g
        truth.append(np.bincount(y[m]).argmax())
        pred.append(np.log(proba[m] + 1e-9).sum(axis=0).argmax())
    return np.array(truth), np.array(pred)
