namespace Gordium.Revit.Reading;

/// <summary>One law section's rules to check by hand (GOD-20): the rules Gordium leaves to the architect to check against
/// the code's words (<see cref="HandSections.Rules"/>) placed in it, and every open place of them, which its "I checked
/// this section" ticks together.</summary>
/// <param name="Key">The section's own key (its place in the code books: book, chapter, section indexes).</param>
/// <param name="Title">The section's title ("1010 Doors, Gates and Turnstiles").</param>
/// <param name="Rules">Its rules, in the code's order, each in exactly one section.</param>
/// <param name="Places">Every open place of those rules (<see cref="RuleWork.ByHandPlaces"/>), wherever each sits.</param>
public sealed record HandSection(string Key, string Title, IReadOnlyList<string> Rules, IReadOnlyList<ResultRow> Places);

/// <summary>A section's "I checked the by-hand rules here" under Architect review, at the head of its opened section in the tree.</summary>
/// <param name="Key">Its key in the list (the section node's key and <see cref="HandSections.Suffix"/>).</param>
/// <param name="Section">The section's rules and places.</param>
/// <param name="Depth">How deep it sits (the section's rows' depth).</param>
/// <param name="Done">Every place of every rule of the section ticked.</param>
/// <param name="Stale">The results are out of date: it can't be ticked then.</param>
public sealed record HandSectionTickEntry(string Key, HandSection Section, int Depth, bool Done, bool Stale) : ListEntry;

/// <summary>
/// The rules to check by hand, by law section (GOD-20, Gordium's default chosen while working autonomously at Ben's request, 2026-12-19):
/// under Architect review each section that holds any shows one "I checked the by-hand rules here" tick, which ticks every open
/// place of exactly its rules (each place's own "Reviewed" fingerprint, <see cref="HandChecks"/>: a place whose
/// result later changes, a fail among them, drops its tick, never carried over), and each rule keeps its own tick too.
/// Architect review counts such a section once ("36 sections to check by hand"), done once every place of its rules is
/// ticked; every other item (a call to make, an open question) one each. Which rules and which section come from the
/// checker's own fields: the rule's verdict and asks (<see cref="RuleWork.ByHand"/>, <see cref="FixKind.Decide"/>) and
/// the section the code books place it in; never a rule's or an element's name. Nothing here moves a status: a tick is
/// the architect's own check and never makes a rule pass.
/// </summary>
public static class HandSections
{
    /// <summary>The suffix of a section tick's key in the list.</summary>
    public const string Suffix = "|handtick";

    /// <summary>The tick's words without its count (where a count can't be said: a check's message, a comment). It ticks
    /// only the section's rules to check by hand, never the whole section: a call or an open question the same section
    /// lists stays open (review round 5 of GOD-20: 16 of the four-unit's 33 sections list one).</summary>
    public const string TickWords = "I reviewed the rules here";

    /// <summary>"4 rules", "1 rule": the section's rules to review against the code's words (GOD-30: "review", never "by
    /// hand", in what the architect reads).</summary>
    private static string ByHandRules(HandSection s)
    {
        var n = (s ?? throw new ArgumentNullException(nameof(s))).Rules.Count;
        return n == 1 ? "1 rule" : $"{n} rules";
    }

    /// <summary>The tick's words with its rules' count: "I reviewed the 4 rules here".</summary>
    public static string Words(HandSection s) => $"I reviewed the {ByHandRules(s)} here";

    /// <summary>The tick's hover: what it ticks (only the section's rules to check against the code's words, counted),
    /// what it leaves open (the section's calls and open questions), and that it never makes a rule pass.</summary>
    public static string Tip(HandSection s)
    {
        var n = (s ?? throw new ArgumentNullException(nameof(s))).Rules.Count;
        return $"Ticks only the {RuleCounts.RulesWords(n)} here that you review against the code's words. Calls and open "
               + "questions in this section stay open. Kept in this Revit project; Reviewed never makes a rule pass.";
    }

    /// <summary>The tick's name for a screen reader: "I reviewed the 4 rules in 1010 Doors, Gates and Turnstiles"
    /// (its count and section; its ticked state the box says itself).</summary>
    public static string Name(HandSection s) =>
        $"I reviewed the {ByHandRules(s)} in {(s ?? throw new ArgumentNullException(nameof(s))).Title}";

    /// <summary>What a screen reader says of the list's line: its <see cref="Name"/>, then whether it is done or out of
    /// date ("I reviewed the 4 rules in 1010 Doors, reviewed by you, still open").</summary>
    public static string Spoken(HandSectionTickEntry e) =>
        Name((e ?? throw new ArgumentNullException(nameof(e))).Section)
        + (e.Done ? ", reviewed by you, still open" : "") + (e.Stale ? ", out of date" : "");

