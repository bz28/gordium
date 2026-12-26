using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Setup's existing-building facts (GOD-81, GOD-59): the alteration level asked only under the work area method,
/// a held one kept in view saying it isn't used (never cleared by the form); More facts' Existing building work topic
/// first for existing work, last (or not drawn while empty) for a new building; Save warning, never refusing, where New
/// building sits beside facts only existing work has.</summary>
public sealed class ExistingWorkFactsTests
{
    private static RevitModel Model(Dictionary<Guid, MarkValue>? project = null) =>
        new() { Document = "x.rvt", Marked = [], ProjectMarks = TestPlaces.Placed(project), ProjectAddress = TestPlaces.IthacaAddress };

    private static SetupScreen Screen(RevitModel model, SetupDraft draft) => SetupScreen.Build(model, [], null, draft);

    private static MarkValue Text(string t) => new(true, Text: t);

    private static IReadOnlyList<MoreFact> Items(RevitModel model, SetupDraft draft) => MoreFacts.Items(Screen(model, draft), draft);

    private static MoreFact? LevelItem(RevitModel model, SetupDraft draft) =>
        Items(model, draft).SingleOrDefault(i => i.Field.Mark == Marks.AlterationLevel);

    /// <summary>GOD-81: no method, or another than Work area, and nothing held: the level isn't asked. Fails on main
    /// (the level was always listed).</summary>
    [Fact]
    public void The_alteration_level_is_asked_only_under_the_work_area_method()
    {
        var draft = new SetupDraft();
        Assert.Null(LevelItem(Model(), draft));
        foreach (var method in new[] { "Prescriptive", "Performance" })
        {
            Assert.Null(LevelItem(Model(new() { [Marks.ExistingBuildingMethod.Guid] = Text(method) }), new SetupDraft()));
            var chosen = new SetupDraft();
            chosen.Choose(Marks.ExistingBuildingMethod, method);
            Assert.Null(LevelItem(Model(new() { [Marks.ExistingBuildingMethod.Guid] = Text("Work area") }), chosen));
        }
        // the work area method, held or chosen in the form: asked, with nothing said under it
        var held = LevelItem(Model(new() { [Marks.ExistingBuildingMethod.Guid] = Text("Work area") }), new SetupDraft());
        Assert.NotNull(held);
        Assert.Null(held!.Note);
        var picked = new SetupDraft();
        picked.Choose(Marks.ExistingBuildingMethod, "Work area");
        Assert.NotNull(LevelItem(Model(), picked));
        Assert.Equal(LevelShow.Asked, ExistingWorkFacts.Level(Screen(Model(), picked), picked));
        // its menu offers to clear it (Not stated), as the method's does
        var level = Screen(Model(), picked).Fields.Single(f => f.Mark == Marks.AlterationLevel);
        Assert.Contains(level.Choices, c => c.Value == SetupFacts.LeaveBlank);
        Assert.Contains(Screen(Model(), picked).Fields.Single(f => f.Mark == Marks.ExistingBuildingMethod).Choices,
                        c => c.Value == SetupFacts.LeaveBlank);
    }

    /// <summary>GOD-81: a level held (saved or chosen) under another method, or none, stays in view saying it isn't used
    /// and how to clear it; Save never clears it unasked; "Not stated" chosen clears a saved one on Save, said so.
    /// Switching back to Work area shows the level chosen before. Fails on main (no words, no way to clear).</summary>
    [Fact]
    public void A_level_held_under_another_method_stays_saying_it_is_not_used_and_is_never_cleared_unasked()
    {
        var model = Model(new()
        {
            [Marks.ExistingBuildingMethod.Guid] = Text("Prescriptive"), [Marks.AlterationLevel.Guid] = Text("Level 2"),
        });
        var draft = new SetupDraft();
        var item = LevelItem(model, draft);
        Assert.NotNull(item);
        Assert.Equal(ExistingWorkFacts.NotUsedWords, item!.Note);
        Assert.Contains("Not used unless the method is Work area: clear it", item.Note, StringComparison.Ordinal);
        // Save with nothing chosen: the level is never written (never cleared by the form)
        var (writes, problems) = SetupFacts.SaveWrites(model, draft, Screen(model, draft));
        Assert.DoesNotContain(writes, w => w.Mark == Marks.AlterationLevel);
        Assert.Empty(problems);
        // "Not stated" chosen: still in view, saying Save clears it; Save writes it blank
        draft.Choose(Marks.AlterationLevel, SetupFacts.LeaveBlank);
        Assert.Equal(ExistingWorkFacts.ClearingWords, LevelItem(model, draft)!.Note);
        (writes, problems) = SetupFacts.SaveWrites(model, draft, Screen(model, draft));
        Assert.Empty(problems);
        Assert.Equal("", Marks.Text(writes.Single(w => w.Mark == Marks.AlterationLevel).Value) ?? "");
        // a level chosen under the work area method, the method then changed: kept in view, said not used; back to Work
        // area, the same level, asked as before (the draft keeps it)
        var blank = Model();
        var chosen = new SetupDraft();
        chosen.Choose(Marks.ExistingBuildingMethod, "Work area");
        chosen.Choose(Marks.AlterationLevel, "Level 3");
        chosen.Choose(Marks.ExistingBuildingMethod, "Performance");
        Assert.Equal(ExistingWorkFacts.NotUsedWords, LevelItem(blank, chosen)!.Note);
        chosen.Choose(Marks.ExistingBuildingMethod, "Work area");
        Assert.Null(LevelItem(blank, chosen)!.Note);
        Assert.Equal("Level 3", chosen.Chosen(Marks.AlterationLevel));
        // the level chosen "Not stated" with nothing saved: nothing to show
        var none = new SetupDraft();
        none.Choose(Marks.AlterationLevel, SetupFacts.LeaveBlank);
        Assert.Null(LevelItem(blank, none));
    }

