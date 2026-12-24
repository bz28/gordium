"""The four-unit apartment's Building Code eval (test_data/test_sites/new_york/ithaca_city/four_unit_apartment): doors:
size (section group 6a), kind and swing (6b), panic and fire exit hardware (6e). The building, its fixtures and its
stated ground are in four_unit_case.py and conftest.py beside this file."""

import sys
from pathlib import Path

from design_checker import egress, present

sys.path.insert(0, str(Path(__file__).resolve().parent))   # four_unit_case beside this file
from four_unit_case import _check, build, FLAT  # noqa: E402


# ---- section group 6a (2026-11-25): door size, 1010.1.1, from each door's maker's stated clear opening ----------------

WIDTH, HEIGHT = "general.bc_1010_1_1_door_width", "general.bc_1010_1_1_door_height"


def test_door_size_as_sent_and_with_each_doors_leaves_stated(got):
    """Before: the door width rule needs review on every door (34 in, but how many leaves isn't stated: a pair's
    one leaf must give 32 in), the height complies on every door (80 in, the maker's stated clear height). After,
    every door stated to have one leaf: the width complies too, and nothing else changes."""
    assert got["results"][WIDTH] == present.REVIEW and got["results"][HEIGHT] == "pass"
    rows = [r for r in got["rows"] if r["rule"] in (WIDTH, HEIGHT)]
    assert len(rows) == 20 and {r["values"].get("moe_door_clear_width") for r in rows if r["rule"] == WIDTH} == {34}
    desc = build.interior_of()
    for d in desc["doors"]:
        d["leaves"] = 1
    stated = _check(desc, egress.measure_routes(desc, ground=FLAT))
    assert stated["results"][WIDTH] == "pass" and stated["results"][HEIGHT] == "pass"
    assert {k for k in got["results"] if stated["results"][k] != got["results"][k]} == {WIDTH}


def test_a_door_with_no_stated_clear_opening_is_never_sized_from_its_leaf(got):
    """The hard condition through the whole check: one door's maker's clear opening taken away (its plan, the routes'
    figure, kept), both its size rows need review, never a pass on its 36 by 84 in leaf or its plan width; the rule's
    answer with it."""
    desc = build.interior_of()
    for d in desc["doors"]:
        d["leaves"] = 1
    desc["doors"][0].pop("stated_clear")
    stated = _check(desc, egress.measure_routes(desc, ground=FLAT))
    mine = [r for r in stated["rows"] if r["rule"] in (WIDTH, HEIGHT) and r["id"] == desc["doors"][0]["id"]]
    assert len(mine) == 2 and {r["outcome"] for r in mine} == {"needs_review"}
    assert stated["results"][WIDTH] == present.REVIEW and stated["results"][HEIGHT] == present.REVIEW


def test_a_door_on_a_test_stamp_is_never_sized_from_its_made_up_size(got):
    """GOD-74 live re-check: a door type stamped by the Revit trial's Record houses (a made-up size, not an
    architect's) gave "Door clear width at least 32 in (BCNYS 1010.1.1): complies". The add-in says so (`test_stamp`),
    and both size rows need review, naming the test stamp, never a pass; the same door without it complies."""
    desc = build.interior_of()
    for d in desc["doors"]:
        d["leaves"] = 1
    door = desc["doors"][0]
    sized = _check(desc, egress.measure_routes(desc, ground=FLAT))
    assert {r["outcome"] for r in sized["rows"] if r["rule"] in (WIDTH, HEIGHT) and r["id"] == door["id"]} == {"pass"}
    door["stated_clear"] = {**door["stated_clear"], "test_stamp": True}
    stamped = _check(desc, egress.measure_routes(desc, ground=FLAT))
    mine = [r for r in stamped["rows"] if r["rule"] in (WIDTH, HEIGHT) and r["id"] == door["id"]]
    assert len(mine) == 2 and {r["outcome"] for r in mine} == {"needs_review"}
    assert all("test stamp" in str(r) for r in mine), mine
    assert stamped["results"][WIDTH] == present.REVIEW and stamped["results"][HEIGHT] == present.REVIEW


