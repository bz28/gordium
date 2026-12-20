using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Step 3's list pages (GOD-21, Ben 2026-12-19): a card opens its list's own page; Back keeps every pick in the
/// draft (nothing written, the card counting what is not saved); an Accept or Save written whole returns to step 3,
/// which says what was saved; a list's Save writes exactly its share of Save and check's writes, never more.</summary>
public sealed class ListPagesTests
{
    private static Dictionary<Guid, MarkValue> M(params (MarkDefinition Mark, MarkValue Value)[] marks) => marks.ToDictionary(m => m.Mark.Guid, m => m.Value);

    private static MarkedElement Room(string id, string name, bool sleeping) => new()
    {
        UniqueId = id, BuiltInCategory = Marks.Rooms, Name = name, Number = id, LevelName = "Level 1", Placement = RoomPlacement.Placed, Area = 120,
        Instance = M((Marks.SleepingRoom, new MarkValue(true, sleeping ? 1 : 0))),
    };

    private static MarkedElement Window(string id, string operation) => new()
    {
        UniqueId = id, BuiltInCategory = Marks.Windows, Name = $"{operation} window", Family = $"Window-{operation}", Number = id.ToUpperInvariant(),
        LevelName = "Level 1", TypeUniqueId = $"type-{operation}", TypeWidth = 3, TypeHeight = 5,
        Type = M((Marks.Operation, new MarkValue(true, Text: operation))),
    };

    private static MarkedElement Door(string id) => new()
    {
        UniqueId = id, BuiltInCategory = Marks.Doors, Name = "Single-Flush", Family = "Single-Flush", Number = id.ToUpperInvariant(), LevelName = "Level 1",
        TypeUniqueId = "type-door", TypeWidth = 3, TypeHeight = 7,
    };

    // apartment 101: a bedroom with two windows that open (blank), its living room with a door out; a corridor
    private static SetupScreen Flats()
    {
        var model = new RevitModel
        {
            Document = "flats",
            Marked =
            [
                Room("101-1", "Bedroom", true), Room("101-2", "Living", false), Room("c1", "Corridor", false),
                Window("wn01", "Casement"), Window("wn02", "Awning"), Door("d101"), Door("d101c"),
            ],
            ProjectMarks = new Dictionary<Guid, MarkValue>(),
        };
        OpeningSides Out(string id, string room) => new(id, room, null, "l1", "Level 1", 0);
        var lines = SetupChecklist.Build(model, [Out("wn01", "101-1"), Out("wn02", "101-1"), Out("d101", "101-2")], "building", routes: true);
        return new SetupScreen("building", [], lines, [], []);
    }

    [Fact]
    public void A_card_opens_its_list_s_page_alone_and_the_keyboard_goes_to_its_title()
    {
        var open = new HashSet<string> { SetupPages.RoomsKey };
        Assert.Null(ListPages.Open(open));
        ListPages.Show(open, "escape_opening");
        Assert.Equal("escape_opening", ListPages.Open(open));
        Assert.Contains(ListPages.FocusTitleKey, open);
        ListPages.Show(open, "exit_door");
        Assert.Equal("exit_door", ListPages.Open(open));
        Assert.Single(open, k => k.StartsWith(ListPages.Prefix, StringComparison.Ordinal));
        Assert.Equal(SetupPage.Rooms, SetupPages.Of(open));                // still step 3
    }

    [Fact]
    public void Back_keeps_every_pick_in_the_draft_and_the_card_counts_them_not_saved()
    {
        var screen = Flats();
        var escape = screen.Lines.Single(l => l.Key == "escape_opening");
        var draft = new SetupDraft();
        var open = new HashSet<string> { SetupPages.RoomsKey };
        ListPages.Show(open, "escape_opening");
        draft.Pick(Marks.EscapeOpening, "101-1", "Bedroom", "wn02");
        ListPages.Close(open);
        Assert.Null(ListPages.Open(open));
        Assert.Contains(ListPages.FocusCardPrefix + "escape_opening", open);  // the keyboard back on its card
        Assert.Equal(SetupPage.Rooms, SetupPages.Of(open));
        // nothing forgotten: the pick still the row's, still written by Save, counted on the card
        Assert.Equal(PickState.YourPick, OnePicks.Rows(escape, draft)[0].State);
        // one pick is one answer, though Save writes two values for it (its Yes, the room's other window No)
        Assert.Equal(2, ListPages.Writes(screen, draft, "escape_opening").Count);
        Assert.Equal(1, ListPages.Unsaved(screen, draft, "escape_opening"));
        Assert.Equal("1 unsaved pick", ListPages.UnsavedWords(screen, draft, "escape_opening"));     // the card's words
        Assert.Null(ListPages.UnsavedWords(0, "pick"));
        Assert.Equal(2, TickBoxes.AllWrites(screen, draft).Count);          // Save and check would still write them
    }

