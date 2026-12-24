using System.Text.Json;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The building checklist (plan A1, Ben approved 2026-12-15): the building-wide "does it have X?" facts asked
/// once on Setup, with "None of the others". The tests hold its three promises: the statement answers exactly the lines
/// left blank (never one answered, never a fact the card doesn't show), it reaches the check through the same marks and
/// the same request a Properties answer does, and a blank line is never sent (its rules need review, never a pass).
/// Each test fails when its part is taken out.</summary>
public sealed class BuildingChecklistTests
{
    private static RevitModel Model(Dictionary<Guid, MarkValue>? project = null) =>
        new() { Document = "x.rvt", Marked = [], ProjectMarks = TestPlaces.Placed(project), ProjectAddress = TestPlaces.IthacaAddress };

    private static SetupScreen Screen(RevitModel model, SetupDraft? draft = null, IReadOnlySet<string>? settles = null) =>
        SetupScreen.Build(model, [], null, draft, settles: settles);

    /// <summary>The model with the draft's writes made, as Save makes them (one transaction on Project Information).</summary>
    private static RevitModel Saved(RevitModel model, SetupDraft draft)
    {
        var (writes, problems) = draft.Writes(Screen(model, draft).Fields);
        Assert.Empty(problems);
        var marks = new Dictionary<Guid, MarkValue>(model.ProjectMarks);
        foreach (var w in writes)
        {
            Assert.Equal(SetupFacts.ProjectInformation, w.Element);
            marks[w.Mark.Guid] = w.Value;
        }
        return model with { ProjectMarks = marks };
    }

    /// <summary>The building block's key of each checklist fact that feeds one (the "has none" ticks feed has_none).</summary>
    private static string? Key(MarkDefinition m) =>
        m.Feeds.StartsWith("building.", StringComparison.Ordinal) ? m.Feeds["building.".Length..] : null;

    [Fact]
    public void Every_line_is_a_project_fact_the_check_reads_and_none_twice()
    {
        var marks = BuildingChecklist.Facts.Select(f => f.Mark).ToList();
        Assert.Equal(marks.Count, marks.Distinct().Count());
        foreach (var m in marks)
        {
            Assert.Contains(Marks.ProjectInformation, m.Categories);
            Assert.True(Key(m) is not null || HasNone.Claims.Any(k => k.Mark == m), m.Name);
        }
        // a blank model before any check: every line shown, each once, none in More facts too
        var s = Screen(Model());
        var items = BuildingChecklist.Items(s);
        Assert.Equal(marks, items.Select(i => i.Mark));
        Assert.DoesNotContain(SetupSteps.MoreFields(s), f => BuildingChecklist.Covers(f.Mark));
        Assert.Equal(["Fire-rated glazing", "Elevators or lifts"], items.Take(2).Select(i => i.Title));
        Assert.Equal("Ramps", items.Single(i => i.Mark == Marks.NoRamps).Title);
    }

    [Fact]
    public void None_of_the_others_answers_only_the_blank_lines_and_untick_takes_back_only_its_own()
    {
        // held in the model: elevators Yes; chosen in the form: fire-rated glazing Yes, smoke barriers No
        var model = Model(new() { [Marks.ElevatorsOrLifts.Guid] = new(true, 1) });
        var draft = new SetupDraft();
        draft.Choose(Marks.FireRatedGlazing, "Yes");
        draft.Choose(Marks.SmokeBarriers, "No");
        var items = BuildingChecklist.Items(Screen(model, draft));
        var stated = BuildingChecklist.NoneOfTheOthersChoices(items, draft);
        Assert.Equal(items.Count - 3, stated.Count);
        Assert.DoesNotContain(stated, x => x.Mark == Marks.ElevatorsOrLifts || x.Mark == Marks.FireRatedGlazing || x.Mark == Marks.SmokeBarriers);
        // each line's own "none": No on a feature, Yes on a "has none" tick, None for the smokeproof enclosures
        Assert.Contains((Marks.ShaftsOrFloorOpenings, "No"), stated);
        Assert.Contains((Marks.NoRamps, "Yes"), stated);
        Assert.Contains((Marks.NoBasements, "Yes"), stated);
        Assert.Contains((Marks.SmokeproofEnclosures, "None"), stated);

        draft.StateNoneOfTheOthers(stated);
        Assert.Empty(BuildingChecklist.Blank(BuildingChecklist.Items(Screen(model, draft)), draft));
        Assert.Equal(stated.Count, draft.NoneOfTheOthersCount);
        Assert.Equal("Yes", draft.Chosen(Marks.FireRatedGlazing));            // the architect's own answers kept
        Assert.Equal("No", draft.Chosen(Marks.SmokeBarriers));
        Assert.Null(draft.Chosen(Marks.ElevatorsOrLifts));

        // a line answered by hand after the tick is the architect's: unticking leaves it
        draft.Choose(Marks.ExitPassageways, "Yes");
        draft.TakeBackNoneOfTheOthers();
        Assert.Equal("Yes", draft.Chosen(Marks.ExitPassageways));
        Assert.Equal("Yes", draft.Chosen(Marks.FireRatedGlazing));
        Assert.Equal("No", draft.Chosen(Marks.SmokeBarriers));
        Assert.Null(draft.Chosen(Marks.ShaftsOrFloorOpenings));               // back to blank, never a No kept
        Assert.Null(draft.Chosen(Marks.NoRamps));
        Assert.Equal(0, draft.NoneOfTheOthersCount);
    }

