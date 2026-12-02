# The change of occupancy: Appendix BO's fourth job end to end (2026-12-01)

**Purpose:** what Gordium checks when an architect makes an existing one-family house two-family (a change of occupancy), the readings of the law that check rests on (each with its sources), and what is still a person's check.\
**For:** architects (the readings to confirm), Ben and the coordinator; engineers adding Appendix BO's next jobs.\
**Kept current by:** whoever changes the house guard's change-of-occupancy readings (`design_checker/existing_work.py`), BO107.2.3's rule, the R302.3 labels or the Gordium: Change of occupancy mark, in that branch.

Follows [window replacement](2026-12-01_window_replacement.md) (PR #380), [the rear addition](2026-12-01_rear_addition.md) (PR #375), [the finished basement bedroom](2026-11-30_finished_basement_bedroom.md) (PR #361) and [which law governs work on existing houses](2026-11-30_existing_houses_which_law.md) (section 3.5 of that note is this job). The walk of every rule is `new_york_state/records/rcnys_rules_appendix_bo_can_tighten.yaml`. Page numbers are the PDF's.

## Why this job

Turning a one-family house into two units is one of the commonest jobs on Ithaca's older houses. Before this PR Gordium got it wrong both ways: an existing stair or escape window that the law lets stay was held to the new-house limits (a false fail), and nothing checked the rooms' ceilings or named the fire separation between the units (gaps the result's not-checked-yet line covered, never a pass).

## What Gordium does now

The fact that sets it off is one that already existed: **Gordium: Change of occupancy** (Revit, a Yes/No mark on Project Information; the description's `building.change_of_occupancy`), until now read only for the Existing Building Code. Its tooltip now says what it does for a house. Read for a house stated existing (Gordium: Project work):

- **Every room's ceiling height (BO107.2.3; rule `general.bo107_2_3_occupancy_room_ceiling_height`).** Each room but those marked in an addition is measured as the work-area rooms are (its least height to whatever is over it, beams, ducts and soffits included; whether that is one flat height; whether it is a bedroom).
  - **Passes** at 6 ft 8 in (80 in) or more everywhere: every limit BO107.2.3 sets is met, whatever the room is.
  - **Fails** for a bedroom whose ceiling is one flat height under 6 ft 8 in.
  - **Needs review** under 6 ft 8 in where the ceiling isn't one height (a slope, exception 1; a beam, exception 2), or where the room isn't marked a bedroom (a bathroom needs 6 ft 4 in; a hall or closet nothing).
  - A room marked in an addition is new construction, held to R313.1's 7 ft by the addition's rule (BO106.1), so it is no part here. An enclosed space with no room drawn in it needs review.
  - The mark **not stated** (or unreadable) for a house stated existing: the rule's row needs review and asks that one fact, a question on Project Information; no other row asks it. **No:** not applicable. A house whose work isn't stated: its passes need review (a new house is held to 7 ft), as for the basement bedroom's rule.
  - Where the dwelling units after the work aren't stated two or more, a fail needs review: BO107.2's exception spares a change from a two-family dwelling to a one-family dwelling all of BO107.
- **Existing escape openings (BO107.2.1).** An R319 fail on an escape opening drawn in the house needs review, never fails and never passes (`COO_ESCAPE`): an opening lawfully in existence when the code was adopted need not meet the code; one the work makes, or one in a bedroom the work creates, must. Never for an opening in a room marked in an addition (new construction), and never for a bedroom with no opening at all. A window marked a replacement gets its own words: R319.5's exemption can't reach it ("is not part of a change of occupancy"), BO107.2.1, BO105.2.3 and BO105.2.2 may (`COO_REPLACEMENT`).
- **Existing stairs (BO107.2.2).** An R318.7 fail on a flight needs review, never a pass, where the flight is within BO107.2.2's limits or may be (`COO_STAIR`, `bo107_2_2`): riser times tread 70 to 80 sq in on every step, no riser over 9 in, risers varying 3/8 in at most, headroom 6 ft 6 in (6 ft 4 in for a stair used only now and then to a basement or attic), width 30 in. Each limit is read the cautious way from the measures (below). Where one is measured and surely broken, the fail stands and says why (`COO_STAIR_BROKEN`). Never for a flight every room of which is marked in an addition, and never for R318.7.8's handrail or a spiral stair's own limits (R318.7.11), which BO107.2.2 doesn't name.
- **A bedroom with no escape opening, or a window with no fall protection,** in a house the change makes two or more units: the lifts the earlier jobs added (BO105.11's, for a bedroom on a story out of the work area; BO102.6.3's, for an existing window left in place) are off, and the fail stands (reading 4).
- **The house's Appendix BO line** says the work is a change of occupancy, what Gordium checks, and what a person checks: the fire separation between the units (R302.3), a separate means of egress for each (R101.2 item 2), sprinklers where R309 asks one (BO107.2.6), smoke alarms in each unit (R310.3), existing foundations and seismic detailing (BO107.2.4, BO107.2.5).
- **Brought in:** R302.3 whole (R302.3 to R302.3.7, pp.79-80: the fire separation of a two-family dwelling's units) and Appendix BO's BO107.2.3 and BO107.2.6, with eight definitions R302.3 uses (DRAFT STOP, GYPSUM BOARD, TYPE X, and through GYPSUM BOARD's "core" CORE, FACING, FOAM PLASTIC INSULATION, STRUCTURAL INSULATED PANEL (SIP), TRIM). Every number read twice by a helper agent that never saw the extracted text (23 pieces, 52 numbers, all agree; 3 comparisons differ from the recorded words, each flagged: `new_york_state/text_verification.yaml`). R302.3's thirteen parts and BO107.2.6 are flags, listed as not checked yet on every house (the separating walls and floors and their ratings aren't in the model); BO107.2.3 is labeled a rule and has its rule.
- **The test house:** `test_data/interior_houses/10_existing_two_family_conversion/`, an existing two-story house made two units (Unit 1 below, Unit 2 above up the existing stair from its own stair hall and front door). Its stair's 8 1/2 in risers on 9 in treads (over R318.7.5.1, within BO107.2.2), Bedroom 2's 5.3125 sq ft escape casement (under R319.2.1's 5.7), Bedroom 3's flat 82 in ceiling (over BO107.2.3's 80, under a new house's 84). Every measure worked by hand and committed before the code ran on it. As drawn nothing fails: the stair's risers and Bedroom 2's window need review, every room passes BO107.2.3. Its variants (a 78 in ceiling fails; 10 in treads keep the riser fail, outside BO107.2.2; the mark not stated, No or unreadable; the work not stated or stated new; one dwelling unit; a bedroom without its window; a low window without fall protection; rooms in an addition; a replaced window): `packages/design_checker/tests/test_change_of_occupancy_house.py`.

## Gordium's readings

Each is shown to the architect as a reading, never as the law's answer; the City's or the architects' answer replaces it (CLAUDE.md, "Resolve before asking").

### 1. A one-family house made two-family is a change of occupancy under BO107

Answered by the law.
- BO107.1 (p.972, lines 30-33): "Where the character or use of an existing building is changed to a one or two-family dwelling or multiple single-family dwelling (townhouse) not more than three stories above grade plane in height with a separate means of egress, ... the building shall comply with this section."
- R202 CHANGE OF OCCUPANCY (p.37): "A change in the use of a building or portion of a building that involves a change in the application of the requirements of this code." A second unit does: R302.3's separation and R318.2's egress door for each unit apply.
- BO107.2's exception (p.972, lines 38-39) treats the reverse, "from a two-family dwelling to a one-family dwelling", as a change of occupancy too.

### 2. In a change of occupancy the whole house is held to new construction, except where BO107 relaxes it

Answered by the law.
- BO101.1 (p.964, lines 11-13): "Repairs, alterations, additions, change of occupancy, change of use, relocation, and replacement of existing buildings and structures shall comply with the provisions of this code for new construction, except as modified by this appendix."
- BO107.2 (p.972, line 37): "The building shall comply with the provisions of this section." R102.6.2 (p.26): "No change shall be made in the use or occupancy of any building or structure unless such building or structure is made to comply with the requirements of Appendix BO of this code."
- So BO107.2.3 reaches every habitable room, existing or created ("exists or is created", p.972, line 49), not only the work area; and BO107.2.1 and BO107.2.2 are the only reliefs for existing escape openings and stairs. Alterations made with the change follow BO105 too (BO107.1, line 34), so the work-area and addition rules still apply beside it.

### 3. BO107.2.1 and BO107.2.2 only relax, and what they need isn't in the model: needs review, never a pass

Answered by the law.
- BO107.2.1 (p.972, lines 40-41): "Emergency escape and rescue openings need not meet the requirements of this code where such openings were lawfully in existence at the time of the adoption of this code."
- BO107.2.2 (p.972, lines 42-48): "Existing stairs are permitted to remain, provided all of the following conditions are met" (its four items, above).
- Both are permissions for what already exists. A stair or opening that meets the code for new construction needs neither, so no pass changes. Whether a stair or opening existed, lawfully, when the code was adopted (2025-12-31), is not in the model, and BO102.1.2 (p.964, lines 23-24) denies any relief to a feature "installed in conflict with any codes or laws in effect at the time": so a relieved fail is a person's check, never a pass.
- **How BO107.2.2's limits are read from the measures (Gordium's reading, the cautious way).** The flight's tallest riser and shallowest tread, with how much each varies, bound every step's product: the step with the tallest riser comes to at least tallest x shallowest, the step with the shallowest tread to at most that, and every step lies between (tallest - riser variation) x shallowest and tallest x (shallowest + tread variation). Only the last range inside 70 to 80 counts as met; tallest x shallowest outside it is surely broken. BO107.2.2 doesn't say where the width is measured, so the flight is surely too narrow only where even its full width between finished surfaces is under 30 in, and within the limit only where its clear widths above and at the handrails are both 30 in or more. A headroom between 6 ft 4 in and 6 ft 6 in depends on whether the stair is "for occasional use to basements and attics", which the model doesn't say. A limit not settled leaves the fail at needs review, saying what isn't known.
- **What BO107.2.2 reaches (Gordium's reading).** "Existing stairs are permitted to remain": the stair as it stands, so every limit R318.7 sets on its geometry (width, headroom, risers, treads, landings, its rise). Not its handrail (R318.7.8 and R320): a separate element BO107.2.2 doesn't name, cheap to add, and on which Appendix BO's alteration rules ask a handrail where a stair is altered (BO105.10.6). Not a spiral stair's own limits (R318.7.11), whose treads BO107.2.2's product test doesn't fit. The cautious side: a fail kept that the law might spare, never a pass.

### 4. A bedroom with no escape opening, and a window with no fall protection, are held to the code in a house made two units

Gordium's reading.
- BO107.2.1 spares "such openings" as were "lawfully in existence": an opening that exists. A bedroom with none has nothing it can spare, and BO101.1 holds the change of occupancy to R319.1 ("every sleeping room shall have not less than one operable emergency escape and rescue opening", p.102, lines 28-29). Nothing in BO107 relaxes window fall protection (R321.2.1).
- The lifts the earlier jobs made rest on readings for alterations and additions that don't hold in a change of occupancy: BO105.11 asks escape openings only of a reconfigured basement, and "work on an existing house doesn't bring the rest of it up" (R102.6.1) — but BO101.1 and BO107.2 do, for a change of occupancy; and window replacement's reading 4 rests on BO102.6.3 asking fall protection of a *replaced* window, with BO102.1.1 beside it.
- BO102.1.1 (p.964, lines 20-22): "Provisions in this appendix shall not require the removal, alteration, or abandonment of; or prevent the continued use and maintenance of; an existing building envelope, mechanical, service water-heating, electrical distribution or illumination system lawfully in existence at the time of the adoption of this code." Its words are the energy code's clause for existing systems (the International Energy Conservation Code's existing-buildings scope uses the same list: "building envelope, mechanical, service water heating, electrical distribution or illumination system"), and if it spared every existing opening's shortfall, BO107.2.1 would say nothing. So Gordium doesn't read it as sparing a change of occupancy's escape openings or fall protection.
- Read only where the house is made two or more units (the stated dwelling units). Where they aren't, the change may be from two units to one, which BO107.2's exception spares all of BO107: the lifts stay, and a BO107.2.3 fail needs review.
- This only makes Gordium stricter (a needs review becomes a fail). Reviewed by two skeptics in the review loop (the PR's test plan). If the architects or the City read BO102.1.1 otherwise, both lifts come back for a change of occupancy (a needs review, never a pass).

### 5. Which rooms BO107.2.3 reads

Answered by the law, with one reading.
- "Where a habitable attic or habitable space exists or is created in an existing building" (p.972, line 49): every room, not only those the work touches.
- R202 HABITABLE SPACE: "A space in a building for living, sleeping, eating or cooking. Bathrooms, toilet rooms, closets, halls, storage or utility spaces and similar areas are not considered habitable spaces." The model knows only whether a room is a bedroom (its `sleeping` mark), so a room that isn't marked one and is under 6 ft 8 in needs review (it may be a kitchen, held to 6 ft 8 in, or a closet, held to nothing).
- **Gordium's reading:** a room in an addition is new construction (BO106.1), held to R313.1's 7 ft by the addition's rule, and not "in an existing building"; so it is left out here (the addition's rule is the stricter).
- BO107.2.3's exception 1 prints "6 feet 8 inches (2134 mm)"; 2134 mm is 7 ft. Gordium reads 6 ft 8 in, as its main text prints it with 2032 mm (the research note's section 4, item 3; its label's notes).

### 6. Whether the work is a change of occupancy is asked, not derived

Derive before asking: a model with two dwelling units could be an existing two-family house, and one with one unit could still be a change of occupancy (a shop made a house, or a bed and breakfast conversion). So the architect states it, and Gordium asks it only on BO107.2.3's row, the one row the answer changes on its own (#346's rule).

## Not in this job

- **R302.3's separation as a check.** The separating walls and floors, their ratings and their doors aren't read from the model; R302.3's parts are flags listed as not checked yet. A next step: read a Revit wall type's Fire Rating and the floors between units.
- **Each unit's own egress door (R318.2) and separate means of egress (R101.2 item 2).** R318.2's per-unit row needs review where more than one unit is stated (which unit a door serves isn't in the model); the scope decider already reads Gordium: Separate means of egress.
- **BO107.2.4 and BO107.2.5** (foundations, seismic detailing): structural, not brought in; the house line names them.
- **BO107.2.6's sprinkler system:** a flag; R309 isn't brought in.
- **BO108 for a bed and breakfast conversion** (which BO107.1 also reaches): as window replacement left it.

## Status

Built 2026-12-01 (this PR). No new question for the architects: readings 1 to 3 and 5 are the law's own answers; reading 4 only makes Gordium stricter, and its sources are named above for the architects to confirm.
