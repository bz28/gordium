# What stands in a room, and a room left out of the routes (2026-12-02)

**Purpose:** why one room Gordium can't read no longer stops every escape route on its story, what the Revit reader now walks round instead of giving up on a room, and why neither can ever pass a design it shouldn't.\
**For:** whoever changes `model_measurement/routes` (`floor.without_left_out`, `_without_left_out`), the Revit reader's obstructions (`RouteReader.StandingKinds`, `StandingProblem`, `InteriorReader.GroundRise`, `WalkedOn`), or a rule that reads a route figure; the architects, for what a figure "among the rooms read" means.\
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
- **Topography:** read from its triangles (the ground reader already has them). Under the floor everywhere over a room, nothing of it stands there. Above the floor anywhere over the room, the room is refused: ground inside a room is a modelling gap, never floor walked round.
- **Things standing on the floor:** shelving and other Generic Models, columns that don't bound the room, a railing standing alone and the newer equipment categories are sent as obstructions (fixed fixtures), as walls standing in a room already were. Two checks guard each one:
  - It must reach the floor (its lowest within 1 in). A thing hung off the floor may have a person under it: refused.
  - It must have no low open top (4 ft up or less, nothing of it over the top, a part 24 in or more across both ways). That could be a platform or a stage a person stands on: refused.
- **Slabs, ramps, stairs that aren't a Revit stair's, ground:** these are floor people stand on, so they're never walked round. The room's floor is left out, and the reason says so.
- **Sleeping rooms:** unchanged. Their floor area would count what stands in them.

**The routes (measuring):** a room not read, a room whose floor has no slab under part of it, an enclosed area with no Room and a door not read are each **left out**. They are no longer a stop on the whole story.
- The rooms read are traced among themselves, never through anything left out.
- The story's own figures stay **not measured**: travel distance, common path, exit count, room-door travel, remoteness, dead ends and door swings. A room left out may hold the most remote point or an exit's count.
- The story's `more` shows each room's travel and common path, the exits reached, and "greatest over the rooms measured" beside each part left out. These are labelled no verdict.
- Each read space's common path is sent as a **ceiling** (`bounds: at_most`), not as the measure. The rule engine (`rule_format.parts.under_bounds`) passes a limit the ceiling meets, and needs review for one it exceeds. It never fails.

## Why this can't pass a design it shouldn't

- **Taking ways away never shortens a route.** Leaving out rooms and doors only removes options. Every route found among the rooms read is at least as long as the room's true route, so its common path is a ceiling on the true one. A pass on the ceiling is a true pass. A fail on it may not be, so it needs review. `test_routes_left_out.py` pins this with a case where the true route runs through a room left out: about 2 ft true, about 45 ft read. The 30 ft limit needs review, the 75 ft limit passes, and nothing fails.
- **The story's greatest is never a verdict.** The most remote point may be in a room left out, so no story rule passes on it, however generous the limit (pinned).
- **A room cut off by what was left out** says "its way out may run through ... which isn't read": needs review, never "no route" or a fail (pinned).
- **Ceilings only where they are sound:** every exit read is a door marked an exterior exit door at the level of exit discharge (an exit room's discharge, merging or tracing needs the whole story), no exits are joined, and the room isn't taken as part of another room it serves (a reading to confirm). Otherwise, no ceiling.
- **A stop that isn't one part's own** (rooms overlapping, a passage off its rooms, a door listed twice) still stops everything on the story.
- **"No door marked as an exit"** is said only where none is marked. Where the marked ones were left out, the story says so.
- **Obstructions only lose floor where no one stands:** both reader checks above, and the shelving's footprint is its faces' exact outlines (curved faces by their hull, which PR #414 checks for hidden floor).

## Not done here

- The **count** figures (a space's exit count, the rooms passed through) are lower bounds among the rooms read; the rule engine has no "at least" ceiling yet, so they stay needs review.
- A **sloped slab** under a kitchen floor (to its drains) leaves the floor unconfirmed. Reading a gentle slope as floor would let the kitchen's exit be reached. That is a later PR: a sloped floor's length is longer than its plan, so the slope must be bounded first.
- **Room marks** (whether a room can be locked, whether a route may pass through it) are the architect's answers. Without them, a room is end-only, and a route never crosses it.
