namespace Gordium.Revit.Reading;

// The Setup form's facts about work on an existing building (More facts' "Existing building work" topic), decided here
// and tested; MoreFactsStep and SetupFlow only draw and say what this decides. Nothing here writes or clears a value.
//
// GOD-81: the alteration level is read by the checker only under the work area method (every Existing Building Code
// rule that reads it sits behind work_area_method; design_checker/existing_work.py level_read), so the form asks it
// only there. A level held (saved or chosen) under another method stays in view, saying it isn't used and how to clear
// it: a saved value is never cleared by the form, and one chosen before the method changed comes back with it.
//
// GOD-59: More facts' topics follow the project's work: for existing building work its topic comes first; for a new
// building it comes last, or isn't drawn while it holds nothing (a topic holding a value is never hidden). Answers only
// existing building work has, kept beside "New building", read as a contradiction in the check (existing_work.py
// WORK_SIGNS: neither is read), so Save says so; it never clears them.

/// <summary>How the form shows the alteration level (<see cref="Marks.AlterationLevel"/>).</summary>
public enum LevelShow
{
    /// <summary>Asked: the method is Work area.</summary>
    Asked,

    /// <summary>Not drawn: another method, or none, and the level holds nothing.</summary>
    Hidden,

    /// <summary>Drawn with <see cref="ExistingWorkFacts.NotUsedWords"/>: another method, or none, and the level holds a
    /// value (saved or chosen).</summary>
    NotUsed,

    /// <summary>Drawn with <see cref="ExistingWorkFacts.ClearingWords"/>: another method, or none, a saved level, and
    /// "Not stated" chosen (Save clears it).</summary>
    Clearing,
}

/// <summary>The existing-building facts as the Setup form shows them (GOD-81, GOD-59).</summary>
public static class ExistingWorkFacts
{
    /// <summary>Said under a level held under another method, or none (GOD-81).</summary>
    public const string NotUsedWords = "Not used under this method: clear it (choose Not stated), unless the work follows the work area method.";

    /// <summary>Said under a saved level the architect chose to clear.</summary>
    public const string ClearingWords = "Not used under this method: cleared when you save.";

