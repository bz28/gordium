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

    /// <summary>Each row as drawn. The architect's pick first; else what the model marks (the first Yes, "+N" for more;
    /// every one No: None of these); else Gordium's suggested Yes; else needs you, with why.</summary>
    public static IReadOnlyList<PickRowView> Rows(ChecklistLine line, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(line);
        var value = line.YesNo.ToDictionary(e => e.Id, e => e.Value, StringComparer.Ordinal);
        var yes = line.Suggestions.Where(s => s.Value.Integer == 1).Select(s => s.Element).ToHashSet(StringComparer.Ordinal);
        return [.. line.OnePick.Select(g =>
        {
            if (draft?.Picked(line.Mark, g.Key, g.Name) is { } mine)
                return new PickRowView(g, mine, 0, PickState.YourPick, null);
            var held = g.Members.Where(m => value.GetValueOrDefault(m) == true).ToList();
            if (held.Count > 0)
                return new PickRowView(g, held[0], held.Count - 1, PickState.InModel, null);
            if (g.Members.Count > 0 && g.Members.All(m => value.GetValueOrDefault(m) == false))
                return new PickRowView(g, None, 0, PickState.InModel, null);
            if (g.Members.FirstOrDefault(yes.Contains) is { } suggested)
                return new PickRowView(g, suggested, 0, PickState.GordiumsPick, null);
            var why = g.Options.Count == 0
                ? line.Key == TickBoxes.ExitDoorKey ? "No door out of it is drawn. Pick one, or leave it and it shows as needs review."
                                                    : "No window in this room opens. Pick one, or leave it and it shows as needs review."
                : "Gordium couldn't tell which one. Pick one, or leave it and it shows as needs review.";
            return new PickRowView(g, null, 0, PickState.NeedsYou, why);
        })];
    }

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

    /// <summary>What "Accept N picks" writes for the rows showing Gordium's pick, as a pick of the architect's would (Ben,
    /// 2026-12-19: one pick, the room's others No): Gordium's suggested Yes on the one shown, and No on each other member
    /// still blank (its own suggested No where it has one). Never a row the model or the architect answered.</summary>
    public static IReadOnlyList<Suggestion> Accepts(ChecklistLine line, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(line);
        var element = line.YesNo.ToDictionary(e => e.Id, StringComparer.Ordinal);
        var suggested = line.Suggestions.Where(s => !s.OnType).GroupBy(s => s.Element, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var take = new List<Suggestion>();
        foreach (var r in Rows(line, draft).Where(r => r.State == PickState.GordiumsPick && r.Shown is not null))
        {
            take.Add(suggested[r.Shown!]);
            var pick = element.TryGetValue(r.Shown!, out var p) ? p.Name : r.Shown!;
            foreach (var m in r.Row.Members.Where(m => m != r.Shown && element.TryGetValue(m, out var e) && e.Value is null))
                take.Add(suggested.TryGetValue(m, out var s) && s.Value.Integer == 0 ? s
                    : new Suggestion(m, false, line.Mark, new MarkValue(true, 0), "No", element[m].Name,
                                     $"{r.Row.Name}'s {(line.Key == TickBoxes.ExitDoorKey ? "exit door" : "escape opening")} is picked as {pick}: one is what the law asks"));
        }
        return take;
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
        Add(rows.Count(r => r.State == PickState.InModel), "already in your model");
        Add(rows.Count(r => r.State == PickState.YourPick), "picked by you");
        Add(rows.Count(r => r.State == PickState.NeedsYou), rows.Count(r => r.State == PickState.NeedsYou) == 1 ? "needs you" : "need you");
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
    public static string Tag(PickState s) => s switch
    {
        PickState.YourPick => "your pick",
        PickState.InModel => "✓ in model",
        PickState.GordiumsPick => "Gordium's pick",
        _ => "needs you",
    };

    /// <summary>A dwelling unit's key from a room's number, as drawn sets number an apartment's rooms: what comes before
    /// its last "-" when one or two letters or digits follow it ("101" of "101-1", "2B" of "2B-3"); else null (the model
    /// names no units: "B-101" is a building's room 101, never unit B).</summary>
    public static string? UnitOf(string? number) =>
        number?.Trim() is { Length: > 2 } n && n.LastIndexOf('-') is > 0 and var at && n.Length - at - 1 is 1 or 2
        && n[(at + 1)..].All(char.IsLetterOrDigit) ? n[..at].Trim() : null;
}
