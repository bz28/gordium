using System.Globalization;
using System.Text.Json;
using Gordium.Worker;

namespace Gordium.Revit.Reading;

// The results by chapter (Ben's GOD-5 and GOD-6, the decisions agreed with him on 2026-12-01): one box per chapter of
// each code that applies, in the code's order, each with its counts; a box opens to its clauses in the code's order,
// each its number and the code's own short heading, its state on the right; a clause opens to a short plain
// description, the code's exact words with where they are, and what the design did. Three states, always told
// apart (complies, does not comply, needs review); met as you stated is counted and said apart, never as complies; a clause
// that only doesn't apply is said quietly, never as one of the three. The chapters Gordium has no rules for are named
// under each code, so nobody takes them for passed. Revit-free and tested: the pane only draws this. Every row of the
// check is in exactly one clause; nothing here works out a verdict, and a clause is never shown as complying while any
// row of it fails, needs review or isn't checked yet (never a false pass).

/// <summary>A clause's state: the three results (does not comply, needs review, complies) and, quietly, doesn't apply.</summary>
public enum ClauseState { Fails, Review, Complies, NotApplicable }

/// <summary>One clause of a chapter: the code's piece (its number and its own short heading) and every row of the
/// check decided on it.</summary>
/// <param name="Key">What the open set names it by.</param>
/// <param name="Number">The clause's number as the code prints it ("308.5", "325-8"), or null for a row with no place
/// in the code.</param>
/// <param name="Heading">The code's own short heading for it ("Institutional Group I-4, day care facilities").</param>
/// <param name="State">The worst state of its rows (<see cref="ChapterView.StateOf"/>).</param>
/// <param name="AsStated">Complies with a row of it met as the architect stated (not checked by Gordium itself): counted
/// and shown apart, under the ticked box and its own words, never as complies.</param>
/// <param name="About">The short plain description: each rule's own name, once ("Door clear width at least 32 in").</param>
/// <param name="Quotes">The code's exact words the rows were decided on, each once, with where they are (section, book
/// and page).</param>
/// <param name="Settles">For a clause that needs review: the one fact or question that settles it (the checker's ask
/// most of its rows wait on), or its reason when it asks nothing; else null.</param>
/// <param name="Rows">Its rows, the worst first (each in the answer's order within its state).</param>
public sealed record Clause(string Key, string? Number, string Heading, ClauseState State, bool AsStated, IReadOnlyList<string> About,
                            IReadOnlyList<LawQuote> Quotes, string? Settles, IReadOnlyList<ResultRow> Rows)
{
    /// <summary>"308.5 Institutional Group I-4, day care facilities".</summary>
    public string Title => Number is { Length: > 0 } n ? $"{n} {Heading}" : Heading;
}

/// <summary>One chapter (or article, or appendix) of a code, with the clauses the check has rows for.</summary>
/// <param name="Key">What the open set names it by.</param>
/// <param name="Kind">What the code calls it: "chapter", "article", "appendix".</param>
/// <param name="Number">"3", "II", "A"; null for the results with no place in a code.</param>
/// <param name="Title">The chapter's title as the code gives it, in title case ("Occupancy Classification and Use").</param>
/// <param name="Clauses">Its clauses, in the code's order.</param>
/// <param name="Gaps">The parts of the chapter Gordium has no rules for yet ("sections 1001, 1002; parts of 1006"), or
/// null when there are none.</param>
public sealed record ChapterBox(string Key, string Kind, string? Number, string Title, IReadOnlyList<Clause> Clauses, string? Gaps)
{
    /// <summary>"Chapter 3", "Article II"; the title for a chapter with no number.</summary>
    public string Name => Number is { Length: > 0 } n ? $"{(Kind.Length == 0 ? "Chapter" : char.ToUpperInvariant(Kind[0]) + Kind[1..])} {n}" : Title;

    /// <summary>The line under <see cref="Name"/>: the title (none when the name is the title).</summary>
    public string? Sub => Number is { Length: > 0 } ? Title : null;

