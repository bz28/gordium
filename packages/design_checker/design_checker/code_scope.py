"""Which New York code a building's egress is checked against: the 2025 Residential Code of New York State (RCNYS)
or the 2025 Building Code of New York State (BCNYS). Plain code over stated facts, no AI; decided
2026-11-22 (docs/decisions/2026-11-22_which_ny_code.md).

    decide(values, building, uses, place, interior) -> {"code": "residential_code" | "building_code" | None,
                                                        "why": words, "cites": [...]}

(`interior`: the description checked, read for its rooms of care: care_rooms.)

The law (both books say the same, in their own words):

- RCNYS R101.2 (PDF p.24): "The provisions of this code shall apply to ... the following buildings and structures,
  provided that such building or structure is not more than three stories above grade plane in height with a
  separate means of egress ...: 1. Detached one-family dwellings. 2. Detached two-family dwellings in which each
  dwelling unit has a separate means of egress. 3. Townhouses. 4. Bed and breakfast dwellings. 5. Live/work units
  located in townhouses ... 6. Owner-occupied lodging houses that have five or fewer guestrooms and are provided with
  an automatic sprinkler system ... 7. Manufactured homes used as dwelling units." Its exception lets the BCNYS be
  applied to them instead, "provided that all applicable provisions of the Building Code of New York State are
  applied".
- BCNYS 101.2 (PDF p.22): the BCNYS covers "every building or structure", exception 1 sending the same list (1.1 to
  1.7) to the RCNYS.

`code` None is needs review: a fact the decision needs is missing or the facts leave both books possible; `why` says
which, in plain words. Never a guess for the Residential Code (principle 4).

`values` are the check's building values (Ithaca's measures: `use`, `stories`, `dwelling_units`,
`attached_units_in_building`, `home_occupation`, `rooms_let_for_profit`, `accessory_dwelling_unit`, `adu_detached`);
`building` the interior description's `building` block (the architect's statements for the state's code: FACTS).
"""

import functools
import hashlib
import json
import math
import re
from pathlib import Path

RESIDENTIAL = "residential_code"
BUILDING = "building_code"
CODES = (RESIDENTIAL, BUILDING)
STORIES_AT_MOST = "stories_at_most"       # the check's value: the greatest of Ithaca's stories readings (check.py)

# The interior description's `building` block (docs/interior/interior_description_format.md), each with its kind
FACTS = {
    "stories_above_grade_plane": "count",     # RCNYS R202 STORY ABOVE GRADE PLANE, the architect's count
    "separate_means_of_egress": "yes_no",     # every dwelling unit has a separate means of egress (R101.2 item 2)
    "townhouse_units": "yes_no",              # every unit is an R202 TOWNHOUSE UNIT (foundation to roof, two open sides)
    "care_facility": "yes_no",                # people other than the household receive care or day care here
    "follows_building_code": "yes_no",        # the architect applies the BCNYS (R101.2 exception)
    "occupancy_groups": "groups",             # BCNYS Chapter 3 groups, as the architect classifies the building
    "sprinkler_system": "sprinkler",          # none, nfpa_13 (903.3.1.1), nfpa_13r (903.3.1.2), nfpa_13d (903.3.1.3)
    "egress_balcony_increase_taken": "yes_no",
    "building_has_atrium": "yes_no",
    "assembly_fixed_seating": "yes_no",       # rooms used for assembly with fixed seating (Table 1006.2.1 note c);
                                              # also true where a room states assembly_fixed_seats (building_measures)
    "r2_sleeping_units": "yes_no",            # Group R-2 of sleeping units, not dwelling units (Table 1006.3.4(1) note b)
    "emergency_escape_openings_1031": "yes_no",   # emergency escape and rescue openings per 1031 (Table 1006.3.4 note a)
    "special_egress_spaces": "yes_no",        # a space with its own exits or travel limit (1006.2.2, Table 1017.2 note a)
    "merchandise_pads": "yes_no",             # Group M merchandise pads (1018.4: their own common path)
    "occupied_outdoor_areas": "yes_no",       # outdoor areas the occupants use (1004.7)
    "occupant_load_increased": "yes_no",      # the design takes 1004.5.1's increased occupant load (up to 1 per 7 sq ft)
    # the building has a mezzanine (505.2: an intermediate level within a story): its occupants add to the room below
    # (1004.2.2), so only where it states none is a story's floor area / 5 the most its spaces can hold (occupant_load)
    "mezzanines": "yes_no",
    # an area whose load Table 1004.5 counts by seats, lanes or actual load, not floor area (fixed seats in any use,
    # bowling lanes, concentrated business use, a mall)
    "loads_not_by_area": "yes_no",
    # section group 4 (corridors): another level's occupants reach a corridor (an unenclosed stairway or ramp, a
    # mezzanine, stairs converging or discharging into one: 1004.2.2, 1004.2.3, 1005.6), so the story's load doesn't
    # bound the corridor's; and the building is (or holds) an ambulatory care facility (Section 422's flags, Table
    # 1020.2's Group B corridor rating, Table 1020.3's 72 in)
    "other_level_egress_into_corridors": "yes_no",
    "ambulatory_care_facility": "yes_no",
    # section group 4b: the building has corridors within a dwelling or sleeping unit (1020.2 exception 2; Table
    # 1020.3's 36 in within a dwelling unit)
    "corridors_within_dwelling_units": "yes_no",
    # section group 5a: an emergency voice/alarm communication system per 907.5.2.2 (1005.3.1 and 1005.3.2's
    # exception 1: the smaller capacity factors, with a sprinkler system per 903.3.1.1 or 903.3.1.2)
    "emergency_voice_alarm_system": "yes_no",
    # Chapter 4 part b: the building is a high-rise (202: an occupied floor or occupiable roof more than 75 ft above the
    # lowest level of fire department vehicle access) or more than 420 ft in building height (403.2.2, 403.5.2); and it
    # has a floor level used for human occupancy more than 30 ft below the lowest level of exit discharge (405.1)
    "high_rise_building": "yes_no",
    "underground_building": "yes_no",
    # 903.3.1.2 items 2 and 3: the Group R occupancy's heights against the lowest level of fire department vehicle
    # access (Group R-2's roof assembly under 45 ft above it, another Group R's highest story's floor 30 ft or less
    # above it; the lowest story's floor 30 ft or less below it), which the model can't show: the architect's
    # statement, without which a stated NFPA 13R system isn't known to count (building_measures)
    "nfpa_13r_heights_within": "yes_no",
    # BCNYS 1028.2 exceptions 1.2 and 2.1: the level of exit discharge separated from the areas below by construction
    # of the interior exit stairway's fire-resistance rating; 2.3: the vestibule a stair discharges through separated
    # from the rest of that level by a fire partition (708). Construction the architect provides: read where a stair
    # discharges through the level (model_measurement routes/discharge_level.py), asked only where it would change a row
    "discharge_level_separated_below": "yes_no",
    "discharge_vestibule_fire_partition": "yes_no",
    # Chapter 4 part f: the building has a stage, a platform or a technical production area (202; 410.5, and Table
    # 1006.2.1's 125 ft rows held to 410.5.3.3's 100 ft common path); and it is or holds an aircraft-related occupancy
    # (Section 412: an airport traffic control tower, an aircraft hangar, an aircraft paint hangar, an aircraft
    # manufacturing facility, a heliport or helistop; 412.4.2's two means of egress from a residential hangar); and
    # it has a service corridor (202: a fully enclosed passage for transporting HPM and purposes other than required
    # means of egress; 415.11.3.3's 75 ft, 4 ft dead ends and two exits, 415.11.3.4's width in Group H-5)
    "stages_or_platforms": "yes_no",
    "aircraft_related_occupancy": "yes_no",
    "service_corridors": "yes_no",
    # section group 9h: a room or space used for assembly purposes, whatever the building's group (303.1.1 and 303.1.2
    # put small assembly rooms in Group B or the main occupancy, so the group alone doesn't settle it): Section 1030's
    # flags show where it is true or not stated. True also from a room's Table 1004.5 Assembly function
    # (assembly_spaces_from_rooms); false only as stated (a model may hold only some floors)
    "assembly_spaces": "yes_no",
    # the building facts' marks, PR B (docs/decisions/2026-11-28_revit_marks_building_facts.md): a manual fire alarm
    # system activating occupant notification per 907.5, throughout the building (907.2.1 to 907.2.10.1's systems)
    "manual_fire_alarm_system": "yes_no",
    # the building facts' marks, PR C: every interior exit stairway and ramp a smokeproof enclosure per 909.20 and
    # 1023.12 (true), or none (false), or some but not all ("some": the mark's Some, stated, so never asked again, and
    # worked into no measure, so every rule reading it needs review). A stated fact, never the model's rooms
    "smokeproof_enclosures": "smokeproof",
    # the building's standpipe system by its NFPA 14 class (905.3.1: Class III, Class I where its exceptions allow;
    # 905.4's Class I hose connections; 905.3.7 and 905.4.2 bind any system provided)
    "standpipe_system": "standpipe",
    # the where-provided features (docs/decisions/2026-12-01_where_provided_features.md): each is something the
    # building may not have at all, whose Building Code rules apply only where it has it. True: it has one (its rules
    # stay a person's check); false: it has none, and only the rules whose law applies solely where it exists are set
    # aside (not applicable, resting on the statement: never a pass); blank: not stated. Where the model shows one
    # (FEATURE_SHOWN), a stated false is a clash: not read, its rows need review naming it (building_measures)
    "fire_rated_glazing": "yes_no",           # a fire window, or any glass in a fire door, its sidelights or transom (716)
    "special_fire_protectives": "yes_no",     # fire shutters, curtains, rolling or sliding fire doors, oversized ones
    "smoke_barriers": "yes_no",               # 709
    "smoke_partitions": "yes_no",             # 710
    "elevators": "yes_no",                    # an elevator, escalator, moving walk or platform lift
    "areas_of_refuge": "yes_no",              # an area of refuge or an exterior area for assisted rescue (1009.6, 1009.7)
    "shafts_or_floor_openings": "yes_no",     # a shaft or another opening through a floor, but the exit stair enclosures
    "exit_passageways": "yes_no",             # 1024
    "horizontal_exits": "yes_no",             # 1026
    "egress_balconies": "yes_no",             # 1021
    "exterior_exit_stairways": "yes_no",      # exterior exit stairways or ramps (1027)
    "smoke_control_system": "yes_no",         # a smoke control system, a pressurized stair, vestibule or hoistway (909)
    "special_rooms_or_uses": "yes_no",        # one checklist: SPECIAL_ROOMS_OR_USES
    "special_interior_finishes": "yes_no",    # one checklist: SPECIAL_FINISHES
    "special_door_hardware": "yes_no",        # one checklist: SPECIAL_DOOR_HARDWARE
    "alternative_systems": "yes_no",          # one checklist: ALTERNATIVE_SYSTEMS
    "accessory_occupancies": "yes_no",        # 508.2
    # Chapters 5 and 6 (docs/decisions/2026-12-15_ny_building_chapters_5_6.md, B2): the building's type of construction
    # as 602 classifies it (CONSTRUCTION_TYPES), the architect's statement, never worked out from the model; optional:
    # left blank, only the rules that read it need review, and it never decides which book governs (NOT_FOR_DECIDING);
    # a building of more than one type (fire walls, 503.1 and 706.1; 510.2) is CONSTRUCTION_MIXED, so every rule that
    # reads the type is a person's check, never one type's limits for the whole building (B3)
    "construction_type": "construction_type",
    # B3: the building uses an exception Chapters 4 and 5 give beyond the height, story and area tables (note a: 503.1.1,
    # 406.5.4.1's open garages, 402's malls, 412.2.1.1's towers, 426.1.1's grain elevators, note i's greenhouse and Appendix C's farm buildings, 507's unlimited areas, Section 510): Yes or blank, a row over the tables needs
    # review; No lets it fail
    "special_height_area_provisions": "yes_no",
    # B3 part 2: 202 AREA, BUILDING counts areas with no surrounding walls under the roof or floor above (a canopy, a
    # covered porch, balconies under the floor above), which the measured story area (within the exterior walls)
    # leaves out: Yes or blank, a story within Table 506.2's area needs review; No lets the measured area pass
    "unwalled_covered_areas": "yes_no",
    # work on an existing building (an alteration, a change of use, an addition), which the 2025 Existing Building Code
    # of New York State governs (19 NYCRR Part 1227), and the compliance method the applicant selects (its 301.3):
    # design_checker/existing_work.py says what the Building Code's answers mean then
    # (docs/decisions/2026-11-29_ny_existing_building_code.md, part b)
    "existing_building_work": "yes_no",
    "existing_building_method": "method",
    # what the work is, for the Existing Building Code's chapters (part c2): the alteration level the work is
    # classified (602 to 604: level_1, level_2, level_3), whether it is or holds a change of occupancy (605), and
    # whether its work area includes exits or corridors more than one tenant shares (804.1)
    "alteration_level": "level",
    "change_of_occupancy": "yes_no",
    "shared_exits_or_corridors": "yes_no",
    # window replacement (docs/decisions/2026-12-01_window_replacement.md): the house is, or the work makes it, an R202
    # bed and breakfast dwelling (Appendix BO's Section BO108). A classification (what the house is), never a provided
    # fact: it decides whether BO108.4 reaches the house's escape openings and never meets a requirement, so no pass
    # resting on it is "met as stated" (docs/decisions/2026-11-30_met_as_stated.md); read by the house guard
    # (design_checker/existing_work.py), and by which code governs for the bed_and_breakfast_inn use alone (decide:
    # Yes, R101.2 item 4's dwelling; No, the Building Code; blank, asked), never for any other use
    "bed_and_breakfast": "yes_no",
    # part d2: the building's occupancy groups before a change of occupancy (every group it had, the parts not changing
    # included), beside occupancy_groups after it: Table 1011.5's hazard categories say which way the change goes
    # (design_checker/change_of_occupancy.py), and so what Chapter 10 makes the Building Code's means of egress rows
    "previous_occupancy_groups": "groups",
    # the lot facts a host had but couldn't send (the Revit add-in's Check now anyway: a count under its least), so
    # the decision reads each as stated and unread, never as not stated (review round 5)
    "facts_not_sent": "names",
    # the architect's confirmation that the stated occupancy groups stand though other stated facts disagree with them
    # (GOD-264: Revit's Gordium: Groups confirmed as stated, the stamp the Setup form writes on "Check as stated"):
    # read by decide alone, and only where it matches what disagrees exactly (confirmed); any other value is no
    # confirmation, never an error (the hold it would lift stays)
    "groups_confirmed": "stamp",
}
GROUPS = ("A-1", "A-2", "A-3", "A-4", "A-5", "B", "E", "F-1", "F-2", "H-1", "H-2", "H-3", "H-4", "H-5", "I-1",
          "I-2", "I-3", "I-4", "M", "R-1", "R-2", "R-3", "R-4", "S-1", "S-2", "U")
SPRINKLERS = ("none", "nfpa_13", "nfpa_13r", "nfpa_13d")
STANDPIPES = ("none", "class_i", "class_ii", "class_iii")
# smokeproof_enclosures: all (true), none (false), or some but not all (stated, worked into no measure)
SOME_SMOKEPROOF = "some"
# BCNYS 602.2 to 602.5 and Table 601's columns: Types IA and IB, IIA and IIB, IIIA and IIIB, IV-A, IV-B, IV-C and
# IV-HT (602.4.1 to 602.4.4), VA and VB, written as the book writes them (202 CONSTRUCTION TYPES sends to 602)
CONSTRUCTION_TYPES = ("IA", "IB", "IIA", "IIB", "IIIA", "IIIB", "IV-A", "IV-B", "IV-C", "IV-HT", "VA", "VB")
CONSTRUCTION_MIXED = "mixed"      # more than one type (503.1's portions separated by fire walls): each rule's own review
CONSTRUCTION_ANSWERS = CONSTRUCTION_TYPES + (CONSTRUCTION_MIXED,)
METHODS = ("prescriptive", "work_area", "performance")   # the Existing Building Code's 301.3.1 to 301.3.3
# facts that say what the work is (a new building or work on an existing one, design_checker/existing_work.py), never
# which book governs: decide leaves them out, so one that can't be read is said by the guard's own line, never "can't
# tell which code covers this building" on every project, a house's too (review round 1 of part b); bed_and_breakfast
# is read for the bed_and_breakfast_inn use alone (stated_yes_no), never left among the facts every project decides on
NOT_FOR_DECIDING = ("existing_building_work", "existing_building_method", "alteration_level", "change_of_occupancy",
                    "shared_exits_or_corridors", "bed_and_breakfast", "previous_occupancy_groups",
                    # the where-provided features never decide the book either: one that can't be read is said on the
                    # rows it would set aside (building_measures' FEATURE_UNREAD), never "can't tell which code"
                    "fire_rated_glazing", "special_fire_protectives", "smoke_barriers", "smoke_partitions", "elevators",
                    "areas_of_refuge", "shafts_or_floor_openings", "exit_passageways", "horizontal_exits",
                    "egress_balconies", "exterior_exit_stairways", "smoke_control_system", "special_rooms_or_uses",
                    "special_interior_finishes", "special_door_hardware", "alternative_systems", "accessory_occupancies",
                    # the type of construction limits the building, never says which book covers it (B2)
                    "construction_type", "special_height_area_provisions", "unwalled_covered_areas",
                    # the groups' confirmation (GOD-264): decide reads it itself, against what disagrees (confirmed)
                    "groups_confirmed")
LEVELS = ("level_1", "level_2", "level_3")              # the Existing Building Code's 602 to 604
MIXED = "mixed"                     # occupancy_group's value for a building of two or more groups
# facts whose blank the architect is told to give as an answer (the Revit marks' words: a standpipe system in part of
# the building or of two classes, a manual fire alarm system in part of it): a rule waiting on one is never asked it
# again as "not stated" (egress._waiting_facts, review round 2). Not the smokeproof enclosures: their Some is sent as
# itself (SOME_SMOKEPROOF: stated, so never asked again), so a blank one is unanswered and is asked where an answer
# settles a row (the building checklist's line; GOD-11's eval of 2026-12-15: 909.20's and 1023.12.1-2's sixteen rows
# waited on it and smoke control as a person's check)
BLANK_IS_AN_ANSWER = ("standpipe_system", "manual_fire_alarm_system")

