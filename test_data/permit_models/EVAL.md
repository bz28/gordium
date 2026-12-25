# Real permit models: how Gordium does on an architect's own work

**Purpose:** the first test of Gordium on real architects' work. Four permit-set Revit models were read in live Revit 2027 and checked, and each of the architect's 64 code notes was set beside Gordium's answer.\
**For:** Ben, architects and shareholders; whoever fixes the bugs or plans the next reader work; anyone choosing a model for a demo.\
**Kept current by:** whoever records these models again (the replay test fails when the checker's egress outcome counts or code decision change for a recorded request: look, then `python apps/revit_addin/tools/evals/permit_model_eval.py replay <model> <pass>`, which takes added rules and refuses a changed one).

## The answer

- **Gordium reads these models fast:** 10 to 31 seconds a model, plus 4 to 21 seconds to check it. (Snowdon Towers, the Revit sample, took 408 seconds.)
- **It can't yet settle any of the architect's notes.** In three of the four models it reads no rooms, so it can't count exits, measure travel distances or work out occupant loads.
- **It never says "complies" where the architect's notes disagree.** With no rooms read, it used to hide 42 rules as "not applicable" (bug 1). Since merge train 6 (#393) they show as needing review, saying no room is read. Europa's second-floor dining room needs sprinklers under today's Building Code; in a building of two or more groups that is one line a person checks, "Sprinkler systems in a building of two or more groups (BCNYS 903.2)", which was there throughout.
- **The architect's main basis is a chapter Gordium lists but doesn't decide:** the Existing Building Code's Chapter 10 on a change of occupancy (a building given a new use). Since merge train 6 (#394) each of its 44 sections shows as a person's check.
- **Best model for a demo: Europa,** the restaurant at 365 Connecticut, once its 19 broken Rooms are fixed on a copy.

**Bottom line:** the reading is quick and cautious, but real models need rooms, stairs and the change-of-occupancy chapter before Gordium can stand beside an architect's own code analysis.

## Words used here

| Word | What it means here |
|---|---|
| **Permit model** | The architect's Revit model the permit drawings were printed from. |
| **Room** | Revit's room element, which knows its area and walls. A room name typed as plain text isn't one. |
| **Setup** | Gordium's form of project facts an architect answers once: occupancy groups, sprinklers, kind of work. |
| **Needs review / can't tell** | Gordium doesn't decide the rule, and says why. |
| **Not applicable** | Gordium decides the rule doesn't apply. Earned when it's checked, unearned when nothing was read. |
| **False pass** | "Complies" or "not applicable" where the rule does apply and isn't met or isn't checked. It must never happen. |
| **Sketched stair** | A stair drawn the pre-2013 way, as one sketch, not as runs and landings. Gordium can't read it. |
| **Change of occupancy** | Giving an existing building a new use, such as a garage turned into a brewery. |

## The scorecard

The figures are today's checker's (merge train 9, 2026-12-02; the pane row counts in the table are merge train 7's, before #423 below). Merge train 5 (#386) added five rules (1003.2's ceiling heights, BO107.2.3, R321.2.1) and changed no recorded result. Merge train 6 changed these, each by the PR that made it, and nothing moved toward a pass:
- **#393:** bug 1 fixed. In Europa, Auburn and Rhode Island the 42 rules after Setup (16 as received) that came back "not applicable" for want of rooms now need review, saying "no room is read from this model", and show in the pane. The 4 grades bug 1 made Gordium bugs are graded again: each is now "can't tell".
- **#394:** the Existing Building Code's Chapter 10 is brought in: its 44 sections are each a person's check where a change of occupancy may apply, and 605.2's one line ("Changes of occupancy comply with Chapter 10, which Gordium doesn't check yet") is gone, now a reference.
- **#404:** Europa's lot gets one zoning answer on Windows and Linux (bug 6), so its zoning is "1 does not comply, 15 need review, 2 comply" on both, and the recorded summary pins zoning again.
- **#399, #401:** the facts these notes needed exist now (Gordium: Previous occupancy groups, Gordium: Bed and breakfast), but these recordings were made before them, so they stay unstated here.
- **#400:** bug 2's fix is in the Revit reader. These recordings are what the add-in sent before it, so they still read no rooms in Europa and Rhode Island until the models are read again in Revit.

Merge train 7 changed these, and again nothing moved toward a pass:
- **#406:** a story's enclosed areas with no Room are one possible room, with one card ("place a Room in each, or tick the level Gordium: No rooms on this level"). Only Linwood reads rooms beside such areas, so only Linwood moved: 41 of its rows went from each rule over spaces (70 to 29; 44 rules as received, 46 after Setup), and its pane after Setup went from 2,683 rows to review to 1,986. Every rule's answer is the same.
- **#390:** the where-provided features (fire-rated glazing, elevators, exit passageways and 14 more) are asked. Each model is asked 15 of the 17. Smoke partitions and special rooms or uses aren't asked: a No on them rests on the rooms, and no model's rooms are all read (none in Europa, Auburn and Rhode Island; Linwood's enclosed areas with no Room), so a No couldn't be taken. Nothing is answered in these recordings, so no result moved.

Merge train 9 changed these, and again nothing moved toward a pass:
- **#423:** in a building of two or more groups, a group's row of Table 1006.3.4(2) or Table 1017.2 that reaches one of the stated groups is a person's check, never "not applicable" (each part follows its own group's rules, BCNYS 508). After Setup, Europa's 8 rows over 4 rules, Auburn's 9 over 3 and Rhode Island's 6 over 3 went from not applicable to review. A group's row for none of the stated groups stays not applicable. Their digests are recorded again; nothing moved as received, and Linwood didn't move.

