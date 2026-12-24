namespace Gordium.Revit.Reading;

/// <summary>One element's small menu in a line's drop-down (GOD-21, Ben 2026-12-19: How windows open, Room use, Exits,
/// Room function laid out as the tick lists, a menu in place of the tick).</summary>
/// <param name="Id">What the mark is written on (a type's UniqueId for a type's mark).</param>
/// <param name="Name">It in the architect's words.</param>
/// <param name="Group">Its heading: its level, or Windows / Doors.</param>
/// <param name="Shown">The word the menu shows: the architect's pick, else the word the mark holds, else Gordium's
/// suggestion; null: "Not set".</param>
/// <param name="Held">The word the mark holds (null: blank, or a word Gordium doesn't read).</param>
/// <param name="Pending">Shown is Gordium's suggestion, not taken: written only by Accept, never by Save.</param>
/// <param name="Mine">Shown is the architect's own pick (written on Save).</param>
/// <param name="Words">The menu's words.</param>
/// <param name="Why">Why it shows what it shows (on hover).</param>
public sealed record PickBox(string Id, string Name, string Group, string? Shown, string? Held, bool Pending, bool Mine,
                             IReadOnlyList<string> Words, string Why);

/// <summary>A word-per-element line as menus.</summary>
public sealed record PickList(string Key, MarkDefinition Mark, IReadOnlyList<PickBox> Boxes, string? NoneWord)
{
    /// <summary>How many are not answered: "Not set", or a suggestion not accepted yet.</summary>
    public int NotAnswered => Boxes.Count(b => b.Shown is null && NoneWord is null || b.Pending);    // a blank exit: not an exit
}

public static class PickLists
{
    /// <summary>Exits' menu word for a door that is no exit: written blank (a blank Exit is "not an exit").</summary>
    public const string NotAnExit = "Not an exit";

    /// <summary>The menu's word for nothing chosen: never written.</summary>
    public const string NotSet = "Not set";

    /// <summary>The line's menus: the architect's pick first, then the word the mark holds, then Gordium's suggestion
    /// (shown with "suggested", not answered until Accept takes it); else Not set.</summary>
    public static PickList Of(ChecklistLine line, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(line);
        var suggested = line.Suggestions.GroupBy(x => x.Element, StringComparer.Ordinal)
                            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var boxes = line.Picks.Select(e =>
        {
            var mine = draft?.Picked(line.Mark, e.Id, e.Name);
            var offer = mine is null && e.Value is null && suggested.TryGetValue(e.Id, out var x) && Word(x, e.Words) is { } w ? (x, w) : default;
            var (shown, why) = mine is not null ? (mine, $"Chosen by you: {mine}. Written on Save.")
                : e.Value is not null ? (e.Value, $"{line.Mark.Name} is {e.Value} in the model")
                : offer.w is not null ? (offer.w, $"Suggested {offer.w}: {offer.x.Basis}. Not saved until you accept it.")
                : ((string?)null, $"Not set: {line.Mark.Name} is blank, so its rules need review");
            if (line.NoneWord is not null && mine is null && e.Value is null && offer.w is null)
                why = $"Not set: blank, which Gordium reads as {line.NoneWord.ToLowerInvariant()}";
            return new PickBox(e.Id, e.Name, e.Group, shown, e.Value, mine is null && offer.w is not null, mine is not null,
                               line.NoneWord is { } none ? [.. e.Words, none] : e.Words, why);
        }).ToList();
        return new(line.Key, line.Mark, boxes, line.NoneWord);
    }

    /// <summary>A suggestion's word as the menu writes it, when it is one of the menu's.</summary>
    private static string? Word(Suggestion s, IReadOnlyList<string> words) =>
        (s.Value.Text ?? s.Words) is { } w ? words.FirstOrDefault(x => string.Equals(x, w.Trim(), StringComparison.OrdinalIgnoreCase)) : null;

    /// <summary>The writes Save makes for a line's menus: only the architect's own picks, where they differ from what the
    /// mark holds, and only for an element still named as when picked; "Not an exit" written blank. Never a suggestion
    /// (Accept writes those), never Not set.</summary>
    public static IReadOnlyList<MarkWrite> Writes(ChecklistLine line, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (draft is null)
            return [];
        var writes = new List<MarkWrite>();
        foreach (var e in line.Picks)
        {
            if (draft.Picked(line.Mark, e.Id, e.Name) is not { } mine)
                continue;
            var none = mine == line.NoneWord;
            if (none ? e.Value is null : string.Equals(mine, e.Value, StringComparison.Ordinal))
                continue;
            writes.Add(new MarkWrite(e.Id, e.OnType, line.Mark, new MarkValue(true, Text: none ? "" : mine), e.OnType ? $"type {e.Name}" : e.Name));
        }
        return writes;
    }

