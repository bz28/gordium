# Twelve-unit apartment building (480 Floral Ave, City of Ithaca, R-3a)

Gordium's own test building, drawn in Revit the way a careful architect would draw it, so we can count how few
questions Gordium still asks of a well-drawn model and see what it still fails to read. **Not a real project**: the
lot is real (tax parcel 500700-99.-1-9), the building is ours. Built, marked and checked in Revit 2027.4 on 2026-11-29,
and again on 2026-12-21 ("Re-saved 2026-12-21" below).

## The files

| File | What it is | Made by |
|---|---|---|
| `lot.yaml` | The lot: the State tax map's outline, its local frame (x along Floral Ave), ground levels, where the building sits | the site lookup, 2026-11-29 |
| `revit_build_data.json` | What the add-in draws: walls with typed Fire Ratings, doors (types rated, swing set), windows, 60 rooms, floors with stairwell openings, 4 component stairs, the lot, spot grades, a Toposolid | `apps/revit_addin/tools/evals/make_twelve_unit_building.py` |
| `eval_marks.yaml` | Every Gordium mark the architect sets, with why | the same script |
| `revit_check_site_request.json` | What Check my project sent the checker from the marked model | the add-in (Revit 2027.4), re-saved 2026-12-21 |
| `broken_face_wall.json` | One wall's faces as the 2026-11-29 reader sent them (finding 9), kept so the eval still pins that a broken face sends zoning to review | the 2026-11-29 request |
| `expected.yaml` | The measured egress rules worked by hand (the truth), beside what Gordium answered | by hand |

`apps/revit_addin/tools/tests/test_twelve_unit_building.py` checks the plan draws what it says (every opening in its
wall, every bit of floor in one room, the stairs in their enclosures). `test_twelve_unit_eval.py` checks the answer
against `expected.yaml`: no false pass among its hand-worked rules, each rule as recorded, and the planted door and riser
mistakes caught once the stair rooms are read (the planted 30.75 ft dead ends stay at needs review: 1020.5 binds only where
more than one exit is required, and Table 1006.3.4(1) may allow one here, the citation audit, GOD-156).