    /// <summary>Review round 1: a fact Code that governs asks (Bed and breakfast decides the code) is never a line, so
    /// the statement never answers it unseen; the card, the tick and the count are one list.</summary>
    [Fact]
    public void A_fact_that_decides_the_code_is_never_stated_by_the_tick()
    {
        var model = Model();
        var draft = new SetupDraft();
        var screen = Screen(model, draft);
        Assert.Contains(Marks.BedAndBreakfast, screen.Governing!.Deciding);
        Assert.Contains(screen.Fields, f => f.Mark == Marks.BedAndBreakfast);            // asked, under Code that governs
        var items = BuildingChecklist.Items(screen);
        Assert.DoesNotContain(items, i => screen.Governing.Deciding.Contains(i.Mark));
        var stated = BuildingChecklist.NoneOfTheOthersChoices(items, draft);
        draft.StateNoneOfTheOthers(stated);
        Assert.Null(draft.Chosen(Marks.BedAndBreakfast));
        Assert.Equal(BuildingChecklist.Blank(items, null).Count, draft.NoneOfTheOthersCount);
    }

    /// <summary>Review round 1: once Save forgets a line the statement answered, a hand answer of the same value is the
    /// architect's own, never the statement's, so unticking never takes it back.</summary>
    [Fact]
    public void A_hand_answer_after_the_statement_is_never_taken_back_with_it()
    {
        var model = Model();
        var draft = new SetupDraft();
        draft.StateNoneOfTheOthers(BuildingChecklist.NoneOfTheOthersChoices(BuildingChecklist.Items(Screen(model, draft)), draft));
        var before = draft.NoneOfTheOthersCount;
        draft.Forget(Marks.ShaftsOrFloorOpenings);                                        // as Save forgets what it wrote
        draft.Choose(Marks.ShaftsOrFloorOpenings, "No");                                  // then the architect's own No
        draft.Choose(Marks.ElevatorsOrLifts, "Yes");
        draft.Choose(Marks.ElevatorsOrLifts, "No");                                       // changed and changed back by hand
        Assert.Equal(before - 2, draft.NoneOfTheOthersCount);
        draft.TakeBackNoneOfTheOthers();
        Assert.Equal("No", draft.Chosen(Marks.ShaftsOrFloorOpenings));
        Assert.Equal("No", draft.Chosen(Marks.ElevatorsOrLifts));
        Assert.Null(draft.Chosen(Marks.SmokeBarriers));                                   // the statement's own: taken back
    }

    [Fact]
    public void A_line_the_last_check_said_settles_nothing_is_not_shown_nor_stated()
    {
        // the last check: only fire-rated glazing and elevators can settle a row (setup_facts); the "has none" ticks are
        // shown whatever (they aren't building facts)
        var s = Screen(Model(), settles: new HashSet<string> { "fire_rated_glazing", "elevators" });
        var items = BuildingChecklist.Items(s);
        Assert.Equal([Marks.FireRatedGlazing, Marks.ElevatorsOrLifts, Marks.NoRamps, Marks.NoAlternatingTreadDevices, Marks.NoShipLadders, Marks.NoBasements], items.Select(i => i.Mark));
        Assert.Equal(6, BuildingChecklist.NoneOfTheOthersChoices(items, null).Count);
    }

    /// <summary>The eval's request path: "None of the others" on a blank model, saved as Save writes it, read as the check
    /// reads Project Information (BuildingFacts.Read, HasNone): exactly the checklist's facts, each stated none, and the
    /// "has none" claims ticked by the architect. The twelve-unit eval tool (building_checklist_eval.py) states
    /// these same facts; its list is held to this one below.</summary>
    [Fact]
    public void None_of_the_others_reaches_the_check_as_the_architects_statement()
    {
        var model = Model();
        var draft = new SetupDraft();
        draft.StateNoneOfTheOthers(BuildingChecklist.NoneOfTheOthersChoices(BuildingChecklist.Items(Screen(model, draft)), draft));
        var saved = Saved(model, draft);

        var building = BuildingFacts.Read(saved).Building!;
        var keys = BuildingChecklist.Facts.Select(f => Key(f.Mark)).OfType<string>().ToList();
        Assert.Equal(keys.Order(StringComparer.Ordinal), building.Select(kv => kv.Key).Order(StringComparer.Ordinal));
        Assert.All(keys, k => Assert.False(building[k]!.GetValue<bool>(), k));
        foreach (var kind in HasNone.Claims)
            Assert.Equal(BuildingChecklist.Covers(kind.Mark) ? true : null, HasNone.Tick(saved, kind));
        var ramp = HasNone.Claims.Single(k => k.Mark == Marks.NoRamps);
        Assert.StartsWith("ticked by the architect (Gordium: This house has no ramps: Yes, on Project Information)",
                          new NoneTick(ramp, true, [], [], null).Source);
    }

    /// <summary>A blank checklist sends nothing: no building fact, no "has none" claim, so every rule reading one needs
    /// review (never a pass, never read as No). Opening the card, or ticking then unticking the statement, changes
    /// nothing either.</summary>
    [Fact]
    public void A_blank_checklist_sends_nothing()
    {
        var model = Model();
        var draft = new SetupDraft();
        Assert.Null(BuildingFacts.Read(model).Building);
        draft.StateNoneOfTheOthers(BuildingChecklist.NoneOfTheOthersChoices(BuildingChecklist.Items(Screen(model, draft)), draft));
        draft.TakeBackNoneOfTheOthers();
        Assert.Equal(0, draft.Count);
        var (writes, _) = draft.Writes(Screen(model, draft).Fields);
        Assert.Empty(writes);
        Assert.All(HasNone.Claims, k => Assert.Null(HasNone.Tick(model, k)));
    }

