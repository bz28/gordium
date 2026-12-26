using Gordium.Worker;
using System.Globalization;

namespace Gordium.Revit.Reading;

// The Setup form as numbered steps (UI polish changes 1 to 8; Ben approved 2026-11-23): only the things a check needs,
// numbered, above the fold; one short help line each, the law behind ⓘ; the property line's source said as "Survey"
// or "Tax map"; the occupancy group and the sprinkler system required where the Building Code governs (Ben's call);
// every optional fact in one fold, "More facts (optional)", with no "0 of N set" counts; no amber "needed" on an empty
// field (status colours are for results). Revit-free: what the form shows is decided here and tested; the Revit layer
// only draws it. Nothing here writes, and nothing is ever written that the architect didn't choose.

/// <summary>One numbered step of the Setup form: a project fact (<see cref="Field"/>) or a fact inside the building
/// (<see cref="Line"/>), under its section, and whether it is set (in the model, or chosen in the form and still to
/// save: the step's circle turns ✓ either way, and the footer says what Save writes).</summary>
/// <param name="Key">The mark's name or the checklist line's key (what <see cref="SetupScreen.Needed"/> lists).</param>
/// <param name="Title">"Zoning district", "Escape openings".</param>
/// <param name="Section">The heading it sits under (<see cref="SetupSteps.Lot"/>, <see cref="SetupSteps.Building"/>,
/// <see cref="SetupSteps.InModel"/>).</param>
/// <param name="Field">The project fact, or null for a line.</param>
/// <param name="Line">The checklist line, or null for a field.</param>
/// <param name="Done">Set (or chosen, valid, still to save).</param>
public sealed record SetupTask(string Key, string Title, string Section, SetupField? Field, ChecklistLine? Line, bool Done)
{
    /// <summary>A second fact on the same step (the sprinklers' step asks new or existing too: one step, two answers),
    /// or null. The step is done only when both are.</summary>
    public SetupField? Second { get; init; }

    /// <summary>Not done only because the value it holds waits to be confirmed (the occupancy groups set for another use:
    /// <see cref="GroupsFollowUse.Stale"/>), never because it is blank: its tag says "To confirm", not "Needed", and the
    /// summary counts it as to confirm, not blank (GOD-64 live eval).</summary>
    public bool ToConfirm { get; init; }
}

/// <summary>The steps, the "More facts" fold and the words of each, from a <see cref="SetupScreen"/>.</summary>
public static class SetupSteps
{
    /// <summary>The word beside a needed fact on step 1 not answered yet, in the needs-input amber (Decision 4).</summary>
    public const string NeededWord = "Needed";

    /// <summary>The word beside a step that holds a value still to confirm (<see cref="SetupTask.ToConfirm"/>), in the same
    /// amber: "Needed" over groups already shown read as if they were blank (GOD-64 live eval).</summary>
    public const string ConfirmWord = "To confirm";

    /// <summary>The word beside a step's title: "Set" once answered, "To confirm" over a value waiting to be confirmed,
    /// else "Needed".</summary>
    public static string Tag(SetupTask step) =>
        (step ?? throw new ArgumentNullException(nameof(step))).Done ? "Set" : step.ToConfirm ? ConfirmWord : NeededWord;

    /// <summary>The five facts' heading (Ben's decision 1 of 2026-12-06), where the district is asked.</summary>
    public const string Facts = "5 FACTS DECIDE WHICH LAWS APPLY";

    /// <summary>The facts' heading with the count the form's headline says (<see cref="SetupScreen.FactCount"/>): "4 FACTS"
    /// where no district is asked (the demo-video filming of 288 Linwood: "4 facts decide" over "5 FACTS DECIDE").</summary>
    public static string FactsHeading(int facts) => FactsWords(facts).ToUpperInvariant();

    /// <summary>The address's heading, when it is a step (none given yet: <see cref="AddressStep"/>).</summary>
    public const string Where = "WHERE THE PROJECT IS";

    /// <summary>The address step's words under its title: the box is the form's first input, above.</summary>
    public const string AddressAsk = "Needed to know which codes apply: type it above, with its town, state and ZIP code.";

    /// <summary>The heading over any other fact holding what the check would refuse (a street edge typed by hand), so
    /// the facts' heading sits over exactly the facts it counts: "5 FACTS" over five rows, never six (review round 5 of
    /// the honest counts: "5 FACTS DECIDE WHICH LAWS APPLY" stood over six numbered rows, the sixth a street edge to
    /// correct). Its rows are the count line's "1 to correct".</summary>
    public const string ToCorrect = "TO CORRECT BEFORE THE CHECK";

    /// <summary>One of the facts that decide which laws apply (<see cref="FactMarks"/>): a step under the facts' heading,
    /// never the address's nor a correction's. The headline, the facts' heading, the count line and the footer all
    /// count the facts by this one test on the one list of steps.</summary>
    public static bool IsFact(SetupTask step) =>
        (step ?? throw new ArgumentNullException(nameof(step))).Section != Where && step.Section != ToCorrect;

    /// <summary>A step for a fact holding what the check would refuse (under <see cref="ToCorrect"/>).</summary>
    public static bool IsCorrection(SetupTask step) =>
        (step ?? throw new ArgumentNullException(nameof(step))).Section == ToCorrect;

    public const string Lot = "THE LOT";
    public const string Building = "THE BUILDING";
    public const string InModel = "IN THE MODEL";

