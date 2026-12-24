# Site description, version 1 (`gordium.site/1`)

**Purpose:** the contract for what a design tool (Rhino now, Revit later) sends Gordium's checker: the lot, the buildings, the ground and what was left out.\
**For:** engineers writing a design-tool add-in; reviewers checking that nothing a tool sends can be quietly ignored.\
**Kept current by:** every PR that changes the site description or the worker's new-style commands (a test fails if the schema changes without a [CHANGELOG](CHANGELOG.md) line).

The site description is the plain list of what a design tool hands Gordium's checker: the lot outline, each
building solid as flat faces, the ground, and anything on the lot that was not sent. Rhino is the first tool; a
Revit add-in can send the same description later and get exactly the same checking.

- **The fields, for a tool's own tests:** [site_description_v1.schema.json](site_description_v1.schema.json)
  (JSON Schema 2020-12).
- **The code that reads it:** `packages/design_checker/design_checker/site_json.py` (`validate`, `to_site`,
  `from_site`). Its tests prove the schema file and the code list the same fields.
- **Changes:** [CHANGELOG.md](CHANGELOG.md).
- **How a tool proves it sends the right description:** the [host conformance suite](../../test_data/host_conformance/README.md)
  (fixed scenes, the description each must give, and the verdicts it must lead to).

## Why it is strict

A description that has anything wrong in it is refused whole, with every reason listed. Nothing is ever skipped
quietly. If the checker skipped a field it didn't know, a newer tool's warning ("this wall is curved") could be
ignored and a design could pass that shouldn't (Gordium's rule: never a false pass). The checker refuses:

1. a field this version doesn't know, or a required field left out;
2. a problem code the measuring doesn't know, or a problem whose text blanks don't match its code;
3. a number that is not finite (NaN, infinity) or is text;
4. a face or hole with fewer than 3 points, a lot line with fewer than 2, or a lot outline with fewer than 3
   different points;
5. an id used twice (across the lot, the buildings, `unsent` and `left_out`);
6. units other than feet, and a `schema` other than `gordium.site/1`.
7. a key given twice in one object (a JSON reader would otherwise keep one of the two without a word).

## The fields

