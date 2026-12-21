using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>What the architect already writes in Revit (RevitNotes.cs; the labelling decision, 2026-12-05) is read only
/// as suggestions: a whole word as written, never one misspelt, run into others, beside a negation, blank or missing,
/// and never as a suggested No. The spellings are architects' usual ones (window schedules' "EGRESS", "Egress window",
/// "EERO"; room Occupancy and Department as Revit's room schedules carry them).</summary>
public sealed class RevitNotesTests
{
    private static MarkValue YesNo(bool? v) => v is { } b ? new(true, b ? 1 : 0) : new(false, 0);

    private static MarkedElement Window(string id, string? comments = null, string? typeComments = null, string type = "36 x 60",
                                        string family = "Casement", double w = 3, double h = 5, bool? escape = null) => new()
    {
        UniqueId = id, BuiltInCategory = Marks.Windows, Name = type, Family = family, Number = id, TypeUniqueId = "t-" + id,
        TypeWidth = w, TypeHeight = h, Comments = comments, TypeComments = typeComments,
        Instance = new Dictionary<Guid, MarkValue> { [Marks.EscapeOpening.Guid] = YesNo(escape) },
        Type = new Dictionary<Guid, MarkValue> { [Marks.Operation.Guid] = new(true, Text: "Casement") },
    };

    private static MarkedElement Door(string id, string? comments = null, string type = "36\" x 80\"") => new()
    {
        UniqueId = id, BuiltInCategory = Marks.Doors, Name = type, Family = "Single-Flush", Number = id, TypeUniqueId = "t-door",
        Comments = comments,
        Instance = new Dictionary<Guid, MarkValue> { [Marks.EscapeOpening.Guid] = YesNo(null), [Marks.ExitDoor.Guid] = YesNo(null) },
    };

    private static MarkedElement Room(string id, string name, bool? sleeping = null, string? occupancy = null, string? department = null) => new()
    {
        UniqueId = id, BuiltInCategory = Marks.Rooms, Name = name, Number = id, Placement = RoomPlacement.Placed,
        Occupancy = occupancy, Department = department,
        Instance = new Dictionary<Guid, MarkValue> { [Marks.SleepingRoom.Guid] = YesNo(sleeping) },
    };

    [Theory]
    [InlineData("EGRESS", null, "36 x 60", "Casement")]
    [InlineData("Egress window", null, "36 x 60", "Casement")]
    [InlineData("egress", null, "36 x 60", "Casement")]
    [InlineData("EERO", null, "36 x 60", "Casement")]
    [InlineData("E.E.R.O.", null, "36 x 60", "Casement")]
    [InlineData("Emergency escape", null, "36 x 60", "Casement")]
    [InlineData(null, "EGRESS", "36 x 60", "Casement")]
    [InlineData(null, null, "CW 3040 EGRESS", "Casement")]
    [InlineData(null, null, "36 x 60", "Egress-Casement")]
    [InlineData("EGRESS WINDOW W-7", null, "36 x 60", "Casement")]                 // the allowlist's affirmative forms
    [InlineData("Egress opening 2", null, "36 x 60", "Casement")]
    [InlineData(null, null, "Casement Egress 24x48", "Casement")]
    public void A_window_noted_as_an_escape_opening_is_read(string? comments, string? typeComments, string type, string family) =>
        Assert.NotNull(RevitNotes.EscapeOpening(Window("w", comments, typeComments, type, family)));

