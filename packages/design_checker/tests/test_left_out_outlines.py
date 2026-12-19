"""Z-34: where an object left out of the check stands (a site description's `left_out[].outline`, protocol 1.4).

Before, a design tool sent no position for an object it leaves out (a planter, a bench, a freestanding deck drawn as a
Revit Generic Model or a family of another category), so the check couldn't tell whether it stood in a required yard,
and every required yard waited on it (test_objects_apart.py). Now a tool may send its plan outline, and the checker
decides per object and per yard row: clearly outside every required yard the row checks, it no longer holds that row;
inside or touching one (within LEFT_OUT_CLEARANCE, 0.1 ft), or with no outline, the row needs review, naming it.

The law (Chapter 325, 2026-10 text; quoted in test_objects_apart.py):
- YARD (§325-3B, p. 20): "That part of a lot not occupied by the principal building or structure and which shall not be
  occupied by any other building or structure from the ground upward unless specifically authorized". A required yard
  is the open space from its lot line to the least distance the district asks (§325-8's table, here R-1b: 25 ft
  front, 10 ft each side, a rear yard of 25% of the lot depth between 20 and 50 ft).
- §325-18A (p. 49): "All porches, attached or freestanding decks, ... ramps, and/or landings shall be considered a part
  of the building in both the determination of required yards and lot coverage." So the yards are measured with the
  object read as part of the building: they still comply exactly when it stands outside every required yard.
- STRUCTURE (p. 19): "Anything constructed or erected on the ground ... Structures shall not include patios or
  terraces"; trees and entourage (could_be_building: false) aren't, so they keep no yard waiting, wherever they
  stand (the earlier decision, unchanged: the law says nothing otherwise).

What doesn't change: lot coverage and the accessory buildings' rules wait on any object that may be a building, wherever
it stands, and the "Objects on the lot not included" row stays; one touching the house still holds the yards, height
and stories; a description with no outline is answered exactly as before."""

import copy
import json

import pytest

from design_checker import conformance, present, site_json
from design_checker.check import check_description
from model_measurement.plugin_measuring import LEFT_OUT_CLEARANCE, TAX_MAP_TOLERANCE, WITH_LEFT_OUT
from rule_format.rulebook import REPO

SCENE = conformance.scenes()["01_box_house"]
SITE = json.loads((REPO / "test_data/host_conformance/expected/01_box_house.site.json").read_text(encoding="utf-8"))
FACTS = conformance.facts(SCENE)
# the box house: 60 x 120 ft lot, the street along y = 0, the house at x 15..45, y 30..80 (every yard complies)
FRONT, WEST, EAST, REAR, EAVES = ("R-1b.front_yard", "R-1b.side_yards#west", "R-1b.side_yards#east", "R-1b.rear_yard",
                                  "R-1b.yard_projections")
YARDS = (FRONT, WEST, EAST, REAR, EAVES)
HEIGHT, COVERAGE, LEFT_ROW = "R-1b.height", "R-1b.lot_coverage", "scope.not_included"


def box(x0, y0, x1, y1):
    return [[x0, y0], [x1, y0], [x1, y1], [x0, y1]]


def thing(oid="p1", outline=None, touching=False, could_be_building=True, name="Planter", **more):
    o = {"id": oid, "layer": "Generic Models", "could_be_building": could_be_building, "touching": touching,
         "ground_like": False, "context": False, "name": name, **more}
    if outline is not None:
        o["outline"] = outline
    return o


def check(*objects, site=SITE, facts=FACTS):
    doc = copy.deepcopy(site)
    doc["left_out"] = list(objects)
    return {i["id"]: i for i in check_description(doc, dict(facts))["view"]["items"]}


def held(items) -> set:
    return {r for r in YARDS if items[r]["status"] == present.REVIEW}


# ---- the description ---------------------------------------------------------------------------------------------

def test_an_outline_is_part_of_a_valid_description():
    doc = copy.deepcopy(SITE)
    doc["left_out"] = [thing(outline=box(20, 84, 26, 88)), thing("p2", outline=[[3, 4]])]
    assert site_json.problems_of(doc) == []