    /// <summary>GOD-59: existing building work puts its topic first; a new building puts it last, or leaves it out while
    /// none of its facts holds a value (never one holding a value); not stated, the usual order. Fails on main (one
    /// order for every project, and the topic always drawn).</summary>
    [Fact]
    public void More_facts_puts_the_existing_building_topic_first_for_existing_work_and_last_or_away_for_new()
    {
        var existing = new SetupDraft();
        existing.Choose(Marks.ProjectWork, "Existing building work");
        var order = ExistingWorkFacts.TopicOrder(Screen(Model(), existing), existing);
        Assert.Equal(FactTopics.Existing, order[0]);
        Assert.Equal(FactTopics.Order.Count, order.Count);
        Assert.Equal(FactTopics.Existing, FactTopics.Group(Items(Model(), existing), order)[0].Name);
        // held in Revit, the same
        var heldExisting = Model(new() { [Marks.ProjectWork.Guid] = Text("Existing building work") });
        Assert.Equal(FactTopics.Existing, ExistingWorkFacts.TopicOrder(Screen(heldExisting, new SetupDraft()), new SetupDraft())[0]);
        // not stated: the usual order
        Assert.Equal(FactTopics.Order, ExistingWorkFacts.TopicOrder(Screen(Model(), new SetupDraft()), new SetupDraft()));
        Assert.Contains(Items(Model(), new SetupDraft()), i => FactTopics.Of(i.Field.Mark) == FactTopics.Existing);
        // a new building, the topic empty: not drawn, nor counted on the summary line
        var fresh = new SetupDraft();
        fresh.Choose(Marks.ProjectWork, "New building");
        Assert.Equal(FactTopics.Existing, ExistingWorkFacts.TopicOrder(Screen(Model(), fresh), fresh)[^1]);
        Assert.DoesNotContain(Items(Model(), fresh), i => FactTopics.Of(i.Field.Mark) == FactTopics.Existing);
        // (the count, once the list of books is settled: a list the worker couldn't make counts every fact)
        static int Total(string line) => int.Parse(line.Split(' ')[2], System.Globalization.CultureInfo.InvariantCulture);
        var all = Total(SetupSummary.MoreLine(Screen(Model(), new SetupDraft()) with { CodesProblem = "none" }, new SetupDraft()));
        var existingFacts = Screen(Model(), fresh).Fields.Count(f => FactTopics.Of(f.Mark) == FactTopics.Existing && f.Mark != Marks.ProjectWork
                                                                 && f.Mark != Marks.AlterationLevel && !f.Required && f.Problem is null);
        Assert.True(existingFacts > 0);
        Assert.Equal(all - existingFacts, Total(SetupSummary.MoreLine(Screen(Model(), fresh) with { CodesProblem = "none" }, fresh)));
        // a new building beside a saved change of occupancy Yes: the topic drawn, every fact of it, and first, as it
        // blocks the check (GOD-232)
        var kept = Model(new() { [Marks.ProjectWork.Guid] = Text("New building"), [Marks.ChangeOfOccupancy.Guid] = new(true, 1) });
        var items = Items(kept, new SetupDraft());
        var topics = FactTopics.Group(items, ExistingWorkFacts.TopicOrder(Screen(kept, new SetupDraft()), new SetupDraft()));
        Assert.Equal(FactTopics.Existing, topics[0].Name);
        Assert.Contains(topics[0].Facts, f => f.Field.Mark == Marks.ChangeOfOccupancy);
        // a No is a value too: never hidden, and drawn last (a No blocks nothing)
        var no = Model(new() { [Marks.ProjectWork.Guid] = Text("New building"), [Marks.ChangeOfOccupancy.Guid] = new(true, 0) });
        Assert.Contains(Items(no, new SetupDraft()), i => i.Field.Mark == Marks.ChangeOfOccupancy);
        Assert.Equal(FactTopics.Existing, FactTopics.Group(Items(no, new SetupDraft()),
                                                           ExistingWorkFacts.TopicOrder(Screen(no, new SetupDraft()), new SetupDraft()))[^1].Name);
    }

    /// <summary>GOD-59: Save says, without refusing or clearing anything, that facts only existing work has, kept beside
    /// New building, read as a contradiction in the check (design_checker existing_work.WORK_SIGNS). A No, a blank, or
    /// existing building work: nothing said. Fails on main (Save said nothing).</summary>
    [Fact]
    public void Save_warns_when_new_building_sits_beside_existing_work_facts_and_still_saves()
    {
        var model = Model(new()
        {
            [Marks.ProjectWork.Guid] = Text("Existing building work"), [Marks.ExistingBuildingMethod.Guid] = Text("Work area"),
            [Marks.AlterationLevel.Guid] = Text("Level 2"), [Marks.ChangeOfOccupancy.Guid] = new(true, 0),
        });
        var draft = new SetupDraft();
        Assert.Null(ExistingWorkFacts.SaveWarning(Screen(model, draft), draft));
        draft.Choose(Marks.ProjectWork, "New building");
        var screen = Screen(model, draft);
        var warning = ExistingWorkFacts.SaveWarning(screen, draft);
        Assert.NotNull(warning);
        var method = screen.Fields.Single(f => f.Mark == Marks.ExistingBuildingMethod).Label;
        var level = screen.Fields.Single(f => f.Mark == Marks.AlterationLevel).Label;
        Assert.Contains(method, warning, StringComparison.Ordinal);
        Assert.Contains(level, warning, StringComparison.Ordinal);
        Assert.DoesNotContain(screen.Fields.Single(f => f.Mark == Marks.ChangeOfOccupancy).Label, warning, StringComparison.Ordinal);   // a No
        Assert.Contains("contradiction", warning, StringComparison.Ordinal);
        Assert.Contains($"choose Not stated for {level} and {method}", warning, StringComparison.Ordinal);
        // still saved: the warning is no Save problem (which would stop the check), and nothing else is written
        var (writes, problems) = SetupFacts.SaveWrites(model, draft, screen);
        Assert.Empty(problems);
        Assert.Equal([Marks.ProjectWork], writes.Select(w => w.Mark));
        // cleared in the form: nothing said
        var cleared = new SetupDraft();
        cleared.Choose(Marks.ProjectWork, "New building");
        cleared.Choose(Marks.ExistingBuildingMethod, SetupFacts.LeaveBlank);
        cleared.Choose(Marks.AlterationLevel, SetupFacts.LeaveBlank);
        Assert.Null(ExistingWorkFacts.SaveWarning(Screen(model, cleared), cleared));
        // a change of occupancy Yes, or a bed and breakfast, counts; one fact is said as "it"
        var yes = Model(new() { [Marks.ProjectWork.Guid] = Text("New building"), [Marks.BedAndBreakfast.Guid] = new(true, 1) });
        var said = ExistingWorkFacts.SaveWarning(Screen(yes, new SetupDraft()), new SetupDraft());
        Assert.NotNull(said);
        Assert.Contains("choose No for", said, StringComparison.Ordinal);
        Assert.Contains("holds an answer", said, StringComparison.Ordinal);
        // blank work: nothing said (the check asks the question itself)
        var unstated = Model(new() { [Marks.AlterationLevel.Guid] = Text("Level 2") });
        Assert.Null(ExistingWorkFacts.SaveWarning(Screen(unstated, new SetupDraft()), new SetupDraft()));
    }

