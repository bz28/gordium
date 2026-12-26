"""Made-up lots with known answers: each measurement, and each case the law leaves unclear (never a guess)."""

import json
import math
from pathlib import Path
from typing import NamedTuple

import pytest
from shapely.geometry import LineString, MultiLineString, Polygon

from model_measurement.places.ithaca_city.measure import measure

FACTS = {"jurisdiction": "regulations/jurisdictions/new_york/ithaca_city", "street_line": [[[0, 0], [50, 0]]], "corner_lot": False, "lot_surveyed": True, "ground_is_flat": True,
         "grade_elevation": 0, "use": "one_family_detached", "stories": 2, "zone": "R-1b"}


def lot(points, curved=()):
    n = len(points)
    return {"id": "lot", "edges": [{"points": [list(points[i]), list(points[(i + 1) % n])], "curved": i in curved}
                                   for i in range(n)]}


def prism(outline, z0, z1, id="house"):
    """A solid: walls, floor and a flat roof over an outline."""
    n = len(outline)
    walls = [{"points": [[*outline[i], z0], [*outline[(i + 1) % n], z0], [*outline[(i + 1) % n], z1], [*outline[i], z1]]}
             for i in range(n)]
    return {"id": id, "faces": [{"points": [[x, y, z0] for x, y in outline]}, {"points": [[x, y, z1] for x, y in outline]},
                                *walls], "problems": []}


def box(x0, y0, x1, y1, z0=0, z1=30, id="house"):
    return prism([(x0, y0), (x1, y0), (x1, y1), (x0, y1)], z0, z1, id)


RECT = lot([(0, 0), (50, 0), (50, 100), (0, 100)])          # street along y = 0


def site(lot_=RECT, *buildings, problems=()):
    return {"units": "ft", "lot": lot_, "buildings": list(buildings) or [box(10, 25, 35, 65)], "problems": list(problems)}


def values(m):
    return {k: v["value"] for k, v in m.items()}


def test_a_plain_rectangular_lot():
    m = measure(site(), FACTS)
    assert values(m) == {"use": "one_family_detached", "district": "R-1b", "lot_area": 5000.0, "lot_width": 50.0, "lot_depth": 100.0,
                         "building_area": 1000.0, "building_height": 30.0, "stories": 2, "front_yard": 25.0,
                         "side_yard_smaller": 10.0, "side_yard_larger": 15.0, "rear_yard": 35.0,
                         "sleeping_rooms": None, "parking_spaces": None,
                         # stated by the architect (R-3a's note 7): not given here
                         "dwelling_units": None, "rooms_let_for_profit": None, "conversion": None,
                         # stated by the architect (R-2c's notes 4-6): not given here
                         "occupants": None, "occupants_most_in_one_unit": None,
                         "attached_units_in_building": None,
                         # stated by the architect (§325-19E, R-3a.abutting_r1): not given here
                         "abuts_r1_district": None,
                         # stated by the architect (§325-3B's dwellings, home occupations): not given here
                         "unrelated_persons": None, "unrelated_persons_with_children": None, "owner_occupied": None,
                         "functional_family_unit": None, "home_occupation": None, "home_occupation_area": None,
                         "home_occupation_unit_area": None, "accessory_dwelling_unit": None,
                         # one building, nothing standing apart: one primary building, read from the drawing; whether
                         # every primary building holds the lot's use is stated (not given here)
                         "primary_buildings": 1, "primary_buildings_same_use": None,
                         "south_hill_overlay": None, "stream_near_lot": None, "stream_distance": None,
                         # a flat roof: nothing sticks out, the yards to the eaves are the yards
                         "front_yard_eaves": 25.0, "side_yard_smaller_eaves": 10.0, "side_yard_larger_eaves": 15.0,
                         "rear_yard_eaves": 35.0,
                         # no accessory building: counted (0), nothing else to measure
                         "accessory_buildings": 0, "accessory_front_yard": None, "accessory_side_yard": None,
                         "accessory_rear_yard": None, "accessory_distances_apply": None,
                         # stated by the architect (the private garage, an accessory dwelling unit): not given here
                         "garage_cars": None, "private_garages": None, "adu_detached": None,
                         "adu_existing_building": None, "adus_on_parcel": None, "adu_bedrooms": None,
                         "adu_floor_area": None, "primary_floor_area": None,
                         # no ADU's building picked: nothing to measure
                         "adu_footprint": None, "adu_height": None, "adu_stories": None, "adu_front_yard": None,
                         "adu_side_yard": None, "adu_rear_yard": None,
                         "adu_in_primary_front_yard": None}
    (ax, ay), (bx, by) = m["front_yard"]["points"]                              # the working: where it was measured
    assert ay == 0 and by == 25 and ax == bx and 10 <= ax <= 35
    assert m["sleeping_rooms"]["reason"] == m["parking_spaces"]["reason"] == "enter bedrooms / parking spaces"
    assert {m[k]["reason"] for k in ("dwelling_units", "rooms_let_for_profit", "conversion")} == {
        "enter the dwelling units, the rooms let for profit, and whether it is a conversion"}
    assert m["occupants"]["reason"] == "enter the occupants (§325-3B OCCUPANT: in R-2c, every person with the right to occupy)"


def rotate(points, deg, about=(0, 0)):
    a = math.radians(deg)
    return [(about[0] + x * math.cos(a) - y * math.sin(a), about[1] + x * math.sin(a) + y * math.cos(a)) for x, y in points]


def test_a_tilted_lot_measures_the_same():
    corners = rotate([(0, 0), (50, 0), (50, 100), (0, 100)], 37)
    house = rotate([(10, 25), (35, 25), (35, 65), (10, 65)], 37)
    facts = {**FACTS, "street_line": [[list(corners[0]), list(corners[1])]]}
    m = measure(site(lot(corners), prism(house, 0, 30)), facts)
    for name, want in {"lot_area": 5000, "lot_width": 50, "lot_depth": 100, "building_area": 1000, "front_yard": 25,
                       "side_yard_smaller": 10, "side_yard_larger": 15, "rear_yard": 35}.items():
        assert m[name]["value"] == pytest.approx(want, abs=1e-6), name


def test_the_ground_level_is_where_height_starts():
    m = measure(site(RECT, box(10, 25, 35, 65, 2, 32)), {**FACTS, "grade_elevation": 2})
    assert m["building_height"]["value"] == 30.0


def test_a_curved_street_line_gives_two_readings_of_the_width():
    # a gently curved street (a 150 ft radius arc bulging 2.1 ft out: it turns 19 degrees in all)
    radius = 150
    sag = radius - math.sqrt(radius ** 2 - 25 ** 2)
    arc = [(x, -(math.sqrt(radius ** 2 - (x - 25) ** 2) - (radius - sag))) for x in range(0, 51)]
    edges = [{"points": [list(p) for p in arc], "curved": True},
             {"points": [[50, 0], [50, 100]]}, {"points": [[50, 100], [0, 100]]}, {"points": [[0, 100], [0, 0]]}]
    facts = {**FACTS, "street_line": [[[0, 0], [50, 0]]]}
    m = measure(site({"id": "lot", "edges": edges}), facts)
    assert m["lot_width"]["value"] is None and "curved street" in m["lot_width"]["reason"]
    assert [r["reading"] for r in m["lot_width"]["readings"]] == ["along the street line", "straight across, end to end (chord)"]
    # the street bulges away from the lot: the yard is the least distance from the curve to the house
    house = Polygon([(10, 25), (35, 25), (35, 65), (10, 65)])
    assert m["front_yard"]["value"] == round(LineString(arc).distance(house), 6)


def test_a_jog_gives_every_reading_of_the_side_lot_lines():
    # a 10 ft jog at the back left: is it a side lot line or part of the rear lot line? And the back line itself
    # could run on as the east side line (review round 8: every reading the geometry allows, none pruned by angle)
    jog = lot([(0, 0), (50, 0), (50, 90), (8, 90), (0, 96)])
    m = measure(site(jog), FACTS)
    assert m["lot_depth"]["value"] is None
    # the jog and the back line the rear: (90 + 96) / 2 = 93; the jog part of the west side: (90 + 106) / 2 = 98;
    # the back line part of the east side, the jog the rear: (90 + 42 + 96) / 2 = 114
    assert sorted(r["value"] for r in m["lot_depth"]["readings"]) == [93.0, 98.0, 114.0]
    assert "open question" in m["lot_depth"]["reason"]
    assert min(r["value"] for r in m["rear_yard"]["readings"]) == 25.0
    assert m["side_yard_smaller"]["value"] == 10.0


def test_a_corner_lot_has_a_front_yard_on_each_street_and_its_rear_opposite_the_address():
    """Scenario C1, worked by hand. The 50 x 100 lot, streets along y = 0 and x = 50; the house 10..35 x 25..65.
    §325-19C: "yards facing public streets shall conform to the minimum front yard requirements", so the front
    yard is the least distance to either street: min(25, 50 − 35 = 15) = 15. §325-8A(14)(d): the rear yard is
    opposite the street the address is on. Address on y = 0: rear line y = 100, rear yard 100 − 65 = 35; the side
    lot lines are x = 0 and x = 50, but x = 50 is a street (a front yard), so one side yard is left: 10 (checked
    against Column 13: both side measures are it). Lot depth = the side lot lines (100 + 100) / 2 = 100."""
    facts = {**FACTS, "corner_lot": True, "street_line": [[[0, 0], [50, 0]], [[50, 0], [50, 100]]],
             "street_ids": ["South St", "East St"], "address_street_line": [[[0, 0], [50, 0]]]}
    m = measure(site(), facts)
    assert (m["front_yard"]["value"], m["rear_yard"]["value"]) == (15.0, 35.0)
    assert (m["side_yard_smaller"]["value"], m["side_yard_larger"]["value"]) == (10.0, 10.0)
    assert m["lot_depth"]["value"] == 100.0
    # each yard carries only what applies to it (review round 1)
    assert "corner_lot_two_front_yards" in {b["id"] for b in m["front_yard"]["basis"]}
    assert "corner_lot_side_yard_column_13" in {b["id"] for b in m["side_yard_smaller"]["basis"]}
    assert "corner_lot_side_yard_column_13" not in {b["id"] for b in m["front_yard"]["basis"] + m["rear_yard"]["basis"]}
    # which street's frontage is the lot width isn't settled: both are read (50 on y = 0, 100 on x = 50)
    assert m["lot_width"]["value"] is None
    assert sorted(r["value"] for r in m["lot_width"]["readings"]) == [50.0, 100.0]
    # the address street not given: each street is read as it. Address on x = 50: the rear line is x = 0
    # (rear yard 10) and the one side yard is to y = 100 (35); lot depth (50 + 50) / 2 = 50
    m = measure(site(), {k: v for k, v in facts.items() if k != "address_street_line"})
    assert m["front_yard"]["value"] == 15.0                      # every street is a front, whichever it is
    assert sorted(r["value"] for r in m["rear_yard"]["readings"]) == [10.0, 35.0]
    assert sorted(r["value"] for r in m["side_yard_smaller"]["readings"]) == [10.0, 35.0]
    assert sorted(r["value"] for r in m["lot_depth"]["readings"]) == [50.0, 100.0]
    assert "address street" in m["rear_yard"]["reason"]
    # an address street that isn't one of the streets given: asked again, never guessed
    m = measure(site(), {**facts, "address_street_line": [[[0, 0], [0, 100]]]})
    assert m["rear_yard"]["value"] is None and m["rear_yard"]["reason"].startswith("the address street given")


def test_no_street_side_given():
    m = measure(site(), {**FACTS, "street_line": None})
    for name in ("lot_width", "lot_depth", "front_yard", "side_yard_smaller", "side_yard_larger", "rear_yard"):
        assert m[name]["value"] is None and m[name]["reason"].startswith("the street side isn't given")
    assert m["lot_area"]["value"] == 5000 and m["building_height"]["value"] == 30


def test_a_street_line_that_isnt_a_lot_line():
    m = measure(site(), {**FACTS, "street_line": [[[0, 0], [40, 0]]]})
    assert m["front_yard"]["value"] is None and "doesn't match a lot line" in m["front_yard"]["reason"]


def test_a_building_outside_the_lot():
    # wholly off the lot: nothing can be measured against it
    m = measure(site(RECT, box(60, 25, 85, 65)), FACTS)
    for name in ("front_yard", "side_yard_smaller", "side_yard_larger", "rear_yard", "building_area"):
        assert m[name]["value"] is None and m[name]["reason"].startswith("a building isn't inside the lot: ")
    assert m["building_height"]["value"] == 30
    # crossing the side lot line (x = 50): measured, the yard to that line is 0 and it says it crosses it
    m = measure(site(RECT, box(40, 25, 65, 65)), FACTS)
    assert m["side_yard_smaller"]["value"] == 0.0
    assert m["side_yard_smaller"]["crossings"] == [{"who": "the main building", "lines": ["side"]}]
    assert m["building_area"]["crossings"] and m["front_yard"]["value"] == 25.0


def test_two_buildings_need_the_main_one_picked():
    garage = box(30, 75, 48, 95, 0, 12, id="garage")
    m = measure(site(RECT, box(10, 25, 35, 65), garage), FACTS)
    assert m["building_area"]["value"] == 1000 + 360          # every building counts toward coverage
    for name in ("front_yard", "rear_yard", "building_height"):
        assert m[name]["value"] is None and m[name]["reason"] == "more than one building: pick the main building"
    picked = measure(site(RECT, box(10, 25, 35, 65), garage), {**FACTS, "main_building": "house"})
    assert picked["front_yard"]["value"] == 25          # the garage is farther from the street than the house
    # the garage stands apart, 5 ft from the rear line: an accessory building (§325-25: the chart's yards are
    # to the main building) or a freestanding deck (part of the building, §325-18A)? Both read until it's listed.
    assert picked["rear_yard"]["value"] is None
    assert sorted(r["value"] for r in picked["rear_yard"]["readings"]) == [5.0, 35.0]
    assert "freestanding deck" in picked["rear_yard"]["reason"]
    assert picked["side_yard_smaller"]["value"] is None
    assert sorted(r["value"] for r in picked["side_yard_smaller"]["readings"]) == [2.0, 10.0]
    # listed as an accessory building: the yards are to the house, and the garage has its own distances
    # (§325-25): from the street 75, from the side lot lines min(30, 50 − 48 = 2) = 2, from the rear 100 − 95 = 5
    listed = measure(site(RECT, box(10, 25, 35, 65), garage), {**FACTS, "accessory_buildings": ["garage"]})
    assert (listed["rear_yard"]["value"], listed["side_yard_smaller"]["value"]) == (35.0, 10.0)
    assert listed["accessory_buildings"]["value"] == 1
    assert (listed["accessory_front_yard"]["value"], listed["accessory_side_yard"]["value"],
            listed["accessory_rear_yard"]["value"]) == (75.0, 2.0, 5.0)


def test_an_overhang_counts_for_coverage_and_gives_two_readings_of_the_yards():
    # an upper floor sticking out 3 ft toward the street, from 10 ft up
    walls = box(10, 25, 35, 65, 0, 10)
    upper = box(10, 22, 35, 65, 10, 30, id="upper")
    house = {"id": "house", "faces": walls["faces"] + upper["faces"], "problems": []}
    m = measure(site(RECT, house), FACTS)
    # coverage is everything above ground seen from above (the coverage_seen_from_above finding): 25 x 43
    assert m["building_area"]["value"] == 1075.0
    assert [b["id"] for b in m["building_area"]["basis"]] == ["coverage_seen_from_above"]
    # an upper floor is part of the building (the law, yards_to_nearest_part); a bay window would be a projection:
    # the model can't tell which, so both are read
    assert m["front_yard"]["value"] is None
    assert sorted(r["value"] for r in m["front_yard"]["readings"]) == [22.0, 25.0]
    assert "bay window" in m["front_yard"]["reason"]
    assert m["rear_yard"]["value"] == 35.0                      # nothing sticks out at the back
    assert m["building_height"]["value"] == 30.0                # the underside of the upper floor isn't a roof


def test_a_pitched_roof_is_measured_midway_between_eave_and_ridge():
    """A gable with no overhang: walls to 20 ft, ridge 30 ft. The finding pitched_roof_midpoint (Gordium's reading):
    midway between eave and ridge. Which eave is open (height_of_building#1), but with no overhang the underside
    of the eave, the wall plate and the drip edge are all the 20 ft roof edge: (20 + 30) / 2 = 25 under every one."""
    eave, ridge = 20, 30
    gable = [(10, 25, eave), (35, 25, eave), (35, 45, ridge), (10, 45, ridge)]   # one sloped half
    other = [(10, 45, ridge), (35, 45, ridge), (35, 65, eave), (10, 65, eave)]
    house = box(10, 25, 35, 65, 0, eave)
    house["faces"] = [f for f in house["faces"] if not all(p[2] == eave for p in f["points"])]
    house["faces"] += [{"points": [list(p) for p in gable]}, {"points": [list(p) for p in other]}]
    m = measure(site(RECT, house), FACTS)["building_height"]
    assert m["value"] == 25.0 and m["reason"] is None
    assert [(r["named"], r["value"]) for r in m["readings"]] == [
        ({"height_of_building#1": "lowest_eave"}, 25.0), ({"height_of_building#1": "wall_plate"}, 25.0),
        ({"height_of_building#1": "drip_edge"}, 25.0)]
    assert [(b["id"], b["kind"]) for b in m["basis"]] == [("pitched_roof_midpoint", "reading")]


def test_no_ground_level_stops_the_height_but_not_the_plan():
    """The grade decides height and stories (spec C3); yards and building area are measured where the building
    meets the ground, its own base, so they still are."""
    m = measure(site(), {**FACTS, "grade_elevation": None})
    assert m["building_height"]["value"] is None and m["building_height"]["reason"].startswith("the ground level isn't given")
    for name in ("building_area", "front_yard", "rear_yard"):
        assert m[name]["value"] is not None, name
    assert m["lot_depth"]["value"] == 100


def test_problems_reading_the_model_stop_every_lot_measurement():
    m = measure(site(problems=["2 closed outlines on the Site layer: pick the lot"]), FACTS)
    assert m["lot_area"]["value"] is None and m["lot_area"]["reason"] == "2 closed outlines on the Site layer: pick the lot"
    assert m["building_height"]["value"] == 30


def test_a_lot_that_isnt_closed_or_crosses_itself():
    open_lot = {"id": "lot", "edges": [{"points": [[0, 0], [50, 0]]}, {"points": [[50, 0], [50, 100]]},
                                       {"points": [[50, 100], [0, 100]]}]}
    assert "closed loop" in measure(site(open_lot), FACTS)["lot_area"]["reason"]
    bowtie = lot([(0, 0), (50, 100), (50, 0), (0, 100)])
    assert "crosses itself" in measure(site(bowtie), FACTS)["lot_area"]["reason"]


def test_a_building_with_a_problem_isnt_measured():
    bad = box(10, 25, 35, 65)
    bad["problems"] = ["a building has a curved surface (not measured yet)"]
    m = measure(site(RECT, bad), FACTS)
    assert m["building_height"]["value"] is None and m["front_yard"]["reason"] == "a building has a curved surface (not measured yet)"


def test_float_noise_never_moves_a_value_across_a_limit_by_more_than_a_millionth():
    nudged = box(10, 25.0000000001, 35, 65)
    assert measure(site(RECT, nudged), FACTS)["front_yard"]["value"] == 25.0


def rounded_corner_lot():
    """Streets along y = 0 and x = 50 meeting through a 10 ft radius curve, tangent to both."""
    arc = [(40 + 10 * math.sin(math.radians(a)), 10 - 10 * math.cos(math.radians(a))) for a in range(0, 91, 5)]
    edges = [{"points": [[0, 0], [40, 0]]}, {"points": [list(p) for p in arc], "curved": True},
             {"points": [[50, 10], [50, 100]]}, {"points": [[50, 100], [25, 100]]}, {"points": [[25, 100], [0, 100]]},
             {"points": [[0, 100], [0, 0]]}]
    street = [[[0, 0], [40, 0]], [list(arc[0]), list(arc[-1])], [[50, 10], [50, 100]]]
    return {"id": "lot", "edges": edges}, street


def test_a_corner_lot_with_a_rounded_corner_measures_the_front_to_every_street_line():
    # the house 10..35 x 25..65: 25 from y = 0, 15 from x = 50, farther from the curve (§325-19C: each yard
    # facing a street is a front yard)
    corner, street = rounded_corner_lot()
    m = measure(site(corner), {**FACTS, "corner_lot": True, "street_line": street,
                               "street_ids": ["South St", "South St", "East St"]})     # the curve on the south street
    assert m["front_yard"]["value"] == 15.0
    # which street the address is on isn't given: the rear yard is read with each end of the street lines as it
    assert m["rear_yard"]["value"] is None and "address street" in m["rear_yard"]["reason"]
    assert {r["value"] for r in m["rear_yard"]["readings"]} >= {10.0, 35.0}


def test_a_porch_or_deck_drawn_as_its_own_solid_counts_for_the_front_and_rear_yards():
    porch = box(15, 20, 30, 30, 0, 3, id="porch")       # 20 ft from the street; the house is 30 ft back
    deck = box(15, 65, 30, 85, 0, 3, id="deck")         # 15 ft from the rear line; the house is 35 ft
    m = measure(site(RECT, box(10, 30, 35, 65), porch, deck), {**FACTS, "main_building": "house"})
    # touching the house, both are part of it (§325-18A; steps too, Gordium's reading steps_count): the yards are
    # measured to them, with no question left
    assert (m["front_yard"]["value"], m["rear_yard"]["value"]) == (20.0, 15.0)
    assert {b["id"] for b in m["front_yard"]["basis"]} >= {"yards_to_nearest_part", "steps_count"}
    assert m["accessory_buildings"]["value"] == 0           # neither stands apart


def test_a_lot_with_every_line_on_a_street_gives_a_reason_not_a_crash():
    every = [[[0, 0], [50, 0]], [[50, 0], [50, 100]], [[50, 100], [0, 100]], [[0, 100], [0, 0]]]
    m = measure(site(), {**FACTS, "street_line": every})
    for name in ("lot_width", "front_yard", "rear_yard", "lot_depth"):
        assert m[name]["value"] is None and m[name]["reason"].startswith("every lot line is on a street")


def test_whether_it_is_a_corner_lot_is_stated_never_guessed():
    m = measure(site(), {**FACTS, "corner_lot": None})
    for name in ("lot_width", "front_yard", "side_yard_smaller", "rear_yard", "lot_depth"):
        assert m[name]["value"] is None and m[name]["reason"].startswith("say whether this is a corner lot"), name
    # two street lines that bend only a little, stated as one street: measured as one frontage
    bend = lot([(0, 0), (50, 0), (99, 10), (99, 110), (0, 100)])
    one = measure(site(bend, box(10, 25, 35, 65)), {**FACTS, "street_line": [[[0, 0], [50, 0]], [[50, 0], [99, 10]]]})
    assert one["lot_width"]["value"] == round(50 + math.hypot(49, 10), 6)


def test_a_corner_lot_with_only_one_street_given_measures_no_yard():
    # one street that bends 11.5 degrees is given; the second street (x = 99) isn't: nothing is measured to it
    bend = lot([(0, 0), (50, 0), (99, 10), (99, 110), (0, 100)])
    m = measure(site(bend, box(30, 40, 97, 80)), {**FACTS, "corner_lot": True, "street_ids": ["A St", "A St"],
                                                   "street_line": [[[0, 0], [50, 0]], [[50, 0], [99, 10]]]})
    for name in ("front_yard", "lot_width", "rear_yard", "accessory_front_yard"):
        assert m[name]["value"] is None and m[name]["reason"].startswith("a corner lot, but"), name


def test_a_taller_part_drawn_as_its_own_solid_counts_for_the_height():
    house, tower = box(10, 25, 35, 65, 0, 30), box(10, 65, 20, 70, 0, 45, id="tower")
    m = measure(site(RECT, house, tower), {**FACTS, "main_building": "house"})
    # (#18: a solid touching the main building is part of it, §325-18A: read together, the highest roof counts)
    assert m["building_height"]["value"] == 45.0
    apart = box(10, 68, 20, 73, 0, 45, id="tower")                # standing 3 ft apart: maybe an accessory building
    m = measure(site(RECT, house, apart), {**FACTS, "main_building": "house"})
    assert m["building_height"]["value"] is None
    assert sorted({r["value"] for r in m["building_height"]["readings"]}) == [30.0, 45.0]
    garage = box(30, 75, 48, 95, 0, 12, id="garage")             # a lower solid doesn't change the height
    assert measure(site(RECT, house, garage), {**FACTS, "main_building": "house"})["building_height"]["value"] == 30.0


def sloped_roof_box(x0, y0, x1, y1, low, high, id):
    """A box whose roof slopes from `low` (at y0) to `high` (at y1) in one plane."""
    base = [(x0, y0), (x1, y0), (x1, y1), (x0, y1)]
    top = {(x0, y0): low, (x1, y0): low, (x1, y1): high, (x0, y1): high}
    walls = [{"points": [[*base[i], 0], [*base[(i + 1) % 4], 0], [*base[(i + 1) % 4], top[base[(i + 1) % 4]]],
                         [*base[i], top[base[i]]]]} for i in range(4)]
    return {"id": id, "faces": [{"points": [[x, y, 0] for x, y in base]},
                                {"points": [[x, y, top[(x, y)]] for x, y in base]}, *walls], "problems": []}


