"""Floor on no slab is never walked as floor (floor.py's `floor_unconfirmed`): the Revit reader sends each room's parts
with no slab top found under its floor (an opening, or a floor not read). Any of it left where a route may walk (less
the room's holes and obstructions, slivers under 1/16 in dropped) stops the story's routes: every route figure of the
story needs review, the rooms named. Measuring again with it taken out isn't enough (review round 1): any part of it
may be floor and the rest an opening, and the farthest route isn't bounded by the two ends."""

import copy
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))           # the layouts beside this file (pytest's importlib mode)
from routes_layouts import column_room, description, door, l_corridor, rect, room, table_room  # noqa: E402

from model_measurement.routes import measure  # noqa: E402
from model_measurement.routes.floor import SAME, read  # noqa: E402

TRAVEL = ("egress_travel_distance", "common_path_of_travel")
WORDS = "no slab top was found under part of the floor of c"


def _with(desc, *patches, rid=None):
    r = next(x for x in desc["rooms"] if rid in (None, x["id"]))
    r["floor_unconfirmed"] = [[list(p) for p in x] for x in patches]
    return desc


def _story(desc, level="L1"):
    return next(p for p in measure(desc)["parts"]["story"] if p["id"] == level)


def test_floor_on_no_slab_where_a_route_may_walk_leaves_every_route_figure_of_its_story():
    base = _story(l_corridor())
    assert all(m in base["measures"] for m in TRAVEL)
    # an opening across the corridor's north leg, and a foot square in the corner by the exit, which no figure seems
    # to use: either may be floor, or part of it, so neither is ever walked
    for patch in (rect(34, 10, 40, 12), rect(0, 0, 1, 1)):
        d = _with(l_corridor(), patch)
        sp = _story(d)
        for m in TRAVEL:
            assert m not in sp["measures"] and WORDS in sp["not_measured"][m]
        corridor = measure(d)["parts"]["corridor"][0]
        assert "corridor_width" not in corridor["measures"] and WORDS in corridor["not_measured"]["corridor_width"]


def test_part_of_it_floor_is_never_the_figure_of_all_or_none_of_it():
    # review round 1: a room f with exit B behind its north door and a corridor c to exit A south; its strip by the
    # north door an opening, the floor south of it not read. With all of it or none of it walked, the farthest route
    # is the same either way; with the opening alone taken out (what is drawn), longer. Nothing is given
    d = description([room("c", rect(0, 0, 10, 6)), room("f", rect(0, 6.5, 10, 56.5), use="day_care"),
                     room("c2", rect(0, 57, 10, 63)), room("g", rect(10.5, 0, 20.5, 38), use="day_care")],
                    [door("x", (-0.25, 3), (0, 1), ("c", "outside"), exit_id="A"),
                     door("fs", (5, 6.25), (1, 0), ("c", "f")), door("fn", (5, 56.75), (1, 0), ("f", "c2")),
                     door("y", (10.25, 60), (0, 1), ("c2", "outside"), exit_id="B"),
                     door("gd", (10.25, 3), (0, 1), ("c", "g"))])
    sp = _story(_with(d, rect(0, 54.5, 10, 56.5), rect(0, 22, 10, 54.5), rid="f"))
    assert all(m not in sp["measures"] and "the floor of f" in sp["not_measured"][m] for m in TRAVEL)


def test_no_sleeping_room_reaches_two_exits_over_it():
    # review round 1, P0: each sleeping room's exits reached (more) set 1031.2's escape opening aside: worked out over
    # the floor, so never over floor on no slab
    d = description([room("c", rect(0, -6.5, 40, -0.5)), room("b", rect(10, 0, 20, 10), use=None, sleeping=True)],
                    [door("x", (-0.25, -3.5), (0, 1), ("c", "outside"), exit_id="A"),
                     door("y", (40.25, -3.5), (0, 1), ("c", "outside"), exit_id="B"),
                     door("bd", (15, -0.25), (1, 0), ("b", "c"))])
    plain = next(p for p in measure(copy.deepcopy(d))["parts"]["space"] if p["id"] == "b")
    got = next(p for p in measure(_with(d, rect(16.5, -6.5, 19, -0.5), rid="c"))["parts"]["space"] if p["id"] == "b")
    assert "exits_reached" in plain["more"]
    assert "exits_reached" not in got["more"]


def test_slivers_and_floor_already_cut_are_no_floor_on_no_slab():
    def unconfirmed(desc):
        return next(iter(read(desc).stories["L1"].rooms.values())).unconfirmed
    # a sliver 1/32 in wide along a wall (a slab's edge a hair off the room's boundary)
    assert unconfirmed(_with(l_corridor(), rect(10, 0, 20, SAME / 2 / 12))) is None
    # a column's own footprint (a hole in the room), and a table's (an obstruction): no route walks there already
    assert unconfirmed(_with(column_room(), rect(13, 3, 17, 7))) is None
    assert unconfirmed(_with(table_room(), rect(7, 8.5, 13, 11.5))) is None
    # half under the table: the other half is on no slab
    got = unconfirmed(_with(table_room(), rect(4, 8.5, 10, 11.5)))
    assert abs(got.area - 3 * 3 * 144) < 1e-6
    assert unconfirmed(l_corridor()) is None
    # what's cut already leaves the story measured
    assert all(m in _story(_with(column_room(), rect(13, 3, 17, 7)))["measures"] for m in TRAVEL)


def test_only_its_own_story_stops():
    d = l_corridor()
    d["levels"].append({"id": "L2", "name": "Level 2", "elevation": 10})
    up = copy.deepcopy(d["rooms"][0])
    up.update(id="c2", name="c2", level="L2", floor_elevation=10)
    down = copy.deepcopy(d["doors"][0])
    down.update(id="x2", name="x2", level="L2", sides=["c2", "outside"], exit_id="B")
    d["rooms"].append(up)
    d["doors"].append(down)
    _with(d, rect(34, 10, 40, 12), rid="c2")
    assert all(m in _story(copy.deepcopy(d), "L1")["measures"] for m in TRAVEL)
    sp2 = _story(d, "L2")
    assert all("no slab top was found under part of the floor of c2" in sp2["not_measured"][m] for m in TRAVEL)


def test_the_key_left_out_leaves_the_story_not_measured():
    d = l_corridor()
    del d["rooms"][0]["floor_unconfirmed"]
    assert any("where its floor has no slab under it" in s for s in read(d).stories["L1"].stops)
