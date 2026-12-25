"""What the ground given outside an escape opening (`ground_outside`: in Revit, a Toposolid the architect marks as the
finished ground, sampled at the wall's outer face) measures for an opening that sends `stated_well`: whether its clear
opening's bottom is below the adjacent grade (BCNYS 1031.5, RCNYS R319.4), and the least depth its area well can have.
A statement wins over the ground, unless the two disagree by more than 1/16 in: then neither is used, the reason naming
both. Never a guess: a ground within 1/16 in of the bottom, a ground that can't be read or an unknown bottom gives no
value, and the least depth reaches the rules only past 44 in, as a reading to confirm.

base()'s escape opening: its clear bottom at 20 in (inches throughout)."""

import functools
import re
from pathlib import Path

import pytest
import yaml

from model_measurement.interior import measure
from model_measurement.interior.openings import DEPTH_READING, LADDER_DEPTH

from test_interior_measures import base

REPO = Path(__file__).parents[3]


def ground(at, well=None, **kw):
    d = base()
    d["openings"][0].update(ground_outside=at, stated_well={} if well is None else well, **kw)
    return d


def part(d):
    return measure(d)["parts"]["emergency_escape_opening"][0]


# ---- below grade --------------------------------------------------------------------------------------------------

@pytest.mark.parametrize("at, below", [(21, True), (19, False), ([10, 30], True), ([0, 19.9], False),
                                       (20 + 1 / 8, True), (20 - 1 / 8, False)])
def test_the_ground_over_the_clear_bottom_measures_below_grade_and_under_it_not(at, below):
    p = part(ground(at))
    assert p["measures"]["opening_below_grade"] is below
    assert "opening_below_grade" not in p["not_measured"] and "opening_below_grade" not in p.get("stated", {})


def test_sloped_ground_over_one_end_of_the_bottom_is_below_grade():
    # grade is the finished ground "adjoining the building" (RCNYS R202): over part of the bottom is below it there
    p = part(ground([12, 26]))
    assert p["measures"]["opening_below_grade"] is True


@pytest.mark.parametrize("at", [20, 20 + 1 / 32, 20 - 1 / 32, [19, 20.05]])
def test_a_ground_within_a_sixteenth_of_the_bottom_settles_nothing(at):
    p = part(ground(at))
    assert "opening_below_grade" not in p["measures"]
    assert "within 1/16 in of its clear opening's bottom" in p["not_measured"]["opening_below_grade"]
    assert "(its below-grade mark)" in p["not_measured"]["opening_below_grade"]


def test_no_bottom_known_or_a_ground_that_cant_be_read_settles_nothing():
    p = part(ground(30, frame=None))
    assert "clear opening's bottom isn't known" in p["not_measured"]["opening_below_grade"]
    p = part(ground("high"))
    assert "the ground outside it can't be read" in p["not_measured"]["opening_below_grade"]


def test_no_ground_given_changes_nothing():
    d = base()
    d["openings"][0].update(ground_outside=None, stated_well={})
    p = part(d)
    assert "opening_below_grade" not in p["measures"] and "area_well_depth" not in p["measures"]
    assert "doesn't state" in p["not_measured"]["opening_below_grade"]
    d["openings"][0]["stated_well"] = {"below_grade": True, "depth": 30}
    p = part(d)
    assert (p["measures"]["opening_below_grade"], p["measures"]["area_well_depth"]) == (True, 30.0)
    assert "confirm" not in p


@pytest.mark.parametrize("at", [30, 60, 80])
def test_an_opening_the_ground_shows_below_grade_gets_no_grade_floor_answer(at):
    # it stands in a well whose floor isn't drawn: the well's floor and the ground around it are both "the finished
    # ground level adjacent to the opening" (open question 4.6), so the 5 sq ft exception is never given on one alone
    p = part(ground(at))
    assert "opening_at_grade" not in p["measures"]
    assert "open question (4.6)" in p["not_measured"]["opening_at_grade"]
    # over the ground, the ground around it is the one adjoining it (within 1/16 in of it: not settled, below)
    assert part(ground(19))["measures"]["opening_at_grade"] is True
    assert part(ground(0))["measures"]["opening_at_grade"] is True
    assert part(ground(-30))["measures"]["opening_at_grade"] is False


