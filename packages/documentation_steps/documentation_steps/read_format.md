# Read format: `gordium_docs_read/1`

This is the JSON the add-in hands the checker. `apps/revit_documentation/src/RoomRead.cs` writes it and `stage1.py` reads it. It holds facts from the model; the add-in decides nothing.

The add-in sends one JSON object per line. `{"read": <this>}` asks for a check. `{"read": <this>, "action": {...}}` asks what a click should write.

Lengths are in feet and areas in square feet. Ids are Revit UniqueIds, except for empty areas. Mark text is trimmed, and blank text becomes null.

## Top level

| Field | Type | Meaning | Null or empty when |
|---|---|---|---|
| `format` | string | Always `gordium_docs_read/1`. The checker refuses anything else | Never |
| `project` | string | The document title. The checker does not use it | Never |
| `phase` | string | Name of the phase read | Null if no phase was found; rooms of every phase are then listed |
| `elsewhere` | array | Rooms with an area in other phases, counted by phase. Step 01 says them when no placed room was read; step 05 names them as not counted | `[]` if there are none, or `phase` is null |
| `levels` | array | The levels of the floor plans the architect ticked, lowest first | `[]` if there are none |
| `rooms` | array | The rooms on those levels, and rooms on no level, in the phase read, from the main model and one option of each design option set | `[]` if there are none |
| `unread_levels` | array | Names of the levels with rooms (in the phase read) whose plans weren't chosen. Asked for only by a read without `groups_elsewhere` | `[]` when every level with rooms was read; absent in an older read |
| `groups_elsewhere` | array | Floor by floor: each room on a level whose plan wasn't chosen, as `{level, elevation_ft, room, group, area_sf}` (level by name; `room` its name and number; `group` null when it has none; `area_sf` null for a room not enclosed, whose area is then unknown; a redundant room is left out). Step 03 counts these groups for the building (508.1), and each such level as another story above grade plane, however low it is (`elevation_ft` is not used): a level is a basement only by the tests of Section 202, ticked on its own card once its plan is ticked. While a room there has no approved group, or a level in `unread_levels` has no entry here (an older read left such rooms out), no story passes step 03 | `[]` when none; absent in an older read |
| `empty_areas` | array | Enclosed areas with no room, on those levels. `[]` means none were found | Null if they could not be read: no phase, a read-only document, a transaction already open, or Revit refused a level. The checker then asks for another check |
| `building` | object | Marks on Project Information | `{}` if the project has no Project Information |
| `occupant_schedule` | object | The project's occupant load schedule (step 05). See below | Null when the project has none: step 05 then offers to make one. Absent in an older read: step 05 then offers nothing |
| `connect` | object | Step 07: the doors of those levels, the places two rooms meet with no door, and each room's point and answers (below) | Absent in a read from before Step 07: no room is then said to connect |

## `elsewhere[]`

Every room with an area in another phase is counted, on every level of the model, whether or not its plan is ticked or offered for ticking. A level listed in `levels` that has no room in the phase read is named and asked about (`mixed_use.other_phase_levels`, `mixed_use.other_phase_open`).

| Field | Type | Meaning | Null when |
|---|---|---|---|
| `phase` | string | Phase name | The phase cannot be found |
| `rooms` | integer | How many rooms with an area it has | Never |
| `levels` | array | The same rooms by level, lowest first: `[{"level": name, "rooms": n}]` | Absent in an older read: step 03 then asks for another check |

## `levels[]`

| Field | Type | Meaning | Null when |
|---|---|---|---|
| `id` | string | Level id | Never |
| `name` | string | Level name | Never |
| `elevation_ft` | number | Elevation. The checker uses the order of the list, not this number | Never |
| `floor_sf` | number | The story's building area as 202 defines it, "the area included within surrounding exterior walls": the footprint seen from above of every wall standing 4 ft above the level (length times thickness, as in plan; a curtain wall as 6 in thick), merged, and the area inside the outermost edge of each merged piece that holds one of the level's rooms. Step 03 uses it unless it is less than the rooms or over 1.5 times them; then the area is asked | No wall, no room inside the walls, a room outside them, a wall Revit won't merge on the edge, or Revit couldn't merge them: the area is then asked |