    [Fact]
    public void Accept_or_save_written_whole_returns_to_step_3_which_says_what_was_saved()
    {
        var open = new HashSet<string> { SetupPages.RoomsKey };
        ListPages.Show(open, "escape_opening");
        var words = ListPages.SavedWords(15, "pick", "Escape windows");
        Assert.Equal("Saved 15 picks in Escape windows", words);
        ListPages.Saved(open, "escape_opening", words);
        Assert.Null(ListPages.Open(open));
        Assert.Equal(words, ListPages.SavedLine(open));
        Assert.Equal(SetupPage.Rooms, SetupPages.Of(open));
        // the next page opened, or another step shown: the line gone, no page kept behind it
        ListPages.Show(open, "exit_door");
        Assert.Null(ListPages.SavedLine(open));
        SetupPages.Show(open, SetupPage.CodeBooks);
        Assert.Null(ListPages.Open(open));
        SetupPages.Show(open, SetupPage.Rooms);
        Assert.Null(ListPages.Open(open));                                  // step 3 again: its cards, never the old page
    }

    [Fact]
    public void A_list_s_save_writes_exactly_its_share_of_save_and_check_s_writes()
    {
        var screen = Flats();
        var draft = new SetupDraft();
        draft.Pick(Marks.EscapeOpening, "101-1", "Bedroom", "wn01");
        var pass = screen.Lines.Single(l => l.Key == "pass_through");
        draft.TickMark(Marks.PassThrough, "c1", pass.YesNo.Single(e => e.Id == "c1").Name, true);
        var escape = ListPages.Writes(screen, draft, "escape_opening");
        Assert.Equal([("wn01", 1), ("wn02", 0)], escape.Select(w => (w.Element, w.Value.Integer)).OrderBy(x => x.Element));
        Assert.Equal([("c1", 1)], ListPages.Writes(screen, draft, "pass_through").Select(w => (w.Element, w.Value.Integer)));
        Assert.Contains(pass.YesNo, e => e.Id == "c1");
        // every list's Save together writes what Save and check writes, nothing else; a suggestion never (Accept's)
        var lists = new[] { RoomsMarks.SleepingKey }.Concat(screen.Lines.Select(l => l.Key)).Distinct();
        var each = lists.SelectMany(k => ListPages.Writes(screen, draft, k)).Select(w => (w.Element, w.Mark.Guid, w.Value.Integer)).OrderBy(x => x.Element).ToList();
        Assert.Equal(TickBoxes.AllWrites(screen, draft).Select(w => (w.Element, w.Mark.Guid, w.Value.Integer)).OrderBy(x => x.Element), each);
        Assert.Empty(ListPages.Writes(screen, new SetupDraft(), "escape_opening"));
        Assert.Empty(ListPages.Writes(screen, draft, "no_such_list"));
    }

    [Fact]
    public void The_header_counts_what_is_not_answered_a_gordium_pick_included_until_accepted()
    {
        var screen = Flats();
        var escape = screen.Lines.Single(l => l.Key == "escape_opening");
        var draft = new SetupDraft();
        var row = OnePicks.Rows(escape, draft).Single();
        Assert.Equal(PickState.GordiumsPick, row.State);
        Assert.True(ListPages.Needs(row));                                  // blank in the model until accepted
        var others = TickBoxes.Of(escape, draft);
        var (need, total) = ListPages.Counts(screen, draft, "escape_opening");
        Assert.Equal(1 + others.Boxes.Count(ListPages.Needs), need);
        Assert.Equal(1 + others.Boxes.Count, total);
        draft.Pick(Marks.EscapeOpening, "101-1", "Bedroom", "wn01");
        Assert.False(ListPages.Needs(OnePicks.Rows(escape, draft).Single()));   // the architect's own pick
        Assert.Equal("1 of 6 not answered yet", ListPages.Progress(1, 6));
        Assert.Equal("9 of 12 not answered yet", ListPages.Progress(9, 12));
        Assert.Equal("All answered", ListPages.Progress(0, 21));
        // never "needs you": the card says that only of a row Gordium can't pick
        Assert.DoesNotContain("need", ListPages.Progress(3, 21), StringComparison.Ordinal);
    }
    [Fact]
    public void A_list_s_answers_are_forgotten_once_its_save_wrote_them_never_kept_over_an_undo()
    {
        var screen = Flats();
        var pass = screen.Lines.Single(l => l.Key == "pass_through");
        var draft = new SetupDraft();
        draft.Pick(Marks.EscapeOpening, "101-1", "Bedroom", "wn01");
        draft.TickMark(Marks.PassThrough, "c1", pass.YesNo.Single(e => e.Id == "c1").Name, true);
        Assert.Equal(1, ListPages.Unsaved(screen, draft, "escape_opening"));
        // written whole: forgotten, so a Ctrl+Z (the model blank again, as this screen) shows nothing unsaved and Save and
        // check never writes it back; another list's answer kept
        ListPages.Forget(screen, draft, "escape_opening");
        Assert.Equal(0, ListPages.Unsaved(screen, draft, "escape_opening"));
        Assert.Empty(ListPages.Writes(screen, draft, "escape_opening"));
        Assert.Equal([("c1", 1)], ListPages.Writes(screen, draft, "pass_through").Select(w => (w.Element, w.Value.Integer)));
        ListPages.Forget(screen, draft, "pass_through");
        Assert.Empty(TickBoxes.AllWrites(screen, draft));
    }