    /// <summary>GOD-232 (found live on the twelve-unit): Existing building work with a method and a change of occupancy
    /// answered, then switched back to New building: the facts still block the check (existing_work.py WORK_SIGNS), so
    /// the topic is drawn first, where it opens, never last and folded (where only search reached it), each such fact
    /// saying why and how to settle it; nothing cleared. It stays first while a saved one is being cleared in the form
    /// (no jump), and goes back last once nothing blocks. Fails without the fix (the topic last, no line under the facts).</summary>
    [Fact]
    public void Facts_that_block_the_check_beside_new_building_put_their_topic_first_and_say_how_to_settle_them()
    {
        var model = Model(new()
        {
            [Marks.ProjectWork.Guid] = Text("Existing building work"), [Marks.ExistingBuildingMethod.Guid] = Text("Work area"),
            [Marks.ChangeOfOccupancy.Guid] = new(true, 1),
        });
        var draft = new SetupDraft();
        Assert.Equal(FactTopics.Existing, ExistingWorkFacts.TopicOrder(Screen(model, draft), draft)[0]);
        draft.Choose(Marks.ProjectWork, "New building");
        var screen = Screen(model, draft);
        Assert.Equal(FactTopics.Existing, ExistingWorkFacts.TopicOrder(screen, draft)[0]);
        Assert.Equal(FactTopics.Existing, FactTopics.Group(Items(model, draft), ExistingWorkFacts.TopicOrder(screen, draft))[0].Name);
        var method = Items(model, draft).Single(i => i.Field.Mark == Marks.ExistingBuildingMethod);
        var change = Items(model, draft).Single(i => i.Field.Mark == Marks.ChangeOfOccupancy);
        Assert.Equal(string.Format(System.Globalization.CultureInfo.InvariantCulture, ExistingWorkFacts.BesideNewWords, "choose Not stated"), method.Note);
        Assert.Equal(string.Format(System.Globalization.CultureInfo.InvariantCulture, ExistingWorkFacts.BesideNewWords, "choose No"), change.Note);
        Assert.Contains($"{SetupSteps.ProjectWorkLabel} on step 1 says New", method.Note, StringComparison.Ordinal);
        Assert.Contains($"or choose Existing under {SetupSteps.ProjectWorkLabel} on step 1.", method.Note, StringComparison.Ordinal);
        // nothing cleared: Save writes the work alone
        var (writes, problems) = SetupFacts.SaveWrites(model, draft, screen);
        Assert.Empty(problems);
        Assert.Equal([Marks.ProjectWork], writes.Select(w => w.Mark));
        // being settled in the form: still first (no jump), the settled facts' lines gone
        draft.Choose(Marks.ExistingBuildingMethod, SetupFacts.LeaveBlank);
        draft.Choose(Marks.ChangeOfOccupancy, "No");
        Assert.Empty(ExistingWorkFacts.HeldBesideNew(Screen(model, draft), draft));
        Assert.Equal(FactTopics.Existing, ExistingWorkFacts.TopicOrder(Screen(model, draft), draft)[0]);
        Assert.Null(Items(model, draft).Single(i => i.Field.Mark == Marks.ChangeOfOccupancy).Note);
        // saved settled: last again (GOD-59)
        var settled = Model(new()
        {
            [Marks.ProjectWork.Guid] = Text("New building"), [Marks.ChangeOfOccupancy.Guid] = new(true, 0),
        });
        Assert.Equal(FactTopics.Existing, ExistingWorkFacts.TopicOrder(Screen(settled, new SetupDraft()), new SetupDraft())[^1]);
        // review round 1: a fact chosen in the form (nothing saved blocks) raises the topic; another Existing fact still
        // being changed keeps it first (no jump while it is settled); once nothing is left to write, last
        var held = Model(new() { [Marks.ProjectWork.Guid] = Text("New building"), [Marks.ChangeOfOccupancy.Guid] = new(true, 0) });
        var editing = new SetupDraft();
        Assert.Equal(FactTopics.Existing, ExistingWorkFacts.TopicOrder(Screen(held, editing), editing)[^1]);
        var bare = Model(new() { [Marks.ProjectWork.Guid] = Text("New building") });
        editing.Choose(Marks.ChangeOfOccupancy, "Yes");
        Assert.Equal(FactTopics.Existing, ExistingWorkFacts.TopicOrder(Screen(bare, editing), editing)[0]);
        editing.Choose(Marks.ChangeOfOccupancy, "No");                 // blocks nothing, but Save would still write it
        Assert.Empty(ExistingWorkFacts.HeldBesideNew(Screen(bare, editing), editing));
        Assert.Equal(FactTopics.Existing, ExistingWorkFacts.TopicOrder(Screen(bare, editing), editing)[0]);
        editing.Forget(Marks.ChangeOfOccupancy);                       // Save wrote it, or it was taken back
        Assert.Equal(FactTopics.Existing, ExistingWorkFacts.TopicOrder(Screen(bare, editing), editing)[^1]);
        // review round 2: "Not stated" chosen over nothing saved is no change Save writes (so never forgotten by it): the
        // topic goes back last, never held first after Save
        Assert.Equal(FactTopics.Existing, ExistingWorkFacts.TopicOrder(Screen(held, editing), editing)[^1]);
        editing.Choose(Marks.ExistingBuildingMethod, "Prescriptive");
        Assert.Equal(FactTopics.Existing, ExistingWorkFacts.TopicOrder(Screen(held, editing), editing)[0]);
        editing.Choose(Marks.ExistingBuildingMethod, SetupFacts.LeaveBlank);
        Assert.False(editing.Changes(Screen(held, editing).Fields.Single(f => f.Mark == Marks.ExistingBuildingMethod)));
        Assert.Equal(FactTopics.Existing, ExistingWorkFacts.TopicOrder(Screen(held, editing), editing)[^1]);
        // a saved method being cleared: a change, so first until Save
        var clearing = new SetupDraft();
        clearing.Choose(Marks.ExistingBuildingMethod, SetupFacts.LeaveBlank);
        var savedMethod = Model(new() { [Marks.ProjectWork.Guid] = Text("New building"), [Marks.ExistingBuildingMethod.Guid] = Text("Prescriptive") });
        Assert.Equal(FactTopics.Existing, ExistingWorkFacts.TopicOrder(Screen(savedMethod, clearing), clearing)[0]);
        // a No chosen with nothing blocking first: never raised
        var harmless = new SetupDraft();
        harmless.Choose(Marks.ChangeOfOccupancy, "No");
        Assert.Equal(FactTopics.Existing, ExistingWorkFacts.TopicOrder(Screen(held, harmless), harmless)[^1]);
        // the groups typed here, not saved: cleared here
        var typed = new SetupDraft();
        typed.Choose(Marks.PreviousOccupancyGroups, "R-3");
        var newOnly = Model(new() { [Marks.ProjectWork.Guid] = Text("New building") });
        var typedNote = Items(newOnly, typed).Single(i => i.Field.Mark == Marks.PreviousOccupancyGroups).Note;
        Assert.Equal(string.Format(System.Globalization.CultureInfo.InvariantCulture, ExistingWorkFacts.BesideNewWords, "clear it"), typedNote);
        // the groups before a change: saved, settled in Revit's Project Information, as Save's warning says
        var groups = Model(new() { [Marks.ProjectWork.Guid] = Text("New building"), [Marks.PreviousOccupancyGroups.Guid] = Text("R-3") });
        var groupsItem = Items(groups, new SetupDraft()).Single(i => i.Field.Mark == Marks.PreviousOccupancyGroups);
        Assert.Contains(ExistingWorkFacts.GroupsSettleWords, groupsItem.Note, StringComparison.Ordinal);
        Assert.Equal(FactTopics.Existing, ExistingWorkFacts.TopicOrder(Screen(groups, new SetupDraft()), new SetupDraft())[0]);
        // review round 3: a change of occupancy holding a value Gordium can't read is asked with the form's problems,
        // not in the topic, so the topic isn't raised for it (it would rise with no line in it); still warned on Save
        var unread = Model(new() { [Marks.ProjectWork.Guid] = Text("New building"), [Marks.ChangeOfOccupancy.Guid] = new(true, 2) });
        Assert.NotEmpty(ExistingWorkFacts.HeldBesideNew(Screen(unread, new SetupDraft()), new SetupDraft()));
        Assert.Equal(FactTopics.Existing, ExistingWorkFacts.TopicOrder(Screen(unread, new SetupDraft()), new SetupDraft())[^1]);
        // a bed and breakfast alone (under Use): its line says so, the Existing topic isn't moved for it
        var bb = Model(new() { [Marks.ProjectWork.Guid] = Text("New building"), [Marks.BedAndBreakfast.Guid] = new(true, 1) });
        Assert.NotNull(Items(bb, new SetupDraft()).Single(i => i.Field.Mark == Marks.BedAndBreakfast).Note);
        Assert.NotEqual(FactTopics.Existing, ExistingWorkFacts.TopicOrder(Screen(bb, new SetupDraft()), new SetupDraft())[0]);
    }

