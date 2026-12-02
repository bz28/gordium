"""A fixture drawn in plan alone (no 3D geometry: a toilet, a counter, a kitchen drawn as plan symbols): its outline is
worked out from its drawing (floor._symbol), never its box. Train 8's review found the box (axis-aligned) hid floor
round a U kitchen (5.3 ft short) and a counter turned 45 degrees (2.3 ft short).

Lines alone can't tell a solid face from an enclosed void, so only solid, visible lines count (a dashed, hidden,
overhead or beyond line shows what isn't there), a fill is the evidence of material, and a face 24 in or more across,
not filled, closed by a line inside the drawing (a U closed across its mouth) refuses: it may be floor a person stands
on. Nothing closed, or a line closed into no face, refuses too. Each test fails if the change is undone."""

import math
import sys
from pathlib import Path

from shapely.geometry import Point

from model_measurement.routes import measure
from model_measurement.routes.floor import read
from model_measurement.routes.stops import Stop

sys.path.insert(0, str(Path(__file__).parent))           # the layouts beside this file (pytest's importlib mode)
from routes_layouts import description, door, rect, room  # noqa: E402

FT = 12.0


def _line(*pts, solid=True, style="Plumbing Fixtures"):
    return {"points": [list(p) for p in pts], "style": style, "solid": solid}


def _ring(pts, **kw):
    """A closed polyline as one line per edge."""
    return [_line(pts[i], pts[(i + 1) % len(pts)], **kw) for i in range(len(pts))]


def _kitchen(lines, fills=()):
    """A kitchen 0-30 by 0-20 with a door out, holding one symbol drawn in plan alone."""
    sym = {"name": 'Casework "Kitchen"', "plan_lines": lines, "fills": [[list(p) for p in f] for f in fills],
           "kind": "casework", "fixed": True}
    k = room("k", rect(0, 0, 30, 20), use="other", lockable=False)
    k["obstructions"] = [sym]
    return description([k], [door("x", (-0.25, 10), (0, 1), ("k", "outside"), exit_id="x")])


def _story(desc):
    return read(desc).stories["L1"]


def _room(desc):
    return _story(desc).rooms["k"]


# a U kitchen: counters 2 ft deep round a well 6 ft wide (x 12-18), open to the north (y 14)
U = [(10, 6), (20, 6), (20, 14), (18, 14), (18, 8), (12, 8), (12, 14), (10, 14)]
WELL = (15, 11)                                         # a point in the well: floor a person stands on


def test_a_u_kitchen_drawn_in_plan_is_its_u_never_its_box():
    k = _room(_kitchen(_ring(U)))
    assert k is not None
    blocked = k.obstructions[0]
    assert abs(blocked.area - (10 * 2 + 2 * 6 * 2) * FT * FT) < 1e-6           # the U's own area, never its 10 by 8 box
    assert not blocked.contains(Point(WELL[0] * FT, WELL[1] * FT))             # the well is floor
    # and the routes reach the well's far end: a route from there is measured, never hidden
    assert "egress_travel_distance" in measure(_kitchen(_ring(U)))["parts"]["story"][0]["measures"]


def test_a_dashed_or_overhead_line_across_the_us_mouth_shows_what_isnt_there():
    # upper cabinets drawn across the mouth, dashed or in an overhead style: left out, the well still floor
    for mouth in (_line((12, 14), (18, 14), solid=False), _line((12, 14), (18, 14), style="Overhead"),
                  _line((12, 14), (18, 14), style="Hidden Lines")):
        k = _room(_kitchen(_ring(U) + [mouth]))
        assert k is not None and not k.obstructions[0].contains(Point(WELL[0] * FT, WELL[1] * FT))


def test_a_solid_line_closing_the_us_mouth_may_hide_floor_so_the_room_isnt_read():
    story = _story(_kitchen(_ring(U) + [_line((12, 14), (18, 14))]))
    assert story.rooms["k"] is None
    assert story.left_out["k"] == Stop("symbol_face_may_be_floor", name='Casework "Kitchen"', room="k").reason
    # its counters, 2 ft deep and closed by that line too, are such faces as well; a fill over the whole drawing (a
    # masking region) says all of it is material: read, the well taken out
    filled = _room(_kitchen(_ring(U) + [_line((12, 14), (18, 14))], fills=[rect(10, 6, 20, 14)]))
    assert filled is not None and filled.obstructions[0].contains(Point(WELL[0] * FT, WELL[1] * FT))