RCNYS = "2025 Residential Code of New York State"
BCNYS = "2025 Building Code of New York State"
TITLES = {RESIDENTIAL: RCNYS, BUILDING: BCNYS}
# Each section the decision stands on: its book, the PDF page and the book's exact words (copies in the code cache:
# the RCNYS's sources.yaml entry, sha256 36490d8c..., and the BCNYS's, 729d2db7...; test_code_scope.py reads each
# quote again from the PDF where the cache has it)
CITES = {
    "R101.2": (RCNYS, 24, "provided that such building or structure is not more than three stories above grade plane "
               "in height with a separate means of egress"),
    "R101.2 item 1": (RCNYS, 24, "1. Detached one-family dwellings."),
    "R101.2 item 2": (RCNYS, 24, "2. Detached two-family dwellings in which each dwelling unit has a separate means "
                      "of egress."),
    "R101.2 item 3": (RCNYS, 24, "3. Townhouses."),
    "R101.2 item 4": (RCNYS, 24, "4. Bed and breakfast dwellings."),
    "R101.2 item 5": (RCNYS, 24, "5. Live/work units located in townhouses and complying with the requirements of "
                      "Section 508.5 of the Building Code of New York State."),
    "R101.2 item 6": (RCNYS, 24, "6. Owner-occupied lodging houses that have five or fewer guestrooms and are "
                      "provided with an automatic sprinkler system complying with Section P2904 of this code."),
    "R101.2 exception": (RCNYS, 24, "Application of the provisions of the Building Code of New York State to the "
                         "construction, alteration, movement, enlargement, replacement, repair, equipment, use and "
                         "occupancy, location, removal and demolition of the buildings and structures listed in Section "
                         "R101.2 is permitted, provided that all applicable provisions of the Building Code of New York "
                         "State are applied."),
    "R202 DWELLING": (RCNYS, 40, "Any building that contains one or two dwelling units"),
    "R202 STORY ABOVE GRADE PLANE": (RCNYS, 52, "Any story having its finished floor surface entirely above grade "
                                     "plane, or in which the finished surface of the floor next above is either of the "
                                     "following:"),
    "R202 TOWNHOUSE": (RCNYS, 53, "A building that contains three or more attached townhouse units."),
    "R202 TOWNHOUSE UNIT": (RCNYS, 53, "A single-family dwelling unit in a townhouse that extends from foundation to "
                            "roof, that has a yard or public way on not less than two sides, and has a separate means "
                            "of egress."),
    "R202 BED AND BREAKFAST DWELLING": (RCNYS, 36, "An owner-occupied residence resulting from a conversion of a "
                                        "one-family dwelling, used for providing overnight accommodations and a morning "
                                        "meal to not more than ten transient lodgers, and containing not more than five "
                                        "bedrooms for such lodgers."),
    "R316.3": (RCNYS, 98, "A habitable attic shall be considered a story above grade plane."),
    "101.2": (BCNYS, 22, "The provisions of this code shall apply to the construction, alteration, relocation, "
              "enlargement, replacement, repair, equipment, use and occupancy, location, maintenance, removal and "
              "demolition of every building or structure"),
    "101.2 exception 1": (BCNYS, 22, "Application of the provisions of the Residential Code of New York State to"),
    # the underground building mark's quote, the line-break hyphen of "occu- pancy" joined (marks PR, review round 1)
    "405.1": (BCNYS, 92, "The provisions of Sections 405.2 through 405.9 apply to building spaces having a floor level "
              "used for human occupancy more than 30 feet (9144 mm) below the finished floor of the lowest level of "
              "exit discharge."),
    "202 LIVE/WORK UNIT": (BCNYS, 52,"A dwelling unit or sleeping unit in which a significant portion of the space "
                           "includes a nonresidential use that is operated by the tenant."),
    "308.2.4": (BCNYS, 78, "A facility with five or fewer persons receiving custodial care shall be classified as Group "
                "R-3 or shall comply with the Residential Code of New York State provided an automatic sprinkler "
                "system is installed"),
    "310.3": (BCNYS, 80, "Residential Group R-2 occupancies containing sleeping units or more than two dwelling units "
              "where the occupants are primarily permanent in nature"),
    "310.4": (BCNYS, 80, "Buildings that do not contain more than two dwelling units"),
    "310.4.1": (BCNYS, 80, "Care facilities for five or fewer persons receiving care that are within a single-family "
                "dwelling are permitted to comply with the Residential Code of New York State provided an automatic "
                "sprinkler system is installed"),
    "202 TOWNHOUSE": (BCNYS, 65, "A building that contains three or more attached townhouse units."),
    "508.5.2": (BCNYS, 149, "Live/work units shall be classified as a Group R-2 occupancy."),
    "310.4.2": (BCNYS, 80, "Owner-occupied lodging houses with five or fewer guest rooms shall be constructed in "
                "accordance with this code or the Residential Code of New York State"),
}
# the marks the architect answers with on Project Information (apps/revit_addin: Marks.cs; every one is a mark there,
# test_code_scope.py), named in each `ask`; Rhino asks the same facts in its start box and rows
# the building height's bounds from the model (model_measurement/building_height.py, check.py _with_height_bounds):
# {"measures", "not_measured", "more"}, beside the measures themselves in the values egress reads; read by no formula
HEIGHT_BOUNDS = "_height_bounds"

MARK = {"stories_above_grade_plane": "Gordium: Stories above grade plane", "stories": "Gordium: Stories",
        "separate_means_of_egress": "Gordium: Separate means of egress", "townhouse_units": "Gordium: Townhouse units",
        "follows_building_code": "Gordium: Follows the Building Code", "occupancy_groups": "Gordium: Occupancy groups",
        "use": "Gordium: Use", "attached_units_in_building": "Gordium: Units in the attached building",
        "dwelling_units": "Gordium: Dwelling units", "care_facility": "Gordium: Care facility",
        "home_occupation": "Gordium: Home occupation", "rooms_let_for_profit": "Gordium: Rooms let for profit",
        "accessory_dwelling_unit": "Gordium: Accessory dwelling unit", "adu_detached": "Gordium: ADU detached",
        "adus_on_parcel": "Gordium: ADUs on parcel", "sprinkler_system": "Gordium: Sprinkler system",
        # what the Building Code's Chapter 10 rules read of the whole building (Revit: each a Yes/No on Project Information)
        "assembly_fixed_seating": "Gordium: Fixed assembly seating", "special_egress_spaces": "Gordium: Special egress spaces",
        "merchandise_pads": "Gordium: Merchandise pads", "egress_balcony_increase_taken": "Gordium: Egress balcony increase",
        "building_has_atrium": "Gordium: Atrium",
        # group 2's: which Table 1006.3.4 a Group R-2 story reads, and its 1031 escape openings
        "r2_sleeping_units": "Gordium: R-2 sleeping units", "emergency_escape_openings_1031": "Gordium: 1031 escape openings",
        # group 3's: outdoor areas the occupants use (1004.7), and 1004.5.1's increased occupant load
        "occupied_outdoor_areas": "Gordium: Occupied outdoor areas", "occupant_load_increased": "Gordium: Occupant load increased",
        # groups 4 and 5's: corridors (1020) and egress capacity (1005.3)
        "other_level_egress_into_corridors": "Gordium: Other levels reach corridors",
        "ambulatory_care_facility": "Gordium: Ambulatory care facility",
        "corridors_within_dwelling_units": "Gordium: Corridors within dwelling units",
        "emergency_voice_alarm_system": "Gordium: Emergency voice/alarm system",
        # the occupant loads' ceiling (occupant_load._bounds): a mezzanine's occupants add to the room below
        "mezzanines": "Gordium: Mezzanines", "loads_not_by_area": "Gordium: Loads not by area",
        # Chapter 4 part b's: a high-rise (202, or over 420 ft in building height) and an underground building (405.1)
        "high_rise_building": "Gordium: High-rise building", "underground_building": "Gordium: Underground building",
        # Chapter 4 part f's (410.5 stages, Section 412, 415.11.3 service corridors) and section group 9h's (1030.1)
        "stages_or_platforms": "Gordium: Stages or platforms",
        "aircraft_related_occupancy": "Gordium: Aircraft-related occupancy",
        "service_corridors": "Gordium: Service corridors", "assembly_spaces": "Gordium: Assembly spaces",
        # the building facts' marks, PR B: Chapter 9's fire alarm system (907.2)
        "manual_fire_alarm_system": "Gordium: Manual fire alarm system",
        # the building facts' marks, PR C: 909.20 and 1023.12's smokeproof enclosures
        "smokeproof_enclosures": "Gordium: Smokeproof enclosures",
        "standpipe_system": "Gordium: Standpipe system",
        # the where-provided features (WHERE_PROVIDED)
        "fire_rated_glazing": "Gordium: Fire-rated glazing",
        "special_fire_protectives": "Gordium: Fire shutters or special fire doors",
        "smoke_barriers": "Gordium: Smoke barriers", "smoke_partitions": "Gordium: Smoke partitions",
        "elevators": "Gordium: Elevators or lifts", "areas_of_refuge": "Gordium: Areas of refuge",
        "shafts_or_floor_openings": "Gordium: Shafts or floor openings", "exit_passageways": "Gordium: Exit passageways",
        "horizontal_exits": "Gordium: Horizontal exits", "egress_balconies": "Gordium: Egress balconies",
        "exterior_exit_stairways": "Gordium: Exterior exit stairways",
        "smoke_control_system": "Gordium: Smoke control or pressurization",
        "special_rooms_or_uses": "Gordium: Special rooms or uses",
        "special_interior_finishes": "Gordium: Special interior finishes",
        "special_door_hardware": "Gordium: Special door hardware",
        "alternative_systems": "Gordium: Alternative systems or exit signs",
        "accessory_occupancies": "Gordium: Accessory occupancies",
        # the groups' confirmation (GOD-264): the stamp the Setup form writes, never typed
        "groups_confirmed": "Gordium: Groups confirmed as stated",
        # Chapters 5 and 6's (B2): the type of construction (602)
        "construction_type": "Gordium: Construction type",
        "special_height_area_provisions": "Gordium: Special height and area provisions",
        "unwalled_covered_areas": "Gordium: Covered areas without walls",
        # 903.3.1.2 items 2 and 3: an NFPA 13R system's heights (building_measures)
        "nfpa_13r_heights_within": "Gordium: 13R heights within limits",
        "discharge_level_separated_below": "Gordium: Discharge level separated from below",
        "discharge_vestibule_fire_partition": "Gordium: Discharge vestibule fire partition",
        # work on an existing building (the Existing Building Code: design_checker/existing_work.py)
        "existing_building_work": "Gordium: Project work", "existing_building_method": "Gordium: Existing building method",
        "alteration_level": "Gordium: Alteration level", "change_of_occupancy": "Gordium: Change of occupancy",
        "shared_exits_or_corridors": "Gordium: Shared exits or corridors",
        # window replacement: whether the house is a bed and breakfast dwelling (Appendix BO's BO108)
        "bed_and_breakfast": "Gordium: Bed and breakfast",
        "previous_occupancy_groups": "Gordium: Previous occupancy groups",
        # Ithaca's lot fact (facts.conversion): a stated bed and breakfast dwelling beside "no conversion" asks it
        "conversion": "Gordium: Conversion"}
# "Met (as you stated)" quotes what the architect stated (docs/decisions/2026-11-30_met_as_stated.md): each fact a
# met_when may read (its measure's `stated: true`), as the architect gave it, in the mark's own words. A building
# measure worked out from a fact is said as that fact (sprinklered_903_3_1_1 true: Sprinkler system = NFPA 13)
STATED_WORDS = {
    "manual_fire_alarm_system": {True: "Yes", False: "No"},
    "emergency_voice_alarm_system": {True: "Yes", False: "No"},
    "smokeproof_enclosures": {True: "All", False: "None"},       # Revit's SmokeproofWords: All / None (Some: no measure)
    "sprinklered_903_3_1_1": {True: "NFPA 13"},                  # only ever true from sprinkler_system nfpa_13
    "sprinklered_903_3_1_2": {True: "NFPA 13R"},                 # true only from nfpa_13r, its limits stated within
    "sprinklered_903_3_1_3": {True: "NFPA 13D"},
    "standpipe_class_i": {True: "Class I"},                      # Revit's StandpipeWords
    "standpipe_class_iii": {True: "Class III"},
}


def _stated_fact(name: str) -> str:
    """The fact the architect states for a measure: its own name, or the fact it is worked out from (DERIVED)."""
    return DERIVED[name][0] if name in DERIVED else name


def stated_words(names, values: dict) -> list[str]:
    """What the architect stated for these measures, in the marks' words ("Manual fire alarm system = Yes"), in the
    marks' order, each fact once; a measure with no value, or a value with no words, is left out (the caller never
    shows a met result without its statement)."""
    out = {}
    for n in sorted(names, key=lambda n: list(MARK).index(_stated_fact(n)) if _stated_fact(n) in MARK else len(MARK)):
        fact, value = _stated_fact(n), values.get(n)
        if fact not in MARK or value is None:
            continue
        if n == "occupancy_group":
            word = "two or more groups" if value == MIXED else value if isinstance(value, str) else None
        else:
            word = (STATED_WORDS.get(n) or {}).get(value) if isinstance(value, bool) else None
        if word is not None:
            out.setdefault(fact, f"{MARK[fact].removeprefix('Gordium: ')} = {word}")
    if "sprinklered_903_3_1_2" in names and values.get("sprinklered_903_3_1_2") is True:
        # an NFPA 13R system counts only within 903.3.1.2's limits, as stated: those statements are quoted too
        stories, within = values.get("stories_above_grade_plane"), values.get("nfpa_13r_heights_within")
        if type(stories) in (int, float):
            out.setdefault("stories_above_grade_plane", f"{MARK['stories_above_grade_plane'].removeprefix('Gordium: ')} = "
                                                        f"{int(stories) if stories == int(stories) else stories}")
        if within is True:
            out.setdefault("nfpa_13r_heights_within", f"{MARK['nfpa_13r_heights_within'].removeprefix('Gordium: ')} = Yes")
    return list(out.values())


def _stated_measures() -> frozenset:
    """The measures the architect states and Gordium never measures nor works out from the model (`stated: true` in
    measures.yaml or the Building Code's proposed measures): what a part's pass may rest on alone to be met as stated
    (each_part._met). The same list the rule format reads (rulebook.Context.stated; a test keeps them one)."""
    from rule_format.rulebook import PROPOSED_MEASURES, REPO, STATED_MEASURES, load
    records = load(REPO / "regulations/jurisdictions/new_york/new_york_state_building/5_building_code_rules" /
                   PROPOSED_MEASURES) or {}
    return frozenset(STATED_MEASURES) | frozenset(n for n, m in records.items() if isinstance(m, dict)
                                                  and m.get("stated") is True)


def _provided_measures() -> frozenset:
    """The stated facts that say what the building has (`fact: provided`: a system, a feature, a rating), the only
    ones that can make a pass met as stated; the others are classifications (its groups), which decide whether a rule
    reaches the building and never meet it (the coordinator's decision, 2026-11-30)."""
    from rule_format.rulebook import PROPOSED_MEASURES, PROVIDED_MEASURES, REPO, load
    records = load(REPO / "regulations/jurisdictions/new_york/new_york_state_building/5_building_code_rules" /
                   PROPOSED_MEASURES) or {}
    return frozenset(PROVIDED_MEASURES) | frozenset(n for n, m in records.items() if isinstance(m, dict)
                                                    and m.get("stated") is True and m.get("fact") == "provided")


STATED = _stated_measures()
PROVIDED = _provided_measures()


# Gordium's reading for a house where these aren't stated (strong common practice, shown as a reading to confirm:
# docs/decisions/2026-11-22_which_ny_code.md decision 2a): none, so the use's own dwelling decides. Each: the fact,
# what is assumed, and how the architect says otherwise
ASSUMED = (("care_facility", "no one outside the household receives care here"),
           ("home_occupation", "no home occupation"),
           ("rooms_let_for_profit", "no rooms let for profit"),
           ("accessory_dwelling_unit", "no accessory dwelling unit"),
           ("dwelling_units", "the use's own dwelling units on the lot"),
           ("adus_on_parcel", "one accessory dwelling unit on the parcel, the one stated"))
# the kinds of the lot facts the decision reads (a value of another kind is said, never used)
COUNTS = ("dwelling_units", "attached_units_in_building", "adus_on_parcel", "rooms_let_for_profit", "stories")
YES_NO = ("accessory_dwelling_unit", "adu_detached", "home_occupation")
# the check's value: the place's story count as the architect typed it, kept even where the place's count is an
# open question (check.py _with_stories_bound): "no stairs" beside two or more is refused (egress._stated_stories)
STORIES_TYPED = "stories_typed"
# where check.py found Ithaca's stories count read from the drawing with nothing drawn below the ground
STORIES_DRAWN = "stories_from_drawing"
# how that count came: "read" (counted from Gordium's floor blocks or a drawing that allows one count) or "typed"
# (the architect's Gordium: Stories, kept because it lies within what the drawing allows), for the words only
STORIES_HOW = "stories_how"
# the stated facts the measuring set aside because they contradict each other ({name: why}: measure.py
# _set_aside_conflicts), from check.py: a fact the decision reads that is set aside needs review, never "unstated"
SET_ASIDE = "facts_set_aside"
# the facts of the lot the decision reads (its use, units, ADU, uses beyond the dwelling, stories)
READS = ("use", "dwelling_units", "attached_units_in_building", "accessory_dwelling_unit", "adu_detached",
         "adus_on_parcel", "home_occupation", "rooms_let_for_profit", "stories", "care_facility")

# Ithaca's use words (4_term_definitions/uses.yaml) that name a dwelling R101.2 lists: its words, R101.2's item, units
HOUSES = {"one_family_detached": ("a detached one-family dwelling", "R101.2 item 1", 1),
          "one_family_detached_zero_lot_line": ("a detached one-family dwelling", "R101.2 item 1", 1),
          "two_family": ("a detached two-family dwelling", "R101.2 item 2", 2),
          # one of two one-family dwellings joined by a common wall: R202 DWELLING counts the units of the building
          # ("Any building that contains one or two dwelling units"), lot lines aside, so the pair is a two-family one
          "one_family_semi_detached": ("a two-family dwelling (two semi-detached units in one building)",
                                       "R101.2 item 2", 2)}
ATTACHED = "one_family_attached"                  # three to six units in a row (§325-3B): a townhouse if R202's
BED_AND_BREAKFAST = "bed_and_breakfast_inn"       # under the Residential Code only as R202's B&B dwelling
# a bed and breakfast stated an R202 bed and breakfast dwelling: R101.2 item 4, read as its other dwellings are (R202's:
# "resulting from a conversion of a one-family dwelling", so one dwelling unit), its stories and means of egress checked
BNB_DWELLING = ("an R202 bed and breakfast dwelling", "R101.2 item 4", 1)
# the uses people sleep in, each a Group R one (BCNYS 310: R-1 hotels, motels and transient boarding houses; R-2
# apartment houses, dormitories, fraternities and sororities; R-3 the dwellings R101.2 lists and lodging houses):
# stated beside occupancy groups holding no Group R, the two disagree (GOD-64), never a building of the groups alone
SLEEPING_USES = frozenset({*HOUSES, ATTACHED, BED_AND_BREAKFAST, "multiple_family", "fraternity_sorority_group_house",
                           "dormitory", "hotel_motel"})
ASK_BY_HAND = "review which code governs, then tick {mark} Yes if it is the Building Code"


def by_use(use) -> str | None:
    """The book that covers a building of this use whatever else is stated (BUILDING: a use none of R101.2's
    dwellings can be, 101.2 "every other building"), or None where the use alone can't tell (a dwelling R101.2 lists,
    or a bed and breakfast, which the decision reads further). decide's own test: a host's Setup form uses it (through
    the options answer, check.options) to ask for the facts the Building Code turns on before the first check."""
    return None if use in HOUSES or use in (ATTACHED, BED_AND_BREAKFAST) else BUILDING


