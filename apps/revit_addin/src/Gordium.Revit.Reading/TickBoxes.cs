namespace Gordium.Revit.Reading;

// Step 3's per-room Yes / No lines as tick boxes (Linear GOD-21, idea 2, Ben 2026-12-19): Sleeping rooms, Locked rooms
// (Gordium: Can be locked) and Rooms you pass through (Gordium: Pass through), each room a box, grouped by level. Three
// states, never two: a tick is Yes; an unticked box with a small "No" beside it is a No (saved in the model, or the
// architect's own untick or statement, written on Save); an unticked box with nothing beside it is NOT ANSWERED, and is
// never written or read as No (its rules need review, never a pass). "The unticked ones are No" is the architect's own
// statement for exactly the not-answered boxes on screen (a folded level's never). The sleeping rooms keep their own
// rules (SleepingRooms: the pre-ticks from names, beds and room data, written on Save as today); this only reads them.
// Revit-free: decided and tested here; the add-in draws the boxes.

/// <summary>What a box says.</summary>
public enum TickAnswer
{
    /// <summary>Not answered: unticked, nothing beside it. Never written, never read as No.</summary>
    Blank,

    /// <summary>Ticked.</summary>
    Yes,

    /// <summary>Unticked with "No" beside it.</summary>
    No,
}

/// <summary>One room's box.</summary>
/// <param name="Id">The room's UniqueId.</param>
/// <param name="Name">The room in the architect's words.</param>
/// <param name="Level">Its level's name (<see cref="RoomsMarks.NoLevel"/> for none).</param>
/// <param name="Answer">What the box says.</param>
/// <param name="Suggested">Ticked by Gordium's reading, not by the architect nor the model (a sleeping room's name, bed or
/// room data): shown ticked with "suggested", and taken only as today's rules take it (SleepingRooms.Writes: on Save).</param>
/// <param name="Coverable">Not answered, and "The unticked ones are No" may cover it (a sleeping room whose name says
/// sleeping never is: SleepingRooms.Uncovered).</param>
/// <param name="Why">Why it says what it says, in plain words (on hover).</param>
public sealed record TickBox(string Id, string Name, string Level, TickAnswer Answer, bool Suggested, bool Coverable, string Why)
{
    /// <summary>A window's or door's suggestion not taken yet (Yes ticked, or No with "No" beside it, each "suggested"):
    /// written only by Accept, as today, never by Save; counted not answered until then.</summary>
    public bool Pending { get; init; }

    /// <summary>What follows the name ("3'-0\" × 5'-0\""), or null.</summary>
    public string? Detail { get; init; }

    /// <summary>Its group is a sleeping room (an opening's line: listed first).</summary>
    public bool SleepingRoom { get; init; }

    /// <summary>What its mark holds in the model: true, false, or null when blank (GOD-76: a saved answer can't be
    /// written blank, so a click never takes it away).</summary>
    public bool? Held { get; init; }

    /// <summary>A sleeping room Gordium pre-ticks (its name, a bed, its room data) whose mark is blank, whatever the
    /// architect chose since (<see cref="SleepingRoomRow.PreTicked"/>).</summary>
    public bool PreTicked { get; init; }

    /// <summary>Its answer is not saved yet (the chip's draft marker): a Yes or No the model doesn't hold, Gordium's
    /// pre-tick included (Save writes it); never a suggestion only Accept takes, never a blank.</summary>
    public bool Unsaved => !Pending && Answer != TickAnswer.Blank && (Held is not { } h || h != (Answer == TickAnswer.Yes));
}

/// <summary>One per-room Yes / No line as boxes.</summary>
/// <param name="Key">The line's key (<see cref="RoomsMarks.SleepingKey"/>, "can_be_locked", "pass_through").</param>
/// <param name="Mark">Its mark.</param>
/// <param name="Boxes">Its rooms' boxes, in the model's order.</param>
public sealed record TickList(string Key, MarkDefinition Mark, IReadOnlyList<TickBox> Boxes)
{
    /// <summary>How many boxes are not answered (a suggestion not accepted yet included).</summary>
    public int NotAnswered => Boxes.Count(b => b.Answer == TickAnswer.Blank || b.Pending);   // all still blank in the model

