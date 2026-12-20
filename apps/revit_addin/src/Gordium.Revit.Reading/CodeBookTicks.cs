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
        var place = options?.Place?.Jurisdiction;
        // the draft's choice only if made here, as the ticks show it (Chosen)
        var here = draft?.Chosen(Marks.CodeBooks) is { } text && SavedBooks.For(text, place) is not null ? text : null;
        return ZoningLeftOut(Sent(here ?? held, place, Keys(options?.Codes)));
    }

    /// <summary>The place a check is sent with from these options: theirs, with its books the codes list ticks (the
    /// worker's place carries none). The one rule for the check (SetupRun.Place) and for the district the form says it
    /// rests on (SetupScreen.ZoneHeld), so the two never disagree on which saved books count (review round 8 of #542).</summary>
    public static PlaceInfo? PlaceSent(PlaceOptions? options) =>
        options?.Place is { } p ? p with { Books = Keys(options.Codes) } : null;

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

    /// <summary>The keys ticked now: the draft's choice made here, else the mark's, for this place; each one a book here
    /// (a key the place no longer has is dropped). None chosen, or none of them here: every book.</summary>
    public static IReadOnlySet<string> Ticked(SetupScreen screen, SetupDraft draft)
    {
        var books = Books(screen).Select(b => b.Key!).ToList();
        var chosen = Chosen(screen, draft) ?? screen.BooksHeld;
        return (Sent(chosen, screen.Place?.Jurisdiction, books) ?? books).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>The ticks chosen in the form and not saved yet, only when made at the place the form is at now, else null:
    /// a choice made at another place (the address changed since) never shows here, nor overwrites the one saved for
    /// this place (review round 2 of the ticks: it showed every book ticked, and Save erased the saved choice).</summary>
    public static string? Chosen(SetupScreen screen, SetupDraft draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(draft);
        return draft.Chosen(Marks.CodeBooks) is { } text && SavedBooks.For(text, screen.Place?.Jurisdiction) is not null ? text : null;
    }

    /// <summary>What Save writes for a choice made here: blank when it ticks every book here (every book, the books the
    /// place has later too), else the choice.</summary>
    public static string Written(SetupScreen screen, string chosen)
    {
        var books = Books(screen).Select(b => b.Key!).ToList();
        var ticked = Sent(chosen, screen.Place?.Jurisdiction, books) ?? books;
        return books.All(ticked.Contains) ? "" : chosen;
    }

    /// <summary>The draft's text with <paramref name="key"/> ticked or not, for this place, or null when that can't be: the
    /// last book ticked unticked (at least one is checked), or a key that isn't a book here.</summary>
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
        // always for this place, every book ticked too (Save writes that blank: Written), so a choice is never taken
        // for another place's
        return SavedBooks.Write(screen.Place!.Jurisdiction!, books.Where(ticked.Contains));
    }

    /// <summary>Whether the ticks chosen send other books than the mark does (Save writes them: counted with the facts,
    /// and a check waits for them). Compared by the books each sends here, never by their text (review of #457: a choice
    /// for another place kept in the mark, or a key the place no longer has, refused Check again for the same books, and
    /// Save erased the other place's choice). With no books shown, any choice made counts.</summary>
    public static bool Changed(SetupScreen screen, SetupDraft draft)
    {
        if (Chosen(screen, draft) is not { } chosen)
            return false;
        var books = Books(screen).Select(b => b.Key!).ToList();
        if (books.Count == 0)
            return Written(screen, chosen) != (screen.BooksHeld ?? "");
        var place = screen.Place?.Jurisdiction;
        var now = Sent(chosen, place, books) ?? books;
        var held = Sent(screen.BooksHeld, place, books) ?? books;
        return !now.ToHashSet(StringComparer.Ordinal).SetEquals(held);
    }

    /// <summary>The words beside an unticked book's title: it is left out of the check.</summary>
    public const string NotChecked = "Not checked";

    /// <summary>How an unticked book's row is drawn: its title and lines faded to this (its tick and "Not checked" not),
    /// so a book left out reads as out at a glance (Luke's polish of the ticks).</summary>
    public const double Faded = 0.5;

    /// <summary>The words beside a tick that can't be taken off: the only book still ticked.</summary>
    public const string LastOne = "At least one code book is checked: tick another before unticking this one.";

    /// <summary>The words under the ticks: what unticking does.</summary>
    public const string Lead = "Untick a code book to leave it out of the check: if it applies to this building, it is listed as not checked and the design is never said to comply.";
}
