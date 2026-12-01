"""The Building Code eval (test_data/test_sites/new_york/ithaca_city/four_unit_apartment): Gordium's two-story,
four-unit building, as the Revit reader reads it once built from revit_build_data.json and marked by eval_marks.yaml
(make_ny_build_data.interior_of), checked against its hand-worked expected.yaml: the Building Code governs, its rules
run on the routes' stories and spaces, each apartment's occupant load is worked out from its stated function (Table
1004.5, two readings: section group 3) so 1006.2.1.1 passes, and with no function stated it needs review, its group's
table rows give real verdicts (2026-11-23), and every flag is its own needs-review line. Never a pass the hand-work
doesn't give."""

import copy
import math
import re
import sys

import pytest

from design_checker import code_scope, egress, occupant_load, present
from rule_format.rulebook import REPO, Context, load

sys.path.insert(0, str(REPO / "apps/revit_addin/tools/evals"))
import make_ny_build_data as build  # noqa: E402

FOLDER = REPO / "test_data/test_sites/new_york/ithaca_city/four_unit_apartment"
VALUES = {"use": "multiple_family", "dwelling_units": 4}
ALLOWED = Context.for_jurisdiction(REPO / "regulations/jurisdictions/new_york/ithaca_city").allowed()


@pytest.fixture(scope="module")
def laws():
    return egress.laws("regulations/jurisdictions/new_york/ithaca_city")


@pytest.fixture(scope="module")
def routes():
    """The building's routes, measured once (a room's function changes no geometry), on the eval's stated ground (flat
    at 0, as the architect's Setup gives it): each stair's door out is then derived from the model (#357), never marked
    by hand (merge train 2)."""
    return egress.measure_routes(build.interior_of(), ground=FLAT)


def _check(desc, routes):
    with pytest.MonkeyPatch.context() as m:
        m.setattr(egress, "measure_routes", lambda interior, **_: copy.deepcopy(routes))
        return egress.check(egress.laws("regulations/jurisdictions/new_york/ithaca_city"), desc, VALUES, ALLOWED, ground=FLAT)


@pytest.fixture(scope="module")
def got(routes):
    return _check(build.interior_of(), routes)


# Chapter 4 part a (2026-11-26): where the building may hold a covered or open mall (no space with its own exits or
# travel limit ruled out), 402.8 governs over Chapter 10, so no story's exits, corridor's width, capacity or rating
# passes on the load its rooms give: the stated-facts tests below state no mall too, and compare with the apartment
# as sent but for that (`no_mall`)
NO_MALL = {"special_egress_spaces": False}


@pytest.fixture(scope="module")
def no_mall(routes):
    desc = build.interior_of()
    desc["building"] = {**(desc.get("building") or {}), **NO_MALL}
    return _check(desc, routes)


@pytest.fixture(scope="module")
def before(routes):
    """The same building with no room function stated: as it was before section group 3."""
    desc = build.interior_of()
    for r in desc["rooms"]:
        r.pop("function", None)
    return _check(desc, routes)


