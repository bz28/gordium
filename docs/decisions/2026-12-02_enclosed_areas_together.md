# Enclosed areas with no Room, said together (2026-12-02)

**Purpose:** why a story's enclosed areas with no Room are checked as one possible room, and shown as one card, instead of one row per area and rule.\
**For:** architects reading a model with many such areas (the demo's Europa); engineers changing how unknown spaces reach the rules or the pane.\
**Kept current by:** whoever changes `model_measurement/interior/enclosed.py`, the unknown spaces' parts in the routes or the house measuring, or `design_checker/panel_data.py`'s enclosed-areas card.

## What was wrong

Revit gives Gordium every area its walls close round with no Room in it, and each is sent as an unknown space: a sleeping room that may be one, and a space and a corridor of the escape routes that may be one, so every rule about it needs review. That is the cautious answer and it stays. But on Europa (365 Connecticut, the demo model, read live 2026-12-02) there are 111 such areas, so 12 rules made 1,332 needs-review rows, about half of the pane's 2,890 items, and the cards asked 240 different things (facts, marks, measures): no measure can settle a row about an area of unknown use, and the facts that could make a rule not applicable to it are the building's, asked on the building's other rows.

## The fix

1. **One possible room per story** (`interior/enclosed.py`). Where a story has two or more enclosed areas with no Room, the routes give one space and one corridor that may be one, and the house measuring one sleeping room that may be one, for all of them; the story gets one stop for its routes. The reason gives the count, the sizes (each area's `area_sq_ft`, which the Revit reader now sends) and the one-tick way out: "3 enclosed areas on Level 1 have no Room drawn in them (1.4 to 121 sq ft): … place a Room in each, … or tick the level Gordium: No rooms on this level if it holds no rooms". An escape opening in one of them sits in the story's one part. Every row about it needs review, exactly as each area's did: never a pass, never a fail, never "none". One area alone is said as before.
2. **One card** (`panel_data.causes`). A row about an enclosed area (alone or a story's together) has one cause, the area's own: "place a Room in each … or tick its level". It is one card across the building: no measure can settle such a row, and the building's facts are asked on its other rows. The card and each reason say where to find the areas: Mark for egress lists each with its place, and the part keeps their names.

## How we know

- Europa, after Setup, from the live read: pane items 2,890 to 1,750; rows about enclosed areas 1,332 to 192; their asks 240 different ones to one card; every rule's answer unchanged (909 needs review, 73 not applicable, none passes).
- `packages/model_measurement/tests/test_enclosed_areas_together.py`, `packages/design_checker/tests/test_enclosed_areas_card.py`.
- Every golden answer unchanged.

## Not here (its own PR)

Setting aside areas that can't be any room (a wall cavity no 12 in circle fits in, whose sides are all walls; an area under 1 sq ft): researched 2026-12-02 (no NY code sets a size below which a space isn't a room, so it would be Gordium's stated reading, shown to confirm), and goes in only once two skeptics agree. A bedroom-sized area never drops.
