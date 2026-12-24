# How long a check takes, and every way to make it shorter (2026-12-06)

**Purpose:** where a check's time goes today, model by model, measured; every way found to make it shorter, ranked by what it saves and what it risks; which are built (each its own PR, every answer byte-identical) and which are proposals for Ben.\
**For:** Ben (what to merge and what to decide); engineers changing how the checker or the add-in spends its time.\
**Kept current by:** each PR that makes a check faster or slower on purpose: its row in the ranked list, and the table re-run (`python -m design_checker.speed`).

## The rule every speed-up here keeps

A faster check must give the very same answer, byte for byte. Nothing the architect sees changes. Every speed-up is one of three kinds, each with its own proof:

1. **Work done once, not many times:** an answer that depends only on its inputs, kept and handed out again for the very same inputs. The key is the inputs themselves, every number to the bit (pickled, or `repr`), never a name or an object's address. Kept answers never stale: a different input is a different key. Kept answers never shared: what is kept can't be changed by a caller. This is also how a check after an edit gets cheaper: every part the edit left alone has the same inputs.
2. **The same work done by faster code:** the same operations, in the same order, on the same numbers. (libyaml's C reader was tried for the YAML and taken out: it reads a few texts apart from the Python loader, such as a bare `!` tag, which it reads as an empty text where Python reads nothing; review round 1 of PR 2.)
3. **Nothing else.** A speed-up that would change a number, a word or an order, or skip work whose result is shown, is a proposal below, for Ben to decide.

How each PR proves it: the goldens (`python -m design_checker.goldens --check`, CI), the answers of every recorded Revit request saved by the speed table on both sides and compared with `cmp`, and pins that set the new code against the old, each failing when its speed-up is broken.

Past caches here went wrong (the validated-laws cache, [2026-11-23](2026-11-23_laws_validation_speed.md): keyed by file names and dates, it answered from stale laws). Nothing below is keyed that way: only by the exact content an answer is worked from.

## The measured baseline

`python -m design_checker.speed` (committed in the first PR): each recorded Revit request, answered by the worker's own `answer()` in a fresh Python, three ways: the worker's **first** check (it reads the rulebooks then; once per Revit session), a **new model** in a warm worker (rulebooks kept, every kept answer about geometry let go), and the same request **again** (Check again). Median of 3 runs, seconds, this Linux VM (4 cores), the five states (#429 and each PR) run two or three side by side. Times on the trial laptop differ; the ratios are what carry over.

| model | first | new model | again |
|---|---|---|---|
| four_unit | 30.7 | 16.2 | 13.4 |
| twelve_unit | 225.6 | 239.1 | 163.1 |
| europa_as_received | 31.9 | 13.2 | 11.2 |
| europa_after_setup | 30.6 | 12.6 | 15.3 |
| 288_linwood | 28.1 | 20.8 | 18.4 |
| 385_rhode_island | 16.1 | 5.3 | 5.1 |
| 422_auburn | 33.9 | 12.3 | 11.5 |
| 106_ithaca_rd | 33.5 | 14.1 | 12.3 |
| deep_run | 36.6 | 8.7 | 5.7 |
| scenarios | 49.8 | 31.3 | 22.9 |
| stress | 194.9 | 180.8 | 163.9 |

Measured with the states running side by side on a loaded VM, so a single figure can be off by ±10 s; the stress group is 206 designs together.

**Each speed-up on its own, measured one at a time on the quiet VM** (median of 3 runs; the twelve-unit 1 run, its #429 figure from the side-by-side run above, marked *):

| model | | #429 | after #440 | after #441 | after #442 | after #443 |
|---|---|---|---|---|---|---|
| europa_after_setup | first | 38.5 | 18.2 | 9.2 | | |
| europa_after_setup | new model | 16.9 | 6.7 | 7.9 | | |
| europa_after_setup | again | 13.3 | 5.0 | 5.4 | | |
| europa_as_received | first | 32.0 | 25.2 | 7.1 | | |
| europa_as_received | new model | 13.2 | 8.4 | 7.2 | | |
| europa_as_received | again | 11.8 | 5.1 | 4.8 | | |
| 422_auburn | first | 28.6 | 21.5 | 6.0 | | |
| 422_auburn | new model | 17.2 | 6.6 | 6.4 | | |
| 422_auburn | again | 12.8 | 4.7 | 4.2 | | |
| four_unit | first | 25.9 | 30.4 | 9.8 | | |
| four_unit | new model | 12.9 | 13.6 | 9.6 | | |
| four_unit | again | 11.4 | 10.6 | 9.3 | | |
| twelve_unit | first | 225.6* | | 159.7 | 134.6 | 140.2 |
| twelve_unit | new model | 239.1* | | 143.0 | 131.9 | 129.3 |
| twelve_unit | again | 163.1* | | 144.3 | 114.9 | 19.5 |

Every answer compared is byte-identical from state to state, but for the `about` block's fingerprints of the worker's code and its certificates (which name the code that checked them), as they must differ when the code changes. The speed table saved each answer: for #429 to #440, every recorded request and every goldens group; for #440 to #441, #442 and #443, every recorded request and the 106 Ithaca Rd and deep-run groups. The scenarios and the stress designs were compared there by the goldens on CI.

The twelve-unit's first check is about 2½ to 4 minutes on #429's branch, depending on the VM's load.

### Where a check's time goes

Measured with py-spy (sampling, no slowdown) and cProfile on #429's branch:

| Part | Where measured | Time |
|---|---|---|
| Add-in reads the model (Revit's thread, sliced) | trial laptop's log, [2026-12-01](2026-12-01_read_without_freezing.md) | 9.6 s twelve-unit, 10.6 s 288 Linwood; re-reads only what changed since GOD-6 PR 3 |
| Worker start (Python and its imports) | here | 0.9 s import; `hello` answered at 1.8 s; started while Revit reads, so hidden |
| Request into Python (JSON, 1.8 to 2.7 MB) | here | 0.04 to 0.06 s |
| First check's rulebook YAML parse | here | about 11 to 13 s, once per worker |
| Zoning measuring (Europa, warm) | py-spy | 48% of the check; the closed-solid test alone 58% of the whole check (asked three times per solid) |
| Egress routes (twelve-unit, warm) | py-spy | 77% of the check: the common path's sampling 62%, one corridor's own figure 58 s of about 140 s |
| Rule rows (each rule against each part, formula evaluation) | py-spy | 8 to 11% |
| Answer out of Python (10 to 23 MB of JSON) | here | 0.06 to 0.11 s |
| Answer read by the add-in, and the pane drawn | not measurable here (C#, WPF) | steps for Ben below |

## The ranked list

| # | Speed-up | Gain (measured) | Risk | State |
|---|---|---|---|---|
| 1 | **The closed-solid test once per exact solid** (`measure._unenclosed`, keyed by the name it prints and the faces, pickled) | Europa (after Setup) new model 16.9 s to 6.7 s, check again 13.3 s to 5.0 s (the quiet table); every model with solids; on a check again, only edited solids are tested | Low: a pure function of exactly its key; pinned | PR (this stack, 1) |
| 2 | **Each YAML text's reading kept on disk** (`rulebook._parsed_on_disk`: the Python loader's own reading, pickled, filed by the SHA-256 of PyYAML's version, the loader's code, the Python's version and the text; kind 1) | A worker's first check, from the second worker on a machine: the parse it carried (first check less new model, the quiet table) four-unit 16.8 s to 0.2 s, Europa as received 16.8 s to under 0.1 s; the first worker after a checkout, or after PyYAML, the loader or Python changes, parses and writes; none on a folder that can't be written | Low: the value is the loader's own by construction; a file that doesn't read back exactly (cut short, wrong digest, a class other than a date's) is parsed again; the publish compile never reads it | PR (2) |
| 3 | **A route's stretches on a dead end's floor once per piece** (`common_path._stretches`) | Twelve-unit first check 159.7 s to 134.6 s, check again 144.3 s to 114.9 s (the quiet table) | Low: the old code copied into the test, set against the new on every point of four layouts | PR (3) |
| 4 | **Routes kept across checks by their exact inputs** (#429 keeps them for one check) | A check again with the inside unchanged (zoning edits, Check again): twelve-unit 114.9 s to 19.5 s (the quiet table) | Medium: the key is the whole interior, ground, stories and facts; any Setup answer stored in `interior.building` (occupancy groups) changes the key, so most Setup rounds still trace again | PR (4) |
| 5 | **The corridor's own common path, shown only as "greatest over the rooms measured; not a verdict"** | Twelve-unit: 58 s of about 120 s is one corridor's figure that only fills that line | None to the verdicts, but the answer changes (a line goes or is worked later) | **Ben decides** (changes what is shown) |
| 6 | **Stories traced side by side** (a process per story) | Up to the number of cores on the routes part (twelve-unit: 3 stories) | High: the worker runs under Revit on Windows (spawned processes, killed when Revit stops it), memory | Proposed, after 4 and 5 |
| 7 | **Rulebooks read while Revit reads the model** (after `hello`, on the publish thread) | First check: the 2 s left after 2 | Low; competes with the Setup gate's `options` for Python's lock | Proposed |
| 8 | **A formula's fixed facts once per text** (`formula._floats_in` walks the tree each evaluation) | About 3% of a check | Low | Proposed |
| 9 | **A solid's plan once per exact solid across checks** (`measure._projection`, kept per check today) | A check again: about 14% of Europa's zoning | Low (as 1) | Proposed |
| 10 | **What a row waits on, once per distinct set of facts** (`parts._stop_kept`: `_stop` kept by the rule's formula texts, whether it is a flag, and the value, type and kind of each measure they name; kind 1) | Twelve-unit check again 26.3 s to 8.2 s (1 run each, a loaded VM); its re-check asked 16,770 questions, 2,158 distinct | Low: the key is everything `_stop` reads; pinned (`test_stops_kept`) | PR #593 (GOD-143) |
| 11 | **Each formula made into Python functions once** (`formula._compiled`: the tree made once per text into nested functions doing exactly what `_eval` does at each node, in the same order; kind 2) | On its own, without #593: twelve-unit check again 26.3 s to 13.8 s (1 run each, a loaded VM) | Low: `_eval` kept as the definition, set against the compiled one on every formula of every rulebook (`test_formula_kept`) | PR #594 (GOD-144) |

## Checking one level at a time (GOD-6)

The team asked that Gordium check only the level the architect is looking at, one at a time. This was weighed on 2026-12-01 and Ben agreed not to ([read without freezing](2026-12-01_read_without_freezing.md), Rejected): the rules span floors (exits, travel distance through a stair to the level of exit discharge, shafts, occupant loads that add up, the story count), so a level checked alone can't be told to comply, and a partial check that looked like a pass would break principle 4.

What gives the same speed safely is what this stack does: the whole building is always checked, but every part whose inputs an edit didn't touch is answered from what was worked before (speed-ups 1 and 4, and the add-in's re-reading only what changed). An architect editing level 2 pays for level 2. The proof that this equals a full check is the key itself: the same exact inputs, the same pure function, the same answer.

Showing one level's results (a filter in the pane, the check still whole) is a design change and Ben's call. If made, the pane must say it is a filtered view ("Level 2: 14 of 230 results; the whole building was checked") and never show a level's results without the building's.

## Steps for Ben in Revit (what can't be measured here)

On the trial laptop, with each PR's build:

1. Open Europa (speed_europa_r7.rvt) and the twelve-unit apartment. Check project twice, the second with nothing changed.
2. From the log (`%LOCALAPPDATA%\Gordium\trial\results.jsonl`) read `check_s` (the checker), `read_steps` (the read) and `ui_thread` (the pane) for each check.
3. Compare with main's build: `check_s` should fall as the table above says; `read_steps` and the pane should not change.
4. Time the pane's first paint after the answer arrives (a stopwatch is enough): if it is more than a second, the answer's reading (`StrictJson` on 10 to 23 MB) is the next thing to measure.

## The Setup form's clicks (GOD-126, measured from 2026-12-22)

Every answer or page in the Setup form (a Yes / No, a choice in a "Choose… ▾" menu, a page) builds the whole form again on Revit's UI thread (SetupFlow's Redraw: a new SetupView, about 120 rows, none virtualized), and the architect waits for it. GOD-126 makes it redraw only what changed; this is how its before and after are measured.

**On CI, every pane PR** (the pane renders' `--timing`, `apps/revit_addin/tools/pane_renders/Timing.cs`; `.github/workflows/pane_renders.yml`): the four-unit apartment's form (the Revit request's model the Setup renders draw) on its More facts step, with each answer's own counts of what each fact settles (four-unit and twelve-unit: the twelve-unit's lists the most facts), driven through the form's own controls and handlers that do what SetupFlow's do. Two actions redraw the whole form (the draft changed, the screen built again, a new form drawn): a Yes / No answered and a choice made in a menu. The rest change the form in place, nothing drawn again: a menu opened, a topic's fold opened or closed, a key typed in the search. Each action is timed until the form is laid out and the pane's thread is idle, the median of 5 runs after one to warm up, in milliseconds. The job summary shows the table (`setup_timing.tsv`, in the run's download too):

| column | what it times |
|---|---|
| `facts`, `form_elements` | the facts More facts lists, and the form's WPF elements once drawn (its size) |
| `screen_build_ms` | the screen worked out (Gordium.Revit.Reading's `SetupScreen.Build`, no drawing) |
| `first_draw_ms` | the screen built and the form shown and drawn |
| `yes_no_ms` | a Yes / No toggle answered, to the side it didn't show (whole form redrawn) |
| `menu_open_ms`, `menu_choice_ms` | a "Choose… ▾" menu opened (in place), then a choice other than the one shown made in it (whole form redrawn) |
| `fold_open_ms`, `fold_close_ms` | a closed topic's fold opened, then closed (in place) |
| `search_key_ms` | one key typed in the search, from empty: every topic with a match opens (in place) |

`n/a` means the form had no such control, or an answer that should have redrawn the form changed nothing (the draft unchanged or no new form): never the time of a no-op. CI's Windows machine is not the trial laptop: the ratios before and after carry over, not the milliseconds.

**In Revit** (the trial log, `%LOCALAPPDATA%\Gordium\trial\results.jsonl`): each time the whole form is drawn anew (never when no form is shown: the Results tab) it logs `setup_click_ms` (how long that took on the pane's thread: the screen built again and the form made anew, and laid out too when the control clicked is kept where it was, as after most clicks: ResultsView.KeepAnchor) with `setup_action` (what asked for it), as a `setup` line. A click's redraw (SetupRun.Redraw), for example: `choose`, `forget`, `pick`, `tick`, `chip` (a room's chip pressed, or its Mark No, GOD-76) and `chip_back` (a double click's second click putting the first's answer back), `page`, `form` for a redraw the form asks for itself (the checklist's "N more" fold, a list's page opened or closed, a detail opened, a save asked to be confirmed), `options` when the place's options arrive, `pass` when the Setup pass's reading of what the model shows answers (GOD-124)... The form shown anew from the project's marks (SetupRun.ShowKept; the marks' read before it isn't in the time): `open` (Project details opened), `resume` (its tab clicked again), `read` (its facts read again after a write or a Revit edit, such as a value set in Properties), `not_sent` (a Save whose check isn't sent); and `save`, Save and check's own redraw before its check. A topic's fold and the search change the form in place and log nothing. When the architect came back to the pane is not logged yet: a `setup_pane_activated` line from the keyboard's focus was tried in #622 and taken out after five review rounds each found a new way focus gave a false or a missed return (a redraw swapping the focused control, a page or body change dropping the keyboard to the window root, a dropdown's list being a window of its own); it moved to GOD-181, with a signal that isn't focus (Revit's own window activated, or the pointer entering the pane again). Until then GOD-50 ("More facts responds slowly after switching back to Revit") is read from the screen recording's switch back to Revit and the next `setup_click_ms` line, that click's own `setup_click_ms`, before and after each GOD-126 PR. What WPF draws after the redraw returns (its render pass) is not in `setup_click_ms`; a stopwatch on the screen recording covers it if the two disagree.
