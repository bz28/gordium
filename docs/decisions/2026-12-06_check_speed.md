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

`python -m design_checker.speed` (committed in the first PR): each recorded Revit request, answered by the worker's own `answer()` in a fresh Python, three ways: the worker's **first** check (it parses the rulebooks then; once per Revit session), a **new model** in a warm worker (rulebooks kept, every kept answer about geometry let go), and the same request **again** (Check again). Median of 3 runs, seconds, this Linux VM (4 cores), all four states of the stack run side by side so each sees the same load. Times on the trial laptop differ; the ratios are what carry over.

BASELINE_TABLE

The twelve-unit's first check is about 2½ minutes on #429's branch (about 4 minutes on main before #429).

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
| 1 | **The closed-solid test once per exact solid** (`measure._unenclosed`, keyed by the name it prints and the faces, pickled) | Europa new model 9 s to about 4 s; every model with solids; on a check again, only edited solids are tested | Low: a pure function of exactly its key; pinned | PR (this stack, 1) |
| 2 | **Each YAML text's reading kept on disk** (`rulebook._parsed_on_disk`: the Python loader's own reading, pickled, filed by the SHA-256 of PyYAML's version, the loader's code and the text; kind 1) | A worker's first check: about 11 s less, from the second worker on a machine (the first one after a checkout, or after PyYAML or the loader changes, parses and writes); none on a folder that can't be written | Low: the value is the loader's own by construction; a file that doesn't read back exactly (cut short, wrong digest, a class other than a date's) is parsed again; the publish compile never reads it | PR (2) |
| 3 | **A route's stretches on a dead end's floor once per piece** (`common_path._stretches`) | Twelve-unit about 150 s to 120 s | Low: the old code copied into the test, set against the new on every point of four layouts | PR (3) |
| 4 | **Routes kept across checks by their exact inputs** (#429 keeps them for one check) | A check again with the inside unchanged (zoning edits, Check again): twelve-unit's routes (about 100 s) to nothing | Medium: the key is the whole interior, ground, stories and facts; any Setup answer stored in `interior.building` (occupancy groups) changes the key, so most Setup rounds still trace again | Proposed: next PR |
| 5 | **The corridor's own common path, shown only as "greatest over the rooms measured; not a verdict"** | Twelve-unit: 58 s of about 120 s is one corridor's figure that only fills that line | None to the verdicts, but the answer changes (a line goes or is worked later) | **Ben decides** (changes what is shown) |
| 6 | **Stories traced side by side** (a process per story) | Up to the number of cores on the routes part (twelve-unit: 3 stories) | High: the worker runs under Revit on Windows (spawned processes, killed when Revit stops it), memory | Proposed, after 4 and 5 |
| 7 | **Rulebooks read while Revit reads the model** (after `hello`, on the publish thread) | First check: the 2 s left after 2 | Low; competes with the Setup gate's `options` for Python's lock | Proposed |
| 8 | **A formula's fixed facts once per text** (`formula._floats_in` walks the tree each evaluation) | About 3% of a check | Low | Proposed |
| 9 | **A solid's plan once per exact solid across checks** (`measure._projection`, kept per check today) | A check again: about 14% of Europa's zoning | Low (as 1) | Proposed |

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
