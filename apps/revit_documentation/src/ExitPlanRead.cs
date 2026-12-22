using System.Text.Json.Nodes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace GordiumDocs;

/// <summary>Step 06's part of the read (documentation_steps/read_format.md, `floors`): each ticked level's rooms as outlines,
/// its doors and the things fixed in place, as plain facts. Nothing is measured or decided here: the Python side hands
/// them to Gordium's route code. Feet, in the model's own coordinates.</summary>
internal static class ExitPlanRead
{
    // what stands fixed on a floor and is walked round (decision 7 of the step's design); loose furniture isn't read
    private static readonly BuiltInCategory[] Fixed =
    [
        BuiltInCategory.OST_Casework, BuiltInCategory.OST_SpecialityEquipment, BuiltInCategory.OST_MechanicalEquipment,
        BuiltInCategory.OST_PlumbingFixtures, BuiltInCategory.OST_Columns, BuiltInCategory.OST_StructuralColumns,
        BuiltInCategory.OST_Stairs, BuiltInCategory.OST_Ramps, BuiltInCategory.OST_StairsRailing,
        BuiltInCategory.OST_GenericModel, BuiltInCategory.OST_ElectricalEquipment,      // built-in counters and bars; switchgear
        BuiltInCategory.OST_ShaftOpening, BuiltInCategory.OST_FloorOpening,             // a hole in the floor is walked round too
        BuiltInCategory.OST_Walls,                  // those that bound no room: a room's outline doesn't show them
    ];
    private const double Reach = 6.0 + 8.0 / 12;      // ft above the floor: what stands lower than a door's head is in the way

    /// <summary>The plan of every level of the read, for the rooms the read lists there.</summary>
    internal static JsonArray Floors(Document doc, JsonObject read)
    {
        var phase = RoomRead.PhaseOf(doc);
        var listed = read["rooms"]!.AsArray().Where(r => r!["state"]!.GetValue<string>() == "placed")
            .Select(r => doc.GetElement(r!["id"]!.GetValue<string>())).OfType<Room>().ToList();
        var ids = listed.Select(r => r.UniqueId).ToHashSet();
        var floors = new JsonArray();
        var on = read["levels"]!.AsArray().Select(l => doc.GetElement(l!["id"]!.GetValue<string>())).OfType<Level>().Select(l => l.Id).ToHashSet();
        foreach (var l in read["levels"]!.AsArray())
        {
            if (doc.GetElement(l!["id"]!.GetValue<string>()) is not Level level)
                continue;
            floors.Add(new JsonObject
            {
                ["level"] = level.UniqueId,
                ["rooms"] = new JsonArray([.. listed.Where(r => r.LevelId == level.Id).Select(r => (JsonNode)Outline(doc, r))]),
                ["doors"] = Doors(doc, level, phase, ids, on),
                ["fixed"] = Things(doc, level, phase),
            });
        }
        return floors;
    }

    /// <summary>A room's boundary at its walls' finish faces: each loop as its corners, the sides that are room
    /// separation lines (no wall or door there), and whether any side is curved (not measured in this version).</summary>
    private static JsonObject Outline(Document doc, Room room)
    {
        var loops = new JsonArray();
        var open = new JsonArray();
        var curved = false;
        var at = new SpatialElementBoundaryOptions { SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish };
        foreach (var loop in room.GetBoundarySegments(at) ?? [])
        {
            var points = new JsonArray();
            foreach (var side in loop)
            {
                var curve = side.GetCurve();
                if (curve is not Line)
                    curved = true;
                var (a, b) = (curve.GetEndPoint(0), curve.GetEndPoint(1));
                points.Add(Point(a));
                if (doc.GetElement(side.ElementId)?.Category?.BuiltInCategory == BuiltInCategory.OST_RoomSeparationLines)
                    open.Add(new JsonArray(Point(a), Point(b)));
            }
            loops.Add(points);
        }
        return new JsonObject { ["id"] = room.UniqueId, ["loops"] = loops, ["curved"] = curved, ["open"] = open };
    }

