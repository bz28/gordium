# New York's Existing Building Code: the plan for egress in renovations and changes of use (2026-11-29)

**Purpose:** how Gordium brings in the 2025 Existing Building Code of New York State (EBCNYS) for egress: where the book comes from, which of its sections bear on the means of egress, how they meet the Building Code rules Gordium already has, the facts they need that a model can't show, and the order of small PRs. A plan only: no rules until it is confirmed.\
**For:** Ben and the coordinator (scope, order, the readings of five misprints); engineers drafting each part.\
**Kept current by:** the engineer who drafts a part, in that same branch (the part's status line below).

Follows [the Building Code's plan](2026-11-21_ny_building_code.md), [which New York code governs](2026-11-22_which_ny_code.md) and the chapter plans (4, 7, 8, 9, 10). Today Gordium checks every building as new construction under the Building Code of New York State (BCNYS) or the Residential Code (RCNYS). Most projects in Ithaca are work on existing buildings: renovations, changes of use, additions. For those the law is a different book, and its egress rules partly replace Chapter 10's.

## Words used here

- **Brought in:** a section of the book copied into Gordium's records (its place in the book, a fingerprint of its words), labeled, and so covered by the coverage report.
- **Read a second time:** every number of a brought-in section read again from a picture of the page by a helper that never saw Gordium's copy of the text, then compared.
- **Flag:** a line in Gordium's answer that says "a person checks this", with the law's words; never a pass or a fail. **Rule:** a check Gordium decides from the model.
- **Row:** one line of Gordium's answer, one rule or flag. **Headline card:** the single box at the top of the answer.
- **The decider:** the code (`code_scope`) that says which book governs a building.
- **Derive before asking:** anything the model shows is measured; only what it can't show for certain is asked of the architect (Ben, 2026-11-25).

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
   - Egress exceptions: existing stairways whose pitch can't be reduced (503.1 exception 1, 506.3), handrail extensions (503.1 exception 2), fire escapes (504), replacement escape windows and bars over them (505.3, 505.4), and escape windows in a change of occupancy at 4 square feet, 22 by 20 inches (506.4).
   - Egress-related requirements of its own: smoke compartments, refuge areas, Group I-1 and ambulatory care conditions, classroom locks and two-way communication (503.14 to 503.20).
   - The method counts only "in buildings complying with the Fire Code of New York State" (301.3.1).
2. **Work area** (Chapters 6 to 12). The work is classified by what is done and how much of the building it covers (Chapter 6):
   - **Level 1** (replacing or covering materials, Chapter 7): egress "maintains the level of protection" (704.1). Casework keeps the egress path (704.2); classroom locks per BCNYS 1010.2.7 (704.3); replacement escape windows and bars over them (702.5, 702.6).
   - **Level 2** (doors or windows added or removed, systems reconfigured; a work area of 50 percent of the building area or less, Chapter 8). 804 holds the means of egress, but only in work areas whose exits or corridors are shared by more than one tenant (804.1). It is waived where the work area and the means of egress serving it meet NFPA 101, or where egress built to the code the building was built under is, in the code official's opinion, not "a distinct hazard to life" (804.2's exceptions). Its rules:
     - the number of exits per the BCNYS, and in addition New York's own single-exit buildings and their two tables (804.5.1.1), with travel limits of 50 or 75 feet that can be stricter than the BCNYS's;
     - fire escapes (804.5.1.2), mezzanines (804.5.2) and a Group A main entrance (804.5.3);
     - two egress doorways where a room's occupant load is over 50, or its travel distance to an exit over 75 feet (804.6.1.1); door swing at 50 occupants (804.6.2); closers and panic hardware (804.6.3, 804.6.4);
     - corridor doors and transoms (804.7);
     - dead-end corridors of 35 feet, 30 in Group I-2; an existing dead end, outside Groups A, I-2 and H, of 50 feet with a fire alarm system throughout or 70 feet with sprinklers throughout, and a further exception for existing, new or extended dead ends (804.8);
     - lighting, exit signs, handrails and guards (804.9 to 804.14).
     - New construction in a Level 2 job meets the BCNYS, but its dead ends meet 804.8 and its ceilings may be 7 feet (801.4); guards at floor edges such as balconies in every work area, whoever shares its exits (802.5); stairway enclosure (802.2.1, 802.2.3).
     - The 802.4 interior finish in exits and corridors goes to the BCNYS, which is Chapter 8 (PR #295).
     - Several of these apply "throughout the floor" where the work area is over half of that floor.
   - **Level 3** (a work area over 50 percent of the building area, Chapter 9): 802 to 805 apply in every work area, whoever shares its exits (901.2). Existing exit stairways are enclosed from the highest work area floor down to the exit discharge and all floors below (903.1). Lighting and exit signs run from the highest work area floor down to the exit discharge (905.2, 905.3), and a two-way communication system goes where BCNYS 1009.8 requires one (905.4).
   - **Change of occupancy** (Chapter 10). The egress rules turn on Table 1011.5's hazard categories (1 for H, the highest, down to 5 for F-2, S-2 and U):
     - a change to a higher hazard meets the BCNYS's Chapter 10, with eight exceptions: existing stairways, corridors, corridor openings and dead ends (1 to 6), escape windows (7), roof guards in Groups I-1 and I-2 (8) (1011.5.1);
     - a change to an equal or lower hazard keeps existing egress elements to Section 905's level, and new ones meet Chapter 10 (1011.5.2);
     - egress capacity always meets the new occupant load (1011.5.3); handrails, guards and escape windows follow 1011.5.4 to 1011.5.6; stairway enclosures follow 1011.8.2.
   - **Additions** (Chapter 11): the addition is new construction; it may not create or extend a nonconformity in egress (1101.1, 1101.2).
   - **Historic buildings** (Chapter 12): egress relaxations at the code official's judgment (1203.3, 1204.6, 1204.7); smoke-tight stairway enclosures in buildings of three stories or fewer (1203.6); existing finishes and grand stairways accepted (1203.5, 1203.9).
3. **Performance** (Chapter 13): a scored evaluation (Section 1305; its means of egress parameters in Table 1305.2.11 and beyond), done by a design professional for the code official.

A fourth path sits in 301.3's exception: with the code official's approval, an alteration that meets "the laws in existence at the time the building or the affected portion of the building was built" complies. Gordium can't know those laws or the approval: where it is stated, every egress row needs review.

For every method: repairs keep the level of protection (404.1); 302 (dangerous conditions; the other codes, the Fire Code's Chapter 11 among them, 101.2.2); 306 (accessibility, its egress parts); 1508 (egress during construction).

## How it meets the Building Code rules Gordium has

- **Where the book sends to the BCNYS, Gordium's existing rules apply as they stand.** These are the prescriptive method, an addition, a change of occupancy to a higher hazard, and newly built means of egress in any method (801.4).
  - An addition's rules apply to the addition, not the existing remainder (502.1, 1101.1).
  - A change of occupancy's apply to the changed area and the means of egress that serve it, existing stairways included (506.1's "that building is made to comply", 1011.5.1).
  - 804.5.1 sends a story's number of exits to the BCNYS, but "in addition" 804.5.1.1's single-exit items and their travel limits apply, so a one-exit story's BCNYS pass is not the EBCNYS's answer.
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
    - **Existing, as first proposed (superseded by "As built" below):** a BCNYS answer, pass or fail, stands only for an element the stated method sends to the BCNYS (above). Otherwise it needs review until the method, level and work area are stated, then the EBCNYS's own rule answers.
    - **As built (part b, review round 1):** both skeptics' findings changed the proposal below. A repair keeps "the level of protection provided for the means of egress" (404.1) and must not make the building "less complying than it was" (401.2), under every method (301.2), and an alteration keeps its existing safety (701.2, 703.1, 704.1). So for work on an existing building no Building Code pass stands alone, on any rule. Stated existing: every pass and fail needs review, with one line saying the EBCNYS governs. Unanswered (missing data, principle 4): every pass needs review, fails stand, one line asks. The Revit Setup asks the question of every project, so unanswered means "Check now anyway" or another host. Stated new: unchanged. The walk of the 90 rules (`new_york_state_existing_building/records/bcnys_rules_the_ebcnys_can_tighten.yaml`: 42 stricter, after skeptic 1 turned nine, main's marks line made 905.3.1 a rule and #298 added three fire ratings, the corridor doors' stricter by the single-exit Tables' 0.75-hour corridor openings, a skeptic confirming all three) still names the EBCNYS sections in each row's reason, and it is the base the later parts restore passes from, once a fact says what the work is.
    - **Unanswered, as first proposed (superseded):** most projects will leave it blank at first, so every new-building check mustn't flood with review rows. Proposed:
      - one headline card asks the question;
      - fails stand, the card saying existing-building work may relax some (a fail is never a false pass);
      - passes stand except on the rows whose subject the EBCNYS can make stricter than the BCNYS, which need review. Known so far:
        - a space's or room's number of doorways (804.6.1.1 against Table 1006.2.1) and a mezzanine's (804.5.2: travel to an exit over 75 feet, or 100 with sprinklers);
        - a story's number of exits (804.5.1.1 against Tables 1006.3.3 and 1006.3.4: a sprinklered R-2 story may have 125 feet under the BCNYS);
        - a Group A building's main entrance (804.5.3 starts at 300 occupants, BCNYS 1030.2 above 300);
        - corridor doors and openings (804.7);
        - a historic building's exits, where a sprinkler system "shall not be used to substitute for" the required number of exits (1203.2), so no sprinklered single-exit allowance holds.
      - Part b derives the full list by walking every BCNYS rule against Chapter 5, 802, 803, 804, 903, 905, 1011 and Chapter 12, pins it with a test, and puts it through the review loop (two skeptics: it decides where a pass may stand).
      - The Fire Code of New York State's Chapter 11 also binds work on existing buildings (101.2.2, 301.3.1) and isn't brought in: a flag for every existing-building check.
  - As first proposed (superseded): the decider (`code_scope`) sends existing-building work in a building the BCNYS covers to the EBCNYS. As built, what the work is never decides the book (`code_scope.NOT_FOR_DECIDING`): the BCNYS's law runs and the guard (`design_checker/existing_work.py`) turns its answers; the EBCNYS's own rules come with parts c to g.
  - Moved to a later part (the one bringing in Chapter 10, change of occupancy): Table 1011.5's hazard categories as a rule over the stated old and new groups.
  - The four-unit apartment checked as each answer (new, existing, unanswered): `packages/design_checker/tests/four_unit_apartment/test_four_unit_apartment_existing_work.py`, its hand-worked answers being the new building's.
- **c. Work area, Levels 1 and 2:** 704, 802.4 and 804 (as brought in by c1: 701, 703, 704, 801, 802.1, 802.2, 802.4, 802.5 and 804).
  - Rules where the model measures: 804.6.1.1's two doorways, 804.6.2's door swing, 804.8's dead ends and 804.5.1.1's single-exit items 1, 3 and 7. Item 3 also needs a one-hour exit enclosure and opening protection, which the model can't show: it passes only where the rating is stated, as Chapter 7's plan has it.
  - Flags otherwise, including Tables 804.5.1.1(1) and (2).
  - Split three ways (agreed with the coordinator, 2026-11-29): **c1** the text of 701, 703, 704, 801, 802.1, 802.2, 802.4, 802.5 and 804 with its labels and second reading, no rules and no check running it; **c2** the law's rulebook of flags, a place inheriting it, run only for work stated existing, and the facts it reads (the alteration level, 804.1's shared exits or corridors, each room in the work area, Revit's marks for them), the stated level checked against the work area's measured share of the building area where every floor is drawn; **c3** the four measured rules, two skeptics each. c2's gating walk (a skeptic, every method, level, change of occupancy and shared-exits answer against the whole book) left two notes for later parts: 804.8's rule takes Chapter 8's gate, not 804's (801.4 exception 3 sends a newly built space's dead ends to 804.8 at any Level 2, shared exits or not, and 1011.5.1 exception 6 in a change of occupancy); and 505.3 item 2 sends the prescriptive method's replacement windows to 1011.5.6, so that piece, when brought in, takes no work-area-method gate (settled by part d1's review: 1011.5.6 only relaxes the Building Code's escape-window sizes, which still show for a prescriptive change of occupancy, and the prescriptive method has its own copy, 506.4; so 1011.5.6's flag keeps Chapter 10's gate, and part e brings 505.3 and 506.4 in with flags of their own).
  - **804.8, after c3 (agreed with the coordinator, 2026-11-29):** a rule once a law could quote another's book ([cross-law citation](2026-11-29_cross_law_citation.md)). Exception 1 is read through the Building Code: 1020.5's exception 3 (under 2.5 times the least width: no limit) passes in any group, and since 1020.5 limits dead ends only where more than one exit is required, a fail stands only where the story surely needs two (its occupant load over 49, Table 1006.3.4(2)'s largest, in a stated group that table alone decides, its rooms shown not to exit directly outside) and only past every allowance the model can't rule out (over 70 feet; 35 in Groups A and H; 30 in I-2). Between, it needs review. Its occupant loads, like 804.6.1.1's, come from the Building Code's Table 1004.5: this law has none of its own.
  - **804.5.1.1, measured (agreed with the coordinator, 2026-11-30):** a story with a work area passes where every room on it (804.5.1 asks of the story, the Building Code's 1006.3 of all its spaces) reaches two separate and distinct exits, each room's reach worked out as the sleeping rooms' is for the Building Code's 1031.2 item 1 (by exit, through its own space and, where the building states no corridor is within a dwelling unit, the corridors; exit rooms joined or adjoining one exit), counted only where those exits are half the story's diagonal apart (1007.1.1 without sprinklers) and lead out on the story itself (on a story with no door to outside, whether its stairs reach the exit discharge isn't shown there). Then its single exit isn't relied on. Two is the Building Code's Table 1006.3.3 minimum for 1 to 500 occupants (804.5.1's own count by occupant load stays a person's check). Otherwise items 1 to 7 stay a person's check, as drafted; never a fail on a reach Gordium can't show.
- **d. Level 3 and change of occupancy:** 901.2, 903.1, 905, 1001, 1005 and 1011.3 to 1011.8.2. Split (the first real-world eval, PR #391: three of four permit models are changes of occupancy):
  - **d1, the text (2026-12-01):** Chapter 10 whole (1001 to 1011, Tables 1011.5 to 1011.7), 903.1 and 905, labeled and read a second time, each flag piece a flag gated on a change of occupancy (Chapter 9's: Level 3 or a change of occupancy). New York's Chapter 10 is not the IEBC's: 1011.4 is reserved, so Table 1011.5 is the means of egress table (the IEBC's 1011.4), and there is no 1011.1.1, so a change of occupancy classification doesn't by itself bring in Chapter 9 (its 1011.5.2 and 1011.5.1 exception 1 send to 905 and 903.1 only). 605.2 becomes a reference.
  - **d2, the lift:** a stated "previous occupancy groups" fact; Table 1011.5 as code tied to its quotes; and the guard (`existing_work.py`) lifted for the Building Code's Chapter 10 rows where Chapter 10 makes the Building Code the law. A change to a higher hazard (1011.5.1) holds the means of egress to the Building Code's Chapter 10, its eight exceptions relaxing existing stairways, corridor walls and openings, dead ends, escape windows and roof guards; an equal or lower hazard (1011.5.2) holds existing elements to 905 (so 804) and newly built ones to the Building Code. Each lift goes through two skeptics.
- **e. The prescriptive method (Chapter 5) and additions (Chapter 11):** mostly pointers to the existing BCNYS rules, applied to the new or altered part, flags for "not less complying", and 503.14 to 503.20, 504, 505.3 and 505.4.
- **f. Repairs (404), Level 1's 702.5 and 702.6, historic buildings (Chapter 12), relocated buildings (Chapter 14), construction safeguards (1508), what of 303 to 309 bears on egress (306's accessible means of egress, 307's smoke alarms), and the adopted appendices (A, E, F, Resource A) as flags (101.2.1).** Flags.
- **g. Performance method (Chapter 13).** Deferred: a whole-building scoring done by a design professional. Until then one flag says the method's evaluation is a person's check.
- **Revit facts, alongside.** The new Project Information fields, and reading phases for new versus existing elements (a C# reading PR, tested on a phased sample model before any rule reads it).

## Misprinted cross-references: Gordium's readings

Each is recorded as Gordium's reading with its evidence (CLAUDE.md, "Resolve before asking"), shown to the architect as a reading. Each becomes a question only if a later reading leaves it unclear. The evidence is what each section says; the book's index carries older numbers of its own and isn't relied on.

1. **1011.5.5 sends existing guards to "Section 804.12"; Gordium reads 804.14.** 804.12 is "Escalators". 804.14 "Guards" is the one section of 804 on the guards of stairways, landings and balconies, and its 804.14.1 and 804.14.2 pair with 804.13's handrails, which 1011.5.4 cites as 804.13 for the same stairways. 802.5 also says "Guards", but for floor edges such as balconies and loading docks in the work area, not a change of occupancy's stairways.
2. **804.5.1.1 items 2, 5 and 6 cite "Table 804.3.1.1(1)" and "(2)"; Gordium reads Tables 804.5.1.1(1) and (2).** No Table 804.3.1.1 is printed. The two [NY] tables printed right after 804.5.1.1 are titled for exactly those items' groups: "GROUP B, S-2 OR M LOCATED ON THE LEVEL OF EXIT DISCHARGE SINGLE EXIT BUILDING" (items 2 and 5; its columns run from 1 to 5 stories, covering item 5's three to five) and "GROUP R-2 OR R-3 SINGLE EXIT BUILDING" (item 6).
3. **804.6.4 cites "Section 1010.2.98" for panic hardware; Gordium reads BCNYS 1010.2.8** ("Panic and fire exit hardware"). The BCNYS has no 1010.2.98, and the page prints the 9 struck through (p.64, at high zoom; part c1's second reader saw it too): a deletion mark left in the print.
4. **804.13.2's exception cites "Section 1014.6" for full extension of handrails; Gordium reads BCNYS 1014.7** ("Handrail extensions"). 1014.6 is "Fittings"; 503.1 exception 2 cites the same subject correctly as 1014.7.
5. **503.19 cites "Section 1010.2.8" for classroom locks against intruders; Gordium reads BCNYS 1010.2.7** ("Locking arrangements in educational occupancies"), as 704.3 cites the same words.

## Later

- **Houses:** 101.2 exception 1 lets a house's work follow "this code or the Residential Code", and Part 1227.2(d)(1) sends the RCNYS's buildings to the RCNYS. The RCNYS's own existing-building provisions for houses come in a later plan (coordinator, 2026-11-29). Until then the house's own guard (2026-11-30, `existing_work._apply_house`): for a house stated existing or not stated new, the passes of the Residential Code rules Appendix BO can make stricter need review (the walk: `new_york_state/records/rcnys_rules_appendix_bo_can_tighten.yaml`), and a project stated new beside a fact only existing work has (an alteration level, a method, a change of occupancy, a room in the work area) is read as neither, under both guards.

## Status

Plan written 2026-11-29 and approved by the coordinator the same day: part a first, then part b.

- **Part a, drafted 2026-11-29:** the folder `regulations/jurisdictions/new_york/new_york_state_existing_building/` (`state.yaml`, `sources.yaml` with the fingerprint, READMEs); 101.2 to 101.4, Section 301, 302.1, 302.2, 302.3 and 302.5, and Chapter 6 (601 to 607) brought in, with the 29 Section 202 definitions they use: 74 pieces, labeled (42 references, 12 not for checking, and 20 flags whose law isn't brought in yet, each not checked yet until a part gives it its line: the other codes 101.2.2, 101.4.2, 301.3.1, 302.2 and 302.2.1 name (the Fire Code, the Property Maintenance Code, NFPA 99), ICC 300 (301.1.1), 301.3's exception (new structural members, flood-area substantial improvements), the adopted appendices (101.2.1), and every pointer to a part of this book not yet brought in (301.1, 301.2, 301.3.2, 301.3.3, 301.4, 601.1.1, 602.2 to 607.2: review round 4)) and read a second time (133 numbers, all agree; five flags: six comparisons the recorded words miss or misread, in four pieces, and one word misread as a number, 101.2's "sleeping quarters"). The splitter learned the book (`style: ebcnys_2025`: its footer, and its Section 202 titled GENERAL DEFINITIONS). No place inherits the folder, so no check runs it. The new facts' records (project type, method, work area, previous occupancy) move to part b, where the first rules read them.
- **Part b, drafted 2026-11-29:** two building facts, `existing_building_work` and `existing_building_method` (`code_scope.FACTS`), Revit's Gordium: Project work (New building / Existing building work, a Setup step asked of every project) and Gordium: Existing building method (Prescriptive / Work area / Performance), and the guard `design_checker/existing_work.py` on the Building Code's law. The work area, the alteration level, the previous occupancy and Table 1011.5's hazard categories stay for the parts that read them.
- **Part d1, drafted 2026-12-01:** Chapter 10 (1001 to 1011 with Tables 1011.5, 1011.6 and 1011.7, pp.72-78; p.80 read so Chapter 11 closes it), 903.1 and 905 (pp.69-70) and the definitions CHANGE OF USE and RISK CATEGORY brought in: 80 pieces, labeled (3 rules for part d2 and 41 flags, the rest references and headings), read a second time (206 numbers, every piece agrees). Each of the 44 has its flag in the rulebook, gated on a change of occupancy, so no piece is left not checked yet; 605.2 is a reference now that Chapter 10 is here.