    /// <summary>Review of GOD-59: the occupant load's increase (BCNYS 1004.5.1, read by occupant_load.py for any
    /// building) is no existing-work fact, so a new building never hides it; the Existing building work topic holds only
    /// the work itself and the facts the check reads as signs of existing work (existing_work.py WORK_SIGNS). Fails
    /// without the fix (it was filed under Existing building work and hidden for a new building).</summary>
    [Fact]
    public void The_occupant_load_increase_is_asked_for_a_new_building_and_the_existing_topic_holds_only_existing_work()
    {
        Assert.Equal(FactTopics.Egress, FactTopics.Of(Marks.OccupantLoadIncreased));
        var fresh = new SetupDraft();
        fresh.Choose(Marks.ProjectWork, "New building");
        Assert.Contains(Items(Model(), fresh), i => i.Field.Mark == Marks.OccupantLoadIncreased);
        var existing = Marks.All.Where(m => FactTopics.Of(m) == FactTopics.Existing && m != Marks.ProjectWork).ToList();
        Assert.NotEmpty(existing);
        Assert.All(existing, m => Assert.Contains(m, ExistingWorkFacts.Signs));
    }

    /// <summary>Review of GOD-59: a yes/no mark holding a value Gordium can't read (no Current, a Problem) is still sent,
    /// and the check reads it as a sign of existing work (it may say Yes): the topic holds a value (never hidden), and
    /// Save warns beside New building; choosing No settles it. Fails without the fix (read as empty: hidden, no warning).</summary>
    [Fact]
    public void A_yes_no_mark_holding_an_unreadable_value_holds_the_topic_and_is_warned_about()
    {
        var model = Model(new() { [Marks.ProjectWork.Guid] = Text("New building"), [Marks.ChangeOfOccupancy.Guid] = new(true, 2) });
        var draft = new SetupDraft();
        var screen = Screen(model, draft);
        var change = screen.Fields.Single(f => f.Mark == Marks.ChangeOfOccupancy);
        Assert.Null(change.Current);
        Assert.NotNull(change.Problem);
        Assert.True(ExistingWorkFacts.ExistingTopicHolds(screen, draft));
        Assert.False(ExistingWorkFacts.Hidden(screen.Fields.Single(f => f.Mark == Marks.ExistingBuildingMethod), screen, draft));
        Assert.Contains(ExistingWorkFacts.HeldBesideNew(screen, draft), f => f.Mark == Marks.ChangeOfOccupancy);
        Assert.Contains(change.Label, ExistingWorkFacts.SaveWarning(screen, draft), StringComparison.Ordinal);
        var no = new SetupDraft();
        no.Choose(Marks.ChangeOfOccupancy, "No");
        Assert.Null(ExistingWorkFacts.SaveWarning(Screen(model, no), no));
    }

