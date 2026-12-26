using System.Net;
using System.Text;
using System.Text.Json;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>GOD-122 (Ben, 2026-12-21): the checker heads every answer with where it took the lot lines and the grade from
/// (<c>result.view.header</c>), and the add-in never read it. Its warnings now show as a thin banner at the top of the
/// pane and the head of the saved Summary, in the checker's words, only where they warn (a tax-map lot, a grade not set);
/// a surveyed lot and a grade read from the model show none. And the line saying the rules are drafts is gone from
/// everywhere it was (Details, Setup, the Summary, About). Each test fails if the header's lines are dropped again.</summary>
public sealed class AccuracyWarningsTests
{
    private static readonly WorkerAbout About = new("1.3", "gordium.site/1", new string('f', 64), new Dictionary<string, string>());
    private static readonly DateTime At = new(2026, 12, 21, 9, 30, 0);

    private static JsonElement Result(string lot, string grade) => JsonDocument.Parse(
        "{\"view\": {\"header\": {\"place\": \"R-3a\", \"lot\": " + JsonSerializer.Serialize(lot) + ", \"grade\": " + JsonSerializer.Serialize(grade) +
        ", \"actions\": [\"Pick survey lot lines…\", \"Set grade…\"]}}}").RootElement;

    private static ResultModel Apartment()
    {
        var path = MadeAnswers.Need("four_unit_apartment_check_answer.json");      // made, never skipped quietly (#578)
        var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
        var r = CheckResult.Parse(new WorkerAnswer(doc.RootElement.GetProperty("result").Clone(), About));
        return ResultRows.Build(r, "New Construction", [], null) with { Views = ResultViews.Build(r, CheckSetChoice.All) };
    }

    [Fact]
    public void A_tax_map_lot_and_a_grade_not_set_are_said_in_the_checkers_words_and_a_survey_and_spot_grades_are_not()
    {
        Assert.Equal(["Lot lines: tax map, approximate (±2'-0\")", "Grade: not set"],
                     AccuracyWarnings.Of(Result("Lot lines: tax map, approximate (±2'-0\")", "Grade: not set")));
        Assert.Empty(AccuracyWarnings.Of(Result("Lot lines: survey", "Grade: 6 spot grades (finished)")));
        Assert.Equal(["Grade: not set"], AccuracyWarnings.Of(Result("Lot lines: survey", "Grade: not set")));
        Assert.Equal(["Ground: assumed flat (elevation 0'-0\")"], AccuracyWarnings.Of(Result("Lot lines: survey", "Ground: assumed flat (elevation 0'-0\")")));
        Assert.Empty(AccuracyWarnings.Of(Result("", "")));
        // plain spot grades: today's ground, never the finished grade the code measures from (review round 1)
        Assert.Equal(["Grade: 3 spot grades (existing)"], AccuracyWarnings.Of(Result("Lot lines: survey", "Grade: 3 spot grades (existing)")));
        // zoning off: no lot measured (blank), the grade still said
        Assert.Equal(["Grade: not set"], AccuracyWarnings.Of(Result("", "Grade: not set")));
        // no header (an older checker, a refusal): nothing said, nothing thrown
        Assert.Empty(AccuracyWarnings.Of(JsonDocument.Parse("{\"view\": {}}").RootElement));
        Assert.Empty(AccuracyWarnings.Of(JsonDocument.Parse("{}").RootElement));
        // the Rhino commands beside them are never said
        Assert.DoesNotContain(AccuracyWarnings.Of(Result("Lot lines: tax map, approximate (±2'-0\")", "Grade: not set")), l => l.Contains('…'));
    }

