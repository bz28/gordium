using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Linear GOD-87 ("show what bulk No covers"): before "None of the others" is ticked, the card names the lines it
/// will cover (today only their count), shortened when long; the model scan's "none found: …" words are folded under one
/// short "Not found in model" heading instead of under each line. Which lines are covered never changes
/// (<see cref="BuildingChecklist.Coverable"/> stays the rule), and nothing is answered for the architect.</summary>
public sealed class ChecklistCoversTests
{
    private static RevitModel Model(IReadOnlyList<DrawnFeature>? drawn = null) =>
        new() { Document = "x.rvt", Marked = [], ProjectMarks = TestPlaces.Placed(null), ProjectAddress = TestPlaces.IthacaAddress, Drawn = drawn };

    private static IReadOnlyList<ChecklistItem> Items(RevitModel model) => BuildingChecklist.Items(SetupScreen.Build(model, [], null));

    [Fact]
    public void Before_the_tick_the_lines_it_will_cover_are_named()
    {
        var items = Items(Model());
        var draft = new SetupDraft();
        var shown = BuildingChecklist.OnScreen(items, foldOpen: false);
        var covered = BuildingChecklist.NoneCovers(items, draft, foldOpen: false);
        // exactly the lines the tick would answer: Coverable of the lines on screen, the same as its choices
        Assert.Equal(BuildingChecklist.Coverable(shown, draft).Select(i => i.Mark), covered.Select(i => i.Mark));
        Assert.Equal(BuildingChecklist.NoneOfTheOthersChoices(shown, draft).Select(c => c.Mark), covered.Select(i => i.Mark));
        Assert.Equal(10, covered.Count);
        // shortened: five named, the rest counted; every one on its hover
        Assert.Equal($"Covers: {string.Join(", ", covered.Take(5).Select(i => i.Title))} and 5 more", BuildingChecklist.CoversWords(covered));
        Assert.Equal("Covers: " + PaneWords.And(covered.Select(i => i.Title).ToList()), BuildingChecklist.CoversAll(covered));
        // the fold open: every blank line
        Assert.Equal(BuildingChecklist.Coverable(items, draft).Count, BuildingChecklist.NoneCovers(items, draft, foldOpen: true).Count);
        // a few: all named, never "and 1 more"
        Assert.Equal("Covers: Fire-rated glazing, Elevators or lifts and Special rooms or uses",
                     BuildingChecklist.CoversWords([.. items.Where(i => i.Mark == Marks.FireRatedGlazing || i.Mark == Marks.ElevatorsOrLifts || i.Mark == Marks.SpecialRoomsOrUses)]));
        Assert.DoesNotContain("and 1 more", BuildingChecklist.CoversWords([.. covered.Take(6)]), StringComparison.Ordinal);
        Assert.Null(BuildingChecklist.CoversWords([]));
        // a line answered by hand is never named (it isn't covered)
        draft.Choose(Marks.ElevatorsOrLifts, "Yes");
        Assert.DoesNotContain(BuildingChecklist.NoneCovers(items, draft, foldOpen: false), i => i.Mark == Marks.ElevatorsOrLifts);
    }

    [Fact]
    public void Once_ticked_it_names_the_lines_it_still_answers()
    {
        var items = Items(Model());
        var draft = new SetupDraft();
        var choices = BuildingChecklist.NoneOfTheOthersChoices(BuildingChecklist.OnScreen(items, false), draft);
        draft.StateNoneOfTheOthers(choices);
        Assert.Equal(choices.Select(c => c.Mark), BuildingChecklist.NoneCovers(items, draft, foldOpen: false).Select(i => i.Mark));
        // a line changed by hand since: no longer its statement's, no longer named
        draft.Choose(Marks.SmokeBarriers, "Yes");
        Assert.DoesNotContain(BuildingChecklist.NoneCovers(items, draft, false), i => i.Mark == Marks.SmokeBarriers);
        Assert.Equal(draft.NoneOfTheOthersCount, BuildingChecklist.NoneCovers(items, draft, false).Count);
        // nothing here answers anything: naming the lines chose nothing
        var fresh = new SetupDraft();
        _ = BuildingChecklist.CoversWords(BuildingChecklist.NoneCovers(items, fresh, false));
        Assert.All(items, i => Assert.Null(fresh.Chosen(i.Mark)));
    }

