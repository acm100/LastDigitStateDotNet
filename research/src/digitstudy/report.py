"""The study's reports (docs/specs/model-strategy.md, "Reports"): markdown, committed in research/reports.

A report holds no personal data: the data folder is named only by its file names, never by its path.
"""

from __future__ import annotations

import math
from collections import Counter
from collections.abc import Sequence
from datetime import date, datetime, timedelta, timezone
from decimal import Decimal
from pathlib import Path

from digitstudy.collector import DayStore, Summary, Tick, summarize
from digitstudy.gate import (CHANCE, MINIMUM_CONTRACTS, MINIMUM_EDGE, SIGNIFICANCE, GateResult, Probabilities,
                             best_contract, gate)
from digitstudy.payouts import DURATIONS, Key, PayoutTable, Source, read_table, table_path
from digitstudy.split import Split, outcomes, split, usual_spacing

REPORTS = Path(__file__).resolve().parents[2] / "reports"


def collected_ticks(store: DayStore) -> tuple[list[Tick], Summary]:
    """Every finished day's Ticks, in time order, with the collector's summary of them."""
    finished = store.finished()
    if not finished:
        raise ValueError(f"no collected days for {store.symbol}: run `digitstudy collect` first")
    first, last = min(finished), max(finished)
    days = [first + timedelta(days=i) for i in range((last - first).days + 1)]
    ticks = [tick for day in days if day in finished for tick in store.read(day)]
    return ticks, summarize(store, days, finished)


def test_outcomes(parts: Split, duration: int, spacing: int) -> list[list[int | None]]:
    """Each test period's outcomes; the last Ticks of a period settle in the next, which is also unseen."""
    joined = [tick for period in parts.tests for tick in period]
    settled = outcomes(joined, duration, spacing)
    result, start = [], 0
    for period in parts.tests:
        result.append(settled[start:start + len(period)])
        start += len(period)
    return result


def _utc(seconds: int) -> str:
    return datetime.fromtimestamp(seconds, timezone.utc).strftime("%Y-%m-%d %H:%M")


def _percent(value: float) -> str:
    return f"{value:.2%}"


def _break_even_rows(payouts: dict[Key, tuple[Decimal, Source]]) -> list[str]:
    rows = []
    for duration in DURATIONS:
        for kind in ("Differs", "Matches", "Over", "Under"):
            rates = {key[1]: 1 / float(payout) for key, (payout, _) in payouts.items()
                     if key[0] == kind and key[2] == duration}
            if not rates:
                rows.append(f"| {kind} | {duration} | no payout yet |")
            elif max(rates.values()) - min(rates.values()) < 5e-5:
                rows.append(f"| {kind} | {duration} | {_percent(min(rates.values()))} |")
            else:
                each = ", ".join(f"{digit}: {_percent(rate)}" for digit, rate in sorted(rates.items()))
                rows.append(f"| {kind} | {duration} | {each} |")
    return rows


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


def _bought(predictions: Probabilities, payouts: dict[Key, Decimal]) -> str:
    """Which Contract the baseline buys, for the reader: chance always picks the same one."""
    choice = best_contract(predictions, payouts)
    if choice is None:
        return "nothing (no payout for this Duration yet)"
    kind, digit, _ = choice.key
    return f"{kind} {digit}, expected profit {choice.expected_profit:+.2%} of the Stake"


