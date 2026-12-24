using System.Text.Json;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>GOD-124: Setup sees what the model shows, before any check. The worker's <c>model_shows</c> answer is read
/// (<see cref="ModelShown"/>) and each building checklist line it shows (or may show) one of is never stated none by
/// "None of the others" (GOD-83: a stair through a floor; GOD-86: a level below the rooms with none on it; GOD-85: a
/// lodging use); until the pass answers, or when it can't, "None of the others" covers no line (Ben's decision 1). The
/// architect may still answer any line by hand (decision 5). Expected values typed from the issues, never from the code
/// under test.</summary>
public sealed class ModelPassTests
{
    private static RevitModel Model(Dictionary<Guid, MarkValue>? project = null) =>
        new() { Document = "x.rvt", Marked = [], ProjectMarks = TestPlaces.Placed(project), ProjectAddress = TestPlaces.IthacaAddress };

    private static SetupScreen Screen(ModelPass? pass, SetupDraft? draft = null, RevitModel? model = null) =>
        SetupScreen.Build(model ?? Model(), [], null, draft, pass: pass);

    private static ModelShown Shown(string json) => ModelShown.Read(JsonDocument.Parse(json).RootElement)!;

    private const string StairThroughAFloor = """
        {"shown": {"features": {"shafts_or_floor_openings": {"sure": false, "words": "stair Stair A runs from Level 1 to Level 2, in room Hall, which no door marked an exit enclosure opens into: the floor it reaches needs an opening"}},
                   "levels_below_rooms": [], "stairs_through_floors": [], "levels": []}}
        """;

    private const string LevelBelowRooms = """
        {"shown": {"features": {}, "basement_shown": {"level": "Level B1", "elevation": -9.0, "rooms": 0, "what": "Level B1 (-9 ft) is below the lowest floor of rooms (0 ft) and has no room drawn: a basement may stand there"},
                   "levels_below_rooms": [], "stairs_through_floors": [], "levels": [{"id": "B1", "name": "Level B1", "elevation": -9.0, "rooms": 0}, {"id": "L1", "name": "Level 1", "elevation": 0.0, "rooms": 4}]}}
        """;

    private const string Lodging = """
        {"shown": {"features": {"special_rooms_or_uses": {"sure": true, "words": "the building's stated use, Bed-and-breakfast inn, is a hotel, motel or lodging house (907.2.11.8)"}},
                   "levels_below_rooms": [], "stairs_through_floors": [], "levels": []}}
        """;

    [Fact]
    public void A_stair_through_a_floor_keeps_shafts_or_floor_openings_from_none_of_the_others()
    {
        var items = BuildingChecklist.Items(Screen(new(ModelPassState.Read, Shown(StairThroughAFloor))));
        var shafts = items.Single(i => i.Mark == Marks.ShaftsOrFloorOpenings);
        Assert.StartsWith("The model may show one: stair Stair A runs from Level 1 to Level 2", shafts.Shows);
        Assert.DoesNotContain(BuildingChecklist.NoneOfTheOthersChoices(items, null), x => x.Mark == Marks.ShaftsOrFloorOpenings);
        // the other blank lines are covered as before
        Assert.Contains((Marks.ElevatorsOrLifts, "No"), BuildingChecklist.NoneOfTheOthersChoices(items, null));
    }

