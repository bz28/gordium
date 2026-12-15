# Fewer questions: the building checklist, tasks not rules, "not checked yet" (2026-12-15)

**Purpose:** why the Revit add-in asks the building-wide "does it have X?" facts once on Setup, counts tasks not rules, and lists what Gordium doesn't check yet apart, and the rules that keep each from ever reading as a pass.\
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
2. **"None of the others" is the architect's statement, never Gordium's.** Ticked, it chooses the "none" answer
   (No; Yes on a "has none" tick; None for the smokeproof enclosures) for exactly the lines blank when it is ticked, and
   nothing else: a line answered, in the model or the form, keeps its answer. Unticked, it takes back exactly the
   choices it made and still holds (a line answered by hand since keeps that answer). Nothing is written until Save.
   The words beside it say whose statement it is and what follows: the rules that apply only where a building has one
   are set aside as not applicable, resting on the statement (never a pass). A "has none" claim's source says the
   architect ticked it.
3. **A blank stays blank.** A line left blank is not stated, never No: nothing is sent for it and every rule reading it
   needs review (principle 4). The card never blocks a check: it is no numbered step.
4. **More facts no longer holds these lines** (they are on the card, never twice).

**How we know:** `BuildingChecklistTests` (the statement answers only blank lines and takes back only its own; it
reaches the request as the architect's; a blank checklist sends nothing; the eval tool states what the card states),
the renders 03d and 03e (each line drawn once, blank lines with no answer, the statement said to be the architect's),
and `apps/revit_addin/tools/evals/building_checklist_eval.py` on the twelve-unit building: rules needing review 498 →
302, fails unchanged (2), and with the checklist blank no rule reading one of its facts passes.

## A4: count tasks, not rules

1. **One row of buttons, as before, relabeled to jobs.** ✕ Fail · Checklist · Questions · Fixes · Your call · ✎ Check by
   hand · ✓ Pass · All (`PaneTree.Filters`). Fail and Pass count rules (`RuleWork`, as before); each job's button counts
   the checker's own asks, each once (`PaneJobs.Of`): a checklist fact asked (whatever rules ask it), another question,
   a fix in the model **by cause**, a call the code leaves to the architect. Check by hand stays a button until A5
   moves those rules to their own folded section.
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
question or a fix are exactly `RuleWork`'s rules waiting on you; each job is each ask once; each job's button shows
exactly its results and every fail; the Summary's line unchanged), the renders (the buttons' words, the line's things
to do, a job's button filtering), and `tools/flow_metrics` before and after.

## A5: "Gordium doesn't check these yet"

1. **The rules left to the architect's own check** (in review, nothing asked, no call to make: the checker's "confirm"
   alone; `NotCheckedYet.Rules`, `RuleWork.ByHand` less the rules with a call, which are things to do) **leave the
   pane's line and the filter buttons**: Check by hand is no button. Only where nothing else is open does the line point
   to them ("237 rules for you to check below"), so a Needs review is never left unexplained.
2. **One folded section at the list's foot**, before Details, whatever the filter: "Gordium doesn't check these yet ·
   36 sections, 237 rules" (the twelve-unit). Opened: by chapter in the code's order, one line per section, each rule in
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

1. **The checker counts, per Setup fact, the rules an answer to it can settle** (`setup_fact_rules` in its answer:
   `setup_facts.settling_where`'s rules, counted; a fact that moves the governing code, an occupant load or the routes
   counts every rule of the laws run). Words only: an order, never part of a verdict. The goldens change only by this
   new part (`apps/revit_addin/tools/evals/goldens_same_but.py`).
2. **The card asks the biggest first** (`BuildingChecklist.Items`): the lines the last check counted, the most rules
   first (a stable order), each saying its count ("29 rules"); the lines not counted after, in
   the card's order: the "has none" ticks, and the lines already answered (the checker counts the facts left to
   answer; an answered line keeps its answer shown). A choice of the use or a core fact not yet checked again drops the counts (the card's own order)
   until the next check, as the facts that settle are dropped.
3. **Moot ones hidden** as before: a line the last check said can settle no row is not asked (`setup_facts`); an answer
   saved and checked again hides what it made moot. The results tree is untouched.

**How we know:** `test_setup_facts.py` (the counts are the same facts as `setup_facts`, each 1 or more; stating a fact
either way moves no more rules than its count says, by whole checks), `BuildingChecklistTests` (biggest first, on hand
counts and on the four-unit and twelve-unit answers), and render 03f.

## A2: the checklist pre-ticked from the model

1. **What Revit draws is read with the Setup form** (`RevitMarks.ReadDrawn`): every Ramp, every Shaft Opening, every
   family instance whose family or type name says elevator, lift, escalator or moving walk as whole words ("_" and "-"
   separating them: a "Stair Lift" is a platform lift) in Vertical Circulation, Specialty Equipment, Generic Models or
   Mechanical Equipment, and in Vertical Circulation (Revit's own category for elevators since 2022) any other but one
   named only a stair or ramp (a ramp-named one read as a ramp)
   (`ChecklistFromModel.IsElevatorInstance`: "M_Elevator-Electric" is one, a "Liftgate" isn't). Only what is in the
   design checked (its phase, its design option) counts.
2. **Drawn: a suggestion with what was found** ("From the model: Yes · 2 elevators or lifts drawn: Elevator - Hydraulic
   (Specialty Equipment)"), taken only by the architect's click on "Use what the model shows (N lines)". Nothing is
   chosen by itself. Yes is the safe side: it keeps the feature's rules a person's check.
3. **None drawn: said, never suggested as none** ("none in the model"): a model may hold only part of the building, a
   lift may be drawn as a plain box, a floor opening may be cut by a floor's own boundary. Nothing found is never "none".
4. **"None of the others" never answers "none" on a line the model draws one on**: it stays blank for the architect,
   and the card says so; the box's count and words are the lines it covers (`BuildingChecklist.Coverable`).
5. **Exterior exit stairways aren't read**: whether a stair is outside the building isn't known from Revit's stairs
   alone; the line is asked as before.

**How we know:** `ChecklistFromModelTests` (drawn suggested with its words, none drawn only said, a demolished one not
read, nothing chosen by itself, "None of the others" never over a drawn line, the whole-word elevator names) and render
03g. On Revit itself (the reading of real elements): the Windows trial's live checks.
