"""The model ladder (docs/specs/model-strategy.md, "Target and model ladder"): judged like the gate, trained on the training period only, exported for the bar."""

import json
import math
import random
from datetime import date
from decimal import Decimal

import numpy as np
import onnxruntime
import pytest
import torch

from digitstudy.collector import Tick
from digitstudy.gate import GateResult, PeriodResult, gate
from digitstudy.ladder import all_features, climb, description, judge_predictions, vector_features, write_model
from digitstudy.models import LADDER, Training
from digitstudy.payouts import Contract
from digitstudy.split import split

FAST = Training(epochs=3, batch_size=256, learning_rate=0.03, most_rows=20_000)
DIFFERS = {Contract("Differs", d, 1): Decimal("1.09") for d in range(10)}


def ticks_of(digits):
    return [Tick(2 * i, Decimal(f"100.0{d}"), d) for i, d in enumerate(digits)]


def test_judging_a_models_probabilities_is_the_gate():
    rng = random.Random(3)
    payouts = {**DIFFERS, Contract("Over", 2, 1): Decimal("1.36"), Contract("Matches", 4, 1): Decimal("9.5")}
    periods = []
    for _ in range(3):
        rows = [[rng.random() ** 4 for _ in range(10)] for _ in range(500)]
        periods.append([[p / sum(row) for p in row] for row in rows])
    settled = [[rng.choice([None, *range(10)]) for _ in range(500)] for _ in range(3)]

    for edge in (0.01, -math.inf):
        fast = judge_predictions([torch.tensor(p, dtype=torch.float64) for p in periods], settled, payouts, edge)
        assert fast == gate(predictions=periods, outcomes=settled, payouts=payouts, minimum_edge=edge)


def judged_ladder(digits, payouts=DIFFERS):
    ticks = ticks_of(digits)
    parts = split(ticks)
    return climb(parts=parts, spacing=2, duration=1, payouts=payouts, matrix=all_features(ticks, 2), training=FAST)


def biased_digits():
    rng = random.Random(2)
    return [rng.choice([0, 1, 2, 3, 4, 5, 6, 8, 9]) if rng.random() > 0.01 else 7 for _ in range(90_000)]


def test_a_pattern_only_in_the_test_periods_is_not_learned():
    rng = random.Random(1)
    training = [rng.randrange(10) for _ in range(30_000)]
    test = [7 if rng.random() < 0.9 else rng.randrange(10) for _ in range(20_000)]   # 7 almost always, only here

    steps = judged_ladder(training + test)

    for step in steps:
        assert all(loss > 1.5 for loss in step.log_losses), step.model.name   # a model trained on 7s would be far lower
        assert not step.trusted


def test_a_bias_in_all_the_data_is_learned_and_passes_the_gate():
    steps = judged_ladder(biased_digits())   # 12,000 Ticks per test period

    frequency = steps[0]
    assert frequency.model.name == "frequency"
    assert frequency.result is not None and frequency.result.passed      # it buys Differs 7: wins 99%, above 91.7%
    assert all(loss < math.log(10) for loss in frequency.log_losses)
    assert frequency.lower_log_loss and frequency.trusted


def test_without_payouts_the_log_loss_is_still_compared_but_nothing_is_trusted():
    frequency = judged_ladder(biased_digits(), payouts={})[0]

    assert frequency.result is None and frequency.not_judged
    assert frequency.lower_log_loss and not frequency.trusted


@pytest.mark.parametrize("make", LADDER, ids=[m.name for m in LADDER])
def test_each_model_is_exported_as_ONNX_giving_PyTorchs_probabilities_with_its_description(make, tmp_path):
    model = make().eval()
    ticks = ticks_of([i % 10 for i in range(5_000)])
    describing = description(symbol="R_100", duration=2, model=model, gate_result=None,
                             not_judged="no payouts for this Duration yet", lower_log_loss=False, parts=split(ticks),
                             report="2026-12-22-study-R_100.md", written=date(2026, 12, 22))

    path = write_model(tmp_path, f"R_100-2t-{model.name}", model, describing)

    session = onnxruntime.InferenceSession(str(path))
    features = vector_features()
    with torch.no_grad():
        assert np.abs(session.run(None, {"features": features.numpy()})[0] - model(features).numpy()).max() < 1e-5
    saved = json.loads((tmp_path / f"R_100-2t-{model.name}.json").read_text(encoding="utf-8"))
    assert (saved["symbol"], saved["duration"], saved["feature_version"], saved["feature_size"]) == ("R_100", 2, 1, 175)
    assert saved["gate"]["passed"] is False and saved["gate"]["judged"] is False and saved["trusted"] is False
    assert saved["report"] == "2026-12-22-study-R_100.md"


@pytest.mark.parametrize("passed, lower, trusted", [(True, True, True), (True, False, False), (False, True, False)])
def test_a_description_is_trusted_only_if_the_gate_passed_and_the_log_loss_beat_the_simpler_models(passed, lower,
                                                                                                    trusted):
    period = PeriodResult(10_000, 9_800 if passed else 9_000, 1 / 1.09, 0.0 if passed else 1.0)
    result = GateResult((period,) * 3)
    assert result.passed is passed

    describing = description(symbol="R_100", duration=1, model=LADDER[0](), gate_result=result, not_judged="",
                             lower_log_loss=lower, parts=split(ticks_of([i % 10 for i in range(5_000)])),
                             report="r.md", written=date(2026, 12, 22))

    assert describing["trusted"] is trusted
    assert describing["gate"]["passed"] is passed
    assert describing["lower_log_loss_than_simpler_models"] is lower


def test_the_committed_tiny_model_for_the_bars_tests_gives_its_expected_probabilities():
    from digitstudy.ladder import FIXTURE
    session = onnxruntime.InferenceSession(str(FIXTURE / "tiny-model.onnx"))
    expected = json.loads((FIXTURE / "tiny-model.expected.json").read_text(encoding="utf-8"))
    described = json.loads((FIXTURE / "tiny-model.json").read_text(encoding="utf-8"))

    probabilities = session.run(None, {"features": vector_features().numpy()})[0]

    assert [case["name"] for case in expected["cases"]] == [c["name"] for c in json.loads(
        (FIXTURE.parents[2] / "research" / "feature-test-vectors.json").read_text(encoding="utf-8"))["cases"]]
    assert np.abs(probabilities - np.array([case["probabilities"] for case in expected["cases"]])).max() < 1e-6
    assert (described["feature_version"], described["gate"]["passed"], described["trusted"]) == (1, False, False)
