using System.IO;
using Autodesk.Revit.DB;

namespace GordiumDocs;

/// <summary>One of the Documentation tab's marks: a shared text parameter on a Room, as Gordium's own marks are
/// (apps/revit_addin: Marks.cs). The GUID is never changed: it is what makes it the same parameter in every project.</summary>
internal sealed record DocMark(string Name, Guid Guid, string Description, params BuiltInCategory[] On)
{
    /// <summary>A whole number, not text (step 05's count, which a schedule totals): blank until it is given a value.</summary>
    internal bool Whole { get; init; }
}

internal static class DocMarks
{
    internal const string Group = "Gordium";

    internal static readonly DocMark Use = new("Gordium: Room use", new("5b0f6a0e-3c1d-4f57-9d0b-6a7e21c4b8f1"),
        "The room's use as the architect confirmed it (Documentation, step 01). Blank: not confirmed.",
        BuiltInCategory.OST_Rooms);
    internal static readonly DocMark Answers = new("Gordium: Group facts", new("c83e1b52-7d46-4a0c-8f19-2be05d9a63c7"),
        "What the architect stated that an occupancy group turns on, about a room or the building (Documentation, step 02).",
        BuiltInCategory.OST_Rooms, BuiltInCategory.OST_ProjectInformation);
    internal static readonly DocMark OccupancyGroup = new("Gordium: Occupancy group", new("e14d7c93-52ab-4b6e-a7f0-93c5d8e01b24"),
        "The room's occupancy group as the architect approved it (2025 BCNYS Chapter 3; Documentation, step 02). Blank: not approved.",
        BuiltInCategory.OST_Rooms);
    internal static readonly DocMark NotRooms = new("Gordium: Not rooms", new("7a1d3f64-0c8e-4d25-b6b1-58e2f90c4ad7"),
        "The enclosed spaces the architect said are not rooms: level @ x, y, area (Documentation, step 01).",
        BuiltInCategory.OST_ProjectInformation);

    internal static readonly DocMark MixedUse = new("Gordium: Mixed use", new("b0380b52-d283-41d8-a9ea-06853a402d01"),
        "Each story's mixed-use approach (accessory, nonseparated or separated, 2025 BCNYS 508), its main group and its stated floor area, as the architect saved them (Documentation, step 03).",
        BuiltInCategory.OST_ProjectInformation);

    internal static readonly DocMark FireProtection = new("Gordium: Fire protection", new("3d9c1e7a-64b2-4f0e-8a55-c1f27e9b0d46"),
        "What the architect answered about fire protection: each room of 2025 BCNYS Table 509.1 and its row, whether it has sprinklers, which walls and floors are a dwelling or sleeping unit's edge, and which rooms beside a home are garages (Documentation, step 04).",
        BuiltInCategory.OST_ProjectInformation);

    internal static readonly DocMark ExitLimits = new("Gordium: Exit limits", new("2b918b99-3423-414a-813d-0f6b1e44853c"),
        "Each room's point and ticks for its path to the first choice of two ways out (2025 BCNYS 1006.2.1), as the architect set them (Documentation, step 06).",
        BuiltInCategory.OST_ProjectInformation);

    internal static readonly DocMark Connect = new("Gordium: Connect rooms", new("5b62a177-4c7a-41e3-9c9b-45f6ecd16085"),
        "What the architect answered for a way out (Documentation, step 07, 2025 BCNYS 1016.2). On a door: whether it is an exit, and who can pass it. On a room: whether it can be locked, and whether a way out may pass through it.",
        BuiltInCategory.OST_Doors, BuiltInCategory.OST_Rooms);

    internal static readonly IReadOnlyList<DocMark> All = [Use, Answers, OccupancyGroup, NotRooms, MixedUse, FireProtection, ExitLimits, Connect];

