using System.Text.RegularExpressions;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>GOD-126's measurements, before its fixes (docs/decisions/2026-12-06_check_speed.md, "The Setup form's
/// clicks"): what the Windows trial and CI read. Source text: the add-in builds only with Revit, and the pane renders draw
/// only on Windows; these pin the names the trial's log and the CI job summary are read by.</summary>
public sealed class SetupTimingTests
{
    private static string Read(params string[] parts) =>
        File.ReadAllText(Path.Combine([Env.Repo, .. parts])).Replace("\r\n", "\n", StringComparison.Ordinal);

    private static string Addin(string file) => Read("apps", "revit_addin", "src", "Gordium.Revit.Addin", file);

    [Fact]
    public void Every_redraw_of_the_setup_form_logs_how_long_it_took_and_what_asked_for_it()
    {
        var flow = Addin("SetupFlow.cs");
        Assert.Contains("private static void Redraw(string kind)", flow, StringComparison.Ordinal);
        Assert.Contains("[\"setup_click_ms\"] = Math.Round(clock.Elapsed.TotalMilliseconds, 1), [\"setup_action\"] = kind", flow, StringComparison.Ordinal);
        // timed from the start of the redraw, after its early return (no project shown: nothing drawn, nothing logged)
        var body = flow[flow.IndexOf("private static void Redraw(string kind)", StringComparison.Ordinal)..];
        body = body[..body.IndexOf("\n    }\n", StringComparison.Ordinal)];
        Assert.True(body.IndexOf("return;", StringComparison.Ordinal) < body.IndexOf("Stopwatch.StartNew()", StringComparison.Ordinal)
                    && body.IndexOf("Stopwatch.StartNew()", StringComparison.Ordinal) < body.IndexOf("ResultsPane.RedrawSetup(", StringComparison.Ordinal)
                    && body.IndexOf("ResultsPane.RedrawSetup(", StringComparison.Ordinal) < body.IndexOf("setup_click_ms", StringComparison.Ordinal),
                    body);
        // every caller names its action: a click's own (choose, pick, tick, page...) or the form's ("form": the checklist's "N more" fold, a list's page...)
        var kinds = Regex.Matches(flow, @"\bRedraw\(([^)]*)\)").Select(m => m.Groups[1].Value).ToList();
        Assert.True(kinds.Count >= 20, $"{kinds.Count} redraws");
        Assert.All(kinds, k => Assert.Matches("^(\"[a-z_]+\"|string kind)$", k));
        Assert.Contains("Choose: (mark, value) =>", flow, StringComparison.Ordinal);
        Assert.Contains("Redraw(\"choose\")", flow, StringComparison.Ordinal);
        Assert.Contains("Redraw: () => Redraw(\"form\")", flow, StringComparison.Ordinal);
        // the Setup pass's answer arriving (GOD-124, #607): its own action (the merge round of #622 and #607)
        Assert.Contains("Redraw(\"pass\");", flow, StringComparison.Ordinal);
        // a room's chip (GOD-76, #618): its press and a double click's putting back, each its own action (merge of #618)
        Assert.Contains("Open.Add(RoomChips.HeldKey(box.Id));\n            Redraw(\"chip\");", flow, StringComparison.Ordinal);
        Assert.Contains("_chipBefore = null;\n            Redraw(\"chip_back\");", flow, StringComparison.Ordinal);
    }

    /// <summary>Review round 2 of #622 (P3): a redraw asked for while the form isn't shown (the Results tab, the place's
    /// options or the lookup arriving later) drew nothing, yet logged a setup_click_ms. Logged only when the form was
    /// drawn. Fails on revert.</summary>
    [Fact]
    public void A_redraw_that_drew_nothing_logs_no_time()
    {
        var view = Addin("ResultsView.cs");
        Assert.Contains("internal bool RedrawSetup(SetupScreen screen, SetupDraft draft, SetupHandlers handlers, string? notice, HashSet<string> open, bool force = false)\n    {\n        if (_setupScroll is null || !force && !ShowsSetup)\n            return false;", view, StringComparison.Ordinal);
        Assert.Contains("_view?.RedrawSetup(screen, draft, handlers, notice, open) == true;", Addin("ResultsPane.cs"), StringComparison.Ordinal);
        var flow = Addin("SetupFlow.cs");
        Assert.Contains("var drew = ResultsPane.RedrawSetup(_shown, Draft, Handlers, _notice, Open);", flow, StringComparison.Ordinal);
        Assert.Contains("if (drew)", flow, StringComparison.Ordinal);
        Assert.Contains("if (ResultsPane.RedrawSetup(screen, Draft, Handlers, null, Open))\n                Log(new() { [\"setup_click_ms\"]", flow, StringComparison.Ordinal);
    }

