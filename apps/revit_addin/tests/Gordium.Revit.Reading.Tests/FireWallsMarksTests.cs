using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>GOD-95: whether the building has a fire wall (BCNYS 706) and another fire separation: a fire barrier or
/// fire partition beyond its exit enclosures, shafts, exit passageways, corridor walls and walls between units (707.3,
/// 708.1). The model can't show what a wall is for, so the
/// architect states each: a Yes/No on Project Information, sent in the building block only when set (blank is not
/// stated, never No: a door between a rated corridor and a dwelling unit is held to the corridor's 20 minutes only where
/// both are stated No); the Setup form lists each; a card for one opens Project Information on its mark.</summary>
public sealed class FireWallsMarksTests
{
    private static RevitModel Model(Dictionary<Guid, MarkValue> marks) => new() { Document = "b.rvt", ProjectMarks = marks };

    public static TheoryData<string> Keys => new() { "fire_walls", "other_fire_separations" };

    private static MarkDefinition Of(string key) => key == "fire_walls" ? Marks.FireWalls : Marks.OtherFireSeparations;

    [Theory]
    [MemberData(nameof(Keys))]
    public void Each_is_a_yes_no_sent_only_when_set_listed_and_answering_its_card(string key)
    {
        var m = Of(key);
        Assert.Contains(m, Marks.All);
        Assert.Equal((MarkValueKind.YesNo, MarkBinding.Instance, "building." + key), (m.Kind, m.Binding, m.Feeds));
        Assert.Equal([Marks.ProjectInformation], m.Categories);
        Assert.Equal("{\"" + key + "\":true}", BuildingFacts.Read(Model(new() { [m.Guid] = new(true, 1) })).Building!.ToJsonString());
        Assert.Equal("{\"" + key + "\":false}", BuildingFacts.Read(Model(new() { [m.Guid] = new(true, 0) })).Building!.ToJsonString());
        foreach (var blank in new MarkValue?[] { null, new(false, 0), new(false) })
        {
            var marks = new Dictionary<Guid, MarkValue>();
            if (blank is { } b)
                marks[m.Guid] = b;
            Assert.Null(BuildingFacts.Read(Model(marks)).Building);           // blank: not stated, never No
        }
        var held = BuildingFacts.Read(Model(new() { [m.Guid] = new(true, 2) }));
        Assert.Equal([m], held.NotRead);                                   // neither Yes nor No: asked again
        var field = SetupScreen.Build(Model([]), [], null, null).Fields.Single(f => f.Mark == m);
        Assert.Equal(FieldKind.YesNo, field.Kind);
        Assert.False(field.Required);
        var card = new CauseCard($"field:building.{key}", CauseKind.Mark, "Say whether", [], ["r"], null, "review") { Fields = [$"building.{key}"] };
        Assert.Equal([m], CauseCards.MarksOf(card));
        Assert.Equal(CardAction.ProjectInformation, CauseCards.Action(card, null));
    }

    [Fact]
    public void The_two_marks_are_distinct_and_say_what_no_and_blank_do()
    {
        Assert.NotEqual(Marks.FireWalls.Guid, Marks.OtherFireSeparations.Guid);
        foreach (var m in new[] { Marks.FireWalls, Marks.OtherFireSeparations })
        {
            Assert.Contains("20 minutes", m.Description, StringComparison.Ordinal);
            Assert.Contains("Yes or blank: such a door needs review.", m.Description, StringComparison.Ordinal);
            Assert.Contains("in a building of one Group R where the wall's rating is stated no more than the corridor's and no more than 1 hour", m.Description, StringComparison.Ordinal);
        }
    }
}
