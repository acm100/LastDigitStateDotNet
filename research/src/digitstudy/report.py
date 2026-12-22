"""The study's reports (docs/specs/model-strategy.md, "Reports"): markdown, committed in research/reports.

Running the study (load the Ticks, split them, judge each model or Strategy) is kept apart from rendering the report.
A report holds no personal data: the data folder is named only by its file names, never by its path.
"""

from __future__ import annotations

import math
from collections import Counter
from dataclasses import dataclass
from datetime import date
from decimal import Decimal
from pathlib import Path

from digitstudy.backtest import (BAR_WAITING_SECONDS, RULES, SETTINGS, Setting, Wanted, decisions,
                                purchases_by_period)
from digitstudy.collector import DayStore, Summary, Tick, read_collected, utc_text
from digitstudy.gate import (CHANCE, MINIMUM_CONTRACTS, MINIMUM_EDGE, SIGNIFICANCE, GateResult, best_contract, gate,
                             judge_contracts)
from digitstudy.payouts import DURATIONS, KINDS, Contract, PayoutTable, Source, read_table, table_path
from digitstudy.ladder import all_features, climb, default_models_folder, description, write_model
from digitstudy.models import Training
from digitstudy.split import Split, outcomes, split, usual_spacing

REPORTS = Path(__file__).resolve().parents[2] / "reports"


@dataclass(frozen=True)
class StudyData:
    """What every judgement in a run shares: the collected Ticks, their split and the payout table."""
    symbol: str
    pip_size: int
    summary: Summary
    spacing: int
    parts: Split
    table: PayoutTable

    def payouts(self, duration: int) -> dict[Contract, Decimal]:
        return {c: payout for c, (payout, _) in self.table.payouts.items() if c.duration == duration}

    @property
    def ticks(self) -> list[Tick]:
        return self.parts.training + [tick for period in self.parts.tests for tick in period]

    @property
    def test_period_bounds(self) -> list[range]:
        """Each test period as a range of positions in `ticks`."""
        bounds, start = [], len(self.parts.training)
        for period in self.parts.tests:
            bounds.append(range(start, start + len(period)))
            start += len(period)
        return bounds


def load_study(root: Path, symbol: str) -> StudyData:
    ticks, summary = read_collected(DayStore(root, symbol))
    pip_size = max(-int(tick.quote.as_tuple().exponent) for tick in ticks[:1000])   # quotes keep their pip size
    return StudyData(symbol, pip_size, summary, usual_spacing(ticks), split(ticks), read_table(root, symbol))


@dataclass(frozen=True)
class Judged:
    """One model or Strategy, at one Duration and setting, through the gate; or why it could not be judged."""
    name: str
    duration: int
    setting: str                             # e.g. "Differs, Timeline Length 1000"; empty for a model
    buys: str                                # what it buys, for the reader
    result: GateResult | None                # None: not judged
    not_judged: str = ""                     # why not
    reference: GateResult | None = None      # the same, with a rule relaxed, for reference only
    reference_label: str = ""
    log_losses: tuple[float, ...] = ()       # a model's test log-loss per period
    beats_simpler: bool | None = None        # a model's: it counts only if it beats every simpler model

    @property
    def counts(self) -> bool:
        """Passed the gate and, for a model of the ladder, beat the simpler models too."""
        return self.result is not None and self.result.passed and self.beats_simpler is not False

    @property
    def title(self) -> str:
        return f"{self.name}, Duration {self.duration}" + (f", {self.setting}" if self.setting else "")


def chance_baseline(data: StudyData) -> list[Judged]:
    """The chance baseline (every digit 10%) through the gate, for Durations 1 and 2."""
    judged = []
    for duration in DURATIONS:
        payouts = data.payouts(duration)
        if not payouts:
            judged.append(Judged("Chance baseline", duration, "", "nothing", None, "no payouts for this Duration yet",
                                 log_losses=tuple(math.log(10) for _ in data.parts.tests)))
            continue
        settled = data.parts.outcomes_in_test_periods(duration, data.spacing)
        predictions = [[CHANCE] * len(period) for period in settled]
        best = best_contract(CHANCE, payouts)
        assert best is not None
        judged.append(Judged(
            "Chance baseline", duration, "",
            f"{best.contract}, the best expected profit ({best.expected_profit:+.2%} of the Stake)",
            gate(predictions=predictions, outcomes=settled, payouts=payouts, minimum_edge=MINIMUM_EDGE),
            reference=gate(predictions=predictions, outcomes=settled, payouts=payouts, minimum_edge=-math.inf),
            reference_label="without the Minimum Edge, buying the best Contract on every Tick",
            log_losses=tuple(math.log(10) for _ in settled)))
    return judged


