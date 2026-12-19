using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Linear GOD-21, Setup's Rooms &amp; marks screen (RoomsMarks): the rooms by level, each tick's source said in
/// a chip from the very reading that ticked it (SleepingRooms.Rows: never a new detection), a count line, a folded level
/// saying what it holds, and the in-model marks less the sleeping rooms (the list above is them).</summary>
public sealed class RoomsMarksTests
{
    private static MarkedElement Room(string id, string name, string? level, bool? sleeping = null, double? area = null) => new()
    {
        UniqueId = id, BuiltInCategory = Marks.Rooms, Name = name, Number = id, Placement = RoomPlacement.Placed, LevelName = level, Area = area,
        Instance = sleeping is { } s ? new Dictionary<Guid, MarkValue> { [Marks.SleepingRoom.Guid] = new(true, s ? 1 : 0) } : new Dictionary<Guid, MarkValue>(),
    };

    private static RevitModel Model(params MarkedElement[] rooms) => new()
    {
        Document = "house.rvt", Marked = rooms, Beds = [new BedInRoom("den", "Bunk Bed", "Twin")], ProjectMarks = new Dictionary<Guid, MarkValue>(),
    };

    private static readonly RevitModel House = Model(
        Room("living", "Living", "Level 1", area: 240.4), Room("den", "Den", "Level 1", area: 96.5),
        Room("office", "Office", "Level 1", sleeping: false), Room("bed1", "Bedroom 1", "Level 2", area: 132.5),
        Room("closet", "Bedroom 1 closet", "Level 2"), Room("loft", "Loft", null, sleeping: true));

    [Fact]
    public void Each_ticks_source_is_the_reading_that_ticked_it()
    {
        var rows = SleepingRooms.Rows(House, null).ToDictionary(r => r.Id);
        Assert.Equal(RoomTickSource.Name, rows["bed1"].Source);
        Assert.Equal(RoomTickSource.Bed, rows["den"].Source);
        Assert.Equal(RoomTickSource.Marked, rows["office"].Source);
        Assert.Equal(RoomTickSource.Marked, rows["loft"].Source);
        Assert.Equal(RoomTickSource.None, rows["closet"].Source);
        Assert.Equal(RoomTickSource.None, rows["living"].Source);
        Assert.Equal(["room name", "bed drawn", "saved", "saved", null, null],
                     new[] { "bed1", "den", "office", "loft", "closet", "living" }.Select(id => RoomsMarks.Chip(rows[id])));
        // the architect's own tick over Gordium's: its chip says so
        var draft = new SetupDraft();
        draft.TickRoom("den", false);
        var den = SleepingRooms.Rows(House, draft).Single(r => r.Id == "den");
        Assert.Equal((RoomTickSource.You, "you unticked"), (den.Source, RoomsMarks.Chip(den)));
    }

    [Fact]
    public void The_rooms_by_level_their_count_and_a_folded_level_saying_what_it_holds()
    {
        var rows = SleepingRooms.Rows(House, null);
        var levels = RoomsMarks.Levels(rows);
        Assert.Equal(["Level 1", "Level 2", RoomsMarks.NoLevel], levels.Select(l => l.Level));
        Assert.Equal("3 of 6 rooms are sleeping rooms · 2 ticked from the model", RoomsMarks.Count(rows));
        Assert.Equal("LEVEL 1", RoomsMarks.LevelHeading(levels[0], folded: false));
        Assert.Equal("LEVEL 1 · 3 ROOMS, 1 TICKED", RoomsMarks.LevelHeading(levels[0], folded: true));
        Assert.Equal("1 of 1 room is a sleeping room", RoomsMarks.Count([rows.Single(r => r.Id == "loft")]));
    }

    // review round 1 of GOD-21 PR 2: "the others aren't sleeping rooms" writes No for every unticked room, a folded
    // level's too, so it is never stated while a level is folded (a "Den" slept in, out of sight, would skip egress)
    [Fact]
    public void The_others_statement_waits_for_every_level_open()
    {
        var levels = RoomsMarks.Levels(SleepingRooms.Rows(House, null));
        Assert.True(RoomsMarks.CanStateOthers(levels, new HashSet<string>()));
        Assert.True(RoomsMarks.CanStateOthers(levels, new HashSet<string> { "tab:rooms" }));
        Assert.False(RoomsMarks.CanStateOthers(levels, new HashSet<string> { RoomsMarks.FoldKey("Level 2") }));
        Assert.False(RoomsMarks.CanStateOthers(levels, new HashSet<string> { RoomsMarks.FoldKey(RoomsMarks.NoLevel) }));
        Assert.True(RoomsMarks.CanStateOthers(levels, new HashSet<string> { RoomsMarks.FoldKey("Level 9") }));   // no such level
    }

    [Fact]
    public void A_rooms_area_is_said_in_whole_square_feet_and_never_made_up()
    {
        var rows = SleepingRooms.Rows(House, null).ToDictionary(r => r.Id);
        Assert.Equal("240 sf", RoomsMarks.AreaWords(rows["living"]));
        Assert.Equal("133 sf", RoomsMarks.AreaWords(rows["bed1"]));
        Assert.Null(RoomsMarks.AreaWords(rows["closet"]));              // not read: nothing said
    }

    [Fact]
    public void The_marks_under_the_rooms_are_the_in_model_lines_less_the_sleeping_rooms()
    {
        var line = (string key) => new ChecklistLine(key, Marks.SleepingRoom, key, "things", 0, 3, ["a"], false, false, "why", "blank", [], []);
        var screen = new SetupScreen("house", [], [line(SetupSteps.SleepingRoomsKey), line("exit_door"), line("escape_opening")], [], []);
        Assert.Equal(["exit_door", "escape_opening"], RoomsMarks.Marks(screen).Select(l => l.Key));
        Assert.Equal("not set yet", RoomsMarks.MarkState(line("exit_door")));
    }
}
