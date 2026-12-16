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
            Assert.True(Key(m) is not null || m == Marks.NoRamps || m == Marks.NoBasements, m.Name);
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
        Assert.Equal([Marks.FireRatedGlazing, Marks.ElevatorsOrLifts, Marks.NoRamps, Marks.NoBasements], items.Select(i => i.Mark));
        Assert.Equal(4, BuildingChecklist.NoneOfTheOthersChoices(items, null).Count);
    }

    /// <summary>The eval's request path: "None of the others" on a blank model, saved as Save writes it, read as the check
    /// reads Project Information (BuildingFacts.Read, HasNone): exactly the checklist's facts, each stated none, and the
    /// ramps and basements claims ticked by the architect. The twelve-unit eval tool (building_checklist_eval.py) states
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
            Assert.Equal(kind.Mark == Marks.NoRamps || kind.Mark == Marks.NoBasements ? true : null, HasNone.Tick(saved, kind));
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
        Assert.Equal([Marks.ElevatorsOrLifts, Marks.NoRamps, Marks.NoBasements], items.Select(i => i.Mark));
        // the "None of the others" statement then covers ramps and basements alone
        Assert.Equal([Marks.NoRamps, Marks.NoBasements], BuildingChecklist.NoneOfTheOthersChoices(items, null).Select(x => x.Mark));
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
        Assert.Equal([Marks.FireRatedGlazing, Marks.NoRamps, Marks.NoBasements],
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
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "SetupView.cs"));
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
        Assert.Equal(new BasementShown("Basement Floor", -7.375, 2), shown);
        Assert.Equal("The model shows one: Basement Floor (−7'-4 1/2\"), 2 rooms. Answer it by hand.", shown!.Words);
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
}
