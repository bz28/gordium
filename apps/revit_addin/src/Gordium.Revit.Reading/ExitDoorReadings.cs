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
