"""A fixture drawn in plan alone (no 3D geometry: a toilet, a counter, a kitchen drawn as plan symbols): its outline is
worked out from its drawing (floor._symbol), never its box or its name. Train 8's review found the box (axis-aligned)
hid floor round a U kitchen (5.3 ft short) and a counter turned 45 degrees (2.3 ft short).

Lines alone can't tell a solid face from an enclosed void, so only solid, visible lines close the outline; a line in a
style marking where something goes or floor (a swing, a clearance) never closes it, and outside it is left out; a
dashed, hidden or overhead line reaching past the outline shows something at a height that isn't known (refused); a
fill is no evidence of material; and a piece of the drawing 24 in or more across with any line (of any style) or fill
inside it refuses (it may be floor). No name changes anything: a rug drawn as one plain outline is read as solid.
Each test fails if the change is undone."""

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


def _kitchen(lines, fills=(), name='Casework "Kitchen"', kind="casework", family=None):
    """A kitchen 0-30 by 0-20 with a door out, holding one symbol drawn in plan alone (each fill its loops)."""
    sym = {"name": name, "family": family, "plan_lines": lines,
           "fills": [[[list(p) for p in loop] for loop in f] for f in fills], "kind": kind, "fixed": kind != "furniture"}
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


def test_a_dashed_or_overhead_line_past_the_outline_stands_at_a_height_not_known():
    # its cold review: upper cabinets drawn across the U's mouth, dashed or in an overhead or hidden style, may hang
    # under the 80 in headroom (a 3D one there blocks): the well reached only under them, refused, never walked
    for mouth in (_line((12, 14), (18, 14), solid=False), _line((12, 14), (18, 14), style="Overhead"),
                  _line((12, 14), (18, 14), style="<Hidden>")):
        assert _story(_kitchen(_ring(U) + [mouth])).left_out["k"] == \
            Stop("symbol_unseen_outside", name='Casework "Kitchen"', room="k").reason
    # an upper 1 ft deep beyond a base counter 2 ft deep, overhead: refused, never only the base
    base = _ring([(10, 0), (20, 0), (20, 2), (10, 2)])
    upper = _ring([(10, 0), (20, 0), (20, 3), (10, 3)], style="Casework Overhead")
    assert _story(_kitchen(base + upper)).rooms["k"] is None
    # a hidden line inside a piece 24 in or more across counts as a line inside it (a dashed X to a shower's drain, its
    # round 3 skeptic): refused; under 24 in across (a 1 ft deep shelf with a hidden line), read
    assert _room(_kitchen(base + [_line((10, 0.3), (20, 0.3), style="Hidden Lines")])) is None
    shower = _ring([(25, 0), (30, 0), (30, 2.5), (25, 2.5)])
    for kw in ({"solid": False}, {"style": "Hidden Lines"}):
        x = [_line((25, 0), (30, 2.5), **kw), _line((25, 2.5), (30, 0), **kw)]
        assert _room(_kitchen(shower + x)) is None
    shelf = _ring([(10, 0), (20, 0), (20, 1), (10, 1)])
    assert _room(_kitchen(shelf + [_line((10, 0.3), (20, 0.3), style="Hidden Lines")])) is not None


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
    # no name makes a piece vanish (round 3's skeptic: a wardrobe "2 Door - Mat White", a table "w/ Runner", a dresser's
    # "Runners", a set "on Area Rug" are real furniture): a rug drawn as one plain outline is read as solid, as a plain
    # 2D table is
    rug = _ring([(12, 2), (20, 2), (20, 10), (12, 10)])
    for family, name in (("Area_Rug", "Furniture \"8' x 8'\""), ("Wardrobe 2 Door", 'Furniture "2 Door - Mat White"'),
                         ("Dining Table", 'Furniture "Dining Table w/ Runner 96in"'),
                         ("Dresser", 'Furniture "6 Drawer - Full Extension Runners"'), (None, 'Furniture "Mattress"')):
        k = _room(_kitchen(rug, name=name, kind="furniture", family=family))
        assert k is not None and len(k.obstructions) == 1, name


def test_no_name_makes_a_fixture_vanish_and_every_spelling_of_a_clearance_style_is_left_out():
    # round 2's skeptics: a peninsula, a toilet, a panel named with a clearance or a turning space, or a mat finish, are
    # real fixtures: they stand in the way
    pen = _ring([(14, 3), (16, 3), (16, 20), (14, 20)])
    for name, kind in (('Casework "Peninsula - 42in clearance"', "casework"), ('Casework "Island w/ Turning Space"', "casework"),
                       ('Casework "Base - Mat Black"', "casework"), ('PlumbingFixtures "WC - ADA w/ Clearance"', "fixture"),
                       ('ElectricalEquipment "Panel 200A - 36in Clearance"', "equipment"),
                       ('SpecialityEquipment "Gym Mat Rack"', "equipment")):
        k = _room(_kitchen(pen, name=name, kind=kind))
        assert k is not None and len(k.obstructions) == 1, name
    # a clear floor space drawn apart from its vanity, in any spelling of a clearance style: left out, walked
    vanity = _ring([(28.5, 4), (30, 4), (30, 8), (28.5, 8)])
    for style in ("Clearances", "ADA Clearances", "Clearance_Zone", "ClearFloorSpace", "Clear Space", "ADAClearance",
                  "HCClearance", "ADAClearFloorSpace", "Wheelchair Turning Space"):
        k = _room(_kitchen(vanity + _ring([(26, 0), (30, 0), (30, 2.5), (26, 2.5)], style=style)))
        assert k is not None and len(k.obstructions) == 1 and not k.obstructions[0].contains(Point(28 * FT, 1 * FT)), style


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


def test_a_fixtures_own_lines_in_an_accessible_style_stand_in_the_way():
    # round 3's skeptic: a counter's lowered accessible section in its own subcategory ("Accessible Counter",
    # "Wheelchair Accessible Top") is the counter: never left out as a mark, so the room is refused (a line inside a
    # piece 24 in across) or the section stands, never walked through
    main = _ring([(22, 0), (24, 0), (24, 12), (22, 12)])
    for style in ("Accessible Counter", "Wheelchair Accessible Top", "Casework - Accessible"):
        acc = [_line((22, 12), (22, 19), style=style), _line((22, 19), (24, 19), style=style), _line((24, 19), (24, 12), style=style)]
        k = _room(_kitchen(main + acc))
        assert k is None or any(o.contains(Point(23 * FT, 15 * FT)) for o in k.obstructions), style


def test_a_swing_or_a_turning_circle_inside_an_outline_says_it_holds_floor():
    # round 3's skeptic: a stall drawn as one closed square, its door closed, a swing and a 60 in turning circle drawn
    # inside it in mark styles: the floor of the stall, never a solid block
    stall = _ring([(22, 0), (27, 0), (27, 5), (22, 5)])
    swing = [_line((22, 2), (23.5, 3.5), style="Plan Swing"), _line((23.5, 3.5), (24.5, 4.2), style="Plan Swing")]
    circle = _ring([(23, 1), (26, 1), (26, 4), (23, 4)], style="Clearances")
    for inside in (swing, circle):
        assert _story(_kitchen(stall + inside)).left_out["k"] ==             Stop("symbol_face_may_be_floor", name='Casework "Kitchen"', room="k").reason
