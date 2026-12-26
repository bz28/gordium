namespace Gordium.Revit.Reading;

// Step 3's Escape windows and Unit entry doors pages as flat tick lists (Ben, 2026-12-20, replacing #541's pick menu per
// bedroom and per apartment): one list of every window (or door) asked, sorted by apartment and room so a bedroom's sit
// together, each a tick box. Ticked is Yes; when the page is saved, every one left unticked is No (Ben: it's on the
// architect to tick). Before then nothing is written, and a box neither ticked nor answered in the model shows "not
// answered": the model still holds a blank, so its rules need review (a blank is never read as No by the checker:
// model_measurement interior _given stops the whole list). Gordium's pre-ticks look like the architect's own ticks
// (Ben, 2026-12-20: one line at the top says Gordium pre-ticked them), and the Save's confirmation counts those never
// touched. The confirmation names what is saved as No and every bedroom (or unit) left with no Yes, which fails
// (packages/design_checker/tests/test_unticked_is_no.py). Revit-free: decided and tested here; RoomsStep draws it.

/// <summary>Where a row's tick comes from.</summary>
public enum FlatSource
{
    /// <summary>The model holds Yes or No (saved earlier, or set in Properties).</summary>
    Saved,

    /// <summary>The architect ticked or unticked it on the page: in the draft, written on Save.</summary>
    Yours,

    /// <summary>Blank in the model, ticked by Gordium's reading (its suggested Yes): Save writes it Yes unless unticked.</summary>
    PreTicked,

    /// <summary>Blank in the model, not ticked: not answered until Save, which writes it No.</summary>
    NotAnswered,
}

/// <summary>One window's or door's row.</summary>
/// <param name="E">The element.</param>
/// <param name="Ticked">The box is ticked (Yes).</param>
/// <param name="Source">Where the tick comes from.</param>
/// <param name="Why">Why it shows what it shows, in plain words (its hover).</param>
public sealed record FlatRow(YesNoElement E, bool Ticked, FlatSource Source, string Why)
{
    /// <summary>The model still holds a blank here (a pre-tick, or not answered): its rules need review until Save.</summary>
    public bool Needs => Source is FlatSource.PreTicked or FlatSource.NotAnswered;
}

/// <summary>A row as the confirmation showed it: what Save may write for a window or door blank in the model (only
/// while it keeps the name it had: one renamed or drawn since is never written).</summary>
public sealed record SeenRow(string Id, string Name, bool Ticked, bool PreTicked);

/// <summary>What a page's Save will do, said before it does it.</summary>
/// <param name="Writes">The writes, exactly (<see cref="FlatTicks.SaveWrites"/>).</param>
/// <param name="Yes">How many it writes Yes.</param>
/// <param name="No">How many it writes No.</param>
/// <param name="PreTicks">How many of the Yes are Gordium's pre-ticks the architect never touched.</param>
/// <param name="Without">Every bedroom (or unit) left with no Yes once saved: none can pass.</param>
/// <param name="Text">The confirmation's words: what would fail first, then the Nos (each named, or counted with the list
/// folded under it), the Yes, and the question.</param>
/// <param name="NoNames">Every No, named ("WN33 in Bedroom 2, Apt 304"), in the model's order.</param>
/// <param name="Folded">Whether the Nos are counted in <paramref name="Text"/> and named in a list folded under it
/// (more than <see cref="FlatTicks.NamedInline"/>), else named in it.</param>
public sealed record SaveConfirmation(IReadOnlyList<MarkWrite> Writes, int Yes, int No, int PreTicks, IReadOnlyList<NeedsOne> Without, string Text,
                                      IReadOnlyList<string> NoNames, bool Folded);

public static class FlatTicks
{
    /// <summary>The escape windows' line key (the exit doors': <see cref="TickBoxes.ExitDoorKey"/>).</summary>
    public const string EscapeKey = "escape_opening";

    /// <summary>Whether a line is drawn as a flat tick list: the escape openings and the exit doors.</summary>
    public static bool Applies(ChecklistLine? line) => line is { YesNo.Count: > 0 } && line.Key is EscapeKey or TickBoxes.ExitDoorKey;

