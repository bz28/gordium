namespace Gordium.Revit.Reading;

// The two results views as the pane's list draws them (UI polish changes 17, 21, 25, 33 to 37; Ben approved
// 2026-11-23): the entries of "What to fix" (each group, its cards, a card's rows when opened) and of "By code" (each
// node of the law's tree at its depth, a rule's rows when opened), from ResultViews. Revit-free and tested: the pane
// only draws these entries. A search shows the matching rows of either view as the plain list does. The rules: every
// row can be reached in either view (a fold opens to it, never hides it); a status is the rows' own (stale once the
// model changed: never green then), and a group or node holding anything unsettled is never drawn green.

/// <summary>A "What to fix" group's heading ("Answer 21 questions about the project", its sub line, "See 22 results").</summary>
/// <param name="Group">The group.</param>
/// <param name="Key">What the open set names it by (<see cref="ResultViewList.GroupKey"/>).</param>
/// <param name="Open">Whether its cards (or rows) are shown under it.</param>
/// <param name="Status">Its glyph (<see cref="ResultViewList.StatusOf(FixKind, IReadOnlyCollection{ResultRow}, bool)"/>).</param>
public sealed record FixGroupEntry(FixGroup Group, string Key, bool Open, PanelStatus Status) : ListEntry;

/// <summary>One card of an open group: the ask's headline, how many results wait on it, open to its rows.</summary>
public sealed record FixCardEntry(FixCard Card, string Key, bool Open, PanelStatus Status) : ListEntry;

/// <summary>One node of "By code" at its depth (0 a document): its state's glyph, its title and status line; open
/// to what is inside (a rule: its rows).</summary>
public sealed record CodeNodeEntry(CodeNode Node, string Key, int Depth, bool Open, bool CanOpen, PanelStatus Status) : ListEntry
{
    /// <summary>The one tree's counts of the rules under it (<see cref="PaneTree.Count(ResultViewsModel, HandChecks?)"/>; under a filter, <see cref="PaneTree.Shown"/>), or null outside the tree.</summary>
    public StatusCounts? Counts { get; init; }

    /// <summary>The one tree's edge: the status of its worst row, or null outside the tree.</summary>
    public RowStatus? Edge { get; init; }
}

/// <summary>One question of the open "Answer N questions" group (changes 22, 23): the checker's ask, its field's
/// control, "affects N results" (opening to them).</summary>
public sealed record QuestionEntry(ProjectQuestion Question, string Key, bool Open, PanelStatus Status) : ListEntry
{
    /// <summary>How many code books ask it ("Asked by 14 rules · in 2 books"), or 0 where it isn't said.</summary>
    public int Books { get; init; }

    /// <summary>Asked on its rule's row in the one tree (drawn under the row, its results never listed again).</summary>
    public bool OnRow { get; init; }
}

/// <summary>"+ N more questions" (or "Fewer questions"), after the first <see cref="ProjectQuestions.ShownAtFirst"/>.</summary>
public sealed record MoreQuestionsEntry(string Key, int Hidden, bool Open) : ListEntry;

/// <summary>"FAILS, EVERY TOPIC · 2 rules (3 places)": the head of the fails pinned at the top of Topics (Ben's decision
/// 4 of 2026-12-06: fails from every topic first, whatever is on), its rows after it.</summary>
public sealed record PinnedFailsEntry(int Rules, int Places, bool Stale) : ListEntry
{
    /// <summary>The heading's words.</summary>
    public string Words => "Fails, every topic · " + RuleCounts.RulesWords(Rules) + RuleCounts.PlacesWords(Rules, Places);
}

/// <summary>"10 topics not shown · Not reviewed here: 300 rules need review, 12 not checked yet · 1 rule fails, listed
/// above", the topics turned off, folded into one line (each topic under it when opened; their fails are pinned at the
/// top all the same).</summary>
/// <param name="Key">Its open key (<see cref="ResultViewList.OffTopicsKey"/>).</param>
/// <param name="Count">How many topics are off.</param>
/// <param name="FailRules">Their rules that fail (each listed above, pinned with every fail).</param>
/// <param name="ReviewRules">Their rules in review (not those not checked yet).</param>
/// <param name="Open">Whether each topic off is listed under it.</param>
/// <param name="NotCheckedRules">Their rules Gordium hasn't checked yet (a person does), said apart from those in review.</param>
public sealed record OffTopicsEntry(string Key, int Count, int FailRules, int ReviewRules, bool Open, int NotCheckedRules = 0) : ListEntry
{
    public string Words => Count == 1 ? "1 topic not shown" : $"{Count} topics not shown";

    /// <summary>How many of their rules aren't shown and are neither in review nor not checked yet nor failing (said only
    /// when nothing else is: "5 rules not shown").</summary>
    public int NotShownRules { get; init; }

    /// <summary>What they wait on, each in its badge's own words with the topics it is said of ("Interior finishes: its
    /// rules didn't run", "2 topics: waits on Gordium: Project work"), said when nothing else is (review round 3: a law
    /// that didn't run was said to wait on Project work; round 4: one topic's words read as all of them).</summary>
    public IReadOnlyList<string> WaitsOn { get; init; } = [];

    /// <summary>Whether the results are stale (the model changed after the check): then only the fails are said.</summary>
    public bool Stale { get; init; }

    /// <summary>What isn't reviewed here, never a verdict on it: its rules in review and those not checked yet, said apart
    /// as the badges and the strip say them; its rules that fail, said listed above (they are: review round 1 of PR 5,
    /// "Not reviewed here: 1 rule fails" stood under the fail pinned at the top). A zero is never said (review round 2:
    /// "0 rules need review" over topics not shown read as a verdict): with nothing open, how many rules aren't shown,
    /// else that they wait on Gordium: Project work, else "No results", as the badges say them.</summary>
    public string Sub
    {
        get
        {
            var fails = FailRules == 1 ? "1 rule fails, listed above" : $"{FailRules} rules fail, listed above";
            // stale: only the fails, as a stale badge says them; what was in review before an edit is never counted as if
            // current (independent review of PR 5: the line still said the old check's review counts)
            if (Stale)
                return FailRules > 0 ? fails + " · " + PaneWords.StaleTopic : PaneWords.StaleTopic;
            var open = new[]
            {
                ReviewRules == 0 ? null : ReviewRules == 1 ? "1 rule needs review" : $"{ReviewRules} rules need review",
                NotCheckedRules == 0 ? null : ReviewRules == 0 ? $"{RuleCounts.RulesWords(NotCheckedRules)} not checked yet" : $"{NotCheckedRules} not checked yet",
            }.OfType<string>().ToList();
            var parts = new List<string>();
            if (open.Count > 0)
                parts.Add("Not reviewed here: " + string.Join(", ", open));
            else if (NotShownRules > 0)
                parts.Add($"{RuleCounts.RulesWords(NotShownRules)} not shown");
            if (FailRules > 0)
                parts.Add(fails);
            return parts.Count > 0 ? string.Join(" · ", parts) : WaitsOn.Count > 0 ? string.Join(" · ", WaitsOn) : "No results";
        }
    }
}

/// <summary>One line per rule (Ben's decision 5 of 2026-12-06: "one line per rule, its places listed when opened"): a
/// rule checked in more than one place, its worst verdict, how many places and how many of them have that verdict; its
/// places (the rows) under it when opened. A rule of one place is its row, as before.</summary>
public sealed record RuleLineEntry(string Key, string Rule, string Name, Gordium.Worker.Verdict Verdict, PanelStatus Status,
                                   IReadOnlyList<ResultRow> Places, bool Open) : ListEntry
{
    /// <summary>In the one tree: the line's status (its worst place's) and depth, or null outside it.</summary>
    public TreeMark? Mark { get; init; }

    /// <summary>"3 places, 2 fail", "24 places": the places, and how many have the rule's verdict where it is not all.</summary>
    public string PlacesWords
    {
        get
        {
            var worst = Places.Count(r => r.Verdict == Verdict);
            var places = Places.Count == 1 ? "1 place" : $"{Places.Count} places";
            if (worst == Places.Count)
                return places;
            var said = Verdict switch
            {
                Gordium.Worker.Verdict.DoesNotComply => worst == 1 ? "fails" : "fail",
                Gordium.Worker.Verdict.NeedsReview => worst == 1 ? "needs review" : "need review",
                Gordium.Worker.Verdict.NotChecked => "not checked yet",
                _ => "",
            };
            return said.Length == 0 ? places : $"{places}, {worst} {said}";
        }
    }
}

/// <summary>The line over a topic's asks: "3 answers settle 14 of 18 rules here" (TopicAsks).</summary>
public sealed record TopicAskEntry(TopicAskList Asks, string Key) : ListEntry;

/// <summary>"3 more for topics that are off" (docs/decisions/2026-12-04_check_first_topics.md): the questions of topics
/// turned off, folded, never dropped; open, they are asked as the others are. Under the questions card in What to fix;
/// in Topics, under the opened "N topics not shown" line (review round 2 of PR 5).</summary>
public sealed record OffQuestionsEntry(string Key, int Count, bool Open) : ListEntry
{
    /// <summary>The fold's words.</summary>
    public string Words => ProjectQuestions.OffWords(Count);
}

