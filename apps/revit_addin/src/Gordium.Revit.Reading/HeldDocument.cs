namespace Gordium.Revit.Reading;

/// <summary>
/// Whether a project held over from earlier (the Setup form's, the check's, the results shown) is the one asked about,
/// when the held one may have been closed since (Linear GOD-227, live 2026-12-25: after a checked project was closed,
/// Setup kept its Document, and Revit's Document.Equals on it threw InvalidObjectException, so Project details and
/// Check failed on every other project until Revit restarted). A closed project is never the one asked about, and is
/// never asked anything: only whether it is still open. Revit-free: decided and tested here, with Revit's IsValidObject
/// and Equals passed in.
/// </summary>
public static class HeldDocument
{
    /// <summary>Whether <paramref name="held"/> is still open and is <paramref name="doc"/>: false when nothing is
    /// held, or the held one was closed (then <paramref name="same"/> is never called on it).</summary>
    public static bool Is<T>(T? held, T doc, Func<T, bool> open, Func<T, T, bool> same) where T : class
    {
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(same);
        return held is not null && open(held) && open(doc) && same(held, doc);
    }

    /// <summary>Whether what is held for <paramref name="held"/> goes as <paramref name="closing"/> closes: when it is
    /// that project, or was closed already (never kept for a project no longer open).</summary>
    public static bool LetGo<T>(T? held, T closing, Func<T, bool> open, Func<T, T, bool> same) where T : class
    {
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(same);
        return held is not null && (!open(held) || Is(held, closing, open, same));
    }
}