def test_a_low_slope_roof_is_also_read_as_flat_to_its_highest_level():
    """Z-37 (2026-12-17): §325-3 HEIGHT OF BUILDING measures "a flat or mansard roof" to its highest level and "a
    pitched ... roof" to its average height, and doesn't say which a low-slope roof (under 2 in 12: IBC 2024 §202
    LOW SLOPE) is. A shed roof 33.4 -> 36.6 ft over 40 ft (0.96 in/ft) read only at its midpoint was 35.0 ft, a
    PASS against R-1b's 35 ft; now it is also read to its top, 36.6 ft, so the readings differ: needs review."""
    from model_measurement.places.ithaca_city.measure import LOW_SLOPE_QUESTION
    m = measure(site(RECT, sloped_roof_box(10, 25, 35, 65, 33.4, 36.6, "house")), FACTS)["building_height"]
    assert m["value"] is None and sorted({r["value"] for r in m["readings"]}) == [35.0, 36.6]
    assert "low-slope, read as flat: to its highest level" in [r["reading"] for r in m["readings"]]
    assert LOW_SLOPE_QUESTION in m["reason"]
    steep = measure(site(RECT, sloped_roof_box(10, 25, 35, 65, 26, 34, "house")), FACTS)["building_height"]
    assert steep["value"] == 30.0           # 2.4 in 12: pitched, at its midpoint, as before


def test_a_roof_with_a_drainage_slope_is_flat_and_measured_to_its_highest_point():
    m = measure(site(RECT, sloped_roof_box(10, 25, 35, 65, 29.8, 30, "house")), FACTS)   # 1/4 inch per foot
    assert m["building_height"]["value"] == 30.0


def test_another_solid_whose_height_cant_be_read_is_never_dropped():
    house = box(10, 25, 35, 65, 0, 30)
    flat_slab = {"id": "slab", "faces": [{"points": [[30, 75, 0], [45, 75, 0], [45, 90, 0]]}], "problems": []}
    m = measure(site(RECT, house, flat_slab), {**FACTS, "main_building": "house"})
    # a single face encloses nothing: found by the measuring itself, never a dropped height (main-building round 4)
    assert m["building_height"]["value"] is None and m["building_height"]["reason"] == "a building isn't a closed solid: slab"
    wing = sloped_roof_box(10, 65, 20, 75, 44.8, 45, "wing")            # a 45 ft wing with a drainage slope
    m = measure(site(RECT, house, wing), {**FACTS, "main_building": "house"})
    # (#18: a solid touching the main building is part of it, §325-18A: read together, the highest roof counts)
    assert m["building_height"]["value"] == 45.0


def test_a_mansard_is_for_the_architects_and_a_flat_roof_over_a_lower_pitched_wing_is_flat():
    # a mansard: walls to 20 ft, sides sloping in 2 ft up to a level deck at 30 ft ("the highest level of a ...
    # mansard roof")
    low = [(10, 25), (35, 25), (35, 65), (10, 65)]
    deck = [(12, 27), (33, 27), (33, 63), (12, 63)]
    walls = [{"points": [[*low[i], 0], [*low[(i + 1) % 4], 0], [*low[(i + 1) % 4], 20], [*low[i], 20]]} for i in range(4)]
    sides = [{"points": [[*low[i], 20], [*low[(i + 1) % 4], 20], [*deck[(i + 1) % 4], 30], [*deck[i], 30]]} for i in range(4)]
    mansard = {"id": "house", "problems": [], "faces": [{"points": [[x, y, 0] for x, y in low]},
                                                         {"points": [[x, y, 30] for x, y in deck]}, *walls, *sides]}
    m = measure(site(RECT, mansard), FACTS)["building_height"]
    # a level deck and sloped sides at the top: a mansard (to its highest level, 30) or a hip roof with a deck
    # (to its average height, 25)? The architects decide; every reading is listed, and both questions named
    assert m["value"] is None and "mansard" in m["reason"]
    assert "which eave" not in m["reason"]          # no overhang: every eave reading gives the same 25
    assert sorted(r["value"] for r in m["readings"]) == [25.0, 25.0, 25.0, 30.0]    # each eave reading: 25
    # a flat 30 ft house with a lower gable (eave 8, ridge 14) in the same solid: the highest section is flat
    house = box(10, 25, 35, 65, 0, 30)
    gable = [{"points": [[35, 30, 8], [45, 30, 8], [45, 40, 14], [35, 40, 14]]},
             {"points": [[35, 40, 14], [45, 40, 14], [45, 50, 8], [35, 50, 8]]},
             {"points": [[35, 30, 0], [35, 50, 0], [45, 50, 0], [45, 30, 0]]}]     # its floor: a solid encloses
    house["faces"] += gable
    assert measure(site(RECT, house), FACTS)["building_height"]["value"] == 30.0


def test_a_pitched_house_with_a_low_garage_names_the_roof_question_once():
    eave, ridge = 20, 30
    house = box(10, 25, 35, 65, 0, eave)
    house["faces"] = [f for f in house["faces"] if not all(p[2] == eave for p in f["points"])]
    house["faces"] += [{"points": [[10, 25, eave], [35, 25, eave], [35, 45, ridge], [10, 45, ridge]]},
                       {"points": [[10, 45, ridge], [35, 45, ridge], [35, 65, eave], [10, 65, eave]]}]
    garage = box(30, 75, 48, 95, 0, 12, id="garage")
    m = measure(site(RECT, house, garage), {**FACTS, "main_building": "house"})["building_height"]
    # every eave reading gives 25 (no overhang) and the 12 ft garage changes nothing: no question is left
    assert m["value"] == 25.0 and m["reason"] is None


def test_a_gable_with_a_level_ridge_strip_is_not_decided_as_flat():
    eave, ridge = 20, 30
    house = box(10, 25, 35, 65, 0, eave)
    house["faces"] = [f for f in house["faces"] if not all(p[2] == eave for p in f["points"])]
    house["faces"] += [{"points": [[10, 25, eave], [35, 25, eave], [35, 44.75, ridge], [10, 44.75, ridge]]},
                       {"points": [[10, 44.75, ridge], [35, 44.75, ridge], [35, 45.25, ridge], [10, 45.25, ridge]]},
                       {"points": [[10, 45.25, ridge], [35, 45.25, ridge], [35, 65, eave], [10, 65, eave]]}]
    m = measure(site(RECT, house), FACTS)["building_height"]
    assert m["value"] is None and 25.0 in [r["value"] for r in m["readings"]]


def test_the_height_reason_names_only_the_questions_that_change_it():
    flat = box(10, 25, 35, 65, 0, 30)
    pitched_garage = box(36, 70, 48, 95, 0, 20, id="garage")
    pitched_garage["faces"] = [f for f in pitched_garage["faces"] if not all(p[2] == 20 for p in f["points"])]
    pitched_garage["faces"] += [{"points": [[36, 70, 20], [48, 70, 20], [48, 82.5, 50], [36, 82.5, 50]]},
                                {"points": [[36, 82.5, 50], [48, 82.5, 50], [48, 95, 20], [36, 95, 20]]}]
    m = measure(site(RECT, flat, pitched_garage), {**FACTS, "main_building": "house"})["building_height"]
    # the garage's gable: (20 + 50) / 2 = 35 under every eave reading; whether it is part of the building changes
    # the height (30 or 35), so only that question is named
    assert sorted({r["value"] for r in m["readings"]}) == [30.0, 35.0]
    assert "§325-25" in m["reason"] and "pitched roof" not in m["reason"]
    low_garage = box(30, 75, 48, 95, 0, 12, id="garage")
    m = measure(site(RECT, flat, low_garage), {**FACTS, "main_building": "house"})["building_height"]
    assert m["value"] == 30.0                                             # the garage changes nothing


def test_a_low_shed_with_its_own_roof_question_changes_nothing_and_isnt_asked_about():
    eave, ridge = 20, 30
    house = box(10, 25, 35, 65, 0, eave)
    house["faces"] = [f for f in house["faces"] if not all(p[2] == eave for p in f["points"])]
    house["faces"] += [{"points": [[10, 25, eave], [35, 25, eave], [35, 45, ridge], [10, 45, ridge]]},
                       {"points": [[10, 45, ridge], [35, 45, ridge], [35, 65, eave], [10, 65, eave]]}]
    shed = box(36, 75, 48, 95, 0, 8, id="shed")                      # walls 8, a mansard-like top at 12
    shed["faces"] = [f for f in shed["faces"] if not all(p[2] == 8 for p in f["points"])]
    deck = [(38, 77), (46, 77), (46, 93), (38, 93)]
    low = [(36, 75), (48, 75), (48, 95), (36, 95)]
    shed["faces"] += [{"points": [[x, y, 12] for x, y in deck]}]
    shed["faces"] += [{"points": [[*low[i], 8], [*low[(i + 1) % 4], 8], [*deck[(i + 1) % 4], 12], [*deck[i], 12]]}
                      for i in range(4)]
    m = measure(site(RECT, house, shed), {**FACTS, "main_building": "house"})["building_height"]
    assert m["value"] == 25.0 and m["reason"] is None              # the shed (10 to 12 ft) is never the tallest


def test_a_flat_other_solid_gives_no_duplicate_roof_readings():
    m = measure(site(RECT, box(10, 25, 35, 65, 0, 30), box(10, 68, 20, 73, 0, 45, id="tower")),
                {**FACTS, "main_building": "house"})["building_height"]      # the tower apart (touching: one building)
    assert [r["value"] for r in m["readings"]] == [30.0, 45.0]
    assert not any("read low" in r["reading"] for r in m["readings"])


def test_only_the_questions_of_solids_that_can_change_the_height_are_named():
    house = box(10, 25, 35, 65, 0, 10)
    shed = box(36, 75, 48, 95, 0, 8, id="shed")                      # a mansard-like top at 12: never the tallest
    shed["faces"] = [f for f in shed["faces"] if not all(p[2] == 8 for p in f["points"])]
    deck, low = [(38, 77), (46, 77), (46, 93), (38, 93)], [(36, 75), (48, 75), (48, 95), (36, 95)]
    shed["faces"] += [{"points": [[x, y, 12] for x, y in deck]}]
    shed["faces"] += [{"points": [[*low[i], 8], [*low[(i + 1) % 4], 8], [*deck[(i + 1) % 4], 12], [*deck[i], 12]]}
                      for i in range(4)]
    tower = box(10, 66, 20, 72, 0, 30, id="tower")                   # a gable tower: eave 30, ridge 40
    tower["faces"] = [f for f in tower["faces"] if not all(p[2] == 30 for p in f["points"])]
    tower["faces"] += [{"points": [[10, 66, 30], [20, 66, 30], [20, 69, 40], [10, 69, 40]]},
                       {"points": [[10, 69, 40], [20, 69, 40], [20, 72, 30], [10, 72, 30]]}]
    m = measure(site(RECT, house, shed, tower), {**FACTS, "main_building": "house"})["building_height"]
    # the tower: (30 + 40) / 2 = 35 under every eave reading; the house alone is 10
    assert m["value"] is None and sorted({r["value"] for r in m["readings"]}) == [10.0, 35.0]
    assert "§325-25" in m["reason"] and "mansard" not in m["reason"] and "pitched roof" not in m["reason"]


def test_something_above_the_main_roof_is_for_the_architects():
    house = box(10, 25, 35, 65, 0, 30)
    chimney = box(12, 27, 15, 30, 30, 34)
    house["faces"] = [f for f in house["faces"] if not (all(p[2] == 30 for p in f["points"]))] + [
        {"points": [[10, 25, 30], [35, 25, 30], [35, 65, 30], [10, 65, 30]]}] + [
        f for f in chimney["faces"] if not all(p[2] == 30 for p in f["points"])]
    m = measure(site(RECT, house), FACTS)["building_height"]
    assert m["value"] is None and "rises above the main roof" in m["reason"]
    assert sorted(r["value"] for r in m["readings"]) == [30.0, 34.0]
    # with a low garage too, the question isn't lost
    garage = box(30, 75, 48, 95, 0, 12, id="garage")
    m = measure(site(RECT, house, garage), {**FACTS, "main_building": "house"})["building_height"]
    assert m["value"] is None and "rises above the main roof" in m["reason"]


def test_a_lot_not_from_a_survey_and_sloped_ground_need_review():
    m = measure(site(), {**FACTS, "lot_surveyed": False})
    assert m["lot_area"]["value"] is None and "survey" in m["lot_area"]["reason"]
    assert m["lot_area"]["readings"][0]["value"] == 5000.0
    m = measure(site(), {**FACTS, "ground_is_flat": False})
    assert m["building_height"]["value"] is None and m["building_height"]["reason"].startswith("sloped ground")
    for name in ("building_area", "front_yard"):            # the plan: at the building's base
        assert m[name]["value"] is not None, name
    m = measure(site(), {**FACTS, "ground_is_flat": None, "lot_surveyed": None})
    assert m["building_height"]["reason"] == "say whether the ground is flat"
    assert m["lot_area"]["reason"] == "say whether the lot outline is from a survey"


def test_a_pitched_house_with_a_chimney_is_read_as_pitched_without_it():
    eave, ridge = 20, 30
    house = box(10, 25, 35, 65, 0, eave)
    house["faces"] = [f for f in house["faces"] if not all(p[2] == eave for p in f["points"])]
    house["faces"] += [{"points": [[10, 25, eave], [35, 25, eave], [35, 45, ridge], [10, 45, ridge]]},
                       {"points": [[10, 45, ridge], [35, 45, ridge], [35, 65, eave], [10, 65, eave]]}]
    chimney = box(20, 44, 23, 47, ridge, 34, id="c")
    house["faces"] += [f for f in chimney["faces"] if not all(p[2] == ridge for p in f["points"])]
    m = measure(site(RECT, house), FACTS)["building_height"]
    assert m["value"] is None and {r["value"] for r in m["readings"]} == {25.0, 34.0}
    assert "rises above the main roof" in m["reason"]


def test_a_soffit_is_never_a_roof():
    # a 29 ft box with a 30 ft roof slab overhanging 2 ft all round: the height is simply 30
    walls = box(10, 25, 35, 65, 0, 29)
    slab = box(8, 23, 37, 67, 29, 30, id="slab")
    house = {"id": "house", "problems": [], "faces": [f for f in walls["faces"] if not all(p[2] == 29 for p in f["points"])]
             + [f for f in slab["faces"] if not all(p[2] == 29 for p in f["points"])]
             + [{"points": [[8, 23, 29], [37, 23, 29], [37, 67, 29], [8, 67, 29]],
                 "holes": [[[10, 25, 29], [35, 25, 29], [35, 65, 29], [10, 65, 29]]]}]}
    m = measure(site(RECT, house), FACTS)["building_height"]
    assert m["value"] == 30.0 and m["reason"] is None and "flat roof" in m["how"]


def test_a_higher_pitched_part_is_read_as_pitched_too():
    eave, ridge = 20, 30
    house = box(10, 25, 35, 65, 0, eave)
    house["faces"] = [f for f in house["faces"] if not all(p[2] == eave for p in f["points"])]
    house["faces"] += [{"points": [[10, 25, eave], [35, 25, eave], [35, 45, ridge], [10, 45, ridge]]},
                       {"points": [[10, 45, ridge], [35, 45, ridge], [35, 65, eave], [10, 65, eave]]}]
    tower = box(12, 40, 18, 50, ridge, 30)                          # a small gable part, eave 30 ridge 40
    house["faces"] += [{"points": [[12, 40, 30], [18, 40, 30], [18, 45, 40], [12, 45, 40]]},
                       {"points": [[12, 45, 40], [18, 45, 40], [18, 50, 30], [12, 50, 30]]}]
    m = measure(site(RECT, house), FACTS)["building_height"]
    assert {r["value"] for r in m["readings"]} == {25.0, 35.0}     # the main gable, or the part above it


def test_a_hip_roof_over_a_soffit_drawn_as_one_face_is_read_as_pitched():
    # walls 30 x 30 to 20 ft; a hip roof from a 36 x 36 eave at 20 ft up to a point at 30 ft; the soffit under
    # the overhang drawn as one level 36 x 36 face at 20 ft (larger than any roof slope, but covered by them)
    walls = box(10, 25, 40, 55, 0, 20)
    faces = [f for f in walls["faces"] if not all(p[2] == 20 for p in f["points"])]
    eave = [(7, 22), (43, 22), (43, 58), (7, 58)]
    apex = [25, 40, 30]
    faces += [{"points": [[*eave[i], 20], [*eave[(i + 1) % 4], 20], apex]} for i in range(4)]
    faces += [{"points": [[x, y, 20] for x, y in eave]}]
    m = measure(site(RECT, {"id": "house", "faces": faces, "problems": []}), FACTS)["building_height"]
    # the eave is open: the roof edge (20) and the soffit under it (20, nothing hangs lower) give (20 + 30) / 2 =
    # 25; the wall plate is the roof 3 ft in from the edge, over the wall: 20 + 10 × 3 / 18 = 21.667, giving 25.833
    assert sorted({r["value"] for r in m["readings"]}) == [25.0, 25.833333]
    assert "which eave" in m["reason"] and "rises above" not in m["reason"]


def test_a_chimney_through_a_hole_in_the_roof_is_still_above_the_roof():
    walls = box(10, 25, 40, 55, 0, 30)
    faces = [f for f in walls["faces"] if not all(p[2] == 30 for p in f["points"])]
    faces += [{"points": [[10, 25, 30], [40, 25, 30], [40, 55, 30], [10, 55, 30]],
               "holes": [[[24, 39, 30], [26, 39, 30], [26, 41, 30], [24, 41, 30]]]}]
    chimney = box(24, 39, 26, 41, 30, 36, id="c")
    faces += [f for f in chimney["faces"] if not all(p[2] == 30 for p in f["points"])]
    m = measure(site(RECT, {"id": "house", "faces": faces, "problems": []}), FACTS)["building_height"]
    assert m["value"] is None and "rises above the main roof" in m["reason"]
    assert {r["value"] for r in m["readings"]} == {30.0, 36.0}


def test_where_the_model_sits_up_or_down_changes_nothing():
    eave = [(7, 22), (43, 22), (43, 58), (7, 58)]
    for shift in (0.0, -30.0, 7.0):                   # the apex at 30, at 0, at 37
        walls = box(10, 25, 40, 55, 0, 20)
        faces = [{"points": [[x, y, z + shift] for x, y, z in f["points"]]} for f in walls["faces"]
                 if not all(p[2] == 20 for p in f["points"])]
        apex = [25, 40, 30 + shift]
        faces += [{"points": [[*eave[i], 20 + shift], [*eave[(i + 1) % 4], 20 + shift], apex]} for i in range(4)]
        faces += [{"points": [[x, y, 20 + shift] for x, y in eave]}]
        m = measure(site(RECT, {"id": "house", "faces": faces, "problems": []}),
                    {**FACTS, "grade_elevation": shift})["building_height"]
        assert sorted({r["value"] for r in m["readings"]}) == [25.0, 25.833333], shift


def test_a_thin_roof_ring_around_a_tall_part_is_open_to_the_sky():
    # a 1 ft roof ring at 30 ft around a 40 x 40 hole with a 50 ft part standing in it: every grid point of the
    # ring's bounds lies in the hole, under the tall part; only the ring itself (holes kept) is open
    from model_measurement.places.ithaca_city.measure import _open_to_the_sky
    ring = {"points": [[0, 0, 30], [42, 0, 30], [42, 42, 30], [0, 42, 30]],
            "holes": [[[1, 1, 30], [41, 1, 30], [41, 41, 30], [1, 41, 30]]]}
    tall = {"points": [[1, 1, 50], [41, 1, 50], [41, 41, 50], [1, 41, 50]]}
    assert ring in _open_to_the_sky([ring, tall])


def test_a_lower_roof_partly_under_an_overhang_is_open_to_the_sky():
    # a 20 x 40 lower roof at 10 ft whose middle is under an upper slab at 20 ft (not touching, no hole): the
    # middle point is covered, the rest of the roof isn't
    from model_measurement.places.ithaca_city.measure import _open_to_the_sky
    low = {"points": [[0, 0, 10], [20, 0, 10], [20, 40, 10], [0, 40, 10]]}
    slab = {"points": [[-5, 15, 20], [25, 15, 20], [25, 25, 20], [-5, 25, 20]]}
    assert low in _open_to_the_sky([low, slab])


def _meshed_house(n):
    """A 25 x 40 ft, 30 ft high house whose top and bottom are each an n x n grid of triangles (as imported)."""
    faces = []
    for z in (0.0, 30.0):
        for i in range(n):
            for j in range(n):
                x0, y0, x1, y1 = 10 + i * 25 / n, 25 + j * 40 / n, 10 + (i + 1) * 25 / n, 25 + (j + 1) * 40 / n
                faces += [{"points": [[x0, y0, z], [x1, y0, z], [x1, y1, z]]},
                          {"points": [[x0, y0, z], [x1, y1, z], [x0, y1, z]]}]
    walls = box(10, 25, 35, 65, 0, 30)["faces"]
    faces += [f for f in walls if not all(p[2] in (0, 30) for p in f["points"])]
    return site(RECT, {"id": "house", "faces": faces, "problems": []})


class Timing(NamedTuple):
    """A timing test that compares a small and a big run of the same work (GOD-40, GOD-42): the two sizes passed to
    its clock, how many times as long the big one may take at best, and the cap on its yardstick (see NEIGHBOUR_CAP)."""
    small: int
    big: int
    limit: float
    cap: float


# The meshed-house timing test (GOD-40). The big mesh is 3 times as fine each way: 9 times the faces.
SMALL_MESH, BIG_MESH = 8, 24
# In step with the faces the big house takes about 9 times as long (measured 9.0 to 10.2 on a Windows laptop). Every
# face against every other is about 81 times in the limit. Two real ones, put into _open_to_the_sky_now by hand
# (GOD-40): every sample point against every face's outline in one vectorised shapely call measured 28.4 to 29.7
# times (small house 0.093 to 0.097 s, big 2.74 to 2.77 s); the pure-Python loop over every face that the spatial
# index replaced (commit 8b5064f4b) measured 77 times. 18 is about twice "in step", and the vectorised quadratic
# clears it by 1.6 times. An every-face step is caught once it takes over a seventh of the small house's time
# ((9 + 81q) / (1 + q) > 18 for q > 1/7); the old check (4 times the faces under 8 times as long) needed over half,
# and passed the vectorised quadratic in some runs (7.4 to 9.6 times).
TIMES_AS_LONG_LIMIT = 18
# Best of up to 5 big runs: a busy shared runner (pytest-xdist on every core) only ever adds time, so the fastest
# run is the truest one. The test stops at the first big run under the limit; only a slow-looking one is retried.
BIG_RUNS = 5
SMALL_RUNS_FIRST = 3        # small runs before the first big one (cheap): the fastest small run is the floor
HANG_CEILING_S = 60         # no more retries past this: a hang, or something far worse than quadratic
# Each big run is measured against the faster of the small runs just before and after it (the same machine load, so
# a runner that gets busier partway through doesn't fail it), but that yardstick counts for at most 1.5 times the
# fastest small run. Without a cap, small runs slowed on both sides of one quiet big run would let a quadratic pass;
# the cap must stay under 28.4 / 18 = 1.58 (the lowest vectorised-quadratic reading against the limit): 1.5 keeps 5%
# margin there. The other side: a runner that gets steadily busier after the first small runs fails an in-step house
# only once the load reaches 18 x 1.5 / 10.2 = 2.65 times (the original flake was a 2.25 times distortion). A lower
# cap would widen the first margin and narrow this one; a flake is the failure that has happened, and a quadratic
# that slipped through once would be caught on the next run.
NEIGHBOUR_CAP = 1.5
# The measured edges the constants above sit between (GOD-40, Windows laptop), checked by the pin test below.
IN_STEP_HIGHEST, QUADRATIC_LOWEST, ORIGINAL_FLAKE_DISTORTION = 10.2, 28.4, 2.25
HOUSE_TIMING = Timing(SMALL_MESH, BIG_MESH, TIMES_AS_LONG_LIMIT, NEIGHBOUR_CAP)


def _best_ratio(small, big, cap):
    """How many times as long the big run took at best: each big run against the faster of the small runs on
    either side of it, that yardstick never above `cap` times the fastest small run."""
    floor = min(small)
    return min(b / min(small[SMALL_RUNS_FIRST - 1 + i], small[SMALL_RUNS_FIRST + i], cap * floor)
               for i, b in enumerate(big))


