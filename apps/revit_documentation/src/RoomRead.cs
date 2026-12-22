using System.Text.Json.Nodes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace GordiumDocs;

/// <summary>The project's Rooms as the Python side reads them (documentation_steps/read_format.md): plain facts, nothing decided here.
/// One phase is read, and one option of each set, chosen as Gordium's own check does (RevitPhases, PhaseChecked).</summary>
internal static class RoomRead
{
    /// <summary>How many rooms each level has, in the phase read.</summary>
    internal static Dictionary<string, int> PerLevel(Document doc)
    {
        var all = Rooms(doc);
        var phase = PhaseOf(doc, all);
        return all.Where(r => r.Location is not null && r.Level is not null && (phase is null || PhaseId(r) == phase.Id.Value)).GroupBy(r => r.Level.UniqueId).ToDictionary(g => g.Key, g => g.Count());
    }

    /// <summary>The rooms on the levels the architect chose, and those on no level (not placed).</summary>
    internal static JsonObject Read(Document doc, HashSet<string> on)
    {
        var all = Rooms(doc);
        var phase = PhaseOf(doc, all);                                  // by the whole model: a choice of plans never changes the phase
        var unread = all.Where(r => r.Location is not null && r.Level is not null && !on.Contains(r.Level.UniqueId) && (phase is null || PhaseId(r) == phase.Id.Value))
            .Select(r => r.Level).GroupBy(l => l.UniqueId).Select(g => g.First()).OrderBy(l => l.Elevation).Select(l => (JsonNode)l.Name).ToArray();
        // the rooms of the other phases, not read, on every level: said when the phase read has none, or none on that level
        var phases = all.Where(r => r.Area > 0 && r.Level is not null && phase is not null && PhaseId(r) != phase.Id.Value).GroupBy(PhaseId)
            .Select(g => (JsonNode)new JsonObject
            {
                ["phase"] = doc.GetElement(new ElementId(g.Key))?.Name, ["rooms"] = g.Count(),
                ["levels"] = new JsonArray([.. g.GroupBy(r => r.Level.UniqueId).OrderBy(l => l.First().Level.Elevation)
                    .Select(l => (JsonNode)new JsonObject { ["level"] = l.First().Level.Name, ["rooms"] = l.Count() })]),
            }).ToArray();
        // floor by floor: the groups already given on the other levels count for the building (508.1) without their plans, and
        // a room there with none is said
        var elsewhere = new JsonArray();
        foreach (var r in all.Where(r => r.Location is not null && r.Level is not null && !on.Contains(r.Level.UniqueId)
                                        && (phase is null || PhaseId(r) == phase.Id.Value)))
            // one not enclosed still counts, its area unknown; a redundant one is another room's area, as on a ticked floor
            if (r.Area > 0 || r.GetBoundarySegments(new SpatialElementBoundaryOptions()) is not { Count: > 0 })
                elsewhere.Add(new JsonObject
                {
                    ["level"] = r.Level.Name, ["elevation_ft"] = r.Level.Elevation,
                    ["room"] = $"{r.get_Parameter(BuiltInParameter.ROOM_NAME)?.AsString()} ({r.Number})",
                    ["group"] = DocMarks.Text(r, DocMarks.OccupancyGroup.Guid)?.Trim() is { Length: > 0 } g ? g : null, ["area_sf"] = r.Area > 0 ? r.Area : null,
                });
        var standing = all.Where(r => phase is null || PhaseId(r) == phase.Id.Value).ToList();      // ticked or not: a room beside or above on another floor is still there
        all = [.. all.Where(r => r.Location is null || r.Level is null || on.Contains(r.Level.UniqueId))];
        lock (Outlines)
        {
            Outlines.Clear();                                           // only this read's levels, of this document
        }
        var rooms = all.Where(r => phase is null || PhaseId(r) == phase.Id.Value).ToList();
        var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().Where(l => on.Contains(l.UniqueId)).OrderBy(l => l.Elevation).ToList();
        var bound = new SpatialElementBoundaryOptions();

        var schedule = Occupants.Find(doc);                             // step 05: the occupant load schedule, and what it shows of each room
        var listed = new JsonArray();
        foreach (var r in rooms)
        {
            var placed = r.Location is not null;
            var state = !placed ? "not_placed" : r.Area > 0 ? "placed" : r.GetBoundarySegments(bound) is { Count: > 0 } ? "redundant" : "not_enclosed";
            listed.Add(new JsonObject
            {
                ["id"] = r.UniqueId,
                ["name"] = r.get_Parameter(BuiltInParameter.ROOM_NAME)?.AsString(),
                ["number"] = r.Number,
                ["level"] = r.Level?.UniqueId,
                ["state"] = state,
                ["area_sf"] = r.Area > 0 ? r.Area : null,
                ["function"] = DocMarks.Text(r, DocMarks.Function),
                ["egress_use"] = DocMarks.Text(r, DocMarks.EgressUse),
                ["occupancy"] = Own(r, BuiltInParameter.ROOM_OCCUPANCY),
                ["use"] = DocMarks.Text(r, DocMarks.Use.Guid),
                ["facts"] = DocMarks.Text(r, DocMarks.Answers.Guid),
                ["group"] = DocMarks.Text(r, DocMarks.OccupancyGroup.Guid),
                ["occupants"] = Occupants.Fields(r, schedule),
            });
        }
        return new JsonObject
        {
            ["format"] = "gordium_docs_read/1",
            ["project"] = doc.Title,
            ["phase"] = phase?.Name,
            ["elsewhere"] = new JsonArray(phases),
            ["levels"] = new JsonArray([.. levels.Select(l => (JsonNode)LevelRead(doc, l, rooms, phase))]),
            ["rooms"] = listed,
            ["unread_levels"] = new JsonArray(unread),
            ["groups_elsewhere"] = elsewhere,
            ["empty_areas"] = EmptyAreas(doc, phase, levels),
            ["fire"] = FireRead.Read(doc, rooms, standing, phase),      // step 04: the walls, floors and doors between rooms
            ["occupant_schedule"] = schedule.Node,
            ["connect"] = ConnectRead.Read(doc, rooms, levels, phase),      // step 07: the doors and what they join
            ["building"] = doc.ProjectInformation is { } p ? new JsonObject
            {
                ["groups"] = DocMarks.Text(p, DocMarks.BuildingGroups), ["facts"] = DocMarks.Text(p, DocMarks.Answers.Guid),
                ["not_rooms"] = DocMarks.Text(p, DocMarks.NotRooms.Guid), ["mixed_use"] = DocMarks.Text(p, DocMarks.MixedUse.Guid),
                ["fire_protection"] = DocMarks.Text(p, DocMarks.FireProtection.Guid),
                ["exit_limits"] = DocMarks.Text(p, DocMarks.ExitLimits.Guid),
                ["setup"] = Setup(p),
                ["dwelling_units"] = p.get_Parameter(DocMarks.DwellingUnits) is { StorageType: StorageType.Integer, HasValue: true } units ? units.AsInteger() : null,
            } : new JsonObject(),
        };
    }

