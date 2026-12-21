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
        all = [.. all.Where(r => r.Location is null || r.Level is null || on.Contains(r.Level.UniqueId))];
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
            ["levels"] = new JsonArray([.. levels.Select(l => (JsonNode)new JsonObject
            { ["id"] = l.UniqueId, ["name"] = l.Name, ["elevation_ft"] = l.Elevation })]),
            ["rooms"] = listed,
            ["empty_areas"] = EmptyAreas(doc, phase, levels),
            ["building"] = doc.ProjectInformation is { } p ? new JsonObject
            {
                ["groups"] = DocMarks.Text(p, DocMarks.BuildingGroups), ["facts"] = DocMarks.Text(p, DocMarks.Answers.Guid),
                ["not_rooms"] = DocMarks.Text(p, DocMarks.NotRooms.Guid),
                ["dwelling_units"] = p.get_Parameter(DocMarks.DwellingUnits) is { StorageType: StorageType.Integer, HasValue: true } units ? units.AsInteger() : null,
            } : new JsonObject(),
        };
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
