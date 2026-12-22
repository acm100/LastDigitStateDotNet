"""The collected Ticks split in time (training first, then three test periods), and each Tick's outcome."""

from __future__ import annotations

import statistics
from dataclasses import dataclass

from digitstudy.collector import Tick

TRAINING_SHARE = 0.6
TEST_PERIODS = 3


@dataclass(frozen=True)
class Split:
    training: list[Tick]
    tests: tuple[list[Tick], ...]  # consecutive, after the training Ticks

    def training_outcomes(self, duration: int, spacing: int) -> list[int | None]:
        """The training Ticks' outcomes, from training Ticks only: the last ones, which would settle on a test Tick,
        have none."""
        return outcomes(self.training, duration, spacing)

    def outcomes_in_test_periods(self, duration: int, spacing: int) -> list[list[int | None]]:
        """Each test period's outcomes; a period's last Ticks settle in the next period, which is also unseen."""
        joined = [tick for period in self.tests for tick in period]
        settled = outcomes(joined, duration, spacing)
        result, start = [], 0
        for period in self.tests:
            result.append(settled[start:start + len(period)])
            start += len(period)
        return result


def split(ticks: list[Tick], training_share: float = TRAINING_SHARE, test_periods: int = TEST_PERIODS) -> Split:
    """The first 60% of the Ticks (in time order) for training; the rest in three consecutive, near-equal periods."""
    training_end = round(len(ticks) * training_share)
    rest = len(ticks) - training_end
    tests, start = [], training_end
    for period in range(test_periods):
        size = rest // test_periods + (1 if period < rest % test_periods else 0)
        tests.append(ticks[start:start + size])
        start += size
    return Split(ticks[:training_end], tuple(tests))


def usual_spacing(ticks: list[Tick]) -> int:
    """The median interval between Ticks: 2 s on R_100."""
    return int(statistics.median(b.quote_time - a.quote_time for a, b in zip(ticks, ticks[1:]))) if len(ticks) > 1 else 0


def outcomes(ticks: list[Tick], duration: int, spacing: int | None = None) -> list[int | None]:
    """
    For a Contract bought on each Tick, the Last Digit it settles on: that of the Tick ending its Duration, counted
    from the Tick after the purchase as Deriv does. None where the Ticks run out or a gap falls within the Duration,
    since the Ticks Deriv settled on are not all in the data.
    """
    spacing = usual_spacing(ticks) if spacing is None else spacing
    longer = [b.quote_time - a.quote_time > spacing for a, b in zip(ticks, ticks[1:])]  # a gap after Tick i
    result: list[int | None] = []
    for i in range(len(ticks)):
        end = i + duration
        result.append(ticks[end].last_digit if end < len(ticks) and not any(longer[i:end]) else None)
    return result