# ---- section group 6b (2026-11-25): door kind and swing --------------------------------------------------------------

KIND, SWING = "general.bc_1010_1_2_door_types", "general.bc_1010_1_2_1_direction_of_swing"


def _unmarked_doors_out(desc):
    """The stairs' outside doors (L1WO, L1EO) as the eval first drew them: not marked exits (an unmarked door to outside
    may be a patio's or roof's way in, review rounds 5 to 7)."""
    for d in desc["doors"]:
        if d["id"] in ("L1WO", "L1EO"):
            d.pop("exit_kind", None), d.pop("exit_id", None)
    return desc


def test_door_swing_as_sent_and_with_each_doors_swing_stated(got):
    """Before: every door is side-hinged, so 1010.1.2's flag sets it aside, and the swing rule needs review (the side
    each swings into isn't stated). After, each stated to swing into the side egress travel goes into (the corridor
    from an apartment, the stair from the corridor, outside from the stair) with no occupied outdoor areas stated:
    every door complies (Level 1's stair doors and outside doors on their doors out derived from the model, saying so:
    unmarked and not derived, either may be a way in, review rounds 5 to 7), and nothing else changes; the other way round, it needs review (how many each door serves isn't worked out, so
    under 50 can't be ruled out), never a pass and never a fail. (Merge train 2: main's form again, the stairs' doors
    out unmarked as the eval draws them, derived as their stairs' discharge (#357): fix/derived-door-swing reads egress
    out through them, and into the stairs through Level 1's corridor doors, as for marked doors, saying the reading.)"""
    assert got["results"][KIND] == "not_applicable" and got["results"][SWING] == present.REVIEW
    desc = build.interior_of()
    for d in desc["doors"]:
        d["swings_into"] = d["sides"][1]
    stated = _check(desc, egress.measure_routes(desc, ground=FLAT))
    assert stated["results"][SWING] == present.REVIEW     # round 1: the stairs' outside doors may lead in from a patio
    desc["building"] = {**desc["building"], "occupied_outdoor_areas": False}
    stated = _check(desc, egress.measure_routes(desc, ground=FLAT))
    # review rounds 5 and 6 read the stairs' outside doors, unmarked, as not known; derived as the stairs' discharge
    # from the model at the ground stated (#357; fix/derived-door-swing, the coordinator), egress runs out through
    # them and into the stairs through Level 1's corridor doors: every door complies, those four saying the reading
    rows = {r["id"]: r for r in stated["rows"] if r["rule"] == SWING}
    assert {k for k, r in rows.items() if r["outcome"] != "pass"} == set()
    assert all("worked out from the model" in str(rows[k].get("rests_on")) for k in ("L1WO", "L1EO", "L1W", "L1E"))
    assert stated["results"][SWING] == "pass"
    assert {k for k in got["results"] if stated["results"][k] != got["results"][k]} == {
        "general.bc_1004_7_outdoor_areas", "general.bc_903_2_1_6_assembly_on_roofs",     # Chapter 9 part b's too
        SWING}                                                                          # (each door's stated now)
    for d in desc["doors"]:
        d["swings_into"] = d["sides"][0]
    wrong = _check(desc, egress.measure_routes(desc, ground=FLAT))
    assert wrong["results"][SWING] == present.REVIEW
    assert {r["outcome"] for r in wrong["rows"] if r["rule"] == SWING} == {present.REVIEW}


