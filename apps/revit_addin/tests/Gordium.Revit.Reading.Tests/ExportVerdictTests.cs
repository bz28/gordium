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

    /// <summary>The pane's and the checker's (title, line) of one answer, the pane's line left out where Python gives
    /// none (nothing open: the workbook then says its own line by rule).</summary>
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
            // the checker's line is the pane's count line; empty only when nothing is open (its own line by rule then)
            if (py[1].Length > 0)
                Assert.Equal(pane.Line, py[1]);
            else
                Assert.Equal(0, r.Items.Count == 0 ? 0 : ResultViews.Build(r).Work.Open);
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
            UxAnswers.Item("a1", "not_applicable", reason: ""), UxAnswers.Item("c1", "complies"))));
        // only rules to check by hand left
        Same(Answer("needs_review", Asking(UxAnswers.Item("h1", "needs_review"), "confirm"), UxAnswers.Item("c1", "complies")));
        // an older checker: no asks at all
        Same(Answer("needs_review", UxAnswers.Item("x1", "needs_review"), UxAnswers.Item("x2", "needs_review")));
        // nothing open: complies, and not when only "doesn't apply" or the checker doesn't say so
        Same(Answer("complies", UxAnswers.Item("c1", "complies")));
        Same(Answer("complies", UxAnswers.Item("a1", "not_applicable", reason: "No mezzanine")));
        Same(Answer("needs_review", UxAnswers.Item("c1", "complies")));
        // the checker's "does not comply" with no failing row: never softened, by either
        Same(Answer("does_not_comply", UxAnswers.Item("c1", "complies")));
    }

    [Fact]
    public void On_the_apartment_the_workbook_says_the_panes_verdict_and_count_line()
    {
        var file = Path.Combine(UxAnswers.Here, "answers", "four_unit_apartment_check_answer.json");
        Same(JsonNode.Parse(File.ReadAllText(file, Encoding.UTF8))!["result"]!.AsObject());
    }
}