@pytest.mark.parametrize("at, well", [(0, {"below_grade": True}), (20 + 1 / 32, {"below_grade": True}),
                                      (20, {}), (30, {"below_grade": False}), ("high", {})])
def test_grade_floor_is_answered_only_once_below_grade_is_settled_as_no(at, well):
    # stated below grade (the ground contradicting it, or within 1/16 in), the ground within 1/16 in, a statement the
    # ground contradicts, a ground that can't be read: it may stand in a well whose floor isn't drawn (review round 1)
    p = part(ground(at, well))
    assert "opening_at_grade" not in p["measures"]
    assert "open question (4.6)" in p["not_measured"]["opening_at_grade"] or "isn't a length" in         p["not_measured"]["opening_at_grade"]
    assert part(ground(0, {"below_grade": False}))["measures"]["opening_at_grade"] is True


def test_a_window_stated_below_grade_never_passes_the_grade_floor_area_on_a_ground_it_disputes():
    # 30 in by 27 in clear (5.625 sq ft): enough only for a grade-floor opening (RCNYS R319.2.1, 5 sq ft, else 5.7)
    from rule_format import parts
    from rule_format.rulebook import Context, load
    ny = REPO / "regulations/jurisdictions/new_york/new_york_state"
    rule = next(r for r in load(ny / "5_building_code_rules/drafted/general.yaml")["rules"]
                if r["id"] == "general.r319_2_1_escape_opening_min_net_clear_area")
    allowed = Context.for_jurisdiction(ny).allowed()
    for at in (0, 20 + 1 / 32):
        d = ground(at, {"below_grade": True})
        d["openings"][0]["frame"]["top"] = 47
        p = part(d)
        rows = parts.rows(rule, {"emergency_escape_opening": [{"id": "o", "within": "r", "measures": p["measures"]}],
                                 "sleeping_room": [{"id": "r", "measures": {}}]}, {}, allowed)
        assert rows[0]["outcome"] != "pass", (at, rows[0])


def test_a_drawn_well_keeps_its_own_reading():
    # the drawn well's own floor and depth are the drawing's: the ground doesn't measure below grade beside one
    p = part(ground(30, area_well={"floor_elevation": -10, "width": 36, "projection": 36}))
    assert "opening_below_grade" not in p["measures"]
    assert "doesn't state" in p["not_measured"]["opening_below_grade"]


# ---- a statement and the ground disagreeing ------------------------------------------------------------------------

def test_stated_below_grade_with_the_ground_under_every_bottom_is_no_value_naming_both():
    p = part(ground(0, {"below_grade": True}))
    why = p["not_measured"]["opening_below_grade"]
    assert "opening_below_grade" not in p["measures"]
    assert "is stated to be below the adjacent grade, yet the model shows the ground outside it at 0 in, 20 in below " \
           "its clear opening's bottom" in why and "(its below-grade mark)" in why


def test_stated_not_below_grade_with_the_ground_over_a_bottom_is_no_value_naming_both():
    p = part(ground(30, {"below_grade": False}))
    why = p["not_measured"]["opening_below_grade"]
    assert "is stated not to be below the adjacent grade, yet the model shows the ground outside it at 30 in" in why


@pytest.mark.parametrize("at, said", [(20.03, True), (19.97, True), (20.03, False), (19.97, False),
                                      (40, True), (0, False)])
def test_a_statement_the_ground_agrees_with_within_a_sixteenth_wins(at, said):
    p = part(ground(at, {"below_grade": said}))
    assert p["measures"]["opening_below_grade"] is said