    /// <summary>The sleeping rooms' checklist line (its tab ticks them).</summary>
    public const string SleepingRoomsKey = "sleeping_room";

    /// <summary>The fold that holds every optional fact.</summary>
    public const string MoreTitle = "More facts (optional)";

    /// <summary>The street edge's problem when the one kept is no longer an edge of the lot (the property line
    /// redrawn): the check would refuse it (StreetRefusal.NoLongerAnEdge), so the form waits for a new pick.</summary>
    public const string StreetOffLot = "The property line changed, so the street edge needs picking again.";

    /// <summary>The project facts the Building Code's egress rules turn on: required where it governs (Ben,
    /// 2026-11-23: occupancy group and sprinkler system are required when the Building Code governs).</summary>
    public static IReadOnlyList<MarkDefinition> BuildingCodeFacts { get; } = [Marks.OccupancyGroups, Marks.SprinklerSystem];

    /// <summary>The one question asked of every project, whatever governs it: a new building, or work on an existing
    /// building, which the 2025 Existing Building Code of New York State governs (docs/decisions/
    /// 2026-11-29_ny_existing_building_code.md, part b). Left blank, the check still runs: every Building Code pass
    /// needs review, never a pass, and fails stand.</summary>
    public static IReadOnlyList<MarkDefinition> AskedOfEveryProject { get; } = [Marks.ProjectWork];

    /// <summary>Whether the 2025 Building Code of New York State governs the building as far as the form can tell
    /// from what it holds now: the use is one the Building Code covers whatever else is stated (the worker's
    /// <c>building_code_uses</c>, code_scope.by_use), or the architect applies the Building Code (Gordium: Follows
    /// building code, R101.2's exception). Never an earlier check's verdict: any fact the code choice reads can change
    /// after it (review rounds 3 and 4), so a building the Building Code covers for another reason (a fourth story,
    /// three units) is asked for the two facts by its results, never required here by a stale verdict. False only
    /// means the form doesn't ask for them first; it never makes anything pass.</summary>
    public static bool BuildingCodeGoverns(string? use, bool? followsBuildingCode, PlaceOptions? options) =>
        use is not null && options is not null && options.BuildingCodeUses.Contains(use, StringComparer.Ordinal)
        || followsBuildingCode == true;

    /// <summary>The line under "The building": that the Building Code governs, only when the form knows it does and
    /// both its facts are steps (never on a house whose one building fact holds a problem); null otherwise. "These two
    /// facts" are the Building Code's own (<see cref="BuildingCodeFacts"/>), not the new-or-existing step beside them
    /// (review round 1 of the Existing Building Code's part b).</summary>
    public static string? BuildingNote(SetupScreen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        return null;                                      // the five facts are asked of every building (decision 1)
    }

    /// <summary>Whether the address is still to give (its step open): Setup's Continue waits for it, and the footer says
    /// only <see cref="PaneWords.NoAddress"/>.</summary>
    public static bool AddressMissing(IReadOnlyList<SetupTask> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        return steps.Any(s => s.Field?.Mark == Marks.Address && !s.Done);
    }

    /// <summary>The open steps whose absence stops the whole check, never only their rules (said so in the footer):
    /// the address not given (it decides the place and its codes: Ben, 2026-12-08), the zoning district not chosen (it
    /// chooses the rules), or a kept street edge no longer on the lot (a check
    /// refuses it). Each with the footer's sentence.</summary>
    public static IReadOnlyList<(SetupTask Step, string Words)> Blockers(IReadOnlyList<SetupTask> open)
    {
        ArgumentNullException.ThrowIfNull(open);
        return open.Select(s => (Step: s, Words: s.Field?.Mark == Marks.Address ? PaneWords.NoAddress
                                           // a district held and still open: one the lookup doubts (ScreenOne.Doubt)
                                           : s.Field?.Mark == Marks.Zone ? s.Field.IsSet ? ScreenOne.ConfirmZoneFirst : PaneWords.NoZone
                                           : s.Field is { } f && f.Mark == Marks.StreetEdge && f.Problem == StreetOffLot ? PaneWords.NoStreet
                                           : null))
                   .Where(x => x.Words is not null).Select(x => (x.Step, x.Words!)).ToList();
    }

    /// <summary>The line after a step's "Select N": the elements are selected for Properties, and the Setup form stays
    /// in view (Europa's recording, 2026-12-02: it was left behind Properties' tab). <paramref name="opened"/>: Properties
    /// was closed and Gordium opened it.</summary>
    public static string SelectedWords(int count, bool opened) =>
        (opened ? $"Selected {count} and opened Properties: set them together there"
                : $"Selected {count}: set them together in Properties")
        + " (a type's mark: Edit Type). Project details stays open here; where Properties shares its dock, it is the tab beside it.";

    /// <summary>The sprinklers' and the work's own labels, when the form draws their one step as two labelled rows
    /// (Ben's walkthrough, 2026-12-19: one heading over two unlabelled dropdowns).</summary>
    public const string SprinklersLabel = "Sprinklers", ProjectWorkLabel = "New or existing work";

    /// <summary>The work's button word for one of its mark's words: "New" for a new building, "Existing" for work on an
    /// existing building (null for any other).</summary>
    public static string? ProjectWorkShort(string word) =>
        word == ProjectWorkWords.Table.WordFor("new") ? "New" : word == ProjectWorkWords.Table.WordFor("existing") ? "Existing" : null;