    /// <summary>Revit eval of #572: the twelve-unit's four readings of none sat under "17 more", the button far above
    /// them, and with the fold closed nothing said they waited (the button offers no reading over a line unseen). A line
    /// carrying a reading now comes first, right under the button; the others keep their order.</summary>
    [Fact]
    public void Lines_carrying_a_reading_come_first_under_the_button_never_folded()
    {
        var plain = BuildingChecklist.Items(SetupScreen.Build(Model(), [], null, null));
        Assert.True(plain.Count > BuildingChecklist.Shown);
        // a reading on every line the worker reads; without the order, some of them sit under the fold
        var none = NoneReadings.Kinds.ToDictionary(k => k.Mark.Guid, k => $"none read: {k.Kind}");
        var items = BuildingChecklist.Items(SetupScreen.Build(Model(), [], null, null, noneReadings: none));
        // the lines that show a reading (a line the add-in reads itself shows its own hint instead: WithReading)
        var marks = items.Where(i => i.Hint is { ReadNone: true }).Select(i => i.Mark).ToList();
        Assert.Contains(plain.Skip(BuildingChecklist.Shown), i => marks.Contains(i.Mark));
        // first, in the card's own order among themselves; the others as before
        Assert.Equal(plain.Select(i => i.Mark).Where(marks.Contains), items.Take(marks.Count).Select(i => i.Mark));
        Assert.Equal(plain.Select(i => i.Mark).Where(m => !marks.Contains(m)), items.Skip(marks.Count).Select(i => i.Mark));
        // with the fold closed, the button offers every one
        var use = ChecklistFromModel.Suggested(items, null, BuildingChecklist.OnScreen(items, foldOpen: false));
        Assert.All(marks, m => Assert.Contains((m, "Yes"), use));
        // still never stated over a line unseen (review round 2 of #572): a reading line left out of what is seen isn't
        // offered (the readings now always sit on screen, so this is pinned directly)
        Assert.DoesNotContain(ChecklistFromModel.Suggested(items, null, items.Skip(1).ToList()), x => x.Mark == items[0].Mark);
    }

