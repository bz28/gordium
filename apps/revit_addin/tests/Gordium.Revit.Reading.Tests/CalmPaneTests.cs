using System.Text;
using System.Text.Json.Nodes;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The calm results pane (docs/decisions/2026-12-07_calm_pane.md): the verdict and one count line over every
/// rule, the fails always open and first, the top 3 questions, the rules to check by hand folded, Details folded. Its four
/// safety rules are pinned here, each on a small answer counted by hand and on the four-unit apartment's real answer:
/// 1. the verdict counts every rule (topics ticked or not, stacks folded or open) and always says the check-by-hand count;
/// 2. no pass word while anything is open; 3. a fail is never folded; 4. the badge says the verdict's counts.</summary>
public sealed class CalmPaneTests
{
    private static readonly DateTime At = new(2026, 12, 7, 13, 11, 0);

    private static JsonObject Catalog() => new()
    {
        ["sets"] = new JsonArray(Set("zoning", "Zoning"), Set("stairs_ramps_and_doors", "Stairs, ramps and doors"),
                                 Set("escape_windows", "Escape windows")),
        ["presets"] = new JsonArray(Preset("schematic_design", "Schematic design", "zoning"),
                                    Preset("design_development", "Design development", "stairs_ramps_and_doors", "escape_windows")),
    };

    private static JsonObject Set(string key, string name) => new() { ["key"] = key, ["name"] = name, ["covers"] = name + "." };

    private static JsonObject Preset(string key, string name, params string[] sets) =>
        new() { ["key"] = key, ["name"] = name, ["sets"] = new JsonArray(sets.Select(s => (JsonNode)s).ToArray()) };

    /// <summary>An item of <paramref name="set"/>, of rule <paramref name="rule"/> (its own id when null), asking
    /// <paramref name="ask"/> ("mark" of a building fact: a question for you; "confirm": to check by hand).</summary>
    private static JsonObject In(string? set, JsonObject item, string? ask = null, string? rule = null)
    {
        if (set is not null)
            item["check_set"] = set;
        if (rule is not null)
            item["rule"] = rule;
        if (ask == "mark")
            item["asks"] = new JsonArray(new JsonObject
            {
                ["kind"] = "mark", ["key"] = "field:building.q_" + item["id"], ["headline"] = "Say q " + item["id"], ["why"] = "w",
                ["elements"] = new JsonArray(), ["field"] = "building.q_" + item["id"],
            });
        else if (ask == "confirm")
            item["asks"] = new JsonArray(new JsonObject
            {
                ["kind"] = "confirm", ["key"] = "confirm:" + item["id"], ["headline"] = "Confirm " + item["id"], ["why"] = "w",
                ["elements"] = new JsonArray(),
            });
        return item;
    }

    private static CheckResult Answer(string state, params JsonObject[] items)
    {
        var groups = items.GroupBy(i => (string)i["status"]! switch { "does_not_comply" => "fails", "complies" or "not_applicable" => "complies", _ => "review" })
                          .Select(g => UxAnswers.Group(g.Key, [.. g.Select(i => (string)i["id"]!)])).ToArray();
        return UxAnswers.Parse(new JsonObject
        {
            ["view"] = new JsonObject
            {
                ["items"] = new JsonArray(items.Select(i => (JsonNode)i).ToArray()), ["summary"] = "s", ["state"] = state,
                ["groups"] = new JsonArray(groups.Select(g => (JsonNode)g).ToArray()), ["check_sets"] = Catalog(),
            },
            ["report_error"] = null,
        });
    }

    private static ResultModel Model(CheckResult r, CheckSetChoice choice) => UxAnswers.Model(r) with { Views = ResultViews.Build(r, choice) };

    private static CheckSetChoice DesignDevelopment => CheckSetChoice.All.Pick("design_development");

