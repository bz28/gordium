"""The four-unit apartment's Building Code eval (test_data/test_sites/new_york/ithaca_city/four_unit_apartment): the
building as sent, against its hand-worked expected.yaml: the Building Code governs, every rule's answer and the story
figures are the hand-worked ones, the occupant loads come from each room's function, and every flag is its own line. The
building, its fixtures and its stated ground are in four_unit_case.py and conftest.py beside this file."""

import copy
import math
import re
import sys
from pathlib import Path

import pytest

from design_checker import code_scope, egress, present
from rule_format.rulebook import REPO, load

sys.path.insert(0, str(Path(__file__).resolve().parent))   # four_unit_case beside this file
from four_unit_case import _check, ALLOWED, build, FLAT, NO_MALL, VALUES  # noqa: E402


def test_the_building_code_governs_it(got, expected):
    assert [s["title"] for s in got["sections"]] == ["Egress (NY State Building Code 2025)"]
    which = egress.which_code(got)
    assert {k: which[k] for k in ("code", "title", "why")} == expected["which_code"]
    assert which["code"] == code_scope.BUILDING


def test_every_rules_answer_is_the_hand_worked_one(got, expected):
    assert got["results"] == expected["results"]
    assert got["sections"][0]["state"] == expected["state"]


def test_the_story_figures_are_the_hand_worked_ones(got, expected):
    stories = got["interior"]["parts"]["story"]
    assert [s["id"] for s in stories] == ["L1", "L2"]
    for s in stories:
        assert s["measures"]["story_exit_count"] == expected["stories"]["story_exit_count"]
        assert s["measures"]["exit_remoteness_ratio"] == pytest.approx(41 / math.hypot(61, 31), abs=1e-9)
        assert round(s["measures"]["exit_remoteness_ratio"], 4) == expected["stories"]["exit_remoteness_ratio"]
    rows = [r for r in got["rows"] if r["rule"] == "general.bc_1007_1_1_remoteness"]
    assert [(r["id"], r["outcome"]) for r in rows] == [("L1", "pass"), ("L2", "pass")]
    assert all(p["measures"]["space_exit_count"] == expected["spaces"]["space_exit_count"]   # the apartments' (a stair
               for p in got["interior"]["parts"]["space"]                                   # room is an exit itself:
               if p["measures"].get("space_is_exit") is not True)                            # its door out counts too)


def test_the_r2_story_rows_wait_only_on_whether_its_units_are_dwelling_units(routes, got):
    """Group 3 review round 12 (2026-11-25): what expected.yaml says of the R-2 story rows and 508.2.3 holds. The
    story's occupant load is at most 500 at both readings (so its two exits satisfy either table), and stating the
    R-2 is of dwelling units settles Table 1006.3.4(1)'s row on both stories; 508.2.3 reads the story's measured gross
    floor area (1,800 sq ft) and its net's bounds (GOD-129: 0 sf surely occupied, the stairs not ruled out of any
    room; 1,380 sf, the two apartments). As sent it needs review: whether the building has covered areas with no
    walls (a carport, parking under the floor above, outside the story's outline) isn't stated (#596's review, F2);
    stated No, it passes on 0 sf of accessory occupancies."""
    from model_measurement.routes.stops import STOPS
    for s in got["interior"]["parts"]["story"]:
        values = [r["value"] for r in s["readings"]["story_occupant_load"]]
        assert len(values) == 2 and max(values) <= 500 and s["measures"]["story_gross_floor_area"] == pytest.approx(1800)
        assert s["not_measured"]["story_accessory_area"] == STOPS["area_unwalled_covered"].format(name=s["name"])
    rows = [r for r in got["rows"] if r["rule"] == "general.bc_508_2_3_accessory_area"]
    assert rows and all(r["values"]["story_gross_floor_area"] == pytest.approx(1800) and r["outcome"] == "needs_review"
                        for r in rows)
    for s in got["interior"]["parts"]["story"]:
        assert [r["value"] for r in s["readings"]["story_net_floor_area"]] == [0.0, pytest.approx(1380.0)]
    desc = build.interior_of()
    desc["building"] = {**(desc.get("building") or {}), "r2_sleeping_units": False, **NO_MALL}
    stated = _check(desc, routes)
    assert stated["results"]["general.bc_table_1006_3_4_1__r2_dwelling_units"] == "pass"
    assert stated["results"]["general.bc_table_1006_3_4_2__h_i_r"] == "not_applicable"
    desc["building"]["unwalled_covered_areas"] = False                  # Covered areas without walls: No
    fresh = egress.measure_routes(desc, ground=FLAT)                     # (the gate reads it: measured again)
    assert _check(desc, fresh)["results"]["general.bc_508_2_3_accessory_area"] == "pass"


