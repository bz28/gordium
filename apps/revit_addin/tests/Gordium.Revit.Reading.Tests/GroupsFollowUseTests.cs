using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>GOD-64: the occupancy groups follow the use they were set for. A use changed (here or in Properties) sends the
/// groups step back to "confirm for the new use", the groups held still shown, and nothing is checked on them until
/// they are confirmed (ticked again, or kept); a project with no use kept beside its groups confirms them once. Save
/// keeps the use the groups were confirmed for. Expected values typed from the issue (a house changed to a bed and
/// breakfast with A-1 still ticked was "Set"), never from the code under test.</summary>
public sealed class GroupsFollowUseTests
{
    private static readonly PlaceOptions Options = new(
        ["R-1b", "R-3a"],
        [("one_family_detached", "One-family dwelling, detached"), ("multiple_family", "Multiple family dwelling"),
         ("bed_and_breakfast_inn", "Bed-and-breakfast inn")],
        new Dictionary<string, IReadOnlyList<UseChoice>>())
    {
        BuildingCodeUses = ["multiple_family", "bed_and_breakfast_inn"],
    };

    private static MarkValue Text(string s) => new(true, Text: s);

    private static RevitModel Model(string use, string? groups, string? setFor) =>
        new()
        {
            Document = "x.rvt",
            ProjectAddress = TestPlaces.IthacaAddress,
            ProjectMarks = TestPlaces.Placed(new Dictionary<Guid, MarkValue>
            {
                [Marks.Zone.Guid] = Text("R-3a"), [Marks.Use.Guid] = Text(use),
                [Marks.StoriesAboveGradePlane.Guid] = new(true, 2), [Marks.SprinklerSystem.Guid] = Text("None"),
                [Marks.ProjectWork.Guid] = Text("New building"),
                [Marks.OccupancyGroups.Guid] = groups is null ? new(false) : Text(groups),
                [Marks.GroupsSetForUse.Guid] = setFor is null ? new(false) : Text(setFor),
            }),
        };

    private static SetupTask GroupsStep(SetupScreen s) => s.Steps.Single(t => t.Field?.Mark == Marks.OccupancyGroups);

    [Fact]
    public void Groups_kept_for_the_use_held_are_set()
    {
        var s = SetupScreen.Build(Model("multiple_family", "R-2", "multiple_family"), [], Options);
        Assert.True(GroupsStep(s).Done);
        Assert.Null(GroupsFollowUse.Stale(s, null));
        Assert.DoesNotContain(SetupScreen.GroupsStaleKey, s.Needed);
    }

    [Fact]
    public void The_use_changed_in_the_form_sends_the_groups_back_to_confirm_and_nothing_is_checked_on_them()
    {
        var draft = new SetupDraft();
        draft.Choose(Marks.Use, "bed_and_breakfast_inn");
        var s = SetupScreen.Build(Model("one_family_detached", "A-1", "one_family_detached"), [], Options, draft);
        Assert.False(GroupsStep(s).Done);
        Assert.Equal("Set for “One-family dwelling, detached”, before the use changed: confirm them for “Bed-and-breakfast inn”.",
                     GroupsFollowUse.Stale(s, draft));
        Assert.Contains(SetupScreen.GroupsStaleKey, s.Needed);
        Assert.True(SetupGate.NeverSent(s.Needed));              // never "Check now anyway" on groups set for another use
        // the groups held are still the field's: shown, never cleared
        Assert.Equal("A-1", GroupsStep(s).Field!.Current);
    }

    // the live Revit eval's wording defects (comment 7943581867 on #601): a use marked SP in the district (its dropdown label
    // carries the zoning note), the groups shown and waiting
    private static readonly PlaceOptions SpOptions = Options with
    {
        DistrictUses = new Dictionary<string, IReadOnlyList<UseChoice>>
        {
            ["R-3a"] =
            [
                new("one_family_detached", "One-family dwelling, detached", true, null),
                new("multiple_family", "Multiple family dwelling", true, null),
                new("bed_and_breakfast_inn", "Bed-and-breakfast inn", false,
                    "Not permitted by right in R-3a: a special permit from the Planning and Development Board."),
            ],
        },
    };