    private static JsonArray Point(XYZ p) => new(Math.Round(p.X, 5), Math.Round(p.Y, 5));

    private static bool Stands(Element e, Phase? phase) => (e.DesignOption is null || e.DesignOption.IsPrimary)
        && (phase is null ? e.DemolishedPhaseId == ElementId.InvalidElementId : e.GetPhaseStatus(phase.Id) is ElementOnPhaseStatus.Existing or ElementOnPhaseStatus.New);

    /// <summary>The level's doors: where each stands, how wide it is, how thick its wall is, and the rooms Revit says it
    /// opens from and to in the phase read (null: no room there, outside or a space with none placed). The same doors as
    /// step 07 reads: a door belongs to the floor of the rooms it joins, and a curtain-wall door (no point of its own) stands
    /// at the middle of its box. A door that can't be placed is still listed, with no place, so its room says so.</summary>
    private static JsonArray Doors(Document doc, Level level, Phase? phase, HashSet<string> ids, HashSet<ElementId> on)
    {
        var doors = new JsonArray();
        foreach (var d in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Doors).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>()
                     .Where(d => d.SuperComponent is null).OrderBy(d => d.Id.Value))
        {
            if (!Stands(d, phase))
                continue;
            string? Side(Room? r) => r is not null && ids.Contains(r.UniqueId) ? r.UniqueId : null;
            Room? from, to;
            try { (from, to) = phase is null ? (d.FromRoom, d.ToRoom) : (d.get_FromRoom(phase), d.get_ToRoom(phase)); }
            catch (Autodesk.Revit.Exceptions.ApplicationException) { continue; }       // a door Revit gives no rooms for isn't read
            if (Side(from) is null && Side(to) is null || DoorLevel(d, from, to, on) != level.Id)
                continue;
            var p = d.Location is LocationPoint { Point: { } point } ? point : d.get_BoundingBox(null) is { } box ? (box.Min + box.Max) / 2 : null;
            var mark = d.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString();
            doors.Add(new JsonObject
            {
                ["id"] = d.UniqueId,
                ["name"] = string.IsNullOrWhiteSpace(mark) ? "A door" : "Door " + mark.Trim(),
                ["at"] = p is null ? null : Point(p),
                ["width_ft"] = Length(d, BuiltInParameter.DOOR_WIDTH, BuiltInParameter.FAMILY_WIDTH_PARAM, "Width"),
                // a curtain wall has no thickness of its own: the door standing in it is the wall there
                ["wall_ft"] = d.Host is Wall { Width: > 0 } wall ? wall.Width
                    : Length(d, BuiltInParameter.DOOR_THICKNESS, BuiltInParameter.FAMILY_THICKNESS_PARAM, "Thickness"),
                ["rooms"] = new JsonArray(Side(from), Side(to)),
            });
        }
        return doors;
    }

    /// <summary>The floor a door is read on, as step 07 has it: its own level when a room beside it is on it (or none is
    /// beside it), else a level of the read that one of those rooms is on (an entrance door hosted on the level below its hall).</summary>
    internal static ElementId DoorLevel(FamilyInstance d, Room? from, Room? to, HashSet<ElementId> on)
    {
        var beside = new[] { from?.LevelId, to?.LevelId }.Where(l => l is not null && l != ElementId.InvalidElementId).Select(l => l!).ToList();
        if (d.LevelId != ElementId.InvalidElementId && (beside.Count == 0 || beside.Contains(d.LevelId)))
            return d.LevelId;
        return beside.FirstOrDefault(on.Contains) ?? (d.LevelId != ElementId.InvalidElementId ? d.LevelId : beside.FirstOrDefault() ?? ElementId.InvalidElementId);
    }

    /// <summary>A door's length that has a value: the door's own, then its type's, by each built-in parameter in turn and
    /// then by name. A parameter that is there with no value is passed over (the width is on the type in most families).</summary>
    internal static double? Length(FamilyInstance d, BuiltInParameter first, BuiltInParameter second, string named)
    {
        foreach (var e in new Element?[] { d, d.Symbol })
            foreach (var q in new[] { e?.get_Parameter(first), e?.get_Parameter(second), e?.LookupParameter(named) })
                if (q is { StorageType: StorageType.Double, HasValue: true } && q.AsDouble() > 0)
                    return q.AsDouble();
        return null;
    }

    /// <summary>A straight wall as its own rectangle (a wall running at an angle would else fill the box round it).</summary>
    private static JsonArray? Footprint(Element e)
    {
        if (e is not Wall { Width: > 0, Location: LocationCurve { Curve: Line line } } wall)
            return null;
        var (a, b) = (line.GetEndPoint(0), line.GetEndPoint(1));
        var side = new XYZ(-line.Direction.Y, line.Direction.X, 0) * wall.Width;      // its whole width each side: never thinner than it is
        return new JsonArray(Point(a + side), Point(b + side), Point(b - side), Point(a - side));
    }

    /// <summary>A floor or shaft opening as it is sketched, when its sketch is straight lines end to end: the box round an
    /// L-shaped opening would else cover floor that is there. Any other sketch keeps its box (never smaller than the hole).</summary>
    private static JsonArray? Hole(Element e)
    {
        if (e is not Opening { IsRectBoundary: false, BoundaryCurves: { Size: >= 3 } curves })
            return null;
        var points = new JsonArray();
        XYZ? last = null, first = null;
        foreach (Curve c in curves)
        {
            if (c is not Line || last is not null && c.GetEndPoint(0).DistanceTo(last) > 0.01)
                return null;                        // an arc, or sides not given end to end: its box
            first ??= c.GetEndPoint(0);
            points.Add(Point(c.GetEndPoint(0)));
            last = c.GetEndPoint(1);
        }
        return first is not null && last is not null && last.DistanceTo(first) <= 0.01 ? points : null;
    }

    /// <summary>What is fixed in place on the level and stands in a person's way: each as the rectangle it fits in, seen
    /// from above (never smaller than the thing, so a path round it is never shorter than the walk).</summary>
    private static JsonArray Things(Document doc, Level level, Phase? phase)
    {
        var things = new JsonArray();
        var floor = level.ProjectElevation;
        foreach (var e in new FilteredElementCollector(doc).WherePasses(new ElementMulticategoryFilter(Fixed)).WhereElementIsNotElementType())
        {
            if (e is Wall && e.get_Parameter(BuiltInParameter.WALL_ATTR_ROOM_BOUNDING)?.AsInteger() != 0)
                continue;                           // a wall that bounds rooms is in their outlines already
            if (!Stands(e, phase) || e.get_BoundingBox(null) is not { } box || box.Max.Z <= floor + 0.1 || box.Min.Z >= floor + Reach)
                continue;
            if (box.Max.X - box.Min.X < 0.05 || box.Max.Y - box.Min.Y < 0.05)
                continue;
            if (e is Opening { Host: not null and not Floor })
                continue;                           // an opening cut in a roof, ceiling or wall is no hole in this floor
            things.Add(new JsonObject
            {
                ["id"] = e.UniqueId,
                ["name"] = e.Name,
                // a stair or ramp is walked on: always in the way of a path; the checker uses this only to say why a room whose
                // path must end at a door standing on it isn't measured
                ["walked"] = e.Category?.BuiltInCategory is BuiltInCategory.OST_Stairs or BuiltInCategory.OST_Ramps,
                ["outline"] = Footprint(e) ?? Hole(e) ?? new JsonArray(Point(box.Min), Point(new XYZ(box.Max.X, box.Min.Y, 0)), Point(box.Max), Point(new XYZ(box.Min.X, box.Max.Y, 0))),
            });
        }
        return things;
    }
}
