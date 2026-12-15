using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The building checklist pre-ticked from the model (plan A2, Ben approved 2026-12-15): an elevator or lift, a ramp
/// or a shaft opening drawn in the design checked is a suggestion with what was found, taken only by the architect's
/// click; none drawn is said ("none in the model"), never suggested as none; a line the model draws one on is never
/// answered "none" by "None of the others". Each test fails when its part is taken out.</summary>
public sealed class ChecklistFromModelTests
{
    private static RevitModel Model(params DrawnFeature[] drawn) => new()
    {
        Document = "x.rvt", Marked = [], ProjectMarks = TestPlaces.Placed(null), ProjectAddress = TestPlaces.IthacaAddress,
        Phases = ["p1", "p2"], PhaseChecked = "p2", Drawn = drawn,
    };

    private static IReadOnlyList<ChecklistItem> Items(RevitModel m, SetupDraft? draft = null) =>
        BuildingChecklist.Items(SetupScreen.Build(m, [], null, draft));

    [Fact]
    public void What_is_drawn_is_suggested_with_what_was_found_and_what_isnt_is_only_said()
    {
        var m = Model(new DrawnFeature(ChecklistFromModel.Elevator, "e1", "Elevator - Hydraulic : 3500 lb", "Specialty Equipment"),
                      new DrawnFeature(ChecklistFromModel.Elevator, "e2", "Elevator - Hydraulic : 3500 lb", "Specialty Equipment"),
                      new DrawnFeature(ChecklistFromModel.Ramp, "r1", "Ramp 1", "Ramps"));
        var items = Items(m);
        var lift = items.Single(i => i.Mark == Marks.ElevatorsOrLifts).Hint!;
        Assert.Equal("Yes", lift.Value);
        Assert.Equal("2 elevators or lifts drawn: Elevator - Hydraulic : 3500 lb (Specialty Equipment)", lift.Words);
        var ramp = items.Single(i => i.Mark == Marks.NoRamps).Hint!;
        Assert.Equal("No", ramp.Value);                                         // "This house has no ramps: No": it has one
        Assert.Equal("Yes", items.Single(i => i.Mark == Marks.NoRamps).Choices.Single(c => c.Value == ramp.Value).Label);
        var shaft = items.Single(i => i.Mark == Marks.ShaftsOrFloorOpenings).Hint!;
        Assert.Null(shaft.Value);                                               // none drawn: said, never "none"
        Assert.Equal(ChecklistFromModel.NoneWords, shaft.Words);
        Assert.Null(items.Single(i => i.Mark == Marks.FireRatedGlazing).Hint);  // not read from the model at all
        // nothing is chosen by itself
        Assert.All(items, i => Assert.True(i.Blank(null)));
    }

    [Fact]
    public void None_of_the_others_never_answers_none_where_one_is_drawn()
    {
        var m = Model(new DrawnFeature(ChecklistFromModel.Shaft, "s1", "Shaft Opening", "Shaft Openings"),
                      new DrawnFeature(ChecklistFromModel.Ramp, "r1", "Ramp 1", "Ramps"));
        var draft = new SetupDraft();
        var stated = BuildingChecklist.NoneOfTheOthersChoices(Items(m, draft), draft);
        Assert.DoesNotContain(stated, x => x.Mark == Marks.ShaftsOrFloorOpenings || x.Mark == Marks.NoRamps);
        Assert.Contains((Marks.ElevatorsOrLifts, "No"), stated);                // none drawn: the statement covers it
        // the model's suggestions, taken by the click: the drawn lines alone, as suggested
        var use = ChecklistFromModel.Suggested(Items(m, draft), draft);
        Assert.Equal(2, use.Count);
        Assert.Contains((Marks.NoRamps, "No"), use);
        Assert.Contains((Marks.ShaftsOrFloorOpenings, "Yes"), use);
        // answered by the architect: no longer suggested
        draft.Choose(Marks.ShaftsOrFloorOpenings, "No");
        Assert.DoesNotContain(ChecklistFromModel.Suggested(Items(m, draft), draft), x => x.Mark == Marks.ShaftsOrFloorOpenings);
    }

    [Fact]
    public void Only_the_design_checked_and_never_when_not_read()
    {
        // demolished in the phase checked: not in the building
        var gone = Model(new DrawnFeature(ChecklistFromModel.Elevator, "e1", "Elevator", "Generic Models", PhaseDemolished: "p2"));
        Assert.Null(Items(gone).Single(i => i.Mark == Marks.ElevatorsOrLifts).Hint!.Value);
        // not read: nothing said or suggested, and "None of the others" covers the line as any blank one
        var unread = new RevitModel { Document = "x.rvt", ProjectMarks = TestPlaces.Placed(null), ProjectAddress = TestPlaces.IthacaAddress };
        Assert.All(Items(unread), i => Assert.Null(i.Hint));
        Assert.Empty(ChecklistFromModel.Of(unread));
    }

    [Theory]
    [InlineData("Elevator - Hydraulic", true)]
    [InlineData("Passenger Elevators", true)]
    [InlineData("Wheelchair Lift", true)]
    [InlineData("Escalator", true)]
    [InlineData("Moving Walk 1200", true)]
    [InlineData("Liftgate", false)]
    [InlineData("Uplift anchor", false)]
    [InlineData("Lifted slab", false)]
    [InlineData(null, false)]
    public void An_elevator_is_read_from_its_family_or_type_name_by_whole_words(string? name, bool elevator) =>
        Assert.Equal(elevator, ChecklistFromModel.IsElevator(name));
}
