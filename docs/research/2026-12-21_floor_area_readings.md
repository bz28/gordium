# Research: the two floor-area readings (gross vs net occupant load; a story's area face)

**Purpose:** the research behind how Gordium measures floor area for the Building Code: (1) a gross-factor occupant load (Table 1004.5) of a story, and of one room or apartment; (2) a story's building area for Table 506.2. Done by CLAUDE.md's "Resolve before asking" ladder (the law, then official interpretations, then commentary, then other places), each question classified.\
**For:** anyone checking why Gordium counts occupants and measures story areas the way it does; architects reviewing a reading; the engineer who changes `design_checker/occupant_load.py` or `model_measurement/routes/areas.py`.\
**Kept current by:** nobody: a dated record. New research gets its own dated report. What Gordium does with it is recorded in the decisions it updates (below).

**Class** (as in `2026-10-20_architect_questions.md`): **A** = answered by the code's own text; **B** = Gordium's
reading, well sourced, shown to the architect to confirm; **C** = genuinely unclear, an open question.

BCNYS quotes are from the 2025 Building Code of New York State as Gordium stores it
(`new_york_state_building/1_source_documents/gov.ny.building.2025.pdf`); page numbers are that PDF's pages. Commentary
is ICC's *IBC Code and Commentary*, which Gordium doesn't hold: its words are quoted from where code users quote them,
named with each quote (so they are second-hand, and say so).

## Summary

| Question | Class | Gordium's answer |
|---|---|---|
| 1a. A story's occupant load under a gross factor (and every rule that counts a whole story: its exits, its stairs' capacity, a corridor serving the story) | **A** with one gross factor and no net-factor rooms; **B** with net-factor rooms beside it (Gordium's conservative reading, shown to confirm); **C** with two gross factors (1c) | The story's whole gross floor area inside its exterior walls, corridors, stairs, closets, toilets and walls included, divided by the factor; with net-factor rooms, those rooms' own areas taken out and counted at their own factor, everything left (their walls and the corridors included) at the gross factor |
| 1b. One room's or one apartment's own occupant load under a gross factor (a space's exits and remoteness, its own door) | **B** | A room: its own area inside its walls. An apartment: everything inside its enclosing walls (to their inside face), its interior walls, closets, bathrooms and own hallway included, which is more than the sum of its rooms. Not grossed up by a share of the building's corridors and stairs: Gordium's reading, shown to confirm |
| 1c. Two gross factors on one story sharing a corridor | **C**, with a safe default | The shared area at the denser of the two factors (more people): never fewer people than any split gives, so no question is sent (built in GOD-140; until then the checker splits it in proportion to the rooms' areas) |
| 2. A story's building area (202 AREA, BUILDING; Table 506.2): to the inside or the outside face of the exterior walls | **B** | The inside face: Gordium's reading, shown to confirm, with the outside-face figure shown beside it |
| 3. A storage room's area (508.2.3's accessory-occupancy 10 percent): inside its walls or to their outer faces | **C** | Still open: not researched here; both readings stay, the less favourable governs |

Decided 2026-12-21 (the orchestrator, under Ben's delegation: CLAUDE.md's rule that a strong-practice reading becomes
Gordium's stated reading, shown to confirm): 1a's B case, 1b and 2 as above; nothing goes to the architects.

## What Gordium did before this research

- **Occupant load** (Nov 23 decision, `docs/decisions/2026-11-23_ny_building_egress_all_occupancies.md`, section
  group 3; `design_checker/occupant_load.py`): a room with a gross factor gets two readings, its own area / factor
  (`room_area`), and that area grossed up by the story's share of what no net room holds
  (`grossed_up_or_increased`), passing only where both pass. The upper reading also carries 1004.5.1's increase (one
  occupant per 7 sq ft) unless the building states it takes none.
- **Story area** (`docs/decisions/2026-11-20_route_measurement.md`, decision 8 and open question 3;
  `model_measurement/routes/areas.py`): two readings, inside the exterior walls and to their outer faces, the less
  favourable governing.

**How many rows these readings decide today** (main at a0673868e, the committed check requests run locally,
2026-12-21): on the twelve-unit apartment, 69 rows name the occupant-load reading and 6 the story-area one; on the
four-unit, 126 name the story-area one. **None of them is decided by the reading alone.** Every one waits first on
something else: the twelve-unit's exits and common paths (its stairs not yet traced), the four-unit's occupancy group,
the twelve-unit's construction type, and the net floor area of 508.2.3 (stating R-2 and Type VB on the four-unit
leaves 2 story-area rows, both waiting on the net floor area). The two readings sit on the same side of every limit
those rows compare: a twelve-unit bedroom holds 0.72 or 0.99 occupants, a story 15.2 or 21.0, and a story's area is
4,205 or 4,336.5 sq ft. A row names the reading anyway because the checker can't finish trying every value of an
unmeasured number (`rule_format/parts.py`, `_waits`), so it says the question to be safe (words only, never a result).

The readings matter on a building near a limit. A 3,000 sq ft apartment (its outline) in a sprinklered building holds
3,000 / 200 = 15 occupants on its own area (one exit allowed, its common path within 125 ft: Table 1006.2.1's R-2
limit is 20 with a sprinkler system, `general.bc_table_1006_2_1_r2`). Add a share of the story's corridors, stairs and
walls of 40 percent of the unit's area and it holds 3,000 × 1.4 / 200 = 21 before any 1004.5.1 increase (two exits
needed). A story whose exterior walls
are 3 percent of its outside area can be inside Table 506.2's limit at the inside face and over it at the outside face.

