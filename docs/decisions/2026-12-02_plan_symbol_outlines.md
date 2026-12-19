# The outline of a fixture drawn in plan alone (2026-12-02)

**Purpose:** how Gordium reads a toilet, a counter or a kitchen drawn only as a plan symbol (no 3D geometry), so the escape routes walk round it exactly and never hide floor a person stands on.\
**For:** whoever changes `RevitInterior.PlanSymbolsOf`, `RouteReader.Obstructions`' plan-symbol branch, or `model_measurement/routes/floor._symbol`.\
**Kept current by:** the PR that changes how a plan drawing becomes an outline.

## The problem

[What is under a room's floor](2026-12-02_what_is_under_a_rooms_floor.md) read such a symbol by its box. Train 8's review found the box is axis-aligned in shared coordinates, so a turned symbol, a turned-north project, or an L or U symbol covered floor the routes never sample: a U kitchen read 5.3 ft short, a counter turned 45 degrees 2.3 ft short.

## What Gordium does now

1. **The add-in reads the drawing,** as it reads door swings: in a plan view made for the read (Fine, no template or filters, the fixtures' categories and subcategories shown), rolled back. For each instance with no 3D body: every level line (curves tessellated), with its subcategory's name and whether its line pattern is solid; every filled or masking region with all its loops; and its family's name.
2. **The route code works the outline out** (shapely: the solid lines noded where they cross or meet, `polygonize_full`, the faces united). Never from the symbol's box, never from its name: no name makes a fixture vanish (round 3's skeptic: "Wardrobe 2 Door - Mat White", "Dining Table w/ Runner", "Panel - 36in Clearance" are real fixtures). The family's name is sent for the record (not shown on a card yet).
3. **Lines by their style:**
   - a style marking where something goes or floor is left out: a swing, a clearance, a clear floor (space, area), a turning space (circle, radius), an accessible or wheelchair clearance (route, space), as exact phrases, split at capitals, underscores and digits ("ADAClearance", "ClearFloorSpace"), plurals accepted. "Accessible Counter" is a counter: never left out. Inside a piece, such a line counts as a line inside it (a stall drawn closed with its swing or turning circle inside: its floor);
   - a dashed line, or one in a hidden, overhead, beyond or above style, never closes the outline: inside a piece it counts as a line inside it (a dashed X to a shower's drain), and reaching past the outline, what it shows (upper cabinets over a U's mouth, a shelf 5 ft up) stands at a height that isn't known, and a 3D one there would block: the room is refused;
   - only solid lines in any other style close the outline.
4. **Fills are not evidence of material.** A masking region can't be told from a hatch that marks floor (a hatched clear floor space, a mat over a U's well), so a fill never joins the outline or clears a piece; a fill inside a piece counts as something drawn inside it, and one reaching outside the drawing's lines refuses.

## What still refuses (the room is left out, needs review)

| The drawing | Why |
|---|---|
| A line whose pattern can't be read | which lines show what stands there isn't known |
| Nothing closed, or a line closed into no face (an open counter drawn against a wall) | what of the floor it stands on isn't known |
| A dashed, hidden or overhead line reaching past the outline | what it shows stands at a height that isn't known |
| A filled region reaching outside the drawing's lines | whether it is material or marks floor isn't known |
| A piece of the drawing (each connected outline, judged whole) 24 in or more across (its inscribed circle) with any line or fill inside it | lines alone can't tell a solid face from an enclosed void: a U kitchen closed across its mouth, a ring counter's well, a curbless shower's X to its drain, a door swing drawn in the fixture's own style may be floor a person stands on. Judged per piece, never per face |
| Its drawing not read | as before |

A plumbing fixture under 12 in both ways (a floor drain, a cleanout) is still walked over, except in a room marked a corridor or with no use read (RT-32, 2026-12-17): a plan symbol has no height, so a wall-hung eyewash 11.5 in deep can't be told from a drain, and walked over it a 44 in corridor read 44 in clear, 32.5 in really (BCNYS 1020.2, 1003.3.3). There it is sent with its drawing like any other symbol. A symbol whose box is wholly above the 80 in headroom (a ceiling light drawn in plan) stands nowhere.

**The cost:** a counter 24 in or more deep with a sink or a hidden toe kick drawn in it, a table with chairs tucked under it, a bed with its pillows drawn, a U kitchen with its upper cabinets drawn overhead across its mouth are refused. That is the cautious side; the card tells the architect to draw it in 3D.

