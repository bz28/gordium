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
//
// GOD-232: such an answer blocks the check, so while one is held beside "New building" (chosen or saved) the topic is
// drawn first, where it opens, each such fact saying why and how to settle it; never last, folded, where only search
// reached it. It stays first until Save writes the fact cleared (a saved one being cleared in the form keeps it there),
// so the topic doesn't jump while it is being settled, nor while a fact chosen in the form is taken back (Raised).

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
    public const string NotUsedWords = "Not used unless the method is Work area: clear it (choose Not stated), unless the work follows the work area method.";

    /// <summary>Said under a fact only existing building work has, held beside New building (GOD-232).
    /// <c>{0}</c>: how it is settled for a new building (<see cref="SettleWords"/>). The work's row as the form names it
    /// (<see cref="SetupSteps.ProjectWorkLabel"/> on step 1, its buttons New and Existing: review round 4, "New building"
    /// is no word the form shows; round 5, the row is on step 1, not beside this line).</summary>
    public static readonly string BesideNewWords =
        $"Only existing building work has this, but {SetupSteps.ProjectWorkLabel} on step 1 says New, so the check can't tell " +
        $"whether the work is new: {{0}} if the building is new, or choose Existing under {SetupSteps.ProjectWorkLabel} on step 1.";

    /// <summary>How a fact of <see cref="Signs"/> is settled for a new building: as Save's warning says it
    /// (<see cref="SaveWarning"/>) for a saved value; groups typed here and not yet saved, cleared here (the warning still
    /// says Project Information for them: a to-do for #666, which rewrites that warning for ticked groups).</summary>
    public static string SettleWords(SetupField field)
    {
        ArgumentNullException.ThrowIfNull(field);
        // the groups typed here and not yet saved are settled here (blank words over nothing saved: none held); saved,
        // only in Project Information (review round 2)
        return field.Mark == Marks.PreviousOccupancyGroups ? Saved(field) ? GroupsSettleWords : "clear it"
             : field.Kind == FieldKind.YesNo ? "choose No" : "choose Not stated";
    }

    /// <summary>How the groups before a change are settled for a new building (typed words: blank words typed here
    /// aren't saved, so Save's warning says the same).</summary>
    public const string GroupsSettleWords = "clear it in Revit's Project Information";

    /// <summary>Said under a saved level the architect chose to clear.</summary>
    public const string ClearingWords = "Not used unless the method is Work area: cleared when you save.";

    /// <summary>What a field shows as its answer: the architect's choice (blank or "Not stated": none), else what the mark
    /// holds, as held (a word the check can't read included: it may still say something); null for none.</summary>
    public static string? Shown(SetupScreen screen, SetupDraft? draft, MarkDefinition mark)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(mark);
        // "Not stated" clears it on Save; a blank choice writes nothing, so what the mark holds still stands (round 2)
        if (draft?.Chosen(mark) is { } chosen && chosen.Trim().Length > 0)
            return chosen.Trim() != SetupFacts.LeaveBlank ? chosen.Trim() : null;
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
        var held = screen.Fields.FirstOrDefault(f => f.Mark == Marks.AlterationLevel) is { } field && Saved(field);
        // only "Not stated" clears on Save; a blank choice writes nothing (SetupDraft.Changes), so the saved level stays
        // (review of GOD-81: a blank was said "cleared when you save")
        var chosen = draft?.Chosen(Marks.AlterationLevel)?.Trim() is { Length: > 0 } c ? c : null;
        if (chosen == SetupFacts.LeaveBlank)
            return held ? LevelShow.Clearing : LevelShow.Hidden;
        return held || chosen is not null ? LevelShow.NotUsed : LevelShow.Hidden;
    }

    /// <summary>Whether a field's mark holds a value in Revit: words or a number shown, or one Gordium can't read (a
    /// <see cref="SetupField.Problem"/>: a yes/no mark holding neither Yes nor No has no Current, yet the check is sent
    /// it and reads it as a sign of existing work, existing_work.py WORK_SIGNS; review of GOD-59).</summary>
    public static bool Saved(SetupField field)
    {
        ArgumentNullException.ThrowIfNull(field);
        return field.Current is { } held && held.Trim().Length > 0 || field.Problem is not null;
    }

    /// <summary>The line said under a fact in More facts, or null: a fact held beside New building, why it blocks the
    /// check and how to settle it (<see cref="BesideNewWords"/>, GOD-232: before any other line, as it blocks the check);
    /// else the alteration level's (<see cref="LevelWords"/>), wherever it is drawn (a topic, or the fold for topics that
    /// are off).</summary>
    public static string? NoteOf(SetupField field, SetupScreen screen, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (HeldBesideNew(screen, draft).Any(f => f.Mark == field.Mark))
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, BesideNewWords, SettleWords(field));
        return field.Mark == Marks.AlterationLevel ? LevelWords(screen, draft) : null;
    }

    /// <summary>Whether a new building's Existing building work topic is drawn first (GOD-232; it notes the answer in the
    /// draft, <see cref="SetupDraft.ExistingTopicRaised"/>, so call it with the form's own draft only): a fact of it blocks the
    /// check (<see cref="BlocksBesideNew"/>), or did in this draft and one of its facts still holds a choice Save would
    /// write (<see cref="SetupDraft.ExistingTopicRaised"/>, <see cref="SetupDraft.Changes"/>), so the topic never jumps
    /// away while a saved fact is being cleared; once Save writes the choices, or they are taken back (a fact chosen and
    /// then set back to what Revit holds), it goes back last. It moves first as a fact starts to block: by design, a
    /// fact that blocks the check is never left last and folded.</summary>
    private static bool Raised(SetupScreen screen, SetupDraft? draft)
    {
        if (BlocksBesideNew(screen, draft))
        {
            if (draft is not null)
                draft.ExistingTopicRaised = true;
            return true;
        }
        if (draft is null || !draft.ExistingTopicRaised)
            return false;
        // a choice Save would write (SetupDraft.Changes): a "Not stated" over nothing saved is none, so it never holds
        // the topic first after Save (review round 2)
        if (screen.Fields.Any(f => Signs.Contains(f.Mark) && FactTopics.Of(f.Mark) == FactTopics.Existing && draft.Changes(f)))
            return true;
        draft.ExistingTopicRaised = false;
        return false;
    }

    /// <summary>Whether a fact of the Existing building work topic blocks the check beside New building (GOD-232): one
    /// held as Save would write it (<see cref="HeldBesideNew"/>), or one saved so that is being cleared in the form (the
    /// project's work as shown, every other choice left out), so the topic stays first until Save writes it cleared. (The
    /// bed and breakfast fact sits under Use, which says the same under it.)</summary>
    public static bool BlocksBesideNew(SetupScreen screen, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        // only a fact the topic draws: one holding a value Gordium can't read is asked with the form's problems, and one
        // folded with the topics that are off stays there (review round 3: the topic rose with no line in it)
        static bool Here(IReadOnlyList<SetupField> held) =>
            held.Any(f => FactTopics.Of(f.Mark) == FactTopics.Existing && f.Problem is null && !f.OffTopic);
        if (Here(HeldBesideNew(screen, draft)))
            return true;
        var saved = new SetupDraft();
        if (draft?.Chosen(Marks.ProjectWork) is { } work)
            saved.Choose(Marks.ProjectWork, work);
        return Here(HeldBesideNew(screen, saved));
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

    /// <summary>Whether the Existing building work topic holds a value: any of its facts chosen, or held in Revit
    /// (<see cref="Saved"/>: a value Gordium can't read included). A blank is none.</summary>
    public static bool ExistingTopicHolds(SetupScreen screen, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        return screen.Fields.Where(f => f.Mark != Marks.ProjectWork && FactTopics.Of(f.Mark) == FactTopics.Existing)
                     .Any(f => draft?.Chosen(f.Mark) is { } v && v.Trim().Length > 0 || Saved(f));
    }

    /// <summary>More facts' topics in the order drawn for this project (GOD-59): existing building work, its topic first;
    /// a new building, its topic last (left out by <see cref="Hidden"/> while it holds nothing), but first, where it
    /// opens, while a fact of it blocks the check (<see cref="BlocksBesideNew"/>, GOD-232); not stated, as
    /// <see cref="FactTopics.Order"/>.</summary>
    public static IReadOnlyList<string> TopicOrder(SetupScreen screen, SetupDraft? draft)
    {
        var rest = FactTopics.Order.Where(t => t != FactTopics.Existing);
        return Work(screen, draft) switch
        {
            "existing" => [FactTopics.Existing, .. rest],
            "new" when Raised(screen, draft) => [FactTopics.Existing, .. rest],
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

    /// <summary>The existing-work facts holding an answer after Save while the project shows New building, or none:
    /// <see cref="Signs"/> by their field's label. A choice Save writes decides ("Not stated" clears; a yes/no's No is
    /// none); else what Revit holds (a blank choice writes nothing), a value Gordium can't read included (the check reads
    /// it as a sign: it may say Yes). A yes/no fact counts unless it is No.</summary>
    public static IReadOnlyList<SetupField> HeldBesideNew(SetupScreen screen, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        if (Work(screen, draft) != "new")
            return [];
        static bool No(string v) => string.Equals(v.Trim(), "No", StringComparison.OrdinalIgnoreCase);
        bool Held(SetupField f)
        {
            if (draft?.Chosen(f.Mark)?.Trim() is { Length: > 0 } chosen)
                return chosen != SetupFacts.LeaveBlank && !(f.Kind == FieldKind.YesNo && No(chosen));
            // the groups before a change, every one unticked: Save clears them (GOD-80), unless what Revit holds isn't
            // groups (a tick and an untick never erase the architect's own text: SetupDraft's rule for the groups)
            if (f.Many && draft?.Chosen(f.Mark) is { } none && none.Trim().Length == 0 && f.Problem is null)
                return false;
            if (f.Problem is not null)
                return true;
            return f.Current is { } held && held.Trim().Length > 0 && !(f.Kind == FieldKind.YesNo && No(held));
        }
        return [.. Signs.Select(m => screen.Fields.FirstOrDefault(f => f.Mark == m)).OfType<SetupField>().Where(Held)];
    }

    /// <summary>Save's warning (GOD-59) while the project shows New building beside facts only existing building work
    /// has, or null: names them, says the check reads them as a contradiction, and how to settle each ("Not stated" for
    /// the level and the method, No for the yes/no facts, every group before a change unticked: GOD-80). A warning, never a
    /// refusal: Save writes and the check runs (its question line says the same), and nothing is cleared.</summary>
    public static string? SaveWarning(SetupScreen screen, SetupDraft? draft)
    {
        var held = HeldBesideNew(screen, draft);
        if (held.Count == 0)
            return null;
        var names = PaneWords.And([.. held.Select(f => f.Label)]);
        // how each is settled, as the form can (review of GOD-59: "clear them in More facts" was untrue of the yes/no
        // facts, settled by No; the previous groups, once typed, are now ticks, cleared by unticking them all: GOD-80)
        string Labels(Func<SetupField, bool> which) => PaneWords.And([.. held.Where(which).Select(f => f.Label)]);
        var how = new List<string>();
        if (Labels(f => f.Mark == Marks.AlterationLevel || f.Mark == Marks.ExistingBuildingMethod) is { Length: > 0 } stated)
            how.Add($"choose Not stated for {stated}");
        if (Labels(f => f.Kind == FieldKind.YesNo) is { Length: > 0 } yesNo)
            how.Add($"choose No for {yesNo}");
        // the groups before a change: unticked, they clear (GOD-80). Words Revit holds that aren't groups, and that Save
        // leaves as they are (nothing ticked over them), are never erased by unticking, so those are cleared in Revit
        // (review round 1 of PR 3); groups ticked over them are written in their place, so those are unticked as any
        // (review round 2: the instruction follows what Revit holds after Save, never the screen before it)
        bool KeptAsTyped(SetupField f) => f.Problem is not null && !(draft?.Changes(f) ?? false);
        if (Labels(f => f.Mark == Marks.PreviousOccupancyGroups && !KeptAsTyped(f)) is { Length: > 0 } ticked)
            how.Add($"untick every group in {ticked}");
        if (Labels(f => f.Mark == Marks.PreviousOccupancyGroups && KeptAsTyped(f)) is { Length: > 0 } typed)
            how.Add($"clear {typed} in Revit's Project Information (what it holds isn't the Building Code's groups)");
        return $"New building or existing work says New building, but {names} {(held.Count == 1 ? "holds an answer" : "hold answers")} " +
               $"only existing building work has: the check reads that as a contradiction (whether the work is new isn't read) " +
               $"until you {PaneWords.And(how)}, or choose Existing building work.";
    }
}

/// <summary>The words Save says, one more part after another (a space between, a blank part left out): Save's warning
/// always last, after what Save did and what stops the check (ScreenOne.ConfirmZoneFirst), so the blocking instruction
/// shows first (the orchestrator's round on #616 at a37647324: the long warning before it pushed it out of view).</summary>
public static class SaveWords
{
    /// <summary><paramref name="said"/> then <paramref name="more"/> (null or "": <paramref name="said"/> as it is).</summary>
    public static string With(string said, string? more)
    {
        ArgumentNullException.ThrowIfNull(said);
        return string.IsNullOrEmpty(more) ? said : said.Length == 0 ? more : $"{said} {more}";
    }
}