    /// <summary>Review of GOD-59: Save's warning says how each fact is settled, as the form can: "Not stated" for the level
    /// and the method, No for a yes/no fact, and the groups before a change unticked (GOD-80: they were
    /// typed, and blank words typed in the form weren't saved). Fails without the fix ("clear them in More facts" for all).</summary>
    [Fact]
    public void Save_warning_says_how_each_existing_work_fact_is_settled()
    {
        var model = Model(new()
        {
            [Marks.ProjectWork.Guid] = Text("New building"), [Marks.ExistingBuildingMethod.Guid] = Text("Work area"),
            [Marks.AlterationLevel.Guid] = Text("Level 2"), [Marks.ChangeOfOccupancy.Guid] = new(true, 1),
            [Marks.BedAndBreakfast.Guid] = new(true, 1), [Marks.PreviousOccupancyGroups.Guid] = Text("R-3"),
        });
        var draft = new SetupDraft();
        var screen = Screen(model, draft);
        string Label(MarkDefinition m) => screen.Fields.Single(f => f.Mark == m).Label;
        var warning = ExistingWorkFacts.SaveWarning(screen, draft)!;
        Assert.Contains($"choose Not stated for {Label(Marks.AlterationLevel)} and {Label(Marks.ExistingBuildingMethod)}", warning, StringComparison.Ordinal);
        Assert.Contains($"choose No for {Label(Marks.ChangeOfOccupancy)} and {Label(Marks.BedAndBreakfast)}", warning, StringComparison.Ordinal);
        Assert.Contains($"untick every group in {Label(Marks.PreviousOccupancyGroups)}", warning, StringComparison.Ordinal);
        Assert.DoesNotContain("in More facts", warning, StringComparison.Ordinal);
        // GOD-80: the groups before a change are ticks now; every one unticked in the form is saved as cleared (not
        // stated), so it is no longer warned about
        var blanked = new SetupDraft();
        blanked.Choose(Marks.PreviousOccupancyGroups, "");
        Assert.DoesNotContain(ExistingWorkFacts.HeldBesideNew(Screen(model, blanked), blanked), f => f.Mark == Marks.PreviousOccupancyGroups);
        Assert.Contains(SetupFacts.SaveWrites(model, blanked, Screen(model, blanked)).Writes,
                        w => w.Mark == Marks.PreviousOccupancyGroups && w.Value.Text == "");
        // what Revit holds that isn't groups ("garage") is never erased by unticking: still held, still warned about
        var typed = Model(new() { [Marks.ProjectWork.Guid] = Text("New building"), [Marks.PreviousOccupancyGroups.Guid] = Text("garage") });
        var untick = new SetupDraft();
        untick.Choose(Marks.PreviousOccupancyGroups, "");
        Assert.Contains(ExistingWorkFacts.HeldBesideNew(Screen(typed, untick), untick), f => f.Mark == Marks.PreviousOccupancyGroups);
        Assert.DoesNotContain(SetupFacts.SaveWrites(typed, untick, Screen(typed, untick)).Writes, w => w.Mark == Marks.PreviousOccupancyGroups);
        // and the warning says the way that works for it: cleared in Revit, never "untick", which does nothing there
        var typedWarning = ExistingWorkFacts.SaveWarning(Screen(typed, untick), untick)!;
        var typedLabel = Screen(typed, untick).Fields.Single(f => f.Mark == Marks.PreviousOccupancyGroups).Label;
        Assert.Contains($"clear {typedLabel} in Revit's Project Information", typedWarning, StringComparison.Ordinal);
        Assert.DoesNotContain($"untick every group in {typedLabel}", typedWarning, StringComparison.Ordinal);
        // groups ticked over those words are written in their place: then unticking is what clears them (review round 2)
        var over = new SetupDraft();
        over.Choose(Marks.PreviousOccupancyGroups, "A-2");
        // (the warning first, as SaveAndCheck works it out before Save writes)
        var overWarning = ExistingWorkFacts.SaveWarning(Screen(typed, over), over)!;
        Assert.Contains($"untick every group in {typedLabel}", overWarning, StringComparison.Ordinal);
        Assert.DoesNotContain($"clear {typedLabel} in Revit's Project Information", overWarning, StringComparison.Ordinal);
        Assert.Contains(SetupFacts.SaveWrites(typed, over, Screen(typed, over)).Writes, w => w.Mark == Marks.PreviousOccupancyGroups && w.Value.Text == "A-2");
    }

