"""A measured figure beside its limit never reads as meeting it when it doesn't (rule_format.figures; 2026-12-02:
"riser height 7 in, needs ≤ 7 in" for a 7.004 in riser read as a pass)."""

import random

import pytest

from rule_format import figures


@pytest.mark.parametrize("value, limit, said", [
    (7.004, 7, ("7.004", "7")),
    (7.752, 7.75, ("7.752", "7.75")),
    (0.332, 1 / 3, ("0.332", "0.333")),
    (29.5, 32, ("29.5", "32")),                      # apart at 2 decimals: as before
    (25, 25, ("25", "25")),                          # equal reads equal ("needs < 25": the sign says why)
    (35.000002, 35, ("35.000002", "35")),
    (1234.5, 1234.501, ("1,234.5", "1,234.501")),
])
def test_a_figure_and_its_limit_read_apart_whenever_they_differ(value, limit, said):
    assert figures.apart(value, limit) == said


def test_reading_apart_keeps_their_order():
    """Rounding both to the same decimals never puts the figure on the other side of the limit."""
    rng = random.Random(7)
    for _ in range(20000):
        limit = rng.choice([7, 7.75, 1 / 3, 0.5, 32, 44, 20, 5.7, 24, 0.25]) * rng.choice([1, 1, 10, 0.1])
        value = limit + rng.choice([-1, 1]) * rng.choice([1e-5, 1e-4, 1e-3, 4e-3, 6e-3, 0.01, 0.3])
        v, l = figures.apart(value, limit)
        assert v != l, (value, limit)
        assert (float(v.replace(",", "")) < float(l.replace(",", ""))) == (value < limit), (value, limit, v, l)


def test_a_gap_never_reads_as_nothing():
    assert figures.nonzero(0.004) == "0.004"
    assert figures.nonzero(2.5) == "2.5"
    assert figures.nonzero(0) == "0"
    assert figures.number(0.004) == "0"               # the plain number, alone, as people write it