/// <summary>The questions' foot: the scope note (change 24), Save and check again, Open Project Information.</summary>
public sealed record AnswerFootEntry(FixGroup Group, IReadOnlyList<ProjectQuestion> Questions, string? Scope) : ListEntry
{
    /// <summary>What an answer chosen on a row applies to ("Your answer applies to all 14 rules that ask it, …":
    /// <see cref="PaneTree.AppliesWords"/>), or null.</summary>
    public string? Note { get; init; }

    /// <summary>The questions not asked here (another topic's, or a topic's turned off): a topic's Save writes the answers
    /// chosen for them too (<see cref="Saving"/>), since the check it starts begins a new draft (independent review of PR 4).</summary>
    public IReadOnlyList<ProjectQuestion> Elsewhere { get; init; } = [];

    /// <summary>What Save writes and counts, read when it is pressed or counted (round 2: an answer chosen after the list
    /// was drawn, in another open topic, was lost): the questions here, and those elsewhere with an answer chosen.</summary>
    public IReadOnlyList<ProjectQuestion> Saving(SetupDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        return [.. Questions, .. Elsewhere.Where(q => q.Field is { } f && draft.Changes(f))];
    }
}

/// <summary>The check sets' fold at the top of "What to fix": what is chosen ("Schematic design · 6 of 15 sets
/// on"), opening to each set's toggle.</summary>
/// <param name="Sets">The choice and each set's counts.</param>
/// <param name="Key">Its open key (<see cref="ResultViewList.SetsKey"/>).</param>
/// <param name="Open">Whether the sets are listed under it.</param>
public sealed record CheckSetsEntry(CheckSetsShown Sets, string Key, bool Open) : ListEntry
{
    /// <summary>"Schematic design · 6 of 15 sets on".</summary>
    public string Words => $"{Sets.Choice.Title(Sets.Catalog)} · {Sets.Counts.Count(c => c.On)} of {Sets.Counts.Count} sets on";

    /// <summary>The next phase suggested ("Nothing here needs you: move on to Design development?"), or null.</summary>
    public string? NextWords => Sets.Next is { } next
        ? $"Nothing shown fails or needs something from you. Move on to {Sets.Choice.NameOf(next.Key, Sets.Catalog)}?" : null;
}

/// <summary>One set's toggle in the open fold: its name, what it covers, its counts, on or off.</summary>
public sealed record SetToggleEntry(SetCount Count, string Key) : ListEntry;

/// <summary>The phases' names, under the open fold's toggles (the team's own: "SD", "Stage 2"; kept on Project
/// Information with the choice).</summary>
public sealed record PhaseNamesEntry(CheckSetsShown Sets) : ListEntry;

/// <summary>The line for the results that fail in sets turned off (safety rule 3: a fail is never hidden): its words
/// and Show, opening to the rows.</summary>
public sealed record OffFailsEntry(string Words, int Count, string Key, bool Open, PanelStatus Status) : ListEntry;

/// <summary>A code's heading in the chapters view: its name, and which code governs and why.</summary>
public sealed record CodeBookEntry(CodeBook Book) : ListEntry;

/// <summary>A chapter's box: its name and title, its clauses' counts; open to its clauses.</summary>
/// <param name="Chapter">The chapter.</param>
/// <param name="Key">What the open set names it by.</param>
/// <param name="Open">Whether its clauses are listed under it.</param>
/// <param name="Stale">The model changed since the check: its counts in the past tense, no verdict's glyph.</param>
public sealed record ChapterEntry(ChapterBox Chapter, string Key, bool Open, bool Stale) : ListEntry;

/// <summary>One clause of an open chapter: its number and heading, its state's glyph on the right; open to its detail.</summary>
public sealed record ClauseEntry(Clause Clause, string Key, bool Open, PanelStatus Status) : ListEntry;

/// <summary>An open clause's detail: the short plain description, the code's exact words with where they are, and what
/// settles it when it needs review; its rows (what the design did) follow as rows.</summary>
public sealed record ClauseDetailEntry(Clause Clause, PanelStatus Status) : ListEntry;

/// <summary>"Show all 60 results" (or "Show fewer") after an open clause's first <see cref="ResultViewList.ClauseRowsAtFirst"/> rows.</summary>
public sealed record ClauseMoreEntry(string Key, int Hidden, bool Open) : ListEntry;

/// <summary>The foot of an open chapter: the parts of it Gordium has no rules for, or nothing to say (its box closes).</summary>
public sealed record ChapterEndEntry(string? Gaps) : ListEntry;

/// <summary>A code's quiet last line: the chapters Gordium has no rules for yet.</summary>
public sealed record NotCheckedEntry(string Words) : ListEntry;

/// <summary>The Gordium logo at the foot of the chapters.</summary>
public sealed record LogoEntry : ListEntry;

/// <summary>The topics view's first line: the topics on at a glance, and "Reorder or change topics".</summary>
public sealed record TopicsStripEntry(TopicView View, bool Stale = false) : ListEntry;

/// <summary>One topic's heading in the topics view (docs/decisions/2026-12-04_check_first_topics.md, PR 3): its number and
/// name, and its badge, kept until what it says is fixed.</summary>
public sealed record TopicEntry(TopicBox Box, string Key, bool Open, PanelStatus Status, string Badge) : ListEntry;

/// <summary>"+ 12 more comply" under an open topic: its settled results, folded.</summary>
public sealed record TopicMoreEntry(string Key, int Count, bool Open, bool MetAsStated = false, bool Stale = false,
                                    bool Complies = true, bool NotApplicable = true) : ListEntry
{
    /// <summary>The settled places of rules that fail or need review elsewhere in the topic (listed in the fold, never
    /// counted as rules that comply: review round 1 of the count by rule).</summary>
    public int AlsoPlaces { get; init; }

    private string Also => AlsoPlaces == 0 ? "" : $", and {(AlsoPlaces == 1 ? "1 place" : $"{AlsoPlaces} places")} of rules above";

    /// <summary>"+ 12 more comply or don't apply", naming only the verdicts present (review round 3: never "comply" where
    /// nothing does); met as stated named (never read as Gordium's complies); stale, no verdict at all.</summary>
    public string Words
    {
        get
        {
            if (Open)
                return "Fewer";
            // stale: no verdict, but what the fold holds counted as its words say it (review round 2: never "+ 0 more")
            if (Stale)
                return Count == 0 ? $"+ {(AlsoPlaces == 1 ? "1 place" : $"{AlsoPlaces} places")} of rules above, stale: {CheckWords.RunAgain}"
                    : AlsoPlaces == 0 ? PaneWords.StaleMore(Count) : $"+ {Count} more{Also}, stale: {CheckWords.RunAgain}";
            var one = Count == 1;
            var said = new List<string>();
            if (Complies)
                said.Add(one ? "complies" : "comply");
            if (MetAsStated)
                said.Add("met (as you stated)");
            if (NotApplicable)
                said.Add(one ? "doesn't apply" : "don't apply");
            // counted by rule (Ben's decision 5 of 2026-12-06)
            var rules = one ? "rule" : "rules";
            if (Count == 0)
                return $"+ {(AlsoPlaces == 1 ? "1 place" : $"{AlsoPlaces} places")} of rules above";
            if (said.Count == 0)
                return $"+ {Count} more {rules}{Also}";
            var words = said.Count == 1 ? said[0] : string.Join(", ", said.Take(said.Count - 1)) + " or " + said[^1];
            return $"+ {Count} more {rules} {words}{Also}";
        }
    }
}

/// <summary>"Next topic" at the foot of an open topic: opens the next topic on, never closing anything unfinished.</summary>
public sealed record TopicNextEntry(TopicBox From, TopicBox? Next) : ListEntry;

/// <summary>"Still open: 1 failing rule, 18 rules in review, 3 questions to answer" at the foot of the topics: moving on never clears them.</summary>
public sealed record StillOpenEntry(string Words) : ListEntry;

public static class ResultViewList
{
    /// <summary>How many rows an open clause lists before "Show all".</summary>
    public const int ClauseRowsAtFirst = 5;

    /// <summary>The key of an open clause's "Show all" (its rows past the first few).</summary>
    public static string ClauseMoreKey(Clause c) => "more:" + c.Key;

    /// <summary>The key of the check sets' fold.</summary>
    public const string SetsKey = "sets:choose";

    /// <summary>What the check sets' fold says on hover: what a set does and doesn't do.</summary>
    public const string SetsTip = "Choose what to see first. Gordium still checks every rule: a set turned off is only " +
                                  "left out of this list, every fail is still shown, and the headline counts what is off. " +
                                  "Saved on Project Information (Gordium: Check sets), so the whole team sees the same view.";

    /// <summary>The key of the line of fails in sets turned off.</summary>
    public const string OffFailsKey = "sets:off_fails";

    /// <summary>The key of the "Answer" group's "+ N more questions".</summary>
    public const string MoreQuestionsKey = "questions:more";

    /// <summary>The fold of the questions for topics that are off.</summary>
    public const string OffQuestionsKey = "questions:off";

    /// <summary>The words of the switch (change 17), in its order.</summary>
    public static string Words(ResultsViewKind view) => view switch
    {
        ResultsViewKind.WhatToFix => "What to fix",
        ResultsViewKind.Chapters => "Chapters",
        ResultsViewKind.Topics => "Topics",
        _ => "By code",
    };

    /// <summary>The views where the answer sends check sets: the calm list alone (kept under the kind Topics; GOD-7, Ben
    /// 2026-12-07: no topics view and no By code button, the calm list being by code book already). What to fix and By
    /// code without check sets (<see cref="SwitchFor"/>).</summary>
    public static IReadOnlyList<ResultsViewKind> Switch { get; } = [ResultsViewKind.Topics];

