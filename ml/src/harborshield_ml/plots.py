from __future__ import annotations

from pathlib import Path

import matplotlib

matplotlib.use("Agg")
import matplotlib.pyplot as plt
import numpy as np

from harborshield_ml.evaluation import pr_curve
from harborshield_ml.inject import ANOMALY_TYPES

INK = "#1d2a3a"
PALETTE = {"iforest": "#b5482b", "autoencoder": "#2c6e8f", "rules": "#6b5b2a"}


def _style(ax) -> None:
    for side in ("top", "right"):
        ax.spines[side].set_visible(False)
    ax.tick_params(colors=INK, labelsize=9)
    ax.grid(alpha=0.25, linewidth=0.6)


def pr_curves(test: dict, reports: dict, path: Path) -> None:
    fig, ax = plt.subplots(figsize=(6, 4.2))
    for model in ("iforest", "autoencoder"):
        precision, recall = pr_curve(test["y"], test[model])
        ax.plot(recall, precision, color=PALETTE[model], lw=1.8, label=f"{model} (AP {reports[model]['pr_auc']:.2f})")
        ax.scatter(reports[model]["recall"], reports[model]["precision"], color=PALETTE[model], s=30, zorder=3)
    ax.scatter(
        reports["rules"]["recall"],
        reports["rules"]["precision"],
        marker="s",
        color=PALETTE["rules"],
        s=40,
        label="rules",
        zorder=3,
    )
    ax.set_xlabel("recall", color=INK)
    ax.set_ylabel("precision", color=INK)
    ax.set_title("Held-out vessels, 10% injected anomalies", color=INK, fontsize=10)
    ax.legend(frameon=False, fontsize=8)
    _style(ax)
    fig.tight_layout()
    fig.savefig(path, dpi=160)
    plt.close(fig)


def recall_by_type(reports: dict, path: Path) -> None:
    models = ["rules", "iforest", "autoencoder"]
    x = np.arange(len(ANOMALY_TYPES))
    fig, ax = plt.subplots(figsize=(7, 3.8))
    for i, model in enumerate(models):
        values = [reports[model]["recall_by_type"].get(k, 0) for k in ANOMALY_TYPES]
        ax.bar(x + (i - 1) * 0.26, values, width=0.24, color=PALETTE[model], label=model)
    ax.set_xticks(x, [k.replace("_", " ") for k in ANOMALY_TYPES])
    ax.set_ylim(0, 1)
    ax.set_ylabel("recall", color=INK)
    ax.legend(frameon=False, fontsize=8, ncols=3, loc="upper center", bbox_to_anchor=(0.5, 1.13))
    _style(ax)
    fig.tight_layout()
    fig.savefig(path, dpi=160)
    plt.close(fig)


def confusion(matrix: np.ndarray, classes: tuple[str, ...], path: Path) -> None:
    normalized = matrix / np.maximum(matrix.sum(axis=1, keepdims=True), 1)
    fig, ax = plt.subplots(figsize=(5.2, 4.6))
    ax.imshow(normalized, cmap="Blues", vmin=0, vmax=1)
    ax.set_xticks(range(len(classes)), classes, rotation=35, ha="right")
    ax.set_yticks(range(len(classes)), classes)
    for i in range(len(classes)):
        for j in range(len(classes)):
            ax.text(
                j,
                i,
                f"{normalized[i, j]:.2f}",
                ha="center",
                va="center",
                fontsize=8,
                color="white" if normalized[i, j] > 0.55 else INK,
            )
    ax.set_xlabel("predicted", color=INK)
    ax.set_ylabel("declared", color=INK)
    fig.tight_layout()
    fig.savefig(path, dpi=160)
    plt.close(fig)