def _best_runs(clock, timing):
    """Times the small and the big run, interleaved, as the timing tests do; returns how many times as long the big
    one took at best, and every run (seconds). `clock(n)` times the work at size n (timing.small or timing.big)."""
    clock(timing.small)                                     # warm up (imports, first-call caches)
    clock(timing.big)                                       # the first big run alone can be slower (house: 13x, not 9x)
    small = [clock(timing.small) for _ in range(SMALL_RUNS_FIRST)]
    big = []
    for _ in range(BIG_RUNS):
        big.append(clock(timing.big))
        small.append(clock(timing.small))                   # around each big one: the same machine load
        if _best_ratio(small, big, timing.cap) < timing.limit or big[-1] > HANG_CEILING_S:
            break
    return _best_ratio(small, big, timing.cap), small, big


def _runs_said(small, big):
    """Every run's time, for a timing test's failure message."""
    return (f"small runs {', '.join(f'{t:.2f}' for t in small)} s; "
            f"big runs {', '.join(f'{t:.2f}' for t in big)} s")


def test_a_meshed_building_is_measured_quickly():
    """Measuring time grows about in step with a mesh's faces, never with their square (an imported house has
    thousands of faces: a step that compares every face with every other would take minutes). The same house with
    9 times the faces must take under 18 times as long (in step: about 9; every face against every other: 28
    times or more, see TIMES_AS_LONG_LIMIT). Wall time on a busy runner is noisy, and noise only ever adds time,
    so each size is timed several times, interleaved, and the fastest runs are compared (see NEIGHBOUR_CAP). (A
    fixed 10 s limit failed on a slow Windows runner; one big run against two small ones failed at 9x for 4x the
    faces on a busy Linux runner, GOD-40.)"""
    import gc
    import time

    def clock(n):
        house = _meshed_house(n)
        gc.collect()                                        # no garbage left over from the last run is timed
        start = time.perf_counter()
        m = measure(house, FACTS)
        took = time.perf_counter() - start
        assert m["building_height"]["value"] == 30.0
        return took

    ratio, small, big = _best_runs(clock, HOUSE_TIMING)
    assert ratio < TIMES_AS_LONG_LIMIT, (
        f"9x the faces took {ratio:.1f}x as long at best (limit {TIMES_AS_LONG_LIMIT}x): {_runs_said(small, big)}")
    assert min(big) < HANG_CEILING_S


def _scripted_runs(small_runs, big_runs, timing):
    """_best_runs on a clock that answers with set times (the small warm-up run first, then the small runs; the big
    warm-up run repeats the first big time), so a timing test's decision is checked without timing anything."""
    times = {timing.small: iter(small_runs), timing.big: iter([big_runs[0], *big_runs])}
    return _best_runs(lambda n: next(times[n]), timing)


def test_the_meshed_house_timing_rides_out_a_busy_runner_but_still_catches_a_quadratic():
    """GOD-40: the decision the meshed-house test takes on its runs, at the unfavourable ends of what was measured
    on a Windows laptop: in step, small house 0.07 s and big 10.2 times that; with the vectorised every-face-against-
    every-face step, small 0.0965 s and big 2.74 s (28.4 times)."""
    s, in_step = 0.07, IN_STEP_HIGHEST * 0.07
    quadratic = 2.74
    q = quadratic / QUADRATIC_LOWEST                        # 0.0965 s
    # the measured edges: in step passes with room for the original flake's distortion, even at the cap; the
    # lowest quadratic reading fails even when a big run's neighbours stand in at the cap
    assert IN_STEP_HIGHEST * ORIGINAL_FLAKE_DISTORTION / NEIGHBOUR_CAP < TIMES_AS_LONG_LIMIT
    assert QUADRATIC_LOWEST / NEIGHBOUR_CAP >= TIMES_AS_LONG_LIMIT
    # a quiet runner: one big run is enough
    ratio, _, big = _scripted_runs([s] * 5, [in_step], HOUSE_TIMING)
    assert ratio < TIMES_AS_LONG_LIMIT and len(big) == 1
    # a busy runner: the first two big runs were slowed; the third reads "in step"
    ratio, _, big = _scripted_runs([s] * 9, [3 * in_step, 2.5 * in_step, in_step], HOUSE_TIMING)
    assert ratio < TIMES_AS_LONG_LIMIT and len(big) == 3
    # a runner that gets 2.5 times busier after the first small runs and stays so: the neighbours carry the load
    ratio, _, big = _scripted_runs([s] * 4 + [2.5 * s] * 5, [2.5 * in_step] * BIG_RUNS, HOUSE_TIMING)
    assert ratio < TIMES_AS_LONG_LIMIT and len(big) == 2
    # quadratic: every retry is taken and it still fails, even with every run at its fastest
    ratio, _, big = _scripted_runs([q] * 9, [quadratic] * BIG_RUNS, HOUSE_TIMING)
    assert ratio >= TIMES_AS_LONG_LIMIT and len(big) == BIG_RUNS
    # quadratic with both neighbours of one quiet big run slowed 3 times: the cap keeps it failing
    ratio, _, _ = _scripted_runs([q] * 4 + [3 * q, 3 * q] + [q] * 3, [quadratic] * BIG_RUNS, HOUSE_TIMING)
    assert ratio >= TIMES_AS_LONG_LIMIT
    # quadratic with most small runs slowed (noise on the yardstick): the fastest small one still shows it
    ratio, _, _ = _scripted_runs([q, 2 * q, q, 3 * q] + [2 * q] * 5, [quadratic] * BIG_RUNS, HOUSE_TIMING)
    assert ratio >= TIMES_AS_LONG_LIMIT
    # far past the hang ceiling: no more retries
    ratio, _, big = _scripted_runs([s] * 9, [HANG_CEILING_S + 1] * BIG_RUNS, HOUSE_TIMING)
    assert ratio >= TIMES_AS_LONG_LIMIT and len(big) == 1


def meshed_box_top(n, z, x0=10, y0=25, x1=35, y1=65):
    faces = []
    for i in range(n):
        for j in range(n):
            a, b = x0 + i * (x1 - x0) / n, y0 + j * (y1 - y0) / n
            c, d = x0 + (i + 1) * (x1 - x0) / n, y0 + (j + 1) * (y1 - y0) / n
            faces += [{"points": [[a, b, z], [c, b, z], [c, d, z]]}, {"points": [[a, b, z], [c, d, z], [a, d, z]]}]
    return faces


def test_a_meshed_roof_with_a_chimney_still_asks_about_the_chimney():
    walls = box(10, 25, 35, 65, 0, 30)["faces"]
    faces = [f for f in walls if not all(p[2] == 30 for p in f["points"])] + meshed_box_top(30, 30)
    chimney = box(20, 40, 23, 43, 30, 35, id="c")
    faces += [f for f in chimney["faces"] if not all(p[2] == 30 for p in f["points"])]
    m = measure(site(RECT, {"id": "house", "faces": faces, "problems": []}), FACTS)["building_height"]
    assert m["value"] is None and "rises above the main roof" in m["reason"]
    assert sorted({r["value"] for r in m["readings"]}) == [30.0, 35.0]


def test_a_meshed_gable_is_read_like_a_whole_one():
    eave, ridge, n = 20, 30, 4
    walls = box(10, 25, 35, 65, 0, eave)["faces"]
    faces = [f for f in walls if not all(p[2] == eave for p in f["points"])]
    for (ya, za), (yb, zb) in (((25, eave), (45, ridge)), ((45, ridge), (65, eave))):
        for i in range(n):
            for j in range(n):
                xa, xb = 10 + i * 25 / n, 10 + (i + 1) * 25 / n
                y1, y2 = ya + j * (yb - ya) / n, ya + (j + 1) * (yb - ya) / n
                z1, z2 = za + j * (zb - za) / n, za + (j + 1) * (zb - za) / n
                faces += [{"points": [[xa, y1, z1], [xb, y1, z1], [xb, y2, z2]]},
                          {"points": [[xa, y1, z1], [xb, y2, z2], [xa, y2, z2]]}]
    m = measure(site(RECT, {"id": "house", "faces": faces, "problems": []}), FACTS)["building_height"]
    assert m["value"] == 25.0 and len(m["readings"]) == 3      # each eave reading once: one plane per slope


def test_a_gently_curved_roof_is_not_one_plane():
    # a 20 ft wide roof curving with a 2000 ft radius (0.025 ft off flat across it), in 40 strips: never one plane,
    # and no group's corners stray beyond 0.01 ft of the plane fitted over that group, whatever order the faces
    # come in (a plane is fitted over its whole group, so one triangle's rounding noise can't tilt it)
    import numpy as np
    from model_measurement.places.ithaca_city.measure import TOL, _planes
    radius, faces = 2000.0, []
    xs = [i * 20 / 40 for i in range(41)]
    z = [math.sqrt(radius ** 2 - (x - 10) ** 2) - radius + 30 for x in xs]
    for i in range(40):
        faces.append({"points": [[xs[i], 0, z[i]], [xs[i + 1], 0, z[i + 1]], [xs[i + 1], 20, z[i + 1]]]})
        faces.append({"points": [[xs[i], 0, z[i]], [xs[i + 1], 20, z[i + 1]], [xs[i], 20, z[i]]]})
    for order in (faces, faces[::-1]):
        groups = _planes(order)
        assert len(groups) > 1
        for group in groups:
            pts = np.array([q for f in group for q in f["points"]], dtype=float)
            c = pts.mean(0)
            n = np.linalg.eigh((pts - c).T @ (pts - c))[1][:, 0]
            assert np.abs((pts - c) @ n).max() <= TOL


def test_a_ground_level_that_doesnt_meet_the_building_stops_height_area_and_yards():
    for grade in (812, 30, 31, -50):          # above the top, at it, just over it, under the lowest point
        m = measure(site(), {**FACTS, "grade_elevation": grade})
        for name in ("building_height", "building_area", "front_yard", "side_yard_smaller", "rear_yard"):
            assert m[name]["value"] is None and "doesn't meet the buildings" in m[name]["reason"], (grade, name)
    basement = measure(site(), {**FACTS, "grade_elevation": 4})      # a basement 4 ft below the ground
    assert basement["building_height"]["value"] == 26.0 and basement["front_yard"]["value"] == 25.0


def test_stacked_solids_and_a_basement_drawn_as_its_own_solid_meet_the_ground():
    ground_floor, upper = box(10, 25, 35, 65, 0, 10, id="house"), box(10, 25, 35, 65, 10, 30, id="upper")
    m = measure(site(RECT, ground_floor, upper), {**FACTS, "main_building": "house"})
    assert (m["building_area"]["value"], m["front_yard"]["value"], m["rear_yard"]["value"]) == (1000.0, 25.0, 35.0)
    assert "doesn't meet" not in str(m["building_height"]["reason"])
    house, basement = box(10, 25, 35, 65, 10, 40, id="house"), box(10, 25, 35, 65, 0, 10, id="basement")
    m = measure(site(RECT, house, basement), {**FACTS, "main_building": "house", "grade_elevation": 10})
    assert m["front_yard"]["value"] == 25.0 and "doesn't meet" not in str(m["building_height"]["reason"])


def test_a_solid_buried_beside_the_building_is_never_dropped():
    house, tower = box(10, 25, 25, 65, 812, 842, id="house"), box(26, 25, 35, 65, 0, 45, id="tower")
    m = measure(site(RECT, house, tower), {**FACTS, "main_building": "house", "grade_elevation": 812})
    assert m["building_height"]["value"] is None and "wholly under the ground" in m["building_height"]["reason"]
    garage = box(32, 70, 45, 90, 0, 10, id="garage")                   # buried by a ground level of 20
    m = measure(site(RECT, box(10, 25, 30, 65, 0, 30), garage), {**FACTS, "main_building": "house", "grade_elevation": 20})
    assert m["building_height"]["value"] is None and "wholly under the ground" in m["building_height"]["reason"]


def test_a_solid_under_the_house_but_not_joined_to_it_is_never_dropped():
    facts = {**FACTS, "main_building": "house", "grade_elevation": 812}
    house = box(10, 25, 35, 65, 812, 842, id="house")
    for left_behind in (box(20, 40, 25, 50, 0, 45, id="tower"), box(20, 40, 25, 50, 30, 34, id="bulkhead")):
        m = measure(site(RECT, house, left_behind), facts)
        assert m["building_height"]["value"] is None and "wholly under the ground" in m["building_height"]["reason"]
    basement, sub = box(10, 25, 35, 65, 802, 812, id="basement"), box(15, 30, 30, 60, 792, 802, id="sub-basement")
    m = measure(site(RECT, house, basement, sub), facts)
    assert m["building_height"]["value"] == 30.0 and m["front_yard"]["value"] == 25.0


# ---- stories from the shape: stacked floor blocks ----------------------------------------------------------

def floor(x0, y0, x1, y1, z0=0, z1=30, id="house", drawn=None):
    """A floor block GordiumStart drew: marked as one story, at the height it was drawn (`drawn`, if it has been
    stretched since)."""
    return {**box(x0, y0, x1, y1, z0=z0, z1=z1, id=id), "floor": z1 - z0 if drawn is None else drawn}


FLOORS = [floor(10, 25, 35, 65, z0=0, z1=11, id="floor 1"), floor(10, 25, 35, 65, z0=11, z1=22, id="floor 2"),
          floor(10, 25, 35, 65, z0=22, z1=33, id="floor 3")]


def test_stacked_floor_blocks_are_one_building_and_its_stories_are_counted():
    m = measure(site(RECT, *FLOORS), {**FACTS, "stories": None})
    assert m["stories"]["value"] == 3 and m["stories"]["objects"] == ["floor 1", "floor 2", "floor 3"]
    assert m["building_height"]["value"] == 33          # one building, to its roof: not "pick the main building"
    assert m["front_yard"]["value"] == 25
    assert set(m["front_yard"]["objects"]) == {"lot", "floor 1", "floor 2", "floor 3"}
    assert m["building_area"]["value"] == 25 * 40


def test_a_typed_count_that_disagrees_with_the_floors_drawn_is_a_question():
    m = measure(site(RECT, *FLOORS), {**FACTS, "stories": 2})["stories"]     # fewer than the floors: refused
    assert m["value"] is None and "the stories typed (2) are fewer than the floor blocks drawn (3)" in m["reason"]
    assert measure(site(RECT, *FLOORS), {**FACTS, "stories": 3})["stories"]["value"] == 3


def test_stacked_blocks_that_arent_gordiums_floors_never_override_the_typed_count():
    """A podium and an upper block, 17 ft each, holding 4 real floors: never "2 stories" (a false pass). Stories are
    counted only from floor blocks, never from plain solids: the count typed stands for the whole building, and
    with none typed it is asked for, saying no floor blocks are drawn."""
    podium = [box(10, 25, 35, 65, z0=0, z1=17, id="podium"), box(10, 25, 35, 65, z0=17, z1=34, id="upper")]
    m = measure(site(RECT, *podium), {**FACTS, "stories": 4})["stories"]
    assert m["value"] == 4 and 2 not in {r["value"] for r in m["readings"]}
    # none typed: read from the drawing as far as it allows (R305.1: 7 ft a story): 34 ft could hold up to 4
    asked = measure(site(RECT, *podium), {**FACTS, "stories": None})["stories"]
    assert asked["value"] is None and "could hold up to 4 stories" in asked["reason"]


def test_one_gordium_floor_block_is_one_story():
    assert measure(site(RECT, floor(10, 25, 35, 65, z0=0, z1=12, id="floor 1")), {**FACTS, "stories": None})[
        "stories"]["value"] == 1


def test_one_solid_without_floors_asks_for_floors_or_a_count():
    m = measure(site(RECT, box(10, 25, 35, 65)), {**FACTS, "stories": None})          # 30 ft: one to four
    assert m["stories"]["value"] is None and "could hold up to 4 stories: draw its floors or enter the count" in \
        m["stories"]["reason"]
    assert sorted(r["value"] for r in m["stories"]["readings"]) == [1, 4]
    low = measure(site(RECT, box(10, 25, 35, 65, 0, 12)), {**FACTS, "stories": None})["stories"]
    assert low["value"] == 1                                    # 12 ft: one story, read without asking


def test_a_smaller_block_on_top_is_a_question_not_a_story():
    bulkhead = box(15, 30, 20, 35, z0=33, z1=41, id="bulkhead")
    m = measure(site(RECT, *FLOORS, bulkhead), {**FACTS, "stories": None})
    assert m["stories"]["value"] is None and "a bulkhead" in m["stories"]["reason"]
    assert sorted(r["value"] for r in m["stories"]["readings"]) == [3, 4]


def test_a_full_size_fourth_floor_is_counted():
    top = floor(10, 25, 35, 65, z0=33, z1=44, id="floor 4")
    assert measure(site(RECT, *FLOORS, top), {**FACTS, "stories": None})["stories"]["value"] == 4


def test_a_floor_moved_alone_is_floors_misaligned():
    moved = floor(13, 25, 38, 65, z0=11, z1=22, id="floor 2")            # floor 2 shifted 3 ft sideways on its own
    m = measure(site(RECT, FLOORS[0], moved, FLOORS[2]), {**FACTS, "stories": None})
    assert m["stories"]["value"] is None and m["stories"]["reason"].startswith("floors misaligned")


def test_a_gordium_floor_stretched_or_merged_is_no_longer_one_story():
    """Four 8.5 ft floors merged into one 34 ft block keep the first floor's mark: never "1 story" (a false pass)."""
    merged = floor(10, 25, 35, 65, z0=0, z1=34, id="floor 1", drawn=8.5)
    m = measure(site(RECT, merged), {**FACTS, "stories": None})["stories"]
    assert m["value"] is None and 4 in {r["value"] for r in m["readings"]}       # never 1: up to 4 in 34 ft
    stretched = [floor(10, 25, 35, 65, z0=0, z1=8.5, id="floor 1"), floor(10, 25, 35, 65, z0=8.5, z1=17, id="floor 2"),
                 floor(10, 25, 35, 65, z0=17, z1=34, id="floor 3", drawn=8.5)]
    m = measure(site(RECT, *stretched), {**FACTS, "stories": None})["stories"]
    assert m["value"] is None and sorted(r["value"] for r in m["readings"]) == [2, 3]


def test_the_grade_plane_is_the_main_buildings_own_walls_never_a_detached_garages():
    """§325-3: the ground "on each side of the building". A garage uphill must not lower the house's height."""
    house = box(10, 25, 35, 65, 0, 41, id="house")
    garage = box(40, 75, 48, 90, 12, 22, id="garage")
    at_house = [[22, 24, 0], [22, 66, 0], [9, 45, 0], [36, 45, 0]]
    at_garage = [[44, 74, 12], [44, 91, 12], [39, 82, 12], [49, 82, 12]]
    facts = {**FACTS, "ground_is_flat": None, "grade_elevation": None, "grade_is": "finished", "main_building": "house"}
    h = measure(site(RECT, house, garage), {**facts, "grade_points": at_house + at_garage})["building_height"]
    alone = {r["value"] for r in h["readings"] if r["reading"].startswith("the main building only")}
    assert alone == {41.0}                                       # its own walls: was 35 with the garage averaged in
    assert h["value"] is None                                    # the readings differ: never a pass at 35
    # spots only at the house: the reading with the garage as part of the building has no ground at its walls
    h = measure(site(RECT, house, garage), {**facts, "grade_points": at_house})["building_height"]
    # (round 5: the garage has no spot grade of its own, so the ground under it can't be told: it asks)
    assert h["value"] is None and h["reason"].startswith("the spot grades don't show the ground under the building")


def test_a_wing_on_lower_ground_lowers_the_grade_plane_of_the_reading_that_includes_it():
    house = box(10, 25, 35, 65, 0, 34, id="house")
    wing = box(35, 30, 45, 50, -6, 20, id="wing")                 # touching, stepping down 6 ft
    spots = [[22, 24, 0], [22, 66, 0], [9, 45, 0], [36, 55, 0], [36, 28, 0],
             [40, 29, -6], [40, 51, -6], [46, 40, -6]]
    facts = {**FACTS, "ground_is_flat": None, "grade_elevation": None, "grade_is": "finished", "main_building": "house", "grade_points": spots}
    h = measure(site(RECT, house, wing), facts)["building_height"]
    # (#18: a solid touching the main building is part of it, §325-18A: read together, the highest roof counts): the grade plane is
    # the ground at the walls of both, lower at the wing's: the height is over 35 under every reading (was 34 under
    # both: a false pass)
    assert all(v > 35.0 for v in [h["value"]] + [r["value"] for r in h["readings"]] if v is not None), h
    assert h["value"] is not None or h["readings"]


def test_terrain_samples_under_an_attached_wing_are_ground_beneath_not_off_the_walls():
    """The plugin samples the terrain 1 ft outside each solid's own walls; where a wing joins the house those
    samples fall under the other solid. They are left out: height is still measured from the walls around."""
    house = box(10, 25, 35, 65, 0, 30, id="house")
    wing = box(35, 30, 45, 50, 0, 20, id="wing")
    house_walls = [[22, 24, 0], [22, 66, 0], [9, 45, 0], [36, 40, 0]]         # (36, 40) is under the wing
    wing_walls = [[40, 29, 0], [40, 51, 0], [46, 40, 0], [34, 40, 0]]         # (34, 40) is under the house
    extra = [[36, 27.5, 0], [36, 57.5, 0]]                                     # the house's east wall around the wing
    facts = {**FACTS, "ground_is_flat": None, "grade_elevation": None, "grade_is": "finished", "main_building": "house",
             "grade_points": house_walls + wing_walls + extra}
    h = measure(site(RECT, house, wing), facts)["building_height"]
    assert h["value"] == 30.0, h                       # was "with the other solids … needs spot grades": never checked


def test_the_eave_fingerprint_doesnt_depend_on_how_the_outline_is_ordered():
    """Verification round: the same overhang, its ring started elsewhere or run the other way, is the same."""
    from model_measurement.places.ithaca_city.measure import _fingerprint
    makers = [("roof", box(0, 0, 10, 10)["faces"])]
    ring = [(0, 0), (10, 0), (10, 2), (0, 2)]
    a = _fingerprint(makers, Polygon(ring))
    assert a == _fingerprint(makers, Polygon(ring[2:] + ring[:2])) == _fingerprint(makers, Polygon(ring[::-1]))
    assert a != _fingerprint(makers, Polygon([(0, 0), (10, 0), (10, 2.5), (0, 2.5)]))


def test_a_four_sided_lot_has_one_reading_and_no_words():
    """Round 8, P3: a rectangle's back line is its rear line, with nothing to say about it."""
    from model_measurement.places.ithaca_city.measure import Lot
    m = measure(site(), FACTS)
    assert m["lot_depth"]["readings"] == [] and "as a rear lot line" not in m["lot_depth"]["how"]
    readings = Lot(site(), FACTS).readings()
    assert len(readings) == 1 and readings[0][0] == ""


def test_a_corner_lot_address_with_too_many_lines_stops_the_whole_reading():
    """Round 9, P1: a corner lot with a chamfered corner (three street lines) and a zigzag back. Read with only the
    first street as the address, nine lines are left, seven between the two side lines: more than the six that can
    be listed. Those readings can't be dropped while the other addresses give theirs: the lot depth stops."""
    pts = [(0, 0), (50, 0), (60, 10), (60, 100), (50, 110), (40, 100), (30, 110), (20, 100), (10, 110), (0, 100)]
    street = [[[0, 0], [50, 0]], [[50, 0], [60, 10]], [[60, 10], [60, 100]]]
    m = measure(site(lot(pts), box(15, 30, 40, 70)), {**FACTS, "corner_lot": True, "street_line": street,
                                                       "street_ids": ["South St", "South St", "East St"]})
    assert m["lot_depth"]["value"] is None and m["lot_depth"]["readings"] == []
    assert "too many readings to list" in m["lot_depth"]["reason"]
    # round 10, P2: only what depends on the side and rear lines waits. The house (x 15-40, y 30-70) is 30 ft from
    # the south street, 20 ft from the east one (x = 60): front yard 20 ft. Each street's frontage is measured, the
    # cut corner on the street it is recorded on (the south): 50 + 14.14 = 64.14, and the east street's 90
    assert m["front_yard"]["value"] == 20.0 and m["front_yard_eaves"]["value"] == 20.0
    assert sorted(r["value"] for r in m["lot_width"]["readings"]) == [64.142136, 90.0]
    for name in ("rear_yard", "side_yard_smaller", "side_yard_larger"):
        assert m[name]["value"] is None and "too many readings to list" in m[name]["reason"], name


def test_a_lot_with_too_many_back_lines_still_measures_its_frontage_and_front_yard():
    """Round 10, P2: a one-street lot 50 ft wide with a nine-line zigzag back (test_stop_list ZIGZAG): the side and
    rear lines can't all be listed, so the depth and the side and rear yards wait; the frontage (50 ft, the
    street line) and the front yard (the house 25 ft back) don't depend on them and are measured."""
    import sys
    from pathlib import Path
    sys.path.insert(0, str(Path(__file__).resolve().parent))     # run on its own too, not only after the stop list
    from test_stop_list import ZIGZAG
    m = measure(site(ZIGZAG), FACTS)
    assert m["lot_width"]["value"] == 50.0 and m["front_yard"]["value"] == 25.0
    for name in ("lot_depth", "rear_yard", "side_yard_smaller", "side_yard_larger"):
        assert m[name]["value"] is None and "too many readings to list" in m[name]["reason"], name


