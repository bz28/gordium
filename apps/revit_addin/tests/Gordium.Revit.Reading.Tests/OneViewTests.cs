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
        Assert.Equal([ResultsViewKind.Topics, ResultsViewKind.ByCode], ResultViewList.SwitchFor(hasSets: true));
        // an older worker sends no topics: What to fix and By code, as before
        Assert.Equal([ResultsViewKind.WhatToFix, ResultsViewKind.ByCode], ResultViewList.SwitchFor(hasSets: false));
        // a view remembered from before opens on what is offered
        Assert.Equal(ResultsViewKind.Topics, ResultViewList.Shown(ResultsViewKind.Chapters, hasSets: true));
        Assert.Equal(ResultsViewKind.Topics, ResultViewList.Shown(ResultsViewKind.WhatToFix, hasSets: true));
        Assert.Equal(ResultsViewKind.ByCode, ResultViewList.Shown(ResultsViewKind.ByCode, hasSets: true));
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
        Assert.Equal(["d1", "d2", "y1"], entries.Skip(2).TakeWhile(e => e is ListRowEntry).Cast<ListRowEntry>().Select(r => r.Row.Row.Id));
        // then the topics on, in order; the topics off folded into one line, saying what isn't reviewed, never a verdict
        Assert.Equal(["topic:stairs_ramps_and_doors", "topic:escape_windows"], entries.OfType<TopicEntry>().Select(t => t.Key));
        var off = Assert.Single(entries.OfType<OffTopicsEntry>());
        Assert.Equal("2 topics not shown", off.Words);
        // review round 1 of PR 5: height and wall in review (2 rules), paint not checked yet said apart (never "need
        // review"), and yard's fail said as listed above (it is, pinned), never "not reviewed here"
        Assert.Equal("Not reviewed here: 2 rules need review, 1 not checked yet · 1 rule fails, listed above", off.Sub);
        Assert.Equal("Not reviewed here: 3 rules need review", (off with { FailRules = 0, ReviewRules = 3, NotCheckedRules = 0 }).Sub);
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
}