    /// <summary>The rules with a call for the architect to make (a <see cref="FixKind.Decide"/> ask on a place in review), or
    /// an open question about the law (<see cref="FixKind.OpenQuestion"/>: since GOD-121 its rule is Architect review's, as
    /// GOD-20 filed it, never one to check by hand in a section):
    /// each is an item of its own under Architect review, in no section, so a section's tick never ticks it. It is done
    /// only once each of its places is ticked "Reviewed" on its own, and a tick given before its call came up
    /// never counts: the call is in that place's fingerprint (<see cref="HandChecks.KeyOf"/>, review round 5).</summary>
    public static IReadOnlySet<string> CallRules(ResultViewsModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var work = model.Work;
        var rules = new HashSet<string>(StringComparer.Ordinal);
        if (!work.Told)
            return rules;
        foreach (var g in model.WholeFix ?? model.Fix)
            foreach (var c in g.Cards.Where(c => c.Kind is FixKind.Decide or FixKind.OpenQuestion))
                foreach (var r in c.Rows.Where(r => r.Verdict == Gordium.Worker.Verdict.NeedsReview && !work.LawsDown.Contains(r.RuleKey)))
                    if (work.ByHand.Contains(r.RuleKey))
                        rules.Add(r.RuleKey);
        return rules;
    }

    /// <summary>The rules to check against the code's words (what plan A5's section listed): <see cref="RuleWork.ByHand"/>
    /// less <see cref="CallRules"/>.</summary>
    public static IReadOnlySet<string> Rules(ResultViewsModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var calls = CallRules(model);
        return model.Work.ByHand.Where(r => !calls.Contains(r)).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Each section holding a place of a rule of <see cref="Rules"/>, by its node in the code books (the deepest
    /// node with rows of its own or rule nodes: a rule node's rows are its section's); each rule in the first such section
    /// in the code's order, so in exactly one. A rule found under no section (no place in the code books) is in a section
    /// of its own (<see cref="Sectioned.Other"/>), still counted, never dropped from the count; it has no tick, as its
    /// rows sit under no node of the tree (the code books' tree places every row, so none is found there:
    /// ArchitectReviewTests pins it).</summary>
    public static Sectioned Of(ResultViewsModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var rules = Rules(model);
        var placed = new HashSet<string>(StringComparer.Ordinal);
        var byNode = new Dictionary<CodeNode, HandSection>(ReferenceEqualityComparer.Instance);
        var byRule = new Dictionary<string, HandSection>(StringComparer.Ordinal);
        void Walk(CodeNode n, string key)
        {
            var mine = n.Rows.Concat(n.Children.Where(c => c.Level == CodeLevel.Rule).SelectMany(c => c.Rows))
                        .Select(r => r.RuleKey).Where(r => rules.Contains(r) && placed.Add(r)).Distinct(StringComparer.Ordinal).ToList();
            if (mine.Count > 0)
            {
                var s = new HandSection(key, string.IsNullOrWhiteSpace(n.Number) ? n.Title : $"{n.Number} {n.Title}", mine, Places(model.Work, mine));
                byNode[n] = s;
                foreach (var r in mine)
                    byRule[r] = s;
            }
            for (var i = 0; i < n.Children.Count; i++)
                if (n.Children[i].Level != CodeLevel.Rule)
                    Walk(n.Children[i], key + "/" + i.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        for (var i = 0; i < model.Code.Count; i++)
            Walk(model.Code[i], "hand:" + i.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var left = rules.Where(r => !placed.Contains(r)).Order(StringComparer.Ordinal).ToList();
        HandSection? other = null;
        if (left.Count > 0)
        {
            other = new HandSection("hand:other", "Other results", left, Places(model.Work, left));
            foreach (var r in left)
                byRule[r] = other;
        }
        return new Sectioned(byNode, byRule, other);
    }

    private static List<ResultRow> Places(RuleWork work, IEnumerable<string> rules) =>
        rules.SelectMany(r => work.ByHandPlaces.TryGetValue(r, out var p) ? p : []).ToList();

    /// <summary>Whether every place of a section's rules is ticked (a section with none open is never done).</summary>
    public static bool Done(HandSection s, HandChecks? checks) =>
        checks is not null && (s ?? throw new ArgumentNullException(nameof(s))).Places.Count > 0 && s.Places.All(checks.Has);

    /// <summary>The sections: by node in the code books, by rule, and the one of rules under none.</summary>
    public sealed record Sectioned(IReadOnlyDictionary<CodeNode, HandSection> ByNode, IReadOnlyDictionary<string, HandSection> ByRule,
                                   HandSection? Other)
    {
        /// <summary>Every section, each once, in the code's order (the other last).</summary>
        public IReadOnlyList<HandSection> All => [.. ByNode.Values.OrderBy(s => s.Key, KeyOrder.Instance), .. Other is null ? [] : new[] { Other }];
    }

    /// <summary>Section keys in the code's order (their indexes compared as numbers).</summary>
    private sealed class KeyOrder : IComparer<string>
    {
        public static KeyOrder Instance { get; } = new();

        public int Compare(string? x, string? y)
        {
            var a = (x ?? "").Split(':', '/');
            var b = (y ?? "").Split(':', '/');
            for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
            {
                var c = int.TryParse(a[i], out var p) && int.TryParse(b[i], out var q) ? p.CompareTo(q) : string.CompareOrdinal(a[i], b[i]);
                if (c != 0)
                    return c;
            }
            return a.Length.CompareTo(b.Length);
        }
    }
}
