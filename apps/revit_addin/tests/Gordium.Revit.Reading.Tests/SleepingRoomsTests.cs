using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The Setup form's Sleeping rooms tab (SleepingRooms.cs, GOD-6): rooms pre-ticked from what the model shows
/// (a name that says bedroom, BR, nursery..., any case; a bed drawn in the room), each tick saying why; never a part of a
/// bedroom (its closet, its bath) pre-ticked; the architect's own ticks over Gordium's; and Save writing every room the
/// architect looked at, ticked Yes and the others No, never a room the tab wasn't shown for.</summary>
public sealed class SleepingRoomsTests
{
    private static MarkedElement Room(string id, string name, bool? sleeping = null, string? level = "Level 1") => new()
    {
        UniqueId = id, BuiltInCategory = Marks.Rooms, Name = name, Number = id, Placement = RoomPlacement.Placed, LevelName = level,
        Instance = sleeping is { } s ? new Dictionary<Guid, MarkValue> { [Marks.SleepingRoom.Guid] = new(true, s ? 1 : 0) } : new Dictionary<Guid, MarkValue>(),
    };

    private static RevitModel Model(IReadOnlyList<BedInRoom>? beds = null, params MarkedElement[] rooms) =>
        new() { Document = "house.rvt", Marked = rooms, Beds = beds ?? [], ProjectMarks = new Dictionary<Guid, MarkValue>() };

    [Theory]
    [InlineData("Bedroom 1", "Bedroom")]
    [InlineData("BEDROOM", "BEDROOM")]
    [InlineData("bedroom 2", "bedroom")]
    [InlineData("BR 2", "BR")]
    [InlineData("BR2", "BR")]
    [InlineData("MBR", "MBR")]
    [InlineData("Bdrm 3", "Bdrm")]
    [InlineData("Bed room", "Bed")]
    [InlineData("Guest Bed", "Bed")]
    [InlineData("Sleeping room", "Sleeping")]
    [InlineData("Nursery", "Nursery")]
    [InlineData("Bunk room", "Bunk")]
    [InlineData("Dorm 4", "Dorm")]
    public void A_name_that_says_sleeping_is_read_case_insensitively_as_written(string name, string word) =>
        Assert.Equal(word, SleepingRooms.NameSays(name));

    [Theory]
    [InlineData("Living")]
    [InlineData("Kitchen")]
    [InlineData("Brick storage")]          // a word starting with the letters is never the word
    [InlineData("Embroidery")]
    [InlineData("Bathroom")]
    [InlineData("Den")]
    [InlineData("")]
    [InlineData(null)]
    public void Other_names_say_nothing(string? name) => Assert.Null(SleepingRooms.NameSays(name));

    /// <summary>A part of a bedroom (its closet, its bath, its hall) is never pre-ticked, and the tab says why.</summary>
    [Theory]
    [InlineData("Bedroom 1 closet", "Bedroom", "closet")]
    [InlineData("BR 2 Bath", "BR", "Bath")]
    [InlineData("Bedroom hall", "Bedroom", "hall")]
    [InlineData("MBR WIC", "MBR", "WIC")]
    public void A_part_of_a_bedroom_is_never_read_as_one(string name, string says, string part)
    {
        Assert.Null(SleepingRooms.NameSays(name));
        Assert.Equal(new RoomNameReading(says, part), SleepingRooms.Read(name));
        var row = Assert.Single(SleepingRooms.Rows(Model(null, Room("r", name)), null));
        Assert.False(row.Ticked);
        Assert.Equal($"Not ticked: its name says {says}, but also {part}", row.Why);
    }

    [Theory]
    [InlineData("Bed-Standard", "Queen", true)]
    [InlineData("M_Bed-Box", "1525 x 2000mm", true)]
    [InlineData("Bunk Bed", "Twin", true)]
    [InlineData("Crib", null, true)]
    [InlineData("Furniture", "Sofa Bed", true)]
    [InlineData("Daybed", null, true)]
    [InlineData("Bedside Table", "Oak", false)]
    [InlineData("Sofa", "3 seat", false)]
    [InlineData(null, null, false)]
    public void A_bed_is_read_from_its_family_or_type_name(string? family, string? type, bool bed) =>
        Assert.Equal(bed, SleepingRooms.IsBed(family, type));

