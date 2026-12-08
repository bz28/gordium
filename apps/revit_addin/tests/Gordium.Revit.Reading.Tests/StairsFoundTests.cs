using System.Text.Json.Nodes;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>
/// The stairs found (2026-12-08, the live eval on real permit models: no model's stairs were read, every one for want of
/// the architect's tick "these are all the stairs", or beside a shelf, a dispenser or a smoke detector in Generic
/// Models). Revit's own stairs are read flight by flight without the tick (<c>stairs_found</c>), each measured as any;
/// the list of the building's stairs (<c>stairs</c>) is still sent only on the tick with nothing that could hide one, so
/// no rule over every stair passes and nothing reads "no stairs" (never a false pass). Guards stay unread.
/// </summary>
public sealed class StairsFoundTests
{
    private const string Two = "2_two_story_small_window";

    [Fact]
    public void Without_the_tick_the_stairs_drawn_are_read_as_found_never_as_all()
    {
        var ticked = InteriorReader.Read(FakeHouse.Draw(Two).Model());
        var house = FakeHouse.Draw(Two);
        house.ProjectMarks.Remove(Marks.AllStairs.Guid);
        var read = InteriorReader.Read(house.Model());
        Assert.Null(read.Interior["stairs"]);                                     // never the building's stairs
        var found = read.Interior["stairs_found"]!.AsArray();
        // each flight exactly as read with the tick (the same reading, only not known to be all)
        Assert.Equal(ticked.Interior["stairs"]!.ToJsonString(), found.ToJsonString());
        Assert.Equal(1, read.StairsFound);
        var why = Assert.Single(read.StairsNotRead);
        Assert.StartsWith("Gordium: These are all the stairs is not set on Project Information", why, StringComparison.Ordinal);
        Assert.Equal(why, Assert.Single(read.Interior["stairs_not_complete"]!.AsArray())!.GetValue<string>());
        // guards stay on their own tick and the stairs read as all (a railing along a stair found may be one)
        Assert.Null(read.Interior["guards"]);
        Assert.Contains("1 flight found and read, but not known to be every stair", ResultText.InsideWords(read), StringComparison.Ordinal);
    }

    [Fact]
    public void Beside_something_that_may_be_a_stair_the_stairs_drawn_are_found_only()
    {
        var house = FakeHouse.Draw(Two);
        house.StairCandidates.Add(new("gm", "OST_GenericModel", "Shelving", "a loadable family"));
        var read = InteriorReader.Read(house.Model());
        Assert.Null(read.Interior["stairs"]);
        Assert.Single(read.Interior["stairs_found"]!.AsArray());
        Assert.Contains(read.Interior["stairs_not_complete"]!.AsArray(), w => w!.GetValue<string>().Contains("\"Shelving\"", StringComparison.Ordinal));
    }

    [Fact]
    public void With_the_tick_and_nothing_hiding_one_the_stairs_are_all_as_before()
    {
        var read = InteriorReader.Read(FakeHouse.Draw(Two).Model());
        Assert.NotNull(read.Interior["stairs"]);
        Assert.Null(read.Interior["stairs_found"]);
        Assert.Null(read.Interior["stairs_not_complete"]);
        Assert.Equal(0, read.StairsFound);
    }

    [Fact]
    public void No_stair_drawn_sends_nothing_found_never_none()
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        house.ProjectMarks.Remove(Marks.AllStairs.Guid);
        var read = InteriorReader.Read(house.Model());
        Assert.Null(read.Interior["stairs"]);
        Assert.Null(read.Interior["stairs_found"]);                              // never stairs_found: []
        // the stairs not readable at all: nothing found is sent
        var unread = FakeHouse.Draw(Two);
        unread.ProjectMarks.Remove(Marks.AllStairs.Guid);
        var model = unread.Model();
        Assert.Null(InteriorReader.Read(model with { Interior = model.Interior! with { Stairs = null } }).Interior["stairs_found"]);
    }

    [Fact]
    public void Stated_none_beside_a_stair_drawn_sends_nothing_found()
    {
        // "This house has no stairs" Yes with a stair drawn: the two disagree, so neither is taken (as before)
        var house = FakeHouse.Draw(Two);
        house.ProjectMarks[Marks.NoStairs.Guid] = new(true, 1);
        var read = InteriorReader.Read(house.Model());
        Assert.Null(read.Interior["stairs"]);
        Assert.Null(read.Interior["stairs_found"]);
    }
}
