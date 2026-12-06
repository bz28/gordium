using System.Text;
using System.Text.Json.Nodes;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The topics in the architect's order (docs/decisions/2026-12-04_check_first_topics.md, PR 3): the order kept
/// with the choice on Project Information (order=…), reset by a phase, dragged or nudged on the card; the results by topic
/// in that order with badges that stay until fixed, Next topic, the topics off saying whether anything fails there, and
/// what is still open; the questions in that order. The order is display and question order only: never what is on,
/// never a result. Pinned on a small answer counted by hand and on the four-unit apartment's real answer.</summary>
public sealed class TopicOrderTests
{
    private static JsonObject Catalog() => new()
    {
        ["sets"] = new JsonArray(Set("zoning", "Zoning"), Set("travel_distance", "Travel distance"),
                                 Set("stairs_ramps_and_doors", "Stairs, ramps and doors"), Set("escape_windows", "Escape windows"),
                                 Set("interior_finishes", "Interior finishes")),
        ["presets"] = new JsonArray(Preset("schematic_design", "Schematic design", "zoning", "travel_distance"),
                                    Preset("design_development", "Design development", "stairs_ramps_and_doors", "escape_windows"),
                                    Preset("construction_documents", "Construction documents", "interior_finishes")),
    };

    private static JsonObject Set(string key, string name) => new() { ["key"] = key, ["name"] = name, ["covers"] = name + "." };

    private static JsonObject Preset(string key, string name, params string[] sets) =>
        new() { ["key"] = key, ["name"] = name, ["sets"] = new JsonArray(sets.Select(s => (JsonNode)s).ToArray()) };

    private static JsonObject In(string? set, JsonObject item, string? field = null)
    {
        if (set is not null)
            item["check_set"] = set;
        if (field is not null)
            item["asks"] = new JsonArray(new JsonObject
            {
                ["kind"] = "mark", ["key"] = "field:" + field, ["headline"] = "Say " + field, ["why"] = "w",
                ["elements"] = new JsonArray(), ["field"] = field,
            });
        return item;
    }

    /// <summary>Counted by hand: stairs s1 fails, s2 complies, s3 needs review asking exterior exit stairways; escape
    /// windows e1 and e2 comply; zoning z1 fails (zoning off in design development: listed all the same); finishes i1
    /// needs review asking special interior finishes; g1 of no topic needs review; travel distance t1 doesn't apply.</summary>
    private static CheckResult Answer(bool stale = false) => UxAnswers.Parse(Wrap(
        In("stairs_ramps_and_doors", UxAnswers.Item("s1", "does_not_comply")),
        In("stairs_ramps_and_doors", UxAnswers.Item("s2", "complies")),
        In("stairs_ramps_and_doors", UxAnswers.Item("s3", "needs_review"), "building.exterior_exit_stairways"),
        In("escape_windows", UxAnswers.Item("e1", "complies")),
        In("escape_windows", UxAnswers.Item("e2", "complies")),
        In("zoning", UxAnswers.Item("z1", "does_not_comply")),
        In("interior_finishes", UxAnswers.Item("i1", "needs_review"), "building.special_interior_finishes"),
        In(null, UxAnswers.Item("g1", "needs_review")),
        In("travel_distance", UxAnswers.Item("t1", "not_applicable", reason: "No mezzanine"))));

    private static JsonObject Wrap(params JsonObject[] items)
    {
        var groups = items.GroupBy(i => (string)i["status"]! switch { "does_not_comply" => "fails", "complies" or "not_applicable" => "complies", _ => "review" })
                          .Select(g => UxAnswers.Group(g.Key, [.. g.Select(i => (string)i["id"]!)])).ToArray();
        return new JsonObject
        {
            ["view"] = new JsonObject
            {
                ["items"] = new JsonArray(items.Select(i => (JsonNode)i).ToArray()), ["summary"] = "s", ["state"] = "does_not_comply",
                ["groups"] = new JsonArray(groups.Select(g => (JsonNode)g).ToArray()), ["check_sets"] = Catalog(),
            },
            ["report_error"] = null,
        };
    }

    private static CheckSetCatalog Cat() => CheckSetCatalog.Of(Answer().Raw)!;

    // ---- the order and its words ---------------------------------------------------------------------------------------

    [Fact]
    public void The_order_lists_every_set_once_the_architects_first()
    {
        var c = CheckSetChoice.All.Pick("design_development") with { Order = ["escape_windows", "no_such_set", "escape_windows", "zoning"] };
        Assert.Equal(["escape_windows", "zoning", "travel_distance", "stairs_ramps_and_doors", "interior_finishes"], c.Ordered(Cat()));
        Assert.Equal(["zoning", "travel_distance", "stairs_ramps_and_doors", "escape_windows", "interior_finishes"], CheckSetChoice.All.Ordered(Cat()));
    }

