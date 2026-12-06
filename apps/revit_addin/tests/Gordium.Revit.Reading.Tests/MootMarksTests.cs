using System.Text.Json;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Which escape-opening and exit-door marks the Setup checklist doesn't ask (MootMarks.cs; the labelling
/// decision, docs/decisions/2026-12-05_labelling.md): only where the law makes them moot, never where the model can't
/// tell. The checker decides again from what is sent (model_measurement/interior/moot.py, its own tests).</summary>
public sealed class MootMarksTests
{
    private static MarkValue YesNo(bool? v) => v is { } b ? new(true, b ? 1 : 0) : new(false, 0);

    private static MarkedElement Room(string id, string name, bool? sleeping = null, string? function = null) => new()
    {
        UniqueId = id, BuiltInCategory = Marks.Rooms, Name = name, Number = id, Placement = RoomPlacement.Placed,
        Instance = function is null
            ? new Dictionary<Guid, MarkValue> { [Marks.SleepingRoom.Guid] = YesNo(sleeping) }
            : new Dictionary<Guid, MarkValue> { [Marks.SleepingRoom.Guid] = YesNo(sleeping), [Marks.RoomFunction.Guid] = new(true, Text: function) },
    };

    private static MarkedElement Opening(string id, string category, bool? escape = null, bool? exit = null) => new()
    {
        UniqueId = id, BuiltInCategory = category, Name = "36\" x 80\"", Family = "Single-Flush", Number = id, TypeUniqueId = "t-" + category,
        TypeWidth = 3, TypeHeight = 6.67,
        Instance = new Dictionary<Guid, MarkValue> { [Marks.EscapeOpening.Guid] = YesNo(escape), [Marks.ExitDoor.Guid] = YesNo(exit) },
    };

    private static OpeningSides Sides(string id, string? from, string? to) => new(id, from, to, "L1", "Level 1", 0);

    private static IReadOnlyDictionary<string, MarkedElement> Rooms(params MarkedElement[] rooms) =>
        rooms.ToDictionary(r => r.UniqueId, StringComparer.Ordinal);

    private static IReadOnlyList<ChecklistLine> Lines(MarkedElement[] marked, OpeningSides[] sides) =>
        SetupChecklist.Build(new RevitModel { Document = "house.rvt", Marked = marked, ProjectMarks = new Dictionary<Guid, MarkValue>() }, sides, "house", routes: false);

    private static readonly MarkedElement Bedroom = Room("bed", "Bedroom", sleeping: true);
    private static readonly MarkedElement Closet = Room("clo", "Closet", sleeping: false);
    private static readonly MarkedElement Hall = Room("hall", "Hall");

    /// <summary>The closet door that used to leave every door and opening unread: between two rooms, its escape and exit
    /// marks aren't asked; the front door (one side no Room) and a door whose other side is unknown still are.</summary>
    [Fact]
    public void A_door_between_two_rooms_isnt_asked_and_a_door_to_the_outside_is()
    {
        MarkedElement[] marked = [Bedroom, Closet, Hall, Opening("closet", Marks.Doors), Opening("front", Marks.Doors), Opening("lost", Marks.Doors)];
        OpeningSides[] sides = [Sides("closet", "bed", "clo"), Sides("front", "hall", null), Sides("lost", "hall", "not-drawn")];
        var lines = Lines(marked, sides);
        var escape = lines.Single(l => l.Key == "escape_opening");
        var exit = lines.Single(l => l.Key == "exit_door");
        Assert.Equal(["front", "lost"], escape.Unset);
        Assert.Equal(["front", "lost"], exit.Unset);
        Assert.Equal(2, escape.Total);
        Assert.Equal(2, exit.Total);
        Assert.DoesNotContain(exit.Suggestions, s => s.Element == "closet");
        Assert.Equal("0 of 2 doors marked; 1 not asked.", SetupSteps.LineCount(exit));
        Assert.EndsWith("1 door isn't asked: " + MootMarks.ExitWhy + ".", exit.WhyAsked);
    }

    /// <summary>A mark the architect set is always counted and read, even on a door whose mark would be moot.</summary>
    [Fact]
    public void A_mark_set_is_counted_never_set_aside()
    {
        MarkedElement[] marked = [Bedroom, Closet, Opening("closet", Marks.Doors, escape: false, exit: true)];
        var lines = Lines(marked, [Sides("closet", "bed", "clo")]);
        var exit = lines.Single(l => l.Key == "exit_door");
        Assert.Equal((1, 1), (exit.Set, exit.Total));
        Assert.Equal(0, exit.NotAsked);                                   // nothing left out: the line's usual words
        Assert.Equal((1, 1), (lines.Single(l => l.Key == "escape_opening").Set, lines.Single(l => l.Key == "escape_opening").Total));
    }

    /// <summary>A Room that is or may be outdoors (a porch, a patio, a yard drawn as a Room, a function Porch) keeps its
    /// doors asked: the required exit door may open onto it.</summary>
    [Theory]
    [InlineData("Porch", null)]
    [InlineData("Screened patio", null)]
    [InlineData("SUNDECK", null)]
    [InlineData("Back Yard", null)]
    [InlineData("Room 104", "porch")]
    [InlineData("Lanai", null)]
    public void A_door_into_a_room_that_may_be_outdoors_is_asked(string name, string? function)
    {
        var rooms = Rooms(Bedroom, Room("out", name, sleeping: false, function: function));
        Assert.False(MootMarks.Exit(Sides("d", "bed", "out"), rooms));
        Assert.False(MootMarks.Escape(Sides("d", "bed", "out"), rooms, noOtherSpaces: true));
    }