    [Fact]
    public void A_write_committed_late_never_closes_another_list_s_page()
    {
        var open = new HashSet<string> { SetupPages.RoomsKey };
        ListPages.Show(open, "locked_rooms");
        ListPages.Saved(open, "escape_opening", "Saved 2 picks in Escape windows");
        Assert.Equal("locked_rooms", ListPages.Open(open));               // the page opened since stays
        Assert.Null(ListPages.SavedLine(open));
        ListPages.Close(open);
        ListPages.Saved(open, "escape_opening", "Saved 2 picks in Escape windows");
        Assert.Equal("Saved 2 picks in Escape windows", ListPages.SavedLine(open));   // from step 3's cards: said there
    }

    [Fact]
    public void The_rooms_card_counts_the_architect_s_own_answers_never_gordium_s_pre_ticks()
    {
        SleepingRoomRow[] rooms =
        [
            new("bed1", "Bedroom 1", "Level 2", Ticked: true, Marked: null, "Ticked because its name says Bedroom", ByYou: false),
            new("den", "Den", "Level 1", Ticked: false, Marked: null, "Unticked by you", ByYou: true),
            new("bath", "Bath", "Level 1", Ticked: false, Marked: null, "", ByYou: false),
        ];
        var screen = new SetupScreen("house", [], [], [], []) { Rooms = rooms };
        var draft = new SetupDraft();
        draft.SeeRooms(rooms);
        Assert.Equal(2, ListPages.Writes(screen, draft, RoomsMarks.SleepingKey).Count);   // Save marks both
        Assert.Equal(1, ListPages.Unsaved(screen, draft, RoomsMarks.SleepingKey));        // the den alone is theirs
    }