    /// <summary>What Gordium Setup already says of the building, only where it says something: step 03 asks for the rest.</summary>
    private static JsonObject Setup(ProjectInfo p)
    {
        var said = new JsonObject();
        if (DocMarks.Text(p, DocMarks.ConstructionType) is { } type)
            said["construction_type"] = type;
        if (DocMarks.Text(p, DocMarks.SprinklerSystem) is { } sprinkler)
            said["sprinkler_system"] = sprinkler;
        if (p.get_Parameter(DocMarks.StoriesAboveGrade) is { StorageType: StorageType.Integer, HasValue: true } stories && stories.AsInteger() > 0)
            said["stories_above_grade"] = stories.AsInteger();
        return said;
    }

    /// <summary>The story's building area as 2025 BCNYS 202 defines it, "the area included within surrounding exterior
    /// walls": only the walls are looked at. Every wall standing through the story 4 ft above its level (where a floor plan
    /// cuts; low site and parapet walls aren't cut) is taken as its footprint seen from above (length times thickness, as in plan; never its height), doors and windows not cut out,
    /// each end run on by half its width so corners close; a curtain wall, which Revit gives no width, as 6 in. The
    /// outlines are merged, and the area inside the outermost edge of each piece that holds one of the story's rooms is
    /// the story's: its walls, its rooms and every space between. A yard wall or another block standing apart, with no
    /// room of the story inside, isn't counted. Null with no wall, no room inside, or when Revit can't merge them: the
    /// area is then asked for, never guessed.</summary>
    /// <summary>Each level's outline the story area was measured inside, by level UniqueId: drawn on its plan in step 03 so
    /// the architect sees what was measured (PlanPreview).</summary>
    internal static readonly Dictionary<string, List<List<XYZ>>> Outlines = [];

