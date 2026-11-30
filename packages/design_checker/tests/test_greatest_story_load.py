"""The most occupants any story can hold (design_checker/occupant_load.py greatest_story_load), the building measure
1007.1.2's flag reads (three or more exits are required only from a story or occupiable roof of more than 500,
Table 1006.3.3, or a space of 501 or more, 1006.2.1.1, whose load is part of its story's, 1004.2.1).

Never less than any story can hold: each story's load, its larger reading, or its proven floor-area ceiling, rounded
up; and nothing where a story's occupants may be missed (a level drawn with no rooms, every level not listed, an
occupied outdoor area, a mezzanine, an area counted by seats, lanes or actual load or a special egress space not
stated no; fixed seating stated; a stated high-rise or underground building; two levels that may be one story). The flag it feeds, walked over every value, is set aside only
at 500 or fewer, never failed; and the four-unit apartment's flag is set aside on its 1,800 sq ft stories' ceiling."""

import sys

import pytest

from design_checker import egress, occupant_load
from design_checker.occupant_load import GREATEST, greatest_story_load
from rule_format.rulebook import REPO, Context, load, outcome

sys.path.insert(0, str(REPO / "apps/revit_addin/tools/evals"))
import make_ny_build_data as build  # noqa: E402

NY = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
FLAG = "general.bc_1007_1_2_three_or_more_exits"
STATED = {"occupied_outdoor_areas": False, "mezzanines": False, "loads_not_by_area": False,
          "special_egress_spaces": False}
LEVELS = {"measures": {"stories_above_lowest_at_most": 1}, "not_measured": {},
          "more": {"levels": ["Level 1", "Level 2"], "level_ids": ["L1", "L2"], "level_elevations_ft": [0, 10],
                   "level_floors_ft": [[0, 0], [10, 10]]}}


def story(sid, load=None, readings=None, bound=None, if_stated=None):
    part = {"id": sid, "name": f"Level {sid[1:]}", "measures": {}, "not_measured": {}, "more": {}}
    if load is not None:
        part["measures"]["story_occupant_load"] = load
    else:
        part["not_measured"]["story_occupant_load"] = "a room's function isn't stated"
    if readings is not None:
        part["readings"] = {"story_occupant_load": [{"value": v, "named": {"q": str(i)}} for i, v in enumerate(readings)]}
    if bound is not None:
        part["bounds"] = {"story_occupant_load": {occupant_load.BOUND: bound, "why": "area / 5"}}
    if if_stated is not None:
        part["bounds"] = {"story_occupant_load": {occupant_load.IF_STATED: {occupant_load.BOUND: if_stated,
                                                                             "why": "area / 5", "facts": ["mezzanines"]}}}
    return part


def test_the_greatest_of_every_storys_load_reading_and_ceiling_rounded_up():
    got = greatest_story_load({"story": [story("L1", load=120.2), story("L2", readings=[90, 140.3])]}, LEVELS, STATED)
    assert got["measures"] == {GREATEST: 141}                       # 140.3 people is 141
    got = greatest_story_load({"story": [story("L1", load=500.4), story("L2", bound=360)]}, LEVELS, STATED)
    assert got["measures"] == {GREATEST: 501}                       # 500.4 is 501: three exits, never two
    assert "Level 1: 500.4 from its rooms' functions" in got["more"]["greatest_words"]
    assert "Level 2: at most 360 by its floor area" in got["more"]["greatest_words"]