    /// <summary>The views offered (Ben's decision 4 of 2026-12-06: one default view, Topics, fails pinned first; By code for
    /// permit reviewers; Search): Topics and By code where the answer sends check sets; What to fix and By code from an
    /// older worker that sends none (no topics to show). Chapters and What to fix are retired where topics exist: what to
    /// fix is asked inside each topic, and By code holds every chapter in the code's order.</summary>
    public static IReadOnlyList<ResultsViewKind> SwitchFor(bool hasSets) =>
        hasSets ? Switch : [ResultsViewKind.WhatToFix, ResultsViewKind.ByCode];

    /// <summary>The view a project is shown in: one the switch offers (a view remembered from before, Chapters or What to
    /// fix, opens in Topics where the answer sends check sets; without them, Topics or Chapters opens in What to fix).</summary>
    public static ResultsViewKind Shown(ResultsViewKind view, bool hasSets) =>
        SwitchFor(hasSets).Contains(view) ? view : hasSets ? ResultsViewKind.Topics : ResultsViewKind.WhatToFix;

    /// <summary>What Enter or Space does on a topics view's action line (PR 3, review round 1: the keyboard does what a
    /// click does): Next topic opens the next (<c>From</c>, <c>Next</c>); the strip chooses the topics again (both null);
    /// null for any other line or key, or the last topic's foot (nothing next).</summary>
    public static (string? From, string? Next)? TopicAction(ListEntry e, string key) =>
        key is not ("Enter" or "Return" or "Space") ? null
        : e switch
        {
            TopicNextEntry { Next: { } next } n => (n.From.Key, next.Key),
            TopicsStripEntry => (null, null),
            _ => null,
        };

    /// <summary>The key of the folded line of the topics turned off.</summary>
    public const string OffTopicsKey = "topics:off";

    /// <summary>The key of a topic's asks (each ask's key starts with it: the same question in two topics opens apart).</summary>
    public static string TopicAskKey(TopicBox box) => "topicask:" + (box.Set?.Key ?? "");

    /// <summary>The key of a topic's "N more questions".</summary>
    public static string TopicAskMoreKey(TopicBox box) => "topicaskmore:" + (box.Set?.Key ?? "");

    /// <summary>The key of a question of the topics turned off, asked under their line in Topics.</summary>
    public static string OffAskKey(FixCard c) => "topicsoff|" + CardKey(c);

    /// <summary>The key of a topic's "+ N more comply".</summary>
    public static string TopicMoreKey(TopicBox box) => "topicmore:" + (box.Set?.Key ?? "");

    public static string GroupKey(FixGroup g) => "fix:" + g.Kind;

    /// <summary>The kind of work a group is, as its icon (change 46: scan by kind of work): a form for questions, a pin
    /// for marks, a pencil for the model, a map for a survey, a ruler for a hand measure, scales for a judgment, a
    /// question for the law, a page for the code's words to check; null for what fails, isn't checked or is settled (their status glyph says it). Drawn in the
    /// text's colour, never a status colour.</summary>
    public static PaneIcon? IconOf(FixKind kind) => kind switch
    {
        FixKind.Answer => PaneIcon.Form,
        FixKind.Mark => PaneIcon.Pin,
        FixKind.FixModel => PaneIcon.Pencil,
        FixKind.Survey => PaneIcon.Map,
        FixKind.Measure => PaneIcon.Ruler,
        FixKind.Decide => PaneIcon.Scales,
        FixKind.OpenQuestion => PaneIcon.Question,
        FixKind.Confirm => PaneIcon.Page,
        _ => null,
    };

    public static string CardKey(FixCard c) => "card:" + c.Kind + ":" + c.Key;

    /// <summary>A verdict's glyph where no placed row says it (stale: the clock, never a verdict's colour).</summary>
    private static PanelStatus StatusOfVerdict(Gordium.Worker.Verdict v, bool stale) => stale ? PanelStatus.Stale : v switch
    {
        Gordium.Worker.Verdict.DoesNotComply => PanelStatus.Fails,
        Gordium.Worker.Verdict.Complies => PanelStatus.Complies,
        Gordium.Worker.Verdict.MetAsStated => PanelStatus.MetAsStated,
        Gordium.Worker.Verdict.NotApplicable => PanelStatus.NotApplicable,
        Gordium.Worker.Verdict.NotChecked => PanelStatus.NotChecked,
        _ => PanelStatus.Review,
    };

    /// <summary>What a group's heading looks like: what fails is fails; a group of questions, marks, fixes, hand checks
    /// or judgments needs review; not checked yet is its own dashed glyph; only the folded "complies or doesn't apply"
    /// group may be green, and only when every row in it complies. Stale: never green.</summary>
    public static PanelStatus StatusOf(FixKind kind, IReadOnlyCollection<ResultRow> rows, bool stale) => stale ? PanelStatus.Stale : kind switch
    {
        FixKind.Fails => PanelStatus.Fails,
        FixKind.NotChecked => PanelStatus.NotChecked,
        FixKind.Done => rows.Count > 0 && rows.All(r => r.Verdict == Gordium.Worker.Verdict.Complies) ? PanelStatus.Complies
                      : rows.Any(r => r.Verdict == Gordium.Worker.Verdict.MetAsStated) ? PanelStatus.MetAsStated : PanelStatus.NotApplicable,
        _ => PanelStatus.Review,
    };

    /// <summary>A node's glyph from its state (change 34): green only for Complies, which ResultViews gives only when
    /// every row inside complies and nothing inside is unchecked. Stale: never green.</summary>
    public static PanelStatus StatusOf(CodeState state, bool stale) => stale ? PanelStatus.Stale : state switch
    {
        CodeState.Fails => PanelStatus.Fails,
        CodeState.Review => PanelStatus.Review,
        CodeState.NotCheckedYet => PanelStatus.NotChecked,
        CodeState.Complies => PanelStatus.Complies,
        CodeState.MetAsStated => PanelStatus.MetAsStated,
        _ => PanelStatus.NotApplicable,
    };

    /// <summary>Which groups and nodes start open: what fails and the first group of work (the architect's next
    /// step); in By code, each document (never with check sets: there the calm list's books start folded, GOD-7); in the
    /// chapters, each chapter holding a clause that does not comply.</summary>
    public static IEnumerable<string> OpenAtFirst(ResultViewsModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        // (a questions group holding only the fold of questions for topics off is no step: review round 1)
        foreach (var g in model.Fix.Where(g => g.Kind != FixKind.Done && g.Kind != FixKind.NotChecked && (g.Cards.Count > 0 || g.Rows.Count > 0)).Take(1)
                                   .Concat(model.Fix.Where(g => g.Kind == FixKind.Fails)).Distinct())
            yield return GroupKey(g);
        // By code's own view opens each book; with check sets the calm list shows the books (GOD-7), each one folded line
        // but a book with a fail, opened down to each failing section (the one tree, 2026-12-14: a fail is never hidden)
        if (model.Sets is null)
            for (var i = 0; i < model.Code.Count; i++)
                yield return NodeKey("", i);
        else
            foreach (var k in PaneTree.FailPaths(model))
                yield return k;
        foreach (var c in model.Chapters.SelectMany(b => b.Chapters).Where(c => c.Fails > 0))
            yield return c.Key;
        // the topics: the first topic on with something to do (a fail, a question, a result in review)
        if (TopicView.Of(model) is { } topics && topics.On.FirstOrDefault(t => t.Fails > 0 || t.Review > 0) is { } first)
            yield return first.Key;
    }

    private static string NodeKey(string parent, int index) => parent + "/" + index;