    public int Fails => Clauses.Count(c => c.State == ClauseState.Fails);

    public int Review => Clauses.Count(c => c.State == ClauseState.Review);

    /// <summary>The clauses that comply as Gordium checked them (none of their rows met only as stated).</summary>
    public int Complies => Clauses.Count(c => c.State == ClauseState.Complies && !c.AsStated);

    /// <summary>The clauses that comply with a row met as the architect stated: counted apart, under the ticked box,
    /// never the complies circle.</summary>
    public int Stated => Clauses.Count(c => c.State == ClauseState.Complies && c.AsStated);

    public int NotApplicable => Clauses.Count(c => c.State == ClauseState.NotApplicable);

    /// <summary>The chapter's clauses not listed, all their results in check sets turned off.</summary>
    public int Hidden { get; init; }

    /// <summary>What the closed box says besides its counts, so it never reads as the whole chapter checked: that parts of
    /// it aren't checked yet, only where its counts would read as all clear (no fail, nothing to review: the code's own
    /// line names every chapter only partly checked, and the open chapter lists the parts), and clauses in check sets
    /// turned off; null when neither.</summary>
    public string? Note => string.Join(" · ", new[]
    {
        Gaps is null || Fails > 0 || Review > 0 ? null : SomeNotChecked,
        Hidden == 0 ? null : Hidden == 1 ? "1 clause in a set turned off" : $"{Hidden} clauses in sets turned off",
    }.OfType<string>()) is { Length: > 0 } s ? s : null;

    /// <summary>The closed box's words for a chapter only partly checked, where its counts would read as all clear.</summary>
    public const string SomeNotChecked = "Some sections not checked yet";

    /// <summary>The box's counts as its glyphs show them, worst first, each glyph its state's (ChapterView.StatusOf,
    /// so the complies glyph only ever counts clauses that comply), zero counts left out; the clauses that only don't
    /// apply are not one of the three (said in words when they are all there is).</summary>
    public IReadOnlyList<(PanelStatus Status, int Count)> Glyphs =>
    [
        .. new[] { (ClauseState.Fails, false, Fails), (ClauseState.Review, false, Review), (ClauseState.Complies, false, Complies), (ClauseState.Complies, true, Stated) }
            .Where(x => x.Item3 > 0).Select(x => (ChapterView.StatusOf(x.Item1, x.Item2, stale: false), x.Item3)),
    ];

    /// <summary>The counts in words, of clauses, worst first, zero counts left out ("8 clauses: 1 does not comply · 3
    /// need review · 4 comply"); stale: what the check said then, in the past tense. Every clause is counted, the ones
    /// met as stated and those that don't apply too.</summary>
    public string CountWords(bool stale)
    {
        string S(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";
        var parts = new List<string>();
        if (Fails > 0)
            parts.Add(stale ? S(Fails, "did not comply", "did not comply") : S(Fails, "does not comply", "do not comply"));
        if (Review > 0)
            parts.Add(stale ? S(Review, "needed review", "needed review") : S(Review, "needs review", "need review"));
        if (Complies > 0)
            parts.Add(stale ? S(Complies, "complied", "complied") : S(Complies, "complies", "comply"));
        if (Stated > 0)
            parts.Add(stale ? S(Stated, "was met (as you stated)", "were met (as you stated)") : S(Stated, "met (as you stated)", "met (as you stated)"));
        if (NotApplicable > 0)
            parts.Add(stale ? S(NotApplicable, "didn't apply", "didn't apply") : S(NotApplicable, "doesn't apply", "don't apply"));
        return $"{Clauses.Count} {(Clauses.Count == 1 ? "clause" : "clauses")}: " + string.Join(" · ", parts);
    }
}

/// <summary>One code that applies, its chapters in its order, and the chapters Gordium has no rules for yet.</summary>
/// <param name="Document">The code's name as the checker gives it.</param>
/// <param name="Note">"Governs this building: …" for the code the checker chose, else null.</param>
/// <param name="Chapters">Its chapters with results, in the code's order.</param>
/// <param name="NotChecked">"Not checked by Gordium yet: Chapters 1, 2, 6, 11–35; Appendices A–E; parts of Chapters 3,
/// 10 (listed in each)", or null when every chapter is checked whole or holds nothing to check: said once for the code,
/// so each chapter's box needn't (ChapterBox.Note).</param>
public sealed record CodeBook(string Document, string? Note, IReadOnlyList<ChapterBox> Chapters, string? NotChecked)
{
    /// <summary>"In check sets turned off: Chapters 3–5, 7–9.": the checked chapters the code menu leaves out, named so
    /// none of them vanishes from view (review round 2); null when none is left out.</summary>
    public string? Off { get; init; }
}

public static class ChapterView
{
    /// <summary>The box of the results with no chapter of a code (the project's facts, the code choice, the parts of a
    /// code not in this release), under <see cref="ResultViews.Unplaced"/>.</summary>
    public const string NoChapter = "Not in a chapter of a code";

