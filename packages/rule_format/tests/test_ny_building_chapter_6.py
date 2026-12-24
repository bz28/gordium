"""Chapter 6 of the 2025 Building Code of New York State, Table 601's ratings of building elements (Chapters 5 and 6's
B4, docs/decisions/2026-12-15_ny_building_chapters_5_6.md): every cell walked against its rule, and the measures read
from the description's walls and floors (design_checker/element_ratings.py). Never a pass the table doesn't allow;
a fail only on an element the model marks bearing (or a floor above the lowest story) read under the cell."""
import pytest

from rule_format import parts
from rule_format.rulebook import REPO, Context, load

NY = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
TYPES = ("IA", "IB", "IIA", "IIB", "IIIA", "IIIB", "IV-A", "IV-B", "IV-C", "IV-HT", "VA", "VB")
# Table 601 (p.154), typed from the page image: HT is heavy timber (2304.11), never hours; note a on IA's and IB's
# interior bearing walls (an hour less supporting a roof only); note g on IV-HT's (1/HT)
TABLE_601 = {"exterior": "3 2 1 0 2 2 3 2 2 2 1 0", "interior": "3 2 1 0 1 0 3 2 2 HT 1 0",
             "floor": "2 2 1 0 1 0 2 2 2 HT 1 0"}
RULES = {"exterior": ("general.bc_table_601_exterior_bearing_walls", "table_601_exterior_walls_least_hours",
                      "table_601_exterior_bearing_walls_least_hours"),
         "interior": ("general.bc_table_601_interior_bearing_walls", "table_601_interior_walls_least_hours",
                      "table_601_interior_bearing_walls_least_hours"),
         "floor": ("general.bc_table_601_floor_construction", "table_601_floors_least_hours",
                   "table_601_upper_floors_least_hours")}
NOTE_A = {"IA": 2, "IB": 1}


@pytest.fixture(scope="module")
def rules():
    return {r["id"]: r for r in load(NY / "5_building_code_rules/drafted/general/chapter_06.yaml")["rules"]}


@pytest.fixture(scope="module")
def ctx():
    return Context.for_jurisdiction(NY)


def _row(rule, given, ctx):
    [row] = parts.rows(rule, {"story": [{"id": "p1", "measures": {}}]}, given, ctx.allowed())
    return row["outcome"]


@pytest.mark.parametrize("element", sorted(TABLE_601))
def test_every_cell_of_table_601_is_its_columns_rating(element, rules, ctx):
    rid, every, marked = RULES[element]
    rule = rules[rid]
    for kind, cell in zip(TYPES, TABLE_601[element].split()):
        def got(all_=None, read=None):
            given = {"construction_type": kind}
            if all_ is not None:
                given[every] = all_
            if read is not None:
                given[marked] = read
            return _row(rule, given, ctx)
        if cell == "HT":
            assert got(9, 9) == "needs_review" and got(0, 0) == "needs_review", kind
            continue
        c = int(cell)
        if c == 0:
            assert got() == "pass" and got(0, 0) == "pass", kind          # the column asks no rating
            continue
        fails = NOTE_A.get(kind, c) if element == "interior" else c
        assert got(c, c) == "pass", kind
        assert got(c, None) == "pass", kind                              # every element at the column: whichever bear
        assert got(c - 0.5, None) == "needs_review", kind                # not every element: which bear isn't known
        assert got(None, None) == "needs_review", kind                   # nothing read
        assert got(0, fails - 0.25) == "fail", kind                      # one marked bearing read under it
        if fails < c:
            assert got(0, c - 0.5) == "needs_review", kind               # note a: a roof only, an hour less
        assert got(0, c) == "needs_review", kind                         # the bearing ones read at it, others not
    for given in ({}, {"construction_type": "mixed", every: 9, marked: 9}):
        assert _row(rule, given, ctx) == "needs_review"


def test_the_frame_is_a_persons_check_where_its_column_asks_a_rating(rules, ctx):
    rule = rules["general.bc_602_1_primary_structural_frame"]
    assert rule["kind"] == "flag"
    for kind in TYPES:
        want = "not_applicable" if kind in ("IIB", "IIIB", "VB") else "needs_review"
        assert _row(rule, {"construction_type": kind}, ctx) == want, kind
    assert _row(rule, {}, ctx) == "needs_review"
    assert _row(rule, {"construction_type": "mixed"}, ctx) == "needs_review"


# Table 601's roof construction row (p.154), typed from the page image: note b on IA, b and c on IB, IIA, IIIA
# and VA, c on IIB; none on IV's
ROOF_601 = "1.5 1 1 0 1 0 1.5 1 1 HT 1 0"


def test_every_cell_of_the_roof_row_passes_at_its_rating_and_never_fails(rules, ctx):
    """GOD-100: the roofs' ratings are read (Gordium: Roof fire rating). A roof at its column's rating passes; under it
    is a person's check, never a fail (note b: 20 ft above the floor below needs no protection; note c: heavy timber)."""
    rule = rules["general.bc_table_601_roof_construction"]
    assert rule["kind"] == "rule"
    for kind, cell in zip(TYPES, ROOF_601.split()):
        for hours in (None, 0, 0.5, 1, 1.5, 2):
            got = _row(rule, {"construction_type": kind, "table_601_roofs_least_hours": hours}
                       if hours is not None else {"construction_type": kind}, ctx)
            if cell == "0":
                want = "not_applicable"
            elif cell == "HT" or hours is None or hours < float(cell):
                want = "needs_review"
            else:
                want = "pass"
            assert got == want, (kind, hours)
    assert _row(rule, {"table_601_roofs_least_hours": 9}, ctx) == "needs_review"
    assert _row(rule, {"construction_type": "mixed", "table_601_roofs_least_hours": 9}, ctx) == "needs_review"


