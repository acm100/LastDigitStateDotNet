"""The model ladder above the chance baseline (docs/specs/model-strategy.md, "Target and model ladder").

Every model takes the same input, the 175 whole-number features of features.py (as float32), and gives ten digit
probabilities. Each scales what it uses itself, inside the model, so an exported ONNX file needs nothing from the bar
but the features.
"""

from __future__ import annotations

import math
from dataclasses import dataclass
from typing import ClassVar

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


def _width(columns: slice) -> int:
    return columns.stop - columns.start


HELD_COLUMN = _columns("held")
COUNT_COLUMNS = [_columns(f"digit_counts_{n}") for n in FREQUENCY_LENGTHS]
DOUBLE_COLUMNS = _columns("doubles_100")
SINCE_COLUMNS = _columns("ticks_since")
JUMP_COLUMNS = _columns("jump_volatility")
CHANGE_COLUMNS = _columns("price_changes_10")
LAST_DIGIT_COLUMNS = _columns("last_digits_100")
FREQUENCY_WIDTH = sum(_width(columns) for columns in COUNT_COLUMNS)
INDICATOR_WIDTH = FREQUENCY_WIDTH + sum(_width(c) for c in (DOUBLE_COLUMNS, SINCE_COLUMNS, JUMP_COLUMNS, CHANGE_COLUMNS))
CHANGE_SCALE = 100.0  # pips: R_100 moves a few dozen pips a Tick
CHANCE_LOG_LOSS = math.log(10)   # every digit 10%: the chance baseline's log-loss


def digit_frequencies(features: torch.Tensor) -> torch.Tensor:
    """The Digit Frequencies over 50, 100, 250 and 1000 Ticks (each count over the Ticks it covers): 40 values."""
    held = features[:, HELD_COLUMN]
    return torch.cat([features[:, columns] / torch.clamp(held, max=float(n))
                      for columns, n in zip(COUNT_COLUMNS, FREQUENCY_LENGTHS)], dim=1)


class LadderModel(nn.Module):
    """A model of the ladder: the 175 features in, ten digit probabilities out; named for its files and the report."""
    name: ClassVar[str]
    title: ClassVar[str]


class FrequencyModel(LadderModel):
    """Frequency counts: a softmax over the Digit Frequencies at the four Timeline Lengths."""
    name = "frequency"
    title = "Frequency counts"

    def __init__(self) -> None:
        super().__init__()
        self.linear = nn.Linear(FREQUENCY_WIDTH, 10)

    def forward(self, features: torch.Tensor) -> torch.Tensor:
        return torch.softmax(self.linear(digit_frequencies(features)), dim=1)


class LogisticModel(LadderModel):
    """A logistic model on the indicators: frequencies, Doubles, Ticks since each digit, Jump Volatility, price changes."""
    name = "logistic"
    title = "Logistic model on the features"

    def __init__(self) -> None:
        super().__init__()
        self.linear = nn.Linear(INDICATOR_WIDTH, 10)

    def forward(self, features: torch.Tensor) -> torch.Tensor:
        indicators = torch.cat([
            digit_frequencies(features),
            features[:, DOUBLE_COLUMNS] / 10.0,
            features[:, SINCE_COLUMNS] / 100.0,
            features[:, JUMP_COLUMNS] / 9.0,
            features[:, CHANGE_COLUMNS] / CHANGE_SCALE,
        ], dim=1)
        return torch.softmax(self.linear(indicators), dim=1)


class GruModel(LadderModel):
    """A small GRU over the last 100 Last Digits (one-hot; a digit not yet held is all zeros)."""
    name = "gru"
    title = "GRU over the last 100 digits"

    def __init__(self, hidden: int = 32) -> None:
        super().__init__()
        self.gru = nn.GRU(10, hidden, batch_first=True)
        self.linear = nn.Linear(hidden, 10)

    def forward(self, features: torch.Tensor) -> torch.Tensor:
        digits = features[:, LAST_DIGIT_COLUMNS]
        one_hot = (digits.unsqueeze(-1) == torch.arange(10, dtype=features.dtype)).to(features.dtype)
        _, last = self.gru(one_hot)
        return torch.softmax(self.linear(last[-1]), dim=1)


LADDER: tuple[type[LadderModel], ...] = (FrequencyModel, LogisticModel, GruModel)


@dataclass(frozen=True)
class Training:
    """How the models are trained: on the training period only, a cross-entropy loss, Adam."""
    epochs: int = 2
    batch_size: int = 1024
    learning_rate: float = 0.003
    most_rows: int = 400_000   # trained on a random sample of this many training Ticks, if there are more
    seed: int = 7


def train(model: LadderModel, features: torch.Tensor, targets: torch.Tensor, training: Training) -> LadderModel:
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
def predict(model: LadderModel, features: torch.Tensor, batch_size: int = 8192) -> torch.Tensor:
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


assert SIZE == LAST_DIGIT_COLUMNS.stop