@pytest.fixture(scope="module")
def expected():
    return load(FOLDER / "expected.yaml")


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
    floor area (1,800 sq ft), its net still not measured."""
    for s in got["interior"]["parts"]["story"]:
        values = [r["value"] for r in s["readings"]["story_occupant_load"]]
        assert len(values) == 2 and max(values) <= 500 and s["measures"]["story_gross_floor_area"] == pytest.approx(1800)
    rows = [r for r in got["rows"] if r["rule"] == "general.bc_508_2_3_accessory_area"]
    assert rows and all(r["values"]["story_gross_floor_area"] == pytest.approx(1800)
                        and r["values"].get("story_net_floor_area") is None for r in rows)
    desc = build.interior_of()
    desc["building"] = {**(desc.get("building") or {}), "r2_sleeping_units": False, **NO_MALL}
    stated = _check(desc, routes)
    assert stated["results"]["general.bc_table_1006_3_4_1__r2_dwelling_units"] == "pass"
    assert stated["results"]["general.bc_table_1006_3_4_2__h_i_r"] == "not_applicable"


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
            assert values == pytest.approx([690 / 200, 690 / 7])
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


# ---- PR #181 review (2026-11-24): a space that is itself an exit is not one 1006.2.1 or 1007.1 counts ---------------

SPACE_EXIT_RULES = ("general.bc_1006_2_1_two_exits", "general.bc_1006_2_1_1_three_or_more_exits",
                    "general.bc_1007_1_1_space_remoteness", "general.bc_1007_1_2_space_three_or_more")


@pytest.mark.parametrize("sprinkler_system", ["none", "nfpa_13"])
def test_an_exit_stair_is_never_held_to_the_exits_of_the_spaces_it_serves(sprinkler_system):
    """Group I-4's two-exit rule failed each stair enclosure (one door, no sprinkler system) and needed review with
    one: 1006.2.1 and 1007.1 ask for the exits of the spaces exit access serves, never of an exit itself (202 EXIT;
    the routes mark a room entered by an exit-enclosure door as space_is_exit). The same building as Group I-4."""
    import copy
    interior = copy.deepcopy(build.interior_of())
    interior["building"] = {**(interior.get("building") or {}), "occupancy_groups": ["I-4"],
                            "sprinkler_system": sprinkler_system}
    got = egress.check(egress.laws("regulations/jurisdictions/new_york/ithaca_city"), interior, VALUES, ALLOWED, ground=FLAT)
    stairs = [r for r in got["rows"] if r["rule"] in SPACE_EXIT_RULES and r["name"].startswith("Stair")]
    assert {r["rule"] for r in stairs} >= {"general.bc_1006_2_1_two_exits"}
    assert {(r["rule"], r["outcome"]) for r in stairs} == {(r["rule"], "pass") for r in stairs}


# the five Project Information Yes/No marks Revit sends for the Building Code's Chapter 10 (Marks.cs: Fixed assembly
# seating, Special egress spaces, Merchandise pads, Egress balcony increase, Atrium), by their building block keys
CH10_BUILDING_MARKS = ("assembly_fixed_seating", "special_egress_spaces", "merchandise_pads",
                       "egress_balcony_increase_taken", "building_has_atrium")


@pytest.mark.parametrize("stated", [False, True])
def test_the_five_chapter_10_marks_stated_move_only_the_rules_that_read_them(got, laws, stated):
    """The apartment as built, with the five marks set: No moves exactly the 36 that wait on them (twelve of Chapter 10's, Chapter 4 part a's 21 flags and part f's
    two of 411.4, and Chapter 9's mall standpipes, 905.3.3) (travel's
    54 ft within Table 1017.2's 200 ft now passes; each flag of a space the building states it hasn't is not
    applicable), and Yes leaves every rule as it was with them blank (needs review: a person checks those spaces),
    never a pass. Left blank they are not sent (the add-in's BuildingFacts), so `got` is the unset reading."""
    interior = build.interior_of()
    interior["building"] = {**interior["building"], **{k: stated for k in CH10_BUILDING_MARKS}}
    now = egress.check(laws, interior, VALUES, ALLOWED, ground=FLAT)
    moved = {k: (got["results"][k], now["results"][k]) for k in got["results"] if got["results"][k] != now["results"][k]}
    if stated:
        assert moved == {}
        return
    assert moved == {"general.bc_table_1017_2_a_e_f1_m_r_s1": ("needs_review", "pass"),
                     **{f"general.{r}": ("needs_review", "not_applicable") for r in (
                         "bc_1006_2_2_1_boiler_rooms", "bc_1006_2_2_2_refrigeration_machinery_rooms",
                         "bc_1010_2_8_1_refrigeration_machinery_rooms",
                         "bc_1006_2_2_3_refrigerated_rooms", "bc_1006_2_2_4_electrical_rooms",
                         "bc_1006_2_2_5_vehicular_ramps", "bc_table_1017_2_note_a", "bc_1017_2_1_balcony_increase",
                         "bc_1017_3_2_3_atrium", "bc_1030_8_fixed_seating_common_path",
                         "bc_1030_8_1_path_through_adjacent_row")},
                     # Chapter 4 part a: every flag of 402 (a mall: a space with its own exits) and 404 (an atrium);
                     # part f: 411.4's two (a special amusement area, a space with its own exits)
                     **{k: ("needs_review", "not_applicable") for k in got["results"]
                        if re.match(r"general\.bc_(40[24]|411_4)_", k)},
                     # Chapter 9 part e: 905.3.3's standpipes in malls (the merge review of Chapter 4)
                     "general.bc_905_3_3_mall_standpipes": ("needs_review", "not_applicable")}


def test_group_2s_marks_stated_choose_the_r2_table_and_pass_only_on_two_exits(no_mall, laws):
    """The two Revit marks for Table 1006.3.4's notes (Gordium: R-2 sleeping units, Gordium: 1031 escape openings) on
    the apartment (Group R-2, no sprinkler system): stated dwelling units, the sleeping-units table (1006.3.4(2)) is
    not applicable and the dwelling-units row passes on the story's two exits (its occupant loads, read since group 3,
    under 500: Table 1006.3.3's two exits; the same two-exit test in either table, never the one-exit allowance the
    escape openings unlock); stated sleeping units, the other way round. Blank (or Both), both rows need review."""
    moved = {}
    for sleeping in (False, True):
        interior = build.interior_of()
        interior["building"] = {**interior["building"], "r2_sleeping_units": sleeping, "emergency_escape_openings_1031": True,
                                **NO_MALL}
        now = egress.check(laws, interior, VALUES, ALLOWED, ground=FLAT)["results"]
        moved[sleeping] = {k: (no_mall["results"][k], now[k]) for k in no_mall["results"]
                           if no_mall["results"][k] != now[k]}
    assert moved[False] == {"general.bc_table_1006_3_4_2__h_i_r": ("needs_review", "not_applicable"),
                            "general.bc_table_1006_3_4_1__r2_dwelling_units": ("needs_review", "pass")}
    assert moved[True] == {"general.bc_table_1006_3_4_1__r2_dwelling_units": ("needs_review", "not_applicable"),
                           "general.bc_table_1006_3_4_2__h_i_r": ("needs_review", "pass")}


def test_group_3s_marks_stated_move_only_their_own_rows_and_never_to_a_pass(got, laws):
    """The two Revit marks for group 3's building facts on the apartment: Gordium: Occupied outdoor areas No makes 1004.7's (and 903.2.1.6's)
    flag not applicable and moves nothing else (Yes leaves it a person's check); Gordium: Occupant load increased, either
    way, moves nothing here (an increase not ruled out keeps each room's larger reading at its area / 7 or more:
    occupant_load.py)."""
    moved = {}
    for fact, value in (("occupied_outdoor_areas", False), ("occupied_outdoor_areas", True),
                        ("occupant_load_increased", False), ("occupant_load_increased", True)):
        interior = build.interior_of()
        interior["building"] = {**interior["building"], fact: value}
        now = egress.check(laws, interior, VALUES, ALLOWED, ground=FLAT)["results"]
        moved[(fact, value)] = {k: (got["results"][k], now[k]) for k in got["results"] if got["results"][k] != now[k]}
    assert moved[("occupied_outdoor_areas", False)] == {"general.bc_1004_7_outdoor_areas": ("needs_review", "not_applicable"),
                                                        # Chapter 9 part b: an occupiable roof's assembly use
                                                        "general.bc_903_2_1_6_assembly_on_roofs": ("needs_review",
                                                                                                   "not_applicable")}
    assert moved[("occupied_outdoor_areas", True)] == moved[("occupant_load_increased", False)] == \
        moved[("occupant_load_increased", True)] == {}


def test_groups_4_and_5s_marks_stated_on_the_apartment(no_mall, laws):
    """The four Revit marks for groups 4 and 5's building facts on the apartment: Gordium: Other levels reach corridors
    No (its stairs are enclosed exits discharging outside) bounds each corridor's load by its story's, so the corridor
    width and capacity rows pass at the whole story's load (two readings, none and the story's: a pass only if the
    story's passes); Yes leaves them by hand; the other three, either way, move nothing here (Group R-2, no sprinkler
    system, no ambulatory care, the corridors already within Table 1020.3's widths), but Gordium: Ambulatory care
    facility No, which sets aside 709.5.1's smoke barrier doors (Chapter 7 part c: Group R-2 with none stated)."""
    moved = {}
    for fact, value in (("other_level_egress_into_corridors", False), ("other_level_egress_into_corridors", True),
                        ("ambulatory_care_facility", False), ("corridors_within_dwelling_units", False),
                        ("corridors_within_dwelling_units", True), ("emergency_voice_alarm_system", False),
                        ("emergency_voice_alarm_system", True)):
        interior = build.interior_of()
        interior["building"] = {**interior["building"], fact: value, **NO_MALL}
        now = egress.check(laws, interior, VALUES, ALLOWED, ground=FLAT)["results"]
        moved[(fact, value)] = {k: (no_mall["results"][k], now[k]) for k in no_mall["results"]
                                if no_mall["results"][k] != now[k]}
    assert moved.pop(("other_level_egress_into_corridors", False)) == {
        "general.bc_1020_3_corridor_capacity": ("needs_review", "pass"),
        "general.bc_table_1020_3_corridor_width": ("needs_review", "pass")}
    # Chapter 4 part e: no ambulatory care facility (stated) sets 422's six flags aside; Chapter 7's 709.5.1 Group I-2
    # smoke barrier doors flag too
    assert moved.pop(("ambulatory_care_facility", False)) == {
        **{k: ("needs_review", "not_applicable") for k in no_mall["results"] if k.startswith("general.bc_422_")},
        "general.bc_709_5_1_i2_smoke_barrier_doors": ("needs_review", "not_applicable"),
        "general.bc_903_2_2_1_ambulatory_care": ("needs_review", "not_applicable"),      # Chapter 9 part b
        "general.bc_907_2_2_1_ambulatory_care_detection": ("needs_review", "not_applicable")}   # and part c
    # Chapter 9 part d: no voice/alarm system stated sets aside 907.5.2.2's design flags (captions are Group A's)
    assert moved.pop(("emergency_voice_alarm_system", False)) == {
        f"general.bc_907_5_2_2_{k}": ("needs_review", "not_applicable")
        for k in ("voice_alarm_design", "1_voice_alarm_override", "2_voice_alarm_live_messages", "3_voice_alarm_other_uses",
                  "5_voice_alarm_standby_power")}
    assert all(m == {} for m in moved.values()), moved


def test_chapter_4_part_fs_facts_stated_on_the_apartment(no_mall, laws):
    """Chapter 4 part f's three stated facts on the apartment (Group R-2): no stage, platform or technical production
    area sets 410.5's nine flags aside, and no aircraft-related occupancy 412's eleven; each, stated yes, moves nothing
    (the flags already show, and the bands they feed read Group U's and the 125 ft rows' spaces, where the apartment
    has no space with one exit within the row and a common path over 100 ft); a service corridor, either way, moves
    nothing in a building stated Group R-2. Nothing else moves."""
    moved = {}
    for fact, value in (("stages_or_platforms", False), ("stages_or_platforms", True),
                        ("aircraft_related_occupancy", False), ("aircraft_related_occupancy", True),
                        ("service_corridors", False), ("service_corridors", True)):
        interior = build.interior_of()
        interior["building"] = {**interior["building"], fact: value, **NO_MALL}
        now = egress.check(laws, interior, VALUES, ALLOWED, ground=FLAT)["results"]
        moved[(fact, value)] = {k: (no_mall["results"][k], now[k]) for k in no_mall["results"]
                                if no_mall["results"][k] != now[k]}
    assert moved.pop(("stages_or_platforms", False)) == {
        k: ("needs_review", "not_applicable") for k in no_mall["results"] if k.startswith("general.bc_410_5")}
    assert moved.pop(("aircraft_related_occupancy", False)) == {
        **{k: ("needs_review", "not_applicable") for k in no_mall["results"]
           if k.startswith(("general.bc_412_", "general.bc_table_412_"))},
        # Chapter 9 part e: 905.3.5's standpipes to a rooftop helistop or heliport (the merge review of Chapter 4)
        "general.bc_905_3_5_helistop_standpipes": ("needs_review", "not_applicable")}
    assert len([k for k in no_mall["results"] if k.startswith("general.bc_410_5")]) == 9
    assert len([k for k in no_mall["results"] if k.startswith(("general.bc_412_", "general.bc_table_412_"))]) == 11
    assert all(m == {} for m in moved.values()), moved
    # a room stated a stage or an aircraft hangar (Gordium: Function) outranks a stated No: the flags stay a person's
    # check (review round 1 of the building facts' marks, PR A: the No set them aside beside the room)
    # review round 2: a room stated a mall building outranks Gordium: Special egress spaces No (402's flags)
    for fact, function, prefixes in (("stages_or_platforms", "stage_platform", ("general.bc_410_5",)),
                                     ("aircraft_related_occupancy", "aircraft_hangar",
                                      ("general.bc_412_", "general.bc_table_412_")),
                                     ("special_egress_spaces", "mall", ("general.bc_402_",))):
        interior = build.interior_of()
        interior["building"] = {**interior["building"], **NO_MALL, fact: False}
        interior["rooms"][0]["function"] = function
        now = egress.check(laws, interior, VALUES, ALLOWED, ground=FLAT)["results"]
        shown = {k: v for k, v in now.items() if k.startswith(prefixes)}
        assert shown and set(shown.values()) == {"needs_review"}, (fact, shown)
    # with special egress spaces stated no (the fixture), 411.4's two are set aside already
    assert {k: v for k, v in no_mall["results"].items() if k.startswith("general.bc_411_4")} == {
        "general.bc_411_4_exit_marking": "not_applicable", "general.bc_411_4_1_photoluminescent_exit_signs": "not_applicable"}


def test_the_manual_fire_alarm_mark_stated_on_the_apartment(no_mall, laws):
    """The building facts' marks, PR B: Gordium: Manual fire alarm system Yes on the apartment (Group R-2) sets aside
    907.2.9.1's flag, the one manual fire alarm section for Group R-2; No moves nothing (where 907.2.9.1 requires a
    system turns on units and floors the model may not hold, and its exceptions). Nothing else moves: Group R-2's
    smoke alarms and 907.2's general flag ask more than the manual system."""
    moved = {}
    for value in (True, False):
        interior = build.interior_of()
        interior["building"] = {**interior["building"], "manual_fire_alarm_system": value, **NO_MALL}
        now = egress.check(laws, interior, VALUES, ALLOWED, ground=FLAT)["results"]
        moved[value] = {k: (no_mall["results"][k], now[k]) for k in no_mall["results"] if no_mall["results"][k] != now[k]}
    # met as stated (docs/decisions/2026-11-30_met_as_stated.md): the requirement applies and the architect states it met
    assert moved[True] == {"general.bc_907_2_9_1_group_r2_fire_alarm": ("needs_review", "met_as_stated")}
    assert moved[False] == {}


def test_the_standpipe_mark_stated_on_the_apartment(no_mall, laws):
    """The building facts' marks, PR B: Gordium: Standpipe system on the apartment (Group R-2, stories above grade plane
    not stated). None sets aside the four flags that bind a system provided (905.3.7, 905.4, 905.4.1, 905.4.2), Class
    II the two for Class I hose connections; 905.3.1 stays needs review while the units aren't stated townhouse units
    or not (905.3's exception 1), and with them stated not townhouse units, Class III passes it."""
    def moved(**facts):
        interior = build.interior_of()
        interior["building"] = {**interior["building"], **NO_MALL, **facts}
        now = egress.check(laws, interior, VALUES, ALLOWED, ground=FLAT)["results"]
        return {k: (no_mall["results"][k], now[k]) for k in no_mall["results"] if no_mall["results"][k] != now[k]}
    aside = ("general.bc_905_3_7_roof_garden_standpipes", "general.bc_905_4_class_i_hose_connections",
             "general.bc_905_4_1_standpipe_protection", "general.bc_905_4_2_standpipe_interconnection")
    assert moved(standpipe_system="none") == {k: ("needs_review", "not_applicable") for k in aside}
    assert moved(standpipe_system="class_ii") == {k: ("needs_review", "not_applicable") for k in aside[1:3]}
    assert moved(standpipe_system="class_i") == moved(standpipe_system="class_iii") == {}
    stated = moved(standpipe_system="class_iii", townhouse_units=False)
    # its pass rests only on the stated class, a provided system: met as stated (docs/decisions/2026-11-30_met_as_stated.md)
    assert stated.get("general.bc_905_3_1_class_iii_by_height") == ("needs_review", "met_as_stated")


def test_the_smokeproof_mark_stated_on_the_apartment(no_mall, laws):
    """The building facts' marks, PR C: Gordium: Smokeproof enclosures on the apartment (no high-rise or underground
    building stated). None sets aside 1023.12.1 and 1023.12.2, a smokeproof enclosure's own, only where no section can
    require one (the building stated not underground, not a high-rise and not aircraft-related: 405.7.2, 403.5.4 and
    412.2.2.1), so here, where it isn't, nothing moves (909.20's flags stay: 909.6.3 holds every
    pressurized stairway to them); All sets aside
    the requirement to provide them as met: 1023.12's, and 403.5.4's, which needs review here while the apartment
    isn't stated not a high-rise (405.7.2 stays: it asks every required stairway). Nothing ever passes on it."""
    moved = {}
    for value in (True, False):
        interior = build.interior_of()
        interior["building"] = {**interior["building"], "smokeproof_enclosures": value, **NO_MALL}
        now = egress.check(laws, interior, VALUES, ALLOWED, ground=FLAT)["results"]
        moved[value] = {k: (no_mall["results"][k], now[k]) for k in no_mall["results"] if no_mall["results"][k] != now[k]}
    assert moved[True] == {rid: ("needs_review", "met_as_stated") for rid in (
        "general.bc_1023_12_smokeproof_enclosures", "general.bc_403_5_4_smokeproof_enclosures")}
    assert moved[False] == {}
    # stated not underground, not a high-rise and not aircraft-related too, None sets aside a smokeproof enclosure's
    # own two (review rounds 3 and 4 of PR C)
    runs = {}
    spared = {"underground_building": False, "high_rise_building": False, "aircraft_related_occupancy": False}
    for value in (None, False):
        interior = build.interior_of()
        interior["building"] = {**interior["building"], **spared, **NO_MALL,
                                **({} if value is None else {"smokeproof_enclosures": value})}
        runs[value] = egress.check(laws, interior, VALUES, ALLOWED, ground=FLAT)["results"]
    assert {k: (runs[None][k], runs[False][k]) for k in runs[None] if runs[None][k] != runs[False][k]} == {
        rid: ("needs_review", "not_applicable") for rid in (
            "general.bc_1023_12_1_smokeproof_termination", "general.bc_1023_12_2_smokeproof_access")}
    assert "pass" not in {v[1] for m in moved.values() for v in m.values()}


LEVEL_FLAGS = ("general.bc_1005_6_convergence", "general.bc_1009_2_1_elevators_required",
               "general.bc_1023_8_barrier_at_exit_discharge")


def _with_stairs(desc):
    """The apartment with its two stairs drawn (each a straight flight from Level 1's floor to Level 2's, in its
    enclosure), as the test model will draw them: the eval building draws none (the audit's class 6), and stairs not
    read leave the building's level facts unmeasured."""
    desc["stairs"] = [{"bottom_elevation": 0, "nosings": [[[x, 13, 0.6], [x + 3, 13, 0.6]], [[x, 17, 10], [x + 3, 17, 10]]]}
                      for x in (1, 52)]
    desc.update(ramps=[], alternating_tread_devices=[], ships_ladders=[])    # said none, as the reader's ticks say
    return desc


FLAT = {"flat": 0.0}      # the eval's ground, flat at Level 1's floor (apartment.yaml: "flat ground at 0")


# the rules that route to an exit, which need review wherever a stair isn't traced to its door out (#355)
UNTRACED_ROUTED = {"general.bc_1007_1_1_remoteness", "general.bc_1007_1_1_space_remoteness",
                   "general.bc_1007_1_2_space_three_or_more", "general.bc_1020_5_dead_end_other_groups",
                   "general.bc_table_1006_2_1_r2"}


def test_nothing_below_its_level_of_exit_discharge_sets_three_flags_aside(got, laws):
    """The needs-review audit's nothing-below-exit-discharge fix: every level of the model listed (Level 1 and Level 2,
    as the Revit reader sends them), the stairs' doors out on Level 1 at its floor, its stairs drawn. 1005.6 (no level
    with stories above and below), 1009.2.1 (no story three above another) and 1023.8 (nothing below the level of exit
    discharge) don't apply, each saying how the model's levels showed it, Gordium's reading with it (the ground stated
    flat at 0, its ramps, alternating tread devices and ship's ladders said none). As the eval building is (no stairs
    drawn, no ground stated), or with every level not listed (a model that may hold only some floors), each is
    a person's check saying why, and nothing else moves; never a pass."""
    now = egress.check(laws, _with_stairs(build.interior_of()), VALUES, ALLOWED, ground=FLAT)
    items = {i.get("rule"): i for i in now["items"]}
    for rid in LEVEL_FLAGS:
        assert now["results"][rid] == "not_applicable", rid
        why = items[rid]["reason"]
        assert why.startswith("Not applicable, as the model's levels show: ") and "is not so" not in why, why
        assert "a story stands only where the model has a level for it" in why, why
    assert "nothing lies below Level 1" in items["general.bc_1023_8_barrier_at_exit_discharge"]["reason"]
    assert "at most 2 stories" in items["general.bc_1009_2_1_elevators_required"]["reason"]
    old = {i.get("rule"): i for i in got["items"]}
    for rid in LEVEL_FLAGS:                       # the eval building as it is: no stairs drawn, so not settled
        assert got["results"][rid] == "needs_review"
        assert "Gordium couldn't settle whether this applies from the model's levels: " in old[rid]["reason"],             old[rid]["reason"]
    for desc in (build.interior_of(), _with_stairs(build.interior_of())):
        desc.pop("all_levels")
        after = egress.check(laws, desc, VALUES, ALLOWED, ground=FLAT)["results"]
        moved = {k: (now["results"][k], after[k]) for k in now["results"] if now["results"][k] != after[k]}
        assert {k: v for k, v in moved.items() if k in LEVEL_FLAGS} == {rid: ("not_applicable", "needs_review")
                                                                       for rid in LEVEL_FLAGS}
        # (merge train 2: with no `all_levels` no stair is traced to its door out (#345's round 3, #355), so the rules
        # that route to an exit need review too: only ever toward review)
        assert set(moved) - set(LEVEL_FLAGS) <= UNTRACED_ROUTED and all(v[1] == "needs_review" for v in moved.values())


@pytest.mark.parametrize("fact, kept", [("underground_building", ()), ("high_rise_building", ())])
def test_a_stated_underground_or_high_rise_building_outranks_the_models_levels(laws, fact, kept):
    """The architect states what the model's two levels can't hold: a floor more than 30 ft below the level of exit
    discharge (405.1), or one more than 75 ft up (202). The levels' facts it speaks to are left out, so their flags are
    a person's check again, all three (an underground building's deep floors are stories the levels don't hold:
    review round 4)."""
    desc = _with_stairs(build.interior_of())
    desc["building"] = {**desc["building"], fact: True}
    got = egress.check(laws, desc, VALUES, ALLOWED, ground=FLAT)["results"]
    for rid in LEVEL_FLAGS:
        assert got[rid] == ("not_applicable" if rid in kept else "needs_review"), (fact, rid, got[rid])


# ---- the corridor's facts and asks (2026-11-26: the egress UI audit's finding 5) ----------------------------------------

RATING_R = "general.bc_table_1020_2_r"


# an NFPA 13R system 903.3.1.2 is known to permit: Group R-2 alone (the apartment's), two stories above grade plane,
# its heights stated within items 2 and 3 (code_scope.nfpa_13r_counts)
COUNTED_13R = {"sprinkler_system": "nfpa_13r", "stories_above_grade_plane": 2, "nfpa_13r_heights_within": True}


def _corridor_case(rating=None, functions=True, **building):
    desc = build.interior_of()
    for r in desc["rooms"]:
        if not functions:
            r.pop("function", None)
        if r.get("use") == "corridor" and rating is not None:
            r["fire_rating_hours"] = rating
    desc["building"] = {**desc["building"], **building}
    return desc


def test_the_corridor_asks_are_the_rooms_functions_and_its_stated_rating_never_by_hand_for_want_of_a_field(routes):
    """Before: with no room function stated, each corridor's occupant load said "work out by hand: Gordium has no
    field for it yet", though the model gives the load once the rooms' functions are set (the story's load bounds
    the corridor's where no other level reaches it, group 4a); and the corridor's fire rating had no way in at all.
    Now the corridor rows ask for the rooms' functions (selecting the rooms that lack one, never the corridor), and
    for the corridor walls' rating by the corridor room's own field; no ask says "field"."""
    from design_checker import panel_data, ui_data
    from design_checker.each_part import GORDIUM_GAPS
    got = _check(_corridor_case(functions=False, other_level_egress_into_corridors=False), routes)
    apartments = {p["id"] for p in got["interior"]["parts"]["space"] if p["name"].startswith("Apartment")}
    items = [i for i in got["items"] if i["rule"] in (RATING_R, "general.bc_table_1020_3_corridor_width")]
    assert len(items) == 4 and all(i["status"] == present.REVIEW for i in items)
    for i in items:
        asks = [ui_data._from_cause(c, "corridor") for c in i["causes"]]
        assert not any("field" in a["headline"] for a in asks), asks
        fn = [a for a in asks if a.get("field") == "rooms[].function"]
        assert fn and set(fn[0]["elements"]) <= apartments and fn[0]["elements"], (i["name"], asks)
    rated = [i for i in got["items"] if i["rule"] == "general.bc_1020_2_fire_partitions"]
    assert rated and all(ui_data._from_cause(c, "corridor").get("field") == "rooms[].fire_rating_hours"
                         for i in rated for c in i["causes"] if c.get("measure") == "corridor_fire_rating_hours")
    assert panel_data.MEASURE_FIELDS["corridor_fire_rating_hours"] in ui_data.FIELD_HEADLINES and GORDIUM_GAPS


def _rated(routes, desc):
    """The building's routes as measured (`routes`) with each corridor's stated facts read again from `desc` by the
    routes' own reader (model_measurement.routes._corridor_stated): a stated fact changes no geometry."""
    from model_measurement.routes import CORRIDOR_STATED, _corridor_stated
    got = copy.deepcopy(routes)
    items = {r["id"]: r for r in desc["rooms"]}
    for c in got["parts"]["corridor"]:
        for m in CORRIDOR_STATED:
            c["measures"].pop(m, None)
            c["not_measured"].pop(m, None)
        _corridor_stated(c, items.get(c["id"]))
    return got


@pytest.fixture(scope="module")
def unrated(routes):
    """The apartment with an NFPA 13R system that counts (two stories, its heights stated within 903.3.1.2's: the 13R
    limits PR) and no other level reaching its corridors, no rating stated."""
    return _check(_corridor_case(other_level_egress_into_corridors=False, **COUNTED_13R), routes)


@pytest.mark.parametrize("rating, want", [(1, "pass"), (0.5, "pass"), (0, present.REVIEW), (None, present.REVIEW)])
def test_a_stated_corridor_rating_moves_table_1020_2s_row(routes, unrated, rating, want):
    """Group R-2 with an NFPA 13R system, no other level reaching the corridors: the corridor's load is two readings,
    none and the story's (257.1); Table 1020.2's R row asks a 0.5-hour rating over 10 occupants with the sprinkler
    system. A stated rating of 0.5 or 1 hour complies at both; 0 complies only at none (needs review, never a pass);
    not stated, it needs review as before. Only the rows reading the rating move, and never to a fail here."""
    base = unrated
    desc = _corridor_case(rating, other_level_egress_into_corridors=False, **COUNTED_13R)
    now = _check(desc, _rated(routes, desc))
    assert all(c["measures"].get("corridor_fire_rating_hours") == rating for c in now["interior"]["parts"]["corridor"])
    assert now["results"][RATING_R] == want, now["results"][RATING_R]
    rules = {r["id"]: r for r in load(REPO / "regulations/jurisdictions/new_york/new_york_state_building"
                                      / "5_building_code_rules/drafted/general.yaml")["rules"]}
    for k in (k for k in now["results"] if now["results"][k] != base["results"].get(k)):
        assert "corridor_fire_rating_hours" in str([rules[k].get(f) for f in ("check", "review_when", "applies_when")]), k
        assert base["results"][k] == present.REVIEW and now["results"][k] != "fail", (k, now["results"][k])



@pytest.mark.parametrize("left_out", ["stories_above_grade_plane", "nfpa_13r_heights_within"])
def test_a_corridor_rating_never_passes_on_a_13r_system_whose_limits_arent_stated(routes, left_out):
    """The 13R limits PR: the same rated corridor, its NFPA 13R system's stories or heights not stated: whether it is a
    903.3.1.2 system isn't known, so Table 1020.2's sprinklered row needs review, never a pass on the statement alone;
    stated broken (five stories, or heights not within) it isn't one, and the row reads as with no system."""
    building = {k: v for k, v in COUNTED_13R.items() if k != left_out}
    desc = _corridor_case(1, other_level_egress_into_corridors=False, **building)
    assert _check(desc, _rated(routes, desc))["results"][RATING_R] == present.REVIEW
    for broken in ({"stories_above_grade_plane": 5}, {"nfpa_13r_heights_within": False}):
        desc = _corridor_case(1, other_level_egress_into_corridors=False, **{**COUNTED_13R, **broken})
        none = _corridor_case(1, other_level_egress_into_corridors=False, sprinkler_system="none")
        got, without = _check(desc, _rated(routes, desc)), _check(none, _rated(routes, none))
        assert got["results"][RATING_R] == without["results"][RATING_R], broken

# ---- the ceiling on an occupant load not worked out (occupant_load._bounds, 2026-11-26: the egress UI audit's 6) -------

THREE = "general.bc_1006_2_1_1_three_or_more_exits"
CEILING_FACTS = {"loads_not_by_area": False, "occupied_outdoor_areas": False}


def _no_functions(**building):
    desc = build.interior_of()
    for r in desc["rooms"]:
        r.pop("function", None)
    desc["building"] = {**desc["building"], **building}
    return desc


@pytest.mark.parametrize("sprinkler, mezzanines, ceiling", [
    ("none", False, 360),          # 1,800 sq ft / 5
    ("nfpa_13r", False, 360),      # the sprinkler system changes nothing here
    ("nfpa_13r", None, None),      # a mezzanine not ruled out (1004.2.2): no ceiling; the mezzanine fact is asked
])
def test_the_three_exit_rule_settles_on_the_floor_area_with_no_function_stated(routes, before, sprinkler, mezzanines,
                                                                              ceiling):
    """The audit's finding 6: with no room function stated, the four apartments' 1006.2.1.1 rows asked for each
    room's function, though no function can put 501 people on a 1,800 sq ft story. With the building's facts the
    ceiling needs stated (no area counted by seats, lanes or actual load, no outdoor areas the occupants use, no
    mezzanine), each apartment's row complies on the ceiling; the rows that change are only rules reading an
    occupant load, only from needs review, and never to a fail. Where one fact is missing it asks that fact (here
    mezzanines), before the rooms' functions."""
    building = {**CEILING_FACTS, "sprinkler_system": sprinkler, **({} if mezzanines is None else
                                                                   {"mezzanines": mezzanines})}
    now = _check(_no_functions(**building), routes)
    rows = [r for r in now["rows"] if r["rule"] == THREE and r["name"].startswith("Apartment")]
    assert len(rows) == 4
    if ceiling is None:
        assert {r["outcome"] for r in rows} == {present.REVIEW}
        assert all(r["bound_facts"] == ["mezzanines"] for r in rows)
        items = [i for i in now["items"] if i["rule"] == THREE and i["status"] == present.REVIEW]
        assert len(items) == 4 and all(i["causes"][0]["field"] == "building.mezzanines" for i in items), items
        return
    assert {r["outcome"] for r in rows} == {"pass"}
    assert all(f"can be at most {ceiling}" in r["reason"] for r in rows), rows[0]["reason"]
    with pytest.MonkeyPatch.context() as m:          # the same building and facts with no ceiling: what it moves
        m.setattr(occupant_load, "_bounds", lambda *a, **k: None)
        base = _check(_no_functions(**building), routes)
    rules = {r["id"]: r for r in load(REPO / "regulations/jurisdictions/new_york/new_york_state_building"
                                      / "5_building_code_rules/drafted/general.yaml")["rules"]}
    moved = {k: (base["results"][k], now["results"][k]) for k in now["results"]
             if now["results"][k] != base["results"].get(k)}
    assert THREE in moved
    for k, (was, is_) in moved.items():
        r = rules.get(k.split(":")[0])
        assert r is not None and re.search(r"(space|story)_occupant_load", str(
            [r.get(f) for f in ("check", "review_when", "applies_when")])), k
        assert was == present.REVIEW and is_ != "fail", (k, was, is_)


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
    every door complies but Level 1's stair doors (their stairs' outside doors unmarked: either may be a way in, so the
    corridor door may be the discharge, review round 7) and those outside doors (not known which way: rounds 5 and 6),
    and nothing else changes; the other way round, it needs review (how many each door serves isn't worked out, so
    under 50 can't be ruled out), never a pass and never a fail. (Merge train 2: main's form again, the stairs' doors
    out unmarked as the eval draws them; derived as their stairs' discharge (#357), they still aren't marked, so which
    way egress goes through them is still not read.)"""
    assert got["results"][KIND] == "not_applicable" and got["results"][SWING] == present.REVIEW
    desc = build.interior_of()
    for d in desc["doors"]:
        d["swings_into"] = d["sides"][1]
    stated = _check(desc, egress.measure_routes(desc, ground=FLAT))
    assert stated["results"][SWING] == present.REVIEW     # round 1: the stairs' outside doors may lead in from a patio
    desc["building"] = {**desc["building"], "occupied_outdoor_areas": False}
    stated = _check(desc, egress.measure_routes(desc, ground=FLAT))
    # review rounds 5 and 6: the stairs' outside doors aren't marked exits (the eval marks the exit at the stair door), so
    # which way egress goes through them isn't known: they need review; every other door complies
    rows = {r["id"]: r["outcome"] for r in stated["rows"] if r["rule"] == SWING}
    assert {k for k, v in rows.items() if v != "pass"} == {"L1WO", "L1EO", "L1W", "L1E"}
    assert {rows[k] for k in ("L1WO", "L1EO")} == {present.REVIEW} and stated["results"][SWING] == present.REVIEW
    assert {k for k in got["results"] if stated["results"][k] != got["results"][k]} == {
        "general.bc_1004_7_outdoor_areas", "general.bc_903_2_1_6_assembly_on_roofs"}     # Chapter 9 part b's too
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


# ---- Chapter 9 part a (2026-11-27): where a sprinkler system is required, 903.2.8 for Group R -----------------------

R_RULE = "general.bc_903_2_8_group_r_sprinklers"


def test_903_2_8_fails_the_apartment_as_stated_and_follows_each_sprinkler_system(got, routes):
    """The apartment, Group R-2 with no sprinkler system: 903.2.8 asks a system throughout every building with a
    Group R fire area, so it fails on each story, whatever its size. Stated NFPA 13 it passes; NFPA 13R needs review
    at its two stories (903.3.1.2's heights not stated: the 13R limits PR) and fails at five, where it is no
    903.3.1.2 system (its flag, naming the four stories, still shown: review round 4); NFPA 13D fails in an R-2 of
    dwelling units, not townhouses (903.3.1.3), and needs review while either isn't stated. 903.3.1.2's two flags show
    only with a 13R system, 903.3.1.3's only with a 13D one; nothing outside Chapter 9 is compared here."""
    rows = [r for r in got["rows"] if r["rule"] == R_RULE]
    assert len(rows) == 2 and {r["outcome"] for r in rows} == {"fail"} and got["results"][R_RULE] == "fail"
    cases = [({"sprinkler_system": "nfpa_13"}, "met_as_stated"),       # a pass on the stated system alone
             ({"sprinkler_system": "nfpa_13r", "stories_above_grade_plane": 2}, "needs_review"),
             ({"sprinkler_system": "nfpa_13r", "stories_above_grade_plane": 5}, "fail"),
             ({"sprinkler_system": "nfpa_13r"}, "needs_review"),
             ({"sprinkler_system": "nfpa_13d", "townhouse_units": False, "r2_sleeping_units": False}, "fail"),
             ({"sprinkler_system": "nfpa_13d", "r2_sleeping_units": False}, "needs_review")]
    for stated, want in cases:
        interior = build.interior_of()
        interior["building"] = {**interior["building"], **stated}
        now = _check(interior, routes)["results"]
        assert now[R_RULE] == want, stated
        system = stated["sprinkler_system"]
        # review round 4: 903.3.1.2's flag shows wherever 13R is stated, above four stories too (where it isn't one)
        assert now["general.bc_903_3_1_2_nfpa_13r_limits"] == ("needs_review" if system == "nfpa_13r"
                                                                else "not_applicable"), stated
        assert now["general.bc_903_3_1_3_nfpa_13d_scope"] == ("needs_review" if system == "nfpa_13d"
                                                               else "not_applicable"), stated
        assert now["general.bc_903_2_5_1_group_h_sprinklers"] == "not_applicable"
        assert now["general.bc_903_2_6_group_i_sprinklers"] == "not_applicable"


def test_a_13r_system_above_four_stories_is_said_where_the_architect_reads(routes):
    """Review round 4: with NFPA 13R stated above four stories the sprinkler fact is no (it isn't a 903.3.1.2 system),
    so the lines the architect reads must say why: 903.3.1.2's flag still shows, naming the four stories, and 716.2.2.3's
    flag never says no sprinkler system is stated."""
    interior = build.interior_of()
    interior["building"] = {**interior["building"], "sprinkler_system": "nfpa_13r", "stories_above_grade_plane": 5}
    got = _check(interior, routes)
    by_rule = {i["rule"]: i for i in got["items"] if i.get("rule")}
    assert got["results"]["general.bc_903_3_1_2_nfpa_13r_limits"] == present.REVIEW
    assert "more than four stories" in by_rule["general.bc_903_3_1_2_nfpa_13r_limits"]["reason"]
    assert "no sprinkler system stated" not in by_rule["general.bc_716_2_2_3_exit_enclosure_door_temperature_rise"]["reason"]


# ---- section group 7c (2026-11-26): Section 1011's stairs --------------------------------------------------------------

def test_its_stairs_are_not_described_so_every_stair_line_needs_review(got):
    """Before: no rule read a stair. After: Section 1011's seven rules and two flags each give one line, and the
    apartment's two stairs aren't described (its 9 by 6 ft enclosures can't hold a code-sized stair), so no flight is
    read and every line needs review, never a pass; nothing else changes (expected.yaml holds every other line as it
    was)."""
    stair = {k: v for k, v in got["results"].items() if k.startswith("general.bc_1011_")}
    assert len(stair) == 9 and set(stair.values()) == {present.REVIEW}
    assert got["interior"]["parts"]["stair"] is None
# ---- section group 6e (2026-11-26): panic and fire exit hardware ------------------------------------------------------

PANIC = "general.bc_1010_2_8_panic_hardware"


def test_panic_hardware_as_sent_and_with_each_doors_hardware_stated(got):
    """Before: 1010.2.8 complies on every door, its hardware not stated: it asks panic or fire exit hardware only in
    Groups A, E and H, and the building is one group, R-2 (a classification settles it, the code's own words: never
    "met as stated", the coordinator's decision of 2026-11-30). After, every door stated latched by an ordinary latch:
    still every door complies, and nothing else changes; 1010.2.8.1's refrigeration rooms need review (special egress
    spaces not stated), and 1010.2.13's controlled egress (Groups I-1 and I-2) doesn't apply."""
    assert got["results"][PANIC] == "pass"
    rows = [r for r in got["rows"] if r["rule"] == PANIC]
    assert len(rows) == 10 and {r["outcome"] for r in rows} == {"pass"}
    assert got["results"]["general.bc_1010_2_8_1_refrigeration_machinery_rooms"] == present.REVIEW
    assert got["results"]["general.bc_1010_2_13_controlled_egress"] == "not_applicable"
    desc = build.interior_of()
    for d in desc["doors"]:
        d["hardware"] = "latch"
    stated = _check(desc, egress.measure_routes(desc, ground=FLAT))
    assert {r["outcome"] for r in stated["rows"] if r["rule"] == PANIC} == {"pass"}
    assert {k for k in got["results"] if stated["results"][k] != got["results"][k]} == set()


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


def test_a_story_whose_room_may_seat_people_served_by_aisles_never_passes_on_travel(got, laws):
    """BCNYS 1030.7 (p.354, lines 50-51): "Where aisles are provided for seating, the distance shall be measured along
    the aisles and aisle accessways without travel over or on the seats", fixed seats or loose (1030.9, 1030.13.1). With
    the five marks No, the apartment's travel passes Table 1017.2 (its rooms all state residential, its corridors and
    exit stairs none: no seating). With one apartment's function left out, that room may be anything, a dining room or
    a meeting room with chairs, so its story's travel, measured across where seats may be, needs review, and with it
    stated a restaurant's (tables and chairs, assembly_unconcentrated) too; never a pass."""
    def row(change):
        interior = build.interior_of()
        interior["building"] = {**interior["building"], **{k: False for k in CH10_BUILDING_MARKS}}
        change(interior)
        return egress.check(laws, interior, VALUES, ALLOWED, ground=FLAT)["results"]["general.bc_table_1017_2_a_e_f1_m_r_s1"]
    assert row(lambda d: None) == "pass"
    assert row(lambda d: next(r for r in d["rooms"] if r["id"] == "L2N").pop("function")) == "needs_review"
    assert row(lambda d: next(r for r in d["rooms"] if r["id"] == "L1S").update(
        function="assembly_unconcentrated")) == "needs_review"
    assert row(lambda d: next(r for r in d["rooms"] if r["id"] == "L1S").update(function="courtroom")) == "needs_review"

    def group_a(d):                                  # review round 1: a Group A building whose assembly room isn't shown
        d["building"]["occupancy_groups"] = ["A-2"]
        for r in d["rooms"]:
            if r.get("function") is not None:
                r["function"] = "business"
    assert row(group_a) == "needs_review"

    # review round 3: the exit stairs stating a function (an assembly one here) are rooms whose use isn't known
    def stairs(d):
        for r in d["rooms"]:
            if r["id"] in ("L1SW", "L1SE", "L2SW", "L2SE"):
                r["function"] = "assembly_unconcentrated"
    assert row(stairs) == "needs_review"

    def group_a_stair(d):                            # an exit stating an assembly function shows no assembly room
        group_a(d)
        next(r for r in d["rooms"] if r["id"] == "L1SE")["function"] = "assembly_unconcentrated"
    interior = build.interior_of()
    interior["building"] = {**interior["building"], **{k: False for k in CH10_BUILDING_MARKS}}
    group_a_stair(interior)
    parts = egress.check(laws, interior, VALUES, ALLOWED, ground=FLAT)["interior"]["parts"]
    assert {s["id"]: s["measures"]["story_assembly_seating_possible"] for s in parts["story"]} == {"L1": True, "L2": True}

    # review round 4: a corridor stating a function is the same clash: it may seat people and shows no assembly room
    for fn in ("assembly_unconcentrated", "business"):
        interior = build.interior_of()
        interior["building"] = {**interior["building"], **{k: False for k in CH10_BUILDING_MARKS}}
        group_a(interior)
        next(r for r in interior["rooms"] if r["id"] == "L1C")["function"] = fn
        parts = egress.check(laws, interior, VALUES, ALLOWED, ground=FLAT)["interior"]["parts"]
        assert {s["id"]: s["measures"]["story_assembly_seating_possible"] for s in parts["story"]} ==             {"L1": True, "L2": True}, fn
    def corridor(d):                                 # not Group A: the corridor's own story only
        next(r for r in d["rooms"] if r["id"] == "L2C")["function"] = "business"
    assert row(corridor) == "needs_review"

    # review round 2: the groups sent in the check's values (which the rules read beside the building block) count too
    interior = build.interior_of()
    interior["building"] = {k: v for k, v in interior["building"].items() if k != "occupancy_groups"}
    interior["building"].update({k: False for k in CH10_BUILDING_MARKS})
    for r in interior["rooms"]:
        if r.get("function") is not None:
            r["function"] = "business"
    sent = egress.check(laws, interior, {**VALUES, "occupancy_groups": ["A-2"]}, ALLOWED, ground=FLAT)["results"]
    assert sent["general.bc_table_1017_2_a_e_f1_m_r_s1"] == "needs_review"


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
    assert len(stair) == 9 and set(stair.values()) == {present.REVIEW}, stair
    assert any("exterior walls are on 2 levels" in p for p in got["interior"]["problems"]), got["interior"]["problems"]
    one = dict(desc, story_outlines=[o for o in desc["story_outlines"] if o["level"] == "L1"])
    got = egress.check(laws, one, VALUES, ALLOWED, ground=FLAT)
    assert {v for k, v in got["results"].items() if k.startswith("general.bc_1011_")} == {"not_applicable"}


def test_a_13r_systems_limit_is_asked_by_its_own_fact_and_a_person_checks_where_no_fact_settles_it(routes):
    """The 13R limits PR's review: with an NFPA 13R system stated and two stories, the rows resting on it ask for its
    heights (Gordium: 13R heights within limits), saying the system is stated, never "not stated for the project" nor
    to set the sprinkler system again; in a building of Group R beside another group no fact can settle it, so the
    rows say a person checks."""
    def causes(**building):
        desc = build.interior_of()
        desc["building"] = {**desc["building"], **building}
        return [c for i in _check(desc, routes)["items"] for c in i.get("causes") or []
                if c.get("measure") == "sprinklered_903_3_1_2" or str(c.get("key")).endswith("sprinklered_903_3_1_2")]
    got = causes(sprinkler_system="nfpa_13r", stories_above_grade_plane=2)
    assert got and all(c["field"] == "building.nfpa_13r_heights_within" for c in got), got[:2]
    assert all(c["words"].startswith("sprinkler system (NFPA 13R): stated") and "not stated for the project"
               not in c["words"] for c in got), got[:2]
    assert all(c["words"].endswith("not stated yet: whether its heights are within 903.3.1.2's (Gordium: 13R "
                                   "heights within limits)") for c in got), got[0]["words"]   # round 3 of #288
    from design_checker import ui_data                  # review round 2 of #288: the ask the pane shows is it too
    for c in got:
        ask = ui_data._from_cause(c, "story")
        assert (ask["field"], ask["headline"]) == ("building.nfpa_13r_heights_within",
                                                   ui_data.FIELD_HEADLINES["building.nfpa_13r_heights_within"]), ask
    mixed = causes(sprinkler_system="nfpa_13r", stories_above_grade_plane=2, nfpa_13r_heights_within=True,
                   occupancy_groups=["R-2", "B"])
    assert mixed and all(c["key"] == "decide:sprinklered_903_3_1_2" and c["words"] == code_scope.NFPA_13R_BY_HAND
                         for c in mixed), mixed[:2]
    assert "903.2.6 exception 1 in a Group I-1 Condition 1 facility" in code_scope.NFPA_13R_BY_HAND   # round 3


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
        return {v for k, v in got["results"].items() if k.startswith("general.bc_1011_")}, got["interior"]["problems"]
    results, problems = stair_results(-4.8)
    assert results == {present.REVIEW} and any("more than 1/2 in above the ground" in p for p in problems), problems
    assert stair_results(-0.4)[0] == {"not_applicable"}


# ---- part b of docs/decisions/2026-11-29_ny_existing_building_code.md: new building or work on an existing one ------
# The eval building states it is a new building (eval_marks.yaml's Gordium: Project work; interior_of): every test
# above reads the Building Code's answers as worked. Left unstated, or stated work on an existing building, no pass of
# the Building Code's stands alone (design_checker/existing_work.py)

PASSES = {"general.bc_1007_1_1_remoteness", "general.bc_1007_1_1_space_remoteness",
          "general.bc_1007_1_2_space_three_or_more", "general.bc_1006_2_1_1_three_or_more_exits",
          "general.bc_1020_5_dead_end_other_groups", "general.bc_1010_1_1_door_height", "general.bc_1010_2_8_panic_hardware"}


def _work(routes, **facts):
    desc = build.interior_of()
    building = {k: v for k, v in (desc.get("building") or {}).items() if k != "existing_building_work"}
    desc["building"] = {**building, **facts}
    return _check(desc, routes)


def test_stated_a_new_building_the_hand_worked_passes_stand(got, expected):
    assert build.interior_of()["building"]["existing_building_work"] is False
    assert {k for k, v in expected["results"].items() if v == "pass"} == PASSES
    assert all(got["results"][k] == "pass" for k in PASSES)
    assert not [i for i in got["items"] if i["id"].startswith("existing_building.")]


def test_not_stated_no_pass_stands_alone_fails_stand_and_one_line_asks(routes, got):
    unsaid = _work(routes)
    asked = [i for i in unsaid["items"] if i["id"].startswith("existing_building.question")]
    assert len(asked) == 1 and asked[0]["status"] == present.REVIEW and "rules turned to needs review" in asked[0]["reason"]
    assert all(unsaid["results"][k] == "needs_review" for k in PASSES)
    assert {k for k, v in unsaid["results"].items() if v == "fail"} == {k for k, v in got["results"].items() if v == "fail"}
    assert {k: v for k, v in unsaid["results"].items() if k not in PASSES} ==         {k: v for k, v in got["results"].items() if k not in PASSES}          # nothing else moves


def test_stated_work_on_an_existing_building_no_answer_of_the_building_codes_stands(routes):
    old = _work(routes, existing_building_work=True, existing_building_method="work_area")
    assert not {"pass", "fail"} & set(old["results"].values())
    governs = [i for i in old["items"] if i["id"].startswith("existing_building.governs")]
    assert len(governs) == 1 and "Part 1227" in governs[0]["reason"]


def test_a_guarded_row_asks_the_setup_question_through_a_real_check(routes):
    """Review round 1 (skeptic 1, the cold reviewer): the guard's cause, set on the rows after the panel had read
    them, never reached an item. Through egress.check: not stated, every turned row and the question line ask one
    question on Project Information (ui_data's ask: a mark on building.existing_building_work, which the pane counts
    as a question for the architect, never a person's check), its reason never ending in "complies" and its how far
    off said for a row in review; stated existing, a person's check by hand."""
    from design_checker import panel_data, ui_data
    unsaid = _work(routes)
    turned = [i for i in unsaid["items"] if i.get("rule") in PASSES and i["status"] == present.REVIEW]
    asked = [i for i in unsaid["items"] if i["id"].startswith("existing_building.question")]
    assert len(turned) >= len(PASSES) and len(asked) == 1
    for i in turned + asked:
        [c] = i["causes"]
        assert c["kind"] == panel_data.MARK and c["field"] == "building.existing_building_work", i["id"]
        [a] = ui_data.asks_of(i, {"rule_kinds": {}})
        assert a["kind"] == ui_data.MARK and a["field"] == "building.existing_building_work", i["id"]
        assert not i["reason"].endswith("complies") and not (i.get("how_far") or "").endswith("to spare"), i["id"]
    old = _work(routes, existing_building_work=True)
    for i in [i for i in old["items"] if i.get("rule") in PASSES]:
        assert [c["kind"] for c in i["causes"]] == [panel_data.CONFIRM], i["id"]
        [a] = ui_data.asks_of(i, {"rule_kinds": {}})
        assert a["kind"] == ui_data.CONFIRM, i["id"]          # "confirm against the code", never "from you"


# ---- part c2 of the Existing Building Code plan: its own law, run for work on an existing building ------------------
EBC = "new_york/new_york_state_existing_building"


def _ebc(got):
    return [i for i in got["items"] if i.get("law_key") == EBC]


def test_the_existing_building_code_runs_only_for_stated_existing_work(routes, got):
    """Stated a new building (the eval's) or left blank, no line of the Existing Building Code's law; stated work on an
    existing building, its section with its flags, each a person's check where the work's stated facts don't rule its
    chapter out, never a pass."""
    assert EBC not in [s["key"] for s in got["sections"]] and not _ebc(got)
    assert not _ebc(_work(routes))
    old = _work(routes, existing_building_work=True)
    assert EBC in [s["key"] for s in old["sections"]]
    mine = _ebc(old)
    assert mine and {i["status"] for i in mine} == {present.REVIEW}
    # since part c3 every piece has its rule or flag: no "not checked yet" line, and no row of the law passes here
    assert not any(i["id"].endswith("not_checked_yet") or "Not checked yet" in i["name"] for i in mine)


def test_the_work_stated_rules_chapters_out_never_in(routes):
    """The flags' applies_when on the work's stated facts: Level 1 with no change of occupancy under the work area
    method takes Chapter 8's flags away (not applicable), never Chapter 7's; the prescriptive method takes both away
    (Chapter 5's method), never part a's frame; Level 2 with no shared exits or corridors and no change of occupancy
    keeps 801 and 802's, takes 804's away (804.1). Nothing becomes a pass."""
    def flags(**facts):
        got = _ebc(_work(routes, existing_building_work=True, **facts))
        return {i["rule"]: i["status"] for i in got if i.get("rule")}
    level_1 = flags(existing_building_method="work_area", alteration_level="level_1", change_of_occupancy=False)
    assert level_1["general.ebc_704_1_general"] == present.REVIEW
    assert level_1["general.ebc_802_4_interior_finish"] == present.NOT_APPLICABLE
    assert level_1["general.ebc_804_7_1_corridor_doors"] == present.NOT_APPLICABLE
    prescriptive = flags(existing_building_method="prescriptive")
    assert prescriptive["general.ebc_704_1_general"] == present.NOT_APPLICABLE
    assert prescriptive["general.ebc_301_3_1_prescriptive_compliance_method"] == present.REVIEW
    level_2 = flags(existing_building_method="work_area", alteration_level="level_2", change_of_occupancy=False,
                    shared_exits_or_corridors=False)
    assert level_2["general.ebc_802_4_interior_finish"] == present.REVIEW
    assert level_2["general.ebc_804_7_1_corridor_doors"] == present.NOT_APPLICABLE
    assert present.COMPLIES not in set(level_1.values()) | set(prescriptive.values()) | set(level_2.values())


def test_a_contradicted_level_is_unread_from_the_values_too(routes):
    """Review round 1 of part c2: a level sent in the check's values was still read after the work area drawn
    contradicted it, hiding Chapter 8's flags. Every room marked in the work area with Level 1 stated, through the
    building block or the values alike: the level line needs review, and 802.4's flag shows."""
    desc = build.interior_of()
    desc["rooms"] = [{**r, "in_work_area": True} for r in desc["rooms"]]
    base = {k: v for k, v in desc["building"].items() if k != "existing_building_work"}
    for in_values in (False, True):
        level = {"alteration_level": "level_1"}
        desc["building"] = {**base, "existing_building_work": True, "existing_building_method": "work_area",
                            "change_of_occupancy": False, **({} if in_values else level)}
        with pytest.MonkeyPatch.context() as m:
            m.setattr(egress, "measure_routes", lambda interior, **_: copy.deepcopy(routes))
            got = egress.check(egress.laws("regulations/jurisdictions/new_york/ithaca_city"), desc,
                               {**VALUES, **(level if in_values else {})}, ALLOWED, ground=FLAT)
        mine = {i.get("rule") or i["id"]: i["status"] for i in _ebc(got)}
        assert mine["general.ebc_802_4_interior_finish"] == present.REVIEW, in_values
        assert any(k.endswith("existing_building.level_check") for k in mine), in_values


def test_a_work_fact_the_block_and_values_state_two_ways_is_read_as_neither(routes):
    """Review round 2 of part c2: Level 1 and no change of occupancy in the building block, but a change of occupancy
    in the check's values: neither is read, so Chapter 8's flags show (802.4 needs review), never hidden by the
    block's no."""
    desc = build.interior_of()
    base = {k: v for k, v in desc["building"].items() if k != "existing_building_work"}
    desc["building"] = {**base, "existing_building_work": True, "existing_building_method": "work_area",
                        "alteration_level": "level_1", "change_of_occupancy": False}
    with pytest.MonkeyPatch.context() as m:
        m.setattr(egress, "measure_routes", lambda interior, **_: copy.deepcopy(routes))
        got = egress.check(egress.laws("regulations/jurisdictions/new_york/ithaca_city"), desc,
                           {**VALUES, "change_of_occupancy": True}, ALLOWED, ground=FLAT)
    mine = {i.get("rule"): i["status"] for i in _ebc(got) if i.get("rule")}
    assert mine["general.ebc_802_4_interior_finish"] == present.REVIEW


def test_stated_facts_set_aside_the_day_care_and_fire_command_center_flags(no_mall, laws):
    """The needs-review audit (docs/audits/2026-11-29_needs_review_audit.md, class 1): facts the architect already
    states settle flags that didn't read them. No care facility (no one outside the household receives care or day
    care) sets aside 308.5's five classification flags, each about a place of care; stated yes, or stated Group I-4,
    they stay, and so does a room, a group or a use that shows care. Not a high-rise, no aircraft-related occupancy, no
    assembly spaces and no fixed seating, in a building stated Group R-2, sets aside 911.1's fire command center
    (403.4.6, 412.2.3.2 and 909.16 are the only sections requiring one; A, F-1 and S-1 aren't stated); any one alone,
    or a building of two groups, keeps it. Nothing else moves."""
    care = [k for k in no_mall["results"] if k.startswith("general.bc_308_5")]
    assert len(care) == 5 and all(no_mall["results"][k] == "needs_review" for k in care)
    fcc = "general.bc_911_1_fire_command_center"
    assert no_mall["results"][fcc] == "needs_review"

    def moved(building, groups=None):
        interior = build.interior_of()
        interior["building"] = {**interior["building"], **NO_MALL, **building}
        if groups:
            interior["building"]["occupancy_groups"] = groups
        now = egress.check(laws, interior, VALUES, ALLOWED, ground=FLAT)["results"]
        return {k: (no_mall["results"][k], now[k]) for k in no_mall["results"] if no_mall["results"][k] != now[k]}

    assert moved({"care_facility": False}) == {k: ("needs_review", "not_applicable") for k in care}
    assert {k: v for k, v in moved({"care_facility": True}).items() if k in care} == {}
    assert {k: v for k, v in moved({"care_facility": False}, ["I-4"]).items() if k in care} == {}
    # review round 4: a building use of care (Gordium: Use: day care, a nursing home, a hospital) outranks a stated No
    for use in code_scope.CARE_LOT_USES:
        interior = build.interior_of()
        interior["building"] = {**interior["building"], **NO_MALL, "care_facility": False, "occupancy_groups": ["E"]}
        now = egress.check(laws, interior, {**VALUES, "use": use}, ALLOWED, ground=FLAT)["results"]
        assert {k: now[k] for k in care} == {k: "needs_review" for k in care}, use
    # review round 3: a stated group of care (I-1, I-2, R-4; beside R-2 too) outranks a stated No
    for groups in (["I-1"], ["I-2"], ["R-4"], ["R-2", "I-1"]):
        assert {k: v for k, v in moved({"care_facility": False}, groups).items() if k in care} == {}, groups
    # review round 2: a room of care (Gordium: Function or Use) outranks a stated No: the flags stay
    for room in ({"function": "day_care"}, {"use": "day_care"}, {"function": "inpatient_treatment"},
                 {"function": "outpatient"}, {"function": "institutional_sleeping"}):
        assert code_scope.building_measures({"occupancy_groups": ["R-2"], "care_facility": False},
                                            {"rooms": [room]})["care_facility"] is True, room
    interior = build.interior_of()
    interior["building"] = {**interior["building"], **NO_MALL, "care_facility": False}
    interior["rooms"][0]["function"] = "day_care"
    now = egress.check(laws, interior, VALUES, ALLOWED, ground=FLAT)["results"]
    assert {k: now[k] for k in care} == {k: "needs_review" for k in care}
    four = {"high_rise_building": False, "aircraft_related_occupancy": False, "assembly_spaces": False,
             "assembly_fixed_seating": False}
    all4 = moved(four)
    assert all4.pop(fcc) == ("needs_review", "not_applicable")
    alone = [moved({k: v}) for k, v in four.items()]
    assert all(fcc not in got for got in alone)
    # what the four facts move together, but for 911.1, is what the high-rise and aircraft facts move alone and the
    # two assembly facts together (1030's flags read both)
    parts = [moved({"high_rise_building": False}), moved({"aircraft_related_occupancy": False}),
             moved({"assembly_spaces": False, "assembly_fixed_seating": False})]
    assert fcc not in parts[2]
    assert all4 == {k: v for got in parts for k, v in got.items()}
    # review round 1: 909.16 puts smoke-protected assembly seating's smoke control panel in a fire command center
    assert fcc not in moved({**four, "assembly_spaces": True})
    assert fcc not in moved(four, ["R-2", "B"])


def test_the_existing_building_codes_measured_rules_run_on_the_work_area(routes):
    """Part c3: 804.6.1.1 and 804.6.2 run on the rooms and doors marked in the work area. Stated Level 3 under the work
    area method with every room marked: the exit enclosures pass 804.6.1.1 (they are exits); the rooms whose occupant
    load isn't worked out need review, never a pass. With no room marked, no row of either passes."""
    def rows(mark):
        desc = build.interior_of()
        desc["rooms"] = [{**r, **({"in_work_area": True} if mark else {})} for r in desc["rooms"]]
        desc["building"] = {**{k: v for k, v in desc["building"].items() if k != "existing_building_work"},
                            "existing_building_work": True, "existing_building_method": "work_area",
                            "alteration_level": "level_3", "change_of_occupancy": False}
        got = egress.check(egress.laws("regulations/jurisdictions/new_york/ithaca_city"), desc, VALUES, ALLOWED, ground=FLAT)
        return {(r["rule"], r["id"]): r["outcome"] for r in got["rows"] if r["rule"] in (
            "general.ebc_804_6_1_1_two_egress_doorways", "general.ebc_804_6_2_door_swing")}
    marked = rows(True)
    assert marked[("general.ebc_804_6_1_1_two_egress_doorways", "L1SE")] == "pass"
    for room in ("L1N", "L1S"):                       # their occupant loads not worked out: never a pass
        assert marked[("general.ebc_804_6_1_1_two_egress_doorways", room)] == "needs_review", room
    assert {o for (rule, _), o in marked.items() if rule == "general.ebc_804_6_2_door_swing"} == {"needs_review"}
    unmarked = rows(False)
    assert unmarked and "pass" not in set(unmarked.values())


def test_a_doors_work_area_ask_opens_its_rooms_never_the_door(routes):
    """Review rounds 2 and 3 of part c3: a door whose rooms aren't marked asked the architect to mark the door, which
    can't hold Gordium: Work area: the ask names the rooms not marked, and the field is the room's."""
    from design_checker import ui_data
    desc = build.interior_of()
    desc["rooms"] = [{**r, **({"in_work_area": True} if r["level"] == "L1" else {})} for r in desc["rooms"]]
    desc["building"] = {**{k: v for k, v in desc["building"].items() if k != "existing_building_work"},
                        "existing_building_work": True, "existing_building_method": "work_area",
                        "alteration_level": "level_3", "change_of_occupancy": False}
    got = egress.check(egress.laws("regulations/jurisdictions/new_york/ithaca_city"), desc, VALUES, ALLOWED, ground=FLAT)
    level2 = {r["id"] for r in desc["rooms"] if r["level"] == "L2"}
    asks = [c for i in got["items"] if i.get("rule") == "general.ebc_804_6_2_door_swing" and "L2" in i["id"]
            for c in i.get("causes") or [] if c.get("measure") == "moe_door_in_work_area"]
    assert asks and all(set(c["elements"]) <= level2 and c.get("field") == "rooms[].in_work_area" for c in asks)


def _dead_end_rows(room_function=None, story_outside=None, length=80.0, group="R-1"):
    """804.8's row per corridor, every room marked in the work area under stated Level 3, the Level 1 corridor's dead
    end set to `length` (least width 4 ft), L1S given `room_function`, and L1's rooms-exit-outside set where given."""
    real = egress.measure_routes

    def measured(interior, **kw):
        got = real(interior, **kw)
        for c in got["parts"]["corridor"]:
            if c["id"] == "L1C":
                c["measures"].update(corridor_dead_end_length=length, corridor_dead_end_least_width=4.0)
        for s in got["parts"]["story"]:
            if s["id"] == "L1" and story_outside is not None:
                s["measures"]["story_rooms_exit_directly_outside"] = story_outside
                s["not_measured"].pop("story_rooms_exit_directly_outside", None)
        return got
    desc = build.interior_of()
    desc["rooms"] = [{**r, "in_work_area": True, **({"function": room_function} if room_function and r["id"] == "L1S"
                                                    else {})} for r in desc["rooms"]]
    desc["building"] = {**{k: v for k, v in desc["building"].items() if k != "existing_building_work"},
                        "existing_building_work": True, "existing_building_method": "work_area",
                        "alteration_level": "level_3", "change_of_occupancy": False, "occupancy_groups": [group]}
    with pytest.MonkeyPatch.context() as m:
        m.setattr(egress, "measure_routes", measured)
        got = egress.check(egress.laws("regulations/jurisdictions/new_york/ithaca_city"), desc, VALUES, ALLOWED, ground=FLAT)
    return {r["id"]: r for r in got["rows"] if r["rule"] == "general.ebc_804_8_dead_end_corridors"}


def test_804_8_passes_the_apartments_corridors_and_reads_the_building_codes_occupant_loads():
    """804.8 on the drawn apartment: neither corridor has a dead end, so both pass. The Existing Building Code has no
    Table 1004.5 of its own: its rooms' occupant loads are now worked out from the Building Code's (cross-law
    citation), so 804.6.1.1's apartments are held on the two readings of their load, not on a load never worked out."""
    desc = build.interior_of()
    desc["rooms"] = [{**r, "in_work_area": True} for r in desc["rooms"]]
    desc["building"] = {**{k: v for k, v in desc["building"].items() if k != "existing_building_work"},
                        "existing_building_work": True, "existing_building_method": "work_area",
                        "alteration_level": "level_3", "change_of_occupancy": False}
    got = egress.check(egress.laws("regulations/jurisdictions/new_york/ithaca_city"), desc, VALUES, ALLOWED, ground=FLAT)
    rows = {(r["rule"], r["id"]): r for r in got["rows"]}
    assert rows[("general.ebc_804_8_dead_end_corridors", "L1C")]["outcome"] == "pass"
    assert rows[("general.ebc_804_8_dead_end_corridors", "L2C")]["outcome"] == "pass"
    assert "occupant load area" in rows[("general.ebc_804_6_1_1_two_egress_doorways", "L1N")]["reason"]


def test_804_8_fails_a_long_dead_end_only_where_the_story_surely_needs_two_exits():
    """The eval of 804.8's fail: an 80 ft dead end (4 ft wide) on a Group R-1 story whose occupant load is over 49 under
    both readings (a gaming floor in L1S), its rooms shown not to exit directly outside: over every allowance, a fail.
    The same dead end where the rooms' exits outside aren't known (1006.3.4 item 2 may allow one exit), or where the
    story holds 49 or fewer (Table 1006.3.4(2) may allow one exit, and then 1020.5 sets no dead-end limit), or in
    Group R-2 (Table 1006.3.4(1) counts dwelling units), needs review: never a pass. A 45 ft one needs review
    (exceptions 2 to 4 may allow an existing one)."""
    assert _dead_end_rows("gaming_floor", story_outside=False)["L1C"]["outcome"] == "fail"
    assert _dead_end_rows("gaming_floor")["L1C"]["outcome"] == "needs_review"
    assert _dead_end_rows(None, story_outside=False)["L1C"]["outcome"] == "needs_review"
    assert _dead_end_rows("gaming_floor", story_outside=False, group="R-2")["L1C"]["outcome"] == "needs_review"
    assert _dead_end_rows("gaming_floor", story_outside=False, length=45.0)["L1C"]["outcome"] == "needs_review"
    assert _dead_end_rows("gaming_floor", story_outside=False, length=33.0)["L1C"]["outcome"] == "pass"


def test_804_8_a_dead_end_across_the_work_area_line_is_a_persons_check_never_a_mark():
    """Review round 2 of 804.8: a dead end running through corridor rooms marked in the work area and out of it needs
    review, and its card asked the architect to mark a room already marked (Gordium: Work area). No mark settles it:
    the card is a person's check. L1C's dead end (80 ft, 4 ft) is set to run through L1C, marked in, and L2C, marked
    out (the rooms only stand in for two corridor rooms: the marks are what is read)."""
    from model_measurement.routes import work_area
    real = egress.measure_routes

    def measured(interior, **kw):
        got = real(interior, **kw)
        for c in got["parts"]["corridor"]:
            if c["id"] == "L1C":
                c["measures"].update(corridor_dead_end_length=80.0, corridor_dead_end_least_width=4.0)
                c.setdefault("more", {})["dead_end"] = {"rooms": ["L1C", "L2C"]}
        work_area.annotate(got["parts"], interior)
        return got
    desc = build.interior_of()
    desc["rooms"] = [{**r, "in_work_area": r["id"] != "L2C"} for r in desc["rooms"]]
    desc["building"] = {**{k: v for k, v in desc["building"].items() if k != "existing_building_work"},
                        "existing_building_work": True, "existing_building_method": "work_area",
                        "alteration_level": "level_3", "change_of_occupancy": False, "occupancy_groups": ["R-1"]}
    with pytest.MonkeyPatch.context() as m:
        m.setattr(egress, "measure_routes", measured)
        got = egress.check(egress.laws("regulations/jurisdictions/new_york/ithaca_city"), desc, VALUES, ALLOWED, ground=FLAT)
    (row,) = [r for r in got["rows"] if r["rule"] == "general.ebc_804_8_dead_end_corridors" and r["id"] == "L1C"]
    assert row["outcome"] == "needs_review"
    (item,) = [i for i in got["items"] if i.get("rule") == "general.ebc_804_8_dead_end_corridors" and i["id"].endswith("/L1C")]
    mine = [c for c in item.get("causes") or [] if "work area" in c["words"]]
    assert mine and all(c["kind"] == "decide" and c.get("measure") is None and "a person checks" in c["words"]
                        for c in mine), mine


def test_804_5_1_1_needs_review_on_the_apartment_whose_stairs_this_story_cant_show_lead_out():
    """804.5.1.1 on the drawn apartment, every room in the work area under stated Level 3. Level 2 has no door to
    outside, and each story draws its stairs as rooms of their own, so its stairs aren't shown to reach the exit
    discharge (BCNYS 1006.3.3): needs review. Level 1's stairs may discharge back through the story (1028.1) where
    their doors out aren't known: with no ground stated nothing is derived, and it needs review too. (Merge train 2:
    with the eval's stated ground, flat at 0, each stair's door straight outside is derived as its discharge (#357),
    so every room of Level 1 reaches the two stairs, 0.599 of the diagonal apart: it passes where the building states
    no corridor is within a dwelling unit, and needs review where that isn't stated (a corridor is then never taken as
    shared: #351), never a fail.)"""
    def rows(within, ground=FLAT):
        desc = build.interior_of()
        desc["rooms"] = [{**r, "in_work_area": True} for r in desc["rooms"]]
        desc["building"] = {**{k: v for k, v in desc["building"].items() if k != "existing_building_work"},
                            "existing_building_work": True, "existing_building_method": "work_area",
                            "alteration_level": "level_3", "change_of_occupancy": False,
                            **({"corridors_within_dwelling_units": within} if within is not None else {})}
        got = egress.check(egress.laws("regulations/jurisdictions/new_york/ithaca_city"), desc, VALUES, ALLOWED,
                           ground=ground)
        rows.items = [i for i in got["items"] if i.get("rule") == "general.ebc_804_5_1_1_single_exit_buildings"]
        return {r["id"]: r["outcome"] for r in got["rows"] if r["rule"] == "general.ebc_804_5_1_1_single_exit_buildings"}
    assert rows(False) == {"L1": "pass", "L2": "needs_review"}
    # the pass says what it rests on: the stairs' doors out derived from the model, at the ground stated (the
    # coordinator, merge train 2), beside the corridors read as shared
    (l1,) = [i for i in rows.items if i["status"] == present.COMPLIES]
    assert ("Stair East L1 and Stair West L1 are taken to discharge by their doors out worked out from the model, not "
            "marked" in l1["reason"] and "at the ground stated, flat at 0 ft" in l1["reason"]
            and "counted as shared" in l1["reason"]), l1["reason"]
    assert rows(None) == {"L1": "needs_review", "L2": "needs_review"}
    assert rows(False, None) == {"L1": "needs_review", "L2": "needs_review"}      # no ground: no door out derived


def _corridor_story(tenant_hall=False, rows=False):
    """A corridor with an exterior exit door at each end, 35.5 ft apart, and three rooms off it, every room in the work
    area under stated Level 3 (test_routes_exits_reached.corridor). `tenant_hall`: its east exit instead in a back
    corridor of another tenant's, entered by an ordinary door from the public one (or, "passage", joined to it by an
    opening, no door: round 3)."""
    sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))
    from test_routes_exits_reached import corridor
    from routes_layouts import door, rect, room
    desc = corridor(exits=("x",) if tenant_hall else ("x", "y"), within=False)
    if tenant_hall == "passage":
        desc["rooms"].append(room("cA", rect(35.5, -6.5, 50, -0.5), use="corridor", pass_through=True))
        desc["passages"] = desc.get("passages", []) + [{"rooms": ["c", "cA"], "line": [[35.5, -6.5], [35.5, -0.5]]}]
        desc["doors"].append(door("dy", (50.25, -3.5), (0, 1), ("cA", "outside"), exit_id="y"))
    elif tenant_hall:
        desc["rooms"].append(room("cA", rect(36, -6.5, 50, -0.5), use="corridor", pass_through=True))
        desc["doors"] += [door("cAd", (35.75, -3.5), (0, 1), ("c", "cA")),
                          door("dy", (50.25, -3.5), (0, 1), ("cA", "outside"), exit_id="y")]
    if tenant_hall:
        desc["story_outlines"] = [{"level": "L1", "outer": [list(p) for p in rect(-0.5, -7, 50.5, 18.5)],
                                   "inner": [list(p) for p in rect(0, -6.5, 50, 18)]}]
    for r in desc["rooms"]:
        r["in_work_area"] = True
    desc["building"] = {**desc.get("building", {}), "existing_building_work": True, "existing_building_method":
                        "work_area", "alteration_level": "level_3", "change_of_occupancy": False}
    got = egress.check(egress.laws("regulations/jurisdictions/new_york/ithaca_city"), desc, VALUES, ALLOWED, ground=FLAT)
    mine = [r for r in got["rows"] if r["rule"] == "general.ebc_804_5_1_1_single_exit_buildings"]
    return mine if rows else {r["id"]: r["outcome"] for r in mine}