    /// <summary>What a field shows as its answer: the architect's choice (blank or "Not stated": none), else what the mark
    /// holds, as held (a word the check can't read included: it may still say something); null for none.</summary>
    public static string? Shown(SetupScreen screen, SetupDraft? draft, MarkDefinition mark)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(mark);
        if (draft?.Chosen(mark) is { } chosen)
            return chosen.Trim() is { Length: > 0 } c && c != SetupFacts.LeaveBlank ? c : null;
        return screen.Fields.FirstOrDefault(f => f.Mark == mark)?.Current is { } held && held.Trim().Length > 0 ? held.Trim() : null;
    }

    /// <summary>Whether the method shown (chosen, else held) is the work area method.</summary>
    public static bool WorkAreaMethod(SetupScreen screen, SetupDraft? draft) =>
        ExistingMethodWords.Table.Of(Shown(screen, draft, Marks.ExistingBuildingMethod)) == "work_area";

    /// <summary>How the alteration level shows: asked under the work area method; otherwise hidden while it holds
    /// nothing, else kept in view saying it isn't used (never cleared by the form).</summary>
    public static LevelShow Level(SetupScreen screen, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        if (WorkAreaMethod(screen, draft))
            return LevelShow.Asked;
        var held = screen.Fields.FirstOrDefault(f => f.Mark == Marks.AlterationLevel)?.Current is { } h && h.Trim().Length > 0;
        var chosen = draft?.Chosen(Marks.AlterationLevel);
        if (chosen is not null && (chosen.Trim().Length == 0 || chosen == SetupFacts.LeaveBlank))
            return held ? LevelShow.Clearing : LevelShow.Hidden;
        return held || chosen is not null ? LevelShow.NotUsed : LevelShow.Hidden;
    }

    /// <summary>The words under the alteration level (<see cref="NotUsedWords"/>, <see cref="ClearingWords"/>), or null.</summary>
    public static string? LevelWords(SetupScreen screen, SetupDraft? draft) => Level(screen, draft) switch
    {
        LevelShow.NotUsed => NotUsedWords,
        LevelShow.Clearing => ClearingWords,
        _ => null,
    };

    /// <summary>The project's work as the form shows it: "new", "existing", or null (blank, or a word not read).</summary>
    public static string? Work(SetupScreen screen, SetupDraft? draft) =>
        ProjectWorkWords.Table.Of(Shown(screen, draft, Marks.ProjectWork));

    /// <summary>Whether the Existing building work topic holds a value: any of its facts chosen or held (blank is none).</summary>
    public static bool ExistingTopicHolds(SetupScreen screen, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        return screen.Fields.Where(f => f.Mark != Marks.ProjectWork && FactTopics.Of(f.Mark) == FactTopics.Existing)
                     .Any(f => (draft?.Chosen(f.Mark) ?? f.Current) is { } v && v.Trim().Length > 0);
    }

    /// <summary>More facts' topics in the order drawn for this project (GOD-59): existing building work, its topic first;
    /// a new building, its topic last (left out by <see cref="Hidden"/> while it holds nothing); not stated, as
    /// <see cref="FactTopics.Order"/>.</summary>
    public static IReadOnlyList<string> TopicOrder(SetupScreen screen, SetupDraft? draft)
    {
        var rest = FactTopics.Order.Where(t => t != FactTopics.Existing);
        return Work(screen, draft) switch
        {
            "existing" => [FactTopics.Existing, .. rest],
            "new" => [.. rest, FactTopics.Existing],
            _ => FactTopics.Order,
        };
    }

    /// <summary>Whether More facts leaves a field out: the alteration level where it isn't asked and holds nothing
    /// (GOD-81), and, for a new building, every fact of the Existing building work topic while none holds a value
    /// (GOD-59). Never a field holding a value.</summary>
    public static bool Hidden(SetupField field, SetupScreen screen, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(screen);
        if (field.Mark == Marks.AlterationLevel && Level(screen, draft) == LevelShow.Hidden)
            return true;
        return FactTopics.Of(field.Mark) == FactTopics.Existing && field.Mark != Marks.ProjectWork
               && Work(screen, draft) == "new" && !ExistingTopicHolds(screen, draft);
    }

    /// <summary>The facts only work on an existing building has, as the check reads them beside a project stated new
    /// (design_checker/existing_work.py WORK_SIGNS): a level, a method, groups before a change given; a change of
    /// occupancy or a bed and breakfast (made only by converting a house) not No. A word the check can't read counts
    /// (it may say Yes).</summary>
    public static IReadOnlyList<MarkDefinition> Signs { get; } =
        [Marks.AlterationLevel, Marks.ExistingBuildingMethod, Marks.ChangeOfOccupancy, Marks.PreviousOccupancyGroups, Marks.BedAndBreakfast];

    /// <summary>The existing-work facts holding an answer (chosen, else saved) while the project shows New building, or
    /// none: <see cref="Signs"/> by their field's label. A yes/no fact counts unless it is No.</summary>
    public static IReadOnlyList<SetupField> HeldBesideNew(SetupScreen screen, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        if (Work(screen, draft) != "new")
            return [];
        return [.. Signs.Select(m => screen.Fields.FirstOrDefault(f => f.Mark == m)).OfType<SetupField>()
                        .Where(f => Shown(screen, draft, f.Mark) is { } v
                                    && !(f.Mark.Kind == MarkValueKind.YesNo && string.Equals(v, "No", StringComparison.OrdinalIgnoreCase)))];
    }

    /// <summary>Save's warning (GOD-59) while the project shows New building beside facts only existing building work
    /// has, or null: names them, says the check reads them as a contradiction, and how to settle it. A warning, never a
    /// refusal: Save writes and the check runs (its question line says the same), and nothing is cleared.</summary>
    public static string? SaveWarning(SetupScreen screen, SetupDraft? draft)
    {
        var held = HeldBesideNew(screen, draft);
        if (held.Count == 0)
            return null;
        var names = PaneWords.And([.. held.Select(f => f.Label)]);
        var them = held.Count == 1 ? "it" : "them";
        return $"New building or existing work says New building, but {names} {(held.Count == 1 ? "holds an answer" : "hold answers")} " +
               $"only existing building work has: the check reads that as a contradiction (whether the work is new isn't read) " +
               $"until you clear {them} in More facts, or choose Existing building work.";
    }
}
