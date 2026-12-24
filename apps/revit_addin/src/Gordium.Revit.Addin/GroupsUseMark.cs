using Autodesk.Revit.DB;
using Gordium.Revit.Reading;
using RevitApplication = Autodesk.Revit.ApplicationServices.Application;

namespace Gordium.Revit.Addin;

/// <summary>
/// The use the occupancy groups are confirmed for (<see cref="Marks.GroupsSetForUse"/>, GOD-64: <see cref="GroupsFollowUse"/>),
/// kept on a mark Gordium adds to Project Information the first time it is written (as <see cref="HandChecksMark"/>).
/// Revit's thread only.
/// </summary>
internal static class GroupsUseMark
{
    /// <summary><paramref name="writes"/> ready to write: the mark added first when the project hasn't it; left out when
    /// it can't be (another parameter of its name, a read-only model), said in the pane, so the groups are asked to be
    /// confirmed again next time, never taken as confirmed.</summary>
    internal static IReadOnlyList<MarkWrite> Ready(Document doc, RevitApplication app, IReadOnlyList<MarkWrite> writes)
    {
        if (!writes.Any(w => w.Mark == Marks.GroupsSetForUse))
            return writes;
        var step = MarkSetup.StepFor(Marks.GroupsSetForUse, RevitMarks.Bindings(doc));
        if (step.Action == MarkSetupAction.Conflict || doc.IsReadOnly)
        {
            ResultsPane.Say("The use the occupancy groups were confirmed for wasn't kept on Project Information" +
                            (step.Action == MarkSetupAction.Conflict ? ": " + step.Words : ": this model is read-only") +
                            ". Project details will ask to confirm the groups again.");
            return [.. writes.Where(w => w.Mark != Marks.GroupsSetForUse)];
        }
        if (step.Action is MarkSetupAction.Add or MarkSetupAction.AddCategories)
            RevitMarks.AddMarks(doc, app, [step]);
        return writes;
    }
}
