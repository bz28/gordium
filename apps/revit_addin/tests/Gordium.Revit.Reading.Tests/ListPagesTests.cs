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
        Assert.Equal("1 unsaved pick", ListPages.UnsavedWords(1, ListPages.Noun(escape)));
        Assert.Equal("2 unsaved picks", ListPages.UnsavedWords(2, ListPages.Noun(escape)));
        Assert.Equal("1 unsaved answer", ListPages.UnsavedWords(1, ListPages.Noun(null)));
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
        ListPages.Saved(open, words);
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
        Assert.Equal(1 + others.Boxes.Count(ListPages.Needs) + others.FoldedNos.Count, need);
        Assert.Equal(1 + others.Boxes.Count + others.FoldedNos.Count, total);
        draft.Pick(Marks.EscapeOpening, "101-1", "Bedroom", "wn01");
        Assert.False(ListPages.Needs(OnePicks.Rows(escape, draft).Single()));   // the architect's own pick
        Assert.Equal("1 of 6 not answered yet", ListPages.Progress(1, 6));
        Assert.Equal("9 of 12 not answered yet", ListPages.Progress(9, 12));
        Assert.Equal("All answered", ListPages.Progress(0, 21));
        // never "needs you": the card says that only of a row Gordium can't pick
        Assert.DoesNotContain("need", ListPages.Progress(3, 21), StringComparison.Ordinal);
    }
}
