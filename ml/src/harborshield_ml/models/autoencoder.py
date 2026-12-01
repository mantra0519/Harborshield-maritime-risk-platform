from __future__ import annotations

import numpy as np
import torch
from torch import nn


class FeatureAutoencoder(nn.Module):
    def __init__(self, n_features: int, hidden: int = 32, bottleneck: int = 6) -> None:
        super().__init__()
        self.encoder = nn.Sequential(nn.Linear(n_features, hidden), nn.GELU(), nn.Linear(hidden, bottleneck))
        self.decoder = nn.Sequential(nn.Linear(bottleneck, hidden), nn.GELU(), nn.Linear(hidden, n_features))

    def forward(self, x: torch.Tensor) -> torch.Tensor:
        return self.decoder(self.encoder(x))


def train_autoencoder(
    x_train: np.ndarray, x_val: np.ndarray, epochs: int = 40, batch_size: int = 512, seed: int = 0
) -> tuple[FeatureAutoencoder, list[dict]]:
    torch.manual_seed(seed)
    model = FeatureAutoencoder(x_train.shape[1])
    optimizer = torch.optim.AdamW(model.parameters(), lr=2e-3, weight_decay=1e-4)
    loss_fn = nn.HuberLoss(delta=1.0)
    train = torch.from_numpy(x_train)
    val = torch.from_numpy(x_val)
    history, best, best_state, patience = [], float("inf"), None, 0

    for epoch in range(epochs):
        model.train()
        perm = torch.randperm(len(train))
        for i in range(0, len(train), batch_size):
            batch = train[perm[i : i + batch_size]]
            optimizer.zero_grad()
            loss = loss_fn(model(batch), batch)
            loss.backward()
            optimizer.step()

        model.eval()
        with torch.no_grad():
            val_loss = float(loss_fn(model(val), val))
        history.append({"epoch": epoch, "val_loss": val_loss})
        if val_loss < best - 1e-4:
            best, best_state, patience = val_loss, {k: v.clone() for k, v in model.state_dict().items()}, 0
        else:
            patience += 1
            if patience >= 6:
                break

    if best_state is not None:
        model.load_state_dict(best_state)
    return model.eval(), history


def reconstruction_errors(model: FeatureAutoencoder, x: np.ndarray) -> np.ndarray:
    with torch.no_grad():
        recon = model(torch.from_numpy(x)).numpy()
    return (recon - x) ** 2
