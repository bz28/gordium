using System.Text.Json.Nodes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace GordiumDocs;

/// <summary>Step 04's part of the read (documentation_steps/read_format.md, `fire`): which rooms stand side by side and
/// what is between them (walls, room separation lines), which stand one above the other and the floors between, the doors
/// in those walls, and the model's wall and door types with the Fire Rating typed on each. Plain facts: nothing is decided
/// here, and a rating is passed on exactly as typed. What couldn't be read is said in `problems`, so nothing passes on it.</summary>
internal static class FireRead
{
    // ft past a wall's far face, to stand in the room on its other side: just past it, then past a second wall built
    // against it (a party wall drawn as two) or a narrow gap between them
    private static readonly double[] Beyond = [0.1, 0.5, 1.5, 3.0];
    private const double Unknown = 0.75;        // ft taken for the width of what bounds a room and isn't in this model (a linked model's wall)
    private const double Up = 1.0;              // ft above a level: a floor whose top is lower is that level's own

    /// <summary>`rooms`: those on the levels ticked. `standing`: every room of the phase read, on any level.</summary>
    internal static JsonObject Read(Document doc, List<Room> rooms, List<Room> standing, Phase? phase)
    {
        var problems = new JsonArray();
        var (walls, floors) = (new Dictionary<string, JsonObject>(), new Dictionary<string, JsonObject>());
        var (pairs, stacks, doors) = (new JsonArray(), new JsonArray(), new JsonArray());
        static bool Placed(Room r) => r.Location is LocationPoint && r.Area > 0 && r.Level is not null;
        var placed = rooms.Where(Placed).ToList();
        var (plan, slabs) = (new Dictionary<string, PlanRoom>(), new Slabs(doc, phase));
        void Try(string what, Action read)
        {
            try { read(); }
            catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException or ArgumentException or NullReferenceException)
            {
                Settings.Log(x.ToString());
                problems.Add($"{what} couldn't be read ({x.Message}): check again");
            }
        }
        foreach (var r in standing.Where(Placed))
            Try($"{r.Name}: its outline", () => plan[r.UniqueId] = Plan(r));
        Try("The floors between rooms", () => Stacks(doc, placed, standing.Where(Placed), plan, slabs, floors, stacks, problems));
        Try("The walls between rooms", () => Sides(doc, placed, plan, stacks, slabs, phase, walls, pairs, problems));
        Try("The doors", () => Doors(doc, phase, walls, doors));
        var (wallTypes, doorTypes) = (new JsonArray(), new JsonArray());
        Try("The wall and door types", () =>
        {
            var used = new FilteredElementCollector(doc).OfClass(typeof(Wall)).Cast<Wall>().Where(w => Standing(w, phase)).CountBy(w => w.GetTypeId()).ToDictionary();
            // basic walls only: a curtain or stacked wall type isn't one to swap a wall to from here (DocJob.Retype refuses it)
            foreach (var t in new FilteredElementCollector(doc).OfClass(typeof(WallType)).Cast<WallType>().Where(t => t.Kind == WallKind.Basic).OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase))
                wallTypes.Add(new JsonObject { ["id"] = t.UniqueId, ["name"] = t.Name, ["rating"] = Typed(t.get_Parameter(BuiltInParameter.FIRE_RATING)), ["used"] = used.GetValueOrDefault(t.Id) });
            var hung = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Doors).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>()
                .Where(d => Standing(d, phase)).CountBy(d => d.GetTypeId()).ToDictionary();
            foreach (var s in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Doors).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>()
                         .OrderBy(DoorName, StringComparer.CurrentCultureIgnoreCase))
                doorTypes.Add(new JsonObject { ["id"] = s.UniqueId, ["name"] = DoorName(s), ["rating"] = Typed(s.get_Parameter(BuiltInParameter.DOOR_FIRE_RATING)), ["used"] = hung.GetValueOrDefault(s.Id) });
        });
        return new JsonObject
        {
            ["walls"] = new JsonArray([.. walls.Values]), ["floors"] = new JsonArray([.. floors.Values]), ["doors"] = doors,
            ["pairs"] = pairs, ["stacks"] = stacks, ["wall_types"] = wallTypes, ["door_types"] = doorTypes, ["problems"] = problems,
        };
    }

    /// <summary>A text parameter exactly as typed; blank or not there: null.</summary>
    private static string? Typed(Parameter? p) => p is { StorageType: StorageType.String } && p.AsString() is { } s && s.Trim().Length > 0 ? s.Trim() : null;

    private static string DoorName(FamilySymbol s) => $"{s.FamilyName}: {s.Name}";

    /// <summary>In the main model (or its primary option), and standing in the phase read.</summary>
    private static bool Standing(Element e, Phase? phase) => (e.DesignOption is null || e.DesignOption.IsPrimary)
        && (phase is null ? e.DemolishedPhaseId == ElementId.InvalidElementId : e.GetPhaseStatus(phase.Id) is ElementOnPhaseStatus.Existing or ElementOnPhaseStatus.New);

    /// <summary>Surely not there in the phase read: demolished, or of another time. An insert with no phase of its own
    /// (a plain opening may have none) is kept, so its wall is never passed for want of it.</summary>
    private static bool Gone(Element e, Phase? phase) => e.DesignOption is { IsPrimary: false }
        || (phase is null ? e.DemolishedPhaseId != ElementId.InvalidElementId
            : e.GetPhaseStatus(phase.Id) is ElementOnPhaseStatus.Demolished or ElementOnPhaseStatus.Past or ElementOnPhaseStatus.Future or ElementOnPhaseStatus.Temporary);

    /// <summary>A room's outline and heights: its own level and offsets, never a place looked up in the model, which finds
    /// one room only where two overlap (a basement room left at Revit's default height reaches into the floor above).</summary>
    private static PlanRoom Plan(Room r)
    {
        var floor = r.Level.ProjectElevation + r.BaseOffset;
        return new(r.UniqueId, r.Level.UniqueId, floor, floor + r.UnboundedHeight,
                   [.. (r.GetBoundarySegments(new SpatialElementBoundaryOptions()) ?? []).Select(loop =>
                       (IReadOnlyList<(double, double)>)[.. loop.SelectMany(s => s.GetCurve().Tessellate().SkipLast(1)).Select(p => (p.X, p.Y))])]);
    }

    /// <summary>The floors standing in the phase read, and where the top of each lies on the plan.</summary>
    private sealed class Slabs(Document doc, Phase? phase)
    {
        private List<(Floor Floor, BoundingBoxXYZ Box)>? _found;        // looked up at the first question, inside its Try
        private List<(Floor Floor, BoundingBoxXYZ Box)> All => _found ??= [.. new FilteredElementCollector(doc).OfClass(typeof(Floor)).Cast<Floor>().Where(f => Standing(f, phase))
            .Select(f => (Floor: f, Box: f.get_BoundingBox(null))).Where(f => f.Box is not null)];
        private readonly Dictionary<ElementId, List<Face>> _tops = [];

        /// <summary>The floors at a place whose top is between two heights.</summary>
        internal IEnumerable<(Floor Floor, double Top)> At((double X, double Y) p, double low, double high)
        {
            foreach (var (slab, b) in All)
            {
                if (p.X < b.Min.X || p.X > b.Max.X || p.Y < b.Min.Y || p.Y > b.Max.Y || b.Max.Z < low || b.Max.Z > high)
                    continue;
                if (!_tops.TryGetValue(slab.Id, out var faces))
                    _tops[slab.Id] = faces = [.. HostObjectUtils.GetTopFaces(slab).Select(f => slab.GetGeometryObjectFromReference(f)).OfType<Face>()];
                if (faces.Any(f => f.Project(new XYZ(p.X, p.Y, b.Max.Z)) is { } hit && Math.Abs(hit.XYZPoint.X - p.X) < 0.01 && Math.Abs(hit.XYZPoint.Y - p.Y) < 0.01))
                    yield return (slab, b.Max.Z);
            }
        }
    }

    /// <summary>Every two rooms with a wall or a room separation line between them: along each stretch of each room's
    /// boundary, the room standing just past the far side of what bounds it (SideBySide).</summary>
    private static void Sides(Document doc, List<Room> rooms, Dictionary<string, PlanRoom> plan, JsonArray stacks, Slabs slabs, Phase? phase,
                              Dictionary<string, JsonObject> walls, JsonArray pairs, JsonArray problems)
    {
        var between = new Dictionary<(string, string), HashSet<string>>();
        var options = new SpatialElementBoundaryOptions();
        var all = plan.Values.ToList();
        var over = stacks.Select(s => ((string)s!["below"]!, (string)s["above"]!)).ToHashSet();
        bool Stacked(PlanRoom a, PlanRoom b) => over.Contains((a.Id, b.Id)) || over.Contains((b.Id, a.Id));
        double? Over((double X, double Y) p, double low) => slabs.At(p, low, double.MaxValue).Select(s => (double?)s.Top).Min();
        foreach (var r in rooms)
        {
            // a room Revit gives no outline for has no neighbours found: said, so nothing passes on it
            var loops = r.GetBoundarySegments(options);
            if (loops is null || loops.Count == 0 || !plan.TryGetValue(r.UniqueId, out var mine))
            {
                problems.Add($"{r.Name}: its outline couldn't be read, so the rooms beside it weren't found. Check the room is enclosed, then check again");
                continue;
            }
            foreach (var s in loops.SelectMany(loop => loop))
            {
                // a linked model's wall comes as the link itself: not a wall of this model, its rating isn't read
                var e = s.LinkElementId == ElementId.InvalidElementId ? doc.GetElement(s.ElementId) : null;
                var curve = s.GetCurve();
                if (curve is null || curve.Length < 0.05)
                    continue;
                // what bounds the room here and isn't in this model (a linked model's wall): a room past it is still a neighbour,
                // across something whose rating isn't read
                var id = e?.UniqueId ?? $"unread:{r.UniqueId}:{s.LinkElementId.Value}:{s.ElementId.Value}";
                var width = e is Wall wall ? wall.Width : e is null ? Unknown : 0;
                // a place every 2 ft or so along the stretch, and one just inside each end: a short length shared with a
                // room that mostly stands elsewhere is still met
                var n = Math.Clamp((int)Math.Ceiling(curve.Length / 2), 1, 40);
                var places = Enumerable.Range(0, n).Select(i => (i + 0.5) / n).ToList();
                if (curve.Length > 1)
                    places.AddRange([0.25 / curve.Length, 1 - 0.25 / curve.Length]);
                foreach (var t in places)
                {
                    var at = curve.ComputeDerivatives(t, true);
                    var along = new XYZ(at.BasisX.X, at.BasisX.Y, 0);
                    if (along.GetLength() < 1e-9)
                        continue;
                    var across = new XYZ(-along.Y, along.X, 0).Normalize();
                    (double X, double Y) Off(double by) => (at.Origin.X + across.X * by, at.Origin.Y + across.Y * by);
                    // away from this room; both ways where which side it is on doesn't show
                    var (left, right) = (mine.Holds(Off(0.05)), mine.Holds(Off(-0.05)));
                    foreach (var side in left == right ? new[] { 1.0, -1.0 } : [left ? -1.0 : 1.0])
                        foreach (var other in SideBySide.Of(mine, Off(-side * 0.25), Beyond.Select(far => Off(side * (width + far))), all, Over, Stacked))
                        {
                            var key = string.CompareOrdinal(r.UniqueId, other.Id) < 0 ? (r.UniqueId, other.Id) : (other.Id, r.UniqueId);
                            (between.TryGetValue(key, out var set) ? set : between[key] = []).Add(id);
                            if (!walls.ContainsKey(id))
                                walls[id] = e is null ? new JsonObject { ["id"] = id, ["kind"] = "other", ["type"] = "Not in this model" } : Between(doc, e, phase);
                        }
                }
            }
        }
        foreach (var ((a, b), set) in between.OrderBy(p => p.Key))
            pairs.Add(new JsonObject { ["a"] = a, ["b"] = b, ["between"] = new JsonArray([.. set.Order().Select(id => (JsonNode)id)]) });
    }

    /// <summary>What stands between two rooms: a wall with its type and the Fire Rating typed on the type; a room
    /// separation line ("line": no wall); anything else that bounds a room ("other": its rating isn't read).</summary>
    private static JsonObject Between(Document doc, Element e, Phase? phase)
    {
        if (e is Wall w && doc.GetElement(w.GetTypeId()) is WallType type)
        {
            // what is set in the wall and isn't a door: windows, sidelights, plain openings, a curtain wall let into it.
            // Each is an opening the code asks to be protected (707.6, 708.6), which Gordium doesn't read
            var openings = w.FindInserts(true, false, true, true).Select(doc.GetElement)
                .Where(i => i is not null && i.Category?.BuiltInCategory != BuiltInCategory.OST_Doors && !Gone(i, phase))
                .Select(i => i is Wall ? "a wall set into it" : string.IsNullOrWhiteSpace(i.Name) ? i.Category?.Name ?? "an opening" : $"{i.Category?.Name ?? "Opening"}: {i.Name}")
                // a wall whose outline was edited may have a hole or a notch cut in it, which isn't an insert
                .Concat(w.SketchId != ElementId.InvalidElementId ? ["an edited outline (Edit Profile)"] : [])
                .Distinct().Order().Select(n => (JsonNode)n!).ToArray();
            return new JsonObject { ["id"] = w.UniqueId, ["kind"] = "wall", ["type"] = type.Name, ["type_id"] = type.UniqueId, ["rating"] = Typed(type.get_Parameter(BuiltInParameter.FIRE_RATING)),
                                    ["openings"] = new JsonArray(openings) };
        }
        var line = e is ModelCurve && e.Category?.BuiltInCategory == BuiltInCategory.OST_RoomSeparationLines;
        return new JsonObject { ["id"] = e.UniqueId, ["kind"] = line ? "line" : "other", ["type"] = line ? null : e.Category?.Name };
    }

    /// <summary>Every two rooms one above the other, and the floors between them: from points spread over each room, the
    /// room standing at the same place on the next level up and the next level down that has rooms.</summary>
    private static void Stacks(Document doc, List<Room> rooms, IEnumerable<Room> standing, Dictionary<string, PlanRoom> plan, Slabs slabs,
                               Dictionary<string, JsonObject> floors, JsonArray stacks, JsonArray problems)
    {
        // every level with a room in the phase read, ticked or not: a room above on a floor not ticked is still above
        var levels = standing.Select(r => r.Level).GroupBy(l => l.Id).Select(g => g.First()).OrderBy(l => l.ProjectElevation).ToList();
        if (levels.Count < 2)
            return;
        var on = plan.Values.ToLookup(r => r.Level);
        var between = new Dictionary<(string Below, string Above), HashSet<string>>();
        foreach (var r in rooms)
        {
            var mine = levels.FindIndex(l => l.Id == r.LevelId);
            if (mine < 0 || r.get_BoundingBox(null) is not { } box || !plan.TryGetValue(r.UniqueId, out var shape))
            {
                problems.Add($"{r.Name}: its level or extent couldn't be read, so the rooms above and below it weren't found: check again");
                continue;
            }
            var step = Math.Max(3, Math.Sqrt((box.Max.X - box.Min.X) * (box.Max.Y - box.Min.Y) / 64));
            var at = ((LocationPoint)r.Location).Point;
            var points = new List<(double X, double Y)> { (at.X, at.Y) };
            for (var x = box.Min.X + step / 2; x < box.Max.X; x += step)
                for (var y = box.Min.Y + step / 2; y < box.Max.Y; y += step)
                    if (shape.Holds((x, y)))
                        points.Add((x, y));
            foreach (var way in new[] { -1, 1 })
                foreach (var p in points)
                {
                    // the rooms of the next level that has one at this place: past a level with no room here (a mezzanine
                    // elsewhere on the plan). Rooms of that level only: one from below that reaches up to it isn't on it
                    var n = mine + way;
                    while (n >= 0 && n < levels.Count && !on[levels[n].UniqueId].Any(o => o.Holds(p)))
                        n += way;
                    if (n < 0 || n >= levels.Count)
                        continue;
                    var (low, high) = way > 0 ? (levels[mine], levels[n]) : (levels[n], levels[mine]);
                    // the floors whose top is at this place, between a little above the lower level and a little above the upper one
                    var here = slabs.At(p, low.ProjectElevation + Up, high.ProjectElevation + Up).Select(s => s.Floor).ToList();
                    foreach (var there in on[levels[n].UniqueId].Where(o => o.Holds(p)))
                    {
                        var key = way > 0 ? (r.UniqueId, there.Id) : (there.Id, r.UniqueId);
                        (between.TryGetValue(key, out var had) ? had : between[key] = []).UnionWith(here.Select(f => f.UniqueId));
                    }
                    foreach (var slab in here)
                        if (!floors.ContainsKey(slab.UniqueId) && doc.GetElement(slab.GetTypeId()) is FloorType type)
                            floors[slab.UniqueId] = new JsonObject { ["id"] = slab.UniqueId, ["kind"] = "floor", ["type"] = type.Name, ["type_id"] = type.UniqueId,
                                                                    ["rating"] = Typed(type.get_Parameter(BuiltInParameter.FIRE_RATING)) };
                }
        }
        foreach (var ((below, above), set) in between.OrderBy(p => p.Key))
            stacks.Add(new JsonObject { ["below"] = below, ["above"] = above, ["floors"] = new JsonArray([.. set.Order().Select(id => (JsonNode)id)]) });
    }

    /// <summary>The doors in the walls between rooms: the wall each is in, its type, the Fire Rating typed on the type, and
    /// the rooms it opens from and to as Revit gives them (either may be missing).</summary>
    private static void Doors(Document doc, Phase? phase, Dictionary<string, JsonObject> walls, JsonArray doors)
    {
        foreach (var d in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Doors).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>()
                     .Where(d => Standing(d, phase)).OrderBy(d => d.Id.Value))
        {
            if (d.Host is not Wall host || !walls.ContainsKey(host.UniqueId))
                continue;
            var (from, to) = phase is null ? (d.FromRoom, d.ToRoom) : (d.get_FromRoom(phase), d.get_ToRoom(phase));
            doors.Add(new JsonObject
            {
                ["id"] = d.UniqueId, ["wall"] = host.UniqueId, ["type"] = DoorName(d.Symbol), ["type_id"] = d.Symbol.UniqueId,
                ["rating"] = Typed(d.Symbol.get_Parameter(BuiltInParameter.DOOR_FIRE_RATING)),
                ["rooms"] = new JsonArray(from?.UniqueId, to?.UniqueId),
            });
        }
    }
}
