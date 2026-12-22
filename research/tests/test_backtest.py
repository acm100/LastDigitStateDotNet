"""The existing Strategies replayed in Python (ticket 04), on the Tick sequences the C# Strategy view-model tests use
(tests/LastDigit.Tests/Presentation/StrategyViewModelTests.cs): each must buy on the same Ticks, the same Contracts."""

import pytest

from digitstudy.backtest import DOUBLE, DROUGHT, OVER_UNDER, Setting, decisions, jump_landings, schedule

FILLERS = [0, 1, 2, 3, 4, 5, 6, 8, 9]
SEVEN_IS_RARE_WITH_DOUBLE = FILLERS * 20 + [7, 7] + FILLERS
SEVEN_IS_ABSENT_THEN_STEPS = FILLERS * 20 + [4, 5, 4, 5, 4, 5, 4, 5]
LOW_DIGITS_ARE_LEAST_FREQUENT = [3, 4, 5, 6, 7, 8, 9] * 20 + [0, 1, 2] * 10


def bought(setting, history, live, *, duration=1, waiting_seconds=300):
    """What a Strategy Run started on this history buys on the live Ticks (one a second): (live Tick, Contract)."""
    digits = history + live
    wanted = decisions(setting, digits)
    times = list(range(len(digits)))
    return [(i - len(history), wanted[i])
            for i in schedule(wanted, times, len(history), len(digits), duration, waiting_seconds)]


# ---- the Double Strategy ---------------------------------------------------------------------------------------------

def test_the_first_live_Tick_ending_in_the_Least_Frequent_Digit_buys_a_Differs_Contract_on_it():
    assert bought(Setting(DOUBLE), SEVEN_IS_RARE_WITH_DOUBLE, [3, 7]) == [(1, ("Differs", 7))]


def test_without_a_Double_of_the_Least_Frequent_Digit_nothing_is_bought():
    assert bought(Setting(DOUBLE), FILLERS * 20 + [7, 0, 7] + FILLERS, [7]) == []


def test_on_a_tie_the_smaller_digit_is_the_Least_Frequent_Digit():
    others = [0, 1, 2, 3, 5, 6, 8, 9]

    assert bought(Setting(DOUBLE), others * 5 + [7, 7, 4, 4] + others, [7, 4]) == [(1, ("Differs", 4))]


def test_the_toggle_buys_Matches_instead():
    assert bought(Setting(DOUBLE, kind="Matches"), SEVEN_IS_RARE_WITH_DOUBLE, [7]) == [(0, ("Matches", 7))]


def test_only_one_Contract_is_open_at_a_time():
    assert bought(Setting(DOUBLE), SEVEN_IS_RARE_WITH_DOUBLE, [7, 7]) == [(0, ("Differs", 7))]


@pytest.mark.parametrize(("minimum_absence", "ticks_since", "buys"), [(5, 4, False), (5, 5, True), (10, 9, False),
                                                                       (10, 10, True)])
def test_the_digit_must_have_been_absent_for_the_Minimum_Absence(minimum_absence, ticks_since, buys):
    history = FILLERS * 20 + [7, 7] + [FILLERS[i % len(FILLERS)] for i in range(ticks_since)]

    assert len(bought(Setting(DOUBLE, minimum_absence=minimum_absence), history, [7])) == (1 if buys else 0)


def test_the_triggering_Tick_is_not_counted_in_the_frequencies_it_is_tested_against():
    without_one_and_three = [0, 2, 4, 5, 6, 7, 8, 9]
    history = without_one_and_three * 21 + [1] * 21 + [3, 0] * 18 + [3, 3] + without_one_and_three

    assert bought(Setting(DOUBLE), history, [3]) == [(0, ("Differs", 3))]


# ---- the Digit Drought Strategy --------------------------------------------------------------------------------------

def test_the_Digit_Drought_Strategy_buys_the_Least_Frequent_Digit_on_any_live_Tick():
    assert bought(Setting(DROUGHT, average_period=3), SEVEN_IS_ABSENT_THEN_STEPS, [4]) == [(0, ("Differs", 7))]


def test_the_Digit_Drought_Strategy_skips_a_Tick_where_the_digit_is_a_Jump_Landing():
    assert bought(Setting(DROUGHT, average_period=3), SEVEN_IS_ABSENT_THEN_STEPS, [6, 5]) == [(1, ("Differs", 7))]