    /// <summary>Each row, in the line's order (by apartment and room: Setup). The architect's own tick first (a statement
    /// of No from before reads as theirs), then what the model holds, then Gordium's suggested Yes (pre-ticked); else
    /// not answered. A suggested No is no tick: left unticked, it is not answered like any other.</summary>
    public static IReadOnlyList<FlatRow> Rows(ChecklistLine line, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(line);
        var suggested = line.Suggestions.Where(x => !x.OnType && x.Value.Integer == 1)
                            .GroupBy(x => x.Element, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        return [.. line.YesNo.Select(e =>
        {
            if (Mine(line, draft, e) is { } mine)
                return new FlatRow(e, mine, FlatSource.Yours, mine ? "Ticked by you: saved as Yes when you save" : "Unticked by you: saved as No when you save");
            if (e.Value is { } held)
                return new FlatRow(e, held, FlatSource.Saved, held ? $"{TickBoxes.Short(line.Mark)}: Yes in the model" : $"{TickBoxes.Short(line.Mark)}: No in the model");
            if (suggested.TryGetValue(e.Id, out var s))
                return new FlatRow(e, true, FlatSource.PreTicked, $"Pre-ticked by Gordium: {s.Basis}. Saved as Yes when you save, unless you untick it.");
            return new FlatRow(e, false, FlatSource.NotAnswered, "Not answered: saved as No when you save, unless you tick it. Until then its rules need review.");
        })];
    }

    /// <summary>The architect's own answer for an element: their tick, or their statement of No over a blank.</summary>
    private static bool? Mine(ChecklistLine line, SetupDraft? draft, YesNoElement e) =>
        draft?.MarkTick(line.Mark, e.Id, e.Name) ?? (e.Value is null && draft?.StatedMarkNo(line.Mark, e.Id, e.Name) == true ? false : null);

    /// <summary>A row's words: its mark, its size and its room, with its apartment ("WN32 · 3'-0\" × 5'-0\" · Bedroom 2,
    /// Apt 304": Ben, 2026-12-20). The list is flat, no headings: the row says where it is.</summary>
    public static string Label(FlatRow r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return string.Join(" · ", new[] { Mark(r.E), r.E.Size, Where(r.E) }.Where(x => !string.IsNullOrWhiteSpace(x)));
    }

    /// <summary>A window's or door's mark as the plans tag it ("WN32"), else a short name from its family.</summary>
    private static string Mark(YesNoElement e) => e.Tag is { Length: > 0 } t ? t : TickBoxes.ChipName(e.Name);

    /// <summary>Its room as a row says it: "Bedroom 2, Apt 304" in an apartment, else the room's name and number; "" for
    /// one that serves no room.</summary>
    private static string Where(YesNoElement e)
    {
        var room = RoomNames.NormalCase(e.Place ?? "");
        return string.IsNullOrWhiteSpace(room) ? "" : e.Unit is { Length: > 0 } u ? $"{room}, Apt {u}" : room;
    }

    /// <summary>A row's name to a screen reader: its words, its level where no apartment says where it is, and the
    /// question ("WN32 · 3'-0\" × 5'-0\" · Bedroom 2, Apt 304: escape opening"), the same however it is ticked.</summary>
    public static string AccessibleName(ChecklistLine line, FlatRow r)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(r);
        var level = r.E.Unit is null && !string.IsNullOrEmpty(r.E.Group) ? $", {r.E.Group}" : "";
        return $"{Label(r)}{level}: {TickBoxes.Short(line.Mark).ToLowerInvariant()}";
    }

    /// <summary>A window or door saved as No, as the confirmation names it: "WN33 in Bedroom 2, Apt 304", "D05".</summary>
    public static string NoName(YesNoElement e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return e.Place == SetupChecklist.UnsurePlace ? $"{Mark(e)} ({SetupChecklist.UnsurePlace})"
            : Where(e) is { Length: > 0 } w ? $"{Mark(e)} in {w}" : Mark(e);
    }

    /// <summary>A row's state to a screen reader.</summary>
    public static string Status(FlatRow r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return r.Source switch
        {
            FlatSource.NotAnswered => NotAnsweredWord,
            FlatSource.PreTicked => "ticked by Gordium, not saved",
            FlatSource.Yours => r.Ticked ? "ticked, not saved" : "unticked, not saved",
            _ => r.Ticked ? "Yes, saved" : "No, saved",
        };
    }

