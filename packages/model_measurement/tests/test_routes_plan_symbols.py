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
from model_measurement.routes.stops import Stop, plan_piece_words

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


# round 4's skeptic: a piece drawn as one plain outline (a rug, a curbless shower) is walked round, but it may be floor
# a person stands on, the most remote point on it: farthest() works each room's figure again with each set of pieces
# over some face taken as floor, the others solid (remote.py), and the figure is the greater; each pin compares it
# with a real route in the world where the piece is floor


def _plain(w, h, door_y, lines, extra=()):
    k = room("k", rect(0, 0, w, h), use="other", lockable=False)
    k["obstructions"] = ([{"name": 'Furniture "Rug"', "plan_lines": lines, "fills": [], "kind": "furniture",
                           "fixed": False}] if lines else []) + list(extra)
    return description([k], [door("x", (-0.25, door_y), (0, 1), ("k", "outside"), exit_id="x")])


def _travel(desc):
    return measure(desc)["parts"]["story"][0]["more"]["egress_travel_distance"]


def test_a_rug_in_the_far_corner_never_hides_the_most_remote_point():
    # a 12 by 9 ft rug in the far corner of a 24 by 16 ft room: read 25.70 ft before, the route from the corner it
    # covers (were it floor) 28.00 ft; now the figure bounds it (28.09), named for the rug
    floor = _travel(_plain(24, 16, 14, []))
    assert floor["at"] == [24.0, 0.0] and floor["greatest_sample"] > 28.0
    rug = _travel(_plain(24, 16, 14, _ring([(12, 0), (24, 0), (24, 9), (12, 9)])))
    assert rug["figure"] >= floor["greatest_sample"]
    assert rug["from"] == 'the Furniture "Rug" drawn in plan alone, taken as floor'


def test_an_l_rug_round_a_column_is_walked_inside_round_its_corner():
    # the coordinator's pin: an L-shaped rug wrapping a column (3D) in the far corner: the figure is at least the
    # greatest route with the rug floor (25.87 ft)
    col = {"outline": [[20, 0], [24, 0], [24, 4], [20, 4]], "kind": "fixture", "fixed": True}
    floor = _travel(_plain(24, 16, 14, [], [col]))
    rug = _travel(_plain(24, 16, 14, _ring([(14, 0), (20, 0), (20, 4), (24, 4), (24, 10), (14, 10)]), [col]))
    assert rug["figure"] >= floor["greatest_sample"]


def test_a_3d_table_on_a_rug_is_never_walked_through():
    # a 3D table standing on a 2D rug in the far corner: the rug taken as floor, routes go round the table
    table = {"outline": [[16, 2], [20, 2], [20, 6], [16, 6]], "kind": "furniture", "fixed": False}
    rug = _travel(_plain(24, 16, 14, _ring([(12, 0), (24, 0), (24, 9), (12, 9)]), [table]))
    assert rug["figure"] >= _travel(_plain(24, 16, 14, [], [table]))["greatest_sample"]


def test_a_piece_touching_no_floor_isnt_measured_from():
    # a 2D rug in a corner shut in by two 3D counters: were it floor, no route from it: the figure isn't measured
    counters = [{"outline": [[19, 0], [20, 0], [20, 5], [19, 5]], "kind": "casework", "fixed": True},
                {"outline": [[20, 4], [24, 4], [24, 5], [20, 5]], "kind": "casework", "fixed": True}]
    got = measure(_plain(24, 16, 14, _ring([(20, 0), (24, 0), (24, 4), (20, 4)]), counters))["parts"]["story"][0]
    assert "egress_travel_distance" not in got["measures"]


def test_the_walk_inside_a_rug_keeps_its_clearance_round_what_stands_on_it():
    # the farthest-bound skeptics: a walk inside a rug with no clearance slipped through a gap a route can't (a 3D
    # sideboard 10 in off the wall, two boxes 6 in apart: 8 ft short), or turned round a fin's end with none (1.2 ft
    # short); the figure is at least the greatest route with the rug floor
    rug = _ring([(17, 0), (30, 0), (30, 20), (17, 20)])
    side = [{"outline": [[22, 10 / 12], [23.5, 10 / 12], [23.5, 16.5], [22, 16.5]], "kind": "casework", "fixed": True}]
    boxes = [{"outline": [[22, 0], [22.5, 0], [22.5, 9.75], [22, 9.75]], "kind": "casework", "fixed": True},
             {"outline": [[22, 10.25], [22.5, 10.25], [22.5, 16.5], [22, 16.5]], "kind": "casework", "fixed": True}]
    for stands in (side, boxes):                         # (a pocket behind them: needs review)
        assert _held(_plain(30, 20, 10, rug, stands), _plain(30, 20, 10, [], stands))
    fin = [{"outline": [[19.9, 9.9], [28, 9.9], [28, 10], [19.9, 10]], "kind": "casework", "fixed": True},
           {"outline": [[19.9, 10], [20, 10], [20, 20], [19.9, 20]], "kind": "casework", "fixed": True}]
    bay = _ring([(20, 8), (31, 8), (31, 20), (20, 20)])
    assert _held(_plain(31, 20, 3, bay, fin), _plain(31, 20, 3, [], fin))


