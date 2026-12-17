"""The building height's bounds for Table 504.3 (model_measurement/building_height.py): worked by hand on small
sites, and on the real Revit permit models, never a bound the model can't show."""
import copy
import json
from pathlib import Path

import pytest

from design_checker.site_json import to_site
from model_measurement import building_height as bh

REPO = Path(__file__).resolve().parents[3]
MODELS = REPO / "test_data/permit_models"


def _box(layer, x0, y0, z0, x1, y1, z1, problems=()):
    pts = [[x, y, z] for x in (x0, x1) for y in (y0, y1) for z in (z0, z1)]
    return {"id": f"{layer}-{z1}", "layer": layer, "faces": [{"points": pts[:4]}, {"points": pts[4:]}],
            "problems": list(problems)}


def _site(*parts, host="revit", **more):
    return {"units": "ft", "host": {"name": host, "version": "2027", "document": "t", "model_units": "ft"},
            "lot": None, "buildings": list(parts), "unsent": [], "left_out": [],
            "grade": {"source": "none", "points": []}, "inventory_complete": True, "problems": [], **more}


def _interior(*levels, openings=()):
    return {"format": "gordium.interior/1", "units": "ft", "openings": list(openings),
            "levels": [{"id": f"L{n}", "name": f"Level {n}", "elevation": z} for n, z in enumerate(levels, 1)]}


HOUSE = _site(_box("Walls", 0, 0, 0, 40, 30, 20), _box("Roofs", 0, 0, 20, 40, 30, 31.5))


def test_a_two_story_house_on_flat_ground_by_hand():
    # walls to 20 ft, the roof from its eaves at 20 ft to its ridge at 31.5 ft; ground stated flat at -1.5 ft:
    # most 31.5 + 1.5 = 33, least (the roof's lowest point) 20 + 1.5 = 21.5
    got = bh.bounds(HOUSE, _interior(0, 10), {"flat": -1.5})
    assert got["measures"] == {bh.MOST: 33.0, bh.LEAST: 21.5}
    assert got["not_measured"] == {}


def test_lower_ground_stated_at_an_opening_lowers_the_grade_plane_end():
    # a walk-out door with its ground at -4 ft: the grade plane may be as low as -4, so the most is 35.5
    got = bh.bounds(HOUSE, _interior(0, 10, openings=[{"id": "d", "ground_outside": -4}]), {"flat": -1.5})
    assert got["measures"][bh.MOST] == 35.5 and got["measures"][bh.LEAST] == 21.5


def test_ground_stated_above_the_flat_ground_is_a_contradiction():
    got = bh.bounds(HOUSE, _interior(0, 10, openings=[{"id": "d", "ground_outside": 2}]), {"flat": -1.5})
    assert got["measures"] == {} and set(got["not_measured"]) == {bh.MOST, bh.LEAST}


AROUND = [[-7, -7, -1.0], [47, -7, -3.0], [47, 37, -2.0], [-7, 37, -1.5]]     # 7 ft out at HOUSE's corners


def test_spot_grades_around_the_building_bound_the_grade_plane_by_their_lowest_and_highest():
    # Gordium's reading (story_place's): the ground between spot grades lies between their values, so the grade
    # plane is between the lowest finished spot (-3: most 31.5 + 3) and the highest (-1: least 20 + 1), and says so
    got = bh.bounds(HOUSE, _interior(0, 10), {"spots": AROUND})
    assert got["measures"] == {bh.MOST: 34.5, bh.LEAST: 21.0}
    assert got["more"]["reading"].startswith("Gordium's reading") and "-3 ft" in got["more"]["reading"]


@pytest.mark.parametrize("spots", [AROUND[:3], [[0, -2, -1.0], [40, -2, -3.0]], [[500, 500, 10.0]],
                                   [[20, 15, -1.0], [21, 15, -1.0], [22, 15, -1.0]],
                                   [[20, -1, -1.0], [41, 15, -3.0], [20, 31, -2.0], [-1, 15, -1.5]],
                                   [[-7, -7, -1.0], [47, -7, -1.0], [-7, 37, -1.0]]])
def test_spot_grades_not_around_the_building_6_ft_out_give_no_most(spots):
    """Review rounds 1 and 3: spots along some walls (a hillside's uphill front), far away, under the building, a foot
    off each wall's middle (its corners 6 ft out not between spots), or around three corners say nothing of the
    ground the grade plane is set from there, which may be lower: no low end, so no most; the least stays."""
    got = bh.bounds(HOUSE, _interior(0, 10), {"spots": spots})
    assert bh.MOST not in got["measures"] and "6 ft out" in got["not_measured"][bh.MOST]
    assert bh.LEAST in got["measures"]


