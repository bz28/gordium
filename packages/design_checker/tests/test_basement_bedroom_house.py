"""The finished basement bedroom, end to end (docs/decisions/2026-11-30_finished_basement_bedroom.md): an existing
two-story house with a bedroom finished in its basement, the only room marked in the work area
(test_data/interior_houses/7_existing_basement_bedroom), checked through egress.check as every host calls it, in three
variants: as drawn (everything measurable passes), its bedroom ceiling at 6 ft 6 in (fails), and its project work not
stated (the guard holds). Then each of the two lifts of the house guard, pinned on the cases that must keep it."""

import copy
import json
import sys
from pathlib import Path

import pytest
import yaml

sys.path.insert(0, str(Path(__file__).parent))
import egress_house  # noqa: E402

from design_checker import egress, existing_work, present  # noqa: E402
from model_measurement.interior import work_area  # noqa: E402
from model_measurement.interior.read import Reader  # noqa: E402
from model_measurement.interior.rooms import ceiling_flat  # noqa: E402
from rule_format.rulebook import REPO  # noqa: E402

HOUSE = REPO / "test_data/interior_houses/7_existing_basement_bedroom/house.yaml"
CEILING = "general.r313_1_2_work_area_room_ceiling_height"
SMOKE, CO = "general.r310_3_smoke_alarms", "general.r311_1_carbon_monoxide_alarms"
ESCAPE = "general.r319_1_sleeping_room_escape_opening_operable"
STAIR_RULES = {"general.r318_7_2_stair_headroom", "general.r318_7_5_1_stair_riser_height_max",
               "general.r318_7_5_2_stair_tread_depth_min"}
FOUND = egress.laws(REPO / "regulations/jurisdictions/new_york/ithaca_city")


def _house(**changes):
    house = yaml.safe_load(HOUSE.read_text(encoding="utf-8"))
    for rid, room in changes.items():
        next(r for r in house["rooms"] if r["id"] == rid).update(room)
    return house


def _check(house, existing=True):
    values = {k: v for k, v in egress_house.HOUSE.items() if k != "existing_building_work"}
    values.update(stories_above_grade_plane=2, dwelling_units=1)
    house = copy.deepcopy(house)
    if existing is None:
        house.pop("building", None)
    return egress.check(copy.deepcopy(FOUND), house, values, egress_house.ALLOWED)


@pytest.fixture
def lift_on(monkeypatch):
    """The stair lift turned on (it is off until question 4.10 is answered: existing_work.STAIR_LIFT), for the tests
    of what it would do."""
    monkeypatch.setattr(existing_work, "STAIR_LIFT", True)


def _rows(got, rule):
    return [r for r in got["rows"] if r.get("rule") == rule]


def test_the_rooms_in_the_work_area_are_measured_as_worked_by_hand():
    """The basement bedroom, the one room marked in the work area: its ceiling 84 in (a flat ceiling_height), one
    height, a sleeping room. Every other room is marked not in it, so it is no part."""
    parts = work_area.work_area_rooms(_house())
    assert [(p["id"], p["measures"]) for p in parts] == [("bbed (work area)", {
        "work_area_room_sleeping": True, "work_area_room_ceiling_height": 84.0, "work_area_room_ceiling_flat": True})]
    # both flights' rooms (under the nosings, at the foot and the head) are all marked out of the work area
    assert work_area.stairs_out_of_work_area(_house()) == {"bs": True, "ms": True}


def test_as_drawn_everything_measurable_passes():
    """Variant 1: the bedroom's 7 ft ceiling passes R313.1.2 (every limit met, whether the work creates it or not); the
    escape windows and the exit door pass; nothing fails. The stair passes Appendix BO can make stricter
    need review: the stair lift is off (review round 2: an altered stair can lie outside the work area). The house's
    Appendix BO line and the smoke and carbon monoxide alarms are a person's checks."""
    got = _check(_house())
    row, = _rows(got, CEILING)
    assert row["outcome"] == "pass" and got["results"][CEILING] == "pass"
    item, = [i for i in got["items"] if i.get("rule") == CEILING]
    assert item["status"] == present.COMPLIES
    assert not [r for r in got["rows"] if r["outcome"] == "fail"], [r["rule"] for r in got["rows"]
                                                                   if r["outcome"] == "fail"]
    for rule in STAIR_RULES:
        assert {r["outcome"] for r in _rows(got, rule)} == {"needs_review"}, rule
        assert not any(existing_work.STAIR_KEPT in r["line"] for r in _rows(got, rule))
    ids = {i["id"] for i in got["items"]}
    assert existing_work.HOUSE_GOVERNS_ID in ids
    for flag in (SMOKE, CO):
        item, = [i for i in got["items"] if i.get("rule") == flag]
        assert item["status"] == present.REVIEW