def test_the_roofs_least_is_measured_only_where_every_story_is_under_rated_roofs_or_floors(rules, ctx):
    """GOD-100: every roof's rating and every floor above the lowest story counts; a blank roof type, an in-place or
    imported roof, a floor above the lowest story with no rating, or a story whose roof isn't drawn as rated Roof or
    Floor elements leaves the least out, so the row is a person's check, never a pass."""
    from design_checker import element_ratings as er
    rule = rules["general.bc_table_601_roof_construction"]
    floors = [{"id": "slab", "fire_rating": None, "level": "L1"}, {"id": "f2", "fire_rating": "2 hr", "level": "L2"}]
    roof = {"id": "r", "level": "L2", "fire_rating": "1 hr", "type": "Roof 1hr", "faces": [[SQUARE]]}
    whole = _description([], floors, roofs=[roof])
    whole["fire_ratings"]["roofs_other"] = 0
    assert er.measures(whole)["table_601_roofs_least_hours"] == 1.0     # a slab on the ground needs none
    assert _rows_and_line(rule, whole, ctx)[0] == "pass"
    assert _rows_and_line(rule, whole, ctx, "IA")[0] == "needs_review"  # 1 1/2 asked: never a fail

    def left_out(change, words):
        d = _description([], floors, roofs=[dict(roof)])
        d["fire_ratings"]["roofs_other"] = 0
        change(d["fire_ratings"])
        assert "table_601_roofs_least_hours" not in er.measures(d), words
        outcome, line, _ = _rows_and_line(rule, d, ctx)
        assert outcome == "needs_review" and words in line, (words, line)

    left_out(lambda b: b["roofs"][0].update(fire_rating=None), "1 roof has no Gordium: Roof fire rating read")
    left_out(lambda b: b.update(roofs_other=1), "1 in-place or imported roof")
    left_out(lambda b: b.pop("roofs_other"), "the roofs that aren't Revit roofs weren't counted")
    left_out(lambda b: b["floors"][1].update(fire_rating=None), "a floor may be a roof")
    left_out(lambda b: b["roofs"][0].update(faces=[[_rect(0, 0, 10, 5)]]), "what is over L2 isn't all drawn")
    left_out(lambda b: b["roofs"][0].update(faces=None), "roof's outline wasn't read")
    left_out(lambda b: b.update(roofs=[]), "what is over L2 isn't all drawn")
    left_out(lambda b: b.pop("roofs"), "the roofs weren't read")
    # a lower floor's rating holds the least back (a floor that is a lower wing's roof is roof construction)
    low = _description([], [floors[0], dict(floors[1], fire_rating="30 min")], roofs=[roof])
    low["fire_ratings"]["roofs_other"] = 0
    assert er.measures(low)["table_601_roofs_least_hours"] == 0.5
    # review round 1: a Floor on a level marked Not a story (an attic's ceiling joists, or a flat roof drawn with the
    # floor tool) never covers the top story: an unread roof may stand over it
    flat = _description([], floors + [{"id": "attic", "fire_rating": "1 hr", "level": "R"}],
                        levels=(("L1", 0), ("L2", 10), ("R", 20)), stories=("L1", "L2"), roofs=[])
    flat["all_levels"][2]["not_a_story"] = True
    flat["fire_ratings"]["roofs_other"] = 0
    assert "table_601_roofs_least_hours" not in er.measures(flat)
    assert _rows_and_line(rule, flat, ctx)[0] == "needs_review"
    # with a rated Roof over it, it is measured (the attic floor counts in the least)
    flat["fire_ratings"]["roofs"] = [dict(roof, level="R")]
    assert er.measures(flat)["table_601_roofs_least_hours"] == 1.0
    # review round 1: roof construction may be a tall Generic Model or Mass (a bay's, a dormer's), whose rating isn't
    # read; or they weren't counted
    for tall, words in ((["g"], "1 Generic Model or Mass element 6 ft tall or more may be roof construction"),
                        (None, "the Generic Models and Masses weren't counted")):
        d = _description([], floors, roofs=[dict(roof)], generic_or_mass=tall)
        d["fire_ratings"]["roofs_other"] = 0
        assert "table_601_roofs_least_hours" not in er.measures(d), words
        assert words in _rows_and_line(rule, d, ctx)[1]
    # review round 1: 96% of the top story under rated roofs leaves 4% that may be an unread roof
    part = _description([], floors, roofs=[dict(roof, faces=[[_rect(0, 0, 10, 9.6)]])])
    part["fire_ratings"]["roofs_other"] = 0
    assert "table_601_roofs_least_hours" not in er.measures(part)
    # review round 3: an opening in a roof, a skylight or a dormer of any size, is never filled (a roof read only
    # round its edge passed): its own roof isn't read, so a person checks
    for hole in (_rect(4, 4, 6, 6), _rect(2, 2, 8, 8), _rect(0.2, 0.2, 9.8, 9.8)):
        open_ = _description([], floors, roofs=[dict(roof, faces=[[_rect(-1, -1, 11, 11), hole]])])
        open_["fire_ratings"]["roofs_other"] = 0
        assert "table_601_roofs_least_hours" not in er.measures(open_), hole
        assert "an opening in a roof, a skylight or a dormer, is a person's check" in _rows_and_line(rule, open_, ctx)[1]
    # review round 4: a 7 by 7 ft dormer's hole in the roof of a 100 by 100 ft story (0.49% of it) is a piece, never
    # passed; a curved edge's faceting, a sliver under an inch wide, is
    big = [[0, 0], [100, 0], [100, 100], [0, 100]]
    for hole, measured in (([[[-1, -1], [101, -1], [101, 101], [-1, 101]], _rect(40, 40, 47, 47)], False),
                           ([[[-1, -1], [101, -1], [101, 101], [-1, 101]]], True),
                           ([[[0, 0], [100, 0], [100, 99.95], [0, 100]]], True)):
        d = _description([], [dict(f, faces=[[big]]) for f in floors], roofs=[dict(roof, faces=[hole])])
        d["story_outlines"] = [{"level": i, "outer": big, "inner": big} for i in ("L1", "L2")]
        d["fire_ratings"]["roofs_other"] = 0
        assert ("table_601_roofs_least_hours" in er.measures(d)) is measured, hole
    # ...pinned from above too: two roofs side by side leaving a strip 1.5 in wide (0.125% of the story) is held, 0.9 in
    # is a sliver (the round 4 verification: ROOF_GAP_INCHES raised to 80 in kept every test green)
    for gap, measured in ((1.5 / 12, False), (0.9 / 12, True)):
        halves = [dict(roof, id="w", faces=[[[[-1, -1], [50, -1], [50, 101], [-1, 101]]]]),
                  dict(roof, id="e", faces=[[[[50 + gap, -1], [101, -1], [101, 101], [50 + gap, 101]]]])]
        d = _description([], [dict(f, faces=[[big]]) for f in floors], roofs=halves)
        d["story_outlines"] = [{"level": i, "outer": big, "inner": big} for i in ("L1", "L2")]
        d["fire_ratings"]["roofs_other"] = 0
        assert ("table_601_roofs_least_hours" in er.measures(d)) is measured, gap
    # review round 4: a story whose inside outline isn't read is the roof's check (never the floor's words); a level
    # with nothing drawn may be a story; a floor whose level isn't read may be a roof
    d = _description([], floors, roofs=[dict(roof)])
    d["fire_ratings"]["roofs_other"] = 0
    d["story_outlines"] = d["story_outlines"][:1]
    assert "table_601_roofs_least_hours" not in er.measures(d)
    _, line, cards = _rows_and_line(rule, d, ctx)
    assert "the inside outline of L2 isn't read" in line and "review this story's roof" in str(cards)
    assert "review this story's floor" not in str(cards)
    d = _description([], floors, roofs=[dict(roof)], levels=(("L1", 0), ("L2", 10), ("X", 20)), stories=("L1", "L2"))
    d["fire_ratings"]["roofs_other"] = 0
    d["story_outlines"] = d["story_outlines"][:2]
    assert "table_601_roofs_least_hours" not in er.measures(d)
    assert "X has no rooms or outline read but counts as a story" in _rows_and_line(rule, d, ctx)[1]
    d = _description([], floors + [{"id": "lost", "fire_rating": "0 hr", "level": None}], roofs=[dict(roof)])
    d["fire_ratings"]["roofs_other"] = 0
    assert "table_601_roofs_least_hours" not in er.measures(d)
    line = _rows_and_line(rule, d, ctx)[1]
    assert "1 floor has no level read" in line and "Fire Rating" not in line, line
    # a floor with neither: both are said (the cold check of this fix)
    d = _description([], floors + [{"id": "lost", "fire_rating": None, "level": None}], roofs=[dict(roof)])
    d["fire_ratings"]["roofs_other"] = 0
    line = _rows_and_line(rule, d, ctx)[1]
    assert "1 floor has no level read" in line and "1 of them has no Fire Rating read either" in line, line
    # the live eval of GOD-100: the levels read, the floors' ratings blank, says only the ratings are missing
    d = _description([], [dict(f, fire_rating=None) for f in floors], roofs=[dict(roof)])
    d["fire_ratings"]["roofs_other"] = 0
    assert "table_601_roofs_least_hours" not in er.measures(d)
    line = _rows_and_line(rule, d, ctx)[1]
    assert "1 floor above the lowest story has no Fire Rating read" in line and "level" not in line, line
    # review round 3: the add-in's reason the ratings weren't sent names the roofs on the roof row
    unsent = {"fire_ratings_not_read": ["Workset \"A\" is closed"]}
    assert "Gordium: Roof fire ratings" in er.not_read(unsent)["table_601_roofs_least_hours"]
    # review round 2: a courtyard through the upper floor and the roof is never filled: under it, the lower story's
    # own roof over the courtyard isn't read
    court = _rect(3, 3, 7, 7)
    yard = _description([], [floors[0], dict(floors[1], faces=[[SQUARE, court]])],
                        roofs=[dict(roof, faces=[[SQUARE, court]])])
    yard["fire_ratings"]["roofs_other"] = 0
    assert "table_601_roofs_least_hours" not in er.measures(yard)
    assert "what is over L1" in _rows_and_line(rule, yard, ctx)[1]
    # review round 2: a negative count is no count
    for key in ("roofs_other", "generic_or_mass"):
        d = _description([], floors, roofs=[dict(roof)])
        d["fire_ratings"].update({"roofs_other": 0, key: -1})
        assert "table_601_roofs_least_hours" not in er.measures(d), key
    # a roof on a level below the story it would cover never covers it
    under = _description([], floors, roofs=[dict(roof, level="L1")])
    under["fire_ratings"]["roofs_other"] = 0
    assert "table_601_roofs_least_hours" not in er.measures(under)


