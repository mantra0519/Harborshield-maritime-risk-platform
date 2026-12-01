from __future__ import annotations

import numpy as np
import torch
from torch import nn


class TrackGRUClassifier(nn.Module):
    def __init__(self, n_inputs: int, n_classes: int, hidden: int = 64) -> None:
        super().__init__()
        self.gru = nn.GRU(n_inputs, hidden, num_layers=2, batch_first=True, dropout=0.1, bidirectional=True)
        self.head = nn.Sequential(
            nn.LayerNorm(4 * hidden), nn.Linear(4 * hidden, hidden), nn.GELU(), nn.Linear(hidden, n_classes)
        )

    def forward(self, x: torch.Tensor) -> torch.Tensor:
        out, _ = self.gru(x)
        pooled = torch.cat([out.mean(dim=1), out.amax(dim=1)], dim=-1)
        return self.head(pooled)


def train_sequence_classifier(
    x_train: np.ndarray,
    y_train: np.ndarray,
    x_val: np.ndarray,
    y_val: np.ndarray,
    n_classes: int,
    epochs: int = 15,
    batch_size: int = 256,
    seed: int = 0,
) -> tuple[TrackGRUClassifier, list[dict]]:
    torch.manual_seed(seed)
    torch.set_num_threads(max(torch.get_num_threads(), 4))
    model = TrackGRUClassifier(x_train.shape[-1], n_classes)
    counts = np.bincount(y_train, minlength=n_classes).astype(np.float32)
    weights = torch.from_numpy(counts.sum() / np.maximum(counts, 1) / n_classes)
    loss_fn = nn.CrossEntropyLoss(weight=weights, label_smoothing=0.05)
    optimizer = torch.optim.AdamW(model.parameters(), lr=2e-3, weight_decay=1e-3)
    scheduler = torch.optim.lr_scheduler.OneCycleLR(
        optimizer, max_lr=3e-3, total_steps=epochs * ((len(x_train) + batch_size - 1) // batch_size)
    )
    xt, yt = torch.from_numpy(x_train), torch.from_numpy(y_train)
    history, best, best_state = [], -1.0, None

    for epoch in range(epochs):
        model.train()
        perm = torch.randperm(len(xt))
        for i in range(0, len(xt), batch_size):
            idx = perm[i : i + batch_size]
            optimizer.zero_grad()
            loss = loss_fn(model(xt[idx]), yt[idx])
            loss.backward()
            nn.utils.clip_grad_norm_(model.parameters(), 1.0)
            optimizer.step()
            scheduler.step()

        pred = predict_proba(model, x_val).argmax(axis=1)
        recalls = [float((pred[y_val == c] == c).mean()) for c in range(n_classes) if (y_val == c).any()]
        balanced_acc = float(np.mean(recalls))
        history.append({"epoch": epoch, "val_balanced_accuracy": balanced_acc})
        if balanced_acc > best:
            best, best_state = balanced_acc, {k: v.clone() for k, v in model.state_dict().items()}

    model.load_state_dict(best_state)
    return model.eval(), history


def predict_proba(model: TrackGRUClassifier, x: np.ndarray, batch_size: int = 2048) -> np.ndarray:
    model.eval()
    out = []
    with torch.no_grad():
        for i in range(0, len(x), batch_size):
            out.append(torch.softmax(model(torch.from_numpy(x[i : i + batch_size])), dim=-1).numpy())
    return np.concatenate(out)