    /// <summary>Every room has its row, ticked from its mark, its name or a bed in it, each saying why; never a silent
    /// guess.</summary>
    [Fact]
    public void Each_room_is_ticked_or_not_with_why()
    {
        var model = Model([new BedInRoom("den", "Bunk Bed", "Twin")],
            Room("bed1", "Bedroom 1"), Room("br2", "BR 2"), Room("den", "Den"), Room("living", "Living"),
            Room("guest", "Guest", sleeping: true), Room("office", "Office", sleeping: false), Room("study", "Bedroom 3", sleeping: false));
        var rows = SleepingRooms.Rows(model, null).ToDictionary(r => r.Id);
        Assert.Equal(7, rows.Count);
        Assert.Equal((true, "Ticked because its name says Bedroom"), (rows["bed1"].Ticked, rows["bed1"].Why));
        Assert.Equal((true, "Ticked because its name says BR"), (rows["br2"].Ticked, rows["br2"].Why));
        Assert.Equal((true, "Ticked because a bed is drawn in it (Bunk Bed: Twin)"), (rows["den"].Ticked, rows["den"].Why));
        Assert.Equal((false, "Not ticked: nothing in its name or furniture says sleeping"), (rows["living"].Ticked, rows["living"].Why));
        Assert.Equal((true, "Marked a sleeping room"), (rows["guest"].Ticked, rows["guest"].Why));
        Assert.Equal((false, "Marked not a sleeping room"), (rows["office"].Ticked, rows["office"].Why));
        // the architect's own No stands, but the tab says what the name says (a bedroom marked No is worth a look)
        Assert.Equal((false, "Marked not a sleeping room, though its name says Bedroom"), (rows["study"].Ticked, rows["study"].Why));
        Assert.All(rows.Values, r => Assert.False(r.ByYou));
        Assert.All(rows.Values, r => Assert.False(string.IsNullOrWhiteSpace(r.Why)));
    }

    /// <summary>Only the rooms of the design checked: a room not placed is no row (nowhere on the plan, it isn't read),
    /// nor one demolished.</summary>
    [Fact]
    public void Only_placed_rooms_of_the_design_are_rows()
    {
        var unplaced = Room("u", "Bedroom 9") with { Placement = RoomPlacement.Unplaced };
        var rows = SleepingRooms.Rows(Model(null, Room("a", "Bedroom 1"), unplaced), null);
        Assert.Equal(["a"], rows.Select(r => r.Id));
    }

    /// <summary>The architect's tick or untick is theirs, said so, over Gordium's and over the mark.</summary>
    [Fact]
    public void The_architect_s_ticks_stand_over_gordium_s()
    {
        var model = Model(null, Room("bed1", "Bedroom 1"), Room("den", "Den"), Room("office", "Office", sleeping: false));
        var draft = new SetupDraft();
        draft.SeeRooms(SleepingRooms.Rows(model, draft));
        draft.TickRoom("bed1", false);
        draft.TickRoom("office", true);
        var rows = SleepingRooms.Rows(model, draft).ToDictionary(r => r.Id);
        Assert.Equal((false, "Unticked by you", true), (rows["bed1"].Ticked, rows["bed1"].Why, rows["bed1"].ByYou));
        Assert.Equal((true, "Ticked by you", true), (rows["office"].Ticked, rows["office"].Why, rows["office"].ByYou));
        Assert.False(rows["den"].ByYou);
        Assert.True(draft.RoomsSeen);
    }

