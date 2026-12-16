namespace Gordium.Revit.Reading;

/// <summary>One line of the building checklist: a project fact asked as "does the building have it?" (<see
/// cref="Field"/>), its title, the answers it shows and the one that says the building has none.</summary>
/// <param name="Field">The fact's field (its mark, what the model holds, any problem).</param>
/// <param name="Title">"Elevators or lifts", "Ramps".</param>
/// <param name="Choices">The answers shown, "has it" first: a where-provided feature's Yes and No; a "has none" tick's
/// Yes and No too, each its mark's opposite (the tick holds Yes for none); the smokeproof enclosures' All, Some, None.</param>
/// <param name="NoneValue">The value written on the mark for "the building has none" (No; Yes on a "has none" tick;
/// None for the smokeproof enclosures).</param>
/// <param name="Shows">What the model shows of it, said on the line ("The model shows one: Basement Floor (−7'-4 1/2"),
/// 2 rooms"), or null. A line the model shows one of is never stated none by "None of the others" (Revit eval
/// 2026-12-15, U2); the architect may still answer it by hand.</param>
public sealed record ChecklistItem(SetupField Field, string Title, IReadOnlyList<FieldChoice> Choices, string NoneValue, string? Shows = null)
{
    public MarkDefinition Mark => Field.Mark;

    /// <summary>The value the line shows: chosen in the form, else held in the model (null: blank).</summary>
    public string? Shown(SetupDraft? draft) => draft?.Chosen(Mark) ?? Field.CurrentChoice?.Value ?? Field.Current;

    /// <summary>Blank: nothing chosen and nothing held. A blank line is never read as none: its rules need review.</summary>
    public bool Blank(SetupDraft? draft) => Shown(draft) is not { Length: > 0 };
}

/// <summary>
/// The building checklist (plan A1, Ben approved 2026-12-15): the building-wide "does it have X?" facts asked once, as
/// one Setup card, instead of one by one in the results. Each line is the fact's own mark on Project Information, so
/// an answer here is the same statement as one typed in Revit's Properties; "None of the others" is the architect's own
/// statement that the building has none of the lines left blank, and it writes exactly those lines' "none" value, never
/// one already answered and never a fact the card doesn't show. A line left blank stays blank: not stated, never No,
/// and every rule reading it stays needs review (principle 4). Revit-free: the form only draws it.
/// </summary>
public static class BuildingChecklist
{
    /// <summary>The card's heading.</summary>
    public const string Heading = "WHAT'S IN THIS BUILDING";

    /// <summary>The line under the heading.</summary>
    public const string Intro = "Answer what the building has. Revit can't show most of these. A line left blank stays a question in the results.";

    /// <summary>The statement's box.</summary>
    public const string NoneOfTheOthers = "None of the others";

    /// <summary>What the box states, said beside it (and on its hover): never a guess of Gordium's.</summary>
    public static string NoneWords(int blank) =>
        $"Your statement: the building has none of the {(blank == 1 ? "1 line" : $"{blank} lines")} left blank. Save records \"none\" on each; the rules that apply only where a building has one are then set aside, resting on your statement (never a pass).";

    /// <summary>The words once every line is answered and none waits for the box.</summary>
    public const string AllAnswered = "Every line is answered.";

    /// <summary>How many lines are shown before the rest are folded.</summary>
    public const int Shown = 10;

