using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Gordium.Worker;

namespace Gordium.Revit.Reading;

/// <summary>A rule's repeated results with one cause, drawn as one row (GOD-17, Ben approved 2026-12-17: "one row per
/// problem, not per object"): its status, how many and of what ("✕ Fail · 2 stair runs"), the rule and the cause once,
/// the worst case for fails, and its results under it when opened, each with its own Show in model.</summary>
/// <param name="Key">Its key in the tree: its section's or rule line's key, its rule, status, job and cause.</param>
/// <param name="Status">Its results' one status (a group never mixes two: a fail is never folded behind anything else).</param>
/// <param name="Ask">The job its results ask (the same job each), or null.</param>
/// <param name="Rows">Its results, in the tree's order (two or more).</param>
public sealed record IssueGroup(string Key, RowStatus Status, Job? Ask, IReadOnlyList<ResultRow> Rows)
{
    /// <summary>What the group is split by (its rule's fixed_on: a Revit type, or a level), or null where its rule says
    /// neither or the fact isn't read (one group, as before).</summary>
    public GroupSplit? Split { get; init; }

    /// <summary>Its results' fixes are all limits of Gordium's own (GOD-18): said "Gordium can't measure this yet".</summary>
    public bool Limit { get; init; }

    /// <summary>Why its results aren't checked (<see cref="TreeMark.Why"/>: doesn't apply, met as stated, a law that didn't
    /// run), the same for each (the group's key holds it), or null: its line says it as its rows do (GOD-121).</summary>
    public string? Why { get; init; }

    /// <summary>"2 stair runs", "25 doors": how many, and of what (its rule's part, <see cref="IssueGroups.Noun"/>).</summary>
    public string CountWords => IssueGroups.Count(Rows.Count, Rows[0].Part);

    /// <summary>The rule, as its results' names say it after their place ("Riser height ... (BCNYS 1011.5.2)").</summary>
    public string RuleName => ResultViews.RuleOf(Rows) ?? ResultViews.RuleNames(Rows)[0];

    /// <summary>The cause, once: the first result's reason with its own place set aside (<see cref="IssueGroups.CauseWords"/>);
    /// for a fail, the worst result's figures ("worst 7.5 in, needs ≤ 7 in").
    /// A pass under every reading says no figures here: each of its results has its own (<see cref="IssueGroups.WithoutSpan"/>).</summary>
    public string? Cause => IssueGroups.SaysMore(Status == RowStatus.Fail ? IssueGroups.WorstWords(Worst)
                                                 : IssueGroups.WithoutSpan(IssueGroups.CauseWords(Rows[0])), RuleName);

    /// <summary>The result farthest from its limit (its bar's shortfall), else the first: what a fail group says.</summary>
    public ResultRow Worst => Rows.MaxBy(IssueGroups.Shortfall) ?? Rows[0];

    /// <summary>Every element its results name, each once, in order: what "Select all N in model" selects.</summary>
    public IReadOnlyList<string> Elements => [.. Rows.SelectMany(r => r.Elements).Distinct(StringComparer.Ordinal)];

    /// <summary>Its results' ids: what the way to a result looks for (a folded group holding it is opened).</summary>
    public IReadOnlySet<string> Holds => Rows.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
}

/// <summary>A group in the tree: its line (folded: status and count, rule, cause, Show N, Select all N), opened by its key.</summary>
public sealed record IssueGroupEntry(IssueGroup Group, bool Open, PanelStatus Status) : ListEntry
{
    /// <summary>Its status and depth in the tree.</summary>
    public required TreeMark Mark { get; init; }

    public string Key => Group.Key;
}

/// <summary>
/// Grouping a rule's repeated results (GOD-17; docs/decisions/2026-12-17_group_repeated_results.md). Results are one group
/// when they are of one rule, have one status in the pane and ask one job, and say one cause once each one's own place
/// is set aside (<see cref="CauseKey"/>). A group of one is its row, as before. Only how rows are drawn changes: every
/// result is listed in exactly one group or as its own row, with its own status; no count, filter, verdict or job reads a
/// group. Revit-free and tested (IssueGroupsTests).
/// </summary>
public static class IssueGroups
{
    /// <summary>The key's start: an issue group's key is its place in the tree (a section's or rule line's key) and this.</summary>
    public const string Prefix = "|issue:";

