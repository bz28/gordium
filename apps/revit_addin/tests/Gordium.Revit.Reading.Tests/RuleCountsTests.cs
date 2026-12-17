using System.Text;
using System.Text.Json.Nodes;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>One unit on screen (Ben's decision 5 of 2026-12-06: count rules, not places, everywhere on screen; "2 rules
/// fail (3 places)"). Every count the pane says is of rules, each rule once at its worst place, so a rule that fails
/// anywhere is counted as failing and never as complying. Pinned on a small answer counted by hand, and on the four-unit
/// apartment's real answer counted here from its JSON, independently of the pane's code (the rule of each item and its
/// status word, nothing else).</summary>
public sealed class RuleCountsTests
{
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

    private static JsonObject Of(string id, string status, string rule, string set)
    {
        var item = UxAnswers.Item(id, status);
        item["rule"] = rule;
        item["check_set"] = set;
        return item;
    }

    /// <summary>Counted by hand. Stairs: rule "riser" fails at d1 and d2 and complies at d3 (1 rule fails, 2 places);
    /// rule "width" needs review at w1 and w2 (1 rule in review, 2 places); rule "rail" complies at r1. Escape windows:
    /// rule "sill" needs review at s1 and complies at s2 (in review, never complying); rule "net" complies at n1 and n2.
    /// Zoning: rule "yard" fails at y1 (1 rule fails, 1 place).</summary>
    private static CheckResult Answer() => Wrap(
        Of("d1", "does_not_comply", "riser", "stairs_ramps_and_doors"),
        Of("d2", "does_not_comply", "riser", "stairs_ramps_and_doors"),
        Of("d3", "complies", "riser", "stairs_ramps_and_doors"),
        Of("w1", "needs_review", "width", "stairs_ramps_and_doors"),
        Of("w2", "needs_review", "width", "stairs_ramps_and_doors"),
        Of("r1", "complies", "rail", "stairs_ramps_and_doors"),
        Of("s1", "needs_review", "sill", "escape_windows"),
        Of("s2", "complies", "sill", "escape_windows"),
        Of("n1", "complies", "net", "escape_windows"),
        Of("n2", "complies", "net", "escape_windows"),
        Of("y1", "does_not_comply", "yard", "zoning"));

    private static CheckResult Wrap(params JsonObject[] items)
    {
        var groups = items.GroupBy(i => (string)i["status"]! switch { "does_not_comply" => "fails", "complies" or "not_applicable" => "complies", _ => "review" })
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
    public void Each_rule_is_counted_once_at_its_worst_place_never_as_complying()
    {
        var rows = Answer().Items.Select(ResultRows.Row).ToList();
        var t = RuleCounts.Of(rows);
        // 6 rules: riser and yard fail (3 places), width and sill need review (3 places), rail and net comply (3 places)
        Assert.Equal([(Verdict.DoesNotComply, 2, 3), (Verdict.NeedsReview, 2, 3), (Verdict.Complies, 2, 3)],
                     t.Select(x => (x.Verdict, x.Rules, x.Places)));
        Assert.Equal(6, t.Sum(x => x.Rules));
        Assert.Equal("2 rules fail · 2 need review · 2 comply", ResultViews.Summary(rows));
        Assert.Equal("2 rules failed · 2 needed review · 2 complied", ResultViews.SummaryPast(rows));
    }

    [Fact]
    public void The_headline_says_rules_with_their_places_in_brackets()
    {
        var all = ResultViews.Build(Answer(), CheckSetChoice.All);
        Assert.StartsWith("2 rules fail (3 places). Fix them first; 2 rules (3 places) also need review.", all.Headline, StringComparison.Ordinal);
        Assert.Equal("2 rules fail · 2 need review · 2 comply", all.Summary);
        // the same words when every rule is one place: no brackets
        Assert.Equal("1 rule fails. Fix it first.", ResultViews.Headline([(Verdict.DoesNotComply, "a")]));
        Assert.Equal("1 rule fails (2 places). Fix it first.", ResultViews.Headline([(Verdict.DoesNotComply, "a"), (Verdict.DoesNotComply, "a")]));
    }

    [Fact]
    public void Topics_badges_and_the_first_card_count_rules()
    {
        var views = ResultViews.Build(Answer(), CheckSetChoice.All.Pick("design_development"));
        var topics = TopicView.Of(views)!;
        var stairs = topics.Topics.Single(b => b.Set?.Key == "stairs_ramps_and_doors");
        Assert.Equal((1, 2, 1), (stairs.Fails, stairs.FailPlaces, stairs.Review));
        Assert.Equal("1 rule fails (2 places) · 1 in review", stairs.Badge(stale: false));   // all that is open, by rule
        var windows = topics.Topics.Single(b => b.Set?.Key == "escape_windows");
        Assert.Equal((0, 1), (windows.Fails, windows.Review));
        Assert.Equal("1 rule in review", windows.Badge(stale: false));
        // zoning is off in design development: its one rule failing is listed and counted, the rest not shown by rule
        var zoning = topics.Topics.Single(b => b.Set?.Key == "zoning");
        Assert.Equal("Off: 1 rule fails", zoning.Badge(stale: false));
        Assert.Equal("Still open: 2 failing rules, 2 rules in review", topics.StillOpen);
        // the first card's lines: the same rules
        var card = CheckFirst.Of(Answer(), CheckSetChoice.All.Pick("design_development"))!;
        var line = card.Applying.Single(l => l.Set.Key == "stairs_ramps_and_doors");
        Assert.Equal((3, 1), (line.Rules, line.Fails));
        Assert.Equal("1 rule fails (2 places)", line.FailsWords);
        Assert.Equal("1 rule fails, 1 needs review, 1 complies", line.Reason);
        Assert.StartsWith("1 rule fails in a topic you haven't ticked (Zoning)", card.OffFailsWords, StringComparison.Ordinal);
    }

    [Fact]
    public void The_sets_turned_off_are_counted_by_rule()
    {
        var views = ResultViews.Build(Answer(), CheckSetChoice.All.Pick("schematic_design"));
        var sets = views.Sets!;
        // off: stairs (riser, width, rail) and escape windows (sill, net): 5 rules, riser failing among them
        Assert.Equal((5, 1), (sets.OffRules, sets.OffFailRules));
        Assert.Equal("4 more rules are in sets you haven't turned on.", sets.OffWords);
        Assert.Contains("Also shown, from sets turned off: 1 rule that fails (2 places) (Stairs, ramps and doors).", views.Headline, StringComparison.Ordinal);
        Assert.EndsWith(" · 4 in sets turned off", views.Summary, StringComparison.Ordinal);
    }

    /// <summary>Review round 1: what is settled counts only the rules settled everywhere, never a rule failing or in
    /// review elsewhere (riser fails at d1 and d2 and complies at d3; sill needs review at s1 and complies at s2): their
    /// settled places are said apart, never called rules that comply. Counted by hand.</summary>
    [Fact]
    public void What_is_settled_counts_only_rules_settled_everywhere()
    {
        var all = ResultViews.Build(Answer(), CheckSetChoice.All);
        // settled places d3 (riser), r1 (rail), s2 (sill), n1 and n2 (net): rail and net are settled everywhere
        Assert.Equal("Complies or doesn't apply · 2 rules (3 places), and 2 places of rules listed above",
                     all.Fix.Single(g => g.Kind == FixKind.Done).Title);
        // its "See" counts as its title does (review round 2)
        Assert.Equal("See 2 rules (3 places), and 2 places of rules listed above", all.Fix.Single(g => g.Kind == FixKind.Done).SeeWords);
        var topics = TopicView.Of(all)!;
        foreach (var (set, words) in new[] { ("stairs_ramps_and_doors", "+ 1 more rule complies, and 1 place of rules above"),
                                             ("escape_windows", "+ 1 more rule complies, and 1 place of rules above") })
        {
            var box = topics.Topics.Single(b => b.Set?.Key == set);
            var more = ResultViewList.Layout(all, [], ResultsViewKind.Topics, new HashSet<string> { box.Key }, null, null, false)
                                     .OfType<TopicMoreEntry>().Single();
            Assert.Equal(words, more.Words);
            // stale: no verdict, the same split (review round 3)
            Assert.Equal("+ 1 more, and 1 place of rules above, stale: run the check again",
                         ResultViewList.Layout(all, [], ResultsViewKind.Topics, new HashSet<string> { box.Key }, null, null, true)
                                       .OfType<TopicMoreEntry>().Single().Words);
            // every rule of the topic counted once: its fails, its rules in review and its rules settled everywhere
            Assert.Equal(RuleCounts.Rules(box.Rows.Concat(box.SettledRows)), box.Fails + box.Review + more.Count);
        }
    }

    /// <summary>Review round 11: the fold names each rule at its worst over the topic. By hand: rule "r" complies at a and
    /// is met as stated at b, both in stairs: 1 rule, met (as you stated), never "complies".</summary>
    [Fact]
    public void The_fold_names_each_rule_at_its_worst_never_complies_where_it_is_met()
    {
        var all = ResultViews.Build(Wrap(Of("a", "complies", "r", "stairs_ramps_and_doors"), Of("b", "met_as_stated", "r", "stairs_ramps_and_doors")),
                                    CheckSetChoice.All);
        var box = TopicView.Of(all)!.Topics.Single(t => t.Set?.Key == "stairs_ramps_and_doors");
        var more = ResultViewList.Layout(all, [], ResultsViewKind.Topics, new HashSet<string> { box.Key }, null, null, false)
                                 .OfType<TopicMoreEntry>().Single();
        Assert.Equal("+ 1 more rule met (as you stated)", more.Words);
    }

    /// <summary>Review round 2: a topic whose only settled place is of a rule that fails there says that place, never "+ 0
    /// more", stale or not. By hand: rule "riser" fails at d1 and complies at d2.</summary>
    [Fact]
    public void A_fold_of_only_another_rules_places_says_them_never_plus_zero()
    {
        var m = ResultViews.Build(Wrap(Of("d1", "does_not_comply", "riser", "stairs_ramps_and_doors"), Of("d2", "complies", "riser", "stairs_ramps_and_doors")),
                                  CheckSetChoice.All);
        var box = TopicView.Of(m)!.Topics.Single(b => b.Set?.Key == "stairs_ramps_and_doors");
        string Words(bool stale) => ResultViewList.Layout(m, [], ResultsViewKind.Topics, new HashSet<string> { box.Key }, null, null, stale)
                                                  .OfType<TopicMoreEntry>().Single().Words;
        Assert.Equal("+ 1 place of rules above", Words(false));
        Assert.Equal("+ 1 place of rules above, stale: run the check again", Words(true));
        // what is settled says the same, never "no rule" (review round 3)
        var done = m.Fix.Single(g => g.Kind == FixKind.Done);
        Assert.Equal("Complies or doesn't apply · 1 place of rules listed above", done.Title);
        Assert.Equal("See 1 place of rules listed above", done.SeeWords);
    }

    /// <summary>Review round 1: the bar the pane draws (by rule tallies) is never green while a rule is unsettled, and
    /// each slice says its rules and places.</summary>
    [Fact]
    public void The_bar_the_pane_draws_counts_rules_and_is_never_green_while_a_rule_is_unsettled()
    {
        var rows = Answer().Items.Select(ResultRows.Row).ToList();
        var bar = ProportionBar.Segments(RuleCounts.Of(rows), stale: false);
        Assert.Equal([(PanelStatus.Fails, 2), (PanelStatus.Review, 2), (PanelStatus.NotApplicable, 2)], bar.Select(b => (b.Status, b.Count)));
        Assert.Equal(["2 rules fail (3 places)", "2 rules need review (3 places)", "2 rules comply (3 places)"], bar.Select(b => b.Words));
        Assert.All(ProportionBar.Segments(RuleCounts.Of(rows), stale: true), b => Assert.Equal(PanelStatus.Stale, b.Status));
        // settled everywhere: green
        var settled = rows.Where(r => r.RuleKey is "rail" or "net").ToList();
        Assert.Equal([PanelStatus.Complies], ProportionBar.Segments(RuleCounts.Of(settled), stale: false).Select(b => b.Status));
    }

    /// <summary>Review round 4: one counting path. The bar and the summary lines take rules only (no overload counts a
    /// bare list of verdicts, each as a rule), and the renders' audit says each question's rules, as the pane does.</summary>
    [Fact]
    public void There_is_one_way_to_count_and_every_caller_uses_it()
    {
        Assert.All(typeof(ProportionBar).GetMethods().Where(m => m.Name == nameof(ProportionBar.Segments)),
                   m => Assert.Equal(typeof(IReadOnlyList<RuleTally>), m.GetParameters()[0].ParameterType));
        Assert.DoesNotContain(typeof(ResultViews).GetMethods().Where(m => m.Name is nameof(ResultViews.Summary) or nameof(ResultViews.SummaryPast)),
                              m => m.GetParameters()[0].ParameterType == typeof(IEnumerable<Verdict>));
        // one rule in 3 places: one rule that fails, its places in brackets
        Assert.Equal(["1 rule fails (3 places)"], ProportionBar.Segments(RuleCounts.Of([(Verdict.DoesNotComply, "a"), (Verdict.DoesNotComply, "a"),
                                                                                         (Verdict.DoesNotComply, "a")]), stale: false).Select(b => b.Words));
        var audit = File.ReadAllText(Path.Combine(Env.Repo, "apps/revit_addin/tools/pane_renders/Audit.cs"));
        Assert.Contains("ProjectQuestions.AskedBy(q.Rules)", audit, StringComparison.Ordinal);
        Assert.DoesNotContain("Affects(q.Affects)", audit, StringComparison.Ordinal);
    }

    [Fact]
    public void A_rows_section_is_never_said_twice()
    {
        var row = ResultRows.Row(UxAnswers.Parse(new JsonObject
        {
            ["view"] = new JsonObject { ["items"] = new JsonArray(UxAnswers.Item("a", "needs_review")), ["summary"] = "s", ["state"] = "needs_review",
                                        ["groups"] = new JsonArray(UxAnswers.Group("review", ["a"])) },
            ["report_error"] = null,
        }).Items[0]);
        Assert.Null(ResultList.SectionShown(row with { Name = "An escape opening in each sleeping room (BCNYS 1031.2)", Section = "1031.2" }));
        // another section's number containing it is no repeat: 1031.2 is still said under "… (BCNYS 1031.2.1)"
        Assert.Equal("1031.2", ResultList.SectionShown(row with { Name = "Sill height (BCNYS 1031.2.1)", Section = "1031.2" }));
        Assert.Equal("1031.2", ResultList.SectionShown(row with { Name = "Clear opening (BCNYS 11031.2)", Section = "1031.2" }));
        Assert.Equal("§ 325-8", ResultList.SectionShown(row with { Name = "Front yard depth", Section = "§ 325-8" }));
    }

    // ---- the four-unit apartment's real answer, counted here from its JSON ------------------------------------------

    private static readonly string Apartment = Path.Combine(UxAnswers.Here, "answers", "four_unit_apartment_check_answer.json");

    private static readonly string[] WorstFirst = ["does_not_comply", "needs_review", "not_checked", "met_as_stated", "complies", "not_applicable"];

    /// <summary>Each rule's worst status word, from the items alone (an item with no rule is its own).</summary>
    private static Dictionary<string, string> Worst(IEnumerable<JsonObject> items)
    {
        var worst = new Dictionary<string, string>();
        foreach (var i in items)
        {
            var rule = (string?)i["rule"] ?? (string)i["id"]!;
            var status = (string)i["status"]!;
            if (!worst.TryGetValue(rule, out var had) || Array.IndexOf(WorstFirst, status) < Array.IndexOf(WorstFirst, had))
                worst[rule] = status;
        }
        return worst;
    }

    [Fact]
    public void On_the_apartment_every_count_adds_up_to_its_rules()
    {
        var node = JsonNode.Parse(File.ReadAllText(Apartment, Encoding.UTF8))!["result"]!.AsObject();
        var items = node["view"]!["items"]!.AsArray().Select(i => i!.AsObject()).ToList();
        var r = UxAnswers.Parse(node);
        var all = ResultViews.Build(r, CheckSetChoice.All);
        var worst = Worst(items);
        // the summary line: each verdict's rules, counted from the JSON
        int Count(string s) => worst.Values.Count(v => v == s);
        var expected = new List<string>();
        foreach (var (s, one, many) in new[] { ("does_not_comply", "fails", "fail"), ("needs_review", "needs review", "need review"),
                                               ("not_checked", "not checked yet", "not checked yet"), ("met_as_stated", "met (as you stated)", "met (as you stated)"),
                                               ("complies", "complies", "comply"), ("not_applicable", "doesn't apply", "don't apply") })
            if (Count(s) is var n and > 0)
                expected.Add(expected.Count == 0 ? $"{n} {(n == 1 ? "rule" : "rules")} {(n == 1 ? one : many)}" : $"{n} {(n == 1 ? one : many)}");
        Assert.Equal(string.Join(" · ", expected), all.Summary);
        Assert.Equal(worst.Count, RuleCounts.Of(r.Items.Select(ResultRows.Row)).Sum(t => t.Rules));
        // the headline's count of rules in review and their places, from the JSON
        var reviewRules = worst.Count(w => w.Value == "needs_review");
        var reviewPlaces = items.Count(i => (string)i["status"]! == "needs_review" && worst[(string?)i["rule"] ?? (string)i["id"]!] == "needs_review");
        Assert.Contains($"{reviewRules} rules ({reviewPlaces} places) need review", all.Headline, StringComparison.Ordinal);
        // each topic's badge numbers, from the JSON
        var views = ResultViews.Build(r, CheckSetChoice.All);
        foreach (var box in TopicView.Of(views)!.Topics.Where(b => b.Set is not null))
        {
            var mine = Worst(items.Where(i => (string?)i["check_set"] == box.Set!.Key));
            Assert.Equal(mine.Count(w => w.Value == "does_not_comply"), box.Fails);
            Assert.Equal(mine.Count(w => w.Value is "needs_review" or "not_checked"), box.Review);
        }
    }
}
