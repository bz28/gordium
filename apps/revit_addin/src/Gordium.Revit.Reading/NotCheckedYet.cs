namespace Gordium.Revit.Reading;

/// <summary>One section of "For you to check against the code's words" (plan A5): its rules Gordium leaves to the architect to check
/// against the code's words (nothing asked, no call to make), each rule in exactly one section line, and every open place
/// of them, which the line's "Done, I checked it" ticks together.</summary>
/// <param name="Key">The line's key in the list.</param>
/// <param name="Book">The code book it is in.</param>
/// <param name="Chapter">Its chapter's title ("Chapter 10 Means of Egress"), or the book's where it sits under none.</param>
/// <param name="Title">The section's title ("1010 Doors, Gates and Turnstiles").</param>
/// <param name="Rules">Its rules, in the code's order.</param>
/// <param name="Places">Every open place of those rules (<see cref="RuleWork.ByHandPlaces"/>), wherever each sits.</param>
public sealed record HandSection(string Key, string Book, string Chapter, string Title, IReadOnlyList<string> Rules, IReadOnlyList<ResultRow> Places);

/// <summary>The folded section at the list's foot (plan A5): "For you to check against the code's words · 36 sections, 221 rules".</summary>
public sealed record NotCheckedYetEntry(string Key, bool Open, int Sections, int Rules, int Done) : ListEntry;

/// <summary>One section's line in the fold: its title, its rules' count and its "Done, I checked it" tick.</summary>
public sealed record HandSectionEntry(HandSection Section, bool Done, bool Stale) : ListEntry;

/// <summary>
/// "For you to check against the code's words" (plan A5, Ben approved 2026-12-15): the rules Gordium leaves to the architect to check
/// against the code's words alone (in review, nothing asked of the architect and no call to make: "confirm" only) leave the
/// verdict's line and the filter buttons, and are listed once, at the list's foot, folded: by chapter in the code's order,
/// one line per section, each with the existing "Done, I checked it" tick (<see cref="HandChecks"/>), which ticks every
/// open place of the section's rules. They are still open: the verdict never takes them (never Complies while one is
/// open), a tick never makes a rule pass, and the code-book tree above still lists them where they are.
/// </summary>
public static class NotCheckedYet
{
    public const string Key = "nocheck";

    /// <summary>The fold's words: "For you to check against the code's words · 36 sections, 221 rules", with "· 6 done" once ticked.</summary>
    public static string Words(NotCheckedYetEntry e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return $"For you to check against the code's words · {e.Sections} section{(e.Sections == 1 ? "" : "s")}, {RuleCounts.RulesWords(e.Rules)}"
               + (e.Done > 0 ? $" · {e.Done} done" : "");
    }

    /// <summary>Said under the fold's words.</summary>
    public const string Sub = "Gordium has these rules but leaves each to you. A tick is your own check: it never makes a rule pass.";

    /// <summary>A section line's words: "1010 Doors, Gates and Turnstiles · 4 rules".</summary>
    public static string LineWords(HandSection s) =>
        $"{(s ?? throw new ArgumentNullException(nameof(s))).Title} · {RuleCounts.RulesWords(s.Rules.Count)}";

