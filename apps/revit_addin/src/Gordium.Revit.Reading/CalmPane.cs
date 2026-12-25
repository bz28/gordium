using Gordium.Worker;

namespace Gordium.Revit.Reading;

// The calm results pane (docs/decisions/2026-12-07_calm_pane.md; Ben approved the design on 2026-12-07, and on the same
// day GOD-7: no phase and no topics view, the results by code book only), as one tree since 2026-12-14 (Ben approved
// "Gordium results pane: one tree by code book": PaneTree): the verdict in one line and one count line, then the filter
// buttons (since GOD-20: Fail, Needs input, Architect review, Pass, All) pruning one tree, code book → chapter → section →
// rule rows, in the code's own order; then Details (folded): the full counts and the facts. Since plan A4 the buttons
// are the jobs; GOD-12 item 7 retired "Needs you"'s flat list of questions and fixes, and its view (no control opened
// it): "Answer N questions" opens the Needs input filter's tree. Every topic is always on (GOD-7: no
// phase or preset turns one off), but for "Check zoning only" (some of the five facts left blank): stamped partial, its
// verdict never Complies, saying how to finish (PartWords). Revit-free and tested (CalmPaneTests, PaneTreeTests); the pane
// only draws these entries. Its safety rules, each pinned by a test:
//   1. the verdict is worked out over every rule (RuleWork: ticked and unticked topics, folded and open books), and
//      the count line always says what is left for architect review when any is, in rules, the filter buttons' counts
//      (GOD-121), the same in the pane, the Summary and Excel;
//   2. "Complies" is said only when nothing fails, nothing waits on you, nothing is to check by hand or not checked,
//      nothing is stale, every topic is on and the checker itself says the design complies;
//   3. a fail is never hidden: no filter hides it, and its book opens down to it on first view;
//   4. the counts are the RuleWork's, as the ribbon's badge and the exports take them, and the tree's add up to them.

/// <summary>The verdict at the top of the pane: its title ("Does not comply", "Needs review", "Complies"), its one count
/// line ("2 rules fail · 253 need input · 253 for architect review · 8 not checked yet": <see cref="CalmPane.CountLine"/>) and its glyph.</summary>
public sealed record PaneVerdict(string Title, string Line, PanelStatus Status, string? Mean = null);

/// <summary>"› Details: counts and facts", folded; opened: <see cref="DetailsTopEntry"/> (GOD-7: no phase, no topics).</summary>
public sealed record DetailsEntry(string Key, bool Open) : ListEntry
{
    public const string Words = "Details: counts and facts";

    /// <summary>The older fold at the list's foot (the options and street line the check ran with, and the files it
    /// read): never called "Details" too, so the pane never shows two folds named the same (live eval, 2026-12-07).</summary>
    public const string HowCheckedWords = "How it was checked: options and files";
}

/// <summary>The top of the open Details: the code menu and Search, the facts not set, what changed, the full headline,
/// the bar and every count (drawn by the pane, which holds those controls).</summary>
public sealed record DetailsTopEntry : ListEntry
{
    /// <summary>What a screen reader says of it (Enter goes into its controls; Tab moves among them).</summary>
    public const string Spoken = "The code menu and Search: Enter to use them, Tab to move between them";
}


public static class CalmPane
{
    /// <summary>The open key of Details.</summary>
    public const string DetailsKey = "calm:details";

    /// <summary>Each code book's words the tree no longer draws on its one line (the compact lines, 2026-12-14): which code
    /// governs, what its rules came to and what isn't checked yet ("28 chapters not checked yet · 19 appendices…"; its scope
    /// note, a warning, stays under it in the tree); said under Details: counts and facts, one line a book, so nothing is lost.</summary>
    public static IReadOnlyList<string> Coverage(ResultViewsModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return [.. model.Code.Select(b => $"{ResultViewList.Title(b)}: "
                                          + string.Join(" · ", new[] { b.Note, b.Line }.Where(w => !string.IsNullOrWhiteSpace(w))))];
    }

    /// <summary>The headline's split in the calm pane's words. Of the whole check with its <paramref name="work"/>, the
    /// architect review count is the button's (<see cref="RuleWork.ForReview"/>), and the rules of a law that didn't run,
    /// which the headline counts among those to confirm and no button does, are said apart (review round 3: "2 rules are
    /// for architect review" beside the button's 1).</summary>
    private static string Split(System.Text.RegularExpressions.Match m, bool whole, RuleWork? work)
    {
        static string Rules(int n) => n == 1 ? "1 rule" : $"{n} rules";
        var you = int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        var check = int.Parse(m.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture);
        var first = $"{Rules(you)} {m.Groups[2].Value} {(whole ? "input" : "something from you")}";
        var review = whole && work is { Told: true } && work.ForReview.Count < check ? work.ForReview.Count : check;
        var down = check - review;
        var second = $"{Rules(review)} {(review == 1 ? "is" : "are")} for architect review";
        // (none for architect review: that clause left out, never "0 rules are": review round 4)
        return down == 0 ? $"{first} and {second}"
            : review == 0 ? $"{first} and {Down(down)}"
            : $"{first}, {second} and {Down(down)}";
    }

    /// <summary>"1 rule is of a law that didn't run", "2 rules are of laws that didn't run".</summary>
    private static string Down(int n) => n == 1 ? "1 rule is of a law that didn't run" : $"{n} rules are of laws that didn't run";

