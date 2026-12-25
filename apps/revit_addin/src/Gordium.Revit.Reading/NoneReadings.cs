namespace Gordium.Revit.Reading;

/// <summary>What the last check read the model to show none of, where nothing was stated (the worker's
/// <c>none_readings</c>, model_measurement/interior/none_readings.py; GOD-97): readings the building checklist offers on
/// their "has none" line, taken only by the architect's click (Use what the model shows), never sent by themselves
/// (the coordinator's rule 3, 2026-12-21: every derived "none" is a reading to confirm). Words only: no row reads them;
/// the tick the click writes is the architect's statement, read as any other.</summary>
public static class NoneReadings
{
    /// <summary>The kinds the worker reads, each with its tick and the Setup answers its reading rests on
    /// (<c>RestsOn</c>): exactly <c>none_readings.KINDS</c> (a test reads them from Python). A reading is offered only
    /// while each of those answers is as it was at the check that read it (<see cref="Current"/>): the ramp and the two
    /// devices are read from the stairs, which the add-in sends as every stair only while Gordium: These are all the
    /// stairs is Yes (InteriorReader; none_readings.py `_stairs`, `_ramp`), and Gordium: No stairs empties that list
    /// (review of #572: the architect set These are all the stairs to No after the check, and the card still offered
    /// the three, one click from setting 1011.14, 1011.15 and the ramp rules aside). Never its own tick: answered in the
    /// form, either way, the line is offered nowhere (it isn't blank), and the reading kept holds the line's place first
    /// on the card rather than dropping it under "N more" as it is clicked (Revit eval of #572); saved, the change drops
    /// every reading. A new kind declares every Setup answer its reading reads. What it reads from the drawing (an
    /// element's Not a stair, a level's No rooms on this level) is covered by <see cref="AfterChange"/>: any change to the model drops every reading; what changes with no
    /// change event (the design option, the phases, worksets, links) by <see cref="Held"/>'s Context.</summary>
    public static readonly IReadOnlyList<(string Kind, MarkDefinition Mark, IReadOnlyList<MarkDefinition> RestsOn)> Kinds =
    [
        // the basement's reading compares rooms' floors with the ground read at openings, which the add-in reads only
        // from a Toposolid taken as finished ground (GroundReader: Gordium: Toposolid is finished ground), and with each
        // stair's foot, read from the stairs sent (none sent beside a No stairs ticked: kept on that answer too)
        ("basement", Marks.NoBasements, [Marks.ToposolidFinished, Marks.NoStairs]),
        ("ramp", Marks.NoRamps, [Marks.AllStairs, Marks.NoStairs]),
        ("alternating_tread_device", Marks.NoAlternatingTreadDevices, [Marks.AllStairs, Marks.NoStairs]),
        ("ships_ladder", Marks.NoShipLadders, [Marks.AllStairs, Marks.NoStairs]),
    ];

    /// <summary>The readings of one check with the answers they rested on then (<see cref="Hold"/>), kept until the
    /// next check (SetupFlow), and the model's state no change event marks as the check read it (<c>Context</c>: the
    /// add-in's ReadingsContext, the design option, phases, worksets, links and bound parameters; null where it can't be
    /// relied on, a workshared project or one with links: never offered).</summary>
    public sealed record Held(IReadOnlyDictionary<Guid, string> Readings, IReadOnlyDictionary<Guid, string> RestedOn, string? Context);

    /// <summary>Keeps <paramref name="readings"/> with each answer its kind rests on (<c>RestsOn</c>), as
    /// <paramref name="model"/> (the project's marks as read when the check's answer is shown; a check gone stale while it
    /// ran keeps no readings, so they are the marks it was read with) held them, and the <paramref name="context"/> it was
    /// read in.</summary>
    public static Held Hold(IReadOnlyDictionary<Guid, string> readings, RevitModel model, string? context)
    {
        ArgumentNullException.ThrowIfNull(readings);
        ArgumentNullException.ThrowIfNull(model);
        // a reading of a line already answered in the model isn't held: the add-in sends only a tick Yes it can take, so
        // the worker reads a kind whose tick is saved No too; offered nowhere (the line isn't blank), it would only lift
        // that line first on the card for no reason shown (review of #572's eval fixes)
        var kept = readings.Where(r => Kinds.FirstOrDefault(k => k.Mark.Guid == r.Key) is not { Mark: { } own }
                                       || Answer(own, model, null) == "")
                           .ToDictionary(r => r.Key, r => r.Value);
        var rested = new Dictionary<Guid, string>();
        foreach (var (_, mark, restsOn) in Kinds.Where(k => kept.ContainsKey(k.Mark.Guid)))
            foreach (var m in restsOn)
                rested[m.Guid] = Answer(m, model, null);
        return new(kept, rested, context);
    }

