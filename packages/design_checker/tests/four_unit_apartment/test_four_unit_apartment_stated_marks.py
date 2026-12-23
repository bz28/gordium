"""The four-unit apartment's Building Code eval (test_data/test_sites/new_york/ithaca_city/four_unit_apartment): the
Project Information marks and building facts stated on the apartment move only the rows that read them, never to a pass
the hand-work doesn't give. The building, its fixtures and its stated ground are in four_unit_case.py and conftest.py
beside this file."""

import re
import sys
from pathlib import Path

import pytest

from design_checker import code_scope, egress
from rule_format.rulebook import REPO, load

sys.path.insert(0, str(Path(__file__).resolve().parent))   # four_unit_case beside this file
from four_unit_case import ALLOWED, build, FLAT, NO_MALL, VALUES  # noqa: E402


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
        d["building"]["occupancy_groups"] = ["R-2", "A-2"]     # the apartments beside it (GOD-64: never A-2 alone)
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
