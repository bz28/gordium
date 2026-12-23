# New York's Building Code Chapters 11 and 12, accessibility and interior environment: the plan (2026-12-22)

**Purpose:** how Gordium brings in Chapter 11 (accessibility) and Chapter 12 (interior environment) of the 2025 Building Code of New York State: which sites, entrances, parking spaces, rooms and units must be usable by people with disabilities, and what a room must have for air, heat, light, quiet and size.\
**For:** engineers extending `new_york_state_building/`; Ben (scope); reviewers of the PR.\
**Kept current by:** the engineer who drafts these chapters' rules, in that branch (the status line below).

Follows [Chapter 3's plan](2026-12-22_ny_building_chapter_3.md) step for step (labels first, rules after), and is stacked on its branch. Rules Gordium already has lean on both chapters: every accessible means of egress flag (1009) says which spaces must be accessible is Chapter 11's, and 1003.2's exceptions send sloped ceilings to 1208.2. Until now both answers were "not brought in". Luke asked for the two together on 2026-12-22 (Linear GOD-171).

## Decisions

1. **Bring in both chapters whole.** Sections 1101 to 1112 with nine tables (1105.1.1, 1106.2(1), 1106.2(2), 1108.6.1.1, 1109.2.2.1, 1109.2.7.1, 1109.3, 1110.16.1, 1111.4.9.1; PDF pp.362-382) and Sections 1201 to 1211 with Table 1202.3 (PDF pp.384-390; New York reserves 1207), every piece labeled, every number read a second time from the page images, the coverage report showing every line.
2. **Labels first, rules after.** This PR adds no rule and no fact. Every piece labeled rule or flag is listed by the coverage report as not checked yet, and a Building Code check names those sections on its "not checked yet" line (needs review), never a pass.
3. **A count, a share or a dimension is a rule; a route, a sign or a standard is a flag.** Most of both chapters is a number code can hold a fact against: how many spaces, entrances or units must be accessible, how wide a yard or high a ceiling must be. Those are labeled rule, as Chapter 29's fixture counts are on its own branch (PR 581, not merged when this was written). So is a section that sends to its own parts for the numbers ("shall comply with Sections 1107.2.1 through 1107.2.3"), and an exemption with a measurable limit (1103.2.8: a raised area for religious ceremonies under 300 square feet, 7 inches or more above or below the floor). What needs a person's judgment (whether a route is accessible, what a sign says, whether a change in level is essential) is a flag. Five scope sentences are references: 1101.1, 1103.2, 1103.2.1, 1201.1 and 1206.1.
4. **ICC A117.1 is not brought in.** Chapter 11 says how many and where; ICC A117.1, a separate standard Gordium doesn't hold, says how each accessible thing is built (clearances, reach, grab bars). How Gordium will read it is Ben's decision, open since 2026-11-26. A piece that is only a pointer into it is a flag; a piece with a count of its own is a rule for the count, and its label says the design is a person's check.
5. **Two new topics** in `document_extraction_guide/vocabulary.yaml`: `accessibility` (Chapter 11) and `interior_environment` (Chapter 12). Section 202's entries keep `definitions`.
6. **What existing rules said of these chapters is put right.** Chapter 10's rule notes, one label and the folder's README said Chapter 11's sections or 1208.2 "aren't brought in"; they now say brought in, not checked yet. No rule's law, formula or result changed.

## Status

- **Brought in:** 2026-12-22. 367 pieces: 329 sections, 10 tables, and 28 definitions of terms they use, 23 printed in italics (SOFT CONTAINED PLAY EQUIPMENT STRUCTURE without its word "equipment") and 5 only in roman type or as a pointer, which Section 201.1 doesn't strictly give the defined meaning there (ASSISTIVE LISTENING SYSTEM; CLIMATE ZONE; DWELLING UNIT OR SLEEPING UNIT, MULTISTORY; ROOF VENTILATION; VAPOR RETARDER CLASS). The book grows from 1712 to 2079 pieces; no piece already brought in changed. The italic words Section 202 doesn't define are each named with why (`brought_in.italic_not_defined`).
- **Labels:** drafted 2026-12-22. Rule 220, flag 91, reference 33 (the five scope sentences and the 28 definitions), not for checking 23 (the section headings).

| | rule | flag | reference | not for checking |
|---|---|---|---|---|
| Chapter 11, sections | 164 | 77 | 3 | 12 |
| Chapter 11, tables | 9 | 0 | 0 | 0 |
| Chapter 12, sections | 46 | 14 | 2 | 11 |
| Chapter 12, table | 1 | 0 | 0 | 0 |
| Definitions (Section 202) | 0 | 0 | 28 | 0 |

- **Second reading:** every number of the 367 pieces read again from the page images by four helpers that never saw the extracted text (three for Chapter 11, one for Chapter 12 and the definitions), 1,097 numbers. All 367 pieces agree. A fifth helper, which saw only the transcribed text, marked what each number's sentence says of it (at least, at most, more than, less than, none). Where it differs from what the recorded words alone say, a flag says which is right. Some numbers the reader takes apart, and flags say so, so no rule uses them as read: "15 240 mm" as two numbers (1108.7.1.2, 1108.7.5), "one-tenth" as "one" (1204.2.1), "one and one-half" as two (1202.5.1.2), and 2.9 × 10⁻¹⁰ (VAPOR PERMEABLE).
- **Printed slips, kept as printed:** 1209.2's attic opening prints "20 inches by 30 inches (559 mm by 762 mm)", but 559 mm is 22 inches; 1110.16.1 prints "Table 1110.16.1for each"; 1107 says "electrical vehicle charging stations" where Section 202 defines ELECTRIC VEHICLE CHARGING STATION; 1202.3 prints "on top the attic floor". Quotes keep the book's words.

### To-dos for these chapters' rules (before any rule reads them)

- **Type each cell a rule uses from the page image, by row and column.** What the second reading proves is each table's numbers and their order, not that each sits in the right cell. Table 1108.6.1.1's last row wraps over two lines, so the extracted text mixes its three columns. Table 1105.1.1's occupant loads mean "greater than" only by their column's heading.
- **Settle 1209.2's attic opening:** 20 inches by its inches, 22 by its millimeters. Find the source (the ICC's errata, the State's interpretations) before a rule reads it. Until then an opening between 20 and 22 inches is never a pass.
- **Chapter 11's exceptions come first.** 1103.2's thirteen exemptions, 1104.4's stories that need no accessible route and 1108.7's reductions each free a building from a requirement stated elsewhere, so a rule on a count must show them before it fails a design.
- **"Shall not be required to exceed" caps the requirement, not the design** (grab bars in 1110.2.3.3.1 and 1110.2.3.3.2, storage spaces in 1109.3.1, checkout aisles in 1110.16.1): a longer bar, or more accessible spaces or aisles, still complies.
- **The facts these rules need** are mostly missing: the parking spaces and which are accessible and van spaces, which entrances are public, how many units of each type and class, seats and wheelchair spaces, the plumbing fixtures that are accessible, a room's openable and glazed area as Chapter 12 counts it, its heating, its sound rating. Room areas, ceiling heights and unit boundaries are already read for other rules.
- **Worth rules first:** 1208.1 to 1208.4 (room width, ceiling height, dwelling unit size, room area) and 1204.2 and 1202.5.1 (glazed and openable area as a share of floor area), which rest on what the model already draws; then 1106.2 with its tables and 1108.6 with Table 1108.6.1.1, once the counts are facts.