SQUARE = [[0, 0], [10, 0], [10, 10], [0, 10]]           # each story's inside outline: 100 sq ft


def _description(walls, floors, levels=(("L1", 0), ("L2", 10)), stories=None, roofs=(), generic_or_mass=0):
    """A description of these walls and floors: each floor's face covering its story's 100 sq ft unless it gives its
    own faces, no roof below the top story and no tall Generic Model or Mass unless given (the Stack B eval's P0 and
    probe: left out where the add-in didn't read them)."""
    every = [{"id": i, "name": i, "elevation": z} for i, z in levels]
    block = {"walls": walls, "floors": [{"faces": [[SQUARE]], **f} for f in floors]}
    if roofs is not None:
        block["roofs"] = list(roofs)
    if generic_or_mass is not None:
        block["generic_or_mass"] = generic_or_mass
    return {"units": "ft", "all_levels": every, "levels": every if stories is None else
            [lv for lv in every if lv["id"] in stories], "fire_ratings": block,
            "story_outlines": [{"level": i, "outer": SQUARE, "inner": SQUARE} for i, _ in levels]}


def _wall(id, rating, exterior, bearing=False, curtain=False, on_outline="same"):
    return {"id": id, "fire_rating": rating, "curtain": curtain, "exterior": exterior, "bearing": bearing,
            "on_outline": exterior if on_outline == "same" else on_outline, "level": "L1"}


