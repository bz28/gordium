# What is under a room's floor, and plan-only symbols (2026-12-02)

**Purpose:** how Gordium reads the slabs under a room and what stands on its floor, so a real model's rooms are walked where they are floor and left out (needs review) where they may not be, never a false pass.\
**For:** whoever changes `InteriorReader.SlabProblem`/`RaisedWords`, `RouteReader.Obstructions`' plan symbols, or `model_measurement/routes` (`_unconfirmed`, `floor_slope`, `_lengthen`); the architects, for what each room's card asks.\
**Kept current by:** the PR that changes how a floor is confirmed or walked.

## The problem

After [rooms left out of routes](2026-12-02_rooms_left_out_of_routes.md), Europa's first floor still had rooms left out for what is under them:

| Room | What the model shows |
|---|---|
| Commercial Kitchen, Employee | one foundation slab, its top sloped (to drains) |
| Dry Storage | the slab stops 0.57 in short of one wall's finish face |
| Dining | an 8 in strip along its west side has no slab (where an old wall stood?) |
| Stairway (37) | no slab under it at all |
| Employee, Men, Women | floor drains drawn in plan only (no 3D geometry) |
| Stair Hall, New Dining, Mercantile, Furnace | a slab standing inside, above the floor |

## What Gordium does now

| What is under or on the floor | How it is read |
|---|---|
| Several slabs whose tops are level with the floor | One floor: what they cover together is walked |
| Slab tops at different heights in one room, where each can be seen from above | A step (BCNYS 1003.5): the room is left out of the routes, the step's height said. No route crosses an unremarked step. A footing or a structural slab wholly under a higher top is hidden there, never a step |
| Several sloped tops | One surface where every corner of each lying on another is at its height; a step otherwise (a recessed area), left out |
| A sloped slab top, 1:20 or less | A walking surface (BCNYS 1012.1: steeper is a ramp). Its slope is sent (`floor_slope`), and every length on its story is lengthened by √(1 + s²), at most 0.125%: the routes measure in plan, a sloped path is longer |
| A slab top steeper than 1:20 | A ramp, not read as floor yet: the room is left out |
| A sloped top beside a level one | Where they meet may be a step: the room is left out |
| No slab within a foot of the floor | "No floor slab is drawn under it": the room is left out |
| Floor on no slab wholly within 1 in of the room's own boundary (its walls, a column it goes round) | A slab edge short of the finish face: walked. A gap anywhere else, however thin past 1/16 in, is never walked |
| A slab standing above the floor inside the room | Refused, with its height: "a slab stands 6 in above this room's floor: is it a step or a platform?". One covering the whole room: "set the Room's Base Offset" |
| Casework, furniture, equipment or a fixture drawn in plan only (and food service or medical equipment) | Refused, as before this PR: only its extents are read, and they may cover floor it doesn't stand on (merge train 8, below). Only a plumbing fixture under 12 in both ways (a floor drain, a cleanout) is flush with the floor: walked over. With no extents: refused |

## Why this can't pass a design it shouldn't

- **A step is never crossed unremarked.** A room with one is left out, so no route crosses it; 1003.5 stays a person's check.
- **A sloped floor is never read short.** Every travel, common path and dead end length on its story is multiplied by √(1 + s²) for the steepest floor slope read.
- **Floor on no slab is walked only along the room's own boundary,** within 1 in (finish layers, a wall base): a most remote point there is at most 1 in from floor that is read. A gap in the middle of the floor stays unwalked.
- **A plan symbol over a room's floor refuses its room,** but for a plumbing fixture under 12 in both ways (a floor drain, a cleanout), walked over. The residual case is a small plumbing fixture that isn't flush, drawn in plan only: a route may pass over it by inches.
  - This PR first let a plan symbol stand in the way by its extents. Merge train 8's review found that hides floor: the extents are a box square to the shared axes, so a symbol turned off them, a project turned to true north, or an L- or U-shaped counter covers floor the route code never samples, its most remote point possibly there. In the route code, a U-shaped kitchen symbol read 5.3 ft short, and a 2 by 8 ft counter at 45 degrees 2.3 ft short. The coordinator's call (2026-12-02): refuse, as main did. Reading the symbol's plan lines into its true outline is a follow-up.
  - Plan-only food service and medical equipment, never in Revit's solid test (it has no solid), were skipped as nothing drawn: they refuse the same way now. Plan-only generic models, columns, railings, electrical fixtures and signs are still skipped (mostly clearance marks and wall-mounted symbols): a to-do.
- **Each room's card says why its floor isn't walked** in the slab check's own words (`floor_unconfirmed_why`: no slab drawn, a step, a ramp, part on no slab), never guessed from how much of it is on no slab.

## Not done here

- **Steps walked with a remark per route:** a step line in the description, and each route crossing it naming 1003.5 and 1011/1012 with the step's height. Until then the room is left out.
- **Ramps** (slopes steeper than 1:20) aren't read as floor.
