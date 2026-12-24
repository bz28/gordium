"""What the results panel needs beyond a row's words (docs/revit/ui_design_pass.md section 4, PR 5;
design_checker/panel_data.py): each needs-review row's causes as data, how far off in words with their direction,
a ratio rule's limit as a length, each quote's source. Never a status: every verdict here is the checker's.

The eval: the Children's Odyssey day care (test_data/answer_keys/portland_me_19_libby_st/, read-only): its route rows
come out grouped by cause, the rooms with no route as the 5 rooms of eval_comparison.yaml, by their element ids.
"""

import math
import ast
import json
import os
import random
from fractions import Fraction
import re
import sys
from pathlib import Path

import pytest
import yaml

from design_checker import each_part, egress, grouping, panel_data, present, ui_data
from rule_format import formula, parts
from rule_format.rulebook import REPO, Context, load

sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))
from test_routes_parts import MAINE, NEW_DAY_CARE, RULES, day_care, storage_in_storage  # noqa: E402

ANSWER = REPO / "apps/revit_addin/tests/Gordium.Revit.Reading.Tests/answers/children_odyssey_check_answer.json"
EVAL = REPO / "test_data/answer_keys/portland_me_19_libby_st/eval_comparison.yaml"
ROUTE_RULES = ("general.ibc_1016_1_travel_distance", "general.nfpa_16_2_6_2_point_in_room_to_exit",
               "general.ibc_1014_3_common_path", "general.nfpa_16_2_5_3_1_common_path_sprinklered",
               "general.ibc_1018_4_dead_end", "general.nfpa_16_2_5_2_dead_end",
               "general.ibc_1015_2_1_remoteness", "general.ibc_508_2_1_accessory_area")
DIRECTION = re.compile(r"to spare|short|over|at the limit|past the limit|at limit|room here")


@pytest.fixture(scope="module")
def maine():
    return load(RULES)["rules"], Context.for_jurisdiction(MAINE).allowed()


def _items(maine, description, values=None):
    from model_measurement.routes import measure
    rules, allowed = maine
    return each_part.check_parts(rules, measure(description)["parts"], dict(values or NEW_DAY_CARE), allowed)["items"]


def _of(items, rule):
    return [i for i in items if i["rule"] == rule]


# ---- how far off ------------------------------------------------------------------------------------------------

def test_a_how_far_is_never_larger_than_the_margin_under_any_reading():
    """Room to spare is the least over the readings, rounded down; a certain shortfall ("at least") is the least,
    rounded down; "up to" is the worst reading's own, rounded up. Each always says its direction."""
    rng = random.Random(5)
    for _ in range(3000):
        margins = [round(rng.uniform(-40, 40), rng.choice((0, 2, 4, 6))) for _ in range(rng.randint(1, 4))]
        for status in (present.COMPLIES, present.REVIEW, present.FAILS):
            words = panel_data.how_far_words(status, margins, "ft", rng.random() < 0.5)
            if status == present.COMPLIES and min(margins) < 0:
                assert words is None, (margins, words)            # a pass never says short (GOD-32)
                continue
            assert DIRECTION.search(words), (margins, words)
            assert not re.search(r"(^|\s)[+−-]\d", words), words           # never a bare signed number
            amount = float(re.search(r"[\d,]+(?:\.\d+)?", words.replace(",", "")).group()) \
                if re.search(r"\d", words) else 0.0
            if min(margins) >= 0 and "less than" in words:
                assert 0 < min(margins) < 0.01, (margins, words)              # room under a cent, said so
            elif min(margins) >= 0:
                assert amount <= min(margins) + 1e-9, (margins, words)
            elif max(margins) < 0 and "at least" in words:
                assert amount <= -max(margins) + 1e-9, (margins, words)
            elif min(margins) < 0 <= max(margins):
                assert words.startswith("up to") and amount >= -min(margins) - 1e-9, (margins, words)


@pytest.mark.parametrize("status,margins,maximum,want", [
    (present.COMPLIES, [50.0], True, "50 ft to spare"),
    (present.REVIEW, [116.169], False, "116.16 ft to spare if confirmed"),     # rounded down, never kinder
    (present.FAILS, [-10.0], True, "10 ft over"),
    (present.FAILS, [-2.501], False, "2.51 ft short"),                         # one reading's shortfall: up
    (present.REVIEW, [-3.0, -5.0], True, "at least 3 ft over; see why"),
    (present.REVIEW, [-3.0, 4.0], True, "up to 3 ft over under some reading; see why"),
    (present.COMPLIES, [0.004], True, "less than 0.01 ft to spare"),           # rounds to nothing: no "0 ft", and
    (present.COMPLIES, [0.0], True, "at the limit"),                           # never "at the limit" (GOD-32)
    (present.REVIEW, [0.004, 1.0], False, "less than 0.01 ft to spare at worst if confirmed"),
    (present.FAILS, [6.0], True, "6 ft room here; see why"),                  # room on a row failing another way
    (present.FAILS, [-0.005, -5.0], True, "over under every reading"),         # review round 1: never "less than
    (present.FAILS, [-0.004], True, "0.01 ft over"),                           # 0.01 over" beside a 5 ft one
])
def test_how_far_words(status, margins, maximum, want):
    assert panel_data.how_far_words(status, margins, "ft", maximum) == want


def test_a_dead_end_that_fails_says_how_far_over_and_one_that_complies_its_room(maine):
    """day_care(branch=26): the branch's dead end is 26 + 11 - 11 = 30 ft... measured by the route code; NFPA 101
    16.2.5.2 allows 20 ft unsprinklered: 10 ft over. Its common path complies, proved at every value up to the story's
    travel distance (GOD-152: the sampled common path reaches the rules only as at most that), so no "to spare" is
    given: the figure the rule read is a ceiling, not a measure."""
    items = _items(maine, day_care(branch=26))
    dead, = _of(items, "general.nfpa_16_2_5_2_dead_end")
    assert dead["status"] == present.FAILS and dead["how_far"] == "10 ft over"
    common, = _of(items, "general.nfpa_16_2_5_3_2_common_path_not_sprinklered")
    assert common["status"] == present.COMPLIES and "at any value up to the most it can be" in common["reason"]
    assert "travel distance" in common["reason"]


P, F, R = present.COMPLIES, present.FAILS, present.REVIEW


@pytest.mark.parametrize("values,limits,op,unit,status,want", [
    ([33.5], [32.0], ast.GtE, "in", P, "33.5 in measured · ≥ 32 in needed"),
    ([7.0], [7.75], ast.LtE, "in", P, "7 in measured · ≤ 7.75 in allowed"),
    ([33.509], [32.0], ast.GtE, "in", P, "33.5 in measured · ≥ 32 in needed"),          # a least: measured rounds down
    ([7.741], [7.75], ast.LtE, "in", P, "7.75 in measured · ≤ 7.75 in allowed"),        # a most: measured rounds up
    ([40.0], [43.141], ast.GtE, "ft", F, "40 ft measured · ≥ 43.15 ft needed"),         # a worked-out least rounds up
    ([36.0, 33.5, 35.0], [32.0] * 3, ast.GtE, "in", P, "worst 33.5 in measured · ≥ 32 in needed"),
    ([6.0, 7.5], [7.75, 7.75], ast.LtE, "in", P, "worst 7.5 in measured · ≤ 7.75 in allowed"),
    ([120.0], [70.0], ast.GtE, "sf", P, "120 sq ft measured · ≥ 70 sq ft needed"),
    ([31.999], [32.0], ast.GtE, "in", F, "31.99 in measured · ≥ 32 in needed"),
    # a pass whose rounding reads as missing: said to the places that read as meeting
    ([32.006], [32.005], ast.GtE, "in", P, "32.006 in measured · ≥ 32.005 in needed"),
    ([6.994], [6.995], ast.LtE, "in", P, "6.994 in measured · ≤ 6.995 in allowed"),
    ([3.99996], [4.0], ast.Lt, "in", P, "3.99996 in measured · < 4 in allowed"),
    ([0.00003], [0.0], ast.Gt, "sf", P, "0.00003 sq ft measured · > 0 sq ft needed"),
    # two numbers the checker counts as equal (apart, within its AT_LIMIT, which grows with the number): "about" the
    # limit, reading neither way, whatever the status (review rounds 4 to 6 re-decided meet or miss from the numbers;
    # round 8: "just over" pointed the wrong way; round 10: rounding pushed noise a whole step, "31.99 in")
    ([32 - 1e-12], [32.0], ast.GtE, "in", P, "about 32 in measured · ≥ 32 in needed"),
    ([31.999999], [32.0], ast.GtE, "in", P, "about 32 in measured · ≥ 32 in needed"),
    ([4.000001], [4.0], ast.LtE, "in", P, "about 4 in measured · ≤ 4 in allowed"),
    ([3.999999], [4.0], ast.Lt, "in", F, "about 4 in measured · < 4 in allowed"),
    ([3.9999999], [4.0], ast.Lt, "in", F, "about 4 in measured · < 4 in allowed"),
    ([0.0000005], [0.0], ast.Gt, "in", F, "about 0 in measured · > 0 in needed"),
    ([-0.000001], [0.0], ast.GtE, "in", P, "about 0 in measured · ≥ 0 in needed"),      # never "-0"
    ([32 - 1e-8], [32.0], ast.GtE, "in", R, "about 32 in measured · ≥ 32 in needed"),     # in review too, never "31.99"
    # a large limit sitting on a cent is said as that cent, never a cent stricter (round 10: x / 0.01 in floats is off
    # by more than a fixed allowance above about 223,696)
    ([333333.34], [333333.34], ast.GtE, "sf", R, "333,333.34 sq ft measured · ≥ 333,333.34 sq ft needed"),
    ([84805464.07], [84805464.02], ast.LtE, "sf", P, "about 84,805,464.02 sq ft measured · ≤ 84,805,464.02 sq ft allowed"),
    ([42906271.19], [42906271.19], ast.Lt, "ft", F, "42,906,271.19 ft measured · < 42,906,271.19 ft allowed"),
    # exactly at the limit: said as it is
    ([32.0], [32.0], ast.GtE, "in", P, "32 in measured · ≥ 32 in needed"),
    ([4.0], [4.0], ast.Lt, "in", F, "4 in measured · < 4 in allowed"),
    # a status the numbers can't give (no real path makes one): the true numbers, never a made-up figure
    ([4.0], [4.0], ast.Lt, "in", P, "4 in measured · < 4 in allowed"),
    ([32.0], [32.0], ast.GtE, "in", F, "32 in measured · ≥ 32 in needed"),
    ([1297368.532], [1297368.533], ast.GtE, "in", P, "about 1,297,368.54 in measured · ≥ 1,297,368.54 in needed"),
    ([1e6 / 3 + 0.0002], [1e6 / 3], ast.LtE, "sf", P, "about 333,333.33 sq ft measured · ≤ 333,333.33 sq ft allowed"),
    # a fail's worst reading is one the checker fails, never a strict limit's reading it passes with less room (round 9:
    # 95,614,155.9635 > 95,614,155.8818 fails within AT_LIMIT, 1,297,368.6052 > 1,297,368.533 passes)
    ([1297368.6052, 95614155.9635], [1297368.533, 95614155.8818], ast.Gt, "ft", F,
     "worst about 95,614,155.89 ft measured · > 95,614,155.89 ft needed"),
    # a status and numbers far apart (no real path makes one): the true numbers, never a made-up "about 32"
    ([30.0], [32.0], ast.GtE, "in", P, "30 in measured · ≥ 32 in needed"),
    ([40.0], [32.0], ast.GtE, "in", F, "40 in measured · ≥ 32 in needed"),
    # a row in review: the stricter rounding, no reading decided
    ([31.999], [32.0], ast.GtE, "in", R, "31.99 in measured · ≥ 32 in needed"),
])
def test_a_figure_says_what_was_measured_against_its_limit_never_kinder(values, limits, op, unit, status, want):
    """A pass card says what was measured (the pane redesign, 2026-12-20): the same numbers the comparison used, the
    worst reading of several, rounded the stricter way, never a status word; and never reads against the row's own
    status, which the checker decided (the figure decides nothing)."""
    got = panel_data.figure(values, limits, op, unit, status)
    assert got["words"] == want
    assert not re.search(r"compl|pass|fail|-0\b", got["words"], re.I)
    if _checker(op, got["measured"], got["limit"]) == status or status == present.REVIEW:
        _reads_as(got, op, status)                                     # (a status the numbers can't give: said true)
    worst = values.index(got["measured"])
    assert got["measured"] == values[worst] and got["limit"] == limits[worst] and got["readings"] == len(values)