    [Fact]
    public void A_list_page_s_write_is_counted_once_by_step_3_never_by_a_second_number()
    {
        // the pane's top never says "Saved 5" beside step 3's "Saved 2 picks"; an Accept counts what it writes (one per
        // element and mark), never a suggestion twice
        var flow = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "SetupFlow.cs"));
        Assert.Contains("committed is not null ? \"Saved as one undo step (Ctrl+Z undoes it).\"", flow, StringComparison.Ordinal);
        Assert.Contains("ListPages.AcceptSaid(_screen, _draft, l.Key, taken, 0, SetupWrites.Accept(taken).Count", Env.SetupUi, StringComparison.Ordinal);
        Assert.Contains("ListPages.AcceptSaid(_screen, _draft, line.Key, taken, SetupWrites.Accept(taken).Count, 0", Env.SetupUi, StringComparison.Ordinal);
        Assert.DoesNotContain("SavedWords(l.Suggestions.Count", Env.SetupUi, StringComparison.Ordinal);
    }

    // Ben, 2026-12-19 (Revit test15): the escape windows' page
    [Fact]
    public void Room_names_show_in_normal_case_abbreviations_and_mixed_case_kept()
    {
        Assert.Equal("Bedroom 1", OnePicks.NormalCase("BEDROOM 1"));
        Assert.Equal("Primary bedroom (204)", OnePicks.NormalCase("PRIMARY BEDROOM (204)"));
        Assert.Equal("MBR 2", OnePicks.NormalCase("MBR 2"));
        // review round 2: a short word with a vowel is a word, never kept in capitals
        Assert.Equal("Bedroom off the hall", OnePicks.NormalCase("BEDROOM OFF THE HALL"));
        Assert.Equal("Den", OnePicks.NormalCase("DEN"));
        Assert.Equal("Bed 2", OnePicks.NormalCase("BED 2"));
        Assert.Equal("Living RM", OnePicks.NormalCase("LIVING RM"));
        Assert.Equal("WIC", OnePicks.NormalCase("WIC"));
        // a unit's or room's letter and a Roman numeral kept (round 3)
        Assert.Equal("Unit A", OnePicks.NormalCase("UNIT A"));
        Assert.Equal("Bedroom 2B", OnePicks.NormalCase("BEDROOM 2B"));
        Assert.Equal("Bedroom II", OnePicks.NormalCase("BEDROOM II"));
        Assert.Equal("Bedroom 1", OnePicks.NormalCase("Bedroom 1"));
        Assert.Equal("Den of McAllister", OnePicks.NormalCase("Den of McAllister"));
        Assert.Equal("204", OnePicks.NormalCase("204"));
        Assert.Equal("", OnePicks.NormalCase(""));
    }

    [Fact]
    public void A_pick_page_has_one_accept_counting_its_picks_and_the_other_openings_suggestions()
    {
        Assert.Equal("Accept 2 picks and 15 more", OnePicks.AcceptWords(2, 15));
        Assert.Equal("Accept 1 pick", OnePicks.AcceptWords(1, 0));
        Assert.Equal("Accept 15", OnePicks.AcceptWords(0, 15));
        Assert.Equal("Saved 1 pick and 6 answers in Escape windows", ListPages.SavedWords(1, 6, "Escape windows"));
        Assert.Equal("Saved 2 picks in Escape windows", ListPages.SavedWords(2, 0, "Escape windows"));
        // the page builds one Accept: the chips' suggestions go in the same write, never a button of their own
        Assert.DoesNotContain("_do.Accept(others)", Env.SetupUi, StringComparison.Ordinal);
        Assert.DoesNotContain("_do.Accept(list.FoldedNos)", Env.SetupUi, StringComparison.Ordinal);
        Assert.DoesNotContain("_c.SuggestionRow(", Env.SetupUi, StringComparison.Ordinal);
    }

    [Fact]
    public void With_nothing_left_to_answer_the_primary_is_done_never_show_in_model()
    {
        Assert.Equal(ListPages.AcceptTag, ListPages.Primary([null, ListPages.SaveTag, ListPages.AcceptTag]));
        Assert.Equal(ListPages.SaveTag, ListPages.Primary([ListPages.SaveTag, ListPages.AllNoTag]));
        Assert.Equal(ListPages.AllNoTag, ListPages.Primary([ListPages.AllNoTag, "setup.show"]));
        Assert.Null(ListPages.Primary(["setup.show", "setup.take_back", null]));       // then "Done" is
        Assert.Contains("back.Content = ListPages.Done;", Env.SetupUi, StringComparison.Ordinal);
    }

    [Fact]
    public void The_other_openings_are_a_section_saying_why_never_folded()
    {
        Assert.Equal("Other windows and doors (15) · not in a bedroom", ListPages.OthersHeading("escape_opening", 15));
        Assert.Contains("basement", ListPages.OthersWhy("escape_opening"), StringComparison.Ordinal);
        Assert.Contains("exit door", ListPages.OthersWhy(TickBoxes.ExitDoorKey), StringComparison.Ordinal);
        // a unit's second door to the outside is one of the exit page's others: never said "not a way out" (round 2)
        Assert.Equal("Other doors (2)", ListPages.OthersHeading(TickBoxes.ExitDoorKey, 2));
        Assert.DoesNotContain("FoldedNos", Env.SetupUi, StringComparison.Ordinal);
        // a not-bedroom window's suggested No is a box, counted in the page's head like any
        var line = new ChecklistLine("escape_opening", Marks.EscapeOpening, "Escape windows", "window", 0, 1, ["W1"], false, false, "", "",
                                     [new("W1", false, Marks.EscapeOpening, new MarkValue(true, 0), "No", "W1", "a living room")], [])
        { YesNo = [new("W1", "W1", null, null) { Room = "Living" }] };
        var list = TickBoxes.Of(line, new SetupDraft());
        Assert.Equal(["W1"], list.Boxes.Select(b => b.Id));
        Assert.Equal(1, list.NotAnswered);
    }

    // design audit, 2026-12-19
    [Fact]
    public void Step_three_s_done_marks_are_grey_never_the_pass_green()
    {
        Assert.Equal(PanelTokens.TextMuted, ListPages.DoneInk);
        Assert.NotEqual(PanelTokens.TreePassInk, ListPages.DoneInk);
        Assert.DoesNotContain("TreePassInk", Env.SetupUi, StringComparison.Ordinal);
    }

    [Fact]
    public void A_step_s_foot_says_only_what_is_missing_on_that_step()
    {
        Assert.True(SetupPages.FootSays(SetupPage.Project, false));
        Assert.True(SetupPages.FootSays(SetupPage.CodeBooks, true));
        Assert.False(SetupPages.FootSays(SetupPage.CodeBooks, false));
        Assert.False(SetupPages.FootSays(SetupPage.Rooms, false));       // never step 1's "Choose the zoning district"
        Assert.False(SetupPages.FootSays(SetupPage.Rooms, true));
        Assert.False(SetupPages.FootSays(SetupPage.MoreFacts, false));
        Assert.Contains("!SetupPages.FootSays(Page,", Env.SetupUi, StringComparison.Ordinal);
    }

    // review round 2 of the list pages
    // a bedroom whose two windows open (Gordium picks one), a living room's window and a door out, each a chip with
    // Gordium's suggested No
    private static ChecklistLine EscapeWithOthers()
    {
        static Suggestion S(string id, bool yes) =>
            new(id, false, Marks.EscapeOpening, new MarkValue(true, yes ? 1 : 0), yes ? "Yes" : "No", id, yes ? "the largest operable" : "not in a bedroom");
        return new ChecklistLine("escape_opening", Marks.EscapeOpening, "Escape windows", "window", 0, 4, ["W1", "W2", "W3", "D1"], false, false, "", "",
                                 [S("W1", true), S("W2", false), S("W3", false), S("D1", false)], [])
        {
            YesNo =
            [
                new("W1", "W1", null, null) { Room = "Bedroom", SleepingRoom = true },
                new("W2", "W2", null, null) { Room = "Bedroom", SleepingRoom = true },
                new("W3", "W3", null, null) { Room = "Living" },
                new("D1", "D1", null, null) { Room = "Living" },
            ],
            OnePick = [new PickGroup("bed", "Bedroom", "Apartment 1", ["W1", "W2"], [new("W1", "W1", null, true), new("W2", "W2", null, false)])],
        };
    }

    [Fact]
    public void The_page_s_one_accept_takes_gordium_s_pick_and_the_chips_still_suggested_never_an_answered_one()
    {
        var line = EscapeWithOthers();
        var draft = new SetupDraft();
        var (take, picks, others, words) = ListPages.PageAccept(line, TickBoxes.Of(line, draft), draft);
        Assert.Equal(1, picks);
        Assert.Equal(["D1", "W3"], others.Select(x => x.Element).Order());
        // the row's pick (W1 Yes, W2 No) and both chips' Nos, written as one
        Assert.Equal(["D1:0", "W1:1", "W2:0", "W3:0"], SetupWrites.Accept(take).Select(w => $"{w.Element}:{w.Value.Integer}").Order());
        Assert.Equal("Saved 1 pick and 2 answers in Escape windows", words);
        // the architect answers W3 themselves: never taken, never counted
        draft.TickMark(Marks.EscapeOpening, "W3", "W3", true);
        (take, picks, others, words) = ListPages.PageAccept(line, TickBoxes.Of(line, draft), draft);
        Assert.Equal(["D1"], others.Select(x => x.Element));
        Assert.DoesNotContain(take, x => x.Element == "W3");
        Assert.Equal("Saved 1 pick and 1 answer in Escape windows", words);
        // and the page's button sends exactly this take
        Assert.Contains("var (take, n, others, words) = ListPages.PageAccept(line, list, _draft);", Env.SetupUi, StringComparison.Ordinal);
        Assert.Contains("_do.AcceptList(list.Key, take, ListPages.AcceptSaid(_screen, _draft, list.Key, take, n, SetupWrites.Accept(others).Count", Env.SetupUi, StringComparison.Ordinal);
    }

    [Fact]
    public void Done_is_the_primary_only_with_nothing_left_not_answered()
    {
        Assert.True(ListPages.BackIsDone(noAnswering: true, need: 0));
        Assert.False(ListPages.BackIsDone(noAnswering: true, need: 3));     // "3 of 5 not answered yet": a plain Back
        Assert.False(ListPages.BackIsDone(noAnswering: false, need: 0));
        // the foot asks it with the page's own header count (round 3)
        Assert.Contains("ListPages.BackIsDone(primary is null, ListPages.Counts(_screen, _draft, i.Key).Need)", Env.SetupUi, StringComparison.Ordinal);
    }

    [Fact]
    public void A_page_s_save_counts_picks_and_answers_apart()
    {
        var line = EscapeWithOthers();
        var screen = new SetupScreen("building", [], [line], [], []);
        var draft = new SetupDraft();
        draft.TickMark(Marks.EscapeOpening, "W3", "W3", false);
        draft.TickMark(Marks.EscapeOpening, "D1", "D1", false);
        Assert.Equal((0, 2), ListPages.UnsavedParts(screen, draft, "escape_opening"));
        Assert.Equal("2 unsaved answers", ListPages.UnsavedWords(screen, draft, "escape_opening"));    // never "2 picks"
        draft.Pick(Marks.EscapeOpening, "bed", "Bedroom", "W2");
        Assert.Equal((1, 2), ListPages.UnsavedParts(screen, draft, "escape_opening"));
        Assert.Equal("1 pick and 2 answers", ListPages.PartsWords(1, 2));
        Assert.Equal("Saved 1 pick and 2 answers in Escape windows", ListPages.SavedNow(screen, draft, "escape_opening", "Escape windows"));
        // the words counted from what is written when Save runs (after the model is read again), never at the click
        Assert.Contains("words = ListPages.SavedNow(Screen(), Draft, list, name);", File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "SetupFlow.cs")), StringComparison.Ordinal);
    }

    [Fact]
    public void A_page_whose_list_is_gone_is_forgotten_never_reopened_unasked()
    {
        var screen = Flats();
        var open = new HashSet<string> { SetupPages.RoomsKey };
        ListPages.Show(open, "escape_opening");
        Assert.Equal("escape_opening", ListPages.Keep(open, screen));                  // on the screen: kept
        ListPages.Show(open, "no_such_list");
        Assert.Null(ListPages.Keep(open, screen));                                    // gone: forgotten
        Assert.Null(ListPages.Open(open));
        ListPages.Show(open, RoomsMarks.SleepingKey);
        Assert.Equal(RoomsMarks.SleepingKey, ListPages.Keep(open, new SetupScreen("building", [], [], [], [])));
        Assert.Contains("List = ListPages.Keep(_open, _screen);", Env.SetupUi, StringComparison.Ordinal);
    }

    // Revit walkthrough test16 (2026-12-19)
    [Fact]
    public void Every_chip_says_its_value_in_words()
    {
        TickBox B(TickAnswer a, bool pending = false, bool suggested = false) => new("W", "WN03", "Living", a, suggested, a == TickAnswer.Blank, "") { Pending = pending };
        Assert.Equal("Yes", TickBoxes.ChipWord(B(TickAnswer.Yes)));
        Assert.Equal("No", TickBoxes.ChipWord(B(TickAnswer.No)));
        Assert.Equal("No (suggested)", TickBoxes.ChipWord(B(TickAnswer.No, pending: true, suggested: true)));
        Assert.Equal("Yes (suggested)", TickBoxes.ChipWord(B(TickAnswer.Yes, pending: true, suggested: true)));
        Assert.Equal("Yes (pre-ticked)", TickBoxes.ChipWord(B(TickAnswer.Yes, suggested: true), sleeping: true));
        Assert.Equal("?", TickBoxes.ChipWord(B(TickAnswer.Blank)));
        // the chip draws it, whatever its answer (never a Yes with no word)
        Assert.Contains("var mark = TickBoxes.ChipWord(b, list.Key == RoomsMarks.SleepingKey);", Env.SetupUi, StringComparison.Ordinal);
    }

    [Fact]
    public void Hide_answered_keeps_what_was_just_changed_until_the_page_is_left()
    {
        var open = new HashSet<string> { SetupPages.RoomsKey };
        ListPages.Show(open, "escape_opening");
        open.Add(ListPages.NeedsOnlyKey);
        Assert.False(ListPages.Shown(open, "WN03", needs: false));
        ListPages.Touch(open, "WN03");                                         // the architect ticks it
        Assert.True(ListPages.Shown(open, "WN03", needs: false));
        ListPages.Close(open);                                                 // left: forgotten
        open.Add(ListPages.NeedsOnlyKey);
        Assert.False(ListPages.Shown(open, "WN03", needs: false));
        Assert.Contains("ListPages.Touch(_open, b.Id);", Env.SetupUi, StringComparison.Ordinal);
    }

    [Fact]
    public void A_page_s_accept_saves_the_architect_s_own_answers_too()
    {
        var line = EscapeWithOthers();
        var screen = new SetupScreen("building", [], [line], [], []);
        var draft = new SetupDraft();
        draft.TickMark(Marks.EscapeOpening, "D1", "D1", true);                 // their own answer, over Gordium's No
        var list = TickBoxes.Of(line, draft);
        var (take, picks, others, _) = ListPages.PageAccept(line, list, draft);
        var writes = ListPages.AcceptWrites(screen, draft, "escape_opening", take);
        Assert.Contains(writes, w => w.Element == "D1" && w.Value.Integer == 1);   // theirs written, never Gordium's No
        Assert.DoesNotContain(writes, w => w.Element == "D1" && w.Value.Integer == 0);
        Assert.Contains(writes, w => w.Element == "W3" && w.Value.Integer == 0);
        Assert.Equal("Saved 1 pick and 2 answers in Escape windows",
                     ListPages.AcceptSaid(screen, draft, "escape_opening", take, picks, SetupWrites.Accept(others).Count, "Escape windows"));
        Assert.Equal("Accept 1 pick and 1 more and save 1 answer", ListPages.AcceptLabel(OnePicks.AcceptWords(picks, others.Count), screen, draft, "escape_opening"));
        // the flow writes them in the same undo step, then forgets them from the draft
        var flow = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "SetupFlow.cs"));
        Assert.Contains("() => (ListPages.AcceptWrites(Screen(), Draft, list, accepted), [])", flow, StringComparison.Ordinal);
    }

    [Fact]
    public void A_list_card_says_its_page_s_count()
    {
        var line = EscapeWithOthers() with { OnePick = [] };
        var screen = new SetupScreen("building", [], [line], [], []);
        var draft = new SetupDraft();
        foreach (var id in new[] { "W1", "W2", "W3", "D1" })
            draft.TickMark(Marks.EscapeOpening, id, id, false);
        var (need, total) = ListPages.Counts(screen, draft, "escape_opening");
        Assert.Equal(0, need);
        Assert.StartsWith("All answered", RoomsMarks.NeedsLine(line, need, total), StringComparison.Ordinal);   // never "4 suggested"
        Assert.StartsWith("All answered", ListPages.CardLine(screen, draft, line), StringComparison.Ordinal);
    }

    [Fact]
    public void A_per_type_page_counts_and_names_its_types_as_its_card_does()
    {
        var line = new ChecklistLine("clear_opening", Marks.ClearConfirmed, "Clear opening confirmed", "window and door types", 4, 6,
                                     [.. Enumerable.Range(0, 33).Select(i => $"e{i}")], true, false, "", "", [], [])
        { UnsetNames = ["Casement 3'-0\" × 5'-0\" (20)", "Single-Flush 3'-0\" × 7'-0\" (13)"] };
        var screen = new SetupScreen("building", [], [line], [], []);
        Assert.Equal((2, 6), ListPages.Counts(screen, null, "clear_opening"));      // types, never their 33 elements
        Assert.StartsWith("2 window and door types", RoomsMarks.NeedsLine(line), StringComparison.Ordinal);
        Assert.Contains("foreach (var name in l.UnsetNames)", Env.SetupUi, StringComparison.Ordinal);
    }

    [Fact]
    public void Polish_from_the_walkthrough()
    {
        var line = EscapeWithOthers();
        Assert.StartsWith("Gordium: Escape opening (Escape windows). ", RoomsMarks.MarkTip(line), StringComparison.Ordinal);
        Assert.StartsWith("Gordium: Escape opening. ", RoomsMarks.MarkTip(line with { Title = "Escape opening" }), StringComparison.Ordinal);   // never "Gordium: Gordium:"
        Assert.Equal("Residential", RoomFunctions.Menu[0]);                                                  // a home's uses first
        Assert.Equal(RoomFunctions.Words.Count, RoomFunctions.Menu.Count);
        Assert.Equal(RoomFunctions.Words.Order(), RoomFunctions.Menu.Order());
        Assert.True(SetupPages.SecondClick(2));                                 // a double click never skips a step
        Assert.False(SetupPages.SecondClick(1));
        Assert.Contains("b.PreviewMouseLeftButtonDown += SecondClickIgnored;", Env.SetupUi, StringComparison.Ordinal);
        Assert.Contains("line.Children.Remove(back);", Env.SetupUi, StringComparison.Ordinal);       // one Back on a page
        Assert.Contains("new ColumnsPanel { Columns = 1, Tag = TwoColumnsTag }", Env.SetupUi, StringComparison.Ordinal);               // rows as tall as their own
    }

    [Fact]
    public void Every_change_of_the_pane_s_body_moves_its_tabs()
    {
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsView.cs"));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(view, @"_bodyHost\.Child = "));       // ShowBody's alone
        Assert.Contains("_bodyHost.Child = body;\n        UpdateTabs();", view.Replace("\r\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public void The_summary_names_step_three_s_lists_that_need_you()
    {
        var line = EscapeWithOthers();
        var screen = new SetupScreen("building", [], [line], [], []);
        Assert.Contains("Needs you: Escape windows", SetupSummary.RoomsLine(screen), StringComparison.Ordinal);
    }

    // review of the walkthrough fixes
    [Fact]
    public void A_card_says_all_answered_only_when_its_page_answers_every_one_and_some_are_unsaved()
    {
        // the exits: no door blank (a blank door is "not an exit"), none marked, so the line isn't done: its own words
        var exits = new ChecklistLine("exits", Marks.ExitDoor, "Exits", "doors", 0, 2, ["d1", "d2"], false, false, "", "", [], [])
        {
            Picks = [new PickElement("d1", "D1", "Doors", null, [PickLists.NotAnExit, "Exit"]), new PickElement("d2", "D2", "Doors", null, [PickLists.NotAnExit, "Exit"])],
            NoneWord = PickLists.NotAnExit, DoneWhen = false, CountWords = "Exits: 0 doors marked as exits",
        };
        var screen = new SetupScreen("building", [], [exits], [], []);
        Assert.Equal(0, ListPages.Counts(screen, null, "exits").Need);
        Assert.DoesNotContain("All answered", ListPages.CardLine(screen, null, exits), StringComparison.Ordinal);
        Assert.Contains("RoomsMarks.NeedsLine(line)", File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Reading", "ListPages.cs")), StringComparison.Ordinal);
        // the page answering every one, some not saved: "All answered"
        var line = EscapeWithOthers() with { OnePick = [] };
        var screen2 = new SetupScreen("building", [], [line], [], []);
        var draft = new SetupDraft();
        foreach (var id in new[] { "W1", "W2", "W3", "D1" })
            draft.TickMark(Marks.EscapeOpening, id, id, false);
        Assert.StartsWith("All answered", ListPages.CardLine(screen2, draft, line), StringComparison.Ordinal);
        Assert.Contains("ListPages.CardLine(_screen, _draft, l)", Env.SetupUi, StringComparison.Ordinal);
    }

    // review round 2 of the walkthrough fixes: a menu page (Room function), Gordium suggesting a word on two rooms and
    // the architect picking another on one of them
    private static ChecklistLine FunctionMenu()
    {
        static Suggestion S(string id) => new(id, false, Marks.RoomFunction, new MarkValue(true, Text: "residential"), "residential", id, "named");
        return new ChecklistLine("room_function", Marks.RoomFunction, "Room function (occupant loads)", "rooms", 0, 2, ["r1", "r2"], false, false, "", "",
                                 [S("r1"), S("r2")], [])
        {
            Picks = [new PickElement("r1", "R1", "Level 1", null, ["residential", "business"]), new PickElement("r2", "R2", "Level 1", null, ["residential", "business"])],
        };
    }

    [Fact]
    public void An_accept_writes_the_architect_s_answer_never_gordium_s_on_the_same_element()
    {
        var line = FunctionMenu();
        var screen = new SetupScreen("building", [], [line], [], []);
        var draft = new SetupDraft();
        draft.Pick(Marks.RoomFunction, "r1", "R1", "business");
        // every suggestion passed in, the one on r1 included: r1 is written once, with the architect's word
        var writes = ListPages.AcceptWrites(screen, draft, "room_function", line.Suggestions);
        Assert.Equal(["business"], writes.Where(w => w.Element == "r1").Select(w => w.Value.Text));
        Assert.Equal(["residential"], writes.Where(w => w.Element == "r2").Select(w => w.Value.Text));
        Assert.Equal(2, writes.Count);
        // step 3 says what was written: 2 picks, not 3
        Assert.Equal(ListPages.SavedWords(2, 0, "room function"),
                     ListPages.AcceptSaid(screen, draft, "room_function", line.Suggestions, 2, 0, "room function"));
        // the menu page takes only the suggestion on the row not picked, so its label counts what is written
        var taken = ListPages.NotAnswered(screen, draft, "room_function", line.Suggestions);
        Assert.Equal(["r2"], taken.Select(x => x.Element));
        Assert.Contains("ListPages.NotAnswered(_screen, _draft, line.Key, line.Suggestions)", Env.SetupUi, StringComparison.Ordinal);
        Assert.Contains("RoomsMarks.AcceptAll(taken.Count)", Env.SetupUi, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.SetName(accepting, (string)accepting.Content)", Env.SetupUi, StringComparison.Ordinal);
    }

    [Fact]
    public void A_card_with_a_room_to_clear_says_it_never_all_answered()
    {
        var line = FunctionMenu() with { CountWords = "Room function: 0 of 3 rooms set, 1 to clear (a function on a corridor: C1)" };
        var screen = new SetupScreen("building", [], [line], [], []);
        var draft = new SetupDraft();
        draft.Pick(Marks.RoomFunction, "r1", "R1", "business");
        draft.Pick(Marks.RoomFunction, "r2", "R2", "business");
        Assert.Equal(0, ListPages.Counts(screen, draft, "room_function").Need);
        Assert.True(ListPages.Unsaved(screen, draft, "room_function") > 0);
        var said = ListPages.CardLine(screen, draft, line);
        Assert.DoesNotContain("All answered", said, StringComparison.Ordinal);
        // the room to clear said, never the suggestions' count over it (review round 3)
        Assert.Contains("1 to clear", said, StringComparison.Ordinal);
        Assert.DoesNotContain("suggested", said, StringComparison.Ordinal);
    }

    [Fact]
    public void The_accept_s_tooltip_says_it_saves_the_page_s_own_answers_too()
    {
        var line = EscapeWithOthers();
        var screen = new SetupScreen("building", [], [line], [], []);
        var draft = new SetupDraft();
        Assert.Equal("Writes.", ListPages.AcceptTip("Writes.", screen, draft, "escape_opening"));
        draft.TickMark(Marks.EscapeOpening, "D1", "D1", true);
        Assert.Contains("It also saves your 1 answer on this page", ListPages.AcceptTip("Writes.", screen, draft, "escape_opening"), StringComparison.Ordinal);
        Assert.Contains("accepting.ToolTip = ListPages.AcceptTip(plain, _screen, _draft, i.Key);", Env.SetupUi, StringComparison.Ordinal);
    }
}
