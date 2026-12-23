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

    /// <summary>Pane render 05c's words (its two-storey house, the statement made): the head counts the closet, named for
    /// its bedroom, as the one still not answered, and the line under the statement names it (the render reads both).</summary>
    [Fact]
    public void With_the_statement_the_head_counts_the_closet_not_answered_and_the_line_names_it()
    {
        static MarkedElement R(string id, string name, string number, bool? sleeping = null) => new()
        {
            UniqueId = id, BuiltInCategory = Marks.Rooms, Name = name, Number = number, Placement = RoomPlacement.Placed, LevelName = "Level 1",
            Instance = sleeping is { } s ? new Dictionary<Guid, MarkValue> { [Marks.SleepingRoom.Guid] = new(true, s ? 1 : 0) } : new Dictionary<Guid, MarkValue>(),
        };
        var house = Model(R("living", "Living", "101"), R("kitchen", "Kitchen", "102"), R("den", "Den", "103"), R("office", "Office", "104", false),
                          R("bed1", "Bedroom 1", "201"), R("bed2", "BR 2", "202"), R("closet", "Bedroom 1 closet", "203"), R("nursery", "Nursery", "204"),
                          R("bath", "Bath", "205")) with { Beds = [new BedInRoom("den", "Bunk Bed", "Twin")] };
        var stated = Seen(house);
        stated.StateNotSleeping(SleepingRooms.Uncovered(SleepingRooms.Rows(house, stated), stated));
        var rows = SleepingRooms.Rows(house, stated);
        Assert.Equal("4 Yes · 4 No · 1 not answered", RoomChips.CountWords(TickBoxes.Sleeping(rows, stated)));
        Assert.Equal("Not in that count, as its name says Bedroom: Bedroom 1 closet (203). To mark it not a sleeping room, use its Mark No.",
                     SleepingRooms.LeftOutWords(rows, stated));
    }

    /// <summary>Review round 1 of GOD-76: a pre-tick the architect cleared stays blank after a Save of the page (or
    /// Accept, or Save and check), which forget the draft's written answers: before the fix the clear went with them, the
    /// room (still blank in the model) was pre-ticked again, and the next Save wrote the Yes they had cleared.</summary>
    [Fact]
    public void A_cleared_pre_tick_stays_blank_after_a_save_and_is_never_written_yes()
    {
        foreach (var forget in new Action<SetupDraft>[] { d => d.ForgetRooms(), d => d.ForgetList(null) })
        {
            var draft = Seen(House);
            Press(House, draft, "bed1", ChipAction.Click);                        // Gordium's pre-tick cleared
            Press(House, draft, "den", ChipAction.Click);                         // and a Yes, written by the Save
            Assert.DoesNotContain(Writes(House, draft), x => x.Element == "bed1");
            forget(draft);                                                        // the Save wrote the page whole
            Assert.Null(draft.RoomTick("den"));                                   // the written Yes forgotten (the model holds it)
            Assert.Equal(TickAnswer.Blank, Chip(House, draft, "bed1").Answer);   // the clear kept
            draft.SeeRooms(SleepingRooms.Rows(House, draft));                     // the page drawn again
            Assert.DoesNotContain(Writes(House, draft), x => x.Element == "bed1");   // the next Save writes no Yes
            Press(House, draft, "bed1", ChipAction.Click);                        // the architect's own Yes again
            Assert.Equal(1, Assert.Single(Writes(House, draft), x => x.Element == "bed1").Value.Integer);
        }
        var undone = Seen(House);
        Press(House, undone, "bed1", ChipAction.Click);
        undone.Clear();                                                           // Undo changes: every answer taken back
        undone.SeeRooms(SleepingRooms.Rows(House, undone));
        Assert.Equal(TickAnswer.Yes, Chip(House, undone, "bed1").Answer);
    }

    /// <summary>Review round 2: a "left blank" kept from a pre-tick that is gone (its bed deleted since) is no answer: a
    /// click on the No the statement shows clears it, never a Yes.</summary>
    [Fact]
    public void A_left_blank_from_a_pre_tick_no_longer_there_reads_as_no_answer()
    {
        var withBed = Model(Room("den", "Den"), Room("hall", "Hall")) with { Beds = [new BedInRoom("den", "Bunk Bed", "Twin")] };
        var draft = Seen(withBed);
        Press(withBed, draft, "den", ChipAction.Click);                          // the pre-tick cleared: left blank
        var noBed = Model(Room("den", "Den"), Room("hall", "Hall"));            // the bed deleted in Revit
        draft.SeeRooms(SleepingRooms.Rows(noBed, draft));
        draft.StateNotSleeping(SleepingRooms.Uncovered(SleepingRooms.Rows(noBed, draft), draft));
        Assert.Equal(TickAnswer.No, Chip(noBed, draft, "den").Answer);          // the page and the chip say No
        Press(noBed, draft, "den", ChipAction.Click);                            // a click on that No
        Assert.NotEqual(TickAnswer.Yes, Chip(noBed, draft, "den").Answer);      // clears it, never a Yes
    }

    /// <summary>Review round 1 of GOD-76: the statement "The unticked ones are No" never covers a pre-tick the architect
    /// cleared (a bed drawn in the Den): it needs its own Mark No, as a room whose name says sleeping does. Before the
    /// fix the cleared Den was counted, covered and written No.</summary>
    [Fact]
    public void The_statement_never_covers_a_cleared_pre_tick()
    {
        var model = Model(Room("den", "Den"), Room("hall", "Hall")) with { Beds = [new BedInRoom("den", "Bunk Bed", "Twin")] };
        var draft = Seen(model);
        Assert.Equal((TickAnswer.Yes, true), (Chip(model, draft, "den").Answer, Chip(model, draft, "den").PreTicked));
        Press(model, draft, "den", ChipAction.Click);                             // the bed's pre-tick cleared
        var rows = SleepingRooms.Rows(model, draft);
        Assert.Equal(["hall"], SleepingRooms.Uncovered(rows, draft).Select(r => r.Id));
        Assert.Contains("you cleared Gordium's tick on it: Den", SleepingRooms.LeftOutWords(rows, draft), StringComparison.Ordinal);
        draft.StateNotSleeping(rows);                                             // even stated over every room shown
        rows = SleepingRooms.Rows(model, draft);
        Assert.DoesNotContain(SleepingRooms.Writes(rows, draft), x => x.Element == "den");
        Assert.DoesNotContain(SleepingRooms.Covered(rows, draft), x => x.Id == "den");
        Assert.Contains(SleepingRooms.Writes(rows, draft), x => x.Element == "hall" && x.Value.Integer == 0);
        var den = Chip(model, draft, "den");
        Assert.Equal(TickAnswer.Blank, den.Answer);
        Assert.Equal(RoomChips.Shown(den.Held, den.PreTicked, RoomChips.Stated(draft, RoomsMarks.SleepingKey, Marks.SleepingRoom, "den", den.Name),
                                     RoomChips.Choice(draft, RoomsMarks.SleepingKey, Marks.SleepingRoom, "den", den.Name)), den.Answer);
        Assert.Equal("left blank by you", RoomsMarks.Chip(rows.Single(r => r.Id == "den")));
        // a pre-tick never cleared, under a statement made over it: the chip and the row both say Yes (never the statement's No)
        var fresh = Seen(model);
        fresh.StateNotSleeping(SleepingRooms.Rows(model, fresh));
        var chip = Chip(model, fresh, "den");
        Assert.Equal(TickAnswer.Yes, chip.Answer);
        Assert.Equal(TickAnswer.Yes, RoomChips.Shown(chip.Held, chip.PreTicked, true, ChipChoice.None));
        // its own Mark No still gives No
        Press(model, draft, "den", ChipAction.MarkNo);
        Assert.Equal(0, Assert.Single(Writes(model, draft), x => x.Element == "den").Value.Integer);
    }

    /// <summary>Review round 1 of GOD-76: a double click's second press is never taken on a chip or its Mark No (the
    /// chip is drawn again after the first, and the second landed on this chip's No or on the next chip), nor a double
    /// right-click's; a screen reader's Toggle is the same press as a click (before the fix it did nothing).</summary>
    [Fact]
    public void A_chip_ignores_a_double_click_s_second_press_and_takes_a_screen_reader_s_toggle()
    {
        Assert.True(SetupPages.SecondClick(2));
        Assert.False(SetupPages.SecondClick(1));
        var ui = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "RoomsStep.cs")).Replace("\r\n", "\n", StringComparison.Ordinal);
        var chip = ui[ui.IndexOf("private W.UIElement Box(TickList list, TickBox b)", StringComparison.Ordinal)..];
        chip = chip[..chip.IndexOf("\n    }\n", StringComparison.Ordinal)];
        // a double click ends where it began (orchestrator, Dec 22): its second press undoes the first wherever it lands on
        // the page (review rounds 2-3: the chip redrawn wider can wrap, leaving the pointer over nothing or a margin),
        // caught by the page body itself (hit-testable: a transparent background), and any first press forgets an earlier one
        Assert.Contains("_body.Background = M.Brushes.Transparent;\n        _body.PreviewMouseLeftButtonDown += ChipSecondPress;", ui, StringComparison.Ordinal);
        // and on the foot, pinned outside the body and redrawn taller by the first click (orchestrator round 2): an armed
        // second press there undoes the click, and no foot button ever takes a second press (All No, Save)
        Assert.Contains("PageFoot = l is not null && FlatTicks.Applies(l) ? FlatFoot(i, l) : Foot(i);", ui, StringComparison.Ordinal);
        Assert.Contains("PageFoot.PreviewMouseLeftButtonDown += FootPress;", ui, StringComparison.Ordinal);
        // never its own fill written over: the foot keeps the theme's surface, as the form footer (round 3: a Transparent
        // set before the foot joined the tree replaced the bg.surface reference with the pane's beige)
        Assert.DoesNotContain("PageFoot.Background", ui, StringComparison.Ordinal);
        foreach (var maker in new[] { "private C.Border Foot(Item i)", "private C.Border FlatFoot(Item i, ChecklistLine l)" })
        {
            var body = ui[ui.IndexOf(maker, StringComparison.Ordinal)..];
            body = body[..body.IndexOf("\n    }\n", StringComparison.Ordinal)];
            Assert.Contains("foot.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgSurface);", body, StringComparison.Ordinal);
        }
        var foot = ui[ui.IndexOf("private static void FootPress(", StringComparison.Ordinal)..];
        foot = foot[..foot.IndexOf("\n    }\n", StringComparison.Ordinal)];
        Assert.Contains("ChipSecondPress(sender, e);\n        if (!e.Handled && SetupPages.SecondClick(e.ClickCount))\n            e.Handled = true;", foot, StringComparison.Ordinal);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(ui, @"PageFoot = "));     // one place sets the foot
        var second = ui[ui.IndexOf("private static void ChipSecondPress(", StringComparison.Ordinal)..];
        second = second[..second.IndexOf("\n    }\n", StringComparison.Ordinal)];
        Assert.Contains("if (!SetupPages.SecondClick(e.ClickCount))\n        {\n            _lastChipClick = null;", second, StringComparison.Ordinal);
        Assert.Contains("if (undo is not null && RoomChips.WithinDoubleClick(_lastChipClickAt, Environment.TickCount64, RoomChips.DoubleClickWindow(GetDoubleClickTime())))\n        {\n            e.Handled = true;\n            undo();", second, StringComparison.Ordinal);
        // a chip still never takes a double click's second press itself; only its own mouse press arms the undo (a key or
        // a screen reader's Toggle never: review round 2)
        Assert.Contains("if (SetupPages.SecondClick(e.ClickCount))\n                e.Handled = true;\n            else\n                byMouse = true;", chip, StringComparison.Ordinal);
        Assert.Contains("_lastChipClick = mouse ? () => _do.ChipBack(list.Key, list.Mark, b) : null;", chip, StringComparison.Ordinal);
        Assert.Contains("pill.MouseLeave += (_, _) => byMouse = false;", chip, StringComparison.Ordinal);
        Assert.Contains("pill.AddHandler(W.UIElement.MouseLeftButtonUpEvent, new System.Windows.Input.MouseButtonEventHandler((_, _) => byMouse = false), handledEventsToo: true);", chip, StringComparison.Ordinal);
        // a second press long after (a double click begun off any chip) never undoes that chip
        Assert.True(RoomChips.WithinDoubleClick(1_000, 1_400, RoomChips.DoubleClickWindow(500)));
        Assert.False(RoomChips.WithinDoubleClick(1_000, 3_000, RoomChips.DoubleClickWindow(500)));
        Assert.False(RoomChips.WithinDoubleClick(0, 100, RoomChips.DoubleClickWindow(500)));
        // the second press undoes the first (RoomChips.Restore), never presses again
        Assert.Contains("_do.ChipBefore(list.Key, list.Mark, b);", chip, StringComparison.Ordinal);
        Assert.Contains("pill.PreviewMouseRightButtonDown += (_, e) => right = !SetupPages.SecondClick(e.ClickCount);", chip, StringComparison.Ordinal);
        Assert.Contains("if (mine)\n                Press(ChipAction.MarkNo);", chip, StringComparison.Ordinal);
        Assert.Contains("protected override void OnToggle() => Pressed?.Invoke();", ui, StringComparison.Ordinal);
        Assert.Contains("protected override void OnClick() => Pressed?.Invoke();", ui, StringComparison.Ordinal);
    }

    /// <summary>The chip never ticks itself, and passes every press through RoomChips: no tick box's own toggle, no
    /// TickRoom or TickMark with its IsChecked (main: a second click stored No).</summary>
    [Fact]
    public void The_chip_passes_every_press_to_the_state_machine()
    {
        var ui = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "RoomsStep.cs"));
        Assert.DoesNotContain("_do.TickRoom(b.Id, tick.IsChecked", ui, StringComparison.Ordinal);
        Assert.DoesNotContain("_do.TickMark(list.Mark, b.Id, b.Name, tick.IsChecked", ui, StringComparison.Ordinal);
        Assert.DoesNotContain("protected override void OnToggle() { }", ui, StringComparison.Ordinal);
        Assert.Contains("_do.Chip(list.Key, list.Mark, b, a);", ui, StringComparison.Ordinal);
        Assert.Contains("tick.Pressed = () =>\n        {\n            _do.ChipBefore(list.Key, list.Mark, b);", ui.Replace("\r\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Contains("markNo.Click += (_, _) => Press(ChipAction.MarkNo);", ui, StringComparison.Ordinal);
        Assert.Contains("pill.MouseRightButtonUp += (_, e) =>", ui, StringComparison.Ordinal);
        var flow = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "SetupFlow.cs"));
        Assert.Contains("if (RoomChips.Press(Draft, list, mark, box, action) == ChipResult.HeldYes)", flow, StringComparison.Ordinal);
        Assert.Contains("RoomChips.Restore(Draft, list, mark, box, c.Before);", flow, StringComparison.Ordinal);    // a double click undone, never pressed twice
        Assert.Contains("ChipBefore = (list, mark, box) => _chipBefore = (list, box.Id, RoomChips.Capture(Draft, list, mark, box)),", flow, StringComparison.Ordinal);
    }

    private static MarkedElement MarkRoom(string id, string name, MarkDefinition mark, bool? value)
    {
        var room = Room(id, name);
        if (value is { } v)
            room = room with { Instance = new Dictionary<Guid, MarkValue>(room.Instance) { [mark.Guid] = new(true, v ? 1 : 0) } };
        return room;
    }

    /// <summary>A double click: the first press, then the second undoing it (as the add-in does: SetupFlow's ChipBefore,
    /// Chip, ChipBack), both on the chip as first drawn.</summary>
    private static void DoubleClick(SetupDraft draft, string list, MarkDefinition mark, TickBox drawn)
    {
        var before = RoomChips.Capture(draft, list, mark, drawn);
        RoomChips.Press(draft, list, mark, drawn, ChipAction.Click);
        RoomChips.Restore(draft, list, mark, drawn, before);
    }

    /// <summary>Review round 1 of GOD-76 (P1): a double click on a chip showing an unsaved No, from the statement or from
    /// Mark No, ends on that No, never an unsaved Yes Save writes (pressed twice it went No → blank → Yes; on Rooms you
    /// pass through a Yes loosens the route check). Every chip list, both kinds of No, and a blank.</summary>
    [Theory]
    [InlineData("can_be_locked", "stated")]
    [InlineData("can_be_locked", "mark_no")]
    [InlineData("can_be_locked", "blank")]
    [InlineData("can_be_locked", "own_yes")]
    [InlineData("can_be_locked", "saved_no")]
    [InlineData("can_be_locked", "mark_no_over_saved_yes")]
    [InlineData("pass_through", "own_yes")]
    [InlineData("pass_through", "saved_no")]
    [InlineData("pass_through", "mark_no_over_saved_yes")]
    [InlineData("pass_through", "stated")]
    [InlineData("pass_through", "mark_no")]
    [InlineData("pass_through", "blank")]
    public void A_double_click_on_a_mark_chip_ends_where_it_began(string key, string start)
    {
        var mark = key == "can_be_locked" ? Marks.CanBeLocked : Marks.PassThrough;
        var model = Model(MarkRoom("bath", "Bath", mark, true), MarkRoom("corridor", "Corridor", mark, null), MarkRoom("store", "Store", mark, false));
        var id = start switch { "saved_no" => "store", "mark_no_over_saved_yes" => "bath", _ => "corridor" };
        var line = SetupChecklist.Build(model, [], "building", routes: true).Single(l => l.Key == key);
        var draft = new SetupDraft();
        TickBox Box(string id) => TickBoxes.Of(line, draft).Boxes.Single(b => b.Id == id);
        if (start == "stated")
            draft.StateMarksNo(mark, [(id, Box(id).Name)]);
        else if (start is "mark_no" or "mark_no_over_saved_yes")
            RoomChips.Press(draft, key, mark, Box(id), ChipAction.MarkNo);
        else if (start == "own_yes")
            RoomChips.Press(draft, key, mark, Box(id), ChipAction.Click);
        var was = Box(id).Answer;
        Assert.Equal(start switch { "blank" => TickAnswer.Blank, "own_yes" => TickAnswer.Yes, _ => TickAnswer.No }, was);
        var writes = TickBoxes.Writes(line, draft).Select(w => (w.Element, w.Value.Integer)).ToList();
        DoubleClick(draft, key, mark, Box(id));
        Assert.Equal(was, Box(id).Answer);
        Assert.Equal(writes, TickBoxes.Writes(line, draft).Select(w => (w.Element, w.Value.Integer)).ToList());
        if (was != TickAnswer.Yes)
            Assert.DoesNotContain(TickBoxes.Writes(line, draft), w => w.Element == id && w.Value.Integer == 1);
        Assert.Equal(start == "stated", RoomChips.Stated(draft, key, mark, id, Box(id).Name));
    }

    /// <summary>The same on the Sleeping rooms chips: a stated No, a Mark No, a blank and Gordium's pre-tick each end as
    /// they began after a double click; nothing Save writes changes.</summary>
    [Theory]
    [InlineData("stated")]
    [InlineData("mark_no")]
    [InlineData("blank")]
    [InlineData("pre_ticked")]
    [InlineData("own_yes")]
    [InlineData("saved_no")]
    [InlineData("mark_no_over_saved_yes")]
    public void A_double_click_on_a_sleeping_chip_ends_where_it_began(string start)
    {
        var draft = Seen(House);
        var id = start switch { "pre_ticked" => "bed1", "saved_no" => "office", "mark_no_over_saved_yes" => "bed2", _ => "den" };
        if (start == "stated")
            draft.StateNotSleeping(SleepingRooms.Uncovered(SleepingRooms.Rows(House, draft), draft));
        else if (start is "mark_no" or "mark_no_over_saved_yes")
            Press(House, draft, id, ChipAction.MarkNo);
        else if (start == "own_yes")
            Press(House, draft, id, ChipAction.Click);
        var was = Chip(House, draft, id).Answer;
        var writes = Writes(House, draft).Select(w => (w.Element, w.Value.Integer)).ToList();
        var stated = RoomChips.Stated(draft, RoomsMarks.SleepingKey, Marks.SleepingRoom, id, Chip(House, draft, id).Name);
        Assert.Equal(start switch { "blank" => TickAnswer.Blank, "pre_ticked" or "own_yes" => TickAnswer.Yes, _ => TickAnswer.No }, was);
        DoubleClick(draft, RoomsMarks.SleepingKey, Marks.SleepingRoom, Chip(House, draft, id));
        Assert.Equal(was, Chip(House, draft, id).Answer);
        Assert.Equal(writes, Writes(House, draft).Select(w => (w.Element, w.Value.Integer)).ToList());
        Assert.Equal(stated, RoomChips.Stated(draft, RoomsMarks.SleepingKey, Marks.SleepingRoom, id, Chip(House, draft, id).Name));
    }

    /// <summary>The double-click window is the system's own time plus a margin (review round 1 of GOD-76: a fixed 700 ms
    /// lost the second press under a longer Windows setting).</summary>
    [Fact]
    public void The_double_click_window_follows_the_system_setting()
    {
        Assert.Equal(500 + RoomChips.DoubleClickMarginMs, RoomChips.DoubleClickWindow(500));
        Assert.True(RoomChips.WithinDoubleClick(1_000, 2_500, RoomChips.DoubleClickWindow(1_400)));
        Assert.False(RoomChips.WithinDoubleClick(1_000, 2_500, RoomChips.DoubleClickWindow(500)));
    }

    /// <summary>The Revit eval of GOD-76: a saved Yes clicked says how to change it in its own level's block, under the
    /// chip clicked, never below every level.</summary>
    [Fact]
    public void A_saved_yes_note_is_drawn_in_its_own_level()
    {
        var upstairs = Room("bed9", "Bedroom 9", sleeping: true) with { LevelName = "Level 3" };
        var model = Model(Room("den", "Den"), Room("bed2", "Bedroom 2", sleeping: true), upstairs);
        var draft = Seen(model);
        var list = TickBoxes.Sleeping(SleepingRooms.Rows(model, draft), draft);
        var open = new HashSet<string>(StringComparer.Ordinal) { RoomChips.HeldKey("bed2") };
        var levels = TickBoxes.Levels(list);
        Assert.Equal(["bed2"], RoomChips.HeldIn(levels.Single(l => l.Level == "Level 1").Boxes, open).Select(b => b.Id));
        Assert.Empty(RoomChips.HeldIn(levels.Single(l => l.Level == "Level 3").Boxes, open));
        var ui = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "RoomsStep.cs")).Replace("\r\n", "\n", StringComparison.Ordinal);
        var ticks = ui[ui.IndexOf("private W.UIElement Ticks(TickList list, ChecklistLine? line, bool needs)", StringComparison.Ordinal)..];
        ticks = ticks[..ticks.IndexOf("ChipLegend(list)", StringComparison.Ordinal)];
        // drawn inside the level loop, right after that level's chips
        Assert.Contains("inside.Children.Add(chips);\n            // a saved Yes clicked", ticks, StringComparison.Ordinal);
        Assert.Contains("foreach (var held in RoomChips.HeldIn(all, _seen))", ticks, StringComparison.Ordinal);
    }
}
