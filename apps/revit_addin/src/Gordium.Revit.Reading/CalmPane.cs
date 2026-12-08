using Gordium.Worker;

namespace Gordium.Revit.Reading;

// The calm results pane (docs/decisions/2026-12-07_calm_pane.md; Ben approved the design on 2026-12-07, and on the same
// day GOD-7: no phase and no topics view, the results by code book only): the verdict in one line and one count line,
// then three stacks in a fixed order: what fails (always open, always first), the questions for you (the 3 that hold the
// most rules), and the rules to check by hand (folded, by code book); then every code book Gordium checks, one line each
// (opened, its chapters, sections and rules); then Details (folded): the full counts and the facts. Every topic is
// always on (GOD-7: no phase or preset turns one off), but for "Check zoning only" (some of the five facts left blank):
// stamped partial, its verdict never Complies, saying how to finish (PartWords). Revit-free and tested (CalmPaneTests); the pane only draws these
// entries. Its safety rules, each pinned by a test:
//   1. the verdict is worked out over every rule (RuleWork: ticked and unticked topics, folded and open stacks), and
//      the count line always says how many rules are to check by hand when any are;
//   2. "Complies" is said only when nothing fails, nothing waits on you, nothing is to check by hand or not checked,
//      nothing is stale, every topic is on and the checker itself says the design complies;
//   3. a fail is never folded;
//   4. the counts are the RuleWork's, as the ribbon's badge and the exports (PR C) take them.

/// <summary>The verdict at the top of the pane: its title ("Does not comply", "Needs review", "Complies"), its one count
/// line ("1 fail · 166 rules wait on you · 244 to check by hand") and its glyph.</summary>
public sealed record PaneVerdict(string Title, string Line, PanelStatus Status);

/// <summary>"FAILS (2)": the head of the fails stack, always open (safety rule 3).</summary>
public sealed record FailsHeadEntry(int Rules, bool Stale) : ListEntry
{
    public string Words => $"Fails ({Rules})";
}

/// <summary>One failing rule on one line: its name, its code section (where its name doesn't already say it), its
/// places, Show (every place's elements); opened, its places, each its row.</summary>
public sealed record FailLineEntry(string Key, string Name, string? Section, IReadOnlyList<string> Places,
                                   IReadOnlyList<ResultRow> Rows, PanelStatus Status, bool Open) : ListEntry
{
    /// <summary>"BCNYS 903.2.8 · Level 1, Level 2", "Level 1, Level 2 and 3 more", or "2 places" when the places
    /// have no names.</summary>
    public string Sub
    {
        get
        {
            var places = Places.Count == 0 ? (Rows.Count == 1 ? "1 place" : $"{Rows.Count} places")
                : Places.Count <= CalmPane.PlacesNamed ? string.Join(", ", Places)
                : string.Join(", ", Places.Take(CalmPane.PlacesNamed)) + $" and {Places.Count - CalmPane.PlacesNamed} more";
            return Section is { Length: > 0 } s ? $"{s} · {places}" : places;
        }
    }
}

/// <summary>"QUESTIONS FOR YOU": the head of the top asks.</summary>
public sealed record QuestionsHeadEntry(int Shown, int All) : ListEntry
{
    public const string Words = "Questions for you";
}

/// <summary>"More questions, by code book (31) ›", "Fix the model (12) ›": a fold of the asks of one kind not in the
/// questions stack, named for what it holds and counting it (client-model eval of 2026-12-08: "More questions (213)" held
/// 34 questions); opened, those asks under the code book their results are in (GOD-7: the results by code book only).</summary>
public sealed record MoreByBookEntry(string Key, int More, bool Open) : ListEntry
{
    public const string Words = "More questions, by code book ›";
    public const string MarksWords = "Marks to set in the model ›";
    public const string FixesWords = "Fix the model ›";
    public const string MeasureWords = "Measure or survey by hand ›";

    /// <summary>The fold's name ("More questions, by code book ›" unless set).</summary>
    public string Title { get; init; } = Words;

