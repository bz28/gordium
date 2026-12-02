"""A story's enclosed areas with no Room, said together (interior/enclosed.py; the enclosed-areas PR, 2026-12-02):
Europa's 111 such areas gave 1,332 needs-review rows, one per area and rule. Where a story has two or more, the routes
give one space and one corridor that may be one for all of them, the house measuring one sleeping room that may be one,
and the story one stop: every row about them needs review as each area's did (never a pass, never a fail, never "none"),
the reason giving the count, the sizes and the one-tick way out. One area alone is said as before."""

import copy
import sys
from pathlib import Path

from model_measurement.interior import enclosed, measure as measure_interior
from model_measurement.interior.stops import Stop as InteriorStop
from model_measurement.routes import measure
from model_measurement.routes.stops import Stop
from rule_format import parts as part_rules
from rule_format.rulebook import REPO, load

sys.path.insert(0, str(Path(__file__).parent))           # the layouts beside this file (pytest's importlib mode)
from routes_layouts import room_on_corridor  # noqa: E402
from test_interior_measures import base  # noqa: E402

TOGETHER_KEYS = {"unknown_spaces_story", "maybe_kind_story"}
CHAPTERS = REPO / "regulations/jurisdictions/new_york/new_york_state_building/5_building_code_rules/drafted/general"
AREAS = [{"id": "a1", "name": "Area 1", "level": "L1", "area_sq_ft": 1.4},
         {"id": "a2", "name": "Area 2", "level": "L1", "area_sq_ft": 121.2},
         {"id": "a3", "name": "Area 3", "level": "L1", "area_sq_ft": 8.7}]


def _rule(rid):
    return next(r for f in ("chapter_09.yaml", "chapter_10.yaml") for r in load(CHAPTERS / f)["rules"] if r["id"] == rid)


def test_the_sizes_said_together():
    assert enclosed.sizes(AREAS) == " (1.4 to 121 sq ft)"
    assert enclosed.sizes(AREAS[:1]) == " (1.4 sq ft)"
    assert enclosed.sizes([{"id": "x"}, {"id": "y", "area_sq_ft": "big"}]) == ""       # no figure: none said


def test_a_storys_areas_are_one_space_and_one_corridor_and_one_stop_every_row_needing_review():
    d = room_on_corridor()
    d["unknown_spaces"] = copy.deepcopy(AREAS)
    got = measure(d)
    maybe = [(p["id"], p["maybe"]) for k in ("space", "corridor") for p in got["parts"][k] if "maybe" in p]
    words = Stop("maybe_kind_story", n=3, name="Level 1", sizes=" (1.4 to 121 sq ft)", kind="space").reason
    assert maybe == [("L1 (enclosed areas)", words),
                     ("L1 (enclosed areas) (as a corridor)", words.replace("may be a space", "may be a corridor"))]
    story = got["parts"]["story"][0]
    said = Stop("unknown_spaces_story", n=3, name="Level 1", sizes=" (1.4 to 121 sq ft)").reason
    assert said in story["not_measured"]["egress_travel_distance"]
    assert "Area 1" not in story["not_measured"]["egress_travel_distance"]            # one stop, never one each
    for rid in ("general.bc_1023_2_exit_enclosure_walls_rating", "general.bc_table_1020_3_corridor_width",
                "general.bc_1006_2_1_two_exits"):
        rows = [r for r in part_rules.rows(_rule(rid), got["parts"], {"occupancy_group": "B"}, {})
                if (r.get("id") or "").startswith("L1 (enclosed areas)")]
        assert len(rows) == 1 and rows[0]["outcome"] == "needs_review", rid
        assert part_rules.rule_result(part_rules.rows(_rule(rid), got["parts"], {"occupancy_group": "B"}, {})) \
            != "pass", rid


def test_one_area_alone_is_said_as_before():
    d = room_on_corridor()
    d["unknown_spaces"] = copy.deepcopy(AREAS[:1])
    got = measure(d)
    assert [p["id"] for p in got["parts"]["space"] if "maybe" in p] == ["a1"]
    assert Stop("unknown_space", name="Area 1").reason in got["parts"]["story"][0]["not_measured"]["egress_travel_distance"]


