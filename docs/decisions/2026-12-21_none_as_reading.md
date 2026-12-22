# What the model shows none of: a reading to confirm, never a statement (2026-12-21)

**Purpose:** why Gordium offers "the model shows none" on a building checklist line as a reading to confirm, stated only by the architect's one click, never as an answer of its own; which lines it reads, and the proof each needs.\
**For:** engineers changing the building checklist (`BuildingChecklist.cs`, `ChecklistFromModel.cs`, `NoneReadings.cs`) or the readings (`model_measurement/interior/none_readings.py`); Ben; reviewers of GOD-97.\
**Kept current by:** the engineer who adds a reading or changes what one needs, in that same PR.

The plan "Read everything from the model" (GOD-91, the coordinator's decision 1, 2026-12-21) asks the architect only
what the model can't show. Some "has none" ticks wait on facts the model does show: the twelve-unit test building's
lowest floor is above the ground read at every opening, and its eight flights are ordinary stairways. Leaving those
ticks blank keeps their rules in review for nothing; answering them for the architect would break principle 4 (never a
false pass): a model may hold only part of the building, and a basement or a roof hatch's ship's ladder may simply not
be drawn. So:

1. **A reading, never a claim.** The checker reads the description and, where nothing is stated of a kind, returns
   `none_readings` (`{kind: why}`) beside its answer. No rule reads it. The Revit Setup checklist shows it on the line
   ("Read from the model at the last check, to confirm: No · why") and includes it in "Use what the model shows (N
   lines)". Only that click, or the architect's own answer, writes the tick; the next check reads the tick as the
   architect's statement, exactly as one typed. The fewer-questions note's A2 rule 3 ("nothing found is never none")
   still holds for what the add-in's own read finds: a reading needs the proof below, not only an absence.
2. **Never over what the model draws or can't be sure of.** A line the model draws one on, or whose read is unsure,
   keeps its hint (`ChecklistFromModel.WithReading`). A kind the description already states anything of (taken,
   refused, said twice) is never read again.
3. **Kept only from a check that isn't stale**, until the next check (`SetupRun.Checked`). A reading rests on the
   drawing; the tick it leads to is checked against the drawing again at every check (`has_none.read`).
4. **"None of the others" still covers the line**: a reading is neither drawn nor unsure, and the statement is the
   architect's either way.

## What each reading needs

- **Basements** (BCNYS 202 BASEMENT: "A story that is not a story above grade plane"; STORY ABOVE GRADE PLANE: "Any
  story having its finished floor surface entirely above grade plane"): the claim `has_none.read` would take beside
  the description (no room off the plan, no enclosed space of unknown use, no floor or stair foot below the ground
  given, no floor of rooms more than 4 ft below the way in); the model's levels read and every room's floor placed;
  the ground read outside at least one opening, every value
  at or below the lowest floor of rooms; no level and no stair foot below that floor (a basement drawn without rooms).
  Where the ground isn't read anywhere, nothing is offered. Grade plane is an average Gordium doesn't measure here;
  the click weighs the rest against the ground at the openings read.
- **Alternating tread devices and ship's ladders**: every stair stated drawn (`stairs`, the architect's "these are all
  the stairs"; never `stairs_found`), no list of the devices given, each flight measured, risers at most 8 1/4 in and
  treads at least 9 in ([NY] RCNYS R318.7.5.1 and R318.7.5.2, the steepest stairway either New York code permits:
  42.5 degrees). Each is then measured as a
  stairway, held to more than either device (a ship's ladder's limits: treads 5 in, risers 9 1/2 in, RCNYS R318.7.13,
  BCNYS 1011.15.2), and is under BCNYS 202's 50 degrees for an ALTERNATING TREAD DEVICE ("a series of steps between 50
  and 70 degrees ... from horizontal"). Neither code defines a ship's ladder by its angle, so its reading rests on the
  stairway's limits. A device the model doesn't draw as a stair (to a roof hatch, a loft) is what the click confirms.

The two device ticks join the checklist's lines (they were in More facts), beside Ramps and Basements, so the reading
has a line to sit on.

- **Ramps** (BCNYS 202 and RCNYS R202 RAMP: "a running slope steeper than 1 unit vertical in 20 units horizontal"):
  the claim `has_none.read` would take; every room's floor read on its slab (the add-in sends `floor_elevation` only
  where it finds the slab tops under the room and none is steeper than 1:20) and sloped 1:20 or less; no enclosed
  space without a room; and, on the Revit card, the add-in's own read of Ramp elements sure and finding none (the
  reading is never shown where that read didn't run). A walk or an entrance ramp outside isn't a room: the click
  confirms it.

