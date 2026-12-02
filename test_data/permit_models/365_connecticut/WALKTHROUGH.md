# Europa, end to end: what Gordium reads, asks, and prints

**Purpose:** one real architect's model, the Europa restaurant at 365 Connecticut, run through Gordium's whole Revit flow, from the first check to the documents it prints, round by round. Each round says what Gordium asked, what the architect would answer, and what changed.\
**For:** Ben, architects and shareholders; whoever works on reading real models or on the printed documents.\
**Kept current by:** whoever runs the walkthrough again (the inputs are in `walkthrough/rounds_input.yaml`; the screenshots are added at the screen recording).

## The answer

- **Gordium now reads Europa's rooms on its own:** 24 Rooms, with no fixing by hand. (Yesterday it read none.)
- **Five rounds of answers cut the list to review from 7,614 rows to 1,757.** The answers were: the architect's own notes in Setup, the facts he knows about his building, each room's use, and which levels are only datums.
- **It still can't compare its numbers with the architect's.** Gordium doesn't yet work out a room's floor area for the Building Code, so it can't give an occupant load (the architect's 82 and 40). And no exit route is traced yet (his 2 exits and 114 ft): on the first floor, 20 doors' plans and 11 rooms' floor contents aren't read, and 8 rooms have no floor outline read.
- **The documents print, but aren't ready to submit.** The Excel workbook is a clear code-analysis form, but every line the architect answered with a number reads "needs review". The permit sheets run to 139 pages, and they are made for houses: the life-safety plan says no exit door was read, though three were marked.

**Bottom line:** the flow works from Setup to the printed sheets on a real 2011 model. The next steps that would let Gordium stand beside the architect's numbers are measuring room areas for the Building Code, and reading the doors' clear openings and what stands in each room, so the routes can be traced.

## Words used here

| Word | What it means here |
|---|---|
| **Round** | One check of the model, after one more set of answers. |
| **Setup** | Gordium's form of project facts, answered once: occupancy groups, sprinklers, kind of work. |
| **Mark** | A value the architect sets on a room, door or level in Revit, such as "this room is a dining room". |
| **Needs review** | Gordium doesn't decide the rule yet, and says why. |
| **Datum level** | A Revit level used only to set a height (a top plate, a parapet, a slab), not a floor people use. |
| **Trial copy** | A copy of the upgraded model kept with Gordium's test files. The architect's own files are never changed. |

## The rounds at a glance

All rounds ran on a trial copy, with main's build (2026-12-02, 16c0087cf). The answers stand in for the architect and are marked as such; each one's reason is below.