@pytest.mark.parametrize("ground", [None, {"none": "no ground stated"}])
def test_no_ground_measures_nothing(ground):
    got = bh.bounds(HOUSE, _interior(0, 10), ground)
    assert got["measures"] == {}


def test_a_revit_model_with_no_roof_drawn_gives_no_most():
    site = _site(_box("Walls", 0, 0, 0, 40, 30, 20))
    got = bh.bounds(site, _interior(0, 10), {"flat": 0})
    assert got["measures"] == {} and "roof" in got["not_measured"][bh.MOST]


def test_a_rhino_building_is_its_massing_roof_and_all():
    site = _site(_box("Building", 0, 0, 0, 40, 30, 28), host="rhino")
    assert bh.bounds(site, _interior(0, 10), {"flat": 0})["measures"][bh.MOST] == 28


def test_a_roof_with_a_problem_gives_no_most_but_another_part_with_one_does():
    curved = "a building has a curved surface (not measured yet)"
    roof_bad = _site(_box("Walls", 0, 0, 0, 40, 30, 20), _box("Roofs", 0, 0, 20, 40, 30, 31.5, [curved]))
    assert bh.MOST not in bh.bounds(roof_bad, _interior(0, 10), {"flat": 0})["measures"]
    rail_bad = _site(_box("Railings", 0, 0, 0, 4, 3, 3, [curved]), *HOUSE["buildings"])
    assert bh.bounds(rail_bad, _interior(0, 10), {"flat": 0})["measures"][bh.MOST] == 31.5
    rhino_bad = _site(_box("Building", 0, 0, 0, 40, 30, 28, [curved]), host="rhino")
    assert bh.MOST not in bh.bounds(rhino_bad, _interior(0, 10), {"flat": 0})["measures"]


@pytest.mark.parametrize("change", [
    {"inventory_complete": False},
    {"unsent": [{"id": "u", "layer": "Roofs", "kind": "Roofs", "problem": "x"}]},
    {"unsent": [{"id": "u", "layer": "RVT Links", "kind": "a linked model", "problem": "x"}]},
    {"left_out": [{"id": "o", "layer": "Generic Models", "could_be_building": True, "touching": True,
                   "ground_like": False, "context": False}]},
    {"left_out": [{"id": "o", "layer": "Mass", "could_be_building": True, "touching": None,
                   "ground_like": False, "context": False}]},
])
def test_what_may_hide_a_higher_roof_gives_no_most(change):
    got = bh.bounds({**HOUSE, **change}, _interior(0, 10), {"flat": 0})
    assert bh.MOST not in got["measures"] and bh.MOST in got["not_measured"]


@pytest.mark.parametrize("change", [
    {"unsent": [{"id": "u", "layer": "Walls", "kind": "a Walls element with no geometry", "problem": "x"}]},
    {"left_out": [{"id": "o", "layer": "Furniture", "could_be_building": True, "touching": True,
                   "ground_like": False, "context": False}]},
    {"left_out": [{"id": "o", "layer": "Generic Models", "could_be_building": True, "touching": False,
                   "ground_like": False, "context": False}]},
])
def test_what_can_never_be_the_roof_is_passed_over(change):
    assert bh.bounds({**HOUSE, **change}, _interior(0, 10), {"flat": 0})["measures"][bh.MOST] == 31.5


def test_the_least_is_the_lowest_roof_never_a_storys_floor():
    """Review round 1: a loft's floor may stand above a sloped roof's average height, so the least is the lowest
    point of any roof drawn (the highest roof surface's average is never below its own lowest point)."""
    shed = _site(_box("Walls", 0, 0, 0, 40, 30, 20), _box("Roofs", 0, 0, 20, 40, 30, 56))
    got = bh.bounds(shed, _interior(0, 10, 42), {"flat": 0})
    assert got["measures"] == {bh.MOST: 56.0, bh.LEAST: 20.0}


def test_the_names_are_never_the_callers():
    """check.py's _with_height_bounds replaces whatever the values held under the measures' names."""
    from design_checker.check import _with_height_bounds
    from design_checker import code_scope
    got = _with_height_bounds({bh.MOST: 1, bh.LEAST: 0, "x": 2}, None, _interior(0, 10), {"flat": 0})
    assert bh.MOST not in got and bh.LEAST not in got and got["x"] == 2
    assert got[code_scope.HEIGHT_BOUNDS]["not_measured"][bh.MOST]
    got = _with_height_bounds({bh.MOST: 1, bh.LEAST: 0}, HOUSE, _interior(0, 10), {"flat": 0})
    assert (got[bh.MOST], got[bh.LEAST]) == (31.5, 20.0)


