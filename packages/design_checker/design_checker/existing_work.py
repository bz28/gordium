"""Work on an existing building: what the Building Code of New York State's answers mean when the work is a
renovation, a change of use or an addition (docs/decisions/2026-11-29_ny_existing_building_code.md, part b).

The 2025 Existing Building Code of New York State (EBCNYS, 19 NYCRR Part 1227) governs work on an existing building,
by one of three methods the applicant selects (301.3): prescriptive (Chapter 5: the BCNYS for new construction),
work area (Chapters 6 to 12: its own egress limits, some stricter than the BCNYS's) or performance (Chapter 13: a
scored evaluation). Gordium checks the BCNYS's rules; until the EBCNYS's own are drafted (parts c to g), a BCNYS answer
is the EBCNYS's only where it can't be wrong for a renovation. This module is that guard, plain code over the
architect's statements (the building block's `existing_building_work` and `existing_building_method`), never AI:

- **New building** (`existing_building_work` stated No): the BCNYS's answers stand, unchanged.
- **Not stated** (missing data, principle 4): one needs-review line asks the question; fails stand (a fail is never
  a false pass); every pass needs review, since the project may be work on an existing building, where no pass of
  the BCNYS's alone is the EBCNYS's answer (below). The Revit add-in's Setup asks the question of every project, so
  a check without it is one sent with "Check now anyway", or from a host that doesn't ask yet.
- **Work on an existing building** (stated Yes): one line says the EBCNYS governs. Every pass needs review: on the
  rules the EBCNYS can make stricter (TIGHTENED, the walk in the law's records) a renovation could pass the BCNYS and
  fail the EBCNYS; on every other, a repair keeps the level of protection the existing means of egress has (401.2,
  404.1, under any method: 301.2) and an alteration the building's existing safety (701.2, 703.1, 704.1), which the
  model can't show (part b's review round, skeptic 2); under the performance method the building is scored, not held
  to these limits. A fail needs review too: the existing building may keep what it has (101.4.2) or the EBCNYS may set
  its own limit, which a later part checks. Passes come back as the EBCNYS's own rules are drafted (parts c to g) and
  a fact says what the work is.
- **A change of occupancy** (part d2: stated, under the work area method, with the groups before it, Gordium: Previous
  occupancy groups, and after it, and no group shared, so every part changed): Chapter 10 holds the means of egress to
  the Building Code (1011.5.1 for a change to a higher hazard category by Table 1011.5; 1011.5.2 for newly built parts
  in an equal or lower one, its existing elements to 905, so 804). On the Building Code's Chapter 10 rules (the walk,
  CHAPTER_10_RECORDS) a pass the EBCNYS is never stricter on stands, saying why; in a change to a higher hazard a fail
  no exception of 1011.5.1 reaches stands too. Every other answer is guarded as above, with Chapter 10's words where
  they apply; the change stated without the groups, one line asks for them.

The Residential Code's law (state.yaml scope residential_code) has its own guard, for work on an existing house:
Appendix BO governs it (19 NYCRR 1227.2(d)(1); R102.6.1), and only the passes of the rules Appendix BO can make
stricter need review (`_apply_house`; docs/decisions/2026-11-30_existing_houses_which_law.md). The finished basement
bedroom (docs/decisions/2026-11-30_finished_basement_bedroom.md) adds Appendix BO's own ceiling-height rule, whose
pass stands only for a house stated existing, and two lifts read from the rooms marked in the work area: a stair
whose rooms are all marked out of it would keep its passes (off until question 4.10 of docs/questions_for_architects.md
is answered: STAIR_LIFT); and a sleeping room on a story wholly out of it needs no escape opening Appendix BO asks for (BO105.11), so R319.1's
fail there needs review. The rear addition (docs/decisions/2026-12-01_rear_addition.md) adds a third lift, read from the
rooms marked in an addition (rooms[].in_addition, Gordium: Addition): a stair every room of which is marked in it is new
construction (BO106.1), which Appendix BO's rules for an existing stair (BO105.10.2 to BO105.10.4) don't reach, so its
passes stand, saying what they rest on (ADDITION_KEPT)."""

from __future__ import annotations

import functools
import itertools
import re

from model_measurement.interior import work_area as house_work_area
from model_measurement.routes import outdoor
from rule_format.parts import rule_result
from rule_format.rulebook import REPO, load

from . import code_scope, each_part, present

EXISTING = "existing_building_work"
METHOD = "existing_building_method"
METHODS = ("prescriptive", "work_area", "performance")
SCOPE = "building_code"                     # the law the guard applies to (state.yaml scope)
# the BCNYS's rules the EBCNYS can make stricter, each with the EBCNYS's words (part b's walk; a law's records)
RECORDS = (REPO / "regulations/jurisdictions/new_york/new_york_state_existing_building/records/"
           "bcnys_rules_the_ebcnys_can_tighten.yaml")

QUESTION_ID = "existing_building.question"
QUESTION_NAME = "New building, or work on an existing building?"
QUESTION_WHY = ("{said}. Work on an existing building (an alteration, a change of use or an "
                "addition) is governed by the 2025 Existing Building Code of New York State (19 NYCRR Part 1227), so "
                "until it is stated in a word Gordium reads, no row passes on the Building Code alone: {rows}. Stated "
                "a new building, the Building Code's passes stand")
GOVERNS_ID = "existing_building.governs"
GOVERNS_NAME = "Work on an existing building: the Existing Building Code governs"
GOVERNS_WHY = ("Stated work on an existing building, so the 2025 Existing Building Code of New York State governs (19 "
               "NYCRR Part 1227), by the method the applicant selects ({method}; 301.3). Gordium checks the Building "
               "Code's limits, which aren't the Existing Building Code's answer yet: every pass and fail needs review "
               "(repairs and alterations keep the existing level of protection, 401.2, 404.1, 701.2, 704.1; the "
               "existing building may keep what it has, 101.4.2; the Existing Building Code sets limits of its own). "
               "The Fire Code of New York State's Chapter 11 (101.2.2) and the Property Maintenance Code of New York "
               "State (101.4.2) also bind an existing building: a person's check")
# a pass turned: why, for work on an existing building (TIGHTENED on the walk's rules, LEVEL on every other), said
# as a person's check when the work is stated existing (EXISTING_PASS) and as the question when it isn't (UNSTATED_PASS)
TIGHTENED = "for work on an existing building the Existing Building Code can be stricter here ({sections})"
LEVEL = ("for work on an existing building a repair keeps the level of protection the existing means of egress has "
         "(Existing Building Code 401.2, 404.1) and an alteration the building's existing safety (701.2, 704.1), "
         "which the model can't show")
EXISTING_PASS = "The Building Code's limit is met, but {why}: a person checks"
UNSTATED_PASS = ("The Building Code's limit is met, but whether this is a new building {said}: {why}. Stated a new "
                 "building, this pass stands")
# whether the work is stated, as a turned row and its ask say it: not stated, or stated in a word Gordium can't read
# (or two ways at once), never "not stated" to an architect who typed something (review round 3)
SAID = {False: "isn't stated (Gordium: Project work)",
        True: "can't be read (Gordium: Project work: see the question line)"}
PERFORMANCE_WHY = ("The Building Code's limit is met, but under the performance method (Existing Building Code Chapter "
                   "13) the building is scored, not held to these limits: a person checks")
FAIL_WHY = ("The Building Code's limit isn't met, but for work on an existing building the existing building may keep "
            "what it has (101.4.2) or the Existing Building Code may set its own limit (its Chapters 5, 8 to 10 and "
            "12): a person checks")
ASK_WORDS = ("New building, or work on an existing building? {said}: stated a new building, the Building Code's "
             "passes stand")
ASK_SAID = {False: "Not stated (Gordium: Project work)",
            True: "Gordium: Project work can't be read (see the question line)"}

# ---- a house: the Residential Code's answers for work on an existing house --------------------------------------
# Work on an existing house the Residential Code covers is governed by that code's Appendix BO, not the Existing
# Building Code (19 NYCRR 1227.2(d)(1); R102.6.1, R102.6.2; docs/decisions/2026-11-30_existing_houses_which_law.md).
# Appendix BO holds new work to the code for new construction (BO101.1, BO105.2) and only relaxes most subjects, so
# a pass stands, except on the rules the walk (the law's records) finds it can make stricter: an altered basement
# stair's headroom and landings, risers added to an existing stair, a guard the building official may require
# (BO105.10.2 to BO105.10.4, BO105.10.7). Those passes need review for work stated existing, or where it isn't stated;
# fails stand (a fail is never a false pass); one line says Appendix BO governs, or asks the question.
HOUSE_SCOPE = "residential_code"
WORK_AREA = "in_work_area"                       # rooms[]: the room is in the work area (Appendix BO's BO103.1)
ADDITION = house_work_area.ADDITION              # rooms[]: the room is in an addition (R202 ADDITION; BO106)
HOUSE_RECORDS = (REPO / "regulations/jurisdictions/new_york/new_york_state/records/"
                 "rcnys_rules_appendix_bo_can_tighten.yaml")
HOUSE_QUESTION_ID = "existing_house.question"
HOUSE_QUESTION_NAME = "New house, or work on an existing house?"
HOUSE_QUESTION_WHY = ("{said}. Work on an existing house (an alteration, a change of use, an addition or a repair) is "
                      "governed by the Residential Code's Appendix BO (R102.6.1, R102.6.2), which can be stricter "
                      "than a new house's limits, so until it is stated in a word Gordium reads, the rows it can "
                      "make stricter need review ({rows}). Stated a new building, their answers stand")