    /// <summary>Review of GOD-81: only "Not stated" clears the level on Save; a blank choice writes nothing, so the level is
    /// said not used, never "cleared when you save". The note is drawn in the fold for topics that are off too. Fails
    /// without the fix (a blank said Clearing; the fold drew no note).</summary>
    [Fact]
    public void Only_not_stated_is_said_to_clear_the_level_and_the_off_topic_fold_draws_its_note()
    {
        var model = Model(new()
        {
            [Marks.ExistingBuildingMethod.Guid] = Text("Prescriptive"), [Marks.AlterationLevel.Guid] = Text("Level 2"),
        });
        var draft = new SetupDraft();
        draft.Choose(Marks.AlterationLevel, "");
        var screen = Screen(model, draft);
        Assert.Equal(LevelShow.NotUsed, ExistingWorkFacts.Level(screen, draft));
        Assert.DoesNotContain(SetupFacts.SaveWrites(model, draft, screen).Writes, w => w.Mark == Marks.AlterationLevel);
        var level = screen.Fields.Single(f => f.Mark == Marks.AlterationLevel);
        Assert.Equal(ExistingWorkFacts.NotUsedWords, ExistingWorkFacts.NoteOf(level, screen, draft));
        Assert.Null(ExistingWorkFacts.NoteOf(screen.Fields.Single(f => f.Mark == Marks.ExistingBuildingMethod), screen, draft));
        var step = File.ReadAllText(Path.Combine(Env.Repo, "apps/revit_addin/src/Gordium.Revit.Addin/MoreFactsStep.cs"));
        var fold = step[step.IndexOf("private void OffTopicFacts()", StringComparison.Ordinal)..];
        Assert.Contains("ExistingWorkFacts.NoteOf(f, _screen, _draft)", fold, StringComparison.Ordinal);
        Assert.Contains("line.Tag = MoreNoteLineTag;", fold, StringComparison.Ordinal);
    }

    /// <summary>The Setup flow says Save's warning with what it saved (never as a problem that stops the check), and the
    /// More facts screen draws the project's topic order and the level's note: pinned on the add-in's source, which
    /// can't run here.</summary>
    [Fact]
    public void The_form_says_the_warning_draws_the_order_and_the_note()
    {
        var flow = File.ReadAllText(Path.Combine(Env.Repo, "apps/revit_addin/src/Gordium.Revit.Addin/SetupFlow.cs"));
        Assert.Contains("_saveWarning = ExistingWorkFacts.SaveWarning(Screen(), Draft);", flow, StringComparison.Ordinal);
        Assert.Contains("var said = SaveWords.With(told, warning);", flow, StringComparison.Ordinal);   // the warning after what Save did (SaveWords.With)
        var step = File.ReadAllText(Path.Combine(Env.Repo, "apps/revit_addin/src/Gordium.Revit.Addin/MoreFactsStep.cs"));
        Assert.Contains("foreach (var name in ExistingWorkFacts.TopicOrder(_screen, _draft))", step, StringComparison.Ordinal);
        Assert.Contains("if (i.Note is { } note)", step, StringComparison.Ordinal);
        // the hidden facts left out in one place, the list every part and count of step 4 reads (MoreFacts.Asked, #611's
        // T10, which the summary's count reads too): the off-topic fold takes it, and nothing it holds is hidden
        Assert.Contains("var fields = MoreFacts.Asked(_screen, _draft).OffTopic;", step, StringComparison.Ordinal);
        var fresh = new SetupDraft();
        fresh.Choose(Marks.ProjectWork, "New building");
        var screen = Screen(Model(), fresh);
        var hidden = SetupSteps.MoreFields(screen).Concat(SetupSteps.OffTopicFields(screen))
                               .Where(f => ExistingWorkFacts.Hidden(f, screen, fresh)).Select(f => f.Mark).ToHashSet();
        Assert.NotEmpty(hidden);
        var four = MoreFacts.Asked(screen, fresh);
        Assert.DoesNotContain(four.Fields, f => hidden.Contains(f.Mark));
    }

    /// <summary>Review round 1 of #616 (finding B): Save and check said its warning, then the check's progress line
    /// replaced it at once, so it was never seen. Kept through the check the Save begins (past every progress line and
    /// a redraw's held line), said after the line the check ends on, until the next check begins; never over the
    /// progress line; only while the pane shows the project it was said for (the orchestrator's round on a37647324:
    /// project A's warning came up on project B's Project details). Fails on revert (no notice kept: the results' line
    /// came without it; no project kept: B's line carried A's warning).</summary>
    [Fact]
    public void Save_and_checks_warning_is_said_with_the_checks_results()
    {
        const string warning = "New building or existing work says New building, but Change of occupancy holds an answer.";
        const string a = "project-a", b = "project-b";
        var state = new CheckAgainState();
        string On(string line, string? shown = a) => state.WithNotice(line, shown);
        state.Start();                                                         // Save and check's click: busy at once
        state.Notice(warning, a);                                              // then Save writes, and warns
        state.Running(CheckWords.Reading);
        Assert.Equal(CheckWords.Reading, On(state.Status("Added 3 Gordium marks to this project.")));
        var ended = state.Stop(CheckWords.Reading);
        Assert.Equal($"Added 3 Gordium marks to this project. {warning}", On(ended));
        var results = On(state.Status("Checked 14:32 · no result changed"));  // the results' redraw
        Assert.Equal($"Checked 14:32 · no result changed {warning}", results);
        Assert.True(state.Shows(results, a));
        Assert.Equal(results, On(results));                                    // said once, never twice
        // project B on screen (its Project details after Select or Look up, a project closed): never A's warning
        Assert.Equal("Selected 3.", On("Selected 3.", b));
        Assert.Equal("Selected 3.", On("Selected 3.", null));
        Assert.False(state.Shows(results, b));
        Assert.Equal(results, On(state.Status("Checked 14:32 · no result changed")));    // back on A: said again
        // the results redrawn (a tick, an edit): still said; another project's results, or kept ones shown again: gone
        state.Shown(fresh: false, ended: false);
        Assert.Equal(results, On(state.Status("Checked 14:32 · no result changed")));
        state.Shown(fresh: true, ended: false);
        Assert.Equal("Checked 14:35", On("Checked 14:35"));
        // the next check (Check again, a ribbon Check, another project's), begun either way: the warning gone with it
        // (review round 2 of #616: in the click's order it waited on, and the next check said it again)
        foreach (var queued in new[] { true, false })
        {
            state.Start();
            state.Notice(warning, a);
            state.Running(CheckWords.Reading);
            Assert.Equal(CheckWords.Reading, On(CheckWords.Reading));         // never over the progress line
            state.Stop(CheckWords.Reading);
            state.Shown(fresh: true, ended: true);                             // its own results: kept
            Assert.Equal($"Checked 14:40 {warning}", On("Checked 14:40"));
            if (queued)
                state.Start();
            state.Running(CheckWords.Reading);
            state.Stop(CheckWords.Reading);
            Assert.Equal("Checked 14:45", On("Checked 14:45"));
            Assert.False(state.Shows("Checked 14:45", a));
        }
        // a check that runs by itself after a plain Save (no click made it busy first) keeps it too; none given, or no
        // project to say it for: nothing
        state.Notice(warning, a);
        state.Running(CheckWords.Reading);
        state.Stop(CheckWords.Reading);
        Assert.Equal(warning, On(""));
        state.Notice(null, a);
        Assert.Equal("Checked 14:50", On("Checked 14:50"));
        state.Notice(warning, null);
        Assert.Equal("Checked 14:55", On("Checked 14:55", null));
    }

