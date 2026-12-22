namespace Gordium.Revit.Reading;

/// <summary>The ribbon's About (GOD-30): the Revit the add-in is built for, which build Revit loaded, the runtime and where
/// its log is. The line saying the rules are drafts that headed it was taken out everywhere (GOD-122, Ben 2026-12-21).</summary>
public static class AboutWords
{
    /// <summary>"Built for Revit 2027": the one Revit the add-in is built for (GOD-123, Ben 2026-12-21: the Revit 2026
    /// build was dropped; the add-in's csproj, RevitVersion), said in About above the Revit running it.</summary>
    public const string BuiltFor = "Built for Revit 2027";

    /// <summary>"Built for Revit 2027\nRevit: …\nAdd-in build: …\nRuntime: …\n\nLogged to …".</summary>
    public static string Of(string revit, string build, string runtime, string log) =>
        $"{BuiltFor}\nRevit: {revit}\nAdd-in build: {build}\nRuntime: {runtime}\n\nLogged to {log}";
}
