"""A blank escape-opening or exit-door mark the law makes moot is set aside, never asked; anything the model can't
tell is asked as before (model_measurement/interior/moot.py; the labelling decision, 2026-12-05). Expected values
are the law's (R319.1, BCNYS 1031.2, R318.2), worked by hand per case, not read back from the code."""

import copy

import pytest

from model_measurement.interior import measure, moot

def base():
    """One bedroom with a casement window, a straight stair, a level guard and an exit door (inches): as
    test_interior_measures.base()."""
    return {
        "format": "gordium.interior/1", "units": "in",
        "rooms": [{"id": "b", "name": "Bedroom", "sleeping": True, "floor": [[0, 0], [120, 0], [120, 120], [0, 120]],
                   "floor_elevation": 0, "ceiling_height": 96}],
        "openings": [{"id": "w", "name": "Window", "room": "b", "escape": True, "operation": "casement",
                      "frame": {"left": 0, "right": 30, "bottom": 20, "top": 60},
                      "hinged": {"side": "left", "open_angle": 90, "sash_width": 30, "sash_thickness": 2,
                                 "hinge_offset": 0},
                      "ground_outside": 0}],
        "stairs": [{"id": "s", "name": "Stair", "bottom_elevation": 0,
                    "nosings": [[[10 * j, 0, 7 * (j + 1)], [10 * j, 36, 7 * (j + 1)]] for j in range(4)],
                    "sides": {"left": [[-5, 36], [40, 36]], "right": [[-5, 0], [40, 0]]},
                    "handrails": [],
                    "overhead": [[[-5, -5, 120], [40, -5, 120], [40, 41, 120], [-5, 41, 120]]]}],
        "guards": [{"id": "g", "name": "Guard", "walking_surface": 100, "top": 136,
                    "extent": {"left": 0, "right": 10},
                    "members": [{"left": 0, "right": 10, "bottom": 134, "top": 136}]}],
        "doors": [{"id": "d", "name": "Door", "exit": True, "operation": "side_hinged", "hinge_side": "left",
                   "stops": {"hinge": 0, "latch": 34}, "hinge_pin": [0, 1.75], "leaf_closed": [[0, 0], [35, 1.75]],
                   "threshold_top": 0, "head_stop_bottom": 80}],
    }


ROOM = {"floor": [[0, 0], [60, 0], [60, 60], [0, 60]], "floor_elevation": 0, "ceiling_height": 96}
DOOR = {"operation": "side_hinged", "hinge_side": "left", "stops": {"hinge": 0, "latch": 34}, "hinge_pin": [0, 1.75],
        "leaf_closed": [[0, 0], [35, 1.75]], "threshold_top": 0, "head_stop_bottom": 80}
NO_OTHER_SPACES = [{"kind": k, "source": "the architect's tick"} for k in ("basement", "habitable_attic", "sleeping_loft")]


def house(*, closet_name="Closet", door_marks=None, opening_marks=None, closet_sleeping=False, sides=("b", "c"),
          via="between_rooms"):
    """base()'s bedroom and exit door, plus a closet and the closet's door (an opening too), its marks blank."""
    d = base()
    d["rooms"].append({"id": "c", "name": closet_name, **ROOM, **({} if closet_sleeping is None else
                                                                {"sleeping": closet_sleeping})})
    door = {"id": "cd", "name": "Closet door", **DOOR, **(door_marks or {})}
    opening = {"id": "cd", "name": "Closet door", "operation": "side_hinged", **(opening_marks or {})}
    if sides is not None:
        (door if via == "sides" else opening)[via] = list(sides)
        door[via] = list(sides)
    d["doors"].append(door)
    d["openings"].append(opening)
    return d


def test_one_blank_closet_door_no_longer_leaves_every_door_and_opening_unread():
    got = measure(house())
    assert got["parts"]["egress_door"] and [p["id"] for p in got["parts"]["egress_door"]] == ["d"]
    assert [p["id"] for p in got["parts"]["emergency_escape_opening"]] == ["w"]
    aside = {(n["kind"], n["id"]): n["why"] for n in got["set_aside"]}
    assert "between two rooms (Bedroom and Closet)" in aside[("emergency_escape_opening", "cd")]
    assert "required egress door opens to the outside" in aside[("egress_door", "cd")]
    assert not [p for p in got["problems"] if "Closet door" in p]


def test_on_main_the_same_house_left_both_kinds_unread():
    # the same door with no rooms given (as every description was before): each kind unread, the door asked
    got = measure(house(sides=None))
    assert got["parts"]["egress_door"] is None and got["parts"]["emergency_escape_opening"] is None
    assert any("door Closet door doesn't say whether it is the required exit door" in p for p in got["problems"])