HOUSE_GOVERNS_ID = "existing_house.governs"
HOUSE_GOVERNS_NAME = "Work on an existing house: Appendix BO governs"
HOUSE_GOVERNS_WHY = ("Stated work on an existing house, so the Residential Code's Appendix BO governs the work "
                     "(R102.6.1, R102.6.2; 19 NYCRR 1227.2(d)(1)). Gordium checks the Residential Code's limits for "
                     "new work, the ceiling height of the rooms marked in an addition among them (R313.1: an addition "
                     "is new construction, BO106.1), and of Appendix BO's own only the ceiling height of the rooms "
                     "marked in the work area (R313.1.2, BO105.9): where Appendix BO can be stricter, the answer needs "
                     "review ({rows}). A person checks that the work keeps the existing level of fire and "
                     "life safety protection (BO104.1.1, BO105.1.3), that it lowers no ceiling of a room already "
                     "habitable below 7 ft and that every room of an addition is marked in it, never in the work area "
                     "alone (Gordium: Addition: new construction, R313.1's 7 ft; BO105.3, BO106.1), the means of egress "
                     "against Section 702 of the Property Maintenance Code of New York State (BO105.8), and the Fire "
                     "Code of New York State, which binds every existing building (19 NYCRR 1225.2){addition}")
# said on the house's line where a room is marked in an addition: what an addition asks that Gordium doesn't measure
HOUSE_ADDITION_WHY = (". Rooms are marked in an addition (Gordium: Addition), so a person also checks that it creates "
                      "or extends no nonconformity in the existing house (BO106.1.1: an existing bedroom's escape "
                      "opening it walls in, say), that work inside the existing house follows Appendix BO's rules for "
                      "repairs and alterations (BO106.1.2), carbon monoxide alarms for a fuel-burning appliance or an "
                      "attached garage it adds (BO106.6), and a sprinkler system where it creates a third story above "
                      "grade plane or grows an existing third story's floor area by more than 10 percent (BO106.7), "
                      "or adds a townhouse unit or grows one's floor area by half or more (BO106.7.1)")
HOUSE_EXISTING_PASS = ("The Residential Code's limit is met, but this is an existing house: Appendix BO governs this "
                       "work and can be stricter here ({sections}). Gordium doesn't check it yet: a person checks")
HOUSE_UNSTATED_PASS = ("The Residential Code's limit is met, but whether this is a new house {said}: for an existing "
                       "house Appendix BO can be stricter here ({sections}). Stated a new building, this pass stands")
HOUSE_EXISTING_NA = ("The Residential Code doesn't ask it here, but this is an existing house: Appendix BO governs "
                     "this work and can ask more ({sections}). Gordium doesn't check it yet: a person checks")
HOUSE_UNSTATED_NA = ("The Residential Code doesn't ask it here, but whether this is a new house {said}: for an "
                     "existing house Appendix BO can ask more ({sections}). Stated a new building, this stands")
# an item's status as a row's outcome; a pass met as stated (each_part._met) is guarded as the pass it is
STATUS_OUTCOME = {present.COMPLIES: "pass", present.MET: "pass", present.NOT_APPLICABLE: "not_applicable"}
HOUSE_ASK_WORDS = ("New house, or work on an existing house? {said}: stated a new building, the Residential Code's "
                   "passes stand")
# Appendix BO's own rules (the walk's verdict appendix_bo: R313.1.2 and BO105.9's ceiling height where habitable space
# is created): limits for an existing house only, so not stated, a pass needs review (a new house's is stricter), and
# stated existing with no room marked in or out of the work area, "no room in the work area" isn't known
HOUSE_OWN = "appendix_bo"
HOUSE_UNSTATED_OWN = ("Appendix BO's limit for an existing house is met, but whether this is a new house {said}: a new "
                      "house is held to the Residential Code's own, which can be stricter (R313.1's 7 ft ceiling, where "
                      "Appendix BO sets 6 ft 8 in: {sections}). Stated work on an existing house, this pass stands")
HOUSE_NO_MARKS = ("No room is marked in or out of the work area (Gordium: Work area), so which rooms the work creates "
                  "isn't known, and Appendix BO sets their ceiling height ({sections}): mark each room the work "
                  "touches, and the rest not; a person checks until then")
# the lifts: a stair whose rooms are all marked out of the work area would keep its passes (off: STAIR_LIFT, question
# 4.10, since BO105.10.2 to BO105.10.4 reach an altered stair whatever the work area); R319.1's fail for a sleeping room
# on a story wholly out of the work area needs review (BO105.11 asks escape openings only of an existing basement
# reconfigured to create habitable space or new sleeping rooms; R102.6.1 doesn't bring the existing house up)
STAIR_SECTIONS = frozenset({"BO105.10.2", "BO105.10.3", "BO105.10.4"})
# The stair lift is OFF (review round 2, both skeptics): BO105.10.2 to BO105.10.4 are set off by the stair "being
# altered or modified" or risers "added", not by the work area (BO105.10.5 and BO105.10.7 say "within the work area"
# and "In work areas" where they mean it), and BO103.1's WORK AREA "excludes other portions of the building where
# incidental work entailed by the intended work must be performed": a soffit carrying the new bedroom's duct can lower a
# stair's headroom with every room correctly marked out of the work area. Whether such a stair is "being altered or
# modified" is an open question for the architects (docs/questions_for_architects.md 4.10); until it is answered, the
# guard holds. Built and tested (work_area.stairs_out_of_work_area; test_basement_bedroom_house.py), and a kept pass
# says what it rests on (STAIR_KEPT), for the day it is answered.
STAIR_LIFT = False
STAIR_KEPT = ("Its rooms are marked outside the work area (Gordium: Work area), so Appendix BO's stair rules "
              "(BO105.10.2 to BO105.10.4: an altered stair's headroom and landings, risers added) don't reach it: "
              "this pass rests on those marks")
# the addition lift, on (the rear addition): a flight every room of which is marked in an addition is a stair the
# addition builds, new construction (BO106.1: additions comply with "other applicable provisions of this code for new
# construction"), never an existing stair "being altered or modified" or one risers are "added to" (BO105.10.2 to
# BO105.10.4), so the passes of the stair rules the walk turns only through those sections stand, for work stated existing
ADDITION_KEPT = ("Its rooms are all marked in an addition (Gordium: Addition), so it is a stair the addition builds, "
                 "held to the code for new construction (BO106.1), which Appendix BO's rules for an existing stair "
                 "(BO105.10.2 to BO105.10.4: an altered basement stair's headroom and landings, risers added to an "
                 "existing stair) don't reach: this pass rests on those marks")
ESCAPE_RULES = ("general.r319_1_sleeping_room_escape_opening_operable",)
ESCAPE_LIFTED = ("R319.1 asks this of a new house, but this is an existing house and no room on this story is marked "
                 "in the work area (Gordium: Work area): Appendix BO asks escape openings of an existing basement only "
                 "where it is reconfigured to create habitable space or new sleeping rooms (BO105.11), and work on an "
                 "existing house doesn't bring the rest of it up to this code (R102.6.1). If this room was lawfully "
                 "built as a sleeping room (BO102.1.2) and isn't in an addition, none is required: a person checks")
HOUSE_CONFIRM_WORDS = ("Check this against the Residential Code's Appendix BO, which governs work on an existing "
                       "house (R102.6.1): Gordium checks the limits for new work, not Appendix BO's yet")
HOUSE_CONFIRM_HEADLINE = "Check against Appendix BO"
HOUSE_CONFIRM_TOPIC = "Residential Code of New York State, Appendix BO (Existing Buildings and Structures)"


@functools.lru_cache(maxsize=1)
def house_tightened() -> dict[str, list[str]]:
    """The RCNYS rule ids Appendix BO can make stricter, each with the Appendix BO sections that can (the walk)."""
    data = load(HOUSE_RECORDS) or {}
    return {r["id"]: list(r.get("bo") or []) for r in data.get("rules") or [] if r.get("verdict") == "stricter"}


@functools.lru_cache(maxsize=1)
def house_own() -> dict[str, list[str]]:
    """The RCNYS rule ids that are Appendix BO's own limits (the walk's verdict appendix_bo), each with its sections."""
    data = load(HOUSE_RECORDS) or {}
    return {r["id"]: list(r.get("bo") or []) for r in data.get("rules") or [] if r.get("verdict") == HOUSE_OWN}


@functools.lru_cache(maxsize=1)
def house_turns_unless() -> dict[str, str]:
    """For a rule whose not applicable turns: the measure that, said no, leaves it (`turns_unless_false`)."""
    data = load(HOUSE_RECORDS) or {}
    return {r["id"]: r["turns_unless_false"] for r in data.get("rules") or [] if r.get("turns_unless_false")}


@functools.lru_cache(maxsize=1)
def house_turns() -> dict[str, tuple[str, ...]]:
    """The answers of a stricter rule that need review (`turns`; a pass only, where the walk doesn't say): R321.1.1's
    not applicable too, a guard the building official may require where the rule needs none (BO105.10.7 item 2)."""
    data = load(HOUSE_RECORDS) or {}
    return {r["id"]: tuple(r["turns"]) for r in data.get("rules") or []
            if r.get("verdict") == "stricter" and r.get("turns")}
# stated work on an existing building: nothing is missing from the model; the Existing Building Code governs, which
# the architect checks the design against (a person's check under "confirm against the code", one card for every
# turned row, never "needs something from you": the coordinator, 2026-11-29)
CONFIRM_WORDS = ("Check this against the Existing Building Code, which governs work on an existing building (301.3): "
                 "Gordium checks the Building Code's limits, not that code's yet")