    /// <summary>The headline's form with nothing asked of the architect ("2 rules need review: each is for you to confirm
    /// against the code."), of the whole check: its architect review count the button's and the rules of a law that
    /// didn't run said apart (review round 4); null where nothing is to say apart (the plain words then).</summary>
    private static string? AllReview(System.Text.RegularExpressions.Match m, bool whole, RuleWork? work)
    {
        var total = int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        if (!whole || work is not { Told: true } || work.ForReview.Count >= total)
            return null;
        var review = work.ForReview.Count;
        var down = total - review;
        return review == 0 ? $"{m.Groups[1].Value} {m.Groups[2].Value}: {(total == 1 ? "it is of a law that didn't run" : "each is of a law that didn't run")}"
            : $"{m.Groups[1].Value} {m.Groups[2].Value}: {(review == 1 ? "1 rule is" : $"{review} rules are")} for architect review and {Down(down)}";
    }

    /// <summary>Whether the views are of the whole check (every check set on): only then do its sentence's counts say the
    /// buttons' numbers.</summary>
    public static bool Whole(ResultViewsModel views) => (views ?? throw new ArgumentNullException(nameof(views))).Sets is not { IsAll: false };

    /// <summary>What Gordium checks, from what the check covered (GOD-121, Ben 2026-12-21): "Gordium checks rules from
    /// Zoning articles II and V, and Building Code chapters 3–10. The rest of each code book is not part of this check."
    /// Each code book of the tree with a rule Gordium checked (a result it decided or flagged, of a law that ran), by its
    /// short name (<see cref="ShortBookName"/>), and its chapters, articles or appendices holding one (never a greyed one,
    /// never written here), in the code's order, runs of numbers joined ("3–10"); a book whose rules sit in no numbered
    /// part (one Gordium has no contents for) by its name alone. So it changes by itself as rules come in (a chapter
    /// brought in is named). Null where no book holds one.</summary>
    public static string? ScopeLine(ResultViewsModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        // a result Gordium checked: decided or flagged (never one it doesn't check yet), of a law that ran (GOD-31)
        bool Checked(ResultRow r) => r.Verdict != Gordium.Worker.Verdict.NotChecked && !model.Work.LawsDown.Contains(r.RuleKey);
        // only where the answer names the code books that ran (as the pane's line under the verdict: CodeBookRows.CoverageLine),
        // and never "Other results", the place for results of no book listed (review round 2)
        if (model.Sets?.Books is not { Count: > 0 })
            return null;
        var books = new List<string>();
        foreach (var book in model.Code.Where(b => !b.Greyed && b.Title != ResultViews.Unplaced && RowsUnder(b).Any(Checked)))
        {
            // the book's own parts with a rule checked: a chapter, article or appendix of the tree (a fold of greyed ones,
            // and "About this check", have no number)
            var parts = book.Children.Where(c => !c.Greyed && c.Level == CodeLevel.Chapter && c.Number is { Length: > 0 } && RowsUnder(c).Any(Checked)).ToList();
            var said = parts.GroupBy(c => c.Kind, StringComparer.Ordinal)
                            .Select(g => $"{Plural(g.Key, g.Count())} {Joined(Runs([.. g.Select(c => c.Number!)]))}").ToList();
            // a book whose rules are in no numbered part (no contents for it): named alone, never left out (review round 1)
            books.Add(said.Count == 0 ? ShortBookName(book.Title) : $"{ShortBookName(book.Title)} {Joined(said)}");
        }
        // the books apart by ", and" (each one's own parts are joined by "and": "Zoning articles II and V, and Building …")
        var all = books.Count <= 1 ? string.Concat(books) : string.Join(", ", books.Take(books.Count - 1)) + ", and " + books[^1];
        return books.Count == 0 ? null
            : $"Gordium checks rules from {all}. The rest of each code book is not part of this check.";
    }

