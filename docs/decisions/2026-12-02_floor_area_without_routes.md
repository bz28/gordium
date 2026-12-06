# A room's floor area, whatever its escape routes (2026-12-02)

**Purpose:** why Gordium now measures each room's floor area even where it can't measure the story's escape routes, where that area comes from, and the checks that keep it from ever passing a design it shouldn't.\
**For:** whoever changes `model_measurement/routes/_floor_area`, `design_checker/occupant_load.py`, the Revit reader's `area_outline`, or a rule that reads a floor area or an occupant load; the architects, for what Gordium's figures mean.\
**Kept current by:** the PR that changes where a room's area comes from, or adds a rule that more floor area could make kinder.

## The problem

The first live check of a real permit model (Europa, a restaurant, 2026-12-02) gave every room "floor area: Gordium doesn't measure this yet". So no occupant load was worked out (BCNYS 1004.5, Table 1004.5), even with each room's function marked. The architect's notes give 82 people on the first floor and 40 on the second, and Gordium couldn't compare.

Two things were in the way:
1. **The area was only measured with the routes.** A room's area came from the same reading as the story's escape routes. One thing on a story that stops the routes (an enclosed area with no Room, shelving standing in a room, a stair) left every room on that story with no area.
2. **The Revit reader left the room's outline out** wherever something stands inside the room without bounding it (shelving, a wall, a slab edge, a stair). That matters for routes (a route can't walk through shelving), not for the room's area.

## What Gordium does now

- **Area from the outline, whatever the routes.** `space_floor_area` is the room's outline at its finished wall faces: the routes' own outline (`floor`) where given, else `area_outline`, which the Revit reader now sends even where it leaves `floor` out.
- **Finish faces, whatever the project setting.** The reader asks Revit for the boundary at the wall finish (`SpatialElementBoundaryLocation.Finish`), not the project's Area and Volume Computations choice (finish, centre or core). Gordium never uses Revit's own Room Area. Finish is the tightest of Revit's choices and matches the code's net floor area (BCNYS 202).
- **Never less floor than the room has.** A column or chase inside the room isn't taken off, nor anything standing in it. A curved wall (whose chord would cut the area short), a loop that isn't one simple outline, a loop outside the outline, or a Room that is unplaced, not enclosed or redundant: no area, so needs review, never 0.
- **What the routes used to rule out is ruled out in the occupant load:**
  - *Whose exit path runs through a room* (1004.2: a closet or storeroom served through it adds its load) is known only from the routes. Where they aren't measured, the room's own load is said ("its own occupant load is 40.0 (600 sq ft / 15 net)") and counted in its story's, but never given as the room's load a rule reads.
  - *Whether a room is itself an exit* (a stair enclosure, which holds no load) is the routes' too. A room with no function whose routes aren't measured is left open, never asked for a function as if that alone were missing.
  - *An enclosed area with no Room* is already a "maybe" space with no area, so its story's load and the story's floor-area ceiling stay open.
- **The story's total** is the rooms' own loads added (1004.2.3 adds no other story's). Where a gross-function room's share of the story isn't known (no story outline), the lower figure is said beside the reason and never given as a value.

## Why more area is safe: the rule walk

An outline that may hold a column overstates a room's area a little, so it overstates its occupants. That is safe only where more area never makes a rule kinder. `rule_format/tests/test_area_never_kinder.py` walks every rule of the New York Building Code, the Existing Building Code and Maine's book that reads a floor area or an occupant load. On each worked example it raises the area and the loads step by step across every number the rule names. The result may only stay the same or get stricter.

The one family where more is kinder is listed and pinned: NFPA 101's day-care load "not less than" one per 35 sq ft (16.1.7.1, 17.1.7.1). It checks a story's load against its day-care net area, which is measured only where every room on the story is read with its `floor`. The two figures then come from the same outlines and rise together (`model_measurement/tests/test_routes_floor_area.py`).

A minimum floor area (a habitable room's 70 sq ft, a sleeping room's, an efficiency unit's) is never read from these. The house measuring reads `floor` alone, and a test pins that `area_outline` is read nowhere but `_floor_area`.

## Not done here

- **Curved walls:** a room with a curved boundary still has no area. Reading the arc (its midpoint, from Revit) would give the exact area: a later PR, needing a live Revit check.
- **Story outlines** aren't sent for Europa, so the commercial kitchen's gross share, and with it the first floor's upper figure, stays open.