def test_the_corridor_width_waits_only_on_whether_other_levels_reach_the_corridor(routes, got, no_mall):
    """Section group 4 (2026-11-25), before and after: as sent, the corridor's occupant load isn't worked out
    (another level's occupants reaching it isn't ruled out: 1004.2.2, 1004.2.3, 1005.6), so Table 1020.3 needs review
    though the corridor is 72 in; with the building stating none do, its load is two readings, none and the story's
    upper (its 1,800 sq ft gross / 7, 1004.5.1's increase not ruled out: 257.1), and it passes (72 in: past 44 in
    and past 0.2 in per occupant, 51.4 in, 1005.3.2). Stating they do
    leaves it needing review. 1020.3's capacity rule goes the same way (section group 5a: a rule). Nothing else changes
    either way."""
    rule, capacity = "general.bc_table_1020_3_corridor_width", "general.bc_1020_3_corridor_capacity"
    corridors = got["interior"]["parts"]["corridor"]
    assert [c["measures"]["corridor_width"] for c in corridors] == [72.0, 72.0]
    assert all("corridor_occupant_load" in c["not_measured"]          # its own load (its story's is copied: 804.8)
               and not (c.get("readings") or {}).get("corridor_occupant_load") for c in corridors)
    assert got["results"][rule] == present.REVIEW and got["results"][capacity] == present.REVIEW
    for others, want, cap in ((False, "pass", "pass"), (True, present.REVIEW, present.REVIEW)):
        desc = build.interior_of()
        desc["building"] = {**(desc.get("building") or {}), "other_level_egress_into_corridors": others, **NO_MALL}
        stated = _check(desc, routes)
        assert stated["results"][rule] == want and stated["results"][capacity] == cap, others
        assert {k for k in got["results"] if stated["results"][k] != no_mall["results"][k]} <= {rule, capacity}, others
        if not others:
            for c in stated["interior"]["parts"]["corridor"]:
                values = [r["value"] for r in c["readings"]["corridor_occupant_load"]]
                assert values == pytest.approx([0, 1800 / 7])


def test_the_corridor_rating_needs_review_however_the_corridor_facts_are_stated(routes, got, no_mall):
    """Section group 4b (2026-11-25), before and after: Table 1020.2's R row needs review as sent (the corridor's load
    isn't worked out). Stating that no other level reaches the corridors and that none is within a dwelling unit
    settles neither way: its load is two readings, none (no rating asked) and the story's 257.1 (more than 10
    occupants, no sprinkler system: Not Permitted), so it still needs review, never a pass; only rules reading those
    facts change, and only between needs review and an answer the law gives."""
    rule = "general.bc_table_1020_2_r"
    assert got["results"][rule] == present.REVIEW
    desc = build.interior_of()
    desc["building"] = {**(desc.get("building") or {}), "other_level_egress_into_corridors": False,
                        "corridors_within_dwelling_units": False, **NO_MALL}
    stated = _check(desc, routes)
    assert stated["results"][rule] == present.REVIEW
    changed = {k for k in got["results"] if stated["results"][k] != no_mall["results"][k]}
    assert changed <= {"general.bc_table_1020_3_corridor_width", "general.bc_1020_3_corridor_capacity"}, changed
    assert stated["results"]["general.bc_table_1020_3_corridor_width"] == "pass"     # 72 in, as group 4a found


def test_each_flags_short_name_names_its_whole_subject():
    """Review round 1 of group 5a (P3): a result line shows a rule's title cut at its first bracket and comma
    (check.short); 1005.3.2's flag read "Doors" there though it covers every component but stairways."""
    from design_checker import check
    rules = {r["id"]: r for r in load(REPO / "regulations/jurisdictions/new_york/new_york_state_building"
                                      / "5_building_code_rules/drafted/general.yaml")["rules"]}
    assert check.short(rules["general.bc_1005_3_2_other_components"]["title"]) == "Other components' capacity"


