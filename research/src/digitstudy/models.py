"""The model ladder above the chance baseline (docs/specs/model-strategy.md, "Target and model ladder").

Every model takes the same input, the 175 whole-number features of features.py (as float32), and gives ten digit
probabilities. Each scales what it uses itself, inside the model, so an exported ONNX file needs nothing from the bar
but the features.
"""

from __future__ import annotations

import math
from dataclasses import dataclass

import torch
from torch import nn

from digitstudy.features import FREQUENCY_LENGTHS, LAYOUT, SIZE


def _columns(name: str) -> slice:
    start = 0
    for group, size in LAYOUT:
        if group == name:
            return slice(start, start + size)
        start += size
    raise KeyError(name)


HELD = _columns("held")
COUNTS = [_columns(f"digit_counts_{n}") for n in FREQUENCY_LENGTHS]
DOUBLES = _columns("doubles_100")
SINCE = _columns("ticks_since")
JUMPS = _columns("jump_volatility")
CHANGES = _columns("price_changes_10")
LAST_DIGITS = _columns("last_digits_100")
CHANGE_SCALE = 100.0  # pips: R_100 moves a few dozen pips a Tick


def digit_frequencies(features: torch.Tensor) -> torch.Tensor:
    """The Digit Frequencies over 50, 100, 250 and 1000 Ticks (each count over the Ticks it covers): 40 values."""
    held = features[:, HELD]
    return torch.cat([features[:, columns] / torch.clamp(held, max=float(n))
                      for columns, n in zip(COUNTS, FREQUENCY_LENGTHS)], dim=1)


class FrequencyModel(nn.Module):
    """Frequency counts: a softmax over the Digit Frequencies at the four Timeline Lengths."""
    name = "frequency"
    title = "Frequency counts"

    def __init__(self) -> None:
        super().__init__()
        self.linear = nn.Linear(40, 10)

    def forward(self, features: torch.Tensor) -> torch.Tensor:
        return torch.softmax(self.linear(digit_frequencies(features)), dim=1)


class LogisticModel(nn.Module):
    """A logistic model on the indicators: frequencies, Doubles, Ticks since each digit, Jump Volatility, price changes."""
    name = "logistic"
    title = "Logistic model on the features"

    def __init__(self) -> None:
        super().__init__()
        self.linear = nn.Linear(40 + 10 + 10 + 4 + 10, 10)

    def forward(self, features: torch.Tensor) -> torch.Tensor:
        indicators = torch.cat([
            digit_frequencies(features),
            features[:, DOUBLES] / 10.0,
            features[:, SINCE] / 100.0,
            features[:, JUMPS] / 9.0,
            features[:, CHANGES] / CHANGE_SCALE,
        ], dim=1)
        return torch.softmax(self.linear(indicators), dim=1)


class GruModel(nn.Module):
    """A small GRU over the last 100 Last Digits (one-hot; a digit not yet held is all zeros)."""
    name = "gru"
    title = "GRU over the last 100 digits"

    def __init__(self, hidden: int = 32) -> None:
        super().__init__()
        self.gru = nn.GRU(10, hidden, batch_first=True)
        self.linear = nn.Linear(hidden, 10)

    def forward(self, features: torch.Tensor) -> torch.Tensor:
        digits = features[:, LAST_DIGITS]
        one_hot = (digits.unsqueeze(-1) == torch.arange(10, dtype=features.dtype)).to(features.dtype)
        _, last = self.gru(one_hot)
        return torch.softmax(self.linear(last[-1]), dim=1)


LADDER: tuple[type[nn.Module], ...] = (FrequencyModel, LogisticModel, GruModel)


@dataclass(frozen=True)
class Training:
    """How the models are trained: on the training period only, a cross-entropy loss, Adam."""
    epochs: int = 2
    batch_size: int = 1024
    learning_rate: float = 0.003
    most_rows: int = 400_000   # a random sample of the training Ticks, if there are more
    seed: int = 7


def train(model: nn.Module, features: torch.Tensor, targets: torch.Tensor, training: Training) -> nn.Module:
    """Fits the model to predict each target digit from its features. Rows are training Ticks only."""
    generator = torch.Generator().manual_seed(training.seed)
    torch.manual_seed(training.seed)
    if len(targets) > training.most_rows:
        keep = torch.randperm(len(targets), generator=generator)[:training.most_rows]
        features, targets = features[keep], targets[keep]
    optimizer = torch.optim.Adam(model.parameters(), lr=training.learning_rate)
    model.train()
    for _ in range(training.epochs):
        order = torch.randperm(len(targets), generator=generator)
        for start in range(0, len(order), training.batch_size):
            rows = order[start:start + training.batch_size]
            probabilities = model(features[rows].float())
            loss = nn.functional.nll_loss(torch.log(probabilities.clamp(min=1e-9)), targets[rows])
            optimizer.zero_grad()
            loss.backward()
            optimizer.step()
    model.eval()
    return model


@torch.no_grad()
def predict(model: nn.Module, features: torch.Tensor, batch_size: int = 8192) -> torch.Tensor:
    """Ten probabilities per row (float64)."""
    model.eval()
    return torch.cat([model(features[start:start + batch_size].float()).double()
                      for start in range(0, len(features), batch_size)]) if len(features) else torch.zeros(0, 10)


def log_loss(probabilities: torch.Tensor, outcomes: list[int | None]) -> float:
    """Mean -ln(probability of the digit that came), over the Ticks with an outcome; chance gives ln 10 = 2.3026."""
    rows = [i for i, outcome in enumerate(outcomes) if outcome is not None]
    if not rows:
        return math.nan
    chosen = probabilities[rows, [outcomes[i] for i in rows]]
    return float(-torch.log(chosen.clamp(min=1e-12)).mean())


assert SIZE == LAST_DIGITS.stop