@pytest.mark.parametrize("height", [80, 82, 83.9])
def test_a_bedroom_between_six_foot_eight_and_seven_feet_needs_review(height):
    """The coordinator's call (2026-11-30, under Ben's standing autonomy): 6 ft 8 in holds only if this work creates
    the bedroom, a reading to confirm, and a pass that rests on a reading to confirm is no pass. Needs review, naming
    the assumption; the same question Revit's phases will settle."""
    got = _check(_house(bbed={"ceiling_height": height}))
    row, = _rows(got, CEILING)
    assert row["outcome"] == "needs_review" and got["results"][CEILING] == "needs_review"
    assert "6 ft 8 in applies only if this work creates the room" in _said(got)


def test_with_the_lift_on_an_unaltered_stair_keeps_its_passes_saying_what_they_rest_on(lift_on):
    """What the stair lift does once question 4.10 is answered: every room of both flights marked out of the work area,
    so their passes stand, each saying it rests on the marks; the house line lists none of them."""
    got = _check(_house())
    for rule in STAIR_RULES:
        rows = _rows(got, rule)
        assert {r["id"] for r in rows} == {"bs", "ms"} and {r["outcome"] for r in rows} == {"pass"}, rule
        assert all(existing_work.STAIR_KEPT in r["line"] for r in rows), rule
        assert got["results"][rule] == "pass", rule
    kept = [i for i in got["items"] if i.get("rule") in STAIR_RULES]
    assert kept and all(i["status"] == present.COMPLIES and existing_work.STAIR_KEPT in i["reason"] for i in kept)


def test_a_flat_ceiling_under_six_foot_eight_fails():
    """Variant 2: the bedroom's flat ceiling at 6 ft 6 in (78 in): under 80 in, and no exception reaches a ceiling
    that is one height."""
    got = _check(_house(bbed={"ceiling_height": 78}))
    row, = _rows(got, CEILING)
    assert row["outcome"] == "fail" and got["results"][CEILING] == "fail"
    item, = [i for i in got["items"] if i.get("rule") == CEILING]
    assert item["status"] == present.FAILS


def test_project_work_not_stated_the_guard_holds():
    """Variant 3: the project work isn't stated. The question is asked; the ceiling's pass needs review (a new house
    is held to R313.1's 7 ft); the stair passes Appendix BO can make stricter need review (no lift before the work is
    stated)."""
    got = _check(_house(), existing=None)
    assert existing_work.HOUSE_QUESTION_ID in {i["id"] for i in got["items"]}
    row, = _rows(got, CEILING)
    assert row["outcome"] == "needs_review" and "R313.1's 7 ft" in row["line"]
    assert got["results"][CEILING] == "needs_review"
    for rule in STAIR_RULES:
        assert {r["outcome"] for r in _rows(got, rule)} == {"needs_review"}, rule
        assert not any(existing_work.STAIR_KEPT in r["line"] for r in _rows(got, rule))
    # the 6 ft 6 in ceiling still fails, stated or not (under every limit any reading sets)
    got = _check(_house(bbed={"ceiling_height": 78}), existing=None)
    assert [r["outcome"] for r in _rows(got, CEILING)] == ["fail"]


# ---- the ceiling rule's other answers -------------------------------------------------------------------------------

def test_a_ceiling_not_one_height_or_a_room_not_a_bedroom_is_never_failed():
    sloped = [[[150, 0, -16], [282, 0, -16], [282, 120, -20], [150, 120, -20]]]      # 80 to 76 in over the floor
    got = _check(_house(bbed={"ceiling_height": None, "ceilings": sloped}))
    row, = _rows(got, CEILING)
    assert row["outcome"] == "needs_review" and "isn't one height" in _said(got)
    got = _check(_house(bbed={"ceiling_height": 77, "sleeping": False}))
    row, = _rows(got, CEILING)
    assert row["outcome"] == "needs_review" and "a bathroom, toilet room or laundry room" in _said(got)


