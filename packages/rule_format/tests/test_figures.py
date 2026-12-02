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


def test_numbers_the_checker_counts_as_equal_read_equal():
    """Skeptic, 2026-12-02: a strict limit failed by float noise read "24.9999995 ft, needs < 25 ft", which reads as
    meeting it; the checker counts the two as equal (formula.AT_LIMIT), so they read equal."""
    assert figures.apart(24.9999995, 25) == ("25", "25")
    assert figures.apart(20.0000005, 20) == ("20", "20")
    assert figures.apart(99999.99995, 100000) == ("100,000", "100,000")
    assert figures.apart(25.00001, 25) == ("25.00001", "25")          # beyond the tolerance: apart


def test_a_figure_written_alone_is_said_to_within_what_the_checker_tells_apart():
    """Skeptics, 2026-12-02: a limit worked out from the lot (15.0045 ft) read "≥ 15" in the report's Table limit, and
    a permit sheet's travel distance of 75.00004 ft read "75" beside "75 max"."""
    assert figures.exact(15.0045) == "15.0045"
    assert figures.exact(75.00004) == "75.00004"
    assert figures.exact(22.5) == "22.5"
    assert figures.exact(1234567.0, grouping=False) == "1234567"
    assert figures.exact(1 / 3) == "0.333333"
    assert figures.exact(7) == "7"


def test_equal_reads_numbers_as_the_checker_does():
    """Skeptic round 2: read from their binary values, 6.999999 and 7 were told apart though the checker (reading the
    decimal written) counts them equal, so "riser height 6.999999 in, needs < 7 in" read as meeting a failed limit."""
    assert figures.equal(6.999999, 7) and figures.apart(6.999999, 7) == ("7", "7")
    assert figures.equal(7.000001, 7) and figures.apart(7.000001, 7) == ("7", "7")


def test_two_figures_written_alone_that_read_alike_are_equal_to_the_checker():
    """Skeptic round 2: each written to within the whole tolerance, 14.9999998 and a limit of 15.0000009 both read
    "15" though the checker tells them apart; written to within half of it, two that read alike are equal."""
    rng = random.Random(3)
    for _ in range(20000):
        a = rng.uniform(0, 100)
        b = a + rng.choice([-1, 1]) * rng.uniform(0, 3e-6)
        if figures.exact(a) == figures.exact(b):
            assert figures.equal(a, b), (a, b)


@pytest.mark.parametrize("value, limit, sign, said", [
    (0.3333323333333333, 1 / 3, "≥", ("0.333332", "0.333334")),     # a fail at ≥: apart, under it
    (7.004, 7, "≤", ("7.004", "7")),
    (6.9999995, 7, "<", ("7", "7")),                                  # a strict fail by equality: equal
    (17636684.160493825, 123456789 / 7, ">", ("17,636,684.14", "17,636,684.14")),   # on the passing side: the limit
    (4756.265079837461, 0.35 * 13589.328813124932, "≥", None),
])
def test_a_failing_pair_never_reads_on_its_passing_side(value, limit, sign, said):
    """Skeptic round 3: the float limit isn't the exact one the checker compares against, so near the tolerance a
    fail could read "0.33, needs ≥ 0.33" or "17,636,684.16 > 17,636,684.14". figures.failing never reads on the
    passing side: apart the right way round, or equal."""
    v, l = figures.failing(value, limit, sign)
    if said is not None:
        assert (v, l) == said
    a, b = float(v.replace(",", "")), float(l.replace(",", ""))
    assert not (a > b if sign in ("≥", ">") else a < b), (v, l)
    if sign in ("≥", "≤"):
        assert v != l


def test_failing_pairs_at_random_never_read_on_the_passing_side():
    rng = random.Random(11)
    for _ in range(50000):
        limit = rng.choice([1 / 3, 1 / 7, 0.35 * rng.uniform(1000, 20000), 7.75, 1e7 / 3, 25])
        sign = rng.choice(["≥", ">", "≤", "<"])
        step = rng.choice([1e-7, 5e-7, 1e-6, 1.1e-6, 1e-5, 4e-3]) * rng.choice([1, -1])
        value = limit + step
        v, l = figures.failing(value, limit, sign)
        a, b = float(v.replace(",", "")), float(l.replace(",", ""))
        assert not (a > b if sign in ("≥", ">") else a < b), (value, limit, sign, v, l)