def _reads_as(got: dict, op, status):
    """The figure's words read as the status says: a pass's numbers meet, a fail's miss, as a reader compares them."""
    head, need = got["words"].removeprefix("worst ").split(" measured · ")
    need = need.split(" ", 1)[1].rsplit(" ", 1)[0]                     # past the sign, before "needed"/"allowed"
    if status not in (present.COMPLIES, present.FAILS):
        return
    if head.startswith("about "):
        return                                                         # reads neither way: the status says which
    a, b = panel_data.said_number(head), panel_data.said_number(need)
    met = {ast.GtE: a >= b, ast.Gt: a > b, ast.LtE: a <= b, ast.Lt: a < b}[op]
    assert met == (status == present.COMPLIES), got["words"]


def _checker(op, got: float, limit: float) -> str:
    """The status the checker's own comparison gives (rule_format.formula, within its AT_LIMIT)."""
    met = formula._ORDERING[op](formula._exact(got), formula._exact(limit))
    return present.COMPLIES if met else present.FAILS


def test_a_cent_is_said_as_that_cent_however_large():
    """Every limit sitting on a cent, up to 1e8, rounds to itself both ways; noise a hair off it rounds to it too
    (review round 10: a float x / 0.01 moved 14% of large cents a whole cent the strict way)."""
    import random
    rng = random.Random(10)
    for _ in range(20000):
        x = round(rng.uniform(0, 1e8), 2)
        assert panel_data._floor(x) == x == panel_data._ceil(x), x
    assert panel_data._floor(32 - 1e-12) == 32.0 == panel_data._ceil(32 + 1e-12)
    assert panel_data._floor(32.019) == 32.01 and panel_data._ceil(32.011) == 32.02
    assert panel_data._floor(-0.011) == -0.02 and panel_data._ceil(-0.011) == -0.01


@pytest.mark.parametrize("op", [ast.GtE, ast.Gt, ast.LtE, ast.Lt])
def test_a_figure_never_reads_against_its_status_however_close(op):
    """Around every limit, at and within the checker's AT_LIMIT (which grows with the number), each side: the words
    read the way the checker's status says, and a status the numbers can't give is said with the true numbers, never
    a made-up figure. It fails if the figure decides meet or miss from the numbers itself (an exact comparison
    disagrees with the checker's within AT_LIMIT)."""
    for limit in (0.0, 4.0, 32.0, 32.005, 7.75, 1200.5, 600000.25, 1297368.533, 1e6 / 3, 529 / 13):
        for d in (0.0, 1e-12, 1e-9, 1e-7, 1e-6, 1e-5, 0.004, 0.006, 0.01, 0.5):
            for got in (limit - d, limit + d):
                for status in (present.COMPLIES, present.FAILS):
                    f = panel_data.figure([got], [limit], op, "in", status)
                    if status == _checker(op, got, limit):
                        _reads_as(f, op, status)
                        # as the checker gives it: no float noise (round 9), never "just" one way or the other (round 8)
                        assert not re.search(r"\bjust\b", f["words"]) and not re.search(r"\.\d{8}", f["words"]), f["words"]
                    elif not f["words"].startswith("about "):
                        # a status the numbers can't give: the true figure said, never a made-up one
                        head = f["words"].split(" measured")[0]
                        assert abs(float(panel_data.said_number(head)) - got) <= 0.01, f["words"]


@pytest.mark.parametrize("op", [ast.GtE, ast.Gt, ast.LtE, ast.Lt])
def test_how_far_never_reads_against_its_status_however_close(op):
    """GOD-32: the how-far words follow the checker's status, as the figure does. Around every limit, at and within
    the checker's AT_LIMIT, each side: a pass never says short or over; a reading the checker counts equal (apart,
    within AT_LIMIT) is said "about at the limit", never a distance either way; a fail outside it says its true
    shortfall, at least a cent. It fails if the margin is taken from the numbers alone ("0.01 in short" of a pass
    1e-7 under a 32 in least)."""
    maximum = op in (ast.LtE, ast.Lt)
    gap = "over" if maximum else "short"
    for limit in (0.0, 4.0, 32.0, 32.005, 7.75, 1200.5, 600000.25, 1297368.533, 1e6 / 3, 529 / 13):
        for d in (0.0, 1e-12, 1e-9, 1e-7, 1e-6, 1e-5, 0.004, 0.006, 0.01, 0.5):
            for got in (limit - d, limit + d):
                status = _checker(op, got, limit)
                strict = op in (ast.Lt, ast.Gt)
                words = panel_data.how_far_words(status, [panel_data._margin(got, op, limit)], "in", maximum,
                                                 [panel_data._near(got, limit)], strict)
                near = panel_data._near(got, limit)
                if strict and (near or got == limit):            # a strict limit's miss is this comparison
                    assert words.endswith(", not under it" if maximum else ", not over it"), (op, limit, got, words)
                if status == present.COMPLIES:
                    assert words is not None and gap not in words, (op, limit, got, words)
                if near:
                    assert words.startswith("about at the limit"), (op, limit, got, words)
                    assert not re.search(r"\d", words), words                # never a made-up distance
                elif status == present.FAILS and DIRECTION.search(words) and gap in words:
                    amount = float(re.search(r"[\d,]+(?:\.\d+)?", words).group().replace(",", ""))
                    true = abs(formula._exact(got) - formula._exact(limit))
                    assert amount >= max(true, Fraction(1, 100)) - Fraction(1, 10 ** 9), (op, limit, got, words)
                    assert amount <= true + Fraction(1, 100), (op, limit, got, words)


def test_how_far_is_worked_out_exactly_however_large():
    """GOD-32, from GOD-28's review round 11: in floats 262,518.34 - 262,518.3 is a hair over 0.04, said "0.05 sq ft
    short" beside a figure that shows 0.04; worked out on the decimal digits it is 0.04. And room to spare isn't
    said a cent too small."""
    margin = panel_data._margin(262518.3, ast.GtE, 262518.34)
    assert margin == Fraction(-4, 100)
    assert panel_data.how_far_words(present.FAILS, [margin], "sf", False) == "0.04 sq ft short"
    assert panel_data.how_far_words(present.COMPLIES, [panel_data._margin(262518.37, ast.GtE, 262518.34)], "sf",
                                    False) == "0.03 sq ft to spare"
    rng = random.Random(32)
    for _ in range(2000):
        a, b = (rng.randint(10 ** 6, 10 ** 8) / 100 for _ in range(2))
        m = panel_data._margin(a, ast.GtE, b)
        assert m == Fraction(round(a * 100) - round(b * 100), 100), (a, b, m)
        assert panel_data._floor(m) == float(m) == panel_data._ceil(m), (a, b)


def test_a_pass_whose_margin_reads_short_says_nothing():
    """GOD-32: a pass never says "short" or "over", even where its margin isn't the checker's own (a length worked
    out from the ratio it compared)."""
    assert panel_data.how_far_words(present.COMPLIES, [-0.02], "ft", False) is None
    assert panel_data.how_far_words(present.COMPLIES, [-0.02, 3.0], "ft", True) is None
    assert panel_data.how_far_words(present.COMPLIES, [0.0], "ft", False, [True]) == "about at the limit"
    assert panel_data.how_far_words(present.FAILS, [0.0], "ft", False, [True]) == "about at the limit; see why"
    assert panel_data.how_far_words(present.COMPLIES, [0.0], "ft", False) == "at the limit"


def test_a_door_that_complies_carries_its_measured_figure(maine):
    """day_care(branch=26): its travel from any point to an exit complies with room; its item carries the figure
    measured against the limit, the numbers its how-far was worked from (the margin is limit minus measured, the room
    its how-far says). (Its common path was the example until GOD-152: the rules now read it as a ceiling, no figure.)"""
    items = _items(maine, day_care(branch=26))
    common, = _of(items, "general.nfpa_16_2_6_2_point_in_room_to_exit")
    f = common["figure"]
    assert common["status"] == present.COMPLIES and f["sign"] == "≤" and f["unit"] == "ft"
    assert f["words"].endswith(" ft allowed") and " ft measured · ≤ " in f["words"]
    room = float(common["how_far"].split(" ft to spare")[0])
    assert room <= f["limit"] - f["measured"] + 1e-9
    dead, = _of(items, "general.nfpa_16_2_5_2_dead_end")
    assert dead["status"] == present.FAILS and dead["figure"]["measured"] > dead["figure"]["limit"]


def test_the_remoteness_limit_is_said_as_a_length(maine):
    """IBC 1015.2.1: exits at least 1/2 the diagonal apart (unsprinklered). day_care(branch=26) measures the exits 72
    ft apart (nearest edges) against an 86.29 ft diagonal (its outline holds the corridor's branch, 2026-11-28): the
    limit is 43.15 ft (86.29 / 2, rounded up), the room 72 - 43.145 = 28.855, said 28.85 (rounded down). A flag
    rule: never "complies", the room "if confirmed"."""
    items = _items(maine, day_care(branch=26))
    row, = _of(items, "general.ibc_1015_2_1_remoteness")
    got = row["limit_length"]
    assert row["status"] == present.REVIEW
    assert got["measured"] / got["of"] == pytest.approx(got["measured"] / got["of"])
    assert got["limit"] == pytest.approx(got["of"] / 2) and got["ratio"] == 0.5 and got["unit"] == "ft"
    assert got["words"] == "exits 72 ft apart, needs ≥ 43.15 ft (1/2 of the 86.29 ft diagonal)"
    assert row["how_far"] == "28.85 ft to spare if confirmed"


def test_no_length_is_made_from_a_ratio_its_lengths_dont_give():
    """Only where the ratio is exactly the two lengths' quotient: else no length, never a guess."""
    more = {"nearest_edges": 72.0, "diagonal": 79.31}
    assert panel_data._ratio_lengths("exit_remoteness_ratio", [72.0 / 79.31], [0.5], more) is not None
    assert panel_data._ratio_lengths("exit_remoteness_ratio", [0.9], [0.5], more) is None
    assert panel_data._ratio_lengths("exit_remoteness_ratio", [0.9, 0.8], [0.5, 0.5], more) is None


# ---- causes -----------------------------------------------------------------------------------------------------

def test_a_room_with_no_route_is_a_cause_naming_its_room_by_id(maine):
    """storage_in_storage: s2 opens only into s1, which can be locked: no route. Each travel and common-path row
    names s2 by id (what Show selects), the same key on each so they make one card."""
    items = _items(maine, storage_in_storage())
    rows = [i for r in ("general.ibc_1016_1_travel_distance", "general.ibc_1014_3_common_path",
                        "general.nfpa_16_2_6_2_point_in_room_to_exit") for i in _of(items, r)]
    assert rows and all(i["status"] == present.REVIEW for i in rows)
    for i in rows:
        first = i["causes"][0]
        assert first["kind"] == panel_data.FIX_MODEL and first["elements"] == ["s2"] and first["key"] == "rooms:s2"
        assert first["words"] == "1 room has no route to an exit: s2"
        assert first["rooms"][0]["why"].startswith("the room s2 has no route")     # by its name, never a point
    cards = grouping.cause_cards(rows)
    assert len(cards) == 1 and cards[0]["items"] == [i["id"] for i in rows] and cards[0]["elements"] == ["s2"]


def test_a_flag_rule_is_a_person_decides_after_what_the_model_must_give(maine):
    items = _items(maine, storage_in_storage())
    travel, = _of(items, "general.ibc_1016_1_travel_distance")
    assert [c["kind"] for c in travel["causes"]] == [panel_data.FIX_MODEL, panel_data.DECIDE]
    assert travel["causes"][1] == {"kind": "decide", "key": "flag", "words": panel_data.FLAG_WORDS,
                                   "elements": [travel["part"]["id"]]}


