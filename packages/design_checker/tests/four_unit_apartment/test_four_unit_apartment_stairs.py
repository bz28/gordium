"""The four-unit apartment's Building Code eval (test_data/test_sites/new_york/ithaca_city/four_unit_apartment): Section
1011's stairs and the readings of the stairs (section group 7c, #279). The building, its fixtures and its stated ground
are in four_unit_case.py and conftest.py beside this file."""

import copy
import sys
from pathlib import Path

from design_checker import egress, present

sys.path.insert(0, str(Path(__file__).resolve().parent))   # four_unit_case beside this file
from four_unit_case import ALLOWED, build, FLAT, VALUES  # noqa: E402
from rule_format.rulebook import REPO, load  # noqa: E402

# every rule of Section 1011, and those on each flight (`for_each: stair`): GOD-132 brought the rest of the section in,
# so the counts come from the rulebook, never a number edited by hand
RULES_1011 = {r["id"]: r for r in load(REPO / "regulations/jurisdictions/new_york/new_york_state_building/"
                                       "5_building_code_rules/drafted/general.yaml")["rules"]
              if r["id"].startswith("general.bc_1011_")}
STAIR_1011 = {k for k, r in RULES_1011.items() if r.get("for_each") == "stair"}


# ---- section group 7c (2026-11-26): Section 1011's stairs --------------------------------------------------------------

def test_its_stairs_are_not_described_so_every_stair_line_needs_review(got):
    """Before: no rule read a stair. After: Section 1011's seven rules and two flags each give one line, and the
    apartment's two stairs aren't described (its 9 by 6 ft enclosures can't hold a code-sized stair), so no flight is
    read and every line needs review, never a pass; nothing else changes (expected.yaml holds every other line as it
    was)."""
    stair = {k: v for k, v in got["results"].items() if k.startswith("general.bc_1011_")}
    assert len(stair) == len(RULES_1011) and set(stair.values()) == {present.REVIEW}   # (GOD-132: every 1011 rule)
    assert got["interior"]["parts"]["stair"] is None


def test_no_stairs_on_its_upper_storys_walls_with_no_rooms_yet_never_sets_the_stair_rules_aside(laws):
    """#279's merge review: with Section 1011's rules live, the apartment drawn with Level 2's exterior walls but its
    rooms on Level 1 only (upper rooms not placed yet) and "no stairs" once had every stair rule not applicable. A
    story's exterior walls (`story_outlines`) are a floor too: "no stairs" isn't taken, every 1011 rule needs
    review, and each stair row says why. Its walls on Level 1 alone, the claim stands."""
    desc = build.interior_of()
    desc["stairs"] = []
    desc["rooms"] = [r for r in desc["rooms"] if r["level"] == "L1"]
    ids = {r["id"] for r in desc["rooms"]}
    desc["doors"] = [d for d in desc["doors"] if all(v in ids or v is None for v in (d.get("from_room"), d.get("to_room")))]
    got = egress.check(laws, copy.deepcopy(desc), VALUES, ALLOWED, ground=FLAT)
    stair = {k: v for k, v in got["results"].items() if k.startswith("general.bc_1011_")}
    # (GOD-132: the rest of Section 1011 brought in, each its own row: 9 then, all 1011's rules counted now)
    assert len(stair) == len([r for r in RULES_1011]) and set(stair.values()) == {present.REVIEW}, stair
    assert any("exterior walls are on 2 levels" in p for p in got["interior"]["problems"]), got["interior"]["problems"]
    one = dict(desc, story_outlines=[o for o in desc["story_outlines"] if o["level"] == "L1"])
    got = egress.check(laws, one, VALUES, ALLOWED, ground=FLAT)
    # each flight's rules: none drawn, so not applicable; the building's own 1011 flags (the stairway to the roof,
    # alternating tread devices, ship's ladders, ladders: GOD-132) are a person's check whatever the stairs
    assert {got["results"][k] for k in STAIR_1011} == {"not_applicable"}
    assert {got["results"][k] for k in set(RULES_1011) - STAIR_1011} <= {"needs_review", "not_applicable"}


def test_the_escape_openings_reading_never_says_no_stairs_and_the_stairs_reading_still_does(got, laws):
    """The escape openings' reading (egress._escape_openings) measured the drawing with "stairs: []" forced in, which
    since #279 is checked against the floors: the apartment (two levels, its stairs not described) got a needs-review
    line "the model says there are no stairs, yet its rooms are on 2 levels", noise from a reading that gives no
    stairs. It now leaves the stairs and guards out: the apartment as sent has no such line, nor the stairs and
    guards' "weren't read" twice; stated "no stairs", the stairs' own reading still says it, once."""
    said = lambda answer: [i for i in answer["items"] if "the model says there are no stairs" in (i.get("reason") or "")]
    assert not said(got)
    escape = egress._escape_openings(build.interior_of())
    assert not any("stairs" in p or "guards" in p for p in escape["problems"]), escape["problems"]
    desc = build.interior_of()
    desc["stairs"] = []
    stated = egress.check(laws, desc, VALUES, ALLOWED, ground=FLAT)
    assert len(said(stated)) == 1, [i["reason"] for i in said(stated)]
    assert {v for k, v in stated["results"].items() if k.startswith("general.bc_1011_")} == {present.REVIEW}


def test_the_building_codes_stairs_reading_reads_no_stairs_against_the_ground_within_its_own_half_inch(laws):
    """Ground-fix review round 3 (skeptic A): the Building Code's stairs are read with BCNYS 1010.1.4's and 1010.1.6's
    1/2 in either way (egress._stairs_and_guards passes BUILDING_LANDING), never the house code's 8 1/4 in. The
    apartment cut to Level 1 with "no stairs" and one opening whose ground is 4.8 in below the floor: every 1011
    rule needs review (with the house bounds it was set aside); the ground 0.4 in below, the claim stands."""
    desc = build.interior_of()
    desc["stairs"] = []
    desc["rooms"] = [r for r in desc["rooms"] if r["level"] == "L1"]
    ids = {r["id"] for r in desc["rooms"]}
    desc["doors"] = [d for d in desc["doors"] if all(v in ids or v is None for v in (d.get("from_room"), d.get("to_room")))]
    desc["story_outlines"] = [o for o in desc["story_outlines"] if o["level"] == "L1"]
    per_in = {"ft": 1 / 12, "in": 1, "mm": 25.4, "m": 0.0254}[desc["units"]]
    floor = next(lv["elevation"] for lv in desc["levels"] if lv["id"] == "L1")

    def stair_results(ground_in):
        d = copy.deepcopy(desc)
        d["openings"] = [{"id": "probe_w", "name": "Probe", "escape": False, "ground_outside": floor + ground_in * per_in}]
        got = egress.check(laws, d, VALUES, ALLOWED, ground=FLAT)
        # each flight's 1011 rules (GOD-132: the building's own 1011 flags are a person's check whatever the stairs)
        return {got["results"][k] for k in STAIR_1011}, got["interior"]["problems"]
    results, problems = stair_results(-4.8)
    assert results == {present.REVIEW} and any("more than 1/2 in above the ground" in p for p in problems), problems
    assert stair_results(-0.4)[0] == {"not_applicable"}