    /// <summary>Missing, blank, misspelt, run into other letters, or beside a negation: nothing is read.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("EGRES")]
    [InlineData("EGERSS")]
    [InlineData("EGRESSWIN")]
    [InlineData("NONEGRESS")]
    [InlineData("NOT EGRESS")]
    [InlineData("Non-egress")]
    [InlineData("No egress")]
    [InlineData("EGRESS N/A")]
    [InlineData("egress: NA")]
    [InlineData("w/o egress")]
    [InlineData("Egress removed")]
    [InlineData("ERO")]
    [InlineData("Isn't the egress window")]                         // contractions, however typed (review round 1)
    [InlineData("Doesnt meet egress")]
    [InlineData("can’t be used for egress")]
    [InlineData("Cannot serve as EERO")]
    [InlineData("Egress: none")]
    [InlineData("Fails egress")]
    [InlineData("EGRESS - TBD")]
    [InlineData("Noncompliant egress")]                              // doubt or too little (fresh review, 2026-12-06)
    [InlineData("EGRESS NONCONFORMING")]
    [InlineData("EGRESS?")]
    [InlineData("Verify egress")]
    [InlineData("Egress - existing too small")]
    [InlineData("Egress - sill too high")]
    [InlineData("EGRESS (too narrow)")]
    [InlineData("Egress, below minimum")]
    // forms no list of doubt words ever named: read as nothing, since only a whole affirmative note is read (the
    // allowlist, 2026-12-06)
    [InlineData("egress hopefully")]
    [InlineData("Egress (existing)")]
    [InlineData("Egress window - see detail 4/A5.1")]
    [InlineData("Egress per owner")]
    [InlineData("Egress? yes")]
    public void A_note_that_isnt_plainly_one_is_never_read(string? comments) =>
        Assert.Null(RevitNotes.EscapeOpening(Window("w", comments)));

    [Fact]
    public void Egress_on_a_door_is_its_exit_and_eero_on_a_door_its_escape_opening()
    {
        Assert.NotNull(RevitNotes.ExitDoor(Door("d", "EGRESS")));
        Assert.Null(RevitNotes.EscapeOpening(Door("d", "EGRESS")));
        Assert.NotNull(RevitNotes.EscapeOpening(Door("d", "EERO")));
        Assert.Null(RevitNotes.ExitDoor(Door("d", "EERO")));
        Assert.Null(RevitNotes.ExitDoor(Door("d", "Egress / escape door")));        // both: which it is isn't plain
        Assert.Null(RevitNotes.ExitDoor(Door("d", "NOT EGRESS")));
        Assert.Null(RevitNotes.ExitDoor(Window("w", "EGRESS")));
        Assert.Equal("its Comments say \"EGRESS\"", RevitNotes.ExitDoor(Door("d", " EGRESS "))!.Basis);
    }

    [Theory]
    [InlineData("Room 101", "Bedroom", null, true)]
    [InlineData("Room 101", null, "Sleeping", true)]
    [InlineData("201", "BR", null, true)]
    [InlineData("Room 101", "Bedrom", null, false)]                 // misspelt
    [InlineData("Room 101", "Not a bedroom", null, false)]          // a negation
    [InlineData("Room 101", "R-2", null, false)]                    // a group, not a room
    [InlineData("Room 101", "  ", null, false)]
    [InlineData("Bedroom 2 closet", "Bedroom", null, false)]        // the name says part of a bedroom: never overruled
    [InlineData("Kitchen", "Bedroom", null, false)]                 // the name says another room (a unit's Occupancy)
    [InlineData("Bath", "Bedroom", null, false)]
    [InlineData("Corridor", null, "Sleeping", false)]
    // the fresh review of the final commit (2026-12-06): a room named for itself is never overruled by a field, and a
    // field is read only as its whole (a unit type or a zone never)
    [InlineData("Dining", "Bedroom", null, false)]
    [InlineData("Garage", "Bedroom", null, false)]
    [InlineData("Laundry", "Bedroom", null, false)]
    [InlineData("Office", null, "Bedroom", false)]
    [InlineData("Family Room", "Bedroom", null, false)]
    [InlineData("Room 101", null, "2BR Unit A", false)]
    [InlineData("Room 101", "Bedroom wing", null, false)]
    [InlineData("Room 101", "Bedroom 2", null, true)]
    [InlineData("Rm 2B", "Sleeping room", null, true)]
    [InlineData("", "Nursery", null, true)]
    [InlineData("K", "Bedroom", null, false)]                       // a plan abbreviation is a room's own name
    [InlineData("2nd", "Bedroom", null, false)]
    [InlineData("B2", "Bedroom", null, true)]
    public void A_rooms_occupancy_or_department_says_sleeping_only_where_its_name_says_nothing(string name, string? occupancy, string? department, bool read) =>
        Assert.Equal(read, RevitNotes.Sleeping(Room("r", name, occupancy: occupancy, department: department)) is not null);

