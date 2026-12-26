"""The Building Code's occupant loads from each room's stated function (2025 BCNYS 1004.5 and Table 1004.5; section group
3 of docs/decisions/2026-11-23_ny_building_egress_all_occupancies.md): plain arithmetic over the route measuring's
areas and the frozen table of occupant load factors the rulebook keeps
(new_york_state_building/5_building_code_rules/drafted/records/occupant_load_factors.yaml, every factor quoted from
its row of Table 1004.5 and checked against the page images' second reading by rule_format's tests). No AI.

    apply(parts, description, factors, building) -> parts   (the same parts, occupant loads filled where they can be)

A room states its function (`function`, one of the table's ids: docs/interior/interior_description_format.md). The
area is the room's inside its walls (`space_floor_area`):
- a function with a **net** factor: area / factor, one value;
- a **gross** factor, the room's own load: two readings (the coordinator's decision, 2026-11-23: pass only if both
  pass): the room's own area / factor, Gordium's reading, to confirm (docs/research/2026-12-21_floor_area_readings.md
  §1b), and that area grossed up by the story's share of what no net room holds (202 FLOOR AREA, GROSS: within the
  exterior walls, without deduction for corridors, stairways, closets, interior walls), i.e. its area x (the story's
  gross floor area - the net rooms' areas) / (the gross rooms' areas), / factor, shown beside it.
- a **story's** load: one count (research note §1a, _story_law: the law's with one gross use and no net-factor rooms; with
  them, Gordium's conservative reading, the most people the split can give, so a pass on it is never kinder than the
  law's): every room's own area / its factor, plus
  the area outside every room (corridors, stairs, walls) at the densest gross factor on the story; a story of
  net-factor rooms only adds none.
1004.5.1 lets a design take more occupants, up to one per 7 sq ft: unless the building states it takes no increase
(`occupant_load_increased: false`), a room's upper reading is at least the area / 7, and a story's load is two
readings, the law's count and the increased one (`occupant_load_increase`): its whole floor at 7, so where the
story's gross floor area isn't measured (no outline drawn or read) only its lower reading is given (GOD-197).

A room that is itself an exit, a corridor, or a closet or toilet with no function stated holds no occupant load of
its own (202 FLOOR AREA, NET leaves closets and toilet rooms out; a gross factor's own area takes them in). An
accessory storage room is not one of them: Table 1004.5 gives it a factor of its own (300 gross), so with no function
stated it is a room like any other (review of group 3, 2026-11-24: on a story of net rooms only, its people would
otherwise be dropped). Any other room with no function, or a
function the table sends elsewhere (fixed seating, 1004.6; concentrated business, 1004.8; bowling centers; malls,
402.8.2), leaves its load, and its story's, not measured: never a guess. A room others egress through (1004.2:
`pass_through: true`, or one a closet, storeroom or toilet is served through, the routes' `served_through`, where
that room has an occupant load of its own or one not worked out), or one the routes find others on its story pass
through, carries their loads too (GOD-130, _passed_loads: summed as a door's are; never another story's, 1004.2.3);
where who passes isn't known, or the story's routes aren't measured, it is left not measured. A room the description marks a corridor is never a space; a function stated on one, or on a space that is
itself an exit, leaves its story's load not measured (said, never dropped). Stories are not added together (1004.2.3).
A corridor's load (section group 4: Table 1020.3) is two readings, none and the whole story's, only where the
building states no other level's occupants reach its corridors (`other_level_egress_into_corridors: false`), else not
worked out (_corridor_loads).

Where a space's or story's load isn't worked out (a room's function not stated, a room others pass through), it
still has a ceiling: no occupant can take less than the densest factor Table 1004.5 gives (one per 5 sq ft net,
standing space), so a story the building states has no area counted by seats, lanes or actual load, no occupied
outdoor areas and no mezzanine can't hold more than its floor area / 5 (_bounds;
docs/decisions/2026-11-26_occupant_load_upper_bound.md proves it from the law, with the facts it needs stated). The
ceiling is given as the part's `bounds`; a rule settles on it only where the law's words are provably the same for
every load from none up to it (rule_format.parts.rows), so it never decides a rule a load under it could decide
otherwise.
"""

import math
import re

from design_checker.code_scope import ASSEMBLY_FUNCTIONS, ASSEMBLY_LIKE_FUNCTIONS
from design_checker.outline_areas import MANY_OUTSIDE, ONE_OUTSIDE, named   # one naming of the rooms outside (GOD-173)
from model_measurement.routes import EXIT_STAIR_BELOW, ROOMS_BEYOND, ROOMS_ON_NO_STORY, ROOMS_OUTSIDE, ROOMS_OVERLAP, \
    ROUTES_NOT_MEASURED, STORIES_FLOOR_UNREAD, STORIES_PENTHOUSE, STORIES_SHORT, UNLISTED_LEVEL, WAY_IN_BELOW, \
    WAY_IN_GROUND_REFUSED, WAY_IN_UNPROVEN
from model_measurement.routes.floor import function_of
from model_measurement.routes.stops import STOPS
from rule_format import figures, parts as part_rules
from rule_format.rulebook import load

# the routes' own words in a door's other levels (no level of the model's: none to mark Gordium: Not a story)
ROUTES_NOTES = (UNLISTED_LEVEL, WAY_IN_UNPROVEN, WAY_IN_BELOW, WAY_IN_GROUND_REFUSED, STORIES_SHORT, STORIES_PENTHOUSE,
                STORIES_FLOOR_UNREAD)

SUPPORT_USES = ("corridor", "closet", "toilet")   # no load of their own unless a function says (202 NET FLOOR AREA)
QUESTION = "occupant_load_area"
LOWER, UPPER = "room_area", "grossed_up_or_increased"   # a room's own load: its own area is Gordium's reading
# a story's load (_story_law): one count by law; two readings only where 1004.5.1's increase isn't stated not taken
INCREASE_QUESTION, AS_TABLE, INCREASED = "occupant_load_increase", "as_table", "increased"
INCREASE_TAKEN = "occupant_load_increase_taken"   # the same two readings where the building states it takes it
# a story with net-factor rooms beside a gross use (research note §1a, class B): Gordium's conservative reading, to
# confirm (review round 5 of #602: it was said as the law's count); its words are parts.question_words', TO_CONFIRM
STORY_COUNT, REST_AT_GROSS = "story_occupant_load_count", "rest_at_gross"
# two gross factors at different factors (§1c, round 6 of #602): the shared area at the denser, Gordium's reading too
TWO_GROSS, DENSER = "story_occupant_load_two_gross", "denser_factor"
# a room's function is the architect's to set, on the room mark Revit gives it (Gordium: Function, rooms[].function:
# PR #191), so the panel asks for that mark (ui_data: "Set the room's function"), never for an occupant load to mark
FUNCTION_FIELD = "rooms[].function"
FUNCTION_ROOMS = "room_ids_without_function"   # a story's `more`: the rooms its function ask is set on (never its level)
FUNCTIONS_ONLY = "only_functions_wait"         # a story's `more`: true where its load waits on those functions alone
FUNCTION_STATED = "set the room's Table 1004.5 function (the room mark Gordium: Function)"
NOT_GIVEN = "the room's function (Table 1004.5) isn't stated, so its occupant load isn't worked out: " + FUNCTION_STATED
# the same words for a load Gordium (or a person) must work out and no mark carries (round 6): a room others pass
# through (their loads aren't summed yet), a function the table sends elsewhere; asked by hand, never as a model fix
LOAD_STATED = STOPS["stated_not_given"].format(what="the room's occupant load, worked out by hand")
STORY_STATED = STOPS["stated_not_given"].format(what="the story's occupant load, worked out by hand")
UNKNOWN = "the room's function {f!r} is none of Table 1004.5's (docs/interior/interior_description_format.md)"
ELSEWHERE = "the function {f} takes its occupant load from {where}, not a factor: " + LOAD_STATED
THROUGH = ("other rooms' egress passes through it (1004.2: their occupant loads add to its own), which isn't summed "
           "yet: ") + LOAD_STATED
SERVED = ("{names} egress{es} through it (1004.2: {their} occupant load adds to its own), which isn't summed yet: "
          + LOAD_STATED)
# a room others pass through, its load summed with theirs (GOD-130, _passed_loads); its most as _door_bounds works it
# out: the larger of its rooms at 7 with the floor outside them at 7 and the story's floor averaged at 7, never "up to"
# the averaged figure (it may be more), and the net rooms' floor outside said too (cold review of #677's merge fixes);
# a room whose own factor is denser than 7 (standing space, 5 net) at its own (_door_bounds; its skeptic)
MOST_AT_7 = ("where 1004.5.1's increase isn't ruled out, at one occupant per 7 sq ft (or a room's own factor where "
             "denser) with the story's area outside every room at 7 as theirs, or, where higher, the story's whole floor at 7 less the rooms they don't include at "
             "their Table 1004.5 loads; where it is ruled out, at their own factors with, where a gross factor counts "
             "it, the story's area outside every room as theirs")
PASSED_READINGS = ("given as two readings ({low}, its own with the rooms whose every way out passes through it ({must}), "
                   "at their least; {high}, with every room whose way out may ({names}), at their most: " + MOST_AT_7
                   + "): 1004.2's cumulative "
                   "occupant load: a rule reading it complies only if it complies at the most, fails only if it fails "
                   "at the least")
# the same where the same rooms pass at either end (`who` False: none who may pass and needn't brings anyone) and one
# of them brings someone (with none loaded, PASSED_OWN_READINGS): the two figures differ only by 1004.5.1's increase
# not ruled out or a gross factor's share of the story, so the readings say that, never who passes (GOD-190)
PASSED_SAME_READINGS = ("given as two readings ({low}, its own with the rooms whose way out passes through it ({must}), "
                        "at their least; {high}, the same rooms at their most: " + MOST_AT_7
                        + "): 1004.2's cumulative occupant load: a rule reading it complies "
                        "only if it complies at the most, fails only if it fails at the least")
PASSED_OWN_READINGS = ("given as two readings ({low}, its own at its least; {high}, at its most: where 1004.5.1's "
                       "increase isn't ruled out, at one occupant per 7 sq ft (or its own factor where denser) with "
                       "the story's area outside every room at 7, or, where higher, the story's whole floor at 7 less the other rooms at their Table "
                       "1004.5 loads; where it is ruled out, at its own factor with, where its gross factor counts it, "
                       "the story's area outside every room): a rule reading it complies only if it complies at the most, "
                       "fails only if it fails at the least")   # (review round 5 of #598: the most's cause, said)
# a room with a load of its own, marked or served through, where who passes through it isn't known: an aside to its
# own words (_passed_loads), so its sum isn't worked out (permit_sheets/building.py: its own load only, NEEDS REVIEW)
PASSED_UNKNOWN = "1004.2: others' egress may pass through it, adding to its own, and who isn't known: "
PASSED_OPEN = ("other rooms' egress passes through it (1004.2: their occupant loads add to its own), and the sum isn't "
               "worked out ({why})")
# a room's cumulative load's two readings (_passed_loads): their own names, never the room's own area readings'
PASSED_QUESTION, PASSED_MUST, PASSED_MAY = "room_occupants_passing", "rooms_that_must_pass", "rooms_that_may_pass"
# and their names where the same rooms pass at either end (`who` False, GOD-190): what separates them is the factors
PASSED_SAME_QUESTION, PASSED_LEAST, PASSED_MOST = "room_occupants_passing_same_rooms", "at_their_least", "at_their_most"
# a room whose load is 1004.2's sum with others': its own load alone (`more`), which a story's sum of its rooms adds
# (permit_sheets/building.py), never the sum, which already holds the rooms passing through it (review round 1, finding 1)
PASSED_OWN = "own_occupant_load_before_1004_2"
STORY_OPEN = "a room on the story has no occupant load worked out ({names}), so the story's isn't either"
# where a room is open for want of a stated function, the story's words ask for that function (the room mark: the
# panel's one "Set the room's function" card, selecting the rooms, never the story's level); where one is open for a
# function the table sends elsewhere, the story's load is by hand, in the routes' words (working that room's out is
# what settles the story's, whatever else is open); where every open room is so for the model's sake (its floor
# area, a function no table row has), a model fix (rounds 5, 7, 8 and 14; a room passed through or served through
# holds its own load in the story's sum, never open)
STORY_FUNCTION = ": " + FUNCTION_STATED
EXIT_FUNCTION = ("{name} is itself an exit (a door into it is an exit enclosure's or passageway's), yet states "
                 "the function {f!r}: an exit holds no occupant load of its own, so which it is isn't known")
IS_EXIT = ("it is itself an exit (an exit stair's enclosure, an exit passageway): it holds no occupant load of its own, "
           "so a rule that reads one for it is a person's check: ") + LOAD_STATED
EXIT_STAIR_ROOM = ("it is the exit stair's own enclosure where the stair discharges (it lies within {above}, an exit "
                   "stair's room on another story, and a flight stands in it): an interior exit stairway is used for "
                   "nothing but egress and circulation (1023.1), so it holds no occupant load of its own, and the "
                   "occupants coming down it are counted on the doors after it; a rule that reads one for it is a "
                   "person's check: ") + LOAD_STATED
_vestibule = "vestibule"   # Gordium: Function Vestibule, a room only a way out behind an exit stair
VESTIBULE_LOAD = ("a vestibule (Gordium: Function Vestibule) is a way out only, holding no occupant load of its own, as "
                  "a corridor holds none (202 FLOOR AREA, NET leaves such areas out), so a rule that reads one for it "
                  "is a person's check: ") + LOAD_STATED
NO_LOAD = ("a {use} with no function stated holds no occupant load of its own (202 FLOOR AREA, NET leaves closets and "
           "toilet rooms out), so a rule that reads one for it is a person's check: ") + LOAD_STATED   # never the
# Function mark, which Revit's tooltip says to leave blank on a closet or toilet (round 14)
STORY_NONE = ("no room on the story holds an occupant load of its own (its spaces are exits, closets or toilets): "
              + STORY_STATED)
# a story with no room drawn at all (a level the architect states holds none, or one holding only a deck: review round 3
# of the no-rooms fix): none of its spaces is an exit, closet or toilet, so it says what it is
STORY_EMPTY = "no indoor room is drawn on the story, so no occupant load of its own is worked out from its rooms: " + STORY_STATED
GROSS_NOT_MEASURED = "the story's gross floor area isn't measured, so the gross-function rooms' share of it can't be"
FLOOR_NOT_MEASURED = "the story's gross floor area isn't measured"   # (a story with no gross-function room: #677 r1)
# GOD-172: a room the story's inner outline doesn't hold isn't in its gross floor area, so the area left outside every
# room reads too small (a door's most, and the gross rooms' share, would undercount): neither is worked out
ROOMS_OUTSIDE_WORDS = ("{who} ({names}) {lie} partly or wholly outside the story's inner outline (its exterior walls' "
                       "inside faces), so the story's gross floor area doesn't take {them} in and the gross-function rooms' "
                       "share of it can't be worked out")