    [Fact]
    public void The_order_is_kept_in_the_words_and_never_changes_what_is_on()
    {
        var dd = CheckSetChoice.All.Pick("design_development");
        var moved = dd.Move("escape_windows", 0, Cat());
        Assert.Equal("preset=design_development; order=escape_windows,zoning,travel_distance,stairs_ramps_and_doors,interior_finishes", moved.Words());
        var back = CheckSetChoice.Read(moved.Words());
        Assert.Equal(moved.Words(), back.Words());
        Assert.Equal(dd.On(Cat()), back.On(Cat()));
        // a tick keeps the order; a phase picked resets it to the phase's own (the catalog's)
        Assert.Equal(moved.Order, moved.Toggle("zoning", true, Cat()).Order);
        Assert.Empty(moved.Pick("schematic_design").Order);
        // an order alone never hides a set: words with only an order are every set on
        Assert.True(CheckSetChoice.Read("order=escape_windows").IsAll(Cat()));
        Assert.Equal("escape_windows", CheckSetChoice.Read("order=escape_windows").Ordered(Cat())[0]);
        // a move to a place past either end lands at that end; a set the catalog doesn't have changes nothing
        Assert.Equal("escape_windows", dd.Move("escape_windows", 99, Cat()).Ordered(Cat())[^1]);
        Assert.Same(dd, dd.Move("no_such_set", 0, Cat()));
    }

    [Fact]
    public void A_topic_dropped_or_nudged_on_the_card_moves_in_the_order_only()
    {
        var card = CheckFirst.Of(Answer(), CheckSetChoice.All.Pick("design_development"))!;
        Assert.Equal(["zoning", "stairs_ramps_and_doors", "escape_windows", "interior_finishes"], card.Applying.Select(t => t.Set.Key));
        // escape windows dropped on the upper half of zoning: first
        var dropped = CheckFirst.Dropped(card, "escape_windows", "zoning", after: false);
        Assert.Equal(["escape_windows", "zoning", "stairs_ramps_and_doors", "interior_finishes"],
                     CheckFirst.Of(Answer(), dropped)!.Applying.Select(t => t.Set.Key));
        Assert.Equal(card.Choice.On(Cat()), dropped.On(Cat()));                   // what is on: unchanged
        // the lower half: after it
        Assert.Equal(["zoning", "interior_finishes", "stairs_ramps_and_doors", "escape_windows"],
                     CheckFirst.Of(Answer(), CheckFirst.Dropped(card, "interior_finishes", "zoning", after: true))!.Applying.Select(t => t.Set.Key));
        // Alt+Up and Alt+Down: one place among the topics listed; at an end, nothing
        Assert.Equal(["zoning", "escape_windows", "stairs_ramps_and_doors", "interior_finishes"],
                     CheckFirst.Of(Answer(), CheckFirst.Nudged(card, "escape_windows", -1))!.Applying.Select(t => t.Set.Key));
        Assert.Same(card.Choice, CheckFirst.Nudged(card, "zoning", -1));
        Assert.Same(card.Choice, CheckFirst.Nudged(card, "interior_finishes", +1));
        Assert.Same(card.Choice, CheckFirst.Dropped(card, "zoning", "zoning", after: true));
    }

    // ---- the results by topic ------------------------------------------------------------------------------------------

    [Fact]
    public void The_topics_on_come_in_the_architects_order_then_other_results_then_the_topics_off()
    {
        var choice = CheckSetChoice.All.Pick("design_development").Move("escape_windows", 0, Cat());
        var v = TopicView.Of(ResultViews.Build(Answer(), choice))!;
        Assert.Equal(["1 · Escape windows", "2 · Stairs, ramps and doors", ResultViews.Unplaced, "Off · Zoning", "Off · Travel distance", "Off · Interior finishes"],
                     v.Topics.Select(t => t.Title));
        // escape windows: both comply; stairs: the fail first, then review, the complying one folded
        Assert.Equal("All comply", v.Topics[0].Badge(false));
        Assert.Equal(["s1", "s3"], v.Topics[1].Rows.Select(r => r.Id));
        Assert.Equal(["s2"], v.Topics[1].SettledRows.Select(r => r.Id));
        Assert.Equal("1 rule fails · 1 in review · 1 to answer", v.Topics[1].Badge(false));   // all that is open, by rule
        // a topic off lists only what fails there, and says whether anything does
        Assert.Equal(["z1"], v.Topics[3].Rows.Select(r => r.Id));
        Assert.Equal("Off: 1 rule fails", v.Topics[3].Badge(false));
        Assert.Equal("Off: 1 rule not shown", v.Topics[5].Badge(false));          // i1 in review: off, never "Nothing fails"
        Assert.Empty(v.Topics[5].Rows);
        Assert.Equal("1 has a fail · 1 rule fails in a topic turned off · 1 all clear", v.Strip(false));
        Assert.Equal("Still open: 2 failing rules, 2 rules in review, 1 question to answer", v.StillOpen);   // s3 and g1; the questions asked (the folded one is a topic off's)
        Assert.Equal(v.Topics[1].Key, v.Next(v.Topics[0].Key)!.Key);
        Assert.Null(v.Next(v.Topics[1].Key));                                 // the last topic on
    }

