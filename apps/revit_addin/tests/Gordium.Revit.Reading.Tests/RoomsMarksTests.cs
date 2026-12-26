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
        Assert.Equal(["room name", "bed drawn", null, null, null, null],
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

    // ---- GOD-21's step 3 redesign (Ben, 2026-12-19): Rooms & openings ----------------------------------------------

    [Fact]
    public void The_sleeping_rooms_are_set_only_when_no_room_is_left_blank_by_the_rule_Save_writes_by()
    {
        var rows = SleepingRooms.Rows(House, null);
        var draft = new SetupDraft();
        draft.SeeRooms(rows);
        // unticked rooms with no statement are left blank: never set
        Assert.NotEmpty(SleepingRooms.LeftBlank(rows, draft));
        Assert.False(RoomsMarks.SleepingDone(rows, draft));
        Assert.StartsWith($"{SleepingRooms.LeftBlank(rows, draft).Count} not decided · ", RoomsMarks.SleepingLine(rows, draft), StringComparison.Ordinal);
        // the architect's statement covers them: set only if nothing is left blank after it
        draft.StateNotSleeping(SleepingRooms.Uncovered(rows, draft));
        Assert.Equal(SleepingRooms.LeftBlank(rows, draft).Count == 0, RoomsMarks.SleepingDone(rows, draft));
        // no room drawn is never set (nothing to check egress by)
        Assert.False(RoomsMarks.SleepingDone([], draft));
        Assert.Equal("no rooms drawn yet", RoomsMarks.SleepingLine([], draft));
    }

    [Fact]
    public void Each_line_has_its_plain_name_and_one_status_line_and_done_is_the_lines_own_rule()
    {
        ChecklistLine Line(string key, int set, int total, int suggestions = 0) =>
            new(key, Marks.EscapeOpening, "Escape opening", "windows and doors", set, total, ["a"], false, true, "why", "blank",
                [.. Enumerable.Range(0, suggestions).Select(i => new Suggestion($"e{i}", false, Marks.EscapeOpening, new MarkValue(true, 1), "Yes", $"W{i}", "big enough"))], []);
        var escape = Line("escape_opening", 0, 15, suggestions: 15);
        Assert.Equal("Escape openings", RoomsMarks.PlainName(escape));
        Assert.Equal("15 suggested · which window or door each bedroom escapes by", RoomsMarks.NeedsLine(escape));
        Assert.Equal("Unit entry doors", RoomsMarks.PlainName(Line("exit_door", 0, 3)));
        Assert.Equal("2 of 3 windows and doors not set · each dwelling’s own exit door", RoomsMarks.NeedsLine(Line("exit_door", 1, 3)));
        // a line the table doesn't know keeps its title, never a made-up name
        Assert.Equal("Escape opening", RoomsMarks.PlainName(Line("something_new", 0, 1)));
        Assert.Equal("3 of 3 windows and doors", RoomsMarks.DoneLine(Line("exit_door", 3, 3)));
        // the screen sorts by the line's own Done, the same rule as before (nothing new decides set or blank)
        Assert.Contains("l.Done, FlatTicks.Applies(l) ? FlatTicks.CardLine(l, _draft)", Env.SetupUi, StringComparison.Ordinal);
        Assert.Contains(": l.Done ? RoomsMarks.DoneLine(l)", Env.SetupUi, StringComparison.Ordinal);
        Assert.Contains(": RoomsMarks.NeedsLine(l), l)", Env.SetupUi, StringComparison.Ordinal);
        Assert.Contains("RoomsMarks.SleepingDone(_screen.Rooms, _draft)", Env.SetupUi, StringComparison.Ordinal);
        // nothing a suggestion proposes is written but by Accept; no "Do this later"
        Assert.Contains("all.Click += (_, _) => _do.Accept(l.Suggestions);", Env.SetupUi, StringComparison.Ordinal);
        Assert.DoesNotContain("Do this later", Env.SetupUi, StringComparison.Ordinal);
        Assert.Equal("Anything left blank shows as “needs review” in the results, never a pass.", RoomsMarks.BlankNote);
    }

    [Theory]
    [InlineData(0, 6, "Everything Gordium read is set.")]
    [InlineData(4, 6, "Most of it is set. 4 things need you.")]
    [InlineData(1, 6, "Most of it is set. 1 thing needs you.")]
    [InlineData(5, 2, "5 things need you.")]
    public void The_sub_line_says_how_many_things_need_you(int needs, int done, string words) =>
        Assert.Equal(words, RoomsMarks.SubLine(needs, done));

    [Fact]
    public void A_set_line_counts_only_the_values_saved_on_its_elements_never_a_blank_nor_a_guess()
    {
        // two rooms marked (office No, loft Yes); the bedroom ticked from its name and the den from its bed are guesses,
        // never saved values, and the other rooms are blank
        var line = SetupScreen.Build(House, [], null, null).Lines.Single(l => l.Key == SetupSteps.SleepingRoomsKey);
        Assert.Equal([("Not sleeping", 1), ("Sleeping", 1)], line.Saved);
        Assert.Equal(["office", "loft"], line.SavedIds);
        Assert.Equal("Sleeping 1", RoomsMarks.SavedTag(("Sleeping", 1)));
        // the screen draws them and selects only those holding a value
        Assert.Contains("ShowButton(l.SavedIds, inside, n => RoomsMarks.SelectedSavedLine(l, n)", Env.SetupUi, StringComparison.Ordinal);
        // already set: what was selected, never an instruction to set them (review round 2)
        Assert.Equal("Selected 2 rooms holding these values.", RoomsMarks.SelectedSavedLine(line with { Noun = "rooms" }, 2));
        Assert.DoesNotContain("Set", RoomsMarks.SelectedSavedLine(line, 1), StringComparison.Ordinal);
        Assert.Equal("Selected 1 holding this value.", RoomsMarks.SelectedSavedLine(line, 1));
        // none found: said so, never "Selected 0" nor an instruction
        Assert.Equal(RoomsMarks.NoneFound, RoomsMarks.SelectedSavedLine(line, 0));
        Assert.Equal(RoomsMarks.NoneFound, RoomsMarks.SelectedLine(line, 0));
        Assert.Contains("RoomsMarks.SelectedSavedLine(l, n)", Env.SetupUi, StringComparison.Ordinal);
    }

    [Fact]
    public void The_selected_line_is_written_only_once_Revit_has_selected_with_the_count_it_found()
    {
        // the line comes from the selection's callback (never before it, never when another document is active)
        // (a list page's Show in model: ShowButton writes its line in the selection's callback)
        Assert.Contains("ShowButton(l.Unset, inside, n => RoomsMarks.SelectedLine(l, n)", Env.SetupUi, StringComparison.Ordinal);
        Assert.Contains("sel.Click += (_, _) => _do.SelectHere(ids, n =>", Env.SetupUi, StringComparison.Ordinal);
        Assert.Contains("RoomsMarks.SelectedLine(l, n)", Env.SetupUi, StringComparison.Ordinal);
        Assert.DoesNotContain("RoomsMarks.SelectedLine(l),", Env.SetupUi, StringComparison.Ordinal);
        var flow = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "SetupFlow.cs"));
        var select = flow[flow.IndexOf("private static void Select(IReadOnlyList<string> uids, bool say, Action<int>? done, bool show)", StringComparison.Ordinal)..];
        Assert.True(select.IndexOf("return;", StringComparison.Ordinal) < select.IndexOf("done?.Invoke(ids.Count);", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(1, "1 window or door type to confirm from the maker’s sizes")]
    [InlineData(2, "2 window and door types to confirm from the maker’s sizes")]
    public void The_clear_opening_line_counts_one_type_in_the_singular(int left, string words)
    {
        var l = new ChecklistLine("clear_opening", Marks.EscapeOpening, "Clear opening", "window and door types", 3 - left, 3, ["a"], false, true, "why", "blank", [], []);
        Assert.Equal(words, RoomsMarks.NeedsLine(l));
        Assert.Equal("room", RoomsMarks.One("rooms"));
        Assert.Equal("window or door", RoomsMarks.One("windows and doors"));
    }
}