    // ---- the Setup checklist's suggestions --------------------------------------------------------------------------

    private static OpeningSides Side(string id, string? from, string? to, string level = "L1", double elevation = 0) =>
        new(id, from, to, level, level, elevation);

    private static IReadOnlyList<ChecklistLine> Lines(MarkedElement[] marked, OpeningSides[] sides, bool routes = false) =>
        SetupChecklist.Build(new RevitModel { Document = "house.rvt", Marked = marked, ProjectMarks = new Dictionary<Guid, MarkValue>() },
                             sides, "house", routes, checkedCode: CodeBookRows.Residential);   // a house the check put under the RCNYS

    private static Dictionary<string, Suggestion> Suggested(IReadOnlyList<ChecklistLine> lines, string key) =>
        lines.Single(l => l.Key == key).Suggestions.ToDictionary(s => s.Element, StringComparer.Ordinal);

    /// <summary>In a sleeping room, the window the architect noted EGRESS is suggested, not the larger one; the other
    /// windows No; the noted one is never a suggested No.</summary>
    [Fact]
    public void The_noted_window_is_suggested_over_the_largest()
    {
        MarkedElement[] marked = [Room("bed", "Bedroom 1", sleeping: true), Window("big", w: 4, h: 6), Window("eg", "EGRESS", w: 3, h: 5)];
        var escape = Suggested(Lines(marked, [Side("big", "bed", null), Side("eg", "bed", null)]), "escape_opening");
        Assert.Equal("Yes", escape["eg"].Words);
        Assert.StartsWith("its Comments say \"EGRESS\", in Bedroom 1", escape["eg"].Basis);
        Assert.Equal("No", escape["big"].Words);
    }

    /// <summary>A window noted EGRESS in a room marked not a sleeping room (a basement's) is suggested Yes on the note,
    /// never No; a window there with no note keeps main's No.</summary>
    [Fact]
    public void A_noted_window_outside_a_sleeping_room_is_suggested_yes_never_no()
    {
        MarkedElement[] marked = [Room("rec", "Rec room", sleeping: false), Window("eg", "Egress window"), Window("plain")];
        var escape = Suggested(Lines(marked, [Side("eg", "rec", null), Side("plain", "rec", null)]), "escape_opening");
        Assert.Equal("Yes", escape["eg"].Words);
        Assert.Equal("its Comments say \"Egress window\": your note", escape["eg"].Basis);
        Assert.Equal("No", escape["plain"].Words);
    }

    /// <summary>A door noted EGRESS is suggested as the exit door on its note, wherever it is.</summary>
    [Fact]
    public void A_door_noted_egress_is_suggested_as_the_exit_door()
    {
        MarkedElement[] marked = [Room("hall", "Hall"), Room("up", "Landing"), Door("front"), Door("upper", "EGRESS")];
        var exit = Suggested(Lines(marked, [Side("front", "hall", null), Side("upper", null, "up", "L2", 10)]), "exit_door");
        Assert.Equal("Yes", exit["front"].Words);
        Assert.Equal("Yes", exit["upper"].Words);
        Assert.StartsWith("its Comments say \"EGRESS\": your note", exit["upper"].Basis);
        Assert.EndsWith("one exit door (RCNYS R318.2)", exit["upper"].Basis);      // the RCNYS's own section, a house
    }

