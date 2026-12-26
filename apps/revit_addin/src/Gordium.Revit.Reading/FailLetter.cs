using System.Globalization;
using Gordium.Worker;

namespace Gordium.Revit.Reading;

// The Results tab's fails as a plan reviewer's comment letter (the pane redesign, design doc sections 8 and 9; Ben,
// 2026-12-20: "Fails form a numbered list like a plan reviewer's comment letter"): one numbered item per failing rule,
// in the code books' order and each book's section order, each saying what was measured, what the rule allows and how
// far off it is (in the rule's own unit, the checker's words), its section and its place, with Show. Book headings, and
// a book letter on each number ("Z1", "B2"), only when two or more books have fails. Revit-free and tested
// (FailLetterTests); the pane only draws these entries. Its safety rules:
//   1. every failing rule is an item (the letter's count is the verdict's "N fail", RuleWork.Fails), each once;
//   2. words only from the checker's own figures (its figure, its proposed and required, its how far): never a number
//      read out of a sentence, never a status word but the row's own;
//   3. a filter never hides a book silently: under a filter, each book it shows nothing of has a grey line saying so
//      and how many of its rules are under other filters (HiddenBookEntry).

/// <summary>A figure as a card says it: "worst " (several places), the measured value (drawn bold), the rest ("measured ·
/// ≥ 32 in needed") and how far off or the room to spare (drawn bold on a fail), each from the checker's own words.</summary>
public sealed record FigureSaid(string Lead, string Measured, string Rest, string? HowFar)
{
    /// <summary>The whole line: "29.5 in measured · ≥ 32 in needed · 2.5 in short".</summary>
    public string Words => Lead + Measured + Rest + (HowFar is { } h ? " · " + h : "");
}

/// <summary>One numbered fail: its number ("1", or "B2" when two books fail), its book, the rule's name, its figure
/// (or null: then <see cref="Figures"/> says what the checker said of it), its section, its place ("Level 3 › Door
/// D47", or "2 stair runs"), and every failing result of the rule (what Show selects).</summary>
public sealed record FailItem(string Number, string Book, string Name, FigureSaid? Figure, string? Figures, string? Section,
                              string? Place, IReadOnlyList<ResultRow> Rows)
{
    /// <summary>Every element its results name, each once (Show selects them all).</summary>
    public IReadOnlyList<string> Elements => [.. Rows.SelectMany(r => r.Elements).Distinct(StringComparer.Ordinal)];

    /// <summary>Show's words: "Show", or "Show 2" for a rule failing in several places.</summary>
    public string ShowWords => Rows.Count > 1 ? $"Show {Rows.Count.ToString(CultureInfo.InvariantCulture)}" : "Show";

    /// <summary>The line under the figure: "BCNYS 1010.1.1 · Level 3 › Door D47".</summary>
    public string Where => string.Join(" · ", new[] { Section, Place }.Where(w => !string.IsNullOrWhiteSpace(w)));
}

/// <summary>A book's heading over its fails ("City of Ithaca Zoning · 1 fail"), drawn only when two books fail.</summary>
public sealed record FailHeadEntry(string Book, int Count, bool Stale) : ListEntry
{
    public string Words => $"{Book} · {(Count == 1 ? "1 fail" : $"{Count.ToString(CultureInfo.InvariantCulture)} fail")}";
}

/// <summary>One numbered fail of the letter (<see cref="FailItem"/>).</summary>
public sealed record FailItemEntry(FailItem Fail, bool Stale) : ListEntry;

/// <summary>The Fail filter's one line where the letter has no item: "No rules fail.", or why a design that doesn't
/// comply has none to list (review round 1: never "No rules fail." under "Does not comply").</summary>
public sealed record NoFailsEntry(string Words, bool Stale) : ListEntry
{
    public const string NoneWords = "No rules fail.";

    /// <summary>The checker says the design does not comply, with no failing rule the pane can list.</summary>
    public const string CheckerWords = "No failing rule to list here, but the checker says the design does not comply: see Details.";

    /// <summary>The line's words: the fails in parts not shown said where any are (CheckSetsShown.OffFailsWords),
    /// the checker's own "does not comply" said where it says so, else "No rules fail.".</summary>
    public static string WordsFor(bool checkerFails, string? offFails) =>
        offFails is { Length: > 0 } off ? $"No failing rule shown here. {off}" : checkerFails ? CheckerWords : NoneWords;
}

