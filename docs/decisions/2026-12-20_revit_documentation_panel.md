# Revit Documentation: a separate panel for Phase II, steps 01 and 02 (2026-12-20)

**Purpose:** why Phase II's first steps (Confirm room uses, Classify occupancies) are a side panel of their own, with their own checker package, beside Gordium's add-in rather than inside it; and the rules both keep.\
**For:** engineers changing `apps/revit_documentation` or `packages/documentation_steps`; Ben; reviewers of PR 551.\
**Kept current by:** the engineer who changes what the panel reads or writes, its steps, or how its checker is run, in that same PR.

Luke Evans built it from Iwo Wicinski's Phase II deck (pages 1 to 8: the architect states each room's use, then its occupancy group under the 2025 Building Code of New York State, before any egress check). It is a draft for Ben to decide how this code should join the product; it changes no check Gordium already makes.

## Decisions

1. **Its own add-in and its own package.** `apps/revit_documentation` installs under its own name, add-in id and folder (`%LOCALAPPDATA%\GordiumDocs`), so it never replaces or reloads Gordium's add-in. Its checker, `documentation_steps`, is a package of its own run as a worker (`python -m documentation_steps serve`, one JSON line in, one out), the same shape as Gordium's worker, so either can change without the other.
2. **Plain code reading the code book, no AI.** Room uses come from Table 1004.5's rows and Chapter 3's example lists (`rules/uses.yaml`); a group comes from Chapter 3's own conditions (`rules/decisions.yaml`: small assembly under 50 people, accessory uses, care by ages and counts). Every answer cites its section, and its quote is compared letter for letter with the code's text (`tests/test_quotes.py`, run where the text is present; the text is not in the repository).
3. **Never a pass on a missing answer.** A room whose use, area, occupant load or a condition its group turns on is unknown is asked for it; it is never shown as settled.
4. **Nothing is written to the model without a click.** The panel suggests; a room's use and group are written as shared parameters only on the architect's own click (facts about their project; approving Gordium's rules is deferred, as for every rule), each click one undoable change.
5. **IBC only.** Only the Building Code's groups are offered; a project under the Residential Code is outside these steps.
6. **Floor plans only.** The architect picks which floor plans the steps read; 3D views and schedules are not read.

## Left out on purpose

§509 incidental uses; an accessory room with no main room; tenant loads that disagree between rooms; Step 03 (mixed occupancies, §508) and later steps, which come in their own pull requests.