def test_a_rug_drawn_over_a_wall_is_never_walked_through_it():
    # its skeptic: a rug drawn across a wall stub of a J-shaped room was walked straight through the wall (7.7 ft short)
    j = [[0, 0], [31, 0], [31, 20], [20, 20], [20, 10.5], [28, 10.5], [28, 10], [0, 10]]
    rug, bare = _plain(31, 20, 3, _ring([(20, 8), (31, 8), (31, 20), (20, 20)])), _plain(31, 20, 3, [])
    rug["rooms"][0]["floor"] = bare["rooms"][0]["floor"] = j
    assert _travel(rug)["figure"] >= _travel(bare)["greatest_sample"]


def test_a_2d_chair_under_a_2d_table_is_measured():
    # its skeptic: a chair wholly under a table stopped the figure; whenever the part under both is floor, so is the
    # table, so it is walked out through the table: measured, at least the room's with neither
    k = room("k", rect(0, 0, 24, 16), use="other", lockable=False)
    k["obstructions"] = [{"name": 'Furniture "Table"', "plan_lines": _ring([(10, 5), (16, 5), (16, 9), (10, 9)]),
                          "fills": [], "kind": "furniture", "fixed": False},
                         {"name": 'Furniture "Chair"', "plan_lines": _ring([(11.2, 6.2), (12.3, 6.2), (12.3, 7.3), (11.2, 7.3)]),
                          "fills": [], "kind": "furniture", "fixed": False}]
    got = _travel(description([k], [door("x", (-0.25, 3), (0, 1), ("k", "outside"), exit_id="x")]))
    assert got["figure"] >= _travel(_plain(24, 16, 3, []))["greatest_sample"]


def test_a_corner_under_a_rug_keeps_its_ring():
    # a column's corner under a rug is no ring while the rug is solid, but is once it is floor: a fin's end and the
    # column 22 in apart (a route needs 24) shut the east side in. With the rug drawn, routes along its edge through
    # that gap read 36.48 ft; with it floor, 50.26 ft. floor.region rings every corner under a piece drawn in plan alone
    def desc(rug):
        k = room("k", rect(0, 0, 30, 20), use="other", lockable=False, holes=[rect(10, 15 + 22 / 12, 10.5, 19.5)])
        k["obstructions"] = [{"outline": [[10, 0], [10.5, 0], [10.5, 15], [10, 15]], "kind": "casework", "fixed": True}]
        if rug:
            k["obstructions"].append({"name": 'Furniture "Rug"', "fills": [], "kind": "furniture", "fixed": False,
                                      "plan_lines": _ring([(8, 15 + 20 / 12), (13, 15 + 20 / 12), (13, 20), (8, 20)])})
        return description([k], [door("x", (-0.25, 18), (0, 1), ("k", "outside"), exit_id="x")])
    floor = measure(desc(False))["parts"]["story"][0]["measures"]["egress_travel_distance"]
    got = measure(desc(True))["parts"]["story"][0]
    assert got["measures"].get("egress_travel_distance", math.inf) >= floor - 1e-9



def _piece(name, pts):
    return {"name": f'Furniture "{name}"', "plan_lines": _ring(pts), "fills": [], "kind": "furniture", "fixed": False}


def _solid(pts):
    return {"outline": [list(p) for p in pts], "kind": "casework", "fixed": True}


def _held(with_piece, floor):
    """The figure with the piece is at least the greatest route with it floor, or isn't measured (needs review)."""
    got = measure(with_piece)["parts"]["story"][0]
    if "egress_travel_distance" not in got["measures"]:
        return True
    return got["more"]["egress_travel_distance"]["figure"] >= _travel(floor)["greatest_sample"] - 1e-9


def test_a_chair_on_a_rug_keeps_the_rugs_clearance_round_a_wall_end_far_from_the_chair():
    # the farthest-bound skeptics, round 2: a J-shaped room, a rug over its bay, a 2D chair in its far corner (43.06 ft
    # read; both floor, 44.11 ft)
    j = [[0, 0], [31, 0], [31, 20], [20, 20], [20, 10.5], [28, 10.5], [28, 10], [0, 10]]

    def desc(obs):
        k = room("k", rect(0, 0, 31, 20), use="other", lockable=False)
        k["floor"], k["obstructions"] = j, obs
        return description([k], [door("x", (-0.25, 3), (0, 1), ("k", "outside"), exit_id="x")])
    rug, chair = _piece("Rug", [(20, 8), (31, 8), (31, 20), (20, 20)]), _piece("Chair", [(20, 16), (24, 16), (24, 20), (20, 20)])
    assert _held(desc([rug, chair]), desc([]))


def test_a_gap_a_route_passes_is_never_closed():
    # a rug over a partition whose south gap is 24.2 in (a route passes): read 35.26 ft; with it floor, 40.56 ft
    g = 24.2 / 12

    def desc(obs):
        k = room("k", rect(0, 0, 40, 20), use="other", lockable=False)
        k["obstructions"] = [_solid([(30, 0), (30.5, 0), (30.5, 1), (30, 1)]),
                             _solid([(30, 1 + g), (30.5, 1 + g), (30.5, 19.2), (30, 19.2)])] + obs
        return description([k], [door("x", (24, 20.25), (1, 0), ("k", "outside"), exit_id="x")])
    assert _held(desc([_piece("Rug", [(28, 0), (40, 0), (40, 20), (28, 20)])]), desc([]))


