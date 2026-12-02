# Needs-review audit: the four-unit apartment again (2026-12-01)

**Purpose:** every result the four-unit apartment leaves in "needs review" on today's main, sorted by its cause, counted (results and distinct things to do), and the fixes ranked by results settled per unit of work and risk.\
**For:** Ben, the coordinator and the engineers choosing what to build next.\
**Kept current by:** nobody: a dated record. A later audit gets its own file (the one before this: [2026-11-29_needs_review_audit.md](2026-11-29_needs_review_audit.md)).

The product rule: ask the architect as few questions as possible, and show as few "needs review" results as the law and the model allow, never at the cost of a false pass. The new results screen (PR #377) shows the four-unit apartment with **1,213 results needing review**. This audit says where they come from, on main at `e80a62c7c` (2026-12-01).

## What was checked

The pane's answer is the checker's answer to the Revit add-in's recording of the building, `test_data/test_sites/new_york/ithaca_city/four_unit_apartment/revit_check_site_request.json` (2026-11-23; `apps/revit_addin/tools/evals/make_apartment_answer.py` makes the pane's file from it). Three versions:

- **(a) As the pane shows it.** The request as recorded: zone R-3a, multiple family, nothing else stated.
- **(b) As an architect would set it up.** (a), plus the ground stated flat at Level 1's floor (`ground_is_flat`, `grade_elevation` 0, as the four-unit eval states it) and Setup answered as the architect of this building would: 4 dwelling units, 0 rooms let for profit, new construction, 1 primary building of the lot's use, 2 stories, not a corner lot, no ADU, no home business, no stream, no R-1 land next door; Group R-2, NFPA 13R with its heights within 903.3.1.2's limits, 2 stories above grade plane, no standpipe, not every unit with a separate means of egress, no smokeproof enclosures, and No to every other yes/no (atrium, fixed seating, assembly spaces, special egress spaces, mezzanines, high-rise, underground, aircraft, stages, care facility, ambulatory care, existing-building work and the rest). The 1031 escape-opening statement is left blank: the design doesn't say it (stating it either way changes no result here).
- **(c) (b) as today's Revit reader would send it.** The recording is from before the reader sent every level of the model (`all_levels`, 2026-11-25); (c) adds the two levels it lists, nothing else.

A result "needs something from you" when one of its asks is a question, a mark, a model fix, a survey, a measurement by hand or an open question; the rest are for the architect to confirm against the code (the pane's split, `ResultViews.FromYou`).

| | Needs review | Needs something from you (of which: wait on a Setup question) | To confirm against the code | Complies | Met as stated | Doesn't apply | Fails |
|---|---|---|---|---|---|---|---|
| (a) as the pane shows it | **1,213** | 794 (739) | 419 | 1 | 0 | 1 | 0 |
| (b) Setup answered, ground stated | **565** | 118 (0) | 447 | 44 | 2 | 364 | 0 |
| (c) (b) with every level listed | **549** | 102 (0) | 447 | 60 | 2 | 364 | 0 |

(a) reproduces the screen's numbers exactly (1,213; 794; 739; 419). So the first thing to say plainly: **648 of the 1,213 go once the Setup form is answered** (42 answers, most of them a quick No). The pane is right to hold them: a blank Setup answer is never a "No".

The stated flat ground changes nothing in (b) on this recording: the stairs' doors straight outside are read as their exits only where the levels can be put in order, and without `all_levels` they can't. With every level listed, the ground counts (c with the ground: 549; without it: 565).

## The causes, (b) Setup answered (565 results)

Each result is counted once, by its first ask (the one to act on first).

| Cause | Results | Share | Distinct things to do |
|---|---|---|---|
| 1. A fact not stated, one Setup asks for | 0 | 0% | 0 questions (in (a): 739 results on 44 questions) |
| 1b. A fact not stated, one nothing asks for yet: a feature the building may not have at all (fire windows, ramps, elevators...) | **221** | 39% | about 22 yes/nos |
| 2. Geometry or a mark the model doesn't give (a model fix, a mark, a survey, a measurement by hand) | 118 | 21% | 96 "Fix the model" cards, 16 marks, 2 by hand, 1 survey, 1 open question |
| 2b. Geometry the model already gives, with no measuring code yet | 32 | 6% | 8 measures |
| 3. A person's check: what no model holds (labels, installation, finishes, signs, hardware heights, firestopping; 19 of them a judgment the code leaves to the official) | 192 | 34% | in 44 section cards and 49 decision cards (with 1b's) |
| 4. A reading to confirm or the law's own review condition | 2 | 0.4% | Table 1017.2's seating condition |
| 5. Other | 0 | | |

**Distinct things to do.** In (a) the architect meets 260 items: 44 Setup questions, 101 "Fix the model" cards, 19 marks, 3 by hand, 1 survey, 1 open question, 49 decisions, 42 code sections. In (b), 209: no questions, 96 "Fix the model" cards for 118 results, 16 marks, 2 by hand, 1 survey, 1 open question, 49 decisions, 44 code sections.

### The Setup questions that matter here

Results back in review if only that answer were left blank in (b) (one run per answer):

