using System.Text;
using System.Text.Json.Nodes;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>One line per rule (Ben's decision 5 of 2026-12-06: "one line per rule, its places listed when opened"): in
/// Topics, a rule checked in several places is one line with its worst verdict and its places counted; opened, every place
/// is its row as before; a rule of one place is its row. Counted by hand, and on the four-unit apartment from its JSON.</summary>
public sealed class OneLinePerRuleTests
{
    private static JsonObject Of(string id, string status, string rule, string set, string? name = null)
    {
        var item = UxAnswers.Item(id, status, name: name);
        item["rule"] = rule;
        item["check_set"] = set;
        return item;
    }

    private static JsonObject Catalog() => new()
    {
        ["sets"] = new JsonArray(new JsonObject { ["key"] = "stairs_ramps_and_doors", ["name"] = "Stairs, ramps and doors", ["covers"] = "x" }),
        ["presets"] = new JsonArray(),
    };

    /// <summary>By hand: the riser rule fails at d1 and d2 and complies at d3; the width rule needs review at w1 alone.</summary>
    private static CheckResult Answer() => Answer(
        Of("d1", "does_not_comply", "riser", "stairs_ramps_and_doors", "Run 1 · Stair riser at most 7 in (BCNYS 1011.5.2)"),
        Of("d2", "does_not_comply", "riser", "stairs_ramps_and_doors", "Run 2 · Stair riser at most 7 in (BCNYS 1011.5.2)"),
        Of("d3", "complies", "riser", "stairs_ramps_and_doors", "Run 3 · Stair riser at most 7 in (BCNYS 1011.5.2)"),
        Of("w1", "needs_review", "width", "stairs_ramps_and_doors", "Door D4 · Door clear width at least 32 in"));

    private static CheckResult Answer(params JsonObject[] items)
    {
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
    public void A_rule_in_several_places_is_one_line_its_places_under_it_when_opened()
    {
        var r = Answer();
        var m = ResultViews.Build(r, CheckSetChoice.All);
        var placed = ResultList.Place(UxAnswers.Model(r));
        var box = TopicView.Of(m)!.Topics.Single(b => b.Set?.Key == "stairs_ramps_and_doors");
        var entries = ResultViewList.Layout(m, placed, ResultsViewKind.Topics, new HashSet<string> { box.Key }, null, null, false);
        // the riser: one line under the pinned fails, one in its topic; its two failing places counted there
        var lines = entries.OfType<RuleLineEntry>().ToList();
        Assert.Equal(2, lines.Count);
        Assert.All(lines, l => Assert.Equal(("riser", Verdict.DoesNotComply, "Stair riser at most 7 in (BCNYS 1011.5.2)", "2 places"),
                                            (l.Rule, l.Verdict, l.Name, l.PlacesWords)));
        // the width rule is one place: its row, as before
        Assert.Contains(entries, e => e is ListRowEntry { Row.Row.Id: "w1" });
        Assert.DoesNotContain(entries, e => e is ListRowEntry { Row.Row.Id: "d1" });
        // opened: its places, every one its row (the topic's line keyed apart from the pinned one)
        var topicLine = lines.Single(l => l.Key.Contains(box.Key, StringComparison.Ordinal));
        var opened = ResultViewList.Layout(m, placed, ResultsViewKind.Topics, new HashSet<string> { box.Key, topicLine.Key }, null, null, false);
        var at = opened.ToList().FindIndex(e => e is RuleLineEntry l && l.Key == topicLine.Key);
        // its two places, then the width rule's own row (one place: no line of its own)
        Assert.Equal(["d1", "d2", "w1"], opened.Skip(at + 1).TakeWhile(e => e is ListRowEntry).Cast<ListRowEntry>().Select(e => e.Row.Row.Id));
        Assert.Equal(topicLine.Key, ResultViewList.KeyToggles(opened[at], "Enter"));
        // a rule whose places are mixed says how many have its worst verdict
        Assert.Equal("3 places, 2 fail", new RuleLineEntry("k", "riser", "x", Verdict.DoesNotComply, PanelStatus.Fails,
                                                           [.. r.Items.Where(i => i.Id.StartsWith('d')).Select(ResultRows.Row)], false).PlacesWords);
    }

    [Fact]
    public void On_the_apartment_the_lines_are_its_rules_and_every_place_is_reachable()
    {
        var node = JsonNode.Parse(File.ReadAllText(Path.Combine(UxAnswers.Here, "answers", "four_unit_apartment_check_answer.json"), Encoding.UTF8))!["result"]!.AsObject();
        var r = UxAnswers.Parse(node);
        var m = ResultViews.Build(r, CheckSetChoice.All);
        var placed = ResultList.Place(UxAnswers.Model(r));
        var topics = TopicView.Of(m)!;
        var open = topics.Topics.Select(b => b.Key).ToHashSet();
        var entries = ResultViewList.Layout(m, placed, ResultsViewKind.Topics, open, null, null, false);
        // the lines and rows listed in the topics (their results in review or failing): one per rule, counted from the JSON
        var items = node["view"]!["items"]!.AsArray().Select(i => i!.AsObject()).ToList();
        var listed = items.Where(i => (string)i["status"]! is "needs_review" or "does_not_comply" or "not_checked").ToList();
        var rules = listed.Select(i => ((string?)i["check_set"] ?? "") + "|" + ((string?)i["rule"] ?? (string)i["id"]!)).Distinct().Count();
        var shown = entries.Count(e => e is RuleLineEntry || e is ListRowEntry);
        Assert.Equal(rules, shown);
        Assert.True(shown < listed.Count);                                     // fewer lines than places
        // every place reachable: each line opened lists its places, the union every place listed (from the JSON)
        foreach (var l in entries.OfType<RuleLineEntry>())
            open.Add(l.Key);
        var all = ResultViewList.Layout(m, placed, ResultsViewKind.Topics, open, null, null, false);
        Assert.True(listed.Select(i => (string)i["id"]!).ToHashSet().SetEquals(all.OfType<ListRowEntry>().Select(e => e.Row.Row.Id)));
    }

    [Fact]
    public void A_rules_line_is_a_keyboard_stop_reached_from_the_pinned_fails()
    {
        // review round 1 (P1): its places, fails included, are only under it, so Up and Down reach it and Enter opens it
        var r = Answer();
        var m = ResultViews.Build(r, CheckSetChoice.All);
        var entries = ResultViewList.Layout(m, ResultList.Place(UxAnswers.Model(r)), ResultsViewKind.Topics, new HashSet<string>(), null, null, false);
        var head = entries.ToList().FindIndex(e => e is PinnedFailsEntry);
        var line = entries.ToList().FindIndex(e => e is RuleLineEntry { Rule: "riser" });
        Assert.Equal(head + 1, line);                         // by hand: the riser's line is the first under the pinned head
        Assert.True(ResultList.Stops(entries[line]));
        Assert.Equal(line, ResultList.Next(entries, head, 1));
        // the add-in keeps it selected and takes its keys (the rows' and openers' lists)
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsView.cs"));
        var selected = view[view.IndexOf("    private void Selected()", StringComparison.Ordinal)..];
        Assert.Contains("RuleLineItem", selected[..selected.IndexOf("_selectedId = ", StringComparison.Ordinal)], StringComparison.Ordinal);
        var keys = view[view.IndexOf("    private void ListKeys(", StringComparison.Ordinal)..];
        var takes = keys[keys.IndexOf("ResultList.ListTakesKey(onRow:", StringComparison.Ordinal)..];
        Assert.Contains("RuleLineItem", takes[..takes.IndexOf("onList:", StringComparison.Ordinal)], StringComparison.Ordinal);
    }

    [Fact]
    public void Under_the_settled_fold_a_rule_failing_above_is_never_a_complying_line()
    {
        // review round 1 (P1): the riser fails at d1 and complies at d3 and d4, in the one topic; its two complying places
        // under "+ N more" are their rows, named by place, never one line "Complies: Stair riser…, 2 places"
        var r = Answer(
            Of("d1", "does_not_comply", "riser", "stairs_ramps_and_doors", "Run 1 · Stair riser at most 7 in (BCNYS 1011.5.2)"),
            Of("d3", "complies", "riser", "stairs_ramps_and_doors", "Run 3 · Stair riser at most 7 in (BCNYS 1011.5.2)"),
            Of("d4", "complies", "riser", "stairs_ramps_and_doors", "Run 4 · Stair riser at most 7 in (BCNYS 1011.5.2)"),
            Of("h1", "complies", "handrail", "stairs_ramps_and_doors", "Stair 1 · Handrail height 34 to 38 in"),
            Of("h2", "complies", "handrail", "stairs_ramps_and_doors", "Stair 2 · Handrail height 34 to 38 in"));
        var m = ResultViews.Build(r, CheckSetChoice.All);
        var box = TopicView.Of(m)!.Topics.Single(b => b.Set?.Key == "stairs_ramps_and_doors");
        var open = new HashSet<string> { box.Key, ResultViewList.TopicMoreKey(box) };
        var entries = ResultViewList.Layout(m, ResultList.Place(UxAnswers.Model(r)), ResultsViewKind.Topics, open, null, null, false);
        var fold = entries.ToList().FindIndex(e => e is TopicMoreEntry);
        var under = entries.Skip(fold + 1).TakeWhile(e => e is ListRowEntry or RuleLineEntry).ToList();
        Assert.DoesNotContain(under, e => e is RuleLineEntry { Rule: "riser" });
        Assert.Equal(["d3", "d4"], under.OfType<ListRowEntry>().Select(e => e.Row.Row.Id).Order());
        // the handrail, settled everywhere: its line complies, its two places counted
        var handrail = Assert.Single(under.OfType<RuleLineEntry>());
        Assert.Equal(("handrail", Verdict.Complies, "Handrail height 34 to 38 in", "2 places"), (handrail.Rule, handrail.Verdict, handrail.Name, handrail.PlacesWords));
    }

    [Fact]
    public void A_rule_whose_places_are_named_apart_is_named_by_what_they_share_never_one_place()
    {
        // review round 1 (P2): on the four-unit apartment, R-3a.side_yards needs review at "Side yard, narrower" and
        // "Side yard, wider" (its JSON): the line is "Side yard", never the narrower yard's name alone
        var node = JsonNode.Parse(File.ReadAllText(Path.Combine(UxAnswers.Here, "answers", "four_unit_apartment_check_answer.json"), Encoding.UTF8))!["result"]!.AsObject();
        var r = UxAnswers.Parse(node);
        var m = ResultViews.Build(r, CheckSetChoice.All);
        var open = TopicView.Of(m)!.Topics.Select(b => b.Key).ToHashSet();
        var entries = ResultViewList.Layout(m, ResultList.Place(UxAnswers.Model(r)), ResultsViewKind.Topics, open, null, null, false);
        var line = entries.OfType<RuleLineEntry>().Single(l => l.Rule == "R-3a.side_yards");
        Assert.Equal("Side yard", line.Name);
        Assert.Equal("2 places", line.PlacesWords);
    }

    [Fact]
    public void A_result_opened_from_the_selection_opens_its_rules_line_too()
    {
        // review round 2 (P1): the riser fails at d1 and d2, one line pinned and one in its topic, both folded: opening d1
        // (the selection strip, a question's way back) opens its topic and the line it is under, and d1 is listed
        var r = Answer();
        var m = ResultViews.Build(r, CheckSetChoice.All);
        var model = UxAnswers.Model(r) with { Views = m };
        var (view, keys) = ResultViewList.WayTo(m, ResultsViewKind.Topics, "d1");
        Assert.Equal(ResultsViewKind.Topics, view);
        Assert.Contains(keys, k => k.StartsWith("rule:", StringComparison.Ordinal));
        Assert.Contains(ResultViewList.Layout(m, ResultList.Place(model), ResultsViewKind.Topics, keys.ToHashSet(), null, null, false),
                        e => e is ListRowEntry { Row.Row.Id: "d1" });
        // every result of the hand-made answer, the four (the apartment's: ResultViewListTests.Every_result_can_be_reached_in_either_view)
        Assert.Equal(["d1", "d2", "d3", "w1"], ResultViewListTests.ReachedInTopics(model).Order());
        // under the settled fold: the handrail complies at h1 and h2 (one line there), the riser fails at d1 and complies at
        // d3 and d4 (its settled places their rows): each opened from the selection is listed
        var folded = Answer(
            Of("d1", "does_not_comply", "riser", "stairs_ramps_and_doors", "Run 1 · Stair riser at most 7 in (BCNYS 1011.5.2)"),
            Of("d3", "complies", "riser", "stairs_ramps_and_doors", "Run 3 · Stair riser at most 7 in (BCNYS 1011.5.2)"),
            Of("d4", "complies", "riser", "stairs_ramps_and_doors", "Run 4 · Stair riser at most 7 in (BCNYS 1011.5.2)"),
            Of("h1", "complies", "handrail", "stairs_ramps_and_doors", "Stair 1 · Handrail height 34 to 38 in"),
            Of("h2", "complies", "handrail", "stairs_ramps_and_doors", "Stair 2 · Handrail height 34 to 38 in"));
        var fm = ResultViews.Build(folded, CheckSetChoice.All);
        Assert.Contains(ResultViewList.WayTo(fm, ResultsViewKind.Topics, "h1").Keys, k => k.StartsWith("rule:", StringComparison.Ordinal));
        Assert.Equal(["d1", "d3", "d4", "h1", "h2"], ResultViewListTests.ReachedInTopics(UxAnswers.Model(folded) with { Views = fm }).Order());
    }
}
