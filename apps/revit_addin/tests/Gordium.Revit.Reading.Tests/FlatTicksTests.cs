using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Step 3's flat tick lists (Ben, 2026-12-20, replacing #541's pick menu per bedroom and per apartment): every
/// window (or door) asked is one tick box, sorted by apartment and room. Ticked is Yes; the page's Save writes every
/// unticked one No, but only the ones its confirmation showed, under the names it showed, and only after the
/// confirmation, which names every bedroom (or unit) left with none. Before Save nothing is written and a blank shows
/// "not answered"; Save and check writes only the architect's own ticks. Gordium's pre-ticks look like ticks and are
/// counted in the confirmation. (That a No fails, never passes: packages/design_checker/tests/test_unticked_is_no.py.)
/// Pass through is asked of every room, a corridor too (review round 5).</summary>
public sealed class FlatTicksTests
{
    private static Dictionary<Guid, MarkValue> M(params (MarkDefinition Mark, MarkValue Value)[] marks) => marks.ToDictionary(m => m.Mark.Guid, m => m.Value);

    private static MarkedElement Room(string id, string name, string number, bool sleeping, string? use = null) => new()
    {
        UniqueId = id, BuiltInCategory = Marks.Rooms, Name = name, Number = number, LevelName = "Level 1", Placement = RoomPlacement.Placed, Area = 120,
        Instance = use is null ? M((Marks.SleepingRoom, new MarkValue(true, sleeping ? 1 : 0)))
                               : M((Marks.SleepingRoom, new MarkValue(true, sleeping ? 1 : 0)), (Marks.Use, new MarkValue(true, Text: use))),
    };

    private static MarkedElement Window(string id, double w, double h, string operation, bool? escape = null) => new()
    {
        UniqueId = id, BuiltInCategory = Marks.Windows, Name = $"{operation} window", Family = $"Window-{operation}", Number = id.ToUpperInvariant(),
        LevelName = "Level 1", TypeUniqueId = $"type-{operation}-{w}-{h}", TypeWidth = w, TypeHeight = h,
        Type = M((Marks.Operation, new MarkValue(true, Text: operation))),
        Instance = escape is { } e ? M((Marks.EscapeOpening, new MarkValue(true, e ? 1 : 0))) : [],
    };

    private static MarkedElement Door(string id) => new()
    {
        UniqueId = id, BuiltInCategory = Marks.Doors, Name = "Single-Flush", Family = "Single-Flush", Number = id.ToUpperInvariant(), LevelName = "Level 1",
        TypeUniqueId = "type-door", TypeWidth = 3, TypeHeight = 7,
    };

    // apartment 101: a bedroom with a large casement (wn01) and a small awning (wn02), both blank; apartment 104: a bedroom
    // with two windows both marked Yes (wn07, wn08), and two doors to the outside; a corridor marked Corridor
    private static (IReadOnlyList<ChecklistLine> Lines, ChecklistLine Escape, ChecklistLine Exit) Build(params OpeningSides[] more)
    {
        var model = new RevitModel
        {
            Document = "flats",
            Marked =
            [
                Room("101-1", "Bedroom", "101-1", true), Room("101-2", "Living", "101-2", false),
                Room("104-1", "Bedroom", "104-1", true), Room("104-2", "Living", "104-2", false),
                Room("c1", "Corridor", "C1", false, use: "Corridor"),
                Window("wn01", 3, 5, "Casement"), Window("wn02", 2, 3, "Awning"),
                Window("wn07", 3, 5, "Casement", true), Window("wn08", 3, 5, "Double hung", true),
                Door("d101"), Door("d104a"), Door("d104b"), Door("d101c"),
            ],
            ProjectMarks = new Dictionary<Guid, MarkValue>(),
        };
        OpeningSides Out(string id, string room) => new(id, room, null, "l1", "Level 1", 0);
        var lines = SetupChecklist.Build(model, [Out("wn01", "101-1"), Out("wn02", "101-1"), Out("wn07", "104-1"), Out("wn08", "104-1"),
                                                 Out("d101", "101-2"), Out("d104a", "104-2"), Out("d104b", "104-2"), .. more], "building", routes: true);
        return (lines, lines.Single(l => l.Key == "escape_opening"), lines.Single(l => l.Key == "exit_door"));
    }

    private static SetupScreen Screen(params ChecklistLine[] lines) => new("building", [], lines, [], []);

    private static IReadOnlyList<SeenRow> Seen(ChecklistLine line, SetupDraft draft) => FlatTicks.Seen(FlatTicks.Rows(line, draft));

    private static List<(string, int?)> Written(IEnumerable<MarkWrite> writes) =>
        [.. writes.Select(w => (w.Element, w.Value.Integer)).OrderBy(x => x.Element, StringComparer.Ordinal)];

    [Fact]
    public void Every_window_asked_is_one_row_sorted_by_apartment_a_bedroom_s_first_then_those_in_no_room()
    {
        var (_, escape, _) = Build();
        Assert.Equal(["wn01", "wn02", "d101", "wn07", "wn08", "d104a", "d104b", "d101c"], escape.YesNo.Select(e => e.Id));
        var rows = FlatTicks.Rows(escape, new SetupDraft()).ToDictionary(r => r.E.Id);
        // one flat list, no headings: its mark, size, room and apartment (Ben's "WN32 · 3'-0" × 5'-0" · Bedroom 2, Apt 304")
        Assert.Equal("WN01 · 3'-0\" × 5'-0\" · Bedroom, Apt 101", FlatTicks.Label(rows["wn01"]));
        Assert.Equal("D104A · 3'-0\" × 7'-0\" · Living, Apt 104", FlatTicks.Label(rows["d104a"]));
        Assert.Equal("D101C · 3'-0\" × 7'-0\"", FlatTicks.Label(rows["d101c"]));         // serves no room
        Assert.Equal("WN01 · 3'-0\" × 5'-0\" · Bedroom, Apt 101: escape opening", FlatTicks.AccessibleName(escape, rows["wn01"]));
    }