**What stays a reading:** one closed outline with nothing drawn inside it is taken as solid (a plain 2D table or counter). A curbless shower, a rug or a zone drawn that way, with nothing inside it, can't be told from a solid. For the routes through the room that side is cautious (floor read as solid lengthens a route or blocks it). For where a route starts it isn't (round 4's skeptic: a 12 by 9 ft rug in the far corner read 25.70 ft, the route from the corner it covers 28.00 ft), so the most remote point is bounded inside every piece drawn in plan alone too:

- **each piece is taken as floor, in turn, by the route engine itself:** where pieces cut each other into faces, each set of pieces over a face is taken as floor, every other piece solid (`floor.with_floor`), and that room's figure is worked again in that world, sampled within 3 ft of those pieces (elsewhere its floor is the solid world's), every ring, cluster and pocket as on any floor; the figure is the greatest (`remote.farthest`), each world's figure worked once for every figure that asks;
- **at most 6 such sets a room:** each is a measure of its own, so a room with more (a dining set drawn in plan, chairs over the table) needs review rather than minutes (`plan_piece_many`). Without such pieces nothing changes: the twelve-unit's route measures took 132 to 253 s against main's 150 to 324 s on this laptop, Europa's 71 to 80 s against 74 to 81 s, the four-unit's 5.3 to 5.8 s against 4.8 to 6.9 s;
- **why that bounds every world:** more floor never makes a route longer once every corner and crossing of the rooms' outlines, holes and obstructions under a piece (the whole zone's: a column's corner under a rug, the next room's wall corner) is a 12-in ring while the piece is solid (`floor.region`), so a route with a piece solid keeps clear of every corner it would have as floor. A point of a face is floor only where its pieces are, and with the rest solid its route is longest;
- **the common path is not so** (more floor may let two ways out part later: a rug across an alcove's opening read as solid split the routes at once, 3.6 ft against 30.4 ft were it floor), so such a piece anywhere on the story leaves every common path there needing review (`plan_piece_common_path`);
- **nor is a door's way on:** a door that reaches no exit with the pieces solid is never left out of the room's greatest from its doors where such a piece is on the story (a rug in the room beyond: 30.93 ft read, 110 ft were it floor): that figure needs review (`plan_piece_unbounded`);
- **floor on no slab under a piece is never hidden by it:** the room is left out, as for any floor on no slab.
- **nor is a pocket** (floor reached only through a gap too narrow for the clearance, bounded by its walk out): a piece taken as floor may open it onto a longer route, alone or only together with another (a rug closing a partition's end: 66.97 ft read, 77.56 ft were it floor), so with such a piece on the story a pocket leaves the travel figure needing review (`plan_piece_pocket`).

Two skeptic rounds on one question (can a farthest() figure still come out below the true one with plan-only pieces present?) broke a first, hand-built bound (a walk inside the piece) eight ways: gaps a route can't pass, fin ends turned with no clearance, a piece drawn over a wall, corners under a rug, a chair under a table, posts far from an overlap. Measuring each world with the engine itself answers all of them; each is pinned.

The cost errs long only: a real 2D table in the far corner raises the figure to the route from where it stands, and the figure says where it came from ("the ... drawn in plan alone, taken as floor"); each world is measured again (a room with three such sets of pieces took about three times as long). The rug now reads 28.09 ft (the route from its far corner: 28.00 ft).

## How we know

Four rounds of two skeptics each (round 4's last on one question: can a farthest() figure still come out below the true one with plan-only pieces present?), asked one question (can any face a person stands on end up inside an outline, or a real fixture be walked through?), and a cold review. Every case they demonstrated is pinned in `model_measurement/tests/test_routes_plan_symbols.py`: the U kitchen and the 45 degree counter (train 8's), a U closed by a solid, dashed, overhead or hidden line, a ring counter (with and without a holed masking fill), a hatched clear floor space, a swing in a swing style and in the fixture's own, an X to a shower's drain, a ring bar of fills, a stall with a swing or a turning circle inside, furniture whose names mention a rug, a runner or a mat finish, fixtures whose names mention a clearance, clearance styles in every spelling (run-together acronyms too), a counter's accessible section in its own style, a dashed or hidden X to a shower's drain, an upper cabinet beyond a base, a rug in the far corner, an L-shaped rug round a column, the walk inside an L round its corner, a 3D table on a rug, a rug shut in by counters.
