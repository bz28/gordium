"""The four-unit apartment's story areas where a room lies outside the story's outline (GOD-173): the story's building
area and gross floor area are measured from its outlines, so where the inner outline doesn't hold a room, an area limit
(Table 506.2's allowable area per story, 508.2.3's accessory limit) reads an area that may be too small. Neither area is
given then, and every rule reading one needs review, naming the room; never a pass on the outline's area alone."""

import sys
from pathlib import Path

from design_checker import egress, outline_areas
from model_measurement.routes import OUTSIDE_UNREAD, ROOMS_ON_NO_STORY, ROOMS_OUTSIDE, ROOMS_SHAPE_UNREAD

sys.path.insert(0, str(Path(__file__).resolve().parent))   # four_unit_case beside this file
from four_unit_case import ALLOWED, FLAT, VALUES, build  # noqa: E402

AREA_ROW = "general.bc_table_506_2_r2_sm"           # R-2, sprinklered (NFPA 13), two stories: VB's 7,000 + 0.75 x 7,000
ACCESSORY_ROW = "general.bc_508_2_3_accessory_area"
# what makes Table 506.2's row give a verdict: an NFPA 13 system (its sm column), Type VB, the two stories stated, and no
# covered area without walls (else the row waits on it)
FACTS = {"sprinkler_system": "nfpa_13", "stories_above_grade_plane": 2, "construction_type": "VB",
         "unwalled_covered_areas": False}


def _check(top: float | None = None) -> dict:
    """The building with FACTS stated; Level 1's outlines ending at `top` ft (30 as built) where given."""
    desc = build.interior_of()
    desc["building"] = {**(desc.get("building") or {}), **FACTS}
    if top is not None:
        l1 = next(o for o in desc["story_outlines"] if o["level"] == "L1")
        l1["inner"] = [[0, 0], [60, 0], [60, top], [0, top]]
        l1["outer"] = [[-0.5, -0.5], [60.5, -0.5], [60.5, top + 0.5], [-0.5, top + 0.5]]
    return egress.check(egress.laws("regulations/jurisdictions/new_york/ithaca_city"), desc, VALUES, ALLOWED,
                        ground=FLAT)


def _rows(got: dict, rule: str) -> dict:
    return {r["id"]: r for r in got["rows"] if r["rule"] == rule}


def test_with_every_room_inside_the_outline_the_area_per_story_passes():
    """The control: as built (each story 60 by 30 ft, 1,800 sq ft inside its walls, far under 12,250), Table 506.2's
    row passes on both stories, reading the measured area."""
    got = _check()
    rows = _rows(got, AREA_ROW)
    assert {k: r["outcome"] for k, r in rows.items()} == {"L1": "pass", "L2": "pass"}
    stories = {s["id"]: s for s in got["interior"]["parts"]["story"]}
    assert all(ROOMS_OUTSIDE not in (s.get("more") or {}) for s in stories.values())
    assert all(s["readings"]["story_building_area"] for s in stories.values())


def test_a_room_outside_the_outline_sends_the_area_rules_to_review_naming_it():
    """Level 1's outline drawn 2 ft short of its north wall (to 28 ft): the north rooms lie partly outside it, so the
    outline's 1,680 sq ft isn't the story's area. Table 506.2's row would pass on it (far under 12,250); it needs review
    instead, saying which rooms, and 508.2.3's row doesn't read the gross floor area. Level 2, drawn whole, still
    passes."""
    got = _check(28.0)
    stories = {s["id"]: s for s in got["interior"]["parts"]["story"]}
    outside = stories["L1"]["more"][ROOMS_OUTSIDE]
    assert "Apartment North L1" in outside, outside
    for m in outline_areas.AREAS:
        assert m not in stories["L1"]["measures"] and m not in (stories["L1"].get("readings") or {}), m
        assert stories["L1"]["not_measured"][m] == outline_areas.words(outside), m
    rows = _rows(got, AREA_ROW)
    assert rows["L1"]["outcome"] == "needs_review", rows["L1"]
    assert "Apartment North L1" in rows["L1"]["line"] and "outside the story's inner outline" in rows["L1"]["line"]
    assert rows["L2"]["outcome"] == "pass", rows["L2"]
    accessory = _rows(got, ACCESSORY_ROW)["L1"]
    assert accessory["outcome"] == "needs_review" and accessory["values"].get("story_gross_floor_area") is None
    assert "Apartment North L1" in accessory["line"]
    # the occupant loads were worked out before the areas were withheld: the story's load says the rooms lie outside
    # (GOD-172's words, given only where the gross floor area was there to read), never that it isn't measured
    load = stories["L1"]["not_measured"]["story_occupant_load"]
    assert load.startswith("a room or enclosed space (Apartment North L1) lies partly or wholly outside the story's "
                           "inner outline"), load