@pytest.mark.parametrize("why, parts, levels, stated", [
    ("a ceiling only stating facts would prove", [story("L1", load=10), story("L2", if_stated=360)], LEVELS, STATED),
    ("a story with neither", [story("L1", load=10), story("L2")], LEVELS, STATED),
    ("a level with no rooms drawn", [story("L1", load=10)], LEVELS, STATED),
    ("every level not listed", [story("L1", load=10), story("L2", load=10)],
     {"measures": {}, "not_measured": {"stories_above_lowest_at_most": "the model doesn't list every level"},
      "more": {}}, STATED),
    ("the levels not read at all", [story("L1", load=10), story("L2", load=10)], None, STATED),
    ("outdoor areas not stated", [story("L1", load=10), story("L2", load=10)], LEVELS, {"mezzanines": False}),
    ("an occupiable roof stated", [story("L1", load=10), story("L2", load=10)], LEVELS,
     {**STATED, "occupied_outdoor_areas": True}),
    ("a mezzanine not ruled out", [story("L1", load=10), story("L2", load=10)], LEVELS,
     {**STATED, "mezzanines": None}),
    # review round 1: a mall's or fixed seats' load is never its rooms' (402.8.2.1, 1004.6), whatever the path
    ("loads not by area stated", [story("L1", load=10), story("L2", load=10)], LEVELS,
     {**STATED, "loads_not_by_area": True}),
    ("loads not by area blank", [story("L1", load=10), story("L2", load=10)], LEVELS,
     {**STATED, "loads_not_by_area": None}),
    ("a mall may be in it", [story("L1", load=10), story("L2", load=10)], LEVELS,
     {**STATED, "special_egress_spaces": None}),
    # review round 2: fixed seats stated count by the seat (1004.6), whatever loads not by area says
    ("fixed seating stated", [story("L1", load=10), story("L2", load=10)], LEVELS,
     {**STATED, "assembly_fixed_seating": True}),
    # review round 3: two levels 3 ft apart may be one story (a split level), its load both levels' together
    ("two levels that may be one story", [story("L1", load=300), story("L2", load=300)],
     {**LEVELS, "more": {**LEVELS["more"], "level_floors_ft": [[0, 0], [3, 3]]}}, STATED),
    # review round 4: the levels 10 ft apart, but the upper rooms' floors sunk to 6.5 ft: the floors are what count
    ("floors closer than the levels", [story("L1", load=300), story("L2", load=300)],
     {**LEVELS, "more": {**LEVELS["more"], "level_floors_ft": [[0, 0], [6.5, 10]]}}, STATED),
    ("the levels' heights not given", [story("L1", load=10), story("L2", load=10)],
     {**LEVELS, "more": {"levels": ["Level 1", "Level 2"], "level_ids": ["L1", "L2"]}}, STATED),
    ("a reading not a number", [story("L1", load=10), story("L2", readings=[10, "many"])], LEVELS, STATED),
    ("a load not a number", [story("L1", load=True), story("L2", load=10)], LEVELS, STATED),
])
def test_nothing_where_a_storys_occupants_may_be_missed(why, parts, levels, stated):
    got = greatest_story_load({"story": parts}, levels, stated)
    assert got["measures"] == {} and GREATEST in got["not_measured"], why


def test_the_value_is_never_under_what_any_story_can_hold():
    """The property, over many buildings: the value is at least each story's load, each reading and each proven
    ceiling, so the flag set aside at 500 or fewer is set aside only where no story can hold 501."""
    import random
    rng = random.Random(7)
    for _ in range(2000):
        n = rng.randint(1, 4)
        ids = [f"L{i + 1}" for i in range(n)]
        parts, top = [], 0.0
        for sid in ids:
            kind = rng.choice(["load", "readings", "bound"])
            if kind == "load":
                v = rng.uniform(0, 1200)
                parts.append(story(sid, load=v))
                top = max(top, v)
            elif kind == "readings":
                vs = [rng.uniform(0, 1200) for _ in range(2)]
                parts.append(story(sid, readings=vs))
                top = max(top, *vs)
            else:
                v = rng.randint(0, 1200)
                parts.append(story(sid, bound=v))
                top = max(top, v)
        levels = {"measures": {"stories_above_lowest_at_most": n - 1},
                  "more": {"levels": ids, "level_ids": ids, "level_elevations_ft": [10 * i for i in range(n)],
                           "level_floors_ft": [[10 * i, 10 * i] for i in range(n)]}}
        got = greatest_story_load({"story": parts}, levels, STATED)["measures"][GREATEST]
        assert got >= top and got - top < 1


