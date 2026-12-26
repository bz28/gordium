using System.Globalization;

namespace Gordium.Revit.Reading;

// Linear GOD-82 (under GOD-125, "Setup: No is always a deliberate choice"): step 4 asked "These are all the stairs" and
// "These are all the guards and handrails" with nothing beside them, so the architect answered blind. Beside each tick
// the form now lists what Gordium found, by level, each element with Show; the railings on a stair (handrails, or
// guards along its open side) apart from the other railings (guards). The list only informs: the tick stays blank until
// the architect clicks it, and nothing here ever answers it. Revit-free: the elements come from the Setup's own read
// (RevitModel.StairsAndRailings), this model's own only (a linked model's aren't listed, said so).

/// <summary>One element found.</summary>
/// <param name="UniqueId">What Show selects.</param>
/// <param name="Name">The name it is listed under.</param>
/// <param name="NotRead">A stair or railing Gordium's read doesn't measure (an in-place or family one): listed, said so.</param>
/// <param name="TopLevel">The level a multistory stair's highest copy reaches, or null.</param>
/// <param name="Multistory">A multistory stair: its copies aren't measured yet.</param>
public sealed record FoundElement(string UniqueId, string Name, bool NotRead = false, string? TopLevel = null, bool Multistory = false);

/// <summary>The elements found on one level (<see cref="FoundBesideTicks.NoLevel"/>: its level not read).</summary>
public sealed record FoundLevel(string Level, IReadOnlyList<FoundElement> Elements);

/// <summary>One kind found (stairs; railings on a stair; other railings; railings Gordium doesn't measure), by level, bottom up.</summary>
public sealed record FoundGroup(string Heading, IReadOnlyList<FoundLevel> Levels)
{
    /// <summary>How many elements the group lists.</summary>
    public int Count => Levels.Sum(l => l.Elements.Count);
}

/// <summary>What is listed beside a tick: its groups (empty when nothing was found), or <see cref="Read"/> false: the
/// model's stairs and railings couldn't be listed (said so, never "none found").</summary>
public sealed record FoundList(MarkDefinition Tick, IReadOnlyList<FoundGroup> Groups, bool Read = true)
{
    /// <summary>How many elements the list holds.</summary>
    public int Count => Groups.Sum(g => g.Count);
}

/// <summary>The stairs and railings the model draws, listed beside the two "these are all" ticks of step 4 (GOD-82).</summary>
public static class FoundBesideTicks
{
    /// <summary>The ticks a list is shown beside.</summary>
    public static IReadOnlyList<MarkDefinition> Ticks { get; } = [Marks.AllStairs, Marks.AllGuards];

    /// <summary>The level name said for an element whose level wasn't read.</summary>
    public const string NoLevel = "Level not read";

    /// <summary>The groups' headings.</summary>
    public const string StairsHeading = "Stairs";
    public const string OnStairHeading = "Railings on a stair (handrails, or guards along it)";
    public const string OtherHeading = "Other railings (guards)";
    public const string UnreadHeading = "Railings Gordium doesn't measure (in-place or families)";

    /// <summary>Said beside a stair or railing Gordium's read doesn't measure.</summary>
    public const string NotReadStairWords = "not a Revit stair: not measured";
    public const string NotReadRailingWords = "not a Revit railing: not measured";
    public const string RepeatsWords = "its copies aren't measured yet";

    /// <summary>Said under every list: linked models' stairs and railings aren't in it.</summary>
    public const string LinksWords = "Stairs and railings in linked models aren't listed.";

    /// <summary>Said in place of a list when the model's stairs and railings couldn't be listed.</summary>
    public const string NotListedWords = "Gordium couldn't list the stairs and railings in this model. Check them in Revit before you answer.";

    /// <summary>Said under every list: the list informs, the answer is the architect's.</summary>
    public const string YoursWords = "Compare with your drawings: are any drawn some other way (a wall, a wall sweep, a generic model)? The answer stays blank until you choose it.";