# the same where no room on the story has a gross factor (classrooms: net): what isn't worked out is the reading of the
# whole floor at 1004.5.1's 7 sq ft per occupant, from that area (#629's review round 1)
ROOMS_OUTSIDE_NET_WORDS = ("{who} ({names}) {lie} partly or wholly outside the story's inner outline (its exterior "
                           "walls' inside faces), so the story's gross floor area doesn't take {them} in and the whole floor's "
                           "reading at one occupant per 7 sq ft (1004.5.1's increase, where it isn't ruled out) can't "
                           "be worked out from it")
# GOD-194: floor two rooms' outlines both take in is in each room's area, so the area left outside every room reads short
# by it and whose factor it is can't be told: neither the gross rooms' share nor the story's count is worked out (the
# story's lower reading only, from each room's area less what it shares)
ROOMS_OVERLAP_WORDS = ("the rooms {names} overlap one another (floor drawn inside more than one room's outline), "
                       "so whose floor that is, and the story's area outside every room, can't be told: the "
                       "story's occupant load{share} can't be worked out until they are drawn apart")
NO_STORY_OVERLAP = ("{what} {names}, which no story holds, may lie on this one, over its rooms, so the story's "
                    "occupant load{share} can't be worked out until {it} placed on a level")
NO_STORY_WHAT = {1: ("the room or enclosed space", "it is"), 2: ("the rooms or enclosed spaces", "they are")}
OVERLAP_SHARE = " and the gross-function rooms' share of its floor"   # (where a room on the story has a gross factor)
LEAST = "occupant_load_least"   # a `more` key: an overlapping room's least, its area less the floor it shares (GOD-194)
# GOD-197: a story whose gross floor area isn't measured, where 1004.5.1's increase isn't ruled out: the whole floor's
# reading at 7 sq ft isn't known (the rooms' areas leave out the corridors, stairs and walls)
NO_FLOOR_AT_SEVEN = ("the story's gross floor area isn't measured, so the whole floor's reading at one occupant per 7 sq "
                     "ft (1004.5.1's increase, which the building doesn't state it doesn't take) can't be worked out")
# GOD-201: the floor 1004.5.1's 7 sq ft limit is counted over: occupiable space is the rooms people use, and whether
# the limit may be averaged over a story is open (docs/research/2026-12-24_increased_occupant_load_floor.md), so a
# story's most takes its whole floor at 7, and a door's (or a passed-through room's) its rooms and the whole floor
# outside them at 7, whatever its rooms' factors: Gordium's reading, said to confirm beside the story's, the door's
# and the passed room's rows (a corridor's and another story's door: not yet, GOD-203)
FLOOR_AT_SEVEN = "occupant_load_increase_floor"
# a door (or passed-through room) serving only some of its story's rooms, the increase not ruled out (GOD-201, review
# round 1 of #677): were the 7 sq ft limit averaged over the story (open), the rooms it serves could hold the story's
# whole floor at 7 less the rooms it doesn't serve at their Table 1004.5 loads; never a pass from less (principle 4)
FLOOR_AVERAGED = "occupant_load_increase_averaged"
FLOOR_AVERAGED_TAKEN = "occupant_load_increase_averaged_taken"   # (the building states it takes it: round 2 of #677)
# the averaged words' question, as said beside a row (both forms): how the permit sheets know the reading
FLOOR_AVERAGED_QUESTION = "whether 1004.5.1's limit of one occupant per 7 sq ft may be averaged over the story"
DOOR_FLOOR_UNKNOWN = ("its most at 1004.5.1's increase, which the building doesn't rule out, takes the story's floor "
                      "at one occupant per 7 sq ft (less the rooms it doesn't serve; a room's own: the other rooms), "
                      "and that floor isn't known ({why})")
DOOR_FLOOR_PHRASE = "and that floor isn't known ("   # (in both forms: _room_words asks nothing by hand of it, r3)   # (a door's, a passed room's, and a room's own: review round 2 of #677)
DOOR_FLOOR_UNKNOWN_TAKEN = DOOR_FLOOR_UNKNOWN.replace("which the building doesn't rule out", "which the building "
                                                      "states it takes")   # (its card isn't asked again)
NO_FLOOR_AT_SEVEN_TAKEN = NO_FLOOR_AT_SEVEN.replace("doesn't state it doesn't take", "states it takes")  # (review 1)
# sq ft: how far the story's rooms (inside its inner outline) may add up past its gross floor area and still fit in it
# (GOD-205). The rooms' outlines and the story's inner outline are read apart, so their areas can differ by a hair where
# they share an edge (7,030 sq ft of rooms on a floor of 7,029.9999 blanked every share). A chosen bound, 1/256 sq ft
# (about half a square inch): at Table 1004.5's densest factor (5 sq ft a person, standing space) it moves a count by
# under a thousandth of a person, and an overlap or overflow any wider is rooms truly overflowing the floor (AREAS_OVER).
# Within it the floor is taken as the rooms' (the larger), so no figure is fewer people than the measured floor gives
FITS_SLACK = 1 / 256
AREAS_OVER = ("the story's rooms add up to more than its gross floor area (inside its exterior walls), so the "
              "gross-function rooms' share of it can't be: a room's outline may overlap another's or the walls")
AREAS_OVER_NET = AREAS_OVER.replace(", so the gross-function rooms' share of it can't be", "")
# a corridor's load (section group 4): the story's bounds it only where no other level's occupants reach it
OTHER_LEVELS = "other_level_egress_into_corridors"   # the building block's fact (Revit: Gordium: Other levels reach corridors)
OTHER_LEVELS_FIELD = "building." + OTHER_LEVELS       # the field a host's mark answers, so the panel's ask is that mark
CORRIDOR_QUESTION, CORRIDOR_NONE, CORRIDOR_STORY = "corridor_occupants_served", "none", "whole_story"
CORRIDOR_BY_HAND = STOPS["stated_not_given"].format(what="the occupant load the corridor serves, worked out by hand")
CORRIDOR_NOT_RULED_OUT = ("the building doesn't say whether another level's occupants reach its corridors (an "
                          "unenclosed stairway or ramp, a mezzanine, stairs converging or discharging into one: "
                          "1004.2.2, 1004.2.3, 1005.6), so the story's occupant load doesn't bound the corridor's: say "
                          "on the building that none do (" + OTHER_LEVELS + " in the interior description; Revit: Gordium: "
                          "Other levels reach corridors), or " + CORRIDOR_BY_HAND)
CORRIDOR_OTHER_LEVELS = ("another level's occupants reach the building's corridors (an unenclosed stairway or ramp, a "
                         "mezzanine, stairs converging or discharging into one: 1004.2.2, 1004.2.3, 1005.6), so the "
                         "story's occupant load doesn't bound the corridor's: " + CORRIDOR_BY_HAND)
CORRIDOR_NO_STORY = "the story's occupant load isn't worked out, so the corridor's isn't either: " + CORRIDOR_BY_HAND
# the building states none do, but the model's routes bring another story's occupants through the corridor (the
# 2026-12-21 correctness audit: Stair 2 discharging into the first floor's corridor, under a stated No): the statement
# isn't taken for that corridor, and the story's load doesn't bound it
CORRIDOR_STATED_CONTRADICTED = ("the building states that no other level's occupants reach its corridors, but the "
                                "model's routes show they may come into this one from {rooms} (a stair to another story "
                                "there, with no exterior exit door of its own on this story: 1004.2.3, 1028.2), so the "
                                "statement isn't taken for this corridor and the story's occupant load doesn't bound "
                                "it: " + CORRIDOR_BY_HAND)
CORRIDOR_STAIR_IN_IT = ("the building states that no other level's occupants reach its corridors, but the model's "
                        "routes show a stair to another story standing in this corridor (1004.2.3), so the statement "
                        "isn't taken for it and the story's occupant load doesn't bound it: " + CORRIDOR_BY_HAND)
# the story's load waits on its rooms' functions (the model gives the rest): the corridor's ask is those functions, the
# room mark Gordium: Function on the rooms that lack one (its `more`: FUNCTION_ROOMS), never a load worked out by hand
CORRIDOR_NO_FUNCTION = ("the story's occupant load isn't worked out until its rooms' functions are set, so the "
                        "corridor's isn't either" + STORY_FUNCTION)
CORRIDOR_READINGS = ("given as two readings (none, the least it can serve; {load}, the whole story's, the most it "
                     "can serve): the routes don't split a story's occupants between its corridors, so a rule "
                     "reading it complies only if it complies at the whole story's load, fails only if it fails at "
                     "none")
# a door's load (1004.2, 1010.1.2.1): the rooms whose egress passes through it (model_measurement/routes/serves.py)
DOOR_QUESTION, DOOR_MUST, DOOR_MAY = "door_occupants_served", "rooms_that_must_pass", "rooms_that_may_pass"
# a door other stories' occupants may pass (GOD-19, the live eval of #520: the pane said only "rooms that may pass")
DOOR_QUESTION_OTHER, DOOR_OWN_LEAST, DOOR_WITH_OTHERS = ("door_occupants_with_other_stories", "own_story_least",
                                                         "with_other_stories_most")
DOOR_READINGS = ("given as two readings ({low}, the rooms whose every way out passes through it, at their least; "
                 "{high}, every room whose way out may, at their most): a rule reading it complies only if it "
                 "complies at the most, fails only if it fails at the least")
# a door another story's occupants may pass (GOD-19): the most adds the other stories' as the code assigns them
DOOR_READINGS_OTHER = ("given as two readings ({low}, the rooms of its own story whose every way out passes through "
                       "it, at their least, since another story's occupants may all leave by another way; {high}, "
                       "every room of its story whose way out may, at their most, with the largest load of the stories "
                       "above that may come ({up}) and of those below ({down}), plus {side} for levels near enough to be one story with its own "
                       "(split levels), from {levels}: 1004.2.1, 1004.2.3, "
                       "1005.3.1, 1005.6): a rule reading it complies only if it complies at the most, fails only if it "
                       "fails at the least")
DOOR_READINGS_OTHER_WAYS = (
    "given as two readings ({low}, the rooms of its own story whose every way out passes through it, at their least, "
    "since another story's occupants may all leave by another way; {high}, every room of its story whose way out may, "
    "at their most, with the loads of the stories above that may come ({up}) and of those below ({down}) added, since "
    "they may come by more than one way, each story by its own, plus {side} for levels near enough to be one "
    "story with its own (split levels), from {levels}: 1004.2.1, 1005.6, 1028.3): a rule "
    "reading it complies only if it complies at the most, fails only if it fails at the least")
DOOR_OTHER_OUTDOOR = ("; the building doesn't say none of its outdoor areas is occupied, whose occupants add to the "
                      "egress they come in through on another story (1004.7), so the door's isn't worked out: say on "
                      "the building that its occupants use no outdoor areas (occupied_outdoor_areas; Revit: Gordium: "
                      "Occupied outdoor areas), or " +
                      STOPS["stated_not_given"].format(what="the door's occupant load, worked out by hand"))
DOOR_OTHER_ROOF = (" (a level with no rooms read among them: where it is no story at all, a roof, Gordium: Not a "
                   "story says so)")
DOOR_OTHER_OPEN = ("; the occupant load of {levels}, whose occupants may come, isn't worked out" + DOOR_OTHER_ROOF +
                   ", so the door's isn't either")
# an open level whose story's rooms are read, and lie partly outside its inner outline or can't be told to (GOD-172):
# named with its story's own reason (whatever holds its load back: the outline, gross or net-only, or a room's
# function), never "no rooms read" (chain D's review)
DOOR_OTHER_OUTSIDE = " ({level}: {why})"
DOOR_ROOMS_OPEN = ("a room whose egress may pass through the door has no occupant load worked out ({names}), so the "
                   "door's isn't either")
DOOR_MEZZANINE = ("the building doesn't say it has no mezzanine, whose occupants add to the room below it (1004.2.2), so "
                  "the door's occupant load isn't worked out from the rooms alone: say on the building that it has none "
                  "(mezzanines in the interior description; Revit: Gordium: Mezzanines), or " +
                  STOPS["stated_not_given"].format(what="the door's occupant load, worked out by hand"))
DOOR_OUTDOOR = ("{names} has a door to outside that isn't an exit, through which an outdoor area's occupants may come "
                "(1004.7), and the building doesn't say none are occupied, so the door's occupant load isn't worked out "
                "from the rooms alone: say on the building that its occupants use no outdoor areas "
                "(occupied_outdoor_areas; Revit: Gordium: Occupied outdoor areas), or " +
                STOPS["stated_not_given"].format(what="the door's occupant load, worked out by hand"))
VESTIBULE_CLASH = ("{name} states the function vestibule (Gordium: Function Vestibule), yet {why}: a vestibule is a way "
                   "out only behind an exit stair, holding no occupant load of its own, so which it is isn't known")
# where the story's routes aren't measured (model_measurement.routes: the space's `more`), the room's floor area still is
# (section group 3), so its own load is worked out and counted in its story's; but whose egress passes through it isn't
# known (1004.2: a closet or storeroom served through it, read from the routes), so its own load is never given as the
# space's: said, and kept in `more` (OWN_LOAD)
AREA_OPEN = "the room's floor area isn't measured"   # (and the measuring's why, where it gives one)
OWN_LOAD = "own_occupant_load"
OWN_ONLY = ("its own occupant load is {own} ({area} sq ft / {factor:g} {basis}, Table 1004.5), but whose egress "
            "passes through it (1004.2: their occupant loads add to its own) isn't known, so its load as a space isn't "
            "worked out: {why}")
# a room with no function stated whose routes aren't measured: it may itself be an exit (no load of its own), which only
# its story's routes tell, so a function isn't simply what is missing
EXIT_UNKNOWN = ("whether it is itself an exit (an exit stair's enclosure, an exit passageway: no occupant load of its own) "
                "isn't known, and it states no Table 1004.5 function, so its occupant load isn't worked out: {why}")


VESTIBULE_MOST = 300   # sq ft: 1028.2 exception 2's vestibule, at most 10 ft deep and 30 ft long (2.2)