def chance_baseline_report(*, root: Path, symbol: str, reports: Path = REPORTS, today: date) -> Path:
    """Runs the chance baseline through the gate for Durations 1 and 2 and writes the report; returns its path."""
    store = DayStore(root, symbol)
    ticks, summary = collected_ticks(store)
    table: PayoutTable = read_table(root, symbol)
    parts = split(ticks)
    spacing = usual_spacing(ticks)

    lines = [f"# The chance baseline on {symbol}", "",
             f"Written {today.isoformat()} by `digitstudy report`. The chance baseline gives every digit 10%: it is "
             "the yardstick every model in the ladder must beat. For each test **Tick** it \"buys\" the **Contract** "
             "with the best expected profit if that clears the **Minimum Edge**, and the gate judges the result "
             "(docs/specs/model-strategy.md, \"Gate\").", ""]

    gaps_seconds = sum(gap.seconds for gap in summary.gaps)
    lines += ["## Data", "",
              f"- **Period:** {summary.first_day} to {summary.last_day} (UTC), {summary.tick_count:,} Ticks of "
              f"{symbol}, one every {spacing} s as usual.",
              f"- **Gaps:** {len(summary.gaps)}, {gaps_seconds:,} s in all. A **Contract** whose **Duration** a gap "
              "falls within is not simulated.",
              f"- **Duplicates:** {len(summary.duplicates)}, each kept once. "
              f"**Missing days:** {', '.join(map(str, summary.missing_days)) or 'none'}.",
              f"- **Split:** training on the first 60% ({len(parts.training):,} Ticks, to "
              f"{_utc(parts.training[-1].quote_time)}); then three test periods, never seen in training:", ""]
    for number, period in enumerate(parts.tests, start=1):
        lines.append(f"  {number}. {len(period):,} Ticks, {_utc(period[0].quote_time)} to "
                     f"{_utc(period[-1].quote_time)} UTC")

    sources = Counter(source for _, source in table.payouts.values())
    lines += ["", "## Payouts", "",
              f"From `{table_path(root, symbol).name}`: {sources[Source.WON]} from won Contracts, "
              f"{sources[Source.EXPORT]} from the Demo price export, {len(table.missing)} missing. "
              "A missing **Contract** can't be bought in the simulation.", "",
              "| Contract | Duration | Break-even Rate |", "|---|---|---|", *_break_even_rows(table.payouts), ""]

    verdicts = []
    lines += ["## Results", "",
              f"The gate: in each of the three test periods at least {MINIMUM_CONTRACTS:,} simulated Contracts, a win "
              f"rate above the **Break-even Rate** and a one-sided binomial p < {SIGNIFICANCE}. "
              f"**Minimum Edge:** {MINIMUM_EDGE:.0%} of the Stake.", ""]
    for duration in DURATIONS:
        payouts = {key: payout for key, (payout, _) in table.payouts.items() if key[2] == duration}
        settled = test_outcomes(parts, duration, spacing)
        predictions: list[Sequence[Probabilities]] = [[CHANCE] * len(period) for period in parts.tests]
        judged = gate(predictions=predictions, outcomes=settled, payouts=payouts, minimum_edge=MINIMUM_EDGE)
        reference = gate(predictions=predictions, outcomes=settled, payouts=payouts, minimum_edge=-math.inf)
        verdicts.append((duration, judged.passed))
        lines += [f"### Duration {duration}", "",
                  f"Best Contract by expected profit: {_bought(CHANCE, payouts)}.", "",
                  f"**With the Minimum Edge** (the gate): {'passed' if judged.passed else 'failed'}.", "",
                  *_result_rows(judged), "",
                  "**For reference, without the Minimum Edge** (buying the best Contract on every Tick):", "",
                  *_result_rows(reference), ""]

    passed = [duration for duration, ok in verdicts if ok]
    lines += ["## Verdict", ""]
    if passed:
        lines.append(f"**Verdict: the chance baseline passed the gate for Duration {', '.join(map(str, passed))}.** "
                     "Chance can't beat a fair price, so check the payout table: a payout above Deriv's real one "
                     "would explain it.")
    else:
        lines.append("**Verdict: no edge found.** Guessing every digit at 10% beats no **Break-even Rate**, as "
                     "expected: Deriv's payouts are below fair odds. This is the line every model must clear.")
    if table.missing:
        lines += ["", f"{len(table.missing)} Contracts had no payout and were left out. Run **Export payout table "
                      "(Demo)** in the bar, then `digitstudy payouts`, to price them."]

    reports.mkdir(parents=True, exist_ok=True)
    path = reports / f"{today.isoformat()}-chance-baseline-{symbol}.md"
    path.write_text("\n".join(lines) + "\n", encoding="utf-8")
    return path
