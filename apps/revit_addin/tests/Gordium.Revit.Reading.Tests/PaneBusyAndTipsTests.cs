using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>GOD-45, two follow-ups from the live Revit check of 2026-12-20. (1) Setup's foot (Save and check, Save anyway
/// and check, Check zoning only) was clickable between the click and Revit taking it, so two saves or checks could be
/// queued: now the pane is busy from the click and the foot greyed, its clicks ignored, until the check begins or the save
/// ends without one, on every path. (2) A pane tooltip stayed on top of a Revit dialog opened under a resting cursor: now
/// the pane's tips close when Revit's window is disabled by a dialog or another program comes in front. The view's half is
/// driven for real in the pane renders (05p); the flow's half (Revit's thread) and the Windows reads are pinned here.</summary>
public sealed class PaneBusyAndTipsTests
{
    private static string Source(string file) =>
        File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", file), System.Text.Encoding.UTF8)
            .Replace("\r\n", "\n", StringComparison.Ordinal);

    private const long Revit = 0x1001, Other = 0x2002;

    [Fact]
    public void A_dialog_over_revit_closes_the_pane_s_tips()
    {
        // File > Options: Revit's window disabled, the dialog (owned by Revit's window) in front
        Assert.True(PaneTipsLeave.Close(Revit, ownerEnabled: false, foregroundOwner: Revit));
    }

    [Fact]
    public void Another_program_in_front_closes_them()
    {
        Assert.True(PaneTipsLeave.Close(Revit, ownerEnabled: true, foregroundOwner: Other));
        Assert.True(PaneTipsLeave.Close(Revit, ownerEnabled: true, foregroundOwner: 0));
    }

    [Fact]
    public void Revit_still_in_use_keeps_them()
    {
        // Revit's window in front, or one of its own (Properties floated, the pane floated): the top of its chain of owners is Revit's
        Assert.False(PaneTipsLeave.Close(Revit, ownerEnabled: true, foregroundOwner: Revit));
        // no window read for the pane (not on screen): nothing decided
        Assert.False(PaneTipsLeave.Close(0, ownerEnabled: false, foregroundOwner: Other));
    }

    // the live check of 2026-12-21 (build 21): Revit's main window 21431884; the floated pane's frame 36047076, a
    // top-level window owned by it (GW_OWNER) but not a popup, so GA_ROOTOWNER gave the frame itself; the pane's own
    // window 50 inside the frame, or docked inside the main window
    private const long Main = 21431884, Frame = 36047076, PaneWindow = 50, OptionsDialog = 77, SaveDialog = 78;

    private static long Top(long window, Dictionary<long, long> roots, Dictionary<long, long> owners) =>
        PaneTipsLeave.TopOwner(window, w => roots.GetValueOrDefault(w), w => owners.GetValueOrDefault(w));

    [Fact]
    public void A_floated_pane_s_top_owner_is_revit_s_main_window()
    {
        var roots = new Dictionary<long, long> { [PaneWindow] = Frame, [Frame] = Frame, [Main] = Main, [OptionsDialog] = OptionsDialog };
        var owners = new Dictionary<long, long> { [Frame] = Main, [OptionsDialog] = Main };
        Assert.Equal(Main, Top(PaneWindow, roots, owners));
        Assert.Equal(Main, Top(Main, roots, owners));
        // the canvas clicked (Revit's main window in front): the floated pane's tips stay (they closed at once before)
        Assert.False(PaneTipsLeave.Close(Top(PaneWindow, roots, owners), ownerEnabled: true, Top(Main, roots, owners)));
        // File > Options over it: Revit's main window disabled, asked of it, not of the frame: closed
        Assert.True(PaneTipsLeave.Close(Top(PaneWindow, roots, owners), ownerEnabled: false, Top(OptionsDialog, roots, owners)));
    }