    /// <summary>The real answer: the four-unit apartment's Revit request has a tax-map lot and no spot grades, and its
    /// header says both; the model reads them, the Summary prints them at its head, the pane draws them.</summary>
    [Fact]
    public void The_apartments_header_lines_reach_the_model_the_summary_and_the_pane()
    {
        var m = Apartment();
        Assert.Equal(["Lot lines: tax map, approximate (±2'-0\")", "Grade: not set"], m.Accuracy);
        // stale, the same lines (what the last check took them from)
        Assert.Equal(m.Accuracy, ResultRows.Stale(m, At).Accuracy);
        var html = ComplianceSummary.Html(m, "Four-unit apartment", At, At);
        Assert.Contains("<div id=\"accuracy\" class=\"accuracy\">" + string.Concat(m.Accuracy.Select(l => "<p>" + WebUtility.HtmlEncode(l) + "</p>")) + "</div>",
                        html, StringComparison.Ordinal);
        // at the head: after "Not a permit", before the verdict
        Assert.True(html.IndexOf("id=\"not-a-permit\"", StringComparison.Ordinal) < html.IndexOf("id=\"accuracy\"", StringComparison.Ordinal)
                    && html.IndexOf("id=\"accuracy\"", StringComparison.Ordinal) < html.IndexOf("id=\"state\"", StringComparison.Ordinal));
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsView.cs"), Encoding.UTF8);
        Assert.Contains("if (model.Accuracy.Count > 0)\n            summary.Children.Add(AccuracyBanner(model.Accuracy));", view, StringComparison.Ordinal);
        // a surveyed lot and the model's spot grades: no banner, no block in the Summary
        var calm = m with { Accuracy = [] };
        Assert.DoesNotContain("id=\"accuracy\"", ComplianceSummary.Html(calm, "Four-unit apartment", At, At), StringComparison.Ordinal);
    }

    /// <summary>GOD-122 orchestrator rounds 2-4: plain spot grades are today's ground, and the checker's "Set grade…" beside
    /// that line is Rhino's, so Revit says under it what plain spot grades mean (Gordium can't tell they're finished), in the
    /// banner and the Summary; the Ground from mark says the same. No other line gets it, and the banner's hover names plain
    /// spot grades only where a line says them.</summary>
    [Fact]
    public void An_existing_ground_line_says_what_plain_spot_grades_mean()
    {
        const string existing = "Grade: 3 spot grades (existing)";
        Assert.Equal(AccuracyWarnings.FinishedHowTo, AccuracyWarnings.HowTo(existing));
        Assert.Equal(AccuracyWarnings.FinishedHowTo, AccuracyWarnings.HowTo("Ground: 3 spot grades (existing)"));
        // what the architect can do in the add-in (round 3, F8; since GOD-218, #710 and #713: place finished spot grades, or
        // state plain ones finished); round 4, F13: stories the architect states don't wait on the ground
        Assert.Equal("These spot grades are the existing ground, so building height, and stories worked out from the ground, need review: " +
                     "choose Finished spot grades and place them (Project details, More facts, Lot and site).", AccuracyWarnings.FinishedHowTo);
        // plain spot grades not stated as finished (GOD-218's label): the line warns, with the two ways to settle it
        const string unstated = "Grade: 4 spot grades (not stated as finished)";
        Assert.True(AccuracyWarnings.Warns(unstated));
        Assert.Equal(AccuracyWarnings.UnstatedHowTo, AccuracyWarnings.HowTo(unstated));
        Assert.Equal("Gordium can't tell these spot grades are the finished ground, so building height, and stories worked out from the ground, " +
                     "need review: in Project details, answer \"" + SpotGrades.FinishedQuestion + "\" Yes, or choose Finished spot grades and place them.",
                     AccuracyWarnings.UnstatedHowTo);
        Assert.Equal(AccuracyWarnings.SpotsTip, AccuracyWarnings.TipOf([unstated]));
        foreach (var how in new[] { AccuracyWarnings.FinishedHowTo, AccuracyWarnings.UnstatedHowTo })
            Assert.DoesNotContain("can't place", how, StringComparison.Ordinal);      // #710: the add-in places them
        // round 4, F15: the hover names plain spot grades only where a line says them
        Assert.Equal(AccuracyWarnings.SpotsTip, AccuracyWarnings.TipOf([existing]));
        Assert.Equal(AccuracyWarnings.Tip, AccuracyWarnings.TipOf(["Lot lines: tax map, approximate (±2'-0\")"]));
        Assert.Equal(AccuracyWarnings.Tip, AccuracyWarnings.TipOf(["Grade: not set"]));
        Assert.DoesNotContain("spot grades", AccuracyWarnings.Tip, StringComparison.Ordinal);
        Assert.DoesNotContain("place Gordium's", AccuracyWarnings.FinishedHowTo, StringComparison.Ordinal);
        foreach (var other in new[] { "Grade: 6 spot grades (finished)", "Grade: not set", "Ground: assumed flat at the lowest floor",
                                      "Lot lines: tax map, approximate (±2'-0\")", "Lot lines: survey" })
            Assert.Null(AccuracyWarnings.HowTo(other));
        // the Summary says it under the line
        var m = Apartment() with { Accuracy = [existing] };
        var html = ComplianceSummary.Html(m, "Four-unit apartment", At, At);
        Assert.Contains("<p>" + WebUtility.HtmlEncode(existing) + "</p><p class=\"muted\">" + WebUtility.HtmlEncode(AccuracyWarnings.FinishedHowTo) + "</p>",
                        html, StringComparison.Ordinal);
        Assert.DoesNotContain(WebUtility.HtmlEncode(AccuracyWarnings.FinishedHowTo),
                              ComplianceSummary.Html(Apartment() with { Accuracy = ["Grade: not set"] }, "Four-unit apartment", At, At), StringComparison.Ordinal);
        // the pane's banner draws it under the line (the renders check it drawn: 40n)
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsView.cs"), Encoding.UTF8)
            .Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Contains("if (AccuracyWarnings.HowTo(line) is { } how)\n                words.Children.Add(", view, StringComparison.Ordinal);
        // the mark's words are GOD-218's (#710, #713): how to place them, and never that the add-in can't
        Assert.Contains("Place them from Gordium's Project details", Marks.GroundFrom.Description, StringComparison.Ordinal);
        Assert.DoesNotContain("can't place", Marks.GroundFrom.Description, StringComparison.Ordinal);
        // its Blank sentence narrowed as the banner is (rounds 4-5, F18; kept through the merge of #713): stories the architect
        // states don't wait on the ground
        Assert.Contains("Blank: no ground is sent, so building height, and stories worked out from the ground, need review " +
                        "(a Toposolid isn't read for zoning yet).", Marks.GroundFrom.Description, StringComparison.Ordinal);
        Assert.DoesNotContain("so building height and stories need review", Marks.GroundFrom.Description, StringComparison.Ordinal);
    }