    /// <summary>The orchestrator's round on #616 at a37647324: a Save that starts no check (the check refused, a problem
    /// or a refused write, the district still to confirm) said the warning in a line trimmed at three lines, and on the
    /// district's path the warning came before "Confirm or change the zoning district to continue." and pushed it out
    /// of view, and the form shown after the line cleared it. Save's words: what Save did, then what stops the check,
    /// then the warning, last, said after the form; and every line holding it gets its room whole, however narrow. Fails on revert (the zone's words after the warning; the line's room from the kept
    /// notice alone).</summary>
    [Fact]
    public void Saves_warning_comes_last_and_whole_when_no_check_runs()
    {
        const string warning = "New building or existing work says New building, but Change of occupancy holds an answer.";
        var said = SaveWords.With(SaveWords.With("Saved 3 (Ctrl+Z undoes it).", ScreenOne.ConfirmZoneFirst), warning);
        Assert.Equal($"Saved 3 (Ctrl+Z undoes it). {ScreenOne.ConfirmZoneFirst} {warning}", said);
        Assert.Equal("Saved 3 (Ctrl+Z undoes it).", SaveWords.With("Saved 3 (Ctrl+Z undoes it).", null));
        Assert.Equal(warning, SaveWords.With("", warning));
        var flow = File.ReadAllText(Path.Combine(Env.Repo, "apps/revit_addin/src/Gordium.Revit.Addin/SetupFlow.cs")).ReplaceLineEndings("\n");
        var written = flow[flow.IndexOf("private static void Written(", StringComparison.Ordinal)..flow.IndexOf("private static void Refreshed(", StringComparison.Ordinal)];
        Assert.Contains("said = SaveWords.With(SaveWords.With(told, ScreenOne.ConfirmZoneFirst), warning);", written, StringComparison.Ordinal);
        Assert.DoesNotContain("said + \" \" + ScreenOne.ConfirmZoneFirst", written, StringComparison.Ordinal);
        Assert.DoesNotContain("ResultsPane.Say(said);", written, StringComparison.Ordinal);       // every one with its room
        Assert.Contains("ResultsPane.Say(said, whole);", written, StringComparison.Ordinal);
        Assert.Contains("ResultsPane.Say(SaveWords.With(refusedCheck, warning), whole);", written, StringComparison.Ordinal);
        var refreshed = flow[flow.IndexOf("private static void Refreshed(", StringComparison.Ordinal)..];
        refreshed = refreshed[..refreshed.IndexOf("\n    }\n", StringComparison.Ordinal)];
        Assert.DoesNotContain("ResultsPane.Say(said);", refreshed, StringComparison.Ordinal);
        Assert.Contains("ResultsPane.Say(SaveWords.With(refused, warning), warning is not null);", refreshed, StringComparison.Ordinal);
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps/revit_addin/src/Gordium.Revit.Addin/ResultsView.cs"));
        // whole, yet bounded: the frame scrolls past WholeLines, which fits the longest warning in the narrowest pane
        // (the orchestrator's round 2 on 556969a: no limit, so a long list of refusals pushed the form off a short dock)
        Assert.Contains("_status.MaxHeight = whole ? double.PositiveInfinity : 3 * lineHeight;", view, StringComparison.Ordinal);
        Assert.Contains("_statusScroll.MaxHeight = whole ? CheckAgainState.WholeLines * lineHeight : double.PositiveInfinity;", view, StringComparison.Ordinal);
        Assert.Contains("_statusScroll.Content = _status;", view, StringComparison.Ordinal);
        Assert.InRange(CheckAgainState.WholeLines, 4, 24);                    // finite: never the whole pane
        var all = Model(new()
        {
            [Marks.ProjectWork.Guid] = Text("New building"), [Marks.ExistingBuildingMethod.Guid] = Text("Work area"),
            [Marks.AlterationLevel.Guid] = Text("Level 2"), [Marks.ChangeOfOccupancy.Guid] = new(true, 1),
            [Marks.BedAndBreakfast.Guid] = new(true, 1), [Marks.PreviousOccupancyGroups.Guid] = Text("R-3"),
        });
        var longest = ExistingWorkFacts.SaveWarning(Screen(all, new SetupDraft()), new SetupDraft())!;
        Assert.Equal(ExistingWorkFacts.Signs.Count, ExistingWorkFacts.HeldBesideNew(Screen(all, new SetupDraft()), new SetupDraft()).Count);
        var line = SaveWords.With(SaveWords.With("Saved as one undo step (Ctrl+Z undoes it).", ScreenOne.ConfirmZoneFirst), longest);
        // each line's last word wrapped whole: a line holds a word fewer, about 10 characters, than its width
        Assert.True(line.Length <= CheckAgainState.WholeLines * (CheckAgainState.NarrowLineChars - 10), $"{line.Length} characters");
        // said again as it is (a check's end, Save's end), the line stays whole (the full-PR round on f26c25d)
        Assert.Contains("whole |= _statusWhole && words.Length > 0 && string.Equals(_status.Text, words, StringComparison.Ordinal);", view, StringComparison.Ordinal);
        // no check sent: the form first, then the line (the form shown anew clears the line said before it)
        var never = written[written.IndexOf("if (SetupGate.NeverSent(screen.Needed))", StringComparison.Ordinal)..];
        never = never[..never.IndexOf("return;", StringComparison.Ordinal)];
        Assert.True(never.IndexOf("ShowKept(ui, doc, screen, null);", StringComparison.Ordinal) < never.IndexOf("ResultsPane.Say(said, whole);", StringComparison.Ordinal));
        Assert.Contains("ResultsPane.Say(said, whole);", never, StringComparison.Ordinal);
        Assert.Contains("internal static void Say(string words, bool whole) => Ui(() => _view?.Say(words, whole));",
                        File.ReadAllText(Path.Combine(Env.Repo, "apps/revit_addin/src/Gordium.Revit.Addin/ResultsPane.cs")), StringComparison.Ordinal);
    }

