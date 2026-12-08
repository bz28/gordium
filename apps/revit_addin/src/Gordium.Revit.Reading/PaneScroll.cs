namespace Gordium.Revit.Reading;

/// <summary>How far the pane's lists move for one turn of the mouse wheel. WPF's own list, scrolling by pixels, moves
/// 48 px a notch whatever the list (3 lines of 16 px): about two rows, so the results list (over 14,000 px with a few
/// groups open on the four-unit apartment) took some 300 notches end to end, and read as barely scrolling (reported
/// 2026-11-29). Here a notch moves Windows' "lines per notch" (Mouse settings, 3 unless changed) at
/// <see cref="LinePixels"/> each, about five rows; a wheel set to "one screen at a time" moves a screen less one line;
/// a touchpad's small steps move in proportion.</summary>
public static class PaneScroll
{
    /// <summary>Where the Setup form shown anew starts: where the same project's form was scrolled, when it was the one in
    /// view (a write read the facts again: an Accept of suggestions, a Select, a value set in Revit); else the top (GOD-7
    /// item 5: Accept on the escape openings or exit doors line sent the form back to its top).</summary>
    public static double? KeptOnShow(bool formShown, string? before, string? now, double offset) =>
        formShown && before is not null && before == now ? offset : null;

    /// <summary>One line of the pane's lists for the wheel: about a row of the results list.</summary>
    public const double LinePixels = 40;

    /// <summary>One notch of the wheel (Windows' WHEEL_DELTA).</summary>
    public const int Notch = 120;

    /// <summary>The pixels to move down (negative: up) for a wheel turn of <paramref name="delta"/> (positive away from
    /// the user, as Windows sends it), with Windows' lines per notch (<paramref name="linesPerNotch"/>; WPF's
    /// SystemParameters.WheelScrollLines, -1 for "one screen at a time") and the list's visible height.</summary>
    public static double WheelPixels(int delta, int linesPerNotch, double viewport)
    {
        if (delta == 0)
            return 0;
        var perNotch = linesPerNotch < 0
            ? Math.Max(LinePixels, viewport - LinePixels)          // one screen at a time, a line kept in view
            : Math.Max(1, linesPerNotch) * LinePixels;
        return -(double)delta / Notch * perNotch;
    }

    /// <summary>The offset that puts a control back where it was in the view after the content under it was made again:
    /// it was <paramref name="wasTop"/> from the view's top, is <paramref name="nowTop"/> now at <paramref name="offset"/>;
    /// moved by the difference, never past the content's ends (0 to <paramref name="scrollable"/>).</summary>
    public static double KeepAt(double wasTop, double nowTop, double offset, double scrollable) =>
        Math.Clamp(offset + (nowTop - wasTop), 0, Math.Max(0, scrollable));

    /// <summary>The offset and the gap at the form's top that put a control back where it was on screen, even when more
    /// went away above it than the view was scrolled (Europa's recording, 2026-12-02: at the top of the Setup form, a
    /// banner gone after a dropdown choice moved every row up under the pointer, and <see cref="KeepAt"/> can't scroll
    /// above the content's top). A gap (<paramref name="pad"/>, kept from the redraw before) holds the rows where they
    /// were; a gap held from before is given back first when the content above grows again. Never negative.</summary>
    /// <returns>The offset to scroll to and the gap to keep above the form.</returns>
    public static (double Offset, double Pad) Keep(double wasTop, double nowTop, double offset, double scrollable, double pad)
    {
        pad = Math.Max(0, pad);
        var want = offset + (nowTop - wasTop);       // the offset that puts it back, if the content let it
        if (want < 0)
            return (0, pad - want);                  // more went away above than was scrolled: a gap holds the rows
        var give = Math.Min(pad, want);              // the gap from before given back first, the rows staying put
        return (Math.Clamp(want - give, 0, Math.Max(0, scrollable - give)), pad - give);
    }

    /// <summary>The keep above, and a spacer under the form too: when what went
    /// away was below the control with the view scrolled to the content's end (the 46 px suggestion under the occupancy
    /// groups' box gone once a group is ticked, the form short since #456), the view can't stay scrolled where it was and
    /// every row moved down. A spacer (<paramref name="bottom"/>, kept from the redraw before and counted in
    /// <paramref name="scrollable"/>: the extent less the view, below 0 when the content is shorter than the view, never
    /// the scroll's own ScrollableHeight, which stops at 0 and hid how much was missing) as tall as is missing holds them, as the gap at the top does; given back when the
    /// content below grows again, and dropped on the next wheel turn or when the form is shown anew.</summary>
    /// <returns>The offset to scroll to, the gap to keep above the form and the spacer to keep under it.</returns>
    public static (double Offset, double Pad, double Bottom) Keep(double wasTop, double nowTop, double offset, double scrollable, double pad, double bottom)
    {
        pad = Math.Max(0, pad);
        bottom = Math.Max(0, bottom);
        var want = offset + (nowTop - wasTop);       // the offset that puts it back, if the content let it
        if (want < 0)
            return (0, pad - want, 0);               // more went away above than was scrolled: a gap holds the rows
        var give = Math.Min(pad, want);              // the gap from before given back first, the rows staying put
        var at = want - give;
        var own = scrollable - bottom - give;        // how far the content scrolls without the spacer (below 0: shorter than the view)
        return (at, pad - give, Math.Max(0, at - own));
    }

    /// <summary>The offset once a gap <paramref name="pad"/> tall is taken from above the content (<see cref="Keep(double, double, double, double, double)"/>'s,
    /// given back when no click is pending): up by as much, so nothing moves, never above the content's top.</summary>
    public static double Release(double offset, double pad) => Math.Max(0, offset - Math.Max(0, pad));

    /// <summary>Whether a control <paramref name="height"/> tall, its top <paramref name="top"/> from the view's top, shows
    /// at all in a view <paramref name="viewport"/> tall: any part of it, at either edge alike.</summary>
    public static bool OnScreen(double top, double height, double viewport) => top + Math.Max(0, height) > 0 && top < viewport;
}
