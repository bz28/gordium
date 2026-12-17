"""What is under a room's floor, as the routes read it (Europa, 2026-12-02: a kitchen's sloped slab, a slab stopping
short of a wall's finish face, a stair room with no slab under it). A floor sloped 1:20 or less is walked, and every
length on its story is lengthened by √(1 + s²) (the routes measure in plan; a sloped path is longer): never a figure
shorter than it is. Steeper is a ramp (BCNYS 1012.1): the room isn't read. Floor on no slab lying wholly within 1 in of
the room's own boundary is a slab's edge short of the finish face, never an opening; anywhere else it is floor on no slab,
never walked. A room with no slab under any of its floor says so. Each test fails if the change is undone."""

import math
import sys
from pathlib import Path

from model_measurement.routes import SOLID, measure
from model_measurement.routes.floor import read
from model_measurement.routes.stops import Stop

sys.path.insert(0, str(Path(__file__).parent))           # the layouts beside this file (pytest's importlib mode)
from routes_layouts import description, door, rect, room  # noqa: E402

IN = 1 / 12


def _office(**more):
    """An office 0-20 by 0-15 with one exit door, its fields as given."""
    return description([room("a", rect(0, 0, 20, 15), use="other", lockable=False, **more)],
                       [door("x", (-0.25, 5), (0, 1), ("a", "outside"), exit_id="x")])


def _story(desc):
    return measure(desc)["parts"]["story"][0]


def test_a_floor_sloped_1_in_20_is_walked_and_every_length_lengthened():
    level = _story(_office())["measures"]
    sloped = _story(_office(floor_slope=1 / 20))
    k = math.sqrt(1 + (1 / 20) ** 2)
    for m in ("egress_travel_distance", "common_path_of_travel"):
        assert abs(sloped["measures"][m] - level[m] * k) < 1e-9 and sloped["measures"][m] > level[m]
        assert "sloped 1:20.0" in sloped["more"]["lengthened_for_slope"][m]
    space = measure(_office(floor_slope=1 / 20))["parts"]["space"][0]
    assert abs(space["measures"]["space_common_path"]
               - measure(_office())["parts"]["space"][0]["measures"]["space_common_path"] * k) < 1e-9


def test_a_floor_steeper_than_1_in_20_is_a_ramp_and_its_room_isnt_read():
    story = read(_office(floor_slope=1 / 12)).stories["L1"]
    assert story.rooms["a"] is None
    assert story.left_out["a"] == Stop("floor_slope_ramp", name="a", value=1 / 12).reason
    assert "egress_travel_distance" not in _story(_office(floor_slope=1 / 12))["measures"]


def test_a_slab_short_of_the_walls_finish_is_floor_a_gap_in_the_middle_is_not():
    # Europa's dry storage: the slab stops 0.57 in short of one wall's finish face: dropped, the room walked
    edge = [(0, 15 - 0.57 * IN), (20, 15 - 0.57 * IN), (20, 15), (0, 15)]
    assert read(_office(unconfirmed=[edge])).stories["L1"].rooms["a"].unconfirmed is None
    assert "egress_travel_distance" in _story(_office(unconfirmed=[edge]))["measures"]
    # the same 0.57 in strip in the middle of the floor: a gap, never walked (the room left out)
    middle = [(0, 7), (20, 7), (20, 7 + 0.57 * IN), (0, 7 + 0.57 * IN)]
    assert read(_office(unconfirmed=[middle])).stories["L1"].rooms["a"].unconfirmed is not None
    assert "egress_travel_distance" not in _story(_office(unconfirmed=[middle]))["measures"]
    # an 8 in strip along a wall (Europa's dining room, where an old wall stood): never walked
    wide = [(0, 0), (8 * IN, 0), (8 * IN, 15), (0, 15)]
    assert read(_office(unconfirmed=[wide])).stories["L1"].rooms["a"].unconfirmed is not None
    # a strip along a column the room goes round counts as along its boundary too
    column = [(9, 6), (11, 6), (11, 8), (9, 8)]
    ring = [(11, 6), (11 + 0.5 * IN, 6), (11 + 0.5 * IN, 8), (11, 8)]
    assert read(_office(holes=[column], unconfirmed=[ring])).stories["L1"].rooms["a"].unconfirmed is None
    # review round 3: the slab short of every wall (a ring of strips) and all round the column: still walked
    t = 0.57 * IN
    walls = [[(0, 0), (20, 0), (20, t), (0, t)], [(20 - t, 0), (20, 0), (20, 15), (20 - t, 15)],
             [(0, 15 - t), (20, 15 - t), (20, 15), (0, 15)], [(0, 0), (t, 0), (t, 15), (0, 15)]]
    assert read(_office(unconfirmed=walls)).stories["L1"].rooms["a"].unconfirmed is None
    assert "egress_travel_distance" in _story(_office(unconfirmed=walls))["measures"]
    h = 0.5 * IN
    around = [[(9 - h, 6 - h), (11 + h, 6 - h), (11 + h, 6), (9 - h, 6)], [(11, 6 - h), (11 + h, 6 - h), (11 + h, 8 + h), (11, 8 + h)],
              [(9 - h, 8), (11 + h, 8), (11 + h, 8 + h), (9 - h, 8 + h)], [(9 - h, 6 - h), (9, 6 - h), (9, 8 + h), (9 - h, 8 + h)]]
    assert read(_office(holes=[column], unconfirmed=around)).stories["L1"].rooms["a"].unconfirmed is None