CONFIRM_HEADLINE = "Check against the Existing Building Code"
CONFIRM_TOPIC = "Existing Building Code of New York State (19 NYCRR Part 1227)"
# a pass's line ends in the Building Code's verdict (each_part._line): turned, that word goes (the lead says the limit
# is met), never "needs review ... complies" (review round 1, skeptic 1)
COMPLIES_END = re.compile(r": complies(?= \(|$)")
METHOD_WORDS = {"prescriptive": "prescriptive, Chapter 5", "work_area": "work area, Chapters 6 to 12",
                "performance": "performance, Chapter 13", None: "the method not stated"}


# ---- part d2: a change of occupancy lifts the guard where Chapter 10 makes the Building Code the law -----------------
# For work stated a change of occupancy under the work area method, with the groups before and after stated and no
# group shared (every part changed its classification: change_of_occupancy.whole), Chapter 10 holds the means of egress
# to the Building Code: all of it in a change to a higher hazard category (1011.5.1), the newly built parts in an equal
# or lower one (1011.5.2, its existing elements to 905, so 804). The walk (CHAPTER_10_RECORDS) names the Building Code's
# Chapter 10 rules; on them a pass stands where the other walk finds the Existing Building Code never stricter on the
# subject (it meets both), and a fail stands only in a change to a higher hazard on a subject no exception reaches.
CHAPTER_10_RECORDS = (REPO / "regulations/jurisdictions/new_york/new_york_state_existing_building/records/"
                      "bcnys_rules_chapter_10.yaml")
PREVIOUS = "previous_occupancy_groups"
CHANGE = "change_of_occupancy"
WAY_WORDS = {"higher": "to a higher hazard category", "equal_or_lower": "to an equal or lower hazard category",
             "mixed": "partly to a higher hazard category and partly to an equal or lower one"}
WAY_SECTIONS = {"higher": "1011.5.1", "equal_or_lower": "1011.5.2, its existing elements by 905, which asks no more here",
                "mixed": "1011.5.1 for the parts going to a higher hazard, 1011.5.2 and 905 for the rest, neither asking "
                         "more here"}
CH10_PASS = ("A change of occupancy {way} (Existing Building Code Table 1011.5: {before} to {after}): Chapter 10 holds "
             "this to the Building Code ({sections}), so this pass stands; that alterations keep the existing level of "
             "protection is its own line (704.1)")
CH10_FAIL = ("A change of occupancy to a higher hazard category (Existing Building Code Table 1011.5: {before} to "
             "{after}): Chapter 10 holds the means of egress to the Building Code (1011.5.1), and none of its exceptions "
             "reaches this, so this fail stands (a historic building's relaxations are the code official's, Chapter 12)")
CH10_FAIL_EXCEPTION = ("The Building Code's limit isn't met. A change of occupancy to a higher hazard category (Existing "
                       "Building Code Table 1011.5: {before} to {after}) holds the means of egress to the Building Code "
                       "(1011.5.1), but {why}")
CH10_FAIL_EXISTING = ("The Building Code's limit isn't met, but in a change of occupancy {way} (Existing Building Code "
                      "Table 1011.5: {before} to {after}) an existing element of the means of egress meets Section 905 (so "
                      "804) where it isn't going to a higher hazard, and only a newly built or configured one the Building "
                      "Code (1011.5.2): a person checks")
# the sections the governs line names for each way (WAY_SECTIONS is a row's longer say)
GOVERNS_SECTIONS = {"higher": "1011.5.1", "equal_or_lower": "1011.5.2", "mixed": "1011.5.1 and 1011.5.2"}
# said on the governs line: what the stated change does to the Building Code's rows, or why it does nothing
CH10_LIFTED = (". Stated a change of occupancy {way} (Table 1011.5: {before} to {after}): Chapter 10 holds the means of "
               "egress to the Building Code ({sections}), so the passes of its Chapter 10 rows the Existing Building Code "
               "is never stricter on stand{fails}")
CH10_FAILS_STAND = ", and so do the fails no exception of 1011.5.1 reaches"
# the governs line's own words, as the lift qualifies them (review round 1 of part d2: "every pass and fail needs
# review" beside "these passes stand" read as two opposite statements)
ALL_REVIEW = "every pass and fail needs review"
LIFTED_REVIEW = (f"{ALL_REVIEW} but the means of egress rows the change of occupancy lets stand (below)")
CH10_SHARED = (". Stated a change of occupancy, but the groups before and after share {shared}: a part of the building may "
               "keep its group, and Chapter 10 reaches only the parts that change (1005.1), so the Building Code's rows "
               "still need review")
CH10_ASK_ID = "existing_building.previous_groups"
CH10_ASK_NAME = "The occupancy groups before the change of occupancy, or the rooms that change"
CH10_ASK_WHY = ("Stated a change of occupancy under the work area method, but {what}: Chapter 10 holds the means of egress "
                "to the Building Code by Table 1011.5's hazard categories of the groups before and after the change "
                "(1011.5.1, 1011.5.2), so until both are stated the Building Code's rows need review. State every group "
                "the building had before the work (Gordium: Previous occupancy groups) and has after it (Gordium: "
                "Occupancy groups)")


@functools.lru_cache(maxsize=1)
def chapter_10() -> dict[str, dict]:
    """The Building Code's Chapter 10 rules, each with its walk under Chapter 10 (`higher`: stands or review)."""
    data = load(CHAPTER_10_RECORDS) or {}
    return {r["id"]: r for r in data.get("rules") or []}


def change_stated(building, values) -> dict:
    """The change of occupancy as stated: {change (True, False or None), before, after (lists of groups or None),
    two_ways (facts given two ways, so neither is read: the method among them, which the lift rests on too; review
    round 1 of part d2), unread (facts given in words Gordium can't read)}; the building block's over the check's
    values, as `stated` reads the work."""
    keys = (CHANGE, PREVIOUS, "occupancy_groups", METHOD)
    vals = {k: values[k] for k in keys if k in values} if isinstance(values, dict) else {}
    block = {k: building[k] for k in keys if k in building} if isinstance(building, dict) else {}
    got, _ = code_scope._given({**vals, **block})
    two = [k for k in keys if k in vals and k in block and vals[k] != block[k]]
    for k in two:
        got.pop(k, None)
    unread = [k for k in keys if (k in vals or k in block) and k not in got and k not in two]
    return {"change": got.get(CHANGE) if isinstance(got.get(CHANGE), bool) else None,
            "before": got.get(PREVIOUS), "after": got.get("occupancy_groups"), "two_ways": two, "unread": unread}


def set_aside(interior, before, after) -> dict:
    """The rooms marked with a group the reading can't use, by why (review round 1 of part d3): `unread` (no group),
    `kept` (a group the building still has: the room may not have changed), `not_before` (a group not among the
    building's stated groups before: one of the two is wrong)."""
    from . import change_of_occupancy as change
    rooms = interior.get("rooms") if isinstance(interior, dict) else None
    out = {"unread": [], "kept": [], "not_before": []}
    if not isinstance(rooms, list) or not change._is_groups(after):
        return out
    for r in rooms:
        if not isinstance(r, dict) or not isinstance(r.get("id"), str) or r.get(ROOM_PREVIOUS) in (None, ""):
            continue
        g = r[ROOM_PREVIOUS]
        if not isinstance(g, str) or g not in change.CATEGORIES:
            out["unread"].append(r["id"])
        elif g in after:
            out["kept"].append(r["id"])
        elif change._is_groups(before) and g not in before:
            out["not_before"].append(r["id"])
    return out


SET_ASIDE_WORDS = {"unread": "{rooms} can't be read (type one of the Building Code's groups)",
                   "kept": "{rooms} {be} marked with a group the building still has, so may not have changed",
                   "not_before": "{rooms} {be} marked with a group not among the building's groups before (Gordium: "
                                 "Previous occupancy groups): one of the two is wrong"}


def _set_aside_words(interior, before, after) -> str:
    """"; <rooms> ..." for each kind of mark set aside, or ""."""
    rooms = {r["id"]: r for r in (interior.get("rooms") or [] if isinstance(interior, dict) else [])
             if isinstance(r, dict) and isinstance(r.get("id"), str)}
    said = []
    for why, ids in set_aside(interior, before, after).items():
        if ids:
            said.append(SET_ASIDE_WORDS[why].format(rooms=_room_names(rooms, ids), be="are" if len(ids) > 1 else "is"))
    return "".join("; " + w for w in said)


def _rooms_ask(interior, after, before=None) -> str:
    """The governs line's ask to mark the rooms that change (part d3), naming the marks it sets aside and why; "" where
    the rooms aren't read."""
    rooms = interior.get("rooms") if isinstance(interior, dict) else None
    if not isinstance(rooms, list) or not rooms:
        return ""
    return CH10_ROOMS_ASK.format(unread=_set_aside_words(interior, before, after))


def chapter_10_lift(existing, method, building, values, interior=None) -> dict | None:
    """What a stated change of occupancy lets the Building Code's Chapter 10 rows say (part d2): {way, before, after}
    where it is work on an existing building under the work area method (stated one way only), a change of occupancy,
    the groups before and after both stated and read, and none shared (every part changed); else None (the guard as
    it was)."""
    from . import change_of_occupancy as change
    if existing is not True or method != "work_area":
        return None
    said = change_stated(building, values)
    if said["change"] is not True or said["two_ways"]:
        return None
    way = change.direction(said["before"], said["after"])
    if way is not None and change.whole(said["before"], said["after"]):
        # a room marked with a group the building still has, or with one not among its groups before, says the
        # whole-building reading may be wrong: not read, the rooms marked consistently lift on their own (review
        # round 1 of part d3: such a room's fails stood as a change to a higher hazard)
        aside = set_aside(interior, said["before"], said["after"])
        if not (aside["kept"] or aside["not_before"] or aside["unread"]):
            return {"way": way, "before": change.words(said["before"]), "after": change.words(said["after"])}
    return rooms_lift(said, interior)