    /// <summary>The list for <paramref name="view"/>: its entries, with each row as the plain list places it
    /// (<paramref name="placed"/>, by id: its status, stale or not). A search (any term) shows the plain list's
    /// matching rows instead, the same in both views.</summary>
    public static IReadOnlyList<ListEntry> Layout(ResultViewsModel model, IReadOnlyList<ListRow> placed, ResultsViewKind view,
                                                  IReadOnlySet<string> open, string? query,
                                                  IReadOnlyDictionary<string, string>? labels, bool stale,
                                                  IReadOnlyList<SetupField>? fields = null, SetupDraft? draft = null,
                                                  bool calm = false)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(placed);
        ArgumentNullException.ThrowIfNull(open);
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
        // the topics view: one line per rule (Ben's decision 5 of 2026-12-06), its places when opened; a rule of one place
        // is its row. Keyed under its list (<paramref name="scope"/>), so the same rule pinned and in its topic opens apart
        // (<paramref name="asLine"/>: the rules drawn as a line; the others' places stay their rows: review round 1, a rule
        // failing above in its topic never drawn as one line under the settled fold, whose verdict would be kinder)
        void RuleLines(IEnumerable<ResultRow> rows, string scope, Func<string, bool>? asLine = null) =>
            entries.AddRange(RuleLineEntries(rows, scope, open, byId, stale, asLine));
        if (view == ResultsViewKind.Topics && TopicView.Of(model, fields, draft) is { } topics)
        {
            // the topics in the architect's order (PR 3): a heading each with its badge; open, its results worst first,
            // "+ N more comply" folded, and Next topic; the topics off after them; what is still open at the foot
            entries.Add(new TopicsStripEntry(topics, stale));
            // every fail first, from every topic, on or off (Ben's decision 4 of 2026-12-06), in the topics' order
            // (not where the calm pane lists the topics under Details: its fails stack, above, already lists every one)
            List<ResultRow> pinned = calm ? [] : Pinned(topics);
            if (pinned.Count > 0)
            {
                entries.Add(new PinnedFailsEntry(RuleCounts.Rules(pinned), pinned.Count, stale));
                RuleLines(pinned, PinnedScope);
            }
            // the topics turned off, folded into one line (decision 4): opened, each as before
            var offBoxes = topics.Topics.Where(b => !b.On && b.Set is not null).ToList();
            var offOpen = open.Contains(OffTopicsKey);
            var offSaid = false;
            // the questions of the topics turned off, under their line when it is open (review round 2 of PR 5: their only
            // home was What to fix, a view the switch no longer offers): folded under "N more for topics that are off",
            // asked as the questions card asks them (the same question, the same draft: one answer each), with their Save
            void OffAsks()
            {
                if (model.OffAnswers is not { } offGroup)
                    return;
                var onGroup = model.Fix.FirstOrDefault(g => g.Kind == FixKind.Answer);
                var folded = ProjectQuestions.Folded(onGroup, offGroup, fields, draft);
                if (folded.Count == 0)
                    return;
                var foldOpen = open.Contains(OffQuestionsKey);
                entries.Add(new OffQuestionsEntry(OffQuestionsKey, folded.Count, foldOpen));
                if (!foldOpen)
                    return;
                foreach (var q in folded)
                {
                    var qk = OffAskKey(q.Card);
                    var qOpen = open.Contains(qk);
                    if (fields is not null)
                        entries.Add(new QuestionEntry(q, qk, qOpen, StatusOf(FixKind.Answer, q.Card.Rows, stale)));
                    else
                        entries.Add(new FixCardEntry(q.Card, qk, qOpen, StatusOf(FixKind.Answer, q.Card.Rows, stale)));
                    if (qOpen)
                        Rows(q.Card.Rows);
                }
                if (fields is not null && (onGroup ?? offGroup) is { } saveGroup)
                    entries.Add(new AnswerFootEntry(saveGroup, folded, null));
            }
            foreach (var box in topics.Topics)
            {
                if (!box.On && box.Set is not null)
                {
                    if (!offSaid)
                    {
                        offSaid = true;
                        entries.Add(new OffTopicsEntry(OffTopicsKey, offBoxes.Count, offBoxes.Sum(b => b.Fails),
                                                       offBoxes.Sum(b => b.Review - b.NotChecked), offOpen, offBoxes.Sum(b => b.NotChecked))
                        {
                            NotShownRules = offBoxes.Sum(b => b.NotShown - b.Review),
                            Stale = stale,
                            // each with the topics it is said of (review round 4: "Its rules didn't run" under "2 topics
                            // not shown" seemed said of both): "Interior finishes: its rules didn't run", "2 topics: …"
                            WaitsOn = [.. offBoxes.Where(b => b.WaitsOn is not null).GroupBy(b => b.WaitsOn!, StringComparer.Ordinal)
                                                  .Select(g => g.Count() == 1
                                                      ? g.First().Set!.Name + ": " + char.ToLowerInvariant(g.Key[0]) + g.Key[1..]
                                                      // several topics: "their", never one topic's "its" (review round 7)
                                                      : $"{g.Count()} topics: " + (g.Key.StartsWith("Its ", StringComparison.Ordinal) ? "their " + g.Key[4..]
                                                                                    : char.ToLowerInvariant(g.Key[0]) + g.Key[1..]))],
                        });
                        if (offOpen)
                            OffAsks();
                    }
                    if (!offOpen)
                        continue;
                }
                var boxOpen = open.Contains(box.Key);
                // under the calm pane's Details, what is left in the topic (its whole badge when opened is the same counts)
                entries.Add(new TopicEntry(box, box.Key, boxOpen, box.Status(stale), calm ? box.Left(stale) : box.Badge(stale)));
                if (!boxOpen)
                    continue;
                // what the topic's results wait on, asked inside it (Ben's decision of 2026-12-06): at most 3, ranked by
                // the topic's rules each affects, the rest folded under "N more questions" (never dropped); "Other results" too
                // (review round 1: its badge counts what its results wait on, so it asks them)
                if (box.On && TopicAsks.Of(model, box, fields, draft) is { } asks && asks.First.Count > 0)
                {
                    entries.Add(new TopicAskEntry(asks, TopicAskKey(box)));
                    var moreKey = TopicAskMoreKey(box);
                    var moreOpen = open.Contains(moreKey);
                    foreach (var a in moreOpen ? [.. asks.First, .. asks.More] : asks.First)
                    {
                        var ak = TopicAskKey(box) + "|" + CardKey(a.Card);
                        var aOpen = open.Contains(ak);
                        if (a.Question is { } q && fields is not null)
                        {
                            entries.Add(new QuestionEntry(q, ak, aOpen, StatusOf(a.Card.Kind, a.Card.Rows, stale)));
                        }
                        else
                            entries.Add(new FixCardEntry(a.Card, ak, aOpen, StatusOf(a.Card.Kind, a.Card.Rows, stale)));
                        if (aOpen)
                            Rows(a.Card.Rows);
                    }
                    if (asks.More.Count > 0)
                        entries.Add(new MoreQuestionsEntry(moreKey, asks.More.Count, moreOpen));
                    // Save and check again, for every question asked here, those folded under "N more" too (review
                    // round 1: an answer chosen there and folded away is still saved), as the questions card's own foot;
                    // there whenever the topic asks a question, drawn or folded (review round 2: a topic whose questions
                    // were all folded under its marks lost its Save with an answer chosen)
                    var questions = fields is null ? new List<ProjectQuestion>() : asks.First.Concat(asks.More).Select(a => a.Question).OfType<ProjectQuestion>().ToList();
                    if (questions.Count > 0 && model.Fix.FirstOrDefault(g => g.Kind == FixKind.Answer) is { } answers)
                        entries.Add(new AnswerFootEntry(answers, questions, null) { Elsewhere = Elsewhere(model, answers, questions, fields, draft) });
                }
                RuleLines(box.Rows, box.Key);
                if (box.SettledRows.Count > 0)
                {
                    var mk = TopicMoreKey(box);
                    // the rules settled everywhere in the topic (each rule's worst over the topic), and apart the
                    // settled places of rules that fail or need review in it (review round 1: never "comply" for them)
                    var worstHere = RuleCounts.ByRule(box.Rows.Concat(box.SettledRows).Select(r => (r.Verdict, r.RuleKey)));
                    // one test for the fold's count and the lines drawn under it (review round 3 of PR 6)
                    var settledEverywhere = SettledEverywhere(box);
                    var settledRules = box.SettledRows.Where(r => settledEverywhere(r.RuleKey)).ToList();
                    // the verbs each rule's worst over the topic, as its count (review round 11: a rule complying here and
                    // met as stated there is met, never "complies")
                    bool Named(Gordium.Worker.Verdict v) => settledRules.Any(r => worstHere[r.RuleKey] == v);
                    entries.Add(new TopicMoreEntry(mk, RuleCounts.Rules(settledRules), open.Contains(mk),
                                                   Named(Gordium.Worker.Verdict.MetAsStated), stale,
                                                   Named(Gordium.Worker.Verdict.Complies),
                                                   Named(Gordium.Worker.Verdict.NotApplicable))
                    {
                        AlsoPlaces = box.SettledRows.Count - settledRules.Count,
                    });
                    // a line only for a rule settled everywhere in the topic; the settled places of a rule that fails or
                    // needs review above are their rows, named by place (review round 1: never "Complies: <rule>")
                    if (open.Contains(mk))
                        RuleLines(box.SettledRows, mk, settledEverywhere);
                }
                if (box.On && box.Set is not null)
                    entries.Add(new TopicNextEntry(box, topics.Next(box.Key)));
            }
            if (topics.StillOpenAt(stale) is { } still)
                entries.Add(new StillOpenEntry(still));
            return entries;
        }
        if (view is ResultsViewKind.Chapters or ResultsViewKind.Topics)
        {
            // each code: its heading, its chapters' boxes (open: the clauses, an open clause's detail and rows, the
            // chapter's gaps), the chapters not checked; the logo at the foot
            foreach (var book in model.Chapters)
            {
                entries.Add(new CodeBookEntry(book));
                foreach (var chapter in book.Chapters)
                {
                    var chapterOpen = open.Contains(chapter.Key);
                    entries.Add(new ChapterEntry(chapter, chapter.Key, chapterOpen, stale));
                    if (!chapterOpen)
                        continue;
                    foreach (var clause in chapter.Clauses)
                    {
                        var clauseOpen = open.Contains(clause.Key);
                        var status = ChapterView.StatusOf(clause.State, clause.AsStated, stale);
                        entries.Add(new ClauseEntry(clause, clause.Key, clauseOpen, status));
                        if (!clauseOpen)
                            continue;
                        entries.Add(new ClauseDetailEntry(clause, status));
                        var all = open.Contains(ClauseMoreKey(clause));
                        Rows(all ? clause.Rows : clause.Rows.Take(ClauseRowsAtFirst));
                        if (clause.Rows.Count > ClauseRowsAtFirst)
                            entries.Add(new ClauseMoreEntry(ClauseMoreKey(clause), clause.Rows.Count - ClauseRowsAtFirst, all));
                    }
                    entries.Add(new ChapterEndEntry(chapter.Gaps));
                }
                if (book.Off is { } offWords)
                    entries.Add(new NotCheckedEntry(offWords));
                if (book.NotChecked is { } words)
                    entries.Add(new NotCheckedEntry(words));
            }
            entries.Add(new LogoEntry());
            return entries;
        }
        if (view == ResultsViewKind.WhatToFix)
        {
            // the check sets first: what is chosen (open: each set's toggle), then any fail in a set turned off, as
            // one line with Show (safety rule 3), before every group
            if (model.Sets is { } sets)
            {
                var setsOpen = open.Contains(SetsKey);
                entries.Add(new CheckSetsEntry(sets, SetsKey, setsOpen));
                if (setsOpen)
                {
                    foreach (var c in sets.Counts)
                        entries.Add(new SetToggleEntry(c, "set:" + c.Set.Key));
                    entries.Add(new PhaseNamesEntry(sets));
                }
                if (sets.OffFailsWords is { } offWords)
                {
                    var failsOpen = open.Contains(OffFailsKey);
                    entries.Add(new OffFailsEntry(offWords, sets.OffFails.Count, OffFailsKey, failsOpen, stale ? PanelStatus.Stale : PanelStatus.Fails));
                    if (failsOpen)
                        Rows(sets.OffFails);
                }
            }
            foreach (var fixGroup in model.Fix)
            {
                var g = fixGroup;
                var key = GroupKey(g);
                var isOpen = open.Contains(key);
                // the questions the card shows (a follow-up waits for its parent's answer, chosen here or held), and
                // its title says how many
                var questions = g.Kind == FixKind.Answer && fields is not null ? ProjectQuestions.Of(g, fields, draft) : null;
                if (questions is not null && g.Cards.Count > 0)
                    g = g with { Title = ResultViews.GroupWords(g.Kind, [.. questions.Select(q => q.Card)], g.Rows).Title };
                // the questions of topics turned off, folded under the card's own (never dropped)
                var offGroup = g.Kind == FixKind.Answer ? model.OffAnswers : null;
                var offQuestions = offGroup is not null && fields is not null ? ProjectQuestions.Folded(g, offGroup, fields, draft) : null;
                entries.Add(new FixGroupEntry(g, key, isOpen, StatusOf(g.Kind, g.Rows, stale)));
                if (!isOpen)
                    continue;
                // a group of rows, not asks (what fails, not checked yet, complies): its rows straight under it
                if (g.Kind is FixKind.Fails or FixKind.NotChecked or FixKind.Done)
                {
                    Rows(g.Rows);
                    continue;
                }
                // the questions asked in the card (changes 22, 23), once the project's fields are known
                if (questions is not null)
                {
                    var more = open.Contains(MoreQuestionsKey);
                    foreach (var q in more ? questions : questions.Take(ProjectQuestions.ShownAtFirst))
                    {
                        var qk = CardKey(q.Card);
                        var qOpen = open.Contains(qk);
                        entries.Add(new QuestionEntry(q, qk, qOpen, StatusOf(g.Kind, q.Card.Rows, stale)));
                        if (qOpen)
                            Rows(q.Card.Rows);
                    }
                    if (questions.Count > ProjectQuestions.ShownAtFirst)
                        entries.Add(new MoreQuestionsEntry(MoreQuestionsKey, questions.Count - ProjectQuestions.ShownAtFirst, more));
                    if (offQuestions is { Count: > 0 })
                    {
                        var offOpen = open.Contains(OffQuestionsKey);
                        entries.Add(new OffQuestionsEntry(OffQuestionsKey, offQuestions.Count, offOpen));
                        if (offOpen)
                            foreach (var q in offQuestions)
                            {
                                var qk = CardKey(q.Card);
                                var qOpen = open.Contains(qk);
                                entries.Add(new QuestionEntry(q, qk, qOpen, StatusOf(g.Kind, q.Card.Rows, stale)));
                                if (qOpen)
                                    Rows(q.Card.Rows);
                            }
                    }
                    // the scope note, said of the questions' own results only (short review after #181: the rows it
                    // counts can sit elsewhere, with no question of their own); Save writes an answer chosen for a
                    // topic that is off too
                    var scopedHere = g.Rows.Count(r => model.Scoped.Contains(r.Id));
                    entries.Add(new AnswerFootEntry(g, [.. questions, .. offQuestions ?? []], scopedHere == 0 ? null : ResultViews.ScopeWords(scopedHere)));
                    continue;
                }
                // without the fields (not read), the questions as cards: a follow-up still held back on its parent's
                foreach (var c in g.Kind == FixKind.Answer ? Shown(g, null, null) : g.Cards)
                {
                    var ck = CardKey(c);
                    var cardOpen = open.Contains(ck);
                    entries.Add(new FixCardEntry(c, ck, cardOpen, StatusOf(g.Kind, c.Rows, stale)));
                    if (cardOpen)
                        Rows(c.Rows);
                }
                if (offGroup is not null && ProjectQuestions.Folded(g, offGroup, null) is { Count: > 0 } offShown)
                {
                    var off = offShown.Select(q => q.Card).ToList();
                    var offOpen = open.Contains(OffQuestionsKey);
                    entries.Add(new OffQuestionsEntry(OffQuestionsKey, off.Count, offOpen));
                    if (offOpen)
                        foreach (var c in off)
                        {
                            var ck = CardKey(c);
                            var cardOpen = open.Contains(ck);
                            entries.Add(new FixCardEntry(c, ck, cardOpen, StatusOf(g.Kind, c.Rows, stale)));
                            if (cardOpen)
                                Rows(c.Rows);
                        }
                }
            }
            return entries;
        }
        void Node(CodeNode n, string key, int depth)
        {
            var canOpen = n.Children.Count > 0 || n.Rows.Count > 0;
            var isOpen = canOpen && open.Contains(key);
            entries.Add(new CodeNodeEntry(n, key, depth, isOpen, canOpen, StatusOf(n.State, stale)));
            if (!isOpen)
                return;
            for (var i = 0; i < n.Children.Count; i++)
                Node(n.Children[i], NodeKey(key, i), depth + 1);
            Rows(n.Rows);
        }
        for (var i = 0; i < model.Code.Count; i++)
            Node(model.Code[i], NodeKey("", i), 0);
        return entries;
    }

    /// <summary>The opener a key on <paramref name="e"/> toggles (UI polish PR 3 review round 1: the keyboard opens
    /// what a click opens): Enter or Space either way, Right only to open, Left only to fold; null for any other key
    /// or entry (a node with nothing inside opens nothing).</summary>
    public static string? KeyToggles(ListEntry e, string key)
    {
        var (k, open, canOpen) = e switch
        {
            FixGroupEntry g => (g.Key, g.Open, true),
            FixCardEntry c => (c.Key, c.Open, true),
            CodeNodeEntry n => (n.Key, n.Open, n.CanOpen),
            QuestionEntry { OnRow: true } => ((string?)null, false, false),                // asked on its row: nothing to open (review round 4)
            QuestionEntry q => (q.Key, q.Open, true),
            MoreQuestionsEntry m => (m.Key, m.Open, true),
            OffTopicsEntry o => (o.Key, o.Open, true),
            RuleLineEntry r => (r.Key, r.Open, true),
            OffQuestionsEntry o => (o.Key, o.Open, true),
            ChapterEntry c => (c.Key, c.Open, true),
            ClauseEntry c => (c.Key, c.Open, true),
            ClauseMoreEntry m => (m.Key, m.Open, true),
            CheckSetsEntry s => (s.Key, s.Open, true),
            OffFailsEntry f => (f.Key, f.Open, true),
            TopicEntry t => (t.Key, t.Open, true),
            TopicMoreEntry m => (m.Key, m.Open, true),
            DetailsEntry d => (d.Key, d.Open, true),
            CheckedByYouEntry y => (y.Key, y.Open, true),
            IssueGroupEntry g => (g.Key, g.Open, true),
            _ => ((string?)null, false, false),
        };
        if (e is BlockerEntry b)         // a blocker opens the filter that lists it (GOD-18): Enter or Space only
            return key is "Enter" or "Return" or "Space" ? b.Key : null;
        if (k is null || !canOpen)
            return null;
        // an issue group: Space selects its elements together in Revit, as a row's Space shows its own (GOD-17 review
        // round 1: Select all was a mouse's alone); Enter, Right and Left open and fold it
        if (e is IssueGroupEntry && key == "Space")
            return null;
        // a question with a control: Enter and Space go into its control (EntersControl), Right and Left open its results
        if (e is QuestionEntry { Question.Field: not null } && key is "Enter" or "Return" or "Space")
            return null;
        return key switch
        {
            "Enter" or "Return" or "Space" => k,
            "Right" when !open => k,
            "Left" when open => k,
            _ => null,
        };
    }

    /// <summary>Whether a key on <paramref name="e"/> moves the keyboard into the question's own control (its dropdown,
    /// Yes / No or box: review round 1, the keyboard could reach a question but never answer it): Enter or Space on a
    /// question Gordium has a field for.</summary>
    public static bool EntersControl(ListEntry e, string key) =>
        // and the calm pane's Details top: its code menu and Search (review round 1: reached by the keyboard)
        e is QuestionEntry { Question.Field: not null } or DetailsTopEntry or FilterBarEntry && key is "Enter" or "Return" or "Space";

    /// <summary>The questions a topic doesn't ask (another topic's, or a topic's turned off): its Save writes the answers
    /// chosen for them too (<see cref="AnswerFootEntry.Saving"/>), as What to fix's one Save did, since the check it starts
    /// begins a new draft (independent review of PR 4: an answer chosen in one topic was lost by another topic's Save).</summary>
    internal static IReadOnlyList<ProjectQuestion> Elsewhere(ResultViewsModel model, FixGroup answers, IReadOnlyList<ProjectQuestion> here,
                                                            IReadOnlyList<SetupField>? fields, SetupDraft? draft)
    {
        if (fields is null)
            return [];
        var asked = here.Select(q => q.Field?.Mark.Guid).OfType<Guid>().ToHashSet();
        var every = ProjectQuestions.Of(answers, fields, draft)
                                    .Concat(model.OffAnswers is { } off ? ProjectQuestions.Folded(answers, off, fields, draft) : []);
        return [.. every.Where(q => q.Field is { } f && !asked.Contains(f.Mark.Guid)).DistinctBy(q => q.Field!.Mark.Guid)];
    }

    /// <summary>Whether a key on <paramref name="e"/> presses the questions card's Save and check again (Enter or Space
    /// on its foot, which the keyboard stops on: review round 1).</summary>
    public static bool Saves(ListEntry e, string key) => e is AnswerFootEntry && key is "Enter" or "Return" or "Space";

    /// <summary>The keys to open so a result's questions show in the questions card (the detail's "Answer N
    /// questions": review round 1, a result's question past the first few was left behind "+ N more questions"): the
    /// "Answer" group, and "+ N more" when any of the result's questions is past the first few; empty when the result
    /// asks no question.</summary>
    public static IReadOnlyList<string> AnswerKeys(ResultViewsModel model, string rowId, IReadOnlyList<SetupField>? fields = null,
                                                   SetupDraft? draft = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (model.Fix.FirstOrDefault(g => g.Kind == FixKind.Answer) is not { } group)
            return [];
        // where the card shows the result's questions (a follow-up held back: its results are on its parent's), the
        // questions asked and those folded arranged together as the card shows them, so a folded follow-up held on an
        // asked question leads to that question (review round 2)
        var carriers = Carriers(model, group, rowId, fields, draft);
        var at = Shown(group, fields, draft).Select((c, i) => (c, i)).Where(x => carriers.Contains(x.c.Key)).Select(x => x.i).ToList();
        // a question of a topic that is off: its fold opened too
        var off = model.OffAnswers is { } folded && folded.Cards.Any(c => carriers.Contains(c.Key));
        if (at.Count == 0 && !off)
            return [];
        var keys = new List<string> { GroupKey(group) };
        if (at.Any(i => i >= ProjectQuestions.ShownAtFirst))
            keys.Add(MoreQuestionsKey);
        if (off)
            keys.Add(OffQuestionsKey);
        return keys;
    }

    /// <summary>The keys of the questions that carry <paramref name="rowId"/> as the card shows them, the questions asked and
    /// those folded arranged together (a follow-up held back: its results are on its parent's).</summary>
    private static HashSet<string> Carriers(ResultViewsModel model, FixGroup group, string rowId, IReadOnlyList<SetupField>? fields, SetupDraft? draft) =>
        (model.OffAnswers is { } o ? ProjectQuestions.Of(group with { Cards = [.. group.Cards, .. o.Cards] }, fields, draft)
                                   : ProjectQuestions.Of(group, fields, draft))
        .Where(q => q.Card.Rows.Any(r => r.Id == rowId)).Select(q => q.Card.Key).ToHashSet(StringComparer.Ordinal);

    /// <summary>Where the detail's "Answer N questions" goes (review round 1 of PR 5: it opened What to fix, a view the
    /// switch no longer offers where topics exist, with no view's button pressed). Always a view the switch offers
    /// (<see cref="SwitchFor"/>). With check sets: Topics, at the result's questions as a topic on asks them (its own
    /// topic first, then any topic on asking them: a held follow-up is asked on its parent), opened to them ("N more
    /// questions" too when one is past the first few); else, a question of the topics turned off only, under their line,
    /// its fold opened (review round 2); the keyboard on the first (<c>Focus</c>). Without check sets: What to fix, as
    /// before (<see cref="AnswerKeys"/>), <c>Focus</c> null. Null when the result asks no question.</summary>
    public static (ResultsViewKind View, IReadOnlyList<string> Keys, string? Focus)? AnswerWay(ResultViewsModel model, string rowId,
                                                                                               IReadOnlyList<SetupField>? fields = null,
                                                                                               SetupDraft? draft = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        var keys = AnswerKeys(model, rowId, fields, draft);
        if (keys.Count == 0)
            return null;
        if (model.Sets is null || TopicView.Of(model, fields, draft) is not { } topics
            || model.Fix.FirstOrDefault(g => g.Kind == FixKind.Answer) is not { } group)
            return (ResultsViewKind.WhatToFix, keys, null);
        var carriers = Carriers(model, group, rowId, fields, draft);
        (ResultsViewKind, IReadOnlyList<string>, string?)? Drawn(List<string> open)
        {
            // only a way the list draws: the question listed where these keys open
            var focus = open.FirstOrDefault(k => k.Contains('|', StringComparison.Ordinal));
            var drawn = Layout(model, [], ResultsViewKind.Topics, open.ToHashSet(StringComparer.Ordinal), null, null, false, fields, draft);
            return focus is not null && drawn.Any(e => e is QuestionEntry q && q.Key == focus || e is FixCardEntry c && c.Key == focus)
                ? (ResultsViewKind.Topics, open, focus) : null;
        }
        foreach (var box in topics.Topics.Where(b => b.On).OrderBy(b => b.Rows.Any(r => r.Id == rowId) ? 0 : 1))
        {
            var asks = TopicAsks.Of(model, box, fields, draft);
            var mine = asks.First.Concat(asks.More).Select((a, i) => (a, i))
                           .Where(x => x.a.Question is not null && carriers.Contains(x.a.Card.Key)).ToList();
            if (mine.Count == 0)
                continue;
            var open = new List<string> { box.Key };
            open.AddRange(mine.Select(x => TopicAskKey(box) + "|" + CardKey(x.a.Card)));
            if (mine.Any(x => x.i >= TopicAsks.Shown))
                open.Add(TopicAskMoreKey(box));
            if (Drawn(open) is { } way)
                return way;
        }
        if (model.OffAnswers is { } off
            && ProjectQuestions.Folded(group, off, fields, draft).Where(q => carriers.Contains(q.Card.Key)).ToList() is { Count: > 0 } offMine
            && Drawn([OffTopicsKey, OffQuestionsKey, .. offMine.Select(q => OffAskKey(q.Card))]) is { } offWay)
            return offWay;
        // nothing draws it (never expected): the result's own place in Topics, never a view the switch doesn't offer
        return (ResultsViewKind.Topics, PathTo(model, ResultsViewKind.Topics, rowId, fields, draft), null);
    }

    /// <summary>Whether an answer chosen in the card changed what the questions card shows (a follow-up brought in or
    /// hidden, so its title's count, its questions or its "+ N more"): only then is the list drawn again, so a box
    /// being typed in keeps its keyboard.</summary>
    public static bool QuestionsDiffer(IReadOnlyList<ListEntry> before, IReadOnlyList<ListEntry> after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        static IEnumerable<string> Shape(IReadOnlyList<ListEntry> entries) => entries.Select(e => e switch
        {
            FixGroupEntry g => "group:" + g.Key + ":" + g.Group.Title,
            QuestionEntry q => "question:" + q.Key + ":" + q.Question.Affects,
            MoreQuestionsEntry m => "more:" + m.Hidden,
            OffQuestionsEntry o => "off:" + o.Count,
            _ => null,
        }).OfType<string>();
        return !Shape(before).SequenceEqual(Shape(after), StringComparer.Ordinal);
    }

    /// <summary>Whether the list must be drawn again after an answer is chosen for <paramref name="answered"/>
    /// (<paramref name="before"/>, the list shown; <paramref name="after"/>, the list now): its questions changed
    /// (<see cref="QuestionsDiffer"/>), or the question just answered is answered by a pick (a dropdown, Yes / No) and shown
    /// more than once (the same fact asked in two open topics: review round 1), so the answer chosen in one shows in every
    /// other, never "Choose…" beside a Save that counts it. Only the field answered counts (review round 2: a key typed in
    /// one box redrew the list for a pick shown twice elsewhere, and took the box from under the typing); a typed answer
    /// never draws the list again for being shown twice (it is kept in step in place).</summary>
    public static bool Redraws(IReadOnlyList<ListEntry> before, IReadOnlyList<ListEntry> after, MarkDefinition? answered)
    {
        ArgumentNullException.ThrowIfNull(after);
        return QuestionsDiffer(before, after)
               || answered is not null
                  && after.OfType<QuestionEntry>().Select(q => q.Question.Field)
                          .Count(f => f is { Kind: FieldKind.Choice or FieldKind.YesNo } && f.Mark.Guid == answered.Guid) > 1;
    }

    /// <summary>The scope of the rule lines under the pinned fails (<see cref="RuleLineKey"/>).</summary>
    internal const string PinnedScope = "pinned";

    /// <summary>A rule line's key: its list (<paramref name="scope"/>: the pinned fails, a topic, a topic's settled fold)
    /// and its rule, so the same rule pinned and in its topic opens apart. One key for the list and the way to a result
    /// (PR 6 review round 2: the way never opened the line).</summary>
    public static string RuleLineKey(string scope, string rule) => "rule:" + scope + "|" + rule;

    /// <summary>The topics view's lines of <paramref name="rows"/> (Ben's decision 5 of 2026-12-06): one line per rule of
    /// more than one place (<paramref name="asLine"/>: the rules drawn as a line), its places under it when its key is
    /// open, keyed under its list (<paramref name="scope"/>); a rule of one place is its row. Each row as the plain list
    /// places it (<paramref name="byId"/>: its status, stale or not).</summary>
    internal static List<ListEntry> RuleLineEntries(IEnumerable<ResultRow> rows, string scope, IReadOnlySet<string> open,
                                                    IReadOnlyDictionary<string, ListRow> byId, bool stale, Func<string, bool>? asLine = null)
    {
        var entries = new List<ListEntry>();
        void Rows(IEnumerable<ResultRow> list)
        {
            foreach (var r in list)
                if (byId.TryGetValue(r.Id, out var p))
                    entries.Add(new ListRowEntry(p));
        }
        foreach (var (rule, places, isLine) in RuleGroups(rows, asLine))
        {
            if (!isLine)
            {
                Rows(places);
                continue;
            }
            var worst = RuleCounts.ByRule(places.Select(r => (r.Verdict, r.RuleKey)))[rule];
            var key = RuleLineKey(scope, rule);
            var lineOpen = open.Contains(key);
            var status = places.Where(r => r.Verdict == worst).Select(r => byId.TryGetValue(r.Id, out var p) ? p.Status : StatusOfVerdict(worst, stale)).First();
            entries.Add(new RuleLineEntry(key, rule, RuleLineName(places), worst, status, places, lineOpen));
            if (lineOpen)
                Rows(places);
        }
        return entries;
    }

    /// <summary>The fails pinned at the top of Topics, from every topic, on or off (Ben's decision 4 of 2026-12-06).</summary>
    internal static List<ResultRow> Pinned(TopicView topics) =>
        [.. topics.Topics.SelectMany(b => b.Rows.Where(r => r.Verdict == Gordium.Worker.Verdict.DoesNotComply))];

    /// <summary>Under a topic's settled fold, the rules drawn as a line: those settled everywhere in the topic (each rule's
    /// worst over the topic); a rule failing or in review above keeps its settled places as rows (review round 1).</summary>
    private static Func<string, bool> SettledEverywhere(TopicBox box)
    {
        var worstHere = RuleCounts.ByRule(box.Rows.Concat(box.SettledRows).Select(r => (r.Verdict, r.RuleKey)));
        return rule => worstHere[rule] is Gordium.Worker.Verdict.Complies or Gordium.Worker.Verdict.MetAsStated or Gordium.Worker.Verdict.NotApplicable;
    }

    /// <summary>A list's rows by rule, in order: each rule's places, and whether they are one line (more than one place,
    /// and a rule <paramref name="asLine"/> allows) or each its row. What the list draws and the way to a result both use it.</summary>
    private static IEnumerable<(string Rule, List<ResultRow> Places, bool Line)> RuleGroups(IEnumerable<ResultRow> rows, Func<string, bool>? asLine) =>
        rows.GroupBy(r => r.RuleKey, StringComparer.Ordinal)
            .Select(g => (g.Key, g.ToList(), g.Count() > 1 && (asLine is null || asLine(g.Key))));

    /// <summary>A rule line's name: the rule as each place's name says it (<see cref="ResultViews.RuleOf"/>), else the
    /// words its places' names begin with ("Side yard" for "Side yard, narrower" and "Side yard, wider"), else every
    /// place's name: never one place's name for the rule (review round 1).</summary>
    public static string RuleLineName(IReadOnlyList<ResultRow> places)
    {
        ArgumentNullException.ThrowIfNull(places);
        if (ResultViews.RuleOf(places) is { } rule)
            return rule;
        var names = ResultViews.RuleNames(places);
        var words = names.Select(n => n.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToList();
        var same = 0;
        while (words.All(w => w.Length > same && w[same] == words[0][same]))
            same++;
        var common = string.Join(' ', words[0].Take(same)).TrimEnd(',', ';', ':', '-', '\u2014', ' ');
        return common.Length > 0 ? common : string.Join(" / ", names);
    }

    /// <summary>The cards of the questions card as it shows them (<see cref="ProjectQuestions.Of"/>).</summary>
    private static IReadOnlyList<FixCard> Shown(FixGroup group, IReadOnlyList<SetupField>? fields, SetupDraft? draft) =>
        [.. ProjectQuestions.Of(group, fields, draft).Select(q => q.Card)];

    /// <summary>The questions card's foot, for a screen reader (review round 2: its scope note said first, and nothing
    /// promised that isn't chosen).</summary>
    public const string FootWords = "Enter saves what you chose, once you have chosen. " + ProjectQuestions.NothingSaved;

    /// <summary>What a screen reader says for an opener (review round 5: on the list item the keyboard is on, not
    /// inside it): its title, which code governs (a book's note), its status, and its counts; null for other entries.</summary>
    public static string? Spoken(ListEntry e) => e switch
    {
        FixGroupEntry g => $"{g.Group.Title}, {StatusLook.Word(g.Status)}, {g.Group.SeeWords}" + (g.Open ? ", open" : ", folded"),
        FixCardEntry c => $"{c.Card.Title}, {PaneWords.RulesAndPlaces(c.Card.Rows)}" + (c.Open ? ", open" : ", folded"),
        CodeNodeEntry n => string.Join(", ", new[] { Title(n.Node), n.Node.Note, StatusLook.Word(n.Status),
                                                     n.Counts is { IsZero: false } c ? c.Spoken : null, n.Node.Line, n.Node.Scope }.OfType<string>())
                           + (n.CanOpen ? n.Open ? ", open" : ", folded" : ""),
        QuestionEntry q => $"{q.Question.Card.Headline}, {ProjectQuestions.AskedBy(q.Question.Rules)}"
                           + (q.Question.Field is null ? ", " + ProjectQuestions.NoField : "") + (q.Open ? ", results shown" : ""),
        MoreQuestionsEntry m => ProjectQuestions.MoreWords(m.Hidden, m.Open),
        TopicAskEntry a => a.Asks.Words,
        PinnedFailsEntry p => p.Words,
        RuleLineEntry r => (r.Mark is { } mark ? PaneTree.RowName(mark, r.Status == PanelStatus.Stale, r.Name) : $"{StatusLook.Word(r.Status)}: {r.Name}")
                           + $", {r.PlacesWords}" + (r.Open ? ", open" : ", folded"),
        OffTopicsEntry o => $"{o.Words}. {o.Sub}" + (o.Open ? ", open" : ", folded"),
        OffQuestionsEntry o => $"{o.Words}, {(o.Open ? "open" : "folded")}. {ProjectQuestions.OffBlank}",
        AnswerFootEntry f => string.Join(" ", new[] { f.Note, f.Scope, FootWords }.OfType<string>()),
        CheckSetsEntry s => $"Check sets: {s.Words}" + (s.Open ? ", open" : ", folded") + (s.NextWords is { } next ? ". " + next : ""),
        SetToggleEntry t => $"{t.Count.Set.Name}, {(t.Count.On ? "on" : "off")}, {t.Count.Words}",
        OffFailsEntry f => $"{f.Words} {(f.Open ? "Shown" : "Show them")}",
        PhaseNamesEntry => "The phases' names",
        ChapterEntry c => string.Join(", ", new[] { c.Chapter.Name, c.Chapter.Sub, c.Chapter.CountWords(c.Stale), c.Chapter.Note }.OfType<string>().Where(s => s.Length > 0))
                          + (c.Open ? ", open" : ", folded"),
        ClauseDetailEntry d => DetailWords(d.Clause),
        CodeBookEntry b => b.Book.Note is { } bookNote ? $"{b.Book.Document}. {bookNote}" : b.Book.Document,
        ChapterEndEntry { Gaps: { } gaps } => gaps,
        NotCheckedEntry n => n.Words,
        ClauseEntry c => $"{c.Clause.Title}, {ClauseWords(c.Clause, c.Status)}" + (c.Open ? ", open" : ", folded"),
        ClauseMoreEntry m => m.Open ? "Show fewer results" : $"Show {m.Hidden} more {(m.Hidden == 1 ? "result" : "results")}",
        TopicsStripEntry s => s.View.Strip(s.Stale),
        TopicEntry t => $"{t.Box.Title}, {t.Badge}" + (t.Open ? ", open" : ", folded"),
        TopicMoreEntry m => m.Words,
        TopicNextEntry n => n.Next is { } next ? $"Next topic: {next.Title}" : "The last topic",
        StillOpenEntry s => $"{s.Words}. {TopicView.StillOpenWords}",
        // the calm pane's (2026-12-07)
        FilterBarEntry f => (f.Stale ? "Last check: " : "") + "Show: " + string.Join(", ", PaneTree.Filters.Select(x => PaneTree.ChipWords(x, f.Counts) + (x == f.Filter ? " (chosen)" : ""))),
        DetailsEntry d => DetailsEntry.Words + (d.Open ? ", open" : ", folded"),
        CheckedByYouEntry y => CheckedByYou.Spoken(y),
        ReviewIntroEntry => ReviewIntroEntry.Words,
        HandSectionTickEntry h => HandSections.Spoken(h),
        IssueGroupEntry g => IssueGroups.Spoken(g),
        BlockerEntry b => Blockers.Spoken(b),
        BlockersHeadEntry h => Blockers.HeadWords,
        DetailsTopEntry => DetailsTopEntry.Spoken,
        // the fails' letter and a filter's grey lines (the pane redesign, 2026-12-20)
        // a lettered number ("B2") says its book: the book's heading isn't a stop of its own (review round 2)
        FailItemEntry f => (f.Stale ? "Last check: " : "") + $"Fail {f.Fail.Number}" + (char.IsLetter(f.Fail.Number[0]) ? $", {f.Fail.Book}" : "") + $": {f.Fail.Name}. "
                           + string.Join(". ", new[] { f.Fail.Figure?.Words ?? f.Fail.Figures, f.Fail.Where }.Where(w => !string.IsNullOrWhiteSpace(w))),
        FailHeadEntry h => (h.Stale ? "Last check: " : "") + h.Words,
        NoFailsEntry n => (n.Stale ? "Last check: " : "") + n.Words,
        OverlineEntry o => o.Words,
        HiddenBookEntry { ZoningOff: true } z => (z.Stale ? "Last check: " : "") + z.Words,
        HiddenBookEntry { LawDown: true } d => (d.Stale ? "Last check: " : "") + d.Words,
        HiddenBookEntry h => (h.Stale ? "Last check: " : "") + "Hidden by the filter: " + h.Words,

        _ => null,
    };

    /// <summary>An open clause's detail as a screen reader says it: its description, the code's words with where they
    /// are, and what settles it.</summary>
    public static string DetailWords(Clause clause)
    {
        ArgumentNullException.ThrowIfNull(clause);
        var said = new List<string> { clause.Title + "." };
        said.AddRange(clause.About.Select(a => a + "."));
        said.AddRange(clause.Quotes.Select(q => $"The code says: “{q.Text}”" + (q.Where is { } w ? $" ({w})." : ".")));
        if (clause.Settles is { } settles)
            said.Add("What settles it: " + settles);
        return string.Join(" ", said);
    }

    /// <summary>A clause's state in words, as its glyph says it: met as stated in its own words, never complies;
    /// stale is the clock's words.</summary>
    public static string ClauseWords(Clause clause, PanelStatus status)
    {
        ArgumentNullException.ThrowIfNull(clause);
        return status switch
        {
            PanelStatus.MetAsStated => PaneWords.MetAsStated,
            PanelStatus.NotApplicable => "Doesn't apply",
            _ => StatusLook.Word(status),
        };
    }

    /// <summary>An opener's tooltip, shown on hover and on the item the keyboard is on: a card's headline and the
    /// checker's words behind it ("Why"); a book's note and the law's quoted words behind which code governs; null for
    /// the rest.</summary>
    public static string? Tip(ListEntry e) => e switch
    {
        // the checker's words under a card named by its rule (egress UI audit, finding 3)
        FixCardEntry c => (c.Card.Title == c.Card.Headline ? c.Card.Headline : $"{c.Card.Title}\n{c.Card.Headline}")
                          + (c.Card.Why is { } why ? $"\n\nWhy: {why}" : ""),
        CodeNodeEntry { Node.Note: { } note } n => n.Node.NoteTooltip is { } quotes ? $"{note}\n\n{quotes}" : note,
        SetToggleEntry t => t.Count.Set.Covers,
        CheckSetsEntry => SetsTip,
        ClauseEntry c => c.Clause.About.Count == 0 ? null : string.Join("\n", c.Clause.About),
        IssueGroupEntry => IssueGroups.Tip,
        _ => null,
    };

    /// <summary>A tree line's tooltip, on the line and on its list item alike (the compact lines, 2026-12-14: review
    /// round 1, findings 2 and 4): its full title (the line may cut it short), which code governs with the law's words,
    /// what its rules came to and what isn't checked yet, its scope note.</summary>
    public static string TreeTip(CodeNodeEntry e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return string.Join("\n\n", new[] { Title(e.Node), Tip(e), e.Node.Line, e.Node.Scope }.Where(w => !string.IsNullOrWhiteSpace(w)));
    }

    /// <summary>A node's title as shown: its number and title ("10 MEANS OF EGRESS"), a fold's title alone.</summary>
    public static string Title(CodeNode n) => n.Number is { Length: > 0 } number && n.Level != CodeLevel.Others ? $"{number} {n.Title}" : n.Title;

    /// <summary>The keys to open so a row shows in a view (its group and card, or its document, chapter, section
    /// and rule): what "show this result" opens, so no row is ever out of reach.</summary>
    /// <summary>Where a result opens (the selection strip, a detail's link): in <paramref name="view"/> by
    /// <see cref="PathTo"/>, else, for a result What to fix doesn't list (one in a check set turned off), in By code,
    /// which lists every result; so every result opens somewhere, whatever the check sets.</summary>
    public static (ResultsViewKind View, IReadOnlyList<string> Keys) WayTo(ResultViewsModel model, ResultsViewKind view, string rowId,
                                                                          IReadOnlyList<SetupField>? fields = null, SetupDraft? draft = null,
                                                                          TopicView? topics = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        var path = PathTo(model, view, rowId, fields, draft, topics);
        return path.Count > 0 || view == ResultsViewKind.ByCode ? (view, path)
            : (ResultsViewKind.ByCode, PathTo(model, ResultsViewKind.ByCode, rowId, fields, draft));
    }

    public static IReadOnlyList<string> PathTo(ResultViewsModel model, ResultsViewKind view, string rowId,
                                               IReadOnlyList<SetupField>? fields = null, SetupDraft? draft = null, TopicView? made = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        // made: the topics view of this model, fields and draft when the caller has it already (many results' ways at once)
        if (view == ResultsViewKind.Topics && (made ?? TopicView.Of(model, fields, draft)) is { } topics)
        {
            // its topic, and "+ N more comply" for a settled one; a result the topics don't list (one in review in a
            // topic turned off) has none here, so it opens in By code (review round 1 of PR 3)
            // and the line of its rule where its places are one line (PR 6 review round 2: the way never opened it), grouped
            // as the list groups them (RuleGroups): under the pinned fails for a fail, else in its topic or its fold
            string? Line(IEnumerable<ResultRow> rows, string scope, Func<string, bool>? asLine = null) =>
                RuleGroups(rows, asLine).FirstOrDefault(g => g.Places.Any(r => r.Id == rowId)) is { Line: true } g ? RuleLineKey(scope, g.Rule) : null;
            var pinnedLine = Line(Pinned(topics), PinnedScope);
            foreach (var box in topics.Topics)
            {
                if (box.Rows.Any(r => r.Id == rowId))
                    return [box.Key, .. new[] { pinnedLine ?? Line(box.Rows, box.Key) }.OfType<string>()];
                if (box.SettledRows.Any(r => r.Id == rowId))
                    return [box.Key, TopicMoreKey(box), .. new[] { Line(box.SettledRows, TopicMoreKey(box), SettledEverywhere(box)) }.OfType<string>()];
            }
            return [];
        }
        if (view is ResultsViewKind.Chapters or ResultsViewKind.Topics)
        {
            // its chapter and clause, and the clause's "Show all" when it is past the first few
            foreach (var chapter in model.Chapters.SelectMany(b => b.Chapters))
                foreach (var clause in chapter.Clauses)
                {
                    var at = clause.Rows.ToList().FindIndex(r => r.Id == rowId);
                    if (at < 0)
                        continue;
                    return at >= ClauseRowsAtFirst ? [chapter.Key, clause.Key, ClauseMoreKey(clause)] : [chapter.Key, clause.Key];
                }
            return [];
        }
        if (view == ResultsViewKind.WhatToFix)
        {
            foreach (var g in model.Fix)
            {
                if (!g.Rows.Any(r => r.Id == rowId))
                    continue;
                if (g.Kind is FixKind.Fails or FixKind.NotChecked or FixKind.Done)
                    return [GroupKey(g)];
                // the questions as the card shows them (a follow-up held back: its results are on its parent's)
                var cards = g.Kind == FixKind.Answer ? Shown(g, fields, draft) : g.Cards;
                var at = cards.ToList().FindIndex(c => c.Rows.Any(r => r.Id == rowId));
                // a question past the first few is behind "+ N more questions" (the key is harmless elsewhere)
                return g.Kind == FixKind.Answer && at >= ProjectQuestions.ShownAtFirst
                    ? [GroupKey(g), MoreQuestionsKey, CardKey(cards[at])]
                    : [GroupKey(g), CardKey(cards[at])];
            }
            // a fail in a set turned off: under its own line (check sets, safety rule 3)
            return model.Sets is { } sets && sets.OffFails.Any(r => r.Id == rowId) ? [OffFailsKey] : [];
        }
        List<string>? Find(CodeNode n, string key)
        {
            if (n.Rows.Any(r => r.Id == rowId))
                return [key];
            for (var i = 0; i < n.Children.Count; i++)
                if (Find(n.Children[i], NodeKey(key, i)) is { } path)
                    return [key, .. path];
            return null;
        }
        for (var i = 0; i < model.Code.Count; i++)
            if (Find(model.Code[i], NodeKey("", i)) is { } path)
                return path;
        return [];
    }
}