@pytest.mark.parametrize("outline, why", [
    ([], "has no points"),
    ([[1, 2, 3]], "should be a point of 2 numbers"),
    ([[1, float("nan")]], "should be finite numbers"),
    ([["1", 2]], "should be finite numbers"),
    ("1,2", "should be a list"),
])
def test_an_outline_that_isnt_points_is_refused_whole(outline, why):
    doc = copy.deepcopy(SITE)
    doc["left_out"] = [thing(outline=outline)]
    assert any(why in r and "left_out[0].outline" in r for r in site_json.problems_of(doc)), site_json.problems_of(doc)


def test_the_schema_file_lists_the_outline():
    schema = json.loads((REPO / "docs/protocol/site_description_v1.schema.json").read_text(encoding="utf-8"))
    assert "outline" in schema["$defs"]["left_out"]["properties"]
    assert "outline" not in schema["$defs"]["left_out"]["required"]


# ---- the checker decides per object and per yard -------------------------------------------------------------------

def test_without_an_outline_every_yard_waits_as_before():
    items = check(thing())
    assert held(items) == set(YARDS) and items[HEIGHT]["status"] == present.REVIEW


def test_one_clear_of_every_required_yard_keeps_no_yard_waiting():
    # 4 ft behind the house: 32 ft from the rear line (30 required), 20 from the west, 34 from the east, 84 from the street
    items = check(thing(outline=box(20, 84, 26, 88)))
    assert held(items) == set() and items[HEIGHT]["status"] == present.COMPLIES
    # it may still be a building (a shed: lot coverage, §325-25), and it is still not measured
    assert items[COVERAGE]["status"] == present.REVIEW and items[LEFT_ROW]["status"] == present.REVIEW
    assert not any(i["status"] == present.FAILS for i in items.values())


@pytest.mark.parametrize("outline, rows", [
    (box(20, 10, 26, 14), {FRONT, EAVES}),            # 10 ft from the street: in the 25 ft front yard
    (box(2, 40, 6, 44), {WEST, EAVES}),               # 2 ft from the west line: in its 10 ft side yard alone
    (box(55, 40, 58, 44), {EAST, EAVES}),             # 2 ft from the east line
    (box(20, 100, 26, 104), {REAR, EAVES}),           # 16 ft from the rear line: in the 30 ft rear yard
    (box(20, 89, 26, 91), {REAR}),                    # 29 ft from it: in the rear yard, clear of its eaves' 28 ft
    (box(2, 2, 58, 118), set(YARDS)),                 # across the whole lot: in every yard
    (box(55, 110, 70, 130), {EAST, REAR, EAVES}),     # reaching off the lot at its north-east corner
])
def test_one_in_a_required_yard_holds_the_rows_of_that_yard_alone_naming_it(outline, rows):
    items = check(thing(outline=outline))
    assert held(items) == rows
    for r in rows:
        assert '"Planter" (p1)' in items[r]["reason"] and "not clearly outside the required yards" in items[r]["reason"]
        assert "§325-18A" in items[r]["reason"] and "§325-3B YARD" in items[r]["reason"]
    assert not any(i["status"] == present.FAILS for i in items.values())     # never measured: never a failure


def test_touching_a_required_yard_holds_it_within_the_clearance():
    """The rear yard is 30 ft: at exactly 30 ft the object touches it, so the row waits; it is clear only past the
    clearance (LEFT_OUT_CLEARANCE, the measuring's own "touching")."""
    def rear_at(d):
        return check(thing(outline=box(20, 120 - d - 4, 26, 120 - d)))[REAR]["status"]
    assert rear_at(30) == present.REVIEW
    assert rear_at(30 + LEFT_OUT_CLEARANCE * 0.9) == present.REVIEW
    assert rear_at(30 + LEFT_OUT_CLEARANCE * 1.1) == present.COMPLIES