    /// <summary>A room whose name says nothing is suggested a sleeping room from its Occupancy; a room named "Kitchen" with
    /// a unit-wide Occupancy "Bedroom" isn't; nothing is suggested No.</summary>
    [Fact]
    public void A_room_is_suggested_sleeping_from_its_occupancy_where_its_name_says_nothing()
    {
        MarkedElement[] marked = [Room("r1", "Room 101", occupancy: "Bedroom"), Room("k", "Kitchen", occupancy: "Bedroom"), Room("r2", "Room 102")];
        var sleep = Suggested(Lines(marked, []), "sleeping_room");
        Assert.Equal(["r1"], sleep.Keys);
        Assert.Equal("its Revit Occupancy is \"Bedroom\"", sleep["r1"].Basis);
        Assert.All(sleep.Values, s => Assert.Equal("Yes", s.Words));
    }

    /// <summary>The Sleeping rooms tab pre-ticks such a room too, saying why.</summary>
    [Fact]
    public void The_sleeping_rooms_tab_ticks_a_room_its_occupancy_calls_a_bedroom()
    {
        var model = new RevitModel { Document = "house.rvt", Marked = [Room("r1", "Room 101", department: "Bedrooms"), Room("r2", "Room 102")],
                                     ProjectMarks = new Dictionary<Guid, MarkValue>() };
        var rows = SleepingRooms.Rows(model, null).ToDictionary(r => r.Id);
        Assert.True(rows["r1"].Ticked);
        Assert.Equal("Ticked because its Revit Department is \"Bedrooms\"", rows["r1"].Why);
        Assert.False(rows["r2"].Ticked);
    }

    /// <summary>With no field written (every model recorded so far), the suggestions are exactly the names' and sizes'
    /// (main's): reading the new fields adds suggestions only where the architect wrote something.</summary>
    [Fact]
    public void With_nothing_written_the_suggestions_are_the_names_alone()
    {
        MarkedElement[] marked = [Room("bed", "Bedroom 1"), Room("liv", "Living", sleeping: false), Window("w1"), Window("w2", w: 2, h: 3), Door("front")];
        OpeningSides[] sides = [Side("w1", "bed", null), Side("w2", "bed", null), Side("front", "liv", null)];
        var lines = Lines(marked, sides);
        Assert.Equal(["bed"], Suggested(lines, "sleeping_room").Keys);
        var escape = Suggested(lines, "escape_opening");
        Assert.Equal(("Yes", "No"), (escape["w1"].Words, escape["w2"].Words));
        Assert.Contains("the largest operable window", escape["w1"].Basis);
        Assert.Equal("Yes", Suggested(lines, "exit_door")["front"].Words);
    }

    /// <summary>The pre-filled answers on one small house the architect has labelled the usual way (room Occupancy, a
    /// window schedule's EGRESS, the front door's EGRESS): how many of its asked marks Accept all answers.</summary>
    [Fact]
    public void Pre_filled_answers_on_a_house_labelled_the_usual_way()
    {
        MarkedElement[] before =
        [
            Room("r1", "Room 1"), Room("r2", "Room 2"), Room("r3", "Room 3"), Room("liv", "Living", sleeping: false),
            Window("w1"), Window("w2"), Window("w3"), Window("w4", w: 2, h: 3), Door("front"),
        ];
        MarkedElement[] after =
        [
            Room("r1", "Room 1", occupancy: "Bedroom"), Room("r2", "Room 2", occupancy: "Bedroom"), Room("r3", "Room 3", occupancy: "Nursery"),
            Room("liv", "Living", sleeping: false), Window("w1", "EGRESS"), Window("w2", "EGRESS"), Window("w3", "EGRESS"),
            Window("w4", w: 2, h: 3), Door("front", "EGRESS"),
        ];
        OpeningSides[] sides = [Side("w1", "r1", null), Side("w2", "r2", null), Side("w3", "r3", null), Side("w4", "liv", null), Side("front", "liv", null)];
        int Prefilled(MarkedElement[] m) => Lines(m, sides).Where(l => l.Key is "sleeping_room" or "escape_opening" or "exit_door").Sum(l => l.Suggestions.Count);
        int Asked(MarkedElement[] m) => Lines(m, sides).Where(l => l.Key is "sleeping_room" or "escape_opening" or "exit_door").Sum(l => l.Unset.Count);
        Assert.Equal(9, Asked(before));                // 3 rooms, 4 windows and the door as openings, the door as the exit
        Assert.Equal(9, Asked(after));
        Assert.Equal(3, Prefilled(before));            // w4 and the door No as openings (a room not sleeping), the door the exit
        Assert.Equal(9, Prefilled(after));             // every one: 3 rooms from Occupancy, w1-w3 on their notes too
    }