def rooms_lift(said: dict, interior) -> dict | None:
    """A change of part of a building (part d3): {rooms: {room id: (group before, way)}, way, before, after} from the
    rooms marked with the group they had, each surely changed (rooms_changed) and, where the building's groups before are
    stated, one of them; None where no room is."""
    from . import change_of_occupancy as change
    if not change._is_groups(said["after"]):
        return None
    changed, _ = rooms_changed(interior, said["after"])
    if change._is_groups(said["before"]):
        changed = {r: v for r, v in changed.items() if v[0] in said["before"]}
    if not changed:
        return None
    ways = {v[1] for v in changed.values()}
    before = sorted({v[0] for v in changed.values()})
    return {"rooms": changed, "way": ways.pop() if len(ways) == 1 else change.MIXED,
            "before": change.words(before), "after": change.words(said["after"])}


# ---- part d3: a change of part of a building, read from the rooms marked with the group they had ------------------
# Revit's Gordium: Previous occupancy group on a room (rooms[].previous_occupancy_group): the group the room had before
# the change. Where the whole building can't be read as changed (a group kept before and after, or the groups before
# not stated), a room so marked whose group isn't among the building's groups after the change surely changed its
# classification; its means of egress is Chapter 10's (1005.1: "Means of egress in portions of buildings undergoing a
# change of occupancy classification shall comply with Section 1011"). A row lifts only where every room its part is
# made of is such a room: a space or corridor (with the rooms joined to it with no wall between: passages), a door (the
# rooms either side), a story (every room on its level, none enclosed with no room drawn); part d4: a flight (the rooms
# it stands in), a window, escape opening or sleeping room (its room), a guard along a stair (that stair's). Any other
# part (a guard at a landing or loft, an opening or flight not found once) keeps its guard here.
ROOM_PREVIOUS = "previous_occupancy_group"
OUTSIDE = "outside"                              # a door's side that is no room (the format's doors[].sides)
PART_ROOMS = ("space", "corridor", "means_of_egress_door", "story",
              # part d4: a flight (the rooms it stands in), a window or escape opening (its room), a sleeping room (the
              # room), a guard or open side along a stair (that stair's rooms)
              "stair", "window", "emergency_escape_opening", "sleeping_room", "guard", "open_side")
CH10_PART = (". Stated a change of occupancy of part of the building: {rooms} marked with the group {they} had (Gordium: "
             "Previous occupancy group), {way} (Table 1011.5: {before} to {after}): Chapter 10 holds their means of "
             "egress to the Building Code ({sections}), so on their spaces and corridors, the doors between them, the "
             "flights, openings and stair guards standing wholly in them and the stories wholly of them, the passes of its Chapter 10 rows the Existing Building Code is never stricter "
             "on stand{fails}; every other row still needs review")
CH10_PART_DISAGREE = (". Stated a change of occupancy of the whole building (its groups before and after share none), "
                      "but rooms marked with the group they had (Gordium: Previous occupancy group) say otherwise: correct "
                      "the groups or the marks. Until then only {rooms} marked with a group {they} had that the building "
                      "no longer has lift, {way} (Table 1011.5: {before} to {after}): Chapter 10 holds their means of "
                      "egress to the Building Code ({sections}), so on their spaces and corridors, the doors between them, "
                      "the flights, openings and stair guards standing wholly in them and the stories wholly of them, the "
                      "passes of its Chapter 10 rows the Existing Building Code is "
                      "never stricter on stand{fails}; every other row still needs review")
CH10_ROOMS_ASK = (". To let the part that changes stand on its own, mark each room whose use changes with the group it had "
                  "before (Gordium: Previous occupancy group){unread}")
ROOMS_FIELD = "rooms[].previous_occupancy_group"
CH10_MARKS_DISAGREE = (". Stated a change of occupancy of the whole building (its groups before and after share none), but "
                       "rooms marked with the group they had (Gordium: Previous occupancy group) say otherwise, so the "
                       "Building Code's rows still need review: correct the groups or the marks")
CH10_ROOMS_ASK_WHY = ("Stated a change of occupancy, but the groups before and after share {shared}, so which part of the "
                      "building changes isn't known, and Chapter 10 reaches only that part (1005.1)")


def _room_names(rooms: dict, ids) -> str:
    """Each room by its name where it is text, else its id (review round 2 of part d3: a name of 101 crashed the line)."""
    def one(r):
        name = (rooms.get(r) or {}).get("name")
        return name.strip() if isinstance(name, str) and name.strip() else str(r)
    names = [one(r) for r in ids]
    return ", ".join(names[:6]) + (" and others" if len(names) > 6 else "")


def rooms_changed(interior, after) -> tuple[dict, list]:
    """({room id: (its group before, the way it changes)} for each room marked with a group it had that is one of the
    Building Code's and isn't among the building's groups after the change (so surely changed); the ids of rooms whose
    mark can't be read). A room marked with a group the building still has may not have changed: not counted."""
    from . import change_of_occupancy as change
    rooms = interior.get("rooms") if isinstance(interior, dict) else None
    if not isinstance(rooms, list) or not isinstance(after, list) or not after:
        return {}, []
    changed, unread = {}, []
    for r in rooms:
        if not isinstance(r, dict) or not isinstance(r.get("id"), str) or r.get(ROOM_PREVIOUS) in (None, ""):
            continue
        before = r[ROOM_PREVIOUS]
        if not isinstance(before, str) or before not in change.CATEGORIES:
            unread.append(r["id"])
        elif before not in after:
            changed[r["id"]] = (before, change.direction([before], after))
    return changed, unread


def _joined(rid: str, interior) -> set:
    """The room and every room joined to it with no wall or door between (passages), as one space."""
    links = [p.get("rooms") for p in (interior.get("passages") or []) if isinstance(p, dict)]
    links = [tuple(x) for x in links if isinstance(x, list) and len(x) == 2 and all(isinstance(y, str) for y in x)]
    seen, todo = {rid}, [rid]
    while todo:
        here = todo.pop()
        for a, b in links:
            for x, y in ((a, b), (b, a)):
                if x == here and y not in seen:
                    seen.add(y)
                    todo.append(y)
    return seen


def part_rooms(kind, pid, interior, flights=None) -> set | None:
    """The rooms a part is made of (PART_ROOMS), or None where they aren't read: a space's or corridor's room with the
    rooms joined to it; a door's rooms either side (a door to outside, its one room); a story's every room on its level,
    None where it has none or the building has an enclosed space with no room drawn (whose story isn't given)."""
    if kind not in PART_ROOMS or not isinstance(pid, str) or not isinstance(interior, dict):
        return None
    rooms = {r["id"]: r for r in interior.get("rooms") or [] if isinstance(r, dict) and isinstance(r.get("id"), str)}
    if kind in ("space", "corridor", "sleeping_room"):
        rid = pid.split(" (")[0]                 # a room read two ways carries its reading in brackets
        return _joined(rid, interior) if rid in rooms else None
    if kind == "stair":
        return _flight_rooms(interior, pid, flights)
    if kind in ("window", "emergency_escape_opening"):
        # the room it opens from (openings[].room), the opening found once by its id
        # the row's id carries the opening's reading in brackets (egress: "<id> (window)", "<id> (escape opening)":
        # review round 1 of part d4, where none was found and no window row ever lifted)
        oid = re.sub(r" \((?:window|escape opening)\)$", "", pid)
        found = [o for o in interior.get("openings") or [] if isinstance(o, dict) and o.get("id") == oid]
        room = found[0].get("room") if len(found) == 1 else None
        return _joined(room, interior) if isinstance(room, str) and room in rooms else None
    if kind in ("guard", "open_side"):
        # a guard along a stair stands in that stair's rooms; any other guard (a landing's, a loft's) isn't read here
        found = [g for g in interior.get("guards") or [] if isinstance(g, dict) and g.get("id") == pid]
        stair = found[0].get("stair") if len(found) == 1 else None
        return _flight_rooms(interior, stair, flights) if isinstance(stair, str) else None
    if kind == "means_of_egress_door":
        # its two sides as the format gives them, each a room or outside; a side that is neither (an enclosed space
        # with no room drawn, an id that is no room's) or a list of another length: not known (review round 1 of part
        # d3: such a side was dropped, and the door read as wholly in the changed part)
        door = next((d for d in interior.get("doors") or [] if isinstance(d, dict) and d.get("id") == pid), None)
        sides = (door or {}).get("sides")
        if not (isinstance(sides, list) and len(sides) == 2 and all(x == OUTSIDE or x in rooms for x in sides
                                                                     if isinstance(x, str)) and
                all(isinstance(x, str) for x in sides)):
            return None
        return {x for x in sides if x != OUTSIDE} or None
    if interior.get("unknown_spaces"):
        return None
    got = {rid for rid, r in rooms.items() if r.get("level") == pid}
    return got or None


def _flight_rooms(interior, flight, flights=None) -> set | None:
    """The rooms a flight stands in (model_measurement's stair_rooms: under each nosing, at its foot and its head), or
    None where it isn't found once or any point of it stands over no room; `flights`, stair_rooms worked out once for
    the check (apply), else worked out here."""
    from model_measurement.interior.work_area import stair_rooms
    got = (stair_rooms(interior) if flights is None else flights).get(flight)
    return set(got) if got else None


