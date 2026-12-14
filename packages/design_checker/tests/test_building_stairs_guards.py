"""The Building Code's stairs and guards (section group 7 of docs/decisions/2026-11-23_ny_building_egress_all_occupancies.md:
1011 stairs, 1014 handrails, 1015 guards, for every occupancy): measured as the house code's are, from the interior
description's own `stairs` and `guards` (design_checker.egress._stairs_and_guards), never its rooms, openings or exit
door, and only for a Building Code law with a rule over them, so a check whose rules read none says nothing about
stairs it doesn't check. A house description with a stair stands in for a non-house building's: the measuring reads
only the stairs and guards, whatever the rooms are."""

import copy
from pathlib import Path

import pytest
import yaml

from design_checker import code_scope, egress

REPO = Path(__file__).resolve().parents[3]
HOUSE = REPO / "test_data/interior_houses/3_tall_riser/house.yaml"


def _description():
    d = yaml.safe_load(HOUSE.read_text(encoding="utf-8"))
    assert d["stairs"] and d["guards"]
    return d


def _law(*rules):
    return {"scope": code_scope.BUILDING, "folder": str(REPO / "no_such_folder"), "rules": list(rules)}


STAIR_RULE = {"id": "t.stair", "for_each": "stair"}
GUARD_RULE = {"id": "t.guard", "for_each": "open_side"}
STORY_RULE = {"id": "t.story", "for_each": "story"}
BUILDING_OWN = ("stair_in_exit_enclosure", "stair_riser_count", "stair_headroom_past_bottom", "stair_handrail_each_side")


def _without_own(stairs):
    return [{**p, "measures": {k: v for k, v in p["measures"].items() if k not in BUILDING_OWN},
             "not_measured": {k: v for k, v in p["not_measured"].items() if k not in BUILDING_OWN}} for p in stairs]


def test_a_building_code_law_reading_stairs_gets_the_stairs_and_guards_measured_as_the_house_code_does():
    d = _description()
    house = egress.measure_interior(d)
    for rule in (STAIR_RULE, GUARD_RULE):
        got = egress._measured(_law(STORY_RULE, rule), d, {})
        # but for the Building Code's own values of each flight (section group 7c: model_measurement/routes/
        # stair_rooms.py), each one either worked out or given its reason, and every other value as the house's
        assert _without_own(got["parts"]["stair"]) == _without_own(house["parts"]["stair"])
        for p in got["parts"]["stair"]:
            assert all((k in p["measures"]) != (k in p["not_measured"]) for k in BUILDING_OWN), p["id"]
        assert got["parts"]["stair"][0]["measures"]["stair_riser_count"] == \
            house["parts"]["stair"][0]["more"]["stair_risers"]
        assert got["parts"]["guard"] == house["parts"]["guard"]
        assert "story" in got["parts"]                      # the routes' parts are still there


def test_its_rooms_openings_and_doors_are_never_read_as_a_houses():
    # a commercial story's rooms say nothing of sleeping, and it has no escape openings or exit door marked: none of
    # that is a problem of the stairs' and guards' reading
    d = _description()
    d["rooms"] = [{"id": "office", "name": "Office"}]
    d["openings"] = [{"id": "w1", "name": "Window"}]
    d["doors"] = [{"id": "d1", "name": "Door"}]
    d["has_none"] = [{"kind": "sleeping_loft", "source": "the house's own claim"}]
    assert egress.measure_interior(d)["parts"]["stair"][0]["measures"]["stair_serves_sleeping_loft"] is False
    got = egress._stairs_and_guards(d)
    assert set(got["parts"]) == {"stair", "guard"}
    assert got["parts"]["stair"] and got["parts"]["guard"] is not None
    assert got["problems"] == [], got["problems"]
    # a house's claims are never read (review round 1): "no sleeping lofts" sets nothing on a building's stair
    assert all("stair_serves_sleeping_loft" not in s["measures"] for s in got["parts"]["stair"])


def test_stairs_not_given_are_not_read_never_none():
    d = _description()
    del d["stairs"], d["guards"]
    got = egress._measured(_law(STAIR_RULE), d, {})
    assert got["parts"]["stair"] is None and got["parts"]["guard"] is None
    assert any("stairs" in p for p in got["problems"]) and any("guards" in p for p in got["problems"])


def test_a_law_with_no_rule_over_them_measures_none_and_says_nothing_of_them():
    d = _description()
    del d["stairs"], d["guards"]
    got = egress._measured(_law(STORY_RULE), d, {})
    assert "stair" not in got["parts"] and "guard" not in got["parts"]
    assert not any("stairs" in p or "guards" in p for p in got["problems"]), got["problems"]


def test_the_two_readings_are_kept_apart():
    # one check may run a law that reads stairs and one that doesn't: each is measured once, as it asks
    d = _description()
    readings = {}
    with_stairs = egress._measured(_law(STAIR_RULE), copy.deepcopy(d), readings)
    without = egress._measured(_law(STORY_RULE), copy.deepcopy(d), readings)
    assert "stair" in with_stairs["parts"] and "stair" not in without["parts"]
    assert len(readings) == 2