    /// <summary>The rules to check by hand with no call to make: <see cref="RuleWork.ByHand"/> less every rule a place of
    /// which asks a call of the architect (<see cref="Job.YourCall"/>: those are things to do, plan A4).</summary>
    public static IReadOnlySet<string> Rules(ResultViewsModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        // the calls whatever is ticked (PaneJobs.CallRules): a call ticked done is still a call, never moved down here
        var calls = PaneJobs.CallRules(model);
        return model.Work.ByHand.Where(r => !calls.Contains(r)).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>The section lines: each rule of <see cref="Rules"/> in the first section (in the code's order) holding a
    /// place of it, so every such rule is in exactly one line; by chapter, in the code's order. A rule found in no section
    /// (no place under the code books) is in a last line of its own book, never dropped.</summary>
    public static IReadOnlyList<HandSection> Sections(ResultViewsModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var rules = Rules(model);
        var placed = new HashSet<string>(StringComparer.Ordinal);
        var sections = new List<HandSection>();
        void Walk(CodeNode n, string book, string chapter, string key)
        {
            var here = n.Level == CodeLevel.Chapter ? Name(n) : chapter;
            // a section: the deepest node holding rows of its own or rule nodes (a rule node's rows are its section's)
            var mine = n.Rows.Concat(n.Children.Where(c => c.Level == CodeLevel.Rule).SelectMany(c => c.Rows))
                        .Select(r => r.RuleKey).Where(r => rules.Contains(r) && placed.Add(r)).Distinct(StringComparer.Ordinal).ToList();
            if (mine.Count > 0)
                sections.Add(new HandSection(key, book, here, n.Level == CodeLevel.Document ? book : Name(n), mine, Places(model.Work, mine)));
            for (var i = 0; i < n.Children.Count; i++)
                if (n.Children[i].Level != CodeLevel.Rule)
                    Walk(n.Children[i], book, here, key + "/" + i.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        for (var i = 0; i < model.Code.Count; i++)
            Walk(model.Code[i], model.Code[i].Title, model.Code[i].Title, Key + ":" + i.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var left = rules.Where(r => !placed.Contains(r)).Order(StringComparer.Ordinal).ToList();
        if (left.Count > 0)
            sections.Add(new HandSection(Key + ":other", "Other results", "Other results", "Other results", left, Places(model.Work, left)));
        return sections;
    }

    private static string Name(CodeNode n) => string.IsNullOrWhiteSpace(n.Number) ? n.Title : $"{n.Number} {n.Title}";

    private static List<ResultRow> Places(RuleWork work, IEnumerable<string> rules) =>
        rules.SelectMany(r => work.ByHandPlaces.TryGetValue(r, out var p) ? p : []).ToList();

    /// <summary>Whether every place of a section's rules is ticked (a section with none open is never done).</summary>
    public static bool Done(HandSection s, HandChecks? checks) =>
        checks is not null && (s ?? throw new ArgumentNullException(nameof(s))).Places.Count > 0 && s.Places.All(checks.Has);

    /// <summary>The fold and, opened, each chapter's heading and its sections' lines (none when nothing is to check).</summary>
    internal static void Entries(List<ListEntry> entries, ResultViewsModel model, IReadOnlySet<string> open,
                                 HandChecks? checks, bool stale)
    {
        var sections = Sections(model);
        if (sections.Count == 0)
            return;
        var done = HandChecks.DoneRules(model.Work, checks);
        var rules = sections.Sum(s => s.Rules.Count);
        var isOpen = open.Contains(Key);
        entries.Add(new NotCheckedYetEntry(Key, isOpen, sections.Count, rules, sections.Sum(s => s.Rules.Count(done.Contains))));
        if (!isOpen)
            return;
        // the sections ticked done, folded in "Checked by you (N)" at the fold's end (GOD-12 item 2b); the rest as before
        var left = sections.Where(s => !Done(s, checks)).ToList();
        var ticked = sections.Where(s => Done(s, checks)).ToList();
        void Lines(IEnumerable<HandSection> list, string suffix, bool done)
        {
            string? chapter = null;
            foreach (var s in list)
            {
                if ((s.Book + "\u001f" + s.Chapter) != chapter)
                {
                    chapter = s.Book + "\u001f" + s.Chapter;
                    entries.Add(new ListSubheading(s.Key + ":ch" + suffix, s.Chapter == s.Book ? s.Book : $"{s.Chapter} · {s.Book}",
                                                   stale ? PanelStatus.Stale : PanelStatus.NotApplicable));
                }
                entries.Add(new HandSectionEntry(s, done, stale));
            }
        }
        Lines(left, "", false);
        if (ticked.Count == 0)
            return;
        var groupKey = CheckedByYou.KeyOf(Key);
        var groupOpen = open.Contains(groupKey);
        entries.Add(new CheckedByYouEntry(groupKey, ticked.Count, ticked.Select(s => s.Key).ToHashSet(StringComparer.Ordinal), groupOpen, 0, stale, "section"));
        if (groupOpen)
            Lines(ticked, CheckedByYou.Suffix, true);
    }

}