| Answer | Results | Answer | Results |
|---|---|---|---|
| Occupancy groups (R-2) | 504 | Ambulatory care facility | 9 |
| Fixed assembly seating | 64 | Stages or platforms | 9 |
| Assembly spaces | 62 | ADU on the lot | 6 |
| Existing-building work | 43 | Occupied outdoor areas | 6 |
| Special egress spaces | 27 | Care facility, atrium, voice alarm | 5 each |
| High-rise | 20 | Mezzanines, loads not by area, standpipe | 4 each |
| Aircraft-related occupancy | 16 | Home business, primary buildings, R-2 sleeping units, smokeproof enclosures | 2 each |
| Underground building | 12 | Corner lot, dwelling units, rooms let for profit, R-1 land next door, conversion, stream, egress balcony increase | 1 each |
| Sprinkler system | 12 | Stories (zoning), every building of the lot's use, separate means of egress, townhouse units, merchandise pads, occupant load increased, other levels into corridors, corridors within units, service corridors, manual fire alarm | 0 |
| 13R heights within limits; stories above grade plane | 11 each | | |

Ten answers settle nothing for this building once the others are given (`setup_facts.py` asks only what can still settle a result, so these drop off the form as the rest are answered).

### 1b. Features the building may not have (221 results)

Each of these rules applies only where the building has the feature. Nothing asks whether it does, so each shows as a person's check, mixed in with the true ones.

| Feature | Results | Feature | Results |
|---|---|---|---|
| Fire windows and fire-rated glazing (716.3, Table 716.1(3), 716.1.2, door glazing) | 31 | Elevators, escalators, platform lifts (1003.7, 1009.4, 1009.5, 1009.8, 1023.10, 708.4.1...) | 11 |
| Special rooms and uses, one checklist (tire or battery storage, garages, chutes, kitchen hoods, marinas, college housing, electrical rooms, correctional, roof hatches...) | 18 | Smoke partitions (710) | 10 |
| Ramps (1012) | 17 | Areas of refuge, assisted rescue (1009.6, 1009.7, 1009.9 to 1009.11) | 10 |
| Special finish materials (foam plastics, textile, vinyl, HDPE, stretch systems, laminates, veneers, heavy timber) | 16 | Fire shutters, curtains, sliding or oversized fire doors | 9 |
| Pressurized stairs or hoistways (909, by 909.6.3) | 16 | Door lock and hardware options (access control, electric and delayed locks, panic hardware, bolted pairs) | 9 |
| Shafts other than the exit stairs (713, 712.1.9) | 15 | Horizontal exits (1026, 707.3.5) | 8 |
| Exit passageways (1024, 707.3.4, 1023.3.1) | 11 | Egress balconies 6, alternative systems 6, exterior exit stairs 5, construction type 4, accessory occupancies 3, parapets 2, egress courts 2, curtain walls 1 | 29 |
| Smoke barriers (709, 711.2.4.4, 714.5.4) | 11 | | |

One answer each ("Does the design have fire windows?") would set its rows aside on a No, or leave them to check on a Yes. The "No ramps" tick already exists in Revit (`has_none: ramp`), but it is worded for a house and the Building Code's ramp rules don't read it.

### 2. The model doesn't give it (118 results)

Most of these are the test model's own gaps, not Gordium's: on a real project the architect would draw or mark them, and the pane rightly asks.

