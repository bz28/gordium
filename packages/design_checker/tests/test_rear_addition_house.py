"""The rear addition, end to end (docs/decisions/2026-12-01_rear_addition.md): an existing two-story house with a new
two-story rear addition, its three rooms marked in the addition (test_data/interior_houses/8_existing_rear_addition),
checked through egress.check as every host calls it, in three variants: as drawn (everything measurable passes, the
new stair's passes kept), the addition bedroom's ceiling at 6 ft 10 in (fails: an addition is new construction, held
to R313.1's 7 ft, not Appendix BO's 6 ft 8 in for created space), and its project work not stated (the guard holds).
Then the addition lift pinned on the cases that must keep the guard: a room of the new stair not marked, or marked
existing; and the escape-opening lift, which never reaches a sleeping room of the addition."""

import copy
import sys
from pathlib import Path

import pytest
import yaml

sys.path.insert(0, str(Path(__file__).parent))
import egress_house  # noqa: E402

from design_checker import egress, existing_work, present  # noqa: E402
from model_measurement.interior import work_area  # noqa: E402
from rule_format.rulebook import REPO  # noqa: E402

HOUSE = REPO / "test_data/interior_houses/8_existing_rear_addition/house.yaml"
CEILING = "general.bo106_1_addition_room_ceiling_height"
WORK_CEILING = "general.r313_1_2_work_area_room_ceiling_height"
ESCAPE = "general.r319_1_sleeping_room_escape_opening_operable"
SILL = "general.r319_2_3_escape_opening_max_sill_height"
# the stair rules the walk turns only through BO105.10.2 to BO105.10.4 that this house's flights measure
STAIR_RULES = {"general.r318_7_2_stair_headroom", "general.r318_7_5_1_stair_riser_height_max",
               "general.r318_7_5_1_stair_riser_variation_max", "general.r318_7_5_2_stair_tread_depth_min"}
FOUND = egress.laws(REPO / "regulations/jurisdictions/new_york/ithaca_city")


def _house(**changes):
    house = yaml.safe_load(HOUSE.read_text(encoding="utf-8"))
    for rid, room in changes.items():
        r = next(r for r in house["rooms"] if r["id"] == rid)
        r.update({k: v for k, v in room.items() if v is not None})
        for k in [k for k, v in room.items() if v is None]:
            r.pop(k, None)
    return house


def _check(house, existing=True):
    values = {k: v for k, v in egress_house.HOUSE.items() if k != "existing_building_work"}
    values.update(stories_above_grade_plane=2, dwelling_units=1)
    house = copy.deepcopy(house)
    if existing is None:
        house.pop("building", None)
    elif existing is False:
        house["building"] = {"existing_building_work": False}
    return egress.check(copy.deepcopy(FOUND), house, values, egress_house.ALLOWED)


def _rows(got, rule, part_id=None):
    return [r for r in got["rows"] if r.get("rule") == rule and (part_id is None or r.get("id") == part_id)]


def test_the_rooms_in_the_addition_and_its_stair_are_read_as_worked_by_hand():
    """The family room, the addition hall and the addition bedroom: each ceiling 96 in, flat; only the bedroom a
    sleeping room. No room is in the work area (the addition's rooms leave that mark out, which is no gap: an addition
    is no alteration work). The new stair's rooms are all in the addition; the main stair's all out of the work area."""
    house = _house()
    parts = work_area.addition_rooms(house)
    assert [(p["id"], p["measures"]) for p in parts] == [
        ("fam (addition)", {"addition_room_sleeping": False, "addition_room_ceiling_height": 96.0,
                            "addition_room_ceiling_flat": True}),
        ("ahall (addition)", {"addition_room_sleeping": False, "addition_room_ceiling_height": 96.0,
                              "addition_room_ceiling_flat": True}),
        ("abed (addition)", {"addition_room_sleeping": True, "addition_room_ceiling_height": 96.0,
                             "addition_room_ceiling_flat": True})]
    assert work_area.work_area_rooms(house) == []
    assert work_area.stairs_in_addition(house) == {"as": True}
    assert work_area.stairs_out_of_work_area(house) == {"ms": True}


