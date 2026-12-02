"""What is under a room's floor, as the routes read it (Europa, 2026-12-02: a kitchen's sloped slab, a slab stopping
short of a wall's finish face, a stair room with no slab under it). A floor sloped 1:20 or less is walked, and every
length on its story is lengthened by √(1 + s²) (the routes measure in plan; a sloped path is longer): never a figure
shorter than it is. Steeper is a ramp (BCNYS 1012.1): the room isn't read. Floor on no slab lying wholly within 1 in of
the room's own boundary is a slab's edge short of the finish face, never an opening; anywhere else it is floor on no slab,
never walked. A room with no slab under any of its floor says so. Each test fails if the change is undone."""

import math
import sys
from pathlib import Path

from model_measurement.interior.stops import Stop as InteriorStop
from model_measurement.routes import LEFT_OUT, measure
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
    assert InteriorStop("floor_slope_ramp", value=1 / 12).reason in story.left_out["a"]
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


def test_a_room_with_no_slab_under_any_of_its_floor_says_so():
    desc = description([room("a", rect(0, 0, 20, 15), use="other", lockable=False),
                        room("s", rect(20.5, 0, 30.5, 15), use="other", lockable=False, unconfirmed=[rect(20.5, 0, 30.5, 15)])],
                       [door("x", (-0.25, 5), (0, 1), ("a", "outside"), exit_id="x"), door("as", (20.25, 5), (0, 1), ("a", "s"))])
    story = read(desc).stories["L1"]
    assert story.left_out["s"] == Stop("no_slab_under", name="s").reason
    assert _story(desc)["more"][LEFT_OUT]["left_out"]["s"]["why"].startswith("no floor slab is drawn under s")
    # part of it on no slab: said as part
    desc["rooms"][1]["floor_unconfirmed"] = [[list(p) for p in rect(20.5, 0, 25, 15)]]
    assert read(desc).stories["L1"].left_out["s"] == Stop("floor_unconfirmed", rooms="s").reason
