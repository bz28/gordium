using System.Text.Json.Nodes;

namespace Gordium.Revit.Reading;

/// <summary>One kind the architect can tick "this house has none of" (design note, sections 2 and 4; section 7, step 6).</summary>
/// <param name="Kind">The description's word for it: a list the format has itself (<c>stairs</c>, <c>doors</c>,
/// <c>guards</c>: sent as an empty list), or a kind of the format's <c>has_none</c> (<c>ramp</c>…: sent as a claim).</param>
/// <param name="Mark">Its tick on Project Information.</param>
/// <param name="Words">The plural, as the architect reads it ("ramps").</param>
/// <param name="IsList">True for a list the format has itself; false for a <c>has_none</c> claim.</param>
public sealed record NoneKind(string Kind, MarkDefinition Mark, string Words, bool IsList);

/// <summary>One tick, read: what the architect said, what drawn contradicts it, what could hide one, and what the reader
/// itself found (a proposal, shown only: never sent without the tick).</summary>
/// <param name="Kind">The kind ticked.</param>
/// <param name="Ticked">The tick: true (Yes), false (No) or null (not set: not stated, never No).</param>
/// <param name="Conflicts">What is drawn that the tick says isn't there (a stair in a house ticked "no stairs").</param>
/// <param name="Blockers">What could hide one: while any is there the tick isn't sent.</param>
/// <param name="Found">What the reader looked for and found none of ("no Ramp elements in the model"), or null when the
/// reader can't look for this kind (a basement, a patio cover: the architect's tick alone).</param>
public sealed record NoneTick(NoneKind Kind, bool? Ticked, IReadOnlyList<string> Conflicts, IReadOnlyList<string> Blockers, string? Found)
{
    /// <summary>Sent: ticked Yes, nothing drawn contradicts it, nothing could hide one.</summary>
    public bool Sent => Ticked is true && Conflicts.Count == 0 && Blockers.Count == 0;

    /// <summary>Where the claim comes from, as the format asks: who ticked it, and what the reader found.</summary>
    public string Source =>
        $"ticked by the architect ({Kind.Mark.Name}: Yes, on Project Information)" + (Found is null ? "" : "; " + Found);

    /// <summary>Why the kind isn't sent as none, in the architect's words (empty when it is sent).</summary>
    public IReadOnlyList<string> WhyNot =>
        Sent ? []
        : Ticked is not true ? [$"{Marks.Said(Kind.Mark)} is {(Ticked is false ? "No" : "not set")} on Project Information"]
        : [.. Conflicts.Select(c => $"{Marks.Said(Kind.Mark)} is Yes, but {c}: they disagree, so neither is read as none"),
           .. Blockers.Select(b => $"{Marks.Said(Kind.Mark)} is Yes, but isn't sent while this could hide one: {b}")];
}

/// <summary>
/// What the house has none of (section 7, step 6 of docs/revit/revit_interior_reading_design.md): the architect's
/// ticks on Project Information, one per kind, read into the description only when ticked Yes, nothing of the kind is
/// drawn and nothing could hide one. The rules are the note's section 2: nothing found is never "none" (no tick, no
/// empty list); an unset tick is not stated, never No; a tick that contradicts what is drawn is never sent, and the
/// marking list puts it first. For a list the format has itself the claim is the empty list (<c>stairs: []</c>); for
/// every other kind, an entry of <c>has_none</c> whose source names the tick and what the reader found.
/// </summary>
public static class HasNone
{
    public static readonly NoneKind Stairs = new("stairs", Marks.NoStairs, "stairs", true);
    public static readonly NoneKind Doors = new("doors", Marks.NoDoors, "doors", true);
    public static readonly NoneKind Guards = new("guards", Marks.NoGuards, "guards", true);

    /// <summary>The format's <c>has_none</c> kinds, exactly <c>model_measurement.interior.has_none.KINDS</c> (a test
    /// reads them from Python).</summary>
    public static readonly IReadOnlyList<NoneKind> Claims =
    [
        new("basement", Marks.NoBasements, "basements", false),
        new("habitable_attic", Marks.NoHabitableAttics, "habitable attics", false),
        new("sleeping_loft", Marks.NoSleepingLofts, "sleeping lofts", false),
        new("ramp", Marks.NoRamps, "ramps", false),
        new("alternating_tread_device", Marks.NoAlternatingTreadDevices, "alternating tread devices", false),
        new("ships_ladder", Marks.NoShipLadders, "ship's ladders", false),
        new("patio_cover", Marks.NoPatioCovers, "patio covers", false),
        new("deck_porch_or_cantilever_over_escape_opening", Marks.NoProjectionOverEscapeOpening,
            "decks, porches or cantilevers over an escape opening", false),
    ];

