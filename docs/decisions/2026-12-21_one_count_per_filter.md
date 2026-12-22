# One count per filter, the same everywhere (2026-12-21)

**Purpose:** why every filter of the Revit results pane counts rules, and how the button, the tree, the list, the verdict line, the saved Summary and Excel say one number for each.\
**For:** engineers changing the pane's counts, its filters, the Summary or the workbook's verdict line; Ben; reviewers of GOD-121.\
**Kept current by:** the engineer who changes what a filter counts or holds, in that same PR.

GOD-121 (Ben approved 2026-12-21, part of the Dec 21 readiness batch, GOD-118). The Dec 19 audit of the results pane found
each filter said different numbers in different places. On the twelve-unit test apartment, Needs input read 121 on its
button (things to do), ?244 on the tree's book line (rules) and listed 91 rows; "Architect review" read 82 and ✎251. The
verdict line said "210 to do" (jobs), the Summary "253 rules wait on you · 253 to review" (rules).

## The decision

1. **Every filter counts rules, each rule once, at its worst place** (Ben's rule of 2026-12-06: count rules, not places).
   One function says which rules each filter holds (`PaneTree.FilterRules`), and everything reads it:
   - **✕ Fail:** the rules that fail somewhere.
   - **? Needs input:** the rules in review any of whose places asks something to put in the model (a question about the
     project, a checklist line, a mark, a fix in the model, a survey, a measure: `ResultViews.NeedsInput`).
   - **✎ "Architect review":** every other rule in review: a call the code leaves to the architect, an open question about the
     law (GOD-20 filed it here; it used to count as "waits on you" in the tree), the code's words to check.
   - **✓ Pass:** the rules that comply everywhere.
   Needs input and "Architect review" split the rules in review exactly: none in both, none in neither. An older checker
   that tells nothing apart has every rule in review under "Architect review" (review round 1 of GOD-20).
2. **The same number in six places:** the button; the tree (the books' lines add up to it; under a filter each line counts
   that filter's rules alone, and the fails); the list (a filter lists every open place of exactly its rules, and every
   fail); the verdict line ("Does not comply · 2 rules fail · 253 need input · 253 for “Architect review” · 8 not checked
   yet"); the saved Summary (it prints the pane's line); and Excel (the checker's `present.verdict_line`, a copy of
   `CalmPane.CountLine` pinned against it).
3. **Why rules, not jobs.** Plan A4 (2026-12-15) counted the two middle buttons in jobs (a fix by cause, a question once, a
   law section once), to show fewer, task-sized numbers. Jobs can't add up in the code-book tree: one cause (the door
   occupant load) spans 57 rules in many sections and two books, so no tree line or list can show each job exactly
   once, and the GOD-28 promise ("counts that add up") breaks. Rules partition the tree exactly, and the Summary and Excel
   already counted rules (a permit's record counts rules). The task-sized view stays where it fits: "What holds most
   results back" names the biggest causes, and the list groups repeated results by cause (GOD-17).
4. **Grey rows say what they are.** A place a rule doesn't apply to says "○ Doesn't apply", one met as the architect stated
   says "= Met as you stated"; "– Not checked" (and the tree's "–") means only that Gordium didn't check it.
5. **What Gordium checks is said, from the answer.** Under the verdict: "Gordium checks rules from Zoning articles II and V
   and Building Code chapters 3–10. The rest of each code book is not part of this check." (`CalmPane.ScopeLine`: each
   chapter or article of the code-book tree that holds a rule, never typed in), followed by the codes in force Gordium
   doesn't check (GOD-21). A design with nothing open is "Complies with the rules Gordium checks".

## How we know

- `OneCountPerFilterTests` on both test apartments: for each filter, button = tree total = the books' lines under the
  filter = the rules listed = the verdict line's number = the Summary's = Excel's (`present.export_line` run on the same
  answer); the two job filters split the rules in review exactly; no row the checker decided says "Not checked"; the scope
  line names exactly the chapters holding rules, and a Chapter 29 brought in changes it.
- `PaneTreeTests`, `PaneJobsTests`, `ArchitectReviewTests`, `HandChecksTests`, `SameCountsEverywhereTests`,
  `ExportVerdictTests` and `test_present.py` updated to the new words and counts; the pane renders check the same on both
  apartments' screens.

## Superseded

The counting of plan A4 ([2026-12-15_fewer_questions.md](2026-12-15_fewer_questions.md)) and item 4 of
[2026-12-18_filter_names.md](2026-12-18_filter_names.md).