def part_lift(lift: dict | None, kind, pid, interior, flights=None) -> dict | None:
    """The lift a part's row takes: the whole building's where every part changed; for a change of part of a building
    (lift["rooms"]), the part's own way and groups where every room it is made of changed, else None."""
    from . import change_of_occupancy as change
    if not lift or "rooms" not in lift:
        return lift
    made_of = part_rooms(kind, pid, interior, flights)
    if not made_of or not made_of <= set(lift["rooms"]):
        return None
    ways = {lift["rooms"][r][1] for r in made_of}
    way = ways.pop() if len(ways) == 1 else change.MIXED
    before = sorted({lift["rooms"][r][0] for r in made_of})
    return {"way": way, "before": change.words(before), "after": lift["after"]}


# what the ask says of each group list it waits on: not stated, stated in words Gordium can't read, or two ways
GROUPS_SAID = {PREVIOUS: ("the groups before it", "building.previous_occupancy_groups"),
               "occupancy_groups": ("the groups after it", "building.occupancy_groups")}


def chapter_10_words(existing, method, building, values, lift, interior=None) -> tuple[str, str | None, list[str]]:
    """(the governs line's sentence on the change, the ask for the groups or None, the fields the ask waits on) where
    the work is stated a change of occupancy under the work area method; ("", None, []) otherwise, the method stated
    two ways among them (the guard's own words stand)."""
    from . import change_of_occupancy as change
    if existing is not True or method != "work_area":
        return "", None, []
    said = change_stated(building, values)
    if said["change"] is not True or METHOD in said["two_ways"]:
        return "", None, []
    if lift and "rooms" in lift:
        stand = CH10_FAILS_STAND if lift["way"] == change.HIGHER else ""
        rooms = {r["id"]: r for r in (interior.get("rooms") or [] if isinstance(interior, dict) else [])
                 if isinstance(r, dict) and isinstance(r.get("id"), str)}
        n = len(lift["rooms"])
        disagree = change.direction(said["before"], said["after"]) is not None and change.whole(said["before"],
                                                                                              said["after"])
        part = (CH10_PART_DISAGREE if disagree else CH10_PART).format(rooms=f"{n} room{'s' if n != 1 else ''} ({_room_names(rooms, sorted(lift['rooms']))})",
                                they="they" if n != 1 else "it", way=WAY_WORDS[lift["way"]], before=lift["before"],
                                after=lift["after"], sections=GOVERNS_SECTIONS[lift["way"]], fails=stand)
        return part + _set_aside_words(interior, said["before"], said["after"]), None, []
    if lift:
        stand = CH10_FAILS_STAND if lift["way"] == change.HIGHER else ""
        return CH10_LIFTED.format(way=WAY_WORDS[lift["way"]], before=lift["before"], after=lift["after"],
                                  sections=GOVERNS_SECTIONS[lift["way"]], fails=stand), None, []
    before, after = said["before"], said["after"]
    if change.direction(before, after) is not None and change.whole(before, after):
        # the whole building reads as changed, but marked rooms say otherwise (chapter_10_lift): neither is read
        return CH10_MARKS_DISAGREE + _set_aside_words(interior, before, after), None, []
    if change.direction(before, after) is not None:
        shared = ", ".join(sorted(set(before) & set(after)))
        rooms_ask = _rooms_ask(interior, after, before)
        if not rooms_ask:
            return CH10_SHARED.format(shared=shared), None, []
        return (CH10_SHARED.format(shared=shared) + rooms_ask,
                CH10_ROOMS_ASK_WHY.format(shared=shared) + rooms_ask, [ROOMS_FIELD])
    what, fields = [], []
    for key, (name, field) in GROUPS_SAID.items():
        if key in said["two_ways"]:
            what.append(f"{name} are stated two ways (the building block and the check's facts), so neither is read")
        elif key in said["unread"]:
            what.append(f"{name} can't be read (type the Building Code's groups, separated by commas)")
        elif not said["before" if key == PREVIOUS else "after"]:
            what.append(f"{name} aren't stated")
        else:
            continue
        fields.append(field)
    return "", CH10_ASK_WHY.format(what="; ".join(what)), fields


@functools.lru_cache(maxsize=1)
def tightened() -> dict[str, list[str]]:
    """The BCNYS rule ids the EBCNYS can make stricter, each with the EBCNYS sections that can (the records' walk)."""
    data = load(RECORDS) or {}
    return {r["id"]: list(r.get("ebcnys") or []) for r in data.get("rules") or [] if r.get("verdict") == "stricter"}


NOT_STATED = "Not stated (Gordium: Project work)"
CANT_READ = "Can't be read: {bad}"
DISAGREE = ("the building block and the check's facts disagree on whether this is work on an existing building, so "
            "neither is read")


def stated(building, values=None) -> tuple[dict, list[str]]:
    """The two facts as code_scope.decide reads its own (the building block's, and any the check's values carry, the
    block's standing where both give one; review round 1 of part b), and what can't be read: a value of the wrong
    kind (code_scope._given's words), or the block and the values stating the work two ways (neither read)."""
    keys = (EXISTING, METHOD)
    vals = {k: values[k] for k in keys if k in values} if isinstance(values, dict) else {}
    block = {k: building[k] for k in keys if k in building} if isinstance(building, dict) else {}
    got, bad = code_scope._given({**vals, **block})
    if EXISTING in vals and EXISTING in block and vals[EXISTING] != block[EXISTING]:
        got.pop(EXISTING, None)
        bad.append(DISAGREE)
    return got, bad


NEW_BUT = ("stated a new building, but {what}, which only work on an existing building has: so neither is read "
           "(correct Gordium: Project work or the work's facts)")
# what says the project is work on an existing building, besides Gordium: Project work itself (the skeptics of the
# house guard: a project stated new beside a stated alteration level was read as new, and every pass stood)
WORK_SIGNS = {"alteration_level": "an alteration level is given (Gordium: Alteration level)",
              METHOD: "an existing building method is given (Gordium: Existing building method)",
              "change_of_occupancy": "a change of occupancy is given (Gordium: Change of occupancy)",
              "previous_occupancy_groups": "occupancy groups before a change are given (Gordium: Previous occupancy groups)"}


def new_but_existing(given: dict, building, values, interior=None) -> str | None:
    """Why a project stated new can't be read as new, or None: a fact only work on an existing building has is
    stated beside it (an alteration level, a method, a change of occupancy said yes), or a room is marked in the
    work area (rooms[].in_work_area) or in an addition (rooms[].in_addition). Read as the building block's over the
    check's values, as `stated` reads."""
    if given.get(EXISTING) is not False:
        return None
    said = {**(values if isinstance(values, dict) else {}), **(building if isinstance(building, dict) else {})}
    signs = [w for k, w in WORK_SIGNS.items() if said.get(k) not in (None, False, "")]
    rooms = interior.get("rooms") if isinstance(interior, dict) else None
    if isinstance(rooms, list) and any(isinstance(r, dict) and r.get("in_work_area") is True for r in rooms):
        signs.append("a room is marked in the work area (Gordium: Work area)")
    if isinstance(rooms, list) and any(isinstance(r, dict) and r.get(ADDITION) is True for r in rooms):
        signs.append("a room is marked in an addition (Gordium: Addition)")
    return NEW_BUT.format(what="; ".join(signs)) if signs else None


def facts(given: dict) -> tuple[bool | None, str | None]:
    """(work on an existing building: True, False or None when not stated; the method or None)."""
    existing = given.get(EXISTING)
    method = given.get(METHOD)
    return (existing if isinstance(existing, bool) else None), (method if method in METHODS else None)


def cause(existing: bool | None, elements=(), unread: bool = False, house: bool = False) -> dict:
    """The one cause of a row the guard turns (panel_data's shape, which ui_data makes the row's ask): not stated,
    the Setup question, a fact the architect states (a question on Project Information, never a person's check);
    stated work on an existing building, a person's check of the design against the Existing Building Code, which
    governs (confirm: nothing is missing from the model, so never "needs something from you"); for a house
    (`house`), the same against the Residential Code's Appendix BO."""
    if existing is None:
        return {"kind": "mark", "key": f"fact:{EXISTING}",
                "words": (HOUSE_ASK_WORDS if house else ASK_WORDS).format(said=ASK_SAID[unread]), "elements": [],
                "measure": EXISTING, "field": f"building.{EXISTING}"}
    if house:
        return {"kind": "confirm", "key": f"confirm:{EXISTING}:house", "words": HOUSE_CONFIRM_WORDS,
                "elements": list(elements), "headline": HOUSE_CONFIRM_HEADLINE, "topic": HOUSE_CONFIRM_TOPIC}
    return {"kind": "confirm", "key": f"confirm:{EXISTING}", "words": CONFIRM_WORDS, "elements": list(elements),
            "headline": CONFIRM_HEADLINE, "topic": CONFIRM_TOPIC}


def _turned(words, why: str) -> str:
    return f"{why}. {COMPLIES_END.sub('', words or '')}".strip()


def _how_far(words, passed: bool):
    """A turned row's how far off, never kinder than its new status (panel_data.how_far_words for a row in review):
    room "if confirmed"; a shortfall "see why"."""
    if not isinstance(words, str):
        return words
    if passed:
        return words if words.endswith(" if confirmed") else words + " if confirmed"
    return words if words.endswith("see why") else words + "; see why"


def _as_pass(outcome):
    """A rule's result as the guard reads it: met as stated (a rule's pass resting on the architect's statement,
    each_part._met) is the pass it is; why() leaves a flag's met as stated alone, as its not applicable."""
    return "pass" if outcome == present.MET else outcome


