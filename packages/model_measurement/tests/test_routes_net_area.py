"""A story's net floor area (GOD-129; 2025 BCNYS 202 FLOOR AREA, NET, read by 508.2.3): two bounds from the rooms'
own marks, never a guess. The least is none (no room's outline proves its area occupied), the most every area that
may be; a corridor, toilet or closet (by its use), an exit room, a vestibule or a room stated occupied by nobody is
left out of it. And the storage area stands for the story's accessory occupancies only where no other room may be
one. Worked by hand on a small story in feet (routes_layouts)."""

import sys
from pathlib import Path

import pytest

from model_measurement.routes import areas, measure
from model_measurement.routes.floor import read
from model_measurement.routes.stops import STOPS, Stop

sys.path.insert(0, str(Path(__file__).parent))           # the layouts beside this file (pytest's importlib mode)
from routes_layouts import description, door, rect, room  # noqa: E402

SF = 144.0


def _story():
    """0 to 60 by 0 to 20 ft: a living room L (0-20 x 0-20, 400 sf, Residential, one 1 x 1 ft column), a corridor C
    (20.5-40 x 0-20, 390 sf), a toilet T (40.5-50 x 0-10, 95 sf), a closet K (40.5-50 x 10.5-20, 85.5 sf), a lobby B
    (50.5-60 x 0-20, 190 sf, no function) and a door out of the corridor."""
    return description([room("L", rect(0, 0, 20, 20), use="other", function="residential", holes=[rect(5, 5, 6, 6)]),
                        room("C", rect(20.5, 0, 40, 20), use="corridor"),
                        room("T", rect(40.5, 0, 50, 10), use="toilet"),
                        room("K", rect(40.5, 10.5, 50, 20), use="closet"),
                        room("B", rect(50.5, 0, 60, 20), use="lobby")],
                       [door("a", (30, -0.25), (1, 0), ("C", "outside"), exit_id="A")])


def _net(desc, **kw):
    story = read(desc).stories["L1"]
    uses = {r["id"]: r.get("use") for r in desc["rooms"]}
    return [(x.answer, x.value / SF) for x in areas.net_floor_area(story, uses, **kw)]


def _outlined(desc):
    from test_routes_straight_areas import outlined
    return outlined(desc, rect(-0.5, -0.5, 60.5, 20.5), rect(0, 0, 60, 20))


LEAST = ("none_proved", 0.0)
MOST = "every_area_that_may_be_occupied"


def test_the_least_is_none_and_the_most_every_area_that_may_be_occupied():
    """Review round 1 (GOD-129, finding 1, confirmed by two skeptics): no room's outline proves its area occupied (a
    unit drawn as one room holds its bath and closets; a mechanical room may carry the unit's function), so the least
    is none. The most: the living room (400, its column counted) and the lobby (190); the corridor, toilet and closet
    are in neither; the 0.5 ft walls between rooms are taken in by the rooms' growth (the doors' 0.5 ft walls), so no
    floor is left in no room: 590 sf."""
    got = _net(_outlined(_story()))
    assert got[0] == LEAST and got[1] == (MOST, pytest.approx(590.0))


def test_a_room_of_any_function_or_use_is_in_the_most_only():
    """Whatever its function (a mechanical room marked Residential among them) or none: never in the least."""
    for change in ({"function": None}, {"use": "workroom", "function": "residential"}, {"function": "kitchenette"},
                   {"function": 7}):
        desc = _outlined(_story())
        desc["rooms"][0].update(change)
        assert _net(desc) == [LEAST, (MOST, pytest.approx(590.0))], change


def test_an_exit_a_vestibule_or_a_room_occupied_by_nobody_is_left_out_of_the_most():
    for change, kw in (({}, {"exits": {"L"}}), ({"use": "lobby", "function": "vestibule"}, {}),
                       ({"not_occupied": True}, {})):
        desc = _outlined(_story())
        desc["rooms"][0].update(change)
        assert _net(desc, **kw) == [LEAST, (MOST, pytest.approx(190.0))], change
    assert _net(_outlined(_story()), exits={"L"}, unsure={"L"})[1][1] == pytest.approx(590.0)   # can't be told


def test_floor_in_no_room_counts_in_the_most():
    """The lobby left out of the rooms: its floor is in no room, so it still counts in the most (590 sf, never
    less), within the walls' growth."""
    desc = _outlined(_story())
    desc["rooms"].pop(4)
    assert _net(desc)[1][1] == pytest.approx(590.0, abs=0.01)