    /// <summary>A level as read: its story area by the walls Gordium finds.</summary>
    private static JsonObject LevelRead(Document doc, Level l, List<Room> rooms, Phase? phase) =>
        new() { ["id"] = l.UniqueId, ["name"] = l.Name, ["elevation_ft"] = l.Elevation, ["floor_sf"] = StoryArea(doc, l, rooms, phase) };

    /// <summary>The walls a floor plan of the level cuts, 4 ft above it, in the phase read: those its story area is measured
    /// on.</summary>
    internal static List<Wall> CutWalls(Document doc, Level level, Phase? phase)
    {
        var cut = level.ProjectElevation + 4;
        return [.. new FilteredElementCollector(doc).OfClass(typeof(Wall)).Cast<Wall>()
            .Where(w => (w.DesignOption is null || w.DesignOption.IsPrimary) && w.Location is LocationCurve && !w.IsStackedWall
                && (phase is null ? w.DemolishedPhaseId == ElementId.InvalidElementId : w.GetPhaseStatus(phase.Id) is ElementOnPhaseStatus.Existing or ElementOnPhaseStatus.New)
                && w.get_BoundingBox(null) is { } b && b.Min.Z <= cut && b.Max.Z >= cut)];
    }

    internal static Phase? PhaseOf(Document doc) => PhaseOf(doc, Rooms(doc));

    private static double? StoryArea(Document doc, Level level, List<Room> rooms, Phase? phase)
    {
        lock (Outlines)
            Outlines.Remove(level.UniqueId);
        var inside = rooms.Where(r => r.LevelId == level.Id && r.Area > 0 && r.Location is LocationPoint)
            .Select(r => ((LocationPoint)r.Location).Point).Select(p => new XYZ(p.X, p.Y, 0)).ToList();
        if (inside.Count == 0)
            return null;
        var cut = level.ProjectElevation + 4;
        var walls = CutWalls(doc, level, phase);
        // the same walls and rooms as last time: the same area and outline, without merging them again
        var key = string.Join(";", walls.OrderBy(w => w.Id.Value).Select(w => $"{w.Id.Value}:{Ends(w)}{w.get_BoundingBox(null)?.Min}{w.get_BoundingBox(null)?.Max}{w.Width:0.####}{w.Flipped}{w.get_Parameter(BuiltInParameter.WALL_KEY_REF_PARAM)?.AsInteger()}"))
            + "|" + string.Join(";", inside.Select(q => $"{q.X:0.##},{q.Y:0.##}"));
        var at = $"{doc.PathName}|{doc.Title}|{level.UniqueId}";
        lock (Outlines)
            if (Known.TryGetValue(at, out var known) && known.Key == key)
            {
                if (known.Loops is not null)
                    Outlines[level.UniqueId] = known.Loops;
                return known.Area;
            }
        var (found, loops) = Measured(doc, level, walls, inside, cut);
        lock (Outlines)
        {
            Known[at] = (key, found, loops);
            if (loops is not null)
                Outlines[level.UniqueId] = loops;
        }
        return found;
    }

    private static readonly Dictionary<string, (string Key, double? Area, List<List<XYZ>>? Loops)> Known = [];

    private static string Ends(Wall w) =>
        w.Location is LocationCurve { Curve: { } c } ? $"{c.GetEndPoint(0)}{c.GetEndPoint(1)}{(c is Arc a ? a.Center.ToString() : "")}" : "";

    /// <summary>Adds a wall's footprint (a hair fatter by grow) to the merged solid; false where Revit can't.</summary>
    private static bool Merge(ref Solid? all, Wall w, double grow)
    {
        try
        {
            if (Footprint(w.Document, w, grow) is not { } loop)
            {
                Settings.Log($"story area: wall {w.Id} has no footprint (its gap leaves rooms outside, so the area is asked)");
                return true;
            }
            var slab = GeometryCreationUtilities.CreateExtrusionGeometry([loop], XYZ.BasisZ, 1.0);
            all = all is null ? slab : BooleanOperationsUtils.ExecuteBooleanOperation(all, slab, BooleanOperationsType.Union);
            return true;
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            return false;
        }
    }