    private static IEnumerable<CheckSetChoice> Choices(CheckResult r)
    {
        var cat = CheckSetCatalog.Of(r.Raw)!;
        yield return CheckSetChoice.All;
        foreach (var p in cat.Presets)
            yield return CheckSetChoice.All.Pick(p.Key);
        foreach (var s in cat.Sets)
            yield return CheckSetChoice.All.Toggle(s.Key, false, cat);
    }

    private static IReadOnlyList<ListEntry> Layout(ResultModel m, IReadOnlySet<string>? open = null) =>
        CalmPane.Layout(m.Views!, ResultList.Place(m), open ?? new HashSet<string>(), null, null, m.Stale is not null)!;

    /// <summary>Every key the calm list can open: both stacks, every topic, every rule line and ask.</summary>
    private static IReadOnlySet<string> AllOpen(ResultModel m)
    {
        var open = new HashSet<string> { CalmPane.ByHandKey, CalmPane.DetailsKey };
        for (var i = 0; i < 3; i++)
            foreach (var e in Layout(m, open))
                if (ResultViewList.KeyToggles(e, "Right") is { } k)
                    open.Add(k);
        return open;
    }

    // a fail in zoning (turned off in design development) beside a question and many rules to check by hand
    private static CheckResult Mixed(int byHand = 40) => Answer("does_not_comply",
    [
        In("zoning", UxAnswers.Item("z1", "does_not_comply")),
        In("zoning", UxAnswers.Item("z2", "complies")),
        In("stairs_ramps_and_doors", UxAnswers.Item("s1", "needs_review"), "mark"),
        In("stairs_ramps_and_doors", UxAnswers.Item("s2", "complies")),
        .. Enumerable.Range(0, byHand).Select(i => In(i % 2 == 0 ? "escape_windows" : "zoning", UxAnswers.Item("h" + i, "needs_review"), "confirm")),
    ]);

    // ---- safety rule 1 and 3: a fail in a topic turned off, beside many rules to check by hand -----------------------

    [Fact]
    public void A_fail_in_a_topic_turned_off_is_the_verdict_and_listed_first_open_under_every_phase_and_tick()
    {
        var r = Mixed();
        foreach (var choice in Choices(r))
        {
            var m = Model(r, choice);
            var v = CalmPane.Verdict(m, At);
            Assert.Equal(CalmPane.DoesNotComply, v.Title);
            Assert.Equal(PanelStatus.Fails, v.Status);
            // over every rule, whatever the ticks: 1 fail, 1 waits on you, 40 to check by hand (20 of them in zoning)
            Assert.Equal("1 fail · 1 rule waits on you · 40 to check by hand", v.Line);
            var entries = Layout(m);
            // the first entry is the fails' head and the fail's line, never folded, whatever is open
            Assert.Equal(new FailsHeadEntry(1, false), entries[0]);
            var line = Assert.IsType<FailLineEntry>(entries[1]);
            Assert.Equal("z1", Assert.Single(line.Rows).Id);
            Assert.Equal(PanelStatus.Fails, line.Status);
            // the fail before the questions, the stack to check by hand and Details
            var order = entries.Select(e => e.GetType()).ToList();
            Assert.True(order.IndexOf(typeof(FailLineEntry)) < order.IndexOf(typeof(QuestionsHeadEntry)));
            Assert.True(order.IndexOf(typeof(QuestionsHeadEntry)) < order.IndexOf(typeof(ByHandEntry)));
            Assert.True(order.IndexOf(typeof(ByHandEntry)) < order.IndexOf(typeof(DetailsEntry)));
            Assert.Equal(new ByHandEntry(CalmPane.ByHandKey, 40, false), entries.OfType<ByHandEntry>().Single());
            // opening everything never moves it nor folds it, and lists it once
            var all = Layout(m, AllOpen(m));
            Assert.IsType<FailLineEntry>(all[1]);
            Assert.DoesNotContain(all, e => e is PinnedFailsEntry);
        }
    }