    // Gordium's own room marks, read only (Marks.cs): the Table 1004.5 row, and the egress use
    internal static readonly Guid Function = new("de595662-5386-4cab-9245-600eefb9462d");
    internal static readonly Guid EgressUse = new("0a732869-f46a-4fbd-bab9-4d60735d96f3");
    // Gordium's project marks
    internal static readonly Guid BuildingGroups = new("ea50d05c-05a2-46b3-aafc-6cbb22bf19ac");
    internal static readonly Guid DwellingUnits = new("aa32131a-e757-47a3-abf8-9deb81d7a09a");
    // Gordium Setup's answers about the building, read only: step 03 asks only for what Setup hasn't
    internal static readonly Guid ConstructionType = new("d1619da8-0b5b-409d-9171-042579778356");
    internal static readonly Guid SprinklerSystem = new("4b542577-d04e-463a-87fa-019dbc102374");
    internal static readonly Guid StoriesAboveGrade = new("3f5ba80f-f877-49d9-bc47-a86de4a87a19");

    internal static string? Text(Element e, Guid mark)
    {
        var p = e.get_Parameter(mark);
        return p is { StorageType: StorageType.String } && p.AsString() is { } s && s.Trim().Length > 0 ? s.Trim() : null;
    }

    /// <summary>Binds the marks a project doesn't have yet to what they are kept on, through a shared-parameter file made for the purpose
    /// (the architect's own file setting is put back after), inside the caller's transaction (RevitMarks.AddMarks).</summary>
    internal static void Bind(Document doc, IReadOnlyList<DocMark>? marks = null)
    {
        var missing = (marks ?? All).Where(m => !Bound(doc, m)).ToList();
        if (missing.Count == 0)
            return;
        var app = doc.Application;
        var file = Path.Combine(Path.GetTempPath(), $"gordium_docs_marks_{Guid.NewGuid():N}.txt");
        File.WriteAllText(file, "");
        var theirs = app.SharedParametersFilename;
        try
        {
            app.SharedParametersFilename = file;
            var definitions = app.OpenSharedParameterFile()
                ?? throw new InvalidOperationException("Revit couldn't open Gordium's shared-parameter file " + file);
            var group = definitions.Groups.get_Item(Group) ?? definitions.Groups.Create(Group);
            foreach (var m in missing)
            {
                var on = app.Create.NewCategorySet();
                foreach (var c in m.On)
                    on.Insert(Category.GetCategory(doc, c));
                var def = group.Definitions.Create(new ExternalDefinitionCreationOptions(m.Name, m.Whole ? SpecTypeId.Int.Integer : SpecTypeId.String.Text)
                { GUID = m.Guid, Description = m.Description, UserModifiable = true, Visible = true, HideWhenNoValue = m.Whole });
                var binding = app.Create.NewInstanceBinding(on);
                if (!doc.ParameterBindings.Insert(def, binding, GroupTypeId.Data) && !doc.ParameterBindings.ReInsert(def, binding, GroupTypeId.Data))
                    throw new InvalidOperationException($"Revit didn't bind {m.Name}");
                // rooms in the copies of a group are told apart: each keeps its own answer
                if (SharedParameterElement.Lookup(doc, m.Guid)?.GetDefinition() is { VariesAcrossGroups: false } made && m.On.Contains(BuiltInCategory.OST_Rooms))
                    try { made.SetAllowVaryBetweenGroups(doc, true); }
                    catch (Autodesk.Revit.Exceptions.ArgumentException) when (m.Whole) { }       // Revit may not let a whole number vary: it is then alike in a group's copies
            }
        }
        finally
        {
            app.SharedParametersFilename = theirs;
            try { File.Delete(file); } catch (IOException) { }
        }
    }

    private static bool Bound(Document doc, DocMark mark) => SharedParameterElement.Lookup(doc, mark.Guid) is { } p
        && doc.ParameterBindings.get_Item(p.GetDefinition()) is InstanceBinding b && mark.On.All(c => b.Categories.Contains(Category.GetCategory(doc, c)));
}
