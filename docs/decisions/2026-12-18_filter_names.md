# The results pane's filters: Fail, Needs input, "Architect review", Pass (2026-12-18)

**Purpose:** why the Revit results pane's filter buttons are Fail, Needs input, "Architect review" and Pass (and All), what each holds, and why the "For you to check against the code's words" section was removed without hiding a result.\
**For:** engineers changing the pane's filters, its jobs (`PaneJobs`) or the checker's ask kinds; Ben; reviewers of GOD-20.\
**Kept current by:** the engineer who adds an ask kind or a filter, or changes what a filter holds, in that same PR.

Luke's Linear issue GOD-20, approved by Ben on 2026-12-18 with the defaults below: "Fixes" read like failures and was
confused with Fail; the filters should say what each means. Before, the buttons were ✕ Fail · Checklist · Questions ·
Fixes · Your call · ✓ Pass · All, and the rules Gordium leaves to the architect's own check sat apart, in a folded
section at the list's foot, "For you to check against the code's words" (the twelve-unit building: 36 sections).

## The decision

1. **Four filters, in this order, then All** (`PaneTree.Filters`):
   - **✕ Fail:** measured, and the rule is broken (unchanged).
   - **Needs input** (was Fixes, with Checklist and Questions): something to add, mark or measure in the model before
     Gordium can check the rule. Not a failure.
   - **"Architect review"** (was Your call): places where the code leaves the decision to the architect.
   - **✓ Pass:** measured and compliant (unchanged).
   - **All** stays the unfiltered view.
2. **Which goes where is the checker's own ask kind, never a rule's or an element's name** (`PaneJobs.JobOf`). Ben's
   default for the old Questions filter: a question goes to Needs input when the model can answer it (something
   drawable, markable or measurable), otherwise to "Architect review". So:
   - **Needs input:** `mark` (a fact stated on Project Information, a building checklist line, a mark on an element),
     `fix_model`, `survey`, `measure`.
   - **"Architect review":** `decide` (a decision the code leaves to judgment), `open_question` (the law reads more than
     one way: the model can't answer it), `confirm` (the code's words to check), and every other result in review that
     asks nothing to put in the model, and every open place of a rule to check by hand.
3. **The section "For you to check against the code's words" is removed.** Its rules (`RuleWork.ByHand` less those
   with a decision) are under "Architect review" now: every open place of each (`RuleWork.ByHandPlaces`, a place not checked
   yet included) is listed under "Architect review", in the same code-book tree as every other filter. None of them was
   reachable under Your call before (by its own definition the section held the rules with no decision), so all of
   them moved, none was dropped. Under "Architect review" they stay grouped by their law section (the code book's own
   section, the one the tree already draws), and each section that holds any has one "I checked the N by-hand
   rules here" tick at its head (Gordium's default, chosen while working autonomously at Ben's request, 2026-12-19, restoring plan A5's
   section tick): it ticks every open place of exactly that section's rules to check by hand, each place's own "Done, I
   checked it" fingerprint, so a result that changes later (a fail among them, or a call to make that comes up since:
   review round 5) drops its tick, never carried over. A call or an open question the same section lists stays open, and
   the tick's hover says so (review round 5); each result keeps
   its own tick too, and a rule ticked done stays under "Architect review" in its section's "Checked by you".
4. **Counts** *(superseded 2026-12-21 by [one count per filter](2026-12-21_one_count_per_filter.md): every filter counts rules everywhere; an open question about the law is under "Architect review", by rule, too).* Needs input counts things to do, each once (a checklist line, a question, a fix by cause, as before);
   "Architect review" counts a call or an open question one per rule (as Your call did), and the rules to check by hand
   one per law section, less those ticked done (a section once every place of its rules is ticked). The line under the
   verdict says the two buttons' counts as "N to do" and, the sections among them, "M sections to check by hand" (the
   twelve-unit building's held answer: "2 fail · 113 to do · 36 sections to check by hand · 8 not checked yet"), and "N rules checked by you" for rules
   ticked done, which are still open. The Summary, Excel and the ribbon's badge keep the rule counts, as before.
5. **Only labels and grouping change.** No status, colour, verdict or rule count moves: a result's status is its
   verdict's under every filter, no filter hides a fail, and every result stays listed under All. Every result waiting
   on the architect is under Needs input or "Architect review", so none is reachable under All alone: an answer from an
   older checker, which asks nothing the pane can tell apart, has each of its results in review under "Architect review"
   too (review round 1). A row says "Architect review" only where it is itself waiting on the architect; a place of a
   rule to check by hand that Gordium hasn't checked yet is listed there but keeps its own word, "Not checked".

## How we know

- `ArchitectReviewTests` (the four-unit and twelve-unit answers, and every answer in GORDIUM_GROUP_EVAL's folder):
  rule by rule, every open place of every rule the section listed is under "Architect review"; every result under All,
  every fail under every filter, every pass under Pass, every result waiting on the architect under Needs input or
  "Architect review"; each result's status the same under every filter. It fails if any result becomes unreachable.
- `PaneJobsTests`: the order and words of the buttons, each job filter showing exactly its results and every fail, the
  ask kinds' mapping, the counts.
- The pane renders (40b Needs input, 40d its button clicked, 40l "Architect review", 40g ticks said in the line) and the
  eval on the seven live Revit test models in the PR: per-filter counts before and after, no status changed.

## Superseded

Plan A4's button names and plan A5's section ([2026-12-15_fewer_questions.md](2026-12-15_fewer_questions.md)).