## 1. Occupant load: gross area, and whose

### The law (step 1: the whole law)

- 1004.5 (p.311 to 312): "For areas without fixed seating, the occupant load shall be not less than that number determined by
  dividing the floor area under consideration by the occupant load factor assigned to the function of the space as
  set forth in Table 1004.5."
- 202 (p.47): "FLOOR AREA, GROSS. The floor area within the inside perimeter of the exterior walls of the building
  under consideration, exclusive of vent shafts and courts, without deduction for corridors, stairways, ramps,
  closets, the thickness of interior walls, columns or other features. … The gross floor area shall not include
  shafts with no openings or interior courts."
- 202 (p.47): "FLOOR AREA, NET. The actual occupied area not including unoccupied accessory areas such as corridors,
  stairways, ramps, toilet rooms, mechanical rooms and closets."
- 1004.2 (p.311): "Where the path of egress travel includes intervening rooms, areas or spaces, cumulative occupant
  loads shall be determined in accordance with this section." 1004.2.1 adds to a room the loads of rooms whose
  occupants "egress from one or more rooms, areas or spaces through others" (quoted in
  `docs/decisions/2026-11-26_occupant_load_upper_bound.md`).
- 1004.5.1 (p.313): the occupant load "is permitted to be increased … provided that … the occupant load does not exceed
  one occupant per 7 square feet": a choice the design makes, settled by a stated fact, not by this research.
- Table 1004.5's residential row is "Residential 200 gross"; the table doesn't say how a gross area is shared among
  rooms.
- 1004.3 (p.311): "Where an area under consideration contains multiple functions having different occupant load
  factors, the design occupant load for such area shall be based on the floor area of each function calculated
  independently." It doesn't say where the walls between functions, or a corridor they share, are counted.
- Background only (what drawings show, not how area is measured): the model code's 107.2.3 (2021 IBC, as quoted on
  thebuildingcodeforum.com, 2024-11-27, below) asks the drawings to "designate the number of occupants to be
  accommodated on every floor, and in all rooms and spaces" in occupancies "other than … Groups R-2, R-3, and I-1".
  New York replaces Chapter 1 with its own administration rules (not checked); nothing below rests on it.

### Official interpretations (step 2)