def test_a_counter_turned_45_degrees_is_its_own_outline_never_its_box():
    c, h, w = (15, 10), 1.0, 4.0                         # 8 ft by 2 ft, turned 45 degrees
    u = (math.cos(math.pi / 4), math.sin(math.pi / 4))
    v = (-u[1], u[0])
    corners = [(c[0] + a * w * u[0] + b * h * v[0], c[1] + a * w * u[1] + b * h * v[1]) for a, b in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
    k = _room(_kitchen(_ring(corners)))
    assert abs(k.obstructions[0].area - 16 * FT * FT) < 1e-6                  # 16 sq ft, never its box's 50
    # a corner of its box, floor beside it, is walked
    assert not k.obstructions[0].contains(Point((c[0] + 4) * FT, (c[1] - 3) * FT))


def test_a_drawing_that_doesnt_close_or_whose_lines_cant_be_read_refuses():
    # an open counter drawn as three lines against a wall: nothing closed
    open_counter = [_line((10, 0), (10, 2)), _line((10, 2), (20, 2)), _line((20, 2), (20, 0))]
    story = _story(_kitchen(open_counter))
    assert story.left_out["k"] == Stop("symbol_not_closed", name='Casework "Kitchen"', room="k").reason
    # a closed box with a line running out of it: that line closes into no face
    story = _story(_kitchen(_ring([(10, 6), (14, 6), (14, 8), (10, 8)]) + [_line((14, 7), (17, 7))]))
    assert story.left_out["k"] == Stop("symbol_not_closed", name='Casework "Kitchen"', room="k").reason
    # a line whose pattern couldn't be read: which lines show what stands there isn't known
    story = _story(_kitchen(_ring([(10, 6), (14, 6), (14, 8), (10, 8)]) + [_line((11, 7), (12, 7), solid=None)]))
    assert story.left_out["k"] == Stop("symbol_pattern_unread", name='Casework "Kitchen"', room="k").reason
    # every line dashed: nothing solid drawn
    story = _story(_kitchen(_ring([(10, 6), (14, 6), (14, 8), (10, 8)], solid=False)))
    assert story.left_out["k"] == Stop("symbol_not_closed", name='Casework "Kitchen"', room="k").reason


def test_a_ring_counters_well_may_be_floor_and_small_details_inside_are_filled():
    # a ring counter: its 4 by 4 ft well, closed all round, may be floor where staff stand: refused
    ring = _ring([(10, 5), (18, 5), (18, 13), (10, 13)]) + _ring([(12, 7), (16, 7), (16, 11), (12, 11)])
    assert _story(_kitchen(ring)).left_out["k"] == Stop("symbol_face_may_be_floor", name='Casework "Kitchen"', room="k").reason
    # a toilet: its tank and its bowl (an ellipse, tessellated) overlapping, every face under 24 in: one outline
    tank = _ring([(10, 10), (11.8, 10), (11.8, 10.7), (10, 10.7)])
    bowl = [(10.9 + 0.6 * math.cos(t), 11.4 + 0.9 * math.sin(t)) for t in (2 * math.pi * i / 24 for i in range(24))]
    k = _room(_kitchen(tank + _ring(bowl)))
    assert k is not None and len(k.obstructions) == 1
    assert k.obstructions[0].contains(Point(10.9 * FT, 11.4 * FT)) and k.obstructions[0].contains(Point(10.2 * FT, 10.3 * FT))


def test_a_counter_with_a_sink_drawn_inside_it_may_hide_floor_unless_filled():
    # the coordinator's rule, exactly: a face 24 in or more across bounded by a line inside the drawing is ambiguous.
    # A counter 26 in deep with a sink drawn in it: its top is such a face (it can't be told from floor round an
    # island): refused; filled, read
    counter = _ring([(10, 0), (20, 0), (20, 26 / FT), (10, 26 / FT)])
    sink = _ring([(14, 0.3), (16, 0.3), (16, 1.6), (14, 1.6)])
    assert _story(_kitchen(counter + sink)).rooms["k"] is None
    k = _room(_kitchen(counter + sink, fills=[rect(10, 0, 20, 26 / FT)]))
    assert k is not None
    # a plain counter (one face, every line on its envelope): read
    assert _room(_kitchen(counter)) is not None