def test_the_occupant_loads_come_from_each_rooms_function(got):
    """Section group 3 (2026-11-23): each apartment's stated function (residential, 200 gross) gives its occupant
    load as two readings, 690 / 200 from its own area and 690 / 7 while 1004.5.1's increase isn't ruled out; both at
    most 500, so 1006.2.1.1 needs no third exit; the stair enclosures are exits and hold no load."""
    for p in got["interior"]["parts"]["space"]:
        values = [r["value"] for r in (p.get("readings") or {}).get("space_occupant_load") or []]
        if p["name"].startswith("Apartment"):
            # its own area, its gross-up (GOD-140: the story's 1,800 over its 1,380), and the increase under either:
            # 1004.5.1's limit, whether averaged over the story still open, at its most the story's floor at 7 less
            # the other rooms at their Table 1004.5 loads (GOD-201: 1800/7 - 690/200 = 253.7), never under its own
            # area at 7 (690/7 = 98.6); its least is still its own area by Table 1004.5
            most = max(690 / 7, 1800 / 7 - 690 / 200)
            assert values == pytest.approx([690 / 200, 690 * 1800 / 1380 / 200, most, most])
            assert min(values) == pytest.approx(690 / 200) and most == pytest.approx(253.69, abs=0.01)
        else:
            assert values == [] and "space_occupant_load" not in p["measures"]
    rows = [r for r in got["rows"] if r["rule"] == "general.bc_1006_2_1_1_three_or_more_exits"]
    assert len(rows) == 8 and {r["outcome"] for r in rows} == {"pass"}


def test_before_and_after_the_functions_only_rules_reading_an_occupant_load_change_and_only_from_needs_review(
        got, before):
    """The apartment before section group 3 (no function stated: 1006.2.1.1 needs review, its reason naming the
    missing function) and after (residential: it passes). Stating a function only settles a rule that
    reads an occupant load and needed review for want of one; it never turns a verdict over."""
    rule = "general.bc_1006_2_1_1_three_or_more_exits"
    assert before["results"][rule] == present.REVIEW and got["results"][rule] == "pass"
    rows = [i for i in before["items"] if i["rule"] == rule]
    assert len(rows) == 8 and sum("Table 1004.5 function" in i["reason"] for i in rows) == 4     # each apartment's
    assert [i["status"] for i in rows].count(present.REVIEW) == 4                            # the stairs are exits
    rules = {r["id"]: r for r in load(REPO / "regulations/jurisdictions/new_york/new_york_state_building"
                                      / "5_building_code_rules/drafted/general.yaml")["rules"]}
    changed = {k for k in got["results"] if got["results"][k] != before["results"].get(k)}
    assert rule in changed
    for k in changed:
        r = rules[k.split(":")[0]] if k.split(":")[0] in rules else None
        assert r is not None and re.search(r"(space|story)_occupant_load", str(
            [r.get(f) for f in ("check", "review_when", "applies_when")])), k
        assert before["results"][k] == present.REVIEW, (k, before["results"][k])


def test_each_flag_is_its_own_line_with_its_section(got, expected):
    """Each building-wide flag the hand-worked expected.yaml works out as needs review for this building shows as a
    line of its own with its section, a person's check, and no other flag does: a flag narrowed to a building of two or
    more groups, or to another group, is not applicable to a one-group R-2, and a per-part flag (`for_each`: a
    corridor's, a stair's) is that part's row, not a building line. Which flags these are is counted from
    expected.yaml and the rulebook, never a number a law PR edits by hand (it grew 23, 24, 26 ... 563 that way, each
    part's own count in its plan's status line: the docs/decisions/ chapter plans)."""
    rules = {r["id"]: r for r in load(REPO / "regulations/jurisdictions/new_york/new_york_state_building/"
                                          "5_building_code_rules/drafted/general.yaml")["rules"]}      # read whole
    want = {k for k, v in expected["results"].items() if v == "needs_review" and rules[k]["kind"] == "flag"
            and not rules[k].get("for_each")}
    flags = [i for i in got["items"] if i["reason"].startswith("A person checks this")]
    # 905.3.1 a rule on the stated standpipe class since the building facts' marks, PR B: one flag fewer than 563
    assert {i["rule"] for i in flags} == want and len(flags) == len(want) >= 562
    assert all(i["status"] == present.REVIEW and i["code"]["section"] for i in flags)
    # review round 4 of section group 9g: Section 1026's seven, 1027's five, 1028's four and 1029's two flags, pinned
    from collections import Counter
    assert Counter(i["code"]["section"].split(".")[0] for i in flags
                   if i["code"]["section"][:4] in ("1026", "1027", "1028", "1029")) == {
        "1026": 7, "1027": 5, "1028": 4, "1029": 2}
    # the building facts' marks, PR B: 905.3.1 is a rule, the other standpipe flags stay flags here (nothing stated)
    assert "905.3.1" not in {i["code"]["section"] for i in flags} and "905.4" in {i["code"]["section"] for i in flags}
    # section groups 9h and 9i: Section 1030's (Tables 1030.6.2's and 1030.13.2.1's among them), 1030.8's of
    # 2026-11-23 counted with them
    assert sum(i["code"]["section"].removeprefix("Table ").startswith("1030") for i in flags) == 24 + 1 + 37



