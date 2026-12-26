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
whose rooms are all marked out of it would keep its passes (off until question 4.15 of docs/questions_for_architects.md
is answered: STAIR_LIFT); and a sleeping room on a story wholly out of it needs no escape opening Appendix BO asks for (BO105.11), so R319.1's
fail there needs review. The rear addition (docs/decisions/2026-12-01_rear_addition.md) adds a third lift, read from the
rooms marked in an addition (rooms[].in_addition, Gordium: Addition): a stair every room of which is marked in it is new
construction (BO106.1), which Appendix BO's rules for an existing stair (BO105.10.2 to BO105.10.4) don't reach, so its
passes stand, saying what they rest on (ADDITION_KEPT), unless it meets a flight of the existing house at one level in
one room (work_area.stairs_meeting_existing: it may carry on an existing stair, whose added risers BO105.10.4 asks to
match; question 4.17). Window replacement (docs/decisions/2026-12-01_window_replacement.md)
adds three more, for a house stated existing: the house stated no bed and breakfast dwelling (building.bed_and_breakfast
false, Gordium: Bed and breakfast) keeps the passes of the rules the walk turns only through BO108.4 (BB_KEPT; stated or
not, the work too, since only a bed and breakfast dwelling is reached); an escape window marked a replacement
(openings[].replacement, Gordium: Replacement window) has its R319 fails turned to needs review (R319.5, BO105.2.2,
BO105.2.3: REPLACEMENT_LIFTED, never a pass); and a window's fall protection fail (R321.2.1) needs review where the
window is neither marked a replacement (BO102.6.3) nor in a room of an addition, since Appendix BO asks it of an existing
window only when it is replaced (WINDOW_FALL_LIFTED). The change of occupancy (docs/decisions/2026-12-01_change_of_occupancy.md),
for a house stated existing whose work is stated a change of occupancy (building.change_of_occupancy, Gordium: Change of
occupancy; a one-family house made two-family): Appendix BO's own BO107.2.3 sets every room's ceiling height (COO_CEILING;
not stated, its row asks the fact); BO107.2.1 and BO107.2.2 only relax, an existing escape opening's R319 fail and an
existing stair's R318.7 fail (where the flight is within BO107.2.2's limits or may be: bo107_2_2) needing review, never
passing; and where the house is made two or more units, the escape-opening lift is off (BO101.1, BO107.2). Where the units
after the work aren't stated two or more, BO107.2's exception (two-family to one-family) may spare it all: a BO107.2.3 fail
needs review."""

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
                     "marked in the work area (R313.1.2, BO105.9) and, in a change of occupancy, of every room "
                     "(BO107.2.3): where Appendix BO can be stricter, the answer needs "
                     "review ({rows}). A person checks that the work keeps the existing level of fire and "
                     "life safety protection (BO104.1.1, BO105.1.3), that it lowers no ceiling of a room already "
                     "habitable below 7 ft and that every room of an addition is marked in it, never in the work area "
                     "alone (Gordium: Addition: new construction, R313.1's 7 ft; BO105.3, BO106.1), the means of egress "
                     "against Section 702 of the Property Maintenance Code of New York State (BO105.8), and the Fire "
                     "Code of New York State, which binds every existing building (19 NYCRR 1225.2){addition}{replacement}"
                     "{change}")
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
# 4.15, since BO105.10.2 to BO105.10.4 reach an altered stair whatever the work area); R319.1's fail for a sleeping room
# on a story wholly out of the work area needs review (BO105.11 asks escape openings only of an existing basement
# reconfigured to create habitable space or new sleeping rooms; R102.6.1 doesn't bring the existing house up)
STAIR_SECTIONS = frozenset({"BO105.10.2", "BO105.10.3", "BO105.10.4"})
# The stair lift is OFF (review round 2, both skeptics): BO105.10.2 to BO105.10.4 are set off by the stair "being
# altered or modified" or risers "added", not by the work area (BO105.10.5 and BO105.10.7 say "within the work area"
# and "In work areas" where they mean it), and BO103.1's WORK AREA "excludes other portions of the building where
# incidental work entailed by the intended work must be performed": a soffit carrying the new bedroom's duct can lower a
# stair's headroom with every room correctly marked out of the work area. Whether such a stair is "being altered or
# modified" is an open question for the architects (docs/questions_for_architects.md 4.15); until it is answered, the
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
                 "built as a sleeping room (BO102.1.2), isn't in an addition, and the work is no change of occupancy "
                 "(in one, Appendix BO holds every sleeping room to R319.1, BO101.1 and BO107.2, unless the change is "
                 "from a two-family dwelling to a one-family dwelling), none is required: a person checks")
# ---- window replacement (docs/decisions/2026-12-01_window_replacement.md) ----------------------------------------
# A house stated no bed and breakfast dwelling (R202 BED AND BREAKFAST DWELLING; Appendix BO's Section BO108 reaches only
# "Owner-occupied one-family dwellings converted for use as bed and breakfast dwellings", BO108.1): BO108.4's escape
# openings for its guest bedrooms can't reach it, so the passes of the rules the walk turns only through BO108.4 stand,
# saying what they rest on. A classification (what the house is), never a fact that meets a requirement: the pass is
# the measured one, never "met as stated" (docs/decisions/2026-11-30_met_as_stated.md). Read for a house stated existing
# or not stated (only a bed and breakfast dwelling is reached, whatever the work); stated new, nothing is turned, and a
# Yes beside it says two things at once, so neither is read (new_but_existing).
BED_AND_BREAKFAST = "bed_and_breakfast"
BB_SECTIONS = frozenset({"BO108.4"})
BB_KEPT = ("Stated not a bed and breakfast dwelling (Gordium: Bed and breakfast is No), so Appendix BO's escape openings "
           "for a bed and breakfast's guest bedrooms (BO108.4: a sill at most 14 ft above grade, with an escape ladder) "
           "don't reach it: this pass rests on that statement")
# stated existing, the fact not stated (or not read): the one fact that frees the row, asked on the row alone (#346)
HOUSE_BB_ASK_PASS = ("The Residential Code's limit is met, but this is an existing house, and whether it is a bed and "
                     "breakfast dwelling {said}: if it is, Appendix BO asks more of a guest bedroom's escape opening "
                     "({sections}: a sill at most 14 ft above grade, with an escape ladder, unless the interior stairs "
                     "are sprinklered or an exterior stair serves every story). Stated not one, this pass stands")
BB_SAID = {False: "isn't stated (Gordium: Bed and breakfast)",
           True: "can't be read (Gordium: Bed and breakfast: tick Yes or No)"}
HOUSE_BB_ASK_WORDS = ("Is this house a bed and breakfast dwelling (R202: an owner-occupied one-family house converted to "
                      "lodge up to ten transient guests)? {said}: stated not one, this pass stands")
BB_ASK_SAID = {False: "Not stated (Gordium: Bed and breakfast)", True: "Gordium: Bed and breakfast can't be read"}
# stated one: BO108.4 governs its guest bedrooms' escape openings, by one of three alternatives the model doesn't show
HOUSE_BB_PASS = ("The Residential Code's limit is met, but this house is stated a bed and breakfast dwelling (Gordium: "
                 "Bed and breakfast is Yes): Appendix BO asks one of three ({sections}): a limited area sprinkler "
                 "system protecting every interior stair, an exterior stair from every story above grade, or in each "
                 "guest bedroom an escape opening whose sill is at most 14 ft above the grade below, with a portable "
                 "escape ladder. Gordium doesn't check it yet: a person checks")
# an escape window marked a replacement (Gordium: Replacement window), for a house stated existing: its R319 fails need
# review, never pass. R319.5 exempts a replacement escape window from R319.2 (and R319.4.4) if it is the maker's
# largest standard size that fits the existing frame or rough opening and isn't part of a change of occupancy;
# BO105.2.3 spares a replacement "in conformance with the code in effect at the time of construction" all of R319;
# BO105.2.2 allows minor reductions in a replacement's clear opening from different materials. None of those
# conditions is in the model, so the relief is a person's check, never a pass
REPLACEMENT = "replacement"
REPLACEMENT_R319_2 = ("This window is marked a replacement (Gordium: Replacement window) on an existing house, so this "
                      "limit may not bind it: R319.5 exempts a replacement escape window from R319.2 where it is the "
                      "maker's largest standard size that fits the existing frame or rough opening (in the same style, "
                      "or one opening at least as much) and isn't part of a change of occupancy; BO105.2.3 spares one "
                      "that conforms to the code in effect when the house was built; and BO105.2.2 allows minor "
                      "reductions in its clear opening from different materials. Which holds isn't in the model: a "
                      "person checks")
REPLACEMENT_R319 = ("This window is marked a replacement (Gordium: Replacement window) on an existing house, so this "
                    "limit may not bind it: BO105.2.3 spares a replacement escape window that conforms to the code in "
                    "effect when the house was built from R319 (R319.5's exemption reaches only R319.2 and R319.4.4). "
                    "Whether it does isn't in the model: a person checks")
# R321.2.1's fail on a window neither marked a replacement nor in a room of an addition, for a house stated existing:
# Appendix BO asks fall protection of a replacement window (BO102.6.3) and of newly built work (BO105.2, BO106.1), not of
# an existing window the work leaves in place (BO102.1.1)
FALL_RULES = ("general.r321_2_1_window_fall_protection",)
WINDOW_FALL_LIFTED = ("R321.2.1 asks this of a new house's window, but this is an existing house and this window is "
                      "neither marked a replacement (Gordium: Replacement window) nor in a room marked in an addition "
                      "(Gordium: Addition): Appendix BO asks fall protection of a replaced window (BO102.6.3) and of a "
                      "newly built one (BO105.2, BO106.1), not of an existing window lawfully installed that the work "
                      "leaves in place (BO102.1.1). If the work replaces or newly builds it, it was installed in "
                      "conflict with the code in effect then (BO102.1.2), or the work is a change of occupancy (in one, "
                      "BO101.1 holds every window to this code, unless the change is from a two-family dwelling to a "
                      "one-family dwelling), this fails: a person checks")
# said on the house's line where a window is marked a replacement: what Appendix BO asks of one that Gordium doesn't
# measure
HOUSE_REPLACEMENT_WHY = (". Windows are marked replacements (Gordium: Replacement window), so a person also checks a "
                         "replaced escape window against R319.5's conditions or BO105.2.3 where it falls short of "
                         "R319.2, a window opening control or fall prevention device on one as low as R319.5.1 "
                         "allows, and its energy efficiency and safety glazing (BO102.6.1, BO102.6.2)")
# ---- the change of occupancy (docs/decisions/2026-12-01_change_of_occupancy.md) ------------------------------------
# A house stated existing whose work is stated a change of occupancy (building.change_of_occupancy, Gordium: Change of
# occupancy; R202 CHANGE OF OCCUPANCY; a one-family house made two-family): BO107 holds the whole building to the code
# for new construction except as it relaxes it (BO101.1, BO107.2, R102.6.2). Its reliefs only relax: an existing escape
# opening's R319 fail (BO107.2.1) and an existing stair's R318.7 fail where the flight is within or may be within
# BO107.2.2's limits need review, never pass (whether the opening or stair existed lawfully when this code was adopted
# isn't in the model). Its requirements only add: every room's ceiling height (BO107.2.3, the rule COO_CEILING), and the
# escape-opening lift off where the house is made two-family (BO107.2.1 spares existing openings, never a sleeping room
# with none), and the window fall protection lift off too (BO101.1 holds every window to R321.2.1, and nothing in BO107
# relaxes it; BO102.1.1, which the lift also cites, is the energy code's existing-installations clause, which Gordium
# doesn't read as sparing a change of occupancy's egress and fall protection: docs/decisions/2026-12-01_change_of_occupancy.md,
# reading 4). BO107.2's exception spares a change from a two-family dwelling to a one-family dwelling all of BO107, so
# where the dwelling units stated after the work aren't two or more, a BO107.2.3 fail needs review and the lifts stay.
CHANGE = "change_of_occupancy"
COO_CEILING = "general.bo107_2_3_occupancy_room_ceiling_height"
COO_SECTIONS = ("BO107.2.3",)
# stated existing, the change not stated (or not read): the one fact that settles BO107.2.3's row, asked on it alone
HOUSE_COO_ASK = ("This is an existing house, and whether its work is a change of occupancy {said}: in one (a "
                 "one-family house made two-family, say), Appendix BO sets the ceiling height of every habitable room, "
                 "existing or created ({sections}: 6 ft 8 in; a bathroom, toilet room or laundry room 6 ft 4 in). Stated "
                 "no change of occupancy, this stands")
COO_SAID = {False: "isn't stated (Gordium: Change of occupancy)",
            True: "can't be read (Gordium: Change of occupancy: tick Yes or No)"}
HOUSE_COO_ASK_WORDS = ("Is this work a change of occupancy (R202: a change in the house's use that changes which of this "
                       "code's requirements apply, a one-family house made two-family among them)? {said}: stated no, "
                       "this stands")
COO_ASK_SAID = {False: "Not stated (Gordium: Change of occupancy)", True: "Gordium: Change of occupancy can't be read"}
# BO107.2.3's fail where the dwelling units stated after the work aren't two or more (BO107.2's exception)
COO_ONE_UNIT = ("Under BO107.2.3's limit, but the dwelling units after the work are {units}: BO107.2's exception spares "
                "a change from a two-family dwelling to a one-family dwelling all of BO107, while a change to a "
                "one-family dwelling from another use, or to a bed and breakfast dwelling, is held to it. Which this is "
                "isn't in the model: a person checks")
UNITS_WORDS = {None: "not stated (Gordium's dwelling units)"}
# BO107.2.1: an existing escape opening's R319 fail (never one in a room of an addition: new construction, BO106.1)
COO_ESCAPE = ("This is an existing house whose work is stated a change of occupancy (Gordium: Change of occupancy), so "
              "this limit may not bind this opening: an emergency escape and rescue opening lawfully in existence when "
              "this code was adopted need not meet it (BO107.2.1). An opening the work makes, or one in a sleeping room "
              "the work creates, meets R319 in full (BO101.1), and one installed against the code of its day gets no "
              "relief (BO102.1.2). Which this is isn't in the model: a person checks")
COO_REPLACEMENT = ("This window is marked a replacement (Gordium: Replacement window) on an existing house whose work is "
                   "stated a change of occupancy, so this limit may not bind it: R319.5's exemption doesn't reach a "
                   "replacement that is part of a change of occupancy, but BO107.2.1 spares an escape opening lawfully "
                   "in existence when this code was adopted, BO105.2.3 a replacement that conforms to the code in effect "
                   "when the house was built, and BO105.2.2 allows minor reductions in its clear opening from different "
                   "materials. Which holds isn't in the model: a person checks")
# BO107.2.2: an existing stair's R318.7 fail (its geometry; not its handrails, R318.7.8, which BO107.2.2 doesn't name,
# nor a spiral stair's own limits, R318.7.11), where the flight is within its limits or may be; never a flight every
# room of which is marked in an addition (new construction)
COO_STAIR = ("This is an existing house whose work is stated a change of occupancy (Gordium: Change of occupancy), so "
             "this limit may not bind this stair: an existing stair may remain where riser times tread comes to 70 to "
             "80 sq in on every step, no riser is over 9 in and they vary by 3/8 in at most, its headroom is at least 6 "
             "ft 6 in (6 ft 4 in for a stair used only now and then to a basement or attic) and it is at least 30 in "
             "wide (BO107.2.2){how}. A stair the work builds or alters is held to R318.7 (BO101.1, BO107.1), and one "
             "built against the code of its day gets no relief (BO102.1.2). Which this is isn't in the model: a person "
             "checks")
COO_STAIR_MET = "; measured, this one is within them"
COO_STAIR_UNKNOWN = "; not all of that is known here ({what})"
COO_STAIR_BROKEN = ("An existing stair may remain in a change of occupancy only within BO107.2.2's limits, and this one "
                    "isn't within them ({why}): it is held to R318.7")
# said on the house's line where the work is stated a change of occupancy
HOUSE_COO_WHY = (". The work is stated a change of occupancy (Gordium: Change of occupancy), so Appendix BO's BO107 holds "
                 "the whole house to the code for new construction except where it relaxes it (BO101.1, BO107.2, "
                 "R102.6.2): Gordium checks every room's ceiling height (BO107.2.3), an existing escape opening's or "
                 "stair's fail that BO107.2.1 or BO107.2.2 may spare needs review, and a sleeping room with no escape "
                 "opening, or a window with no fall protection, is held to this code (Gordium's reading: BO107.2.1 spares "
                 "openings that exist, and BO102.1.1 is the energy code's clause for existing systems); a person also "
                 "checks the fire "
                 "separation between the dwelling units (R302.3), a separate means of egress for each (R101.2 item 2: "
                 "without one, the house leaves this code), a sprinkler system where R309 asks one (BO107.2.6), smoke "
                 "alarms in each unit (R310.3), and the existing foundations and seismic detailing (BO107.2.4, "
                 "BO107.2.5){exempt}")
HOUSE_COO_EXEMPT = (". The dwelling units after the work aren't stated two or more: a change from a two-family dwelling "
                    "to a one-family dwelling needs none of BO107 (BO107.2's exception), so a BO107.2.3 fail needs review, "
                    "and a sleeping room's missing escape opening or an existing window's fall protection is read as for "
                    "other work")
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
# the groups after the change stated but not read (they disagree with what else is stated: egress's held line, GOD-259;
# a wording skeptic, round 4): restating them changes nothing, so the fix is the held line's own
CH10_HELD_WHY = ("Stated a change of occupancy under the work area method, but {what}: Chapter 10 holds the means of "
                 "egress to the Building Code by Table 1011.5's hazard categories of the groups before and after the "
                 "change (1011.5.1, 1011.5.2), so until both are stated and read the Building Code's rows need review. "
                 "{before}Correct the groups after it, or the facts they disagree with, as \"{line}\" says")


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
# the groups after the change read only on the architect's confirmation (GOD-264): Chapter 10's lift isn't taken on
# them (apply's `confirmed`), said with its own reason and no ask (review round 4, #750: the marks' or the rooms' words
# gave a reason that wasn't it and a fix that couldn't work)
CONFIRMED_LINE = "The occupancy groups are read as stated, as confirmed"   # egress.UNITS_CONFIRMED_NAME
CH10_CONFIRMED = (". Stated a change of occupancy, but the groups after it are read only on the architect's confirmation "
                  "against what disagrees with them (see \"{line}\"), so Chapter 10's relief isn't taken on them and the "
                  "Building Code's rows still need review")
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
HELD_LINE = "The occupancy groups disagree with what else is stated"   # egress.UNITS_HELD_NAME
GROUPS_SAID = {PREVIOUS: ("the groups before it", "building.previous_occupancy_groups"),
               "occupancy_groups": ("the groups after it", "building.occupancy_groups")}


def chapter_10_words(existing, method, building, values, lift, interior=None,
                     held: bool = False, confirmed: bool = False) -> tuple[str, str | None, list[str]]:
    """(the governs line's sentence on the change, the ask for the groups or None, the fields the ask waits on) where
    the work is stated a change of occupancy under the work area method; ("", None, []) otherwise, the method stated
    two ways among them (the guard's own words stand)."""
    from . import change_of_occupancy as change
    if existing is not True or method != "work_area":
        return "", None, []
    said = change_stated(building, values)
    if said["change"] is not True or METHOD in said["two_ways"]:
        return "", None, []
    if confirmed and not lift:
        return CH10_CONFIRMED.format(line=CONFIRMED_LINE), None, []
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
        elif held and key != PREVIOUS:
            # the groups after the change are stated, but held: the facts contradict them (egress.check's
            # groups_contradicted line says which; GOD-259), never "not stated"
            what.append(f"{name} are stated but not read, because they disagree with what else is stated (see "
                        f"\"{HELD_LINE}\")")
        elif not said["before" if key == PREVIOUS else "after"]:
            what.append(f"{name} aren't stated")
        else:
            continue
        fields.append(field)
    if held and "occupancy_groups" in [k for k in GROUPS_SAID if GROUPS_SAID[k][1] in fields]:
        before = ("State every group the building had before the work (Gordium: Previous occupancy groups), and "
                  if GROUPS_SAID[PREVIOUS][1] in fields else "")
        return "", CH10_HELD_WHY.format(what="; ".join(what), before=before,
                                        line=HELD_LINE).replace("and Correct", "and correct"), fields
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
              # R202 makes a bed and breakfast dwelling only by converting an existing one-family dwelling (review
              # round 1 of window replacement, two skeptics: stated new, a Yes was dropped unsaid and BO108.4's rows
              # passed); a value Gordium can't read counts too (it may say Yes), never a No
              "bed_and_breakfast": "the house is stated a bed and breakfast dwelling (Gordium: Bed and breakfast), "
                                   "which R202 makes only by converting an existing one-family dwelling (a house built "
                                   "new to lodge guests is a lodging house, R101.2 item 6)",
              "previous_occupancy_groups": "occupancy groups before a change are given (Gordium: Previous occupancy groups)"}


def _may_say_yes(mark) -> bool:
    """Whether a yes/no mark may say Yes: Yes, or a value Gordium can't read ("yes", "TRUE", 1, 0: never taken as No);
    No, left out (None) or blank text is no mark."""
    return mark is not None and mark is not False and not (isinstance(mark, str) and not mark.strip())


def sign_keys(building, values) -> list[str]:
    """The WORK_SIGNS facts stated in either the building block or the check's values (a sign stated in either place
    counts: review of window replacement's CI fix), in WORK_SIGNS' order: what new_but_existing names, and what
    sign_causes asks."""
    sources = [d for d in (values, building) if isinstance(d, dict)]
    return [k for k in WORK_SIGNS if any(d.get(k) not in (None, False, "") for d in sources)]


# GOD-232: each project fact the contradiction rests on, asked on its own beside Gordium: Project work, so the
# architect reaches the fact itself (it sat in a folded topic Setup draws last under New, reachable only by search):
# never cleared nor left unsent (principle 4), the architect settles it either way
SIGN_ASK = ("Stated a new building, but {what}, which only work on an existing building has, so whether the work is new "
            "isn't read. If the building is new, {how}; if it is work on an existing building, choose Existing "
            "building work (Gordium: Project work)")
# each fact: (what is given, how a new building settles it, the pane card's headline: the settling, never "say the method")
SIGN_OR = ", or say the work is on an existing building"
SIGN_ASK_PARTS = {"alteration_level": ("an alteration level is given (Gordium: Alteration level)",
                                       "choose Not stated for it",
                                       "Choose Not stated for the alteration level" + SIGN_OR),
                  METHOD: ("an existing building method is given (Gordium: Existing building method)",
                           "choose Not stated for it",
                           "Choose Not stated for the existing building method" + SIGN_OR),
                  "change_of_occupancy": ("a change of occupancy is given (Gordium: Change of occupancy)",
                                          "choose No for it",
                                          "Answer No to the change of occupancy" + SIGN_OR),
                  "bed_and_breakfast": ("a bed and breakfast dwelling is given (Gordium: Bed and breakfast; the "
                                        "Residential Code, R202, makes one only by converting an existing one-family "
                                        "dwelling)", "choose No for it",
                                        "Answer No to Bed and breakfast" + SIGN_OR),
                  # typed words: blank words typed in the form aren't saved (the Setup form's ExistingWorkFacts says so)
                  "previous_occupancy_groups": ("occupancy groups before a change are given (Gordium: Previous "
                                                "occupancy groups)", "clear them in Revit's Project Information",
                                                "Clear the previous occupancy groups" + SIGN_OR)}


def sign_causes(building, values) -> list[dict]:
    """One ask per project fact that makes a project stated new read as not stated (sign_keys): the fact's own field,
    so the pane answers it in place, and how to settle it either way. Asks only: no row's outcome changes."""
    return [{"kind": "mark", "key": f"fact:{k}", "words": SIGN_ASK.format(what=SIGN_ASK_PARTS[k][0],
                                                                          how=SIGN_ASK_PARTS[k][1]),
             "elements": [], "measure": k, "field": f"building.{k}", SIGN_HEADLINE: SIGN_ASK_PARTS[k][2]}
            for k in sign_keys(building, values)]


# a sign's own card headline (ui_data._from_cause reads it), and the start of its words (ui_data._method_first keeps a
# sign's level ask beside the method's: both are the contradiction, cleared at once)
SIGN_HEADLINE = "sign_headline"
SIGN_START = SIGN_ASK.split("{what}")[0]


def _with_signs(items: list[dict], signs: list[dict]) -> list[dict]:
    """The items, each that asks Gordium: Project work (cause(None)) also asking each of `signs`, once; every other
    item, and every status and word, as it was."""
    if not signs:
        return items
    ask = f"fact:{EXISTING}"
    out = []
    for i in items:
        causes = i.get("causes") if isinstance(i, dict) else None
        if isinstance(causes, list) and any(isinstance(c, dict) and c.get("key") == ask for c in causes):
            have = {c.get("key") for c in causes if isinstance(c, dict)}
            i = {**i, "causes": [*causes, *(s for s in signs if s["key"] not in have)]}
        out.append(i)
    return out


def new_but_existing(given: dict, building, values, interior=None) -> str | None:
    """Why a project stated new can't be read as new, or None: a fact only work on an existing building has is
    stated beside it (an alteration level, a method, a change of occupancy said yes), or a room is marked in the
    work area (rooms[].in_work_area) or in an addition (rooms[].in_addition). Read as the building block's over the
    check's values, as `stated` reads."""
    if given.get(EXISTING) is not False:
        return None
    # a sign stated in either place counts (review of window replacement's CI fix: the block's No or blank over the
    # values' Yes hid it, and a stated-new house kept the passes a bed and breakfast's BO108.4 could make wrong)
    signs = [WORK_SIGNS[k] for k in sign_keys(building, values)]
    rooms = interior.get("rooms") if isinstance(interior, dict) else None
    # a room's mark that is Yes, or that can't be read ("yes", "True", 1: it may say Yes), as the building's signs above
    # (review of fix/room-fields-normalised: only an exact True counted, so a mark Gordium can't read kept every pass)
    for key, what in (("in_work_area", "in the work area (Gordium: Work area)"),
                      (ADDITION, "in an addition (Gordium: Addition)")):
        marks = [r.get(key) for r in rooms if isinstance(r, dict)] if isinstance(rooms, list) else []
        if any(m is True for m in marks):
            signs.append(f"a room is marked {what}")
        elif any(_may_say_yes(m) for m in marks):
            signs.append(f"a room's mark of whether it is {what} can't be read (it may say Yes)")
    # a room's group before a change of occupancy, as the building's groups before are (merge train 6's review: only
    # the building's counted, so a room marked with its old group beside Project work New kept every pass)
    if isinstance(rooms, list) and any(isinstance(r, dict) and r.get("previous_occupancy_group") not in (None, "")
                                       for r in rooms):
        signs.append("a room is marked with its group before a change of occupancy (Gordium: Previous occupancy group)")
    openings = interior.get("openings") if isinstance(interior, dict) else None
    marks = [o.get(REPLACEMENT) for o in openings if isinstance(o, dict)] if isinstance(openings, list) else []
    if any(m is True for m in marks):
        signs.append("a window is marked a replacement (Gordium: Replacement window)")
    elif any(_may_say_yes(m) for m in marks):
        signs.append("a window's mark of whether it is a replacement (Gordium: Replacement window) can't be read (it "
                     "may say Yes)")
    return NEW_BUT.format(what="; ".join(signs)) if signs else None


def _yes_no_fact(building, values, key: str) -> tuple[bool | None, bool]:
    """(the yes/no fact `key` as stated: True, False, or None where not stated or not read; whether it was given but not
    read): the building block's and the check's values, as `stated` reads the work; a value that isn't Yes or No, or
    the two stating it two ways, is not read (never taken as No)."""
    vals = values if isinstance(values, dict) else {}
    block = building if isinstance(building, dict) else {}
    given = [d[key] for d in (block, vals) if key in d]
    if not given:
        return None, False
    if any(type(v) is not bool for v in given) or len(set(given)) > 1:
        return None, True
    return given[0], False


def bed_and_breakfast(building, values) -> tuple[bool | None, bool]:
    """(whether the house is stated a bed and breakfast dwelling: True, False, or None where not stated or not read;
    whether it was given but not read): the building block's over the check's values, as `stated` reads the work; a
    value that isn't Yes or No, or the two stating it two ways, is not read (never taken as No)."""
    return _yes_no_fact(building, values, BED_AND_BREAKFAST)


def change_of_occupancy(building, values) -> tuple[bool | None, bool]:
    """(whether the work is stated a change of occupancy, Gordium: Change of occupancy: True, False, or None where not
    stated or not read; whether it was given but not read), read as `bed_and_breakfast` reads its fact."""
    return _yes_no_fact(building, values, CHANGE)


def _dwelling_units(values) -> int | None:
    """The dwelling units stated (the check's `dwelling_units`, a whole number), or None where not stated or not one."""
    units = values.get("dwelling_units") if isinstance(values, dict) else None
    return units if isinstance(units, int) and not isinstance(units, bool) else None


def _inches(x) -> str:
    return f"{round(x, 3):g}"


def bo107_2_2(measures) -> tuple[str, list[str]]:
    """Whether a flight is within BO107.2.2's limits for an existing stair that may remain in a change of occupancy, from
    its measures (each the cautious way): ("met", []) where every limit is measured and met; ("broken", why) where one is
    measured and surely broken; else ("unknown", what isn't settled). Item 1's product, riser height times tread depth,
    is bounded from the flight's tallest riser and shallowest tread with their variations: the step with the tallest
    riser comes to at least tallest x shallowest, the step with the shallowest tread to at most that; every step lies
    between (tallest - riser variation) x shallowest and tallest x (shallowest + tread variation). Headroom: 6 ft 6 in,
    or 6 ft 4 in for a stair used only now and then to a basement or attic, which the model doesn't say (between the
    two: unknown). Width: BO107.2.2 doesn't say where it is measured, so broken only where even the flight's full width
    between finished surfaces is under 30 in (`stair_width`, or where that isn't given its clear width above the
    handrails, `stair_clear_width`: the least width between its sides, a wall's face or, open, the treads' ends, which
    no handrail narrows; review round 1: `stair_width` alone left a 26 in stair "unknown"), and met only where its clear
    widths above and at the handrails are both 30 in or more."""
    m = measures if isinstance(measures, dict) else {}

    def num(k):
        v = m.get(k)
        return v if isinstance(v, (int, float)) and not isinstance(v, bool) else None
    riser, tread, rv, tv = num("stair_riser_height"), num("stair_tread_depth"), num("stair_riser_variation"), \
        num("stair_tread_variation")
    clear = [num("stair_clear_width"), num("stair_clear_width_at_handrail")]
    head, full = num("stair_headroom"), num("stair_width") if num("stair_width") is not None else clear[0]
    broken, unknown = [], []
    if riser is None:
        unknown.append("the riser height")
    elif riser > 9:
        broken.append(f"a riser of {_inches(riser)} in, over 9 in")
    if rv is None:
        unknown.append("how much the risers vary")
    elif rv > 0.375:
        broken.append(f"risers varying by {_inches(rv)} in, over 3/8 in")
    if riser is None or tread is None:
        unknown.append("riser times tread")
    elif riser * tread > 80:
        broken.append(f"riser times tread over 80 sq in on the step with the tallest riser ({_inches(riser)} in by at "
                      f"least {_inches(tread)} in)")
    elif riser * tread < 70:
        broken.append(f"riser times tread under 70 sq in on the step with the shallowest tread ({_inches(tread)} in by "
                      f"at most {_inches(riser)} in)")
    elif rv is None or tv is None or (riser - rv) * tread < 70 or riser * (tread + tv) > 80:
        unknown.append("riser times tread on every step")
    if head is None:
        unknown.append("the headroom")
    elif head < 76:
        broken.append(f"headroom of {_inches(head)} in, under 6 ft 4 in")
    elif head < 78:
        unknown.append("whether it is a stair used only now and then to a basement or attic (its headroom is under 6 ft "
                       "6 in, at least 6 ft 4 in)")
    if full is not None and full < 30:
        broken.append(f"a width of {_inches(full)} in, under 30 in")
    elif None in clear or min(clear) < 30:
        unknown.append("its width where BO107.2.2 measures it (its clear width is under 30 in at or above the "
                       "handrails, or not measured)")
    if broken:
        return "broken", broken
    return ("unknown", unknown) if unknown else ("met", [])


def facts(given: dict) -> tuple[bool | None, str | None]:
    """(work on an existing building: True, False or None when not stated; the method or None)."""
    existing = given.get(EXISTING)
    method = given.get(METHOD)
    return (existing if isinstance(existing, bool) else None), (method if method in METHODS else None)


def bb_cause(unread: bool = False) -> dict:
    """The cause of a row only the bed and breakfast fact can free (a house stated existing, the fact not read): the
    fact asked on that row alone (a question on Project Information, never a person's check)."""
    return {"kind": "mark", "key": f"fact:{BED_AND_BREAKFAST}", "words": HOUSE_BB_ASK_WORDS.format(
        said=BB_ASK_SAID[unread]), "elements": [], "measure": BED_AND_BREAKFAST,
            "field": f"building.{BED_AND_BREAKFAST}"}


def coo_cause(unread: bool = False) -> dict:
    """The cause of BO107.2.3's row where the house is stated existing and the change of occupancy isn't read: the fact
    asked on that row alone (a question on Project Information, never a person's check)."""
    return {"kind": "mark", "key": f"fact:{CHANGE}", "words": HOUSE_COO_ASK_WORDS.format(said=COO_ASK_SAID[unread]),
            "elements": [], "measure": CHANGE, "field": f"building.{CHANGE}"}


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


def _review(i: dict, why: str, existing: bool | None, unread: bool = False, house: bool = False,
            the_cause: dict | None = None) -> dict:
    """An item turned to needs review: its reason first, the Building Code's own words kept after it (less the word
    "complies"), its one cause the guard's (or `the_cause`) and its how far off said for a row in review."""
    reason = _turned(i.get("reason"), why)
    detail = dict(i.get("detail") or {})
    detail["line"] = reason
    part = i.get("part") if isinstance(i.get("part"), dict) else {}
    own = [part["id"]] if isinstance(part.get("id"), str) else []
    out = {**i, "status": present.REVIEW, "mark": present.MARK[present.REVIEW], "reason": reason, "detail": detail,
           "causes": [the_cause or cause(existing, own, unread, house)]}
    out.pop("open", None)                # the measuring's why-in-review: not this row's (it passed or failed)
    if "how_far" in out:
        out["how_far"] = _how_far(out["how_far"], i.get("status") in (present.COMPLIES, present.MET))
    return out


def apply(law: dict, items: list[dict], rows: list[dict], results: dict, building: dict, own_item,
          values: dict | None = None, interior=None, decorate=None, parts=None, held: bool = False,
          confirmed: bool = False) -> list[dict]:
    """The law's items with the guard applied (rows and results changed in place to match); `building`: the
    description's building block, `values` the check's (`stated`); `own_item(id, name, status, reason)` makes the
    law's own line. The Residential Code's law has its own guard (`_apply_house`); any other is returned as it is."""
    if law.get("scope") == HOUSE_SCOPE:
        out = _apply_house(law, items, rows, results, building, own_item, values, interior, decorate, parts)
    elif law.get("scope") == SCOPE:
        out = _apply_building(law, items, rows, results, building, own_item, values, interior, decorate, parts, held,
                              confirmed)
    else:
        return items
    # a project stated new beside a fact only existing work has: that fact asked too, where Project work is (GOD-232)
    contradiction = new_but_existing(stated(building, values)[0], building, values, interior)
    return _with_signs(out, sign_causes(building, values)) if contradiction else out


def _apply_building(law: dict, items: list[dict], rows: list[dict], results: dict, building: dict, own_item,
                    values: dict | None = None, interior=None, decorate=None, parts=None,
                    held: bool = False, confirmed: bool = False) -> list[dict]:
    """apply's guard for the Building Code's law (its scope SCOPE). `confirmed`: the groups read only on the
    architect's confirmation against what disagrees (GOD-264): Chapter 10's lift (a change of occupancy worked out
    from them, Table 1011.5) isn't taken on them, since the rows it lets stand don't name the groups to cite it
    (review round 3, #750): those rows stay guarded, needing review."""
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
    lift = None if confirmed else chapter_10_lift(existing, method, building, values, interior)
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
        said, ask, fields = chapter_10_words(existing, method, building, values, lift, interior, held, confirmed)
        out.insert(0, own_item(GOVERNS_ID, GOVERNS_NAME, present.REVIEW,
                               GOVERNS_WHY.format(method=METHOD_WORDS[method] if method or not bad
                                                  else "the method can't be read: " + "; ".join(bad))
                               .replace(ALL_REVIEW, LIFTED_REVIEW if lift else ALL_REVIEW) + said
                               + level_set_aside_words(building, values)))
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
    """Whether the stair lift is on (STAIR_LIFT: off until question 4.15 is answered); a function, so its tests can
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


def _flights(parts) -> dict[str, dict]:
    """{flight id: its measures} for each stair part (the law's measured parts) whose id is given once."""
    stairs = parts.get("stair") if isinstance(parts, dict) else None
    stairs = [s for s in stairs if isinstance(s, dict)] if isinstance(stairs, list) else []
    ids = [s.get("id") for s in stairs]
    # a figure measured but kept beside the rules' measures (`more`: the tread variation) counts as measured
    return {s["id"]: {**(s.get("more") or {}), **(s.get("measures") or {})} for s in stairs
            if isinstance(s.get("id"), str) and ids.count(s["id"]) == 1}


def _apply_house(law: dict, items: list[dict], rows: list[dict], results: dict, building, own_item,
                 values: dict | None, interior=None, decorate=None, parts=None) -> list[dict]:
    """The Residential Code's items for work on an existing house (rows and results changed in place to match):
    stated new, unchanged; stated existing or not stated, a pass of a rule Appendix BO can make stricter
    (house_tightened) needs review, every other answer stands, and one line says Appendix BO governs or asks. `parts`:
    the law's measured parts (each flight's measures, for BO107.2.2 in a change of occupancy)."""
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
    if existing is True:            # never a flight that may carry on an existing stair (BO105.10.4: risers added)
        joined = house_work_area.stairs_meeting_existing(interior)
        kept_by.update({fid: ADDITION_KEPT for fid in house_work_area.stairs_in_addition(interior) if fid not in joined})
    stair_rules = {rid for rid, bo in stricter.items() if bo and set(bo) <= STAIR_SECTIONS
                   and (names.get(rid) or {}).get("for_each") == "stair"}
    rooms = interior.get("rooms") if isinstance(interior, dict) and isinstance(interior.get("rooms"), list) else []
    no_marks = existing is True and not any(isinstance(r, dict) and isinstance(r.get(WORK_AREA), bool) for r in rooms)
    # window replacement: the house stated a bed and breakfast dwelling or not (BO108.4's rows), the escape windows
    # marked replacements (R319's fails), each window's opening and room (R321.2.1's fails), for a house stated existing
    bb, bb_unread = bed_and_breakfast(building, values)
    bb_rules = {rid for rid, bo in stricter.items() if bo and set(bo) <= BB_SECTIONS}
    replaced = house_work_area.replacement_openings(interior) if existing is True else set()
    r319_opening = {rid for rid, r in names.items() if isinstance(r, dict) and r.get("kind") == "rule"
                    and r.get("for_each") == "emergency_escape_opening" and rid.startswith("general.r319_")}
    windows = house_work_area.window_openings(interior) if existing is True else {}
    # the change of occupancy, for a house stated existing: its reliefs (BO107.2.1's escape openings, BO107.2.2's stairs:
    # fails to needs review, never a pass) and requirements (BO107.2.3's rooms; the escape lift off where the house is
    # made two or more units: BO107.2's exception spares only a change from two-family to one-family)
    coo_fact, coo_unread = change_of_occupancy(building, values)
    coo = existing is True and coo_fact is True
    units = _dwelling_units(values)
    coo_two = coo and units is not None and units >= 2
    added_openings = house_work_area.openings_in_addition(interior) if coo else set()
    # the openings drawn (each given once): BO107.2.1 spares an existing opening, never a sleeping room with none
    drawn_openings = set(house_work_area.openings_once(interior)) if coo else set()
    added_flights = set(house_work_area.stairs_in_addition(interior)) if coo else set()
    coo_escape = {rid for rid in r319_opening if not rid.startswith("general.r319_6_")}
    coo_stair = {rid for rid, r in names.items() if isinstance(r, dict) and r.get("kind") == "rule"
                 and r.get("for_each") == "stair" and rid.startswith("general.r318_7_")
                 and not rid.startswith(("general.r318_7_8_", "general.r318_7_11_"))}
    flights = _flights(parts) if coo else {}

    def why(rule_id: str | None, outcome: str | None) -> str | None:
        if (names.get(rule_id) or {}).get("kind") != "rule":
            return None
        if rule_id in own:
            sections = ", ".join(own[rule_id])
            if existing is None and outcome == "pass":
                return HOUSE_UNSTATED_OWN.format(sections=sections, said=SAID[unread])
            if rule_id == COO_CEILING:       # no room read: the change of occupancy not stated (or not read) asks it
                if existing is True and coo_fact is None and outcome == "not_applicable":
                    return HOUSE_COO_ASK.format(sections=sections, said=COO_SAID[coo_unread])
                return None
            if no_marks and outcome == "not_applicable":
                return HOUSE_NO_MARKS.format(sections=sections)
            return None
        if rule_id not in stricter or outcome not in turns.get(rule_id, ("pass",)):
            return None
        sections = ", ".join(stricter[rule_id])
        if rule_id in bb_rules:              # only a bed and breakfast dwelling is reached (BO108.4)
            if bb is False:
                return None
            if existing is True and outcome == "pass":
                return (HOUSE_BB_PASS if bb else HOUSE_BB_ASK_PASS).format(sections=sections, said=BB_SAID[bb_unread])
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

    def the_cause(rule_id, outcome) -> dict | None:
        """A turned row's cause where it isn't the guard's own: the bed and breakfast fact, asked only on the rows it
        frees (a house stated existing, the fact not read); the change of occupancy, on BO107.2.3's row alone."""
        if rule_id in bb_rules and existing is True and bb is None and outcome == "pass":
            return bb_cause(bb_unread)
        if rule_id == COO_CEILING and existing is True and coo_fact is None and outcome == "not_applicable":
            return coo_cause(coo_unread)
        return None

    def bb_kept(rule_id, outcome) -> bool:
        """A pass of a rule the walk turns only through BO108.4, which the house stated no bed and breakfast keeps."""
        return bb is False and outcome == "pass" and rule_id in bb_rules

    def lifted(rule_id, outcome, part_id) -> str | None:
        """Why a fail of the house stated existing needs review instead (or None): an escape window marked a
        replacement (R319.5, BO105.2.2, BO105.2.3: REPLACEMENT_R319_2 for R319.2's limits, REPLACEMENT_R319 for the
        rest of R319); a window's fall protection where the window is neither marked a replacement nor in a room of an
        addition (WINDOW_FALL_LIFTED). Never a pass."""
        if existing is not True or outcome != "fail":
            return None
        if coo and rule_id in coo_escape and part_id in drawn_openings and part_id not in added_openings:   # BO107.2.1
            return COO_REPLACEMENT if part_id in replaced else COO_ESCAPE
        if coo and rule_id in coo_stair and part_id not in added_flights:        # BO107.2.2
            state, what = bo107_2_2(flights.get(part_id))
            if state != "broken":
                return COO_STAIR.format(how=COO_STAIR_MET if state == "met"
                                        else COO_STAIR_UNKNOWN.format(what="; ".join(what)))
        if coo and rule_id == COO_CEILING and not coo_two:                      # BO107.2's exception may spare it
            return COO_ONE_UNIT.format(units=UNITS_WORDS.get(units, units))
        if rule_id in r319_opening and part_id in replaced:
            return REPLACEMENT_R319_2 if rule_id.startswith("general.r319_2_") else REPLACEMENT_R319
        if rule_id in FALL_RULES and not coo_two:        # in a house made two units, BO101.1 reaches every window
            opening, room = windows.get(part_id, (None, None))
            if opening is None or (opening.get(REPLACEMENT) is not True
                                   and not (isinstance(room, dict) and room.get(ADDITION) is True)):
                return WINDOW_FALL_LIFTED
        return None

    def escape_lifted(rule_id, outcome, within) -> bool:
        """R319.1's fail for a sleeping room on a story every room of which is marked out of the work area, in a
        house stated existing (ESCAPE_LIFTED); never in a change of occupancy that makes the house two or more units
        (BO101.1, BO107.2: every sleeping room is held to R319.1, and BO107.2.1 spares existing openings, not a room
        with none)."""
        room = within.get("id") if isinstance(within, dict) else None
        return existing is True and outcome == "fail" and rule_id in ESCAPE_RULES and not coo_two \
            and house_work_area.story_out_of_work_area(interior, room)

    def stair_broken(rule_id, outcome, part_id) -> str | None:
        """For a stair rule's fail on an existing flight in a change of occupancy that BO107.2.2 can't spare (a limit
        of it measured and broken): words saying so, the fail standing."""
        if not (coo and outcome == "fail" and rule_id in coo_stair and part_id not in added_flights):
            return None
        state, why = bo107_2_2(flights.get(part_id))
        return COO_STAIR_BROKEN.format(why="; ".join(why)) if state == "broken" else None

    out, kept_ids, lifted_ids = [], set(), set()
    for i in items:
        part = i.get("part") if isinstance(i.get("part"), dict) else {}
        status = STATUS_OUTCOME.get(i.get("status")) or {present.FAILS: "fail"}.get(i.get("status"))
        if escape_lifted(i.get("rule"), {present.FAILS: "fail"}.get(i.get("status")), part.get("within")):
            w = ESCAPE_LIFTED
        elif w := lifted(i.get("rule"), status, part.get("id")):
            lifted_ids.add(i.get("id"))
        elif unaltered(i.get("rule"), part):
            w = None
            if STATUS_OUTCOME.get(i.get("status")) == "pass":      # kept, saying what it rests on
                i = _kept(i, kept_by[part.get("id")])
                kept_ids.add(i.get("id"))
        elif bb_kept(i.get("rule"), status):                       # kept: not a bed and breakfast, as stated
            w = None
            i = _kept(i, BB_KEPT)
            kept_ids.add(i.get("id"))
        elif broke := stair_broken(i.get("rule"), status, part.get("id")):   # a fail BO107.2.2 can't spare: said
            w = None
            i = _kept(i, broke)
            kept_ids.add(i.get("id"))
        else:
            w = why(i.get("rule"), STATUS_OUTCOME.get(i.get("status")))
        out.append(_review(i, w, existing, unread, house=True, the_cause=the_cause(i.get("rule"), status))
                   if w else i)
    shown = {_key({**(i.get("part") if isinstance(i.get("part"), dict) else {}), "rule": i.get("rule")}) for i in out}
    turned_rules, kept_rules, lifted_rules = set(), set(), set()
    for r in rows:
        if escape_lifted(r.get("rule"), r.get("outcome"), r.get("within")):
            r["outcome"] = "needs_review"
            r["reason"] = _turned(r.get("reason"), ESCAPE_LIFTED)
            r["line"] = _turned(r.get("line"), ESCAPE_LIFTED)
            turned_rules.add(r.get("rule"))
            continue
        if w := lifted(r.get("rule"), r.get("outcome"), r.get("id")):
            r["outcome"] = "needs_review"
            r["reason"] = _turned(r.get("reason"), w)
            r["line"] = _turned(r.get("line"), w)
            lifted_rules.add(r.get("rule"))
            continue
        if broke := stair_broken(r.get("rule"), r.get("outcome"), r.get("id")):
            r["reason"] = _with_kept(r.get("reason"), broke)
            r["line"] = _with_kept(r.get("line"), broke)
            continue
        was = _as_pass(r.get("outcome"))
        if was == "pass" and unaltered(r.get("rule"), r):
            kept_rules.add(r.get("rule"))
            r["reason"] = _with_kept(r.get("reason"), kept_by[r.get("id")])
            r["line"] = _with_kept(r.get("line"), kept_by[r.get("id")])
        if bb_kept(r.get("rule"), was):
            r["reason"] = _with_kept(r.get("reason"), BB_KEPT)
            r["line"] = _with_kept(r.get("line"), BB_KEPT)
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
                item["causes"] = [the_cause(r.get("rule"), was)
                                  or cause(existing, [r["id"]] if r.get("id") else [], unread, house=True)]
                out.append(item)
                shown.add(_key(r))
    for key, outcome in list(results.items()):
        mine = [r for r in rows if r.get("rule") == key]
        if (key in ESCAPE_RULES and key in turned_rules or key in lifted_rules) and mine:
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
                      if i is not before and i.get("rule") and i.get("id") not in kept_ids | lifted_ids})
    turned = (", ".join(names[c].get("title") or c for c in changed)) if changed else "none in this check"
    if existing is None:
        out.insert(0, own_item(HOUSE_QUESTION_ID, HOUSE_QUESTION_NAME, present.REVIEW, HOUSE_QUESTION_WHY.format(
            said=(CANT_READ.format(bad="; ".join(bad)) if unread
                  else NOT_STATED + (f" ({'; '.join(bad)})" if bad else "")), rows=turned)))
        out[0]["causes"] = [cause(None, (), unread, house=True)]
    else:
        added = any(isinstance(r, dict) and r.get(ADDITION) is True for r in rooms)
        out.insert(0, own_item(HOUSE_GOVERNS_ID, HOUSE_GOVERNS_NAME, present.REVIEW,
                               HOUSE_GOVERNS_WHY.format(rows=turned, addition=HOUSE_ADDITION_WHY if added else "",
                                                        replacement=HOUSE_REPLACEMENT_WHY if replaced else "",
                                                        change=HOUSE_COO_WHY.format(
                                                            exempt="" if coo_two else HOUSE_COO_EXEMPT)
                                                        if coo else "")))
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
LEVEL_OFF_PLAN = ("Stated alteration {level}, but {n} room{s} drawn {s_are} not on the plan where Gordium can read "
                  "the floor area, so the work area's share of the building area isn't worked out and the stated level "
                  "isn't read: the rows that rest on it need review. Enclose, place or delete those Rooms")