    /// <summary>How many are Gordium's suggestions not taken yet: blank in the model.</summary>
    public int Suggested => Boxes.Count(b => b.Pending);

    /// <summary>A window or door line (its boxes grouped by the room each serves).</summary>
    public bool Openings { get; init; }

}

public static class TickBoxes
{
    /// <summary>The sleeping rooms' boxes, read from SleepingRooms' own rows and rules: a room left blank after Save
    /// (SleepingRooms.LeftBlank) is not answered; else ticked is Yes and unticked is No (marked No, unticked by the
    /// architect, or covered by their statement).</summary>
    public static TickList Sleeping(IReadOnlyList<SleepingRoomRow> rows, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var blank = SleepingRooms.LeftBlank(rows, draft).Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        var coverable = SleepingRooms.Uncovered(rows, draft).Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        return new(RoomsMarks.SleepingKey, Marks.SleepingRoom, [.. rows.Select(r =>
        {
            var answer = blank.Contains(r.Id) ? TickAnswer.Blank : r.Ticked ? TickAnswer.Yes : TickAnswer.No;
            var suggested = answer == TickAnswer.Yes && !r.ByYou && r.Marked is null && RoomsMarks.FromModel(r);
            return new TickBox(r.Id, r.Name, LevelOf(r.Level), answer, suggested, answer == TickAnswer.Blank && coverable.Contains(r.Id), r.Why)
            {
                Held = r.Marked, PreTicked = r.PreTicked,
            };
        })]);
    }

    /// <summary>A per-room Yes / No line's boxes (<see cref="ChecklistLine.YesNo"/>): the architect's own tick first (Yes
    /// or No), then their statement over a blank (No), then what the mark holds; blank is not answered.
    /// <para>A window or door line (its elements serve rooms: <see cref="YesNoElement.Room"/>) is grouped by the room
    /// each serves, sleeping rooms first; a blank one with Gordium's suggestion shows it (Yes ticked, No with "No"), each
    /// "suggested" and not answered until Accept takes it (never Save); the suggested Nos of windows and doors serving no
    /// sleeping room (every door's, for the exit doors) are boxes in their own section.</para></summary>
    public static TickList Of(ChecklistLine line, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(line);
        var openings = line.YesNo.Any(e => e.Room is not null);
        var suggested = line.Suggestions.Where(x => !x.OnType).GroupBy(x => x.Element, StringComparer.Ordinal)
                            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var boxes = new List<TickBox>();
        foreach (var e in openings ? line.YesNo.OrderBy(e => e.SleepingRoom ? 0 : string.IsNullOrEmpty(e.Room) ? 2 : 1).ToList() : line.YesNo)
        {
            var mine = draft?.MarkTick(line.Mark, e.Id, e.Name);
            var stated = mine is null && e.Value is null && draft?.StatedMarkNo(line.Mark, e.Id, e.Name) == true;
            var offer = mine is null && !stated && e.Value is null && suggested.TryGetValue(e.Id, out var x) ? x : null;
            var (answer, why) = mine switch
            {
                true => (TickAnswer.Yes, SleepingRooms.YesByYou),
                false => (TickAnswer.No, SleepingRooms.NoByYou),
                null when stated => (TickAnswer.No, "No: you said the unticked ones are No"),
                null => e.Value switch
                {
                    true => (TickAnswer.Yes, $"{line.Mark.Name} is Yes in the model"),
                    false => (TickAnswer.No, $"{line.Mark.Name} is No in the model"),
                    null when offer is not null => (offer.Value.Integer == 1 ? TickAnswer.Yes : TickAnswer.No,
                                                    $"Suggested {offer.Words}: {offer.Basis}. Not saved until you accept it."),
                    null => (TickAnswer.Blank, $"Not answered: {line.Mark.Name} is blank, so its rules need review"),
                },
            };
            var group = openings ? (string.IsNullOrEmpty(e.Room) ? NoRoom : e.Room!) : LevelOf(e.Level);
            boxes.Add(new TickBox(e.Id, e.Name, group, answer, offer is not null, answer == TickAnswer.Blank, why)
            {
                Pending = offer is not null, Detail = e.Size, SleepingRoom = e.SleepingRoom, Held = e.Value,
            });
        }
        return new(line.Key, line.Mark, boxes) { Openings = openings };
    }