def test_a_room_not_read_or_with_no_use_stops_it():
    desc = _outlined(_story())
    desc["rooms"][4]["use"] = None
    with pytest.raises(Stop) as e:
        _net(desc)
    assert e.value.reason == STOPS["area_no_use"].format(name="B")


def test_the_story_part_gives_the_two_readings_in_words():
    story = measure(_outlined(_story()))["parts"]["story"][0]
    assert [(r["named"]["net_area_rooms"], r["value"]) for r in story["readings"]["story_net_floor_area"]] == \
        [LEAST, (MOST, pytest.approx(590.0))]
    assert story["not_measured"]["story_net_floor_area"] == STOPS["net_area_bounds"].format(high="590.0")


# ---- the storage area is the story's accessory area only where no other room may be one (GOD-129) -------------------

def _only(desc, groups=("R-2",), unwalled=False, **kw):
    """The gate, the building stating no covered area without walls unless `unwalled` says otherwise."""
    story = read(desc).stories["L1"]
    uses = {r["id"]: r.get("use") for r in desc["rooms"]}
    areas.only_storage_accessory(story, uses, groups=list(groups) if groups is not None else None, unwalled=unwalled,
                                 **kw)


def _stop(desc, **kw):
    with pytest.raises(Stop) as e:
        _only(desc, **kw)
    return e.value.reason


def _covered():
    """_story with its lobby a corridor and its outline drawn: every room accounted for, the walls 6 in."""
    desc = _story()
    desc["rooms"][4]["use"] = "corridor"
    return _outlined(desc)


def test_a_group_r_building_whose_rooms_are_lived_in_or_unoccupied_has_storage_as_its_only_accessory_area():
    _only(_covered())                                                   # no Stop: the storage area stands


def test_a_room_of_another_function_or_none_may_be_an_accessory_occupancy():
    """An office in an apartment building (Group B in R-2), or an Other room with no function: the storage area
    isn't the story's accessory area (508.2.3 could pass on a story half of offices)."""
    for change in ({"function": "business"}, {"function": None}):
        desc = _covered()
        desc["rooms"][0].update(change)
        assert _stop(desc) == STOPS["area_accessory_maybe"].format(name="L", main="Residential"), change


@pytest.mark.parametrize("groups", [None, (), ("B",), ("A-2",), ("S-1",), ("M",), ("R-2", "B"), ("R-2", "S-2"),
                                    ("R-2", "E"), ("I-1",), (7,), ("R-1", "R-2"), ("R-2", "R-3"), ("R-2", "R-4")])
def test_any_other_group_mixed_groups_or_none_settle_no_main_occupancy(groups):
    """508.2's main occupancy is read only from Groups R (310.1), I-4 (308.5) and E (305.1, 305.2), one
    group stated: any other group, two or more groups (an R-1 part may be accessory to an R-2 building's, its rooms
    Residential too: #596's review round 2, confirmed by two skeptics), or none stated stays in review."""
    assert _stop(_covered(), groups=groups) == STOPS["area_main_occupancy_unknown"].format(name="L")


@pytest.mark.parametrize("groups, fn", [(("R-1",), "residential"), (("R-2", "R-2"), "residential"),
                                        (("I-4",), "day_care"), (("E",), "classroom"), (("E",), "day_care")])
def test_the_groups_read_settle_their_own_functions(groups, fn):
    desc = _covered()
    desc["rooms"][0]["function"] = fn
    _only(desc, groups=groups)


def test_a_room_holding_a_stair_is_no_exception():
    """Review round 1 (finding 2, confirmed by two skeptics): an open stair may stand in a lounge, so a room a flight
    stands in is judged by its function like any other; only an exit is left out, and only with no function that says
    otherwise (round 2: an exit marked a lounge disagrees, BCNYS 1023.1)."""
    desc = _covered()
    desc["rooms"][0]["function"] = "assembly_unconcentrated"
    assert _stop(desc) == STOPS["area_accessory_maybe"].format(name="L", main="Residential")
    assert _stop(desc, exits={"L"}) == STOPS["area_exit_function"].format(
        name="L", function="Assembly unconcentrated (tables and chairs)")
    desc["rooms"][0]["function"] = None
    _only(desc, exits={"L"})
    desc["rooms"][0]["function"] = "assembly_unconcentrated"
    assert _stop(desc, exits={"L"}, unsure={"L"}) == STOPS["area_accessory_maybe"].format(name="L", main="Residential")


