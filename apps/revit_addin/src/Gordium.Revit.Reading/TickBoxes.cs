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
public sealed record TickBox(string Id, string Name, string Level, TickAnswer Answer, bool Suggested, bool Coverable, string Why);

/// <summary>One per-room Yes / No line as boxes.</summary>
/// <param name="Key">The line's key (<see cref="RoomsMarks.SleepingKey"/>, "can_be_locked", "pass_through").</param>
/// <param name="Mark">Its mark.</param>
/// <param name="Boxes">Its rooms' boxes, in the model's order.</param>
public sealed record TickList(string Key, MarkDefinition Mark, IReadOnlyList<TickBox> Boxes)
{
    /// <summary>How many boxes are not answered.</summary>
    public int NotAnswered => Boxes.Count(b => b.Answer == TickAnswer.Blank);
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
            return new TickBox(r.Id, r.Name, LevelOf(r.Level), answer, suggested, answer == TickAnswer.Blank && coverable.Contains(r.Id), r.Why);
        })]);
    }

    /// <summary>A per-room Yes / No line's boxes (<see cref="ChecklistLine.YesNo"/>): the architect's own tick first (Yes
    /// or No), then their statement over a blank (No), then what the mark holds; blank is not answered.</summary>
    public static TickList Of(ChecklistLine line, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(line);
        return new(line.Key, line.Mark, [.. line.YesNo.Select(e =>
        {
            var mine = draft?.MarkTick(line.Mark, e.Id, e.Name);
            var stated = mine is null && e.Value is null && draft?.StatedMarkNo(line.Mark, e.Id, e.Name) == true;
            var (answer, why) = mine switch
            {
                true => (TickAnswer.Yes, "Ticked by you"),
                false => (TickAnswer.No, "Unticked by you: No"),
                null when stated => (TickAnswer.No, "No: you said the unticked ones are No"),
                null => e.Value switch
                {
                    true => (TickAnswer.Yes, $"{line.Mark.Name} is Yes in the model"),
                    false => (TickAnswer.No, $"{line.Mark.Name} is No in the model"),
                    null => (TickAnswer.Blank, $"Not answered: {line.Mark.Name} is blank, so its rules need review"),
                },
            };
            return new TickBox(e.Id, e.Name, LevelOf(e.Level), answer, false, answer == TickAnswer.Blank, why);
        })]);
    }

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
    /// room still named as when they answered. Nothing else: a blank is never written.</summary>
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
        return [.. SleepingRooms.Writes(screen.Rooms, draft), .. screen.Lines.Where(l => l.YesNo.Count > 0).SelectMany(l => Writes(l, draft))];
    }

    /// <summary>What Save does to the per-room Yes / No lines (not the sleeping rooms: SleepingRooms.SaveWords), in words
    /// ("Sets Can be locked on 3 rooms."), or null when it writes none.</summary>
    public static string? MarksSaveWords(SetupScreen screen, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        var said = screen.Lines.Where(l => l.YesNo.Count > 0)
                         .Select(l => (Line: l, N: Writes(l, draft).Count)).Where(x => x.N > 0)
                         .Select(x => $"{Short(x.Line.Mark)} on {(x.N == 1 ? "1 room" : $"{x.N} rooms")}").ToList();
        return said.Count == 0 ? null : $"Sets {PaneWords.And(said)}.";
    }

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
        [.. Shown(list, open).Where(b => b.Answer == TickAnswer.Blank && b.Coverable)];

    /// <summary>The button that turns the not-answered boxes shown into No.</summary>
    public const string AllNo = "The unticked ones are No";

    /// <summary>The button's hover: what it marks, and what it leaves.</summary>
    public static string AllNoTip(int covers, int folded) =>
        $"Marks No on the {(covers == 1 ? "1 room" : $"{covers} rooms")} shown with nothing beside {(covers == 1 ? "it" : "them")}; " +
        (folded > 0 ? $"the {(folded == 1 ? "1 room" : $"{folded} rooms")} on folded levels stay as they are. " : "") + "Written on Save.";

    /// <summary>Taking the statement back.</summary>
    public const string TakeBack = "Take back those Nos";

    /// <summary>The amber line counting what is not answered.</summary>
    public static string NotAnsweredLine(int n) =>
        (n == 1 ? "1 not answered yet." : $"{n} not answered yet.") + " Unticked rooms without “No” count as not answered, so their rules need review.";

    /// <summary>The key under the boxes.</summary>
    public const string Legend = "☑ = Yes · ☐ with “No” = No · ☐ alone = not answered.";

    /// <summary>The small word beside an unticked box answered No.</summary>
    public const string NoWord = "No";

    /// <summary>The small tag beside a box Gordium ticked from its reading (taken only as today's rules say).</summary>
    public const string SuggestedWord = "suggested";

    /// <summary>The line under a list's card: what a tick asks, per list.</summary>
    public static string Ask(string key) => key switch
    {
        RoomsMarks.SleepingKey => "Tick each room used or meant for sleeping",
        "can_be_locked" => "Tick each room that can be locked against people passing through",
        "pass_through" => "Tick each room an escape route may pass through",
        _ => "Tick each room where this is Yes",
    };

    /// <summary>A box's name to a screen reader: the room, the question, and its answer ("Bedroom 2: sleeping room, not
    /// answered").</summary>
    public static string BoxName(TickList list, TickBox box)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(box);
        var what = list.Key == RoomsMarks.SleepingKey ? "sleeping room" : Short(list.Mark).ToLowerInvariant();
        var answer = box.Answer switch
        {
            TickAnswer.Yes => box.Suggested ? "Yes, suggested" : "Yes",
            TickAnswer.No => "No",
            _ => "not answered",
        };
        return $"{box.Name}: {what}, {answer}";
    }

    /// <summary>A folded level's heading: "› Level 2 · 20 rooms, 3 not answered".</summary>
    public static string FoldedLevel(string level, IReadOnlyList<TickBox> boxes)
    {
        ArgumentNullException.ThrowIfNull(boxes);
        var blank = boxes.Count(b => b.Answer == TickAnswer.Blank);
        return $"{level} · {(boxes.Count == 1 ? "1 room" : $"{boxes.Count} rooms")}" + (blank > 0 ? $", {blank} not answered" : "");
    }
}