    /// <summary>A code book's short name, from its title: the year, the place it is of and its letters taken off ("2025
    /// Building Code of New York State (BCNYS)" is "Building Code"), a chapter of a city's code its own name ("City of
    /// Ithaca Code, Chapter 325 Zoning (full text)" is "Zoning").</summary>
    public static string ShortBookName(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        var t = CountBar.Short(title)!.Trim();
        if (t.LastIndexOf(", ", StringComparison.Ordinal) is var comma and > 0)
            t = t[(comma + 2)..];
        t = System.Text.RegularExpressions.Regex.Replace(t, @"^(?:\d{4}\s+|Chapter\s+\S+\s+)+", "", System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        if (t.IndexOf(" of ", StringComparison.Ordinal) is var of and > 0)
            t = t[..of];
        return t.Length == 0 ? title : t;
    }

    private static string Plural(string kind, int n) => n == 1 ? kind : kind switch
    {
        "appendix" => "appendices",
        _ => kind + "s",
    };

    /// <summary>Numbers in order, each run of whole numbers one after another joined: "3", "4", "5", "29" are "3–5", "29";
    /// anything else ("II", "VA") as it is.</summary>
    private static List<string> Runs(IReadOnlyList<string> numbers)
    {
        var out_ = new List<string>();
        for (var i = 0; i < numbers.Count; i++)
        {
            var j = i;
            if (int.TryParse(numbers[i], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var first))
                while (j + 1 < numbers.Count && int.TryParse(numbers[j + 1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var next)
                       && next == first + (j + 1 - i))
                    j++;
            out_.Add(j > i ? $"{numbers[i]}–{numbers[j]}" : numbers[i]);
            i = j;
        }
        return out_;
    }

    /// <summary>"a", "a and b", "a, b and c".</summary>
    private static string Joined(IReadOnlyList<string> items) => items.Count switch
    {
        0 => "",
        1 => items[0],
        _ => string.Join(", ", items.Take(items.Count - 1)) + " and " + items[^1],
    };

    /// <summary>Whether an ask is a question for the architect (a fact about the project, or how the law reads here): what
    /// a result's "Answer N questions" goes to (marks, fixes in the model and what to measure or survey by hand are the
    /// others).</summary>
    public static bool IsQuestion(FixKind kind) => kind is FixKind.Answer or FixKind.OpenQuestion;


    /// <summary>The key of a code book's line in the calm list (the code tree's own key for its top node).</summary>
    public static string BookKey(int index) => "/" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);

    // ---- the verdict ------------------------------------------------------------------------------------------

    /// <summary>The words that may be said only of a design with nothing open (safety rule 2).</summary>
    public static IReadOnlyList<string> PassWords { get; } = ["Complies", "complies", "Nothing fails", "All comply"];

    /// <summary>The verdict of <paramref name="model"/> checked at <paramref name="checkedAt"/>, over every rule
    /// (<see cref="RuleWork"/>), whatever the topics ticked.</summary>
    /// <remarks>With <paramref name="checks"/> (the pane's own "Reviewed" ticks: HandChecks) the line under the
    /// verdict says how many rules to check by hand are done; the verdict itself, its word and its status, never takes
    /// them: it is the one the badge, the Summary and Excel say (Ben, 2026-12-14: never Complies while anything is open,
    /// and one verdict everywhere).</remarks>
    /// <remarks>The line counts rules (<see cref="CountLine"/>), the filter buttons' counts (GOD-121): the pane, the
    /// Summary and Excel say the same line.</remarks>
    public static PaneVerdict Verdict(ResultModel model, DateTime checkedAt, HandChecks? checks = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        var work = model.Views?.Work ?? RuleWork.None;
        var done = HandChecks.DoneRules(work, checks).Count;
        var stale = model.Stale is not null;
        var at = checkedAt.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        string Stamp(string title) => stale ? PaneWords.StaleState(title, checkedAt) : title;
        var status = stale ? PanelStatus.Stale : PanelStatus.Review;
        // stale: the counts are the last check's, said so ("Before the model changed: 1 fail · …"), never as current
        // (review round 1: the line read as current under the stamped title while the badge showed only the clock)
        string Counted(string line) => stale ? $"{char.ToUpperInvariant(StaleWhen(model)[0])}{StaleWhen(model)[1..]}: {line}" : line;
        if (work.Fails.Count > 0)
            return new PaneVerdict(Stamp(DoesNotComply), Counted(CountLine(work, done)), stale ? PanelStatus.Stale : PanelStatus.Fails, VerdictMean);
        // the checker's own "does not comply" is never softened, even with no failing row the add-in can show
        // (review round 1)
        if (model.State == Gordium.Worker.Verdict.DoesNotComply)
            return new PaneVerdict(Stamp(DoesNotComply), Counted(work.Open > 0 ? CountLine(work, done) : CheckerFails), stale ? PanelStatus.Stale : PanelStatus.Fails,
                                   work.Open > 0 ? VerdictMean : null);
        // a rule to check by hand ticked done is still open (HandChecks rule 2): the tick is said in the line alone
        if (work.Open > 0)
            return new PaneVerdict(Stamp(NeedsReview), Counted(CountLine(work, done)), status, VerdictMean);
        // nothing open: still never "Complies" while the model changed, a topic is off, the checker doesn't say the
        // design complies, or no rule complies (what doesn't apply or is met as you stated alone is no pass)
        if (stale)
            return new PaneVerdict(Stamp(NeedsReview), model.StaleKind switch
            {
                StaleReason.Cancelled => $"A later check was cancelled ({at}): {CheckWords.RunAgain}.",
                StaleReason.ZoneDoubted => $"Gordium isn't sure of the district since this check ({at}): confirm or change it, then {CheckWords.RunAgain}.",
                _ => $"The model changed since this check ({at}): {CheckWords.RunAgain}.",
            }, status);

        if (model.Views?.Sets is { IsAll: false } sets)
            return new PaneVerdict(NeedsReview, PartWords(sets), status);
        if (model.Views is null || work.Settled.Count == 0)
            return new PaneVerdict(NeedsReview, model.Views is null ? model.Headline : ResultViews.NoResults, status);
        if (model.State != Gordium.Worker.Verdict.Complies || work.Complies == 0)
            return new PaneVerdict(NeedsReview, NotWhole, status);
        // what it rests on said with it (review round 1: the caveat stood only under the folded Details)
        return new PaneVerdict(ComplyTitle, RuleCounts.Line(work.Settled) + ". " + ComplyCaveat, PanelStatus.Complies, SettledMean);
    }

    /// <summary>The verdict as the Results tab says it, ONE line (Ben, 2026-12-20): "Does not comply · 2 rules fail · 253 need
    /// input · 253 for architect review · 8 not checked yet", its title then its counts (the filters', in rules: <see cref="CountLine"/>), then what a partial check
    /// shows ("Showing zoning only"). Always drawn, never left out (the verdict stays visible).</summary>
    public static string OneLine(PaneVerdict verdict, string? showing = null)
    {
        ArgumentNullException.ThrowIfNull(verdict);
        return string.Join(" · ", new[] { verdict.Title, verdict.Line, showing }.Where(w => !string.IsNullOrWhiteSpace(w)));
    }

    /// <summary>A check of part of the code, said with how to finish it. Since GOD-7 the only one is "Check zoning only"
    /// (some of the five facts left blank): fill them in and check again. Never a control the pane no longer has (round 3
    /// of GOD-7: it said "turn every topic on under Details", and Details has no topics now).</summary>
    public static string PartWords(CheckSetsShown sets)
    {
        ArgumentNullException.ThrowIfNull(sets);
        var on = sets.Counts.Where(c => c.On).Select(c => c.Set.Key).ToList();
        return on is [FiveFacts.ZoningSet]
            ? ZoningOnlyWords
            : $"Part of the code was left out of this check: {CheckWords.RunAgain} to check all of it.";
    }

    /// <summary>What the list shows, said under the verdict where it isn't the whole check (the coordinator's final pass,
    /// 2026-12-08: with rules open a zoning-only check's top said only the counts, over every rule, and nothing of the view
    /// being zoning's alone): "Showing zoning only"; null for every topic on, or where the verdict's own line already says
    /// how to finish (nothing open). The count line is never changed (the calm pane's safety rule 4).</summary>
    public static string? Showing(ResultModel model, PaneVerdict verdict)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(verdict);
        if (model.Views?.Sets is not { IsAll: false } sets || verdict.Line == PartWords(sets))
            return null;
        return sets.Counts.Where(c => c.On).Select(c => c.Set.Key).ToList() is [FiveFacts.ZoningSet] ? ShowingZoningOnly : ShowingPart;
    }