    /// <summary>A step's title: the architect's name for the fact.</summary>
    public static string Title(MarkDefinition m, string fallback) =>
        m == Marks.Address ? "Address"
        : m == Marks.Zone ? "Zoning district"
        : m == Marks.Use ? "Use"
        : m == Marks.LotSurveyed ? "Property line drawn from"
        : m == Marks.StreetEdge ? "Street edge"
        : m == Marks.OccupancyGroups ? "Occupancy groups"
        : m == Marks.SprinklerSystem ? "Sprinklers and new or existing"
        : m == Marks.StoriesAboveGradePlane ? "Stories above grade plane"
        : m == Marks.ProjectWork ? "New building or existing"
        : fallback;

    /// <summary>A checklist line's step title ("Escape openings").</summary>
    public static string Title(ChecklistLine l) => l.Key switch
    {
        "escape_opening" => "Escape openings",
        "exit_door" => "Exit doors",
        "sleeping_room" => "Sleeping rooms",
        _ => l.Title,
    };

    /// <summary>The one help line under a step's field (≤ 1 line at 340 px; the law's whole words behind ⓘ), or null.
    /// The property line's says what the choice means once made.</summary>
    public static string? Help(SetupField f, string? shown)
    {
        ArgumentNullException.ThrowIfNull(f);
        if (f.Mark == Marks.Address)
            return f.NoZoning ? "Where the lot is: it decides the codes in force." : "Look it up: the maps suggest the district and more.";
        if (f.Mark == Marks.Zone)
            return "As the City's zoning map shows it.";
        if (f.Mark == Marks.Use)
            return f.NoZoning ? "Helps decide the code: a house or townhouse, or another building." : "As the zoning chart names it.";
        if (f.Mark == Marks.LotSurveyed)
            return shown switch
            {
                "No" => "Lot area and coverage will need review (±2 ft).",
                "Yes" => "Lot area and coverage measured from the survey.",
                _ => "A survey, or traced from the tax map?",
            };
        if (f.Mark == Marks.StreetEdge)
            return "Click the lot edge along the street in a plan.";
        if (f.Mark == Marks.OccupancyGroups)
            return "Tick every group the building has (Chapter 3).";
        if (f.Mark == Marks.SprinklerSystem)
            return "Revit can't show these: your answer.";
        if (f.Mark == Marks.StoriesAboveGradePlane)
            return "Stories whose floors are above grade (R202).";
        if (f.Mark == Marks.ProjectWork)
            return "Alteration, addition, change of use: existing work.";
        return null;
    }

    /// <summary>The choices a step's field shows: the property line's as "Survey" and "Tax map" (Yes and No on the
    /// mark: surveyed or traced from the tax map), every other as the field has them.</summary>
    public static IReadOnlyList<FieldChoice> Choices(SetupField f)
    {
        ArgumentNullException.ThrowIfNull(f);
        return f.Mark == Marks.LotSurveyed ? [new("Yes", "Survey"), new("No", "Tax map")] : f.Choices;
    }

    /// <summary>The numbered steps: the required project facts (the lot's, then the building's where the Building
    /// Code governs) and any other project fact holding what Gordium can't use (the gate waits for it: SetupGate.Needed,
    /// so a step, never only in the More facts fold), then the needed facts inside the building still to mark. The
    /// steps are exactly what the gate waits for. A line with nothing of its kind drawn
    /// is no step (nothing to set: <see cref="NothingDrawn"/>), nor is one already set in the model (said once:
    /// <see cref="AlreadySet"/>); a project fact is always a step (its circle ✓ once set).</summary>
    public static IReadOnlyList<SetupTask> Of(SetupScreen screen, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        var steps = new List<SetupTask>();
        var marks = FactMarks(screen);
        var facts = FactsHeading(marks.Count);            // the heading counts the rows under it, from the same list
        // the five facts, in the decision's order (Ben's decision 1 of 2026-12-06); the sprinklers and new-or-existing
        // one step with two answers. The address is the form's first input, above them; with none given it is a step
        // too, first (Ben, 2026-12-08: it decides which codes apply, so the check waits for it)
        SetupField? Field(MarkDefinition m) => screen.Fields.FirstOrDefault(f => f.Mark == m);
        if (AddressStep(screen) is { } where)
            steps.Add(new(where.Mark.Name, "Address", Where, where, null, Done(where, draft)));
        // a district the lookup isn't sure of, shown and not confirmed or changed, is no answer (ScreenOne.Doubt): the
        // screen's own when no draft is given (as built), else with the draft now (a pick since settles it)
        var doubted = (draft is null ? screen.ZoneDoubt : ScreenOne.Doubt(screen, draft)) is { Shown: true };
        foreach (var m in marks)
        {
            var f = Field(m)!;
            var second = m == Marks.SprinklerSystem ? Field(Marks.ProjectWork) : null;
            var answered = Done(f, draft) && (second is null || Done(second, draft)) && !(m == Marks.Zone && doubted);
            // groups held for another use (GOD-64), or other facts contradicting them, unanswered (GOD-264): to confirm
            var stale = m == Marks.OccupancyGroups && (GroupsFollowUse.Stale(screen, draft) is not null
                                                       || GroupsContradiction.Waits(screen, draft));
            steps.Add(new(f.Mark.Name, Title(f.Mark, f.Label), facts, f, null, answered && !stale) { Second = second, ToConfirm = answered && stale });
        }
        // any other fact holding what the check would refuse: a step too, so the form says what waits for it
        // and any number box emptied over a value the model holds (Save refuses it: final pass, review round 3: an
        // optional one left Start offered, its footer saying "Then checks" where Save refused it and checked nothing)
        foreach (var f in screen.Fields.Where(f => !f.Required && (f.Problem is not null || draft?.Emptied(f) == true) && f.Mark != Marks.Address))
            steps.Add(new(f.Mark.Name, Title(f.Mark, f.Label), ToCorrect, f, null, Done(f, draft)));   // never under the facts' count
        return steps;
    }