    /// <summary>Merge review of #607 with #611: the model scan's sure "none found" (no Shaft Opening drawn) beside the
    /// pass's "The model may show one" (a stair through a floor) is never filed under "Not found in model", nor said on
    /// the line: the line says only what the pass shows. Fails on revert (FoldsAsNotFound ignoring Shows: Shafts in the
    /// fold; LineWords keeping the hint: the line says both).</summary>
    [Fact]
    public void A_line_the_pass_shows_is_never_said_not_found_in_the_model()
    {
        var scanned = Model() with { Drawn = [] };                   // the model scanned, no shaft opening drawn
        var before = BuildingChecklist.Items(Screen(new(ModelPassState.Read, Shown("""{"shown": {"features": {}}}""")), model: scanned));
        var sure = before.Single(i => i.Mark == Marks.ShaftsOrFloorOpenings);
        Assert.True(BuildingChecklist.SureNoneFound(sure.Hint));      // the scan's sure "none found"
        Assert.Contains(BuildingChecklist.NotFound(before, null), i => i.Mark == Marks.ShaftsOrFloorOpenings);
        var items = BuildingChecklist.Items(Screen(new(ModelPassState.Read, Shown(StairThroughAFloor)), model: scanned));
        var shafts = items.Single(i => i.Mark == Marks.ShaftsOrFloorOpenings);
        Assert.True(BuildingChecklist.SureNoneFound(shafts.Hint));
        Assert.StartsWith("The model may show one: stair Stair A", shafts.Shows);
        Assert.DoesNotContain(BuildingChecklist.NotFound(items, null), i => i.Mark == Marks.ShaftsOrFloorOpenings);
        Assert.Null(ChecklistFromModel.LineWords(shafts, null));       // only the pass's words, never "none found" too
        // answered by hand, the line still never says both
        var draft = new SetupDraft();
        draft.Choose(Marks.ShaftsOrFloorOpenings, "No");
        Assert.DoesNotContain(BuildingChecklist.NotFound(items, draft), i => i.Mark == Marks.ShaftsOrFloorOpenings);
        Assert.Null(ChecklistFromModel.LineWords(shafts, draft));
    }

    [Fact]
    public void A_level_below_the_rooms_keeps_basements_from_none_of_the_others()
    {
        var shown = Shown(LevelBelowRooms);
        Assert.Equal(("Level B1", -9.0, 0), (shown.Basement!.Level, shown.Basement.Elevation, shown.Basement.Rooms));
        Assert.Equal([("Level B1", -9.0, 0), ("Level 1", 0.0, 4)], shown.Levels);
        var items = BuildingChecklist.Items(Screen(new(ModelPassState.Read, shown)));
        Assert.Equal("The model may show one: Level B1 (-9 ft) is below the lowest floor of rooms (0 ft) and has no room drawn: a basement may stand there. Answer it.",
                     items.Single(i => i.Mark == Marks.NoBasements).Shows);
        Assert.DoesNotContain(BuildingChecklist.NoneOfTheOthersChoices(items, null), x => x.Mark == Marks.NoBasements);
    }

    [Fact]
    public void A_lodging_use_keeps_special_rooms_or_uses_from_none_of_the_others()
    {
        var items = BuildingChecklist.Items(Screen(new(ModelPassState.Read, Shown(Lodging))));
        Assert.StartsWith("The model shows one: the building's stated use, Bed-and-breakfast inn", items.Single(i => i.Mark == Marks.SpecialRoomsOrUses).Shows);
        Assert.DoesNotContain(BuildingChecklist.NoneOfTheOthersChoices(items, null), x => x.Mark == Marks.SpecialRoomsOrUses);
    }

    [Fact]
    public void A_shown_line_may_still_be_answered_No_by_hand()
    {
        var draft = new SetupDraft();
        draft.Choose(Marks.ShaftsOrFloorOpenings, "No");            // the architect's deliberate answer (decision 5)
        var s = Screen(new(ModelPassState.Read, Shown(StairThroughAFloor)), draft);
        var (writes, problems) = draft.Writes(s.Fields);
        Assert.Empty(problems);
        Assert.Contains(writes, w => w.Mark == Marks.ShaftsOrFloorOpenings && w.Value.Integer == 0);
    }

    [Theory]
    [InlineData(ModelPassState.Reading, "Reading what the model shows")]
    [InlineData(ModelPassState.Unread, "Gordium couldn't read what the model shows")]
    public void Until_the_pass_answers_none_of_the_others_covers_no_line(ModelPassState state, string said)
    {
        var pass = new ModelPass(state, Why: state == ModelPassState.Unread ? "the checker is older than this add-in" : null);
        var items = BuildingChecklist.Items(Screen(pass));
        Assert.NotEmpty(BuildingChecklist.Blank(items, null));
        Assert.Empty(BuildingChecklist.Coverable(items, null));
        Assert.Empty(BuildingChecklist.NoneOfTheOthersChoices(items, null));
        Assert.StartsWith(said, pass.NoneWaitsWords);
        Assert.Null(new ModelPass(ModelPassState.Read, Shown(Lodging)).NoneWaitsWords);
    }

