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
        // the decision is PaneReturn's, a control a redraw took off the pane read as Detached (never a return)
        Assert.Contains("PresentationSource.FromDependencyObject(d) is null\n                    ? FocusFrom.Detached : FocusFrom.Outside;", pane, StringComparison.Ordinal);
        Assert.Contains("var (log, away) = PaneReturn.Decide(from, _left, DateTime.Now, _swapped);", pane, StringComparison.Ordinal);
        Assert.DoesNotContain("if (away is null or >= 1)", pane, StringComparison.Ordinal);
    }

    /// <summary>Review of #622 (P2): a Setup click's redraw swaps the form, the focus moves from the old control (now in
    /// no window) to its match in the new one, and that read as the architect coming back: a setup_pane_activated line
    /// before almost every setup_click_ms, burying GOD-50's real returns. Fails on revert (no such decision: the
    /// detached control with no departure logged).</summary>
    [Fact]
    public void A_redraws_own_focus_swap_is_never_logged_as_a_return_to_the_pane()
    {
        var now = new DateTime(2026, 12, 22, 14, 0, 0);
        Assert.Equal((false, (double?)null), PaneReturn.Decide(FocusFrom.Detached, null, now));
        Assert.Equal((false, (double?)null), PaneReturn.Decide(FocusFrom.Inside, null, now));
        Assert.Equal((true, (double?)2), PaneReturn.Decide(FocusFrom.Detached, now.AddSeconds(-2), now));
        Assert.Equal((true, (double?)2), PaneReturn.Decide(FocusFrom.Outside, now.AddSeconds(-2), now));
        Assert.Equal((true, (double?)null), PaneReturn.Decide(FocusFrom.Outside, null, now));      // back from Revit, unseen leaving
        Assert.False(PaneReturn.Decide(FocusFrom.Outside, now.AddSeconds(-0.4), now).Log);         // a menu's choice: no switch
    }

    /// <summary>Review round 2 of #622 (P2): a page changed, the footer swapped, or the form shown anew with nothing
    /// focused in it: the control with the keyboard is taken off the pane, WPF moves the keyboard out, and the leaving,
    /// routed through the detached control, never reaches the pane. The next click inside came from outside with no
    /// leaving seen, and logged a return from nowhere. The keyboard leaving with its last control detached and no leaving
    /// seen is a swap, and the return after it no return. Fails on revert (no swap: the click after it logged).</summary>
    [Fact]
    public void The_keyboard_put_out_of_the_pane_by_a_swap_is_never_a_return()
    {
        var now = new DateTime(2026, 12, 22, 14, 0, 0);
        Assert.True(PaneReturn.Swap(lastDetached: true, left: null));
        Assert.False(PaneReturn.Swap(lastDetached: false, left: null));                  // the architect left: Revit's view
        Assert.False(PaneReturn.Swap(lastDetached: true, left: now.AddSeconds(-3)));     // a leaving seen is the architect's
        Assert.Equal((false, (double?)null), PaneReturn.Decide(FocusFrom.Outside, null, now, swapped: true));
        Assert.Equal((true, (double?)null), PaneReturn.Decide(FocusFrom.Outside, null, now, swapped: false));
        Assert.Equal((true, (double?)3), PaneReturn.Decide(FocusFrom.Outside, now.AddSeconds(-3), now, swapped: true));
        // the pane: the swap noted as the keyboard goes, read and cleared at its next return, the last control kept
        var pane = Addin("ResultsPane.cs");
        Assert.Contains("pane.IsKeyboardFocusWithinChanged += (_, e) =>", pane, StringComparison.Ordinal);
        Assert.Contains("_swapped = PaneReturn.Swap(_last is System.Windows.DependencyObject d && System.Windows.PresentationSource.FromDependencyObject(d) is null, _left);", pane, StringComparison.Ordinal);
        Assert.Contains("var (log, away) = PaneReturn.Decide(from, _left, DateTime.Now, _swapped);\n            _left = null;\n            _swapped = false;\n            _last = e.NewFocus as System.Windows.DependencyObject;", pane, StringComparison.Ordinal);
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
        var kept = flow[flow.IndexOf("private static void ShowKept(", StringComparison.Ordinal)..];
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