    /// <summary>Ben, 2026-12-21 (the design pass, screen 4): one Escape openings page, two drop-down tick lists, Windows on
    /// top and Doors below, whole-model; each closed box says what is ticked; "None of these" unticks every tick in its
    /// list (a pre-tick and a Yes saved in the model too) and writes nothing: Save then says each as No and every bedroom
    /// left with none, and a No never passes. Unit entry doors keep their own page (a separate mark, Exit door).</summary>
    [Fact]
    public void Escape_openings_are_two_lists_windows_then_doors_and_none_of_these_clears_one_list_writing_nothing()
    {
        var (lines, escape, exit) = Build();
        Assert.True(FlatTicks.Split(escape));
        Assert.False(FlatTicks.Split(exit));                                  // Unit entry doors: their own page, one list
        var draft = new SetupDraft();
        var rows = FlatTicks.Rows(escape, draft);
        var lists = FlatTicks.Lists(rows);
        Assert.Equal([FlatTicks.WindowsList, FlatTicks.DoorsList], lists.Select(x => x.Name));
        Assert.Equal(["wn01", "wn02", "wn07", "wn08"], lists[0].Rows.Select(r => r.E.Id));
        Assert.Equal(["d101", "d104a", "d104b", "d101c"], lists[1].Rows.Select(r => r.E.Id));
        Assert.Equal(rows.Count, lists.Sum(x => x.Rows.Count));             // every row in exactly one list
        Assert.Equal("WN01, WN07, WN08 · 2 not answered", FlatTicks.ListSays(lists[0].Rows));  // WN01 pre-ticked (not saved yet), WN02 blank
        Assert.StartsWith(FlatTicks.NoneTicked, FlatTicks.ListSays(lists[1].Rows), StringComparison.Ordinal);
        Assert.Equal("WN01, WN07, WN08", FlatTicks.ListTicked(lists[0].Rows));   // drawn apart: the marks, then the count
        Assert.Equal("2 not answered", FlatTicks.ListBlank(lists[0].Rows));
        // the two boxes add up to the page head's count (review round 2 of #569: a pre-tick in one, not the other)
        Assert.Equal(FlatTicks.Counts(escape, draft).Need, lists.Sum(x => x.Rows.Count(r => r.Needs)));
        Assert.Equal("4 not answered", FlatTicks.ListBlank(lists[1].Rows));
        // the count holds the pre-tick, so the line under the lists says a pre-tick is blank too (review round 3 of #569)
        Assert.Contains("a pre-tick, and one marked “not answered”, is blank in the model", FlatTicks.SaveRule(FlatTicks.EscapeKey), StringComparison.Ordinal);
        // None of these on Windows: every tick in that list, the pre-tick and the model's Yes alike
        var none = FlatTicks.NoneOf(lists[0].Rows);
        Assert.Equal(["wn01", "wn07", "wn08"], none.Select(x => x.Id));
        Assert.Empty(FlatTicks.NoneOf(lists[1].Rows));
        foreach (var (id, name) in none)
            draft.TickMark(Marks.EscapeOpening, id, name, false);
        Assert.DoesNotContain(TickBoxes.AllWrites(Screen([.. lines]), draft), w => w.Value.Integer == 1);
        Assert.All(FlatTicks.Lists(FlatTicks.Rows(escape, draft))[0].Rows, r => Assert.False(r.Ticked));
        // nothing written before Save; Save's confirmation names both bedrooms left with none, and the Nos
        var confirm = FlatTicks.Confirm(escape, draft, Seen(escape, draft));
        Assert.Equal(2, confirm.Without.Count);                              // both bedrooms (101 and 104) left with none
        Assert.Contains(confirm.Writes, w => w.Element == "wn07" && w.Value.Integer == 0);
        Assert.Contains("Save anyway?", confirm.Text, StringComparison.Ordinal);
    }

    /// <summary>Review round 1 of #569: a list's box folds only on a click begun on it, never a double click's second
    /// press; "None of these" never takes one either; a fold is let go with the page (it opens again with its lists open).</summary>
    [Fact]
    public void A_list_folds_only_on_its_own_click_and_opens_again_with_the_page()
    {
        var ui = Env.SetupUi.Replace("\r\n", "\n", StringComparison.Ordinal);
        var drop = ui[ui.IndexOf("private W.UIElement Drop(", StringComparison.Ordinal)..];
        drop = drop[..drop.IndexOf("\n    }\n", StringComparison.Ordinal)];
        Assert.Contains("box.MouseLeftButtonDown += (_, e) => pressed = !SetupPages.SecondClick(e.ClickCount);", drop, StringComparison.Ordinal);
        Assert.Contains("if (mine)\n                _c.Toggle(key);", drop, StringComparison.Ordinal);
        Assert.Contains("noneRow.PreviewMouseLeftButtonDown += (_, e) =>", drop, StringComparison.Ordinal);
        var open = new HashSet<string>(StringComparer.Ordinal) { ListPages.Key("escape_opening"), ListPages.FoldPrefix + "escape_opening:Windows" };
        ListPages.Close(open);
        Assert.DoesNotContain(open, k => k.StartsWith(ListPages.FoldPrefix, StringComparison.Ordinal));
    }