    [Fact]
    public void An_answer_that_cant_be_read_is_no_answer_never_a_none()
    {
        Assert.Null(ModelShown.Read(JsonDocument.Parse("""{"shown": {"levels": []}}""").RootElement));
        Assert.Null(ModelShown.Read(JsonDocument.Parse("""{"other": 1}""").RootElement));
        // a feature whose words can't be read stays a maybe on its line
        var odd = Shown("""{"shown": {"features": {"smoke_barriers": 3}}}""");
        Assert.False(odd.Features["smoke_barriers"].Sure);
        var items = BuildingChecklist.Items(Screen(new(ModelPassState.Read, odd)));
        Assert.DoesNotContain(BuildingChecklist.NoneOfTheOthersChoices(items, null), x => x.Mark == Marks.SmokeBarriers);
    }

    [Fact]
    public void The_pass_readings_of_none_stand_over_the_last_checks()
    {
        var fresh = Shown("""{"shown": {"features": {}, "none_readings": {"ramp": "no Ramp element and every floor flat"}}}""");
        var stale = new Dictionary<Guid, string> { [Marks.NoBasements.Guid] = "read at the last check" };
        var all = Model(new() { [Marks.AllStairs.Guid] = new(true, Integer: 1) });
        var s = SetupScreen.Build(all, [], null, null, noneReadings: stale, pass: ModelPass.Answered(fresh, all, "read"), readingsContext: "read");
        Assert.Equal([Marks.NoRamps.Guid], s.NoneReadings.Keys);
        // while reading (or when it couldn't), the last check's are of a model that may have changed: none offered
        Assert.Empty(SetupScreen.Build(Model(), [], null, null, noneReadings: stale, pass: ModelPass.Started).NoneReadings);
        Assert.Empty(SetupScreen.Build(Model(), [], null, null, noneReadings: stale, pass: new(ModelPassState.Unread)).NoneReadings);
        // with no pass asked (a screen made outside the pane), as before
        Assert.Equal([Marks.NoBasements.Guid], SetupScreen.Build(Model(), [], null, null, noneReadings: stale).NoneReadings.Keys);
    }

    private const string EveryReading = """
        {"shown": {"features": {}, "none_readings": {"basement": "the lowest floor of rooms is above the ground read outside 3 openings",
                   "ramp": "every room's floor is flat", "alternating_tread_device": "each flight is a stairway",
                   "ships_ladder": "each flight is a stairway"}}}
        """;

    private static RevitModel AllStairsAndGround() => Model(new()
    {
        [Marks.AllStairs.Guid] = new(true, Integer: 1), [Marks.NoStairs.Guid] = new(true, Integer: 0),
        [Marks.ToposolidFinished.Guid] = new(true, Integer: 1),
    });

    private static IReadOnlyCollection<Guid> Offered(RevitModel model, SetupDraft? draft, string? contextNow = "read", string? contextRead = "read") =>
        SetupScreen.Build(model, [], null, draft, pass: ModelPass.Answered(Shown(EveryReading), model, contextRead), readingsContext: contextNow)
                   .NoneReadings.Keys.ToList();

    /// <summary>Review of #607's merge (P1): the pass's readings were offered as the worker sent them, so with These are
    /// all the stairs set to No in the form (not saved) the card still offered no ramps, no alternating tread devices and
    /// no ship's ladders, one click from setting 1011.14, 1011.15 and the ramp rules aside (#572's fix lost). The pass
    /// reads none of the answers they rest on (DraftFacts.Read), so they are held and offered by the check's own rules
    /// (NoneReadings.Kinds' RestsOn).</summary>
    [Fact]
    public void The_pass_readings_rest_on_these_are_all_the_stairs_as_the_form_holds_it()
    {
        var model = AllStairsAndGround();
        var ramps = new[] { Marks.NoRamps.Guid, Marks.NoAlternatingTreadDevices.Guid, Marks.NoShipLadders.Guid };
        Assert.Superset(ramps.ToHashSet(), Offered(model, null).ToHashSet());
        Assert.Superset(ramps.ToHashSet(), Offered(model, new SetupDraft()).ToHashSet());
        var no = new SetupDraft();
        no.Choose(Marks.AllStairs, "No");
        Assert.Equal([Marks.NoBasements.Guid], Offered(model, no));
        var blank = new SetupDraft();
        blank.Choose(Marks.AllStairs, "");
        Assert.DoesNotContain(Marks.NoRamps.Guid, Offered(model, blank));
    }