    [Fact]
    public void The_count_line_always_says_the_rules_to_check_by_hand_and_counts_each_rule_once()
    {
        // 3 places of one rule to check by hand, 2 of one failing rule: each rule once
        var r = Answer("does_not_comply",
            In("zoning", UxAnswers.Item("f1", "does_not_comply"), rule: "F"),
            In("escape_windows", UxAnswers.Item("f2", "does_not_comply"), rule: "F"),
            In("escape_windows", UxAnswers.Item("q1", "needs_review"), "mark"),
            In("zoning", UxAnswers.Item("h1", "needs_review"), "confirm", rule: "H"),
            In("zoning", UxAnswers.Item("h2", "needs_review"), "confirm", rule: "H"),
            In("escape_windows", UxAnswers.Item("h3", "needs_review"), "confirm", rule: "H"),
            In("escape_windows", UxAnswers.Item("n1", "not_checked")));
        var m = Model(r, DesignDevelopment);
        Assert.Equal("1 fail · 1 rule waits on you · 1 to check by hand · 1 not checked yet", CalmPane.Verdict(m, At).Line);
        Assert.Equal(2, m.Views!.Work.FailPlaces);
        var line = Layout(m).OfType<FailLineEntry>().Single();
        Assert.Equal(["f1", "f2"], line.Rows.Select(x => x.Id).Order(StringComparer.Ordinal));
    }

    // ---- safety rule 2: no pass word while anything is open ------------------------------------------------------------

    private static void NoPassWord(string? words, string where)
    {
        if (words is null)
            return;
        foreach (var w in CalmPane.PassWords)
            Assert.False(words.Contains(w, StringComparison.Ordinal), $"\"{w}\" said in {where}: {words}");
    }

    /// <summary>Every design-level sentence of the calm pane: the verdict, the stacks' heads, the Details sentence and
    /// counts, the topics' strip, their badges and what is still open (a rule's own row may say it complies: that is
    /// the rule's verdict, never the design's).</summary>
    private static void NoPassWordAnywhere(ResultModel m)
    {
        var v = CalmPane.Verdict(m, At);
        Assert.NotEqual(CalmPane.ComplyTitle, v.Title);
        NoPassWord(v.Title, "the verdict");
        NoPassWord(v.Line, "the count line");
        NoPassWord(CalmPane.DetailsSentence(m, null, null, At), "Details' sentence");
        NoPassWord(CalmPane.DetailsCounts(m, PaneWords.SummaryLine(m), At), "Details' counts");
        foreach (var e in Layout(m, AllOpen(m)))
            switch (e)
            {
                case FailsHeadEntry or QuestionsHeadEntry or MoreByTopicEntry or ByHandEntry or DetailsEntry or TopicsStripEntry or TopicEntry:
                    NoPassWord(ResultViewList.Spoken(e), e.GetType().Name);
                    break;
                case StillOpenEntry s:
                    NoPassWord(s.Words, "Still open");
                    break;
            }
    }

    [Fact]
    public void Only_rules_to_check_by_hand_left_is_needs_review_with_no_pass_word_anywhere()
    {
        // (the checker says needs review: an answer saying it complies over a result in review is refused, WorkerProtocol)
        var r = Answer("needs_review",
            In("zoning", UxAnswers.Item("c1", "complies")),
            In("stairs_ramps_and_doors", UxAnswers.Item("c2", "complies")),
            In("escape_windows", UxAnswers.Item("c3", "complies")),
            In("escape_windows", UxAnswers.Item("h1", "needs_review"), "confirm"),
            In("zoning", UxAnswers.Item("h2", "needs_review"), "confirm"));
        foreach (var choice in Choices(r))
        {
            var m = Model(r, choice);
            var v = CalmPane.Verdict(m, At);
            Assert.Equal(CalmPane.NeedsReview, v.Title);
            Assert.Equal("2 rules to check by hand", v.Line);
            Assert.DoesNotContain(Layout(m), e => e is FailsHeadEntry or QuestionsHeadEntry);
            NoPassWordAnywhere(m);
        }
    }

