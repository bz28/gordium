namespace Gordium.Revit.Reading;

/// <summary>What the last check read the model to show none of, where nothing was stated (the worker's
/// <c>none_readings</c>, model_measurement/interior/none_readings.py; GOD-97): readings the building checklist offers on
/// their "has none" line, taken only by the architect's click (Use what the model shows), never sent by themselves
/// (the coordinator's rule 3, 2026-12-21: every derived "none" is a reading to confirm). Words only: no row reads them;
/// the tick the click writes is the architect's statement, read as any other.</summary>
public static class NoneReadings
{
    /// <summary>The kinds the worker reads, each with its line: exactly <c>none_readings.KINDS</c> and
    /// <c>BUILDING_KINDS</c> (a test reads them from Python).</summary>
    public static readonly IReadOnlyList<(string Kind, MarkDefinition Mark)> Kinds =
    [
        ("basement", Marks.NoBasements),
        ("ramp", Marks.NoRamps),
        ("alternating_tread_device", Marks.NoAlternatingTreadDevices),
        ("ships_ladder", Marks.NoShipLadders),
        // the building checklist's facts (GOD-96): read "No" (the line's own NoneValue), the same way
        ("horizontal_exits", Marks.HorizontalExits),
        ("exterior_exit_stairways", Marks.ExteriorExitStairways),
        ("accessory_occupancies", Marks.AccessoryOccupancies),
        ("special_fire_protectives", Marks.SpecialFireProtectives),
    ];

    /// <summary>The answer's readings, by tick: why the model shows none. Empty when none was sent (an older worker,
    /// nothing read) or a reading can't be read; a kind not known is left out.</summary>
    public static IReadOnlyDictionary<Guid, string> Read(System.Text.Json.JsonElement result)
    {
        var read = new Dictionary<Guid, string>();
        if (result.ValueKind != System.Text.Json.JsonValueKind.Object || !result.TryGetProperty("none_readings", out var given)
            || given.ValueKind != System.Text.Json.JsonValueKind.Object)
            return read;
        foreach (var (kind, mark) in Kinds)
            if (given.TryGetProperty(kind, out var why) && why.ValueKind == System.Text.Json.JsonValueKind.String
                && why.GetString() is { Length: > 0 } words)
                read[mark.Guid] = words;
        return read;
    }
}
