"""The bar's three Strategies replayed over the collected Ticks (docs/specs/model-strategy.md, "Backtests").

The rules follow the C# StrategyViewModel and JumpVolatility exactly, on the bar's **Tick Window** of 1000 Ticks:
- **Double:** a Tick ending in the Least Frequent Digit (over the Timeline Length Ticks before it) buys on that digit
  if it has a Double among them and was absent for the Minimum Absence.
- **Digit Drought:** any Tick buys on the Least Frequent Digit over the newest Timeline Length Ticks, unless it is a
  Jump Landing at the Strategy's own Average Period.
- **Over/Under:** Over 2 when 0, 1 and 2 are each less frequent than every other digit over the newest Timeline Length
  Ticks, Under 7 when 7, 8 and 9 are; a tie buys nothing.
`decisions` says what a Strategy wants on each Tick; `schedule` adds one Contract at a time and the Waiting Time.

Gaps in the data need no rule of their own: the bar pauses only while no Tick has come for 5 s, acts on the first
Tick after, and stops only after a minute without one; the collected gaps are all shorter. A Contract whose Duration
a gap falls within has no known outcome and is left out of the judging (split.outcomes).
"""

from __future__ import annotations

import math
from collections.abc import Callable, Sequence
from dataclasses import dataclass
from typing import NamedTuple

from digitstudy.payouts import Contract

DOUBLE = "Double"
DROUGHT = "Digit Drought"
OVER_UNDER = "Over/Under"
WINDOW = 1000  # the bar's Tick Window
NOT_A_DOUBLE = -1


class Wanted(NamedTuple):
    """What a Strategy wants to buy on a Tick: the contract type and predicted digit; the run sets the Duration."""
    kind: str
    digit: int

    def for_duration(self, duration: int) -> Contract:
        return Contract(self.kind, self.digit, duration)


@dataclass(frozen=True)
class Setting:
    """A Strategy and the settings its rule uses (the Stake, Win Compounding and Loss Limit don't change what it buys)."""
    strategy: str
    kind: str = "Differs"         # Differs or Matches, for the Double and Digit Drought Strategies
    timeline_length: int = 1000
    minimum_absence: int = 5      # the Double Strategy's
    average_period: int = 5       # the Digit Drought Strategy's

    def __str__(self) -> str:
        return ", ".join(RULES[self.strategy].label(self))


class _RollingCounts:
    """How many of values[lo:hi] equal each digit 0-9 (other values are not counted), for a range that only moves
    forward."""

    def __init__(self, values: Sequence[int]):
        self._values, self.lo, self.hi, self.counts = values, 0, 0, [0] * 10

    def move_to(self, lo: int, hi: int) -> list[int]:
        if lo >= self.hi:  # no overlap: start afresh
            self.lo = self.hi = lo
            self.counts = [0] * 10
        while self.hi < hi:
            if 0 <= (v := self._values[self.hi]) <= 9:
                self.counts[v] += 1
            self.hi += 1
        while self.lo < lo:
            if 0 <= (v := self._values[self.lo]) <= 9:
                self.counts[v] -= 1
            self.lo += 1
        return self.counts


def _least_frequent(counts: list[int]) -> int:
    """The digit with the fewest Ticks; the smallest on a tie."""
    return min(range(10), key=lambda d: (counts[d], d))


def _are_least_frequent(counts: list[int], first: int, last: int) -> bool:
    inside = max(counts[first:last + 1])
    return all(inside < counts[d] for d in range(10) if not first <= d <= last)


def _round_away_from_zero(value: float) -> int:
    return int(math.copysign(math.floor(abs(value) + 0.5), value))


def jump_landings(digits: Sequence[int], window_start: int, newest: int, period: int) -> set[int]:
    """The digits a Digit Jump of the newest upward or downward average (at `period`) reaches from the newest Tick,
    the jumps taken within the Tick Window, as JumpVolatility.JumpLandings."""
    up: list[int] = []
    down: list[int] = []
    for k in range(newest, window_start, -1):   # the jump onto Tick k, newest first
        jump = digits[k] - digits[k - 1]
        if jump >= 0 and len(up) < period:
            up.append(jump)
        if jump <= 0 and len(down) < period:
            down.append(jump)
        if len(up) == period and len(down) == period:
            break
    last = digits[newest]
    landings = set()
    for jumps in (up, down):
        landing = last + (_round_away_from_zero(sum(jumps) / len(jumps)) if jumps else 0)
        if 0 <= landing <= 9:
            landings.add(landing)
    return landings


def _window_start(i: int) -> int:
    """The oldest Tick in the Tick Window when Tick i is the newest."""
    return max(0, i - WINDOW + 1)