| Field | Meaning |
|---|---|
| `schema` | Always `"gordium.site/1"`. |
| `units` | Always `"ft"`. The tool converts to feet once, where it reads its model. Revit already works in feet. |
| `host` | `{name, version, document, model_units}`: which tool and file sent it. Kept for tracing only; never used in a decision. |
| `lot` | `{id, edges: [{points: [[x, y], …], curved}]}`, or `null` when no lot outline was found; `problems` should then say why (Rhino's reader always does: `no_lot_layer`, `no_lot_outline`, `several_lot_outlines`…). It isn't refused when it doesn't: every measure that needs the lot then needs review, saying "no lot outline". A straight lot line is its two ends; a curved one is points closely along it, with `curved: true`. |
| `buildings` | Each solid on the building layer: `{id, role: "building", layer, name?, floor?, faces: [{points: [[x, y, z], …], holes?: [[…]]}], problems: [problem…]}`. `floor` is a floor block's height as drawn (ft); left out or `null` for any other solid. A face that can't be read exactly is never approximated: it is left out and the building gets a problem (`curved_surface`, `curved_edge`, `open_solid`…). |
| `unsent` | Objects that may be building but couldn't be sent at all (a block, a surface): `{id, layer, kind, problem}`. A tool that can't name each such object may instead send one building per kind with no faces and the problem (`read_model` does: a building with id `"a block"` and a `not_a_solid` problem, as `read_site` reads a file); either way every building's measuring needs review. |
| `left_out` | Objects on the lot that weren't sent: `{id, layer, could_be_building, touching, ground_like, context, slab?, name?, outline?}`. Each one makes the check need review, but a slab marked `patio` or `parking` (below and [how the checker reads it](#how-the-worker-uses-it)): a parking area or driveway changes nothing, a patio isn't counted in lot coverage (only the yards need review), and an unmarked slab makes lot coverage and the yards need review. `touching: null` means not known, which counts as touching. `slab` (protocol 1.3; left out for anything that isn't one): a slab on the ground outside the building, whose kind the tool can't tell from its shape (Revit: a Floor under none of the house's walls or roofs), by what the architect marked it: `"unmarked"`, `"patio"` (a patio, terrace or walk) or `"parking"` (a parking area, parking space or driveway). A porch, deck, landing or ramp is sent as a building, never as a slab. A tool sends `slab` only for an object whose shape is a slab on the ground (Revit: a Floor, and nothing else); never for a solid it can't tell is one (a Generic Model, a family), whatever it is marked: `patio` and `parking` take it out of every check, so a garage sent as one would vanish from lot coverage and the yards. `name`: the object's name in the tool, for the architect's reading only. `outline` (protocol 1.4; optional): where it stands, its plan outline as `[x, y]` points (at least one) in feet in the lot's coordinates, read as their convex hull; a tool sends it only when the points cover all of the object (Revit: when the worker found a box that covers all of it, `touching` true or false), never for one whose place it can't tell. |
| `grade` | `{source, points: [[x, y, z], …]}`, source one of `spot`, `finished_spots`, `terrain` or `none`. Always present: no ground read is `{"source": "none", "points": []}`, and the measuring then uses the lot facts' flat ground (`ground_is_flat`, `grade_elevation`) if they give one, else says the ground is missing. |
| `inventory_complete` | `true` only when the tool looked at everything on the lot, so `left_out` is the whole list. `false` makes every building's measuring need review. |
| `problems` | Problems with the site as a whole (the file, the lot outline). |

**A problem** is `{code, args}`. The code is a key of the measuring's list of reasons
(`packages/model_measurement/model_measurement/stops.py`), and `args` gives each blank in its words, as text. The
checker writes the words itself. For example `{"code": "several_lot_outlines", "args": {"count": "2", "layer":
"Site"}}` reads "2 closed outlines on the Site layer: pick the lot".

**Ids** are text the tool keeps stable (a Rhino object id, a Revit UniqueId). Results point back to them: the
items shown in red, the main building picked.

**Street lines are not in the site.** The street side is something the architect states, with its
source recorded, so it stays in the lot facts (`street_line`, `street_ids`). Putting it in both places would give
two answers to one question.

## One example

The smallest valid description: a 50 × 100 ft lot, one 20 × 30 × 25 ft box (its six faces cut to two here for
length), flat ground not yet given, and nothing else on the lot.

```json
{"schema": "gordium.site/1", "units": "ft",
 "host": {"name": "rhino", "version": "8.12", "document": "house.3dm", "model_units": "Feet"},
 "lot": {"id": "lot-1", "edges": [{"points": [[0, 0], [50, 0]], "curved": false},
                                  {"points": [[50, 0], [50, 100]], "curved": false},
                                  {"points": [[50, 100], [0, 100]], "curved": false},
                                  {"points": [[0, 100], [0, 0]], "curved": false}]},
 "buildings": [{"id": "house-1", "role": "building", "layer": "Building", "floor": null,
                "faces": [{"points": [[10, 25, 0], [30, 25, 0], [30, 55, 0], [10, 55, 0]]},
                          {"points": [[10, 25, 25], [30, 25, 25], [30, 55, 25], [10, 55, 25]]}],
                "problems": []}],
 "unsent": [], "left_out": [],
 "grade": {"source": "none", "points": []},
 "inventory_complete": true, "problems": []}
```

## How the worker uses it

The worker (`python -m design_checker serve`) answers JSON requests one per line. The new-style commands name
the protocol they speak, `"protocol": "1.5"` (a different major version is refused):

- `hello`: the protocol, the site description version, and fingerprints of the worker's code and of each place's
  rules (`protocol.about()`). Every new-style answer carries the same under `"about"`.
- `read_model {model, facts, inventory_complete?}`: a `.3dm` file read as a site description, for recording test
  fixtures. It reads only the lot and Building layers, so it says `inventory_complete: false` unless the caller
  says it looked at the rest of the lot itself.
- `check_site {site, facts, report?, extras?, today?, interior?}`: the check of a site description, the same answer
  `check` gives (`today`: the day of the check, YYYY-MM-DD, as `check` takes it). `interior` (protocol 1.2): the
  house's inside as an [interior description](../interior/interior_description_format.md) (`gordium.interior/1`),
  beside the site description, never inside it. The place's inherited laws (egress, for Ithaca) are checked on it;
  without one they wait ("no rooms drawn yet"), never pass. One that can't be read is measured as far as it can and
  the rest needs review, as on the command line (`--interior`); the result's `egress.interior_sha256` fingerprints
  exactly the interior it was worked out from. With a `report`, the interior is kept beside it as the site
  description is (`<report name>.interior.json`, below), and the report names its fingerprint too, so a report's
  egress rows can be traced to their interior and worked out again from the files beside it
  ([revit_interior_reading_design.md](../revit/revit_interior_reading_design.md), section 5). A tool sends it only
  to a worker whose `hello` says 1.2 or later:
  an older worker ignores a field it doesn't know, and its egress would wait as if no rooms were drawn.
- `start_site {site, facts, floor_to_floor?, design_buffer?, larger_side?}`: the largest legal starting building
  on the description's lot (its buildings are left out), the same answer `start` gives.

**Rhino takes the same path.** The older `check` and `start` read the model, make it a site description (the
grade from the facts, what Rhino couldn't send as `unsent`, the objects it left out as `left_out`), write it as
JSON text, read it back strictly, and check that, exactly as `check_site` does. So the path a Revit add-in will
use is the one every Rhino check already takes, and both give the same answers (tests/test_check_via_site.py).

**How the checker reads a description** (`site_json.for_measuring`):

- Every `unsent` object's problem goes on one faceless building, so every building measure needs review.
- `inventory_complete: false` puts a problem on every building ("the design tool didn't say everything on the lot
  was sent…"): no building measure complies; lot size and width, which don't depend on the buildings, still can.
- Each `left_out` object but a slab marked `patio` or `parking` (next item) makes the check need review (an "Objects on the lot not included" row; lot coverage and
  the accessory building rules need review); one that touches a building, or isn't known to (`touching: null`),
  makes the yards, height and stories need review too.
- **One standing apart** (`touching: false`) that could be a structure (`could_be_building: true`) makes every
  required yard (to the walls and to the eaves) need review, naming it (its `name` when given): it may be a
  freestanding deck, porch, landing or ramp, "part of the building in both the determination of required yards and
  lot coverage" (§325-18A), and a YARD "shall not be occupied by any other building or structure from the ground
  upward unless specifically authorized" (§325-3B). The description has no outline for it, so every yard waits, not
  only the one it may stand in. `could_be_building: false` (a tool's word that it can't be a structure, "anything
  constructed or erected on the ground", §325-3B STRUCTURE: Revit sends it for trees, entourage and an element marked
  Not a structure) keeps no yard waiting; it is still an object on the lot not measured. **Where it stands**
  (`outline`, protocol 1.4): with its outline sent, each required yard row waits on it only when it isn't clearly
  outside that row's required yards: the same yards are measured with it read as part of the building (§325-18A, the
  way a freestanding deck counts), its outline grown by 0.1 ft (`LEFT_OUT_CLEARANCE`, the measuring's own "touching":
  `TOUCH`, and the worker's `ON_LOT_REACH`), and the row's own expression must still hold under every reading (the open
  questions; on the tax map, every lot line off by up to 2 ft). A row the object is clear of no longer waits on it;
  one whose required yard it is in, touches, or may be in (by the tax map) waits, naming it. Lot coverage, the
  accessory buildings' rules and the "Objects on the lot not included" row wait on it as before: it may still be a
  building, wherever it stands. Every tool before
  2026-11-20 sent `true` for every object, so none loses a review by this (a fix of the checker, not a new field:
  the protocol is unchanged). Extras that also name these (`standing_apart`) are refused: one source.
- **A left-out slab** (`slab`, protocol 1.3), by Chapter 325's BUILDING AREA (§325-3B: "All porches, attached or
  freestanding decks, … ramps, and/or landings" count; it "shall not include parking areas and parking spaces";
  "Pergolas and terraces and patios shall be exempt from total lot coverage requirements. However, neither pergolas
  or terraces and patios above grade shall be located in a required yard") and §325-18A. It is never measured, so it
  never makes a row fail. `"unmarked"`: it may be a porch or deck, so it is a left-out object as above, and lot
  coverage and every required yard (to the walls and to the eaves) need review whether it touches or not (a
  freestanding deck counts too), the rows naming it. `"patio"`: not in lot coverage and not an object that may be a
  building (STRUCTURE "shall not include patios or terraces"), but every required yard needs review, naming it, since
  one above grade may not be in a required yard and its height above the ground isn't measured yet. With the slab's
  `outline` (protocol 1.4), an unmarked slab or a patio keeps a yard row waiting only when it isn't clearly outside
  that row's required yards (as for an object standing apart, above); an unmarked one still keeps lot coverage
  waiting wherever it stands. A walk is read
  as a patio (§325-3B has no walk; TERRACE OR PATIO is "a level plane or surfaced patio … less than 18 inches above
  grade", and GREEN SPACE names "pedestrian amenities such as sidewalks or patios" together). `"parking"`: changes
  nothing. Extras that also name slabs (`site_slabs`) are refused: one source.
- The grade points come only from the description. Facts that also give `grade_points`, a `grade_from` other than
  the description's grade source, or extras that also list left-out objects are refused: one source for each
  thing. A flat ground stated in the facts (`ground_is_flat` with `grade_elevation`) is still used when the
  description has no grade points, as it always has been.
- **What the architect can do about a left-out object** (`extras.left_out_advice`, `{object id: words}`): the
  tool's own words, said once each on the "Objects on the lot not included" row, for example Rhino's "Linked file
  'garage.3dm' has changed since it was loaded: reload it (Edit ▸ Blocks ▸ Block Definitions, select it, then
  Update; or type -BlockManager, Update, All) so Gordium can see where it is". Words only: the object is still left out and the answer is the same.
  Advice for an id that isn't in `left_out`, or that isn't words, is refused. The Rhino plugin makes them with
  `host_core/left_out.py`'s `linked_file_problems` and `linked_file_words` (in its own Python); no worker command
  serves those yet, so another tool words its own advice (a Revit add-in's would be Manage Links ▸ Reload, or
  Reload From for a moved file) until one does, with the Revit reader.
- **A problem in the tool's own words.** A tool that found a problem the measuring has no code for sends
  `{"code": "tool_words", "args": {"words": "…"}}`. It still makes the building's measuring need review. Words the
  measuring does have a code for are refused this way (send that code).

**A report keeps its site.** When `check` or `check_site` writes a zoning report, the exact description it was
worked out from is written beside it as `<report name>.site.json` (Ben, 2026-11-06), so any report can be traced
to exactly the site it was worked out from, and worked out again with the same lot facts (the file holds the site
description only, not the lot facts). A report with egress rows (a `check_site` sent an `interior`) also keeps that
interior beside it, as `<report name>.interior.json`, and names it by its fingerprint, `interior_sha256`, so it can
be worked out again the same way. If either description can't be written, no new report is written either (the
answer says why). The earlier report's site and interior files are replaced only once the new report is in place,
so a report that can't be saved (open in Excel, say) leaves the earlier report beside its own site and interior.
Never a report beside another check's site or interior: a check with no interior drops the earlier report's
interior file once the new report is in; at worst, a check stopped between the two leaves a report with no site
file (or no interior file).

The older commands (`check`, `start`, `facts`, `options`, `sample_site`) answer exactly as before (the golden
answers and the recorded session prove it, to the last character).

## Versions

A minor version adds things an older reader can safely not know about: new commands, new answer fields, new
optional request fields whose absence means exactly the old behaviour. Anything else is a new major version: a
rename, a removal, a change of meaning or units, a new required field, or any new site field that can change a
verdict, but one: **a new optional site field is minor even when it can change a verdict, provided every older
worker refuses it as unknown and never drops it** (site_json's strict field check, `_Checker.fields`: a field a
version doesn't know refuses the whole description) **and its absence means exactly the old behaviour** (1.3's
`left_out[].slab`, 1.4's `left_out[].outline`). Each side refuses a different major version. A test pins the schema file's fingerprint in
[CHANGELOG.md](CHANGELOG.md), so the schema can't change without a version and a changelog line.
