# A stair's door straight outside: a reading to confirm, never traced unmarked (2026-12-21)

**Purpose:** why Gordium offers a stair's unmarked door to the outside as "Exterior door at discharge" for the architect to accept with one click, instead of tracing the stair to it by itself as #357 did; what the reading needs, and what it never does.\
**For:** engineers changing how stairs are traced to their doors out (`model_measurement/routes/__init__.py`: `_discharging`, `_exit_doors_offered`) or the Setup's Exits line (`Setup.cs` `StairDoorsOut`, `ExitDoorReadings.cs`); Ben; reviewers of GOD-98.\
**Kept current by:** the engineer who changes what the reading needs or how it is taken, in that same PR.

## The problem

A stair counts as an exit on a story only where it is traced, story by story, to its own exterior exit door at the
level of exit discharge (BCNYS 1006.3.3: the number of exits is "maintained until arrival at the exit discharge or a
public way"). Since #357 (merge train 2, "as few marks as possible"), a stair's unmarked door straight outside was
taken as that door by itself, where the architect stated flat ground level with the stair's floor. Every count,
travel distance, common path and dead end on every story then rested on it, said as "Gordium's reading, to confirm"
beside a pass.

But the Revit add-in writes the Exits menu's "Not an exit" as a blank (`PickLists.NotAnExit`, `Setup.cs`): the
checker can't tell a door the architect refused from one nobody marked. A refused door (locked, alarmed, into a court
that never reaches a public way) could still carry a pass. The read-everything plan's review (item 9) made the rule:
a derived exit door is a reading to confirm, not a proof. The neighbouring credit for a stair discharging through the
level (`discharge_level.py`, 1028.2) gave false passes four review rounds running and ships switched off; this keeps
to the same lesson: the simple, safe superset with an honest "to confirm".

## What Gordium does now

1. **Never traced unmarked.** A stair is traced only to a door marked Exterior door at discharge. #357's silent
   derivation is retired, with the words it put on passes and its reading of such a door's swing.
2. **Offered as a reading.** Each exit stair's room on the lowest level with no marked door out of its own, and each
   door of it the model sends straight outside, is returned as `exit_door_readings` (`{door id: why}`), where:
   - the door isn't marked any exit (a word the architect wrote stands);
   - it leads past the building's outline, never onto a porch or balcony room (#357's rounds 2 to 4, merge train 2);
   - the stair room's own floor is read, and the ground read outside the door (its `ground_outside`) and the stated
     flat ground, every value of each that is given, is at or below that floor and at most 7 in below it (a value at
     the door that can't be read keeps it from being offered; the reason says "the ground read outside it" only where
     the door's own was read, else "the stated flat ground")
     (`EXTERIOR_STEP_MOST`, BCNYS 1010.1.4 exception 2). This only tells a door at the ground from one onto a deck,
     a balcony or an areaway. It never passes 1010.1.4: the door's landing is that rule's own row.
3. **One click.** The Setup's Exits line suggests "Exterior door at discharge" on each, with the reason; Accept writes
   it, Save never does. Never over a word the mark holds (one Gordium doesn't read included), nor over the
   architect's own contrary note ("NOT EGRESS"). The architect's "Not an exit" overrides it: no Accept, the page's or
   the card's, writes over that pick, and the add-in keeps the refusal by project while Revit is open, so a Save that
   forgets the pick (it writes nothing over a blank) doesn't bring the suggestion back (review round 1).
4. **Said where it matters.** Until it is marked, each story's withheld figures say why: "Stair 1's door out (D22)
   isn't marked an exterior exit door: Gordium reads it as one; if it is Stair 1's exit, mark it Exterior door at
   discharge in Setup's Exits", worded to hold after a refusal too (a blank is all the worker sees).

## Limits

- A door refused before Revit was last closed is blank, so it is suggested again after the next check. Accepting it is
  still the architect's click on a visible suggestion with its reason.
- The suggestion is the last check's reading ("the last check's reading: …"), held as the readings of none are
  (ExitDoorReadings.cs, ExitDoorsHeld; the merge review of #585 and #607): offered only while the model is the one read
  (never on a workshared project or one with links, nor after the design option or the phases change), and
  dropped by any change to the model that changes the check (a stair moved, a door changed, the ground regraded, a
  Setup Save or Accept too) until the next check reads it again. A mark accepted is the architect's own from then on:
  the check traces the door to outside again, but trusts it to stand at the level of exit discharge, as any marked one.
- A stair whose door straight outside is offered is never a candidate for 1028.2 exception 1's discharge through the
  level (it may have a door out of its own), also after the architect refuses that door (a blank is all the worker
  sees): its figures stay needs review. The safe side; the credit is switched off for now anyway
  (`discharge_level.CREDIT`).
- A building whose lowest level is a level with nothing drawn on it, or whose doors out are on two levels (a
  hillside), gets no reading: the architect marks the door.
- Stair 2 of the twelve-unit test building empties into the corridor (1028.2 exception 1): still one decision, not
  a reading here.

## On the test buildings

- **Twelve-unit:** with D22 unmarked, the reading offers D22 alone (the ground read 6 in below Stair 1's floor).
- **Four-unit:** its stairs' doors out (D05, D06) are now marked in `eval_marks.yaml` as the architect marks them by
  accepting the reading; unmarked, the reading offers exactly those two.