## `rooms[]`

| Field | Type | Meaning and use | Null when |
|---|---|---|---|
| `id` | string | Room id | Never |
| `name` | string | Room name. The main source for the suggested use. A group at its end, as in `Deliveries (U)`, is compared with the code's answer | The parameter has no value. May also be `""` |
| `number` | string | Room number. Checked for blanks and repeats | Not set to null by the add-in. May be `""` |
| `level` | string | Level id | The room has no level |
| `state` | string | See below | Never |
| `area_sf` | number | Area. The checker uses it only if `state` is `placed` | The area is not above 0 |
| `function` | string | Gordium's function mark, a row of Table 1004.5. Read only. Narrows the suggested use | Blank or absent |
| `egress_use` | string | Gordium's egress use mark. Read only. Narrows the suggested use | Blank or absent |
| `occupancy` | string | Revit's own Occupancy field. Compared with the code's answer, and filled in on approval if blank or equal to `group` | Blank |
| `use` | string | `Gordium: Room use`: the **label** of a use in `rules\uses.yaml`, in any letter case. Unknown text counts as not confirmed | Not confirmed |
| `facts` | string | `Gordium: Group facts` on the room. See below | Nothing answered |
| `group` | string | `Gordium: Occupancy group`: a group in `rules\groups.yaml` or `none` (no group needed). Must match exactly. Unknown text counts as not approved | Not approved |
| `occupants` | object | Step 05: what the room's own fields say now, as text: `function`, `factor` and `load` (Gordium's own three room fields, which its schedule shows), `schedule` (the room's count as the project's occupant load schedule shows it: the parameter's value, or the formula's result), and `copies` (for a room in a Revit group with more than one copy: the group type's id and the room's name, so step 05 writes no count that differs between copies) | A key is null when the field is blank or absent; `schedule` is null when there is no schedule or its count can't be read for the room |

`state` is one of:

| Value | Meaning |
|---|---|
| `placed` | It has a location and an area above 0 |
| `not_placed` | It has no location |
| `redundant` | It has no area but has a boundary: the space already has another room |
| `not_enclosed` | It has no area and no boundary |

## `empty_areas[]`