    private static (double?, List<List<XYZ>>?) Measured(Document doc, Level level, List<Wall> walls, List<XYZ> inside, double cut)
    {
        Solid? all = null;
        var skipped = 0;
        // Revit's union fails now and then where two faces meet exactly. Such a wall waits and is merged last, once the
        // rest are one solid (never thinner or fatter: that would move the area). One that still won't merge is left out only
        // where it lies wholly inside the outline, so can't change the area; otherwise the story is asked
        var waiting = new List<Wall>();
        foreach (var w in walls)
            if (!Merge(ref all, w, 0))
                waiting.Add(w);
        var unmerged = new List<Wall>();
        foreach (var w in waiting)
        {
            skipped++;
            if (!Merge(ref all, w, 0))
                unmerged.Add(w);
        }
        if (all is null)
            return (null, null);
        // each piece of the merged walls seen from below: its outer edge holds it and all it encloses; a piece inside
        // another's outer edge (a wall standing free in a room) is already counted
        List<List<XYZ>> outers;
        try
        {
            outers = [.. all.Faces.OfType<PlanarFace>().Where(f => f.FaceNormal.Z < -0.9)
                .Select(f => f.GetEdgesAsCurveLoops().Select(Points).OrderByDescending(p => Math.Abs(Shoelace(p))).First())];
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException x)
        {
            Settings.Log($"story area {level.Name}: the merged walls didn't read ({x.Message})");
            return (null, null);
        }
        var kept = outers.Where(o => !outers.Any(other => !ReferenceEquals(other, o) && Math.Abs(Shoelace(other)) > Math.Abs(Shoelace(o)) && Inside(o[0], other)))
            .Where(o => inside.Any(p => Inside(p, o))).ToList();
        var area = kept.Sum(o => Math.Abs(Shoelace(o)));
        var loops = kept.Select(o => o.Select(q => new XYZ(q.X, q.Y, level.ProjectElevation)).ToList()).ToList();
        // a room outside every outline (behind a gap the walls don't close, or another block's): the area is asked
        var outside = inside.Count(q => !kept.Any(o => Inside(q, o)));
        // a wall Revit wouldn't merge changes nothing if it lies wholly inside the outline (its footprint, a hair thinner,
        // has every point along its edges, every 3 inches, inside one outer edge); one on or across the edge could move it, and the area is then asked
        foreach (var w in unmerged)
            if (Thinned(doc, w) is not { } foot || !kept.Any(o => Along(Points(foot)).All(q => Inside(q, o))))
            {
                Settings.Log($"story area {level.Name}: wall {w.Id} won't merge and lies on the outline, so the area is asked");
                return (null, loops);
            }
            else
                Settings.Log($"story area {level.Name}: wall {w.Id} won't merge, but lies inside the outline: no change to the area");
        Settings.Log($"story area {level.Name}: {walls.Count} walls cut at {cut - level.ProjectElevation:0} ft, {outers.Count} piece(s), {kept.Count} with rooms, {skipped} retried, {outside} room(s) outside, {area:0.0} sf");
        return (area > 0 && outside == 0 ? area : null, loops);
    }