    /// <summary>The box of a code's rows whose chapter has a number but no title.</summary>
    public const string OtherRules = "Other rules";

    /// <summary>The words before the chapters Gordium has no rules for.</summary>
    public const string NotCheckedLead = "Not checked by Gordium yet: ";

    /// <summary>The words before the checked chapters the code menu leaves out.</summary>
    public const string OffLead = "In check sets turned off: ";

    /// <summary>The worst state of a clause's verdicts: does not comply when any row does; needs review when any row
    /// needs review, isn't checked yet or is anything but complies, met as stated or doesn't apply (an unknown word is
    /// already needs review, and so is a clause with no rows); complies when the rest comply or were met as stated
    /// (doesn't apply beside them); doesn't apply only when every row doesn't.</summary>
    public static ClauseState StateOf(IReadOnlyCollection<Verdict> verdicts)
    {
        ArgumentNullException.ThrowIfNull(verdicts);
        if (verdicts.Contains(Verdict.DoesNotComply))
            return ClauseState.Fails;
        if (verdicts.Count == 0 || verdicts.Any(v => v is not (Verdict.Complies or Verdict.MetAsStated or Verdict.NotApplicable)))
            return ClauseState.Review;
        return verdicts.Any(v => v is Verdict.Complies or Verdict.MetAsStated) ? ClauseState.Complies : ClauseState.NotApplicable;
    }

    /// <summary>A clause's glyph: the clock once stale (never a verdict's colour); met as stated its own marked tick, never
    /// the complies circle.</summary>
    public static PanelStatus StatusOf(ClauseState state, bool asStated, bool stale) => stale ? PanelStatus.Stale : state switch
    {
        ClauseState.Fails => PanelStatus.Fails,
        ClauseState.Review => PanelStatus.Review,
        ClauseState.Complies => asStated ? PanelStatus.MetAsStated : PanelStatus.Complies,
        _ => PanelStatus.NotApplicable,
    };