    /// <summary>The address field when no address is given yet (neither Gordium: Address nor Revit's Project Address):
    /// a step, which the check waits for; null once one is given.</summary>
    public static SetupField? AddressStep(SetupScreen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        var f = screen.Fields.FirstOrDefault(x => x.Mark == Marks.Address);
        // zoning off (GOD-109): the state and ZIP code is what is asked, so the step stays until the address ends with them
        if (f is not null && !ZoningSwitch.On)
            return StateZip.Of(ProjectFacts.Given(f.Current) ? f.Current : screen.ProjectAddress) is null ? f : null;
        return f is null || ProjectFacts.Given(f.Current) || ProjectFacts.Given(screen.ProjectAddress) ? null : f;
    }

    /// <summary>Whether the check can start: every step done (the five facts set, or chosen in the form and still to
    /// save, and nothing held that the check would refuse).</summary>
    public static bool CanStart(IReadOnlyList<SetupTask> steps) =>
        (steps ?? throw new ArgumentNullException(nameof(steps))).All(s => s.Done);

    /// <summary>Whether the check can start on this screen: every step done and the edition one Gordium covers.</summary>
    public static bool CanStart(SetupScreen screen) =>
        CanStart((screen ?? throw new ArgumentNullException(nameof(screen))).Steps) && !screen.Edition.Blocked;

    /// <summary>Whether the check can start with the form as it holds now: the screen's steps with what has been typed
    /// since it was drawn (<paramref name="draft"/>: a box follows every keystroke with no redraw), as the footer counts
    /// them. Eval of the UX stack (live in Revit): the last fact typed, with Tab or a click away, the footer said "Then
    /// checks" while Start stayed grey, read from the screen as drawn before the typing; only Enter woke it.</summary>
    public static bool CanStart(SetupScreen screen, SetupDraft? draft) =>
        CanStart(Of(screen ?? throw new ArgumentNullException(nameof(screen)), draft)) && !screen.Edition.Blocked;

    /// <summary>Whether "Check zoning only" is offered on this screen (an earlier edition: never; nothing is checked).</summary>
    public static bool ZoningOnly(SetupScreen screen) =>
        ZoningOnly((screen ?? throw new ArgumentNullException(nameof(screen))).Steps) && !screen.Edition.Blocked
        && !screen.Needed.Contains(SetupScreen.GroupsStaleKey)    // never sent until they are confirmed (GOD-64)
        && !screen.Needed.Contains(SetupScreen.ContradictionKey); // nor while other facts contradict them (GOD-264)

    /// <summary>Whether "Check zoning only" is offered with the form as it holds now (what was typed since it was drawn,
    /// as <see cref="CanStart(SetupScreen, SetupDraft?)"/>): never beside a Start the typing woke.</summary>
    public static bool ZoningOnly(SetupScreen screen, SetupDraft? draft) =>
        ZoningOnly(Of(screen ?? throw new ArgumentNullException(nameof(screen)), draft)) && !screen.Edition.Blocked
        && !(draft is not null && screen.Fields.Any(draft.Emptied))      // its Save would refuse the emptied box
        && GroupsFollowUse.Stale(screen, draft) is null                   // nor before the groups are confirmed (GOD-64)
        && !(GroupsContradiction.Waits(screen, draft) && screen.Contradiction!.Confirmable);   // nor contradicted (GOD-264)

    /// <summary>Whether "Check zoning only" is offered: the zoning district is set (or chosen) and some other step isn't
    /// (Ben's decision 1 of 2026-12-06: kept when only the district is known). The check then shows only Zoning, every
    /// other topic off and stamped partial (a fail anywhere still shows); every rule the missing facts decide needs
    /// review, never a pass.</summary>
    public static bool ZoningOnly(IReadOnlyList<SetupTask> steps) =>
        !CanStart(steps) && steps.Any(s => s.Field?.Mark == Marks.Zone && s.Done)
        && steps.All(s => s.Field?.Mark != Marks.Address || s.Done)          // never without the address (Ben, 2026-12-08)
        && steps.Where(s => s.Field?.Mark != Marks.Zone).All(s => s.Field?.Problem is null && s.Second?.Problem is null);

    /// <summary>The needed facts inside the building already set in the model (every one of their elements marked).</summary>
    public static IReadOnlyList<ChecklistLine> AlreadySet(SetupScreen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        return [];                                        // no line is a step (decision 1): MoreLines lists them all
    }

    /// <summary>A line with nothing of its kind drawn: nothing to set (said once, never a step or "done").</summary>
    public static bool NothingDrawn(ChecklistLine l)
    {
        ArgumentNullException.ThrowIfNull(l);
        return l.Total == 0 && l.DoneWhen is null;
    }

