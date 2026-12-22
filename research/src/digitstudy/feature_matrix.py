"""The features of many Ticks at once, for training and judging the models (docs/specs/model-strategy.md,
"Target and model ladder").

features.features() is the definition, one Tick at a time, as the bar computes it; this computes the same values for a
whole range of Ticks with cumulative sums, fast enough for a million Ticks. tests/test_feature_matrix.py holds it to
features() exactly, on the test vectors and on random Ticks.
"""

from __future__ import annotations

from collections.abc import Sequence
from decimal import Decimal

import torch

from digitstudy.collector import Tick
from digitstudy.features import (AVERAGE_PERIODS, DOUBLES_LENGTH, FREQUENCY_LENGTHS, LAST_DIGITS, NO_DIGIT,
                                 PRICE_CHANGES, SIZE, WINDOW)


def _with_zero_row(values: torch.Tensor) -> torch.Tensor:
    """Cumulative sums with a leading zero: row j sums the rows before j."""
    return torch.cat([torch.zeros((1, *values.shape[1:]), dtype=values.dtype), values.cumsum(0)])


def _round_away_from_zero(total: torch.Tensor, count: torch.Tensor) -> torch.Tensor:
    """total / count rounded half away from zero, in whole numbers; 0 where count is 0."""
    safe = count.clamp(min=1)
    rounded = torch.div(2 * total.abs() + safe, 2 * safe, rounding_mode="floor") * total.sign()
    return torch.where(count > 0, rounded, torch.zeros_like(rounded))


def _jump_average(jumps: torch.Tensor, chosen: torch.Tensor, newest: torch.Tensor, first: torch.Tensor,
                  period: int) -> torch.Tensor:
    """The average of the newest `period` chosen Digit Jumps onto Ticks in (first, newest]."""
    rank = _with_zero_row(chosen.long())                       # chosen jumps onto Ticks before j
    by_rank = _with_zero_row(jumps[chosen])                    # sums of the first r chosen jumps
    upto = rank[newest + 1]
    count = torch.clamp(upto - rank[first + 1], max=period)
    return _round_away_from_zero(by_rank[upto] - by_rank[upto - count], count)


def feature_matrix(ticks: Sequence[Tick], pip_size: int, start: int, stop: int) -> torch.Tensor:
    """The features of each Tick in [start, stop), as features.features() gives them: an int32 tensor, one row each."""
    digits = torch.tensor([tick.last_digit for tick in ticks], dtype=torch.long)
    newest = torch.arange(start, stop)
    held = torch.clamp(newest + 1, max=WINDOW)
    first = newest - held + 1
    columns: list[torch.Tensor] = [held[:, None]]

    one_hot = torch.nn.functional.one_hot(digits, 10)
    counts = _with_zero_row(one_hot)
    for length in FREQUENCY_LENGTHS:
        columns.append(counts[newest + 1] - counts[newest + 1 - torch.clamp(held, max=length)])

    is_double = torch.zeros(len(digits), dtype=torch.long)
    is_double[1:] = (digits[1:] == digits[:-1]).long()
    doubles = _with_zero_row(one_hot * is_double[:, None])
    columns.append(doubles[newest + 1] - doubles[newest + 2 - torch.clamp(held, max=DOUBLES_LENGTH)])

    positions = torch.arange(len(digits))[:, None].expand(-1, 10)
    last_seen = torch.where(one_hot > 0, positions, torch.full_like(positions, -1)).cummax(0).values[newest]
    columns.append(torch.where(last_seen >= first[:, None], newest[:, None] - last_seen, held[:, None]))

    jumps = torch.zeros(len(digits), dtype=torch.long)
    jumps[1:] = digits[1:] - digits[:-1]
    has_jump = torch.arange(len(digits)) >= 1
    for period in AVERAGE_PERIODS:
        columns.append(torch.stack([_jump_average(jumps, has_jump & (jumps >= 0), newest, first, period),
                                    _jump_average(jumps, has_jump & (jumps <= 0), newest, first, period)], dim=1))

    pip = Decimal(10) ** pip_size
    changes = torch.tensor([0] + [int((b.quote - a.quote) * pip) for a, b in zip(ticks, ticks[1:])], dtype=torch.long)
    onto = newest[:, None] - torch.arange(PRICE_CHANGES)[None, :]            # the Tick each change ends on, newest first
    columns.append(torch.where(onto - 1 >= first[:, None], changes[onto.clamp(min=0)], 0))

    at = newest[:, None] - (LAST_DIGITS - 1) + torch.arange(LAST_DIGITS)[None, :]   # oldest first
    columns.append(torch.where(at >= first[:, None], digits[at.clamp(min=0)], NO_DIGIT))

    matrix = torch.cat(columns, dim=1).to(torch.int32)
    assert matrix.shape[1] == SIZE
    return matrix