def test_the_measures_read_every_wall_and_floor_or_none():
    from design_checker import element_ratings as er
    walls = [_wall("e1", "2 hr", True, True), _wall("e2", "1 HR", True), _wall("c1", None, True, curtain=True),
             _wall("i1", "60 min", False, True), _wall("i2", None, False)]
    floors = [{"id": "f1", "fire_rating": None, "level": "L1"}, {"id": "f2", "fire_rating": "1-1/2 hr", "level": "L2"}]
    got = er.measures(_description(walls, floors))
    assert got == {"table_601_exterior_walls_least_hours": 1.0,          # every exterior wall but the curtain wall
                   "table_601_exterior_bearing_walls_least_hours": 2.0,
                   "table_601_interior_bearing_walls_least_hours": 1.0,  # i1 alone: e1 is exterior by its type and the
                   # outline; i2 blank: no every-wall least
                   "table_601_upper_floors_least_hours": 1.5}            # f1 blank, on the lowest level: no floors least
    # a wall whose Function isn't read may be either: neither side's every-wall least
    unknown = er.measures(_description(walls + [_wall("u", "3 hr", None)], floors))
    assert "table_601_exterior_walls_least_hours" not in unknown
    # what isn't a description's block (a host's error) is nothing, never a crash
    for bad in (None, {}, {"fire_ratings": []}, {"fire_ratings": {"walls": [1], "floors": []}}):
        assert er.measures(bad) == {}
    # "60" (no unit), "B" (a label) and "None" are never read: blank is the usual way to say unrated
    for text in ("60", "B", "None", "NR"):
        assert er.measures(_description([_wall("e", text, True, True)], []))  == {}


def test_a_caller_never_sends_the_ratings():
    """The measures come from the description alone: values a caller sends under their names are dropped."""
    import inspect
    from design_checker import egress
    src = inspect.getsource(egress._law_values)
    assert "element_ratings.NAMES" in src and "element_ratings.measures(interior)" in src


def test_the_twelve_unit_building_through_the_checkers_building_values(rules, ctx):
    """The twelve-unit test building's description (its Revit request), Type IIA stated, its walls' ratings as the
    add-in sends them, through the checker's own building values for the Building Code (egress._law_values, where the
    description's ratings join the stated facts and any the caller sends are dropped) to Table 601's exterior walls
    rule: every exterior wall at 1 hour passes the IIA column (1 hour); one exterior wall marked bearing read at 1/2
    hour fails; a blank rating on a wall not marked bearing is a person's check. (Was the whole checker on three
    requests, 13.5 min here; the building values alone take seconds: review of the test's time.)"""
    import copy
    import json
    from design_checker import egress
    request = json.loads((REPO / "test_data/test_sites/new_york/ithaca_city/twelve_unit_apartment/"
                                 "revit_check_site_request.json").read_text(encoding="utf-8"))
    found = egress.laws(request["facts"]["jurisdiction"])
    law = next(x for x in found["laws"] if x["key"].endswith("new_york_state_building"))
    rule = rules["general.bc_table_601_exterior_bearing_walls"]

    def row(walls):
        interior = copy.deepcopy(request["interior"])
        interior["building"]["construction_type"] = "IIA"
        interior["fire_ratings"] = {"walls": walls, "floors": [], "generic_or_mass": 0}
        values, allowed = egress._law_values(law, {"table_601_exterior_walls_least_hours": 9}, ctx.allowed(),
                                             interior["building"], interior)
        return {r["outcome"] for r in parts.rows(rule, {"story": [{"id": "L1", "measures": {}}]}, values, allowed)}
    rated = [_wall(f"e{n}", "1 hr", True, n == 0) for n in range(4)] + [_wall("i1", "1 hr", False)]
    assert row(rated) == {"pass"}
    assert row([dict(rated[0], fire_rating="30 min")] + rated[1:]) == {"fail"}
    assert row(rated[:3] + [dict(rated[3], fire_rating=None)]) == {"needs_review"}      # the caller's 9 never read


def test_a_roof_drawn_as_a_floor_or_a_slab_under_a_footing_level_is_never_an_upper_floor():
    """Review round 1: a flat roof drawn with the floor tool on a roof level above the stories, or a slab on the
    ground with a footing level drawn below it, is never an upper floor (whose rating under the column fails)."""
    from design_checker import element_ratings as er
    levels = (("FTG", -4), ("L1", 0), ("L2", 10), ("ROOF", 20))
    floors = [{"id": "slab", "fire_rating": "1 hr", "level": "L1"}, {"id": "f2", "fire_rating": "2 hr", "level": "L2"},
              {"id": "roof", "fire_rating": "1 hr", "level": "ROOF"}]
    got = er.measures(_description([], floors, levels, stories=("L1", "L2")))
    assert got["table_601_upper_floors_least_hours"] == 2.0          # L2's floor alone: never the slab nor the roof


def test_a_foundation_or_retaining_wall_leaves_both_sides_unmeasured():
    """Review round 1: the add-in sends a wall whose Function is neither Exterior nor Interior (a basement's foundation
    wall, which may be an exterior wall) as exterior: null, so neither side's every-wall rating passes on it."""
    from design_checker import element_ratings as er
    walls = [_wall("e1", "2 hr", True), _wall("f1", None, None, True)]
    got = er.measures(_description(walls, []))
    assert "table_601_exterior_walls_least_hours" not in got and "table_601_interior_walls_least_hours" not in got


