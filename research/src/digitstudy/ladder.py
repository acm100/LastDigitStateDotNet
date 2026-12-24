"""The model ladder through the gate, and its models exported for the bar (docs/specs/model-strategy.md, "Target and
model ladder").

For each Duration, every model in the ladder is trained on the training Ticks only, predicts each test Tick, and is
judged by the gate. A model is trusted only if it passes the gate and also beats every simpler model (the chance
baseline first): its test log-loss must be lower than each of theirs in all three test periods. Every trained model is saved as an ONNX file plus
a JSON description in the models folder (docs/specs/model-strategy.md, "Model files").
"""

from __future__ import annotations

import json
from collections.abc import Mapping, Sequence
from dataclasses import dataclass
from datetime import date, datetime, timezone
from decimal import Decimal
from pathlib import Path

import numpy as np
import onnxruntime
import torch

from digitstudy.collector import Tick, default_root, last_digit, write_atomically
from digitstudy.feature_matrix import feature_matrix
from digitstudy.features import FEATURE_VERSION, SIZE, features
from digitstudy.gate import MINIMUM_EDGE, GateResult, PeriodResult, judge_contracts
from digitstudy.models import (CHANCE_LOG_LOSS, LADDER, FrequencyModel, LadderModel, Training, log_loss, predict,
                               train)
from digitstudy.payouts import Contract
from digitstudy.split import Split, split

VECTORS = Path(__file__).resolve().parents[2] / "feature-test-vectors.json"
FIXTURE = Path(__file__).resolve().parents[3] / "tests" / "LastDigit.Tests" / "Fixtures"
NOT_PRICED = "no payouts for this Duration yet"
CHUNK = 200_000
ONNX_TOLERANCE = 1e-5


def default_models_folder() -> Path:
    """Where the bar looks for models: beside the research data, in the local app data."""
    return default_root().parent / "models"


def all_features(ticks: Sequence[Tick], pip_size: int) -> torch.Tensor:
    """
    Every Tick's features, as int32 (whole numbers; price changes in pips pass int16 on R_75 and 1HZ50V), computed in
    chunks.
    """
    parts = [feature_matrix(ticks, pip_size, start, min(start + CHUNK, len(ticks)))
             for start in range(0, len(ticks), CHUNK)]
    matrix = torch.cat(parts)
    assert matrix.abs().max() < 2 ** 24, "a feature too large to be exact as float32"
    return matrix.to(torch.int32)


def judge_predictions(predictions: Sequence[torch.Tensor], outcomes_by_period: Sequence[Sequence[int | None]],
                      payouts: Mapping[Contract, Decimal], minimum_edge: float = MINIMUM_EDGE) -> GateResult:
    """
    The gate on a model's probabilities, all Ticks of a period at once: as gate.gate (each Tick buys its best priced
    Contract by expected profit if that clears the Minimum Edge; the first on a tie), with tensors for speed.
    """
    contracts = list(payouts)
    if not contracts:
        return GateResult(tuple(PeriodResult(0, 0, 0.0, 1.0) for _ in predictions))
    wins = torch.tensor([[float(c.wins_on(d)) for d in range(10)] for c in contracts], dtype=torch.float64)
    paid = torch.tensor([float(payouts[c]) for c in contracts], dtype=torch.float64)
    periods = []
    for probabilities, settled in zip(predictions, outcomes_by_period, strict=True):
        profit = probabilities.double() @ wins.T * paid - 1
        best_profit, best = profit.max(dim=1)
        bought = ((contracts[int(best[i])], outcome) for i, outcome in enumerate(settled)
                  if outcome is not None and best_profit[i] >= minimum_edge)
        periods.append(judge_contracts(bought, payouts))
    return GateResult(tuple(periods))