    [Fact]
    public void The_pass_readings_rest_on_no_stairs_and_on_the_toposolid_taken_as_finished_ground()
    {
        var model = AllStairsAndGround();
        Assert.Contains(Marks.NoBasements.Guid, Offered(model, null));
        var noStairs = new SetupDraft();
        noStairs.Choose(Marks.NoStairs, "Yes");
        Assert.Empty(Offered(model, noStairs));                 // the basement's too: it reads the stairs' feet
        var notGround = new SetupDraft();
        notGround.Choose(Marks.ToposolidFinished, "No");
        var offered = Offered(model, notGround);
        Assert.DoesNotContain(Marks.NoBasements.Guid, offered);  // the ground at the openings is read from that Toposolid
        Assert.Contains(Marks.NoRamps.Guid, offered);            // the stairs' readings don't rest on it
    }

    [Fact]
    public void The_pass_readings_are_offered_only_in_the_context_they_were_read_in_never_where_it_is_unknown()
    {
        var model = AllStairsAndGround();
        Assert.NotEmpty(Offered(model, null));
        Assert.Empty(Offered(model, null, contextNow: null));                       // workshared or links now
        Assert.Empty(Offered(model, null, contextNow: null, contextRead: null));    // and when read: never offered
        Assert.Empty(Offered(model, null, contextNow: "read", contextRead: null));
        Assert.Empty(Offered(model, null, contextNow: "a design option switched"));
        // a pass read with nothing held (made by hand, not answered): none offered, never the raw words
        Assert.Empty(SetupScreen.Build(model, [], null, null, pass: new(ModelPassState.Read, Shown(EveryReading)), readingsContext: "read").NoneReadings);
    }

    [Fact]
    public void The_workers_own_answer_on_the_twelve_unit_with_its_enclosure_marks_taken_off_is_read_on_the_card()
    {
        // the real worker's model_shows on the twelve-unit sample, its exit enclosure marks taken off: all four runs
        // arriving at Level 2 and Level 3 are stairs through a floor, so Shafts or floor openings is the architect's
        var json = Env.RunCode("""
            import json, sys
            from design_checker.__main__ import answer
            r = json.load(open("test_data/test_sites/new_york/ithaca_city/twelve_unit_apartment/revit_check_site_request.json", encoding="utf-8"))
            for d in r["interior"]["doors"]:
                d.pop("exit_kind", None) if d.get("exit_kind") == "exit_enclosure" else None
            a = answer({"id": 1, "cmd": "model_shows", "protocol": "1.5", "interior": r["interior"], "facts": r["facts"]})
            sys.stdout.write(json.dumps(a["result"]))
            """);
        var shown = ModelShown.Read(JsonDocument.Parse(json).RootElement)!;
        Assert.False(shown.Features["shafts_or_floor_openings"].Sure);
        Assert.Equal(["Level 1", "Level 2", "Level 3", "Roof"], shown.Levels.Select(l => l.Name));
        var items = BuildingChecklist.Items(Screen(new(ModelPassState.Read, shown)));
        Assert.DoesNotContain(BuildingChecklist.NoneOfTheOthersChoices(items, null), x => x.Mark == Marks.ShaftsOrFloorOpenings);
    }

    // ---- review round 1 ----------------------------------------------------------------------------------------------

