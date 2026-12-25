namespace Gordium.Revit.Reading;

/// <summary>What Revit says of an element a result names, read on Revit's thread when the check ran (CheckProject), for
/// splitting an issue group by how it is fixed (GOD-17): its type, how many instances of that type the model holds, and
/// its level. The pane never asks Revit anything itself; a fact not read is null.</summary>
/// <param name="TypeKey">Its type's identity (the type's UniqueId), the same for every instance of the type; null when it has none.</param>
/// <param name="TypeName">Its type as Revit names it ("Single-Flush: 36\" x 84\""), family and type.</param>
/// <param name="TypeCount">How many elements of that type the whole model holds (every phase and level), as its results
/// count them (a stair type: its stairs' runs): what an edit to the type changes; 0 when not counted.</param>
/// <param name="Level">Its level's name ("Level 1"), or null.</param>
public sealed record ElementFacts(string? TypeKey, string? TypeName, int TypeCount, string? Level)
{
    /// <summary>The element whose type it is (a stair run's: its stair), what Edit type selects so Revit's Type Properties
    /// opens on the type named; null where it is the element itself.</summary>
    public string? TypeElement { get; init; }

    /// <summary>The Revit element a result's part id names: the checker names a window's "&lt;uid&gt; (window)", an escape
    /// opening's "&lt;uid&gt; (escape opening)" and a sleeping room's "&lt;uid&gt; (sleeping room)" (design_checker/egress.py),
    /// a corridor's further dead ends on "&lt;uid&gt; (dead end 2)", "(dead end 3)"... (model_measurement/routes: its corridor room's own id),
    /// a sketched stair's run "&lt;uid&gt;:run2" (<see cref="StairReader.ElementOf"/>); any other as it is.</summary>
    public static string UidOf(string partId)
    {
        ArgumentNullException.ThrowIfNull(partId);
        foreach (var suffix in Suffixes)
            if (partId.EndsWith(suffix, StringComparison.Ordinal))
                return partId[..^suffix.Length];
        if (DeadEnd.Match(partId) is { Success: true } m)
            return m.Groups[1].Value;
        return StairReader.ElementOf(partId);
    }

    private static readonly System.Text.RegularExpressions.Regex DeadEnd = new(@"^(.+) \(dead end [0-9]+\)$");

    private static readonly string[] Suffixes = [" (window)", " (escape opening)", " (sleeping room)"];
}

/// <summary>How an issue group is split (GOD-17): by Revit type (a result fixed on the element's type: editing the type
/// fixes every instance), or by level (a result fixed where it is placed).</summary>
public enum SplitBy { Type, Level }

/// <summary>An issue group's split: what it is split by and the type or level it holds.</summary>
/// <param name="By">Type or level.</param>
/// <param name="Name">The type's name ("Single-Flush: 36\" x 84\"") or the level's ("Level 1").</param>
/// <param name="TypeCount">For a type: how many instances of it the model holds (0 when not counted).</param>
/// <param name="Element">For a type: the element Edit type selects, so Revit's Type Properties opens on the type named:
/// the element whose type it is (a stair run's: its stair).</param>
public sealed record GroupSplit(SplitBy By, string Name, int TypeCount = 0, string? Element = null)
{
    /// <summary>What tells two splits apart: a type's identity (two types may share a name), else its name.</summary>
    public string? Key { get; init; }
}