    [Fact]
    public void The_confirm_line_names_the_use_plainly_never_with_the_dropdowns_zoning_note()
    {
        var draft = new SetupDraft();
        draft.Choose(Marks.Use, "bed_and_breakfast_inn");
        var s = SetupScreen.Build(Model("multiple_family", "R-2", "multiple_family"), [], SpOptions, draft);
        // the dropdown still carries the note (said under Use); the groups' line names the use alone
        Assert.Contains(s.Fields.Single(f => f.Mark == Marks.Use).Choices, c => c.Label.Contains("Not permitted by right", StringComparison.Ordinal));
        Assert.Equal("Set for “Multiple family dwelling”, before the use changed: confirm them for “Bed-and-breakfast inn”.",
                     GroupsFollowUse.Stale(s, draft));
    }

    [Fact]
    public void A_use_not_listed_for_the_district_is_named_plainly_too()
    {
        // the "— not allowed in R-3a" label of a use the district doesn't list
        var only = SpOptions with { DistrictUses = new Dictionary<string, IReadOnlyList<UseChoice>> { ["R-3a"] = [new("multiple_family", "Multiple family dwelling", true, null)] } };
        var s = SetupScreen.Build(Model("bed_and_breakfast_inn", "R-2", "multiple_family"), [], only);
        Assert.Equal("Set for “Multiple family dwelling”, before the use changed: confirm them for “Bed-and-breakfast inn”.",
                     GroupsFollowUse.Stale(s, null));
    }

    [Fact]
    public void Groups_waiting_to_be_confirmed_are_tagged_To_confirm_and_never_counted_blank()
    {
        var draft = new SetupDraft();
        draft.Choose(Marks.Use, "bed_and_breakfast_inn");
        var s = SetupScreen.Build(Model("multiple_family", "R-2", "multiple_family"), [], SpOptions, draft);
        var live = SetupSteps.Of(s, draft).Single(t => t.Field?.Mark == Marks.OccupancyGroups);
        Assert.False(live.Done);
        Assert.Equal("To confirm", SetupSteps.Tag(live));
        var line = SetupSummary.ProjectLine(s, draft);
        Assert.Contains("R-2", line, StringComparison.Ordinal);
        Assert.Contains("groups to confirm", line, StringComparison.Ordinal);
        Assert.DoesNotContain("blank", line, StringComparison.Ordinal);
        // the use by its plain name here too, never the dropdown's zoning note (review round 1)
        Assert.Contains("· Bed-and-breakfast inn ·", line, StringComparison.Ordinal);
        Assert.DoesNotContain("Not permitted", line, StringComparison.Ordinal);
        // Start's words (its tooltip on every page): confirm the groups, never "answer" them (review round 1)
        Assert.EndsWith(" Confirm the occupancy groups for the use to start the check.", PaneWords.FactsFooter(s, draft), StringComparison.Ordinal);
        // Start's own label too, never "1 step left to set" over groups shown (review round 2)
        Assert.Equal("Confirm the occupancy groups", PaneWords.StartWaits(SetupSteps.Of(s, draft), false));
    }