def test_804_5_1_1_passes_a_story_whose_every_room_reaches_two_exits():
    """End to end: each room's one door opens onto the corridor, whose exterior exit doors at its two ends are over
    half the story's diagonal apart: every room reaches two separate exits, the story's single exit isn't relied on,
    a pass. With the east exit in another tenant's own back corridor (entered by an ordinary door), the rooms may reach
    it only through that tenant's space (1016.2.1, a skeptic on 804.5.1.1): needs review, never a pass."""
    assert _corridor_story() == {"L1": "pass"}
    assert _corridor_story(tenant_hall=True) == {"L1": "needs_review"}
    assert _corridor_story(tenant_hall="passage") == {"L1": "needs_review"}   # joined by an opening (round 3)
    (row,) = _corridor_story(rows=True)                        # the pass says what it rests on: the corridor, with no
    assert any("no Gordium: Unit mark are counted as shared" in w for w in row.get("rests_on") or []), row   # unit


def test_smokeproof_enclosures_are_required_only_where_a_section_requires_them(no_mall, laws):
    """The needs-review audit (docs/audits/2026-11-29_needs_review_audit.md, class 1): 1023.12 requires smokeproof
    enclosures only "Where required by Section 403.5.4, 405.7.2 or 412.2.2.1" (high-rise buildings, underground
    buildings, airport traffic control towers). The apartment stated none of the three sets it aside; any one left
    blank keeps it. Nothing else moves but what each fact already sets aside alone."""
    rid = "general.bc_1023_12_smokeproof_enclosures"
    assert no_mall["results"][rid] == "needs_review"

    def moved(building):
        interior = build.interior_of()
        interior["building"] = {**interior["building"], **NO_MALL, **building}
        now = egress.check(laws, interior, VALUES, ALLOWED, ground=FLAT)["results"]
        return {k: (no_mall["results"][k], now[k]) for k in no_mall["results"] if no_mall["results"][k] != now[k]}

    three = {"high_rise_building": False, "underground_building": False, "aircraft_related_occupancy": False}
    all3 = moved(three)
    assert all3.pop(rid) == ("needs_review", "not_applicable")
    alone = [moved({k: v}) for k, v in three.items()]
    assert all(rid not in got for got in alone)
    # what the three move together, but for 1023.12 and the two smokeproof flags PR C sets aside on None with the
    # three, is what each moves alone
    assert {k: v for k, v in all3.items() if not k.startswith("general.bc_1023_12_")} == \
        {k: v for got in alone for k, v in got.items()}