    [Fact]
    public void A_badge_never_says_complies_unless_every_result_does_and_never_once_stale()
    {
        var v = TopicView.Of(ResultViews.Build(Answer(), CheckSetChoice.All))!;
        var windows = v.Topics.Single(t => t.Set?.Key == "escape_windows");
        Assert.Equal("All comply", windows.Badge(false));
        Assert.Equal(PaneWords.StaleTopic, windows.Badge(true));
        Assert.Equal(PanelStatus.Stale, windows.Status(true));
        Assert.Equal("Doesn't apply", v.Topics.Single(t => t.Set?.Key == "travel_distance").Badge(false));
        Assert.Equal("1 rule in review · 1 to answer", v.Topics.Single(t => t.Set?.Key == "interior_finishes").Badge(false));
        // a fail keeps its badge stale or not (never hidden behind the clock)
        Assert.Equal("1 rule fails", v.Topics.Single(t => t.Set?.Key == "zoning").Badge(true));
    }

    /// <summary>Eval of 2026-12-06: a badge read "1 to answer" over 18 results in review, the footer "Still open: 23
    /// questions" over 515, and the strip said nothing of a fail in a topic turned off (Europa's zoning). Counted by hand:
    /// stairs on holds s1 (fails) and 18 in review, one of them asking a question; zoning off holds z1 (fails).</summary>
    [Fact]
    public void A_badge_the_strip_and_still_open_count_all_that_is_open_never_only_the_questions()
    {
        var items = new List<JsonObject> { In("stairs_ramps_and_doors", UxAnswers.Item("s1", "does_not_comply")),
                                           In("stairs_ramps_and_doors", UxAnswers.Item("q1", "needs_review"), "building.exterior_exit_stairways"),
                                           In("zoning", UxAnswers.Item("z1", "does_not_comply")) };
        items.AddRange(Enumerable.Range(2, 17).Select(i => In("stairs_ramps_and_doors", UxAnswers.Item($"r{i}", "needs_review"))));
        var v = TopicView.Of(ResultViews.Build(UxAnswers.Parse(Wrap([.. items])), CheckSetChoice.All.Pick("design_development")))!;
        var stairs = v.Topics.Single(t => t.Set?.Key == "stairs_ramps_and_doors");
        Assert.Equal("1 rule fails · 18 in review · 1 to answer", stairs.Badge(false));
        Assert.Equal("1 rule fails", stairs.Badge(true));                                      // stale: the fail stays, nothing else
        Assert.Equal("1 has a fail · 1 rule fails in a topic turned off · 1 with no results", v.Strip(false));
        Assert.Contains("1 rule fails in a topic turned off", v.Strip(true), StringComparison.Ordinal);
        Assert.Equal("Still open: 2 failing rules, 18 rules in review, 1 question to answer", v.StillOpen);
        // nothing open but a result in review (no question): still open, never silent
        var review = TopicView.Of(ResultViews.Build(UxAnswers.Parse(Wrap(In("escape_windows", UxAnswers.Item("e1", "needs_review")))), CheckSetChoice.All))!;
        Assert.Equal("Still open: 1 rule in review", review.StillOpen);
        Assert.Equal("1 rule in review", review.Topics.Single(t => t.Set?.Key == "escape_windows").Badge(false));
    }

    /// <summary>Review round 1 of the eval fixes: a result not checked yet is said apart from those in review (as the
    /// summary and the card say it), and a fail of no topic is said in the strip as a fail in a topic off is. Counted by
    /// hand: stairs on holds s1 in review and s2 not checked yet; g1 of no topic fails.</summary>
    [Fact]
    public void Not_checked_yet_is_said_apart_and_a_fail_of_no_topic_is_in_the_strip()
    {
        var v = TopicView.Of(ResultViews.Build(UxAnswers.Parse(Wrap(In("stairs_ramps_and_doors", UxAnswers.Item("s1", "needs_review")),
                                                                    In("stairs_ramps_and_doors", UxAnswers.Item("s2", "not_checked")),
                                                                    In(null, UxAnswers.Item("g1", "does_not_comply")))),
                                               CheckSetChoice.All.Pick("design_development")))!;
        Assert.Equal("1 rule in review · 1 not checked yet", v.Topics.Single(t => t.Set?.Key == "stairs_ramps_and_doors").Badge(false));
        Assert.Equal("Still open: 1 failing rule, 1 rule in review, 1 rule not checked yet", v.StillOpen);
        Assert.Contains($"1 rule fails in {ResultViews.Unplaced}", v.Strip(false), StringComparison.Ordinal);
    }

    /// <summary>Review round 13 of PR 1: a topic's badge and the strip name its settled rules each at its worst place, as
    /// the fold under it does: rule "w" complies at e1 and is met as stated at e2 (counted by hand: 1 rule, met as stated),
    /// so no rule there complies: never "Complies or met as stated", never "all clear".</summary>
    [Fact]
    public void A_rule_met_as_stated_anywhere_never_makes_its_topic_comply()
    {
        var e1 = UxAnswers.Item("e1", "complies");
        e1["rule"] = "w";
        var e2 = UxAnswers.Item("e2", "met_as_stated");
        e2["rule"] = "w";
        var v = TopicView.Of(ResultViews.Build(UxAnswers.Parse(Wrap(In("escape_windows", e1), In("escape_windows", e2))),
                                               CheckSetChoice.All.Pick("design_development")))!;
        var windows = v.Topics.Single(t => t.Set?.Key == "escape_windows");
        Assert.Equal("Met as stated", windows.Badge(false));
        Assert.DoesNotContain("all clear", v.Strip(false), StringComparison.Ordinal);
        Assert.Contains("1 met as stated or doesn't apply", v.Strip(false), StringComparison.Ordinal);
    }