def _said(got) -> str:
    """The ceiling item's words, its causes' (a review_when's reason is its "decide" cause) included."""
    import json
    item, = [i for i in got["items"] if i.get("rule") == CEILING]
    return json.dumps(item)


def test_a_beam_under_the_ceiling_is_read_and_never_passes_or_fails_alone():
    """A flat 84 in ceiling with a beam at 78 in under it (the Revit reader sends both as ceiling pieces): the least
    height is the beam's, not one height, so exception 2's 6 ft 4 in may reach it: needs review."""
    pieces = [[[150, 0, -12], [282, 0, -12], [282, 120, -12], [150, 120, -12]],
              [[200, 0, -18], [210, 0, -18], [210, 120, -18], [200, 120, -18]]]
    house = _house(bbed={"ceiling_height": None, "ceilings": pieces})
    part, = work_area.work_area_rooms(house)
    assert part["measures"]["work_area_room_ceiling_height"] == 78.0
    assert part["measures"]["work_area_room_ceiling_flat"] is False
    assert [r["outcome"] for r in _rows(_check(house), CEILING)] == ["needs_review"]


def test_ceiling_flat_reads_one_height_a_slope_and_pieces_apart():
    reader = Reader("in")
    floor = reader.outline([[0, 0], [100, 0], [100, 100], [0, 100]], "floor")
    room = {"floor_elevation": 0}
    one = [[[0, 0, 90], [50, 0, 90], [50, 100, 90], [0, 100, 90]], [[50, 0, 90], [100, 0, 90], [100, 100, 90],
                                                                    [50, 100, 90]]]
    assert ceiling_flat({**room, "ceilings": one}, reader, floor) is True
    assert ceiling_flat({**room, "ceiling_height": 90}, reader, floor) is True
    slope = [[[0, 0, 90], [100, 0, 100], [100, 100, 100], [0, 100, 90]]]
    assert ceiling_flat({**room, "ceilings": slope}, reader, floor) is False
    apart = [one[0], [[50, 0, 91], [100, 0, 91], [100, 100, 91], [50, 100, 91]]]
    assert ceiling_flat({**room, "ceilings": apart}, reader, floor) is False


def test_no_room_marked_in_an_existing_house_is_said_never_not_applicable():
    house = _house()
    for r in house["rooms"]:
        r.pop("in_work_area")
    got = _check(house)
    item, = [i for i in got["items"] if i.get("rule") == CEILING]
    assert item["status"] == present.REVIEW and "No room is marked in or out of the work area" in item["reason"]
    assert got["results"][CEILING] == "needs_review"


def test_a_mark_that_cant_be_read_needs_review():
    got = _check(_house(bbed={"in_work_area": "yes"}))
    assert [r["outcome"] for r in _rows(got, CEILING)] == ["needs_review"]


# ---- the stair lift: only a flight every room of which is marked out of the work area ----------------------------

@pytest.mark.parametrize("change", [{"hall": {"in_work_area": True}}, {"util": {"in_work_area": True}},
                                   {"util": {"in_work_area": None}}],
                         ids=["head room in the work area", "foot room in the work area", "foot room not marked"])
def test_a_stair_with_a_room_in_the_work_area_or_not_marked_keeps_the_guard(change, lift_on):
    """Skeptics' cases: the basement stair's head (the hall) or foot (the utility room) in the work area, or not
    marked: the stair may be altered, so its passes Appendix BO can make stricter need review."""
    house = _house(**change)
    assert "bs" not in work_area.stairs_out_of_work_area(house)
    got = _check(house)
    for rule in STAIR_RULES:
        bs, = [r for r in _rows(got, rule) if r["id"] == "bs"]
        assert bs["outcome"] == "needs_review" and existing_work.STAIR_KEPT not in bs["line"], rule


def test_a_nosing_over_no_room_keeps_the_guard():
    house = _house()
    house["rooms"] = [r for r in house["rooms"] if r["id"] != "util"]      # the basement stair's foot over nothing
    house["openings"] = [o for o in house["openings"]]
    assert "bs" not in work_area.stairs_out_of_work_area(house)


