using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Linear GOD-21 idea 2 (Ben, 2026-12-19): step 3's per-room Yes / No lines as tick boxes (TickBoxes). A tick is
/// Yes; an unticked box with "No" beside it is No; an unticked box alone is not answered, never written and never read as
/// No (its rules need review, never a pass). "The unticked ones are No" covers exactly the not-answered boxes shown,
/// never a folded level's; a saved No is never shown blank or Yes; a suggestion is taken only as today's rules take it.</summary>
public sealed class TickBoxesTests
{
    private static MarkedElement Room(string id, string name, string? level, bool? locked = null, bool? sleeping = null)
    {
        var marks = new Dictionary<Guid, MarkValue>();
        if (locked is { } l)
            marks[Marks.CanBeLocked.Guid] = new(true, l ? 1 : 0);
        if (sleeping is { } s)
            marks[Marks.SleepingRoom.Guid] = new(true, s ? 1 : 0);
        return new()
        {
            UniqueId = id, BuiltInCategory = Marks.Rooms, Name = name, Number = id, Placement = RoomPlacement.Placed, LevelName = level,
            Instance = marks,
        };
    }

    private static RevitModel Model(params MarkedElement[] rooms) => new()
    {
        Document = "apartment.rvt", Marked = rooms, Beds = [], ProjectMarks = new Dictionary<Guid, MarkValue>(),
    };

    // Level 1: a saved Yes, a saved No, two blanks; Level 2: two blanks
    private static readonly RevitModel Apartment = Model(
        Room("bath", "Bath", "Level 1", locked: true), Room("living", "Living", "Level 1", locked: false),
        Room("corridor", "Corridor", "Level 1"), Room("stair", "Stair A", "Level 1"),
        Room("bed2", "Bedroom 2", "Level 2"), Room("lobby", "Lobby", "Level 2"));

    private static ChecklistLine Locked(RevitModel model) =>
        SetupChecklist.Build(model, [], "building", routes: true).Single(l => l.Key == "can_be_locked");

    private static SetupScreen Screen(RevitModel model, SetupDraft? draft) =>
        new("building", [], SetupChecklist.Build(model, [], "building", routes: true), [], []) { Rooms = SleepingRooms.Rows(model, draft) };

    private static Dictionary<string, TickAnswer> Answers(TickList list) => list.Boxes.ToDictionary(b => b.Id, b => b.Answer);

    [Fact]
    public void A_blank_stays_not_answered_and_a_saved_no_is_never_shown_blank_or_yes()
    {
        var list = TickBoxes.Of(Locked(Apartment), new SetupDraft());
        var a = Answers(list);
        Assert.Equal(TickAnswer.Yes, a["bath"]);
        Assert.Equal(TickAnswer.No, a["living"]);                    // the model's No: "No" beside it, never blank
        Assert.Equal(TickAnswer.Blank, a["corridor"]);
        Assert.Equal(TickAnswer.Blank, a["bed2"]);
        Assert.Equal(4, list.NotAnswered);
        Assert.Contains("needs review", list.Boxes.Single(b => b.Id == "corridor").Why, StringComparison.Ordinal);
    }

    [Fact]
    public void A_blank_is_never_written_and_stays_blank_through_save_and_redraw()
    {
        var draft = new SetupDraft();
        var screen = Screen(Apartment, draft);
        // drawn, nothing touched: Save writes nothing for the line, and the redraw from the same model is the same
        Assert.Empty(TickBoxes.Writes(Locked(Apartment), draft));
        Assert.DoesNotContain(TickBoxes.AllWrites(screen, draft), w => w.Mark == Marks.CanBeLocked);
        var (writes, _) = SetupFacts.SaveWrites(Apartment, draft, screen);
        Assert.DoesNotContain(writes, w => w.Mark == Marks.CanBeLocked);
        draft.ForgetRooms();                                          // as a committed Save does
        Assert.Equal(TickAnswer.Blank, Answers(TickBoxes.Of(Locked(Apartment), draft))["corridor"]);
    }

    [Fact]
    public void A_tick_is_yes_an_untick_is_no_and_only_a_change_is_written()
    {
        var draft = new SetupDraft();
        draft.TickMark(Marks.CanBeLocked, "corridor", "Corridor (corridor)", true);
        draft.TickMark(Marks.CanBeLocked, "stair", "Stair A (stair)", false);
        draft.TickMark(Marks.CanBeLocked, "bath", "Bath (bath)", true);     // what it holds: nothing to write
        var line = Locked(Apartment);
        Assert.Equal("Corridor (corridor)", line.YesNo.Single(e => e.Id == "corridor").Name);
        var a = Answers(TickBoxes.Of(line, draft));
        Assert.Equal((TickAnswer.Yes, TickAnswer.No), (a["corridor"], a["stair"]));
        var writes = TickBoxes.Writes(line, draft).ToDictionary(w => w.Element, w => w.Value.Integer);
        Assert.Equal(new Dictionary<string, int?> { ["corridor"] = 1, ["stair"] = 0 }, writes);
        // a room renamed since it was ticked: never written under the old name, shown as the model holds it
        var renamed = Model(Room("corridor", "Hall", "Level 1"));
        Assert.Empty(TickBoxes.Writes(Locked(renamed), draft));
        Assert.Equal(TickAnswer.Blank, Answers(TickBoxes.Of(Locked(renamed), draft))["corridor"]);
    }

