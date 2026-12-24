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
    /// <summary>How many rules the last check said an answer to it alone can settle (plan A3; the other blank lines
    /// left blank), or null when not known or when its answer can move the whole check (<see cref="Whole"/>).</summary>
    public int? Rules { get; init; }

    /// <summary>What the model shows of it (plan A2): a suggestion with what was found, or "none found: …" with where it looked; null
    /// where Gordium doesn't read it from the model.</summary>
    public ChecklistHint? Hint { get; init; }

    /// <summary>How many more rules it settles only beside other answers (0: none), and the first of the facts they wait
    /// on, by its title (null: none the card can name), and whether there are others (eval 2026-12-15, C6).</summary>
    public int MoreRules { get; init; }

    /// <inheritdoc cref="MoreRules"/>
    public string? MoreWith { get; init; }

    /// <inheritdoc cref="MoreRules"/>
    public bool MoreWithOthers { get; init; }

    /// <summary>Its answer can move the governing code, an occupant load or the routes, so any rule may move: said in
    /// words, never as a number (the eval saw Assembly spaces said 907 rules where answering every line moved 200).</summary>
    public bool Whole { get; init; }

    /// <summary>Another fact on step 4 whose answer alone settles exactly the rules this one's does, by its name on the
    /// screen (null: none), and whether more do (T10: two lines each saying 62 were one set of 62).</summary>
    public string? SameAs { get; init; }

    /// <inheritdoc cref="SameAs"/>
    public bool SameAsOthers { get; init; }

    /// <summary>The last check took the model's reading of it (<see cref="SetupScreen.ModelSettled"/>: a blank line the
    /// model draws one on is read Yes, so no answer settles a row): shown with what the model shows and that Gordium
    /// uses it, no count, never an open line (review of #491: Snowdon's Shafts dropped off the card after a check).</summary>
    public bool ModelUsed { get; init; }

    /// <summary>Gordium uses the model's reading of it now: <see cref="ModelUsed"/> and still blank (an answer chosen or
    /// held is the architect's own, and that is what is read).</summary>
    public bool UsesModel(SetupDraft? draft) => ModelUsed && Blank(draft);

    /// <summary>"None of the others" waits for the pass reading what the model shows (GOD-124: <see cref="ModelPass"/>),
    /// so it covers no line meanwhile; the line is answered by hand.</summary>
    public bool Waits { get; init; }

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

    /// <summary>The line under the heading: true in every state (review of #487, round 3: "stays a question in the
    /// results" was false for a line no rule reads, shown while no check is kept); a blank fact is never stated.</summary>
    public const string Intro = "Answer what the building has. Revit can't show most of these. A line left blank is never taken as a No.";

    /// <summary>The statement's box.</summary>
    public const string NoneOfTheOthers = "None of the others";

    /// <summary>What the box states, said beside it (and on its hover): never a guess of Gordium's.</summary>
    public static string NoneWords(int blank) =>
        $"Your statement: the building has none of the {(blank == 1 ? "1 line" : $"{blank} lines")} left blank. Save records \"none\" on each; the rules that apply only where a building has one are then set aside, resting on your statement (never a pass).";

    /// <summary>The words once every line is answered and none waits for the box.</summary>
    public const string AllAnswered = "Every line is answered.";

    /// <summary>The words once nothing is left blank but lines Gordium takes from the model (<see cref="ChecklistItem.UsesModel"/>).</summary>
    public const string AllAnsweredOrFromModel = "Every line is answered or taken from the model.";

    /// <summary>The words under the card once no line waits on the architect, or null while one does: <see
    /// cref="AllAnswered"/> when no line is blank, <see cref="AllAnsweredOrFromModel"/> when the only blank lines are
    /// those taken from the model (review of #491: "Every line is answered." showed over a blank Shafts line).</summary>
    public static string? AllAnsweredWords(IReadOnlyList<ChecklistItem> items, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (Blank(items, draft).Count > 0)
            return null;
        return items.Any(i => i.Blank(draft)) ? AllAnsweredOrFromModel : AllAnswered;
    }

    /// <summary>A line's name as a screen reader says it: its title, with ", blank" while nothing is chosen or held, or
    /// ", taken from the model" on a blank line Gordium takes from the model (review of #491).</summary>
    public static string RowName(ChecklistItem item, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Title + (item.UsesModel(draft) ? TakenFromModel : item.Blank(draft) ? ", blank" : "");
    }

    /// <summary><see cref="RowName"/>'s ending on a line taken from the model.</summary>
    public const string TakenFromModel = ", taken from the model";

    /// <summary>How many lines are shown before the rest are folded.</summary>
    public const int Shown = 10;

    /// <summary>The checklist's facts, in the card's order: each a building-wide "does it have X?" fact the Building
    /// Code's rules read (design_checker/code_scope.py FACTS of kind yes_no, the where-provided features of
    /// docs/decisions/2026-12-01_where_provided_features.md and their like), and the "has none" ticks of the rules the
    /// twelve-unit test building waits on (ramps, alternating tread devices, ship's ladders, basements: GOD-97). Each with its title where the mark's name isn't one.</summary>
    public static IReadOnlyList<(MarkDefinition Mark, string? Title)> Facts { get; } =
    [
        (Marks.FireRatedGlazing, "Fire-rated glazing"),
        (Marks.ElevatorsOrLifts, null),
        (Marks.SpecialRoomsOrUses, null),
        (Marks.NoRamps, "Ramps"),
        (Marks.NoAlternatingTreadDevices, "Alternating tread devices"),
        (Marks.NoShipLadders, "Ship's ladders"),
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
    private static bool IsNoneTick(MarkDefinition m) =>
        m == Marks.NoRamps || m == Marks.NoBasements || m == Marks.NoAlternatingTreadDevices || m == Marks.NoShipLadders;

    /// <summary>What a line's answer can settle, in one phrase (plan A3; the card says it in two parts,
    /// <see cref="RulesBeside"/> and <see cref="RulesUnder"/>), or null when not counted: "29 rules"; "9 rules;
    /// 13 more with Shafts or floor openings" where some settle only beside another answer; "13 rules with Elevators or
    /// lifts" where all do; "can change results across the check" where it moves the code, an occupant load or the
    /// routes. Words only: an order, never a verdict.</summary>
    public static string? RulesWords(ChecklistItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Whole)
            return WholeWords;
        if (item.Rules is not { } n)
            return null;
        var with = item.MoreWith is null ? "other answers" : item.MoreWithOthers ? $"{item.MoreWith} and other answers" : item.MoreWith;
        var alone = n > 0 && item.SameAs is { } same ? SameWords(n, same, item.SameAsOthers) : RuleCounts.RulesWords(n);
        return item.MoreRules == 0 ? alone
             : n == 0 ? $"{RuleCounts.RulesWords(item.MoreRules)} with {with}"
             : $"{alone}; {item.MoreRules} more with {with}";
    }

    /// <summary>"the same 62 rules as Special height and area provisions" (T10): a count another line also says, said as
    /// the same rules, so two lines never read as adding up ("62" twice is one set of 62).</summary>
    public static string SameWords(int rules, string sameAs, bool others) =>
        $"the same {RuleCounts.RulesWords(rules)} as {sameAs}{(others ? " and others" : "")}";

    /// <summary>A fact's name as step 4 says it: its checklist line's title, else its question or label on the form; null
    /// when the form has no field for it.</summary>
    public static string? StepTitle(SetupScreen screen, string fact)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(fact);
        static string? Key(MarkDefinition m) => m.Feeds.StartsWith("building.", StringComparison.Ordinal) ? m.Feeds["building.".Length..] : null;
        // only a fact step 4 asks with a count beside it (review round 1, a line pointing at a fact not on this step):
        // never a step's own fact or one drawn as a step to correct (a problem, an emptied box), one asked with the code
        // or under the code books (exactly CodeBookRows.AskedUnderBooks: a fact deciding the code that step 4 asks, an
        // apartment's Care facility, is named like any other: review round of #611's fix), nor one folded under the topics turned off (that fold draws no counts, so nothing
        // there can read as adding up)
        var underBooks = CodeBookRows.AskedUnderBooks(screen, null);
        bool OnStepFour(SetupField f) => !f.OffTopic && f.Problem is null && !SetupFacts.Required.Contains(f.Mark)
                                         && !underBooks.Contains(f.Mark)
                                         && !screen.Steps.Any(t => t.Field?.Mark == f.Mark);
        if (Facts.FirstOrDefault(x => Key(x.Mark) == fact) is { Mark: not null } line
            && screen.Fields.FirstOrDefault(f => f.Mark == line.Mark) is { } lf && OnStepFour(lf))
            return line.Title ?? lf.Label;
        return screen.Fields.FirstOrDefault(f => Key(f.Mark) == fact) is { } field && OnStepFour(field)
            ? SetupSteps.Question(field) ?? field.Label : null;
    }

    /// <summary>The short part of <see cref="RulesWords"/> said beside the line's answers ("9 rules"); the rest is said
    /// under its title (<see cref="RulesUnder"/>): beside the answers, a long count ("9 rules; 13 more with Shafts or
    /// floor openings") took the row's width and left the title a letter wide (the twelve-unit's Elevators line, render
    /// 03f). Only a count the line settles alone, so the column reads biggest first: null where nothing is
    /// counted, where it settles rules only beside another answer, or where it moves the whole check (each said under the
    /// title only).</summary>
    public static string? RulesBeside(ChecklistItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Whole || item.Rules is not { } n || n == 0 && item.MoreRules > 0)
            return null;
        return RuleCounts.RulesWords(n);
    }

    /// <summary>The rest of <see cref="RulesWords"/>, said under the line's title: the rules it settles only beside another
    /// answer ("13 more rules with Shafts or floor openings"; "13 rules with Elevators or lifts" where every one does), or
    /// <see cref="WholeWords"/>. Null where <see cref="RulesBeside"/> says it all.</summary>
    public static string? RulesUnder(ChecklistItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Whole)
            return WholeWords;
        if (item.Rules is not { } n || item.MoreRules == 0)
            return null;
        var with = item.MoreWith is null ? "other answers" : item.MoreWithOthers ? $"{item.MoreWith} and other answers" : item.MoreWith;
        return n == 0 ? $"{RuleCounts.RulesWords(item.MoreRules)} with {with}" : $"{item.MoreRules} more {(item.MoreRules == 1 ? "rule" : "rules")} with {with}";
    }

    /// <summary>The words under the heading while no counts are held (eval 2026-12-15, U7): before the first check, after
    /// Revit restarts (the counts are kept for the session only), or with the use or a core fact changed since: the lines
    /// are then in the card's own order, said so, never an order that looks ranked. Null while counts are held, while a
    /// Residential Code check is held (<see cref="SetupScreen.ResidentialHeld"/>: it counts no line, so the next check
    /// wouldn't either: Revit eval of #491, a house's Ramps and Basements said counts would show), or there is no line.
    /// A Building Code check held that gave none (one waiting for rooms) still says it: the next may give them.</summary>
    public static string? CountsLaterWords(SetupScreen screen, IReadOnlyList<ChecklistItem> items) =>
        (screen ?? throw new ArgumentNullException(nameof(screen))).SettleRules is null && !screen.ResidentialHeld
        && (items ?? throw new ArgumentNullException(nameof(items))).Count > 0 ? CountsLater : null;

    /// <summary><see cref="CountsLaterWords"/>'s words.</summary>
    public const string CountsLater = "How many rules each line settles, and the biggest first, show after the next check.";

    /// <summary>The words beside a line whose answer can move the whole check (<see cref="ChecklistItem.Whole"/>).</summary>
    public const string WholeWords = "can change results across the check";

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
        const string building = "building.";
        string? Key(MarkDefinition m) => m.Feeds.StartsWith(building, StringComparison.Ordinal) ? m.Feeds[building.Length..] : null;
        // a fact's name as the card says it: its line's title, else its field's label (null: one the form doesn't show)
        string? TitleOf(string fact) =>
            Facts.Where(x => Key(x.Mark) == fact).Select(x => x.Title).FirstOrDefault()
            ?? screen.Fields.FirstOrDefault(f => Key(f.Mark) == fact)?.Label;
        foreach (var (m, title) in Facts)
        {
            if (screen.Fields.FirstOrDefault(f => f.Mark == m) is not { } f || f.OffTopic || f.Problem is not null
                || (screen.Governing?.Deciding.Contains(m) ?? false))
                continue;
            ChecklistItem Counted(ChecklistItem item)
            {
                // what the model shows of it (plan A2)
                // and what the last check read it to show none of (GOD-97): a reading, the architect's to confirm
                item = item with { Hint = ChecklistFromModel.WithReading(m, hints.TryGetValue(m.Guid, out var h) ? h : null,
                                                                         screen.NoneReadings, item.NoneValue) };
                // taken from the model by the last check: no count, nothing to answer (review of #491)
                if (Key(m) is { } used && screen.ModelSettled.Contains(used))
                    return item with { ModelUsed = item.Hint is { Drawn: true } };
                if (screen.SettleRules is not { } counts || Key(m) is not { } fact)
                    return item;
                if (counts.Whole.Contains(fact))
                    return item with { Whole = true };
                if (!counts.Alone.TryGetValue(fact, out var n))
                    return item;
                var more = counts.With.TryGetValue(fact, out var w) ? w : null;
                var same = n > 0 ? counts.SameAs(fact, f => StepTitle(screen, f)) : null;
                return item with
                {
                    Rules = n, MoreRules = more?.Rules ?? 0,
                    MoreWith = more?.With.Count > 0 ? TitleOf(more.With[0]) : null, MoreWithOthers = more?.With.Count > 1,
                    SameAs = same?.Title, SameAsOthers = same?.Others ?? false,
                };
            }
            // what the pass read the model (or the lot facts) to show of it (GOD-124): said on the line, never covered by
            // "None of the others"; while the pass hasn't answered, no line is covered (Waits)
            var shows = m == Marks.NoBasements ? (screen.Pass?.Shown?.Basement ?? screen.BasementShown)?.Words : null;
            shows ??= (m == Marks.NoRamps ? RampsShown : Key(m)) is { } k && screen.Pass?.Shown?.Features.TryGetValue(k, out var seen) == true
                ? ShownWords(seen!) : null;
            var waits = screen.Pass is { State: not ModelPassState.Read };
            if (IsNoneTick(m))
                items.Add(Counted(new(f, title!, [new("No", "Yes"), new("Yes", "No")], "Yes", shows) { Waits = waits }));
            else if (m == Marks.SmokeproofEnclosures)
                items.Add(Counted(new(f, title ?? f.Label, [new("All", "All"), new("Some", "Some"), new("None", "None")], "None", shows) { Waits = waits }));
            else
                items.Add(Counted(new(f, title ?? f.Label, [new("Yes", "Yes"), new("No", "No")], "No", shows) { Waits = waits }));
        }
        // the biggest first (plan A3), by what a line's answer settles on its own (eval 2026-12-15, C6): the lines whose
        // answer alone settles rules, the most first; then those that settle rules only beside other answers (shown,
        // never hidden as moot), the most first; then those that can move the whole check (no number to rank them by);
        // then the others in the card's own order (a stable sort: two of one count keep it): the "has none" ticks and
        // the lines already answered (the checker counts the facts left to answer: review round 1). A line it said
        // settles nothing isn't here at all (setup_facts: moot, not asked), but one it took from the model (ModelSettled:
        // drawn, so read Yes), said with nothing to answer; an order only, never an answer
        // first of all the lines carrying a reading of none (GOD-97), right under the "Use what the model shows" that
        // takes them: never folded under "N more", where nothing said a reading waits (Revit eval of #572: the
        // twelve-unit's four sat under "17 more", the button far above, and with the fold closed it didn't offer them)
        static int Group(ChecklistItem i) => i.Rules is > 0 ? 0 : i.Rules is not null ? 1 : i.Whole ? 2 : 3;
        return [.. items.Select((item, i) => (item, i)).OrderBy(x => x.item.Hint is { ReadNone: true } ? 0 : 1)
                         .ThenBy(x => Group(x.item))
                         .ThenByDescending(x => x.item.Rules ?? 0).ThenByDescending(x => x.item.MoreRules)
                         .ThenBy(x => x.i).Select(x => x.item)];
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
    /// opened (then the box covers them too) or each is answered. One wording in every state, never saying why a line shows or is left out (Revit eval of #491: closed and opened
    /// again, no check is held, so the twelve-unit's Shared exits or corridors, left off the card by the check before,
    /// came back blank under the fold; reviews of #487: words keyed to whether a check is held were each false in some
    /// state: a stale answer, a code-choice fact changed since; round 3: "left blank, a question in the results" was false
    /// for a line no rule reads, shown while no check is kept).</summary>
    public static string FoldedBlankWords(int blank, int more) =>
        blank == 1
            ? $"1 line under “{more} more” is blank and not covered: open “{more} more” to answer it or to include it."
            : $"{blank} lines under “{more} more” are blank and not covered: open “{more} more” to answer them or to include them.";

    /// <summary>The lines left blank (nothing chosen, nothing held): what "None of the others" would state. Never one
    /// Gordium takes the model's reading of (<see cref="ChecklistItem.UsesModel"/>): nothing waits on it (review of
    /// #491); "Use what the model shows" still writes it in (<see cref="ChecklistFromModel.Suggested"/>).</summary>
    public static IReadOnlyList<ChecklistItem> Blank(IReadOnlyList<ChecklistItem> items, SetupDraft? draft) =>
        (items ?? throw new ArgumentNullException(nameof(items))).Where(i => i.Blank(draft) && !i.UsesModel(draft)).ToList();

    /// <summary>Every mark the pass (or the last check's floor below the ground) shows one of, or the add-in's own read
    /// leaves to the architect (<see cref="ChecklistHint.LeftToYou"/>), whether or not its line is on the card now
    /// (folded off-topic, holding a problem, deciding the code: 2b review round 4): what a "None of the others"
    /// statement is never saved over.</summary>
    public static IReadOnlySet<Guid> ShownMarks(SetupScreen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        var shown = new HashSet<Guid>();
        if (screen.Pass?.Shown?.Basement is not null || screen.BasementShown is not null)
            shown.Add(Marks.NoBasements.Guid);
        if (screen.Pass?.Shown is { } read)
        {
            foreach (var m in Marks.All)
                if (m.Feeds.StartsWith("building.", StringComparison.Ordinal) && read.Features.ContainsKey(m.Feeds["building.".Length..]))
                    shown.Add(m.Guid);
            if (read.Features.ContainsKey(RampsShown))
                shown.Add(Marks.NoRamps.Guid);         // the worker's ramp reading, on the "no ramps" tick
        }
        // and every line the add-in's own read leaves to the architect: one it draws (an elevator, a ramp, a shaft drawn:
        // focused review) or one it can't be sure of (a linked model unloaded: "none found in what Gordium could read"),
        // as Coverable refuses them (#607 review: a "None of the others" ticked before was still saved No over an unsure
        // line, and features_drawn sends only what was drawn, so the checker never learned of the gap)
        foreach (var (guid, hint) in screen.Drawn)
            if (hint.LeftToYou)
                shown.Add(guid);
        return shown;
    }

    /// <summary>The worker's key for a ramp the model draws (design_checker code_scope.RAMPS): the "no ramps" tick's.</summary>
    public const string RampsShown = "building_has_ramps";

    /// <summary>How a line says what the pass read (GOD-124): "The model shows one: …" or "The model may show one: …",
    /// then that the architect answers it.</summary>
    public static string ShownWords(ShownFeature f) =>
        $"{(f.Sure ? "The model shows one" : "The model may show one")}: {f.Words}. Answer it.";

    /// <summary>The lines "None of the others" can cover: blank, and none the model draws one on or its read can't be sure
    /// of (A2's review round 1: the card's count, words and notes say these, never the lines left to the architect;
    /// eval 2026-12-15, S1: never a false "none" where a link or a floor's outline wasn't read), nor one the last check
    /// said the model shows one of (<see cref="ChecklistItem.Shows"/>: Basements on a floor below the way in, U2).</summary>
    public static IReadOnlyList<ChecklistItem> Coverable(IReadOnlyList<ChecklistItem> items, SetupDraft? draft) =>
        Blank(items, draft).Where(i => i.Shows is null && i.Hint is not { LeftToYou: true } && !i.Waits).ToList();

    /// <summary>The words beside the box for the blank lines left to the architect, or null: those the model draws one
    /// on, and those its read can't be sure of (eval 2026-12-15, S1 and S2: a link not loaded, an opening a stair stands
    /// in).</summary>
    public static string? DrawnLeftWords(IReadOnlyList<ChecklistItem> items, SetupDraft? draft)
    {
        var left = Blank(items, draft).Where(i => i.Hint is { LeftToYou: true }).ToList();
        var what = left.All(i => i.Hint!.Drawn) ? "the model shows one on" : "the model shows one on, or can't be sure of,";
        return left.Count == 0 ? null : left.Count == 1 ? $"The 1 line {what} is left for you to answer."
            : $"The {left.Count} lines {what} are left for you to answer.";
    }

    /// <summary>The lines "None of the others" covers, named before it is ticked (GOD-87: only a count was said): while
    /// it is stated, the lines it still answers; else those it would cover now (<see cref="Coverable"/> of the lines on
    /// screen, <see cref="OnScreen"/>). Which lines it covers is never decided here: <see cref="Coverable"/> stays the
    /// rule, this only names them.</summary>
    public static IReadOnlyList<ChecklistItem> NoneCovers(IReadOnlyList<ChecklistItem> items, SetupDraft draft, bool foldOpen)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(draft);
        return draft.NoneOfTheOthersCount > 0 ? items.Where(i => draft.NoneOfTheOthersStates(i.Mark)).ToList()
                                              : Coverable(OnScreen(items, foldOpen), draft);
    }

    /// <summary>How many lines <see cref="CoversWords"/> names before "and N more".</summary>
    public const int CoversNamed = 5;

    /// <summary>"Covers: Elevators or lifts, Ramps and Smoke barriers", the first few named and the rest counted
    /// ("Covers: A, B, C, D, E and 9 more"; every one named on its hover, <see cref="CoversAll"/>); null when it covers
    /// none.</summary>
    public static string? CoversWords(IReadOnlyList<ChecklistItem> covered)
    {
        ArgumentNullException.ThrowIfNull(covered);
        if (covered.Count == 0)
            return null;
        var names = covered.Select(i => i.Title).ToList();
        // never "and 1 more": a sixth name takes no more room than saying it is there
        return covered.Count <= CoversNamed + 1 ? "Covers: " + PaneWords.And(names)
            : $"Covers: {string.Join(", ", names.Take(CoversNamed))} and {covered.Count - CoversNamed} more";
    }

    /// <summary>Every line it covers, named (the hover of <see cref="CoversWords"/>).</summary>
    public static string CoversAll(IReadOnlyList<ChecklistItem> covered) =>
        "Covers: " + PaneWords.And((covered ?? throw new ArgumentNullException(nameof(covered))).Select(i => i.Title).ToList());

    /// <summary>The fold's heading over what the model scan found none of (GOD-87).</summary>
    public const string NotFoundHeading = "Not found in model";

    /// <summary>The lines whose model scan found none, sure of it (the "none found: …" words with where it looked):
    /// said once under <see cref="NotFoundHeading"/>, folded, never under each line (GOD-87). A suggestion (one drawn)
    /// and a read that can't be sure stay on their own line: those are left for the architect. <paramref name="draft"/>:
    /// the form's answers, which decide the hint a line shows (<see cref="ShownHint"/>).</summary>
    public static IReadOnlyList<ChecklistItem> NotFound(IReadOnlyList<ChecklistItem> items, SetupDraft? draft) =>
        (items ?? throw new ArgumentNullException(nameof(items))).Where(i => FoldsAsNotFound(i, draft)).ToList();

    /// <summary>The hint a line shows as the form stands (<see cref="ChecklistFromModel.HintWords"/>'s): a reading of none
    /// (<see cref="ChecklistHint.ReadNone"/>, GOD-97) while the line is blank, and once the architect has answered it the
    /// line's own hint the reading stood over (<see cref="ChecklistHint.Instead"/>, the Ramps line's "none found: …").</summary>
    public static ChecklistHint? ShownHint(ChecklistItem item, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Hint is { ReadNone: true } h && !item.Blank(draft) ? h.Instead : item.Hint;
    }

    /// <summary>Whether a line's model scan is said under <see cref="NotFoundHeading"/> rather than on the line: the hint
    /// it shows (<see cref="ShownHint"/>) is none found and sure of it. Never a reading of none still waiting to be
    /// confirmed (GOD-97): that is offered on its line, first under "Use what the model shows", never folded away from
    /// the button that takes it. Once its line is answered, its own sure "none found" folds like any other (review round
    /// 2 of #611: Ramps' was said on its line while Shafts' sat in the fold). Never a line the Setup pass says the model
    /// shows, or may show, one of (<see cref="ChecklistItem.Shows"/>, GOD-124): "Not found in model" over a line saying
    /// "The model may show one" would say both (merge review of #607 with #611: Shafts, a stair through a floor).</summary>
    public static bool FoldsAsNotFound(ChecklistItem item, SetupDraft? draft) =>
        (item ?? throw new ArgumentNullException(nameof(item))).Shows is null && SureNoneFound(ShownHint(item, draft));

    /// <summary>Whether <paramref name="hint"/> is the model scan's "none found", sure of it: not one drawn, not a read
    /// that can't be sure, not a reading of none to confirm.</summary>
    public static bool SureNoneFound(ChecklistHint? hint) => hint is { Drawn: false, Unsure: false, ReadNone: false };

    /// <summary>A line under <see cref="NotFoundHeading"/>: "Elevators or lifts: none found: …", in the words of the hint
    /// it shows (<see cref="ShownHint"/>).</summary>
    public static string NotFoundLine(ChecklistItem item, SetupDraft? draft) =>
        $"{(item ?? throw new ArgumentNullException(nameof(item))).Title}: {ShownHint(item, draft)?.Words}";

    /// <summary>What ticking "None of the others" chooses: each blank line's "none" value, and nothing else (a line
    /// answered, in the model or the form, keeps its answer), never a line the model shows one on (plan A2: never "none"
    /// where one is drawn; it stays blank for the architect to answer).</summary>
    public static IReadOnlyList<(MarkDefinition Mark, string Value)> NoneOfTheOthersChoices(IReadOnlyList<ChecklistItem> items, SetupDraft? draft) =>
        Coverable(items, draft).Select(i => (i.Mark, i.NoneValue)).ToList();
}