    /// <summary>Review round 6 of PR 1: the strip counts a fail in a topic turned off, and one of no topic, by rule with its
    /// places, as the badges say them (decision 5), never "1 fail" over a rule failing in two places. Counted by hand: rule
    /// "zr" fails at z1 and z2 in zoning (off in design development); rule "gr" fails at g1 and g2 of no topic.</summary>
    [Fact]
    public void The_strip_counts_fails_off_and_of_no_topic_by_rule_with_their_places()
    {
        static JsonObject Of(string rule, JsonObject item)
        {
            item["rule"] = rule;
            return item;
        }
        var v = TopicView.Of(ResultViews.Build(UxAnswers.Parse(Wrap(In("zoning", Of("zr", UxAnswers.Item("z1", "does_not_comply"))),
                                                                    In("zoning", Of("zr", UxAnswers.Item("z2", "does_not_comply"))),
                                                                    In(null, Of("gr", UxAnswers.Item("g1", "does_not_comply"))),
                                                                    In(null, Of("gr", UxAnswers.Item("g2", "does_not_comply"))))),
                                               CheckSetChoice.All.Pick("design_development")))!;
        Assert.Equal("Off: 1 rule fails (2 places)", v.Topics.Single(t => t.Set?.Key == "zoning").Badge(false));
        var strip = v.Strip(false);
        Assert.Contains("1 rule fails (2 places) in a topic turned off", strip, StringComparison.Ordinal);
        Assert.Contains($"1 rule fails (2 places) in {ResultViews.Unplaced}", strip, StringComparison.Ordinal);
    }

    /// <summary>Review round 1 of the eval fixes: the card said Existing building is "Not ruled out yet" while the
    /// project-work question is open, and the Topics view beside it said "No results", drawn not applicable. While the
    /// checker still asks it, the topic says it waits and is drawn in review; asked no more, "No results" as before.</summary>
    [Fact]
    public void A_topic_waiting_on_the_project_work_question_never_reads_as_settled()
    {
        TopicView View(string? question, bool aside = false)
        {
            var items = new List<JsonObject> { In("escape_windows", UxAnswers.Item("e1", "complies")) };
            if (aside)
                items.Add(In("existing_building", UxAnswers.Item("b1", "not_applicable", reason: "No room in the work area")));
            if (question is not null)
                items.Add(In(null, UxAnswers.Item("existing_building.question", question), "building.existing_building_work"));
            var json = Wrap([.. items]);
            var catalog = Catalog();
            catalog["sets"]!.AsArray().Add(Set("existing_building", "Existing building"));
            json["view"]!["check_sets"] = catalog;
            return TopicView.Of(ResultViews.Build(UxAnswers.Parse(json), CheckSetChoice.All))!;
        }
        foreach (var aside in new[] { false, true })
        {
            var open = View("needs_review", aside);
            var existing = open.Topics.Single(t => t.Set?.Key == "existing_building");
            Assert.Equal(TopicBox.WaitsWords, existing.Badge(false));
            Assert.Equal(PanelStatus.Review, existing.Status(false));
            // escape windows all clear; zoning, travel distance, stairs and finishes have none; existing building waits
            Assert.Equal("1 topic needs review · 1 all clear · 4 with no results", open.Strip(false));
        }
        // asked no more (stated, or the question settled): as before
        var stated = View(null).Topics.Single(t => t.Set?.Key == "existing_building");
        Assert.Equal("No results", stated.Badge(false));
        Assert.Equal(PanelStatus.NotApplicable, stated.Status(false));
        Assert.Equal("Doesn't apply", View("complies", aside: true).Topics.Single(t => t.Set?.Key == "existing_building").Badge(false));
    }