    /// <summary>The small word beside a box not answered (never "No": a blank is never shown as No).</summary>
    public const string NotAnsweredWord = "not answered";

    /// <summary>What needs one: "bedroom" or "unit".</summary>
    private static string Needer(string key, int n) => key == TickBoxes.ExitDoorKey ? n == 1 ? "unit" : "units" : n == 1 ? "bedroom" : "bedrooms";

    /// <summary>What a needer needs: "an escape opening" (a window or a door: the one Escape openings page lists both,
    /// review round 1 of #569), "an exit door".</summary>
    private static string Needed(string key) => key == TickBoxes.ExitDoorKey ? "an exit door" : "an escape opening";

    /// <summary>The page's header line: "4 of 6 bedrooms have an escape opening ticked" (a pre-tick counts: it is shown
    /// ticked), "1 of 2 units have an exit door ticked"; with nothing that needs one, null (the page counts what is not
    /// answered instead).</summary>
    public static string? Header(ChecklistLine line, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(line);
        var needs = Bedrooms(line, draft);
        if (needs.Count == 0)
            return null;
        var ticked = Rows(line, draft).Where(r => r.Ticked).Select(r => r.E.Id).ToHashSet(StringComparer.Ordinal);
        var n = needs.Count(g => g.Members.Any(ticked.Contains));
        var m = needs.Count;
        return $"{n} of {m} {Needer(line.Key, m)} {(m == 1 ? "has" : "have")} {Needed(line.Key)} ticked";
    }

    /// <summary>The one line at the top saying what Gordium pre-ticked (Ben, 2026-12-20: no word on each row), while any
    /// row still shows one; else null. Ben's words, "the largest window in each bedroom", and "(or the one noted EGRESS)"
    /// added only where a pre-tick shown came from the architect's own note (review round 1 of #546).</summary>
    public static string? PreTickLine(ChecklistLine line, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(line);
        var shown = Rows(line, draft).Where(r => r.Source == FlatSource.PreTicked).Select(r => r.E.Id).ToHashSet(StringComparer.Ordinal);
        if (shown.Count == 0)
            return null;
        var noted = line.Suggestions.Any(x => !x.OnType && x.Noted && x.Value.Integer == 1 && shown.Contains(x.Element));
        return line.Key == TickBoxes.ExitDoorKey
            ? $"Gordium pre-ticked each door to the outside on the entry level{(noted ? " (and each door noted EGRESS)" : "")}. Check them, then Save."
            : $"Gordium pre-ticked the largest window in each bedroom{(noted ? " (or the one noted EGRESS)" : "")}. Check them, then Save.";
    }

    /// <summary>The line under the list: what Save does with an unticked box, and what a blank leaves until then.</summary>
    public static string SaveRule(string key) => key == TickBoxes.ExitDoorKey
        ? "When you save, every door left unticked is saved as No. Until then a door marked “not answered” is blank in the model, so its rules need review."
        : "When you save, every window or door left unticked is saved as No. Until then a pre-tick, and one marked “not answered”, is blank in the model, so its rules need review.";

    /// <summary>The rows as the page shows them now, for the confirmation to hold (<see cref="SaveWrites"/>).</summary>
    public static IReadOnlyList<SeenRow> Seen(IReadOnlyList<FlatRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return [.. rows.Select(r => new SeenRow(r.E.Id, r.E.Name, r.Ticked, r.Source == FlatSource.PreTicked))];
    }

    /// <summary>What the page's Save writes, from the model read now: the architect's own ticks and unticks (as Save and
    /// check would write them: <see cref="TickBoxes.Writes"/>); then each window or door still blank in the model that
    /// the confirmation showed (<paramref name="seen"/>), under the same name, as it showed it: ticked Yes, unticked
    /// No. Never one the confirmation didn't show (drawn or renamed since): it stays blank. Never one the model has
    /// answered since (set in Properties): the model's answer stands.</summary>
    public static IReadOnlyList<MarkWrite> SaveWrites(ChecklistLine line, SetupDraft? draft, IReadOnlyList<SeenRow> seen)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(seen);
        var shown = seen.GroupBy(s => s.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var writes = new List<MarkWrite>();
        foreach (var e in line.YesNo)
        {
            var want = Mine(line, draft, e);
            if (want is null && e.Value is null && shown.TryGetValue(e.Id, out var s) && s.Name == e.Name)
                want = s.Ticked;
            if (want is { } y && y != e.Value)
                writes.Add(new MarkWrite(e.Id, false, line.Mark, new MarkValue(true, y ? 1 : 0), e.Name));
        }
        return writes;
    }