@functools.lru_cache(maxsize=16)
def use_names(place=None) -> dict:
    """{use: its name} from a place's 4_term_definitions/uses.yaml, the place's own words ("Retail store or service
    commercial facility"); with no place, every place's, the first place listing a use naming it (places in their
    stable order), for a direct caller that names none."""
    from rule_format.place import places
    from rule_format.rulebook import load
    out = {}
    for folder in ([place] if place is not None else [p.folder for p in places()]):
        f = Path(folder) / "4_term_definitions/uses.yaml"
        if f.exists():
            for k, v in (load(f) or {}).items():
                if isinstance(v, dict):
                    out.setdefault(k, v.get("name") or k)
    return out


def use_words(use, names: dict | None = None) -> str:
    """A use in the place's own words (`names`: use_names of the place checked), never its key; one it doesn't
    name, quoted exactly as typed."""
    named = (use_names() if names is None else names).get(use) if isinstance(use, str) else None
    return named or value_words(use)


# the use as the architect chose it, for a line saying the facts disagree with it (the verdict lines name R101.2's
# dwelling instead, the law's term): its words and a note to go in the line's brackets
CHOSEN = {"one_family_detached": ("a one-family detached dwelling", ""),
          "one_family_detached_zero_lot_line": ("a one-family detached dwelling on a zero lot line", ""),
          "two_family": ("a two-family dwelling", ""),
          "one_family_semi_detached": ("a one-family semi-detached dwelling", "one of a pair"),
          ATTACHED: ("a one-family attached dwelling", "")}


def chosen_use_words(use: str, count: str, names: dict | None = None) -> str:
    """The use as the architect chose it, with what the line counts in its brackets: "a one-family semi-detached
    dwelling (one of a pair, 2 dwelling units in the building)"."""
    name, note = CHOSEN.get(use) or (use_words(use, names), "")
    return f"{name} ({note + ', ' if note else ''}{count})"


def fact_words(key: str) -> str:
    """A fact by the mark the architect answers it with (MARK), else in words: never its key."""
    return MARK.get(key) or str(key).replace("_", " ")


def value_words(v) -> str:
    """A value the architect stated that Gordium can't read, quoted exactly as stated (“R_3”, “three”: the
    architect's own characters, the one that made it unreadable included); a blank one "blank", a yes/no "Yes" or
    "No"; a list or a set of facts by its parts."""
    if v is None:
        return "blank"
    if isinstance(v, bool):
        return "Yes" if v else "No"
    if isinstance(v, str):
        return f"“{v}”"
    if isinstance(v, (list, tuple)):
        return "[" + ", ".join(value_words(x) for x in v) + "]"
    if isinstance(v, dict):
        return "{" + ", ".join(f"{fact_words(k)}: {value_words(x)}" for k, x in v.items()) + "}"
    if isinstance(v, int):
        return str(v)                         # every digit, as typed: -1234567, never -1.23457e+06
    if isinstance(v, float):
        if math.isnan(v):
            return "not a number"
        if math.isinf(v):
            return "infinity" if v > 0 else "minus infinity"
        return repr(v)                        # 2.0000001 and 2.0 as typed, never rounded to "2"
    return f"“{v}”"


def _given(building) -> tuple[dict, list[str]]:
    """The `building` block's facts of the right kind, and what is wrong with the rest, each said and never used: a
    block that isn't a mapping, a key that isn't one of FACTS (a misspelled fact is never read as "not stated"), a
    value of the wrong kind."""
    if building is None:
        return {}, []
    if not isinstance(building, dict):
        return {}, [f"the building block is {type(building).__name__}, not a mapping of facts, so none is read"]
    out, bad = {}, []
    for k, v in building.items():
        kind = FACTS.get(k)
        # a count of 0 is read: no story's floor above grade plane by R202 (GOD-7, Ben 2026-12-07), within R101.2's three
        ok = (kind == "count" and type(v) is int and v >= 0) or (kind == "yes_no" and type(v) is bool) or \
             (kind == "groups" and isinstance(v, list) and v and all(g in GROUPS for g in v)) or \
             (kind == "sprinkler" and v in SPRINKLERS) or (kind == "standpipe" and v in STANDPIPES) or \
             (kind == "smokeproof" and (type(v) is bool or v == SOME_SMOKEPROOF)) or \
             (kind == "construction_type" and v in CONSTRUCTION_ANSWERS) or \
             (kind == "method" and v in METHODS) or (kind == "level" and v in LEVELS) or \
             (kind == "names" and isinstance(v, list) and all(isinstance(x, str) for x in v)) or \
             kind == "stamp"          # any value: only one matching what disagrees confirms anything (confirmed)
        if kind is None:
            bad.append(f"the building block sends {value_words(k)}, which is no fact Gordium reads (it reads "
                       f"{', '.join(fact_words(f) for f in FACTS if f != 'facts_not_sent')})")   # each, marked or not
        elif ok:
            out[k] = v
        else:
            # named by the mark the architect corrects it on (review round 1: "the building's building has atrium is
            # 2"), else in words
            name = MARK.get(k) or f"the building's {k.replace('_', ' ')}"
            bad.append(f"{name} is {value_words(v)}, which Gordium can't read")
    return out, bad


# The where-provided features (docs/decisions/2026-12-01_where_provided_features.md): each a fact the architect states
# (a Yes/No mark), and what the building has none of where the answer is No, in the words a rule set aside says it. A
# No sets aside only the Building Code rules whose law applies solely where the feature exists (each rule's
# applies_when reads its fact); never a pass, and the rule's line says it rests on the statement (egress._flag_item)
WHERE_PROVIDED = {
    "fire_rated_glazing": "no fire window and no glass, rated or not, in a fire door, its sidelights or its transom",
    "special_fire_protectives": "no fire shutter, no fire protective curtain, no rolling or sliding fire door and no "
                                "oversized fire door",
    "smoke_barriers": "no smoke barrier",
    "smoke_partitions": "no smoke partition",
    "elevators": "no elevator, escalator, moving walk or platform lift",
    "areas_of_refuge": "no area of refuge and no exterior area for assisted rescue",
    "shafts_or_floor_openings": "no shaft and no other opening through a floor or roof (its interior exit stairways' "
                                "and ramps' enclosures aside)",
    "exit_passageways": "no exit passageway",
    "horizontal_exits": "no horizontal exit",
    "egress_balconies": "no egress balcony",
    "exterior_exit_stairways": "no exterior exit stairway or ramp",
    "smoke_control_system": "no smoke control system and no pressurized stairway, ramp, vestibule or elevator hoistway",
    "special_rooms_or_uses": "none of the special rooms or uses its mark lists",
    "special_interior_finishes": "none of the special interior finishes its mark lists",
    "special_door_hardware": "none of the special door hardware its mark lists",
    "alternative_systems": "none of the alternative systems or exit signs its mark lists",
    "accessory_occupancies": "no accessory occupancy",
}
# the "no ramps" tick (Revit's Gordium: This house has no ramps, has_none: ramp), reused for the Building Code's ramp
# rules (1012): its measure, the field that answers it, and the tick's own name
RAMPS = "building_has_ramps"
RAMPS_FIELD = "has_none: ramp"
# Revit's "has none" ticks on Project Information, each named this + what it has none of (Marks.cs NoneTickPrefix)
NONE_TICK_PREFIX = "Gordium: This house has no "
RAMPS_TICK = NONE_TICK_PREFIX + "ramps"


def none_tick_said(name: str) -> str:
    """A "has none" tick as words name it: in quotes, Revit's own name, exactly as Properties shows it (the architect
    finds it there), never "house" said of the building checked (GOD-164; model_measurement/building_words.py)."""
    return f'"{NONE_TICK_PREFIX}{name}"'


RAMPS_TICK_SAID = none_tick_said("ramps")
RAMPS_NONE = "no ramp"
# building_measures' {fact: what the model shows} for each where-provided fact stated No that the model contradicts:
# the No isn't read, and the rows it would set aside need review naming it (egress._flag_item)
FEATURE_CLASHES = "feature_clashes"
# the doors' exit kinds (docs/interior/interior_description_format.md, doors[].exit_kind) that show a feature
EXIT_KIND_SHOWS = {"exit_passageway": ("exit_passageways", "an exit passageway"),
                   "horizontal_exit": ("horizontal_exits", "a horizontal exit"),
                   "exterior_stair_or_ramp": ("exterior_exit_stairways", "an exterior exit stairway or ramp")}
# a door's hardware (doors[].hardware) that shows special door hardware: panic or fire exit hardware, an electric lock
HARDWARE_SHOWS = {"panic": "panic or fire exit hardware", "panic_electric": "panic hardware with an electric lock"}
# every word each mark takes (the format's): a value outside them can't be read, so it may show the feature
EXIT_KINDS_READ = ("exterior_at_discharge", "exit_enclosure", *EXIT_KIND_SHOWS)
HARDWARE_READ = ("latch", "none", *HARDWARE_SHOWS)
# the lot's own facts that show a where-provided feature (the check's values: Ithaca's use, its rooms let), each
# {fact: (test, words)}: a hotel, motel or bed-and-breakfast inn, or a house with rooms let, is a hotel, motel or
# lodging house (BCNYS 202; 907.2.11.8, one of the special rooms or uses) (review round 1)
LODGING_USES = ("hotel_motel", "bed_and_breakfast_inn")
# the lot's uses that may be one of the special rooms or uses (a parking garage's commercial vehicles or mechanical
# access, 903.2.10.1, 903.2.10.2; a restaurant's commercial kitchen hood, 903.2.11.5; college housing, 907.2.9.3;
# a motor vehicle use's commercial motor vehicles, 903.2.10.1): a stated No isn't read beside one, the twins of
# ROOM_FUNCTION_MAY_SHOW (review round 2). Each says what the use may be, after the use in the place's own words
# (Ithaca's "Motor vehicle sales and service", New York State's "Motor vehicle repair or service": review round 5)
SPECIAL_USE_MAY = {"parking_garage": "a parking garage", "restaurant_or_tavern": "a restaurant or tavern (its kitchen)",
                   "dormitory": "a dormitory (college housing?)", "fraternity_sorority_group_house": "a fraternity or "
                   "sorority house (college housing?)", "motor_vehicle_sales_and_service": "a motor vehicle use "
                   "(commercial vehicles?)"}
# the words every "can't be read" showing carries: such a row's card asks to fix the model; a showing that only may be
# the feature (a room's function, a lot's use) is a person's check (egress._feature_clashes)
UNREADABLE = "can't be read"
# the words every showing that only may be the feature carries (a room's function, a lot's use): a No beside it isn't
# taken, and a person checks whether it is (never "a contradiction to correct": the No may be right, review round 3)
MAY_BE = ", which may be one of "
# the words of a feature's own answer that can't be read (a mark holding "maybe"): the architect answers it again,
# Yes or No, and that settles its rows (never "fix the model", review of the CI fixes)
ANSWER_UNREAD = "which Gordium can't read: answer it Yes or No"
# what building_measures (and egress._law_values) records of a feature the description may show, though it can't be
# read, where the fact isn't stated: no answer to it would settle its rows, so it is never asked; its rows say why
FEATURE_UNREAD = "feature_unread"
# a room's Table 1004.5 function that may be one of the special rooms or uses (a commercial kitchen's hood, 903.2.11.5;
# a parking garage, 903.2.10.1 and 903.2.10.2): a stated No isn't read beside it (review round 1)
ROOM_FUNCTION_MAY_SHOW = {"commercial_kitchen": ("special_rooms_or_uses", "a commercial kitchen"),
                          "parking_garage": ("special_rooms_or_uses", "a parking garage")}
# the stated groups that are a special use (BCNYS 308.4: Group I-3 is a correctional or detention occupancy,
# 1010.2.15; 310.2: Group R-1 is a transient hotel, motel or boarding house, 907.2.11.8) (review round 1)
GROUPS_SHOW = {"I-3": "a correctional or detention occupancy (308.4)", "R-1": "a transient hotel, motel or boarding "
               "house (310.2)"}


def lot_shows(values: dict, place=None) -> dict:
    """{fact: (sure, words)} the check's own lot facts show (LODGING_USES and rooms let for profit, surely; the uses
    of SPECIAL_USE_MAY, maybe): never a "none". `place`: the checked place's folder, whose own names say the use (as
    Setup offered it: New York State's "Hotel or motel", never Ithaca's "Hotel, motel"); None, every place's."""
    values = values if isinstance(values, dict) else {}
    out = {}
    use = values.get("use")
    names = use_names(place) if place is not None else None
    if use in LODGING_USES:
        out["special_rooms_or_uses"] = (True, f"the building's stated use, {use_words(use, names)}, is a hotel, motel or "
                                              "lodging house (907.2.11.8)")
    let = values.get("rooms_let_for_profit")
    if type(let) is int and let >= 1:
        out.setdefault("special_rooms_or_uses", (True, f"{MARK['rooms_let_for_profit']} is {let}: a dwelling with rooms "
                                                       "let is a lodging house (BCNYS 202; 907.2.11.8)"))
    if isinstance(use, str) and use in SPECIAL_USE_MAY:
        out.setdefault("special_rooms_or_uses", (False, f"the building's stated use, {use_words(use, names)}, is "
                                                        f"{SPECIAL_USE_MAY[use]}{MAY_BE}"
                                                        f"the uses {MARK['special_rooms_or_uses']} lists"))
    return out
# what the model draws of a feature no mark states (`features_drawn`: in Revit, its Vertical Circulation elements and
# its Shaft Openings that aren't an exit stair's), by the description's key
FEATURES_DRAWN = "features_drawn"
DRAWN_SHOWS = {"elevator": ("elevators", "an elevator, escalator or lift"),
               "shaft": ("shafts_or_floor_openings", "a shaft opening")}


def _named(part: dict) -> str:
    return str(part.get("name") or part.get("id") or "unnamed")


def features_shown(interior) -> dict:
    """{fact: (sure, words)}: each where-provided feature the description shows the building has, and how. `sure`:
    the model shows it (a door marked an exit passageway's, a horizontal exit's or an exterior exit stair's; a door's
    hardware marked panic hardware; a corridor's walls marked smoke partitions; an elevator or a shaft opening drawn;
    a ramp drawn); else what would show it can't be read, so it may. Only what the description states: a model that
    shows none never says the building has none (it may hold only some floors)."""
    out = {}
    if not isinstance(interior, dict):
        return out

    def add(fact, sure, words):
        # a sure showing over a maybe; among maybes, one that can't be read (the model's to fix) over one that only
        # may be the feature (a person's check), whatever the order (review round 3)
        if fact not in out or (sure and not out[fact][0]) or (
                not sure and not out[fact][0] and UNREADABLE in words and UNREADABLE not in out[fact][1]):
            out[fact] = (sure, words)
    doors = interior.get("doors")
    if doors is not None and not isinstance(doors, list):      # doors that can't be read may be any of them
        doors = [{"name": "(the doors can't be read)", "exit_kind": [], "hardware": []}]
    elif doors is None:     # no door read at all (left out, or null: the measuring's "not read"): marks can't be seen
        for fact, what in EXIT_KIND_SHOWS.values():
            add(fact, False, f"the model sends no doors (they {UNREADABLE}), so one may be an exit into {what}")
        add("special_door_hardware", False, f"the model sends no doors (they {UNREADABLE}), so one may have panic "
                                            "hardware")
    for d in doors or []:
        if not isinstance(d, dict):
            d = {"name": "(a door that can't be read)", "exit_kind": [], "hardware": []}
        kind = d.get("exit_kind")
        if isinstance(kind, str) and kind in EXIT_KIND_SHOWS:
            fact, what = EXIT_KIND_SHOWS[kind]
            add(fact, True, f"door {_named(d)} is marked an exit into {what}")
        elif kind is not None and kind not in EXIT_KINDS_READ:   # a mark that can't be read may be any of them
            for fact, what in EXIT_KIND_SHOWS.values():
                add(fact, False, f"door {_named(d)}'s exit mark can't be read, so it may be an exit into {what}")
        hardware = d.get("hardware")
        if isinstance(hardware, str) and hardware in HARDWARE_SHOWS:
            add("special_door_hardware", True, f"door {_named(d)}'s hardware is marked {HARDWARE_SHOWS[hardware]}")
        elif hardware is not None and hardware not in HARDWARE_READ:
            add("special_door_hardware", False, f"door {_named(d)}'s hardware mark can't be read, so it may be panic "
                                                "hardware")
    rooms = interior.get("rooms")
    if rooms is not None and not isinstance(rooms, list):       # rooms that can't be read may be any of them
        rooms = ["(the rooms can't be read)"]
    unread_rooms = interior.get("rooms_not_read")
    why, whole = None, True
    from model_measurement.interior import _unknown_spaces, _unread_stories
    try:            # the enclosed areas with no room drawn, as the measuring reads them (None: then no room is read)
        spaces = _unknown_spaces(interior, [])
    except Exception:                                           # never a crash: none of them read
        spaces = None
    if unread_rooms or interior.get("rooms") is None:
        # no room read at all (the host says why, #393, or sends no rooms, or null: the measuring's "not read"):
        # what the room marks would show can't be seen, so a No resting on them (a corridor's smoke partition
        # walls, a room's function) isn't taken (train 6's review)
        if not unread_rooms:
            why = "the model sends no rooms"
        elif isinstance(unread_rooms, list):
            why = "; ".join(str(w) for w in unread_rooms)
        else:
            why = str(unread_rooms)
    elif not isinstance(interior.get("rooms"), list):           # the measuring reads none of them either
        why = "the rooms aren't sent as a list"
    elif spaces is None:
        # the enclosed areas with no room, or one of them, can't be read (the measuring: then no room is read at all)
        why = "the enclosed areas with no room drawn in them are sent in a form Gordium doesn't read"
    elif spaces:
        n = len(spaces)                                                                     # may be any room
        why, whole = f"{n} enclosed {'area has' if n == 1 else 'areas have'} no room drawn", False
    elif isinstance(rooms, list):
        # a story listed with no indoor room read (an outdoor deck alone is none; a level the architect states holds
        # no room, or is no story, isn't one): the measuring's own reading of it, never one of our own
        try:
            empty = [str(s.get("name")) for s in _unread_stories(interior)]
        except Exception:                                       # never a crash: the story's rooms may be any
            empty = ["a story Gordium can't place"]
        if empty:
            why, whole = f"no room is drawn on {', '.join(empty)}", False
    if why:
        rooms_words = f"{'the' if whole else 'some of the'} model's rooms {UNREADABLE} ({why})"
        add("smoke_partitions", False, f"{rooms_words}, so their walls may be smoke partitions")
        add("special_rooms_or_uses", False, f"{rooms_words}, so one may be one of the rooms "
                                            f"{MARK['special_rooms_or_uses']} lists")
    for r in rooms or []:
        if not isinstance(r, dict):
            add("smoke_partitions", False, "a room can't be read, so its walls may be smoke partitions")
            add("special_rooms_or_uses", False, f"a room can't be read, so it may be one of {MARK['special_rooms_or_uses']}'s")
            continue
        fn = function_of(r)                              # trimmed, lower case: as the measuring reads it
        if isinstance(fn, str) and fn in ROOM_FUNCTION_MAY_SHOW:
            fact, what = ROOM_FUNCTION_MAY_SHOW[fn]
            add(fact, False, f"room {_named(r)}'s function is {what}{MAY_BE}the uses {MARK[fact]} lists")
        elif any(key == "function" for key, _ in _unread_marks(r)):   # a word none of the list's: may be either
            add("special_rooms_or_uses", False, f"room {_named(r)}'s function {r['function']!r} {UNREADABLE} (none "
                                                f"of the listed functions), so it may be one of the uses "
                                                f"{MARK['special_rooms_or_uses']} lists")
        if isinstance(r, dict) and r.get("walls_smoke_partitions") is True:
            add("smoke_partitions", True, f"room {_named(r)}'s walls are marked smoke partitions")
        elif isinstance(r, dict) and r.get("walls_smoke_partitions") not in (None, False):
            add("smoke_partitions", False, f"room {_named(r)}'s smoke partition walls mark can't be read, so its walls "
                                           "may be smoke partitions")
    if FEATURES_DRAWN in interior:
        drawn = interior[FEATURES_DRAWN]
        for key, (fact, what) in DRAWN_SHOWS.items():
            got = drawn.get(key) if isinstance(drawn, dict) else drawn       # not a mapping: can't be read
            if isinstance(drawn, dict) and (got is None or got == []):
                continue
            if isinstance(drawn, dict) and isinstance(got, list) and all(isinstance(x, str) for x in got):
                shown = ", ".join(got[:3]) + (f" and {len(got) - 3} more" if len(got) > 3 else "")
                add(fact, True, f"the model draws {what} ({shown})")
            else:
                add(fact, False, f"what the model sends of the {key}s it draws can't be read, so it may draw {what}")
    ramps = interior.get("ramps")
    if isinstance(ramps, list) and ramps:
        add(RAMPS, True, f"the model draws {len(ramps)} ramp{'' if len(ramps) == 1 else 's'}")
    elif ramps is not None and not isinstance(ramps, list):
        add(RAMPS, False, "the model's ramps can't be read, so it may draw one")
    return out