    [Fact]
    public void The_unticked_ones_are_no_covers_only_the_not_answered_boxes_shown()
    {
        var line = Locked(Apartment);
        var list = TickBoxes.Of(line, new SetupDraft());
        var open = new HashSet<string> { TickBoxes.FoldKey("can_be_locked", "Level 2") };       // Level 2 folded
        var covers = TickBoxes.Covers(list, open).Select(b => b.Id).ToList();
        Assert.Equal(["corridor", "stair"], covers);                  // never the saved Yes or No, never a folded level's
        var draft = new SetupDraft();
        draft.StateMarksNo(Marks.CanBeLocked, list.Boxes.Where(b => covers.Contains(b.Id)).Select(b => (b.Id, b.Name)));
        var after = TickBoxes.Of(line, draft);
        var a = Answers(after);
        Assert.Equal((TickAnswer.No, TickAnswer.No), (a["corridor"], a["stair"]));
        Assert.Equal((TickAnswer.Blank, TickAnswer.Blank), (a["bed2"], a["lobby"]));            // folded: untouched
        Assert.Equal((TickAnswer.Yes, TickAnswer.No), (a["bath"], a["living"]));                // saved: untouched
        Assert.Equal(["corridor", "stair"], TickBoxes.Writes(line, draft).Select(w => w.Element).OrderBy(x => x, StringComparer.Ordinal));
        Assert.All(TickBoxes.Writes(line, draft), w => Assert.Equal(0, w.Value.Integer));
        // taken back: blank again, nothing written
        draft.TakeBackMarksNo(Marks.CanBeLocked);
        Assert.Equal(TickAnswer.Blank, Answers(TickBoxes.Of(line, draft))["corridor"]);
        Assert.Empty(TickBoxes.Writes(line, draft));
    }

    [Fact]
    public void A_hand_tick_wins_over_the_statement_and_a_room_drawn_since_stays_blank()
    {
        var line = Locked(Apartment);
        var draft = new SetupDraft();
        draft.StateMarksNo(Marks.CanBeLocked, [("corridor", "Corridor (corridor)")]);
        draft.TickMark(Marks.CanBeLocked, "corridor", "Corridor (corridor)", true);
        Assert.Equal(TickAnswer.Yes, Answers(TickBoxes.Of(line, draft))["corridor"]);
        // a room drawn after the statement was made: not covered
        var more = Model([.. Apartment.Marked, Room("new", "Storage", "Level 1")]);
        Assert.Equal(TickAnswer.Blank, Answers(TickBoxes.Of(Locked(more), draft))["new"]);
    }

    [Fact]
    public void Sleeping_rooms_read_their_own_rules_a_suggestion_is_ticked_and_taken_only_on_save()
    {
        var house = Model(Room("bed1", "Bedroom 1", "Level 1"), Room("living", "Living", "Level 1"),
                          Room("office", "Office", "Level 1", sleeping: false), Room("closet", "Bedroom 1 closet", "Level 1"));
        var draft = new SetupDraft();
        var rows = SleepingRooms.Rows(house, draft);
        // not seen yet: a suggestion is written by nothing, and shows as not answered (as SleepingRooms.LeftBlank says)
        Assert.Empty(SleepingRooms.Writes(rows, draft));
        draft.SeeRooms(rows);                                         // the step drawn
        var list = TickBoxes.Sleeping(rows, draft);
        var bed1 = list.Boxes.Single(b => b.Id == "bed1");
        Assert.Equal((TickAnswer.Yes, true), (bed1.Answer, bed1.Suggested));
        var a = Answers(list);
        Assert.Equal(TickAnswer.No, a["office"]);                     // marked not one: a saved No
        Assert.Equal((TickAnswer.Blank, TickAnswer.Blank), (a["living"], a["closet"]));
        // "The unticked ones are No" never covers a room whose name says sleeping (it needs its own untick)
        Assert.Equal(["living"], TickBoxes.Covers(list, new HashSet<string>()).Select(b => b.Id));
        // the writes are SleepingRooms' own, unchanged: the suggestion Yes on Save
        Assert.Equal(SleepingRooms.Writes(rows, draft), TickBoxes.AllWrites(new SetupScreen("house", [], [], [], []) { Rooms = rows }, draft));
    }

    [Fact]
    public void The_words_count_what_is_not_answered_and_name_each_box_with_its_answer()
    {
        Assert.Equal("3 not answered yet. Unticked rooms without “No” count as not answered, so their rules need review.", TickBoxes.NotAnsweredLine(3));
        var list = TickBoxes.Of(Locked(Apartment), new SetupDraft());
        Assert.Equal("Corridor (corridor): can be locked, not answered", TickBoxes.BoxName(list, list.Boxes.Single(b => b.Id == "corridor")));
        Assert.Equal("Living (living): can be locked, No", TickBoxes.BoxName(list, list.Boxes.Single(b => b.Id == "living")));
        Assert.Equal("Level 2 · 2 rooms, 2 not answered", TickBoxes.FoldedLevel("Level 2", list.Boxes.Where(b => b.Level == "Level 2").ToList()));
        Assert.Equal(TickBoxes.FoldKey("a", "Level 1"), TickBoxes.FoldKey("a", "Level 1"));
        Assert.NotEqual(TickBoxes.FoldKey("a", "Level 1"), TickBoxes.FoldKey("b", "Level 1"));    // each list folds its own
    }
}