def test_the_areas_are_withheld_only_where_a_room_lies_outside():
    """withhold on its own: a story naming rooms outside loses both areas (a value and two readings), its reason
    naming the first three and how many more; one whose comparison couldn't be read says so; one with none keeps
    them."""
    def story(outside):
        return {"id": "L", "measures": {"story_gross_floor_area": 100.0}, "not_measured": {"story_building_area": "x"},
                "readings": {"story_building_area": [{"value": 100.0}, {"value": 110.0}]},
                "more": {ROOMS_OUTSIDE: outside} if outside is not None else {}}
    parts = {"story": [story(["a", "b", "c", "d"]), story(OUTSIDE_UNREAD), story(None)]}
    outline_areas.withhold(parts)
    named, unread, kept = parts["story"]
    for s in (named, unread):
        assert not s["measures"] and not s["readings"]
    assert named["not_measured"]["story_building_area"].startswith(
        "rooms or enclosed spaces (a, b, c and 1 more) lie partly or wholly outside")
    assert "check where they are drawn" in named["not_measured"]["story_building_area"]
    assert named["not_measured"]["story_gross_floor_area"] == named["not_measured"]["story_building_area"]
    assert unread["not_measured"]["story_gross_floor_area"].startswith(OUTSIDE_UNREAD + ", so the story's area, measured from that outline")
    assert kept["measures"] == {"story_gross_floor_area": 100.0} and len(kept["readings"]["story_building_area"]) == 2
    one = {"story": [story(["a"])]}
    outline_areas.withhold(one)
    assert one["story"][0]["not_measured"]["story_gross_floor_area"].startswith("a room or enclosed space (a) lies partly")
    assert "check where it is drawn" in one["story"][0]["not_measured"]["story_gross_floor_area"]
    # a room whose shape isn't read (GOD-173 round 1): withheld too, named; with rooms outside as well, both said
    shape = story(None)
    shape["more"][ROOMS_SHAPE_UNREAD] = ["s"]
    both = story(["a"])
    both["more"][ROOMS_SHAPE_UNREAD] = ["s", "t"]
    two = {"story": [shape, both]}
    outline_areas.withhold(two)
    assert not shape["measures"] and not shape["readings"]
    assert shape["not_measured"]["story_building_area"].startswith("a room or enclosed space (s) has no outline that can be read")
    assert "whether the story's inner outline holds it isn't known" in shape["not_measured"]["story_building_area"]
    said = both["not_measured"]["story_gross_floor_area"]
    assert said.startswith("a room or enclosed space (a) lies partly") and "holds them" in said
    assert "; rooms or enclosed spaces (s, t) have no outline that can be read" in said


def test_a_room_whose_shape_isnt_read_sends_the_area_rules_to_review_naming_it():
    """The skeptics' case (GOD-173 review round 1): Apartment North L1's floor drawn as a self-crossing outline reaching
    10 ft past the north wall. The routes can't read it, so where it lies isn't known: the outline's 1,800 sq ft may not
    be the story's area. Table 506.2's row needs review, saying the room's shape isn't read, never a pass. A room
    left with no floor outline at all goes the same way."""
    for floor in ([[0, 18.5], [60, 40], [60, 18.5], [0, 40]], None):
        desc = build.interior_of()
        desc["building"] = {**(desc.get("building") or {}), **FACTS}
        north = next(r for r in desc["rooms"] if r["id"] == "L1N")
        if floor is None:
            north.pop("floor")
        else:
            north["floor"] = floor
        got = egress.check(egress.laws("regulations/jurisdictions/new_york/ithaca_city"), desc, VALUES, ALLOWED,
                           ground=FLAT)
        l1 = next(s for s in got["interior"]["parts"]["story"] if s["id"] == "L1")
        assert l1["more"].get(ROOMS_SHAPE_UNREAD) == ["Apartment North L1"], floor
        assert not l1["more"].get(ROOMS_OUTSIDE), floor
        row = _rows(got, AREA_ROW)["L1"]
        assert row["outcome"] == "needs_review", (floor, row)
        assert "(Apartment North L1) has no outline that can be read" in row["line"], row["line"]


