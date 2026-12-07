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
        Assert.False(MootMarks.Escape(Sides("d", "bed", "out"), rooms));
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

    /// <summary>A window or door of a single Room is always asked by the checklist, even one marked not a sleeping room:
    /// whether the house law governs (where the checker may set it aside) is the checker's to decide (review of the
    /// final commit, 2026-12-06).</summary>
    [Fact]
    public void A_window_of_one_room_is_always_asked()
    {
        var rooms = Rooms(Bedroom, Closet, Hall);
        Assert.False(MootMarks.Escape(Sides("w", "clo", null), rooms));
        Assert.False(MootMarks.Escape(Sides("w", null, "clo"), rooms));
        Assert.False(MootMarks.Escape(Sides("w", "bed", null), rooms));
        Assert.True(MootMarks.Escape(Sides("w", "bed", "clo"), rooms));
    }

    /// <summary>An outdoor space drawn as a Room (a window well, an areaway, a bulkhead, an "Ext." stair or landing, a
    /// walkway, a fire escape) keeps its windows and doors asked; a stairwell or a wellness room doesn't (the labelling
    /// eval, 2026-12-06).</summary>
    [Theory]
    [InlineData("Window Well", true)]
    [InlineData("Areaway", true)]
    [InlineData("Bulkhead", true)]
    [InlineData("Ext. Stair", true)]
    [InlineData("EXT LANDING", true)]
    [InlineData("Walkway", true)]
    [InlineData("Fire-escape", true)]
    [InlineData("Sidewalk", true)]
    [InlineData("WindowWell", true)]
    [InlineData("Window_Well", true)]
    [InlineData("Lightwell", true)]
    [InlineData("Fire_Escape", true)]
    [InlineData("Ext_Stair", true)]
    [InlineData("Extension", false)]
    [InlineData("Stairwell", false)]
    [InlineData("Wellness room", false)]
    [InlineData("Next room", false)]
    public void An_outdoor_space_drawn_as_a_room_keeps_its_openings_asked(string name, bool outdoors)
    {
        var space = Room("sp", name);
        Assert.Equal(outdoors, MootMarks.MayBeOutdoors(space));
        Assert.Equal(!outdoors, MootMarks.Escape(Sides("w", "bed", "sp"), Rooms(Bedroom, space)));
    }

    /// <summary>A Room's number is read too, as the checker reads "Name (Number)": "Entry" numbered "EXT-1" may be
    /// outdoors, so its openings stay asked (review round 2 of the labelling eval, 2026-12-06).</summary>
    [Fact]
    public void A_room_numbered_as_outdoors_keeps_its_openings_asked()
    {
        var entry = Room("EXT-1", "Entry");
        Assert.True(MootMarks.MayBeOutdoors(entry));
        Assert.False(MootMarks.Escape(Sides("w", "bed", "EXT-1"), Rooms(Bedroom, entry)));
        Assert.False(MootMarks.MayBeOutdoors(Room("101", "Entry")));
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

    /// <summary>With the house's "no basements, attics or lofts" ticks sent, a window of a room marked not sleeping is
    /// still asked, under either code: the Building Code's check never reads those ticks, and the form can't always
    /// tell which code governs (3 or more attached units, more than 3 stories: code_scope.decide). Review of the final
    /// commit, 2026-12-06.</summary>
    [Fact]
    public void A_room_not_sleeping_keeps_its_window_asked_whatever_the_ticks()
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        foreach (var m in new[] { Marks.NoBasements, Marks.NoHabitableAttics, Marks.NoSleepingLofts })
            house.ProjectMarks[m.Guid] = new(true, 1);
        var model = house.Model() with { Marked = [Room("k", "Kitchen", sleeping: false), Opening("kw", Marks.Windows), Bedroom, Opening("bw", Marks.Windows)] };
        OpeningSides[] sides = [Sides("kw", "k", null), Sides("bw", "bed", null)];
        foreach (var code in new[] { false, true })
        {
            var line = SetupChecklist.Build(model, sides, "house", routes: false, buildingCode: code).Single(l => l.Key == "escape_opening");
            Assert.Equal((2, 0), (line.Total, line.NotAsked));
            Assert.Equal(["kw", "bw"], line.Unset);
        }
        // and the line's blank words (the mark's own text, its Revit tooltip) never call that window exempt
        Assert.DoesNotContain("not a sleeping room", Marks.EscapeOpening.Description, StringComparison.Ordinal);
    }
}