    /// <summary>Every kind, the lists first, in the marks' order.</summary>
    public static readonly IReadOnlyList<NoneKind> All = [Stairs, Doors, Guards, .. Claims];

    public static bool? Tick(RevitModel model, NoneKind kind) =>
        Marks.YesNo(model.ProjectMarks.TryGetValue(kind.Mark.Guid, out var v) ? v : null);

    /// <summary>One tick, read. <paramref name="stairs"/> is what the flights made of the railings beside them (null
    /// when the stairs weren't read): a railing on a stair counts as a handrail only when read so (the guards').
    /// <paramref name="interior"/> is the description being sent (InteriorReader.Read's, its rooms and doors read), so
    /// "no basements" is held against exactly what the checker reads; null: read here.</summary>
    public static NoneTick Read(RevitModel model, NoneKind kind, StairReader.RailingUse? stairs = null, JsonObject? interior = null)
    {
        var tick = Tick(model, kind);
        var conflicts = new List<string>();
        var blockers = new List<string>();
        string? found = null;
        var records = model.Interior;
        if (records is null)
            return new(kind, tick, [], ["the model's inside wasn't read"], null);
        bool InDesign(string? demolished, string? option) => SiteReader.InDesignChecked(model, demolished, option);
        switch (kind.Kind)
        {
            case "stairs":
                if (records.Stairs is null)
                    blockers.Add("the stairs couldn't be read");
                foreach (var s in (records.Stairs ?? []).Where(s => InDesign(s.PhaseDemolished, s.DesignOption)))
                    conflicts.Add($"stair \"{s.Name ?? s.UniqueId}\" is drawn");
                if (MarkReading.AllStairs(model) is false)
                    conflicts.Add($"{Marks.AllStairs.Quoted} is No (a stair not drawn as a Revit stair)");
                blockers.AddRange(StairReader.Blockers(model));
                found = "no Revit stair in the model";
                break;
            case "doors":
                foreach (var d in MarkReading.Doors(model))
                    conflicts.Add($"door {Label(model, d.Id)} is drawn");
                blockers.AddRange(InteriorReader.OpeningsNotRead(model));
                blockers.AddRange(Hidden(model));
                found = "no door in the model";
                break;
            case "guards":
                if (records.Railings is null)
                    blockers.Add("the railings couldn't be read");
                foreach (var r in (records.Railings ?? []).Where(r => InDesign(r.PhaseDemolished, r.DesignOption)))
                    if (!(records.Stairs ?? []).Any(s => StairReader.OnStair(s, r)))
                        conflicts.Add($"railing \"{r.Name ?? r.UniqueId}\" is drawn on no stair (a guard)");
                if (MarkReading.AllGuards(model) is false)
                    conflicts.Add($"{Marks.AllGuards.Quoted} is No (a guard or handrail not drawn as a railing)");
                // a railing on a stair not read as a handrail beside a wall may be a guard along the stair
                blockers.AddRange(GuardReader.Blockers(model, stairs));
                found = "no railing off a stair in the model";
                break;
            case "ramp":
                if (records.Ramps is null)
                    blockers.Add("the ramps couldn't be read");
                foreach (var r in (records.Ramps ?? []).Where(r => InDesign(r.PhaseDemolished, r.DesignOption)))
                    conflicts.Add($"ramp \"{r.Name ?? r.UniqueId}\" is drawn");
                foreach (var link in records.Links.Where(l => l.Loaded && l.Ramps > 0))
                    blockers.Add($"linked model \"{link.Name}\" holds {link.Ramps} ramp(s): a linked model's ramps aren't read");
                // a ramp, a ladder or a device drawn as a generic model, an in-place family or in a link
                blockers.AddRange(Hides(StairReader.Blockers(model), "ramp"));
                found = "no Ramp elements in the model";
                break;
            case "alternating_tread_device" or "ships_ladder":
                blockers.AddRange(Hides(StairReader.Blockers(model), kind.Kind == "ships_ladder" ? "ship's ladder" : "alternating tread device"));
                break;
            case "basement" or "habitable_attic" or "sleeping_loft":
                // a floor of rooms below the way in may stand below the ground (Revit eval 2026-12-15, U2: Europa's
                // Basement Floor; the checker's has_none.below_entrance refuses it too): first, the plainest reason, so
                // the pane leads with it (HasNone.NotUsed; Revit eval of #491: it came last, after a page of rooms)
                if (kind.Kind == "basement" && BelowEntrance(model, interior) is { } low)
                    blockers.Add(low);
                // a space: every room must be read, so the checker can hold the claim against them (a room within
                // another's height refuses "no sleeping lofts"; a floor below the ground, "no basements")
                blockers.AddRange(InteriorReader.RoomsNotRead(model));      // its closed worksets and links too
                // a Room on the plan whose floor isn't read (not enclosed, redundant) may be the basement, attic or loft
                blockers.AddRange(MarkReading.RoomBlockers(model).Select(e =>
                    $"Room \"{e.Name ?? e.UniqueId}\": " + InteriorReader.NotOnPlanWhy(e.Placement)));
                // and an unplaced Room (nowhere on the plan) may be one too: the claim waits, as before (round 1)
                blockers.AddRange(MarkReading.UnplacedRooms(model).Select(e =>
                    $"Room \"{e.Name ?? e.UniqueId}\" isn't placed (in a schedule only): it may be the space claimed none of"));
                // an enclosed area with no Room may be the basement, attic or loft (the checker refuses the claim too)
                blockers.AddRange(InteriorReader.AreaBlockers(model));
                blockers.AddRange(Hidden(model, worksetsAndLinks: false));
                break;
            default:                                        // a patio cover; a deck, porch or cantilever over an opening
                blockers.AddRange(Hidden(model));
                break;
        }
        return new(kind, tick, conflicts.Distinct().ToList(), blockers.Distinct().ToList(), found);
    }