def test_a_rug_across_an_opening_never_shortens_the_common_path():
    # two exits reached through an alcove's opening: a 2D rug across the opening read as solid split the routes at once
    # (3.59 ft); were it floor, they part only past it (30.41 ft). The common path isn't bounded so: needs review
    def desc(obs):
        k = room("k", rect(0, 0, 40, 40), use="other", lockable=False)
        k["obstructions"] = [_solid([(0, 9.75), (15.25, 9.75), (15.25, 10.25), (0, 10.25)]),
                             _solid([(14.75, 10.25), (15.25, 10.25), (15.25, 19.75), (14.75, 19.75)]),
                             _solid([(0, 19.75), (10, 19.75), (10, 20.25), (0, 20.25)]),
                             _solid([(13.5, 19.75), (15.25, 19.75), (15.25, 20.25), (13.5, 20.25)])] + obs
        return description([k], [door("a1", (-0.25, 18), (0, 1), ("k", "outside"), exit_id="e1"),
                                 door("a2", (-0.25, 12), (0, 1), ("k", "outside"), exit_id="e2"),
                                 door("n1", (2.5, 40.25), (1, 0), ("k", "outside"), exit_id="e1"),
                                 door("s2", (2.5, -0.25), (1, 0), ("k", "outside"), exit_id="e2")])
    got = measure(desc([_piece("Rug", [(9, 19), (14.5, 19), (14.5, 21), (9, 21)])]))["parts"]["story"][0]
    assert "common_path_of_travel" not in got["measures"]
    said = str(got["not_measured"]["common_path_of_travel"])
    assert "common path isn't bounded" in said and 'Furniture "Rug", drawn in plan alone' in said and "draw it in 3D" in said


def test_a_2d_chair_beside_a_table_is_measured():
    # a 1.5 ft 2D chair 1 ft from a 2D table: measured, at least the greatest route with both floor
    def desc(obs):
        k = room("k", rect(0, 0, 24, 16), use="other", lockable=False)
        k["obstructions"] = obs
        return description([k], [door("x", (-0.25, 4), (0, 1), ("k", "outside"), exit_id="x")])
    chair = _piece("Chair", [(11, 2.5), (12.5, 2.5), (12.5, 4), (11, 4)])
    got = measure(desc([chair, _piece("Table", [(10, 5), (16, 5), (16, 9), (10, 9)])]))["parts"]["story"][0]
    assert got["measures"]["egress_travel_distance"] >= _travel(desc([]))["greatest_sample"]


def _in(*pts):
    return [[x / 12, y / 12] for x, y in pts]


def _box(x0, y0, x1, y1):
    return {"outline": _in((x0, y0), (x1, y0), (x1, y1), (x0, y1)), "kind": "casework", "fixed": True}


def _plan(name, *pts):
    p = _in(*pts)
    return {"name": name, "fills": [], "kind": "furniture", "fixed": False,
            "plan_lines": [{"points": [p[i], p[(i + 1) % len(p)]], "style": "Furniture", "solid": True}
                           for i in range(len(p))]}


def _one(outline, obs, exit_at):
    k = room("k", _in(*outline), use="other", lockable=False)
    k["obstructions"] = obs
    return description([k], [door("x", (exit_at[0] / 12, exit_at[1] / 12), (0, 1), ("k", "outside"), exit_id="x")])


def test_a_rug_shut_behind_posts_is_never_bounded_by_a_walk_between_them():
    # round 2's skeptic: a rug's east part behind posts 4 in apart (no route between them) was bounded by a walk through
    # the gap (307 in); with the rug floor, its route goes out east and round (393 in)
    outline = [(0, 0), (320, 0), (320, 100), (0, 100)]
    fixed = [_box(198, 0, 202, 2), _box(198, 6, 202, 20), _box(198, 20, 280, 24)]
    rug = _plan('Furniture "Rug"', (150, 0), (280, 0), (280, 20), (150, 20))
    assert _held(_one(outline, fixed + [rug], (-3, 50)), _one(outline, fixed, (-3, 50)))


def test_a_corner_of_the_next_room_under_a_rug_keeps_its_ring():
    # round 2's skeptic: room b's wall corner lies on room a's straight wall, under a's rug: a route passed 3 in from it
    # through a gap it shuts (24.71 ft); with the rug floor, 39.20 ft
    def two(with_rug):
        a = room("a", _in((100, 0), (200, 0), (200, 110), (100, 110)), use="other", lockable=False, pass_through=True)
        b = room("b", _in((200, 40), (420, 40), (420, 160), (200, 160)), use="other", lockable=False, pass_through=True)
        a["obstructions"] = [_plan('Furniture "Rug"', (100, 0), (200, 0), (200, 82), (100, 82))] if with_rug else []
        b["obstructions"] = [_box(215, 58, 400, 62)]
        return description([a, b], [door("x", (300 / 12, 37 / 12), (1, 0), ("b", "outside"), exit_id="x")],
                           passages=[(("a", "b"), _in((200, 40), (200, 110)))])
    assert _held(two(True), two(False))


def test_overlapping_pieces_keep_clear_of_posts_far_from_their_overlap():
    # round 2's skeptic: a runner crossing a line of posts (14 in apart) overlaps a rug in the far corner (45.80 ft
    # read); with both floor, 48.08 ft
    outline = [(0, 0), (400, 0), (400, 300), (0, 300)]
    posts = [_box(198, y, 202, y + 4) for y in range(0, 200, 18)]
    runner = _plan('Furniture "Runner"', (150, 0), (400, 0), (400, 60), (150, 60))
    rug = _plan('Furniture "Rug"', (250, 0), (400, 0), (400, 100), (250, 100))
    assert _held(_one(outline, posts + [rug, runner], (-3, 20)), _one(outline, posts, (-3, 20)))