def test_floor_inside_the_exterior_walls_in_no_room_may_be_an_unseen_accessory_occupancy():
    """The lobby left out of the rooms (an open area under the building, GOD-112's case): 9.5 x 20 = 190 sf less the
    thickest wall's reach (0.71 ft, the outlines' corner gap): over 4 sq ft, so the storage area isn't the story's."""
    desc = _covered()
    desc["rooms"].pop(4)
    got = _stop(desc)
    sf = float(got.split(" sq ft")[0].replace(",", ""))
    assert got == STOPS["area_not_covered"].format(name="Level 1", sf=f"{sf:,.1f}") and 170 < sf <= 190


def test_a_stated_use_wins_over_the_function():
    """Review round 2 (confirmed by two skeptics): a room used as a day care (Gordium: Use Day care) whose function
    says Residential is a day care: in a Group R building it may be an accessory occupancy (room_use.py: a stated
    use always wins); in a Group I-4 building it is the main occupancy."""
    desc = _covered()
    desc["rooms"][0].update(use="day_care", function="residential")
    # #596's review, F3: the reason names the cause, its Use Day care, never a missing function it has
    assert _stop(desc) == STOPS["area_day_care_not_main"].format(name="L", use="Gordium: Use Day care",
                                                                 main="Residential")
    assert "Use Day care" in _stop(desc) and "has no Gordium: Function" not in _stop(desc)
    # in a Group I-4 building, Day care beside Residential is two marks that disagree (a dwelling unit may be accessory
    # to it: round 4); with no function, or Day care's own, it is the main occupancy
    assert _stop(desc, groups=("I-4",)) == STOPS["area_use_function_contradict"].format(
        name="L", use="Day care", function="Residential")
    for fn in (None, "day_care"):
        desc["rooms"][0]["function"] = fn
        _only(desc, groups=("I-4",))


def test_a_vestibule_function_beside_another_use_is_no_vestibule():
    """Review round 2 (confirmed by two skeptics): floor.py reads a vestibule only with no use or Lobby; a room
    whose function says Vestibule but whose use is Day care, Other or Kitchen is judged as that use, in the
    accessory check and in the net area's most."""
    for use in ("day_care", "other", "kitchen"):
        desc = _covered()
        desc["rooms"][0].update(use=use, function="vestibule")
        key = "area_day_care_not_main" if use == "day_care" else "area_accessory_maybe"   # (F3: its cause)
        assert _stop(desc) == STOPS[key].format(name="L", use="Gordium: Use Day care", main="Residential"), use
        assert _net(desc)[1][1] == pytest.approx(400.0), use    # in the most (the lobby made a corridor)
    desc = _covered()
    desc["rooms"][0].update(use="lobby", function="vestibule")      # a vestibule as the floor reads one
    _only(desc)


@pytest.mark.parametrize("use, fn", [("corridor", "assembly_standing"), ("toilet", "business"), ("closet", "mercantile"),
                                     ("accessory_storage", "classroom"), ("corridor", "parking_garage"),
                                     ("toilet", "mall"), ("closet", "warehouse"), ("corridor", "library_stack"),
                                     ("corridor", "kitchenette"), ("corridor", "storage_stock_shipping"),
                                     ("corridor", "accessory_storage_mechanical"),
                                     ("toilet", "accessory_storage_mechanical"), ("closet", "storage_stock_shipping")])
def test_a_function_of_people_beside_a_use_of_none_holds_the_row(use, fn):
    """Orchestrator, 2026-12-21 (never a false pass): a room whose use says no occupancy (corridor, toilet, closet,
    storage) but whose function is one people occupy, outside the main occupancy, holds the storage area: which is
    right decides 508.2.3, so a person checks, the reason naming both."""
    from model_measurement.routes import room_use
    desc = _covered()
    desc["rooms"][1].update(use=use, function=fn)
    assert _stop(desc) == STOPS["area_use_function_contradict"].format(
        name="C", use=room_use.USE_WORDS[use], function=room_use.function_words(fn))
    desc["rooms"][1]["function"] = "residential"            # the main occupancy's own function: no contradiction
    _only(desc)