    /// <summary>How far below the way in a floor of rooms may stand before it may be below the ground (Gordium's
    /// reading, the checker's has_none.BELOW_ENTRANCE_FT: about half a story).</summary>
    public const double BelowEntranceFeet = 4.0;

    /// <summary>A length in feet, signed: −7'-4 1/2".</summary>
    public static string SignedFeetInches(double feet) => (feet < 0 ? "−" : "") + EdgeWords.FeetInches(Math.Abs(feet));

    /// <summary>The lowest floor of rooms where it may stand below the ground, in words, or null: more than
    /// <see cref="BelowEntranceFeet"/> below the lowest bottom of a door to the outside (the way in at the ground: a door
    /// out upstairs, to a balcony, a deck or an exterior stair, stands above the ground; a walk-out, a floor with its own
    /// door out, is left to the ground given), or, with rooms on floors that far apart and no such door read, the lowest
    /// of them. The add-in's own copy of the checker's has_none.below_entrance, over what the description sends (review
    /// of #487, F2): its rooms (the phase and design option checked's), and its doors to the outside (<c>sides</c> holding
    /// <see cref="RouteReader.Outside"/>, as RouteReader resolves them, or an exterior door at discharge), each at its
    /// level's elevation (and Sill Height, a door's; a room's Base Offset), so the add-in and the checker refuse the same
    /// claims: "no basements" isn't sent beside it (refuse-only: it never says there is a basement). A door with a Room
    /// on one side only isn't a door out on that alone (a closet, an attic or a stair hall with no Room). Null when the
    /// inside wasn't read. <paramref name="interior"/>: the description being sent; null: read here.</summary>
    public static string? BelowEntrance(RevitModel model, JsonObject? interior = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (model.Interior is not { } records)
            return null;
        interior ??= InteriorReader.Read(model).Interior;
        static IEnumerable<JsonObject> Parts(JsonObject d, string key) =>
            d[key] is JsonArray a ? a.OfType<JsonObject>() : [];
        static string? Text(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var t) ? t : null;
        var sent = Parts(interior, "rooms").Select(r => Text(r["id"])).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var floors = records.Rooms.Where(r => sent.Contains(r.UniqueId) && r.LevelElevation is not null)
                            .Select(r => (Room: r, Z: r.LevelElevation!.Value + (r.BaseOffset ?? 0))).ToList();
        if (floors.Count == 0)
            return null;
        var low = floors.Min(f => f.Z);
        if (floors.Max(f => f.Z) - low <= BelowEntranceFeet)
            return null;                                   // every room on one floor (a step within it at most)
        var first = floors.First(f => f.Z - low <= BelowEntranceFeet / 8).Room;
        var name = model.Marked.FirstOrDefault(e => e.UniqueId == first.UniqueId) is { } e ? $"\"{MarkingList.Label(e)}\"" : first.UniqueId;
        var where = first.Level is { } level ? $"level \"{level}\"" : "its level";
        var doorsOut = Parts(interior, "doors")
            .Where(d => (d["sides"] is JsonArray sides && sides.Any(x => Text(x) == RouteReader.Outside))
                        || Text(d["exit_kind"]) == "exterior_at_discharge")
            .Select(d => Text(d["id"])).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var outs = records.Openings.Where(o => doorsOut.Contains(o.UniqueId) && o.LevelElevation is not null)
                          .Select(o => o.LevelElevation!.Value + (o.SillHeight ?? 0)).ToList();
        if (outs.Count == 0)
            return $"room {name} on {where} is more than 4 ft below other rooms' floors, and no door to the outside shows which floor is at the ground: it may be a basement";
        var way = outs.Min();                              // the lowest door out: the way in at the ground
        return low < way - BelowEntranceFeet
            ? $"room {name} on {where} is {EdgeWords.FeetInches(way - low)} below a door to the outside: it may be a basement"
            : null;
    }

