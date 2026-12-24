using System.Globalization;

namespace Gordium.Revit.Reading;

// Linear GOD-82 (under GOD-125, "Setup: No is always a deliberate choice"): step 4 asked "These are all the stairs" and
// "These are all the guards and handrails" with nothing beside them, so the architect answered blind. Beside each tick
// the form now lists what Gordium found, by level, each element with Show; the railings with the handrails (on a stair)
// apart from the guards (on no stair). The list only informs: the tick stays blank until the architect clicks it, and
// nothing here ever answers it. Revit-free: the elements come from the Setup's own read (RevitModel.StairsAndRailings).

/// <summary>One element found.</summary>
/// <param name="UniqueId">What Show selects.</param>
/// <param name="Name">The name it is listed under.</param>
/// <param name="NotRead">A stair that isn't a Revit Stair: listed, said not measured.</param>
public sealed record FoundElement(string UniqueId, string Name, bool NotRead = false);

/// <summary>The elements found on one level (<see cref="FoundBesideTicks.NoLevel"/>: its level not read).</summary>
public sealed record FoundLevel(string Level, IReadOnlyList<FoundElement> Elements);

/// <summary>One kind found (stairs; guards; handrails), by level, bottom up.</summary>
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

    /// <summary>Every element's UniqueId, for "Show all".</summary>
    public IReadOnlyList<string> Ids => [.. Groups.SelectMany(g => g.Levels).SelectMany(l => l.Elements).Select(e => e.UniqueId)];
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
    public const string GuardsHeading = "Guards (railings on no stair)";
    public const string HandrailsHeading = "Handrails (railings on a stair)";

    /// <summary>Said beside a stair that isn't a Revit Stair.</summary>
    public const string NotReadWords = "not a Revit stair: not measured";

    /// <summary>Said in place of a list when the model's stairs and railings couldn't be listed.</summary>
    public const string NotListedWords = "Gordium couldn't list the stairs and railings in this model. Check them in Revit before you answer.";

    /// <summary>Said under every list: the list informs, the answer is the architect's.</summary>
    public const string YoursWords = "Compare with your drawings: are any drawn some other way (a wall, a wall sweep, a generic model)? The answer stays blank until you choose it.";

    /// <summary>By tick, what Gordium found in the design checked (demolished and secondary design option elements left
    /// out, as every count of the form): every stair under "These are all the stairs"; under "These are all the guards
    /// and handrails" the guards, then the handrails. Read false when the model's list wasn't read.</summary>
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
                                                       .Select(d => new FoundElement(d.UniqueId, Named(d), d.NotRevitStair))]))
                .ToList();
            return new FoundGroup(heading, levels);
        }
        FoundList List(MarkDefinition tick, params FoundGroup?[] groups) => new(tick, [.. groups.OfType<FoundGroup>()]);
        return new Dictionary<Guid, FoundList>
        {
            [Marks.AllStairs.Guid] = List(Marks.AllStairs, Group(NoneTicksDrawn.Stair, StairsHeading)),
            [Marks.AllGuards.Guid] = List(Marks.AllGuards, Group(NoneTicksDrawn.Guard, GuardsHeading), Group(NoneTicksDrawn.Handrail, HandrailsHeading)),
        };
    }

    /// <summary>The name an element is listed under: its own (Revit's type name), else its category, a linked one's
    /// model said.</summary>
    private static string Named(DrawnFeature d)
    {
        var name = string.IsNullOrWhiteSpace(d.Name) ? (string.IsNullOrWhiteSpace(d.Category) ? "Unnamed" : d.Category) : d.Name;
        return d.Linked is { } link ? $"{name} (in {link})" : name;
    }

    /// <summary>The line over the list: "Gordium found 3 stairs: 2 on Level 1, 1 on Level 2", "Gordium found 2 guards
    /// and 4 handrails", or what was found of neither ("Gordium found no stair drawn in Stairs").</summary>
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
                   string.Join(", ", stairs.Levels.Select(l => $"{l.Elements.Count.ToString(CultureInfo.InvariantCulture)} on {l.Level}")) + ".";
        }
        var guards = list.Groups.FirstOrDefault(g => g.Heading == GuardsHeading)?.Count ?? 0;
        var handrails = list.Groups.FirstOrDefault(g => g.Heading == HandrailsHeading)?.Count ?? 0;
        if (guards == 0 && handrails == 0)
            return "Gordium found no railing drawn in the model.";
        return $"Gordium found {Many(guards, "guard", "guards")} and {Many(handrails, "handrail", "handrails")}.";
    }

    private static string Many(int n, string one, string many) =>
        n == 0 ? "no " + many : n == 1 ? "1 " + one : n.ToString(CultureInfo.InvariantCulture) + " " + many;
}