    [Fact]
    public void A_blank_step_still_says_Needed_and_counts_blank_beside_groups_to_confirm()
    {
        var draft = new SetupDraft();
        draft.Choose(Marks.Use, "bed_and_breakfast_inn");
        var model = Model("multiple_family", "R-2", "multiple_family");
        var marks = new Dictionary<Guid, MarkValue>(model.ProjectMarks) { [Marks.StoriesAboveGradePlane.Guid] = new(false) };
        var s = SetupScreen.Build(model with { ProjectMarks = marks }, [], SpOptions, draft);
        var steps = SetupSteps.Of(s, draft);
        Assert.Equal("Needed", SetupSteps.Tag(steps.Single(t => t.Field?.Mark == Marks.StoriesAboveGradePlane)));
        Assert.Equal("Set", SetupSteps.Tag(steps.Single(t => t.Field?.Mark == Marks.Zone)));
        var line = SetupSummary.ProjectLine(s, draft);
        Assert.Contains("1 of 5 facts blank", line, StringComparison.Ordinal);
        Assert.Contains("groups to confirm", line, StringComparison.Ordinal);
        Assert.EndsWith(" Answer stories above grade plane and confirm the occupancy groups for the use to start the check.", PaneWords.FactsFooter(s, draft), StringComparison.Ordinal);
        Assert.Equal("2 steps left to set", PaneWords.StartWaits(steps, false));
        // two facts left beside the groups: counted, one "and" (review round 2: "stories above grade plane and sprinklers and confirm")
        var two = new Dictionary<Guid, MarkValue>(marks) { [Marks.SprinklerSystem.Guid] = new(false) };
        var footer = PaneWords.FactsFooter(SetupScreen.Build(model with { ProjectMarks = two }, [], SpOptions, draft), draft);
        Assert.EndsWith(" Answer the 2 facts left and confirm the occupancy groups for the use to start the check.", footer, StringComparison.Ordinal);
        // groups unticked altogether: blank, the step's own ask ("Needed"), never "To confirm"
        var none = new SetupDraft();
        none.Choose(Marks.Use, "bed_and_breakfast_inn");
        none.Choose(Marks.OccupancyGroups, "");
        var g = SetupSteps.Of(SetupScreen.Build(model, [], SpOptions, none), none).Single(t => t.Field?.Mark == Marks.OccupancyGroups);
        Assert.Equal("Needed", SetupSteps.Tag(g));
    }

    [Fact]
    public void The_use_changed_in_Properties_since_the_groups_were_kept_asks_the_same()
    {
        var s = SetupScreen.Build(Model("bed_and_breakfast_inn", "A-1", "one_family_detached"), [], Options);
        Assert.False(GroupsStep(s).Done);
        Assert.NotNull(GroupsFollowUse.Stale(s, null));
        Assert.Contains(SetupScreen.GroupsStaleKey, s.Needed);
    }

    [Fact]
    public void A_project_with_no_use_kept_beside_its_groups_confirms_them_once()
    {
        var s = SetupScreen.Build(Model("multiple_family", "R-2", null), [], Options);
        Assert.False(GroupsStep(s).Done);
        Assert.Equal("Confirm these groups are right for “Multiple family dwelling”: Gordium doesn't know which use they were set for.",
                     GroupsFollowUse.Stale(s, null));
    }

    [Fact]
    public void Keeping_the_groups_confirms_them_and_Save_keeps_the_use_beside_them()
    {
        var model = Model("bed_and_breakfast_inn", "A-1", "one_family_detached");
        var draft = new SetupDraft();
        draft.Choose(Marks.OccupancyGroups, "A-1");               // "Keep these groups": the groups held, chosen again
        GroupsFollowUse.Confirm(SetupScreen.Build(model, [], Options, draft), draft);
        var s = SetupScreen.Build(model, [], Options, draft);
        Assert.True(GroupsStep(s).Done);
        Assert.DoesNotContain(SetupScreen.GroupsStaleKey, s.Needed);
        var (writes, problems) = SetupFacts.SaveWrites(model, draft, s);
        Assert.Empty(problems);
        var kept = Assert.Single(writes, w => w.Mark == Marks.GroupsSetForUse);
        Assert.Equal(("bed_and_breakfast_inn", SetupFacts.ProjectInformation), (kept.Value.Text, kept.Element));
    }

