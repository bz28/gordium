using Autodesk.Revit.DB;
using Gordium.Revit.Reading;
using RevitApplication = Autodesk.Revit.ApplicationServices.Application;

namespace Gordium.Revit.Addin;

/// <summary>
/// The pane's "Done, I checked it" ticks (<c>Gordium: Hand checks done</c> on Project Information:
/// <see cref="Marks.HandChecks"/>; <see cref="HandChecks"/>), read with each check and written when a tick changes, as
/// <see cref="CheckSetsMark"/> keeps the check sets. Never sent to the checker. Revit's thread only.
/// </summary>
internal static class HandChecksMark
{
    /// <summary>The transaction's name (one Ctrl+Z undoes a tick): one of Gordium's own, so it never makes the results
    /// stale (ResultRows.OwnTransactions); an undo of it does, as every undo does.</summary>
    internal const string Transaction = ResultRows.HandChecksTransaction;

    /// <summary>The ticks the project keeps (none when it keeps none, or words Gordium can't read).</summary>
    internal static HandChecks Read(Document doc)
    {
        var p = doc.ProjectInformation?.get_Parameter(Marks.HandChecks.Guid);
        return HandChecks.Read(p is { StorageType: StorageType.String } ? p.AsString() : null);
    }

    /// <summary>Ticks (or unticks) the one fingerprint <paramref name="key"/> in what Project Information keeps now (never
    /// the pane's whole copy over it: review round 2, a tick saved since the check, a colleague's after a reload, was
    /// erased), adding the mark first when the project hasn't it (never over another parameter of its name: then nothing
    /// is written). Null when written (or nothing changed), else why not, for the pane to say.</summary>
    internal static string? Write(Document doc, RevitApplication app, string key, bool done)
    {
        // a section's "I checked the by-hand rules here" (GOD-20) sends its results' fingerprints apart by spaces: all in the one write
        var words = Read(doc).WithKeys(key.Split(' ', StringSplitOptions.RemoveEmptyEntries), done).Words();
        var step = MarkSetup.StepFor(Marks.HandChecks, RevitMarks.Bindings(doc));
        if (step.Action == MarkSetupAction.Conflict)
            return "The tick wasn't saved on Project Information: " + step.Words;
        if (doc.IsReadOnly)
            return "The tick wasn't saved: this model is read-only.";
        if (Read(doc).Words() == words && step.Action == MarkSetupAction.None)
            return null;
        if (step.Action is MarkSetupAction.Add or MarkSetupAction.AddCategories)
            RevitMarks.AddMarks(doc, app, [step]);
        var (_, refused, status) = RevitMarks.Write(doc, Transaction,
            [new MarkWrite(SetupFacts.ProjectInformation, false, Marks.HandChecks, new MarkValue(true, Text: words), "Project Information")]);
        Trial.Log("hand_checks", new Dictionary<string, object?> { ["document"] = doc.Title, ["ticks"] = HandChecks.Read(words).Keys.Count, ["status"] = status, ["refused"] = refused });
        return refused.Count == 0 && status == "Committed" ? null
            : "The tick wasn't saved on Project Information (" + (refused.Count > 0 ? string.Join("; ", refused) : status) +
              "): tick it again once that's fixed.";
    }
}