def test_a_flight_id_given_twice_is_never_lifted():
    house = _house()
    house["stairs"].append({**copy.deepcopy(house["stairs"][0])})
    assert "bs" not in work_area.stairs_out_of_work_area(house)


def test_the_lift_holds_only_where_the_work_is_stated_existing(lift_on):
    got = _check(_house(), existing=None)
    assert not [r for r in got["rows"] if existing_work.STAIR_KEPT in (r.get("line") or "")]


def test_the_revit_mark_says_a_houses_work_area():
    """The coordinator's fix (2026-11-30): the mark's words reach a stair's rooms for a house (BO103.1: any alteration
    work), so a stair rebuilt in a hall that isn't reconfigured is marked in it, never out."""
    text = (REPO / "apps/revit_addin/src/Gordium.Revit.Reading/Marks.cs").read_text(encoding="utf-8")
    assert ("For a house, Yes when any alteration work is done in this room, a stair standing in it or rising from it "
            "included (Appendix BO, BO103.1).") in text
    assert "keeps its stair passes" not in text            # the stair lift is off: the mark promises nothing of it


# ---- the escape-opening lift: a fail becomes needs review, only for a story wholly out of the work area ---------

def _bedroom_without_window(**changes):
    house = _house(**changes)
    house["openings"] = [o for o in house["openings"] if o["room"] != "bbed"]
    return house


def test_an_existing_bedroom_on_a_story_out_of_the_work_area_needs_review_not_a_fail():
    house = _bedroom_without_window(bbed={"in_work_area": False})
    got = _check(house)
    row, = [r for r in _rows(got, ESCAPE) if (r.get("within") or {}).get("id") == "bbed"]
    assert row["outcome"] == "needs_review" and "BO105.11" in row["line"]
    item, = [i for i in got["items"] if i.get("rule") == ESCAPE and (i["part"]["within"] or {}).get("id") == "bbed"]
    assert item["status"] == present.REVIEW
    assert got["results"][ESCAPE] == "needs_review"


@pytest.mark.parametrize("change,existing", [({"bbed": {"in_work_area": True}}, True),
                                            ({"bbed": {"in_work_area": False}, "util": {"in_work_area": True}}, True),
                                            ({"bbed": {"in_work_area": False}, "util": {"in_work_area": None}}, True),
                                            ({"bbed": {"in_work_area": False}}, None)],
                         ids=["new bedroom in the work area", "another basement room in it", "another not marked",
                              "work not stated"])
def test_a_new_bedroom_or_a_story_with_work_keeps_the_fail(change, existing):
    """Skeptics' cases: a bedroom the work creates (in the work area), or one on a story another room of which is in
    the work area or not marked, or the work not stated: R319.1's fail stands."""
    got = _check(_bedroom_without_window(**change), existing=existing)
    row, = [r for r in _rows(got, ESCAPE) if (r.get("within") or {}).get("id") == "bbed"]
    assert row["outcome"] == "fail" and got["results"][ESCAPE] == "fail"


# ---- review round 1, each finding pinned ---------------------------------------------------------------------------

@pytest.mark.parametrize("gone", ["hall", "uphall"], ids=["basement stair's head room", "main stair's head room"])
def test_a_head_room_not_drawn_keeps_the_guard(gone, lift_on):
    """Finding 1: a point over no room on its own floor never falls through to a room on the story under it (the
    head of the basement stair over the utility room, the main stair's over the hall): the flight isn't lifted."""
    house = _house()
    house["rooms"] = [r for r in house["rooms"] if r["id"] != gone]
    lifted = work_area.stairs_out_of_work_area(house)
    assert ("bs" if gone == "hall" else "ms") not in lifted
    if gone == "hall":
        assert "ms" not in lifted                  # the main stair's foot and lower nosings stood in the hall too
    got = _check(house)
    stair = "bs" if gone == "hall" else "ms"
    for rule in STAIR_RULES:
        row, = [r for r in _rows(got, rule) if r["id"] == stair]
        assert row["outcome"] == "needs_review" and existing_work.STAIR_KEPT not in row["line"], rule