def test_a_measure_the_formula_never_reaches_is_no_cause():
    """NFPA's `not day_care_existing or existing_change_of_use`: a new day care never needs the change of use, so it
    is no cause (each_part.unsettled lists every name the rule reads, for its words)."""
    rule = {"applies_when": "nfpa_day_care_occupancy and (not day_care_existing or existing_change_of_use)",
            "check": "egress_travel_distance_occupied <= 150", "review_when": []}
    kinds = {"nfpa_day_care_occupancy": "boolean", "day_care_existing": "boolean",
             "existing_change_of_use": "boolean", "egress_travel_distance_occupied": "number"}
    new = {"nfpa_day_care_occupancy": True, "day_care_existing": False}
    assert panel_data.needed(rule, new, kinds) == ["egress_travel_distance_occupied"]
    assert panel_data.needed(rule, {**new, "day_care_existing": True}, kinds) == [
        "existing_change_of_use", "egress_travel_distance_occupied"]


def test_a_fact_the_project_states_is_a_mark(maine):
    rule = {"id": "r", "kind": "rule", "for_each": "story", "check": "egress_travel_distance_occupied <= 150",
            "applies_when": "not day_care_existing or existing_change_of_use"}
    row = {"outcome": "needs_review", "id": "L1", "values": {"egress_travel_distance_occupied": 20.0}, "reason": None}
    got = panel_data.causes(rule, row, {}, None, {}, {}, {"day_care_existing": True}, maine[1], ())
    assert got == [{"kind": "mark", "key": "fact:existing_change_of_use",
                    "words": "existing change of use: not stated for the project", "elements": [],
                    "measure": "existing_change_of_use", "field": "facts.existing_change_of_use"}]


def test_every_row_in_review_has_a_cause_and_no_other_row_has_one(maine):
    for d in (storage_in_storage(), day_care(branch=26)):
        for i in _items(maine, d):
            assert bool(i.get("causes")) == (i["status"] == present.REVIEW), i["id"]
            for c in i.get("causes") or []:
                assert c["kind"] in panel_data.KINDS and c["key"] and c["words"]


def test_cards_hold_each_row_once_in_the_order_the_architect_can_act():
    items = [{"id": f"i{n}", "rule": f"r{n}", "status": present.REVIEW, "causes": [c]} for n, c in enumerate([
        {"kind": "decide", "key": "flag", "words": "f", "elements": ["L1"]},
        {"kind": "fix_model", "key": "rooms:a", "words": "1 room", "elements": ["a"]},
        {"kind": "decide", "key": "flag", "words": "f", "elements": ["L1"]},
        {"kind": "mark", "key": "fact:x", "words": "x", "elements": []}])]
    items.append({"id": "ok", "status": present.COMPLIES, "causes": [{"kind": "decide", "key": "flag"}]})
    cards = grouping.cause_cards(items)
    assert [c["key"] for c in cards] == ["rooms:a", "fact:x", "flag"]
    assert cards[2]["items"] == ["i0", "i2"] and cards[2]["rules"] == 2 and cards[2]["elements"] == ["L1"]
    assert sorted(x for c in cards for x in c["items"]) == ["i0", "i1", "i2", "i3"]


# ---- zoning's how far, in words -----------------------------------------------------------------------------------

@pytest.mark.parametrize("delta,want", [
    ("+2'-0\"", "2'-0\" to spare"),
    ("≥ +3'-0\" if confirmed", "at least 3'-0\" to spare if confirmed"),
    ("−1'-4\" short", "1'-4\" short"),
    ("1'-6\" over", "1'-6\" over"),
    ("at least 1'-0\" short; see why", "at least 1'-0\" short; see why"),
    ("+213 sf", "213 sf to spare"),
    ("+2'-0 1/2\" (+0'-0 1/2\" if the tax-map lines are 2 ft off)",
     "2'-0 1/2\" to spare (0'-0 1/2\" to spare if the tax-map lines are 2 ft off)"),
    ("at limit", "at limit"),
])
def test_a_zoning_delta_said_with_its_direction(delta, want):
    assert present.how_far_of({"delta": delta, "margin": "+9'-9\""}) == want


def test_a_bare_signed_margin_is_never_sent_without_its_words():
    """Review of PR 4: with no Delta, a margin's sign alone said its direction; the words now say it, or nothing."""
    assert present.how_far_of({"delta": "", "margin": "+2'-0\""}) == "2'-0\" to spare"
    assert present.how_far_of({"delta": "", "margin": "−1'-4\""}) == "1'-4\" past the limit"
    assert present.how_far_of({"delta": "", "margin": "at limit"}) == "at the limit"
    assert present.how_far_of({"delta": "", "margin": "3"}) is None
    assert present.how_far_of({"margin": ""}) is None


def test_every_zoning_row_with_a_delta_says_its_direction():
    from design_checker.check import check_site
    sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))
    from test_measure import FACTS, box, lot
    site = {"units": "ft", "lot": lot([(0, 0), (60, 0), (60, 110), (0, 110)]),
            "buildings": [box(5, 25, 58, 75, 0, 30)], "problems": []}
    view = check_site(site, dict(FACTS))["view"]
    shown = [i for i in view["items"] if i.get("delta")]
    assert shown
    for i in shown:
        assert DIRECTION.search(i["how_far"]) and not re.search(r"(^|[\s(])[+−]\d", i["how_far"]), i["how_far"]
    review = [i for i in view["items"] if i["status"] == present.REVIEW]
    assert all(i.get("causes") for i in review)


# ---- each quote's source ------------------------------------------------------------------------------------------

def test_each_law_quote_carries_its_file_page_and_lines():
    item = {"id": "x", "group": present.LAW_GROUP, "law_key": "maine/maine_state",
            "detail": {"quotes": [{"text": "a", "where": "1014.3"}, {"text": "b", "where": "1014.3"}],
                       "sources": [{"file": "icc.ibc.2009.pdf", "page": 265, "lines": [76, 78]},
                                   {"file": "gov.law.nfpa.101.2012.pdf", "page": 174, "lines": [66, 69]}]}}
    present.law_quote_sources([item])
    first, second = item["detail"]["quotes"]
    assert (first["file"], first["page"], first["lines"]) == ("icc.ibc.2009.pdf", 265, [76, 78])
    assert first["document"] == "2009 International Building Code (IBC)" and first["in_repo"] is False
    assert first["url"] == "https://archive.org/details/gov.law.icc.ibc.2009"
    assert second["page"] == 174 and second["file"] == "gov.law.nfpa.101.2012.pdf"
    off = {"id": "y", "group": present.LAW_GROUP, "law_key": "maine/maine_state",
           "detail": {"quotes": [{"text": "a"}, {"text": "b"}],
                      "sources": [{"file": "icc.ibc.2009.pdf", "page": 265, "lines": [76, 78]}]}}
    present.law_quote_sources([off])
    assert not any("file" in q for q in off["detail"]["quotes"])   # lists that don't match: never another's source


def test_a_quote_of_a_cited_law_shows_its_own_book_and_section():
    """Cross-law citation: the Existing Building Code's rule quoting the Building Code (state.yaml cites) shows the
    Building Code's document and names its section with that book's short name, BCNYS 1020.5, never as an EBC section;
    the EBC's own lines keep their bare section."""
    ebc = REPO / "regulations/jurisdictions/new_york/new_york_state_existing_building"
    section = egress._sections(ebc)
    assert section("gov.ny.building.2025.pdf", 344, 38) == "BCNYS 1020.5"
    own = egress.load_pieces(ebc / "2_extracted_text/gov.ny.existing.2025.sections.jsonl")[1]["804.8"]["lines"][0]
    assert section("gov.ny.existing.2025.pdf", own[0], own[1]) == "804.8"
    item = {"id": "x", "group": present.LAW_GROUP, "law_key": "new_york/new_york_state_existing_building",
            "detail": {"quotes": [{"text": "a"}], "sources": [
                {"law": "new_york/new_york_state_building", "file": "gov.ny.building.2025.pdf", "page": 344,
                 "lines": [37, 38]}]}}
    present.law_quote_sources([item])
    (quote,) = item["detail"]["quotes"]
    assert quote["document"] == "2025 Building Code of New York State (BCNYS)" and quote["in_repo"] is False
    assert quote["url"] == "https://archive.org/details/gov.ny.building.2025"


def test_a_hidden_sections_file_never_names_a_section(tmp_path):
    """Review round 2 (two freezing attackers): a sections file named with a dot, which the certificate leaves out,
    sorted first and named every section its pieces covered; the checker reads only the names the certificate keeps."""
    import shutil
    law = tmp_path / "regulations/jurisdictions/new_york/some_law"
    (law / "2_extracted_text").mkdir(parents=True)
    real = REPO / "regulations/jurisdictions/new_york/new_york_state_building/2_extracted_text/gov.ny.building.2025.sections.jsonl"
    shutil.copyfile(real, law / "2_extracted_text/gov.ny.building.2025.sections.jsonl")
    header = real.read_text(encoding="utf-8").splitlines()[0]
    (law / "2_extracted_text/.a.sections.jsonl").write_text(
        header + "\n" + json.dumps({"id": "9999.9:x", "lines": [[344, 1, 999]]}) + "\n", encoding="utf-8")
    (law / "1_source_documents").mkdir()
    shutil.copyfile(REPO / "regulations/jurisdictions/new_york/new_york_state_building/1_source_documents/sources.yaml",
                    law / "1_source_documents/sources.yaml")
    assert egress._sections(law)("gov.ny.building.2025.pdf", 344, 38) == "1020.5"


def test_a_stray_copy_of_a_cited_books_sections_never_names_its_sections(tmp_path):
    """Review round 3: a copy of the Building Code's sections file in the citing law's folder (no book of its own
    sources.yaml) took over the cited book's section names, shown bare as if the citing law's own."""
    import shutil
    root = tmp_path / "regulations/jurisdictions/new_york"
    for name in ("new_york_state_building", "new_york_state_existing_building"):
        real = REPO / "regulations/jurisdictions/new_york" / name
        for rel in ("state.yaml", "1_source_documents/sources.yaml"):
            (root / name / rel).parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(real / rel, root / name / rel)
        (root / name / "2_extracted_text").mkdir()
        for f in (real / "2_extracted_text").glob("*.sections.jsonl"):
            shutil.copyfile(f, root / name / "2_extracted_text" / f.name)
    ebc = root / "new_york_state_existing_building"
    assert egress._sections(ebc)("gov.ny.building.2025.pdf", 344, 38) == "BCNYS 1020.5"
    shutil.copyfile(root / "new_york_state_building/2_extracted_text/gov.ny.building.2025.sections.jsonl",
                    ebc / "2_extracted_text/gov.ny.building.2025.sections.jsonl")
    assert egress._sections(ebc)("gov.ny.building.2025.pdf", 344, 38) == "BCNYS 1020.5"


def test_a_cited_book_with_no_short_name_is_named_by_its_file_and_never_shown_in_the_citing_book(tmp_path):
    """Review round 1 (F5): a cited book whose title ends in no bracketed short name is named by its file, never by
    its law's results heading ("Egress ..."). (F4): a rule whose first quote is a cited law's is in none of the citing
    law's books in the By code view, never put in its first book."""
    from design_checker import contents
    bc = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
    assert egress._book_short(bc, "gov.ny.building.2025.pdf") == "BCNYS"
    assert egress._book_short(bc, "not_a_book.pdf") == "not_a_book.pdf"
    book = {"file": "gov.ny.existing.2025.pdf", "document": "EBCNYS", "rows": [],
            "pieces": {"804.8": {"lines": [[1, 1, 99]], "title": "Dead ends"}}}
    item = {"rule": "x", "group": "law", "law_key": "new_york/new_york_state_existing_building"}
    rule = {"sources": [{"law": "new_york/new_york_state_building", "file": "gov.ny.building.2025.pdf", "page": 1,
                         "lines": [5, 6]}]}
    books = {"new_york/new_york_state_existing_building": [book]}
    assert contents.in_code(item, rule, books) is None
    own = {"sources": [{"file": "gov.ny.existing.2025.pdf", "page": 1, "lines": [5, 6]}]}
    assert contents.in_code(item, own, books)["piece"] == "804.8"


