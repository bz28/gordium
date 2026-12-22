"""A story's net floor area (GOD-129; 2025 BCNYS 202 FLOOR AREA, NET, read by 508.2.3): two bounds from the rooms'
own marks, never a guess. The least counts only the rooms surely occupied, the most every room that may be; a
corridor, toilet or closet (by its use), an exit room, a stair's room or a room stated occupied by nobody is in
neither. Worked by hand on a small story in feet (routes_layouts)."""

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
    uses = {rid: r.get("use") for r in desc["rooms"] for rid in [r["id"]]}
    return [(x.answer, x.value / SF) for x in areas.net_floor_area(story, uses, **kw)]


def test_the_least_is_the_rooms_surely_occupied_and_the_most_adds_those_that_may_be():
    """Least: the living room alone, its column out: 400 - 1 = 399 sf. Most: the living room with its column (400) and
    the lobby (190, a way through that may or may not be occupied area): 590 sf. The corridor, toilet and closet are
    in neither (202 names them)."""
    assert _net(_story(), stair_rooms=set()) == [("rooms_surely_occupied", pytest.approx(399.0)),
                                                 ("rooms_that_may_be_occupied", pytest.approx(590.0))]


def test_a_room_with_no_function_storage_or_an_unknown_word_is_only_in_the_most():
    """Gordium: Function not set, storage, a mechanical room, or a word Table 1004.5 doesn't have: in the most only,
    never in the least (each may be a stairway, a mechanical room or a store)."""
    for fn in (None, "accessory_storage_mechanical", "storage_stock_shipping", "warehouse", "kitchenette", 7):
        desc = _story()
        desc["rooms"][0]["function"] = fn
        assert _net(desc, stair_rooms=set()) == [("rooms_surely_occupied", 0.0),
                                                 ("rooms_that_may_be_occupied", pytest.approx(590.0))], fn


def test_an_exit_a_stair_room_a_vestibule_or_a_room_occupied_by_nobody_is_in_neither():
    for change, kw in (({}, {"exits": {"L"}}), ({}, {"stair_rooms": {"L"}}), ({"function": "vestibule"}, {}),
                       ({"not_occupied": True}, {})):
        desc = _story()
        desc["rooms"][0].update(change)
        kw = {"stair_rooms": set(), **kw}
        assert _net(desc, **kw) == [("rooms_surely_occupied", 0.0),
                                    ("rooms_that_may_be_occupied", pytest.approx(190.0))], (change, kw)


def test_where_the_stairs_rooms_or_a_rooms_being_an_exit_arent_known_nothing_is_surely_occupied():
    """A stair that may stand anywhere (not placed): any room may be a stairway, so the least is nothing; a room whose
    being an exit can't be told: out of the least only."""
    assert _net(_story(), stair_rooms=None)[0] == ("rooms_surely_occupied", 0.0)
    assert _net(_story(), stair_rooms=set(), unsure={"L"}) == [("rooms_surely_occupied", 0.0),
                                                               ("rooms_that_may_be_occupied", pytest.approx(590.0))]


def test_a_room_not_read_or_with_no_use_stops_it():
    desc = _story()
    desc["rooms"][4]["use"] = None
    with pytest.raises(Stop) as e:
        _net(desc, stair_rooms=set())
    assert e.value.reason == STOPS["area_no_use"].format(name="B")


def test_the_story_part_gives_two_readings_said_in_words_and_one_value_where_they_agree():
    """Through measure(): the story part carries the two bounds as readings (the stairs list given empty and no other
    way between stories, so no room may be a stairway), with the words a person reads; with the lobby made a corridor
    they agree and it is one measured value."""
    desc = _story()
    desc.update(stairs=[], ramps=[], alternating_tread_devices=[], ships_ladders=[])
    story = measure(desc)["parts"]["story"][0]
    assert [(r["named"]["net_area_rooms"], r["value"]) for r in story["readings"]["story_net_floor_area"]] == \
        [("rooms_surely_occupied", pytest.approx(399.0)), ("rooms_that_may_be_occupied", pytest.approx(590.0))]
    assert story["not_measured"]["story_net_floor_area"] == STOPS["net_area_bounds"].format(low="399.0", high="590.0")
    desc["rooms"][4]["use"] = "corridor"
    desc["rooms"][0]["holes"] = []
    story = measure(desc)["parts"]["story"][0]
    assert story["measures"]["story_net_floor_area"] == pytest.approx(400.0)
    assert "story_net_floor_area" not in story["not_measured"]


# ---- the storage area is the story's accessory area only where no other room may be one (GOD-129) -------------------

def _only(desc, groups=("R-2",), **kw):
    story = read(desc).stories["L1"]
    uses = {r["id"]: r.get("use") for r in desc["rooms"]}
    areas.only_storage_accessory(story, uses, groups=list(groups) if groups is not None else None,
                                 **{"stair_rooms": set(), **kw})


def _stop(desc, **kw):
    with pytest.raises(Stop) as e:
        _only(desc, **kw)
    return e.value.reason


def _covered():
    """_story with its lobby a corridor and its outline drawn: every room accounted for, the walls 6 in."""
    from test_routes_straight_areas import outlined
    desc = _story()
    desc["rooms"][4]["use"] = "corridor"
    return outlined(desc, rect(-0.5, -0.5, 60.5, 20.5), rect(0, 0, 60, 20))


def test_a_group_r_building_whose_rooms_are_lived_in_or_unoccupied_has_storage_as_its_only_accessory_area():
    _only(_covered())                                                   # no Stop: the storage area stands


def test_a_room_of_another_function_or_none_may_be_an_accessory_occupancy():
    """An office in an apartment building (Group B in R-2), or an Other room with no function: the storage area
    isn't the story's accessory area (508.2.3 could pass on a story half of offices)."""
    for change in ({"function": "business"}, {"function": None}):
        desc = _covered()
        desc["rooms"][0].update(change)
        assert _stop(desc) == STOPS["area_accessory_maybe"].format(name="L", main="residential"), change


def test_the_main_occupancy_comes_from_the_stated_groups_alone():
    """No group stated, a group the table doesn't read, or two groups: which is main isn't settled."""
    for groups in (None, (), ("B",), ("R-2", "B"), (7,)):
        assert _stop(_covered(), groups=groups) == STOPS["area_main_occupancy_unknown"].format(name="L"), groups


def test_a_room_that_may_be_a_stair_is_settled_only_where_the_stairs_rooms_are_known():
    desc = _covered()
    desc["rooms"][0]["function"] = None
    _only(desc, stair_rooms={"L"})                                      # a stair's room: no occupancy
    assert _stop(desc, stair_rooms=None) == STOPS["area_accessory_maybe"].format(name="L", main="residential")
    assert _stop(desc, stair_rooms={"L"}, unsure={"L"}) == STOPS["area_accessory_maybe"].format(name="L",
                                                                                              main="residential")


def test_floor_inside_the_exterior_walls_in_no_room_may_be_an_unseen_accessory_occupancy():
    """The lobby left out of the rooms (an open area under the building, GOD-112's case): 9.5 x 20 = 190 sf less the
    thickest wall's reach (0.71 ft, the outlines' corner gap): over 4 sq ft, so the storage area isn't the story's."""
    desc = _covered()
    desc["rooms"].pop(4)
    got = _stop(desc)
    sf = float(got.split(" sq ft")[0].replace(",", ""))
    assert got == STOPS["area_not_covered"].format(name="Level 1", sf=f"{sf:,.1f}") and 170 < sf <= 190
