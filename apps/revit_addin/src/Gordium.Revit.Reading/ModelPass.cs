using System.Text.Json;

namespace Gordium.Revit.Reading;

/// <summary>Where the Setup form's "what the model shows" pass is (GOD-124): reading (the model read, the worker asked),
/// read (its answer held, for the model as it is now), or unread (it failed, or the worker is older than protocol 1.5).
/// "None of the others" is offered only once it is read (Ben's decision 1, 2026-12-21: until then, each line by hand).</summary>
public enum ModelPassState { Reading, Read, Unread }

/// <summary>A feature the model or the lot facts show (the worker's <c>shown.features</c>): surely, or maybe.</summary>
public sealed record ShownFeature(bool Sure, string Words);

/// <summary>
/// The worker's <c>model_shows</c> answer (design_checker/model_shows.py; protocol 1.5): what the model and the lot facts
/// show, worked out as Setup opens, with no routes, no rules and no AI. Words for the form, never a verdict: each line
/// it shows (or may show) one of is never stated none by "None of the others" (<see cref="BuildingChecklist.Coverable"/>);
/// the architect may still answer it by hand.
/// </summary>
public sealed record ModelShown
{
    /// <summary>Each building checklist fact shown, by its key (<c>building.&lt;fact&gt;</c> without the prefix).</summary>
    public IReadOnlyDictionary<string, ShownFeature> Features { get; init; } = new Dictionary<string, ShownFeature>();

    /// <summary>A floor that may stand below the ground, or a level below the rooms with none on it, or null.</summary>
    public BasementShown? Basement { get; init; }

    /// <summary>What the model shows none of, by tick (as the check's <c>none_readings</c>).</summary>
    public IReadOnlyDictionary<Guid, string> NoneReadings { get; init; } = new Dictionary<Guid, string>();

    /// <summary>Every level, lowest first, with its elevation (feet) and how many rooms stand on it (the stories count's
    /// level list, batch task T1).</summary>
    public IReadOnlyList<(string? Name, double Elevation, int Rooms)> Levels { get; init; } = [];

    /// <summary>The answer's <c>shown</c>, or null where it isn't one this form can read (then nothing is taken as
    /// read: <see cref="ModelPassState.Unread"/>, never a "none").</summary>
    public static ModelShown? Read(JsonElement result)
    {
        if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty("shown", out var shown)
            || shown.ValueKind != JsonValueKind.Object
            || !shown.TryGetProperty("features", out var features) || features.ValueKind != JsonValueKind.Object)
            return null;
        var read = new Dictionary<string, ShownFeature>(StringComparer.Ordinal);
        foreach (var p in features.EnumerateObject())
        {
            // a feature that can't be read is read as a maybe, with its fact named: never dropped (it would let a "none" over it)
            var sure = p.Value.ValueKind == JsonValueKind.Object && p.Value.TryGetProperty("sure", out var s) && s.ValueKind == JsonValueKind.True;
            var words = p.Value.ValueKind == JsonValueKind.Object && p.Value.TryGetProperty("words", out var w)
                        && w.ValueKind == JsonValueKind.String && w.GetString() is { Length: > 0 } said
                ? said : "the model may show one (what Gordium read can't be said)";
            read[p.Name] = new(sure, words);
        }
        var levels = new List<(string?, double, int)>();
        if (shown.TryGetProperty("levels", out var ls) && ls.ValueKind == JsonValueKind.Array)
            foreach (var l in ls.EnumerateArray())
                if (l.ValueKind == JsonValueKind.Object && l.TryGetProperty("elevation", out var z) && z.TryGetDouble(out var e)
                    && l.TryGetProperty("rooms", out var r) && r.TryGetInt32(out var n))
                    levels.Add((l.TryGetProperty("name", out var nm) && nm.ValueKind == JsonValueKind.String ? nm.GetString() : null, e, n));
        return new ModelShown
        {
            Features = read, Basement = BasementShown.Read(shown), NoneReadings = Reading.NoneReadings.Read(shown), Levels = levels,
        };
    }
}

/// <summary>The form's unsaved choices read beside the model's own marks (GOD-124, review round 1: the pass reads the
/// facts as the form shows them, a use chosen and not saved included).</summary>
public static class DraftFacts
{
    /// <summary><paramref name="inside"/> with Project Information's marks as the form holds them: each choice on a
    /// project mark in place of the model's (a Yes/No as 1 or 0, a count as a number, words as they are; one left
    /// blank, or a number that can't be read, as not stated).</summary>
    public static RevitModel Over(RevitModel inside, IReadOnlyDictionary<Guid, string>? chosen)
    {
        ArgumentNullException.ThrowIfNull(inside);
        if (chosen is null || chosen.Count == 0)
            return inside;
        var marks = new Dictionary<Guid, MarkValue>(inside.ProjectMarks);
        foreach (var m in Read)
        {
            if (!chosen.TryGetValue(m.Guid, out var raw))
                continue;
            var said = raw.Trim();
            marks[m.Guid] = said.Length == 0 || said == SetupFacts.LeaveBlank ? new MarkValue(false)
                : m.Kind switch
                {
                    MarkValueKind.YesNo => said == "Yes" ? new MarkValue(true, 1) : said == "No" ? new MarkValue(true, 0) : new MarkValue(false),
                    MarkValueKind.Integer => int.TryParse(said, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n)
                        ? new MarkValue(true, n) : new MarkValue(false),
                    MarkValueKind.Text => new MarkValue(true, Text: said),
                    _ => inside.ProjectMarks.TryGetValue(m.Guid, out var held) ? held : new MarkValue(false),
                };
        }
        return inside with { ProjectMarks = marks };
    }