    /// <summary>The element's own negation overrides its type's word: "NOT EGRESS" on the door, its type named "EGRESS
    /// 36x80", reads nothing (review round 1).</summary>
    [Fact]
    public void An_elements_own_negation_overrides_its_types_word()
    {
        Assert.Null(RevitNotes.ExitDoor(Door("d", "NOT EGRESS", type: "EGRESS 36x80")));
        Assert.Null(RevitNotes.EscapeOpening(Window("w", "not egress", typeComments: "EGRESS")));
        Assert.NotNull(RevitNotes.ExitDoor(Door("d", null, type: "EGRESS 36x80")));
        Assert.Null(RevitNotes.Sleeping(Room("r", "Room 101", occupancy: "Bedroom", department: "Not sleeping")));
    }

    /// <summary>A room's use is read from its Occupancy or Department only as the whole field: "Residence Hall" or
    /// "Dining Hall" (a building's or zone's name) is never a corridor; "Corridor" alone is (review round 1).</summary>
    [Fact]
    public void A_use_is_read_from_a_field_only_as_the_whole_field()
    {
        MarkedElement[] marked = [Room("r", "101", department: "Residence Hall"), Room("s", "102", occupancy: "Dining Hall"),
                                  Room("c", "103", occupancy: "Corridor"), Room("p", "104", department: "Copy center")];
        var use = Suggested(Lines(marked, [], routes: true), "room_use");
        Assert.Equal(["c"], use.Keys);
        Assert.Equal("its Revit Occupancy is \"Corridor\"", use["c"].Basis);
    }

    /// <summary>A negation in either room field reads neither, for the Use and Function suggestions as for Sleeping
    /// (review round 2).</summary>
    [Fact]
    public void A_negation_in_either_room_field_reads_neither()
    {
        MarkedElement[] marked = [Room("r", "105", occupancy: "Not a corridor", department: "Corridor"),
                                  Room("m", "106", occupancy: "Mechanical", department: "Not storage")];
        var lines = SetupChecklist.Build(new RevitModel { Document = "b.rvt", Marked = marked, ProjectMarks = new Dictionary<Guid, MarkValue>() },
                                         [], "building", routes: true, buildingCode: true);
        Assert.Empty(Suggested(lines, "room_use"));
        Assert.Empty(Suggested(lines, "room_function"));
        // the same room with no negation is suggested both (the test reads something)
        MarkedElement[] plain = [Room("m", "106", occupancy: "Mechanical"), Room("r", "105", department: "Corridor")];
        var read = SetupChecklist.Build(new RevitModel { Document = "b.rvt", Marked = plain, ProjectMarks = new Dictionary<Guid, MarkValue>() },
                                        [], "building", routes: true, buildingCode: true);
        Assert.Equal(["m"], Suggested(read, "room_function").Keys);
        Assert.Equal(["r"], Suggested(read, "room_use").Keys);
    }