def test_as_drawn_everything_measurable_passes_and_the_new_stair_keeps_its_passes():
    """Variant 1: each room of the addition passes R313.1's 7 ft; nothing fails. The new stair's passes of the stair
    rules Appendix BO can make stricter stand, each saying it rests on the addition marks; the existing main stair's
    need review (its rooms are existing, and the stair lift of the work area is off). The house's line names what an
    addition asks that Gordium doesn't measure."""
    got = _check(_house())
    rows = _rows(got, CEILING)
    assert {r["id"]: r["outcome"] for r in rows} == {"fam (addition)": "pass", "ahall (addition)": "pass",
                                                      "abed (addition)": "pass"}
    assert got["results"][CEILING] == "pass"
    assert not [r for r in got["rows"] if r["outcome"] == "fail"], [r["rule"] for r in got["rows"]
                                                                   if r["outcome"] == "fail"]
    for rule in STAIR_RULES:
        new, = _rows(got, rule, "as")
        old, = _rows(got, rule, "ms")
        assert new["outcome"] == "pass" and existing_work.ADDITION_KEPT in new["line"], rule
        assert old["outcome"] == "needs_review" and existing_work.ADDITION_KEPT not in old["line"], rule
        assert got["results"][rule] == "needs_review", rule              # the main stair's row turned
    kept = [i for i in got["items"] if i.get("rule") in STAIR_RULES and existing_work.ADDITION_KEPT in i["reason"]]
    assert kept and all(i["status"] == present.COMPLIES for i in kept)
    line, = [i for i in got["items"] if i["id"] == existing_work.HOUSE_GOVERNS_ID]
    assert "BO106.1.1" in line["reason"] and "BO106.7.1" in line["reason"] and "BO106.6" in line["reason"]
    # every sprinkler trigger of BO106.7 and BO106.7.1 (review round 2: the 10 percent and the new unit were missing)
    assert "by more than 10 percent" in line["reason"] and "adds a townhouse unit" in line["reason"]
    # the governs line lists the turned rows (the main stair's), not the kept ones alone
    assert "Minimum stairway headroom" in line["reason"]
    # a bed and breakfast's escape opening (BO108.4) can still reach the addition bedroom's window: still turned
    assert {r["outcome"] for r in _rows(got, SILL)} == {"needs_review"}


def test_with_only_the_new_stair_its_results_pass():
    """With the main stair gone (a one-stair house whose only stair is the addition's), each stair rule's result is
    the kept pass, not needs review: every row of it that passed is a stair the addition builds."""
    house = _house()
    house["stairs"] = [s for s in house["stairs"] if s["id"] == "as"]
    got = _check(house)
    for rule in STAIR_RULES:
        assert got["results"][rule] == "pass", rule


def test_a_flat_addition_bedroom_under_seven_feet_fails():
    """Variant 2: the addition bedroom's flat ceiling at 6 ft 10 in (82 in). New construction is held to R313.1's 7 ft
    (BO106.1); Appendix BO's 6 ft 8 in for habitable space created in an existing building (BO105.9) is for
    alterations, so 82 in fails, though it would pass that."""
    got = _check(_house(abed={"ceiling_height": 82}))
    row, = _rows(got, CEILING, "abed (addition)")
    assert row["outcome"] == "fail" and got["results"][CEILING] == "fail"
    item, = [i for i in got["items"] if i.get("rule") == CEILING and i["status"] == present.FAILS]
    assert "Addition bedroom" in item["name"] or "Addition bedroom" in item.get("element", "")


@pytest.mark.parametrize("height, flat, outcome", [(84, True, "pass"), (83.9, True, "fail"), (80, False, "needs_review")])
def test_the_bedroom_at_the_edges(height, flat, outcome):
    """Exactly 7 ft passes; a hair under it, flat, fails; under it but not one height needs review (a sloped ceiling or
    a beam: R313.1's exceptions 1, 3 and 4)."""
    change = {"ceiling_height": height} if flat else {"ceiling_height": None, "ceilings": [
        [[160, 120, 184], [292, 120, 184], [292, 192, 184], [160, 192, 184]],
        [[160, 192, 200], [292, 192, 200], [292, 264, 200], [160, 264, 200]]]}
    got = _check(_house(abed=change))
    row, = _rows(got, CEILING, "abed (addition)")
    assert row["outcome"] == outcome


def test_with_the_work_not_stated_the_guard_holds():
    """Variant 3: no Project work. The question is asked; the new stair's passes need review like the main stair's
    (no lift before the work is stated existing); R313.1's pass for the addition's rooms stands (the walk's
    not_stricter: it meets every limit, new house or existing)."""
    got = _check(_house(), existing=None)
    for rule in STAIR_RULES:
        assert {r["outcome"] for r in _rows(got, rule)} == {"needs_review"}, rule
        assert not any(existing_work.ADDITION_KEPT in r["line"] for r in _rows(got, rule)), rule
    assert {r["outcome"] for r in _rows(got, CEILING)} == {"pass"}
    assert existing_work.HOUSE_QUESTION_ID in {i["id"] for i in got["items"]}