    /// <summary>"Showing zoning only" (<see cref="Showing"/>).</summary>
    public const string ShowingZoningOnly = "Showing zoning only";

    /// <summary>Any other part of the code shown (none since GOD-7 but zoning only; an older model's kept choice).</summary>
    public const string ShowingPart = "Showing part of the code";

    /// <summary>A zoning-only check's words (<see cref="PartWords"/>).</summary>
    public static readonly string ZoningOnlyWords =
        $"Only zoning was checked: fill in the 5 facts in Project details and {CheckWords.RunAgain} to finish the check.";

    /// <summary>When stale counts are from, in PaneWords.StaleBefore's words.</summary>
    private static string StaleWhen(ResultModel model) => PaneWords.StaleBefore(model.StaleKind ?? StaleReason.ModelChanged);

    /// <summary>Said under "Does not comply" when the checker says so but no result the pane lists fails.</summary>
    public const string CheckerFails = "The checker says the design does not comply: see Details.";

    public const string DoesNotComply = "Does not comply";
    public const string NeedsReview = "Needs review";
    /// <summary>"Complies with the rules Gordium checks" (GOD-121): never said as compliance with the whole code; what Gordium
    /// checks is said under it (<see cref="ScopeLine"/>).</summary>
    public const string ComplyTitle = "Complies with the rules Gordium checks";

    /// <summary>Said after the counts of a design that complies: what Gordium doesn't check is the architect's.</summary>
    public const string ComplyCaveat = "Gordium doesn't check every part of the code: the code books below show what it covers.";


    /// <summary>Said when nothing is open but the check can't say the design complies (the checker doesn't, or nothing
    /// Gordium checked complies).</summary>
    public const string NotWhole = "Gordium can't say this design meets the code yet: see Details.";

    /// <summary>"2 rules fail · 253 need input · 253 for architect review · 8 not checked yet · Local zoning: not checked":
    /// every open rule, each once, zero counts left out, the first count naming rules; each filter's count is its button's
    /// (GOD-121: <see cref="PaneTree.FilterRules"/>, one unit everywhere), so the line, the buttons, the tree, the Summary
    /// and Excel (present.py's verdict_line, its copy) say the same numbers; a whole code book not checked here is named,
    /// never counted as a rule (<see cref="RuleWork.NotCheckedBooks"/>).</summary>
    /// <remarks><paramref name="done"/>: the rules for architect review ticked Reviewed in the pane (HandChecks), said
    /// beside their count: "253 for architect review (6 reviewed by you)"; they stay counted (GOD-30: a tick never
    /// changes a count). 0 (the badge, the Summary, Excel) says none.</remarks>
    public static string CountLine(RuleWork work, int done = 0)
    {
        ArgumentNullException.ThrowIfNull(work);
        var parts = new List<string>();
        var named = false;
        string Rules(int n)
        {
            if (named)
                return n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            named = true;
            return RuleCounts.RulesWords(n);
        }
        if (work.Fails.Count > 0)
            parts.Add($"{Rules(work.Fails.Count)} {(work.Fails.Count == 1 ? "fails" : "fail")}");
        // each filter's rules (an older checker that tells nothing apart: every rule in review Architect review's, as
        // its button says: review round 1)
        if (work.NeedsInput.Count > 0)
            parts.Add($"{Rules(work.NeedsInput.Count)} {(work.NeedsInput.Count == 1 ? "needs" : "need")} input");
        if (work.ForReview.Count > 0)
            parts.Add($"{Rules(work.ForReview.Count)} for architect review" + (done > 0 ? $" ({done} reviewed by you)" : ""));
        // the rules Gordium doesn't check yet counted; a whole code book it doesn't check here named by its own line
        // ("Local zoning: not checked": client-model eval of 2026-12-08, the line said "1 not checked yet" and never what)
        var notCheckedRules = work.NotChecked.Count - work.NotCheckedBooks.Count;
        if (notCheckedRules > 0)
            parts.Add($"{Rules(notCheckedRules)} not checked yet");
        parts.AddRange(work.NotCheckedBooks);
        if (work.LawsDown.Count > 0)
            parts.Add(work.LawsDown.Count == 1 ? "1 law didn't run" : $"{work.LawsDown.Count} laws didn't run");
        return string.Join(" · ", parts);
    }

