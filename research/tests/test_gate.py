"""The gate (ticket 03): a pure function of predictions, outcomes and payouts, checked on synthetic digits."""

import math
import random
from decimal import Decimal

from digitstudy.gate import CHANCE, MINIMUM_EDGE, gate
from digitstudy.payouts import OFFERED

PERIOD = 12_000  # simulated Contracts a period can hold: above the gate's 10,000
# Payouts per 1.00 of Stake close to Deriv's, for 1-tick Contracts (Differs 1.09 gives a Break-even Rate of 91.7%).
PAYOUTS = {key: Decimal("1.09") if key[0] == "Differs" else Decimal("8.50") if key[0] == "Matches" else
           Decimal("0.95") / (Decimal(9 - key[1]) / 10 if key[0] == "Over" else Decimal(key[1]) / 10)
           for key in OFFERED if key[2] == 1}
NEVER_SEVEN = [0.111] * 7 + [0.001] + [0.111] * 2   # a model sure that 7 almost never comes


def uniform_digits(count, seed):
    rng = random.Random(seed)
    return [rng.randrange(10) for _ in range(count)]


def digits_rarely_seven(count, seed, chance_of_seven=0.02):
    rng = random.Random(seed)
    return [7 if rng.random() < chance_of_seven else rng.choice([0, 1, 2, 3, 4, 5, 6, 8, 9]) for _ in range(count)]


def judged(periods_of_digits, predictions):
    """The gate on test periods whose outcomes are these digits, the model predicting the same thing every Tick."""
    return gate(predictions=[[predictions] * len(digits) for digits in periods_of_digits],
                outcomes=periods_of_digits, payouts=PAYOUTS, minimum_edge=MINIMUM_EDGE)


def test_on_uniformly_random_digits_the_gate_fails_every_model():
    periods = [uniform_digits(PERIOD, seed) for seed in (1, 2, 3)]

    sure_of_a_bias = judged(periods, NEVER_SEVEN)
    chance = judged(periods, CHANCE)

    assert not sure_of_a_bias.passed
    assert all(p.contracts == PERIOD for p in sure_of_a_bias.periods)        # it bought Differs 7 every Tick...
    assert all(0.88 < p.win_rate < 0.92 for p in sure_of_a_bias.periods)     # ...and won about 90%, below 91.7%
    assert not chance.passed and all(p.contracts == 0 for p in chance.periods)  # chance never clears the Minimum Edge


def test_a_model_that_knows_a_planted_bias_above_the_Break_even_Rate_passes():
    periods = [digits_rarely_seven(PERIOD, seed) for seed in (1, 2, 3)]   # Differs 7 wins 98% of the time

    result = judged(periods, NEVER_SEVEN)

    assert result.passed
    assert all(p.contracts == PERIOD and p.win_rate > 0.97 and p.p_value < 0.01 for p in result.periods)
    assert all(abs(p.break_even_rate - 1 / 1.09) < 1e-9 for p in result.periods)


def test_one_failing_test_period_fails_the_whole_gate():
    periods = [digits_rarely_seven(PERIOD, 1), digits_rarely_seven(PERIOD, 2), uniform_digits(PERIOD, 3)]

    result = judged(periods, NEVER_SEVEN)

    assert [p.passed for p in result.periods] == [True, True, False]
    assert not result.passed


def test_fewer_than_10000_simulated_Contracts_in_a_period_fail_it():
    periods = [digits_rarely_seven(PERIOD, 1), digits_rarely_seven(PERIOD, 2), digits_rarely_seven(9_999, 3)]

    result = judged(periods, NEVER_SEVEN)

    assert result.periods[2].win_rate > 0.97 and result.periods[2].p_value < 0.01
    assert not result.periods[2].passed and not result.passed


def test_a_Tick_whose_outcome_a_gap_hides_buys_nothing():
    digits = digits_rarely_seven(PERIOD, 1)
    hidden = [None if i % 4 == 0 else digit for i, digit in enumerate(digits)]

    result = gate(predictions=[[NEVER_SEVEN] * PERIOD], outcomes=[hidden], payouts=PAYOUTS)

    assert result.periods[0].contracts == PERIOD * 3 // 4


def test_a_win_rate_barely_above_the_Break_even_Rate_is_not_enough_without_p_below_001():
    periods = [digits_rarely_seven(PERIOD, 1), digits_rarely_seven(PERIOD, 2), digits_rarely_seven(PERIOD, 1, 0.079)]

    result = judged(periods, NEVER_SEVEN)

    narrow = result.periods[2]
    assert narrow.contracts == PERIOD and narrow.win_rate > narrow.break_even_rate   # 91.98% against 91.74%...
    assert narrow.p_value > 0.1                                                     # ...but luck explains it
    assert not narrow.passed and not result.passed


def test_the_p_value_is_the_exact_binomial_chance_of_as_many_wins_or_more():
    periods = [[1, 2, 3, 4, 5, 6, 7, 8, 9, 0] * 2]   # Differs 7 wins 18 of 20; P(X >= 18 | 20, 1/1.09) by hand
    p = 1 / 1.09
    by_hand = sum(math.comb(20, k) * p ** k * (1 - p) ** (20 - k) for k in (18, 19, 20))

    result = judged(periods, NEVER_SEVEN)

    assert result.periods[0].wins == 18 and abs(result.periods[0].p_value - by_hand) < 1e-12
