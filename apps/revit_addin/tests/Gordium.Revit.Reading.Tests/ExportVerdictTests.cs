using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The calm pane's safety rule 4 (docs/decisions/2026-12-07_calm_pane.md): the Excel export, written by the
/// checker in Python before the add-in sees the answer, says the pane's verdict and count line in the same words. The
/// checker's own copy of the count (design_checker.present.verdict) is run on the same answers as the pane's
/// (CalmPane.Verdict): the four-unit apartment's real answer, and small answers made to hit each edge both copies must
/// agree on (an ask of a kind not known, a mark of a building fact, a law that didn't run, a "doesn't apply" without
/// its reason, an older checker with no asks).</summary>
public sealed class ExportVerdictTests
{
    private static readonly DateTime At = new(2026, 12, 7, 13, 11, 0);

    private const string Code = """
import json, sys
sys.path.insert(0, "packages/design_checker")
from design_checker import present
view = json.load(open(sys.argv[1], encoding="utf-8"))["result"]["view"]
print(json.dumps(present.verdict(view["items"], view.get("state")), ensure_ascii=True))
""";

    /// <summary>The pane's and the checker's (title, line) of one answer, the same words.</summary>
    private static void Same(JsonObject answer)
    {
        var file = Path.Combine(Path.GetTempPath(), $"gordium_verdict_{Guid.NewGuid():N}.json");
        File.WriteAllText(file, new JsonObject { ["result"] = answer.DeepClone() }.ToJsonString(), new UTF8Encoding(false));
        try
        {
            var py = JsonSerializer.Deserialize<string[]>(Env.RunCode(Code, file))!;
            var r = UxAnswers.Parse(answer);
            var pane = CalmPane.Verdict(UxAnswers.Model(r) with { Views = ResultViews.Build(r, CheckSetChoice.All) }, At);
            Assert.Equal(pane.Title, py[0]);
            // the checker's line is the pane's line, word for word, under every verdict, Complies included (review round
            // 3 of PR C: under Complies the workbook said its own line by law, with places and without the caveat)
            Assert.Equal(pane.Line, py[1]);
        }
        finally
        {
            File.Delete(file);
        }
    }

    private static JsonObject Asking(JsonObject item, string kind, string? field = null)
    {
        var ask = new JsonObject { ["kind"] = kind, ["key"] = kind + ":" + item["id"], ["headline"] = kind + " " + item["id"], ["why"] = "w", ["elements"] = new JsonArray() };
        if (field is not null)
            ask["field"] = field;
        item["asks"] = new JsonArray(ask);
        return item;
    }

    private static JsonObject Rule(JsonObject item, string rule)
    {
        item["rule"] = rule;
        return item;
    }

    private static JsonObject Answer(string state, params JsonObject[] items)
    {
        var groups = items.GroupBy(i => (string)i["status"]! switch { "does_not_comply" => "fails", "complies" or "not_applicable" => "complies", _ => "review" })
                          .Select(g => UxAnswers.Group(g.Key, [.. g.Select(i => (string)i["id"]!)])).ToArray();
        return new JsonObject
        {
            ["view"] = new JsonObject
            {
                ["items"] = new JsonArray(items.Select(i => (JsonNode)i).ToArray()), ["summary"] = "s", ["state"] = state,
                ["groups"] = new JsonArray(groups.Select(g => (JsonNode)g).ToArray()),
            },
            ["report_error"] = null,
        };
    }