def test_a_room_left_unmarked_beside_marked_ones_is_never_left_out():
    """Finding 2: the basement bedroom's mark forgotten while the other rooms are marked No: whether it is in the work
    area isn't known, so its ceiling (here 5 ft) needs review, never "not applicable"."""
    house = _house(bbed={"ceiling_height": 60})
    next(r for r in house["rooms"] if r["id"] == "bbed").pop("in_work_area")
    got = _check(house)
    assert got["results"][CEILING] == "needs_review"
    item, = [i for i in got["items"] if i.get("rule") == CEILING]
    assert item["status"] == present.REVIEW and "isn't marked" in json.dumps(item)


def test_a_flat_ceiling_under_the_floor_above_is_one_height_and_fails():
    """Finding 3: the Revit reader sends every downward face over a room, the floor above and the roof too: a flat
    6 ft 6 in ceiling under them is one height, so it fails (its corners alone once read "not one height")."""
    reader = Reader("in")
    floor = reader.outline([[0, 0], [100, 0], [100, 100], [0, 100]], "floor")

    def sq(z):
        return [[0, 0, z], [100, 0, z], [100, 100, z], [0, 100, z]]
    room = {"floor_elevation": 0}
    assert ceiling_flat({**room, "ceilings": [sq(72), sq(96), sq(200)]}, reader, floor) is True
    beam = [[40, 0, 70], [50, 0, 70], [50, 100, 70], [40, 100, 70]]
    assert ceiling_flat({**room, "ceilings": [sq(72), sq(96), beam]}, reader, floor) is False
    pieces = [[[150, 0, -18], [282, 0, -18], [282, 120, -18], [150, 120, -18]],
              [[150, 0, -6], [282, 0, -6], [282, 120, -6], [150, 120, -6]]]
    got = _check(_house(bbed={"ceiling_height": None, "ceilings": pieces}))
    assert [r["outcome"] for r in _rows(got, CEILING)] == ["fail"]


def test_the_house_line_never_lists_a_kept_stair_pass_as_needing_review(lift_on):
    """Finding 4: the stair passes the rooms keep are no rows the Appendix BO line says need review."""
    got = _check(_house())
    line, = [i for i in got["items"] if i["id"] == existing_work.HOUSE_GOVERNS_ID]
    assert "Minimum stairway headroom" not in line["reason"] and "stair riser height" not in line["reason"]



# ---- review round 2, each finding pinned ---------------------------------------------------------------------------

def test_the_stair_lift_is_off_every_room_marked_out_the_guard_holds():
    """Both skeptics: BO105.10.2 to BO105.10.4 reach a stair "being altered or modified" whatever the work area, and
    BO103.1's work area leaves incidental work out (a soffit carrying the new bedroom's duct over the stair, every room
    rightly marked out): a lowered headroom still over 6 ft 8 in would pass. So the lift is off until question 4.10."""
    assert existing_work.STAIR_LIFT is False
    house = _house()
    house["stairs"][0]["overhead"] = [[[10, -4, 82], [150, -4, 82], [150, 40, 82], [10, 40, 82]]]
    got = _check(house)
    bs, = [r for r in _rows(got, "general.r318_7_2_stair_headroom") if r["id"] == "bs"]
    assert bs["outcome"] == "needs_review" and existing_work.STAIR_KEPT not in bs["line"]


def test_a_room_over_the_flight_in_the_work_area_keeps_the_guard(lift_on):
    """Skeptic 2: a kitchen over the basement stair, in the work area, whose floor is the stair's overhead: the
    flight's rooms read up to its overhead count, so it isn't lifted."""
    house = _house()
    house["rooms"].append({"id": "kit", "name": "Kitchen", "level": "main", "sleeping": False, "in_work_area": True,
                           "floor": [[0, 0], [60, 0], [60, 50], [0, 50]], "floor_elevation": 0,
                           "ceiling_height": 96})
    assert "bs" not in work_area.stairs_out_of_work_area(house)


@pytest.mark.parametrize("nbed", [{"floor_elevation": -96}, {"floor_elevation": -110, "level": "lower"}],
                         ids=["a new bedroom drawn with no level", "a new bedroom on a split level of its own"])
