# What stands in a room, and a room left out of the routes (2026-12-02)

**Purpose:** why one room Gordium can't read no longer stops the tracing of every escape route on its story, what the Revit reader now walks round instead of giving up on a room, and why neither can ever pass a design it shouldn't.\
**For:** whoever changes `model_measurement/routes` (`floor.without_left_out`, `_without_left_out`), the Revit reader's obstructions (`CategoryRoles`, `StandingProblem`, `InteriorReader.GroundRise`, `WalkedOn`), or a rule that reads a route figure; the architects, for what a figure "among the rooms read" means.\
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
  - It must reach the floor (its lowest within 1 in), or stand over what does. What of a thing hung off the floor is over bare floor may have a person under it: it is sent `hung`, measured both ways (solid, and taken as floor), never hidden and never walked through (GOD-14 review round 1; refusing it left most bathrooms unmeasured).
  - It must have no low open tops (any part 4 ft up or less, a ramp's sloped top too, nothing of it over them, 24 in or more across both ways taken together). That could be a platform, a stage, steps or a ramp a person stands on: refused. A standing thing with nothing of it within 80 in of the floor, or with a top higher than 4 ft over floor it doesn't stand on at a person's height (a loft or a storage mezzanine on posts, its deck in the band or above it), is refused too. A tall shelf's top is over its own shelves, so it is walked round.
  - How a top is read (merge train 8, with the curved-face PRs #339, #414 and #417): a flat face of straight edges or arcs sent with points by its outline, never smaller than the face; any other face by the hull of its points and its triangles. What covers a top is a flat face of straight edges only, all of it under 24 in above the top's lowest point (a shelf inside a cabinet; a raked stage's low end counts); with 24 in or more clear above it a person stands or sits upright on the top, a platform, refused (a stage under a canopy on a post: the train 8 to-do, the coordinator's reading, 2026-12-02). A round column's caps are what it stands on, so it is walked round; only the hair-thin tips its top and its cap leave round each other are set aside. What a deck stands on is read on its material's side: a bulging arc by the points where the polygon the add-in sends round it touches it, an arc bending into the material by the polygon round it, (which side from the loop's turn, a loop held by an odd number of loops a hole; a bending arc's centre worked from its start, exact in survey coordinates), so it is never read larger than it is; beside an arc, of the footprint or of a high top, the 24 in test is 1/8 in looser, as on main (what is set aside as a top's own ring may hold up to 1/16 in of true open floor at a rounded rim: #428 review round 6); a piece of open floor too small alone, or hugging an arc, is kept where it is joined to a piece kept through any chain of pieces sharing corners (a bite's narrow mouth) (the train 8 to-do: with the outline that holds it, a deck whose edge cut a round footprint at a slant read up to 0.4 in short). A loft's high tops are judged together, as its low tops are (a deck drawn as boards). A curved top any part of which is 4 ft up or less (a curved ramp) is judged too, unless it stands upright (a column's or a shelf's side).
- **Slabs, ramps, stairs that aren't a Revit stair's, ground:** these are floor people stand on, so they're never walked round. The room's floor is left out, and the reason says so. The one exception (GOD-14 B): a low built-in drawn as a Floor with no surface a person may stand on (every top under 24 in across one way, a shower seat or a plant shelf) is walked round like shelving; a platform, stage, landing, loft or a Floor over the whole room still leaves the floor out.
- **Sleeping rooms** (GOD-14 C): what stands in one is walked round as in any room, and so is a column or chase inside it (a hole in its outline), but its floor area would count them, so the floor is sent with `floor_area_not_read` and its floor area (R312.1's 70 sq ft) needs review. Stricter in a bedroom: a generic model or column with tops 24 in or more across both ways, at any height, may be a bunk, a loft bed or a sleeping platform, so it still leaves the floor out, and so do such things and Floor built-ins drawn as one deck a person may lie on: tops within 3 in of one height and drawn edge to edge (within 1 in in plan), at any height, in which a 24 in square, turned any way, fits (a loft bed drawn as strips, a bunk drawn as two halves: #508 review rounds 2 and 4). Gordium's reading: a sleeping deck split into pieces more than 1 in apart isn't joined, each piece judged alone; a wardrobe beside a column, or two 22 in deep wardrobes in an L, are no deck and are walked round. The square test never misses one that fits (each 1 degree turn, the tops covered by 1/2 in cells) and may count a top a little under 24 in (about 23 in): the cautious side. A bedroom is never laxer than any other room: the joined standing test every room runs (#505: Floors and low open tops under 24 in apart, at any height, 24 in or more across both ways together) runs in it too, and either test leaving the floor out leaves it out (a room that isn't a bedroom walks round a solid box 4 to 6.7 ft high, below); so does a wall standing in it (it may be two bedrooms) and a Revit stair (to a loft over it).

**The routes (measuring):** a room not read, a room whose floor has no slab under part of it, an enclosed area with no Room and a door not read are each **left out**. They are no longer a stop on the whole story.
- The rooms read are traced among themselves, never through anything left out.
- The story's own figures stay **not measured**: travel distance, common path, exit count, room-door travel, remoteness, dead ends and door swings. A room left out may hold the most remote point or an exit's count.
- The story's `more` shows each room's travel and the exit it reaches, and "greatest over the rooms measured" beside each part left out. These are labelled no verdict, and no bound either way.
- Every figure of each room stays not measured too. No figure traced this way is ever sent as a bound (see below).

## Why this can't pass a design it shouldn't

- **Nothing traced this way is a verdict.** Every route figure of the story and of its rooms stays not measured. What was traced is shown beside the reasons, for the architect and for evals.
- **Nor is it a bound, either way.** A way through a part left out may be shorter. And a door left out takes its jambs' 12-in clearance with it, so a route may run closer to the jamb than the building allows. Review round 1 found this: a room's common path read 52.7 ft among the rooms read, where its own is 53.8 ft. So an "at most" ceiling would have passed a 53 ft limit falsely. No ceiling is sent; `test_routes_left_out.py` pins it on that case.
- **The story's greatest is never a verdict.** The most remote point may be in a room left out, so no story rule passes on it, however generous the limit (pinned).
- **A room cut off among the rooms read** says "its way out may run through ... which isn't read", whatever the route code stopped with: needs review, never "no route" (pinned, round 1).
- **A stop that isn't one part's own** (rooms overlapping, a passage off its rooms, a door listed twice) still stops everything on the story.
- **"No door marked as an exit"** is said only where none is marked. Where the marked ones were left out, the story says so.
- **Obstructions only take away floor no one stands on:** both reader checks above. The shelving's footprint is its faces' exact outlines (curved faces by their hull, which PR #414 checks for hidden floor). A room with something standing in it leaves its ceilings out: a shelf's underside is never a ceiling.

## Not done here

- **A solid platform 4 to 6.7 ft high** (a box drawn as a generic model, its top over its own body, with no steps of its own lower down) is walked round: a tall cabinet's top can't be told from it yet.
- **Verdicts for the rooms read.** A sound ceiling on a room's figures would need every door left out kept as a closed opening (its jambs' rings standing), and a room's exit count and whether it is an exit measured first. Every rule reading a space's common path checks those first. That is a later PR.
- A **sloped slab** under a kitchen floor (to its drains) leaves the floor unconfirmed. Reading a gentle slope as floor would let the kitchen's exit be reached. That is a later PR: a sloped floor's length is longer than its plan, so the slope must be bounded first.
- **Room marks** (whether a room can be locked, whether a route may pass through it) are the architect's answers. Without them, a room is end-only, and a route never crosses it.
