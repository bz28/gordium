# Twelve-unit apartment building (480 Floral Ave, City of Ithaca, R-3a)

Gordium's own test building, drawn in Revit the way a careful architect would draw it, so we can count how few
questions Gordium still asks of a well-drawn model and see what it still fails to read. **Not a real project**: the
lot is real (tax parcel 500700-99.-1-9), the building is ours. Built, marked and checked in Revit 2027.4 on 2026-11-29.

## The files

| File | What it is | Made by |
|---|---|---|
| `lot.yaml` | The lot: the State tax map's outline, its local frame (x along Floral Ave), ground levels, where the building sits | the site lookup, 2026-11-29 |
| `revit_build_data.json` | What the add-in draws: walls with typed Fire Ratings, doors (types rated, swing set), windows, 60 rooms, floors with stairwell openings, 4 component stairs, the lot, spot grades, a Toposolid | `apps/revit_addin/tools/evals/make_twelve_unit_building.py` |
| `eval_marks.yaml` | Every Gordium mark the architect sets, with why | the same script |
| `revit_check_site_request.json` | What Check my project sent the checker from the marked model | the add-in (Revit 2027.4) |
| `expected.yaml` | The measured egress rules worked by hand (the truth), beside what Gordium answered | by hand |

`apps/revit_addin/tools/tests/test_twelve_unit_building.py` checks the plan draws what it says (every opening in its
wall, every bit of floor in one room, the stairs in their enclosures). `test_twelve_unit_eval.py` checks the answer
against `expected.yaml`: no false pass among its hand-worked rules, each rule as recorded, and the planted mistakes caught once the stair
rooms are read.