    [Fact]
    public void A_fail_beside_many_rules_to_check_by_hand_never_says_a_pass_word()
    {
        var r = Mixed(200);
        foreach (var choice in Choices(r))
            NoPassWordAnywhere(Model(r, choice));
    }

    [Fact]
    public void Complies_only_when_nothing_is_open_every_topic_is_on_and_a_rule_complies()
    {
        var whole = Answer("complies",
            In("zoning", UxAnswers.Item("c1", "complies")),
            In("stairs_ramps_and_doors", UxAnswers.Item("c2", "complies")),
            In("escape_windows", UxAnswers.Item("a1", "not_applicable")));
        var all = CalmPane.Verdict(Model(whole, CheckSetChoice.All), At);
        Assert.Equal(CalmPane.ComplyTitle, all.Title);
        Assert.Equal(PanelStatus.Complies, all.Status);
        Assert.EndsWith(CalmPane.ComplyCaveat, all.Line, StringComparison.Ordinal);       // review round 1: the caveat with it
        // a topic off: never complies (what isn't shown isn't said to pass)
        var off = CalmPane.Verdict(Model(whole, DesignDevelopment), At);
        Assert.Equal(CalmPane.NeedsReview, off.Title);
        Assert.Contains("turned off", off.Line, StringComparison.Ordinal);
        // review round 2 (safety rule 4): the badge says what the verdict says, never Complies with a topic off
        Assert.Equal(BadgeKind.Complies, RibbonBadge.Of(Model(whole, CheckSetChoice.All), At).Kind);
        Assert.Equal(BadgeKind.Unclear, RibbonBadge.Of(Model(whole, DesignDevelopment), At).Kind);
        // the checker not saying the design complies
        var checker = Answer("needs_review", In("zoning", UxAnswers.Item("c1", "complies")));
        Assert.Equal(CalmPane.NeedsReview, CalmPane.Verdict(Model(checker, CheckSetChoice.All), At).Title);
        // nothing complying (only met as stated or doesn't apply): never complies (review of the plan, P0); an answer with
        // no rows at all is refused before it is shown (WorkerProtocol), and with no views the verdict is the headline's
        Assert.Equal(CalmPane.NeedsReview, CalmPane.Verdict(UxAnswers.Model(Answer("complies", In("zoning", UxAnswers.Item("c1", "complies")))) with { Views = null }, At).Title);
        // the worker refuses such an answer before the pane sees it; the pane's own guard holds if one ever got through
        Assert.Throws<WorkerProtocolException>(() => Answer("complies", In("zoning", UxAnswers.Item("a1", "not_applicable")),
                                                            In("escape_windows", UxAnswers.Item("a2", "not_applicable"))));
        var aside = Answer("needs_review", In("zoning", UxAnswers.Item("a1", "not_applicable")), In("escape_windows", UxAnswers.Item("a2", "not_applicable")));
        var asideModel = Model(aside, CheckSetChoice.All) with { State = Gordium.Worker.Verdict.Complies };
        Assert.Equal(CalmPane.NeedsReview, CalmPane.Verdict(asideModel, At).Title);
        Assert.Equal(CalmPane.NotWhole, CalmPane.Verdict(asideModel, At).Line);
        // a rule not checked yet, or a law that didn't run, is open
        var notChecked = Answer("needs_review", In("zoning", UxAnswers.Item("c1", "complies")), In("zoning", UxAnswers.Item("n1", "not_checked")));
        Assert.Equal("1 rule not checked yet", CalmPane.Verdict(Model(notChecked, CheckSetChoice.All), At).Line);
        var waiting = UxAnswers.Item("egress.waiting", "needs_review");
        waiting["law_key"] = "egress";
        var down = Answer("needs_review", In("zoning", UxAnswers.Item("c1", "complies")), waiting);

        var downV = CalmPane.Verdict(Model(down, CheckSetChoice.All), At);
        Assert.Equal(CalmPane.NeedsReview, downV.Title);
        Assert.Equal("1 law didn't run", downV.Line);
    }