def test_the_house_reads_one_sleeping_room_that_may_be_one_and_its_openings_sit_in_it():
    h = base()
    for r in h["rooms"]:
        r["level"] = "L1"
    h["levels"] = [{"id": "L1", "name": "Level 1", "elevation": 0}]
    h["unknown_spaces"] = copy.deepcopy(AREAS)
    opening = next(o for o in h["openings"] if o.get("escape"))
    opening["room"] = "a2"                                  # an escape opening in one of them
    got = measure_interior(h)
    maybe = [p for p in got["parts"]["sleeping_room"] if "maybe" in p]
    assert [(p["id"], p["maybe"]) for p in maybe] == [
        ("L1 (enclosed areas)", InteriorStop("unknown_spaces_story", n=3, name="Level 1", sizes=" (1.4 to 121 sq ft)").reason)]
    assert maybe[0]["more"]["enclosed_areas"] == ["a1", "a2", "a3"]
    sat = next(p for p in got["parts"]["emergency_escape_opening"] if p["id"] == opening["id"])
    assert sat["within"] == "L1 (enclosed areas)"
    house = REPO / "regulations/jurisdictions/new_york/new_york_state/5_building_code_rules/drafted/general.yaml"
    rule = next(r for r in load(house)["rules"] if r["id"] == "general.r319_1_sleeping_room_escape_opening_operable")
    rows = [r for r in part_rules.rows(rule, got["parts"], {}, {}) if (r.get("within") or {}).get("id") == "L1 (enclosed areas)"]
    assert rows and {r["outcome"] for r in rows} == {"needs_review"}


def test_review_round_1():
    """Review round 1 of the enclosed-areas PR: a `levels` that isn't a list never crashes; sizes are said only where
    every area gives one (never a range that reads as all of them); the words and the part say where the areas are
    (each listed with its place in Mark for egress, their names kept); and a door beside a grouped area names the
    story's areas, never the area's raw id."""
    h = base()
    for r in h["rooms"]:
        r["level"] = "L1"
    h["unknown_spaces"] = copy.deepcopy(AREAS)
    for bad in (5, True, {"id": "L1"}):
        h["levels"] = bad
        measure_interior(h)                                                    # never a crash
    assert enclosed.sizes([AREAS[0], {"id": "x", "name": "no size"}]) == ""
    d = room_on_corridor()
    d["unknown_spaces"] = copy.deepcopy(AREAS)
    got = measure(d)
    space = next(p for p in got["parts"]["space"] if p["id"] == "L1 (enclosed areas)")
    assert space["more"]["enclosed_area_names"] == ["Area 1", "Area 2", "Area 3"]
    assert space["maybe"].endswith("each is listed with its place in Mark for egress)")
    from model_measurement.routes.doors import enclosure_sides
    door = {"id": "dz", "name": "Door Z", "within": "L1", "measures": {}, "not_measured": {},
            "more": {"sides": ["a1", "r"]}}
    enclosure_sides([door], got["parts"]["space"], got["parts"]["corridor"])
    said = " ".join(str(v) for v in door["not_measured"].values())
    assert "a1" not in said.split() and "3 enclosed areas with no Room on Level 1" in said


def test_review_round_2():
    """Review round 2: an area whose id a room (or another area) shares is never said together, so the measuring's
    "two parts have the id" still holds that room's rows at review; and the change-of-occupancy house's enclosed areas
    get the same one card."""
    d = room_on_corridor()
    d["unknown_spaces"] = [{"id": "r", "name": "Area R", "level": "L1"}, {"id": "a2", "name": "Area 2", "level": "L1"},
                           {"id": "a3", "name": "Area 3", "level": "L1"}]
    got = measure(d)
    ids = [p["id"] for p in got["parts"]["space"]]
    assert ids.count("r") == 2 and "L1 (enclosed areas)" in ids              # r alone; a2 and a3 together
    rule = _rule("general.bc_1003_2_ceiling_height") if any(
        r["id"] == "general.bc_1003_2_ceiling_height" for f in ("chapter_10.yaml",) for r in load(CHAPTERS / f)["rules"]) \
        else _rule("general.bc_1023_2_exit_enclosure_walls_rating")
    rows = part_rules.rows(rule, got["parts"], {"occupancy_group": "B"}, {})
    assert any(r["outcome"] == "needs_review" and "two parts have the id 'r'" in (r.get("reason") or "") for r in rows)
    from model_measurement.interior.work_area import occupancy_rooms
    h = base()
    h["unknown_spaces"] = copy.deepcopy(AREAS)
    occ = [p for p in occupancy_rooms(h) or [] if p.get("maybe")]
    assert occ and all(p["more"].get("enclosed_areas") for p in occ)