def test_a_routes_sides_count_too():
    got = measure(house(via="sides"))
    assert got["parts"]["egress_door"] is not None and got["parts"]["emergency_escape_opening"] is not None


@pytest.mark.parametrize("sides,why", [
    (("b", "outside"), "one side is the outside"),
    (("b", None), "one side has no room"),
    (("b", "u1"), "one side is an enclosed space with no room drawn"),
    (("b", "b"), "the same room twice"),
    (("b",), "one side only"),
])
def test_a_door_the_model_cant_place_between_two_rooms_is_asked(sides, why):
    got = measure(house(sides=sides))
    assert got["parts"]["egress_door"] is None, why
    assert got["parts"]["emergency_escape_opening"] is None, why


@pytest.mark.parametrize("name", ["Porch", "Front porch", "Sundeck", "Screened patio", "Lanai", "Back yard",
                                  "Roof terrace", "Covered Breezeway", "EXTERIOR STOR."])
def test_a_room_that_is_or_may_be_outdoors_keeps_its_doors_asked(name):
    # the required egress door may open onto a porch or a patio drawn as a room: never set aside
    got = measure(house(closet_name=name))
    assert got["parts"]["egress_door"] is None and got["parts"]["emergency_escape_opening"] is None


@pytest.mark.parametrize("name", ["Window Well", "Light well", "Egress well 2", "Areaway", "Bulkhead", "Ext. Stair",
                                  "EXT LANDING", "Exterior Stair", "Walkway", "Side walkway", "Sidewalk", "Fire escape",
                                  "Fire-escape", "FIRE ESCAPE L2", "WindowWell", "Window_Well", "Lightwell", "LightWell",
                                  "Egress_Well", "Well 2", "Fire_Escape", "FireEscape", "Area way", "Ext_Stair",
                                  "ExtStair", "Ext.Landing"])
def test_an_outdoor_space_drawn_as_a_room_keeps_its_doors_and_windows_asked(name):
    # the labelling eval (2026-12-06): a basement bedroom's escape window opens into its window well (RCNYS R319), a
    # bulkhead or an exterior stair or landing is outside too; a window or door between such a space and a room is
    # never set aside
    got = measure(house(closet_name=name))
    assert got["parts"]["egress_door"] is None and got["parts"]["emergency_escape_opening"] is None
    assert moot.may_be_outside({"id": "x", "name": name})


@pytest.mark.parametrize("name", ["Stairwell", "Next room", "Text library", "Wellness room", "Landing",
                                  "Extension", "Dwelling"])
def test_indoor_rooms_with_those_letters_inside_a_word_are_still_indoors(name):
    # "well" and "ext" are words of their own (or after window, light, egress): a stairwell or a wellness room is no
    # window well, an extension no exterior
    assert not moot.may_be_outside({"id": "x", "name": name})
    assert {n["id"] for n in measure(house(closet_name=name))["set_aside"]} == {"cd"}


def test_a_room_drawn_twice_or_off_the_plan_keeps_its_doors_asked():
    twice = house()
    twice["rooms"].append(copy.deepcopy(twice["rooms"][-1]))
    assert measure(twice)["parts"]["egress_door"] is None
    off = house()
    off["rooms"][-1]["on_plan"] = False
    assert measure(off)["parts"]["egress_door"] is None


def test_a_mark_set_is_read_as_set_never_set_aside():
    got = measure(house(door_marks={"exit": True}, opening_marks={"escape": False}))
    assert sorted(p["id"] for p in got["parts"]["egress_door"]) == ["cd", "d"]
    assert not any(n["id"] == "cd" for n in got["set_aside"] if n["kind"] == "egress_door")


@pytest.mark.parametrize("value", ["yes", 1, "no"])
def test_a_mark_that_cant_be_read_is_still_a_problem(value):
    got = measure(house(door_marks={"exit": value}))
    assert got["parts"]["egress_door"] is None
    assert any("not as a yes/no value" in p for p in got["problems"])


def window_house(claims, sleeping=False):
    d = base()
    d["rooms"].append({"id": "k", "name": "Kitchen", **ROOM, **({} if sleeping is None else {"sleeping": sleeping})})
    d["openings"].append({"id": "kw", "name": "Kitchen window", "room": "k", "operation": "casement"})
    if claims:
        d["has_none"] = claims
    return d