# --- the real permit models (Revit 2027 reads), each with ground stated flat at its "Grade" level where it has one --

REAL = {
    # 385 Rhode Island: one roof, read whole (its curved railings, stairs and a floor don't matter); highest point
    # 30.3656 ft (the ridge), its lowest point 19.0739 ft (the eaves); the model's Grade level, -2.125 ft, as the flat
    # ground
    "385_rhode_island": ({"flat": -2.125}, {bh.MOST: 32.4906, bh.LEAST: 21.1989}, None),
    # 422 Auburn: generic models touching the building (one may be a roof drawn as one): no most
    "422_auburn_ave": ({"flat": 0.0}, {}, "Generic Models"),
    # 365 Connecticut: generic models touching it too, and a roof with a curved surface
    "365_connecticut": ({"flat": 0.0}, {}, "Generic Models"),
    # 288 Linwood: no roof drawn (its attic levels' walls are the top): no most
    "288_linwood_ave": ({"flat": 0.0}, {}, "roof"),
}


@pytest.mark.parametrize("name", sorted(REAL))
def test_the_real_permit_models(name):
    ground, want, why = REAL[name]
    request = json.loads((MODELS / name / "revit_request_after_setup.json").read_text(encoding="utf-8"))
    got = bh.bounds(to_site(request["site"]), request["interior"], ground)
    assert got["measures"] == want
    if why:
        assert why in got["not_measured"][bh.MOST]


def test_385_with_its_roof_lowered_by_hand():
    """The same model with its roof moved 5 ft down: the most follows the highest point left (a wall's top or the
    roof's), never the roof that was there."""
    request = json.loads((MODELS / "385_rhode_island/revit_request_after_setup.json").read_text(encoding="utf-8"))
    site = to_site(request["site"])
    roof = next(b for b in site["buildings"] if b["layer"] == "Roofs")
    for f in roof["faces"]:
        f["points"] = [[x, y, z - 5] for x, y, z in f["points"]]
    rest = max(p[2] for b in site["buildings"] for f in b["faces"] for p in f["points"])
    got = bh.bounds(site, request["interior"], {"flat": -2.125})
    assert got["measures"][bh.MOST] == round(rest + 2.125, 4) < 32.4906


def test_the_twelve_unit_apartment_has_no_roof_drawn():
    request = json.loads((REPO / "test_data/test_sites/new_york/ithaca_city/twelve_unit_apartment/"
                          "revit_check_site_request.json").read_text(encoding="utf-8"))
    got = bh.bounds(to_site(request["site"]), request["interior"], {"flat": 0.0})
    assert "roof" in got["not_measured"][bh.MOST] and got["measures"] == {}


def test_never_a_crash_on_what_isnt_a_site():
    for site in (None, [], {"buildings": "x"}, {"buildings": [1]}, copy.deepcopy(HOUSE) | {"buildings": []}):
        got = bh.bounds(site, _interior(0, 10), {"flat": 0})
        assert bh.MOST not in got["measures"]


def test_spots_around_a_shed_far_off_never_stand_for_the_house():
    """Review round 2: a shed (or a garden wall) far from the house once widened the footprint, so spots around it
    stood for the house's own walls. Now the spots must surround the house and the shed together, 6 ft out."""
    shed = _site(*HOUSE["buildings"], _box("Walls", 140, -2, 0, 150, 42, 10))
    spots = AROUND + [[139, 20, -1.0], [151, 20, -1.0], [145, -3, -1.0], [145, 43, -1.0]]
    got = bh.bounds(shed, _interior(0, 10), {"spots": spots})
    assert bh.MOST not in got["measures"] and "6 ft out" in got["not_measured"][bh.MOST]


def test_eaves_widen_the_ground_the_spots_must_hold():
    """Review rounds 2 and 3: the building's outline from above takes in its eaves, so spots must stand 6 ft past
    them: 7 ft past the walls isn't enough under a 2.5 ft eave, 9 ft is."""
    eaves = _site(_box("Walls", 0, 0, 0, 40, 30, 20), _box("Roofs", -2.5, -2.5, 20, 42.5, 32.5, 31.5))
    assert bh.MOST not in bh.bounds(eaves, _interior(0, 10), {"spots": AROUND})["measures"]
    wide = [[-9, -9, -1.0], [49, -9, -3.0], [49, 39, -2.0], [-9, 39, -1.5]]
    assert bh.bounds(eaves, _interior(0, 10), {"spots": wide})["measures"][bh.MOST] == 34.5