def test_a_pass_reads_as_met_on_the_coarsest_grid_that_says_so_never_kinder():
    """2026-12-02, the coordinator: a pass the cautious rounding showed as missing its limit (15'-0 1/8" beside
    ≥ 15'-0 1/4") gets the precision that reads it as met; equal to the checker, both as the limit."""
    eighth = 1 / 96
    steps = [eighth / 2 ** k for k in range(4)]
    v, l, step = figures.meeting(15.016, 15.015, "≥", steps)
    assert v >= l and step == eighth / 2                                     # 3/16 in
    assert figures.meeting(15.015, 15.015, "≥", steps)[:2] == (figures.rounded(15.015, eighth, "up"),) * 2
    assert figures.meeting(10.012 / 12, 10.01 / 12, "≥", steps) is None      # no grid: the caller writes decimals
    rng = random.Random(5)
    for _ in range(20000):
        limit = rng.uniform(1, 60)
        sign = rng.choice(["≥", ">", "≤", "<"])
        gap = rng.choice([0, 1e-7, 1e-4, 1e-3, 0.004, 0.01]) * (1 if sign in ("≥", ">") else -1)
        value = limit + gap
        if sign in (">", "<") and gap == 0:
            continue
        got = figures.meeting(value, limit, sign, steps)
        if got is not None:
            v, l, step = got
            assert figures.meets(v, l, sign), (value, limit, sign, got)
            # never kinder: the figure on the failing side of itself, the limit on the strict side
            assert (v <= value + 1e-9 if sign in ("≥", ">") else v >= value - 1e-9) or figures.equal(value, limit)


def test_a_fail_s_figure_rounds_toward_the_fail_side_and_its_shortfall_reads_at_least_as_large():
    """The coordinator, 2026-12-02: "Rear yard 19.99 ft, needs ≥ 20 ft (0.01 ft short)" for 19.9851 read kinder than
    it is: the figure rounds toward the fail side (a yard down, a height up), the limit toward strict."""
    assert figures.failing(19.9851, 20, "≥") == ("19.98", "20")
    assert figures.failing(35.012, 35, "≤") == ("35.02", "35")                  # a height up
    assert figures.failing(15.0, 15.000001, "≥") == ("15", "15.000001")          # never "14.99, needs ≥ 15.01"
    assert figures.failing(7.004, 7, "≤") == ("7.004", "7")                     # the step the shortfall needs
    assert figures.failing(25, 104 / 3, "≥") == ("25", "34.67")                 # a far fail: 2 decimals
    rng = random.Random(5)
    for _ in range(20000):
        limit = rng.choice([20, 35, 1 / 3, 0.25 * rng.uniform(80, 200), 7.75])
        sign = rng.choice(["≥", ">", "≤", "<"])
        gap = rng.choice([2e-6, 1e-5, 4e-3, 0.0149, 0.3])
        value = limit - gap if sign in ("≥", ">") else limit + gap
        v, l = figures.failing(value, limit, sign)
        a, b = float(v.replace(",", "")), float(l.replace(",", ""))
        assert (a <= value + 1e-6 and b >= limit - 1e-6) if sign in ("≥", ">") else \
            (a >= value - 1e-6 and b <= limit + 1e-6), (value, limit, sign, v, l)
        assert abs(a - b) >= gap - 1e-6, (value, limit, sign, v, l)


def test_a_fail_s_shortfall_is_never_overstated_past_a_step_of_its_own_size():
    """15 beside ≥ 15.000001 never reads "14.99, needs ≥ 15.01": the written shortfall is at least the real one and at
    most the real one plus two steps of the precision it needs."""
    rng = random.Random(9)
    for _ in range(20000):
        limit = rng.choice([20, 35, 1 / 3, 104 / 3, 0.25 * rng.uniform(80, 200)])
        sign = rng.choice(["≥", "≤"])
        gap = 10 ** rng.uniform(-5.9, 1)
        value = limit - gap if sign == "≥" else limit + gap
        v, l = figures.failing(value, limit, sign)
        written = abs(float(v.replace(",", "")) - float(l.replace(",", "")))
        places = max(len(t.split(".")[1]) if "." in t else 0 for t in (v, l))
        assert gap - 1e-6 <= written <= gap + 2 * 10 ** -max(places, 2) + 1e-6, (value, limit, sign, v, l)


def test_a_limit_the_law_writes_is_never_printed_as_anything_but_itself():
    """The coordinator, 2026-12-02: "needs ≥ 15.000001 ft" would misquote a code that says 15 ft. A limit the law
    writes (to at most 4 decimals: 15, 7.75, 3/8 in = 0.375, 5/16 in = 0.3125) is printed as itself; only the figure
    moves."""
    rng = random.Random(3)
    for _ in range(20000):
        limit = rng.choice([15, 7, 32, 80, 7.75, 8.25, 0.375, 0.3125, 1.5, 44, 5.7, 20, 35])
        sign = rng.choice(["≥", ">", "≤", "<"])
        gap = 10 ** rng.uniform(-5.9, 1)
        value = limit - gap if sign in ("≥", ">") else limit + gap
        v, l = figures.failing(value, limit, sign)
        assert l == figures.number(limit, 4), (value, limit, sign, v, l)
        a = float(v.replace(",", ""))
        assert (a <= value + 1e-6) if sign in ("≥", ">") else (a >= value - 1e-6), (value, limit, sign, v, l)
    assert figures.failing(14.999998, 15, "≥") == ("14.999998", "15")
    assert figures.failing(1.5, 0.375, "≤") == ("1.5", "0.375")