def test_a_part_row_carries_its_rules_sources_in_its_quotes_order(maine):
    rules, _ = maine
    items = _items(maine, day_care(branch=26))
    row, = _of(items, "general.ibc_1015_2_1_remoteness")
    rule = next(r for r in rules if r["id"] == "general.ibc_1015_2_1_remoteness")
    assert row["detail"]["sources"] == [{"file": s["file"], "page": s["page"], "lines": s["lines"]}
                                        for s in rule["sources"]]


# ---- the eval: the Children's Odyssey day care ---------------------------------------------------------------------

def _eval_rooms():
    e = yaml.safe_load(EVAL.read_text(encoding="utf-8"))
    return {f: set(e["figures"][f]["gordium"]["story"]["rooms_not_measured"])
            for f in ("travel_distance", "common_path")}


def _odyssey_route_rows(view):
    return [i for i in view["items"] if i["rule"] in ROUTE_RULES and i["status"] == present.REVIEW]


def _check_odyssey(view):
    """The route rows of the eval's 8 rules (eval_comparison.yaml verdicts) by first cause: the 4 travel and common
    path rows on one card, the 5 rooms with no route by id; every IBC flag (the dead ends, remoteness, storage) a
    person decides; NFPA's dead ends turn on the open question of where a dead end with a door is measured; and
    NFPA 16.2.5.2's dead end 5 needs review because its own review condition holds (over 20 ft, at most 50 ft
    sprinklered: open question 2 of the Maine README). Returns {first cause key: [rules]}."""
    rows = _odyssey_route_rows(view)
    assert {i["rule"] for i in rows} == set(ROUTE_RULES)
    by = {}
    for i in rows:
        by.setdefault(i["causes"][0]["key"], []).append(i)
    rooms = [k for k in by if k.startswith("rooms:")]
    assert len(rooms) == 1, rooms
    card = by[rooms[0]]
    assert sorted(i["rule"] for i in card) == sorted(ROUTE_RULES[:4])
    want = _eval_rooms()
    assert want["travel_distance"] == want["common_path"]
    names = {r["id"]: r["name"] for r in card[0]["causes"][0]["rooms"]}
    assert set(names.values()) == want["travel_distance"] and len(names) == 5
    assert card[0]["causes"][0]["elements"] == sorted(names)
    # each id is that room's own: the answer's space rows name each room by the same id
    spaces = {i["part"]["id"]: i["part"]["name"] for i in view["items"]
              if isinstance(i.get("part"), dict) and i["part"].get("part") == "space"}
    assert all(spaces[rid] == name for rid, name in names.items())
    flags = by["flag"]
    assert {i["rule"] for i in flags} == {"general.ibc_1018_4_dead_end", "general.ibc_1015_2_1_remoteness",
                                          "general.ibc_508_2_1_accessory_area"}
    question = [k for k in by if k.startswith("question:")]
    assert question == ["question:door_ends_dead_end"]
    assert {i["rule"] for i in by[question[0]]} == {"general.nfpa_16_2_5_2_dead_end"}
    rest = set(by) - {rooms[0], "flag", question[0]}
    assert all(k.startswith("review_when:") for k in rest) and len(rest) == 1
    assert {i["rule"] for k in rest for i in by[k]} == {"general.nfpa_16_2_5_2_dead_end"}
    # the remoteness limit as a length: 1/3 of the 212.985 ft diagonal (sprinklered), 71.0 ft
    remote, = [i for i in rows if i["rule"] == "general.ibc_1015_2_1_remoteness"]
    assert remote["limit_length"]["words"] == "exits 187.16 ft apart, needs ≥ 71 ft (1/3 of the 212.99 ft diagonal)"
    assert remote["how_far"] == "116.16 ft to spare if confirmed"
    # the cards: one per first cause, every route row on one
    groups = [g for g in view["groups"] if g.get("causes") is not None and g["key"].endswith(":review")]
    cards = {c["key"]: c for g in groups for c in g["causes"]}
    # the card holds every row with that first cause: the 4 route rows, and any other rule reading those figures
    # (NFPA 16.2.6.3's sprinkler increase reads the travel too)
    assert set(cards[rooms[0]]["items"]) >= {i["id"] for i in card} and cards[rooms[0]]["kind"] == "fix_model"
    assert cards[rooms[0]]["elements"] == card[0]["causes"][0]["elements"]
    return {k: sorted({i["rule"] for i in v}) for k, v in by.items()}


def test_the_odyssey_route_rows_come_out_by_cause_in_the_committed_answer():
    """The committed answer (made by apps/revit_addin/tools/evals/make_odyssey_answer.py from the model's
    description, which stays outside the repo)."""
    view = json.loads(ANSWER.read_text(encoding="utf-8"))["result"]["view"]
    _check_odyssey(view)


@pytest.mark.skipif(not os.environ.get("GORDIUM_CO_DESCRIPTION"),
                    reason="the Children's Odyssey model's description stays outside the repo (open question 5): "
                           "set GORDIUM_CO_DESCRIPTION to its path to make the answer again (about 11 minutes)")
def test_the_committed_odyssey_answer_is_what_the_worker_makes():
    sys.path.insert(0, str(REPO / "apps/revit_addin/tools/evals"))
    import make_odyssey_answer
    got = make_odyssey_answer.answer(json.loads(Path(os.environ["GORDIUM_CO_DESCRIPTION"]).read_text(encoding="utf-8")))
    committed = json.loads(ANSWER.read_text(encoding="utf-8"))
    for a in (got, committed):
        a["about"].pop("worker_fingerprint", None)
    assert got == committed
    _check_odyssey(got["result"]["view"])


def test_a_row_with_no_reason_on_a_part_with_readings_has_its_own_causes(maine):
    """The Odyssey's NFPA travel rows (round 1 of the eval): a story part with readings (its areas) and a row with no
    reason once fell to the catch-all ("reason: <rule id>") from a crash on the missing reason; they name the rooms
    with no route."""
    rules, allowed = maine
    rule = next(r for r in rules if r["id"] == "general.nfpa_16_2_6_2_point_in_room_to_exit")
    part = {"id": "L1", "readings": {"story_building_area": [{"value": 1.0, "named": {"q": "a"}}]}}
    row = {"outcome": "needs_review", "id": "L1", "values": {}, "reason": None}
    more = {"egress_travel_distance_occupied": {"room_ids_not_measured": {
        "r9": {"name": "CLOSET (40)", "why": "the point (1, 2) has no route to any exit", "stop": "no_route"}}}}
    got = panel_data.causes(rule, row, {}, part, more, {}, dict(NEW_DAY_CARE), allowed, ())
    assert [c["key"] for c in got] == ["rooms:r9"] and got[0]["words"] == "1 room has no route to an exit: CLOSET (40)"


def test_a_zoning_row_waiting_on_facts_names_them_in_the_architects_words():
    """The seed session's ADU row: its card says the facts as the "Enter …" button does, never the facts' names."""
    got = present.zoning_causes({"needs": ["accessory_dwelling_unit"], "status": present.REVIEW})
    assert got == [{"kind": "mark", "key": "facts:accessory_dwelling_unit", "words": "Enter whether an ADU is on the lot",
                    "elements": [], "needs": ["accessory_dwelling_unit"], "field": "facts.accessory_dwelling_unit",
                    "fields": ["facts.accessory_dwelling_unit"]}]


# ---- review round 1 (2026-11-22) -----------------------------------------------------------------------------------

def test_several_readings_short_whose_least_rounds_to_nothing_never_say_less_than():
    words = panel_data.how_far_words(present.FAILS, [-0.005, -5.0], True, True)
    assert not words.startswith("less than") and words == "over under every reading"


def _odyssey_view():
    return json.loads(ANSWER.read_text(encoding="utf-8"))["result"]["view"]


def test_every_cause_naming_a_room_with_no_route_is_on_the_one_rooms_card():
    """The 5 rooms were on 7 cards: the room-door travel and each room's own common path had their own, keyed by
    their words, and the room-door one named the story. Now each names its rooms by id and every one is on the rooms
    card, keyed by all of them."""
    view = _odyssey_view()
    eval_rooms = _eval_rooms()["travel_distance"]
    items = {i["id"]: i for i in view["items"]}
    ids = {r["id"] for i in view["items"] for c in i.get("causes") or [] for r in c.get("rooms") or []
           if r.get("name") in eval_rooms}
    assert len(ids) == 5
    door, = [i for i in view["items"] if i["rule"] == "general.nfpa_16_2_6_2_room_door_to_exit"
             and i["status"] == present.REVIEW]
    assert set(door["causes"][0]["elements"]) <= ids and door["causes"][0]["elements"]
    assert door["part"]["id"] not in door["causes"][0]["elements"]          # the rooms, never the story
    for g in view["groups"]:
        if not g["key"].endswith(":review"):
            continue
        rooms_cards = [c for c in g["causes"] if c["key"].startswith("rooms:")]
        assert len(rooms_cards) == 1 and set(rooms_cards[0]["elements"]) == ids
        for c in g["causes"]:
            if c is rooms_cards[0] or c["kind"] != "fix_model":
                continue
            for x in c["items"]:
                first = items[x]["causes"][0]
                assert not set(first.get("elements") or []) & ids, (c["key"], x)
                assert not any(r.get("id") in ids for r in first.get("rooms") or []), (c["key"], x)


def test_every_law_row_in_review_is_on_one_card():
    """37 of the law's own rows (the interior drawing's, the rules not written for each part, the sections not
    checked yet) had no cause and were on no card. Now every row in review has one, and each group's cards hold
    exactly its rows in review."""
    view = _odyssey_view()
    items = {i["id"]: i for i in view["items"]}
    for g in view["groups"]:
        if not g["key"].endswith((":review", ":by_hand")):
            continue
        review = {x for x in g["items"] if items[x]["status"] == present.REVIEW}
        assert all(items[x].get("causes") for x in review), g["key"]
        on_cards = [x for c in g["causes"] for x in c["items"]]
        assert set(on_cards) == review and len(on_cards) == len(set(on_cards)), g["key"]


def _interior(stop, **blanks):
    from model_measurement.interior.stops import Stop
    return "The interior drawing: " + Stop(stop, **blanks).reason


@pytest.mark.parametrize("item,kind", [
    ({"id": "egress.interior#1", "law_short": "Egress", "objects": ["w1"],
      "reason": _interior("flag_missing", what="opening W1",
                          question="it is an emergency escape and rescue opening")}, "mark"),
    # the stairs the drawing doesn't say it has all of: the architect's to state (a mark), its field the stairs
    ({"id": "egress.interior#2", "law_short": "Egress", "reason": _interior("not_read", what="stairs", key="stairs")},
     "mark"),
    ({"id": "egress.general.ibc_308_5", "law_short": "Egress", "reason": None}, "decide"),
    ({"id": "egress.not_checked_yet", "law_short": "Egress", "reason": "x"}, "measure_by_hand"),
    ({"id": "egress.has_none.stair", "law_short": "Egress", "reason": "Confirm: no stairs"}, "decide"),
    # review round 2: classed by the row's id, never by its words ("is marked as an escape opening")
    ({"id": "egress.skipped#1", "law_short": "Egress", "reason": "Window 5 is marked as an escape opening but isn't "
      "checked: no sill height. Review it"}, "measure_by_hand"),
    ({"id": "egress.nothing_applied", "law_short": "Egress", "reason": "None of the rules applied: review it"},
     "measure_by_hand"),
    ({"id": "egress.rules#maine/maine_state", "law_short": "Egress", "law_key": "maine/maine_state",
      "reason": "The rules don't pass the rule checks"}, "measure_by_hand"),
    ({"id": "egress.interior#3", "law_short": "Egress", "reason": "The interior drawing: door D2 is marked twice"},
     "fix_model"),
])
def test_a_laws_own_row_has_a_cause_by_what_it_is(item, kind):
    from design_checker import egress
    if item["id"] == "egress.general.ibc_308_5":
        item = dict(item, reason=egress.NOT_PER_PART)
        kind = "measure_by_hand"
    got, = present.law_causes(item)
    assert got["kind"] == kind and got["words"] == (item["reason"] or "needs review")
    assert got["elements"] == (item.get("objects") or [])