    /// <summary>The worker's <c>has_none_not_used</c>: {kind: why} for each claim the measuring refused; empty when
    /// none is sent or it can't be read.</summary>
    public static IReadOnlyDictionary<string, string> ReadNotUsed(System.Text.Json.JsonElement result)
    {
        var out_ = new Dictionary<string, string>(StringComparer.Ordinal);
        if (result.ValueKind != System.Text.Json.JsonValueKind.Object || !result.TryGetProperty("has_none_not_used", out var map)
            || map.ValueKind != System.Text.Json.JsonValueKind.Object)
            return out_;
        foreach (var p in map.EnumerateObject())
            if (p.Value.ValueKind == System.Text.Json.JsonValueKind.String && p.Value.GetString() is { Length: > 0 } why)
                out_[p.Name] = why;
        return out_;
    }

    /// <summary>Why each ticked "has none" field isn't used, by its mark: the add-in's own reasons (a tick not sent:
    /// from <paramref name="ticks"/>) and the check's (<paramref name="refused"/>, by kind), and each checklist line the
    /// model's drawing overrules (<paramref name="shown"/>: ChecklistFromModel.Shown, sent as features_drawn: a No
    /// stated over it isn't used). The pane says it beside the tick (PaneWords.FactsChanged: "stated, but not used:
    /// ..."), never as used. The add-in's reasons are said by the plainest alone, then how many more (Revit eval of
    /// #491: Europa's "no basements" listed a page of rooms and areas not read before the floor of rooms below the door
    /// out): what is drawn against the tick first, then what may be one (the floor below the way in, first among its
    /// blockers), then what could hide one.</summary>
    public static IReadOnlyDictionary<Guid, string> NotUsed(IEnumerable<NoneTick>? ticks, IReadOnlyDictionary<string, string>? refused,
                                                            IReadOnlyDictionary<Guid, string>? shown = null)
    {
        var out_ = new Dictionary<Guid, string>();
        foreach (var t in ticks ?? [])
            if (HeldWhy(t) is { } why)
                out_[t.Kind.Mark.Guid] = why;
        foreach (var (kind, why) in refused ?? new Dictionary<string, string>())
            if (All.FirstOrDefault(k => k.Kind == kind) is { } k)
                out_.TryAdd(k.Mark.Guid, why);
        foreach (var (mark, why) in shown ?? new Dictionary<Guid, string>())
            out_.TryAdd(mark, why);
        return out_;
    }

    /// <summary>The stair reader's blockers (<see cref="StairReader.Blockers"/>) said of what the tick is about
    /// (<paramref name="what"/>: "ramp", "ship's ladder", "alternating tread device"): what may be drawn as a stair may
    /// as well be one of these, so it holds that tick back too, in its words, never the stairs' (Revit eval of #695).
    /// Every line ends saying what Gordium can't tell ("…so Gordium can't tell there's no ramp"), but one already
    /// saying where one could be ("…a ramp could be in it (open it)").</summary>
    public static IEnumerable<string> Hides(IEnumerable<string> stairBlockers, string what)
    {
        var one = $"{("aeiou".Contains(what[0], StringComparison.Ordinal) ? "an" : "a")} {what}";
        var cantTell = $"Gordium can't tell there's no {what}";
        foreach (var b in stairBlockers)
        {
            var s = b.Replace(StairReader.StairOrRailing, $"a stair, {what} or railing", StringComparison.Ordinal)
                     .Replace(StairReader.StairCouldBe, $"{one} could be", StringComparison.Ordinal);
            if (s.Contains(StairReader.EveryStairUnknown, StringComparison.Ordinal))
                s = s.Replace(StairReader.EveryStairUnknown, cantTell, StringComparison.Ordinal);
            else if (!s.Contains($"{one} could be", StringComparison.Ordinal))
                s += $", so {cantTell}";
            yield return s;
        }
    }