def test_two_building_objects_with_one_id_are_never_measured_as_one():
    """Stress test F4: two floor blocks sharing an id; one was dropped from the story count while the height
    still counted it. Nothing is ever dropped silently: every building measurement needs review, saying why."""
    m = measure(site(RECT, box(10, 25, 35, 65, 0, 10), box(10, 25, 35, 65, 10, 20)), FACTS)
    for name in ("building_height", "building_area", "front_yard", "rear_yard"):
        assert m[name]["value"] is None and "share the id house" in (m[name]["reason"] or ""), name
    ok = measure(site(RECT, box(10, 25, 35, 65, 0, 10, id="f1"), box(10, 25, 35, 65, 10, 20, id="f2")), FACTS)
    assert "share the id" not in str(ok)


def test_a_fourth_floor_block_sharing_an_id_never_lets_the_stories_comply():
    """Stress test: the starting house plus a 4th floor block on top with the id 'floor 2'. Every building
    measurement needed review except stories, which counted 3 (one 'floor 2' dropped): 4 floors > 3 allowed
    must never comply. Every measurement read from building objects needs review, naming the shared id."""
    fourth = floor(10, 25, 35, 65, z0=33, z1=44, id="floor 2")
    m = measure(site(RECT, *FLOORS, fourth), {**FACTS, "stories": None})
    assert m["stories"]["value"] is None and "share the id floor 2" in m["stories"]["reason"]
    lot_only = {"lot_area", "lot_width", "lot_depth", "district", "use", "sleeping_rooms", "parking_spaces",
                "dwelling_units", "rooms_let_for_profit", "conversion", "occupants",
                "occupants_most_in_one_unit", "attached_units_in_building", "abuts_r1_district",
                "unrelated_persons", "unrelated_persons_with_children", "owner_occupied", "functional_family_unit",
                "home_occupation", "home_occupation_area", "home_occupation_unit_area", "accessory_dwelling_unit",
                "primary_buildings_same_use", "south_hill_overlay",
                "stream_near_lot", "stream_distance", "garage_cars", "private_garages", "adu_detached",
                "adu_existing_building", "adus_on_parcel", "adu_bedrooms", "adu_floor_area", "primary_floor_area"}
    read_from_buildings = [k for k in m if k not in lot_only]
    assert read_from_buildings and all(m[k]["value"] is None and "share the id" in (m[k]["reason"] or "")
                                       for k in read_from_buildings), {k: m[k]["value"] for k in read_from_buildings}


def test_on_existing_grade_with_no_ground_the_height_says_why_it_isnt_measured():
    """Found by PR #18: with the ground as it is (grade_is existing) and no ground level given, the height's
    reason began "measured from existing grade", though nothing was measured. The reason comes from what was
    measured: no ground level, so not measured."""
    m = measure(site(), {**FACTS, "grade_is": "existing", "grade_elevation": None})
    h = m["building_height"]
    assert h["value"] is None and "measured from existing grade" not in h["reason"]
    assert "ground level isn't given" in h["reason"] and "measured_as_is" not in h
    measured = measure(site(), {**FACTS, "grade_is": "existing"})["building_height"]      # measured: said so
    assert measured["value"] is None and "measured from existing grade" in measured["reason"]
    assert measured["measured_as_is"] == 30.0


def _planar_roof(n):
    faces = []
    for i in range(n):
        for j in range(n):
            x0, x1, y0, y1 = i * 0.5, (i + 1) * 0.5, j * 0.5, (j + 1) * 0.5
            faces += [{"points": [[x0, y0, 30 + 0.5 * x0], [x1, y0, 30 + 0.5 * x1], [x1, y1, 30 + 0.5 * x1]]},
                      {"points": [[x0, y0, 30 + 0.5 * x0], [x1, y1, 30 + 0.5 * x1], [x0, y1, 30 + 0.5 * x0]]}]
    return faces


# The plane-grouping timing test (GOD-42): a 40 x 40 and a 160 x 160 planar roof, 3,200 and 51,200 triangles (16 times
# the faces). Measured on a Windows laptop (2026-12-20, best of each run's 5 big runs, as _best_runs reads them):
# grouping in place took 15.4 to 17.0 times as long (small roof 0.30 to 0.47 s, big 5.0 to 9.6 s). With the
# group's list of corner blocks copied at every join (`chunks[big] = chunks[big] + chunks.pop(small)` in place of
# `extend`, the n^2.3 regression of the mesh fix's review round 4) every big run took 31.7 to 38.5 times the fastest
# small run (big 10.9 to 13.5 s), and 28.9 to 32.6 at best against its neighbours. The two sit only about twice apart
# (the copy grows the more the bigger the roof; bigger roofs would make every run slower), so the margins are narrower
# than the meshed house's. The limit, 24, is 1.4 times the highest in-place reading. The cap must stay under 31.7 / 24
# = 1.32 (the lowest copying reading against the fastest small run, against the limit): 1.25 keeps 5% margin there.
# The other side: a runner that gets steadily busier after the first small runs fails in-place grouping only once the
# load reaches 24 x 1.25 / 17.0 = 1.76 times. Refitting every corner at every join (the quadratic of review round 3)
# fails the counted-work check above the clock first; with that check off, the clock read 255 times (big roof 156 s).
PLANES_TIMING = Timing(small=40, big=160, limit=24, cap=1.25)
PLANES_IN_STEP_HIGHEST, PLANES_COPYING_LOWEST, PLANES_LOAD_RIDDEN_OUT = 17.0, 31.7, 1.75


def test_plane_grouping_grows_about_in_step_with_the_faces():
    """Review rounds 3 and 4 of the mesh fix: refitting every corner at every join made grouping quadratic (55 s
    for 28,800 triangles), then copying the group's corner list at every join kept it near n^2.3 (115,200 faces:
    54 s). Deterministic: the corner blocks moved and corners gathered stay under 20 per face at 12,800 faces
    (about n log n). And by the clock, the same way as the meshed house (_best_runs, GOD-42): 16 times the faces
    must take under PLANES_TIMING.limit times as long at best."""
    import gc
    import time
    from model_measurement.places.ithaca_city.measure import _planes, _planes_now
    work = {}
    faces = _planar_roof(80)
    assert len(_planes(faces, work)) == 1
    assert work["blocks_moved"] + work["corners_gathered"] <= 20 * len(faces), work

    def clock(n):
        roof = _planar_roof(n)
        gc.collect()                                        # no garbage left over from the last run is timed
        start = time.perf_counter()
        planes = _planes_now(roof)                          # the grouping itself, not _planes's per-call cache
        took = time.perf_counter() - start
        assert len(planes) == 1
        return took

    ratio, small, big = _best_runs(clock, PLANES_TIMING)
    assert ratio < PLANES_TIMING.limit, (
        f"16x the faces took {ratio:.1f}x as long at best (limit {PLANES_TIMING.limit}x): {_runs_said(small, big)}")
    assert min(big) < HANG_CEILING_S


def test_the_plane_grouping_timing_rides_out_a_busy_runner_but_still_catches_the_copying():
    """GOD-42: the decision the plane-grouping test takes on its runs, at the unfavourable ends of what was measured
    on a Windows laptop (see PLANES_TIMING): in place, small roof 0.30 s and big 17.0 times that; copying the corner
    list at every join, small 0.35 s and big 31.7 times that."""
    t = PLANES_TIMING
    s, in_place = 0.30, PLANES_IN_STEP_HIGHEST * 0.30
    c, copying = 0.35, PLANES_COPYING_LOWEST * 0.35
    # the measured edges: in place passes under the load ridden out, even at the cap; the lowest copying reading
    # fails even when a big run's neighbours stand in at the cap
    assert PLANES_IN_STEP_HIGHEST * PLANES_LOAD_RIDDEN_OUT / t.cap < t.limit
    assert PLANES_COPYING_LOWEST / t.cap >= t.limit
    # a quiet runner: one big run is enough
    ratio, _, big = _scripted_runs([s] * 5, [in_place], t)
    assert ratio < t.limit and len(big) == 1
    # a busy runner: the first two big runs were slowed; the third reads "in place"
    ratio, _, big = _scripted_runs([s] * 9, [2 * in_place, 1.6 * in_place, in_place], t)
    assert ratio < t.limit and len(big) == 3
    # a runner that gets 1.75 times busier after the first small runs and stays so: the neighbours carry the load
    load = PLANES_LOAD_RIDDEN_OUT
    ratio, _, big = _scripted_runs([s] * 4 + [load * s] * 5, [load * in_place] * BIG_RUNS, t)
    assert ratio < t.limit and len(big) == 2
    # copying: every retry is taken and it still fails, even with every run at its fastest
    ratio, _, big = _scripted_runs([c] * 9, [copying] * BIG_RUNS, t)
    assert ratio >= t.limit and len(big) == BIG_RUNS
    # copying with both neighbours of one quiet big run slowed 3 times: the cap keeps it failing
    ratio, _, _ = _scripted_runs([c] * 4 + [3 * c, 3 * c] + [c] * 3, [copying] * BIG_RUNS, t)
    assert ratio >= t.limit


@pytest.mark.parametrize("blocks", [
    [box(10, 25, 35, 65, 0, 10, id="b1"), box(10, 25, 35, 65, 10, 20, id="b2"), box(10, 25, 35, 65, 20, 30, id="b3"),
     box(10, 25, 35, 65, 30, 40, id="b2")],                                                     # plain solids
    FLOORS + [floor(10, 25, 35, 65, z0=33, z1=44, id="floor 2")],                               # floor blocks
])
def test_a_typed_story_count_never_stands_beside_solids_sharing_an_id(blocks):
    """Review of 0b56ec9 (P0): plain stacked solids, a typed 3 and a shared id: the stacking split the stack and
    the typed 3 stood with no reason (unique ids correctly said: typed 3, 4 blocks). Whatever was typed, stories
    needs review, naming the shared id."""
    m = measure(site(RECT, *blocks), {**FACTS, "stories": 3})
    shared = blocks[-1]["id"]
    assert m["stories"]["value"] is None and f"share the id {shared}" in m["stories"]["reason"]


@pytest.mark.parametrize("main", [None, "gone"])
def test_counted_floors_with_no_main_building_never_let_a_typed_count_stand(main):
    """Review round 2 of the stories fix (P0): four floor blocks and a garage, no main building (or one no longer
    in the model), typed 3: stories said 3 'stated by the architect' while the height said pick the main building.
    The drawing can be counted, so stories stop exactly as the height does."""
    garage = floor(40, 70, 48, 90, z0=0, z1=11, id="g1")
    fourth = floor(10, 25, 35, 65, z0=33, z1=44, id="floor 4")
    m = measure(site(RECT, *FLOORS, fourth, garage), {**FACTS, "stories": 3, "main_building": main})
    assert m["stories"]["value"] is None and "pick the main building" in m["stories"]["reason"]
    assert m["building_height"]["value"] is None and "pick the main building" in m["building_height"]["reason"]


def test_a_single_plain_solid_keeps_the_typed_count_stated_by_the_architect():
    """Nothing drawn can be counted (one solid, no floor marks): the typed count stands, labelled as stated."""
    m = measure(site(RECT, box(10, 25, 35, 65, 0, 40, id="h")), {**FACTS, "stories": 3})["stories"]
    assert m["value"] == 3 and "stated by the architect" in m["how"]


def test_a_plain_main_building_with_a_floor_block_wing_never_keeps_the_typed_count():
    """Review round 3 of the stories fix (P0): the main building picked is one plain solid, and a wing of four floor
    blocks stands beside it. The height reads both (main alone, and with the wing as part of it: §325-25), but
    stories kept the typed 2 as the value. Stories are read over the same candidate buildings: with the wing, the
    typed 2 is fewer than its 4 floor blocks, so it needs review, never 2."""
    main = box(10, 25, 35, 65, 0, 20, id="house")
    wing = [floor(35, 25, 45, 45, z0=i * 10, z1=(i + 1) * 10, id=f"w{i}") for i in range(4)]
    m = measure(site(RECT, main, *wing), {**FACTS, "stories": 2, "main_building": "house"})["stories"]
    assert m["value"] is None and "the stories typed (2) are fewer than the floor blocks drawn (4)" in m["reason"]


SEEDS = range(10)                       # fixed: 10 x 200 = 2,000 drawings, the same every run


def _drawing(rnd):
    """A random drawing, and, worked out from the blocks themselves (not by measure.py), each stack's floors:
    stacks side by side (floor blocks or plain solids, one to five high: a plain main building beside floor-block
    wings among them), shared ids, a main building picked, missing or stale, any typed count."""
    blocks, stacks = [], []
    for k in range(rnd.randint(1, 3)):
        x0 = 5 + 12 * k
        high, marked = rnd.randint(1, 5), rnd.random() < 0.6
        ids = [f"s{k}b{i}" for i in range(high)]
        gap = rnd.randrange(1, high - 1) if marked and high > 2 and rnd.random() < 0.2 else None   # a floor deleted
        for i, bid in enumerate(ids):
            if i == gap:
                continue
            blocks.append(floor(x0, 25, x0 + 12, 60, z0=i * 10, z1=(i + 1) * 10, id=bid) if marked else
                          box(x0, 25, x0 + 12, 60, z0=i * 10, z1=(i + 1) * 10, id=bid))
        ids = [b for i, b in enumerate(ids) if i != gap]
        stacks.append({"ids": ids, "countable": marked, "floors": high, "tall": not marked, "below": False,
                       "gap": gap is not None, "height": 10 * high,
                       "blocks": 0 if marked else high})          # plain solids stacked: each may be a story
    if rnd.random() < 0.35:            # a plain wing behind the first stack: a porch slab, a tall wing, a walk-out
        z0, z1 = rnd.choice([(0, 3), (0, 6), (0, 7), (0, 8), (0, 12), (0, 32), (-10, 10.5),   # on the ground
                             (12, 18), (4, 10), (0.05, 6), (-0.5, 6.4), (-3, 0)])      # raised, or below the ground
        blocks.append(box(5, 60, 17, 70, z0, z1, id="wing"))
        # left out only if it stands on the ground and is under 7 ft (R305.1): it fits inside the first story
        stacks.append({"ids": ["wing"], "countable": False, "floors": 0, "tall": not (z0 == 0 and z1 - z0 < 7),
                       "below": z0 < 0, "blocks": 0, "raised": z0 > 0, "height": z1 - z0})
    if rnd.random() < 0.2:             # a room over the first stack's roof, or beside its edge, a little apart
        top = 10 * len(stacks[0]["ids"]) + (10 if stacks[0].get("gap") else 0)
        columns = sum(1 for st in stacks if st["ids"] and st["ids"][0].startswith("s"))
        # over the roof, just past its edge, at its edge (only with no stack beside: there it would stand on it)
        x = rnd.choice([7, 17.1, 17.0]) if columns == 1 else 7
        dz = rnd.choice([0.05, 0.5, 3])
        blocks.append(box(x, 30, x + 6, 40, top + dz, top + dz + 7, id="room"))
        # (#18) past the first stack's edge, over a second stack, a room whose top meets the bottom of one of that
        # stack's blocks has that block standing on it: it is inside the stack (part of its plain solids), not
        # raised. Any other room (over the first stack, or above or across the second's blocks) is raised.
        inside = x >= 17 and any(b["id"].startswith("s1b") and
                                 abs(min(q[2] for f in b["faces"] for q in f["points"]) - (top + dz + 7)) <= 1e-9
                                 for b in blocks)
        stacks.append({"ids": ["room"], "countable": False, "floors": 0, "tall": True, "below": False,
                       "blocks": 0, "raised": not inside, "height": 7})
    if rnd.random() < 0.2:
        rnd.choice(blocks)["id"] = rnd.choice(blocks)["id"]
    pick = rnd.choice([None, "stale"] + [b["id"] for b in blocks])
    return blocks, stacks, pick, rnd.choice([None, 1, 2, 3, 4, 5])


def test_stories_never_take_a_value_below_any_candidate_buildings_floors():
    """Property, over 2,000 drawings: a story count is a value only if no id is shared, a main building is known,
    and it is at least the floors of every candidate building the height reads (the main one alone, and with every
    other solid), worked out from the blocks; a typed count stands as the value only when no drawn object anywhere
    can be counted."""
    import random
    for seed in SEEDS:
        rnd = random.Random(seed)
        for _ in range(200):
            blocks, stacks, pick, typed = _drawing(rnd)
            m = measure(site(RECT, *blocks), {**FACTS, "stories": typed, "main_building": pick})["stories"]
            if m["value"] is None:
                continue
            ids = [b["id"] for b in blocks]
            assert len(set(ids)) == len(ids), (seed, ids, m)
            # (#18) the stacks here stand side by side, touching, and the wing touches the first: one building
            # (§325-18A) whichever part is picked, so its stories are never one part's
            main = next((s for s in stacks if pick in s["ids"]), stacks[0])
            assert main is not None, (seed, stacks, pick, m)       # no main building: never a value
            assert not any(s.get("gap") for s in stacks), (seed, stacks, m)   # floors over a gap: a question
            assert not any(s.get("raised") for s in stacks), (seed, stacks, m)  # a raised plain part: a question
            for members in (stacks,):           # (#18) one candidate building: every part, all touching
                assert not any(s["below"] for s in members), (seed, stacks, m)     # a basement or cellar: asks
                counted = [s["floors"] for s in members if s["countable"]]
                could = [math.floor((s["height"] + 0.01) / 7) for s in members
                         if not s["countable"] and (s["tall"] or s is main)]     # the main one is never left out
                if could:                       # a plain part: its stories are what 7 ft a story allows (R305.1),
                    least = max(counted + [1])  # and every building has a first story (§325-3)
                    most = max(counted + could + [1])
                    if typed is not None:       # the count typed only within what the drawing allows
                        assert m["value"] == typed and least <= typed <= most, (seed, stacks, pick, typed, m)
                    else:                       # none typed: a value only if the drawing allows one count
                        assert least == most == m["value"], (seed, stacks, pick, typed, m)
                else:
                    assert m["value"] >= max(counted), (seed, stacks, pick, typed, m)


@pytest.mark.parametrize("typed", [1, 2])
def test_a_plain_house_with_a_three_floor_wing_against_its_rear_wall_never_complies_below_three(typed):
    """Stress test F6 (stress-tests d32d437): a plain-solid house and a wing of three floor blocks against its rear
    wall, a typed 1 or 2: stories complied. Read over the height's candidate buildings it is the typed count alone
    and three with the wing: needs review, never a count below three."""
    house = box(10, 25, 35, 55, 0, 20, id="house")
    wing = [floor(10, 55, 35, 65, z0=i * 11, z1=(i + 1) * 11, id=f"w{i}") for i in range(3)]
    m = measure(site(RECT, house, *wing), {**FACTS, "stories": typed, "main_building": "house"})["stories"]
    assert m["value"] is None and "fewer than the floor blocks drawn (3)" in m["reason"]


def test_height_and_stories_report_over_the_same_candidate_buildings():
    """One list of candidate buildings (_assemblies) is read by both: their readings start with the same words."""
    from model_measurement.places.ithaca_city.measure import _assemblies
    main = box(10, 25, 35, 65, 0, 30, id="house")              # 30 ft: it could hold the 4 stories typed
    # (the wing stands apart: touching, it is one building with the house, #18's §325-18A, and one candidate)
    wing = [floor(36, 25, 46, 45, z0=i * 10, z1=(i + 1) * 10, id=f"w{i}") for i in range(4)]
    m = measure(site(RECT, main, *wing), {**FACTS, "stories": 4, "main_building": "house"})
    words = [c["words"] for c in _assemblies({"id": "x"}, [{"id": "y"}])]

    def over(record):
        return {next(w for w in words if r["reading"].startswith(w)) for r in record["readings"]
                if any(r["reading"].startswith(w) for w in words)}
    assert over(m["building_height"]) == over(m["stories"]) == set(words)


@pytest.mark.parametrize("typed, porch, expect", [(None, False, None), (3, False, 3), (2, False, None),
                                                   (None, True, 3)])
def test_a_plain_solid_joined_to_a_floor_stack_leaves_its_stories_to_the_count_typed(typed, porch, expect):
    """#18 round 15 (P0): three 11 ft floor blocks with a plain 32 ft solid against them. The solid's stories
    aren't drawn: with no count typed, needs review; 3 typed covers the whole building; 2 typed is fewer than the
    floors drawn (a question). A 3 ft porch slab can't hold a story (7 ft, R305.1): the floors drawn are the count."""
    floors = [floor(10, 25, 35, 65, z0=11 * i, z1=11 * (i + 1), id=f"f{i}") for i in range(3)]
    other = box(10, 15, 35, 25, 0, 3, id="porch") if porch else box(35, 25, 45, 45, 0, 32, id="wing")
    m = measure(site(RECT, *floors, other), {**FACTS, "stories": typed, "main_building": "f0"})["stories"]
    assert m["value"] == expect, m
    if typed is None and not porch:
        assert "a 32 ft solid (wing) could hold up to 4 stories" in m["reason"]
    if typed == 2:
        assert "the stories typed (2) are fewer than the floor blocks drawn (3)" in m["reason"]


def test_the_faces_open_to_the_sky_are_found_point_by_point():
    """The open-to-the-sky test runs all its point checks at once; it finds the same faces as checking each sample
    point against each other face's grown outline one by one (random overlapping boxes and sloped roofs)."""
    import random
    from model_measurement.places.ithaca_city.measure import TOL, _normal_z, _open_to_the_sky, _plan, _plane_z, _samples
    rnd = random.Random(7)
    for _ in range(60):
        faces = []
        for k in range(rnd.randint(1, 4)):
            x, y, z0 = rnd.uniform(0, 20), rnd.uniform(0, 20), rnd.choice([0, 0, 10])
            make = rnd.choice([lambda: box(x, y, x + rnd.uniform(4, 15), y + rnd.uniform(4, 15), z0, z0 + 10, f"b{k}"),
                               lambda: sloped_roof_box(x, y, x + 10, y + 12, z0 + 10, z0 + 16, f"b{k}")])
            faces += make()["faces"]
        flat = [(f, _plan(f)) for f in faces if _normal_z(f["points"]) > 0.001]
        expect = []
        for i, (f, shape) in enumerate(flat):
            if shape.area <= 1e-9:
                continue
            for p in _samples(shape):
                z = _plane_z(f, p.x, p.y)
                if not any((h := _plane_z(g, p.x, p.y)) is not None and h > z + TOL
                           for j, (g, s) in enumerate(flat) if j != i and s.buffer(TOL).contains(p)):
                    expect.append(f)
                    break
        assert [id(f) for f in _open_to_the_sky(faces)] == [id(f) for f in expect]


@pytest.mark.parametrize("typed", [None, 2, 3, 4])
def test_a_walk_out_wing_reaching_below_the_ground_asks_whatever_was_typed(typed):
    """#18 round 16: a plain wing from 10 ft below the ground to 10.5 ft above, beside three floor blocks: whether
    its lower level is a basement or cellar (§325-3) is open, so stories need review whatever was typed."""
    floors = [floor(10, 25, 35, 65, z0=11 * i, z1=11 * (i + 1), id=f"f{i}") for i in range(3)]
    m = measure(site(RECT, *floors, box(35, 25, 45, 45, -10, 10.5, id="wing")),
                {**FACTS, "stories": typed, "main_building": "f0"})["stories"]
    assert m["value"] is None and ("part of the building (wing) is below the ground" in m["reason"] or
                                   typed == 2 and "fewer than the floor blocks drawn (3)" in m["reason"])


def test_a_plain_house_and_a_plain_garage_take_the_count_typed():
    """The common R-1 drawing: a house and a 10 ft garage, each one plain solid, 2 stories typed: 2."""
    m = measure(site(RECT, box(10, 25, 35, 65, 0, 24, id="house"), box(36, 70, 46, 90, 0, 10, id="garage")),
                {**FACTS, "stories": 2, "main_building": "house"})["stories"]
    assert m["value"] == 2


@pytest.mark.parametrize("typed, expect", [(3, 3), (2, None), (None, 3)])     # 20 ft holds at most 2: the 3 floors
def test_a_plain_20_ft_wing_beside_three_floor_blocks_takes_the_count_typed_only_if_it_covers_them(typed, expect):
    floors = [floor(10, 25, 35, 65, z0=11 * i, z1=11 * (i + 1), id=f"f{i}") for i in range(3)]
    m = measure(site(RECT, *floors, box(35, 25, 45, 45, 0, 20, id="wing")),
                {**FACTS, "stories": typed, "main_building": "f0"})["stories"]
    assert m["value"] == expect, m
    if typed == 2:
        assert "fewer than the floor blocks drawn" in m["reason"]
    if typed is None:                   # the wing holds at most 2 (20 ft, 7 ft a story): the 3 floors are the count
        assert m["value"] == 3 and not m["reason"]