def test_a_whole_number_keeps_its_own_zeros():
    """Cold review: number(10.0, 0) read "1" (its zeros stripped as if decimals), so a 10 ft shortfall read "(1 ft
    short)" and 1,500 sq ft read "1,5"."""
    assert figures.number(10.0, 0) == "10" and figures.number(1500.0, 0) == "1,500" and figures.number(100.0, 0) == "100"
    assert figures.number(10.50, 2) == "10.5"


def test_a_figure_drawn_on_a_grid_line_is_never_a_step_low():
    """Cold review round 2: a yard drawn at exactly 24.75 ft and stored as 24.749999688 read "24.74"; float noise
    within the checker's equality of a grid line is that line, then rounded the cautious way."""
    assert figures.failing(24.749999688, 30, "≥") == ("24.75", "30")
    assert figures.failing(14.9999999, 20, "≥") == ("15", "20")
    assert figures.failing(35.0000001, 30, "≤") == ("35", "30")
    assert figures.failing(10, 0.15 * 100.0000007, "≥") == ("10", "15")


def test_a_strict_law_limit_failed_by_equality_reads_as_the_law_writes_it():
    """Cold review round 3: 0.375 against > 0.375 (failed by equality) read "0.38, needs > 0.38"."""
    assert figures.failing(0.375, 0.375, ">") == ("0.375", "0.375")
    assert figures.failing(0.3125, 0.3125, "<") == ("0.3125", "0.3125")


def test_a_strict_limit_failed_a_hair_past_reads_as_the_limit():
    """Cold review round 4: 70.00000000001 against < 70 (equal to the checker: a fail) read "70.000000001, needs < 70"
    ("0.000000001 over"); a worked-out 34.6645 read "34.66, needs > 34.66", kinder than the table's "> 34.6645"."""
    assert figures.failing(70.00000000001, 70, "<") == ("70", "70")
    assert figures.failing(34.6645003, 34.6645000001, ">") == ("34.6645", "34.6645")


def test_a_fraction_the_law_writes_is_printed_as_the_law_writes_it():
    """The coordinator, 2026-12-02: exit_remoteness_ratio ≥ 1/3 read "needs ≥ 0.34" (a limit with no measure in it is the
    law's own number). A limit worked out from a measure, or a short decimal, is not a fraction to print."""
    import ast
    third = ast.parse("1 / 3", mode="eval").body
    assert figures.law_written(third) == "1/3"
    assert figures.law_written(ast.parse("0.25 * lot_depth", mode="eval").body) is None
    assert figures.law_written(ast.parse("7.75", mode="eval").body) is None
    assert figures.law_written(ast.parse("3 / 8", mode="eval").body) is None       # 0.375: the decimal says it
    assert figures.failing(0.3, 1 / 3, "≥", "1/3") == ("0.3", "1/3")
    assert figures.failing(0.333, 1 / 3, "≥", "1/3") == ("0.333", "1/3")
    v, l = figures.failing(0.3333323, 1 / 3, "≥", "1/3")
    assert l == "1/3" and float(v) < 1 / 3, (v, l)


def test_only_a_plain_fraction_is_written_as_the_law_writes_it_and_nothing_is_evaluated():
    """Cold review: law_written ran eval on the formula; it now reads the tree, and only a whole number over a whole
    number (1/3, -1/3) is a fraction to print; anything else falls back to the decimal."""
    import ast
    tree = lambda t: ast.parse(t, mode="eval").body
    assert figures.law_written(tree("-(1 / 3)")) == "-1/3"
    for text in ("0.1 + 0.2", "0.7 * 3", "(1 + 1) / 3", "1 / 3 * 2", "0.5 * 2 / 3", "'0.3333333'", "().__class__",
                 "1 / 0", "2 / 1", "1 / 4", "x / 3"):
        assert figures.law_written(tree(text)) is None, text


def test_a_strict_fraction_failed_by_equality_and_an_if_else_limit_read_as_the_law_writes_them():
    """Cold review round 2: the strict-equal branch and an `a if test else b` limit (Maine's 1007.1.1: 1/3 where
    sprinklered, else 1/2) were unpinned / read "0.34"."""
    import ast
    assert figures.failing(1 / 3, 1 / 3, ">", "1/3") == ("1/3", "1/3")
    maine = ast.parse("1 / 3 if sprinklered else 1 / 2", mode="eval").body
    assert figures.law_written(maine, lambda test: True) == "1/3"
    assert figures.law_written(maine, lambda test: False) is None          # 1/2 is 0.5: the decimal says it
    assert figures.law_written(maine) is None and figures.law_written(maine, lambda test: None) is None