def test_a_story_with_no_floor_drawn_leaves_the_floors_unmeasured(rules, ctx):
    """Review round 2: a rated slab on the ground alone never passes the floor rule for a story above it whose floor
    isn't drawn: every floor's least is measured only where every story above the lowest has a floor on it."""
    from design_checker import element_ratings as er
    slab = [{"id": "slab", "fire_rating": "2 hr", "level": "L1"}]
    assert "table_601_floors_least_hours" not in er.measures(_description([], slab))
    both = slab + [{"id": "f2", "fire_rating": "2 hr", "level": "L2"}]
    assert er.measures(_description([], both))["table_601_floors_least_hours"] == 2.0
    # one story: no story above the lowest, so its floors alone
    assert er.measures(_description([], slab, levels=(("L1", 0),)))["table_601_floors_least_hours"] == 2.0
    rule = rules["general.bc_table_601_floor_construction"]
    assert _row(rule, {"construction_type": "IIA", **er.measures(_description([], slab))}, ctx) == "needs_review"


def test_a_walls_side_is_its_function_only_where_the_outline_agrees(rules, ctx):
    """Review round 2: Function is the architect's label on the type, never where the wall stands. An interior bearing
    wall drawn with an Exterior type (blank) beside rated interior walls never lets the interior rule pass: the
    interior walls' least is every wall's. An exterior wall drawn with an Interior type, or an Exterior one inside the
    building, leaves the exterior walls' least out, and where the outline isn't read neither is it."""
    from design_checker import element_ratings as er
    inside = [_wall("x", None, True, True, on_outline=False), _wall("i", "1 hr", False), _wall("e", "1 hr", True)]
    got = er.measures(_description(inside, []))
    assert "table_601_interior_walls_least_hours" not in got and "table_601_exterior_walls_least_hours" not in got
    assert _row(rules["general.bc_table_601_interior_bearing_walls"], {"construction_type": "IIA", **got}, ctx) \
        == "needs_review"
    outside = [_wall("x", None, False, True, on_outline=True), _wall("e", "1 hr", True)]
    got = er.measures(_description(outside, []))
    assert "table_601_exterior_walls_least_hours" not in got
    assert _row(rules["general.bc_table_601_exterior_bearing_walls"], {"construction_type": "IIA", **got}, ctx) \
        == "needs_review"
    unread = [_wall("e1", "1 hr", True, on_outline=None), _wall("e2", "1 hr", True)]
    assert "table_601_exterior_walls_least_hours" not in er.measures(_description(unread, []))
    # a wall marked Exterior and bearing but inside the building is never an exterior bearing wall's fail
    assert "table_601_exterior_bearing_walls_least_hours" not in er.measures(_description(inside, []))
    # an exterior bearing wall (its type and the outline agree) is never the interior rule's fail; one inside isn't
    # the exterior rule's, and fails the interior column (a wall under it is under either side's)
    assert "table_601_interior_bearing_walls_least_hours" not in er.measures(_description([_wall("e", "0 hr", True, True)], []))
    assert "table_601_interior_bearing_walls_least_hours" not in er.measures(_description([_wall("e", "30 min", True, True)], []))
    assert er.measures(_description(inside[:1] + [_wall("y", "30 min", True, True, on_outline=False)], []))[
        "table_601_interior_bearing_walls_least_hours"] == 0.5
    # the interior rule's pass needs every wall, exterior ones too, at the interior column
    rated = [_wall("e", "1 hr", True), _wall("i", "1 hr", False)]
    assert er.measures(_description(rated, []))["table_601_interior_walls_least_hours"] == 1.0


def test_the_add_ins_reasons_the_ratings_werent_read_are_the_rows_words(rules, ctx):
    """Review round 2: where the add-in sends no ratings because a linked model, a closed workset or an in-place wall
    may hold another wall, a Table 601 row says so, never only that a Fire Rating isn't typed."""
    import copy
    import json
    from design_checker import each_part, egress
    request = json.loads((REPO / "test_data/test_sites/new_york/ithaca_city/twelve_unit_apartment/"
                                 "revit_check_site_request.json").read_text(encoding="utf-8"))
    found = egress.laws(request["facts"]["jurisdiction"])
    law = next(x for x in found["laws"] if x["key"].endswith("new_york_state_building"))
    interior = copy.deepcopy(request["interior"])
    interior["building"]["construction_type"] = "IIA"
    interior.pop("fire_ratings", None)
    interior["fire_ratings_not_read"] = ['Linked model "Structure": walls and floors in a linked model aren\'t read']
    values, allowed = egress._law_values(law, {}, ctx.allowed(), interior["building"], interior)
    for rid in ("general.bc_table_601_exterior_bearing_walls", "general.bc_table_601_floor_construction"):
        [row] = parts.rows(rules[rid], {"story": [{"id": "L1", "measures": {}}]}, values, allowed)
        assert row["outcome"] == "needs_review"
        assert 'Linked model "Structure"' in each_part.line(row, rules[rid], values, allowed), rid
    # a caller never sends the reasons
    values, _ = egress._law_values(law, {"_table_601_not_read": {"x": "y"}}, ctx.allowed(), interior["building"],
                                   {**interior, "fire_ratings_not_read": None})
    assert "_table_601_not_read" not in values