    /// <summary>A field is set: it holds a usable value the draft doesn't take away, or the draft chooses a value Save
    /// would write (the same rule as <see cref="SetupDraft.Writes"/>: a choice it would refuse is not set).</summary>
    public static bool Done(SetupField f, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(f);
        // the groups: set once at least one is ticked (every one unticked is not stated, never the groups held before)
        if (f.Many && draft?.Chosen(f.Mark) is { } ticked)
            return OccupancyGroupWords.Normal(ticked) == OccupancyGroupWords.Normal(f.Current) ? f.IsSet
                : OccupancyGroupWords.Parse(ticked) is not null && draft.Writes([f]).Problems.Count == 0;
        if (draft is not null && draft.Emptied(f))
            return false;                                 // a number emptied over one held: not set (Save refuses it)
        // the address: given by the one rule the gate reads (never Revit's placeholder, typed or kept: cold review
        // round 7, the step was ticked while the check waited for an address)
        if (f.Mark == Marks.Address && !ZoningSwitch.On)
            return StateZip.Of(draft?.Chosen(f.Mark) is { } typedZip && typedZip.Trim().Length > 0 ? typedZip : f.IsSet ? f.Current : null) is not null;
        if (f.Mark == Marks.Address)
            return draft?.Chosen(f.Mark) is { } typed && typed.Trim().Length > 0 ? ProjectFacts.Given(typed) : f.IsSet && ProjectFacts.Given(f.Current);
        if (draft?.Chosen(f.Mark) is not { } raw || raw.Trim().Length == 0)
            return f.IsSet;
        var (writes, problems) = draft.Writes([f]);
        return problems.Count == 0 && (writes.Count == 1 || f.IsSet);
    }

    /// <summary>"Set 6 things to check this project", or, all set, that the check has what it needs.</summary>
    public static string Headline(IReadOnlyList<SetupTask> steps, int facts = 5)
    {
        ArgumentNullException.ThrowIfNull(steps);
        // the five facts (decision 1): the same words whatever is set, never a count that grows as you fill (UX audit
        // of 2026-12-06: "Set 7 things" became "Set 9" as the use was chosen); four where no district is asked
        // (SetupScreen.FactCount)
        return steps.All(s => s.Done) ? "Everything the check needs is set" : FactsWords(facts);
    }

    /// <summary>"5 facts decide which laws apply".</summary>
    public static string FactsWords(int facts) => $"{facts} facts decide which laws apply";

    /// <summary>The facts that decide which laws apply, as the form asks them: each of <see cref="SetupFacts.Required"/> it
    /// shows, new-or-existing on the sprinklers' step (so not one of its own). The one list the headline's count
    /// (<see cref="SetupScreen.FactCount"/>) and the numbered fact steps (<see cref="Of"/>) are both made from, so they
    /// can't disagree (client-model eval of 2026-12-08: "4 facts decide" over "0 of 5 set").</summary>
    public static IReadOnlyList<MarkDefinition> FactMarks(SetupScreen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        return SetupFacts.Required.Where(m => m != Marks.ProjectWork && screen.Fields.Any(f => f.Mark == m)).ToList();
    }

    /// <summary>"4 of 6 set", counting the numbered steps (the same ones Start's "N steps left to set" counts). Where they
    /// are more than the facts the headline counts, it says what else they are, so the two numbers never disagree
    /// (client-model eval of 2026-12-08: "4 facts decide which laws apply" over "0 of 5 set"): the address, while none is
    /// given ("Address and 4 facts: 0 of 5 set"), and any other fact holding what the check would refuse ("4 facts and 1
    /// to correct: 0 of 5 set"; "1 corrected" once the form holds the correction, before Save).</summary>
    public static string Progress(IReadOnlyList<SetupTask> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        var counted = $"{steps.Count(s => s.Done)} of {steps.Count} set";
        var address = steps.Count(s => s.Section == Where);
        var facts = steps.Count(IsFact);
        // a fact to correct, once corrected in the form (before Save writes it), is said corrected, never still "to correct"
        // beside "Everything the check needs is set" (review round 2)
        var others = steps.Where(IsCorrection).ToList();
        var fix = others.Count(s => !s.Done);
        var corrected = others.Count - fix;
        if (address == 0 && others.Count == 0)
            return counted;                               // the facts alone: the headline above names them
        var parts = new List<string>();
        if (address > 0)
            parts.Add("Address");
        if (facts > 0)
            parts.Add(facts == 1 ? "1 fact" : $"{facts} facts");
        if (fix > 0)
            parts.Add($"{fix} to correct");
        if (corrected > 0)
            parts.Add($"{corrected} corrected");
        return $"{PaneWords.And(parts)}: {counted}";
    }

    /// <summary>The optional project facts, under plain sub-heads (The lot · Dwellings · Building code · What is drawn
    /// · What the building has none of · Other facts), in the form's order.</summary>
    public static IReadOnlyList<SetupField> MoreFields(SetupScreen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        // never a field drawn as a step (a number box emptied over a held value: final pass, review round 4: drawn twice)
        // nor a line of the building checklist (its own card: BuildingChecklist, plan A1)
        return screen.Fields.Where(f => !f.Required && f.Problem is null && f.Mark != Marks.Address && !f.OffTopic
                                        && !screen.Steps.Any(s => s.Field?.Mark == f.Mark)
                                        && !BuildingChecklist.Covers(f.Mark)).ToList();
    }

    /// <summary>The optional facts that settle only results of topics turned off (<see cref="SetupField.OffTopic"/>):
    /// folded apart, under "N more for topics that are off" (docs/decisions/2026-12-04_check_first_topics.md).</summary>
    public static IReadOnlyList<SetupField> OffTopicFields(SetupScreen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        return screen.Fields.Where(f => f.OffTopic && !f.Required && f.Problem is null && f.Mark != Marks.Address).ToList();
    }

