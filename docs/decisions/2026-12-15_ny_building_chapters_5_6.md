# New York's Building Code Chapters 5 and 6, height, area and construction type: the plan (2026-12-15)

**Purpose:** how Gordium brings in Chapters 5 (general building heights and areas) and 6 (types of construction) of the 2025 Building Code of New York State, the construction type fact they turn on, which parts become rules, and the order of the PRs.\
**For:** engineers extending `new_york_state_building/`; Ben (scope, order); reviewers of each part's PR.\
**Kept current by:** the engineer who drafts a part, in that same branch (the part's status line below).

Follows [Chapter 10's plan](2026-11-23_ny_building_egress_all_occupancies.md), [Chapter 7's](2026-11-26_ny_building_chapter_7.md), [Chapter 9's](2026-11-27_ny_building_chapter_9.md) and [Chapter 8's](2026-11-29_ny_building_chapter_8.md). Until now Gordium read only 508.2 of Chapter 5 (accessory occupancies) and none of Chapter 6. Chapter 5 caps how tall (504.3, in feet above grade plane), how many stories (504.4) and how big (506.2, per story) a building may be, by its occupancy group, its **type of construction** and its sprinkler system. Chapter 6 says what each type is (602: IA and IB, IIA and IIB, IIIA and IIIB, IV-A, IV-B, IV-C and IV-HT, VA and VB) and the fire-resistance rating each building element needs in each type (Table 601). The 2025 code prints no Table 602: exterior walls' ratings by fire separation distance are Table 705.5 (602.1), brought in with Chapter 7 part e1. The type of construction is a fact many Chapter 7 rules already name and leave to a person (Tobias, 2026-11-23: with the occupancy, the fact everything hangs on).

The plan Ben approved (2026-12-15, Blob page "Gordium plan: fewer questions + construction type"): Stack B, Chapter 5 before Chapter 6.

## Decisions

1. **Bring in both chapters whole.** Sections 501 to 510 and 601 to 603 with their eight tables (504.3, 504.4, 506.2, 506.3.3, 506.3.3.1, 508.4, 509.1, 601), every piece labeled, every number read a second time from the page images, the coverage report showing every line. Whole, not only what B3 and B4 check: a section left out could never be checked, and the type of construction runs through all of them (503.1's limits, 507's unlimited areas, 508's mixed occupancies, 510's special provisions). 508.2, brought in alone on 2026-11-21, is now part of Section 508 whole; its labels and rules don't change.
2. **Labels first, rules after (B1).** B1 adds no rule and no fact. Every piece labeled rule or flag that no rule checks yet is listed by the coverage report as not checked yet, and a Building Code check names those sections on its one "not checked yet" line (needs review), never a pass. B3 and B4 replace that line's Chapter 5 and 6 sections with rules and flags.
3. **The construction type is a stated fact, optional (B2).** `building.construction_type`, one of IA, IB, IIA, IIB, IIIA, IIIB, IV-A, IV-B, IV-C, IV-HT, VA, VB as 602 and Table 601 name them (202 CONSTRUCTION TYPES points to 602). Never guessed from the model. Blank holds back only the rules that read it (needs review, naming the fact); it never blocks a check.
4. **Height and area by the Building Code's own definitions (B3).** HEIGHT, BUILDING (202: grade plane to the average height of the highest roof surface), GRADE PLANE, STORY ABOVE GRADE PLANE and AREA, BUILDING, never Ithaca zoning's height. Any new measurement is engineer-written in `model_measurement`, tested on real models. The frontage increase (506.3) is needs review until the open perimeter is measured.
5. **Ratings from the model, never assumed (B4).** Table 601's hours per element and type; a reader takes each Revit wall and floor type's Fire Rating. No rating in Revit is needs review, never a pass.
6. **Chapter 7 reads the fact (B5).** Chapter 7 rules that turn on the type read `construction_type`.

## Status

- **B1 (labels):** drafted 2026-12-15. 188 pieces: 167 of Chapters 5 and 6 and 21 definitions their italics name (CONSTRUCTION TYPES, MASS TIMBER, CROSS-LAMINATED TIMBER and others). Every number read a second time from the page images. Table 601's title now cut from its undotted number (`document_extraction/icc_sections.py` ICC_TABLE_TITLE).
- B2 to B5: not started.