def _flags_1030(results):
    return {k: v for k, v in results.items() if k.startswith(("general.bc_1030_", "general.bc_table_1030_"))}


def test_section_1030s_flags_show_on_residential_rooms_alone_and_hide_only_on_a_stated_no(got, laws):
    """Section group 9h: Section 1030 applies to any room or space used for assembly purposes, whatever the group
    (303.1.1, 303.1.2). The apartment's rooms are all residential and its group R-2, yet its description may hold only
    some floors, so with the fact unstated every 1030 flag shows but 1030.4's (Group A-1 only). Stated no (and no fixed
    seating) they are not applicable, and nothing else moves. A room stating a Table 1004.5 Assembly function brings
    them back whatever is stated; a room that may be an assembly use (a courtroom) keeps a stated no from standing."""
    shown = _flags_1030(got["results"])
    assert len(shown) == 26 + 37                    # section group 9i's thirty-seven too
    assert shown.pop("general.bc_1030_4_foyers_and_lobbies") == "not_applicable"
    assert set(shown.values()) == {"needs_review"}
    interior = build.interior_of()
    interior["building"] = {**interior["building"], "assembly_spaces": False, "assembly_fixed_seating": False}
    now = egress.check(laws, interior, VALUES, ALLOWED, ground=FLAT)["results"]
    moved = {k for k in got["results"] if got["results"][k] != now[k]}
    # 903.2.1.5.1's sprinklers under grandstands read the same facts as 1030.1.1.1's separation (the merge review)
    moved -= {"general.bc_903_2_1_5_1_under_grandstands"}
    assert moved == set(shown) and {now[k] for k in moved} == {"not_applicable"}
    for fn, want in (("assembly_unconcentrated", "needs_review"), ("courtroom", "needs_review"),
                     ("business", "not_applicable"), ("assembly_fixed_seats", "needs_review")):
        again = copy.deepcopy(interior)
        again["rooms"][0]["function"] = fn
        now = _flags_1030(egress.check(laws, again, VALUES, ALLOWED, ground=FLAT)["results"])
        now.pop("general.bc_1030_4_foyers_and_lobbies")
        # 1030.8 and 1030.8.1 read the fixed seating alone: stated no here, but a room stating fixed seats has it
        # (review round 1: the room's yes wins over the stated no)
        fixed = "needs_review" if fn == "assembly_fixed_seats" else "not_applicable"
        assert {k: v for k, v in now.items() if "1030_8" not in k} == {k: want for k in shown if "1030_8" not in k}, fn
        assert {v for k, v in now.items() if "1030_8" in k} == {fixed}, fn


def test_its_groups_rows_give_real_verdicts(got, expected):
    """Group R-2, no sprinkler system (2026-11-23): each story's travel within Table 1017.2's 200 ft (a verdict that
    waits on special_egress_spaces, review round 1), no dead end,
    and each apartment's one door fails Table 1006.2.1's R-2 row (Not Permitted without a sprinkler system); the
    stair enclosures are exits, so that row asks nothing of them."""
    for s in got["interior"]["parts"]["story"]:
        assert s["measures"]["egress_travel_distance"] <= expected["egress_travel_distance_at_most"]
    is_exit = {p["name"].split(" L")[0]: p["measures"]["space_is_exit"] for p in got["interior"]["parts"]["space"]}
    assert is_exit == expected["spaces"]["space_is_exit"]
    rows = {(r["name"], r["outcome"]) for r in got["rows"] if r["rule"] == "general.bc_table_1006_2_1_r2"}
    assert {o for n, o in rows if n.startswith("Apartment")} == {"fail"}
    assert {o for n, o in rows if n.startswith("Stair")} == {"pass"}


def test_the_build_data_is_made_from_the_building(tmp_path):
    assert build.main(["--check"]) == 0                      # revit_build_data.json is apartment.yaml's, current