    /// <summary>Where the model can't tell, the mark is asked: one side no Room, a Room not drawn, the same Room twice,
    /// no sides read.</summary>
    [Fact]
    public void Where_the_model_cant_tell_the_mark_is_asked()
    {
        var rooms = Rooms(Bedroom, Closet);
        Assert.False(MootMarks.Exit(Sides("d", "bed", null), rooms));
        Assert.False(MootMarks.Exit(Sides("d", "bed", "gone"), rooms));
        Assert.False(MootMarks.Exit(Sides("d", "bed", "bed"), rooms));
        Assert.False(MootMarks.Exit(null, rooms));
        Assert.True(MootMarks.Exit(Sides("d", "bed", "clo"), rooms));
    }

    /// <summary>A window of a Room marked not sleeping is moot only where the house has no basements, habitable attics
    /// or sleeping lofts (R319.1 asks those too); a Room not marked, or marked sleeping, is always asked.</summary>
    [Fact]
    public void A_window_of_a_room_not_sleeping_is_moot_only_with_no_basement_attic_or_loft()
    {
        var rooms = Rooms(Bedroom, Closet, Hall);
        Assert.False(MootMarks.Escape(Sides("w", "clo", null), rooms, noOtherSpaces: false));
        Assert.True(MootMarks.Escape(Sides("w", "clo", null), rooms, noOtherSpaces: true));
        Assert.True(MootMarks.Escape(Sides("w", null, "clo"), rooms, noOtherSpaces: true));
        Assert.False(MootMarks.Escape(Sides("w", "hall", null), rooms, noOtherSpaces: true));   // not marked either way
        Assert.False(MootMarks.Escape(Sides("w", "bed", null), rooms, noOtherSpaces: true));
        Assert.False(MootMarks.Exit(Sides("w", "clo", null), rooms));                            // a door to the outside
    }

    /// <summary>With the model's inside not read, no claim is sent, so no Room marked not sleeping is moot.</summary>
    [Fact]
    public void No_other_spaces_needs_every_claim_sent()
    {
        Assert.False(MootMarks.NoOtherSpaces(new RevitModel { Document = "house.rvt", Marked = [], ProjectMarks = new Dictionary<Guid, MarkValue>() }));
    }

    /// <summary>The C# words for "maybe outdoors" are every word the checker reads as such (routes/outdoor.py's roots,
    /// moot.py's MAY_BE_OUTSIDE), read from Python, never retyped: the add-in never skips a door the checker would ask.</summary>
    [Fact]
    public void The_outdoor_words_are_every_word_the_checker_reads()
    {
        var json = Env.RunCode(
            "import json, re; from model_measurement.interior import moot; from model_measurement.routes import outdoor; " +
            "roots = re.search(r'\\(\\?:([^)]*)\\)', outdoor._ROOT.pattern).group(1).split('|'); " +
            "print(json.dumps(roots + list(outdoor.OUTDOOR) + moot.MAY_BE_OUTSIDE.pattern.split('|')))");
        using var doc = JsonDocument.Parse(json);
        var python = doc.RootElement.EnumerateArray().Select(e => e.GetString()!).ToList();
        Assert.All(python, w => Assert.True(MootMarks.OutdoorWords.Any(c => w.Contains(c, StringComparison.OrdinalIgnoreCase)), w));
    }

    /// <summary>Every door between two rooms (no door to the outside drawn): the checker leaves the doors unread, so the
    /// checklist asks each as before, never a line done with nothing marked (review round 2).</summary>
    [Fact]
    public void Every_door_moot_is_asked_as_before()
    {
        MarkedElement[] marked = [Bedroom, Closet, Hall, Opening("a", Marks.Doors), Opening("b", Marks.Doors)];
        var lines = Lines(marked, [Sides("a", "bed", "clo"), Sides("b", "bed", "hall")]);
        var exit = lines.Single(l => l.Key == "exit_door");
        Assert.Equal((0, 2), (exit.Set, exit.Total));
        Assert.False(exit.Done);
        Assert.Equal(0, exit.NotAsked);
        Assert.Equal(2, lines.Single(l => l.Key == "escape_opening").Total);
    }

    /// <summary>The house's "no basements, attics or lofts" ticks leave a window of a room marked not sleeping unasked
    /// under the house law only: the Building Code's escape check never reads them, so there it is asked (review of the
    /// final commit, 2026-12-06).</summary>
    [Fact]
    public void A_room_not_sleeping_keeps_its_window_asked_under_the_building_code()
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        foreach (var m in new[] { Marks.NoBasements, Marks.NoHabitableAttics, Marks.NoSleepingLofts })
            house.ProjectMarks[m.Guid] = new(true, 1);
        var full = house.Model();
        Assert.True(MootMarks.NoOtherSpaces(full));                       // the three claims are sent
        // a bedroom's window beside it, asked either way (never every opening moot, which asks them all)
        var model = full with { Marked = [Room("k", "Kitchen", sleeping: false), Opening("kw", Marks.Windows), Bedroom, Opening("bw", Marks.Windows)] };
        OpeningSides[] sides = [Sides("kw", "k", null), Sides("bw", "bed", null)];
        var house_ = SetupChecklist.Build(model, sides, "house", routes: false).Single(l => l.Key == "escape_opening");
        Assert.Equal((1, 1), (house_.Total, house_.NotAsked));          // the house law: the kitchen's moot, not asked
        var code = SetupChecklist.Build(model, sides, "building", routes: false, buildingCode: true).Single(l => l.Key == "escape_opening");
        Assert.Equal((2, 0), (code.Total, code.NotAsked));               // the Building Code: asked
        Assert.Equal(["kw", "bw"], code.Unset);
    }
}
