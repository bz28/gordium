namespace Gordium.Revit.Reading;

/// <summary>When the pane's open tooltips close although the mouse never left them (GOD-45). A WPF tooltip is a popup
/// that stays on top of every window until the mouse leaves its element; with the cursor resting on the pane when a Revit
/// dialog opened (File > Options), it stayed on top of the dialog, which disables Revit's window so the pane never heard
/// the mouse leave (the live check of 2026-12-20). Decided from the windows' handles alone (read by the add-in), so it is
/// tested without Windows.</summary>
public static class PaneTipsLeave
{
    /// <summary>Whether the pane's tooltips close now: Revit's own window (the pane's root owner) is disabled, which is
    /// what a modal dialog over it does (Options, a task dialog), or the window in front belongs to another chain of
    /// windows (another program, or a window with no owner). A Revit window owned by Revit's own (Properties floated, the
    /// pane floated) keeps them, as does no handle read at all (no pane on screen: nothing to decide).</summary>
    /// <param name="paneOwner">The pane's window's root owner (Revit's main window), 0 when not read.</param>
    /// <param name="ownerEnabled">Whether that window takes input (false while a modal dialog is over it).</param>
    /// <param name="foregroundOwner">The root owner of the window in front, 0 when none.</param>
    public static bool Close(long paneOwner, bool ownerEnabled, long foregroundOwner) =>
        paneOwner != 0 && (!ownerEnabled || foregroundOwner != paneOwner);
}