def _vestibule_clash(room, rid=None, description=None, area=None) -> str:
    """Why a room marked vestibule isn't shown to be one ('' where it is, or isn't marked): another use (none, or
    lobby, only), a unit's (Gordium: Unit), a sleeping room or one that locks (the coordinator, after a skeptic found
    a kitchen, a sleeping room and a unit's room marked vestibule each holding no load); with the description (a
    skeptic: a 2,085 sq ft lobby marked vestibule, off a corridor, held none), no exterior exit door of its own, no door
    from an exit stair or passageway into it, or over 300 sq ft (2.2's 10 by 30 ft)."""
    if not isinstance(room, dict) or function_of(room) != _vestibule:
        return ""
    if room.get("use") not in (None, "lobby"):
        return f"its use is {room.get('use')}"
    if room.get("sleeping") is True:
        return "it is a sleeping room"
    if room.get("unit") not in (None, ""):
        return f"it is the unit {room.get('unit')}'s"
    if room.get("lockable") is True:
        return "it locks"
    if description is None:
        return ""
    raw = description.get("doors") if isinstance(description, dict) else None   # (#374 round 3, skeptic B: never a
    doors = [d for d in (raw if isinstance(raw, list) else [])                  # crash on doors that aren't a list)
             if isinstance(d, dict) and isinstance(d.get("sides"), list) and isinstance(rid, str)
             and all(isinstance(s, str) for s in d["sides"]) and rid in d["sides"]]
    if not any("outside" in d["sides"] and d.get("exit_kind") == "exterior_at_discharge" for d in doors):
        return "it has no exterior exit door of its own"
    if not any(d.get("exit_kind") in ("exit_enclosure", "exit_passageway") and rid in d["sides"]
               and "outside" not in d["sides"] and len(d["sides"]) == 2
               and (d.get("exit_id") in d["sides"] and d.get("exit_id") != rid      # (#374 round 2, skeptic B: Revit
                    or d.get("exit_id") in (None, "") and all(                      # sends a textbook vestibule's
                        "outside" in o["sides"] and o.get("exit_kind") == "exterior_at_discharge"   # stair door with
                        for o in doors if o is not d))                              # no exit_id: only where its
               for d in doors):                                                     # other doors are its doors out)
        return "no door from an exit stair or passageway opens into it"
    if isinstance(area, bool) or not isinstance(area, (int, float)) or not area == area or area > VESTIBULE_MOST:
        return f"its floor area isn't shown to be at most {VESTIBULE_MOST} sq ft (a vestibule is at most 10 by 30 ft)"
    return ""


def _vestibule_only(room, rid=None, description=None, area=None) -> bool:
    """A room marked vestibule shown to be only a way out behind an exit (_vestibule_clash)."""
    return isinstance(room, dict) and function_of(room) == _vestibule and not _vestibule_clash(
        room, rid, description, area)


CORRIDOR_FUNCTION = ("{name}'s use is corridor, yet it states the function {f!r}: a corridor holds no occupant load of "
                     "its own (Table 1004.5 has no corridor row), so which it is isn't known")


# ---- the ceiling on a load not worked out (docs/decisions/2026-11-26_occupant_load_upper_bound.md) ----------------
# the building facts it needs, each the building block's own (code_scope.FACTS) and each stated no: an area whose
# load no floor area bounds (Table 1004.5's rows with no factor: fixed seats in any use, 1004.6; bowling lanes; a
# concentrated business use, NY 1004.8's "actual occupant load as approved"; a mall, 402.8.2), outdoor areas whose
# people add to the building's (1004.7), or a mezzanine whose people add to a room on an adjacent level (1004.2.2)
NOT_BY_AREA, OUTDOOR, MEZZANINES = "loads_not_by_area", "occupied_outdoor_areas", "mezzanines"
NO_FACTS = (NOT_BY_AREA, OUTDOOR, MEZZANINES)
BOUND = "at_most"                 # a part's `bounds[measure]`: {BOUND: n, "why"} proven; IF_STATED: what stating
IF_STATED = "if_stated"           # the facts would prove ({BOUND: n, "why", "facts": [...]}), never a value
BOUND_WHY = ("the story's {area:,.0f} sq ft (out to its rooms' lines where one is drawn past its walls) at the densest Table 1004.5 allows, one occupant per {d:g} sq ft as for "
             "standing space, whatever the rooms' functions (the building states no area counted by seats, lanes or "
             "actual load, no occupied outdoor areas and no mezzanine)")
# a row the ceiling would settle once the building states these facts (rule_format.parts.rows' `bound_facts`): each
# fact asked for, in words (panel_data's cause, the pane's ask), before the rooms' functions
BOUND_FACT_WHY = ("{what}: not stated for the project. Once {once}, the story's floor area alone can settle this: no "
                  "room holds more than one occupant per 5 sq ft, whatever its function")
BOUND_FACT_ONCE = {NOT_BY_AREA: "the building states it has no area counted by seats, lanes or actual load",
                   OUTDOOR: "the building states its occupants use no outdoor areas",
                   MEZZANINES: "the building states it has no mezzanine"}


def densest(factors: dict) -> float | None:
    """The fewest square feet per occupant any function of Table 1004.5 gives, or 1004.5.1's increase allows (its
    7): no room's occupant load, worked out from its area, can be more than its area divided by this."""
    got = [e["factor"] for e in factors["functions"].values() if isinstance(e.get("factor"), (int, float))
           and not isinstance(e.get("factor"), bool) and e["factor"] > 0]
    cap = factors.get("increase_cap")
    if isinstance(cap, (int, float)) and not isinstance(cap, bool) and cap > 0:
        got.append(cap)
    return min(got) if got else None


def _area(part: dict, name: str):
    v = part["measures"].get(name)
    if name in (part.get("not_measured") or {}) or isinstance(v, bool) or not isinstance(v, (int, float)) \
            or not v == v or v < 0 or v == float("inf"):
        return None
    return v


def _bounds(story: dict, mine: list, rooms: dict, factors: dict, building: dict | None, corridor_ids=()) -> None:
    """The ceiling on the story's occupant load, and on each of its spaces' (a space's load, its intervening rooms'
    added by 1004.2.1, is part of its story's; 1004.2.3 adds no other story's), set as `bounds` on each that has no
    value or readings: {BOUND: n, "why"} where the building states each of NO_FACTS no, and {IF_STATED: {BOUND: n,
    "why", "facts"}} where stating the ones not yet stated would. n is the story's floor area (the larger of its gross
    floor area, with every room's sliver past its inner outline added (GOD-174: the floor out to the rooms' lines), and
    its spaces' areas added) divided by the densest factor, rounded up (an occupant load is a number of persons). None at all where a room's stated function has no factor or isn't the table's, where the story's or a
    space's area isn't measured, where a room lies outside the story's inner outline or that can't be told (GOD-172),
    or where the building states one of NO_FACTS yes."""
    b = building if isinstance(building, dict) else {}
    d = densest(factors)
    gross = _area(story, "story_gross_floor_area")
    if gross is not None:                   # the floor out to the rooms' lines (GOD-174: a sliver past the outline)
        gross += sum(((story.get("more") or {}).get(ROOMS_BEYOND) or {}).values())
    areas = [_area(p, "space_floor_area") for p in mine]
    if d is None or gross is None or any(a is None for a in areas):
        return
    for rid in [p["id"] for p in mine] + list(corridor_ids):    # a function stated on a corridor counts too
        fn = function_of(rooms.get(rid))
        if fn is None or _vestibule_only(rooms.get(rid)):   # (a vestibule, a way out only: none of its own, as a
            continue                                        # corridor; one whose marks clash bars the ceiling)
        f = ((factors["functions"].get(fn) if isinstance(fn, str) else None) or {}).get("factor")
        if isinstance(f, bool) or not isinstance(f, (int, float)) or f <= 0:
            return
    missing = []
    for fact in NO_FACTS:
        if b.get(fact) is True:
            return
        if b.get(fact) is not False:                  # not stated, or not yes or no: never "none"
            missing.append(fact)
    # a room outside the story's inner outline (or one that can't be told): the outline doesn't hold the floor, and
    # nothing else bounds what isn't drawn as a room (a hall between rooms out there), so no ceiling (GOD-172)
    if (story.get("more") or {}).get(ROOMS_OUTSIDE):
        return
    area = max(gross, sum(areas))
    n = math.ceil(area / d - 1e-9)
    entry = {BOUND: n, "why": BOUND_WHY.format(area=area, d=d)}
    got = entry if not missing else {IF_STATED: {**entry, "facts": missing}}
    for part, name in [(story, "story_occupant_load")] + [(p, "space_occupant_load") for p in mine]:
        if name in part["measures"] or (part.get("readings") or {}).get(name):
            continue
        part.setdefault("bounds", {})[name] = {k: dict(v) if isinstance(v, dict) else v for k, v in got.items()}


def factors_of(path) -> dict:
    """{function id: {"factor": number or None, "area": "gross"|"net"|None, "elsewhere": section or None}} and the
    1004.5.1 cap, from the rulebook's frozen table."""
    data = load(path)
    return {"functions": data["functions"], "increase_cap": data["increase_cap"]["sq_ft_per_occupant"]}


UNREAD_ROOMS = ("a room of the description can't be read (not a room, an id that isn't text, or an id two rooms "
                "share), so which room each occupant load is isn't known and no story's total is: never one with a "
                "room left out")


def readable_rooms(description) -> tuple[dict, bool]:
    """The description's rooms by id, and whether every room was read: a room that isn't a mapping, or whose id
    isn't text or is two rooms', is never indexed (an id of any other kind can't be a key, and two can't share one)
    and makes the second False."""
    given = (description or {}).get("rooms") if isinstance(description, dict) else None
    if not isinstance(given, list):
        return {}, given is None
    ids = [r.get("id") if isinstance(r, dict) else None for r in given]
    texts = [i for i in ids if isinstance(i, str)]
    shared = {i for i in texts if texts.count(i) > 1}
    rooms = {r["id"]: r for r in given if isinstance(r, dict) and isinstance(r.get("id"), str) and r["id"] not in shared}
    return rooms, len(rooms) == len(given)


# Seating served by aisles (BCNYS 1030.7, p.354, lines 50-51: "Where aisles are provided for seating, the distance shall
# be measured along the aisles and aisle accessways without travel over or on the seats"), fixed seats or loose ones
# alike (1030.9: every occupied portion of a room or space used for assembly purposes that contains seats, tables,
# displays, similar fixtures or equipment has aisles; 1030.13.1: aisle accessways for seating at tables). The seats
# aren't drawn, so the routes measure a story's travel and a space's common path straight across them. Table 1004.5's
# rows under its "Assembly" heading (p.312, lines 20-27) name a room used for assembly purposes; its other rows a room
# may be one of (303.1 "awaiting transportation", 303.4's courtrooms, gymnasiums, indoor swimming pools, libraries and
# terminal waiting areas, 303.5's rinks and pools with spectator seating, 303.2's theaters' stages) may or may not be.
# The two lists are code_scope's ASSEMBLY_FUNCTIONS and ASSEMBLY_LIKE_FUNCTIONS (imported above), the same ones that
# settle the building's assembly_spaces, so the seating and the building fact never read different rows.
SEATING_STORY, SEATING_SPACE = "story_assembly_seating_possible", "space_assembly_seating_possible"


def _may_seat(room: dict, functions: dict, is_exit=None, vestibule=False) -> bool:
    """Whether a room may hold seating served by aisles: a function under Table 1004.5's Assembly heading or one that may
    be an assembly use, no function stated (but a corridor, closet or toilet with none, or a room that is itself an
    exit with none), or a function that is none of the table's. Only a room stating another of the table's functions
    is ruled out (a residential, business or mercantile room). A room that is itself an exit yet states a function is
    one whose use isn't known (EXIT_FUNCTION), so it may seat people (review round 3)."""
    fn = function_of(room)
    if is_exit is True:
        return fn is not None
    if fn == _vestibule:                               # a way out only: no seating, as a corridor (a skeptic);
        return not vestibule                           # one not shown to be a vestibule may be anything
    if fn is None:
        return room.get("use") not in SUPPORT_USES
    if not isinstance(fn, str) or fn not in functions:
        return True
    return fn in ASSEMBLY_FUNCTIONS or fn in ASSEMBLY_LIKE_FUNCTIONS


def assembly_seating(parts: dict, description: dict, factors: dict, building: dict | None = None) -> dict:
    """story_assembly_seating_possible on each story, and space_assembly_seating_possible (its story's) on each of the
    story's spaces: true where a room on the story may hold seating served by aisles (_may_seat), so the travel and
    common-path rows need review there (1030.7: measured along the aisles, never over the seats the routes measure
    across); false only where every room on the story states one of Table 1004.5's other functions, but its exits and
    its corridors, closets and toilets, which state none. True where an exit or a corridor on the story states a
    function: its use and its function clash, so which it is isn't known (EXIT_FUNCTION, CORRIDOR_FUNCTION; review
    rounds 3 and 4). True on every story where a room can't be read or placed on a story, or the description lists an
    enclosed space with no room drawn in it (its use isn't known): never false on a room unseen. True on every story,
    too, where the building is stated Group A (an assembly use, 303.1 to 303.6) and no room but such a clashing one
    states an Assembly function or one that may be an assembly use: its assembly room isn't shown, so any room may be
    it (review round 1). The same where the building states it has assembly spaces (`assembly_spaces`, section group
    9h: a room or space used for assembly purposes, whatever its group, 303.1.1 and 303.1.2) and none is shown (found
    merging main into section group 9i). The story knows its rooms (it is in the model), so a floor the model leaves
    out doesn't matter here."""
    rooms, every = readable_rooms(description)
    unknown = description.get("unknown_spaces") if isinstance(description, dict) else None
    spaces = [p for p in parts.get("space") or [] if isinstance(p, dict)]
    corridors = [c for c in parts.get("corridor") or [] if isinstance(c, dict)]
    placed = {p.get("id") for p in spaces + corridors if not p.get(part_rules.UNREAD)}   # (an unread part is no room)
    unseen = not every or bool(unknown) or any(r not in placed for r in rooms)
    # an exit or a corridor stating a function: its use isn't known, and it shows no assembly room
    aside = ({p.get("id") for p in spaces if p["measures"].get("space_is_exit") is True}
             | {c.get("id") for c in corridors})
    clash = {i for i in aside if function_of(rooms.get(i)) is not None}
    groups = building.get("occupancy_groups") if isinstance(building, dict) else None
    shown = any(function_of(r) in ASSEMBLY_FUNCTIONS + ASSEMBLY_LIKE_FUNCTIONS for i, r in rooms.items()
                if isinstance(function_of(r), str) and i not in clash)
    group_a = isinstance(groups, list) and any(isinstance(g, str) and g.startswith("A-") for g in groups)
    spaces_stated = isinstance(building, dict) and building.get("assembly_spaces") is True
    if (group_a or spaces_stated) and not shown:
        unseen = True
    functions = factors["functions"]
    for story in parts.get("story") or []:
        mine = [p for p in spaces if p.get("within") == story["id"]]
        here = {p.get("id") for p in mine} | {c.get("id") for c in corridors if c.get("within") == story["id"]}
        possible = unseen or bool(here & clash) or any(
            _may_seat(rooms.get(p.get("id")) or {}, functions, p["measures"].get("space_is_exit"),
                      _vestibule_only(rooms.get(p.get("id")), p.get("id"), description,
                                      p["measures"].get("space_floor_area"))) for p in mine)
        _set(story, SEATING_STORY, possible)
        for p in mine:
            _set(p, SEATING_SPACE, possible)
    stories = {s.get("id") for s in parts.get("story") or []}
    for p in spaces:                                # a space no story holds: its story's rooms aren't known
        if p.get("within") not in stories:
            _set(p, SEATING_SPACE, True)
    return parts