    /// <summary>The exit doors' line key.</summary>
    public const string ExitDoorKey = "exit_door";

    /// <summary>The group of a window or door that serves no room.</summary>
    public const string NoRoom = "No room";

    /// <summary>Every per-room Yes / No line of the screen as boxes: the sleeping rooms (when any is drawn), then each
    /// line with rooms (<see cref="ChecklistLine.YesNo"/>).</summary>
    public static IReadOnlyList<TickList> All(SetupScreen screen, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        var lists = new List<TickList>();
        if (screen.Rooms.Count > 0)
            lists.Add(Sleeping(screen.Rooms, draft));
        lists.AddRange(screen.Lines.Where(l => l.YesNo.Count > 0).Select(l => Of(l, draft)));
        return lists;
    }

    /// <summary>The writes Save makes for a per-room Yes / No line (never the sleeping rooms': SleepingRooms.Writes): a
    /// box the architect ticked or unticked, where its mark differs; a blank box their statement covers, No. Only for a
    /// room still named as when they answered. Nothing else: a blank is never written. (The Escape windows and Unit entry
    /// doors pages' own Save writes their unticked boxes No too, after its confirmation: FlatTicks.SaveWrites; Save and
    /// check never does.)</summary>
    public static IReadOnlyList<MarkWrite> Writes(ChecklistLine line, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (draft is null)
            return [];
        var writes = new List<MarkWrite>();
        foreach (var e in line.YesNo)
        {
            var yes = draft.MarkTick(line.Mark, e.Id, e.Name)
                      ?? (e.Value is null && draft.StatedMarkNo(line.Mark, e.Id, e.Name) ? false : null);
            if (yes is { } y && y != e.Value)
                writes.Add(new MarkWrite(e.Id, false, line.Mark, new MarkValue(true, y ? 1 : 0), e.Name));
        }
        return writes;
    }

    /// <summary>Everything Save writes for step 3's boxes: the sleeping rooms' (SleepingRooms.Writes, unchanged) and each
    /// per-room Yes / No line's.</summary>
    public static IReadOnlyList<MarkWrite> AllWrites(SetupScreen screen, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        return [.. SleepingRooms.Writes(screen.Rooms, draft), .. screen.Lines.Where(l => l.YesNo.Count > 0).SelectMany(l => Writes(l, draft)),
                .. PickLists.AllWrites(screen, draft)];
    }

    /// <summary>The amber line under a list: what is still blank in the model, in the face's own words (review round 2:
    /// the face and this line counted differently).</summary>
    public static string AmberLine(TickList list)
    {
        ArgumentNullException.ThrowIfNull(list);
        var blank = list.Boxes.Count(b => b.Answer == TickAnswer.Blank);
        if (list.Suggested == 0)
            return NotAnsweredLine(blank, list.Openings);
        return (blank == 0 ? "" : $"{blank} not answered and ") + $"{list.Suggested} suggested, not accepted yet: " +
               (list.Suggested + blank == 1 ? "its rules need" : "their rules need") + " review until you answer or accept.";
    }

    /// <summary>Whether a box's answer not saved differs from a value its mark holds (a saved Yes unticked, a saved No
    /// ticked): the check would read the saved value, not what the form shows, so it is refused until Save (review round 1:
    /// an unsaved untick of Pass through over a saved Yes checked as Yes). A blank's answer not saved never blocks: the
    /// check reads it blank, its rules in review. The sleeping rooms' ticks stay as before (SetupGate.Unsaved).</summary>
    public static bool ChangesHeld(SetupScreen screen, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        return screen.Lines.Where(l => l.YesNo.Count > 0).Any(l => Writes(l, draft).Any(w => l.YesNo.Any(e => e.Id == w.Element && e.Value is not null)))
               || PickLists.ChangesHeld(screen, draft)
               // a sleeping room's tick over a saved Yes or No too (review round 2: a saved No ticked and not saved was
               // checked as No, its escape rules skipped while the form showed it ticked)
               || SleepingRooms.Writes(screen.Rooms, draft).Any(w => screen.Rooms.Any(r => r.Id == w.Element && r.Marked is not null));
    }