def test_every_corner_under_a_piece_is_a_ring_while_it_is_solid():
    # each world samples only its piece's own room, so routes from the next room along a rug's edge must keep clear of
    # the corners the rug hides (a column's, the next room's wall corner, a crossing): floor.region rings them
    k = room("k", rect(0, 0, 24, 16), use="other", lockable=False, holes=[rect(16, 4, 17, 5)])
    k["obstructions"] = [_piece("Rug", [(14, 2), (20, 2), (20, 8), (14, 8)])]
    story = next(iter(read(description([k], [door("x", (-0.25, 4), (0, 1), ("k", "outside"), exit_id="x")])).stories.values()))
    from model_measurement.routes.floor import region
    rings = region(story, ["k"]).rings
    for corner in [(16, 4), (17, 4), (17, 5), (16, 5)]:
        assert any(math.dist(c, (corner[0] * FT, corner[1] * FT)) < 1e-6 for c in rings), corner


def test_a_rug_in_a_room_the_routes_cross_leaves_every_common_path_needing_review():
    # round 3's skeptic: a rug in an alcove the routes to both exits cross, in front of its door, read as solid let the
    # routes part at once (2.21 ft); were it floor, they part beyond the door (30.43 ft). Any room's piece stops it
    def desc():
        k = room("k", [(0, 0), (40, 0), (40, 40), (0, 40), (0, 20.25), (15.25, 20.25), (15.25, 9.75), (0, 9.75)],
                 use="other", lockable=False)
        b = room("b", rect(0, 10.25, 14.75, 19.75), use="other", lockable=False, pass_through=True, not_occupied=True)
        b["obstructions"] = [_piece("Rug", [(9, 18), (14.5, 18), (14.5, 19.75), (9, 19.75)])]
        return description([k, b], [door("a1", (-0.25, 18), (0, 1), ("b", "outside"), exit_id="e1"),
                                    door("a2", (-0.25, 12), (0, 1), ("b", "outside"), exit_id="e2"),
                                    door("n1", (2.5, 40.25), (1, 0), ("k", "outside"), exit_id="e1"),
                                    door("s2", (2.5, -0.25), (1, 0), ("k", "outside"), exit_id="e2"),
                                    door("d", (11.75, 20), (1, 0), ("b", "k"))])
    got = measure(desc())["parts"]
    for name in ("common_path_of_travel", "common_path_of_travel_occupied"):
        assert name not in got["story"][0]["measures"], name
    assert all("space_common_path" not in p["measures"] for p in got["space"])


def test_a_door_only_a_rug_shuts_is_never_left_out_of_the_room_door_figure():
    # round 3's skeptic: room r's second door opens onto a rug in the room beyond; read as solid it reached no exit and
    # was left out (30.93 ft); were the rug floor, 110 ft through it
    r = room("r", rect(0, 0, 20, 15), use="other")
    c = room("c", rect(-20, 15.5, 40, 23.5))
    q = room("q", rect(20.5, 0, 130, 15), use="other", pass_through=True)
    q["obstructions"] = [_piece("Rug", [(20.5, 4), (24, 4), (24, 11), (20.5, 11)])]
    d = description([r, c, q], [door("d", (10, 15.25), (1, 0), ("r", "c")), door("d2", (20.25, 7.5), (0, 1), ("r", "q")),
                                door("w", (-20.25, 19.5), (0, 1), ("c", "outside"), exit_id="A"),
                                door("e", (130.25, 7.5), (0, 1), ("q", "outside"), exit_id="B")])
    assert measure(d)["parts"]["story"][0]["measures"].get("egress_travel_from_room_door", math.inf) >= 110.0 - 1e-6


def test_whole_foot_furniture_on_a_rug_is_measured():
    # round 3's skeptic: a sofa's corner ring cut at both 0 and 2 pi read as a full arc inside a chair's ring: the
    # travel figure stopped (inside_ring) where it measures 35.79 ft
    k = room("k", rect(0, 0, 30, 20), use="other", lockable=False)
    k["obstructions"] = [_piece("Rug", [(3, 3), (15, 3), (15, 12), (3, 12)]), _piece("Sofa", [(4, 2), (13, 2), (13, 5), (4, 5)]),
                         _piece("Chair", [(2, 6), (5, 6), (5, 9), (2, 9)])]
    got = measure(description([k], [door("x", (-0.25, 17), (0, 1), ("k", "outside"), exit_id="x")]))["parts"]["story"][0]
    assert got["measures"]["egress_travel_distance"] >= 35.7


def test_more_sets_of_pieces_than_are_measured_again_need_review():
    # each set of pieces over a face is a measure of its own: past 6 in a room, needs review, never minutes
    k = room("k", rect(0, 0, 30, 20), use="other", lockable=False)
    k["obstructions"] = [_piece(f"Chair {i}", [(2 + 3 * i, 2), (4 + 3 * i, 2), (4 + 3 * i, 4), (2 + 3 * i, 4)]) for i in range(7)]
    got = measure(description([k], [door("x", (-0.25, 17), (0, 1), ("k", "outside"), exit_id="x")]))["parts"]["story"][0]
    assert "egress_travel_distance" not in got["measures"]
    assert "more than the 6" in str(got["not_measured"]["egress_travel_distance"])