def contracts_text(contracts: set[Contract]) -> str:
    """E.g. "Differs 0–9, Over 2": each contract type's digits, a full run as a range."""
    parts = []
    for kind in KINDS:
        digits = sorted(c.digit for c in contracts if c.kind == kind)
        if not digits:
            continue
        consecutive = digits == list(range(digits[0], digits[-1] + 1))
        parts.append(f"{kind} {digits[0]}–{digits[-1]}" if consecutive and len(digits) > 2
                     else ", ".join(f"{kind} {d}" for d in digits))
    return ", ".join(parts)


def _judge_setting(data: StudyData, setting: Setting, wanted: list[Wanted | None], duration: int,
                   times: list[int], settled: list[int | None]) -> Judged:
    """One setting at one Duration: as the bar runs it (shortest Waiting Time) and, for reference, without the
    Waiting Time; not judged while any Contract it buys has no payout."""
    name = f"{setting.strategy} Strategy"
    label = f"{setting}, Waiting Time {BAR_WAITING_SECONDS // 60} minute"
    buys = RULES[setting.strategy].buys
    runs = [[[(wanted[i].for_duration(duration), settled[i]) for i in bought]  # type: ignore[union-attr]
             for bought in purchases_by_period(wanted, times, data.test_period_bounds, duration, waiting)]
            for waiting in (BAR_WAITING_SECONDS, 0)]
    payouts = data.payouts(duration)
    unpriced = {contract for run in runs for period in run for contract, _ in period} - set(payouts)
    if unpriced:
        return Judged(name, duration, label, buys, None, f"no payout yet for {contracts_text(unpriced)}")
    bar_run, rule_alone = (GateResult(tuple(judge_contracts(((c, d) for c, d in period if d is not None), payouts)
                                            for period in run)) for run in runs)
    return Judged(name, duration, label, buys, bar_run, reference=rule_alone,
                  reference_label="without the Waiting Time (still one Contract at a time): the rule alone")


def backtests(data: StudyData) -> list[Judged]:
    """
    The Double, Digit Drought and Over/Under Strategies replayed over the test periods (the Ticks before them fill the
    Tick Window), for Durations 1 and 2.
    """
    ticks = data.ticks
    digits = [tick.last_digit for tick in ticks]
    times = [tick.quote_time for tick in ticks]
    settled = {duration: outcomes(ticks, duration, data.spacing) for duration in DURATIONS}
    judged = []
    for setting in SETTINGS:
        wanted = decisions(setting, digits, start=data.test_period_bounds[0].start)
        judged += [_judge_setting(data, setting, wanted, duration, times, settled[duration]) for duration in DURATIONS]
    return judged


# ---- rendering ----------------------------------------------------------------------------------------------------


def _percent(value: float) -> str:
    return f"{value:.2%}"


def _data_lines(data: StudyData) -> list[str]:
    summary, parts = data.summary, data.parts
    lines = ["## Data", "",
             f"- **Period:** {summary.first_day} to {summary.last_day} (UTC), {summary.tick_count:,} Ticks of "
             f"{data.symbol}, one every {data.spacing} s as usual.",
             f"- **Gaps:** {len(summary.gaps)}, {sum(gap.seconds for gap in summary.gaps):,} s in all. A **Contract** "
             "whose **Duration** a gap falls within is not simulated.",
             f"- **Duplicates:** {len(summary.duplicates)}, each kept once. "
             f"**Missing days:** {', '.join(map(str, summary.missing_days)) or 'none'}.",
             f"- **Split:** training on the first 60% ({len(parts.training):,} Ticks, to "
             f"{utc_text(parts.training[-1].quote_time)} UTC); then three test periods, never seen in training:", ""]
    for number, period in enumerate(parts.tests, start=1):
        lines.append(f"  {number}. {len(period):,} Ticks, {utc_text(period[0].quote_time)} to "
                     f"{utc_text(period[-1].quote_time)} UTC")
    return lines