    /// <summary>Review round 2: "Show every topic" kept no order the architect had just dragged on the card (only a
    /// phase resets the order); and stale, the strip and "Still open" counted the check before the edit as current.</summary>
    [Fact]
    public void Show_every_topic_keeps_the_order_and_stale_counts_say_they_are_of_the_check_before()
    {
        var dragged = CheckSetChoice.All.Pick("design_development").Move("escape_windows", 0, Cat());
        var card = CheckFirst.Of(Answer(), dragged)!;
        var every = CheckFirst.Every(card);
        Assert.Equal(dragged.Order, every.Order);
        Assert.Equal(Cat().Sets.Select(x => x.Key).Order(), every.On(Cat()).Order());
        Assert.Equal("escape_windows", every.Ordered(Cat())[0]);
        // review round 3: the All chip keeps it too; a phase resets it to its own
        Assert.Equal(dragged.Order, dragged.Pick(CheckSetCatalog.All).Order);
        Assert.Empty(dragged.Pick("schematic_design").Order);
        // stale: what is in review is said stale as its badge is; Still open says it counts the check before
        var review = TopicView.Of(ResultViews.Build(UxAnswers.Parse(Wrap(In("escape_windows", UxAnswers.Item("e1", "needs_review")))), CheckSetChoice.All))!;
        Assert.StartsWith("1 topic needs review", review.Strip(false), StringComparison.Ordinal);
        Assert.DoesNotContain("need", review.Strip(true), StringComparison.Ordinal);
        Assert.Contains(PaneWords.StaleTopic, review.Strip(true), StringComparison.Ordinal);
        Assert.Equal("Still open: 1 rule in review", review.StillOpenAt(false));
        Assert.Equal("Still open: 1 rule in review (as of the check before the model changed)", review.StillOpenAt(true));
        var m = ResultViews.Build(UxAnswers.Parse(Wrap(In("escape_windows", UxAnswers.Item("e1", "needs_review")))), CheckSetChoice.All);
        Assert.EndsWith("(as of the check before the model changed)",
                        ResultViewList.Layout(m, [], ResultsViewKind.Topics, new HashSet<string>(), null, null, stale: true).OfType<StillOpenEntry>().Single().Words,
                        StringComparison.Ordinal);
    }

    /// <summary>Review round 2: a law whose rules didn't run on the check leaves its topics no result; the Topics view
    /// says so ("Its rules didn't run", in review), never "No results" drawn not applicable.</summary>
    [Fact]
    public void A_topic_of_a_law_that_didnt_run_never_reads_as_settled()
    {
        var law = UxAnswers.Item("egress.rules", "needs_review");
        law["law"] = "Egress (NY State Building Code 2025)";
        law["law_key"] = "new_york/new_york_state_building";
        var v = TopicView.Of(ResultViews.Build(UxAnswers.Parse(Wrap(In("escape_windows", UxAnswers.Item("e1", "complies")), law)),
                                               CheckSetChoice.All.Pick("design_development")))!;
        var stairs = v.Topics.Single(t => t.Set?.Key == "stairs_ramps_and_doors");
        Assert.Equal(CheckFirst.LawDidntRun, stairs.Badge(false));
        Assert.Equal(PanelStatus.Review, stairs.Status(false));
        Assert.Equal("Off: its rules didn't run", v.Topics.Single(t => t.Set?.Key == "interior_finishes").Badge(false));
        // zoning's rules are the place's own (CheckFirst.PlaceSets): a state law's line never holds it (review round 4)
        Assert.Equal("Off: no results", v.Topics.Single(t => t.Set?.Key == "zoning").Badge(false));
        // review round 3: escape windows' one result complies, but the law's rules for it may not have run (two laws
        // share a topic): never "All comply" nor all clear
        var windows = v.Topics.Single(t => t.Set?.Key == "escape_windows");
        Assert.Equal(CheckFirst.LawDidntRun, windows.Badge(false));
        Assert.Equal(PanelStatus.Review, windows.Status(false));
        Assert.Equal("2 topics need review", v.Strip(false));
    }

    [Fact]
    public void Every_result_listed_by_topic_is_listed_once_and_every_fail_is_listed()
    {
        foreach (var choice in new[] { CheckSetChoice.All, CheckSetChoice.All.Pick("design_development").Move("interior_finishes", 0, Cat()) })
        {
            var m = ResultViews.Build(Answer(), choice);
            var v = TopicView.Of(m)!;
            var listed = v.Topics.SelectMany(t => t.Rows.Concat(t.SettledRows)).Select(r => r.Id).ToList();
            Assert.Equal(listed.Count, listed.Distinct().Count());
            Assert.Contains("s1", listed);
            Assert.Contains("z1", listed);
            // exactly what the check-sets views list: the sets on, no set, and every fail
            var off = m.Sets!.OffIds;
            Assert.Equal(Answer().Items.Select(i => i.Id).Where(id => !off.Contains(id) || id is "s1" or "z1").Order(), listed.Order());
        }
    }

