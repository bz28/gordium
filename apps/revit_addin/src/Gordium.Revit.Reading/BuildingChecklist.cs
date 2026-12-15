namespace Gordium.Revit.Reading;

/// <summary>One line of the building checklist: a project fact asked as "does the building have it?" (<see
/// cref="Field"/>), its title, the answers it shows and the one that says the building has none.</summary>
/// <param name="Field">The fact's field (its mark, what the model holds, any problem).</param>
/// <param name="Title">"Elevators or lifts", "Ramps".</param>
/// <param name="Choices">The answers shown, "has it" first: a where-provided feature's Yes and No; a "has none" tick's
/// Yes and No too, each its mark's opposite (the tick holds Yes for none); the smokeproof enclosures' All, Some, None.</param>
/// <param name="NoneValue">The value written on the mark for "the building has none" (No; Yes on a "has none" tick;
/// None for the smokeproof enclosures).</param>
public sealed record ChecklistItem(SetupField Field, string Title, IReadOnlyList<FieldChoice> Choices, string NoneValue)
{
    /// <summary>How many rules the last check said an answer to it can settle (plan A3), or null when not known.</summary>
    public int? Rules { get; init; }

    /// <summary>What the model shows of it (plan A2): a suggestion with what was found, or "none in the model"; null
    /// where Gordium doesn't read it from the model.</summary>
    public ChecklistHint? Hint { get; init; }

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

    /// <summary>"29 rules" beside a line (plan A3), or null when not counted.</summary>
    public static string? RulesWords(ChecklistItem item) =>
        (item ?? throw new ArgumentNullException(nameof(item))).Rules is { } n ? RuleCounts.RulesWords(n) : null;

    /// <summary>The checklist's lines on this screen: each of its facts the form shows (the last check said it can still
    /// settle a row, or it is stated: <see cref="SetupFacts.Shown"/>), never one folded under the topics turned off, nor
    /// one holding what the check can't read (a step to correct instead), nor one Code that governs asks (a fact that
    /// decides the code: <see cref="GoverningCode.Deciding"/>). The one list the card draws and "None of the others"
    /// states (review round 1: the tick stated a deciding fact the card never showed).</summary>
    public static IReadOnlyList<ChecklistItem> Items(SetupScreen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        var items = new List<ChecklistItem>();
        var hints = screen.Drawn;
        foreach (var (m, title) in Facts)
        {
            if (screen.Fields.FirstOrDefault(f => f.Mark == m) is not { } f || f.OffTopic || f.Problem is not null
                || (screen.Governing?.Deciding.Contains(m) ?? false))
                continue;
            const string building = "building.";
            int? rules = screen.SettleRules is { } counts && m.Feeds.StartsWith(building, StringComparison.Ordinal)
                         && counts.TryGetValue(m.Feeds[building.Length..], out var n) ? n : null;
            if (IsNoneTick(m))
                items.Add(new(f, title!, [new("No", "Yes"), new("Yes", "No")], "Yes") { Rules = rules, Hint = hints.TryGetValue(m.Guid, out var h) ? h : null });
            else if (m == Marks.SmokeproofEnclosures)
                items.Add(new(f, title ?? f.Label, [new("All", "All"), new("Some", "Some"), new("None", "None")], "None") { Rules = rules, Hint = hints.TryGetValue(m.Guid, out var h) ? h : null });
            else
                items.Add(new(f, title ?? f.Label, [new("Yes", "Yes"), new("No", "No")], "No") { Rules = rules, Hint = hints.TryGetValue(m.Guid, out var h) ? h : null });
        }
        // the biggest first (plan A3): the lines the last check counted, most rules settled first, then the others in the
        // card's own order (a stable sort: two of one count keep it): the "has none" ticks and the lines already answered
        // (the checker counts the facts left to answer: review round 1). A line it said settles nothing isn't here at all
        // (setup_facts: moot, not asked); an order only, never an answer
        return [.. items.Select((item, i) => (item, i)).OrderBy(x => x.item.Rules is null ? 1 : 0)
                         .ThenByDescending(x => x.item.Rules ?? 0).ThenBy(x => x.i).Select(x => x.item)];
    }

    /// <summary>The lines left blank (nothing chosen, nothing held): what "None of the others" would state.</summary>
    public static IReadOnlyList<ChecklistItem> Blank(IReadOnlyList<ChecklistItem> items, SetupDraft? draft) =>
        (items ?? throw new ArgumentNullException(nameof(items))).Where(i => i.Blank(draft)).ToList();

    /// <summary>The lines "None of the others" can cover: blank, and none the model draws one on (A2's review round 1:
    /// the card's count, words and notes say these, never the drawn lines left to the architect).</summary>
    public static IReadOnlyList<ChecklistItem> Coverable(IReadOnlyList<ChecklistItem> items, SetupDraft? draft) =>
        Blank(items, draft).Where(i => i.Hint is not { Drawn: true }).ToList();

    /// <summary>The words beside the box for the blank lines the model draws one on, left to the architect, or null.</summary>
    public static string? DrawnLeftWords(IReadOnlyList<ChecklistItem> items, SetupDraft? draft)
    {
        var n = Blank(items, draft).Count(i => i.Hint is { Drawn: true });
        return n == 0 ? null : n == 1 ? "The 1 line the model shows one on is left for you to answer."
            : $"The {n} lines the model shows one on are left for you to answer.";
    }

    /// <summary>What ticking "None of the others" chooses: each blank line's "none" value, and nothing else (a line
    /// answered, in the model or the form, keeps its answer), never a line the model shows one on (plan A2: never "none"
    /// where one is drawn; it stays blank for the architect to answer).</summary>
    public static IReadOnlyList<(MarkDefinition Mark, string Value)> NoneOfTheOthersChoices(IReadOnlyList<ChecklistItem> items, SetupDraft? draft) =>
        Coverable(items, draft).Select(i => (i.Mark, i.NoneValue)).ToList();
}
