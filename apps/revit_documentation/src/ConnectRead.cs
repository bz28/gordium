using System.Text.Json.Nodes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace GordiumDocs;

/// <summary>Step 07's part of the read (documentation_steps/read_format.md, `connect`): every door of the ticked levels once,
/// with the room Revit gives on each side of it; the places two rooms meet at a room separation line, with no wall between
/// them; and each room's own point and answers. Plain facts: which doors are exits, and what a way out may cross, is the
/// checker's and the architect's to say, never decided here.</summary>
internal static class ConnectRead
{
    internal static JsonObject Read(Document doc, IReadOnlyList<Room> rooms, IReadOnlyList<Level> levels, Phase? phase)
    {
        var on = levels.Select(l => l.Id).ToHashSet();
        var here = rooms.Where(r => r.Location is LocationPoint && r.Level is not null && on.Contains(r.LevelId)).ToList();
        return new JsonObject
        {
            ["doors"] = Doors(doc, on, phase),
            ["joins"] = Joins(doc, here),
            ["wall_openings"] = WallOpenings(doc, on),
            ["rooms"] = new JsonArray([.. here.Select(r => (JsonNode)new JsonObject
            {
                ["id"] = r.UniqueId, ["at"] = At(((LocationPoint)r.Location).Point), ["connect"] = DocMarks.Text(r, DocMarks.Connect.Guid),
            })]),
        };
    }

    private static JsonArray At(XYZ p) => [p.X, p.Y];

    /// <summary>The openings cut in walls of the ticked levels with no door in them (Revit's Wall Opening). They join two rooms
    /// as a door does, but Revit keeps no room for their sides: they are counted and reported, never silently left out.</summary>
    private static JsonArray WallOpenings(Document doc, HashSet<ElementId> on)
    {
        var found = new JsonArray();
        foreach (var o in new FilteredElementCollector(doc).OfClass(typeof(Opening)).Cast<Opening>().OrderBy(o => o.Id.Value))
            if (o.Host is Wall wall && on.Contains(wall.LevelId) && doc.GetElement(wall.LevelId) is Level level)
                found.Add(new JsonObject { ["id"] = o.UniqueId, ["level"] = level.UniqueId });
        return found;
    }