    /// <summary>What Save does to the per-room Yes / No lines (not the sleeping rooms: SleepingRooms.SaveWords), in words
    /// ("Sets Can be locked on 3 rooms."), or null when it writes none.</summary>
    public static string? MarksSaveWords(SetupScreen screen, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        var said = screen.Lines.Where(l => l.YesNo.Count > 0)
                         .Select(l => (Line: l, N: Writes(l, draft).Count)).Where(x => x.N > 0)
                         .Select(x => $"{Short(x.Line.Mark)} on {Count(x.N, x.Line.YesNo.Any(e => e.Room is not null) ? "opening" : "room")}")
                         .Concat(screen.Lines.Where(l => l.Picks.Count > 0).Select(l => (Line: l, N: PickLists.Writes(l, draft).Count)).Where(x => x.N > 0)
                                       .Select(x => $"{Short(x.Line.Mark)} on {Count(x.N, PickLists.Noun(x.Line))}")).ToList();
        return said.Count == 0 ? null : $"Sets {PaneWords.And(said)}.";
    }

    private static string Count(int n, string noun) => n == 1 ? $"1 {noun}" : $"{n} {noun}s";


    /// <summary>Under a sleeping room's openings with none ticked: it needs review until one is marked.</summary>
    public static string NoneMarked(string key) => key == ExitDoorKey
        ? "None ticked: needs review until you mark one."
        : "No escape opening ticked: needs review until you mark one.";

    /// <summary>A mark's name without "Gordium: " ("Can be locked").</summary>
    public static string Short(MarkDefinition mark)
    {
        ArgumentNullException.ThrowIfNull(mark);
        const string prefix = "Gordium: ";
        return mark.Name.StartsWith(prefix, StringComparison.Ordinal) ? mark.Name[prefix.Length..] : mark.Name;
    }

    /// <summary>The level a box is listed under: its level's name, or <see cref="RoomsMarks.NoLevel"/>.</summary>
    public static string LevelOf(string? level) => string.IsNullOrWhiteSpace(level) ? RoomsMarks.NoLevel : level;

    /// <summary>The boxes grouped by level, the levels in the order the model first gives them.</summary>
    public static IReadOnlyList<(string Level, IReadOnlyList<TickBox> Boxes)> Levels(TickList list)
    {
        ArgumentNullException.ThrowIfNull(list);
        return [.. list.Boxes.GroupBy(b => b.Level, StringComparer.Ordinal).Select(g => (g.Key, (IReadOnlyList<TickBox>)g.ToList()))];
    }

    /// <summary>The fold key of a level of one list (kept in the frame's open set while that level is folded): each
    /// list folds its own levels.</summary>
    public static string FoldKey(string list, string level) => $"rooms.folded:{list}:{level}";

