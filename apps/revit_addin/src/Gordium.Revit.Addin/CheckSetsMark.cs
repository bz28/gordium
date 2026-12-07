using Autodesk.Revit.DB;
using Gordium.Revit.Reading;
using RevitApplication = Autodesk.Revit.ApplicationServices.Application;

namespace Gordium.Revit.Addin;

/// <summary>
/// The check sets the team chose (<c>Gordium: Check sets</c> on Project Information: <see cref="Marks.CheckSets"/>;
/// docs/decisions/2026-11-29_check_sets.md), read with each check and written when the pane's choice changes. What it
/// holds decides only what the pane lists first: it is never sent to the checker. Revit's thread only.
/// </summary>
internal static class CheckSetsMark
{
    /// <summary>The transaction's name (one Ctrl+Z undoes a choice): one of Gordium's own, so it never makes the
    /// results stale (ResultRows.OwnTransactions); an undo of it does, as every undo does.</summary>
    internal const string Transaction = ResultRows.CheckSetsTransaction;

    /// <summary>The choice the project keeps: its words read back (<see cref="CheckSetChoice.Read"/>: blank, missing or
    /// unreadable is every set on), or every set on when Project Information has no such mark.</summary>
    internal static CheckSetChoice Read(Document doc)
    {
        var p = doc.ProjectInformation?.get_Parameter(Marks.CheckSets.Guid);
        return CheckSetChoice.Read(p is { StorageType: StorageType.String } ? p.AsString() : null);
    }

    /// <summary>Whether Project Information keeps no choice yet (the mark missing, or its words blank), so the pane asks
    /// "What should Gordium check first?" before the results (CheckFirst.Asks).</summary>
    internal static bool AsksFirst(Document doc)
    {
        var p = doc.ProjectInformation?.get_Parameter(Marks.CheckSets.Guid);
        return CheckFirst.Asks(p is { StorageType: StorageType.String } ? p.AsString() : null);
    }

    /// <summary>Keeps <paramref name="words"/> on Project Information, adding the mark first when the project hasn't
    /// it (never over another parameter of its name: then nothing is written). Null when written (or nothing changed),
    /// else why not, for the pane to say.</summary>
    internal static string? Write(Document doc, RevitApplication app, string words)
    {
        var step = MarkSetup.StepFor(Marks.CheckSets, RevitMarks.Bindings(doc));
        if (step.Action == MarkSetupAction.Conflict)
            return "The check sets chosen weren't saved on Project Information: " + step.Words;
        if (doc.IsReadOnly)
            return "The check sets chosen weren't saved: this model is read-only. The pane shows them until the next check.";
        if (Read(doc).Words() == words && step.Action == MarkSetupAction.None)
            return null;
        if (step.Action is MarkSetupAction.Add or MarkSetupAction.AddCategories)
            RevitMarks.AddMarks(doc, app, [step]);
        var (_, refused, status) = RevitMarks.Write(doc, Transaction,
            [new MarkWrite(SetupFacts.ProjectInformation, false, Marks.CheckSets, new MarkValue(true, Text: words), "Project Information")]);
        Trial.Log("check_sets", new Dictionary<string, object?> { ["document"] = doc.Title, ["words"] = words, ["status"] = status, ["refused"] = refused });
        return refused.Count == 0 && status == "Committed" ? null
            : "The check sets chosen weren't saved on Project Information (" + (refused.Count > 0 ? string.Join("; ", refused) : status) +
              "). The pane shows them until the next check.";
    }
}