def test_use_other_beside_storage_or_mechanical_may_be_storage_for_508_2_3():
    """Orchestrator, 2026-12-21: Use Other beside Accessory storage or mechanical equipment room may be a storeroom
    (the Dec 2 mechanical reading is the exit routes' alone): the storage area waits on a person; Use Workroom says a
    mechanical room and lets it stand."""
    from model_measurement.routes import room_use
    desc = _covered()
    desc["rooms"][0].update(use="other", function=room_use.MECHANICAL)
    assert _stop(desc) == STOPS["area_mechanical_maybe_storage"].format(name="L")
    desc["rooms"][0]["use"] = room_use.MECHANICAL_USE
    _only(desc)


@pytest.mark.parametrize("use, fn", [("accessory_storage", "storage_stock_shipping"),
                                     ("accessory_storage", "accessory_storage_mechanical"), ("corridor", "vestibule"),
                                     ("corridor", "porch"), ("toilet", "")])
def test_a_function_that_agrees_with_a_use_of_none_lets_it_stand(use, fn):
    """A storeroom's function beside a storage use, a vestibule's, an outdoor word (read by outdoor.py) or a blank says
    nothing else: the storage area stands."""
    desc = _covered()
    desc["rooms"][1].update(use=use, function=fn)
    _only(desc)


@pytest.mark.parametrize("fn", [["assembly_standing"], 5, {"a": 1}, True])
def test_a_function_that_isnt_a_word_beside_a_use_of_none_holds_the_row(fn):
    """Round 5: a stated function that isn't text reads as none of the list's words (floor.function_of), never as no
    function: it holds the row as a contradiction would."""
    desc = _covered()
    desc["rooms"][1].update(use="corridor", function=fn)
    assert _stop(desc).startswith("the room C is marked Gordium: Use Corridor but Gordium: Function ")


def test_an_unknown_main_occupancy_is_said_first():
    """Round 5: with no group stated, a corridor marked Residential stops for the unknown main occupancy, never a
    contradiction that may not be one."""
    desc = _covered()
    desc["rooms"][1].update(use="corridor", function="residential")
    assert _stop(desc, groups=None) == STOPS["area_main_occupancy_unknown"].format(name="C")


@pytest.mark.parametrize("fn", ["storage_stock_shipping", "parking_garage", "warehouse", "business",
                                "accessory_storage_mechanical"])
@pytest.mark.parametrize("use", ["other", "kitchen", "lobby"])
def test_not_occupied_beside_a_function_of_a_used_room_holds_the_row(use, fn):
    """#596's review, F1 (a false pass, confirmed by two skeptics): a room marked Not occupied was left out before its
    function was read, so a storeroom, a warehouse or a parking garage marked so let 508.2.3 pass on 0 sf of accessory
    occupancies. Not occupied says nobody visits it, not even for storage (interior_description_format.md), and is
    read for NFPA's travel and common path alone (decision 1b): beside such a function the marks disagree and a
    person checks, the reason naming both."""
    from model_measurement.routes import room_use
    desc = _covered()
    desc["rooms"][0].update(use=use, function=fn, not_occupied=True)
    got = _stop(desc)
    if fn == room_use.MECHANICAL and use == "other":     # said first as what it may be: a storeroom
        assert got == STOPS["area_mechanical_maybe_storage"].format(name="L")
    elif use != "other":                                 # the use of a used room disagrees first (round 1)
        assert got == STOPS["area_not_occupied_use"].format(name="L", use="Gordium: Use " + room_use.USE_WORDS[use])
    else:
        assert got == STOPS["area_not_occupied_function"].format(name="L", function=room_use.function_words(fn)), (use, fn)


@pytest.mark.parametrize("fn", [None, "residential", "vestibule", "porch"])
def test_not_occupied_with_no_function_or_one_that_agrees_lets_it_stand(fn):
    """A shaft or an abandoned space marked Not occupied with no function, or one of the main occupancy, a vestibule's
    or an outdoor word, says nothing else: the storage area stands. Unmarked, the same room with no function holds the
    row (it may be an accessory occupancy)."""
    desc = _covered()
    desc["rooms"][0].update(use="other", function=fn, not_occupied=True)
    _only(desc)
    if fn is None:
        desc["rooms"][0]["not_occupied"] = False
        assert _stop(desc) == STOPS["area_accessory_maybe"].format(name="L", main="Residential")


