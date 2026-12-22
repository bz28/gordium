using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Linear GOD-76: step 3's room chips answered on the chip itself (RoomChips). A click gives Yes and a second
/// click clears it; a No only from the chip's Mark No (or a right-click). Before GOD-76 the chips were tick boxes: a
/// double click on a blank bedroom saved "not a sleeping room" and dropped its escape-window rule (a false pass).</summary>
public sealed class RoomChipsTests
{
    private static MarkedElement Room(string id, string name, bool? sleeping = null, bool? locked = null)
    {
        var marks = new Dictionary<Guid, MarkValue>();
        if (sleeping is { } s)
            marks[Marks.SleepingRoom.Guid] = new(true, s ? 1 : 0);
        if (locked is { } l)
            marks[Marks.CanBeLocked.Guid] = new(true, l ? 1 : 0);
        return new()
        {
            UniqueId = id, BuiltInCategory = Marks.Rooms, Name = name, Number = id, Placement = RoomPlacement.Placed, LevelName = "Level 1",
            Instance = marks,
        };
    }

    private static RevitModel Model(params MarkedElement[] rooms) => new()
    {
        Document = "house.rvt", Marked = rooms, Beds = [], ProjectMarks = new Dictionary<Guid, MarkValue>(),
    };

    // a room Gordium can't read (blank), a bedroom it pre-ticks by name, a saved Yes, a saved No
    private static readonly RevitModel House = Model(Room("den", "Den"), Room("bed1", "Bedroom 1"),
                                                     Room("bed2", "Bedroom 2", sleeping: true), Room("office", "Office", sleeping: false));

    private static SetupDraft Seen(RevitModel model)
    {
        var draft = new SetupDraft();
        draft.SeeRooms(SleepingRooms.Rows(model, draft));
        return draft;
    }

    private static TickBox Chip(RevitModel model, SetupDraft draft, string id) =>
        TickBoxes.Sleeping(SleepingRooms.Rows(model, draft), draft).Boxes.Single(b => b.Id == id);

    private static ChipResult Press(RevitModel model, SetupDraft draft, string id, ChipAction action, TickBox? drawn = null) =>
        RoomChips.Press(draft, RoomsMarks.SleepingKey, Marks.SleepingRoom, drawn ?? Chip(model, draft, id), action);

    private static IReadOnlyList<MarkWrite> Writes(RevitModel model, SetupDraft draft) =>
        SleepingRooms.Writes(SleepingRooms.Rows(model, draft), draft);

    /// <summary>The bug GOD-76 fixes: a double click on a blank bedroom chip leaves it blank (on main it saved No). Both
    /// clicks land on the chip as first drawn (a double click comes before the redraw): the press reads the draft now.</summary>
    [Fact]
    public void A_double_click_on_a_blank_room_leaves_it_blank_never_no()
    {
        var draft = Seen(House);
        var drawn = Chip(House, draft, "den");
        Assert.Equal(TickAnswer.Blank, drawn.Answer);
        Press(House, draft, "den", ChipAction.Click, drawn);
        Assert.Equal(TickAnswer.Yes, Chip(House, draft, "den").Answer);          // one click: Yes
        Assert.True(Chip(House, draft, "den").Unsaved);
        Press(House, draft, "den", ChipAction.Click, drawn);                      // the second click, on the chip as drawn
        Assert.Equal(TickAnswer.Blank, Chip(House, draft, "den").Answer);
        Assert.Null(draft.RoomTick("den"));
        Assert.DoesNotContain(Writes(House, draft), x => x.Element == "den");     // nothing written: egress still waits on it
        Assert.Contains(SleepingRooms.LeftBlank(SleepingRooms.Rows(House, draft), draft), r => r.Id == "den");
    }