    [Fact]
    public void The_pass_reads_the_facts_as_the_form_holds_them_a_use_not_saved_included()
    {
        var model = Model(new() { [Marks.Use.Guid] = new(true, Text: "multiple_family") });
        var chosen = new Dictionary<Guid, string>
        {
            [Marks.Use.Guid] = "bed_and_breakfast_inn", [Marks.EgressBalconyIncrease.Guid] = "Yes", [Marks.DwellingUnits.Guid] = "",
            [Marks.RoomsLetForProfit.Guid] = "3", [Marks.ShaftsOrFloorOpenings.Guid] = "No",
        };
        var over = DraftFacts.Over(model, chosen);
        Assert.Equal("bed_and_breakfast_inn", Marks.Text(over.ProjectMarks[Marks.Use.Guid]));
        Assert.Equal(1, over.ProjectMarks[Marks.EgressBalconyIncrease.Guid].Integer);
        Assert.Equal(3, over.ProjectMarks[Marks.RoomsLetForProfit.Guid].Integer);
        Assert.False(over.ProjectMarks[Marks.DwellingUnits.Guid].HasValue);       // left blank: not stated
        // a checklist line's own answer is no fact the pass reads: its tick asks nothing again (2b review round 2)
        Assert.DoesNotContain(Marks.ShaftsOrFloorOpenings, DraftFacts.Read);
        Assert.False(over.ProjectMarks.ContainsKey(Marks.ShaftsOrFloorOpenings.Guid));
        Assert.Equal(DraftFacts.Key(chosen), DraftFacts.Key(new Dictionary<Guid, string>(chosen) { [Marks.ShaftsOrFloorOpenings.Guid] = "Yes" }));
        var (_, facts) = ProjectCheck.ModelShowsRequest(over);
        Assert.Equal("bed_and_breakfast_inn", facts["use"]!.GetValue<string>());
        // the answer is for these choices: another choice asks again
        Assert.NotEqual(DraftFacts.Key(chosen), DraftFacts.Key(new Dictionary<Guid, string> { [Marks.Use.Guid] = "hotel_motel" }));
        Assert.Same(model, DraftFacts.Over(model, null));
    }

    [Fact]
    public void A_none_of_the_others_ticked_before_the_model_showed_one_is_taken_back_from_that_line_only()
    {
        var draft = new SetupDraft();
        var items = BuildingChecklist.Items(Screen(new(ModelPassState.Read, new ModelShown())));
        draft.StateNoneOfTheOthers(BuildingChecklist.NoneOfTheOthersChoices(items, draft));
        Assert.Equal("No", draft.Chosen(Marks.ShaftsOrFloorOpenings));
        // read again: the model now shows a stair through a floor
        var now = BuildingChecklist.Items(Screen(new(ModelPassState.Read, Shown(StairThroughAFloor)), draft));
        Assert.True(draft.TakeBackNoneOfTheOthers(now.Where(i => i.Shows is not null).Select(i => i.Mark.Guid)));
        Assert.Null(draft.Chosen(Marks.ShaftsOrFloorOpenings));
        Assert.Equal("No", draft.Chosen(Marks.ElevatorsOrLifts));                 // the other lines keep the statement
        // a line the architect answered themself is never taken back
        draft.Choose(Marks.SmokeBarriers, "No");
        Assert.False(draft.TakeBackNoneOfTheOthers([Marks.SmokeBarriers.Guid]) && draft.Chosen(Marks.SmokeBarriers) is null);
    }

    // ---- review round 3 ----------------------------------------------------------------------------------------------

    [Fact]
    public void Save_never_writes_a_none_of_the_others_before_the_pass_has_read_the_model_as_it_is()
    {
        var model = Model();
        var draft = new SetupDraft();
        draft.StateNoneOfTheOthers(BuildingChecklist.NoneOfTheOthersChoices(
            BuildingChecklist.Items(Screen(new(ModelPassState.Read, new ModelShown()), model: model)), draft));
        Assert.Equal("No", draft.Chosen(Marks.ShaftsOrFloorOpenings));
        // the model edited (a stair drawn): the pass reads again, and Save is clicked before it answers
        var reading = Screen(ModelPass.Started, draft, model);
        var (writes, problems) = SetupFacts.SaveWrites(model, draft, reading);
        Assert.DoesNotContain(writes, w => w.Mark == Marks.ShaftsOrFloorOpenings || w.Mark == Marks.ElevatorsOrLifts);
        Assert.Contains(problems, p => p.StartsWith("“None of the others” wasn't saved", StringComparison.Ordinal));
        Assert.Null(draft.Chosen(Marks.ShaftsOrFloorOpenings));
    }