    /// <summary>Every line's menus' writes.</summary>
    public static IReadOnlyList<MarkWrite> AllWrites(SetupScreen screen, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        return [.. screen.Lines.Where(l => l.Picks.Count > 0).SelectMany(l => Writes(l, draft))];
    }

    /// <summary>A pick not saved over a word the mark holds: the check would read the saved word, so it is refused
    /// until Save (as TickBoxes.ChangesHeld). A pick over a blank never blocks: read blank, its rules in review.</summary>
    public static bool ChangesHeld(SetupScreen screen, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        return screen.Lines.Where(l => l.Picks.Count > 0)
                     .Any(l => Writes(l, draft).Any(w => l.Picks.Any(e => e.Id == w.Element && e.Value is not null)));
    }

    /// <summary>What Save does to the menus, in words ("Sets Use on 3 rooms."), or null.</summary>
    public static string? SaveWords(SetupScreen screen, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        var said = screen.Lines.Where(l => l.Picks.Count > 0).Select(l => (Line: l, N: Writes(l, draft).Count)).Where(x => x.N > 0)
                         .Select(x => $"{TickBoxes.Short(x.Line.Mark)} on {Count(x.N, Noun(x.Line))}").ToList();
        return said.Count == 0 ? null : $"Sets {PaneWords.And(said)}.";
    }

    internal static string Noun(ChecklistLine l) => l.Picks.Any(e => e.OnType) ? "type" : l.NoneWord is not null ? "door" : "room";

    private static string Count(int n, string noun) => n == 1 ? $"1 {noun}" : $"{n} {noun}s";

    /// <summary>The drop-down's face in short: "12 set · 4 suggested · 3 not set".</summary>
    public static string Summary(PickList list)
    {
        ArgumentNullException.ThrowIfNull(list);
        var set = list.Boxes.Count(b => b.Shown is not null && !b.Pending);
        var suggested = list.Boxes.Count(b => b.Pending);
        var notSet = list.Boxes.Count(b => b.Shown is null);
        var parts = new List<string>();
        if (set > 0)
            parts.Add($"{set} set");
        if (suggested > 0)
            parts.Add($"{suggested} suggested");
        if (notSet > 0)
            parts.Add(list.NoneWord is not null ? $"{notSet} not exits" : $"{notSet} not set");
        return parts.Count == 0 ? "Nothing to set" : string.Join(" · ", parts);
    }

    /// <summary>The line above a line's drop-down: what each menu asks.</summary>
    public static string Ask(string key) => key switch
    {
        "operation" => "Choose how each window and door type opens",
        // GOD-79: each says what reads it, so the two room lists never read as one question asked twice
        "room_use" => RoomUseAsk,
        "exit" => "Choose which kind of exit each door is",
        "room_function" => RoomFunctionAsk,
        _ => "Choose one for each",
    };

    /// <summary>The Room use (escape routes) list's line: what each room is, as the escape routes read it.</summary>
    public const string RoomUseAsk =
        "Choose what each room is (a corridor, a kitchen, a closet). The escape routes read it: which rooms a route may pass through.";

    /// <summary>The Room function (occupant count) list's line: what each room is used for, as the occupant count reads it.</summary>
    public const string RoomFunctionAsk =
        "Choose what each room is used for. The occupant count reads it: each room's occupant load factor from BCNYS Table 1004.5.";

    /// <summary>The groups, in the order first given.</summary>
    public static IReadOnlyList<(string Group, IReadOnlyList<PickBox> Boxes)> Groups(PickList list)
    {
        ArgumentNullException.ThrowIfNull(list);
        return [.. list.Boxes.GroupBy(b => b.Group, StringComparer.Ordinal).Select(g => (g.Key, (IReadOnlyList<PickBox>)g.ToList()))];
    }

    /// <summary>The amber line counting what is not answered.</summary>
    public static string NotAnsweredLine(int n) =>
        (n == 1 ? "1 not answered yet." : $"{n} not answered yet.") + " Not set and a suggestion not accepted count as not answered, so their rules need review.";
}