def test_a_level_with_nothing_drawn_may_be_a_story_whose_floor_isnt_read(rules, ctx):
    """Review round 3: a story with nothing drawn on it isn't among the description's stories (`levels`), only its
    `all_levels`: a level not marked Not a story with no floor on it leaves every floor's least unmeasured."""
    from design_checker import element_ratings as er
    levels = (("L1", 0), ("L2", 10), ("L3", 20))
    floors = [{"id": "a", "fire_rating": "2 hr", "level": "L1"}, {"id": "c", "fire_rating": "2 hr", "level": "L3"}]
    got = er.measures(_description([], floors, levels, stories=("L1", "L3")))
    assert "table_601_floors_least_hours" not in got
    assert _row(rules["general.bc_table_601_floor_construction"], {"construction_type": "IIA", **got}, ctx) \
        == "needs_review"
    # the architect marks it no story (a datum): the stories' floors alone
    marked = _description([], floors, levels, stories=("L1", "L3"))
    marked["all_levels"][1]["not_a_story"] = True
    assert er.measures(marked)["table_601_floors_least_hours"] == 2.0
    # a level below the lowest story (a footing) not marked: the lowest story's floor is over it, and drawn here
    assert er.measures(_description([], floors, (("FTG", -4),) + levels[:1] + levels[2:], stories=("L1", "L3")))[
        "table_601_floors_least_hours"] == 2.0


def test_a_level_with_nothing_drawn_below_the_lowest_story_needs_the_floor_over_it(rules, ctx):
    """Review round 4: an open parking story (nothing drawn, not marked Not a story) below the lowest drawn story is a
    story under that story's floor, which isn't drawn: every floor's least unmeasured, a person's check."""
    from design_checker import element_ratings as er
    levels = (("P", -10), ("L1", 0), ("L2", 10))
    floors = [{"id": "f2", "fire_rating": "2 hr", "level": "L2"}]
    got = er.measures(_description([], floors, levels, stories=("L1", "L2")))
    assert "table_601_floors_least_hours" not in got
    assert _row(rules["general.bc_table_601_floor_construction"], {"construction_type": "IIA", **got}, ctx) \
        == "needs_review"
    marked = _description([], floors, levels, stories=("L1", "L2"))
    marked["all_levels"][0]["not_a_story"] = True                  # a datum: L1 is the lowest, its floor not needed
    assert er.measures(marked)["table_601_floors_least_hours"] == 2.0


def _rows_and_line(rule, interior, ctx, construction_type="IB"):
    """The row's outcome, its words and its cards, through the checker's own building values (egress._law_values)."""
    from design_checker import each_part, egress, panel_data
    found = egress.laws("regulations/jurisdictions/new_york/ithaca_city")
    law = next(x for x in found["laws"] if x["key"].endswith("new_york_state_building"))
    building = {"construction_type": construction_type}
    values, allowed = egress._law_values(law, {}, ctx.allowed(), building, {**interior, "building": building})
    [row] = parts.rows(rule, {"story": [{"id": "L1", "measures": {}}]}, values, allowed)
    cards = panel_data.causes(rule, row, None, None, None, None, values, allowed, ())
    return row["outcome"], each_part.line(row, rule, values, allowed), cards


def _rect(x0, y0, x1, y1):
    return [[x0, y0], [x1, y0], [x1, y1], [x0, y1]]


def test_a_story_passes_only_where_its_rated_floors_cover_its_inside_outline(rules, ctx):
    """The Stack B eval's P0: a rated landing on the upper story (the story's floor not a rated Floor element) passed
    the floor row at Type IB on base. Review round 1 of the fixes: an area sum let a balcony outside the walls pad out
    a story 15% missing. A story now passes only where its rated Floors' outlines, joined and cut to its inside outline,
    cover 95% of it, and no Roof element sits on a level below the top story."""
    from design_checker import element_ratings as er
    rule = rules["general.bc_table_601_floor_construction"]
    slab = {"id": "slab", "fire_rating": "2 hr", "level": "L1"}
    landing = {"id": "landing", "fire_rating": "2 hr", "level": "L2", "faces": [[_rect(0, 0, 4, 5)]], "type": "Landing"}
    repro = _description([], [slab, landing])
    assert "table_601_floors_least_hours" not in er.measures(repro)
    outcome, line, _ = _rows_and_line(rule, repro, ctx)
    assert outcome == "needs_review"
    assert "the floors of L2 aren't all drawn as Floor elements with a Fire Rating" in line
    # the reviewer's case: inside 100 sq ft; rated floors 85 sq ft inside and a 12 sq ft balcony outside the walls
    # (97 sq ft by area): never a pass
    padded = _description([], [slab, {"id": "f2", "fire_rating": "2 hr", "level": "L2", "faces": [[_rect(0, 0, 10, 8.5)]]},
                                {"id": "balcony", "fire_rating": "2 hr", "level": "L2",
                                 "faces": [[_rect(10, 0, 13, 4)]]}])
    assert "table_601_floors_least_hours" not in er.measures(padded)
    assert _rows_and_line(rule, padded, ctx)[0] == "needs_review"
    # two floors drawn over the same half, or one drawn out into the walls: the same
    overlap = _description([], [slab] + [{"id": f"h{n}", "fire_rating": "2 hr", "level": "L2",
                                          "faces": [[_rect(-1, -1, 10, 5)]]} for n in range(2)])
    assert "table_601_floors_least_hours" not in er.measures(overlap)
    # the whole story, in two floors, one with a 2 sq ft opening: a pass, with the hours
    full = _description([], [slab, {"id": "a", "fire_rating": "2 hr", "level": "L2", "faces": [[_rect(-0.5, -0.5, 5, 10.5),
                                                                                                 _rect(1, 1, 2, 3)]]},
                             {"id": "b", "fire_rating": "2 hr", "level": "L2", "faces": [[_rect(5, -0.5, 10.5, 10.5)]]}])
    assert er.measures(full)["table_601_floors_least_hours"] == 2.0
    assert _rows_and_line(rule, full, ctx)[0] == "pass"
    # a roof on a level below the top story: part of a story's floor may be a roof
    roofed = _description([], [slab, dict(landing, faces=[[SQUARE]])], roofs=[{"id": "r", "level": "L1"}])
    outcome, line, _ = _rows_and_line(rule, roofed, ctx)
    assert outcome == "needs_review" and "Roof element sits on L1, below the top story" in line
    # a roof on the top story is the roof's; the roofs not read, a story's outline not read, two outlines for one
    # level, or a floor with no faces (an add-in before them): never a pass
    whole = [slab, dict(landing, faces=[[SQUARE]])]
    assert "table_601_floors_least_hours" in er.measures(_description([], whole, roofs=[{"id": "r", "level": "L2"}]))
    assert "table_601_floors_least_hours" not in er.measures(_description([], whole, roofs=None))
    unoutlined = _description([], whole)
    unoutlined["story_outlines"] = unoutlined["story_outlines"][:1]
    assert "table_601_floors_least_hours" not in er.measures(unoutlined)
    twice = _description([], whole)
    twice["story_outlines"].append({"level": "L2", "outer": _rect(0, 0, 5, 5), "inner": _rect(0, 0, 5, 5)})
    assert "table_601_floors_least_hours" not in er.measures(twice)
    old = _description([], [slab, {"id": "f2", "fire_rating": "2 hr", "level": "L2", "area_sq_ft": 100}])
    for f in old["fire_ratings"]["floors"]:
        f.pop("faces")                                 # an add-in before faces: no `faces` key at all
    assert "table_601_floors_least_hours" not in er.measures(old)
    outcome, line, cards = _rows_and_line(rule, old, ctx)
    assert outcome == "needs_review" and "2 floors' outlines weren't sent" in line
    card = next(c for c in cards if c["key"] == "ratings:table_601_floors_least_hours")
    assert "update the Gordium add-in" in card["words"] and card["elements"] == ["slab", "f2"]