New York State Department of State, Division of Building Standards and Codes, searched 2026-12-21:
- Code interpretations listed for the 2020 cycle (3: 2024-01, 2022-02, 2022-01) and the 2025 cycle (energy code
  ones): none on floor area or occupant load. The older Code Interpretation 2010-01 (a take-out food shop's occupant
  load) applies Table 1004.1.2's factors room by room but doesn't address gross area
  (https://dos.ny.gov/system/files/documents/2019/10/codeinterp201001.pdf).
- Code Outreach Program 2020-07, "Occupant Load Calculation" (2020-07-02,
  https://dos.ny.gov/system/files/documents/2021/05/2020-07-02_cop_occupancy-load-calculation.pdf): points to Section
  1004 and Table 1004.5 and says "The occupant load of every space should be calculated in direct coordination with the
  authority having jurisdiction"; nothing on gross vs net or how a gross area is shared.
- The DOS site was under maintenance during the search, so its full list wasn't read: not exhaustive.
- No Ithaca record on it was found.

### Commentary and practice (step 3)

- ICC Commentary on FLOOR AREA, GROSS (2021 IBC Commentary, as quoted by Tim Mailloux on thebuildingcodeforum.com,
  "Two story volumes and gross floor area", 2022-11-10): "Gross floor area is that area measured within the perimeter
  formed by the inside surface of the exterior walls. The area of all occupiable and non occupiable spaces, including
  mechanical and elevator shafts, toilet rooms, closets and mechanical equipment rooms, are included in the gross
  floor area".
- ICC Commentary on FLOOR AREA, NET (as quoted by Tim Mailloux, "Calculating Net Area", 2021-11-19): "Net floor area is
  typically measured between inside faces of walls within a room."
- Practice, a whole floor (thebuildingcodeforum.com, "Calculating Gross Occupancy Load", 2024-11-27 to 2024-12-10,
  https://www.thebuildingcodeforum.com/forum/threads/calculating-gross-occupancy-load.37225/): asked whether a gross
  factor applies to the floor's whole gross area as one (option 1) or room by room (option 2), every answer said
  option 1 is what the code intends ("The code and commentary do not allow any reductions for gross takeoff except for
  exterior walls, vent shafts and interior courts", Blazer); two added that some jurisdictions require room-by-room
  counts (arwat23, brokenkeys), each room at its own area. Nobody grossed a single room up by a share of the
  corridors.
- Practice, one apartment (RLGA, "Occupancy load in renovation", 2018-08-20,
  https://www.thebuildingcodeforum.com/forum/threads/occupancy-load-in-renovation.23685/): "Table 1006.2.1 would apply
  to each dwelling unit, indicating that each dwelling unit is permited to have a single exit/exit access doorway if
  the unit is 2,000 sq. ft. or less": the unit's own area at 200 gross, nothing added for the building's corridors.
  (Written under the model code's earlier R-2 limit of 10 occupants; New York's 2025 table allows 20 with a sprinkler
  system, but the way the unit's area is counted is the point here.)
- Practice, residential corridors (RLGA, "Occupancy load for Hotel (r-1)", 2014-06-25): "The 1:200 applies to the
  residential portions (including the corridor, since it is a gross area factor)": the corridor counts in the story's
  total.

### Classification (step 3) and what Gordium does

- **1a, a story's load: A, answered by the law, only where the story has one gross factor and no net-factor
  rooms.** 1004.5 divides "the floor area under consideration" by the factor, and for a gross factor that area is, by
  definition, everything inside the exterior walls "without deduction for corridors, stairways, ramps, closets, the
  thickness of interior walls". So such a story's people are its gross floor area / the factor.
  **With net-factor rooms beside it: B, Gordium's conservative reading, shown to confirm.** 1004.3 (p.311) says
  "Where an area under consideration contains multiple functions having different occupant load factors, the design
  occupant load for such area shall be based on the floor area of each function calculated independently", but not
  who gets the net rooms' walls or a shared corridor. Gordium takes the net-factor rooms' own areas out at their own
  factor and counts everything left, their walls and the corridors included, at the gross factor: (the story's gross
  floor area − the net rooms' areas) / the gross factor, the most people that split can give. With one gross factor,
  that is Gordium's gross-up (its upper reading before 1004.5.1's increase) summed over the story.
  **With two gross factors: C** (1c).

  In every case, the lower
  reading (the rooms only) undercounts the story and is dropped for a story's total and for anything the whole story
  uses (its exits, a stair's or exit door's capacity, a corridor serving the story). A row that needed review because
  the rooms-only count passed and the whole count failed now fails where the whole count, before any 1004.5.1
  increase, fails; where only the increase fails it (the building not stating it takes none), it still needs review
  until the increase is stated. Stricter, never a false pass.
- **1b, one room's or apartment's own load: B, Gordium's reading, shown to confirm.** A single room: its own area
  inside its walls. An apartment: everything inside its enclosing walls, to their inside face, with everything a gross
  area takes in: its interior walls ("the thickness of interior walls"), closets, bathrooms and own hallway. That is
  more than the sum of its rooms' outlines, and more than today's room-by-room count, which gives a closet or toilet
  with no function stated no occupants (`occupant_load.py`, SUPPORT_USES). So an apartment's own area has to be
  measured from the unit's own outline; a sum of its rooms under-counts it, and is never its own area.
  **Today an apartment drawn as several rooms has no load of its own checked**: Table 1006.2.1's rule reads each
  space, and a space is one room (an apartment drawn as one room, as on the four-unit sample, is checked as that
  space). Nor is a room's grossed-up count a
  safe ceiling for an apartment: it spreads the story's leftover area by one ratio, and a closet or toilet with no
  function gets none (a unit of 3,000 sq ft of rooms and 1,200 of its own closets, baths, hall and walls, at a story
  share of 1.2: 15 on its rooms, 18 grossed up, 21 on its outline). So until an apartment's outline is measured
  (GOD-167), its own load must be a true upper bound or needs review: for example, as a door's bound is (`occupant_load.py`,
  `_door_bounds`), each of its rooms at its own upper reading (its own factor, net or gross, and at least one occupant per 7 sq ft where 1004.5.1's
  increase isn't ruled out), plus the whole leftover area of every story the apartment is on at the smallest gross
  factor among its rooms, or at 7 sq ft per occupant where that increase isn't ruled out. A unit on two stories is one space: 1006.3.4's
  condition 5, p.317, "Individual single-story or multistory dwelling units", with its criterion 5.1, "The dwelling
  unit complies with Section 1006.2.1 as a space with one means of egress" (a condition for a single exit, not an
  exception). The leftover is the story's gross floor area less its rooms that have a factor of their own (a closet or
  toilet with no function stated stays in it, as in `_door_bounds`: in the unit above, at least 15 + 1,200 / 200 = 21, the story's leftover holding the unit's own
  1,200 sq ft and whatever else of the story lies outside every room with a factor), so the bound holds only while every room
  lies inside the story's measured outline; a room drawn outside it shrinks the leftover, and the bound then needs
  review (a door's bound doesn't check this yet). Why: the gross definition speaks of "the building under consideration", not of a room, and gives no rule for sharing it out; 1004.2
  adds to a room only the people who leave through it, and the people the corridors' area stands for don't leave
  through a bedroom's door; practice counts each apartment, and each room where a room count is asked, at its own area
  (above). Not class A: New York's text doesn't say it in words, and no New
  York interpretation was found. Shown to the architect on every row it decides, with the grossed-up figure beside it.
- **1c, two gross factors sharing a corridor: C, with a safe default.** Nothing says how a shared corridor is split
  between, say, residential (200 gross) and accessory storage (300 gross). Gordium is to count the area outside every
  room at the denser factor: more people than any split gives, so it never passes a story a split would fail. Today's
  checker doesn't yet: it shares that area among the gross rooms in proportion to their areas, each at its own factor
  (`occupant_load.py`, the story's upper reading), which can give fewer people on such a story (always where the
  1004.5.1 increase is stated not taken; with it, where a net room's factor is under 7, such as standing space at 5);
  GOD-140 changes it, whether or not the increase is taken (a
  door's bound already uses the denser factor). Rare in the buildings Gordium checks; not sent to the architects (the
  default can only make a row stricter).
- **The 1004.5.1 increase** isn't part of this question: it is the design's choice, stated (`occupant_load_increased`).
  It stays a reading of its own until stated.

## 2. A story's building area: the inside or the outside face

### The law (step 1)

- 202 (p.33): "[BG] AREA, BUILDING. The area included within surrounding exterior walls, or exterior walls and fire
  walls, exclusive of vent shafts and courts. Areas of the building not provided with surrounding walls shall be
  included in the building area if such areas are included within the horizontal projection of the roof or floor
  above."
- It doesn't say which face. Beside it, FLOOR AREA, GROSS (p.47) says "within the inside perimeter of the exterior
  walls", and FIRE AREA (p.45) "enclosed and bounded by fire walls, fire barriers, exterior walls": neither settles
  AREA, BUILDING, whose words differ from both.
- 506.2 and 506.2.1 (the rulebook's quotes, `5_building_code_rules/drafted/general/chapter_05.yaml`) use the story's
  building area against Table 506.2 and Equation 5-1, and say nothing more about measuring it.

### Official interpretations (step 2)

- New York: none found (the same search as above).
- Oregon Building Codes Division, Statewide Code Interpretation No. 05-02, "Establishing Allowable Area" (issued
  2005-11-19, last updated 2025-10-01, legally binding in Oregon,
  https://www.oregon.gov/bcd/codes-stand/Documents/interp-05-02-estallowablearea.pdf): "For the purposes of determining
  allowable area in Sections 503 and 506 of the OSSC, is the 'footprint' of the building established by measuring from
  the inside face of the exterior walls? Yes", on the same definition word for word: "The intent of the definition is
  to determine the usable area of the building." Another state's code (step 4 on the ladder), but an official
  interpretation of identical model-code words.

### Commentary (step 3)

- ICC Commentary on AREA, BUILDING, 2009 IBC (as quoted by cda on thebuildingcodeforum.com, "Building Area Calcs",
  2015-03-18) and 2021 IBC (as quoted by Yankee Chronicler, "Gross Floor Area Calculations", 2023-12-20, and in
  "Building Area vs Fire Area", 2025-06-02): "A building area is the 'footprint' of the building; that is, the area
  measured within the perimeter formed by the inside surface of the exterior walls."
- ICC's *2012 IBC Handbook* (its pages on building area, https://media.iccsafe.org/news/eNews/2014v11n12/2012_ibc_handbook_23-24.pdf)
  describes the area "included within the surrounding exterior walls" and open-sided areas, without naming a face.

### Classification and what Gordium does

- **B, Gordium's reading, shown to confirm: the inside face.** ICC's own commentary, in two editions, says so in words,
  and Oregon's binding interpretation of the same words agrees; nothing found says the outside face. Not class A: the
  New York text is silent and commentary isn't law. A story's area for Table 506.2 is the inner outline's area
  (`story_outlines[].inner`); the outside-face figure (`outer`) is shown beside it on every row it decides, so an
  architect whose building department measures to the outside face sees the difference (3 percent on the twelve-unit:
  4,205 vs 4,336.5 sq ft).
- Covered areas with no walls stay as they are: a stated fact (`unwalled_covered_areas`), since the definition adds
  them and the model's outlines don't show them.

## 3. Still open: a storage room's area

The second half of route-measurement open question 3: is an accessory storage room's area (508.2.3, Gordium's
`general.bc_508_2_3_accessory_area`, the accessory occupancies' 10 percent of a story) measured inside its walls or to
their outer faces? Not researched here (outside T7's two questions). It stays open: both readings
(`accessory_area_face`), the less favourable governing (decision 8). Today its rows also wait on the story's net floor
area (T5 in the Dec 21 proposal).

## 4. What changes, and where

- This note (PR for GOD-139). `docs/decisions/2026-11-20_route_measurement.md` decision 8 and open question 3, and the
  Nov 23 decision's occupant-load line, now point here.
- The checker (GOD-140, a separate PR): 1a, 1b, 1c's default and 2 as above, each "Gordium's reading, to confirm"
  where class B, and the 1004.5.1 increase as a reading of its own.
- The wording (GOD-141, a separate PR): a row names an open reading only where the reading could decide it.