## The building checklist's facts (GOD-96)

The same reading, offered as **No** on one line of "What's in the building" (the fact `building.<fact>`), only
where nothing is stated of the fact, no door's exit mark shows or may show one (a mark that can't be read may be one:
a word typed that isn't one of Gordium's, sent as typed in `exit_word_not_read`, or an exit named with no kind), and
what the reading rests on is given whole.

It is a **superset rule**: after five review rounds each found a new case a cleverer reading got wrong (a blank
rating, a curtain wall, a porch by name, a ceiling over another part of the room, a stair-only room, an exit
enclosure's door, open parking), only the simple, certain building is read, and anything unusual offers nothing, so
the line stays for the architect to answer.

- **Exterior exit stairways and ramps** (BCNYS 1027.3: open on at least one side): offered only where the architect
  states no stairs (`stairs: []`, which the add-in sends only on the "no stairs" tick with no stair drawn) and no
  ramps, and no door is marked one. Any stair drawn offers nothing: whether a flight is open to the outside isn't
  read. Review round 7: the "no stairs" must be one the check takes (never beside rooms on more than one floor, a
  floor above the ground outside, or two or more stories the check gives, where an outside stair not drawn yet may be
  the way up), and the "no ramps" the architect's own, never a `reading: true` claim.
  Review round 8: since it rests on those two answers, the add-in offers it only while both still say none on the
  form (`NoneReadings.RestsOn`): the Ramps line answered Yes, or "no stairs" cleared, after the check, and the
  reading is stale, neither shown nor taken by "Use what the model shows".

**Horizontal exits wait** (BCNYS 1026, GOD-96's follow-up). Review round 6 found that walls rated under 2 hours are
no sign there is none: a horizontal exit whose walls are under 2 hours is the very failure 1026.2 ("The minimum
fire-resistance rating of the separation shall be 2 hours") exists to catch, whether from a mistyped rating or a
2-hour separation drawn as two 1-hour walls, and a "No" would hide it.

**Accessory occupancies wait** (BCNYS 508.2, GOD-96's follow-up). Review round 5 found that rooms can't show what
isn't one: open parking under a building, beside a lobby on the same story, is no room and no enclosed space, and a
roof deck isn't a room either. No "No" read from the rooms is certain, so none is offered: the line stays for the
architect.

Two more wait for GOD-96's follow-up, both on the doors being read whole (the add-in sends doors with a workset closed or a
link unloaded, since a missed escape door can only make a bedroom fail; a missed rolling fire door could hide one):
**special fire protectives** (BCNYS 716: every door drawn as a door side-hinged, with shutters, curtains and doors
drawn as something else for the click to confirm), and **special door hardware**, which also waits on a door hardware
vocabulary that rules out panic hardware, delayed egress (1010.2.13) and access control (1010.2.11) in one word:
today's "Other latch or lock" can be any of them.

**Why the device ticks together.** On the twelve-unit building the device ticks alone settle nothing: each door's swing
(1010.1.2.1) stays in review while any of ramps, alternating tread devices or ship's ladders isn't ruled out, since one
could bring another story's occupants through the door (README finding 7).

**Not read here (yet):** habitable attics and sleeping lofts (no room says what an attic is used for), and the roof
level "not a story" (a Level mark, asked on another screen: GOD-97's follow-up).

**How we know.** `packages/model_measurement/tests/test_none_readings.py` (each condition fails its reading when taken
out); `ChecklistFromModelTests` (offered, taken only by the click, never over a drawn or unsure line, the kinds the
worker's); the twelve-unit eval in the PR (the re-saved request with its four ticks removed: Setup offers three
readings, and with them clicked the results equal the ticked request's).