/// <summary>A floor of rooms the last check said may stand below the ground (the worker's <c>basement_shown</c>,
/// model_measurement has_none.below_entrance: more than 4 ft below the doors out): its level's name, its height
/// (feet) and how many rooms stand on it.</summary>
public sealed record BasementShown(string? Level, double Elevation, int Rooms)
{
    /// <summary>The worker's own words for a floor with no rooms shown (the pass's level below the rooms, or one it
    /// can't read: GOD-124), said in place of a height and a room count that would be no reading of it.</summary>
    public string? What { get; init; }

    /// <summary>"The model shows one: Basement Floor (−7'-4 1/2"), 2 rooms"; with no rooms, the worker's words: "The model
    /// may show one: Level B1 (-9 ft) is below the lowest floor of rooms …".</summary>
    public string Words => Rooms == 0 && What is { Length: > 0 } what
        ? $"The model may show one: {what}. Answer it."
        : $"The model shows one: {Level ?? "a lower floor"} ({HasNone.SignedFeetInches(Elevation)}), {Rooms} room{(Rooms == 1 ? "" : "s")}. Answer it.";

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
        var what = b.TryGetProperty("what", out var w) && w.ValueKind == System.Text.Json.JsonValueKind.String ? w.GetString() : null;
        return new(level, elevation, rooms) { What = what };
    }
}
