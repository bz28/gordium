# A change in level of 1/4 in or less, walked as one floor (2026-12-06)

**Purpose:** the source and standing of Gordium's reading that a slab 1/4 in or less above a room's floor (or slab tops under it 1/4 in or less apart) is the same floor, so escape routes are walked across it: what the code says, why two documents are read together, how it is classified, and what was searched.\
**For:** whoever changes `InteriorReader.RaisedStep` (`apps/revit_addin/src/Gordium.Revit.Reading/InteriorReader.cs`), the routes' `LEVEL_READING` and `confirm_level_changes` (`packages/model_measurement/model_measurement/routes/__init__.py`) or BCNYS 1003.5's flag words (`design_checker/egress.py`, `FLAG_LEVEL_READING`); the architects, for the reading their rooms' figures stand on.\
**Kept current by:** the PR that changes the 1/4 in, how the reading is said, or replaces it with an answer from the City or the architects.

## The question

Europa round 7's New Dining (11) has a foundation slab standing 0.25 in above its floor. Before PR #433 Gordium asked "is it a step or a platform?" and left the room, and so the first floor's escape routes, out. Is a 1/4 in lip a "change in elevation" in the means of egress that BCNYS 1003.5 requires to be sloped?

## What the law says

**BCNYS 1003.5** (2025 Building Code of New York State, PDF page 311, lines 17 to 31; quoted in `regulations/jurisdictions/new_york/new_york_state_building/3_section_labels/gov.ny.building.2025.yaml`, `'1003.5'`):

> 1003.5 Elevation change. Where changes in elevation of less than 12 inches (305 mm) exist in the means of egress, sloped surfaces shall be used. Where the slope is greater than one unit vertical in 20 units horizontal (5-percent slope), ramps complying with Section 1012 shall be used. Where the difference in elevation is 6 inches (152 mm) or less, the ramp shall be equipped with either handrails or floor finish materials that contrast with adjacent floor finish materials. Exceptions: 1. Steps at exterior doors complying with Section 1010.1.4. 2. A stair with a single riser or with two risers and a tread is permitted at locations not required to be accessible by Chapter 11 where the risers and treads comply with Section 1011.5, the minimum depth of the tread is 13 inches (330 mm) and not less than one handrail complying with Section 1014 is provided within 30 inches (762 mm) of the centerline of the normal path of egress travel on the stair. 3. A step is permitted in aisles serving seating that has a difference in elevation less than 12 inches (305 mm) at locations not required to be accessible by Chapter 11, provided that the risers and treads comply with Section 1030.14 and the aisle is provided with a handrail complying with Section 1030.16. Throughout a story in a Group I-2 occupancy, any change in elevation in portions of the means of egress that serve nonambulatory persons shall be by means of a ramp or sloped walkway.

1003.5 sets no least change in elevation: read alone, any lip would need a sloped surface.