| Round | What was answered | Rooms read | Stories | Areas with no Room | Rows to review (the pane's) | Read / check |
|---|---|---|---|---|---|---|
| 0, as received | only a zone (Gordium won't check without one) | 24 | 16 | 111 | 7,614 | 14 s / 30 s |
| 1, Setup | the architect's notes: groups A-2, F-1, S-2; no sprinklers; existing building; work area method | 24 | 16 | 111 | 2,903 | 17 s / 16 s |
| 2, building facts | 15 facts he knows: no atrium, not a high-rise, no fixed seating, no standpipe ... | 24 | 16 | 111 | 2,827 | 19 s / 13 s |
| 3, room uses and exits | 23 of 24 rooms' uses (dining, bar, kitchen, storage ...); 3 doors to outside marked as exits | 24 | 16 | 111 | 2,790 | 17 s / 13 s |
| 4, sleeping rooms | "not a sleeping room" on all 24 rooms | 24 | 16 | 111 | 2,899 | 16 s / 12 s |
| 5, datum levels | 13 datum levels marked "not a story, no rooms" | 24 | **6** | **27** | **1,757** | 18 s / 11 s |

Rows rise in round 4 by 111 escape-window rows (BCNYS 1031.2), one for each enclosed area with no Room: once every Room says it isn't a sleeping room, those areas are the only places a bedroom could still be.

## Round 0: as received

*(Screenshot at the recording: the results pane after the first check.)*

**What Gordium did:** it read 24 Rooms, 23 doors, 56 windows and doors, and 16 levels as stories. It can't tell which code governs ("state the building's use"), so every rule waits. It asks 22 yes-or-no questions about the building.

**What the architect sees:** 7,614 rows to review. Two thirds (5,028) come from 111 enclosed areas with no Room. Most are on datum levels: Revit closes areas between walls on every level, and Gordium reads each as a space of unknown use.

**Assumption:** the zone is an Ithaca stand-in (Gordium has only Ithaca's zoning). Zoning is out of this walkthrough.

## Round 1: Setup, from the architect's own notes

*(Screenshot at the recording: the Setup form, filled in.)*

**What was answered**, each quoted from his notes (`setup_facts.yaml`):

| Setup question | Answer | His words |
|---|---|---|
| Occupancy groups | A-2, F-1, S-2 | "BCNYS 903.2.1.2 (A-2), BCNYS 903.2.3 (F-1) and BCNYS 903.2.9 (S-2)" |
| Sprinkler system | None | "An automated sprinkler system is not required for the work area" |
| Project work | Existing building work | "the existing restaurant space and new dining addition" |
| Existing building method | Work area | "not required for the work area per EBCNYS ... 704.2.2" |

**What changed:** Gordium now says the 2025 Building Code governs ("a building of Group A-2, F-1, S-2"), and rows to review fall from 7,614 to 2,903. Because it is work on an existing building, every Building Code answer is held for the Existing Building Code, which a person checks.

## Round 2: what the architect knows about his building

**What was answered** (eval assumptions, from the notes and the building as drawn):

| Question | Answer | Why |
|---|---|---|
| Fixed assembly seating | No | his notes: "tables and chairs (dining)", "(banquet)" |
| High-rise building | No | three stories |
| Underground building | No | the basement is unexcavated and unoccupied |
| Atrium, stages, aircraft use, merchandise pads, service corridors | No | a restaurant |
| Ambulatory care, care facility | No | a restaurant |
| Egress balcony increase, emergency voice/alarm | No | none drawn or stated |
| Standpipe system | None | three stories, none drawn |
| Smokeproof enclosures | None | none drawn |
| These are all the stairs | Yes | the model's stairs are the building's |

**What changed:** 76 rows that turned only on these facts now say "not applicable" for the stated reason, and the questions fall from 24 to 10. The 10 left are ones his notes don't settle: the alteration level, whether it is a change of occupancy, the previous occupancy, the manual fire alarm (his note 3 asks for one of three systems without saying which), the patio (occupied outdoor areas), shared exits, special egress spaces (the furnace room), and three about dwellings.

## Round 3: each room's use, and the exits

*(Screenshot at the recording: Mark for egress, a room's marks.)*

**What was marked** (eval assumptions; every mark in `walkthrough/rounds_input.yaml`):

| Rooms | Marked as | Why |
|---|---|---|
| Dining (19), New Dining (11), future banquet (41) | Assembly, tables and chairs | his notes: "tables and chairs (dining)", "(banquet)" |
| Bar (18) | Assembly, standing space | his notes split the bar into tables and standing space; a room takes one use, so the stricter |
| Commercial Kitchen (7) | Commercial kitchen | "657sf gross x 1 occupant/200sf gross" |
| Dry Storage, Vegetables, Meat, Cold Cuts, Furnace, Existing Basement | Accessory storage or mechanical | storage and plant rooms |
| Employee (9) | Business area | a staff room |
| Mercantile Showroom / Storage | Mercantile / storage | the rooms' names |
| Stair Hall, Passage | Corridor | ways through |
| Men, Women, Closet, Vestibule | Toilet, closet, lobby | as named |
| Stairway (37) | nothing | the stair to the upper floors, left unmarked |
| Three unexcavated basement rooms | Not occupied | unexcavated |
| Doors 3 (main entrance), 26 (kitchen), 1 (stair to the street) | Exit: exterior door at discharge | the doors to outside |

**What changed:** little. The occupant loads still aren't worked out, because Gordium doesn't yet measure a room's floor area for the Building Code ("occupant load not measured: the room's floor area isn't measured"). And no route is traced, because every room must first say whether it is a sleeping room.

## Round 4: "not a sleeping room" on every room

**What changed:** the routes get one step further, then stop. On the first floor, 47 reasons stop them:
- 20 doors: "the door's plan (where its clear opening is) isn't given". A door's plan is sent only once its type's clear opening is confirmed, which is a mark on each door type in Mark for egress.
- 11 rooms: "what stands on its floor (an empty list for nothing) isn't given".
- 8 rooms: "no floor outline" (the read notes say why: something stands inside the room's outline without bounding it, such as shelving or a stair, or the Room is redundant).
- 7 enclosed areas with no Room.
- And so "no door on the story is marked as an exit", though three are: a door whose plan isn't read can't be one.

Some of these are marks (the doors' clear openings), some are Gordium's reading, and some are Revit fixes (place Rooms in the 7 areas).

## Round 5: datum levels marked "not a story"

**What was marked:** 13 levels that are only heights (Patio Level, Kitchen Slab Level, Kitchen Crawl Space, Banquet Top Plate, Banquet Parapet, First Floor Top Plate, Building Pads 1 and 2, t.o. masonry, top of concrete, b.o. concrete, Roof, Mercantile), each "not a story" and "no rooms on this level". The real floors (basement, 1st, 2nd, 3rd, banquet) were kept.

The arithmetic: of the 16 stories, 10 of the marked levels drop out. Roof and Building Pad 2 were never stories, and Kitchen Crawl Space stays one despite its mark, because three doors (8, 9 and 10) sit on it. So 6 stories are left: the five real floors and Kitchen Crawl Space.

**What changed:** stories fall from 16 to 6, unknown areas from 111 to 27, and rows to review from 2,899 to 1,757.

**Why the rest is still left for review** (round 5):

| Rows | Why | What would settle it |
|---|---|---|
| 824 | A person's check: things Gordium doesn't decide (lighting, alarms, fire walls, the Existing Building Code's sections) | a person, or future rules |
| 390 | Enclosed areas with no Room (27 left: 1st floor 7, 2nd floor 8, banquet 6, basement 5, 3rd floor 1) | place Rooms there |
| 336 | A value not measured (room areas, route lengths, ratings) | the floor-area measuring; the doors' clear openings |
| 111 | Other reasons: 108 of them say a room "has no use given" (126 such rows in all): rooms marked with a function in round 3 but no Gordium: Use, so no route passes through them | a Use on each room |
| 62 | A kind of part not read (the 3 sketched stairs, guards) | redraw the stairs as runs and landings |
| 18 | A door whose rooms aren't read | the patio doors' rooms |
| 16 | Zoning (the stand-in, 15) and the existing-building line (1) | out of this walkthrough |
| **1,757** | **in all** | |

Train 7's #406 (one card for each enclosed area with no Room) counts Europa's items at about 2,890 before and 1,750 after: about what round 5's level marks already do by hand. Once it lands, an architect reaches that list without marking the levels.

## The documents

### The Excel workbook (Export to Excel)

*(Screenshot at the recording: the ribbon's Export to Excel and the workbook.)*

Made from round 5's check, the same way the button makes it. Its tabs: a Zoning worksheet (the Ithaca stand-in: meaningless for a building that is likely in Buffalo), a Codes summary, one tab per Building Code chapter (3, 4, 5, 7, 8, 9, 10), the full Check, Inputs, Output and a Rule trace.

**How good it is:** it reads like a real code-analysis form: address, applicant, which code governs, then each code section with its result and the code's own words. But it states what Gordium doesn't know as plainly as what it does, so a line the architect answered reads "no value written: needs review".

### The permit sheets

![G-001, the first code-analysis sheet](walkthrough/sheet_G-001.png)

**G-001 to G-135, the code analysis:**
- **What it shows:** a proper title block (project, the codes checked, the rulebook's fingerprints, "Prepared with Gordium: draft rules, verify before submission", a stamp box), then each row's result.
- **How good it is:** 1,161 rows over 135 sheets. The first twenty or so sheets hold the grouped rows the architect can act on, and their "why" runs so long that each holds one or two; later sheets hold up to 25. No city would read 135 pages.

![LS-101, the life-safety plan](walkthrough/sheet_LS-101.png)

**LS-101, the life-safety plan:**
- **What it shows:** the first floor's rooms with read outlines (vestibule, bar, toilets, passage, cold cuts) and a long list of notes.
- **How good it is:** it says "Exit door: not read from the drawing", though three doors are marked as exits to outside. That isn't the sheet's fault: the check itself says "no door on the story is marked as an exit", because the doors' plans aren't read (round 4). The sheet is still made for houses (sleeping rooms and escape openings), and its notes run past the sheet's frame.
- **The escape-window schedules** (A-601 to A-603) are a house's too, and don't apply to a restaurant.

### Side by side with the architect's notes

| The architect's note | The Excel workbook | The permit sheets |
|---|---|---|
| "(2) exits required per BCNYS 1019.1. - (2) provided" | 1006.3.3 "Exits per story by occupant load": needs review, no value written | G sheets: the same row needs review, its "Required" the formula itself; LS-101: "Exit door: not read" (the check reads no marked exit, its doors' plans unread) |
| "114'-0" exit access travel distance (200'-0" allowed)" | "Table 1017.2 in a building of two or more groups": a person's check | the same |
| "total occupant load: 82" (first floor; another working in the model gives 89), "40" (second floor) | no occupant load | no occupant load |
| "1 hr vertical exit enclosure per BCNYS 1020.1" | 1023.2: needs review (stairs not read) | the same |
| "An automated sprinkler system is not required for the work area" | Sprinkler system: None (from Setup). In a building of two or more groups, 903.2.1.2's 49 room lines read "not applicable" by design, Dining (19) and the banquet room among them; one line, "Sprinkler systems in a building of two or more groups (BCNYS 903.2)", leaves each group's section to a person | the same: 95 "NOT APPLICABLE" lines in the code analysis, the A-2 room lines among them |

## What Gordium can't do yet on this model, and why

These go on the roadmap in [../EVAL.md](../EVAL.md).

| Gap | Why it matters here |
|---|---|
| A room's floor area isn't measured for the Building Code | no occupant load, so the architect's 82 and 40 can't be compared |
| A door's plan is read only once its type's clear opening is confirmed, and a room's floor contents and outline aren't always read | no route traced: no exit count or travel distance, and no marked exit read |
| A room's sprinkler line in a building of two or more groups reads "not applicable" | a reader of the code analysis may take Dining (19)'s "Group A-2 ... not applicable" for an answer; the real answer is one person's-check line for the whole building |
| Sketched stairs aren't read | no stair or enclosure rule settles |
| The permit sheets are a house's | for a restaurant, LS-101 misses the exits and A-601 is meaningless |
| The code-analysis sheets run to 135 pages | too long to submit |
| Every datum level is a story until marked | 16 "stories" on a 3-story building, and 5,028 rows from areas between walls |