    /// <summary>The design pass, screen 4 (Ben, 2026-12-21): a setup row's click opens the opening's level plan first, as
    /// the results' Show does (ResultsPane.OpenViewShowing), then selects and zooms; the 19 Dec walkthrough's Revit search
    /// of its closed views never again.</summary>
    [Fact]
    public void A_setup_row_click_opens_the_level_plan_before_it_selects_and_zooms()
    {
        var flow = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "SetupFlow.cs"));
        var zoom = flow[flow.IndexOf("private static void Zoom(IReadOnlyList<string> uids)", StringComparison.Ordinal)..];
        var plan = zoom.IndexOf("ResultsPane.OpenViewShowing(uidoc, doc, ids);", StringComparison.Ordinal);
        var show = zoom.IndexOf("uidoc.ShowElements(ids);", StringComparison.Ordinal);
        Assert.True(plan > 0 && plan < show, "the plan opened before ShowElements");
    }

    [Fact]
    public void A_room_in_no_apartment_is_said_by_its_name_and_number_and_its_level_to_a_screen_reader()
    {
        var model = new RevitModel
        {
            Document = "house", ProjectMarks = new Dictionary<Guid, MarkValue>(),
            Marked = [Room("b1", "BEDROOM", "201", true), Window("w1", 3, 5, "Casement")],
        };
        var escape = SetupChecklist.Build(model, [new("w1", "b1", null, "l1", "Level 1", 0)], "house", routes: false).Single(l => l.Key == "escape_opening");
        var row = FlatTicks.Rows(escape, new SetupDraft()).Single();
        Assert.Null(row.E.Unit);
        Assert.DoesNotContain("Apt", FlatTicks.Label(row), StringComparison.Ordinal);
        Assert.Contains("201", FlatTicks.Label(row), StringComparison.Ordinal);
        Assert.EndsWith($", {TickBoxes.LevelOf("Level 1")}: escape opening", FlatTicks.AccessibleName(escape, row), StringComparison.Ordinal);
    }

    [Fact]
    public void A_pre_tick_looks_ticked_a_suggested_no_is_not_answered_and_the_model_s_answers_stand()
    {
        var (_, escape, _) = Build();
        var rows = FlatTicks.Rows(escape, new SetupDraft()).ToDictionary(r => r.E.Id);
        Assert.True(rows["wn01"] is { Ticked: true, Source: FlatSource.PreTicked, Needs: true });     // Gordium's largest
        Assert.True(rows["wn02"] is { Ticked: false, Source: FlatSource.NotAnswered, Needs: true });  // its suggested No: no tick
        Assert.True(rows["wn07"] is { Ticked: true, Source: FlatSource.Saved, Needs: false });
        Assert.Equal(FlatTicks.NotAnsweredWord, FlatTicks.Status(rows["wn02"]));
        Assert.NotNull(FlatTicks.PreTickLine(escape, new SetupDraft()));
        // the architect's own: a tick on a blank, an untick of a pre-tick
        var draft = new SetupDraft();
        draft.TickMark(Marks.EscapeOpening, "wn01", rows["wn01"].E.Name, false);
        draft.TickMark(Marks.EscapeOpening, "wn02", rows["wn02"].E.Name, true);
        var mine = FlatTicks.Rows(escape, draft).ToDictionary(r => r.E.Id);
        Assert.True(mine["wn01"] is { Ticked: false, Source: FlatSource.Yours });
        Assert.True(mine["wn02"] is { Ticked: true, Source: FlatSource.Yours });
    }

    [Fact]
    public void Nothing_is_written_before_the_page_s_save_and_save_and_check_writes_only_the_architect_s_own_ticks()
    {
        var (lines, escape, exit) = Build();
        var draft = new SetupDraft();
        Assert.Empty(TickBoxes.Writes(escape, draft));                  // a pre-tick and a blank: nothing
        Assert.Empty(TickBoxes.AllWrites(new SetupScreen("building", [], lines, [], []), draft));
        Assert.Empty(ListPages.Writes(Screen(escape, exit), draft, "escape_opening"));
        Assert.Equal(0, ListPages.Unsaved(Screen(escape, exit), draft, "escape_opening"));
        // one ticked by the architect: Save and check writes that one, never the unticked No
        var wn02 = escape.YesNo.Single(e => e.Id == "wn02");
        draft.TickMark(Marks.EscapeOpening, "wn02", wn02.Name, true);
        Assert.Equal([("wn02", 1)], Written(TickBoxes.AllWrites(new SetupScreen("building", [], lines, [], []), draft)));
        Assert.Equal(1, ListPages.Unsaved(Screen(escape, exit), draft, "escape_opening"));
    }

    [Fact]
    public void The_page_s_save_writes_the_ticked_yes_and_every_unticked_one_it_showed_no()
    {
        var (_, escape, _) = Build();
        var draft = new SetupDraft();
        var writes = FlatTicks.SaveWrites(escape, draft, Seen(escape, draft));
        // wn01 pre-ticked: Yes; the others blank: No; wn07 and wn08 already Yes: untouched
        Assert.Equal([("d101", 0), ("d101c", 0), ("d104a", 0), ("d104b", 0), ("wn01", 1), ("wn02", 0)], Written(writes));
        Assert.All(writes, w => Assert.Equal(Marks.EscapeOpening, w.Mark));
        Assert.Equal("Saved 1 Yes and 5 No in Escape windows", FlatTicks.SavedWords(writes, "Escape windows"));
    }

    [Fact]
    public void A_window_the_confirmation_never_showed_or_showed_under_another_name_is_never_saved()
    {
        var (_, escape, _) = Build();
        var draft = new SetupDraft();
        var seen = Seen(escape, draft);
        // drawn since the confirmation (never seen), renamed since, and one answered in Properties since
        var later = escape with
        {
            YesNo = [.. escape.YesNo.Select(e => e.Id switch
            {
                "wn02" => e with { Name = "Window WN02 renamed" },
                "d101" => e with { Value = true },
                _ => e,
            }), new YesNoElement("wn99", "Window WN99", null, null) { Group = "Apartment 101", Place = "Bedroom", Tag = "WN99" }],
        };
        var writes = Written(FlatTicks.SaveWrites(later, draft, seen));
        Assert.DoesNotContain(writes, w => w.Item1 is "wn99" or "wn02" or "d101");
        Assert.Contains(("wn01", (int?)1), writes);
        // and nothing at all with nothing seen: only the architect's own ticks
        Assert.Empty(FlatTicks.SaveWrites(escape, draft, []));
    }

    [Fact]
    public void The_architect_s_own_tick_wins_over_what_the_confirmation_held()
    {
        var (_, escape, _) = Build();
        var draft = new SetupDraft();
        var seen = Seen(escape, draft);                                  // wn01 shown ticked
        draft.TickMark(Marks.EscapeOpening, "wn01", escape.YesNo.Single(e => e.Id == "wn01").Name, false);
        Assert.Contains(("wn01", (int?)0), Written(FlatTicks.SaveWrites(escape, draft, seen)));
    }

    [Fact]
    public void The_confirmation_counts_the_nos_and_gordium_s_untouched_ticks()
    {
        var (_, escape, _) = Build();
        var draft = new SetupDraft();
        var c = FlatTicks.Confirm(escape, draft, Seen(escape, draft));
        Assert.Equal((1, 5, 1), (c.Yes, c.No, c.PreTicks));
        Assert.Empty(c.Without);                                         // both bedrooms keep a Yes
        // every No named, by its mark and room (Ben, 2026-12-20: the confirmation names the Nos)
        // more than 3: counted in the words, each named in the list folded under them (live check of build 19)
        Assert.Equal("5 windows and doors will be saved as No, each listed below. 1 will be saved as Yes; that tick is Gordium's and wasn't changed. Save?", c.Text);
        Assert.True(c.Folded);
        Assert.Equal(["WN02 in Bedroom, Apt 101", "D101 in Living, Apt 101", "D104A in Living, Apt 104", "D104B in Living, Apt 104", "D101C"], c.NoNames);
        Assert.Equal(c.Writes, FlatTicks.SaveWrites(escape, draft, Seen(escape, draft)));   // says exactly what it writes
    }

    [Fact]
    public void The_confirmation_names_every_bedroom_left_with_no_yes_window()
    {
        var (_, escape, _) = Build();
        var draft = new SetupDraft();
        draft.TickMark(Marks.EscapeOpening, "wn01", escape.YesNo.Single(e => e.Id == "wn01").Name, false);
        var c = FlatTicks.Confirm(escape, draft, Seen(escape, draft));
        Assert.Equal(["101-1"], c.Without.Select(g => g.Key));
        Assert.Equal(0, c.PreTicks);
        // what would fail first, the bedroom named as its rows say it (live check of build 19: it came last, as "Apartment")
        Assert.StartsWith("1 bedroom has no escape opening ticked (Bedroom, Apt 101): it can't pass, and fails wherever the code requires one once every room's sleeping room answer is saved. ", c.Text, StringComparison.Ordinal);
        Assert.EndsWith(" Save anyway?", c.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Apartment", c.Text, StringComparison.Ordinal);
        // many bedrooms: every one named, none cut short
        var many = escape with
        {
            NeedsOne = [.. Enumerable.Range(1, 12).Select(n => new NeedsOne($"b{n}", $"Bedroom {n}, Apartment {n}", $"Apartment {n}", []))],
        };
        var all = FlatTicks.Confirm(many, draft, Seen(many, draft));
        Assert.Equal(12, all.Without.Count);
        Assert.All(all.Writes.Where(w => w.Value.Integer == 0),
                   w => Assert.Contains(FlatTicks.NoName(many.YesNo.Single(e => e.Id == w.Element)), all.NoNames));
        Assert.Equal(all.No, all.NoNames.Count);
        Assert.All(Enumerable.Range(1, 12), n => Assert.Contains($"Bedroom {n}, Apartment {n}", all.Text, StringComparison.Ordinal));
        Assert.Contains("12 bedrooms have no escape opening ticked", all.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_bedroom_with_no_window_drawn_is_named_too()
    {
        var (_, escape, _) = Build();
        var line = escape with { NeedsOne = [.. escape.NeedsOne, new NeedsOne("x", "Bedroom 3, Apartment 103", "Apartment 103", [])] };
        Assert.Equal(["x"], FlatTicks.Without(line, null, []).Select(g => g.Key).Where(k => k == "x"));
    }

    // ---- GOD-72: a bedroom with no escape window linked, named at the top of the Escape openings page

    // apartment 101's bedroom with its window (wn01); apartment 102's bedroom on Level 2 with none in its walls (its window
    // in another phase, or its boundary short of the wall: Revit links none to it); a living room with none either
    private static ChecklistLine Unlinked(params OpeningSides[] more)
    {
        var bed2 = Room("102-1", "Bedroom", "102-1", true) with { LevelName = "Level 2" };
        var model = new RevitModel
        {
            Document = "flats",
            Marked =
            [
                Room("101-1", "Bedroom", "101-1", true), Room("101-2", "Living", "101-2", false),
                bed2, Room("102-2", "Living", "102-2", false),
                Window("wn01", 3, 5, "Casement"), Window("wn09", 3, 5, "Casement"), Window("wn10", 3, 5, "Casement"), Door("d101"),
            ],
            ProjectMarks = new Dictionary<Guid, MarkValue>(),
        };
        OpeningSides Out(string id, string room, string level = "Level 1") => new(id, room, null, "l1", level, 0);
        var lines = SetupChecklist.Build(model, [Out("wn01", "101-1"), Out("wn09", "102-2", "Level 2"), Out("d101", "101-2"), .. more], "building", routes: true);
        return lines.Single(l => l.Key == "escape_opening");
    }

    [Fact]
    public void A_bedroom_with_no_window_linked_is_named_with_its_level_and_what_to_check_in_revit()
    {
        var escape = Unlinked();
        var g = Assert.Single(FlatTicks.Unlinked(escape, new SetupDraft()));
        Assert.Equal("102-1", g.Key);                        // the room's UniqueId: what Show in model selects
        Assert.Equal("Bedroom, Apt 102 (Level 2): no escape window linked", FlatTicks.UnlinkedTitle(g));
        Assert.Equal("Gordium found no window to the outside beside this room (a window into another room can't be its escape " +
                     "opening). In Revit, check that the room's boundary reaches the window's " +
                     "wall (walls Room Bounding), that the room and the window are in the same phase, and that the window's " +
                     "escape mark is filled in. Then run the check again.", FlatTicks.UnlinkedHelp);
        Assert.Equal("To review", FlatTicks.UnlinkedStatus);
        Assert.DoesNotContain("by hand", FlatTicks.UnlinkedHelp + FlatTicks.UnlinkedStatus, StringComparison.OrdinalIgnoreCase);
        // a living room with none is no bedroom: not named; a level unknown is not said
        Assert.DoesNotContain(FlatTicks.Unlinked(escape, null), x => x.Key == "102-2");
        Assert.Equal("Bedroom 3: no escape window linked", FlatTicks.UnlinkedTitle(new NeedsOne("x", "Bedroom 3", "", [])));
        // a window into another room (a sunroom drawn as a Room) is no escape opening, never asked: the bedroom is still
        // named, and its words say why (round 2 of #681: "no window beside this room" was untrue then)
        Assert.Equal(["102-1"], FlatTicks.Unlinked(Unlinked(new OpeningSides("wn10", "102-1", "102-2", "l1", "Level 2", 0)), null).Select(x => x.Key));
        Assert.Contains("a window into another room can't be its escape opening", FlatTicks.UnlinkedHelp, StringComparison.Ordinal);
        // the unit entry doors have their own page and words
        Assert.Empty(FlatTicks.Unlinked(escape with { Key = TickBoxes.ExitDoorKey }, null));
    }

    /// <summary>A bedroom whose only window beside it has a room that isn't known (GOD-220, met with GOD-72's row on the
    /// merge of #681 into #709): still named, to review, but its words say a window may be its, never that none is beside it.</summary>
    [Fact]
    public void A_bedroom_whose_window_s_room_isnt_known_is_told_that_one_may_be_its()
    {
        var plain = new NeedsOne("b", "Bedroom 3", "", []);
        Assert.Equal(FlatTicks.UnlinkedHelp, FlatTicks.UnlinkedHelpFor(plain));
        var one = FlatTicks.UnlinkedHelpFor(plain with { Maybe = ["wn09"] });
        Assert.Equal("Gordium found no window to the outside known to be this room's. 1 window or door marked \"room not known\" " +
                     "in the lists below may be this room's. Until that opening's room is known, the check can't count that opening " +
                     "as this room's escape opening. In Revit, check that opening's room (its From Room or To Room), that the " +
                     "opening's wall is set Room Bounding (or, for a skylight, that the skylight's placement point is inside the " +
                     "skylight's room), with no wall between two rooms meeting that wall within the opening's width, that the rooms " +
                     "beside the opening (for a skylight, every room on its level) have outlines Gordium can read (straight edges only, none crossing, each room in one piece), " +
                     "and that the opening's escape mark is filled in. Then run the check again.", one);
        Assert.DoesNotContain("beside this room", one, StringComparison.Ordinal);
        Assert.DoesNotContain("needs review", one, StringComparison.Ordinal);   // a No on every one fails it (round 2)
        var two = FlatTicks.UnlinkedHelpFor(plain with { Maybe = ["wn09", "wn10"] });
        Assert.Contains("2 windows or doors marked", two, StringComparison.Ordinal);
        Assert.Contains("check each opening's room", two, StringComparison.Ordinal);
        Assert.Contains("Until those openings' rooms are known, the check can't count those openings as this room's escape openings.", two, StringComparison.Ordinal);
        Assert.DoesNotContain("by hand", one, StringComparison.OrdinalIgnoreCase);
        // the pane shows it, not the plain words
        var step = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "RoomsStep.cs"));
        Assert.Contains("Muted(FlatTicks.UnlinkedHelpFor(g), top: 4, wrap: true)", step, StringComparison.Ordinal);
    }

    [Fact]
    public void An_opening_between_a_bedroom_and_a_balcony_is_the_bedroom_s_whichever_side_revit_calls_from()
    {
        // round 3 of #681: Revit's From room of a door swinging in is the balcony; it served the balcony, so the bedroom
        // was named "no escape window linked" though the door beside it may be its escape opening
        foreach (var (from, to) in new[] { ("bal", "102-1"), ("102-1", "bal") })
        {
            var model = new RevitModel
            {
                Document = "flats",
                Marked =
                [
                    Room("101-1", "Bedroom", "101-1", true), Room("101-2", "Living", "101-2", false),
                    Room("102-1", "Bedroom", "102-1", true), Room("102-2", "Living", "102-2", false),
                    Room("bal", "Balcony", "102-3", false), Window("wn01", 3, 5, "Casement"), Door("d1"), Window("wn02", 3, 5, "Casement"),
                ],
                ProjectMarks = new Dictionary<Guid, MarkValue>(),
            };
            var lines = SetupChecklist.Build(model, [new("wn01", "101-1", null, "l1", "Level 1", 0), new("d1", from, to, "l1", "Level 1", 0),
                                                    new("wn02", from, to, "l1", "Level 1", 0)],
                                             "building", routes: true);
            var escape = lines.Single(l => l.Key == "escape_opening");
            Assert.Empty(FlatTicks.Unlinked(escape, null));
            Assert.Equal(["d1", "wn02"], escape.NeedsOne.Single(g => g.Key == "102-1").Members.Order(StringComparer.Ordinal));
            // its window onto the balcony pre-ticked as the bedroom's largest (round 4: the suggestion still took Revit's From)
            Assert.Contains(escape.Suggestions, x => x.Element == "wn02" && !x.OnType && x.Value.Integer == 1);
            Assert.StartsWith("Bedroom", escape.YesNo.Single(e => e.Id == "d1").Place, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void A_bedroom_with_no_window_linked_stays_to_review_whatever_is_ticked()
    {
        var escape = Unlinked();
        var draft = new SetupDraft();
        foreach (var e in escape.YesNo)                      // every window and door on the page ticked Yes
            draft.TickMark(Marks.EscapeOpening, e.Id, e.Name, true);
        Assert.Equal(["102-1"], FlatTicks.Unlinked(escape, draft).Select(g => g.Key));
        Assert.Contains(FlatTicks.Confirm(escape, draft, Seen(escape, draft)).Without, x => x.Key == "102-1");   // Save still names it
        foreach (var e in escape.YesNo)                      // and every one unticked: still named
            draft.TickMark(Marks.EscapeOpening, e.Id, e.Name, false);
        Assert.Equal(["102-1"], FlatTicks.Unlinked(escape, draft).Select(g => g.Key));
        // once a read links a window to it, it goes (the room has a window to tick)
        var linked = escape with { NeedsOne = [.. escape.NeedsOne.Select(x => x.Key == "102-1" ? x with { Members = ["wn09"] } : x)] };
        Assert.Empty(FlatTicks.Unlinked(linked, draft));
        // and only the Sleeping rooms page's answer that it is no bedroom takes it off
        draft.TickRoom("102-1", false);
        Assert.Empty(FlatTicks.Unlinked(escape, draft));
    }

    [Fact]
    public void The_confirmation_names_every_unit_left_with_no_yes_exit_door()
    {
        var (_, _, exit) = Build();
        var draft = new SetupDraft();
        // every door pre-ticked (to the outside on the entry level): no unit without one
        Assert.Empty(FlatTicks.Confirm(exit, draft, Seen(exit, draft)).Without);
        foreach (var id in new[] { "d104a", "d104b" })
            draft.TickMark(Marks.ExitDoor, id, exit.YesNo.Single(e => e.Id == id).Name, false);
        var c = FlatTicks.Confirm(exit, draft, Seen(exit, draft));
        Assert.Equal(["Apt 104"], c.Without.Select(g => g.Name));
        Assert.StartsWith("1 unit has no exit door ticked (Apt 104): its exit door rule won't pass. ", c.Text, StringComparison.Ordinal);
        Assert.Equal("1 of 2 units have an exit door ticked", FlatTicks.Header(exit, draft));
    }

    [Fact]
    public void The_header_counts_bedrooms_with_one_ticked_and_the_card_what_is_not_answered()
    {
        var (_, escape, _) = Build();
        var draft = new SetupDraft();
        Assert.Equal("2 of 2 bedrooms have an escape opening ticked", FlatTicks.Header(escape, draft));
        Assert.Equal((6, 8), FlatTicks.Counts(escape, draft));                 // the pre-tick and the 5 blanks
        Assert.Equal((6, 8), ListPages.Counts(Screen(escape), draft, "escape_opening"));
        Assert.Equal("2 of 2 bedrooms have an escape opening ticked · 6 not answered yet", FlatTicks.CardLine(escape, draft));
        draft.TickMark(Marks.EscapeOpening, "wn01", escape.YesNo.Single(e => e.Id == "wn01").Name, false);
        Assert.Equal("1 of 2 bedrooms have an escape opening ticked", FlatTicks.Header(escape, draft));
        // nothing that needs one: no header, the page counts what is not answered
        Assert.Null(FlatTicks.Header(escape with { NeedsOne = [] }, draft));
    }

    [Fact]
    public void Everything_answered_in_the_model_saves_nothing_and_the_page_is_done()
    {
        var (_, escape, _) = Build();
        var answered = escape with { YesNo = [.. escape.YesNo.Select(e => e with { Value = e.Value ?? (e.Id == "wn01") })] };
        var c = FlatTicks.Confirm(answered, new SetupDraft(), Seen(answered, new SetupDraft()));
        Assert.Empty(c.Writes);
        Assert.Null(FlatTicks.PreTickLine(answered, new SetupDraft()));
        Assert.Equal((0, 8), FlatTicks.Counts(answered, new SetupDraft()));
    }

    [Fact]
    public void Each_bedroom_and_apartment_needs_one_with_its_own_windows_or_doors()
    {
        var (_, escape, exit) = Build();
        var bedrooms = FlatTicks.Bedrooms(escape, null);
        Assert.Equal(["101-1", "104-1"], bedrooms.Select(g => g.Key));
        Assert.Equal(["Bedroom, Apt 101", "Bedroom, Apt 104"], bedrooms.Select(g => g.Name));
        Assert.Equal(["wn01", "wn02"], bedrooms[0].Members);
        Assert.Contains(escape.NeedsOne, g => g.Key == "101-2" && !g.Taken);      // every room asked of, a bedroom or not
        Assert.Equal(["Apt 101", "Apt 104"], exit.NeedsOne.Select(g => g.Name));
        Assert.Equal(["d104a", "d104b"], exit.NeedsOne[1].Members);
        Assert.True(FlatTicks.Applies(escape) && FlatTicks.Applies(exit));
    }

    [Fact]
    public void A_room_ticked_as_a_sleeping_room_but_not_saved_is_named_as_a_bedroom_left_without_one()
    {
        // review round 1 of #546: the Living room of 101 ticked on the Sleeping rooms page, not saved, its door left
        // unticked here: named (it fails once every room's answer is saved; until then its rules need review)
        var (_, escape, _) = Build();
        var draft = new SetupDraft();
        draft.TickRoom("101-2", true);
        Assert.Equal(["101-1", "101-2", "104-1"], FlatTicks.Bedrooms(escape, draft).Select(g => g.Key));
        var c = FlatTicks.Confirm(escape, draft, Seen(escape, draft));
        Assert.Equal(["101-2"], c.Without.Select(g => g.Key));
        Assert.StartsWith("1 bedroom has no escape opening ticked (Living, Apt 101): it can't pass, and fails wherever the code requires one once every room's sleeping room answer is saved. ", c.Text, StringComparison.Ordinal);
        Assert.Equal("2 of 3 bedrooms have an escape opening ticked", FlatTicks.Header(escape, draft));
        // a bedroom unticked there is no bedroom here: never named, never counted
        var off = new SetupDraft();
        off.TickRoom("101-1", false);
        off.TickMark(Marks.EscapeOpening, "wn01", escape.YesNo.Single(e => e.Id == "wn01").Name, false);
        Assert.Empty(FlatTicks.Confirm(escape, off, Seen(escape, off)).Without);
        Assert.Equal("1 of 1 bedroom has an escape opening ticked", FlatTicks.Header(escape, off));
    }

    [Fact]
    public void A_room_only_taken_as_a_bedroom_by_its_name_is_never_said_to_fail_now()
    {
        // blank in the model, ticked by its name on the Sleeping rooms page (review rounds 1 and 2 of #546: the checker
        // reads no sleeping rooms while one is blank, so it can't pass, and fails once every room's answer is saved)
        var model = new RevitModel
        {
            Document = "flat", ProjectMarks = new Dictionary<Guid, MarkValue>(),
            Marked = [Room("201-1", "BEDROOM 2", "201-1", true) with { Instance = M() }, Room("201-2", "LIVING", "201-2", false), Window("w1", 3, 5, "Casement")],
        };
        var escape = SetupChecklist.Build(model, [new("w1", "201-1", null, "l1", "Level 1", 0)], "building", routes: true).Single(l => l.Key == "escape_opening");
        var bed = Assert.Single(FlatTicks.Bedrooms(escape, null));
        Assert.True(bed.Taken);
        var draft = new SetupDraft();
        draft.TickMark(Marks.EscapeOpening, "w1", escape.YesNo.Single(e => e.Id == "w1").Name, false);
        var c = FlatTicks.Confirm(escape, draft, Seen(escape, draft));
        // named in normal case, as its row says it (review round 1 of #546: "BEDROOM 2, Apartment 201")
        Assert.Contains("(Bedroom 2, Apt 201): it can't pass", c.Text, StringComparison.Ordinal);
        Assert.Contains("W1 in Bedroom 2, Apt 201", c.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_room_with_a_bed_drawn_in_it_is_a_bedroom_here_as_on_the_sleeping_rooms_page_its_largest_window_pre_ticked()
    {
        // review round 2 of #546: a den with a bunk bed, its mark blank, was counted a bedroom but never pre-ticked
        var model = new RevitModel
        {
            Document = "flat", ProjectMarks = new Dictionary<Guid, MarkValue>(),
            Marked = [Room("401-1", "Den", "401-1", false) with { Instance = M() }, Room("401-2", "Living", "401-2", false),
                      Window("dw", 3, 5, "Casement"), Window("dw2", 2, 3, "Awning")],
            Beds = [new BedInRoom("401-1", "Bunk Bed", "Twin")],
        };
        var escape = SetupChecklist.Build(model, [new("dw", "401-1", null, "l1", "Level 1", 0), new("dw2", "401-1", null, "l1", "Level 1", 0)],
                                          "building", routes: true).Single(l => l.Key == "escape_opening");
        Assert.Equal(["401-1"], FlatTicks.Bedrooms(escape, null).Select(g => g.Key));
        var rows = FlatTicks.Rows(escape, new SetupDraft()).ToDictionary(r => r.E.Id);
        Assert.Equal(FlatSource.PreTicked, rows["dw"].Source);
        Assert.Equal("1 of 1 bedroom has an escape opening ticked", FlatTicks.Header(escape, new SetupDraft()));
    }

    [Fact]
    public void Save_and_check_says_first_what_it_would_save_as_no_where_a_bedroom_is_left_with_none()
    {
        // coordinator, 2026-12-20: Save and check is a save, so Ben's confirmation applies to it too
        var (lines, escape, _) = Build();
        var screen = new SetupScreen("building", [], lines, [], []);
        Assert.Null(FlatTicks.SaveAndCheckWarning(screen, new SetupDraft()));       // nothing touched: nothing written, nothing said
        var draft = new SetupDraft();
        draft.TickMark(Marks.EscapeOpening, "wn01", escape.YesNo.Single(e => e.Id == "wn01").Name, false);
        // wn02 still blank: never written by Save and check, so the bedroom isn't left all No: nothing to say
        Assert.Null(FlatTicks.SaveAndCheckWarning(screen, draft));
        draft.TickMark(Marks.EscapeOpening, "wn02", escape.YesNo.Single(e => e.Id == "wn02").Name, false);
        Assert.Equal($"{RoomsMarks.PlainName(escape)}: 1 bedroom has no escape opening ticked (Bedroom, Apt 101): it can't pass, and fails wherever "
                     + $"the code requires one once every room's sleeping room answer is saved. {RoomsMarks.PlainName(escape)} saved as No: WN01 in Bedroom, Apt 101; WN02 in Bedroom, Apt 101. "
                     + "Save anyway and check?", FlatTicks.SaveAndCheckWarning(screen, draft));
        // one ticked again: a Yes left, nothing to say
        draft.TickMark(Marks.EscapeOpening, "wn02", escape.YesNo.Single(e => e.Id == "wn02").Name, true);
        Assert.Null(FlatTicks.SaveAndCheckWarning(screen, draft));
    }

    [Fact]
    public void Save_and_check_s_warning_says_every_list_s_fails_before_any_no()
    {
        // review round 6 of #546: with two lists warning, the second's fail came after the first's Nos
        var (lines, escape, exit) = Build();
        var screen = new SetupScreen("building", [], lines, [], []);
        var draft = new SetupDraft();
        foreach (var id in new[] { "wn01", "wn02" })
            draft.TickMark(Marks.EscapeOpening, id, escape.YesNo.Single(e => e.Id == id).Name, false);
        foreach (var id in new[] { "d104a", "d104b" })
            draft.TickMark(Marks.ExitDoor, id, exit.YesNo.Single(e => e.Id == id).Name, false);
        var said = FlatTicks.SaveAndCheckWarning(screen, draft)!;
        var lastFail = said.IndexOf("no exit door ticked", StringComparison.Ordinal);
        var firstNo = said.IndexOf("saved as No:", StringComparison.Ordinal);
        Assert.True(lastFail > 0 && said.IndexOf("no escape opening ticked", StringComparison.Ordinal) >= 0 && lastFail < firstNo, said);
    }

    [Fact]
    public void A_flat_row_acts_only_on_its_own_single_click_and_a_real_move_and_its_list_of_nos_stays_open()
    {
        // review round 6 of #546 (WPF can't fake a double click's count in a render): a double click's second press is
        // never a row's; the folded list of Nos kept open across redraws in the open set. The design pass, screen 4 (Ben,
        // 2026-12-21): a hover greys the row and nothing else, never a selection in Revit
        Assert.Contains("pressed = !SetupPages.SecondClick(e.ClickCount);", Env.SetupUi, StringComparison.Ordinal);
        Assert.Contains("face.MouseEnter += (_, _) => face.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgHover);", Env.SetupUi, StringComparison.Ordinal);
        Assert.DoesNotContain("Highlight", Env.SetupUi, StringComparison.Ordinal);
        Assert.Contains("IsExpanded = _open.Contains(listKey),", Env.SetupUi, StringComparison.Ordinal);
        Assert.True(SetupPages.SecondClick(2));
        // the words of both confirmations scroll within a capped height: Go back and Save stay in view (review round 8)
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Count(Env.SetupUi, @"new C\.ScrollViewer \{ Content = text, MaxHeight = FlatTicks\.WordsMaxHeight"));
    }

    [Fact]
    public void Save_and_check_s_warning_names_the_first_nos_and_counts_the_rest()
    {
        // review round 7 of #546: every No inline buried the question on a big list
        var (lines, escape, _) = Build();
        var screen = new SetupScreen("building", [], lines, [], []);
        var draft = new SetupDraft();
        foreach (var id in new[] { "wn01", "wn02", "d101", "d104a", "d104b" })
            draft.TickMark(Marks.EscapeOpening, id, escape.YesNo.Single(e => e.Id == id).Name, false);
        var said = FlatTicks.SaveAndCheckWarning(screen, draft)!;
        Assert.Contains($"{RoomsMarks.PlainName(escape)} saved as No: WN01 in Bedroom, Apt 101; WN02 in Bedroom, Apt 101; D101 in Living, Apt 101; and 2 more (each unticked on its page). Save anyway and check?", said, StringComparison.Ordinal);
    }

    [Fact]
    public void Save_and_check_s_confirmation_is_never_kept_behind_another_screen()
    {
        // review round 3 of #546: it followed the architect to step 1, its Save anyway past the five facts
        var open = new HashSet<string> { FlatTicks.SaveCheckConfirmKey, FlatTicks.ZoningOnlyConfirmKey };
        SetupPages.Show(open, SetupPage.Project);
        Assert.DoesNotContain(FlatTicks.SaveCheckConfirmKey, open);
        Assert.DoesNotContain(FlatTicks.ZoningOnlyConfirmKey, open);
        // and its Save anyway acts only where its origin could
        var ui = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "SetupView.cs"));
        Assert.Contains("? SetupSteps.CanStart(_screen, _draft) && !SetupSummary.BooksNeedConfirm(_screen, _draft, open)", ui, StringComparison.Ordinal);
    }

    [Fact]
    public void The_confirmation_with_no_no_says_what_it_saves_yes()
    {
        // review round 3 of #546: "1 will be saved as Yes" had no noun with no No before it
        var (_, escape, _) = Build();
        var draft = new SetupDraft();
        foreach (var e in escape.YesNo.Where(e => e.Value is null && e.Id != "wn01"))
            draft.TickMark(Marks.EscapeOpening, e.Id, e.Name, true);
        var c = FlatTicks.Confirm(escape, draft, Seen(escape, draft));
        Assert.Equal(0, c.No);
        Assert.StartsWith("6 windows and doors will be saved as Yes; 1 of those ticks is Gordium's and wasn't changed.", c.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_form_s_save_and_check_goes_through_its_confirmation()
    {
        var ui = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "SetupView.cs"));
        Assert.Contains("save.Click += (_, _) => Confirmed(open, FlatTicks.SaveCheckConfirmKey, _do.Save);", ui, StringComparison.Ordinal);
        Assert.Contains("() => Confirmed(open, FlatTicks.ZoningOnlyConfirmKey, _do.ZoningOnly)", ui, StringComparison.Ordinal);
        Assert.DoesNotContain("save.Click += (_, _) => _do.Save();", ui, StringComparison.Ordinal);
    }

    [Fact]
    public void The_pre_tick_hover_says_tick_never_pick()
    {
        var (_, escape, _) = Build();
        var row = FlatTicks.Rows(escape, new SetupDraft()).Single(r => r.E.Id == "wn01");
        Assert.DoesNotContain("pick it", row.Why, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("tick it and untick this one", row.Why, StringComparison.Ordinal);
        // Ben's words where every pre-tick is Gordium's own reading (review round 1 of #546)
        Assert.Equal("Gordium pre-ticked the largest window in each bedroom. Check them, then Save.", FlatTicks.PreTickLine(escape, new SetupDraft()));
        var (_, _, exit) = Build();
        Assert.Equal("Gordium pre-ticked each door to the outside on the entry level. Check them, then Save.", FlatTicks.PreTickLine(exit, new SetupDraft()));
    }

    [Fact]
    public void A_pre_tick_from_the_architect_s_egress_note_is_said_in_the_top_line()
    {
        var (_, escape, exit) = Build();
        ChecklistLine Noted(ChecklistLine l, string id) => l with { Suggestions = [.. l.Suggestions.Select(x => x.Element == id ? x with { Noted = true } : x)] };
        Assert.Equal("Gordium pre-ticked the largest window in each bedroom (or the one noted EGRESS). Check them, then Save.",
                     FlatTicks.PreTickLine(Noted(escape, "wn01"), new SetupDraft()));
        Assert.Equal("Gordium pre-ticked each door to the outside on the entry level (and each door noted EGRESS). Check them, then Save.",
                     FlatTicks.PreTickLine(Noted(exit, "d104a"), new SetupDraft()));
        // a noted one the architect unticked is no pre-tick shown: the plain words
        var draft = new SetupDraft();
        draft.TickMark(Marks.EscapeOpening, "wn01", escape.YesNo.Single(e => e.Id == "wn01").Name, false);
        Assert.Null(FlatTicks.PreTickLine(Noted(escape, "wn01"), draft));
    }

    [Fact]
    public void A_window_noted_egress_is_a_noted_suggestion()
    {
        var model = new RevitModel
        {
            Document = "flat", ProjectMarks = new Dictionary<Guid, MarkValue>(),
            Marked = [Room("301-1", "Bedroom", "301-1", true), Room("301-2", "Living", "301-2", false),
                      Window("big", 4, 6, "Casement"), Window("eg", 2, 4, "Casement") with { Comments = "EGRESS" }],
        };
        var escape = SetupChecklist.Build(model, [new("big", "301-1", null, "l1", "Level 1", 0), new("eg", "301-1", null, "l1", "Level 1", 0)],
                                          "building", routes: true).Single(l => l.Key == "escape_opening");
        Assert.True(escape.Suggestions.Single(x => x.Element == "eg") is { Noted: true, Value.Integer: 1 });
        Assert.Contains("(or the one noted EGRESS)", FlatTicks.PreTickLine(escape, new SetupDraft()), StringComparison.Ordinal);
    }

    /// <summary>GOD-220: a window whose room Revit gives may not be its room (it stands beside two rooms in its wall:
    /// <see cref="OpeningSides.RoomUnsure"/>) is listed under no room, never pre-ticked as that bedroom's escape window
    /// nor counted as its tick, as the check counts it; the other window in the room still is.</summary>
    [Fact]
    public void A_window_whose_room_isnt_known_is_listed_under_no_room_never_as_that_bedrooms()
    {
        var model = new RevitModel
        {
            Document = "flat", ProjectMarks = new Dictionary<Guid, MarkValue>(),
            Marked = [Room("301-1", "Bedroom", "301-1", true), Window("big", 4, 6, "Casement"), Window("small", 2, 4, "Casement")],
        };
        OpeningSides Big(string? unsure) => new("big", "301-1", null, "l1", "Level 1", 0) { RoomUnsure = unsure };
        ChecklistLine Escape(string? unsure) => SetupChecklist.Build(model, [Big(unsure), new("small", "301-1", null, "l1", "Level 1", 0)],
                                                                     "building", routes: true).Single(l => l.Key == "escape_opening");
        // known: the larger is the bedroom's, pre-ticked
        var known = Escape(null);
        Assert.Contains(known.Suggestions, x => x.Element == "big" && x.Value.Integer == 1);
        Assert.NotEqual(SetupChecklist.UnsurePlace, known.YesNo.Single(e => e.Id == "big").Place);
        // not known: under no room, never pre-ticked; the bedroom's own window is suggested instead
        var unsure = Escape("it stands beside Bedroom and Closet in its wall (Revit puts it in Bedroom)");
        var big = unsure.YesNo.Single(e => e.Id == "big");
        Assert.Equal(SetupChecklist.UnsurePlace, big.Place);
        Assert.Equal("", big.Room);
        Assert.False(big.SleepingRoom);
        Assert.DoesNotContain(unsure.Suggestions, x => x.Element == "big" && x.Value.Integer == 1);
        Assert.Contains(unsure.Suggestions, x => x.Element == "small" && x.Value.Integer == 1);
        Assert.EndsWith($"({SetupChecklist.UnsurePlace})", FlatTicks.NoName(big), StringComparison.Ordinal);
    }

    /// <summary>GOD-220 review: a bedroom whose only window ticked is one whose room isn't known is told it needs review,
    /// as the check says (opening_stray), never that it fails; one whose window is unticked still is; a window known to
    /// be in another room only is no maybe of this one.</summary>
    [Fact]
    public void A_bedroom_ticking_only_a_window_whose_room_isnt_known_is_told_it_needs_review()
    {
        var model = new RevitModel
        {
            Document = "flat", ProjectMarks = new Dictionary<Guid, MarkValue>(),
            Marked = [Room("301-1", "Bedroom", "301-1", true), Window("wn09", 4, 6, "Casement")],
        };
        ChecklistLine Escape(IReadOnlyList<string>? may) => SetupChecklist.Build(model,
            [new("wn09", "301-1", null, "l1", "Level 1", 0) { RoomUnsure = "it stands beside Bedroom and Closet in its wall", MayBeIn = may }],
            "building", routes: true).Single(l => l.Key == "escape_opening");
        var line = Escape(null);
        Assert.Equal(["wn09"], line.NeedsOne.Single(g => g.Key == "301-1").Maybe);
        var name = line.YesNo.Single(e => e.Id == "wn09").Name;
        var ticked = new SetupDraft();
        ticked.TickMark(Marks.EscapeOpening, "wn09", name, true);
        var said = FlatTicks.Confirm(line, ticked, Seen(line, ticked)).Text;
        // it ticked none of its own: never told it ticked the window (cold review of #709)
        Assert.Contains("1 bedroom has no escape opening of its own ticked, but a ticked window or door whose room isn't known may be its", said, StringComparison.Ordinal);
        Assert.Contains("needs review until it is known which room each such window or door is in", said, StringComparison.Ordinal);
        Assert.DoesNotContain("has ticked", said, StringComparison.Ordinal);
        Assert.Contains("needs review", said, StringComparison.Ordinal);
        Assert.DoesNotContain("fails", said, StringComparison.Ordinal);
        var unticked = new SetupDraft();
        unticked.TickMark(Marks.EscapeOpening, "wn09", name, false);
        Assert.Contains("can't pass, and fails", FlatTicks.Confirm(line, unticked, Seen(line, unticked)).Text, StringComparison.Ordinal);
        // known to be in other rooms only: no maybe of this bedroom
        Assert.Empty(Escape(["closet"]).NeedsOne.Single(g => g.Key == "301-1").Maybe);
    }

    [Fact]
    public void An_apartment_with_a_door_into_a_corridor_needs_none_here_its_way_out_not_asked()
    {
        var (_, _, exit) = Build(new OpeningSides("d101c", "101-2", "c1", "l1", "Level 1", 0));
        Assert.Equal(["Apt 104"], exit.NeedsOne.Select(g => g.Name));
    }

    [Fact]
    public void A_unit_whose_number_may_be_its_level_s_is_grouped_by_level_never_a_floor_by_apartment()
    {
        var on = "Building A - Level 1";
        var model = new RevitModel
        {
            Document = "building a", ProjectMarks = new Dictionary<Guid, MarkValue>(),
            Marked = [Room("a1b", "Bedroom", "A1-1", true) with { LevelName = on }, Room("a1l", "Living", "A1-2", false) with { LevelName = on },
                      Window("wa1", 3, 5, "Casement") with { LevelName = on }],
        };
        var escape = SetupChecklist.Build(model, [new("wa1", "a1b", null, "l1", on, 0)], "building", routes: true).Single(l => l.Key == "escape_opening");
        Assert.Equal([TickBoxes.LevelOf(on)], FlatTicks.Bedrooms(escape, null).Select(g => g.Group));   // the safe side (review round 7)
        Assert.Equal([TickBoxes.LevelOf(on)], escape.YesNo.Select(e => e.Group));
    }

    // a house's doors to the outside: the front door (fd) and a second unit's door (sd)
    private static ChecklistLine HouseExit(string use, bool adu = false)
    {
        var model = new RevitModel
        {
            Document = "house",
            ProjectMarks = adu ? M((Marks.AccessoryDwellingUnit, new MarkValue(true, 1))) : new Dictionary<Guid, MarkValue>(),
            Marked = [Room("lv1", "Living", "101", false), Room("lv2", "Living", "201", false), Door("fd"), Door("sd")],
        };
        return SetupChecklist.Build(model, [new("fd", "lv1", null, "l1", "Level 1", 0), new("sd", "lv2", null, "l1", "Level 1", 0)],
                                    "house", routes: false, projectUse: use).Single(l => l.Key == "exit_door");
    }

    [Fact]
    public void Only_a_house_of_one_unit_is_said_to_need_one_exit_door()
    {
        Assert.Equal(["The house"], HouseExit("one_family_detached").NeedsOne.Select(g => g.Name));
        // each unit has its own exit door (R318.2): "the house" needing one would misstate it (review round 8)
        Assert.Empty(HouseExit("two_family").NeedsOne);
        Assert.Empty(HouseExit("one_family_semi_detached").NeedsOne);
        Assert.Empty(HouseExit("one_family_attached").NeedsOne);
        Assert.Empty(HouseExit("one_family_detached", adu: true).NeedsOne);
        Assert.Contains(FlatTicks.Rows(HouseExit("two_family"), new SetupDraft()), r => r.E.Id == "sd");   // still a row
    }

    [Fact]
    public void The_page_draws_its_rows_as_tick_boxes_never_a_menu_and_saves_only_through_its_confirmation()
    {
        var ui = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "RoomsStep.cs"));
        Assert.Contains(": FlatTicks.Applies(l) ? Flat(l)", ui, StringComparison.Ordinal);
        Assert.Contains("_do.SavePage(i.Key, i.Name, seen);", ui, StringComparison.Ordinal);
        Assert.DoesNotContain("OnePick", ui, StringComparison.Ordinal);
        // the page's Save only opens the confirmation; nothing is written by it
        Assert.Contains("save.Click += (_, _) =>\n            {\n                _open.Add(key);", ui.Replace("\r\n", "\n"), StringComparison.Ordinal);
    }

    [Fact]
    public void A_corridor_s_blank_pass_through_is_said_to_the_checker()
    {
        var notes = new List<InteriorNote>();
        RouteReader.RoomMarks(new RoomMarks("c1", "Corridor", false, Use: "corridor", Lockable: false), new System.Text.Json.Nodes.JsonObject(), notes);
        Assert.Contains(notes, n => n.Part == "c1" && n.Field == "pass_through");
    }

    [Fact]
    public void A_level_s_own_number_is_never_an_apartment_and_a_corridor_holding_no_is_still_asked()
    {
        Assert.True(RoomNames.IsLevel("10", "Level 10"));
        Assert.True(RoomNames.IsLevel("B1", "B1 - Basement"));
        Assert.False(RoomNames.IsLevel("101", "Level 1"));
        Assert.False(RoomNames.IsLevel("2B", "Level 2"));
        // the level's number, a level letter before it or inside a word of the level's (review round 5)
        Assert.True(RoomNames.IsLevel("L1", "Level 1"));
        Assert.True(RoomNames.IsLevel("01", "L1"));
        Assert.True(RoomNames.IsLevel("01", "1st Floor"));
        Assert.True(RoomNames.IsLevel("B1", "Basement 1"));
        Assert.False(RoomNames.IsLevel("12", "Level 1"));
        // a decimal elevation or another number in the name never hides the level's own (review round 7)
        Assert.True(RoomNames.IsLevel("01", "Level 1 - EL 412.50"));
        Assert.True(RoomNames.IsLevel("02", "Level 2 (EL. 12.00)"));
        Assert.True(RoomNames.IsLevel("02", "Level 2 - Bldg 3"));
        // read broadly on purpose: a unit whose number may be its level's is grouped by level, its doors tick boxes,
        // never a floor read as one apartment whose one exit pick writes No on the others (review round 7)
        Assert.True(RoomNames.IsLevel("A1", "Building A - Level 1"));
        Assert.True(RoomNames.IsLevel("10", "Level 2 (10'-0\")"));
        // a ground floor numbered 0 (review round 8: "0" trimmed to nothing never matched)
        Assert.True(RoomNames.IsLevel("00", "L0"));
        Assert.True(RoomNames.IsLevel("L0", "Level 0"));
        Assert.True(RoomNames.IsLevel("L0", "Level 0 - Ground"));
        Assert.False(RoomNames.IsLevel("10", "Level 0"));
        var model = new RevitModel
        {
            Document = "corridor", ProjectMarks = new Dictionary<Guid, MarkValue>(),
            Marked = [Room("c1", "Corridor", "C1", false, use: "Corridor") with
                      { Instance = M((Marks.SleepingRoom, new MarkValue(true, 0)), (Marks.Use, new MarkValue(true, Text: "Corridor")), (Marks.PassThrough, new MarkValue(true, 0))) }],
        };
        var pass = SetupChecklist.Build(model, [], "building", routes: true).Single(l => l.Key == "pass_through");
        Assert.Contains(pass.YesNo, e => e.Id == "c1");                     // its No is read: shown so it can be undone
    }

    [Theory]
    [InlineData("101-1", "101")]
    [InlineData("2B-3", "2B")]
    [InlineData("B-101", null)]
    [InlineData("BR-1", null)]
    [InlineData("C-1", null)]
    [InlineData("2-01", null)]
    [InlineData("10-01", "10")]                                        // its own; the checklist drops it on Level 10 (IsLevel)
    [InlineData("101", null)]
    [InlineData("101-", null)]
    [InlineData(null, null)]
    public void A_unit_is_what_a_room_number_says_before_its_last_dash(string? number, string? unit) =>
        Assert.Equal(unit, RoomNames.UnitOf(number));
}