    [Fact]
    public void The_checker_and_the_pane_say_the_same_verdict_on_each_edge()
    {
        var waiting = UxAnswers.Item("egress.waiting", "not_checked");
        waiting["law_key"] = "egress";
        Same(Answer("does_not_comply",
            Rule(UxAnswers.Item("f1", "does_not_comply"), "F"), Rule(UxAnswers.Item("f2", "does_not_comply"), "F"),
            Asking(UxAnswers.Item("q1", "needs_review"), "mark", "building.exterior_exit_stairways"),
            Asking(UxAnswers.Item("m1", "needs_review"), "mark", "door_hardware"),
            Asking(UxAnswers.Item("s1", "needs_review"), "survey"),
            Rule(Asking(UxAnswers.Item("h1", "needs_review"), "confirm"), "H"), Rule(Asking(UxAnswers.Item("h2", "needs_review"), "confirm"), "H"),
            Asking(UxAnswers.Item("d1", "needs_review"), "no_such_kind"),
            UxAnswers.Item("r1", "needs_review"),
            UxAnswers.Item("n1", "not_checked"), waiting,
            UxAnswers.Item("a1", "not_applicable", reason: ""), UxAnswers.Item("c1", "complies")));
        // only rules to check by hand left
        Same(Answer("needs_review", Asking(UxAnswers.Item("h1", "needs_review"), "confirm"), UxAnswers.Item("c1", "complies")));
        // an older checker: no asks at all
        Same(Answer("needs_review", UxAnswers.Item("x1", "needs_review"), UxAnswers.Item("x2", "needs_review")));
        // nothing open: complies, and not when only "doesn't apply" or the checker doesn't say so
        Same(Answer("complies", UxAnswers.Item("c1", "complies")));
        // Complies over many places, met as stated and doesn't apply: the settled count and the caveat, word for word
        // (review round 3 of PR C)
        Same(Answer("complies", Rule(UxAnswers.Item("c1", "complies"), "r1"), Rule(UxAnswers.Item("c2", "complies"), "r1"),
                    Rule(UxAnswers.Item("c3", "complies"), "r2"), Rule(UxAnswers.Item("m1", "met_as_stated", reason: "stated"), "r3"),
                    Rule(UxAnswers.Item("n1", "not_applicable", reason: "no stair"), "r4"),
                    Rule(UxAnswers.Item("n2", "not_applicable", reason: "no lift"), "r5")));
        // (an answer saying "complies" with no complying row is refused before the pane sees it: Answers.cs, review round
        // 2 of PR C; so these are the checker's needs_review with nothing open, said NotWhole by both)
        Same(Answer("needs_review", UxAnswers.Item("a1", "not_applicable", reason: "No mezzanine")));
        Same(Answer("needs_review", UxAnswers.Item("c1", "complies")));
        // the checker's "does not comply" with no failing row: never softened, by either
        Same(Answer("does_not_comply", UxAnswers.Item("c1", "complies")));
        // nothing open but no pass: only "met as stated" with its reason (no rule complies)
        Same(Answer("needs_review", UxAnswers.Item("m1", "met_as_stated", reason: "As you stated")));
        // review round 1 of PR C: the edges both copies read the same way, pinned
        // a status word not known and "met as stated" without its reason: needs review
        Same(Answer("needs_review", UxAnswers.Item("u1", "no_such_status"), UxAnswers.Item("m1", "met_as_stated", reason: ""), UxAnswers.Item("c1", "complies")));
        // an ask without its headline: no ask (an older checker's review then)
        var bare = Asking(UxAnswers.Item("b1", "needs_review"), "survey");
        bare["asks"]![0]!.AsObject().Remove("headline");
        Same(Answer("needs_review", bare, Asking(UxAnswers.Item("s1", "needs_review"), "survey"), UxAnswers.Item("c1", "complies")));
        // a mark on a project fact: a question to answer
        Same(Answer("needs_review", Asking(UxAnswers.Item("q1", "needs_review"), "mark", "facts.lot_surveyed"), UxAnswers.Item("c1", "complies")));
        // the worker's "—" for a rule is no rule: each item its own, and a law's waiting line with it still a law that didn't run
        var dashWaiting = Rule(UxAnswers.Item("egress.waiting", "not_checked"), "—");
        dashWaiting["law_key"] = "egress";
        Same(Answer("needs_review", Rule(UxAnswers.Item("d1", "needs_review"), "—"), Rule(UxAnswers.Item("d2", "needs_review"), "—"), dashWaiting,
                    UxAnswers.Item("c1", "complies")));
    }

    /// <summary>Review round 2 of PR C: "complies" as a count, first in a line ("12 rules comply") or after it ("· 13
    /// comply"), is said as meeting the code under any verdict but Complies; "does not comply" is left as it is.</summary>
    [Fact]
    public void A_count_of_rules_that_comply_is_no_pass_word_under_needs_review()
    {
        Assert.Equal("12 rules meet the code · 2 don't apply", CalmPane.Calmed("12 rules comply · 2 don't apply", mayComply: false));
        Assert.Equal("1 needs review · 13 meet the code", CalmPane.Calmed("1 needs review · 13 comply", mayComply: false));
        Assert.Equal("The design does not comply", CalmPane.Calmed("The design does not comply", mayComply: false));
        Assert.Equal("12 rules comply · 2 don't apply", CalmPane.Calmed("12 rules comply · 2 don't apply", mayComply: true));
        // the live eval's U8: the split of the rules in review is said as rules, never beside the line's "434 to do" as
        // a second count of the same things
        Assert.Equal("970 rules (2247 places) need review: 421 rules need something from you and 549 rules are for architect review. 332 of the 421 wait on the questions inside each topic.",
                     CalmPane.Calmed("Nothing fails yet. 970 rules (2247 places) need review: 421 need something from you and 549 are for you to confirm against the code. 332 of the 421 wait on the questions inside each topic.", mayComply: false));
        Assert.Equal("2 rules need review: 1 rule needs something from you and 1 rule is for architect review.",
                     CalmPane.Calmed("Nothing fails yet. 2 rules need review: 1 needs something from you and 1 is for you to confirm against the code.", mayComply: false));
    }

