"""Splitting the collected Ticks in time, and the outcome each test Tick's Contract settles on (ticket 03)."""

from decimal import Decimal

from digitstudy.collector import Tick
from digitstudy.split import outcomes, split


def ticks_every_two_seconds(digits, first=1_000_000):
    return [Tick(first + 2 * i, Decimal(f"100.0{d}"), d) for i, d in enumerate(digits)]


def test_training_takes_the_first_60_percent_and_never_sees_a_test_Tick():
    ticks = ticks_every_two_seconds([i % 10 for i in range(1_000)])

    parts = split(ticks)

    assert len(parts.training) == 600
    assert [len(period) for period in parts.tests] == [134, 133, 133]
    assert parts.training + [t for period in parts.tests for t in period] == ticks   # in time order, nothing lost
    last_training = parts.training[-1].quote_time
    assert all(t.quote_time > last_training for period in parts.tests for t in period)
    assert parts.tests[0][-1].quote_time < parts.tests[1][0].quote_time < parts.tests[2][0].quote_time


def test_the_outcome_is_the_Last_Digit_of_the_Tick_that_ends_the_Duration():
    ticks = ticks_every_two_seconds([3, 1, 4, 1, 5, 9, 2, 6])

    assert outcomes(ticks, duration=1) == [1, 4, 1, 5, 9, 2, 6, None]      # bought on a Tick, settled on the next
    assert outcomes(ticks, duration=2) == [4, 1, 5, 9, 2, 6, None, None]   # ...or on the one after


def test_a_gap_hides_the_outcome_of_a_Contract_it_falls_within():
    ticks = ticks_every_two_seconds([3, 1, 4, 1, 5, 9])
    ticks[3:] = [Tick(t.quote_time + 60, t.quote, t.last_digit) for t in ticks[3:]]   # a minute missing before the 4th

    assert outcomes(ticks, duration=1) == [1, 4, None, 5, 9, None]
    assert outcomes(ticks, duration=2) == [4, None, None, 9, None, None]


def test_no_training_outcome_comes_from_a_test_Tick():
    ticks = ticks_every_two_seconds([1] * 600 + [7] * 400)   # every test Tick ends in 7, no training Tick does

    parts = split(ticks)

    for duration in (1, 2):
        settled = parts.training_outcomes(duration, spacing=2)
        assert 7 not in settled and settled[-duration:] == [None] * duration
        assert [len(period) for period in parts.outcomes_in_test_periods(duration, spacing=2)] == [134, 133, 133]