    /// <summary>The check's readings the add-in could take as a tick: one whose tick, as the check read it
    /// (<paramref name="ticks"/>, InteriorReadResult.Ticks), something drawn contradicts or could hide (HasNone.Read's
    /// conflicts or blockers) is never offered, since the click would write a tick Gordium then doesn't use (GOD-231: a
    /// generic model marked Gordium: Not a stair leaves every stair sent, so the worker reads no ramps, while the add-in
    /// holds "no ramps" back beside it). None without the ticks (the inside not read).</summary>
    public static IReadOnlyDictionary<Guid, string> Takeable(IReadOnlyDictionary<Guid, string> readings, IReadOnlyList<NoneTick>? ticks)
    {
        ArgumentNullException.ThrowIfNull(readings);
        if (ticks is null)
            return new Dictionary<Guid, string>();
        return readings.Where(r => ticks.FirstOrDefault(t => t.Kind.Mark.Guid == r.Key) is not { } t
                                   || (t.Conflicts.Count == 0 && t.Blockers.Count == 0))
                       .ToDictionary(r => r.Key, r => r.Value);
    }

    /// <summary>The held readings still offered: each whose answers (<c>RestsOn</c>) are as they were at its check, in
    /// the model now and in the form (<paramref name="draft"/>: a choice not yet saved counts, blank too); a reading
    /// whose answer changed since is dropped (never offered on what no longer holds), as is one of a kind not known.
    /// None while the model's <paramref name="context"/> isn't the one they were read in (a design option switched, a
    /// link loaded, a workset opened: no change event says so; review round of GOD-162), nor where it isn't known.</summary>
    public static IReadOnlyDictionary<Guid, string> Current(Held? held, RevitModel model, SetupDraft? draft, string? context)
    {
        ArgumentNullException.ThrowIfNull(model);
        var still = new Dictionary<Guid, string>();
        if (held is null || held.Context is null || held.Context != context)
            return still;
        foreach (var (_, mark, restsOn) in Kinds)
            if (held.Readings.TryGetValue(mark.Guid, out var words)
                && restsOn.All(m => held.RestedOn.TryGetValue(m.Guid, out var then) && then == Answer(m, model, draft)))
                still[mark.Guid] = words;
        return still;
    }

    /// <summary>The held readings after a change to their project (Revit's DocumentChanged, its
    /// <paramref name="transactions"/>' names): none once it changes the check (<see cref="ResultRows.ChangesTheCheck"/>,
    /// the form's own Save included), since a reading rests on the model as checked (an element's Not a stair un-ticked,
    /// the ground's phase changed: the reading may no longer be read); the check's own changes keep them. The next
    /// check reads them again.</summary>
    public static Held? AfterChange(Held? held, IReadOnlyCollection<string> transactions, bool committed) =>
        held is null || ResultRows.ChangesTheCheck(transactions, committed) ? null : held;

    /// <summary>A Setup answer as one word to compare: the form's choice where one is made (<see cref="SetupDraft.Chose"/>),
    /// else the model's; a yes/no as "Yes", "No" or "" (not stated), anything else its text or count, "" for none.</summary>
    private static string Answer(MarkDefinition m, RevitModel model, SetupDraft? draft)
    {
        if (draft is not null && draft.Chose(m))
        {
            var chosen = (draft.Chosen(m) ?? "").Trim();
            return m.Kind != MarkValueKind.YesNo ? chosen
                   : chosen.Equals("Yes", StringComparison.OrdinalIgnoreCase) ? "Yes"
                   : chosen.Equals("No", StringComparison.OrdinalIgnoreCase) ? "No" : "";
        }
        var v = SetupFacts.Value(model, m);
        return m.Kind == MarkValueKind.YesNo ? Marks.YesNo(v) switch { true => "Yes", false => "No", null => "" }
               : Marks.Text(v) ?? Marks.Count(v)?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
    }

    /// <summary>The answer's readings, by tick: why the model shows none. Empty when none was sent (an older worker,
    /// nothing read) or a reading can't be read; a kind not known is left out.</summary>
    public static IReadOnlyDictionary<Guid, string> Read(System.Text.Json.JsonElement result)
    {
        var read = new Dictionary<Guid, string>();
        if (result.ValueKind != System.Text.Json.JsonValueKind.Object || !result.TryGetProperty("none_readings", out var given)
            || given.ValueKind != System.Text.Json.JsonValueKind.Object)
            return read;
        foreach (var (kind, mark, _) in Kinds)
            if (given.TryGetProperty(kind, out var why) && why.ValueKind == System.Text.Json.JsonValueKind.String
                && why.GetString() is { Length: > 0 } words)
                read[mark.Guid] = words;
        return read;
    }
}