    /// <summary>The project marks the pass reads beside the model (model_shows: the lot facts, the occupancy groups and
    /// the egress balcony increase; never a checklist line's own answer, whose tick asks nothing again: 2b review round
    /// 2).</summary>
    public static IReadOnlyList<MarkDefinition> Read { get; } =
        [.. Marks.All.Where(m => m.Categories.Contains(Marks.ProjectInformation) && (m.Kind is MarkValueKind.YesNo or MarkValueKind.Integer or MarkValueKind.Text)
                                 && (m.Feeds.StartsWith("facts.", StringComparison.Ordinal) || m == Marks.OccupancyGroups || m == Marks.EgressBalconyIncrease))];

    /// <summary>The choices the pass's answer is for, in one string (an answer for other choices is asked again).</summary>
    public static string Key(IReadOnlyDictionary<Guid, string>? chosen) =>
        chosen is null ? "" : string.Join("|", Read.Where(m => chosen.ContainsKey(m.Guid)).Select(m => $"{m.Guid}={chosen[m.Guid]}"));
}

/// <summary>When the pass held for a project is no longer of the model as it is (#607 review: Revit changes some things
/// with no DocumentChanged, so no edit is counted: the design option, the phases, which worksets are open, each linked
/// model's status, the bound parameters; and a linked model or CAD file reloaded, or a teammate's changes, are reported
/// by nothing Gordium can rely on). A stair through a floor (GOD-83) and a level below the rooms (GOD-86) are read only
/// by the pass, so a pass kept over such a change would let "None of the others" state none over them.</summary>
public static class PassKept
{
    /// <summary>Whether to read the model again: what is settled differs from when the pass last looked
    /// (<paramref name="settledBefore"/>; null: it never looked, nothing is held), or the form opens on a project whose
    /// changes aren't all reported (<paramref name="openedUnreported"/>: links other models or CAD files, or workshared),
    /// read again on each opening as Check reads such a project whole (CheckRead).</summary>
    public static bool ReadAgain(string? settledBefore, string settledNow, bool openedUnreported) =>
        openedUnreported || settledBefore is not null && !string.Equals(settledBefore, settledNow, StringComparison.Ordinal);
}

/// <summary>The pass as the form holds it: its state, its answer once read, and why it couldn't be read.</summary>
public sealed record ModelPass(ModelPassState State, ModelShown? Shown = null, string? Why = null)
{
    public static readonly ModelPass Started = new(ModelPassState.Reading);

    /// <summary>The pass's readings of none (<see cref="ModelShown.NoneReadings"/>) held as a check's are
    /// (<see cref="Reading.NoneReadings.Hold"/>): with each answer its kind rests on, as the model the pass read held it,
    /// and the model's context then. Offered only through <see cref="Reading.NoneReadings.Current"/>, so the same rules
    /// hold as for a check's (review of #607's merge: the pass reads none of the answers they rest on, These are all the
    /// stairs, No stairs, Toposolid is finished ground, so a choice of them not saved, or a workshared project or one with
    /// links, offers none). Null: none offered.</summary>
    public NoneReadings.Held? Readings { get; init; }

    /// <summary>The pass read: <paramref name="shown"/> for the model <paramref name="readFrom"/> (its own marks, before
    /// the form's choices), its readings held with what they rest on there and the <paramref name="context"/> it was read
    /// in (null where it can't be relied on: never offered).</summary>
    public static ModelPass Answered(ModelShown shown, RevitModel readFrom, string? context)
    {
        ArgumentNullException.ThrowIfNull(shown);
        return new(ModelPassState.Read, shown) { Readings = Reading.NoneReadings.Hold(shown.NoneReadings, readFrom, context) };
    }

    /// <summary>Said beside the building checklist while "None of the others" waits for the pass, or null once read.</summary>
    public string? NoneWaitsWords => State switch
    {
        ModelPassState.Read => null,
        ModelPassState.Reading => "Reading what the model shows… “None of the others” waits for it: answer any line meanwhile.",
        _ => $"Gordium couldn't read what the model shows{(Why is { Length: > 0 } w ? $" ({w})" : "")}: answer each line.",
    };
}