**The grades in one line.** **So Gordium settles none of the 63 statements it could be graded on** (the other 1 was given to it whole as Setup answers). 62 are "can't tell", 0 are Gordium bugs and 1 is a code change since 2010. (4 were Gordium bugs, bug 1's, before merge train 6.)

| | Europa (365 Connecticut) | 422 Auburn | 385 Rhode Island | 288 Linwood |
|---|---|---|---|---|
| What it is | restaurant (A-2) | microbrewery (F-2) | textile arts center (F-1) and an apartment | bed and breakfast |
| Revit file | 2011 | 2015 | 2015 | 2011 |
| Rooms read | **0** (19 Rooms unplaced, not enclosed or redundant) | **0** (no Rooms drawn) | **0** (6 Rooms unplaced, not enclosed or redundant) | 25 (floors 1 and 2; none on the third floor) |
| Enclosed areas with no Room, on the levels sent as stories | 1st floor 7, Kitchen Crawl Space 23 (the 2nd floor's 8 aren't sent) | Level 1 18, First Floor 19, Second Floor 11 | First Floor 0, Second Floor 1 | 45: 10 gaps of 0.6 to 37 sq ft on floors 1 and 2, and 35 on the two attic levels (up to 274 sq ft) |
| Doors read | 23 (their rooms unknown) | 32 (their rooms unknown) | 9 (their rooms unknown) | 36 (21 with both sides) |
| Windows and doors read | 56 | 47 | 32 | 85 |
| Stairs read | 0 of 3 (sketched) | 0 of 2 (sketched) | 0 (7 drawn as runs, not sent: "these are all the stairs" not set) | 0 of 3 (sketched) |
| Levels sent as stories | 2 of 18 levels (1st floor, Kitchen Crawl Space) | 3 of 7 | 2 of 10 | 4 of 8 |
| Lot | drawn (zoning can't work out its geometry) | drawn | two outlines drawn, so neither is taken | not drawn |
| Upgrade to Revit 2027 (once, from the trial log) | 376 s (with a dialog waited on) | 75 s | 170 s (two dialogs) | 95 s |
| Read / check, as received | 24.9 s / 3.9 s | 12.4 s / 8.2 s | 15.0 s / 5.8 s | 14.0 s / 21.0 s |
| Read / check, after Setup | 30.5 s / 4.1 s | 12.5 s / 5.9 s | 17.3 s / 5.6 s | 10.6 s / 15.2 s |
| Which code, as received | can't tell: the use isn't stated | can't tell: the use isn't stated | can't tell: the use isn't stated | can't tell: the use isn't stated |
| Which code, after Setup | Building Code ("Group A-2, F-1, S-2") | Building Code ("Group F-2, M, U") | Building Code ("Group F-1, R-3") | can't tell (a bed and breakfast: bug 3) |
| Statements | 17 | 22 | 12 | 13 |
| Setup input | 0 | 0 | 1 | 0 |
| Agree | 0 of 17 | 0 of 22 | 0 of 11 | 0 of 13 |
| Gordium bugs among the grades | 0 | 0 | 0 | 0 |
| A rule saying "complies" against the notes | 0 | 0 | 0 | 0 |
| Rules hidden as "not applicable" for want of rooms (bug 1, fixed by #393) | 0 (42 before, now needing review) | 0 (42 before) | 0 (42 before) | 0 |
| Pane rows after Setup | 1,267 to review, 19 not applicable, 8 not checked, 2 comply and 1 fail (zoning) | 1,344 to review, 19 not applicable, 8 not checked, 2 comply and 1 fail (zoning) | 1,120 to review, 19 not applicable, 8 not checked, 1 complies (zoning) | 1,986 to review, 194 not applicable, 8 not checked, 2 comply (an existing house's ceiling height, BO107.2.3) |

**Why so much is left for review** (Europa after Setup; the others are alike):

| Rows | Why |
|---|---|
| 900 | A person's check: things Gordium doesn't decide (lighting, alarms, fire walls, the Existing Building Code's sections, Chapter 10's 44 among them) |
| 153 | A value not measured |
| 70 | A kind of part not read (stairs, sleeping rooms) |
| 70 | A door whose rooms aren't read |
| 15 | Zoning (out of this eval) |
| 54 | "No room is read" (bug 1's 42 rules among them) |
| 5 | 4 other reasons, and 1 line for the existing-building work |
| **1,267** | **in all** |

In Linwood, many rows come from its 45 enclosed areas with no Room, 35 of them on the two attic levels (the owner's apartment, drawn without Rooms). Since #406 (merge train 7) each story's areas are read together as one space whose use isn't known, so the rules over spaces and corridors repeat once a story, not once an area (68 rows after Setup: 17 rules, 2 of them the Existing Building Code's 804.6.1.1 and 804.8, the rest the Building Code's). Other story rows also name the areas in their reasons. BO107.2.3's change-of-occupancy ceiling height still repeats once an area (45 rows). All 113 rows have the one card.

**What Gordium still asks after Setup** (Europa): 39 building facts no note states (the groups before the change of occupancy since merge train 6, #399, and 15 where-provided features since merge train 7, #390), most of them yes or no. Examples: an atrium, a high-rise, a standpipe system, a manual fire alarm system, the alteration level, fixed seating, occupied outdoor areas, shared exits.

## The bugs

False-pass risks come first.

| # | What happens | Where seen | Risk |
|---|---|---|---|
| 1 | With no room read, 42 rules come back "not applicable" and leave the results list. **Fixed by #393** (merge train 6): they need review, saying no room is read. | Europa, Auburn, Rhode Island | False pass |
| 2 | One unplaced, unenclosed or redundant Room stops every Room being read. **Fixed in the Revit reader by #400** (merge train 6); these recordings predate it, so the models need reading again to show it. | Europa (19), Rhode Island (6) | Nothing read |
| 3 | A bed and breakfast can't be settled. **Fixed by #401** (merge train 6): Gordium: Bed and breakfast says it; not stated in this recording. | Linwood | Everything stays at review |
| 4 | A door's reason blames "another phase or design option" when the real cause is bug 2. | Europa (23 doors), Rhode Island (9) | Misleading words |
| 5 | A story's exits row says its spaces "are exits, closets or toilets" when no room was read at all. **Gone since #393:** no row says it on these recordings. | Europa, Auburn, Rhode Island | Misleading words |
| 6 | Europa's lot gets a different zoning answer on Linux and on Windows. On Windows the geometry fails (a "TopologyException") and zoning needs review; on Linux (GitHub's test machines) it works out, and lot coverage "does not comply". Egress is the same on both. **Fixed by #404** (merge train 6): "does not comply" on both. | Europa | Same model, different answer by machine (zoning is out of this eval) |

**Bug 1 in detail.**
- The 42 rules are 26 that run over spaces ("no spaces") and 16 over corridors ("no corridors").
- About half are for groups the building doesn't have. For those, "not applicable" is right.
- In Europa most of them were covered after all. For a building of two or more groups (Europa's A-2, F-1 and S-2), each table's group rows were "not applicable" by design (since #423, merge train 9, a group's row that reaches one of the stated groups is a person's check), and one person's-check line per table carries them ("... in a building of two or more groups": 903.2's sprinklers, Table 1006.2.1, 1016.2, 1020.5's dead ends, Tables 1020.2 and 1020.3); those lines were in the pane throughout. 1006.2.1's and 1016.2's own rules are Group I-4's, rightly not applicable. The rules bug 1 really hid in Europa are the seven that turn on no group and that no such line covers: 1023.2's enclosure walls rating; 1020.2's corridor fire partitions, 1020.3's capacity and 1020.7's continuity; Table 716.1(2)'s corridor doors; and the Existing Building Code's 804.6.1.1 (two egress doorways) and 804.8 (dead-end corridors).
- So it did not hide the Group A-2 sprinkler requirement (review of #413). With rooms read, 903.2.1.2's room lines were "not applicable" by design in a building of two or more groups (since #423, merge train 9, they are a person's check, Group A-2 being one of the stated groups); with none read (the recording here), they said "not applicable: no spaces" before #393 and "needs review" since. Either way the line "Sprinkler systems in a building of two or more groups (BCNYS 903.2)" leaves each group's section to a person, and it was there throughout. That line matters here: 903.2.1.2 item 3 asks for a sprinkler system where a Group A-2 fire area "is located on a floor other than a level of exit discharge serving such occupancies", Europa's banquet room is A-2 on the second floor, and the architect's "not required" rests on the Existing Building Code (704.2.2).
- The hidden rules also include 1023.2's enclosure rating, which the architect answered ("1 hr vertical exit enclosure per BCNYS 1020.1").
- One general line was all the architect saw: "Interior drawing: the model doesn't give its rooms: no room is read".
- **The fix (#393, merge train 6):** each of the 42 rules now needs review, with the reason "no room is read from this model (the model sends none), so its spaces and corridors aren't known", and shows in the pane. 903.2.1.2's A-2 sprinkler row is among them while no room is read; once rooms are read, in a building of two or more groups its room lines were "not applicable" by design, and the 903.2 line for such buildings carried the requirement (walkthrough round 5); since #423 (merge train 9) they are a person's check themselves. The 4 grades bug 1 had made Gordium bugs (Europa's sprinklers and exit enclosure, Auburn's and Rhode Island's sprinklers) are "can't tell" now: Gordium leaves them for review and says why. The replay test (`test_bug_1_is_fixed_as_graded`) pins it.

**Bug 3 in detail.** Linwood's architect states an owner-occupied bed and breakfast dwelling, under the Residential Code. When recorded, Gordium asked to "check which code governs by hand, then tick Gordium: Follows the Building Code Yes if it is the Building Code". There was no way to tell it the house is the Residential Code's bed and breakfast dwelling, so every egress row stayed at review. The decision reads the use: the eval's stand-in Ithaca use, `bed_and_breakfast_inn`, is the nearest to the architect's words, and it is what sends the decision to this question (`code_scope.py`). **Since #401** (merge train 6) Gordium asks "say whether it is an R202 bed and breakfast dwelling (Gordium: Bed and breakfast)". The recorded request replayed with it stated Yes gives the Residential Code (R101.2 item 4); its rows still need review (no stairs read, no sleeping room marked).

## What real models do that Gordium doesn't handle yet

This is the product's next work, in the order these four models hit it.

| What the model does | Seen in | What Gordium does now |
|---|---|---|
| Room names, areas and occupant loads written as text notes, no Room elements | Auburn | reads no rooms; every egress measurement waits |
| Rooms left unplaced, not enclosed or redundant (often in schedules) | Europa (19), Rhode Island (6) | reads no Room at all (bug 2; the reader reads the placed Rooms since #400, not yet recorded here) |
| Stairs drawn the pre-2013 way (sketched, not runs and landings) | Europa, Auburn, Linwood | not read; every stair rule needs review |
| Stairs drawn as runs, but "these are all the stairs" never said | Rhode Island | read by Revit's layer (18 risers of 7.15 in, 8.5 in treads) but not sent |
| No street edge picked (no Gordium marks at all) | all four | Check stops at Setup; only Check now anyway sends it |
| Upgrade notices on opening an old file ("Structural Analytical Model Upgrade", "analytical elements have become invalid") | Europa, Rhode Island | they stop an unattended open until someone answers them |
| Enclosed areas with no Room: small gaps between walls, and whole floors drawn without Rooms (the owner's third-floor apartment) | Linwood (10 gaps from 0.6 sq ft; 35 attic areas up to 274 sq ft) | each is sent as a space whose use isn't known and repeats about 15 rules for review |
| Two levels for one floor (a split attic, or two levels at the same height), each sent as a story | Auburn ("Level 1" and "First Floor", both at 0 ft: the one-story brewery is sent with 3 stories); Europa ("1st floor" at 0 ft and "Kitchen Crawl Space" at 2 ft, both sent as stories); Linwood ("Attic Front" at 22.25 ft and "Attic Back" at 20 ft hold the same areas at the same points) | a floor's areas and rules counted twice; the story count is off |
| Two or more occupancy groups in one building | Europa, Auburn, Rhode Island | the tables' rows are a person's check by design (decision 2026-11-23, item 3) |
| A change of occupancy under the Existing Building Code | Auburn, Rhode Island, Linwood | Chapter 10's 44 sections, each a person's check (#394); the groups before the change are asked (Gordium: Previous occupancy groups, #399), not stated in these recordings |
| Construction type, fire walls, separated occupancies, fire areas, heights and areas | all four | not among Gordium's rules |
| Zoning outside Ithaca | all four | not in Gordium |

## How the eval ran

Each model went through the same five steps, driven by request files on the Windows trial laptop (no clicks).

1. **Copy and upgrade.** The original was copied, never opened. The copy was opened in Revit 2027, which upgrades it, and saved in `Documents\Gordium Demo\permit_models_2027\`, outside git. The save adds Gordium's own parameters, with no values set, as an architect's first Check would.
2. **Check "as received".** Only the zone is stated, because nothing is sent without one. Gordium knows only the City of Ithaca's zoning, and these buildings are elsewhere in New York State (likely Buffalo). So an Ithaca district stands in, and **every zoning row is out of this eval**. The egress and building rules are New York State's, the same everywhere in the state.
3. **Check "after Setup".** The Setup facts an architect would answer from his own notes: occupancy groups, sprinkler system None, existing building work, change of occupancy, the work area method, and stories where stated. Each quotes the note it comes from (`setup_facts.yaml`; a test checks every quote word for word). A fact the notes don't state is left blank, and no room or door was marked.
4. **"Check now anyway".** None of these models has a street edge picked, so Check would stop at the Setup form. Both checks were sent the way the form's "Check now anyway" button sends them (`"anyway": true` in `check_project_request.json`, added in this PR).
5. **Record and grade.** What the add-in sent the checker (only Gordium's read, nothing of the client's file) is in `<model>/revit_request_<pass>.json`. What the read left out and its times are in `revit_read_<pass>.yaml`, a Read inside's account of the rooms and stairs not read in `revit_read_inside.yaml`, and the answer's digest is in `gordium_result_<pass>.yaml`. `apps/revit_addin/tools/tests/test_permit_model_eval.py` replays each request and checks it gives the recorded answer. Each note's grade is in `<model>/grades.yaml`, shown below.

**How each note is graded:**

| Grade | Meaning |
|---|---|
| agree | Gordium's answer is the architect's. |
| real finding | Gordium is right, and the 2014 design differs. |
| code changed since 2010 | The 2010 code (the architect's) and the 2025 code (Gordium's) give different answers. |
| Gordium bug | A false pass, a false fail or a wrong figure. A rule hidden as "not applicable" for want of rooms counts as a false pass. Where Gordium can't take what the notes state, so it can't decide (bug 3), the grade is "can't tell", and the bug is in the list above. |
| can't tell | Gordium leaves it for review, and the row says why. |
| Setup input | A note every code fact of which was given to Gordium as Setup facts (anything else it says is history Gordium doesn't take, such as the use before the change). It isn't counted in the agreement rate. A note that gave a Setup fact and says more ("Sprinkler System: Not required for F-2, M and U occupancy per BCNYS 903.2") is graded on the rest, and its evidence names the fact it gave. |

The answer keys (`statements.yaml`) were not changed. A hand calculation in a grade's evidence is the eval's own note, never Gordium's answer. What the reader missed comes from a Read inside of each upgraded copy (`revit_read_inside.yaml`); the upgrade times and dialogs are from the laptop's trial log, not committed.

## Europa: 365 Connecticut (the restaurant)

**Answer:** 0 of 17 notes agree; 17 can't tell. Nothing in egress is measured, because no room is read. The 2 Gordium bugs graded before merge train 6 (the sprinkler rules' and 1023.2's walls rating's unearned not-applicable, bug 1) now need review.

| Read | |
|---|---|
| Levels | 2 of 18 sent as stories ("1st floor" and "Kitchen Crawl Space"); the second floor (the banquet room) isn't, because nothing on it was read |
| Rooms | none: 19 Rooms are unplaced, not enclosed or redundant, so none is read |
| Doors and windows | 23 doors and 56 windows and doors, none tied to a room |
| Stairs | 3 sketched stairs ("existing stair", and two "7" max riser 11" tread"), not read |
| Lot | drawn, a 99.6 by 116.5 ft rectangle; zoning works out its geometry on every computer since #404 (it failed on Windows before) |
| Code after Setup | the Building Code ("a building of Group A-2, F-1, S-2"), the existing building work held for review |

<!-- grades:365_connecticut -->
| Statement | The architect's words | Gordium's answer | Agree? | Label | Evidence |
|---|---|---|---|---|---|
| `buildings` | 3 story brick building type 3B / 2 story frame building type 5B | no check (construction type isn't read or asked; Table 601 isn't among Gordium's rules) | disagree | can't tell | Gordium doesn't check construction types yet. |
| `sprinklers` | 1. An automated sprinkler system is not required for the work area per EBCNYS (Existing Building Code of New York State) 704.2.2 and BCNYS 903.2.1.2 (A-2), BCNYS 903.2.3 (F-1) and BCNYS 903.2.9 (S-2) | 903.2.1.2 (Group A-2) and 903.2.4 (Group F-1): needs review, "Spaces: no room is read from this model (the model sends none), so its spaces and corridors aren't known"; 903.2.10 (parking garages, 2025's section for the architect's S-2): a person's check | disagree | can't tell | This statement supplied the Setup facts occupancy groups (A-2, F-1, S-2) and sprinkler system None. No room is read (19 Rooms unplaced, not enclosed or redundant), so no fire area's size or occupant load is measured, and the A-2 and F-1 rows now need review, saying why. Before #393 (merge train 6) they came back "not applicable: no spaces" and left the pane (EVAL.md bug 1, then a Gordium bug). The review matters here: 903.2.1.2 item 3 requires a sprinkler system where an A-2 fire area "is located on a floor other than a level of exit discharge serving such occupancies", and the banquet room (statement occupant_load_second_floor) is A-2 on the second floor. So the Building Code asks for sprinklers, and the architect's "not required" rests on the Existing Building Code (EBCNYS 704.2.2), which Gordium names but doesn't check, as in Rhode Island's 903.2.8 row. Renumbered since 2010: the architect's 903.2.3 (F-1) and 903.2.9 (S-2) are 2025's 903.2.4 and 903.2.10. |
| `extinguishers` | 2. Portable fire extinguishers to be provided per NYSFC 906 (New York State Fire Code), 1 extinguisher rated class K within 30 feet of commercial cooking equipment. | no check (the Fire Code of New York State isn't in Gordium) | disagree | can't tell | NYSFC 906 isn't loaded. |
| `fire_alarm` | 3. An approved manual fire alarm system, automatic fire detection system or automatic heat detection system shall be installed in accordance with the provisions of this code and NFPA 72 in the existing restaurant space and new dining addition (BCNYS 907.2.1). Fire alarm systems required by this chapter or the Fire Code of New York State shall be monitored by an approved supervising station in accordance with NFPA 72. The automatic fire detectors shall be smoke detectors. | "Group A's manual fire alarm system (BCNYS 907.2.1)" and "Group A's smoke detection, New York's (BCNYS 907.2.1.3)": a person's check | disagree | can't tell | This statement supplied the Setup fact project work (existing building work: "the existing restaurant space and new dining addition"). Both rows are flags a person checks; Gordium doesn't measure the assembly occupant load without rooms. |
| `exits` | 4. Means of Egress: - (2) exits required per BCNYS 1019.1. - (2) provided - Provide constant (when occupied) means of egress illumination in exit enclosures of min. 1 foot-candle at the walking surface level. - Provide emergency illumination power as indicated on drawings. | 1st floor: "Exits per story by occupant load, one where 1006.3.4 allows (BCNYS 1006.3.3)": needs review, "the story's routes aren't measured: the model doesn't give its rooms: no room is read"; lighting 1008.2 and 1008.3: a person's check | disagree | can't tell | No room read, so no exit is counted. The rule is renumbered (2010 1019.1 is 2025 1006.3.3), and its table is unchanged: 1 to 500 occupants, 2 exits. |
| `travel_distance` | 114'-0" exit access travel distance (200'-0" allowed) | "Table 1017.2 in a building of two or more groups": a person's check (a building of Groups A-2, F-1 and S-2); the travel isn't measured (no room read) | disagree | can't tell | A mixed building's travel rows are a person's check by design (decision 2026-11-23, item 3). Group A without a sprinkler system is 200 ft in both 2010 and 2025. |
| `exit_enclosure` | 1 hr vertical exit enclosure per BCNYS 1020.1 - provide required illumination and emergency power | "Fire-resistance rating of exit stairway enclosures (BCNYS 1023.2)": a person's check; the rule over the rooms, "An exit enclosure's walls rated (BCNYS 1023.2, 1024.3)": needs review, "no room is read from this model"; the stairs aren't read | disagree | can't tell | Nothing is measured: no room is read, and the model's 3 stairs are Revit 2011 sketch stairs, which aren't read. Before #393 (merge train 6) the walls rating rule came back "not applicable" for want of rooms and left the pane (EVAL.md bug 1, then a Gordium bug), though the building has exit stairways and the architect rates their enclosure 1 hour; now it needs review. The rule is renumbered (2010 1020.1 is 2025 1023.2), and it's still 1 hour under four stories. |
| `occupant_load_first_floor` | Occupant load first floor: 1. Restaurant : - tables and chairs (dining): 665sf x 1occupant/15sf net = 45 occupants - tables and chairs (bar area): 105sf x 1 occupant/15sf net = 7 occupants - standing space (bar area): 127sf x 1occupant/5sf net = 26 occupants 2. Commercial kitchen: - 657sf gross x 1 occupant/200sf gross = 4 occupants total occupant load: 82 | not measured (no room read) | disagree | can't tell | By hand, the arithmetic holds (665/15 = 44.3 → 45, 105/15 = 7, 127/5 = 25.4 → 26, 657/200 = 3.3 → 4; 82), and the 2025 factors are the same (Table 1004.5: 15 net, 5 net, 200 gross). |
| `occupant_load_first_floor_other_version` | seating : 330 sf + 340 sf + 118 sf = 788 sf / 15 sf net= 53 occupants standing: 159 sf / 5 sf net = 32 occupants commercial kitchen : 657 sf / 200 sf gross = 4 occupants total : 89 occupants | not measured (no room read) | disagree | can't tell | By hand, 788/15 = 52.5 → 53, 159/5 = 31.8 → 32, plus 4 gives 89. The model holds both workings (82 and 89), and the file doesn't say which the permit used. |
| `occupant_load_second_floor` | Occupant load second floor: 1. Restaurant : - tables and chairs (banquet): 595sf x 1occupant/15sf net = 40 occupants total occupant load: 40 | not measured (no room read) | disagree | can't tell | By hand, 595/15 = 39.7 → 40, the same factor in 2025. |
| `wall_rating` | 2 hr wall rating per BCNYS 601 | no check (Table 601 isn't among Gordium's rules) | disagree | can't tell | Construction type ratings aren't checked yet. |
| `roof_rating` | 1 hr rated roof construction per BCNYS 704.10 Exc. 3 | "Openings above an adjacent roof on the same lot (BCNYS 705.9.6)": a person's check | disagree | can't tell | The 2010 704.10 (vertical exposure, exception 3) is 2025's 705.9.6; a flag, not measured. |
| `roof_openings` | BCNYS 705.6 Exc.4 | no check (fire walls, Section 706, aren't among Gordium's rules) | disagree | can't tell | The 2010 705.6 exception 4 (a fire wall ending at the roof) is 2025's 706.6; not in Gordium. |
| `parapet` | no parapet required per BCNYS 704.11 Exc.2 | "Parapets on exterior walls, and when none is needed (BCNYS 705.12)": a person's check | disagree | can't tell | The 2010 704.11 exception 2 is 2025's 705.12 exception 2; a flag, not measured. |
| `separation_line` | "separation line " per BCNYS 704.3 | "Buildings on the same lot, an imaginary line between them (BCNYS 705.3)": a person's check | disagree | can't tell | The 2010 704.3 is 2025's 705.3; a flag. |
| `fire_barrier` | 2 hr fire barrier per BCNYS 707.3.9 | no rule for it (Gordium's 707.3 rules are the exit enclosure's, passageway's and horizontal exit's) | disagree | can't tell | Fire areas and separated occupancies (707.3.10, Table 508.4 in 2025) aren't checked yet. |
| `fire_wall` | 3 hr noncombustable fire wall per BCNYS 705.1 and 705.4 | no check (Section 706 isn't among Gordium's rules) | disagree | can't tell | Fire walls aren't checked yet. |
<!-- /grades -->

## 422 Auburn (the brewery)

**Answer:** 0 of 22 notes agree; 21 can't tell (the sprinkler note was a Gordium bug before merge train 6, bug 1); 1 code changed. The code change is the future mercantile space: 37 occupants at the 2010 code's 30 sq ft each, 19 at the 2025 code's 60.

| Read | |
|---|---|
| Levels | 3 stories ("Level 1", "First Floor", "Second Floor") of 7 levels |
| Rooms | none drawn: 18 enclosed areas on Level 1 have no Room, and the room labels ("BREWERY (F-2) - 1,734 SF - 9 OCCUPANTS" ...) are text notes |
| Doors and windows | 32 doors and 47 windows and doors |
| Stairs | 2 sketched stairs, not read |
| Lot | drawn; zoning finds 8 building elements reaching past it (the stand-in zoning's lot coverage fail, out of scope) |
| Code after Setup | the Building Code ("a building of Group F-2, M, U") |

<!-- grades:422_auburn_ave -->
| Statement | The architect's words | Gordium's answer | Agree? | Label | Evidence |
|---|---|---|---|---|---|
| `work` | 1.1 The project consists of the change of occupancy of a one story brick building (type IIIB) from a motor vehicle repair garage (occupancy S-1) to a Microbrewery (occupancy F-2). Existing Building Code of New York State (EBNYS) chapter 9 "change of occupancy" applies. | after Setup: "Work on an existing building: the Existing Building Code governs" (work area method), and Chapter 10's flags, each a person's check: "Change of use (EBCNYS 1001.2.1)" and 43 more | disagree | can't tell | This statement supplied the Setup facts change of occupancy, Group F-2, existing building work and the work area method; Gordium takes them and lists the chapter they bring in as a person's checks (merge train 6, #394; it was one line, EBCNYS 605.2's, before). The rest, the building's construction type (IIIB), isn't checked: Table 601 isn't among Gordium's rules. |
| `attached_building` | 1.2 The existing one story building is attached to a two story building of the same building type (IIIB). Building Code of New York State (BCNYS) 704.3 "buildings on the same lot" applies. | "Buildings on the same lot, an imaginary line between them (BCNYS 705.3)": a person's check | disagree | can't tell | The 2010 704.3 is 2025's 705.3; a flag, not measured. |
| `zoning` | 1.3 Zoning variance for Brewery use (F-2) has been granted (Application # 207254). | out of scope (Gordium has only the City of Ithaca's zoning; the zone sent is an Ithaca stand-in) | disagree | can't tell | Buffalo's zoning isn't in Gordium. |
| `sprinklers` | 1.5 Sprinkler System: Not required for F-2, M and U occupancy per BCNYS 903.2. | 903.2.4 (Group F-1) and 903.2.7 (Group M): needs review, "Spaces: no room is read from this model (the model sends none), so its spaces and corridors aren't known"; "Repair garages (BCNYS 903.2.9.1)": a person's check | disagree | can't tell | This statement supplied the Setup facts occupancy groups (F-2, M, U) and sprinkler system None. No Room is drawn in the model, so no fire area is measured and the rows need review. By hand the architect's "not required" holds (Group F-2 has no 903.2 requirement in either code, and 1,116 sq ft of Group M is far under 903.2.7's 12,000). Before #393 (merge train 6) the F-1 and M rows came back "not applicable: no spaces" and left the pane, an unearned not-applicable (EVAL.md bug 1, then a Gordium bug). |
| `fire_alarm` | 1.6 Fire alarm and detection system: Not required per BCNYS 903.2 | "Group F's manual fire alarm system (BCNYS 907.2.4)" and "Group M's manual fire alarm system (907.2.7.1)": a person's check | disagree | can't tell | Flags a person checks; the occupant loads they turn on aren't measured. (The statement cites 903.2 for the alarm; the alarm sections are 907.2 in both codes.) |
| `one_exit` | 1.8 Means of egress: Building with one exit per BCNYS 1019.2: - F-2 - 1 story - <50 occupants - <75 ft max. travel distance | "Tables 1006.3.4(1) and (2) in a building of two or more groups (BCNYS)": a person's check; each story's "Exits per story by occupant load, one where 1006.3.4 allows (BCNYS 1006.3.3)": needs review, "the story's routes aren't measured: the model doesn't give its rooms: no room is read" | disagree | can't tell | Nothing measured. The rule is the same in substance: 2010's Table 1019.2 (first story, F, 50 occupants, 75 ft) is 2025's Table 1006.3.4(2) (49 occupants, 75 ft). By hand, the floor's own labels add to 50 or 62 (statement total_first_floor), more than 49 if the brewery and the future mercantile space share the story's exit: which occupants the one exit serves isn't stated. |
| `heights_areas` | 1.9 Heights and areas: Existing acceptable per EBNYS 912.5 | "Height and area, change to a higher hazard category (EBCNYS 1011.6.1)": a person's check | disagree | can't tell | The 2010 EBCNYS 912.5 is in 2025's Section 1011 (change of occupancy classification). Gordium lists 1011.6.1 as a person's check (merge train 6, #394): construction type and allowable areas aren't among its checks, and the occupancy before the change isn't stated, so which way the change goes isn't known. |
| `exterior_walls` | 1.10 Exterior wall fire-resistance rating: Existing acceptable per EBNYS 912.6 | "Exterior walls, change to a higher hazard category (EBCNYS 1011.7.1)": a person's check | disagree | can't tell | The 2010 EBCNYS 912.6 is in 2025's Section 1011 (change of occupancy classification). Gordium lists 1011.7.1 as a person's check (merge train 6, #394): ratings and fire separation distances aren't in the model. |
| `travel_distance` | 67 FT MAX. TRAVEL DISTANCE | not measured ("the story's routes aren't measured: the model doesn't give its rooms: no room is read"); "Table 1017.2 in a building of two or more groups (BCNYS)": a person's check | disagree | can't tell | No room read. |
| `room_brewery` | BREWERY (F-2) - 1,734 SF - 9 OCCUPANTS | not measured (no Room is drawn) | disagree | can't tell | By hand: 1,734 / 9 is about 200 sq ft per occupant. Both codes give industrial areas 100 gross (18 occupants) and commercial kitchens 200 gross (9). Which use the architect took isn't stated: a question for the architect, not a finding. |
| `room_tasting_deliveries` | DELIVERIES (U) - 587.5 SF - 3 OCCUPANTS | not measured (no Room is drawn) | disagree | can't tell | This statement's "(U)" supported the Setup fact occupancy groups. By hand, 587.5 / 200 = 2.9 → 3: 200 gross is the factor of commercial kitchens and parking garages in both codes. Storage, stock and shipping areas (300 gross) would give 2. Which use the architect took for deliveries isn't stated. |
| `room_future_mercantile` | FUTURE MERCANTILE SPACE (M) - 1,116 SF - 37 OCCUPANTS | not measured (no Room is drawn) | disagree | code changed since 2010 | This statement's "(M)" supported the Setup fact occupancy groups. 37 is 1,116 / 30, the 2010 code's factor for mercantile on a grade floor. The 2025 code's Table 1004.5 has one mercantile factor, 60 gross (Gordium's own record, occupant_load_factors.yaml: "Mercantile 60 gross"), which gives 1,116 / 60 = 18.6 → 19. Gordium would give 19 once the room is drawn and marked mercantile; today it measures nothing. |
| `room_utility` | UTILITY ROOM - 138 SF - 1 OCCUPANT | not measured (no Room is drawn) | disagree | can't tell | By hand, 138 / 300 = 0.46 → 1 (accessory storage and mechanical, the same in 2025). |
| `total_brewery` | TOTAL OCCUPANT LOAD BREWERY: 12 | not measured | disagree | can't tell | By hand, 9 + 3 = 12. |
| `total_first_floor` | TOTAL OCCUPANT LOAD FIRST FLOOR: 62 | not measured | disagree | can't tell | By hand, the four labels add to 50, not 62 (62 = 50 + 12, the brewery's subtotal possibly counted twice). |
| `total_second_floor` | TOTAL OCCUPANT LOAD SECOND FLOOR: 7 | not measured | disagree | can't tell | The second floor's rooms aren't drawn either. |
| `egress_lighting` | PE DENOTES EGRESS LIGHTING - HAS TO BE "ON" DURING BUSINESS HOURS | "Means of egress lit while occupied (BCNYS 1008.2)" and the rest of 1008: a person's check | disagree | can't tell | Lighting isn't in the model. |
| `wall_rating` | 2 HR RATED WALL ASSEMBLY (BCNYS 508.3.3 AND BCNYS 601) | no rule for it (separated occupancies, 2025 Table 508.4, and Table 601 aren't among Gordium's rules) | disagree | can't tell | The 2010 508.3.3 is 2025's 508.4; not checked yet. |
| `wall_rating_601` | 2 HR RATED WALL ASSEMBLY (BCNYS 601) | no check (Table 601) | disagree | can't tell | Construction type ratings aren't checked yet. |
| `rated_door` | PROVIDE NEW 1.5 HR RATED DOOR ASSEMBLY IN EXIST. OPENING | each door's "A door in an exit enclosure's wall rated (BCNYS Table 716.1(2))" row: needs review, "door required rating hours not measured" (the wall it is in "may be an exit enclosure's, a corridor's, a shaft's, a fire barrier's or a fire wall's, up to 3 hours"), the door type's Fire Rating blank | disagree | can't tell | Gordium covers the door with a review row but measures no rating: the wall's required rating (the 2-hour occupancy separation, statement wall_rating; 2025 Table 508.4) isn't among its rules, and the door type gives no Fire Rating. |
| `beams_rated` | EXIST. STL' BEAMS TO BE 1HR FIRE RATED, TYP OF 30 | no check (structural fire resistance) | disagree | can't tell | Not in Gordium. |
| `roof_rating` | 1 HR RATED ROOF CONSTRUCTION (BCNYS 704.10) | "Openings above an adjacent roof on the same lot (BCNYS 705.9.6)": a person's check | disagree | can't tell | The 2010 704.10 is 2025's 705.9.6; a flag. |
<!-- /grades -->

## 385 Rhode Island (the textile arts center)

**Answer:** 0 of 11 graded notes agree; 11 can't tell (the sprinkler note was a Gordium bug before merge train 6: the F-1 sprinkler rule's unearned not-applicable, bug 1). The most telling row: "Sprinkler system required: Group R (BCNYS 903.2.8): The Building Code's limit isn't met". It is held for review because the work is on an existing building. The architect answers it with the Existing Building Code (2010 EBCNYS 704.2.2), which Gordium names and doesn't check.

| Read | |
|---|---|
| Levels | 2 of 10 levels |
| Rooms | none: 6 Rooms are unplaced, not enclosed or redundant |
| Doors and windows | 9 doors and 32 windows and doors |
| Stairs | 7 drawn as runs (the existing stair has 18 risers of 7.15 in and 8.5 in treads), but not sent: "Gordium: These are all the stairs" isn't set |
| Lot | two outlines drawn on the Property Lines layer, so neither is taken ("several lot outlines") |
| Code after Setup | the Building Code ("a building of Group F-1, R-3") |

<!-- grades:385_rhode_island -->
| Statement | The architect's words | Gordium's answer | Agree? | Label | Evidence |
|---|---|---|---|---|---|
| `work` | 1.1 The project consists of changes and alterations to a two story wood frame building (type VB). | after Setup, "Work on an existing building: the Existing Building Code governs" (work area method) | disagree | can't tell | This statement supplied the Setup facts existing building work and two stories. The rest, the construction type (VB), isn't checked: Table 601 isn't among Gordium's rules. |
| `first_floor_occupancy` | First Floor: Change of occupancy from mercantile use (M) to a textile arts center (F-1): Existing Building Code of New York State (EBNYS) chapter 9 "change of occupancy" applies. | after Setup, the Building Code: "a building of Group F-1, R-3"; Chapter 10's flags, each a person's check ("Change of use (EBCNYS 1001.2.1)" and 43 more) | Setup input | match | The change of occupancy, Group F-1 and the work area method came from this statement. |
| `second_floor_occupancy` | Second Floor: Alteration Level 3 of one dwelling unit (R-3) | Group R-3 taken; the alteration level isn't stated, so every chapter's checks show | disagree | can't tell | This statement supplied the Setup fact occupancy group R-3. Its "Alteration Level 3" wasn't given: it's said of the second floor only, and Gordium's mark is the whole work's, so every chapter's checks show and none is settled. |
| `zoning` | 1.2 Zoning: Variance for Textile Arts Center with dyeing has been granted (Application # 216186). | out of scope (Gordium has only the City of Ithaca's zoning; the zone sent is an Ithaca stand-in) | disagree | can't tell | Buffalo's zoning isn't in Gordium. |
| `sprinklers` | 1.4 Sprinkler System: Not required for F-1 occupancy per BCNYS 903.2.3 and R-3 per EBNYS 704.2.2 | First and Second Floor: "Sprinkler system required: Group R (BCNYS 903.2.8)": "The Building Code's limit isn't met, but for work on an existing building the existing building may keep what it has (101.4.2) or the Existing Building Code may set its own": needs review. 903.2.4 (Group F-1): needs review, "no room is read from this model". | disagree | can't tell | This statement supplied the Setup fact sprinkler system None. Gordium rightly raises that the Building Code asks a sprinkler system throughout a building with a Group R fire area (903.2.8). The architect answers it with the Existing Building Code (2010 EBCNYS 704.2.2), which Gordium names but doesn't check. Whether that relief holds under the 2025 Existing Building Code is a person's check. The F-1 row needs review because no room is read (6 Rooms unplaced, not enclosed or redundant); before #393 (merge train 6) it came back "not applicable: no spaces" and left the pane (EVAL.md bug 1, then a Gordium bug). |
| `fire_alarm_first_floor` | 1.5 Fire alarm and detection system: First Floor: Manual fire alarm system or automatic fire detection system not required per BCNYS 907.2.4 | "Group F's manual fire alarm system (BCNYS 907.2.4)": a person's check | disagree | can't tell | A flag; the occupant load isn't measured. The section number is the same in 2025 (two or more stories of Group F with 500 or more occupants). |
| `fire_alarm_second_floor` | Second Floor: Manual fire alarm system not required, interconnected and hardwired smoke alarms with battery back up are located throughout the house as required by NYS code: 1 in each bedroom; 1 in vicinity of each bedroom in hallway. | "Smoke alarm locations, Groups R-2 to R-4 and I-1 (BCNYS 907.2.11.2)" and the other 907.2.11 rows: a person's check | disagree | can't tell | Smoke alarms aren't read from the model. |
| `means_of_egress` | 1.8 Means of egress: First Floor: New means of egress per BCNYS. Second Floor: Existing acceptable per EBNYS 705.3.1 - one tenant, no shared exits. | each story's "Exits per story by occupant load, one where 1006.3.4 allows (BCNYS 1006.3.3)": needs review, "the story's routes aren't measured: the model doesn't give its rooms: no room is read"; "Single-exit buildings and stories (EBCNYS 804.5.1.1)": needs review | disagree | can't tell | No room read. This statement supplied the Setup fact shared exits or corridors No, from "one tenant, no shared exits". |
| `heights_areas` | 1.9 Heights and areas: Existing acceptable per EBNYS 912.5 | "Height and area, change to a higher hazard category (EBCNYS 1011.6.1)": a person's check | disagree | can't tell | The 2010 EBCNYS 912.5 is in 2025's Section 1011 (change of occupancy classification). Gordium lists 1011.6.1 as a person's check (merge train 6, #394): construction type and allowable areas aren't among its checks. |
| `exterior_walls` | 1.10 Exterior wall fire-resistance rating: Existing acceptable per EBNYS 912.6 | "Exterior walls, change to a higher hazard category (EBCNYS 1011.7.1)": a person's check | disagree | can't tell | The 2010 EBCNYS 912.6 is in 2025's Section 1011 (change of occupancy classification). Gordium lists 1011.7.1 as a person's check (merge train 6, #394): ratings and fire separation distances aren't in the model. |
| `accessibility` | 1.11 Accessibility: 1. At least one accessible building entrance. 2. At least one accessible route from an accessible building entrance to primary function areas. Accessibility can not be provided due to space limitations at front of building and insufficient access to the back (see site plan). 4. At least one accessible toilet room complying with Section 1109.2.1 of the Building Code of New York State | only the accessible means of egress (1009) and accessible door hardware (1010.2.2), as a person's check | disagree | can't tell | Chapter 11 (accessible entrances, routes, toilet rooms) isn't among Gordium's checks. |
| `existing_stair` | EXIST. WD. STAIR TO REMAIN, 18 RISERS @ 7.25" 17 TREADS @ 8.5" | the stair rows (1011.2 to 1011.11): needs review, "the stairs aren't read yet". The stairs aren't sent until "Gordium: These are all the stairs" says Yes, though Revit's layer read this stair: 18 risers of 7.146 in, treads of 8.5 in | disagree | can't tell | Once read, its 8.5 in treads (11 in least, 10 in in Group R-3) and 7.15 in risers (7 in, 7 3/4 in in Group R-3) would be held to the Building Code. The architect keeps it as existing under the Existing Building Code, which Gordium doesn't check. The drawn risers (10 ft 8 5/8 in / 18 = 7.15 in) aren't the label's 7.25 in: the label and the drawing differ by 0.1 in, a note for the architect, not a code finding. |
<!-- /grades -->

## 288 Linwood (the bed and breakfast)

**Answer:** 0 of 13 notes agree; 13 can't tell (one of them for bug 3). Which code governs can't be told as recorded, so every egress row needs review; since #401, Gordium: Bed and breakfast Yes would settle it (the Residential Code).

| Read | |
|---|---|
| Levels | 4 levels (First Floor, Second Floor, Attic Front, Attic Back) |
| Rooms | 25 on the first and second floors, none on the third. 45 enclosed areas with no Room: 10 gaps between walls on floors 1 and 2, and 35 on the attic levels, where the third floor's apartment has no Rooms |
| Doors and windows | 36 doors (21 with both sides known) and 85 windows and doors |
| Stairs | 3 sketched stairs, not read |
| Lot | not drawn |
| Code after Setup | can't tell (bug 3) |

<!-- grades:288_linwood_ave -->
| Statement | The architect's words | Gordium's answer | Agree? | Label | Evidence |
|---|---|---|---|---|---|
| `work` | 1.1 The project consists of interior modifications and renovations on the first and second floor of a 3 story brick building (type IIIB) to turn the current mixed use building into a bed and breakfast dwelling with owner occupied third floor. | after Setup, existing building work, 3 stories, the work area method | disagree | can't tell | This statement supplied the Setup facts existing building work and 3 stories. The rest, the construction type (IIIB), isn't checked: Table 601 isn't among Gordium's rules. |
| `occupancy_now` | 1.2 Current occupancy of first and second floor: Business (B), third floor: Apartment (R-3) | "The occupancy groups before the change of occupancy, or the rooms that change": needs review, asking Gordium: Previous occupancy groups (not stated in this recording) | disagree | can't tell | The recorded check predates the fact: Gordium: Previous occupancy groups (#399, merge train 6) now takes the groups before a change of occupancy, and Gordium asks it. Stated (B, R-3), it would decide which way the change goes by Table 1011.5; recorded as received, it isn't stated. |
| `change_of_occupancy` | Project is change of occupancy from B to R-3 (single family dwelling) and successively to an owner occupied bed and breakfast dwelling. EBNYS Chapter No. 9 as well as foregoing chapters and appendix J of the Residential Code (RAJ704)apply. | "Which code governs this building: can't tell yet": "a bed and breakfast is under the Residential Code only as an R202 bed and breakfast dwelling ...": say whether it is an R202 bed and breakfast dwelling (Gordium: Bed and breakfast) | disagree | can't tell | This statement supplied the Setup facts Group R-3, change of occupancy and the work area method. Its answer (an owner-occupied bed and breakfast dwelling under the Residential Code) wasn't stated when the model was recorded: there was no way to say it (EVAL.md bug 3). Since #401 (merge train 6) Gordium asks for it as Gordium: Bed and breakfast; the recorded request replayed with it stated Yes gives the Residential Code (R101.2 item 4). As recorded, the code stays undecided and every egress row needs review. |
| `zoning` | 1.3 Zoning is R-4 apartment district, the use of the building complies. | out of scope (Gordium has only the City of Ithaca's zoning; the zone sent is an Ithaca stand-in) | disagree | can't tell | Buffalo's R-4 isn't in Gordium. |
| `sprinklers` | 1.5 Sprinkler System: Not required, third floor apartment has been previously approved. | "Sprinkler system required: Group R (BCNYS 903.2.8)": "The Building Code's limit isn't met, but for work on an existing building ...": needs review; which code governs isn't known | disagree | can't tell | This statement supplied the Setup fact sprinkler system None. Whether the Building Code or the Residential Code applies isn't settled (bug 3), and the reason the note gives (the third floor's apartment already allowed by the city) is the existing building's, which Gordium doesn't check. |
| `fire_alarm` | 1.6 Fire alarm and detection system: Per drawings and specifications. | the 907.2 rows and the Residential Code's alarm rows, a person's check | disagree | can't tell | The statement points to the drawings and gives no answer to grade. |
| `fire_safety_notice` | 1.7 Provide fire safety notice at occupied side of entrance door of each bedroom for transient use indicating: - means of egress - evacuation procedures to be followed in the vent of a fire or smoke condition or upon activation of a fire or smoke-detecting or other alarm device | no check (a posted notice isn't in the model or in Gordium's rules) | disagree | can't tell | Not in Gordium. |
| `means_of_egress` | 1.8 Means of egress: 2 means of egress from each floor provided. | needs review: which code governs isn't known; the stairs aren't read (3 Revit 2011 sketch stairs); no room is marked a sleeping room | disagree | can't tell | The 25 Rooms are read, but no exit route is worked out. |
| `heights_areas` | 1.9 Heights and areas: OK | no heights-and-areas rule (Chapter 5's 504 to 506 aren't among Gordium's rules) | disagree | can't tell | Not checked yet. |
| `exterior_walls` | 1.10 Exterior wall fire-resistance rating: OK | "Exterior wall ratings by construction and separation distance (BCNYS 705.5)": a person's check | disagree | can't tell | The fire separation distance needs the lot, and no lot is drawn. |
| `live_load` | 1.11 Structural: Live load change per BCNYS 1607.1: Office: 50psf Residential: 40psf | no check (structure isn't in Gordium) | disagree | can't tell | Not in Gordium. Table 1607.1 still gives offices 50 psf and residential 40 psf in 2025. |
| `smoke_alarms` | 16.2 Contractor to verify/provide that interconnected and hardwired smoke alarms with battery back up are located throughout the house as required by NYS code: 1 in each bedroom; 1 in vicinity of each bedroom in hallway. See drawings. | "Smoke alarms: bedrooms, sleeping areas, each story (R310.3, BO102.4)" and BCNYS 907.2.11: a person's check | disagree | can't tell | Smoke alarms aren't read from the model. |
| `co_alarm` | 16.3 Contractor to verify/provide one carbon monoxide alarm per NYS Code. Listed and approved combination CO/smoke detector may be used as needed. | "Carbon monoxide alarms (R311.1, BO102.5, BO105.12)": a person's check | disagree | can't tell | Carbon monoxide alarms aren't read from the model. |
<!-- /grades -->

## The walkthrough

**Answer:** Europa, run end to end on a trial copy with main's build of 2026-12-02, is in [365_connecticut/WALKTHROUGH.md](365_connecticut/WALKTHROUGH.md): six rounds of answers, from the architect's notes to each room's use, then the Excel workbook and the permit sheets beside his notes. Main now reads its 24 Rooms on its own. The rows to review fall from 7,614 to 1,587, and the Building Code's limit is decided on the first door rows (19 door heights met, one not), each held for the Existing Building Code; but no figure can be set beside his yet: Gordium doesn't measure a room's floor area for the Building Code, and on the first floor 11 rooms' floor contents and 8 rooms' floor outlines aren't read, so no route is traced. The three marked exits aren't read as exits: door 1 has no clear opening, and doors 3 and 26 open from rooms that aren't read. The screenshots and the video come at the screen recording. Since then, merge train 8 measures a room's floor area whatever its routes (#415: on a later live run, the banquet room's 40, the architect's figure) and traces the first floor's routes from the rooms that are read, every figure still needing review (#416, #418); the walkthrough's rounds weren't run again.

## Reproducing it

On the trial laptop, from this branch's worktree, with Revit 2027 running and idle (`revit.lock` taken), for each model:

```powershell
$T = "$env:LOCALAPPDATA\Gordium\trial"; $E = "$T\permit_eval"
python apps\revit_addin\tools\evals\permit_model_eval.py requests 365_connecticut --trial $E --original "<the original .rvt>"
Copy-Item "$E\365_connecticut_upgrade.json" "$T\set_marks_request.json"         # wait for its set_marks line
Copy-Item "$E\365_connecticut_check_as_received.json" "$T\check_project_request.json"   # wait for check_project
python apps\revit_addin\tools\evals\permit_model_eval.py extract 365_connecticut "$T\results.jsonl" as_received --offset <the log's size before>
```

Then the same for `after_setup`. Things to know:
- The check's answer is read from the file its `check_project` line names (`answer_file`): the full answer is kept for the last 5 checks only, so extract each pass before checking five more. The log starts afresh past 64 MB (the file before it is `results.previous.jsonl`); an offset taken before that is read on from the previous file.
- Revit raises its Idling event, where the add-in reads request files, only after something happens on screen. A request can sit untaken on the Home screen until the window gets a mouse-move message.
- The upgrade notices above must be answered (Close, then OK).
- The `*_check_*.json` files are the small request inputs (150 to 520 bytes, which a file listing rounds to "0 KB" or "1 KB"). The results are in the trial log, and every grade comes from the requests recorded here, replayed in the repo.
- `python apps\revit_addin\tools\evals\permit_model_eval.py render` writes the grade tables above from `grades.yaml`.
