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
| `elsewhere` | array | Rooms with an area in other phases, counted by phase. Used only when no placed room was read | `[]` if there are none, or `phase` is null |
| `levels` | array | The levels of the floor plans the architect ticked, lowest first | `[]` if there are none |
| `rooms` | array | The rooms on those levels, and rooms on no level, in the phase read, from the main model and one option of each design option set | `[]` if there are none |
| `unread_levels` | array | Names of the levels with rooms (in the phase read) whose plans weren't chosen. Asked for only by a read without `groups_elsewhere` | `[]` when every level with rooms was read; absent in an older read |
| `groups_elsewhere` | array | Floor by floor: each room on a level whose plan wasn't chosen that has an occupancy group, as `{level, elevation_ft, group, area_sf}` (level by name; `area_sf` null for a room not enclosed, whose area is then unknown; a redundant room is left out). A level lower than the lowest ticked story is taken as a basement only when that story is given as story 1. Step 03 counts these groups for the building (508.1), and each such level as another story; rooms there with no group don't count | `[]` when none; absent in an older read |
| `empty_areas` | array | Enclosed areas with no room, on those levels. `[]` means none were found | Null if they could not be read: no phase, a read-only document, a transaction already open, or Revit refused a level. The checker then asks for another check |
| `building` | object | Marks on Project Information | `{}` if the project has no Project Information |

## `elsewhere[]`

| Field | Type | Meaning | Null when |
|---|---|---|---|
| `phase` | string | Phase name | The phase cannot be found |
| `rooms` | integer | How many rooms with an area it has | Never |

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

The checker ignores an area under 0.5 sq ft that has no point. Areas under 10 sq ft are grouped by level. A space with no point cannot be marked "Not a room".

## `floors[]`

Step 06 alone asks for this (the pane reads it only on that step). Absent: every room of step 06 needs input. One entry per level of `levels`. All in feet, in the model's own coordinates.

| Field | Type | Meaning |
|---|---|---|
| `level` | string | Level id |
| `rooms[]` | array | For each placed room of the level: `id`; `loops` (its boundary at the walls' finish faces, each loop a list of `[x, y]` corners, the outer loop and any islands); `curved` (true when any side is not straight: not measured); `open` (the sides that are room separation lines, each `[[x, y], [x, y]]`: not measured) |
| `doors[]` | array | `id`; `name` (`Door <mark>`, or `A door`); `at` (`[x, y]`, the door's location point); `width_ft` (the door's width as the model states it, null if it states none); `wall_ft` (its wall's thickness, null if not in a wall); `rooms` (`[from, to]`: the ids of the rooms Revit says it opens from and to in the phase read, null where there is no listed room) |
| `fixed[]` | array | What stands fixed on the floor and is walked round (casework, specialty, mechanical and plumbing equipment, columns, generic models, electrical equipment, stairs, ramps, railings, floor and shaft openings, and walls that bound no room). An entry whose outline doesn't read makes the whole floor need input: `id`, `name`, `outline` (the rectangle it fits in, four `[x, y]` corners). Loose furniture is not read |

The checker never trusts these: a room whose outline, door or surroundings it can't make sense of is "needs input", never passed.

## `building`

| Field | Type | Meaning | Null when |
|---|---|---|---|
| `groups` | string | Gordium's building occupancy groups, separated by commas. Read only. Helps suggest uses. Unknown groups are ignored | Blank or absent |
| `facts` | string | `Gordium: Group facts` on Project Information. See below | Nothing answered |
| `not_rooms` | string | `Gordium: Not rooms`. See below | Nothing marked |
| `mixed_use` | string | `Gordium: Mixed use`: each story's approach, main group and stated area, by level name, as `Level 1: approach=separated, main=A-2, story=1, area=3120; ...` (step 03; `story` is the level's number above grade plane) | Nothing saved |
| `exit_limits` | string | `Gordium: Exit limits`: each room's point and ticks for step 06, by room id, as `<room id>: at=12.50 8.25, shape=240/62, un=1, ok=40.00 12.00, to=1f3a9c02; ...`. `at` is the architect's point (feet), kept only while the room's `shape` (area/perimeter, whole feet) is the same; `un=1` is the unoccupied mechanical room tick; `ok` is where the path stopped when "each way leads to a different exit" was ticked, with `to`, a short fingerprint of the two ways out it parted to; the tick holds only while the path still stops within 1 ft of it and parts to the same two. The entry `@ways: out=<door id> <door id>` holds the corridor doors with no room beyond that the architect has ticked as leading to an exit: no other such door is taken as a way out. A part that doesn't read is left out | Nothing set |
| `setup` | object | Gordium Setup's own marks on Project Information, read only: `construction_type` and `sprinkler_system` (text), `stories_above_grade` (integer). They answer step 03's building questions first | `{}`, or a key left out, when Setup has no value |
| `dwelling_units` | integer | Gordium's own dwelling unit count. Read only. If above 0, it answers the `dwelling_units` fact. If the two differ, the question is asked again | Absent, not set, or not an integer parameter |

## Example

```json
{
  "format": "gordium_docs_read/1",
  "project": "Example",
  "phase": "New Construction",
  "elsewhere": [{"phase": "Existing", "rooms": 2}],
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
