using System.Text.Json;
using Gordium.Worker;

namespace Gordium.Revit.Reading;

// The results by topic, in the architect's order (docs/decisions/2026-12-04_check_first_topics.md, PR 3; the design's
// "Results in your order" and "Reorder and move on" boards): each topic turned on, in the order the architect dragged
// them to (CheckSetChoice.Ordered), with a badge that stays until what it says is fixed ("1 rule fails · 18 in review · 1 to answer", "All
// comply"); the results of no topic after them; then each topic turned off, saying it is off, its failing rules and how many of its rules aren't shown (a fail
// is always listed, check-sets safety rule 3); and what is still open. Topics are never gates: any topic opens, in any
// order, finished or not; "Next topic" only opens the next one. Display only: the order never changes what is checked or
// any result. Revit-free and tested (TopicOrderTests).

/// <summary>One topic as the view lists it.</summary>
/// <param name="Set">Its check set, or null for the results of no topic ("Other results", always listed).</param>
/// <param name="Number">Its place among the topics turned on (1 first), or 0 for one turned off or "Other results".</param>
/// <param name="On">Whether it is turned on (off: only its fails are listed under it).</param>
/// <param name="Rows">Its results the view lists, worst first (a topic off: only what fails).</param>
/// <param name="SettledRows">Its results that comply, are met as stated or don't apply (listed under "+N more").</param>
/// <param name="Fails">How many of its rules fail (each rule once, at its worst place: Ben's decision 5 of 2026-12-06).</param>
/// <param name="Review">How many of its rules need review or aren't checked yet (none of their places failing).</param>
/// <param name="ToAnswer">How many questions its results wait on: for a topic on, the asks it lists (TopicAsks: the
/// questions about the project, the marks, the surveys, shown and under "N more questions"), so its badge and its list
/// agree (eval of the UX stack: "4 to answer" over 3 asks and "12 more questions"); for a topic off, the questions
/// folded for it.</param>
public sealed record TopicBox(CheckSet? Set, int Number, bool On, IReadOnlyList<ResultRow> Rows, IReadOnlyList<ResultRow> SettledRows,
                              int Fails, int Review, int ToAnswer)
{
    /// <summary>A topic turned off: how many of its rules the view doesn't list (all but those that fail, which are always
    /// listed); 0 for a topic on.</summary>
    public int NotShown { get; init; }

    /// <summary>How many of its results fail: the places of its <see cref="Fails"/> rules.</summary>
    public int FailPlaces { get; init; }

    /// <summary>How many of <see cref="Review"/>'s rules aren't checked yet (Gordium can't check them: a person does), said
    /// apart from those in review as the summary and the card say them (review round 1 of the eval fixes).</summary>
    public int NotChecked { get; init; }
    /// <summary>Whether its rules wait on a question still open (the card's <see cref="CheckFirst.Gates"/>: new building
    /// or work on an existing one): never said "No results" nor drawn as not applicable while it is (review round 1 of the
    /// eval fixes: the card said "Not ruled out yet" and the Topics view beside it "No results", grey).</summary>
    public bool Waits => WaitsOn is not null;

    /// <summary>What a waiting topic's badge says (<see cref="CheckFirst.Gate.Badge"/>): the question it waits on, or that
    /// its law didn't run on this check (review round 2).</summary>
    public string? WaitsOn { get; init; }

    /// <summary>Waits, and nothing else open says more: said "Waits on …" or "Its rules didn't run" and drawn in review,
    /// never "No results", "Doesn't apply" nor "All comply" (review round 3: a topic two laws share read "All comply" on
    /// one law's rows while the other's rules were refused).</summary>
    public bool OnlyWaits => Waits && Fails == 0 && Review == 0 && ToAnswer == 0;

    /// <summary>Said of a topic whose rules wait on an open question.</summary>
    public const string WaitsWords = CheckFirst.WaitsOnProjectWork;
    /// <summary>Its key in the list (what is open is kept by it).</summary>
    public string Key => "topic:" + (Set?.Key ?? "");

    /// <summary>The heading's words: "2 · Escape windows", "Off · Zoning", "Other results".</summary>
    public string Title => Set is null ? ResultViews.Unplaced : On ? $"{Number} · {Set.Name}" : $"Off · {Set.Name}";

    /// <summary>The badge, kept until what it says is fixed: "1 rule fails · 18 in review · 1 to answer" (all that is open, eval of 2026-12-06), "All comply"
    /// (only when every result complies or doesn't apply, at least one complying), "Met as stated" beside them, "Doesn't
    /// apply", "No results"; a topic turned off says it is off, its failing rules and how many of its rules aren't shown ("Off: 25
    /// rules not shown", "Off: 1 rule fails, 24 not shown"), never a verdict on what isn't shown.
    /// Stale: what was checked before an edit is never said to comply.</summary>
    public string Badge(bool stale)
    {
        // a topic turned off says it is off and how much of it isn't listed, never a verdict on what isn't (UX audit of
        // 2026-12-06: "Nothing fails" over Zoning's 25 results in review read as "zoning is fine"); its fails, always
        // listed, are counted
        if (!On && Set is not null)
            return "Off: " + string.Join(", ", new[]
            {
                Fails == 0 ? null : RuleCounts.FailWords(Fails, FailPlaces),
                // the first count names rules (review round 9: "Off: 25 not shown" didn't say of what)
                NotShown == 0 ? null : $"{(Fails == 0 ? RuleCounts.RulesWords(NotShown) : NotShown.ToString(System.Globalization.CultureInfo.InvariantCulture))} not shown",
            }.OfType<string>().DefaultIfEmpty(WaitsOn is { } w ? char.ToLowerInvariant(w[0]) + w[1..] : "no results"));
        // what is open, all of it (eval of 2026-12-06: "1 to answer" stood over 18 results in review): its rules that fail,
        // its rules in review, the questions they wait on, each counted by rule, the first naming "rules" (Ben's decision 5
        // of 2026-12-06); stale, only the fails (what was checked before an edit is never counted as if current, and a
        // fail is never hidden behind the clock)
        if (stale)
            return Fails > 0 ? RuleCounts.FailWords(Fails, FailPlaces) : PaneWords.StaleTopic;
        var inReview = Review - NotChecked;
        var open = new[]
        {
            Fails == 0 ? null : RuleCounts.FailWords(Fails, FailPlaces),
            inReview == 0 ? null : Fails == 0 ? $"{RuleCounts.RulesWords(inReview)} in review" : $"{inReview} in review",
            NotChecked == 0 ? null : Fails == 0 && inReview == 0 ? $"{RuleCounts.RulesWords(NotChecked)} not checked yet" : $"{NotChecked} not checked yet",
            ToAnswer == 0 ? null : $"{ToAnswer} to answer",
        }.OfType<string>().ToList();
        if (open.Count > 0)
            return string.Join(" · ", open);
        if (OnlyWaits)
            return WaitsOn!;
        if (Rows.Count + SettledRows.Count == 0)
            return "No results";
        if (SettledRows.All(r => r.Verdict == Verdict.NotApplicable))
            return "Doesn't apply";
        // "complies" only where some rule complies everywhere in the topic (review round 2: met as stated alone is the
        // architect's word; review round 13 of PR 1: each rule at its worst place, as the fold under it says them)
        if (!SettledRule(Verdict.Complies))
            return "Met as stated";
        return SettledRule(Verdict.MetAsStated) ? "Complies or met as stated" : "All comply";
    }

    /// <summary>What is left in the topic, as the calm pane's Details lists it ("16 to answer"): its fails first (never
    /// left unsaid), else the questions it asks, else its rules in review, else those not checked yet; a topic waiting on a
    /// question says so; a topic turned off, or one stale, says its badge's words; a topic with nothing open says
    /// "Nothing open", never a pass word (the calm pane's safety rule 2: "complies" and "All comply" are the verdict's to say,
    /// once nothing is open anywhere).</summary>
    public string Left(bool stale)
    {
        if (stale || !On && Set is not null)
            return Badge(stale);
        // every part of what is open, as the badge says it (review round 1: "1 to answer" alone stood over 200 rules in
        // review, the bug the badge's own eval of 2026-12-06 fixed): its questions first, as the design shows them
        var inReview = Review - NotChecked;
        var open = new[]
        {
            Fails == 0 ? null : RuleCounts.FailWords(Fails, FailPlaces),
            ToAnswer == 0 ? null : $"{ToAnswer} to answer",
            inReview == 0 ? null : $"{inReview} in review",
            NotChecked == 0 ? null : $"{NotChecked} not checked yet",
        }.OfType<string>().ToList();
        if (open.Count > 0)
            return string.Join(" · ", open);
        if (OnlyWaits)
            return WaitsOn!;
        return Rows.Count + SettledRows.Count == 0 ? "No results" : NothingOpen;
    }

    /// <summary>What <see cref="Left"/> says of a topic with nothing open.</summary>
    public const string NothingOpen = "Nothing open";

    /// <summary>Whether some settled rule of the topic has <paramref name="verdict"/> as its worst over the topic (each
    /// rule once at its worst place: Ben's decision 5 of 2026-12-06), as the fold under the topic names them.</summary>
    public bool SettledRule(Verdict verdict)
    {
        var worst = RuleCounts.ByRule(Rows.Concat(SettledRows).Select(r => (r.Verdict, r.RuleKey)));
        return SettledRows.Any(r => worst[r.RuleKey] == verdict);
    }

    /// <summary>The badge's status (its glyph): fails, review, or settled; stale once the model changed.</summary>
    public PanelStatus Status(bool stale) =>
        Fails > 0 ? stale ? PanelStatus.Stale : PanelStatus.Fails
        : stale ? PanelStatus.Stale
        : !On ? PanelStatus.NotApplicable
        : Review > 0 || OnlyWaits ? PanelStatus.Review
        : SettledRows.Count == 0 ? PanelStatus.NotApplicable
        : SettledRows.Any(r => r.Verdict == Verdict.MetAsStated) ? PanelStatus.MetAsStated
        : SettledRows.All(r => r.Verdict == Verdict.NotApplicable) ? PanelStatus.NotApplicable
        : PanelStatus.Complies;
}

