# The checker's accuracy warnings in the pane, and no "draft rules" line (2026-12-21)

**Purpose:** why the Revit results pane and the saved Summary show where the lot lines and the grade came from, and why the sentence saying the rules are drafts was taken out everywhere.\
**For:** engineers changing the pane's top, the Summary, the workbook or the checker's header; Ben; reviewers of GOD-122.\
**Kept current by:** the engineer who changes what the checker's header says or where it is shown, in that same PR.

GOD-122, decided by Ben on 2026-12-21 (Dec 21 readiness batch, GOD-118).

## The decision

1. **The checker's accuracy lines are shown.** Every answer is headed with where the checker took the lot lines and the
   grade from (`result.view.header`: `lot`, `grade`; `design_checker/present.py`'s `header`). The add-in never read them.
   Now a thin banner above the verdict, and a block at the head of the saved Summary (after "Not a permit…"), say them in
   the checker's own words, **only where they warn**: a lot from the tax map ("Lot lines: tax map, approximate
   (±2'-0")"), a grade not set or assumed flat ("Grade: not set"). A surveyed lot and finished spot grades read from the
   model show nothing (`AccuracyWarnings`); plain spot grades (the existing ground) are said. The Rhino commands beside them ("Pick survey lot lines…", "Set grade…") are
   never shown in Revit. In their place, under a spot grades line that isn't the finished ground, the banner and
   the Summary say what it means in Revit and how to settle it there (`AccuracyWarnings.HowTo`; orchestrator rounds 2–4,
   then GOD-218, #710 and #713, which place finished spot grades and state plain ones finished): "(not stated as
   finished)" gets "Gordium can't tell these spot grades are the finished ground, so building height and stories need
   review: in Project details, answer "Spot grades are the finished ground (no regrading near the
   house)" Yes, or choose Finished spot grades and place them."; "(existing)" gets "These spot grades are the existing
   ground, so building height and stories need review: choose Finished spot grades and place
   them (Project details, More facts, Lot and site)." In main's words (the Ground from mark's): building height and stories
   need review, a safe summary that may over-warn but never under-warns. The zoning count ("Gordium: Stories"), typed or
   not, is marked missing while the ground isn't finished; a typed state count ("Gordium: Stories above grade plane")
   still stands, never checked against the ground. Round 4's narrowing to "stories worked out from the ground" was
   withdrawn after the merge of #713; saying exactly which count waits is GOD-260.
2. **The grade line is true of a Revit check.** The add-in sends the model's spot grades as the site description's
   grade, and the measuring puts them in the facts the header reads. No spot grades sent: "Grade: not set". Finished
   spot grades (Gordium: Ground from = Finished spot grades): "3 finished spot grades you placed (your statement of the
   finished ground)", no banner. Plain spot grades (Ground from = Spot grades) are never said finished unless stated
   (GOD-218, #713: "Gordium: Spot grades are finished ground"): blank, "3 spot grades (not stated as finished)"; No,
   "3 spot grades (existing)". The banner says both, as the code measures from the finished grade (review round 1). With zoning off (the add-in's shipped state) the check runs
   the state books alone: no zoning lot is measured, so no lot line is said, but the grade line is, since those books
   read the ground (Table 504.3's height, egress's story places) (`test_revit_accuracy_header.py`).
3. **No "draft rules" sentence anywhere.** Taken out of the pane's Details, Project details' Summary step, the saved
   Summary, the ribbon's About, the workbook's zoning worksheet note and Codes summary, and the checker's header (so
   Rhino's panel no longer leads its second line with "Draft rulebook"), the permit sheets' footer and the Rhino report's
   title. The Summary keeps its heading "Not a permit or
   an approval; every needs review is for the architect". Nothing about the rules themselves changes: they stay
   `status: draft` and the approval fields stay in the format, unused: approval is deferred (CLAUDE.md principle 2).

Also the permit sheets' footer ("Prepared with Gordium: verify before submission", `permit_sheets/sheets.py`) and the
Rhino report's title ("GORDIUM | … (checked by code)", `project_report/report.py`): Ben, 2026-12-21, "remove" everywhere.
"Not a permit or an approval" stays wherever it already appears.

The workbook keeps its warning to verify, reworded without the draft words ("Prepared with Gordium from its check of
the model. Verify before submission."), on the zoning worksheet, Codes summary and each chapter's tab, as the permit
sheets keep theirs (review round 1).

## How we know

`AccuracyWarningsTests` (the four-unit apartment's real header reaches the model, the Summary and the pane; a survey and
spot grades show nothing; the draft sentence is in no add-in source file, the About box or the Summary),
`test_revit_accuracy_header.py`, and the pane renders' check that the banner says each of the checker's lines.