    [Fact]
    public void The_list_draws_each_topic_its_results_when_open_and_Next_topic()
    {
        var choice = CheckSetChoice.All.Pick("design_development");
        var m = ResultViews.Build(Answer(), choice);
        var v = TopicView.Of(m)!;
        var stairs = v.Topics.Single(t => t.Set?.Key == "stairs_ramps_and_doors");
        var placed = ResultList.Place(UxAnswers.Model(Answer()));
        var entries = ResultViewList.Layout(m, placed, ResultsViewKind.Topics, new HashSet<string> { stairs.Key }, null, null, false);
        Assert.IsType<TopicsStripEntry>(entries[0]);
        var at = entries.ToList().FindIndex(e => e is TopicEntry t && t.Key == stairs.Key);
        // what its results wait on is asked first, inside the topic (s3's exterior exit stairways: TopicAsks), then its results
        Assert.IsType<TopicAskEntry>(entries[at + 1]);
        Assert.Equal(["s1", "s3"], entries.Skip(at + 1).SkipWhile(e => e is TopicAskEntry or QuestionEntry or FixCardEntry or MoreQuestionsEntry or AnswerFootEntry)
                                          .TakeWhile(e => e is ListRowEntry).Cast<ListRowEntry>().Select(e => e.Row.Row.Id));
        Assert.Contains(entries, e => e is TopicMoreEntry { Count: 1, Open: false });
        var next = Assert.Single(entries.OfType<TopicNextEntry>());
        Assert.Equal("Escape windows", next.Next!.Set!.Name);
        Assert.IsType<StillOpenEntry>(entries[^1]);
        Assert.Equal(stairs.Key, ResultViewList.KeyToggles(entries[at], "Enter"));
        // opened at first: the first topic on with something to do
        Assert.Contains(stairs.Key, ResultViewList.OpenAtFirst(m));
        // with no check sets (an older worker), Topics is the chapters
        var old = ResultViews.Build(UxAnswers.Answer("needs_review", UxAnswers.Item("a", "needs_review")));
        Assert.Null(TopicView.Of(old));
        Assert.DoesNotContain(ResultViewList.Layout(old, [], ResultsViewKind.Topics, new HashSet<string>(), null, null, false), e => e is TopicEntry);
    }

    [Fact]
    public void A_result_opened_in_the_topics_view_opens_its_topic_or_goes_to_By_code()
    {
        // review round 1 of PR 3: the Topics view had no way to a result (the selection strip opened nothing)
        var m = ResultViews.Build(Answer(), CheckSetChoice.All.Pick("design_development"));
        var stairs = TopicView.Of(m)!.Topics.Single(t => t.Set?.Key == "stairs_ramps_and_doors");
        var way = ResultViewList.WayTo(m, ResultsViewKind.Topics, "s1");
        Assert.Equal(ResultsViewKind.Topics, way.View);
        Assert.Equal([stairs.Key], way.Keys);
        var (view, keys) = ResultViewList.WayTo(m, ResultsViewKind.Topics, "s2");
        Assert.Equal(ResultsViewKind.Topics, view);
        Assert.Equal([stairs.Key, ResultViewList.TopicMoreKey(stairs)], keys);
        // a result the topics don't list (travel distance's, a topic off, not failing): By code
        Assert.Equal(ResultsViewKind.ByCode, ResultViewList.WayTo(m, ResultsViewKind.Topics, "t1").View);
        // a remembered Topics view with no check sets is What to fix (Chapters retired: Ben's decision 4 of 2026-12-06)
        Assert.Equal(ResultsViewKind.WhatToFix, ResultViewList.Shown(ResultsViewKind.Topics, hasSets: false));
        Assert.Equal(ResultsViewKind.Topics, ResultViewList.Shown(ResultsViewKind.Topics, hasSets: true));
    }

    [Fact]
    public void Stale_nothing_in_the_topics_view_says_clear_or_nothing_fails()
    {
        var m = ResultViews.Build(Answer(), CheckSetChoice.All.Pick("design_development"));
        var v = TopicView.Of(m)!;
        Assert.DoesNotContain("all clear", v.Strip(true), StringComparison.Ordinal);
        Assert.Contains(PaneWords.StaleTopic, v.Strip(true), StringComparison.Ordinal);
        Assert.Equal("Off: 1 rule not shown", v.Topics.Single(t => t.Set?.Key == "interior_finishes").Badge(true));   // off: no verdict, stale or not
        Assert.Equal("Off: 1 rule fails", v.Topics.Single(t => t.Set?.Key == "zoning").Badge(true));                   // a fail stays said
        var entries = ResultViewList.Layout(m, [], ResultsViewKind.Topics, new HashSet<string>(), null, null, stale: true);
        var strip = Assert.IsType<TopicsStripEntry>(entries[0]);
        Assert.True(strip.Stale);
        Assert.DoesNotContain("all clear", ResultViewList.Spoken(strip)!, StringComparison.Ordinal);
    }

    [Fact]
    public void A_topic_turned_off_says_it_is_off_and_counts_what_isnt_shown_never_nothing_fails()
    {
        // UX audit of 2026-12-06: an off topic's badge read "Nothing fails" over results in review. Counted by hand:
        // zoning off holds z1 (fails), z2 (needs review), z3 (complies); travel distance off holds none
        var json = Wrap(In("zoning", UxAnswers.Item("z1", "does_not_comply")), In("zoning", UxAnswers.Item("z2", "needs_review")),
                        In("zoning", UxAnswers.Item("z3", "complies")), In("escape_windows", UxAnswers.Item("e1", "complies")));
        var v = TopicView.Of(ResultViews.Build(UxAnswers.Parse(json), CheckSetChoice.All.Pick("design_development")))!;
        var zoning = v.Topics.Single(t => t.Set?.Key == "zoning");
        Assert.Equal("Off: 1 rule fails, 2 not shown", zoning.Badge(false));
        Assert.Equal(["z1"], zoning.Rows.Select(r => r.Id));                 // the fail, listed all the same
        Assert.Equal("Off: no results", v.Topics.Single(t => t.Set?.Key == "travel_distance").Badge(false));
        Assert.All(v.Topics, t => Assert.DoesNotContain("Nothing fails", t.Badge(false), StringComparison.Ordinal));
        Assert.All(v.Topics, t => Assert.DoesNotContain("Nothing fails", t.Badge(true), StringComparison.Ordinal));
    }

