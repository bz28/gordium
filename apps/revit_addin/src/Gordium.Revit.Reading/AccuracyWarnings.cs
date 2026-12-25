using System.Text.Json;

namespace Gordium.Revit.Reading;

/// <summary>
/// The checker's own accuracy warnings (GOD-122, Ben 2026-12-21): its answer heads every check with where the lot lines
/// and the grade came from (<c>result.view.header</c>'s <c>lot</c> and <c>grade</c>: design_checker/present.py's
/// <c>header</c>), and the add-in never read them. They are shown as a thin banner at the top of the results pane and at
/// the head of the saved Summary, in the checker's own words, and only where they say something the architect should
/// know: lot lines from the tax map (approximate, "±2'-0\""), a grade not set, assumed flat, or the existing ground (plain
/// spot grades: today's ground, where the code measures from the finished grade). A surveyed lot and a finished grade read
/// from the model say nothing (no banner). Nothing here changes a result: the banner says where the checker took them from.
/// The checker's buttons beside them in Rhino ("Pick survey lot lines…", "Set grade…") are Rhino commands and are never shown.
/// </summary>
public static class AccuracyWarnings
{
    /// <summary>The lines worth the architect's attention, in the checker's order (lot, then grade), each its own words; empty
    /// when the answer sends no header, or nothing in it warns.</summary>
    public static IReadOnlyList<string> Of(JsonElement result)
    {
        if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty("view", out var view) || view.ValueKind != JsonValueKind.Object
            || !view.TryGetProperty("header", out var header) || header.ValueKind != JsonValueKind.Object)
            return [];
        var lines = new List<string>();
        if (Text(header, "lot") is { } lot && Warns(lot))
            lines.Add(lot);
        if (Text(header, "grade") is { } grade && Warns(grade))
            lines.Add(grade);
        return lines;
    }

    /// <summary>Whether a header line warns: a lot line that isn't a survey's ("Lot lines: tax map, approximate (±2'-0")"), or a
    /// grade (or ground) not set, assumed or the existing ground ("Grade: not set", "Ground: assumed flat …", "Grade: 3 spot
    /// grades (existing)"). A survey's lot ("Lot lines: survey") and a finished grade ("Grade: 6 spot grades (finished)",
    /// "terrain (finished)", "flat at elevation …" as stated) don't.</summary>
    public static bool Warns(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (line.StartsWith("Lot lines:", StringComparison.Ordinal))
            return !line.StartsWith("Lot lines: survey", StringComparison.Ordinal);
        if (line.StartsWith("Grade:", StringComparison.Ordinal) || line.StartsWith("Ground:", StringComparison.Ordinal))
            return line.Contains("not set", StringComparison.Ordinal) || line.Contains("assumed", StringComparison.Ordinal)
                   || line.Contains("existing", StringComparison.Ordinal);      // today's ground, not the finished grade
        // a line the add-in doesn't know: shown (a warning never dropped for being new)
        return line.Trim().Length > 0;
    }

    /// <summary>The Revit way to state the finished ground, said under a grade line that reads the existing ground (orchestrator
    /// round 2 of GOD-122, F5): the checker's "Set grade…" beside it is Rhino's, so Revit says the marks to set instead, in
    /// GOD-206's words. Null for any other line.</summary>
    public static string? HowTo(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return (line.StartsWith("Grade:", StringComparison.Ordinal) || line.StartsWith("Ground:", StringComparison.Ordinal))
               && line.Contains("existing", StringComparison.Ordinal) ? FinishedHowTo : null;
    }

    /// <summary>How to state the finished ground in Revit (<see cref="HowTo"/>).</summary>
    public const string FinishedHowTo = "The code measures from the finished ground: place Gordium's finished spot grade markers where the " +
                                        "finished ground will be, then set Gordium: Ground from (Project Information) to Finished spot grades.";

    /// <summary>What the banner says on hover: what the lines mean for the results.</summary>
    public const string Tip = "Where Gordium took the lot lines and the grade from for this check, in the checker's words.";

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s.Trim() : null;
}