    [Fact]
    public void A_single_click_gives_yes_and_save_writes_yes()
    {
        var draft = Seen(House);
        Assert.Equal(ChipResult.Changed, Press(House, draft, "den", ChipAction.Click));
        Assert.Equal(TickAnswer.Yes, Chip(House, draft, "den").Answer);
        var w = Assert.Single(Writes(House, draft), x => x.Element == "den");
        Assert.Equal(1, w.Value.Integer);
    }

    [Fact]
    public void Mark_no_gives_no_and_a_click_clears_it_back_to_blank()
    {
        var draft = Seen(House);
        Press(House, draft, "den", ChipAction.MarkNo);
        Assert.Equal(TickAnswer.No, Chip(House, draft, "den").Answer);
        Assert.Equal(0, Assert.Single(Writes(House, draft), x => x.Element == "den").Value.Integer);
        Press(House, draft, "den", ChipAction.Click);                             // an unsaved No cleared: blank, not Yes
        Assert.Equal(TickAnswer.Blank, Chip(House, draft, "den").Answer);
        Assert.DoesNotContain(Writes(House, draft), x => x.Element == "den");
    }

    /// <summary>Gordium's pre-tick (Save writes it Yes) is cleared by a click to blank, never to No; a second click makes
    /// it the architect's own Yes; a double click never ends on No.</summary>
    [Fact]
    public void A_click_on_gordium_s_pre_tick_clears_it_to_blank_never_no()
    {
        var draft = Seen(House);
        var drawn = Chip(House, draft, "bed1");
        Assert.Equal((TickAnswer.Yes, true, true), (drawn.Answer, drawn.Suggested, drawn.Unsaved));
        Press(House, draft, "bed1", ChipAction.Click, drawn);
        var now = Chip(House, draft, "bed1");
        Assert.Equal(TickAnswer.Blank, now.Answer);
        Assert.Contains("Left blank by you", now.Why, StringComparison.Ordinal);
        Assert.DoesNotContain(Writes(House, draft), x => x.Element == "bed1");       // never written No
        Press(House, draft, "bed1", ChipAction.Click, drawn);
        Assert.Equal((TickAnswer.Yes, false), (Chip(House, draft, "bed1").Answer, Chip(House, draft, "bed1").Suggested));
        Assert.Equal(1, Assert.Single(Writes(House, draft), x => x.Element == "bed1").Value.Integer);
        // Mark No on a pre-tick, then a click: blank (never back to Gordium's Yes, never No)
        Press(House, draft, "bed1", ChipAction.MarkNo);
        Assert.Equal(TickAnswer.No, Chip(House, draft, "bed1").Answer);
        Press(House, draft, "bed1", ChipAction.Click);
        Assert.Equal(TickAnswer.Blank, Chip(House, draft, "bed1").Answer);
    }

    /// <summary>A saved Yes can't be written blank: a click leaves it (the page says how to change it); Mark No makes it
    /// No (saved on Save), and a click on that No takes it back to the saved Yes.</summary>
    [Fact]
    public void A_click_on_a_saved_yes_changes_nothing_and_mark_no_still_can()
    {
        var draft = Seen(House);
        Assert.Equal(ChipResult.HeldYes, Press(House, draft, "bed2", ChipAction.Click));
        Assert.Equal(TickAnswer.Yes, Chip(House, draft, "bed2").Answer);
        Assert.Null(draft.RoomTick("bed2"));
        Assert.Contains("Mark No", RoomChips.HeldWords("Bedroom 2"), StringComparison.Ordinal);
        Press(House, draft, "bed2", ChipAction.MarkNo);
        Assert.Equal(TickAnswer.No, Chip(House, draft, "bed2").Answer);
        Assert.Equal(0, Assert.Single(Writes(House, draft), x => x.Element == "bed2").Value.Integer);
        Press(House, draft, "bed2", ChipAction.Click);
        Assert.Equal((TickAnswer.Yes, false), (Chip(House, draft, "bed2").Answer, Chip(House, draft, "bed2").Unsaved));
        Assert.DoesNotContain(Writes(House, draft), x => x.Element == "bed2");
    }

