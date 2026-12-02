# The outline of a fixture drawn in plan alone (2026-12-02)

**Purpose:** how Gordium reads a toilet, a counter or a kitchen drawn only as a plan symbol (no 3D geometry), so the escape routes walk round it exactly and never hide floor a person stands on.\
**For:** whoever changes `RevitInterior.PlanSymbolsOf`, `RouteReader.Obstructions`' plan-symbol branch, or `model_measurement/routes/floor._symbol`.\
**Kept current by:** the PR that changes how a plan drawing becomes an outline.

## The problem

[What is under a room's floor](2026-12-02_what_is_under_a_rooms_floor.md) read such a symbol by its box. Train 8's review found the box is axis-aligned in shared coordinates, so a turned symbol, a turned-north project, or an L or U symbol covered floor the routes never sample: a U kitchen read 5.3 ft short, a counter turned 45 degrees 2.3 ft short.

## What Gordium does now

1. **The add-in reads the drawing,** as it reads door swings: in a plan view made for the read (Fine, no template or filters, the fixtures' categories and subcategories shown), rolled back. For each instance with no 3D body: every level line (curves tessellated), with its subcategory's name and whether its line pattern is solid; and every filled or masking region.
2. **The route code works the outline out** (shapely: the lines noded where they cross or meet, `polygonize_full`, the faces united), from **solid, visible lines only**. A dashed line, or one in a hidden, overhead, beyond or swing style (upper cabinets across a U's mouth, a door's swing), shows what isn't there.
3. **A symbol or line style that marks floor** (a rug, a mat, a clear floor space, a turning space) is walked over.
4. **Fills are not evidence of material.** The coordinator first asked to prefer them, but the skeptics showed a masking region can't be told from a hatch that marks floor (a hatched clear floor space, a mat over a U's well), and a fill with a hole loses its hole if one loop is read. So a fill neither joins the outline nor clears a face; a fill inside a piece of the drawing counts as something drawn inside it, and one reaching outside the drawing's lines refuses.

## What still refuses (the room is left out, needs review)

| The drawing | Why |
|---|---|
| A line whose pattern can't be read | which lines show what stands there isn't known |
| Nothing closed, or a line closed into no face (an open counter drawn against a wall) | what of the floor it stands on isn't known |
| A piece of the drawing (each connected outline, judged whole) 24 in or more across (its inscribed circle) with any line or fill inside it | lines alone can't tell a solid face from an enclosed void: a U kitchen closed across its mouth by a solid line, a ring counter's well, a curbless shower's X to its drain, a door swing drawn in the fixture's own style may be floor a person stands on. Judged per piece, never per face: lines splitting a face into small pieces never make it pass |
| A filled region reaching outside the drawing's lines | whether it is material or marks floor isn't known |
| Its drawing not read | as before |

A plumbing fixture under 12 in both ways (a floor drain, a cleanout) is still walked over. A symbol whose box is wholly above the 80 in headroom (a ceiling light drawn in plan) stands nowhere.

**The cost:** a counter 24 in or more deep with a sink drawn in it, a table with chairs tucked under it, a bed with its pillows drawn are refused, since a piece with lines inside it can't be told from floor round an island. That is the cautious side; the card tells the architect to draw it in 3D.

**What stays a reading:** one closed outline with nothing drawn inside it is taken as solid (a plain 2D table or counter). A curbless shower or a zone drawn that way, with nothing inside it and no floor word in its name, can't be told from a solid; the box read before hid the same floor.
