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
    private static CheckResult Answer()
    {
        JsonObject[] items =
        [
            Of("d1", "does_not_comply", "riser", "stairs_ramps_and_doors", "Run 1 · Stair riser at most 7 in (BCNYS 1011.5.2)"),
            Of("d2", "does_not_comply", "riser", "stairs_ramps_and_doors", "Run 2 · Stair riser at most 7 in (BCNYS 1011.5.2)"),
            Of("d3", "complies", "riser", "stairs_ramps_and_doors", "Run 3 · Stair riser at most 7 in (BCNYS 1011.5.2)"),
            Of("w1", "needs_review", "width", "stairs_ramps_and_doors", "Door D4 · Door clear width at least 32 in"),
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
}