/// <summary>The view: the topics on in order, "Other results", the topics off, and what is still open.</summary>
public sealed record TopicView(IReadOnlyList<TopicBox> Topics, int OpenFails, int OpenQuestions)
{
    /// <summary>The topics turned on, in the architect's order.</summary>
    public IReadOnlyList<TopicBox> On => [.. Topics.Where(t => t.On && t.Set is not null)];

    /// <summary>"1 topic needs review · 1 has a fail · 1 all clear": the topics on at a glance. "All clear" only for a
    /// topic with results, every one settled; a topic with none is said apart ("1 with no results"); stale, no topic is
    /// said clear (review round 1 of PR 3).</summary>
    public string Strip(bool stale)
    {
        var on = On;
        // a topic whose rules wait on an open question counts as needing review, never as "no results" or "doesn't apply"
        int fails = on.Count(t => t.Fails > 0), review = on.Count(t => t.Fails == 0 && (t.Review > 0 || t.ToAnswer > 0 || t.OnlyWaits)),
            empty = on.Count(t => t.Fails == 0 && t.Review == 0 && t.ToAnswer == 0 && t.Rows.Count + t.SettledRows.Count == 0 && !t.OnlyWaits),
            // clear: nothing left, and something Gordium checked complies (met as stated or doesn't apply alone is said
            // apart: review round 2)
            clear = on.Count(t => t.Fails == 0 && t.Review == 0 && t.ToAnswer == 0 && !t.OnlyWaits && t.SettledRule(Verdict.Complies)),
            settledOtherwise = on.Count - fails - review - empty - clear;
        var parts = new List<string>();
        // stale, a topic in review is said stale as its badge is (review round 2), never counted as if current
        if (review > 0 && !stale)
            parts.Add(review == 1 ? "1 topic needs review" : $"{review} topics need review");
        if (fails > 0)
            parts.Add(fails == 1 ? "1 has a fail" : $"{fails} have a fail");
        // a fail in a topic turned off, listed all the same, is said here too (eval of 2026-12-06: on Europa the strip
        // said only "5 topics need review" under a headline of a zoning fail)
        // counted by rule with their places, as the badges say them (decision 5; review round 6: "1 fail" over a rule failing
        // in 3 places)
        var offFailing = Topics.Where(t => !t.On && t.Set is not null && t.Fails > 0).ToList();
        if (offFailing.Count > 0)
            parts.Add(RuleCounts.FailWords(offFailing.Sum(t => t.Fails), offFailing.Sum(t => t.FailPlaces))
                      + (offFailing.Count == 1 ? " in a topic turned off" : " in topics turned off"));
        // and a fail of no topic ("Other results"), which no topic on counts (review round 1 of the eval fixes)
        var otherFailing = Topics.Where(t => t.Set is null && t.Fails > 0).ToList();
        if (otherFailing.Count > 0)
            parts.Add(RuleCounts.FailWords(otherFailing.Sum(t => t.Fails), otherFailing.Sum(t => t.FailPlaces)) + $" in {ResultViews.Unplaced}");
        // stale: every settled topic said once as stale, never what it was (review round 3)
        if (stale && clear + settledOtherwise + review > 0)
            parts.Add(PaneWords.StaleTopic);
        else
        {
            if (clear > 0)
                parts.Add(clear == 1 ? "1 all clear" : $"{clear} all clear");
            if (settledOtherwise > 0)
                parts.Add(settledOtherwise == 1 ? "1 met as stated or doesn't apply" : $"{settledOtherwise} met as stated or don't apply");
        }
        if (empty > 0)
            parts.Add(empty == 1 ? "1 with no results" : $"{empty} with no results");
        return parts.Count == 0 ? "No topic is turned on." : string.Join(" · ", parts);
    }