@pytest.mark.parametrize("typed, expect", [(1, None), (2, None), (3, 3)])
def test_a_wing_of_two_stacked_plain_solids_beside_three_floor_blocks_takes_only_a_count_that_covers_them(typed, expect):
    """#14 round 4 (P0): a 40 ft wing of two plain solids stacked was counted by its blocks with the typed count
    folded in: 1 or 2 typed beside 3 floor blocks came out 3, saying "as stated by the architect". Plain solids,
    stacked or not, are never counted: 1 or 2 typed is fewer than the 3 floor blocks (needs review); 3 typed is
    the architect's statement for the whole building."""
    floors = [floor(10, 25, 35, 65, z0=11 * i, z1=11 * (i + 1), id=f"f{i}") for i in range(3)]
    wing = [box(35, 25, 45, 45, 0, 20, id="w0"), box(35, 25, 45, 45, 20, 40, id="w1")]
    m = measure(site(RECT, *floors, *wing), {**FACTS, "stories": typed, "main_building": "f0"})["stories"]
    assert m["value"] == expect, m
    if expect is None:
        assert "fewer than the floor blocks drawn (3)" in m["reason"]
    else:
        assert "for the whole building" in m["how"] or any("for the whole building" in r["reading"] for r in m["readings"])


def test_stories_are_never_one_part_of_a_joined_building():
    """Review round 14, P0. Solids that touch are one building (§325-18A); the main building picked from them
    is one part. (a) Four 8 ft floor blocks and a plain 34 ft stair solid touching them, 2 stories typed: the
    stair solid is picked (the tallest), and the typed 2 stood with 4 floors drawn: complies. (b) Nothing typed: a
    3-floor stack (11 ft floors, 33 ft) touching a 4-floor stack (8 ft floors, 32 ft): the 3-floor stack was
    picked and counted, 3, with 4 floors on the wing. Each is never below 4: the stories need review."""
    four = [floor(35, 25, 45, 65, z0=8 * i, z1=8 * (i + 1), id=f"wing {i + 1}") for i in range(4)]
    m = measure(site(RECT, box(10, 25, 35, 65, 0, 34, id="stair"), *four), {**FACTS, "stories": 2})["stories"]
    assert m["value"] is None and "fewer than the floor blocks drawn (4)" in m["reason"], m
    # (round 16's one rule) floor blocks on every part: counted over all of them, the most on any part
    m = measure(site(RECT, *FLOORS, *four), {**FACTS, "stories": None})["stories"]
    assert m["value"] == 4, m


def test_a_plain_solid_joined_to_the_floor_stack_stops_the_story_count():
    """Review round 15, P0. Three 11 ft floor blocks (33 ft) with a plain 32 ft solid touching them (a wing drawn
    as one box): part of the same building (§325-18A), and it could hold 4 stories of 8 ft. Counted as 3 from the
    stack alone it complied. With nothing typed, or 3 typed: the stories need review. A 6 ft porch slab touching
    the stack holds no story: the count stands."""
    stack = [floor(15, 30, 35, 70, z0=11 * i, z1=11 * (i + 1), id=f"floor {i + 1}") for i in range(3)]
    wing = box(35, 30, 45, 70, 0, 32, id="wing")
    for typed in (None, 2):     # round 16: nothing typed, or fewer than the 3 floor blocks: needs review
        m = measure(site(RECT, *stack, wing), {**FACTS, "stories": typed})["stories"]
        assert m["value"] is None and m["reason"], typed
        # (#18: the touching wing is part of the one building, §325-18A, so it is the plain part's own words)
        assert ("could hold up to 4 stories" if typed is None else "fewer than the floor blocks drawn (3)") in \
            m["reason"], m["reason"]
    m = measure(site(RECT, *stack, wing), {**FACTS, "stories": 3})["stories"]
    assert m["value"] == 3 and "stated by the architect for the whole building" in m["how"], m
    porch = measure(site(RECT, *stack, box(35, 30, 45, 70, 0, 6, id="porch")), {**FACTS, "stories": None})
    assert porch["stories"]["value"] == 3


def test_a_walk_out_wing_below_the_ground_is_the_basement_question():
    """Round 16, P0: the 3-block stack with a plain wing reaching 10 ft below its base (a walk-out): the wing is
    below the ground at its walls, on flat ground and with spot grades stepping down to -10 there: whether that
    level is a story (§325-3 basement) is an open question: needs review, typed or not."""
    stack = [floor(15, 30, 35, 70, z0=11 * i, z1=11 * (i + 1), id=f"floor {i + 1}") for i in range(3)]
    wing = box(35, 40, 45, 60, -10, 10.5, id="wing")
    steps = [[25, 29, 0], [25, 71, 0], [14, 50, 0], [36, 35, 0], [36, 65, 0], [40, 39, -10], [40, 61, -10],
             [46, 50, -10]]
    for extra in ({}, {"ground_is_flat": None, "grade_elevation": None, "grade_points": steps}):
        for typed in (None, 3):
            m = measure(site(RECT, *stack, wing), {**FACTS, **extra, "stories": typed})["stories"]
            assert m["value"] is None and "below the ground" in (m["reason"] or ""), (extra, typed, m)


def test_a_plain_house_with_a_plain_garage_keeps_the_stories_typed():
    """Round 16, P2: a plain 30 ft house and a plain 10 ft garage touching it, 2 stories typed: nothing is floor
    blocks, so the typed count is the architect's statement for the whole building: 2, never 'floors are drawn'."""
    m = measure(site(RECT, box(10, 25, 35, 65, 0, 30, id="house"), box(35, 30, 45, 50, 0, 10, id="garage")),
                {**FACTS, "stories": 2})["stories"]
    assert m["value"] == 2 and "floors are drawn" not in str(m), m


def test_a_plain_stacked_garage_beside_the_floor_blocks_is_a_plain_part():
    """Review round 17, P2: three 10 ft floor blocks and a garage drawn as two plain solids stacked (9 ft each)
    touching them. The garage is a plain part: its two blocks may be stories, but the count typed is the whole
    building's, never one that must equal the garage's blocks. Typed 3: 3, as stated (at least the 3 floors and
    the 2 blocks). Nothing typed: read from the drawing (term-index): the 18 ft garage could hold up to 2 stories
    (7 ft a story), beside 3 floor blocks, so the drawing allows one count, 3 (never 'one solid with no floors').
    Typed 1: below both: a question."""
    floors_ = [floor(10, 25, 35, 65, z0=10 * i, z1=10 * (i + 1), id=f"floor {i + 1}") for i in range(3)]
    garage = [box(35, 25, 45, 45, 0, 9, id="garage 1"), box(35, 25, 45, 45, 9, 18, id="garage 2")]
    got = {t: measure(site(RECT, *floors_, *garage), {**FACTS, "stories": t})["stories"] for t in (3, None, 1)}
    assert got[3]["value"] == 3 and "for the whole building" in got[3]["how"], got[3]
    assert got[None]["value"] == 3 and "could hold up to 2 stories" in got[None]["how"], got[None]
    assert "one solid with no floors" not in got[None]["how"]
    assert got[1]["value"] is None and "fewer than" in got[1]["reason"], got[1]


