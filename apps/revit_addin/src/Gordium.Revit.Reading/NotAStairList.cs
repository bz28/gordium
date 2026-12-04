using System.Globalization;

namespace Gordium.Revit.Reading;

/// <summary>One kind of generic model in the "Not a stair" list: a family and type, every element of it that stops the
/// stairs being read (by id), the levels they are on, and why it stays unticked (its name or its shape looks like a stair,
/// or its shape couldn't be read), or null.</summary>
/// <param name="Family">Its family's name, or its type's alone (a DirectShape).</param>
/// <param name="Type">Its type's name.</param>
/// <param name="Ids">Each element's UniqueId, in the read's order.</param>
/// <param name="Levels">The levels they are on, each once, in the read's order ("no level" for one with none).</param>
/// <param name="LooksLike">Why it is left unticked ("its name says Step"), or null: ticked.</param>
public sealed record StairLookalike(string Family, string Type, IReadOnlyList<string> Ids, IReadOnlyList<string> Levels, string? LooksLike);

/// <summary>
/// "None of these is a stair" (the stairs-sent PR, 2026-12-02), Revit-free so it is tested. The policy stays as Ben set it
/// on 2026-11-20 (design note, section 2): the stairs are sent only on the tick <c>Gordium: These are all the stairs</c>
/// and with nothing else in the model that could be a stair, any generic model included, until the architect marks it
/// <c>Gordium: Not a stair</c> Yes. This is the way to that mark in one step: the generic models stopping the stairs,
/// one line per family and type (how many, on which levels), each ticked unless its name or its shape looks like a stair
/// (or its shape couldn't be read), shown before anything is written; confirming writes <c>Gordium: Not a stair</c> Yes
/// on every element of each kind ticked, in one transaction (one Ctrl+Z), and checks again. Cancel writes nothing. Only
/// generic models are listed: an element in Stairs or Railings that isn't Revit's own stair or railing, a multistory
/// stair, a closed workset or a link still stops the stairs, said beside the list (<see cref="AlsoStopping"/>).
/// </summary>
public static class NotAStairList
{
    /// <summary>The one transaction the confirm writes in (one Ctrl+Z takes it all back).</summary>
    public const string Transaction = "Gordium: mark generic models Not a stair";

    /// <summary>A face is a flat top when its normal's height is at least this (about 1 degree from straight up).</summary>
    public const double FlatUp = 0.9998;

    /// <summary>The least and greatest rise between two flat tops read as a step (ft): 3 in (a low step) to 12 in (a
    /// ladder's rungs; a stair's riser is at most 7 3/4 in, R311.7.5.1, or 7 in, 1011.5.2), 1/16 in to spare each way.</summary>
    public const double LeastRise = 3.0 / 12 - InteriorReader.Sixteenth, MostRise = 12.0 / 12 + InteriorReader.Sixteenth;

    /// <summary>How far apart in plan two such tops' middles must be to step along (ft): 3 in. Shelves stacked one over
    /// another (Europa's shelving) don't; treads stepping up a run (10 in or more apart) do.</summary>
    public const double Along = 3.0 / 12;

    /// <summary>Words in a family's or type's name that say it may be a stair, its part, or another way up.</summary>
    private static readonly string[] StairWords = ["stair", "step", "riser", "tread", "ladder", "ramp", "stoop", "landing"];

    /// <summary>What the card's banner says above the list's kinds.</summary>
    public static string Title(int elements) =>
        $"The stairs weren't sent to the check: {Count(elements, "generic model")} could each be a stair";

    /// <summary>What the banner says under its title: each kind and how many ("Global Industrial-Shelving x26").</summary>
    public static string Kinds(IReadOnlyList<StairLookalike> list)
    {
        ArgumentNullException.ThrowIfNull(list);
        return string.Join(", ", list.Select(g => $"{Name(g)} x{g.Ids.Count.ToString(CultureInfo.InvariantCulture)}"));
    }

    /// <summary>The card's button.</summary>
    public const string ButtonWords = "None of these is a stair…";

    /// <summary>What the confirm says above the list.</summary>
    public const string Intro =
        "Gordium sends the stairs to the check only when nothing else in the model could be a stair. These generic " +
        "models could be. Tick each kind that is not a stair, a step, a ramp or a ladder: Gordium marks every one of it " +
        "Gordium: Not a stair (one Ctrl+Z takes it all back) and checks again. A stair drawn as a generic model is never " +
        "checked: leave it unticked and draw it with Revit's Stair tool.";

