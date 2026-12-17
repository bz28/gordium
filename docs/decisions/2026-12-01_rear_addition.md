# The rear addition: Appendix BO's second job end to end (2026-12-01)

**Purpose:** why the rear addition is the next Appendix BO job, what Gordium checks when an architect adds onto an existing house, the readings of the law that check rests on (each with its sources), and what is still a person's check.\
**For:** architects (the readings to confirm), Ben and the coordinator; engineers adding Appendix BO's next jobs.\
**Kept current by:** whoever adds an Appendix BO rule, changes the house guard (`design_checker/existing_work.py`) or the Gordium: Addition mark, in that branch.

Follows [which law governs work on existing houses](2026-11-30_existing_houses_which_law.md) (section 3.4 of that note is this job), the house guard (PR #358: on a house stated existing, a pass Appendix BO can make stricter needs review; the walk of every rule is `new_york_state/records/rcnys_rules_appendix_bo_can_tighten.yaml`) and [the finished basement bedroom](2026-11-30_finished_basement_bedroom.md) (PR #361). Page numbers are the PDF's.

## Why this job next

The task was the job that takes the most rows out of the guard's review for the least new law. The walk finds 27 of the Residential Code's measured rules that Appendix BO can make stricter (the 94th, the basement bedroom's ceiling, is Appendix BO's own). By the sections that make them stricter:

| Sections | Rules | What they are about |
|---|---|---|
| BO105.10.2, BO105.10.3, BO105.10.4 | 22 | an existing stair being altered: its headroom and landings may not be reduced; risers added match the existing stair |
| BO108.4 | 3 | a house converted to a bed and breakfast: an escape opening in each guest bedroom, its sill at most 14 ft above grade, with a ladder |
| BO105.10.7 | 1 | in a work area, a guard the building official finds dangerous |
| BO105.9, BO107.2.3 | 1 | a sleeping loft's ceiling where habitable space is created, or in a change of occupancy |

Each job of section 3 of [the research note](2026-11-30_existing_houses_which_law.md), against that table:

- **Window replacement:** takes no row out. Its law, R319.5 (p.103: a replacement window "shall be exempt from Sections R319.2 and R319.4.4", if it is the maker's largest standard size for the opening) and BO105.2.2 and BO105.2.3 (p.968: minor reductions allowed; a replacement "shall not require compliance with Section R319"), only relaxes. It changes fails, never a pass, and no window row is in the guard for it. The only window rows in the guard are BO108.4's, which a bed and breakfast conversion sets off, not a replacement.
- **Kitchen or bath:** none of its law is in the guard (smoke and carbon monoxide alarms are flags already).
- **Attic:** no guard row, and the most new law: whether the attic is a story (R316.3), sprinklers (BO105.13, BO106.7, R309.2) and an open question on BO105.13 (section 3.3 of the research note).
- **One-family to two-family:** no guard row lifted. BO107.2.1 and BO107.2.2 relax existing escape openings and stairs (fails only), BO107.2.3 adds a ceiling height for every habitable room, and the fire separation (R302.3) isn't brought in.
- **Stairs:** the 22 stair rows, but every one turns on what the stair was before the work (its headroom and landings before, which risers are added), which the model can't show until Revit's phases are read. Two questions are open on it (4.10 and 4.13 of `docs/questions_for_architects.md`).
- **Rear addition:** an addition is new construction (BO106.1), so a stair the addition builds is no existing stair, and none of BO105.10.2 to BO105.10.4 can reach it. That takes the 14 of the 22 stair rules that measure a flight (`for_each: stair`) out of review for every flight built in the addition, with one new mark (Gordium: Addition) and two small pieces of law (BO106.6, BO106.7.1). The other 8 are exterior door landings, alternating tread devices and ship's ladders, which the model doesn't place in a room yet (the add-in doesn't read them: their rows need review whatever the guard does).

So the rear addition. It also lets Gordium check something it couldn't: R313.1's ceiling height in the addition's rooms.

## What Gordium does now

- **Gordium: Addition** (Revit, a Yes/No room mark; a stair's passes rest on it only for a house stated existing; the description's `rooms[].in_addition`). Yes when the room is floor area an addition makes (R202 ADDITION, p.34: "An extension or increase in floor area, number of stories or height of a building or structure"), everything in it built new. No for a room of the existing house, and for one that keeps any part of it (an existing stair, steps or landing the addition encloses). Where any room is marked, every room must be: one left blank beside marked ones needs review, never left out. An addition's rooms are no alteration work (BO103.1 WORK AREA), so their Gordium: Work area may stay blank.
- **Ceiling height in the addition** (rule `general.bo106_1_addition_room_ceiling_height`; R313.1 by BO106.1). Each room marked in the addition is measured as the work-area rooms are: its least height to whatever is over it, beams, ducts and soffits included; whether that is one flat height; whether it is a bedroom.
  - **Passes** at 7 ft (84 in) or more everywhere: every limit R313.1 sets is met, whatever the room is.
  - **Fails** for a bedroom whose ceiling is one flat height under 7 ft: no exception of R313.1 reaches a flat ceiling over a sleeping room.
  - **Needs review** under 7 ft where the ceiling isn't one height (a slope, exception 1; a beam, duct or obstruction, exceptions 3 and 4), or where the room isn't marked a bedroom (a bathroom, toilet room or laundry room needs 6 ft 8 in; a hallway 7 ft; a closet nothing).
  - Its pass stands whatever the project work: it meets every limit, new house or existing (the walk's verdict `not_stricter`).
- **The addition lift** (`existing_work._apply_house`, for a house stated existing only): a stair every room of which is marked in the addition keeps its passes of the stair rules the walk turns only through BO105.10.2 to BO105.10.4, each saying "Its rooms are all marked in an addition (Gordium: Addition), so it is a stair the addition builds ...: this pass rests on those marks". A flight's rooms are found as the basement bedroom's lift finds them (`model_measurement/interior/work_area.py`): every room under each of its nosings, at its foot and at its head, each on its own floor, and every room over it up to its overhead. Any of them not found, not marked Yes, or unreadable, and the guard holds; so does one also marked in the work area, which says two things at once (all built new, and alteration work in it, perhaps on an existing stair), so neither is read. And a flight meeting a flight of the existing house (or one that does) at one level in one room keeps no pass: it may carry on an existing stair (BO105.10.4; question 4.16).
- **The escape-opening lift never reaches a room of the addition.** The basement bedroom's lift turns R319.1's fail for a sleeping room on a story wholly out of the work area into needs review. A sleeping room marked in the addition keeps its fail: it is new construction, and R319.6 asks an escape opening in "each new sleeping room" of an addition (p.103).
- **A project stated new with a room marked in an addition** says two things at once: neither is read, and the question is asked (as for a room marked in the work area).
- **The house's Appendix BO line**, where a room is marked in an addition, adds what an addition asks that Gordium doesn't measure: no nonconformity created or extended in the existing house (BO106.1.1), work inside the existing house under BO104 and BO105 (BO106.1.2), carbon monoxide alarms (BO106.6), sprinklers (BO106.7, BO106.7.1). With no room so marked, it says a person checks that every room of an addition is marked.
- **Brought in** (`new_york_state/README.md`): BO106.6 and BO106.7.1, with the definitions they use (PUBLIC WATER MAIN, WATER MAIN, MOTOR VEHICLE RELATED OCCUPANCY, CARPORT). Every number read twice by a helper that never saw the extracted text (6 pieces, 3 numbers, all agree; the 3 comparisons agree). Both are flags: they name things the model doesn't hold (appliances, garages, sprinkler systems, a water main, a townhouse unit's floor area before the work).
- **The test house:** `test_data/interior_houses/8_existing_rear_addition/`, a two-story rear addition (family room, upstairs hall, bedroom) with its own stair, checked in three variants (as drawn; the addition bedroom at 6 ft 10 in; the work not stated) and the cases that must keep the guard, by `packages/design_checker/tests/test_rear_addition_house.py`.

## Gordium's readings

Each is shown to the architect as a reading, never as the law's answer; the City's or the architects' answer replaces it (CLAUDE.md, "Resolve before asking").

### 1. A room in an addition is new construction, held to R313.1, not to Appendix BO's 6 ft 8 in

Answered by the law.
- BO106.1 (p.971, lines 9-11): "additions shall comply with this section and other applicable provisions of this code for new construction or as permitted by this appendix".
- Appendix BO's 6 ft 8 in is for space created *in an existing building*: "Where a habitable attic or habitable space is created in an existing building" (BO105.9, p.970), "Where a habitable attic or habitable space in a basement is created in an existing building" (R313.1.2, p.97). BO105.9 sits in Section BO105, Alterations.
- BO106.1.2 (p.971) keeps the two apart: "Any alteration work within an existing building to which an addition is being made shall comply with the applicable requirements of Section BO105".
- The finished basement bedroom's note already reads it so: a room in an addition is "new construction held to R313.1's 7 ft (BO106.1)".

One edge, Gordium's reading: an attic made habitable by raising the roof is an addition by R202's words ("increase in ... height"), yet Appendix BO also speaks of "An existing attic ... altered to create a habitable attic" (BO105.13) and "A habitable attic ... added to a building" (BO106.7 item 2). Which a given dormer is, the architect says by the mark: marked in the addition, it is held to 7 ft (the stricter, so at worst a false fail); the mark's words send an attic made habitable under its existing roof to Gordium: Work area.

### 2. A stair every room of which is in the addition is a new stair, which BO105.10.2 to BO105.10.4 don't reach

Answered by the law.
- BO105.10.2 and BO105.10.3 (p.970, lines 33-38) are about "existing basement stairs being altered or modified"; BO105.10.4 (lines 39-41) about "An existing stairway" and "risers ... added to an existing stair".
- A stair built in an addition is new construction (BO106.1): it is held to R318.7 in full, which Gordium checks, and to nothing in BO105.10 beyond it.
- Question 4.10 (whether incidental work alters an existing stair outside the work area) doesn't arise: it asks whether an existing stair is altered; a stair the addition builds isn't an existing stair.
- What the marks carry: that the stair is new. An existing stair can't have all its rooms in the addition unless the addition encloses it (old back steps inside a new mudroom). The mark's words make that room No, and a kept pass says it rests on the marks. A new flight that continues an existing one usually has the existing stair's rooms at its foot or head, so the guard holds. Where both meet in a room of the addition at one level (an existing flight arriving in the addition, the new one carrying on from there), the new flight's own rooms are all in the addition; since 2026-12-17 it keeps no pass either (`work_area.stairs_meeting_existing`): whether its risers are "added to an existing stair" (BO105.10.4) is question 4.16, so they need review.

Reviewed by two skeptics in the review loop on whether it can pass something Appendix BO governs (the PR's test plan).

### 3. What is not lifted, and why

- **A bed and breakfast's escape openings (BO108.4: R319.1 for sleeping rooms and loft rooms, R319.2.3's sill).** They reach every guest bedroom of a house converted to a bed and breakfast, an addition's included. Lifting them needs a stated fact that the house isn't one. Ithaca's uses name a bed-and-breakfast inn, but its zoning also allows "bed-and-breakfast homes" (§325, by special permit), which Gordium has no use word for, so a stated one-family use doesn't rule one out. A next step: a fact the architect states.
- **A guard the building official may require (R321.1.1, BO105.10.7).** Open sides aren't read from the model yet, so the row needs review anyway.
- **Exterior door landings, alternating tread devices and ship's ladders.** Not placed in a room by the add-in yet; their rows need review anyway.
- **A sleeping loft's ceiling (R315.3; BO105.9, BO107.2.3).** BO107.2.3 reaches habitable space that "exists or is created" in a change of occupancy, an addition's included, and lofts aren't placed in a room yet.
- **Existing parts the addition doesn't touch** (BO106.1's exception: "Unaltered portions of the existing building shall not be required to comply with this code"). A fail there may be no fail. Turning those fails to needs review only relaxes (never a false pass); it is a later step, with the escape-opening lift as its pattern.

### 4. No room marked in an addition

The addition's ceiling rule is not applicable, and the house's Appendix BO line says a person checks that every room of an addition is marked. R313.1 stays in the not-checked-yet line for a new house's rooms ("ceiling height of a new house's rooms"), so the egress result never reads as complying on it.

## Not in this job

- R313.1 for a new house's rooms (still listed as not checked yet).
- Smoke alarms for the whole unit when an addition is permitted (R310.2.2): the smoke alarm flag already says so.
- Whether the addition walls in an existing bedroom's escape opening (BO106.1.1): the rule that an escape opening opens to a yard, court or public way (`general.r319_1_escape_opening_opens_to_public_way_or_yard`) isn't measured from the model yet, so it needs review on every escape window, and the house's Appendix BO line names BO106.1.1 when a room is marked in an addition: a person checks.
- Sprinklers where an addition makes a third story or grows an existing third story by more than 10 percent (BO106.7), or adds a townhouse unit or grows one by half (BO106.7.1): flags, since the system and the floor area before the work aren't in the model.

## Status

Built 2026-12-01 (this PR). No new question for the architects: both readings the lift rests on are answered by the law, and the dormer edge is left to the mark, the stricter way.