    // ---- the list ---------------------------------------------------------------------------------------------

    /// <summary>The calm list: the filter buttons, then the one tree (pruned by the filter chosen, by chapter; a fail never
    /// pruned; GOD-12 item 7 retired "Needs you"'s flat list of questions and fixes, and its view); then Details
    /// (folded: the counts and the facts). A search shows the plain list's matching rows, as every view does. Null when
    /// the answer sends no check sets (an older worker: the pane lists What to fix as before).</summary>
    public static IReadOnlyList<ListEntry>? Layout(ResultViewsModel model, IReadOnlyList<ListRow> placed, IReadOnlySet<string> open,
                                                   string? query, IReadOnlyDictionary<string, string>? labels, bool stale,
                                                   IReadOnlyList<SetupField>? fields = null, SetupDraft? draft = null,
                                                   HandChecks? checks = null, bool grouped = true,
                                                   IReadOnlyDictionary<string, ElementFacts>? facts = null, bool checkerFails = false)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(placed);
        ArgumentNullException.ThrowIfNull(open);
        if (model.Sets is null || model.Source is null || TopicView.Of(model, fields, draft) is null)
            return null;
        if (ResultList.Terms(query).Count > 0)
            return ResultList.Layout(placed, ListFilter.All, query, labels, stale);
        var byId = placed.ToDictionary(p => p.Row.Id, StringComparer.Ordinal);
        var entries = new List<ListEntry>();
        var tally = PaneTree.Count(model, checks);
        var filter = PaneTree.FilterOf(open);
        // the buttons count what the verdict line counts (RuleWork), the tree's books adding up to them (safety rule 4);
        // the rules done by hand said apart, still counted to check by hand (HandChecks rule 3)
        // every button counts rules (GOD-121), its filter's (PaneTree.FilterRules); each result's jobs still say its word
        var jobs = PaneJobs.Of(model, checks);
        entries.Add(new FilterBarEntry(PaneTree.Buttons(model.Work, HandChecks.DoneRules(model.Work, checks)), filter, stale));
        // Architect review: one sentence first, what the list is and that Reviewed never makes a rule pass (GOD-30)
        if (filter == PaneFilter.Review)
            entries.Add(new ReviewIntroEntry(stale));
        // what holds most results back, said once with its reach and whose fix it is (GOD-18), under All
        Blockers.Entries(entries, model, filter, stale);
        // the fails as a numbered comment letter (the pane redesign, 2026-12-20), above the tree under All and alone under
        // Fail: every failing rule once, the letter's count the verdict's
        if (filter is PaneFilter.All or PaneFilter.Fail)
            Letter(entries, model, filter, stale, checkerFails);
        // every other filter prunes the one tree, its results under flat "Book · section" headings, and a grey line for
        // each book it shows nothing of; under All the full tree, by book, chapter and section (GOD-12 item 7: no flat
        // list of questions and fixes)
        // (grouped false: every result its own row, as before GOD-17: what the eval compares the groups with)
        // (facts: what Revit read of the results' elements, their types and levels, that splits a group: GOD-17)
        if (filter == PaneFilter.All)
            entries.Add(new OverlineEntry(OverlineEntry.TreeWords));
        if (filter == PaneFilter.Fail)
        {
            // the letter is the Fail filter's list: of the tree, only the grey lines of the books holding no fail
            var tree = new List<ListEntry>();
            PaneTree.Entries(tree, model, tally, filter, open, byId, stale, fields, draft, jobs, grouped, facts, checks);
            entries.AddRange(tree.OfType<HiddenBookEntry>());
        }
        else
            PaneTree.Entries(entries, model, tally, filter, open, byId, stale, fields, draft, jobs, grouped, facts, checks);
        var detailsOpen = open.Contains(DetailsKey);
        entries.Add(new DetailsEntry(DetailsKey, detailsOpen));
        if (detailsOpen)
            entries.Add(new DetailsTopEntry());
        return entries;
    }

    /// <summary>The fails' letter (FailLetter): its overline, then each item, under a book heading where two books fail;
    /// under the Fail filter with nothing failing, "No rules fail.".</summary>
    private static void Letter(List<ListEntry> entries, ResultViewsModel model, PaneFilter filter, bool stale, bool checkerFails)
    {
        var fails = FailLetter.Of(model);
        if (fails.Count == 0)
        {
            if (filter == PaneFilter.Fail)
                entries.Add(new NoFailsEntry(NoFailsEntry.WordsFor(checkerFails, model.Sets?.OffFailsWords), stale));
            return;
        }
        entries.Add(new OverlineEntry(OverlineEntry.FailsWords));
        var headed = FailLetter.Headed(fails);
        string? book = null;
        foreach (var f in fails)
        {
            if (headed && f.Book != book)
            {
                book = f.Book;
                entries.Add(new FailHeadEntry(f.Book, fails.Count(x => x.Book == f.Book), stale));
            }
            entries.Add(new FailItemEntry(f, stale));
        }
    }

    private static IEnumerable<ResultRow> RowsUnder(CodeNode n) => n.Rows.Concat(n.Children.SelectMany(RowsUnder));

    /// <summary>The code book each result is listed under (the top node of By code's tree holding it), by result id.</summary>
    public static IReadOnlyDictionary<string, string> BookOf(ResultViewsModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var books = new Dictionary<string, string>(StringComparer.Ordinal);
        void Walk(CodeNode n, string book)
        {
            foreach (var r in n.Rows)
                books.TryAdd(r.Id, book);
            foreach (var c in n.Children)
                Walk(c, book);
        }
        foreach (var book in model.Code)
            Walk(book, book.Title);
        return books;
    }

    /// <summary>Things grouped by the code book of their first result, in the books' order (results in no book last, as
    /// <see cref="ResultViews.Unplaced"/>).</summary>
    private static List<(string Book, List<T> Items)> ByBook<T>(ResultViewsModel model, IEnumerable<T> items, Func<T, IEnumerable<ResultRow>> rows)
    {
        var books = BookOf(model);
        var order = model.Code.Select(b => b.Title).Distinct(StringComparer.Ordinal).ToList();
        var grouped = items.GroupBy(i => rows(i).Select(r => books.TryGetValue(r.Id, out var b) ? b : null).FirstOrDefault(b => b is not null)
                                         ?? ResultViews.Unplaced, StringComparer.Ordinal)
                           .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        var list = new List<(string, List<T>)>();
        foreach (var b in order.Append(ResultViews.Unplaced).Distinct(StringComparer.Ordinal))
            if (grouped.TryGetValue(b, out var mine))
                list.Add((b, mine));
        return list;
    }

    // ---- Details' words ------------------------------------------------------------------------------------------

    /// <summary>The full sentence under Details (the design's "the full sentence opens under Details"): the headline as
    /// the pane said it before (<see cref="ResultViews.HeadlineOf"/>), in the calm pane's words (its
    /// "for you to confirm against the code" is "to check by hand", the stack's name); while the verdict isn't Complies,
    /// never a pass word (safety rule 2): "Nothing fails yet." is left off and "complies" said as "meets the code".</summary>
    public static string DetailsSentence(ResultModel model, IReadOnlyList<SetupField>? fields, SetupDraft? draft, DateTime checkedAt)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (model.Views is not { } views)
            return model.Headline;
        var said = ResultViews.InView(ResultViews.HeadlineOf(views, fields, draft), ResultsViewKind.Topics, views.Sets is not null);
        return Calmed(said, Verdict(model, checkedAt).Title == ComplyTitle, Whole(views), views.Work);
    }

    /// <summary>Details' counts (GOD-121: rules everywhere, the buttons' numbers): of the whole check, the verdict line's
    /// counts and then the rules settled ("2 rules fail · 253 need input · 253 for architect review · 8 not checked yet ·
    /// 13 comply · 1 met (as you stated) · 362 don't apply"), never the results or the checker's parts ("(1647 results);
    /// Egress: 626 parts need review", a third unit: the log keeps them); of part of the check (sets off), the sets on's
    /// rules (<see cref="ResultViewsModel.Summary"/>), as before.</summary>
    public static string DetailsLine(ResultModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (model.Views is not { } v)
            return model.CountsSaid;
        if (!Whole(v))
            return v.Summary;
        var open = CountLine(v.Work);
        // the first count names rules: the open part's, where it has one (a book not checked or a law that didn't run
        // alone names none: review round 3)
        var named = System.Text.RegularExpressions.Regex.IsMatch(open, @"\d+ rules?\b");
        var settled = RuleCounts.Said.Select(s => v.Work.Settled.FirstOrDefault(t => t.Verdict == s)).OfType<RuleTally>()
                                     .Select((t, i) => RuleCounts.Words(t, first: !named && i == 0));
        return string.Join(" · ", new[] { open }.Where(w => w.Length > 0).Concat(settled));
    }

    /// <summary>What Details' counts count, on hover, for the whole check where the verdict line counts: rules, the
    /// buttons' counts (fail, needs input, architect review) then the rules settled; what has no button said apart
    /// (GOD-121; orchestrator round 5, F8: "not checked yet" has no button).</summary>
    public const string DetailsMean = "Rules, each counted once at its worst result: the fail, needs input and architect review counts are the " +
                                      "verdict line's and the filter buttons', then the rules settled; rules not checked yet, a law that didn't run " +
                                      "and a book not checked are said apart.";

    /// <summary>What Details' counts count with some check sets off (orchestrator round 4, F7): the rules of the topics
    /// shown, which aren't the buttons' and the verdict line's (they count every rule).</summary>
    public const string PartDetailsMean = "Rules of the topics shown, each counted once; the filter buttons and the verdict line count every rule.";

    /// <summary>What Details' counts count for the whole check where the verdict line says no counts (nothing open: round 5,
    /// F9): the rules settled; nothing is not checked there (round 6, F13: not checked yet counts as open).</summary>
    public const string SettledDetailsMean = "Rules settled, each counted once.";

    /// <summary>What Details' counts count with some check sets off where the verdict line says no counts (round 6, F12):
    /// the topics shown's rules, never "the verdict line's".</summary>
    public const string PartSettledDetailsMean = "Rules of the topics shown, each counted once; the filter buttons count every rule.";

    /// <summary>Details' hover for this model: with sets off, <see cref="PartDetailsMean"/> where the verdict line counts, else
    /// <see cref="PartSettledDetailsMean"/> (round 6, F12); for the whole check,
    /// <see cref="DetailsMean"/> where the verdict line counts (its <see cref="PaneVerdict.Mean"/> is <see cref="VerdictMean"/>),
    /// else <see cref="SettledDetailsMean"/> (round 5, F9: never "the verdict line's counts" beside a line with none).</summary>
    public static string DetailsMeanOf(ResultModel model, DateTime checkedAt)
    {
        ArgumentNullException.ThrowIfNull(model);
        var counts = Verdict(model, checkedAt).Mean == VerdictMean;
        if (model.Views is { } v && !Whole(v))
            return counts ? PartDetailsMean : PartSettledDetailsMean;
        return counts ? DetailsMean : SettledDetailsMean;
    }

    /// <summary>The verdict line's hover where it is a count line (<see cref="CountLine"/>): rules over the whole check, the
    /// buttons' counts (orchestrator round 3, F5: it said the old parts and results; round 4, F7: never "and Details", whose
    /// counts differ with sets off or stale, and only on a line that counts; round 5, F8: "not checked yet" has no button,
    /// said apart).</summary>
    public const string VerdictMean = "Rules, each counted once at its worst result, over the whole check: the fail, needs input and architect " +
                                      "review counts are the filter buttons'; rules not checked yet, a law that didn't run and a book not checked are said apart.";

    /// <summary>The Complies line's hover: the rules settled (only Pass of them has a button).</summary>
    public const string SettledMean = "Rules settled, each counted once.";

    /// <summary>Details' count line of the topics shown (the pane's summary line), in the calm pane's words.</summary>
    public static string DetailsCounts(ResultModel model, string line, DateTime checkedAt)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(line);
        return Calmed(line, Verdict(model, checkedAt).Title == ComplyTitle, model.Views is not { } v || Whole(v));
    }

    /// <summary>Words of the pane before the calm one, said as the calm pane says them: "for architect review" for "for you
    /// to confirm against the code" (GOD-30: never "check by hand"); and, unless the design may be said to comply (<paramref name="mayComply"/>), with no
    /// pass word: "Nothing fails yet." left off, "Nothing fails and nothing needs review" said as "Nothing needs review",
    /// "Every result Gordium checked complies." as "Nothing is open in the topics shown.", and any other "complies" as
    /// "meets the code".</summary>
    public static string Calmed(string words, bool mayComply, bool whole = true, RuleWork? work = null)
    {
        ArgumentNullException.ThrowIfNull(words);
        // the split of the rules in review, said as rules in the filters' words (GOD-121: "818 rules need input and 226
        // rules are for architect review", the buttons' numbers), never a second name for the same count (the live eval's
        // U8); of part of the check (<paramref name="whole"/> false: some check sets off), whose counts are the sets on's,
        // not the buttons' (every rule), in words of its own, never the filters' names over other numbers (review round 2)
        var s = System.Text.RegularExpressions.Regex.Replace(words,
            @"\b(\d+) (needs?) something from you and (\d+) (is|are) for you to confirm against the code",
            m => Split(m, whole, work), System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        // nothing asked of the architect: every rule in review to confirm, a law that didn't run among them said apart
        s = System.Text.RegularExpressions.Regex.Replace(s,
            @"\b(\d+) (rules?(?: \(\d+ places?\))? needs? review): (?:it|each) is for you to confirm against the code",
            m => AllReview(m, whole, work) ?? m.Value, System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        s = s.Replace("for you to confirm against the code", "for architect review", StringComparison.Ordinal);
        if (mayComply)
            return s;
        s = s.Replace("Nothing fails yet. ", "", StringComparison.Ordinal)
             .Replace("Nothing fails and nothing needs review", "Nothing needs review", StringComparison.Ordinal)
             .Replace(ResultViews.AllComply, "Nothing is open in the topics shown.", StringComparison.Ordinal)
             .Replace("complies", "meets the code", StringComparison.Ordinal)
             .Replace("Complies", "Meets the code", StringComparison.Ordinal)
             .Replace("All comply", "All meet the code", StringComparison.Ordinal);
        // "13 comply" and "12 rules comply" too (review rounds 1 and 2 of PR C), never "does not comply"
        s = System.Text.RegularExpressions.Regex.Replace(s, @"(?<=\d (?:rules? )?)comply\b", "meet the code");
        return s.Length > 0 ? char.ToUpperInvariant(s[0]) + s[1..] : s;
    }

    /// <summary>The verdict's line as the printed Summary says it: the pane's Details named as the pane's (paper has no
    /// Details; review round 1 of PR C). The counts are the pane's, word for word.</summary>
    public static string Printed(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.Replace("under Details", "under Details in Gordium's pane", StringComparison.Ordinal)
                   .Replace("see Details.", "see Details in Gordium's pane.", StringComparison.Ordinal);
    }

    // ---- the way to a result ----------------------------------------------------------------------------------

    /// <summary>The keys to open so a result shows in the calm list: the way to it in its code book (the tree's keys:
    /// <see cref="ResultViewList.PathTo"/>); else none. The caller lets go of the filter (a filter may prune it).</summary>
    public static IReadOnlyList<string> PathTo(ResultViewsModel model, string rowId, IReadOnlyList<SetupField>? fields = null,
                                               SetupDraft? draft = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(rowId);
        return ResultViewList.PathTo(model, ResultsViewKind.ByCode, rowId, fields, draft);
    }

    /// <summary>Where a result's page's "Answer N questions" goes in the calm list (GOD-12 item 7): the filter of its
    /// questions' job (Needs input, GOD-20: a fact about the project or a checklist line; an open question about the law
    /// has no question here, so no way), opened down to the result (its book, chapter and section), the keyboard on the
    /// result's <see cref="AnswerFocus"/>; null when the result asks no question there.</summary>
    public static (IReadOnlyList<string> Keys, string? Focus)? AnswerWay(ResultViewsModel model, string rowId,
                                                                        IReadOnlyList<SetupField>? fields = null, SetupDraft? draft = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(rowId);
        if (!Asks(model, fields, draft).Any(a => IsQuestion(a.Card.Kind) && a.Question is not null && a.Card.Rows.Any(r => r.Id == rowId)))
            return null;
        var jobs = PaneJobs.Of(model);
        PaneFilter? filter = jobs.Asks(rowId, Job.Question) || jobs.Asks(rowId, Job.Checklist) ? PaneFilter.NeedsInput : null;
        if (filter is not { } f)
            return null;
        var path = PathTo(model, rowId, fields, draft);
        if (path.Count == 0)
            return null;
        return ([PaneTree.FilterKey(f), .. path], rowId);
    }

    /// <summary>The key of question <paramref name="cardKey"/> asked on result <paramref name="rowId"/>'s own row in the
    /// tree (PaneTree.Entries): each question a result asks its own line (review round 1 of GOD-12 PR 7).</summary>
    public static string OnRowKey(string rowId, string cardKey) => OnRowPrefix(rowId) + cardKey;

    /// <summary>What every <see cref="OnRowKey"/> of result <paramref name="rowId"/> starts with.</summary>
    public static string OnRowPrefix(string rowId) => "onrow|" + rowId + "|";

    /// <summary>The line the keyboard goes to for <see cref="AnswerWay"/>'s result: its first question, where it is asked
    /// on the result's own row (<see cref="OnRowKey"/>), else the result's row (its section asks the question on an
    /// earlier row).</summary>
    public static int AnswerFocus(IReadOnlyList<ListEntry> entries, string rowId)
    {
        ArgumentNullException.ThrowIfNull(entries);
        for (var i = 0; i < entries.Count; i++)
            if (entries[i] is QuestionEntry { Key: var k } && k.StartsWith(OnRowPrefix(rowId), StringComparison.Ordinal))
                return i;
        for (var i = 0; i < entries.Count; i++)
            if (entries[i] is ListRowEntry r && r.Row.Row.Id == rowId)
                return i;
        // folded in its issue group (GOD-17 review round 1): the group's line, whose question is asked under it
        for (var i = 0; i < entries.Count; i++)
            if (entries[i] is IssueGroupEntry g && g.Group.Holds.Contains(rowId))
                return i;
        return -1;
    }

    /// <summary>An ask the architect can act on: its card (every rule waiting on it), the question where it is one, and
    /// how many rules ask it (what is said beside it and what it is ranked by: never what answering it alone settles).</summary>
    public sealed record TopAsk(FixCard Card, ProjectQuestion? Question, int Rules);

    /// <summary>Every ask the architect can act on (<see cref="ResultViews.FromYou(FixKind)"/>), from every rule, ranked by
    /// how many rules ask each (then the answer's order): the number said beside it; the questions as the questions card
    /// asks them (a follow-up held back until its parent is answered is asked on its parent).</summary>
    public static IReadOnlyList<TopAsk> Asks(ResultViewsModel model, IReadOnlyList<SetupField>? fields, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(model);
        var asks = new List<TopAsk>();
        foreach (var g in (model.WholeFix ?? model.Fix).Where(g => ResultViews.FromYou(g.Kind)))
        {
            var cards = g.Kind == FixKind.Answer
                ? ProjectQuestions.Of(g, fields, draft).Select(q => (q.Card, (ProjectQuestion?)q))
                : g.Cards.Select(c => (c, (ProjectQuestion?)null));
            foreach (var (c, q) in cards)
            {
                // the rules that ask it, each once: the number said beside it ("Asked by 67 rules": ProjectQuestions.AskedByWords
                // of the same rows), so the ranking and the words are one number (client-model eval of 2026-12-08); a
                // card's rows are all in review (ResultViews.FixGroups), so none is counted that isn't
                var rules = c.Rows.Any(r => r.Verdict == Gordium.Worker.Verdict.NeedsReview) ? RuleCounts.Rules(c.Rows) : 0;
                if (rules > 0)
                    asks.Add(new TopAsk(c, q, rules));
            }
        }
        return [.. asks.Select((a, i) => (a, i)).OrderByDescending(x => x.a.Rules).ThenBy(x => x.i).Select(x => x.a)];
    }

    /// <summary>The questions group whose Save writes the answers (the questions card's, the topics' too).</summary>
    private static FixGroup? AnswersGroup(ResultViewsModel model) =>
        model.Fix.FirstOrDefault(g => g.Kind == FixKind.Answer) ?? model.WholeFix?.FirstOrDefault(g => g.Kind == FixKind.Answer);
}
