using Gordium.Revit.Reading;
using W = System.Windows;
using M = System.Windows.Media;
using P = System.Windows.Controls.Primitives;

namespace Gordium.Revit.Addin;

/// <summary>The pane shown, and the keyboard back in it after a second or more away (the architect back from Revit's
/// view or another app; a redraw's own blip of focus is shorter), each told to <c>activated</c> with how and the seconds
/// away (ResultsPane logs it as setup_pane_activated), so the Windows trial lines it up with the next setup_click_ms:
/// GOD-50, "More facts responds slowly after switching back to Revit" (docs/decisions/2026-12-06_check_speed.md). One
/// line a switch, nothing else. No Revit in it, so the pane renders drive it with real WPF focus (review round 4 of
/// #622); the clock is given so they need not wait.</summary>
internal sealed class PaneFocus
{
    private readonly W.FrameworkElement _pane;
    private readonly Action<string, double?> _activated;
    private readonly Func<DateTime> _now;

    /// <summary>When the keyboard last left the pane (to Revit's view or another app), for the log line of its return.</summary>
    private DateTime? _left;

    internal PaneFocus(W.FrameworkElement pane, Action<string, double?> activated, Func<DateTime>? now = null)
    {
        _pane = pane;
        _activated = activated;
        _now = now ?? (() => DateTime.Now);
        pane.IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true)
                _activated("shown", null);
        };
        // the keyboard leaving the pane, and coming into it from outside (bubbled up from the control that has it). A
        // redraw never puts the keyboard out of the pane (ResultsView hands it back when it takes off the control that
        // had it: review rounds 3 and 4 of #622), so every real leaving is seen here, and a return after one is logged
        pane.LostKeyboardFocus += (_, e) =>
        {
            if (!Inside(e.NewFocus, _pane))
                _left = _now();
        };
        pane.GotKeyboardFocus += (_, e) =>
        {
            // a control a redraw took off the pane (its form swapped for a new one) has no window: the focus moved within
            // the pane, never a return (review of #622: almost every Setup click logged a return from nowhere)
            var from = Inside(e.OldFocus, _pane) ? FocusFrom.Inside
                : e.OldFocus is W.DependencyObject d && W.PresentationSource.FromDependencyObject(d) is null
                    ? FocusFrom.Detached : FocusFrom.Outside;
            var (log, away) = PaneReturn.Decide(from, _left, _now());
            _left = null;
            if (log)
                _activated("focus", away);
        };
    }

    /// <summary>Whether <paramref name="e"/> is in <paramref name="pane"/>: up its visual parents, its logical parents
    /// (a link in the text, a ContentElement), the control whose template made it, and from a popup to the control it
    /// opens from. A dropdown's list is a popup, a window of its own whose root has no visual parent: its items are the
    /// pane's (review round 4 of #622: opening a dropdown read as leaving the pane, and the choice made a second later as
    /// a return).</summary>
    internal static bool Inside(W.IInputElement? e, W.DependencyObject pane)
    {
        if (e is not W.DependencyObject start)
            return false;
        var seen = new HashSet<W.DependencyObject>(ReferenceEqualityComparer.Instance);
        var next = new Queue<W.DependencyObject>([start]);
        while (next.Count > 0 && seen.Count < 4096)
        {
            var d = next.Dequeue();
            if (!seen.Add(d))
                continue;
            if (ReferenceEquals(d, pane))
                return true;
            foreach (var up in Up(d))
                if (up is not null)
                    next.Enqueue(up);
        }
        return false;
    }

    private static IEnumerable<W.DependencyObject?> Up(W.DependencyObject d)
    {
        if (d is M.Visual or M.Media3D.Visual3D)
            yield return M.VisualTreeHelper.GetParent(d);
        yield return W.LogicalTreeHelper.GetParent(d);
        if (d is W.FrameworkElement fe)
            yield return fe.TemplatedParent;
        else if (d is W.FrameworkContentElement fce)
            yield return fce.TemplatedParent;
        if (d is P.Popup popup)
            yield return popup.PlacementTarget;
    }
}