    [Fact]
    public void None_found_is_folded_under_one_heading_and_a_suggestion_stays_on_its_line()
    {
        // an elevator drawn; no ramp, no shaft found (sure)
        var items = Items(Model([new DrawnFeature(ChecklistFromModel.Elevator, "e1", "Elevator - Hydraulic : 3500 lb", "Specialty Equipment")]));
        var elevator = items.Single(i => i.Mark == Marks.ElevatorsOrLifts);
        var ramps = items.Single(i => i.Mark == Marks.NoRamps);
        var shafts = items.Single(i => i.Mark == Marks.ShaftsOrFloorOpenings);
        Assert.StartsWith("From the model: Yes", ChecklistFromModel.LineWords(elevator, null), StringComparison.Ordinal);
        Assert.Null(ChecklistFromModel.LineWords(ramps, null));
        Assert.Null(ChecklistFromModel.LineWords(shafts, null));
        var notFound = BuildingChecklist.NotFound(items, null);
        Assert.Equal(new[] { Marks.NoRamps, Marks.ShaftsOrFloorOpenings }.ToHashSet(), notFound.Select(i => i.Mark).ToHashSet());
        Assert.Equal("Not found in model", BuildingChecklist.NotFoundHeading);
        Assert.All(notFound, i => Assert.StartsWith(i.Title + ": " + ChecklistFromModel.NoneWords + ": ", BuildingChecklist.NotFoundLine(i, null), StringComparison.Ordinal));
        // the fold only moves words: what the tick covers is the same with it (a none-found line is still blank, coverable)
        Assert.Contains(BuildingChecklist.Coverable(items, null), i => i.Mark == Marks.ShaftsOrFloorOpenings);
        // a read that can't be sure stays on its line (left to the architect)
        var unsure = Items(Model() with { Drawn = [], DrawnGaps = [new DrawnGap(ChecklistFromModel.Shaft, "linked model \"L\" isn't loaded")] })
            .Single(i => i.Mark == Marks.ShaftsOrFloorOpenings);
        Assert.True(unsure.Hint?.Unsure);
        Assert.NotNull(ChecklistFromModel.LineWords(unsure, null));
    }

    [Fact]
    public void A_reading_of_none_to_confirm_stays_on_its_line_never_folded()
    {
        // GOD-97 (#572) beside GOD-87: the last check's reading of none is neither drawn nor unsure, yet it is offered to
        // confirm, first under "Use what the model shows": never folded under "Not found in model"
        var ramps = Items(Model([])).Single(i => i.Mark == Marks.NoRamps);   // the features read, no ramp: a sure "none found"
        Assert.True(BuildingChecklist.FoldsAsNotFound(ramps, null));
        var readings = new Dictionary<Guid, string> { [Marks.NoRamps.Guid] = "no floor of a room slopes" };
        var read = ramps with { Hint = ChecklistFromModel.WithReading(Marks.NoRamps, ramps.Hint, readings, "Yes") };
        Assert.True(read.Hint?.ReadNone);
        Assert.False(BuildingChecklist.FoldsAsNotFound(read, null));
        Assert.Empty(BuildingChecklist.NotFound([read], null));
        Assert.StartsWith(ChecklistFromModel.ReadNoneWords, ChecklistFromModel.LineWords(read, null), StringComparison.Ordinal);
        // answered: the reading gives way to the line's own sure "none found", said under the fold like any other's
        // (review round 2 of #611: Ramps' was said on its line while Shafts' sat in the fold)
        var draft = new SetupDraft();
        draft.Choose(Marks.NoRamps, "Yes");
        Assert.Null(ChecklistFromModel.LineWords(read, draft));
        var folded = Assert.Single(BuildingChecklist.NotFound([read], draft));
        Assert.Equal(Marks.NoRamps, folded.Mark);
        Assert.Equal($"{read.Title}: {ramps.Hint!.Words}", BuildingChecklist.NotFoundLine(folded, draft));
        Assert.StartsWith(ChecklistFromModel.NoneWords + ": ", ramps.Hint.Words, StringComparison.Ordinal);
        // a blank line again: the reading waits on its line, never folded
        Assert.Empty(BuildingChecklist.NotFound([read], new SetupDraft()));
    }

    [Fact]
    public void The_card_names_the_covered_lines_and_folds_none_found()
    {
        var step = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "MoreFactsStep.cs"));
        Assert.Contains("BuildingChecklist.NoneCovers(items, _draft, foldOpen)", step, StringComparison.Ordinal);
        Assert.Contains("BuildingChecklist.NotFound(items, _draft)", step, StringComparison.Ordinal);
        Assert.Contains("ChecklistFromModel.LineWords(i, _draft)", step, StringComparison.Ordinal);
        Assert.DoesNotContain("ChecklistFromModel.HintWords(", step, StringComparison.Ordinal);
    }
}