MARK_UNREAD_IN = (", reading as in the work area {rooms}, whose work area mark (Gordium: Work area) can't be read: it "
                  "may say Yes")
MARK_UNREAD_OUT = (", reading as outside the work area {rooms}, whose work area mark (Gordium: Work area) can't be "
                   "read: it may say No")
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


def _room_area(r) -> float:
    """A room's floor area as work_area_share counts it: its floor outline less its holes."""
    return max(0.0, _area(r.get("floor") or []) - sum(_area(h) for h in r.get("holes") or [] if isinstance(h, list)))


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
    area = _room_area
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
    rooms = interior.get("rooms") if isinstance(interior, dict) else None
    # a room whose work area mark can't be read ("yes", "TRUE", 1) may be in the work area or not: the share is read
    # with every such room in (its greatest) and with every one out, or, where no room is marked an exact Yes, with
    # the smallest of them alone in (its least: the share only rises as rooms are added), either contradicting the
    # level taking it away, as the outdoor rooms are (review of fix/room-fields-normalised: only an exact Yes counted,
    # so a stated Level 1 or Level 2 stood beside such a room and Chapter 8's or Level 3's flags read not applicable)
    unsure = [r for r in rooms or [] if isinstance(r, dict) and r.get(WORK_AREA) is not True
              and _may_say_yes(r.get(WORK_AREA))]

    def read_in(given, these):
        return {**given, "rooms": [{**r, WORK_AREA: True} if any(r is u for u in these) else r
                                   for r in given.get("rooms") or []]}

    def any_share(given):
        return work_area_share(given) or (work_area_share(read_in(given, unsure)) if unsure else None)
    if len(maybe) > OUTDOOR_MOST:
        return LEVEL_UNREAD.format(level=LEVEL_WORDS[level], n=len(maybe)) if any_share(interior) else None
    # a room off the plan (on_plan false: not enclosed, redundant or unplaced) has no floor area read, so the share isn't
    # worked out: Level 2 or 3 isn't read, never kept on a share that leaves it out; Level 1 is still taken away by any
    # room marked in the work area, whatever the share (review rounds 3 and 4 of the unplaced Rooms PR: a "no share"
    # kept a wrong Level 1 and hid Chapter 8)
    off = [r for r in rooms or [] if isinstance(r, dict) and r.get("on_plan") is False]
    if off and level != "level_1" and any_share(interior):
        return LEVEL_OFF_PLAN.format(level=LEVEL_WORDS[level], n=len(off), s="" if len(off) == 1 else "s",
                                     s_are="is" if len(off) == 1 else "are")
    readings = []
    for k in range(len(maybe) + 1):
        for out in itertools.combinations(maybe, k):
            kept = interior if not out else {**interior, "rooms": [
                r for r in rooms if not any(r is o for o in out)]}          # by the room itself: ids may be shared
            here = [u for u in unsure if not any(u is o for o in out)]   # its unreadable marks, read in or out
            readings.append((out, [], work_area_share(kept)))
            if here:
                readings.append((out, here, work_area_share(read_in(kept, here))))
                if len(here) > 1 and not any(isinstance(r, dict) and r.get(WORK_AREA) is True for r in kept["rooms"]):
                    least = min(here, key=_room_area)                # no exact Yes: the least share is one room's
                    readings.append((out, [least], work_area_share(read_in(kept, [least]))))
    got = next(((o, i, g) for o, i, g in readings if g is not None
                and (level == "level_1" or (level == "level_2") == (g["share"] > 0.5))), None)
    if got is None:
        return None

    def names(rs):
        return ", ".join(r["name"] if isinstance(r.get("name"), str) and r["name"].strip() else str(r.get("id"))
                         for r in rs)
    # the rooms this reading leaves out, named (review round 4: "the rooms drawn as outdoors" read as all of them), and
    # those whose unreadable mark it reads as in the work area, and as outside it
    left_out = OUTDOOR_LEFT_OUT.format(rooms=names(got[0])) if got[0] else ""
    if got[1]:
        left_out += MARK_UNREAD_IN.format(rooms=names(got[1]))
    outside = [u for u in unsure if not any(u is o for o in got[0]) and not any(u is i for i in got[1])]
    if outside:
        left_out += MARK_UNREAD_OUT.format(rooms=names(outside))
    got = got[2]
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