    [Fact]
    public void Ticking_new_groups_with_a_new_use_keeps_that_use()
    {
        var model = Model("one_family_detached", "A-1", "one_family_detached");
        var draft = new SetupDraft();
        draft.Choose(Marks.Use, "bed_and_breakfast_inn");
        draft.Choose(Marks.OccupancyGroups, "R-1");
        GroupsFollowUse.Confirm(SetupScreen.Build(model, [], Options, draft), draft);
        var s = SetupScreen.Build(model, [], Options, draft);
        Assert.True(GroupsStep(s).Done);
        var (writes, _) = SetupFacts.SaveWrites(model, draft, s);
        Assert.Equal("bed_and_breakfast_inn", Assert.Single(writes, w => w.Mark == Marks.GroupsSetForUse).Value.Text);
        Assert.Equal("R-1", Assert.Single(writes, w => w.Mark == Marks.OccupancyGroups).Value.Text);
    }

    [Fact]
    public void A_use_changed_alone_keeps_the_old_use_kept_so_the_groups_stay_to_confirm()
    {
        var model = Model("one_family_detached", "A-1", "one_family_detached");
        var draft = new SetupDraft();
        draft.Choose(Marks.Use, "bed_and_breakfast_inn");
        var s = SetupScreen.Build(model, [], Options, draft);
        var (writes, _) = SetupFacts.SaveWrites(model, draft, s);
        Assert.DoesNotContain(writes, w => w.Mark == Marks.GroupsSetForUse);
    }

    [Fact]
    public void No_groups_held_is_the_groups_own_step_never_a_confirm()
    {
        var s = SetupScreen.Build(Model("multiple_family", null, null), [], Options);
        Assert.Null(GroupsFollowUse.Stale(s, null));
        Assert.DoesNotContain(SetupScreen.GroupsStaleKey, s.Needed);
        Assert.False(GroupsStep(s).Done);                          // still needed, as before: nothing ticked
    }

    [Fact]
    public void The_mark_is_never_a_fact_sent_to_the_checker()
    {
        Assert.DoesNotContain(Marks.GroupsSetForUse, Marks.All);
        Assert.Equal("", Marks.GroupsSetForUse.Feeds);
        Assert.DoesNotContain(Marks.All, m => m.Guid == Marks.GroupsSetForUse.Guid || m.Name == Marks.GroupsSetForUse.Name);
    }

    // ---- review round 1 ----------------------------------------------------------------------------------------------

    [Fact]
    public void Kept_and_saved_the_forms_ticks_go_so_a_use_changed_later_in_Properties_asks_again()
    {
        var model = Model("one_family_detached", "R-3", null);
        var draft = new SetupDraft();
        draft.Choose(Marks.OccupancyGroups, "R-3");               // Keep
        GroupsFollowUse.Confirm(SetupScreen.Build(model, [], Options, draft), draft);
        var (writes, _) = SetupFacts.SaveWrites(model, draft, SetupScreen.Build(model, [], Options, draft));
        Assert.Equal("one_family_detached", Assert.Single(writes, w => w.Mark == Marks.GroupsSetForUse).Value.Text);
        Assert.Null(draft.Chosen(Marks.OccupancyGroups));         // nothing left in the form to hide a later change
        Assert.Null(draft.Chosen(Marks.GroupsSetForUse));
        // saved; then the use changed to a hotel in Properties: the same form (same session) asks again
        var later = SetupScreen.Build(Model("hotel_motel", "R-3", "one_family_detached"), [], Options, draft);
        Assert.NotNull(GroupsFollowUse.Stale(later, draft));
        Assert.Contains(SetupScreen.GroupsStaleKey, later.Needed);
    }

    [Fact]
    public void A_use_chosen_after_the_groups_were_ticked_asks_for_them_again()
    {
        var model = Model("one_family_detached", "R-3", "one_family_detached");
        var draft = new SetupDraft();
        draft.Choose(Marks.OccupancyGroups, "R-3");
        GroupsFollowUse.Confirm(SetupScreen.Build(model, [], Options, draft), draft);
        draft.Choose(Marks.Use, "bed_and_breakfast_inn");
        var s = SetupScreen.Build(model, [], Options, draft);
        Assert.Equal("Ticked for “One-family dwelling, detached”, before the use changed: confirm them for “Bed-and-breakfast inn”.",
                     GroupsFollowUse.Stale(s, draft));
        Assert.False(GroupsStep(s).Done);
        Assert.DoesNotContain(SetupFacts.SaveWrites(model, draft, s).Writes, w => w.Mark == Marks.GroupsSetForUse);
    }