def test_on_a_tax_map_lot_it_must_clear_where_the_lines_may_really_lie():
    """Lot lines from the tax map are right to within TAX_MAP_TOLERANCE: a yard row waits on an object unless it is
    clear of the required yard wherever the lines may really be, as the yards themselves are checked. The rear yard
    is 25% of the lot depth, which the tax map's lines may make up to 2 x TAX_MAP_TOLERANCE deeper: so here the
    object must stand clear of a rear yard up to 30 + 0.25 x 4 = 31 ft deep, measured from a line up to 2 ft nearer."""
    facts = dict(FACTS, lot_surveyed=False)
    # the house's own rows must comply on the tax map for this to show anything: 30 ft front (25), 40 rear (30)
    assert check(site=SITE, facts=facts)[REAR]["status"] == present.COMPLIES

    def rear_at(d):
        return check(thing(outline=box(20, 120 - d - 4, 26, 120 - d)), facts=facts)[REAR]
    deepest = 30 + 0.25 * 2 * TAX_MAP_TOLERANCE + TAX_MAP_TOLERANCE
    for d in (30 + TAX_MAP_TOLERANCE / 2, deepest - LEFT_OUT_CLEARANCE / 2):
        near = rear_at(d)
        assert near["status"] == present.REVIEW and "tax map" in near["reason"], d
    assert rear_at(deepest + 2 * LEFT_OUT_CLEARANCE)["status"] == present.COMPLIES


def test_its_outline_is_read_as_the_convex_hull_of_its_points():
    """An L of points whose corners all stand clear of the rear yard, but whose hull reaches into it: the hull is
    what is read (never smaller than what the points outline), so the rear yard waits."""
    ell = [[20, 84], [40, 84], [40, 85], [21, 85], [21, 89.95], [20, 89.95]]     # hull: up to y 89.95, 30.05 ft
    assert check(thing(outline=ell))[REAR]["status"] == present.REVIEW
    assert check(thing(outline=[p for p in ell if p[1] < 89]))[REAR]["status"] == present.COMPLIES


def test_each_object_is_named_only_on_the_rows_it_holds():
    items = check(thing("front", outline=box(20, 10, 26, 14), name="Bench"),
                  thing("rear", outline=box(20, 100, 26, 104), name="Planter"),
                  thing("clear", outline=box(20, 84, 26, 88), name="Sculpture"))
    assert '"Bench" (front)' in items[FRONT]["reason"] and "Planter" not in items[FRONT]["reason"]
    assert '"Planter" (rear)' in items[REAR]["reason"] and "Bench" not in items[REAR]["reason"]
    assert all("Sculpture" not in (items[r]["reason"] or "") for r in YARDS)
    assert held(items) == set(YARDS) - {WEST, EAST}


def test_one_with_no_outline_still_holds_every_yard_beside_one_placed_clear():
    items = check(thing("placed", outline=box(20, 84, 26, 88), name="Planter"), thing("unknown", name="Bench"))
    assert held(items) == set(YARDS)
    reason = items[FRONT]["reason"]
    assert '"Bench" (unknown)' in reason and "stands apart from the building" in reason and "Planter" not in reason


def test_a_taller_house_using_the_height_bonus_raises_the_yards_the_object_must_clear():
    """§325-16C: a building up to 10% over 35 ft complies if every yard is 1 ft larger per foot over. Raised so, the
    rear yard the object must clear is 32 ft for a 37 ft house: at 31 ft it is clear of the 30 ft yard but not of the
    raised one, so the rear yard and the height (whose rule reads the yards) wait on it."""
    tall = copy.deepcopy(SITE)
    for b in tall["buildings"]:
        b.pop("floor", None)
        for f in b["faces"]:
            f["points"] = [[x, y, z * 37 / 20] for x, y, z in f["points"]]
    facts = dict(FACTS, stories=2)
    alone = check(site=tall, facts=facts)
    assert alone[HEIGHT]["status"] == present.COMPLIES and alone[REAR]["status"] == present.COMPLIES, \
        (alone[HEIGHT]["reason"], alone[REAR]["reason"])
    at_31 = check(thing(outline=box(20, 85, 26, 89)), site=tall, facts=facts)
    assert at_31[REAR]["status"] == present.REVIEW and at_31[HEIGHT]["status"] == present.REVIEW
    at_33 = check(thing(outline=box(20, 83, 26, 87)), site=tall, facts=facts)
    assert at_33[REAR]["status"] == present.COMPLIES and at_33[HEIGHT]["status"] == present.COMPLIES