    [Fact]
    public void A_dialog_owned_by_the_floated_frame_closes_its_tips()
    {
        // review round 8: Gordium's own Save dialog (a Win32 file dialog owned by the active window, the floated frame)
        // disables the frame alone; Revit's main window stays enabled, and the dialog's chain tops out at it too
        var roots = new Dictionary<long, long> { [PaneWindow] = Frame, [Frame] = Frame, [SaveDialog] = SaveDialog };
        var owners = new Dictionary<long, long> { [Frame] = Main, [SaveDialog] = Frame };
        var disabled = new HashSet<long> { Frame };
        Assert.Equal(Main, Top(SaveDialog, roots, owners));
        // the old reading (the top window's enabled alone: Revit's main window, enabled) kept the tips
        Assert.False(PaneTipsLeave.Close(Top(PaneWindow, roots, owners), ownerEnabled: !disabled.Contains(Main), Top(SaveDialog, roots, owners)));
        var enabled = PaneTipsLeave.ChainEnabled(PaneWindow, w => roots.GetValueOrDefault(w), w => owners.GetValueOrDefault(w), w => !disabled.Contains(w));
        Assert.False(enabled);
        Assert.True(PaneTipsLeave.Close(Top(PaneWindow, roots, owners), enabled, Top(SaveDialog, roots, owners)));
        // nothing disabled (the canvas clicked): enabled, the tips stay
        Assert.True(PaneTipsLeave.ChainEnabled(PaneWindow, w => roots.GetValueOrDefault(w), w => owners.GetValueOrDefault(w), _ => true));
        // Revit's main window disabled (File > Options), docked or floated: not enabled
        Assert.False(PaneTipsLeave.ChainEnabled(PaneWindow, w => roots.GetValueOrDefault(w), w => owners.GetValueOrDefault(w), w => w != Main));
        Assert.False(PaneTipsLeave.ChainEnabled(PaneWindow, w => w == PaneWindow ? Main : 0, _ => 0, w => w != Main));   // docked
        Assert.True(PaneTipsLeave.ChainEnabled(PaneWindow, w => w == PaneWindow ? Main : 0, _ => 0, _ => true));
        Assert.False(PaneTipsLeave.ChainEnabled(0, _ => 0, _ => 0, _ => true));
    }

    [Fact]
    public void A_docked_pane_s_top_owner_is_revit_s_main_window_too()
    {
        var roots = new Dictionary<long, long> { [PaneWindow] = Main };
        Assert.Equal(Main, Top(PaneWindow, roots, []));
        Assert.Equal(Other, Top(Other, [], []));                // another program's unowned window: itself
        Assert.Equal(0, Top(0, roots, []));                     // no window in front
    }

    [Fact]
    public void An_owner_loop_never_hangs()
    {
        var owners = new Dictionary<long, long> { [1] = 2, [2] = 1 };
        var top = Top(1, [], owners);
        Assert.True(top is 1 or 2);
        Assert.Equal(5, Top(5, [], new Dictionary<long, long> { [5] = 5 }));
    }