    [Fact]
    public void Check_zoning_only_isnt_offered_while_the_groups_wait_to_be_confirmed()
    {
        var model = Model("bed_and_breakfast_inn", "A-1", "one_family_detached") with { };
        var draft = new SetupDraft();
        draft.Choose(Marks.StoriesAboveGradePlane, "");             // another step blank, as zoning-only needs
        var s = SetupScreen.Build(model, [], Options, draft);
        Assert.Contains(SetupScreen.GroupsStaleKey, s.Needed);
        Assert.False(SetupSteps.ZoningOnly(s));
        Assert.False(SetupSteps.ZoningOnly(s, draft));
    }

    [Fact]
    public void Groups_saved_from_the_results_pane_keep_the_use_beside_them()
    {
        MarkWrite W(MarkDefinition m, string v) => new(SetupFacts.ProjectInformation, false, m, new MarkValue(true, Text: v), "Project Information");
        var got = GroupsFollowUse.WithUse([W(Marks.OccupancyGroups, "R-1")], "bed_and_breakfast_inn");
        Assert.Equal("bed_and_breakfast_inn", Assert.Single(got, w => w.Mark == Marks.GroupsSetForUse).Value.Text);
        var withUse = GroupsFollowUse.WithUse([W(Marks.Use, "hotel_motel"), W(Marks.OccupancyGroups, "R-1")], "bed_and_breakfast_inn");
        Assert.Equal("hotel_motel", Assert.Single(withUse, w => w.Mark == Marks.GroupsSetForUse).Value.Text);
        Assert.DoesNotContain(GroupsFollowUse.WithUse([W(Marks.SprinklerSystem, "None")], "x"), w => w.Mark == Marks.GroupsSetForUse);
        Assert.DoesNotContain(GroupsFollowUse.WithUse([W(Marks.OccupancyGroups, "R-1")], null), w => w.Mark == Marks.GroupsSetForUse);
    }

    // ---- review round 2 ----------------------------------------------------------------------------------------------

    [Fact]
    public void Groups_saved_while_waiting_to_be_confirmed_clear_the_use_kept_so_they_are_asked_again()
    {
        // the project holds an office's B; A-2 ticked for a restaurant, then the use set back to office: stale
        var model = Model("business_or_professional_office", "B", "business_or_professional_office");
        var draft = new SetupDraft();
        draft.Choose(Marks.Use, "restaurant_or_tavern");
        draft.Choose(Marks.OccupancyGroups, "A-2");
        GroupsFollowUse.Confirm(SetupScreen.Build(model, [], Options, draft), draft);
        draft.Choose(Marks.Use, "business_or_professional_office");
        var s = SetupScreen.Build(model, [], Options, draft);
        Assert.NotNull(GroupsFollowUse.Stale(s, draft));
        var (writes, _) = SetupFacts.SaveWrites(model, draft, s);
        Assert.Contains(writes, w => w.Mark == Marks.OccupancyGroups && w.Value.Text == "A-2");
        Assert.Equal("", Assert.Single(writes, w => w.Mark == Marks.GroupsSetForUse).Value.Text);
        // saved so: no use kept beside A-2, so the next screen asks to confirm them
        var after = SetupScreen.Build(Model("business_or_professional_office", "A-2", ""), [], Options, draft);
        Assert.Null(after.GroupsSetFor);
        Assert.Contains(SetupScreen.GroupsStaleKey, after.Needed);
    }

    // ---- review round 3 ----------------------------------------------------------------------------------------------

