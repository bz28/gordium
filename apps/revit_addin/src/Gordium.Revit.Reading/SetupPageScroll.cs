namespace Gordium.Revit.Reading;

// Linear GOD-58, its scroll part only (Ben's decision, Dec 21): each Setup page keeps its scroll position. Leaving a page
// (Continue, Back, a summary row opened, a list page opened or closed) and coming back to it found it at its top, so the
// architect scrolled again to where they were. Now the page's place is kept until the form is opened afresh (another
// project, a new notice); a page never seen yet opens at its top, its step line and question in view, as before.

/// <summary>Where each Setup page was scrolled, by page (and list page), for the form shown in the pane.</summary>
public sealed class SetupPageScroll
{
    private readonly Dictionary<string, double> _at = new(StringComparer.Ordinal);

    /// <summary>A page's key: the step, and the list page open on it ("" for none).</summary>
    public static string Key(SetupPage page, string? list) => page + "|" + (list ?? "");

    /// <summary>The page left at <paramref name="offset"/> (never below 0).</summary>
    public void Leave(string key, double offset) => _at[key ?? throw new ArgumentNullException(nameof(key))] = Math.Max(0, offset);

    /// <summary>Where a page opens: where it was left, else its top.</summary>
    public double Open(string key) => _at.TryGetValue(key ?? throw new ArgumentNullException(nameof(key)), out var at) ? at : 0;

    /// <summary>The form opened afresh: every page at its top again.</summary>
    public void Forget() => _at.Clear();
}