    /// <summary>The checklist's facts, in the card's order: each a building-wide "does it have X?" fact the Building
    /// Code's rules read (design_checker/code_scope.py FACTS of kind yes_no, the where-provided features of
    /// docs/decisions/2026-12-01_where_provided_features.md and their like), and the "has none" ticks of the rules the
    /// twelve-unit test building waits on (ramps, basements). Each with its title where the mark's name isn't one.</summary>
    public static IReadOnlyList<(MarkDefinition Mark, string? Title)> Facts { get; } =
    [
        (Marks.FireRatedGlazing, "Fire-rated glazing"),
        (Marks.ElevatorsOrLifts, null),
        (Marks.SpecialRoomsOrUses, null),
        (Marks.NoRamps, "Ramps"),
        (Marks.SpecialInteriorFinishes, null),
        (Marks.ShaftsOrFloorOpenings, null),
        (Marks.ExitPassageways, null),
        (Marks.SmokeBarriers, null),
        (Marks.HorizontalExits, null),
        (Marks.ExteriorExitStairways, null),
        (Marks.NoBasements, "Basements"),
        (Marks.SmokePartitions, null),
        (Marks.SpecialFireProtectives, null),
        (Marks.AreasOfRefuge, null),
        (Marks.EgressBalconies, null),
        (Marks.SmokeControl, null),
        (Marks.SmokeproofEnclosures, null),
        (Marks.SpecialDoorHardware, null),
        (Marks.AlternativeSystems, null),
        (Marks.AccessoryOccupancies, null),
        (Marks.SharedExitsOrCorridors, null),
        (Marks.ManualFireAlarmSystem, null),
        (Marks.AssemblySpaces, null),
        (Marks.StagesOrPlatforms, null),
        (Marks.ServiceCorridors, null),
        (Marks.AircraftRelatedOccupancy, null),
    ];

    /// <summary>Whether <paramref name="m"/> is one of the checklist's facts (the More facts fold then leaves it out).</summary>
    public static bool Covers(MarkDefinition m) => Facts.Any(f => f.Mark == m);

    /// <summary>A "has none" tick (Yes on the mark: the building has none).</summary>
    private static bool IsNoneTick(MarkDefinition m) => m == Marks.NoRamps || m == Marks.NoBasements;

    /// <summary>The checklist's lines on this screen: each of its facts the form shows (the last check said it can still
    /// settle a row, or it is stated: <see cref="SetupFacts.Shown"/>), never one folded under the topics turned off, nor
    /// one holding what the check can't read (a step to correct instead), nor one Code that governs asks (a fact that
    /// decides the code: <see cref="GoverningCode.Deciding"/>). The one list the card draws and "None of the others"
    /// states (review round 1: the tick stated a deciding fact the card never showed).</summary>
    public static IReadOnlyList<ChecklistItem> Items(SetupScreen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        var items = new List<ChecklistItem>();
        foreach (var (m, title) in Facts)
        {
            if (screen.Fields.FirstOrDefault(f => f.Mark == m) is not { } f || f.OffTopic || f.Problem is not null
                || (screen.Governing?.Deciding.Contains(m) ?? false))
                continue;
            if (IsNoneTick(m))
                items.Add(new(f, title!, [new("No", "Yes"), new("Yes", "No")], "Yes",
                              m == Marks.NoBasements ? screen.BasementShown?.Words : null));
            else if (m == Marks.SmokeproofEnclosures)
                items.Add(new(f, title ?? f.Label, [new("All", "All"), new("Some", "Some"), new("None", "None")], "None"));
            else
                items.Add(new(f, title ?? f.Label, [new("Yes", "Yes"), new("No", "No")], "No"));
        }
        return items;
    }

    /// <summary>The lines on screen: the first <see cref="Shown"/>, and the rest only while their "N more" fold is open
    /// (<paramref name="foldOpen"/>). "None of the others" states only these (Revit eval 2026-12-15: it also answered
    /// lines folded under "N more" the architect never opened; a statement is never made over a line unseen, as review
    /// round 1 refused the tick over a deciding fact the card never showed).</summary>
    public static IReadOnlyList<ChecklistItem> OnScreen(IReadOnlyList<ChecklistItem> items, bool foldOpen)
    {
        ArgumentNullException.ThrowIfNull(items);
        return foldOpen ? items : items.Take(Shown).ToList();
    }

    /// <summary>The words under the box while blank lines are folded away unseen: they stay blank until the fold is
    /// opened (then the box covers them too) or each is answered.</summary>
    public static string FoldedBlankWords(int blank, int more) =>
        $"{(blank == 1 ? "1 line" : $"{blank} lines")} under “{more} more” {(blank == 1 ? "is" : "are")} blank and not covered: open it to answer {(blank == 1 ? "it" : "them")} or to include {(blank == 1 ? "it" : "them")}.";

