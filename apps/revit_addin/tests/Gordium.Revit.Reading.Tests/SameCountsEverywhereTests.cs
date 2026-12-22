using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The same counts in the pane, the ribbon badge, the Summary and Excel (Ben, after the client-model eval of
/// 2026-12-08: the Residential Code's line said 128 rules in the pane and 73 in Excel; the Existing Building Code was
/// never named, its 118 rules under "Other results"; the verdict said "1 not checked yet" without saying what). Run on the
/// real permit models (test_data/permit_models, recorded in Revit), each at its Buffalo address as the add-in sends it
/// now, through the worker itself; every expected value is the answer's own items, never Gordium's words:
/// 1. every result sits under its own code book by name (the Existing Building Code's too), a place's zoning lines under
///    "Local zoning": "Other results" holds no result of a book the answer names;
/// 2. each book's line in Excel's Codes summary is the pane's line under that book, word for word (calmed as the
///    workbook says it), and the Summary prints the pane's;
/// 3. the verdict line is the export's and the Summary's, and names "Local zoning: not checked";
/// 4. the badge counts what the verdict line counts (each book named as not checked one open thing);
/// 5. the one tree's filter buttons and every book, chapter and section count add up to all of these (PaneTreeTests).</summary>
public sealed class SameCountsEverywhereTests
{
    private static readonly DateTime At = new(2026, 12, 8, 10, 0, 0);

    private static readonly (string Model, string Address)[] Models =
    [
        ("288_linwood_ave", "288 Linwood Ave, Buffalo, NY 14209"),
        ("365_connecticut", "365 Connecticut St, Buffalo, NY 14213"),
        ("385_rhode_island", "385 Rhode Island St, Buffalo, NY 14213"),
        ("422_auburn_ave", "422 Auburn Ave, Buffalo, NY 14213"),
    ];

    // the worker's answer to the recorded request, the address given as the add-in gives it now (no stand-in district),
    // and the workbook's lines of it (present.export_view, as check._report writes them)
    private const string Code = """
import json, sys
from design_checker.__main__ import answer
from design_checker import present
req = json.load(open(sys.argv[1], encoding="utf-8"))
req["facts"] = {**{k: v for k, v in req["facts"].items() if k not in ("jurisdiction", "zone")}, "address": sys.argv[2]}
got = answer(req)
assert got.get("ok"), got
view = got["result"]["view"]
out = present.export_view(view)
json.dump({"result": got["result"], "export_line": present.export_line(view),
           "verdict": present.verdict(view["items"], view.get("state")),
           "sections": {s["key"]: s["summary"] for s in out["sections"]}},
          open(sys.argv[3], "w", encoding="utf-8"), ensure_ascii=True)
""";

    private static readonly Dictionary<string, JsonObject> Answers = [];

    private static JsonObject Run(string model, string address)
    {
        lock (Answers)
        {
            if (Answers.TryGetValue(model, out var kept))
                return kept;
            var request = Path.Combine(Env.Repo, "test_data", "permit_models", model, "revit_request_after_setup.json");
            var file = Path.Combine(Path.GetTempPath(), $"gordium_same_counts_{Guid.NewGuid():N}.json");
            try
            {
                Env.RunCode(Code, request, address, file);
                return Answers[model] = JsonNode.Parse(File.ReadAllText(file, Encoding.UTF8))!.AsObject();
            }
            finally
            {
                File.Delete(file);
            }
        }
    }

    public static TheoryData<string, string> Each()
    {
        var data = new TheoryData<string, string>();
        foreach (var (m, a) in Models)
            data.Add(m, a);
        return data;
    }

    private static IEnumerable<ResultRow> RowsUnder(CodeNode n) => n.Rows.Concat(n.Children.SelectMany(RowsUnder));

    [Theory]
    [MemberData(nameof(Each))]
    public void Every_result_is_under_its_own_code_book_by_name_and_other_results_holds_none_of_a_known_book(string model, string address)
    {
        var got = Run(model, address);
        var r = UxAnswers.Parse(got["result"]!.AsObject());
        var views = ResultViews.Build(r, CheckSetChoice.All);
        var view = got["result"]!["view"]!;
        var books = view["code_books"]!.AsArray().ToDictionary(b => (string)b!["key"]!, b => (string)b!["title"]!, StringComparer.Ordinal);
        // each item's book, from the answer alone: its law's book, or (no law: a place's own line) the place's zoning
        var bookOf = view["items"]!.AsArray().ToDictionary(i => (string)i!["id"]!,
            i => (string?)i!["law_key"] is { } law ? books[law] : ResultViews.LocalZoningTitle, StringComparer.Ordinal);
        var under = views.Code.SelectMany(b => RowsUnder(b).Select(row => (Book: b.Title, row.Id))).ToList();
        // every result listed once, under its own book's name: "Other results" never holds one (EBCNYS's 118 rules were there)
        Assert.Equal(bookOf.Count, under.Select(u => u.Id).Distinct(StringComparer.Ordinal).Count());
        foreach (var (book, id) in under)
            Assert.True(bookOf[id] == book, $"{model}: {id} is under \"{book}\", not its own book \"{bookOf[id]}\"");
        Assert.DoesNotContain(views.Code, b => b.Title == ResultViews.Unplaced);
        // the Existing Building Code is named, holding every one of its results
        var ebc = books["new_york/new_york_state_existing_building"];
        Assert.Equal(bookOf.Where(b => b.Value == ebc).Select(b => b.Key).Order(StringComparer.Ordinal),
                     RowsUnder(Assert.Single(views.Code, b => b.Title == ebc)).Select(x => x.Id).Distinct().Order(StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Each))]
    public void The_pane_the_badge_the_summary_and_excel_say_the_same_counts(string model, string address)
    {
        var got = Run(model, address);
        var r = UxAnswers.Parse(got["result"]!.AsObject());
        var m = UxAnswers.Model(r) with { Views = ResultViews.Build(r, CheckSetChoice.All) };
        var verdict = CalmPane.Verdict(m, At);
        var mayComply = verdict.Title == CalmPane.ComplyTitle;
        var html = ComplianceSummary.Html(m, "Permit model", At, At);
        var books = got["result"]!["view"]!["code_books"]!.AsArray().ToDictionary(b => (string)b!["title"]!, b => (string)b!["key"]!, StringComparer.Ordinal);
        // the local zoning Gordium has no rulebook for: its own book in the pane, the zoning section in the workbook (review
        // round 1: its line said "1 rule not checked yet" beside the verdict's "Local zoning: not checked")
        books.TryAdd(ResultViews.LocalZoningTitle, "zoning");
        var sections = got["sections"]!.AsObject();
        // 2. each book with results: Excel's Codes summary line is the pane's line under that book; the Summary prints it
        var said = 0;
        foreach (var node in m.Views!.Code.Where(n => books.ContainsKey(n.Title) && RowsUnder(n).Any()))
        {
            Assert.Equal(CalmPane.Calmed(node.Line, mayComply), (string?)sections[books[node.Title]]);
            Assert.Contains(WebUtility.HtmlEncode(node.Line), html, StringComparison.Ordinal);
            said++;
        }
        Assert.True(said >= 3, $"{model}: {said} books compared");
        var zoning = Assert.Single(m.Views.Code, n => n.Title == ResultViews.LocalZoningTitle);
        Assert.StartsWith("Gordium has no zoning rulebook", zoning.Line, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"\b\d+ rules?\b", zoning.Line);                    // never counted as "1 rule not checked yet"
        // 3. the verdict: the export's and the Summary's, naming the local zoning it doesn't check
        var py = got["verdict"]!.AsArray();
        Assert.Equal(verdict.Title, (string?)py[0]);
        Assert.Equal(verdict.Line, (string?)py[1]);
        Assert.EndsWith(" · Local zoning: not checked", verdict.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("not checked yet", verdict.Line, StringComparison.Ordinal);
        Assert.Contains(WebUtility.HtmlEncode(CalmPane.Printed(verdict.Line)), html, StringComparison.Ordinal);
        Assert.StartsWith(verdict.Title + ": ", (string)got["export_line"]!, StringComparison.Ordinal);
        // 4. the badge: the verdict line's fails and rules waiting (on you and to check by hand)
        var badge = RibbonBadge.Of(m, At);
        int Said(string words) => System.Text.RegularExpressions.Regex.Match(verdict.Line, @"(\d+) (?:rules? )?" + words) is { Success: true } x
            ? int.Parse(x.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
        Assert.Equal(Said("fails?"), badge.Fails);
        // (a whole book not checked, said by its name, is one open thing, as a rule not checked yet is: RuleWork.Review)
        var named = System.Text.RegularExpressions.Regex.Matches(verdict.Line, ": not checked(?! yet)").Count;
        Assert.Equal(Said("needs? input") + Said("for architect review") + Said("not checked yet") + named, badge.Review);
        Assert.True(badge.Review > 0, model);
        // 5. the one tree (2026-12-14): every filter button, book, chapter and section count adds up to the verdict line,
        // the badge and each book's line (PaneTreeTests)
        PaneTreeTests.AssertAddsUp(m);
    }
}