def _ramps(interior, shown: dict) -> tuple:
    """(the ramp measure or None, the clash's words or None): false where the "no ramps" tick is taken (a has_none
    ramp claim, not a reading), true where the model draws a ramp and nothing is ticked; ticked beside a ramp the model
    draws (or ramps it sends that can't be read), the clash (has_none refuses the claim then too)."""
    if not isinstance(interior, dict):
        return None, None
    entries = interior.get("has_none")
    ticked = isinstance(entries, list) and any(isinstance(e, dict) and e.get("kind") == "ramp" for e in entries)
    sure, words = shown.get(RAMPS, (None, None))
    if ticked and words:
        return None, f"{words}, but {RAMPS_TICK_SAID} is ticked"
    if sure:
        return True, None
    if not ticked:
        return None, None
    from model_measurement.interior.has_none import read
    try:
        claims, _ = read(interior)
    except (TypeError, AttributeError, KeyError, ValueError):
        claims = {}
    claim = claims.get("ramp")
    if claim is not None and claim.get("reading") is False:
        return False, None
    return None, None


def _ramp_refused(interior: dict) -> str | None:
    """Why the measuring refuses the "no ramps" claim (has_none.not_taken), or None. Words only."""
    from model_measurement.interior.has_none import not_taken, short
    try:
        return short(not_taken(interior).get("ramp"))
    except (TypeError, AttributeError, KeyError, ValueError):
        return None


def building_measures(building: dict | None, interior=None) -> dict:
    """The BCNYS rulebook's building measures (its drafted/records/proposed_measures.yaml) the `building` block
    states: occupancy_group_i4, other_occupancy_present, occupancy_group (the one group, or "mixed") and whether a
    Group R, H or I-1 to I-3 occupancy is among them (903.2's) from the groups, the three sprinkler systems the limits
    name from the system, the stories above grade plane, and the stated yes/no facts. A fact not stated is left out
    (its rules need review).

    A stated NFPA 13R system is a 903.3.1.2 system (sprinklered_903_3_1_2 yes) only where 903.3.1.2 permits it and
    every one of its limits is known to hold (docs/decisions/2026-11-27_ny_building_chapter_9.md decision 4, revised
    2026-11-28: a limit not stated is unknown, never assumed met): a building stated Group R alone (one or more of R-1
    to R-4), its stated stories above grade plane four or fewer (item 1, the Group R occupancy's stories, here the
    building's), and its heights stated within items 2 and 3 (nfpa_13r_heights_within yes: Group R-2's roof assembly
    under 45 ft above the lowest level of fire department vehicle access, another Group R's highest story's floor 30
    ft or less above it, the lowest story's floor 30 ft or less below it). No where a limit is stated broken: more
    than four stories, the heights stated not within, a stated high-rise of Group R-2 alone (its roof is then more
    than 75 ft up), or groups stated with no Group R and no I-1 (903.2.6 exception 1's Condition 1 may take one);
    then no allowance counts the system and 903.2.8 fails it. Otherwise left out (not known): the groups not stated, a
    Group R beside another group (the portion's stories and heights aren't the building's), I-1, the stories or the
    heights not stated, a high-rise of another Group R (only an occupiable roof may be the high part), so every rule
    resting on it needs review and asks the fact (field_of). `interior`, the
    interior description, settles one more: assembly_spaces is true wherever a room states a Table 1004.5 Assembly
    function, whatever the block says, and a stated false is left out (not stated) where a room states a function that
    may be an assembly use (assembly_spaces_from_rooms); and assembly_fixed_seating is true wherever a room states Table
    1004.5's "Assembly with fixed seats" (review round 1 of section group 9h); stages_or_platforms and
    aircraft_related_occupancy are true wherever a room states Table 1004.5's "Stages and platforms" or "Aircraft
    hangars", and special_egress_spaces wherever one states its mall buildings (ROOM_SHOWS), whatever the block says;
    and care_facility is true wherever a room states a function of care (CARE_FUNCTIONS: Table 1004.5's day care,
    inpatient treatment, outpatient and institutional sleeping areas) or the day care use (CARE_USES), or the groups
    stated include one of care (CARE_GROUPS: I-1, I-2, R-4), whatever the block says."""
    facts, _ = _given(building)
    out = {m: worked(facts[fact]) for m, (fact, worked) in DERIVED.items() if fact in facts}
    if out.get("smokeproof_enclosures") == SOME_SMOKEPROOF:
        del out["smokeproof_enclosures"]     # some but not all: stated, no measure (its rules need review, never met)
    if out.get("work_area_method") is False and not method_rules_out_work_area(facts):
        del out["work_area_method"]          # a stated method that may not stand: the work area method not ruled out
    if out.get("sprinklered_903_3_1_2"):
        counted = nfpa_13r_counts(facts)
        if counted is None:
            del out["sprinklered_903_3_1_2"]
        else:
            out["sprinklered_903_3_1_2"] = counted
    seen = assembly_spaces_from_rooms(interior)
    functions = room_functions(interior)
    if FIXED_SEATS in functions:                    # the rooms show fixed seating: never a stated no over them
        out["assembly_fixed_seating"] = True
    for function, fact in ROOM_SHOWS.items():       # a stage or a hangar the rooms show: never a stated no over it
        if function in functions:
            out[fact] = True
    if rooms_show_care(interior) or \
            set(facts.get("occupancy_groups") or []) & set(CARE_GROUPS):
        out["care_facility"] = True                 # care the rooms show: never a stated no over it (round 2 of the audit's PR)
    if seen == ASSEMBLY_YES:
        out["assembly_spaces"] = True
    elif seen == ASSEMBLY_MAYBE and out.get("assembly_spaces") is False:
        del out["assembly_spaces"]
    odd = {key for _, key, _ in unread_marks(interior)}
    # a room whose function can't be read may be a room of care, an assembly room (seated or not), a stage, a hangar or
    # a mall; one whose use can't be read may be a day care: a stated No isn't read beside it (its rows need review)
    for fact in ((("care_facility", "assembly_spaces", "assembly_fixed_seating") + tuple(ROOM_SHOWS.values()))
                 if "function" in odd else ("care_facility",) if "use" in odd else ()):
        if out.get(fact) is False:
            del out[fact]
    out.update(hazard_measures(facts))
    # the where-provided features: a No the model contradicts isn't read (its rows need review, naming what the model
    # shows); one not stated that the model surely shows is a Yes (its rules stay a person's check, never asked)
    shown = dict(features_shown(interior))
    for group, what in GROUPS_SHOW.items():
        if group in (facts.get("occupancy_groups") or []):
            shown["special_rooms_or_uses"] = (True, f"{MARK['occupancy_groups']} states Group {group}, {what}")
    if facts.get("egress_balcony_increase_taken") is True:
        # 1017.2.1's increase needs "an exterior egress balcony constructed in accordance with Section 1021": the
        # architect's own statement shows one (review round 1)
        shown.setdefault("egress_balconies", (True, f"{MARK['egress_balcony_increase_taken']} is Yes, and 1017.2.1's "
                                                    "travel increase needs an exterior egress balcony"))
    for fact in WHERE_PROVIDED:             # an answer that can't be read: said, and asked again as Yes or No
        held = building.get(fact) if isinstance(building, dict) else None
        if held is not None and type(held) is not bool and (fact not in shown or (
                not shown[fact][0] and MAY_BE in shown[fact][1])):
            # (a sure showing wins; over one that only may be the feature, the architect's own answer comes first)
            shown[fact] = (False, f"{MARK[fact]} holds {value_words(held)}, {ANSWER_UNREAD}")
    clashes, unread = {}, {}
    for fact, (sure, words) in shown.items():
        if fact == RAMPS:
            continue
        if out.get(fact) is False:
            del out[fact]
            clashes[fact] = words
        elif fact not in out and sure:
            out[fact] = True
        elif fact not in out:
            unread[fact] = words            # may show: no answer settles its rows, so none is asked
    ramps, clash = _ramps(interior, shown)
    if ramps is not None:
        out[RAMPS] = ramps
    if clash:
        clashes[RAMPS] = clash
    elif ramps is None and RAMPS in shown and not shown[RAMPS][0]:
        unread[RAMPS] = shown[RAMPS][1]
    elif ramps is None and isinstance(interior, dict) and isinstance(interior.get("has_none"), list) and any(
            isinstance(e, dict) and e.get("kind") == "ramp" for e in interior["has_none"]):
        # ticked, but the tick isn't taken (given twice, without a source, resting on a reading): said, never "not stated",
        # with the measuring's own why where it gives one (has_none.not_taken, GOD-223)
        why = _ramp_refused(interior)
        # (the words keep UNREADABLE: the card is the model's to fix, as before)
        unread[RAMPS] = (f'{RAMPS_TICK_SAID} is ticked, but the tick {UNREADABLE} ({why})' if why else
                         f'{RAMPS_TICK_SAID} is ticked, but the tick {UNREADABLE} (given twice, without a source, or resting '
                         "on a reading)")
    # a tick the host held back (has_none_held) is words only: never here, where it would change what is asked
    # (egress._law_items adds its why to the rows' reasons, GOD-223)
    if clashes:
        out[FEATURE_CLASHES] = clashes
    if unread:
        out[FEATURE_UNREAD] = unread
    connected = stories_connected_most(facts, interior)
    if connected is not None:
        out["stories_connected_most"] = connected
    elif isinstance(interior, dict) and interior.get("has_none") and (ask := stories_connected_ask(interior)):
        out["stories_connected_ask"] = ask        # one tick stated, the other not: the panel asks the one left
    return out


# part d2: which way a stated change of occupancy goes by Table 1011.5 (change_of_occupancy.direction), as the two
# measures Chapter 10's flags are gated on: each true where some part may change that way, false where none can, left
# out (unknown: the flags show) where the groups before or after aren't stated; both answered by
# building.previous_occupancy_groups (field_of)
HAZARD_MEASURES = ("egress_hazard_higher_possible", "egress_hazard_equal_or_lower_possible")


def hazard_measures(facts: dict) -> dict:
    """{egress_hazard_higher_possible, egress_hazard_equal_or_lower_possible} from the stated groups before and after
    the change (Table 1011.5), or {} where either isn't stated."""
    from . import change_of_occupancy as change
    way = change.direction(facts.get("previous_occupancy_groups"), facts.get("occupancy_groups"))
    if way is None:
        return {}
    return {"egress_hazard_higher_possible": way in (change.HIGHER, change.MIXED),
            "egress_hazard_equal_or_lower_possible": way in (change.EQUAL_OR_LOWER, change.MIXED)}


def stated_yes_no(building, values, key) -> bool | None:
    """A yes/no fact as stated: the building block's over the check's values; given two ways, or not Yes or No, None
    (never read as No)."""
    block = building.get(key) if isinstance(building, dict) and key in building else None
    given = values.get(key) if isinstance(values, dict) and key in values else None
    if block is not None and given is not None and block != given:
        return None
    got = block if block is not None else given
    return got if isinstance(got, bool) else None


def stories_connected_most(facts: dict, interior) -> int | None:
    """The most stories an interior exit stairway or ramp can connect (1023.2: "The number of stories connected by the
    interior exit stairways or ramps shall include any basements, but not any mezzanines"), the fewer of two bounds,
    each sound: the model's own (`levels_with_rooms`: where the model lists every level, each holding rooms or marked
    not a story, the levels holding rooms, a mezzanine's too, and one more for a story that may stand under the
    lowest with no level of its own); and the architect's (the stated stories above grade
    plane, only where the building also states it has no basement, a cellar counting as one, and no habitable attic,
    which RCNYS R316.3 may leave out of the stories above grade plane yet the Building Code counts as a story: Revit's
    Gordium: This house has no basements and Gordium: This house has no habitable attics). None (not known) where
    neither holds: never 1023.2's four-story line taken as not reached on a count that may leave a story out."""
    bounds = [n for n in (levels_with_rooms(interior), _stated_stories_connected(facts, interior)) if n is not None]
    return min(bounds) if bounds else None


def levels_with_rooms(interior) -> int | None:
    """The levels holding rooms, where the description lists every level of the model (`all_levels`) and each holds a
    room or is marked not a story (Gordium: Not a story); else None (a level with nothing drawn may be a story)."""
    if not isinstance(interior, dict) or not isinstance(interior.get("all_levels"), list):
        return None
    rooms = interior.get("rooms")
    if not isinstance(rooms, list) or not rooms or interior.get("unknown_spaces"):
        return None                              # an enclosed space with no room drawn may be a story's
    from model_measurement.interior.read import Reader
    from model_measurement.interior.rooms import floor_elevation
    floors = {}
    try:
        reader = Reader(interior["units"])
        for lv in interior["all_levels"]:               # each level's own height in its range, as story_place reads it
            if not isinstance(lv, dict) or not isinstance(lv.get("id"), str):
                return None
            floors[lv["id"]] = [reader.length(lv["elevation"], "a level's elevation")]
        held = set()
        for r in rooms:
            if not isinstance(r, dict) or not isinstance(r.get("level"), str) or r["level"] not in floors:
                return None                      # a room on no listed level: the levels aren't the whole of it
            floors[r["level"]].append(floor_elevation(r, reader))   # a floor not read: not known (story_place's)
            held.add(r["level"])
    except Exception:
        return None
    if any(max(z) - min(z) > 48.0 for k, z in floors.items() if k in held):
        return None                              # one level's floors more than 4 ft apart: two stories, maybe
    floors = {k: z for k, z in floors.items() if k in held}
    # a story with no level of its own may stand under the lowest (an undercroft, parking on stilts: story_place's
    # place_under_lowest, which needs the ground this count doesn't read): one more, always
    count = 0
    for lv in interior["all_levels"]:
        if not isinstance(lv, dict) or not isinstance(lv.get("id"), str):
            return None
        if lv["id"] in floors:
            count += 1
        elif lv.get("not_a_story") is not True:
            return None
    return count + 1 if count else None


def _stated_stories_connected(facts: dict, interior) -> int | None:
    stories = facts.get("stories_above_grade_plane")
    if isinstance(stories, bool) or not isinstance(stories, (int, float)) or stories != stories or stories < 1:
        return None
    if not float(stories).is_integer() or not isinstance(interior, dict):
        return None
    if stories_connected_ask(interior) is not None:
        return None
    return int(stories)


def stories_connected_ask(interior) -> str | None:
    """The has-none claim the stated count still waits on ("has_none: basement", then "has_none: habitable_attic"), or
    None where both are stated."""
    from model_measurement.interior.has_none import read as has_none
    try:
        claims, _ = has_none(interior) if isinstance(interior, dict) else ({}, [])
    except (TypeError, AttributeError, KeyError, ValueError):
        claims = {}
    stated = {e.get("kind") for e in (interior.get("has_none") or [] if isinstance(interior, dict) else [])
              if isinstance(e, dict)}
    for kind in ("basement", "habitable_attic"):
        claim = claims.get(kind)
        if not claim or claim.get("reading") is not False:
            return REFUSED if kind in stated else f"has_none: {kind}"   # ticked but not taken: no tick to ask
    return None


REFUSED = "refused"           # stories_connected_ask: a tick stated but not taken (has_none's reason): none to ask


# 903.3.1.2 item 1 (p.274 line 17): "Four stories or fewer above grade plane"
NFPA_13R_STORIES = 4
# the facts 903.3.1.2's limits are known by, in the order the architect is asked them (field_of)
NFPA_13R_LIMIT_FACTS = ("occupancy_groups", "stories_above_grade_plane", "nfpa_13r_heights_within")


def nfpa_13r_counts(facts: dict) -> bool | None:
    """Whether a stated NFPA 13R system is a 903.3.1.2 system in this building (building_measures' words): True only
    where every limit is known to hold, False where one is stated broken, None where it isn't known. `facts`: the
    building block as _given reads it."""
    groups = facts.get("occupancy_groups")
    if not groups:
        return None
    if not any(g.startswith("R-") or g == "I-1" for g in groups):
        return False                                     # 903.3.1.2 "in Group R occupancies" (I-1: 903.2.6 exc. 1)
    all_r = all(g.startswith("R-") for g in groups)
    stories = facts.get("stories_above_grade_plane")
    if all_r and isinstance(stories, (int, float)) and stories > NFPA_13R_STORIES:
        return False                                     # item 1
    if all_r and facts.get("nfpa_13r_heights_within") is False:
        return False                                     # items 2 and 3, stated broken
    if all_r and facts.get("high_rise_building") is True and all(g == "R-2" for g in groups):
        return False                                     # a Group R-2 high-rise: its roof is over 75 ft up (item 2)
    if all_r and isinstance(stories, (int, float)) and facts.get("nfpa_13r_heights_within") is True and \
            facts.get("high_rise_building") is not True:
        return True
    return None


