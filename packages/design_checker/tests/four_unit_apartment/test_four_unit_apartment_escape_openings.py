"""The four-unit apartment's Building Code eval (test_data/test_sites/new_york/ithaca_city/four_unit_apartment):
emergency escape and rescue openings, where required (section group 8a). The building, its fixtures and its stated
ground are in four_unit_case.py and conftest.py beside this file."""

import sys
from pathlib import Path

from design_checker import egress, present

sys.path.insert(0, str(Path(__file__).resolve().parent))   # four_unit_case beside this file
from four_unit_case import _check, build, FLAT  # noqa: E402


# ---- section group 8a (2026-11-26): emergency escape and rescue openings, where required ------------------------------

ESCAPE = "general.bc_1031_2_escape_opening_where_required"


def test_escape_openings_as_sent_and_with_one_room_stated_a_sleeping_room(got):
    """Before: each apartment is one room said not to be a sleeping room, so no sleeping room is read and 1031.2's rule
    needs review (a dwelling's bedrooms aren't drawn), never a pass. After, one apartment stated a sleeping room (the
    description gives no openings): it is read and linked to its story, Level 1 with two exits. A story's two exits
    alone don't show the room's occupants reach two (group 8a review round 1); its routes may: its one door opens into
    the corridor, which reaches both stair enclosures. As sent, the stairs' doors to outside aren't marked exterior
    exit doors (each stair may discharge back through the corridor, 1028.1) and the building doesn't state that no
    corridor is within a dwelling unit, so the one-exit question stays open and the rule needs review, never a pass.
    With both stated, it isn't on a story "with only one exit or access to only one exit" (1031.2 item 1), so Group
    R-2 asks it no escape opening: the row passes, saying the door and the exits it reaches; only that rule's rows
    change. With the east stair unmarked (one exit), it doesn't pass."""
    assert got["results"][ESCAPE] == present.REVIEW
    assert [r["outcome"] for r in got["rows"] if r["rule"] == ESCAPE] == [present.REVIEW]
    desc = build.interior_of()
    desc["rooms"][0]["sleeping"] = True
    stated = _check(desc, egress.measure_routes(desc, ground=FLAT))
    rows = [r for r in stated["rows"] if r["rule"] == ESCAPE]
    assert [(r["id"], r["outcome"]) for r in rows] == [(desc["rooms"][0]["id"] + " (sleeping room)", present.REVIEW)]
    assert {k for k in got["results"] if stated["results"][k] != got["results"][k]} == set()
    part = next(p for p in stated["interior"]["parts"]["sleeping_room"] if p["id"] == rows[0]["id"])
    assert "sleeping_room_story_one_exit" not in part["measures"]
    for d in desc["doors"]:                              # the stairs' doors out marked; no corridor within a unit
        if d["id"] in ("L1WO", "L1EO"):
            d["exit_kind"], d["exit_id"] = "exterior_at_discharge", next(x for x in d["sides"] if x != "outside")
    desc["building"] = {**(desc.get("building") or {}), "corridors_within_dwelling_units": False}
    marked = _check(desc, egress.measure_routes(desc, ground=FLAT))
    rows = [r for r in marked["rows"] if r["rule"] == ESCAPE]
    assert [r["outcome"] for r in rows] == ["pass"], rows
    part = next(p for p in marked["interior"]["parts"]["sleeping_room"] if p["id"] == rows[0]["id"])
    assert part["measures"]["sleeping_room_story_one_exit"] is False
    assert part["more"]["exits_reached"] == {"L1DS": ["L1SE", "L1SW"]}
    for d in desc["doors"]:                              # the east stair not an exit: one exit on the story
        if d.get("exit_id") == "L1SE":
            d.pop("exit_kind"), d.pop("exit_id")
    one = _check(desc, egress.measure_routes(desc, ground=FLAT))
    assert [r["outcome"] for r in one["rows"] if r["rule"] == ESCAPE] != ["pass"]


SIZES = ("general.bc_1031_3_1_escape_opening_min_area", "general.bc_1031_3_2_escape_opening_min_height",
         "general.bc_1031_3_2_escape_opening_min_width", "general.bc_1031_3_3_escape_opening_max_sill_height",
         "general.bc_1031_4_escape_door_swinging_or_sliding",
         # section group 8c: the area-well rules, per opening the same way
         "general.bc_1031_5_area_well_required", "general.bc_1031_5_1_area_well_min_projection",
         "general.bc_1031_5_1_area_well_min_width", "general.bc_1031_5_1_area_well_allows_full_opening",
         "general.bc_1031_5_2_area_well_ladder_over_44", "general.bc_1031_5_2_1_area_well_ladder",
         "general.bc_1031_5_2_2_area_well_steps")


def test_escape_opening_sizes_as_sent_and_with_the_openings_stated_none(got):
    """Section group 8b. Before: the description gives no openings, so they aren't read and each of the five rules
    needs review, never a pass. After, the openings stated none: no opening to size, each not applicable (1031.2's own
    rule asks for one), and only these five change, and 1015.8's (no window either: section group 7f)."""
    assert {got["results"][k] for k in SIZES} == {present.REVIEW}
    desc = build.interior_of()
    desc["openings"] = []
    stated = _check(desc, egress.measure_routes(desc, ground=FLAT))
    assert {stated["results"][k] for k in SIZES} == {"not_applicable"}
    changed = {k for k in got["results"] if stated["results"][k] != got["results"][k]}
    assert changed == set(SIZES) | {"general.bc_1015_8_window_openings"}
    assert stated["results"]["general.bc_1015_8_window_openings"] == "not_applicable"