    /// <summary>A fixed window noted EGRESS is never suggested Yes: it doesn't open, so it keeps main's No and the
    /// largest operable window stays the room's one suggestion (the fresh review of the final commit, 2026-12-06).</summary>
    [Fact]
    public void A_fixed_window_noted_egress_is_never_suggested_yes()
    {
        var fixedOne = Window("fx", "EGRESS", w: 5, h: 5) with
        {
            Type = new Dictionary<Guid, MarkValue> { [Marks.Operation.Guid] = new(true, Text: "Fixed") },
        };
        MarkedElement[] marked = [Room("bed", "Bedroom 1", sleeping: true), Window("op", w: 3, h: 5), fixedOne];
        var escape = Suggested(Lines(marked, [Side("op", "bed", null), Side("fx", "bed", null)]), "escape_opening");
        Assert.Equal("Yes", escape["op"].Words);
        Assert.Equal("No", escape["fx"].Words);
        Assert.Single(escape.Values, x => x.Words == "Yes");
    }

    /// <summary>A type or family name that negates the word ("No Egress", "Egress NA") reads nothing: only an operation's
    /// code is a short word the name allowlist takes (the fresh review of the allowlist, 2026-12-06).</summary>
    [Theory]
    [InlineData("No Egress")]
    [InlineData("NO-EGRESS 3040")]
    [InlineData("Egress NA")]
    [InlineData("EGRESS - N/A")]
    [InlineData("Casement No Egress")]
    [InlineData("Egress XX")]
    public void A_name_that_negates_the_word_reads_nothing(string name)
    {
        Assert.Null(RevitNotes.EscapeOpening(Window("w", type: name)));
        Assert.Null(RevitNotes.EscapeOpening(Window("w", family: name)));
        Assert.Null(RevitNotes.ExitDoor(Door("d", type: name)));
    }

    /// <summary>A door to the outside whose own note says "NOT EGRESS" (or doubts it) is never suggested Yes as the exit
    /// door by the door-to-the-outside rule; the other door to the outside still is, citing RCNYS R318.2 (R311.1 is the
    /// RCNYS's carbon monoxide alarms). The labelling eval, 2026-12-06, live: D06 "NOT EGRESS" was suggested Yes.</summary>
    [Theory]
    [InlineData("NOT EGRESS")]
    [InlineData("Non-egress")]
    [InlineData("Egress?")]
    [InlineData("EGRESS N/A")]
    [InlineData("NONEGRESS")]
    [InlineData("NoEgress")]
    public void A_door_noted_not_egress_is_never_suggested_as_the_exit_door(string note)
    {
        MarkedElement[] marked = [Room("hall", "Hall"), Door("front"), Door("side", note)];
        var exit = Suggested(Lines(marked, [Side("front", "hall", null), Side("side", null, "hall")]), "exit_door");
        Assert.False(exit.TryGetValue("side", out var s) && s.Words == "Yes", note);
        Assert.Equal("Yes", exit["front"].Words);
        Assert.EndsWith("Each dwelling unit needs one exit door (RCNYS R318.2): keep Yes on its main one", exit["front"].Basis);
        Assert.NotNull(RevitNotes.Contrary(Door("d", note)));
        Assert.Null(RevitNotes.Contrary(Door("d", "EGRESS")));
        Assert.Null(RevitNotes.Contrary(Door("d")));
    }

    /// <summary>A note's word run into a negation ("NONEGRESS", "NoEgress") in its Comments stops its type's "EGRESS"
    /// too: neither the exit door nor an escape opening is read (review round 3 of the labelling eval, 2026-12-06).</summary>
    [Theory]
    [InlineData("NONEGRESS")]
    [InlineData("NoEgress")]
    public void A_run_in_negation_overrides_its_types_egress(string note)
    {
        Assert.Null(RevitNotes.ExitDoor(Door("d", note, type: "EGRESS 36x80")));
        Assert.Null(RevitNotes.EscapeOpening(Window("w", note, type: "CW 3040 EGRESS")));
        Assert.NotNull(RevitNotes.ExitDoor(Door("d", null, type: "EGRESS 36x80")));
        Assert.NotNull(RevitNotes.EscapeOpening(Window("w", null, type: "CW 3040 EGRESS")));
    }

