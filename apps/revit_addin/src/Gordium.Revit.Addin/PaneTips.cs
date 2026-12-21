using System.Runtime.InteropServices;
using Gordium.Revit.Reading;
using C = System.Windows.Controls;
using W = System.Windows;

namespace Gordium.Revit.Addin;

/// <summary>
/// The pane's tooltips closed when the architect is no longer at the pane (GOD-45). A WPF tooltip is a popup on top of
/// every window that closes only when the mouse leaves its element; with the cursor resting on the pane when a Revit
/// dialog opened (File > Options), the dialog disabled Revit's window, the pane never heard the mouse leave, and the tip
/// stayed on top of the dialog until the mouse came back to the pane (the live check of 2026-12-20). Here every tooltip
/// the pane opens is followed while it is open: it closes when the pane is hidden, and, asked as it opens and every
/// <see cref="Every"/> while one is open (never otherwise), when Revit's window is disabled by a dialog or another
/// program's window is in front (<see cref="PaneTipsLeave.Close"/>). Never on the keyboard leaving the pane: focus moving
/// to another Revit window (Properties) is Revit still in use, and WPF closes a tip opened by the keyboard itself
/// (review round 2).
/// </summary>
internal static class PaneTips
{
    /// <summary>How often an open tip asks whether Revit's window is still the one in use: short enough that a dialog
    /// opened over it is never covered for long, and only while a tip is open.</summary>
    internal static readonly TimeSpan Every = TimeSpan.FromMilliseconds(250);

    /// <summary>The look's priority: ResultsPane.StepPriority's (Loaded), the lowest WPF queues at once.</summary>
    internal const W.Threading.DispatcherPriority TickPriority = W.Threading.DispatcherPriority.Loaded;

    private static bool _registered;
    private static readonly List<WeakReference<W.FrameworkElement>> Panes = [];   // weak: a pane let go is never kept
    private static readonly Dictionary<C.ToolTip, W.FrameworkElement> Open = [];   // each tip open, with its pane
    private static W.Threading.DispatcherTimer? _watch;

    /// <summary>Whether the window a pane is in has been left (a dialog over Revit, another program in
    /// front), read from Windows; the renders put their own in its place (their windows are never in front).</summary>
    internal static Func<W.FrameworkElement, bool> HostLeft { get; set; } = ReadHost;

