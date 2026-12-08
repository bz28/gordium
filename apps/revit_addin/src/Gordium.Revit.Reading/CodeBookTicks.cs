using Gordium.Worker;

namespace Gordium.Revit.Reading;

/// <summary>The Gordium: Code books mark's text (Linear GOD-7 item 4): the place the books were ticked at, then the keys of
/// the books ticked ("regulations/jurisdictions/new_york/new_york_statewide | new_york/new_york_state_residential;
/// new_york/new_york_state_building"). Blank: every book Gordium checks. Kept with its place, so a project placed
/// elsewhere since checks every book there, never a choice made for another place's books.</summary>
public static class SavedBooks
{
    private const string Between = " | ";
    private const string Each = "; ";

    /// <summary>The mark's text for <paramref name="keys"/> ticked at <paramref name="jurisdiction"/>.</summary>
    public static string Write(string jurisdiction, IEnumerable<string> keys)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jurisdiction);
        ArgumentNullException.ThrowIfNull(keys);
        var list = keys.Select(k => k.Trim()).Where(k => k.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        if (list.Count == 0)
            throw new ArgumentException("at least one code book is ticked", nameof(keys));
        return jurisdiction.Trim() + Between + string.Join(Each, list);
    }

    /// <summary>The keys <paramref name="held"/> ticks at <paramref name="jurisdiction"/>, or null (every book): blank,
    /// ticked at another place, none ticked, or a text Gordium didn't write.</summary>
    public static IReadOnlyList<string>? For(string? held, string? jurisdiction)
    {
        if (string.IsNullOrWhiteSpace(held) || string.IsNullOrWhiteSpace(jurisdiction))
            return null;
        var at = held.IndexOf(Between, StringComparison.Ordinal);
        if (at <= 0 || !string.Equals(held[..at].Trim(), jurisdiction.Trim(), StringComparison.Ordinal))
            return null;
        var keys = held[(at + Between.Length)..].Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                                                 .Distinct(StringComparer.Ordinal).ToList();
        return keys.Count > 0 ? keys : null;
    }
}

/// <summary>The Codes tab's ticks (Linear GOD-7 item 4): one per code book Gordium checks at the place, all ticked until
/// the architect unticks one; at least one stays ticked. Saved with the project (Gordium: Code books) and sent as the
/// lot fact <c>code_books</c>: a book unticked is never run, gets one "not checked" line, and the design is never said
/// to comply (design_checker/code_books.py).</summary>
public static class CodeBookTicks
{
    /// <summary>The books that take a tick: each code Gordium checks at the place with its key, in the worker's order
    /// (none with no place known: nothing is ticked for a place not decided).</summary>
    public static IReadOnlyList<CodeInForce> Books(SetupScreen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        if (screen.Place?.Jurisdiction is null || screen.Codes is not { } codes)
            return [];
        return codes.Where(Ticks).ToList();
    }

    /// <summary>The keys of the books that take a tick in <paramref name="codes"/> (the options' list), or null with no
    /// list: what the place's <see cref="PlaceInfo.Books"/> holds for the facts sent.</summary>
    public static IReadOnlyList<string>? Keys(IReadOnlyList<CodeInForce>? codes) =>
        codes?.Where(Ticks).Select(c => c.Key!).ToList();

    /// <summary>Whether the books ticked leave zoning out (none of them "zoning"): then, as at a place with no zoning, no
    /// district is asked and no lot fact waits (the worker runs no zoning rule, and says zoning not checked).</summary>
    public static bool ZoningLeftOut(IReadOnlyList<string>? ticked) => ticked is not null && !ticked.Contains(Zoning);

    /// <summary>Whether the books ticked now in the form (the draft's, else the mark's) leave zoning out.</summary>
    public static bool ZoningLeftOut(RevitModel model, PlaceOptions? options, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(model);
        var held = model.ProjectMarks.TryGetValue(Marks.CodeBooks.Guid, out var v) ? Marks.Text(v) : null;
        return ZoningLeftOut(Sent(draft?.Chosen(Marks.CodeBooks) ?? held, options?.Place?.Jurisdiction, Keys(options?.Codes)));
    }

    /// <summary>The key a place's own zoning is ticked by.</summary>
    public const string Zoning = "zoning";

    private static bool Ticks(CodeInForce c) => c.Checks && !string.IsNullOrWhiteSpace(c.Key);

    /// <summary>The keys of <paramref name="held"/> for <paramref name="jurisdiction"/> that are books there
    /// (<paramref name="books"/>; null, not known: as saved), or null (every book): none saved for it, or none of them a
    /// book there. The form shows these ticked and the check sends these, so the two never disagree.</summary>
    public static IReadOnlyList<string>? Sent(string? held, string? jurisdiction, IReadOnlyList<string>? books)
    {
        var keys = SavedBooks.For(held, jurisdiction);
        if (keys is null || books is null)
            return keys;
        var kept = keys.Where(books.Contains).ToList();
        return kept.Count > 0 ? kept : null;
    }

    /// <summary>The keys ticked now: the draft's choice, else the mark's, for this place; each one a book here (a key
    /// the place no longer has is dropped). None chosen, or none of them here: every book.</summary>
    public static IReadOnlySet<string> Ticked(SetupScreen screen, SetupDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var books = Books(screen).Select(b => b.Key!).ToList();
        var chosen = draft.Chosen(Marks.CodeBooks) ?? screen.BooksHeld;
        return (Sent(chosen, screen.Place?.Jurisdiction, books) ?? books).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>The mark's text with <paramref name="key"/> ticked or not, or null when that can't be: the last book
    /// ticked unticked (at least one is checked), or a key that isn't a book here. Every book ticked: "" (blank).</summary>
    public static string? Tick(SetupScreen screen, SetupDraft draft, string key, bool on)
    {
        var books = Books(screen).Select(b => b.Key!).ToList();
        if (!books.Contains(key))
            return null;
        var ticked = Ticked(screen, draft).ToHashSet(StringComparer.Ordinal);
        if (on)
            ticked.Add(key);
        else
            ticked.Remove(key);
        if (ticked.Count == 0)
            return null;
        return ticked.Count == books.Count ? "" : SavedBooks.Write(screen.Place!.Jurisdiction!, books.Where(ticked.Contains));
    }

    /// <summary>Whether the ticks differ from what the mark holds (Save writes them: counted with the facts).</summary>
    public static bool Changed(SetupScreen screen, SetupDraft draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(draft);
        return draft.Chosen(Marks.CodeBooks) is { } chosen && chosen != (screen.BooksHeld ?? "");
    }

    /// <summary>The words beside a tick that can't be taken off: the only book still ticked.</summary>
    public const string LastOne = "At least one code book is checked: tick another before unticking this one.";

    /// <summary>The words under the ticks: what unticking does.</summary>
    public const string Lead = "Untick a code book to leave it out of the check: if it applies to this building, it is listed as not checked and the design is never said to comply.";
}
