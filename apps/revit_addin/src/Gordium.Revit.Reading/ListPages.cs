namespace Gordium.Revit.Reading;

// Step 3's list pages (Linear GOD-21; Ben approved the design on 2026-12-19): a list's Review opens its own page in place
// of step 3's cards, with "‹ Back" and its name on top, its actions pinned at the pane's foot. Revit-free: which page is
// open, what its header counts, what its Save writes and what step 3 says after it, decided and tested here. Nothing here
// writes: a page's Accept and Save write through the flow, as the inline Review did; Back keeps every pick in the draft.

/// <summary>Which list page is open (kept in the form's open set, one at most), what it counts and what its Save writes.</summary>
public static class ListPages
{
    /// <summary>The open set's keys: the page shown, the line step 3 says after an Accept or Save, where the keyboard goes
    /// on the next draw, and the "Hide answered" filter.</summary>
    public const string Prefix = "rooms.page:";
    public const string SavedPrefix = "rooms.saved:";
    public const string FocusTitleKey = "rooms.focus_title";
    public const string FocusCardPrefix = "rooms.focus_card:";
    public const string NeedsOnlyKey = "rooms.needs_only";

    /// <summary>A list longer than this offers "Hide answered" (Ben's design bar, 2026-12-19: a filter "when more than
    /// about 8 rows").</summary>
    public const int FilterAbove = 8;

    /// <summary>The filter's words. Not "Needs you only": step 3's card says "needs you" of a row Gordium can't pick, and
    /// the filter keeps Gordium's picks not accepted too (blank in the model): one word, one meaning.</summary>
    public const string NeedsOnly = "Hide answered";

    /// <summary>The key a list's page is kept by.</summary>
    public static string Key(string list) => Prefix + list;

    /// <summary>The list whose page is open, or null for step 3's cards.</summary>
    public static string? Open(IReadOnlyCollection<string> open)
    {
        ArgumentNullException.ThrowIfNull(open);
        return open.FirstOrDefault(k => k.StartsWith(Prefix, StringComparison.Ordinal)) is { } k ? k[Prefix.Length..] : null;
    }

    /// <summary>A list's page opened: any other closed, step 3's last "Saved" line gone, the keyboard to its title.</summary>
    public static void Show(ISet<string> open, string list)
    {
        ArgumentNullException.ThrowIfNull(open);
        Clear(open);
        open.Add(Key(list));
        open.Add(FocusTitleKey);
    }

    /// <summary>The page closed (‹ Back, Esc, the form's Back): step 3's cards again, the keyboard on the card it came
    /// from. Nothing written, nothing forgotten: the picks stay in the draft.</summary>
    public static void Close(ISet<string> open)
    {
        ArgumentNullException.ThrowIfNull(open);
        var was = Open([.. open]);
        Clear(open);
        if (was is not null)
            open.Add(FocusCardPrefix + was);
    }

    /// <summary>Written (the page's Accept or Save, committed whole): back to step 3, which says <paramref name="words"/>.</summary>
    public static void Saved(ISet<string> open, string words)
    {
        ArgumentNullException.ThrowIfNull(open);
        Close(open);
        open.Add(SavedPrefix + words);
    }

    /// <summary>Every list page key taken out (another step shown: its page is never kept behind it).</summary>
    public static void Clear(ISet<string> open)
    {
        ArgumentNullException.ThrowIfNull(open);
        foreach (var k in open.Where(k => k.StartsWith(Prefix, StringComparison.Ordinal) || k.StartsWith(SavedPrefix, StringComparison.Ordinal)
                                          || k.StartsWith(FocusCardPrefix, StringComparison.Ordinal) || k == FocusTitleKey || k == NeedsOnlyKey).ToList())
            open.Remove(k);
    }

    /// <summary>What step 3 says after a page's Accept or Save, or null.</summary>
    public static string? SavedLine(IReadOnlyCollection<string> open)
    {
        ArgumentNullException.ThrowIfNull(open);
        return open.FirstOrDefault(k => k.StartsWith(SavedPrefix, StringComparison.Ordinal)) is { } k ? k[SavedPrefix.Length..] : null;
    }

    /// <summary>"Saved 15 picks in Escape windows".</summary>
    public static string SavedWords(int n, string noun, string list) => $"Saved {Count(n, noun)} in {list}";

    /// <summary>"1 pick", "3 answers".</summary>
    public static string Count(int n, string noun) => n == 1 ? $"1 {noun}" : $"{n} {noun}s";

    /// <summary>What a list's answers are called: a pick for a one-pick or menu line, an answer for a tick list.</summary>
    public static string Noun(ChecklistLine? line) => line is { OnePick.Count: > 0 } or { Picks.Count: > 0 } ? "pick" : "answer";