    /// <summary>What needs one now: every dwelling unit; every room the Sleeping rooms page shows ticked, the
    /// architect's own tick there (saved or not) over how the model alone shows it (review round 1 of #546: a room ticked
    /// there but not saved was never named).</summary>
    public static IReadOnlyList<NeedsOne> Bedrooms(ChecklistLine line, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(line);
        return [.. line.NeedsOne.Where(g => line.Key == TickBoxes.ExitDoorKey ? g.Taken : draft?.RoomTick(g.Key) ?? g.Taken)];
    }

    // ---- a bedroom with no escape window linked (GOD-72, Iwo; wording by the orchestrator, 2026-12-24): named at the top of
    // the Escape openings page, with Show in model and what to check in Revit. Nothing on the page clears it: no window
    // or door of the model is beside the room, so there is nothing to tick; it goes only once a read links one to the
    // room (or the Sleeping rooms page says it is no bedroom). It never makes BCNYS 1031.2 pass: the checker reads the
    // openings, not this row (packages/design_checker/tests/test_building_escape_openings.py: no window linked fails or
    // needs review, never passes).

    /// <summary>The words under each such bedroom: what to check in Revit, then run the check again (never the header
    /// button's name: <see cref="CheckWords.RunAgain"/>).</summary>
    public const string UnlinkedHelp = $"Gordium found no window to the outside beside this room (a window into another room can't be its escape " +
        "opening). In Revit, check that the room's boundary " +
        "reaches the window's wall (walls Room Bounding), that the room and the window are in the same phase, and that " +
        $"the window's escape mark is filled in. Then {CheckWords.RunAgain}.";

    /// <summary>Its help for <paramref name="g"/>: <see cref="UnlinkedHelp"/>, or, where a window or door whose room isn't
    /// known may be its (<see cref="NeedsOne.Maybe"/>, GOD-220), words that say so (the merge of #681 and #709's review:
    /// "found no window to the outside beside this room" was untrue then).</summary>
    public static string UnlinkedHelpFor(NeedsOne g)
    {
        ArgumentNullException.ThrowIfNull(g);
        if (g.Maybe.Count == 0)
            return UnlinkedHelp;
        var one = g.Maybe.Count == 1;
        var (them, these, rooms, escape, each, the, sky) = one
            ? ("1 window or door", "that opening", "that opening's room is", "escape opening", "that opening's", "the opening",
               "the skylight's placement point is inside the skylight's room")
            : ($"{g.Maybe.Count} windows or doors", "those openings", "those openings' rooms are", "escape openings", "each opening's",
               "each opening", "each skylight's placement point is inside that skylight's room");
        // what Gordium refuses (InteriorReader.Beside, Outlines; three wording rounds on the merge of #681 and #709): the
        // opening's wall not Room Bounding (the room then on both sides), a wall between two rooms meeting it within its
        // width, a room beside it whose outline isn't read; a skylight's placement point not inside its room
        return $"Gordium found no window to the outside known to be this room's. {them} marked \"{SetupChecklist.UnsurePlace}\" in " +
               $"the lists below may be this room's. Until {rooms} known, the check can't count {these} as this room's {escape}. " +
               $"In Revit, check {each} room (its From Room or To Room), that {(one ? "the opening's" : each)} wall is set Room " +
               $"Bounding (or, for a skylight, that {sky}), with no wall between two rooms meeting that wall within the opening's " +
               $"width, that the rooms beside {the} (for a skylight, every room on its level) have outlines Gordium can read (straight edges only, none crossing, each room " +
               $"in one piece), and that {(one ? "the opening's" : each)} escape mark is filled in. Then {CheckWords.RunAgain}.";
    }

