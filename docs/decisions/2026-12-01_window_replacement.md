# Window replacement: Appendix BO's third job end to end (2026-12-01)

**Purpose:** what Gordium checks when an architect replaces windows in an existing house, the readings of the law that check rests on (each with its sources), and what is still a person's check.\
**For:** architects (the readings to confirm), Ben and the coordinator; engineers adding Appendix BO's next jobs.\
**Kept current by:** whoever changes the house guard's window readings (`design_checker/existing_work.py`), the Gordium: Replacement window or Gordium: Bed and breakfast marks, or R321.2.1's rule, in that branch.

Follows [the rear addition](2026-12-01_rear_addition.md) (PR #375), whose "Next job" section this job follows, [which law governs work on existing houses](2026-11-30_existing_houses_which_law.md) (section 3.6 of that note is this job) and the house guard (PR #358; the walk of every rule is `new_york_state/records/rcnys_rules_appendix_bo_can_tighten.yaml`). Page numbers are the PDF's.

## Why this job next

After the rear addition, the rows the house guard still holds back on an existing house are mostly about escape windows: R319.2.3's sill (on every escape window of every existing-house check) and R319.1's escape opening, held only because a house converted to a bed and breakfast must meet BO108.4. One stated fact frees them. The rest of the job is small and mostly measurable: R321.2.1's window fall protection (BO102.6.3 applies it to replacement windows) from measures Gordium already has, and the replacement reliefs (R319.5, BO105.2.2, BO105.2.3), which today's checks get wrong the other way: a replaced escape window held to R319.2 as if it were new fails where the law may spare it (a false fail, never a false pass).

## What Gordium does now

- **Gordium: Bed and breakfast** (Revit, a Yes/No mark on Project Information; the description's `building.bed_and_breakfast`). Yes when the house is, or the work makes it, a bed and breakfast dwelling as R202 defines one (p.36: "An owner-occupied residence resulting from a conversion of a one-family dwelling, used for providing overnight accommodations and a morning meal to not more than ten transient lodgers, and containing not more than five bedrooms for such lodgers").
  - **No:** the passes of the three rules the walk turns only through BO108.4 (R319.2.3's sill, R319.1's escape opening in each sleeping room and in the room a loft is open to) stand, each saying "this pass rests on that statement" (`existing_work.BB_KEPT`). Whether the work is stated or not: only a bed and breakfast dwelling is reached.
  - **Blank, for a house stated existing:** those passes need review, and each asks that one fact (a question on Project Information: "stated not one, this pass stands"). No other row asks it, and a house stated new is never asked (the #346 rule: ask only where an answer changes the row). Blank with the work not stated, the work's own question is asked, as before.
  - **Yes:** they need review, a person's check of BO108.4's three alternatives, none of which is in the model (a limited area sprinkler system over the interior stairs, an exterior stair from every story above grade, or in each guest bedroom an escape opening whose sill is at most 14 ft above the grade below, with a portable escape ladder).
  - **A value that isn't Yes or No, or the building block and the check's values stating it two ways:** not read, never taken as No.
  - **Yes (or a value Gordium can't read, which may say Yes) beside a house stated new:** two things at once (R202 makes a bed and breakfast dwelling only by converting an existing one-family house; one built new to lodge guests is a lodging house, R101.2 item 6). Neither is read: the work's question is asked, naming the mark, and the rows it would free need review (review round 1, two skeptics).
- **Gordium: Replacement window** (Revit, a Yes/No mark on each window; the description's `openings[].replacement`). Yes when the window replaces an existing window, its sash and glazed portion (BO102.6, p.964: "Where an existing window, including the sash and glazed portion, or safety glazing is replaced"). For a house stated existing only:
  - **an escape window marked Yes that falls short of an R319 limit needs review, never fails and never passes** (`REPLACEMENT_R319_2` for R319.2's limits, naming R319.5, BO105.2.3 and BO105.2.2; `REPLACEMENT_R319` for the rest of R319, naming BO105.2.3). A replaced window that meets R319.2 passes it as any window does;
  - its window fall protection (R321.2.1) stands as checked: BO102.6.3 asks it of a replacement window.
  - Blank is read as No (no replacement): every row stays as the code for new work gives it, so a fail stands. A house stated new with a window marked a replacement says two things at once: neither is read, and the question is asked (as for a room marked in an addition).
  - A door marked a replacement (possible only in a description from another host: Revit's mark is a window's) gets no relief: R319.5 and BO105.2.3 speak of windows.
- **Window fall protection, R321.2.1** (rule `general.r321_2_1_window_fall_protection`, for every window). Read from the windows the Building Code's 1015.8 already reads (`model_measurement/interior/windows.py`), now measured for the house law too (`egress._house_windows`): where an operable window's clear opening is less than 24 in above the finished floor and more than 72 in above the finished grade or other surface below outside, it passes if its opening, fully open, stops a 4 in sphere, or it has an ASTM F2090 window opening control device or fall prevention device; else it fails. Each figure is taken the cautious way (the lowest the sill could be above the floor, the highest above the ground), so a window R321.2.1 may reach is never left out. Whether a device is fitted is stated (`openings[].fall_prevention`), and no host sends it yet, so a window R321.2.1 reaches whose opening passes a 4 in sphere needs review until one does.
  - **For a house stated existing,** a fail on a window neither marked a replacement nor in a room marked in an addition needs review (`WINDOW_FALL_LIFTED`): an existing window the work leaves in place may stay (reading 4).
  - Its pass stands whatever the work: Appendix BO sets no window fall protection of its own (the walk's verdict `not_stricter`).
- **The house's Appendix BO line**, where a window is marked a replacement, adds what Appendix BO asks of one that Gordium doesn't measure: R319.5's conditions or BO105.2.3 where a replaced escape window falls short of R319.2, a device on one as low as R319.5.1 allows, and its energy efficiency and safety glazing (BO102.6.1, BO102.6.2, not brought in).
- **Brought in:** nothing new. Every section this job reads was brought in with Appendix BO (2026-11-12 and 2026-11-30) and its numbers read twice from the page images (`new_york_state/text_verification.yaml`: R321.2.1's 24 in, 72 in and 4 in, BO108.4's 14 ft and R202's ten lodgers and five bedrooms all agree). BO102.6.3 is relabeled a reference: like R321.2 (already a reference), it sets no limit of its own and points to R321.2's parts, labeled one by one; R321.2.1's rule cites it, so it leaves the not-checked-yet list with R321.2.1.
- **The test house:** `test_data/interior_houses/9_existing_window_replacement/`, an existing two-story house: two bedrooms' escape windows replaced (one smaller than R319.2.1's 5.7 sq ft, one meeting R319.2 with a window opening control device), a third bedroom's windows kept (an escape casement, and a low double-hung window stated with no fall protection). Every measure worked by hand and committed before the code ran on it. Its variants: `packages/design_checker/tests/test_window_replacement_house.py`.

## Gordium's readings

Each is shown to the architect as a reading, never as the law's answer; the City's or the architects' answer replaces it (CLAUDE.md, "Resolve before asking").

### 1. A house stated not a bed and breakfast dwelling is beyond BO108.4's reach

Answered by the law.
- BO108.1 (p.973, lines 11-12): "Owner-occupied one-family dwellings converted for use as bed and breakfast dwellings shall comply with this section and Section BO107." BO108.4 (lines 24-33) sits in that section.
- R202 BED AND BREAKFAST DWELLING (p.36, lines 17-19), above.
- So BO108.4 reaches a bed and breakfast dwelling and nothing else; the walk found it the only Appendix BO section that can make R319.1's and R319.2.3's passes wrong (`rcnys_rules_appendix_bo_can_tighten.yaml`).

### 2. The fact is a classification, so a pass it keeps is "complies", never "met as stated"

Answered by Ben's decision of 2026-11-30 ([met as stated](2026-11-30_met_as_stated.md)): a fact the architect states either says what the building *has* (`provided`: a system, a feature, which can meet a requirement) or what it *is* (`classification`, which decides whether a rule reaches the building and never meets it). "Not a bed and breakfast" says what the house is. The sill's pass is measured (44 in or less); the statement only says the stricter BO108.4 doesn't reach it. So the row reads "complies", with the words that it rests on the statement (as the addition marks' kept stair passes do), and never "Met (as you stated)". The mark isn't read by any rule formula (only by the guard), so it has no measure record; `code_scope.FACTS` says it is a classification.

Why not read "Gordium: Rooms let for profit = 0" instead (the rear addition's suggestion, to be researched): that mark counts rooms let "to roomers" (its tooltip; Ithaca's §325-3B speaks of "roomers or boarders"), for R101.2 item 6's lodging houses, a different item from item 4's bed and breakfast dwellings; and a bed and breakfast's guests are "transient lodgers" (R202). A 0 there doesn't say the house lodges no transient guests. Nor can the stated use: Ithaca's zoning allows "bed-and-breakfast homes" by special permit (§325, chart p.163, line 15), with no use word in Gordium; and its "Bed-and-breakfast inn" (the use word `bed_and_breakfast_inn`; §325-3B: "An owner-managed, single dwelling unit that provides five to 10 guest rooms ... used for lodging on an overnight basis") may be an R202 bed and breakfast dwelling (owner-occupied, converted, a morning meal, at most five lodgers' bedrooms) or not: one built new, or serving no morning meal, is a lodging house (R202 LODGING HOUSE: "A one-family dwelling where one or more occupants are primarily permanent in nature, and rent is paid for guestrooms"), under the Residential Code only where owner-occupied with five or fewer guestrooms and a P2904 sprinkler system (R101.2 item 6), else under the Building Code; BO108 reaches none of these. So the inn use beside a stated No is no contradiction (review round 3, the skeptics split; the law's words settle it), and which code covers an inn was a person's check (`code_scope`); since 2026-12-02 (the permit-model eval's bug 3) this same mark settles it for the inn use: Yes, R101.2 item 4; No, the Building Code; blank, asked. Hence its own mark, worded in the code's own term.

### 3. The replacement reliefs only relax, and their conditions aren't in the model: needs review, never a pass

Answered by the law.
- R319.5 (p.103, lines 32-38): a replacement for an escape opening is "exempt from Sections R319.2 and R319.4.4, provided that" it "is the manufacturer's largest standard size window that will fit within the existing frame or existing rough opening" (same operating style, or one with an equal or greater opening) and "is not part of a change of occupancy".
- BO105.2.3 (p.968, lines 34-35): "The replacement of emergency escape and rescue opening windows in conformance with the code in effect at the time of construction shall not require compliance with Section R319."
- BO105.2.2 (p.968, lines 32-33): "Minor reductions in the clear opening dimensions of replacement doors and windows that result from the use of different materials shall be allowed."
- The maker's standard sizes, the existing frame or rough opening, the code the house was built under and the old window's size are none of them in a model. So a replaced escape window that falls short of an R319 limit is a person's check, never a fail (the law may spare it) and never a pass (it may not). R319.5 reaches only R319.2 and R319.4.4; BO105.2.3 reaches all of R319, conditioned. A replaced window that meets R319.2 passes it as any window does: the relief isn't needed.
- Read for a house stated existing only: a replacement is by definition in an existing building, and not stated, fails stand (never kinder before the work is stated).

Derive before asking: whether a window is a replacement would show in Revit's phases (an existing window demolished and a new one created in its opening in the work's phase). The add-in doesn't read windows' phases yet (it waits on build signing), so the window's own mark asks it; when phases are read, the mark can be suggested from them.

### 4. Appendix BO asks fall protection of a replaced or newly built window, not of one the work leaves in place

Gordium's reading, from the law's words.
- BO102.6 and BO102.6.3 (pp.964-965): a replacement window "shall comply with" BO102.6.1 to BO102.6.3; "Window fall protection shall be installed in accordance with Section R321.2."
- BO105.2 (p.968, line 25): "Newly constructed elements, components and systems shall comply with the requirements of this code"; BO106.1: an addition follows the code for new construction.
- BO102.1.1 (p.964, lines 20-22): the appendix shall not "require the removal, alteration, or abandonment of; or prevent the continued use and maintenance of; an existing building envelope ... lawfully in existence at the time of the adoption of this code." A window is part of the building envelope.
- BO102.1.2 (p.964, lines 23-24): "Nothing in this appendix shall be construed to permit the continuation of existing building features which were installed in conflict with any codes or laws in effect at the time of construction or installation."
- So, for a house stated existing, R321.2.1's fail on a window neither marked a replacement nor in a room of an addition needs review: if the window is existing, lawfully installed and left in place, no fall protection is required; if the work replaces or newly builds it (a window added in a Level 2 alteration, BO105.1.2), or it was installed against the code of its day (BO102.1.2), it fails. The row says both. Only relaxes: a fail turned to needs review, never a pass.

### 5. R321.2.1, not the Building Code's 1015.8

Answered by the law. A house is under the Residential Code (R101.2), whose R321.2.1 (p.104, lines 56-58; p.105, lines 3-6) sets 24 in above the floor (1015.8 says 36 in) and accepts only an opening that stops a 4 in sphere or an ASTM F2090 device (an ASTM F2006 device, which 1015.8 accepts at 75 ft or more, meets neither item). R321.2.2 (a device on an escape opening, released, keeps R319.2.1's and R319.2.2's opening) is not checked yet and stays listed as not checked yet.

### 6. A window replaced is alteration work in its room

Gordium's reading, for the marks only (it changes no result in this job). BO105.1.1 (p.968, lines 15-17): "Level 1 alterations include the removal and replacement ... of existing ... elements ... using new ... elements ... that serve the same purpose." So the room whose window is replaced is in the work area (BO103.1 WORK AREA: "any alteration work as indicated on the construction documents"), as the Gordium: Work area tooltip reads it; the test house marks it so.

No new question for the architects: readings 1, 3 and 5 are the law's own answers; readings 4 and 6 rest on the law's words and only relax (4) or change no result (6).

## Not in this job

- **BO108.2, BO108.3 and BO108.4 as rows of their own** (a bed and breakfast's guest bedrooms: at most five, none above the second story, a fire-safety notice, the means of egress alternatives): still listed as not checked yet. The fact now exists to read them.
- **R321.2.2** (a device on an escape opening, released) and **R319.5.1** (a device on a replacement window as low as it can go): not checked yet; the house line names R319.5.1 where a window is marked a replacement.
- **A window's fall prevention from Revit** (`openings[].fall_prevention`): no host sends it yet, so R321.2.1 needs review on a window it reaches whose opening passes a 4 in sphere. A window mark is a next step.
- **Reading Revit's phases** to suggest the replacement mark (waits on build signing).
- **Safety glazing (BO102.6.2, R324) and energy efficiency (BO102.6.1):** not egress, not brought in; the house line names them.

## Status

Built 2026-12-01 (this PR).
