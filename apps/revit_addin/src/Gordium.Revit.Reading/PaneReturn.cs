namespace Gordium.Revit.Reading;

/// <summary>When the architect comes back to the Gordium pane from another program (GOD-181, for GOD-50: "More facts
/// responds slowly after switching back to Revit"): the trial log's <c>setup_pane_activated</c> line, so the time from
/// that moment to the next click can be read (with #622's <c>setup_click_ms</c> line, not merged yet).
///
/// The signal is Windows' foreground window: Revit (any of its windows, the pane floating or docked) in front, or
/// another program. Never WPF keyboard focus, whose five pitfalls (a redraw swapping the focused control, the keyboard
/// moved out by a body change, a dropdown's own window) gave false and missed returns in #622's reviews. Nothing the
/// pane draws, and no click inside Revit, changes which program is in front, so neither can give a line.
///
/// One line per return: the first time Revit is in front after another program was, and only while the pane is shown.
/// The line holds no path, model or project name: how, when Revit came to the front (Windows' own time for it, not when
/// Revit's busy thread got round to the word), the seconds away, and whether the Setup form is in view. Windows' own
/// shell counts as another program (the Alt+Tab switcher, the Start menu): a switcher opened and closed on
/// Revit gives a line with an <c>away_s</c> under a second, which a reading of the log can leave out.</summary>
public sealed class PaneReturn
{
    /// <summary>The line's <c>how</c>: Revit's window came to the front from another program's.</summary>
    public const string How = "revit_in_front";

    private DateTimeOffset? _left;          // when another program came to the front; null while Revit is

    /// <summary>Whether a window Windows put in front is Revit's (<paramref name="process"/> its owner's process id,
    /// null where it can't be read; <paramref name="revit"/> Revit's own), or null for no change: no window at all,
    /// which Windows reports in passing (a dialog closing before its owner is in front again), or an owner that can't
    /// be read. Never a guess either way: a guessed "away" would give a return from nowhere.</summary>
    public static bool? IsRevit(IntPtr window, uint? process, uint revit) =>
        window == IntPtr.Zero || process is not { } p || p == 0 ? null : p == revit;

    /// <summary>When Windows put the window in front: <paramref name="now"/> less the time Windows' word waited for
    /// Revit's thread (<paramref name="tickNow"/> and <paramref name="tickThen"/> are Windows' millisecond counts, which
    /// wrap: a difference under 2^31 ms, some 24 days, is a real wait, however long Revit was frozen; one over it is a
    /// count from the future, read as none).</summary>
    public static DateTimeOffset WhenInFront(DateTimeOffset now, uint tickNow, uint tickThen)
    {
        var waited = unchecked(tickNow - tickThen);
        return waited <= int.MaxValue ? now.AddMilliseconds(-waited) : now;
    }

    /// <summary>Windows says which program is in front now (<paramref name="revitInFront"/>), at <paramref name="now"/>.
    /// The line's fields when this is a return to the shown pane, else null: Revit in front again (or still, from one
    /// of its windows to another), another program in front (the time kept, the first one's when it stays away
    /// across several), or Revit back with the pane hidden (a return, but not to the pane).</summary>
    public Dictionary<string, object?>? InFront(bool revitInFront, DateTimeOffset now, bool paneShown, bool showsSetup)
    {
        if (!revitInFront)
        {
            _left ??= now;
            return null;
        }
        if (_left is not { } left)
            return null;
        _left = null;
        if (!paneShown)
            return null;
        return new Dictionary<string, object?>
        {
            ["setup_pane_activated"] = true,
            ["how"] = How,
            ["returned_at"] = now.ToString("o", System.Globalization.CultureInfo.InvariantCulture),
            ["away_s"] = Math.Round(Math.Max(0, (now - left).TotalSeconds), 1),
            ["shows_setup"] = showsSetup,
        };
    }
}
