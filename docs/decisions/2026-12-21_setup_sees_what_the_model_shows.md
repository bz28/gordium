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
   - *A stair through a floor:* a flight whose rise reaches a level above the floor it starts on needs an opening in
     that floor, which is one of the Shafts line's openings unless the stair is an interior exit stairway's: the line's
     own words, "no shaft and no other opening through a floor or roof (its interior exit stairways' and ramps'
     enclosures aside)". So a stair standing in a room (at its foot or where it arrives) that a door marked an exit
     enclosure opens into is set aside; any other keeps the line from "None of the others" (Ben's decision 2).
   - *A level below the rooms:* a level listed more than 6 in below the lowest floor holding rooms, with no room on
     it, may hold a basement whose rooms aren't drawn: the Basements line is said as shown.
3. **Only ever refuses a "none".** Each reading is a maybe: it never says the building has a shaft or a basement and
   never settles a rule. The architect may still answer the line No by hand, deliberately (Ben's decision 5).
4. **Nothing read is never none.** Until the pass answers, or when it can't (an older worker, an error), "None of the
   others" isn't offered: the architect answers each line (Ben's decision 1). This half is the add-in's (PR 2b).