def test_a_sprinklered_r2_requires_no_area_of_refuge(no_mall, laws):
    """The needs-review audit (docs/audits/2026-11-29_needs_review_audit.md, class 1): only 1009.3.3 (stairways) and
    1009.4.2 (elevators) require an area of refuge, and each sets them aside in a building sprinklered throughout per
    903.3.1.1 or 903.3.1.2 (exception 2). 1009.6 and 1009.6.2, which bind "every required area of refuge", are set
    aside on the apartment stated NFPA 13R with 903.3.1.2's limits known to hold (Group R-2, two stories, its heights
    within); a 13R system whose heights aren't stated (not counted yet), or none, keeps them a person's check. Review
    round 1: 1009.6.1, 1009.6.3, 1009.6.4 and 1009.6.5 say "an area of refuge" or "each area of refuge", not a required
    one, so one provided anyway is still held to them: they stay a person's check whatever the sprinkler system."""
    required = ["general.bc_1009_6_areas_of_refuge", "general.bc_1009_6_2_area_of_refuge_stairway_or_elevator_access"]
    any_provided = ["general.bc_1009_6_1_area_of_refuge_travel_distance", "general.bc_1009_6_3_area_of_refuge_size",
                    "general.bc_1009_6_4_area_of_refuge_separation",
                    "general.bc_1009_6_5_area_of_refuge_two_way_communication"]
    assert sorted(required + any_provided) == sorted(k for k in no_mall["results"] if k.startswith("general.bc_1009_6"))
    assert all(no_mall["results"][k] == "needs_review" for k in required + any_provided)

    def results(**building):
        interior = build.interior_of()
        interior["building"] = {**interior["building"], **NO_MALL, **building}
        return egress.check(laws, interior, VALUES, ALLOWED, ground=FLAT)["results"]

    counted = results(sprinkler_system="nfpa_13r", stories_above_grade_plane=2, nfpa_13r_heights_within=True)
    assert {k: counted[k] for k in required} == {k: "not_applicable" for k in required}
    assert {k: counted[k] for k in any_provided} == {k: "needs_review" for k in any_provided}
    not_known = results(sprinkler_system="nfpa_13r", stories_above_grade_plane=2)
    assert {k: not_known[k] for k in required} == {k: "needs_review" for k in required}
    stated_none = results(sprinkler_system="none")
    assert {k: stated_none[k] for k in required} == {k: "needs_review" for k in required}
    # the words shown never carry a stray quote (review round 1)
    book = load(REPO / "regulations/jurisdictions/new_york/new_york_state_building/5_building_code_rules/drafted/general.yaml")
    notes = [e.get("note") or "" for r in book["rules"] if r["id"].startswith("general.bc_1009_6")
             for e in r.get("examples") or []]
    assert notes and not any(".' " in n for n in notes)