    /// <summary>Plan A3: the lines the last check counted come first, the most rules settled first (a stable order: two
    /// of one count keep the card's), the lines not counted after in the card's order; each says its count. A line the
    /// check said settles nothing isn't shown (moot), as before; the order never answers a line.</summary>
    [Fact]
    public void The_biggest_lines_come_first_and_moot_ones_are_hidden()
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["elevators"] = 22, ["fire_rated_glazing"] = 29, ["smoke_barriers"] = 11, ["exit_passageways"] = 11, ["shafts_or_floor_openings"] = 13,
        };
        var settles = counts.Keys.ToHashSet(StringComparer.Ordinal);
        var s = SetupScreen.Build(Model(), [], null, null, settles: settles, settleRules: Counts(counts));
        var items = BuildingChecklist.Items(s);
        Assert.Equal([Marks.FireRatedGlazing, Marks.ElevatorsOrLifts, Marks.ShaftsOrFloorOpenings, Marks.ExitPassageways, Marks.SmokeBarriers,
                      Marks.NoRamps, Marks.NoAlternatingTreadDevices, Marks.NoShipLadders, Marks.NoBasements], items.Select(i => i.Mark));
        Assert.Equal("29 rules", BuildingChecklist.RulesWords(items[0]));
        Assert.Null(BuildingChecklist.RulesWords(items[^1]));                               // a "has none" tick: not counted
        // a fact chosen that may change what settles (the use, a core fact): the order as the card's until the next check
        var draft = new SetupDraft();
        draft.Choose(Marks.SprinklerSystem, "NFPA 13R");
        Assert.All(BuildingChecklist.Items(SetupScreen.Build(Model(), [], null, draft, settles: settles, settleRules: Counts(counts))), i => Assert.Null(i.Rules));
        // review round 1: a line already answered isn't counted (the checker counts the facts left to answer): after the
        // counted lines, in the card's order among the uncounted ones, its answer shown
        var answered = SetupScreen.Build(Model(new() { [Marks.ElevatorsOrLifts.Guid] = new(true, 0) }), [], null, null,
                                         settles: settles.Where(f => f != "elevators").ToHashSet(StringComparer.Ordinal),
                                         settleRules: Counts(counts.Where(kv => kv.Key != "elevators").ToDictionary(kv => kv.Key, kv => kv.Value)));
        Assert.Equal([Marks.FireRatedGlazing, Marks.ShaftsOrFloorOpenings, Marks.ExitPassageways, Marks.SmokeBarriers,
                      Marks.ElevatorsOrLifts, Marks.NoRamps, Marks.NoAlternatingTreadDevices, Marks.NoShipLadders, Marks.NoBasements], BuildingChecklist.Items(answered).Select(i => i.Mark));
        // the counts are read whole or not at all
        static System.Text.Json.JsonElement Of(string json) => System.Text.Json.JsonDocument.Parse(json).RootElement;
        Assert.Equal(29, SetupSettles.ReadRules(Of("{\"setup_fact_rules\": {\"fire_rated_glazing\": 29}}"))!.Alone["fire_rated_glazing"]);
        Assert.Null(SetupSettles.ReadRules(Of("{\"setup_fact_rules\": {\"fire_rated_glazing\": \"29\"}}")));
        Assert.Null(SetupSettles.ReadRules(Of("{}")));
    }

    private static SettleCounts Counts(Dictionary<string, int> alone, Dictionary<string, SettledWith>? together = null,
                                       IEnumerable<string>? whole = null) =>
        new(alone, together ?? new(StringComparer.Ordinal), (whole ?? []).ToHashSet(StringComparer.Ordinal));

    /// <summary>Eval 2026-12-15, C6: a line is counted and ranked by the rules its answer settles on its own; the rules
    /// it settles only beside another answer are said apart, naming that answer, and such a line (Shafts: none alone)
    /// is still shown, after the lines that settle rules alone; a line whose answer moves the whole check (Assembly
    /// spaces: an occupant load) says so in words, never a number of every rule (the eval's 907), and comes after.
    /// The four-unit's real counts (test_setup_facts.py pins them).</summary>
    [Fact]
    public void A_line_is_counted_by_what_its_answer_settles_alone()
    {
        var alone = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["elevators"] = 9, ["shafts_or_floor_openings"] = 0, ["smokeproof_enclosures"] = 2, ["fire_rated_glazing"] = 29,
            ["exit_passageways"] = 11, ["smoke_barriers"] = 11,
        };
        var together = new Dictionary<string, SettledWith>(StringComparer.Ordinal)
        {
            ["elevators"] = new(13, ["shafts_or_floor_openings"]), ["shafts_or_floor_openings"] = new(13, ["elevators"]),
            ["smokeproof_enclosures"] = new(17, ["aircraft_related_occupancy", "high_rise_building"]),
        };
        var settles = alone.Keys.Append("assembly_spaces").ToHashSet(StringComparer.Ordinal);
        var items = BuildingChecklist.Items(SetupScreen.Build(Model(), [], null, null, settles: settles,
                                                             settleRules: Counts(alone, together, ["assembly_spaces"])));
        Assert.Equal([Marks.FireRatedGlazing, Marks.ExitPassageways, Marks.SmokeBarriers, Marks.ElevatorsOrLifts, Marks.SmokeproofEnclosures,
                      Marks.ShaftsOrFloorOpenings, Marks.AssemblySpaces, Marks.NoRamps, Marks.NoAlternatingTreadDevices, Marks.NoShipLadders, Marks.NoBasements], items.Select(i => i.Mark));
        string? Said(MarkDefinition m) => BuildingChecklist.RulesWords(items.Single(i => i.Mark == m));
        Assert.Equal("29 rules", Said(Marks.FireRatedGlazing));
        Assert.Equal("9 rules; 13 more with Shafts or floor openings", Said(Marks.ElevatorsOrLifts));
        Assert.Equal("13 rules with Elevators or lifts", Said(Marks.ShaftsOrFloorOpenings));
        Assert.StartsWith("2 rules; 17 more with ", Said(Marks.SmokeproofEnclosures));
        Assert.EndsWith("other answers", Said(Marks.SmokeproofEnclosures));           // two others: never one named alone
        Assert.Equal(BuildingChecklist.WholeWords, Said(Marks.AssemblySpaces));
        // beside the answers only the short count; the rest under the title (a long count left the title a letter wide)
        (string?, string?) Split(MarkDefinition m)
        {
            var i = items.Single(x => x.Mark == m);
            return (BuildingChecklist.RulesBeside(i), BuildingChecklist.RulesUnder(i));
        }
        Assert.Equal(("29 rules", null), Split(Marks.FireRatedGlazing));
        Assert.Equal(("9 rules", "13 more rules with Shafts or floor openings"), Split(Marks.ElevatorsOrLifts));
        Assert.Equal((null, "13 rules with Elevators or lifts"), Split(Marks.ShaftsOrFloorOpenings));   // none alone: the
        // column beside the answers holds only what each settles alone, so it reads biggest first (review round 1)
        Assert.Equal(("2 rules", "17 more rules with other answers"), Split(Marks.SmokeproofEnclosures));
        Assert.Equal((null, BuildingChecklist.WholeWords), Split(Marks.AssemblySpaces));
        Assert.Equal((null, null), Split(Marks.NoRamps));                                   // a "has none" tick: not counted
        // every count said beside is a short one: the number and "rules", never more
        Assert.All(items, i => Assert.Matches(@"^(\d+ rules?)?$", BuildingChecklist.RulesBeside(i) ?? ""));
        // read from the checker's answer whole, or not at all
        static System.Text.Json.JsonElement Of(string json) => System.Text.Json.JsonDocument.Parse(json).RootElement;
        var read = SetupSettles.ReadRules(Of("{\"setup_fact_rules\": {\"elevators\": 9}, \"setup_fact_rules_with\": {\"elevators\": "
                                           + "{\"rules\": 13, \"with\": [\"shafts_or_floor_openings\"]}}, \"setup_fact_whole\": [\"assembly_spaces\"]}"))!;
        Assert.Equal(9, read.Alone["elevators"]);
        Assert.Equal(13, read.With["elevators"].Rules);
        Assert.Equal(["shafts_or_floor_openings"], read.With["elevators"].With);
        Assert.Contains("assembly_spaces", read.Whole);
        Assert.Null(SetupSettles.ReadRules(Of("{\"setup_fact_rules\": {}, \"setup_fact_rules_with\": {\"elevators\": {\"rules\": \"13\"}}}")));
        Assert.Null(SetupSettles.ReadRules(Of("{\"setup_fact_rules\": {}, \"setup_fact_whole\": \"assembly_spaces\"}")));
    }

    /// <summary>Eval 2026-12-15, U7: the counts are kept for the Revit session only, so after a restart (or before the
    /// first check, or with a core fact changed since) none are held: the card says when they come, never an order
    /// that looks ranked; with counts held it says nothing of it.</summary>
    [Fact]
    public void Without_counts_the_card_says_they_come_after_the_next_check()
    {
        var none = SetupScreen.Build(Model(), [], null, null);
        Assert.Equal(BuildingChecklist.CountsLater, BuildingChecklist.CountsLaterWords(none, BuildingChecklist.Items(none)));
        Assert.All(BuildingChecklist.Items(none), i => Assert.Null(BuildingChecklist.RulesWords(i)));
        var counted = SetupScreen.Build(Model(), [], null, null, settles: new HashSet<string>(StringComparer.Ordinal) { "elevators" },
                                        settleRules: Counts(new(StringComparer.Ordinal) { ["elevators"] = 9 }));
        Assert.Null(BuildingChecklist.CountsLaterWords(counted, BuildingChecklist.Items(counted)));
        Assert.Null(BuildingChecklist.CountsLaterWords(none, []));
        var view = Env.SetupUi;
        Assert.Contains("BuildingChecklist.CountsLaterWords(_screen, items)", view, StringComparison.Ordinal);
    }

    /// <summary>Revit eval of #491: a house checked under the Residential Code (its answer's setup_facts_unread; no
    /// counts, as no Building Code law ran) showed only Ramps and Basements, under "How many rules each line settles ...
    /// show after the next check": a check like it counts no line, so the card says nothing of counts. The words come
    /// back the moment the form may say another code (Follows the Building Code chosen: the unread list dropped).</summary>
    [Fact]
    public void After_a_Residential_Code_check_the_card_never_says_counts_will_come()
    {
        var model = Model();
        var house = SetupScreen.Build(model, [], null, new SetupDraft(), unread: AllUnread());
        var items = BuildingChecklist.Items(house);
        Assert.Equal([Marks.NoRamps, Marks.NoAlternatingTreadDevices, Marks.NoShipLadders, Marks.NoBasements], items.Select(i => i.Mark));
        Assert.Null(house.SettleRules);
        Assert.Null(BuildingChecklist.CountsLaterWords(house, items));
        var draft = new SetupDraft();
        draft.Choose(Marks.FollowsBuildingCode, "Yes");
        var other = SetupScreen.Build(model, [], null, draft, unread: AllUnread());
        Assert.Equal(BuildingChecklist.CountsLater, BuildingChecklist.CountsLaterWords(other, BuildingChecklist.Items(other)));
        Assert.True(house.ResidentialHeld);
        Assert.False(other.ResidentialHeld);
        // review of #487, round 2: a code-choice fact chosen since (the units: GoverningCode.StaleFacts) clears it too
        var units = new SetupDraft();
        units.Choose(Marks.DwellingUnits, "3");
        var unitsChosen = SetupScreen.Build(model, [], null, units, unread: AllUnread());
        Assert.False(unitsChosen.ResidentialHeld);
        Assert.Equal(BuildingChecklist.CountsLater, BuildingChecklist.CountsLaterWords(unitsChosen, BuildingChecklist.Items(unitsChosen)));
        // a stale answer, or a code-choice fact changed in Revit since: the Setup run passes no unread list (CheckProject
        // keeps none from a stale answer; SetupRun.Unread only on the same UnreadBasis), so none is held and the note
        // says counts come; a Building Code check that sent no counts (waiting for rooms) gives no list either
        var none = SetupScreen.Build(model, [], null, new SetupDraft());
        Assert.False(none.ResidentialHeld);
        Assert.Equal(BuildingChecklist.CountsLater, BuildingChecklist.CountsLaterWords(none, BuildingChecklist.Items(none)));
        var check = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "CheckProject.cs"));
        Assert.Contains("run.Model is not null && !stale ? run.Model.SetupFactsUnread : null", check, StringComparison.Ordinal);
        var flow = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "SetupFlow.cs"));
        Assert.Contains("s.UnreadBasis == SetupSettles.UnreadBasis(_model) ? s.Unread : null", flow, StringComparison.Ordinal);
        Assert.NotEqual(SetupSettles.UnreadBasis(model), SetupSettles.UnreadBasis(Model(new() { [Marks.DwellingUnits.Guid] = new(true, 3) })));
    }

    /// <summary>Plan A3's eval on the checker's real answers (the four-unit, always made before the C# tests; the
    /// twelve-unit where made): its setup_fact_rules read, the card's counted lines the facts it says can settle a row,
    /// biggest first, every one of them a line (none dropped), none it says settles nothing (moot: hidden).</summary>
    [Fact]
    public void On_the_real_answers_the_card_asks_what_the_check_counted_biggest_first()
    {
        var answers = Path.Combine(Env.Repo, "apps", "revit_addin", "tests", "Gordium.Revit.Reading.Tests", "answers");
        var seen = 0;
        foreach (var file in new[] { "four_unit_apartment_check_answer.json", "twelve_unit_apartment_check_answer.json" })
        {
            var path = Path.Combine(answers, file);
            if (!File.Exists(path))
                continue;
            var raw = JsonDocument.Parse(File.ReadAllText(path)).RootElement.GetProperty("result").Clone();
            var settles = SetupSettles.Read(raw)!;
            var rules = SetupSettles.ReadRules(raw);
            Assert.NotNull(rules);
            Assert.True(settles.SetEquals(rules!.Alone.Keys.Concat(rules.Whole)), file);
            var items = BuildingChecklist.Items(SetupScreen.Build(Model(), [], null, null, settles: settles, settleRules: rules));
            // C6: the lines settling rules alone first, the most first; then those settling only with others; then the
            // whole-check ones, in words
            var counted = items.Where(i => i.Rules is > 0).ToList();
            Assert.Equal(counted.Select(i => i.Rules!.Value).OrderByDescending(n => n), counted.Select(i => i.Rules!.Value));
            Assert.Equal(counted, items.Take(counted.Count));
            Assert.All(items.Where(i => i.Whole), i => Assert.Equal(BuildingChecklist.WholeWords, BuildingChecklist.RulesWords(i)));
            Assert.All(items.Where(i => i.Rules == 0), i => Assert.True(i.MoreRules > 0, i.Title));
            var checklistFacts = BuildingChecklist.Facts.Select(f => Key(f.Mark)).OfType<string>().ToHashSet();
            Assert.Equal(settles.Where(checklistFacts.Contains).Order(StringComparer.Ordinal),
                         items.Select(i => Key(i.Mark)).OfType<string>().Order(StringComparer.Ordinal));
            Console.WriteLine($"{file}: {items.Count} lines: " + string.Join(", ", items.Select(i => $"{i.Title} {BuildingChecklist.RulesWords(i) ?? "-"}")));
            seen++;
        }
        Assert.True(seen > 0);
    }

    /// <summary>Every checklist fact's key, as the worker names it in setup_facts_unread on a Residential Code house.</summary>
    private static HashSet<string> AllUnread() =>
        [.. BuildingChecklist.Facts.Select(f => Key(f.Mark)).OfType<string>(), "care_facility", "townhouse_units",
         "separate_means_of_egress", "follows_building_code", "mezzanines"];

    /// <summary>Revit eval 2026-12-15 (H1): after a check where the Residential Code alone ran (its answer's
    /// setup_facts_unread), the card shows none of the blank building.* lines nothing reads; the ramps and basements
    /// ticks stay (the Residential Code reads them), a stated line stays, and every fact Code that governs or More facts
    /// asks stays too (only the checklist's lines are left out, even where the list names a deciding fact).</summary>
    [Fact]
    public void After_a_Residential_Code_check_the_card_shows_no_building_line_nothing_reads()
    {
        var model = Model(new() { [Marks.ElevatorsOrLifts.Guid] = new(true, 1) });   // stated: never hidden
        var screen = SetupScreen.Build(model, [], null, new SetupDraft(), unread: AllUnread());
        var items = BuildingChecklist.Items(screen);
        Assert.Equal([Marks.ElevatorsOrLifts, Marks.NoRamps, Marks.NoAlternatingTreadDevices, Marks.NoShipLadders, Marks.NoBasements], items.Select(i => i.Mark));
        // the "None of the others" statement then covers ramps and basements alone
        Assert.Equal([Marks.NoRamps, Marks.NoAlternatingTreadDevices, Marks.NoShipLadders, Marks.NoBasements], BuildingChecklist.NoneOfTheOthersChoices(items, null).Select(x => x.Mark));
        foreach (var m in new[] { Marks.CareFacility, Marks.TownhouseUnits, Marks.SeparateMeansOfEgress, Marks.FollowsBuildingCode, Marks.Mezzanines })
            Assert.Contains(screen.Fields, f => f.Mark == m);
        // before any check (no answer yet), and after an older worker's (no setup_facts_unread): every line, as before
        Assert.Equal(BuildingChecklist.Facts.Count, BuildingChecklist.Items(Screen(model)).Count);
    }

    /// <summary>H1: the hidden lines come back the moment the form may say another code, never kept hidden on the stale
    /// answer: Follows the Building Code or the use chosen and not saved, or any fact the code choice reads changed in
    /// Revit since the check (the kept list's basis, SetupSettles.UnreadBasis); a checklist answer changes nothing.</summary>
    [Fact]
    public void A_deciding_fact_changed_since_the_check_brings_every_line_back()
    {
        var model = Model();
        var all = BuildingChecklist.Facts.Count;
        foreach (var (mark, value) in new[] { (Marks.FollowsBuildingCode, "Yes"), (Marks.Use, "multiple_family"),
                                              (Marks.DwellingUnits, "3"), (Marks.OccupancyGroups, "R-2"), (Marks.ProjectWork, "Yes") })
        {
            var draft = new SetupDraft();
            draft.Choose(mark, value);
            Assert.Equal(all, BuildingChecklist.Items(SetupScreen.Build(model, [], null, draft, unread: AllUnread())).Count);
        }
        var answered = new SetupDraft();
        answered.Choose(Marks.FireRatedGlazing, "No");
        // a checklist line answered in the form: shown with its answer, the others still left out
        Assert.Equal([Marks.FireRatedGlazing, Marks.NoRamps, Marks.NoAlternatingTreadDevices, Marks.NoShipLadders, Marks.NoBasements],
                     BuildingChecklist.Items(SetupScreen.Build(model, [], null, answered, unread: AllUnread())).Select(i => i.Mark));
        // saved in Revit since: the basis the kept list rests on differs (so SetupRun keeps none)
        var basis = SetupSettles.UnreadBasis(model);
        Assert.NotEqual(basis, SetupSettles.UnreadBasis(Model(new() { [Marks.FollowsBuildingCode.Guid] = new(true, 1) })));
        Assert.NotEqual(basis, SetupSettles.UnreadBasis(Model(new() { [Marks.Use.Guid] = new(true, Text: "multiple_family") })));
        Assert.NotEqual(basis, SetupSettles.UnreadBasis(Model(new() { [Marks.CareFacility.Guid] = new(true, 1) })));
        Assert.Equal(basis, SetupSettles.UnreadBasis(Model(new() { [Marks.FireRatedGlazing.Guid] = new(true, 0) })));
    }

    /// <summary>H1: the worker's setup_facts_unread read as a set; absent (an older worker, the Building Code ran) or in a
    /// form not read: null, so every line is shown.</summary>
    [Fact]
    public void The_unread_list_is_read_only_as_the_worker_says_it()
    {
        static IReadOnlySet<string>? Of(string json)
        {
            using var doc = JsonDocument.Parse(json);
            return SetupSettles.ReadUnread(doc.RootElement);
        }
        Assert.Equal(new HashSet<string> { "elevators", "smoke_barriers" }, Of("""{"setup_facts_unread": ["elevators", "smoke_barriers"]}"""));
        Assert.Null(Of("""{"setup_facts": ["elevators"]}"""));
        Assert.Null(Of("""{"setup_facts_unread": null}"""));
        Assert.Null(Of("""{"setup_facts_unread": ["elevators", 3]}"""));
    }

    /// <summary>Revit eval 2026-12-15 (S3): "None of the others" states only the lines on screen. With "N more" closed,
    /// the lines folded under it stay blank (never answered unseen); opened, it covers them too.</summary>
    [Fact]
    public void None_of_the_others_never_answers_a_line_folded_away_unseen()
    {
        var model = Model();
        var draft = new SetupDraft();
        var items = BuildingChecklist.Items(Screen(model, draft));
        Assert.True(items.Count > BuildingChecklist.Shown);
        var closed = BuildingChecklist.NoneOfTheOthersChoices(BuildingChecklist.OnScreen(items, foldOpen: false), draft);
        Assert.Equal(items.Take(BuildingChecklist.Shown).Select(i => i.Mark), closed.Select(x => x.Mark));
        draft.StateNoneOfTheOthers(closed);
        Assert.All(items.Skip(BuildingChecklist.Shown), i => Assert.Null(draft.Chosen(i.Mark)));
        Assert.Equal(items.Count - BuildingChecklist.Shown, BuildingChecklist.Blank(items, draft).Count);
        // opened: every line is on screen, and the statement covers every blank one
        Assert.Equal(items.Count, BuildingChecklist.NoneOfTheOthersChoices(BuildingChecklist.OnScreen(items, foldOpen: true), null).Count);
        Assert.Equal("3 lines under “16 more” are blank and not covered: open “16 more” to answer them or to include them.",
                     BuildingChecklist.FoldedBlankWords(3, 16));
    }

    /// <summary>Revit eval of #491: on the twelve-unit, "None of the others" stated every line on the card, but Shared
    /// exits or corridors was off it (the check's setup_facts: moot for new work); closed and opened again, every line
    /// shows and that one came back blank under the fold. Reviews of #487 found words keyed to whether a check is held
    /// false in some state (a stale answer, a code-choice fact changed since), so the folded words are one wording, true
    /// in every state: blank and not covered; never why a line shows or is left out, nor that it becomes a question.
    /// The line is never hidden nor stated: it stays on the card, blank, until answered.</summary>
    [Fact]
    public void A_folded_blank_line_is_said_in_one_true_wording_whatever_was_checked()
    {
        var model = Model();
        // reopened (nothing kept), after a check (its lists kept), after a stale answer (none kept), after a code-choice
        // fact chosen since (the lists dropped): the line is on the card in each, and the words take none of it
        var draft = new SetupDraft();
        draft.Choose(Marks.FollowsBuildingCode, "Yes");
        foreach (var screen in new[] { Screen(model), Screen(model, settles: new HashSet<string> { "shared_exits_or_corridors" }),
                                       SetupScreen.Build(model, [], null, draft, unread: AllUnread()) })
            Assert.Contains(BuildingChecklist.Items(screen), i => i.Mark == Marks.SharedExitsOrCorridors);
        Assert.Equal("1 line under “16 more” is blank and not covered: open “16 more” to answer it or to include it.",
                     BuildingChecklist.FoldedBlankWords(1, 16));
        // round 3: no promise of a question in the results (a line no rule reads shows while nothing is kept, and never
        // becomes one), on the folded words nor the card's intro; a blank line is never taken as a No, in every state
        Assert.DoesNotContain("question", BuildingChecklist.FoldedBlankWords(1, 16), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("question", BuildingChecklist.FoldedBlankWords(3, 16), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("question", BuildingChecklist.Intro, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Answer what the building has. Revit can't show most of these. A line left blank is never taken as a No.", BuildingChecklist.Intro);
        Assert.DoesNotContain("check", BuildingChecklist.FoldedBlankWords(1, 16), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("check", BuildingChecklist.FoldedBlankWords(3, 16), StringComparison.OrdinalIgnoreCase);
        // the card draws them from the counts alone, no state of the screen or the Setup run
        var view = Env.SetupUi;
        Assert.Contains("BuildingChecklist.FoldedBlankWords(folded, items.Count - BuildingChecklist.Shown)", view, StringComparison.Ordinal);
    }

    /// <summary>Revit eval 2026-12-15 (U2): after a check that found a floor of rooms below the way in (the worker's
    /// basement_shown), the Basements line says what the model shows and "None of the others" never states it none;
    /// the architect may still answer it by hand.</summary>
    [Fact]
    public void A_basement_the_model_shows_is_said_on_its_line_and_never_stated_none()
    {
        using var doc = JsonDocument.Parse("""{"basement_shown": {"level": "Basement Floor", "elevation": -7.375, "rooms": 2, "what": "x"}}""");
        var shown = BasementShown.Read(doc.RootElement);
        Assert.Equal(new BasementShown("Basement Floor", -7.375, 2) { What = "x" }, shown);
        Assert.Equal("The model shows one: Basement Floor (−7'-4 1/2\"), 2 rooms. Answer it.", shown!.Words);
        using (var partial = JsonDocument.Parse("""{"basement_shown": {"level": "B"}}"""))
            Assert.Null(BasementShown.Read(partial.RootElement));
        var model = Model();
        var draft = new SetupDraft();
        var items = BuildingChecklist.Items(SetupScreen.Build(model, [], null, draft, basement: shown));
        Assert.Equal(shown.Words, items.Single(i => i.Mark == Marks.NoBasements).Shows);
        Assert.All(items.Where(i => i.Mark != Marks.NoBasements), i => Assert.Null(i.Shows));
        var stated = BuildingChecklist.NoneOfTheOthersChoices(items, draft);
        Assert.DoesNotContain(stated, x => x.Mark == Marks.NoBasements);
        Assert.Contains(stated, x => x.Mark == Marks.NoRamps);
        draft.StateNoneOfTheOthers(stated);
        Assert.Null(draft.Chosen(Marks.NoBasements));
        // the line stays on the card (blank), never covered, until the architect answers it
        Assert.Equal([Marks.NoBasements], BuildingChecklist.Blank(BuildingChecklist.Items(SetupScreen.Build(model, [], null, draft, basement: shown)), draft).Select(i => i.Mark));
    }

    /// <summary>U2 (c): a "has none" tick changed to Yes that the check didn't use is said so in What changed, with why,
    /// never as used; the checker's reasons read by kind (has_none_not_used).</summary>
    [Fact]
    public void A_has_none_tick_not_used_is_said_so_in_what_changed()
    {
        var before = SetupScreen.Build(Model(), [], null).Fields;
        var after = SetupScreen.Build(Model(new() { [Marks.NoBasements.Guid] = new(true, 1) }), [], null).Fields;
        var used = PaneWords.FactsChanged(before, after);
        Assert.DoesNotContain("not used", used, StringComparison.Ordinal);
        using var doc = JsonDocument.Parse("""{"has_none_not_used": {"basement": "room \"Storage\" is 7.4 ft below door Front to the outside"}}""");
        var refused = HasNone.ReadNotUsed(doc.RootElement);
        var said = PaneWords.FactsChanged(before, after, HasNone.NotUsed(null, refused));
        Assert.Contains(": Yes, stated, but not used: room \"Storage\" is 7.4 ft below door Front to the outside", said, StringComparison.Ordinal);
        using var list = JsonDocument.Parse("""{"has_none_not_used": ["basement"]}""");
        Assert.Empty(HasNone.ReadNotUsed(list.RootElement));
    }

    /// <summary>The twelve-unit eval tool states the same facts as the card (its BUILDING list and its has_none kinds).</summary>
    [Fact]
    public void The_eval_tool_states_what_the_card_states()
    {
        var json = Env.RunCode(
            "import json,sys; sys.path.insert(0,'apps/revit_addin/tools/evals'); import building_checklist_eval as e; " +
            "print(json.dumps({'building': e.BUILDING, 'has_none': e.HAS_NONE}))");
        using var doc = JsonDocument.Parse(json);
        var building = doc.RootElement.GetProperty("building").EnumerateArray().Select(x => x.GetString()!).ToList();
        var hasNone = doc.RootElement.GetProperty("has_none").EnumerateArray().Select(x => x.GetString()!).ToList();
        Assert.Equal(BuildingChecklist.Facts.Select(f => Key(f.Mark)).OfType<string>(), building);
        Assert.Equal(HasNone.Claims.Where(k => BuildingChecklist.Covers(k.Mark)).Select(k => k.Kind), hasNone);
    }

    /// <summary>Review of #491 (Snowdon): a line the model draws one on, left blank, is read Yes by the checker
    /// (code_scope.py), so its setup_facts leave it out (no answer settles a row). The card still shows it, with the
    /// model's words and that Gordium uses them, no count, never open (not blank to "None of the others", the drawn-left
    /// note or the folded note), and "Use what the model shows" still writes it in. A line nothing the check would run
    /// reads (a house's setup_facts_unread) stays hidden though drawn. Fails if the line is dropped again (SetupFacts.Shown
    /// without modelSettled), if it is counted open (BuildingChecklist.Blank), or if its words lose the model's reading.</summary>
    [Fact]
    public void A_line_the_check_takes_from_the_model_stays_on_the_card_with_nothing_to_answer()
    {
        var model = Model() with
        {
            Phases = ["p1", "p2"], PhaseChecked = "p2",
            Drawn = [new DrawnFeature(ChecklistFromModel.Shaft, "s1", "Shaft Opening", "Shaft Openings"),
                     new DrawnFeature(ChecklistFromModel.Shaft, "s2", "Chute", "Shaft Openings")],
        };
        var settles = new HashSet<string>(StringComparer.Ordinal) { "elevators" };      // shafts: settles nothing
        var screen = SetupScreen.Build(model, [], null, new SetupDraft(), settles: settles,
                                       settleRules: Counts(new(StringComparer.Ordinal) { ["elevators"] = 9 }));
        var items = BuildingChecklist.Items(screen);
        var shaft = items.Single(i => i.Mark == Marks.ShaftsOrFloorOpenings);
        Assert.True(shaft.UsesModel(null));
        Assert.Null(shaft.Rules);
        Assert.Null(BuildingChecklist.RulesWords(shaft));
        Assert.Equal("From the model: Yes · 2 shafts or floor openings drawn: Shaft Opening (Shaft Openings), Chute (Shaft Openings) "
                     + ChecklistFromModel.UsedWords, ChecklistFromModel.HintWords(shaft, null));
        // never an open line: not blank, not covered, not "left for you", not folded blank
        Assert.DoesNotContain(shaft, BuildingChecklist.Blank(items, null));
        Assert.DoesNotContain(shaft, BuildingChecklist.Coverable(items, null));
        Assert.Null(BuildingChecklist.DrawnLeftWords(items, null));
        Assert.DoesNotContain(BuildingChecklist.NoneOfTheOthersChoices(items, null), x => x.Mark == Marks.ShaftsOrFloorOpenings);
        Assert.Equal(shaft.Title + BuildingChecklist.TakenFromModel, BuildingChecklist.RowName(shaft, null));   // never ", blank"
        // every other line answered, Shafts blank and taken from the model: said so, never "Every line is answered."
        var others = new SetupDraft();
        others.StateNoneOfTheOthers(BuildingChecklist.NoneOfTheOthersChoices(items, null));
        Assert.Equal(BuildingChecklist.AllAnsweredOrFromModel, BuildingChecklist.AllAnsweredWords(items, others));
        Assert.Null(BuildingChecklist.AllAnsweredWords(items, null));          // blank lines still wait on the architect
        others.Choose(Marks.ShaftsOrFloorOpenings, "Yes");
        Assert.Equal(BuildingChecklist.AllAnswered, BuildingChecklist.AllAnsweredWords(items, others));
        Assert.Equal(shaft.Title, BuildingChecklist.RowName(shaft, others));
        // the card itself uses these words (round 2 of its review: reverting SetupView alone passed every test)
        var view = Env.SetupUi;
        Assert.Contains("BuildingChecklist.AllAnsweredWords(items, _draft)", view, StringComparison.Ordinal);
        Assert.Contains("SetName(row, BuildingChecklist.RowName(i, _draft))", view, StringComparison.Ordinal);
        Assert.DoesNotContain("Muted(BuildingChecklist.AllAnswered,", view, StringComparison.Ordinal);
        // "Use what the model shows" writes it in, and once chosen it is the architect's answer (no "Gordium uses this")
        Assert.Contains((Marks.ShaftsOrFloorOpenings, "Yes"), ChecklistFromModel.Suggested(items, null));
        var draft = new SetupDraft();
        draft.Choose(Marks.ShaftsOrFloorOpenings, "Yes");
        Assert.False(shaft.UsesModel(draft));
        Assert.DoesNotContain(ChecklistFromModel.UsedWords, ChecklistFromModel.HintWords(shaft, draft)!, StringComparison.Ordinal);
        // a line the check never said it reads keeps the old rule: settles nothing and not drawn, so not on the card
        Assert.DoesNotContain(items, i => i.Mark == Marks.SmokeBarriers);
        // a house (Residential Code: setup_facts_unread) sees no line its rules never read, drawn or not
        var house = SetupScreen.Build(model, [], null, new SetupDraft(), settles: settles, unread: AllUnread());
        Assert.DoesNotContain(BuildingChecklist.Items(house), i => i.Mark == Marks.ShaftsOrFloorOpenings);
        Assert.Empty(house.ModelSettled);
        // before any check every line shows and none is taken from the model
        Assert.False(BuildingChecklist.Items(SetupScreen.Build(model, [], null, new SetupDraft()))
                         .Single(i => i.Mark == Marks.ShaftsOrFloorOpenings).ModelUsed);
    }
}
