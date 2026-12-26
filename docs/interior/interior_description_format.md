# The interior description (`gordium.interior/1`)

**Purpose:** the host-neutral format a design tool sends so Gordium can measure a house's inside for egress: rooms, escape openings, stairs, guards and the exit door, as simple geometry.\
**For:** engineers writing a reader that produces it (Rhino tags, the Revit add-in, an IFC reader) and anyone writing a test house by hand.\
**Kept current by:** the engineer who changes `packages/model_measurement/model_measurement/interior/` in that PR.

The measuring code is `model_measurement.interior` (`measure(description)`); what each measure means and which code section it serves is in [interior_measurements.md](interior_measurements.md). Six worked houses written in this format are in [test_data/interior_houses/](../../test_data/interior_houses/README.md).

## Why a format of its own

The zoning measurements read massing solids from a Rhino file. Egress needs the inside of the house: which room is a bedroom, which window the architect marks as its escape opening, how far that window's sash lets it open, where each stair nosing is. No host stores these the same way (a Revit window family, a Rhino block with tags, an IFC `IfcWindow` with a lining and panels), so each host's reader turns its own model into this one plain description, and the measuring code reads only this. The measuring code never looks at a host's model, and a host's reader never measures.

## The rules for every value

- **Units are stated, once.** `units` is one of `in`, `ft`, `mm`, `m`, and every length and coordinate in the file is in it (angles are degrees). The measures come out in inches and square feet whatever the units in.
- **Coordinates.** Plan points are `[x, y]`; 3D points `[x, y, z]`, z up. Elevations are absolute (the same z for every part of the house) and are **finished** surfaces: the finished floor, the finished ground, the tread's walking surface without carpet (R318.7.5: "exclusive of carpets, rugs or runners").
- **An element's own elevation.** A window, door or level guard is drawn in its own elevation: `u` along the wall (any origin, increasing to the right as seen from the room, or from the walking surface for a guard), `z` the same absolute elevation as everywhere else. A door's plan adds `n`, across the wall, positive toward the side the door swings into.
- **Not given is not zero.** A key left out means "not known", never a default. A list left out entirely (`stairs` missing) means that kind wasn't read, and every rule about it needs review; an empty list (`stairs: []`) means the house has none. "No stairs" isn't taken where the building may have more than one floor (rooms, enclosed spaces with no room drawn or stories' exterior walls, `story_outlines`, on two or more
`level`s, or a level given that can't be read; floors more than 1/2 in apart, a room with no `floor_elevation` and an enclosed space taken at their level's height in `levels`, or a floor or level height given that can't be read; a `ground_outside` given more than 8 1/4 in below a floor or more than 1 1/2 in above one, or one that can't be read; with no floor height given, grounds more than 9 3/4 in apart (no one floor meets both) (Gordium's reading: 8 1/4 in is the most any outside landing may be below its door, RCNYS R318.3.1's exception and R318.3.2, and 1 1/2 in the most the inside floor may be below the threshold, R318.3.1, with no landing above it, so a floor farther from the ground has a ramp or a stairway to grade, R318.3.1's last sentence and R318.4, unless the walk slopes; under the Building Code, 1/2 in either way, BCNYS 1010.1.4's same-elevation landings (exception 4's 1/2 in; exceptions 2, 3 and 6's 7 and 7 3/4 in each turn on what the model doesn't show: a door off an accessible route not swinging over the landing, units not required Accessible, Type A or B, an equipment space; with no floor given, grounds more than 1 in apart) and 1010.1.6's 1/2 in threshold; which ground the way out is on isn't known, so on sloped ground every ground given must allow no stair; it needs review, never a fail); two or more stories given for the check, the architect's count or the place's): a stair or a ramp joins the floors, or each floor has its own way out at grade, which the model doesn't show, so the stairs are not read and every stair rule needs review, the reason saying why (each stair row says the model's "no stairs" isn't taken, never that the stairs weren't sent) (`model_measurement/interior`, `_stairs_against_floors`). Both codes define a STAIR as "a change in elevation, consisting of one or more risers" (RCNYS R202, BCNYS 202), so a room a step up or down has one; floors within 1/2 in are taken as one floor, Gordium's reading (no section brought in sets it: the Residential Code sets no least riser, R318.7.5.1 a most only, and 1/2 in is the usual allowance for a threshold's change in level, not checked against a brought-in section), beyond which "no stairs" needs review, never a fail.
- **None is said, never inferred.** For the kinds the format has no list for (ramps, sleeping lofts…), the house has none only where `has_none` says so, with its source. Silence is "not read" (needs review), never "none".
- **Flags are required.** Every room says `sleeping: true|false`, every opening `escape: true|false`, every door `exit: true|false`. One missing and none of that kind is read: a bedroom nobody labelled is never quietly not a bedroom.

## The file

```yaml
format: gordium.interior/1
units: in
rooms: [...]
unknown_spaces: [...]     # optional: enclosed spaces with no room drawn in them
openings: [...]
stairs: [...]
doors: [...]
guards: [...]
has_none: [...]
```

Every part has an `id` (unique across the whole house) and may have a `name` (what the architect calls it: "Bedroom 2", "Window 5"; the id stands in otherwise).

### rooms

| Key | Meaning |
|---|---|
| `sleeping` | true for a room used or meant for sleeping, as the architect labels it (a sleeping loft too) |
| `floor` | the finished floor's outline inside the finished walls, plan points, at least 3, not crossing itself |
| `floor_elevation` | the finished floor's elevation |
| `ceiling_height` | a flat ceiling's height above the finished floor; **or** |
| `ceilings` | the finished ceiling's underside as flat pieces, each a list of 3D points, together covering the whole floor (give one or the other, never both) |

### unknown_spaces

`rooms` lists every room. A host that finds an enclosed space with no room drawn in it (walls all round, no Room: in Revit, a plan circuit with no Room) can't say what it is, and it may be a bedroom nobody drew a room in. Each such space is one entry here, `{id, name}` (the name says where it is: "Enclosed area on L1, 331.4 sq ft, around x 12, y 40"). Left out, or `[]`: there are none.

Each is measured as a sleeping room that may not be one: nothing of it is measured, and every rule row about it (its floor area, its escape openings, "a sleeping room with no escape opening fails") needs review, never a pass and never a fail, with the reason "an enclosed space with no room drawn in it: its use isn't known…". A host may give each its size, `area_sq_ft` (square feet, the host's own figure: words only, never measured). Where a story (`level`) has two or more, they are said together: one sleeping room, one space and one corridor that may be one for all of them, the reason giving their count and sizes and the one-tick way out (Gordium: No rooms on this level), and the story's routes one stop; every row about them needs review as each one's did, and the pane shows one card for every such area ([the enclosed-areas decision](../decisions/2026-12-02_enclosed_areas_together.md)). The rooms drawn are still checked as usual, so a drawn bedroom that fails still fails, and a rule over every sleeping room can't pass while a space may be one. A "no basements", "no habitable attics" or "no sleeping lofts" claim (`has_none`) isn't taken beside any unknown space. An unknown space is only given with `rooms`; an entry that isn't a mapping with a text `id` leaves every room not read.

### openings

Every window and door of the building, each once (only those marked `escape: true` in a sleeping room are measured as escape openings; one marked in another room is listed as not checked). The Building Code check also measures every one that isn't a door as a window, for 1015.8 (`docs/interior/interior_measurements.md`, Windows), and only a description that states `openings_complete: true` (every window and door of the building is in the list) lets the windows sent settle 1015.8, and the escape openings sent settle the Building Code's escape-opening rules (1031); without it, one more row for each stands for the windows, and the escape openings, it may leave out, and needs review (review round 2, and GOD-214 for escape openings: the Revit reader still sends openings with a closed workset's or an unloaded link's windows and doors left out, and doesn't send the statement yet).

| Key | Meaning |
|---|---|
| `room` | the id of the room it opens from |
| `escape` | true if the architect marks it as the room's emergency escape and rescue opening. Left out, the whole list is unread (every escape-opening rule needs review), except where the law makes the mark moot (`model_measurement/interior/moot.py`): an opening between two rooms (`between_rooms`), neither of which is or may be outdoors, opens to no yard or public way, so it is no escape opening; an opening of a room stated `sleeping: false`, in a house whose `has_none` rules out basements, habitable attics and sleeping lofts (each claim stated as a fact, never `reading: true`), is none R319.1 asks for. Such an opening is listed in the measuring's `set_aside`, with why (never `not_checked`, which the check shows as one marked yet unchecked). Where every opening is set aside, the list is unread (needs review), never none |
| `between_rooms` | the two rooms an opening joins (`[a, b]`, two room ids; in Revit its From Room and To Room), only where it joins two different rooms: sent so a blank `escape` (and a door's blank `exit`) is set aside as above. A door's `sides` (the Building Code's), where given too, must name the same two rooms, else the mark is asked |
| `operation` | `casement`, `side_hinged_door` (hinged); `double_hung`, `single_hung`, `horizontal_slider`, `sliding_door` (sliding); `fixed`; or `awning`, `hopper`, `pivot`, `tilt_turn`, `other` (these need `stated_clear`) |
| `frame` | the frame's clear inside opening in the opening's own elevation: `{left, right, bottom, top}` (u, u, z, z) |
| `sashes` | a sliding window or door: each sash (rails and stiles included: glass isn't a way out) as `{left, right, bottom, top}`, **in its fully open position**, within the frame |
| `hinged` | a hinged one: `{side: left|right, open_angle, sash_width, sash_thickness, hinge_offset}` (one sash closing the whole frame; a pair or a sash beside fixed glass isn't measured yet): the jamb it hinges on, the angle it opens to by its normal operation (its hardware's stop, in degrees from closed), and how far its hinge edge stands off that jamb when open (0 for a sash hinged right at the jamb; hardware that slides the sash in from the jamb makes it more) |
| `stated_clear` | the maker's net clear opening: `{width, height, bottom, source}`, bottom an elevation. Required for the operations that need it; allowed for any (then it and the drawn one must agree within 1/16 in). `test_stamp: true` added by the host when the size rests on a test stamp (the Revit trial's Record houses: made up, not an architect's; GOD-74): the clear opening is then not measured (`clear_test_stamp`), only the recorded houses' comparison takes it (`recordings.house_sizes`) |
| `ground_outside` | the finished ground level adjacent to the opening outside: one elevation, or a list (at each end, for sloping ground). In Revit, for a window, read from the Toposolids where Project Information's Gordium: Toposolid is finished ground is Yes (or, blank, the phases show them finished: the existing ground drawn in an earlier phase and demolished, every one created in the last), 1 in beyond the wall's outer face at each end of the opening and its middle, and the highest and lowest point along its width where they are neither (RCNYS R202 GRADE: "The finished ground level adjoining the building at all exterior walls"), and only where the ground is plain there (`GroundReader`: nothing standing over it, one ground, not rising away from the wall within 6 ft); a door's only where its type's clear height is confirmed (never by a test stamp), sent with `clear_bottom_between` |
| `landing_low` | for a door, optional: a lower bound of the lowest finished ground over its landing, its width from 1 in out to 44 in out from the wall's outer face (BCNYS 1010.1.5's landing length), each place raised by the fall an exterior landing may have that far out, 0.25 in per 12 in (1010.1.4's 2-percent slope): an elevation, never above the true lowest, and lower where a ground triangle runs under another ground (a raised patio drawn as a subdivision on the lawn may read as the lawn under it, where a lawn triangle under it is the ground at the middle of its own part of the landing). Read only beside `ground_outside`, from the same ground: every triangle that is the ground at a place of a 2 in grid over the landing, or at the middle of its own part of the landing, is read at the corners of its part of the landing (the triangle cut to it), exactly. Left out where a place of the grid has no ground or two (a hole, past the Toposolid's edge, two grounds not one a subdivision on the other), where its ground may rise more than 1/16 in above the highest at its face (a mound or a step up between the places the ground is read), with the phases deciding where a place of the grid has no existing ground under it, where the door's width isn't known, or where more than 5,000 triangles are near it (its solid's bottom and sides counted) (`GroundReader.LandingLow`). What it can't see: a hole or a separate ground that fits between the grid's places (up to about 2.8 in across; a trench up to 2 in wide), or a small triangle of ground that does and is not the ground at the middle of its part; the derived door's reading says so. It bounds the landing's depth, not its slope: a step down or a dip within it (never a step up) is taken while every place stays within 1/2 in of the floor once the fall allowed there is added (at most about 1 in at its far edge); the landing's own rules (1010.1.4, 1010.1.5, 1003.5) always need review. Ground graded away from the house faster than 2 percent (RCNYS R401.3's 5 percent lawn, with no landing drawn) and a landing only 36 in long (1010.1.5's exception for R-3, U and within R-2 units) are not taken to be at grade. The escape routes take a stair's unmarked door straight outside to be its door out by its own ground only with its room's floor and its bottoms not more than 1/2 in over it too: a strip at grade then a drop or a pit within 44 in is no landing at grade (GOD-246); a door without it is never taken to be at grade by its own ground |
| `clear_bottom_between` | for an opening with no clear bottom known (a door: its threshold isn't drawn), the lowest and the highest its clear opening's bottom could be: `[low, high]`, elevations. Only the ground outside it is compared with them: below grade where the highest is more than 1/16 in under the ground, not where the lowest is more than 1/16 in over it, else no value; the least depth from the highest. In Revit: the higher of the door's own and its wall opening's bottoms, and its top less its stamp-confirmed clear height (`InteriorReader.DoorBottom`) |
| `area_well` | for an opening below the ground: `{floor_elevation, width, projection}`: the well's floor, its size along the wall and out from it |
| `stated_well` | what the architect states of the opening and its area well (in Revit, the window's or door's own marks: a well isn't in Revit's vocabulary), each key optional: `below_grade` (true or false: the bottom of its clear opening is below the adjacent grade, BCNYS 1031.5), `area` (the well's horizontal area, in `units` squared: a curved well's own, never read as its width times its projection), `width`, `projection`, `depth` (its vertical depth below the ground around it), `ladder` (`ladder`, `steps`, `ladder_blocked` or `steps_blocked` (the open window or door obstructs it: never the ladder 1031.5.2 accepts) or `none`), `ladder_width` (the ladder's or steps' inside width), `ladder_projection` (the rungs' distance from the wall), `rung_spacing`, `step_tread`, `step_riser`, `full_height` (true or false), `ladder_encroachment`, `other_encroachment` (how far the ladder or steps, or anything else, reach into the well's required 36 in by 36 in). Each given is handed to the rules as the architect's statement (`opening_below_grade`, the `area_well_` measures); `ladder: none` gives `ladder_encroachment` 0. A host that sends `stated_well` states that each key it leaves out is not stated: its measure has no value and its reason names the marks (the pane's card opens them), except what the `ground_outside` given measures, with no drawn `area_well`: `below_grade` (true where the ground stands more than 1/16 in above a bottom its clear opening could have, false where every bottom stands more than 1/16 in above it, or, with nothing given that places the opening in height (no frame, sashes or maker's clear opening), where its room's floor does, as Gordium's reading to confirm; else no value) and, below grade, the well's least `depth` (the ground over the highest bottom: its floor is at or below that bottom, Gordium's reading), handed to the rules only past 44 in and as a reading to confirm (`docs/interior/interior_measurements.md`). A statement wins over the ground unless they disagree by more than 1/16 in (`below_grade: true` with the ground under every bottom, a `depth` under the least depth): then no value, naming both. A value that can't be read, a stated size that disagrees with the drawn `area_well` by more than 1/16 in, an area over the stated width times projection, a reach stated beside `ladder: none` other than 0, or `below_grade: false` beside a drawn `area_well`, a `ground_outside` above the clear opening's bottom, a `ground_outside` that can't be read, or any `ground_outside` where no clear bottom is known unless its room's floor stands more than 1/16 in over it, gives no value; both codes' size rules (BCNYS 1031.5.1, RCNYS R319.4.1) read `other_encroachment` and `ladder_encroachment` with the size: a well with anything else in its required dimensions, or a ladder or steps reaching in where none is required (a well 44 in deep or less) or more than 6 in, fails; a ladder or steps the open window or door obstructs (`ladder_blocked`, `steps_blocked`, or the word not stated) reaching in 6 in or less in a well over 44 in deep needs review (an open question in both rulebooks; in a shallower well it fails); a reach not stated needs review; a key the format doesn't know refuses them all (`model_measurement/interior/openings.py` `stated_well`). Not sent: as before, the well rules need review |
| `fall_prevention` | what the architect states of a window's fall prevention (BCNYS 1015.8; RCNYS R321.2.1, which accepts only the two ASTM F2090 devices): `astm_f2090_fall_prevention_device`, `astm_f2090_opening_control_device`, `astm_f2006_fall_prevention_device` or `none`. Not given: not stated, and 1015.8's or R321.2.1's row for a window in its reach whose opening passes a 4 in sphere needs review. No host sends it yet (the Revit marks are to do) |
| `replacement` | true or false: the window replaces an existing window, its sash and glazed portion (RCNYS BO102.6; in Revit, the window mark Gordium: Replacement window). Read by the Residential Code's house guard only, for a house stated existing (`building.existing_building_work` true): an escape window marked true that falls short of an R319 limit needs review, never fails and never passes (R319.5, BO105.2.2, BO105.2.3); its window fall protection fail (R321.2.1) stands (BO102.6.3), where a window not marked true, in a room not marked in an addition, has that fail turned to needs review (an existing window the work leaves in place). True on a project stated new: neither is read (`design_checker/existing_work.py`; [window replacement](../decisions/2026-12-01_window_replacement.md)) | no replacement: R319's rows as the code for new work gives them (R321.2.1's fail on a house stated existing: as said beside) |

### stairs

One entry per **flight** (a run of treads between landings; R318 calls it a flight). Only straight flights with rectangular treads are measured now.

**The stairs found (`stairs_found`, with `stairs_not_complete`).** A host that can read the stairs it knows as stairs but can't say they are every stair of the building (the Revit reader without the architect's tick "these are all the stairs", or beside something that may be a stair it doesn't read: a generic family, a closed workset, a link) sends them as `stairs_found`, the same entries as `stairs`, and leaves `stairs` out; `stairs_not_complete` lists why, in the host's words. Each flight found is measured as any (`model_measurement/interior`), and one more part, "Stairs the model may leave out", stands for the rest: every stair measure not measured, its reason naming the host's first three, so no stair rule passes the building on the flights found alone. Only a question about one flight reads them (which rooms it stands in, its headroom past its foot: `interior/read.py`'s `flights_given`); every question about the building's stairs as a whole (a story reached by a stair, a room holding none, a window with none below it, "no stairs") reads `stairs` alone, as not given. Given beside `stairs`, it is ignored; an empty `stairs_found` is nothing found, never none.

| Key | Meaning |
|---|---|
| `bottom_elevation` | the finished floor or landing at the flight's foot |
| `spiral` | optional, true or false: whether the flight is a spiral stairway (R202), from the host's own record of its shape (a Revit run's style). `false` is taken only for a flight whose nosings make it straight; `true` isn't taken yet (nothing measured shows R202's closed circular form around a column, and a curved stair isn't one); left out, it is not known (the rules that turn on it need review) |
| `nosings` | the leading edge of each tread, bottom to top, then the leading edge of the floor or landing at the top: each `[[x, y, z], [x, y, z]]`, its two ends across the stair's width |
| `sides` | `{left, right}`, looking up the stair: the plan line of what bounds the flight above handrail height (a finished wall face, a guard's inside face), from before the first nosing to past the top one, standing at the tread ends (no more than 1 1/2 in, a skirt or stringer, out beyond them; the treads may run past it into the wall); or `open` for a side with neither (then the tread ends bound it) |
| `handrails` | a list (empty for none) of `{side: left|right, inner_edge}`: the plan line of the handrail's edge nearest the middle of the stair, as far as it runs |
| `overhead` | the underside of everything above the flight (ceiling, the floor above and its framing, a beam, a soffit), as flat pieces of 3D points, together covering the whole flight seen from above (an empty list is refused: nothing above can't be told from nothing sent) |

### doors

| Key | Meaning |
|---|---|
| `exit` | true for the door the architect marks as the dwelling's required exit door. Left out, the whole list is unread, except for a door between two rooms (`between_rooms`, or `sides` naming two rooms), neither of which is or may be outdoors: the required egress door opens to the outside, so its blank mark is set aside (listed in `set_aside`, with why); where every door is, the list is unread (needs review), never none |
| `between_rooms` | as an opening's (above) |
| `operation` | `side_hinged`, `sliding`, `folding`, `pocket`, `other` |
| `hinge_side` | `left` or `right`, in the door's own elevation |
| `stops` | `{hinge, latch}`: the u of the face of each jamb stop |
| `hinge_pin` | `[u, n]`: the hinge pin's centre in the door's plan: at the leaf's hinge-side corner on the face it swings toward, or beyond it (a pin more than 1/16 in behind that face, or back toward the hinge jamb, doesn't hang the leaf: no clear width) |
| `leaf_closed` | `[[u, n], [u, n]]`: two opposite corners of the leaf, closed, in the door's plan: thicker than nothing, spanning the opening: reaching the latch-side stop, and no more than 3/4 in (a stop's lap) behind the hinge-side stop |
| `threshold_top`, `head_stop_bottom` | the top of the threshold and the bottom of the head stop, elevations |
| `stated_clear` | optional: the maker's clear opening, `{width, height, source}`, both sizes required and more than zero, measured as R318.2 measures them (the width between the face of the door and the stop with the door open 90 degrees, the height from the top of the threshold to the bottom of the stop; a maker's "door size" or rough opening is not it), and `source` the maker's publication it comes from (required, not empty). No other key, but `test_stamp: true`, added by the host when the size rests on a test stamp (the Revit trial's Record houses: made up, not an architect's; GOD-74): then neither size counts (`clear_test_stamp`), nor does the door's `plan` place a route (routes/floor.py), and only the recorded houses' comparison takes it (`recordings.house_sizes`). Given with the drawn values, the less favourable (the smaller) of the two counts for each size; given alone (none of that size's drawn keys), it counts; given but malformed, neither size counts (never dropped, never defaulted). The measured door says in `from` which each size came from ([interior_measurements.md](interior_measurements.md#the-exit-door-egress_door)) |

A door's `stated_clear` was added within `gordium.interior/1` (2026-11-20): an optional key, so a description without it measures exactly as before. How the Revit add-in will fill it: [revit_interior_reading_design.md](../revit/revit_interior_reading_design.md), section 4 (Doors).

### guards

Either a guard at a level walking surface, or one along a stair (give `walking_surface` or `stair`, not both).

| Key | Meaning |
|---|---|
| `walking_surface` | the finished walking surface the guard protects (a loft's floor, a landing) |
| `top` | the top of the guard |
| `extent` | `{left, right}`: the u of what the guard ends against at each end (a wall, a newel post): solid beyond |
| `members` | every rail, baluster, post and panel in the guard's elevation, `{left, right, bottom, top}`; the members (the top rail) must reach `top` all along the guard, or it gets no height |
| `stair` | for a guard along a stair: the stair's id |
| `top_line` | for a guard along a stair: the top of the guard as 3D points, running the flight's whole length, in plan on the side of the stair it stands along (the same line as that side's guard inside face in the stair's `sides`, within 1/16 in), else it gets no height |

### has_none

What the house has none of, each claim with where it comes from ([decision](../decisions/2026-11-16_interior_absent_parts.md)). Each entry:

| Key | Meaning |
|---|---|
| `kind` | one of the kinds below |
| `source` | where the claim comes from: the sheet and callout ("none drawn: A-2, A-3"), or the host and who ticked it ("no Ramp elements in the model; ticked by the architect"). Required: a claim without one isn't taken |
| `reading` | optional, `true` where the claim rests on a reading of the law, not the drawings alone ("an unfinished attic is not a habitable attic"): the checker shows it as one to confirm (needs review) |

| Kind | What it settles |
|---|---|
| `basement`, `habitable_attic`, `ramp`, `alternating_tread_device`, `ships_ladder` | that part kind (`rule_format/parts.yaml`) is an empty list: its rules, and the rules for what sits within it (R319.1's escape opening in a basement or habitable attic), are not applicable |
| `sleeping_loft` | the same for sleeping lofts and for the room a sleeping loft is open to (`loft_room`); and every stair given gets `stair_serves_sleeping_loft: false` |
| `patio_cover` | every escape opening measured gets `opening_into_patio_cover: false` |
| `deck_porch_or_cantilever_over_escape_opening` | every escape opening measured gets `opening_under_projection: false` (a claim about the openings: a house may have a porch over none of them) |

A claim isn't taken (its kind stays not read, its rules need review, and the reason is one of the description's problems) when: `has_none` isn't a list; an entry has no `kind`, or one not in the table (the kinds the format lists itself are said with their own list: `stairs: []`, `openings: []`, `doors: []`, `guards: []`; a room that isn't a sleeping room says `sleeping: false`, since `rooms: []` is a house not drawn yet); its `source` is missing or empty; `reading` isn't true or false; it has a key other than `kind`, `source` and `reading` (a mistyped `reading` must never read as settled); the same kind is named twice; or the description also gives that kind's list as anything but an empty list (`ramps`, `basements`, `habitable_attics`, `sleeping_lofts`, `alternating_tread_devices`, `ships_ladders`, `patio_covers`: the lists a later reader will fill), which contradicts it. A "no basements" claim is also refused beside a space the description shows below the ground, or may: an opening with an `area_well`; a room's `floor_elevation` or a stair's `bottom_elevation` below the highest `ground_outside` given at any opening (a walk-out below the uphill ground is one to confirm too); or a ground, floor or stair foot given that isn't a number. It is refused too beside a floor of rooms that may stand below the ground even with no ground given (Revit eval 2026-12-15: a Basement Floor level 7 ft 4 1/2 in below every door out, a room on it): a room's floor (its `floor_elevation`, else its `level`'s elevation) more than 4 ft below the lowest bottom of a door to the outside, the way in at the ground (`outside` on a side, or `exit_kind: exterior_at_discharge`; its `sill_elevation`, else its level's elevation; a door out upstairs, to a balcony, a deck or an exterior stair, stands above the ground, and a walk-out, a floor with its own door out, is left to the comparison with the `ground_outside` given), or, with rooms on floors more than 4 ft apart and no such door placed, the lowest of them (Gordium's reading: about half a story, more than any step down within a floor and less than any story under another; `has_none.below_entrance`). It never says there is a basement: the check's answer gives that floor (`basement_shown`: its level, elevation and room count) for a host to show, and each claim not taken with why (`has_none_not_used`). A "no sleeping lofts" claim is refused beside a room drawn within another room's height (its floor over the other's in plan, above the other's floor and below the highest point of its ceiling), or a room whose floor or ceiling is given but can't be read; a room upstairs is at or above the ceiling of the room below, so it never is. Both checks are partial: with no ground given, nothing is compared; a room drawn with no floor at all (a room that isn't a sleeping room needn't be) isn't compared; and a loft over a low room, open only to a taller room beside it, isn't caught. The claim about openings has no list to contradict yet.

**How each reader fills it.** Always from the architect's statement, never from not finding something:

- **Rhino:** a "the house has none of" list the architect ticks per kind, with the sheet or a note as the source.
- **Revit** knows every element in the model, so it can *propose* a claim (no Ramp elements; no stair of a ship's-ladder type; no Room tagged as a loft), but a ramp drawn as a sloped floor, or a ship's ladder as a generic family, is invisible to that scan. A proposal is sent only once the architect ticks it, and the source says both ("no Ramp elements in the model; ticked by the architect"). The add-in's status list (`Answers.cs`) doesn't know the checker's `not_applicable` item status yet: it sends no interior today, so it never receives one, but it must learn the status before it sends `has_none`.
- **An IFC reader** proposes the same way from element types (`IfcRamp`, `IfcStair` of type `LADDER`) and sends a claim only once it is ticked.

### has_none_held

Optional. The "has none" statements the host made but held back from `has_none`, each with why, in the host's words (GOD-223): the architect ticked "no ramps", but something in the model could hide one, so the host sends no claim. Words only, never a claim: the kind stays not read and every rule of it needs review exactly as it would without this list; only those rows' reasons say the statement isn't used, and why ("the ramps aren't read yet; the "no ramps" statement isn't used: generic model "Box" may be a stair, ramp or ladder"). Their cards are as without it: whose a row is to settle is the blockers' own (docs/decisions/2026-12-17_blockers.md), since a why may name the architect's fix (a link to load) or Gordium's limit (a ramp drawn, which Gordium doesn't read yet). A Building Code row that waits on the "no ramps" tick says it too ("Gordium: This house has no ramps" is ticked, but isn't used: …), and its card says the tick isn't used rather than "not stated"; what it asks is unchanged. A kind with no part rows of its own (patio covers, porches over an escape opening) has no row to say it on. A claim the measuring refuses (said twice, contradicted) is said on its house-code rows the same way, with the problem's words; a Building Code ramp row says the tick "can't be read (<why>)" on its fix-the-model card. Each entry:

| Key | Meaning |
|---|---|
| `kind` | one of `has_none`'s kinds |
| `why` | why the host held it back, in its words (text, not empty) |

Left out, nothing is held back (Rhino and older hosts: as before). An entry that isn't exactly a `kind` and a `why`, a kind not in the table, a kind held back twice, or a kind also claimed in `has_none` is one of the description's problems (shown as the interior drawing needing review), and isn't said. The measured output gives every kind's statement not used as `has_none_unused: {part kind: why}`.

**Revit** sends one entry per "has none" tick set Yes but not sent: what is drawn against it, or what could hide one (`HasNone.Held`), the plainest reason first, as the pane says it beside the tick.

## The route additions (a commercial story's escape routes)

Added within `gordium.interior/1` (2026-11-21) for measuring a story's routes: travel distance, and later common
path, dead ends, remoteness and areas ([the design](../decisions/2026-11-20_route_measurement.md)). Every key is
optional, so a house description measures exactly as before; the route code reads them
(`model_measurement/routes/floor.py`) and **a key left out is "not read", never a default**: what each absence does
is in the last column. Coordinates are plan points in `units`, like everything else.

| Key | Where | What it says | Left out |
|---|---|---|---|
| `rooms_not_read: [words]` | the description | sent only with `rooms` left out: why the host read no room, in its words ("No rooms are drawn", "Workset \"Upper floor\" is closed: a room could be in it (open it)", "the model's 19 Rooms are not placed (in a schedule only, nowhere on the plan)", "No room is in the phase Gordium checks, \"New Construction\" (the last): the model's 12 Rooms are in \"Existing\""). Every rule over the building's spaces or corridors then needs review in these words, never not applicable for want of a space (`model_measurement/routes` `unread_parts`). Likewise, with `rooms` given, a room on no story read, and a story in `levels` with no indoor room drawn on it (a deck or balcony alone is none; no enclosed space with no room either, and not marked `not_a_story` or `no_rooms`), each keeps every such rule needing review, saying which, and such a story may hold a sleeping room, a room in the work area and one of an addition too (every rule over them needs review); with `rooms` left out and these words given, the sleeping-room rules say them too; that story's areas, routes, dwelling units and occupant load aren't measured ([the no-rooms fix](../decisions/2026-12-01_no_rooms_never_not_applicable.md)) | the rules say only that the model sends no rooms |
| `on_plan` | a room | false where the host says the room isn't on the plan where it can be read (in Revit, a Room not enclosed, redundant, or unplaced and marked or named a sleeping room): sent with no floor, it is checked by a person: the house measuring reads it as a sleeping room that may not be one (every row about it needs review, never a pass or a fail; one marked `sleeping: false` is none, and its sleeping flag may be left out), its story's routes aren't measured, one on no story keeps every rule over spaces needing review, a "no basements, attics or lofts" claim isn't taken beside it, and the work area's share isn't measured | on the plan, read as any room |
| `levels: [{id, name, elevation}]` | the description | the stories | no story's routes are measured |
| `all_levels: [{id, name, elevation}]` | the description | every level of the model, one with nothing drawn on it too (an open parking story, a roof, a datum): the Revit reader sends every one. A level in both `levels` and `all_levels` has the same elevation in each (within 1/16 in): where they disagree no story is placed. Read for where each story sits against the grade plane (`routes/story_place.py`): each level with no rooms is tried as a story and as not; and for the building's level facts (`story_place.building`: the most stories any story can stand above another, every level not marked `not_a_story` counted as one; nothing below the level of exit discharge, where no level, room floor or stair foot lies below the lowest level and every door to the outside is on it, its bottom (`sill_elevation`) and its room's floor at the level's height, the stairs read (`stairs` given, `[]` for none); no level with stories both above and below it), which set aside BCNYS 1005.6, 1009.2.1 and 1023.8 | no story's place against the grade plane is measured (a story with nothing drawn may be missing from `levels`), nor any of the building's level facts (their flags stay a person's check) |
| `no_rooms` | an `all_levels` level | true where the architect states the level holds no room (in Revit, the level mark Gordium: No rooms on this level: a roof, a garage level with a door on it): with nothing drawn on it, no room nobody drew is looked for there, so it keeps no space, corridor or sleeping-room rule needing review ([the no-rooms fix](../decisions/2026-12-01_no_rooms_never_not_applicable.md)); a value other than true is not said | not said: a story listed with nothing on it may hold rooms nobody drew |
| `not_a_story` | an `all_levels` level | true where the architect states the level is no story of the building (in Revit, the level mark Gordium: Not a story: a reference or datum level, a roof level): the story places never try it as a story nobody drew rooms on, nor as a level within a story's floors or the lowest level ([story facts, step 1](../decisions/2026-11-25_story_facts_from_the_model.md)). A level so marked with rooms, or an enclosed space with no room, on it disagrees with the mark, and no story is placed; a value other than true or false (left out or null: not said) places nothing | not said: a level with no rooms is tried both as a story and not |
| `level` | each room, door and unknown space | the id of the story it is on | no story's routes are measured (a part that can't be placed) |
| `use` | a room | one of `corridor`, `lobby`, `day_care`, `accessory_storage`, `kitchen`, `toilet`, `closet`, `workroom`, `other`. Where it is left out and the room's `function` settles one, Gordium reads one from it, as its reading, never as stated (`model_measurement/routes/room_use.py`): `commercial_kitchen` reads `kitchen`; `accessory_storage_mechanical` and `storage_stock_shipping` read `accessory_storage`; `day_care` reads `day_care`; any other occupied function reads `other`; none is read from `agricultural`, `aircraft_hangar`, `airport_baggage_handling`, `airport_concourse`, `library_stack`, `mall`, `parking_garage`, `warehouse`, the outdoor words or `vestibule`, nor on a room with `pass_through: true`. The reading never makes a room crossable (the room stays end-only, as with no use). It counts the room in the story's areas (`story_accessory_area`, `story_day_care_net_area`), each row reading them showing the reading and never passing on it (a room read from `accessory_storage_mechanical`, which may be a mechanical room, never counts in the storage area on the reading: that area waits on its mark, a mechanical room marked `workroom`); and where a corridor or lobby, which no function rules out, could make a figure kinder (whether the room may be a corridor, a door's side to a corridor, the dwelling units on its story) the figure waits on the mark, its reason naming the reading. A stated `use` always wins; one the function really contradicts (`other`, `corridor` or `lobby` beside a kitchen's or a storeroom's function, a `day_care` mismatch) is said as a person's check (`other` beside `accessory_storage_mechanical` agrees, a mechanical room, unless `pass_through: true`, said as a crossing to check), never an end-only use beside a gross-area function (docs/decisions/2026-12-02_room_use_from_function.md). In Revit "Confirm the readings", on the page of each result waiting on the Gordium: Use card, shows each reading and writes the ones ticked into Gordium: Use (the answer's `view.room_use_readings`: docs/revit/checker_ui_data.md). To do: one choice in Mark for egress for a room's Gordium: Use and Gordium: Function together, so a room is never marked one without the other | the room is end-only (a route may start in it, never cross it) |
| `lockable`, `pass_through` | a room | true or false: whether it can be locked; whether the architect states it is accessory to the rooms it serves, with a discernible path to an exit (IBC 1014.2 item 1) | the room is end-only |
| `in_work_area` | a room | true or false: the room is in the work area of work on an existing building (EBCNYS 202 WORK AREA: the reconfigured spaces as the construction documents show them). The rooms marked true, as a share of every room's floor area on the floors drawn, are checked against the stated level: any room marked with Level 1 (202: a work area is reconfigured space, which Level 1, 602, has none of), over 50 percent with Level 2, 50 percent or less with Level 3 (604.1: Level 3 where the work area exceeds 50 percent of the building area); a contradiction leaves the level unread (design_checker/existing_work.py). For a house (the Residential Code's Appendix BO, BO103.1 WORK AREA: any alteration work, a stair standing in the room or rising from it included), each room marked true has its ceiling height checked (R313.1.2, BO105.9), and a sleeping room on a story every room of which is marked false needs no escape opening this work asks for (BO105.11: needs review) (`model_measurement/interior/work_area.py`; [the finished basement bedroom](../decisions/2026-11-30_finished_basement_bedroom.md)) | not known: no share is measured; for a house, no room's ceiling height is checked and no escape opening is lifted (stated existing: needs review, beside rooms marked or with none marked) |
| `in_addition` | a room | true or false: the room is floor area an addition to an existing house makes (RCNYS R202 ADDITION: "An extension or increase in floor area, number of stories or height"), everything in it built new (in Revit, the room mark Gordium: Addition). Read by the Residential Code's law only: each room marked true has its ceiling height checked against R313.1, new construction's (BO106.1: `addition_room`), and a stair every room of which (under its nosings, at its foot and head, over it up to its overhead) is marked true keeps, for a house stated existing (`building.existing_building_work` true; not stated, they need review), its passes of the stair rules Appendix BO can make stricter for an existing stair (BO105.10.2 to BO105.10.4); a sleeping room marked true never has its missing escape opening lifted (R319.6). A room marked true needs no `in_work_area` mark (an addition is no alteration work, BO103.1) (`model_measurement/interior/work_area.py`; [the rear addition](../decisions/2026-12-01_rear_addition.md)) | not known: where another room is marked, a room of the addition's ceiling rule needing review; no stair's passes rest on it |
| `previous_occupancy_group` | a room | one of the Building Code's groups (`B`, `R-3`...): the group the room had before a change of occupancy of part of the building (in Revit, the room mark Gordium: Previous occupancy group). Read only for stated work on an existing building under the work area method with a change of occupancy stated: a room marked with a group the building no longer has (not among `building.occupancy_groups`, and, where `building.previous_occupancy_groups` is stated, among it) surely changed, and Table 1011.5 says which way; the Building Code's Chapter 10 rows of its space or corridor (with the rooms joined to it), of a door whose two sides are rooms that so changed (or one such room and `outside`; a side that is neither is not known) of a flight every room it stands in so changed (under its nosings, at its foot and head), of a window, escape opening or sleeping room whose room so changed, of a guard along such a flight, and of a story every room of which so changed stand where Chapter 10 makes the Building Code the law (`design_checker/existing_work.py`, parts d3 and d4 of [the plan](../decisions/2026-11-29_ny_existing_building_code.md)) | not known: the room isn't read as changed; a word that isn't a group, a group the building still has and one not among its groups before are each named, and their parts keep the guard. A room so marked beside a whole-building change (groups before and after sharing none) stops that reading, the consistently marked rooms lifting on their own |
| `not_occupied` | a room | true or false: the architect states nobody occupies it (an abandoned space, a door permanently fixed shut, a shaft or chase; not a room visited for storage, maintenance, testing or inspection, NFPA 101 A.3.3.21.6). True: NFPA 101's travel and common path aren't measured from its points (7.6.1(1) "starting from the most remote point subject to occupancy"; A.3.3.47), each such figure saying which rooms it left out; the IBC's still are (1016.1 "the most remote point within a story"); it is crossed only where it otherwise could be. Refused on a sleeping room or a `day_care` room (the room isn't read) ([route note decision 1b](../decisions/2026-11-20_route_measurement.md)) | occupied: measured like any room |
| `function` | a room | its Table 1004.5 function (BCNYS 1004.5), as the architect states it (in Revit, the room mark Gordium: Function), one of: `accessory_storage_mechanical`, `agricultural`, `aircraft_hangar`, `airport_baggage_claim`, `airport_baggage_handling`, `airport_concourse`, `airport_waiting`, `gaming_floor`, `exhibit_gallery_museum`, `assembly_fixed_seats`, `assembly_concentrated`, `assembly_standing`, `assembly_unconcentrated`, `bowling_center`, `business`, `concentrated_business`, `courtroom`, `day_care`, `dormitory`, `classroom`, `vocational_shop`, `exercise_room`, `h5_fabrication`, `industrial`, `information_technology`, `inpatient_treatment`, `outpatient`, `institutional_sleeping`, `commercial_kitchen`, `library_reading_room`, `library_stack`, `locker_room`, `mall`, `mercantile`, `storage_stock_shipping`, `parking_garage`, `residential`, `rink_pool`, `pool_deck`, `stage_platform`, `warehouse` (the table's rows, in its order: `new_york_state_building/5_building_code_rules/drafted/records/occupant_load_factors.yaml` gives each one's factor, gross or net, and row); or, for a room that is outdoors, `porch`, `balcony`, `deck` or `terrace` (none of the table's rows: the room is read as the outside by `model_measurement/routes/outdoor.py`, so its area is no indoor floor area and no occupant load, it is no room of the routes, and a door into it is a door to the outside; a door wholly outdoors is said and read by no door rule, and an exit marked beyond it, or an opening with no door into it, leaves its story's routes at needs review). Or `vestibule`, for a room that is only a way out behind an exit stair (none of the table's rows either: it holds no occupant load of its own, as a corridor holds none, and a door out of it, where its rooms open only into exit rooms the rest of the story reaches, is that exit's, never a second one: `model_measurement/routes/floor.py`'s vestibules). A room stating no function whose whole name is one of those four words (in any case) is read the same; one whose name holds one anywhere else ("Front porch", "Porch1", "Pool deck", "Balconies"), or whose function is none of the table's rows and holds one ("Covered porch", typed outside the list), can't be told, and its story's routes need review, saying so; so can one reading outdoors but marked `sleeping` or a `day_care` (kept, as neither). A room whose id another shares, on no listed level, or whose `sleeping` or `use` the floor can't read, is never read as outdoors (the floor refuses it as before); `sleeping` left out is no mark. The work area's share (`design_checker/existing_work.py`) is read with each outdoor room, and each that may be one (the floor's refused ones too), in and out (more than 8 such rooms: the stated level isn't read), since a covered porch may be building area (202). Stated, never guessed: a host may suggest one from the room's name (BEDROOM, LIVING: `residential`; STORAGE: `storage_stock_shipping`), shown with its basis and written only when the architect accepts it. The Building Code's occupant loads are worked out from it (`design_checker/occupant_load.py`: area inside the walls / the factor; a gross factor as two readings, the room's own area and grossed up by the story's corridors, stairs and walls; at most one occupant per 7 sq ft where 1004.5.1's increase isn't ruled out). Every reader takes it with spaces around it trimmed and in any case (`Residential`, ` Commercial_Kitchen ` are `residential`, `commercial_kitchen`: `model_measurement/routes/floor.py`'s `function_of`). A value not in the list even so (`kitchenette`, `commercial kitchen`, a number) is never read as none: it is said, the room's load not worked out, the 1016.2 crossings through it not measured, the code choice left to review (it may be a room of care) and a stated No care facility, assembly spaces, fixed seating, stage, hangar or mall not read beside it | the room's occupant load, and its story's, aren't worked out (needs review); a corridor, an exit enclosure, or a closet or toilet with none holds no load of its own (an accessory storage room with none is like any other room: Table 1004.5 gives it its own factor; a function stated on a room marked `corridor`, or on an exit enclosure, leaves its story's load not worked out); a room a closet, storeroom or toilet with a load is served through (or a chain of them) has its own load left not worked out (1004.2: theirs adds to it) |
| `unit` | a room | the name of the dwelling unit the room belongs to, as the architect states it (in Revit, the room mark Gordium: Unit; text, or a whole number): where any room of a story has one, the story's dwelling units (`story_dwelling_units`, BCNYS Table 1006.3.4(1)) are counted from the names, one unit per name, instead of grouped from the drawing ([story facts, step 3](../decisions/2026-11-25_story_facts_from_the_model.md)); blank text is no mark. Not measured where a mark isn't one name (two or more, "1A, 1B"; not text or a whole number), two names differ only in capitals or in where spaces stand, a unit's rooms on the story aren't joined through its own rooms, its lived-in rooms all state a listed other use, a room the drawing takes as an exit has one, a lived-in room with none may be a unit's (any function but a listed other use, or none), a corridor or lobby with none states such a function and opens into rooms of fewer than two named units, or an exit with none states any function. The limit left, said beside the count: a unit's room left unmarked and marked a corridor, lobby or exit can't be told from a room shared between units | no room of the story marked: its units are grouped from the drawing |
| `fire_rating_hours` | a room whose `use` is `corridor` | the fire-resistance rating of the corridor's walls, in hours (`0` where they aren't rated; the least, where its walls differ), as the architect states the assemblies (BCNYS Table 1020.2; the NFPA 101 corridor rules Maine reads). A wall type's rating is the architect's statement of its assembly, so it is stated, never measured; in Revit the room mark Gordium: Corridor rating minutes, in minutes | the corridor's rating isn't stated: every rule reading it needs review |
| `boundary_ratings` | a room a door marked `exit_enclosure` or `exit_passageway` touches, no taller than its story, with a story holding rooms above it (a room reaching past the next level, or of no height given, has its walls on the stories above unread; on the top story a roof isn't told from a ceiling's level: not sent) | one entry per piece of the room's boundary, in order: the Fire Rating of the wall bounding it there, as typed on the wall type (in Revit, the wall type's own Fire Rating parameter: a value the architect typed counts as stated), or null where the piece isn't a wall of this model with one reaching the next level (a room separation line, a curtain wall, a wall in a linked model, nothing, a blank Fire Rating, a wall stopping below the floor above: a knee wall, a wall to the ceiling only; a wall whose profile is edited, its top not known along its length). At least one entry per side of the room's `floor` outline, or none is read. Read as durations by `model_measurement/fire_rating.py` (20 min, 1 hr, 1-1/2 hr; a number with no unit, a label letter or words are not durations); where the room is itself an exit (`space_is_exit`), its enclosure's rating (`space_enclosure_rating_hours`) is the least of them, measured only where every entry reads (BCNYS 1023.2, 707.3.2, 713.4) | the enclosure's rating isn't stated: every rule reading it needs review |
| `boundary_walls_complete` | never sent yet | the Revit add-in works out whether every piece of an exit enclosure room's boundary is a full-height wall with the floor above drawn over it all (`RouteReader.Enclosing`, PR E), but keeps it as its own evidence only (`room_boundaries` in the read's log): review kept finding shapes the proof missed, so the walls rule (1023.2, 1024.3) never passes on it | (not sent) |
| `walls_smoke_partitions` | a room whose `use` is `corridor` | true or false: the corridor's walls form smoke partitions (NFPA 101 2012 8.4), as the architect states it (in Revit, the room mark Gordium: Smoke partition walls) | the same, for the rules reading it |
| `holes` | a room | the outline of each column or chase inside it (`[]` for none) | the room isn't read: its story's routes need review |
| `area_outline` | a room | the room's outline at its finished wall faces, its outer loop (plan points, at least 3, not crossing itself), for its floor area alone: `space_floor_area`, the area its occupant load is worked out from (BCNYS 1004.5), measured whether or not its story's routes are. The Revit reader sends it wherever Revit gives the room a boundary of straight segments, each loop simple and every other loop (a column, a chase) within the outer one, even where it leaves `floor` out (something stands in the room without bounding it, a linked model reaches over it). The area is the outline's: a column or a wall standing in it isn't taken off, so it never counts less floor than the room has. Read only for `space_floor_area` (`routes._floor_area`), and only where `floor` isn't given; never for routes or a minimum floor area (a habitable or sleeping room's, which read `floor` alone) | where `floor` isn't given either, the room's floor area isn't measured: its occupant load, and its story's, aren't worked out |
| `floor_unconfirmed` | a room | the outlines of the parts of its floor no slab top was found under (an opening in the floor, a floor not read; the whole outline where the slab under it can't be read); `[]` when the slab covers it all. Never walked as floor: any of it left where a route may walk (less its holes and obstructions, slivers under 1/16 in dropped, and a piece lying wholly within 1 in of the room's own boundary: a slab's edge short of the wall's finish face) leaves the room out of its story's routes, every route figure of the story needing review (any part of it may be floor and the rest an opening, so no route over it is ever worked out); the story's other rooms are traced without it, shown with no verdict ([decision](../decisions/2026-12-02_rooms_left_out_of_routes.md)) | the room isn't read: its story's routes need review |
| `floor_slope` | a room | its floor's slope, rise over run (a slab top sloped 1:20 or less, a walking surface; steeper is a ramp, BCNYS 1012.1, and the room's whole floor is then `floor_unconfirmed`); left out where level. The route code measures in plan, so every length on its story is lengthened by √(1 + s²) ([decision](../decisions/2026-12-02_what_is_under_a_rooms_floor.md)) | level |
| `floor_area_not_read` | a room marked `sleeping: true` sent with a `floor` | why its floor area isn't the area of its `floor` outline, in the host's words: a column or chase inside it (`holes`), or something standing on its floor that isn't furniture or casework (a column, a wardrobe drawn as a generic model, a shower seat drawn as a Floor). Casework or a piece sent `fixed` among the room's `obstructions` (a built-in wardrobe drawn as casework) leaves the floor area unread too, without this field: whether a built-in's footprint is floor area is an open question (questions_for_architects.md 4.16). The floor is sent so the room's routes are walked round it, as any room's are; its floor area (`sleeping_room_floor_area`, R312.1) isn't measured, with these words (any value counts: given with no words, it is said the model doesn't say why) (GOD-14 C) | the floor area is the outline's |
| `floor_not_read` | a room sent with no `floor` | why its floor outline isn't sent, in the host's words (for example: something people may stand on stands inside it above its floor; its boundary has a curved segment; it isn't a simple outline; something stands inside it without bounding it; a linked model reaches over it); the room's routes stop says it | the stop says the model gives no floor outline and doesn't say why |
| `level_change_reading` | a room whose floor has a change in level of 1/4 in or less | where, in the reader's words: a slab standing in it at most 1/4 in above its floor (a floor or foundation slab), or slab tops under it at most 1/4 in apart (each top's own 1/16 in counted in), one of them its floor's. Walked as one floor: ICC A117.1 303.2 lets a change in level of 1/4 in or less be vertical (BCNYS 1003.5 is read with it; the quotes, why and what was searched: [decisions/2026-12-06_quarter_inch_change_in_level.md](../decisions/2026-12-06_quarter_inch_change_in_level.md)). Gordium's reading, never a plain pass: every figure measured on its story (its own, each space's, corridor's and door's there; the floor area and what the architect states aside) says it, to confirm (a pass on it needs review until it is confirmed), and BCNYS 1003.5's row says where. The room's one floor elevation isn't confirmed (`floor_elevation` left out), so no ceiling height or sill height is measured from it. More than 1/4 in is a step: the floor isn't walked (a seam between sloped slab tops up to 1/8 in is drawing noise, no change in level) | no change in level is walked |
| `high_top_reading` | a room with a thing standing in it, walked round, whose flat top is higher than 4 ft | what, in the reader's words: a thing of an open-ended category (a generic model, a column, an electrical fixture...) with a flat top higher than 4 ft over the room's floor, 24 in or more across both ways with nothing of it over it, and more than 24 in below the story over the room (the next level whose rooms stand over all of it, with a floor or roof at it over the whole room: never a helper level, nor a room drawn over an open-to-below void) (RT-28: a loft drawn as one solid box, reached by a stair). Its top is never walked as floor, so the story's most remote point may lie on it unmeasured (BCNYS 1017.3, 1006.2.1). Gordium's reading, never a plain pass: every figure measured on its story (the floor area and what the architect states aside) says it, to confirm (a pass on it needs review until it is confirmed). It is no change in level: BCNYS 1003.5's row doesn't list it | no such top is walked round |
| `floor_unconfirmed_why` | a room | why some of its floor isn't walked (`floor_unconfirmed` not empty), in the reader's words: no floor slab drawn, a step between slab tops, a ramp, part of it on no slab; shown on the room's card | the route code's own words (part of its floor on no slab) |
| `obstructions: [{outline, kind, fixed}]` | a room | the plan footprint of each piece of casework, furniture, equipment or fixture (`kind`: `casework`, `furniture`, `equipment`, `fixture`; `fixed` true or false), and of anything else standing on its floor that no one stands on or under (a wall, a stair, shelving, a column: a fixed `fixture`); every one counts (`[]` for none) | the room isn't read: it is left out of its story's routes, every story figure needing review, the other rooms traced without it ([decision](../decisions/2026-12-02_rooms_left_out_of_routes.md)) |
| `obstructions: [{outline, kind, fixed, name, hung, holes}]` | a room | a piece of something standing off the floor (its lowest more than 1 in up) over open floor (floor with nothing reaching the floor under it: a wall-hung lavatory, a countertop past its base cabinets): `hung` the element's id, every piece of one element sharing it, `name` the element's, `holes` (optional) outlines inside it that aren't part of it (where what reaches the floor stands under it). The add-in sends one piece per region of an element, never one per triangle (GOD-14's live eval: a bench sent as 100,449 pieces). A thing on a wall standing out of it 4 in or less (a switch, an outlet, a panel) is sent solid, as a plain obstruction, never `hung`, so it narrows the measured width by its full depth. This is Gordium's cautious reading: BCNYS 1005.7.3 brings in 1003.3, whose 1003.3.4 says "Protruding objects shall not reduce the minimum clear width of accessible routes"; 1005.7.2's 1 1/2 in allowance for trim isn't applied, because what is trim isn't read, so a width can only come out short, never pass wrongly. Nothing walks under it that a route needs. The route code joins an element's pieces into one (gaps under 1/16 in closed), walks round it, and measures the room again with it taken as floor, as a piece drawn in plan alone (the greater figure kept): a person may stand under it but not walk through it (GOD-14) | as `outline`'s |
| `obstructions: [{plan_lines, fills, name, family, kind, fixed}]` | a room | in place of `outline`, a casework, furniture, equipment or fixture drawn in plan alone (no 3D geometry): its plan drawing as a plan view gives it, each line `{points, style, solid}` (its subcategory's name, whether its line pattern is solid), each filled or masking region as its loops, and its family's name. The route code works its outline out from its solid lines, never its name; a swing or clearance style never closes it (outside it, left out); a dashed, hidden or overhead line reaching past the outline refuses; inside a piece either counts as a line inside it; fills are no evidence of material; nothing closed, a line closed into no face, a pattern not read, a fill reaching outside the lines, or a piece 24 in or more across with a line or fill inside it (it may be floor) leaves the room out ([decision](../decisions/2026-12-02_plan_symbol_outlines.md)) | the room isn't read: it is left out of its story's routes |
| `plan: {centre, along, clear_width, wall_thickness}` | a door | its clear opening's centre in the middle of the wall, a direction along the wall, the clear width, the wall's thickness | the door isn't read: its story's routes need review |
| `sides: [a, b]` | a door | what it joins: two room ids, or a room id and `outside` | the same |
| `sill_elevation` | a door | the elevation of the door's bottom (in Revit, its level's elevation and its Sill Height): which story a door to the outside leaves from, for the building's level facts (`story_place.building`): a door out whose bottom isn't at the lowest level's floor (a split entry between two stories) leaves nothing below the level of exit discharge unmeasured | the door's own routes are read as before; only the building's level facts aren't measured where a door to the outside gives none |
| `exit_kind` | a door | which exit it is, in IBC 1016.1's own list: `exterior_at_discharge`, `exit_enclosure`, `exit_passageway`, `horizontal_exit`, `exterior_stair_or_ramp` | not an exit (exits are marked, never guessed) |
| `exit_id` | a door with `exit_kind` | which exit it enters: every door into one stair enclosure carries the same id | the door isn't read (an `exit_id` with no `exit_kind` isn't read either) |
| `stated_clear` | a door (as in the doors table above) | for the 2025 Building Code's door rules (BCNYS 1010.1.1, `model_measurement/routes/doors.py`) the door's ONLY source of its clear width and height: never its size, its leaf or a plan width alone. Every other figure given for a size (the plan's `clear_width`; the drawn door's stops, hinge pin and leaf, or its threshold and head stop) must agree with it within 1/16 in, the smallest counting where they agree; where one disagrees or the drawing can't be measured, that size isn't measured (the house reading instead takes the smaller of drawn and stated) | the door's clear width and height aren't measured: the Building Code's door size rules need review for it |
| `operation` | a door (as in the doors table above) | for the Building Code's door rules (section group 6b): `side_hinged` is a swinging door (BCNYS 1010.1.2's side-hinged, pivoted or balanced kinds); `sliding`, `folding` and `pocket` aren't; `other` may be a pivoted or balanced door or not | the door's kind isn't known: 1010.1.2's flag and 1010.1.2.1's swing need review for it |
| `swings_into` | a door | which of its two sides (a room id, or `outside`) its leaf swings into, as the architect states it (in Revit, read from the swing its plan symbol draws, never from its facing or hand: not sent where that drawing doesn't settle it). Against the side egress travel goes into through it, as the routes find it (known only where travel crosses the door one way alone: into an exit stair or passageway where it can't be the exit's discharge, its room having its own door marked an exterior exit door at discharge on the story, or the story none to outside; outside through an exterior exit door at discharge only (any door to outside not marked an exterior exit door at discharge, a stair's own included, not known: it may be a patio's, a walkway's or a balcony's way in), not known through any other exit door to outside (a stair's door onto a roof); else away from the one room it is an exit access door of, where that room is stated end-only (a horizontal exit: not known)), it says whether the door swings in the direction of egress travel (BCNYS 1010.1.2.1) | not measured: the swing rule needs review wherever the door may serve 50 or more or a Group H occupancy |
| `leaves` | a door | how many leaves its opening has: `1`, or `2` for a pair with no mullion between them (BCNYS 1010.1.1 asks one leaf of such a pair for the 32 in clear); a pair with a mullion is two openings, each needing the 32 in: `1` only where its stated clear width is the narrower leaf's own opening, else `2`, as the architect states it (in Revit, the door type's Gordium: Leaves) | not measured: the Building Code's door width rule needs review at 32 in or more (a pair isn't ruled out); under 32 in it fails as for any door (one leaf is never wider than the opening) |
| `fire_rating` | a door | its fire protection rating as typed on its type (in Revit, the door type's own Fire Rating parameter), read as a duration (`model_measurement/fire_rating.py`): the door's `moe_door_fire_rating_hours`, for Table 716.1(2) where it is in an exit enclosure (`moe_door_in_exit_enclosure`), or opens onto a rated corridor (`moe_door_corridor_rating_hours`, its own wall rated 1 hour or less: `wall_fire_rating`). A blank one is left out | not stated: the rules reading it need review (a text that isn't a duration, the same, and said) |
| `wall_fire_rating` | a door | the Fire Rating of the wall it is in, as typed on that wall's type (in Revit, the host wall type's own Fire Rating; never a curtain wall's, never a wall not in this model): `moe_door_wall_rating_hours`. A blank one is left out | not stated: Table 716.1(2)'s corridor door rule needs review for the door |
| `hardware` | a door | what latches or locks it, as the architect states it (in Revit, the door's own Gordium: Hardware: no door family or type parameter says it), for the Building Code's panic hardware rule (BCNYS 1010.2.8, section group 6e): `panic` (its only latch or lock is panic hardware or fire exit hardware), `panic_electric` (panic or fire exit hardware and an electric lock it releases: 1010.2.8 exception 2 allows it only in Groups A and E, per 1010.2.10, never in Group H), `latch` (any other latch or lock) or `none` (no latch or lock) | not measured: 1010.2.8 needs review for a swinging door in a building that may be Group H, or Group A or E unless the door's load is stated under 50 (two or more groups, or none stated, included); a door stated under 50 in Group A or E complies whatever its hardware, and in a building of one other group 1010.2.8 doesn't apply (not a pass: it doesn't reach that group) |
| `features_drawn: {elevator: [names], shaft: [names]}` | the description | what the model draws of a where-provided feature no mark states (in Revit, sent since GOD-11's checklist-from-model PR, from the Setup checklist's own read, `ChecklistFromModel.FeaturesDrawn`, each name "Name (Category)": `elevator`, its Vertical Circulation elements and the Specialty Equipment, Generic Models and Mechanical Equipment named an elevator, lift, escalator or moving walk; `shaft`, its Shaft Openings and floor openings whose outline was read, holes in a floor's sketched outline and dumbwaiters, but none a stair stands in (it may be an interior exit stair's enclosure, which isn't one); in this model and its loaded links, in the design checked (a linked model's, by its link instance's phase and design option in this model); what couldn't be read is not sent, and the key is left out when nothing was read): a name listed shows the building has one, so `building.elevators` or `building.shafts_or_floor_openings` stated false isn't read (its rows need review saying what is drawn) and left out is read as true; a value that isn't a list of names may show one, so a stated false isn't read either ([where-provided features](../decisions/2026-12-01_where_provided_features.md)) | nothing is drawn of them, or not read: never "none" (a model may hold only some floors) |
| `passages: [{rooms: [a, b], line}]` | the description | two rooms joined with no wall or door between them (a room separation line), the line where they meet (`[]` for none) | no story's routes are measured |
| `story_outlines: [{level, outer, inner}]` | the description | `outer`: the exterior face of the story's exterior walls, all round (their outermost face, any veneer or cladding included: never a centreline, a core face or an inside face); `inner`: their inside face. The diagonal (BCNYS 1007.1.1's remoteness) is measured on `outer`, so it must hold every room and exit door, `inner` must hold every room, and `outer` must be at least 3.5 in beyond each wall side of `inner` (a side over 3 ft long) (`straight.held`) | the diagonal and the story's area aren't measured (an outline that fails those checks: the diagonal isn't measured, so the remoteness rule needs review) |
| `story_outlines_not_read: [{level, why}]` | the description | sent only for a level whose outline isn't in `story_outlines`: why the host sends none, in its words (Revit's add-in: "Revit's outline of the building is 2 separate pieces, not one outline", a curved side, a side not bounded by a wall, a courtyard). The story's outline stop says these words, and so does the ground's reason where spot grades are given ("Level 1's outline isn't read (...), so which spot grades are at the building's walls isn't known": `routes/story_place.py`, GOD-266). An entry that isn't a level id and non-empty words is passed over; one for a level that has an outline is not read | the story's outline stop and the ground's reason say no outline is given for it |
| `outline` | an unknown space | where it is | (an unknown space on a story makes its routes need review either way) |

Which rooms a route may cross (decision 1a): a **corridor**, or a room marked `pass_through: true`, either one with
`lockable: false` and `pass_through` given. Every other room is **end-only**: kitchens, accessory storage, toilets,
closets, workrooms, sleeping rooms, a room that can be locked, and a room whose `use`, `lockable` or `pass_through`
isn't given. `pass_through: true` on an end-only use, a sleeping room or a room with `lockable: true` is refused:
the room isn't read and its story's routes need review. A closet, accessory storage or toilet whose every opening is
a door into one end-only room with its `use` given and `lockable: false` is taken as part of that room (Gordium's
reading, shown with the figures it reaches, which never pass until it is confirmed: route note decision 1a and
open question 11): its route leaves through
that room, never across another end-only room.

A door's centre sits in the middle of its wall, so each of its rooms is found by geometry: that room's face of the
opening (half the wall's thickness from the centre) is on the room's outline, within 1/16 in. A door under 24 in
clear needs review (its centre is inside its jambs' 12-in rings), as does an exit to an exterior stair or ramp
(travel along it isn't measured yet). A story also needs review while it has an unknown space, a room with no
`floor`, a room or door that isn't read, a door onto a room that isn't read, two rooms that overlap, or no door
marked as an exit.

## The building block (which New York code governs)

An optional `building` mapping: the architect's statements about the whole building that decide which New York code
its egress is checked against and that the Building Code's rules read (`design_checker/code_scope.py`;
[docs/decisions/2026-11-22_which_ny_code.md](../decisions/2026-11-22_which_ny_code.md)). Each key only when stated
(the Revit add-in sends one only from a mark that is set, `BuildingFacts`); a key left out is not stated, and where
the decision needs it the check says which to state. A value of the wrong kind is said, never used.

```yaml
building:
  follows_building_code: true          # RCNYS R101.2's exception: the Building Code applied to a house it covers
  stories_above_grade_plane: 2         # RCNYS R202 STORY ABOVE GRADE PLANE, a whole number 0 or more
  separate_means_of_egress: true       # each dwelling unit has its own (R101.2 item 2)
  townhouse_units: true                # every unit is an R202 TOWNHOUSE UNIT
  care_facility: false                 # people outside the household receive care here (BCNYS 308.2.4, 310.4.1)
                                       # false, the building not Group I-4, sets aside 308.5 to 308.5.4's
                                       # classification flags; for those flags, true whatever is stated where a
                                       # room states a function or use of care (day_care, inpatient_treatment,
                                       # outpatient, institutional_sleeping), the groups include I-1, I-2 or R-4,
                                       # or the lot's use is a day care, nursing home or hospital one
                                       # (which code governs: true too where a room states care,
                                       # so never the Residential Code beside one)
  occupancy_groups: [R-2]              # BCNYS Chapter 3 groups (A-1 ... U)
  sprinkler_system: none               # none, nfpa_13 (903.3.1.1), nfpa_13r (903.3.1.2), nfpa_13d (903.3.1.3)
  egress_balcony_increase_taken: false # BCNYS 1017.2.1 (a fact the Building Code's flags read)
  building_has_atrium: false
  assembly_fixed_seating: false        # rooms used for assembly with fixed seating (BCNYS Table 1006.2.1 note c);
                                       # true whatever is stated where a room states assembly_fixed_seats
  r2_sleeping_units: false             # every Group R-2 unit a sleeping unit (true) or a dwelling unit (false); left out
                                       # for a building of both (Table 1006.3.4(1) note b: neither table fits every story)
  emergency_escape_openings_1031: true # emergency escape and rescue openings per BCNYS 1031 (Table 1006.3.4 note a)
  special_egress_spaces: false         # a space the BCNYS gives its own exits or travel limit: a covered or open
                                       # mall (402.8), a Group I-2 care suite (407.4.4), a special amusement area
                                       # (411), an aircraft manufacturing facility (412.6), a boiler, incinerator or
                                       # furnace room (1006.2.2.1), a refrigeration machinery room (1006.2.2.2), a
                                       # refrigerated room (1006.2.2.3), an electrical room (1006.2.2.4), a vehicular
                                       # ramp (1006.2.2.5), a temporary structure (3103.4), a pedestrian walkway (3104.9)
                                       # Also true where any room states mall, whatever is stated
  merchandise_pads: false              # Group M merchandise pads (BCNYS 1018.4: their own common path)
  occupant_load_increased: false       # the design takes BCNYS 1004.5.1's increased occupant load (up to one per
                                       # 7 sq ft); not stated, the occupant loads' upper reading is at least that
  mezzanines: false                    # the building has a mezzanine (BCNYS 505.2: an intermediate level within a
                                       # story); its occupants add to a room on an adjacent level (1004.2.2)
  loads_not_by_area: false             # any area's occupant load Table 1004.5 counts by something other than its
                                       # floor area, in any use or group: fixed seats or benches (1004.6), bowling
                                       # lanes, a concentrated business use (1004.8), a mall (402.8.2); only where
                                       # this, mezzanines and occupied_outdoor_areas are all false is a story's
                                       # floor area / 5 the most its spaces hold (design_checker/occupant_load.py)
  other_level_egress_into_corridors: false  # another level's occupants reach a corridor: an unenclosed exit access
                                       # stairway or ramp (BCNYS 1019), a mezzanine (1004.2.2), stairs converging
                                       # (1005.6) or an exit stair discharging into one; only where false is a
                                       # corridor's occupant load bounded by its story's (1004.2.3; Table 1020.3)
  ambulatory_care_facility: false      # the building is or holds an ambulatory care facility (BCNYS 202, 422):
                                       # Section 422's flags (false sets them aside), Table 1020.2's Group B
                                       # corridor rating (422.2's fire partition) and Table 1020.3's 72 in for
                                       # corridors serving stretcher traffic
  corridors_within_dwelling_units: false  # a corridor is inside a dwelling unit or sleeping unit (BCNYS 1020.2
                                       # exception 2: no rating there in Groups I-1 and R; Table 1020.3: 36 in)
  emergency_voice_alarm_system: false  # an emergency voice/alarm communication system per BCNYS 907.5.2.2 (with a
                                       # 903.3.1.1 or 903.3.1.2 sprinkler system: 1005.3's smaller capacity factors)
  high_rise_building: false            # a high-rise (BCNYS 202: an occupied floor or occupiable roof more than 75 ft
                                       # above the lowest level of fire department vehicle access) or more than 420 ft
                                       # in building height (403.2.2, 403.5.2): Section 403's flags and the story exit
                                       # rules' additional stairway (403.5.2)
  underground_building: false          # a floor level used for human occupancy more than 30 ft below the finished
                                       # floor of the lowest level of exit discharge (BCNYS 405.1): Section 405's flags
                                       # and each floor level's two exits (405.7.1)
  nfpa_13r_heights_within: true        # an NFPA 13R system's building within BCNYS 903.3.1.2 items 2 and 3 (Group
                                       # R-2's roof assembly under 45 ft, another Group R's highest floor 30 ft or
                                       # less, above the lowest level of fire department vehicle access; the lowest
                                       # floor 30 ft or less below it): with Group R alone and stories_above_grade_plane
                                       # four or fewer, true makes a stated nfpa_13r count as 903.3.1.2's, false makes
                                       # it not; left out, whether it counts isn't known (its rules need review)
  discharge_level_separated_below: true  # the level of exit discharge separated from the areas below by
                                       # construction of the interior exit stairway's fire-resistance rating (BCNYS
                                       # 1028.2 exceptions 1.2 and 2.1): with the model's other conditions, a stair
                                       # discharging through that level, or a vestibule on it, is an exit on the
                                       # stories above (routes/discharge_level.py); left out: such a stair isn't
                                       # traced, and the reason names this mark
  discharge_vestibule_fire_partition: true  # every vestibule a stair discharges through separated from the rest of
                                       # the level by a fire partition per 708 (1028.2 exception 2.3)
  existing_building_work: false        # work on an existing building (an alteration, a change of use, an addition),
                                       # which the 2025 Existing Building Code of New York State governs (19 NYCRR
                                       # Part 1227); false: a new building, the Building Code's answers stand; true:
                                       # every Building Code pass and fail needs review; left out: every pass needs
                                       # review, fails stand, one line asks (design_checker/existing_work.py)
  existing_building_method: work_area  # for work on an existing building, the method the applicant selects (EBCNYS
                                       # 301.3): prescriptive, work_area or performance; named on the guard's line
                                       # (under any method no Building Code pass or fail stands yet)
  alteration_level: level_2            # for work on an existing building, the alteration level the work is
                                       # classified (EBCNYS 602 to 604): level_1, level_2 or level_3; which of the
                                       # Existing Building Code's chapters' flags show; not read where the rooms marked
                                       # in_work_area contradict it (design_checker/existing_work.py)
  change_of_occupancy: false           # the work is or includes a change of occupancy (EBCNYS 202, 605). For a house
                                       # (RCNYS R202; Appendix BO's BO107: a one-family house made two-family, say),
                                       # stated existing: true, every room but an addition's has its ceiling checked
                                       # (BO107.2.3), and an existing escape opening's or stair's fail BO107.2.1 or
                                       # BO107.2.2 may spare needs review; left out, BO107.2.3's row needs review and
                                       # asks it (design_checker/existing_work.py)
  shared_exits_or_corridors: true      # the work area includes exits or corridors more than one tenant shares
                                       # (EBCNYS 804.1: Section 804 then holds for a Level 2 alteration)
  bed_and_breakfast: false             # the house is, or the work makes it, an RCNYS R202 bed and breakfast dwelling
                                       # (for a bed_and_breakfast_inn use it also settles the code: true, the
                                       # Residential Code as R101.2 item 4; false, the Building Code; design_checker/
                                       # code_scope.py)
                                       # (Appendix BO's BO108). False: the escape windows' passes Appendix BO's BO108.4
                                       # alone could make wrong stand (R319.1, R319.2.3), resting on it; true: they need
                                       # review; left out, for a house stated existing, they need review and ask it. A
                                       # classification, never "met as stated" (design_checker/existing_work.py)
  previous_occupancy_groups: [B]       # every group the building had before a change of occupancy (EBCNYS Table 1011.5)
  stages_or_platforms: false           # a stage, a platform or a technical production area (BCNYS 202): Section
                                       # 410.5's flags, and Table 1006.2.1's 125 ft rows (Groups R-2, R-3 and R-4)
                                       # held to 410.5.3.3's 100 ft common path. Also true where any room
                                       # states stage_platform, whatever is stated
  aircraft_related_occupancy: false    # an airport traffic control tower, an aircraft hangar (a residential one
                                       # too), an aircraft paint hangar, an aircraft manufacturing facility, a
                                       # heliport or a helistop (BCNYS Section 412): its flags, and Table
                                       # 1006.2.1's Group U row held to 412.4.2's two means of egress. Also
                                       # true where any room states aircraft_hangar, whatever is stated
  service_corridors: false             # a service corridor (BCNYS 202: a fully enclosed passage used for
                                       # transporting HPM and purposes other than required means of egress): in
                                       # Group H-5 or two or more groups, 415.11.3's flags and 1020.3's capacity
                                       # held to 415.11.3.4; in Group H-5, Table 1017.2's H-5 row, Table
                                       # 1006.3.4(2)'s one-exit stories, 1020.5's dead ends and Table 1020.3's width
                                       # held to 415.11.3.3 and 415.11.3.4
  construction_type: VB                # the type of construction as BCNYS 602 classifies it: IA, IB, IIA, IIB, IIIA,
                                       # IIIB, IV-A, IV-B, IV-C, IV-HT, VA or VB, as the drawings state it; never worked
                                       # out from the model; optional: left out, only the rules that read it need review
                                       # (Chapters 5 and 6, docs/decisions/2026-12-15_ny_building_chapters_5_6.md);
                                       # mixed: more than one type (503.1's portions separated by fire walls), every
                                       # rule that reads it a person's check
  unwalled_covered_areas: false        # some story has areas with no surrounding walls under the roof or floor above
                                       # (a canopy, a covered porch, balconies under the floor above), which BCNYS 202
                                       # AREA, BUILDING counts in a story's area: true or left out, a story within
                                       # Table 506.2's area needs review; false, the measured area is the story's (B3)
  special_height_area_provisions: false # the building uses an exception BCNYS Chapters 4 and 5 give beyond Tables 504.3,
                                       # 504.4 and 506.2 (503.1.1, 406.5.4.1 and 406.5.5's open garages, 402's malls,
                                       # 412.2.1.1's control towers, 426.1.1's grain elevators,
                                       # Table 506.2 note i's greenhouse and Appendix C's farm buildings,
                                       # 504.1's aircraft hangars, 507's unlimited areas, Section 510): true or left out, a building over the tables
                                       # needs review; false lets it fail (Chapters 5 and 6, B3)
  standpipe_system: class_iii          # the standpipe system by its NFPA 14 class (none: no standpipe anywhere;
                                       # class_i, class_ii, class_iii: that class throughout; part of the building or
                                       # two classes: left out): BCNYS 905.3.1's rule (Class III; Class I where
                                       # exception 1 or 2 allows it; none or Class II fails at four or more stories
                                       # above grade plane, but in two or more groups with a Group R one);
                                       # none sets aside 905.3.7's and 905.4.2's flags, none or class_ii 905.4's and
                                       # 905.4.1's (Class I hose connections) in Group R-3 or Group R-2 townhouses
                                       # only (905.3's exceptions); elsewhere they need review, as 905.3.1 may still
                                       # require a system
  smokeproof_enclosures: false         # every interior exit stairway and ramp a smokeproof enclosure per BCNYS
                                       # 909.20 and 1023.12 (true), or none (false); some but not all: left out.
                                       # true sets aside 1023.12's and 403.5.4's flags as met; false, with
                                       # underground_building, high_rise_building and aircraft_related_occupancy
                                       # false (no section requires one), sets aside 1023.12.1's and 1023.12.2's
                                       # (909.20's only where smoke_control_system is false too:
                                       # 909.6.3 holds every pressurized stairway to them)
  manual_fire_alarm_system: false      # a manual fire alarm system activating occupant notification per BCNYS
                                       # 907.5, throughout the building: true sets aside 907.2.1, 907.2.2, 907.2.4,
                                       # 907.2.7.1, 907.2.8.1, 907.2.9.1 and 907.2.10.1's flags (907.2.1's only
                                       # in a building stated as one group)
  assembly_spaces: false               # a room or space used for assembly purposes, whatever the building's group
                                       # (BCNYS 1030.1; 303.1.1 and 303.1.2 put small ones in Group B or the main
                                       # occupancy): Section 1030's checks show where true or not stated. Also true
                                       # where any room states a Table 1004.5 Assembly function (gaming_floor,
                                       # exhibit_gallery_museum, assembly_fixed_seats, assembly_concentrated,
                                       # assembly_standing, assembly_unconcentrated, bowling_center), whatever is
                                       # stated; a stated false is not read where a room states courtroom,
                                       # library_reading_room, exercise_room, rink_pool, pool_deck, stage_platform or
                                       # airport_waiting (each may be an assembly use). Never false from the rooms: a
                                       # description may hold only some floors
  # the where-provided features (docs/decisions/2026-12-01_where_provided_features.md): each true where the
  # building has it, false where it has none (only the rules whose law applies solely where it exists are set aside:
  # not applicable, resting on the statement, never a pass), left out where not stated. A false the description
  # contradicts isn't read, its rows saying what the description shows: a door's exit_kind exit_passageway,
  # horizontal_exit or exterior_stair_or_ramp; a door's hardware panic or panic_electric; a corridor's
  # walls_smoke_partitions true; features_drawn's elevator or shaft (each true too where it isn't stated)
  fire_rated_glazing: false            # a fire window, or any glass in a fire door, its sidelights or transom (716)
  special_fire_protectives: false      # a fire shutter or curtain, a rolling, sliding or oversized fire door (716)
  smoke_barriers: false                # 709
  smoke_partitions: false              # 710
  elevators: false                     # an elevator, escalator, moving walk or platform lift
  areas_of_refuge: false               # an area of refuge or an exterior area for assisted rescue (1009.6, 1009.7)
  shafts_or_floor_openings: false      # a shaft or another opening through a floor or roof, but the exit stair
                                       # and ramp enclosures (712.1.9, 713)
  exit_passageways: false              # 1024
  horizontal_exits: false              # 1026
  egress_balconies: false              # 1021
  exterior_exit_stairways: false       # 1027
  smoke_control_system: false          # a smoke control system, or a pressurized stair, ramp, vestibule or hoistway
  special_rooms_or_uses: false         # one checklist (Revit's Gordium: Special rooms or uses lists it)
  special_interior_finishes: false     # one checklist (Gordium: Special interior finishes)
  special_door_hardware: false         # one checklist (Gordium: Special door hardware)
  alternative_systems: false           # one checklist (Gordium: Alternative systems or exit signs)
  accessory_occupancies: false         # 508.2
  facts_not_sent: [dwelling_units]     # lot facts the host had a value for but couldn't send
```

`facts_not_sent` names lot facts whose value the host holds but couldn't send. An example is a count below its least (Gordium: Dwelling units 0), sent with the Revit add-in's Check now anyway. The code decision reads each one as stated but unread, so it needs review and names the fact. It never reads one as not stated. A fact the architect simply left blank is not listed: it is not stated.

## The walls' and floors' ratings (Table 601)

`fire_ratings` (optional; Chapters 5 and 6's B4, docs/decisions/2026-12-15_ny_building_chapters_5_6.md): what Table 601
asks of the building's elements, sent whole or not at all.

```yaml
fire_ratings:
  walls:                     # every wall of the model, by id
  - {id: w-1, fire_rating: "2 hr", curtain: false, exterior: true, bearing: true, on_outline: true, level: L1,
     type: "Exterior 8in CMU"}
  floors:                    # every floor, by id
  - {id: f-1, fire_rating: null, level: L1, faces: [[[[0, 0], [30, 0], [30, 27], [0, 27]]]], type: "Slab 6in"}
  roofs:                     # every roof, by id (optional: not read, no story's floors pass)
  - {id: r-1, level: ROOF}
  generic_or_mass: [g-1]     # Generic Models and Masses 6 ft tall or more, by id (optional: not read, no every-wall
                             # rating; a count is read as before)
```

- `fire_rating`: the element type's Fire Rating as the architect typed it, or null (blank). Read as a duration
  (model_measurement/fire_rating.py, the one reading every rating shares): "60 min", "1 HR", "1-1/2 hr"; anything else
  ("60", "B", "None") isn't read. A wall's is the one the doors' host walls read (the Revit add-in's `WallRatings`).
- `curtain`: a curtain wall, never one rated assembly (left out of Table 601's walls).
- `exterior`: the wall type's Function is Exterior (true), Interior (false), or anything else or not read (null: a
  foundation or retaining wall may be an exterior wall, so neither side's every-wall rating is measured).
- `bearing`: the wall's Structural Usage is Bearing, Shear or Combined (true), Non-bearing (false), or not read (null).
  The model rarely marks which walls bear, so a pass needs every wall the row reads rated at the column (see
  `on_outline` for which), and a fail a wall marked bearing read under it.
- `on_outline`: the wall bounds the building's outer outline on a level (true), stands on a level whose outline was read
  and doesn't (false), or its level's outline wasn't read (null): the outline Revit's rooms give (the description's
  `story_outlines`' source, the add-in's `GrossAreas`). Function is the architect's label on the type, never where the
  wall stands, so a wall is exterior only where `exterior` and `on_outline` agree; where any wall's disagree, or either
  is null, the exterior walls' every-wall rating isn't measured, and the interior walls' is every wall's, either side
  (no column of Table 601 asks an interior bearing wall more than an exterior one) (review round 2).
- `level`: the element's level (an `all_levels` id); a floor above the lowest story and at most the highest read under
  its column fails; a slab on the ground, or a roof drawn as a floor above the stories, never does. Every floor's rating
  is measured only where every level that may be a story but the lowest of them (each story in `levels`, and each
  `all_levels` level not marked `not_a_story`) has a floor on it (a story whose floor isn't drawn has no floor read,
  review rounds 2 and 3). A wall or floor demolished, or in a design option not checked, isn't sent.
- `faces` (floors): the floor's top faces in plan (shared coordinates, the description's units), each a list of loops:
  its outline and its openings (the largest loop is the outline, the others are taken out). Every floor's rating is
  measured only where, on each such level, the rated floors' faces joined and cut to the story's `story_outlines`
  `inner` outline cover at least 95% of it: a rated landing alone, a balcony outside the walls, or floors drawn into
  the walls or over one another never pass a story partly missing (the Stack B eval's P0, review round 1 of its
  fixes). A level with no inner outline, or more than one, or any floor with no faces (an add-in before them) leaves
  it unmeasured.
- `roofs`: a roof on a level below the top story may be part of a story's floor, so every floor's rating isn't measured
  while one stands, or while the roofs aren't sent.
- `generic_or_mass`: the Generic Models and Masses at least 6 ft tall in the design, by id (the row's card lists them;
  an add-in before them sent how many). One may be a bearing wall
  whose rating isn't read, so neither every-wall rating is measured while any stands, or while it isn't sent (the
  eval's probe: "bearing elements not drawn as walls").
- `type` (walls and floors): the type's name, for the row's words only: a row in review names up to 3 types to fix and
  lists the walls or floors as its objects (the Stack B eval's P2).

Sent whole or not at all: never where a closed workset or a linked model may hold walls or floors, or an in-place or
imported wall or floor stands (their ratings aren't read). Then `fire_ratings_not_read` says why (a list of words), and
every Table 601 row needs review, saying it (`element_ratings.not_read`, the row's words).

## What comes back

```yaml
format: gordium.interior_measured/1
units: {length: in, area: sf}
parts:
  sleeping_room: [{id, name, measures: {...}, not_measured: {measure: reason}, more: {...}}]
  emergency_escape_opening: [{id, name, within: <room id>, measures, not_measured, more}]
  stair: [...]
  egress_door: [{id, name, measures, not_measured, more, from: {measure: {used, drawn, stated, source, why}}}]
  guard: [...]            # not a part kind in rule_format/parts.yaml yet
problems: [...]           # why a kind wasn't read (a has_none claim not taken among them)
not_checked: [...]        # escape openings in rooms that aren't sleeping rooms
set_aside: [...]          # blank escape or exit marks the law makes moot, {kind, id, name, why} (interior/moot.py)
has_none: {kind: {source, reading, words, parts, openings, stairs}}   # every claim taken
has_none_unused: {part kind: why}   # each statement held back (has_none_held) or refused, with why: words only
```

A claim taken makes each of its part kinds `[]` in `parts`, and gives each escape opening (or stair) its measures, each such part naming in `stated` which claim gave which measure. The checker shows one item per claim, "Ramps: not applicable", with the source and every rule it set aside (a claim marked `reading`, needs review: "… not applicable if this reading is confirmed"); never a pass, and never hidden.

`parts` is exactly what `rule_format.parts.rows` and `design_checker.each_part.check_parts` read: a kind not read is `null`, so its rules need review. `measures` holds only the names `rule_format/parts.yaml` gives the part's kind; `more` holds other values worked out but not yet handed to the rules; a `parts.yaml` measure kept there is listed in `not_measured` as `in_more_not_rules`, and one not worked out at all as `not_measured_yet`.

Running one by hand: `python -m model_measurement.interior <description.yaml>`.