    /// <summary>The facts inside the building the check doesn't need first (operation, clear opening, the escape
    /// routes' room facts), that have something drawn.</summary>
    public static IReadOnlyList<ChecklistLine> MoreLines(SetupScreen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        // every line with something drawn: the marks are asked in the topics that use them, never a step (decision 1)
        return screen.Lines.Where(l => !NothingDrawn(l)).ToList();
    }

    /// <summary>The fold's one line: "Corner lot, ADU, dwelling units and 14 more. Gordium asks for one when a result
    /// needs it." (the first three optional facts by name, the rest counted; never a "0 of N set").</summary>
    public static string MoreSummary(SetupScreen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        var names = MoreFields(screen).Select(f => Short(f)).Concat(MoreLines(screen).Select(l => l.Title.ToLowerInvariant())).ToList();
        if (names.Count == 0)
            return "Nothing else to set.";
        var shown = names.Take(3).ToList();
        var rest = names.Count - shown.Count;
        var list = rest > 0 ? string.Join(", ", shown) + $" and {rest} more" : PaneWords.And(shown);
        return PaneWords.Capital(list) + ". Gordium asks for one when a result needs it.";
    }

    /// <summary>A fact's name as a list says it: its label, first letter small unless it is a short word in capitals
    /// ("ADU").</summary>
    private static string Short(SetupField f)
    {
        var label = Question(f) ?? f.Label;
        label = label.TrimEnd('?');
        return label.Length > 1 && char.IsUpper(label[1]) ? label : char.ToLowerInvariant(label[0]) + label[1..];
    }

    /// <summary>An optional fact asked as a question in the fold ("Corner lot (on two streets)?"), or null to show its
    /// label.</summary>
    public static string? Question(SetupField f)
    {
        ArgumentNullException.ThrowIfNull(f);
        return f.Mark == Marks.CornerLot ? "Corner lot (on two streets)?"
            : f.Mark == Marks.AccessoryDwellingUnit ? "ADU on the lot?"
            : f.Mark == Marks.HomeOccupation ? "Home business planned?"
            : f.Mark == Marks.FollowsBuildingCode ? "Designed to the Building Code anyway?"
            : f.Mark == Marks.SpotGradesFinished ? SpotGrades.FinishedQuestion
            : null;
    }

    /// <summary>The fold's sub-head for an optional fact's group ("The lot", "Dwellings", "Building code").</summary>
    public static string SubHead(string group) => group;

    /// <summary>What a line's count says on its step: "0 of 10 doors and windows marked Yes or No."</summary>
    public static string LineCount(ChecklistLine l)
    {
        ArgumentNullException.ThrowIfNull(l);
        if (l.CountWords is { } own)
            return own + ".";
        return l.Key switch
        {
            // where some need no mark (MootMarks), said short so the line stays one line on its step (pane renders)
            "escape_opening" when l.NotAsked > 0 => $"{l.Set} of {l.Total} openings marked; {l.NotAsked} not asked.",
            "exit_door" when l.NotAsked > 0 => $"{l.Set} of {l.Total} doors marked; {l.NotAsked} not asked.",
            "escape_opening" => $"{l.Set} of {l.Total} doors and windows marked Yes or No.",
            "exit_door" => $"{l.Set} of {l.Total} doors marked.",
            "sleeping_room" => $"{l.Set} of {l.Total} rooms marked Yes or No.",
            _ => $"{l.Set} of {l.Total} {l.Noun} set.",
        };
    }

    /// <summary>The one line a line's suggestions get on its step (what they are; each one's basis behind "Why?").</summary>
    public static string? SuggestsLine(ChecklistLine l)
    {
        ArgumentNullException.ThrowIfNull(l);
        if (l.Suggestions.Count == 0)
            return null;
        return l.Key switch
        {
            "exit_door" => "Gordium suggests the doors to the outside, and a door your own note calls EGRESS.",
            "escape_opening" => "Gordium suggests each sleeping room's largest operable window, or the one your own note calls EGRESS or EERO.",
            "sleeping_room" => "Gordium suggests the rooms named as bedrooms, and the rooms with no name of their own whose Revit Occupancy or Department says so.",
            // a function comes from a room's name, or from its Use when that is Accessory storage (review round 5)
            "room_function" => $"Gordium suggests {l.Suggestions.Count} from their names or their {Marks.Use.Name}.",
            _ => $"Gordium suggests {l.Suggestions.Count} from their names.",
        };
    }

    /// <summary>The street edge's state on its step: "Not picked", the edge in words ("South edge, 100'-0\""),
    /// "Picked — click Save" (chosen in the form, its words not known), or what is wrong with the one kept (the
    /// field's problem: typed by hand, or no longer an edge of the lot) as "… — pick again".</summary>
    public static string StreetState(SetupField f, SetupDraft? draft, string? edgeWords)
    {
        ArgumentNullException.ThrowIfNull(f);
        var chosen = draft?.Chosen(f.Mark);
        if (chosen is not null && chosen != f.Current)
            return draft!.PickedWords is { } picked ? PaneWords.Capital(picked) : "Picked — click Save";
        if (f.Current is null)
            return "Not picked";
        if (f.Problem is not null)
            return f.Problem == StreetOffLot ? "The lot changed — pick again" : "Typed by hand — pick again";
        return edgeWords is { } w ? PaneWords.Capital(w) : "Picked";
    }
}