def _set(part: dict, name: str, value: bool) -> None:
    """The value, and the routes' "not measured yet" for it taken away (a measure with a reason is never read)."""
    part.setdefault("measures", {})[name] = value
    if isinstance(part.get("not_measured"), dict):
        part["not_measured"].pop(name, None)


def apply(parts: dict, description: dict, factors: dict, building: dict | None, stated: dict | None = None) -> dict:
    """`stated`: every building fact the rules read (the description's block over the check's values), for the
    assembly seating's occupancy groups; `building` alone otherwise."""
    assembly_seating(parts, description, factors, building if stated is None else stated)
    rooms, every = readable_rooms(description)
    increase_ruled_out = isinstance(building, dict) and building.get("occupant_load_increased") is False
    cap = factors["increase_cap"]
    spaces = parts.get("space") or []
    corridors = {c["id"]: c for c in parts.get("corridor") or [] if isinstance(c, dict) and "id" in c}
    doors = [d for d in parts.get("means_of_egress_door") or [] if isinstance(d, dict)]
    # the model's rooms not read at all (routes.unread_parts: a part on no story): every story's load is unknown
    unread_model = list(dict.fromkeys(p[part_rules.UNREAD] for p in spaces if isinstance(p, dict)
                                      and p.get(part_rules.UNREAD) and p.get("within") is None))
    later = []                                    # the doors other stories' occupants may pass (_other_stories)
    room_names = {p["id"]: p.get("name") or p["id"] for p in spaces + list(corridors.values())
                  if isinstance(p, dict) and "id" in p}
    _through = lambda story: _others_through(   # noqa: E731 (the corridors the model brings other stories through)
        [c for c in corridors.values() if c.get("within") == story["id"]],
        [d for d in doors if d.get("within") == story["id"]],
        [p for p in spaces if isinstance(p, dict) and p.get("within") == story["id"]],
        (description or {}).get("passages") if isinstance(description, dict) else None, room_names)
    for story in parts.get("story") or []:
        if not every or unread_model:                    # a room left out: no load is known, never a smaller one
            why = "; ".join(unread_model) or UNREAD_ROOMS     # (no room read at all: its words, never "no room on
            for p in [p for p in spaces if p.get("within") == story["id"]]:   # the story holds a load", the eval)
                p["not_measured"]["space_occupant_load"] = why
            story["not_measured"]["story_occupant_load"] = why
            _corridor_loads(story, [c for c in corridors.values() if c.get("within") == story["id"]], building,
                            _through(story))
            _door_loads([d for d in doors if d.get("within") == story["id"]], {}, {}, why, building)
            continue
        mine = [p for p in spaces if p.get("within") == story["id"]]
        gross = story["measures"].get("story_gross_floor_area")
        loads, open_, lacking, unread = [], [], [], []
        plan = []
        own = {}                  # room id -> (its own load's lower reading, its upper or None): the doors' sums
        raw = {}                  # room id -> (its area, its factor, whether the factor is gross)
        odd = [CORRIDOR_FUNCTION.format(name=c.get("name") or cid, f=rooms[cid]["function"])   # never dropped
               for cid, c in corridors.items() if c.get("within") == story["id"]
               and function_of(rooms.get(cid)) is not None]
        for p in mine:
            if p.get(part_rules.UNREAD):          # rooms not read on the story (routes.unread_parts): its load isn't
                p["not_measured"]["space_occupant_load"] = p[part_rules.UNREAD]   # known, in their words, never 0
                unread.append(p[part_rules.UNREAD])
                continue
            room = rooms.get(p["id"]) or {}
            fn = function_of(room)
            area = p["measures"].get("space_floor_area")
            clash = _vestibule_clash(room, p["id"], description, area)          # marked vestibule, not shown
            if clash:                                                           # one: its load isn't known
                odd.append(VESTIBULE_CLASH.format(name=p.get("name") or p["id"], why=clash))
            elif fn == _vestibule and not p["measures"].get("space_is_exit"):   # a way out only (Gordium:
                p["not_measured"]["space_occupant_load"] = VESTIBULE_LOAD          # Function Vestibule): none
                plan.append((p, None, None))                                       # of its own, as a corridor's
                own[p["id"]] = (0.0, 0.0)
                continue
            if fn is None and (p.get("more") or {}).get(EXIT_STAIR_BELOW) and room.get("use") in (None, "other"):
                # GOD-19: the exit stair's own room where it discharges (routes._exit_stair_below): no load of its own
                # (1023.1: used for nothing but egress and circulation); its occupants are other stories', on its doors
                p["not_measured"]["space_occupant_load"] = EXIT_STAIR_ROOM.format(above=p["more"][EXIT_STAIR_BELOW])
                plan.append((p, None, None))
                own[p["id"]] = (0.0, 0.0)
                continue
            if p["measures"].get("space_is_exit") or (fn is None and room.get("use") in SUPPORT_USES):
                if p["measures"].get("space_is_exit") and fn is not None:      # a mark against a function: said
                    odd.append(EXIT_FUNCTION.format(name=p.get("name") or p["id"], f=fn))
                p["not_measured"]["space_occupant_load"] = (IS_EXIT if p["measures"].get("space_is_exit") else
                                                            NO_LOAD.format(use=room["use"].replace("_", " ")))
                plan.append((p, None, None))
                if fn is None:                            # an exit, closet or toilet with no function: none of its own
                    own[p["id"]] = (0.0, 0.0)
                continue
            entry = factors["functions"].get(fn) if isinstance(fn, str) else None
            routes_open = (p.get("more") or {}).get(ROUTES_NOT_MEASURED)
            if fn is None and routes_open and p["measures"].get("space_is_exit") is None:
                # it may be an exit, which only its story's routes tell (never asked as a function alone)
                why = EXIT_UNKNOWN.format(why=routes_open)
                p["not_measured"]["space_occupant_load"] = why
                open_.append((p.get("name") or p["id"], why))
                continue
            if area is None or entry is None or entry.get("factor") is None:
                said = (p.get("not_measured") or {}).get("space_floor_area")
                why = (AREA_OPEN + (f": {said}" if isinstance(said, str) and said and said != STOPS["not_measured_yet"]
                                    else "") if area is None else
                       NOT_GIVEN if fn is None else
                       UNKNOWN.format(f=room.get("function")) if entry is None    # (as typed: it is none of them)
                       else ELSEWHERE.format(f=fn, where=entry["elsewhere"]))
                p["not_measured"]["space_occupant_load"] = why
                open_.append((p.get("name") or p["id"], why))
                if why == NOT_GIVEN:                      # the rooms the story's function ask is set on (round 14)
                    lacking.append(p["id"])
                continue
            plan.append((p, entry, area))
        net_area = sum(a for _, e, a in plan if e and e["area"] == "net")
        gross_area = sum(a for _, e, a in plan if e and e["area"] == "gross")
        outside = (story.get("more") or {}).get(ROOMS_OUTSIDE)     # a room outside the outline: no share (GOD-172)
        # each room's sliver past the inner outline, within straight.SLACK (GOD-174): in its area, not in the story's
        # gross floor area. Which line is off, a room's or the wall's, can't be told room by room, so each figure takes
        # the largest any choice gives (review rounds 1, 2): the story's count, the area outside every room and the
        # whole floor at 7 sq ft take the floor out to every room's line (`floor`: the gross floor area and every
        # sliver); a gross room's share takes the floor out to the lines of the rooms with no factor (a corridor's
        # sliver is more floor to share) and every other gross or net room at the outline (`base`), each gross room
        # itself out to its own line (_gross_up)
        past = (story.get("more") or {}).get(ROOMS_BEYOND) or {}
        # floor two rooms both take in (GOD-194): whose it is can't be told, so no share and no count of the story
        lap = (story.get("more") or {}).get(ROOMS_OVERLAP)
        shared = lap if isinstance(lap, dict) else {}     # room id -> sq ft another room's outline also takes in
        # a room on no story may lie on this one, over its rooms (review rounds 4, 5): whether its rooms' floor is
        # all theirs isn't known, nor any least of a gross room's, so neither count nor lower reading is given
        nowhere = (story.get("more") or {}).get(ROOMS_ON_NO_STORY) or []
        unread_lap = isinstance(lap, str) or bool(nowhere)
        counted = {p["id"] for p, e, _ in plan if e}
        net_in = net_area - sum(past.get(p["id"], 0.0) for p, e, _ in plan if e and e["area"] == "net")
        gross_in = gross_area - sum(past.get(p["id"], 0.0) for p, e, _ in plan if e and e["area"] == "gross")
        # the rooms' areas inside the outline fit in it, to within FITS_SLACK (GOD-205: float noise, 7030.0 against
        # 7029.9999, never blanks the story's figures); where they are over it by no more than that, the floor is
        # taken as theirs (`inside`), the larger, so every figure from it is the more people, never fewer
        fits = gross is not None and net_in + gross_in <= gross + FITS_SLACK
        inside = max(gross, net_in + gross_in) if fits else None
        floor = (inside + sum(past.values())) if fits else None
        base = ((inside - net_in + sum(v for k, v in past.items() if k not in counted)) if fits and gross_in > 0
                and not outside and not lap and not nowhere else None)  # the floor the gross rooms share
        share = (base / gross_in) if base is not None else None
        no_load = {id(p) for p, e, _ in plan if e is None}          # exits, and support rooms with no function
        host_of = {p["id"]: (p.get("more") or {}).get("served_through") for p in mine}
        through = []    # the rooms others pass through (THROUGH, SERVED): their loads summed after (_passed_loads)
        served = {}     # room id -> the rooms served through it, or through a room served through it (a chain: a
        for p in mine:  # closet off a storeroom off a kitchen), each with a load or one not worked out
            if id(p) in no_load:
                continue
            host, seen = host_of.get(p["id"]), set()
            while host is not None and host not in seen:
                seen.add(host)
                served.setdefault(host, []).append(p.get("name") or p["id"])
                host = host_of.get(host)
        names_here = {x["id"]: x.get("name") or x["id"] for x in mine + [c for c in corridors.values()
                                                                         if c.get("within") == story["id"]]}
        no_share = ("; ".join([_outside_words(outside, net_only=gross_area == 0)] +
                              ([_overlap_words(lap, names_here, gross_area == 0)] if lap else []))
                    if outside and gross is not None else
                    "; ".join(([GROSS_NOT_MEASURED] if gross is None and gross_area else []) +   # (review round 3: both)
                              [_overlap_words(lap, names_here, gross_area == 0)]) if lap else
                    GROSS_NOT_MEASURED if gross is None else AREAS_OVER)
        if nowhere:                                   # (review round 5: its own reason, the rooms named; the
            # rooms adding up to more than the floor only when they do)
            no_share = "; ".join(([no_share] if no_share != AREAS_OVER or not fits else []) +
                                 [NO_STORY_OVERLAP.format(names=", ".join(nowhere),
                                                          what=NO_STORY_WHAT[min(len(nowhere), 2)][0],
                                                          it=NO_STORY_WHAT[min(len(nowhere), 2)][1],
                                                          share="" if gross_area == 0 else OVERLAP_SHARE)])
        # a room's own most where the increase isn't ruled out (review round 2 of #677, two skeptics): were the 7 sq
        # ft limit averaged over the story (open), it could hold the story's whole floor at 7 less the other rooms at
        # their Table 1004.5 loads; never a pass from its own area at 7 alone (principle 4). Not known where the floor
        # isn't (no outline, rooms outside it, overlapping or on no story): its most isn't worked out then
        tables = {p["id"]: (max(a - shared.get(p["id"], 0.0), 0.0) / e["factor"] if e["area"] == "gross"
                            else a / e["factor"]) for p, e, a in plan if e}
        floor_all = floor if floor is not None and not outside and not lap and not nowhere else None
        floor_why = no_share if gross_area else _net_only_why(no_share)
        for p, e, a in plan:
            if e is None:
                if p["id"] in served:                 # a closet others are served through: theirs is its load
                    through.append(p["id"])
                    names = served[p["id"]]
                    p["not_measured"]["space_occupant_load"] = SERVED.format(
                        names=", ".join(names), es="" if len(names) > 1 else "es",
                        their="their" if len(names) > 1 else "its")
                continue
            # a room overlapping another (GOD-194): at its least, the floor it shares is the other room's (`least`, for
            # the story's lower reading); a net room is still given its whole outline's alone, to its doors and the
            # rooms it passes through too (never a reading under it: review rounds 1, 2), a gross room its least as its
            # lower reading (no share)
            least = max(a - shared.get(p["id"], 0.0), 0.0) / e["factor"]
            if shared.get(p["id"]) and not nowhere:   # what a story's "at least" adds of it (the permit sheets);
                # a room on no story may take in more of it: no least then (review round 5)
                p.setdefault("more", {})[LEAST] = least
            low = least if e["area"] == "gross" else a / e["factor"]
            high = (_gross_up(a, past.get(p["id"], 0.0), base, gross_in) / e["factor"]) \
                if e["area"] == "gross" and share is not None else \
                (None if e["area"] == "gross" else low)
            gross_up = high                       # a gross room's share of the story's corridors (a net room: low)
            by_increase = False                   # whether 1004.5.1's increase is above it (then a reading of its own)
            if high is not None and not increase_ruled_out:
                by_increase = a / cap > high + 1e-9
                high = max(high, a / cap)
            own[p["id"]] = (low, high)                # a net room's whole outline, a gross room's least (GOD-194)
            raw[p["id"]] = (a, e["factor"], e["area"] == "gross")
            room = rooms.get(p["id"]) or {}
            if room.get("pass_through") or p["id"] in served:
                through.append(p["id"])
                names = served.get(p["id"]) or []
                p["not_measured"]["space_occupant_load"] = THROUGH if room.get("pass_through") else SERVED.format(
                    names=", ".join(names), es="" if len(names) > 1 else "es", their="their" if len(names) > 1 else "its")
                loads.append((least, high))
                continue
            loads.append((least, high))
            # its most at 7 averaged over the story (review rounds 2, 3 of #677): its own record too, where the
            # routes aren't measured; where the floor isn't known, not worked out, its least kept for the sheets
            (p.get("rests_on") or {}).pop("space_occupant_load", None)
            floor_open, by_average = None, False
            if high is not None and not increase_ruled_out:
                if floor_all is None:             # its most at 7 averaged over the story isn't known
                    said = DOOR_FLOOR_UNKNOWN_TAKEN if (building or {}).get("occupant_load_increased") is True \
                        else DOOR_FLOOR_UNKNOWN
                    floor_open = said.format(why=_first(floor_why or FLOOR_NOT_MEASURED))
                else:
                    averaged = floor_all / cap - sum(t for r, t in tables.items() if r != p["id"])
                    if averaged > high + 1e-9:
                        high, by_increase, by_average = averaged, True, True
                        _floor_reading(p, "space_occupant_load", _averaged_tag(building))
            routes_open = (p.get("more") or {}).get(ROUTES_NOT_MEASURED)
            if routes_open and unread_lap and e["area"] == "gross":   # no least known (review round 5)
                p["not_measured"]["space_occupant_load"] = f"{no_share}: {routes_open}"
                continue
            if routes_open:                           # its own load, counted in its story's; never the space's
                _own_only(p, max(a - shared.get(p["id"], 0.0), 0.0) if e["area"] == "gross" else a, e, low,
                          None if floor_open else high, floor_open or no_share, routes_open,
                          shares=e["area"] == "gross" and bool(shared.get(p["id"])),   # (a gross room's least: its
                          averaged=by_average, increase=not increase_ruled_out)          # area less what it shares)
                continue
            if floor_open:
                p["not_measured"]["space_occupant_load"] = (
                    floor_open + f"; at its least {_tenth(low, 'down')}, its own area by Table 1004.5")
                p.setdefault("more", {}).setdefault(LEAST, low)   # (a net room's alone: a gross room with a most
                continue                                          # has its share, so its floor, known; round 4)
            if by_increase and e["area"] == "gross" and gross_up - low > 1e-9:
                # two questions (review round 3 of #602): Gordium's reading of the room's own area (class B, to
                # confirm) and the increase, every answer pair one value
                _give_both(p, low, gross_up, high, _increase_names(building))
            else:                                 # a net room's own area is the law's: the increase alone, if any
                _give(p, "space_occupant_load", low, high, no_share, _increase_names(building) if by_increase else None)
        if open_ or odd or unread:
            if lacking:                               # the story's ask for a function names these rooms, not the level
                story.setdefault("more", {}).setdefault("story_occupant_load", {})[FUNCTION_ROOMS] = lacking
            if lacking and not odd and not unread and all(w == NOT_GIVEN for _, w in open_):
                # only functions wait: setting them works the story's load out (a corridor's ask is them alone)
                story["more"]["story_occupant_load"][FUNCTIONS_ONLY] = True
            story["not_measured"]["story_occupant_load"] = "; ".join(unread + (
                [STORY_OPEN.format(names=", ".join(n for n, _ in open_))
                  + (STORY_FUNCTION if any(w == NOT_GIVEN for _, w in open_) else
                     ": " + STORY_STATED if any(w.endswith(LOAD_STATED) for _, w in open_) else "")]
                 if open_ else []) + odd)
        elif loads:
            low = sum(x for x, _ in loads)            # the rooms' own areas: never more than the law's count
            gross_factors = [e["factor"] for _, e, _ in plan if e and e["area"] == "gross"]   # (_story_law)
            law = _story_law(low, gross_factors, floor, net_area, gross_area)
            # a room outside the story's inner outline (GOD-172): the gross floor area doesn't take it in, so neither
            # the area outside every room (a gross factor's share) nor the whole floor at the increase's 7 sq ft is
            # worked out from it: the lower reading only (a net-only story whose increase is ruled out uses no gross
            # area, so keeps its count)
            if outside and (gross_factors or (not increase_ruled_out and gross is not None)):
                law = None
            if lap or nowhere:                        # rooms overlapping (GOD-194): whose floor it is isn't known
                law = None
            # Gordium's reading, to confirm: a gross use with net-factor rooms beside it (§1a, class B), or two gross
            # uses at different factors sharing the area outside the rooms (§1c); class A (one gross factor and no
            # net-factor rooms, or net-factor rooms alone) is the law's count
            reading = tuple(q for q, on in (
                (STORY_COUNT, bool(gross_factors) and any(e and e["area"] == "net" for _, e, _ in plan)),
                (TWO_GROSS, len(set(gross_factors)) > 1)) if on)
            if law is None and unread_lap:            # whether rooms overlap isn't known: no lower reading either
                story["not_measured"]["story_occupant_load"] = no_share
            elif law is None:                         # the gross area can't be shared: the lower reading said only
                _give(story, "story_occupant_load", low, None, no_share)
                story["not_measured"]["story_occupant_load"] += LOWER_ONLY.format(low=_tenth(low, "down"), whose=(
                    "its rooms' own areas, less the floor they share, give" if shared else "its rooms' own areas alone give"))
            elif not increase_ruled_out and gross is None:
                # GOD-197: 1004.5.1's increase, not ruled out, reads the whole floor at 7 sq ft per occupant, and with no
                # gross floor area measured that floor isn't known (the rooms' areas alone at 7 can be far under it:
                # 857 for 6000 sq ft of rooms on a 7000 sq ft floor, whose reading is 1000): the lower reading only
                _give(story, "story_occupant_load", law, None, NO_FLOOR_AT_SEVEN_TAKEN if isinstance(building, dict)
                      and building.get("occupant_load_increased") is True else NO_FLOOR_AT_SEVEN)
                story["not_measured"]["story_occupant_load"] += LOWER_ONLY.format(
                    low=_tenth(law, "down"), whose="its rooms' own areas, as Table 1004.5 counts them, give")
            else:
                high = law
                whole = None
                if not increase_ruled_out:            # 1004.5.1's increase, unless stated not taken: its own reading
                    up = [h for _, h in loads]
                    whole = (floor if floor is not None else gross) / cap if gross is not None else None
                    high = max([law] + ([sum(up)] if all(h is not None for h in up) else []) +
                               ([whole] if whole is not None else []))
                _give_story(story, law, high, bool(gross_factors), _increase_names(building), reading)
                if whole is not None and high > law + 1e-9 and abs(high - whole) < 1e-9 and \
                        whole > sum(h for h in up if h is not None) + 1e-9:
                    _floor_reading(story, "story_occupant_load")   # the whole floor at 7 decides it (GOD-201)
        else:
            here = mine or [c for c in corridors.values() if c.get("within") == story["id"]]
            story["not_measured"]["story_occupant_load"] = STORY_NONE if here else STORY_EMPTY
        _bounds(story, mine, rooms, factors, building,
                [cid for cid, c in corridors.items() if c.get("within") == story["id"]])
        _corridor_loads(story, [c for c in corridors.values() if c.get("within") == story["id"]], building,
                        _through(story))
        for cid, c in corridors.items():               # a corridor holds none of its own (a function on one: unknown)
            if c.get("within") == story["id"] and function_of(rooms.get(cid)) is None:
                own[cid] = (0.0, 0.0)
        names = {x["id"]: x.get("name") or x["id"] for x in mine + list(corridors.values())}
        why_of = {x["id"]: (x.get("not_measured") or {}).get("space_occupant_load") for x in mine}
        rest = (floor - net_area - gross_area) if share is not None else None   # the area outside every room
        # the same floor for a door whose rooms all have net factors, at 7 sq ft where the increase isn't ruled out
        # (GOD-201): known only where every room lies on the story once, inside its outline
        rest_all = (floor - net_area - gross_area) if floor is not None and not outside and not lap and not nowhere \
            else None
        gross_share = {"raw": raw, "rest": rest, "rest_all": rest_all, "cap": None if increase_ruled_out else cap,
                       "why": no_share if gross_area else _net_only_why(no_share),
                       "floor": floor if rest_all is not None else None,
                       "least": {r: own[r][0] or 0.0 for r in raw if r in own}}   # each room's Table 1004.5 load
        _door_loads([d for d in doors if d.get("within") == story["id"]], own, names, no_share, building, why_of,
                    gross_share, later)
        # a room others on its story pass through: marked so, served through, or one the routes find others' egress
        # passes (round 1, finding 6: unmarked, its own load alone was given, below 1004.2's cumulative load), or one
        # where who passes isn't known though it has more than one way through (round 4). Only where a room passing
        # holds or may hold a load: closets and toilets add nothing; an exit's own room holds none, and the people of
        # other stories it brings are never added to a room's own load (1004.2.3; _passed_through)
        exit_ids = {p["id"] for p in mine if p["measures"].get("space_is_exit") is True}
        for p in mine:
            more = p.get("more") or {}
            got = more.get("passed_by") or {}
            # (round 6, two skeptics: a door of its own, or a passer's, to outside that isn't an exit: an outdoor
            # area's occupants may come in through it, 1004.7, so it is summed and held as a door is)
            outdoors = got.get("outside") and (building or {}).get(OUTDOOR) is not False   # (round 7: not ruled out)
            if p["id"] not in through and p["id"] in own and (more.get("passed_by_why") or outdoors or any(
                    r not in exit_ids and own.get(r) != (0.0, 0.0) for r in got.get("may") or [])):
                through.append(p["id"])
        _passed_loads([p for p in mine if p["id"] in through], own, names, no_share, building, why_of, gross_share,
                      exit_ids)
    level_names = {lv.get("id"): lv.get("name") or lv.get("id") for key in ("levels", "all_levels")
                   for lv in (description.get(key) if isinstance(description, dict) and
                              isinstance(description.get(key), list) else []) if isinstance(lv, dict)}
    level_names.update({s["id"]: s.get("name") or s["id"] for s in parts.get("story") or []})
    _other_stories(later, {s["id"]: s for s in parts.get("story") or []}, level_names, building)
    return parts