def _review(i: dict, why: str, existing: bool | None, unread: bool = False, house: bool = False) -> dict:
    """An item turned to needs review: its reason first, the Building Code's own words kept after it (less the word
    "complies"), its one cause the guard's and its how far off said for a row in review."""
    reason = _turned(i.get("reason"), why)
    detail = dict(i.get("detail") or {})
    detail["line"] = reason
    part = i.get("part") if isinstance(i.get("part"), dict) else {}
    own = [part["id"]] if isinstance(part.get("id"), str) else []
    out = {**i, "status": present.REVIEW, "mark": present.MARK[present.REVIEW], "reason": reason, "detail": detail,
           "causes": [cause(existing, own, unread, house)]}
    out.pop("open", None)                # the measuring's why-in-review: not this row's (it passed or failed)
    if "how_far" in out:
        out["how_far"] = _how_far(out["how_far"], i.get("status") in (present.COMPLIES, present.MET))
    return out


def apply(law: dict, items: list[dict], rows: list[dict], results: dict, building: dict, own_item,
          values: dict | None = None, interior=None, decorate=None) -> list[dict]:
    """The law's items with the guard applied (rows and results changed in place to match); `building`: the
    description's building block, `values` the check's (`stated`); `own_item(id, name, status, reason)` makes the
    law's own line. The Residential Code's law has its own guard (`_apply_house`); any other is returned as it is."""
    if law.get("scope") == HOUSE_SCOPE:
        return _apply_house(law, items, rows, results, building, own_item, values, interior, decorate)
    if law.get("scope") != SCOPE:
        return items
    given, bad = stated(building, values)
    contradiction = new_but_existing(given, building, values, interior)
    if contradiction:
        given.pop(EXISTING)
        bad.append(contradiction)
    existing, method = facts(given)
    # the work given but not read (a word Gordium can't read, or stated two ways): said so, never "not stated"
    unread = existing is None and any(isinstance(d, dict) and EXISTING in d for d in (building, values))
    if existing is False:
        return items
    stricter = tightened()
    names = {r["id"]: r for r in law.get("rules") or [] if isinstance(r, dict)}
    lift = chapter_10_lift(existing, method, building, values, interior)
    ch10 = chapter_10() if lift else {}
    partial = bool(lift) and "rooms" in lift
    found_flights = []

    def flights() -> dict:
        """The flights' rooms, worked out once for this check, and only for a change of part of a building."""
        if not found_flights:
            from model_measurement.interior.work_area import stair_rooms
            found_flights.append(stair_rooms(interior) if partial else {})
        return found_flights[0]

    def kept(rule_id: str | None, outcome: str | None, part=(None, None)) -> str | None:
        """The words a row Chapter 10 lets stand adds (part d2), or None: a pass of a Chapter 10 rule the Existing
        Building Code is never stricter on, a fail in a change to a higher hazard no exception reaches; for a change of
        part of a building, only on a part every room of which changed (part_lift, part d3)."""
        if rule_id not in ch10 or (names.get(rule_id) or {}).get("kind") != "rule":
            return None
        mine = part_lift(lift, *part, interior, flights())
        if not mine:
            return None
        if outcome == "pass" and rule_id not in stricter:
            return CH10_PASS.format(way=WAY_WORDS[mine["way"]], before=mine["before"], after=mine["after"],
                                    sections=WAY_SECTIONS[mine["way"]])
        if outcome == "fail" and mine["way"] == "higher" and ch10[rule_id].get("higher") == "stands":
            return CH10_FAIL.format(before=mine["before"], after=mine["after"])
        return None

    def why_fail(rule_id: str, part=(None, None)) -> str:
        """A fail Chapter 10 doesn't let stand: an exception may accept it, or the change isn't wholly to a higher
        hazard, so an existing element meets 905 (804) instead; else (a part Chapter 10 isn't shown to reach) the guard's
        own words."""
        mine = part_lift(lift, *part, interior, flights())
        if rule_id in ch10 and mine:
            if mine["way"] == "higher":
                return CH10_FAIL_EXCEPTION.format(before=mine["before"], after=mine["after"], why=ch10[rule_id]["why"])
            return CH10_FAIL_EXISTING.format(way=WAY_WORDS[mine["way"]], before=mine["before"], after=mine["after"])
        return FAIL_WHY

    def why_pass(rule_id: str) -> str | None:
        if existing and method == "performance":
            return PERFORMANCE_WHY
        why = (TIGHTENED.format(sections=", ".join(stricter[rule_id]) or "its Chapters 5, 8 to 10 and 12")
               if rule_id in stricter else LEVEL)
        if existing is None:
            return UNSTATED_PASS.format(why=why, said=SAID[unread])
        return EXISTING_PASS.format(why=why)

    def why(rule_id: str | None, outcome: str, part=(None, None)) -> str | None:
        if not rule_id or (names.get(rule_id) or {}).get("kind") != "rule":
            return None
        if lift and kept(rule_id, outcome, part):
            return None
        if outcome == "pass":
            return why_pass(rule_id)
        if outcome == "fail" and existing:
            return why_fail(rule_id, part) if lift else FAIL_WHY
        return None

    def part_of(i: dict) -> tuple:
        p = i.get("part") if isinstance(i.get("part"), dict) else {}
        return p.get("part"), p.get("id")

    out = []
    for i in items:
        # a rule's pass met as stated (each_part._met) is guarded as the pass it is
        outcome = {present.COMPLIES: "pass", present.MET: "pass", present.FAILS: "fail"}.get(i.get("status"))
        w = why(i.get("rule"), outcome, part_of(i)) if outcome else None
        k = kept(i.get("rule"), outcome, part_of(i)) if lift and outcome else None
        out.append(_review(i, w, existing, unread) if w else _kept(i, k) if k else i)
    for r in rows:
        w = why(r.get("rule"), _as_pass(r.get("outcome")), (r.get("part"), r.get("id")))
        k = kept(r.get("rule"), _as_pass(r.get("outcome")), (r.get("part"), r.get("id"))) if lift else None
        if w:
            r["outcome"] = "needs_review"
            r["reason"] = _turned(r.get("reason"), w)
            r["line"] = _turned(r.get("line"), w)
        elif k:
            r["reason"] = _with_kept(r.get("reason"), k)
            r["line"] = _with_kept(r.get("line"), k)
    for key, outcome in list(results.items()):
        mine = [r for r in rows if r.get("rule") == key]
        if partial and key in ch10 and mine:
            # a change of part of a building: a rule's answer is its rows' as they now are, some lifted, some not
            results[key] = rule_result(mine)
        elif why(key, _as_pass(outcome), ("building", None) if partial else (None, None)):
            results[key] = "needs_review"         # (partial: a rule's answer with no rows is no part's: guarded)
    if existing is None:
        changed = sorted({i["rule"] for i, before in zip(out, items) if i is not before and i.get("rule")})
        out.insert(0, own_item(QUESTION_ID, QUESTION_NAME, present.REVIEW, QUESTION_WHY.format(
            said=(CANT_READ.format(bad="; ".join(bad)) if unread
                  else NOT_STATED + (f" ({'; '.join(bad)})" if bad else "")),
            rows=(f"the passes of {len(changed)} rule{'s' if len(changed) != 1 else ''} turned to needs review ("
                  + ", ".join(names[c].get("title") or c for c in changed) + ")") if changed
            else "no row passed in this check")))
        out[0]["causes"] = [cause(None, (), unread)]
    else:
        said, ask, fields = chapter_10_words(existing, method, building, values, lift, interior)
        out.insert(0, own_item(GOVERNS_ID, GOVERNS_NAME, present.REVIEW,
                               GOVERNS_WHY.format(method=METHOD_WORDS[method] if method or not bad
                                                  else "the method can't be read: " + "; ".join(bad))
                               .replace(ALL_REVIEW, LIFTED_REVIEW if lift else ALL_REVIEW) + said))
        out[0]["causes"] = [cause(True)]
        # the groups before the change asked only where they would change a row: a Chapter 10 rule's pass or fail here
        waiting = any(i.get("rule") in chapter_10() and i.get("status") in (present.COMPLIES, present.MET, present.FAILS)
                      for i in items)
        if ask and waiting:
            item = own_item(CH10_ASK_ID, CH10_ASK_NAME, present.REVIEW, ask)
            # the rooms' own mark is asked on the rooms in the work area, where the work is (the coordinator, part d3)
            in_work = [r["id"] for r in (interior.get("rooms") or [] if isinstance(interior, dict) else [])
                       if isinstance(r, dict) and r.get(WORK_AREA) is True and isinstance(r.get("id"), str)]
            item["causes"] = [{"kind": "mark", "key": f"fact:{f.split('.', 1)[1]}", "words": ask,
                               "elements": in_work if f == ROOMS_FIELD else [], "measure": f.split(".", 1)[1],
                               "field": f} for f in fields]
            out.insert(1, item)
    return out


def _key(row: dict) -> tuple:
    """A row's part, as its item names it (each_part._row_id, permit_sheets.source): rule, kind, id, within."""
    within = row.get("within") if isinstance(row.get("within"), dict) else {}
    return row.get("rule"), row.get("part"), row.get("id"), within.get("id")


def stair_lift() -> bool:
    """Whether the stair lift is on (STAIR_LIFT: off until question 4.10 is answered); a function, so its tests can
    turn it on."""
    return STAIR_LIFT


def _with_kept(words, kept: str = STAIR_KEPT) -> str:
    """A kept stair pass's words, then what it rests on (STAIR_KEPT, or ADDITION_KEPT)."""
    words = (words or "").strip()
    return f"{words}. {kept}" if words else kept