/// <summary>A suggested occupancy group from the building's use (Ben, 2026-11-23: offered only as a suggestion, with
/// its basis, and chosen only by the architect's Accept; written with the other facts on Save). Only where the
/// Building Code's own list names the use unambiguously; anything else, no suggestion (Gordium never guesses a
/// group: R3 of the design's rejected list).</summary>
/// <param name="Group">The group suggested ("R-2").</param>
/// <param name="Basis">Why, with the code's own words.</param>
public sealed record GroupSuggestion(string Group, string Basis)
{
    /// <summary>The suggestion for a use, or null. Multiple-family dwellings (three or more units, Ithaca §325-3B) are
    /// BCNYS 310.3's "Apartment houses": "Residential Group R-2 occupancies containing sleeping units or more than
    /// two dwelling units where the occupants are primarily permanent in nature" (2025 BCNYS, PDF p.80). A use the
    /// book lists under two groups (dormitories, R-2 and R-3) gets none.</summary>
    public static GroupSuggestion? For(string? use) => use switch
    {
        "multiple_family" => new("R-2",
            "BCNYS 310.3: “Residential Group R-2 occupancies containing sleeping units or more than two dwelling units " +
            "where the occupants are primarily permanent in nature, including: Apartment houses”. If its occupants are " +
            "transient, it is R-1 instead."),
        _ => null,
    };

    /// <summary>The words the form shows: "Gordium suggests R-2 for a multiple-family building."</summary>
    public string Words => $"Gordium suggests {Group} from the use.";
}

/// <summary>A street edge in the architect's words: the side of the lot it is on, by the compass, and its length
/// in feet and inches ("the south edge, 100'-0\""), never coordinates (UI polish change 11; the coordinates go only to
/// the log and Copy details).</summary>
public static class EdgeWords
{
    private static readonly string[] Sides = ["east", "north-east", "north", "north-west", "west", "south-west", "south", "south-east"];

    /// <summary>The compass side of an edge whose outward normal (away from the lot, in shared coordinates: +Y is
    /// north) points at <paramref name="nx"/>, <paramref name="ny"/>; null for no direction.</summary>
    public static string? Side(double nx, double ny)
    {
        if (!double.IsFinite(nx) || !double.IsFinite(ny) || Math.Abs(nx) < 1e-12 && Math.Abs(ny) < 1e-12)
            return null;
        var deg = Math.Atan2(ny, nx) * 180 / Math.PI;
        var i = (int)Math.Round((deg + 360) % 360 / 45.0) % 8;
        return Sides[i];
    }

    /// <summary>A length in feet as an architect writes it: 100'-0", 47'-1 1/2" (to the nearest half inch).</summary>
    public static string FeetInches(double feet)
    {
        var halves = (long)Math.Round(feet * 24, MidpointRounding.AwayFromZero);
        var ft = halves / 24;
        var rest = halves % 24;
        var inches = rest / 2;
        var half = rest % 2 == 1 ? " 1/2" : "";
        return string.Create(CultureInfo.InvariantCulture, $"{ft}'-{inches}{half}\"");
    }

    /// <summary>An edge in words, from <paramref name="a"/> to <paramref name="b"/> (shared plan coordinates), whose
    /// middle is <paramref name="mid"/>, on a lot whose outline is <paramref name="lot"/> (any order, any closed ring;
    /// its area's centre decides which way is out). A curved edge by its length along the curve
    /// (<paramref name="length"/>). Without a lot, or with no outward side, its length alone.</summary>
    public static EdgeDescription Describe((double X, double Y) a, (double X, double Y) b, (double X, double Y) mid, double length,
                                           IReadOnlyList<(double X, double Y)>? lot) =>
        new(lot is { Count: >= 3 } ? OutwardSide(a, b, mid, lot) : null, FeetInches(length));