def _outside_words(outside, net_only: bool = False) -> str:
    """Why no share of the story's gross floor area is worked out: the rooms outside its inner outline, named (a few,
    then how many more), or why that couldn't be read; on a story with no gross-function room (`net_only`), why the
    whole floor's reading at 7 sq ft per occupant isn't."""
    if isinstance(outside, str):
        return outside + (", so the whole floor's reading at one occupant per 7 sq ft (1004.5.1) can't be worked out"
                          if net_only else
                          ", so the gross-function rooms' share of the story's gross floor area can't be worked out")
    said, many = named(outside), len(outside) > 1
    words = ROOMS_OUTSIDE_NET_WORDS if net_only else ROOMS_OUTSIDE_WORDS
    return words.format(names=said, who=MANY_OUTSIDE if many else ONE_OUTSIDE, lie="lie" if many else "lies",
                        them="them" if many else "it")


def _overlap_words(lap, names: dict, net_only: bool = False) -> str:
    """Why neither the story's count nor the gross rooms' share is worked out where its rooms overlap (GOD-194): the
    rooms overlapping, named by `names` (room or corridor id -> name; a few, then how many more), or why that couldn't
    be read; on a story with no gross-function room (`net_only`), no share is named."""
    share = "" if net_only else OVERLAP_SHARE
    if isinstance(lap, str):
        return lap + f", so the story's occupant load{share} can't be worked out"
    return ROOMS_OVERLAP_WORDS.format(names=named(sorted(names.get(r, r) for r in lap)), share=share)


def _passed_loads(spaces: list, own: dict, names: dict, no_share: str, building, why_of, gross_share,
                  exit_ids=frozenset()) -> None:
    """A room others pass through (GOD-130; 1004.2: "the cumulative occupant load shall be the total of occupant loads
    of all spaces that egress through it"): its own load with the loads of the rooms whose egress passes through it
    (the routes' `passed_by`, model_measurement/routes/serves.room_passed), summed as a door's are (_door_bounds, the
    room itself among both sets): two readings, the least (itself and the rooms whose every way out passes through it,
    at their least) and the most (every room whose way out may, at their most, with the story's area outside every room
    where a gross factor counts it). Where the routes don't give it, or a room among them has no load worked out, the
    room's reason says why, in the room's words, and it stays not worked out (never a smaller sum)."""
    name = "space_occupant_load"
    for p in spaces:
        more = p.get("more") or {}
        got = more.get("passed_by")
        if not isinstance(got, dict) or more.get(ROUTES_NOT_MEASURED):
            # (round 5: the story's routes not measured, an empty `passed_by` can't be trusted: the routes' words)
            why = more.get("passed_by_why") or (more.get(ROUTES_NOT_MEASURED) if isinstance(
                more.get(ROUTES_NOT_MEASURED), str) else None)
            if isinstance(why, str) and why:            # who passes isn't known, and someone may (round 4)
                said = p["not_measured"].get(name)
                own_figure = name in p["measures"] or (p.get("readings") or {}).get(name)
                if isinstance(said, str) and said and not own_figure:   # marked or served through: its words, and why
                    if PASSED_UNKNOWN not in said and not said.rstrip(")").endswith(why.rstrip(")")):              # said once (round 6), plainly, never the routes'
                        # whole reason again (a story's routes not measured: that reason is the story's, on the line
                        # already; the round 3 review of #598 by two skeptics)
                        p["not_measured"][name] = said + " (" + PASSED_UNKNOWN + (
                            "the story's routes aren't measured" if more.get(ROUTES_NOT_MEASURED) else _first(why)) + ")"
                else:                                   # its own load alone may be too small: not worked out
                    _drop(p, name)
                    p["not_measured"][name] = PASSED_OPEN.format(why=why) + ": " + LOAD_STATED
            continue
        scratch = {"measures": {}, "not_measured": {}}
        # an exit room among them: its own load is none, and the people of other stories it may bring are never added
        # to a room's own load (1004.2.3: "the occupant load from separate stories shall not be added")
        may = set(got.get("may") or []) - set(exit_ids)
        must = set(got.get("must") or []) - set(exit_ids)
        bounds = _door_bounds(scratch, {"may": sorted(may | {p["id"]}),
                                        "must": sorted(must | {p["id"]}),
                                        "outside": got.get("outside") or []}, own, names, no_share, building,
                              why_of, gross_share)
        _drop(p, name)
        mine = own.get(p["id"])
        # `who`: whether those who may pass differ from those who must, counting only rooms that bring someone
        # (exit rooms left out, as in the sum: review round 3, finding 1; a room of no load, a closet, adds no
        # one: round 4, finding 1); where they don't, the readings are named by what does separate them (GOD-190)
        loaded = {r for r in may if tuple(own.get(r) or ()) != (0, 0)}
        who = loaded != loaded & must
        if may and mine is not None:   # its own load beside the sum, so a story's sum of rooms never counts a passer twice
            # (review round 1, finding 1), and kept where the sum isn't worked out, so a story's "at least" still adds
            # the room's own (review round 2, finding 3)
            p.setdefault("more", {})[PASSED_OWN] = {"lower": mine[0], "upper": mine[1], "who": who}
        if bounds is None:
            said, ask = _room_words(scratch["not_measured"].get("moe_door_occupant_load") or "")
            # (round 7: with nobody else passing, the door's reason alone, never "other rooms' egress passes through it")
            p["not_measured"][name] = (PASSED_OPEN.format(why=said) if may else said) + ask   # (a name keeps its case)
            continue
        low, high = bounds
        (p.get("rests_on") or {}).pop(name, None)
        if (scratch.get("rests_on") or {}).get("moe_door_occupant_load"):   # its most at 7 (GOD-201): the door's
            p.setdefault("rests_on", {})[name] = scratch["rests_on"]["moe_door_occupant_load"]   # own words (r2)
        if abs(high - low) < 1e-9:
            p["measures"][name] = low
            continue
        # named by what separates the two: who passes; else the factors, with the same rooms passing; else (no one
        # passing brings anyone) the room's own readings' names, as _give names them (GOD-190)
        q, lo, hi = ((PASSED_QUESTION, PASSED_MUST, PASSED_MAY) if who else
                     (PASSED_SAME_QUESTION, PASSED_LEAST, PASSED_MOST) if loaded else (QUESTION, LOWER, UPPER))
        p.setdefault("readings", {})[name] = [{"value": low, "named": {q: lo}}, {"value": high, "named": {q: hi}}]
        if loaded and not who:
            p["not_measured"][name] = PASSED_SAME_READINGS.format(
                low=_tenth(low, "down"), high=_tenth(high, "up"),
                must=", ".join(names.get(r, r) for r in sorted(must)))
        elif who:
            p["not_measured"][name] = PASSED_READINGS.format(
                low=_tenth(low, "down"), high=_tenth(high, "up"),
                must=", ".join(names.get(r, r) for r in sorted(must)) or "none",
                names=", ".join(names.get(r, r) for r in sorted(may)))
        else:
            p["not_measured"][name] = PASSED_OWN_READINGS.format(low=_tenth(low, "down"), high=_tenth(high, "up"))