def test_the_measuring_names_the_room_it_stops_at_by_id_for_the_room_door_travel_and_a_rooms_common_path():
    from model_measurement.routes import measure
    got = measure(storage_in_storage())["parts"]
    story, = got["story"]
    door = story["more"]["egress_travel_from_room_door"]["room_ids_not_measured"]
    assert set(door) == {"s2"} and door["s2"]["stop"] == "no_exit_access" and door["s2"]["name"] == "s2"
    s2, = [p for p in got["space"] if p["id"] == "s2"]
    own = s2["more"]["space_common_path"]["room_ids_not_measured"]
    assert set(own) == {"s2"} and own["s2"]["why"] == s2["not_measured"]["space_common_path"]


def test_room_causes_sharing_a_room_are_one_card_keyed_and_named_by_all_its_rooms(maine):
    """storage_in_storage: s2 stops the story's travel, its room-door travel and its own common path: one card."""
    items = [i for i in _items(maine, storage_in_storage()) if i["status"] == present.REVIEW]
    cards = [c for c in grouping.cause_cards(items) if c["key"].startswith("rooms:")]
    assert len(cards) == 1 and cards[0]["key"] == "rooms:s2" and cards[0]["elements"] == ["s2"]
    door, = _of(items, "general.nfpa_16_2_6_2_room_door_to_exit")
    space = [i for i in items if (i.get("part") or {}).get("id") == "s2" and i["causes"][0]["key"] == "rooms:s2"]
    assert door["causes"][0]["elements"] == ["s2"] and space
    assert {door["id"]} | {i["id"] for i in space} <= set(cards[0]["items"])
    # two cards sharing a room are one, keyed by every room, words from every room
    a = {"kind": "fix_model", "key": "rooms:a,b", "words": "2", "elements": ["a", "b"],
         "rooms": [{"id": "a", "name": "A", "stop": "no_route"}, {"id": "b", "name": "B", "stop": "no_route"}]}
    b = {"kind": "fix_model", "key": "rooms:b,c", "words": "2", "elements": ["b", "c"],
         "rooms": [{"id": "b", "name": "B", "stop": "no_route"}, {"id": "c", "name": "C", "stop": "no_exit_access"}]}
    got = grouping.cause_cards([{"id": "1", "status": present.REVIEW, "causes": [a]},
                                {"id": "2", "status": present.REVIEW, "causes": [b]}])
    assert [(c["key"], c["elements"], c["items"]) for c in got] == [("rooms:a,b,c", ["a", "b", "c"], ["1", "2"])]
    assert got[0]["words"] == "3 rooms have no route to an exit: A, B, C"


def test_grouping_a_laws_items_gives_its_own_rows_their_causes():
    """The hook, on the Odyssey's items with the law's own rows' causes taken away: present.grouped gives them back,
    and every row in review is on a card."""
    items = _odyssey_view()["items"]
    for i in items:
        if "@" not in i["id"]:
            i.pop("causes", None)
    groups = present.grouped(items)
    review = {i["id"] for i in items if i["group"] == present.LAW_GROUP and i["status"] == present.REVIEW}
    assert all(i.get("causes") for i in items if i["id"] in review)
    on_cards = {x for g in groups for c in g.get("causes") or [] for x in c["items"]}
    assert review <= on_cards


def test_the_odyssey_answer_maker_loads_maines_law_with_no_model_description():
    """Review round 7 (P1): the script that makes the committed Odyssey answer crashed in egress.laws once it read a
    place's folder (its stand-in place had a name and inherited rulebooks only), and CI missed it: the test above is
    skipped without the model's description. This runs its patching (as_the_eval) and egress.laws, which need none.
    Its place is the real Place (rule_format.place.stand_in), so a field egress reads later can't break it."""
    from dataclasses import fields

    from design_checker import egress
    from rule_format.place import Place
    sys.path.insert(0, str(REPO / "apps/revit_addin/tools/evals"))
    import make_odyssey_answer as maker
    assert isinstance(maker.PLACE, Place)
    assert {f.name for f in fields(Place)} <= set(vars(maker.PLACE))
    real = egress.place_of
    with maker.as_the_eval():
        found = egress.laws(maker.MAINE)
    assert found["place"] == "Portland, ME (the eval)" and found["folder"] == maker.MAINE
    assert [law["key"] for law in found["laws"]] == ["maine/maine_state"] and found["laws"][0]["rules"]
    assert egress.place_of is real                                     # the patching undone
    # the stand-in for the interior measuring takes the measuring's keywords (no-stairs PR, round 2: it crashed once
    # egress passed whole= and stated_stories=)
    with maker.as_the_eval():
        got = egress.measure_interior({"format": "gordium.interior/1", "units": "in", "rooms": [], "stairs": []},
                                      whole=None, stated_stories=2)
    assert got["parts"]["stair"] is None


def test_the_odyssey_answers_route_join_never_adds_the_building_codes_door_parts():
    """Section group 6a's review: the routes now give a door part for every door (New York's door size rules), but
    the committed Odyssey answer was made with Maine's means of egress door rules not read (they read what the
    architect marks: swing, latch, panic hardware, which no door part measures). The eval's join takes the story,
    space and corridor parts only, so the answer the script makes stays the committed one."""
    sys.path.insert(0, str(REPO / "apps/revit_addin/tools/evals"))
    import make_ny_build_data as build
    import make_odyssey_answer
    desc = build.interior_of()
    with make_odyssey_answer.as_the_eval():
        got = egress.measure_interior(desc)
    assert got["parts"].get("means_of_egress_door") is None
    assert got["parts"]["story"] and got["parts"]["corridor"]


def test_a_building_fact_past_an_open_questions_readings_is_asked_beside_the_question():
    """The 13R limits PR's to-do: a row whose measure is an open question's readings (a story's occupant load under
    question 3) and that also waits on a building fact read past it stopped at the question, so the fact was asked
    only once the question was answered. needed() now goes on past the readings at each value: both are asked."""
    rule = {"check": "story_occupant_load <= 500 and sprinkled", "review_when": []}
    kinds = {"story_occupant_load": "number", "sprinkled": "boolean"}
    readings = {"story_occupant_load": [{"value": 20.0, "named": {"q": "a"}}, {"value": 40.0, "named": {"q": "b"}}]}
    assert panel_data.needed(rule, {}, kinds) == ["story_occupant_load"]                    # as before, no readings
    assert panel_data.needed(rule, {}, kinds, readings=readings) == ["story_occupant_load", "sprinkled"]
    assert panel_data.needed(rule, {"sprinkled": True}, kinds, readings=readings) == ["story_occupant_load"]


def test_a_review_condition_that_holds_is_shown_beside_the_facts_still_missing(maine):
    """The 13R limits PR's to-do: a review condition true on what is known is a person's check whatever the missing
    facts turn out to be, so its card shows beside their asks, never only once they are answered; one that reads a
    missing fact isn't shown; nor any where the rule may not apply (its applies_when waits on a missing fact: review
    round 1 of #290); and the same words never twice, a joined reason's parts included."""
    rule = {"id": "r", "kind": "rule", "for_each": "story", "check": "egress_travel_distance_occupied <= 150 and "
            "existing_change_of_use", "applies_when": "not day_care_existing",
            "review_when": [{"when": "egress_travel_distance_occupied > 10", "reason": "A person checks the route."},
                            {"when": "existing_change_of_use", "reason": "Not yet: reads the missing fact."}]}
    row = {"outcome": "needs_review", "id": "L1", "values": {"egress_travel_distance_occupied": 20.0}, "reason": None}
    got = panel_data.causes(rule, row, {}, None, {}, {}, {"day_care_existing": False}, maine[1], ())
    assert [c["key"] for c in got] == ["fact:existing_change_of_use", "review_when:A person checks the route."], got
    # the rule may not apply: its applies_when waits on the missing fact, so no person's check is shown for it
    maybe = {**rule, "applies_when": "not day_care_existing or existing_change_of_use"}
    got = panel_data.causes(maybe, row, {}, None, {}, {}, {"day_care_existing": True}, maine[1], ())
    assert not any(c["key"].startswith("review_when:") for c in got), got
    # a reason already said as a part of the row's joined reason (parts._own_reviews: two reviews holding under every
    # reading): never a card of its own again
    two = {"id": "s", "kind": "rule", "for_each": "story", "check": "story_occupant_load <= 500",
           "review_when": [{"when": "story_exit_count < 2", "reason": "A person checks the exits."},
                           {"when": "story_dwelling_units > 3", "reason": "A person checks the units."}]}
    part = {"id": "L1", "readings": {"story_occupant_load": [{"value": 20.0, "named": {"story_area_face": "a"}},
                                                             {"value": 40.0, "named": {"story_area_face": "b"}}]}}
    joined = {"outcome": "needs_review", "id": "L1", "values": {"story_exit_count": 1, "story_dwelling_units": 4},
              "reason": "A person checks the exits.; A person checks the units."}
    got = panel_data.causes(two, joined, {}, part, {}, {}, {}, maine[1], ())
    assert [c["key"] for c in got] == ["reason:A person checks the exits.; A person checks the units."], got


def test_the_rows_causes_walk_past_its_readings_to_the_facts_it_needs(maine):
    """causes() hands the part's readings to needed() (review round 1 of #290: unpinned): a story whose figure is an
    open question's readings and whose rule also needs a building fact asks the fact beside the question."""
    rule = {"id": "r", "kind": "rule", "for_each": "story", "check": "story_occupant_load <= 500 and "
            "existing_change_of_use"}
    part = {"id": "L1", "readings": {"story_occupant_load": [{"value": 20.0, "named": {"q": "a"}},
                                                             {"value": 40.0, "named": {"q": "b"}}]}}
    row = {"outcome": "needs_review", "id": "L1", "values": {}, "reason": None}
    got = panel_data.causes(rule, row, {}, part, {}, {}, {}, maine[1], ())
    assert "fact:existing_change_of_use" in [c["key"] for c in got], got


def test_a_rows_own_review_reason_is_shown_once_beside_a_fact_past_its_readings(maine):
    """Review round 2 of #290: a review holding under every reading (the row's own reason, parts._own_reviews) is
    shown even where the walk past the readings now asks a fact (it reads the readings' measure, so it can't hold on
    the known values alone); and a reason with "; " in it is never shown twice, as the row's reason and as itself."""
    part = {"id": "L1", "readings": {"story_occupant_load": [{"value": 20.0, "named": {"story_area_face": "a"}},
                                                             {"value": 40.0, "named": {"story_area_face": "b"}}]}}
    rule = {"id": "r", "kind": "rule", "for_each": "story", "check": "story_occupant_load <= 500 and "
            "existing_change_of_use", "review_when": [{"when": "story_occupant_load > 10",
                                                       "reason": "A person checks the load."}]}
    row = {"outcome": "needs_review", "id": "L1", "values": {}, "reason": "A person checks the load."}
    got = panel_data.causes(rule, row, {}, part, {}, {}, {}, maine[1], ())
    assert [c["key"] for c in got] == ["review_when:A person checks the load."], got
    # (the fact past the readings can't change the row, its review holding whatever it is: no longer asked, Ben's
    # rule, panel_data.unasked, and the review is said as itself; one that can is asked beside it, as before)
    can = {**rule, "review_when": [{"when": "story_occupant_load > 10 and existing_change_of_use",
                                    "reason": "A person checks the load."}]}
    got = panel_data.causes(can, row, {}, part, {}, {}, {}, maine[1], ())
    assert [c["key"] for c in got][0] == "fact:existing_change_of_use", got
    semi = "Fewer than two exits (1015.1 decides whether they are); a person checks."
    one = {"id": "s", "kind": "rule", "for_each": "story", "check": "story_occupant_load <= 500",
           "review_when": [{"when": "story_exit_count < 2", "reason": semi}]}
    row = {"outcome": "needs_review", "id": "L1", "values": {"story_exit_count": 1}, "reason": semi}
    got = panel_data.causes(one, row, {}, part, {}, {}, {}, maine[1], ())
    assert [c["words"] for c in got] == [semi], got
    # round 3 of #290: an applies_when reading the readings' measure can't be read on the known values, yet the row's
    # own reason holds under every reading: still shown; and an entry that isn't a condition is skipped, never a crash
    read = {**rule, "applies_when": "story_occupant_load > 0"}
    row = {"outcome": "needs_review", "id": "L1", "values": {}, "reason": "A person checks the load."}
    got = panel_data.causes(read, row, {}, part, {}, {}, {}, maine[1], ())
    assert "review_when:A person checks the load." in [c["key"] for c in got], got
    odd = {"id": "o", "kind": "rule", "for_each": "story", "check": "story_exit_count >= 2", "review_when": ["oops"]}
    got = panel_data.causes(odd, {"outcome": "needs_review", "id": "L1", "values": {}, "reason": None}, {}, None, {},
                            {}, {}, maine[1], ())
    assert [c["key"] for c in got] == ["model:story:story_exit_count:"], got


