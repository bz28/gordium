using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>New building or work on an existing building (docs/decisions/2026-11-29_ny_existing_building_code.md,
/// part b): Gordium: Project work is sent as the checker reads it, "Existing building work" true and "New building"
/// false (a false here would let every Building Code pass on a renovation stand: review round 4), and the method as
/// its word; a word Gordium can't read is sent as typed (the checker says it can't read it) and asked again; blank,
/// nothing is sent.</summary>
public sealed class ProjectWorkFactsTests
{
    private static RevitModel Model(Dictionary<Guid, MarkValue> marks) => new() { Document = "w.rvt", ProjectMarks = marks };

    [Theory]
    [InlineData("Existing building work", "true")]
    [InlineData(" existing building work ", "true")]
    [InlineData("New building", "false")]
    public void Project_work_is_sent_true_for_existing_work_and_false_for_a_new_building(string typed, string sent)
    {
        var read = BuildingFacts.Read(Model(new() { [Marks.ProjectWork.Guid] = new(true, Text: typed) }));
        Assert.Empty(read.Missing);
        Assert.Empty(read.NotRead);
        Assert.Equal(sent, read.Building!["existing_building_work"]!.ToJsonString());
    }

    [Theory]
    [InlineData("Prescriptive", "prescriptive")]
    [InlineData("Work area", "work_area")]
    [InlineData("performance", "performance")]
    public void The_method_is_sent_as_its_word(string typed, string sent)
    {
        var read = BuildingFacts.Read(Model(new() { [Marks.ExistingBuildingMethod.Guid] = new(true, Text: typed) }));
        Assert.Empty(read.Missing);
        Assert.Equal(sent, read.Building!["existing_building_method"]!.GetValue<string>());
    }

    [Fact]
    public void A_word_gordium_cant_read_is_sent_as_typed_and_asked_again()
    {
        foreach (var (mark, key) in new[] { (Marks.ProjectWork, "existing_building_work"), (Marks.ExistingBuildingMethod, "existing_building_method") })
        {
            var read = BuildingFacts.Read(Model(new() { [mark.Guid] = new(true, Text: "yes") }));
            Assert.Equal([mark], read.NotRead);
            Assert.StartsWith($"{mark.Quoted} is \"yes\"", Assert.Single(read.Missing), StringComparison.Ordinal);
            Assert.Equal("yes", read.Building![key]!.GetValue<string>());
        }
    }

    /// <summary>The Existing Building Code's part c2: the alteration level as its word (Level 1 to 3), a change of
    /// occupancy and 804.1's shared exits or corridors as Yes/No, a word Gordium can't read sent as typed and asked
    /// again.</summary>
    [Theory]
    [InlineData("Level 1", "level_1")]
    [InlineData(" level 2 ", "level_2")]
    [InlineData("Level 3", "level_3")]
    public void The_alteration_level_is_sent_as_its_word(string typed, string sent)
    {
        var read = BuildingFacts.Read(Model(new() { [Marks.AlterationLevel.Guid] = new(true, Text: typed) }));
        Assert.Empty(read.Missing);
        Assert.Equal(sent, read.Building!["alteration_level"]!.GetValue<string>());
        var bad = BuildingFacts.Read(Model(new() { [Marks.AlterationLevel.Guid] = new(true, Text: "two") }));
        Assert.Equal([Marks.AlterationLevel], bad.NotRead);
        Assert.Equal("two", bad.Building!["alteration_level"]!.GetValue<string>());
    }

    [Fact]
    public void A_change_of_occupancy_and_shared_exits_are_sent_yes_or_no()
    {
        var read = BuildingFacts.Read(Model(new() { [Marks.ChangeOfOccupancy.Guid] = new(true, 1),
                                                    [Marks.SharedExitsOrCorridors.Guid] = new(true, 0) }));
        Assert.True(read.Building!["change_of_occupancy"]!.GetValue<bool>());
        Assert.False(read.Building!["shared_exits_or_corridors"]!.GetValue<bool>());
        Assert.Null(BuildingFacts.Read(Model(new() { [Marks.ChangeOfOccupancy.Guid] = new(false, 0) })).Building);
    }

    [Fact]
    public void The_groups_before_a_change_of_occupancy_are_sent_as_groups_and_a_wrong_word_as_typed()
    {
        var read = BuildingFacts.Read(Model(new() { [Marks.PreviousOccupancyGroups.Guid] = new(true, Text: "B, s-1") }));
        Assert.Empty(read.NotRead);
        Assert.Equal("[\"B\",\"S-1\"]", read.Building!["previous_occupancy_groups"]!.ToJsonString());
        var bad = BuildingFacts.Read(Model(new() { [Marks.PreviousOccupancyGroups.Guid] = new(true, Text: "garage") }));
        Assert.Equal([Marks.PreviousOccupancyGroups], bad.NotRead);
        Assert.Equal("garage", bad.Building!["previous_occupancy_groups"]!.GetValue<string>());
    }

    [Fact]
    public void Blank_sends_nothing()
    {
        var read = BuildingFacts.Read(Model(new() { [Marks.ProjectWork.Guid] = new(false, Text: null) }));
        Assert.False(read.Building?.ContainsKey("existing_building_work") ?? false);
    }
}
