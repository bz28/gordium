using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The step 3 redesign (Ben, 2026-12-19): each bedroom picks one escape window, each apartment one exit door.
/// A pick writes that one Yes and the room's others No; None of these writes all No; a bedroom whose model marks two
/// Yes shows the first, "+1", and nothing is rewritten unless the architect picks. A blank is never written; a
/// suggestion only by Accept. Pass through is asked of every room, a corridor too (review round 5).</summary>
public sealed class OnePicksTests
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

    [Fact]
    public void Each_bedroom_is_one_row_under_its_apartment_with_its_windows_that_open_the_largest_said()
    {
        var (_, escape, _) = Build();
        Assert.Equal(["101-1", "104-1"], escape.OnePick.Select(g => g.Key));
        Assert.Equal(["Apartment 101", "Apartment 104"], escape.OnePick.Select(g => g.Group));
        Assert.Equal("Bedroom", escape.OnePick[0].Name);                 // the number not said twice under its apartment
        var options = escape.OnePick[0].Options;
        Assert.Equal(["wn01", "wn02"], options.Select(o => o.Id));
        Assert.Equal("WN01 · 3'-0\" × 5'-0\" · largest", OnePicks.Label(options[0]));
        Assert.False(options[1].Largest);
        // the rows' windows are never tick boxes too
        Assert.DoesNotContain(TickBoxes.Of(escape, new SetupDraft()).Boxes, b => b.Id is "wn01" or "wn02" or "wn07" or "wn08");
    }

    [Fact]
    public void A_pick_writes_its_window_yes_and_the_room_s_others_no_and_nothing_without_one()
    {
        var (_, escape, _) = Build();
        var draft = new SetupDraft();
        var rows = OnePicks.Rows(escape, draft);
        Assert.True(rows[0] is { State: PickState.GordiumsPick, Shown: "wn01" });   // Gordium's suggestion, not written
        Assert.Empty(OnePicks.Writes(escape, draft));
        Assert.Empty(TickBoxes.Writes(escape, draft));
        draft.Pick(Marks.EscapeOpening, "101-1", "Bedroom", "wn02");
        Assert.Equal(PickState.YourPick, OnePicks.Rows(escape, draft)[0].State);
        Assert.Equal([("wn01", 0), ("wn02", 1)], TickBoxes.Writes(escape, draft).Select(w => (w.Element, w.Value.Integer)).OrderBy(x => x.Element));
        // made under another name (the room renamed since): nothing written
        var renamed = new SetupDraft();
        renamed.Pick(Marks.EscapeOpening, "101-1", "Bedroom 9", "wn02");
        Assert.Empty(OnePicks.Writes(escape, renamed));
    }

    [Fact]
    public void None_of_these_writes_every_window_of_the_room_no()
    {
        var (_, escape, _) = Build();
        var draft = new SetupDraft();
        draft.Pick(Marks.EscapeOpening, "101-1", "Bedroom", OnePicks.None);
        Assert.Equal([("wn01", 0), ("wn02", 0)], OnePicks.Writes(escape, draft).Select(w => (w.Element, w.Value.Integer)).OrderBy(x => x.Element));
    }

    [Fact]
    public void Two_windows_marked_yes_show_the_first_plus_one_and_are_rewritten_only_by_a_pick()
    {
        var (lines, escape, _) = Build();
        var draft = new SetupDraft();
        var row = OnePicks.Rows(escape, draft)[1];
        Assert.True(row is { State: PickState.InModel, Shown: "wn07", More: 1 });
        Assert.EndsWith("+1", OnePicks.Label(row.Row.Options.Single(o => o.Id == "wn07"), row.More), StringComparison.Ordinal);
        Assert.Empty(OnePicks.Writes(escape, draft));
        Assert.DoesNotContain(OnePicks.Accepts(escape, draft), s => s.Element is "wn07" or "wn08");
        // the first picked: the second becomes No, a change over a saved Yes, so the check waits for Save
        draft.Pick(Marks.EscapeOpening, "104-1", "Bedroom", "wn07");
        Assert.Equal([("wn08", 0)], OnePicks.Writes(escape, draft).Select(w => (w.Element, w.Value.Integer)));
        Assert.True(TickBoxes.ChangesHeld(new SetupScreen("building", [], lines, [], []), draft));
    }

    [Fact]
    public void Accept_writes_gordium_s_pick_yes_and_the_room_s_others_no_never_a_row_the_model_answered()
    {
        var (_, escape, _) = Build();
        var take = OnePicks.Accepts(escape, new SetupDraft());
        Assert.Equal([("wn01", 1), ("wn02", 0)], take.Select(s => (s.Element, s.Value.Integer)).OrderBy(x => x.Element));
        Assert.Equal("2 bedrooms · 1 picked by Gordium, 1 already in your model, 4 other windows and doors not answered", OnePicks.CardLine(escape, new SetupDraft()));
    }

    [Fact]
    public void A_bedroom_with_no_window_that_opens_needs_you_and_is_never_written()
    {
        var (_, escape, _) = Build();
        var line = escape with { OnePick = [new PickGroup("x", "Bedroom", "Apartment 103", ["wnx"], [])], Suggestions = [],
                                 YesNo = [.. escape.YesNo, new YesNoElement("wnx", "WNX", null, null)] };
        var row = Assert.Single(OnePicks.Rows(line, new SetupDraft()));
        Assert.True(row is { State: PickState.NeedsYou, Shown: null });
        Assert.StartsWith("No window in this room opens", row.Reason, StringComparison.Ordinal);
        Assert.Empty(OnePicks.Writes(line, new SetupDraft()));
        Assert.Empty(OnePicks.Accepts(line, new SetupDraft()));
    }

    [Fact]
    public void Each_apartment_picks_one_door_out_and_the_corridor_is_asked_pass_through()
    {
        var (lines, _, exit) = Build();
        Assert.Equal(["Apartment 101", "Apartment 104"], exit.OnePick.Select(g => g.Name));
        Assert.Equal(["d104a", "d104b"], exit.OnePick[1].Members);
        // a corridor left blank is never crossed by a route (routes/floor.py _room, decision 1a), so it is asked, counted
        // and listed blank like any room (review round 5: it was hidden, the line reading done)
        var pass = lines.Single(l => l.Key == "pass_through");
        Assert.Contains(pass.YesNo, e => e.Id == "c1" && e.Value is null);
        Assert.Contains("c1", pass.Unset);
        Assert.Equal(0, pass.NotAsked);
        Assert.Equal(5, pass.Total);
        Assert.DoesNotContain("Not asked of a room used as a corridor", pass.WhyAsked, StringComparison.Ordinal);
    }

    [Fact]
    public void A_corridor_s_blank_pass_through_is_said_to_the_checker()
    {
        var notes = new List<InteriorNote>();
        RouteReader.RoomMarks(new RoomMarks("c1", "Corridor", false, Use: "corridor", Lockable: false), new System.Text.Json.Nodes.JsonObject(), notes);
        Assert.Contains(notes, n => n.Part == "c1" && n.Field == "pass_through");
    }

    [Fact]
    public void A_yes_in_the_model_with_another_blank_needs_you_and_accept_takes_gordium_s_no()
    {
        var (_, escape, _) = Build();
        var half = escape with { YesNo = [.. escape.YesNo.Select(e => e.Id == "wn01" ? e with { Value = true } : e)],
                                 Suggestions = [new("wn02", false, Marks.EscapeOpening, new MarkValue(true, 0), "No", "wn02", "WN01 is marked")] };
        var row = OnePicks.Rows(half, new SetupDraft())[0];
        Assert.True(row is { State: PickState.NeedsYou, Shown: null });       // Choose…: choosing WN01 is then a pick
        Assert.Equal("WN01 is marked Yes; WN02 not answered. Pick the escape window to mark the others No.", row.Reason);
        Assert.Empty(OnePicks.Accepts(half, new SetupDraft()));             // Accept counts and writes Gordium's picks alone
        Assert.Equal("1 bedroom · 1 needs you, 4 other windows and doors not answered", OnePicks.CardLine(half with { OnePick = [half.OnePick[0]] }, new SetupDraft()));
        // choosing the held one again is a pick (it isn't whole in the model): WN02 written No
        Assert.False(OnePicks.Complete(half, half.OnePick[0], "wn01"));
        var draft = new SetupDraft();
        draft.Pick(Marks.EscapeOpening, "101-1", "Bedroom", "wn01");
        Assert.Equal([("wn02", 0)], OnePicks.Writes(half, draft).Select(w => (w.Element, w.Value.Integer)));
    }

    [Fact]
    public void Accept_never_writes_a_no_gordium_does_not_suggest()
    {
        var (_, escape, _) = Build();
        var noNo = escape with { Suggestions = [.. escape.Suggestions.Where(x => x.Value.Integer == 1)] };   // wn02 noted, say
        Assert.Equal(["wn01"], OnePicks.Accepts(noNo, new SetupDraft()).Where(x => x.Element is "wn01" or "wn02").Select(x => x.Element));
    }

    [Fact]
    public void A_pick_no_longer_the_row_s_is_neither_shown_nor_written()
    {
        var (_, escape, _) = Build();
        var draft = new SetupDraft();
        draft.Pick(Marks.EscapeOpening, "101-1", "Bedroom", "gone");
        Assert.NotEqual(PickState.YourPick, OnePicks.Rows(escape, draft)[0].State);
        Assert.Empty(OnePicks.Writes(escape, draft));
    }

    [Fact]
    public void A_door_is_never_called_largest_and_apartments_sort_by_number()
    {
        var (_, escape, exit) = Build();
        Assert.All(exit.OnePick.SelectMany(g => g.Options), o => Assert.False(o.Largest));
        Assert.True(string.CompareOrdinal(OnePicks.SortKey("Apartment 2"), OnePicks.SortKey("Apartment 10")) < 0);
    }

    [Fact]
    public void An_apartment_with_a_door_into_a_corridor_gets_no_row_its_way_out_not_asked_here()
    {
        var (_, _, exit) = Build(new OpeningSides("d101c", "101-2", "c1", "l1", "Level 1", 0));
        Assert.Equal(["Apartment 104"], exit.OnePick.Select(g => g.Name));
    }

    [Fact]
    public void A_level_s_own_number_is_never_an_apartment_and_a_corridor_holding_no_is_still_asked()
    {
        Assert.True(OnePicks.IsLevel("10", "Level 10"));
        Assert.True(OnePicks.IsLevel("B1", "B1 - Basement"));
        Assert.False(OnePicks.IsLevel("101", "Level 1"));
        Assert.False(OnePicks.IsLevel("2B", "Level 2"));
        // the level's number, a level letter before it or inside a word of the level's (review round 5)
        Assert.True(OnePicks.IsLevel("L1", "Level 1"));
        Assert.True(OnePicks.IsLevel("01", "L1"));
        Assert.True(OnePicks.IsLevel("01", "1st Floor"));
        Assert.True(OnePicks.IsLevel("B1", "Basement 1"));
        Assert.False(OnePicks.IsLevel("12", "Level 1"));
        // a decimal elevation or another number in the name never hides the level's own (review round 7)
        Assert.True(OnePicks.IsLevel("01", "Level 1 - EL 412.50"));
        Assert.True(OnePicks.IsLevel("02", "Level 2 (EL. 12.00)"));
        Assert.True(OnePicks.IsLevel("02", "Level 2 - Bldg 3"));
        // read broadly on purpose: a unit whose number may be its level's is grouped by level, its doors tick boxes,
        // never a floor read as one apartment whose one exit pick writes No on the others (review round 7)
        Assert.True(OnePicks.IsLevel("A1", "Building A - Level 1"));
        Assert.True(OnePicks.IsLevel("10", "Level 2 (10'-0\")"));
        // a ground floor numbered 0 (review round 8: "0" trimmed to nothing never matched)
        Assert.True(OnePicks.IsLevel("00", "L0"));
        Assert.True(OnePicks.IsLevel("L0", "Level 0"));
        Assert.True(OnePicks.IsLevel("L0", "Level 0 - Ground"));
        Assert.False(OnePicks.IsLevel("10", "Level 0"));
        var model = new RevitModel
        {
            Document = "corridor", ProjectMarks = new Dictionary<Guid, MarkValue>(),
            Marked = [Room("c1", "Corridor", "C1", false, use: "Corridor") with
                      { Instance = M((Marks.SleepingRoom, new MarkValue(true, 0)), (Marks.Use, new MarkValue(true, Text: "Corridor")), (Marks.PassThrough, new MarkValue(true, 0))) }],
        };
        var pass = SetupChecklist.Build(model, [], "building", routes: true).Single(l => l.Key == "pass_through");
        Assert.Contains(pass.YesNo, e => e.Id == "c1");                     // its No is read: shown so it can be undone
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
        Assert.Equal([TickBoxes.LevelOf(on)], escape.OnePick.Select(g => g.Group));   // the safe side (review round 7)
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
    public void Only_a_house_of_one_unit_picks_one_door_out()
    {
        Assert.Equal(["The house"], HouseExit("one_family_detached").OnePick.Select(g => g.Name));
        // each unit has its own exit door (R318.2): one pick would write No on the other unit's (review round 8)
        Assert.Empty(HouseExit("two_family").OnePick);
        Assert.Empty(HouseExit("one_family_semi_detached").OnePick);
        Assert.Empty(HouseExit("one_family_attached").OnePick);
        Assert.Empty(HouseExit("one_family_detached", adu: true).OnePick);
        Assert.Contains(TickBoxes.Of(HouseExit("two_family"), new SetupDraft()).Boxes, b => b.Id == "sd");   // a tick box
    }

    [Fact]
    public void A_unit_s_exit_door_pick_writes_its_yes_alone_and_its_other_doors_stay_tick_boxes()
    {
        // the apartments are guessed from the rooms' numbers, so a pick never writes No on the row's others (review round 8)
        var (_, _, exit) = Build();
        var row = exit.OnePick.Single(g => g.Name == "Apartment 104");
        var draft = new SetupDraft();
        draft.Pick(Marks.ExitDoor, row.Key, row.Name, "d104b");
        Assert.Equal([("d104b", 1)], OnePicks.Writes(exit, draft).Select(w => (w.Element, w.Value.Integer)));
        Assert.Contains(TickBoxes.Of(exit, draft).Boxes, b => b.Id == "d104a");            // answered one by one
        Assert.DoesNotContain(TickBoxes.Of(exit, draft).Boxes, b => b.Id == "d104b");
        // None of these writes nothing, and is never its pick
        var none = new SetupDraft();
        none.Pick(Marks.ExitDoor, row.Key, row.Name, OnePicks.None);
        Assert.Empty(OnePicks.Writes(exit, none));
        Assert.NotEqual(PickState.YourPick, OnePicks.Rows(exit, none).Single(r => r.Row.Key == row.Key).State);
        // Accept writes Gordium's Yes alone, never a suggested No on the row's others
        var suggested = exit with { Suggestions = [new("d104b", false, Marks.ExitDoor, new MarkValue(true, 1), "Yes", "d104b", "to the outside"),
                                                   new("d104a", false, Marks.ExitDoor, new MarkValue(true, 0), "No", "d104a", "a balcony")] };
        Assert.Equal([("d104b", 1)], OnePicks.Accepts(suggested, new SetupDraft()).Select(x => (x.Element, x.Value.Integer)));
        // a Yes the model holds is shown whatever its other doors hold (they are tick boxes)
        var held = exit with { YesNo = [.. exit.YesNo.Select(e => e.Id == "d104a" ? e with { Value = true } : e)] };
        Assert.Equal(PickState.InModel, OnePicks.Rows(held, new SetupDraft()).Single(r => r.Row.Key == row.Key).State);
        Assert.True(OnePicks.Complete(held, row, "d104a"));
        // both marked Yes: choosing the other is a pick (it writes nothing), so the shown one turns a tick box the architect
        // can untick (review round 9: it stayed hidden and Yes)
        var both = exit with { YesNo = [.. exit.YesNo.Select(e => e.Id is "d104a" or "d104b" ? e with { Value = true } : e)] };
        Assert.True(OnePicks.Complete(both, row, "d104a"));
        Assert.False(OnePicks.Complete(both, row, "d104b"));
        var other = new SetupDraft();
        other.Pick(Marks.ExitDoor, row.Key, row.Name, "d104b");
        Assert.Contains(TickBoxes.Of(both, other).Boxes, b => b.Id == "d104a");
        Assert.Empty(OnePicks.Writes(both, other));
    }

    [Fact]
    public void Your_pick_can_be_taken_back_with_choose()
    {
        var env = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "RoomsStep.cs"));
        Assert.Contains("if (r.Shown is null || r.State == PickState.YourPick)", env, StringComparison.Ordinal);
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
        Assert.Equal(unit, OnePicks.UnitOf(number));
}