    [Fact]
    public void The_tips_follow_windows_own_answer_and_every_pane_is_followed()
    {
        var tips = Source("PaneTips.cs");
        Assert.Contains("var owner = Top(hwnd);", tips, StringComparison.Ordinal);
        Assert.Contains("var frontOwner = Top(GetForegroundWindow());", tips, StringComparison.Ordinal);
        // the live check of 2026-12-21: each side's top owner by GW_OWNER from GA_ROOT, never GA_ROOTOWNER
        Assert.Contains("PaneTipsLeave.TopOwner(window.ToInt64(), w => GetAncestor(new IntPtr(w), Root).ToInt64(), w => GetWindow(new IntPtr(w), Owner).ToInt64());", tips, StringComparison.Ordinal);
        Assert.Contains("private const uint Root = 2;", tips, StringComparison.Ordinal);
        Assert.Contains("private const uint Owner = 4;", tips, StringComparison.Ordinal);
        // GetAncestor called only with Root (GA_ROOT), in Top and in the chain's enabled walk, beside its import: a
        // GA_ROOTOWNER call anywhere adds one
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(tips, @"GetAncestor\(").Count);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(tips, @"GetAncestor\(new IntPtr\(w\), Root\)").Count);
        // review round 8: enabled read all along the pane's chain, never of the top alone
        Assert.Contains("var enabled = PaneTipsLeave.ChainEnabled(hwnd.ToInt64(),", tips, StringComparison.Ordinal);
        Assert.Contains("return PaneTipsLeave.Close(owner, enabled, frontOwner);", tips, StringComparison.Ordinal);
        Assert.Contains("static extern IntPtr GetAncestor(IntPtr window, uint flags);", tips, StringComparison.Ordinal);
        Assert.Contains("_watch.Tick += (_, _) => Tick();", tips, StringComparison.Ordinal);
        Assert.Contains("PaneTips.Attach(this);", Source("ResultsView.cs"), StringComparison.Ordinal);
        // review round 2: asked as a tip opens (no flash with another program in front), and never closed on the keyboard
        // leaving the pane (focus in Properties is Revit still in use)
        Assert.Contains("Open[tip] = pane;", tips, StringComparison.Ordinal);
        Assert.Contains("tip.Dispatcher.BeginInvoke(TickPriority, () =>", tips, StringComparison.Ordinal);
        Assert.Contains("if (Open.ContainsKey(tip) && HostLeft(pane))", tips, StringComparison.Ordinal);
        Assert.DoesNotContain("IsKeyboardFocusWithinChanged", tips, StringComparison.Ordinal);
        // a tip opened again before its last fade-out was told closed is followed again, and that late Closed never drops it
        Assert.Contains("if (sender is not C.ToolTip tip || PaneOf(tip) is not { } pane)", tips, StringComparison.Ordinal);
        Assert.Contains("if (sender is C.ToolTip { IsOpen: false } tip && Open.Remove(tip))", tips, StringComparison.Ordinal);
    }

    [Fact]
    public void The_tips_look_runs_at_the_pane_s_step_priority_never_background()
    {
        // review round 1: at Background, Revit can leave it unrun for minutes (ResultsPane.StepPriority's note), and a
        // dialog's own loop is just when it would: the tip stayed on the dialog, the bug this fixes
        var tips = Source("PaneTips.cs");
        Assert.Contains("internal const W.Threading.DispatcherPriority TickPriority = W.Threading.DispatcherPriority.Loaded;", tips, StringComparison.Ordinal);
        Assert.Contains("new W.Threading.DispatcherTimer(TickPriority)", tips, StringComparison.Ordinal);
        Assert.DoesNotContain("DispatcherPriority.Background", tips, StringComparison.Ordinal);
        Assert.Contains("StepPriority = System.Windows.Threading.DispatcherPriority.Loaded;", Source("ResultsPane.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void Save_and_check_makes_the_pane_busy_from_the_click_and_ends_it_on_every_path()
    {
        var flow = Source("SetupFlow.cs");
        // busy before the request is queued, never a second while one waits or runs
        Assert.Contains("if (checkAfter && !ResultsPane.CheckAsked())\n            return;\n        ResultsPane.Post(what, ui =>", flow, StringComparison.Ordinal);
        // Revit ran it (whatever it did, a throw too) or refused it: ended
        Assert.Contains("finally\n            {\n                if (checkAfter)\n                    ResultsPane.CheckAskEnded();", flow, StringComparison.Ordinal);
        Assert.Contains("}, refused: checkAfter ? ResultsPane.CheckAskEnded : null);", flow, StringComparison.Ordinal);
        // Save and check and Check zoning only both write through it with checkAfter
        Assert.Contains("}, checkAfter: true);", flow, StringComparison.Ordinal);
        Assert.Contains("ZoningOnly = SaveAndCheck,", flow, StringComparison.Ordinal);

        var pane = Source("ResultsPane.cs");
        Assert.Contains("if (View().CheckRuns)\n        {\n            Say(PaneWords.SaveWhileChecking);\n            return false;\n        }\n        View().Busy(true);", pane, StringComparison.Ordinal);
        // a check begun ends the busy state itself (its end, a cancel, a failure, the checker not answering); none begun: now
        Assert.Contains("if (!CheckRun.Flow.Running)\n            View().EndProgress();\n    });", pane, StringComparison.Ordinal);
    }

    [Fact]
    public void The_results_writes_that_check_are_busy_from_the_click_and_end_on_every_path()
    {
        // the results foot's Save N answers and check, and the room uses' and not-a-stair confirmations: the same gap
        // (coordinator, 2026-12-21: fixed here, not a follow-up); the view half is driven in the renders (16x)
        var view = Source("ResultsView.cs");
        Assert.Contains("AskCheck(() => _saveAnswers(writes));", view, StringComparison.Ordinal);
        Assert.Contains("AskCheck(() => ConfirmReadings(writes));", view, StringComparison.Ordinal);
        Assert.Contains("AskCheck(() => ConfirmNotStairs(writes));", view, StringComparison.Ordinal);
        Assert.Contains("        Busy(true);\n        go();", view, StringComparison.Ordinal);
        var pane = Source("ResultsPane.cs");
        Assert.Contains("SaveAnswers(IReadOnlyList<MarkWrite> writes) => PostCheck(", pane, StringComparison.Ordinal);
        Assert.Contains("ConfirmReadings(IReadOnlyList<MarkWrite> writes) => PostCheck(", pane, StringComparison.Ordinal);
        Assert.Contains("ConfirmNotStairs(IReadOnlyList<MarkWrite> writes) => PostCheck(", pane, StringComparison.Ordinal);
        Assert.Contains("        finally\n        {\n            CheckAskEnded();\n        }\n    }, refused: CheckAskEnded);", pane, StringComparison.Ordinal);
    }

    [Fact]
    public void The_confirm_dialogs_never_open_while_a_check_waits_or_runs()
    {
        // review round 5: refused only after the dialog, every tick was thrown away under "save your answers"
        var view = Source("ResultsView.cs");
        foreach (var method in new[] { "public void ConfirmUseReadings()", "public void ConfirmNotAStair()" })
        {
            var start = view.IndexOf(method, StringComparison.Ordinal);
            Assert.True(start >= 0, method);
            var guard = view.IndexOf("if (CheckRuns)\n        {\n            Say(PaneWords.ConfirmWhileChecking);\n            return;\n        }", start, StringComparison.Ordinal);
            var dialog = view.IndexOf("new W.Window", start, StringComparison.Ordinal);
            Assert.True(guard > start && guard < dialog, method + ": refused before its dialog is made");
        }
        Assert.Equal("A check is running: confirm these once it ends.", PaneWords.ConfirmWhileChecking);
    }

    [Fact]
    public void The_setup_foot_follows_the_busy_state_and_ignores_clicks_while_it_waits()
    {
        var view = Source("ResultsView.cs");
        Assert.Contains("_setup.Waiting = CheckRuns;", view, StringComparison.Ordinal);
        Assert.Contains("{ ReadOnly = _checkAgainState.IsRunning, Waiting = CheckRuns }", view, StringComparison.Ordinal);
        // Busy (the click), Progress (a check begun by itself) and EndProgress (every end) each follow it
        Assert.True(view.Split("SetupFootFollows();").Length - 1 >= 3, "Busy, Progress and EndProgress each call SetupFootFollows");

        var setup = Source("SetupView.cs");
        Assert.Contains("Footer.IsEnabled = !value;", setup, StringComparison.Ordinal);
        // the greyed foot's tips still shown on hover (what each control does: review rounds 2 and 4)
        Assert.Contains("Footer.IsEnabled = !value;\n            if (value)\n                ShowTipsDisabled(Footer);", setup, StringComparison.Ordinal);
        // a click that lands anyway (queued before the foot greyed) does nothing: Save and check, Check zoning only and
        // the confirmation's Save anyway and check
        Assert.Contains("private void Confirmed(HashSet<string> open, string key, Action go)\n    {\n        if (Waiting)", setup, StringComparison.Ordinal);
        Assert.Contains("anyway.Click += (_, _) =>\n        {\n            if (Waiting)", setup, StringComparison.Ordinal);
    }
}
