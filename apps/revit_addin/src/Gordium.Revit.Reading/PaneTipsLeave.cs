namespace Gordium.Revit.Reading;

/// <summary>When the pane's open tooltips close although the mouse never left them (GOD-45). A WPF tooltip is a popup
/// that stays on top of every window until the mouse leaves its element; with the cursor resting on the pane when a Revit
/// dialog opened (File > Options), it stayed on top of the dialog, which disables Revit's window so the pane never heard
/// the mouse leave (the live check of 2026-12-20). Decided from the windows' handles alone (read by the add-in), so it is
/// tested without Windows.</summary>
public static class PaneTipsLeave
{
    /// <summary>Whether the pane's tooltips close now: any window on the pane's chain, from its frame up to Revit's main
    /// window (<see cref="ChainEnabled"/>), is disabled, which is what a modal dialog over it does (Options, a task
    /// dialog, Gordium's Save dialog), or the window in front belongs to another chain of
    /// windows (another program, or a window with no owner). A Revit window owned by Revit's own (Properties floated, the
    /// pane floated) keeps them, as does no handle read at all (no pane on screen: nothing to decide).</summary>
    /// <param name="paneOwner">The top of the pane's window's chain of owners (Revit's main window, docked or floated:
    /// <see cref="TopOwner"/>), 0 when not read.</param>
    /// <param name="ownerEnabled">Whether the pane's chain of windows takes input (<see cref="ChainEnabled"/>: false while a
    /// modal dialog is over any of them).</param>
    /// <param name="foregroundOwner">The top of the chain of owners of the window in front, 0 when none.</param>
    public static bool Close(long paneOwner, bool ownerEnabled, long foregroundOwner) =>
        paneOwner != 0 && (!ownerEnabled || foregroundOwner != paneOwner);

    /// <summary>The most a chain of owners is followed (never a loop for ever on a chain Windows changed meanwhile).</summary>
    public const int MaxOwners = 32;

    /// <summary>The top of <paramref name="window"/>'s chain of owners: its top-level window (<paramref name="root"/>,
    /// GetAncestor GA_ROOT), then each owner in turn (<paramref name="owner"/>, GetWindow GW_OWNER) until one has none.
    /// Never GA_ROOTOWNER: it follows GetParent, which gives a window's owner only for a popup, and Revit's floating pane
    /// frame is owned by Revit's main window without being one, so the floated pane was its own root owner and, the canvas
    /// clicked, every tip closed at once (the live check of 2026-12-21, build 21). 0 for no window.</summary>
    public static long TopOwner(long window, Func<long, long> root, Func<long, long> owner)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(owner);
        if (window == 0)
            return 0;
        var top = root(window);
        if (top == 0)
            top = window;
        for (var i = 0; i < MaxOwners; i++)
        {
            var next = owner(top);
            if (next == 0 || next == top)
                break;
            top = next;
        }
        return top;
    }

    /// <summary>Whether every window on <paramref name="window"/>'s chain, from its top-level window to the top owner
    /// (as <see cref="TopOwner"/> walks it), takes input. A Win32 modal dialog disables only its own owner: Gordium's own Save
    /// dialog (a Win32 file dialog, owned by the active window) disables the floated pane's frame, never Revit's main
    /// window, so the top alone said "enabled" and a tip stayed over it (review round 8). False for no window.</summary>
    public static bool ChainEnabled(long window, Func<long, long> root, Func<long, long> owner, Func<long, bool> enabled)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(enabled);
        if (window == 0)
            return false;
        var at = root(window);
        if (at == 0)
            at = window;
        for (var i = 0; i <= MaxOwners; i++)
        {
            if (!enabled(at))
                return false;
            var next = owner(at);
            if (next == 0 || next == at)
                break;
            at = next;
        }
        return true;
    }
}
