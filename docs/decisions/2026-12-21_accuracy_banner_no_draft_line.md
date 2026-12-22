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
   (±2'-0")"), a grade not set or assumed flat ("Grade: not set"). A surveyed lot and a grade read from the model's spot
   grades show nothing (`AccuracyWarnings`). The Rhino commands beside them ("Pick survey lot lines…", "Set grade…") are
   never shown in Revit.
2. **"Grade: not set" is true of a Revit check.** The add-in sends the model's spot grades (finished or not, as the
   project's `grade_from` says) as the site description's grade; the measuring puts them in the facts the header reads.
   No spot grades sent: "not set"; some: "3 spot grades (finished)" (`test_revit_accuracy_header.py`).
3. **No "draft rules" sentence anywhere.** Taken out of the pane's Details, Project details' Summary step, the saved
   Summary, the ribbon's About, the workbook's zoning worksheet note and Codes summary, and the checker's header (so
   Rhino's panel no longer leads its second line with "Draft rulebook"), the permit sheets' footer and the Rhino report's
   title. The Summary keeps its heading "Not a permit or
   an approval; every needs review is for the architect". Nothing about the rules themselves changes: they stay
   `status: draft` and the approval fields stay in the format, unused: approval is deferred (CLAUDE.md principle 2).

Also the permit sheets' footer ("Prepared with Gordium: verify before submission", `permit_sheets/sheets.py`) and the
Rhino report's title ("GORDIUM | … (checked by code)", `project_report/report.py`): Ben, 2026-12-21, "remove" everywhere.
"Not a permit or an approval" stays wherever it already appears.

## How we know

`AccuracyWarningsTests` (the four-unit apartment's real header reaches the model, the Summary and the pane; a survey and
spot grades show nothing; the draft sentence is in no add-in source file, the About box or the Summary),
`test_revit_accuracy_header.py`, and the pane renders' check that the banner says each of the checker's lines.
