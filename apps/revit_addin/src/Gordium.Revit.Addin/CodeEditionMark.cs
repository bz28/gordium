using Autodesk.Revit.DB;
using Gordium.Revit.Reading;
using RevitApplication = Autodesk.Revit.ApplicationServices.Application;

namespace Gordium.Revit.Addin;

/// <summary>
/// The code edition the project is checked under (<c>Gordium: Code edition</c> on Project Information:
/// <see cref="Marks.CodeEdition"/>; the architect-experience redesign, Ben 2026-12-06): read with the Setup form, written
/// when Code that governs' edition changes. An earlier edition than Gordium has, or words Gordium can't read, stops the
/// check (nothing is checked against the wrong edition: EditionChoice.Blocked). Never sent to the checker. Revit's thread only; written as CheckSetsMark is.
/// </summary>
internal static class CodeEditionMark
{
    /// <summary>The transaction's name (one Ctrl+Z undoes it).</summary>
    internal const string Transaction = "Gordium: code edition";

    /// <summary>The edition the project keeps: blank or missing is the edition in force; "earlier:YYYY" an earlier
    /// edition; any other words are unreadable and block the check (EditionChoice.Blocked).</summary>
    internal static EditionChoice Read(Document doc)
    {
        var p = doc.ProjectInformation?.get_Parameter(Marks.CodeEdition.Guid);
        return EditionChoice.Read(p is { StorageType: StorageType.String } ? p.AsString() : null);
    }

    /// <summary>Keeps <paramref name="words"/> on Project Information, adding the mark first when the project hasn't it
    /// (never over another parameter of its name). Null when written (or nothing changed), else why not.</summary>
    internal static string? Write(Document doc, RevitApplication app, string words)
    {
        var step = MarkSetup.StepFor(Marks.CodeEdition, RevitMarks.Bindings(doc));
        if (step.Action == MarkSetupAction.Conflict)
            return "The code edition wasn't saved on Project Information: " + step.Words;
        if (doc.IsReadOnly)
            return "The code edition wasn't saved: this model is read-only.";
        if (Read(doc).Words == words && step.Action == MarkSetupAction.None)
            return null;
        if (step.Action is MarkSetupAction.Add or MarkSetupAction.AddCategories)
            RevitMarks.AddMarks(doc, app, [step]);
        var (_, refused, status) = RevitMarks.Write(doc, Transaction,
            [new MarkWrite(SetupFacts.ProjectInformation, false, Marks.CodeEdition, new MarkValue(true, Text: words), "Project Information")]);
        Trial.Log("code_edition", new Dictionary<string, object?> { ["document"] = doc.Title, ["words"] = words, ["status"] = status, ["refused"] = refused });
        return refused.Count == 0 && status == "Committed" ? null
            : "The code edition wasn't saved on Project Information (" + (refused.Count > 0 ? string.Join("; ", refused) : status) + ").";
    }
}