    // ---- stale -----------------------------------------------------------------------------------------------------

    [Fact]
    public void A_stale_check_never_complies_and_its_fails_stay_first_and_open()
    {
        var whole = Answer("complies", In("zoning", UxAnswers.Item("c1", "complies")));
        var stale = ResultRows.Stale(Model(whole, CheckSetChoice.All), At);
        var v = CalmPane.Verdict(stale, At);
        Assert.StartsWith(CalmPane.NeedsReview, v.Title, StringComparison.Ordinal);
        Assert.Contains("13:11", v.Title, StringComparison.Ordinal);
        Assert.Equal(PanelStatus.Stale, v.Status);
        NoPassWordAnywhere(stale);
        var failing = ResultRows.Stale(Model(Mixed(), DesignDevelopment), At);
        var fv = CalmPane.Verdict(failing, At);
        Assert.StartsWith(CalmPane.DoesNotComply, fv.Title, StringComparison.Ordinal);
        Assert.Contains("40 to check by hand", fv.Line, StringComparison.Ordinal);
        // the last check's counts, said so (review round 1: never read as current under the stamped title)
        Assert.StartsWith("Before the model changed: 1 fail", fv.Line, StringComparison.Ordinal);
        var entries = Layout(failing);
        Assert.Equal(new FailsHeadEntry(1, true), entries[0]);
        Assert.IsType<FailLineEntry>(entries[1]);
    }

    // ---- the stacks --------------------------------------------------------------------------------------------------

    [Fact]
    public void The_top_questions_come_from_every_topic_ranked_by_the_rules_each_holds()
    {
        // q_big holds 3 rules (in zoning, turned off in design development), q_mid 2, the rest 1 each
        JsonObject Asking(string set, string id, string field, string rule)
        {
            var i = In(set, UxAnswers.Item(id, "needs_review"), rule: rule);
            i["asks"] = new JsonArray(new JsonObject
            {
                ["kind"] = "mark", ["key"] = "field:" + field, ["headline"] = "Say " + field, ["why"] = "w", ["elements"] = new JsonArray(), ["field"] = field,
            });
            return i;
        }
        var r = Answer("needs_review",
            Asking("escape_windows", "a", "building.one", "A"),
            Asking("zoning", "b1", "building.big", "B1"), Asking("zoning", "b2", "building.big", "B2"), Asking("zoning", "b3", "building.big", "B3"),
            Asking("stairs_ramps_and_doors", "m1", "building.mid", "M1"), Asking("escape_windows", "m2", "building.mid", "M2"),
            Asking("stairs_ramps_and_doors", "c", "building.two", "C"));
        var m = Model(r, DesignDevelopment);
        var asks = CalmPane.Asks(m.Views!, null, null);
        Assert.Equal(4, asks.Count);
        Assert.Equal([3, 2, 1, 1], asks.Select(a => a.Rules));
        var entries = Layout(m);
        var head = entries.OfType<QuestionsHeadEntry>().Single();
        Assert.Equal((3, 4), (head.Shown, head.All));
        Assert.Equal(3, entries.SkipWhile(e => e is not QuestionsHeadEntry).Skip(1).TakeWhile(e => e is FixCardEntry or QuestionEntry).Count());
        Assert.Equal(1, entries.OfType<MoreByTopicEntry>().Single().More);
        // the top ask's key is the calm pane's own, never the same key as the same ask inside its topic
        Assert.All(entries.OfType<FixCardEntry>(), c => Assert.StartsWith("you|", c.Key, StringComparison.Ordinal));
        // review round 1: the rest counted as Details lists them: a mark of a topic turned off (zoning, in design
        // development) isn't asked there, so it isn't promised
        var withMark = Answer("needs_review",
            Asking("escape_windows", "a", "building.one", "A"), Asking("escape_windows", "a2", "building.one", "A2"),
            Asking("escape_windows", "a3", "building.one", "A3"), Asking("stairs_ramps_and_doors", "b", "building.two", "B"),
            Asking("stairs_ramps_and_doors", "b2", "building.two", "B2"), Asking("escape_windows", "c", "building.three", "C"),
            Asking("zoning", "z", "door_hardware", "Z"));
        var markOff = Model(withMark, DesignDevelopment);
        Assert.Equal(4, CalmPane.Asks(markOff.Views!, null, null).Count);
        Assert.DoesNotContain(Layout(markOff), e => e is MoreByTopicEntry);
        // "More questions, by topic" opens Details

        Assert.Equal(CalmPane.DetailsKey, ResultViewList.KeyToggles(entries.OfType<MoreByTopicEntry>().Single(), "Enter"));
    }