    /// <summary>How many rules the view lists that are in review (the topics on and "Other results": a topic off lists only
    /// its fails), each rule once (Ben's decision 5 of 2026-12-06).</summary>
    public int OpenReview => Topics.Where(t => t.On).Sum(t => t.Review - t.NotChecked);

    /// <summary>How many rules the view lists that aren't checked yet (said apart from those in review).</summary>
    public int OpenNotChecked => Topics.Where(t => t.On).Sum(t => t.NotChecked);

    /// <summary>"Still open: 1 failing rule, 515 rules in review, 8 rules not checked yet, 23 questions to answer", or
    /// null when nothing is: moving on never clears them. Every open rule is counted, not only the questions (eval of
    /// 2026-12-06: "Still open: 23 questions" stood over 515 results in review).</summary>
    public string? StillOpen =>
        OpenFails == 0 && OpenReview == 0 && OpenNotChecked == 0 && OpenQuestions == 0 ? null
        : "Still open: " + string.Join(", ", new[]
        {
            OpenFails == 0 ? null : OpenFails == 1 ? "1 failing rule" : $"{OpenFails} failing rules",
            OpenReview == 0 ? null : OpenReview == 1 ? "1 rule in review" : $"{OpenReview} rules in review",
            OpenNotChecked == 0 ? null : OpenNotChecked == 1 ? "1 rule not checked yet" : $"{OpenNotChecked} rules not checked yet",
            OpenQuestions == 0 ? null : OpenQuestions == 1 ? "1 question to answer" : $"{OpenQuestions} questions to answer",
        }.OfType<string>());