    [Fact]
    public void A_topic_with_no_result_is_never_all_clear()
    {
        var catalog = Catalog();
        catalog["sets"]!.AsArray().Add(Set("signs_and_lighting", "Exit signs and lighting"));
        catalog["presets"]![2]!["sets"]!.AsArray().Add("signs_and_lighting");
        var json = Wrap(In("escape_windows", UxAnswers.Item("e1", "complies")));
        json["view"]!["check_sets"] = catalog;
        var v = TopicView.Of(ResultViews.Build(UxAnswers.Parse(json), CheckSetChoice.All))!;
        Assert.Equal("1 all clear · 5 with no results", v.Strip(false));
        Assert.Equal("No results", v.Topics.Single(t => t.Set?.Key == "signs_and_lighting").Badge(false));
    }

    [Fact]
    public void Met_as_stated_is_named_in_a_topics_fold()
    {
        var json = Wrap(In("escape_windows", UxAnswers.Item("e1", "complies")),
                        In("escape_windows", UxAnswers.Item("e2", "met_as_stated", reason: "You stated: Yes.")));
        var m = ResultViews.Build(UxAnswers.Parse(json), CheckSetChoice.All);
        var windows = TopicView.Of(m)!.Topics.Single(t => t.Set?.Key == "escape_windows");
        var more = ResultViewList.Layout(m, [], ResultsViewKind.Topics, new HashSet<string> { windows.Key }, null, null, false)
                                 .OfType<TopicMoreEntry>().Single();
        Assert.Equal("+ 2 more rules comply or met (as you stated)", more.Words);
        Assert.Equal("Complies or met as stated", windows.Badge(false));
    }

    [Fact]
    public void Met_as_stated_or_doesnt_apply_alone_is_never_all_clear_nor_complies()
    {
        // review round 2: escape windows only met as stated, travel distance only doesn't apply, stairs complies
        var json = Wrap(In("escape_windows", UxAnswers.Item("e1", "met_as_stated", reason: "You stated: Yes.")),
                        In("travel_distance", UxAnswers.Item("t1", "not_applicable", reason: "No mezzanine")),
                        In("stairs_ramps_and_doors", UxAnswers.Item("s1", "complies")));
        var v = TopicView.Of(ResultViews.Build(UxAnswers.Parse(json), CheckSetChoice.All))!;
        Assert.Equal("Met as stated", v.Topics.Single(t => t.Set?.Key == "escape_windows").Badge(false));
        Assert.Equal("Doesn't apply", v.Topics.Single(t => t.Set?.Key == "travel_distance").Badge(false));
        Assert.Equal("1 all clear · 2 met as stated or don't apply · 2 with no results", v.Strip(false));
        // review round 3: stale, the strip says stale for them all, never what they were
        var stale = TopicView.Of(ResultViews.Build(UxAnswers.Parse(Wrap(In("escape_windows", UxAnswers.Item("e1", "met_as_stated", reason: "You stated: Yes.")),
                                                                         In("travel_distance", UxAnswers.Item("t1", "not_applicable", reason: "No mezzanine")))),
                                                   CheckSetChoice.All))!.Strip(true);
        Assert.Contains(PaneWords.StaleTopic, stale, StringComparison.Ordinal);
        Assert.DoesNotContain("met as stated", stale, StringComparison.Ordinal);
        Assert.DoesNotContain("apply", stale, StringComparison.Ordinal);
    }

    [Fact]
    public void A_topics_fold_names_only_what_is_in_it_and_nothing_once_stale()
    {
        // review round 3: "comply" only where something complies; stale, no verdict at all
        var json = Wrap(In("escape_windows", UxAnswers.Item("e1", "complies")), In("escape_windows", UxAnswers.Item("e2", "complies")),
                        In("travel_distance", UxAnswers.Item("t1", "met_as_stated", reason: "You stated: Yes.")));
        var m = ResultViews.Build(UxAnswers.Parse(json), CheckSetChoice.All);
        var v = TopicView.Of(m)!;
        string More(string set, bool stale) => ResultViewList.Layout(m, [], ResultsViewKind.Topics,
                                                   new HashSet<string> { v.Topics.Single(t => t.Set?.Key == set).Key }, null, null, stale)
                                               .OfType<TopicMoreEntry>().Single().Words;
        Assert.Equal("+ 2 more rules comply", More("escape_windows", false));
        Assert.Equal("+ 1 more rule met (as you stated)", More("travel_distance", false));
        Assert.DoesNotContain("compl", More("escape_windows", true), StringComparison.Ordinal);
        Assert.Equal(PaneWords.StaleMore(2), More("escape_windows", true));
    }