def _first(why: str) -> str:
    """A reason's first clause, without its asides in brackets (a short why, said in an aside of its own)."""
    head = why.split(": ")[0].split("; ")[0]
    while "(" in head and ")" not in head[head.index("("):]:
        head = head[:head.index("(")].rstrip()
    return head


def _drop(p: dict, name: str) -> None:
    p["not_measured"].pop(name, None)
    (p.get("readings") or {}).pop(name, None)
    p["measures"].pop(name, None)


def _room_words(said: str) -> tuple:
    """A door's reason (_door_bounds) said of the room others pass through: (its words, the one ask that ends it:
    the room's function where that settles it, else its load by hand)."""
    said = said.replace("the door's", "the room's").replace("through the door", "through the room")
    if DOOR_FLOOR_PHRASE in said:              # the building's fact or the outline settles it: nothing by hand (r3)
        return said, ""
    for tail in (STORY_FUNCTION, ": " + LOAD_STATED, ", or " + STOPS["stated_not_given"].format(
            what="the room's occupant load, worked out by hand")):
        if said.endswith(tail):                # the one ask, said once, at the end (review round 1, finding 5)
            return said[:-len(tail)], (tail if tail == STORY_FUNCTION else ": " + LOAD_STATED)
    return said, ": " + LOAD_STATED


def _door_loads(doors: list, own: dict, names: dict, no_share: str, building: dict | None = None,
                why_of: dict | None = None, gross_share: dict | None = None, later: list | None = None) -> None:
    """Each door's occupant load (`moe_door_occupant_load`, 1004.2, 1010.1.2.1) from the rooms whose egress passes
    through it (the routes' `egress_through`, model_measurement/routes/serves.py) and their own loads: two readings,
    each a sound bound, the rooms whose every way out passes through it at their lower loads (the least it serves) and
    every room whose way out may at their upper (the most), one value where they agree. A room among them whose own
    load isn't worked out leaves the door's not worked out (never a smaller sum); so does a door the routes don't
    give (their reason is kept), or one whose rooms' upper loads aren't known (`no_share`, or a story's rooms not all
    read). Where a room is open for want of a stated function, the reason asks for that function, the room mark; for
    one that is the architect's to work out, for the load by hand; else (its area, a function no table row has) the
    model's fix, each as a story's reason does. Not worked out either where a mezzanine's occupants (1004.2.2) or an
    occupied outdoor area's (1004.7, through a room's door to outside that isn't an exit) may add theirs, unless the
    building states it has neither (`mezzanines`, `occupied_outdoor_areas`: no). The most, where the door's rooms hold
    a room of a gross factor: the story's area outside every room (its corridors, stairs and walls, which a gross
    factor counts) may all be its rooms' share, so it is added at the smallest gross factor among them (the increase's
    7 sq ft where 1004.5.1 isn't ruled out), never spread over rooms that never use the door, nor in proportion over
    rooms of different factors. A door other stories' occupants may pass (`other_levels`) gets its own story's two
    bounds here and is finished once every story's load is worked out (`later`: (door, low, high); _other_stories)."""
    name = "moe_door_occupant_load"
    for d in doors:
        got = (d.get("more") or {}).get("egress_through")
        if not isinstance(got, dict):                  # the routes' reason why not stands
            continue
        bounds = _door_bounds(d, got, own, names, no_share, building, why_of, gross_share)
        if bounds is None:
            continue
        low, high = bounds
        if got.get("other_levels"):
            if later is not None:                      # finished once every story's load is known
                later.append((d, low, high))
            continue                                   # (else the routes' reason stands: never this story's alone)
        d["not_measured"].pop(name, None)
        _door_value(d, low, high, DOOR_READINGS)


def _door_bounds(d: dict, got: dict, own: dict, names: dict, no_share: str, building, why_of, gross_share):
    """(the least, the most) the door's own story's rooms bring it (_door_loads), or None with why not set."""
    name = "moe_door_occupant_load"
    b = building if isinstance(building, dict) else {}
    why_of = why_of or {}
    d["measures"].pop(name, None)
    (d.get("readings") or {}).pop(name, None)
    (d.get("rests_on") or {}).pop(name, None)
    may, must = got.get("may") or [], got.get("must") or []
    if b.get(MEZZANINES) is not False:
        d["not_measured"][name] = DOOR_MEZZANINE
        return None
    if got.get("outside") and b.get(OUTDOOR) is not False:
        d["not_measured"][name] = DOOR_OUTDOOR.format(names=", ".join(names.get(r, r) for r in got["outside"]))
        return None
    missing = [r for r in may if r not in own]
    if missing:
        whys = [why_of.get(r) or "" for r in missing]
        d["not_measured"][name] = DOOR_ROOMS_OPEN.format(names=", ".join(names.get(r, r) for r in missing)) + (
            STORY_FUNCTION if any(w == NOT_GIVEN for w in whys) else
            ": " + LOAD_STATED if any(w.endswith(LOAD_STATED) for w in whys) else "")
        return None
    low = sum(own[r][0] for r in must)
    highs = [own[r][1] for r in may]
    if any(h is None for h in highs):
        d["not_measured"][name] = no_share
        return None
    high = sum(highs)
    g = gross_share or {}
    raw = g.get("raw") or {}
    mine = [raw[r] for r in may if r in raw and raw[r][2]]
    if mine:                                   # any gross room: its share's worst case, whatever else it serves
        if g.get("rest") is None:
            d["not_measured"][name] = no_share
            return None
        low_f = min(f for _, f, _ in mine)
        if g.get("cap"):
            low_f = min(low_f, g["cap"])
        high = sum((max(a / f, a / g["cap"]) if g.get("cap") else a / f) if gr else own[r][1]
                   for r in may for a, f, gr in [raw.get(r, (0.0, 1.0, False))]) + max(g["rest"], 0.0) / low_f
    elif g.get("cap") and any(r in raw for r in may):   # net-factor rooms only, the increase not ruled out (GOD-201):
        if g.get("rest_all") is None:                     # the whole floor outside the rooms at 7 too, as the story's
            said = DOOR_FLOOR_UNKNOWN_TAKEN if b.get("occupant_load_increased") is True else DOOR_FLOOR_UNKNOWN
            d["not_measured"][name] = said.format(why=_first(g.get("why") or FLOOR_NOT_MEASURED))
            return None
        if g["rest_all"] > 0:
            high += g["rest_all"] / g["cap"]
    if g.get("cap") and g.get("floor") is not None and any(r in raw for r in may):
        # the 7 sq ft limit averaged over the story (open, so taken: principle 4): the story's whole floor at 7 less
        # the rooms this doesn't serve at their own Table 1004.5 loads (one whose load isn't known: none taken off);
        # the most of that and its rooms at 7 with the floor outside them, said beside it (review rounds 1, 2 of #677)
        averaged = g["floor"] / g["cap"] - sum(lo for r, lo in (g.get("least") or {}).items() if r not in may)
        high = max(high, averaged)
        _floor_reading(d, name, _averaged_tag(b))
    return low, high


def _net_only_why(no_share: str) -> str:
    """A story with no gross-function room: its reasons never name that share (review rounds 1, 2 of #677)."""
    return no_share.replace(GROSS_NOT_MEASURED, FLOOR_NOT_MEASURED).replace(AREAS_OVER, AREAS_OVER_NET)


def _averaged_tag(building) -> str:
    """The averaged reading's words: where the building states it takes the increase, never its card again."""
    taken = isinstance(building, dict) and building.get("occupant_load_increased") is True
    return FLOOR_AVERAGED_TAKEN if taken else FLOOR_AVERAGED


def _floor_reading(part: dict, name: str, tag: str = FLOOR_AT_SEVEN) -> None:
    """Said beside every row reading `name`: its most takes the whole floor at 7 sq ft, Gordium's reading of the floor
    1004.5.1's limit is counted over, to confirm (GOD-201); or (`FLOOR_AVERAGED`) that limit averaged over the story,
    the rooms it doesn't serve at their own loads."""
    words = part_rules.question_words([tag])
    said = part.setdefault("rests_on", {})
    if words not in (said.get(name) or ""):
        said[name] = words if not said.get(name) else f"{said[name]}; {words}"


def _door_value(d: dict, low: float, high: float, words: str, others: bool = False, **more) -> None:
    """One value where the two bounds agree, else the two named readings and `words` saying them."""
    name = "moe_door_occupant_load"
    if abs(high - low) < 1e-9:
        d["not_measured"].pop(name, None)
        d["measures"][name] = low
        return
    q, lo, hi = (DOOR_QUESTION_OTHER, DOOR_OWN_LEAST, DOOR_WITH_OTHERS) if others else \
        (DOOR_QUESTION, DOOR_MUST, DOOR_MAY)
    d.setdefault("readings", {})[name] = [{"value": low, "named": {q: lo}}, {"value": high, "named": {q: hi}}]
    d["not_measured"][name] = words.format(low=_tenth(low, "down"), high=_tenth(high, "up"), **more)


def _other_stories(later: list, stories: dict, level_names: dict, building: dict | None = None) -> None:
    """The doors other stories' occupants may pass (routes `egress_through["other_levels"]`: on the path from where
    they arrive, by a stair, an exit stair discharging, or a way that may stand anywhere, to an exit or its discharge),
    finished from their own story's two bounds (_door_loads) and the other stories' loads, as the Building Code assigns
    them (docs/decisions/2026-12-17_door_load_other_stories.md):

    - the least: their own story's least alone. Another story's occupants may all leave by another way (1005.5 spreads
      a story's capacity over its exits, never its occupants), so none of them is counted for sure;
    - the most: their own story's most, plus the largest load of the stories above that may come (1005.3.1: a stair
      serving more than one story carries each story's load "considered individually"; 1004.2.3: separate stories'
      loads "shall not be added"), plus the largest of the stories below where some may come too (1005.6: where
      stories above and below converge, "the sum of the required capacities"). Adding the discharge story's own
      occupants on the same path is 1004.2.1's cumulative load "to that point along the path of egress travel" (BCNYS
      1028.2 exception 1 lets a stair egress through areas on the level of discharge): the upper reading. Where they
      may arrive by more than one way (two stairs' rooms, two flights side by side in one, or a way that may stand
      anywhere: anything but the routes' `one_way`), each story may come by
      its own, so the stories' loads are added (1028.3: the discharge's capacity not less than "the exits being
      served"), never the largest alone (review round 1). Levels near enough to be one story (routes._close: a
      split level) are always added together, as the building's greatest story load reads them.
    Another story's outdoor areas' occupants (1004.7) aren't in its load: unless the building states none is
    occupied, the door's isn't worked out.

    A rule reading the door complies only at the most and fails only at the least, so the reading of 1004.2.3 that
    adds no story to another (a door at the stair's foot sized for the largest story alone) is never needed to pass
    one. A story's most is its load, the upper of its readings, or its proven floor-area ceiling (_story_most, the
    egress capacity check's). A story that may send occupants with none of those (no rooms read on its level among
    them) leaves the door's not worked out, saying which."""
    name = "moe_door_occupant_load"
    out_ok = isinstance(building, dict) and building.get(OUTDOOR) is False
    for d, low, high in later:
        other = d["more"]["egress_through"]["other_levels"]
        above, below = other.get("above") or [], other.get("below") or []
        beside = other.get("beside") or []        # levels that may be one story with the door's own (split levels)
        flat = list(dict.fromkeys([x for g in above + below for x in g] + list(beside)))
        most = {lv: _story_most(stories[lv])[0] if isinstance(stories.get(lv), dict) else None for lv in flat}
        open_ = [lv for lv, v in most.items() if v is None]
        said = d["not_measured"].get(name) or ""
        if open_:
            words = DOOR_OTHER_OPEN
            outside = [lv for lv in open_ if isinstance(stories.get(lv), dict)
                       and ((stories[lv].get("more") or {}).get(ROOMS_OUTSIDE))]
            # the roof's note only for a level that may be no story: never the routes' own notes (a level not listed,
            # a way in unproven: GOD-135), nor a story whose rooms lie outside its outline (its own reason, GOD-172)
            roofs = [lv for lv in open_ if lv not in ROUTES_NOTES and lv not in outside]
            mark = "".join(DOOR_OTHER_OUTSIDE.format(level=level_names.get(lv, lv), why=_story_why(stories[lv]))
                           for lv in outside) + (DOOR_OTHER_ROOF if roofs else "")
            words = words.replace(DOOR_OTHER_ROOF, mark.replace("{", "{{").replace("}", "}}"))
            d["not_measured"][name] = said + words.format(
                levels=", ".join(level_names.get(lv, lv) for lv in open_))
            continue
        if not out_ok:                  # another story's outdoor areas' occupants may come in on it too (1004.7)
            d["not_measured"][name] = said + DOOR_OTHER_OUTDOOR
            continue
        # where they may come by more than one way (two stairs, a way that may stand anywhere), each story may come by
        # its own: the stories' loads added (1028.3, "the exits being served"; review round 1, finding 5); by one way,
        # the largest (1005.3.1). Levels near enough to be one story (a group) are always added (finding 4)
        one_way = other.get("one_way") is True     # the routes': one room, its flights one above another (round 2)
        sums = [[sum(most[x] for x in g) for g in side] for side in (above, below)]
        up, down = ((max(v, default=0.0) if one_way else sum(v)) for v in sums)
        side = sum(most[x] for x in beside)        # its own story's too: always added (review of #520)
        high += side
        came = ", ".join(level_names.get(lv, lv) for lv in flat)
        other["loads"] = {"own_least": low, "own_most": high - side, "above_most": up, "below_most": down,
                          "one_way": one_way, "beside_most": side}
        _door_value(d, low, high + up + down, DOOR_READINGS_OTHER if one_way else DOOR_READINGS_OTHER_WAYS, True,
                    levels=came, up=_tenth(up, "up"), down=_tenth(down, "up"), side=_tenth(side, "up"))
        # the other stories' loads rest on their readings' words too (Gordium's, to confirm): said beside it, from the
        # stories its figure takes in alone (one way: the largest group above and below; review round 1 of GOD-203)
        took = list(beside)
        for groups, sum_ in zip((above, below), sums):
            if not one_way:
                took += [x for g in groups for x in g]
            elif groups and max(sum_) > 0:
                took += groups[sum_.index(max(sum_))]
        _carry_words(d, name, [stories[lv] for lv in dict.fromkeys(took) if isinstance(stories.get(lv), dict)])


