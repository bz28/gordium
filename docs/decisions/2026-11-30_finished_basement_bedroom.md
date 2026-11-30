# The finished basement bedroom: Appendix BO's first job end to end (2026-11-30)

**Purpose:** what Gordium checks when an architect finishes a bedroom in the basement of an existing house, the readings of the law that check rests on (each with its sources), and what is still a person's check.\
**For:** architects (the readings to confirm), Ben and the coordinator; engineers adding Appendix BO's next jobs.\
**Kept current by:** whoever adds an Appendix BO rule or changes the house guard (`design_checker/existing_work.py`), in that branch.

Follows [which law governs work on existing houses](2026-11-30_existing_houses_which_law.md) (PR #354: the Residential Code's Appendix BO governs, and section 3.2 of that note is this job) and the house guard (PR #358: on a house stated existing, a pass Appendix BO can make stricter needs review; the walk of every rule is `new_york_state/records/rcnys_rules_appendix_bo_can_tighten.yaml`). Page numbers are the PDF's.

## What Gordium does now

- **Ceiling height** (R313.1.2, BO105.9; rule `general.r313_1_2_work_area_room_ceiling_height`). Each room the architect marks in the work area (Revit: Gordium: Work area) is measured: its least height from the finished floor to whatever is over it, whether that is one flat height, and whether it is a bedroom.
  - **Passes** at 6 ft 8 in (80 in) or more everywhere over the room. The Revit reader sends every downward face over a room as its ceiling, beams, ducts and soffits included (`InteriorReader.Building`), so the least height is under them too.
  - **Fails** where a bedroom's ceiling is one flat height under 80 in: no exception reaches a ceiling that is one height.
  - **Needs review** where it is under 80 in somewhere but not one flat height (a slope, exception 1; a beam or duct, exception 2's 6 ft 4 in), or where the room isn't marked a bedroom (a bathroom, toilet or laundry room needs only 6 ft 4 in; a closet or storage room isn't habitable space at all).
  - Its answers stand only for a house **stated** existing (the walk's new verdict `appendix_bo`). Not stated, its pass needs review: a new house's rooms are held to R313.1's 7 ft. Stated existing with no room marked in or out of the work area, its "not applicable" needs review: which rooms the work creates isn't known. A room left unmarked where other rooms are marked needs review too, never left out.
- **Smoke alarms** (flag `general.r310_3_smoke_alarms`): one needs-review line on every house check, saying where they go (each sleeping room, outside each sleeping area, each story including the basement: R310.3), how (R310.3.1, R310.4, R310.6), and, for permitted work on an existing house, that the whole dwelling unit gets them, battery-powered allowed and existing ones unconnected where finishes stay (R310.2.2, R310.6 exception 2, BO102.4). It shows for a new house too: R310.3 places a new dwelling's smoke alarms (R310.2.1, not brought in, asks them of new construction).
- **Carbon monoxide alarms** (flag `general.r311_1_carbon_monoxide_alarms`): R311.1 sends them to Section 915 of the Fire Code of New York State, which Gordium doesn't hold; BO102.5 and BO105.12 (a new or relocated fuel-burning appliance) for an existing house. A person's check.
- **Two lifts of the house guard** (`existing_work._apply_house`), for a house stated existing only:
  - a stair whose rooms are all marked **not** in the work area isn't altered, so BO105.10.2 to BO105.10.4 can't reach it: its passes of the stair rules the walk turns only through those sections stand again;
  - R319.1's fail for a sleeping room on a story where every room is marked not in the work area becomes needs review: Appendix BO asks escape openings of an existing basement only where it is reconfigured to create habitable space or new sleeping rooms (BO105.11).
- **Brought in** (`new_york_state/README.md`): R310.2.2, R310.3 with R310.3.1, R310.4, R310.6, R311.1, R313 (R313.1 to R313.1.2), BO102.4, BO102.5, BO105.9, BO105.12, and the definitions MECHANICAL SYSTEM and APPLIANCE, FUEL-BURNING. Every number read twice (16 pieces, 83 numbers, all agree; 5 comparisons flagged). R313.1 and R313.1.1 (a new house's ceiling heights) are labeled rules with no rule yet: listed as not checked yet. The coverage counts a rule for the one piece its id names, so the flags cover R310.3 and R311.1, the rule covers R313.1.2, and the other pieces they quote stay in the not-checked-yet line by their plain names (`section_names.yaml`): R310.2.2, R310.3.1, R310.4, R310.6, BO102.4, BO102.5 and BO105.12 (each a person's check the flags' words already give), and BO105.9 (its reach beyond the rooms marked in the work area).

## Gordium's readings

Each is shown to the architect as a reading, never as the law's answer; the City's or the architects' answer replaces it (CLAUDE.md, "Resolve before asking").

### 1. A room marked in the work area of an existing house is read as space the work creates

R313.1.2 and BO105.9 apply "Where a habitable attic or habitable space in a basement is created in an existing building" (p.97, lines 26-27) and "Where a habitable attic or habitable space is created in an existing building" (p.970, line 21). The model can't show what a room was before the work (Revit phases are a later step). So Gordium reads a room marked in the work area as one the work creates or reconfigures:
- BO103.1 WORK AREA: "That portion or portions of a building consisting of any alteration work as indicated on the construction documents" (p.967).
- BO103.1 RECONFIGURATION OF SPACE: "a change of a space from nonhabitable to habitable or from non-sleeping to sleeping" (p.966), a Level 2 alteration (BO105.1.2), the class BO105.9 sits in.
- BO105.11 uses the same words for the same job ("existing basements undergoing a reconfiguration of space to create habitable space or new sleeping rooms", p.970), and Gordium already holds a basement bedroom in the work area to R319's escape opening.

Two cases the reading doesn't settle, and the house's Appendix BO line names both as a person's check: a room **already habitable** whose ceiling the work lowers below 7 ft (BO105.3's exception: "Where the current level of safety or sanitation is proposed to be reduced, the portion altered shall conform to the requirements of this code for new construction", p.968), and a room in an **addition**, new construction held to R313.1's 7 ft (BO106.1). Both are in the same line the coordinator accepted for the "level of safety" clauses (reading 2): what the model can't show about the state before the work.

**Which stories.** The coordinator's plan named basement rooms. BO105.9 sets the same heights for habitable space created on any story, and a story is never proven a basement from the model (`model_measurement/routes/story_place.py`: "A story is never proven a basement"), so the rule reads every room marked in the work area. A room above grade the work creates (a converted porch or garage) is held to the same 6 ft 8 in by BO105.9; the attic's other questions (R316.3 and BO105.13: whether it counts as a story, sprinklers) stay out of scope.

### 2. "Maintains the level of fire and life safety protection" is one person's-check line, not a guard on every pass

BO104.1.1 (repairs: "in a manner that maintains the level of fire and life safety protection provided in the existing building", p.967) and BO105.1.3 (alterations: "Alterations shall be done in a manner that maintains the level of fire and life safety protection provided", p.968) could be read as a limit on every rule's subject, so that no pass of the Residential Code stands for an existing house. Gordium reads them as **one line a person checks** (the house's Appendix BO line says so), not a guard turning every pass:
- **BO105.3's exception** (p.968): "Where the current level of safety or sanitation is proposed to be reduced, the portion altered shall conform to the requirements of this code for new construction." Appendix BO itself says what a reduced level of safety must meet: the code for new construction. A portion that meets the code's limit (as Appendix BO modifies it) is what the appendix asks, so a pass on that limit is the appendix's answer.
- **BO105.10.2 and BO105.10.3** (p.970): an altered basement stair's headroom and landings "shall not be reduced below the existing". If BO105.1.3 already barred any reduction of an element that complies, these two sections would say nothing. They are written because the general clause doesn't do that job.
- This differs from the Building Code guard, which turns every pass on the Existing Building Code's like words (401.2, 404.1, 701.2, 704.1). That code has no exception like BO105.3's, and its own limits are drafted part by part (docs/decisions/2026-11-29_ny_existing_building_code.md).

The coordinator accepted this reading (2026-11-30); Ben can change it. The walk's header records the same reading.

### 3. Only a ceiling that is one height fails

R313.1.2's exceptions: "1. For rooms with sloped ceilings, the required floor area of the room shall have a ceiling height of not less than 5 feet (1524 mm) and not less than 50 percent of the required floor area shall have a ceiling height of not less than 6 feet 8 inches (2032 mm). 2. At beams, girders, ducts or other obstructions, the ceiling height shall be not less than 6 feet 4 inches (1930 mm) from the finished floor" (p.97, lines 30-34; BO105.9's are the same, p.970, lines 25-29). Answered by the law: a ceiling that is one height everywhere is neither sloped nor at an obstruction, so under 80 in it fails. "One height" is what is seen from the floor: the pieces at the least height cover the whole floor, each wholly at it; the slab, floors and roof above them, which the Revit reader also sends, are hidden by them (`rooms.ceiling_flat`). Where it isn't one height, which part is a beam, a duct, a dropped soffit or a slope isn't in the model, and the exception's "required floor area" is R312's (not brought in): needs review, never a fail and never a pass. A pass needs 80 in everywhere, which meets every limit R313.1.2 sets, an exception's included.

### 4. A room not marked a bedroom is never failed

R313.1.2 reaches habitable space and "Bathrooms, toilet rooms and laundry rooms" (6 ft 4 in). R202 HABITABLE SPACE: "A space in a building for living, sleeping, eating or cooking" (p.44), and the same definition goes on to say bathrooms, toilet rooms, closets, halls, storage or utility spaces are not habitable space. A sleeping room is habitable for certain; any other room may be a bathroom (76 in) or no habitable space at all, and the model has no mark for which. So under 80 in, it needs review.

### 5. The stair lift: an unaltered stair keeps its passes

BO105.10.2 and BO105.10.3 reach "existing basement stairs being altered or modified", and BO105.10.4 risers "added to an existing stair" (p.970). The work area is "any alteration work as indicated on the construction documents" (BO103.1). So a flight none of whose rooms is in the work area isn't altered. Gordium reads a flight's rooms as every room under each of its nosings (the highest floor at or below the nosing), the room at its foot (one tread back from the first nosing, at the foot's floor) and the room at its head (one tread on from the top nosing) (`model_measurement/interior/work_area.py`). Each must be found on its own floor (a nosing on the foot's floor or above it, the head on the head's floor: never a room on a story under it standing in for one not drawn) and marked not in the work area: a point over no room, a room not marked, or a flight that can't be read keeps the guard. Only for a house stated existing: not stated, the question is asked and the guard holds. The stair rules lifted are those the walk turns only through BO105.10.2 to BO105.10.4 (headroom, landings, risers and treads of a stair); the guard on an open side (BO105.10.7: a guard the building official may require) and an exterior door's landing stay turned.

Why this can't pass an altered stair: an altered stair is alteration work, so the room it stands in is in the work area; marking that room out of the work area would contradict the construction documents the mark records. Two safeguards make that hold in practice:
- **The Revit mark's words.** Gordium: Work area's tooltip said only "a space reconfigured as the construction documents show (EBCNYS 202)", the Existing Building Code's narrower work area. A stair rebuilt in a hall that isn't reconfigured could then be marked out of it, and its pass would stand (found before review; the coordinator chose to fix the words, 2026-11-30). The tooltip now says, for a house, "Yes when any alteration work is done in this room, a stair standing in it or rising from it included (Appendix BO, BO103.1)", and what a house's marks do.
- **A kept pass says what it rests on.** Its line ends: "Its rooms are marked outside the work area (Gordium: Work area), so Appendix BO's stair rules (BO105.10.2 to BO105.10.4 ...) don't reach it: this pass rests on those marks". An architect who marked a room wrongly sees it beside the pass.

### 6. The escape-opening lift: needs review, not "not applicable"

BO105.11 (p.970): "Emergency escape and rescue openings complying with Section R319 shall be provided in existing basements undergoing a reconfiguration of space to create habitable space or new sleeping rooms." R102.6.1 (p.26): "All new work shall conform to the requirements for a new structure without requiring the existing structure to comply with the requirements of this code, unless otherwise stated." So an existing sleeping room on a story no room of which is in the work area needn't be given an escape opening by this work. But the law says so only of a room lawfully built (BO102.1.2: nothing "permit[s] the continuation of existing building features which were installed in conflict with any codes or laws in effect at the time of construction", p.964) and not part of an addition (BO106.1). Neither is in the model, so R319.1's fail becomes needs review, never "not applicable". The whole story must be marked out of the work area, since a basement is the story BO105.11 reaches and a story is never proven a basement. Why this can't pass a new bedroom: it only ever turns a fail into needs review, and a new bedroom is in the work area, so its story isn't wholly out of it.

## Not in this job

- R313.1 and R313.1.1 for a new house's rooms (listed as not checked yet).
- Attics: R316.3 and BO105.13's open question.
- BO107.2.2 (a second unit's existing stair), Revit phases, and question 4.9 of `docs/questions_for_architects.md`.
- The other escape-opening rules (R319.2 to R319.4) for an existing sleeping room out of the work area: still held to a new house's limits (a fail there can be a false fail, never a false pass).
- **Smoke alarms as a counted rule:** once the Revit add-in reads Fire Alarm Devices (family instances in the model, a C# change), each sleeping room, the area outside it and each story can be counted against R310.3, and the flag becomes a rule.

## Status

Built 2026-11-30 (this PR). The test house is `test_data/interior_houses/7_existing_basement_bedroom/`, checked in three variants by `packages/design_checker/tests/test_basement_bedroom_house.py`.