def test_an_enclosed_space_with_no_room_drawn_in_it_is_checked_against_the_outline_too():
    """GOD-173 review round 2 (both skeptics): an enclosed space with no room drawn in it is part of the story. One
    drawn north of Level 1's outline (y 31 to 51 ft) is outside it; one sent with no outline may lie anywhere. Either
    way Table 506.2's row needs review, naming the space; never a pass on the outline's 1,800 sq ft."""
    for outline, signal in (([[10, 31], [30, 31], [30, 51], [10, 51]], ROOMS_OUTSIDE), (None, ROOMS_SHAPE_UNREAD)):
        desc = build.interior_of()
        desc["building"] = {**(desc.get("building") or {}), **FACTS}
        space = {"id": "U1", "name": "Shed L1", "level": "L1", "area_sq_ft": 400}
        if outline is not None:
            space["outline"] = outline
        desc["unknown_spaces"] = [space]
        got = egress.check(egress.laws("regulations/jurisdictions/new_york/ithaca_city"), desc, VALUES, ALLOWED,
                           ground=FLAT)
        l1 = next(s for s in got["interior"]["parts"]["story"] if s["id"] == "L1")
        assert l1["more"].get(signal) == ["Shed L1"], (signal, l1["more"].get(ROOMS_OUTSIDE),
                                                      l1["more"].get(ROOMS_SHAPE_UNREAD))
        row = _rows(got, AREA_ROW)["L1"]
        assert row["outcome"] == "needs_review" and "Shed L1" in row["line"], (signal, row)
        assert l1["more"][outline_areas.WITHHELD]["story_gross_floor_area"] == 1800.0


def test_a_room_or_space_on_no_story_sends_every_storys_area_rules_to_review_naming_it():
    """GOD-173 review round 5 (the coordinator's, 2 skeptics): a room or enclosed space on no story never reaches a
    story's outline check, so Table 506.2 passed on both stories. An enclosed space sent with no level (the Revit
    reader leaves it out when its level isn't one of the model's), Apartment North L1 on level L9, or with no level:
    every story's row needs review, naming it, and the outline's figure is kept aside (WITHHELD), never a pass."""
    def shed(desc):
        desc["unknown_spaces"] = [{"id": "U1", "name": "Shed", "area_sq_ft": 400}]
        return "Shed"

    def level(value):
        def move(desc):
            north = next(r for r in desc["rooms"] if r["id"] == "L1N")
            if value is None:
                north.pop("level")
            else:
                north["level"] = value
            return "Apartment North L1"
        return move

    for change in (shed, level("L9"), level(None)):
        desc = build.interior_of()
        desc["building"] = {**(desc.get("building") or {}), **FACTS}
        name = change(desc)
        got = egress.check(egress.laws("regulations/jurisdictions/new_york/ithaca_city"), desc, VALUES, ALLOWED,
                           ground=FLAT)
        rows = _rows(got, AREA_ROW)
        assert set(rows) == {"L1", "L2"}, (name, rows)
        for sid, row in rows.items():
            assert row["outcome"] == "needs_review", (name, sid, row)
            assert f"({name}) is on no story of the building" in row["line"], (name, row["line"])
        for s in got["interior"]["parts"]["story"]:
            assert s["more"].get(ROOMS_ON_NO_STORY) == [name], (name, s["more"].get(ROOMS_ON_NO_STORY))
            assert s["more"][outline_areas.WITHHELD]["story_gross_floor_area"] == 1800.0, name


def test_a_story_with_no_outline_keeps_its_own_reason_beside_a_room_on_no_story():
    """GOD-173 review round 6: Level 1 sent with no outline, and Apartment North L2 with no level. Level 1's areas
    were never measured from an outline, so they keep their own reason (no outline is given for it), never "measured
    from that outline"; Level 2's are withheld naming the room. Both stories' area rows need review."""
    desc = build.interior_of()
    desc["building"] = {**(desc.get("building") or {}), **FACTS}
    desc["story_outlines"] = [o for o in desc["story_outlines"] if o["level"] != "L1"]
    next(r for r in desc["rooms"] if r["id"] == "L2N").pop("level")
    got = egress.check(egress.laws("regulations/jurisdictions/new_york/ithaca_city"), desc, VALUES, ALLOWED,
                       ground=FLAT)
    stories = {s["id"]: s for s in got["interior"]["parts"]["story"]}
    for m in outline_areas.AREAS:
        own = stories["L1"]["not_measured"][m]
        assert "measured from that outline" not in own and "is on no story" not in own, (m, own)
        assert "(Apartment North L2) is on no story" in stories["L2"]["not_measured"][m], m
    assert {k: r["outcome"] for k, r in _rows(got, AREA_ROW).items()} == {"L1": "needs_review", "L2": "needs_review"}


def test_rooms_the_floor_reading_didnt_place_on_their_story_arent_said_to_have_no_level():
    """GOD-173 review round 6: two rooms sent with one id (the floor reading stops before placing rooms). Each is on
    a story's level, so neither is named on no story: the reading's own reason stands, never advice to give a level
    it has."""
    desc = build.interior_of()
    north = next(r for r in desc["rooms"] if r["id"] == "L1N")
    north["id"] = "L1S"
    parts = egress.measure_routes(desc, ground=FLAT)["parts"]
    for s in parts.get("story") or []:
        assert not (s.get("more") or {}).get(ROOMS_ON_NO_STORY), s["more"].get(ROOMS_ON_NO_STORY)