def test_on_a_corner_lot_both_street_yards_are_front_yards():
    """Scene 11: the street lines run along the west and south edges, so a planter 10 ft from the west line is in a
    front yard (§325-19C), though 50 ft from the address street."""
    scene = conformance.scenes()["11_corner_lot"]
    site = json.loads((REPO / "test_data/host_conformance/expected/11_corner_lot.site.json").read_text(encoding="utf-8"))
    facts = conformance.facts(scene)
    items = check(thing(outline=box(10, 50, 14, 54)), site=site, facts=facts)
    assert items["R-1b.front_yard"]["status"] == present.REVIEW
    assert items["R-1b.rear_yard"]["status"] == present.COMPLIES
    clear = check(thing(outline=box(26, 84, 29, 88)), site=site, facts=facts)       # 26 ft from Cayuga St, 32 from the rear
    assert clear["R-1b.front_yard"]["status"] == present.COMPLIES and clear["R-1b.rear_yard"]["status"] == present.COMPLIES


def test_far_from_the_origin_the_outline_is_read_in_the_lots_own_coordinates():
    """Scene 10: the box house at survey coordinates (875,000 ft east, 885,000 north): the outline is in the same
    coordinates as the lot and the buildings."""
    scene = conformance.scenes()["10_survey_coordinates"]
    site = json.loads((REPO / "test_data/host_conformance/expected/10_survey_coordinates.site.json").read_text(encoding="utf-8"))
    facts = conformance.facts(scene)
    dx, dy = 875000, 885000
    shifted = [[x + dx, y + dy] for x, y in box(20, 84, 26, 88)]
    assert held(check(thing(outline=shifted), site=site, facts=facts)) == set()
    inside = [[x + dx, y + dy] for x, y in box(20, 100, 26, 104)]
    assert held(check(thing(outline=inside), site=site, facts=facts)) == {REAR, EAVES}


# ---- what it doesn't change --------------------------------------------------------------------------------------

def test_one_touching_the_house_holds_the_yards_height_and_stories_wherever_it_stands():
    items = check(thing(outline=box(20, 80, 26, 84), touching=True))
    assert held(items) == set(YARDS)
    assert items[HEIGHT]["status"] == items["R-1b.stories"]["status"] == present.REVIEW


def test_a_tree_keeps_no_yard_waiting_wherever_it_stands():
    """The earlier decision (trees don't hold yard rows), kept: not a structure (§325-3B STRUCTURE)."""
    items = check(thing(outline=box(20, 10, 26, 14), could_be_building=False, name="Oak"))
    assert held(items) == set() and items[COVERAGE]["status"] == present.REVIEW


def test_slabs_by_where_they_stand():
    """A patio may not be in a required yard if above grade (§325-3B TERRACE OR PATIO); an unmarked slab may be a
    porch or deck (§325-18A). Placed clear of every yard, neither keeps a yard waiting; an unmarked one still keeps lot
    coverage waiting (it may be a porch or deck wherever it stands); in the rear yard, each holds it, named."""
    def slab(kind, outline, touching=False):
        return thing("s1", outline=outline, slab=kind, name='Concrete 4"', touching=touching)
    clear, rear = box(20, 84, 26, 88), box(20, 100, 26, 104)
    patio = check(slab("patio", clear))
    assert held(patio) == set() and patio[COVERAGE]["status"] == present.COMPLIES
    patio_rear = check(slab("patio", rear))
    assert held(patio_rear) == {REAR, EAVES} and '"Concrete 4"" (s1)' in patio_rear[REAR]["reason"]
    assert "isn't clearly outside the required yards" in patio_rear[REAR]["reason"]
    unmarked = check(slab("unmarked", clear))
    assert held(unmarked) == set() and unmarked[COVERAGE]["status"] == present.REVIEW
    assert "s1" in unmarked[COVERAGE]["reason"]
    assert held(check(slab("unmarked", rear))) == {REAR, EAVES}
    # a patio against the house, clear of every yard: the yards wait on it no more
    assert held(check(slab("patio", box(20, 80, 26, 84), touching=True))) == set()
    assert held(check(slab("patio", None))) == set(YARDS)               # no outline: as before


