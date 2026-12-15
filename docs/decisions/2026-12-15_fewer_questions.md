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
