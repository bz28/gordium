# Group repeated results: one row per problem, not per object (2026-12-17)

**Purpose:** why the Revit results pane folds a rule's repeated results with one cause into one row, how it splits that row by how the problem is fixed (the element's type, or where it is), and the rules that keep a fold from ever hiding a fail or changing a verdict.\
**For:** engineers changing the results pane's tree or a rule's `fixed_on`; Ben; reviewers of GOD-17.\
**Kept current by:** the engineer who changes how results group or what `fixed_on` means, in that same PR.

Ben approved GOD-17 ("group objects under one issue") on 2026-12-17, with the mockup "GOD-17 · Group repeats" (design
d_257bedfe28857d4efd66). The problem, measured by the real checker on the twelve-unit test building (main, 2026-12-17):
932 rows need review, about 560 once a rule's results with one cause are one row; the biggest are 25+ doors (1010.1.2.1
swing, "door occupant load not measured"), 21 windows (1015.8) and 18 bedrooms (1031.2). The same riser fail was two
rows saying the same thing.

## How a group is made

1. **Same rule, same status, same cause.** Two results are one group when they are of one rule, have one status in the
   pane, ask the same job, and say the same cause once each one's own place is set aside: its level and object's name
   (the words before " · " in its name, and each part of them), the elements' ids it lists, and its numbers (so "riser
   height 7.5 in" and "riser height 7.6 in" are one cause, worst first). A different cause is its own row. A row of one
   is drawn as before.
2. **A fail is never hidden.** A group of fails is drawn red, its count and its worst case on the folded row ("✕ Fail ·
   2 stair runs", "worst 7.5 in, needs ≤ 7 in"); fails are never in a group with anything else, so nothing red is ever
   folded behind a row of another colour.
3. **Every object one click away.** "Show N" opens the list; each object keeps its own Show in model. "Select all N in
   model" selects them together in Revit.
4. **Counts unchanged.** The filter buttons, each book's, chapter's and section's counts, the Summary and Excel count
   what they counted before: a group changes how the rows are drawn, never how many there are or what they say. The
   eval: every result of the four test buildings is listed under its group exactly once, with its own status.

## How a group splits: `fixed_on`

A problem is fixed one of two ways in Revit, and the split follows it:

- **`type`**: the element's type sets it (a door type's width, height and Fire Rating; a window type's clear opening; a
  stair type's riser and tread; a railing type's height and profile). Editing the type changes **every** instance in the
  model, so the group splits by Revit type, each with Edit type and how far the change reaches ("this type: 40 doors ·
  18 here").
- **`placement`**: where this one is sets it (a door's swing, the rooms a route passes through, how far apart exits are).
  The group splits by level.
- **No tag**: either fix works (a window kept from falls by a device on its type, or by raising its sill), the rule
  limits no part measure, or it limits a room's or corridor's rating, set by the types of the walls around it (the
  table's `neither`: nothing to move, and no type of its own to split by): no split.

Each per-part rule carries its tag as rule data (`fixed_on: type`), the reviewed table's reading
(`packages/rule_format/rule_format/fixed_on.yaml`): `type` when every part measure its `check` and `met_when` read is a type's,
`placement` when none is, no tag when they mix. The table also lists the **qualifiers**, measures that say which limit
applies (a door that swings, the occupant load that triggers 1010.1.2.1, the rating a wall asks of its door) rather than
what is changed; they never decide the tag. Where a qualifier is itself the requirement in one rule (IBC 1008.1.2: the
door must be a swinging one, and swing with egress), the table's `overrides` set that rule's tag by hand, with why. `tests/test_fixed_on.py` holds every rule's tag to the table, so they can't
drift. The tag is display only: it is not in the approval fingerprint and no check reads it. It is the engineers'
table's reading, never the AI's draft; where a rulebook keeps the AI's own draft beside it (records/as_drafted), each
tag is recorded as a revision after the draft (`revised: field: fixed_on`), as principle 5 asks.

Rejected: a tag per measure in parts.yaml alone (the pane groups by rule, so the rule must carry it, as the brief says);
a tag drafted by the AI (how Revit edits an element is engineering, principle 6).