def _ring_points(x0, y0, x1, y1, level, step=2.0):
    """Spot grades every `step` ft along a rectangle's walls, just outside them, at `level` (a number or a
    function of the point)."""
    out = []
    for (ax, ay), (bx, by) in (((x0, y0), (x1, y0)), ((x1, y0), (x1, y1)), ((x1, y1), (x0, y1)), ((x0, y1), (x0, y0))):
        n = max(1, int(math.dist((ax, ay), (bx, by)) // step))
        for i in range(n + 1):
            x, y = ax + (bx - ax) * i / n, ay + (by - ay) * i / n
            out.append([x, y, level(x, y) if callable(level) else level])
    return out


def test_a_detached_garage_on_higher_ground_never_lowers_the_houses_height():
    """Review round 18, P0: a 37 ft house, a wing touching it (one building, §325-18A) and a detached garage on
    ground 12 ft higher. The house's candidate building was measured from the grade plane of every solid, the
    garage's walls included: 33.0 ft, complies. Each candidate has its own grade plane (§325-3, the ground at
    the walls of THAT building): the house and wing are 37 ft from theirs; only read with the garage as part of
    the building does its ground count. Never a value below 37."""
    house, wing = box(10, 25, 35, 65, 0, 37, id="house"), box(35, 30, 45, 50, 0, 20, id="wing")
    garage = box(30, 78, 45, 95, 12, 22, id="garage")
    spots = _ring_points(10, 25, 35, 65, 0) + _ring_points(35, 30, 45, 50, 0) + _ring_points(30, 78, 45, 95, 12)
    facts = {**FACTS, "ground_is_flat": None, "grade_elevation": None, "grade_is": "finished", "main_building": "house", "grade_points": spots}
    h = measure(site(RECT, house, wing, garage), facts)["building_height"]
    assert h["value"] is None or h["value"] >= 37.0, h
    first = [r["value"] for r in h["readings"] if r["reading"].startswith("the main building and the solids touching")]
    assert first and all(v == 37.0 for v in first), h


def test_adding_a_detached_solid_never_lowers_the_first_candidates_height_or_stories():
    """Property (round 18): the house (floor blocks) with a wing touching it, on spot grades at random levels
    around their walls. Adding a detached solid anywhere on the lot, on ground of any level, never lowers the
    height or the stories: a value is never below the one before, and the reading for the house and what touches
    it is unchanged. (Read with the new solid as part of the building, its count may be open: needs review.)"""
    import random
    rnd = random.Random(18)
    for _ in range(40):
        n = rnd.randint(1, 3)
        house = [floor(10, 25, 30, 55, z0=10 * i, z1=10 * (i + 1), id=f"floor {i + 1}") for i in range(n)]
        wing = box(30, 30, 38, 45, 0, rnd.choice([6, 12, 25]), id="wing")
        tilt = rnd.uniform(-0.1, 0.1)
        spots = _ring_points(10, 25, 30, 55, lambda x, y: round(tilt * x, 2)) + \
            _ring_points(30, 30, 38, 45, lambda x, y: round(tilt * x, 2))
        facts = {**FACTS, "ground_is_flat": None, "grade_elevation": None, "main_building": "floor 1",
                 "grade_points": spots, "stories": rnd.choice([None, n, n + 1])}
        before = measure(site(RECT, *house, wing), facts)
        x0, y0 = rnd.uniform(5, 30), rnd.uniform(68, 80)
        z = rnd.uniform(-5, 15)
        shed = box(x0, y0, x0 + 8, y0 + 8, z, z + rnd.uniform(5, 20), id="shed")
        after = measure(site(RECT, *house, wing, shed),
                        {**facts, "grade_points": spots + _ring_points(x0, y0, x0 + 8, y0 + 8, round(z, 2))})
        for name in ("building_height", "stories"):
            b, a = before[name], after[name]
            if b["value"] is None:
                continue
            first = [r["value"] for r in a["readings"] if r["reading"].startswith("the main building and the solids")]
            assert a["value"] is None or a["value"] >= b["value"], (name, b, a)
            assert all(v == b["value"] for v in first), (name, b, a)
            if a["value"] is None and a["readings"]:
                assert first, (name, b, a)                       # the house's own reading is always listed


def test_a_stop_on_the_sites_ground_holds_for_every_candidate_building():
    """Review round 19, P0: two floor blocks at a survey level (400 to 420 ft) with a wing touching them, on spot
    grades at 400, and a leftover solid still at 0 to 10 ft elsewhere on the lot: wholly under the ground, not
    joined under the building (buried_solid). The height waited; the stories took 2 from the house-and-wing
    candidate, whose own grade ignored that stop. A stop on the site's ground holds for every candidate."""
    floors_ = [floor(10, 25, 35, 65, z0=400 + 10 * i, z1=410 + 10 * i, id=f"floor {i + 1}") for i in range(2)]
    wing = box(35, 30, 45, 50, 400, 410, id="wing")
    leftover = box(15, 75, 25, 85, 0, 10, id="leftover")
    spots = _ring_points(10, 25, 35, 65, 400) + _ring_points(35, 30, 45, 50, 400)
    facts = {**FACTS, "ground_is_flat": None, "grade_elevation": None, "main_building": "floor 1",
             "grade_points": spots, "stories": 2}
    m = measure(site(RECT, *floors_, wing, leftover), facts)
    # after term-index round 8 (one ground model, ground_for): every spot grade is at the house's and wing's walls,
    # so the leftover has no ground of its own and the site's ground stop is that (ground_unclear), found first,
    # where it used to be buried_solid (its points then defaulted to the others'). Either way it is the site's
    # ground, and it holds for every candidate: the same stop on both rows, never a count
    reasons = {m[name]["reason"] for name in ("building_height", "stories")}
    assert all(m[name]["value"] is None for name in ("building_height", "stories")), m["stories"]
    assert len(reasons) == 1 and "don't show the ground under the building" in reasons.pop(), m["stories"]


def test_each_candidates_own_grade_is_checked_against_its_solids():
    """Round 19, P0 (the second half): a candidate's own grade plane, found from the spot grades at its walls, is
    checked against its own solids as the site's is: spot grades at 30 ft around a house and wing that stand at 0
    to 20 ft put the ground above the building: never a count."""
    house = [floor(10, 25, 35, 65, z0=10 * i, z1=10 * (i + 1), id=f"floor {i + 1}") for i in range(2)]
    wing = box(35, 30, 45, 50, 0, 10, id="wing")
    from model_measurement.places.ithaca_city.measure import _assemblies, _candidate_grades, _stacks
    stacks = _stacks(house + [wing])
    main = next(b for b in stacks if b.get("parts"))
    cands = _assemblies(main, [b for b in stacks if b is not main])
    facts = {"grade_points": _ring_points(10, 25, 35, 65, 30) + _ring_points(35, 30, 45, 50, 30)}
    only, = _candidate_grades(cands, stacks, facts, 0.0, None)    # main_only: the house with its wing
    why = only["why"]
    assert why and "doesn't meet the buildings" in why, why


def test_two_side_yards_within_the_tie_band_keep_the_smaller_no_larger_than_the_larger():
    """Review round 19, P2: walls 10.005 ft from the west line and 9.997 ft from the east (on the 50 ft lot): within
    0.01 ft, so the lines go by position (west first), but the values stay in order: smaller 9.997 <= larger
    10.005, never the other way round."""
    m = measure(site(RECT, box(10.005, 25, 40.003, 65)), FACTS)
    assert m["side_yard_smaller"]["value"] <= m["side_yard_larger"]["value"], (m["side_yard_smaller"]["value"],
                                                                               m["side_yard_larger"]["value"])
    assert m["side_yard_smaller"]["points"][0][0] == 0.0          # the west line: by position, whatever the values


@pytest.mark.parametrize("z0, z1", [(32.9, 39.4), (33.05, 39.55), (-0.5, 6.4)])
@pytest.mark.parametrize("typed", [None, 3])
def test_a_short_part_off_the_ground_is_never_left_out_of_the_stories(z0, z1, typed):
    """#14 final check (P0): a 6.5 ft room on the roof of three 11 ft floor blocks (0.1 ft into the roof, or 0.05
    ft above it), or a short part from 0.5 ft below the ground, was dropped as too low to hold a story, so 3 floors
    counted 3. §325-3's STORY has no least height: only a part on the ground and under 7 ft is left out. The roof
    room leaves the count to the architect; the part below the ground asks the basement question."""
    floors = [floor(10, 25, 35, 65, z0=11 * i, z1=11 * (i + 1), id=f"f{i}") for i in range(3)]
    part = box(12, 30, 20, 40, z0, z1, id="room") if z0 > 0 else box(35, 25, 45, 45, z0, z1, id="room")
    m = measure(site(RECT, *floors, part), {**FACTS, "stories": typed, "main_building": "f0"})["stories"]
    if z0 < 0:
        assert m["value"] is None and "part of the building (room) is below the ground" in m["reason"]
    elif z0 > 33:                       # floating over the roof: a raised plain part (round 7), never the typed count
        assert m["value"] is None and "starts above the ground" in m["reason"]
    elif z0 > 0:                        # round 6: sunk into the roof asks too, as touching and floating do
        assert m["value"] is None and "starts above the ground" in m["reason"]
    elif typed is None:
        assert m["value"] is None and "part of the building (room) isn't drawn as floor blocks" in m["reason"]
    else:
        assert m["value"] == 3


@pytest.mark.parametrize("fourth", [False, True])
def test_a_floor_block_over_a_deleted_floor_is_still_counted_and_asks(fourth):
    """Stress F10 (P0): floor 2 deleted, floor 1 at 0 to 11 ft 8 in and floor 3 at 23 ft 4 in to 35 ft. Floor 3 was
    left out as a separate building, so with a 9 ft plain wing and 1 typed, stories complied; with a fourth floor
    on floor 3 and 2 typed, too. Floor blocks over one another in plan are the building's floors: the gap is a
    question (a floor not drawn, or a space open to below), never a smaller count."""
    h = 35 / 3
    blocks = [floor(10, 25, 35, 65, z0=0, z1=h, id="floor 1"), floor(10, 25, 35, 65, z0=2 * h, z1=3 * h, id="floor 3")]
    if fourth:
        blocks.append(floor(10, 25, 35, 65, z0=3 * h, z1=4 * h, id="floor 4"))
    blocks.append(box(35, 25, 45, 45, 0, 9, id="wing"))
    m = measure(site(RECT, *blocks), {**FACTS, "stories": 2 if fourth else 1, "main_building": "floor 1"})["stories"]
    assert m["value"] is None and "parts of the building drawn one over another don't stand on each other" in m["reason"]


@pytest.mark.parametrize("shape, typed", [("podium", 1), ("roof room", 3)])
def test_a_plain_solid_over_or_under_floor_blocks_with_a_gap_asks(shape, typed):
    """Round 6 (P0): a plain podium (0 to 9 ft) under a floor block (20 to 30 ft), 1 typed, complied with 1; a room
    0.05 ft above the roof of three floor blocks, 3 typed, complied with 3; touching, both asked. Every solid one
    over another in plan is one building whatever the gap, and a real gap between its levels asks."""
    if shape == "podium":
        blocks = [box(10, 25, 35, 65, 0, 9, id="podium"), floor(10, 25, 35, 65, z0=20, z1=30, id="floor")]
        main = "podium"                 # (the floor block picked: the ground doesn't meet it, which asks too)
    else:
        blocks = [floor(10, 25, 35, 65, z0=11 * i, z1=11 * (i + 1), id=f"f{i}") for i in range(3)]
        blocks.append(box(12, 30, 20, 40, 33.05, 39.55, id="room"))
        main = "f0"
    m = measure(site(RECT, *blocks), {**FACTS, "stories": typed, "main_building": main})["stories"]
    assert m["value"] is None and ("don't stand on each other" if shape == "podium" else          # round 7: the room
                                   "starts above the ground") in m["reason"]                     # is a raised part


def test_an_l_shaped_house_of_two_floor_blocks_at_one_level_is_no_gap():
    """Round 6 (P2): two one-story floor blocks overlapping in plan at the same level (an L-shaped house) got a
    floors_apart question. They are one building's floor at one level: 1 typed, 1. (Two-story L-shapes whose
    blocks touch across the levels are joined by _stacks and asked as misaligned floors, as before.)"""
    a = floor(10, 25, 30, 65, z0=0, z1=10, id="a")
    b = floor(25, 25, 45, 40, z0=0, z1=10, id="b")
    m = measure(site(RECT, a, b), {**FACTS, "stories": 1, "main_building": "a"})["stories"]
    assert m["value"] == 1, m


def _moved(block, dx, dy, dz):
    """A copy of a solid moved by (dx, dy, dz) feet."""
    import copy
    out = copy.deepcopy(block)
    for f in out["faces"]:
        for pt in [*f["points"], *(q for h in f.get("holes") or [] for q in h)]:
            pt[0] += dx
            pt[1] += dy
            pt[2] += dz
    return out


def _lifted(block, dz):
    return _moved(block, 0, 0, dz)


def test_a_tenth_of_a_foot_any_way_never_changes_one_story_count_into_another():
    """Metamorphic (rounds 6 and 7): moving any one solid by up to 0.1 ft up, down or sideways (touching, a
    small gap, a small overlap, in plan or in height) never turns a story count into a different count, from
    drawings that give a count and drawings that need review alike: the result is the same, or needs review.
    Fixed seeds; the drawings of the property test."""
    import random
    rnd = random.Random(11)
    checked = 0
    for _ in range(260):
        blocks, stacks, pick, typed = _drawing(rnd)
        facts = {**FACTS, "stories": typed, "main_building": pick}
        before = measure(site(RECT, *blocks), facts)["stories"]["value"]
        i = rnd.randrange(len(blocks))
        steps = [(0, 0, d) for d in (-0.1, -0.05, 0.05, 0.1)] + [(d, 0, 0) for d in (-0.1, 0.1)] + \
            [(0, d, 0) for d in (-0.1, 0.1)] + [(0.1, 0.1, 0.05)]
        for dx, dy, dz in rnd.sample(steps, 2):
            moved = blocks[:i] + [_moved(blocks[i], dx, dy, dz)] + blocks[i + 1:]
            after = measure(site(RECT, *moved), facts)["stories"]["value"]
            checked += 1
            assert after is None or before is None or after == before, \
                (blocks[i]["id"], (dx, dy, dz), before, after, stacks, pick, typed)
    assert checked > 300


@pytest.mark.parametrize("x, z0, z1", [(35.1, 25, 35), (35, 22, 32)])
def test_a_room_raised_beside_the_roof_edge_asks(x, z0, z1):
    """Round 7 (P1): a room floating at 25 to 35 ft beside a 2-floor house's roof edge (x 35.1, no overlap in
    plan), or at its edge (x 35, 22 to 32 ft), let 2 typed stand, while over the roof it asked. A plain part
    starting above the ground asks, whatever its plan relation."""
    floors = [floor(10, 25, 35, 65, z0=11 * i, z1=11 * (i + 1), id=f"f{i}") for i in range(2)]
    m = measure(site(RECT, *floors, box(x, 30, x + 8, 40, z0, z1, id="room")),
                {**FACTS, "stories": 2, "main_building": "f0"})["stories"]
    assert m["value"] is None and "part of the building (room) starts above the ground" in m["reason"]


def test_the_stories_read_each_candidate_building_from_its_own_grade_plane():
    """#18 round 18's candidate grades, one definition: with spot grades only at the house's walls and a wing of
    floor blocks beside it, the "with every other solid" candidate's grade plane can't be found, so the stories
    need review for that reason, as the height does (before, the stories read the house's grade for both)."""
    house = [floor(10, 25, 35, 65, z0=10 * i, z1=10 * (i + 1), id=f"h{i}") for i in range(2)]
    wing = [floor(40, 75, 48, 90, z0=0, z1=10, id="w0")]
    facts = {**FACTS, "stories": 2, "main_building": "h0", "ground_is_flat": None, "grade_elevation": None,
             "grade_points": [[22, 24, 0], [22, 66, 0], [9, 45, 0], [36, 45, 0], [44, 74.5, 0]]}   # one at the wing
    m = measure(site(RECT, *house, *wing), facts)
    assert m["stories"]["value"] is None and m["stories"]["reason"] == m["building_height"]["reason"]
    assert "spot grades at their walls too" in m["stories"]["reason"]


def test_each_candidate_buildings_ground_is_checked_against_its_own_solids():
    """#18 round 19 (P0), one definition: the ground is checked against each candidate building, not only the
    whole site. A house drawn 5 ft above the ground beside a garage standing apart on it (#18: a solid touching
    the house would be one building with it, §325-18A, whose ground it meets): the site's solids meet the ground,
    the house alone doesn't, so its stories (2 typed) and height need review, never the typed count."""
    house = box(10, 25, 35, 65, 5, 30, id="house")
    wing = box(38, 25, 48, 45, 0, 10, id="wing")
    m = measure(site(RECT, house, wing), {**FACTS, "stories": 2, "main_building": "house"})
    for name in ("stories", "building_height"):
        assert m[name]["value"] is None and "doesn't meet the buildings" in m[name]["reason"], (name, m[name])


def _sample_106_site():
    from design_checker.check import sample_site
    s = sample_site()
    return site(lot(s["lot"])), dict(s["facts"])


def test_106s_tax_map_outline_is_cleaned_within_a_quarter_foot_before_its_lines_are_read():
    """Decided 2026-10-21: clean the data, not the law. 106 Ithaca Rd's tax-map outline has 15 lines: a 0.14 ft and
    a 0.24 ft one at the back corners, a 24 ft piece in line (within 0.006 ft) with the 68 ft east side, and the
    street in eight pieces. Removing a vertex that moves the outline by no more than 0.25 ft (far inside the 2 ft per
    line every verdict tries both ways) leaves 9 lines: the tiny lines gone, the east side one line; the 10.2 ft
    chamfer at the back west corner stays, and its two readings (a side or a rear line) are still read. The lot area
    is the outline drawn."""
    from model_measurement.places.ithaca_city.measure import Lot
    s, facts = _sample_106_site()
    lt = Lot(s, facts)
    assert lt.outline_note == ("tax-map outline cleaned within 0.25 ft: its 15 drawn lines read as 9 lot lines "
                               "(distances still to the lines drawn)")
    lengths = sorted(round(LineString(e).length, 1) for e in lt.edges)
    assert min(lengths) > 9 and any(abs(x - 10.3) < 0.1 for x in lengths), lengths   # the chamfer stays (10.3 ft
    # once the 0.14 ft line at its end is gone)
    assert max(lengths) > 91.9                                                      # the east side, one line
    m = measure(s, {**facts, "ground_is_flat": True, "grade_elevation": 0.0})
    assert m["lot_depth"]["outline"] == lt.outline_note and len(m["lot_depth"]["readings"]) == 3
    assert m["lot_area"]["value"] is None or abs(m["lot_area"]["readings"][0]["value"] - Polygon(
        [p for e in s["lot"]["edges"] for p in e["points"][:-1]]).area) < 0.01


def test_a_surveyed_outline_is_read_as_drawn_within_a_hundredth_of_a_foot():
    """On a survey the outline is read as drawn: only lines in line (within 0.01 ft) merge. The same 106 outline
    surveyed: every corner it drops lies within 0.01 ft of the lines left (in line with them: never a line the
    survey shows, only the joints between pieces of one line), and the corners more than 0.01 ft off stay."""
    from model_measurement.places.ithaca_city.measure import Lot
    from shapely.geometry import Point
    s, facts = _sample_106_site()
    lt = Lot(s, {**facts, "lot_surveyed": True})
    assert lt.outline_note and lt.outline_note.startswith("survey outline cleaned within 0.01 ft")
    left = MultiLineString([LineString(e) for e in lt.edges])
    original = [tuple(e["points"][0][:2]) for e in s["lot"]["edges"]]
    assert all(left.distance(Point(p)) <= 0.01 + 1e-9 for p in original)
    kept = {tuple(e[0]) for e in lt.edges}
    assert all(p in kept for p in original if MultiLineString(
        [LineString(e) for e in lt.edges]).distance(Point(p)) > 0.01)
    rect = Lot(site(), FACTS)
    assert rect.outline_note is None and len(rect.edges) == 4                       # nothing to clean


def _drawn_only(monkeypatch):
    """Lot lines read from the outline exactly as drawn (no cleaning): the comparison for the pins below."""
    from model_measurement.places.ithaca_city.measure import Lot
    monkeypatch.setattr(Lot, "_simplify", lambda self, tol, kind: None)


def test_cleaning_the_outline_never_moves_a_distance_outward(monkeypatch):
    """Review round 20, P0: the cleaned outline put a chord across the street's dent at (59.09, 0.30), 0.22 ft
    outside the drawn line: a 1 ft house there read 27.12 ft back (complies) where the drawn street line is 26.9 ft
    away (on the tax map: at worst 24'-10 3/4", needs review). The cleaned outline only says which drawn pieces form
    each lot line; every distance is to the pieces drawn: 26.9 ft, the same as with no cleaning."""
    s0, facts = _sample_106_site()
    house = box(58.6, 27.2022, 59.6, 47.2022, 0, 25)
    s = {**s0, "buildings": [house]}
    f = {**facts, "ground_is_flat": True, "grade_elevation": 0.0}
    cleaned = measure(s, f)["front_yard"]["value"]
    _drawn_only(monkeypatch)
    drawn = measure(s, f)["front_yard"]["value"]
    assert cleaned == drawn and abs(drawn - 26.9) < 1e-6, (cleaned, drawn)


@pytest.mark.parametrize("surveyed", [False, True])
def test_no_yard_measured_on_a_cleaned_outline_exceeds_the_same_yard_on_the_outline_drawn(monkeypatch, surveyed):
    """Property (round 20): houses placed across 106 on the tax map and on a survey. Every value a yard is read
    as with the cleaned outline is a value it is read as on the outline drawn: the cleaning never moves a distance,
    it only drops readings the drawn pieces' noise made (the 24 ft piece in line with the east side read as a rear
    line, say). Never a kinder distance."""
    import random
    from model_measurement.places.ithaca_city.measure import Lot
    s0, facts = _sample_106_site()
    f = {**facts, "ground_is_flat": True, "grade_elevation": 0.0, "lot_surveyed": surveyed}
    rnd = random.Random(20)
    names = ("front_yard", "side_yard_smaller", "side_yard_larger", "front_yard_eaves")
    runs = []
    for _ in range(12):
        x0, y0 = rnd.uniform(8, 30), rnd.uniform(25, 40)
        runs.append({**s0, "buildings": [box(x0, y0, x0 + rnd.uniform(15, 35), y0 + rnd.uniform(15, 35), 0, 25)]})
    cleaned = [measure(s, f) for s in runs]
    real = Lot._simplify
    monkeypatch.setattr(Lot, "_simplify", lambda self, tol, kind: None)
    drawn = [measure(s, f) for s in runs]
    monkeypatch.setattr(Lot, "_simplify", real)
    for c, d in zip(cleaned, drawn):
        for n in names:
            had = [r["value"] for r in d[n]["readings"]] + [d[n]["value"]]
            got = [r["value"] for r in c[n]["readings"]] or [c[n]["value"]]
            assert all(g is None or any(h is not None and abs(g - h) < 1e-6 for h in had) for g in got), (n, got, had)


@pytest.mark.parametrize("surveyed", [True, False])
def test_a_corner_lot_whose_address_street_is_drawn_in_pieces_is_still_read(surveyed):
    """Review round 20, P1: the address street drawn as two pieces in line (0,0)-(30,0)-(60,0) and picked as both
    pieces: the cleaned outline reads them as one lot line, and the picks are matched to the drawn pieces, then to
    that line. Front 25 (to the south street), the one side yard 10, never 'pick the address street again'."""
    pts = [(0, 0), (30, 0), (60, 0), (60, 120), (0, 120)]
    street = [[[0, 0], [30, 0]], [[30, 0], [60, 0]], [[60, 0], [60, 120]]]
    m = measure(site(lot(pts), box(10, 25, 40, 65)),
                {**FACTS, "corner_lot": True, "street_line": street, "lot_surveyed": surveyed,
                 "street_ids": ["South St", "South St", "East St"],
                 "address_street_line": [[[0, 0], [30, 0]], [[30, 0], [60, 0]]]})
    assert m["front_yard"]["value"] == 20.0 and m["side_yard_smaller"]["value"] == 10.0, (
        m["front_yard"], m["side_yard_smaller"])


def test_reading_words_name_the_lines_the_architect_drew_and_say_the_outline_was_cleaned():
    """Review round 20, P2: on 106 the readings named lines of the cleaned outline ('line 7'), which the architect
    never drew. They are named by the drawn lines ('line 10 to 11' for two drawn pieces read as one), and the
    measurement's `from` text says the outline was cleaned."""
    from model_measurement.project import working
    s0, facts = _sample_106_site()
    m = measure({**s0, "buildings": [box(20, 30, 50, 60, 0, 25)]},
                {**facts, "ground_is_flat": True, "grade_elevation": 0.0})
    words = " ".join(r["reading"] for r in m["lot_depth"]["readings"])
    assert "line 10 to 11 as a" in words and "line 12 as a" in words and "line 7 " not in words, words
    assert "outline cleaned within 0.25 ft" in working(m["lot_depth"], "model.3dm")


def test_the_starting_house_is_the_main_building_when_none_is_picked():
    """Architect review in Rhino (P1-2): adding a detached garage to the starting house blanked height, stories and
    yards with "pick the main building". When exactly one building is Gordium's starting house (its floor blocks),
    it is the main building, said as assumed; the garage is read as a possible accessory building. Two such houses,
    or a pick that names something else, still ask."""
    house = [floor(10, 25, 35, 55, z0=11 * i, z1=11 * (i + 1), id=f"f{i}") for i in range(3)]
    garage = box(38, 70, 48, 90, 0, 10, id="garage")
    m = measure(site(RECT, *house, garage), {**FACTS, "stories": 3})
    for name in ("building_height", "stories", "front_yard", "rear_yard"):
        r = m[name]
        assert r["value"] is not None or r["readings"], (name, r)
        assert "pick the main building" not in (r.get("reason") or "")
        assert r.get("main_assumed") is True and "assumed" not in r["how"], (name, r)     # a marker, not words
    height = m["building_height"]
    assert {r["value"] for r in height["readings"]} >= {10.0} and \
        any(r["reading"].startswith("if garage were the main building") for r in height["readings"])
    assert "(main_building)" in height["reason"] and any(
        r["reading"].startswith("if garage were the main building") for r in m["stories"]["readings"])
    other = [floor(36, 70, 48, 90, z0=0, z1=11, id="g0")]
    m = measure(site(RECT, *house, *other), {**FACTS, "stories": 3})
    assert "pick the main building" in m["building_height"]["reason"]



def test_a_building_outside_the_lot_is_named_and_waits_only_what_it_touches():
    """Architect review in Rhino (P2-12): "a building isn't inside the lot" named none, and blanked every yard even
    when the main building was inside. It names the building; coverage (every building) waits; the yards are
    measured from a main building inside the lot, the other solid in their "any solid" reading."""
    # (the shed wholly outside: one crossing the lot line is measured and fails what measures it, PR 18 round 7)
    m = measure(site(RECT, box(10, 25, 35, 65, id="house"), box(55, 70, 65, 80, id="shed")),
                {**FACTS, "main_building": "house"})
    assert m["building_area"]["value"] is None and m["building_area"]["reason"] == "a building isn't inside the lot: 1 other building"
    assert m["building_area"]["objects"] == ["shed"]
    for name in ("front_yard", "side_yard_smaller", "rear_yard"):
        assert m[name]["value"] is not None or m[name]["readings"], (name, m[name])
    m = measure(site(RECT, box(55, 25, 80, 65, id="house")), FACTS)       # wholly outside (crossing: measured)
    assert m["front_yard"]["reason"] == "a building isn't inside the lot: the building"


def test_an_assumed_starting_house_never_passes_a_height_the_other_buildings_pick_would_fail():
    """Review of the main-building default (P2): with spot grades the grade plane kept its own pick and still asked;
    made to share the default naively, a plain building on lower ground, 40 ft from its own walls, would never be
    read as the main building, so the assumed house (33 ft) would pass. Each other building is read as the main
    one from its own grade plane: 40 ft is among the readings, so it never passes."""
    house = [floor(10, 25, 35, 55, z0=11 * i, z1=11 * (i + 1), id=f"f{i}") for i in range(3)]
    other = box(40, 70, 48, 90, -8, 32, id="other")
    points = [[22, 24, 0], [22, 56, 0], [9, 40, 0], [36, 40, 0],
              [44, 69, -8], [44, 91, -8], [39, 80, -8], [49, 80, -8]]
    facts = {**FACTS, "stories": 3, "ground_is_flat": None, "grade_elevation": None, "grade_is": "finished", "grade_points": points}
    m = measure(site(RECT, *house, other), facts)
    h = m["building_height"]
    assert h["value"] is None and h.get("main_assumed"), h
    assert max(r["value"] for r in h["readings"]) >= 40 - 0.01, h["readings"]
    assert any(r["reading"].startswith("if other were the main building") for r in h["readings"])


def test_a_house_off_the_ground_asks_whether_or_not_the_spot_grades_sit_at_its_walls():
    """Stress F15 (P3): on a sloped lot, floor 1 raised 3.25 ft (nothing reaches the ground): every yard needs
    review ("doesn't meet"). Pull the west wall in 1.94 ft and the spot grades no longer sit at the walls, so that
    stop wasn't read and the floating house's yards complied. Whether the building reaches the ground is now read
    from the spot grades' ground under its footprint: both drawings give the same yard verdicts."""
    points = [[22, 24, 0.0], [22, 66, 2.0], [9, 45, 1.0], [36, 45, 1.0]]       # a slope from the street up
    facts = {**FACTS, "ground_is_flat": None, "grade_elevation": None, "grade_points": points}
    verdicts = []
    for west in (10, 11.94):
        house = [floor(west, 25, 35, 65, z0=3.25 + 11 * i, z1=3.25 + 11 * (i + 1), id=f"f{i}") for i in range(3)]
        m = measure(site(RECT, *house), {**facts, "stories": 3})
        verdicts.append({n: m[n]["value"] for n in ("front_yard", "side_yard_smaller", "side_yard_larger", "rear_yard")})
        assert all(v is None for v in verdicts[-1].values()), (west, verdicts[-1])
        assert all("doesn't meet the buildings" in m[n]["reason"] for n in ("front_yard", "rear_yard")), west
    assert verdicts[0] == verdicts[1]


def test_too_many_roofs_with_the_main_building_assumed_keeps_its_own_stop():
    """Round 2 of the main-building fixes (P1): with eight pitched-roof sheds (too many roof readings to list)
    _with_others gave its stop, and reading each shed as the main one then crashed on it. The stop stands."""
    house = [floor(2, 2, 20, 20, z0=11 * i, z1=11 * (i + 1), id=f"f{i}") for i in range(3)]
    sheds = [sloped_roof_box(24 + 13 * (k % 2), 4 + 12 * (k // 2), 34 + 13 * (k % 2), 14 + 12 * (k // 2), 8, 12, f"s{k}")
             for k in range(8)]
    m = measure(site(RECT, *house, *sheds), {**FACTS, "stories": 3})
    h = m["building_height"]
    assert h["value"] is None and not h["readings"] and "too many" in h["reason"], h


def test_only_a_possible_principal_building_is_read_as_the_main_one():
    """Round 2 (P2): with the main building assumed, a deck slab, a balcony or a small shed was read as the main
    building on its own, asking a spurious main-building question. Only a solid that could be a principal
    building (enclosed, 7 ft or more, at least 70 sf: a habitable room, R304.1) is."""
    house = [floor(10, 25, 35, 55, z0=11 * i, z1=11 * (i + 1), id=f"f{i}") for i in range(3)]
    deck = box(10, 55, 35, 65, 0, 2, id="deck")
    porch = box(10, 20, 35, 25, 0, 1, id="porch")
    shed = box(40, 80, 46, 86, 0, 8, id="shed")                      # 36 sf: too small for a room
    m = measure(site(RECT, *house, deck, porch, shed), {**FACTS, "stories": 3})
    for name in ("building_height", "stories"):
        assert not any("were the main building" in r["reading"] for r in m[name]["readings"]), (name, m[name])
        assert "(main_building)" not in (m[name]["reason"] or "")
    garage = box(38, 70, 48, 90, 0, 10, id="garage")                 # 200 sf, 10 ft: it could be
    m = measure(site(RECT, *house, garage), {**FACTS, "stories": 3})
    assert any("if garage were the main building" in r["reading"] for r in m["building_height"]["readings"])



@pytest.mark.parametrize("points", [[[22, 24, 0.0], [22, 200, 8.0]],                     # two points, one far off
                                    [[22, 24, 0.0], [22.05, 45, 3.0], [22, 66, 0.0]]])   # near a line: a wild plane
def test_a_floating_house_is_found_however_few_or_lined_up_the_spot_grades(points):
    """Round 2 (P2): with two spot grades (their mean) or three nearly in a line (a wild plane), the ground fit
    missed a house drawn 3.25 ft above the ground. Then the nearest spot grade's level is used: clearly above it
    everywhere, the ground doesn't meet the buildings."""
    facts = {**FACTS, "ground_is_flat": None, "grade_elevation": None, "grade_points": points, "stories": 3}
    house = [floor(10, 25, 35, 65, z0=3.25 + 11 * i, z1=3.25 + 11 * (i + 1), id=f"f{i}") for i in range(3)]
    m = measure(site(RECT, *house), facts)
    assert m["front_yard"]["value"] is None and ("doesn't meet the buildings" in m["front_yard"]["reason"] or
                                                 "don't show the ground under the building" in m["front_yard"]["reason"])


def test_the_yards_of_one_building_never_depend_on_which_of_its_solids_is_called_main():
    """A building of touching solids is one building (§325-18A): its yards are the same whichever solid is the main
    one. Here a starting house whose second floor block reaches 4 ft past the first (a floor block: a story, never
    a projection question) and a shed touching its side. Called main, the shed used to make the house's upper floor
    "something sticking out past the walls at the ground" (only the main building's floor blocks were known):
    a projection question and a kinder reading the house as main never gives."""
    house = [floor(10, 25, 35, 65, z0=0, z1=11, id="f1"), floor(10, 21, 35, 65, z0=11, z1=22, id="f2")]
    shed = box(35, 40, 45, 50, 0, 8, id="shed")

    def yards(main):
        m = measure(site(RECT, *house, shed), {**FACTS, "main_building": main})
        return {n: sorted(round(r["value"], 2) for r in m[n]["readings"]) or [m[n]["value"]]
                for n in ("front_yard", "side_yard_smaller", "side_yard_larger", "rear_yard")}
    assert yards("shed") == yards("f1"), (yards("shed"), yards("f1"))


def _walls_only(b):
    """A building object of walls only (an open polysurface): nothing seen from above."""
    return {**b, "faces": [f for f in b["faces"] if len({round(p[2], 6) for p in f["points"]}) > 1]}


def test_a_walls_only_shed_has_one_reason_and_one_off_the_lot_is_still_named():
    """Review round 22 (P2), with term-index's own open-building check: a walls-only shed on the lot and a shed
    wholly off it. measure() finds the walls-only shed open (open_solid) and every measurement waits with that one
    reason, naming it, never also "covers no area" (one reason per object, the most specific first). Review round
    24 (P2): after the merge the shed was unnamed and nothing was highlighted; the naming only worked with the open
    check monkeypatched off. Now, unpatched: every row waiting on it says its name and points at it (Zoom to finds
    it), and the shed off the lot is still said beside it on the rules that would measure it, those rows pointing
    at both."""
    flat = _walls_only(box(38, 70, 46, 80, 0, 8, id="flat"))
    off = box(60, 70, 70, 80, 0, 8, id="offlot")
    lot = site(RECT, box(10, 25, 35, 65, 0, 30), flat, off)
    m = measure(lot, {**FACTS, "main_building": "house"})
    waiting = [n for n, r in m.items() if "isn't a closed solid" in (r.get("reason") or "")]
    assert {"building_area", "building_height", "stories", "front_yard", "accessory_front_yard"} <= set(waiting)
    for name in waiting:
        r = m[name]
        assert r["value"] is None and r["reason"].count("isn't a closed solid: flat") == 1, (name, r["reason"])
        assert "covers no area" not in r["reason"] and "flat" in r["objects"], (name, r)
    for name in ("building_height", "stories", "front_yard"):      # the off-lot shed isn't what these measure
        assert m[name]["objects"] == ["flat"] and "isn't inside the lot" not in m[name]["reason"], (name, m[name])
    area = m["building_area"]
    assert "isn't inside the lot: 1 other building" in area["reason"], area["reason"]
    assert sorted(area["objects"]) == ["flat", "offlot"], area["objects"]
    for name in ("accessory_front_yard", "accessory_side_yard", "accessory_rear_yard"):
        r = m[name]
        assert sorted(r["objects"]) == ["flat", "offlot"], (name, r)
        assert "isn't inside the lot" in r["reason"], (name, r["reason"])


@pytest.mark.parametrize("gap", [0.0, 0.05])           # against the wall, and drawn 0.05 ft off it (#18 round 25)
@pytest.mark.parametrize("at", [26, 50])                  # near a spot grade, and 15 ft further along the wall
def test_a_balcony_against_the_house_is_part_of_it_for_the_ground_wherever_the_spot_grades_are(at, gap):
    """#15 round 5 (P2): a balcony drawn as its own solid against the house's side, at 10 ft, was judged by itself:
    it "floated" (every yard stopped) when a spot grade happened to be near it, and passed 15 ft along the wall.
    Buildings touching in plan are one group for the ground: the house meets the ground, so the balcony does. #18
    review round 25: "touching" is #18's TOUCH (0.1 ft, a solid that close is part of the main building for the
    yards), not 0.01 ft: a balcony drawn 0.05 ft off the wall stopped every yard with "doesn't meet the buildings"."""
    house = [floor(10, 25, 35, 65, z0=11 * i, z1=11 * (i + 1), id=f"f{i}") for i in range(3)]
    balcony = box(35 + gap, at, 40, at + 8, 10, 10.5, id="balcony")
    spots = [[22, 24, 0], [22, 66, 0], [9, 45, 0], [36, 45, 0], [36, 27, 0]]
    m = measure(site(RECT, *house, balcony), {**FACTS, "stories": 3, "ground_is_flat": None, "grade_elevation": None,
                                               "grade_points": spots})
    assert m["front_yard"]["value"] is not None or m["front_yard"]["readings"], m["front_yard"]
    assert "doesn't meet the buildings" not in (m["front_yard"]["reason"] or "")


def test_a_slab_above_the_grade_plane_on_a_slope_is_cut_at_its_own_bottom():
    """Round 5 (P2): a house whose slab sits above the average of its wall grades (2.75 against 2.0) was cut below
    its own bottom: building area 0 sf "at the main grade level" and a made-up overhang question. Each building is
    cut at the higher of the grade plane and its own bottom."""
    house = [floor(10, 30, 35, 60, z0=2.75 + 10 * i, z1=2.75 + 10 * (i + 1), id=f"f{i}") for i in range(3)]
    spots = [[22.5, 29.5, 1.0], [22.5, 60.5, 3.0], [9.5, 45, 2.0], [35.5, 45, 2.0]]
    m = measure(site(RECT, *house), {**FACTS, "stories": 3, "ground_is_flat": None, "grade_elevation": None,
                                     "grade_points": spots})
    assert m["building_area"]["value"] == pytest.approx(750.0), m["building_area"]
    assert any(r["reading"] == "to its walls at ground level" for r in m["front_yard"]["readings"]) or \
        m["front_yard"]["value"] is not None


def test_a_closed_solid_a_hair_off_plumb_is_closed_and_one_missing_a_wall_is_open():
    """Round 5 (P3): a wall leaning by a few hundredths of a foot was left out of the coverage, so a closed solid
    read as open; a box missing a wall read as closed. Every face counts as drawn, seen along each axis."""
    from model_measurement.places.ithaca_city.measure import _unenclosed
    lean = box(10, 25, 35, 65, 0, 30, id="house")
    for f in lean["faces"]:
        for p in f["points"]:
            if p[0] == 35 and p[2] == 30:
                p[0] = 35.02                    # the east wall's top 0.02 ft out (and the roof with it)
    assert _unenclosed(lean) is None
    missing = box(10, 25, 35, 65, 0, 30, id="house")
    missing["faces"] = [f for f in missing["faces"] if not all(p[0] == 35 for p in f["points"])]
    assert _unenclosed(missing) is not None


EUROPA = Path(__file__).resolve().parents[3] / "test_data/permit_models/365_connecticut/revit_request_after_setup.json"


def _twisted():
    """A box whose west wall is twisted 0.012 in out of its plane (a Rhino face's corners sit within the join
    tolerance of it, often 0.001 to 0.01 ft): seen edge-on from above, the wall is a bow-tie."""
    twisted = box(10, 25, 35, 65, 0, 30, id="house")
    for f in twisted["faces"]:
        for p in f["points"]:
            if p[0] == 10 and p[2] == 30:
                p[0] = 10.001 if p[1] == 25 else 9.999
    return twisted


# a 1.75 x 3.5 in stud 8 ft tall, rotated in plan, its top about 8e-5 ft off plumb, with Revit's ~1e-12 ft noise
STUD = [[[947.9079836647682, 56.83205313169522, 4.719399781370466e-13], [948.0483263672122, 56.79180482898443, 2.1188833135692487e-13], [947.9678297617926, 56.511119424099114, -6.832342594903889e-13], [947.8274870593493, 56.55136772680847, 4.4602416247493167e-13]],
        [[947.8275639594614, 56.55134567294508, 8.000000000000089], [947.9679066619032, 56.51109737023399, 7.999999999999072], [948.0484032673219, 56.79178277512025, 7.999999999999637], [947.9080605648796, 56.832031077830834, 8.000000000000052]],
        [[947.8274870593493, 56.55136772680847, 4.4602416247493167e-13], [947.9678297617926, 56.511119424099114, -6.832342594903889e-13], [947.9679066619032, 56.51109737023399, 7.999999999999072], [947.8275639594614, 56.55134567294508, 8.000000000000089]],
        [[947.9678297617926, 56.511119424099114, -6.832342594903889e-13], [948.0483263672122, 56.79180482898443, 2.1188833135692487e-13], [948.0484032673219, 56.79178277512025, 7.999999999999637], [947.9679066619032, 56.51109737023399, 7.999999999999072]],
        [[948.0483263672122, 56.79180482898443, 2.1188833135692487e-13], [947.9079836647682, 56.83205313169522, 4.719399781370466e-13], [947.9080605648796, 56.832031077830834, 8.000000000000052], [948.0484032673219, 56.79178277512025, 7.999999999999637]],
        [[947.9079836647682, 56.83205313169522, 4.719399781370466e-13], [947.8274870593493, 56.55136772680847, 4.4602416247493167e-13], [947.8275639594614, 56.55134567294508, 8.000000000000089], [947.9080605648796, 56.832031077830834, 8.000000000000052]]]


def test_a_small_closed_member_stays_closed_on_the_grid():
    """Review round 3: on a 1/256 in grid, snapping moved a small member's outline by about as much as the
    closed-solid test's 0.1%, so this closed stud read "isn't a closed solid" (main read it closed) and every row
    waiting on it needed review. The grid is a millionth of a foot: closed, and still open with a face gone."""
    from model_measurement.places.ithaca_city.measure import GRID, _unenclosed
    assert GRID <= 1e-6
    stud = {"id": "stud", "faces": [{"points": [list(p) for p in f]} for f in STUD], "problems": []}
    assert _unenclosed(stud) is None
    stud["faces"].pop(2)
    assert _unenclosed(stud) is not None


def test_a_wall_twisted_out_of_its_plane_is_closed_and_measured():
    """Review round 1 (the grid's own failure): snapped unrepaired, the twisted wall's bow-tie raised "side location
    conflict" on every computer and every row needed review, where main measured the house. Each face is repaired
    (buffer(0), as before) and then snapped: closed, and measured, with no geometry error."""
    from model_measurement.places.ithaca_city.measure import _unenclosed
    assert _unenclosed(_twisted()) is None
    m = measure(site(RECT, _twisted()), FACTS)
    assert not [k for k, r in m.items() if r.get("geometry_error")]
    assert m["lot_area"]["value"] == pytest.approx(5000.0)
    assert m["front_yard"]["value"] == pytest.approx(25.0)


def test_the_closed_solid_test_never_rests_on_the_floating_point_union(monkeypatch):
    """The permit-model eval's bug 6 (PR #391; Europa, a real permit model read in Revit): seen from above, its
    "42x84" solid's walls are a hair off plumb (Revit's own ~1e-12 ft), slivers. From the same numbers and the same
    GEOS 3.13.1, the floating-point union of them raised "TopologyException: found non-noded intersection" on Windows
    and worked on Linux, so the whole zoning check needed review on one computer and answered on the other. The test
    now works on a grid of a millionth of a foot (measure.GRID), the same on every computer. Here the floating-point
    union fails, as it did on Windows: the test still answers, and still tells closed from open."""
    import shapely

    from model_measurement.places.ithaca_city.measure import _unenclosed
    real = shapely.union_all

    def union_all(geoms, grid_size=None, **kw):     # as on the computer it failed on (ops.unary_union calls this)
        if grid_size is None:
            raise shapely.errors.GEOSException("TopologyException: found non-noded intersection (a stand-in)")
        return real(geoms, grid_size=grid_size, **kw)

    monkeypatch.setattr(shapely, "union_all", union_all)
    request = json.loads(EUROPA.read_text(encoding="utf-8"))
    solid = next(b for b in request["site"]["buildings"] if b["id"].endswith("-001084f4"))
    assert solid["name"] == "42x84" and len(solid["faces"]) == 50
    assert _unenclosed(solid) is None
    # Revit's noise on a made-up box: each wall's points a different 1e-12 ft off plumb
    noisy = box(10, 25, 35, 65, 0, 30, id="house")
    for i, f in enumerate(noisy["faces"]):
        for j, p in enumerate(f["points"]):
            p[0] += (i * 7 + j) % 5 * 1e-12
            p[1] -= (i * 3 + j) % 4 * 1e-12
    assert _unenclosed(noisy) is None
    assert _unenclosed(_twisted()) is None
    # the grid never closes what is open: a wall missing, or a 3 ft square hole in the roof (0.9% of the plan)
    missing = box(10, 25, 35, 65, 0, 30, id="house")
    missing["faces"] = [f for f in missing["faces"] if not all(p[0] == 35 for p in f["points"])]
    assert _unenclosed(missing) is not None
    holed = box(10, 25, 35, 65, 0, 30, id="house")
    roof = next(f for f in holed["faces"] if all(p[2] == 30 for p in f["points"]))
    roof["holes"] = [[[20, 40, 30], [23, 40, 30], [23, 43, 30], [20, 43, 30]]]
    assert _unenclosed(holed) is not None
    whole = box(10, 25, 35, 65, 0, 30, id="house")
    assert _unenclosed(whole) is None


def test_the_stories_bound_names_each_solid_and_says_whether_a_count_can_settle_it():
    """Stories review round 1: (P2) with the main building only assumed, a building read as the main one ignores
    the count typed, so entering one can't settle it: count_settles says so, and the other solid is named by its
    id, never "the building"; (P3) a building under 7 ft still has a first story (§325-3): 1, never a loop; (P3) 0
    typed is refused as fewer than the first story every building has, not as floor blocks that aren't drawn."""
    house = [floor(10, 25, 35, 55, z0=11 * i, z1=11 * (i + 1), id=f"f{i}") for i in range(3)]
    barn = box(38, 70, 48, 90, 0, 20, id="barn")                   # 20 ft: one to two stories, as the main one
    m = measure(site(RECT, *house, barn), {**FACTS, "stories": 3})["stories"]
    assert m["count_settles"] is False and "(barn) could hold up to 2 stories" in m["reason"], m
    one = measure(site(RECT, box(10, 25, 35, 65, 0, 30, id="house")), {**FACTS, "stories": None})["stories"]
    assert one["count_settles"] is True and "(the building) could hold up to 4" in one["reason"]
    low = measure(site(RECT, box(10, 25, 35, 65, 0, 6, id="house")), {**FACTS, "stories": 1})["stories"]
    assert low["value"] == 1
    zero = measure(site(RECT, box(10, 25, 35, 65, 0, 30, id="house")), {**FACTS, "stories": 0})["stories"]
    assert "fewer than one: every building has at least a first story" in zero["reason"]


WALLS = "to its walls at ground level"      # #18's yard reading to the walls at the ground (the projection question)


def _walls_reading(m: dict, name: str):
    """The yard `name` read to the walls at the ground (#18: what sticks out above read as a projection), or None."""
    return next((r["value"] for r in m[name].get("readings") or [] if r["reading"].startswith(WALLS)), None)


def test_a_raised_balcony_on_flat_ground_keeps_the_overhang_question():
    """#15 round 6 (P1): cut at each solid's own bottom, a balcony drawn as its own solid at 10 ft counted at grade
    and the overhang question vanished. A raised solid is left out of the shape at the ground (_at_ground).
    Adapted to #18: the building area is every building seen from above (the law finding coverage_seen_from_above),
    so #15's "1,000 at the main grade level / 1,012 from above" readings become 1,012 sf, the value; the question
    the raised balcony keeps is the yards' (yard_projections): each yard is also read to the walls at the ground,
    the balcony left out (15 ft to the east lot line, against 11 ft to the balcony)."""
    house = box(10, 25, 35, 65, 0, 30, id="house")                  # 1,000 sf
    balcony = box(35, 40, 39, 43, 10, 10.5, id="balcony")           # 12 sf, against the house
    m = measure(site(RECT, house, balcony), {**FACTS, "main_building": "house"})
    assert m["building_area"]["value"] == pytest.approx(1012.0), m["building_area"]
    large = m["side_yard_larger"]
    assert large["value"] is None and sorted(r["value"] for r in large["readings"]) == [11.0, 15.0], large
    assert _walls_reading(m, "side_yard_larger") == pytest.approx(15.0)
    assert "sticks out past the walls at the ground" in large["reason"]


def test_an_open_object_is_named_and_the_waiting_rows_point_at_it():
    """Coordinator: "a building isn't a closed solid" didn't say which object, so the architect couldn't find the
    open shed. The words name it (its Rhino name, else its id) and every row waiting on it lists it as its object,
    so Zoom to finds it."""
    house = box(10, 25, 35, 65, 0, 30)
    sheet = {"id": "shed-7", "faces": [{"points": [[30, 75, 0], [45, 75, 0], [45, 90, 0]]}], "problems": []}
    m = measure(site(RECT, house, sheet), {**FACTS, "main_building": "house"})
    waiting = [n for n, r in m.items() if "isn't a closed solid" in (r.get("reason") or "")]
    assert "building_height" in waiting and "building_area" in waiting
    assert all("closed solid: shed-7" in m[n]["reason"] and m[n]["objects"] == ["shed-7"] for n in waiting)
    named = dict(sheet, name="Garden shed")
    assert "closed solid: Garden shed" in measure(site(RECT, house, named), {**FACTS, "main_building": "house"})[
        "building_height"]["reason"]



def test_every_known_shape_is_read_at_the_ground_as_it_should_be_all_at_once():
    """#15 round 7: rounds 5, 6 and 7 each fixed one shape at the ground and broke another. Every known shape in
    one table, asserted together, so a change that fixes one and breaks another fails here at once. Expected
    values worked by hand from each shape's own footprint.

    Adapted to #18 (the merge of #15 rounds 6-8): the building area is every building seen from above (the law
    finding coverage_seen_from_above), so #15's second column ("at the main grade level") and its overhang
    question on the building area are gone: the value is the area from above. What #15 read at the ground now
    shows in the yards: whether any yard is also read "to its walls at ground level" (the projection question,
    which needs a shape at the ground to set what sticks out above against). The shape at the ground is #15's
    (_at_ground: per solid, one ground model): a raised solid (the balcony, an upper floor drawn as its own solid)
    is left out, so the yards ask; a house standing higher than a detached shed still rests on its ground, so its
    own upper floor asks too. #15's last column (the front yard to the walls at ground level, else a value) is,
    under #18, the front yard measured at all (a value, or readings that disagree: the ridge's two lower
    outbuildings may be freestanding decks). Columns: (from above, a yard read to the walls at the ground?,
    front yard measured?)."""
    flat = {**FACTS}
    slope = {**FACTS, "ground_is_flat": None, "grade_elevation": None,
             "grade_points": [[22.5, 29.5, 1.0], [22.5, 60.5, 3.0], [9.5, 45, 2.0], [35.5, 45, 2.0]]}
    slab_house = [floor(10, 30, 35, 60, z0=2.75 + 10 * i, z1=2.75 + 10 * (i + 1), id=f"f{i}") for i in range(3)]
    terrace_spots = [[22.5, 29.5, 1.0], [22.5, 60.5, 3.0], [9.5, 45, 2.0], [35.5, 45, 2.0], [22.5, 20, 0.0]]
    unknown = {**FACTS, "ground_is_flat": None, "grade_elevation": None}
    ridge_spots = [[22.5, 39.5, 0], [22.5, 60.5, 0], [9.5, 50, 0], [35.5, 50, 0],          # the house's walls
                   [22.5, 19.5, -6], [14.5, 26, -6], [30.5, 26, -6],                       # the shed's
                   [20, 95.5, -6], [9.5, 85, -6], [30.5, 85, -6]]                          # the garage's
    ridge = [box(10, 40, 35, 60, 0, 30, id="house"), box(15, 20, 30, 32, -6, 4, id="shed"),
             box(10, 75, 30, 95, -6, 4, id="garage")]
    higher = [box(10, 25, 35, 65, 3, 33, id="house"), box(40, 75, 50, 85, 0, 9, id="shed")]
    upper = box(35, 25, 39, 65, 13, 33, id="upper")      # 4 x 40 (160 sf): an upper floor past the east wall
    cases = {
        # a 25 x 40 house (1,000 sf) with a 4 x 3 balcony (12 sf) at 10 ft against it, flat ground: raised, left
        # out at the ground, so the yards ask
        "balcony, flat": (flat, [box(10, 25, 35, 65, 0, 30, id="house"), box(35, 40, 39, 43, 10, 10.5, id="b")],
                          "house", (1012, True, True)),
        # the 25 x 30 slab house (750 sf) on its slope, slab at 2.75 above a 2.0 grade plane: floor blocks, nothing
        # sticking out
        "slab on a slope": (dict(slope, stories=3), slab_house, None, (750, False, True)),
        # the same, with 15 x 4 steps (60 sf) from 1.0 to 2.75 against its front wall
        "slab + lower steps": (dict(slope, stories=3), slab_house + [box(15, 26, 30, 30, 1.0, 2.75, id="steps")],
                               "f0", (810, False, True)),
        # a 15 x 8 terrace (120 sf) below the slab house's front, from the ground falling to 0 there up to the
        # slab (2.75): its bottom below the house's, resting on the ground
        "terrace below": (dict(slope, stories=3, grade_points=terrace_spots),
                          slab_house + [box(15, 22, 30, 30, 0.0, 2.75, id="terrace")], "f0", (870, False, True)),
        # a detached 10 x 10 shed (100 sf) apart from the house, flat ground
        "detached shed": (flat, [box(10, 25, 35, 65, 0, 30, id="house"), box(40, 75, 50, 85, 0, 9, id="shed")],
                          "house", (1100, False, True)),
        # round 8: a 25 x 20 house (500 sf) on a ridge at 0, a 15 x 12 shed (180) and a 20 x 20 garage (400) 6 ft
        # lower, each with spot grades at its own walls: each read on its own ground
        "ridge, outbuildings lower": (dict(unknown, grade_points=ridge_spots), ridge, "house", (1080, False, True)),
        # the same house with a 4 x 20 upper floor (80 sf) from 10 ft past its east wall: the house rests on its
        # own spot grades, the upper floor is raised: the yards ask
        "ridge, upper floor": (dict(unknown, grade_points=ridge_spots),
                               ridge + [box(35, 40, 39, 60, 10, 30, id="upper")], "house", (1160, True, True)),
        # round 8: the house 3 ft above a detached shed, no spot grades, the ground not known / sloped
        "higher house, ground unknown": (unknown, higher, "house", (1100, False, True)),
        "higher house, sloped": (dict(unknown, ground_is_flat=False), higher, "house", (1100, False, True)),
        # the same house with its upper floor drawn as its own solid: the house still rests (cut at its own base,
        # never at the shed's), the upper floor doesn't: the yards ask (cut at the shed's base, 0 ft, the house
        # was empty at the ground and no yard asked)
        "higher house + upper, ground unknown": (unknown, higher + [upper], "house", (1260, True, True)),
        "higher house + upper, sloped": (dict(unknown, ground_is_flat=False), higher + [upper], "house",
                                         (1260, True, True)),
    }
    got, want = {}, {}
    for name, (facts, solids, main, expected) in cases.items():
        m = measure(site(RECT, *solids), dict(facts, **({"main_building": main} if main else {})))
        ba = m["building_area"]
        got[name] = (round(ba["value"]) if ba["value"] is not None else ba["reason"],
                     any(_walls_reading(m, n) is not None
                         for n in ("front_yard", "side_yard_smaller", "side_yard_larger", "rear_yard")),
                     m["front_yard"]["value"] is not None or bool(m["front_yard"]["readings"]))
        want[name] = expected
    assert got == want
    # and the walls at the ground are the house's own: 15 ft to the east lot line, the upper floor (11 ft) left out
    for facts in (unknown, dict(unknown, ground_is_flat=False)):
        m = measure(site(RECT, *higher, upper), dict(facts, main_building="house"))
        assert _walls_reading(m, "side_yard_larger") == pytest.approx(15.0), m["side_yard_larger"]


def test_every_stories_refusal_carries_its_code():
    """#15 round 7 (2): refusals were found by matching their words, so a reworded one silently stopped being a
    refusal. Each refusal stop (a count typed: its words name {typed}) is stories_<code>, and the measuring
    returns the code with it, for every one."""
    from model_measurement.places.ithaca_city.measure import REFUSALS
    from model_measurement.stops import STOPS
    typed = sorted(k[len("stories_"):] for k, v in STOPS.items() if "{typed}" in v)
    assert typed == sorted(REFUSALS)
    plain = box(10, 25, 35, 65, 0, 30, id="house")                    # 30 ft: 1 to 4 stories
    floors = [floor(10, 25, 35, 65, z0=10 * i, z1=10 * (i + 1), id=f"f{i}") for i in range(3)]
    cases = {"below_one": ([plain], 0), "above_drawn": ([plain], 5), "below_floors": (floors, 2)}
    assert sorted(cases) == typed
    for code, (solids, count) in cases.items():
        r = measure(site(RECT, *solids), {**FACTS, "stories": count})["stories"]
        assert r["value"] is None and r.get("stories_refused") == code, (code, r)
    assert "stories_refused" not in measure(site(RECT, plain), {**FACTS, "stories": 3})["stories"]


def test_a_short_shed_on_its_own_lower_ground_is_never_buried_under_the_houses_grade():
    """#15 review round 9 (P2): "wholly under the ground" still judged every solid against the main house's grade
    plane. A 5 ft shed on ground 6 ft lower, with its own spot grades at its walls, was "buried" (-6 to -1 under 0):
    the building area, the yards, the height and the envelope all stopped, in the wrong words. It is read on its own
    ground (ground_for). A solid with no spot grade of its own below the house is still refused as buried."""
    from model_measurement.places.ithaca_city.measure import envelope_grade
    spots = [[22.5, 39.5, 0], [22.5, 60.5, 0], [9.5, 50, 0], [35.5, 50, 0],               # the house's walls
             [22.5, 19.5, -6], [14.5, 26, -6], [30.5, 26, -6]]                            # the shed's
    house, shed = box(10, 40, 35, 60, 0, 30, id="house"), box(15, 20, 30, 32, -6, -1, id="shed")
    facts = {**FACTS, "ground_is_flat": None, "grade_elevation": None, "grade_points": spots, "main_building": "house"}
    m = measure(site(RECT, house, shed), facts)
    assert not [n for n, r in m.items() if "wholly under the ground" in (r.get("reason") or "")], m["building_area"]
    assert sorted(r["value"] for r in m["building_area"]["readings"]) == [680.0, 680.0] or \
        m["building_area"]["value"] == pytest.approx(680.0), m["building_area"]
    assert envelope_grade([house, shed], facts)[1] is None
    lost = box(15, 20, 30, 32, -6, -1, id="lost")                   # no spot grade of its own: never measured as if
    m = measure(site(RECT, house, lost), {**facts, "grade_points": spots[:4]})        # on the ground
    why = m["building_area"]["reason"] or ""
    assert m["building_area"]["value"] is None and not m["building_area"]["readings"], m["building_area"]
    assert "wholly under the ground" in why or "don't show the ground under the building" in why, why


def test_the_main_buildings_own_parts_are_read_against_its_grade_plane_never_their_own_corners():
    """#15 review round 10 (P2 x2, from round 9's fix): reading each solid on its own ground reached the main
    building's own parts too. (1) A lower part lying wholly below the grade plane passed the buried check against its
    own downhill corner, and the height showed a below-zero reading; (2) the ground cut was an average of the house's
    corners, not the §325-3 grade plane the height uses, so it fell on the wrong floor (500 at grade, a made-up
    overhang question). The main building and every solid joined to it are read against the grade plane; only a
    separate building is read on its own ground."""
    spots = [[22.5, 24.5, -6], [22.5, 65.5, 0], [35.5, 35, -1], [35.5, 55, 0], [9.5, 35, -1], [9.5, 55, 0]]
    facts = {**FACTS, "ground_is_flat": None, "grade_elevation": None, "grade_points": spots}
    under = measure(site(RECT, box(10, 25, 35, 65, -6, -2, id="low"), box(10, 25, 35, 45, -2, 30, id="up")),
                    {**facts, "main_building": "up"})
    height = under["building_height"]
    assert all(r["value"] >= 0 for r in height["readings"]) and (height["value"] is None or height["value"] >= 0)
    assert "wholly under the ground" in (height["reason"] or ""), height
    stepped = measure(site(RECT, box(10, 25, 35, 45, -6, -2, id="low"), box(10, 25, 35, 65, -2, 30, id="up")),
                      {**facts, "main_building": "up"})
    area = stepped["building_area"]
    assert area["value"] == pytest.approx(1000.0) or sorted(r["value"] for r in area["readings"]) == [1000.0, 1000.0], area
    assert "overhangs" not in (area["reason"] or ""), area
    # #18 review round 25: under #18 the cut shows in the yards' walls reading, not in coverage (from above)
    assert _walls_reading(stepped, "rear_yard") is None and stepped["rear_yard"]["value"] == pytest.approx(35.0), \
        stepped["rear_yard"]


# ---- flat ground assumed on a sloping lot (the sloped-lot fix, 2026-10-29) --------------------------------------

DRAWN = {k: v for k, v in FACTS.items() if k != "stories"}     # the stories read from the floors drawn


def _floors():
    return [floor(10, 25, 35, 65, 0, 10, id="f1"), floor(10, 25, 35, 65, 10, 20, id="f2"),
            floor(10, 25, 35, 65, 20, 30, id="f3")]


def test_assumed_flat_ground_on_a_sloping_lot_gives_height_and_stories_needs_review():
    """106 Ithaca Rd: the lookup's ground falls 14.2 ft, yet with flat ground assumed its 35'-0" house's height and 3
    stories were measured (a false pass at the limit: §325-3 measures from the grade plane). Now each waits, saying
    why, with what flat ground gives kept beside it (shown, never deciding)."""
    from model_measurement.stops import stop
    got = measure(site(RECT, *_floors()), {**DRAWN, "ground_assumed": "flat", "ground_fall": 14.2})
    for name, flat in (("building_height", 30.0), ("stories", 3)):
        assert got[name]["value"] is None and not got[name]["readings"], name
        assert got[name]["reason"] == stop("flat_sloped", fall="14.2") and got[name]["measured_as_is"] == flat
    assert got["building_height"]["reason"].startswith("the ground falls about 14.2 ft across the lot")
    assert got["building_area"]["value"] is not None and got["front_yard"]["value"] is not None   # the plan stands


def test_assumed_flat_ground_with_no_ground_looked_up_gives_needs_review():
    """No lookup ground at all (a lot by hand, the elevation service down): nothing shows the lot is flat."""
    got = measure(site(RECT, *_floors()), {**DRAWN, "ground_assumed": "flat"})
    assert got["building_height"]["value"] is None and got["stories"]["value"] is None
    assert "couldn't read this lot's ground levels in full" in got["building_height"]["reason"]


def test_a_level_looked_up_lot_and_stated_flat_ground_are_unchanged():
    """A fall under FLAT_FALL_FT (0.5 ft: lidar can't tell it from level), 0.0 included, and flat ground the
    architect stated (no ground_assumed) are measured as before; 0.5 ft itself is sloped."""
    from model_measurement.places.ithaca_city.measure import FLAT_FALL_FT
    assert FLAT_FALL_FT == 0.5
    for facts in ({**DRAWN, "ground_assumed": "flat", "ground_fall": 0.0},
                  {**DRAWN, "ground_assumed": "flat", "ground_fall": 0.4}, DRAWN):
        got = measure(site(RECT, *_floors()), facts)
        assert (got["building_height"]["value"], got["stories"]["value"]) == (30.0, 3), facts
    got = measure(site(RECT, *_floors()), {**DRAWN, "ground_assumed": "flat", "ground_fall": 0.5})
    assert got["building_height"]["value"] is None and got["stories"]["value"] is None


def test_a_story_the_6_ft_test_could_change_on_assumed_flat_ground_needs_review():
    """Z-01 (2026-12-17): §325-3 STORY counts a basement once the floor above is more than 6 ft above the grade
    plane. On ground only assumed flat (a fall under 0.5 ft, read as level), a floor block standing on it with the
    floor above within 6 ft + 0.5 ft could be a basement under real ground a few inches higher: the count needs
    review (R-2c's "stories >= 2" would otherwise pass a 1-story house plus a 6 ft cellar). A taller first story, or
    flat ground the architect stated, is counted as before."""
    from model_measurement.stops import stop
    low = [floor(10, 25, 35, 65, 0, 6.3, id="f1"), floor(10, 25, 35, 65, 6.3, 16.3, id="f2")]
    flat = {**DRAWN, "ground_assumed": "flat", "ground_fall": 0.2}
    got = measure(site(RECT, *low), flat)["stories"]
    assert got["value"] is None and got["measured_as_is"] == 2
    assert got["reason"] == stop("flat_story_near", what="f1", margin="0.5")
    assert measure(site(RECT, *low), DRAWN)["stories"]["value"] == 2                     # stated flat: counted
    assert measure(site(RECT, *_floors()), flat)["stories"]["value"] == 3                # a 10 ft first story


def test_a_fall_that_is_not_a_fall_never_reads_as_level():
    """Review round 2: measure() called directly (no fact_problems guard) with a NaN, negative or infinite fall
    read the lot as level (only `fall >= 0.5` was unsafe). Level is now only a fall shown to be 0 <= fall < 0.5."""
    from model_measurement.places.ithaca_city.measure import flat_assumption_unsafe
    from model_measurement.stops import stop
    for bad in (float("nan"), -1, -0.1, float("inf"), True, "0.0", None):
        assert flat_assumption_unsafe({"ground_assumed": "flat", "ground_fall": bad}) == stop("flat_unknown"), bad
    got = measure(site(RECT, *_floors()), {**DRAWN, "ground_assumed": "flat", "ground_fall": float("nan")})
    assert got["building_height"]["value"] is None and got["stories"]["value"] is None
    assert flat_assumption_unsafe({"ground_assumed": "flat", "ground_fall": 0.49}) is None


def test_existing_ground_keeps_its_own_reason_under_assumed_flat_ground():
    got = measure(site(RECT, *_floors()), {**DRAWN, "ground_assumed": "flat", "ground_fall": 14.2,
                                           "grade_is": "existing"})
    assert "existing" in got["building_height"]["reason"] and "falls about" not in got["building_height"]["reason"]


def test_a_ground_fall_must_be_feet():
    from model_measurement.project import fact_problems
    assert "ground_fall must be a number of feet, 0 or more" in fact_problems({**FACTS, "ground_fall": -1})
    assert "ground_fall must be a number of feet, 0 or more" in fact_problems({**FACTS, "ground_fall": "14"})
    assert not [p for p in fact_problems({**FACTS, "ground_fall": 0.0}) if "ground_fall" in p]


# ---- S-12: how the grade plane averages the walls (§325-3 GRADE PLANE; open question grade_plane#1) ----------------
# spot grades the architect states are the finished ground: the grade plane is measured from them (GOD-206: spots
# with nothing stated are the ground as it is, and leave height and stories to review)
SLOPED = {**FACTS, "ground_is_flat": None, "grade_elevation": None, "grade_is": "finished"}
GRADE_TAG = "grade_plane#1"


def _bay_house(top=38.0):
    """A 25 x 40 ft house with a 2 ft wide, 4 ft deep bay on its rear (uphill) wall, as a closed outline."""
    return prism([(10, 25), (35, 25), (35, 65), (23, 65), (23, 69), (21, 69), (21, 65), (10, 65)], 0, top)


# one spot grade at each wall: the street-side, east and west walls at 0, the rear walls and the bay's three at +6
BAY_SPOTS = [[22.5, 24, 0], [36, 45, 0], [9, 45, 0], [29, 66, 6], [24, 67, 6], [22, 70, 6], [20, 67, 6], [15, 66, 6]]


def test_a_small_bay_on_the_uphill_wall_never_passes_the_height_by_counting_as_much_as_a_long_wall():
    """S-12: every wall counting the same, the bay's three short walls (2 to 4 ft) count as much as the 40 ft side
    walls: the grade plane 3.75, the height 34.25 ft (under R-1b's 35). Each wall weighted by its length (the other
    reading research lists: grade_plane#1), the grade plane is 1.43 and the height 36.57 ft. The readings differ, so
    there is no value: the readings are shown, named, and the height needs review, never a pass at 34.25. Fails on
    revert (one reading only: the value 34.25)."""
    h = measure(site(RECT, _bay_house()), {**SLOPED, "grade_points": BAY_SPOTS})["building_height"]
    assert h["value"] is None and "how the grade plane averages" in h["reason"], h
    by = {r["named"][GRADE_TAG]: r["value"] for r in h["readings"]}
    assert by == {"simple_average_per_side": 34.25, "wall_length_weighted": pytest.approx(38 - 6 * 33 / 138, abs=1e-6)}
    assert max(by.values()) > 35.0


def test_an_l_shaped_house_on_a_cross_slope_is_read_both_ways():
    """Unlike the bay: no short walls, an L-shaped house (a 30 x 20 ft main block, a 12 x 18 ft wing) on ground
    falling about 8 ft from west to east, one spot grade at each of its six walls (lengths 30, 20, 18, 18, 12 and 38
    ft; levels 4, 0, 2, 5, 7 and 8 ft). Worked by hand: every wall the same, the grade plane is 26/6 = 4.33; by
    length, 662/136 = 4.87; the 30 ft flat roof is 25.67 or 25.13 ft above it. Two readings, named, no value."""
    outline = [(10, 20), (40, 20), (40, 40), (22, 40), (22, 58), (10, 58)]
    house = prism(outline, 0, 30)
    # walls in order: south (10,20)-(40,20) 30 ft; east (40,20)-(40,40) 20 ft; inner north (40,40)-(22,40) 18 ft;
    # wing east (22,40)-(22,58) 18 ft; north (22,58)-(10,58) 12 ft; west (10,58)-(10,20) 38 ft
    spots = [[25, 19, 4], [41, 30, 0], [31, 41, 2], [23, 49, 5], [16, 59, 7], [9, 39, 8]]
    levels, lengths = [4, 0, 2, 5, 7, 8], [30, 20, 18, 18, 12, 38]
    simple = sum(levels) / 6
    weighted = sum(a * n for a, n in zip(levels, lengths)) / sum(lengths)
    m = measure(site(RECT, house), {**SLOPED, "grade_points": spots, "stories": None})
    h = m["building_height"]
    by = {r["named"][GRADE_TAG]: r["value"] for r in h["readings"]}
    assert h["value"] is None
    assert by == {"simple_average_per_side": pytest.approx(30 - simple, abs=1e-6),
                  "wall_length_weighted": pytest.approx(30 - weighted, abs=1e-6)}


def test_level_ground_gives_one_value_unchanged():
    """Every spot grade at one level: both readings give the same grade plane, so the height is one value, with no
    readings and no question (and the measuring runs once)."""
    h = measure(site(RECT, _bay_house()), {**SLOPED, "grade_points": [[x, y, 2.0] for x, y, _ in BAY_SPOTS]})
    h = h["building_height"]
    assert h["value"] == 36.0 and h["readings"] == [] and h["reason"] is None


def test_an_answer_from_the_architects_picks_one_reading(monkeypatch):
    """An answer outranks both readings (interpretations.question): only that reading is measured, so the value is
    given. Simulated by the data's answer state."""
    from model_measurement.places.ithaca_city import measure as mod
    real = mod.law.question

    def answered(facts, entry, ids):
        if entry == "grade_plane":
            return {"tag": "grade_plane:answered", "state": "answered", "readings": ("wall_length_weighted",), "by": "x"}
        return real(facts, entry, ids)
    monkeypatch.setattr(mod.law, "question", answered)
    h = measure(site(RECT, _bay_house()), {**SLOPED, "grade_points": BAY_SPOTS})["building_height"]
    assert h["value"] == pytest.approx(38 - 6 * 33 / 138, abs=1e-6)


def test_with_the_question_gone_from_the_data_a_sloped_grade_plane_is_never_picked(monkeypatch):
    """The data no longer has the question (answered without naming a reading, or removed): where the readings
    differ the grade plane stops (law_missing), never one reading picked; level ground is still measured."""
    from model_measurement.places.ithaca_city import measure as mod
    real = mod.law.question
    monkeypatch.setattr(mod.law, "question", lambda f, e, i: {"tag": None, "state": "missing", "readings": (), "by": None}
                        if e == "grade_plane" else real(f, e, i))
    h = measure(site(RECT, _bay_house()), {**SLOPED, "grade_points": BAY_SPOTS})["building_height"]
    assert h["value"] is None and not h["readings"] and "no longer have how the grade plane is averaged" in h["reason"]
    h = measure(site(RECT, _bay_house()), {**SLOPED, "grade_points": [[x, y, 2.0] for x, y, _ in BAY_SPOTS]})
    assert h["building_height"]["value"] == 36.0


def test_the_envelope_grade_is_the_lower_reading():
    """Outside a measuring (the envelope's height plane, envelope_grade) the lower grade plane: the stricter for the
    height and the stories alike, so a starting building drawn from it passes under both readings."""
    from model_measurement.places.ithaca_city.measure import envelope_grade
    grade, why = envelope_grade([_bay_house()], {**SLOPED, "grade_points": BAY_SPOTS})
    assert why is None and grade == pytest.approx(6 * 33 / 138, abs=1e-6)


# --- GOD-268: a curved wall drawn in short pieces holds the grade plane ---------------------------------------------

def _bay(n, radius=8.0, start=0):
    """A 25 by 40 ft house, 34 ft tall, with a semicircular bay on its east wall drawn in `n` straight sides; its
    outline begun at its `start`th point (where a ring starts never matters)."""
    arc = [(35 + radius * math.sin(math.pi * i / n), 45 - radius * math.cos(math.pi * i / n)) for i in range(n + 1)]
    ring = [(10, 25), (35, 25)] + arc + [(35, 65), (10, 65)]
    return prism(ring[start:] + ring[:start], 0, 34, id="house")


AT_WALLS = [[22, 24, 0], [22, 66, 0], [9, 45, 0], [36, 30, 0], [36, 60, 0]]
SPOTS = {**FACTS, "ground_is_flat": None, "grade_elevation": None, "grade_is": "finished", "main_building": "house"}
SHORT = "is drawn in sides each 1 ft or shorter (a curved wall drawn in pieces)"


@pytest.mark.parametrize("start", [0, 2, 22, 65, 66], ids=["at_a_wall", "at_the_curves_start", "inside_the_curve",
                                                           "at_the_curves_last_piece", "at_the_curves_end"])
def test_a_curved_wall_in_short_pieces_holds_the_grade_plane(start):
    """GOD-268: the bay's 64 sides of 0.39 ft are no walls (each 1 ft or shorter), so the grade plane asked for no
    ground along it: with spot grades at the straight walls only, height measured 34.0 (a false pass, were the ground
    by the bay 10 ft lower). Held now, naming it, however the solid's faces are listed; height and stories both."""
    m = measure(site(RECT, _bay(64, start=start)), {**SPOTS, "grade_points": AT_WALLS})
    for key in ("building_height", "stories"):
        assert m[key]["value"] is None and SHORT in m[key]["reason"], (key, m[key])
    assert "about 25 ft long, on the building's east side" in m["building_height"]["reason"]


def test_a_curved_wall_on_a_building_of_several_solids_is_said_as_it_is():
    """Round 4 (the courtyard PR's skeptic): the curved bay drawn as its own solid against the house's east wall. The
    house alone measures; the house with its bay (the candidate building) held, but its reason was "place spot
    grades around every solid", which no spot can settle. The curved wall is said instead; still held."""
    arc = [(35 + 8 * math.sin(math.pi * i / 64), 45 - 8 * math.cos(math.pi * i / 64)) for i in range(65)]
    bay = prism(arc, 0, 34, id="bay")
    m = measure(site(RECT, box(10, 25, 35, 65, 0, 34), bay), {**SPOTS, "grade_points": AT_WALLS})
    for key in ("building_height", "stories"):
        assert m[key]["value"] is None and SHORT in m[key]["reason"], (key, m[key])
        assert "place spot grades around every solid" not in m[key]["reason"], (key, m[key])


def test_a_run_over_the_rings_start_is_found_whole_and_each_pieces_middle_is_read():
    """Round 1: the outline's union restarts every ring at one corner, so the guard is called directly here. A ring
    begun inside the bay finds the bay as one 25 ft stretch, never two pieces; and a 1 ft piece whose ends lie 2 ft
    from the walls while its middle lies 2.06 ft from them is held (each piece's middle is read, not its ends alone)."""
    from model_measurement.places.ithaca_city.measure import _short_stretches
    arc = [(35 + 8 * math.sin(math.pi * i / 64), 45 - 8 * math.cos(math.pi * i / 64)) for i in range(65)]
    ring = [(10, 25), (35, 25)] + arc + [(35, 65), (10, 65)]
    walls = [LineString([a, b]) for a, b in ([(10, 25), (35, 25)], [(35, 53), (35, 65)], [(35, 65), (10, 65)],
                                             [(10, 65), (10, 25)])]
    for start in (0, 20, 40):
        said = _short_stretches(Polygon(ring[start:] + ring[:start]), walls)
        assert "about 25 ft long, on the building's east side, is drawn" in said, (start, said)
    gap = Polygon([(0, 2), (1, 2), (1, 10), (0, 10)])
    beside = [LineString([(0, 0), (0, -10)]), LineString([(1, 0), (1, -10)]), LineString([(-1, 10.5), (2, 10.5)])]
    assert "about 1 ft long" in _short_stretches(gap, beside)


def test_a_curve_in_sides_over_1_ft_is_walls_as_before():
    """8 or 16 sides over 1 ft each are walls: each needs its own spot grade, as before (no spot: off the walls)."""
    for n in (8, 16):
        m = measure(site(RECT, _bay(n)), {**SPOTS, "grade_points": AT_WALLS})["building_height"]
        assert m["value"] is None and "walls without one" in m["reason"] and SHORT not in m["reason"], m


@pytest.mark.parametrize("ring", [
    [(10, 25), (35, 25), (35, 45), (35.5, 45), (35.5, 65), (10, 65)],                       # a 6 in jog
    [(10, 25), (35, 25), (35, 45), (35.67, 45), (35.67, 45.67), (35, 45.67), (35, 65), (10, 65)],   # an 8 in bump-out
    [(10, 25), (35, 25)] + [(35, 25 + 0.5 * i) for i in range(1, 80)] + [(35, 65), (10, 65)],  # a wall in 0.5 ft pieces
    [(10, 25), (35, 25), (35, 44.1), (35.9, 44.1), (35.9, 65), (10, 65)][:2]
    + [(35, 25 + 0.5 * i) for i in range(1, 39)] + [(35.9, 44.1), (35.9, 65), (10, 65)],          # a 0.9 ft step, pieces
    [(10, 25), (34, 25)] + [(34 + math.sin(math.pi / 2 * i / 8), 26 - math.cos(math.pi / 2 * i / 8)) for i in range(9)]
    + [(35, 65), (10, 65)],                                                   # a corner rounded to 1 ft radius
], ids=["jog", "bump_out", "straight_wall_in_pieces", "step_in_short_pieces", "rounded_corner"])
def test_short_sides_within_2_ft_of_the_walls_are_measured_as_before(ring):
    """Short sides whose every point lies within 2 ft of a wall (a single short jog, a bump-out 8 in across, a
    0.9 ft step, a corner rounded to 1 ft, a straight wall drawn in 6 in pieces) are ground the walls beside them
    stand for, as before (on the 422 Auburn Ave permit model, such notches of about 1 ft): the house measures 34 ft
    from its spot grades at the walls."""
    spots = [[22, 24, 0], [22, 66, 0], [9, 45, 0], [37, 35, 0], [37, 55, 0]]
    m = measure(site(RECT, prism(ring, 0, 34, id="house")), {**SPOTS, "grade_points": spots})["building_height"]
    assert m["value"] == 34.0, m


def test_a_curved_courtyard_wall_in_short_pieces_holds_too():
    """GOD-268: an inner ring (a round courtyard 10 ft across, drawn in 48 sides of 0.65 ft) is no bypass: held, said
    to be in a courtyard. A small square courtyard measures as before."""
    outer = [(10, 25), (35, 25), (35, 65), (10, 65)]
    hole = [(22.5 + 5 * math.cos(2 * math.pi * i / 48), 45 + 5 * math.sin(2 * math.pi * i / 48)) for i in range(48)]

    from model_measurement.places.ithaca_city.measure import _short_stretches
    walls = [LineString([a, b]) for a, b in zip(outer, outer[1:] + outer[:1])]
    assert "in a courtyard" in _short_stretches(Polygon(outer, [hole]), walls)
    assert _short_stretches(Polygon(outer, [[(20, 40), (25, 40), (25, 50), (20, 50)]]), walls) is None
    # a hairline gap left between two solids, against a wall: within 2 ft of it, nothing held
    assert _short_stretches(Polygon(outer, [[(11, 40), (11.4, 40), (11.4, 40.4), (11, 40.4)]]), walls) is None
    # a hairline gap deep inside (spanning under 1 ft), and a courtyard with a 6 in jog in its wall (beside that wall:
    # the 422 Auburn Ave permit model's courtyards): nothing held
    assert _short_stretches(Polygon(outer, [[(22, 44), (22.4, 44), (22.4, 44.4), (22, 44.4)]]), walls) is None
    jogged = [(18, 38), (27, 38), (27, 45), (26.5, 45), (26.5, 52), (18, 52)]
    assert _short_stretches(Polygon(outer, [jogged]), walls) is None


def test_a_round_part_beside_another_with_walls_holds():
    """GOD-268: an outline in two parts, one with walls and one wholly of short sides (a round tower 6 ft across
    standing apart), never lets the round part through because the other has walls; a post 6 in across, spanning
    no wall's length, holds nothing."""
    from shapely.geometry import MultiPolygon
    from model_measurement.places.ithaca_city.measure import _short_stretches
    box_ = Polygon([(10, 25), (35, 25), (35, 65), (10, 65)])
    tower = Polygon([(45 + 3 * math.cos(2 * math.pi * i / 40), 45 + 3 * math.sin(2 * math.pi * i / 40)) for i in range(40)])
    post = Polygon([(45, 45), (45.5, 45), (45.5, 45.5), (45, 45.5)])
    walls = [LineString([a, b]) for a, b in zip(box_.exterior.coords, box_.exterior.coords[1:])]
    assert "on the building's east side" in _short_stretches(MultiPolygon([box_, tower]), walls)
    assert _short_stretches(MultiPolygon([box_, post]), walls) is None          # a post 6 in across: no wall at all


def _court_house():
    """A 25 by 40 ft house, 34 ft tall, around a 9 by 20 ft courtyard (x 18 to 27, y 35 to 55): one solid, its floor
    and roof faces with the courtyard as their hole, its courtyard walls faces of their own."""
    house = prism([(10, 25), (35, 25), (35, 65), (10, 65)], 0, 34)
    court = [(18, 35), (27, 35), (27, 55), (18, 55)]
    for f in house["faces"][:2]:
        f["holes"] = [[[x, y, f["points"][0][2]] for x, y in court]]
    house["faces"] += [{"points": [[*court[k], 0], [*court[(k + 1) % 4], 0], [*court[(k + 1) % 4], 34], [*court[k], 34]]}
                       for k in range(4)]
    return [house]


OUTSIDE = [[22, 24, 0], [22, 66, 0], [9, 45, 0], [36, 45, 0]]
COURT = [[22.5, 36, 0], [22.5, 54, 0], [19, 45, 0], [26, 45, 0]]     # one by each courtyard wall


COURTYARD = ("the building has a courtyard (about 9 by 20 ft, in the building's middle): whether a courtyard's ground "
             "counts in the grade plane is an open question for the architects, and which spot grades stand for a "
             "courtyard's walls Gordium can't yet tell, so the grade plane isn't measured")


@pytest.mark.parametrize("spots", [OUTSIDE, OUTSIDE + COURT, OUTSIDE + COURT[:3] + [[26, 45, -10]],
                                   OUTSIDE + [[x, y, 2] for x, y, _ in COURT]],
                         ids=["outside_only", "every_courtyard_wall", "a_courtyard_spot_lower", "courtyard_higher"])
def test_a_courtyard_holds_the_grade_plane_whatever_spots_are_given(spots):
    """GOD-269: the grade plane read the outside walls only, so a courtyard's ground was never asked for, and a
    courtyard 10 ft lower measured the same 34.0 (a false pass, were the courtyard's walls sides of the building:
    grade_plane#3). Which spots stand for a courtyard's walls Gordium can't yet tell for certain (review rounds 2 and
    3 each found a new way to get it wrong: a spot under an eave, one across a thin wing to the next courtyard), so
    a courtyard holds height and stories at review, however many spots it has and whatever their levels."""
    m = measure(site(RECT, *_court_house()), {**SPOTS, "grade_points": spots})
    for key in ("building_height", "stories"):
        assert m[key]["value"] is None and COURTYARD in m[key]["reason"], (key, m[key])


def test_a_courtyard_closed_by_separate_solids_is_said_as_a_courtyard():
    """Round 4: four wings drawn as their own solids round a courtyard. The main wing alone measures; the building of
    all four holds, and its reason named the courtyard's spots as missing ("place spot grades around every solid"),
    which no spot can settle. The courtyard is said instead."""
    wings = [prism(r, 0, 34, id=n) for n, r in (("house", [(10, 25), (35, 25), (35, 35), (10, 35)]),
                                               ("north", [(10, 55), (35, 55), (35, 65), (10, 65)]),
                                               ("west", [(10, 35), (18, 35), (18, 55), (10, 55)]),
                                               ("east", [(27, 35), (35, 35), (35, 55), (27, 55)]))]
    spots = OUTSIDE + COURT + [[22, 34, 0], [22, 56, 0], [17, 45, 0], [28, 45, 0], [9, 30, 0], [36, 30, 0]]
    m = measure(site(RECT, *wings), {**SPOTS, "grade_points": spots})
    for key in ("building_height", "stories"):
        assert m[key]["value"] is None and "the building has a courtyard (about 9 by 20 ft" in m[key]["reason"], (key, m[key])
        assert "place spot grades around every solid" not in m[key]["reason"], (key, m[key])


def test_the_largest_of_several_courtyards_is_named():
    """GOD-269: two courtyards (9 by 8 and 9 by 10 ft): the larger named, with how many there are."""
    from model_measurement.places.ithaca_city.measure import _grade_from_points
    house = prism([(10, 25), (35, 25), (35, 65), (10, 65)], 0, 34)
    small, large = [(18, 30), (27, 30), (27, 38), (18, 38)], [(18, 50), (27, 50), (27, 60), (18, 60)]
    for f in house["faces"][:2]:
        f["holes"] = [[[x, y, f["points"][0][2]] for x, y in c] for c in (small, large)]
    grade, why = _grade_from_points([house], OUTSIDE)
    assert grade is None and "a courtyard (about 9 by 10 ft, toward the building's north, the largest of 2)" in why, why


def test_flat_ground_and_an_open_sided_courtyard_measure_as_before():
    """GOD-269: flat ground is flat everywhere, the courtyard too: never held for it. A courtyard open on one side
    (a U) is no hole: its walls are the outline's own, read from the spots by them as before."""
    m = measure(site(RECT, *_court_house()), {**FACTS, "main_building": "house"})
    assert m["building_height"]["value"] == 34.0 and m["stories"]["value"] is not None, m["building_height"]
    u = prism([(10, 25), (35, 25), (35, 65), (27, 65), (27, 45), (18, 45), (18, 65), (10, 65)], 0, 34, id="house")
    spots = [[22, 24, 0], [9, 45, 0], [36, 45, 0], [31, 66, 0], [14, 66, 0], [26, 55, 0], [19, 55, 0], [22.5, 46, 0]]
    m = measure(site(RECT, u), {**SPOTS, "grade_points": spots})
    assert m["building_height"]["value"] == 34.0, m["building_height"]


def test_a_hairline_gap_between_solids_is_no_courtyard():
    """GOD-269: a hole 1 ft across or less (a gap left between solids drawn apart) is no courtyard: nothing asked."""
    from model_measurement.places.ithaca_city.measure import _courtyards
    outer = [(10, 25), (35, 25), (35, 65), (10, 65)]
    assert _courtyards(Polygon(outer, [[(20, 30), (20.33, 30), (20.33, 58), (20, 58)]])) == []
    assert _courtyards(Polygon(outer, [[(20, 30), (21, 30), (21, 58), (20, 58)]])) == []
    assert len(_courtyards(Polygon(outer, [[(20, 30), (21.2, 30), (21.2, 58), (20, 58)]]))) == 1


@pytest.mark.parametrize("ground", [
    {"ground_is_flat": None, "grade_elevation": None},                       # no ground given
    {"ground_is_flat": None, "grade_elevation": None, "grade_is": "existing", "grade_from": "spot"},  # existing ground
    {},                                                                      # flat ground given: the drawing still bounds it
])
def test_a_geometry_error_never_lets_a_typed_story_count_stand(monkeypatch, ground):
    """A typed story count stands only within what the drawing allows and once the ground is known (_stories_whole:
    missing on no grade before it reads the count; ground_not_finished replaces it). A geometry error shows neither,
    so the count keeps the geometry error's review, never the bare typed value a zoning story limit would pass on (it
    did: the guard put every stated fact back, stories too, a ground bypass). Facts the drawing doesn't bound still stand."""
    import shapely

    from model_measurement.places.ithaca_city import measure as m

    def broken(building):
        raise shapely.errors.GEOSException("TopologyException: side location conflict at 1 2")
    monkeypatch.setattr(m, "_projection_now", broken)
    facts = {**FACTS, **ground, "stories": 2, "dwelling_units": 1}
    facts = {k: v for k, v in facts.items() if v is not None}
    got = measure(site(RECT, box(10, 25, 35, 65, 0, 30, id="house")), facts)
    assert got["stories"]["value"] is None
    assert got["stories"]["geometry_error"] and "geometry couldn't be worked out" in got["stories"]["reason"]
    assert got["dwelling_units"]["value"] == 1           # a stated fact no drawing bounds still stands
    # the ADU's story count is measured, never a stated fact the guard puts back (no host sends one), so it too waits
    adu = measure(site(RECT, box(10, 25, 35, 65, 0, 30, id="house"), box(5, 75, 20, 90, 0, 12, id="adu")),
                  {**facts, "accessory_dwelling_unit": True, "adu_detached": True, "adu_building": "adu"})
    assert adu["adu_stories"]["value"] is None and adu["adu_stories"]["geometry_error"]
    assert "adu_stories" not in m.STATED
    # independently of DRAWING_BOUND: every stated fact that is a story count or a height is drawing-bound, so one
    # added to STATED later can't be put back by the guard without its review (review: the set read against itself)
    assert {n for n in m.STATED if "stor" in n or "height" in n} <= m.DRAWING_BOUND
    # without the geometry error, the typed count stands within what the drawing allows (the guard alone held it)
    if not ground:
        monkeypatch.undo()
        assert measure(site(RECT, box(10, 25, 35, 65, 0, 30, id="house")), facts)["stories"]["value"] == 2
