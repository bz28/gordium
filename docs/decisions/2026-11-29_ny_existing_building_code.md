# New York's Existing Building Code: the plan for egress in renovations and changes of use (2026-11-29)

**Purpose:** how Gordium brings in the 2025 Existing Building Code of New York State (EBCNYS) for egress: where the book comes from, which of its sections bear on the means of egress, how they meet the Building Code rules Gordium already has, the facts they need that a model can't show, and the order of small PRs. A plan only: no rules until it is confirmed.\
**For:** Ben and the coordinator (scope, order, the readings of two misprints); engineers drafting each part.\
**Kept current by:** the engineer who drafts a part, in that same branch (the part's status line below).

Follows [the Building Code's plan](2026-11-21_ny_building_code.md), [which New York code governs](2026-11-22_which_ny_code.md) and the chapter plans (4, 7, 8, 9, 10). Today Gordium checks every building as new construction under the Building Code of New York State (BCNYS) or the Residential Code (RCNYS). Most projects in Ithaca are work on existing buildings: renovations, changes of use, additions. For those the law is a different book, and its egress rules partly replace Chapter 10's.

## The source

- **The book:** *2025 Existing Building Code of New York State* (publication date July 2025, ISBN 978-1-967590-95-7, the PDF download), derived from the 2024 International Existing Building Code. 309 pages.
- **The copy:** posted by Public.Resource.Org to the Internet Archive on 2026-02-02 as item `gov.ny.existing.2025` (https://archive.org/details/gov.ny.existing.2025; downloaded 2026-11-29 from https://archive.org/download/gov.ny.existing.2025/gov.ny.existing.2025.pdf). Like the BCNYS copy, it is ICC's own digital PDF with real text (not a scan), stamped with the same per-copy number, 102102166.
  - SHA-256 `92b60daa729e00d8247b46f117a7cff1a728c96c759daaa45752467e334593ad`.
  - The archive's SHA-1 for the file, `b8b170f2c2bc1992385c3fba709f0450f972abfb`, matches the download.
  - Approved source type: Public.Resource.Org copies, Ben 2026-11-21.
- **It is the law:** 19 NYCRR Part 1227 incorporates it.
  - Section 1219.2(a)(2): "The 2025 EBCNYS is incorporated by reference in Part 1227 of this Title".
  - Section 1227.2(a): "the repair, alteration, change of occupancy, addition to, and relocation of existing buildings shall comply with the requirements of the 2025 EBCNYS".
  - Both are from DOS's Uniform Code rule text, https://dos.ny.gov/rule-text-uniform-code, read 2026-11-29.
  - In force since 2025-12-31, the same date and transition as the BCNYS (https://dos.ny.gov/notice-adoption, read 2026-11-29).
- **Kept outside the repo:** the book is copyrighted, as the BCNYS is. It sits in the code cache at `<cache>/92b60daa…/gov.ny.existing.2025.pdf`, with the extractor's text of every page beside it (`gov.ny.existing.2025.text_493a8d8d2e52e29e.jsonl`, 16,917 lines, the same `icc` reader as the BCNYS). The repo will keep only short quotes, as for the other books.
- **Why no law folder yet:** a law folder (`regulations/jurisdictions/new_york/new_york_state_existing_building/`) needs a `state.yaml`; without one, the registry reads the folder as a place. Every piece its `sources.yaml` brings in must then be labeled and read a second time before validation passes. So the folder, with its `sources.yaml` entry and fingerprint, comes with part a below, together with its first brought-in pieces.

## Where the book applies

- **Every existing building the Uniform Code covers**, for repair, alteration, change of occupancy, addition and relocation (101.2, 101.4).
- **Houses:** 101.2 exception 1 sends detached one- and two-family dwellings, townhouses, bed and breakfast dwellings and the like, three stories or fewer, to "this code or the Residential Code of New York State". Part 1227.2(d)(1) sends the RCNYS's buildings to the RCNYS. The first parts are for buildings the BCNYS governs (`code_scope`'s `building_code` scope).
- **A building legally occupied** on the date of adoption may continue without change (101.4.2). The book applies only when work is done or the use changes.
- **Not New York City.** New York City keeps its own construction codes; the Uniform Code (so the BCNYS, the RCNYS and this book) doesn't govern construction there.
  - The statute: Executive Law Section 383(1)(c). "In cities with a population of over one million", "the existing building and fire prevention codes shall continue in full force and effect", unless the Code Council, "after analysis and consultation with the building and fire officials of such cities, shall determine" "that said local code provisions are less stringent than the uniform code" (https://www.nysenate.gov/legislation/laws/EXC/383, read 2026-11-29).
  - 19 NYCRR's own application sections (Parts 1219, 1227 and 1203, read 2026-11-29) name no exemption; the statute is the source. New York City is the only such city.
  - An NYC renovation is checked under the NYC Existing Building Code, a separate source, if ever.

## How the book works: three methods, chosen by the applicant

301.3: an alteration, addition or change of occupancy complies with **one** of three methods, "as selected by the applicant", never combined:

1. **Prescriptive** (Chapter 5).
   - An alteration complies with the BCNYS for new construction, and leaves the building "not less complying" than before (503.1).
   - An addition complies with the BCNYS and may not create or extend a nonconformity (502.1, 502.1.2).
   - A change of occupancy makes the building comply with the BCNYS for the new use (506.1).
   - Egress exceptions: existing stairways whose pitch can't be reduced (503.1 exception 1, 506.3), handrail extensions (503.1 exception 2), fire escapes (504), and escape windows in a change of occupancy at 4 square feet, 22 by 20 inches (506.4).
2. **Work area** (Chapters 6 to 12). The work is classified by what is done and how much of the building it covers (Chapter 6):
   - **Level 1** (replacing or covering materials, Chapter 7): egress "maintains the level of protection" (704.1). Casework keeps the egress path (704.2); classroom locks per BCNYS 1010.2.7 (704.3).
   - **Level 2** (doors or windows added or removed, systems reconfigured; a work area of 50 percent of the building area or less, Chapter 8). 804 holds the means of egress, but only in work areas whose exits or corridors are shared by more than one tenant (804.1). It is waived where the egress meets NFPA 101 or the code the building was built under (804.2's exceptions). Its rules:
     - the number of exits per the BCNYS, with New York's own single-exit buildings and their two tables (804.5.1.1);
     - fire escapes (804.5.1.2), mezzanines (804.5.2) and a Group A main entrance (804.5.3);
     - two egress doorways where a room's occupant load is over 50, or its travel distance to an exit over 75 feet (804.6.1.1); door swing at 50 occupants (804.6.2); closers and panic hardware (804.6.3, 804.6.4);
     - corridor doors and transoms (804.7);
     - dead-end corridors of 35 feet, 30 in Group I-2, 50 or 70 with an alarm or sprinklers (804.8);
     - lighting, exit signs, handrails and guards (804.9 to 804.14).
     - The 802.4 interior finish in exits and corridors goes to the BCNYS, which is Chapter 8 (PR #295).
     - Several of these apply "throughout the floor" where the work area is over half of that floor.
   - **Level 3** (a work area over 50 percent of the building area, Chapter 9): 802 to 805 apply in every work area, whoever shares its exits (901.2). Lighting and exit signs run from the highest work area floor down to the exit discharge (905.2, 905.3).
   - **Change of occupancy** (Chapter 10). The egress rules turn on Table 1011.5's hazard categories (1 for H, the highest, down to 5 for F-2, S-2 and U):
     - a change to a higher hazard meets the BCNYS's Chapter 10, with five exceptions for existing stairways and corridors (1011.5.1);
     - a change to an equal or lower hazard keeps existing egress elements to Section 905's level, and new ones meet Chapter 10 (1011.5.2);
     - egress capacity always meets the new occupant load (1011.5.3); handrails, guards and escape windows follow 1011.5.4 to 1011.5.6; stairway enclosures follow 1011.8.2.
   - **Additions** (Chapter 11): the addition is new construction; it may not create or extend a nonconformity in egress (1101.1, 1101.2).
   - **Historic buildings** (Chapter 12): egress relaxations at the code official's judgment (1203.3, 1204.6, 1204.7); smoke-tight stairway enclosures in buildings of three stories or fewer (1203.6); existing finishes and grand stairways accepted (1203.5, 1203.9).
3. **Performance** (Chapter 13): a scored evaluation (Section 1305; its means of egress parameters in Table 1305.2.11 and beyond), done by a design professional for the code official.

For every method: repairs keep the level of protection (404.1); 302 (dangerous conditions; the other codes, the Fire Code's Chapter 11 among them, 101.2.2); 306 (accessibility, its egress parts); 1508 (egress during construction).

## How it meets the Building Code rules Gordium has

- **Where the book sends to the BCNYS, Gordium's existing rules apply as they stand.** These are the prescriptive method, an addition, a change of occupancy to a higher hazard, newly built means of egress in any method, and 804.5.1's number of exits. They apply to the new or altered part of the building, not the existing remainder (502.1, 1101.1).
- **The work area method has its own limits, and some are stricter than the BCNYS's.** 804.6.1.1 needs two doorways where travel to an exit exceeds 75 feet; the BCNYS's Table 1006.2.1 lets a sprinklered Group B room with one door have a 100-foot common path. So a BCNYS pass can't be carried over to an existing building whose method isn't known: that would be a false pass. And a BCNYS fail isn't the law's answer under a method that relaxes it.
- **So the rule, never a false pass, is:**
  - With the project stated as work on an existing building, a BCNYS rule's answer holds only for an element the stated method sends to the BCNYS.
  - Every other element needs review until the method, the level and the work area are known, and then gets the EBCNYS's own rule.
  - With the method not stated, nothing passes on the BCNYS's limits alone.
- **"Not less complying than before"** (503.1, 506.1, 1101.2) compares the building before and after. Gordium sees one state, unless the model holds both (below). These are flags until it does.
- **Chapter 8 (PR #295) and the other chapters** are reached through 802.4, 1011.3, 803 and the like. No new finish rules are needed; the existing flags apply to the work area's exits and corridors.

## Facts a model can't show (and one it can)

- **Is this work on an existing building**, and which work: repair, alteration, change of occupancy, addition, relocation. Stated, on Project Information (a new fact).
- **The compliance method** (prescriptive, work area, performance): the applicant's choice (301.3). Stated.
- **The work area** (Chapter 2: "all reconfigured spaces as indicated on the construction documents"). Revit's phases can show it: walls, doors and rooms made or demolished in the new phase, against those existing.
  - **Derive before asking:** where the model uses phases, Gordium reads new versus existing elements. It proposes the work area as the rooms reconfigured by new or demolished walls and doors, and asks the architect to confirm it, since the law's work area is what the documents say.
  - Without phases, a room mark (`Gordium: Work area`).
- **The building area and each floor's area**, for the 50 percent tests (603.1, 604.1, the "throughout the floor" sections). Measured where the model holds every floor (as the story facts do now); else stated.
- **The alteration level:** from the work area and building area (Levels 2 and 3), and whether doors or windows are added or removed (phases again). Level 1 against Level 2 can't always be told from geometry, so it is stated where unclear.
- **Exits or corridors shared by more than one tenant** (804.1): tenant boundaries aren't in the model. Stated per corridor.
- **The previous occupancy**, for a change of occupancy (Table 1011.5's categories from the old and new groups). Stated.
- **Existing systems the relaxations turn on:** a fire alarm system (804.8's 50 feet), the sprinkler system (already stated), historic status (Chapter 12), existing fire escapes (504, 804.5.1.2). Stated.
- **The code the building was built under, and the code official's approvals** (804.2 exception 2, 1203.3, 1011.5.1 exception 2): judgments, never facts. Flags.

## Parts, in order (small PRs, each its own review loop)

- **a. The law folder and the frame.**
  - The folder: `new_york_state_existing_building/` with `state.yaml`, `sources.yaml` (the fingerprint above) and README.
  - Brought in, labeled and read a second time: 101.2 to 101.4, 301 and 302, Chapter 6 (601 to 607), and the definitions they use (work area, alteration, change of occupancy, addition, existing building, and so on).
  - No rules. It also drafts the new facts' records: project type, method, work area, previous occupancy.
- **b. New or existing, and what the BCNYS's answers mean in an existing building** (straight after a: it closes a live gap, since today a renovation gets the BCNYS's answers as if it were new construction).
  - **One Setup question, asked of every project:** "New building, or work on an existing building (alteration, change of use, addition)?" (Project Information, and the Setup form).
    - **New:** today's answers stand.
    - **Existing:** a BCNYS answer, pass or fail, stands only for an element the stated method sends to the BCNYS (above). Otherwise it needs review until the method, level and work area are stated, then the EBCNYS's own rule answers.
    - **Unanswered:** most projects will leave it blank at first, so every new-building check mustn't flood with review rows. Proposed:
      - one headline card asks the question;
      - fails stand, the card saying existing-building work may relax some (a fail is never a false pass);
      - passes stand except on the rows whose subject the EBCNYS can make stricter than the BCNYS, which need review. Those are 804's and 1011's subjects: a space's or room's number of doorways (804.6.1.1 against Table 1006.2.1), a story's number of exits (804.5.1.1 against Tables 1006.3.3 and 1006.3.4), corridor doors and openings (804.7), and the like.
      - Part b derives that row list by walking every BCNYS rule against 804, 905 and 1011, pins it with a test, and puts it through the review loop (two skeptics: it decides where a pass may stand).
  - The decider (`code_scope`) sends existing-building work in a building the BCNYS covers to the EBCNYS.
  - Table 1011.5's hazard categories become a rule over the stated old and new groups.
  - The four-unit apartment is worked by hand as each answer (new, existing, unanswered).
- **c. Work area, Levels 1 and 2:** 704, 802.4 and 804.
  - Rules where the model measures: 804.6.1.1's two doorways, 804.6.2's door swing, 804.8's dead ends and 804.5.1.1's single-exit items 1, 3 and 7.
  - Flags otherwise, including Tables 804.5.1.1(1) and (2).
  - Possibly split: c1 for 804.5 and 804.6, c2 for 804.7 to 804.14.
- **d. Level 3 and change of occupancy:** 901.2, 905, 1001, 1005 and 1011.3 to 1011.8.2.
- **e. The prescriptive method (Chapter 5) and additions (Chapter 11):** mostly pointers to the existing BCNYS rules, applied to the new or altered part, and flags for "not less complying".
- **f. Repairs (404), historic buildings (Chapter 12), relocated buildings (Chapter 14), construction safeguards (1508).** Flags.
- **g. Performance method (Chapter 13).** Deferred: a whole-building scoring done by a design professional. Until then one flag says the method's evaluation is a person's check.
- **Revit facts, alongside.** The new Project Information fields, and reading phases for new versus existing elements (a C# reading PR, tested on a phased sample model before any rule reads it).

## Misprinted cross-references: Gordium's readings

Each is recorded as Gordium's reading with its evidence (CLAUDE.md, "Resolve before asking"), shown to the architect as a reading. Each becomes a question only if a later reading leaves it unclear.

1. **1011.5.5 sends existing guards to "Section 804.12"; Gordium reads 804.14.**
   - In this book, 804.12 is "Escalators" and 804.14 is "Guards". Its parts, 804.14.1 and 804.14.2, are the minimum requirement and design that 1011.5.4's handrails mirror in 804.13.
   - The book's own index lists guards under "804.12, 804.12.1, 804.12.2", the numbering before New York inserted 804.11 "Stairways" and 804.12 "Escalators". So 1011.5.5 kept the old number, as the index did.
2. **804.5.1.1 items 2, 5 and 6 cite "Table 804.3.1.1(1)" and "(2)"; Gordium reads Tables 804.5.1.1(1) and (2).**
   - No Table 804.3.1.1 is printed anywhere in the book. The two [NY] tables printed right after 804.5.1.1 are titled for exactly those items' groups: "GROUP B, S-2 OR M LOCATED ON THE LEVEL OF EXIT DISCHARGE SINGLE EXIT BUILDING" (items 2 and 5) and "GROUP R-2 OR R-3 SINGLE EXIT BUILDING" (item 6).
   - The book's index carries the same older numbering (804.4.1.1 and 804.4.1.2.x under "Stairway"), so the references weren't renumbered.

## Later

- **Houses:** 101.2 exception 1 lets a house's work follow "this code or the Residential Code", and Part 1227.2(d)(1) sends the RCNYS's buildings to the RCNYS. The RCNYS's own existing-building provisions for houses come in a later plan (coordinator, 2026-11-29).

## Status

Plan written 2026-11-29 and approved by the coordinator the same day: part a first, then part b.
