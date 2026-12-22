using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace GordiumDocs;

/// <summary>Step 05's side of Revit: the project's occupant load schedule found and read (documentation_steps/read_format.md,
/// `occupant_schedule` and a room's `occupants`), Gordium's own schedule made, and the counts written. Nothing is decided
/// here: what is written, and whether, is the checker's (occupant_count.py). Everything runs inside the caller's one
/// transaction, so a click is one undo.</summary>
internal static class Occupants
{
    internal static readonly DocMark Function = new("Gordium: Occupant function", new("8f065889-0415-47a7-8deb-cd0c0549f47e"),
        "The room's function in Table 1004.5 of the 2025 BCNYS, as Gordium counted its occupants by (Documentation, step 05). Written by Gordium: change the room's use in the panel, not here.",
        BuiltInCategory.OST_Rooms);
    internal static readonly DocMark Factor = new("Gordium: Occupant factor", new("24f61d72-8002-418f-bd2b-9996e65a4ff5"),
        "The occupant load factor Table 1004.5 gives the room's function (Documentation, step 05). Written by Gordium.",
        BuiltInCategory.OST_Rooms);
    internal static readonly DocMark Load = new("Gordium: Occupant load", new("f69171b6-0d99-44f3-9d0a-4823afaf2853"),
        "The room's occupant load as Gordium counted it, rounded up (2025 BCNYS 1004; Documentation, step 05). Written by Gordium. Blank: no count yet.",
        BuiltInCategory.OST_Rooms) { Whole = true };

    private static readonly IReadOnlyList<DocMark> Marks = [Function, Factor, Load];
    private static readonly ElementId RoomsCategory = new(BuiltInCategory.OST_Rooms);

    /// <summary>The schedule as it was found, and each room's count as it shows it.</summary>
    internal sealed record Found(JsonNode? Node, Func<Room, string?> Count);

    // ---- reading ---------------------------------------------------------------------------------------------------------