def _break_even_rows(table: PayoutTable) -> list[str]:
    rows = []
    for duration in DURATIONS:
        for kind in KINDS:
            rates = {c.digit: 1 / float(payout) for c, (payout, _) in table.payouts.items()
                     if c.kind == kind and c.duration == duration}
            if not rates:
                rows.append(f"| {kind} | {duration} | no payout yet |")
            elif max(rates.values()) - min(rates.values()) < 5e-5:
                rows.append(f"| {kind} | {duration} | {_percent(min(rates.values()))} |")
            else:
                each = ", ".join(f"{digit}: {_percent(rate)}" for digit, rate in sorted(rates.items()))
                rows.append(f"| {kind} | {duration} | {each} |")
    return rows


def _payout_lines(data: StudyData) -> list[str]:
    sources = Counter(source for _, source in data.table.payouts.values())
    return ["## Payouts", "",
            f"From `{table_path(Path(), data.symbol).name}`: {sources[Source.WON]} from won Contracts, "
            f"{sources[Source.EXPORT]} from the Demo price export, {len(data.table.missing)} missing. A missing "
            "**Contract** can't be bought in the simulation. Where one Duration buys several contract types, the gate "
            "holds the win rate against the average **Break-even Rate** of the Contracts bought.", "",
            "| Contract | Duration | Break-even Rate |", "|---|---|---|", *_break_even_rows(data.table)]


def _result_rows(result: GateResult) -> list[str]:
    rows = ["| Test period | Simulated Contracts | Wins | Win rate | Break-even Rate | p-value | Passed |",
            "|---|---:|---:|---:|---:|---:|---|"]
    for number, period in enumerate(result.periods, start=1):
        if period.contracts == 0:
            rows.append(f"| {number} | 0 | | | | | no |")
            continue
        rows.append(f"| {number} | {period.contracts:,} | {period.wins:,} | {_percent(period.win_rate)} | "
                    f"{_percent(period.break_even_rate)} | {period.p_value:.3g} | {'yes' if period.passed else 'no'} |")
    return rows


def _log_loss_lines(judged: Judged) -> list[str]:
    if not judged.log_losses:
        return []
    lines = [f"**Test log-loss** per period (lower is better; chance is {math.log(10):.4f}): "
             + ", ".join(f"{loss:.4f}" for loss in judged.log_losses) + "."]
    if judged.beats_simpler is not None:
        lines.append("**Beats the simpler models:** " + ("yes." if judged.beats_simpler else
                     "no (it must pass the gate and have a lower test log-loss than each of them in every period)."))
    return lines + [""]


def _judged_lines(judged: Judged) -> list[str]:
    lines = [f"### {judged.title}", "", f"Buys: {judged.buys}.", "", *_log_loss_lines(judged)]
    if judged.result is None:
        return lines + [f"**Not judged:** {judged.not_judged}.", ""]
    lines += [f"**The gate:** {'passed' if judged.result.passed else 'failed'}.", "", *_result_rows(judged.result), ""]
    if judged.reference is not None:
        lines += [f"For reference, {judged.reference_label}:", "", *_result_rows(judged.reference), ""]
    return lines


def _verdict_lines(judged: list[Judged], table: PayoutTable) -> list[str]:
    tried = [j for j in judged if j.result is not None]
    passed = [j for j in tried if j.counts]
    lines = ["## Verdict", ""]
    if passed:
        lines.append("**Verdict: passed the gate:** " + "; ".join(j.title for j in passed) + ". Check the payout "
                     "table first: a payout above Deriv's real one would explain a pass.")
    else:
        priced = sorted({f"{c.kind} at Duration {c.duration}" for c in table.payouts})
        lines.append(f"**Verdict: no edge found.** None of the {len(tried)} judged beat its **Break-even Rate** in "
                     f"all three test periods. Judged on the priced Contracts only: {', '.join(priced) or 'none'}.")
    relaxed = [j for j in tried if j.reference is not None and j.reference.passed]
    if any(j.reference is not None for j in tried):
        lines += ["", "For reference only, with a rule relaxed (see each section), "
                      + ("these passed: " + "; ".join(j.title for j in relaxed) + "." if relaxed
                         else "none passed either.")]
    not_judged = [j for j in judged if j.result is None]
    if not_judged:
        lines += ["", "**Not judged:**", "", *(f"- {j.title}: {j.not_judged}." for j in not_judged)]
    if table.missing:
        lines += ["", f"{len(table.missing)} Contracts have no payout. Run **Export payout table (Demo)** in the bar, "
                      "then `digitstudy payouts`, to price them."]
    return lines