    /// <summary>Said above a kind left unticked.</summary>
    public const string Unticked = "Left unticked: ";

    /// <summary>The confirm's own button: "Mark 30 not a stair" (the elements of the kinds ticked).</summary>
    public static string ConfirmWords(int elements) => $"Mark {elements.ToString(CultureInfo.InvariantCulture)} not a stair";

    /// <summary>What the pane says when nothing is ticked.</summary>
    public const string NothingTicked = "Nothing marked: no kind was ticked.";

    /// <summary>A kind's name in the list: "Global Industrial-Shelving: 48 x 18" (the family, then its type), or the type
    /// alone where the family has its name.</summary>
    public static string Name(StairLookalike g)
    {
        ArgumentNullException.ThrowIfNull(g);
        return string.IsNullOrWhiteSpace(g.Family) || g.Family == g.Type ? g.Type : $"{g.Family}: {g.Type}";
    }

    /// <summary>A kind's second line: "26 · 1st floor, Basement".</summary>
    public static string Where(StairLookalike g)
    {
        ArgumentNullException.ThrowIfNull(g);
        return $"{g.Ids.Count.ToString(CultureInfo.InvariantCulture)} · {string.Join(", ", g.Levels)}";
    }

    /// <summary>The generic models in the design checked that stop the stairs being read, by family and type, those
    /// left unticked first, then the most numerous: every generic model <see cref="StairReader.Blockers(RevitModel)"/>
    /// lists (not inside its window or door, not cleared already, not Gordium's own grade marker). Empty when the model's
    /// inside wasn't read or none does.</summary>
    public static IReadOnlyList<StairLookalike> Of(RevitModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (model.Interior is not { } records)
            return [];
        return records.StairCandidates.Where(c => Listed(model, c))
            .GroupBy(c => (Family: c.Family ?? "", Type: c.Name ?? "(no name)"))
            .Select(g =>
            {
                var all = g.ToList();
                var why = NameLooksLike(g.Key.Family, g.Key.Type) ?? all.Select(ShapeLooksLike).FirstOrDefault(w => w is not null);
                var levels = all.Select(c => string.IsNullOrWhiteSpace(c.Level) ? "no level" : c.Level!).Distinct(StringComparer.Ordinal).ToList();
                return new StairLookalike(g.Key.Family, g.Key.Type, all.Select(c => c.UniqueId).ToList(), levels, why);
            })
            .OrderBy(g => g.LooksLike is null).ThenByDescending(g => g.Ids.Count).ThenBy(Name, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Whether a candidate is one of the list's: a generic model in the design checked that stops the stairs
    /// (as <see cref="StairReader.Blockers(RevitModel)"/> counts it).</summary>
    private static bool Listed(RevitModel model, StairCandidate c) =>
        c.BuiltInCategory == "OST_GenericModel" && SiteReader.InDesignChecked(model, c.PhaseDemolished, c.DesignOption)
        && !StairReader.InsideWindowOrDoor(c) && !StairReader.ClearedByArchitect(c) && !c.GradeMarker && !StairReader.IsRevitStairKind(c);

    /// <summary>What else stops the stairs being read with every listed generic model marked: the tick not Yes, an
    /// element in Stairs or Railings that isn't Revit's own, a closed workset, a link (StairReader.NotRead's lines, the
    /// list's own left out). Empty when nothing else does.</summary>
    public static IReadOnlyList<string> AlsoStopping(RevitModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (model.Interior is null)
            return [];
        var why = new List<string>();
        if (MarkReading.AllStairs(model) is not true)
            why.Add($"{Marks.AllStairs.Name} is {(MarkReading.AllStairs(model) is false ? "No" : "not set")} on Project Information");
        why.AddRange(StairReader.Blockers(model, c => Listed(model, c)));
        return why;
    }

    /// <summary>Why a family's or type's name says it may be a stair ("its name says Step"), or null.</summary>
    public static string? NameLooksLike(string? family, string? type)
    {
        foreach (var name in new[] { family, type })
        {
            if (string.IsNullOrWhiteSpace(name))
                continue;
            if (StairWords.FirstOrDefault(w => name.Contains(w, StringComparison.OrdinalIgnoreCase)) is { } word)
                return $"its name says \"{word}\"";
        }
        return null;
    }

    /// <summary>Why a generic model's shape may be a stair, or null: its geometry couldn't be read (so it can't be told),
    /// or two of its flat tops stand a step apart (<see cref="LeastRise"/> to <see cref="MostRise"/> in height) and step
    /// along (their middles in plan at least <see cref="Along"/> apart): treads, a step, a ladder's flat rungs. Tops at one
    /// height are taken together (a tread drawn as several faces). Shelves stacked one over another don't step along.</summary>
    public static string? ShapeLooksLike(StairCandidate c)
    {
        ArgumentNullException.ThrowIfNull(c);
        if (!c.ShapeLooked)
            return null;
        if (c.Tops is not { } tops)
            return "its shape couldn't be read, so Gordium can't tell";
        var levels = new List<(double Z, double MinX, double MinY, double MaxX, double MaxY)>();
        foreach (var t in tops.OrderBy(t => t.Z))
        {
            if (levels.Count > 0 && t.Z - levels[^1].Z <= InteriorReader.Sixteenth)
            {
                var l = levels[^1];
                levels[^1] = (l.Z, Math.Min(l.MinX, t.MinX), Math.Min(l.MinY, t.MinY), Math.Max(l.MaxX, t.MaxX), Math.Max(l.MaxY, t.MaxY));
            }
            else
                levels.Add((t.Z, t.MinX, t.MinY, t.MaxX, t.MaxY));
        }
        for (var i = 0; i < levels.Count; i++)
            for (var j = i + 1; j < levels.Count; j++)
            {
                var rise = levels[j].Z - levels[i].Z;
                if (rise < LeastRise || rise > MostRise)
                    continue;
                double dx = (levels[j].MinX + levels[j].MaxX - levels[i].MinX - levels[i].MaxX) / 2,
                       dy = (levels[j].MinY + levels[j].MaxY - levels[i].MinY - levels[i].MaxY) / 2;
                if (Math.Sqrt(dx * dx + dy * dy) >= Along)
                    return "its flat tops step up like treads";
            }
        return null;
    }

    /// <summary>What the confirm writes: <c>Gordium: Not a stair</c> Yes on every element of each kind shown and ticked
    /// (<paramref name="ticked"/>, by its index in <paramref name="shown"/>), each element once. Never an element the
    /// list didn't show.</summary>
    public static IReadOnlyList<MarkWrite> Writes(IReadOnlyList<StairLookalike> shown, IEnumerable<int> ticked)
    {
        ArgumentNullException.ThrowIfNull(shown);
        ArgumentNullException.ThrowIfNull(ticked);
        var writes = new List<MarkWrite>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var i in ticked.Distinct().Order())
        {
            if (i < 0 || i >= shown.Count)
                continue;
            foreach (var id in shown[i].Ids.Where(seen.Add))
                writes.Add(new MarkWrite(id, false, Marks.NotAStair, new MarkValue(true, 1), $"Generic model {Name(shown[i])}"));
        }
        return writes;
    }

    /// <summary>What the pane says when Revit didn't take every write: what was marked, if anything (one Ctrl+Z undoes
    /// it), what wasn't and that nothing was checked.</summary>
    public static string NotWritten(IReadOnlyList<string> refused, int applied, string status)
    {
        ArgumentNullException.ThrowIfNull(refused);
        var done = applied > 0 && status == "Committed";
        var why = refused.Count > 0 ? string.Join("; ", refused.Take(5)) + (refused.Count > 5 ? $"; and {refused.Count - 5} more" : "")
                                    : $"Revit didn't take the change ({status})";
        return done
            ? $"Marked {Count(applied, "generic model")} Not a stair (Ctrl+Z undoes it); these weren't: {why}. Nothing was checked."
            : $"No generic model was marked, so nothing was checked: {why}.";
    }

    /// <summary>What the pane says once every write is taken.</summary>
    public static string Written(int applied) =>
        $"Marked {Count(applied, "generic model")} Not a stair (Ctrl+Z undoes it). Checking again.";

    private static string Count(int n, string what) =>
        n == 1 ? $"1 {what}" : $"{n.ToString(CultureInfo.InvariantCulture)} {what}s";
}