    [Fact]
    public void Save_keeps_a_none_of_the_others_only_on_lines_the_pass_shows_none_of()
    {
        var model = Model();
        var draft = new SetupDraft();
        draft.StateNoneOfTheOthers(BuildingChecklist.NoneOfTheOthersChoices(
            BuildingChecklist.Items(Screen(new(ModelPassState.Read, new ModelShown()), model: model)), draft));
        var now = Screen(new(ModelPassState.Read, Shown(StairThroughAFloor)), draft, model);
        var (writes, problems) = SetupFacts.SaveWrites(model, draft, now);
        Assert.DoesNotContain(writes, w => w.Mark == Marks.ShaftsOrFloorOpenings);
        Assert.Contains(writes, w => w.Mark == Marks.ElevatorsOrLifts && w.Value.Integer == 0);
        Assert.Single(problems);
    }

    // ---- review round 4 ----------------------------------------------------------------------------------------------

    [Fact]
    public void A_shown_line_off_the_card_still_keeps_no_none_from_before()
    {
        var model = Model();
        var draft = new SetupDraft();
        draft.StateNoneOfTheOthers(BuildingChecklist.NoneOfTheOthersChoices(
            BuildingChecklist.Items(Screen(new(ModelPassState.Read, new ModelShown()), model: model)), draft));
        // the line is folded off the card (its check set turned off) when the model comes to show one on it
        var now = SetupScreen.Build(model, [], null, draft, offTopic: new HashSet<string> { "shafts_or_floor_openings" },
                                    pass: new(ModelPassState.Read, Shown(StairThroughAFloor)));
        Assert.DoesNotContain(BuildingChecklist.Items(now), i => i.Mark == Marks.ShaftsOrFloorOpenings);
        Assert.Contains(Marks.ShaftsOrFloorOpenings.Guid, BuildingChecklist.ShownMarks(now));
        var (writes, _) = SetupFacts.SaveWrites(model, draft, now);
        Assert.DoesNotContain(writes, w => w.Mark == Marks.ShaftsOrFloorOpenings);
    }

    [Fact]
    public void A_read_that_failed_says_answer_each_line()
    {
        var model = Model();
        var draft = new SetupDraft();
        draft.StateNoneOfTheOthers(BuildingChecklist.NoneOfTheOthersChoices(
            BuildingChecklist.Items(Screen(new(ModelPassState.Read, new ModelShown()), model: model)), draft));
        var (_, problems) = SetupFacts.SaveWrites(model, draft, Screen(new(ModelPassState.Unread, Why: "x"), draft, model));
        Assert.Equal(["“None of the others” wasn't saved: Gordium couldn't read what the model shows. Answer each line."], problems);
    }

    [Fact]
    public void The_workers_ramp_reading_is_said_on_the_no_ramps_tick_and_never_stated_none()
    {
        var shown = Shown("""{"shown": {"features": {"building_has_ramps": {"sure": true, "words": "the model draws 1 ramp"}}}}""");
        var s = Screen(new(ModelPassState.Read, shown));
        Assert.StartsWith("The model shows one: the model draws 1 ramp", BuildingChecklist.Items(s).Single(i => i.Mark == Marks.NoRamps).Shows);
        Assert.Contains(Marks.NoRamps.Guid, BuildingChecklist.ShownMarks(s));
        Assert.DoesNotContain(BuildingChecklist.NoneOfTheOthersChoices(BuildingChecklist.Items(s), null), x => x.Mark == Marks.NoRamps);
    }

    // ---- #607 review (orchestrator's cold review, head 89173fa22) ---------------------------------------------------