def test_a_pocket_a_rug_may_open_is_never_bounded_by_its_walk_out():
    # round 4's skeptic: a partition with two 20-in gaps (a walk, no route); a rug closes its east end. With the rug
    # solid the strip behind is a pocket, bounded by the walk out through a gap (66.97 ft); were it floor, the strip
    # routes round the east end (77.56 ft): with such a piece on the story, a pocket needs review. Two touching rugs that
    # open it only together, likewise (65.01 ft)
    fixed = [_box(0, 100, 60, 104), _box(80, 100, 300, 104), _box(320, 100, 440, 104)]
    outline = [(0, 0), (480, 0), (480, 160), (0, 160)]
    rug = _plan('Furniture "Rug"', (430, 92), (480, 92), (480, 112), (430, 112))
    assert _held(_one(outline, fixed + [rug], (-3, 30)), _one(outline, fixed, (-3, 30)))
    ell = [(0, 0), (520, 0), (520, 100), (480, 100), (480, 160), (0, 160)]
    a = _plan('Furniture "Rug A"', (430, 92), (460, 92), (460, 112), (430, 112))
    b = _plan('Furniture "Rug B"', (460, 92), (480, 92), (480, 112), (460, 112))
    assert _held(_one(ell, fixed + [a, b], (-3, 30)), _one(ell, fixed, (-3, 30)))


def test_a_pocket_in_the_next_room_a_rug_may_open_needs_review():
    # round 4's skeptic: the rug is in room b, the pocket it may open in room a beyond a passage (49.20 ft read, 68.10
    # ft were it floor): any pocket with such a piece on the story needs review
    def desc(with_rug):
        b = room("b", rect(0, 0, 8, 8), use="other", lockable=False, pass_through=True)
        a = room("a", rect(8, 0, 40, 8), use="other", lockable=False, pass_through=True)
        a["obstructions"] = [_solid(rect(8, 5.75, 8.5, 6.25)), _solid(rect(8.5 + 10 / 12, 5.75, 39.2, 6.25))]
        b["obstructions"] = [_piece("Rug", rect(6.5, 6.0, 8, 8))] if with_rug else []
        return description([b, a], [door("x", (40.25, 2.5), (0, 1), ("a", "outside"), exit_id="x")],
                           passages=[(("a", "b"), [(8, 0), (8, 8)])])
    assert _held(desc(True), desc(False))


def test_a_piece_never_hides_floor_on_no_slab():
    # an opening in the floor under a 2D rug: the rug may be floor, so the opening isn't hidden by it: left out
    k = room("k", rect(0, 0, 24, 16), use="other", lockable=False, unconfirmed=[rect(20, 0, 24, 4)],
             floor_unconfirmed_why="an opening")
    k["obstructions"] = [_piece("Rug", rect(19, 0, 24, 5))]
    d = description([k], [door("x", (-0.25, 14), (0, 1), ("k", "outside"), exit_id="x")])
    assert "isn't walked" in next(iter(read(d).stories.values())).left_out["k"]
    assert "egress_travel_distance" not in measure(d)["parts"]["story"][0]["measures"]


def test_an_appliance_drawn_as_a_box_with_its_x_is_that_box():
    # GOD-14 (e), Ben's "it thinks a refrigerator is a hole in the ground": a refrigerator drawn in plan alone as a
    # 36 by 30 in box with an X corner to corner (an appliance's mark), category equipment, was refused as maybe floor
    # (a line inside a piece 24 in or more across). The box is the refrigerator: read, walked round, and (a piece drawn
    # in plan alone) measured taken as floor too. Fails if the exception is undone.
    box = [(26, 0), (29, 0), (29, 2.5), (26, 2.5)]
    x = [_line(box[0], box[2]), _line(box[1], box[3])]
    fridge = _kitchen(_ring(box) + x, name='Specialty Equipment "Refrigerator"', kind="equipment")
    k = _room(fridge)
    assert k is not None
    assert len(k.obstructions) == 1 and abs(k.obstructions[0].area - 3 * 2.5 * FT * FT) < 1e-6
    assert [n for n, _ in k.plan_pieces] == ['Specialty Equipment "Refrigerator" drawn in plan alone']
    assert "egress_travel_distance" in measure(fridge)["parts"]["story"][0]["measures"]
    # the X drawn as four strokes meeting at the middle: the same
    mid = (27.5, 1.25)
    split = [_line(c, mid) for c in box]
    assert _room(_kitchen(_ring(box) + split, kind="equipment")) is not None


def test_only_equipments_own_x_is_read_so():
    # the exception is narrow: a plumbing fixture's or casework's X (a curbless shower's, to its drain) still refuses;
    # so does equipment with anything else inside (a swing, one diagonal alone, a fill), or a shape that isn't a box
    box = [(26, 0), (29, 0), (29, 2.5), (26, 2.5)]
    x = [_line(box[0], box[2]), _line(box[1], box[3])]
    refused = Stop("symbol_face_may_be_floor", name='Casework "Kitchen"', room="k").reason
    for kind in ("fixture", "casework", "furniture"):
        assert _story(_kitchen(_ring(box) + x, kind=kind)).left_out["k"] == refused, kind
    swing = [_line((26.5, 1.25), (28.5, 1.25), style="Door Swing")]
    one = [_line(box[0], box[2])]
    for inside in (x + swing, one, x + [_line((26.5, 0.5), (26.5, 2))]):
        assert _story(_kitchen(_ring(box) + inside, kind="equipment")).left_out["k"] == refused
    assert _story(_kitchen(_ring(box) + x, fills=[[rect(26.5, 0.5, 27, 1)]], kind="equipment")).left_out["k"] == refused
    # an L of equipment crossed corner to corner (six corners): no box, refused
    ell = [(20, 0), (29, 0), (29, 5), (27, 5), (27, 2), (20, 2)]
    assert _story(_kitchen(_ring(ell) + [_line(ell[0], ell[2])], kind="equipment")).left_out["k"] == refused