    /// <summary>"More questions, by code book (31) ›" folded, "More questions, by code book" open.</summary>
    public string Shown => Open ? Title.TrimEnd('›', ' ') : $"{Title.TrimEnd('›', ' ')} ({More}) ›";
}

/// <summary>"› Check by hand (244 rules)": the rules Gordium leaves to the architect's reading of the code, folded;
/// opened, grouped by code book, one line per rule.</summary>
public sealed record ByHandEntry(string Key, int Rules, bool Open) : ListEntry
{
    public string Words => $"Check by hand ({RuleCounts.RulesWords(Rules)})";

    /// <summary>What the stack holds, said under it when open and on hover.</summary>
    public const string Means = "Gordium can't decide these: read the code's words and check the design meets them. " +
                                "They stay Needs review, counted in the verdict above, until you do.";
}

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
    /// <summary>The questions shown before "More questions, by code book" (Ben's decision 2 of 2026-12-07: the top 3).</summary>
    public const int TopAsks = 3;

    /// <summary>A fail line's places named before "and N more".</summary>
    public const int PlacesNamed = 3;

    /// <summary>The open keys of the folded stacks.</summary>
    public const string ByHandKey = "calm:by_hand";
    public const string DetailsKey = "calm:details";
    public const string MoreKey = "calm:more_questions";
    public const string MarksKey = "calm:more_marks";
    public const string FixesKey = "calm:more_fixes";
    public const string ByHandAsksKey = "calm:more_measures";

    /// <summary>Whether an ask is a question for the architect (a fact about the project, or how the law reads here): what
    /// the questions stack and "More questions" hold. Marks, fixes in the model and what to measure or survey by hand
    /// are each in a fold of their own.</summary>
    public static bool IsQuestion(FixKind kind) => kind is FixKind.Answer or FixKind.OpenQuestion;

    /// <summary>The scope of the top asks' keys (never the same key as the same ask inside its topic).</summary>
    public static string AskKey(FixCard card) => "you|" + ResultViewList.CardKey(card);

    /// <summary>The scope of the rule lines in the check-by-hand stack, per code book.</summary>
    public static string ByHandScope(string? book) => "byhand:" + (book ?? "");

    /// <summary>The key of a code book's line in the calm list (the code tree's own key for its top node).</summary>
    public static string BookKey(int index) => "/" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);

    // ---- the verdict ------------------------------------------------------------------------------------------

    /// <summary>The words that may be said only of a design with nothing open (safety rule 2).</summary>
    public static IReadOnlyList<string> PassWords { get; } = ["Complies", "complies", "Nothing fails", "All comply"];

    /// <summary>The verdict of <paramref name="model"/> checked at <paramref name="checkedAt"/>, over every rule
    /// (<see cref="RuleWork"/>), whatever the topics ticked.</summary>
    public static PaneVerdict Verdict(ResultModel model, DateTime checkedAt)
    {
        ArgumentNullException.ThrowIfNull(model);
        var work = model.Views?.Work ?? RuleWork.None;
        var stale = model.Stale is not null;
        var at = checkedAt.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        string Stamp(string title) => stale ? PaneWords.StaleState(title, checkedAt) : title;
        var status = stale ? PanelStatus.Stale : PanelStatus.Review;
        // stale: the counts are the last check's, said so ("Before the model changed: 1 fail · …"), never as current
        // (review round 1: the line read as current under the stamped title while the badge showed only the clock)
        string Counted(string line) => stale ? $"{char.ToUpperInvariant(StaleWhen(model)[0])}{StaleWhen(model)[1..]}: {line}" : line;
        if (work.Fails.Count > 0)
            return new PaneVerdict(Stamp(DoesNotComply), Counted(CountLine(work)), stale ? PanelStatus.Stale : PanelStatus.Fails);
        // the checker's own "does not comply" is never softened, even with no failing row the add-in can show
        // (review round 1)
        if (model.State == Gordium.Worker.Verdict.DoesNotComply)
            return new PaneVerdict(Stamp(DoesNotComply), Counted(work.Open > 0 ? CountLine(work) : CheckerFails), stale ? PanelStatus.Stale : PanelStatus.Fails);
        if (work.Open > 0)
            return new PaneVerdict(Stamp(NeedsReview), Counted(CountLine(work)), status);
        // nothing open: still never "Complies" while the model changed, a topic is off, the checker doesn't say the
        // design complies, or no rule complies (what doesn't apply or is met as you stated alone is no pass)
        if (stale)
            return new PaneVerdict(Stamp(NeedsReview), model.StaleKind == StaleReason.Cancelled
                ? $"A later check was cancelled ({at}): check again." : $"The model changed since this check ({at}): check again.", status);

        if (model.Views?.Sets is { IsAll: false } sets)
            return new PaneVerdict(NeedsReview, PartWords(sets), status);
        if (model.Views is null || work.Settled.Count == 0)
            return new PaneVerdict(NeedsReview, model.Views is null ? model.Headline : ResultViews.NoResults, status);
        if (model.State != Gordium.Worker.Verdict.Complies || work.Complies == 0)
            return new PaneVerdict(NeedsReview, NotWhole, status);
        // what it rests on said with it (review round 1: the caveat stood only under the folded Details)
        return new PaneVerdict(ComplyTitle, RuleCounts.Line(work.Settled) + ". " + ComplyCaveat, PanelStatus.Complies);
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
            : "Part of the code was left out of this check: check again to check all of it.";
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
    public const string ZoningOnlyWords = "Only zoning was checked: fill in the 5 facts in Setup and check again to finish the check.";

    /// <summary>When stale counts are from, in PaneWords.StaleBefore's words.</summary>
    private static string StaleWhen(ResultModel model) => PaneWords.StaleBefore(model.StaleKind ?? StaleReason.ModelChanged);

    /// <summary>Said under "Does not comply" when the checker says so but no result the pane lists fails.</summary>
    public const string CheckerFails = "The checker says the design does not comply: see Details.";

    public const string DoesNotComply = "Does not comply";
    public const string NeedsReview = "Needs review";
    public const string ComplyTitle = "Complies";

    /// <summary>Said after the counts of a design that complies: what Gordium doesn't check is the architect's.</summary>
    public const string ComplyCaveat = "Gordium doesn't check every part of the code: the code books below show what it covers.";


    /// <summary>Said when nothing is open but the check can't say the design complies (the checker doesn't, or nothing
    /// Gordium checked complies).</summary>
    public const string NotWhole = "Gordium can't say this design meets the code yet: see Details.";

    /// <summary>"1 fail · 166 rules wait on you · 244 to check by hand · 8 not checked yet · Local zoning: not checked":
    /// every open rule, each once, zero counts left out; the first count after the fails names rules; a whole code book
    /// not checked here is named, never counted as a rule (<see cref="RuleWork.NotCheckedBooks"/>).</summary>
    public static string CountLine(RuleWork work)
    {
        ArgumentNullException.ThrowIfNull(work);
        var parts = new List<string>();
        if (work.Fails.Count > 0)
            parts.Add(work.Fails.Count == 1 ? "1 fail" : $"{work.Fails.Count} fails");
        var named = false;
        string Rules(int n)
        {
            if (named)
                return n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            named = true;
            return RuleCounts.RulesWords(n);
        }
        // an older checker that sends no asks: its rules in review are said to need review (nothing is asked of you)
        if (work.FromYou.Count > 0)
            parts.Add(work.Told ? $"{Rules(work.FromYou.Count)} {(work.FromYou.Count == 1 ? "waits" : "wait")} on you"
                                : $"{Rules(work.FromYou.Count)} {(work.FromYou.Count == 1 ? "needs" : "need")} review");
        if (work.ByHand.Count > 0)
            parts.Add($"{Rules(work.ByHand.Count)} to check by hand");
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

    // ---- the stacks -------------------------------------------------------------------------------------------

    /// <summary>The calm list: the fails (every one, always open), the top questions and "More questions, by code
    /// book", the check-by-hand stack (folded, by code book), every code book (one line each, as By code drew them), and
    /// Details (folded: the counts and the facts). A search shows the plain list's matching rows, as every view does.
    /// Null when the answer sends no check sets (an older worker: the pane lists What to fix as before).</summary>
    public static IReadOnlyList<ListEntry>? Layout(ResultViewsModel model, IReadOnlyList<ListRow> placed, IReadOnlySet<string> open,
                                                   string? query, IReadOnlyDictionary<string, string>? labels, bool stale,
                                                   IReadOnlyList<SetupField>? fields = null, SetupDraft? draft = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(placed);
        ArgumentNullException.ThrowIfNull(open);
        if (model.Sets is null || model.Source is null || TopicView.Of(model, fields, draft) is not { } topics)
            return null;
        if (ResultList.Terms(query).Count > 0)
            return ResultList.Layout(placed, ListFilter.All, query, labels, stale);
        var byId = placed.ToDictionary(p => p.Row.Id, StringComparer.Ordinal);
        var entries = new List<ListEntry>();
        void Rows(IEnumerable<ResultRow> rows)
        {
            foreach (var r in rows)
                if (byId.TryGetValue(r.Id, out var p))
                    entries.Add(new ListRowEntry(p));
        }
        // 1. every fail, from every topic, on or off, in the topics' order: never folded (safety rule 3)
        var fails = ResultViewList.Pinned(topics);
        if (fails.Count > 0)
        {
            var lines = FailLines(fails, open, byId, stale);
            entries.Add(new FailsHeadEntry(lines.Count, stale));
            foreach (var line in lines)
            {
                entries.Add(line);
                if (line.Open)
                    Rows(line.Rows);
            }
        }
        // 2. the questions for you: the questions asked by the most rules, from every topic; then every other ask, each
        // kind folded under its own name (client-model eval of 2026-12-08: "More questions (213)" held 34 questions,
        // the rest model fixes, marks and things to measure by hand)
        var all = Asks(model, fields, draft);
        var asks = all.Where(a => IsQuestion(a.Card.Kind)).ToList();
        if (asks.Count > 0)
        {
            var top = asks.Take(TopAsks).ToList();
            entries.Add(new QuestionsHeadEntry(top.Count, asks.Count));
            foreach (var a in top)
            {
                var key = AskKey(a.Card);
                var aOpen = open.Contains(key);
                var status = ResultViewList.StatusOf(a.Card.Kind, a.Card.Rows, stale);
                if (a.Question is { } q && fields is not null)
                    entries.Add(new QuestionEntry(q, key, aOpen, status));
                else
                    entries.Add(new FixCardEntry(a.Card, key, aOpen, status));
                if (aOpen)
                    Rows(a.Card.Rows);
            }
            var questions = fields is null ? [] : top.Select(a => a.Question).OfType<ProjectQuestion>().Where(q => q.Field is not null).ToList();
            if (questions.Count > 0 && AnswersGroup(model) is { } group)
                entries.Add(new AnswerFootEntry(group, questions, null) { Elsewhere = ResultViewList.Elsewhere(model, group, questions, fields, draft) });
        }
        // every other ask, under the code book its results are in (GOD-7), each asked once: the other questions, then
        // each other kind of ask in its own fold, named for what it holds
        foreach (var (foldKey, words, rest) in new[]
                 {
                     (MoreKey, MoreByBookEntry.Words, asks.Skip(TopAsks).ToList()),
                     (MarksKey, MoreByBookEntry.MarksWords, all.Where(a => a.Card.Kind == FixKind.Mark).ToList()),
                     (FixesKey, MoreByBookEntry.FixesWords, all.Where(a => a.Card.Kind == FixKind.FixModel).ToList()),
                     (ByHandAsksKey, MoreByBookEntry.MeasureWords, all.Where(a => a.Card.Kind is FixKind.Measure or FixKind.Survey).ToList()),
                 })
        {
            if (rest.Count > 0)
            {
                var moreOpen = open.Contains(foldKey);
                entries.Add(new MoreByBookEntry(foldKey, rest.Count, moreOpen) { Title = words });
                if (moreOpen)
                {
                    foreach (var (book, mine) in ByBook(model, rest, a => a.Card.Rows))
                    {
                        entries.Add(new ListSubheading((foldKey == MoreKey ? "more" : foldKey) + ":" + book, book,
                                                       stale ? PanelStatus.Stale : PanelStatus.Review));
                        foreach (var a in mine)
                        {
                            var key = AskKey(a.Card);
                            var aOpen = open.Contains(key);
                            var status = ResultViewList.StatusOf(a.Card.Kind, a.Card.Rows, stale);
                            if (a.Question is { } q && fields is not null)
                                entries.Add(new QuestionEntry(q, key, aOpen, status));
                            else
                                entries.Add(new FixCardEntry(a.Card, key, aOpen, status));
                            if (aOpen)
                                Rows(a.Card.Rows);
                        }
                    }
                    var moreQuestions = fields is null ? [] : rest.Select(a => a.Question).OfType<ProjectQuestion>().Where(q => q.Field is not null).ToList();
                    if (moreQuestions.Count > 0 && AnswersGroup(model) is { } moreGroup)
                        entries.Add(new AnswerFootEntry(moreGroup, moreQuestions, null) { Elsewhere = ResultViewList.Elsewhere(model, moreGroup, moreQuestions, fields, draft) });
                }
            }
        }
        // 3. the rules to check by hand, folded, grouped by code book when opened
        if (model.Work.ByHand.Count > 0)
        {
            var handOpen = open.Contains(ByHandKey);
            entries.Add(new ByHandEntry(ByHandKey, model.Work.ByHand.Count, handOpen));
            if (handOpen)
                foreach (var (book, rows) in ByHandRows(model))
                {
                    entries.Add(new ListSubheading(ByHandScope(book), $"{book} · {RuleCounts.RulesWords(RuleCounts.Rules(rows))}",
                                                   stale ? PanelStatus.Stale : PanelStatus.Review));
                    entries.AddRange(ResultViewList.RuleLineEntries(rows, ByHandScope(book), open, byId, stale));
                }
        }
        // 4. every code book Gordium checks, one line each (opened, its chapters, sections and rules: By code's tree)
        entries.AddRange(ResultViewList.Layout(model, placed, ResultsViewKind.ByCode, open, null, labels, stale, fields, draft));
        // 5. Details: the counts and the facts
        var detailsOpen = open.Contains(DetailsKey);
        entries.Add(new DetailsEntry(DetailsKey, detailsOpen));
        if (detailsOpen)
            entries.Add(new DetailsTopEntry());
        return entries;
    }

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
        return Calmed(said, Verdict(model, checkedAt).Title == ComplyTitle);
    }

    /// <summary>Details' count line of the topics shown (the pane's summary line), in the calm pane's words.</summary>
    public static string DetailsCounts(ResultModel model, string line, DateTime checkedAt)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(line);
        return Calmed(line, Verdict(model, checkedAt).Title == ComplyTitle);
    }

    /// <summary>Words of the pane before the calm one, said as the calm pane says them: "to check by hand" for "for you to
    /// confirm against the code"; and, unless the design may be said to comply (<paramref name="mayComply"/>), with no
    /// pass word: "Nothing fails yet." left off, "Nothing fails and nothing needs review" said as "Nothing needs review",
    /// "Every result Gordium checked complies." as "Nothing is open in the topics shown.", and any other "complies" as
    /// "meets the code".</summary>
    public static string Calmed(string words, bool mayComply)
    {
        ArgumentNullException.ThrowIfNull(words);
        var s = words.Replace("for you to confirm against the code", "to check by hand", StringComparison.Ordinal);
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

    /// <summary>The keys to open so a result shows in the calm list: a fail, its rule's line in the fails stack (every
    /// fail is there: never inside a fold); any other result, the way to it in its code book (By code's tree, listed in
    /// the calm list: <see cref="ResultViewList.PathTo"/>); else none.</summary>
    public static IReadOnlyList<string> PathTo(ResultViewsModel model, string rowId, IReadOnlyList<SetupField>? fields = null,
                                               SetupDraft? draft = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(rowId);
        if (model.Source is not { } source || source.Items.FirstOrDefault(i => i.Id == rowId) is not { } item)
            return [];
        var row = ResultRows.Row(item);
        if (row.Verdict == Gordium.Worker.Verdict.DoesNotComply)
            return [ResultViewList.RuleLineKey(ResultViewList.PinnedScope, row.RuleKey)];
        var path = ResultViewList.PathTo(model, ResultsViewKind.ByCode, rowId, fields, draft);
        if (path.Count > 0)
            return path;
        if (ByHandRows(model).FirstOrDefault(g => g.Rows.Any(r => r.Id == rowId)) is { Rows: { } rows } group)
            return rows.Count(r => r.RuleKey == row.RuleKey) > 1
                ? [ByHandKey, ResultViewList.RuleLineKey(ByHandScope(group.Book), row.RuleKey)] : [ByHandKey];
        return [];
    }

    /// <summary>Where a result's page's "Answer N questions" goes in the calm list: its question among the top asks, else
    /// among "More questions, by code book" opened (the keyboard on it either way); null when the result asks no
    /// question.</summary>
    public static (IReadOnlyList<string> Keys, string? Focus)? AnswerWay(ResultViewsModel model, string rowId,
                                                                        IReadOnlyList<SetupField>? fields = null, SetupDraft? draft = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        // among the questions as the stack lists them (Layout: the top ones, then "More questions")
        var asks = Asks(model, fields, draft).Where(a => IsQuestion(a.Card.Kind)).ToList();
        var at = asks.FindIndex(a => a.Question is not null && a.Card.Rows.Any(r => r.Id == rowId));
        if (at < 0)
            return null;
        return (at < TopAsks ? [] : [MoreKey], AskKey(asks[at].Card));
    }

    /// <summary>The failing rules, one line each, in the order of their first failing place.</summary>
    private static List<FailLineEntry> FailLines(IReadOnlyList<ResultRow> fails, IReadOnlySet<string> open,
                                                 IReadOnlyDictionary<string, ListRow> byId, bool stale) =>
        [.. fails.GroupBy(r => r.RuleKey, StringComparer.Ordinal).Select(g =>
        {
            var rows = g.ToList();
            var key = ResultViewList.RuleLineKey(ResultViewList.PinnedScope, g.Key);
            var status = rows.Select(r => byId.TryGetValue(r.Id, out var p) ? p.Status : (PanelStatus?)null).OfType<PanelStatus>()
                             .DefaultIfEmpty(stale ? PanelStatus.Stale : PanelStatus.Fails).First();
            var places = rows.Select(PlaceOf).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
            return new FailLineEntry(key, ResultViewList.RuleLineName(rows), ResultList.SectionShown(rows[0]),
                                     places.Count == rows.Count ? places : [], rows, status, open.Contains(key));
        })];

    /// <summary>A result's place, as its name begins ("Level 1" of "Level 1 · Sprinkler system required"), or null.</summary>
    public static string? PlaceOf(ResultRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var at = row.Name.LastIndexOf(" · ", StringComparison.Ordinal);
        return at > 0 ? row.Name[..at].Trim() : null;
    }

    /// <summary>An ask of the questions stack: its card (every rule waiting on it), the question where it is one, and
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

    /// <summary>The results in review of the rules to check by hand, by code book in By code's order (results in no book
    /// last): each book's name and results.</summary>
    public static IReadOnlyList<(string Book, IReadOnlyList<ResultRow> Rows)> ByHandRows(ResultViewsModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (model.Source is not { } source || model.Work.ByHand.Count == 0)
            return [];
        var rows = source.Items.Select(ResultRows.Row)
                         .Where(r => r.Verdict == Gordium.Worker.Verdict.NeedsReview && model.Work.ByHand.Contains(r.RuleKey));
        return [.. ByBook(model, rows, r => [r]).Select(g => (g.Book, (IReadOnlyList<ResultRow>)g.Items))];
    }
}