    /// <summary>The pane's tooltips followed (called once for the pane, as it is made).</summary>
    internal static void Attach(W.FrameworkElement pane)
    {
        if (!_registered)
        {
            // every ToolTip in the process: only those whose element is in an attached pane are followed (PaneOf)
            W.EventManager.RegisterClassHandler(typeof(C.ToolTip), C.ToolTip.OpenedEvent, new W.RoutedEventHandler(Opened));
            W.EventManager.RegisterClassHandler(typeof(C.ToolTip), C.ToolTip.ClosedEvent, new W.RoutedEventHandler(Closed));
            _registered = true;
        }
        Panes.RemoveAll(w => !w.TryGetTarget(out _));
        Panes.Add(new WeakReference<W.FrameworkElement>(pane));
        pane.IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is false)
                Leave(pane);
        };
    }

    /// <summary>The pane's tips open now (the renders count them).</summary>
    internal static int OpenIn(W.FrameworkElement pane) => Open.Count(t => ReferenceEquals(t.Value, pane));

    /// <summary>Every tip of <paramref name="pane"/> closed.</summary>
    internal static void Leave(W.FrameworkElement pane)
    {
        foreach (var tip in Open.Where(t => ReferenceEquals(t.Value, pane)).Select(t => t.Key).ToList())
        {
            tip.IsOpen = false;
            Open.Remove(tip);                                  // its Closed may come later: never closed twice
        }
        Watch();
    }

    /// <summary>One look while tips are open: those of a pane whose window was left (<see cref="HostLeft"/>) closed.</summary>
    internal static void Tick()
    {
        foreach (var pane in Open.Values.Distinct().ToList())
            if (HostLeft(pane))
                Leave(pane);
        Watch();
    }

    private static void Opened(object sender, W.RoutedEventArgs e)
    {
        // a tip opened again before its last close was told (a popup's Closed comes once it has faded) is asked again too
        if (sender is not C.ToolTip tip || PaneOf(tip) is not { } pane)
            return;
        Open[tip] = pane;
        Watch();
        // asked as it opens, not only a look later: with another program in front WPF still shows a hovered tip, which
        // then stayed up to Every on each control crossed (review round 2). Asked one dispatcher turn on (a close inside
        // the tip's own Opened doesn't hold), so it may still show for a frame, never for a look's time (round 3)
        tip.Dispatcher.BeginInvoke(TickPriority, () =>
        {
            if (Open.ContainsKey(tip) && HostLeft(pane))
                Leave(pane);
        });
    }

    private static void Closed(object sender, W.RoutedEventArgs e)
    {
        // a late Closed of a tip open again since is never taken as this one's close
        if (sender is C.ToolTip { IsOpen: false } tip && Open.Remove(tip))
            Watch();
    }

    /// <summary>The look every <see cref="Every"/> running exactly while a tip is open.</summary>
    private static void Watch()
    {
        if (Open.Count == 0)
        {
            _watch?.Stop();
            return;
        }
        if (_watch is null)
        {
            // at Loaded, as the pane's steps (ResultsPane.StepPriority): never Background or lower, which Revit can leave
            // unrun for minutes while it finds input pending (live on Europa, 2026-12-07), and a dialog's own loop is
            // just when it would (review round 1 of GOD-45)
            _watch = new W.Threading.DispatcherTimer(TickPriority) { Interval = Every };
            _watch.Tick += (_, _) => Tick();
        }
        _watch.Start();
    }

    /// <summary>The attached pane a tip's element is in, or null (a tip of Revit's own, or of another window), by its
    /// placement target: WPF sets it to the element even for a tip it makes from a string (PopupControlService coerces
    /// it to the tip's owner before the tip opens; review round 1 of GOD-45).</summary>
    private static W.FrameworkElement? PaneOf(C.ToolTip tip)
    {
        for (var d = tip.PlacementTarget as W.DependencyObject; d is not null; d = Parent(d))
            if (d is W.FrameworkElement f && Panes.Any(w => w.TryGetTarget(out var p) && ReferenceEquals(p, f)))
                return f;
        return null;
    }

    // the logical parent first (it leaves a popup for the element that holds it), else the visual one
    private static W.DependencyObject? Parent(W.DependencyObject d) =>
        W.LogicalTreeHelper.GetParent(d)
        ?? (d is W.Media.Visual or W.Media.Media3D.Visual3D ? W.Media.VisualTreeHelper.GetParent(d) : null);

    private static bool ReadHost(W.FrameworkElement pane)
    {
        if (W.PresentationSource.FromVisual(pane) is not System.Windows.Interop.HwndSource { Handle: var hwnd } || hwnd == IntPtr.Zero)
            return false;
        // each side's top owner by GW_OWNER, never GA_ROOTOWNER (PaneTipsLeave.TopOwner: the floated pane, live 2026-12-21)
        var owner = Top(hwnd);
        var frontOwner = Top(GetForegroundWindow());
        // enabled all along the pane's chain: a dialog owned by the floated frame disables it alone (review round 8)
        var enabled = PaneTipsLeave.ChainEnabled(hwnd.ToInt64(), w => GetAncestor(new IntPtr(w), Root).ToInt64(),
                                                 w => GetWindow(new IntPtr(w), Owner).ToInt64(), w => IsWindowEnabled(new IntPtr(w)));
        return PaneTipsLeave.Close(owner, enabled, frontOwner);
    }

    private static long Top(IntPtr window) =>
        PaneTipsLeave.TopOwner(window.ToInt64(), w => GetAncestor(new IntPtr(w), Root).ToInt64(), w => GetWindow(new IntPtr(w), Owner).ToInt64());

    private const uint Root = 2;                             // GA_ROOT
    private const uint Owner = 4;                            // GW_OWNER

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr window, uint command);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr window, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowEnabled(IntPtr window);
}
