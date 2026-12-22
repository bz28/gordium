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
    }

    [Fact]
    public void The_pane_logs_when_it_is_shown_and_when_the_keyboard_comes_back_to_it()
    {
        var pane = Addin("ResultsPane.cs");
        Assert.Contains("data.FrameworkElement = View();\n        Activations(View());", pane, StringComparison.Ordinal);
        Assert.Contains("pane.IsVisibleChanged += ", pane, StringComparison.Ordinal);
        Assert.Contains("pane.LostKeyboardFocus += ", pane, StringComparison.Ordinal);
        Assert.Contains("pane.GotKeyboardFocus += ", pane, StringComparison.Ordinal);
        Assert.Contains("[\"setup_pane_activated\"] = DateTimeOffset.Now.ToString(\"o\")", pane, StringComparison.Ordinal);
        // a redraw's own blip of focus is no switch back: only a second or more away is logged
        Assert.Contains("if (away is null or >= 1)", pane, StringComparison.Ordinal);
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
        // the toggle pressed on the side it doesn't show, the menu's choice one it doesn't show, never a no-op's time
        Assert.Contains("return changes > before && !ReferenceEquals(Form(), form) ? t : double.NaN;", timing, StringComparison.Ordinal);
        Assert.Contains("GetItemStatus(toggle) == YesNoToggle.Words(ToggleFace.Yes) ? Key.N : Key.Y;", timing, StringComparison.Ordinal);
        Assert.Contains("times[2] = Answered(", timing, StringComparison.Ordinal);
        Assert.Contains("i.IsEnabled && !Equals(i.Tag, AnswerSwitch.ClearTag) && i.FontWeight != FontWeights.SemiBold", timing, StringComparison.Ordinal);
        Assert.Contains("times[4] = Answered(", timing, StringComparison.Ordinal);
        var workflow = Read(".github", "workflows", "pane_renders.yml");
        Assert.Contains("cat \"../../$RENDERS/setup_timing.tsv\"", workflow, StringComparison.Ordinal);
        Assert.Contains(">> \"$GITHUB_STEP_SUMMARY\"", workflow[workflow.IndexOf("setup_timing.tsv", StringComparison.Ordinal)..], StringComparison.Ordinal);
    }
}
