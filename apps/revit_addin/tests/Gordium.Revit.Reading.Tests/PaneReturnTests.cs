using Gordium.Revit.Reading;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>GOD-181: the trial log's <c>setup_pane_activated</c> line, once per return to the shown pane from another
/// program, read from which program Windows has in front (never WPF focus: #622's five pitfalls).</summary>
public sealed class PaneReturnTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 24, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Away_and_back_is_one_line_with_the_seconds_away_and_nothing_personal()
    {
        var r = new PaneReturn();
        Assert.Null(r.InFront(true, T0, paneShown: true, showsSetup: true));                   // Revit's first time in front
        Assert.Null(r.InFront(false, T0.AddSeconds(1), paneShown: true, showsSetup: true));     // another program
        var line = r.InFront(true, T0.AddSeconds(13.46), paneShown: true, showsSetup: true);
        Assert.NotNull(line);
        Assert.Equal(["away_s", "how", "returned_at", "setup_pane_activated", "shows_setup"], line.Keys.Order());   // no path, model or project
        Assert.Equal(T0.AddSeconds(13.46).ToString("o", System.Globalization.CultureInfo.InvariantCulture), line["returned_at"]);
        Assert.Equal(true, line["setup_pane_activated"]);
        Assert.Equal(PaneReturn.How, line["how"]);
        Assert.Equal(12.5, line["away_s"]);
        Assert.Equal(true, line["shows_setup"]);
        // Revit's own windows coming to the front in turn (a dialog, the pane floating): never another line
        Assert.Null(r.InFront(true, T0.AddSeconds(14), paneShown: true, showsSetup: true));
        Assert.Null(r.InFront(true, T0.AddSeconds(15), paneShown: true, showsSetup: false));
    }

    [Fact]
    public void Several_programs_in_front_in_turn_are_one_time_away_from_the_first()
    {
        var r = new PaneReturn();
        Assert.Null(r.InFront(false, T0, paneShown: true, showsSetup: false));
        Assert.Null(r.InFront(false, T0.AddSeconds(5), paneShown: true, showsSetup: false));   // Alt+Tab past another
        var line = r.InFront(true, T0.AddSeconds(8), paneShown: true, showsSetup: false);
        Assert.Equal(8.0, line!["away_s"]);
        Assert.Equal(false, line["shows_setup"]);
        // each return its own line
        Assert.Null(r.InFront(false, T0.AddSeconds(20), paneShown: true, showsSetup: false));
        Assert.Equal(2.0, r.InFront(true, T0.AddSeconds(22), paneShown: true, showsSetup: false)!["away_s"]);
    }

    [Fact]
    public void A_return_with_the_pane_hidden_is_no_line_and_the_next_return_counts_from_its_own_leaving()
    {
        var r = new PaneReturn();
        r.InFront(false, T0, paneShown: false, showsSetup: false);
        Assert.Null(r.InFront(true, T0.AddSeconds(4), paneShown: false, showsSetup: false));    // back to Revit, not the pane
        Assert.Null(r.InFront(true, T0.AddSeconds(6), paneShown: true, showsSetup: false));     // the pane opened in Revit
        r.InFront(false, T0.AddSeconds(30), paneShown: true, showsSetup: false);
        Assert.Equal(3.0, r.InFront(true, T0.AddSeconds(33), paneShown: true, showsSetup: false)!["away_s"]);
    }

    [Fact]
    public void A_clock_set_back_while_away_never_gives_a_negative_time()
    {
        var r = new PaneReturn();
        r.InFront(false, T0, paneShown: true, showsSetup: false);
        Assert.Equal(0.0, r.InFront(true, T0.AddSeconds(-60), paneShown: true, showsSetup: false)!["away_s"]);
    }

    /// <summary>Windows' window put in front: Revit's or another program's by its owner's process, and no change for no
    /// window (reported in passing) or an owner that can't be read, never a guess of "away" (round 1).</summary>
    [Fact]
    public void A_window_is_revits_by_its_process_and_no_window_is_no_change()
    {
        Assert.True(PaneReturn.IsRevit(1, 42, 42));
        Assert.False(PaneReturn.IsRevit(1, 7, 42));
        Assert.Null(PaneReturn.IsRevit(IntPtr.Zero, 7, 42));
        Assert.Null(PaneReturn.IsRevit(1, null, 42));
        Assert.Null(PaneReturn.IsRevit(1, 0, 42));
        // a dialog closing with no window in front in passing: no false return
        var r = new PaneReturn();
        r.InFront(true, T0, paneShown: true, showsSetup: false);
        Assert.Null(PaneReturn.IsRevit(IntPtr.Zero, null, 42));       // the add-in returns here: nothing reaches InFront
        Assert.Null(r.InFront(true, T0.AddSeconds(1), paneShown: true, showsSetup: false));
    }

    /// <summary>The time is Windows' own for the window put in front, not when Revit's busy thread got the word (the
    /// delay GOD-50 measures would otherwise shorten itself, round 1); Windows' count wraps.</summary>
    [Fact]
    public void The_time_in_front_is_windows_own_less_the_wait_for_revits_thread()
    {
        Assert.Equal(T0.AddMilliseconds(-1500), PaneReturn.WhenInFront(T0, 10_000, 8_500));
        Assert.Equal(T0.AddMilliseconds(-20), PaneReturn.WhenInFront(T0, 5, uint.MaxValue - 14));     // wrapped
        Assert.Equal(T0, PaneReturn.WhenInFront(T0, 8_500, 10_000));                             // from the future
        Assert.Equal(T0.AddSeconds(-100), PaneReturn.WhenInFront(T0, 200_000, 100_000));         // a long freeze too
        // Revit frozen 90 s: the leaving's word waited 90 s, the return's 10 s, both got at once: 80 s away (round 2)
        var r = new PaneReturn();
        var got = T0.AddSeconds(90);
        r.InFront(false, PaneReturn.WhenInFront(got, 90_000, 0), paneShown: true, showsSetup: false);
        Assert.Equal(80.0, r.InFront(true, PaneReturn.WhenInFront(got, 90_000, 80_000), paneShown: true, showsSetup: false)!["away_s"]);
    }

    /// <summary>The add-in reads Revit in front from Windows' foreground window, and starts and stops listening with
    /// Revit (the WPF pane is never asked who has the keyboard).</summary>
    [Fact]
    public void The_add_in_listens_to_the_foreground_window_with_revit_never_to_focus()
    {
        var src = Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin");
        var hook = File.ReadAllText(Path.Combine(src, "RevitInFront.cs"));
        Assert.Contains("ForegroundChanged = 0x0003;", hook, StringComparison.Ordinal);       // EVENT_SYSTEM_FOREGROUND
        Assert.Contains("OutOfContext = 0x0000;", hook, StringComparison.Ordinal);            // WINEVENT_OUTOFCONTEXT
        Assert.Contains("SetWinEventHook(ForegroundChanged, ForegroundChanged, IntPtr.Zero, _proc, 0, 0, OutOfContext)", hook, StringComparison.Ordinal);
        Assert.Contains("PaneReturn.IsRevit(window, owner, (uint)Environment.ProcessId)", hook, StringComparison.Ordinal);
        Assert.Contains("PaneReturn.WhenInFront(DateTimeOffset.Now, unchecked((uint)Environment.TickCount), time)", hook, StringComparison.Ordinal);
        Assert.Contains("Trial.Log(\"pane\", fields)", hook, StringComparison.Ordinal);
        Assert.DoesNotContain("Focus", hook, StringComparison.Ordinal);
        var app = File.ReadAllText(Path.Combine(src, "App.cs"));
        Assert.Contains("RevitInFront.Start();", app, StringComparison.Ordinal);
        Assert.Contains("RevitInFront.Stop();", app, StringComparison.Ordinal);
    }
}