def _kept(i: dict, kept: str = STAIR_KEPT) -> dict:
    """A stair item whose pass the rooms' marks keep (all outside the work area, or all in an addition): its status as
    it is, its words saying what the pass rests on."""
    detail = dict(i.get("detail") or {})
    detail["line"] = _with_kept(detail.get("line") or i.get("reason"), kept)
    return {**i, "reason": _with_kept(i.get("reason"), kept), "detail": detail}


def _apply_house(law: dict, items: list[dict], rows: list[dict], results: dict, building, own_item,
                 values: dict | None, interior=None, decorate=None) -> list[dict]:
    """The Residential Code's items for work on an existing house (rows and results changed in place to match):
    stated new, unchanged; stated existing or not stated, a pass of a rule Appendix BO can make stricter
    (house_tightened) needs review, every other answer stands, and one line says Appendix BO governs or asks."""
    given, bad = stated(building, values)
    contradiction = new_but_existing(given, building, values, interior)
    if contradiction:
        given.pop(EXISTING)
        bad.append(contradiction)
    existing, _ = facts(given)
    unread = existing is None and any(isinstance(d, dict) and EXISTING in d for d in (building, values))
    if existing is False:                    # a new house: Appendix BO's own rules don't apply (round 2, F-B)
        own = house_own()
        for r in rows:
            if r.get("rule") in own:
                r["outcome"] = "not_applicable"
        for key in [k for k in results if k in own]:
            results[key] = "not_applicable"
        return [i for i in items if i.get("rule") not in own]
    stricter, turns, unless, own = house_tightened(), house_turns(), house_turns_unless(), house_own()
    names = {r["id"]: r for r in law.get("rules") or [] if isinstance(r, dict)}
    # the stairs the rooms marked out of the work area leave unaltered: a stricter stair rule reached only through
    # BO105.10.2 to BO105.10.4 keeps their passes, for work stated existing only (not stated, the question is asked
    # and the guard holds: never kinder before the work is stated)
    lifted = house_work_area.stairs_out_of_work_area(interior) if existing is True and stair_lift() else {}
    # each flight a lift keeps, with the words its kept passes say: out of the work area (off: STAIR_LIFT), or built
    # new in an addition (on: every room marked in it, for work stated existing only)
    kept_by = {fid: STAIR_KEPT for fid in lifted}
    if existing is True:
        kept_by.update({fid: ADDITION_KEPT for fid in house_work_area.stairs_in_addition(interior)})
    stair_rules = {rid for rid, bo in stricter.items() if bo and set(bo) <= STAIR_SECTIONS
                   and (names.get(rid) or {}).get("for_each") == "stair"}
    rooms = interior.get("rooms") if isinstance(interior, dict) and isinstance(interior.get("rooms"), list) else []
    no_marks = existing is True and not any(isinstance(r, dict) and isinstance(r.get(WORK_AREA), bool) for r in rooms)

    def why(rule_id: str | None, outcome: str | None) -> str | None:
        if (names.get(rule_id) or {}).get("kind") != "rule":
            return None
        if rule_id in own:
            sections = ", ".join(own[rule_id])
            if existing is None and outcome == "pass":
                return HOUSE_UNSTATED_OWN.format(sections=sections, said=SAID[unread])
            if no_marks and outcome == "not_applicable":
                return HOUSE_NO_MARKS.format(sections=sections)
            return None
        if rule_id not in stricter or outcome not in turns.get(rule_id, ("pass",)):
            return None
        sections = ", ".join(stricter[rule_id])
        if existing is None:
            words = HOUSE_UNSTATED_PASS if outcome == "pass" else HOUSE_UNSTATED_NA
            return words.format(sections=sections, said=SAID[unread])
        return (HOUSE_EXISTING_PASS if outcome == "pass" else HOUSE_EXISTING_NA).format(sections=sections)

    def unaltered(rule_id, part) -> bool:
        """A stair rule's row or item about a flight the rooms' marks keep (kept_by): all out of the work area (left
        unaltered), or all in an addition (built new)."""
        return rule_id in stair_rules and isinstance(part, dict) and part.get("part") == "stair" \
            and part.get("id") in kept_by

    def turns_row(r: dict) -> str | None:
        """Why this row needs review, or None: a pass of a stricter rule; its not applicable only where the walk says
        (`turns`), never for a part the house has none of (none), nor where the measure the walk names (`unless`) says
        there is nothing Appendix BO reaches (R321.1.1: no existing guard, guard_present no: BO105.10.7 item 2 is
        about an existing guard); never a stair's the rooms leave unaltered (`unaltered`). Appendix BO's own rule:
        its pass where the house isn't stated existing, its "no room in the work area" where no room is marked."""
        was = _as_pass(r.get("outcome"))
        if unaltered(r.get("rule"), r):
            return None
        if was == "not_applicable" and r.get("rule") not in own:
            field = unless.get(r.get("rule"))
            if r.get("none") or (field and (r.get("values") or {}).get(field) is False):
                return None
        return why(r.get("rule"), was)

    def escape_lifted(rule_id, outcome, within) -> bool:
        """R319.1's fail for a sleeping room on a story every room of which is marked out of the work area, in a
        house stated existing (ESCAPE_LIFTED)."""
        room = within.get("id") if isinstance(within, dict) else None
        return existing is True and outcome == "fail" and rule_id in ESCAPE_RULES \
            and house_work_area.story_out_of_work_area(interior, room)

    out, kept_ids = [], set()
    for i in items:
        part = i.get("part") if isinstance(i.get("part"), dict) else {}
        if escape_lifted(i.get("rule"), {present.FAILS: "fail"}.get(i.get("status")), part.get("within")):
            w = ESCAPE_LIFTED
        elif unaltered(i.get("rule"), part):
            w = None
            if STATUS_OUTCOME.get(i.get("status")) == "pass":      # kept, saying what it rests on
                i = _kept(i, kept_by[part.get("id")])
                kept_ids.add(i.get("id"))
        else:
            w = why(i.get("rule"), STATUS_OUTCOME.get(i.get("status")))
        out.append(_review(i, w, existing, unread, house=True) if w else i)
    shown = {_key({**(i.get("part") if isinstance(i.get("part"), dict) else {}), "rule": i.get("rule")}) for i in out}
    turned_rules, kept_rules = set(), set()
    for r in rows:
        if escape_lifted(r.get("rule"), r.get("outcome"), r.get("within")):
            r["outcome"] = "needs_review"
            r["reason"] = _turned(r.get("reason"), ESCAPE_LIFTED)
            r["line"] = _turned(r.get("line"), ESCAPE_LIFTED)
            turned_rules.add(r.get("rule"))
            continue
        was = _as_pass(r.get("outcome"))
        if was == "pass" and unaltered(r.get("rule"), r):
            kept_rules.add(r.get("rule"))
            r["reason"] = _with_kept(r.get("reason"), kept_by[r.get("id")])
            r["line"] = _with_kept(r.get("line"), kept_by[r.get("id")])
        w = turns_row(r)
        if w:
            r["outcome"] = "needs_review"
            r["reason"] = _turned(r.get("reason"), w)
            r["line"] = _turned(r.get("line"), w)
            turned_rules.add(r.get("rule"))
            # a row not applicable has no item (left out of the panel): turned, it gets its own, made as every rule
            # item is (each_part's, decorated with the rule's section and words by the law: `decorate`)
            if was == "not_applicable" and _key(r) not in shown:
                item = each_part._item(each_part._row_id(r, {i["id"] for i in out}), r["rule"], each_part.label(r),
                                       present.REVIEW, r["line"], r)
                item["element"] = item["name"]
                item = decorate(item) if decorate else {**own_item(item["id"], item["name"], present.REVIEW,
                                                                   r["line"]), **item}
                item["causes"] = [cause(existing, [r["id"]] if r.get("id") else [], unread, house=True)]
                out.append(item)
                shown.add(_key(r))
    for key, outcome in list(results.items()):
        mine = [r for r in rows if r.get("rule") == key]
        if key in ESCAPE_RULES and key in turned_rules and mine:
            results[key] = rule_result(mine)             # its answer from its rows as they now are (a fail lifted)
            continue
        outcome = _as_pass(outcome)
        # a stricter rule's pass turns unless every row of it that passed is a stair left unaltered (kept_rules, and
        # none of its rows turned)
        if outcome == "pass" and why(key, outcome) and (key not in kept_rules or key in turned_rules or not mine) \
                or outcome == "not_applicable" and key in turned_rules:
            results[key] = "needs_review"
    changed = sorted({i["rule"] for i in out[len(items):] if i.get("rule")}
                     | {i["rule"] for i, before in zip(out, items)
                      if i is not before and i.get("rule") and i.get("id") not in kept_ids})
    turned = (", ".join(names[c].get("title") or c for c in changed)) if changed else "none in this check"
    if existing is None:
        out.insert(0, own_item(HOUSE_QUESTION_ID, HOUSE_QUESTION_NAME, present.REVIEW, HOUSE_QUESTION_WHY.format(
            said=(CANT_READ.format(bad="; ".join(bad)) if unread
                  else NOT_STATED + (f" ({'; '.join(bad)})" if bad else "")), rows=turned)))
        out[0]["causes"] = [cause(None, (), unread, house=True)]
    else:
        added = any(isinstance(r, dict) and r.get(ADDITION) is True for r in rooms)
        out.insert(0, own_item(HOUSE_GOVERNS_ID, HOUSE_GOVERNS_NAME, present.REVIEW,
                               HOUSE_GOVERNS_WHY.format(rows=turned, addition=HOUSE_ADDITION_WHY if added else "")))
        out[0]["causes"] = [cause(True, house=True)]
    return out