    [Fact]
    public void The_stacks_fold_and_open_and_a_result_opens_where_it_is_listed()
    {
        var r = Mixed(4);
        var m = Model(r, DesignDevelopment);
        var folded = Layout(m);
        Assert.Equal(new DetailsEntry(CalmPane.DetailsKey, false), folded[^1]);
        Assert.DoesNotContain(folded, e => e is TopicEntry or DetailsTopEntry);
        // the stack to check by hand, opened: by topic, each rule (a topic turned off too: zoning's h1, h3)
        var hand = Layout(m, new HashSet<string> { CalmPane.ByHandKey });
        var rows = hand.OfType<ListRowEntry>().Select(e => e.Row.Row.Id).ToList();
        Assert.Equal(["h0", "h1", "h2", "h3"], rows.Order(StringComparer.Ordinal));
        Assert.Contains(hand, e => e is ListSubheading s && s.Title.StartsWith("Zoning", StringComparison.Ordinal));
        // Details opened: its top, then the topics (the fails not pinned again)
        var details = Layout(m, new HashSet<string> { CalmPane.DetailsKey });
        Assert.Contains(details, e => e is DetailsTopEntry);
        Assert.Contains(details, e => e is TopicEntry);
        Assert.DoesNotContain(details, e => e is PinnedFailsEntry);
        // the way to a result: a fail, its line in the fails stack (never inside Details)
        Assert.Equal([ResultViewList.RuleLineKey(ResultViewList.PinnedScope, "z1")], CalmPane.PathTo(m.Views!, "z1"));
        // one to check by hand in a topic turned off (zoning): the stack to check by hand
        Assert.Equal(CalmPane.ByHandKey, CalmPane.PathTo(m.Views!, "h1")[0]);
        // one its topic lists: Details first
        Assert.Equal(CalmPane.DetailsKey, CalmPane.PathTo(m.Views!, "s1")[0]);
    }

    [Fact]
    public void Topics_under_Details_say_what_is_left_never_a_pass_word()
    {
        var r = Mixed(4);
        var v = TopicView.Of(ResultViews.Build(r, CheckSetChoice.All))!;
        // every part of what is left, never only the first (review round 1: "1 to answer" over 200 rules in review)
        Assert.Equal("1 rule fails · 2 in review", v.Topics.Single(t => t.Set?.Key == "zoning").Left(false));
        Assert.Equal("1 to answer · 1 in review", v.Topics.Single(t => t.Set?.Key == "stairs_ramps_and_doors").Left(false));
        Assert.Equal("2 in review", v.Topics.Single(t => t.Set?.Key == "escape_windows").Left(false));
        var clear = TopicView.Of(ResultViews.Build(Answer("complies", In("zoning", UxAnswers.Item("c1", "complies"))), CheckSetChoice.All))!;
        Assert.Equal(TopicBox.NothingOpen, clear.Topics.Single(t => t.Set?.Key == "zoning").Left(false));
    }