    /// <summary>A wall's whole outline on the ground plane: its location line, run on by half its width at each end,
    /// offset half its width to each side.</summary>
    private static CurveLoop? Footprint(Document doc, Wall w, double grow = 0)
    {
        var line = ((LocationCurve)w.Location).Curve;
        var pts = line.Tessellate().Select(p => new XYZ(p.X, p.Y, 0)).ToList();
        if (pts.Count < 2)
            return null;
        var half = (w.WallType.Kind == WallKind.Curtain || w.Width <= 0 ? 0.5 : w.Width) / 2 + grow;
        // the location curve runs along the wall's Location Line, which may be a face, not its middle: a straight wall is
        // moved across onto the middle of its own solid, so the footprint covers the wall itself
        if (line is Line && Across(w, pts[0], pts[^1]) is { } shift)
            pts = [.. pts.Select(p => p + shift)];
        var tiny = doc.Application.ShortCurveTolerance;
        var start = (pts[0] - pts[1]).Normalize();
        var end = (pts[^1] - pts[^2]).Normalize();
        pts[0] += start * half;
        pts[^1] += end * half;
        var left = new List<XYZ>();
        var right = new List<XYZ>();
        for (var i = 0; i < pts.Count; i++)
        {
            var along = (i == 0 ? pts[1] - pts[0] : i == pts.Count - 1 ? pts[i] - pts[i - 1] : pts[i + 1] - pts[i - 1]).Normalize();
            var side = new XYZ(-along.Y, along.X, 0) * half;
            left.Add(pts[i] + side);
            right.Add(pts[i] - side);
        }
        var ring = new List<XYZ>();
        foreach (var q in left.Concat(Enumerable.Reverse(right)))
            if (ring.Count == 0 || ring[^1].DistanceTo(q) > tiny)
                ring.Add(q);
        if (ring.Count > 2 && ring[^1].DistanceTo(ring[0]) <= tiny)
            ring.RemoveAt(ring.Count - 1);
        if (ring.Count < 3)
            return null;
        var loop = new CurveLoop();
        for (var i = 0; i < ring.Count; i++)
        {
            var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
            if (a.DistanceTo(b) > tiny)
                loop.Append(Line.CreateBound(a, b));
        }
        if (!loop.IsCounterclockwise(XYZ.BasisZ))
            loop.Flip();
        return loop;
    }

