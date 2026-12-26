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
                   || line.Contains("existing", StringComparison.Ordinal)       // today's ground, not the finished grade
                   || line.Contains("not stated as finished", StringComparison.Ordinal);   // GOD-218: plain spot grades, not said
        // a line the add-in doesn't know: shown (a warning never dropped for being new)
        return line.Trim().Length > 0;
    }

    /// <summary>What a grade line that reads the existing ground means in Revit, said under it (orchestrator round 2 of GOD-122,
    /// F5: the checker's "Set grade…" beside it is Rhino's; round 3, F8: only what the architect can do in the add-in, which
    /// since GOD-218 (#710, #713) places finished spot grades and states plain ones finished; in main's words, a safe
    /// summary that may over-warn, never under-warn: building height and stories need review. The zoning count
    /// ("Gordium: Stories"), typed or not, is marked missing while the ground isn't finished; a typed state count
    /// ("Gordium: Stories above grade plane") still stands. Round 4's narrowing, F13, withdrawn after the merge of #713;
    /// the exact wording per count is GOD-260). Null for any other line.</summary>
    public static string? HowTo(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (!line.StartsWith("Grade:", StringComparison.Ordinal) && !line.StartsWith("Ground:", StringComparison.Ordinal))
            return null;
        if (line.Contains("not stated as finished", StringComparison.Ordinal))
            return UnstatedHowTo;
        return line.Contains("existing", StringComparison.Ordinal) ? FinishedHowTo : null;
    }

    /// <summary>What spot grades stated as the existing ground mean for the check in Revit, and how to give the finished
    /// ground (<see cref="HowTo"/>; GOD-218, #710: the add-in places finished spot grades).</summary>
    public const string FinishedHowTo = "These spot grades are the existing ground, so building height and stories need review: choose Finished spot grades and place them (Project details, More facts, Lot and site).";

    /// <summary>What plain spot grades not stated as finished mean in Revit, and the two ways to settle it (<see cref="HowTo"/>;
    /// GOD-218: the mark "Gordium: Spot grades are finished ground", or finished spot grades placed).</summary>
    public const string UnstatedHowTo = "Gordium can't tell these spot grades are the finished ground, so building height and stories " +
                                        "need review: in Project details, answer \"" + SpotGrades.FinishedQuestion + "\" Yes, or " +
                                        "choose Finished spot grades and place them.";

    /// <summary>What the banner says on hover: where the lines came from (<see cref="TipOf"/> picks it).</summary>
    public const string Tip = "Where Gordium took the lot lines and the grade from for this check, in the checker's words.";

    /// <summary>The hover where a line says plain spot grades (<see cref="HowTo"/> said under it).</summary>
    public const string SpotsTip = "Where Gordium took the lot lines and the grade from for this check, in the checker's words, with what plain spot grades mean in Revit.";

    /// <summary>What a screen reader says for the banner's lines: each line, then what it means under it where it says one
    /// ("Grade: 4 spot grades (existing). Gordium can't tell…"); empty for none.</summary>
    public static string Spoken(IReadOnlyList<string> lines) =>
        string.Join(". ", (lines ?? throw new ArgumentNullException(nameof(lines))).Select(l => HowTo(l) is { } how ? l + ". " + how : l));

    /// <summary>The banner's hover for its lines: plain spot grades mentioned only where a line says them (round 4, F15).</summary>
    public static string TipOf(IReadOnlyList<string> lines) =>
        (lines ?? throw new ArgumentNullException(nameof(lines))).Any(l => HowTo(l) is not null) ? SpotsTip : Tip;

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s.Trim() : null;
}
