using System.Text.Json.Nodes;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>One default view (Ben's decision 4 of 2026-12-06): Topics, with the fails from every topic pinned first and the
/// topics in the architect's order after them; the topics turned off folded into one line that says what isn't reviewed
/// there, never a verdict; By code for permit reviewers, and Search. Chapters and What to fix are retired where topics
/// exist. Counted by hand on a small answer.</summary>
public sealed class OneViewTests
{
    private static JsonObject Catalog() => new()
    {
        ["sets"] = new JsonArray(Set("zoning", "Zoning"), Set("stairs_ramps_and_doors", "Stairs, ramps and doors"),
                                 Set("escape_windows", "Escape windows"), Set("interior_finishes", "Interior finishes")),
        ["presets"] = new JsonArray(Preset("schematic_design", "Schematic design", "zoning"),
                                    Preset("design_development", "Design development", "stairs_ramps_and_doors", "escape_windows"),
                                    Preset("construction_documents", "Construction documents", "interior_finishes")),
    };

    private static JsonObject Set(string key, string name) => new() { ["key"] = key, ["name"] = name, ["covers"] = name + "." };

    private static JsonObject Preset(string key, string name, params string[] sets) =>
        new() { ["key"] = key, ["name"] = name, ["sets"] = new JsonArray(sets.Select(s => (JsonNode)s).ToArray()) };

    private static JsonObject Of(string id, string status, string rule, string set)
    {
        var item = UxAnswers.Item(id, status);
        item["rule"] = rule;
        item["check_set"] = set;
        return item;
    }

    /// <summary>By hand: stairs' riser fails at d1 and d2, its width needs review at w1; escape windows' sill complies at s1;
    /// zoning's yard fails at y1 and its height needs review at h1 (zoning off in design development); finishes' wall needs
    /// review at f1 and f2, and its paint isn't checked yet at n1 (finishes off).</summary>
    private static CheckResult Answer()
    {
        JsonObject[] items =
        [
            Of("d1", "does_not_comply", "riser", "stairs_ramps_and_doors"), Of("d2", "does_not_comply", "riser", "stairs_ramps_and_doors"),
            Of("w1", "needs_review", "width", "stairs_ramps_and_doors"), Of("s1", "complies", "sill", "escape_windows"),
            Of("y1", "does_not_comply", "yard", "zoning"), Of("h1", "needs_review", "height", "zoning"),
            Of("f1", "needs_review", "wall", "interior_finishes"), Of("f2", "needs_review", "wall", "interior_finishes"),
            Of("n1", "not_checked", "paint", "interior_finishes"),
        ];
        var groups = items.GroupBy(i => (string)i["status"]! switch { "does_not_comply" => "fails", "complies" => "complies", _ => "review" })
                          .Select(g => UxAnswers.Group(g.Key, [.. g.Select(i => (string)i["id"]!)])).ToArray();
        return UxAnswers.Parse(new JsonObject
        {
            ["view"] = new JsonObject
            {
                ["items"] = new JsonArray(items.Select(i => (JsonNode)i).ToArray()), ["summary"] = "s", ["state"] = "does_not_comply",
                ["groups"] = new JsonArray(groups.Select(g => (JsonNode)g).ToArray()), ["check_sets"] = Catalog(),
            },
            ["report_error"] = null,
        });
    }

    [Fact]
    public void Topics_is_the_one_default_view_with_by_code_and_search()
    {
        // GOD-7 (Ben, 2026-12-07): the calm list alone, by code book (its books are By code's tree)
        Assert.Equal([ResultsViewKind.Topics], ResultViewList.SwitchFor(hasSets: true));
        // an older worker sends no topics: What to fix and By code, as before
        Assert.Equal([ResultsViewKind.WhatToFix, ResultsViewKind.ByCode], ResultViewList.SwitchFor(hasSets: false));
        // a view remembered from before opens on what is offered
        Assert.Equal(ResultsViewKind.Topics, ResultViewList.Shown(ResultsViewKind.Chapters, hasSets: true));
        Assert.Equal(ResultsViewKind.Topics, ResultViewList.Shown(ResultsViewKind.WhatToFix, hasSets: true));
        Assert.Equal(ResultsViewKind.Topics, ResultViewList.Shown(ResultsViewKind.ByCode, hasSets: true));
        Assert.Equal(ResultsViewKind.WhatToFix, ResultViewList.Shown(ResultsViewKind.Topics, hasSets: false));
        Assert.Equal(ResultsViewKind.Topics, new ViewChoices(null).Of("a project never shown"));
        // the headline points where the questions are
        Assert.Equal("Nothing fails yet. 2 rules can't be decided until the questions inside each topic are answered.",
                     ResultViews.InView("Nothing fails yet. 2 rules can't be decided until the questions below are answered.", ResultsViewKind.Topics, hasSets: true));
    }

    [Fact]
    public void Every_fail_is_pinned_first_then_the_topics_and_the_topics_off_fold_into_one_line()
    {
        var m = ResultViews.Build(Answer(), CheckSetChoice.All.Pick("design_development"));
        var entries = ResultViewList.Layout(m, ResultList.Place(UxAnswers.Model(Answer())), ResultsViewKind.Topics, new HashSet<string>(), null, null, false);
        Assert.IsType<TopicsStripEntry>(entries[0]);
        // the fails of every topic, on (riser, 2 places) and off (yard), first: 2 rules, 3 places
        var pinned = Assert.IsType<PinnedFailsEntry>(entries[1]);
        Assert.Equal("Fails, every topic · 2 rules (3 places)", pinned.Words);
        // one line per rule (decision 5): the riser's two places one line, the yard's one place its row
        var riser = Assert.IsType<RuleLineEntry>(entries[2]);
        Assert.Equal(("riser", "2 places"), (riser.Rule, riser.PlacesWords));
        Assert.Equal("y1", Assert.IsType<ListRowEntry>(entries[3]).Row.Row.Id);
        // then the topics on, in order; the topics off folded into one line, saying what isn't reviewed, never a verdict
        Assert.Equal(["topic:stairs_ramps_and_doors", "topic:escape_windows"], entries.OfType<TopicEntry>().Select(t => t.Key));
        var off = Assert.Single(entries.OfType<OffTopicsEntry>());
        Assert.Equal("2 topics not shown", off.Words);
        // review round 1 of PR 5: height and wall in review (2 rules), paint not checked yet said apart (never "need
        // review"), and yard's fail said as listed above (it is, pinned), never "not reviewed here"
        Assert.Equal("Not reviewed here: 2 rules need review, 1 not checked yet · 1 rule fails, listed above", off.Sub);
        Assert.Equal("Not reviewed here: 3 rules need review", (off with { FailRules = 0, ReviewRules = 3, NotCheckedRules = 0 }).Sub);
        // independent review of PR 5: stale, only the fails, as a stale badge says them; the old check's review counts are
        // never said as if current
        Assert.False(off.Stale);
        var stale = Assert.Single(ResultViewList.Layout(m, ResultList.Place(UxAnswers.Model(Answer())), ResultsViewKind.Topics, new HashSet<string>(),
                                                        null, null, true).OfType<OffTopicsEntry>());
        Assert.True(stale.Stale);
        Assert.Equal("1 rule fails, listed above · " + PaneWords.StaleTopic, stale.Sub);
        Assert.Equal(PaneWords.StaleTopic, (stale with { FailRules = 0 }).Sub);
        // review round 2 of PR 5: a zero is never said, as the badges leave theirs out; with nothing open, what isn't
        // shown, else what they wait on, else "No results", never a verdict (counted by hand)
        var none = off with { FailRules = 0, ReviewRules = 0, NotCheckedRules = 0, NotShownRules = 0, WaitsOn = [] };
        Assert.Equal("Not reviewed here: 12 rules not checked yet", (none with { NotCheckedRules = 12 }).Sub);
        Assert.Equal("Not reviewed here: 1 rule not checked yet", (none with { NotCheckedRules = 1 }).Sub);
        Assert.Equal("1 rule fails, listed above", (none with { FailRules = 1 }).Sub);
        Assert.Equal("5 rules not shown · 2 rules fail, listed above", (none with { FailRules = 2, NotShownRules = 5 }).Sub);
        Assert.Equal("Not reviewed here: 1 rule needs review", (none with { ReviewRules = 1, NotShownRules = 5 }).Sub);
        Assert.Equal(TopicBox.WaitsWords, (none with { WaitsOn = [TopicBox.WaitsWords] }).Sub);
        // each in its badge's words (review round 3): a law that didn't run is never said to wait on Project work
        Assert.Equal(CheckFirst.LawDidntRun, (none with { WaitsOn = [CheckFirst.LawDidntRun] }).Sub);
        Assert.Equal("No results", none.Sub);
        Assert.DoesNotContain(" 0 ", " " + (none with { FailRules = 1, NotCheckedRules = 3 }).Sub + " ", StringComparison.Ordinal);
        // the fixture's topics off hold no settled result (zoning and finishes): nothing is said "not shown"
        Assert.Equal(0, off.NotShownRules);
        Assert.DoesNotContain("comply", off.Sub, StringComparison.Ordinal);
        Assert.DoesNotContain("Nothing fails", off.Sub, StringComparison.Ordinal);
        // review round 1 of PR 5: the keyboard reaches the fold (Down from the last topic on, Up from the line after it)
        // and opens it as a click does
        var list = entries.ToList();
        var offAt = list.IndexOf(off);
        Assert.True(ResultList.Stops(off));
        Assert.Equal(offAt, ResultList.Next(entries, list.FindLastIndex(e => e is TopicEntry), 1));
        Assert.Equal(offAt, ResultList.Next(entries, offAt + 1, -1));
        Assert.Equal(ResultViewList.OffTopicsKey, ResultViewList.KeyToggles(off, "Enter"));
        // review round 2 of PR 5: and the pane lets it: the line is kept as the selection (not cleared as a heading is)
        // and the list takes keys on it (Enter, Up, Down), as on every other line of the topics view
        var pane = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsView.cs"));
        var selected = pane[pane.IndexOf("    private void Selected()", StringComparison.Ordinal)..];
        Assert.Contains("OffTopicsItem", selected[..selected.IndexOf("_selectedId = ", StringComparison.Ordinal)], StringComparison.Ordinal);
        var takes = pane[pane.IndexOf("ResultList.ListTakesKey(onRow:", StringComparison.Ordinal)..];
        Assert.Contains("OffTopicsItem", takes[..takes.IndexOf("onList:", StringComparison.Ordinal)], StringComparison.Ordinal);
        // opened: each topic off, as before
        var opened = ResultViewList.Layout(m, [], ResultsViewKind.Topics, new HashSet<string> { ResultViewList.OffTopicsKey }, null, null, false);
        Assert.Equal(["topic:stairs_ramps_and_doors", "topic:escape_windows", "topic:zoning", "topic:interior_finishes"],
                     opened.OfType<TopicEntry>().Select(t => t.Key));
    }

    [Fact]
    public void With_nothing_failing_nothing_is_pinned()
    {
        var m = ResultViews.Build(Answer(), CheckSetChoice.All.Pick("construction_documents"));
        var placed = ResultViewList.Layout(m, [], ResultsViewKind.Topics, new HashSet<string>(), null, null, false);
        // fails are in topics off here (stairs, zoning): pinned all the same (a fail always shows)
        Assert.IsType<PinnedFailsEntry>(placed[1]);
        var none = ResultViews.Build(UxAnswers.Parse(new JsonObject
        {
            ["view"] = new JsonObject
            {
                ["items"] = new JsonArray(Of("s1", "complies", "sill", "escape_windows")), ["summary"] = "s", ["state"] = "complies",
                ["groups"] = new JsonArray(UxAnswers.Group("complies", ["s1"])), ["check_sets"] = Catalog(),
            },
            ["report_error"] = null,
        }), CheckSetChoice.All);
        Assert.Empty(ResultViewList.Layout(none, [], ResultsViewKind.Topics, new HashSet<string>(), null, null, false).OfType<PinnedFailsEntry>());
    }

    /// <summary>A result in review asking these project questions (each a Setup field), in <paramref name="set"/>.</summary>
    private static JsonObject Asking(string id, string? set, params string[] fields) =>
        Asking(id, set, [.. fields.Select(f => (f, (string?)null))]);

    /// <summary>The same, each question a follow-up of the field named beside it (moot on No), or null.</summary>
    private static JsonObject Asking(string id, string? set, params (string Field, string? DependsOn)[] asks)
    {
        var item = UxAnswers.Item(id, "needs_review");
        item["rule"] = id;
        if (set is not null)
            item["check_set"] = set;
        item["asks"] = new JsonArray(asks.Select(a =>
        {
            var ask = new JsonObject
            {
                ["kind"] = "mark", ["key"] = "field:" + a.Field, ["headline"] = "Say " + a.Field, ["why"] = "w", ["elements"] = new JsonArray(),
                ["field"] = a.Field,
            };
            if (a.DependsOn is { } parent)
                ask["depends_on"] = new JsonObject { ["field"] = parent, ["moot_if"] = new JsonArray("No") };
            return (JsonNode)ask;
        }).ToArray());
        return item;
    }

    private static CheckResult Asked(bool sets, params JsonObject[] items)
    {
        var view = new JsonObject
        {
            ["items"] = new JsonArray(items.Select(i => (JsonNode)i).ToArray()), ["summary"] = "s", ["state"] = "needs_review",
            ["groups"] = new JsonArray(UxAnswers.Group("review", [.. items.Select(i => (string)i["id"]!)])),
        };
        if (sets)
            view["check_sets"] = Catalog();
        return UxAnswers.Parse(new JsonObject { ["view"] = view, ["report_error"] = null });
    }

    /// <summary>Review round 3 of PR 5: the topics-off line says what its topics wait on in their badges' words. By hand:
    /// design development (zoning and finishes off), the egress law's rules didn't run (its open law line, no rule, no
    /// topic), nothing else off: finishes' badge says its rules didn't run (zoning's rules are the place's own), so the
    /// line says it too, never "Waits on Gordium: Project work".</summary>
    [Fact]
    public void The_topics_off_line_says_what_they_wait_on_as_their_badges_do()
    {
        var law = UxAnswers.Item("egress.rules", "needs_review");
        law["law"] = "Egress (NY State Building Code 2025)";
        law["law_key"] = "new_york/new_york_state_building";
        var stairs = UxAnswers.Item("s1", "needs_review");
        stairs["check_set"] = "stairs_ramps_and_doors";
        var m = ResultViews.Build(Asked(true, stairs, law), CheckSetChoice.All.Pick("design_development"));
        var off = Assert.Single(ResultViewList.Layout(m, [], ResultsViewKind.Topics, new HashSet<string>(), null, null, false).OfType<OffTopicsEntry>());
        Assert.Equal("Off: its rules didn't run", TopicView.Of(m)!.Topics.Single(t => t.Set?.Key == "interior_finishes").Badge(false));
        // said of the one topic it is (zoning, off too, has no result: its rules are the place's own)
        Assert.Equal("2 topics not shown", off.Words);
        Assert.Equal("Interior finishes: its rules didn't run", off.Sub);
        // review round 5: several topics with the same wait are counted, never one named for all. By hand: schematic
        // design (only zoning on): stairs, escape windows and finishes are off, none with a result, all three of the law
        // that didn't run
        var sd = ResultViews.Build(Asked(true, law.DeepClone().AsObject()), CheckSetChoice.All.Pick("schematic_design"));
        var three = Assert.Single(ResultViewList.Layout(sd, [], ResultsViewKind.Topics, new HashSet<string>(), null, null, false).OfType<OffTopicsEntry>());
        Assert.Equal("3 topics not shown", three.Words);
        Assert.Equal("3 topics: their rules didn't run", three.Sub);
    }

    /// <summary>Review round 1 of PR 5: the detail's "Answer N questions" opened What to fix, a view the switch no longer
    /// offers where topics exist (no view's button pressed). Now it opens the result's topic in Topics, at its questions.
    /// By hand, in design development (stairs and escape windows on, zoning and finishes off): s1 to s4 (stairs) each ask
    /// one question, one rule each; e1 (escape windows) asks the occupancy groups, as s4 does, so that question affects two
    /// results and the questions card lists it first (the most results first), the others in the answer's order. Stairs
    /// ranks its asks by its own rules (one each), ties in the card's order: s4's, s1's, s2's shown, s3's folded under
    /// "1 more question". i1 (finishes, off) asks the special interior finishes: no topic on asks it, so it is asked
    /// under the topics-off line, in its fold of questions for topics off (review round 2 of PR 5: it went to What to fix).
    /// The invariant: never a view the switch doesn't offer.</summary>
    [Fact]
    public void Answer_opens_the_results_questions_inside_its_topic()
    {
        var fields = SetupScreen.Build(new RevitModel { Document = "x.rvt", ProjectMarks = new Dictionary<Guid, MarkValue>() }, [], null).Fields;
        var answer = Asked(true, Asking("s1", "stairs_ramps_and_doors", "building.exterior_exit_stairways"),
                           Asking("s2", "stairs_ramps_and_doors", "building.mezzanines"),
                           Asking("s3", "stairs_ramps_and_doors", "building.standpipe_system"),
                           Asking("s4", "stairs_ramps_and_doors", "building.occupancy_groups"),
                           Asking("e1", "escape_windows", "building.occupancy_groups"),
                           Asking("i1", "interior_finishes", "building.special_interior_finishes"));
        var m = ResultViews.Build(answer, CheckSetChoice.All.Pick("design_development"));
        // s1: its topic and its question, the keyboard on it, in a view the switch offers
        var s1 = ResultViewList.AnswerWay(m, "s1", fields)!.Value;
        Assert.Equal(ResultsViewKind.Topics, s1.View);
        Assert.Contains(s1.View, ResultViewList.SwitchFor(hasSets: true));
        Assert.Equal(["topic:stairs_ramps_and_doors", "topicask:stairs_ramps_and_doors|card:Answer:field:building.exterior_exit_stairways"], s1.Keys);
        Assert.Equal("topicask:stairs_ramps_and_doors|card:Answer:field:building.exterior_exit_stairways", s1.Focus);
        // s3: its question is the fourth, folded: "1 more question" opened too
        var s3 = ResultViewList.AnswerWay(m, "s3", fields)!.Value;
        Assert.Equal(["topic:stairs_ramps_and_doors", "topicask:stairs_ramps_and_doors|card:Answer:field:building.standpipe_system",
                      "topicaskmore:stairs_ramps_and_doors"], s3.Keys);
        // the list draws the question where the keys open, s3 listed under it
        var drawn = ResultViewList.Layout(m, ResultList.Place(UxAnswers.Model(answer)), ResultsViewKind.Topics, s3.Keys.ToHashSet(), null, null, false, fields);
        var at = drawn.ToList().FindIndex(e => e is QuestionEntry q && q.Key == s3.Focus);
        Assert.True(at >= 0);
        Assert.Equal("s3", Assert.IsType<ListRowEntry>(drawn[at + 1]).Row.Row.Id);
        // s4: its question shown first, nothing folded opened
        Assert.Equal(["topic:stairs_ramps_and_doors", "topicask:stairs_ramps_and_doors|card:Answer:field:building.occupancy_groups"],
                     ResultViewList.AnswerWay(m, "s4", fields)!.Value.Keys);
        // e1: the same question, asked in its own topic
        Assert.Equal(["topic:escape_windows", "topicask:escape_windows|card:Answer:field:building.occupancy_groups"],
                     ResultViewList.AnswerWay(m, "e1", fields)!.Value.Keys);
        // i1, of a topic off: no topic on asks it; Topics, the topics-off line and its fold of questions opened, at i1's
        // question, drawn there with i1 under it and a Save for it (review round 2 of PR 5)
        var i1 = ResultViewList.AnswerWay(m, "i1", fields)!.Value;
        Assert.Equal(ResultsViewKind.Topics, i1.View);
        Assert.Equal(["topics:off", "questions:off", "topicsoff|card:Answer:field:building.special_interior_finishes"], i1.Keys);
        Assert.Equal("topicsoff|card:Answer:field:building.special_interior_finishes", i1.Focus);
        var offDrawn = ResultViewList.Layout(m, ResultList.Place(UxAnswers.Model(answer)), ResultsViewKind.Topics, i1.Keys.ToHashSet(), null, null, false, fields).ToList();
        var offAt = offDrawn.FindIndex(e => e is QuestionEntry q && q.Key == i1.Focus);
        Assert.True(offAt > offDrawn.FindIndex(e => e is OffQuestionsEntry) && offDrawn.FindIndex(e => e is OffQuestionsEntry) > offDrawn.FindIndex(e => e is OffTopicsEntry));
        Assert.Equal("i1", Assert.IsType<ListRowEntry>(offDrawn[offAt + 1]).Row.Row.Id);
        Assert.Contains(offDrawn, e => e is AnswerFootEntry f && f.Questions.Any(q => q.Card.Rows.Any(r => r.Id == "i1")));
        // the same question once in Topics (one answer each): folded, never asked in a topic on as well
        Assert.Single(offDrawn, e => e is QuestionEntry q && q.Question.Card.Key == "field:building.special_interior_finishes");
        // the line closed: the fold isn't drawn
        Assert.DoesNotContain(ResultViewList.Layout(m, [], ResultsViewKind.Topics, new HashSet<string>(), null, null, false, fields), e => e is OffQuestionsEntry);
        // the invariant, for every result here: Answer never opens a view the switch doesn't offer
        foreach (var id in new[] { "s1", "s2", "s3", "s4", "e1", "i1" })
            Assert.Contains(ResultViewList.AnswerWay(m, id, fields)!.Value.View, ResultViewList.SwitchFor(m.Sets is not null));
        // a follow-up of a topic off held back on a question a topic on asks (f2 waits on mezzanines, asked for f1):
        // opened at that question in its topic
        var held = ResultViews.Build(Asked(true, Asking("f1", "stairs_ramps_and_doors", "building.mezzanines"),
                                           Asking("f2", "interior_finishes", ("building.r2_sleeping_units", "building.mezzanines"))),
                                     CheckSetChoice.All.Pick("design_development"));
        var f2 = ResultViewList.AnswerWay(held, "f2", fields)!.Value;
        Assert.Equal(["topic:stairs_ramps_and_doors", "topicask:stairs_ramps_and_doors|card:Answer:field:building.mezzanines"], f2.Keys);
        // without check sets (an older worker): What to fix, as before
        var plain = ResultViews.Build(Asked(false, Asking("s1", null, "building.exterior_exit_stairways")));
        var way = ResultViewList.AnswerWay(plain, "s1", fields)!.Value;
        Assert.Equal(ResultsViewKind.WhatToFix, way.View);
        Assert.Equal(ResultViewList.AnswerKeys(plain, "s1", fields), way.Keys);
        // a result asking nothing: no way
        Assert.Null(ResultViewList.AnswerWay(m, "nobody", fields));
    }

    /// <summary>Independent review of PR 5: the code menu's and the detail's Answer tooltips never send the architect to
    /// the Chapters or What to fix lists, which Topics replaces where topics exist; the pane draws these words.</summary>
    [Fact]
    public void The_tooltips_never_name_a_retired_view()
    {
        foreach (var words in new[] { PaneWords.CodeMenuTip })
        {
            Assert.DoesNotContain("What to fix", words, StringComparison.Ordinal);
            Assert.DoesNotContain("Chapters", words, StringComparison.Ordinal);
        }
        var addin = Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin");
        Assert.Contains("ToolTip = PaneWords.CodeMenuTip", File.ReadAllText(Path.Combine(addin, "ResultsView.cs")), StringComparison.Ordinal);
        // since GOD-29 the detail sends the architect nowhere to answer: its questions are asked on the page itself
        Assert.DoesNotContain("host.Answer)", File.ReadAllText(Path.Combine(addin, "DetailView.cs")), StringComparison.Ordinal);
        Assert.Contains("DetailPages.NeedsWords", File.ReadAllText(Path.Combine(addin, "DetailView.cs")), StringComparison.Ordinal);
        Assert.DoesNotContain("asked in What to fix", File.ReadAllText(Path.Combine(addin, "DetailView.cs")), StringComparison.Ordinal);
    }
}