@pytest.mark.parametrize(("period", "buys"), [(3, False), (20, True)])
def test_the_Digit_Drought_Strategy_uses_its_own_Average_Period(period, buys):
    assert len(bought(Setting(DROUGHT, average_period=period), SEVEN_IS_ABSENT_THEN_STEPS, [8])) == (1 if buys else 0)


# ---- the Over/Under Strategy -----------------------------------------------------------------------------------------

def test_the_Over_Under_Strategy_buys_Over_2_when_0_1_and_2_are_the_least_frequent_digits():
    assert bought(Setting(OVER_UNDER), LOW_DIGITS_ARE_LEAST_FREQUENT, [5]) == [(0, ("Over", 2))]


def test_the_Over_Under_Strategy_buys_Under_7_when_7_8_and_9_are_the_least_frequent_digits():
    history = [0, 1, 2, 3, 4, 5, 6] * 20 + [7, 8, 9] * 10

    assert bought(Setting(OVER_UNDER), history, [3]) == [(0, ("Under", 7))]


@pytest.mark.parametrize("history", [[3, 4, 6, 7, 8, 9] * 20 + [0, 1, 2, 5] * 10,     # 2 is not below 5
                                     [0, 1, 2, 4, 5, 6] * 20 + [7, 8, 9, 3] * 10])    # 7 is not below 3
def test_a_tie_with_a_digit_outside_the_three_buys_nothing(history):
    assert bought(Setting(OVER_UNDER), history, [4]) == []


@pytest.mark.parametrize(("timeline_length", "buys"), [(50, True), (1000, False)])
def test_the_Over_Under_Strategy_counts_only_the_Timeline_Length(timeline_length, buys):
    history = [0, 1, 2] * 40 + [3, 4, 5, 6, 7, 8, 9] * 7

    assert len(bought(Setting(OVER_UNDER, timeline_length=timeline_length), history, [5])) == (1 if buys else 0)


def test_the_Over_Under_Strategy_buys_one_Contract_at_a_time():
    assert bought(Setting(OVER_UNDER), LOW_DIGITS_ARE_LEAST_FREQUENT, [5, 6]) == [(0, ("Over", 2))]


# ---- the Waiting Time and one Contract at a time ---------------------------------------------------------------------

def test_the_next_Contract_waits_the_Waiting_Time_from_the_Tick_the_last_one_settled_on():
    # Over 2 is wanted on every live Tick (one a second); a 2-Tick Contract bought on live Tick 0 settles on Tick 2,
    # so with a 5-second Waiting Time the next is bought on Tick 7, then on Tick 14.
    live = [5] * 16

    purchases = bought(Setting(OVER_UNDER), LOW_DIGITS_ARE_LEAST_FREQUENT, live, duration=2, waiting_seconds=5)

    assert [tick for tick, _ in purchases] == [0, 7, 14]


def test_without_a_Waiting_Time_the_next_Contract_still_waits_for_the_last_to_settle():
    purchases = bought(Setting(OVER_UNDER), LOW_DIGITS_ARE_LEAST_FREQUENT, [5] * 7, duration=2, waiting_seconds=0)

    assert [tick for tick, _ in purchases] == [0, 3, 6]


def test_the_Tick_Window_holds_1000_Ticks_as_the_bars_does():
    # 7 is rare in the newest 1000 Ticks, but the Double of 7 lies just outside them: nothing to buy.
    history = [7, 7] + (FILLERS * 111)[:-1]   # 1000 Ticks: with the trigger, the first 7 falls out of the window
    assert bought(Setting(DOUBLE), history, [7]) == []
    assert bought(Setting(DOUBLE), history[2:] + [7, 7] + FILLERS, [7]) == [(0, ("Differs", 7))]


def test_a_Jump_Volatility_average_of_a_half_rounds_away_from_zero():
    # Jumps +2, +3 average 2.5 → 3 (as JumpVolatility.Round); −2, −3 average −2.5 → −3. Newest digit 5.
    assert jump_landings([0, 2, 5], 0, 2, period=2) == {8, 5}       # Up 3 → 8; Down has no jump → 0 → 5
    assert jump_landings([9, 7, 4, 5], 0, 3, period=2) == {2, 6}    # Down −2.5 → −3 → 2; Up +1 → 6
