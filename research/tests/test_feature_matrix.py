"""The study's fast, all-Ticks-at-once features (ticket 06) must equal the reference features() exactly."""

import random
from decimal import Decimal

import pytest

from digitstudy.collector import Tick
from digitstudy.features import features
from digitstudy.feature_matrix import feature_matrix
from test_features import VECTORS, case_ticks


@pytest.mark.parametrize("case", VECTORS["cases"], ids=[case["name"] for case in VECTORS["cases"]])
def test_the_feature_matrix_matches_the_test_vectors(case):
    ticks = case_ticks(case)

    matrix = feature_matrix(ticks, case["pip_size"], 0, len(ticks))

    for newest in range(len(ticks)):
        assert matrix[newest].tolist() == features(ticks, case["pip_size"], newest), newest


def test_the_feature_matrix_matches_features_on_random_Ticks_past_the_Tick_Window():
    rng = random.Random(5)
    quote, ticks = Decimal("1000.00"), []
    for i in range(1_300):
        quote += Decimal(rng.randint(-40, 40)) / 100
        ticks.append(Tick(i, quote, int(quote * 100) % 10))

    matrix = feature_matrix(ticks, 2, 900, 1_300)   # a slice, across the point where the Tick Window fills

    for row, newest in enumerate(range(900, 1_300)):
        assert matrix[row].tolist() == features(ticks, 2, newest), newest