def test_stated_new_beside_rooms_marked_in_an_addition_is_not_read_as_new():
    """A project stated new whose rooms are marked in an addition says two things at once: neither is read, so the
    question is asked and no stair pass stands on the new-house reading."""
    got = _check(_house(), existing=False)
    assert existing_work.HOUSE_QUESTION_ID in {i["id"] for i in got["items"]}
    line, = [i for i in got["items"] if i["id"] == existing_work.HOUSE_QUESTION_ID]
    assert "a room is marked in an addition (Gordium: Addition)" in line["reason"]
    for rule in STAIR_RULES:
        assert {r["outcome"] for r in _rows(got, rule)} == {"needs_review"}, rule


@pytest.mark.parametrize("ahall", [{"in_addition": None}, {"in_addition": False}, {"in_addition": "yes"}])
def test_a_room_of_the_new_stair_not_marked_in_the_addition_keeps_the_guard(ahall):
    """The addition hall, at the new stair's head and over it, left unmarked, marked existing, or marked in a word
    Gordium can't read: the stair isn't known to be the addition's, so its passes need review. A room left unmarked
    beside marked ones, or whose mark can't be read, is a room of the ceiling rule needing review, never left out."""
    got = _check(_house(ahall=ahall))
    for rule in STAIR_RULES:
        assert {r["outcome"] for r in _rows(got, rule)} == {"needs_review"}, rule
    if ahall["in_addition"] is False:
        assert not _rows(got, CEILING, "ahall (addition)")
    else:
        row, = _rows(got, CEILING, "ahall (addition)")
        assert row["outcome"] == "needs_review" and got["results"][CEILING] == "needs_review"


def test_the_escape_opening_lift_never_reaches_a_sleeping_room_of_the_addition():
    """Every room marked out of the work area (the addition's too) and neither bedroom with an escape window: the
    existing bedroom's fail needs review (BO105.11: its story isn't reworked), the addition bedroom's stays a fail
    (new construction: R319.6 asks each new sleeping room of an addition one)."""
    house = _house(fam={"in_work_area": False}, ahall={"in_work_area": False}, abed={"in_work_area": False})
    house["openings"] = []
    got = _check(house)
    rows = {(r.get("within") or {}).get("id"): r["outcome"] for r in _rows(got, ESCAPE)}
    assert rows == {"bed1": "needs_review", "abed": "fail"}
    assert got["results"][ESCAPE] == "fail"


def test_a_room_marked_in_the_addition_and_the_work_area_is_read_by_both_ceiling_rules():
    """Marked both, the room is read by Appendix BO's rule for created space and by R313.1's for an addition; at 6 ft
    10 in flat, the addition's fails (the stricter), whatever the other says."""
    got = _check(_house(abed={"in_work_area": True, "ceiling_height": 82}))
    assert _rows(got, CEILING, "abed (addition)")[0]["outcome"] == "fail"
    assert _rows(got, WORK_CEILING, "abed (work area)")[0]["outcome"] == "needs_review"


def test_the_revit_marks_say_the_lift_holds_only_for_work_stated_existing():
    """Review round 1: the Project work and Addition tooltips said a new stair's passes stand with the project work
    blank too; the lift runs only where it is stated existing (blank: the guard holds, as the test above pins)."""
    text = (REPO / "apps/revit_addin/src/Gordium.Revit.Reading/Marks.cs").read_text(encoding="utf-8")
    assert ("except a stair whose rooms are all marked Gordium: Addition (new construction) and a bed and breakfast's "
            "escape-opening rows (R319.2.3's sill, R319.1's escape opening in a sleeping room or a loft's room) where "
            "Gordium: Bed and breakfast is No; blank, they all need review but those escape-opening rows where Gordium: "
            "Bed and breakfast is No; stated new, its answers stand.") in text
    assert "stated existing building work, or blank, the rows Appendix BO can make stricter" not in text
    assert ("whose passes stand where Gordium: Project work states existing building work (blank, they need review "
            "until it is stated)") in text


@pytest.mark.parametrize("marked", [{"ahall": {"in_work_area": True}}, {"fam": {"in_work_area": True}},
                                    {"fam": {"in_work_area": True}, "ahall": {"in_work_area": True}},
                                    # review round 2: a work-area mark that can't be read may say in the work area
                                    {"ahall": {"in_work_area": "yes"}}, {"fam": {"in_work_area": 1}}])