# ---- the least depth -----------------------------------------------------------------------------------------------

def test_a_well_deeper_than_44_in_whatever_its_floor_gets_the_least_depth_as_a_reading_to_confirm():
    p = part(ground(80))                                    # 80 - 20: at least 60 in deep
    assert p["measures"]["area_well_depth"] == 60.0
    assert p["confirm"] == {"area_well_depth": DEPTH_READING.format(least="60")}
    assert "Gordium's reading" in p["confirm"]["area_well_depth"]


@pytest.mark.parametrize("at", [21, 50, 20 + LADDER_DEPTH, 20 + LADDER_DEPTH + 1 / 32])
def test_a_least_depth_of_44_in_or_less_isnt_handed_to_the_rules(at):
    p = part(ground(at))
    assert "area_well_depth" not in p["measures"] and "confirm" not in p
    why = p["not_measured"]["area_well_depth"]
    assert "so the well is at least that deep, but its floor isn't drawn" in why and "(its area well marks)" in why


def test_a_stated_depth_wins_unless_it_is_less_than_the_least_depth():
    p = part(ground(80, {"depth": 70}))                     # 70 in stated, at least 60 shown: the statement
    assert p["measures"]["area_well_depth"] == 70.0 and "confirm" not in p
    p = part(ground(80, {"depth": 60 - 1 / 32}))            # within 1/16 in
    assert p["measures"]["area_well_depth"] == pytest.approx(60 - 1 / 32)
    p = part(ground(80, {"depth": 40}))
    assert "area_well_depth" not in p["measures"]
    why = p["not_measured"]["area_well_depth"]
    assert "states its area well's vertical depth as 40 in, yet the model shows the ground outside it 60 in above " \
           "its clear opening's bottom" in why and "Gordium's reading" in why


def test_the_least_depth_is_measured_only_below_grade():
    p = part(ground(10))                                    # above grade: no depth from the ground
    assert "area_well_depth" not in p["measures"]
    assert "doesn't state its area well's vertical depth, and the model doesn't give it" in \
        p["not_measured"]["area_well_depth"]


# ---- a door's clear bottom, between bounds (its threshold isn't drawn) ---------------------------------------------

def door(at, bounds, well=None):
    """base()'s opening with no clear opening known, its bottom only bounded (`clear_bottom_between`, a door's)."""
    return ground(at, well, frame=None, clear_bottom_between=bounds)


@pytest.mark.parametrize("at, bounds, below", [(10, [0, 2], True), (2 + 1 / 8, [0, 2], True), (-5, [0, 2], False),
                                               (-1 / 8, [0, 2], False)])
def test_a_doors_bounds_settle_below_grade_only_when_both_agree(at, bounds, below):
    p = part(door(at, bounds))
    assert p["measures"]["opening_below_grade"] is below


@pytest.mark.parametrize("at", [1, 0, 2, 2 + 1 / 32])
def test_a_ground_between_a_doors_bounds_settles_nothing(at):
    p = part(door(at, [0, 2]))
    assert "opening_below_grade" not in p["measures"]
    assert "lies between the lowest and the highest its clear opening's bottom could be (0 in to 2 in" in \
        p["not_measured"]["opening_below_grade"] or "within" in p["not_measured"]["opening_below_grade"]


def test_a_doors_least_depth_is_from_the_highest_its_bottom_could_be():
    p = part(door(60, [0, 2]))                              # at least 58 in deep: the highest bottom, never the lowest
    assert p["measures"]["area_well_depth"] == 58.0 and "area_well_depth" in p["confirm"]