    [Fact]
    public void The_checkers_does_not_comply_is_never_softened()
    {
        // review round 1: the checker says it fails though no result the pane lists does: still "Does not comply"
        var r = Answer("does_not_comply", In("zoning", UxAnswers.Item("c1", "complies")));
        var v = CalmPane.Verdict(Model(r, CheckSetChoice.All), At);
        Assert.Equal((CalmPane.DoesNotComply, CalmPane.CheckerFails, PanelStatus.Fails), (v.Title, v.Line, v.Status));
    }

    [Fact]
    public void The_badge_counts_what_the_verdict_counts_even_where_the_workers_groups_say_otherwise()
    {
        // review round 1 (safety rule 4, pinned so reverting the badge to its placed rows fails): a result in review the
        // worker grouped with what complies is counted in review by the verdict and by the badge alike
        var items = new[] { In("zoning", UxAnswers.Item("c1", "complies")), In("zoning", UxAnswers.Item("h1", "needs_review"), "confirm") };
        var r = UxAnswers.Parse(new JsonObject
        {
            ["view"] = new JsonObject
            {
                ["items"] = new JsonArray(items.Select(i => (JsonNode)i).ToArray()), ["summary"] = "s", ["state"] = "needs_review",
                ["groups"] = new JsonArray(UxAnswers.Group("complies", ["c1", "h1"])), ["check_sets"] = Catalog(),
            },
            ["report_error"] = null,
        });
        var m = Model(r, CheckSetChoice.All);
        Assert.Equal(1, m.Views!.Work.Review);
        var badge = RibbonBadge.Of(m, At);
        Assert.Equal((0, 1), (badge.Fails, badge.Review));
        Assert.Equal("1 rule to check by hand", CalmPane.Verdict(m, At).Line);
    }

    /// <summary>The client-model eval of 2026-12-07: with Zoning off, zoning's own "not checked yet" lines stood under a
    /// visible "Other results". The checker now puts a place's lines of what it doesn't check yet in the place's topic
    /// (ui_data._check_set, pinned in test_ui_data.py), so with Zoning off they are under Details with Zoning, counted in the
    /// verdict all the same; a fail of Zoning's stays first, in the fails stack.</summary>
    [Fact]
    public void The_folds_at_the_lists_foot_are_never_called_details_beside_the_calm_details()
    {
        // live eval on the four-unit apartment (2026-12-07): "Details: phase, topics, counts, facts" and a second fold
        // called "Details" at the list's foot, two folds the architect couldn't tell apart
        Assert.False(DetailsEntry.HowCheckedWords.StartsWith("Details", StringComparison.Ordinal));
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsView.cs"), Encoding.UTF8);
        Assert.DoesNotContain("new FoldItem(this, \"Details\"", view);
        Assert.Contains("new FoldItem(this, DetailsEntry.HowCheckedWords", view);
    }

    [Fact]
    public void A_topic_turned_offs_not_checked_lines_are_under_details_never_other_results()
    {
        var r = Answer("does_not_comply",
            In("zoning", UxAnswers.Item("gap.height_exceptions", "not_checked")), In("zoning", UxAnswers.Item("release.overlays", "not_checked")),
            In("zoning", UxAnswers.Item("f1", "does_not_comply")),
            In("stairs_ramps_and_doors", UxAnswers.Item("c1", "complies")), In("escape_windows", UxAnswers.Item("c2", "complies")));
        var m = Model(r, DesignDevelopment);
        var topics = TopicView.Of(m.Views!)!;
        // no "Other results" box: every line has its topic, Zoning's in Zoning (off)
        Assert.DoesNotContain(topics.Topics, t => t.Set is null);
        var zoning = Assert.Single(topics.Topics, t => t.Set?.Key == "zoning");
        Assert.False(zoning.On);
        Assert.DoesNotContain(zoning.Rows, row => row.Verdict == Gordium.Worker.Verdict.NotChecked);    // off: only its fails listed
        // counted in the verdict all the same (safety rule 1), and the fail first (safety rule 3)
        Assert.Equal(2, m.Views!.Work.NotChecked.Count);
        var v = CalmPane.Verdict(m, At);
        Assert.Equal((CalmPane.DoesNotComply, "1 fail · 2 rules not checked yet"), (v.Title, v.Line));
        var layout = Layout(m);
        Assert.IsType<FailsHeadEntry>(layout[0]);
        Assert.Contains(layout, e => e is FailLineEntry);
    }