def test_a_rows_reason_past_its_readings_is_shown_beside_the_facts_the_walk_asks(maine):
    """Review round 4 of #290: readings that can't be combined, or a part that may not be of its kind, keep the row in
    review whatever the facts turn out to be: its reason is shown beside the fact the walk past the readings asks,
    never dropped because that fact's card came first."""
    rule = {"id": "r", "kind": "rule", "for_each": "story", "when_none": "not_applicable",
            "check": "story_occupant_load <= 500 and existing_change_of_use"}
    unnamed = {"id": "L1", "measures": {}, "readings": {"story_occupant_load": [{"value": 20.0}, {"value": 40.0}]}}
    maybe = {"id": "L1", "maybe": "may not be a story at all", "measures": {},
             "readings": {"story_occupant_load": [{"value": 20.0, "named": {"q": "a"}},
                                                  {"value": 40.0, "named": {"q": "b"}}]}}
    for part in (unnamed, maybe):
        rows = parts.rows(rule, {"story": [part]}, {}, maine[1])
        assert len(rows) == 1 and rows[0]["outcome"] == "needs_review", rows
        got = [c["key"] for c in panel_data.causes(rule, rows[0], {}, part, {}, {}, {}, maine[1], ())]
        assert got == ["fact:existing_change_of_use", f"reason:{rows[0]['reason']}"], got
    # round 5: readings or none, the reason stands beside the facts asked; but beside Gordium's own gap card (the
    # kind isn't read yet) it isn't said twice
    plain = {"id": "L1", "maybe": "may not be a story at all", "measures": {"story_occupant_load": 20.0}}
    rows = parts.rows(rule, {"story": [plain]}, {}, maine[1])
    got = [c["key"] for c in panel_data.causes(rule, rows[0], {}, plain, {}, {}, {}, maine[1], ())]
    assert got == ["fact:existing_change_of_use", "reason:may not be a story at all"], got
    rows = parts.rows(rule, {}, {}, maine[1])
    got = [c["key"] for c in panel_data.causes(rule, rows[0], {"gordium": "not_read", "kinds": ["story"]}, None, {},
                                               {}, {}, maine[1], ())]
    assert got == ["not_read:story"], (rows, got)
    # round 6: a "no X" row is no cause of its own; a kind whose list the drawing didn't send is said once, by that
    # card; and a reason a measure's card already says in full isn't said again
    bare = {"id": "n", "kind": "rule", "for_each": "story", "check": "existing_change_of_use",
            "when_none": "existing_change_of_use"}
    none = {"outcome": "needs_review", "id": None, "values": {}, "reason": "no stories", "none": True}
    got = [c["key"] for c in panel_data.causes(bare, none, {}, None, {}, {}, {}, maine[1], ())]
    assert got == ["fact:existing_change_of_use"], got
    unsent = {"outcome": "needs_review", "id": None, "values": {}, "reason": "the stories aren't read yet"}
    sent = {"gordium": None, "inputs": [f"the stories {each_part.NOT_SENT}"]}
    got = [c["key"] for c in panel_data.causes(rule, unsent, sent, None, {}, {}, {}, maine[1], ())]
    assert not [k for k in got if k.startswith("reason:")] and f"drawing:the stories {each_part.NOT_SENT}" in got, got
    said = "an enclosed space with no room drawn in it"
    told = {"outcome": "needs_review", "id": "L1", "values": {}, "reason": said}
    load = {"id": "s", "kind": "rule", "for_each": "story", "check": "story_occupant_load <= 500"}
    got = panel_data.causes(load, told, {}, {"id": "L1"}, {}, {"story_occupant_load": said}, {}, maine[1], ())
    assert [c["key"] for c in got] == [f"model:story:story_occupant_load:{said}"], got


def test_the_same_model_fix_on_several_parts_is_one_card_each_row_keeping_its_own_words(maine):
    """Needs-review audit of 2026-12-01 (PR #384, docs/audits/2026-12-01_four_unit_needs_review.md): the apartment's
    eight doors of one type, whose type gives no Fire Rating, were eight "Fix the model" cards for one job. A model
    fix's card key (the pane's ask's, panel_data.ASK_KEY) leaves the part's own name out (panel_data.same_fix), so the
    same reason on several parts is one card; each row's words stay whole, naming its own part, the cause keeps its
    own key (the older panel's cards, named by one cause's words, stay one per part), and a reason that differs in
    anything else keeps its own card."""
    load = {"id": "s", "kind": "rule", "for_each": "story", "check": "story_occupant_load <= 500"}

    def key(part, said):
        row = {"outcome": "needs_review", "id": part["id"], "values": {}, "reason": said}
        got = panel_data.causes(load, row, {}, part, {}, {"story_occupant_load": said}, {}, maine[1], ())
        assert [c["words"] for c in got] == [f"occupant load not measured: {said}"], got   # words whole
        assert [c["elements"] for c in got] == [[part["id"]]], got
        assert [c["key"] for c in got] == [f"model:story:story_occupant_load:{said}"], got   # the cause's own
        ask = ui_data._from_cause(got[0], "story")
        assert ask["why"] == got[0]["words"] and ask["elements"] == [part["id"]], ask
        assert ask["key"] == got[0].get(panel_data.ASK_KEY, got[0]["key"]), (ask, got)
        return ask["key"]
    one, two = {"id": "L1", "name": "Level 1"}, {"id": "L2", "name": "Level 2"}
    a = key(one, "Level 1's rooms aren't all read")
    assert a == key(two, "Level 2's rooms aren't all read") == \
        "model:story:story_occupant_load:{part}'s rooms aren't all read"
    # anything else different: its own card; a name inside a longer name or number isn't the part's (Level 1 in
    # Level 12), nor is a part with no name; nothing to share: no ask key sent
    assert key(two, "Level 2's rooms aren't all drawn") != a
    assert key(one, "Level 12's rooms aren't all read") == "model:story:story_occupant_load:Level 12's rooms aren't all read"
    assert key({"id": "L1"}, "Level 1's rooms aren't all read") == "model:story:story_occupant_load:Level 1's rooms aren't all read"
    assert key({"id": "L1", "name": "  "}, "x") == "model:story:story_occupant_load:x"
    # a name of digits only or under 3 characters is too likely to be some other figure in the reason (a level "2"
    # beside "2 exits"): never taken out, so those parts keep a card each (review round 1, finding 3)
    assert key({"id": "L2", "name": "2"}, "2 has 2 exits") == "model:story:story_occupant_load:2 has 2 exits"
    assert key({"id": "B", "name": "B1"}, "B1 is short") == "model:story:story_occupant_load:B1 is short"
    assert key({"id": "B", "name": "101"}, "101 is digits") == "model:story:story_occupant_load:101 is digits"
    row = {"outcome": "needs_review", "id": "L1", "values": {}, "reason": "x"}
    got = panel_data.causes(load, row, {}, one, {}, {"story_occupant_load": "x"}, {}, maine[1], ())
    assert panel_data.ASK_KEY not in got[0], got
    # a name with the regex's own characters is the name, said whole: the four-unit apartment's door type
    door = 'Single-Flush: Door 36" x 84" (NY four-unit eval) (D01)'
    assert panel_data.same_fix(f"the door {door}'s type gives no Fire Rating", {"name": door}) == \
        "the door {part}'s type gives no Fire Rating"
    assert panel_data.same_fix(None, {"name": door}) == ""


@pytest.mark.parametrize("check,values,want", [
    ("ok and a <= 2", {"a": 3, "ok": True}, "a"),                        # an `and`: its one comparison decides
    ("b >= 5 or a <= 2", {"a": 1, "b": 1}, "a"),                          # an `or`: the one branch not worked out false
    ("a <= 2 and b <= 3", {"a": 1, "b": 1}, None),                       # two comparisons: no one margin
])
def test_a_compound_check_still_finds_its_one_comparison(check, values, want):
    """GOD-28 review round 1: the figure's own helper once shadowed `_holds`, so every `and` / `or` check (Tables 504.4
    and 506.2) lost its how-far and figure silently (the caller swallows the error)."""
    got = panel_data._one_compare(check, values, {"a": "number", "b": "number", "x": "number", "ok": "boolean"})
    assert (got[0] if got else None) == want


def test_every_figure_on_a_real_check_reads_as_its_status(maine):
    """Every figure the day care's check carries (passes and fails, several branches) reads the way its item's status,
    the checker's, says (GOD-28 review round 7: the figure decides nothing)."""
    signs = {v: k for k, v in panel_data.SIGNS.items()}
    seen = 0
    for branch in (26, 0):
        for item in _items(maine, day_care(branch=branch)):
            if (f := item.get("figure")) is not None:
                _reads_as(f, signs[f["sign"]], item["status"])
                seen += 1
    assert seen > 0


@pytest.mark.parametrize("bad", [math.inf, -math.inf, math.nan])
def test_no_figure_of_a_measure_that_isnt_a_real_number(bad):
    """A measure that isn't a real number (the checker treats it as missing: the row is in review) has no figure, and
    nothing raises (review round 11: _floor raised on inf); a real one beside it still has its figure."""
    rule = {"id": "s1", "for_each": "stair", "check": "stair_riser_height <= 7.75"}
    for riser, figured in ((bad, False), (7.5, True)):
        part = {"measures": {"stair_riser_height": riser}}
        row = {"outcome": "needs_review" if not figured else "pass", "part": "stair", "id": "s"}
        got = panel_data.figures(rule, row, part, {}, {}, None)
        assert ("figure" in got) == figured, got


@pytest.mark.parametrize("check,riser,outcome,want", [
    ("stair_riser_height <= 7.75", 7.75 + 1e-7, "pass", "about at the limit"),          # never "0.01 in over"
    ("stair_riser_height < 7.75", 7.75 - 1e-7, "fail", "about at the limit, not under it"),   # round 2: a strict
    ("stair_riser_height < 7.75", 7.75 + 1e-7, "fail", "about at the limit, not under it"),   # miss is this one
    ("stair_riser_height < 7.75", 7.75 + 1e-7, "needs_review", "about at the limit, not under it; see why"),
    ("stair_riser_height < 7.75", 7.75, "fail", "at the limit, not under it"),     # never "if confirmed"/"here; see why"
    ("stair_riser_height <= 7.75", 7.75 + 1e-7, "needs_review", "about at the limit if confirmed"),
    ("stair_riser_height <= 7.75", 7.75 + 0.5, "fail", "0.5 in over"),
])
def test_a_rows_how_far_counts_what_the_checker_counts_equal(check, riser, outcome, want):
    """GOD-32 review round 1: through figures(), as a row gets it, a reading the checker counts equal to its limit is
    "about at the limit", never a distance (it fails if figures() stops passing each reading's _near)."""
    rule = {"id": "s1", "for_each": "stair", "check": check}
    got = panel_data.figures(rule, {"outcome": outcome, "part": "stair", "id": "s"},
                             {"measures": {"stair_riser_height": riser}}, {}, {}, None)
    assert got.get("how_far") == want, got