@pytest.mark.parametrize("unwalled", [None, True, "no", 0])
def test_covered_areas_without_walls_not_stated_no_hold_the_row(unwalled):
    """#596's review, F2 (a false pass, confirmed by two skeptics): a carport or parking under the floor above with no
    wall on its open side lies outside the story's outline (the add-in's ring Room), in no room and out of the coverage
    check, and may be an accessory occupancy (508.2). The storage area stands only where the building states
    Gordium: Covered areas without walls No (false); left out, Yes, or anything but false holds it."""
    assert _stop(_covered(), unwalled=unwalled) == STOPS["area_unwalled_covered"].format(name="Level 1")
    _only(_covered(), unwalled=False)


def test_the_story_part_reads_covered_areas_without_walls_from_the_building():
    """Through measure(): the building's own `unwalled_covered_areas` reaches the gate."""
    desc = _covered()
    desc["building"] = {"occupancy_groups": ["R-2"]}
    story = measure(desc)["parts"]["story"][0]
    assert story["not_measured"]["story_accessory_area"] == STOPS["area_unwalled_covered"].format(name="Level 1")
    desc["building"]["unwalled_covered_areas"] = False
    story = measure(desc)["parts"]["story"][0]
    assert story["not_measured"]["story_accessory_area"] != STOPS["area_unwalled_covered"].format(name="Level 1")
    assert [r["value"] for r in story["readings"]["story_accessory_area"]] == [0.0, 0.0]


@pytest.mark.parametrize("use", ["kitchen", "workroom", "lobby"])
def test_not_occupied_beside_a_use_of_a_used_room_holds_the_row(use):
    """#596's review round 1 (a false pass, confirmed by two skeptics): Not occupied with no function let a room of
    Use Kitchen, Workroom (a mechanical room, visited for maintenance) or Lobby through, so 508.2.3 could pass; without
    the mark the same room holds the row. The marks disagree: a person checks, the reason naming both."""
    from model_measurement.routes import room_use
    desc = _covered()
    desc["rooms"][0].update(use=use, function=None, not_occupied=True)
    assert _stop(desc) == STOPS["area_not_occupied_use"].format(name="L", use="Gordium: Use " + room_use.USE_WORDS[use])
    desc["rooms"][0]["not_occupied"] = False
    assert _stop(desc) == STOPS["area_accessory_maybe"].format(name="L", main="Residential")


def test_an_area_resting_on_the_not_occupied_mark_says_so():
    """#596's review round 1 (principle 5, confirmed by two skeptics): a room of Use Other marked Not occupied, no
    function, is taken as no accessory occupancy and left out of the net area's most: both figures say so beside them
    (architect_stated, decision 1b's words), as NFPA's travel does; with no room so marked, neither says anything."""
    from model_measurement.routes import LEFT_OUT_WORDS
    desc = _covered()
    desc["building"] = {"occupancy_groups": ["R-2"], "unwalled_covered_areas": False}
    story = measure(desc)["parts"]["story"][0]
    assert not {"story_accessory_area", "story_net_floor_area"} & set(story.get("architect_stated") or {})
    desc["rooms"][0].update(use="other", function=None, not_occupied=True)
    story = measure(desc)["parts"]["story"][0]
    words = LEFT_OUT_WORDS.format(n=1, s="", names="L")
    assert [r["value"] for r in story["readings"]["story_accessory_area"]] == [0.0, 0.0]
    assert story["architect_stated"]["story_accessory_area"] == words
    assert story["architect_stated"]["story_net_floor_area"] == words


@pytest.mark.parametrize("fn", ["storage_stock_shipping", "mercantile", "business", 5])
def test_an_exit_whose_function_says_it_is_used_holds_the_row(fn):
    """#596's review round 2 (a false pass, confirmed by two skeptics): an exit room was left out before its function
    was read, so a stair enclosure marked Storage, stock or shipping area (or Mercantile) let 508.2.3 pass on 0 sf. An
    exit is used for nothing but egress (BCNYS 1023.1, 1024.1): such a function disagrees, and a person checks. With
    no function, the main occupancy's, or a vestibule's, it stands as before."""
    from model_measurement.routes import room_use
    desc = _covered()
    desc["rooms"][0].update(use="other", function=fn)
    want = room_use.function_words(fn)
    assert _stop(desc, exits={"L"}) == STOPS["area_exit_function"].format(name="L", function=want)
    assert _stop(desc, exits={"L"}, groups=None) == STOPS["area_main_occupancy_unknown"].format(name="L")
    for agrees in (None, "residential", "vestibule"):
        desc["rooms"][0]["function"] = agrees
        _only(desc, exits={"L"})