    /// <summary>The codes with results, each with its chapters and clauses, from the rows <paramref name="shown"/> (what
    /// the check sets list, every fail included); <paramref name="all"/> is every row of the check, which decides the
    /// chapters and sections said not checked (a chapter whose rows are only in sets turned off is checked, never
    /// said otherwise).</summary>
    internal static IReadOnlyList<CodeBook> Build(JsonElement result, IReadOnlyList<(CheckItem Item, ResultRow Row)> shown,
                                                  IReadOnlyList<(CheckItem Item, ResultRow Row)> all)
    {
        var contents = ResultViews.ContentsOf(result);
        var (governs, why) = ResultViews.WhichCodeOf(result);
        var placedAll = all.Select(r => (r.Item, r.Row, In: ResultViews.InCodeOf(r.Item.Raw))).ToList();
        var placedShown = shown.Select(r => (r.Item, r.Row, In: ResultViews.InCodeOf(r.Item.Raw))).ToList();
        var shownIds = shown.Select(r => r.Row.Id).ToHashSet(StringComparer.Ordinal);
        var used = new HashSet<string>(StringComparer.Ordinal);
        var books = new List<CodeBook>();
        foreach (var doc in contents)
        {
            var mineAll = placedAll.Where(p => p.In?.Document == doc.Document).ToList();
            var mine = placedShown.Where(p => p.In?.Document == doc.Document).ToList();
            var isGoverning = governs is not null && doc.Document.StartsWith(governs, StringComparison.Ordinal);
            // a code with no row at all is left out unless it governs (then it says none of it is checked); a code whose
            // rows are all in sets turned off is kept, its chapters named as turned off (never dropped silently)
            if (mineAll.Count == 0 && !isGoverning)
                continue;
            var chapters = new List<ChapterBox>();
            var notChecked = new List<(string Kind, string Number)>();
            var partly = new List<(string Kind, string Number)>();
            var off = new List<(string Kind, string Number)>();
            foreach (var chapter in doc.Chapters)
            {
                var inAll = mineAll.Where(p => p.In!.Chapter == chapter.Number).ToList();
                if (inAll.Count == 0)
                {
                    // no rule of Gordium's is in it: named as not checked, unless nothing in it is to check (definitions)
                    // or the code reserves it
                    if (!(chapter.Sections.Count > 0 && chapter.Sections.All(ResultViews.NothingIn))
                        && !string.Equals(chapter.Title.Trim(), "RESERVED", StringComparison.OrdinalIgnoreCase))
                        notChecked.Add((chapter.Kind, chapter.Number));
                    continue;
                }
                // a chapter whose clauses are all in sets turned off is left out (it is checked: never said otherwise)
                var gaps = Gaps(chapter, inAll.Select(p => p.In!).ToList());
                if (gaps is not null)
                    partly.Add((chapter.Kind, chapter.Number));     // named once, in the code's line
                if (Box(doc.Document, chapter.Kind, chapter.Number, chapter.Title, inAll, shownIds, gaps) is { } box)
                    chapters.Add(box);
                else
                    off.Add((chapter.Kind, chapter.Number));
            }
            // a row whose chapter the contents don't list: its own chapter, after the code's own, never dropped
            foreach (var g in mineAll.Where(p => doc.Chapters.All(c => c.Number != p.In!.Chapter)).GroupBy(p => p.In!.Chapter ?? "")
                                     .OrderBy(x => x.Key, CodeOrder.Instance))
                if (Box(doc.Document, "chapter", g.Key.Length == 0 ? null : g.Key, g.First().In!.ChapterTitle ?? OtherRules, g.ToList(), shownIds, null) is { } box)
                    chapters.Add(box);
                else
                    off.Add((g.Key.Length == 0 ? "" : "chapter", g.Key.Length == 0 ? TitleCase(g.First().In!.ChapterTitle ?? OtherRules) : g.Key));
            used.UnionWith(mineAll.Select(p => p.Row.Id));
            var note = isGoverning && why is not null ? $"Governs this building: {why}" : null;
            // "(listed in each)" only where each of them has a box to open (review round 1: a chapter whose clauses are
            // all in check sets turned off has none)
            var boxed = partly.All(x => chapters.Any(bx => bx.Number == x.Number));
            books.Add(new CodeBook(doc.Document, note, chapters, NotCheckedLine(notChecked, partly, boxed)) { Off = NotCheckedWords(OffLead, off) });
        }
        // the rows the contents can't place (no in_code, or a code they don't list): by their code, last, never dropped
        var left = placedAll.Where(p => !used.Contains(p.Row.Id)).ToList();
        foreach (var g in left.GroupBy(p => p.In?.Document ?? ""))
        {
            var chapters = g.GroupBy(p => p.In?.Chapter ?? "").OrderBy(c => c.Key, CodeOrder.Instance)
                            .Select(c => Box(g.Key, "chapter", c.Key.Length == 0 ? null : c.Key,
                                             c.First().In?.ChapterTitle ?? (c.Key.Length == 0 ? NoChapter : OtherRules), c.ToList(), shownIds, null))
                            .OfType<ChapterBox>().ToList();
            var offHere = g.GroupBy(p => p.In?.Chapter ?? "").Where(c => !chapters.Any(b => b.Number == (c.Key.Length == 0 ? null : c.Key)))
                           .Select(c => (c.Key.Length == 0 ? "" : "chapter", c.Key.Length == 0 ? TitleCase(c.First().In?.ChapterTitle ?? NoChapter) : c.Key)).ToList();
            if (chapters.Count > 0 || offHere.Count > 0)
                books.Add(new CodeBook(g.Key.Length == 0 ? ResultViews.Unplaced : g.Key, null, chapters, null) { Off = NotCheckedWords(OffLead, offHere) });
        }
        return books;
    }