To build it again (Revit closed, `revit.lock` taken): the Building Code eval's steps in
[the runbook, section 8](../../../../../docs/revit/windows_trial_runbook.md#8-the-new-york-eval), with
`$n = "twelve_unit_apartment"`. The build draws 93 walls, 60 doors (each swinging as the data says), 33 windows, 4
floors, 4 stairs, 60 rooms all enclosed, with nothing failed (rebuilt in Revit 2027.4 at review round 3 with the
build's later checks: each floor's area with its stairwell openings exact, each stair's widths, landings and warnings,
the Toposolid's top). The committed check request is from the first build; the rebuild's data differs only in three
lot corners left out of the Toposolid (each within 1 ft of the line between its neighbours; the build's check of the Toposolid's top caught Revit dropping one,
the rear jog, the highest; it checks only the top), far from the building and outside every place Gordium reads the ground.

## The building

Three stories (Levels at 0, 10 and 20 ft, roof at 30 ft), 73.5 x 59 ft, Group R-2, NFPA 13R, Type V-A. Four
apartments a story off a 5 ft double-loaded corridor; two enclosed U stairs (16 x 8 ft, 18 risers of 6 2/3 in, 11 in
treads, 45 in flights); an entrance at each end of the Level 1 corridor. Ratings typed in Revit: exterior, stair and
corridor walls 1 hr; stair doors 60 min; unit entry doors 20 min. Every bedroom has a 36 x 60 in casement at a 24 in
sill. Lot: 25,152 sq ft in R-3a (12 units need 12,750), coverage 17%, every yard met with 2 ft to spare.

**Three planted mistakes:** (1) Stair 2 sits 30.75 ft from the corridor's east end, a dead end on Levels 2 and 3
(1020.5: 20 ft; 50 ft only with NFPA 13, not 13R); (2) Stair 2's Level 3 door is a 32 in leaf, 29.5 in clear
(1010.1.1: 32 in); (3) Stair 2 from Level 2 to Level 3 has 7.5 in risers (1011.5.2: 7 in). No door swings the wrong
way for the code: every door here serves fewer than 50 people, so 1010.1.2.1 doesn't ask any to swing with egress.
**One mistake we didn't plant**, found in review: Stair 2's Level 1 door swings into the 5 ft corridor and, open 90
degrees, takes about 12 in of the corridor's required 36 in (1005.7.1 allows 7). Gordium leaves 1005.7.1 to a person
(it doesn't measure a door's encroachment yet), so it says needs review: `expected.yaml`, `whole_building`. **And a
second:** Level 3's floor landing of each stair is open at its edge over the flight below (about 9.4 ft down), with no
guard drawn, and the 6 in well between each stair's flights is open at the landings (1015.2, 1015.4). No rule of
Gordium's reads guards under the Building Code yet, so it isn't checked. **And two more** (review round 3): Level 1's
entrances and Stair 1's outside door swing out over ground 6 in below the floor with no landing (1010.1.4: the same
level on both sides, unless the door doesn't swing over the lower landing), which Gordium leaves to a person; and the
22 windows on Levels 2 and 3 have 24 in sills with no fall-prevention device stated (1015.8), which Gordium doesn't
check. A careful architect's drawing still had four mistakes we didn't plant: each is in `expected.yaml`.

**Marks set** (as a careful architect would): each room's Sleeping room, Use, Can be locked, Pass through, Function
(Residential on bedrooms and living rooms) and Unit; each corridor's Corridor rating minutes (60); each door type's
clear opening, Operation and Leaves; each door's Hardware; Exit on the stair doors and the two entrances; Escape
opening and Operation on bedroom windows (Operation on the others); and 48 Project Information facts (zone, use,
stories, occupancy R-2, NFPA 13R, 13R heights within limits, new building, all dwelling units, the many "this
building has none" answers, these are all the stairs and guards, the Toposolid is the finished ground...). **Not set:**
Stream within 20 ft (not ours to say in the architect's place), each window type's clear opening (the trial's marks
request can't stamp a window's), and Top rail is handrail on the railing type (the marks request can't find a
railing). Nothing a careful architect wouldn't know.

## What the pane showed

From the checker's answer to the request (the pane's own code, `tools/pane_renders --audit`):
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
risers and comply (the planted one reads 7.5 in and needs review until its room is read), and all four read their
11 in treads and comply. **No false pass** among the 18 measured egress rules and
the 1005.7.1 flag worked by hand in `expected.yaml` (the answer's other rows weren't worked by hand; the reviewers'
spot checks of its other passes, panic hardware and the zoning rows, found them right).

## What it failed to read (each with what would have told it)

1. **A room with a stair in it isn't read** (`InteriorReader`: "something stands inside its outline without bounding
   it (Stairs)"). Every stair enclosure holds its stair, so the six stair rooms are unread, so **no story's escape
   routes are measured**: exit count, exit separation, travel distance, common path, dead ends, door swing, escape
   openings all need review, and so do the planted dead end, the planted door (whether it opens to a closet under 10
   sq ft needs that room) and the planted riser (whether the stair is in an exit enclosure needs that room). Nothing
   passes that shouldn't, but **none of the three planted mistakes is caught**. Revit holds what's needed: the stair is
   a component stair inside the room, which could be read as an obstruction (as a wall standing in a room already
   is). With the stair rooms' floors given (`expected.yaml`, `if_stair_rooms_read`), Gordium fails all three planted
   mistakes on Levels 2 and 3 with the hand-worked figures (dead end 30.75 ft, 29.5 in, 7.5 in; separation 0.389 and
   0.391 of the diagonal; travel 57.6 ft by Gordium, about 55 by hand). Level 1 stays unmeasured: Stair 1's outside door's sides weren't sent.
2. **A stair with a landing has its sides and headroom left out** ("its runs, landings and supports together can't be
   told apart"): every U stair, so stair width, headroom and handrails need review on all 8 flights. Revit gives each
   run and landing as its own element (`GetStairsRuns`, `GetStairsLandings`).
3. **Each stair's first flight isn't read**: the landing's 3/4 in nosing (Revit's default run type) reaches back over
   the flight's last tread; on Level 1 the Toposolid under the slab is also read as a second floor at the foot. So
   risers and treads are read on 4 of 8 flights, and the planted stair's first flight is unread.
4. **A Toposolid's box over the rooms** (the lot slopes up behind the building) leaves the ceilings of 36 rooms unread
   ("Toposolid is over it, in a category Gordium doesn't read"), though the ground is below every floor.
5. **Fixed in this PR:** Gordium's own spot-grade markers (Generic Models) stopped every stair being read; and the
   trial's marks request couldn't write a whole-number mark (Corridor rating minutes, Leaves).
6. **Asked a stated fact again** (the second check, before Rooms let for profit was set): the lot-area row asked
   for the dwelling units and whether it is a conversion, both stated, beside the rooms let for profit it lacked. With
   all three set (the committed request) it asks nothing more.
7. **A door's occupant load isn't measured**, so 1010.1.2.1 needs review on all 60 doors although none serves 50.
8. **1023.2** read 2 hr and left a 1 hr enclosure (all a building under four stories needs) to a person (fixed since:
   it asks 2 hr only where four stories or more may connect, `stories_connected_most`: the model's levels holding
   rooms where every level holds rooms or is marked Gordium: Not a story, or the stated stories above grade plane with
   Gordium: This house has no basements and ... no habitable attics ticked. Here the Roof level holds nothing and
   isn't marked, and neither tick is set, so the stories connected aren't known; and even once they are, the floors'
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
   buildings, doesn't apply (the lot has none). The committed request is
   re-recorded at the next Revit build.
10. **The common path stopped short inside a dead end** (fixed since: decision 5 of
   `docs/decisions/2026-11-20_route_measurement.md`, amended 2026-11-29, "a dead end is one path"): unit x02's
   entry is in the dead end east of Stair 2 on the corridor's south wall, so its routes to the two stairs part a few
   degrees apart just inside the corridor, and Gordium ended the common path there: 34.7 ft for its bedroom 1, where
   the law (202, "separate and distinct access to two exits") runs it to Stair 2's door, about 45 ft. It now gives
   45.5 (x03's 46.0), its routes 12 in clear of every corner. No false pass here (125 ft), but a unit across a long
   dead end near the limit could have passed.
11. **Wording:** the four Stair rows read "Gordium stair 6.667" x 11" (run 1 of 2)" (the stair type's name): which
   stair isn't said; the cause card "Mark the exit count in the model (102 results)" asks for a mark that doesn't
   exist (the cause is finding 1).

Among the rules worked by hand, no answer was wrong in the sense of a false pass or a false failure; every difference
from the truth is Gordium being more cautious, for the reasons above.