/// <summary>The overline over the letter ("Fails, in section order") or over the tree ("By code book · counts are
/// rules": the tree counts rules, the filters tasks; Ben, 2026-12-20: each count labelled).</summary>
public sealed record OverlineEntry(string Words) : ListEntry
{
    public const string FailsWords = "Fails, in section order";
    public const string TreeWords = "By code book · counts are rules";
}

/// <summary>A book a filter shows nothing of, said in one grey line ("City of Ithaca Zoning: no fails · 14 rules under
/// other filters"), so a filter never hides a book silently (Ben, 2026-12-20).</summary>
public sealed record HiddenBookEntry(string Book, string Words, bool Stale) : ListEntry
{
    /// <summary>Zoning while it is off (GOD-109, <see cref="ZoningSwitch"/>): said as its one plain line, never as a book
    /// "Hidden" by the filter (nothing of it was checked).</summary>
    public bool ZoningOff { get; init; }

    /// <summary>Its law didn't run and nothing of it was checked (GOD-213): said "Not checked" with why, never "Hidden"
    /// (the filter hides nothing of it).</summary>
    public bool LawDown { get; init; }
}

public static class FailLetter
{
    /// <summary>Why a book's law didn't run where no line of it in the book says why (<see cref="PaneTree"/> finds
    /// none of the book's rows in <see cref="RuleWork.LawsDownWhy"/>).</summary>
    public const string LawDidntRun = "its rules didn't run on this check";

    /// <summary>The chip of a book's line whose law didn't run and nothing of it was checked (GOD-213).</summary>
    public const string NotCheckedChip = "Not checked";

    /// <summary>The letter each kind of code book's numbers carry when two books fail: the first of these words in a
    /// book's title, by its first letter ("Zoning" Z, "Building" B). The kinds of code book Gordium reads (the code books
    /// screen's, codes_in_force.py); a book of none of them is lettered by its place in the list (A, B, C…).</summary>
    public static IReadOnlyList<string> KindWords { get; } =
        ["Zoning", "Building", "Residential", "Existing", "Fire", "Energy", "Plumbing", "Mechanical", "Property"];

    /// <summary>A book's name as the letter and the flat headings say it: its own short letters in brackets ("BCNYS"),
    /// else its title up to a bracket ("City of Ithaca Code, Chapter 325 Zoning").</summary>
    public static string BookName(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        var open = title.LastIndexOf('(');
        if (open > 0 && title.EndsWith(')'))
        {
            var inside = title[(open + 1)..^1];
            if (inside.Length >= 2 && inside.All(c => char.IsUpper(c) || char.IsDigit(c)))
                return inside;
        }
        return CountBar.Short(title) ?? title;
    }

    /// <summary>The fails of <paramref name="model"/>, numbered: one item per failing rule, each book's in its section
    /// order (the code books' tree's order), the books in their order.</summary>
    public static IReadOnlyList<FailItem> Of(ResultViewsModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var books = new List<(string Title, List<List<ResultRow>> Rules)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Walk(CodeNode n, List<List<ResultRow>> into, Dictionary<string, List<ResultRow>> byRule)
        {
            foreach (var r in n.Rows.Where(r => r.Verdict == Verdict.DoesNotComply))
            {
                if (!seen.Add(r.Id))
                    continue;
                if (!byRule.TryGetValue(r.RuleKey, out var mine))
                {
                    byRule[r.RuleKey] = mine = [];
                    into.Add(mine);
                }
                mine.Add(r);
            }
            foreach (var c in n.Children)
                Walk(c, into, byRule);
        }
        foreach (var book in model.Code)
        {
            var rules = new List<List<ResultRow>>();
            Walk(book, rules, new Dictionary<string, List<ResultRow>>(StringComparer.Ordinal));
            if (rules.Count > 0)
                books.Add((book.Title, rules));
        }
        var letters = Letters(books.Select(b => b.Title).ToList());
        var items = new List<FailItem>();
        var n = 0;
        foreach (var (title, rules) in books)
            foreach (var rows in rules)
            {
                n++;
                var number = (letters is null ? "" : letters[title]) + n.ToString(CultureInfo.InvariantCulture);
                items.Add(Item(number, BookName(title), rows));
            }
        return items;
    }

