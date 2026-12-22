"""The gate (docs/specs/model-strategy.md, "Gate"): does a model beat the Break-even Rate on data it never saw?

A pure function of predictions, outcomes and payouts. For each test Tick the model's best Contract by expected profit
is "bought" if it clears the Minimum Edge, and is won or lost by the outcome: the Last Digit of the Tick that ends its
Duration. Each of the three test periods needs at least 10,000 simulated Contracts, a win rate above the Break-even
Rate and a one-sided binomial p < 0.01; the model passes only if every period does.
"""

from __future__ import annotations

import math
from collections.abc import Iterable, Iterator, Mapping, Sequence
from dataclasses import dataclass
from decimal import Decimal

from digitstudy.payouts import Contract

MINIMUM_CONTRACTS = 10_000
SIGNIFICANCE = 0.01
MINIMUM_EDGE = 0.01  # of the Stake, as the Model Strategy's default
CHANCE: tuple[float, ...] = (0.1,) * 10  # the chance baseline: every digit equally likely

Probabilities = Sequence[float]  # of each digit 0-9


def chance_of_winning(contract: Contract, probabilities: Probabilities) -> float:
    return sum(p for last_digit, p in enumerate(probabilities) if contract.wins_on(last_digit))


@dataclass(frozen=True)
class BestContract:
    """The Contract a prediction buys, with its expected profit per 1.00 of Stake."""
    contract: Contract
    expected_profit: float


def best_contract(probabilities: Probabilities, payouts: Mapping[Contract, Decimal]) -> BestContract | None:
    """The priced Contract with the highest expected profit: chance of winning x payout - Stake."""
    best = None
    for contract, payout in payouts.items():
        profit = chance_of_winning(contract, probabilities) * float(payout) - 1
        if best is None or profit > best.expected_profit:
            best = BestContract(contract, profit)
    return best


@dataclass(frozen=True)
class PeriodResult:
    contracts: int
    wins: int
    break_even_rate: float  # the average over the Contracts bought, as each contract type has its own
    p_value: float          # chance of this many wins or more if each Contract won only at its Break-even Rate

    @property
    def win_rate(self) -> float:
        return self.wins / self.contracts if self.contracts else 0.0

    @property
    def passed(self) -> bool:
        return (self.contracts >= MINIMUM_CONTRACTS and self.win_rate > self.break_even_rate
                and self.p_value < SIGNIFICANCE)


@dataclass(frozen=True)
class GateResult:
    periods: tuple[PeriodResult, ...]

    @property
    def passed(self) -> bool:
        return bool(self.periods) and all(period.passed for period in self.periods)


def binomial_upper_tail(successes: int, trials: int, probability: float) -> float:
    """P(X >= successes) for X ~ Binomial(trials, probability), summed exactly in log space."""
    if successes <= 0:
        return 1.0
    if successes > trials or probability <= 0:
        return 0.0
    if probability >= 1:
        return 1.0
    log_p, log_q = math.log(probability), math.log1p(-probability)
    log_choose = math.lgamma(trials + 1) - math.lgamma(successes + 1) - math.lgamma(trials - successes + 1)
    term = log_choose + successes * log_p + (trials - successes) * log_q
    terms = [term]
    for k in range(successes, trials):  # the next term is this one x (trials - k) / (k + 1) x p / q
        term += math.log(trials - k) - math.log(k + 1) + log_p - log_q
        terms.append(term)
        if k > trials * probability and term < max(terms[0], terms[-2]) - 50:
            break  # past the peak and negligible: the rest no longer counts
    top = max(terms)
    return min(1.0, math.exp(top) * sum(math.exp(t - top) for t in terms))


def judge_contracts(bought: Iterable[tuple[Contract, int]], payouts: Mapping[Contract, Decimal]) -> PeriodResult:
    """
    Judges one test period's simulated Contracts, each with the Last Digit it settled on. A win rate above the average
    Break-even Rate of the Contracts bought is the same as more wins than the sum of their Break-even Rates.
    """
    contracts = won = 0
    break_even_sum = 0.0
    for contract, last_digit in bought:
        contracts += 1
        won += contract.wins_on(last_digit)
        break_even_sum += 1 / float(payouts[contract])
    break_even = break_even_sum / contracts if contracts else 0.0
    # With several Break-even Rates the wins follow a Poisson binomial; a binomial at their average has at least its
    # variance, so the p-value is, if anything, too cautious.
    p_value = binomial_upper_tail(won, contracts, break_even) if contracts else 1.0
    return PeriodResult(contracts, won, break_even, p_value)


def model_purchases(predictions: Sequence[Probabilities], outcomes: Sequence[int | None],
                    payouts: Mapping[Contract, Decimal], minimum_edge: float) -> Iterator[tuple[Contract, int]]:
    """A model's simulated Contracts: its best Contract on each Tick that clears the Minimum Edge. An outcome of None
    (a gap hides it) buys nothing."""
    best_for: dict[tuple[float, ...], BestContract | None] = {}
    for probabilities, outcome in zip(predictions, outcomes, strict=True):
        if outcome is None:
            continue
        cache_key = tuple(probabilities)
        if cache_key not in best_for:
            best_for[cache_key] = best_contract(probabilities, payouts)
        best = best_for[cache_key]
        if best is not None and best.expected_profit >= minimum_edge:
            yield best.contract, outcome


def gate(*, predictions: Sequence[Sequence[Probabilities]], outcomes: Sequence[Sequence[int | None]],
         payouts: Mapping[Contract, Decimal], minimum_edge: float = MINIMUM_EDGE) -> GateResult:
    """Judges each test period (predictions and outcomes per period, in time order) and the model over all of them."""
    return GateResult(tuple(judge_contracts(model_purchases(p, o, payouts, minimum_edge), payouts)
                            for p, o in zip(predictions, outcomes, strict=True)))