    /// <summary><see cref="FoldedBlankWords"/> on <paramref name="screen"/>: while no check is held (<see
    /// cref="SetupScreen.CheckHeld"/>: the project closed and opened again, Revit restarted, none yet) every line shows,
    /// even one the last check found no rule here needs and so left off the card (Revit eval of #491: the twelve-unit's
    /// Shared exits or corridors, read only by the Existing Building Code, came back blank after a reopen, said "not
    /// covered" as if the statement had missed it). Then said as blank, with why it shows, never "not covered"; the line
    /// is never hidden nor stated (a later check may need it: the Existing Building Code's rules read it).</summary>
    public static string FoldedWords(SetupScreen screen, int blank, int more) =>
        (screen ?? throw new ArgumentNullException(nameof(screen))).CheckHeld ? FoldedBlankWords(blank, more)
        : $"{(blank == 1 ? "1 line" : $"{blank} lines")} under “{more} more” {(blank == 1 ? "is" : "are")} blank: open it to answer {(blank == 1 ? "it" : "them")} or to include {(blank == 1 ? "it" : "them")}. Until the next check every line shows, even one no rule here needs.";

    /// <summary>The lines left blank (nothing chosen, nothing held): what "None of the others" would state.</summary>
    public static IReadOnlyList<ChecklistItem> Blank(IReadOnlyList<ChecklistItem> items, SetupDraft? draft) =>
        (items ?? throw new ArgumentNullException(nameof(items))).Where(i => i.Blank(draft)).ToList();

    /// <summary>The blank lines "None of the others" may state: every blank line but one the model shows one of
    /// (<see cref="ChecklistItem.Shows"/>).</summary>
    public static IReadOnlyList<ChecklistItem> Coverable(IReadOnlyList<ChecklistItem> items, SetupDraft? draft) =>
        Blank(items, draft).Where(i => i.Shows is null).ToList();

    /// <summary>What ticking "None of the others" chooses: each coverable blank line's "none" value, and nothing else
    /// (a line answered, in the model or the form, keeps its answer; a line the model shows one of stays blank).</summary>
    public static IReadOnlyList<(MarkDefinition Mark, string Value)> NoneOfTheOthersChoices(IReadOnlyList<ChecklistItem> items, SetupDraft? draft) =>
        Coverable(items, draft).Select(i => (i.Mark, i.NoneValue)).ToList();
}

/// <summary>A floor of rooms the last check said may stand below the ground (the worker's <c>basement_shown</c>,
/// model_measurement has_none.below_entrance: more than 4 ft below the doors out): its level's name, its height
/// (feet) and how many rooms stand on it.</summary>
public sealed record BasementShown(string? Level, double Elevation, int Rooms)
{
    /// <summary>"The model shows one: Basement Floor (−7'-4 1/2"), 2 rooms".</summary>
    public string Words =>
        $"The model shows one: {Level ?? "a lower floor"} ({HasNone.SignedFeetInches(Elevation)}), {Rooms} room{(Rooms == 1 ? "" : "s")}. Answer it by hand.";

    /// <summary>The answer's <c>basement_shown</c>, or null: none sent (an older worker, nothing below the way in), or
    /// one not read.</summary>
    public static BasementShown? Read(System.Text.Json.JsonElement result)
    {
        if (result.ValueKind != System.Text.Json.JsonValueKind.Object || !result.TryGetProperty("basement_shown", out var b)
            || b.ValueKind != System.Text.Json.JsonValueKind.Object
            || !b.TryGetProperty("elevation", out var z) || !z.TryGetDouble(out var elevation)
            || !b.TryGetProperty("rooms", out var n) || !n.TryGetInt32(out var rooms))
            return null;
        var level = b.TryGetProperty("level", out var l) && l.ValueKind == System.Text.Json.JsonValueKind.String ? l.GetString() : null;
        return new(level, elevation, rooms);
    }
}