    /// <summary>Ben, 2026-12-21: the sentence that the rules are drafts is said nowhere: not in Details, Setup, the saved
    /// Summary or About (the Summary's "Not a permit or an approval…" heading stays).</summary>
    [Fact]
    public void The_draft_sentence_is_said_nowhere()
    {
        var src = Path.Combine(Env.Repo, "apps", "revit_addin", "src");
        foreach (var file in Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)))
        {
            var text = File.ReadAllText(file, Encoding.UTF8);
            Assert.False(text.Contains("not yet reviewed by an architect", StringComparison.Ordinal), file);
            Assert.False(text.Contains("RulesDraft", StringComparison.Ordinal), file);
        }
        Assert.DoesNotContain("draft", AboutWords.Of("2027", "b1", "net10", "C:/log.txt"), StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("Built for Revit 2027\nRevit: 2027\nAdd-in build: b1", AboutWords.Of("2027", "b1", "net10", "C:/log.txt"), StringComparison.Ordinal);
        // GOD-123: About says the one Revit the add-in is built for, the same the add-in's csproj builds against, and the
        // install refuses any other (moved here from RulesDraftTests with RulesDraft)
        var csproj = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "Gordium.Revit.Addin.csproj"), Encoding.UTF8);
        Assert.Contains("<TargetFramework>net10.0-windows</TargetFramework>", csproj, StringComparison.Ordinal);
        Assert.Contains("<RevitVersion>2027</RevitVersion>", csproj, StringComparison.Ordinal);
        Assert.DoesNotContain("net8.0-windows</", csproj, StringComparison.Ordinal);
        // the ribbon's About shows these words (orchestrator round 2, F6: the pin went with RulesDraftTests)
        var commands = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "Commands.cs"), Encoding.UTF8);
        Assert.Contains("AboutWords.Of(revit, Trial.Build(), Trial.Runtime(), Trial.LogPath())", commands, StringComparison.Ordinal);
        var install = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "install_trial_addin.ps1"), Encoding.UTF8);
        Assert.Contains("if ($Revit -ne \"2027\") { throw \"Gordium requires Revit 2027", install, StringComparison.Ordinal);
        Assert.Contains("throw \"Gordium requires Revit 2027: no Revit 2027 (its RevitAPI.dll) under $autodesk, $what.", install, StringComparison.Ordinal);
        var html = ComplianceSummary.Html(Apartment(), "Four-unit apartment", At, At);
        foreach (var said in new[] { "Rules drafted", "draft rules", "Draft rulebook", "not yet reviewed" })
            Assert.DoesNotContain(said, html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(ComplianceSummary.NotAPermit, html, StringComparison.Ordinal);
    }
}