    // an element's UniqueId (a GUID and its element id), as a reason lists the elements it names (PaneJobs's)
    private static readonly Regex UniqueIds = new(@"[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}-[0-9a-f]{8}",
                                                  RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    // a number, as a reason says one: "7.5", "1/3", "36\"", "2'-6\"", "101-1"
    private static readonly Regex Numbers = new(@"\d+(?:[.,/]\d+)*", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private static readonly Regex Spaces = new(@"\s+", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>A result's place: its name before the rule's (" · "), "Level 1 › BEDROOM 1 (101-1)"; "" for a result
    /// whose name is its rule's alone.</summary>
    public static string PlaceOf(ResultRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var at = row.Name.LastIndexOf(" · ", StringComparison.Ordinal);
        return at < 0 ? "" : row.Name[..at].Trim();
    }

    /// <summary>A result's words with its own place set aside: the reason's lead "place: " taken out, then its whole place
    /// and its object's name (the place's last part) said as <paramref name="self"/> ("this door"), any other part of it
    /// (its level) as <paramref name="level"/>.</summary>
    private static string WithoutPlace(ResultRow row, string text, string self, string level)
    {
        var place = PlaceOf(row);
        if (place.Length == 0)
            return text;
        if (text.StartsWith(place + ":", StringComparison.Ordinal))
            text = text[(place.Length + 1)..];
        var parts = place.Split(" › ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        text = text.Replace(place, self, StringComparison.Ordinal);
        if (parts.Length > 0 && parts[^1].Length > 0)
            text = text.Replace(parts[^1], self, StringComparison.Ordinal);
        foreach (var part in parts[..^1].Where(p => p.Length > 0).OrderByDescending(p => p.Length))
            text = text.Replace(part, level, StringComparison.Ordinal);
        return text;
    }

    // a run of element ids a reason lists ("…-0005bafa, …-0005bafd, …-0005baff"), said as one "…"
    private static readonly Regex IdRuns = new(@"[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}-[0-9a-f]{8}(?:,\s*(?:and\s+|or\s+)?[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}-[0-9a-f]{8})*",
                                               RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>What a result says, as its cause: its reason, else its figures, else its verdict's words.</summary>
    private static string Said(ResultRow row) => row.Reason is { Length: > 0 } r ? r : row.Figures is { Length: > 0 } f ? f : row.VerdictWords;

    /// <summary>A result's cause, for telling causes apart: what it says, its own place, the elements' ids it lists and its
    /// numbers set aside ("riser height 7.5 in, needs ≤ 7 in" and "… 7.6 in …" are one cause; another reason is another).</summary>
    public static string CauseKey(ResultRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var text = IdRuns.Replace(WithoutPlace(row, Said(row), "#", "#"), "#");
        return Spaces.Replace(Numbers.Replace(text, "#"), " ").Trim();
    }

    /// <summary>A group's cause in words: what its first result says, its own place set aside. A reason of what wasn't
    /// measured ("door occupant load not measured: …; door swings with egress not measured: …") is said by those heads,
    /// "door occupant load not measured · door swings with egress not measured" (each result's own why is on its page);
    /// any other reason whole, its object said "this door" and the element ids it lists as "…". Null where it says
    /// nothing beyond its verdict.</summary>
    public static string? CauseWords(ResultRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.Reason is not { Length: > 0 } && row.Figures is not { Length: > 0 })
            return null;
        var text = WithoutPlace(row, Said(row), "this " + Noun(row.Part).One, "its level");
        text = Spaces.Replace(IdRuns.Replace(text, "…"), " ").Trim().TrimStart(':', ' ').Trim();
        var heads = text.Split("; ").Select(p => p.IndexOf(NotMeasured, StringComparison.Ordinal) is var at and > 0
                                                ? p[..(at + NotMeasured.Length - 1)].Trim() : null).ToList();
        if (heads.Count > 0 && heads.All(h => h is { Length: > 0 }))
            return string.Join(" · ", heads.Distinct(StringComparer.Ordinal));
        return text.Length == 0 ? null : text;
    }

    // the checker's words for a measure it couldn't take: "<measure> not measured: <why>"
    private const string NotMeasured = " not measured:";

    // the figures a pass under every reading says after "complies" (the checker's each_part._span_said, GOD-134): one
    // result's, never the group's (the live eval of 2026-12-26, L1: 14 doors' line said D03's "4.01 to 9.9 occupants");
    // after a bare ":" (a pass the existing-building guard turned to review, existing_work._turned) the whole phrase goes
    private static readonly Regex Span = new(@"(?<head>complies|:) under every reading: (?:(?!\. |: )[^()])*?(?=\s*\(|\. |: |$)",
                                             RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>A group's cause without one result's figures under every reading ("complies under every reading: 3.3 to
    /// 9.1 occupants" said "complies under every reading"; "…(BCNYS 1010.1.2.1): under every reading: 3.3 to 9.1
    /// occupants", a turned pass's, said "…(BCNYS 1010.1.2.1)"); any other words as they are.</summary>
    public static string? WithoutSpan(string? cause) =>
        cause is null ? null : Span.Replace(cause, m => m.Groups["head"].Value == "complies" ? "complies under every reading" : "");

    /// <summary>A group's cause, or null where it only says the rule again (a result with no figures whose reason is the
    /// rule's own words: "Sprinkler system required: Group R (BCNYS 903.2.8)" drawn twice, the live eval of #518).</summary>
    public static string? SaysMore(string? cause, string rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        if (cause is null)
            return null;
        static string Bare(string s) => Spaces.Replace(s, " ").Trim().TrimEnd('.', ':', ' ');
        return string.Equals(Bare(cause), Bare(rule), StringComparison.OrdinalIgnoreCase) ? null : cause;
    }

    /// <summary>How far a result is from its limit: its bar's shortfall, else its first figure's against what it needs
    /// ("width 29 in, needs ≥ 32 in": 3); 0 for a result with neither, or within its limit.</summary>
    public static double Shortfall(ResultRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.Bar is { } bar)
            return bar.Side switch
            {
                LimitSide.AtMost => Math.Max(0, bar.Measured - bar.Limit),
                LimitSide.AtLeast => Math.Max(0, bar.Limit - bar.Measured),
                _ => Math.Abs(bar.Measured - bar.Limit),
            };
        // "<what> <got>, needs <≥|≤> <limit>", as the checker says a figure
        if (row.Figures is not { } f || FigureAgainst.Match(f) is not { Success: true } m
            || !double.TryParse(m.Groups["got"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var got)
            || !double.TryParse(m.Groups["need"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var need))
            return 0;
        return m.Groups["side"].Value is "≤" or "<" ? Math.Max(0, got - need) : Math.Max(0, need - got);
    }

    private static readonly Regex FigureAgainst = new(@"(?<got>-?\d+(?:\.\d+)?)[^,]*, needs (?<side>[≥≤<>]) (?<need>-?\d+(?:\.\d+)?)",
                                                      RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>A fail group's worst case: "worst 7.5 in, needs ≤ 7 in" (the worst result's figures), or its cause where it
    /// states none.</summary>
    public static string? WorstWords(ResultRow worst)
    {
        ArgumentNullException.ThrowIfNull(worst);
        return worst.Figures is { Length: > 0 } f ? "worst " + StripLead(f) : CauseWords(worst);
    }

    // a figure said with its measure first ("riser height 7.5 in, needs ≤ 7 in"): "7.5 in, needs ≤ 7 in" after "worst"
    private static string StripLead(string figures)
    {
        var at = figures.IndexOfAny("0123456789".ToCharArray());
        return at > 0 && !figures[..at].Contains(',', StringComparison.Ordinal) ? figures[at..] : figures;
    }

    /// <summary>What a part kind's results are called, one and many ("door", "doors"): the checker's part (a rule's
    /// for_each); "result" for a rule of no part or a part this doesn't name.</summary>
    public static (string One, string Many) Noun(string? part) => part switch
    {
        "means_of_egress_door" or "egress_door" or "exterior_door" => ("door", "doors"),
        "window" => ("window", "windows"),
        "emergency_escape_opening" => ("escape opening", "escape openings"),
        "stair" => ("stair run", "stair runs"),
        "handrail" => ("handrail", "handrails"),
        "open_side" => ("open side", "open sides"),
        "ramp" => ("ramp", "ramps"),
        "alternating_tread_device" => ("alternating tread device", "alternating tread devices"),
        "ships_ladder" => ("ship's ladder", "ship's ladders"),
        "space" => ("room", "rooms"),
        "sleeping_room" => ("bedroom", "bedrooms"),
        "corridor" => ("corridor", "corridors"),
        // a "story" part is one of the model's levels (a slab or a patio level among them), never a count of stories
        // (live eval of #518: "16 stories" on a two-story restaurant)
        "story" => ("level", "levels"),
        "basement" => ("basement", "basements"),
        "sleeping_loft" => ("sleeping loft", "sleeping lofts"),
        _ => ("result", "results"),
    };

    /// <summary>"2 stair runs", "1 door".</summary>
    public static string Count(int n, string? part)
    {
        var (one, many) = Noun(part);
        return n.ToString(CultureInfo.InvariantCulture) + " " + (n == 1 ? one : many);
    }

    /// <summary>"✕ Fail · 2 stair runs": a group's status (its job's word where it asks one) and count.</summary>
    public static string Head(IssueGroup g, bool stale)
    {
        ArgumentNullException.ThrowIfNull(g);
        // its why too: a group of places that don't apply says "○ Doesn't apply", never "– Not checked" (GOD-121, review round 1)
        var mark = new TreeMark(g.Status, null, 0, g.Why) { Ask = g.Ask, Limit = g.Limit };
        return PaneTree.StatusText(mark, stale) + " · " + g.CountWords + (g.Split is { By: SplitBy.Level } s ? " · " + s.Name : "");
    }

    /// <summary>A type group's type: "Type: Single-Flush: 36\" x 84\"".</summary>
    public static string? TypeWords(IssueGroup g) => g?.Split is { By: SplitBy.Type } s ? "Type: " + s.Name : null;

    /// <summary>How far editing a type group's type reaches: "this type: 40 doors · 18 here" (every instance in the model
    /// changes, not only the ones here); null for a group not split by type, or a type not counted.</summary>
    public static string? ReachWords(IssueGroup g) =>
        g?.Split is { By: SplitBy.Type, TypeCount: > 0 } s ? $"this type: {Count(s.TypeCount, g.Rows[0].Part)} · {g.Rows.Count} here" : null;

    /// <summary>Edit type's hover: editing a type changes every instance of it in the model.</summary>
    public static string EditTypeTip(IssueGroup g) =>
        g?.Split is { By: SplitBy.Type } s
            ? $"Open Revit's Type Properties for {s.Name}. Editing the type changes every instance of it in the model"
              + (s.TypeCount > 0 ? $" ({Count(s.TypeCount, g.Rows[0].Part)}), not only the {g.Rows.Count} here." : ", not only these.")
            : "";

    /// <summary>"Edit type".</summary>
    public const string EditTypeWords = "Edit type";

    /// <summary>"Show 25" folded, "Hide" opened.</summary>
    public static string ShowWords(IssueGroup g, bool open) => open ? "Hide" : $"Show {g.Rows.Count}";

    /// <summary>"Select all 25 in model".</summary>
    public static string SelectWords(IssueGroup g) => $"Select all {g.Rows.Count} in model";

    /// <summary>A group as a screen reader says it: "Fail, 2 stair runs: Riser height … . worst 7.5 in, needs ≤ 7 in. folded".</summary>
    public static string Spoken(IssueGroupEntry e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var g = e.Group;
        var stale = e.Status == PanelStatus.Stale;
        var s = new StringBuilder(PaneTree.StatusText(e.Mark, stale)).Append(", ").Append(g.CountWords);
        if (g.Split is { By: SplitBy.Level } level)
            s.Append(", ").Append(level.Name);
        s.Append(": ").Append(g.RuleName);
        if (TypeWords(g) is { } type)
            s.Append(". ").Append(type).Append(ReachWords(g) is { } reach ? ", " + reach : "");
        if (g.Cause is { } cause)
            s.Append(". ").Append(cause);
        s.Append(e.Open ? ", open" : ", folded");
        if (g.Elements.Count > 0)
            s.Append(". Space: ").Append(SelectWords(g));
        if (g.Split is { By: SplitBy.Type, Element: not null })
            s.Append(". E: ").Append(EditTypeWords);
        return s.ToString();
    }

    /// <summary>A group's hover words.</summary>
    public const string Tip = "The same problem on each of these: one rule, one cause. Show lists each, with its own Show in model; " +
                              "Select all selects them together in Revit. Grouping never changes a result or a count.";

    /// <summary>A group's key: where it is drawn (<paramref name="scope"/>: its section's or rule line's key), its rule,
    /// status, job and cause, so it stays open while it is the same group.</summary>
    public static string KeyOf(string scope, string rule, RowStatus status, Job? ask, string cause) =>
        scope + Prefix + rule + "|" + status + "|" + (ask?.ToString() ?? "") + "|" + Fnv(cause);

    // a short, stable fingerprint of a cause (the same on every run: string.GetHashCode isn't)
    private static string Fnv(string s)
    {
        var h = 14695981039346656037UL;
        foreach (var b in Encoding.UTF8.GetBytes(s))
            h = (h ^ b) * 1099511628211UL;
        return h.ToString("x16", CultureInfo.InvariantCulture);
    }

    /// <summary>How a result's group splits (its rule's fixed_on, GOD-17): by its first element's Revit type for a rule
    /// fixed on the type, by its level for one fixed where it is placed (its element's level, else its place's first part,
    /// "Level 1 › …"); null where its rule says neither, or the fact isn't read (then not split).</summary>
    public static GroupSplit? SplitOf(ResultRow row, IReadOnlyDictionary<string, ElementFacts>? facts)
    {
        ArgumentNullException.ThrowIfNull(row);
        // by the element's own UniqueId: a row's elements already are (ResultText.Elements, GOD-230); UidOf again
        // leaves one as it is, and still maps a part id given here as the checker names it ("<uid> (window)")
        ElementFacts? Of(string uid) => facts is not null && facts.TryGetValue(ElementFacts.UidOf(uid), out var f) ? f : null;
        switch (row.FixedOn)
        {
            case "type":
                foreach (var uid in row.Elements)
                    if (Of(uid) is { TypeKey: { Length: > 0 }, TypeName: { Length: > 0 } name } f)
                        return new GroupSplit(SplitBy.Type, name, f.TypeCount, f.TypeElement ?? ElementFacts.UidOf(uid)) { Key = f.TypeKey };
                return null;
            case "placement":
                foreach (var uid in row.Elements)
                    if (Of(uid)?.Level is { Length: > 0 } level)
                        return new GroupSplit(SplitBy.Level, level);
                var parts = PlaceOf(row).Split(" › ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                return parts.Length > 1 ? new GroupSplit(SplitBy.Level, parts[0]) : null;
            default:
                return null;
        }
    }

    /// <summary>
    /// <paramref name="rows"/> as the tree draws them, in order: each run of results of one rule, status, job and cause one
    /// group (at its first result's place), split by type or level where its rule is fixed on one (<see cref="SplitOf"/>,
    /// from <paramref name="facts"/>), every other result its own row. <paramref name="mark"/> gives each result's mark
    /// (its status, job, and whether it is ticked done: a ticked result is never grouped, it goes to its section's
    /// "Reviewed by you"). Every result is in exactly one item.
    /// </summary>
    public static IReadOnlyList<(ResultRow? Row, IssueGroup? Group)> Of(IReadOnlyList<ResultRow> rows, Func<ResultRow, TreeMark> mark, string scope,
                                                                       IReadOnlyDictionary<string, ElementFacts>? facts = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(mark);
        var keys = new string?[rows.Count];
        var splits = new Dictionary<string, GroupSplit?>(StringComparer.Ordinal);
        var members = new Dictionary<string, List<ResultRow>>(StringComparer.Ordinal);
        for (var i = 0; i < rows.Count; i++)
        {
            var m = mark(rows[i]);
            if (m.Done == true)
                continue;
            var split = SplitOf(rows[i], facts);
            // a place that doesn't apply, met as stated or of a law that didn't run is grouped by that why too: its group
            // says it ("Doesn't apply"), never "Not checked" (GOD-121)
            var key = KeyOf(scope, rows[i].RuleKey, m.Status, m.Ask, CauseKey(rows[i])) + (m.Limit ? "|limit" : "")
                      + (m.Why is { } why ? "|why:" + Fnv(why) : "")
                      + (split is null ? "" : "|" + split.By + ":" + Fnv(split.Key ?? split.Name));
            keys[i] = key;
            splits.TryAdd(key, split);                 // its first result's (Edit type opens that element's type)
            if (!members.TryGetValue(key, out var list))
                members[key] = list = [];
            list.Add(rows[i]);
        }
        var drawn = new HashSet<string>(StringComparer.Ordinal);
        var items = new List<(ResultRow?, IssueGroup?)>();
        for (var i = 0; i < rows.Count; i++)
        {
            if (keys[i] is not { } key || members[key].Count < 2)
            {
                items.Add((rows[i], null));
                continue;
            }
            if (!drawn.Add(key))
                continue;
            var m = mark(rows[i]);
            items.Add((null, new IssueGroup(key, m.Status, m.Ask, members[key]) { Split = splits[key], Limit = m.Limit, Why = m.Why }));
        }
        return items;
    }
}