    /// <summary>Finding 1: a "None of the others" ticked while Elevators read none, then a linked model unloaded, so the
    /// add-in's own read can't be sure of the line ("none found in what Gordium could read"): Save writes no No there
    /// (features_drawn sends only what is drawn, so the checker would never learn of the gap) and says so.</summary>
    [Fact]
    public void Save_writes_no_none_over_a_line_the_read_now_cant_be_sure_of()
    {
        var model = Model() with { Phases = ["p1", "p2"], PhaseChecked = "p2", Drawn = [] };      // the features read, none drawn
        var draft = new SetupDraft();
        draft.StateNoneOfTheOthers(BuildingChecklist.NoneOfTheOthersChoices(
            BuildingChecklist.Items(Screen(new(ModelPassState.Read, new ModelShown()), model: model)), draft));
        Assert.Contains(Marks.ElevatorsOrLifts.Guid, draft.NoneOfTheOthersMarks!);
        var unloaded = model with { DrawnGaps = [new(null, "linked model \"Core.rvt\" isn't loaded, so what it draws isn't read")] };
        var now = Screen(new(ModelPassState.Read, new ModelShown()), draft, unloaded);
        Assert.True(now.Drawn[Marks.ElevatorsOrLifts.Guid].Unsure);
        Assert.Contains(Marks.ElevatorsOrLifts.Guid, BuildingChecklist.ShownMarks(now));
        var (writes, problems) = SetupFacts.SaveWrites(unloaded, draft, now);
        Assert.DoesNotContain(writes, w => w.Mark == Marks.ElevatorsOrLifts);
        Assert.Equal(["“None of the others” wasn't saved on the lines the model now shows one of: answer them."], problems);
    }

    /// <summary>Finding 2: the pass is read again when what Revit changes with no edit counted (a design option, phases,
    /// worksets, a link's status) differs from when it last looked, and on each opening of a project with links or
    /// workshared; never on the first look, nor when nothing changed.</summary>
    [Fact]
    public void The_pass_is_read_again_when_whats_settled_changed_or_a_project_with_links_opens()
    {
        Assert.False(PassKept.ReadAgain(null, "option 1|phases 2", openedUnreported: false));     // first look: nothing held
        Assert.False(PassKept.ReadAgain("option 1|phases 2", "option 1|phases 2", openedUnreported: false));
        Assert.True(PassKept.ReadAgain("option 1|phases 2", "option 7|phases 2", openedUnreported: false));
        Assert.True(PassKept.ReadAgain("option 1|phases 2", "option 1|phases 2", openedUnreported: true));
        Assert.True(PassKept.ReadAgain(null, "option 1|phases 2", openedUnreported: true));
    }

    /// <summary>Finding 2, where it is used (review of the fix: the rule alone pinned, its calls weren't): the form's read
    /// settles before the pass begins, Show and Resume read as an opening, Save settles before the screen it saves from
    /// is built, and only an opening reads a project with links or workshared again. These calls need Revit, so their
    /// code is checked here and live in the Revit eval.</summary>
    [Fact]
    public void The_forms_read_its_opening_and_save_each_settle_the_pass()
    {
        string Addin(string f) => File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", f))
            .Replace("\r\n", "\n", StringComparison.Ordinal);
        var flow = Addin("SetupFlow.cs");
        var read = flow[flow.IndexOf("private static SetupScreen Read(Document doc, bool opening = false)", StringComparison.Ordinal)..];
        Assert.True(read.IndexOf("SetupPass.Settle(doc, opening);", StringComparison.Ordinal) is var s and >= 0
                    && s < read.IndexOf("SetupPass.Begin(doc);", StringComparison.Ordinal));
        Assert.Contains("screen ??= Read(doc, opening: true);", flow, StringComparison.Ordinal);
        Assert.Contains("if (screen is not null && SetupPass.Settle(doc, opening: true))", flow, StringComparison.Ordinal);
        // the tab clicked again: the pass settled on opening, and #622's "resume" timing kind, both kept by the merge
        Assert.Contains("ShowKept(ui, doc, Read(doc, opening: true), _notice, \"resume\");", flow, StringComparison.Ordinal);
        var save = flow[flow.IndexOf("private static void SaveAndCheck()", StringComparison.Ordinal)..];
        Assert.True(save.IndexOf("SetupPass.Settle(now, opening: false);", StringComparison.Ordinal) is var at and >= 0
                    && at < save.IndexOf("SetupFacts.SaveWrites(_model!, Draft, Screen())", StringComparison.Ordinal));
        Assert.Contains("PassKept.ReadAgain(SettledAt.GetValueOrDefault(key), now, opening && (doc.IsWorkshared || CheckRead.HasLinks(doc)))",
                        Addin("SetupPass.cs"), StringComparison.Ordinal);
    }
}
