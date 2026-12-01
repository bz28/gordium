# The results by chapter: the pane's first view, in the Gordium colours (2026-12-01)

**Purpose:** what the Revit pane shows first after a check (one box per code chapter, its clauses, each clause's words and what the design did), the code menu that filters it, the three result states and the Gordium colours, and the rules that keep any of it from reading as a pass.\
**For:** engineers changing the pane (apps/revit_addin); Ben; reviewers.\
**Kept current by:** the engineer who changes the chapters view, its glyphs or colours, or the code menu, in that same PR.

Ben's Linear tasks GOD-5 ("UI Update v1") and GOD-6 ("Fixes 11.30.26"), with the decisions agreed with him on 2026-12-01.

## Decisions

1. **Chapters first.** The pane opens on the results by chapter (the switch: Chapters, What to fix, By code; a project left in another view opens there). Each code with results is a heading; under it, one box per chapter (or article, or appendix) in the code's order, showing its clauses' counts. A box opens to its clauses in the code's order, each its number and the code's own short heading ("308.5 Institutional Group I-4, day care facilities") with its glyph on the right, and nothing longer. Chapters that hold a clause that does not comply start open.
2. **A clause** is the code's piece a result is decided on (`in_code.piece`, else its section, else its own rule). Opened, it shows a short plain description (each rule's own name), the code's exact words with their section, book and page (the source is a PDF, so no link), what settles it when it needs review (the checker's ask most of its results wait on), then what the design did: each result as the list's own row (its figures against the limit, Show, its detail, the looked-at tick), the first five, then "Show all".
3. **Three states, always told apart, one glyph each:** ✓ complies (a circle, the Gordium slate), ! does not comply (a triangle, ochre), ? needs review (a diamond, sage). A clause is its worst result: any result that fails makes it fail; any that needs review, isn't checked yet or has a word the add-in doesn't know makes it need review; only the rest comply. "Met (as you stated)" is settled but never a pass: counted and said apart, under its own glyph (the ticked box). A clause whose results all don't apply is said quietly ("Doesn't apply"), never one of the three. Once the model changes, every glyph is the clock and the counts are in the past tense.
4. **Chapters not checked** are named under each code ("Not checked by Gordium yet: Chapters 1, 2, 6, 11–35; Appendices A–E"), and an open chapter names its sections with no rules and those only partly checked, so nobody takes them for passed. A chapter of definitions only, and a reserved one, aren't named. A chapter whose results are all in check sets turned off is checked, never said otherwise: it is named under its code ("In check sets turned off: Chapters 3–5, 7–9"), and a closed box says how many of its clauses are turned off and whether some of its sections aren't checked.
5. **The code menu** at the top filters every view; it is never a starting choice: every code that applies is checked. Its options are the existing check sets: All codes, each phase, each set alone (the [check sets](2026-11-29_check_sets.md) decision's safety rules hold: every fail is listed wherever it is, the headline counts what is left out, the choice is kept on Project Information).
6. **The Gordium colours** for the whole pane, light and dark (Ben: cream #E0D4B8, slate #5D767C, sage #858B74, sand #B8A47D, ochre #A5875A). The cream is the pane, the cards a lighter cream, sand the lines. Words must hold 4.5:1 and a mark 3:1 on what they sit on (WCAG 2.2, tested in `PanelThemeTests`): the slate holds 3:1 on the cream, so the complies glyph is the slate itself; the ochre and the sage don't, so their glyphs are the nearest shades that do (#8C7046, #737962), and words are deeper shades still. The logo (redrawn as a vector until the official file is in the repo) sits at the foot of the chapters.

## How we know

`ChapterViewTests` (grouping, order, counts, the three states, met as stated, the chapters not checked, the code menu, every result in exactly one clause and reachable, never a clause kinder than its results, stale never a verdict), `PanelThemeTests` (every colour's contrast), and the pane renders on CI (`.github/workflows/pane_renders.yml`: the chapters, a chapter and a clause open, the code menu's pick, stale and the foot, for the four-unit and twelve-unit buildings, each checking that a clause shows one glyph and that nothing unsettled wears the complies glyph).

## Not yet

The Excel export of GOD-5 (the Board of Zoning Appeals worksheet), and GOD-6's Setup changes, are later work.