def test_a_description_without_outlines_is_measured_exactly_as_before():
    """Absent, the outline changes nothing: nothing is handed to the measuring, and no yard is measured with an
    object (the rows are test_objects_apart.py's, unchanged)."""
    from model_measurement.places import measuring
    doc = copy.deepcopy(SITE)
    doc["left_out"] = [thing()]
    site, facts, _ = site_json.for_measuring(site_json.to_site(doc), dict(FACTS))
    assert "left_out_outlines" not in site
    measured = measuring(facts["jurisdiction"]).measure(site, facts)
    assert not any(WITH_LEFT_OUT in r for r in measured.values())


# ---- the measuring -----------------------------------------------------------------------------------------------

def test_the_yards_are_measured_with_each_object_read_as_part_of_the_building_grown_by_the_clearance():
    from model_measurement.places import measuring
    doc = copy.deepcopy(SITE)
    doc["left_out"] = [thing("near", outline=box(20, 100, 26, 104)), thing("far", outline=box(20, 84, 26, 88)),
                       thing("tree", outline=box(20, 10, 26, 14), could_be_building=False)]
    site, facts, _ = site_json.for_measuring(site_json.to_site(doc), dict(FACTS))
    assert sorted(site["left_out_outlines"]) == ["far", "near"]       # a tree is never placed: it holds no yard
    measured = measuring(facts["jurisdiction"]).measure(site, facts)
    rear = measured["rear_yard"]
    assert rear["value"] == pytest.approx(40)                          # the house's own, unchanged
    assert rear[WITH_LEFT_OUT]["near"]["value"] == pytest.approx(16 - LEFT_OUT_CLEARANCE)
    assert rear[WITH_LEFT_OUT]["far"]["value"] == pytest.approx(32 - LEFT_OUT_CLEARANCE)
    assert measured["front_yard"][WITH_LEFT_OUT]["near"]["value"] == pytest.approx(30)   # the house is nearer
    assert "near" in rear[WITH_LEFT_OUT]["near"]["objects"]


# ---- the host conformance suite ------------------------------------------------------------------------------------

def _scene_05_placed(outline):
    scene = conformance.scenes()["05_garage_left_out"]
    doc = conformance.expected_site(scene)
    doc["left_out"][0]["outline"] = outline
    return scene, doc


def test_a_host_that_places_the_garage_gets_the_scenes_placed_verdicts():
    """Scene 05: the garage stands at x 20..44, y 90..114, in the rear yard alone."""
    scene, doc = _scene_05_placed(box(20, 90, 44, 114))
    assert conformance.conformance(scene, doc) == []
    want = conformance.expected_verdicts(scene, placed=True)
    assert want["R-1b.rear_yard"] == want["R-1b.yard_projections"] == present.REVIEW
    assert want["R-1b.front_yard"] == want["R-1b.side_yards#west"] == want["R-1b.side_yards#east"] == present.COMPLIES
    assert want[COVERAGE] == present.REVIEW
    # without its outline, the cautious verdicts, as before (the Rhino reference adapter's)
    assert conformance.conformance(scene, conformance.expected_site(scene)) == []


@pytest.mark.parametrize("outline", [box(20, 90, 44, 104), box(20, 90, 30, 114), [[20, 90]]])
def test_an_outline_smaller_than_where_the_object_stands_fails_the_suite(outline):
    """A host that sends too small an outline could clear a yard the object stands in: a false-pass risk."""
    scene, doc = _scene_05_placed(outline)
    assert any("its outline leaves out" in d and "false-pass risk" in d for d in conformance.conformance(scene, doc))


def test_an_outline_larger_than_the_object_passes_and_only_holds_more():
    """A host may send more than the object covers (Revit sends a box's corners for one with too many points): the
    checker then reads a bigger object, which can only keep more rows waiting, never fewer."""
    scene, doc = _scene_05_placed(box(19, 89, 45, 115))
    assert [d for d in conformance.conformance(scene, doc) if "outline" in d] == []


# ---- review round 1 ----------------------------------------------------------------------------------------------

@pytest.mark.parametrize("outline", [box(48, 40, 49, 44), box(11, 40, 12, 44)])
def test_clear_of_a_side_yard_beside_a_house_equally_far_from_both_sides_keeps_no_row_waiting(outline):
    """Review round 1: the box house's walls are 15 ft from both side lines, so the side yards to the eaves have two
    readings (either side the narrower). A planter 10.9 ft from one side line is clear of the 10 ft side yard and of
    the 8 ft the eaves rule leaves: no row waits on it, the eaves row included (it did, saying it wasn't clear)."""
    items = check(thing(outline=outline))
    assert held(items) == set() and items[HEIGHT]["status"] == present.COMPLIES