    [Fact]
    public void Groups_ticked_again_as_they_were_and_saved_leave_nothing_to_hide_a_later_use_change()
    {
        var model = Model("multiple_family", "R-2", "multiple_family");
        var draft = new SetupDraft();
        draft.Choose(Marks.OccupancyGroups, "R-2");               // the same groups, ticked again
        GroupsFollowUse.Confirm(SetupScreen.Build(model, [], Options, draft), draft);
        var (writes, _) = SetupFacts.SaveWrites(model, draft, SetupScreen.Build(model, [], Options, draft));
        Assert.DoesNotContain(writes, w => w.Mark == Marks.GroupsSetForUse);   // already kept for this use
        Assert.Null(draft.Chosen(Marks.OccupancyGroups));
        // the use changed to a hotel in Properties later in the session: asked again, never sent on R-2 unconfirmed
        var later = SetupScreen.Build(Model("hotel_motel", "R-2", "multiple_family"), [], Options, draft);
        Assert.NotNull(GroupsFollowUse.Stale(later, draft));
        Assert.Contains(SetupScreen.GroupsStaleKey, later.Needed);
    }

    // ---- review round 4 ----------------------------------------------------------------------------------------------

    [Fact]
    public void Kept_then_the_use_changed_then_saved_the_groups_still_wait_to_be_confirmed()
    {
        var model = Model("multiple_family", "R-2", "multiple_family");
        var draft = new SetupDraft();
        draft.Choose(Marks.OccupancyGroups, "R-2");               // Keep
        GroupsFollowUse.Confirm(SetupScreen.Build(model, [], Options, draft), draft);
        draft.Choose(Marks.Use, "bed_and_breakfast_inn");
        var s = SetupScreen.Build(model, [], Options, draft);
        Assert.NotNull(GroupsFollowUse.Stale(s, draft));
        var (writes, _) = SetupFacts.SaveWrites(model, draft, s);
        Assert.DoesNotContain(writes, w => w.Mark == Marks.GroupsSetForUse);
        // saved: the use written; the groups held for an apartment still wait for the bed and breakfast
        var after = SetupScreen.Build(Model("bed_and_breakfast_inn", "R-2", "multiple_family"), [], Options, draft);
        Assert.NotNull(GroupsFollowUse.Stale(after, draft));
        Assert.Contains(SetupScreen.GroupsStaleKey, after.Needed);
        Assert.Null(GroupsFollowUse.Write(after, draft));            // never kept for the new use on the next Save
    }

    [Fact]
    public void Every_group_unticked_is_the_steps_own_ask_never_a_confirm_with_nothing_to_keep()
    {
        var model = Model("multiple_family", null, null);
        var draft = new SetupDraft();
        draft.Choose(Marks.OccupancyGroups, "");
        GroupsFollowUse.Confirm(SetupScreen.Build(model, [], Options, draft), draft);
        draft.Choose(Marks.Use, "bed_and_breakfast_inn");
        var s = SetupScreen.Build(model, [], Options, draft);
        Assert.Null(GroupsFollowUse.Stale(s, draft));
        Assert.False(GroupsStep(s).Done);                          // still asked, as any blank group
    }

    [Fact]
    public void Start_shows_what_it_waits_for_while_greyed()
    {
        // its tooltip ("Confirm the occupancy groups for the use to start the check") on a disabled button showed only while a
        // check ran (GOD-64 live re-check)
        Assert.Contains("C.ToolTipService.SetShowOnDisabled(save, true);", Env.SetupUi, StringComparison.Ordinal);
    }

    [Fact]
    public void From_the_use_never_stands_beside_groups_waiting_for_a_use_changed_since()
    {
        // a project not saved yet: the use chosen, R-2 accepted from it, then the use changed (GOD-64 live re-check)
        var model = Model("multiple_family", null, null);
        var draft = new SetupDraft();
        draft.Choose(Marks.Use, "multiple_family");
        draft.Choose(Marks.OccupancyGroups, "R-2", SetupSources.Use);
        GroupsFollowUse.Confirm(SetupScreen.Build(model, [], Options, draft), draft);
        Assert.Equal(SetupSources.Use, SetupSources.Shown(SetupScreen.Build(model, [], Options, draft), draft, Marks.OccupancyGroups));
        draft.Choose(Marks.Use, "bed_and_breakfast_inn");
        var s = SetupScreen.Build(model, [], Options, draft);
        Assert.NotNull(GroupsFollowUse.Stale(s, draft));
        Assert.Null(SetupSources.Shown(s, draft, Marks.OccupancyGroups));
        // the use set back: the groups are its own again, and so is their source
        draft.Choose(Marks.Use, "multiple_family");
        Assert.Equal(SetupSources.Use, SetupSources.Shown(SetupScreen.Build(model, [], Options, draft), draft, Marks.OccupancyGroups));
    }