    /// <summary>The client-model eval of 2026-12-07: the export's dialog read "Gordium - Gordium" (Revit puts the add-in's
    /// name before a dialog's title). The Summary's and the export's dialogs are titled by what they are.</summary>
    [Fact]
    public void The_exports_dialogs_never_read_gordium_twice()
    {
        var src = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "PaneExtras.cs"));
        Assert.DoesNotContain("TaskDialog.Show(\"Gordium\"", src, StringComparison.Ordinal);
        Assert.DoesNotContain("TaskDialog(\"Gordium\")", src, StringComparison.Ordinal);
        Assert.Contains("TaskDialog(ExportTitle)", src, StringComparison.Ordinal);
    }

    [Fact]
    public void On_the_apartment_the_workbook_says_the_panes_verdict_and_count_line()
    {
        var file = Path.Combine(UxAnswers.Here, "answers", "four_unit_apartment_check_answer.json");
        Same(JsonNode.Parse(File.ReadAllText(file, Encoding.UTF8))!["result"]!.AsObject());
    }

    /// <summary>GOD-7 (Ben, 2026-12-07): no phase anywhere, the exports included. Whatever an older build kept on Project
    /// Information (a phase, a topic turned off), the project's choice is every topic (CheckFirst.Kept): the Summary is
    /// the whole check's, never "Partial check: Design development", and the foot says every topic.</summary>
    [Theory]
    [InlineData("preset=design_development")]
    [InlineData("preset=schematic_design")]
    [InlineData("off=zoning")]
    [InlineData("names=design_development:DD")]
    public void No_phase_kept_by_an_older_build_reaches_the_summary_or_the_foot(string kept)
    {
        var file = Path.Combine(UxAnswers.Here, "answers", "four_unit_apartment_check_answer.json");
        var r = UxAnswers.Parse(JsonNode.Parse(File.ReadAllText(file, Encoding.UTF8))!["result"]!.AsObject());
        var at = new DateTime(2026, 12, 7, 13, 11, 0);
        var whole = UxAnswers.Model(r) with { Views = ResultViews.Build(r, CheckSetChoice.All) };
        var read = UxAnswers.Model(r) with { Views = ResultViews.Build(r, CheckFirst.Kept(kept)) };
        var html = ComplianceSummary.Html(read, "Four-unit apartment", at, at);
        Assert.Equal(ComplianceSummary.Html(whole, "Four-unit apartment", at, at), html);
        Assert.DoesNotContain("Partial check", html, StringComparison.Ordinal);
        // (a phase's name as a stamp: "Construction documents" alone is also a Building Code section's title, 907.1.1)
        foreach (var phase in new[] { "Design development", "Schematic design", "Construction documents" })
            Assert.DoesNotContain("Partial check: " + phase, html, StringComparison.Ordinal);
        Assert.DoesNotContain("Design development", html, StringComparison.Ordinal);
        Assert.Equal("", PaneWords.ExportLabel(read.Views!.Sets!, stale: false));
        Assert.Equal("Summary and Excel list every topic.", PaneWords.ExportWords(read.Views.Sets!, stale: false));
    }

    /// <summary>Review round 2 of the calm exports (GOD-7): the one partial check left, "Check zoning only" (some of the
    /// five facts blank), is stamped so on the Summary, never Complies and never a phase's name.</summary>
    [Fact]
    public void A_zoning_only_check_is_stamped_partial_zoning_only_never_complies_and_names_no_phase()
    {
        var file = Path.Combine(UxAnswers.Here, "answers", "four_unit_apartment_check_answer.json");
        var r = UxAnswers.Parse(JsonNode.Parse(File.ReadAllText(file, Encoding.UTF8))!["result"]!.AsObject());
        var at = new DateTime(2026, 12, 7, 13, 11, 0);
        var catalog = ResultViews.Build(r, CheckSetChoice.All).Sets!.Catalog;
        var zoning = UxAnswers.Model(r) with { Views = ResultViews.Build(r, CheckSetChoice.All.Only(FiveFacts.ZoningSet, catalog)) };
        var html = ComplianceSummary.Html(zoning, "Four-unit apartment", at, at);
        Assert.Contains("Partial check: Zoning only", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<p id=\"state\"><b>Complies</b></p>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<p id=\"state\"><b>Partial check</b></p>", html, StringComparison.Ordinal);
        foreach (var phase in new[] { "Design development", "Schematic design", "Construction documents" })
            Assert.DoesNotContain("Partial check: " + phase, html, StringComparison.Ordinal);
        Assert.DoesNotContain("Design development", html, StringComparison.Ordinal);
    }
}