def test_equation_5_1s_area_counts_what_the_checker_counts_equal():
    """GOD-32 review round 1: an area the checker counts at Table 506.2's A_t, or at the most a frontage increase
    allows, is said that way, never "0.01 sq ft over" (A_t 34,000, N_s 8,500, the most I_f 0.75: most 40,375)."""
    split = (34000.0, 8500.0, 0.75)
    at_table = panel_data._frontage_figures(present.REVIEW, [34000.00001], split)
    assert at_table["how_far"] == "about at the limit if confirmed", at_table
    two = panel_data._frontage_figures(present.REVIEW, [34000.00001, 36000.0], split)
    assert not two["how_far"].startswith("0.01"), two
    at_most = panel_data._frontage_figures(present.REVIEW, [40375.00001], split)
    assert "over the most" not in at_most["how_far"] and "frontage increase (I_f) of at least 0.75" in at_most["how_far"], at_most
    over = panel_data._frontage_figures(present.FAILS, [40400.0], split)
    assert over["how_far"] == "25 sq ft over the most a frontage increase allows (40,375 sq ft)", over


def test_a_strict_pass_with_under_a_cent_of_room_never_says_at_the_limit():
    """GOD-32 review round 1: under a strict limit (< or >), "at the limit" reads as failing; a pass with room under a
    cent says it has room. Exactly at a non-strict limit it is at the limit."""
    v, lim = 333333.3324487708, 333333.3333333333          # < lim: passes (room 0.00088, past AT_LIMIT's 0.00033)
    assert _checker(ast.Lt, v, lim) == present.COMPLIES
    words = panel_data.how_far_words(present.COMPLIES, [panel_data._margin(v, ast.Lt, lim)], "in", True,
                                     [panel_data._near(v, lim)])
    assert words == "less than 0.01 in to spare"


@pytest.mark.parametrize("outcome,want_far", [
    ("needs_review", "less than 0.01 in to spare if confirmed"),
    ("fail", "less than 0.01 in room here; see why"),
])
def test_room_under_a_cent_on_a_strict_limit_reads_as_met_in_both_lines(outcome, want_far):
    """GOD-32 review round 3: < 7.75 at 7.746 is met (0.004 in of room). On a row in review, or failing another way,
    the how-far says room and the figure reads as met (never "7.75 in measured · < 7.75 in allowed", nor "at the
    limit here; see why", which read as this comparison's miss)."""
    rule = {"id": "s1", "for_each": "stair", "check": "stair_riser_height < 7.75"}
    got = panel_data.figures(rule, {"outcome": outcome, "part": "stair", "id": "s"},
                             {"measures": {"stair_riser_height": 7.746}}, {}, {}, None)
    assert got["how_far"] == want_far, got
    _reads_as(got["figure"], ast.Lt, present.COMPLIES)


def test_a_fail_never_says_met_here_of_a_reading_counted_equal():
    """GOD-32 review round 4: the limit is read as a decimal (100 / 7), the checker compares the exact one, so a
    reading it fails can be counted equal here: said "about at the limit; see why", never "here" (met here). And
    room under a cent over several readings on a row failing another way reads in order."""
    check, r = "stair_riser_height <= 100 / 7", 14.285715285714286
    assert formula.evaluate(check, {"stair_riser_height": r}, {"stair_riser_height": "number"}) is False
    got = panel_data.figures({"id": "s1", "for_each": "stair", "check": check}, {"outcome": "fail", "part": "stair",
                             "id": "s"}, {"measures": {"stair_riser_height": r}}, {}, {}, None)
    assert "here" not in got["how_far"], got
    assert panel_data.how_far_words(present.FAILS, [0.001, 0.0005], "in", True) ==         "less than 0.01 in room here at worst; see why"
    assert panel_data.how_far_words(present.FAILS, [6.0, 8.0], "ft", True) == "at least 6 ft room here; see why"


def test_equation_5_1s_over_is_worked_out_exactly_however_large():
    """GOD-32 review round 5: Table 506.2's large areas (153,000 sq ft): in floats 153,000.64 - 153,000 was said
    "0.65 sq ft over"; exactly it is 0.64, over the table's area and over the most a frontage increase allows."""
    split = (153000.0, 51000.0, 0.75)
    assert panel_data._frontage_figures(present.REVIEW, [153000.64], split)["how_far"].startswith(
        "0.64 sq ft over the table's 153,000 sq ft")
    most = round(153000 + 0.75 * 51000 + 0.64, 2)
    assert panel_data._frontage_figures(present.FAILS, [most], split)["how_far"].startswith("0.64 sq ft over the most")


@pytest.mark.parametrize("op", [ast.Gt, ast.Lt, ast.GtE, ast.LtE])
def test_a_reading_exactly_at_its_limit_is_said_as_the_same_number(op):
    """GOD-32 review round 5: exactly at the limit, the figure says the one number twice (17.47 > 17.47, beside "at
    the limit, not over it"), never a made-up gap of a cent (17.46 > 17.47)."""
    status = _checker(op, 17.466, 17.466)
    words = panel_data.figure([17.466], [17.466], op, "in", status)["words"]
    head, need = words.split(" measured · ")
    assert head == need.split(" ", 1)[1].rsplit(" ", 1)[0], words


def test_equation_5_1s_area_line_says_about_where_the_words_do():
    """GOD-32 review round 6: an area the checker counts at A_t or at the most a frontage increase allows is said
    "about" it on the area line too, never a cent over beside "about at the limit"; the most is said rounded down."""
    split = (9000.0, 3000.0, 0.75)
    at_table = panel_data._frontage_figures(present.COMPLIES, [9000.000001], split)
    assert at_table["how_far"] == "about at the limit"
    assert at_table["limit_length"]["words"].startswith("building area about 9,000 sq ft, needs"), at_table
    at_most = panel_data._frontage_figures(present.REVIEW, [11250.000001], split)
    assert at_most["limit_length"]["words"].startswith("building area about 11,250 sq ft, needs"), at_most
    odd = panel_data._frontage_figures(present.FAILS, [333333.706], (333333.33, 0.75, 0.5))
    assert "(333,333.7 sq ft)" in odd["how_far"], odd                  # 333,333.705 said down, never 333,333.71


def test_about_follows_the_worst_reading_as_the_figure_does():
    """GOD-32 review round 6: one reading exactly at a ≤ limit and a worse one within AT_LIMIT over it: both lines
    say "about" (the figure's worst is the one within AT_LIMIT)."""
    values, limits = [7.75, 7.7500001], [7.75, 7.75]
    margins = [panel_data._margin(v, ast.LtE, l) for v, l in zip(values, limits)]
    near = [panel_data._near(v, l) for v, l in zip(values, limits)]
    assert panel_data.how_far_words(present.COMPLIES, margins, "in", True, near).startswith("about at the limit")
    assert panel_data.figure(values, limits, ast.LtE, "in", present.COMPLIES)["words"].startswith("worst about")


def test_a_researched_readings_card_asks_to_confirm_it_and_an_unstated_facts_card_asks_the_fact(maine):
    """GOD-140, review round 1: a row whose measure is a reading researched to Gordium's reading (a story's area face)
    gets the card "Confirm the reading Gordium used", and a story's 1004.5.1 increase reading the building fact's own
    card (Gordium: Occupant load increased), never "An open question about the law decides this"; a true open question
    (a dead end's door) keeps that headline. The card is keyed by the row's questions (never "question:" alone)."""
    from design_checker import ui_data
    from rule_format import parts as part_rules
    rule = {"id": "r", "kind": "rule", "for_each": "story", "check": "story_occupant_load <= 30"}
    for tag, answers, kind, head in (
            ("story_area_face", ("inside", "outer_faces"), ui_data.DECIDE, "Confirm the reading Gordium used"),
            ("occupant_load_increase", ("as_table", "increased"), ui_data.MARK,
             ui_data.FIELD_HEADLINES["building.occupant_load_increased"]),
            ("door_ends_dead_end", ("with_door", "without_door"), ui_data.OPEN_QUESTION,
             "An open question about the law decides this")):
        a, b = ({tag: answers[0]}, {tag: answers[1]})
        part = {"id": "L1", "readings": {"story_occupant_load": [{"value": 20.0, "named": a},
                                                                 {"value": 40.0, "named": b}]}}
        row = {"outcome": "needs_review", "id": "L1", "values": {}, "reason": part_rules.reading_words([a, b], [a], [b])}
        got = [c for c in panel_data.causes(rule, row, {}, part, {}, {}, {}, maine[1], ())
               if c["key"].startswith("question:")]
        assert [c["key"] for c in got] == [f"question:{tag}"], (tag, got)
        ask = ui_data._from_cause(got[0], "rule")
        assert (ask["kind"], ask["headline"]) == (kind, head), (tag, ask)


def test_a_readings_card_is_keyed_by_its_question_when_the_row_waits_on_another_measure(maine):
    """GOD-140, review round 1: the twelve-unit's bedrooms wait on their exit count beside their occupant load's
    readings (parts.WAITS_ON); the readings' card was keyed "question:" with no question, so every such row, whatever
    its question, shared one card headed "An open question about the law". Now keyed by its own question."""
    from rule_format import parts as part_rules
    # Table 1006.2.1's R-2 row as the rulebook words it (general.bc_table_1006_2_1_r2), its exits and common path
    # waiting, its occupant load two readings (0.72 and 0.99 occupants: a twelve-unit bedroom)
    rule = {"id": "r", "kind": "rule", "for_each": "space", "applies_when": 'occupancy_group in ["R-2"]',
            "check": 'space_is_exit or space_exit_count >= 2 or (space_occupant_load <= 20 and (sprinklered_903_3_1_1 '
                     'or (sprinklered_903_3_1_2 and occupancy_group in ["R-1", "R-2", "R-3", "R-4"])) and '
                     'space_common_path <= 125)'}
    a, b = {"occupant_load_area": "room_area"}, {"occupant_load_area": "grossed_up_or_increased"}
    part = {"id": "S1", "readings": {"space_occupant_load": [{"value": 0.72, "named": a}, {"value": 0.99, "named": b}]}}
    row = {"outcome": "needs_review", "id": "S1", part_rules.WAITS_ON: ["space_exit_count", "space_common_path"],
           "values": {"space_is_exit": False, "space_exit_count": None, "space_common_path": None,
                      "space_occupant_load": None},
           "reason": part_rules.reading_words([a, b], [], [a, b])}
    got = [c["key"] for c in panel_data.causes(rule, row, {}, part, {}, {}, {}, maine[1], ())
           if c["key"].startswith("question:")]
    assert got == ["question:occupant_load_area"], got


def test_a_stated_increase_is_never_asked_again_its_load_a_persons_check(maine):
    """Review round 2 of #602: where the building states the design takes 1004.5.1's increase, the story's two
    readings (as Table 1004.5 counts it, at most one per 7 sq ft) ask a person to check the design's load, never the
    Yes/No mark it already answered."""
    from design_checker import occupant_load, ui_data
    from rule_format import parts as part_rules
    rule = {"id": "r", "kind": "rule", "for_each": "story", "check": "story_occupant_load <= 30"}
    a, b = {occupant_load.INCREASE_TAKEN: "as_table"}, {occupant_load.INCREASE_TAKEN: "increased"}
    part = {"id": "L1", "readings": {"story_occupant_load": [{"value": 21.0, "named": a}, {"value": 257.1, "named": b}]}}
    row = {"outcome": "needs_review", "id": "L1", "values": {}, "reason": part_rules.reading_words([a, b], [a], [b])}
    assert "isn't stated" not in row["reason"] and "isn't given" in row["reason"]
    got = [c for c in panel_data.causes(rule, row, {}, part, {}, {}, {}, maine[1], ()) if c["key"].startswith("question:")]
    ask = ui_data._from_cause(got[0], "rule")
    assert (ask["kind"], ask["headline"]) == (ui_data.DECIDE, ui_data.INCREASE_TAKEN_HEADLINE), ask
    assert "by hand" not in ask["headline"], ask   # the pane says review, never "by hand" (review round 5 of #602)