# Table 1004.5's rows under its "Assembly" heading (p.312, lines 19-27, to "Business areas" on line 28), by their
# function ids (docs/interior/interior_description_format.md, rooms[].function): a room stating one is used for
# assembly purposes (1030.1), whatever the building's group, so the building has assembly spaces. The one list:
# occupant_load's assembly seating (1030.7) imports this and ASSEMBLY_LIKE_FUNCTIONS
ASSEMBLY_FUNCTIONS = ("gaming_floor", "exhibit_gallery_museum", "assembly_fixed_seats", "assembly_concentrated",
                      "assembly_standing", "assembly_unconcentrated", "bowling_center")
# the table's other rows a room used for assembly purposes may state (Table 1004.5's courtrooms, library reading rooms,
# exercise rooms, rinks, pools and their decks, stages and platforms, airport waiting areas): 303.1 counts "awaiting
# transportation" as assembly (p.68, lines 36-38), 303.4 lists courtrooms, gymnasiums, indoor swimming pools,
# libraries and waiting areas in transportation terminals in Group A-3 (p.69, lines 13-32), 303.5 skating rinks and
# swimming pools with spectator seating in Group A-4 (p.69, lines 33-38), and 303.2's theaters have their stages
# (p.68, line 51). Each may be an assembly use or not, so it is never a yes, and never lets a stated no stand
ASSEMBLY_LIKE_FUNCTIONS = ("courtroom", "library_reading_room", "exercise_room", "rink_pool", "pool_deck",
                           "stage_platform", "airport_waiting")
ASSEMBLY_YES, ASSEMBLY_MAYBE = "yes", "maybe"


def room_functions(interior) -> set:
    """The Table 1004.5 functions the description's rooms state (a function of another kind is occupant_load's to
    say, unread here)."""
    rooms = interior.get("rooms") if isinstance(interior, dict) else None
    if not isinstance(rooms, list):
        return set()
    return {function_of(r) for r in rooms if isinstance(r, dict) and isinstance(r.get("function"), str)}


def function_of(room):
    """A room's stated function (rooms[].function) as every reader compares it: model_measurement's
    routes.floor.function_of (text trimmed and in lower case, so "Day_Care" and " Assembly_Fixed_Seats " read as their
    listed words; None only where none is given; anything else as it is), imported where used (this module loads
    none of the measuring's own until then)."""
    from model_measurement.routes.floor import function_of as of
    return of(room)


def _unread_marks(room) -> list:
    """[(key, value)] of a room's function or use that Gordium can't read: a function that is none of the format's
    words once trimmed and in lower case (Table 1004.5's rows, the vestibule, the outdoor words: "kitchenette",
    "commercial kitchen", a number; blank text is no mark, as the add-in leaves one out), a use none of the routes'
    list as written ("Day_Care": the floor refuses the room for it). Such a room may be anything, a room of care, an
    assembly room, a stage or a commercial kitchen among them: never read as none of them."""
    from model_measurement.routes.floor import USES
    from model_measurement.routes.outdoor import OUTDOOR, TABLE
    if not isinstance(room, dict):
        return []
    out = []
    fn = function_of(room)
    if fn is not None and fn != "" and not (isinstance(fn, str) and (fn in TABLE or fn in OUTDOOR)):
        out.append(("function", room.get("function")))
    use = room.get("use")
    if use is not None and not (isinstance(use, str) and use in USES):
        out.append(("use", use))
    return out


def unread_marks(interior) -> list:
    """[(room name, else id; key; value as given)] of each function or use of the description's rooms Gordium can't
    read (_unread_marks), in the description's order."""
    rooms = interior.get("rooms") if isinstance(interior, dict) else None
    if not isinstance(rooms, list):
        return []
    return [(_named(r), key, value) for r in rooms for key, value in _unread_marks(r)]


# Table 1004.5's "Assembly with fixed seats" (p.312, line 22): a room stating it has fixed seating (Table 1006.2.1 note
# c, 1030.7, 1030.8), whatever the building block says (review round 1 of section group 9h)
FIXED_SEATS = "assembly_fixed_seats"
# Table 1004.5's "Stages and platforms" (p.313, line 11), "Aircraft hangars" (p.312, line 13) and "Mall buildings—covered
# and open" (p.312, line 49): a room stating one is a stage or platform (202, 410), an aircraft hangar (Section 412) or a
# covered or open mall (402.8, one of special_egress_spaces' spaces), so the building has one whatever the block says
# (review rounds 1 and 2 of the building facts' marks, PR A: a stated No beside such a room set 410.5's, 412's or 402's
# flags aside)
ROOM_SHOWS = {"stage_platform": "stages_or_platforms", "aircraft_hangar": "aircraft_related_occupancy",
              "mall": "special_egress_spaces"}
# the room functions (Table 1004.5's day care, inpatient treatment, outpatient and institutional sleeping areas) and
# the room use (rooms[].use day_care) at which people outside the household receive care: a room stating one shows
# care, so a stated No care facility never sets 308.5's flags aside beside it (review round 2 of the needs-review
# audit's stated-facts PR: a day care room beside a stated No set all five aside)
CARE_FUNCTIONS = ("day_care", "inpatient_treatment", "outpatient", "institutional_sleeping")
CARE_USES = ("day_care",)
# the groups whose occupants receive care (308.2 Group I-1 custodial care, 308.3 Group I-2 medical care, 310.5 Group
# R-4 custodial care): stated, the building shows care whatever the care facility fact says (review round 3)
CARE_GROUPS = ("I-1", "I-2", "R-4")
# the place's building uses of care (Ithaca's uses.yaml: a nursery school or child day care center, an adult day care
# home or facility, 308.5's child and adult day care; a nursing home and a hospital, whose occupants receive care as
# a stated Group I-2's do): stated, the building shows care whatever the care facility fact says (egress._law_values,
# review round 4 and its check)
CARE_LOT_USES = ("nursery_school_or_child_day_care", "adult_day_care_home", "adult_day_care_facility", "nursing_home",
                 "hospital_or_sanitarium")


def care_rooms(interior) -> list[str]:
    """The rooms of the description stating a function or use of care (CARE_FUNCTIONS, CARE_USES), each by its name
    (else its id), in the description's order."""
    rooms = interior.get("rooms") if isinstance(interior, dict) else None
    if not isinstance(rooms, list):
        return []
    return [str(r.get("name") or r.get("id") or "unnamed") for r in rooms if isinstance(r, dict)
            and (function_of(r) in CARE_FUNCTIONS or r.get("use") in CARE_USES)]


def rooms_show_care(interior) -> bool:
    """Whether a room of the description states a function or use of care (CARE_FUNCTIONS, CARE_USES): people
    outside the household receive care there, whatever the care facility fact says (the code choice and 308.5's flags
    read it alike)."""
    return bool(room_functions(interior) & set(CARE_FUNCTIONS) or room_uses(interior) & set(CARE_USES))


def room_uses(interior) -> set:
    """The route uses the description's rooms state (rooms[].use)."""
    rooms = interior.get("rooms") if isinstance(interior, dict) else None
    if not isinstance(rooms, list):
        return set()
    return {r["use"] for r in rooms if isinstance(r, dict) and isinstance(r.get("use"), str)}


def assembly_spaces_from_rooms(interior) -> str | None:
    """What the rooms' stated functions say of assembly_spaces: ASSEMBLY_YES where a room states one of
    ASSEMBLY_FUNCTIONS, else ASSEMBLY_MAYBE where one states one of ASSEMBLY_LIKE_FUNCTIONS, else None. Never a no:
    a description may hold only some of the building's floors (review round 6 of section group 6b), so rooms with no
    assembly function don't rule one out; only the architect's stated `assembly_spaces: false` does."""
    functions = room_functions(interior)
    if functions & set(ASSEMBLY_FUNCTIONS):
        return ASSEMBLY_YES
    if functions & set(ASSEMBLY_LIKE_FUNCTIONS):
        return ASSEMBLY_MAYBE
    return None


# Each building measure the BCNYS rulebook reads: the `building` fact it is worked out from, and how
# (building_measures). The one table, so a cause that lacks a measure names the fact, and the host's field, that
# answers it (field_of: occupancy_group_i4 is answered by building.occupancy_groups, never a field of its own)
DERIVED = {
    "occupancy_group_i4": ("occupancy_groups", lambda groups: "I-4" in groups),
    "other_occupancy_present": ("occupancy_groups", lambda groups: any(g != "I-4" for g in groups)),
    # the building's one group, or MIXED for two or more: the table-row rules read it (docs/decisions/
    # 2026-11-23_ny_building_egress_all_occupancies.md decisions 1 and 3)
    "occupancy_group": ("occupancy_groups", lambda groups: next(iter(set(groups))) if len(set(groups)) == 1 else MIXED),
    # the type of construction, as stated (B2): Chapters 5 and 6's rules read it (B3, B4); not stated, left out
    "construction_type": ("construction_type", lambda kind: kind),
    "special_height_area_provisions": ("special_height_area_provisions", lambda v: v),
    "unwalled_covered_areas": ("unwalled_covered_areas", lambda v: v),
    "sprinklered_903_3_1_1": ("sprinkler_system", lambda system: system == "nfpa_13"),
    "sprinklered_903_3_1_2": ("sprinkler_system", lambda system: system == "nfpa_13r"),
    "sprinklered_903_3_1_3": ("sprinkler_system", lambda system: system == "nfpa_13d"),
    # the system as stated, whether it counts or not (903.3.1.2's flags show wherever a 13R system is stated, above
    # its four stories too, where sprinklered_903_3_1_2 is no: Chapter 9 part a's review round 4)
    "nfpa_13r_stated": ("sprinkler_system", lambda system: system == "nfpa_13r"),
    "egress_balcony_increase_taken": ("egress_balcony_increase_taken", lambda v: v),
    "building_has_atrium": ("building_has_atrium", lambda v: v),
    "assembly_fixed_seating": ("assembly_fixed_seating", lambda v: v),
    "special_egress_spaces": ("special_egress_spaces", lambda v: v),
    "merchandise_pads": ("merchandise_pads", lambda v: v),
    "r2_sleeping_units": ("r2_sleeping_units", lambda v: v),
    "emergency_escape_openings_1031": ("emergency_escape_openings_1031", lambda v: v),
    "occupied_outdoor_areas": ("occupied_outdoor_areas", lambda v: v),
    "ambulatory_care_facility": ("ambulatory_care_facility", lambda v: v),
    # people other than the household receive care or day care here (the code choice's fact too): stated no, with the
    # building not Group I-4, sets 308.5's classification flags aside (the needs-review audit, 2026-11-29)
    "care_facility": ("care_facility", lambda v: v),
    "corridors_within_dwelling_units": ("corridors_within_dwelling_units", lambda v: v),
    "emergency_voice_alarm_system": ("emergency_voice_alarm_system", lambda v: v),
    # Chapter 9 part a (docs/decisions/2026-11-27_ny_building_chapter_9.md): the groups 903.2 requires a sprinkler
    # system for whatever the building's size (903.2.8 "all buildings with a Group R fire area", 903.2.5.1 Group H,
    # 903.2.6 Group I but I-4's exceptions), each read in a building of two or more groups too; the stories 903.3.1.2's
    # NFPA 13R is limited to; townhouses, where 903.3.1.3 permits NFPA 13D
    "group_r_present": ("occupancy_groups", lambda groups: any(g.startswith("R-") for g in groups)),
    "group_h_present": ("occupancy_groups", lambda groups: any(g.startswith("H-") for g in groups)),
    "group_i1_i2_i3_present": ("occupancy_groups", lambda groups: any(g in ("I-1", "I-2", "I-3") for g in groups)),
    "stories_above_grade_plane": ("stories_above_grade_plane", lambda v: v),
    # every stated group a Group R (R-1 to R-4: R-2 and R-3 together too): read by no rule, so field_of asks a 13R
    # system's own limits only where they can settle it (nfpa_13r_counts' "Group R alone")
    "group_r_alone": ("occupancy_groups", lambda groups: all(g.startswith("R-") for g in groups)),
    "townhouse_units": ("townhouse_units", lambda v: v),
    # Chapter 9 part e: a BCNYS 202 TOWNHOUSE UNIT "has a separate means of egress", read with townhouse_units where
    # 905.3's exception leaves standpipes out of "Group R-2 townhouses"
    "separate_means_of_egress": ("separate_means_of_egress", lambda v: v),
    "high_rise_building": ("high_rise_building", lambda v: v),
    "underground_building": ("underground_building", lambda v: v),
    # read by no rule: in the values so field_of can ask for it where a 13R system's count waits on it
    "nfpa_13r_heights_within": ("nfpa_13r_heights_within", lambda v: v),
    "discharge_level_separated_below": ("discharge_level_separated_below", lambda v: v),
    "discharge_vestibule_fire_partition": ("discharge_vestibule_fire_partition", lambda v: v),
    "stages_or_platforms": ("stages_or_platforms", lambda v: v),
    "aircraft_related_occupancy": ("aircraft_related_occupancy", lambda v: v),
    "service_corridors": ("service_corridors", lambda v: v),
    "assembly_spaces": ("assembly_spaces", lambda v: v),
    "manual_fire_alarm_system": ("manual_fire_alarm_system", lambda v: v),
    "smokeproof_enclosures": ("smokeproof_enclosures", lambda v: v),
    # the building facts' marks, PR B: the standpipe system's class (905.3.1, 905.4), each measure from the one fact
    "standpipe_any_class": ("standpipe_system", lambda system: system != "none"),
    "standpipe_class_i_connections": ("standpipe_system", lambda system: system in ("class_i", "class_iii")),
    "standpipe_class_iii": ("standpipe_system", lambda system: system == "class_iii"),
    "standpipe_class_i": ("standpipe_system", lambda system: system == "class_i"),
    # the where-provided features, each its own measure (WHERE_PROVIDED; building_measures drops a stated no the
    # model contradicts)
    **{fact: (fact, lambda v: v) for fact in (
        "fire_rated_glazing", "special_fire_protectives", "smoke_barriers", "smoke_partitions", "elevators",
        "areas_of_refuge", "shafts_or_floor_openings", "exit_passageways", "horizontal_exits", "egress_balconies",
        "exterior_exit_stairways", "smoke_control_system", "special_rooms_or_uses", "special_interior_finishes",
        "special_door_hardware", "alternative_systems", "accessory_occupancies")},
    # the Existing Building Code's chapters (part c2): which apply to the work stated (its rulebook's applies_when;
    # each unknown where its fact isn't stated, so a flag shows: never hidden for want of a fact)
    "work_area_method": ("existing_building_method", lambda method: method == "work_area"),
    "alteration_level_2_or_3": ("alteration_level", lambda level: level in ("level_2", "level_3")),
    "alteration_level_3": ("alteration_level", lambda level: level == "level_3"),
    "change_of_occupancy": ("change_of_occupancy", lambda v: v),
    "shared_exits_or_corridors": ("shared_exits_or_corridors", lambda v: v),
}


# EBCNYS 1302.1 (p.86 lines 18-23): the performance method (Chapter 13) applies to Groups A, B, E, F, I-2, M, R and S,
# and to Group U only in a change of occupancy; never to a building with Group H, I-1, I-3 or I-4
PERFORMANCE_GROUPS = ("A-", "B", "E", "F-", "I-2", "M", "R-", "S-")


def method_rules_out_work_area(facts: dict) -> bool:
    """Whether the stated compliance method takes the work area method away (work_area_method no, so Chapters 7 and
    8's flags don't show): prescriptive, always (the applicant's selection, 301.3); performance, only where Chapter 13
    can apply, every stated group one 1302.1 lets it (Group U only with a change of occupancy stated). Groups not stated
    or one it doesn't (H, I-1, I-3, I-4): the stated method may not stand, so not ruled out (review of part c2's
    gating, a skeptic)."""
    method = facts.get("existing_building_method")
    if method == "prescriptive":
        return True
    if method != "performance":
        return False
    groups = facts.get("occupancy_groups") or []
    return bool(groups) and all(g.startswith(PERFORMANCE_GROUPS) or g == "U" and facts.get("change_of_occupancy") is True
                                for g in groups)


def field_of(measure: str, values: dict | None = None) -> str | None:
    """The description's field that answers a building measure ("building.occupancy_groups" for
    occupancy_group_i4: Revit's Gordium: Occupancy groups feeds it), or None for a measure no building fact gives.
    `values`, the building measures (building_measures'): where a stated NFPA 13R system's count waits on one of
    903.3.1.2's limits, the first one not stated (NFPA_13R_LIMIT_FACTS); where no fact can settle it (a Group R beside
    another group, Group I-1, a high-rise of a Group R other than R-2, or every limit stated), None: a person checks
    (NFPA_13R_BY_HAND), never the system already stated."""
    if measure == "sprinklered_903_3_1_2" and isinstance(values, dict) and values.get("nfpa_13r_stated") is True:
        if "group_r_alone" not in values:
            return "building.occupancy_groups"
        if values["group_r_alone"] is not True or values.get("high_rise_building") is True:
            return None
        return next((f"building.{f}" for f in NFPA_13R_LIMIT_FACTS[1:] if f not in values), None)
    if measure == "stories_connected_most":          # 1023.2: the stories, then no basement (and no habitable attic:
        if not isinstance(values, dict) or values.get("stories_above_grade_plane") is None:     # the ask's words say)
            return "building.stories_above_grade_plane"
        ask = values.get("stories_connected_ask") or "has_none: basement"
        return None if ask == REFUSED else ask
    if measure == RAMPS:                             # the "no ramps" tick answers the Building Code's ramp rules
        return RAMPS_FIELD
    if measure in HAZARD_MEASURES:                   # the groups after are asked first, then the groups before
        return "building.occupancy_groups" if not (isinstance(values, dict) and values.get("occupancy_group"))             else "building.previous_occupancy_groups"
    return f"building.{DERIVED[measure][0]}" if measure in DERIVED else None


# what a person checks where no fact settles whether a stated NFPA 13R system is a 903.3.1.2 system (field_of None)
NFPA_13R_BY_HAND = ("whether the NFPA 13R system is permitted here isn't something the facts settle (903.3.1.2 permits "
                    "it in Group R occupancies four stories or fewer above grade plane, within its heights of fire "
                    "department vehicle access; 903.2.6 exception 1 in a Group I-1 Condition 1 facility too): a "
                    "person checks, or state an NFPA 13 system")
# the words of an ask for one of 903.3.1.2's limits (field_of's), the system itself stated
NFPA_13R_LIMIT_WORDS = ("sprinkler system (NFPA 13R): stated, and counted only where 903.3.1.2's limits are known to hold; "
                        "not stated yet: {what}")


BY_HAND = ASK_BY_HAND.format(mark=MARK["follows_building_code"])


def asked_facts(ask: str | None) -> list[str]:
    """The facts an ask names, by their marks (MARK: Gordium's own words for each), in the order it names them: the
    one place they are worked out, from the very words the architect is shown, so the two never drift. Longest mark
    first, each place in the words read once (no mark is read inside another)."""
    if not ask:
        return []
    found, taken = [], [False] * len(ask)
    for key, mark in sorted(MARK.items(), key=lambda km: -len(km[1])):
        start = 0
        while (at := ask.find(mark, start)) >= 0:
            if not any(taken[at:at + len(mark)]):
                taken[at:at + len(mark)] = [True] * len(mark)
                found.append((at, key))
            start = at + len(mark)
    return list(dict.fromkeys(k for _, k in sorted(found)))