def test_the_flag_is_set_aside_only_at_500_or_fewer():
    ctx = Context.for_jurisdiction(NY)
    rule = {r["id"]: r for r in load(NY / "5_building_code_rules/drafted/general.yaml")["rules"]}[FLAG]
    assert rule["kind"] == "flag" and "check" not in rule           # never a pass, never a fail
    for n, want in ((None, "needs_review"), (0, "not_applicable"), (360, "not_applicable"), (500, "not_applicable"),
                    (501, "needs_review"), (1001, "needs_review")):
        values = {"occupancy_group": "R-2"} if n is None else {GREATEST: n, "occupancy_group": "R-2"}
        assert outcome(rule, values, ctx.allowed()) == want, n
    # 403.5.2 (review round 1): a building other than Group R-2 more than 420 ft high takes one more interior exit
    # stairway than 1006.3 asks, so where it may be one (a high-rise of another group), 360 is no reason to set aside
    for group, high, want in (("B", True, "needs_review"), ("B", None, "needs_review"), ("B", False, "not_applicable"),
                              ("R-2", True, "not_applicable"), ("mixed", True, "needs_review")):
        values = {GREATEST: 360, "occupancy_group": group, **({} if high is None else {"high_rise_building": high})}
        assert outcome(rule, values, ctx.allowed()) == want, (group, high)
    assert outcome(rule, {GREATEST: 360}, ctx.allowed()) == "needs_review"      # the group not stated


def test_the_apartments_flag_is_set_aside_on_its_stories_ceiling():
    """The four-unit apartment as the Revit reader reads it, its rooms' functions left out (the 2026-11-23 recording
    has none) and the ceiling's facts stated no, its stairs drawn and its ground stated flat (what every level of the
    model needs to be known drawn): each 1,800 sq ft story holds at most 360, so 1007.1.2 doesn't apply, saying so. With the mezzanine fact blank, or every level not listed, it is a person's check again."""
    laws = egress.laws("regulations/jurisdictions/new_york/ithaca_city")
    allowed = Context.for_jurisdiction(REPO / "regulations/jurisdictions/new_york/ithaca_city").allowed()
    values = {"use": "multiple_family", "dwelling_units": 4}

    def run(**change):
        desc = build.interior_of()
        for r in desc["rooms"]:
            r.pop("function", None)
        desc["building"] = {**desc["building"], "loads_not_by_area": False, **STATED, **change.get("building", {})}
        # its two stairs drawn (one flight each, Level 1 to Level 2) and its ramps, devices and ladders said none:
        # what the building's level facts need, the eval building drawing no stairs (the audit's class 6)
        desc["stairs"] = [{"bottom_elevation": 0, "nosings": [[[x, 13, 0.6], [x + 3, 13, 0.6]],
                                                              [[x, 17, 10], [x + 3, 17, 10]]]} for x in (1, 52)]
        desc.update(ramps=[], alternating_tread_devices=[], ships_ladders=[])
        if change.get("unlisted"):
            del desc["all_levels"]
        return egress.check(laws, desc, values, allowed, ground={"flat": 0.0})

    got = run()
    assert got["results"][FLAG] == "not_applicable"
    item = next(i for i in got["items"] if i.get("rule") == FLAG)
    assert "no story holds more than 360 occupants" in item["reason"], item["reason"]
    assert run(building={"mezzanines": None})["results"][FLAG] == "needs_review"
    # review round 2: a stated high-rise or underground building has stories the model doesn't hold
    assert run(building={"high_rise_building": True})["results"][FLAG] == "needs_review"
    assert run(building={"underground_building": True})["results"][FLAG] == "needs_review"
    assert run(unlisted=True)["results"][FLAG] == "needs_review"