def vector_cases() -> tuple[list[str], torch.Tensor]:
    """Each test vector case's name and the features of its newest Tick: what an exported model is checked on."""
    names, rows = [], []
    for case in json.loads(VECTORS.read_text(encoding="utf-8"))["cases"]:
        quotes = [Decimal(q) for s in case["segments"] for _ in range(s["times"]) for q in s["quotes"]]
        ticks = [Tick(i, q, last_digit(q, case["pip_size"])) for i, q in enumerate(quotes)]
        names.append(case["name"])
        rows.append(features(ticks, case["pip_size"], case.get("newest", len(ticks) - 1)))
    return names, torch.tensor(rows, dtype=torch.float32)


def vector_features() -> torch.Tensor:
    return vector_cases()[1]


def export_onnx(model: LadderModel, path: Path) -> None:
    """Saves the model as one ONNX file taking "features" [rows, 175] and giving "probabilities" [rows, 10], and checks
    that ONNX Runtime gives PyTorch's probabilities on the test vectors' features."""
    model.eval()
    path.parent.mkdir(parents=True, exist_ok=True)
    example = vector_features()
    torch.onnx.export(model, (example,), str(path), input_names=["features"], output_names=["probabilities"],
                      dynamic_shapes=({0: torch.export.Dim("rows")},), external_data=False, verbose=False)
    session = onnxruntime.InferenceSession(str(path))
    exported = session.run(None, {"features": example.numpy()})[0]
    with torch.no_grad():
        expected = model(example).numpy()
    difference = float(np.abs(exported - expected).max())
    if difference > ONNX_TOLERANCE:
        raise ValueError(f"the ONNX model differs from PyTorch by {difference} on the test vectors")


def _period_json(period: PeriodResult) -> dict:
    return {"contracts": period.contracts, "wins": period.wins, "win_rate": round(period.win_rate, 6),
            "break_even_rate": round(period.break_even_rate, 6), "p_value": period.p_value, "passed": period.passed}


def description(*, symbol: str, duration: int, model: LadderModel, gate_result: GateResult | None, not_judged: str,
                lower_log_loss: bool, parts: Split, report: str, written: date) -> dict:
    """
    The JSON description that goes with a model file: what it is for and whether it is trusted. "trusted" is what the
    bar goes by: the gate passed and the test log-loss is lower than every simpler model's.
    """
    passed = gate_result is not None and gate_result.passed
    def utc(seconds: int) -> str:
        return datetime.fromtimestamp(seconds, timezone.utc).isoformat()
    return {
        "symbol": symbol,
        "duration": duration,
        "model": model.name,
        "title": model.title,
        "feature_version": FEATURE_VERSION,
        "feature_size": SIZE,
        "input": "features",
        "output": "probabilities",
        "trusted": passed and lower_log_loss,
        "gate": {
            "passed": passed,
            "judged": gate_result is not None,
            "not_judged": not_judged,
            "minimum_edge": MINIMUM_EDGE,
            "periods": [_period_json(p) for p in gate_result.periods] if gate_result is not None else [],
        },
        "lower_log_loss_than_simpler_models": lower_log_loss,
        "training": {"first": utc(parts.training[0].quote_time), "last": utc(parts.training[-1].quote_time)},
        "test_periods": [{"first": utc(p[0].quote_time), "last": utc(p[-1].quote_time)} for p in parts.tests],
        "report": report,
        "written": written.isoformat(),
    }


def write_model(folder: Path, stem: str, model: LadderModel, describing: dict) -> Path:
    """`stem`.onnx and `stem`.json in `folder`; returns the ONNX file's path."""
    onnx_path = folder / f"{stem}.onnx"
    export_onnx(model, onnx_path)
    write_atomically(folder / f"{stem}.json", json.dumps(describing, indent=1) + "\n")
    return onnx_path