def test_a_storage_room_marked_not_occupied_holds_the_row():
    """#596's review round 2 (confirmed by two skeptics): Use Accessory storage beside Not occupied ("not a room
    visited for storage") was counted in the storage area while the net area left it out, a fail on marks that
    disagree. A person checks."""
    desc = _covered()
    desc["rooms"][0].update(use="accessory_storage", function=None, not_occupied=True)
    assert _stop(desc) == STOPS["area_not_occupied_use"].format(name="L", use="Gordium: Use Accessory storage")
    desc["rooms"][0]["not_occupied"] = False
    _only(desc)                                          # counted as storage, as stated


@pytest.mark.parametrize("use", ["day_care", "kitchen", "workroom", "lobby"])
def test_an_exit_whose_use_says_it_is_used_holds_the_row(use):
    """#596's review round 3 (a false pass, confirmed by two skeptics): an exit with no function but Use Day care,
    Kitchen, Workroom or Lobby was left out before its use was read, so 508.2.3 passed on 0 sf. A stated use wins over
    the function (room_use.py), and an exit is used for nothing but egress (1023.1, 1024.1): a person checks. Use
    Other or Corridor on an exit, or Lobby with Function Vestibule, stands."""
    from model_measurement.routes import room_use
    desc = _covered()
    desc["rooms"][0].update(use=use, function=None)
    assert _stop(desc, exits={"L"}) == STOPS["area_exit_use"].format(name="L", use="Gordium: Use " + room_use.USE_WORDS[use])
    assert "1024.1" in STOPS["area_exit_use"] and "1024.1" in STOPS["area_exit_function"]
    for agrees, fn in (("other", None), ("corridor", None), ("lobby", "vestibule")):
        desc["rooms"][0].update(use=agrees, function=fn)
        _only(desc, exits={"L"})


@pytest.mark.parametrize("groups", [("I-4",), ("E",)])
@pytest.mark.parametrize("fn", ["storage_stock_shipping", "parking_garage", "warehouse", "commercial_kitchen",
                                "business", "residential", 7])
def test_a_day_care_use_beside_another_occupancys_function_holds_the_row(groups, fn):
    """#596's review round 4 (a false pass, confirmed by two skeptics): in a Group I-4 or E building, Use Day care was
    taken as the main occupancy whatever its function, so a room also marked a storeroom, a parking garage or a kitchen
    let 508.2.3 pass on 0 sf. The two marks disagree, as for every other use: a person checks."""
    from model_measurement.routes import room_use
    desc = _covered()
    desc["rooms"][0].update(use="day_care", function=fn)
    want = room_use.function_words(fn)
    assert _stop(desc, groups=groups) == STOPS["area_use_function_contradict"].format(
        name="L", use="Day care", function=want)


def test_the_main_occupancy_is_named_in_the_marks_own_words():
    """Round 4 (wording, confirmed): the reasons name the main occupancy's functions as Gordium: Function says them."""
    desc = _covered()
    desc["rooms"][0]["function"] = "business"
    assert "(Classroom or Day care or Shop or vocational room)" in _stop(desc, groups=("E",))
    assert "(Residential)" in _stop(desc)


@pytest.mark.parametrize("fn", ["classroom", "vocational_shop", "day_care", "vestibule", "porch", None])
def test_a_day_care_use_beside_a_function_of_the_main_occupancy_stands(fn):
    """#596's review round 5 (confirmed by two skeptics): in a Group E building Use Day care beside Function Classroom
    or Shop or vocational room stopped for nothing: both are E's own occupancy, so neither mark makes the room an
    accessory one. In a Group I-4 building (its main Day care alone) Residential or Classroom still disagrees."""
    desc = _covered()
    desc["rooms"][0].update(use="day_care", function=fn)
    _only(desc, groups=("E",))
    for other in ("residential", "classroom"):
        desc["rooms"][0]["function"] = other
        assert _stop(desc, groups=("I-4",)).startswith("the room L is marked Gordium: Use Day care but Gordium: "
                                                       "Function ")


