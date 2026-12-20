namespace Gordium.Revit.Reading;

/// <summary>One choice of a window or door among those it may be (Ben, 2026-12-19): a bedroom's escape window among
/// the room's own windows and doors, a dwelling unit's exit door among the doors out of it.</summary>
/// <param name="Id">The window's or door's UniqueId.</param>
/// <param name="Name">Its tag ("WN01").</param>
/// <param name="Size">Its frame ("3'-0\" × 5'-0\""), or null.</param>
/// <param name="Largest">The largest of the room's windows that open (said in the menu).</param>
public sealed record PickOption(string Id, string Name, string? Size, bool Largest);

/// <summary>One row of a one-pick line: a bedroom (escape windows) or a dwelling unit (exit doors).</summary>
/// <param name="Key">The room's or unit's key (the draft's pick is kept under it).</param>
/// <param name="Name">The room or unit in the architect's words.</param>
/// <param name="Group">Its heading: its unit ("Unit 101") or its level.</param>
/// <param name="Members">Every window or door the pick decides: the one picked Yes, every other No.</param>
/// <param name="Options">The ones the menu offers (a fixed window never: it doesn't open).</param>
public sealed record PickGroup(string Key, string Name, string Group, IReadOnlyList<string> Members, IReadOnlyList<PickOption> Options);

/// <summary>What a row shows.</summary>
public enum PickState { YourPick, InModel, GordiumsPick, NeedsYou }

/// <summary>A row as drawn: the option shown (null: none chosen, "Choose…"; <see cref="OnePicks.None"/>: None of these),
/// how many more the model marks Yes (the "+1"), its tag, and why it needs the architect.</summary>
public sealed record PickRowView(PickGroup Row, string? Shown, int More, PickState State, string? Reason);

public static class OnePicks
{
    /// <summary>The menu's last word, and the draft's pick for it: every one of the row's No.</summary>
    public const string None = "None of these";

    /// <summary>The menu's word before a choice.</summary>
    public const string Choose = "Choose…";

    /// <summary>Each row as drawn. The architect's pick first (one still the row's); else what the model marks (the first
    /// Yes, "+N" for more; every one No: None of these), needing the architect while another is blank; else Gordium's
    /// suggested Yes (the largest window's where two are suggested); else needs you, with why.</summary>
    public static IReadOnlyList<PickRowView> Rows(ChecklistLine line, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(line);
        var value = line.YesNo.ToDictionary(e => e.Id, e => e.Value, StringComparer.Ordinal);
        var name = line.YesNo.ToDictionary(e => e.Id, e => e.Name, StringComparer.Ordinal);
        var yes = line.Suggestions.Where(s => s.Value.Integer == 1).Select(s => s.Element).ToHashSet(StringComparer.Ordinal);
        var exit = line.Key == TickBoxes.ExitDoorKey;
        return [.. line.OnePick.Select(g =>
        {
            if (draft?.Picked(line.Mark, g.Key, g.Name) is { } mine && (mine == None || g.Members.Contains(mine, StringComparer.Ordinal)))
                return new PickRowView(g, mine, 0, PickState.YourPick, null);
            var held = g.Members.Where(m => value.GetValueOrDefault(m) == true).ToList();
            var blank = g.Members.Where(m => value.GetValueOrDefault(m) is null).ToList();
            if (held.Count > 0)
                return blank.Count == 0 || held.Count > 1
                    ? new PickRowView(g, held[0], held.Count - 1, PickState.InModel, null)
                    // the others still blank: not answered, so the row's rules need review (review round 3). "Choose…"
                    // shown, so choosing the one marked Yes is a pick (it marks the others No)
                    : new PickRowView(g, null, 0, PickState.NeedsYou,
                        $"{TickBoxes.ChipName(name[held[0]])} is marked Yes; {string.Join(", ", blank.Select(m => TickBoxes.ChipName(name[m])))} not answered. " +
                        $"Pick the {(exit ? "exit door" : "escape window")} to mark the others No.");
            if (g.Members.Count > 0 && blank.Count == 0)
                return new PickRowView(g, None, 0, PickState.InModel, exit ? "No door is marked its exit, so its exit rule fails." : "No window is marked its escape opening, so its escape rule fails.");
            var suggested = g.Options.Where(o => yes.Contains(o.Id)).OrderByDescending(o => o.Largest).Select(o => o.Id).FirstOrDefault()
                            ?? g.Members.FirstOrDefault(yes.Contains);
            if (suggested is not null)
                return new PickRowView(g, suggested, 0, PickState.GordiumsPick, null);
            var why = g.Members.Count == 0 ? exit ? "No door out of it is drawn." : "No window or door is drawn in this room."
                : g.Options.Count == 0 ? exit ? "No door out of it is drawn." : "No window in this room opens."
                : "Gordium couldn't tell which one.";
            return new PickRowView(g, null, 0, PickState.NeedsYou, why + (g.Members.Count == 0 ? " Its rules show as needs review." : " Pick one, or leave it and it shows as needs review."));
        })];
    }

