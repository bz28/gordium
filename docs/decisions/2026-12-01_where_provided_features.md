# Where-provided features: one yes/no each, a No sets aside only what the feature alone reaches (2026-12-01)

**Purpose:** which features of a building the Building Code check now asks about, which rules a No sets aside and why each section qualifies (or doesn't), and how the model can overrule a No.\
**For:** engineers adding Building Code rules or marks; reviewers; Ben.\
**Kept current by:** the engineer who adds a rule whose law applies only where a building has some feature, in the same branch.

## The problem

The needs-review audit of the four-unit apartment ([2026-12-01](../audits/2026-12-01_four_unit_needs_review.md)) found
221 of its 565 results in review (39%) were rules for features the building may not have at all (fire windows, ramps,
elevators, shafts, exit passageways...). Nothing asked whether it had them, so each showed as a person's check for
every building, mixed in with the real ones.

## The decision

Each feature is one building fact the architect states on Project Information (Revit: a Yes/No mark), asked on the
Setup form only where it can change a row (`design_checker/setup_facts.py`, PR #346's rule):

- **Yes**: the rules stay as they were (a person's check).
- **No**: only the rules whose law applies solely where the building has the feature are set aside: **not
  applicable, never a pass**. Their line says so: "Not applicable, as you stated: the building has no exit passageway
  (Gordium: Exit passageways: No). This rests on your statement, not on the model: if the building has one, this
  applies" (`egress._flag_item`).
- **Blank**: not stated; the rules need review and the row asks the question.
- **The model shows the feature, the answer is No**: a clash. The No isn't read; the rows stay in review, say what
  the model shows, and their card asks the architect to correct the answer or the model
  (`code_scope.features_shown`, `egress._feature_clashes`). Where the answer is blank and the model surely shows the
  feature, it is a Yes (never asked).
- **The model's rooms or doors aren't read, the answer is No**: a No resting on room marks (smoke partitions, special
  rooms or uses) isn't taken where the rooms aren't all read: none sent or sent as null, the host's `rooms_not_read`
  (PR #393), enclosed areas with no room drawn (or those areas not sent as a list), or a story with no indoor room
  read (the measuring's own `interior._unread_stories`). Likewise a No resting on door marks (exit passageways,
  horizontal exits, exterior exit stairways, special door hardware) where no doors are sent or they are null. The
  rows stay in review, saying "Gordium can't check your No", and their card asks to fix the model (never called a
  contradiction: the No may be right).
- **An answer that can't be read** (a mark holding neither Yes nor No): said on its rows, which stay in review and
  ask it again, Yes or No. It never decides which code governs (`code_scope.NOT_FOR_DECIDING`).
- **Never "Met (as you stated)"**: a No only ever sets rows aside as not applicable. The features aren't stated facts
  (no `stated: true` in `proposed_measures.yaml`), so no rule's `met_when` may read one (the rule checks refuse it),
  and they appear only in rules' `applies_when`, never in a check.

Ramps reuse the tick the house check already has, **Gordium: This house has no ramps** (`has_none: ramp`), worded now
for any building (the Setup form says "This building has no ramps"): ticked, the Building Code's 1012 rules are set
aside; ticked beside a ramp the model draws, the tick isn't read.

What the model can show today (`code_scope.features_shown`): a door marked an exit into an exit passageway, a
horizontal exit or an exterior exit stair or ramp (`doors[].exit_kind`); a door whose hardware is panic hardware
(`doors[].hardware`); a corridor whose walls are marked smoke partitions (`rooms[].walls_smoke_partitions`); a ramp
drawn (`ramps`); and the new `features_drawn` key (an elevator, escalator or lift; a shaft opening that isn't an exit
stair's), which the Revit reader fills in a later PR. A model that shows none never says the building has none: it
may hold only some floors.

## The features, and the law behind each No

Each section's own scope words were read before it was mapped (the BCNYS 2025 text in each rule's quote). A section
whose law reaches anything beyond the feature stays a person's check whatever the answer.

| Fact (Revit mark) | Rules a No sets aside | Stays, and why |
|---|---|---|
| `fire_rated_glazing` (Fire-rated glazing: a fire window, or any glass, rated or not, in a fire door, its sidelights or transom) | 29: 716.1.2.1 to 716.1.2.2.3, 716.2.1.3, 716.2.5.x (716.2.5.1.2.1 also needs horizontal exits), 716.2.9.5, 716.3.x | Table 716.1(3): it rates every window in a rated wall and forbids one in a fire wall or party wall, so a plain window there truthfully answers No (review round 1); 716.3.4: its third sentence rates every exterior wall opening 705 requires protected, a fire window or not |
| `special_fire_protectives` (Fire shutters or special fire doors; an oversized fire door is one larger than its listing's tested size) | 9: 716.2.6.7, 716.2.7, 716.2.8, 716.2.9.2, 716.2.9.6, 716.4 to 716.4.3 | |
| `smoke_barriers` | 11: 709.3 to 709.8, 711.2.4.4, 714.5.4, Table 716.1(2)'s smoke barrier doors | 709.5.1 (Groups I-1, I-2, ambulatory care) untouched |
| `smoke_partitions` | 9: 710.3 to 710.7 (710.4.1 also needs elevators) | 710.8: 509.4.2 asks its smoke dampers of incidental-use walls too (review round 1); 710.5.3 (Group I-2) untouched |
| `elevators` (Elevators or lifts) | 1003.7, 1009.4.1, 1009.5, 1009.8, 1020.2.1, 1023.10, 708.4.1; with others: 710.4.1, 1010.2.14 (and special door hardware), 712.1.9 and 713.x (or shafts: a hoistway is one) | 1009.2.1: it *requires* an elevator; 1009.8.1, 1009.8.2 and 1009.11: 1010.2.4 item 8 asks a two-way system at a locked door from an outdoor area too (review round 1) |
| `areas_of_refuge` | 7: 1009.6.1, 1009.6.3 to 1009.6.5, 1009.7.1, 1009.7.3, 1009.9 | 1009.7: it *requires* an exterior area for assisted rescue where the discharge isn't accessible; 1009.10: its item 1 reaches every exit that isn't an accessible means of egress |
| `shafts_or_floor_openings` (Shafts or floor openings; an exit access stairway enclosed per 1019.3 counts) | 13: 712.1.9, 713.2 to 713.11, 713.14, each only with elevators No too (a hoistway is a shaft) | 713.1: its second sentence encloses every interior exit stairway per 1023; 713.12: an exit stair enclosure may end at its top enclosure (707.5 exception 2, review round 1) |
| `exit_passageways` (a stair enclosure extended at grade to the outside door counts, review round 1) | 11: 1024.1 to 1024.9, 1023.3.1, 707.3.4 | |
| `horizontal_exits` | 8: 1026.1 to 1026.5, 707.3.5; 716.2.5.1.2.1 with fire-rated glazing | |
| `egress_balconies` (an exterior walkway or breezeway unit doors open onto counts; Egress balcony increase Yes says there is one, review round 1) | 1021.1 to 1021.4 | 705.2.3.1: every combustible balcony or similar projection; 903.3.1.2.2: corridors too |
| `exterior_exit_stairways` | 1027.2 to 1027.6 | |
| `smoke_control_system` (Smoke control or pressurization) | 15: 909.20 to 909.20.6.2, only beside Smokeproof enclosures None (909.6.3 holds every pressurized stair or hoistway to 909.20, smokeproof or not) and the building stated not underground, not a high-rise and not aircraft-related (909.20 applies "where required by Section 1023.12", which those three can bring: as 1023.12.1 already reads it, review round 1) | 909.1: "where they are required by other provisions" (an atrium, a stage, a mall, smoke-protected seating, Group I-3, an underground or high-rise building...), more than any short list of facts rules out; the requirements to provide them (1023.12, 403.5.4, 405.7.2) |
| `special_rooms_or_uses` (one checklist) | 17: 806.8, 903.2.5.3, 903.2.9.2, 903.2.10.1, 903.2.10.2, 903.2.11.2, 903.2.11.4, 903.2.11.5, 905.3.6, 907.2.9.3, 907.2.10.2, 907.2.11.8, 1010.2.8.2, 1010.2.15, 1015.5 to 1015.7 | 903.2.11.6: an index of other sections' sprinkler requirements (incidental uses, live/work units, unlimited area buildings, the Fire Code's own list) |
| `special_interior_finishes` (one checklist: exposed foam insulation, foam mouldings, plastic toilet partitions and heavy or mass timber under a finish named, review round 1) | 16: 802.7, 803.3 to 803.12, 803.15.3, 806.6.1 | |
| `special_door_hardware` (one checklist) | 8: Table 1010.2.4, 1010.2.8.3, 1010.2.8.4, 1010.2.9 to 1010.2.12.1 (and 1010.2.14 with elevators) | 1010.2.4: its item for dwelling unit doors' night latches, dead bolts and chains reaches nearly every apartment |
| `alternative_systems` (one checklist) | 4: 903.1.1, 907.2.11.7, 1013.5.1, 1013.6.2 | 1013.6.1: its words say every exit sign (Gordium's reading, to confirm, is externally lit signs only); 1013.6.3: 2702.2.6 sends every exit sign's emergency power there (review round 1) |
| `accessory_occupancies` | 508.2.1, 508.2.2, 508.2.4 | |
| `building_has_ramps` (the "no ramps" tick; a sloped site walk and a garage drive people walk out on count, review round 1) | 17: 1012.2 to 1012.10 | |

Chapter 7 part f (2026-12-23, docs/decisions/2026-11-26_ny_building_chapter_7.md) adds 29 flags to this table's facts,
by the same test (its law applies only where the building has the feature): Fire-rated glazing 2 (716.2.5.4.1,
716.3.2.1.1.1), smoke barriers 3 (709.2, 715.9, 717.5.5), smoke partitions 2 (710.2, 717.5.7), horizontal exits 2
(717.5.1.1, 717.5.2.1), shafts or floor openings 20: 10 with Elevators or lifts too, where the shaft may be a hoistway
(712.1.3 to 712.1.3.2, 712.1.10, 712.1.10.2, 713.3, 713.12.1, 717.1.1, 717.5.3, 717.5.3.1), and 10 alone (floor
openings, atriums and chutes: 707.3.6, 712.1.2, 712.1.7, 712.1.10.1, 712.1.13.1, 713.13.1 to 713.13.3, 713.13.6, 716.2.6.3). It
sets five aside from none: 703.4 (rated glazing may be part of a wall, which Fire-rated glazing doesn't ask), 712.1.8,
712.1.10.3 and 712.1.15 (a chimney, a duct or a skylight may not read as a floor opening), and 717.2.1 (Smoke control
or pressurization is read only beside the facts that can require one). 223 in all.

Left out, so still a person's check: the egress courts (1029.2, 1029.3: BCNYS 202 makes "a court or yard which
provides access to a public way" an egress court, so most buildings' exit discharge may cross one and a No isn't
clean), the construction type (705.2.1, 705.2.2, 705.4, 705.7.1: a classification, not a feature; 705.4 reaches
every building), curtain walls (705.10.1) and parapets (705.12 *requires* a parapet; 705.12.1 binds a required one).
Each is one row or a reading, not worth a question yet.

## How we know

- On the four-unit apartment with Setup answered (the audit's version b), the 17 facts left blank change no row;
  answered No with the ramps ticked, 194 rows go from needs review to not applicable and nothing else moves (none to
  a pass), 565 to 371 in review; answered Yes, nothing moves. Of the audit's 221, the 27 left are the rows above that
  stay (review round 1 kept nine more than first drafted: Table 716.1(3), 909.1, 713.12, 1009.8.1, 1009.8.2, 1009.11,
  710.8, 1013.6.1, 1013.6.3).
- Beside the model, the architect's own other statements also overrule a No: an egress balcony increase taken (an
  egress balcony), Group I-3 (a correctional occupancy) or R-1 (a hotel), a hotel, motel or bed-and-breakfast use, or
  rooms let for profit (a lodging house); a room whose function is a commercial kitchen or a parking garage, or a mark
  that can't be read, may show one, so a No beside it isn't read either. A feature the model may show but can't be
  read, left blank, is never asked (no answer would settle it): its rows ask to fix the model. A lot use that may be a
  special use (a parking garage, a restaurant, a dormitory or fraternity house, motor vehicle sales), like a room's
  function, is a person's check: a No beside it isn't read, and the question isn't asked (review round 2).
- Done (GOD-11, the checklist-from-model PR, eval 2026-12-15 C1): the Revit reader sends `features_drawn` (drawn
  elevators, shaft and floor openings none a stair stands in, from the Setup checklist's own read, links included).
  Still to do: a door's exit or hardware mark it can't read (today dropped with a note, so read as
  no mark) goes to the worker as typed, so a No beside it isn't read; a room function outside Table 1004.5's list is
  read as one that may be a special use.
- Every rule reading a feature fact has a Yes and a No worked example (the rule checks run them), and
  `packages/design_checker/tests/test_where_provided_features.py` pins the mapping, the words, the clashes and that
  no answer to these facts ever turns a row into a pass.
