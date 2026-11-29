# Needs-review audit: the four-unit apartment (2026-11-29)

**Purpose:** every result the four-unit apartment leaves in "needs review", sorted by why it isn't settled, and the fixes ranked by how many results each settles per unit of work, with the risk of each.\
**For:** Ben, the coordinator and the engineers choosing what to build next.\
**Kept current by:** nobody: a dated record. A later audit gets its own file.

The founder's words: "the whole point is to ask the architect as few questions as needed". The project rule (derive before asking): anything the model shows is measured, anything Revit already stores is read, and only what neither shows is asked, once. This audit counts how far the apartment is from that, row by row, on main at `24addad04` (2026-11-29).

## What was checked

The pane's answer for the four-unit apartment is the checker's answer to `test_data/test_sites/new_york/ithaca_city/four_unit_apartment/revit_check_site_request.json` (the Revit add-in's 2026-11-23 recording; `apps/revit_addin/tools/evals/make_apartment_answer.py` makes it). Two versions:

- **(a) As the request stands.** Zone R-3a, use multiple family, nothing else stated.
- **(b) With the Setup facts an architect would state.** Lot: 4 dwelling units, 0 rooms let for profit, new construction, 1 primary building of the lot's use, 2 stories, not a corner lot, no ADU, no home business, no stream within 20 ft, no R-1 land next door. Building: Group R-2, NFPA 13R, 2 stories above grade plane, the 13R heights within limits, no standpipe, not every unit with a separate means of egress, and No to every yes/no that is obviously No for a small apartment (atrium, fixed seating, special egress spaces, merchandise pads, R-2 sleeping units, increased occupant load, mezzanines, loads not by area, ambulatory care, corridors inside units, voice alarm, high-rise, underground, stages, aircraft, service corridors, assembly spaces, existing building work, care facility, townhouse units, outdoor areas, other levels into corridors, manual fire alarm). The 1031 escape-opening statement is left blank: the design doesn't say it.

A row "needs something from you" when one of its asks is a question, a mark, a model fix, a survey, a measurement by hand or an open question; the rest are "confirm against the code" (the pane's split, `ResultViews.FromYou`).

| | Needs review | Needs something from you | Confirm against the code | Complies | Doesn't apply |
|---|---|---|---|---|---|
| (a) as the request stands | **1,192** | 403 | 789 | 1 | 1 |
| (b) with the Setup facts stated | **543** | 102 | 441 | 58 | 353 |

The coordinator's figure (652 = 87 + 565, the #299 renders: R-2, 13R, 2 stories, every yes/no answered No) came from an earlier main and a Setup that left the lot facts and the standpipe blank. On today's main, "every yes/no No" (13R heights within limits answered No too) gives 563 (114 + 449) with 6 fails; (b) answers the 13R heights Yes, as an architect of a two-story building would.

## The headline numbers

**Rows by class, (b) with the Setup facts stated (543 rows):**

| Class | Rows | Share |
|---|---|---|
| 1. Wrongly not narrowed (stated facts already settle it) | 15 | 3% |
| 2. Derivable from the geometry already sent | 47 | 9% |
| 3. Revit stores it, Gordium doesn't read it | 34 | 6% |
| 4. One fact asked many times (one question settles N rows) | 180 | 33% |
| 5. A true person's check | 228 | 42% |
| 6. Something else (the demo model's own gaps) | 39 | 7% |

**(a) as the request stands:** the 543 rows above, plus **649 rows** that only the Setup facts settle (class 4: one fact, many rows). **352** of those 649 never ask the fact they wait on: they show as "confirm against the code" (the Chapter 4 hospital, jail and mall sections, 1030's assembly seating), so the architect is sent to read 37 rows of Section 407 (Group I-2 hospitals) that a single answer, "Group R-2", removes.

**Distinct questions, the real metric.**

| | Today | After the fixes for classes 1 to 4 |
|---|---|---|
| (a) as sent | 117 distinct "from you" asks + 60 code sections to confirm + 75 "decide" items | about 30 Setup questions (those that settle any row here) + 23 design questions |
| (b) Setup stated | 76 distinct "from you" asks (60 of them model fixes, mostly one per door or room) + 44 code sections + 47 "decide" items | 23 design questions (or about 8, with the where-provided features asked as one checklist) |

Classes 1 to 3 need no question at all: the answer is already stated, drawn or stored. The 30 Setup questions that matter for this building, by rows each settles when it is the last one left (rows still in review if only that fact were blank): occupancy groups 498, fixed assembly seating 63, assembly spaces 61, existing-building work 55, special egress spaces 27, high-rise 16, aircraft-related 12, sprinkler system 10, underground 9, stories above grade plane 9, stages 9, 13R heights 9, ambulatory care 9, outdoor areas 6, ADU 6, voice alarm 5, atrium 5, standpipe 4, mezzanines 4, loads not by area 4, primary buildings 2, home business 2, R-2 sleeping units 2, and 1 each for the stream, rooms let for profit, dwelling units, corner lot, conversion, egress balcony increase and R-1 land. Ten more Setup yes/nos settle nothing for this building (care facility, townhouse units, service corridors, separate means of egress, other levels into corridors, occupant load increased, merchandise pads, manual fire alarm, corridors inside units, primary buildings same use): for a four-unit R-2 they need not be asked.

## Class 1: wrongly not narrowed (15 rows)

The answer is already stated; the rule just doesn't read it.

| Rows | What | Why it's already settled | Source checked |
|---|---|---|---|
| 3 | Smokeproof enclosures, 1023.12 to 1023.12.2 | 1023.12 requires them only "Where required by Section 403.5.4, 405.7.2 or 412.2.2.1" (high-rise, underground, airport traffic control tower), all three stated No. Open PR C (the smokeproof enclosures mark) sets 1023.12.1 and 1023.12.2 aside on these facts, but keeps 1023.12 itself shown unless every stair is stated a smokeproof enclosure | BCNYS p.347-348 |
| 1 | Fire command center, 911.1 | required "where required by other sections" (403.4.6 high-rise, 412.2.3.2 airport traffic control towers: the only two the whole book has), in high-rise buildings, and F-1/S-1 over 500,000 sq ft: stated No / R-2 alone | BCNYS p.305, p.89, p.108 (a search of all 813 pages for "fire command center") |
| 6 | Areas of refuge, 1009.6 to 1009.6.5 | "Every required area of refuge": 1009.3.3 exception 5 sets them aside "at stairways in Group R-2 occupancies", and 1009.4.2 exception 2 at elevators in a building sprinklered per 903.3.1.1 or 903.3.1.2 (13R counted here) | BCNYS p.320-321 |
| 5 | Group I-4 day care classification, 308.5 to 308.5.4 | the care facility is stated No; the rules don't read it (care_facility isn't a building measure yet) | BCNYS p.79 |

**Not class 1 though they look it:** the smokeproof enclosure details (909.20 to 909.20.6.2, 15 rows) and smoke control's scope (909.1): 909.6.3 says "Where stairways or elevator hoistways are pressurized, such pressurization systems shall comply with Section 909 as smoke control systems, in addition to the requirements of Sections 909.20" (p.275), so a stair pressurized by choice is held to them in any building; one question ("are any stairways or hoistways pressurized?") settles all 16 (class 4). also 1010.2.15 (correctional facilities), 903.2.10.1 and 903.2.10.2 (parking garages), 1010.2.8.2 (electrical and battery rooms): earlier review rounds kept them on every building on purpose (staff housing inside a prison; a garage accessory to any group; battery rooms aren't among the special egress spaces). Each is one where-provided question (class 4).

## Class 2: derivable from the geometry already sent (47 rows)

| Rows | What | What the geometry gives | Note |
|---|---|---|---|
| 18 | Emergency escape openings, 1031 | 1031.2 asks Group R-2 for openings only "in stories with only one exit"; both stories' two exits are measured | needs a reading: are openings provided anyway held to 1031.3 to 1031.6? |
| 8 | Egress through intervening rooms, 1016.2 (4 gaps each: a lockable room, another room, an electrically locked lobby, a kitchen or store room) | the routes are measured room to room, and each room's lockable mark and use are sent | a measuring gap: 32 "check by hand" asks |
| 5 | Heights above fire department access: 903.2.11.3 (55 ft), 905.3.1 (30 ft, both stories), 905.3 and 1023.13 | level elevations are sent (the top floor is about 10 ft up) | needs the lowest level of fire department vehicle access (the grade) |
| 5 | Fire separation distance, Table 705.5, 705.5, Table 705.9, 705.9.1, 705.3 | the lot lines and the exterior walls are sent | the rating also needs the construction type (class 4) |
| 4 | Stories without openings, 903.2.11.1 to 903.2.11.1.3 | the openings and the floor area (1,800 sq ft) are sent | |
| 3 | Nothing below the level of exit discharge: 1005.6, 1023.8, 1009.2.1 | the levels sent show nothing below Level 1 | |
| 2 | Accessory area, 508.2.3 | the net floor area isn't measured yet | open question 3 also |
| 1 | Three or more exits, 1007.1.2 | each story's occupant load is measured at most 500: two exits are required | |
| 1 | Multiple tenants, 1016.2.1 | the routes show no unit's path passes through another unit | |

## Class 3: Revit stores it, Gordium doesn't read it (34 rows)

| Rows | What | Where Revit holds it |
|---|---|---|
| 17 | Ramps, 1012 | the Ramps category (none drawn), read with a "these are all the ramps" tick as the stairs are |
| 8 | Exit enclosure walls' rating, 1023.2 | the walls' Fire Rating (read since PR E's groundwork, kept as evidence only; the walls' proof isn't trusted yet) |
| 6 | Corridor walls' rating: 1020.2, 1020.7, Table 716.1(2) corridors | the corridor's bounding walls' Fire Rating (asked today as "Give the corridor walls' fire rating") |
| 3 | Exit access stairways: 1007.1.3, 1007.1.3.1, 1019.3 | Stairs outside an exit enclosure |

Room function (12 rows, below in class 4) could also be suggested from Revit's room name or its Occupancy parameter.

## Class 4: one fact asked many times (180 rows, 23 questions)

| Rows | Question that settles them | Today |
|---|---|---|
| 16 | Are any stairways or elevator hoistways pressurized? (909.20 to 909.20.6.2, 909.1: 909.6.3) | 16 rows to confirm |
| 16 | Does the design have fire windows (rated glazing in rated walls)? (716.3, Table 716.1(3)) | 16 rows to confirm |
| 13 | Does it have shafts or floor openings other than the exit stairs? (713, 712.1.9) | 13 rows to confirm |
| 12 | Room function: the apartments are residential (Table 1004.5) | "Set the room's function" on 12 rows (10 rooms) |
| 12 | One checklist of special rooms and uses: electrical or battery rooms, a correctional facility, stored film, plastics, tires or batteries, a parking garage, chutes, hazardous exhaust, commercial cooking, a marina, college housing | 12 rows to confirm |
| 11 | Does it have an exit passageway? (1024, 707.3.4, 1023.3.1) | 11 rows |
| 11 | Does it have an elevator, escalator or platform lift? (1009.4.1, 1009.5, 1009.8, 1010.2.14, 1020.2.1, 1023.10, 708.4.1, 710.4.1, 713.14, 1003.7) | 11 rows |
| 11 | Does it have smoke barriers? (709, Table 716.1(2), 714.5.4, 711.2.4.4) | 11 rows |
| 10 | Door leaves, one answer per door type (1010.1.1) | asked once per door, 10 rows |
| 10 | Are any walls smoke partitions? (710) | 10 rows |
| 9 | Does it have a horizontal exit? (1026, 707.3.5, 716.2.5.1.2.1) | 9 rows |
| 6 | Construction type (705.2.1, 705.2.2, 705.4, 705.7.1, 803.3, 803.15.3) | 6 rows |
| 6 | Egress balconies or balconies? (1021, 903.3.1.2.2, 705.2.3.1) | 6 rows |
| 6 | Fire shutters or fire protective curtains? (716.2.7, 716.2.8, 716.4) | 6 rows |
| 5 | Any electric lock, access control or delayed egress? (1010.2.9 to 1010.2.12) | the door Hardware mark exists |
| 5 | Exterior exit stairways? (1027) | 5 rows |
| 4 | Accessory occupancies? (508) | 4 rows |
| 3 | Sliding, rolling or oversized fire doors? (716.2.6.7, 716.2.9.2, 716.2.9.6) | 3 rows |
| 3 | Is the exit discharge an accessible route to the public way? (1009.7) | 3 rows |
| 3 | follows the areas of refuge and assisted rescue answers (1009.9 to 1009.11) | 3 rows |
| 2 | follows the room function (Table 1017.2's assembly seating review) | 2 rows |
| 2 | Alternative extinguishing system, or another section's sprinklers? (903.1.1, 903.2.11.6) | 2 rows |
| 2 | Egress courts? (1029) | 2 rows |
| 1 | Curtain walls? (705.10.1; Revit's Curtain Walls) | 1 row |
| 1 | Is door D01 an escape opening? (the interior drawing) | 1 row |

Plus, in (a), the 649 rows only the Setup facts settle (the 30 Setup questions above). 352 of them show no question at all, only "confirm against the code".

## Class 5: true person's checks (228 rows)

Labels, listings, tests, installation, finishes and judgment calls no model holds. They are fine, and stay. They already come grouped as one card per code section (30 cards). Grouping them by kind of check (product labels and listings; installed per its standard; interior finish; lighting and signs; firestopping and joints; door hardware) would make about 6 cards: fewer clicks, the same rows.

| Rows | Section | Examples |
|---|---|---|
| 37 | 716 opening protectives | NFPA 80 installation, fire door labels, glazing labels |
| 24 | 803 wall and ceiling finish | tested to NFPA 286, ASTM E84 classes |
| 18 | 1010 doors | door forces, hardware height, thresholds |
| 14 | 705 exterior walls | projections, joints, parapets |
| 14 | 714 penetrations | firestop systems installed per their listing |
| 12 | 907 fire alarms | smoke alarm locations, interconnection |
| 12 | 1023 interior exit stairways | enclosure rating, signs, openings |
| 10 each | 707 fire barriers, 708 fire partitions | continuity, joints, ducts |
| 8 each | 806 decorations, 1003 protruding objects, 1013 exit signs | |
| 7 each | 1005 egress width, 1008 lighting | |
| 33 | the rest (711, 804, 1009, 1028, 420, 1022, 1011, 703, 903, 1020, 1018, 713, 712, 802, zoning's survey, parking and loading) | |

## Class 6: something else (39 rows)

The demo model's own gaps, for the agent building the new test model:

| Rows | What |
|---|---|
| 12 | the door types' Fire Rating is blank (the reader reads it; some rows also wait on stairs) |
| 10 | the door swing side (read from the plan symbol's arc where it settles it; this 2026-11-23 recording predates it) and the door's occupant load (a measuring gap) |
| 8 | zoning: the wall "LS New 6"" isn't a closed solid, so stories, height and yards can't be measured |
| 9 | no Stairs elements drawn (and no "these are all the stairs" tick): stair rows, and the stairs/guards drawing rows |

## The fixes, ranked by rows settled per unit of work

Rows are (b)'s unless said. "Risk" is whether the fix could ever turn a review into a pass or into "doesn't apply" wrongly.

| # | Fix | Class | Rows settled | Work | Risk |
|---|---|---|---|---|---|
| 1 | The fire command center (911.1) reads the stated high-rise, tower and group facts; Group I-4's classification flags (308.5) read the stated care facility | 1 | 6 | small: rule data and one building measure | low: each reads facts already stated; a blank fact keeps the row in review (Kleene logic); 2 skeptics |
| 2 | A building flag waiting on a fact not stated asks for that fact (the Chapter 4 and 1030 flags in (a)) | 4 | 352 in (a) move from "confirm" to waiting on about 10 questions; 0 in (b) | small: one place in egress.py | none: no status changes, only which card the row is on |
| 3 | 1023.12 set aside where high-rise, underground and tower are all stated No (on top of open PR C) | 1 | 1 to 3 | small | low |
| 4 | Areas of refuge set aside in Group R-2 sprinklered per 903.3.1.1 or 903.3.1.2 | 1 | 6 | small | medium: rests on "required" governing 1009.6's subsections |
| 5 | The where-provided features asked once (pressurized stairs, exit passageways, horizontal exits, smoke barriers, fire windows, elevators...) as building facts, each setting its flags aside on a No | 4 | about 155 | large: about 15 facts, each with a Revit mark (C#) and Setup | medium: a No sets rules aside, so each fact's words must match the sections exactly |
| 6 | Room function suggested from the room name or Occupancy, accepted in one click | 3/4 | 12 (82 in (a)) | medium (C#) | low: a suggestion is never used until accepted |
| 7 | Egress through intervening rooms read from the measured routes (1016.2, 1016.2.1) | 2 | 9 | medium: measuring code | medium: a wrong route reading is a false pass; needs real-model tests |
| 8 | Ramps read from Revit's Ramps category, with a tick | 3 | 17 | medium (C#, Revit) | low: a tick, like the stairs' |
| 9 | Nothing below the level of exit discharge, three or more exits, stories without openings, heights: from the levels and loads already measured | 2 | 9 to 14 | medium | medium: a model holding only some floors must never read as "none below" |
| 10 | Escape openings in an R-2 whose stories all have two exits (1031) | 2 | 18 | medium | medium-high: needs the reading on openings provided but not required |
| 11 | Exit enclosure and corridor walls' Fire Rating trusted from the walls' proof (PR E's follow-up) | 3 | 14 | in progress | high until the walls' proof holds |
| 12 | The demo model: stairs, door Fire Ratings, a closed wall | 6 | 39 | the test-model agent | none (data) |
| 13 | Class 5 grouped by kind of check | 5 | 0 rows, about 30 cards down to 6 | small (UI) | none |

## How this was worked out

The checker's own answer was made for (a) and (b) with `design_checker.__main__.answer` on the request (b adds the facts above to `facts` and an `interior.building` block), and every needs-review row read with its asks. Each row was classed by its rule's section and its asks; each class-1 claim was checked against the Building Code's own words (the code cache's text of `gov.ny.building.2025.pdf`, sha256 `729d2db7…`), searching the whole book where a section says "where required by other sections". The rows each Setup fact settles were counted by running (b) with that one fact left blank.