    /// <summary>Whether the model already holds what the row shows: its one Yes and every other No (None of these: all
    /// No). Choosing that again takes a pick back; any other choice is a pick (review round 3: "+1" and a blank other
    /// could never be finished).</summary>
    public static bool Complete(ChecklistLine line, PickGroup g, string? shown)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(g);
        var value = line.YesNo.ToDictionary(e => e.Id, e => e.Value, StringComparer.Ordinal);
        return shown is not null && g.Members.Count > 0 && g.Members.All(m => value.GetValueOrDefault(m) == (m == shown));
    }

    /// <summary>Whether a room number's prefix is its level's own number, so the number counts rooms on the level, not in
    /// a unit: that number with at most one letter before it ("10" of "Level 10", "B1" of "B1 - Basement", "L1" or "01"
    /// of "Level 1", "01" of "L1" or "1st Floor", "B1" of "Basement 1"; review round 5). The level's own number is its
    /// last word that is a number (a letter before it, "st" "nd" "rd" "th" after it allowed), never another number in
    /// its name (the "10" of "Level 2 (10'-0\")", the "2" of "Tower 2 Level 3"), and the letter is that word's own or
    /// begins the word before it (review round 6: "A1" of "Building A - Level 1" is a unit's). A letter after the number
    /// is a unit's ("2B" of "Level 2"), and so is any other letter ("A1" of "Level 1").</summary>
    public static bool IsLevel(string prefix, string? level)
    {
        if (string.IsNullOrWhiteSpace(level) || string.IsNullOrWhiteSpace(prefix))
            return false;
        var words = level.Split([' ', '-', '_', '.'], StringSplitOptions.RemoveEmptyEntries);
        var m = System.Text.RegularExpressions.Regex.Match(prefix.Trim(), @"^([A-Za-z]?)0*(\d+)$");
        if (!m.Success)
            return false;
        var at = Array.FindLastIndex(words, w => LevelNumber.IsMatch(w));
        if (at < 0)
            return false;
        var own = LevelNumber.Match(words[at]);
        var letter = m.Groups[1].Value;
        return own.Groups[2].Value == m.Groups[2].Value
               && (letter.Length == 0 || string.Equals(letter, own.Groups[1].Value, StringComparison.OrdinalIgnoreCase)
                   || at > 0 && words[at - 1].StartsWith(letter, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A word that is a level's number: "1", "01", "L1", "1st" (its letter, then its digits).</summary>
    private static readonly System.Text.RegularExpressions.Regex LevelNumber =
        new(@"^([A-Za-z]?)0*(\d+)(?:st|nd|rd|th)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>A heading's or name's sort key: its numbers padded, so "Apartment 2" comes before "Apartment 10".</summary>
    public static string SortKey(string text) =>
        System.Text.RegularExpressions.Regex.Replace(text ?? "", @"\d+", m => m.Value.PadLeft(8, '0'));

    /// <summary>The writes Save makes for the rows the architect picked: the one picked Yes, every other member No
    /// (None of these: all No), each only where the model holds something else. Never a row not picked: a suggestion is
    /// written by Accept, a blank never.</summary>
    public static IReadOnlyList<MarkWrite> Writes(ChecklistLine line, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (draft is null)
            return [];
        var element = line.YesNo.ToDictionary(e => e.Id, StringComparer.Ordinal);
        var writes = new List<MarkWrite>();
        foreach (var g in line.OnePick)
        {
            if (draft.Picked(line.Mark, g.Key, g.Name) is not { } mine || (mine != None && !g.Members.Contains(mine, StringComparer.Ordinal)))
                continue;                                    // no pick, or a window no longer in the room: nothing
            foreach (var m in g.Members)
                if (element.TryGetValue(m, out var e) && e.Value != (m == mine))
                    writes.Add(new MarkWrite(m, false, line.Mark, new MarkValue(true, m == mine ? 1 : 0), e.Name));
        }
        return writes;
    }

    /// <summary>What a row shows with no pick of the architect's: the model's first Yes, None of these when every one is
    /// No, else null.</summary>
    public static string? Held(ChecklistLine line, PickGroup g)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(g);
        var value = line.YesNo.ToDictionary(e => e.Id, e => e.Value, StringComparer.Ordinal);
        return g.Members.FirstOrDefault(m => value.GetValueOrDefault(m) == true)
               ?? (g.Members.Count > 0 && g.Members.All(m => value.GetValueOrDefault(m) == false) ? None : null);
    }

    /// <summary>What "Accept N picks" writes: on each row showing Gordium's pick (and only those: review round 4) its
    /// suggested Yes, and Gordium's suggested No on the room's other blank ones. Never a No Gordium doesn't suggest (a
    /// window noted EGRESS or "Egress?" stays blank: review round 3); never a row the model or the architect
    /// answered.</summary>
    public static IReadOnlyList<Suggestion> Accepts(ChecklistLine line, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(line);
        var blank = line.YesNo.Where(e => e.Value is null).Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        var suggested = line.Suggestions.Where(s => !s.OnType).GroupBy(s => s.Element, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var take = new List<Suggestion>();
        foreach (var r in AcceptRows(line, draft))
        {
            take.Add(suggested[r.Shown!]);
            take.AddRange(r.Row.Members.Where(m => m != r.Shown && blank.Contains(m) && suggested.TryGetValue(m, out var s) && s.Value.Integer == 0)
                                       .Select(m => suggested[m]));
        }
        return take;
    }

    /// <summary>The rows Accept N picks answers (N): Gordium's picks alone (review round 4).</summary>
    public static IReadOnlyList<PickRowView> AcceptRows(ChecklistLine line, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(line);
        return [.. Rows(line, draft).Where(r => r.State == PickState.GordiumsPick)];
    }

    /// <summary>The ids the rows decide (never drawn again as a tick box).</summary>
    public static HashSet<string> Members(ChecklistLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.OnePick.SelectMany(g => g.Members).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>The card's line, counts that add up to the rows: "21 bedrooms · 15 picked by Gordium, 6 already in your
    /// model"; with any that need the architect, and any picked by them not saved.</summary>
    public static string CardLine(ChecklistLine line, SetupDraft? draft)
    {
        var rows = Rows(line, draft);
        var noun = line.Key == TickBoxes.ExitDoorKey ? (rows.Count == 1 ? "dwelling unit" : "dwelling units") : rows.Count == 1 ? "bedroom" : "bedrooms";
        var parts = new List<string>();
        void Add(int n, string words)
        {
            if (n > 0)
                parts.Add($"{n} {words}");
        }
        Add(rows.Count(r => r.State == PickState.GordiumsPick), "picked by Gordium");
        Add(rows.Count(r => r.State == PickState.InModel && r.Shown != None), "already in your model");
        Add(rows.Count(r => r.State == PickState.InModel && r.Shown == None), "none marked in your model");
        Add(rows.Count(r => r.State == PickState.YourPick), "picked by you");
        Add(rows.Count(r => r.State == PickState.NeedsYou), rows.Count(r => r.State == PickState.NeedsYou) == 1 ? "needs you" : "need you");
        // the other windows and doors (tick boxes) still not answered, so the card says what is left (review round 4)
        var others = TickBoxes.Of(line, draft).NotAnswered;
        if (others > 0)
            parts.Add($"{others} other {(line.Key == TickBoxes.ExitDoorKey ? (others == 1 ? "door" : "doors") : others == 1 ? "window or door" : "windows and doors")} not answered");
        return $"{rows.Count} {noun}" + (parts.Count == 0 ? "" : " · " + string.Join(", ", parts));
    }

    /// <summary>The question over the rows.</summary>
    public static string Question(string key) => key == TickBoxes.ExitDoorKey
        ? "Which door is each dwelling unit's own exit?"
        : "Which window does each bedroom escape by?";

    /// <summary>Why Gordium picked what it did, in one line.</summary>
    public static string WhyPicks(string key) => key == TickBoxes.ExitDoorKey
        ? "Why these picks: a door to the outside on the entry level, or one with an EGRESS note."
        : "Why these picks: the largest window that opens in each bedroom, or one with an EGRESS note.";

    /// <summary>"Accept 15 picks".</summary>
    public static string AcceptWords(int n) => n == 1 ? "Accept 1 pick" : $"Accept {n} picks";

    /// <summary>An option in a menu: "WN01 · 3'-0\" × 5'-0\" · largest", "+1" where the model marks one more Yes.</summary>
    public static string Label(PickOption o, int more = 0)
    {
        ArgumentNullException.ThrowIfNull(o);
        return o.Name + (o.Size is { } s ? $" · {s}" : "") + (o.Largest ? " · largest" : "") + (more > 0 ? $"  +{more}" : "");
    }

    /// <summary>A row's tag in words.</summary>
    public static string Tag(PickState s, bool none = false) => s switch
    {
        PickState.InModel when none => "none marked",
        PickState.YourPick => "your pick",
        PickState.InModel => "✓ in model",
        PickState.GordiumsPick => "Gordium's pick",
        _ => "needs you",
    };

    /// <summary>A dwelling unit's key from a room's number, as drawn sets number an apartment's rooms: what comes before
    /// its last "-" when one or two letters or digits follow it ("101" of "101-1", "2B" of "2B-3"); else null (the model
    /// names no units: "B-101" is a building's room 101, "BR-1" a bedroom, "2-01" a level's room: never a unit). The
    /// unit part has a digit and two characters or more; the checklist takes it only where two rooms or more share it.</summary>
    public static string? UnitOf(string? number) =>
        number?.Trim() is { Length: > 3 } n && n.LastIndexOf('-') is > 1 and var at && n.Length - at - 1 is 1 or 2
        && n[(at + 1)..].All(char.IsLetterOrDigit) && n[..at].Any(char.IsDigit) ? n[..at].Trim() : null;
}