def test_a_new_bedroom_beside_the_basement_keeps_the_existing_bedrooms_fail(nbed):
    """Skeptic 1 (B-1, B-2) and the reviewer (F-A): a new basement bedroom in the work area, drawn with no level or on a
    level id of its own 14 in lower: the basement is being reconfigured (BO105.11), so the existing bedroom's fail
    stands."""
    house = _bedroom_without_window(bbed={"in_work_area": False})
    house["rooms"].append({"id": "nbed", "name": "New bedroom", "sleeping": True, "in_work_area": True,
                           "floor": [[0, 120], [150, 120], [150, 240], [0, 240]], "ceiling_height": 82, **nbed})
    assert not work_area.story_out_of_work_area(house, "bbed")
    got = _check(house)
    row, = [r for r in _rows(got, ESCAPE) if (r.get("within") or {}).get("id") == "bbed"]
    assert row["outcome"] == "fail"


def test_a_room_that_isnt_a_bedroom_needs_seven_feet_to_pass():
    """Skeptic 2 (claim 3): a new basement hallway at 6 ft 9 in: a hallway is no habitable space, held as new work to
    R313.1's 7 ft, and the model can't tell a hall from a family room: needs review, never a pass."""
    house = _house()
    house["rooms"].append({"id": "bhall", "name": "Basement hall", "level": "basement", "sleeping": False,
                           "in_work_area": True, "floor": [[0, 120], [150, 120], [150, 160], [0, 160]],
                           "floor_elevation": -96, "ceiling_height": 81})
    got = _check(house)
    row, = [r for r in _rows(got, CEILING) if r["id"] == "bhall (work area)"]
    assert row["outcome"] == "needs_review" and got["results"][CEILING] == "needs_review"
    house["rooms"][-1]["ceiling_height"] = 84
    row, = [r for r in _rows(_check(house), CEILING) if r["id"] == "bhall (work area)"]
    assert row["outcome"] == "pass"


def test_a_house_stated_new_never_shows_appendix_bos_own_rule():
    """The reviewer (F-B): a house stated new whose rooms are marked out of the work area, one left blank: Appendix
    BO's own rule doesn't apply, never a needs-review row."""
    house = _house(bbed={"in_work_area": False})
    house["building"]["existing_building_work"] = False
    next(r for r in house["rooms"] if r["id"] == "util").pop("in_work_area")
    got = _check(house)
    assert got["results"][CEILING] == "not_applicable"
    assert not [i for i in got["items"] if i.get("rule") == CEILING]



def test_a_room_over_six_foot_eight_is_never_told_it_is_under():
    """Review round 3: a room that isn't a bedroom, a beam at 6 ft 10 in under a 7 ft 6 in ceiling, needs review for 7
    ft (a hallway), never with the words "Under 6 ft 8 in"."""
    house = _house()
    pieces = [[[0, 120, -6], [150, 120, -6], [150, 160, -6], [0, 160, -6]],
              [[60, 120, -14], [70, 120, -14], [70, 160, -14], [60, 160, -14]]]
    house["rooms"].append({"id": "bhall", "name": "Basement hall", "level": "basement", "sleeping": False,
                           "in_work_area": True, "floor": [[0, 120], [150, 120], [150, 160], [0, 160]],
                           "floor_elevation": -96, "ceilings": pieces})
    got = _check(house)
    row, = [r for r in _rows(got, CEILING) if r["id"] == "bhall (work area)"]
    assert row["outcome"] == "needs_review"
    item, = [i for i in got["items"] if i.get("rule") == CEILING and i["part"]["id"] == "bhall (work area)"]
    assert "Under 6 ft 8 in" not in json.dumps(item) and "Under 7 ft" in json.dumps(item)



@pytest.mark.parametrize("elevation,stands", [(-110, False), (-200, True)],
                         ids=["a space with no room on a split level 14 in down", "one a story's reach away"])
def test_an_undrawn_space_beside_the_basement_keeps_the_existing_bedrooms_fail(elevation, stands):
    """Review round 4: an enclosed space with no room drawn (it may be a new bedroom) on a level of its own 14 in below
    the basement keeps the existing bedroom's fail; one 104 in below doesn't."""
    house = _bedroom_without_window(bbed={"in_work_area": False})
    house["levels"].append({"id": "lower", "name": "Lower level", "elevation": elevation})
    house["unknown_spaces"] = [{"id": "u1", "level": "lower", "floor": [[0, 120], [150, 120], [150, 240], [0, 240]]}]
    assert work_area.story_out_of_work_area(house, "bbed") is stands