    /// <summary>The project's occupant load schedule. None: a null node (the checker then offers to make one). One Revit won't
    /// let be read is still said to be there, its count unknown: never taken for none, so no second schedule is offered.</summary>
    internal static Found Find(Document doc)
    {
        List<ViewSchedule> all;
        try { all = Schedules(doc); }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException or NullReferenceException)
        {
            return Unread("a schedule Revit wouldn't let Gordium read");
        }
        if (all.Count == 0)
            return new(null, _ => null);
        var ours = all.FirstOrDefault(v => CountField(doc, v, true) is not null);
        var pick = ours ?? all[0];
        try
        {
            var node = new JsonObject { ["name"] = pick.Name, ["ours"] = ours is not null, ["count"] = "unknown", ["field"] = null,
                                        ["others"] = new JsonArray([.. all.Where(v => v.Id != pick.Id).Select(v => (JsonNode)v.Name)]) };
            if (CountField(doc, pick, ours is not null) is not { } field)
                return new(node, _ => null);
            node["field"] = field.ColumnHeading;
            if (ours is null)                   // every column that could be the count: with more than one the checker picks none
                node["fields"] = new JsonArray([.. Candidates(pick).Select(f => (JsonNode)f.ColumnHeading)]);
            if (field.IsCalculatedField)
            {
                node["count"] = "formula";
                var cells = Cells(doc, pick, field);
                return new(node, r => cells.GetValueOrDefault(r.UniqueId));
            }
            var first = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Rooms).WhereElementIsNotElementType().OfType<Room>().FirstOrDefault();
            if (first is null || Of(doc, first, field.ParameterId) is not { IsReadOnly: false, StorageType: StorageType.String or StorageType.Integer or StorageType.Double })
                return new(node, _ => null);
            node["count"] = "parameter";
            var id = field.ParameterId;
            return new(node, r => Said(Of(doc, r, id)));
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException or NullReferenceException)
        {
            return Unread(pick.Name);
        }
    }

    private static Found Unread(string name) =>
        new(new JsonObject { ["name"] = name, ["ours"] = false, ["count"] = "unknown", ["field"] = null, ["others"] = new JsonArray() }, _ => null);

    /// <summary>What a room's own fields say now, as text (read_format.md, `occupants`).</summary>
    internal static JsonObject Fields(Room r, Found schedule) => new()
    {
        ["function"] = DocMarks.Text(r, Function.Guid),
        ["factor"] = DocMarks.Text(r, Factor.Guid),
        ["load"] = Said(r.get_Parameter(Load.Guid)),
        ["schedule"] = schedule.Count(r),
        // in a group with more than one copy: Revit may keep one value in every copy, so the checker writes no count that differs between them.
        // The key is the room's place in its group (how far it stands from the group's origin, which turning or mirroring a
        // copy doesn't change) with its name: two rooms of one name in the group aren't taken for copies of each other
        ["copies"] = r.Document.GetElement(r.GroupId) is Autodesk.Revit.DB.Group { GroupType.Groups.Size: > 1 } g
            ? $"{g.GroupType.Id.Value}:{r.get_Parameter(BuiltInParameter.ROOM_NAME)?.AsString()}:{Place(r, g)}" : null,
    };

    /// <summary>How far a room stands from its group's origin, to the tenth of a foot: the same in every copy of the group.</summary>
    internal static string Place(Room r, Autodesk.Revit.DB.Group g) =>
        r.Location is LocationPoint at && g.Location is LocationPoint origin
            ? at.Point.DistanceTo(origin.Point).ToString("F1", System.Globalization.CultureInfo.InvariantCulture) : "";

    /// <summary>Room schedules with "occupan" in the name (Occupant Load, Occupancy Schedule…), by name; and any that shows
    /// Gordium's own count, whatever it was renamed to, so a second one is never made beside it.</summary>
    private static List<ViewSchedule> Schedules(Document doc) =>
        [.. new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>()
            .Where(v => !v.IsTemplate && !v.IsTitleblockRevisionSchedule && !v.IsInternalKeynoteSchedule && v.Definition.CategoryId == RoomsCategory
                        && !v.Definition.IsKeySchedule && (v.Name.Contains("occupan", StringComparison.OrdinalIgnoreCase) || CountField(doc, v, true) is not null))
            .OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase)];

    private static readonly Regex Counts = new(@"load|occupants|occ\.?\s*(count|no)|persons|people", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex NotCounts = new(@"factor|area|\bsf\b|sq|per\b|type|class|group|function|use\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The column that shows the count: Gordium's own field (`own`), else the last shown column named for a load or
    /// a number of occupants and not for a factor or an area.</summary>
    private static ScheduleField? CountField(Document doc, ViewSchedule v, bool own)
    {
        var def = v.Definition;
        var fields = def.GetFieldOrder().Select(def.GetField).ToList();
        if (SharedParameterElement.Lookup(doc, Load.Guid) is { } mine && fields.FirstOrDefault(f => f.ParameterId == mine.Id) is { } ours)
            return ours;
        return own ? null : Candidates(v).LastOrDefault();
    }

    /// <summary>The shown columns named for a load or a number of occupants, in the schedule's order.</summary>
    private static List<ScheduleField> Candidates(ViewSchedule v)
    {
        var def = v.Definition;
        return [.. def.GetFieldOrder().Select(def.GetField)
            .Where(f => !f.IsHidden && new[] { f.ColumnHeading, f.GetName() }.Any(n => n is not null && Counts.IsMatch(n) && !NotCounts.IsMatch(n)))];
    }

    /// <summary>A room's parameter by the id a schedule column gives: built in, or the project's own.</summary>
    private static Parameter? Of(Document doc, Element room, ElementId id) =>
        id == ElementId.InvalidElementId ? null
        : doc.GetElement(id) is ParameterElement pe ? room.get_Parameter(pe.GetDefinition())
        : id.Value < 0 ? room.get_Parameter((BuiltInParameter)id.Value) : null;

    private static string? Said(Parameter? p) => p switch
    {
        { StorageType: StorageType.String } => p.AsString() is { } s && s.Trim().Length > 0 ? s.Trim() : null,
        { StorageType: StorageType.Integer, HasValue: true } => p.AsInteger().ToString(CultureInfo.InvariantCulture),
        { StorageType: StorageType.Double, HasValue: true } => p.AsDouble().ToString("0.######", CultureInfo.InvariantCulture),
        _ => null,
    };

    /// <summary>A formula's results, room by room: the schedule's own cells, matched by the Number column. Only where each
    /// room has its own row and its number is no other room's; otherwise nothing is read, and a person compares.</summary>
    private static Dictionary<string, string?> Cells(Document doc, ViewSchedule v, ScheduleField count)
    {
        var cells = new Dictionary<string, string?>();
        var def = v.Definition;
        var shown = def.GetFieldOrder().Select(def.GetField).Where(f => !f.IsHidden).ToList();
        var number = shown.FindIndex(f => f.ParameterId == new ElementId(BuiltInParameter.ROOM_NUMBER));
        var at = shown.FindIndex(f => f.FieldId == count.FieldId);
        if (!def.IsItemized || number < 0 || at < 0)
            return cells;
        var rooms = new FilteredElementCollector(doc, v.Id).OfCategory(BuiltInCategory.OST_Rooms).OfType<Room>().GroupBy(r => r.Number ?? "").ToDictionary(g => g.Key, g => g.ToList());
        var body = v.GetTableData().GetSectionData(SectionType.Body);
        var seen = new Dictionary<string, int>();
        var text = new Dictionary<string, string>();
        for (var row = body.FirstRowNumber; row <= body.LastRowNumber; row++)
        {
            var n = v.GetCellText(SectionType.Body, row, body.FirstColumnNumber + number).Trim();
            if (n.Length == 0 || !rooms.ContainsKey(n))
                continue;
            seen[n] = seen.GetValueOrDefault(n) + 1;
            text[n] = v.GetCellText(SectionType.Body, row, body.FirstColumnNumber + at).Trim();
        }
        foreach (var (n, times) in seen)
            if (times == 1 && rooms[n].Count == 1)
                cells[rooms[n][0].UniqueId] = text[n].Length > 0 ? text[n] : null;
        return cells;
    }

    // ---- writing ---------------------------------------------------------------------------------------------------------

    /// <summary>One of step 05's writes done (DocJob.Write, inside its transaction); false for a mark that isn't step 05's.</summary>
    internal static bool Writes(Document doc, Element? on, string mark, string text)
    {
        if (mark is not ("occupant_schedule" or "occupant_function" or "occupant_factor" or "occupant_load" or "schedule_count"))
            return false;
        if (mark == "schedule_count")
        {
            // the architect's own parameter, found again as it was read: the checker asked for it only where it is blank or lower
            var found = Schedules(doc).FirstOrDefault() is { } v && CountField(doc, v, false) is { IsCalculatedField: false } f && on is not null ? Of(doc, on, f.ParameterId) : null;
            Set(found, text);
            return true;
        }
        if (Marks.Any(m => SharedParameterElement.Lookup(doc, m.Guid) is null))
        {
            DocMarks.Bind(doc, Marks);
            doc.Regenerate();
        }
        if (mark == "occupant_schedule")
        {
            if (Schedules(doc).Count == 0)          // never a second one
                Make(doc, text);
            return true;
        }
        Set(on?.get_Parameter((mark == "occupant_function" ? Function : mark == "occupant_factor" ? Factor : Load).Guid), text);
        return true;
    }

    /// <summary>A value written and read back; blank text clears it. Anything Revit won't take stops the whole click.</summary>
    private static void Set(Parameter? p, string text)
    {
        if (p is null || p.IsReadOnly)
            throw new InvalidOperationException("Revit didn't let an occupant load be written: nothing was changed");
        switch (p.StorageType)
        {
            case StorageType.String:
                p.Set(text);
                break;
            case StorageType.Integer or StorageType.Double when text.Length == 0:
                if (p.HasValue && !p.ClearValue())
                    throw new InvalidOperationException("Revit didn't let an occupant load be cleared: nothing was changed");
                break;
            case StorageType.Integer:
                p.Set(int.Parse(text, CultureInfo.InvariantCulture));
                break;
            case StorageType.Double:
                p.Set((double)int.Parse(text, CultureInfo.InvariantCulture));
                break;
            default:
                throw new InvalidOperationException("Revit didn't let an occupant load be written: nothing was changed");
        }
        if ((Said(p) ?? "") != text)
            throw new InvalidOperationException("an occupant load didn't read back as written: nothing was changed");
    }

    /// <summary>Gordium's schedule: Room, SF, Function, Factor and Result, floor by floor with a total for each floor and
    /// none for the building (floors are never added together, 1004.2.3).</summary>
    private static void Make(Document doc, string name)
    {
        var v = ViewSchedule.CreateSchedule(doc, RoomsCategory);
        try { v.Name = name; }
        catch (Autodesk.Revit.Exceptions.ArgumentException) { v.Name = name + " (Gordium)"; }          // a schedule of something else has the name
        if (RoomRead.PhaseOf(doc) is { } phase && v.get_Parameter(BuiltInParameter.VIEW_PHASE) is { IsReadOnly: false } shows)
            shows.Set(phase.Id);                    // the phase the panel reads
        var def = v.Definition;
        var can = def.GetSchedulableFields();
        // the room's own parameter, by its id: Revit offers most as Instance and a room's Area as ViewBased. The same id offered
        // as another element's (the project's, say) is never taken for the room's
        ScheduleField Add(ElementId parameter, string heading)
        {
            try
            {
                if ((Offered(ScheduleFieldType.Instance) ?? Offered(ScheduleFieldType.ViewBased)) is { } offered)
                {
                    var field = def.AddField(offered);
                    field.ColumnHeading = heading;
                    return field;
                }
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException x) { Settings.Log(x.ToString()); }
            // thrown out of the click's one transaction, which takes back the schedule and the parameters with it
            throw new InvalidOperationException($"Revit didn't let the {heading} column be put in a room schedule: no schedule was made and nothing was changed");

            SchedulableField? Offered(ScheduleFieldType type) => can.FirstOrDefault(f => f.ParameterId == parameter && f.FieldType == type);
        }
        ElementId Mine(DocMark m) => SharedParameterElement.Lookup(doc, m.Guid)?.Id ?? throw new InvalidOperationException($"Revit didn't add {m.Name}: nothing was changed");
        var level = Add(new ElementId(BuiltInParameter.ROOM_LEVEL_ID), "Level");
        var number = Add(new ElementId(BuiltInParameter.ROOM_NUMBER), "Number");
        Add(new ElementId(BuiltInParameter.ROOM_NAME), "Room");
        Add(new ElementId(BuiltInParameter.ROOM_AREA), "SF");
        Add(Mine(Function), "Function");
        Add(Mine(Factor), "Factor");
        var result = Add(Mine(Load), "Result");
        result.DisplayType = ScheduleFieldDisplayType.Totals;
        level.IsHidden = number.IsHidden = true;    // each floor's heading says its level; the rooms are in number order
        def.AddSortGroupField(new ScheduleSortGroupField(level.FieldId) { ShowHeader = true, ShowFooter = true, ShowFooterTitle = true, ShowBlankLine = true });
        def.AddSortGroupField(new ScheduleSortGroupField(number.FieldId));
        def.IsItemized = true;
        def.ShowGrandTotal = false;
    }
}