def test_a_doors_mark_wins_unless_the_bounds_contradict_it():
    assert part(door(1, [0, 2], {"below_grade": False}))["measures"]["opening_below_grade"] is False   # between
    assert part(door(1, [0, 2], {"below_grade": True}))["measures"]["opening_below_grade"] is True
    p = part(door(10, [0, 2], {"below_grade": False}))
    assert "opening_below_grade" not in p["measures"]
    assert "is stated not to be below the adjacent grade" in p["not_measured"]["opening_below_grade"]
    p = part(door(-5, [0, 2], {"below_grade": True}))
    assert "5 in below its clear opening's bottom" in p["not_measured"]["opening_below_grade"]


@pytest.mark.parametrize("bounds", [[2, 0], [0], "0 to 2", [0, "high"]])
def test_bounds_that_cant_be_read_settle_nothing(bounds):
    p = part(door(10, bounds))
    assert "opening_below_grade" not in p["measures"] and "area_well_depth" not in p["measures"]
    assert "can't be read" in p["not_measured"]["opening_below_grade"]
    p = part(door(10, bounds, {"below_grade": False}))
    assert "opening_below_grade" not in p["measures"]


def test_bounds_never_stand_in_for_a_clear_bottom_that_is_known():
    # base()'s window: its clear bottom at 20 in; bounds beside it are not read
    p = part(ground(30, clear_bottom_between=[100, 200]))
    assert p["measures"]["opening_below_grade"] is True


# ---- through the Building Code's area well rules -------------------------------------------------------------------

WELL_RULES = ("general.bc_1031_5_area_well_required", "general.bc_1031_5_2_area_well_ladder_over_44")


@functools.cache
def _book():
    from rule_format.rulebook import Context, load
    ny = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
    return ({r["id"]: r for r in load(ny / "5_building_code_rules/drafted/general.yaml")["rules"]},
            Context.for_jurisdiction(ny).allowed())


def _rows(d):
    """Each area well rule's row for base()'s window, as test_interior_stated_well._outcomes sets the building, the
    part's `confirm` kept."""
    from rule_format import parts
    rules, allowed = _book()
    p = part(d)
    room = {"opening_room_fourth_or_higher": False, "opening_room_one_exit": True,
            "opening_room_door_to_outside": False, "opening_room_other_compliant": False}
    given = {"occupancy_group": "R-3", **{k: False for k in ("sprinklered_903_3_1_1", "sprinklered_903_3_1_2",
                                                             "sprinklered_903_3_1_3")}}
    one = {"id": "o", "within": "r", "measures": {**p["measures"], **room}, **({"confirm": p["confirm"]}
                                                                            if "confirm" in p else {})}
    return {rid: parts.rows(rules[rid], {"emergency_escape_opening": [one],
                                         "sleeping_room": [{"id": "r", "measures": {}}]}, given, allowed)[0]
            for rid in WELL_RULES}


def test_an_opening_the_ground_shows_below_grade_with_no_well_stated_never_passes():
    rows = _rows(ground(30))
    assert {r["outcome"] for r in rows.values()} <= {"needs_review", "fail"}


def test_a_deep_well_with_no_ladder_fails_and_with_one_complies_only_once_the_reading_is_confirmed():
    rows = _rows(ground(80, {"ladder": "none"}))
    ladder = rows["general.bc_1031_5_2_area_well_ladder_over_44"]
    assert ladder["outcome"] == "fail" and ladder.get("confirm")
    # a ladder stated: 1031.5.2 complies whatever the well's depth, so its pass doesn't stand on the depth reading
    # (GOD-215: rule_format.parts.rows says a pass that holds whatever a reading's measure is as a plain pass)
    rows = _rows(ground(80, {"ladder": "ladder", "full_height": True}))
    ladder = rows["general.bc_1031_5_2_area_well_ladder_over_44"]
    assert (ladder["outcome"], ladder["reason"]) == ("pass", None) and not ladder.get("confirm")


def test_an_opening_the_ground_shows_above_grade_needs_no_well():
    rows = _rows(ground(0))
    assert {r["outcome"] for r in rows.values()} <= {"pass", "not_applicable"}