**ICC A117.1 303.2.** New York adopts ICC A117.1 as "ICC A117.1—17 with Supplement 1: Accessible and Usable Buildings and Facilities" (BCNYS 2025 Chapter 35, PDF page 719), and BCNYS 1102.1 (PDF page 362) sends accessible design to it: "Buildings and facilities shall be designed and constructed to be accessible in accordance with this code and ICC A117.1." Its Section 303 (Changes in Level) lets a change in level of 1/4 in or less be vertical (303.2), between 1/4 and 1/2 in be beveled no steeper than 1:2 (303.3), and more be ramped (303.4). A117.1's own text is not in the repo (the decision on an ICC A117.1 source is still Ben's, 2026-11-26: [ny_building_egress_all_occupancies](2026-11-23_ny_building_egress_all_occupancies.md), group 9c) and could not be read here (below). The same requirement in the 2010 ADA Standards, written to match A117.1, reads (https://www.access-board.gov/ada/, section 303.2, read 2026-12-06):

> 303.2 Vertical. Changes in level of ¼ inch (6.4 mm) high maximum shall be permitted to be vertical.

and 303.3: "Changes in level between ¼ inch (6.4 mm) high minimum and ½ inch (13 mm) high maximum shall be beveled with a slope not steeper than 1:2." A117.1—17's 303.2 is cited by its number; its exact words are to be checked against a bought copy.

**BCNYS 1010.1.6** (PDF page 324, lines 12 to 25; the same labels file) draws the same line at doors in the Building Code's own words: "Raised thresholds and floor level changes greater than 1/4 inch (6.4 mm) at doorways shall be beveled with a slope not greater than one unit vertical in two units horizontal (50-percent slope)."

## Why they are read together

1003.5 says when a change in elevation must be sloped but not how small a change counts. The Building Code answers that question in its own accessibility standard and at its own doors: A117.1 303.2 (which 1102.1 makes part of the design of every accessible building) treats 1/4 in or less as a permitted vertical change in a floor surface, needing no slope, bevel or ramp; 1010.1.6 asks for a bevel only above 1/4 in. Reading 1003.5's "changes in elevation" as larger than that keeps the code consistent: a floor that A117.1 accepts as level for a wheelchair is not one 1003.5 forbids for a person walking out. More than 1/4 in is a step (the room is left out, as before).

## How Gordium handles each part

| The law | How Gordium handles it |
|---|---|
| 1003.5's main sentence (sloped surfaces under 12 in) | A change of 1/4 in or less is walked as the same floor, said as Gordium's reading on every figure measured on that story (a pass on it needs review until confirmed); more is a step and the room is left out of the routes |
| 1003.5 exceptions 1 to 3 (steps at exterior doors, a one- or two-riser stair, steps in seating aisles) | Not read: a step over 1/4 in leaves the room out whatever exception might allow it; 1003.5's flag stays a person's check |
| 1003.5's Group I-2 sentence ("any change in elevation" serving nonambulatory persons by a ramp or sloped walkway) | Not distinguished by group: the reading is never a pass, and 1003.5's flag (shown for every building, every group) names each room walked so and says the I-2 requirement in its note, so the architect sees it beside the rule that may forbid it |
| A117.1 303.3 (1/4 to 1/2 in beveled) | Not read: over 1/4 in is a step in the model (a bevel isn't drawn); the 1/8 in allowance between sloped slab tops is drawing noise, not a change in level ([what is under a room's floor](2026-12-02_what_is_under_a_rooms_floor.md)) |
| The rise itself on a route | A route crossing the 1/4 in isn't lengthened by it; every figure on the story needs review until the reading is confirmed |

The room's one floor elevation isn't confirmed (`floor_elevation` left out), so no ceiling or sill height is measured from it ([interior description format](../interior/interior_description_format.md), `level_change_reading`).

## Classification ("Resolve before asking", CLAUDE.md)

**Strong common practice → Gordium's stated reading, shown to the architect to confirm.** It is not answered by the law: 1003.5 states no tolerance, and A117.1 and 1010.1.6 answer it only when read with 1003.5. It is shown, never hidden: 1003.5's flag says "Gordium's reading, to confirm: a change in level of 1/4 in or less is walked as the same floor, as ICC A117.1 303.2 lets it be vertical: <where>", and every figure on the story holds it. An answer from the City of Ithaca's code office or the architects (who, when, which project) replaces it.

## What was searched (2026-12-06)

- **The repo:** `grep -ri "303.2\|change in level" regulations docs`. No A117.1 text (no A117.1 source yet); BCNYS 1003.5, 1010.1.4 and 1010.1.6 quoted in the labels file; the house reading that floors within 1/2 in are one floor (`docs/interior/interior_description_format.md`, a different, Residential Code reading).
- **The Building Code itself:** the 2025 BCNYS PDF named in `sources.yaml` (sha256 729d2db7…, the same file): Chapter 35's A117.1 entry (page 719; its list of sections that cite A117.1 doesn't include 1003.5), 1102.1 (page 362).
- **A117.1's own text:** ICC's digital codes site refused (HTTP 403), and its terms forbid automated reading (`sources.yaml`), so it was not tried further. The 2010 ADA Standards' 303 was read instead (above).
- **Not searched, to do:** official interpretations of 1003.5 (New York State Department of State code interpretations, Ithaca's Board of Zoning Appeals) and IBC commentary on 1003.5: the web search service was unavailable this session (HTTP 402). If an interpretation sets another line, it replaces this reading.
