from __future__ import annotations

import json
import os
import time
from datetime import UTC, datetime

import numpy as np
import onnxruntime as ort
from sklearn.ensemble import HistGradientBoostingClassifier, IsolationForest

from harborshield_ml import plots
from harborshield_ml.config import PATHS, SEED, TRACK
from harborshield_ml.data.splits import split_by_vessel
from harborshield_ml.data.windows import WindowSet
from harborshield_ml.drift import reference_profile
from harborshield_ml.evaluation import classifier_report, detector_report, threshold_for_fpr
from harborshield_ml.export import export_sklearn, export_torch
from harborshield_ml.features import FEATURE_NAMES, sequence_inputs, track_features
from harborshield_ml.inject import inject
from harborshield_ml.labels import CLASSES, encode
from harborshield_ml.models.autoencoder import reconstruction_errors, train_autoencoder
from harborshield_ml.models.sequence_classifier import predict_proba, train_sequence_classifier
from harborshield_ml.preprocessing import Standardizer

ALERT_BUDGET_FPR = 0.02
INJECTION_RATE = 0.10


def run_all(track: bool = False) -> dict:
    started = time.time()
    PATHS.artifacts.mkdir(parents=True, exist_ok=True)
    (PATHS.reports / "figures").mkdir(parents=True, exist_ok=True)

    windows = WindowSet.load(PATHS.processed / "windows.npz")
    split = split_by_vessel(windows.mmsi)
    features = track_features(windows.tracks)
    version = datetime.now(UTC).strftime("track-%Y%m%d-%H%M")

    anomaly = _train_anomaly(windows, features, split)
    vessel_type = _train_vessel_type(windows, features, split)

    manifest = {
        "version": version,
        "trained_at": datetime.now(UTC).isoformat(),
        "window": {
            "points": TRACK.window_points,
            "min_points": TRACK.min_points,
            "resample_minutes": TRACK.resample_minutes,
        },
        "features": list(FEATURE_NAMES),
        "anomaly": anomaly["manifest"],
        "vessel_type": vessel_type["manifest"],
        "drift_reference": reference_profile(features[split == "train"]),
    }
    (PATHS.artifacts / "manifest.json").write_text(json.dumps(manifest, indent=2))

    metrics = {
        "version": version,
        "data": {
            "windows": int(len(windows)),
            "vessels": int(len(np.unique(windows.mmsi))),
            "split_windows": {s: int((split == s).sum()) for s in ("train", "val", "test")},
        },
        "anomaly": anomaly["metrics"],
        "vessel_type": vessel_type["metrics"],
        "runtime_s": round(time.time() - started, 1),
    }
    (PATHS.reports / "metrics.json").write_text(json.dumps(metrics, indent=2))

    if track:
        _log_mlflow(metrics)
    return metrics


def _train_anomaly(windows: WindowSet, features: np.ndarray, split: np.ndarray) -> dict:
    standardize = Standardizer.fit(features[split == "train"])
    x_train = standardize(features[split == "train"])

    rng = np.random.default_rng(SEED)
    fit_idx = rng.choice(len(x_train), min(len(x_train), 120_000), replace=False)
    forest = IsolationForest(n_estimators=300, max_samples=512, random_state=SEED, n_jobs=-1).fit(x_train[fit_idx])

    holdout = split == "val"
    val_tracks = windows.tracks[holdout]
    ae, ae_history = train_autoencoder(x_train, standardize(track_features(val_tracks)), seed=SEED)

    forest_path = PATHS.artifacts / "anomaly_iforest.onnx"
    ae_path = PATHS.artifacts / "anomaly_autoencoder.onnx"
    export_sklearn(forest, len(FEATURE_NAMES), forest_path)
    export_torch(ae, x_train[:4], ae_path, "reconstruction")
    (PATHS.artifacts / "standardizer.json").write_text(standardize.dumps())

    forest_session = ort.InferenceSession(str(forest_path))
    ae_session = ort.InferenceSession(str(ae_path))

    def forest_scores(x: np.ndarray) -> np.ndarray:
        return -forest_session.run(["scores"], {"input": x})[0].ravel()

    def ae_scores(x: np.ndarray) -> np.ndarray:
        recon = ae_session.run(None, {"input": x})[0]
        return ((recon - x) ** 2).mean(axis=1)

    parity = float(np.abs(ae_scores(x_train[:256]) - reconstruction_errors(ae, x_train[:256]).mean(axis=1)).max())

    evaluated = {}
    for name, seed in (("val", SEED + 1), ("test", SEED + 2)):
        injected = inject(windows.tracks[split == name], INJECTION_RATE, seed)
        x = standardize(track_features(injected.tracks))
        from harborshield_ml.rules import rule_flags

        evaluated[name] = {
            "y": injected.is_anomaly,
            "kinds": injected.anomaly_type,
            "rules": rule_flags(injected.tracks),
            "iforest": forest_scores(x),
            "autoencoder": ae_scores(x),
        }

    val, test = evaluated["val"], evaluated["test"]
    thresholds = {m: threshold_for_fpr(val[m][~val["y"]], ALERT_BUDGET_FPR) for m in ("iforest", "autoencoder")}

    from sklearn.metrics import average_precision_score

    val_pr_auc = {m: float(average_precision_score(val["y"], val[m])) for m in thresholds}
    chosen = max(val_pr_auc, key=val_pr_auc.get)

    test_reports = {"rules": detector_report(test["rules"], test["y"], test["kinds"])}
    for m, thr in thresholds.items():
        flags = test[m] >= thr
        test_reports[m] = detector_report(flags, test["y"], test["kinds"], test[m])
        test_reports[f"rules_or_{m}"] = detector_report(flags | test["rules"], test["y"], test["kinds"])

    plots.pr_curves(test, test_reports, PATHS.reports / "figures" / "anomaly_pr_curves.png")
    plots.recall_by_type(test_reports, PATHS.reports / "figures" / "anomaly_recall_by_type.png")

    model_file = forest_path.name if chosen == "iforest" else ae_path.name
    return {
        "manifest": {
            "model": chosen,
            "file": model_file,
            "threshold": thresholds[chosen],
            "alert_budget_fpr": ALERT_BUDGET_FPR,
            "standardizer": "standardizer.json",
        },
        "metrics": {
            "selection": {"criterion": "validation PR-AUC", "val_pr_auc": val_pr_auc, "chosen": chosen},
            "thresholds": thresholds,
            "test": test_reports,
            "autoencoder_training": ae_history[-1],
            "onnx_parity_max_abs_diff": parity,
        },
    }


