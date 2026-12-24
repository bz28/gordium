namespace Gordium.Revit.Reading;

/// <summary>When the architect comes back to the Gordium pane from another program (GOD-181, for GOD-50: "More facts
/// responds slowly after switching back to Revit"): the trial log's <c>setup_pane_activated</c> line, so the time from
/// that moment to the next <c>setup_click_ms</c> line can be read.
///
/// The signal is Windows' foreground window: Revit (any of its windows, the pane floating or docked) in front, or
/// another program. Never WPF keyboard focus, whose five pitfalls (a redraw swapping the focused control, the keyboard
/// moved out by a body change, a dropdown's own window) gave false and missed returns in #622's reviews. Nothing the
/// pane draws, and no click inside Revit, changes which program is in front, so neither can give a line.
///
/// One line per return: the first time Revit is in front after another program was, and only while the pane is shown.
/// The line holds no path, model or project name: how, the seconds away, and whether the Setup form is in view.</summary>
public sealed class PaneReturn
{
    /// <summary>The line's <c>how</c>: Revit's window came to the front from another program's.</summary>
    public const string How = "revit_in_front";

    private DateTimeOffset? _left;          // when another program came to the front; null while Revit is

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
            ["away_s"] = Math.Round(Math.Max(0, (now - left).TotalSeconds), 1),
            ["shows_setup"] = showsSetup,
        };
    }
}