| Results | What | Fixed by |
|---|---|---|
| 18 | The exits aren't traced to the stairs' doors outside: the recording sends no `all_levels` | a new recording (16 settle in (c)) |
| 14 | No stairs drawn, and no "these are all the stairs" tick | the test model |
| 14 | No escape openings sent | the test model |
| 11 | The door type's leaves aren't marked | a mark (could be read from the door family: C#) |
| 10 | Door swing and the door's occupant load: the recording predates the swing-arc reading | a new recording |
| 9 | Zoning: the wall "LS New 6"" isn't a closed solid | the test model |
| 8 | A door's enclosure or corridor rating marks | marks |
| 8 | Egress through intervening rooms: each apartment is drawn as one room | the test model (its rooms) |
| 6 | Corridor walls' fire rating | a mark |
| 6 | Room function not set (Gordium: Function) | a mark (14 settle when the apartments are marked residential) |
| 4 | The door type's Fire Rating is blank | the test model |
| 4 | Guards not read | Gordium (the guards' reading) |
| 4 | Exit enclosure walls' rating, and where the stairs stand | the test model |
| 2 | Net floor area not measured, and open question 3 | Gordium |

### 2b. Geometry already sent, no measuring code yet (32 results)

| Results | What the model already shows |
|---|---|
| 8 | Fire separation distance from the lot lines (705.3, Table 705.5, Table 705.9, 705.9.x): the lot lines and the exterior walls are sent; the rating also needs the construction type |
| 5 | Heights above fire department access (903.2.11.3, 905.3, 1023.13): the levels are sent; the lowest level of fire department vehicle access is not |
| 5 | Escape openings (1031): R-2 needs them only in stories with one exit; both stories have two (once traced) |
| 4 | Stories without exterior openings (903.2.11.1.x) |
| 3 | Nothing below the level of exit discharge, three or more exits (1005.6, 1023.8, 1007.1.2) |
| 3 | Exit access stairways (1007.1.3, 1019) |
| 3 | Ceiling height of the means of egress, an exterior exit door (1003.2, 1022.2) |
| 1 | No unit's egress through another (1016.2.1) |

### 3. Person's checks (192 results): these stay

Labels, listings, installation per a standard, finish classes, door hardware heights and forces, signs, lighting, handrail details, firestopping, the stair enclosure's construction: no model holds them, and the law asks a person to look. They are right to stay in review. By section: 716 (21), 1010 (14), 803 (12), 1023 (12), 1014 (11), 707 (10), 708 (10), 714 (9 + 5 decisions), 907 (8 + 2), 705 (7 + 2), 1003 (7), 1005 (7), 1008 (7), 806 (6), 711 (5), 804 (4), 1009 (4), and 29 more across 420, 1013, 1028, 903, 1018, 508, 703, 712, 1015, 1020, 1022 and zoning's parking and loading. What can change is how they are shown: one checklist per kind of check rather than one card per code section.

## The fixes, ranked

Results settled are (b)'s unless said. "Risk" is whether the fix could ever turn a review into a pass or into "doesn't apply" wrongly.

| # | Fix | Results settled | Things to do | Work | Risk |
|---|---|---|---|---|---|
| 1 | **Ask the where-provided features once**: each feature a building fact (or one checklist on Setup), each of its rules set aside on a No | 221 (39%) | about 22 cards → about 22 answers, or one checklist | large: rule data for about 250 rules, and the Setup checklist in Revit (C#). Can go feature by feature, the biggest first: fire windows 31, special rooms 18, ramps 17 | medium: a No sets rules aside, so each feature's words must match its sections exactly (2 skeptics each) |
| 2 | **Bring the test model and its recording up to date**: re-record with today's reader (every level, door swings), draw the stairs and tick them, mark room functions, the door type's Fire Rating and leaves, close the wall, send the escape openings | most of the 118 (up to about 110) | about 50 cards | one Revit session, data only | none |
| 3 | **Measure what the geometry already shows** (2b): fire separation distance, the stories' openings, nothing below discharge, exit access stairs, ceiling heights; 1031 for R-2 stories with two exits | 32 (up to 46 with 1031's model rows) | 8 measures | medium each: measuring code, tested on real models | medium: a wrong measurement is a false pass |
| 4 | **Derive two Setup answers from the levels** where every level is listed and the ground stated: underground building No, stories above grade plane | 23 that wait on those two answers when they are left blank | 2 questions fewer | medium | medium: a model holding only some floors must never read as "none below" |
| 5 | **One card per fix, not per door** (built: see below) | 0 | "Fix the model" cards 96 → 52 in (b), 101 → 51 as the pane shows it | small, Python only | none: only which card a result sits on |
| 6 | **Person's checks as one checklist per kind of check** (labels and listings, installation, finishes, signs and lighting, firestopping, hardware) | 0 | 44 section cards and 49 decisions → about 8 groups | small to medium | none |

Fix 1 is the big one: more results than everything else together. It needs the add-in (C#) for its questions, so it isn't the one built here. Fix 2 settles the most per hour but only on this test model. Fix 5 is the best fix that is safe and Python only, so it is the one built now.

### Fix 5, built

The apartment's ten doors are one door type, and that type gives no Fire Rating. Each door's results asked "Fix the model so the door fire rating can be measured" on a card of its own: eight cards for one job (set one parameter on one type). The same happened to the door swings (ten cards), the apartments' intervening rooms (four cards per measure) and the stair rooms' walls. The ask's key now leaves the part's own name out of the reason (`panel_data.same_fix`), so the same reason on several doors or rooms is one card naming them all; each result keeps its own words, and the cause keeps its own key. No status, word or count of results changes: on (a) and (b), the answers before and after differ only in the asks' keys (and the new `ask_key` field on those causes).

| | Items before | Items after | "Fix the model" before | after |
|---|---|---|---|---|
| (a) as the pane shows it | 260 | 210 | 101 | 51 |
| (b) Setup answered | 209 | 165 | 96 | 52 |

## How this was worked out

The checker's own answer was made for (a), (b) and (c) with `design_checker.__main__.answer` on the request (b and c add the facts above to `facts` and `interior.building`, as the add-in's Setup sends them), on a worktree of main at `e80a62c7c` with every state law published (`rule_format.published.ensure`). Every result in review was read with its asks: a question is an ask whose field starts `facts.` or `building.`, as the pane's `ResultViews.KindOf` reads it, and the pane's three counts were reproduced exactly. Each result was classed by its first ask's kind and key, and each person's check by its section of the code: a where-provided feature where the section governs only a feature the building may not have (the sections' own scope words, as in the 2026-11-29 audit's class 4), a geometry gap where the model sent already gives the figure. The Setup table comes from 42 more runs of (b), each with one answer left blank. The scripts were one-off and aren't kept; each step above is one call of the checker and a count.