def test_a_use_read_from_the_function_is_named_by_its_function():
    """#596's review round 5 (confirmed by two skeptics): a room with no Gordium: Use whose use was read from its
    Function was said to be marked "Gordium: Use Accessory storage", a mark the architect never set. The reason names
    the Function and the use read from it; a stated use is still named as the mark."""
    desc = _covered()
    desc["rooms"][0].update(use="accessory_storage", function="storage_stock_shipping", not_occupied=True)
    got = _stop(desc, read={"L"})
    assert got == STOPS["area_not_occupied_use"].format(
        name="L", use="Gordium: Function Storage, stock or shipping area, read as Use Accessory storage")
    assert "Gordium: Use Accessory storage" not in got
    assert _stop(desc) == STOPS["area_not_occupied_use"].format(name="L", use="Gordium: Use Accessory storage")
    desc["rooms"][0].update(use="day_care", function="day_care", not_occupied=False)
    assert _stop(desc, exits={"L"}, read={"L"}) == STOPS["area_exit_use"].format(
        name="L", use="Gordium: Function Day care, read as Use Day care")


def test_the_story_part_names_the_function_a_use_was_read_from():
    """The same end to end: the story part passes which uses were read (routes/__init__.py)."""
    desc = _covered()
    desc["building"] = {"occupancy_groups": ["R-2"], "unwalled_covered_areas": False}
    desc["rooms"][0].update(use=None, function="storage_stock_shipping", not_occupied=True)
    story = measure(desc)["parts"]["story"][0]
    why = story["not_measured"]["story_accessory_area"]
    assert "Gordium: Function Storage, stock or shipping area, read as Use Accessory storage" in why, why


def test_the_storage_area_says_it_rests_on_the_mark_only_where_the_mark_changes_it():
    """#596's review round 5 (confirmed by two skeptics): a mechanical room stated Workroom (Function Accessory storage
    or mechanical equipment room) is no storage whatever its Not occupied mark, so the storage area doesn't rest on the
    mark and never says so; the net area's most, which leaves the room out on the mark, still does."""
    from model_measurement.routes import LEFT_OUT_WORDS
    desc = _covered()
    desc["building"] = {"occupancy_groups": ["R-2"], "unwalled_covered_areas": False}
    desc["rooms"][0].update(use="workroom", function="accessory_storage_mechanical", not_occupied=True)
    story = measure(desc)["parts"]["story"][0]
    assert "story_accessory_area" in story["readings"]
    assert "story_accessory_area" not in (story.get("architect_stated") or {})
    assert story["architect_stated"]["story_net_floor_area"] == LEFT_OUT_WORDS.format(n=1, s="", names="L")


@pytest.mark.parametrize("fn, words", [("warehouse", "Warehouse"), ("parking_garage", "Parking garage"),
                                       ("mall", "Mall building (covered or open)"),
                                       ("library_stack", "Library stack area"), ("kitchenette", '"kitchenette"')])
def test_the_reasons_name_every_function_in_the_marks_own_words(fn, words):
    """#596's review round 5 (confirmed by two skeptics): a function no use is read from was said as its lower-case
    id ("parking garage"), not Gordium: Function's words; a word the mark doesn't take is quoted as given."""
    desc = _covered()
    desc["rooms"][0].update(use="other", function=fn, not_occupied=True)
    assert _stop(desc) == STOPS["area_not_occupied_function"].format(name="L", function=words)
    desc["rooms"][0]["not_occupied"] = False
    assert _stop(desc, exits={"L"}) == STOPS["area_exit_function"].format(name="L", function=words)


def test_a_day_care_use_read_from_the_function_is_named_by_its_function():
    """#596's review round 6 (confirmed by two skeptics): area_day_care_not_main still said "marked Gordium: Use Day
    care" where the use was read from Function Day care: it names the Function and the use read from it."""
    desc = _covered()
    desc["rooms"][0].update(use="day_care", function="day_care")
    assert _stop(desc, read={"L"}) == STOPS["area_day_care_not_main"].format(
        name="L", use="Gordium: Function Day care, read as Use Day care", main="Residential")


