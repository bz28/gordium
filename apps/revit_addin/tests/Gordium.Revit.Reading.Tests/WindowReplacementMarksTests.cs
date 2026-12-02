using System.Text.Json.Nodes;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Window replacement on an existing house (docs/decisions/2026-12-01_window_replacement.md): a window marked a
/// replacement (Gordium: Replacement window) is sent as <c>openings[].replacement</c>, Yes as true and No as false,
/// never set left out (Revit's phases would show it, but they aren't read yet); and whether the house is a bed and
/// breakfast dwelling (Gordium: Bed and breakfast) is sent as <c>building.bed_and_breakfast</c>, a value that isn't Yes
/// or No sent as typed and asked again, blank sending nothing (never read as No: a No keeps the escape windows' passes).</summary>
public sealed class WindowReplacementMarksTests
{
    private static RevitModel Model(Dictionary<Guid, MarkValue> marks) => new() { Document = "r.rvt", ProjectMarks = marks };

    private static void SetMark(FakeHouse house, string id, MarkDefinition mark, MarkValue value)
    {
        var i = house.MarkedIndex(id);
        house.Marked[i] = house.Marked[i] with { Instance = new Dictionary<Guid, MarkValue>(house.Marked[i].Instance) { [mark.Guid] = value } };
    }

    private static JsonObject Opening(InteriorReadResult read, string id) =>
        read.Interior["openings"]!.AsArray().Select(o => o!.AsObject()).Single(o => o["id"]!.GetValue<string>() == FakeHouse.Uid(id));

    [Fact]
    public void The_two_marks_are_a_windows_and_project_informations_own()
    {
        Assert.Contains(Marks.ReplacementWindow, Marks.All);
        Assert.Contains(Marks.BedAndBreakfast, Marks.All);
        Assert.Equal((MarkValueKind.YesNo, MarkBinding.Instance, "openings[].replacement"),
                     (Marks.ReplacementWindow.Kind, Marks.ReplacementWindow.Binding, Marks.ReplacementWindow.Feeds));
        Assert.Equal([Marks.Windows], Marks.ReplacementWindow.Categories);
        Assert.Equal((MarkValueKind.YesNo, MarkBinding.Instance, "building.bed_and_breakfast"),
                     (Marks.BedAndBreakfast.Kind, Marks.BedAndBreakfast.Binding, Marks.BedAndBreakfast.Feeds));
        Assert.Equal([Marks.ProjectInformation], Marks.BedAndBreakfast.Categories);
        // the reliefs never pass: the tooltip says so, and names the three sections
        foreach (var s in new[] { "R319.5", "BO105.2.2", "BO105.2.3", "BO102.6.3", "never a pass" })
            Assert.Contains(s, Marks.ReplacementWindow.Description, StringComparison.Ordinal);
        Assert.Contains("BO108.4", Marks.BedAndBreakfast.Description, StringComparison.Ordinal);
    }

    [Fact]
    public void A_replacement_window_is_sent_only_as_marked()
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        SetMark(house, "w1", Marks.ReplacementWindow, new(true, 1));
        SetMark(house, "w2", Marks.ReplacementWindow, new(true, 0));
        SetMark(house, "w3", Marks.ReplacementWindow, new(false, 0));          // never set (Revit reads 0)
        var read = InteriorReader.Read(house.Model());
        Assert.True(Opening(read, "w1")["replacement"]!.GetValue<bool>());
        Assert.False(Opening(read, "w2")["replacement"]!.GetValue<bool>());
        Assert.Null(Opening(read, "w3")["replacement"]);
        Assert.DoesNotContain(read.Notes, n => n.Field == "replacement");
        // the mark never stands in for the operation (review round 1: its block once sat between the operation's if and
        // its else, so a window with no replacement mark was said to have no operation, and one marked had no note)
        Assert.DoesNotContain(read.Notes, n => n.Field == "operation");
    }

    [Fact]
    public void A_replacement_mark_never_hides_a_missing_operation()
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        SetMark(house, "w1", Marks.ReplacementWindow, new(true, 1));
        var i = house.MarkedIndex("w1");
        house.Marked[i] = house.Marked[i] with { Type = new Dictionary<Guid, MarkValue>() };   // no operation on its type
        var read = InteriorReader.Read(house.Model());
        Assert.True(Opening(read, "w1")["replacement"]!.GetValue<bool>());
        Assert.Null(Opening(read, "w1")["operation"]);
        Assert.Contains(read.Notes, n => n.Field == "operation" && n.Part == FakeHouse.Uid("w1"));
    }

    [Fact]
    public void Bed_and_breakfast_is_sent_yes_or_no_and_blank_sends_nothing()
    {
        Assert.True(BuildingFacts.Read(Model(new() { [Marks.BedAndBreakfast.Guid] = new(true, 1) })).Building!["bed_and_breakfast"]!.GetValue<bool>());
        Assert.False(BuildingFacts.Read(Model(new() { [Marks.BedAndBreakfast.Guid] = new(true, 0) })).Building!["bed_and_breakfast"]!.GetValue<bool>());
        Assert.Null(BuildingFacts.Read(Model(new() { [Marks.BedAndBreakfast.Guid] = new(false, 0) })).Building);
        var bad = BuildingFacts.Read(Model(new() { [Marks.BedAndBreakfast.Guid] = new(true, Text: "no guests") }));
        Assert.Equal([Marks.BedAndBreakfast], bad.NotRead);
        Assert.Equal("no guests", bad.Building!["bed_and_breakfast"]!.GetValue<string>());
    }
}