def _marks(keys) -> str:
    """Facts by their marks, "A, B and C" (a fact with no mark by its words)."""
    said = [fact_words(k) for k in dict.fromkeys(keys)]
    return said[0] if len(said) == 1 else ", ".join(said[:-1]) + " and " + said[-1]


# the headline of the ask when two stated facts disagree (GOD-12 item 4: the pane asked "Set the building's use" again
# over a use already set, which read as a question that wouldn't go away)
USE_GROUP_CONFLICT = "Correct the use or the occupancy group: they disagree"
# and the use against each other count or kind it must agree with (review round 1 of GOD-12 PR 5: these asked each
# fact's own "Set …" over facts already set)
USE_UNITS_CONFLICT = "Correct the use or the units in the building: they disagree"
USE_DWELLING_UNITS_CONFLICT = "Correct the use or the dwelling units: they disagree"
USE_TOWNHOUSE_CONFLICT = "Correct the use or the townhouse units: they disagree"
# an ADU stated with none on the parcel (review round 2 of GOD-12 PR 5: it asked "Set …" over the two facts set)
ADU_COUNT_CONFLICT = "Correct the ADU or the ADUs on the parcel: they disagree"
# a stated R202 bed and breakfast dwelling beside a fact that says it wasn't a conversion of a one-family dwelling, and
# a separate means of egress stated No beside townhouse units (review round 3 of GOD-12 PR 5: both asked "Set …")
BNB_CONFLICT = "Correct the bed and breakfast or the facts it disagrees with: they disagree"
EGRESS_CONFLICT = "Correct the separate means of egress or the townhouse units: they disagree"
# the stated occupancy groups or use against the dwelling units the rooms' unit marks name (GOD-259)
UNITS_GROUP_CONFLICT = "Correct the occupancy groups, the use or the rooms' unit marks: they disagree"
UNITS_ASK = "correct Gordium: Occupancy groups or Gordium: Use, or the rooms' unit marks (Gordium: Unit)"
# Group R-3 stated beside more than two dwelling units in one building, as the stated facts give them (review round 2
# of GOD-259: decided the Building Code, its rules read the stated R-3)
GROUP_UNITS_CONFLICT = "Correct the occupancy groups or the dwelling units: they disagree"
# the decisions held because stated facts contradict the stated groups or what they rest on, the building's use and its
# count of dwelling units (GOD-259): no rule reads the stated groups then (egress.check), since the group the building
# is (BCNYS 310.3: R-2 "more than two dwelling units"; 310.4: R-3 "not more than two") isn't known. Each, with what
# disagrees:
# - UNITS_GROUP_CONFLICT: the groups or the use against the rooms' unit marks (310.3, 310.4, R202 DWELLING);
# - USE_GROUP_CONFLICT: a dwelling use beside groups other than R-3, or a use people sleep in beside no Group R
#   (R101.2, 101.2, BCNYS 310);
# - USE_UNITS_CONFLICT: a dwelling use against the units stated in the whole attached building (R202 DWELLING,
#   R101.2, R202 TOWNHOUSE);
# - USE_DWELLING_UNITS_CONFLICT: a dwelling use against the dwelling units stated on the lot (R202 DWELLING, R101.2);
# - ADU_COUNT_CONFLICT: an accessory dwelling unit stated, and none on the parcel: one more of the building's
#   dwelling units or not (R202 DWELLING);
# - GROUP_UNITS_CONFLICT: Group R-3 stated beside more than two dwelling units in one building as stated (the dwelling
#   units of a multiple-family use, a two-family dwelling and its attached ADU, attached units not townhouse
#   units) (310.3, 310.4).
# Not here: holds with nothing against the groups (a fact not stated, stories, care, egress, townhouse units, a bed
# and breakfast's own facts), which keep the groups as stated.
GROUP_CONFLICTS = frozenset({UNITS_GROUP_CONFLICT, USE_GROUP_CONFLICT, USE_UNITS_CONFLICT, USE_DWELLING_UNITS_CONFLICT,
                             ADU_COUNT_CONFLICT, GROUP_UNITS_CONFLICT})


# The architect's confirmation that the stated occupancy groups stand though other stated facts disagree with them
# (GOD-264, Ben: "check against what they selected"): the stamp the Setup form writes on its question card's "Check as
# stated" (Revit's Gordium: Groups confirmed as stated, a JSON text: format, key, groups, by, at). It holds only while
# it matches exactly what it was given against (confirm_key): the groups, the use, every count and fact the holds read,
# and the rooms' unit marks; any change, a stamp typed over, or one that can't be read lapses it, and the hold returns
# (principle 4: never a pass on a statement nobody made). Only where groups are stated and read: with none, nothing
# stated can be checked by (the card's "Fix it" alone).
GROUPS_CONFIRMED = "groups_confirmed"
CONFIRMED_FORMAT = "gordium.groups_confirmed/1"
CONFIRMED_WHY = ("Gordium reads the occupancy groups as stated ({groups}), as {by} confirmed on {at} ({mark}), "
                 "against what disagrees: {against}")
# the lot facts and the building block's facts the holds read (_decide, _held, units_contradiction), whose values the
# key is a fingerprint of: a change to any lapses the confirmation (more lapse than needed is safe; fewer never is)
_KEY_LOT = ("use", "dwelling_units", "primary_buildings", "attached_units_in_building", "accessory_dwelling_unit",
            "adu_detached", "adus_on_parcel", "home_occupation")
_KEY_BUILDING = ("occupancy_groups", "townhouse_units", "r2_sleeping_units", "follows_building_code")
_DAY = re.compile(r"\d{4}-\d{2}-\d{2}")


def _key_value(v):
    """A value as the key reads it: a whole float as its int (4.0 and 4 are one count), a list of groups in order."""
    if type(v) is float and v.is_integer():
        return int(v)
    if isinstance(v, list) and all(isinstance(g, str) for g in v):
        return sorted(v)
    return v


def _block_of(values, building) -> dict:
    """The building facts as the decision reads them: the check's values' own, the building block's over them."""
    values = values if isinstance(values, dict) else {}
    return {**{k: v for k, v in values.items() if k in FACTS}, **(building if isinstance(building, dict) else {})}


def confirm_key(values: dict | None, building, interior) -> str:
    """The fingerprint a confirmation is given against: every fact the group holds read (_KEY_LOT, _KEY_BUILDING) and
    the rooms' unit marks as the decision reads them (unit_marks), as stated. Plain code, the same in the Setup form's
    reading (model_shows) and the check's."""
    values = values if isinstance(values, dict) else {}
    block = _block_of(values, building)
    data = {"format": CONFIRMED_FORMAT, "lot": {k: _key_value(values.get(k)) for k in _KEY_LOT},
            "building": {k: _key_value(block.get(k)) for k in _KEY_BUILDING}, "unit_marks": unit_marks(interior)}
    text = json.dumps(data, sort_keys=True, ensure_ascii=True, default=repr, allow_nan=True)
    return hashlib.sha256(text.encode("utf-8")).hexdigest()[:16]


def stated_groups(values, building) -> list[str] | None:
    """The occupancy groups stated and read (code_scope._given), or None where none are, or they can't be read."""
    got, _ = _given({k: v for k, v in _block_of(values, building).items() if k == "occupancy_groups"})
    return list(got["occupancy_groups"]) if got.get("occupancy_groups") else None


def stamp_of(values, building) -> dict | None:
    """The confirmation stamp as stated (the building block's, else the check's values'), read: a mapping or its JSON
    text, of CONFIRMED_FORMAT, with a key, the groups, who and the day; anything else None (no confirmation)."""
    for source in (building, values):
        v = source.get(GROUPS_CONFIRMED) if isinstance(source, dict) else None
        if v is None:
            continue
        if isinstance(v, str):
            try:
                v = json.loads(v)
            except ValueError:
                return None
        ok = isinstance(v, dict) and v.get("format") == CONFIRMED_FORMAT and isinstance(v.get("key"), str) and \
            isinstance(v.get("by"), str) and v["by"].strip() and isinstance(v.get("at"), str) and \
            _DAY.fullmatch(v["at"]) and isinstance(v.get("groups"), list) and \
            all(isinstance(g, str) for g in v["groups"]) and isinstance(v.get("against"), list) and \
            v["against"] and all(isinstance(h, str) for h in v["against"])
        return {"key": v["key"], "groups": sorted(v["groups"]), "by": " ".join(v["by"].split()), "at": v["at"],
                "against": sorted(set(v["against"]))} if ok else None
    return None


def confirmed(values, building, interior, held=()) -> dict | None:
    """The architect's confirmation of the stated groups (stamp_of), only where it matches exactly: groups stated and
    read, the same groups, the key of the facts as they stand now (confirm_key), and every hold the facts give now
    (`held`, GROUP_CONFLICTS headlines) one the card showed and the stamp names (`against`): a hold a fact outside the
    key unmasks (care no longer stated...) was never confirmed (review round 1, #750); else None."""
    stamp = stamp_of(values, building)
    if stamp is None:
        return None
    groups = stated_groups(values, building)
    if groups is None or stamp["groups"] != sorted(groups) or \
            stamp["key"] != confirm_key(values, building, interior) or not set(held) <= set(stamp["against"]):
        return None
    return {**stamp, "groups": groups}


def _as_confirmed(groups, used) -> dict:
    """A dwelling's facts disagreeing on how many dwelling units it holds (USE_UNITS_CONFLICT,
    USE_DWELLING_UNITS_CONFLICT, ADU_COUNT_CONFLICT), the groups confirmed as stated (decide): none of the dwellings
    R101.2 lists can be shown, so the Building Code, which reads the groups (101.2: every other building)."""
    return _answer(BUILDING, f"a building of {_groups_words(groups)} as stated: the stated facts disagree on what dwelling it "
                   "is, so none of the dwellings R101.2 lists can be shown (101.2)", ["R101.2", "101.2"], used)


def _risk(groups, held, through, values) -> str:
    """What checking as stated means, in one line for the card before the click: by which groups' rules, under which
    book, and what the other facts would make it instead."""
    heads = {h["ask_headline"] for h in held}
    if through["code"] == RESIDENTIAL:
        book = "under the Residential Code, which reads no group, as its use states"
    else:
        book = f"by {_groups_words(groups)}'s rules" + (" under the Building Code" if through["code"] == BUILDING else "")
    nots = []
    if heads & {GROUP_UNITS_CONFLICT, UNITS_GROUP_CONFLICT} and "R-3" in groups and "R-2" not in groups:
        nots.append("not by Group R-2's, which a building of more than two dwelling units is (BCNYS 310.3)")
    elif UNITS_GROUP_CONFLICT in heads and "R-2" in groups and "R-3" not in groups:
        nots.append("not by Group R-3's, which a building of two or fewer dwelling units is (BCNYS 310.4)")
    elif UNITS_GROUP_CONFLICT in heads:
        nots.append("not by the dwelling units the rooms' unit marks name")
    if USE_GROUP_CONFLICT in heads:
        use = (values or {}).get("use")
        nots.append("not by Group R's, which a use people sleep in is (BCNYS 310)" if not any(
            g.startswith("R-") for g in groups) and use not in HOUSES and use != ATTACHED else
            "not as the dwelling its use states (Group R-3, or the Residential Code)")
    if heads & {USE_UNITS_CONFLICT, USE_DWELLING_UNITS_CONFLICT, ADU_COUNT_CONFLICT}:
        nots.append("whatever the right count of dwelling units is")
    return f"Gordium will check it {', '.join([book, *nots])}."


def contradiction(values: dict | None, building, uses=None, place=None, interior=None) -> dict | None:
    """The stated facts that contradict the stated groups (GROUP_CONFLICTS), for the Setup form's question card before
    any check (model_shows), from the very holds decide gives, or None where there are none. `conflicts`: each hold's
    headline, why, cites and what settles it; `confirmable`: groups stated and read (else "Fix it" alone); `risk`: what
    "Check as stated" means (_risk), `key`: the fingerprint the stamp must carry (confirm_key), `confirmed`: who and
    when, where a stamp matches now; `stamp_lapsed`: a stamp stated that no longer matches."""
    values = values or {}
    held, through = _conflicts(values, building, uses, place, interior)
    heads = [h["ask_headline"] for h in held]
    sure = set(heads)
    if stories_bound(values, building if isinstance(building, dict) else {})[0] is None:
        # Setup can't count the drawn stories (the check can): every hold either a tall or a low building gives is
        # shown, so a tall townhouse's can still be confirmed (review round 2, #750), but only one both give is sure,
        # and Check project waits only on a sure one (a low building's may be under the Residential Code, with no hold:
        # review round 1)
        low = _conflicts({**values, STORIES_DRAWN: True, "stories": 1}, building, uses, place, interior)[0]
        sure &= {h["ask_headline"] for h in low}
        held = held + [h for h in low if h["ask_headline"] not in heads]
    if not held:
        return None
    groups = stated_groups(values, building)
    stamp = confirmed(values, building, interior, [h["ask_headline"] for h in held])
    return {"headline": held[0]["ask_headline"],
            "conflicts": [{"headline": h["ask_headline"], "why": h["why"], "ask": h["ask"], "cites": h["cites"],
                           "sure": h["ask_headline"] in sure} for h in held],
            "blocking": bool(sure),
            "groups": groups, "confirmable": groups is not None,
            "risk": _risk(groups, held, through, values) if groups else None,
            "key": confirm_key(values, building, interior) if groups else None,
            "format": CONFIRMED_FORMAT, "mark": MARK[GROUPS_CONFIRMED],
            "against": sorted({h["ask_headline"] for h in held}),
            "confirmed": {"by": stamp["by"], "at": stamp["at"]} if stamp else None,
            "stamp_lapsed": stamp is None and any(isinstance(d, dict) and d.get(GROUPS_CONFIRMED) is not None
                                                  for d in (building, values))}


# the Revit marks of lot facts the code decision doesn't read but its holds may name (Marks.cs)
_LOT_MARK = {"primary_buildings": "Gordium: Primary buildings"}


def _r3_beside(groups, units: int, said: str, used: dict, source=("dwelling_units",)) -> dict | None:
    """Needs review where Group R-3 is stated (no Group R-2 with it) beside `units` dwelling units in one building,
    more than two (BCNYS 310.3: Group R-2; 310.4: R-3 "Buildings that do not contain more than two dwelling units"),
    `said` saying where the count comes from; None otherwise."""
    if units < 3 or "R-3" not in groups or "R-2" in groups:
        return None
    return _answer(None, f"{_groups_words(groups)} {'is' if len(groups) == 1 else 'are'} stated, but {said}: a building "
                   "with more than two dwelling units is Group R-2 (BCNYS 310.3); Group R-3 holds at most two (BCNYS "
                   "310.4)", ["310.3", "310.4"], used,
                   f"correct {MARK['occupancy_groups']} or " + " or ".join(MARK.get(k) or _LOT_MARK[k] for k in source),
                   headline=GROUP_UNITS_CONFLICT)


def unit_marks(interior) -> dict | None:
    """The rooms' unit marks (rooms[].unit, the Revit room mark Gordium: Unit: the architect's statement of which
    dwelling unit each room belongs to) as the code decision reads them, or None where no room carries one (most
    models: the Rhino plugin sends none). Plain code over the description, never Gordium's own grouping of rooms
    (model_measurement/routes/dwelling_units.py, a reading that runs only after the decision).

    `fewest`: the fewest dwelling units the marks can name: the distinct names, two names differing only in capitals
    or spaces taken as one ("Apt 1", "apt1"), a mark naming several units ("1A, 1B") or one that can't be read left
    out, and a name whose every room is a toilet, closet or storeroom, or states a function no dwelling unit's rooms
    can all have (Table 1004.5's business, mercantile...: routes.dwelling_units.NOT_DWELLING), left out too.
    `most`: the most they can name, only where that is known: every room carries one name, or is plainly no unit's
    (a corridor, lobby, toilet, closet or storeroom by its use, or a function no dwelling unit has), no name is
    given on two or more levels (one name per floor, "Unit A" on each, may be one unit or several: the count is
    unknown), and no two names differ only in capitals or spaces; else None. `names`: the names, as `fewest`
    counts them."""
    from model_measurement.routes.dwelling_units import _SEVERAL, NOT_DWELLING, NOT_LIVED_IN
    from model_measurement.routes.floor import function_of
    rooms = interior.get("rooms") if isinstance(interior, dict) else None
    if not isinstance(rooms, list):
        return None
    raw, levels, lived, known = {}, {}, set(), True
    for room in rooms:
        if not isinstance(room, dict):
            known = False
            continue
        mark, use, fn = room.get("unit"), room.get("use"), function_of(room)
        plainly_not = use in ("corridor", "lobby", *NOT_LIVED_IN) or (isinstance(fn, str) and fn in NOT_DWELLING)
        if mark is None or isinstance(mark, str) and not mark.strip():
            known = known and plainly_not          # a room with no mark that may be a unit's: the most isn't known
            continue
        text = " ".join(str(mark).split()) if isinstance(mark, (str, int)) and not isinstance(mark, bool) else None
        if text is None or _SEVERAL.search(text):
            known = False                         # several units in one mark, or a mark that can't be read
            continue
        raw.setdefault(text, set())
        level = room.get("level")
        levels.setdefault(text, set()).add(level if isinstance(level, (str, int, float, type(None))) else repr(level))
        if not plainly_not:
            lived.add(text)
    if not raw:
        return None
    one = {}
    for name in raw:
        one.setdefault("".join(name.casefold().split()), []).append(name)
    names = sorted(min(same) for same in one.values() if any(n in lived for n in same))
    alike = any(len(same) > 1 for same in one.values())
    spread = any(len(at) > 1 for at in levels.values())
    return {"names": names, "fewest": len(names),
            "most": len(raw) if known and not alike and not spread else None}


def _groups_words(groups) -> str:
    return ("Group " if len(groups) == 1 else "Groups ") + _joined(list(groups))


