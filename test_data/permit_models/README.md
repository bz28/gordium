# Real permit models: what the architect stated for code

**Purpose:** the code statements an architect wrote into four real permit-set Revit models (2013–2014), copied word for word, so a later Gordium check of the same models can be compared against the architect's own answers.\
**For:** anyone running or judging the Revit read of these models; anyone checking a statement against its model.\
**Kept current by:** whoever reads these models in Revit (fill in each statement's sheet), or learns the city or project numbers.

## The models

Four Revit models by one architect, received 2026-12-01. They are a real client's projects, so the `.rvt` files stay **outside the repository**, filed at `Documents\Gordium Demo\permit_models\` on the Windows trial laptop. Only the statements are kept here.

| Folder | Model file | Revit | Project (as the file names it) | What the work is |
|---|---|---|---|---|
| `288_linwood_ave` | `288 Linwood building permit 05.12.14.rvt` | 2011 | 288 Linwood Ave., issued May 12, 2014 | 3-story brick building, floors 1–2 from offices (B) to a bed and breakfast, owner's apartment on the 3rd floor |
| `385_rhode_island` | `385 Rhode Island - permit 12.19.14.rvt` | 2015 | 385 Rhode Island (later copy: "Mixed Use Building"), Oct–Dec 2014 | 2-story wood building, shop (M) to a textile arts center (F-1), one apartment (R-3) upstairs |
| `422_auburn_ave` | `422 Auburn permit.rvt` | 2015 | 422 Auburn Ave., issued Oct 2, 2014 | 1-story brick garage (S-1) to a microbrewery (F-2), attached to a 2-story building |
| `365_connecticut` | `Europa Restaurant.rvt` | 2011 | 365 Connecticut, Nov 2013–Jan 2014 | Restaurant (A-2) in a 3-story brick and a 2-story frame building, with new additions |

**Names.** None of the models has a real project number: two still hold Revit's default text "Project Number", and two a placeholder ("xxx", "XXX"). So each folder is named by the project name the model itself gives (street number and street), never by the client.

## What each file holds

`statements.yaml`, one per building:

- `model`: the file, its Revit version, and the project information it carries (no client names).
- `place`: New York State for certain (every statement cites New York's codes). The city is **likely Buffalo, to confirm**: no model gives a city. The Project Address field still reads Revit's "Enter address here" and the site location is Revit's default (Boston). The streets named fit Buffalo, and one model's title block names a Buffalo consultant's office.
- `code_edition`: the codes the statements were written under. The notes cite "BCNYS" and "EBNYS" without a year; in 2013–2014 these were the **2010** Building Code and Existing Building Code of New York State (in force from December 2010 until October 2016, based on the 2006 international codes). Gordium checks the **2025** codes, so a statement can differ from Gordium's answer because the code changed.
- `statements`: each one with the architect's exact `words` (only stray bytes from the file's storage removed, the pieces of a multi-line note joined by spaces, and tabs written as spaces), a `topic`, and `where`. `where.text` gives the note's own heading or label (the numbered notes sit under the heading "OUTLINE SPECIFICATIONS:"). `where.sheet` is the sheet or view it sits on where the file shows it, else "to confirm at the Revit read": the raw file doesn't say which sheet holds a text note. `where.in_file` gives the compressed part of the model and the character position the words were read from.
- `not_stated`: what the statements leave out, so nobody reads more into them.

## How the words were read

Without opening Revit: each model's compressed parts (`Partitions/<n>`) were inflated and their text pulled out. The statements are the architect's text notes, room labels and project information. Revit keeps older copies of edited text. Where copies say the same words, `in_file` cites one of them; where they differ (a variance number, an occupant load, a date), each version is recorded.

**Read-only once committed.** Like every answer key here, these are the architect's words. A statement that looks wrong is not edited: note it in `docs/discrepancies_with_architects.md` with the evidence.

## Gordium's answers

[EVAL.md](EVAL.md): each model read in Revit 2027 (2026-12-01) from an upgraded copy (the originals never changed), checked as received and after Setup, and every statement graded against Gordium's answer. Beside each `statements.yaml`: `setup_facts.yaml` (the Setup facts stated, each quoting its statement), `revit_request_<pass>.json` (what the add-in sent the checker: Gordium's read only), `revit_read_<pass>.yaml` (what the read left out, and its times), `revit_read_inside.yaml` (a Read inside's account of the rooms and stairs not read), `gordium_result_<pass>.yaml` (the answer's digest, which `apps/revit_addin/tools/tests/test_permit_model_eval.py` replays) and `grades.yaml` (each statement's grade). Europa also keeps `revit_request_round_6.json`: the add-in's request after the walkthrough's six rounds of marks (`365_connecticut/walkthrough/rounds_input.yaml`), read by the build with #418's reader, from which the permit-sheet golden `europa_round_6` is printed (`packages/permit_sheets/permit_sheets/goldens.py`).