def test_a_window_of_a_room_not_sleeping_is_asked_while_the_house_may_have_a_basement_or_attic():
    # R319.1 asks basements and habitable attics an escape opening too: a room marked not sleeping may be one
    assert measure(window_house(None))["parts"]["emergency_escape_opening"] is None
    for drop in NO_OTHER_SPACES:
        some = [c for c in NO_OTHER_SPACES if c is not drop]
        assert measure(window_house(some))["parts"]["emergency_escape_opening"] is None, drop["kind"]


def test_a_window_of_a_room_not_sleeping_is_set_aside_once_the_house_has_none_of_them():
    got = measure(window_house(NO_OTHER_SPACES))
    assert [p["id"] for p in got["parts"]["emergency_escape_opening"]] == ["w"]
    assert any(n["id"] == "kw" and "marked not a sleeping room" in n["why"] for n in got["set_aside"])


@pytest.mark.parametrize("kind", ["basement", "habitable_attic", "sleeping_loft"])
def test_a_reading_that_the_house_has_none_of_them_never_sets_a_window_aside(kind):
    # review round 2 of the labelling eval (2026-12-06): a claim that is Gordium's reading ("an unfinished attic is not
    # a habitable attic", reading: true) is one to confirm, never settled, so the window stays asked
    claims = [dict(c, reading=True) if c["kind"] == kind else c for c in NO_OTHER_SPACES]
    assert measure(window_house(claims))["parts"]["emergency_escape_opening"] is None

def test_every_window_set_aside_in_rooms_not_sleeping_says_so():
    # review round 3: where a window is set aside for its room not used for sleeping, the stop's words say so
    d = window_house(NO_OTHER_SPACES)
    d["openings"] = [o for o in d["openings"] if o["id"] == "kw"]
    got = measure(d)
    assert got["parts"]["emergency_escape_opening"] is None
    assert any(p.startswith("the openings weren't read: every one drawn is between two rooms or in a room not used for "
                            "sleeping") for p in got["problems"])


def test_a_window_of_a_room_whose_sleeping_mark_isnt_stated_is_asked():
    # the rooms themselves are then unread; the window is asked, never taken as in a room not sleeping
    assert measure(window_house(NO_OTHER_SPACES, sleeping=None))["parts"]["emergency_escape_opening"] is None


@pytest.mark.parametrize("answer", [True, False])
def test_setting_aside_a_window_in_a_room_not_sleeping_is_what_any_answer_gives(answer):
    # whichever way the architect answers, the escape-opening parts are the same: the mark is moot
    blank = measure(window_house(NO_OTHER_SPACES))["parts"]
    marked = window_house(NO_OTHER_SPACES)
    marked["openings"][-1]["escape"] = answer
    assert measure(marked)["parts"] == blank


def test_a_door_between_two_rooms_set_aside_reads_as_a_no_answer():
    # the parts with the closet door left blank are those with it answered No: never more than a No gives
    blank = measure(house())["parts"]
    no = measure(house(door_marks={"exit": False}, opening_marks={"escape": False}))["parts"]
    assert blank == no


def test_the_house_with_no_exit_door_marked_still_fails_r318_2():
    # every door between rooms set aside, the front door marked No: no egress door, so R318.2's none row (fail)
    d = house()
    d["doors"][0]["exit"] = False
    assert measure(d)["parts"]["egress_door"] == []


def test_why_moot_reads_nothing_but_the_description():
    scope = moot.Scope({"rooms": [{"id": "a", "name": "Hall", "sleeping": False},
                                  {"id": "b", "name": "Bath", "sleeping": False}]})
    assert moot.why_moot("egress_door", {"id": "x", "between_rooms": ["a", "b"]}, scope)
    assert moot.why_moot("egress_door", {"id": "x"}, scope) is None
    assert moot.why_moot("sleeping_room", {"id": "x", "between_rooms": ["a", "b"]}, scope) is None
    assert moot.why_moot("egress_door", "not a mapping", scope) is None


def test_two_readings_of_a_door_that_disagree_keep_it_asked():
    # the host's FromRoom/ToRoom (between_rooms) and the routes' sides name different rooms: which is right isn't known
    d = house(via="between_rooms")
    d["doors"][-1]["sides"] = ["b", "outside"]
    got = measure(d)
    assert got["parts"]["egress_door"] is None and got["parts"]["emergency_escape_opening"] is None
    agree = house(via="between_rooms")
    agree["doors"][-1]["sides"] = ["c", "b"]
    assert measure(agree)["parts"]["egress_door"] is not None