# ---- the 2026-12-21 correctness audit: links, own sections, how far, fractions, broken words ----------------------

def test_a_building_code_quote_opens_its_pdf_at_its_page():
    """No Building or Residential Code row could open the law (detail.cited empty): each quote now links the PDF
    itself (sources.yaml pdf_url) at its page, searching its first words, and the row's links are its quotes', its
    own first. A book kept outside the repo that names no pdf_url gets no link (never its repo address, which holds
    no copy), and a row's quotes are shown with words the PDF broke across lines joined."""
    laws = {law["key"]: law for law in egress.laws("regulations/jurisdictions/new_york/ithaca_city")["laws"]}
    bc = laws["new_york/new_york_state_building"]
    rule = next(r for r in bc["rules"] if r["id"] == "general.bc_1012_2_slope")
    item = egress._decorated(each_part._item("x", "general.bc_1012_2_slope", "Ramps", present.REVIEW, ""), bc, rule)
    d = item["detail"]
    pdf = "https://archive.org/download/gov.ny.building.2025/gov.ny.building.2025.pdf#page=335"
    assert item["code"]["section"] == "1012.2" and d["citation"].startswith("1012.2, ")
    assert d["quotes"][0]["link"].startswith(pdf + "&search=") and "Slope" in d["quotes"][0]["link"]
    assert [c["citation"] for c in d["cited"]] == ["1012.2, PDF p.335", "1012.1, PDF p.335"]
    assert d["links"] == [c["link"] for c in d["cited"]]
    riser = next(r for r in bc["rules"] if r["id"] == "general.bc_1011_5_2_riser_height")   # 4 quotes, 1 section, 1 page
    r = egress._decorated(each_part._item("y", riser["id"], "Stair", present.REVIEW, ""), bc, riser)["detail"]
    assert len(r["quotes"]) > 1 and [c["citation"] for c in r["cited"]] == ["1011.5.2, PDF p.332"]   # said once
    assert r["cited"][0]["link"] == r["quotes"][0]["link"] != r["quotes"][1]["link"]
    assert "horizontal" in d["quotes"][0]["text"] and "horizon- tal" in rule["sources"][0]["quote"]
    # the book's own words stay word for word where they are checked against the rulebook (permit_sheets.source)
    assert item["code"]["quote"] == " ".join(rule["sources"][0]["quote"].split())
    house = laws["new_york/new_york_state"]
    rule = house["rules"][0]
    item = egress._decorated(each_part._item("h", rule["id"], "r", present.REVIEW, ""), house, rule)
    assert item["detail"]["links"][0].startswith(
        "https://archive.org/download/gov.ny.residential.2025/gov.ny.residential.2025.pdf#page=")
    entry = {"file": "a.pdf", "kept_outside_repo": True}
    assert present.law_link("a.pdf", 3, "words", entry, REPO) is None                 # no PDF to open: no link
    assert present.law_link("a.pdf", None, "words", {**entry, "pdf_url": "https://x.org/a.pdf"}, REPO) is None
    assert present.law_link("a.pdf", 3, "", {**entry, "pdf_url": "https://x.org/a.pdf"}, REPO) ==         "https://x.org/a.pdf#page=3"


def test_a_riser_that_fails_one_of_two_gated_limits_says_how_far_over():
    """BCNYS 1011.5.2 (riser at most 7 in; 7 3/4 in Group R-3, exception 3) is one check with two limits behind an
    `or`, so a fail had no one comparison and said no how-far (the audit: Stair 2's 7.5 in risers). The branch its
    gate shuts (not R-3) is no way to comply, so the other decides: 0.5 in over. In R-3 both are open, and the
    loosest limit is the least that would comply (7.75); a gate not worked out says nothing."""
    rule = next(r for r in load(REPO / "regulations/jurisdictions/new_york/new_york_state_building/"
                                       "5_building_code_rules/drafted/general.yaml")["rules"]
                if r["id"] == "general.bc_1011_5_2_riser_height")
    from rule_format.rulebook import _kinds
    kinds = _kinds({"occupancy_group": ["R-2", "R-3"]}, parts.measure_kinds("stair"))
    at = lambda riser, group=None: panel_data._one_compare(rule["check"], {
        "stair_riser_height": riser, "stair_riser_variation": 0, **({"occupancy_group": group} if group else {})}, kinds)
    assert at(7.5, "R-2")[:3] == ("stair_riser_height", ast.LtE, 7.0)
    assert at(8, "R-3")[:3] == ("stair_riser_height", ast.LtE, 7.75)
    assert at(6.5, "R-2")[:3] == ("stair_riser_height", ast.LtE, 7.0)       # a pass, as before
    assert at(7.5) is None                                                     # the group not known: no figure
    assert panel_data.figure([7.5], [7.0], ast.LtE, "in", present.FAILS)["words"] == "7.5 in measured · ≤ 7 in allowed"
    assert panel_data.how_far_words(present.FAILS, [panel_data._margin(7.5, ast.LtE, 7.0)], "in", True) == "0.5 in over"
    # an `or` whose branches compare different measures has no one limit: nothing is made up
    two = "a_len <= 7 or b_len <= 3"
    assert panel_data._one_compare(two, {"a_len": 8, "b_len": 4}, {"a_len": "number", "b_len": "number"}) is None
    # a false term that reads the measure is no gate (review round 1): never "1 in over" for a 0.25 in miss
    for shape in ('x <= 7 or (g == "R-3" and 7.75 >= x)', 'x <= 7 or (g == "R-3" and (x <= 7.75 or x <= 7.5))'):
        got = panel_data._one_compare(shape, {"x": 8, "g": "R-3"}, _kinds({"g": ["R-2", "R-3"]}, {"x": "number"}))
        assert got is None or got[2] == 7.75, (shape, got)
    gated = panel_data._one_compare('x <= 7 or (g == "R-3" and x <= 7.75)', {"x": 8, "g": "R-2"},
                                    _kinds({"g": ["R-2", "R-3"]}, {"x": "number"}))
    assert gated[2] == 7.0                                                    # a real gate still sets its branch aside


@pytest.mark.parametrize("value, want", [(0.375, "3/8"), (1.125, "1 1/8"), (0.3125, "5/16"), (0.5, None),
                                         (7.75, None), (0.37, None), (0.0, None), (1 / 3, None), (2, None)])
def test_a_fraction_of_an_inch_two_decimals_cant_say_is_written_as_the_law_writes_it(value, want):
    assert panel_data.inch_fraction(value) == want


def test_three_eighths_is_never_printed_as_point_three_seven():
    """BCNYS 1011.5.4 and RCNYS R318.7.5.1: riser and tread variation at most 3/8 in, printed "0.37 in" (a limit
    the law doesn't write) and "0.37 in to spare"."""
    f = panel_data.figure([0.0], [0.375], ast.LtE, "in", present.COMPLIES)
    assert f["words"] == "0 in measured · ≤ 3/8 in allowed"
    assert panel_data.how_far_words(present.COMPLIES, [panel_data._margin(0.0, ast.LtE, 0.375)], "in",
                                    True) == "3/8 in to spare"
    assert panel_data.how_far_words(present.REVIEW, [panel_data._margin(1.5, ast.LtE, 0.375)], "in",
                                    True) == "1 1/8 in over; see why"
    fail = panel_data.figure([0.38], [0.375], ast.LtE, "in", present.FAILS)
    assert fail["words"] == "0.38 in measured · ≤ 3/8 in allowed"         # reads as missing it, as it does
    assert panel_data.said_number("1 1/8 in") == Fraction(9, 8) and panel_data.said_number("3/8 in") == Fraction(3, 8)
    # feet keep decimals: no fraction of a foot is the law's way
    assert "3/8" not in panel_data.figure([0.0], [0.375], ast.LtE, "ft", present.COMPLIES)["words"]
    # every phrasing, not only one reading's (review round 1): room here, at least over, up to over
    hf = panel_data.how_far_words
    assert hf(present.FAILS, [0.375], "in", True) == "3/8 in room here; see why"
    assert hf(present.FAILS, [-0.375, -0.5], "in", True) == "at least 3/8 in over"
    assert hf(present.REVIEW, [0.375, -0.375], "in", True) == "up to 3/8 in over under some reading; see why"
    assert hf(present.FAILS, [0.375, 0.5], "in", True) == "at least 3/8 in room here; see why"


def test_a_word_the_pdf_broke_across_lines_is_joined_only_where_the_law_writes_it_whole():
    words = frozenset({"minimum", "occupant", "horizontal"})
    assert egress.unbroken("a mini- mum of occu- pant load, horizon- tal", words) == \
        "a minimum of occupant load, horizontal"
    # never a made-up word: a compound the law writes hyphenated kept so, a number's hyphen kept, and a word the
    # book never writes whole left as printed (review round 1: "audi- torium" read "audi-torium")
    assert egress.unbroken("self- closing at 12.5- percent", words | {"self-closing"}) == "self-closing at 12.5-percent"
    assert egress.unbroken("each audi- torium, cellu- lose", words) == "each audi- torium, cellu- lose"
    assert egress.unbroken("Group R-2 and 1- 1/2 in", words) == "Group R-2 and 1- 1/2 in"
    # an occupancy group the PDF broke at its hyphen (907.2.8.1's "Group R- 1 occupancies")
    assert egress.unbroken("in Group R- 1 occupancies and H- 2", words) == "in Group R-1 occupancies and H-2"
    # a compound's last part broken ("fire-resis- tance-rated"), and a suspended hyphen kept ("1-inch- to 2-inch")
    assert egress.unbroken("fire-resis- tance-rated, Fire-retardant- treated",
                           words | {"resistance", "retardant-treated"}) == "fire-resistance-rated, Fire-retardant-treated"
    # the words a law's quotes give: its whole words and each hyphenated pair it writes
    got = egress._quote_words({"rules": [{"sources": [{"quote": "fire-retardant-treated wood, mini- mum"}]}]})
    assert {"fire-retardant", "retardant-treated", "wood"} <= got and "minimum" not in got and "mini" not in got
    assert egress.unbroken("1-inch- to 2-inch", words) == "1-inch- to 2-inch"


def test_a_reading_no_one_is_asked_gives_no_card_beside_a_waiting_measure_and_its_card_where_none_waits(maine):
    """Chain D (#596's review round 1 beside GOD-140's every-measure tags): a door's occupants given as their two ends
    (READING_QUESTIONS `asks: False`, no question for the architects) on a row that also waits on the door's width: the
    width's card is the one to act on, no question card beside it. With nothing waiting, the readings' card is the
    row's only one and stays, keyed by its question."""
    from rule_format import parts as part_rules
    assert part_rules.READING_QUESTIONS["door_occupants_served"]["asks"] is False
    rule = {"id": "r", "kind": "rule", "for_each": "door", "check": "moe_door_clear_width >= 0.2 * moe_door_occupant_load"}
    a, b = {"door_occupants_served": "rooms_that_must_pass"}, {"door_occupants_served": "rooms_that_may_pass"}
    part = {"id": "D1", "readings": {"moe_door_occupant_load": [{"value": 10.0, "named": a},
                                                                {"value": 60.0, "named": b}]}}
    waiting = {"outcome": "needs_review", "id": "D1", part_rules.WAITS_ON: ["moe_door_clear_width"],
               "values": {"moe_door_clear_width": None, "moe_door_occupant_load": None},
               "reason": part_rules.reading_words([a, b], [], [])}
    keys = [c["key"] for c in panel_data.causes(rule, waiting, {}, part, {}, {}, {}, maine[1], ())]
    assert not [k for k in keys if k.startswith("question:")], keys
    alone = {**rule, "check": "moe_door_occupant_load <= 30"}
    given = {"outcome": "needs_review", "id": "D1", "values": {"moe_door_occupant_load": None},
             "reason": part_rules.reading_words([a, b], [a], [b])}
    keys = [c["key"] for c in panel_data.causes(alone, given, {}, part, {}, {}, {}, maine[1], ())]
    assert [k for k in keys if k.startswith("question:")] == ["question:door_occupants_served"], keys