    /// <summary>A saved No: a click gives Yes; a second click takes the unsaved Yes back (the saved No, nothing written).</summary>
    [Fact]
    public void A_click_on_a_saved_no_gives_yes_and_a_second_takes_it_back()
    {
        var draft = Seen(House);
        Assert.Equal(ChipResult.Unchanged, Press(House, draft, "office", ChipAction.MarkNo));
        Press(House, draft, "office", ChipAction.Click);
        Assert.Equal(TickAnswer.Yes, Chip(House, draft, "office").Answer);
        Assert.Equal(1, Assert.Single(Writes(House, draft), x => x.Element == "office").Value.Integer);
        Press(House, draft, "office", ChipAction.Click);
        Assert.Equal((TickAnswer.No, false), (Chip(House, draft, "office").Answer, Chip(House, draft, "office").Unsaved));
        Assert.DoesNotContain(Writes(House, draft), x => x.Element == "office");
    }

    /// <summary>A room the statement ("The unticked ones are No") covers: a click clears it to blank (the statement off
    /// it), never Yes-then-No by the statement coming back.</summary>
    [Fact]
    public void A_click_on_a_stated_no_clears_it_to_blank()
    {
        var draft = Seen(House);
        draft.StateNotSleeping(SleepingRooms.Uncovered(SleepingRooms.Rows(House, draft), draft));
        Assert.Equal(TickAnswer.No, Chip(House, draft, "den").Answer);
        Press(House, draft, "den", ChipAction.Click);
        Assert.Equal(TickAnswer.Blank, Chip(House, draft, "den").Answer);
        Assert.False(draft.StatedNot("den", Chip(House, draft, "den").Name));
        Press(House, draft, "den", ChipAction.Click);
        Press(House, draft, "den", ChipAction.Click);
        Assert.Equal(TickAnswer.Blank, Chip(House, draft, "den").Answer);
    }

    /// <summary>Nothing writes a No from a plain click: over every model answer, pre-tick, statement and draft answer, a
    /// click never chooses No, and what the chip shows after it is a No only where the model already holds No.</summary>
    [Fact]
    public void No_plain_click_ever_makes_a_no()
    {
        foreach (var held in new bool?[] { null, true, false })
            foreach (var pre in new[] { false, true })
                foreach (var stated in new[] { false, true })
                    foreach (var now in Enum.GetValues<ChipChoice>())
                    {
                        var (choice, _) = RoomChips.Next(held, pre, stated, now, ChipAction.Click);
                        Assert.NotEqual(ChipChoice.No, choice);
                        // the press drops the statement over the chip
                        var shown = RoomChips.Shown(held, pre, false, choice);
                        Assert.True(shown != TickAnswer.No || held == false, $"{held} {pre} {stated} {now}: {shown}");
                        var (markNo, _) = RoomChips.Next(held, pre, stated, now, ChipAction.MarkNo);
                        Assert.Equal(TickAnswer.No, RoomChips.Shown(held, pre, false, markNo));
                    }
    }

    /// <summary>Every chip of the sleeping rooms shows what RoomChips.Shown says of its inputs (the draw and the press
    /// agree on what the chip shows), and a press sequence of clicks alone never writes a No for a room not saved No.</summary>
    [Fact]
    public void The_chips_drawn_agree_with_the_state_machine_and_clicks_alone_never_write_no()
    {
        foreach (var start in new[] { 0, 1, 2, 3 })
        {
            var draft = Seen(House);
            for (var i = 0; i < 5; i++)
            {
                foreach (var id in new[] { "den", "bed1", "bed2", "office" }.Skip(start))
                    Press(House, draft, id, ChipAction.Click);
                foreach (var b in TickBoxes.Sleeping(SleepingRooms.Rows(House, draft), draft).Boxes)
                    Assert.Equal(RoomChips.Shown(b.Held, b.PreTicked, RoomChips.Stated(draft, RoomsMarks.SleepingKey, Marks.SleepingRoom, b.Id, b.Name),
                                                 RoomChips.Choice(draft, RoomsMarks.SleepingKey, Marks.SleepingRoom, b.Id, b.Name)), b.Answer);
                Assert.DoesNotContain(Writes(House, draft), w => w.Value.Integer == 0);
            }
        }
    }