# GOD-14 review round 1: what stands off the floor over floor nothing reaching the floor stands on (a wall-hung
# lavatory, a grab bar) refused the room, so most bathrooms went unmeasured. The reader now sends that part of it
# `hung` (in convex pieces, one element's sharing its id): walked round, and measured taken as floor too, as a piece
# drawn in plan alone, so the floor under it is sampled and no route passes through it shorter than with it solid


def _hung(name, uid, *pieces):
    return [{"outline": [list(q) for q in piece], "kind": "fixture", "fixed": True, "name": name, "hung": uid}
            for piece in pieces]


# a wall-hung double lavatory 4 by 2.5 ft in the far corner of a 24 by 16 ft bathroom, sent as two convex pieces (cut
# where the reader's exact geometry cut it), and a grab bar 1.5 in deep along the wall beside it
LAV = _hung('Plumbing Fixtures "Lavatory"', "lav", rect(20, 0, 22, 2.5), rect(22, 0, 24, 2.5))
BAR = _hung('Specialty Equipment "Grab Bar"', "bar", rect(16, 0, 19.5, 0.125))


def test_a_wall_hung_lavatory_is_measured_under_never_hidden():
    # the corner under the lavatory is the most remote point of the floor (28 ft and more out): the figure covers it,
    # from the lavatory taken as floor. Fails if a hung piece is read as a plain obstruction again (the corner hidden:
    # the figure falls short of it) or the room is refused (no figure)
    bare = _travel(_plain(24, 16, 14, []))
    assert bare["at"] == [24.0, 0.0]
    k = _room(_plain(24, 16, 14, [], LAV + BAR))
    assert k is not None
    # one piece an element, whatever pieces it came in: one world each, never one a convex piece
    assert sorted(n for n, _ in k.plan_pieces) == ['Plumbing Fixtures "Lavatory" hung over its floor',
                                                   'Specialty Equipment "Grab Bar" hung over its floor']
    lav = next(p for n, p in k.plan_pieces if "Lavatory" in n)
    assert abs(lav.area - 4 * 2.5 * FT * FT) < 1e-6
    got = _travel(_plain(24, 16, 14, [], LAV + BAR))
    assert got["figure"] >= bare["greatest_sample"]
    assert got["from"] == 'the Plumbing Fixtures "Lavatory" hung over its floor, taken as floor'
    # the same lavatory read as a plain obstruction (solid only) hides the corner: the figure falls short of it
    solid = [{k2: v for k2, v in o.items() if k2 not in ("hung", "name")} for o in LAV + BAR]
    assert _travel(_plain(24, 16, 14, [], solid))["figure"] < bare["greatest_sample"]


def test_a_hung_piece_is_walked_round_with_it_solid():
    # never a route through it shorter than with it solid: a lavatory hung across the way from the far corner to the
    # door (a wall of it, 1 ft deep, 18 ft long, from the north wall): the solid world's figure is the route round it,
    # and the figure is at least that. Fails if a hung piece is left out of the obstructions (taken as floor alone)
    wall = _hung('Casework "Counter"', "c", rect(12, 1.5, 13, 16))
    solid = [{k2: v for k2, v in o.items() if k2 not in ("hung", "name")} for o in wall]
    assert _travel(_plain(24, 16, 14, [], wall))["figure"] >= _travel(_plain(24, 16, 14, [], solid))["figure"] - 1e-9
    k = _room(_plain(24, 16, 14, [], wall))
    assert len(k.obstructions) == 1 and abs(k.obstructions[0].area - 14.5 * FT * FT) < 1e-6


# GOD-14 review round 2: a hung piece with a hole (an island countertop overhanging its base on every side) was never
# taken as floor once the room held a second piece: remote._cover_sets noded the pieces' outlines alone, so the
# countertop's one face had its middle point in the hole, over no piece, and the floor under the overhang went unsampled
# (26.91 ft read; 30.40 ft with the countertop floor)

BASE = [{"outline": [list(q) for q in rect(20, 1, 23, 4)], "kind": "casework", "fixed": True}]
TOP = _hung('Casework "Countertop"', "top", rect(19, 0, 24, 1), rect(19, 4, 24, 5), rect(19, 1, 20, 4), rect(23, 1, 24, 4))


def test_a_countertop_round_its_base_is_taken_as_floor_beside_another_piece():
    # fails if _cover_sets nodes the pieces' outlines alone again (26.91 ft, the countertop in no set)
    from model_measurement.routes.remote import _cover_sets
    desc = _plain(24, 16, 14, [], BASE + TOP + _hung('Specialty Equipment "Grab Bar"', "bar", rect(5, 15.875, 8, 16)))
    k = _room(desc)
    assert any(p.interiors for _, p in k.plan_pieces)                       # the countertop: a ring round its base
    assert any("Countertop" in names for names, _ in _cover_sets(k))
    truth = _travel(_plain(24, 16, 14, [], BASE))["figure"]                  # the countertop floor: 30.40 ft
    assert truth > 30.3
    assert _travel(desc)["figure"] >= truth - 1e-9


def _faces_lost(monkeypatch, lost):
    """remote._cover_sets with the faces `lost` picks dropped from what polygonize gives: as if they were never made."""
    import shapely
    from shapely.geometry import GeometryCollection
    real = shapely.polygonize
    monkeypatch.setattr(shapely, "polygonize", lambda lines: GeometryCollection(
        [g for g in real(lines).geoms if not lost(g)]))