    /// <summary>The doors of the main model and of one option in each set (the one being edited, else the primary: as the
    /// rooms are read), standing in the phase read, not counting a door that is a part of another door's family.</summary>
    private static JsonArray Doors(Document doc, HashSet<ElementId> on, Phase? phase)
    {
        var active = DesignOption.GetActiveDesignOptionId(doc);
        var sets = new FilteredElementCollector(doc).OfClass(typeof(DesignOption)).Cast<DesignOption>().ToLookup(Set);
        static long Set(DesignOption o) => o.get_Parameter(BuiltInParameter.OPTION_SET_ID)?.AsElementId()?.Value ?? -1;
        var doors = new JsonArray();
        foreach (var d in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Doors).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>()
                     .Where(d => d.SuperComponent is null && (d.DesignOption is not { } o || o.Id == active || o.IsPrimary && !sets[Set(o)].Any(x => x.Id == active)))
                     .Where(d => phase is null ? d.DemolishedPhaseId == ElementId.InvalidElementId
                                               : d.GetPhaseStatus(phase.Id) is ElementOnPhaseStatus.Existing or ElementOnPhaseStatus.New)
                     .OrderBy(d => d.Id.Value))
        {
            var (a, b) = Sides(d, phase);
            // a door belongs to the floor of the rooms it joins: its own level when a room beside it is on it, else a ticked
            // level of one of those rooms (a door hosted on a split or finish level), else its own
            var own = doc.GetElement(d.LevelId) as Level;
            var beside = new[] { a?.Level, b?.Level }.Where(l => l is not null).ToList();
            var level = own is not null && (beside.Count == 0 || beside.Any(l => l!.Id == own.Id)) ? own
                : beside.FirstOrDefault(l => on.Contains(l!.Id)) ?? own ?? beside.FirstOrDefault();
            if (level is null || !on.Contains(level.Id))
                continue;
            var p = d.Location is LocationPoint { Point: { } point } ? point : d.get_BoundingBox(null) is { } box ? (box.Min + box.Max) / 2 : null;
            doors.Add(new JsonObject
            {
                ["id"] = d.UniqueId, ["level"] = level.UniqueId, ["at"] = p is null ? null : At(p),
                ["sides"] = new JsonArray(a?.UniqueId, b?.UniqueId),
                ["mark"] = d.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() is { } mark && mark.Trim().Length > 0 ? mark.Trim() : null,
                ["connect"] = DocMarks.Text(d, DocMarks.Connect.Guid),
            });
        }
        return doors;
    }

    /// <summary>The room on each side of a door, as Revit works it out in the phase read; neither when Revit can't say.</summary>
    internal static (Room? From, Room? To) Sides(FamilyInstance d, Phase? phase)
    {
        try { return phase is null ? (d.FromRoom, d.ToRoom) : (d.get_FromRoom(phase), d.get_ToRoom(phase)); }
        catch (Autodesk.Revit.Exceptions.ApplicationException) { return (null, null); }
    }

    /// <summary>Two rooms that share a stretch of one room separation line are joined there: no wall stands between them.</summary>
    private static JsonArray Joins(Document doc, List<Room> rooms)
    {
        var along = new Dictionary<ElementId, List<(Room Room, Curve Curve)>>();
        var bound = new SpatialElementBoundaryOptions();
        foreach (var r in rooms.Where(r => r.Area > 0))
        {
            IList<IList<BoundarySegment>>? loops;
            try { loops = r.GetBoundarySegments(bound); }
            catch (Autodesk.Revit.Exceptions.ApplicationException) { continue; }
            foreach (var s in (loops ?? []).SelectMany(l => l))
                if (s.ElementId != ElementId.InvalidElementId && doc.GetElement(s.ElementId)?.Category?.BuiltInCategory == BuiltInCategory.OST_RoomSeparationLines
                    && s.GetCurve() is { } curve)
                {
                    if (!along.TryGetValue(s.ElementId, out var list))
                        along[s.ElementId] = list = [];
                    list.Add((r, curve));
                }
        }
        var joins = new JsonArray();
        var seen = new HashSet<(long, long, long)>();
        foreach (var (line, list) in along.OrderBy(x => x.Key.Value))
            for (var i = 0; i < list.Count; i++)
                for (var j = i + 1; j < list.Count; j++)
                {
                    var (a, b) = (list[i], list[j]);
                    if (a.Room.Id == b.Room.Id || a.Room.LevelId != b.Room.LevelId || Meet(a.Curve, b.Curve) is not { } p)
                        continue;
                    var (low, high) = a.Room.Id.Value < b.Room.Id.Value ? (a.Room, b.Room) : (b.Room, a.Room);
                    if (seen.Add((line.Value, low.Id.Value, high.Id.Value)))
                        joins.Add(new JsonObject
                        {
                            ["id"] = $"{doc.GetElement(line).UniqueId}|{low.UniqueId}|{high.UniqueId}", ["level"] = low.Level.UniqueId, ["at"] = At(p),
                            ["sides"] = new JsonArray(low.UniqueId, high.UniqueId),
                        });
                }
        return joins;
    }

    private const double Apart = 0.05, Least = 0.5;       // feet: how near two rooms' edges lie to be one line; the shortest stretch that joins

    /// <summary>The middle of the stretch two rooms' edges share, when they share one.</summary>
    private static XYZ? Meet(Curve a, Curve b)
    {
        if (a is Line && b is Line && a.Length > 1e-6)
        {
            var (from, along) = (a.GetEndPoint(0), (a.GetEndPoint(1) - a.GetEndPoint(0)).Normalize());
            double On(XYZ p) => (p - from).DotProduct(along);
            double Off(XYZ p) => (p - from - along * On(p)).GetLength();
            if (Off(b.GetEndPoint(0)) > Apart || Off(b.GetEndPoint(1)) > Apart)
                return null;
            var low = Math.Max(0, Math.Min(On(b.GetEndPoint(0)), On(b.GetEndPoint(1))));
            var high = Math.Min(a.Length, Math.Max(On(b.GetEndPoint(0)), On(b.GetEndPoint(1))));
            return high - low >= Least ? from + along * ((low + high) / 2) : null;
        }
        // curved edges: joined where the middle of the shorter lies on the other
        var (shorter, other) = a.Length <= b.Length ? (a, b) : (b, a);
        if (shorter.Length < Least)
            return null;
        var mid = shorter.Evaluate(0.5, true);
        return other.Distance(mid) <= Apart ? mid : null;
    }
}