def test_a_floor_whose_faces_were_sent_but_cant_be_read_is_never_told_to_update_the_add_in(rules, ctx):
    """Review round 2 of the fixes: "update the add-in" only where the floors send no `faces` at all; faces sent but
    null or unreadable (a curved or overlapping sketch edge) say the shape couldn't be read, or review it."""
    rule = rules["general.bc_table_601_floor_construction"]
    slab = {"id": "slab", "fire_rating": "2 hr", "level": "L1"}
    for faces in (None, [[[[0, 0], [1, 1], [0, 1], [1, 0]]]], "x"):
        bad = _description([], [slab, {"id": "f2", "fire_rating": "2 hr", "level": "L2", "faces": faces}])
        outcome, line, cards = _rows_and_line(rule, bad, ctx)
        assert outcome == "needs_review" and "1 floor's shape couldn't be read" in line, faces
        card = next(c for c in cards if c["key"] == "ratings:table_601_floors_least_hours")
        assert "update the Gordium add-in" not in card["words"] and "review this row" in card["words"]
        # never a guessed cause, and the reason said once (review round 3 of the fixes)
        assert "curved" not in card["words"] and card["words"].count("couldn't be read") == 1, card["words"]
        assert card["elements"] == ["f2"]


def test_a_story_with_rooms_whose_outline_isnt_read_is_a_persons_check_never_not_a_story(rules, ctx):
    """Review round 2 of the fixes: a story with rooms whose one inside outline isn't read (a curved side, an outline
    in pieces, two outlines) says so and asks a person to check its floor, never "mark it Not a story"."""
    rule = rules["general.bc_table_601_floor_construction"]
    whole = [{"id": "slab", "fire_rating": "2 hr", "level": "L1"}, {"id": "f2", "fire_rating": "2 hr", "level": "L2"}]
    for drop in ("missing", "two"):
        d = _description([], whole)
        if drop == "missing":
            d["story_outlines"] = d["story_outlines"][:1]
        else:
            d["story_outlines"].append({"level": "L2", "outer": _rect(0, 0, 5, 5), "inner": _rect(0, 0, 5, 5)})
        outcome, line, cards = _rows_and_line(rule, d, ctx)
        assert outcome == "needs_review"
        assert "the inside outline of L2 isn't read" in line, line
        # never points to a note the pane doesn't show (route notes go only to the trial log: review round 4)
        assert "note" not in line, line
        # never a list of guessed causes (review round 3 of the fixes)
        assert "curved" not in line and "in pieces" not in line and "two outlines" not in line
        card = next(c for c in cards if c["key"] == "ratings:table_601_floors_least_hours")
        assert "review this story's floor" in card["words"] and "Not a story" not in card["words"]


def test_the_add_ins_own_reason_is_the_cards_only_hint(rules, ctx):
    """Review round 2 of the fixes: where the add-in sent no ratings, its reason carries its own hint (open the
    workset; a linked model's aren't read); the card adds no generic fix beside it."""
    rule = rules["general.bc_table_601_exterior_bearing_walls"]
    for why in ('Workset "Shell" is closed: a wall or floor could be in it (open it)',
                "2 in-place or imported wall(s) or floor(s): their ratings aren't read"):
        interior = {"units": "ft", "fire_ratings_not_read": [why]}
        outcome, line, cards = _rows_and_line(rule, interior, ctx)
        card = next(c for c in cards if c["key"] == "ratings:table_601_exterior_walls_least_hours")
        assert why in card["words"] and "closed worksets" not in card["words"] and "linked model's" not in card["words"]