def _stops(room):
    from model_measurement.routes import remote
    try:
        remote._cover_sets(room)
    except Stop as s:
        assert s.key == "plan_piece_faces"
        return True
    return False


def test_every_piece_is_wholly_in_the_faces_it_is_taken_as_floor_over(monkeypatch):
    # the guard: were the faces ever to miss part of a piece (the countertop's ring, 1 ft wide, never made a face), the
    # figure stops rather than leave that part solid in every world. Fails if the guard is taken out
    k = _room(_plain(24, 16, 14, [], BASE + TOP + _hung('Specialty Equipment "Grab Bar"', "bar", rect(5, 15.875, 8, 16))))
    assert not _stops(k)
    _faces_lost(monkeypatch, lambda g: len(g.interiors) > 0)
    assert _stops(k)


def test_the_guard_stops_for_a_strip_a_person_may_stand_in_never_a_hair(monkeypatch):
    # review round 3: what the guard ignores is never wider than 1/16 in. Two pieces whose edges are 1/8 in apart cut a
    # strip 1/8 in wide (a face of one piece alone): lost, the figure stops; 1/32 in apart, a hair: lost, it doesn't.
    # Fails if the guard ignores more than 1/16 in, or trips on less
    for gap, stops in ((0.125, True), (1 / 32, False)):
        k = _room(_plain(24, 16, 14, [], _hung("A", "a", rect(10, 0, 12, 2)) + _hung("B", "b", rect(10, 0, 12 - gap / FT, 2))))
        with monkeypatch.context() as m:
            _faces_lost(m, lambda g: g.area < 0.2 * 2 * FT)       # the strip alone (2 ft long, under 0.2 in wide)
            assert _stops(k) is stops, gap


def test_a_face_is_named_for_the_piece_holding_most_of_it(monkeypatch):
    # review round 4: a face's representative point may lie in a hair of another piece. Here the one face over a grab
    # bar (0.12 in deep, its whole area) also takes a spike 0.006 in wide of the cabinet beside it, up 12 in: the face's
    # point lies in the spike, in the cabinet, while nearly all its area is the bar's. It is named for the bar alone, so
    # the bar is taken as floor (its own world) and the cabinet in another. Fails if a face is named by its point again
    # (the bar in no world: the guard stops)
    import shapely
    from shapely.geometry import GeometryCollection, box
    from model_measurement.routes import remote
    k = _room(_plain(24, 16, 14, [], _hung("Bar", "a", rect(10, 0, 12, 0.01)) + _hung("Cabinet", "b", rect(12, 0, 14, 2))))
    bar = next(p for n, p in k.plan_pieces if n.startswith("Bar"))
    cab = next(p for n, p in k.plan_pieces if n.startswith("Cabinet"))
    spike = box(12 * FT, 0, 12 * FT + 0.006, 12)
    face = bar.union(spike)
    assert cab.covers(face.representative_point())            # the point named the cabinet
    monkeypatch.setattr(shapely, "polygonize", lambda lines: GeometryCollection([face, cab.difference(spike)]))
    assert sorted(names for names, _ in remote._cover_sets(k)) == ["Bar hung over its floor", "Cabinet hung over its floor"]


def _turned(desc, angle, origin):
    """The description turned by `angle` (radians) about (0, 0) and moved to `origin` (ft): a building on survey axes."""
    import copy
    c, s = math.cos(angle), math.sin(angle)

    def at(q):
        return [c * q[0] - s * q[1] + origin[0], s * q[0] + c * q[1] + origin[1]]
    d = copy.deepcopy(desc)
    for r in d["rooms"]:
        r["floor"] = [at(q) for q in r["floor"]]
        r["holes"] = [[at(q) for q in h] for h in r["holes"]]
        r["floor_unconfirmed"] = [[at(q) for q in u] for u in r["floor_unconfirmed"]]
        for o in r["obstructions"]:
            if "outline" in o:
                o["outline"] = [at(q) for q in o["outline"]]
            for line in o.get("plan_lines", []):
                line["points"] = [at(q) for q in line["points"]]
    for dr in d["doors"]:
        dr["plan"]["centre"] = at(dr["plan"]["centre"])
        a = dr["plan"]["along"]
        dr["plan"]["along"] = [c * a[0] - s * a[1], s * a[0] + c * a[1]]
    return d


def _cabinet(dx0, dx1):
    """A wall cabinet sent hung over a base cabinet drawn in plan alone whose ends are dx0, dx1 ft short of its own."""
    base = {"name": 'Casework "Base"', "plan_lines": _ring([(12 - dx0, 0), (16 - dx1, 0), (16 - dx1, 2), (12 - dx0, 2)]),
            "fills": [], "kind": "casework", "fixed": True}
    return _plain(24, 16, 14, [], _hung('Casework "Wall cabinet"', "up", rect(12, 0, 16, 1)) + [base])


def test_edges_that_nearly_meet_in_a_turned_building_never_stop_the_figure():
    # review round 3: a wall cabinet hung over a base drawn in plan alone, their ends a hair apart in a turned building:
    # a face thinner than a hair was named for the wrong piece and the guard stopped a room measured before (28.08 ft)
    from model_measurement.routes import remote
    d = _turned(_cabinet(3.818e-5, 2.916e-5), 4.504063832744122, (-279.58013228212656, 97.92770194943279))
    remote._cover_sets(_room(d))
    assert "egress_travel_distance" in measure(d)["parts"]["story"][0]["measures"]