def units_contradiction(values: dict | None, building, interior, exempt: bool = True) -> str | None:
    """Why the stated occupancy groups or use can't be taken, where the rooms' unit marks (unit_marks) contradict
    them, or None. In the law's words: Group R-2 is "occupancies containing sleeping units or more than two dwelling
    units" (BCNYS 310.3), Group R-3 "Buildings that do not contain more than two dwelling units" (310.4), and the
    Residential Code's dwellings hold "one or two dwelling units" (RCNYS R202 DWELLING, R101.2 items 1, 2 and 4).

    - Group R-3 stated (and no Group R-2), or a detached one- or two-family dwelling's use (HOUSES) or a bed and
      breakfast's, beside marks naming three or more dwelling units at the fewest; never a townhouse stated (attached
      units stated townhouse units: three or more "attached townhouse units", R202 TOWNHOUSE, R101.2 item 3, their
      count read against the units in the attached building), nor where the lot may hold another building the marks
      may count (a detached accessory dwelling unit, one not stated attached, or two or more primary buildings: 310.4
      and R202 count a building's units, not the lot's). Those two are left out only with `exempt` (decide: only where
      the Residential Code governs, which reads no group; under the Building Code, whose rules read it, a townhouse is
      "A building that contains three or more attached townhouse units" (BCNYS 202 TOWNHOUSE), more than two dwelling
      units in one building (310.3; fire walls make separate buildings only for height, area and construction type,
      503.1), and which building each mark is in isn't known: held, review round 2).
    - Group R-2 stated (and no Group R-3), its units stated dwelling units, not sleeping units (r2_sleeping_units No)
      and no home occupation stated (a live/work unit is Group R-2 whatever the count, 508.5.2), beside marks naming
      two or fewer dwelling units at the most (every room marked or plainly no unit's, no name on two levels).

    Never on a model with no marks, nor on a count the marks can't give. It only ever takes a statement away (the
    decision needs review, and every rule resting on the groups with it: egress.check), never adds a pass."""
    marks = unit_marks(interior)
    if marks is None:
        return None
    values = values or {}
    given = {k: values[k] for k in FACTS if k in values}
    facts, _ = _given({**given, **building} if isinstance(building, dict) else given)
    groups = [g for g in facts.get("occupancy_groups") or [] if isinstance(g, str)]
    use = values.get("use")
    townhouse = use == ATTACHED and facts.get("townhouse_units") is True
    others = (values.get("accessory_dwelling_unit") is True and values.get("adu_detached") is not False) or (
        type(values.get("primary_buildings")) in (int, float) and values["primary_buildings"] > 1)
    shown = "the rooms' unit marks (Gordium: Unit) name " + (
        f"{marks['fewest']} dwelling unit{'s' if marks['fewest'] != 1 else ''} ({_joined(marks['names'])})")
    if marks["fewest"] >= 3 and not (exempt and (townhouse or others)) and ("R-3" in groups and "R-2" not in groups or use in HOUSES or use == BED_AND_BREAKFAST):
        said = [f"{_groups_words(groups)} is stated" if len(groups) == 1 else f"{_groups_words(groups)} are stated"] \
            if "R-3" in groups and "R-2" not in groups else []
        if use in HOUSES or use == BED_AND_BREAKFAST:
            said.append(f"the use is {HOUSES[use][0] if use in HOUSES else 'a bed and breakfast'}")
        return (f"{_joined(said)}, but {shown}. A building with more than two dwelling units is Group R-2 (BCNYS 310.3); "
                "Group R-3 and the Residential Code's dwellings hold at most two (BCNYS 310.4, RCNYS R202 DWELLING)")
    if marks["most"] is not None and marks["most"] <= 2 and "R-2" in groups and "R-3" not in groups and \
            facts.get("r2_sleeping_units") is False and values.get("home_occupation") is not True:
        return (f"{_groups_words(groups)} {'is' if len(groups) == 1 else 'are'} stated, with dwelling units, not sleeping "
                f"units, but {shown}, every room marked or plainly no unit's. Group R-2 holds sleeping units or more "
                "than two dwelling units (BCNYS 310.3); a building of two or fewer is Group R-3 (BCNYS 310.4), unless its "
                "units are live/work units (BCNYS 508.5.2)")
    return None


def _answer(code, why, cites, used, ask=None, assumes=(), headline=None):
    """The decision: `code` (None: needs review), `title` (the book's name, None when undecided), `why` in plain
    words, `cites` ({section, document, page, quote} each: the book's own words), `ask` (what the architect states
    to settle it, only when undecided), `assumes` (Gordium's reading of what wasn't stated, each a reading to
    confirm: shown with the decision, never hidden), `facts` (what it was decided from); `ask_headline`, only when
    undecided and `headline` is given: the pane's headline for every fact the ask names (two stated facts that
    disagree: USE_GROUP_CONFLICT and the like), in place of each fact's own "Set …"."""
    return {"code": code, "title": TITLES.get(code), "why": why,
            "cites": [{"section": ("RCNYS " if CITES[k][0] == RCNYS else "BCNYS ") + k, "document": CITES[k][0],
                       "page": CITES[k][1], "quote": CITES[k][2]} for k in dict.fromkeys(cites)],
            "ask": ask if code is None else None, "assumes": list(assumes), "facts": used,
            # the facts `ask` asks the architect to state or correct, as data (a host's mark answers each one)
            # (a choice to review asks for no fact: a person decides which code governs)
            "ask_facts": asked_facts(ask) if code is None and ask != BY_HAND else [],
            **({"ask_headline": headline} if code is None and headline else {})}


def stories_bound(values: dict, facts: dict) -> tuple[int | None, str]:
    """The most stories above grade plane the building can have (RCNYS R202), and where that comes from.

    The architect's count where stated. Else Ithaca's own count (`stories`), only where check.py found it read from
    the drawing (STORIES_DRAWN: a count over drawn parts, no geometry error; never a typed count kept because nothing
    countable is drawn), which can only be as many or more: read from the drawing, it comes only when nothing drawn
    is below the ground (a part below it is the basement question, and the count needs review:
    places/ithaca_city/measure.py _stories_whole), so no basement or cellar R202 could count and Ithaca doesn't
    (R202 item 3, 6 ft for more than half the perimeter, is the State's alone); and what Ithaca
    leaves out the State does too: a mezzanine (both: "an intermediate level ... between the floor and ceiling of any
    story", R202 MEZZANINE), an attic "unfinished and without human occupancy" (R202 ATTIC is the space between the
    ceiling assembly and the roof assembly, inside the top STORY, which runs to "the floor or roof next above"; only
    a habitable attic is a story above grade plane, R316.3, and Ithaca counts that one, having human occupancy)."""
    if "stories_above_grade_plane" in facts:
        return facts["stories_above_grade_plane"], "stated by the architect"
    if values.get(STORIES_DRAWN) is not True:       # a typed count alone, or no drawing to read: Ithaca's count
        return None, "not known"                    # misses R202's item 3 (a walk-out basement), so it can't stand in
    s = values.get("stories")
    # where Ithaca's count is an open question, the most the drawing allows (its readings' greatest: STORIES_AT_MOST,
    # given by check.py) bounds it the same way
    if s is None and type(values.get(STORIES_AT_MOST)) in (int, float) and values[STORIES_AT_MOST] >= 1:
        return int(math.ceil(values[STORIES_AT_MOST])), ("the most Ithaca's count could be as drawn, nothing drawn "
                                                         "below the ground, so at most that many above grade plane")
    if type(s) in (int, float) and s >= 1 and float(s).is_integer():
        if values.get(STORIES_HOW) == "typed":
            return int(s), ("Ithaca's count as the architect states it, checked against the drawing: nothing drawn "
                            f"below the ground, so at most {int(s)} above grade plane")
        return int(s), ("Ithaca's count read from the drawn floors, nothing drawn below the ground, so at most "
                        f"{int(s)} above grade plane")
    return None, "not known"


def decide(values: dict, building: dict | None, uses=None, place=None, interior=None) -> dict:
    """Which book governs the building's egress (_held), held at review wherever stated facts contradict the stated
    groups or what they rest on (GROUP_CONFLICTS, GOD-259), unless the architect confirmed the groups as stated
    against exactly what disagrees (GOD-264: confirmed). Confirmed, the decision goes on as if each of those holds
    weren't there, and says whose confirmation it rests on and what it was given against; anything else (no
    confirmation, one that no longer matches, or one that can't be read) is the first hold, exactly as before."""
    held, through = _conflicts(values, building, uses, place, interior)
    if not held:
        return through
    stamp = confirmed(values, building, interior, [h["ask_headline"] for h in held])
    if stamp is None:
        return held[0]
    groups = stamp["groups"]
    against = [h["why"] for h in held]
    said = CONFIRMED_WHY.format(groups=_groups_words(groups), by=stamp["by"], at=stamp["at"],
                                mark=MARK[GROUPS_CONFIRMED], against="; and ".join(against))
    cites = through["cites"] + [c for h in held for c in h["cites"] if c not in through["cites"]]
    return {**through, "why": f"{through['why']}. {said}" if through["why"] else said, "cites": cites,
            "facts": {**through["facts"], GROUPS_CONFIRMED: {"by": stamp["by"], "at": stamp["at"], "groups": groups}},
            "confirmed": {"by": stamp["by"], "at": stamp["at"], "groups": groups, "mark": MARK[GROUPS_CONFIRMED],
                          "against": [{"headline": h["ask_headline"], "why": h["why"]} for h in held],
                          "words": said}}


def _conflicts(values, building, uses, place, interior) -> tuple[list[dict], dict]:
    """Each hold of GROUP_CONFLICTS the stated facts give, in the order the decision meets them (each passed over to
    find the next), and the decision once every one is passed over. With none, ([], the decision as it always was)."""
    held, passed = [], frozenset()
    got = _held(values, building, uses, place, interior, passed)
    while got.get("ask_headline") in GROUP_CONFLICTS and got["ask_headline"] not in passed:
        held.append(got)
        passed |= {got["ask_headline"]}
        got = _held(values, building, uses, place, interior, passed)
    return held, got


def _held(values: dict, building: dict | None, uses=None, place=None, interior=None, passed=frozenset()) -> dict:
    """Which book governs the building's egress (_decide), held at review wherever the rooms' unit marks contradict the
    stated groups or use (units_contradiction) and the answer isn't the Residential Code, which reads no group: a
    townhouse, or a lot that may hold another building, is left out of the contradiction only there (GOD-259, review
    round 2). Under the Building Code, or undecided, the marks' hold comes first, whatever else held the decision.
    `passed`: the holds (GROUP_CONFLICTS' headlines) the architect's confirmation passes over (decide)."""
    got = _decide(values, building, uses, place, interior, passed)
    if got["code"] == RESIDENTIAL or got.get("ask_headline") == UNITS_GROUP_CONFLICT:
        return got
    block = building if isinstance(building, dict) else None
    if UNITS_GROUP_CONFLICT not in passed and (why := units_contradiction(values, block, interior, exempt=False)):
        return _units_held(why, dict(got["facts"]), interior)
    # the stated facts' own count of dwelling units in one building, more than two beside a stated Group R-3 (no
    # R-2), holds too, whatever path decided the book: the architect's choice of the Building Code, the groups beside a
    # Group B part (which holds no dwelling unit), another hold first (care, home occupation...), a use read as the
    # Building Code's (review rounds 2 and 3); the Residential Code reads no group
    if got.get("ask_headline") not in GROUP_CONFLICTS and GROUP_UNITS_CONFLICT not in passed:
        facts, _ = _given({**{k: v for k, v in (values or {}).items() if k in FACTS}, **(block or {})})
        groups = [g for g in facts.get("occupancy_groups") or [] if isinstance(g, str)]
        if counted := stated_building_units(values or {}):
            n, said, source = counted
            if held := _r3_beside(groups, n, said, dict(got["facts"]), source):
                if (values or {}).get("use") == ATTACHED and facts.get("townhouse_units") is True:
                    held["cites"] = held["cites"] + [_answer(None, "", ["202 TOWNHOUSE"], {})["cites"][0]]
                return held
    return got


def stated_building_units(values: dict) -> tuple[int, str, tuple] | None:
    """The most dwelling units the stated facts put in one building, with words saying where the count comes from, or
    None where they put none: the units of the whole attached building, the dwelling units of a lot of one primary
    building (Gordium: Dwelling units leaves an ADU out; a lot of more primary buildings may share them), or the use's
    own count (a two-family dwelling's two), each with an accessory dwelling unit stated attached one more (R202
    DWELLING). Under the Building Code a townhouse is "A building that contains three or more attached townhouse units"
    (BCNYS 202 TOWNHOUSE): one building (fire walls make separate buildings only for height, area and construction
    type, 503.1)."""
    attached_adu = values.get("accessory_dwelling_unit") is True and values.get("adu_detached") is False
    more = " and an attached accessory dwelling unit" if attached_adu else ""
    adu = ("accessory_dwelling_unit", "adu_detached") if attached_adu else ()
    found = []
    # a count is any number (12.0 as 12: _decide reads floats too; review round 3)
    def value_words(v):
        return str(int(v)) if type(v) is float and v.is_integer() else globals()["value_words"](v)
    units = values.get("attached_units_in_building")
    if type(units) in (int, float) and units >= 1:
        found.append((units + attached_adu, f"{value_words(units)} units in the whole attached building are "
                      f"stated{more}", ("attached_units_in_building",) + adu))
    stated, many = values.get("dwelling_units"), values.get("primary_buildings")
    # one primary building unless more are stated: a count Gordium can't read (text, NaN) may be one, so it holds too,
    # naming that mark (review round 4)
    readable = type(many) in (int, float) and 0 <= many < float("inf")
    if type(stated) in (int, float) and not (readable and many > 1):
        unsure = many is not None and not readable
        found.append((stated + attached_adu, f"{value_words(stated)} dwelling units are stated on the lot, "
                      + ("whose primary buildings Gordium can't read" if unsure else "its only primary building")
                      + more, ("dwelling_units",) + (("primary_buildings",) if unsure else ()) + adu))
    use = values.get("use")
    if use in HOUSES or use == BED_AND_BREAKFAST:
        own = (HOUSES[use] if use in HOUSES else BNB_DWELLING)[2]
        found.append((own + attached_adu, f"the use is {use_words(use)}{more}", ("use",) + adu))
    return max(found, key=lambda f: f[0]) if found else None


def _units_held(why, used, interior) -> dict:
    used["unit_marks"] = unit_marks(interior)["names"]
    return _answer(None, why, ["310.3", "310.4", "R202 DWELLING"] + (["508.5.2"] if "508.5.2" in why else []),
                   used, UNITS_ASK, headline=UNITS_GROUP_CONFLICT)