def test_stairs_found_are_measured_flight_by_flight_and_never_settle_the_buildings_stairs():
    """The stairs found (`stairs_found`: the Revit reader's flights without the tick "these are all the stairs") reach the
    Building Code's stair rules flight by flight, each with the Building Code's own values worked out as for `stairs`
    (stair_rooms.apply reads them), and one more part for the stairs the model may leave out, nothing measured: no
    stair rule passes the building on them (review: a false pass). The routes never read them as the building's."""
    d = _description()
    whole = egress._measured(_law(STAIR_RULE), copy.deepcopy(d), {})["parts"]["stair"]
    found = copy.deepcopy(d)
    found["stairs_found"] = found.pop("stairs")
    found["stairs_not_complete"] = ["Gordium: These are all the stairs is not set on Project Information"]
    del found["guards"]
    got = egress._measured(_law(STAIR_RULE), found, {})
    parts = got["parts"]["stair"]
    assert [p["id"] for p in parts] == [p["id"] for p in whole] + ["stairs the model may leave out"]
    for p, w in zip(parts, whole):
        assert p["measures"] == w["measures"], p["id"]       # the Building Code's own values too, as for `stairs`
    left = parts[-1]
    assert left["measures"] == {}
    assert all(k in left["not_measured"] for k in BUILDING_OWN)
    assert all(v.startswith("the model may leave out stairs") for v in left["not_measured"].values())
    assert not any("stairs weren't read" in p for p in got["problems"])



TICK_NOT_SET = ("Gordium: These are all the stairs is not set on Project Information: until it says Yes, a stair not "
                "drawn as one would go unchecked")
TICK_NO = TICK_NOT_SET.replace("is not set", "is No")
BLOCKER = 'GenericModel "36" x 84"" is a loadable family: a stair or its railing drawn this way is not read'


@pytest.mark.parametrize("reasons, tick", [
    (None, True),                       # no reason given: the tick is asked
    ([TICK_NOT_SET], True),
    ([TICK_NO, BLOCKER], True),
    ([BLOCKER], False),                 # the tick set, a blocker left: the model's fix, never the tick (review round 3)
])
def test_stairs_found_make_one_card_the_tick_where_it_is_a_reason(reasons, tick):
    """The stairs the model may leave out make one card, naming no element, never one "fix the model" card per stair
    measure naming a part that is no element (review round 2), on every stair rule of the Building Code's chapter 10:
    the tick "These are all the stairs" (field `stairs`) where it is among the reasons, else the model's own fix."""
    from design_checker import panel_data
    from design_checker.each_part import GORDIUM_GAPS
    from model_measurement.interior import STAIRS_LEFT_OUT
    from rule_format.rulebook import Context, load
    ny = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
    rules = [r for r in load(ny / "5_building_code_rules/drafted/general/chapter_10.yaml")["rules"]
             if r.get("for_each") == "stair"]
    allowed = Context.for_jurisdiction(ny).allowed()
    d = _description()
    d["stairs_found"] = d.pop("stairs")
    if reasons is not None:
        d["stairs_not_complete"] = reasons
    del d["guards"]
    left = egress._measured(_law(STAIR_RULE), d, {})["parts"]["stair"][-1]
    assert left["id"] == STAIRS_LEFT_OUT and rules
    cards = []
    for rule in rules:
        row = {"outcome": "needs_review", "id": left["id"], "values": dict(left["measures"])}
        cards += panel_data.causes(rule, row, None, left, left["more"], left["not_measured"], {}, allowed,
                                   GORDIUM_GAPS)
    asks = [c for c in cards if c["key"].startswith(("drawing:", "model:"))]
    assert asks and {c["key"] for c in asks} == {"drawing:stairs_found"}
    assert all(c["elements"] == [] for c in asks)
    if tick:
        assert all(c["kind"] == panel_data.MARK and c["field"] == "stairs" for c in asks)
    else:
        assert all(c["kind"] == panel_data.FIX_MODEL and "field" not in c and BLOCKER[:20] in c["words"] for c in asks)


def test_guards_found_reach_the_building_codes_guard_rules_with_the_guards_left_out():
    """The guards found (`guards_found`: the Revit reader's railings off any stair without the tick "these are all the
    guards") reach the Building Code's guard rules (1015, over open sides) as the guards do, measured the same, and one
    more part for the guards the model may leave out, nothing measured (the guards found, 2026-12-14)."""
    d = _description()
    whole = egress._measured(_law(GUARD_RULE), copy.deepcopy(d), {})["parts"]["guard"]
    found = copy.deepcopy(d)
    found["guards_found"] = found.pop("guards")
    found["guards_not_complete"] = ["Gordium: These are all the guards and handrails is not set on Project Information"]
    got = egress._measured(_law(GUARD_RULE), found, {})
    parts = got["parts"]["guard"]
    assert parts[:-1] == whole
    assert parts[-1]["id"] == "guards the model may leave out" and parts[-1]["measures"] == {}
    assert not any("guards weren't read" in p for p in got["problems"])