def _record(value, placed):
    return {"value": value, "unit": "ft", "points": None, "readings": [], WITH_LEFT_OUT: {"o": {
        "value": placed, "unit": "ft", "points": None, "readings": []}}}


@pytest.mark.parametrize("east, west_clear, east_clear", [(8, True, False), (13, True, True)])
def test_a_rule_whose_narrower_side_asks_more_than_the_wider_is_held_by_the_sides_the_object_pairs(
        east, west_clear, east_clear):
    """No rulebook asks more of the narrower side than of the wider, but were one to (12 ft and 5 ft), an object 8 ft
    from the east line clears each side by the building's pairing (west 15 >= 12, east 8 >= 5) yet, read as part of
    the building, makes east the narrower side, 8 ft against 12: the east row waits on it; the west, now the wider
    side, has its 5 ft (review rounds 1-2: each side as the object pairs them). At 13 ft both are clear."""
    measured = {"side_yard_smaller": _record(15.0, 15.0), "side_yard_larger": _record(15.0, east)}
    values = {k: r["value"] for k, r in measured.items()}
    rules = {"r": {"check": "side_yard_smaller >= 12 and side_yard_larger >= 5"}}
    is_clear = present._clear_of_yards(measured, values, {"lot_surveyed": True}, rules)
    assert is_clear({"rule": "r", "_expr": "side_yard_smaller >= 12"}, "o") is west_clear
    assert is_clear({"rule": "r", "_expr": "side_yard_larger >= 5"}, "o") is east_clear


# ---- review round 2 ----------------------------------------------------------------------------------------------

def _solid(bid, x0, x1, z0, z1, floor=None):
    """A box solid over the box house's depth (y 30..80), x0..x1 across, z0..z1 high."""
    y0, y1 = 30, 80

    def ring(z):
        return [[x0, y0, z], [x1, y0, z], [x1, y1, z], [x0, y1, z]]
    faces = [{"points": ring(z0)}, {"points": ring(z1)}] + [
        {"points": [[a[0], a[1], z0], [b[0], b[1], z0], [b[0], b[1], z1], [a[0], a[1], z1]]}
        for a, b in zip(ring(0), ring(0)[1:] + ring(0)[:1])]
    return {"faces": faces, "id": bid, "layer": "Building", "problems": [], "role": "building",
            **({"floor": floor} if floor else {})}


# an R-3a house nearer its west line (walls 9 ft from it, eaves 7 ft) than its east (14 ft): R-3a asks 5 ft of the
# narrower side and 10 ft of the wider (§325-8), the eaves 2 ft less (§325-18B); every row complies
NEAR_WEST = dict(SITE, buildings=[_solid("f1", 9, 46, 0, 10, 10), _solid("f2", 9, 46, 10, 20, 10),
                                  _solid("roof", 7, 46, 20, 21)])
R3A = dict(FACTS, zone="R-3a", lot_surveyed=True)
R3A_SIDES = {"R-3a.side_yards#east", "R-3a.side_yards#west", "R-3a.yard_projections"}


@pytest.mark.parametrize("x1, rows", [
    (51.5, R3A_SIDES),          # 8.4 ft from the east line: east now the narrower side, so west (9 ft walls, 7 ft
                                # eaves) must meet the wider side's 10 ft and 8 ft: every side row waits on it
    (49, set()),                # 10.9 ft from it: still the wider side, and clear of its 10 ft yard
])
def test_an_object_that_makes_its_side_the_narrower_holds_the_other_sides_rows_too(x1, rows):
    """Review round 2: read as part of the building (§325-18A), an object nearer its side line than the building's
    narrower side makes its own side the narrower one. Then the other side is the wider and must meet the wider
    side's minimum, to the walls and to the eaves: the eaves row and the far side's row showed "complies"."""
    assert {r for r, i in check(site=NEAR_WEST, facts=R3A).items()
            if i["status"] != present.COMPLIES and r in R3A_SIDES} == set()
    items = check(thing(name="Deck", outline=box(48, 40, x1, 44)), site=NEAR_WEST, facts=R3A)
    assert {r for r in R3A_SIDES if items[r]["status"] == present.REVIEW} == rows
    assert all(items[r]["status"] == present.COMPLIES for r in R3A_SIDES - rows)
    assert not any(i["status"] == present.FAILS for i in items.values())