def _decide(values: dict, building: dict | None, uses=None, place=None, interior=None, passed=frozenset()) -> dict:
    """Which book governs the building's egress (module docstring), with why and the sections behind it. `uses`: the
    place's listed uses (its allowed values), as they are: an empty one is a place that lists none, where every use
    needs review; None (a direct caller giving no list) is every place's (use_names). A use not among them is one
    Gordium can't place (a typo, a use it doesn't know): needs review, never a code (principle 4). `place`: the
    checked place's folder, whose own names (uses.yaml) say each use. `interior`, the description checked: a room
    stating a function or use of care (rooms_show_care) is care here, whatever the care facility fact says, so never
    the Residential Code on an assumed or stated "no one receives care" beside it."""
    names = use_names(place)
    values = values or {}
    # the building block's facts, and any the check's values carry (a host with no interior description may state
    # them as facts); the building block's own stand where both give one
    given = {k: values[k] for k in FACTS if k not in NOT_FOR_DECIDING and k in values}
    block = {**given, **building} if isinstance(building, dict) else given if building is None else building
    if isinstance(block, dict):          # what the work is never decides the book: existing_work.py reads and says it
        block = {k: v for k, v in block.items() if k not in NOT_FOR_DECIDING}
    facts, bad = _given(block)
    used = dict(facts)
    by_hand = BY_HAND
    if bad:
        # every fact of the block that couldn't be read, whether the building block or the check's values sent it
        bad_keys = [k for k in block if k in FACTS and k not in facts] if isinstance(block, dict) else []
        return _answer(None, "; ".join(bad), ["R101.2"], used,
                       f"correct {_marks(bad_keys)} on Project Information" if bad_keys else
                       "correct it on Project Information")
    # the stated groups or use against the dwelling units the rooms' unit marks name (GOD-259): before the architect's
    # choice of the Building Code too, whose rules read the groups
    if UNITS_GROUP_CONFLICT not in passed and (
            why := units_contradiction(values, block if isinstance(block, dict) else None, interior)):
        return _units_held(why, used, interior)
    if facts.get("follows_building_code") is True:
        return _answer(BUILDING, "the architect applies the Building Code to it, as R101.2's exception permits",
                       ["R101.2 exception"], used)
    # a fact the decision reads that the measuring set aside (stated, but contradicting another): never read as
    # unstated, so never the use's own count or an assumed "none" in its place
    aside = dict(values.get(SET_ASIDE)) if isinstance(values.get(SET_ASIDE), dict) else {}
    for k in facts.get("facts_not_sent") or []:         # stated but not sent (a count under its least): unread
        aside.setdefault(k, "stated, but not sent: Gordium can't read what it holds")
    conflicted = [k for k in READS if k in aside]
    if conflicted:
        return _answer(None, "facts this reads are stated but set aside or not sent, so they can't be used ("
                       + "; ".join(f"{k.replace('_', ' ')}: {aside[k]}" for k in conflicted) + ")",
                       ["R202 DWELLING", "R101.2"], used,
                       f"correct the facts that disagree or can't be read ({_marks(conflicted)})")
    # a lot fact of the wrong kind (text for a count, a count under 0): said, never used or read as not stated
    wrong = [k for k in COUNTS if values.get(k) is not None and (type(values[k]) not in (int, float) or values[k] < 0)]
    wrong += [k for k in YES_NO if values.get(k) is not None and type(values[k]) is not bool]
    if wrong:
        return _answer(None, "; ".join(f"the {k.replace('_', ' ')} is {value_words(values[k])}, which Gordium can't "
                                       "read"
                                       for k in wrong), ["R101.2"], used, f"correct {_marks(wrong)}")
    use = values.get("use")
    used["use"] = use
    if not isinstance(use, str) or not use:
        return _answer(None, "the building's use isn't stated", ["R101.2", "101.2 exception 1"], used,
                       f"state the building's use ({MARK['use']})")
    if use not in (set(uses) if uses is not None else names):
        return _answer(None, f"the use {value_words(use)} isn't one Gordium knows: correct {MARK['use']}",
                       ["R101.2"], used, f"correct the use ({MARK['use']})")
    groups = facts.get("occupancy_groups") or []
    if any(g != "R-3" for g in groups) and USE_GROUP_CONFLICT not in passed:
        if use in HOUSES or use == ATTACHED:
            return _answer(None, f"the use is a dwelling the Residential Code can cover, but the occupancy groups "
                           f"stated ({', '.join(groups)}) are the Building Code's", ["R101.2", "101.2"], used,
                           f"correct the use ({MARK['use']}) or the occupancy groups ({MARK['occupancy_groups']})",
                           headline=USE_GROUP_CONFLICT)
        if use in SLEEPING_USES and not any(isinstance(g, str) and g.startswith("R-") for g in groups):
            # a dwelling or lodging use stated with no Group R among its groups (GOD-64: a use changed to a bed and
            # breakfast kept the A-1 set for the use before, and the check ran as Group A-1, its sleeping-room rules
            # never run): the two disagree, so neither decides the book (principle 4)
            return _answer(None, f"the use, {use_words(use, names)}, is one people sleep in, which is Group R "
                           f"(BCNYS 310), but the occupancy groups stated ({', '.join(groups)}) hold no Group R",
                           ["R101.2", "101.2"], used,
                           f"correct the use ({MARK['use']}) or the occupancy groups ({MARK['occupancy_groups']})",
                           headline=USE_GROUP_CONFLICT)
    if any(g != "R-3" for g in groups):
        return _answer(BUILDING, f"a building of Group {', '.join(groups)}, none of the dwellings R101.2 lists (101.2)",
                       ["R101.2", "101.2"], used)
    if use == BED_AND_BREAKFAST:
        # whether it is R202's bed and breakfast dwelling: the one fact Appendix BO's BO108 reads too (Gordium: Bed and
        # breakfast), the building block's over the check's values, two ways or not Yes or No not read (the eval's bug
        # 3: there was no way to say it, so every bed and breakfast was "check by hand")
        bnb = stated_yes_no(building, values, "bed_and_breakfast")
        if bnb is None:
            return _answer(None, "a bed and breakfast is under the Residential Code only as an R202 bed and breakfast "
                           "dwelling (an owner-occupied conversion of a one-family dwelling, not more than ten transient "
                           "lodgers and five bedrooms for them)", ["R101.2 item 4", "R202 BED AND BREAKFAST DWELLING"],
                           used, f"say whether it is an R202 bed and breakfast dwelling ({MARK['bed_and_breakfast']})")
        if bnb is False:
            # not R202's: none of the dwellings R101.2 lists; the Building Code, which R101.2's exception permits for any
            # of them anyway, so never kinder than the Residential Code would be
            return _answer(BUILDING, "a bed and breakfast stated not to be an R202 bed and breakfast dwelling (an "
                           "owner-occupied conversion of a one-family dwelling, not more than ten transient lodgers and "
                           "five bedrooms for them), so none of the dwellings R101.2 lists (101.2)",
                           ["R101.2 item 4", "R202 BED AND BREAKFAST DWELLING", "101.2"], used)
        used["bed_and_breakfast"] = True
        # R202's is "resulting from a conversion of a one-family dwelling": stated beside a new building, or beside a
        # use stated no conversion, it may be a lodging house built new (R101.2 item 6, its own conditions): neither
        # read (review round 1 of the bed and breakfast PR)
        new = stated_yes_no(building, values, "existing_building_work") is False
        unconverted = values.get("conversion") is False
        # nor beside groups before a change of occupancy (Gordium: Previous occupancy groups) other than Group R-3 alone,
        # a one-family dwelling's, or that can't be read (an empty list too): what was converted may not have been a
        # one-family dwelling (merge train 6's review: a former restaurant and office, or a restaurant below a house,
        # stated, the Residential Code was decided all the same); an open question for the architects
        # (docs/questions_for_architects.md 4.14): until answered, a person's check
        def one_family(groups) -> bool:
            got, bad = _given({"previous_occupancy_groups": groups})
            read = got.get("previous_occupancy_groups")
            return not bad and isinstance(read, list) and bool(read) and all(g == "R-3" for g in read)
        before = [d["previous_occupancy_groups"] for d in (building, values)
                  if isinstance(d, dict) and d.get("previous_occupancy_groups") is not None]
        not_one_family = any(not one_family(b) for b in before)
        if new or unconverted or not_one_family:
            said = " and ".join(w for w, on in (
                ("the building is stated new", new),
                (f"the use is stated no conversion ({MARK['conversion']})", unconverted),
                (f"the groups before the change of occupancy ({MARK['previous_occupancy_groups']}) aren't Group R-3 "
                 "alone, a one-family dwelling's, or can't be read", not_one_family)) if on)
            fix = " or ".join([MARK["bed_and_breakfast"]] + ([MARK["existing_building_work"]] if new else [])
                              + ([MARK["conversion"]] if unconverted else [])
                              + ([MARK["previous_occupancy_groups"]] if not_one_family else []))
            return _answer(None, "stated an R202 bed and breakfast dwelling, which results \"from a conversion of a "
                           f"one-family dwelling\", but {said}", ["R202 BED AND BREAKFAST DWELLING", "R101.2 item 4",
                                                                  "R101.2 item 6"], used, f"correct {fix}",
                           headline=BNB_CONFLICT)
    if by_use(use) == BUILDING:
        return _answer(BUILDING, f"its use ({use_words(use, names)}) is none of the dwellings R101.2 lists (101.2: every "
                       "other building)", ["R101.2", "101.2"], used)
    # a dwelling R101.2 can cover: each condition it sets, and how many dwelling units the building holds
    stated_care = values.get("care_facility") is True or facts.get("care_facility") is True
    rooms = care_rooms(interior)
    if stated_care or rooms:
        if stated_care:
            used["care_facility"] = True
        where = ""
        if rooms and not stated_care:      # the rooms say it, not the fact: named, so a mislabelled room is found
            used["care_rooms"] = rooms
            where = (f" (the room{'s' if len(rooms) > 1 else ''} {', '.join(rooms)} state{'' if len(rooms) > 1 else 's'} "
                     "a function or use of care, Gordium: Function or Use: correct it if it isn't care)")
        return _answer(None, "people outside the household receive care here" + where + ": five or fewer may stay under "
                       "the Residential Code only as 308.2.4 or 310.4.1 allow (with a sprinkler system), more are a "
                       "Building Code occupancy", ["308.2.4", "310.4.1"], used, by_hand)
    if values.get("home_occupation") is True:
        used["home_occupation"] = True
        return _answer(None, "a home occupation is planned: a unit whose significant part is a business run by the "
                       "tenant is a live/work unit, under the Residential Code only in a townhouse (R101.2 item 5)",
                       ["R101.2 item 5", "202 LIVE/WORK UNIT"], used, by_hand)
    rooms = values.get("rooms_let_for_profit")
    if type(rooms) in (int, float) and rooms > 0:
        used["rooms_let_for_profit"] = rooms
        return _answer(None, f"{value_words(rooms)} rooms let for profit: a lodging house is under the Residential Code only "
                       "owner-occupied with five or fewer guestrooms and a P2904 sprinkler system (R101.2 item 6)",
                       ["R101.2 item 6", "310.4.2"], used, by_hand)
    # an accessory dwelling unit on the lot: in or on the building it is one more of the building's dwelling units.
    # Its facts agree or the decision needs review: a kind or a count said without the ADU (or with "none") is never
    # read as no ADU (review rounds 2 and 5); a count of none says none
    adu, detached, many = (values.get("accessory_dwelling_unit"), values.get("adu_detached"),
                           values.get("adus_on_parcel"))
    if adu is None and many == 0 and detached is None:
        adu = False                                    # "0 ADUs on the parcel": none, stated
    if adu is not True and (detached is not None or (many is not None and many > 0)):
        said = " and ".join(x for x in ("whether it is detached" if detached is not None else "",
                                        f"{value_words(many)} on the parcel" if many is not None and many > 0 else "") if x)
        return _answer(None, f"the accessory dwelling unit's facts ({said}) are stated, but "
                       + ("not that there is one" if adu is None else "so is that there is none") +
                       ": in or on the building it would be one more of its dwelling units (R202 DWELLING: one or two)",
                       ["R202 DWELLING", "R101.2 item 2"], used,
                       f"say whether an accessory dwelling unit is on the lot ({MARK['accessory_dwelling_unit']})")
    if adu is True and many is not None and many < 1:
        if ADU_COUNT_CONFLICT in passed and groups:
            return _as_confirmed(groups, used)
        return _answer(None, "an accessory dwelling unit is stated, and so is that none is on the parcel",
                       ["R202 DWELLING"], used, f"correct the ADU facts ({MARK['accessory_dwelling_unit']}, "
                                                f"{MARK['adus_on_parcel']})", headline=ADU_COUNT_CONFLICT)
    if adu is True and detached is None:
        return _answer(None, "an accessory dwelling unit is on the lot and whether it is detached isn't stated: in or "
                       "on the building it is one more of its dwelling units (R202 DWELLING: one or two)",
                       ["R202 DWELLING", "R101.2 item 2"], used,
                       f"say whether the accessory dwelling unit is detached ({MARK['adu_detached']})")
    # more than one ADU on the parcel: ADU detached describes one, and any other may be in or on the building, one
    # more of its units each (review round 4): needs review
    if adu is True and many is not None and many > 1:
        used["adus_on_parcel"] = many
        return _answer(None, f"{value_words(many)} accessory dwelling units are on the parcel, and whether each is detached isn't "
                       "known (ADU detached describes one): each in or on the building is one more of its dwelling "
                       "units, and more than two in one building is Group R-2 (R202 DWELLING, 310.3)",
                       ["R202 DWELLING", "310.3"], used,
                       f"say how many accessory dwelling units are on the parcel ({MARK['adus_on_parcel']}) and whether "
                       "each is detached (or correct the count: Ithaca allows one per parcel, §325-28C(1))")
    attached_adu = adu is True and values.get("adu_detached") is False
    used["attached_adu"] = attached_adu
    if attached_adu and use == BED_AND_BREAKFAST:
        # R202's bed and breakfast dwelling is a converted one-family dwelling; with a second unit attached it is
        # neither that nor plainly R101.2 item 2's two-family dwelling (review round 1 of the bed and breakfast PR)
        return _answer(None, "an R202 bed and breakfast dwelling (a converted one-family dwelling) with an accessory "
                       "dwelling unit attached: two dwelling units in one building, which R202's definition doesn't "
                       "settle", ["R202 BED AND BREAKFAST DWELLING", "R202 DWELLING", "R101.2 item 4"], used, by_hand)
    if use == ATTACHED:
        units = values.get("attached_units_in_building")
        used["attached_units_in_building"] = units
        if type(units) is not int:
            return _answer(None, "an attached one-family dwelling, the units of the whole attached building not stated",
                           ["R101.2 item 3", "R202 TOWNHOUSE"], used,
                           f"state the units in the whole attached building ({MARK['attached_units_in_building']})")
        if units < 2:
            if USE_UNITS_CONFLICT in passed and groups:
                return _as_confirmed(groups, used)
            return _answer(None, f"an attached one-family dwelling, but {units} unit in the whole attached building is "
                           "stated", ["R101.2 item 3", "R202 TOWNHOUSE"], used,
                           f"correct the use ({MARK['use']}) or the units ({MARK['attached_units_in_building']})",
                           headline=USE_UNITS_CONFLICT)
        lot_units, building_units = 1, units + (1 if attached_adu else 0)
    else:
        what, item, n = HOUSES[use] if use in HOUSES else BNB_DWELLING
        lot_units = 2 if use == "two_family" else 1
        building_units = n + (1 if attached_adu else 0)
        # the units of the whole building stated beside a house's use: they must be the use's own (review round 6:
        # a count read only for an attached use was ignored for the others)
        stated_building = values.get("attached_units_in_building")
        if stated_building is not None and stated_building != n:
            used["attached_units_in_building"] = stated_building
            if USE_UNITS_CONFLICT in passed and groups:
                return _as_confirmed(groups, used)
            return _answer(None, "the use is " + chosen_use_words(use, f"{n} dwelling unit{'s' if n > 1 else ''} "
                                                                  "in the building", names) + " but "
                           f"{value_words(stated_building)} units in the whole attached building are stated",
                           ["R202 DWELLING", "R101.2"], used,
                           f"correct the use ({MARK['use']}) or the units ({MARK['attached_units_in_building']})",
                           headline=USE_UNITS_CONFLICT)
    # the dwelling units stated for the lot agree with the use, whatever the use word: Ithaca's dwelling_units leaves
    # an ADU out (its own fact, as the occupant counts read it: measure.py fact_conflicts; the mark's tooltip says so),
    # so only the use's own count agrees; one more beside a stated ADU may or may not count it in: needs review
    stated = values.get("dwelling_units")
    if type(stated) in (int, float) and stated != lot_units:
        used["dwelling_units"] = stated
        if USE_DWELLING_UNITS_CONFLICT in passed and groups:
            return _as_confirmed(groups, used)
        return _answer(None, "the use is " + chosen_use_words(use, f"{lot_units} dwelling unit"
                                                              f"{'s' if lot_units > 1 else ''} on the lot", names) + " "
                       f"but {value_words(stated)} dwelling units are stated" + (
                           ", which may or may not count the accessory dwelling unit in (Gordium: Dwelling units leaves "
                           "it out)" if adu is True and stated == lot_units + 1 else ""),
                       ["R202 DWELLING", "R101.2"], used,
                       f"correct the use ({MARK['use']}) or the dwelling units ({MARK['dwelling_units']}, an accessory "
                       "dwelling unit not counted)", headline=USE_DWELLING_UNITS_CONFLICT)
    used["building_units"] = building_units
    if use == ATTACHED and units >= 3:
        if attached_adu:
            return _answer(None, f"{units} attached units, one with an accessory dwelling unit: a townhouse unit is "
                           "\"a single-family dwelling unit\" (R202), and whether one holding an accessory dwelling unit "
                           "is one is a person's check", ["R101.2 item 3", "R202 TOWNHOUSE UNIT"], used, by_hand)
        if facts.get("townhouse_units") is None:
            return _answer(None, f"{units} attached units: a townhouse only if each is a townhouse unit (R202: from "
                           "foundation to roof, a yard or public way on two sides, a separate means of egress)",
                           ["R101.2 item 3", "R202 TOWNHOUSE UNIT"], used,
                           f"say whether every unit is a townhouse unit ({MARK['townhouse_units']})")
        if facts["townhouse_units"] is False:
            if GROUP_UNITS_CONFLICT not in passed and (held := _r3_beside(
                    groups, units, f"{units} attached units that are not townhouse units are stated, one building",
                    used, ("attached_units_in_building",))):
                return held
            return _answer(BUILDING, f"{units} attached units that are not townhouse units (R202), so none of the "
                           "dwellings R101.2 lists", ["R101.2 item 3", "R202 TOWNHOUSE UNIT", "101.2"], used)
        what, item, n = f"a townhouse of {units} townhouse units", "R101.2 item 3", None
    elif building_units >= 3:
        if GROUP_UNITS_CONFLICT not in passed and (held := _r3_beside(
                groups, building_units, f"the facts stated give {building_units} dwelling units in one building"
                + (" (an accessory dwelling unit among them)" if attached_adu else ""), used,
                ("use", "accessory_dwelling_unit", "adu_detached") if attached_adu else
                ("use", "attached_units_in_building"))):
            return held
        return _answer(BUILDING, f"{building_units} dwelling units in one building"
                       f"{' (an accessory dwelling unit among them)' if attached_adu else ''}: more than the one or two "
                       "of a dwelling (R202) and not a townhouse, so a Group R-2 building (310.3)",
                       ["R202 DWELLING", "310.3"], used)
    elif building_units == 2:
        what, item, n = ("a two-family dwelling" + (" (the house and its attached accessory dwelling unit)" if
                                                    attached_adu and use != "two_family" else
                                                    " (two attached units in one building)" if use == ATTACHED else
                                                    "" if use == "two_family" else
                                                    " (two semi-detached units in one building)"),
                         "R101.2 item 2", 2)
    # R101.2 covers its dwellings only "with a separate means of egress", and R202 TOWNHOUSE UNIT "has a separate means
    # of egress" (review round 7: it was read for two units only): said No, never the Residential Code
    egress = facts.get("separate_means_of_egress")
    if egress is False and n != 2:
        return _answer(None, f"{what}, but its means of egress is stated not to be separate: R101.2 covers its "
                       "dwellings only \"with a separate means of egress\""
                       + (", and a townhouse unit \"has a separate means of egress\" (R202)" if n is None else ""),
                       [item, "R101.2"] + (["R202 TOWNHOUSE UNIT"] if n is None else []), used,
                       f"correct {MARK['separate_means_of_egress']}" + (f" or {MARK['townhouse_units']}" if n is None
                                                                       else ""),
                       headline=EGRESS_CONFLICT if n is None else None)
    # townhouse units said of a building that isn't three or more attached units: no townhouse (R202 TOWNHOUSE)
    if facts.get("townhouse_units") is True and n is not None:
        return _answer(None, f"{what}, but its units are stated to be townhouse units: a townhouse is \"a building that "
                       "contains three or more attached townhouse units\" (R202)", [item, "R202 TOWNHOUSE"], used,
                       f"correct the use ({MARK['use']}) or {MARK['townhouse_units']}", headline=USE_TOWNHOUSE_CONFLICT)
    # Gordium's reading of what wasn't stated (decision 2a), each said as a reading to confirm: none of the uses
    # beyond the dwelling, no ADU, the use's own dwelling units, and beside a stated ADU only that one
    unstated = lambda k: values.get(k) is None and facts.get(k) is None
    assumed = [k for k in ("care_facility", "home_occupation", "rooms_let_for_profit") if unstated(k)]
    assumed += ["accessory_dwelling_unit"] if adu is None else []
    assumed += ["dwelling_units"] if unstated("dwelling_units") else []
    assumed += ["adus_on_parcel"] if adu is True and many is None else []
    used["assumed"] = assumed
    words_of = dict(ASSUMED)
    assumes = [words_of[k] for k in assumed]
    cites = [item]
    if n == 2:
        egress = facts.get("separate_means_of_egress")
        if egress is None:
            return _answer(None, f"{what}: the Residential Code covers it only where each unit has a separate means of "
                           f"egress ({item})", cites, used,
                           f"say whether each unit has a separate means of egress ({MARK['separate_means_of_egress']})")
        if egress is False:
            return _answer(BUILDING, f"{what} whose units don't each have a separate means of egress ({item}): a "
                           "Group R-3 building (310.4)", cites + ["310.4"], used)
    most, where = stories_bound(values, facts)
    used["stories_above_grade_plane"] = most
    ask = (f"state the building's stories above grade plane ({MARK['stories_above_grade_plane']}, as R202 STORY "
           "ABOVE GRADE PLANE counts them)")
    if most is None:
        return _answer(None, f"{what}, its stories above grade plane not known (R101.2: not more than three)",
                       cites + ["R101.2", "R202 STORY ABOVE GRADE PLANE"], used, ask)
    if most > 3:
        if "stories_above_grade_plane" in facts:
            return _answer(BUILDING, f"{what} of {most} stories above grade plane, more than R101.2's three",
                           cites + ["R101.2", "101.2"], used)
        return _answer(None, f"{what}: Ithaca's count could be {most} stories, and a habitable attic Ithaca counts may not be a "
                       "story above grade plane (R316.3's exceptions)", cites + ["R101.2", "R316.3"], used, ask)
    odd = unread_marks(interior)
    # a room's function or use Gordium can't read may be one of care: it only ever keeps a building out of the
    # Residential Code, so it is read last, where nothing else has settled the book (the Building Code's own answers
    # above stand: review of fix/room-fields-normalised)
    if odd:
        named = ", ".join(f"{name} ({key} {value!r})" for name, key, value in odd)
        return _answer(None, f"the room{'s' if len(odd) > 1 else ''} {named} state{'' if len(odd) > 1 else 's'} a "
                       "function or use Gordium can't read (none of the listed words, Gordium: Function or Use: correct "
                       "it), so whether people outside the household receive care here isn't known: five or fewer may "
                       "stay under the Residential Code only as 308.2.4 or 310.4.1 allow, more are a Building Code "
                       "occupancy", ["308.2.4", "310.4.1"], used, by_hand)
    said = (f"; Gordium assumes {_joined(assumes)} (not stated): if any is so, say it "
            f"({', '.join(MARK[k] for k in assumed)})" if assumes else "")
    return _answer(RESIDENTIAL, f"{what}, {most} stories above grade plane at most ({where}) ({item}){said}",
                   cites + ["R101.2", "R202 STORY ABOVE GRADE PLANE"], used, assumes=assumes)


def _joined(words: list[str]) -> str:
    return words[0] if len(words) == 1 else ", ".join(words[:-1]) + " and " + words[-1]
