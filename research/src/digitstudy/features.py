"""The features a model sees (docs/specs/model-strategy.md, "Features"; ADR 0005).

Written once here and once in the bar (LastDigit.Core.ModelFeatures), and proven the same by the committed, hand-checked
research/feature-test-vectors.json. Every value is a whole number, so both languages agree exactly. Each is computed
from the bar's Tick Window as it stands at the newest Tick: that Tick and up to 999 before it, never a later one.
Change any feature and bump FEATURE_VERSION (here, in ModelFeatures.cs and in the test vector file).
"""

from __future__ import annotations

import math
from collections.abc import Sequence
from decimal import Decimal

from digitstudy.collector import Tick

FEATURE_VERSION = 1
WINDOW = 1000  # the bar's Tick Window
FREQUENCY_LENGTHS = (50, 100, 250, 1000)
DOUBLES_LENGTH = 100
AVERAGE_PERIODS = (5, 20)
PRICE_CHANGES = 10
LAST_DIGITS = 100
NO_DIGIT = -1  # in last_digits_100, before the first Tick held

LAYOUT: tuple[tuple[str, int], ...] = (
    ("held", 1),                                      # Ticks in the Tick Window
    *((f"digit_counts_{n}", 10) for n in FREQUENCY_LENGTHS),  # per digit, over the newest n Ticks
    ("doubles_100", 10),                              # Doubles per digit, both Ticks among the newest 100
    ("ticks_since", 10),                              # Ticks since each digit last ended one; all held if never
    ("jump_volatility", 4),                           # upward and downward average at Average Period 5, then 20
    ("price_changes_10", 10),                         # quote changes in pips, newest first; 0 before the first Tick
    ("last_digits_100", 100),                         # the newest 100 Last Digits, oldest first, NO_DIGIT padded
)
SIZE = sum(size for _, size in LAYOUT)


def window_start(newest: int) -> int:
    """The oldest Tick in the Tick Window when `newest` is the newest."""
    return max(0, newest - WINDOW + 1)


def round_away_from_zero(value: float) -> int:
    return int(math.copysign(math.floor(abs(value) + 0.5), value))


def jump_averages(digits: Sequence[int], first: int, newest: int, period: int) -> tuple[int, int]:
    """
    The Jump Volatility at the newest Tick, over the Ticks from `first`: the average of the newest `period` Digit Jumps
    that are 0 or more, and of those 0 or less, each rounded half away from zero (0 with none), as JumpVolatility.cs.
    """
    up: list[int] = []
    down: list[int] = []
    for k in range(newest, first, -1):   # the jump onto Tick k, newest first
        jump = digits[k] - digits[k - 1]
        if jump >= 0 and len(up) < period:
            up.append(jump)
        if jump <= 0 and len(down) < period:
            down.append(jump)
        if len(up) == period and len(down) == period:
            break
    return tuple(round_away_from_zero(sum(j) / len(j)) if j else 0 for j in (up, down))  # type: ignore[return-value]


def features(ticks: Sequence[Tick], pip_size: int, newest: int) -> list[int]:
    """The feature vector for the Tick at `newest`, in LAYOUT order. Digit Frequencies are given as counts (with the
    Ticks held), so every value is a whole number."""
    held_ticks = ticks[window_start(newest):newest + 1]   # the Tick Window; positions below are within it
    digits = [tick.last_digit for tick in held_ticks]
    held = len(digits)
    last = held - 1
    values = [held]

    for length in FREQUENCY_LENGTHS:
        counts = [0] * 10
        for digit in digits[held - min(length, held):]:
            counts[digit] += 1
        values += counts

    doubles = [0] * 10
    for k in range(held - min(DOUBLES_LENGTH, held) + 1, held):
        if digits[k] == digits[k - 1]:
            doubles[digits[k]] += 1
    values += doubles

    since = [held] * 10
    for k in range(last, -1, -1):
        if since[digits[k]] == held:
            since[digits[k]] = last - k
    values += since

    for period in AVERAGE_PERIODS:
        values += jump_averages(digits, 0, last, period)

    pip = Decimal(10) ** pip_size
    values += [int((held_ticks[k].quote - held_ticks[k - 1].quote) * pip) if k >= 1 else 0
               for k in range(last, last - PRICE_CHANGES, -1)]

    values += [NO_DIGIT] * (LAST_DIGITS - min(LAST_DIGITS, held)) + digits[held - min(LAST_DIGITS, held):]
    return values
