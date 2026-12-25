using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>GOD-221 (the live check of #681, 2026-12-24): a bedroom whose facade wall was turned off Room Bounding read
/// "not enclosed" and vanished from Setup's step 3 with no card. Step 3 now lists the rooms the model has that Gordium can't
/// read, each with its level, what to do and what it leaves, and is never done while any is left.</summary>
public class RoomsNotReadTests
{
    private static RevitModel Model(params MarkedElement[] marked) => new() { Document = "house.rvt", Marked = marked };

    private static MarkedElement Room(string id, string? name, RoomPlacement? placement, string? level = "Level 2", bool? sleeping = null) => new()
    {
        UniqueId = id, BuiltInCategory = Marks.Rooms, Name = name, Placement = placement, LevelName = level,
        Instance = sleeping is { } s ? new Dictionary<Guid, MarkValue> { [Marks.SleepingRoom.Guid] = new(true, Integer: s ? 1 : 0) }
                                     : new Dictionary<Guid, MarkValue>(),
    };

    [Fact]
    public void Each_room_gordium_cant_read_is_listed_with_its_level_what_to_do_and_what_it_leaves()
    {
        var model = Model(Room("placed", "Living", RoomPlacement.Placed),
                          Room("open", "Bedroom 2", RoomPlacement.NotEnclosed),
                          Room("twice", "Study", RoomPlacement.Redundant, level: null),
                          Room("unknown", "Hall", null),
                          Room("schedule", "Bedroom 3", RoomPlacement.Unplaced, level: "  "),
                          Room("store", "Storage", RoomPlacement.Unplaced),
                          Room("marked", "Den", RoomPlacement.Unplaced, sleeping: true));
        var rooms = RoomsNotRead.Of(model);
        // exactly the rooms the checker is sent with no floor: those on the plan not read there, then those not placed
        // that are or may be sleeping rooms (named so, or marked)
        Assert.Equal(["open", "twice", "unknown", "schedule", "marked"], rooms.Select(r => r.Id));
        Assert.Equal(MarkReading.RoomBlockers(model).Select(e => e.UniqueId).Concat(MarkReading.UnplacedMaybeSleeping(model).Select(e => e.UniqueId)),
                     rooms.Select(r => r.Id));
        Assert.Equal(1, RoomsNotRead.OthersUnplaced(model));                     // "Storage": only in a schedule
        var open = rooms[0];
        Assert.Equal(("Bedroom 2", "Level 2"), (open.Name, open.Level));
        Assert.Equal("Not enclosed: check its walls are Room Bounding, or close the gap with a room separation line.", open.Line);
        Assert.Equal("Until then, its own rules and its story's escape routes need review.", open.Leaves);
        Assert.True(open.Selectable);
        Assert.Null(rooms[1].Level);
        Assert.Equal("In the same area as another room: delete one.", rooms[1].Line);
        Assert.Equal("Its placement couldn't be read: check it is placed in an enclosed area, or delete it.", rooms[2].Line);
        Assert.Null(rooms[3].Level);                                              // a blank level is none
        // the same three fixes as step 1's banner: marking it No settles it too (review round 1)
        Assert.Equal("Not placed (only in a schedule): place it in its area, mark it Sleeping room No, or delete it.", rooms[3].Line);
        Assert.Equal("Until then, its sleeping-room rules need review.", rooms[3].Leaves);
        Assert.False(rooms[3].Selectable);

        Assert.Equal("5 rooms to review · 1 not enclosed · 1 in the same area as another · 2 not placed · 1 placement not read",
                     RoomsNotRead.CardLine(rooms));
        Assert.Equal("1 room to review · 1 not enclosed", RoomsNotRead.CardLine([open]));
        Assert.Equal("Selected 3 rooms. 2 aren't placed, so Revit can't show them.", RoomsNotRead.SelectedLine(3, 2));
        Assert.Equal("Selected 1 room.", RoomsNotRead.SelectedLine(1, 0));
        // Show in model (GOD-236): a room Gordium can't read may have no outline, so the line says where to see it: its
        // tag, where it has one in the plan zoomed to, else Properties; never "check by hand"
        Assert.Equal("Selected 1 room and zoomed to it on Level 2. Revit may draw no outline for it, so its tag shows where it is.",
                     RoomsNotRead.ShownLine(new RoomsShown(1, 1, 1, "Level 2", true, true, false, true), 0));
        Assert.Equal("Selected 1 room and zoomed to it on Level 2. Revit may draw no outline for it, so see it in Properties.",
                     RoomsNotRead.ShownLine(new RoomsShown(1, 1, 0, "Level 2", true, true, false, true), 0));
        Assert.Equal("Selected 3 rooms and zoomed to the 2 on Level 1; the other is on another level. Revit may draw no outline for them, so 1 has a tag showing where it is; see the rest in Properties, under Rooms. 1 isn't placed, so Revit can't show it.",
                     RoomsNotRead.ShownLine(new RoomsShown(3, 2, 1, "Level 1", true, true, false, true), 1));
        // one of several on the level zoomed to: "the one", never "the 1" (skeptic)
        Assert.Equal("Selected 3 rooms and zoomed to the one on Level 1; the other 2 are on other levels. Revit may draw no outline for it, so its tag shows where it is.",
                     RoomsNotRead.ShownLine(new RoomsShown(3, 1, 1, "Level 1", true, true, false, true), 0));
        Assert.Equal("Selected 2 rooms and zoomed to them on their plan. Revit may draw no outline for them, so their tags show where they are.",
                     RoomsNotRead.ShownLine(new RoomsShown(2, 2, 2, null, true, true, false, true), 0));
        // a plan opened that Revit wouldn't zoom: never "no plan could be opened" (skeptic)
        Assert.Equal("Selected 2 rooms and opened the plan on Level 1, but Revit couldn't zoom to them. See them in Properties.",
                     RoomsNotRead.ShownLine(new RoomsShown(2, 2, 0, "Level 1", true, false, false, true), 0));
        // the tags selected said too, and the rooms on other levels (cold review of #719)
        Assert.Equal("Selected 3 rooms and opened the plan on Level 1, but Revit couldn't zoom to the 2 on Level 1. Their tags are selected with them. 1 room is on another level. See it in Properties, under Rooms.",
                     RoomsNotRead.ShownLine(new RoomsShown(3, 2, 2, "Level 1", true, false, false, true), 0));
        // some tagged, not zoomed: never "their tags" for all, the rest under Rooms in Properties (cold review 2 of #719)
        Assert.Equal("Selected 3 rooms and opened the plan on Level 1, but Revit couldn't zoom to them. 2 have their tags selected with them. See the rest in Properties, under Rooms.",
                     RoomsNotRead.ShownLine(new RoomsShown(3, 3, 2, "Level 1", true, false, false, true), 0));
        // some tagged and some on other levels: counted, never "the other" (one of the plan's), one place for the rest
        // (wording skeptic on the rewrite of #719)
        Assert.Equal("Selected 3 rooms and opened the plan on Level 1, but Revit couldn't zoom to the 2 on Level 1. 1 has its tag selected with it. 1 room is on another level. See the 1 without a tag and the 1 on another level in Properties, under Rooms.",
                     RoomsNotRead.ShownLine(new RoomsShown(3, 2, 1, "Level 1", true, false, false, true), 0));
        // a plan that draws none of them (another phase): never "its tag shows where it is"
        Assert.Equal("Selected 1 room and zoomed to where it is placed on Level 2, but the plan opened doesn't draw it (its phase may differ). See it in Properties.",
                     RoomsNotRead.ShownLine(new RoomsShown(1, 1, 0, "Level 2", true, true, false, false), 0));
        // several: "where they are", "their phase", the other levels after the plan's (cold review 4 of #719)
        Assert.Equal("Selected 2 rooms and zoomed to where they are placed on Level 1, but the plan opened doesn't draw them (their phase may differ). See them in Properties.",
                     RoomsNotRead.ShownLine(new RoomsShown(2, 2, 0, "Level 1", true, true, false, false), 0));
        Assert.Equal("Selected 3 rooms and zoomed to where the 2 on Level 1 are placed, but the plan opened doesn't draw them (their phase may differ). 1 room is on another level. See them all in Properties.",
                     RoomsNotRead.ShownLine(new RoomsShown(3, 2, 0, "Level 1", true, true, false, false), 0));
        // all the selected are in Properties, those on other levels too; a level with no name: "the plan of its level"
        // (wording skeptic of #719)
        Assert.Equal("Selected 2 rooms and zoomed to where the one on Level 1 is placed, but the plan opened doesn't draw it (its phase may differ). 1 room is on another level. See them all in Properties.",
                     RoomsNotRead.ShownLine(new RoomsShown(2, 1, 0, "Level 1", true, true, false, false), 0));
        Assert.Equal("Selected 1 room and zoomed to where it is placed, but the plan opened doesn't draw it (its phase may differ). See it in Properties.",
                     RoomsNotRead.ShownLine(new RoomsShown(1, 1, 0, null, true, true, false, false), 0));
        Assert.Equal("Selected 2 rooms and opened the plan of their level, but Revit couldn't zoom to them. See them in Properties.",
                     RoomsNotRead.ShownLine(new RoomsShown(2, 2, 0, null, true, false, false, true), 0));
        // some on other levels, no level name: the level the ones on the plan are on, those zoomed to named, all in
        // Properties (wording skeptic 2 of #719)
        Assert.Equal("Selected 2 rooms and opened a plan of the level where one of them is, but Revit couldn't zoom to that one. 1 room is on another level. See them all in Properties.",
                     RoomsNotRead.ShownLine(new RoomsShown(2, 1, 0, null, true, false, false, true), 0));
        Assert.Equal("Selected 3 rooms and opened a plan of the level where 2 of them are, but Revit couldn't zoom to those 2. 1 room is on another level. See them all in Properties.",
                     RoomsNotRead.ShownLine(new RoomsShown(3, 2, 0, null, true, false, false, true), 0));
        Assert.Equal("Selected 3 rooms and zoomed to where 2 of them are placed, but the plan opened doesn't draw them (their phase may differ). 1 room is on another level. See them all in Properties.",
                     RoomsNotRead.ShownLine(new RoomsShown(3, 2, 0, null, true, true, false, false), 0));
        Assert.Equal("Selected 5 rooms and zoomed to where the 3 on Level 1 are placed, but the plan opened doesn't draw them (their phase may differ). 2 rooms are on other levels. See them all in Properties.",
                     RoomsNotRead.ShownLine(new RoomsShown(5, 3, 0, "Level 1", true, true, false, false), 0));
        Assert.Equal("Selected 2 rooms; no plan of their level could be opened. See them in Properties.",
                     RoomsNotRead.ShownLine(new RoomsShown(2, 2, 0, "Level 1", false, false, false, true), 0));
        Assert.Equal(RoomsMarks.NoneFound + " 1 isn't placed, so Revit can't show it.", RoomsNotRead.ShownLine(new RoomsShown(0, 0, 0, null, false, false, false, true), 1));
        Assert.Equal("Properties was opened. Where Properties shares this form's dock, it is the tab beside it.", RoomsNotRead.ShownTip(true));
        // a room named a bedroom but marked No is among them: never "nothing says anyone sleeps there" (review round 1)
        Assert.Equal("1 other room is only in a schedule (not placed, and not a sleeping room by its mark, name, Occupancy or Department): it isn't read.", RoomsNotRead.OthersLine(1));
        Assert.Null(RoomsNotRead.OthersLine(0));
        Assert.Equal("2 rooms aren't listed here: Gordium can't read them (see Rooms Gordium can't read).", RoomsNotRead.SleepingNote(2));
        Assert.Equal("1 room isn't listed here: Gordium can't read it (see Rooms Gordium can't read).", RoomsNotRead.SleepingNote(1));
        Assert.Null(RoomsNotRead.SleepingNote(0));
    }

    /// <summary>On the Setup screen: the list is there, step 3 is never done while any is left (only fixing it in Revit
    /// settles it), and the page opened on it stays open while it is.</summary>
    [Fact]
    public void Step_three_is_never_done_while_a_room_gordium_cant_read_is_left()
    {
        var bedroom = Room("bed", "Bedroom 1", RoomPlacement.Placed, sleeping: true);
        var open = Room("open", "Bedroom 2", RoomPlacement.NotEnclosed);
        var fixedModel = Model(bedroom, open with { Placement = RoomPlacement.Placed, Instance = bedroom.Instance });
        var broken = Model(bedroom, open with { Instance = bedroom.Instance });
        var ok = SetupScreen.Build(fixedModel, [], null, null);
        var screen = SetupScreen.Build(broken, [], null, null);
        Assert.Empty(ok.RoomsNotRead);
        Assert.Equal(["open"], screen.RoomsNotRead.Select(r => r.Id));
        Assert.True(SetupSummary.RoomsDone(ok, null));
        Assert.False(SetupSummary.RoomsDone(screen, null));
        // the summary's line names them, never "every list set" beside them (review round 1)
        Assert.StartsWith("Needs you: " + RoomsNotRead.Name, SetupSummary.RoomsLine(screen).Split(" · ")[1], StringComparison.Ordinal);
        Assert.DoesNotContain("every list set", SetupSummary.RoomsLine(screen), StringComparison.Ordinal);
        Assert.DoesNotContain(RoomsNotRead.Name, SetupSummary.RoomsLine(ok), StringComparison.Ordinal);
        // every room one Gordium can't read: never "No rooms drawn yet"
        var none = SetupScreen.Build(Model(open), [], null, null);
        Assert.StartsWith("No room Gordium can read yet · Needs you: " + RoomsNotRead.Name, SetupSummary.RoomsLine(none), StringComparison.Ordinal);
        // and its Sleeping rooms page never reads "All answered" with Back as Done: nothing there can be answered (round 2)
        var (need, _) = ListPages.Counts(none, null, RoomsMarks.SleepingKey);
        Assert.True(need > 0);
        Assert.False(ListPages.BackIsDone(true, need));
        // the step 1 banner says what to do in the same words
        Assert.Contains(screen.FixFirst, l => l.Contains("isn't enclosed: check its walls are Room Bounding", StringComparison.Ordinal));
        Assert.Contains(SetupScreen.Build(Model(Room("u", "Hall", null)), [], null, null).FixFirst,
                        l => l.Contains("can't be read where it is placed: check it is placed in an enclosed area, or delete it.", StringComparison.Ordinal));
        // its page: kept open while the rooms are there, every one to review (nothing answered here)
        var shown = new HashSet<string>();
        ListPages.Show(shown, RoomsNotRead.Key);
        Assert.Equal(RoomsNotRead.Key, ListPages.Keep(shown, screen));
        Assert.Equal((1, 1), ListPages.Counts(screen, null, RoomsNotRead.Key));
        Assert.Null(ListPages.Keep(shown, ok));                                   // fixed: the page closes to step 3's cards
    }
}
