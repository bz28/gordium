# The outline of a fixture drawn in plan alone (2026-12-02)

**Purpose:** how Gordium reads a toilet, a counter or a kitchen drawn only as a plan symbol (no 3D geometry), so the escape routes walk round it exactly and never hide floor a person stands on.\
**For:** whoever changes `RevitInterior.PlanSymbolsOf`, `RouteReader.Obstructions`' plan-symbol branch, or `model_measurement/routes/floor._symbol`.\
**Kept current by:** the PR that changes how a plan drawing becomes an outline.

## The problem

[What is under a room's floor](2026-12-02_what_is_under_a_rooms_floor.md) read such a symbol by its box. Train 8's review found the box is axis-aligned in shared coordinates, so a turned symbol, a turned-north project, or an L or U symbol covered floor the routes never sample: a U kitchen read 5.3 ft short, a counter turned 45 degrees 2.3 ft short.

## What Gordium does now

1. **The add-in reads the drawing,** as it reads door swings: in a plan view made for the read (Fine, no template or filters, the fixtures' categories and subcategories shown), rolled back. For each instance with no 3D body: every level line (curves tessellated), with its subcategory's name and whether its line pattern is solid; and every filled or masking region.
2. **The route code works the outline out** (shapely: the lines noded where they cross or meet, `polygonize_full`, the faces united with the fills), from **solid, visible lines only**. A dashed line, or one in a hidden, overhead or beyond style (upper cabinets across a U's mouth), shows what isn't there.
3. **Fills are the evidence of material:** a face a fill covers is solid.

## What still refuses (the room is left out, needs review)

| The drawing | Why |
|---|---|
| A line whose pattern can't be read | which lines show what stands there isn't known |
| Nothing closed, or a line closed into no face (an open counter drawn against a wall) | what of the floor it stands on isn't known |
| A face 24 in or more across (its inscribed circle), not filled, bounded by a line inside the drawing | lines alone can't tell a solid face from an enclosed void: a U kitchen closed across its mouth by a solid line, a ring counter's well, may be floor a person stands on |
| Its drawing not read | as before |

A plumbing fixture under 12 in both ways (a floor drain, a cleanout) is still walked over. A symbol whose box is wholly above the 80 in headroom (a ceiling light drawn in plan) stands nowhere.

**The cost of the third rule:** a counter 24 in or more deep with a sink drawn in it is refused unless it is filled, since its top can't be told from floor round an island. That is the cautious side, and the card tells the architect to draw it in 3D or fill it.