def _train_vessel_type(windows: WindowSet, features: np.ndarray, split: np.ndarray) -> dict:
    labels = encode(windows.vessel_type)
    underway = features[:, FEATURE_NAMES.index("mean_sog_kn")] >= TRACK.underway_min_sog
    usable = (labels >= 0) & underway
    sets = {s: usable & (split == s) for s in ("train", "val", "test")}

    hgb = HistGradientBoostingClassifier(
        max_iter=400,
        learning_rate=0.08,
        max_leaf_nodes=48,
        l2_regularization=1.0,
        class_weight="balanced",
        early_stopping=True,
        random_state=SEED,
    ).fit(features[sets["train"]], labels[sets["train"]])
    hgb_path = PATHS.artifacts / "vessel_type_hgb.onnx"
    export_sklearn(hgb, len(FEATURE_NAMES), hgb_path, options={id(hgb): {"zipmap": False}})

    seq = sequence_inputs(windows.tracks)
    gru, gru_history = train_sequence_classifier(
        seq[sets["train"]], labels[sets["train"]], seq[sets["val"]], labels[sets["val"]], len(CLASSES), seed=SEED
    )

    gru_path = PATHS.artifacts / "vessel_type_gru.onnx"
    export_torch(gru, seq[sets["train"]][:2], gru_path, "probabilities")

    hgb_session = ort.InferenceSession(str(hgb_path))
    gru_session = ort.InferenceSession(str(gru_path))

    def hgb_proba(x: np.ndarray) -> np.ndarray:
        return hgb_session.run(["probabilities"], {"input": x})[0]

    def gru_proba(x: np.ndarray) -> np.ndarray:
        logits = gru_session.run(None, {"input": x})[0]
        e = np.exp(logits - logits.max(axis=1, keepdims=True))
        return e / e.sum(axis=1, keepdims=True)

    parity = float(np.abs(gru_proba(seq[sets["val"]][:256]) - predict_proba(gru, seq[sets["val"]][:256])).max())

    reports = {}
    for name, proba_fn, inputs in (("hgb", hgb_proba, features), ("gru", gru_proba, seq)):
        reports[name] = {
            s: classifier_report(labels[sets[s]], proba_fn(inputs[sets[s]]), CLASSES, windows.mmsi[sets[s]])
            for s in ("val", "test")
        }

    chosen = max(reports, key=lambda m: reports[m]["val"]["window_macro_f1"])
    plots.confusion(
        np.array(reports[chosen]["test"]["confusion_matrix"]),
        CLASSES,
        PATHS.reports / "figures" / "vessel_type_confusion.png",
    )

    return {
        "manifest": {
            "model": chosen,
            "file": hgb_path.name if chosen == "hgb" else gru_path.name,
            "input": "features" if chosen == "hgb" else "sequence",
            "classes": list(CLASSES),
            "underway_min_sog": TRACK.underway_min_sog,
        },
        "metrics": {
            "selection": {"criterion": "validation macro F1", "chosen": chosen},
            "class_counts_train": {c: int((labels[sets["train"]] == i).sum()) for i, c in enumerate(CLASSES)},
            "hgb": reports["hgb"],
            "gru": reports["gru"],
            "gru_training": gru_history[-1],
            "onnx_parity_max_abs_diff": parity,
        },
    }


def _log_mlflow(metrics: dict) -> None:
    import mlflow

    os.environ.setdefault("MLFLOW_ALLOW_FILE_STORE", "true")
    mlflow.set_tracking_uri(f"file:{PATHS.reports.parent / 'mlruns'}")
    mlflow.set_experiment("harborshield-track-models")
    with mlflow.start_run(run_name=metrics["version"]):
        for model, report in metrics["anomaly"]["test"].items():
            for key in ("precision", "recall", "f1", "pr_auc"):
                if key in report:
                    mlflow.log_metric(f"anomaly.{model}.{key}", report[key])
        for model in ("hgb", "gru"):
            mlflow.log_metric(f"type.{model}.macro_f1", metrics["vessel_type"][model]["test"]["window_macro_f1"])
        mlflow.log_artifacts(str(PATHS.reports))
        mlflow.log_artifacts(str(PATHS.artifacts), artifact_path="model")