    /// <summary>A chapter's box from every row of it: each clause made from all its rows (its state theirs, never only
    /// the shown ones': a clause whose rows span two check sets is never kinder for a set turned off), listed when any of
    /// its rows is shown; the clauses left out counted (<see cref="ChapterBox.Hidden"/>); null when none is shown.</summary>
    private static ChapterBox? Box(string document, string kind, string? number, string title,
                                   List<(CheckItem Item, ResultRow Row, ResultViews.InCode? In)> rows, IReadOnlySet<string> shown, string? gaps)
    {
        var key = $"chapter:{document}|{number ?? title}";
        var all = rows.GroupBy(p => ClauseId(p.Item.Raw, p.In, p.Row), StringComparer.Ordinal)
                      .Select(g => ClauseOf($"clause:{document}|{number ?? title}|{g.Key}", g.ToList()))
                      .OrderBy(c => SortKey(c.Number), CodeOrder.Instance)
                      .ToList();
        var listed = all.Where(c => c.Rows.Any(r => shown.Contains(r.Id))).ToList();
        return listed.Count == 0 ? null : new ChapterBox(key, kind, number, TitleCase(title), listed, gaps) { Hidden = all.Count - listed.Count };
    }

    /// <summary>A row's clause: the code's piece it is decided on, else its section, else its own rule.</summary>
    private static string ClauseId(JsonElement raw, ResultViews.InCode? at, ResultRow row) =>
        at?.Piece is { Length: > 0 } piece ? piece
        : at?.Section is { Length: > 0 } section ? section
        : "rule:" + (Str(raw, "rule") ?? row.Id);

    private static Clause ClauseOf(string key, List<(CheckItem Item, ResultRow Row, ResultViews.InCode? In)> rows)
    {
        var first = rows[0];
        var number = first.In?.Piece is { Length: > 0 } piece ? Shown(piece) : first.In?.Section is { Length: > 0 } section ? Shown(section) : null;
        var heading = first.In?.Piece is { Length: > 0 } ? first.In!.PieceTitle : first.In?.SectionTitle;
        // the code's heading, in title case where the code prints it in capitals (a table's: "SPACES WITH ONE EXIT")
        heading = heading is { Length: > 0 } h ? TitleCase(h.Trim().TrimEnd('.')) : Str(first.Item.Raw, "rule_name") ?? first.Row.Name;
        var verdicts = rows.Select(r => r.Row.Verdict).ToList();
        var state = StateOf(verdicts);
        // the rows the worst first, each state in the answer's order
        var ordered = rows.OrderBy(r => StateOf([r.Row.Verdict])).Select(r => r.Row).ToList();
        var about = rows.Select(r => Str(r.Item.Raw, "rule_name")).OfType<string>().Where(s => s.Length > 0)
                        .Distinct(StringComparer.Ordinal).ToList();
        var quotes = rows.SelectMany(r => r.Row.Quotes).Where(q => q.Text.Length > 0)
                         .DistinctBy(q => q.Text, StringComparer.Ordinal).ToList();
        // met as stated anywhere in it: marked as stated (the architect's word, never Gordium's check alone)
        return new Clause(key, number, heading, state, state == ClauseState.Complies && verdicts.Contains(Verdict.MetAsStated),
                          about, quotes, state == ClauseState.Review ? SettlesOf(rows) : null, ordered);
    }

