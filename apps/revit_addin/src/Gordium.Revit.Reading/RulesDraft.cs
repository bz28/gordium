namespace Gordium.Revit.Reading;

/// <summary>
/// The line that says Gordium's rules are drafts (decision 3 of the pane design pass, GOD-30; Ben approved 2026-12-19):
/// said in About, under the results' Details, on Project details' Summary step and on the Summary's first page. It is true today (CLAUDE.md, principle 2:
/// AI drafts each rule from the code's own words and code verifies every draft, its quote, formula, worked examples and
/// provenance; the architects' approval is deferred, decided 2026-10-19, so every rule stays marked draft) and it keeps
/// what Gordium says from reading as a reviewed or approved result.
/// </summary>
public static class RulesDraft
{
    /// <summary>"Rules drafted from the code's text and verified by code; not yet reviewed by an architect."</summary>
    public const string Line = "Rules drafted from the code's text and verified by code; not yet reviewed by an architect.";

    /// <summary>"Built for Revit 2027": the one Revit the add-in is built for (GOD-123, Ben 2026-12-21: the Revit 2026
    /// build was dropped; the add-in's csproj, RevitVersion), said in About above the Revit running it.</summary>
    public const string BuiltFor = "Built for Revit 2027";

    /// <summary>About's words (the ribbon's About, GOD-30): the draft line first, then the Revit the add-in is built for,
    /// which build Revit loaded and where its log is, as before.</summary>
    public static string About(string revit, string build, string runtime, string log) =>
        $"{Line}\n\n{BuiltFor}\nRevit: {revit}\nAdd-in build: {build}\nRuntime: {runtime}\n\nLogged to {log}";
}