| Field | Type | Meaning | Null when |
|---|---|---|---|
| `id` | string | `area:<level id>:<x>,<y>:<area>`, with x and y to 2 decimals and the area to 1. It changes if the space moves or changes size | Never |
| `level` | string | Level id | Never |
| `area_sf` | number | Area | Never |
| `at` | array `[x, y]` | A point inside the space, in feet | Revit gives no inside point, as with a sliver |
| `doors` | array of door ids | The doors that open into the space (Step 07: such a door has no Room beyond, yet doesn't lead outside). `[]` when none does | Absent when the add-in couldn't tell (or is older): every door of that level with no Room beyond is then held, never taken for the outside. A door into a space Step 01 was told is "Not a room" (`building.not_rooms`) is not held: it is asked as an exit |

The checker ignores an area under 0.5 sq ft that has no point. Areas under 10 sq ft are grouped by level. A space with no point cannot be marked "Not a room".

## `occupant_schedule`

A room schedule whose name has "occupan" in it (any letter case), or that shows Gordium's own count field whatever its name. The one Gordium made is taken first, then the first by name.

| Field | Type | Meaning | Null when |
|---|---|---|---|
| `name` | string | The schedule's name | Never |
| `ours` | boolean | True for the schedule Gordium made (its count column is Gordium's own room field). Step 05 keeps it exactly up to date, on a click | Never |
| `count` | string | `parameter`: the count column shows a room parameter that can be written. `formula`: it is a calculated column, never written. `unknown`: no count column was found, or one that can't be read | Never |
| `field` | string | The count column's heading | No count column |
| `fields` | array | The headings of every shown column that could be the count, `field` among them. With more than one, step 05 picks none: a person compares | Absent or one entry when only one could be |
| `others` | array | Names of other schedules that matched and aren't compared | `[]` or absent when none |

The checker writes a count into the architect's own parameter only when it is blank or lower than the count; a higher one, and text that isn't a whole number, are left as they are.

## `floors[]`

Step 06 alone asks for this (the pane reads it only on that step). Absent: every room of step 06 needs input. One entry per level of `levels`. All in feet, in the model's own coordinates.

| Field | Type | Meaning |
|---|---|---|
| `level` | string | Level id |
| `rooms[]` | array | For each placed room of the level: `id`; `loops` (its boundary at the walls' finish faces, each loop a list of `[x, y]` corners, the outer loop and any islands); `curved` (true when any side is not straight: not measured); `open` (the sides that are room separation lines, each `[[x, y], [x, y]]`: not measured) |
| `doors[]` | array | the doors of the floor's rooms, the same doors step 07 reads (a door is on the floor of the rooms it joins, whatever level hosts it): `id`; `name` (`Door <mark>`, or `A door`); `at` (`[x, y]`, the door's location point, or the middle of its box for a curtain-wall door; null if it has neither; Step 06 places the door on the nearest edge of each room it joins when that is within 3 ft, and refuses it beyond); `width_ft` (the door's width: the first of the door's own and its type's width parameters that has a value, null if none has); `wall_ft` (its wall's thickness; in a curtain wall, the door's own thickness; null if neither is stated); `rooms` (`[from, to]`: the ids of the rooms Revit says it opens from and to in the phase read, null where there is no listed room) |
| `fixed[]` | array | What stands fixed on the floor and is walked round (casework, specialty, mechanical and plumbing equipment, columns, generic models, electrical equipment, stairs, ramps, railings, floor and shaft openings, and walls that bound no room). An opening cut in a roof, ceiling or wall is left out (no hole in this floor). An entry whose outline doesn't read makes the whole floor need input: `id`, `name`, `walked` (true for a stair or ramp. It is always a whole obstacle; the word is used only to say why a room whose path must end at a door standing on it isn't measured. Absent in an older read), `outline` (a floor or shaft opening sketched in straight lines: its sketch; else the rectangle it fits in, four `[x, y]` corners). Loose furniture is not read |

The checker never trusts these: a room whose outline, door or surroundings it can't make sense of is "needs input", never passed.

## `building`

| Field | Type | Meaning | Null when |
|---|---|---|---|
| `groups` | string | Gordium's building occupancy groups, separated by commas. Read only. Helps suggest uses. Unknown groups are ignored | Blank or absent |
| `facts` | string | `Gordium: Group facts` on Project Information. See below | Nothing answered |
| `not_rooms` | string | `Gordium: Not rooms`. See below | Nothing marked |
| `mixed_use` | string | `Gordium: Mixed use`: each story's approach, main group and stated area, by level name, as `Level 1: approach=separated, main=A-2, story=1, area=3120; ...` (step 03; `story` is the level's number above grade plane. Beside `story=0` only, `basement=floor+6ft+12ft+half` keeps the tests of Section 202 the architect ticked for that floor: it is a basement only with all four, and until then it needs input and counts as a story. `Second Floor: rooms=none` is the answer for a level with rooms only in another phase: no occupied rooms on it in the finished building) | Nothing saved |
| `exit_limits` | string | `Gordium: Exit limits`: each room's point and ticks for step 06, by room id, as `<room id>: at=12.50 8.25, shape=240/62, un=1, ok=40.00 12.00, to=1f3a9c02; ...`. `at` is the architect's point (feet), kept only while the room's `shape` (area/perimeter, whole feet) is the same; `un=1` is the unoccupied mechanical room tick; `ok` is where the path stopped when "each way leads to a different exit" was ticked, with `to`, a short fingerprint of the two ways out it parted to; the tick holds only while the path still stops within 1 ft of it and parts to the same two. The entry `@ways: out=<door id> <door id>` holds the corridor doors with no room beyond that the architect has ticked as leading to an exit, each as `<door id>@<x>/<y>` (where it stood when ticked; moved more than 1 ft, it is asked again): no other such door is taken as a way out. A room's own door with no room beyond is asked the same way. A part that doesn't read is left out | Nothing set |
| `setup` | object | Gordium Setup's own marks on Project Information, read only: `construction_type` and `sprinkler_system` (text), `stories_above_grade` (integer). They answer step 03's building questions first | `{}`, or a key left out, when Setup has no value |
| `dwelling_units` | integer | Gordium's own dwelling unit count. Read only. If above 0, it answers the `dwelling_units` fact. If the two differ, the question is asked again | Absent, not set, or not an integer parameter |

## `connect`

Step 07 (Connect rooms) reads only this, the rooms' confirmed uses and their groups. `apps/revit_documentation/src/ConnectRead.cs` writes it and `connect_rooms.py` reads it. Every door is listed once, with the two spaces it joins.

| Field | Type | Meaning |
|---|---|---|
| `doors[]` | array | Each door of the ticked levels, in the phase read: `id`, `level` (level id), `at` (`[x, y]` in feet, the door's place on the plan), `sides` (two entries: the id of the room on each side, as Revit gives it, null where no room is), `mark` (the door's Mark, null if blank) and `connect` (the text of its `Gordium: Connect rooms` mark, null if blank) |
| `joins[]` | array | Each place two rooms meet at a room separation line with no wall between them: `id`, `level`, `at`, `sides` (two room ids). A shared line is not proof that no wall stands there: nothing crosses it until the architect says the two rooms are open to each other (kept in the mark of the room whose id sorts first) |
| `rooms[]` | array | For each placed room: `id`, `at` (`[x, y]`, the room's own point) and `connect` (the text of its `Gordium: Connect rooms` mark, null if blank) |

A door with a side that is not one of the read's placed rooms on its own level is followed nowhere. Points are used only to draw the routes and to number the doors; no length is measured.

The mark text is `key=value` pairs separated by semicolons, read strictly (an answer that isn't listed in `rules/connect_rooms.yaml`, or a key given twice differently, counts as unanswered):

```
exit=Yes; access=Public              on a Door: exit Yes/No, access Public / Staff only / Can be locked
lockable=No; pass_through=Yes; from=41,57; not_from=12; open:63=Yes; on=<this room's id>
                                     on a Room: lockable No/Yes, pass_through Yes/No; from: the ids of the rooms a
                                     "Yes" was given for (it counts for no other room); open:<room id> Yes/No: open
                                     to that room, with no wall, where the two share a room separation line;
                                     not_from: the rooms a "No" was given for; shared Yes/No (a corridor): every
                                     room that opens onto it shares it. Every mark ends with on=<the id of the
                                     door or room it was written on>, and a door's exit answer carries to=<the
                                     stair's id, or outside> and at=<x>/<y>, where the door stood (feet): a copy
                                     of the element, a door moved more than 1 ft, or a door that now leads
                                     elsewhere, is asked again. `wall_openings[]` (`id`, `level`): openings cut
                                     in walls with no door, counted and reported only
```

## Example

```json
{
  "format": "gordium_docs_read/1",
  "project": "Example",
  "phase": "New Construction",
  "elsewhere": [{"phase": "Existing", "rooms": 2, "levels": [{"level": "Level 1", "rooms": 2}]}],
  "levels": [{"id": "L1", "name": "Level 1", "elevation_ft": 0.0}],
  "rooms": [
    {
      "id": "R1", "name": "Office", "number": "101", "level": "L1",
      "state": "placed", "area_sf": 200.0,
      "function": null, "egress_use": null, "occupancy": null,
      "use": null, "facts": null, "group": null
    }
  ],
  "empty_areas": [
    {"id": "area:L1:12.50,8.00:42.0", "level": "L1", "area_sf": 42.0, "at": [12.5, 8.0]}
  ],
  "building": {
    "groups": null,
    "facts": "hazard_any=No",
    "not_rooms": "Level 1@12.50,8.00,42.0",
    "dwelling_units": null
  }
}
```

The ids are shortened. This office has no confirmed use yet, so the checker suggests one. The empty area is already marked as not a room, so it is not asked about.

## Text in the marks

### Facts

`key=value` pairs separated by semicolons:

```
accessory=Yes; seats=120
```

The keys, their answers and where each is kept are in `rules\facts.yaml`. `scope: room` facts are read only from a Room. `scope: building` facts are read only from Project Information. `stated.py` reads them strictly:

- A choice must match one of the listed answers exactly, including letter case.
- A number must be whole digits, and not below the fact's minimum.
- A group (`serves`) must be a group code, not `none`.
- A pair that breaks these rules is ignored.
- If one key has two different valid values, both are ignored.

An ignored fact counts as unanswered. The next answer saved on the same element rewrites the text in the order of `facts.yaml` and drops whatever was ignored.

The checker also sets aside some valid building counts that cannot be right, such as fewer dwelling units than the model has.

### Not rooms

`level name@x,y,area` entries separated by semicolons:

```
Level 1@12.50,8.00,42.0; Level 2@30.00,14.25,6.5
```

x and y are in feet with 2 decimals. The area is in square feet with 1 decimal. Entries that cannot be read are ignored.

A space matches an entry when all of these hold:

- The level name is the same.
- x and y are each within 1 foot.
- The area is within 5 percent of the saved area (or 0.05 sq ft, if the saved area is under 1).

Otherwise the space is asked about again, so renaming a level brings its spaces back. Ticking "Not a room" only adds entries. To remove one, undo the click or edit the parameter in Revit.

## Step 04: `fire`, and the `Gordium: Fire protection` mark

`fire` (FireRead.cs) is what stands between rooms, as plain facts. A rating is passed on exactly as typed in the
type's **Fire Rating** parameter; the checker reads it (`fire_protection.rating_minutes`). With no `fire` at all the
page says to check again and nothing passes.

```
"fire": {
  "walls":  [{"id", "kind": "wall" | "line" | "other", "type", "type_id", "rating", "openings": [what is set in the wall and isn't a door, by name; always there for a wall]}],
  "floors": [{"id", "kind": "floor", "type", "type_id", "rating"}],
  "doors":  [{"id", "wall", "type", "type_id", "rating", "rooms": [from, to]}],
  "pairs":  [{"a", "b", "between": [wall ids]}],
  "stacks": [{"below", "above", "floors": [floor ids]}],
  "wall_types": [{"id", "name", "rating", "used"}], "door_types": [the same],
  "problems": ["what couldn't be read"]
}
```

- `pairs`: two rooms with a wall or a room separation line between them (`line`: no wall; `other`: something that
  bounds a room and isn't a wall, its rating not read). Found along each room's boundary: the room standing just past
  the far side of what bounds it, on the same level, or on another level where the two share some height (a split level,
  a room two stories high). A wall with no room past it is in no pair. A room with no pair on its own floor is asked about.
- `stacks`: two rooms one above the other, on the next level up or down that has rooms, and the floors whose top lies
  between them at that place. A room on a level not ticked is named by its id all the same: the page then asks for its
  floor plan.
- `doors`: only doors in the walls of `pairs`; `rooms` are the rooms Revit says it opens from and to (either may be null).
- `problems`: anything here stops the page from being done.

The mark, on Project Information, holds what the architect answered in step 04, as `kind:key=value` separated by
semicolons:

```
incidental:<room id>=boiler; sprinklers:<room id>=Yes; garage:<room id>=No | Garage | Mechanical; unit:<room id>+<room id>=No; beside:<room id>=No
```

`incidental`: the room's row of Table 509.1 (a row id of `rules/separations.yaml`). `sprinklers`: whether that room has
sprinklers. `unit`: whether the wall or floor between two rooms is the edge of a dwelling or sleeping unit. `garage`:
whether the parking or utility room beside a home is a private or mechanical-access garage (Table 508.4 note c). `beside`:
whether another room shares a wall with a room none was found beside (No settles it; Yes is a person's check; the id of a room on its floor names the room that is there, and the wall between the two then gets a card with no wall read). A part
that isn't one of these, or a key answered two ways, is ignored and asked again.
