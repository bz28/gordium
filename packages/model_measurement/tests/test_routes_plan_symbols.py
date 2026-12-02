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


def _kitchen(lines, fills=(), name='Casework "Kitchen"'):
    """A kitchen 0-30 by 0-20 with a door out, holding one symbol drawn in plan alone (each fill its loops)."""
    sym = {"name": name, "plan_lines": lines, "fills": [[[list(p) for p in loop] for loop in f] for f in fills],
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
    # a fill over it changes nothing: a masking region can't be told from a hatch marking floor (its skeptic)
    story = _story(_kitchen(_ring(U) + [_line((12, 14), (18, 14))], fills=[[rect(10, 6, 20, 14)]]))
    assert story.rooms["k"] is None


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


def test_a_counter_with_a_sink_drawn_inside_it_may_hide_floor():
    # the coordinator's rule, exactly: a face 24 in or more across bounded by a line inside the drawing is ambiguous.
    # A counter 26 in deep with a sink drawn in it: its top is such a face (it can't be told from floor round an
    # island): refused, filled or not
    counter = _ring([(10, 0), (20, 0), (20, 26 / FT), (10, 26 / FT)])
    sink = _ring([(14, 0.3), (16, 0.3), (16, 1.6), (14, 1.6)])
    assert _story(_kitchen(counter + sink)).rooms["k"] is None
    assert _story(_kitchen(counter + sink, fills=[[rect(10, 0, 20, 26 / FT)]])).rooms["k"] is None   # a fill: no evidence
    # a plain counter (one face, every line on its envelope): read
    assert _room(_kitchen(counter)) is not None


def test_what_marks_floor_or_a_swing_is_never_material_and_a_fill_is_no_evidence():
    # the skeptics of the plan-symbol PR. A vanity (x 12.5-14) with its clear floor space in front of it drawn in a
    # "Clearance" style and hatched: the clearance lines left out, the hatch no evidence: only the vanity stands there
    vanity = _ring([(25.5, 0), (27, 0), (27, 4), (25.5, 4)])
    clear = _ring([(21.5, 0), (25.5, 0), (25.5, 4), (21.5, 4)], style="Clearance")
    k = _room(_kitchen(vanity + clear))
    assert k is not None and not any(o.contains(Point(23.5 * FT, 2 * FT)) for o in k.obstructions)
    # hatched (a fill over it) with no line round it but the clearance's: the fill reaches outside the vanity's lines,
    # and whether it is material isn't known: refused
    story = _story(_kitchen(vanity + clear, fills=[[rect(21.5, 0, 25.5, 4)]]))
    assert story.left_out["k"] == Stop("symbol_fill_outside", name='Casework "Kitchen"', room="k").reason
    # a ring counter whose masking region has the well as a hole: the well, closed all round, still refused (a fill is
    # no evidence, and its hole is read)
    ring = _ring([(10, 5), (18, 5), (18, 13), (10, 13)]) + _ring([(12, 7), (16, 7), (16, 11), (12, 11)])
    story = _story(_kitchen(ring, fills=[[rect(10, 5, 18, 13), rect(12, 7, 16, 11)]]))
    assert story.left_out["k"] == Stop("symbol_face_may_be_floor", name='Casework "Kitchen"', room="k").reason
    # a cabinet 18 in deep with its doors drawn open and their swings in a "Plan Swing" style: the swings left out, the
    # floor they sweep walked
    body = _ring([(28.5, 8), (30, 8), (30, 11), (28.5, 11)])
    arc = [(28.5 - 1.5 * math.sin(t), 8 + 1.5 * math.cos(t)) for t in (math.pi / 2 * i / 12 for i in range(13))]
    swing = [_line(arc[i], arc[i + 1], style="Plan Swing") for i in range(12)] + [_line((28.5, 8), (27, 8), style="Plan Swing")]
    k = _room(_kitchen(body + swing))
    assert k is not None and not any(o.contains(Point(28.0 * FT, 8.6 * FT)) for o in k.obstructions)
    # a rug drawn in plan alone: floor, walked over (no obstruction at all)
    k = _room(_kitchen(_ring([(12, 2), (20, 2), (20, 10), (12, 10)]), name='Furniture "Rug 8x8"'))
    assert k is not None and k.obstructions == []
    # but a mattress is no mat
    k = _room(_kitchen(_ring([(12, 2), (17, 2), (17, 8.5), (12, 8.5)]), name='Furniture "Mattress"'))
    assert k is not None and len(k.obstructions) == 1


def test_each_piece_of_a_drawing_is_judged_whole():
    # its first skeptic. A curbless shower drawn as a 60 by 30 in rectangle with an X to its drain: the X splits it into
    # pieces each under 24 in across, but the piece is 30 in across with lines inside it: refused, never material
    shower = _ring([(20, 0), (25, 0), (25, 2.5), (20, 2.5)]) + [_line((20, 0), (25, 2.5)), _line((20, 2.5), (25, 0))]
    assert _story(_kitchen(shower)).left_out["k"] == Stop("symbol_face_may_be_floor", name='Casework "Kitchen"', room="k").reason
    # a ring bar drawn as its outer outline in lines, its top as fills inside it with no lines of their own (the well
    # between them): a fill inside a piece 24 in or more across: refused
    bar = _ring([(18, 2), (28, 2), (28, 10), (18, 10)])
    tops = [[rect(18, 2, 28, 4)], [rect(18, 8, 28, 10)], [rect(18, 4, 20, 8)], [rect(26, 4, 28, 8)]]
    assert _story(_kitchen(bar, fills=tops)).left_out["k"] == Stop("symbol_face_may_be_floor", name='Casework "Kitchen"', room="k").reason
    # a pantry 21 in deep with its 28.5 in door drawn open and its swing in the pantry's own style: the swing's wedge,
    # 23.6 in across alone, is part of a piece 29.7 in across with lines inside it: refused
    body = _ring([(27.5, 8), (30, 8), (30, 9.75), (27.5, 9.75)])
    r = 28.5 / FT
    arc = [(27.5 + r * math.cos(t), 9.75 + r * math.sin(t)) for t in (math.pi / 2 * i / 12 for i in range(13))]
    swing = [_line(arc[i], arc[i + 1]) for i in range(12)] + [_line((27.5, 9.75), (27.5, 9.75 + r))]
    assert _story(_kitchen(body + swing)).rooms["k"] is None
    # the toilet (tank and bowl, every piece under 24 in across) and a U with nothing drawn inside it are still read
    tank = _ring([(10, 10), (11.8, 10), (11.8, 10.7), (10, 10.7)])
    bowl = [(10.9 + 0.6 * math.cos(t), 11.4 + 0.9 * math.sin(t)) for t in (2 * math.pi * i / 24 for i in range(24))]
    assert _room(_kitchen(tank + _ring(bowl))) is not None
    assert _room(_kitchen(_ring(U))) is not None