    /// <summary>The writes a list's own Save makes now: exactly the share of Save and check's writes that is this list's
    /// (TickBoxes.AllWrites, split by list), so nothing is written that the last step's Save wouldn't write.</summary>
    public static IReadOnlyList<MarkWrite> Writes(SetupScreen screen, SetupDraft? draft, string list)
    {
        ArgumentNullException.ThrowIfNull(screen);
        if (list == RoomsMarks.SleepingKey)
            return SleepingRooms.Writes(screen.Rooms, draft);
        var line = screen.Lines.FirstOrDefault(l => l.Key == list);
        return line is null ? []
            : line.YesNo.Count > 0 ? TickBoxes.Writes(line, draft)
            : line.Picks.Count > 0 ? PickLists.Writes(line, draft)
            : [];
    }

    /// <summary>How many of a list's answers are not saved, as step 3's card and the page's Save say: a bedroom's or
    /// unit's pick one answer however many windows or doors it writes (its Yes and the room's others No; "1 picked by you"
    /// on the card is "1 unsaved pick", never 2), any other element one each. 0 exactly when its Save writes nothing.</summary>
    public static int Unsaved(SetupScreen screen, SetupDraft? draft, string list)
    {
        var writes = Writes(screen, draft, list);
        if (writes.Count == 0 || screen.Lines.FirstOrDefault(l => l.Key == list) is not { OnePick.Count: > 0 } line)
            return writes.Count;
        var picked = OnePicks.Writes(line, draft).Select(w => w.Element).ToHashSet(StringComparer.Ordinal);
        return writes.Count - picked.Count + line.OnePick.Count(g => g.Members.Any(picked.Contains));
    }

    /// <summary>The card's line for answers not saved: "3 unsaved picks", or null.</summary>
    public static string? UnsavedWords(int n, string noun) => n <= 0 ? null : $"{Count(n, noun).Replace(" ", " unsaved ", StringComparison.Ordinal)}";

    /// <summary>A one-pick row that needs the architect: one they must choose, or Gordium's pick not accepted yet (blank
    /// in the model until then).</summary>
    public static bool Needs(PickRowView r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return r.State is PickState.NeedsYou or PickState.GordiumsPick;
    }

    /// <summary>A tick box that needs the architect: not answered, or a suggestion not accepted yet.</summary>
    public static bool Needs(TickBox b)
    {
        ArgumentNullException.ThrowIfNull(b);
        return b.Answer == TickAnswer.Blank || b.Pending;
    }

    /// <summary>A menu row that needs the architect: nothing shown (and no word for none), or a suggestion not accepted.</summary>
    public static bool Needs(PickBox b, string? noneWord)
    {
        ArgumentNullException.ThrowIfNull(b);
        return b.Shown is null && noneWord is null || b.Pending;
    }

    /// <summary>How many of a list's rows need the architect, of how many it shows (the page's header): a bedroom's or
    /// unit's row and every other window or door; a room; a menu's element; a line's elements not set.</summary>
    public static (int Need, int Total) Counts(SetupScreen screen, SetupDraft? draft, string list)
    {
        ArgumentNullException.ThrowIfNull(screen);
        if (list == RoomsMarks.SleepingKey)
        {
            var rooms = TickBoxes.Sleeping(screen.Rooms, draft);
            return (rooms.Boxes.Count(Needs), rooms.Boxes.Count);
        }
        var line = screen.Lines.FirstOrDefault(l => l.Key == list);
        if (line is null)
            return (0, 0);
        if (line.YesNo.Count > 0)
        {
            var ticks = TickBoxes.Of(line, draft);
            var rows = line.OnePick.Count > 0 ? OnePicks.Rows(line, draft) : [];
            return (rows.Count(Needs) + ticks.Boxes.Count(Needs) + ticks.FoldedNos.Count, rows.Count + ticks.Boxes.Count + ticks.FoldedNos.Count);
        }
        if (line.Picks.Count > 0)
        {
            var picks = PickLists.Of(line, draft);
            return (picks.NotAnswered, picks.Boxes.Count);
        }
        return (line.Unset.Count, line.Unset.Count + line.SavedIds.Count);
    }

    /// <summary>The page's header count, in the amber line's words (a suggestion not accepted is not answered): "9 of 12
    /// not answered yet", or "All answered". Never "needs you", which step 3's card says only of a row Gordium can't pick.</summary>
    public static string Progress(int need, int total) => need <= 0 ? "All answered" : $"{need} of {total} not answered yet";
}
