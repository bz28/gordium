namespace Gordium.Revit.Reading;

/// <summary>The stairs' doors straight outside that the last check read as exterior exit doors at the level of exit
/// discharge, not marked (the worker's <c>exit_door_readings</c>, model_measurement/routes/__init__.py
/// <c>_exit_doors_offered</c>; GOD-98): readings the Setup's Exits line suggests as "Exterior door at discharge", each
/// written only by the architect's Accept. Never taken by themselves: the add-in writes "Not an exit" as a blank
/// (<see cref="PickLists.NotAnExit"/>), so an unmarked door may be one the architect refused, and only the click tells
/// (the read-everything plan's review item 9). Words only: no row reads them.</summary>
public static class ExitDoorReadings
{
    /// <summary>The answer's readings, by door UniqueId: why the door reads as the stair's door out. Empty when none was
    /// sent (an older worker, none read) or the value isn't an object; an entry that isn't text is left out.</summary>
    public static IReadOnlyDictionary<string, string> Read(System.Text.Json.JsonElement result)
    {
        var read = new Dictionary<string, string>(StringComparer.Ordinal);
        if (result.ValueKind != System.Text.Json.JsonValueKind.Object || !result.TryGetProperty("exit_door_readings", out var given)
            || given.ValueKind != System.Text.Json.JsonValueKind.Object)
            return read;
        foreach (var door in given.EnumerateObject())
            if (door.Name.Length > 0 && door.Value.ValueKind == System.Text.Json.JsonValueKind.String
                && door.Value.GetString() is { Length: > 0 } words)
                read[door.Name] = words;
        return read;
    }
}

/// <summary>The doors the architect picked Not an exit on, by project, while Revit is open (review round 1 of GOD-98: the
/// pick writes nothing over a blank Exit, so once a Save forgot it the door was suggested again, and an Accept could
/// write it an exit). Kept from the pick itself, saved or not (a pick discarded still keeps the suggestion away: never
/// the unsafe side); a later pick of an exit kind, or taking the pick back, ends it. Moved here from the add-in's flow
/// in review round 3, so its behaviour is tested, not its source text.</summary>
public sealed class ExitRefusals
{
    private readonly Dictionary<string, HashSet<string>> _refused = new(StringComparer.Ordinal);

    /// <summary>Keeps or ends the refusal of <paramref name="door"/> in <paramref name="project"/>, from the word the
    /// architect picked on its Exits menu (null: the pick taken back).</summary>
    public void Picked(string project, string door, string? word)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(door);
        if (word == PickLists.NotAnExit)
        {
            if (!_refused.TryGetValue(project, out var set))
                _refused[project] = set = new HashSet<string>(StringComparer.Ordinal);
            set.Add(door);
        }
        else if (_refused.TryGetValue(project, out var set))
            set.Remove(door);
    }

    /// <summary>The project's doors out to suggest: <paramref name="read"/> (the last check's), less any refused.</summary>
    public IReadOnlyDictionary<string, string>? Offered(string project, IReadOnlyDictionary<string, string>? read)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (read is null || !_refused.TryGetValue(project, out var refused) || refused.Count == 0)
            return read;
        return read.Where(kv => !refused.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
    }
}

/// <summary>The last check's stairs' doors out (<see cref="ExitDoorReadings"/>), held as the readings of none are
/// (<see cref="NoneReadings.Held"/>; the merge review of #585 and #607, two skeptics): with the model's state no change
/// event marks as the check read it (<c>Context</c>: the add-in's ReadingsContext, null on a workshared project or one
/// with links), offered only while that state is the one now, and dropped by any change that changes the check
/// (<see cref="AfterChange"/>: a stair moved, a door changed, the ground regraded since), so a suggestion the architect
/// may Accept never rests on a model that is no longer the one read.</summary>
public sealed record ExitDoorsHeld(IReadOnlyDictionary<string, string> Doors, string? Context)
{
    /// <summary>The doors still offered with the model's state <paramref name="context"/> now: none where either isn't
    /// known or the two differ.</summary>
    public IReadOnlyDictionary<string, string>? Offered(string? context) =>
        Context is null || Context != context ? null : Doors;

    /// <summary>The held doors after a change to the model (Revit's DocumentChanged): dropped once the change changes the
    /// check (<see cref="ResultRows.ChangesTheCheck"/>: only the pane's own marks, street and hand-check writes don't; a
    /// Setup Save or Accept does, as for the readings of none, so the doors left are suggested again by the next check).</summary>
    public static ExitDoorsHeld? AfterChange(ExitDoorsHeld? held, IReadOnlyCollection<string> transactions, bool committed) =>
        held is null || ResultRows.ChangesTheCheck(transactions, committed) ? null : held;
}
