# What stands in a room, and a room left out of the routes (2026-12-02)

**Purpose:** why one room Gordium can't read no longer stops the tracing of every escape route on its story, what the Revit reader now walks round instead of giving up on a room, and why neither can ever pass a design it shouldn't.\
**For:** whoever changes `model_measurement/routes` (`floor.solid`, `_solid_withheld`, `floor.without_left_out`, `_without_left_out`), the Revit reader's obstructions (`RouteReader.StandingKinds`, `StandingProblem`, `InteriorReader.GroundRise`, `WalkedOn`), or a rule that reads a route figure; the architects, for what a figure "among the rooms read" means.\
**Kept current by:** the PR that changes what is left out of a story's routes, or what the reader walks round.

## The problem

On Europa (a restaurant, 2026-12-02), no escape route was traced on the first floor, so its exits, travel distance (the architect's 114 ft) and exit count couldn't be checked. The causes, from the read:

| Cause | Rooms |
|---|---|
| The site's one Topography surface (an old mesh, which Revit can't cut to a room's band) reaches over the whole building, so "what stands on its floor isn't given" | 11 |
| Shelving drawn as Generic Models standing in the room | 3 |
| A floor slab or foundation slab standing inside the room above its floor | 4 |
| An inner boundary loop outside the room's outline | 1 |
| Enclosed areas with no Room, floors with no slab under part of them, doors not read | 7 areas, 4 rooms, 5 doors |

And any one of these stopped **every** route on the story.

## What Gordium does now

**The reader (Revit):**
- **Topography:** read from its triangles (the ground reader already has them). Under the floor everywhere over a room, or over the 80 in headroom everywhere (a basement under a lawn with no building pad), nothing of it is in the room's way. Above the floor anywhere over the room, the room is refused: ground inside a room is a modelling gap, never floor walked round.
- **Things standing on the floor:** shelving and other Generic Models, columns that don't bound the room, a railing standing alone and the newer equipment categories are sent as obstructions (fixed fixtures), as walls standing in a room already were. Two checks guard each one:
  - It must reach the floor (its lowest within 1 in). A thing hung off the floor may have a person under it: refused.
  - It must have no low open tops (any part 4 ft up or less, a ramp's sloped top too, nothing of it over them, 24 in or more across both ways taken together). That could be a platform, a stage, steps or a ramp a person stands on: refused. A standing thing with nothing of it within 80 in of the floor, or with a top higher than 4 ft over floor it doesn't stand on at a person's height (a loft or a storage mezzanine on posts, its deck in the band or above it), is refused too. A tall shelf's top is over its own shelves, so it is walked round.
  - How a top is read (merge train 8, with the curved-face PRs #339, #414 and #417): a flat face of straight edges or arcs sent with points by its outline, never smaller than the face; any other face by the hull of its points and its triangles. What covers a top is a flat face of straight edges only, all of it under 24 in above the top's lowest point (a shelf inside a cabinet; a raked stage's low end counts); with 24 in or more clear above it a person stands or sits upright on the top, a platform, refused (a stage under a canopy on a post: the train 8 to-do, the coordinator's reading, 2026-12-02). A round column's caps are what it stands on, so it is walked round; only the hair-thin tips its top and its cap leave round each other are set aside. What a deck stands on is read on its material's side: a bulging arc by the points where the polygon the add-in sends round it touches it, an arc bending into the material by the polygon round it, (which side from the loop's turn, a loop held by an odd number of loops a hole; a bending arc's centre worked from its start, exact in survey coordinates), so it is never read larger than it is; beside an arc, of the footprint or of a high top, the 24 in test is 1/8 in looser, as on main (what is set aside as a top's own ring may hold up to 1/16 in of true open floor at a rounded rim: #428 review round 6); a piece of open floor too small alone, or hugging an arc, is kept where it is joined to a piece kept through any chain of pieces sharing corners (a bite's narrow mouth) (the train 8 to-do: with the outline that holds it, a deck whose edge cut a round footprint at a slant read up to 0.4 in short). A loft's high tops are judged together, as its low tops are (a deck drawn as boards). A curved top any part of which is 4 ft up or less (a curved ramp) is judged too, unless it stands upright (a column's or a shelf's side).
- **Slabs, ramps, stairs that aren't a Revit stair's, ground:** these are floor people stand on, so they're never walked round. The room's floor is left out, and the reason says so.
- **Sleeping rooms:** unchanged. Their floor area would count what stands in them.

**The routes (measuring):** a room not read, a room whose floor has no slab under part of it, an enclosed area with no Room and a door not read are each **left out**. They are no longer a stop on the whole story.
- The rooms read are traced among themselves, never through anything left out.
- The story's own figures stay **not measured**: travel distance, common path, exit count, room-door travel, remoteness, dead ends and door swings. A room left out may hold the most remote point or an exit's count.
- The story's `more` shows each room's travel and the exit it reaches, and "greatest over the rooms measured" beside each part left out. These are labelled no verdict, and no bound either way.
- Every figure of each room stays not measured too. No figure traced this way is ever sent as a bound (see below).

### GOD-14 (2026-12-16): the room left out is taken as solid

Before, the deleting tracing above was all Gordium did, so one room it couldn't read still turned every route row of its floor into "needs review" (the four-unit apartment: one room, 20 results). Now (`floor.solid`, `routes._solid_withheld`) a room or space left out is taken as **solid**: an obstacle no route enters. Its doors are kept as closed recesses on the sides read, each with its jambs' 12-in rings, exactly as a door into a room no route crosses always was. So the 52.7 ft of round 1 is now read as 53.8 ft, as when the room is read (pinned in `test_routes_solid.py`).

Why each figure is sound:
- **Never shorter than the real one.** Every route on the solid story is a route of the real story: a zone is only ever its own rooms, its door halves on its own side and their jambs, and no opening joins a part left out. The real routes may also cross the part, or reach an exit in it, which can only make them shorter. So a figure taken round the part is the most the real one can be (a ceiling): a pass on an "at most" limit holds, a fail doesn't prove anything.
- **Exact where no route can cross it.** Where every part left out is a room stated end-only (sleeping, an end-only use, lockable, or pass_through false, read from its own marks), no route of anyone's crosses it, as for any end-only room read. Then each other room's figures are exactly its own, so a fail is as sound as a pass. The exceptions: a closet, storeroom or toilet with a door onto the part, a room whose every opening is a door onto the part or into such a closet (a closet off a closet), and any room that reaches no exit among the rooms read. Their way out may run through the part (decision 1a), so their figures aren't known, never an exit count of 0 (review round 1 of #498).
- **Otherwise a ceiling only.** Where a route may cross the part (or an enclosed area with no Room, which may be anything), a space's common path is sent as a ceiling (`bounds`, which `rule_format.parts.under_bounds` reads: a verdict only where every value up to it gives the same one). Its exit count stands only where every door and opening of it reaches an exit among the rooms read and none is onto the part (more floor never takes a route away). Everything else of it needs review, naming the part. Its corridors' dead ends need review too.
- **The story's own figures never.** Travel, common path, exit count, room-door travel, remoteness and travel in a sleeping room may have their farthest point, or an exit, in the part left out. They stay not measured, the reason naming it, either way.

When the solid reading is refused (nothing measured, as before): a stop that isn't one part's own; a door left out whose own geometry isn't read (its jambs aren't known); an opening with no door onto the part (the corners at its ends are rings the solid floor lacks); a door marked an exit onto the part or into it (an exit room joined through it may be one exit with another); a part that may be a vestibule beside an exit room (two stairs through it may be one exit, `_vestibules`); or the solid story with no exit. Review round 1 of #498 added: the vestibule search follows openings as well as doors (and, after the live eval, refuses only where the part's group could be a vestibule under `_vestibules`' own test: every room of it a corridor, lobby or closet, or a part left out that may be one, touching an exit room; a closet left out off a bedroom no longer refuses the whole story); exit rooms the solid story joins otherwise than the whole story does (whatever a part left out may join, the exits counted round it aren't known); a door kept closed whose side is neither a room read nor one of the story's own parts left out (an enclosed space given on another level: nothing of it was checked, even where another part is left out); and nothing but doors left out. A room with no door or opening at all keeps its true exit count of 0, as on a story read whole (review round 2). A figure the routes refused as reaching no exit, on any room of such a story, names the part instead of saying "no route" (the live eval of #498: a bedroom whose way out runs through the living room left out).

Doors' sides are worked as before (not known on that story). **Occupant loads** stay each room's own only, never the space's, on every room of the story: a part left out has no routes, so whose egress passes through which room (1004.2) isn't known. Review round 1 of #498 found a kitchen's load given as 5.0 where a closet not read, egressing through it, makes it 5.4. Marking only the rooms beside the part would miss an enclosed area with no Room (it may be anything) and a chain behind a closet; the whole story keeps the loads exactly as they were before the solid reading, and the route figures, the point of GOD-14, are unaffected.

## Why this can't pass a design it shouldn't

(The deleting tracing, still shown where the solid reading is refused. The solid reading's own argument is above.)

- **Nothing traced this way is a verdict.** Every route figure of the story and of its rooms stays not measured. What was traced is shown beside the reasons, for the architect and for evals.
- **Nor is it a bound, either way.** A way through a part left out may be shorter. And a door left out takes its jambs' 12-in clearance with it, so a route may run closer to the jamb than the building allows. Review round 1 found this: a room's common path read 52.7 ft among the rooms read, where its own is 53.8 ft. So an "at most" ceiling would have passed a 53 ft limit falsely. No ceiling is sent; `test_routes_left_out.py` pins it on that case.
- **The story's greatest is never a verdict.** The most remote point may be in a room left out, so no story rule passes on it, however generous the limit (pinned).
- **A room cut off among the rooms read** says "its way out may run through ... which isn't read", whatever the route code stopped with: needs review, never "no route" (pinned, round 1).
- **A stop that isn't one part's own** (rooms overlapping, a passage off its rooms, a door listed twice) still stops everything on the story.
- **"No door marked as an exit"** is said only where none is marked. Where the marked ones were left out, the story says so.
- **Obstructions only take away floor no one stands on:** both reader checks above. The shelving's footprint is its faces' exact outlines (curved faces by their hull, which PR #414 checks for hidden floor). A room with something standing in it leaves its ceilings out: a shelf's underside is never a ceiling.

## Not done here

- **A solid platform 4 to 6.7 ft high** (a box drawn as a generic model, its top over its own body, with no steps of its own lower down) is walked round: a tall cabinet's top can't be told from it yet.
- **Loads round the part:** each room's occupant load stays its own only on the whole story with a part left out (by design, above). Giving the rooms whose 1004.2 load can't include the part's occupants their space load is a later PR.
- **Verdicts for the rooms read:** done in GOD-14 (above). Still to do: a story figure that fails for sure (the rooms read already exceed the limit where no route crosses the part) needs a floor ("at least") beside `bounds`; the doors' sides and loads on such a story; the remoteness ratio where the part's outline is read (an unconfirmed floor).
- A **sloped slab** under a kitchen floor (to its drains) leaves the floor unconfirmed. Reading a gentle slope as floor would let the kitchen's exit be reached. That is a later PR: a sloped floor's length is longer than its plan, so the slope must be bounded first.
- **Room marks** (whether a room can be locked, whether a route may pass through it) are the architect's answers. Without them, a room is end-only, and a route never crosses it.