# the readings a story's load can rest on (its `rests_on` words: _give_story's, _floor_reading's), each alone
STORY_READINGS = (STORY_COUNT, TWO_GROSS, FLOOR_AT_SEVEN, FLOOR_AVERAGED, FLOOR_AVERAGED_TAKEN)


def _carry_words(part: dict, name: str, stories: list) -> None:
    """A row whose figure takes in stories' occupant loads (a corridor's, the doors other stories' occupants pass)
    is said beside them the words their loads rest on (`rests_on`: Gordium's readings, to confirm), each once, after
    its own (GOD-203: never a figure that hides the reading it rests on)."""
    said = [str(w) for s in stories for w in [(s.get("rests_on") or {}).get("story_occupant_load")] if w]
    if not said:
        return
    have = part.setdefault("rests_on", {})
    # each reading once, never cut where its own words hold "; ": taken apart into the stories' readings (every
    # occupant-load reading a story's words can be, each alone), then said once (review rounds 1, 2 of GOD-203)
    known = [part_rules.question_words([t]) for t in STORY_READINGS]
    pieces = [r for v in ([have[name]] if have.get(name) else []) + said for r in part_rules.readings_in(v, known)]
    # (other words, learned from each other: round 3. A story's words are always STORY_READINGS', so said_once never
    # cuts a story's own stretch; a new writer of a story's `rests_on` adds its tag there: round 4)
    have[name] = "; ".join(part_rules.said_once(pieces))


def _others_through(corridors: list, doors: list, spaces: list, passages: list, names: dict) -> dict:
    """{corridor id: the rooms (by name) the model's routes say other stories' occupants may come into it from}: a
    room the routes place a stair from another story's occupants in (a door's `egress_through["other_levels"]
    ["placed"]`, model_measurement/routes/serves.py: a room holding a stair, or an exit stair that may discharge on
    the story; the corridor itself, where a stair stands in it), reaching the corridor through doors and passages (room
    separation lines) across rooms with no exterior exit door at discharge of their own. A room or exit stair with
    such a door of its own is left out (it may discharge there, as the statement says: 1028.2). Where the stairs
    aren't placed (`space_holds_stairs` not measured: every room would be one), nothing is shown and the statement
    stands. The routes can say only "may": this is the superset the statement can't be taken over, said as a may
    (round 2 of the review: a "certain" reading oscillated between missing ways and firing on maybes)."""
    mine = {c["id"] for c in corridors}
    spaces = [p for p in spaces if isinstance(p, dict) and "id" in p]
    if any("space_holds_stairs" in (p.get("not_measured") or {}) for p in spaces):
        return {}                                                # stairs not placed: nothing shown
    exits = {p["id"] for p in spaces if (p.get("measures") or {}).get("space_is_exit") is True}
    out = {}
    links, out_own, placed = [], set(), set()
    for d in doors:
        more = d.get("more") if isinstance(d.get("more"), dict) else {}
        sides = [x for x in more.get("sides") or [] if isinstance(x, str)]
        if "outside" in sides and more.get("exit_kind") == "exterior_at_discharge":
            out_own |= {x for x in sides if x != "outside"}
        if len(sides) == 2 and "outside" not in sides:
            links.append(tuple(sides))
        through = more.get("egress_through") if isinstance(more.get("egress_through"), dict) else {}
        other = through.get("other_levels") if isinstance(through.get("other_levels"), dict) else {}
        placed |= {x for x in other.get("placed") or [] if isinstance(x, str)}
    links += [tuple(x["rooms"]) for x in passages or [] if isinstance(x, dict) and isinstance(x.get("rooms"), list)
              and len(x["rooms"]) == 2]
    for src in sorted(placed):
        if src in mine:                                          # placed in the corridor itself (in it, whatever its
            out.setdefault(src, []).append(None)                 # doors outside): said so (None), not "from" it
            if src in out_own:
                continue
        if src in out_own:
            continue
        seen, todo = {src}, [src]
        while todo:
            here = todo.pop()
            for a, b in links:
                there = b if a == here else a if b == here else None
                if there is None or there in seen:
                    continue
                seen.add(there)
                if there in mine:                                # reached; walked on from where it has no
                    out.setdefault(there, []).append(names.get(src, src))   # door out (a corridor beyond: round 3)
                if there not in exits and there not in out_own:
                    todo.append(there)
    return {k: list(dict.fromkeys(v)) for k, v in out.items()}


def _corridor_loads(story: dict, mine: list, building: dict | None, through: dict | None = None) -> None:
    """Each corridor's occupant load (1020.3, Table 1020.3; 1005.3.2): the occupants whose egress the corridor
    serves, which the routes don't split between a story's corridors. It is bounded by the story's own load only
    where no other level's occupants can reach the corridor: 1004.2.3 adds no other story's load "other than for
    the egress components designed for convergence in accordance with Section 1005.6", and 1004.2.2 adds a
    mezzanine's to the room or space below it, so the bound holds only where the building states that no
    unenclosed stairway or ramp, mezzanine, convergence or exit discharge brings another level's occupants into
    a corridor (`other_level_egress_into_corridors: false`). Then two readings: none (the least it can serve) and
    the whole story's (its upper reading): a rule reading it passes only at the whole story's load and fails only
    at none, else needs review. Otherwise not worked out, with why (never the story's load as if it were the
    corridor's). Where the model's routes bring another story's occupants through a corridor (`through`:
    _others_through), the statement isn't taken for it: not worked out, saying so."""
    if not mine:
        return
    bounded = isinstance(building, dict) and building.get(OTHER_LEVELS) is False
    load = story["measures"].get("story_occupant_load")
    if load is None:
        got = [r["value"] for r in (story.get("readings") or {}).get("story_occupant_load") or []
               if isinstance(r.get("value"), (int, float))]
        load = max(got) if got else None
    for c in mine:
        c["measures"].pop("corridor_occupant_load", None)
        if bounded and (through or {}).get(c["id"]):       # the statement the model contradicts: not taken here
            c["not_measured"]["corridor_occupant_load"] = (    # a stair in it said first (None: _others_through)
                CORRIDOR_STAIR_IN_IT if None in through[c["id"]] else
                CORRIDOR_STATED_CONTRADICTED.format(rooms=", ".join(through[c["id"]])))
        elif not bounded:
            c["not_measured"]["corridor_occupant_load"] = (CORRIDOR_OTHER_LEVELS if isinstance(building, dict) and
                                                           building.get(OTHER_LEVELS) is True else
                                                           CORRIDOR_NOT_RULED_OUT)
        elif load is None:
            held = (story.get("more") or {}).get("story_occupant_load") or {}
            lacking = held.get(FUNCTION_ROOMS) if held.get(FUNCTIONS_ONLY) is True else None
            c["not_measured"]["corridor_occupant_load"] = CORRIDOR_NO_FUNCTION if lacking else CORRIDOR_NO_STORY
            if lacking:                               # the rooms the function ask is set on (never the corridor)
                c.setdefault("more", {}).setdefault("corridor_occupant_load", {})[FUNCTION_ROOMS] = list(lacking)
        else:
            c.setdefault("readings", {})["corridor_occupant_load"] = [
                {"value": 0, "named": {CORRIDOR_QUESTION: CORRIDOR_NONE}},
                {"value": load, "named": {CORRIDOR_QUESTION: CORRIDOR_STORY}}]
            c["not_measured"]["corridor_occupant_load"] = CORRIDOR_READINGS.format(load=_tenth(load, "up"))
            _carry_words(c, "corridor_occupant_load", [story])     # the story's readings' words with it (GOD-203)


def _tenth(x: float, direction: str, grouping: bool = False) -> str:
    """An occupant load (or the area it is worked from) said in words, never kinder: a load, or the upper of two
    readings, up to a tenth (more occupants is the stricter side), so a load of 49.04 never reads "49.0" beside a
    limit of 49 (merge train 9's cold review: the one formatter's rule, figures.py, for the loads train 8 says in
    words). The lower of two readings ("down") is written exactly (figures.exact: 49.04, never "49.0"): rounded down
    it could read as meeting a limit it exceeds, and rounded up it would claim more than the reading is (skeptic A)."""
    if direction == "down":
        return figures.exact(float(x), grouping)
    # snapped first (within the checker's equality of a tenth, that tenth: 49.0000004 reads 49.0, round 3)
    x = figures._snapped(float(x), 0.1)
    return f"{figures.rounded(x, 0.1, direction):{',' if grouping else ''}.1f}"


def _own_only(p: dict, area: float, entry: dict, low: float, high: float | None, no_share: str, why: str,
              shares: bool = False, averaged: bool = False, increase: bool = True) -> None:
    """A space whose story's routes aren't measured: its own load is said (OWN_ONLY) and kept in `more` (OWN_LOAD),
    never given as `space_occupant_load`, whose 1004.2 load adds the loads of the rooms whose egress passes through
    it, which only the routes tell. `shares`: `area` is the room's area less the floor its outline shares with
    another room's (GOD-194 review round 3). `averaged`: `high` is 1004.5.1's increase averaged over the story, the
    story's floor at 7 less the other rooms (review round 4 of #677), said so. `increase`: 1004.5.1's increase isn't
    ruled out (where it is, a gross room's most is its share grossed up alone, never "or at 7", #677's to-do)."""
    own = _tenth(low, "up") if high is not None and abs(high - low) < 1e-9 else \
        f"{_tenth(low, 'down')} from its own area" + (" less the floor it shares with another room" if shares else "") + (f", up to {_tenth(high, 'up')} at one occupant per 7 sq ft of the story's floor less the other rooms at "
            "their Table 1004.5 loads (1004.5.1, were it averaged over the story)" if high is not None and averaged else
            f", up to {_tenth(high, 'up')} " + ("grossed up" if entry["area"] == "gross" else "")   # (a net room:
            + (" or " if entry["area"] == "gross" and increase else "")                         # never, r5)
            + ("at one occupant per 7 sq ft (1004.5.1)" if increase or entry["area"] != "gross" else "")
                                          if high is not None else f" (the lower reading: {no_share})")
    p["not_measured"]["space_occupant_load"] = OWN_ONLY.format(own=own, area=_tenth(area, "up", True), factor=entry["factor"],
                                                               basis=entry["area"], why=why)
    p.setdefault("more", {})[OWN_LOAD] = {"area_sf": area, "factor": entry["factor"], "area_basis": entry["area"],
                           "lower": low, "upper": high}


# where a gross-function room's share of the story isn't known, the lower reading is said (never a value: the upper one
# decides a rule that more occupants make stricter)
LOWER_ONLY = " ({whose} {low}, the lower reading)"


def _gross_up(area: float, sliver: float, base: float, gross_in: float) -> float:
    """A gross-factor room's area grossed up by its share of `base` (the floor the gross rooms share, sq ft) among the
    gross rooms' areas inside the outline (`gross_in`), the room taken out to its own line (GOD-174 review round 2):
    its sliver is then both its own and floor to share. Never under the room at the outline ((area - sliver) * base /
    gross_in: a room's area is at most all the gross rooms', so the sliver adds at least as much as it takes); with no
    sliver, its area times base / gross_in."""
    return area * (base + sliver) / (gross_in + sliver)


def _story_law(own: float, gross_factors: list, gross: float | None, net_area: float, gross_area: float):
    """A story's occupant load (docs/research/2026-12-21_floor_area_readings.md §1a: the law's count where the story
    has one gross factor and no net-factor rooms, class A; with net-factor rooms 1004.3 doesn't say who gets their walls
    or a shared corridor, so Gordium's conservative reading, class B, counting them at the gross factor: never fewer
    people than the law's, so a pass on it is never kinder; with two gross factors, §1c):
    1004.5 divides "the floor area under consideration" by the factor, and a gross factor's floor area is the story's
    whole area inside its exterior walls, "without deduction for corridors, stairways, ramps, closets, the thickness of
    interior walls" (202 FLOOR AREA, GROSS). So: every room's own area / its factor (`own`), plus the area outside every
    room (corridors, stairs, walls) at the densest gross factor on the story (§1c: how two gross factors share it isn't
    said, so the share that gives the most people). A story of net-factor rooms only adds none (202 FLOOR AREA, NET
    leaves corridors, stairs and toilets out). None where the area outside the rooms can't be known: the story's gross
    area not measured, or its rooms adding up to more than it (past
    FITS_SLACK). `gross` is the caller's floor: the gross floor area and
    every room's sliver past the inner outline (GOD-174), so never under a room drawn up to the slack past it."""
    if not gross_factors:
        return own
    if gross is None or gross + FITS_SLACK < net_area + gross_area:
        return None
    # within FITS_SLACK (the caller's floor is the rooms' there, give or take a rounding of its slivers' sum: GOD-205's
    # review), the area outside the rooms is none, never less
    return own + max(0.0, gross - net_area - gross_area) / min(gross_factors)


