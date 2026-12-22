"""The model's features (ticket 05): the committed, hand-checked test vectors, reproduced exactly."""

import json
from decimal import Decimal
from pathlib import Path

import pytest

from digitstudy.collector import last_digit
from digitstudy.features import FEATURE_VERSION, LAYOUT, features

VECTORS = json.loads((Path(__file__).resolve().parents[1] / "feature-test-vectors.json").read_text(encoding="utf-8"))


def case_ticks(case):
    quotes = [Decimal(q) for segment in case["segments"] for _ in range(segment["times"]) for q in segment["quotes"]]
    return quotes, [last_digit(q, case["pip_size"]) for q in quotes]


def test_the_feature_version_and_layout_are_the_test_vectors():
    assert FEATURE_VERSION == VECTORS["feature_version"]
    assert [list(group) for group in LAYOUT] == VECTORS["layout"]


@pytest.mark.parametrize("case", VECTORS["cases"], ids=[case["name"] for case in VECTORS["cases"]])
def test_the_features_reproduce_each_test_vector_exactly(case):
    quotes, digits = case_ticks(case)
    newest = case.get("newest", len(quotes) - 1)

    values = features(quotes, digits, case["pip_size"], newest)

    expected = [value for name, size in VECTORS["layout"] for value in case["expected"][name]]
    assert values == expected


@pytest.mark.parametrize("case", VECTORS["cases"], ids=[case["name"] for case in VECTORS["cases"]])
def test_no_feature_reads_a_Tick_after_the_newest(case):
    quotes, digits = case_ticks(case)
    newest = case.get("newest", len(quotes) - 1)
    later_changed = quotes[:newest + 1] + [Decimal("999.99"), Decimal("0.01")]
    later_digits = digits[:newest + 1] + [9, 1]

    assert features(later_changed, later_digits, case["pip_size"], newest) == features(quotes, digits, case["pip_size"],
                                                                                       newest)