def test_every_rule_reads_the_depth_only_past_44_in():
    """The least depth settles a rule only where the rule asks whether the well is more than 44 in deep: a rule
    reading the depth any other way (another figure, at least, less than) would need the well's true depth, which the
    ground alone doesn't give. Every rule of every book is read here, so such a rule fails this test first."""
    def expressions(node):
        """Every condition in a rule (its check, applies_when and each review_when's when), at any depth."""
        if isinstance(node, dict):
            for k, v in node.items():
                if k in ("check", "applies_when", "when") and isinstance(v, str):
                    yield v
                else:
                    yield from expressions(v)
        elif isinstance(node, list):
            for v in node:
                yield from expressions(v)

    seen = 0
    for path in REPO.glob("regulations/**/5_*rules/**/*.yaml"):
        if "as_drafted" in path.parts:
            continue                                     # the AI's drafts as made: never checked against
        text = path.read_text(encoding="utf-8")
        if "area_well_depth" not in text:
            continue                                     # a book that never reads it
        book = yaml.load(text, Loader=getattr(yaml, "CSafeLoader", yaml.SafeLoader))
        for rule in book.get("rules") or [] if isinstance(book, dict) else []:
            for text in expressions(rule):
                for hit in re.finditer(r"area_well_depth\b(.{0,6})", text, re.S):
                    seen += 1
                    assert re.match(r"\s+>\s+44(?![\d.])", hit.group(1)), (path.name, rule.get("id"), text)
    assert seen > 20


# ---- no clear bottom known: the room's floor (GOD-215) -------------------------------------------------------------

def _no_bottom(at, floor=0, **kw):
    d = ground(at, frame=None, **kw)
    d["rooms"][0]["floor_elevation"] = floor
    return d


@pytest.mark.parametrize("at, floor", [(-6, 0), (-0.1, 0), (100, 120), ([-30, -1], 0)])
def test_with_no_clear_bottom_a_floor_above_every_ground_reads_not_below_grade_to_confirm(at, floor):
    # the twelve-unit's casements: no maker's clear opening confirmed, the floor 6 in above the finished ground
    p = part(_no_bottom(at, floor))
    assert p["measures"]["opening_below_grade"] is False
    assert p["confirm"]["opening_below_grade"].startswith("Gordium's reading: this opening isn't below grade (BCNYS 1031.5")
    # the card names what settles it: the opening's own below-grade mark (GOD-215 review)
    assert "set its below-grade mark (in Revit, Gordium: Below grade)" in p["confirm"]["opening_below_grade"]
    assert "opening_below_grade" not in p["not_measured"]


@pytest.mark.parametrize("at, floor", [(0, 0), (1 / 32, 0), (-1 / 32, 0), (30, 0), ([-6, 1], 0), (119, 118)])
def test_with_no_clear_bottom_a_ground_at_or_over_the_floor_settles_nothing(at, floor):
    # within 1/16 in, or over the floor anywhere along the opening: the bottom may be under the ground
    p = part(_no_bottom(at, floor))
    assert "opening_below_grade" not in p["measures"] and "confirm" not in p
    assert "clear opening's bottom isn't known" in p["not_measured"]["opening_below_grade"]


@pytest.mark.parametrize("room", [None, "nowhere", 5])
def test_with_no_clear_bottom_and_no_room_floor_known_nothing_is_read(room):
    d = _no_bottom(-6)
    d["openings"][0]["room"] = room
    p = measure(d)["parts"]["emergency_escape_opening"]
    for q in p:
        assert "opening_below_grade" not in q.get("measures", {}), q
        assert "opening_below_grade" not in (q.get("confirm") or {}), q


def test_with_no_clear_bottom_two_rooms_of_one_id_read_no_floor():
    d = _no_bottom(-6)
    d["rooms"].append(dict(d["rooms"][0], floor_elevation=-50))
    p = part(d)
    assert "opening_below_grade" not in p["measures"] and "opening_below_grade" not in (p.get("confirm") or {})