# ---- part c2: the Existing Building Code's own law, run for work on an existing building ---------------------------
# state.yaml `runs_for`: a law a check runs only for stated work on an existing building (the EBCNYS's, beside the
# Building Code's guarded answers), never for a house the Residential Code covers (its own plan, later)
RUNS_FOR = EXISTING
LEVEL_FACT = "alteration_level"
WORK_AREA = "in_work_area"                       # rooms[]: the room is in the work area (202 WORK AREA)
LEVEL_ID = "existing_building.level_check"
LEVEL_NAME = "The stated alteration level against the work area drawn"
LEVEL_WHY = ("Stated alteration {level}, but the rooms marked in the work area (Gordium: Work area) are {share} of the "
             "floor area drawn, measured on the floors drawn{floors}: {words}. So the stated level isn't read: the rows that "
             "rest on it need review. Correct the level or the work area's rooms")
LEVEL_WORDS = {"level_1": "Level 1", "level_2": "Level 2", "level_3": "Level 3"}
OVER = "over 50 percent, which 604.1 classifies as Level 3"
NOT_OVER = "50 percent or less, where 604.1's Level 3 needs more than 50 percent of the building area"
LEVEL_1_MARKED = ("a work area (202: all reconfigured spaces), which a Level 1 alteration has none of (602: removing and "
                  "replacing or covering, for the same purpose)")
LEVEL_1_OVER = "; over 50 percent, it is Level 3 (604.1)"
# the share read with the rooms drawn as outdoors left out (model_measurement/routes/outdoor.py): an open porch or deck
# is no building area (202 AREA, BUILDING), a covered one may be, so either reading contradicting the level counts
OUTDOOR_MOST = 8                    # the rooms that may be outdoors read each in and out: 2^8 readings at most
LEVEL_UNREAD = ("Stated alteration {level}, but {n} rooms drawn may be outdoors (a porch, balcony, deck or terrace), "
                "each building area or not (202), so the work area's share of the building area isn't worked out and the "
                "stated level isn't read: the rows that rest on it need review. State each room's function")
OUTDOOR_LEFT_OUT = (", leaving out {rooms}, drawn as outdoors or that may be (a porch, balcony, deck or terrace: no "
                    "building area unless under the roof or floor above, 202)")


def _percent(share: float) -> str:
    """The share in words, never rounded across 50 percent or to nothing (review round 3 of part c2: 50.2 percent read
    "50 percent ... over 50 percent", a small marked room "0 percent")."""
    pct = share * 100
    if 0 < pct < 1:
        return "under 1 percent"
    words = f"{pct:.0f}"
    if words == "50" and pct != 50:
        words = f"{pct:.1f}" if f"{pct:.1f}" != "50.0" else ("just over 50" if pct > 50 else "just under 50")
    return f"{words} percent"


def runs(law: dict, building, values, scope: dict | None) -> bool:
    """Whether a check runs a `runs_for` law: work on an existing building stated (and read, `stated`), and the code
    chosen isn't the Residential Code (a house's existing-building law is a later plan); a law without runs_for always."""
    if law.get("runs_for") != RUNS_FOR:
        return True
    given, _ = stated(building, values)
    return given.get(EXISTING) is True and (scope is None or scope.get("code") != code_scope.RESIDENTIAL)


def _area(points) -> float:
    try:
        pts = [(float(x), float(y)) for x, y in points]
    except (TypeError, ValueError):
        return 0.0
    return abs(sum(x0 * y1 - x1 * y0 for (x0, y0), (x1, y1) in zip(pts, pts[1:] + pts[:1]))) / 2


def work_area_share(interior) -> dict | None:
    """The rooms marked in the work area (rooms[].in_work_area true) as a share of every room's floor area, on the
    floors drawn: {share, floors, all_floors}, or None where no room is marked (nothing to measure) or no room has an
    area. Plain geometry (each room's floor outline less its holes); a partial model, only some floors drawn, inflates
    the share, so it is said to be measured on the floors drawn."""
    if not isinstance(interior, dict):
        return None
    rooms = [r for r in interior.get("rooms") or [] if isinstance(r, dict)]
    if not any(r.get(WORK_AREA) is True for r in rooms):
        return None

    def area(r):
        return max(0.0, _area(r.get("floor") or []) - sum(_area(h) for h in r.get("holes") or []
                                                           if isinstance(h, list)))
    total = sum(area(r) for r in rooms)
    if total <= 0:
        return None
    marked = sum(area(r) for r in rooms if r.get(WORK_AREA) is True)
    drawn = sorted({r.get("level") for r in rooms if isinstance(r.get("level"), str)})
    # the stories (`levels`: never all_levels, whose roofs and datums are no floor), named as the architect names them
    stories = [lv for lv in interior.get("levels") or [] if isinstance(lv, dict) and isinstance(lv.get("id"), str)]
    names = {lv["id"]: lv.get("name") if isinstance(lv.get("name"), str) and lv["name"].strip() else lv["id"]
             for lv in stories}
    return {"share": marked / total, "floors": [names.get(d, d) for d in drawn],
            "all_floors": {lv["id"] for lv in stories} <= set(drawn) if stories else None}


def level_contradiction(building, interior, values=None) -> str | None:
    """Why the stated alteration level can't be read, or None: the work area's measured share (work_area_share) over
    50 percent with Level 2 stated, or 50 percent or less with Level 3 stated (604.1: Level 3 where the work area
    exceeds 50 percent of the building area), and any room marked in the work area with Level 1 stated (202 WORK AREA:
    all reconfigured spaces, which Level 1, 602, has none of: review of part c2's gating, a skeptic). Gordium's
    reading: the building area as every story's floor area added together (a reading to confirm; it only ever takes a
    stated level away, never adds a pass)."""
    said = {k: v for d in (values, building) if isinstance(d, dict) for k, v in d.items() if k == LEVEL_FACT}
    level = code_scope._given(said)[0].get(LEVEL_FACT)          # the building block's over the check's values
    if level not in code_scope.LEVELS:
        return None
    # a porch, balcony, deck or terrace drawn as a room (model_measurement/routes/outdoor.py) may be building area or
    # not (202 AREA, BUILDING: an area with no surrounding walls counts where it is under the roof or floor above), so
    # the share is read both ways, and either contradicting the level takes it away (review round 1 of the outdoor
    # rooms PR: counted, a porch hid a Level 2 over 50 percent)
    # (and every room that may be one, each in and out: review round 2)
    maybe = outdoor.maybe_outdoors(interior)
    if len(maybe) > OUTDOOR_MOST:
        return LEVEL_UNREAD.format(level=LEVEL_WORDS[level], n=len(maybe)) if work_area_share(interior) else None
    rooms = interior.get("rooms") if isinstance(interior, dict) else None
    readings = []
    for k in range(len(maybe) + 1):
        for out in itertools.combinations(maybe, k):
            kept = interior if not out else {**interior, "rooms": [
                r for r in rooms if not any(r is o for o in out)]}          # by the room itself: ids may be shared
            readings.append((out, work_area_share(kept)))
    got = next(((o, g) for o, g in readings if g is not None
                and (level == "level_1" or (level == "level_2") == (g["share"] > 0.5))), None)
    if got is None:
        return None
    # the rooms this reading leaves out, named (review round 4: "the rooms drawn as outdoors" read as all of them)
    named = [r["name"] if isinstance(r.get("name"), str) and r["name"].strip() else str(r.get("id")) for r in got[0]]
    left_out, got = OUTDOOR_LEFT_OUT.format(rooms=", ".join(named)) if got[0] else "", got[1]
    over = got["share"] > 0.5
    pct = _percent(got["share"])
    floors = (f" ({', '.join(got['floors'])}" if got["floors"] else " (") + (
        "; not every floor is drawn)" if got["all_floors"] is False else ")")
    floors = "" if floors == " ()" else floors.replace(" (; ", " (")
    words = LEVEL_1_MARKED + (LEVEL_1_OVER if over else "") if level == "level_1" else OVER if over else NOT_OVER
    return LEVEL_WHY.format(level=LEVEL_WORDS[level], share=pct, floors=floors + left_out, words=words)


WORK_FACTS = ("alteration_level", "change_of_occupancy", "shared_exits_or_corridors", METHOD, "previous_occupancy_groups")


def two_ways(building, values) -> list[str]:
    """The work's facts the building block and the check's values state two ways: neither is read (as `stated` reads
    the work itself; review round 2 of part c2), so the flags resting on them show."""
    if not (isinstance(building, dict) and isinstance(values, dict)):
        return []
    return [k for k in WORK_FACTS if k in building and k in values and building[k] != values[k]]


def level_checked(building, interior, values=None):
    """The building block as the Existing Building Code's law reads it: the stated alteration level left out where
    level_contradiction says the work area drawn contradicts it (unknown: its rows need review)."""
    if isinstance(building, dict) and level_contradiction(building, interior, values):
        return {k: v for k, v in building.items() if k != LEVEL_FACT}
    return building


def level_items(law: dict, building, interior, own_item, values=None) -> list[dict]:
    """The law's one line where the stated level and the work area drawn disagree (needs review), else none."""
    why = level_contradiction(building, interior, values)
    if not why:
        return []
    item = own_item(LEVEL_ID, LEVEL_NAME, present.REVIEW, why)
    item["causes"] = [{"kind": "mark", "key": f"fact:{LEVEL_FACT}", "words": why, "elements": [], "measure": LEVEL_FACT,
                       "field": f"building.{LEVEL_FACT}"}]
    return [item]
