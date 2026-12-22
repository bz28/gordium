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
        ("exterior_exit_stairways", Marks.ExteriorExitStairways),
    ];

    /// <summary>The answers a reading rests on, by its line: offered only while each still says "has none" ("Yes") as the
    /// form shows it (the draft, else the saved mark). The exterior exit stairways' "No" rests on the architect's own "no
    /// stairs" and "no ramps" (none_readings.py): changed after the check, the reading is stale and never offered
    /// (GOD-96 review round 8). The other readings rest on the model, read again at each check.</summary>
    public static readonly IReadOnlyDictionary<Guid, IReadOnlyList<MarkDefinition>> RestsOn =
        new Dictionary<Guid, IReadOnlyList<MarkDefinition>>
        {
            [Marks.ExteriorExitStairways.Guid] = [Marks.NoStairs, Marks.NoRamps],
        };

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
