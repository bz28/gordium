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

A plumbing fixture under 12 in both ways (a floor drain, a cleanout) is still walked over. A symbol whose box is wholly above the 80 in headroom (a ceiling light drawn in plan) stands nowhere.

**The cost:** a counter 24 in or more deep with a sink or a hidden toe kick drawn in it, a table with chairs tucked under it, a bed with its pillows drawn, a U kitchen with its upper cabinets drawn overhead across its mouth are refused. That is the cautious side; the card tells the architect to draw it in 3D.

**What stays a reading:** one closed outline with nothing drawn inside it is taken as solid (a plain 2D table or counter). A curbless shower, a rug or a zone drawn that way, with nothing inside it, can't be told from a solid; the box read before hid the same floor. That side is cautious: floor read as solid lengthens a route or blocks it, never shortens it.

## How we know

Three rounds of two skeptics each, asked one question (can any face a person stands on end up inside an outline, or a real fixture be walked through?), and a cold review. Every case they demonstrated is pinned in `model_measurement/tests/test_routes_plan_symbols.py`: the U kitchen and the 45 degree counter (train 8's), a U closed by a solid, dashed, overhead or hidden line, a ring counter (with and without a holed masking fill), a hatched clear floor space, a swing in a swing style and in the fixture's own, an X to a shower's drain, a ring bar of fills, a stall with a swing or a turning circle inside, furniture whose names mention a rug, a runner or a mat finish, fixtures whose names mention a clearance, clearance styles in every spelling (run-together acronyms too), a counter's accessible section in its own style, a dashed or hidden X to a shower's drain, an upper cabinet beyond a base.