LEVEL_SET_ASIDE = (". The alteration level stated ({level}; Gordium: Alteration level) isn't read: the Existing Building "
                   "Code uses it only under the work area method (Chapters 6 to 12; 301.3.2), and {method}. Clear it, unless "
                   "the work follows the work area method: then state that method (Gordium: Existing building method)")
LEVEL_METHOD_WORDS = {"prescriptive": "the method stated is prescriptive", "performance": "the method stated is performance",
                      None: "no method is stated"}


def level_read(building, values=None) -> bool:
    """Whether the stated alteration level is read: only under the work area method, stated and read (`stated`: the
    building block's over the check's values, never stated two ways). Every rule of the Existing Building Code that reads
    the level sits behind work_area_method (its rulebook's applies_when), so under another method, or none, a level
    kept from an earlier choice is set aside, never read: no level line, no chapter taken away by it (GOD-81)."""
    got, _ = stated(building, values)
    return got.get(METHOD) == "work_area" and METHOD not in two_ways(building, values)


def level_given(building, values=None) -> str | None:
    """The alteration level as given (the building block's over the check's values), in words, or None where none is:
    "Level 2", or the words given where they aren't a level Gordium reads."""
    said = [d[LEVEL_FACT] for d in (building, values) if isinstance(d, dict) and d.get(LEVEL_FACT) not in (None, "")]
    if not said:
        return None
    return LEVEL_WORDS.get(said[0], f'"{said[0]}"') if isinstance(said[0], str) else f'"{said[0]}"'