def test_review_round_3():
    """Review round 3: an area id shared across two stories is kept apart in the routes too (the floor's stops and the
    house measuring already read it building-wide), so "two parts have the id" still holds; the story stop and the
    routes' part count the same areas; and in the house, an area sharing a sleeping room's id never takes that room's
    escape opening (R319.1 needs review, never "no emergency escape opening")."""
    d = room_on_corridor()
    d["levels"].append({"id": "L2", "name": "Level 2", "elevation": 12})
    d["unknown_spaces"] = [{"id": "x", "name": "X1", "level": "L1"}, {"id": "y", "name": "Y1", "level": "L1"},
                           {"id": "x", "name": "X2", "level": "L2"}, {"id": "w", "name": "W2", "level": "L2"}]
    got = measure(d)
    ids = [p["id"] for p in got["parts"]["space"]]
    assert ids.count("x") == 2 and "L1 (enclosed areas)" not in ids and "L2 (enclosed areas)" not in ids
    rows = part_rules.rows(_rule("general.bc_1006_2_1_two_exits"), got["parts"], {"occupancy_group": "B"}, {})
    assert any("two parts have the id 'x'" in (r.get("reason") or "") for r in rows)
    d["unknown_spaces"] += [{"id": "z", "name": "Z1", "level": "L1"}]   # L1: y and z together, x on its own
    got = measure(d)
    l1 = next(p for p in got["parts"]["space"] if p["id"] == "L1 (enclosed areas)")
    assert l1["more"]["enclosed_areas"] == ["y", "z"]
    story = next(s for s in got["parts"]["story"] if s["id"] == "L1")
    said = story["not_measured"]["egress_travel_distance"]
    assert "2 enclosed areas on Level 1" in said and Stop("unknown_space", name="X1").reason in said
    h = base()
    for r in h["rooms"]:
        r["level"] = "L1"
    h["levels"] = [{"id": "L1", "name": "Level 1", "elevation": 0}]
    bed = next(r for r in h["rooms"] if r.get("sleeping"))
    opening = next(o for o in h["openings"] if o.get("escape") and o.get("room") == bed["id"])
    h["unknown_spaces"] = [{"id": bed["id"], "name": "Area B", "level": "L1"},
                           {"id": "a2", "name": "Area 2", "level": "L1"}, {"id": "a3", "name": "Area 3", "level": "L1"}]
    parts = measure_interior(h)["parts"]
    assert [p["id"] for p in parts["sleeping_room"]].count(bed["id"]) == 2
    assert next(p for p in parts["emergency_escape_opening"] if p["id"] == opening["id"])["within"] == bed["id"]
    house = REPO / "regulations/jurisdictions/new_york/new_york_state/5_building_code_rules/drafted/general.yaml"
    rule = next(r for r in load(house)["rules"] if r["id"] == "general.r319_1_sleeping_room_escape_opening_operable")
    assert part_rules.rule_result(part_rules.rows(rule, parts, {}, {})) == "needs_review"


def test_review_round_4():
    """Review round 4: an area whose id a door, an opening or a level shares (every part's id is one across every kind)
    is kept on its own, so "two parts have the id" still holds; and the routes read a porch's id too, as the house does."""
    d = room_on_corridor()
    door = d["doors"][0]["id"]
    d["unknown_spaces"] = [{"id": door, "name": "Area D", "level": "L1"}, {"id": "L1", "name": "Area L", "level": "L1"},
                           {"id": "a2", "name": "Area 2", "level": "L1"}, {"id": "a3", "name": "Area 3", "level": "L1"}]
    got = measure(d)
    ids = [p["id"] for p in got["parts"]["space"]]
    assert door in ids and "L1" in ids                                     # each on its own
    l1 = next(p for p in got["parts"]["space"] if p["id"] == "L1 (enclosed areas)")
    assert l1["more"]["enclosed_areas"] == ["a2", "a3"]
    porch = copy.deepcopy(d["rooms"][0])
    porch.update(id="p", name="Porch", function="porch")
    porch.pop("use", None)
    d["rooms"].append(porch)
    d["unknown_spaces"] = [{"id": "p", "name": "Area P", "level": "L1"}, {"id": "a2", "name": "Area 2", "level": "L1"},
                           {"id": "a3", "name": "Area 3", "level": "L1"}]
    got = measure(d)
    assert "p" in [p["id"] for p in got["parts"]["space"]]                 # the porch's id: kept apart, as the house
    assert enclosed.alone({"rooms": [{"id": "r"}], "unknown_spaces": [{"id": "a"}, {"id": "d"}, {"id": "L1"}],
                           "doors": [{"id": "d"}], "levels": [{"id": "L1"}], "all_levels": [{"id": "L1"}]}) == {"d", "L1"}