def _give_both(part: dict, low: float, gross_up: float, high: float, increase: tuple) -> None:
    """A gross-factor room's load under two questions at once: whether its own area or its gross-up counts
    (QUESTION: Gordium's reading, its own area, to confirm) and whether the design takes 1004.5.1's increase
    (`increase`, _increase_names), its four answer pairs each one value: the own area or the gross-up as the table
    counts it, and the increased load (at least both) under either."""
    q, lo, hi = increase
    name = "space_occupant_load"
    part["not_measured"].pop(name, None)
    part.setdefault("readings", {})[name] = [
        {"value": low, "named": {QUESTION: LOWER, q: lo}}, {"value": gross_up, "named": {QUESTION: UPPER, q: lo}},
        {"value": high, "named": {QUESTION: LOWER, q: hi}}, {"value": high, "named": {QUESTION: UPPER, q: hi}}]
    part["not_measured"][name] = (
        f"given as readings ({_tenth(low, 'down')} from the room's own area, Gordium's reading, to confirm; "
        f"{_tenth(gross_up, 'up')} grossed up by the story's corridors, stairs and walls; {_tenth(high, 'up')} at "
        f"1004.5.1's increase, up to one occupant per 7 sq ft, which the building "
        + ("states it takes" if q == INCREASE_TAKEN else "doesn't state it doesn't take")
        + "): a rule reading it complies only if it complies under every one, fails only if it fails under every one")


def _increase_names(building) -> tuple:
    """The question, and its two answers, that name readings differing by 1004.5.1's increase alone: the fact not
    stated (INCREASE_QUESTION: the building fact's own card asks it), or stated taken (INCREASE_TAKEN: the design's own
    load, up to one per 7 sq ft, isn't given, so a person's review; never "not stated" of a fact the building states,
    review round 2 of #602)."""
    taken = isinstance(building, dict) and building.get("occupant_load_increased") is True
    return (INCREASE_TAKEN if taken else INCREASE_QUESTION), AS_TABLE, INCREASED


def _give_story(story: dict, law: float, high: float, gross: bool, names: tuple, reading: tuple = ()) -> None:
    """A story's load: one value (the count) where 1004.5.1's increase is stated not taken or changes nothing;
    else two readings of whether the design takes it, the count and the increased one. `gross`: whether a
    gross factor counted the area outside the rooms (else its rooms' net areas alone: 202 FLOOR AREA, NET).
    `reading`: the questions (STORY_COUNT, TWO_GROSS) whose Gordium's conservative reading the count is (research note
    §1a class B, net-factor rooms beside a gross use; §1c, two gross factors), never the law's: said to confirm beside
    every row that reads it, one value or two (review rounds 5 and 6 of #602), never holding a pass (`rests_on`: never
    fewer people than the law's, so a pass on it is the law's); its readings are named by them too, so a mixed result
    says it."""
    name = "story_occupant_load"
    story["not_measured"].pop(name, None)
    words = part_rules.question_words(list(reading)) if reading else ""
    if reading:
        said = story.setdefault("rests_on", {})
        said[name] = words if not said.get(name) else f"{said[name]}; {words}"
    if abs(high - law) < 1e-9:
        story["measures"][name] = law
        return
    q, lo, hi = names
    mine = {q: {STORY_COUNT: REST_AT_GROSS, TWO_GROSS: DENSER}[q] for q in reading}
    story.setdefault("readings", {})[name] = [{"value": law, "named": {**mine, q: lo}},
                                              {"value": high, "named": {**mine, q: hi}}]
    story["not_measured"][name] = (
        f"given as two readings ({_tenth(law, 'down')} "
        + ("as Gordium counts it (its reading, to confirm: " + words + "), " if reading else
           "as Table 1004.5 counts it, ")
        + ("the story's whole gross area included" if gross else
           "its rooms' net areas, corridors, stairs and toilets left out (202 FLOOR AREA, NET)")
        + f"; {_tenth(high, 'up')} at 1004.5.1's increase, up to one occupant per 7 sq ft, which the building "
        + ("states it takes" if q == INCREASE_TAKEN else "doesn't state it doesn't take")
        + "): a rule reading it complies only if it complies under both, fails only if it "
        f"fails under both")


def _give(part: dict, name: str, low: float, high: float | None, no_share: str, increase: tuple | None = None) -> None:
    """One value where the readings agree; two named readings where they differ; none where the upper one can't
    be worked out (the gross share isn't known: `no_share` says why). `increase` (_increase_names): the upper reading
    is 1004.5.1's increase, not the gross-up, so the readings are named by that question (review round 2 of #602: a
    net room's, or an apartment's 690 / 7 against 690 / 200, said as Gordium's reading of its own area, asked the
    reading confirmed, which settles nothing)."""
    if high is None:
        part["not_measured"][name] = no_share
        return
    part["not_measured"].pop(name, None)
    if abs(high - low) < 1e-9:
        part["measures"][name] = low
        return
    if increase is not None:
        q, lo, hi = increase
        part.setdefault("readings", {})[name] = [{"value": low, "named": {q: lo}}, {"value": high, "named": {q: hi}}]
        part["not_measured"][name] = (
            f"given as two readings ({_tenth(low, 'down')} from the room's own area; {_tenth(high, 'up')} at 1004.5.1's "
            f"increase, up to one occupant per 7 sq ft, which the building "
            + ("states it takes" if q == INCREASE_TAKEN else "doesn't state it doesn't take")
            + "): a rule reading it complies only if it complies under both, fails only if it fails under both")
        return
    part.setdefault("readings", {})[name] = [{"value": low, "named": {QUESTION: LOWER}},
                                             {"value": high, "named": {QUESTION: UPPER}}]
    part["not_measured"][name] = (f"given as two readings ({_tenth(low, 'down')} from the room's own area, Gordium's reading, "
                                  f"to confirm; {_tenth(high, 'up')} grossed up by the story's corridors, stairs and "
                                  f"walls): a rule reading it complies only if it complies under both, fails only if "
                                  f"it fails under both")


# ---- the building's greatest story occupant load (the needs-review audit's three-or-more-exits fix) ----------------
# 1007.1.2 ("Where access to three or more exits is required") is a flag: three are required from a story or
# occupiable roof of more than 500 (Table 1006.3.3: "1-500 2 501-1,000 3") or a space of 501 or more (1006.2.1.1), and
# a space's load is part of its story's (1004.2.1). So where no story can hold more than 500, it doesn't apply.
GREATEST = "story_occupant_loads_at_most"
CLOSE_FT = 7.5           # 1208.2's least ceiling height: two levels closer than this may be one story (a split level)
GREATEST_WORDS = ("no story holds more than {n:,} occupants ({each}), every level of the model drawn with rooms and the "
                  "building stating no occupied outdoor areas (an occupiable roof's own count, 1006.3.3), no "
                  "mezzanine (1004.2.2), no area counted by seats, lanes or actual load and no special egress space "
                  "(402.8.2), no fixed seating and not underground or a high-rise, no two levels' floors closer than "
                  "7 ft 6 in; and the building is Group R-2 or stated not a high-rise, so 403.5.2's additional "
                  "stairway isn't asked")
GREATEST_NOT = {
    "levels": "every level of the model isn't known to be drawn (a story with nothing drawn may hold occupants): {why}",
    "level_empty": "{name} has no rooms drawn: a story whose occupants aren't counted may be on it",
    "levels_close": "{a}'s and {b}'s floors are only {gap} apart (under 1208.2's least ceiling height, 7 ft 6 in): "
                    "they may be one story (a split level), whose occupants are both levels' together",
    "fixed_seats": "the building states it has fixed assembly seating: fixed seats count by the seat (1004.6), never by "
                   "a room's area, so a story's count may miss occupants",
    "fact": "Gordium needs the building to state {what} (it is blank, or stated otherwise): a story's count may "
            "otherwise miss occupants it serves",
    "story": "the occupant load of {name} isn't worked out, nor bounded by its floor area: {why}",
}
GREATEST_FACTS = {OUTDOOR: "that its occupants use no outdoor areas (Gordium: Occupied outdoor areas: an occupiable "
                           "roof has its own exits, 1006.3.3)",
                  MEZZANINES: "that it has no mezzanine (Gordium: Mezzanines: a mezzanine's occupants add to a room "
                              "on an adjacent level, 1004.2.2)",
                  # whatever path a story's load took: a mall's own load is its gross leasable area's (402.8.2.1), fixed
                  # seats count by the seat (1004.6), never its rooms' functions
                  NOT_BY_AREA: "that it has no area counted by seats, lanes or actual load (Gordium: Loads not by area: "
                               "fixed seats, 1004.6; bowling lanes; concentrated business use, 1004.8; a mall, 402.8.2)",
                  "special_egress_spaces": "that it has no space with exits or a travel limit of its own (Gordium: "
                                           "Special egress spaces: a covered or open mall's load is its own, 402.8.2)"}


def greatest_story_load(parts: dict, levels: dict | None, building: dict | None) -> dict:
    """The most occupants any story of the building can hold, over every reading of each story's load, as a building
    measure ({"measures": {GREATEST: n}, "not_measured", "more"}): each story's load worked out from its rooms'
    functions (its upper reading where it has two), else its floor-area ceiling where that is proven (_bounds: the
    building states no area counted by seats, lanes or actual load, no occupied outdoor areas, no mezzanine; never a
    ceiling only stating facts would prove), rounded up to a whole person (500.4 is 501 people). Measured only where
    every level of the model that may be a story is one with rooms (`levels`: the routes' building level facts,
    story_place.building, whose count is measured only where every level is listed), and the building states, whatever
    the path, no occupied outdoor areas (an occupiable roof, 1006.3.3's "each story and occupiable roof"), no mezzanine
    (1004.2.2 adds a mezzanine's occupants to a room on an adjacent level), no area counted by seats, lanes or actual
    load and no special egress space (a mall's load is its own, 402.8.2.1): a story's count may otherwise miss
    occupants it serves. An upper bound only: the flag it feeds is set aside on it, never failed."""
    out = {"measures": {}, "not_measured": {}, "more": {}}

    def none(why):
        out["not_measured"][GREATEST] = why
        return out

    b = building if isinstance(building, dict) else {}
    lv = levels if isinstance(levels, dict) else {}
    above = (lv.get("measures") or {}).get("stories_above_lowest_at_most")
    ids = (lv.get("more") or {}).get("level_ids")
    if not isinstance(above, int) or isinstance(above, bool) or not isinstance(ids, list) or len(ids) != above + 1:
        why = next(iter((lv.get("not_measured") or {}).values()), "the model's levels aren't read")
        return none(GREATEST_NOT["levels"].format(why=why))
    for fact, what in GREATEST_FACTS.items():
        if b.get(fact) is not False:
            return none(GREATEST_NOT["fact"].format(what=what))
    if b.get("assembly_fixed_seating") is True:          # fixed seats count by the seat (1004.6), never by the area
        return none(GREATEST_NOT["fixed_seats"])
    stories = {s.get("id"): s for s in parts.get("story") or [] if isinstance(s, dict)}
    names = dict(zip(ids, (lv.get("more") or {}).get("levels") or ids))
    spans = (lv.get("more") or {}).get("level_floors_ft")
    ok = lambda z: isinstance(z, (int, float)) and not isinstance(z, bool)
    if not isinstance(spans, list) or len(spans) != len(ids) or \
            not all(isinstance(f, list) and len(f) == 2 and all(ok(z) for z in f) for f in spans):
        return none(GREATEST_NOT["levels"].format(why="the levels' floors aren't given"))
    for (a, fa), (b, fb) in zip(zip(ids, spans), zip(ids[1:], spans[1:])):
        gap = fb[0] - fa[1]                              # the next level's lowest floor over this one's highest
        if gap < CLOSE_FT:                               # two levels that may be one story: its load is both's
            return none(GREATEST_NOT["levels_close"].format(a=names.get(a, a), b=names.get(b, b), gap=f"{gap:g} ft"))
    each, most = [], 0.0
    for lid in ids:
        story = stories.get(lid)
        if story is None:
            return none(GREATEST_NOT["level_empty"].format(name=names.get(lid, lid)))
        name = story.get("name") or lid
        got, how = _story_most(story)
        if got is None:
            why = (story.get("not_measured") or {}).get("story_occupant_load") or "not worked out"
            return none(GREATEST_NOT["story"].format(name=name, why=why))
        each.append(f"{name}: {how}")
        most = max(most, got)
    n = math.ceil(most - 1e-9)
    out["measures"][GREATEST] = n
    out["more"]["greatest_words"] = GREATEST_WORDS.format(n=n, each="; ".join(each))
    return out


def _beside_persons(v: float) -> str:
    """A story's load said beside the greatest story load's whole persons (math.ceil(most - 1e-9)), up to a tenth
    with the same margin, so the words never read a tenth below the count (49.0000004 and 49.00000005 are 50
    persons: "49.1"; round 4)."""
    return f"{math.ceil(v * 10 - 1e-8) / 10:,.1f}"


def _story_why(story: dict) -> str:
    """Why the story's own load isn't worked out, in its own words (the lower reading's figure left out: the door's
    words say only why), or that it isn't."""
    why = (story.get("not_measured") or {}).get("story_occupant_load")
    if not isinstance(why, str) or not why.strip():
        return "its occupant load isn't worked out"
    return re.sub(r" \([^()]*, the lower reading\)", "", why).rstrip(" ;,:")


def _story_most(story: dict) -> tuple:
    """(the most occupants the story can hold, how that is known) or (None, None): its load, its upper reading, or its
    proven floor-area ceiling."""
    ok = lambda v: isinstance(v, (int, float)) and not isinstance(v, bool) and v == v and 0 <= v < float("inf")
    v = (story.get("measures") or {}).get("story_occupant_load")
    if ok(v) and "story_occupant_load" not in (story.get("not_measured") or {}):
        return v, f"{_beside_persons(v)} from its rooms' functions"
    readings = (story.get("readings") or {}).get("story_occupant_load")
    if isinstance(readings, list) and readings and all(isinstance(r, dict) and ok(r.get("value")) for r in readings):
        top = max(r["value"] for r in readings)
        return top, f"at most {_beside_persons(top)} from its rooms' functions and areas (the larger of its readings)"
    bound = ((story.get("bounds") or {}).get("story_occupant_load") or {}).get(BOUND)
    if ok(bound) and not isinstance(bound, bool):
        return bound, f"at most {bound:,} by its floor area (one occupant per 5 sq ft, Table 1004.5's densest)"
    return None, None