def level_set_aside_words(building, values=None) -> str:
    """The words the Existing Building Code's line adds where a level is given but not read (level_read), else ""."""
    level = level_given(building, values)
    if level is None or level_read(building, values):
        return ""
    method = stated(building, values)[0].get(METHOD)
    words = LEVEL_METHOD_WORDS.get(method) if METHOD not in two_ways(building, values) else None
    if words is None or (method is None and any(isinstance(d, dict) and d.get(METHOD) not in (None, "")
                                                for d in (building, values))):
        words = "the method can't be read"
    return LEVEL_SET_ASIDE.format(level=level, method=words)


def without_level(building, values):
    """(building, values) with the stated alteration level left out where it isn't read (level_read), else as given."""
    if level_read(building, values):
        return building, values
    return ({k: v for k, v in building.items() if k != LEVEL_FACT} if isinstance(building, dict) else building,
            {k: v for k, v in values.items() if k != LEVEL_FACT} if isinstance(values, dict) else values)


def level_checked(building, interior, values=None):
    """The building block as the Existing Building Code's law reads it: the stated alteration level left out where
    level_contradiction says the work area drawn contradicts it (unknown: its rows need review)."""
    if isinstance(building, dict) and level_contradiction(building, interior, values):
        return {k: v for k, v in building.items() if k != LEVEL_FACT}
    return building


def level_items(law: dict, building, interior, own_item, values=None) -> list[dict]:
    """The law's one line where the stated level and the work area drawn disagree (needs review), else none; never
    under another method than the work area method, or none, where the level isn't read (level_read)."""
    if not level_read(building, values):
        return []
    why = level_contradiction(building, interior, values)
    if not why:
        return []
    item = own_item(LEVEL_ID, LEVEL_NAME, present.REVIEW, why)
    item["causes"] = [{"kind": "mark", "key": f"fact:{LEVEL_FACT}", "words": why, "elements": [], "measure": LEVEL_FACT,
                       "field": f"building.{LEVEL_FACT}"}]
    return [item]
