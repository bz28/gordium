namespace Gordium.Revit.Reading;

/// <summary>Where the keyboard came into the pane from: a control in it, a control a redraw took off it (its form swapped
/// for a new one: no window any more), or outside it (Revit's view, another app, a menu's own window, or nothing).</summary>
public enum FocusFrom
{
    /// <summary>A control in the pane.</summary>
    Inside,

    /// <summary>A control no longer in any window: the form a redraw replaced.</summary>
    Detached,

    /// <summary>Outside the pane, or no control.</summary>
    Outside,
}

/// <summary>Whether the keyboard coming into the pane is the architect coming back to it, for the trial log's
/// setup_pane_activated line (GOD-50: the time from it to the next setup_click_ms; GOD-168). Review of #622: a Setup
/// click's redraw swaps the form, and the focus moved from the old (detached) control to the new one read as a return
/// from nowhere, so the log filled with near-zero gaps.</summary>
public static class PaneReturn
{
    /// <summary>Away less than this is no switch (a choice made in a menu's own window within a second).</summary>
    public const double LeastAwayS = 1;

    /// <summary>Whether the keyboard leaving the pane was a swap: the control that last had it in the pane is in no window
    /// (<paramref name="lastDetached"/>: a page changed, the footer or the form replaced, nothing focused in the new one,
    /// so WPF moved the keyboard out and the leaving, routed through the detached control, never reached the pane), and no
    /// leaving was seen (<paramref name="left"/> null). A leaving seen is the architect's, whatever else.</summary>
    public static bool Swap(bool lastDetached, DateTime? left) => lastDetached && left is null;

    /// <summary>(log it, seconds away or null where no departure was seen): from inside or from a detached control, only
    /// a departure seen (<paramref name="left"/>) a second or more before counts; from outside, a return is logged
    /// whether or not its departure was seen (Revit's own windows don't always take WPF's keyboard focus), but never
    /// one away less than a second.</summary>
    /// <remarks><paramref name="swapped"/>: the keyboard last left the pane in a swap (<see cref="Swap"/>), not by the architect:
    /// its return is no return either (review round 2 of #622).</remarks>
    public static (bool Log, double? AwayS) Decide(FocusFrom from, DateTime? left, DateTime now, bool swapped = false)
    {
        if ((from != FocusFrom.Outside || swapped) && left is null)
            return (false, null);                         // moved within the pane, a redraw's swap included
        double? away = left is { } l ? (now - l).TotalSeconds : null;
        return (away is null or >= LeastAwayS, away);
    }
}