def test_a_room_whose_floor_isnt_walked_says_why_in_the_readers_words():
    # the reader's own words (no slab drawn, a step, a ramp), never guessed from how much is on no slab (review round 1:
    # a room with a step was told "no floor slab is drawn under it")
    why = "the slab tops under it are at different heights, a step of 6 in inside the room (BCNYS 1003.5), so its floor isn't walked"
    desc = description([room("a", rect(0, 0, 20, 15), use="other", lockable=False),
                        room("s", rect(20.5, 0, 30.5, 15), use="other", lockable=False, unconfirmed=[rect(20.5, 0, 30.5, 15)],
                             floor_unconfirmed_why=why)],
                       [door("x", (-0.25, 5), (0, 1), ("a", "outside"), exit_id="x"), door("as", (20.25, 5), (0, 1), ("a", "s"))])
    story = read(desc).stories["L1"]
    assert story.left_out["s"] == Stop("floor_not_walked", name="s", reason=why).reason
    # (GOD-14: measured round s as solid, floor.solid; its reason kept in the reader's words)
    assert _story(desc)["more"][SOLID]["left_out"]["s"]["why"] == "the floor of s isn't walked: " + why
    # no words given: as before, part of it on no slab
    del desc["rooms"][1]["floor_unconfirmed_why"]
    assert read(desc).stories["L1"].left_out["s"] == Stop("floor_unconfirmed", rooms="s").reason


def test_the_figures_shown_are_lengthened_once_on_a_sloped_story():
    # review round 1: the greatest over the rooms traced (no verdict) lengthened as the measures are, and only once
    k = math.sqrt(1 + (1 / 20) ** 2)

    def two(slope):
        b = room("b", rect(20.5, 0, 30.5, 15), use="other", lockable=False, unconfirmed=[rect(26, 0, 30.5, 15)])
        return description([room("a", rect(0, 0, 20, 15), use="other", lockable=False, floor_slope=slope), b],
                           [door("x", (-0.25, 5), (0, 1), ("a", "outside"), exit_id="x"), door("ab", (20.25, 5), (0, 1), ("a", "b"))])
    # (GOD-14: b, left out, is measured round as solid, floor.solid: a's own figures are given, lengthened once)
    level, sloped = (measure(two(s))["parts"]["space"] for s in (0, 1 / 20))
    [a0], [a1] = ([p for p in got if p["id"] == "a"] for got in (level, sloped))
    assert abs(a1["measures"]["space_common_path"] - a0["measures"]["space_common_path"] * k) < 1e-9
    assert abs(a1["more"]["space_common_path"]["figure"] - a0["more"]["space_common_path"]["figure"] * k) < 1e-9
