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

    /// <summary>A folded drop-down list of a page ("rooms.fold:escape_opening:Windows"): kept through redraws, let go
    /// with the page (Clear), so a page opens again with its lists open (review round 1 of #569).</summary>
    public const string FoldPrefix = "rooms.fold:";

    /// <summary>A list longer than this offers "Hide answered" (Ben's design bar, 2026-12-19: a filter "when more than
    /// about 8 rows").</summary>
    public const int FilterAbove = 8;

    /// <summary>The filter's words. Not "Needs you only": step 3's card says "needs you" of a row Gordium can't pick, and
    /// the filter keeps Gordium's picks not accepted too (blank in the model): one word, one meaning.</summary>
    public const string NeedsOnly = "Hide answered";

    /// <summary>The key a list's page is kept by.</summary>
    public static string Key(string list) => Prefix + list;

    /// <summary>The list page step 3 shows: the one open while its list is still on the screen (the sleeping rooms', or a
    /// line of <see cref="RoomsMarks.Marks"/>); one whose list left the model forgotten, never reopened unasked when it
    /// comes back (review round 2), and step 3's cards shown.</summary>
    public static string? Keep(ISet<string> open, SetupScreen screen)
    {
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(screen);
        if (Open([.. open]) is not { } key)
            return null;
        if (key == RoomsMarks.SleepingKey || RoomsMarks.Marks(screen).Any(l => l.Key == key))
            return key;
        Clear(open);
        return null;
    }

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

    /// <summary>The keys of the rows and chips the architect changed on the page open now.</summary>
    public const string TouchedPrefix = "rooms.touched:";

    /// <summary>The keys of the chips holding a saved Yes the architect clicked (RoomChips.HeldKey): the page says how
    /// to change one, until it is left.</summary>
    public const string HeldPrefix = "rooms.held:";

    /// <summary>A row or chip changed on the page: kept in view under "Hide answered" until the page is left (Revit
    /// walkthrough test16: a chip ticked under the filter vanished at once, its new answer unseen).</summary>
    public static void Touch(ISet<string> open, string id)
    {
        ArgumentNullException.ThrowIfNull(open);
        open.Add(TouchedPrefix + id);
    }

    /// <summary>Whether a row or chip shows: the filter off, or it needs the architect, or they changed it on this page.</summary>
    public static bool Shown(IReadOnlySet<string> open, string id, bool needs)
    {
        ArgumentNullException.ThrowIfNull(open);
        return !open.Contains(NeedsOnlyKey) || needs || open.Contains(TouchedPrefix + id);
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

    /// <summary>Written (the page's Accept or Save, committed whole): back to step 3, which says <paramref name="words"/>.
    /// Only from that list's page or step 3's cards: a write Revit committed late never closes another list's page the
    /// architect has opened since (the pane's top still says it was saved; review round 1 of the list pages).</summary>
    public static void Saved(ISet<string> open, string list, string words)
    {
        ArgumentNullException.ThrowIfNull(open);
        if (Open([.. open]) is { } now && now != list)
            return;
        Close(open);
        open.Add(SavedPrefix + words);
    }

    /// <summary>Every list page key taken out (another step shown: its page is never kept behind it).</summary>
    public static void Clear(ISet<string> open)
    {
        ArgumentNullException.ThrowIfNull(open);
        foreach (var k in open.Where(k => k.StartsWith(Prefix, StringComparison.Ordinal) || k.StartsWith(SavedPrefix, StringComparison.Ordinal)
                                          || k.StartsWith(FocusCardPrefix, StringComparison.Ordinal) || k.StartsWith(TouchedPrefix, StringComparison.Ordinal)
                                          || k.StartsWith(HeldPrefix, StringComparison.Ordinal)
                                          || k.StartsWith(ConfirmPrefix, StringComparison.Ordinal) || k.StartsWith(FoldPrefix, StringComparison.Ordinal)
                                          || k == FocusTitleKey || k == NeedsOnlyKey).ToList())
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

    /// <summary>A pick page's one Accept said: "Saved 1 pick and 6 answers in Escape windows" (its picks, and the other
    /// windows' and doors' suggestions taken with them); either alone as <see cref="SavedWords(int, string, string)"/>.</summary>
    public static string SavedWords(int picks, int answers, string list) =>
        picks <= 0 ? SavedWords(answers, "answer", list) : answers <= 0 ? SavedWords(picks, "pick", list)
            : $"Saved {Count(picks, "pick")} and {Count(answers, "answer")} in {list}";

    /// <summary>"1 pick", "3 answers".</summary>
    public static string Count(int n, string noun) => n == 1 ? $"1 {noun}" : $"{n} {noun}s";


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

    /// <summary>A list's own answers forgotten from the draft once its Save wrote them whole (never before: a Save refused
    /// keeps them). Kept, they would stand over a Ctrl+Z or a later change in Properties, show "unsaved" again and be
    /// written back by Save and check (review round 1 of the list pages).</summary>
    public static void Forget(SetupScreen screen, SetupDraft draft, string list)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(draft);
        if (list == RoomsMarks.SleepingKey)
            draft.ForgetList(null);
        else if (screen.Lines.FirstOrDefault(l => l.Key == list) is { } line)
            draft.ForgetList(line.Mark);
    }

    /// <summary>How many of a list's answers are not saved, as step 3's card says: a menu's pick, a box ticked or
    /// unticked, each one. 0 exactly when Save and check writes nothing of the list's (a flat tick list's own Save writes
    /// its unticked boxes No too: FlatTicks.SaveWrites).</summary>
    public static int Unsaved(SetupScreen screen, SetupDraft? draft, string list) => UnsavedParts(screen, draft, list) is var (p, a) ? p + a : 0;

    /// <summary><see cref="Unsaved"/> split: a row's or a menu's pick, and any other answer (a chip ticked, a room), so a
    /// page with both says "1 pick and 3 answers", never "4 picks" (review round 2: three chips read "Save 3 picks").</summary>
    public static (int Picks, int Answers) UnsavedParts(SetupScreen screen, SetupDraft? draft, string list)
    {
        ArgumentNullException.ThrowIfNull(screen);
        // the rooms: the architect's own ticks and statement alone, never Gordium's pre-ticks (written by Save too, but
        // no answer of theirs: the card never says "4 unsaved answers" on a first visit; review round 1)
        if (list == RoomsMarks.SleepingKey)
            return (0, SleepingRooms.Writes(screen.Rooms, draft).Count(w => screen.Rooms.FirstOrDefault(r => r.Id == w.Element) is { } r
                                                                     && (r.ByYou || draft?.StatedNot(r.Id, r.Name) == true && !r.Ticked)));
        var writes = Writes(screen, draft, list);
        var line = screen.Lines.FirstOrDefault(l => l.Key == list);
        if (writes.Count == 0 || line is null)
            return (0, 0);
        if (line.Picks.Count > 0 && line.YesNo.Count == 0)
            return (writes.Count, 0);                            // a menu line: each a pick
        return (0, writes.Count);                                // a tick list's: each box an answer
    }

    /// <summary>"1 pick and 3 answers", "2 picks", "3 answers" (with <paramref name="unsaved"/>, "1 unsaved pick and 3
    /// unsaved answers").</summary>
    public static string PartsWords(int picks, int answers, bool unsaved = false)
    {
        var u = unsaved ? "unsaved " : "";
        string C(int n, string noun) => n == 1 ? $"1 {u}{noun}" : $"{n} {u}{noun}s";
        return picks > 0 && answers > 0 ? $"{C(picks, "pick")} and {C(answers, "answer")}" : picks > 0 ? C(picks, "pick") : C(answers, "answer");
    }

    /// <summary>The card's line for a list's answers not saved ("1 unsaved pick and 3 unsaved answers"), or null.</summary>
    public static string? UnsavedWords(SetupScreen screen, SetupDraft? draft, string list) =>
        UnsavedParts(screen, draft, list) is var (p, a) && p + a > 0 ? PartsWords(p, a, unsaved: true) : null;

    /// <summary>What a list's Save says it saved, counted from the model as written then (SetupFlow.SaveList re-reads it
    /// first: a change made in Properties since the page was drawn is never counted; review round 2): the rooms by the
    /// rooms marked, any other list by its picks and answers.</summary>
    public static string SavedNow(SetupScreen screen, SetupDraft? draft, string list, string name) =>
        list == RoomsMarks.SleepingKey ? SavedWords(Writes(screen, draft, list).Count, "room", name)
            : UnsavedParts(screen, draft, list) is var (p, a) ? SavedWords(p, a, name) : "";

    /// <summary>The card's line for answers not saved: "3 unsaved picks", or null.</summary>
    public static string? UnsavedWords(int n, string noun) => n <= 0 ? null : $"{Count(n, noun).Replace(" ", " unsaved ", StringComparison.Ordinal)}";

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
        if (FlatTicks.Applies(line))
            return FlatTicks.Counts(line, draft);
        if (line.YesNo.Count > 0)
        {
            var ticks = TickBoxes.Of(line, draft);
            return (ticks.Boxes.Count(Needs), ticks.Boxes.Count);
        }
        if (line.Picks.Count > 0)
        {
            var picks = PickLists.Of(line, draft);
            return (picks.NotAnswered, picks.Boxes.Count);
        }
        // the card's own count, in the line's own unit (a per-type line's types, never their elements: walkthrough
        // test16 said "33 of 93" under a card saying "2 types")
        return (Math.Max(0, line.Total - line.Set), line.Total);
    }

    /// <summary>The page's header count, in the amber line's words (a suggestion not accepted is not answered): "9 of 12
    /// not answered yet", or "All answered". Never "needs you", which step 3's card says only of a row Gordium can't pick.</summary>
    public static string Progress(int need, int total) => need <= 0 ? "All answered" : $"{need} of {total} not answered yet";

    /// <summary>The ink of step 3's done marks ("In model", "Saved 15 picks", ALL SET and its ●): grey and never ✓, never the
    /// pass green, which means a rule measured and passed (design audit, 2026-12-19); amber stays for needs you.</summary>
    public const string DoneInk = PanelTokens.TextMuted;

    /// <summary>The foot's button going back when nothing on the page is left to accept (then the primary).</summary>
    public const string Done = "Done";

    /// <summary>Tags of the foot's buttons that answer, in the order one is made primary: Accept, Save (a flat tick
    /// list's Save too), "The unticked ones are No". Showing in the model, or taking a No back, never is (Ben, 2026-12-19).</summary>
    public static readonly IReadOnlyList<string> Answering = [AcceptTag, SaveTag, PageSaveTag, AllNoTag];

    /// <summary>The foot's buttons' tags.</summary>
    public const string AcceptTag = "setup.rooms_accept_all", SaveTag = "setup.page_save", AllNoTag = "setup.ticks_all_no",
                        PageSaveTag = "setup.flat_save";

    /// <summary>Whether the foot's Back is the primary "Done": nothing on the page answers (no Accept, Save, statement)
    /// and nothing is left not answered. A page still counting "3 of 5 not answered yet" keeps a plain Back (review
    /// round 2: a primary Done there read as finished).</summary>
    public static bool BackIsDone(bool noAnswering, int need) => noAnswering && need <= 0;

    /// <summary>What a page's Accept writes (Revit walkthrough test16: "Accept 14" left the architect's own pick unsaved,
    /// the card still under Needs you): Gordium's suggestions accepted and the page's own answers not saved, as one undo
    /// step; where both write one element's mark, the architect's answer, never Gordium's.</summary>
    public static IReadOnlyList<MarkWrite> AcceptWrites(SetupScreen screen, SetupDraft? draft, string list, IReadOnlyList<Suggestion> accepted)
    {
        ArgumentNullException.ThrowIfNull(accepted);
        var own = Writes(screen, draft, list);
        var mine = Answered(screen, draft, list);
        return [.. SetupWrites.Accept(accepted).Where(w => !mine.Contains((w.Element, w.Mark.Guid))), .. own];
    }

    /// <summary>Whether the architect picked a word on the suggestion's element, as its menu box shows the pick: under
    /// the name it was picked (an element renamed since shows its suggestion again, and either Accept takes it: review
    /// round 4, the two Accepts disagreed). An element no menu lists: any pick of it (the strict side).</summary>
    public static bool PickedOn(SetupScreen screen, SetupDraft? draft, Suggestion suggestion)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(suggestion);
        if (draft is null)
            return false;
        var boxes = screen.Lines.Where(l => l.Mark.Guid == suggestion.Mark.Guid).SelectMany(l => l.Picks)
                                .Where(e => e.Id == suggestion.Element).ToList();
        return boxes.Count == 0 ? draft.HasPick(suggestion.Mark, suggestion.Element)
                                : boxes.Any(e => draft.Picked(suggestion.Mark, e.Id, e.Name) is not null);
    }

    /// <summary>The elements and marks the architect answered on the page: each the page's own Save writes, and each
    /// picked on a menu even where the pick writes nothing (Not an exit over a blank Exit: review round 1 of GOD-98, a
    /// page's Accept wrote Gordium's suggested exit over the architect's refusal). Gordium's suggestion is never taken
    /// over either.</summary>
    private static HashSet<(string, Guid)> Answered(SetupScreen screen, SetupDraft? draft, string list)
    {
        var set = Writes(screen, draft, list).Select(w => (w.Element, w.Mark.Guid)).ToHashSet();
        if (draft is not null && screen.Lines.FirstOrDefault(l => l.Key == list) is { Picks.Count: > 0 } line)
            // a pick as its box shows it, under the name it was picked (round 3: a renamed element's old pick counted)
            foreach (var e in line.Picks.Where(e => draft.Picked(line.Mark, e.Id, e.Name) is not null))
                set.Add((e.Id, line.Mark.Guid));
        return set;
    }

    /// <summary>What step 3 says once a page's Accept is written: Gordium's picks and answers (<paramref name="picks"/>,
    /// <paramref name="answers"/>, less any the architect's own answer replaces) with the page's own not saved.</summary>
    public static string AcceptSaid(SetupScreen screen, SetupDraft? draft, string list, IReadOnlyList<Suggestion> accepted, int picks, int answers, string name)
    {
        ArgumentNullException.ThrowIfNull(accepted);
        var (p, a) = UnsavedParts(screen, draft, list);
        var mine = Answered(screen, draft, list);
        var replaced = SetupWrites.Accept(accepted).Count(w => mine.Contains((w.Element, w.Mark.Guid)));
        var fromAnswers = Math.Min(replaced, answers);
        return SavedWords(Math.Max(0, picks - (replaced - fromAnswers)) + p, answers - fromAnswers + a, name);
    }

    /// <summary>A needs-you card's line for a chip or menu list: a line the page can't count whole (the exits: none
    /// marked needs one, though no door is blank; a room to clear, never counted as not answered) its own words, first
    /// (review round 2 of the walkthrough fixes: a corridor's function to clear read "All answered"); else "All
    /// answered" only where the page answers every one and some are not saved yet (walkthrough test16: "1 suggested"
    /// over "All answered"); one the page says nothing is left on its own words; else the page's count.</summary>
    public static string CardLine(SetupScreen screen, SetupDraft? draft, ChecklistLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (line.CountWords is not null)
            return RoomsMarks.OwnLine(line, NotAnswered(screen, draft, line.Key, line.Suggestions).Count);
        var (need, total) = Counts(screen, draft, line.Key);
        if (need <= 0 && Unsaved(screen, draft, line.Key) > 0)
            return RoomsMarks.NeedsLine(line, 0, total);
        return need <= 0 ? RoomsMarks.NeedsLine(line) : RoomsMarks.NeedsLine(line, need, total);
    }

    /// <summary>A menu page's suggestions its Accept takes: those on an element whose mark the architect hasn't
    /// answered on the page (review round 2 of the walkthrough fixes: "Accept all 14 and save 1 pick" counted the
    /// picked row twice, though 14 were written).</summary>
    public static IReadOnlyList<Suggestion> NotAnswered(SetupScreen screen, SetupDraft? draft, string list, IReadOnlyList<Suggestion> suggestions)
    {
        ArgumentNullException.ThrowIfNull(suggestions);
        var mine = Answered(screen, draft, list);
        return [.. suggestions.Where(x => !SetupWrites.Accept([x]).Any(w => mine.Contains((w.Element, w.Mark.Guid))))];
    }

    /// <summary>A page's Accept with its own answers not saved: "Accept 14 and save 1 pick" (it writes both).</summary>
    public static string AcceptLabel(string accept, SetupScreen screen, SetupDraft? draft, string list) =>
        UnsavedParts(screen, draft, list) is var (p, a) && p + a > 0 ? $"{accept} and save {PartsWords(p, a)}" : accept;

    /// <summary>The Accept's tooltip with its own answers not saved: it says it writes them too (where one answers what a
    /// suggestion would, the answer is written).</summary>
    public static string AcceptTip(string tip, SetupScreen screen, SetupDraft? draft, string list) =>
        UnsavedParts(screen, draft, list) is var (p, a) && p + a > 0
            ? $"{tip} It also saves your {PartsWords(p, a)} on this page, in the same undo step; where yours answers what a suggestion would, yours is written."
            : tip;

    /// <summary>The tag of the foot's primary among its buttons' tags, or null: then "Done" is.</summary>
    public static string? Primary(IReadOnlyList<string?> tags) => Answering.FirstOrDefault(tags.Contains);

    /// <summary>The amber line under chips not answered: what that leaves (the count is the head's).</summary>
    public const string ChipsWhy = "A room with an empty box is not answered, so its rules need review until you answer it.";

    /// <summary>The amber line under menu rows not answered.</summary>
    public const string PicksWhy = "A row with no pick is not answered, so its rules need review until you pick one.";

    /// <summary>The open set's key of a flat tick list's Save confirmation, shown in the page's foot.</summary>
    public static string ConfirmKey(string list) => ConfirmPrefix + list;

    /// <summary>The confirmations' keys' start (taken out with the page's other keys: <see cref="Clear"/>).</summary>
    public const string ConfirmPrefix = "rooms.confirm:";
}