@pytest.mark.parametrize("east, clear", [(15, False), (25, True)])
def test_a_rules_own_needs_review_that_the_object_brings_on_holds_its_rows(east, clear):
    """A rule's review_when (R-3a's eaves: which side is the 10 ft one, open) that holds with the object read as part
    of the building keeps the row waiting, even where its check holds: the row complied for the building alone."""
    measured = {"side_yard_smaller": _record(12.0, 12.0), "side_yard_larger": _record(30.0, east)}
    values = {k: r["value"] for k, r in measured.items()}
    rules = {"r": {"check": "side_yard_smaller >= 5 and side_yard_larger >= 5",
                   "review_when": [{"when": "side_yard_larger < 20", "reason": "open"}]}}
    is_clear = present._clear_of_yards(measured, values, {"lot_surveyed": True}, rules)
    assert is_clear({"rule": "r", "_expr": "side_yard_larger >= 5"}, "o") is clear


@pytest.mark.parametrize("east, clear", [(8.4, False), (12.0, True)])
def test_the_eaves_swap_sides_with_the_walls(east, clear):
    """The eaves pair goes with the walls (§325-18B: eaves into the yard of their own side): an object 8.4 ft from the
    east line makes east the narrower side, so the west eaves (7 ft) must meet the wider side's 8 ft. By the
    building's pairing, or sorted by the eaves' own sizes, they meet the narrower's 3 ft and the row looked clear."""
    measured = {"side_yard_smaller": _record(9.0, 9.0), "side_yard_larger": _record(14.0, east),
                "side_yard_smaller_eaves": _record(7.0, 7.0), "side_yard_larger_eaves": _record(14.0, east)}
    values = {k: r["value"] for k, r in measured.items()}
    rules = {"r": {"check": "side_yard_smaller_eaves >= 3 and side_yard_larger_eaves >= 8"}}
    is_clear = present._clear_of_yards(measured, values, {"lot_surveyed": True}, rules)
    assert is_clear({"rule": "r", "_expr": "side_yard_smaller_eaves >= 3 and side_yard_larger_eaves >= 8"}, "o") is clear


# ---- review round 3 ----------------------------------------------------------------------------------------------

def _house(west, east, over_west=0.0, over_east=0.0):
    """A two-storey box house `west` and `east` ft from the side lot lines, its roof reaching past the walls."""
    x0, x1 = west, 60 - east
    return dict(SITE, buildings=[_solid("f1", x0, x1, 0, 10, 10), _solid("f2", x0, x1, 10, 20, 10),
                                 _solid("roof", x0 - over_west, x1 + over_east, 20, 21)])


@pytest.mark.parametrize("zone, surveyed, house", [
    ("R-3a", False, dict(west=7, east=11)),                   # tax map: a reading has both sides 9 ft (a tie)
    ("R-3a", True, dict(west=9, east=11, over_east=2)),       # the east overhang read as wall: 9 and 9
    ("R-2c", True, dict(west=9, east=11, over_east=2)),
])
def test_an_object_far_from_both_side_lines_leaves_the_buildings_own_side_pairing(zone, surveyed, house):
    """Review round 3: readings the building alone has (the tax map's lines, an overhang read as wall) may leave the
    sides tied; the building's rows are decided over them with its own pairing. A planter changing neither side
    yard keeps that pairing: no side row that complied for the building waits on it."""
    site, facts = _house(**house), dict(FACTS, zone=zone, lot_surveyed=surveyed)
    alone = check(site=site, facts=facts)
    rows = [r for r in alone if r.startswith(zone + ".side_yards") or r == zone + ".yard_projections"]
    complied = {r for r in rows if alone[r]["status"] == present.COMPLIES}
    assert complied
    items = check(thing(outline=box(20, 84, 26, 88)), site=site, facts=facts)
    assert {r for r in complied if items[r]["status"] != present.COMPLIES} == set()
