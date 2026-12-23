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
        // the pane's focus watched by PaneFocus (no Revit in it: the pane renders drive it with real focus, Focus.cs)
        Assert.Contains("data.FrameworkElement = View();\n        _focus ??= new PaneFocus(View(), Activated);", pane, StringComparison.Ordinal);
        Assert.Contains("[\"setup_pane_activated\"] = DateTimeOffset.Now.ToString(\"o\")", pane, StringComparison.Ordinal);
        var focus = Addin("PaneFocus.cs");
        Assert.Contains("pane.IsVisibleChanged += ", focus, StringComparison.Ordinal);
        Assert.Contains("pane.LostKeyboardFocus += ", focus, StringComparison.Ordinal);
        Assert.Contains("pane.GotKeyboardFocus += ", focus, StringComparison.Ordinal);
        // the decision is PaneReturn's, a control a redraw took off the pane read as Detached (never a return)
        Assert.Contains("PresentationSource.FromDependencyObject(d) is null\n                    ? FocusFrom.Detached : FocusFrom.Outside;", focus, StringComparison.Ordinal);
        Assert.Contains("var (log, away) = PaneReturn.Decide(from, _left, _now());", focus, StringComparison.Ordinal);
        Assert.DoesNotContain("if (away is null or >= 1)", focus, StringComparison.Ordinal);
        // the real-focus checks run in the pane renders, on Windows CI (review round 4 of #622)
        var renders = Read("apps", "revit_addin", "tools", "pane_renders", "Program.cs");
        Assert.Contains("            Focus.Run(im, isides, options, ", renders, StringComparison.Ordinal);
        Assert.Contains("<Compile Include=\"../../src/Gordium.Revit.Addin/PaneFocus.cs\"", Read("apps", "revit_addin", "tools", "pane_renders", "Gordium.Revit.PaneRenders.csproj"), StringComparison.Ordinal);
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

    /// <summary>Review rounds 2 and 3 of #622 (P2): a page changed, the footer swapped, or the form shown anew with
    /// nothing focused in it took the control with the keyboard off the pane, WPF moved the keyboard out, and the leaving,
    /// routed through the detached control, never reached the pane: the next click logged a return from nowhere. Tracking
    /// that swap opened a new gap twice, so a redraw now hands the keyboard back to the new form whenever it was in the
    /// pane and KeepAnchor put it on nothing: it never leaves the pane in a redraw, and every real leaving is seen. Both
    /// redraw paths (RedrawSetup, and ShowSetup, whose ShowBody takes the old page) hand it back. Fails on revert (no
    /// hand-back in either path, or the swap state back).</summary>
    [Fact]
    public void Both_redraws_hand_the_keyboard_back_to_the_new_form_when_it_was_in_the_pane()
    {
        var view = Addin("ResultsView.cs");
        static string Body(string src, string head)
        {
            var at = src.IndexOf(head, StringComparison.Ordinal);
            Assert.True(at >= 0, head);
            var end = src.IndexOf("\n    }\n", at, StringComparison.Ordinal);
            return src[at..end];
        }
        var redraw = Body(view, "internal bool RedrawSetup(");
        var show = Body(view, "internal void ShowSetup(");
        foreach (var body in new[] { redraw, show })
        {
            var had = body.IndexOf("var had = IsKeyboardFocusWithin;", StringComparison.Ordinal);
            var back = body.IndexOf("HandBack(had);", StringComparison.Ordinal);
            Assert.True(had >= 0 && back > had, body);
        }
        // the keyboard noted before the form is made anew (RedrawSetup) or the old page taken off (ShowBody), handed back after KeepAnchor
        Assert.True(redraw.IndexOf("var had = ", StringComparison.Ordinal) < redraw.IndexOf("_setup = new SetupView(", StringComparison.Ordinal));
        Assert.True(redraw.IndexOf("KeepAnchor(", StringComparison.Ordinal) < redraw.IndexOf("HandBack(had);", StringComparison.Ordinal));
        Assert.True(show.IndexOf("var had = ", StringComparison.Ordinal) < show.IndexOf("ShowBody(page);", StringComparison.Ordinal));
        Assert.True(show.IndexOf("ShowBody(page);", StringComparison.Ordinal) < show.IndexOf("HandBack(had);", StringComparison.Ordinal));
        // given back only when it was in the pane and nothing in it has it now (KeepAnchor's control kept), with no focus box
        var hand = Body(view, "private void HandBack(bool had)");
        Assert.Contains("if (_setupScroll is null\n            || !(had || ReferenceEquals(I.Keyboard.FocusedElement, _bodyHost))\n            || I.Keyboard.FocusedElement is W.DependencyObject f && W.PresentationSource.FromDependencyObject(f) is not null\n               && IsWithin(f, this) && !ReferenceEquals(f, _bodyHost))\n            return;", hand, StringComparison.Ordinal);
        // every body change hands it back too (review round 4 of #622: Save and check's progress and results took the
        // form off), and any other control taken off with the keyboard before WPF's own look for a new focus
        Assert.Contains("var had = IsKeyboardFocusWithin;                        // every body change comes here (review round 4 of #622)\n        _bodyHost.Child = body;\n        KeepKeyboard(had);", view, StringComparison.Ordinal);
        Assert.Contains("if (e.NewValue is false && Detached(I.Keyboard.FocusedElement))\n                Dispatcher.BeginInvoke(W.Threading.DispatcherPriority.Send, () => KeepKeyboard(true));", view, StringComparison.Ordinal);
        Assert.Contains("_setupScroll.Focusable = true;", hand, StringComparison.Ordinal);
        Assert.Contains("_setupScroll.FocusVisualStyle = null;", hand, StringComparison.Ordinal);
        Assert.Contains("_setupScroll.Focus();", hand, StringComparison.Ordinal);
        // no swap state left to go wrong
        var pane = Addin("ResultsPane.cs");
        Assert.DoesNotContain("_swapped", pane, StringComparison.Ordinal);
        Assert.DoesNotContain("IsKeyboardFocusWithinChanged", pane, StringComparison.Ordinal);
        Assert.Contains("var (log, away) = PaneReturn.Decide(from, _left, _now());\n            _left = null;\n            if (log)", Addin("PaneFocus.cs"), StringComparison.Ordinal);
    }

    /// <summary>Review round 3 of #622 (P2): after a swap, a real leaving seen (Revit's view clicked) and the keyboard
    /// back from outside a second or more later was suppressed by the swap flag. With no swap state, a seen departure and
    /// a return from Outside after at least a second always logs, with its time away. Fails on revert (the swap flag
    /// suppressing it, or a swapped parameter back).</summary>
    [Fact]
    public void A_seen_departure_and_a_return_from_outside_a_second_or_more_later_is_logged()
    {
        var now = new DateTime(2026, 12, 22, 14, 0, 0);
        Assert.Equal((true, (double?)1), PaneReturn.Decide(FocusFrom.Outside, now.AddSeconds(-1), now));
        Assert.Equal((true, (double?)3), PaneReturn.Decide(FocusFrom.Outside, now.AddSeconds(-3), now));
        Assert.False(PaneReturn.Decide(FocusFrom.Outside, now.AddSeconds(-0.5), now).Log);
        Assert.Null(typeof(PaneReturn).GetMethod("Swap"));
        Assert.Equal(3, typeof(PaneReturn).GetMethod(nameof(PaneReturn.Decide))!.GetParameters().Length);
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
