# Research: the floor 1004.5.1's 7 sq ft limit is counted over (GOD-201)

**Purpose:** the research behind how Gordium counts the most occupants 1004.5.1's increased occupant load allows, for a story and for a door: what "occupiable floor space" means, and whether the limit may be averaged over a story.\
**For:** anyone checking why a door's or a story's upper reading takes the whole floor at 7 sq ft; architects confirming the reading or answering the open question; the engineer who changes `design_checker/occupant_load.py`.\
**Kept current by:** nobody: a dated record. New research gets its own dated report; an answer from the architects or the City replaces Gordium's reading below.

Done by CLAUDE.md's "Resolve before asking" ladder. **Class** (as in `2026-10-20_architect_questions.md`): **A** =
answered by the code's own text; **B** = Gordium's reading, well sourced, shown to the architect to confirm; **C** =
genuinely unclear, an open question. BCNYS quotes are from the 2025 Building Code of New York State as Gordium stores it
(`new_york_state_building/1_source_documents/gov.ny.building.2025.pdf`); web sources were read on 2026-12-24.

## Summary

- **What "occupiable floor space" means: B.** The rooms and spaces people use, not corridors, stairs, toilets or
  closets. The phrase isn't defined, but 202's OCCUPIABLE SPACE, 1004.8's own "gross occupiable floor space" and
  other codes all point that way.
- **Whether the limit may be averaged over a story: C, open.** If it may, one room can hold more than its own area at
  7 sq ft while others hold fewer, and a door serving some of a story's rooms can carry more than those rooms' areas
  at 7.
- **What Gordium does until it is answered (never a pass under a reading still open, principle 4):** a story's most
  under the increase takes its whole floor at 7 sq ft. A door, a room others pass through, and a room on its own each
  take the most the averaging reading allows: the story's whole floor at 7, less the rooms it doesn't serve (a room:
  the other rooms) at their Table 1004.5 loads (a door serving every room: the whole floor at 7). The words beside each row say which, and that stating the design
  doesn't take the increase gives the ordinary count. Before this note a door whose rooms all have net factors took
  only its rooms' areas at 7 (GOD-201), fewer than its story's.

## 1. The law (step 1)

- **1004.5.1 Increased occupant load** (p.313): "The occupant load permitted in any building, or portion thereof, is
  permitted to be increased from that number established for the occupancies in Table 1004.5, provided that all other
  requirements of the code are met based on such modified number and the occupant load does not exceed one occupant
  per 7 square feet (0.65 m2) of occupiable floor space. Where required by the building official, an approved aisle,
  seating or fixed equipment diagram substantiating any increase in occupant load shall be submitted. Where required
  by the building official, such diagram shall be posted."
- **"Occupiable floor space" isn't defined in 202.** The nearest definitions (p.55, p.47):
  - OCCUPIABLE SPACE: "A room or enclosed space designed for human occupancy in which individuals congregate for
    amusement, educational or similar purposes or in which occupants are engaged at labor, and which is equipped with
    means of egress and light and ventilation facilities meeting the requirements of this code."
  - FLOOR AREA, NET: "The actual occupied area not including unoccupied accessory areas such as corridors, stairways,
    ramps, toilet rooms, mechanical rooms and closets."
  - FLOOR AREA, GROSS: "… within the inside perimeter of the exterior walls … without deduction for corridors,
    stairways, ramps, closets, the thickness of interior walls …".
- **1004.8** (p.313) says "one occupant per 50 square feet … of gross occupiable floor space": where the code means
  gross it says so.
- "Any building, or portion thereof", read with 1004.5's "floor area under consideration" and 1004.3 (each function's
  area "calculated independently"), applies the limit to the portion whose load is raised, without saying how big a
  portion may be.

## 2. Official interpretations (step 2)