    /// <summary>The boxes on screen: those of the levels not folded.</summary>
    public static IReadOnlyList<TickBox> Shown(TickList list, IReadOnlySet<string> open)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(open);
        return [.. list.Boxes.Where(b => !open.Contains(FoldKey(list.Key, b.Level)))];
    }

    /// <summary>What "The unticked ones are No" covers: exactly the not-answered boxes on screen that it may cover (a
    /// folded level's never; a sleeping room whose name says sleeping never: it needs its own untick).</summary>
    public static IReadOnlyList<TickBox> Covers(TickList list, IReadOnlySet<string> open) =>
        [.. Shown(list, open).Where(b => b.Answer == TickAnswer.Blank && b.Coverable && !b.Pending)];

    /// <summary>The open key of a line's drop-down (kept in the frame's open set while it is open).</summary>
    public static string DropKey(string list) => $"rooms.drop:{list}";

    /// <summary>A line's drop-down face, in short: "21 ticked · 3 not answered"; the escape windows "15 suggested · 6
    /// bedrooms without one". A suggestion is never counted ticked; a blank never counted No.</summary>
    public static string Summary(TickList list)
    {
        ArgumentNullException.ThrowIfNull(list);
        // the same counts as the card's: its "N suggested" is every suggestion not taken, never
        // a suggestion called marked (Ben's look at it live, 2026-12-19: "21 ticked" beside "15 suggested")
        // a sleeping room's pre-tick (its name, a bed) is a suggestion too, Save writing it (SleepingRooms.Writes)
        var marked = list.Boxes.Count(b => b.Answer != TickAnswer.Blank && !b.Pending && !b.Suggested);
        var suggested = list.Suggested;
        var preTicked = list.Boxes.Count(b => b.Suggested && !b.Pending);   // a sleeping room's pre-tick: Save marks it
        var blank = list.Boxes.Count(b => b.Answer == TickAnswer.Blank);
        var parts = new List<string>();
        if (preTicked > 0)
            parts.Add($"{preTicked} pre-ticked");
        if (suggested > 0)
            parts.Add($"{suggested} suggested");
        if (marked > 0)
            parts.Add($"{marked} marked");
        if (list.Key == "escape_opening")
        {
            var without = Levels(list).Count(g => g.Boxes.Any(b => b.SleepingRoom) && !g.Boxes.Any(b => b.Answer == TickAnswer.Yes && !b.Pending));
            if (without > 0)
                parts.Add(without == 1 ? "1 bedroom without one marked" : $"{without} bedrooms without one marked");
        }
        if (blank > 0)
            parts.Add($"{blank} not answered");
        return parts.Count == 0 ? "Nothing to tick" : string.Join(" · ", parts);
    }

    /// <summary>A window's or door's chip name: its tag without "Window " or "Door " ("WN01").</summary>
    public static string ChipName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        foreach (var prefix in new[] { "Window ", "Door " })
            if (name.StartsWith(prefix, StringComparison.Ordinal) && name.Length > prefix.Length)
                return name[prefix.Length..];
        return name;
    }

    /// <summary>The button that turns the not-answered boxes shown into No.</summary>
    public const string AllNo = "The unticked ones are No";

    /// <summary>The button's hover: what it marks, and what it leaves.</summary>
    public static string AllNoTip(int covers, int folded, bool openings = false) =>
        $"Marks No on the {Count(covers, openings ? "opening" : "room")} shown with nothing beside {(covers == 1 ? "it" : "them")}; " +
        (folded > 0 ? $"the {Count(folded, openings ? "opening" : "room")} {(openings ? "in folded rooms" : "on folded levels")} stay as they are. " : "") +
        (openings ? "Suggestions are left as they are. " : "") + "Written on Save.";

    /// <summary>Taking the statement back.</summary>
    public const string TakeBack = "Take back those Nos";

    /// <summary>The amber line counting what is not answered.</summary>
    public static string NotAnsweredLine(int n, bool openings = false) =>
        (n == 1 ? "1 not answered yet." : $"{n} not answered yet.") + (openings
            ? " A suggestion counts until you accept it; their rules need review until then."
            : " A room with an empty box is not answered, so its rules need review until you click it, mark it No, or say the rest are No.");

    /// <summary>The key under the boxes.</summary>
    public const string Legend = "☑ = Yes · ☐ with “No” = No · ☐ alone = not answered.";

    /// <summary>The key under a window or door line's boxes: a suggestion is saved only by Accept.</summary>
    public const string OpeningsLegend = Legend + " “suggested” = Gordium's reading, saved only when you accept it.";

    /// <summary>The small word beside an unticked box answered No.</summary>
    public const string NoWord = "No";

    /// <summary>The small tag beside a suggestion not taken (a window's or door's): saved only by Accept.</summary>
    public const string SuggestedWord = "suggested";

    /// <summary>The small tag beside a sleeping room Gordium ticked from its name, a bed or its room data: Save marks it
    /// (SleepingRooms.Writes), so never called a suggestion, which Save never writes (review round 2).</summary>
    public const string PreTickedWord = "pre-ticked";

    /// <summary>The room chips' key word for a sleeping room Gordium ticked (saved on Save).</summary>
    public const string PreTickedLegend = "pre-ticked: Gordium's tick from its name, a bed or room data (saved on Save)";

    /// <summary>Under the room chips' key (GOD-76): a click gives Yes and clears it again; a No only by Mark No.</summary>
    public const string TapWords = "Click a room for Yes; click again to clear it. Use Mark No (or right-click) for a No.";

    /// <summary>The heading over a window or door line's other openings (those serving no bedroom, or out of no unit).</summary>
    public static string OtherOpenings(string key) => key == ExitDoorKey ? "Other doors" : "Other windows and doors";

    /// <summary>The sleeping rooms' key: a pre-tick is saved with the rest.</summary>

    /// <summary>The line under a list's card: what a tick asks, per list.</summary>
    public static string Ask(string key) => key switch
    {
        RoomsMarks.SleepingKey => "Select each room used or meant for sleeping",
        "can_be_locked" => "Select each room that can be locked against people passing through",
        "pass_through" => "Select each room an escape route may pass through",
        "escape_opening" => "Tick the window each bedroom escapes by",
        ExitDoorKey => "Tick each apartment's own exit door",
        _ => "Tick each room where this is Yes",
    };

    /// <summary>A box's name to a screen reader: the room and the question ("Bedroom 2: sleeping room"), the same however
    /// it is answered, so the keyboard stays on it when the list is drawn again (review round 1); its answer is
    /// <see cref="BoxStatus"/>.</summary>
    public static string BoxName(TickList list, TickBox box)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(box);
        var what = list.Key == RoomsMarks.SleepingKey ? "sleeping room" : Short(list.Mark).ToLowerInvariant();
        var name = box.Detail is { } d ? $"{box.Name} {d}" : box.Name;
        return $"{name}: {what}";
    }

    /// <summary>A chip's value in words, beside its name on every chip (Revit walkthrough test16: a click turned "WN03
    /// suggested No" into a filled "WN03" with no word): "Yes", "No", "No (suggested)", "Yes (suggested)", a sleeping
    /// room Gordium ticked "Yes (pre-ticked)", not answered "not answered" (GOD-76: no question marks).</summary>
    public static string ChipWord(TickBox box, bool sleeping = false)
    {
        ArgumentNullException.ThrowIfNull(box);
        return box.Answer switch
        {
            TickAnswer.Yes => box.Pending ? "Yes (suggested)" : box.Suggested ? (sleeping ? $"Yes ({PreTickedWord})" : "Yes (suggested)") : "Yes",
            TickAnswer.No => box.Pending ? "No (suggested)" : NoWord,
            _ => "not answered",
        };
    }

    /// <summary>The small word a chip shows after its name (GOD-76): none for a Yes (its check says it) or a blank (its
    /// empty outline does); "No" for a No; "pre-ticked" for a sleeping room Gordium ticked; "suggested" or
    /// "No (suggested)" for a suggestion not accepted.</summary>
    public static string? ChipLabel(TickBox box, bool sleeping = false)
    {
        ArgumentNullException.ThrowIfNull(box);
        return box.Answer switch
        {
            TickAnswer.Yes when box.Pending => SuggestedWord,
            TickAnswer.Yes when box.Suggested => sleeping ? PreTickedWord : SuggestedWord,
            TickAnswer.No => box.Pending ? "No (suggested)" : NoWord,
            _ => null,
        };
    }

    /// <summary>A box's answer to a screen reader ("not answered", "Yes, suggested", "No suggested, not accepted").</summary>
    public static string BoxStatus(TickBox box)
    {
        ArgumentNullException.ThrowIfNull(box);
        return box.Answer switch
        {
            TickAnswer.Yes => box.Pending ? "Yes suggested, not accepted" : box.Suggested ? "Yes, suggested" : "Yes",
            TickAnswer.No => box.Pending ? "No suggested, not accepted" : "No",
            _ => "not answered",
        };
    }

    /// <summary>The tag beside a suggestion of No not accepted yet: never the grey "No" of an answer (a blank is never
    /// shown as No: review round 1).</summary>
    public const string SuggestsNoWord = "suggested No";

    /// <summary>A folded level's heading: "› Level 2 · 20 rooms, 3 not answered".</summary>
    public static string FoldedLevel(string level, IReadOnlyList<TickBox> boxes, bool openings = false)
    {
        ArgumentNullException.ThrowIfNull(boxes);
        var blank = boxes.Count(b => b.Answer == TickAnswer.Blank || b.Pending);
        return $"{level} · {Count(boxes.Count, openings ? "opening" : "room")}" + (blank > 0 ? $", {blank} not answered" : "");
    }
}
