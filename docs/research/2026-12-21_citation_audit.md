# Citation audit (2026-12-21)

**Purpose:** the citation audit: every rule's quote checked word for word against the law books, 714 rules read for meaning, and what was found.\
**For:** anyone checking that a rule cites and does what the law says; architects.\
**Kept current by:** nobody: a dated record kept as written; a new audit gets its own report.

The question: does every rule Gordium checks cite the right law, word for word, and does its formula do what the
quoted law says? Read-only audit of main at a0673868e. Fixes: Linear GOD-153 (one sub-issue per PR).

## 1. Mechanical: every quote, every rulebook

- The five law books kept outside the repo were downloaded from the urls in each `sources.yaml` (archive.org); every
  sha256 matched. Their text was rebuilt with `python -m document_extraction`, and `--check` matched the committed
  sections files byte for byte.
- With every book present, `python -m rule_format` checked each quote at its cited page and lines (no quote skipped):
  54 files, 0 problems. That covers all 1,928 rulebook entries (781 rules, 1,147 flags) in `5_zoning_rules` and
  `5_building_code_rules`, about 6,500 sources.
- Added check (not in the validator): the section the title names is the section the quote sits in (by
  `2_extracted_text/*.sections.jsonl` line ranges). No mismatches; 7 quotes run on across a section's subsections,
  as cited.

## 2. Meaning: read against the law around each quote

714 rules that can pass or fail: Building Code Chapter 10 (79), the Residential Code (97), every Ithaca zoning rule
(464, all 21 districts, each district's numbers against its own chart column and footnotes) and 50 sampled from the
rest (seed 20261221: 37 from Chapter 5's tables, checked cell by cell by row and column; Maine; Chapters 6, 7, 9; the
Existing Building Code). Each rule's number, comparison, unit, scope and exceptions were read against the whole
section in the book.

| Tier | Meaning | Found |
|---|---|---|
| P0 | could pass a design the law fails | 3, all Residential Code |
| P1 | wrong citation, result right | 0 |
| P1 too strict | fails a design the law allows | 4 candidates (to verify before fixing) |
| P2 | wording | 2 |

P0 (fixed in GOD-154):

1. `general.r318_3_exterior_door_landing_each_side`, `general.r318_3_2_other_exterior_door_floor_elevation`: R318.3.2's
   exception ("where a stairway of not more than two risers is located on the exterior side of the door") was met by
   0 risers, so a door with no landing and no stairway passed. The exception now needs at least one riser.
2. `general.r318_7_6_garage_top_landing_drop`: exception 2's 8 1/4 in limit applied only where the landing is beyond
   the door, so the garage stair's own top landing, on the garage side, was never limited. It now applies at every
   enclosed-garage stair.
3. `general.r318_7_2_stair_headroom` measures the flight only; R318.7.2 sets the headroom over landings too, and
   nothing checked them. New flag `general.r318_7_2_landing_headroom` sends them to a person until landings are
   measured (the Building Code's 1011.6 landings flag does the same).

Too-strict candidates (GOD-155 to GOD-157, verified before building): R318.7 and bulkhead exemptions missing on 8
house stair rules; R319.1 exception 3 (sprinklered basement bedrooms); R318.7.2 exception 1 (floor-opening
projection); BCNYS 1020.5's dead-end limit where only one exit is required; Ithaca R-2c attached units with no
unattached side. Wording (GOD-158): `general.r320_2_handrail_height_34_38`'s stale ramp question;
`general.bc_1006_2_2_6_r3_r4_nfpa_13d`'s 13D reading not recorded as Gordium's reading.

Everything else read matched the law, including exceptions that loosen a limit going to review rather than pass.