def test_a_row_left_out_says_why_names_the_types_and_lists_the_walls(rules, ctx):
    """The Stack B eval's P2: a row in review because ratings are blank (or types disagree with the outline) says why,
    naming up to 3 types, lists those walls as its card's objects, and says where in Revit the rating is set, never
    that Gordium has no field for it."""
    rule = rules["general.bc_table_601_exterior_bearing_walls"]
    walls = [dict(_wall(f"e{n}", None, True), type=f"Ext {n}") for n in range(5)] + [_wall("ok", "2 hr", True)]
    outcome, line, cards = _rows_and_line(rule, _description(walls, []), ctx)
    assert outcome == "needs_review"
    assert "5 exterior walls have no Fire Rating read on their types (types: Ext 0, Ext 1, Ext 2 and 2 more)" in line
    [card] = [c for c in cards if c["key"] == "ratings:table_601_exterior_walls_least_hours"]
    assert card["kind"] == "fix_model" and card["elements"] == [f"e{n}" for n in range(5)]
    assert "Edit Type, Identity Data, Fire Rating" in card["words"] and "no field" not in card["words"]
    assert "Function" not in card["words"]
    # a wall typed Exterior inside the outline: said, and listed
    inside = [_wall("x", "2 hr", True, on_outline=False), _wall("ok", "2 hr", True)]
    outcome, line, cards = _rows_and_line(rule, _description(inside, []), ctx)
    assert outcome == "needs_review" and "1 wall typed Exterior stands inside the building's outline" in line
    card = next(c for c in cards if c["key"] == "ratings:table_601_exterior_walls_least_hours")
    assert card["elements"] == ["x"]
    # its own fix: the type's Function, never the Fire Rating's place (review round 1 of the fixes)
    assert "Function" in card["words"] and "Identity Data, Fire Rating" not in card["words"]


def test_a_pass_says_the_hours_its_column_asks(rules, ctx):
    """The Stack B eval's P3: a pass gives the hours the type's column asks, and an exterior wall's says Table 705.5's
    rating by fire separation distance is its own row."""
    walls = [_wall("e", "1 hr", True, True), _wall("i", "1 hr", False, True)]
    outcome, line, _ = _rows_and_line(rules["general.bc_table_601_exterior_bearing_walls"], _description(walls, []),
                                      ctx, "VB")
    assert outcome == "pass"
    assert line.endswith("complies: 0 h required for Type VB, exterior bearing walls; Table 705.5's rating by fire "
                         "separation distance is its own row")
    outcome, line, _ = _rows_and_line(rules["general.bc_table_601_interior_bearing_walls"], _description(walls, []),
                                      ctx, "IIA")
    assert outcome == "pass"
    assert line.endswith("complies: 1 h required for Type IIA, interior bearing walls (the least rating read is 1 h)")


def test_a_level_sent_as_a_list_is_refused_never_a_crash(rules, ctx):
    """The Stack B eval's P3: a floor's (or wall's) level sent as a list crashed the measure; now nothing is measured,
    and the rows say the level isn't read."""
    from design_checker import element_ratings as er
    bad = _description([_wall("e", "2 hr", True)], [{"id": "f", "fire_rating": "2 hr", "level": ["L1"]}])
    assert er.measures(bad) == {}
    outcome, line, _ = _rows_and_line(rules["general.bc_table_601_floor_construction"], bad, ctx)
    assert outcome == "needs_review" and "a wall's or floor's level isn't read" in line


def test_a_bearing_wall_drawn_as_a_generic_model_or_mass_never_lets_a_wall_row_pass(rules, ctx):
    """The Stack B eval's probe: walls rated at the column beside a tall Generic Model or Mass (which may be a bearing
    wall whose rating isn't read): neither every-wall rating, the rows need review, "bearing elements not drawn as
    walls"; not counted, the same."""
    from design_checker import element_ratings as er
    walls = [_wall("e", "3 hr", True, True), _wall("i", "3 hr", False, True)]
    assert er.measures(_description(walls, []))["table_601_exterior_walls_least_hours"] == 3.0
    for other in (["g-1", "g-2"], 2, None):     # their ids, a count (an add-in before the ids), or not counted
        got = er.measures(_description(walls, [], generic_or_mass=other))
        assert "table_601_exterior_walls_least_hours" not in got and "table_601_interior_walls_least_hours" not in got
        for rid in ("general.bc_table_601_exterior_bearing_walls", "general.bc_table_601_interior_bearing_walls"):
            outcome, line, cards = _rows_and_line(rules[rid], _description(walls, [], generic_or_mass=other), ctx)
            assert outcome == "needs_review" and "bearing elements not drawn as walls" in line, (rid, other)
            card = next(c for c in cards if c["key"].startswith("ratings:"))
            assert "Identity Data, Fire Rating" not in card["words"], card["words"]
            if other == ["g-1", "g-2"]:       # the card lists them, and says to re-draw them (review round 1)
                assert card["elements"] == ["g-1", "g-2"] and "re-draw each as a Wall or a Floor" in card["words"]
    assert "table_601_exterior_walls_least_hours" in er.measures(_description(walls, [], generic_or_mass=[]))


def test_a_level_with_no_rooms_that_counts_as_a_story_says_to_mark_it_not_a_story(rules, ctx):
    """The live Revit check of #510: on a roof level with no rooms (not marked Not a story) the floor row said to draw
    the story's whole floor, which can't clear it. It says the level has no rooms or outline read but counts as a
    story, and the card says to mark it Not a story or place its rooms; never the floors' fix for that level."""
    levels = (("L1", 0), ("L2", 10), ("ROOF", 20))
    slab = {"id": "slab", "fire_rating": "2 hr", "level": "L1"}
    f2 = {"id": "f2", "fire_rating": "2 hr", "level": "L2"}
    roof_level = _description([], [slab, f2], levels, stories=("L1", "L2"))
    roof_level["story_outlines"] = [o for o in roof_level["story_outlines"] if o["level"] != "ROOF"]
    outcome, line, cards = _rows_and_line(rules["general.bc_table_601_floor_construction"], roof_level, ctx)
    assert outcome == "needs_review"
    assert "ROOF has no rooms or outline read but counts as a story" in line
    assert "the floors of ROOF" not in line
    card = next(c for c in cards if c["key"] == "ratings:table_601_floors_least_hours")
    assert "mark the level Not a story" in card["words"] and "draw each story's whole floor" not in card["words"]
    # marked Not a story: the floors pass
    roof_level["all_levels"][2]["not_a_story"] = True
    from design_checker import element_ratings as er
    assert er.measures(roof_level)["table_601_floors_least_hours"] == 2.0