def _double(setting: Setting, digits: Sequence[int], start: int) -> list[Wanted | None]:
    wanted: list[Wanted | None] = [None] * len(digits)
    counts = _RollingCounts(digits)
    # Each Double counted on its second Tick, by its digit.
    double_counts = _RollingCounts([d if k and d == digits[k - 1] else NOT_A_DOUBLE for k, d in enumerate(digits)])
    for i in range(start, len(digits)):
        length = min(setting.timeline_length, i - _window_start(i))   # the Ticks before the newest
        if length < setting.minimum_absence:
            continue
        first = i - length
        digit = _least_frequent(counts.move_to(first, i))
        if (digits[i] == digit and double_counts.move_to(first + 1, i)[digit] > 0
                and digit not in digits[i - setting.minimum_absence:i]):
            wanted[i] = Wanted(setting.kind, digit)
    return wanted


def _newest_counts(setting: Setting, digits: Sequence[int], start: int):
    """For each Tick from `start`: its index, how many Ticks the Tick Window holds, and the digit counts over the
    newest Timeline Length of them."""
    counts = _RollingCounts(digits)
    for i in range(start, len(digits)):
        held = i - _window_start(i) + 1
        length = min(setting.timeline_length, held)
        yield i, held, counts.move_to(i - length + 1, i + 1)


def _drought(setting: Setting, digits: Sequence[int], start: int) -> list[Wanted | None]:
    wanted: list[Wanted | None] = [None] * len(digits)
    for i, held, counts in _newest_counts(setting, digits, start):
        if held < 2:
            continue
        digit = _least_frequent(counts)
        if digit not in jump_landings(digits, _window_start(i), i, setting.average_period):
            wanted[i] = Wanted(setting.kind, digit)
    return wanted


def _over_under(setting: Setting, digits: Sequence[int], start: int) -> list[Wanted | None]:
    wanted: list[Wanted | None] = [None] * len(digits)
    for i, _, counts in _newest_counts(setting, digits, start):
        if _are_least_frequent(counts, 0, 2):
            wanted[i] = Wanted("Over", 2)
        elif _are_least_frequent(counts, 7, 9):
            wanted[i] = Wanted("Under", 7)
    return wanted


@dataclass(frozen=True)
class Rule:
    """One Strategy: what it buys on each Tick, its settings as the report names them, and what it buys in words."""
    decide: Callable[[Setting, Sequence[int], int], list[Wanted | None]]
    label: Callable[[Setting], list[str]]
    buys: str


RULES: dict[str, Rule] = {
    DOUBLE: Rule(_double, lambda s: [s.kind, f"Timeline Length {s.timeline_length}",
                                     f"Minimum Absence {s.minimum_absence}"],
                 "the Least Frequent Digit when a Tick ends in it after a Double"),
    DROUGHT: Rule(_drought, lambda s: [s.kind, f"Timeline Length {s.timeline_length}",
                                       f"Average Period {s.average_period}"],
                  "the Least Frequent Digit on any Tick, unless it is a Jump Landing"),
    OVER_UNDER: Rule(_over_under, lambda s: [f"Timeline Length {s.timeline_length}"],
                     "Over 2 when 0–2 are the least frequent digits, Under 7 when 7–9 are"),
}


def decisions(setting: Setting, digits: Sequence[int], start: int = 0) -> list[Wanted | None]:
    """What the Strategy would buy on each Tick from `start` on (None before it), each judged on the Tick Window
    holding that Tick and the up to 999 before it."""
    return RULES[setting.strategy].decide(setting, digits, start)


def schedule(wanted: Sequence[Wanted | None], quote_times: Sequence[int], start: int, stop: int, duration: int,
             waiting_seconds: int) -> list[int]:
    """
    The Ticks in [start, stop) the Strategy buys on: one Contract at a time (bought on a Tick, settled on the Tick
    ending its Duration), and after each the Waiting Time from that Tick's Quote Time, as the bar does.
    """
    bought = []
    busy_until = -1
    next_allowed = -math.inf
    for i in range(start, stop):
        if i <= busy_until or quote_times[i] < next_allowed or wanted[i] is None:
            continue
        bought.append(i)
        busy_until = i + duration
        next_allowed = quote_times[busy_until] + waiting_seconds if busy_until < len(quote_times) else math.inf
    return bought


# ---- the backtests in the study --------------------------------------------------------------------------------------

BAR_WAITING_SECONDS = 60  # the shortest Waiting Time the bar allows, so the most Contracts a run can buy
SETTINGS: tuple[Setting, ...] = (
    *(Setting(DOUBLE, kind=kind, minimum_absence=absence) for kind in ("Differs", "Matches") for absence in (5, 10)),
    *(Setting(DROUGHT, kind=kind, average_period=period) for kind in ("Differs", "Matches") for period in (5, 20)),
    *(Setting(OVER_UNDER, timeline_length=length) for length in (100, 1000)),
)


def purchases_by_period(wanted: Sequence[Wanted | None], quote_times: Sequence[int], period_bounds: Sequence[range],
                        duration: int, waiting_seconds: int) -> list[list[int]]:
    """The Ticks bought on, replayed through all test periods in one run (so a Contract open at a period's end holds
    the next one back), grouped by the period they fall in."""
    bought = schedule(wanted, quote_times, period_bounds[0].start, period_bounds[-1].stop, duration, waiting_seconds)
    return [[i for i in bought if i in bounds] for bounds in period_bounds]
