using System.IO;
using System.Runtime.InteropServices;
using Gordium.Revit.Reading;

namespace Gordium.Revit.Addin;

/// <summary>Windows' word each time a window comes to the front (EVENT_SYSTEM_FOREGROUND, out of context: called on
/// the thread that asked, Revit's, from its message loop), read as Revit in front or another program, and passed to
/// <see cref="PaneReturn"/>: its line, a return to the shown pane, goes to the log as <c>pane</c>'s
/// <c>setup_pane_activated</c> (GOD-181). Never throws out of Windows' call.</summary>
internal static class RevitInFront
{
    private const uint ForegroundChanged = 0x0003;   // EVENT_SYSTEM_FOREGROUND
    private const uint OutOfContext = 0x0000;        // WINEVENT_OUTOFCONTEXT

    private delegate void WinEventProc(IntPtr hook, uint what, IntPtr window, int objectId, int childId, uint thread, uint time);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint process, uint thread, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

    private static readonly PaneReturn Return = new();
    private static WinEventProc? _proc;              // kept: Windows holds only the pointer
    private static IntPtr _hook;

    /// <summary>Starts listening (Revit's thread, at startup); a hook Windows refuses is logged, and the line is then
    /// never written.</summary>
    internal static void Start()
    {
        if (_hook != IntPtr.Zero)
            return;
        _proc = OnForeground;
        try
        {
            _hook = SetWinEventHook(ForegroundChanged, ForegroundChanged, IntPtr.Zero, _proc, 0, 0, OutOfContext);
            if (_hook == IntPtr.Zero)
                Log(new Dictionary<string, object?> { ["setup_pane_activated_error"] = $"SetWinEventHook refused ({Marshal.GetLastWin32Error()})" });
        }
        catch (Exception x)          // never out of Revit's startup: the line only is lost
        {
            _hook = IntPtr.Zero;
            try
            {
                Log(new Dictionary<string, object?> { ["setup_pane_activated_error"] = $"{x.GetType().Name}: {x.Message}" });
            }
            catch (Exception) { }
        }
    }

    /// <summary>Stops listening (at shutdown). The callback is kept: a word already queued may still come.</summary>
    internal static void Stop()
    {
        if (_hook != IntPtr.Zero)
            UnhookWinEvent(_hook);
        _hook = IntPtr.Zero;
    }

    private static void OnForeground(IntPtr hook, uint what, IntPtr window, int objectId, int childId, uint thread, uint time)
    {
        try
        {
            uint? owner = window != IntPtr.Zero && GetWindowThreadProcessId(window, out var process) != 0 ? process : null;
            if (PaneReturn.IsRevit(window, owner, (uint)Environment.ProcessId) is not { } revit)
                return;                  // no window, or its owner unread: no change
            var at = PaneReturn.WhenInFront(DateTimeOffset.Now, unchecked((uint)Environment.TickCount), time);
            if (Return.InFront(revit, at, ResultsPane.PaneShown(), ResultsPane.ShowsSetup()) is { } line)
                Log(line);
        }
        catch (Exception) { }        // never out of Windows' call: a lost line only
    }

    private static void Log(Dictionary<string, object?> fields)
    {
        try
        {
            Trial.Log("pane", fields);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