    /// <summary>In a sleeping room, a window whose own note says something else of it ("NOT EGRESS", "Egress?", or a type
    /// name off the read list such as "Andersen 400 Egress Casement") is never the suggested escape opening, even when it
    /// is the largest operable window: the next largest is. Nor is it suggested No: doubt is read as nothing, so the
    /// architect decides it (review of the labelling eval's fixes, 2026-12-06).</summary>
    [Theory]
    [InlineData("NOT EGRESS", "36 x 60")]
    [InlineData("Egress?", "36 x 60")]
    [InlineData(null, "Andersen 400 Egress Casement")]
    public void A_window_noted_not_egress_is_never_the_largest_window_suggested(string? comments, string type)
    {
        MarkedElement[] marked = [Room("bed", "Bedroom 1", sleeping: true), Window("big", comments, type: type, w: 4, h: 6),
                                  Window("small", w: 3, h: 5)];
        var escape = Suggested(Lines(marked, [Side("big", "bed", null), Side("small", "bed", null)]), "escape_opening");
        Assert.Equal("Yes", escape["small"].Words);
        Assert.False(escape.ContainsKey("big"), escape.TryGetValue("big", out var s) ? s.Words : "");
    }

    /// <summary>A room left with Revit's default name ("Room", "Room (5)", "Space") says nothing of its own, so its
    /// Occupancy or Department suggests it a sleeping room (the labelling eval, 2026-12-06, live: "Room (5)" with
    /// Occupancy "Bedroom" was not ticked).</summary>
    [Theory]
    [InlineData("Room", true)]
    [InlineData("ROOM", true)]
    [InlineData("Room (5)", true)]
    [InlineData("Space", true)]
    [InlineData("Rm", true)]
    [InlineData("Roomy", false)]
    [InlineData("Unit A", false)]
    [InlineData("Living Room", false)]
    public void A_room_left_with_revits_default_name_is_read_from_its_occupancy(string name, bool read)
    {
        Assert.Equal(read, RevitNotes.NameSaysNothing(name));
        Assert.Equal(read, RevitNotes.Sleeping(Room("r", name, occupancy: "Bedroom")) is not null);
        var model = new RevitModel { Document = "house.rvt", Marked = [Room("r", name, occupancy: "Bedroom")],
                                     ProjectMarks = new Dictionary<Guid, MarkValue>() };
        Assert.Equal(read, SleepingRooms.Rows(model, null).Single().Ticked);
    }

    /// <summary>The Sleeping rooms tab and Setup's Why? say the Occupancy and Department are read too.</summary>
    [Fact]
    public void The_words_say_occupancy_and_department_are_read()
    {
        Assert.Contains("Revit Occupancy or Department", SleepingRooms.TabIntro);
        MarkedElement[] marked = [Room("r1", "Room", occupancy: "Bedroom")];
        var line = Lines(marked, []).Single(l => l.Key == "sleeping_room");
        Assert.Contains("Revit Occupancy or Department", SetupSteps.SuggestsLine(line));
    }

    [Fact]
    public void A_window_typed_no_egress_is_never_the_suggested_escape_opening()
    {
        MarkedElement[] marked = [Room("bed", "Bedroom 1", sleeping: true), Window("big", w: 4, h: 6), Window("small", type: "No Egress 2030", w: 2, h: 3)];
        var escape = Suggested(Lines(marked, [Side("big", "bed", null), Side("small", "bed", null)]), "escape_opening");
        Assert.Equal("Yes", escape["big"].Words);
        Assert.False(escape.ContainsKey("small"));   // its note isn't read whole: no suggestion either way, the architect decides (review round)
        Assert.NotNull(RevitNotes.EscapeOpening(Window("ok", type: "CW 3040 EGRESS W 7")));      // codes and a tag still read
    }
}