To build it again (Revit closed, `revit.lock` taken): the Building Code eval's steps in
[the runbook, section 8](../../../../../docs/revit/windows_trial_runbook.md#8-the-new-york-eval), with
`$n = "twelve_unit_apartment"`. The build draws 93 walls, 60 doors (each swinging as the data says), 33 windows, 4
floors, 4 stairs, 60 rooms all enclosed, with nothing failed (rebuilt in Revit 2027.4 at review round 3 with the
build's later checks: each floor's area with its stairwell openings exact, each stair's widths, landings and warnings,
the Toposolid's top). The committed check request is from the 2026-12-21 build of today's data ("Re-saved 2026-12-21");
until then it was the first build's marked model (again since the stair rooms are read: "What the pane showed"), whose
data differs from today's only in three
lot corners left out of the Toposolid (each within 1 ft of the line between its neighbours; the build's check of the Toposolid's top caught Revit dropping one,
the rear jog, the highest; it checks only the top), far from the building and outside every place Gordium reads the ground.

## Re-saved 2026-12-21 (GOD-105)

The committed request was the first build's, checked on 2026-11-29 by the add-in of that day. On 2026-12-21 the model
was built, marked and checked again in Revit 2027.4 with that day's add-in (protocol 1.4), so the request is what
today's reader sends. The build was the same: 93 walls, 60 doors, 33 windows, 4 floors, 4 stairs, 60 rooms all
enclosed, nothing failed. `eval_marks.yaml` gained what a careful architect would state and the first marking left out:

- **Stair 1's door out (D22) marked an exterior exit door at discharge.** It is Stair 1's own door straight outside from
  its Level 1 floor landing. With it, Stair 1 traces to its door out (README finding 12), so Level 1's exit count, exit
  separation (Gordium 0.769 of the diagonal, 0.7745 by hand: both well over the 1/3 needed), corridor dead ends and bedrooms' reach to two exits are measured again and
  pass. Levels 2 and 3 still wait on Stair 2, which empties into the Level 1 corridor (BCNYS 1028.2 exception 1, not
  credited yet): their rows stay in review, never a pass.
- **The address and the place** (`Gordium: Address`, and `Gordium: Place` as Look up writes it once the City's parcel
  map finds the lot). Today's add-in checks the City's zoning only for a lot placed that way (Ben, 2026-12-08), never
  from the address's words.
- **The type of construction (V-A)**, which Tables 504.4 and 506.2 read.
- **The building checklist**: each "does it have X?" line answered as the building is (no fire-rated glazing, no
  elevators, no shafts or floor openings, no exit passageways ...), and four "this house has none" ticks (basements,
  ramps, alternating tread devices, ship's ladders).

Today's reader also sends each face cut in two by openings as two faces (finding 9), so every wall is a closed solid
as sent: the checker measures the front, side and rear yards at the hand-worked figures and finds them within the
limits, without the eval's old stand-in split. The pane still shows them to review, not complying: "21 objects
touching the building isn't measured" with it, and a porch or deck would be part of the building (§325-18A). So the zoning summary below keeps 3 complying; the 13th row to review that left is the
accessory buildings, which don't apply (the lot has none).

What moved, checked by today's checker on both requests (keyed by rule and element name, since a rebuild gives every
element a new id):

| | 2026-11-29 request | 2026-12-21 request |
|---|---|---|
| Egress | 3 do not comply · 626 to review · 320 comply | 3 do not comply · 381 to review · 430 comply |
| Zoning | 13 need review · 3 comply | 12 need review · 3 comply |

198 results went from "needs review" to "doesn't apply", each resting on a checklist answer or a "none" tick stated in
the marks (never a pass). 110 went from "needs review" to "complies": the swing of 57 doors, Level 1's spaces' exit
remoteness (36: 18 of its spaces newly comply under each of 1007.1.1 and 1007.1.2), 7 bedrooms' escape openings (1031.2), Tables 504.4 and 506.2 (6, from the construction type), Level
1's exit count and exit separation (Table 1006.3.4(1), 1007.1.1: 2), and Level 1's corridor dead ends (1020.5) and its
spaces through intervening spaces (1016.2), one each. None moved away from a pass, and none of the hand-worked rules
reads kinder than its truth (`test_twelve_unit_eval.py`).

## The building

Three stories (Levels at 0, 10 and 20 ft, roof at 30 ft), 73.5 x 59 ft, Group R-2, NFPA 13R, Type V-A. Four
apartments a story off a 5 ft double-loaded corridor; two enclosed U stairs (16 x 8 ft, 18 risers of 6 2/3 in, 11 in
treads, 45 in flights); an entrance at each end of the Level 1 corridor. Ratings typed in Revit: exterior, stair and
corridor walls 1 hr; stair doors 60 min; unit entry doors 20 min. Every bedroom has a 36 x 60 in casement at a 24 in
sill. Lot: 25,152 sq ft in R-3a (12 units need 12,750), coverage 17%, every yard met with 2 ft to spare.

**Three mistakes were planted; two remain:** (1) Stair 2 sits 30.75 ft from the corridor's east end, a dead end on Levels 2 and 3
(1020.5: 20 ft; 50 ft only with NFPA 13, not 13R; but the citation audit, GOD-156, found it isn't a mistake: 1020.5 limits
dead ends only where more than one exit is required, and with 4 units a story, 13R and escape openings Table 1006.3.4(1)
permits a single exit, so Gordium says needs review there, never a fail); (2) Stair 2's Level 3 door is a 32 in leaf, 29.5 in clear
(1010.1.1: 32 in); (3) Stair 2 from Level 2 to Level 3 has 7.5 in risers (1011.5.2: 7 in). No door swings the wrong
way for the code: every door here serves fewer than 50 people, so 1010.1.2.1 doesn't ask any to swing with egress.
**One mistake we didn't plant**, found in review: Stair 2's Level 1 door swings into the 5 ft corridor and, open 90
degrees, takes about 12 in of the corridor's required 36 in (1005.7.1 allows 7). Gordium leaves 1005.7.1 to a person
(it doesn't measure a door's encroachment yet), so it says needs review: `expected.yaml`, `whole_building`. **And a
second:** Level 3's floor landing of each stair is open at its edge over the flight below (about 9.4 ft down), with no
guard drawn, and the 6 in well between each stair's flights is open at the landings (1015.2, 1015.4). Gordium
leaves 1015.2 to a person (the model shows guards, never the open sides that need one), and its 1015.3 and 1015.4
rows need review. **And two more** (review round 3): Level 1's
entrances and Stair 1's outside door swing out over ground 6 in below the floor with no landing (1010.1.4: the same
level on both sides, unless the door doesn't swing over the lower landing), which Gordium leaves to a person; and the
22 windows on Levels 2 and 3 have 24 in sills with no fall-prevention device stated (1015.8): every window's row
needs review (no frame is sent, so no sill is measured, and no device is stated). A careful architect's drawing still had four mistakes we didn't plant: each is in `expected.yaml`.

**Marks set** (as a careful architect would): each room's Sleeping room, Use, Can be locked, Pass through, Function
(Residential on bedrooms and living rooms) and Unit; each corridor's Corridor rating minutes (60); each door type's
clear opening, Operation and Leaves; each door's Hardware; Exit on the stair doors, the two entrances and Stair 1's door out (D22, since 2026-12-21); Escape
opening and Operation on bedroom windows (Operation on the others); and 75 Project Information facts (since 2026-12-21: address, place, zone, use,
stories, occupancy R-2, NFPA 13R, 13R heights within limits, new building, all dwelling units, the many "this
building has none" answers, these are all the stairs and guards, the Toposolid is the finished ground...). **Not set:**
Stream within 20 ft (not ours to say in the architect's place), each window type's clear opening (the trial's marks
request can't stamp a window's), and Top rail is handrail on the railing type (the marks request can't find a
railing). Nothing a careful architect wouldn't know.

## What the pane showed

**Since the stair rooms are read** (finding 1, fixed; the model checked again in Revit 2027.4 on 2026-11-29, the
committed request that check's): the check's summary line reads **Egress: 4 do not comply · 565 to review · 403
comply** (Zoning unchanged: 13 need review · 3 comply · 1 not checked in this release). The four that don't comply are
the three mistakes planted then (the dead end on Levels 2 and 3, since found not to be a 1020.5 violation, GOD-156; the 29.5 in
door, the 7.5 in risers of the planted flight's second run), each with its hand-worked figure. Each story's exit separation is measured (0.389 and 0.391 of the
diagonal on Levels 2 and 3, as hand-worked), and so is the travel on Levels 2 and 3 (57.6 ft). The check took about 3
minutes on the trial laptop, every silence of the checker 15 s. (Since merge train 2, the same request's dead ends,
exit separation and travel need review: no stair is traced to its door out, finding 12.)

Before (the first build's request), from the checker's answer (the pane's own code, `tools/pane_renders --audit`):
**0 fail · 1052 need review (582 need something from you, 470 for you to confirm against the code) · 8 not checked
yet · 199 comply · 353 don't apply.** Its groups: answer 2 questions; mark 10 kinds of element (164 results); fix 274
things in the model (345); get a survey (1); measure 8 things by hand (406); 48 decisions the code leaves to you
(80); check the design against 44 code sections (394).

**The questions it still asks** (Project Information): only "Is a stream or inlet within 20 ft of the lot?" and its
distance (§325-26), which we chose not to answer. Before we set Home occupation, Accessory dwelling unit and Rooms let
for profit (zoning facts an architect knows), it asked 9.

## What Gordium settled itself

The Building Code governs (Group R-2); 903.2.8 (sprinklers) complies; corridor ratings (Table 1020.2) comply from each corridor's
Corridor rating minutes mark (60; the walls are typed 1 hr too, but the rule reads the mark); 59 door widths and all 60
door heights comply from the stamped clear openings; three of the four stairs' second flights read their 6 2/3 in
risers and comply (the planted one reads 7.5 in and fails), and all four read their 11 in treads and comply; and since
the stair rooms are read, the 5 stair rooms' common paths (Table 1006.2.1) comply; since the 2026-12-21 re-save all 60
doors' swings (1010.1.2.1) comply, and on Level 1, Stair 1 traced to its door out, the exit count and exit separation
(1006.3.4.1, 1007.1.1), the corridor's dead ends (1020.5) and the bedrooms' escape opening rule (1031.2) comply; its
travel (1017.2, finding 1) and its other spaces' common paths (Table 1006.2.1: an assembly use not ruled out, some
occupant loads left to a person) need review. On Levels 2 and 3 all of those need review while Stair 2 isn't traced
(finding 12; they complied, the planted dead ends failed, before merge train 2; they are since found not to be a 1020.5 violation, GOD-156).
**No false pass**
among the 18 measured egress rules and
the 1005.7.1 flag worked by hand in `expected.yaml` (the answer's other rows weren't worked by hand; the reviewers'
spot checks of its other passes, panic hardware and the zoning rows, found them right).

## What it failed to read (each with what would have told it)

1. **Fixed: a room with a stair in it is read.** It wasn't (`InteriorReader`: "something stands inside its outline
   without bounding it (Stairs)"), so the six stair rooms were unread, no story's escape routes were measured, and
   none of the three planted mistakes was caught. Now a Revit stair, and the railings on it, standing in a room that
   isn't a sleeping room is the room's own stair: its footprint in the room's 80 in band a fixed obstruction (as a
   wall standing in a room is), the opening in an upper floor the stair comes up through confirmed as a stairwell and
   taken out of the floor, the room's ceilings left out (a flight's underside is no room's ceiling). All three planted
   mistakes fail with the hand-worked figures (dead end 30.75 ft, since found not to be a 1020.5 violation, GOD-156; 29.5 in, 7.5 in; separation 0.389 and 0.391 of the
   diagonal; travel 57.6 ft by Gordium, about 55 by hand), the figures the stand-in (the six floors given by hand)
   gave before. Level 1's travel figure still isn't measured: behind each stair's landing (3 ft 9 in deep, Revit's
   automatic landing) a 3 in slot runs down to the floor, closed in by the landing and the walls, and no walk reaches
   it (the route code's `walk_shut`); so 1017.2 needs review on Level 1 (1006.3.4.1 passes there since the 2026-12-21
   re-save: three exits, no single-exit limit to meet), and so does Stair 2's Level 1
   room's common path (S2-1, not itself an exit: Stair 2 discharges through the corridor; S1-1, an exit enclosure,
   complies as one with its common path not measured).
2. **Fixed: a stair with a landing has its sides and headroom read.** They were left out ("its runs, landings and
   supports together can't be told apart") on every U stair. Revit gives each run and landing as its own element, and
   the stair element's geometry is exactly theirs, face for face (87 faces: its runs' 36 and 35 and its landing's 16),
   so each part is now read as itself. With that, a side is the wall faces of one plane together (the enclosure's walls
   stand one a story), the railing along the well is the flight's handrail on its open side (so the guards stay
   unread: it may be a guard), a railing Revit runs round the landing and up the next flight is judged over this
   flight's plan alone, the next stair's railing over a flight is read as any solid, and so is the Toposolid whose box
   reaches over it; 1011.3's stretch one tread depth past the bottom riser is read overhead too. Each second flight's
   width (45 in) and headroom (8 ft 6 3/4 in to 9 ft) comply. The handrails still aren't sent: Top rail is handrail
   isn't set on the railing type (the trial's marks request can't reach a railing type); the sides are read all the
   same, since the railings stand wholly at or under handrail height.
3. **Fixed: each stair's first flight is read.** The landing's top reaches 3/4 in back over the flight's last tread
   (Revit's run type "3/4 in Nosing": the run's sloped riser meets the landing's top there), which left the top nosing
   unread; now the landing's front edge, the foremost projection 1011.5.2 measures to, is the top nosing where it is
   exact (flat, square across the run, over the tread's whole width), and the drawn treads are still checked against
   the typed depth: every tread reads 11 in. On Level 1 the Toposolid's top, 6 in down, meets the floor slab's
   underside: a top wholly under a slab is under it, never a second floor at the foot. Risers and treads are read on
   all 8 flights (the planted stair's first flight fails at 7.5 in, as hand-worked), the first flights' widths too,
   and every flight's nosings let each room's "holds a stair" be read, so 1023.2 is not applicable in the 51 rooms
   holding none. The first flights' headroom still needs review: the stair door's frame stands 1 in proud of the wall
   face and 3 in into the stretch one tread depth past the bottom riser, from the floor up, and something standing
   across the line there is never read as overhead.
4. **Fixed: a Toposolid's box over the rooms no longer leaves their ceilings unread.** The lot slopes up behind the
   building, so the ground's box was over 36 rooms ("Toposolid is over it, in a category Gordium doesn't read"),
   though the ground is below every floor. The ground is now passed over where its top over the room's plan is at or
   under the floor (then nothing of it is over the floor); ground over the floor anywhere there, or a curved top over
   the room, still leaves the ceilings out. Each room's ceilings are read but the six stair rooms' (a flight's
   underside is no room's ceiling: finding 1).
5. **Fixed in this PR:** Gordium's own spot-grade markers (Generic Models) stopped every stair being read; and the
   trial's marks request couldn't write a whole-number mark (Corridor rating minutes, Leaves).
6. **Asked a stated fact again** (the second check, before Rooms let for profit was set): the lot-area row asked
   for the dwelling units and whether it is a conversion, both stated, beside the rooms let for profit it lacked. With
   all three set (the committed request) it asks nothing more.
7. **A door's occupant load wasn't measured** (fixed since: `routes/serves.py` finds the rooms whose egress may, and
   must, pass through each door, and `design_checker/occupant_load.py` adds their loads), so 1010.1.2.1 needed
   review on 53 of the 60 doors (all 60 before the stair rooms were read) although none serves 50. Those 53 then
   needed review for a stated reason: ramps, alternating tread devices and ship's ladders weren't ruled out, so one
   might stand in any room and another story's occupants pass through every door. The 2026-12-21 re-save's marks rule
   them out, so every door's load is bounded: each serves at most about 42 at its upper reading, under 50, but D22,
   Stair 1's door out (about 63), which swings with egress; all 60 swings comply
   (`test_with_every_flight_read_each_doors_load_is_its_rooms_and_none_serves_50`).
8. **1023.2** read 2 hr and left a 1 hr enclosure (all a building under four stories needs) to a person (fixed since:
   it asks 2 hr only where four stories or more may connect, `stories_connected_most`: the model's levels holding
   rooms where every level holds rooms or is marked Gordium: Not a story, or the stated stories above grade plane with
   Gordium: This house has no basements and ... no habitable attics ticked. Here the Roof level holds nothing and
   isn't marked, and only the no-basements tick is set (since the 2026-12-21 re-save; no habitable attics isn't), so
   the stories connected aren't known; and even once they are, the floors'
   ratings, which 1023.2 also asks the enclosure to match, aren't read: never a pass at 1 hr yet; `test_1023_2_asks_one_hour...`); and while
   any flight's nosings are unread it reviews every room of the building (57 rows) as possibly holding a stair. The
   top story's stair rooms and corridor (and Level 1's Stair 2) carry no wall ratings at all: the reader can't tell
   the roof from a ceiling's level, so 1023.2 can't be settled on Level 3 even once the stair rooms are read.
9. **The building's outline wasn't read for zoning** (a reader bug, fixed since in `ElementReader.Regions`): every
   zoning row that measures the building (stories, height, coverage, front, side and rear yards, eaves into yards,
   accessory buildings: 8 rows) needs review because "a building isn't a closed solid" for 32 walls of the two wall
   types. Where a door's opening cuts a wall's foot in two, Revit gives that face as one face of two loops side by
   side; the reader sent the larger as the outline and the other as its hole (a hole outside its outline), so the
   wall's foot lost a piece and enclosed no volume. The model was right; the reader was wrong. It now sends each such
   loop as its own face. With the request's faces split so (`expected.yaml`, `zoning`), the front, side and rear yards
   pass at the hand-worked 12.08, 7.77 and 155.42, and 34.93 ft, and the building's area is 4,337.375 sq ft (its
   exterior doors' frames stand 1 in out of the walls); coverage
   still waits on a survey of the lot, and height, stories and eaves on the grade plane; the eighth, accessory
   buildings, doesn't apply (the lot has none). The request re-saved on 2026-12-21 is what the fixed reader sends; the
   old shape stays pinned (`broken_face_wall.json`, one wall's faces as the old reader sent them: the eval's
   `_faces_joined` sends the 8 rows to review, never a pass).
10. **The common path stopped short inside a dead end** (fixed since: decision 5 of
   `docs/decisions/2026-11-20_route_measurement.md`, amended 2026-11-29, "a dead end is one path"): unit x02's
   entry is in the dead end east of Stair 2 on the corridor's south wall, so its routes to the two stairs part a few
   degrees apart just inside the corridor, and Gordium ended the common path there: 34.7 ft for its bedroom 1, where
   the law (202, "separate and distinct access to two exits") runs it to Stair 2's door, about 45 ft. It now gives
   45.5 (x03's 46.0), its routes 12 in clear of every corner. No false pass here (125 ft), but a unit across a long
   dead end near the limit could have passed.
11. **Wording:** the four Stair rows read "Gordium stair 6.667" x 11" (run 1 of 2)" (the stair type's name): which
   stair isn't said; before the stair rooms were read, the cause card "Mark the exit count in the model (102 results)"
   asked for a mark that doesn't exist (the cause was finding 1).
12. **Until the 2026-12-21 re-save no stair was traced to its door out, so every figure that routes to an exit needed
   review; since then Stair 1 is (D22 marked), and Levels 2 and 3 still wait on Stair 2** (since PR #345 met
   the stair rooms read, merge train 2026-11-30, for Levels 2 and 3's bedrooms' escape opening rule (1031.2); on every
   story and for every routed figure since PR #355, merge train 2): a stair counts as an exit only where it is traced,
   story by story, to its own door out (an exterior exit door at the level of exit discharge, marked or, since PR #357,
   derived where the model shows it for certain). Stair 1's door out on Level 1 (D22) is sent with its sides (STAIR 1
   and the outside) but isn't marked an exterior exit door, and the request states no ground (its grade: source none),
   so #357 derives nothing; Stair 2 discharges through the corridor (1028.2 allows it for half the interior exit
   stairways, but a corridor is never traced as a stair's own). So neither stair is traced. On every
   story the exit count, the travel, the exit separation, the common paths and the bedrooms' reach to two exits are
   withheld, and no corridor's dead ends are worked out (an untraced stair's door ends none): 1006.3.4.1, 1007.1.1,
   1017.2, 1020.5, Table 1006.2.1 (all but the 5 stair rooms) and 1031.2 need review. The planted 30.75 ft dead ends
   need review, never a pass, and stay at needs review once the stairs trace (1020.5 binds only where more than one exit
   is required, and Table 1006.3.4(1) may allow one here: the citation audit, GOD-156): Stair 1 traces on every level once D22 is marked
   Gordium: Exit (or derived: #357 asks the stated ground within 1/2 in of the stair room's floor, and here the ground
   is 6 in lower), which brings Level 1's figures back; Stair 2, and so Levels 2 and 3's, waits on crediting 1028.2
   exception 1 (checked by the merge's review: with D22 marked, only Levels 2 and 3 stay at needs review). Cautious, never a pass; each bedroom has a casement, but the escape openings aren't read
   yet.

Among the rules worked by hand, no answer was wrong in the sense of a false pass or a false failure; every difference
from the truth is Gordium being more cautious, for the reasons above.