def test_with_no_clear_bottom_the_architects_statement_wins_over_the_floor_reading():
    p = part(_no_bottom(-6, well={"below_grade": True}))
    assert p["measures"]["opening_below_grade"] is True and "opening_below_grade" not in (p.get("confirm") or {})
    p = part(_no_bottom(-6, well={"below_grade": False}))
    assert p["measures"]["opening_below_grade"] is False and "opening_below_grade" not in (p.get("confirm") or {})
    # stated not below where the ground stands over the floor: the model may show it below, so no value (as before)
    p = part(_no_bottom(30, well={"below_grade": False}))
    assert "opening_below_grade" not in p["measures"]


def test_a_clear_bottom_known_is_compared_never_the_floor():
    # the floor reading is only for an opening whose bottom isn't known: a known bottom under the ground stays below
    d = ground(21)
    p = part(d)
    assert p["measures"]["opening_below_grade"] is True and "opening_below_grade" not in (p.get("confirm") or {})


def test_with_no_clear_bottom_the_floor_reading_holds_every_well_rule_in_review_never_a_pass():
    # BCNYS 1031.5's rules comply when the opening isn't below grade: on the floor reading, each needs review naming it
    from rule_format.parts import ON_A_READING
    from model_measurement.interior.openings import FLOOR_READING
    rows = _rows(_no_bottom(-6))
    assert {r["outcome"] for r in rows.values()} == {"needs_review"}
    lead = ON_A_READING + FLOOR_READING.split("{")[0]
    assert all(r["reason"].startswith(lead) for r in rows.values()), rows


def test_with_no_clear_bottom_the_floor_reading_sets_the_house_well_rules_aside_only_if_confirmed():
    # RCNYS R319.4's rules apply only below grade: on the floor reading, needs review "not applicable if confirmed"
    from rule_format import parts
    from rule_format.rulebook import Context, load
    ny = REPO / "regulations/jurisdictions/new_york/new_york_state"
    rules = {r["id"]: r for r in load(ny / "5_building_code_rules/drafted/general.yaml")["rules"]}
    allowed = Context.for_jurisdiction(ny).allowed()
    p = part(_no_bottom(-6))
    one = {"id": "o", "within": "r", "measures": p["measures"], "confirm": p["confirm"]}
    for rid in ("general.r319_4_area_well_required", "general.r319_4_2_area_well_ladder_over_44"):
        [row] = parts.rows(rules[rid], {"emergency_escape_opening": [one], "sleeping_room": [{"id": "r"}]}, {}, allowed)
        assert row["outcome"] == "needs_review", (rid, row)
        assert row["reason"].startswith(parts.NA_ON_A_READING + "Gordium's reading: this opening isn't below grade (BCNYS 1031.5"), (rid, row)
        assert parts.rule_result([row]) == "needs_review"
    # stated not below grade by the architect: set aside, plainly
    p = part(_no_bottom(-6, well={"below_grade": False}))
    one = {"id": "o", "within": "r", "measures": p["measures"]}
    [row] = parts.rows(rules["general.r319_4_area_well_required"],
                       {"emergency_escape_opening": [one], "sleeping_room": [{"id": "r"}]}, {}, allowed)
    assert row["outcome"] == "not_applicable"


@pytest.mark.parametrize("given", [{"frame": {"left": 0, "right": 30, "bottom": -12, "top": 30}},
                                   {"stated_clear": {"width": 20, "height": 30, "offset": 2, "source": "A"}},
                                   {"operation": "double_hung", "sashes": [{"left": 0, "right": 30, "bottom": -12,
                                                                            "top": 10}]},
                                   {"some_later_key": {"bottom": -12}}])