    /// <summary>Why a tick set Yes isn't sent, the plainest reason alone, then how many more (what is drawn against it
    /// first, then what could hide one); null when it is sent, or isn't Yes.</summary>
    public static string? HeldWhy(NoneTick t)
    {
        ArgumentNullException.ThrowIfNull(t);
        if (t.Ticked is not true || t.Sent || t.Conflicts.Concat(t.Blockers).ToList() is not { Count: > 0 } reasons)
            return null;
        return reasons[0] + (reasons.Count == 1 ? "" : $"; and {reasons.Count - 1} more reason{(reasons.Count == 2 ? "" : "s")}");
    }

    /// <summary>The description's <c>has_none_held</c> (GOD-223): each claim ticked Yes but not sent, its kind and
    /// why (<see cref="HeldWhy"/>), so the checker's rows of that kind say the statement isn't used and why. Words
    /// only, never a claim; null when none is held. The lists (stairs, doors, guards) say theirs in their own words
    /// (StairsNotRead and its like), so they aren't here.</summary>
    public static JsonArray? Held(IEnumerable<NoneTick> ticks) =>
        ticks.Where(t => !t.Kind.IsList).Select(t => (t, why: HeldWhy(t))).Where(x => x.why is not null)
             .Select(x => (JsonNode)new JsonObject { ["kind"] = x.t.Kind.Kind, ["why"] = x.why }).ToArray()
            is { Length: > 0 } held ? new JsonArray(held) : null;

    /// <summary>Every tick, read (the lists, then the claims).</summary>
    public static IReadOnlyList<NoneTick> ReadAll(RevitModel model, StairReader.RailingUse? stairs = null) =>
        All.Select(k => Read(model, k, stairs)).ToList();

    /// <summary>The <c>has_none</c> entries to send (the claims ticked and sent), or null when there are none.</summary>
    public static JsonArray? Entries(IEnumerable<NoneTick> ticks) =>
        ticks.Where(t => !t.Kind.IsList && t.Sent).Select(t => (JsonNode)new JsonObject
        {
            ["kind"] = t.Kind.Kind, ["source"] = t.Source,
        }).ToArray() is { Length: > 0 } entries ? new JsonArray(entries) : null;

    /// <summary>The tick's record for the evidence (what was ticked, sent, contradicted or in the way).</summary>
    public static JsonObject Evidence(NoneTick t) => new()
    {
        ["ticked"] = t.Ticked,
        ["sent"] = t.Sent,
        ["found"] = t.Found,
        ["conflicts"] = new JsonArray(t.Conflicts.Select(c => (JsonNode?)c).ToArray()),
        ["blockers"] = new JsonArray(t.Blockers.Select(b => (JsonNode?)b).ToArray()),
    };

    /// <summary>What could hide anything: a closed workset, an unloaded link, a link's own links (unless
    /// <paramref name="worksetsAndLinks"/> is false: the caller lists them itself), a coordination model.</summary>
    private static IEnumerable<string> Hidden(RevitModel model, bool worksetsAndLinks = true)
    {
        foreach (var w in model.UserWorksets.Where(w => worksetsAndLinks && !w.IsOpen))
            yield return $"Workset \"{w.Name}\" is closed: one could be in it (open it)";
        foreach (var link in worksetsAndLinks ? model.Interior?.Links ?? [] : [])
        {
            if (!link.Loaded)
                yield return $"Linked model \"{link.Name}\" isn't loaded: one could be in it";
            else if (link.HasLinks)
                yield return $"Linked model \"{link.Name}\" holds links of its own, which aren't read: one could be in one";
        }
        if (model.Interior is { CoordinationModels: > 0 } r)
            yield return $"{r.CoordinationModels} coordination model(s) linked: what is in one isn't read";
    }

    private static string Label(RevitModel model, string id) =>
        model.Marked.FirstOrDefault(e => e.UniqueId == id) is { } e ? $"\"{MarkingList.Label(e)}\"" : id;
}
