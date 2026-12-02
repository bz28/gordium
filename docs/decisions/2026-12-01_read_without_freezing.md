# Reading the model without freezing Revit (2026-12-01)

**Purpose:** how "Check my project" reads a Revit model while Revit stays usable: what moves off Revit's thread, how the rest is read in short slices with a progress line and Cancel, and how a slice read can never mix two versions of the model.\
**For:** engineers changing the add-in's read or the check's flow; Ben (what the architect sees); reviewers of GOD-6's PR 2.\
**Kept current by:** the engineer who changes how or where the add-in reads the model, in that same PR.

Ben's Linear task GOD-6 ("super slow"): on Autodesk's Snowdon Towers sample Revit froze for 408 s while the add-in read the model (2026-11-22; that day's caches brought it to about 54 s). Ben agreed the fix is not freezing Revit and re-reading only what changed (PR 3), not checking one level at a time, since rules span floors. PR 1 (#389) ranked where the time goes and logs the parts that weren't timed.

What the trial laptop's log (`read_steps`) shows on today's code:

| Model | Frozen for the read | Of it: making the request from what was copied ("prepare") | Inside read | Outside read |
|---|---|---|---|---|
| Twelve-unit apartment | 9.6 s | 4.9 s | 3.4 s | 1.3 s |
| 288 Linwood (permit model) | 10.6 s | 5.5 s | 2.7 s | 2.4 s |

On top of the read, a first check waits on Revit's thread for the checker (Python) to start before the Setup gate: up to 11.6 s (`setup_options_s`).

## The constraint

Revit's API may only be called on Revit's own thread, and only when Revit hands control to an add-in (a command, an `ExternalEvent`, the `Idling` event). A background thread can't read the model. So "not freezing" means two things: do on another thread everything that doesn't call Revit, and do the Revit calls in short pieces with Revit's own work (redrawing, the architect's clicks) in between.

## Decisions

