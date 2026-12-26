using System.Globalization;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Gordium.Revit.Reading;

namespace Gordium.Revit.Addin;

/// <summary>
/// The Revit layer of the phase checked (<see cref="Reading.PhaseChecked"/>): it reads which phase the last model element
/// is built or demolished in, and the phase of each Room on the plan, and hands them to the rule. It decides nothing.
/// </summary>
internal static class RevitPhases
{
    private static readonly List<ElementOnPhaseStatus> Worked =
        [ElementOnPhaseStatus.New, ElementOnPhaseStatus.Demolished, ElementOnPhaseStatus.Temporary];

    /// <summary>The phase checked, by id, and why in words, with the last phase anything is built or demolished in (null
    /// where Revit couldn't tell); (null, null, null) for a model with no phases.</summary>
    internal static (string? Id, string? Why, string? BuiltLast) Checked(Document doc)
    {
        var phases = doc.Phases.Cast<Phase>().ToList();
        var (built, lastBuilt) = LastBuilt(phases, doc);
        var (id, why) = PhaseChecked.Decide(phases.Select(p => Id(p.Id)!).ToList(), phases.Select(p => p.Name).ToList(), built,
                                            lastBuilt, RoomPhases(doc));
        return (id, why, built ? lastBuilt : null);
    }

    /// <summary>The phase checked as Revit's <see cref="Phase"/>, or null for a model with no phases.</summary>
    internal static Phase? CheckedPhase(Document doc) =>
        Checked(doc).Id is { } id && long.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
            ? doc.GetElement(new ElementId(n)) as Phase : null;

    /// <summary>The last phase any model element is built or demolished in (<c>ElementPhaseStatusFilter</c>: New,
    /// Demolished or Temporary in it), looked for from the last phase back, so usually one look at the last: a Room,
    /// Area or Space aside (a spatial element belongs to one phase and builds nothing), and an element drawn in one view
    /// (a detail item: it builds nothing either), and Gordium's spot-grade markers (GradeMarkers.Is: they build nothing,
    /// and are read in any phase, so a marker placed from a later, empty phase's view never moves the phase checked;
    /// review round 5). Every other element counts, whatever its category or design option: one
    /// counted that builds nothing only makes the phase checked a later one, as before this rule. (false, null) when Revit
    /// refused (then the last phase is checked); (true, null) when no element is built in any phase.</summary>
    private static (bool Built, string? LastBuilt) LastBuilt(List<Phase> phases, Document doc)
    {
        try
        {
            for (var i = phases.Count - 1; i >= 0; i--)
            {
                var filter = new ElementPhaseStatusFilter(phases[i].Id, Worked);
                if (new FilteredElementCollector(doc).WhereElementIsNotElementType().WherePasses(filter)
                        .Any(e => e is not SpatialElement && !e.ViewSpecific && !GradeMarkers.Is(e)))
                    return (true, Id(phases[i].Id));
            }
            return (true, null);
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.ArgumentException
                                       or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            return (false, null);
        }
    }

    /// <summary>The phase of each Room on the plan with an area (placed in an enclosed area: <c>Location</c>, <c>Area</c>
    /// above 0; a Room placed outside every wall, or redundant, holds no space and never moves the phase checked) in the
    /// main model or the option checked of its set (the one being edited, else the set's primary), not demolished: the
    /// Rooms a phase holds for the rule.</summary>
    private static List<string?> RoomPhases(Document doc)
    {
        var active = DesignOption.GetActiveDesignOptionId(doc);
        // each option set's options, once (never a collector per Room)
        var sets = new FilteredElementCollector(doc).OfClass(typeof(DesignOption)).Cast<DesignOption>()
            .ToLookup(x => x.get_Parameter(BuiltInParameter.OPTION_SET_ID)?.AsElementId()?.Value ?? -1);
        bool Checked(DesignOption? o) => o is null || o.Id == active
            || o.IsPrimary && !sets[o.get_Parameter(BuiltInParameter.OPTION_SET_ID)?.AsElementId()?.Value ?? -1].Any(x => x.Id == active);
        return new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Rooms).WhereElementIsNotElementType().OfType<Room>()
            .Where(r => r.Location is not null && r.Area > 0 && r.DemolishedPhaseId == ElementId.InvalidElementId && Checked(r.DesignOption))
            .Select(r => Id(r.get_Parameter(BuiltInParameter.ROOM_PHASE)?.AsElementId()))
            .Distinct().ToList();
    }

    private static string? Id(ElementId? id) =>
        id is null || id == ElementId.InvalidElementId ? null : id.Value.ToString(CultureInfo.InvariantCulture);
}