    /// <summary>How far, across a straight wall, the middle of its solid lies from its location line: null when Revit gives
    /// no solid.</summary>
    private static XYZ? Across(Wall w, XYZ a, XYZ b)
    {
        XYZ middle;
        try
        {
            var solids = w.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Coarse })?.OfType<Solid>().Where(s => s.Volume > 1e-6).ToList();
            if (solids is not { Count: > 0 })
                return null;
            var volume = solids.Sum(s => s.Volume);
            middle = solids.Aggregate(XYZ.Zero, (m, s) => m + s.ComputeCentroid() * (s.Volume / volume));
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            return null;                    // Revit can't say where its middle is: taken on its location line
        }
        var along = (b - a).Normalize();
        var side = new XYZ(-along.Y, along.X, 0);
        var by = (new XYZ(middle.X, middle.Y, 0) - a).DotProduct(side);
        return Math.Abs(by) > 1.5 * w.Width ? null : side * by;        // never more than the wall is thick
    }

    private static List<XYZ> Points(CurveLoop loop) => [.. loop.SelectMany(c => c.Tessellate().SkipLast(1))];

    private static double Shoelace(List<XYZ> p) =>
        p.Select((a, i) => a.X * p[(i + 1) % p.Count].Y - p[(i + 1) % p.Count].X * a.Y).Sum() / 2;

    /// <summary>A wall's footprint a hair thinner, or null where Revit can't make one (the area is then asked).</summary>
    private static CurveLoop? Thinned(Document doc, Wall w)
    {
        try
        {
            return Footprint(doc, w, -0.02);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            return null;
        }
    }

    /// <summary>A ring's points with more between them, every quarter foot along each edge.</summary>
    private static IEnumerable<XYZ> Along(List<XYZ> ring)
    {
        for (var i = 0; i < ring.Count; i++)
        {
            var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
            var steps = Math.Max(1, (int)Math.Ceiling(a.DistanceTo(b) / 0.25));
            for (var k = 0; k < steps; k++)
                yield return a + (b - a) * ((double)k / steps);
        }
    }

    private static bool Inside(XYZ q, List<XYZ> poly)
    {
        var inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            if ((poly[i].Y > q.Y) != (poly[j].Y > q.Y) && q.X < (poly[j].X - poly[i].X) * (q.Y - poly[i].Y) / (poly[j].Y - poly[i].Y) + poly[i].X)
                inside = !inside;
        return inside;
    }

    private static string? Own(Element e, BuiltInParameter p) => e.get_Parameter(p)?.AsString() is { } s && s.Trim().Length > 0 ? s.Trim() : null;

    private static long PhaseId(Room r) => r.get_Parameter(BuiltInParameter.ROOM_PHASE)?.AsElementId().Value ?? -1;

    /// <summary>The Rooms of the main model and of one option in each set: the one being edited, else the primary.</summary>
    private static List<Room> Rooms(Document doc)
    {
        var active = DesignOption.GetActiveDesignOptionId(doc);
        var sets = new FilteredElementCollector(doc).OfClass(typeof(DesignOption)).Cast<DesignOption>().ToLookup(Set);
        static long Set(DesignOption o) => o.get_Parameter(BuiltInParameter.OPTION_SET_ID)?.AsElementId()?.Value ?? -1;
        return [.. new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Rooms).WhereElementIsNotElementType().OfType<Room>()
            .Where(r => r.DesignOption is not { } o || o.Id == active || o.IsPrimary && !sets[Set(o)].Any(x => x.Id == active))];
    }

    /// <summary>The proposed building's phase: the last one anything but a Room is built or demolished in, or an empty one
    /// after it that holds Rooms. A Room of an earlier phase is the space as it was, never the proposed one.</summary>
    private static Phase? PhaseOf(Document doc, List<Room> rooms)
    {
        var phases = doc.Phases.Cast<Phase>().ToList();
        var held = rooms.Where(r => r.Area > 0).Select(PhaseId).ToHashSet();
        List<ElementOnPhaseStatus> worked = [ElementOnPhaseStatus.New, ElementOnPhaseStatus.Demolished, ElementOnPhaseStatus.Temporary];
        try
        {
            var built = phases.FindLastIndex(p => new FilteredElementCollector(doc).WhereElementIsNotElementType()
                .WherePasses(new ElementPhaseStatusFilter(p.Id, worked)).Any(e => e is not SpatialElement && !e.ViewSpecific));
            var from = phases.Skip(Math.Max(built, 0)).ToList();
            return from.LastOrDefault(p => held.Contains(p.Id.Value)) ?? from.FirstOrDefault();
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException) { return phases.LastOrDefault(); }
    }

    /// <summary>A room made in its phase, then placed: made straight in the circuit, Revit may give it the open view's phase or the first one.</summary>
    internal static Room Placed(Document doc, Phase phase, PlanCircuit circuit) => doc.Create.NewRoom(doc.Create.NewRoom(phase), circuit);

    /// <summary>A Room placed in one of <see cref="EmptyAreas"/>, in the phase read, inside the caller's transaction.</summary>
    internal static Room Place(Document doc, string space)
    {
        if (doc.GetElement(space.Split(':')[1]) is Level level && PhaseOf(doc, Rooms(doc)) is { } phase
            && doc.get_PlanTopology(level, phase)?.Circuits is { } circuits
            && circuits.Cast<PlanCircuit>().FirstOrDefault(c => !c.IsRoomLocated && SpaceId(level, c, Inside(c)) == space) is { } circuit)
            return Placed(doc, phase, circuit);
        throw new InvalidOperationException("that space isn't in the model any more: check again");
    }

    /// <summary>A space known by where it is and its size, so one whose walls moved is never taken for it.</summary>
    private static string SpaceId(Level level, PlanCircuit c, UV? at) =>
        FormattableString.Invariant($"area:{level.UniqueId}:{at?.U:F2},{at?.V:F2}:{c.Area:F1}");

    private static UV? Inside(PlanCircuit c)
    {
        try { return c.GetPointInside(); }
        catch (Autodesk.Revit.Exceptions.InvalidOperationException) { return null; }   // a sliver: kept with no point, never dropped
    }

    /// <summary>Warnings of a transaction that is always rolled back are dropped; an error just rolls it back.</summary>
    private sealed class Quiet : IFailuresPreprocessor
    {
        public FailureProcessingResult PreprocessFailures(FailuresAccessor failures)
        {
            failures.DeleteAllWarnings();
            return FailureProcessingResult.Continue;
        }
    }

    /// <summary>Which doors open into each enclosed area with no Room (step 07: such a door has no Room beyond it, yet it
    /// doesn't lead outside). Inside the read's own transaction, which is rolled back: a Room is put in each area for a
    /// moment and Revit is asked which doors it then finds beside it, and whether a point just past each door with a side
    /// to no Room is in it. An area Revit won't take a Room in, or any refusal, leaves `doors` out: the checker then holds
    /// every door of that level with no Room beyond, never taking it for the outside.</summary>
    private static void DoorsInto(Document doc, Phase phase, List<(JsonObject Area, PlanCircuit Circuit)> empty, HashSet<ElementId> on)
    {
        if (empty.Count == 0)
            return;
        try
        {
            var placed = new List<(Room Room, JsonObject Area, HashSet<string> Doors)>();
            foreach (var (area, circuit) in empty)
                try { placed.Add((Placed(doc, phase, circuit), area, [])); }
                catch (Autodesk.Revit.Exceptions.ApplicationException) { }      // its doors stay untold
            doc.Regenerate();
            foreach (var d in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Doors).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>())
            {
                var (a, b) = ConnectRead.Sides(d, phase);
                foreach (var p in placed.Where(p => a?.Id == p.Room.Id || b?.Id == p.Room.Id))
                    p.Doors.Add(d.UniqueId);
                // a door with no insertion point (one in a curtain wall): the middle of its box, as steps 06 and 07 place it
                var at = d.Location is LocationPoint { Point: { } point } ? point : d.get_BoundingBox(null) is { } box ? (box.Min + box.Max) / 2 : null;
                if (a is not null && b is not null || at is null || d.FacingOrientation is not { } face || face.IsZeroLength())
                    continue;
                // only the empty areas of the door's own floor (the floor of its rooms, as steps 06 and 07 place it): an
                // "open to below" area over a lobby is another floor's, and never the far side of the lobby's front door
                var floor = ExitPlanRead.DoorLevel(d, a, b, on);
                var known = new[] { a, b }.OfType<Room>().Where(r => placed.All(p => p.Room.Id != r.Id)).ToList();
                var reach = ((d.Host as Wall)?.Width ?? 1) / 2 + 1;         // a foot past the wall's face, on each side
                foreach (var p in placed.Where(p => p.Room.LevelId == floor))
                {
                    var z = (doc.GetElement(p.Room.LevelId) as Level)?.ProjectElevation + 3 ?? at.Z + 3;
                    XYZ Past(double by, double height) => new(at.X + by * face.X, at.Y + by * face.Y, height);
                    // the side its own room is on is not the side asked about
                    if (new[] { reach, -reach }.Any(by => !known.Any(r => r.IsPointInRoom(Past(by, (doc.GetElement(r.LevelId) as Level)?.ProjectElevation + 3 ?? z)))
                                                          && p.Room.IsPointInRoom(Past(by, z))))
                        p.Doors.Add(d.UniqueId);
                }
            }
            foreach (var p in placed)
                p.Area["doors"] = new JsonArray([.. p.Doors.Order().Select(id => (JsonNode?)JsonValue.Create(id))]);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException) { }
    }

    /// <summary>Enclosed areas with no Room, by level. Revit gives a level's plan topology only in a document it can change,
    /// so it is read inside a transaction that is rolled back (RevitInterior.Areas); null for a level Revit refuses.</summary>
    private static JsonArray? EmptyAreas(Document doc, Phase? phase, List<Level> levels)
    {
        if (phase is null || doc.IsReadOnly || doc.IsModifiable)
            return null;
        var found = new JsonArray();
        var empty = new List<(JsonObject Area, PlanCircuit Circuit)>();
        using var t = new Transaction(doc, "Gordium: read the enclosed areas");
        // Rooms are placed for a moment below and rolled back: nothing Revit warns of then is the architect's to see
        t.SetFailureHandlingOptions(t.GetFailureHandlingOptions().SetClearAfterRollback(true).SetFailuresPreprocessor(new Quiet()));
        t.Start();
        try
        {
            foreach (var level in levels)
            {
                if (doc.get_PlanTopology(level, phase)?.Circuits is not { } circuits)
                    return null;
                foreach (var c in circuits.Cast<PlanCircuit>().Where(c => !c.IsRoomLocated).ToList())
                {
                    var at = Inside(c);
                    var area = new JsonObject { ["id"] = SpaceId(level, c, at), ["level"] = level.UniqueId, ["area_sf"] = c.Area,
                                                ["at"] = at is null ? null : new JsonArray(at.U, at.V) };
                    found.Add(area);
                    empty.Add((area, c));
                }
            }
            DoorsInto(doc, phase, empty, [.. levels.Select(l => l.Id)]);
            return found;
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException) { return null; }
        finally { t.RollBack(); }
    }
}