def test_a_stair_that_may_discharge_through_the_corridor_never_passes_on_its_door_swinging_in(got):
    """Review round 1 of group 6b (F2): with the west stair's outside door gone, Level 1's corridor door into it may be
    its discharge (1028.1: through a lobby or corridor), so egress may run out of the stair through it: a door
    swinging into the stair needs review there, never a pass. Level 2's, with no door to outside on its story, once
    passed as leading into the stair; with its door out gone the stair isn't traced (#355), and a door into an untraced
    stair swings no known way (#364: the stair may bring people down through it), so it needs review too (merge train 3:
    #364's own CI failed here)."""
    desc = build.interior_of()
    desc["doors"] = [d for d in desc["doors"] if d["id"] != "L1WO"]
    desc["building"] = {**desc["building"], "occupied_outdoor_areas": False}
    for d in desc["doors"]:
        d["swings_into"] = d["sides"][1]
    stated = _check(desc, egress.measure_routes(desc, ground=FLAT))
    rows = {r["id"]: r["outcome"] for r in stated["rows"] if r["rule"] == SWING}
    assert rows["L1W"] == present.REVIEW and stated["results"][SWING] == present.REVIEW
    assert rows["L2W"] == present.REVIEW                  # its stair untraced (#364), never a pass
    assert rows["L2E"] == "pass"                          # the east stair, traced by its door out, as before


def test_a_door_to_outside_asks_whether_the_occupants_use_outdoor_areas(got):
    """Review round 2 of group 6b (P3): a door to outside that isn't an exit may be an occupied patio's or roof's way in
    (1004.7): its swing row asks the building's fact, which has a Revit mark (Gordium: Occupied outdoor areas), beside
    marking the door an exit where it is one (round 7: an unmarked door to outside is never taken as leading out)."""
    from design_checker import ui_data
    desc = _unmarked_doors_out(build.interior_of())                   # the stairs' doors out unmarked (the eval
    plain = _check(desc, egress.measure_routes(desc, ground=FLAT))                    # marks them: no question there)
    for d in desc["doors"]:
        d["swings_into"] = d["sides"][1]
    for case in (_check(desc, egress.measure_routes(desc, ground=FLAT)), plain):        # swings stated; nothing stated
        items = [i for i in case["items"] if i.get("rule") == SWING and i["status"] == present.REVIEW
                 and "outside door" in i["name"]]
        assert len(items) == 2
        for i in items:
            asks = [ui_data._from_cause(c, "means_of_egress_door") for c in i.get("causes") or []]
            assert "building.occupied_outdoor_areas" in {a.get("field") for a in asks}, i["name"]
# ---- section group 6e (2026-11-26): panic and fire exit hardware ------------------------------------------------------

PANIC = "general.bc_1010_2_8_panic_hardware"


def test_panic_hardware_as_sent_and_with_each_doors_hardware_stated(got):
    """Before: 1010.2.8 doesn't apply on any door, its hardware not stated: it asks panic or fire exit hardware only
    in Group H, and in Groups A and E where a room serves 50 or more, and the building is one group, R-2 (a
    classification settles it, the code's own words: never "met as stated", the coordinator's decision of 2026-11-30;
    not a pass, nothing of the door being checked: the 2026-12-21 correctness audit). After, every door stated latched
    by an ordinary latch: still it doesn't apply, and nothing else changes; 1010.2.8.1's refrigeration rooms need
    review (special egress spaces not stated), and 1010.2.13's controlled egress (Groups I-1 and I-2) doesn't apply."""
    assert got["results"][PANIC] == "not_applicable"
    rows = [r for r in got["rows"] if r["rule"] == PANIC]
    assert len(rows) == 10 and {r["outcome"] for r in rows} == {"not_applicable"}
    assert got["results"]["general.bc_1010_2_8_1_refrigeration_machinery_rooms"] == present.REVIEW
    assert got["results"]["general.bc_1010_2_13_controlled_egress"] == "not_applicable"
    desc = build.interior_of()
    for d in desc["doors"]:
        d["hardware"] = "latch"
    stated = _check(desc, egress.measure_routes(desc, ground=FLAT))
    assert {r["outcome"] for r in stated["rows"] if r["rule"] == PANIC} == {"not_applicable"}
    assert {k for k in got["results"] if stated["results"][k] != got["results"][k]} == set()