- NY Department of State, Code Outreach Program 2020-07 (https://dos.ny.gov/2020-07-occupant-load-calculation):
  "in no instance shall the occupant load exceed 1 person per 7 square feet". Nothing on the floor it is counted over.
- No NY State or ICC official interpretation of the phrase was found.
- Florida, BOAF Informal Interpretation #8632 (2022-03-24, 2021 FBC; https://interpretations.boaf.net/view/8632, from
  the search excerpt: the page itself didn't load): the 7 sq ft limit "is not based on gross or net floor area but
  occupiable floor space". Informal and not binding.

## 3. Commentary and other places (steps 3, 4)

- ICC's 2012 IFC Code and Commentary on the same words (then 1004.2; reprinted at
  https://campusfiresafety.org/Portals/0/Documents/Code%20Corner,%20International%20Code%20Council/3-2015-ICC-Section1004.pdf):
  the 7 sq ft "should allow for sufficient occupant movement in actual fire situations"; standing space "is typically
  limited to a portion of a larger area, such as the area immediately in front of the bar … while the rest of the
  dining area would use 15 square feet". A crowding limit where people stand, judged over a space: the root of the
  open question.
- ICC 2021 public comment agenda, E9-21 (to lower the limit to 5 sq ft, disapproved 11-3; its reason says the
  commentary accepts "the ratio balances out throughout the space"):
  https://www.iccsafe.org/wp-content/uploads/IBC-Egress-2021-Group-A-2021-Group-A-Aug-13.pdf
- NYC Building Code 2022, 1004.2 ("one occupant per 5 square feet … of occupiable floor space") and 1029.18 (standing
  space "shall not encroach on the required exit facilities"):
  https://www.nyc.gov/assets/buildings/codes-pdf/cons_codes_2022/2022BC_Chapter10_EgressWBwm.pdf
- Illinois State Fire Marshal, assembly occupant load guide (March 2022) treats the "net" occupiable area as the area
  counted: https://sfm.illinois.gov/content/dam/soi/en/web/sfm/sfmdocuments/documents/calculating-occupant-loads-for-assembly-occupancies-march-2022.pdf
- California CBC 2025, Seattle 2021 and Washington (WAC 51-54A-1004) keep the IBC's words with no definition.

## 4. Classification (step 3) and what Gordium does

- **Occupiable floor space = the rooms people use: B**, from 202 OCCUPIABLE SPACE, 1004.8, NYC 1029.18, the Illinois
  guide and the Florida excerpt. Not A: the phrase isn't defined.
- **Averaging over a story: C** (below). Until it is answered, Gordium takes the figure no open reading exceeds, so
  no pass rests on a reading still open (principle 4):
  - a story at its whole floor at 7 sq ft (`parts.py` READING_QUESTIONS `occupant_load_increase_floor`);
  - a room on its own at the larger of its own area at 7 and the story's whole floor at 7 less the other rooms at
    their Table 1004.5 loads (review round 2 of #677: a room rule such as 1006.2.1's one exit for 49 or fewer read
    its own area at 7, 426.4 for room A, while its only door carried 940.3);
  - a door, and a room others pass through, at the larger of (a) its rooms, each at the larger of its table load and
    its area at 7, with the whole floor outside every room at 7, and (b) the averaging bound: the story's whole floor
    at 7 less the rooms it doesn't serve at their Table 1004.5 loads (`occupant_load_increase_averaged`, said beside
    the row where it decides). Example (the test library floor, 7,000 sq ft, rooms A and B of 2,985 sq ft each at 50
    net): door ab serving room A only reads up to 1,000 − 59.7 = 940.3, not (2,985 + 1,030) / 7 = 573.6.

  Review round 1 of #677 found that an earlier draft took (a) alone and called it an upper bound: under averaging it
  isn't one (door ab: 573.6 against 940.3), so a door rule could have passed on it. The cost of (b) is that a door
  serving part of a story reads high until the building states whether the design takes the increase; stating it
  doesn't gives the ordinary Table 1004.5 count.
- Where the floor outside the rooms isn't known (no story outline, rooms outside it, overlapping or on no story), a
  door whose rooms may take the increase gets no most: needs review, saying why.

## 5. Still open: the question for the architects or the City

"When a design uses BCNYS 1004.5.1 to raise its occupant load above the table, the cap is one person per 7 sq ft of
'occupiable floor space'. (1) Do you measure that over the rooms people use only, leaving out corridors, stairs,
toilets and closets, or over the whole floor? (2) Does the cap apply to each room on its own, or can a story be
averaged, so that one room holds more than its own area / 7 while the others hold fewer?

What we searched: the code has no definition of the phrase. NY DOS's 2020-07 bulletin only restates the 7 sq ft.
ICC's commentary says the cap allows 'sufficient occupant movement' and that denser standing areas are 'a portion of a
larger area'. A Florida informal opinion says it is neither gross nor net. NYC's code keeps standing space off exit
paths.

Until you answer, Gordium counts the story at up to its whole floor / 7, and each door (and each room others pass
through, and each room on its own) at up to the story's whole floor / 7 less the rooms it doesn't serve at their
table loads: the most any reading allows. Stating that the design doesn't take the increase gives the ordinary
count."