def test_a_room_of_the_new_stair_also_marked_in_the_work_area_keeps_the_guard(marked):
    """Review round 1 (two skeptics): a room marked both in the addition (all built new) and in the work area
    (alteration work in it, a stair standing in it included) says two things at once; it may be an existing stair
    being altered, which BO105.10.2 to BO105.10.4 reach. Neither is read, so the stair's passes need review."""
    house = _house(**marked)
    assert work_area.stairs_in_addition(house) == {}
    got = _check(house)
    for rule in STAIR_RULES:
        row, = _rows(got, rule, "as")
        assert row["outcome"] == "needs_review" and existing_work.ADDITION_KEPT not in row["line"], rule


def test_the_notes_say_the_lift_holds_only_for_work_stated_existing():
    """Review round 2: the state README and the decision note said the addition lift's reach without its condition."""
    readme = (REPO / "regulations/jurisdictions/new_york/new_york_state/README.md").read_text(encoding="utf-8")
    assert "keeps its passes, for work stated existing only (not stated, the guard holds)" in readme
    note = (REPO / "docs/decisions/2026-12-01_rear_addition.md").read_text(encoding="utf-8")
    assert "read only for a house stated existing where it would keep a pass" not in note


def test_the_stairs_found_stand_in_their_rooms_as_the_stairs_do():
    """A flight's rooms are a question about the flight alone, so the stairs found (`stairs_found`: the Revit reader's
    flights without the tick) are placed in their rooms as the stairs are (review round 1 of the stairs found)."""
    house = _house()
    found = {**house, "stairs_found": house["stairs"]}
    del found["stairs"]
    assert work_area.stairs_in_addition(found) == {"as": True}
    assert work_area.stairs_out_of_work_area(found) == {"ms": True}
    assert work_area.stair_rooms(found) == work_area.stair_rooms(house)


def _with_basement_flight(head_room_floor=0):
    """The house with a basement under it (an existing room) and an existing flight from it up into the family room
    (an addition room) at the main floor, ending where the addition's new stair starts: the new flight carries on
    the existing stair (question 4.16). `head_room_floor`: the main floor's level there (0: the same level)."""
    house = _house()
    house["has_none"] = [h for h in house["has_none"] if h["kind"] != "basement"]
    house["levels"].append({"id": "basement", "name": "Basement", "elevation": -104})
    house["rooms"].append({"id": "bsmt", "name": "Basement", "level": "basement", "sleeping": False,
                           "in_work_area": False, "in_addition": False,
                           "floor": [[0, 0], [282, 0], [282, 264], [0, 264]], "floor_elevation": -104,
                           "ceiling_height": 96})
    top = head_room_floor
    house["stairs"].append({
        "id": "bs", "name": "Basement stair", "bottom_elevation": top - 104, "spiral": False,
        "nosings": [[[20 + 10 * k, 170, top - 96 + 8 * k], [20 + 10 * k, 206, top - 96 + 8 * k]] for k in range(13)],
        "sides": {"left": [[0, 206], [160, 206]], "right": [[0, 170], [160, 170]]},
        "handrails": [{"side": "right", "inner_edge": [[20, 173.5], [140, 173.5]]}],
        "overhead": [[[10, 166, 96], [160, 166, 96], [160, 210, 96], [10, 210, 96]]]})
    return house


def test_a_new_flight_carrying_on_an_existing_stair_keeps_no_pass():
    """E-12 (question 4.16): an existing flight from the basement arrives in the family room (marked in the addition)
    at the main floor, where the addition's new stair starts. The new stair's rooms are all in the addition, but its
    risers may be "added to an existing stair" (BO105.10.4: they must match it), which R318.7.5.1 (within one flight)
    doesn't check, so its passes need review like the existing stair's. Fails if stairs_meeting_existing is left out
    of the addition lift."""
    house = _with_basement_flight()
    assert work_area.stairs_in_addition(house) == {"as": True}           # its own rooms: all in the addition
    assert work_area.stairs_meeting_existing(house) == {"as"}
    got = _check(house)
    for rule in STAIR_RULES:
        row, = _rows(got, rule, "as")
        assert row["outcome"] == "needs_review" and existing_work.ADDITION_KEPT not in row["line"], rule


def test_a_new_flight_meeting_no_existing_flight_keeps_its_passes():
    """Unlike the case above: the existing main stair starts at the same level (the main floor) but in another room
    (the hall), and the basement flight, raised to end 2 ft below the main floor, meets nothing: the addition's
    stair meets no existing flight, so its passes stand. An existing flight whose ends can't be read: not known, so
    nothing is kept on it."""
    assert work_area.stairs_meeting_existing(_house()) == set()
    assert work_area.stairs_meeting_existing(_with_basement_flight(head_room_floor=-24)) == set()
    broken = _house()
    broken["stairs"].append({"id": "xs", "name": "Unread stair", "bottom_elevation": 0, "nosings": "?"})
    assert work_area.stairs_meeting_existing(broken) == {"as"}
