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
        // floor by floor: the groups already given on the other levels count for the building (508.1) without their plans
        var elsewhere = new JsonArray();
        foreach (var r in all.Where(r => r.Location is not null && r.Level is not null && !on.Contains(r.Level.UniqueId)
                                        && (phase is null || PhaseId(r) == phase.Id.Value)))
            // one not enclosed still counts, its area unknown; a redundant one is another room's area, as on a ticked floor
            if (DocMarks.Text(r, DocMarks.OccupancyGroup.Guid) is { Length: > 0 } g
                && (r.Area > 0 || r.GetBoundarySegments(new SpatialElementBoundaryOptions()) is not { Count: > 0 }))
                elsewhere.Add(new JsonObject { ["level"] = r.Level.Name, ["elevation_ft"] = r.Level.Elevation, ["group"] = g.Trim(), ["area_sf"] = r.Area > 0 ? r.Area : null });
        all = [.. all.Where(r => r.Location is null || r.Level is null || on.Contains(r.Level.UniqueId))];
        lock (Outlines)
        {
            Outlines.Clear();                                           // only this read's levels, of this document
            Found.Clear();
        }
        var rooms = all.Where(r => phase is null || PhaseId(r) == phase.Id.Value).ToList();
        var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().Where(l => on.Contains(l.UniqueId)).OrderBy(l => l.Elevation).ToList();
        var bound = new SpatialElementBoundaryOptions();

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
            });
        }
        return new JsonObject
        {
            ["format"] = "gordium_docs_read/1",
            ["project"] = doc.Title,
            ["phase"] = phase?.Name,
            // the rooms of the other phases, not read: said when the phase read has none
            ["elsewhere"] = new JsonArray([.. all.Where(r => r.Area > 0 && phase is not null && PhaseId(r) != phase.Id.Value).GroupBy(PhaseId)
                .Select(g => (JsonNode)new JsonObject { ["phase"] = doc.GetElement(new ElementId(g.Key))?.Name, ["rooms"] = g.Count() })]),
            ["levels"] = new JsonArray([.. levels.Select(l => (JsonNode)LevelRead(doc, l, rooms, phase))]),
            ["rooms"] = listed,
            ["unread_levels"] = new JsonArray(unread),
            ["groups_elsewhere"] = elsewhere,
            ["empty_areas"] = EmptyAreas(doc, phase, levels),
            ["building"] = doc.ProjectInformation is { } p ? new JsonObject
            {
                ["groups"] = DocMarks.Text(p, DocMarks.BuildingGroups), ["facts"] = DocMarks.Text(p, DocMarks.Answers.Guid),
                ["not_rooms"] = DocMarks.Text(p, DocMarks.NotRooms.Guid), ["mixed_use"] = DocMarks.Text(p, DocMarks.MixedUse.Guid),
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

    /// <summary>Where a level's walls put its outline, kept when the architect's own drawn outline is the one shown.</summary>
    internal static readonly Dictionary<string, List<List<XYZ>>> Found = [];

    /// <summary>A level as read: its story area by the walls Gordium finds and, when the architect drew one, by the walls
    /// picked for its outline (step 03), which is then the outline drawn on the plan.</summary>
    private static JsonObject LevelRead(Document doc, Level l, List<Room> rooms, Phase? phase)
    {
        var read = new JsonObject { ["id"] = l.UniqueId, ["name"] = l.Name, ["elevation_ft"] = l.Elevation, ["floor_sf"] = StoryArea(doc, l, rooms, phase) };
        if (DrawnWalls(doc, l) is { } ids)
        {
            var (area, loops, closed, missing) = Enclosed(doc, l, ids, CutWalls(doc, l, phase));
            read["drawn"] = new JsonObject { ["sf"] = area, ["closed"] = closed, ["missing"] = missing, ["walls"] = ids.Count };
            lock (Outlines)
            {
                if (Outlines.TryGetValue(l.UniqueId, out var found))
                    Found[l.UniqueId] = found;
                Outlines[l.UniqueId] = loops;
            }
        }
        return read;
    }

    /// <summary>The walls the architect picked for a level's outline, kept in `Gordium: Mixed use` as "Level: ..., walls=1/2/3"
    /// under the level's name as the checker keys it (mixed_use.picks); null when none, or when they don't read.</summary>
    internal static List<long>? DrawnWalls(Document doc, Level level)
    {
        var key = level.Name.Replace(";", ",").Replace(":", " ").Trim();
        List<long>? found = null;
        foreach (var part in ((doc.ProjectInformation is { } p ? DocMarks.Text(p, DocMarks.MixedUse.Guid) : null) ?? "").Split(';'))
        {
            var colon = part.IndexOf(':');
            if (colon < 0 || part[..colon].Trim() != key)
                continue;
            found = null;                                                   // the last part of that name, as the checker reads it
            foreach (var kv in part[(colon + 1)..].Split(','))
                if (kv.Split('=', 2) is [var k, var v] && k.Trim() == "walls")
                {
                    var ids = v.Split('/').Select(x => long.TryParse(x.Trim(), System.Globalization.NumberStyles.None, null, out var n) && n > 0 ? n : 0).ToList();
                    found = ids.Count > 0 && ids.All(n => n > 0) ? [.. ids.Distinct()] : null;
                }
        }
        return found;
    }

    /// <summary>The walls a floor plan of the level cuts, 4 ft above it, in the phase read: those its story area is measured
    /// on, and those lit up to be picked for its outline.</summary>
    internal static List<Wall> CutWalls(Document doc, Level level, Phase? phase)
    {
        var cut = level.ProjectElevation + 4;
        return [.. new FilteredElementCollector(doc).OfClass(typeof(Wall)).Cast<Wall>()
            .Where(w => (w.DesignOption is null || w.DesignOption.IsPrimary) && w.Location is LocationCurve && !w.IsStackedWall
                && (phase is null ? w.DemolishedPhaseId == ElementId.InvalidElementId : w.GetPhaseStatus(phase.Id) is ElementOnPhaseStatus.Existing or ElementOnPhaseStatus.New)
                && w.get_BoundingBox(null) is { } b && b.Min.Z <= cut && b.Max.Z >= cut)];
    }

    internal static Phase? PhaseOf(Document doc) => PhaseOf(doc, Rooms(doc));

    /// <summary>A wall and the walls layered with it, layer by layer (brick, its stud wall, its furring): straight, parallel,
    /// face to face (their middles no further apart than half their widths together, plus a hair) and side by side for at
    /// least a foot.</summary>
    internal static List<long> Layers(List<Wall> walls, long id)
    {
        var found = new List<long> { id };
        for (var i = 0; i < found.Count; i++)
            foreach (var next in Touching(walls, found[i]))
                if (!found.Contains(next))
                    found.Add(next);
        return found;
    }

    private static List<long> Touching(List<Wall> walls, long id)
    {
        var found = new List<long>();
        if (walls.FirstOrDefault(w => w.Id.Value == id) is not { Location: LocationCurve { Curve: Line a } } one)
            return found;
        var dir = (a.GetEndPoint(1) - a.GetEndPoint(0)).Normalize();
        var (a0, a1) = (Flat(a.GetEndPoint(0)), Flat(a.GetEndPoint(1)));
        foreach (var w in walls)
        {
            if (w.Id.Value == id || w.Location is not LocationCurve { Curve: Line b })
                continue;
            var (b0, b1) = (Flat(b.GetEndPoint(0)), Flat(b.GetEndPoint(1)));
            if (Math.Abs((b1 - b0).Normalize().DotProduct(new XYZ(dir.X, dir.Y, 0).Normalize())) < 0.995)
                continue;
            var side = new XYZ(-dir.Y, dir.X, 0).Normalize();
            var apart = Math.Abs((b0 - a0).DotProduct(side));
            var along = new XYZ(dir.X, dir.Y, 0).Normalize();
            var (s0, s1) = (Math.Min(0, (a1 - a0).DotProduct(along)), Math.Max(0, (a1 - a0).DotProduct(along)));
            var (t0, t1) = (Math.Min((b0 - a0).DotProduct(along), (b1 - a0).DotProduct(along)), Math.Max((b0 - a0).DotProduct(along), (b1 - a0).DotProduct(along)));
            if (apart <= (one.Width + w.Width) / 2 + 0.05 && Math.Min(s1, t1) - Math.Max(s0, t0) >= 1)
                found.Add(w.Id.Value);
        }
        return found;
    }

    private static XYZ Flat(XYZ q) => new(q.X, q.Y, 0);

    /// <summary>Each wall's footprint as seen from above, as a ring of points: the walls lit up to pick from.</summary>
    internal static Dictionary<long, List<XYZ>> Footprints(IEnumerable<Wall> walls, double z)
    {
        var found = new Dictionary<long, List<XYZ>>();
        foreach (var w in walls)
            try
            {
                if (Footprint(w.Document, w) is { } loop)
                    found[w.Id.Value] = [.. Points(loop).Select(q => new XYZ(q.X, q.Y, z))];
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException) { }
        return found;
    }

    /// <summary>How far each picked wall is widened to find the area the architect meant: a gap of up to twice this between
    /// the walls picked (a short piece of wall at a corner not clicked) is bridged by the walls standing in it.</summary>
    internal const double Bridge = 1.5;

    /// <summary>The outline the walls picked for it enclose. The picked walls, widened by <see cref="Bridge"/>, mark the area
    /// meant; the walls a plan cuts that lie wholly inside that (the corner pieces not clicked, the inside walls) are merged
    /// with the picked ones at their true size, and the outer edge of each piece that encloses something is the outline, on
    /// the walls' outside face (202), as the story area is measured. Closed only when every piece encloses an area: a gap
    /// no wall stands in leaves it open, and nothing is guessed. A picked wall this floor no longer cuts (deleted, demolished, moved) is counted missing.</summary>
    internal static (double? Area, List<List<XYZ>> Loops, bool Closed, int Missing) Enclosed(Document doc, Level level, IEnumerable<long> ids, List<Wall> cut)
    {
        // a picked wall this floor's plan no longer cuts (deleted, demolished in this phase, moved to another level) is missing
        var here = cut.Select(w => w.Id.Value).ToHashSet();
        var elements = ids.Select(i => here.Contains(i) ? doc.GetElement(new ElementId(i)) : null).ToList();
        var missing = elements.Count(e => e is not Wall { Location: LocationCurve });
        var walls = elements.OfType<Wall>().Where(w => w.Location is LocationCurve && !w.IsStackedWall).ToList();
        var (meant, _) = Pieces(doc, level, walls, Bridge);
        if (meant is null)
            return (null, [], false, missing);
        var chosen = walls.Select(w => w.Id).ToHashSet();
        var within = cut.Where(w => !chosen.Contains(w.Id) && SafeFootprint(doc, w) is { } f && Along(Points(f)).All(q => meant.Any(m => Inside(q, m.Outer)))).ToList();
        var (pieces, unmerged) = Pieces(doc, level, [.. walls, .. within], 0);
        if (pieces is null)
            return (null, [], false, missing);
        var loops = pieces.Select(o => o.Outer.Select(q => new XYZ(q.X, q.Y, level.ProjectElevation)).ToList()).ToList();
        var closed = pieces.Count > 0 && pieces.All(o => o.Encloses);
        // a wall Revit wouldn't merge changes nothing only if it lies wholly inside the outline (as for the story area)
        foreach (var w in unmerged)
            if (Thinned(doc, w) is not { } foot || !pieces.Any(o => Along(Points(foot)).All(q => Inside(q, o.Outer))))
            {
                Settings.Log($"outline {level.Name}: wall {w.Id} won't merge and lies on the outline: left open");
                closed = false;
            }
        var area = pieces.Where(o => o.Encloses).Sum(o => Math.Abs(Shoelace(o.Outer)));
        Settings.Log($"outline {level.Name}: {walls.Count} walls picked, {within.Count} inside them, {missing} missing, {pieces.Count} piece(s), closed {closed}, {area:0.0} sf");
        return (closed && missing == 0 && area > 0 ? area : null, loops, closed, missing);
    }

    private static CurveLoop? SafeFootprint(Document doc, Wall w)
    {
        try { return Footprint(doc, w); }
        catch (Autodesk.Revit.Exceptions.ApplicationException x) { Settings.Log($"wall {w.Id} footprint: {x.Message}"); return null; }
    }

    /// <summary>Walls merged (each widened by grow): the outer edge of each piece not inside another's, and whether it
    /// encloses something; and the walls Revit wouldn't merge. Null pieces where nothing merged or the faces don't read.</summary>
    private static (List<(List<XYZ> Outer, bool Encloses)>? Pieces, List<Wall> Unmerged) Pieces(Document doc, Level level, List<Wall> walls, double grow)
    {
        Solid? all = null;
        var waiting = walls.Where(w => !Merge(ref all, w, grow)).ToList();
        var unmerged = waiting.Where(w => !Merge(ref all, w, grow)).ToList();
        if (all is null)
            return (null, unmerged);
        List<(List<XYZ> Outer, bool Encloses)> found;
        try
        {
            found = [.. all.Faces.OfType<PlanarFace>().Where(f => f.FaceNormal.Z < -0.9).Select(f =>
            {
                var rings = f.GetEdgesAsCurveLoops().Select(Points).OrderByDescending(q => Math.Abs(Shoelace(q))).ToList();
                return (rings[0], rings.Count > 1);
            })];
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException x)
        {
            Settings.Log($"outline {level.Name}: the walls didn't read ({x.Message})");
            return (null, unmerged);
        }
        return ([.. found.Where(o => !found.Any(other => !ReferenceEquals(other.Outer, o.Outer) && Math.Abs(Shoelace(other.Outer)) > Math.Abs(Shoelace(o.Outer)) && Inside(o.Outer[0], other.Outer)))], unmerged);
    }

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

    /// <summary>Enclosed areas with no Room, by level. Revit gives a level's plan topology only in a document it can change,
    /// so it is read inside a transaction that is rolled back (RevitInterior.Areas); null for a level Revit refuses.</summary>
    private static JsonArray? EmptyAreas(Document doc, Phase? phase, List<Level> levels)
    {
        if (phase is null || doc.IsReadOnly || doc.IsModifiable)
            return null;
        var found = new JsonArray();
        using var t = new Transaction(doc, "Gordium: read the enclosed areas");
        t.Start();
        try
        {
            foreach (var level in levels)
            {
                if (doc.get_PlanTopology(level, phase)?.Circuits is not { } circuits)
                    return null;
                foreach (var c in circuits.Cast<PlanCircuit>().Where(c => !c.IsRoomLocated))
                {
                    var at = Inside(c);
                    found.Add(new JsonObject { ["id"] = SpaceId(level, c, at), ["level"] = level.UniqueId, ["area_sf"] = c.Area,
                                               ["at"] = at is null ? null : new JsonArray(at.U, at.V) });
                }
            }
            return found;
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException) { return null; }
        finally { t.RollBack(); }
    }
}
