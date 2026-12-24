# Setup sees what the model shows, before any check (2026-12-21)

**Purpose:** why the Revit Setup form asks the checker what the model shows as it opens, what that pass reads, and why "None of the others" can never state a line none beside it.\
**For:** engineers changing the building checklist (`BuildingChecklist.cs`, `ChecklistFromModel.cs`), the pass (`design_checker/model_shows.py`, `model_measurement/interior/through_floors.py`) or the worker's `model_shows`; Ben; reviewers of GOD-124.\
**Kept current by:** the engineer who adds a reading to the pass or changes what keeps a line from "None of the others", in that same PR.

Ben's decision (2026-12-21, Linear GOD-124, root cause 1 of "Setup root causes (Dec 21)"): Setup learned what the
checker found only from the last finished check, and only one thing of it (`basement_shown`). So before a first check,
or after the model changed, a bulk "None of the others" could write "none" over a line the model shows, and that No set
whole sets of rules aside as "doesn't apply": a stair through a floor drawn with no opening read "none found" on
Shafts or floor openings (GOD-83: 713 set aside); a basement level with no rooms showed nothing beside Basements
(GOD-86: the basement escape rules set aside); a bed and breakfast's lodging use wasn't said beside Special rooms or
uses (GOD-85: about 51 rules).

1. **One pass, the checker's own reading, as Setup opens.** The worker's `model_shows` (protocol 1.5) reads the interior
   description and the lot facts with the functions the check itself uses (`code_scope.features_shown`, `lot_shows`,
   `has_none.below_entrance`, `has_none.not_taken`, `none_readings.readings`) and two readings of its own
   (`through_floors.py`). No routes, no rules, no AI, $0. Measured on this computer: the reading itself takes about
   3 ms on the twelve-unit sample and under 1 ms on the four-unit; a worker's answer takes about 0.2 s in all (its
   envelope fingerprints the worker's code). The Revit read of the model before it is the longer part (3 to 9 s on the
   trial laptop's Dec 1 log, to be measured live).
2. **What it adds.**
   - *A stair through a floor:* a flight (given or found: `stairs`, else `stairs_found`) whose rise reaches a floor
     above the one it starts on needs an opening in that floor, which is one of the Shafts line's openings unless the
     stair is an interior exit stairway's: the line's own words, "no shaft and no other opening through a floor or
     roof (its interior exit stairways' and ramps' enclosures aside)". So a stair standing, at its foot and on every
     floor it reaches (each room found there), in rooms a door marked an exit enclosure opens into (each the side of that door holding a stair; a door
     between two rooms that both hold stairs can't tell which is the enclosure, so it excuses neither) is set aside;
     any other keeps the line from "None of the others" (Ben's decision 2). A flight whose rise can't be read (a curved
     or winding flight sends no nosings), unless the building is surely of one floor, may be one, as may stairs sent in
     a form that can't be read, as may a flight rising a
     story (7 ft or more) to no floor Gordium knows, alone or with the runs above it at its landings (two half-story
     runs are one stair, and a flight whose rise can't be read beside a run reaching no floor known may be its other
     part). Stairs not sent at all (`stairs` left out: none drawn, or not read; or only `stairs_found`,
     never every stair) are never "no stairs": where the building may have more than one floor, one may run through a
     floor (the four-unit sample, rooms on two levels and no stairs sent, shows it). Above all of these, one superset rule
     (the orchestrator's review, round 3: simple and safe over clever): **a building that has, or may have, more than
     one story shows Shafts "may be"**, whatever its stairs: a count of more than one (the architect's, the place's,
     at most, or one that can't be read; a half story counts), two or more levels listed and not marked no story, or
     the story part of the egress check's own reading of "no stairs" (`interior.may_be_more_stories`, which
     `_stairs_against_floors` calls too: every room's, enclosed space's and story outline's level, a level or height
     that can't be read, floors a story apart; never its landing or step reasons, rounds 4 and 5), or floors a story
     from the ground stated (`routes._above_the_ground`), so Shafts and the egress check share one reading of "may
     have more than one story".
     The words give the reason: the count, the levels listed ("mark a roof or datum level Gordium: Not a story"), or
     the egress check's own reason. An enclosed exit stair doesn't clear it: whether every opening through a floor is enclosed
     is the architect's one click. Its words: "{N}-story building: a stair, shaft or opening may run through a floor;
     confirm whether any does", or "The building may have more than one story: ..." where the count is unsure. A
     stair the model shows through a floor keeps its own words. Only a building of one floor shows none
     (a level with nothing drawn on it counts as a floor unless marked no story, `not_a_story`: a roof or datum
     level), or the architect's "no stairs" (an empty `stairs`) where the egress check takes it: where it refuses
     the claim (two or more floors, levels listed, a story count, floors a story from the ground: the routes' own
     test, `routes.no_stairs_refused`, which the routes read too, and the stair measuring's, both through
     `egress.no_stairs_refused`, so they never drift), the tick is not stated and Shafts may be (Ben, 2026-12-22).
     The twelve-unit sample shows
     the rule at work: every stair room's door is marked an exit enclosure but Stair 2's on Level 1 (D06), so its
     flight to Level 2 leaves the Shafts line to the architect.
   - *A level below the rooms:* a level listed more than 6 in below the lowest floor holding rooms, with no room on
     it and not stated to be no story (`not_a_story`; one stated to hold no rooms may still be an unfinished basement),
     may hold a basement whose rooms aren't drawn: the Basements line is said as shown. So may a level whose elevation
     can't be read, and, with no room's floor read at all, every level below the top.
   - *The lot facts and the building block:* the readings the check itself sets a stated No aside with (a lodging use,
     a stated Group R-1 or I-3, the egress balcony increase taken, an answer that can't be read).
3. **Only ever refuses a "none".** Each new reading is a maybe: it never says the building has a shaft or a basement and
   never settles a rule. The architect may still answer the line No by hand, deliberately (Ben's decision 5).
4. **Nothing read is never none.** A part of the description the pass can't read (its units, a level's elevation,
   a nosing) shows its line as may-be (the Shafts line for stairs, Basements for levels), never as none, and never
   crashes the worker. Until the pass answers, or when it can't (an older worker, an error), "None of the
   others" isn't offered: the architect answers each line (Ben's decision 1). This half is the add-in's (PR 2b): the pass reads the inside of the model in slices as
   Check's read does, one read at a time (Check's read stops it; it never begins while Check reads), and asks the
   worker for the facts as the form holds them, a choice not saved included. It is held for the model as read: an
   edit reads it again while the form shows the project, and a "None of the others" ticked before the model showed one
   on a line is taken back from that line. While it reads, the last check's readings of none aren't offered either.