    /// <summary>Whether the letter has book headings: two or more books fail.</summary>
    public static bool Headed(IReadOnlyList<FailItem> items) =>
        (items ?? throw new ArgumentNullException(nameof(items))).Select(i => i.Book).Distinct(StringComparer.Ordinal).Count() > 1;

    /// <summary>Each failing book's letter, or null for one book (its numbers carry none).</summary>
    private static Dictionary<string, string>? Letters(IReadOnlyList<string> titles)
    {
        if (titles.Count < 2)
            return null;
        var by = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var t in titles)
        {
            var words = t.Split([' ', ',', '(', ')'], StringSplitOptions.RemoveEmptyEntries);
            var kind = words.Select(w => KindWords.FirstOrDefault(k => string.Equals(k, w, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(k => k is not null);
            by[t] = kind is null ? "" : kind[..1];
        }
        // a book of no kind, or two books of one letter: every book lettered by its place instead (never two books one letter)
        if (by.Values.Any(l => l.Length == 0) || by.Values.Distinct(StringComparer.Ordinal).Count() < by.Count)
            for (var i = 0; i < titles.Count; i++)
                by[titles[i]] = ((char)('A' + Math.Min(i, 25))).ToString();
        return by;
    }

    private static FailItem Item(string number, string book, List<ResultRow> rows)
    {
        var name = rows.Count == 1 ? RuleName(rows[0]) : ResultViewList.RuleLineName(rows);
        var place = rows.Count == 1 ? PlaceOf(rows[0]) : IssueGroups.Count(rows.Count, rows[0].Part);
        var section = rows.Select(r => r.Section).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s));
        // said once: left off the line under the figure where the rule's name already says it ("… (BCNYS 1010.1.1)")
        if (section is not null && ResultList.SectionShown(rows[0] with { Name = name, Section = section }) is null)
            section = null;
        FigureSaid? figure;
        if (rows.Count == 1)
            figure = Figure(rows[0]);
        else if (rows.All(r => r.Figure is not null))
        {
            // the worst place: the least room (the checker's own numbers), said "worst"
            var worst = rows.OrderBy(r => r.Figure!.Margin).First();
            figure = Figure(worst) is { } f ? f with { Lead = f.Lead.Length > 0 ? f.Lead : "worst " } : null;
        }
        else
        {
            // no numbers to pick the worst by: the figure said once where every place says the same, else none (the
            // places' own figures are under Show and on their rows), never one place's said as the rule's
            var said = rows.Select(r => Figure(r)?.Words).Distinct(StringComparer.Ordinal).ToList();
            figure = said is [{ } one] ? Figure(rows[0]) : null;
        }
        // the checker's figures as it said them, only where every place says the same (review round 1: the first place's
        // were said as the rule's, maybe not its worst)
        var figures = figure is null && rows.Select(r => r.Figures).Distinct(StringComparer.Ordinal).ToList() is [{ } same] ? same : null;
        return new FailItem(number, book, name, figure, figures, section, place, rows);
    }

    /// <summary>A result's rule as its name says it after its place ("Door clear width at least 32 in…" of "Level 3 ›
    /// Door D47 · Door clear width at least 32 in…"); a name with no place is the rule's.</summary>
    public static string RuleName(ResultRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var at = row.Name.IndexOf(" · ", StringComparison.Ordinal);
        return at > 0 ? row.Name[(at + 3)..] : row.Name;
    }

    /// <summary>A result's place, its name before the rule ("Level 3 › Door D47"), or null for a rule of the whole lot.</summary>
    public static string? PlaceOf(ResultRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var at = row.Name.IndexOf(" · ", StringComparison.Ordinal);
        return at > 0 ? row.Name[..at] : null;
    }

