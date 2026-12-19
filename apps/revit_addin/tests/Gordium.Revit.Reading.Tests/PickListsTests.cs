using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>GOD-21 (Ben, 2026-12-19): the word-per-element lines (How windows open, Room use, Exits, Room function) as
/// the tick lists, a menu per element. A menu shows the architect's pick, else the word the mark holds, else Gordium's
/// suggestion; Not set is never written; a suggestion is written only by Accept, never by Save; an unsaved pick over a
/// held word stops the check.</summary>
public sealed class PickListsTests
{
    private static Suggestion Use(string id, string word) =>
        new(id, false, Marks.Use, new MarkValue(true, Text: word), word, id, $"named \"{word}\"");

    private static ChecklistLine RoomUse() =>
        new("room_use", Marks.Use, "Room use (escape routes)", "rooms", 1, 3, ["hall", "store"], false, false, "", "", [Use("hall", "Corridor")], [])
        {
            Picks =
            [
                new("hall", "Hall (101)", "Level 1", null, RoomUses.Words),
                new("store", "Store (102)", "Level 1", null, RoomUses.Words),
                new("kitchen", "Kitchen (103)", "Level 1", "Kitchen", RoomUses.Words),
            ],
        };

    private static ChecklistLine Exits() =>
        new("exit", Marks.Exit, "Exits", "doors", 1, 2, ["d2"], false, false, "", "", [], [])
        {
            Picks =
            [
                new("d1", "Door D1", "Level 1", "Exterior door at discharge", ExitKinds.Words),
                new("d2", "Door D2", "Level 1", null, ExitKinds.Words),
            ],
            NoneWord = PickLists.NotAnExit,
        };

    [Fact]
    public void A_suggestion_shows_but_save_writes_nothing_and_not_set_is_never_written()
    {
        var line = RoomUse();
        var draft = new SetupDraft();
        var list = PickLists.Of(line, draft);
        Assert.True(list.Boxes[0] is { Shown: "Corridor", Pending: true, Mine: false });
        Assert.True(list.Boxes[1] is { Shown: null, Pending: false });
        Assert.True(list.Boxes[2] is { Shown: "Kitchen", Pending: false });
        Assert.Equal(2, list.NotAnswered);                                  // the suggestion and the blank
        Assert.Empty(PickLists.Writes(line, draft));
        Assert.Equal("1 set · 1 suggested · 1 not set", PickLists.Summary(list));
        // Not set taken back: still nothing written
        draft.Pick(Marks.Use, "store", "Store (102)", null);
        Assert.Empty(PickLists.Writes(line, draft));
    }

    [Fact]
    public void A_pick_is_written_only_for_the_name_it_was_made_under_and_over_a_held_word_stops_the_check()
    {
        var line = RoomUse();
        var draft = new SetupDraft();
        draft.Pick(Marks.Use, "store", "Store (102)", "Closet");
        var w = Assert.Single(PickLists.Writes(line, draft));
        Assert.Equal(("store", "Closet"), (w.Element, w.Value.Text));
        var screen = new SetupScreen("building", [], [line], [], []);
        Assert.False(PickLists.ChangesHeld(screen, draft));                 // over a blank: read blank, review
        draft.Pick(Marks.Use, "kitchen", "Kitchen (103)", "Workroom");
        Assert.True(PickLists.ChangesHeld(screen, draft));
        Assert.True(SetupGate.Unsaved(screen, draft));
        Assert.Contains(TickBoxes.AllWrites(screen, draft), x => x.Element == "kitchen");
        // renamed since: never written
        var renamed = line with { Picks = [.. line.Picks.Select(e => e.Id == "store" ? e with { Name = "Pantry (102)" } : e)] };
        Assert.DoesNotContain(PickLists.Writes(renamed, draft), x => x.Element == "store");
    }

    [Fact]
    public void Not_an_exit_is_written_blank_only_over_a_held_kind_and_a_blank_exit_is_not_counted_unanswered()
    {
        var line = Exits();
        var draft = new SetupDraft();
        var list = PickLists.Of(line, draft);
        Assert.Equal(0, list.NotAnswered);                                  // a blank Exit means not an exit
        Assert.Contains(PickLists.NotAnExit, list.Boxes[1].Words);
        draft.Pick(Marks.Exit, "d2", "Door D2", PickLists.NotAnExit);
        Assert.Empty(PickLists.Writes(line, draft));                        // blank already: nothing to write
        draft.Pick(Marks.Exit, "d1", "Door D1", PickLists.NotAnExit);
        var w = Assert.Single(PickLists.Writes(line, draft));
        Assert.Equal(("d1", ""), (w.Element, w.Value.Text));
    }
}
