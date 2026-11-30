"""Floor on no slab is never walked as floor (routes.measure, floor.py's `floor_unconfirmed`): the Revit reader sends
each room's parts with no slab top found under its floor (an opening, or a floor not read); a story with any is
measured again with them taken out of the floor, and every figure of its parts that comes out different, or not at
all, needs review. A figure it leaves the same stands: it is right whether that part is an opening or not."""

import copy
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))           # the layouts beside this file (pytest's importlib mode)
from routes_layouts import column_room, description, door, l_corridor, rect, room, table_room  # noqa: E402

from model_measurement import routes  # noqa: E402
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


def test_a_route_over_floor_on_no_slab_needs_review_naming_the_room():
    # an opening across the corridor's north leg: every route from beyond it crosses it
    sp = _story(_with(l_corridor(), rect(34, 10, 40, 12)))
    for m in TRAVEL:
        assert m not in sp["measures"]
        assert WORDS in sp["not_measured"][m] and "a route may walk over it" in sp["not_measured"][m]


def test_floor_on_no_slab_no_figure_uses_leaves_the_figures():
    # a foot square in the corner by the exit: the farthest route ends at the door, far from it
    base, sp = _story(l_corridor()), _story(_with(l_corridor(), rect(0, 0, 1, 1)))
    for m in TRAVEL:
        assert sp["measures"][m] == base["measures"][m]
        assert m not in sp["not_measured"]


def test_the_most_remote_point_on_it_needs_review():
    # the far corner is where the farthest route starts: on no slab, that point may be no floor
    sp = _story(_with(l_corridor(), rect(39, 29, 40, 30)))
    for m in TRAVEL:
        assert m not in sp["measures"] and WORDS in sp["not_measured"][m]


def test_a_corridor_it_narrows_has_no_width():
    base = measure(l_corridor())["parts"]["corridor"][0]
    got = measure(_with(l_corridor(), rect(0, 0, 1, 1)))["parts"]["corridor"][0]
    assert "corridor_width" in base["measures"]
    assert "corridor_width" not in got["measures"] and WORDS in got["not_measured"]["corridor_width"]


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
    # nothing on no slab: none
    assert unconfirmed(l_corridor()) is None


def test_only_the_stories_with_floor_on_no_slab_are_measured_again(monkeypatch):
    calls = []
    real = routes.measure

    def counted(*a, **k):
        calls.append(k.get("_cut"))
        return real(*a, **k)

    monkeypatch.setattr(routes, "measure", counted)
    counted(l_corridor())
    assert calls == [None]                                   # none on no slab: measured once
    calls.clear()
    d = _two_stories()
    _with(d, rect(34, 10, 40, 12), rid="c2")
    got = counted(d)["parts"]["story"]
    sp1, sp2 = (next(p for p in got if p["id"] == lv) for lv in ("L1", "L2"))
    assert calls == [None, frozenset({"L2"})]                # Level 2 alone, again
    assert all(m in sp1["measures"] for m in TRAVEL)         # Level 1's figures stand
    assert all("no slab top was found under part of the floor of c2" in sp2["not_measured"][m] for m in TRAVEL)


def _two_stories():
    d = l_corridor()
    d["levels"].append({"id": "L2", "name": "Level 2", "elevation": 10})
    up = copy.deepcopy(d["rooms"][0])
    up.update(id="c2", name="c2", level="L2", floor_elevation=10)
    down = copy.deepcopy(d["doors"][0])
    down.update(id="x2", name="x2", level="L2", sides=["c2", "outside"], exit_id="B")
    d["rooms"].append(up)
    d["doors"].append(down)
    return d


def test_the_key_left_out_leaves_the_story_not_measured():
    d = l_corridor()
    del d["rooms"][0]["floor_unconfirmed"]
    assert any("where its floor has no slab under it" in s for s in read(d).stories["L1"].stops)


def test_a_room_on_no_slab_at_all_leaves_none_of_its_figures():
    # the reader's whole outline, where the slab under it can't be read
    room_on = description([room("r", rect(0, 0, 20, 15), use="day_care"), room("c", rect(-20, 15.5, 40, 23.5))],
                              [door("d", (10, 15.25), (1, 0), ("r", "c")),
                               door("w", (-20.25, 19.5), (0, 1), ("c", "outside"), exit_id="A"),
                               door("e", (40.25, 19.5), (0, 1), ("c", "outside"), exit_id="B")])
    base = _story(copy.deepcopy(room_on))
    sp = _story(_with(room_on, rect(0, 0, 20, 15), rid="r"))
    assert all(m in base["measures"] for m in TRAVEL)
    for m in TRAVEL:
        assert m not in sp["measures"] and "no slab top was found under part of the floor of r" in sp["not_measured"][m]