def test_no_turn_nor_hair_between_edges_stops_the_cover_sets():
    # the sweep: 200 turned and moved buildings, the base's ends up to 1e-3 ft (0.012 in) off the cabinet's: none stops
    import random
    rng = random.Random(14)
    for _ in range(200):
        d = _turned(_cabinet(rng.uniform(-1e-3, 1e-3), rng.uniform(-1e-3, 1e-3)), rng.uniform(0, 2 * math.pi),
                    (rng.uniform(-5000, 5000), rng.uniform(-5000, 5000)))
        assert not _stops(_room(d))


def test_a_hung_piece_is_said_as_what_it_is():
    # review round 2: a stop raised for a hung 3D element told the architect to "draw it in 3D", calling it "drawn in
    # plan alone". Each piece is said as what it is, with advice that fits it. Fails if the words go back to one kind
    hung = _room(_plain(24, 16, 14, [], LAV))
    drawn = _room(_plain(24, 16, 14, _ring([(12, 0), (24, 0), (24, 9), (12, 9)])))
    both = _room(_plain(24, 16, 14, _ring([(2, 6), (6, 6), (6, 9), (2, 9)]), LAV))
    for key, blanks in [("plan_piece_pocket", {}), ("plan_piece_unbounded", {}), ("plan_piece_common_path", {}),
                        ("plan_piece_many", {"name": "k", "n": 7, "most": 6})]:
        plural = key == "plan_piece_many"
        said = Stop(key, **blanks, **plan_piece_words([hung], plural=plural)).reason
        assert "drawn in plan alone" not in said and "in 3D" not in said, said
        assert "hung off the floor" in said and "nothing needs redrawing" in said, said
        said = Stop(key, **blanks, **plan_piece_words([drawn], plural=plural)).reason
        assert "drawn in plan alone" in said and "in 3D" in said and "hung" not in said, said
        said = Stop(key, **blanks, **plan_piece_words([both], plural=plural)).reason
        assert "drawn in plan alone" in said and "hung off the floor" in said and "nothing needs redrawing" in said
    # raised from the route code itself: a room with 7 hung grab bars, each its own set, more than the 6 measured
    bars = [o for i in range(7) for o in _hung(f'Specialty Equipment "Bar {i}"', f"b{i}", rect(1 + 3 * i, 15.875, 3 + 3 * i, 16))]
    got = measure(_plain(24, 16, 14, [], bars))["parts"]["story"][0]
    said = str(got["not_measured"]["egress_travel_distance"])
    assert "more than the 6" in said and "hung off the floor" in said and "in 3D" not in said, said


def test_a_stop_names_the_pieces_it_holds_in_plain_words():
    # the live eval of GOD-14 (P3): the stop named a fixed example ("a wall-hung sink, a grab bar") whatever the room
    # held, said "over one another" of separate pieces, asked "a person checks the floor under them" though the model
    # shows that floor, and said "floor nothing standing on the floor is under". Each pinned: fails if any comes back
    said = Stop("plan_piece_unbounded", **plan_piece_words([_room(_plain(24, 16, 14, [], LAV))])).reason
    assert 'Plumbing Fixtures "Lavatory"' in said and "over open floor" in said, said
    bars = [o for i in range(7) for o in _hung(f'Specialty Equipment "Bar {i}"', f"b{i}", rect(1 + 3 * i, 15.875, 3 + 3 * i, 16))]
    said = str(measure(_plain(24, 16, 14, [], bars))["parts"]["story"][0]["not_measured"]["egress_travel_distance"])
    assert 'Specialty Equipment "Bar 0"' in said and "and 4 more" in said, said
    for words in ("a wall-hung sink", "a grab bar", "over one another", "a person checks the floor",
                  "nothing standing on the floor"):
        assert words not in said, (words, said)


def test_a_hung_region_is_read_less_its_holes():
    # the live eval of GOD-14 (P1): the add-in now sends an element's bare floor as one region with holes (where its
    # legs stand), never one piece per triangle. The hole is read out of the piece: what is taken as floor is the
    # region's floor alone, never the leg's footprint. Fails if `holes` is ignored (a piece over the leg: the room's
    # plan piece 8 sq ft, not 7.75; read in inches)
    bench = [{"outline": [list(q) for q in rect(12, 4, 16, 6)], "holes": [[list(q) for q in rect(13, 4.5, 13.5, 5)]],
              "kind": "furniture", "fixed": True, "name": 'Furniture "Bench"', "hung": "bench"}]
    pieces = _room(_plain(24, 16, 14, [], bench)).plan_pieces
    assert len(pieces) == 1 and abs(pieces[0][1].area - 7.75 * 144) < 1e-6 and len(pieces[0][1].interiors) == 1, pieces
    # a union's rings as the add-in may send them: a seam hole of no area, a spike where the ring turns back on itself.
    # Read as the area they enclose, never refused (the live eval's rooms, replayed joined: 6 of 10 stopped so)
    bench[0]["holes"] = [[list(q) for q in rect(13, 4.5, 13.5, 5)], [[14, 5], [15, 5], [14.5, 5]]]
    bench[0]["outline"] = [[12, 4], [16, 4], [16, 6], [16, 7], [16, 6], [12, 6]]
    pieces = _room(_plain(24, 16, 14, [], bench)).plan_pieces
    assert len(pieces) == 1 and abs(pieces[0][1].area - 7.75 * 144) < 1e-6, pieces
    bench[0]["holes"] = "a leg"
    assert _room(_plain(24, 16, 14, [], bench)) is None                  # its holes not a list: the room isn't read