    /// <summary>The add-in's wiring of <see cref="Save_and_checks_warning_is_said_with_the_checks_results"/> (it builds
    /// only with Revit): Save and check, and a check Save begins by itself, keep the warning for the project saved (a
    /// refused check says it with the refusal); the pane says it only while that project is on screen.</summary>
    [Fact]
    public void The_pane_keeps_saves_warning_through_the_check()
    {
        string Src(string f) => File.ReadAllText(Path.Combine(Env.Repo, "apps/revit_addin/src/Gordium.Revit.Addin", f)).ReplaceLineEndings("\n");
        var flow = Src("SetupFlow.cs");
        var written = flow[flow.IndexOf("private static void Written(", StringComparison.Ordinal)..];
        Assert.Contains("ResultsPane.Notice(warning, Key(doc));\n            if (CheckRun.Start(ui, doc, anyway: !screen.Ready)", written, StringComparison.Ordinal);
        Assert.Contains("Refreshed(ui, doc, said, warning);", written, StringComparison.Ordinal);
        var refreshed = flow[flow.IndexOf("private static void Refreshed(", StringComparison.Ordinal)..];
        Assert.Contains("ResultsPane.Notice(warning, Key(doc));\n            // the form's own project, never whichever is active now\n            if (CheckRun.Start(ui, doc)",
                        refreshed, StringComparison.Ordinal);
        // a write starts clear, a closed project's too: an earlier Save's warning is never said with its words
        Assert.Contains("    {\n        ResultsPane.Notice(null, null);", written, StringComparison.Ordinal);
        Assert.True(written.IndexOf("ResultsPane.Notice(null, null);", StringComparison.Ordinal)
                    < written.IndexOf("The project is closed", StringComparison.Ordinal));
        Assert.Contains("internal static void Notice(string? words, string? project) => Ui(() => _view?.Notice(words, project));", Src("ResultsPane.cs"), StringComparison.Ordinal);
        var view = Src("ResultsView.cs");
        Assert.Contains("internal void Notice(string? words, string? project) => _checkAgainState.Notice(words, project);", view, StringComparison.Ordinal);
        Assert.Contains("private string? ShownKey => _content is { } c ? c.Key ?? c.Project : null;", view, StringComparison.Ordinal);
        // every non-empty line the pane says passes through the notice, for the project on screen
        var say = view[view.IndexOf("    private void Say(string words, bool announce, bool ifChanged = false, bool whole = false)", StringComparison.Ordinal)..];
        say = say[..say.IndexOf("_status.Text = words;", StringComparison.Ordinal)];
        Assert.Contains("var shown = ShownKey;\n        if (words.Length > 0)\n            words = _checkAgainState.WithNotice(words, shown);", say, StringComparison.Ordinal);
        Assert.Contains("_checkAgainState.Shown(fresh, ended);", view, StringComparison.Ordinal);
    }

    /// <summary>The orchestrator's live check of #616 (the twelve-unit): New building saved beside Change of occupancy
    /// Yes, the warning showed after Save and check, but Check again (nothing saved) said nothing while the model still
    /// held the contradiction and the passes stayed gone. Every check's results now say it, read from the model's marks
    /// alone (no draft), while the model holds it, and nothing once it doesn't. Fails on revert (no notice on a check
    /// Save didn't begin).</summary>
    [Fact]
    public void Every_checks_results_say_the_models_new_building_contradiction()
    {
        var held = Model(new() { [Marks.ProjectWork.Guid] = Text("New building"), [Marks.ChangeOfOccupancy.Guid] = new(true, 1) });
        var said = ExistingWorkFacts.SaveWarning(SetupScreen.Build(held, [], null), null);
        Assert.NotNull(said);
        Assert.Contains("New building", said, StringComparison.Ordinal);
        var settled = Model(new() { [Marks.ProjectWork.Guid] = Text("New building"), [Marks.ChangeOfOccupancy.Guid] = new(true, 0) });
        Assert.Null(ExistingWorkFacts.SaveWarning(SetupScreen.Build(settled, [], null), null));
        // the add-in: each check's answer shown says it for its project (as the marks hold it then), or clears it
        var check = File.ReadAllText(Path.Combine(Env.Repo, "apps/revit_addin/src/Gordium.Revit.Addin/CheckProject.cs")).ReplaceLineEndings("\n");
        var notice = check.IndexOf("ResultsPane.Notice(model is not null ? SetupRun.NewButExisting(marks) : null, DocKeys.Of(doc));", StringComparison.Ordinal);
        Assert.True(notice > 0);
        Assert.True(notice < check.IndexOf("ResultsPane.Show(ui, doc, new PanelContent(", notice, StringComparison.Ordinal));
        var flow = File.ReadAllText(Path.Combine(Env.Repo, "apps/revit_addin/src/Gordium.Revit.Addin/SetupFlow.cs")).ReplaceLineEndings("\n");
        var read = flow[flow.IndexOf("internal static string? NewButExisting(Lazy<RevitModel> marks)", StringComparison.Ordinal)..];
        Assert.Contains("return ExistingWorkFacts.SaveWarning(SetupScreen.Build(model, null,", read[..read.IndexOf("\n    }\n", StringComparison.Ordinal)], StringComparison.Ordinal);
    }
}