def test_a_courtyard_a_notch_or_a_balcony_is_held_by_the_spots_around_it():
    """Review round 3: a courtyard, an L's notch or the ground under a balcony lies within the building's outline,
    so within spots that stand 6 ft out around it: under Gordium's reading their ground lies between those spots'
    values. Drawn as walls alone or under one slab with a hole, the answer is the same."""
    ring = [_box("Walls", 0, 0, 0, 40, 1, 20), _box("Walls", 0, 29, 0, 40, 30, 20), _box("Walls", 0, 0, 0, 1, 30, 20),
            _box("Walls", 39, 0, 0, 40, 30, 20), _box("Walls", 15, 10, 0, 25, 11, 20), _box("Walls", 15, 19, 0, 25, 20, 20),
            _box("Walls", 15, 10, 0, 16, 20, 20), _box("Walls", 24, 10, 0, 25, 20, 20), _box("Roofs", 0, 0, 20, 40, 30, 25)]
    got = bh.bounds(_site(*ring), _interior(0, 10), {"spots": AROUND})
    assert got["measures"] == {bh.MOST: 28.0, bh.LEAST: 21.0}
    slab = _site(*ring, _box("Floors", 0, 0, 0, 40, 30, 0.5))
    assert bh.bounds(slab, _interior(0, 10), {"spots": AROUND})["measures"] == got["measures"]


def test_the_6_ft_ring_is_never_drawn_short_at_a_corner():
    """Review round 4: a rounded ring drawn in short chords fell up to 0.46 ft inside 6 ft at each corner, so spots on
    its points left ground 5.6 to 6 ft off a corner outside them. Square corners reach past 6 ft everywhere."""
    from shapely.geometry import box
    ring = box(0, 0, 40, 30).buffer(6, quad_segs=2)
    spots = [[x, y, -1.0] for x, y in ring.exterior.coords[:-1]]
    assert bh.MOST not in bh.bounds(HOUSE, _interior(0, 10), {"spots": spots})["measures"]


def test_a_rows_reason_says_why_the_height_isnt_measured():
    """Review round 4: a Table 504.3 row that needs review because the height isn't measured says the measure's own
    reason (here, no roof drawn), never only "not measured"."""
    from design_checker import code_scope, each_part
    from rule_format.rulebook import REPO, Context, load
    ny = REPO / "regulations/jurisdictions/new_york/new_york_state_building"
    rule = next(r for r in load(ny / "5_building_code_rules/drafted/general/chapter_05.yaml")["rules"]
                if r["id"] == "general.bc_table_504_3_r_s13d")
    walls = _site(_box("Walls", 0, 0, 0, 40, 30, 20))
    got = bh.bounds(walls, _interior(0, 10), {"flat": 0})
    values = {"occupancy_group": "R-3", "construction_type": "VB", "sprinklered_903_3_1_1": False,
              "sprinklered_903_3_1_2": False, "sprinklered_903_3_1_3": True, "nfpa_13r_stated": False,
              "special_height_area_provisions": False, code_scope.HEIGHT_BOUNDS: got}
    out = each_part.check_parts([rule], {"story": [{"id": "L1", "name": "Level 1", "measures": {}}]}, values,
                                Context.for_jurisdiction(ny).allowed())
    [item] = [i for i in out["items"] if i["rule"] == rule["id"]]
    assert "no roof is drawn" in item["reason"], item["reason"]


def test_a_supports_object_is_passed_over_and_the_held_ones_are_counted_by_kind():
    """The Stack B eval (P3): the five-story's reason named a railing's Supports, the first object sent, though a
    support can never be its roof; the reason names each kind that may hide a higher part, with its count."""
    support = {"id": "s", "layer": "Supports", "could_be_building": True, "touching": True, "ground_like": False,
               "context": False}
    assert bh.bounds({**HOUSE, "left_out": [support]}, _interior(0, 10), {"flat": 0})["measures"][bh.MOST] == 31.5
    generic = [{"id": f"g{n}", "layer": "Generic Models", "name": f"Box {n}", "could_be_building": True,
                "touching": True, "ground_like": False, "context": False} for n in range(3)]
    mass = {"id": "m", "layer": "Mass", "could_be_building": True, "touching": None, "ground_like": False,
            "context": False}
    got = bh.bounds({**HOUSE, "left_out": [support, *generic, mass]}, _interior(0, 10), {"flat": 0})
    assert got["not_measured"][bh.MOST] == ("objects touching the building were left out (Generic Models (3), "
                                            "Mass (1)), so a higher part may be missing")