    [Fact]
    public void Keep_these_groups_never_brings_From_the_use_back_for_the_new_use()
    {
        // review of the re-check fix: Keep chooses the same R-2 again (its source kept, the value unchanged) and confirms it
        // for the new use, so the chip came back, now beside a bed and breakfast
        var model = Model("multiple_family", null, null);
        var draft = new SetupDraft();
        draft.Choose(Marks.Use, "multiple_family");
        draft.Choose(Marks.OccupancyGroups, "R-2", SetupSources.Use);
        GroupsFollowUse.Confirm(SetupScreen.Build(model, [], Options, draft), draft);
        draft.Choose(Marks.Use, "bed_and_breakfast_inn");
        draft.Choose(Marks.OccupancyGroups, "R-2");                      // Keep these groups (SetupControls: ChooseFrom)
        var s = SetupScreen.Build(model, [], Options, draft);
        GroupsFollowUse.Confirm(s, draft);
        s = SetupScreen.Build(model, [], Options, draft);
        Assert.Null(GroupsFollowUse.Stale(s, draft));
        Assert.NotEqual("R-2", GroupSuggestion.For("bed_and_breakfast_inn")?.Group);     // so "From the use" would be untrue
        Assert.Null(SetupSources.Shown(s, draft, Marks.OccupancyGroups));
    }

    [Fact]
    public void Groups_waiting_to_be_confirmed_never_show_From_the_use_though_the_use_suggests_them()
    {
        // review round 2: kept for a bed and breakfast, then the use set back to a multiple family dwelling: R-2 is what the
        // use suggests again, but the groups wait to be confirmed for it, so no chip
        var model = Model("multiple_family", null, null);
        var draft = new SetupDraft();
        draft.Choose(Marks.Use, "multiple_family");
        draft.Choose(Marks.OccupancyGroups, "R-2", SetupSources.Use);
        GroupsFollowUse.Confirm(SetupScreen.Build(model, [], Options, draft), draft);
        draft.Choose(Marks.Use, "bed_and_breakfast_inn");
        draft.Choose(Marks.OccupancyGroups, "R-2");                      // Keep these groups
        GroupsFollowUse.Confirm(SetupScreen.Build(model, [], Options, draft), draft);
        draft.Choose(Marks.Use, "multiple_family");
        var s = SetupScreen.Build(model, [], Options, draft);
        Assert.NotNull(GroupsFollowUse.Stale(s, draft));
        Assert.Equal("R-2", GroupSuggestion.For("multiple_family")?.Group);
        Assert.Equal(SetupSources.Use, draft.SourceOf(Marks.OccupancyGroups));   // the source kept: only Stale hides it
        Assert.Null(SetupSources.Shown(s, draft, Marks.OccupancyGroups));
    }

    [Fact]
    public void The_project_steps_chip_says_only_what_Shown_allows()
    {
        // the chip drawn and refreshed through SetupSources.Shown, never the draft's source directly (review: a revert to
        // SourceOf passed every test)
        var ui = Env.SetupUi;
        Assert.Contains("SetupSources.Shown(_screen, _draft, sourced.Mark)", ui, StringComparison.Ordinal);
        Assert.Contains("SetupSources.Shown(_screen, _draft, mark) is null", ui, StringComparison.Ordinal);
        Assert.DoesNotContain("_draft.SourceOf(", ui, StringComparison.Ordinal);
    }
}