    /// <summary>What settles a clause in review: the checker's ask most of its rows in review wait on (the first asked,
    /// on a tie), else the first of their hints or reasons.</summary>
    private static string? SettlesOf(List<(CheckItem Item, ResultRow Row, ResultViews.InCode? In)> rows)
    {
        var review = rows.Where(r => r.Row.Verdict is not (Verdict.DoesNotComply or Verdict.Complies or Verdict.MetAsStated or Verdict.NotApplicable)).ToList();
        var asks = review.SelectMany(r => ResultViews.Asks(r.Item.Raw).Select(a => a.Headline).Distinct(StringComparer.Ordinal))
                         .GroupBy(h => h, StringComparer.Ordinal)
                         .Select((g, i) => (g.Key, Count: g.Count(), At: i))
                         .OrderByDescending(x => x.Count).ThenBy(x => x.At).ToList();
        if (asks.Count > 0)
            return asks[0].Key;
        return review.Select(r => r.Row.Hint ?? r.Row.Reason).FirstOrDefault(s => s is { Length: > 0 });
    }

    /// <summary>A piece's number as the code prints it: Gordium's own suffix after a colon left off
    /// ("325-3B:home_occupation" is "325-3B").</summary>
    private static string Shown(string id) => id.Split(':')[0];

    /// <summary>A clause's place in the code's order: a table by its number ("Table 716.1(2)" beside 716.1).</summary>
    private static string? SortKey(string? number) =>
        number is not null && number.StartsWith("Table ", StringComparison.Ordinal) ? number["Table ".Length..] : number;

    /// <summary>The parts of a chapter with rows that Gordium has no rules for: its sections with no row ("sections 1001,
    /// 1002"), and the sections with rows only partly checked ("parts of 1006"); null when there are none.</summary>
    private static string? Gaps(ResultViews.ContentsChapter chapter, IReadOnlyList<ResultViews.InCode> inChapter)
    {
        var none = new List<string>();
        var part = new List<string>();
        foreach (var sec in chapter.Sections)
        {
            var has = inChapter.Any(p => p.Section == sec.Number);
            if (!has && !ResultViews.NothingIn(sec))
                none.Add(sec.Number);
            else if (has && (sec.Unchecked.Count > 0 || !sec.Whole))
                part.Add(sec.Number);
        }
        var parts = new List<string>();
        if (none.Count > 0)
            parts.Add((none.Count == 1 ? "section " : "sections ") + Runs(none));
        if (part.Count > 0)
            parts.Add("parts of " + Runs(part));
        return parts.Count == 0 ? null : NotCheckedLead + string.Join("; ", parts);
    }

    /// <summary>"Chapters 1, 2, 6, 11–35; Appendices A–E" after <paramref name="lead"/>, each kind its own list in the
    /// code's order, three or more side by side as a range; null when none.</summary>
    private static string? NotCheckedWords(string lead, List<(string Kind, string Number)> chapters) =>
        chapters.Count == 0 ? null : lead + string.Join("; ", Kinds(chapters)) + ".";

    /// <summary>The code's one line of what Gordium doesn't check yet: the chapters it has no rule in, then the chapters
    /// it checks only partly ("Not checked by Gordium yet: Chapters 1, 2, 6, 11–35; parts of Chapters 3–5, 10 (listed
    /// in each)."), "(listed in each)" only when <paramref name="boxed"/> (each of those has a box that lists its parts);
    /// null when neither.</summary>
    internal static string? NotCheckedLine(List<(string Kind, string Number)> none, List<(string Kind, string Number)> partly, bool boxed = true)
    {
        if (none.Count == 0 && partly.Count == 0)
            return null;
        var said = Kinds(none).ToList();
        if (partly.Count > 0)
            said.Add("parts of " + string.Join(" and ", Kinds(partly)) + (boxed ? " (listed in each)" : ""));
        return NotCheckedLead + string.Join("; ", said) + ".";
    }