    /// <summary>A kept or picked edge (ends <paramref name="a"/>, <paramref name="b"/> in Revit's internal
    /// coordinates) in words, on the property line one of whose curves it is: its compass side by the lot's outline
    /// (the property line's curves joined into a loop, LotReader.Loop) in the shared coordinates
    /// (<paramref name="toShared"/>: +Y is north), its length along the curve. Null when no property line has a
    /// curve with these ends (the words are then not said, never guessed).</summary>
    public static EdgeDescription? Of(Xyz a, Xyz b, IReadOnlyList<LotLineElement> lines, Transform3 toShared, double tolerance)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(toShared);
        static double Plan(Xyz p, Xyz q) => Math.Sqrt((p.X - q.X) * (p.X - q.X) + (p.Y - q.Y) * (p.Y - q.Y));
        foreach (var line in lines.Where(l => l.IsPropertyLine && l.Unbound == 0))
        {
            var curve = line.Curves.FirstOrDefault(c =>
                Plan(c.Start, a) <= StreetEdges.Tolerance && Plan(c.End, b) <= StreetEdges.Tolerance
                || Plan(c.Start, b) <= StreetEdges.Tolerance && Plan(c.End, a) <= StreetEdges.Tolerance);
            if (curve is null)
                continue;
            var loop = LotReader.Loop(line.Curves.ToList(), tolerance);
            var ring = loop?.Select(x => toShared.Apply(x.Reversed ? x.Curve.End : x.Curve.Start)).Select(p => (p.X, p.Y)).ToList();
            var mid = curve.IsLine || curve.PointAt is null ? 0.5 * (curve.Start + curve.End) : curve.PointAt(0.5);
            Xyz sa = toShared.Apply(curve.Start), sb = toShared.Apply(curve.End), sm = toShared.Apply(mid);
            var length = curve.IsLine ? Plan(curve.Start, curve.End) : curve.Length;
            return Describe((sa.X, sa.Y), (sb.X, sb.Y), (sm.X, sm.Y), length, ring);
        }
        return null;
    }

    /// <summary>The edges kept in the Street edge mark's text, in words ("the south edge, 100'-0\"" and ...), or null
    /// when any can't be said (not text Gordium wrote, or no longer a lot edge).</summary>
    public static string? OfMark(string? text, IReadOnlyList<LotLineElement> lines, Transform3 toShared, double tolerance)
    {
        if (text is null || StreetEdges.Parse(text) is not { } kept)
            return null;
        var said = kept.Select(e => Of(e.A, e.B, lines, toShared, tolerance)?.Words).ToList();
        return said.Any(w => w is null) ? null : PaneWords.And(said!);
    }

    /// <summary>The side the edge faces: its normal pointing away from the lot's centre.</summary>
    private static string? OutwardSide((double X, double Y) a, (double X, double Y) b, (double X, double Y) mid,
                                       IReadOnlyList<(double X, double Y)> lot)
    {
        var (cx, cy) = Centroid(lot);
        double dx = b.X - a.X, dy = b.Y - a.Y;
        double nx = dy, ny = -dx;                          // one of the two normals
        if (nx * (mid.X - cx) + ny * (mid.Y - cy) < 0)     // pointing into the lot: the other one
            (nx, ny) = (-nx, -ny);
        return Side(nx, ny);
    }

    /// <summary>A ring's area centre (shoelace), or the mean of its points for a ring of no area.</summary>
    internal static (double X, double Y) Centroid(IReadOnlyList<(double X, double Y)> ring)
    {
        double area = 0, cx = 0, cy = 0;
        for (var i = 0; i < ring.Count; i++)
        {
            var (x0, y0) = ring[i];
            var (x1, y1) = ring[(i + 1) % ring.Count];
            var cross = x0 * y1 - x1 * y0;
            area += cross;
            cx += (x0 + x1) * cross;
            cy += (y0 + y1) * cross;
        }
        if (Math.Abs(area) < 1e-9)
            return (ring.Average(p => p.X), ring.Average(p => p.Y));
        return (cx / (3 * area), cy / (3 * area));
    }
}

/// <summary>A street edge in words: the compass side it is on (null when not known) and its length ("100'-0\"").</summary>
public sealed record EdgeDescription(string? Side, string Length)
{
    /// <summary>"the south edge, 100'-0\"" (or "the 100'-0\" edge" with no side known).</summary>
    public string Words => Side is null ? $"the {Length} edge" : $"the {Side} edge, {Length}";

    /// <summary>The confirmation's line: "Gordium read your click as the south edge of the lot, 100'-0\" long."</summary>
    public string Sentence => Side is null
        ? $"Gordium read your click as the lot edge {Length} long."
        : $"Gordium read your click as the {Side} edge of the lot, {Length} long.";
}

/// <summary>What the architect chose in the street pick's confirmation (UI polish change 10: the dialog ends the pick,
/// replacing the silent wait for Esc after Yes, CheckProject.PickEdges).</summary>
public enum PickAnswer
{
    /// <summary>"Use this edge": keep it, and the pick ends.</summary>
    Use,

    /// <summary>"Use it, and pick another street edge": keep it, and ask for one more (a corner lot).</summary>
    UseAndAnother,

    /// <summary>"Pick a different edge": forget this click and ask again.</summary>
    Different,

    /// <summary>The dialog closed (Esc, ×): this click forgotten, and the pick ends with what was kept before.</summary>
    Close,
}

/// <summary>The street pick as a loop Revit drives (Revit-free, so it is tested): each confirmed click kept once,
/// the pick ending exactly when the architect says so (Use, or closing the dialog), or Esc in the plan.</summary>
public sealed class PickSession
{
    private readonly List<PickedEdge> _kept = [];

    /// <summary>The edges kept, in the order confirmed (never one twice).</summary>
    public IReadOnlyList<PickedEdge> Kept => _kept;

    /// <summary>Whether to ask for another click.</summary>
    public bool Asking { get; private set; } = true;

    /// <summary>The status bar's words for the next click: the first edge, or another.</summary>
    public string Prompt => _kept.Count == 0 ? "Gordium: " + StreetEdges.PickPrompt : "Gordium: click another lot edge along the street (Esc when done)";

    /// <summary>The architect's answer to a confirmed edge.</summary>
    public void Answer(PickedEdge edge, PickAnswer answer)
    {
        ArgumentNullException.ThrowIfNull(edge);
        if (!Asking)
            throw new InvalidOperationException("the pick has ended");
        if (answer is PickAnswer.Use or PickAnswer.UseAndAnother && !_kept.Contains(edge))
            _kept.Add(edge);
        Asking = answer is PickAnswer.UseAndAnother or PickAnswer.Different;
    }

    /// <summary>Esc in the plan: the pick ends with what was kept.</summary>
    public void Escape() => Asking = false;

    /// <summary>The confirmation's words for an edge: its title, its one line, and the three answers (command links).</summary>
    public static (string Instruction, string Content, string Use, string UseAndAnother, string Different) Confirm(EdgeDescription edge)
    {
        ArgumentNullException.ThrowIfNull(edge);
        return ("Use this edge as the street line?", edge.Sentence,
                "Use this edge", "Use it, and pick another street edge", "Pick a different edge");
    }
}
