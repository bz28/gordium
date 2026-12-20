# Permit sheets for a Building Code building (2026-12-02)

**Purpose:** why a building the Building Code governs (a restaurant, an apartment building) gets its own permit set (a short code analysis, a life-safety plan per story, an escape-window schedule only where people sleep) and why the Excel workbook drops a stand-in zone's City form.\
**For:** whoever changes `packages/permit_sheets/` or `packages/excel_export/`; the architects, for what the sheets show and what they leave to the workbook.\
**Kept current by:** the PR that changes what a building's sheets print, or when the workbook writes its zoning worksheet.

## The problem

The Europa walkthrough (a restaurant, 365 Connecticut, 2026-12-02) printed the permit sheets designed for houses:
- **G-001 to G-135:** 135 code-analysis sheets, about two rows a sheet, because each row's "why" was printed whole.
- **LS-101:** "Exit door: not read" although three doors were marked exits. It looked for a house's exit door part, not the Building Code's (`means_of_egress_door`). It drew only rooms given in the house format, and its notes ran past the frame.
- **A-601 to A-603:** escape-window schedules for a restaurant with no sleeping room.
- **"Exits per story":** its Required column printed the rule's formula.
- **The workbook** carried Ithaca's zoning worksheet for a building whose zone was only a stand-in.

## What Gordium does now

Where the check says the Building Code governs (`which_code`), the set is laid out as an examiner reads a commercial set. A house's set is unchanged: its goldens are byte for byte the same.

| Sheet | What it shows |
|---|---|
| **G-001 (to G-003)** | **A** project data: codes and why, work, occupancy groups, construction type, sprinklers, stories, gross area per story. **B** occupant load by room: area, Table 1004.5 function, factor, load. **C** exits by story: exits, travel distance, common path, exit door widths, each with the check's result. **D** fails and needs review by chapter: a line for each failing rule, one line per section needing review (count, parts, a one-line reason, workbook lines), and the sections a person checks, listed. |
| **LS-101…** | One sheet per story: each room with its occupant load, the exits the check read at their place in the plan, the most remote point and common path where the routes were measured, and a legend. Notes wrap inside the frame and carry onto a notes sheet when they run long. |
| **A-601** | Only where a Room is or may be a sleeping room, a stated group sleeps (R, I), the groups aren't stated, or a story has dwelling units. Otherwise G-001 says why it isn't in the set. The escape-opening rows stay in its summary. |

**Every figure is the check's.** Each figure is one Gordium measured, a fact the architect stated, a row of the check, or the occupant-load record the check keeps for each room (`own_occupant_load`, #415). The sheets work nothing out but rounding, never toward compliance:
- **Occupant loads** in whole persons, rounded up (90.2 → 91). Where the check gives two readings, the higher is printed, with a footnote naming the lower and what would decide it. Where the check gives two readings, which applies isn't known, so the load is NEEDS REVIEW and says which the higher is: an apartment of 690 sq ft (residential, 200 gross) prints "99 at 1 per 7 sq ft: NEEDS REVIEW", 1004.5.1's increased load, which the building doesn't rule out, with Table 1004.5's 4 in its footnote. A follow-up asks the increase once in Project details (pre-filled No, stated when saved), so a design that takes none prints one reading.
- **A room's own load only.** Where the routes aren't measured, the check keeps a room's own load but not its load as a space: anyone whose way out passes through it would add to it (1004.2). That load is printed "91 own: NEEDS REVIEW", and on the plan "OL 91 own ?".
- **A route's figure on the plan is the figure alone, marked "(measured)".** Its result and the rule that decides it are in the side list. On the four-unit, the common path of 32'-6 1/2" is under Table 1006.2.1's 125 ft, but the rows fail because a one-exit R-2 space needs sprinklers. A fail-coloured tag beside the length would read as the length failing.
- **A story's total** is never less than its rooms' rounded-up sum or the check's own figure. Where the rooms' sum is the larger, the total is called theirs, with the check's own figure beside it. With a room not worked out it is "at least N: NEEDS REVIEW".
- **A limit** is printed beside a measured figure only where the rule is that one comparison, worked out from the rule's formula with the row's values. A limit inside an "or" isn't the part's limit (Table 1006.2.1's 125 ft beside "two exits"), and printing it would read as the reason for a result it isn't. Nothing measured: no limit.
- **The whole "why"** stays in `code_analysis.csv` and `permit_sheets.xlsx`. Each summary line gives its line numbers there.

**The workbook** (`excel_export.zoning_left_out`) writes the City's zoning worksheet only for the place's own zone. A check whose zoning wasn't checked (an address with no zoning rulebook, or zoning left out in Project details: its zoning section's state is `not_checked`), or one with no zoning section, gets none, and Codes summary says why. (The stand-in lot fact `zone_stand_in` it first had is gone: [2026-12-07](2026-12-07_address_decides_codes.md).)

## How we know

- `packages/permit_sheets/tests/test_building_sheets.py` pins each rule above, on two goldens:
  - the four-unit apartment, its routes measured;
  - Europa as read at the walkthrough's round 6 (`test_data/permit_models/365_connecticut/revit_request_round_6.json`).
- The seven house goldens are unchanged.
- `packages/excel_export/tests/test_zoning_left_out.py` pins the workbook rule.

## Not done here

- **Zoning for a place with no zoning rulebook.** Done on 2026-12-07: the address decides the codes, and a Buffalo project runs the state law alone with zoning "not checked" ([2026-12-07](2026-12-07_address_decides_codes.md)).
- **Construction type** is the architect's statement (`Gordium: Construction type`, 2026-12-15: B2 of the Chapters 5 and 6 plan): G-001 says "Type VB (stated)", or "not stated (Project details: Construction type)", needs review, where it is blank or none of 602's types.
- **Required egress capacity** (1005.3: inches per occupant) is a person's check. The sheet prints each exit door's measured clear width beside it, never a sum.
- **Route lines:** the routes give the most remote point and its distance, not the path, so no path is drawn.
