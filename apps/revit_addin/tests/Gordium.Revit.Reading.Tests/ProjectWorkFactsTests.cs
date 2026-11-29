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
            Assert.StartsWith($"{mark.Name} is \"yes\"", Assert.Single(read.Missing), StringComparison.Ordinal);
            Assert.Equal("yes", read.Building![key]!.GetValue<string>());
        }
    }

    [Fact]
    public void Blank_sends_nothing()
    {
        var read = BuildingFacts.Read(Model(new() { [Marks.ProjectWork.Guid] = new(false, Text: null) }));
        Assert.False(read.Building?.ContainsKey("existing_building_work") ?? false);
    }
}
