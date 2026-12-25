# Fewer questions: the building checklist, tasks not rules, "not checked yet" (2026-12-15)

**Purpose:** why the Revit add-in asks the building-wide "does it have X?" facts once on Setup, counts tasks not rules, and lists the rules left to the architect's own check against the code's words apart, and the rules that keep each from ever reading as a pass.\
**For:** engineers changing Setup, the building facts, the results pane's counts; Ben; reviewers of Stack A (GOD-11).\
**Kept current by:** the engineer who changes what the checklist asks or states, in that same PR.

Ben approved the plan "Gordium plan: fewer questions + construction type" on 2026-12-15 ("these both sg lets go
autonomous"), with the checklist in **Setup**, before the check, so the first results are already short. The problem,
measured by the real checker on the twelve-unit test building (main d7abc2350): 498 rules need review, 195 of them
waiting on 37 building yes/no facts, each asked one by one in the results.

## A1: the building checklist

1. **One card, "What's in this building".** On Setup, under the five facts, one line per building-wide feature fact
   (`BuildingChecklist.Facts`: the where-provided features of `2026-12-01_where_provided_features.md` and their like,
   code_scope.py FACTS of kind yes_no, plus the "no ramps" and "no basements" ticks), each with its own answers; the
   first ten shown, the rest folded. A line is the fact's own mark on Project Information: an answer here is the same
   statement as one typed in Properties, and the check reads it the same way (`BuildingFacts.Read`, `HasNone`). A line
   the last check said settles nothing is not shown (`setup_facts`), as before; nor is one folded under topics turned
   off, nor one holding a value the check can't read (a step to correct instead), nor a fact that decides which code
   governs (Bed and breakfast: asked under Code that governs, never stated by the tick unseen; review round 1).
   **On a house the Residential Code alone covers** (Revit eval 2026-12-15), the card shows none of its blank
   Building Code lines: no Residential Code rule reads one, so asking them was noise. The checker says so outright
   (`setup_facts_unread`, design_checker/egress.py `_facts_unread`: only where the code choice is the Residential Code
   and only Residential Code law would run; each fact tried both ways against the code choice, so one that could move
   the building to the Building Code is never named), rather than the form guessing from `setup_facts` being absent
   (which also means an older worker: then every line shows, as before). Only the checklist's lines are left out:
   the facts Code that governs asks (care facility, townhouse units, a separate means of egress, follows the Building
   Code) and More facts stay; the ramps and basements ticks stay (the Residential Code reads them); a line stated in
   the model or the form stays. The lines come back the moment the form may say another code: Follows the Building
   Code or the use chosen, any fact the code choice reads chosen and not saved, or changed in Revit since the check
   (`SetupSettles.UnreadBasis`: the always-asked facts and `GoverningCode.StaleFacts`). Before the first check nothing
   changes.
2. **"None of the others" is the architect's statement, never Gordium's.** Ticked, it chooses the "none" answer
   (No; Yes on a "has none" tick; None for the smokeproof enclosures) for exactly the lines blank **on screen** when it
   is ticked, and nothing else: a line answered, in the model or the form, keeps its answer. A line folded under a
   closed "N more" is never answered unseen (Revit eval 2026-12-15): it stays blank, the card says how many are left
   there ("3 lines under “16 more” are blank and not covered: open “16 more”…"), and with the fold open the box covers them
   too. (Chosen over opening the fold on the tick: the statement is then always made over lines already in view, as
   the sleeping rooms' "the others" covers only the rooms the tab shows.) Unticked, it takes back exactly the
   choices it made and still holds (a line answered by hand since keeps that answer). Nothing is written until Save.
   The words beside it say whose statement it is and what follows: the rules that apply only where a building has one
   are set aside as not applicable, resting on the statement (never a pass). A "has none" claim's source says the
   architect ticked it.
   **A basement the model shows is never stated none** (Revit eval 2026-12-15, U2: on Europa, one click on "None of
   the others" stated "no basements" beside a Basement Floor level 7'-4 1/2" down with a room on it; with nothing else
   in the way, the checker took the claim and the basement rules read "doesn't apply"). Now, refuse-only: the checker
   (`has_none.below_entrance`) and the add-in (`HasNone.BelowEntrance`, a blocker on the tick, over the rooms and doors out the description sends) refuse "no basements"
   beside a floor of rooms more than 4 ft below the lowest door to the outside, the way in at the ground (a door out
   upstairs, to a balcony, a deck or an exterior stair, stands above the ground; a walk-out, a floor with its own door
   out, is left to the comparison with the ground given) (or, with no door out read, below other rooms' floors by that
   much): about half a story, more than a step down within a floor (Europa's mercantile is
   10 3/4" down) and less than any story under another. After a check that found one (`basement_shown`), the Basements
   line says "The model shows one: Basement Floor (−7'-4 1/2"), 2 rooms. Answer it by hand." and "None of the others"
   leaves it blank. A tick stated Yes but not used (held back by the add-in or refused by the checker,
   `has_none_not_used`) is said so in What changed: "…: Yes, stated, but not used: <why>", never as used.
3. **A blank stays blank.** A line left blank is not stated, never No: nothing is sent for it and every rule reading it
   needs review (principle 4). The card never blocks a check: it is no numbered step.
   The Smokeproof enclosures line (All / None / Some) too (Revit eval 2026-12-15, C3): a blank one is unanswered and
   asked where an answer settles a rule, as any line; it is not among `code_scope.BLANK_IS_AN_ANSWER` (the standpipe and
   fire alarm facts, whose blank the architect is told to give as an answer). Some is sent as "some"
   (`code_scope.SOME_SMOKEPROOF`, `SmokeproofWords.Some`): stated, so never asked again, but it settles nothing, so
   the rules reading it (909.20 and its parts, 1023.12.1, 1023.12.2) stay needs review, never met. (A blank had been
   read as Some: on the twelve-unit building 16 rules waiting on it and Smoke control were never asked and were filed
   as rules to check by hand.)
4. **More facts no longer holds these lines** (they are on the card, never twice).

**How we know:** `BuildingChecklistTests` (the statement answers only blank lines and takes back only its own; it
reaches the request as the architect's; a blank checklist sends nothing; the eval tool states what the card states;
after a Residential Code check no unread building line shows and every one comes back on a deciding change; the
statement never answers a folded line; a basement the model shows is said and never stated none; a tick not used is
said so), `HasNoneTests.No_basements_is_held_back_beside_a_floor_of_rooms_below_the_door_out` (and, over what the description
sends, as the checker reads it: an upstairs door into a space with no Room, an upstairs door out and a demolished room
below hold nothing back),
test_has_none_below_entrance.py (Europa-shaped synthetic data: the claim refused, with a balcony door upstairs too; a
step down, upper stories, an upstairs balcony door over the ground floor and one floor still taken; a walk-out left to
the ground given), test_code_scope.py's unread-facts and basement tests (the checker's side),
the renders 03d and 03e (each line drawn once, blank lines with no answer, the statement said to be the architect's),
and `apps/revit_addin/tools/evals/building_checklist_eval.py` on the twelve-unit building: rules needing review 498 →
302, fails unchanged (2), and with the checklist blank no rule reading one of its facts passes.

## A4: count tasks, not rules

**Superseded (GOD-121, 2026-12-21):** every filter counts rules now, the same on the button, the tree, the list, the verdict line, the Summary and Excel: [2026-12-21_one_count_per_filter.md](2026-12-21_one_count_per_filter.md). **Superseded in part (GOD-20, 2026-12-18):** the buttons are now ✕ Fail · Needs input · "Architect review" · ✓ Pass · All
(Checklist, Questions and Fixes are Needs input; Your call is "Architect review"): [2026-12-18_filter_names.md](2026-12-18_filter_names.md).

1. **One row of buttons, as before, relabeled to jobs.** ✕ Fail · Checklist · Questions · Fixes · Your call · ✎ Check by
   hand · ✓ Pass · All (`PaneTree.Filters`). Fail and Pass count rules (`RuleWork`, as before); each job's button counts
   the checker's own asks (`PaneJobs.Of`): a checklist fact asked, each once (whatever rules ask it), another question,
   each once, a fix in the model **by cause**, and Your call the rules with a call still open, one per rule (the checker
   keys a decide ask per place; the live eval's U9: Europa's Your call said 317, its asks, over 70 rules, now 70). Each
   row, and each folded rule line, says the job its button says ("Question", "Fix", "Your call": a call's row said
   "Check by hand"), its status, colour and counts unchanged. Check by hand stays a button until A5 moves those rules
   to their own folded section.
2. **A fix's cause** (`PaneJobs.CauseOf`): the checker keys a model fix `model:{part kind}:{measure}:{reason}`
   (design_checker/panel_data.py); one cause per part kind and reason, the element ids a reason lists taken out (the
   twelve-unit's 54 doors "another story's occupants may pass through the door" are one fix), a reason left empty one
   per part kind. A mark in the model, a survey or a measure is its own fix. Counting only: no verdict moves.
3. **Each button still filters the same tree.** A job's button keeps the results that ask that job, and every fail
   (safety rule 2); the code-book → chapter → section tree, its lines' rule counts and colours, are unchanged. "Needs
   you" is no button: it stays the list a result's "Answer N questions" opens, each question once.
4. **The pane's line under the verdict counts jobs** (`PaneJobs.Line`): "2 fail · 100 to do · 272 to check by hand,
   calls included · 8 not checked yet" (the passes are the ✓ button's, beside it: the words before the first fail stay
   under 100, render 40). The rules to check by hand stay RuleWork's
   count, the ✎ button's and the tree's (one count); a rule with a call (a decide ask) is one of them and its call a
   thing to do, which the line says. Once every place of a call's rule is ticked "Done, I checked it", the call is done,
   no longer counted or listed under Your call, and the rule is said done in the line (review rounds 1 and 2). An older
   checker's answer, which tells nothing apart, counts no job. The verdict word and status are the same everywhere; the Summary, Excel and
   the ribbon's badge keep the rule counts (a permit's record counts rules).

**How we know:** `PaneJobsTests` (on the four-unit and twelve-unit answers: the rules asking a checklist line, a
question or a fix are exactly `RuleWork`'s rules waiting on you; each job is each ask once, Your call each rule with
a call once (however many places' asks); each row and rule line says its job; each job's button shows
exactly its results and every fail; the Summary's line unchanged), the renders (the buttons' words, the line's things
to do, a job's button filtering), and `tools/flow_metrics` before and after.

## A5: "For you to check against the code's words"

**Superseded (GOD-20, 2026-12-18):** the section is removed; its rules are listed under "Architect review":
[2026-12-18_filter_names.md](2026-12-18_filter_names.md).

1. **The rules left to the architect's own check** (in review, nothing asked, no call to make: the checker's "confirm"
   alone; `NotCheckedYet.Rules`, `RuleWork.ByHand` less the rules with a call, which are things to do) **leave the
   pane's line and the filter buttons**: Check by hand is no button. Only where nothing else is open does the line point
   to them ("221 rules for you to check below"), so a Needs review is never left unexplained.
2. **One folded section at the list's foot**, before Details, whatever the filter: "For you to check against the code's words ·
   36 sections, 221 rules" (the twelve-unit; 237 before eval C3 asked the 16 rules waiting on the
   smokeproof line). Named so after the live Revit eval of 2026-12-15 (finding U11): its
   first name, "Gordium doesn't check these yet", read as the line's "8 not checked yet" (rules with nothing to check
   them by) and By code's "Not checked by Gordium yet: Chapters…", which mean something else; these are rules Gordium
   has and leaves to the architect to compare with the code's words. Opened: by chapter in the code's order, one line per section, each rule in
   exactly one line (the first section, in the code's order, holding a place of it).
3. **Each line has the existing "Done, I checked it"**, ticking every open place of its rules together (one save, one
   Ctrl+Z), kept on Project Information as a row's tick is. Never a pass: the rules stay open, the verdict never takes
   them, the Pass count never moves. The fold says how many of its rules are done.
4. **The tree is unchanged**: its rows still list these rules where they are, with their row ticks; the Summary, Excel
   and the badge keep their rule counts.

**How we know:** `NotCheckedYetTests` (on the four-unit and twelve-unit answers: every rule in exactly one line, the
lines plus the calls are `RuleWork`'s by-hand rules, the fold at the foot under every filter, a line's tick ticks every
place and never moves a verdict or a pass), and the renders 40g and 40i.

## A3: the checklist biggest first, moot ones hidden

1. **The checker says, per Setup fact, how an answer to it settles rules** (`setup_facts.settling_detail`, in its
   answer as three parts): `setup_fact_rules`, the rules its answer settles **on its own** (every other blank fact
   left blank); `setup_fact_rules_with`, the rules it settles only beside other answers, with the facts those rules
   read (`elevators`: 9 alone, 13 more with `shafts_or_floor_openings`, whose rows read `shafts_or_floor_openings or
   elevators`); `setup_fact_whole`, the facts that move the governing code, an occupant load or the routes, which are
   never given a number (any rule may move). Words only: an order, never part of a verdict. The goldens change only
   by these parts (`apps/revit_addin/tools/evals/goldens_same_but.py`).
   *Eval fixes (Revit eval 2026-12-15, C6):* the first count joined the two (Elevators showed 22, Smokeproof
   enclosures 17 where 2 settle alone, Shafts 13 where none do) and counted a whole-check fact as every rule of the
   laws run (the twelve-unit's Assembly spaces showed 907, where answering all 25 lines moved 200), so both sorted
   above lines that settle more.
2. **The card asks the biggest first** (`BuildingChecklist.Items`), by what a line's answer settles on its own: the
   lines that settle rules alone, the most first, each saying its count ("29 rules", or "9 rules" and "13 more rules
   with Shafts or floor openings"); then the lines that settle rules only beside another answer ("13 rules with
   Elevators or lifts": shown, never hidden as moot); then the lines that can move the whole check ("can change results across the
   check"); then the lines not counted, in the card's order: the "has none" ticks, and the lines already answered (the
   checker counts the facts left to answer; an answered line keeps its answer shown). A stable order: two of one count
   keep the card's. A choice of the use or a core fact not yet checked again drops the counts (the card's own order)
   until the next check, as the facts that settle are dropped. While no counts are held (before the first check,
   after Revit restarts: they are kept for the session only, or a core fact changed since) the card says "How many
   rules each line settles, and the biggest first, show after the next check." (eval 2026-12-15, U7), never an order
   that only looks ranked. On the card the count a line settles alone stands beside its answers, and the rest (what it
   settles only with other answers, or "can change results across the check") under its title (2026-12-21: beside the
   answers a long count left a title a letter wide).
3. **Moot ones hidden** as before: a line the last check said can settle no row is not asked (`setup_facts`); an answer
   saved and checked again hides what it made moot. The results tree is untouched.

**How we know:** `test_setup_facts.py` (the three parts cover `setup_facts`, each fact once; stating a fact either way,
the others blank, moves exactly the rules its count says, by whole checks; Elevators 9 and 13 more with Shafts),
`BuildingChecklistTests` (biggest first by what settles alone, the words of each kind of line, on hand counts and on
the four-unit and twelve-unit answers), and render 03f.

## A2: the checklist pre-ticked from the model

1. **What Revit draws is read with the Setup form** (`RevitMarks.ReadDrawn`): every Ramp, every Shaft Opening, every
   family instance whose family or type name says elevator, lift, escalator or moving walk as whole words ("_" and "-"
   separating them: a "Stair Lift" is a platform lift) in Vertical Circulation, Specialty Equipment, Generic Models or
   Mechanical Equipment, and in Vertical Circulation (Revit's own category for elevators since 2022) any other but one
   named only a stair or ramp (a ramp-named one read as a ramp)
   (`ChecklistFromModel.IsElevatorInstance`: "M_Elevator-Electric" is one, a "Liftgate" isn't). Only what is in the
   design checked (its phase, its design option) counts.
2. **Drawn: a suggestion with what was found** ("From the model: Yes · drawn in elevator or lift families: Elevator -
   Hydraulic (Specialty Equipment)"; "2 shafts or floor openings drawn: …"), taken only by the architect's click on "Use what the model shows (N lines)". Nothing is
   chosen by itself. Yes is the safe side: it keeps the feature's rules a person's check.
3. **None drawn: said, never suggested as none** ("none found: …", with where it looked): a model may hold only part of the building, a
   lift may be drawn as a plain box, a floor opening may be cut by a floor's own boundary. Nothing found is never "none".
   *Amended 2026-12-21 (GOD-97):* where the last check proves more than an absence (the ground read below every floor,
   every stair stated and measured a stairway), it offers a reading of none on the line, taken only by the same click
   ([what the model shows none of](2026-12-21_none_as_reading.md)).
4. **"None of the others" never answers "none" on a line the model draws one on**: it stays blank for the architect,
   and the card says so; the box's count and words are the lines it covers (`BuildingChecklist.Coverable`).
5. **Exterior exit stairways aren't read**: whether a stair is outside the building isn't known from Revit's stairs
   alone; the line is asked as before.

6. **Eval fixes (Revit eval 2026-12-15).** *C2:* more elevator names are read ("Car Elevator", "Vehicle_Elevator",
   "Moving Walkway", "MovingWalk", "Travelator", "Stairlift", "Platformlift", "Homelift", "Wheelchairlift", "LULA",
   "VPL", "Inclinator"); the car, vehicle, auto and truck exclusion sets aside a garage car *lift* only, never an
   elevator; the sewage lift station, car lift, liftgate and uplift anchor stay out. A dumbwaiter isn't an elevator
   under this line (ASME A17.1, adopted by BCNYS 3001.2, defines it apart: a car for materials only, while the line's
   rules, 1003.7, 1009, 1023.10, 3006, are about people), but its hoistway is a shaft (BCNYS 3002.1: "elevator,
   dumbwaiter and other hoistway enclosures shall be constructed in accordance with Section 713"), so a dumbwaiter
   drawn is read on the Shafts line. *S1:* the read covers linked models loaded (their own links once more; only what
   is never demolished there and in no secondary design option, as a link's phases can't be told against the host's),
   floor openings (Opening by face or vertical), and holes in a floor's sketched outline; where none is found the line
   says where it looked, naming the categories names are read in ("none found: no Shaft Opening, floor opening or hole
   in a floor's outline, and nothing in Vertical Circulation, Specialty Equipment, Generic Models or Mechanical
   Equipment named a dumbwaiter, in this model or its loaded links"; names aren't read in every category, as a "Lift
   and Slide" door or a "Lift-top" table isn't a lift, and one read as drawn is sent to the checker, which then refuses
   the architect's No); where something couldn't be read (a link not loaded or unreadable, a floor's outline, an
   opening's outline or box: such an opening can't be told from a stair's enclosure, so it is never a sure shaft)
   the line says so, suggests nothing, and "None of the others" never covers it (an element of this model whose outline
   can't be read counts only where it is itself in the design checked, by its own phase and design option, and those
   that do are counted together: "2 openings' outlines couldn't be read"). The
   Elevators line's words say Vertical Circulation is read but for its stairs, ramps and dumbwaiters. A linked model's features and gaps
   carry the phase and design option of the link instance they are read through in this model (a link inside a link:
   its top instance's), so a link placed only in a secondary option, or demolished, is filtered as the host's own
   elements are: it suggests nothing, isn't sent, and leaves no line unsure. *Live run on Snowdon Towers (2026-12-16):*
   the Elevators line said "16 elevators or lifts drawn", counting 15 "Elevator Door-Center" families. Which
   elevator-named families are a whole elevator and which its doors or parts can't be told from their names (every
   guess tried flipped a case in review rounds 2 to 4: "Passenger Elevator Door", "Elevator - Center Opening Doors"),
   so the line no longer claims a count of elevators: it names the families drawn, with their categories ("drawn in
   elevator or lift families: Elevator-Hydraulic : 3500 lbs (Vertical Circulation), Elevator Door-Center : 48" x 84"
   (Specialty Equipment)", the first two and "and N more"). The Yes and `features_drawn` are unchanged: every one is
   sent. The Ramps and Shafts lines keep their counts (Ramp elements, Shaft Openings and floor openings are Revit's own
   categories, not name guesses). An Elevators or Shafts No the model's drawing overrules (sent as `features_drawn`,
   so the checker doesn't use it) is said in What changed: "No, stated, but not used: the model shows elevator or lift
   families drawn (…)", or "… the model shows 2 shafts or floor openings". *S2:* an opening a stair stands in
   (a stair's box centred in its outline, heights meeting) may be an interior exit stair's enclosure, which isn't one
   of the Shafts line's, or an open stair's opening, which is: it is said apart, never suggested on its own, never
   covered as none, and never sent to the checker as a shaft drawn. *C1:* the description now sends
   `features_drawn` (`ChecklistFromModel.FeaturesDrawn`: elevators and shafts in the design checked, none a stair
   stands in), so the checker's guard holds: an architect's No over a drawn elevator isn't taken. What couldn't be read
   isn't sent (it never overrules the architect's own answer).

**How we know:** `ChecklistFromModelTests` (drawn suggested with its words, none drawn only said with where it looked,
a demolished one not read, nothing chosen by itself, "None of the others" never over a drawn or unsure line, the
whole-word elevator names with the eval's missed ones, a dumbwaiter a shaft, a floor's holes, an opening a stair stands
in, `features_drawn` sent) and render 03g. On Revit itself (the reading of real elements, links, floors' sketches):
the Windows trial's live checks.