def _introduction(data: StudyData) -> str:
    shortest = min(period[-1].quote_time - period[0].quote_time for period in data.parts.tests)
    most = shortest // BAR_WAITING_SECONDS
    return (
        "Each model and **Strategy** below is judged on three test periods it never saw. The chance baseline gives "
        "every digit 10%: it is the yardstick every model must beat. For each test **Tick** it \"buys\" the "
        "**Contract** with the best expected profit if that clears the **Minimum Edge**. The model ladder (frequency "
        "counts, a logistic model on the features, a GRU over the last 100 digits) is trained on the training Ticks "
        "only and buys the same way; a model counts only if it also has a lower test log-loss than every simpler "
        "model in every period. The Double, Digit Drought and "
        "Over/Under **Strategies** are replayed with the bar's rules: its **Tick Window** of 1000 **Ticks**, one "
        f"**Contract** at a time and the **Waiting Time**, at its shortest ({BAR_WAITING_SECONDS // 60} minute). "
        f"Even so, a test period holds at most about {most:,} of their **Contracts**"
        + (f", below the gate's {MINIMUM_CONTRACTS:,}: as the bar runs them, the **Strategies** can't pass"
           if most < MINIMUM_CONTRACTS else "")
        + ". The reference without the **Waiting Time** judges each rule itself.")


def render(data: StudyData, judged: list[Judged], *, title: str, today: date) -> str:
    lines = [f"# {title}", "", f"Written {today.isoformat()} by `digitstudy report`. {_introduction(data)}", "",
             *_data_lines(data), "", *_payout_lines(data), "",
             "## Results", "",
             f"The gate: in each of the three test periods at least {MINIMUM_CONTRACTS:,} simulated Contracts, a win "
             f"rate above the **Break-even Rate** and a one-sided binomial p < {SIGNIFICANCE}. "
             f"**Minimum Edge:** {MINIMUM_EDGE:.0%} of the Stake.", ""]
    for one in judged:
        lines += _judged_lines(one)
    return "\n".join(lines + _verdict_lines(judged, data.table)) + "\n"


def model_ladder(data: StudyData, *, training: Training, models: Path, report: str, today: date) -> list[Judged]:
    """Trains, judges and exports each model of the ladder for Durations 1 and 2."""
    ticks = data.ticks
    matrix = all_features(ticks, data.pip_size)
    judged = []
    for duration in DURATIONS:
        payouts = data.payouts(duration)
        for step in climb(parts=data.parts, spacing=data.spacing, duration=duration, payouts=payouts, matrix=matrix,
                          training=training):
            stem = f"{data.symbol}-{duration}t-{step.model.name}"
            write_model(models, stem, step.model, description(
                symbol=data.symbol, duration=duration, model=step.model, gate_result=step.result,
                not_judged=step.not_judged, beats_simpler=step.beats_simpler, parts=data.parts, report=report,
                written=today))
            judged.append(Judged(
                step.model.title, duration, "",
                f"its best Contract by expected profit, if that clears the Minimum Edge (saved as {stem}.onnx)",
                step.result, step.not_judged, log_losses=step.log_losses, beats_simpler=step.beats_simpler))
    return judged


def study_report(*, root: Path, symbol: str, reports: Path = REPORTS, today: date, training: Training = Training(),
                 models: Path | None = None) -> Path:
    """Runs the chance baseline, the model ladder and the backtests through the gate, saves the models and writes the
    report; returns its path."""
    data = load_study(root, symbol)
    name = f"{today.isoformat()}-study-{symbol}.md"
    ladder = model_ladder(data, training=training, models=models or default_models_folder(), report=name, today=today)
    text = render(data, chance_baseline(data) + ladder + backtests(data), title=f"The digit study on {symbol}",
                  today=today)
    reports.mkdir(parents=True, exist_ok=True)
    path = reports / name
    path.write_text(text, encoding="utf-8")
    return path