@pytest.mark.parametrize("groups", [("R-2",), ("E",), ("I-4",), None])
@pytest.mark.parametrize("place", ["room", "not_occupied", "exit"])
def test_no_reason_names_a_gordium_use_the_architect_never_set(groups, place):
    """#596's review round 6 (the sweep): for every function a use is read from, in every building the gate reads and
    wherever the room stands, any reason it gives names the Function the use was read from, never "Gordium: Use"
    as a mark (the reasons that can't be reached by a read use included, so a new one can't slip in)."""
    import re
    from model_measurement.routes import room_use
    for fn, use in room_use.READ_AS.items():
        desc = _covered()
        desc["rooms"][0].update(use=use, function=fn, not_occupied=place == "not_occupied")
        try:
            _only(desc, groups=groups, read={"L"}, exits={"L"} if place == "exit" else set())
        except Stop as e:
            assert not re.search(r"(marked|but) Gordium: Use", e.reason), (fn, e.reason)


def test_a_not_occupied_room_of_the_main_occupancy_doesnt_rest_on_the_mark():
    """#596's review round 6 (confirmed by two skeptics): a room of Use Other and Function Residential in a Group R
    building stands with or without Not occupied, so the storage area doesn't say it rests on the mark; the net
    area's most, which leaves the room out on the mark, still does."""
    from model_measurement.routes import LEFT_OUT_WORDS
    desc = _covered()
    desc["building"] = {"occupancy_groups": ["R-2"], "unwalled_covered_areas": False}
    desc["rooms"][0].update(use="other", function="residential", not_occupied=True)
    story = measure(desc)["parts"]["story"][0]
    assert "story_accessory_area" in story["readings"]
    assert "story_accessory_area" not in (story.get("architect_stated") or {})
    assert story["architect_stated"]["story_net_floor_area"] == LEFT_OUT_WORDS.format(n=1, s="", names="L")


@pytest.mark.parametrize("groups", [("R-2", "B"), None])
@pytest.mark.parametrize("fn", ["residential", "storage_stock_shipping"])
def test_not_occupied_beside_a_function_says_the_main_occupancy_unknown_first(groups, fn):
    """#596's review round 7 (confirmed by two skeptics): every other branch says first that the groups don't settle
    the main occupancy (round 5); under Not occupied, Use Other with a function said "the two marks disagree"
    instead, even beside Residential, which a Group R building would take as its own."""
    desc = _covered()
    desc["rooms"][0].update(use="other", function=fn, not_occupied=True)
    assert _stop(desc, groups=groups) == STOPS["area_main_occupancy_unknown"].format(name="L")
    desc["rooms"][0]["function"] = None                     # no function: the mark alone, the groups never asked
    _only(desc, groups=groups)


def test_a_storeroom_marked_not_occupied_is_named_beside_the_net_area():
    """#596's review round 8 (traceability, confirmed by two skeptics): the net area's most left out every room
    marked Not occupied, a storeroom included, but the words beside it named only the others: a storeroom so marked
    shrank the figure unnamed. One list (areas.net_left_on_mark) now does both."""
    from model_measurement.routes import LEFT_OUT_WORDS
    desc = _covered()
    desc["building"] = {"occupancy_groups": ["R-2"], "unwalled_covered_areas": False}
    desc["rooms"][0].update(use="accessory_storage", function=None, not_occupied=True)
    story = measure(desc)["parts"]["story"][0]
    assert story["architect_stated"]["story_net_floor_area"] == LEFT_OUT_WORDS.format(n=1, s="", names="L")


def test_the_net_area_leaves_out_exactly_the_rooms_it_names():
    """The same list both ways: every room left out on the mark is named, and none named is counted."""
    for use, kw in (("accessory_storage", {}), ("other", {}), ("kitchen", {}), ("corridor", {}), ("other",
                                                                                                    {"exits": {"L"}})):
        desc = _covered()
        desc["rooms"][0].update(use=use, function=None, not_occupied=True)
        story = read(desc).stories["L1"]
        uses = {r["id"]: r.get("use") for r in desc["rooms"]}
        left = areas.net_left_on_mark(story, uses, **kw)
        most = areas.net_floor_area(story, uses, **kw)[1].value
        desc["rooms"][0]["not_occupied"] = False
        unmarked = areas.net_floor_area(read(desc).stories["L1"], uses, **kw)[1].value
        assert (left == ["L"]) == (unmarked - most > 1.0), (use, kw, left)
