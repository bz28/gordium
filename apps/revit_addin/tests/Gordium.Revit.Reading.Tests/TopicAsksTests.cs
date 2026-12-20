using System.Text;
using System.Text.Json.Nodes;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The questions inside each topic (Ben's decision of 2026-12-06): what a topic's results wait on (a question
/// about the project, a mark, a survey) asked inside it, at most 3 shown, ranked by the topic's rules each affects, the rest
/// under "N more questions", never dropped; their rules stay in review, counted. Pinned on the four-unit apartment's real
/// answer, each topic's asks worked out here from the answer's JSON (each item's asks and check set), independently of the
/// pane's code.</summary>
public sealed class TopicAsksTests
{
    private static readonly string Apartment = Path.Combine(UxAnswers.Here, "answers", "four_unit_apartment_check_answer.json");

    private static IReadOnlyList<SetupField> Fields() =>
        SetupScreen.Build(new RevitModel { Document = "apartment.rvt", Marked = [], ProjectMarks = new Dictionary<Guid, MarkValue>() }, [], null).Fields;

    private static (JsonObject Node, ResultViewsModel Views) Load(string preset)
    {
        var node = JsonNode.Parse(File.ReadAllText(Apartment, Encoding.UTF8))!["result"]!.AsObject();
        return (node, ResultViews.Build(UxAnswers.Parse(node), CheckSetChoice.All.Pick(preset)));
    }

    [Fact]
    public void Each_topic_shows_at_most_three_asks_ranked_by_rules_and_folds_the_rest()
    {
        var (node, views) = Load(CheckSetCatalog.All);
        var items = node["view"]!["items"]!.AsArray().Select(i => i!.AsObject()).ToList();
        var any = false;
        // every topic on, "Other results" too (review round 1: its badge counts what it waits on, so it asks it)
        foreach (var box in TopicView.Of(views, Fields())!.Topics.Where(t => t.On))
        {
            var asks = TopicAsks.Of(views, box, Fields(), null);
            Assert.True(asks.First.Count <= TopicAsks.Shown);
            // ranked: never a folded ask settling more of the topic's rules than one shown
            if (asks.More.Count > 0)
                Assert.True(asks.First.Min(a => a.Rules) >= asks.More.Max(a => a.Rules));
            Assert.Equal(asks.First.Select(a => a.Rules).OrderByDescending(r => r), asks.First.Select(a => a.Rules));
            // nothing dropped: the topic's results in review that wait on a question, a mark or a survey are each under
            // an ask shown or folded (the answer's own asks, read here from the JSON)
            var inReview = items.Where(i => (string?)i["check_set"] == box.Set?.Key && (string)i["status"]! == "needs_review"
                                            && i["asks"] is JsonArray a && a.Any(x => (string?)x!["kind"] is "mark" or "survey")).Select(i => (string)i["id"]!).ToHashSet();
            var covered = asks.First.Concat(asks.More).SelectMany(a => a.Card.Rows).Select(r => r.Id).ToHashSet();
            Assert.Empty(inReview.Except(covered));
            any |= asks.First.Count > 0;
        }
        Assert.True(any);
    }

    /// <summary>Eval of the UX stack (live on the twelve-unit, Revit 2027): Exit separation's badge said "55 rules in review ·
    /// 4 to answer" while the topic listed 3 asks and "12 more questions" (the marks among them, counted only by the list).
    /// The badge counts what the topic lists, and "Still open" each ask once; the asks counted here from the answer's JSON
    /// (each topic's results in review and their asks of a mark or a survey), never from the badge's code.</summary>
    [Fact]
    public void A_topics_badge_counts_the_asks_it_lists_marks_and_surveys_too()
    {
        var (node, views) = Load(CheckSetCatalog.All);
        var items = node["view"]!["items"]!.AsArray().Select(i => i!.AsObject()).ToList();
        var fields = Fields();
        var view = TopicView.Of(views, fields)!;
        var withMarks = 0;
        var every = new HashSet<(FixKind, string)>();
        foreach (var box in view.Topics.Where(t => t.On))
        {
            var asks = TopicAsks.Of(views, box, fields, null);
            var listed = asks.First.Count + asks.More.Count;
            Assert.Equal(listed, box.ToAnswer);
            if (listed > 0)
                Assert.Contains($"{listed} to answer", box.Badge(false), StringComparison.Ordinal);
            every.UnionWith(asks.First.Concat(asks.More).Select(a => (a.Card.Kind, a.Card.Key)));
            // the marks and surveys this topic's results in review wait on, by their ask keys, read from the JSON: each is
            // one of the asks counted
            var keys = items.Where(i => (string?)i["check_set"] == box.Set?.Key && (string)i["status"]! == "needs_review")
                            .SelectMany(i => (i["asks"] as JsonArray ?? new JsonArray()).Select(x => x!.AsObject()))
                            .Where(x => (string?)x["kind"] == "survey" || ((string?)x["kind"] == "mark" && (string?)x["field"] is { } f
                                        && !f.StartsWith("facts.", StringComparison.Ordinal) && !f.StartsWith("building.", StringComparison.Ordinal)))
                            .Select(x => (string)x["key"]!).ToHashSet(StringComparer.Ordinal);
            Assert.Empty(keys.Except(asks.First.Concat(asks.More).Select(a => a.Card.Key)));
            if (keys.Count > 0 && box.Set is not null)
            {
                withMarks++;
                Assert.True(box.ToAnswer >= keys.Count, $"{box.Set.Key}: {box.ToAnswer} to answer under {keys.Count} marks and surveys");
            }
        }
        Assert.True(withMarks > 0, "the four-unit has topics whose results wait on marks: the case the badge missed");
        // "Still open" counts each ask once, those of every topic on and every question the card asks
        var questions = views.Fix.Where(g => g.Kind == FixKind.Answer).SelectMany(g => ProjectQuestions.Of(g, fields, null)).Select(q => (q.Card.Kind, q.Card.Key));
        Assert.Equal(every.Union(questions).Count(), view.OpenQuestions);
    }

    [Fact]
    public void An_open_topic_lists_its_asks_before_its_results_and_never_twice_the_same_key()
    {
        var (_, views) = Load("design_development");
        var topics = TopicView.Of(views, Fields())!;
        var box = topics.On.First(b => TopicAsks.Of(views, b, Fields(), null).More.Count > 0);
        var asks = TopicAsks.Of(views, box, Fields(), null);
        var entries = ResultViewList.Layout(views, [], ResultsViewKind.Topics, new HashSet<string> { box.Key }, null, null, false, Fields());
        var at = entries.ToList().FindIndex(e => e is TopicEntry t && t.Key == box.Key);
        Assert.IsType<TopicAskEntry>(entries[at + 1]);
        Assert.StartsWith($"{asks.First.Count} answers settle ", ((TopicAskEntry)entries[at + 1]).Asks.Words, StringComparison.Ordinal);
        var shown = entries.Skip(at + 2).TakeWhile(e => e is QuestionEntry or FixCardEntry).ToList();
        Assert.Equal(TopicAsks.Shown, shown.Count);
        var more = Assert.Single(entries.OfType<MoreQuestionsEntry>(), m => m.Key == ResultViewList.TopicAskMoreKey(box));
        Assert.Equal(asks.More.Count, more.Hidden);
        // the rest folded, never dropped: opening it lists every ask
        var opened = ResultViewList.Layout(views, [], ResultsViewKind.Topics, new HashSet<string> { box.Key, more.Key }, null, null, false, Fields());
        var all = opened.Where(e => e is QuestionEntry q && q.Key.StartsWith(ResultViewList.TopicAskKey(box), StringComparison.Ordinal)
                                    || e is FixCardEntry c && c.Key.StartsWith(ResultViewList.TopicAskKey(box), StringComparison.Ordinal)).ToList();
        Assert.Equal(asks.First.Count + asks.More.Count, all.Count);
        // keys are the topic's own: one question in two topics opens apart
        var keys = opened.Select(e => e.GetType().GetProperty("Key")?.GetValue(e) as string).OfType<string>().ToList();
        Assert.Equal(keys.Count, keys.Distinct().Count());
    }
    private static ResultRow Row(string id) => new(id, id, Verdict.NeedsReview, "NEEDS REVIEW", Tone.Review, null, null, null, null, [], []);

    [Fact]
    public void A_question_carrying_its_held_back_follow_ups_results_is_asked_with_both_results()
    {
        // review round 1 (P1): "Is there an ADU?" on result A, its follow-up "Is the ADU detached?" on result B only, the
        // parent unanswered: the card asks the parent alone, carrying B (a new copy of its card), and the topic asked neither
        var a = Row("a");
        var b = Row("b");
        var parent = new FixCard("field:facts.x", FixKind.Answer, "Is there an ADU?", null, "facts.x", [], [a]);
        var follow = new FixCard("field:facts.y", FixKind.Answer, "Is the ADU detached?", null, "facts.y", [], [b])
        {
            DependsOn = new DependsOn("facts.x", ["No"]),
        };
        var model = new ResultViewsModel("", "", [new FixGroup(FixKind.Answer, "Answer 2 questions", null, [parent, follow], [a, b])], []);
        var box = new TopicBox(null, 1, true, [a, b], [], 0, 2, 1);
        var asks = TopicAsks.Of(model, box, null, null);
        var ask = Assert.Single(asks.First.Concat(asks.More));
        Assert.Equal("field:facts.x", ask.Card.Key);
        Assert.Equal(["a", "b"], ask.Card.Rows.Select(r => r.Id).Order());
        Assert.Equal(2, ask.Rules);                             // two results, each its own rule
        Assert.Equal("field:facts.x", ask.Question!.Card.Key);
        // independent review of PR 4: answering the parent settles A's rule only; B still waits on the follow-up
        Assert.Equal("1 answer settles 1 of 2 rules here", asks.Words);
    }

    private static ResultRow RowOf(string id, string rule, Verdict verdict = Verdict.NeedsReview) =>
        new(id, id, verdict, "W", Tone.Review, null, null, null, null, [], []) { Rule = rule };

    /// <summary>Independent review of PR 4: the shown asks settle a rule only when every one of its places in review here
    /// waits on nothing but them, and a rule that fails here is never one an answer settles (nor counted as in review).</summary>
    [Fact]
    public void An_answer_settles_only_rules_whose_every_place_waits_on_nothing_else()
    {
        var p1 = RowOf("p1", "r1");                                 // on Q and on a code check: not settled by Q
        var p2a = RowOf("p2a", "r2");                               // on Q ...
        var p2b = RowOf("p2b", "r2");                               // ... and its other place on the code check: not settled
        var p3 = RowOf("p3", "r3");                                 // on Q alone: settled
        var p4 = RowOf("p4", "r4");                                 // on Q, its rule failing at f4: never settled by an answer
        var f4 = RowOf("f4", "r4", Verdict.DoesNotComply);
        var q = new FixCard("field:facts.q", FixKind.Answer, "Q?", null, "facts.q", [], [p1, p2a, p3, p4]);
        var c = new FixCard("confirm:c", FixKind.Confirm, "Check the code's words", null, null, [], [p1, p2b]);
        var model = new ResultViewsModel("", "", [new FixGroup(FixKind.Answer, "Answer 1 question", null, [q], [p1, p2a, p3, p4]),
                                                  new FixGroup(FixKind.Confirm, "Confirm 1", null, [c], [p1, p2b])], []);
        var box = new TopicBox(null, 1, true, [f4, p1, p2a, p2b, p3, p4], [], 1, 3, 1);
        var asks = TopicAsks.Of(model, box, null, null);
        Assert.Single(asks.First);
        Assert.Equal((1, 3), (asks.RulesSettled, asks.RulesInTopic));
        Assert.Equal("1 answer settles 1 of 3 rules here", asks.Words);
    }

    [Fact]
    public void Other_results_asks_what_its_results_wait_on()
    {
        // review round 1 (P2): the apartment's results of no topic in review, read from the answer's JSON by hand:
        // existing_building.question (building.existing_building_work), egress.interior#1 to #3 (marks stairs, guards,
        // openings[].escape); four asks, each one rule: three shown, one under "1 more question". Five rules: the Building
        // Code's "not checked yet" line too, of no topic since Chapters 5 and 6 came in labeled before their rules (B1)
        var (_, views) = Load(CheckSetCatalog.All);
        var other = TopicView.Of(views, Fields())!.Topics.Single(t => t.Set is null);
        var open = new HashSet<string> { other.Key, ResultViewList.TopicAskMoreKey(other) };
        var entries = ResultViewList.Layout(views, [], ResultsViewKind.Topics, open, null, null, false, Fields());
        var at = entries.ToList().FindIndex(e => e is TopicEntry t && t.Key == other.Key);
        var line = Assert.IsType<TopicAskEntry>(entries[at + 1]);
        Assert.Equal("3 answers settle 3 of 5 rules here", line.Asks.Words);
        var asked = entries.Skip(at + 2).TakeWhile(e => e is QuestionEntry or FixCardEntry).ToList();
        Assert.Equal(4, asked.Count);
        Assert.Equal(["guards", "openings[].escape", "stairs"],
                     asked.OfType<FixCardEntry>().Where(c => c.Card.Kind == FixKind.Mark).Select(c => c.Card.Field!).Order());
        Assert.Equal(["egress.interior#1", "egress.interior#2", "egress.interior#3", "existing_building.question"],
                     asked.SelectMany(e => e is QuestionEntry q ? q.Question.Card.Rows : ((FixCardEntry)e).Card.Rows).Select(r => r.Id).Order());
    }

    /// <summary>Independent review of PR 4: an answer chosen in one topic and not saved is written by another topic's Save
    /// too (the check it starts begins a new draft, so it would be lost), as What to fix's one Save wrote every answer.</summary>
    [Fact]
    public void A_topics_save_also_writes_an_answer_chosen_in_another_topic()
    {
        var (_, views) = Load(CheckSetCatalog.All);
        var fields = Fields();
        var boxes = TopicView.Of(views, fields)!.On.ToList();
        List<ProjectQuestion> Asked(TopicBox b) =>
            [.. TopicAsks.Of(views, b, fields, null) is var a ? a.First.Concat(a.More).Select(x => x.Question).OfType<ProjectQuestion>() : []];
        var pair = (from a in boxes
                    from b in boxes
                    where a.Key != b.Key && Asked(a).Count > 0
                    let q = Asked(b).FirstOrDefault(x => x.Field is { } f && !Asked(a).Any(y => y.Field?.Mark.Guid == f.Mark.Guid))
                    where q is not null
                    select (A: a, Q: q)).FirstOrDefault();
        Assert.NotNull(pair.Q);                                 // the apartment has a question one topic asks and another doesn't
        var mark = pair.Q!.Field!.Mark;
        // the list drawn before the answer is chosen (round 2: the extra questions were fixed when the list was drawn, so an
        // answer chosen after, in another open topic, was still lost): Save reads the draft when it is pressed
        var draft = new SetupDraft();
        var entries = ResultViewList.Layout(views, [], ResultsViewKind.Topics, new HashSet<string> { pair.A.Key }, null, null, false, fields, draft);
        var at = entries.ToList().FindIndex(e => e is TopicEntry t && t.Key == pair.A.Key);
        var foot = entries.Skip(at + 1).TakeWhile(e => e is not TopicEntry).OfType<AnswerFootEntry>().Single();
        Assert.DoesNotContain(foot.Saving(draft), x => x.Field?.Mark.Guid == mark.Guid);     // nothing chosen yet: not written
        draft.Choose(mark, "chosen in another topic");
        Assert.Contains(foot.Saving(draft), x => x.Field?.Mark.Guid == mark.Guid);
        Assert.Equal(1, ProjectQuestions.Unsaved(foot.Saving(draft), draft));
        // since GOD-29 the pane's one Save (its foot's "Save N answers and check", and Enter on a card's foot) writes
        // every answer chosen in place, wherever it was chosen: its count and its writes read the same fields
        var everywhere = ProjectQuestions.PendingCount(fields, draft);
        Assert.Equal(1, everywhere);
        Assert.Equal(everywhere, draft.Writes(fields).Writes.Count + draft.Writes(fields).Problems.Count);
        var addin = Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin");
        var list = File.ReadAllText(Path.Combine(addin, "ResultsList.cs"));
        Assert.DoesNotContain("SaveAnswers(", list, StringComparison.Ordinal);       // no Save of a card's own
        var view = File.ReadAllText(Path.Combine(addin, "ResultsView.cs"));
        Assert.Contains("ProjectQuestions.PendingCount(AskedFields(), _answers)", view, StringComparison.Ordinal);
        Assert.Contains("var (writes, problems) = _answers.Writes(fields);", view, StringComparison.Ordinal);
        Assert.Matches(@"is AnswerFootEntry\)\s*\{\s*SaveAll\(\);", view);
    }

    [Fact]
    public void A_topics_save_carries_every_question_asked_in_it_those_folded_too()
    {
        // review round 1 (P2): an answer chosen under "N more questions", then folded, is still saved by the topic's Save
        var (_, views) = Load(CheckSetCatalog.All);
        var fields = Fields();
        var found = false;
        foreach (var box in TopicView.Of(views, fields)!.On)
        {
            var asks = TopicAsks.Of(views, box, fields, null);
            if (!asks.More.Any(a => a.Question is not null))
                continue;
            found = true;
            var entries = ResultViewList.Layout(views, [], ResultsViewKind.Topics, new HashSet<string> { box.Key }, null, null, false, fields);
            var at = entries.ToList().FindIndex(e => e is TopicEntry t && t.Key == box.Key);
            var foot = entries.Skip(at + 1).TakeWhile(e => e is not TopicEntry).OfType<AnswerFootEntry>().Single();
            var keys = asks.First.Concat(asks.More).Where(a => a.Question is not null).Select(a => a.Card.Key).Order().ToList();
            Assert.True(keys.Count > asks.First.Count(a => a.Question is not null));
            Assert.Equal(keys, foot.Questions.Select(q => q.Card.Key).Order());
        }
        Assert.True(found);
    }

    [Fact]
    public void An_ask_counts_and_opens_to_its_topics_results_only()
    {
        // review round 1 (P2): building.occupancy_groups waits on results in 13 topics; inside Escape windows it is the
        // topic's: its results in review waiting on it, read here from the answer's JSON (18 results), counted by rule
        var (node, views) = Load(CheckSetCatalog.All);
        var items = node["view"]!["items"]!.AsArray().Select(i => i!.AsObject()).ToList();
        var setOf = items.ToDictionary(i => (string)i["id"]!, i => (string?)i["check_set"]);
        var mine = items.Where(i => (string?)i["check_set"] == "escape_windows" && (string)i["status"]! == "needs_review"
                                    && i["asks"] is JsonArray a && a.Any(x => (string?)x!["field"] == "building.occupancy_groups")).ToList();
        Assert.Equal(18, mine.Count);
        var rules = mine.Select(i => (string?)i["rule"] ?? (string)i["id"]!).Distinct().Count();
        var fields = Fields();
        var box = TopicView.Of(views, fields)!.On.Single(t => t.Set!.Key == "escape_windows");
        var open = new HashSet<string> { box.Key, ResultViewList.TopicAskMoreKey(box) };
        var placed = ResultList.Place(UxAnswers.Model(UxAnswers.Parse(node)));
        QuestionEntry Ask(IReadOnlyList<ListEntry> es) => es.OfType<QuestionEntry>().Single(q => q.Key.StartsWith(ResultViewList.TopicAskKey(box), StringComparison.Ordinal)
                                                                                                && q.Question.Card.Field == "building.occupancy_groups");
        open.Add(Ask(ResultViewList.Layout(views, placed, ResultsViewKind.Topics, open, null, null, false, fields)).Key);
        var entries = ResultViewList.Layout(views, placed, ResultsViewKind.Topics, open, null, null, false, fields);
        var ask = Ask(entries);
        Assert.Equal(mine.Count, ask.Question.Affects);
        Assert.Contains(ProjectQuestions.AskedBy(rules), ResultViewList.Spoken(ask), StringComparison.Ordinal);
        var at = entries.ToList().IndexOf(ask);
        var listed = entries.Skip(at + 1).TakeWhile(e => e is ListRowEntry).Cast<ListRowEntry>().Select(r => r.Row.Row.Id).ToList();
        Assert.Equal(mine.Select(i => (string)i["id"]!).Order(), listed.Order());
        Assert.All(listed, id => Assert.Equal("escape_windows", setOf[id]));
    }

    [Fact]
    public void One_question_shown_twice_redraws_the_list_once_answered()
    {
        // review round 1 (P2): building.occupancy_groups asked in two open topics; a choice in one must show in the other
        var (_, views) = Load(CheckSetCatalog.All);
        var fields = Fields();
        var topics = TopicView.Of(views, fields)!;
        string[] two = ["escape_windows", "sprinklers"];
        var open = topics.On.Where(t => two.Contains(t.Set!.Key)).Select(t => t.Key)
                            .Concat(topics.On.Where(t => two.Contains(t.Set!.Key)).Select(ResultViewList.TopicAskMoreKey)).ToHashSet();
        var draft = new SetupDraft();
        var before = ResultViewList.Layout(views, [], ResultsViewKind.Topics, open, null, null, false, fields, draft);
        var shared = before.OfType<QuestionEntry>().Where(q => q.Question.Card.Field == "building.occupancy_groups").ToList();
        Assert.Equal(2, shared.Count);
        Assert.NotEqual(shared[0].Key, shared[1].Key);
        var f = shared[0].Question.Field!;
        Assert.Equal(FieldKind.Choice, f.Kind);
        draft.Choose(f.Mark, f.Choices[0].Value);
        var after = ResultViewList.Layout(views, [], ResultsViewKind.Topics, open, null, null, false, fields, draft);
        Assert.False(ResultViewList.QuestionsDiffer(before, after));    // the shape is the same: only the answer changed
        Assert.True(ResultViewList.Redraws(before, after, f.Mark));
        // one topic open: each question once, nothing to keep in step
        var one = new HashSet<string> { topics.On.Single(t => t.Set!.Key == "escape_windows").Key };
        var single = ResultViewList.Layout(views, [], ResultsViewKind.Topics, one, null, null, false, fields, draft);
        Assert.False(ResultViewList.Redraws(single, single, f.Mark));
    }

    [Fact]
    public void The_keyboard_stops_on_a_topics_asks_line()
    {
        // review round 1 (P3): its words are heard, as the topics view's other lines of words are
        var (_, views) = Load(CheckSetCatalog.All);
        var box = TopicView.Of(views, Fields())!.On.First(b => TopicAsks.Of(views, b, Fields(), null).First.Count > 0);
        Assert.True(ResultList.Stops(new TopicAskEntry(TopicAsks.Of(views, box, Fields(), null), ResultViewList.TopicAskKey(box))));
        var addin = Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin");
        var list = File.ReadAllText(Path.Combine(addin, "ResultsList.cs"));
        Assert.Contains("TopicsStripItem or TopicItem or TopicMoreItem or TopicNextItem or StillOpenItem or TopicAskItem or OffTopicsItem\n                or RuleLineItem => \"list.opener\"", list, StringComparison.Ordinal);
        var view = File.ReadAllText(Path.Combine(addin, "ResultsView.cs"));
        var selected = view[view.IndexOf("    private void Selected()", StringComparison.Ordinal)..];
        Assert.Contains("TopicNextItem or StillOpenItem or TopicAskItem or OffTopicsItem or RuleLineItem or IssueGroupItem or BlockerItem))", selected[..selected.IndexOf("_select(", StringComparison.Ordinal)], StringComparison.Ordinal);
    }

    [Fact]
    public void A_typed_answer_never_redraws_the_list_for_a_pick_shown_twice()
    {
        // review round 2 (P1): Occupancy and special uses and Alarms open (the occupancy group, a dropdown, asked in both),
        // Alarms' "N more" open (the stories above grade plane, a typed number): a key typed in the stories' box draws
        // nothing again (it would take the box from under the typing); choosing the occupancy group does
        var (_, views) = Load(CheckSetCatalog.All);
        var fields = Fields();
        var topics = TopicView.Of(views, fields)!;
        var occupancy = topics.On.Single(t => t.Set!.Key == "occupancy_and_special_uses");
        var alarms = topics.On.Single(t => t.Set!.Key == "alarms_and_standpipes");
        var open = new HashSet<string> { occupancy.Key, alarms.Key, ResultViewList.TopicAskMoreKey(alarms) };
        var draft = new SetupDraft();
        var before = ResultViewList.Layout(views, [], ResultsViewKind.Topics, open, null, null, false, fields, draft);
        var groups = before.OfType<QuestionEntry>().Where(q => q.Question.Card.Field == "building.occupancy_groups").ToList();
        Assert.Equal(2, groups.Count);
        var stories = before.OfType<QuestionEntry>().First(q => q.Question.Card.Field == "building.stories_above_grade_plane").Question.Field!;
        Assert.Equal(FieldKind.Number, stories.Kind);
        draft.Choose(stories.Mark, "3");
        var typed = ResultViewList.Layout(views, [], ResultsViewKind.Topics, open, null, null, false, fields, draft);
        Assert.False(ResultViewList.Redraws(before, typed, stories.Mark));
        var pick = groups[0].Question.Field!;
        draft.Choose(pick.Mark, pick.Choices[0].Value);
        var picked = ResultViewList.Layout(views, [], ResultsViewKind.Topics, open, null, null, false, fields, draft);
        Assert.True(ResultViewList.Redraws(typed, picked, pick.Mark));
    }

    [Fact]
    public void A_topic_whose_questions_are_all_folded_keeps_its_save()
    {
        // review round 2 (P3): three marks settling 2 rules each rank before a question settling 1, which is folded under
        // "1 more question": the topic's Save is there all the same, carrying it
        var (_, views) = Load(CheckSetCatalog.All);
        var fields = Fields();
        var box = TopicView.Of(views, fields)!.On.Single(t => t.Set!.Key == "escape_windows");
        var rules = box.Rows.Where(r => r.Verdict == Verdict.NeedsReview).GroupBy(r => r.RuleKey).Select(g => g.First()).Take(7).ToList();
        Assert.Equal(7, rules.Count);
        FixCard Mark(int i) => new($"mark:{i}", FixKind.Mark, $"Mark {i}", null, $"doors[].m{i}", [], [rules[2 * i], rules[2 * i + 1]]);
        var question = new FixCard("field:building.stories_above_grade_plane", FixKind.Answer, "How many stories above grade plane?", null,
                                   "building.stories_above_grade_plane", [], [rules[6]]);
        var made = views with
        {
            Fix = [new FixGroup(FixKind.Answer, "Answer 1 question", null, [question], [rules[6]]),
                   new FixGroup(FixKind.Mark, "Mark 3", null, [Mark(0), Mark(1), Mark(2)], [.. rules.Take(6)])],
        };
        var asks = TopicAsks.Of(made, box, fields, null);
        Assert.Equal(3, asks.First.Count);
        Assert.All(asks.First, a => Assert.Null(a.Question));
        Assert.Equal("field:building.stories_above_grade_plane", Assert.Single(asks.More).Card.Key);
        var entries = ResultViewList.Layout(made, [], ResultsViewKind.Topics, new HashSet<string> { box.Key }, null, null, false, fields);
        var at = entries.ToList().FindIndex(e => e is TopicEntry t && t.Key == box.Key);
        var foot = entries.Skip(at + 1).TakeWhile(e => e is not TopicEntry).OfType<AnswerFootEntry>().Single();
        Assert.Equal(["field:building.stories_above_grade_plane"], foot.Questions.Select(q => q.Card.Key));
    }
}