    /// <summary>By tick, what Gordium found in the design checked (demolished and secondary design option elements left
    /// out, as every count of the form): every stair under "These are all the stairs"; under "These are all the guards
    /// and handrails" the railings on a stair, then the other railings, then those Gordium doesn't measure. Read false when the model's list wasn't read.</summary>
    public static IReadOnlyDictionary<Guid, FoundList> Of(RevitModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (model.StairsAndRailings is not { } drawn)
            return Ticks.ToDictionary(t => t.Guid, t => new FoundList(t, [], Read: false));
        var shown = drawn.Where(d => SiteReader.InDesignChecked(model, d.PhaseDemolished, d.DesignOption)).ToList();
        FoundGroup? Group(string kind, string heading)
        {
            var of = shown.Where(d => d.Kind == kind).ToList();
            if (of.Count == 0)
                return null;
            var levels = of.GroupBy(d => d.Level ?? NoLevel, StringComparer.Ordinal)
                .OrderBy(g => g.Key == NoLevel ? 1 : 0)
                .ThenBy(g => g.Select(d => d.LevelElevation).FirstOrDefault(e => e is not null) ?? double.MaxValue)
                .ThenBy(g => g.Key, StringComparer.CurrentCulture)
                .Select(g => new FoundLevel(g.Key, [.. g.OrderBy(d => d.Name, StringComparer.CurrentCulture).ThenBy(d => d.UniqueId, StringComparer.Ordinal)
                                                       .Select(d => new FoundElement(d.UniqueId, Named(d), d.NotRevit, d.TopLevel, d.Multistory))]))
                .ToList();
            return new FoundGroup(heading, levels);
        }
        FoundList List(MarkDefinition tick, params FoundGroup?[] groups) => new(tick, [.. groups.OfType<FoundGroup>()]);
        return new Dictionary<Guid, FoundList>
        {
            [Marks.AllStairs.Guid] = List(Marks.AllStairs, Group(NoneTicksDrawn.Stair, StairsHeading)),
            [Marks.AllGuards.Guid] = List(Marks.AllGuards, Group(NoneTicksDrawn.StairRailing, OnStairHeading), Group(NoneTicksDrawn.Guard, OtherHeading),
                                          Group(NoneTicksDrawn.UnreadRailing, UnreadHeading)),
        };
    }

    /// <summary>The name an element is listed under: as the Revit read names it (its Mark, else its type and Revit
    /// id: RevitMarks.FoundName), else its category.</summary>
    private static string Named(DrawnFeature d) =>
        string.IsNullOrWhiteSpace(d.Name) ? (string.IsNullOrWhiteSpace(d.Category) ? "Unnamed" : d.Category) : d.Name;

    /// <summary>An element's line: "Stair A"; a multistory stair "Stair A (repeats Level 1 to Level 4: its copies aren't
    /// measured yet)", so the upper levels never look stairless; what isn't measured said ("Spiral (not a Revit stair:
    /// not measured)").</summary>
    public static string Line(FoundElement e, FoundLevel level, bool stair)
    {
        ArgumentNullException.ThrowIfNull(e);
        ArgumentNullException.ThrowIfNull(level);
        var said = new List<string>();
        if (e.TopLevel is { } top)
            said.Add($"repeats {level.Level} to {top}: {RepeatsWords}");
        else if (e.Multistory)
            said.Add($"{(stair ? "a" : "on a")} multistory stair: {RepeatsWords}");
        if (e.NotRead)
            said.Add(stair ? NotReadStairWords : NotReadRailingWords);
        return said.Count == 0 ? e.Name : $"{e.Name} ({string.Join("; ", said)})";
    }

    /// <summary>What a group's elements are called in a Show all's name ("stairs", "railings").</summary>
    public static string Noun(FoundGroup g) => (g ?? throw new ArgumentNullException(nameof(g))).Heading == StairsHeading ? "stairs" : "railings";

    /// <summary>The line over the list: "Gordium found 3 stairs: 2 on Level 1, 1 on Level 2.", "Gordium found 2 railings
    /// on a stair and 1 other railing.", "Gordium found no stair drawn in the model." (or no railing), or that the list
    /// couldn't be made.</summary>
    public static string Words(FoundList list)
    {
        ArgumentNullException.ThrowIfNull(list);
        if (!list.Read)
            return NotListedWords;
        if (list.Tick == Marks.AllStairs)
        {
            if (list.Groups.FirstOrDefault() is not { } stairs)
                return "Gordium found no stair drawn in the model.";
            return $"Gordium found {Many(stairs.Count, "stair", "stairs")}: " +
                   string.Join(", ", stairs.Levels.Select(l => l.Level == NoLevel
                       ? $"{l.Elements.Count.ToString(CultureInfo.InvariantCulture)} with no level read"
                       : $"{l.Elements.Count.ToString(CultureInfo.InvariantCulture)} on {l.Level}")) + ".";
        }
        var onStair = list.Groups.FirstOrDefault(g => g.Heading == OnStairHeading)?.Count ?? 0;
        var other = list.Groups.FirstOrDefault(g => g.Heading == OtherHeading)?.Count ?? 0;
        var unread = list.Groups.FirstOrDefault(g => g.Heading == UnreadHeading)?.Count ?? 0;
        if (onStair == 0 && other == 0 && unread == 0)
            return "Gordium found no railing drawn in the model.";
        var said = $"Gordium found {Many(onStair, "railing", "railings")} on a stair and {Many(other, "other railing", "other railings")}";
        return unread == 0 ? said + "." : $"{said}, and {Many(unread, "railing", "railings")} it doesn't measure.";
    }

    private static string Many(int n, string one, string many) =>
        n == 0 ? "no " + many : n == 1 ? "1 " + one : n.ToString(CultureInfo.InvariantCulture) + " " + many;
}