    /// <summary>The same on a per-room mark's chips (Locked rooms): a double click on a blank leaves it blank; Mark No
    /// gives No; a click clears it.</summary>
    [Fact]
    public void A_locked_rooms_chip_follows_the_same_rules()
    {
        var model = Model(Room("bath", "Bath", locked: true), Room("corridor", "Corridor"));
        var line = SetupChecklist.Build(model, [], "building", routes: true).Single(l => l.Key == "can_be_locked");
        var draft = new SetupDraft();
        TickBox Box(string id) => TickBoxes.Of(line, draft).Boxes.Single(b => b.Id == id);
        var drawn = Box("corridor");
        RoomChips.Press(draft, line.Key, line.Mark, drawn, ChipAction.Click);
        Assert.Equal(TickAnswer.Yes, Box("corridor").Answer);
        RoomChips.Press(draft, line.Key, line.Mark, drawn, ChipAction.Click);
        Assert.Equal(TickAnswer.Blank, Box("corridor").Answer);
        Assert.Empty(TickBoxes.Writes(line, draft));
        RoomChips.Press(draft, line.Key, line.Mark, Box("corridor"), ChipAction.MarkNo);
        Assert.Equal(TickAnswer.No, Box("corridor").Answer);
        Assert.Equal(0, Assert.Single(TickBoxes.Writes(line, draft)).Value.Integer);
        RoomChips.Press(draft, line.Key, line.Mark, Box("corridor"), ChipAction.Click);
        Assert.Equal(TickAnswer.Blank, Box("corridor").Answer);
        Assert.Equal(ChipResult.HeldYes, RoomChips.Press(draft, line.Key, line.Mark, Box("bath"), ChipAction.Click));
        Assert.Empty(TickBoxes.Writes(line, draft));
    }

    [Fact]
    public void The_page_counts_yes_no_and_not_answered()
    {
        var draft = Seen(House);
        Assert.Equal("2 Yes · 1 No · 1 not answered", RoomChips.CountWords(TickBoxes.Sleeping(SleepingRooms.Rows(House, draft), draft)));
    }

    /// <summary>The chip never ticks itself, and passes every press through RoomChips: no tick box's own toggle, no
    /// TickRoom or TickMark with its IsChecked (main: a second click stored No).</summary>
    [Fact]
    public void The_chip_passes_every_press_to_the_state_machine()
    {
        var ui = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "RoomsStep.cs"));
        Assert.DoesNotContain("_do.TickRoom(b.Id, tick.IsChecked", ui, StringComparison.Ordinal);
        Assert.DoesNotContain("_do.TickMark(list.Mark, b.Id, b.Name, tick.IsChecked", ui, StringComparison.Ordinal);
        Assert.Contains("protected override void OnToggle() { }", ui, StringComparison.Ordinal);
        Assert.Contains("_do.Chip(list.Key, list.Mark, b, a);", ui, StringComparison.Ordinal);
        Assert.Contains("tick.Click += (_, _) => Press(ChipAction.Click);", ui, StringComparison.Ordinal);
        Assert.Contains("markNo.Click += (_, _) => Press(ChipAction.MarkNo);", ui, StringComparison.Ordinal);
        Assert.Contains("pill.MouseRightButtonUp += (_, e) =>", ui, StringComparison.Ordinal);
        var flow = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "SetupFlow.cs"));
        Assert.Contains("if (RoomChips.Press(Draft, list, mark, box, action) == ChipResult.HeldYes)", flow, StringComparison.Ordinal);
    }
}