def test_804_5_1_1_a_corridor_marked_one_units_own_never_lends_its_exits():
    """Round 4 (a skeptic): the corridor story with its hall marked dwelling unit 1's own room (Gordium: Unit), bedrooms
    of unit 2 opening only onto it: they reached both exits only through unit 1, and the story passed. BCNYS 1016.2.1:
    "without passing through adjacent tenant spaces, dwelling units and sleeping units": needs review."""
    sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))
    from test_routes_exits_reached import corridor
    desc = corridor(within=False)
    for r in desc["rooms"]:
        r["unit"] = {"c": "1", "b0": "1", "b1": "2", "b2": "2"}[r["id"]]
        r["in_work_area"] = True
    desc["building"] = {**desc.get("building", {}), "existing_building_work": True, "existing_building_method":
                        "work_area", "alteration_level": "level_3", "change_of_occupancy": False}
    got = egress.check(egress.laws("regulations/jurisdictions/new_york/ithaca_city"), desc, VALUES, ALLOWED, ground=FLAT)
    assert {r["id"]: r["outcome"] for r in got["rows"] if r["rule"] == "general.ebc_804_5_1_1_single_exit_buildings"} \
        == {"L1": "needs_review"}


@pytest.mark.parametrize("kind", ["exit_passageway", "exit_enclosure"])
def test_804_5_1_1_an_exit_room_marked_one_units_own_never_lends_its_exit(kind):
    """#351's confirming skeptic: dwelling unit 1's own back hall h (Gordium: Unit "1", use other), entered from the
    shared corridor by a door marked an exit (a passageway, or a unit's private stair), with its own door out: unit 2's
    bedrooms reached their second exit only by entering unit 1's room (BCNYS 1016.2.1), and the story passed. An exit
    room carrying a unit mark now holds the figure: needs review."""
    sys.path.insert(0, str(REPO / "packages/model_measurement/tests"))
    from test_routes_exits_reached import corridor, outline
    from routes_layouts import door, rect, room
    desc = corridor(within=False, exits=("x",))
    for r in desc["rooms"]:
        r["unit"] = {"c": None, "b0": "2", "b1": "2", "b2": "1"}[r["id"]]
    desc["rooms"].append(room("h", rect(36, -6.5, 46, 10), use="other", lockable=False, pass_through=False, unit="1"))
    desc["doors"] += [door("dh", (35.75, -3.5), (0, 1), ("c", "h"), exit_id="h", kind=kind),
                      door("ho", (46.25, 0), (0, 1), ("h", "outside"), exit_id="h")]
    desc["story_outlines"] = [outline(-0.5, -7, 46.5, 18.5)]
    for r in desc["rooms"]:
        r["in_work_area"] = True
    desc["building"] = {**desc.get("building", {}), "existing_building_work": True, "existing_building_method":
                        "work_area", "alteration_level": "level_3", "change_of_occupancy": False}
    got = egress.check(egress.laws("regulations/jurisdictions/new_york/ithaca_city"), desc, VALUES, ALLOWED, ground=FLAT)
    assert {r["id"]: r["outcome"] for r in got["rows"] if r["rule"] == "general.ebc_804_5_1_1_single_exit_buildings"} \
        == {"L1": "needs_review"}