@dataclass(frozen=True)
class LadderStep:
    """One model of the ladder at one Duration: its gate result, its test log-loss per period and the comparison."""
    model: LadderModel
    duration: int
    result: GateResult | None   # None: not judged (no payouts for the Duration)
    not_judged: str
    log_losses: tuple[float, ...]
    lower_log_loss: bool        # lower than every simpler model's in every test period

    @property
    def trusted(self) -> bool:
        return self.result is not None and self.result.passed and self.lower_log_loss

    @property
    def stem(self) -> str:
        return f"{self.duration}t-{self.model.name}"


def climb(*, parts: Split, spacing: int, duration: int,
          payouts: Mapping[Contract, Decimal], matrix: torch.Tensor, training: Training) -> list[LadderStep]:
    """Trains and judges each model of the ladder at one Duration, simplest first."""
    training_rows = len(parts.training)
    trained_on = parts.training_outcomes(duration, spacing)
    rows = [i for i, outcome in enumerate(trained_on) if outcome is not None]
    targets = torch.tensor([trained_on[i] for i in rows], dtype=torch.long)
    settled = parts.outcomes_in_test_periods(duration, spacing)
    bounds, start = [], training_rows
    for period in parts.tests:
        bounds.append((start, start + len(period)))
        start += len(period)

    simpler = [tuple(CHANCE_LOG_LOSS for _ in parts.tests)]   # the chance baseline's log-loss in each test period
    steps = []
    for make in LADDER:
        torch.manual_seed(training.seed)   # the starting weights too, so a run doesn't depend on what ran before
        model = train(make(), matrix[rows], targets, training)
        predictions = [predict(model, matrix[a:b]) for a, b in bounds]
        losses = tuple(log_loss(p, o) for p, o in zip(predictions, settled))
        result = judge_predictions(predictions, settled, payouts) if payouts else None
        lower = all(loss < min(other[i] for other in simpler) for i, loss in enumerate(losses))
        steps.append(LadderStep(model, duration, result, "" if payouts else NOT_PRICED, losses, lower))
        simpler.append(losses)
    return steps


def save_ladder(folder: Path, steps: Sequence[LadderStep], *, symbol: str, parts: Split, report: str,
                written: date) -> None:
    """Every step's model as {symbol}-{stem}.onnx plus its JSON description, in the models folder."""
    for step in steps:
        write_model(folder, f"{symbol}-{step.stem}", step.model, description(
            symbol=symbol, duration=step.duration, model=step.model, gate_result=step.result,
            not_judged=step.not_judged, lower_log_loss=step.lower_log_loss, parts=parts, report=report,
            written=written))


def write_fixture(folder: Path = FIXTURE) -> None:
    """
    A tiny model for the bar's model-loader tests (the spec's "Model files"): a frequency model with fixed random weights, its
    description (it failed the gate) and its probabilities on the test vectors' features, which the bar must reproduce.
    """
    torch.manual_seed(20261222)
    model = FrequencyModel().eval()
    with torch.no_grad():
        model.linear.weight.mul_(20)   # far from uniform, so a wrong input shows
    ticks = [Tick(2 * i, Decimal(f"100.0{i % 10}"), i % 10) for i in range(100)]
    failed = GateResult(tuple(PeriodResult(10_000, 9_000, 1 / 1.09, 1.0) for _ in range(3)))
    write_model(folder, "tiny-model", model, description(
        symbol="R_100", duration=1, model=model, gate_result=failed, not_judged="", lower_log_loss=False,
        parts=split(ticks), report="a test fixture, not a study result", written=date(2026, 12, 22)))
    names, example = vector_cases()
    with torch.no_grad():
        probabilities = model(example).tolist()
    expected = {"about": "tiny-model.onnx's probabilities for each test vector case's newest Tick "
                         "(research/feature-test-vectors.json); written by `digitstudy fixture`.",
                "cases": [{"name": name, "probabilities": p} for name, p in zip(names, probabilities)]}
    write_atomically(folder / "tiny-model.expected.json", json.dumps(expected, indent=1) + "\n")