    /// <summary><see cref="StillOpen"/>, saying once stale that it counts the last check (review round 2: it read as
    /// current while every badge said stale; the words are PaneWords', whatever made it stale).</summary>
    public string? StillOpenAt(bool stale) => stale && StillOpen is { } s ? s + PaneWords.StaleStillOpen : StillOpen;

    /// <summary>Said under "Still open".</summary>
    public const string StillOpenWords = "Moving on to another topic never clears them, and Gordium never says Complies while any is open.";

    /// <summary>The topic after <paramref name="key"/> among the topics on (in order), or null for the last.</summary>
    public TopicBox? Next(string key)
    {
        var on = On;
        var at = on.ToList().FindIndex(t => t.Key == key);
        return at >= 0 && at + 1 < on.Count ? on[at + 1] : null;
    }

    /// <summary>The view of <paramref name="model"/>'s answer for its check-set choice, or null when it has none (an
    /// older worker, or views not made from an answer kept). <paramref name="fields"/> and <paramref name="draft"/>:
    /// the questions card as it stands (a follow-up held back isn't one yet).</summary>
    public static TopicView? Of(ResultViewsModel model, IReadOnlyList<SetupField>? fields = null, SetupDraft? draft = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (model.Source is not { } source || model.Sets is not { } sets)
            return null;
        // one code book shown alone (the code menu's pick): its rows, and every fail wherever it is (review round 1: the
        // topics counted every book's rows, settled ones as complying, while the menu said one book)
        var rows = source.Items.Where(i => sets.Choice.Book is not { } book || CodeBookRun.BookOf(i.Raw) == book
                                           || ResultRows.Row(i).Verdict == Verdict.DoesNotComply)
                               .Select(i => (Item: i, Row: ResultRows.Row(i), Set: CheckSetCatalog.SetOf(i.Raw))).ToList();
        // the questions the card asks, and those folded for topics off: each topic counts those its results wait on
        var asked = model.Fix.Where(g => g.Kind == FixKind.Answer).SelectMany(g => ProjectQuestions.Of(g, fields, draft)).Select(q => q.Card).ToList();
        var folded = model.OffAnswers is { } off
            ? ProjectQuestions.Folded(model.Fix.FirstOrDefault(g => g.Kind == FixKind.Answer), off, fields, draft).Select(q => q.Card).ToList() : [];
        var on = sets.Choice.On(sets.Catalog).ToHashSet(StringComparer.Ordinal);
        var known = sets.Catalog.Sets.Select(s => s.Key).ToHashSet(StringComparer.Ordinal);
        var asksOn = new HashSet<(FixKind, string)>();
        TopicBox Box(CheckSet? set, int number, bool isOn, List<ResultRow> mine)
        {
            var worst = mine.Where(r => r.Verdict is Verdict.DoesNotComply or Verdict.NeedsReview or Verdict.NotChecked)
                            .OrderBy(r => r.Verdict switch { Verdict.DoesNotComply => 0, Verdict.NeedsReview => 1, _ => 2 }).ToList();
            var settled = mine.Where(r => r.Verdict is Verdict.Complies or Verdict.MetAsStated or Verdict.NotApplicable).ToList();
            var ids = mine.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
            var questions = (isOn ? asked : folded).Count(c => c.Rows.Any(r => ids.Contains(r.Id)));
            // counted by rule, each rule once at its worst place (Ben's decision 5 of 2026-12-06)
            var tallies = RuleCounts.Of(mine);
            int Rules(params Verdict[] vs) => tallies.Where(t => vs.Contains(t.Verdict)).Sum(t => t.Rules);
            var fails = Rules(Verdict.DoesNotComply);
            var box = new TopicBox(set, number, isOn, isOn ? worst : [.. worst.Where(r => r.Verdict == Verdict.DoesNotComply)],
                                   isOn ? settled : [], fails, Rules(Verdict.NeedsReview, Verdict.NotChecked), questions)
            {
                NotShown = isOn ? 0 : RuleCounts.Rules(mine) - fails,
                FailPlaces = mine.Count(r => r.Verdict == Verdict.DoesNotComply),
                NotChecked = Rules(Verdict.NotChecked),
                WaitsOn = set is null ? null : CheckFirst.OpenGate(source, set.Key)?.Badge,
            };
            if (!isOn)
                return box;
            // a topic on counts what it asks (eval of the UX stack: its badge said "4 to answer", the questions card's only,
            // over 3 asks shown and "12 more questions", the marks among them), and "Still open" counts each ask once
            var listed = TopicAsks.Of(model, box, fields, draft);
            var all = listed.First.Concat(listed.More).Select(a => (a.Card.Kind, a.Card.Key)).ToList();
            asksOn.UnionWith(all);
            return box with { ToAnswer = all.Count };
        }
        var topics = new List<TopicBox>();
        var n = 0;
        foreach (var key in sets.Choice.Ordered(sets.Catalog).Where(on.Contains))
            topics.Add(Box(sets.Catalog.Set(key), ++n, true, [.. rows.Where(r => r.Set == key).Select(r => r.Row)]));
        // a result of no topic, or of one this add-in doesn't know (a later worker's): always listed
        var other = rows.Where(r => r.Set is null || !known.Contains(r.Set)).Select(r => r.Row).ToList();
        if (other.Count > 0)
            topics.Add(Box(null, 0, true, other));
        foreach (var key in sets.Choice.Ordered(sets.Catalog).Where(k => !on.Contains(k)))
            topics.Add(Box(sets.Catalog.Set(key), 0, false, [.. rows.Where(r => r.Set == key).Select(r => r.Row)]));
        var openFails = RuleCounts.Rules(rows.Select(r => r.Row), Verdict.DoesNotComply);
        // every question the card asks and every ask a topic on lists, each once
        asksOn.UnionWith(asked.Select(c => (c.Kind, c.Key)));
        return new TopicView(topics, openFails, asksOn.Count);
    }
}