    /// <summary>Each kind's list: "Chapters 1, 2, 6, 11–35", "Appendices A–E"; a part with no number (kind "") by its
    /// name alone ("Other rules"), never "Chapter Other rules".</summary>
    private static IEnumerable<string> Kinds(List<(string Kind, string Number)> chapters) =>
        chapters.GroupBy(c => c.Kind).Select(g =>
        {
            if (g.Key.Length == 0)
                return string.Join(", ", g.Select(c => c.Number));
            var kind = g.Key;
            var plural = g.Count() == 1 ? kind : kind == "appendix" ? "appendices" : kind + "s";
            return $"{char.ToUpperInvariant(plural[0])}{plural[1..]} {Runs(g.Select(c => c.Number).ToList())}";
        });

    /// <summary>Numbers as the code lists them, a run of three or more that follow one another ("11, 12, 13") as a range
    /// ("11–13"); numbers that aren't whole numbers are listed as they are.</summary>
    internal static string Runs(IReadOnlyList<string> numbers)
    {
        var said = new List<string>();
        for (var i = 0; i < numbers.Count;)
        {
            var j = i;
            while (j + 1 < numbers.Count && Next(numbers[j], numbers[j + 1]))
                j++;
            said.Add(j - i >= 2 ? $"{numbers[i]}–{numbers[j]}" : string.Join(", ", numbers.Skip(i).Take(j - i + 1)));
            i = j + 1;
        }
        return string.Join(", ", said);
    }

    private static bool Next(string a, string b) =>
        int.TryParse(a, NumberStyles.None, CultureInfo.InvariantCulture, out var x) && int.TryParse(b, NumberStyles.None, CultureInfo.InvariantCulture, out var y) && y == x + 1
        || a.Length == 1 && b.Length == 1 && char.IsAsciiLetterUpper(a[0]) && b[0] == a[0] + 1;

    private static readonly System.Text.RegularExpressions.Regex Roman =
        new(@"^\(?(?:II|III|IV|V|VI|VII|VIII|IX|X)(?:-?[AB])?\)?[,.;:]?$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static readonly HashSet<string> Acronyms = new(StringComparer.Ordinal)
    {
        "NFPA", "ICC", "IBC", "IRC", "IFC", "IEBC", "IECC", "ANSI", "ASTM", "ASME", "UL", "ADA", "HVAC", "LP", "CBD", "NYS", "USA",
    };

    private static readonly HashSet<string> Small = new(StringComparer.Ordinal)
    {
        "a", "an", "and", "as", "at", "by", "for", "from", "in", "into", "of", "on", "or", "the", "to", "with",
    };

    /// <summary>A title the code prints in capitals ("OCCUPANCY CLASSIFICATION AND USE") in title case ("Occupancy
    /// Classification and Use"); a title with small letters is kept as it is.</summary>
    public static string TitleCase(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        if (title.Any(char.IsLower))
            return title;
        var words = title.ToLowerInvariant().Split(' ');
        for (var i = 0; i < words.Length; i++)
        {
            var w = words[i];
            if (w.Length == 0 || (i > 0 && Small.Contains(w)))
                continue;
            // the code's own capitals kept: a roman numeral with its letter ("IIA", "V-B"), a word with a figure ("R-2",
            // "NFPA13"), a known acronym ("NFPA")
            var upper = w.ToUpperInvariant();
            if (Roman.IsMatch(upper) || upper.Any(char.IsAsciiDigit) || Acronyms.Contains(upper.Trim(',', '.', ';', ':', '(', ')')))
            {
                words[i] = upper;
                continue;
            }
            // each part of a word joined by a dash or slash starts with a capital ("U—Agricultural")
            var chars = w.ToCharArray();
            for (var k = 0; k < chars.Length; k++)
                if (char.IsLetter(chars[k]) && (k == 0 || !char.IsLetterOrDigit(chars[k - 1]) && chars[k - 1] != '\''))
                    chars[k] = char.ToUpperInvariant(chars[k]);
            words[i] = new string(chars);
        }
        return string.Join(' ', words);
    }

    private static string? Str(JsonElement o, string name) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;
}