def test_a_frame_sashes_or_clear_opening_given_but_not_worked_out_is_never_bounded_by_the_floor(given):
    # GOD-215 review: an awning (no maker's clear opening, so no clear bottom) whose frame is drawn 6 in under the
    # ground: the floor over the ground says nothing of it, and the architect's "not below grade" stays contradicted
    for well in ({}, {"below_grade": False}):
        d = ground(-6, well, operation="awning", frame=None)
        d["openings"][0].update(given)
        p = part(d)
        assert "opening_below_grade" not in p["measures"], (given, well, p)
        assert "opening_below_grade" not in (p.get("confirm") or {})


# ---- the ground finished only by the model's phases (GOD-224) -------------------------------------------------------

def _phases(d):
    d["ground_finished_by"] = "phases"
    return d


@pytest.mark.parametrize("at, measures", [(19, {"opening_below_grade", "opening_at_grade"}),
                                          (80, {"opening_below_grade", "area_well_depth"})])
def test_every_measure_resting_on_a_ground_only_the_phases_call_finished_carries_the_reading(at, measures):
    from model_measurement.interior.openings import GROUND_PHASES_READING
    p = part(_phases(ground(at)))
    assert measures <= set(p["measures"]), p
    for m in measures:
        assert GROUND_PHASES_READING in p["confirm"][m], (m, p["confirm"])
    # the clear opening's own sizes don't stand on the ground
    assert not {"opening_net_clear_width", "opening_net_clear_height", "opening_sill_height"} & set(p["confirm"])
    # the well's least depth keeps its own reading beside it
    if "area_well_depth" in measures:
        assert p["confirm"]["area_well_depth"].startswith(DEPTH_READING.split("{")[0])


def test_on_a_ground_only_the_phases_call_finished_no_well_rule_passes_or_drops_out_unsaid():
    for at in (0, 19, 80):
        for row in _rows(_phases(ground(at))).values():
            assert row["outcome"] in ("needs_review", "fail"), (at, row)


def test_an_architects_below_grade_statement_doesnt_rest_on_the_ground():
    p = part(_phases(ground(10, {"below_grade": False})))
    assert p["measures"]["opening_below_grade"] is False
    assert "opening_below_grade" not in (p.get("confirm") or {})


@pytest.mark.parametrize("make", [lambda: ground(19), lambda: _no_bottom(-6)])
def test_a_phases_only_ground_above_the_bottom_never_sets_the_well_rules_aside_or_passes_them_unsaid(make):
    """On main a ground the phases alone call finished, under the opening's bottom (or a floor over it), read below grade
    as no with nothing said: RCNYS R319.4 (applies only below grade) silently not applicable, BCNYS 1031.5 a pass. With
    #694 (a not-applicable row on a reading needs review) and this PR (the reading said), both need review, naming it.
    Reverting either part fails this."""
    from rule_format import parts
    from rule_format.rulebook import Context, load
    from model_measurement.interior.openings import GROUND_PHASES_READING
    p = part(_phases(make()))
    assert p["measures"]["opening_below_grade"] is False
    assert GROUND_PHASES_READING in p["confirm"]["opening_below_grade"]
    one = {"id": "o", "within": "r", "measures": p["measures"], "confirm": p["confirm"]}
    house = REPO / "regulations/jurisdictions/new_york/new_york_state"
    rules = {r["id"]: r for r in load(house / "5_building_code_rules/drafted/general.yaml")["rules"]}
    [row] = parts.rows(rules["general.r319_4_area_well_required"],
                       {"emergency_escape_opening": [one], "sleeping_room": [{"id": "r"}]}, {},
                       Context.for_jurisdiction(house).allowed())
    assert row["outcome"] == "needs_review" and GROUND_PHASES_READING in row["reason"], row
    rows = _rows(_phases(make()))
    assert {r["outcome"] for r in rows.values()} == {"needs_review"}
    assert all(GROUND_PHASES_READING in r["reason"] for r in rows.values()), rows