def test_every_door_set_aside_leaves_the_doors_unread_never_none():
    # only interior doors drawn (the front door a curtain wall's, say): never "no egress door" (R318.2's none row,
    # a fail), but unread, saying why
    d = house()
    d["doors"] = [x for x in d["doors"] if x["id"] == "cd"]
    d["openings"] = [x for x in d["openings"] if x["id"] == "cd"]
    got = measure(d)
    assert got["parts"]["egress_door"] is None and got["parts"]["emergency_escape_opening"] is None
    doors = [p for p in got["problems"] if p.startswith("the doors weren't read: every one drawn is between two rooms")]
    opens = [p for p in got["problems"] if p.startswith("the openings weren't read: every one drawn is between two rooms")]
    assert doors and opens
    # set aside between two rooms only: its words never name a room not used for sleeping (review round 3: the
    # Building Code never reads the house's ticks, so it never sets a window aside for that)
    assert "not used for sleeping" not in doors[0] and "not used for sleeping" not in opens[0]
    # one door marked No beside it: the list is read, and holds no egress door (the architect's own No)
    d["doors"].append({"id": "x", "name": "Back door", **DOOR, "exit": False})
    assert measure(d)["parts"]["egress_door"] == []


def test_a_set_aside_is_listed_apart_never_as_an_opening_marked_but_not_checked():
    # not_checked is what the check shows as "marked as an escape opening but isn't checked: review it": a
    # blank mark set aside is never one (review round 1)
    got = measure(house())
    assert not [n for n in got["not_checked"] if n["id"] == "cd"]
    assert {(n["kind"], n["id"]) for n in got["set_aside"]} == {("emergency_escape_opening", "cd"), ("egress_door", "cd")}


@pytest.mark.parametrize("name", ["Deck", "Back Deck", "Front Porch", "Balcony", "Roof Terrace"])
def test_an_outdoor_name_counts_whatever_function_is_stated(name):
    # outdoors() reads the name only where no function is stated: a deck given Residential is still maybe outside
    d = house(closet_name=name)
    d["rooms"][-1]["function"] = "residential"
    assert measure(d)["parts"]["egress_door"] is None


def test_an_opening_set_aside_never_takes_a_door_that_is_the_same_object():
    # a host (or a YAML alias) giving one mapping as both the opening and the door: the door's own exit Yes is read
    d = window_house(NO_OTHER_SPACES)
    both = {"id": "kd", "name": "Kitchen door", "room": "k", **DOOR, "exit": True}
    d["openings"].append(both)
    d["doors"] = [both]
    got = measure(d)
    assert [p["id"] for p in got["parts"]["egress_door"]] == ["kd"]


# --- GOD-94: the Building Code's 1031.2 names basements and sleeping rooms only ------------------------------------

BASEMENT_ONLY = [c for c in NO_OTHER_SPACES if c["kind"] == "basement"]


def _building(claims):
    d = window_house(claims)
    found, _ = moot.none_of.read(d)
    return measure(d, moot_claims=found, moot_none_of=moot.NONE_OF_BUILDING)


def test_under_the_building_code_a_room_not_sleeping_needs_only_no_basement():
    """BCNYS 1031.2: "Basements and sleeping rooms below the fourth story above grade plane": no attic or loft, so the
    basement claim alone sets aside the blank mark of a window in a room marked not sleeping, with 1031.2's words."""
    got = _building(BASEMENT_ONLY)
    assert [p["id"] for p in got["parts"]["emergency_escape_opening"]] == ["w"]
    why = next(n["why"] for n in got["set_aside"] if n["id"] == "kw")
    assert "no basements" in why and "1031.2" in why and "attic" not in why


def test_the_house_code_still_needs_all_three():
    """R319.1 names habitable attics and sleeping lofts too: the basement claim alone leaves the window asked."""
    assert measure(window_house(BASEMENT_ONLY))["parts"]["emergency_escape_opening"] is None


@pytest.mark.parametrize("claims", [None, [dict(BASEMENT_ONLY[0], reading=True)],
                                    [c for c in NO_OTHER_SPACES if c["kind"] != "basement"]])
def test_under_the_building_code_no_stated_basement_claim_keeps_the_window_asked(claims):
    """No claim, Gordium's reading of one (a reading to confirm), or every claim but the basement's: a room marked not
    sleeping may be a basement, so its blank escape mark is asked."""
    assert _building(claims)["parts"]["emergency_escape_opening"] is None


def test_under_the_building_code_an_empty_list_of_spaces_never_sets_aside():
    """A scope naming no space is no proof: never moot on nothing claimed."""
    d = window_house(NO_OTHER_SPACES)
    assert measure(d, moot_claims={}, moot_none_of=())["parts"]["emergency_escape_opening"] is None
