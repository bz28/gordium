# Placing spot grades from Revit's Setup (2026-12-25)

**Purpose:** how an architect places Gordium's spot-grade markers in Revit, plain and finished, and why each choice was made the way it was.\
**For:** engineers changing the Ground row (`MoreFactsStep.cs`, `SpotGrades.cs`), the markers (`GradeMarkers.cs`, `RevitRead.Mark`) or the readers that must never take a marker for something drawn; Ben; reviewers of the GOD-218 pull requests.\
**Kept current by:** the engineer who changes how markers are placed, drawn or told apart, in that same PR.

The problem (Linear GOD-218, found in GOD-206's review): the City of Ithaca measures height from the finished ground (§325-3B GRADE PLANE: "the average of finished ground level on each side of the building at exterior walls"), and since #683 ground not stated as finished makes height and stories need review. The Revit reader reads the ground only from Gordium's spot-grade markers, plain (`Gordium: Ground from` = Spot grades, `grade_from: spot`) or finished (Finished spot grades, `finished_spots`). A marker is a DirectShape whose `ApplicationId` and `ApplicationDataId` Revit's UI can't set, so no architect could place one. Only the test builds could (`ModelBuild.cs`, `SceneDraw.cs`).

## Decisions

1. **Placed from the Ground row.** Under More facts, Lot and site, the Ground from row has a Place button. It places the set Ground from names (the choice not saved yet, else the one saved), and the row says how many of that set the project holds. With no set named, it asks for the choice first, so a set nothing reads is never placed. The other set's markers are said too, "not read" (the two are never mixed: `SiteReader.Grade` reads only the set named). No ribbon button: the approved ribbon is Project details, Check and Export (GOD-30).
2. **A click on the ground gives the point and its elevation.** Revit's pick (`PickObject`, a point on an element) is let through only on a Toposolid, an older topography surface or a floor (`SpotGrades.Ground`). Revit gives the point clicked, so the elevation is the ground's, and nothing is typed.
3. **One maker, so every marker is the same element.** `GradeMarkers.Place` makes the architect's markers, the test builds' and the scenes'. Each is a Generic Models DirectShape holding exactly one Point (`RevitRead.MarkerPoint` reads it) and the lines it is drawn with, because a point alone may not show in a view: a cross for a spot grade, a cross in a diamond for a finished one. Each is named for its set ("Gordium spot grade", "Gordium finished spot grade"). Lines only, never a solid. A marker changes set only by being placed again.
4. **A marker is never something drawn (the audit).** The interior readers' one gatherer of what stands near a room, a stair run or an opening (`RevitInterior.Collect`) leaves markers out, as do the tall Generic Models of Table 601 and the stair candidates (`GradeMarker`, since 2026-11-29). The outside reader reads a marker before anything else (`Read.Element`) and skips one inside a link (`ElementReader`). The marking list never lists one as a site object to mark.
5. **The builds draw the set their marks read.** A build's spot grade is finished only where its data says `"finished": true` (BuildData), and every eval's build draws the set its own Ground from reads (`test_eval_builds_place_the_ground_they_read.py`). The twelve-unit eval said Finished spot grades over plain markers, so live Revit read no ground at all. 106 Ithaca Rd's flat ground at 0 is the spreadsheet's finished ground, now drawn as finished markers.

## Ben's calls, defaults chosen (not merged until Ben has seen them)

- **Placed at once, each placing session one undo step** (a transaction group, assimilated). This is a proposed exception to decision 2 of the Setup flow (`2026-12-19_setup_flow.md`: nothing is saved until Save). The architect must see each marker while clicking, and markers are model elements, not facts held in a draft. Cancel on the form doesn't remove them; one Undo in Revit does.
- **No typed elevation in v1.** With nothing to click, the pane says to draw a Toposolid or a floor first. A typed elevation is easily given against the wrong base point (project base point, survey point, a level), and a wrong ground is a wrong height.
- **No "make markers from my Spot Elevations" in v1.** A follow-up: Revit's own spot elevation annotations on a site plan could be turned into markers, nothing typed.
- **No margin** on height measured from markers stated finished (as Rhino, spec A4).

## Left open

- The zoning and building-code readings want markers in different places: Ithaca zoning wants each within 2 ft of a wall, BCNYS 504.3 wants them around the building 6 ft out. Ithaca's spot reading also leaves out the grade plane's slope-away sentence. Linear GOD-235 (engineers): zoning stays off in Revit until it lands. The pick card's "within 2 ft of a wall" follows the zoning reader today and changes with GOD-235.
- To check live: a marker picked on a linked model's Toposolid (the pick takes the host's elements only today), and whether Copy, Mirror, Array and Group keep a marker's `ApplicationId` and `ApplicationDataId`.