    [Fact]
    public void The_keyboard_reaches_every_line_of_the_topics_and_acts_on_them()
    {
        var m = ResultViews.Build(Answer(), CheckSetChoice.All.Pick("design_development"));
        var v = TopicView.Of(m)!;
        var stairs = v.Topics.Single(t => t.Set?.Key == "stairs_ramps_and_doors");
        var entries = ResultViewList.Layout(m, ResultList.Place(UxAnswers.Model(Answer())), ResultsViewKind.Topics,
                                            new HashSet<string> { stairs.Key }, null, null, false);
        Assert.All(entries.Where(e => e is TopicsStripEntry or TopicEntry or TopicMoreEntry or TopicNextEntry or StillOpenEntry),
                   e => Assert.True(ResultList.Stops(e), e.GetType().Name));
        // the fails pinned first (decision 4): the keyboard's first stop is the pinned fail's row, then the topics
        Assert.IsType<ListRowEntry>(entries[ResultList.Next(entries, 0, 1)]);
        Assert.Contains(entries, e => e is TopicEntry && ResultList.Stops(e));
        var next = entries.OfType<TopicNextEntry>().Single();
        Assert.Equal((stairs.Key, next.Next!.Key), ResultViewList.TopicAction(next, "Enter"));
        Assert.Equal(((string?)null, (string?)null), ResultViewList.TopicAction(entries[0], "Space"));
        Assert.Null(ResultViewList.TopicAction(next, "Left"));
        Assert.Null(ResultViewList.TopicAction(next with { Next = null }, "Enter"));
    }

    [Fact]
    public void The_questions_come_in_the_topic_order_none_added_or_left_out()
    {
        var fields = SetupScreen.Build(new RevitModel { Document = "x.rvt", ProjectMarks = new Dictionary<Guid, MarkValue>() }, [], null).Fields;
        string[] Asked(CheckSetChoice c) => [.. ResultViews.Build(Answer(), c).Fix.Where(g => g.Kind == FixKind.Answer)
                                                .SelectMany(g => ProjectQuestions.Of(g, fields)).Select(q => q.Card.Field!)];
        var all = CheckSetChoice.All;
        Assert.Equal(["building.exterior_exit_stairways", "building.special_interior_finishes"], Asked(all));
        var finishesFirst = all.Move("interior_finishes", 0, Cat());
        Assert.Equal(["building.special_interior_finishes", "building.exterior_exit_stairways"], Asked(finishesFirst));
        // the order changes no result and nothing on: the same headline, the same counts
        Assert.Equal(ResultViews.Build(Answer(), all).Headline, ResultViews.Build(Answer(), finishesFirst).Headline);
        var dd = CheckSetChoice.All.Pick("design_development");
        var ddMoved = dd.Move("escape_windows", 0, Cat());
        Assert.Equal(ResultViews.Build(Answer(), dd).Headline, ResultViews.Build(Answer(), ddMoved).Headline);
        Assert.Equal(ResultViews.Build(Answer(), dd).Sets!.OffIds.Order(), ResultViews.Build(Answer(), ddMoved).Sets!.OffIds.Order());
        // the always-asked facts first, whatever the order
        var core = new FixCard("k1", FixKind.Answer, "groups", null, "building.occupancy_groups", [], []);
        var other = new FixCard("k2", FixKind.Answer, "x", null, "building.mezzanines", [], []);
        Assert.Equal(["k1", "k2"], ProjectQuestions.InTopicOrder([other, core], ["zoning"], _ => null).Select(c => c.Key));
    }

    // ---- the four-unit apartment's real answer ---------------------------------------------------------------------

    private static readonly string Apartment = Path.Combine(UxAnswers.Here, "answers", "four_unit_apartment_check_answer.json");

    [Fact]
    public void On_the_apartment_the_topics_list_what_the_sets_list_in_the_order_dragged()
    {
        var node = JsonNode.Parse(File.ReadAllText(Apartment, Encoding.UTF8))!["result"]!.AsObject();
        var r = UxAnswers.Parse(node);
        var cat = CheckSetCatalog.Of(r.Raw)!;
        var choice = CheckSetChoice.All.Pick("design_development").Move("escape_windows", 0, cat);
        var m = ResultViews.Build(r, choice);
        var v = TopicView.Of(m)!;
        Assert.Equal("1 · Escape windows", v.Topics[0].Title);
        Assert.Equal(5, v.On.Count);
        // from the answer's own JSON: each topic on holds its rows; the rows listed are those of the sets on, of no set,
        // and every fail
        var items = node["view"]!["items"]!.AsArray().Select(i => i!.AsObject()).ToList();
        var on = choice.On(cat).ToHashSet();
        var expected = items.Where(i => (string?)i["check_set"] is not { } s || on.Contains(s) || !cat.Sets.Any(x => x.Key == s)
                                        || (string)i["status"]! == "does_not_comply").Select(i => (string)i["id"]!).Order().ToList();
        Assert.Equal(expected, v.Topics.SelectMany(t => t.Rows.Concat(t.SettledRows)).Select(x => x.Id).Order().ToList());
        foreach (var t in v.On)
            Assert.Equal(items.Count(i => (string?)i["check_set"] == t.Set!.Key), t.Rows.Count + t.SettledRows.Count);
    }
}