    /// <summary>A result's figure in a card's words, from the checker's own: its <c>figure</c> ("33.5 in measured · ≥ 32
    /// in needed"), else its proposed and required ("28.3% measured · ≤ 25% allowed"), else the figure its reason states
    /// ("29.5 in measured · ≥ 32 in needed"); with its how far ("2.5 in short", "1.5 in to spare"). Null where none of
    /// those is sent (a yes/no rule, "permitted"): never a figure made up.</summary>
    public static FigureSaid? Figure(ResultRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var far = string.IsNullOrWhiteSpace(row.HowFar) ? null : row.HowFar;
        if (row.Figure is { } f)
        {
            var at = f.Words.IndexOf(" measured", StringComparison.Ordinal);
            if (at > 0)
            {
                var head = f.Words[..at];
                var lead = head.StartsWith("worst ", StringComparison.Ordinal) ? "worst " : "";
                return new FigureSaid(lead, head[lead.Length..], f.Words[at..], far);
            }
        }
        // which measure it is said first where the checker names it ("Front yard: 18 ft measured …"; review round 2)
        if (row.FigureLines is [{ Measured: { Length: > 0 } got, Limit: var limit, How: var how, What: var what }] && Signed(limit) is { } need)
            return new FigureSaid(string.IsNullOrWhiteSpace(what) ? "" : what + ": ", got, $" {how} · {limit} {need}", far);
        return null;
    }

    /// <summary>"needed" for a least (≥, &gt;), "allowed" for a most (≤, &lt;), or null for a limit with no sign ("permitted").</summary>
    private static string? Signed(string limit) =>
        limit.StartsWith('≥') || limit.StartsWith('>') ? "needed" : limit.StartsWith('≤') || limit.StartsWith('<') ? "allowed" : null;

    // ---- the grey lines of a filter ------------------------------------------------------------------------------

    /// <summary>"no fails", "nothing needs input", "nothing for architect review", "no passes": what a filter shows of a
    /// book it hides.</summary>
    public static string NoneWords(PaneFilter filter) => filter switch
    {
        PaneFilter.Fail => "no fails",
        PaneFilter.NeedsInput => "nothing needs input",
        PaneFilter.Review => "nothing for architect review",
        PaneFilter.Pass => "no passes",
        _ => "nothing here",
    };

    /// <summary>"City of Ithaca Zoning: no fails · 14 rules under other filters": a hidden book's grey line, its count the
    /// book's rules the filters count (the tree's, by rule), or "nothing checked here" where it has none.</summary>
    /// <summary>A grey line's words as drawn beside its chip: a book whose law didn't run says "BCNYS · why", its chip
    /// saying "Not checked" (wording review of GOD-213: never "Not checked  BCNYS: not checked"); spoken, the whole words.</summary>
    public static string DrawnWords(HiddenBookEntry entry) =>
        SaysNotChecked(entry ?? throw new ArgumentNullException(nameof(entry)))
            ? entry.Book + entry.Words[(entry.Book + ": not checked").Length..]
            : entry.Words;

    /// <summary>A grey line's chip: "– Not checked" for a book whose law didn't run (its words then drop their own "not
    /// checked", <see cref="DrawnWords"/>, on the same test, so the line says it once), else "Hidden by this filter"
    /// (GOD-121: "–" means only not checked).</summary>
    public static string Chip(HiddenBookEntry entry) =>
        SaysNotChecked(entry ?? throw new ArgumentNullException(nameof(entry))) ? PaneTree.NotCheckedMark + " " + NotCheckedChip : PaneTree.HiddenWord;

    private static bool SaysNotChecked(HiddenBookEntry entry) =>
        entry.LawDown && entry.Words.StartsWith(entry.Book + ": not checked", StringComparison.Ordinal);

    public static string HiddenWords(string book, PaneFilter filter, int rules, int notChecked = 0, int lawsDown = 0,
                                     string? downWhy = null) =>
        // a book with no rule checked says only that (review round 2: "no fails" over a book never checked reassured),
        // and why where its law didn't run (GOD-213: "not checked" alone while its rules were re-validated); its rules
        // not checked said too, no filter showing them (review round 4: "3 rules under other filters" over a book of 40
        // rules not checked read as clean)
        rules == 0 ? $"{book}: not checked" + (lawsDown > 0 ? $" · {downWhy ?? LawDidntRun}" : "")
            : $"{book}: {NoneWords(filter)} · {RuleCounts.RulesWords(rules)} under other filters" + (notChecked > 0 ? $" · {notChecked} not checked" : "")
              + (lawsDown > 0 ? $" · {(lawsDown == 1 ? "1 law" : $"{lawsDown} laws")} didn't run" : "");
}