1. **The request is made off Revit's thread.** "Prepare" (the interior reader, the site reader and the worker's left-out question) is plain C# on records already copied; nothing in it calls Revit but one thing: a curved lot line's points (`LotCurve.PointAt`, Revit's `Curve.Evaluate`). The Revit layer now gives each curved lot line its points ready-made at exactly the parameters the readers ask for (`LotReader`'s even steps, and the halfway point the street pick and the Setup form use), so nothing calls back into Revit after the read. The order: the Setup gate runs on Revit's thread before the read, as before; when the copy ends the request is made on a pool thread; then, back on Revit's thread, what always followed the read (`AfterRead`: the street edge asked for again when the one kept isn't on the lot read, the Setup form when there is nothing to send, else the read's end and the send, which waits off Revit's thread as before). Pinned (`ProjectCheckTests`): the request made on a pool thread is byte-for-byte the one made on the calling thread, for the recorded houses the project checks read.
2. **The Revit calls are read in slices.** The read is a list of slices in the order the read makes them today (the outside's elements a few hundred at a time; each linked model; the inside's rooms one at a time, then openings, stairs, railings, door swings, the enclosed areas, ramps, separation lines, wall ratings, shaft openings, design options and the gross areas). A slice runs through the pane's existing `ExternalEvent` queue (`ResultsPane.Post`); slices run back to back until about 0.2 s has passed, then the next one is queued behind whatever Revit has waiting (a redraw, a click on Cancel). Why the `ExternalEvent` and not `Idling`: the pane's queue already carries the check's steps, is refused cleanly when Revit can't take it (the error state, never a hang), and doesn't spin while Revit is idle.
3. **A slice read never mixes two versions of the model.** Between slices the architect may edit. Every committed change to the document being read (Revit's `DocumentChanged`, the check's own transactions aside, as today's staleness count) throws the read away and starts it again, with "The model changed while it was read: reading it again". Things that change without a transaction are compared with the read's start at every slice and at its end instead (a read run whole: at its start only, nothing can come between its pieces): the design option being edited, the phases, which worksets are open, and each linked model's status; any difference starts it again too (one made and undone between two slices included). After two restarts the third read runs in one go (no edit can come between its pieces), so an architect who keeps editing still gets a check. The per-read caches (`ReadMemo`, the box index) live for the whole read and are let go on a restart. Never a partial read sent: a read that is cancelled or thrown away sends nothing.
4. **What the architect sees.** The pane's progress line names the slice ("Reading the model: rooms 12 of 60"), and Cancel works between slices (today it only works after the read). The results keep today's rule: an edit committed after the read ends makes the answer stale.
5. **The checker's start isn't waited for on Revit's thread.** The Setup gate needs the place's districts from the worker; when they aren't known yet and the worker isn't up, the check waits for it on a pool thread and comes back to Revit's thread when it is (the pane says "Starting Gordium's checker..."); with them known the read goes on at once, the start overlapping it.

## Re-reading only what changed (PR 3)

6. **The last read of each open project is kept** (`ReadCache`): the outside read's record of every element, by Revit's element id, and the inside read's record of every room and every window and door, each with its reach (the box it read round it: a room's plan from just under its floor to 1000 ft over it; a window's or door's surroundings down to its ground). Every change Revit reports after it (`DocumentChanged`: elements added, modified, deleted) is kept with it.
7. **The next read reads again only what changed** (`ReadReuse`, tested without Revit): an element added or touched; a room or opening touched, or whose reach meets the box of an element touched (before the change or after it), or (an opening) whose host or rooms were touched. Everything else is taken from the last read. The list of elements is always Revit's list now, so order and deletions are the full read's. The rest of the read (the marks, stairs, railings, door swings, enclosed and gross areas, lot lines) is read again every time.
8. **Whole whenever the reuse can't follow the change:** a type or family, a level, a phase, a design option, a linked model or CAD import, a parameter, a deletion of something it didn't read as an element, Gordium's marks added, or a change of what is settled (option being edited, phases, worksets, link statuses, the parameters bound); and always for a workshared project (a teammate's changes come in by Reload Latest) or one that links other models or CAD files (a reload of the same file isn't reported by any change to rely on). A change that can't be followed (the classification throws) lets every kept read go. A failed or cancelled read keeps the earlier read and every change since.
9. **How we know a read again equals a full read:** in Revit, the twelve-unit apartment and a permit model are checked, edited as an architect would (a wall moved, a door deleted, a room renamed), checked again (reusing), and checked once more with the last read let go (full): the two requests must be byte-identical. The log's `read_reuse` says what was kept and why a read was whole.

## What still freezes

One slice at a time, usually well under a second. A single Revit call can't be cut: one room's solid test on a very large model, the enclosed areas' transaction, a big linked model's list of elements. The log keeps each slice's time (`read_slices`: the longest slice, how many, and restarts), so the longest freeze is measured, not guessed.

## Rejected

- **Reading on a background thread:** Revit's API refuses it (and a read that seems to work there can crash Revit).
- **Checking one level at a time:** rules span floors (exits, travel distance, shafts), so a level alone can't be checked; Ben agreed.
- **A modal progress window:** it would block Revit as much as the read does.
- **Keeping a half-read and finishing it after an edit:** the halves could disagree (a wall moved after its room was read); a restart is the only read that can't mix versions. PR 3 (re-reading only what changed) is the safe way to make edits cheap.

## How we know

- Without Revit (CI): the request made on a pool thread equals the one made on the calling thread for the recorded houses (`ProjectCheckTests`); the slice runner runs slices in order, stops on Cancel, restarts on a change and on a changed option, phase, workset or link (at any slice), runs whole after two restarts (and then always ends), and its result equals the read in one go (`SlicedReadTests`); a curved lot line's ready-made points give the lot asking the curve gives, to the bit (`LotCurvePointsTests`).
- In Revit (the trial laptop, under `revit.lock`): the twelve-unit apartment and the largest permit model, read in slices and in one go, give byte-identical requests; the log's longest slice and `ui_thread` say how long Revit was held at once.

## Status

- **PR 2:** built (stacked on PR 1, #389).