    /// <summary>Its status word: always to review (the pane's word, never "check by hand": Ben, 2026-12-19).</summary>
    public const string UnlinkedStatus = "To review";

    /// <summary>Every bedroom the page now treats as one (<see cref="Bedrooms"/>, the architect's sleeping room ticks
    /// over the model's) with no window or door asked of it: none in its walls as the model is read. The escape
    /// openings only (a unit's exit door has its own page and words).</summary>
    public static IReadOnlyList<NeedsOne> Unlinked(ChecklistLine line, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.Key == EscapeKey ? [.. Bedrooms(line, draft).Where(g => g.Members.Count == 0)] : [];
    }

    /// <summary>Its row's title: "Bedroom 2, Apt 304 (Level 3): no escape window linked" (no level known: none said).</summary>
    public static string UnlinkedTitle(NeedsOne g)
    {
        ArgumentNullException.ThrowIfNull(g);
        return g.Level is { Length: > 0 } level ? $"{g.Name} ({level}): no escape window linked" : $"{g.Name}: no escape window linked";
    }

    /// <summary>Every bedroom (or unit) that would have no window (or door) Yes once <paramref name="writes"/> are made:
    /// each of its members' value then (the write's, else the model's) none Yes. One with none drawn is listed too.</summary>
    public static IReadOnlyList<NeedsOne> Without(ChecklistLine line, SetupDraft? draft, IReadOnlyList<MarkWrite> writes)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(writes);
        var then = line.YesNo.ToDictionary(e => e.Id, e => e.Value, StringComparer.Ordinal);
        foreach (var w in writes)
            then[w.Element] = w.Value.Integer == 1;
        return [.. Bedrooms(line, draft).Where(g => !g.Members.Any(m => then.GetValueOrDefault(m) == true))];
    }

    /// <summary>What Save will do, in words, before it does it (Ben, 2026-12-20), what would fail first: "2 bedrooms have
    /// no escape opening ticked (Bedroom 2, Apt 304; Bedroom 1, Apt 201): they can't pass, and fail wherever the code
    /// requires one once every room's sleeping room answer is saved. 2 windows will be saved as No: WN33 in Bedroom 2,
    /// Apt 304; WN40 in Living, Apt 304. 3 will be saved as Yes; 2 of those ticks are Gordium's and weren't changed. Save
    /// anyway?" Every No and every bedroom (or unit) left without one is named, none cut short: more than
    /// <see cref="NamedInline"/> Nos are counted here and each named in the list under it.</summary>
    public static SaveConfirmation Confirm(ChecklistLine line, SetupDraft? draft, IReadOnlyList<SeenRow> seen)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(seen);
        var writes = SaveWrites(line, draft, seen);
        var door = line.YesNo.Where(e => e.Door).Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        var byId = line.YesNo.GroupBy(e => e.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var nos = writes.Where(w => w.Value.Integer == 0).ToList();
        var yes = writes.Count - nos.Count;
        var pre = seen.Where(s => s.PreTicked).Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var preTicks = writes.Count(w => w.Value.Integer == 1 && pre.Contains(w.Element));
        var without = Without(line, draft, writes);
        var said = new List<string>();
        // what would fail first (live Revit check of build 19, 2026-12-20: after 16 Nos named in 11 lines, the bedroom
        // left without one came last, unread); a bedroom with none can never pass, and it fails where the code requires
        // one once the checker reads the sleeping rooms, which it does only when every room's Sleeping room mark is set
        // (model_measurement interior _given: one blank and every sleeping-room rule needs review; review rounds 1 and 2)
        if (without.Count > 0)
            said.Add(WithoutWords(line, without, Maybes(line, writes)));
        var noNames = nos.Select(w => byId.TryGetValue(w.Element, out var e) ? NoName(e) : w.Label).ToList();
        var folded = noNames.Count > NamedInline;
        if (nos.Count > 0)
            said.Add($"{Openings(nos.Count, nos.Count(w => door.Contains(w.Element)))} will be saved as No" +
                     (folded ? ", each listed below." : $": {string.Join("; ", noNames)}."));
        if (yes > 0)
            said.Add($"{(nos.Count > 0 ? yes.ToString(System.Globalization.CultureInfo.InvariantCulture) : Openings(yes, writes.Count(w => door.Contains(w.Element))))} will be saved as Yes" + (preTicks == 0 ? "." : preTicks == yes
                ? yes == 1 ? "; that tick is Gordium's and wasn't changed." : $"; all {yes} ticks are Gordium's and weren't changed."
                : $"; {preTicks} of those ticks {(preTicks == 1 ? "is Gordium's and wasn't" : "are Gordium's and weren't")} changed."));
        if (writes.Count == 0)
            said.Add("Nothing changes in the model.");
        said.Add(without.Count > 0 ? "Save anyway?" : "Save?");
        return new(writes, yes, nos.Count, preTicks, without, string.Join(" ", said), noNames, folded);
    }

    /// <summary>How many Nos the confirmation names in its words; more are counted there and each listed under it, folded
    /// (live Revit check of build 19: 16 named made 11 lines at the pane's width, its point lost).</summary>
    public const int NamedInline = 3;

    /// <summary>A confirmation's words' greatest height in the pinned foot, scrolling past it, so its buttons stay in view
    /// however many bedrooms it names (review round 8 of #546).</summary>
    public const double WordsMaxHeight = 200;

    /// <summary>The bedrooms (or units) left with none, named: "2 bedrooms have no escape opening ticked (…): they can't
    /// pass, and fail wherever the code requires one once every room's sleeping room answer is saved."</summary>
    private static string WithoutWords(ChecklistLine line, IReadOnlyList<NeedsOne> all, IReadOnlySet<string> maybeYes)
    {
        // a bedroom whose only tick is a window whose room isn't known (GOD-220): the check needs review for it, never
        // a fail, so it is said apart
        var maybe = line.Key == TickBoxes.ExitDoorKey ? [] : all.Where(g => g.Maybe.Any(maybeYes.Contains)).ToList();
        var without = all.Except(maybe).ToList();
        var said = new List<string>();
        if (without.Count > 0)
            said.Add($"{without.Count} {Needer(line.Key, without.Count)} {(without.Count == 1 ? "has" : "have")} no {Needed(line.Key)[3..].TrimStart()} ticked " +
                $"({string.Join("; ", without.Select(g => g.Name))}): " +
                (line.Key == TickBoxes.ExitDoorKey
                    ? without.Count == 1 ? "its exit door rule won't pass." : "their exit door rule won't pass."
                    : $"{(without.Count == 1 ? "it" : "they")} can't pass, and {(without.Count == 1 ? "fails" : "fail")} wherever the code requires one " +
                      "once every room's sleeping room answer is saved."));
        if (maybe.Count > 0)
            // the bedroom ticked none of its own: the window is listed under "room not known", and may be its (cold review
            // of #709: where the rooms beside it can't be shown, it may be every bedroom's)
            said.Add($"{maybe.Count} {Needer(line.Key, maybe.Count)} {(maybe.Count == 1 ? "has" : "have")} no {Needed(line.Key)[3..].TrimStart()} of " +
                     $"{(maybe.Count == 1 ? "its" : "their")} own ticked, but a ticked window or door whose room isn't known may be " +
                     $"{(maybe.Count == 1 ? "its" : "theirs")} ({string.Join("; ", maybe.Select(g => g.Name))}): " +
                     $"{(maybe.Count == 1 ? "it needs" : "they need")} review until it is known which room each such window or door is in.");
        return string.Join(" ", said);
    }

    /// <summary>The windows and doors whose room isn't known that will be Yes once <paramref name="writes"/> are made.</summary>
    private static HashSet<string> Maybes(ChecklistLine line, IReadOnlyList<MarkWrite> writes)
    {
        var then = line.YesNo.ToDictionary(e => e.Id, e => e.Value, StringComparer.Ordinal);
        foreach (var w in writes)
            then[w.Element] = w.Value.Integer == 1;
        return [.. line.NeedsOne.SelectMany(g => g.Maybe).Where(m => then.GetValueOrDefault(m) == true)];
    }

    /// <summary>The open set's key of Save and check's own confirmation (and Check zoning only's), in the form's foot.</summary>
    public const string SaveCheckConfirmKey = "setup.save_check_confirm", ZoningOnlyConfirmKey = "setup.zoning_only_confirm";

    /// <summary>What Save and check must say before it saves, or null: where it would write a No from a flat tick list (the
    /// architect's own untick: a box left untouched is never written by it) that leaves a bedroom (or unit) with every
    /// window (or door) No (coordinator, 2026-12-20: Save and check is a save, so Ben's confirmation applies to it too).
    /// Names those Nos and those bedrooms, as the page's Save does; "Save anyway?".</summary>
    public static string? SaveAndCheckWarning(SetupScreen screen, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        if (draft is null)
            return null;
        var said = new List<string>();
        var nosSaid = new List<string>();                  // after every list's fails: what fails first (review round 6)
        foreach (var line in screen.Lines.Where(Applies))
        {
            var writes = TickBoxes.Writes(line, draft);
            var nos = writes.Where(w => w.Value.Integer == 0).Select(w => w.Element).ToHashSet(StringComparer.Ordinal);
            if (nos.Count == 0)
                continue;
            var then = line.YesNo.ToDictionary(e => e.Id, e => e.Value, StringComparer.Ordinal);
            foreach (var w in writes)
                then[w.Element] = w.Value.Integer == 1;
            var without = Bedrooms(line, draft).Where(g => g.Members.Any(nos.Contains) && g.Members.All(m => then.GetValueOrDefault(m) == false)).ToList();
            if (without.Count == 0)
                continue;
            var byId = line.YesNo.GroupBy(e => e.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            said.Add($"{RoomsMarks.PlainName(line)}: {WithoutWords(line, without, Maybes(line, writes))}");
            // past NamedInline, the first named and the rest counted: the question never buried (review round 7); the page
            // itself lists each, ticked or not
            var named = writes.Where(w => w.Value.Integer == 0)              // in the page's order: the first rows (round 8)
                              .Select(w => byId.TryGetValue(w.Element, out var e) ? NoName(e) : w.Label).ToList();
            nosSaid.Add($"{RoomsMarks.PlainName(line)} saved as No: {string.Join("; ", named.Take(NamedInline))}" +
                        (named.Count > NamedInline ? $"; and {named.Count - NamedInline} more (each unticked on its page)." : "."));
        }
        if (said.Count == 0)
            return null;
        said.AddRange(nosSaid);
        said.Add("Save anyway and check?");
        return string.Join(" ", said);
    }

    /// <summary>Save and check's confirmation's buttons.</summary>
    public const string SaveAnyway = "Save anyway and check";

    /// <summary>"12 windows", "1 door", "5 windows and doors".</summary>
    private static string Openings(int n, int doors) =>
        doors == 0 ? n == 1 ? "1 window" : $"{n} windows"
        : doors == n ? n == 1 ? "1 door" : $"{n} doors"
        : $"{n} windows and doors";

    /// <summary>What step 3 says once a page's Save is written whole: "Saved 3 Yes and 12 No in Escape windows".</summary>
    public static string SavedWords(IReadOnlyList<MarkWrite> writes, string list)
    {
        ArgumentNullException.ThrowIfNull(writes);
        var yes = writes.Count(w => w.Value.Integer == 1);
        var no = writes.Count - yes;
        var parts = new List<string>();
        if (yes > 0)
            parts.Add($"{yes} Yes");
        if (no > 0)
            parts.Add($"{no} No");
        return parts.Count == 0 ? $"Nothing to save in {list}" : $"Saved {string.Join(" and ", parts)} in {list}";
    }

    /// <summary>How many rows need the architect (blank in the model: pre-ticked or not answered), of how many.</summary>
    public static (int Need, int Total) Counts(ChecklistLine line, SetupDraft? draft)
    {
        var rows = Rows(line, draft);
        return (rows.Count(r => r.Needs), rows.Count);
    }

    /// <summary>Step 3's card line: the header's count, then how many are blank in the model ("4 of 6 bedrooms have an
    /// escape window ticked · 9 not answered yet"); with nothing that needs one, the count alone.</summary>
    public static string CardLine(ChecklistLine line, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(line);
        var (need, total) = Counts(line, draft);
        var progress = need > 0 ? $"{need} of {total} not answered yet" : "All answered";
        return Header(line, draft) is { } head ? need > 0 ? $"{head} · {need} not answered yet" : head : progress;
    }

    // ---- the Escape openings page's two drop-down tick lists (Ben, 2026-12-21; the design pass, screen 4: "Review on
    // Escape openings opens two tick-list drop-downs, styled like Groups: Windows on top, Doors below, each with its size,
    // and 'None of these'"). Whole-model lists, never per room: the line's own rows (Setup: every window and door asked,
    // the ones between two rooms left out, MootMarks.EscapeWhy), split by kind. Unit entry doors keep their own page.

    /// <summary>The two lists' names, and the row that clears a list's ticks.</summary>
    public const string WindowsList = "Windows", DoorsList = "Doors", NoneOfThese = "None of these";

    /// <summary>Whether a line's page is drawn as the two drop-down lists: the escape openings only.</summary>
    public static bool Split(ChecklistLine? line) => Applies(line) && line!.Key == EscapeKey;

    /// <summary>The escape openings' rows as the two lists, Windows then Doors, each in the line's order (by apartment and
    /// room); a list with no row left out. Every row is in exactly one list.</summary>
    public static IReadOnlyList<(string Name, IReadOnlyList<FlatRow> Rows)> Lists(IReadOnlyList<FlatRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var lists = new List<(string, IReadOnlyList<FlatRow>)>();
        if (rows.Where(r => !r.E.Door).ToList() is { Count: > 0 } windows)
            lists.Add((WindowsList, windows));
        if (rows.Where(r => r.E.Door).ToList() is { Count: > 0 } doors)
            lists.Add((DoorsList, doors));
        return lists;
    }

    /// <summary>A list's closed box, as the Groups box says its ticks: the marks ticked, joined ("WN32, WN33"), else
    /// "None ticked".</summary>
    public static string ListSays(IReadOnlyList<FlatRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return ListTicked(rows) + (ListBlank(rows) is { } blank ? $" · {blank}" : "");
    }

    /// <summary>The box's first part: the ticked marks ("WN01, WN07"), or "None ticked".</summary>
    public static string ListTicked(IReadOnlyList<FlatRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var ticked = rows.Where(r => r.Ticked).Select(r => Mark(r.E)).ToList();
        return ticked.Count == 0 ? NoneTicked : string.Join(", ", ticked);
    }

    /// <summary>The box's count of rows not answered ("12 not answered"), or null: counted as the page head and the card
    /// count them (<see cref="Counts"/>: blank in the model, a pre-tick too, as it is not saved yet), so the two boxes add
    /// up to the head (review round 2 of #569). A folded list still says them (round 1: Save writes each, unseen),
    /// drawn apart from the marks so a long list of them never cuts it off (round 2: "WN01, WN02, … WN1…" live).</summary>
    public static string? ListBlank(IReadOnlyList<FlatRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var blank = rows.Count(r => r.Needs);
        return blank > 0 ? $"{blank} {NotAnsweredWord}" : null;
    }

    /// <summary>A list's box with nothing ticked (then " · 3 not answered" while any is).</summary>
    public const string NoneTicked = "None ticked";

    /// <summary>What "None of these" unticks: every row of the list shown ticked (the architect's own tick, a pre-tick, or a
    /// Yes saved in the model), each by its id and the name it is shown under. Nothing is written: Save says it first, as
    /// any untick (every one then No, and every bedroom left with none named).</summary>
    public static IReadOnlyList<(string Id, string Name)> NoneOf(IReadOnlyList<FlatRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return [.. rows.Where(r => r.Ticked).Select(r => (r.E.Id, r.E.Name))];
    }

    /// <summary>"None of these"' hover.</summary>
    public const string NoneOfTheseTip = "Unticks every one in this list. Nothing is saved yet: Save says first what becomes No, and any bedroom left with none.";

    /// <summary>The page's Save button: one word, the confirmation saying the rest.</summary>
    public const string SaveWord = "Save";

    /// <summary>The confirmation's buttons.</summary>
    public const string ConfirmSave = "Save", GoBack = "Go back";

    /// <summary>The Save's hover.</summary>
    public const string SaveTip = "Saves this page to the model: ticked is Yes, unticked is No. Shows what it will save first, as one undo step.";
}