    /// <summary>Once Save marks some rooms, the footer names the rooms it leaves blank as the tab does, "the rooms left
    /// blank", never "Sleeping rooms still need marking" beside "Marks 2 rooms as sleeping rooms" (2026-12-02: read as a
    /// contradiction), nor "not ticked" (review round 1: rooms not ticked can be marked No, by an untick or the
    /// statement); a line is many elements, so "their rules", never "its".</summary>
    [Fact]
    public void The_footer_names_the_rooms_save_leaves_blank_as_the_tab_does()
    {
        var model = Model([new BedInRoom("den", "Bed", "Queen")], Room("bed1", "Bedroom 1"), Room("den", "Den"), Room("living", "Living"));
        var draft = new SetupDraft();
        var before = PaneWords.SetupFooter(SetupScreen.Build(model, [], null, draft), draft);
        Assert.DoesNotContain(PaneWords.RoomsLeftBlank, before, StringComparison.OrdinalIgnoreCase);    // nothing shown yet
        draft.SeeRooms(SleepingRooms.Rows(model, draft));
        var screen = SetupScreen.Build(model, [], null, draft);
        Assert.Contains(SetupSteps.Of(screen, draft), s => s.Key == SetupSteps.SleepingRoomsKey && !s.Done);   // "living" is blank
        var footer = PaneWords.SetupFooter(screen, draft);
        Assert.Contains("Marks 2 rooms as sleeping rooms.", footer, StringComparison.Ordinal);
        Assert.Contains("The rooms left blank still need marking: their rules will need review.", footer, StringComparison.Ordinal);
        Assert.DoesNotContain("Sleeping rooms still need marking", footer, StringComparison.Ordinal);
        Assert.Equal("Saves 1 fact to Project Information (one undo). Sleeping rooms still need marking: their rules will need review.",
                     PaneWords.SetupFooter(1, [], ["sleeping rooms"]));
        // the statement marks the rooms not ticked No, but never one whose name says sleeping ("Bedroom 1 closet"): that
        // one is left blank, and the footer never calls it "not ticked" under the statement saying those aren't sleeping
        var closet = Model(null, Room("bed1", "Bedroom 1"), Room("living", "Living"), Room("closet", "Bedroom 1 closet"));
        var stated = new SetupDraft();
        stated.SeeRooms(SleepingRooms.Rows(closet, stated));
        stated.StateNotSleeping(SleepingRooms.Uncovered(SleepingRooms.Rows(closet, stated), stated));
        var said = PaneWords.SetupFooter(SetupScreen.Build(closet, [], null, stated), stated);
        Assert.Contains("Marks 1 room as a sleeping room and 1 as not.", said, StringComparison.Ordinal);   // never "1 room as sleeping rooms"
        Assert.Contains("The rooms left blank still need marking", said, StringComparison.Ordinal);
        Assert.DoesNotContain("not ticked", said, StringComparison.OrdinalIgnoreCase);
        // an untick marks the room No: the room left blank is the other one
        var unticked = new SetupDraft();
        unticked.SeeRooms(SleepingRooms.Rows(closet, unticked));
        unticked.TickRoom("bed1", false);
        var words = PaneWords.SetupFooter(SetupScreen.Build(closet, [], null, unticked), unticked);
        Assert.Contains("The rooms left blank still need marking", words, StringComparison.Ordinal);
        Assert.DoesNotContain("not ticked", words, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Save writes nothing for a room the tab didn't show (a room drawn after it was shown included); for one it
    /// showed, a tick is written Yes, and a room left unticked is written No only by the architect's own untick or their
    /// statement that every other room is not a sleeping room, never by Gordium (a No could hide a bedroom).</summary>
    [Fact]
    public void Save_writes_yes_for_ticks_and_no_only_on_the_architect_s_word()
    {
        var model = Model([new BedInRoom("den", "Bed", "Queen")],
            Room("bed1", "Bedroom 1"), Room("den", "Den"), Room("living", "Living"), Room("guest", "Guest", sleeping: true),
            Room("office", "Office", sleeping: false));
        var draft = new SetupDraft();
        var rows = SleepingRooms.Rows(model, draft);
        Assert.Empty(SleepingRooms.Writes(rows, draft));                     // not shown yet: nothing
        Assert.Null(SleepingRooms.SaveWords(rows, draft));
        draft.SeeRooms(rows);
        var writes = SleepingRooms.Writes(rows, draft);
        Assert.Equal([("bed1", 1), ("den", 1)], writes.Select(w => (w.Element, w.Value.Integer!.Value)));   // "living": blank
        Assert.All(writes, w => Assert.Equal(Marks.SleepingRoom, w.Mark));
        Assert.All(writes, w => Assert.False(w.OnType));
        Assert.Equal("Marks 2 rooms as sleeping rooms.", SleepingRooms.SaveWords(rows, draft));
        Assert.Equal(["living"], SleepingRooms.LeftBlank(rows, draft).Select(r => r.Id));
        // the architect's statement: the rooms left unticked are not sleeping rooms (those shown unticked now)
        Assert.Equal(["living"], SleepingRooms.Uncovered(rows, draft).Select(r => r.Id));
        draft.StateNotSleeping(SleepingRooms.Uncovered(rows, draft));
        rows = SleepingRooms.Rows(model, draft);
        Assert.Empty(SleepingRooms.Uncovered(rows, draft));
        Assert.Equal(["living"], SleepingRooms.Covered(rows, draft).Select(r => r.Id));
        Assert.Equal([("bed1", 1), ("den", 1), ("living", 0)], SleepingRooms.Writes(rows, draft).Select(w => (w.Element, w.Value.Integer!.Value)));
        Assert.Equal("Not ticked: nothing in its name or furniture says sleeping; you said it isn't one", rows.Single(r => r.Id == "living").Why);
        Assert.Empty(SleepingRooms.LeftBlank(rows, draft));
        Assert.Equal("Marks 2 rooms as sleeping rooms and 1 as not.", SleepingRooms.SaveWords(rows, draft));
        // the footer and the Save button count them too (one undo with the facts)
        var screen = SetupScreen.Build(model, [], null, draft);
        Assert.Equal(3, PaneWords.Unsaved(screen, draft));
        Assert.Contains("Marks 2 rooms as sleeping rooms and 1 as not. One undo.", PaneWords.SetupFooter(screen, draft), StringComparison.Ordinal);
        Assert.Equal("Save 3 and check", PaneWords.SaveAndCheck(PaneWords.Unsaved(screen, draft)));
        // a room drawn after the tab was shown is never written, statement or not, until the tab shows it
        var later = Model([new BedInRoom("den", "Bed", "Queen")],
            Room("bed1", "Bedroom 1"), Room("den", "Den"), Room("living", "Living"), Room("guest", "Guest", sleeping: true),
            Room("office", "Office", sleeping: false), Room("new", "Primary"), Room("new2", "Bedroom 4"));
        var laterRows = SleepingRooms.Rows(later, draft);
        Assert.DoesNotContain(SleepingRooms.Writes(laterRows, draft), w => w.Element is "new" or "new2");
        Assert.Equal(["new", "new2"], SleepingRooms.LeftBlank(laterRows, draft).Select(r => r.Id));
        // and once the tab shows them, the statement made before still doesn't cover them: never a No they didn't see
        // under it (review round 2); "Bedroom 4" is ticked from its name, "Primary" stays blank until they say
        draft.SeeRooms(laterRows);
        Assert.Equal([("new2", 1)], SleepingRooms.Writes(laterRows, draft).Where(w => w.Element is "new" or "new2").Select(w => (w.Element, w.Value.Integer!.Value)));
        Assert.Equal(["new"], SleepingRooms.Uncovered(laterRows, draft).Select(r => r.Id));
        // a room renamed out of its name's tick ("Bedroom 1" to "Study") is not covered either
        var renamed = Model([new BedInRoom("den", "Bed", "Queen")],
            Room("bed1", "Study"), Room("den", "Den"), Room("living", "Living"), Room("guest", "Guest", sleeping: true),
            Room("office", "Office", sleeping: false));
        var renamedRows = SleepingRooms.Rows(renamed, draft);
        Assert.DoesNotContain(SleepingRooms.Writes(renamedRows, draft), w => w.Element == "bed1");
        Assert.Equal(["bed1"], SleepingRooms.LeftBlank(renamedRows, draft).Select(r => r.Id));
        // and a room the statement covered, renamed since ("Living" to "Guest"), is no longer covered (review round 3)
        var guest = Model([new BedInRoom("den", "Bed", "Queen")],
            Room("bed1", "Bedroom 1"), Room("den", "Den"), Room("living", "Guest"), Room("guest", "Guest", sleeping: true),
            Room("office", "Office", sleeping: false));
        var guestRows = SleepingRooms.Rows(guest, draft);
        Assert.DoesNotContain(SleepingRooms.Writes(guestRows, draft), w => w.Element == "living");
        Assert.Equal(["living"], SleepingRooms.Uncovered(guestRows, draft).Select(r => r.Id));
        // forgotten after a Save (and by Undo changes): nothing written twice, nothing written unseen
        draft.ForgetRooms();
        Assert.False(draft.RoomsSeen);
        Assert.False(draft.OthersNotSleeping);
        Assert.Empty(SleepingRooms.Writes(SleepingRooms.Rows(model, draft), draft));
        draft.TickRoom("living", true);
        draft.Clear();
        Assert.Null(draft.RoomTick("living"));
        Assert.False(draft.RoomsSeen);
    }

    /// <summary>An untouched tab never writes a No: rows Gordium left unticked stay blank, whatever the tab showed.</summary>
    [Fact]
    public void An_untouched_tab_never_writes_no()
    {
        var model = Model(null, Room("a", "Primary"), Room("b", "Master suite"), Room("c", "Guest"), Room("d", "Bedroom 2"));
        var draft = new SetupDraft();
        draft.SeeRooms(SleepingRooms.Rows(model, draft));
        var writes = SleepingRooms.Writes(SleepingRooms.Rows(model, draft), draft);
        Assert.All(writes, w => Assert.Equal(1, w.Value.Integer));
        Assert.Equal(["d"], writes.Select(w => w.Element));
    }

    /// <summary>A room seen under one name and renamed since (or a model read again at Save that says so) is never written
    /// under what the tab showed: not its tick, not the statement's No (review round 4).</summary>
    [Fact]
    public void A_room_renamed_since_it_was_shown_is_never_written()
    {
        var shown = Model(null, Room("a", "Office"), Room("b", "Bedroom 2"));
        var draft = new SetupDraft();
        var rows = SleepingRooms.Rows(shown, draft);
        draft.SeeRooms(rows);
        draft.StateNotSleeping(SleepingRooms.Uncovered(rows, draft));
        Assert.Equal([("a", 0), ("b", 1)], SleepingRooms.Writes(rows, draft).Select(w => (w.Element, w.Value.Integer!.Value)));
        var now = Model(null, Room("a", "Bedroom 3"), Room("b", "Office 2"));   // renamed in Revit before Save read it
        Assert.Empty(SleepingRooms.Writes(SleepingRooms.Rows(now, draft), draft));
    }

    /// <summary>A room whose name says sleeping but also a part ("Master Bedroom &amp; Bath") is never in the one-click
    /// statement: it needs its own untick.</summary>
    [Fact]
    public void A_room_named_for_sleeping_is_never_in_the_statement()
    {
        var model = Model(null, Room("a", "Master Bedroom & Bath"), Room("b", "Living"));
        var rows = SleepingRooms.Rows(model, null);
        Assert.Equal(["b"], SleepingRooms.Uncovered(rows, null).Select(r => r.Id));
    }

    /// <summary>The architect's own untick of a room Gordium ticked, or of one marked a sleeping room, is written No.</summary>
    [Fact]
    public void The_architect_s_own_untick_is_written_no()
    {
        var model = Model(null, Room("bed1", "Bedroom 1"), Room("guest", "Guest", sleeping: true));
        var draft = new SetupDraft();
        draft.SeeRooms(SleepingRooms.Rows(model, draft));
        draft.TickRoom("bed1", false);
        draft.TickRoom("guest", false);
        Assert.Equal([("bed1", 0), ("guest", 0)], SleepingRooms.Writes(SleepingRooms.Rows(model, draft), draft).Select(w => (w.Element, w.Value.Integer!.Value)));
    }

    [Theory]
    [InlineData(new[] { true }, "Marks 1 room as a sleeping room.")]
    [InlineData(new[] { true, true }, "Marks 2 rooms as sleeping rooms.")]
    [InlineData(new[] { false }, "Marks 1 room as not a sleeping room.")]
    [InlineData(new[] { false, false, false }, "Marks 3 rooms as not sleeping rooms.")]
    public void What_save_does_to_the_rooms_in_words(bool[] ticks, string words)
    {
        var rows = ticks.Select((t, i) => new SleepingRoomRow("r" + i, "Room " + i, null, t, null, "", false)).ToList();
        var draft = new SetupDraft();
        draft.SeeRooms(rows);
        draft.StateNotSleeping(SleepingRooms.Uncovered(rows, draft));
        Assert.Equal(words, SleepingRooms.SaveWords(rows, draft));
    }

    /// <summary>The project's Sleeping rooms step is set once Save would leave no room blank (ticked, unticked by the
    /// architect, or stated not one), never by the tab merely being shown; the gate still waits on the marks themselves
    /// (nothing is checked on a draft).</summary>
    [Fact]
    public void The_sleeping_rooms_step_is_set_once_no_room_would_be_left_blank()
    {
        var model = Model(null, Room("bed1", "Bedroom 1"), Room("living", "Living"));
        var draft = new SetupDraft();
        Step(draft, false);
        draft.SeeRooms(SleepingRooms.Rows(model, draft));
        Step(draft, false);                                // "Living" would stay blank
        draft.StateNotSleeping(SleepingRooms.Uncovered(SleepingRooms.Rows(model, draft), draft));
        var after = Step(draft, true);
        Assert.Contains(SetupSteps.SleepingRoomsKey, after.Needed);       // the model's marks: still not set
        Assert.Equal(2, after.Rooms.Count);

        SetupScreen Step(SetupDraft d, bool done)
        {
            var screen = SetupScreen.Build(model, [], null, d);
            Assert.Equal(done, screen.Steps.Single(s => s.Key == SetupSteps.SleepingRoomsKey).Done);
            return screen;
        }
    }

    /// <summary>The Setup checklist suggests a sleeping room by the same test the tab ticks by, so the two never
    /// disagree (a closet named for its bedroom is suggested by neither).</summary>
    [Fact]
    public void The_checklist_suggests_by_the_same_test()
    {
        var model = Model(null, Room("bed1", "Bedroom 1"), Room("closet", "Bedroom 1 closet"), Room("nursery", "Nursery"));
        var screen = SetupScreen.Build(model, [], null, new SetupDraft());
        var suggested = screen.Lines.Single(l => l.Key == SetupSteps.SleepingRoomsKey).Suggestions.Select(s => s.Element).ToList();
        Assert.Equal(screen.Rooms.Where(r => r.Ticked).Select(r => r.Id), suggested);
        Assert.Equal(["bed1", "nursery"], suggested);
    }

    /// <summary>The statement counts only the rooms it covers; a room left unticked because its name says sleeping
    /// ("Bedroom 1 closet") is never covered, so the tab names it on its own line under the statement, and the count
    /// and what the tab shows unticked agree (2026-12-02: "The 3 rooms not ticked" above 4 rooms not ticked).</summary>
    [Fact]
    public void The_rooms_the_statement_leaves_out_by_name_are_named_under_it()
    {
        var model = Model(null, Room("bed1", "Bedroom 1"), Room("living", "Living"), Room("kitchen", "Kitchen"), Room("closet", "Bedroom 1 closet"));
        var draft = new SetupDraft();
        draft.SeeRooms(SleepingRooms.Rows(model, draft));
        var rows = SleepingRooms.Rows(model, draft);
        Assert.Equal(3, rows.Count(r => !r.Ticked));
        Assert.Equal(["living", "kitchen"], SleepingRooms.Uncovered(rows, draft).Select(r => r.Id));
        Assert.Equal(["closet"], SleepingRooms.LeftOutByName(rows, draft).Select(r => r.Id));
        Assert.Equal("Not in that count, as its name says Bedroom: Bedroom 1 closet. To mark it not a sleeping room, tick it and untick it.",
                     SleepingRooms.LeftOutWords(rows, draft));
        // the count and the named rooms are every room shown unticked
        Assert.Equal(rows.Count(r => !r.Ticked),
                     SleepingRooms.Uncovered(rows, draft).Count + SleepingRooms.LeftOutByName(rows, draft).Count);
        // unticked by the architect, or ticked: no longer left out
        draft.TickRoom("closet", true);
        Assert.Null(SleepingRooms.LeftOutWords(SleepingRooms.Rows(model, draft), draft));
        var setup = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "SetupView.cs"));
        Assert.Contains("if (SleepingRooms.LeftOutWords(_screen.Rooms, _draft) is { } leftOut)", setup, StringComparison.Ordinal);
    }
}