    [Fact]
    public void A_laws_waiting_line_with_the_workers_dash_for_a_rule_is_a_law_that_didnt_run()
    {
        // review round 3 of the calm exports: the worker's "—" is no rule, as the row's rule key and the workbook read it
        var waiting = UxAnswers.Item("egress.waiting", "not_checked");
        waiting["law_key"] = "egress";
        waiting["rule"] = "—";
        var r = Answer("needs_review", In(null, waiting), In("zoning", UxAnswers.Item("c1", "complies")));
        var m = Model(r, CheckSetChoice.All);
        Assert.Single(m.Views!.Work.LawsDown);
        Assert.Equal("1 law didn't run", CalmPane.Verdict(m, At).Line);
    }

    [Fact]
    public void An_older_checker_with_no_asks_says_need_review_never_wait_on_you()
    {
        var r = Answer("needs_review", In("zoning", UxAnswers.Item("x1", "needs_review")), In("zoning", UxAnswers.Item("x2", "needs_review")));
        Assert.Equal("2 rules need review", CalmPane.Verdict(Model(r, CheckSetChoice.All), At).Line);
    }

    // ---- safety rule 4 and the real answer ---------------------------------------------------------------------------

    private static readonly string Apartment = Path.Combine(UxAnswers.Here, "answers", "four_unit_apartment_check_answer.json");

    [Fact]
    public void On_the_apartment_the_verdict_counts_every_rule_as_the_badge_and_the_answer_do()
    {
        var node = JsonNode.Parse(File.ReadAllText(Apartment, Encoding.UTF8))!["result"]!.AsObject();
        var r = UxAnswers.Parse(node);
        // counted independently from the answer's own items: each rule (its rule, else its id) at its worst verdict
        var items = node["view"]!["items"]!.AsArray().Select(i => i!.AsObject()).ToList();
        static int Rank(string s) => s switch { "does_not_comply" => 0, "needs_review" or "not_checked" => 1, _ => 2 };
        var worst = items.GroupBy(i => (string?)i["rule"] ?? (string)i["id"]!).ToDictionary(g => g.Key, g => g.Min(i => Rank((string)i["status"]!)));
        var fails = worst.Count(w => w.Value == 0);
        var open = worst.Count(w => w.Value == 1);
        var cat = CheckSetCatalog.Of(r.Raw)!;
        foreach (var choice in new[] { CheckSetChoice.All }.Concat(cat.Presets.Select(p => CheckSetChoice.All.Pick(p.Key))))
        {
            var m = Model(r, choice);
            var work = m.Views!.Work;
            Assert.Equal(fails, work.Fails.Count);
            Assert.Equal(open, work.Review);
            var badge = RibbonBadge.Of(m, At);
            Assert.Equal(fails, badge.Fails);
            Assert.Equal(open, badge.Review);
            // the verdict's line says every open part, the check-by-hand count among them
            var v = CalmPane.Verdict(m, At);
            Assert.Equal(fails > 0 ? CalmPane.DoesNotComply : CalmPane.NeedsReview, v.Title);
            if (work.ByHand.Count > 0)
                Assert.Contains($"{work.ByHand.Count} to check by hand", v.Line, StringComparison.Ordinal);
            NoPassWordAnywhere(m);
        }
        // the badge counts the same without the views' choice (the ribbon's model)
        var plain = RibbonBadge.Of(UxAnswers.Model(r), At);
        Assert.Equal((fails, open), (plain.Fails, plain.Review));
    }
}