    /// <summary>Review of #622 (P3): the doc said every redraw of the form logs setup_click_ms, but the form shown anew
    /// (opened, resumed, its facts read again after a write or a Revit edit, a Save whose check isn't sent) and Save's own
    /// redraw logged nothing; GOD-50's redraw after a Revit edit among them. Each logs now, with its own action. Fails on
    /// revert.</summary>
    [Fact]
    public void Every_way_the_form_is_drawn_anew_logs_its_time_too()
    {
        var flow = Addin("SetupFlow.cs");
        var at = flow.IndexOf("private static void ShowKept(", StringComparison.Ordinal);
        // one summary over it, the notice's rule and the timing's together (review round 6 of #622: two summaries)
        var comment = flow[(flow.LastIndexOf("\n\n", at, StringComparison.Ordinal) + 2)..at];
        Assert.Single(Regex.Matches(comment, @"/// <summary>"));
        Assert.Contains("SetupNotice.Keep", comment, StringComparison.Ordinal);
        Assert.Contains("<paramref name=\"kind\"/>: what asked for it", comment, StringComparison.Ordinal);
        var kept = flow[at..];
        kept = kept[..kept.IndexOf("\n    }\n", StringComparison.Ordinal)];
        Assert.True(kept.IndexOf("Stopwatch.StartNew()", StringComparison.Ordinal) < kept.IndexOf("ResultsPane.ShowSetup(", StringComparison.Ordinal)
                    && kept.IndexOf("ResultsPane.ShowSetup(", StringComparison.Ordinal) < kept.IndexOf("[\"setup_action\"] = kind", StringComparison.Ordinal), kept);
        var calls = Regex.Matches(flow, @"\bShowKept\(ui, [^;]*\);").Select(m => m.Value).ToList();
        Assert.Equal(4, calls.Count);
        foreach (var kind in new[] { "\"open\"", "\"resume\"", "\"read\"", "\"not_sent\"" })
            Assert.Contains(calls, c => c.Contains(kind, StringComparison.Ordinal));
        Assert.Contains("if (ResultsPane.RedrawSetup(screen, Draft, Handlers, null, Open))\n                Log(new() { [\"setup_click_ms\"] = Math.Round(clock.Elapsed.TotalMilliseconds, 1), [\"setup_action\"] = \"save\" });", flow, StringComparison.Ordinal);
        var doc = Read("docs", "decisions", "2026-12-06_check_speed.md");
        Assert.Contains("`read` (its facts read again after a write or a Revit edit", doc, StringComparison.Ordinal);
    }

    [Fact]
    public void Ci_times_the_setup_forms_clicks_for_both_apartments_and_shows_the_table()
    {
        var timing = Read("apps", "revit_addin", "tools", "pane_renders", "Timing.cs");
        Assert.Contains("[\"answer\", \"facts\", \"form_elements\", \"screen_build_ms\", \"first_draw_ms\", \"yes_no_ms\", \"menu_open_ms\", \"menu_choice_ms\",\n"
                        + "         \"fold_open_ms\", \"fold_close_ms\", \"search_key_ms\"]", timing, StringComparison.Ordinal);
        Assert.Contains("new[] { \"four_unit_apartment_check_answer.json\", \"twelve_unit_apartment_check_answer.json\" }", timing, StringComparison.Ordinal);
        Assert.Contains("\"setup_timing.tsv\"", timing, StringComparison.Ordinal);
        // through the form's own handlers, each redraw the whole form made anew as SetupFlow's Redraw makes it
        Assert.Contains("void Redraw() => view.RedrawSetup(build(draft), draft, h!, null, open);", timing, StringComparison.Ordinal);
        Assert.Contains("Setup(output, answers, options, model, sides);", timing, StringComparison.Ordinal);
        // an answer is always a change and is timed only when it took (the draft changed and a new form drawn), else n/a:
        // the No | Yes switch clicked on a side not selected (GOD-54's switch, from main's #617: it replaced the toggle
        // this pinned by its key), the menu's choice one it doesn't show, never a no-op's time
        Assert.Contains("return changes > before && !ReferenceEquals(Form(), form) ? t : double.NaN;", timing, StringComparison.Ordinal);
        Assert.Contains("var side = Switches.Sides(row).Last(t => t.IsChecked != true);", timing, StringComparison.Ordinal);
        Assert.Contains("times[2] = Answered(() => Switches.Click(side));", timing, StringComparison.Ordinal);
        Assert.Contains("times[2] = Answered(", timing, StringComparison.Ordinal);
        Assert.Contains("i.IsEnabled && !Equals(i.Tag, AnswerSwitch.ClearTag) && i.FontWeight != FontWeights.SemiBold", timing, StringComparison.Ordinal);
        Assert.Contains("times[4] = Answered(", timing, StringComparison.Ordinal);
        var workflow = Read(".github", "workflows", "pane_renders.yml");
        Assert.Contains("cat \"../../$RENDERS/setup_timing.tsv\"", workflow, StringComparison.Ordinal);
        Assert.Contains(">> \"$GITHUB_STEP_SUMMARY\"", workflow[workflow.IndexOf("setup_timing.tsv", StringComparison.Ordinal)..], StringComparison.Ordinal);
    }
}
