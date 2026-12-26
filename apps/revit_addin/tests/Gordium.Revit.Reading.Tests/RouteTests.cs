using System.Text.Json.Nodes;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The interior reader's escape-route fields (docs/revit/revit_interior_reading_design.md, section 10; the
/// keys: docs/interior/interior_description_format.md, "The route additions"). A small commercial story drawn as fake
/// Revit records (RouteDrawing.cs) is read, and the real route code reads the description and draws its routes
/// (<c>model_measurement.routes</c>); then each trap, one change at a time, must leave out exactly what it can't read,
/// never send a guess. Each test here pins a decision that keeps a false pass out.</summary>
public sealed class RouteTests
{
    private static JsonObject Room(InteriorReadResult r, string id) => FakeFloor.Part(r, "rooms", id)!;

    private static JsonObject Door(InteriorReadResult r, string id) => FakeFloor.Part(r, "doors", id)!;

    private static string U(string id) => FakeFloor.Uid(id);

    /// <summary>The route code's own reading of the description: the description's and each story's reasons not to
    /// measure, and the route from each point (inches) named: the doors it passes and the exit it reaches.</summary>
    internal static JsonObject Routes(InteriorReadResult read, Dictionary<string, (double X, double Y)>? from = null)
    {
        const string code = """
            import json, sys
            from model_measurement.routes import floor, paths
            with open(sys.argv[1], encoding="utf-8") as f:
                d = json.load(f)
            got = floor.read(d)
            out = {"stops": got.stops, "stories": {k: s.stops for k, s in got.stories.items()}, "routes": {},
                   "crossable": {k: r.crossable for s in got.stories.values() for k, r in s.rooms.items() if r is not None},
                   "not_occupied": {k: r.not_occupied for s in got.stories.values() for k, r in s.rooms.items() if r is not None},
                   "outlines": {k: {"stop": s.outline_stop, "outer": s.outer.area if s.outer is not None else None,
                                    "inner": s.inner.area if s.inner is not None else None} for k, s in got.stories.items()}}
            for k, s in got.stories.items():
                if s.stops:
                    continue
                routes = paths.StoryRoutes(s)
                for name, p in json.loads(sys.argv[2]).items():
                    try:
                        x = routes.route(p)
                        out["routes"][name] = {"doors": list(x.doors), "exit": x.exit_id, "length": x.length}
                    except Exception as e:
                        out["routes"][name] = {"stop": getattr(e, "reason", str(e))}
            print(json.dumps(out))
            """;
        var path = Path.Combine(Path.GetTempPath(), $"gordium_routes_{Guid.NewGuid():N}.json");
        File.WriteAllText(path, read.Interior.ToJsonString());
        try
        {
            var points = new JsonObject((from ?? []).Select(p => KeyValuePair.Create(p.Key, (JsonNode?)new JsonArray(p.Value.X * 12, p.Value.Y * 12))));
            return JsonNode.Parse(Env.RunCode(code, path, points.ToJsonString()))!.AsObject();
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static List<string> StoryStops(JsonObject routes) =>
        routes["stops"]!.AsArray().Concat(routes["stories"]!.AsObject().SelectMany(s => s.Value!.AsArray())).Select(x => x!.GetValue<string>()).ToList();

    // ---- the story, end to end ----------------------------------------------------------------------------------

    [Fact]
    public void A_commercial_story_read_from_its_records_is_measured_by_the_route_code()
    {
        var floor = new FakeFloor();
        var read = InteriorReader.Read(floor.Model());
        // every route field of every part is read: no route note at all
        Assert.Equal([], read.RouteNotes.Where(n => n.Field is "level" or "use" or "lockable" or "pass_through" or "obstructions" or "levels" or "passages"
                                               || n.Field.StartsWith("doors.plan", StringComparison.Ordinal) || n.Field.StartsWith("doors.sides", StringComparison.Ordinal)
                                               || n.Field.StartsWith("doors.exit", StringComparison.Ordinal) || n.Field.StartsWith("doors.level", StringComparison.Ordinal))
                                .Select(n => $"{n.Part} {n.Field}: {n.Why}"));
        Assert.Equal([FakeFloor.Level], read.Interior["levels"]!.AsArray().Select(l => l!["id"]!.GetValue<string>()));
        Assert.Equal("corridor", Room(read, "C")["use"]!.GetValue<string>());
        Assert.True(Room(read, "L")["pass_through"]!.GetValue<bool>());
        Assert.Single(Room(read, "B")["holes"]!.AsArray());                     // the column
        Assert.Empty(Room(read, "A")["holes"]!.AsArray());
        var desk = Assert.Single(Room(read, "A")["obstructions"]!.AsArray())!;   // its top and bottom: one footprint
        Assert.Equal("furniture", desk["kind"]!.GetValue<string>());
        Assert.False(desk["fixed"]!.GetValue<bool>());
        Assert.Empty(Room(read, "C")["obstructions"]!.AsArray());              // the wall beside it isn't in it
        var dA = Door(read, "dA");
        Assert.Equal([10.0, 9.75], dA["plan"]!["centre"]!.AsArray().Select(x => x!.GetValue<double>()));
        Assert.Equal(0.5, dA["plan"]!["wall_thickness"]!.GetValue<double>(), 12);
        Assert.Equal(FakeFloor.Clear, dA["plan"]!["clear_width"]!.GetValue<double>());
        Assert.Equal([U("A"), U("C")], dA["sides"]!.AsArray().Select(x => x!.GetValue<string>()));
        Assert.Null(dA["exit_kind"]);
        Assert.Equal([U("L"), RouteReader.Outside], Door(read, "dE")["sides"]!.AsArray().Select(x => x!.GetValue<string>()));
        Assert.Equal("exterior_at_discharge", Door(read, "dE")["exit_kind"]!.GetValue<string>());
        Assert.Equal(U("dE"), Door(read, "dE")["exit_id"]!.GetValue<string>());
        Assert.Equal("exit_enclosure", Door(read, "dS")["exit_kind"]!.GetValue<string>());
        Assert.Equal(U("S"), Door(read, "dS")["exit_id"]!.GetValue<string>());   // the stair it enters
        var passage = Assert.Single(read.Interior["passages"]!.AsArray())!;
        Assert.Equal([U("C"), U("L")], passage["rooms"]!.AsArray().Select(x => x!.GetValue<string>()).Order());

        // the route code reads it all and draws the routes: from office A out through its door, along the corridor,
        // into the stair (its nearest exit); from office B along the corridor, across the passage into the lobby and
        // out of the lobby's door; from the lobby out of its own door
        var routes = Routes(read, new() { ["office A"] = (15, 2), ["office B"] = (35, 2), ["lobby"] = (30, 24) });
        Assert.Equal([], StoryStops(routes));
        var a = routes["routes"]!["office A"]!;
        Assert.Null(a["stop"]);
        Assert.Equal([U("dA"), U("dS")], a["doors"]!.AsArray().Select(x => x!.GetValue<string>()));
        Assert.Equal(U("S"), a["exit"]!.GetValue<string>());
        Assert.Equal([U("dB"), U("dE")], routes["routes"]!["office B"]!["doors"]!.AsArray().Select(x => x!.GetValue<string>()));
        Assert.Equal(U("dE"), routes["routes"]!["office B"]!["exit"]!.GetValue<string>());
        Assert.Equal([U("dE")], routes["routes"]!["lobby"]!["doors"]!.AsArray().Select(x => x!.GetValue<string>()));
        Assert.True(routes["crossable"]![U("C")]!.GetValue<bool>());
        Assert.Equal(
        [
            "levels: 1 (Level 1)",
            "rooms: 5; with a level 5, a floor 5, holes 5 (1 in all), obstructions 5 (1 footprints); use 5, can be locked 5, pass through 5, marked not occupied 0",
            "doors: 5; with a level 5, a place in its wall 5 (its wall read 5), sides 5 (2 to outside), exits 2 (2 exits by id)",
            "passages: 1",
            "unknown spaces: 0",
            "story outlines: not sent (the notes say why)",
        ], RouteReader.Summary(read));
        Assert.False(routes["crossable"]![U("A")]!.GetValue<bool>());
    }

    [Fact]
    public void Every_level_is_sent_in_all_levels_one_with_nothing_drawn_on_it_too()
    {
        // an open parking story with no room, door or enclosed area: not a story the routes measure (levels), but one
        // that may be the first above grade plane, so the story places (story_place.py) need it
        var floor = new FakeFloor();
        floor.Levels!.Add(new LevelRecord("level-parking", "Parking", floor.Fake.Place(0, 0, -10).Z));
        var read = InteriorReader.Read(floor.Model());
        Assert.Equal([FakeFloor.Level], read.Interior["levels"]!.AsArray().Select(l => l!["id"]!.GetValue<string>()));
        var all = read.Interior["all_levels"]!.AsArray();
        Assert.Equal([FakeFloor.Level, "level-parking"], all.Select(l => l!["id"]!.GetValue<string>()));
        Assert.Equal("Parking", all[1]!["name"]!.GetValue<string>());
        Assert.Equal(-10.0, all[1]!["elevation"]!.GetValue<double>(), 9);
    }

    /// <summary>A level ticked Gordium: Not a story (a datum, a roof) is sent with <c>not_a_story</c> true, so the story
    /// places never try it as a story; No or blank is left out (tried both ways), and the route code reads that key.</summary>
    [Theory]
    [InlineData(1, true)]
    [InlineData(0, false)]
    [InlineData(null, false)]
    public void A_level_marked_not_a_story_is_sent_so_and_only_yes(int? tick, bool sent)
    {
        var floor = new FakeFloor();
        floor.Levels!.Add(new LevelRecord("level-datum", "T.O. Footing", floor.Fake.Place(0, 0, -4).Z));
        floor.Marked.Add(new MarkedElement
        {
            UniqueId = "level-datum", BuiltInCategory = Marks.Levels, Name = "T.O. Footing",
            Instance = tick is { } v ? new Dictionary<Guid, MarkValue> { [Marks.NotAStory.Guid] = new(true, v) } : [],
        });
        var all = InteriorReader.Read(floor.Model()).Interior["all_levels"]!.AsArray();
        var datum = all.Single(l => l!["id"]!.GetValue<string>() == "level-datum")!;
        Assert.Equal(sent, datum["not_a_story"] is not null);
        if (sent)
            Assert.True(datum["not_a_story"]!.GetValue<bool>());
        Assert.Null(all.Single(l => l!["id"]!.GetValue<string>() == FakeFloor.Level)!["not_a_story"]);
        Assert.Equal((MarkValueKind.YesNo, "all_levels[].not_a_story"), (Marks.NotAStory.Kind, Marks.NotAStory.Feeds));
        Assert.Equal([Marks.Levels], Marks.NotAStory.Categories);
        Assert.Equal("not_a_story", JsonNode.Parse(Env.RunCode(
            "import json; from model_measurement.routes import story_place as s; print(json.dumps(s.NOT_A_STORY))"))!.GetValue<string>());
    }

    /// <summary>A level ticked Gordium: No rooms on this level is sent with <c>no_rooms</c> true, so the checker looks for
    /// no room nobody drew there (the no-rooms fix, review round 2: a garage or roof level with a door on it kept every
    /// space rule needing review against the architect's word); No or blank is left out, and the route code reads it.</summary>
    [Theory]
    [InlineData(1, true)]
    [InlineData(0, false)]
    [InlineData(null, false)]
    public void A_level_marked_no_rooms_is_sent_so_and_only_yes(int? tick, bool sent)
    {
        var floor = new FakeFloor();
        floor.Levels!.Add(new LevelRecord("level-roof", "Roof", floor.Fake.Place(0, 0, 30).Z));
        floor.Marked.Add(new MarkedElement
        {
            UniqueId = "level-roof", BuiltInCategory = Marks.Levels, Name = "Roof",
            Instance = tick is { } v ? new Dictionary<Guid, MarkValue> { [Marks.NoRoomsOnLevel.Guid] = new(true, v) } : [],
        });
        var all = InteriorReader.Read(floor.Model()).Interior["all_levels"]!.AsArray();
        var roof = all.Single(l => l!["id"]!.GetValue<string>() == "level-roof")!;
        Assert.Equal(sent, roof["no_rooms"] is not null);
        if (sent)
            Assert.True(roof["no_rooms"]!.GetValue<bool>());
        Assert.Null(all.Single(l => l!["id"]!.GetValue<string>() == FakeFloor.Level)!["no_rooms"]);
        Assert.Contains("all_levels[].no_rooms", Marks.NoRoomsOnLevel.Feeds);
        Assert.Equal("[\"level-roof\"]", Env.RunCode(
            "import json; from model_measurement.routes import stated_roomless; " +
            "print(json.dumps(sorted(stated_roomless({'all_levels': [{'id': 'level-roof', 'no_rooms': True}, {'id': 'x'}]}))))").Trim());
    }

    /// <summary>Review round 1 (PR 2): a level ticked Not a story with Rooms on it disagrees with the mark, so no story is
    /// placed; the reader lists it first among the level conflicts (as for No rooms on this level), and the tooltip names
    /// an enclosed area with no Room too.</summary>
    [Fact]
    public void A_level_marked_not_a_story_with_rooms_on_it_is_a_conflict_said_first()
    {
        var floor = new FakeFloor();
        floor.Marked.Add(new MarkedElement
        {
            UniqueId = FakeFloor.Level, BuiltInCategory = Marks.Levels, Name = "Level 1",
            Instance = new Dictionary<Guid, MarkValue> { [Marks.NotAStory.Guid] = new(true, 1) },
        });
        var read = InteriorReader.Read(floor.Model());
        var conflict = Assert.Single(read.LevelConflicts);
        Assert.StartsWith($"Level \"Level 1\" is marked {Marks.NotAStory.Quoted} Yes, but Room \"", conflict, StringComparison.Ordinal);
        Assert.Contains("no story's place above or below grade plane is measured", conflict, StringComparison.Ordinal);
        Assert.Contains("an enclosed area with no Room", Marks.NotAStory.Description, StringComparison.Ordinal);
        Assert.Contains(Marks.NoRoomsOnLevel.Name, Marks.NotAStory.Description, StringComparison.Ordinal);
    }

    [Fact]
    public void The_story_under_turned_and_moved_shared_coordinates_reads_the_same()
    {
        var turn = Transform3.TurnThenMove(Math.PI / 6, new Xyz(875_000.25, -12_345.5, 400.0));
        var floor = new FakeFloor(turn);
        var read = InteriorReader.Read(floor.Model());
        var dA = Door(read, "dA");
        Assert.Equal(0.5, dA["plan"]!["wall_thickness"]!.GetValue<double>(), 9);
        Assert.Equal([U("A"), U("C")], dA["sides"]!.AsArray().Select(x => x!.GetValue<string>()));
        Assert.Single(read.Interior["passages"]!.AsArray());
        Assert.Single(Room(read, "A")["obstructions"]!.AsArray());
        Assert.Equal(0.0, read.Interior["levels"]![0]!["elevation"]!.GetValue<double>(), 9);   // shared: the level at 0
        Assert.Equal([], StoryStops(Routes(read)));
    }

    /// <summary>Each door's bottom, its level's elevation and its Sill Height in shared coordinates (which story a door
    /// to the outside leaves from: story_place.building), under turned and moved coordinates too; left out where its
    /// Sill Height isn't read.</summary>
    [Fact]
    public void A_doors_sill_elevation_is_its_levels_elevation_and_its_sill_height_in_shared_coordinates()
    {
        var turn = Transform3.TurnThenMove(Math.PI / 6, new Xyz(875_000.25, -12_345.5, 400.0));
        var floor = new FakeFloor(turn);
        var i = floor.Openings.FindIndex(o => o.UniqueId == U("dE"));
        floor.Openings[i] = floor.Openings[i] with { SillHeight = 1.5 };
        var j = floor.Openings.FindIndex(o => o.UniqueId == U("dB"));
        floor.Openings[j] = floor.Openings[j] with { SillHeight = null };
        var read = InteriorReader.Read(floor.Model());
        Assert.Equal(0.0, Door(read, "dA")["sill_elevation"]!.GetValue<double>(), 9);   // the level at 0, sill 0
        Assert.Equal(1.5, Door(read, "dE")["sill_elevation"]!.GetValue<double>(), 9);
        Assert.Null(Door(read, "dB")["sill_elevation"]);
    }

    // ---- a room's marks: the architect's word alone, unset is left out -----------------------------------------

    [Fact]
    public void A_rooms_use_lock_and_pass_through_are_sent_only_as_marked()
    {
        var floor = new FakeFloor();
        floor.SetMark("C", Marks.Use, null);                                  // unset
        floor.SetMark("L", Marks.Use, new(true, Text: "Hallway"));             // not one of Gordium's words
        floor.SetMark("A", Marks.CanBeLocked, null);
        floor.SetMark("B", Marks.PassThrough, new(false, 0));                  // never set (Revit reads 0)
        var read = InteriorReader.Read(floor.Model());
        Assert.Null(Room(read, "C")["use"]);                                    // never its name ("Corridor")
        Assert.Contains("is not set", FakeFloor.Note(read, "C", "use"));
        Assert.Null(Room(read, "L")["use"]);
        Assert.Contains("\"Hallway\", not one of Gordium's", FakeFloor.Note(read, "L", "use"));
        Assert.Null(Room(read, "A")["lockable"]);
        Assert.Null(Room(read, "B")["pass_through"]);
        // the route code then never crosses the corridor: office B has no route (never a route through it)
        var routes = Routes(read, new() { ["office B"] = (35, 2) });
        Assert.False(routes["crossable"]![U("C")]!.GetValue<bool>());
        Assert.NotNull(routes["routes"]!["office B"]!["stop"]);
    }

    /// <summary>A room in the work area (Gordium: Work area, the Existing Building Code's part c2): sent as marked, Yes as
    /// true and No as false; never set is left out (not known), so the work area's share is measured only on rooms
    /// marked.</summary>
    [Fact]
    public void A_rooms_work_area_mark_is_sent_only_as_marked()
    {
        var floor = new FakeFloor();
        floor.SetMark("A", Marks.WorkArea, new(true, 1));
        floor.SetMark("B", Marks.WorkArea, new(true, 0));
        floor.SetMark("C", Marks.WorkArea, new(false, 0));                     // never set (Revit reads 0)
        var read = InteriorReader.Read(floor.Model());
        Assert.True(Room(read, "A")["in_work_area"]!.GetValue<bool>());
        Assert.False(Room(read, "B")["in_work_area"]!.GetValue<bool>());
        Assert.Null(Room(read, "C")["in_work_area"]);
        Assert.Null(Room(read, "L")["in_work_area"]);
    }

    /// <summary>The group a room had before a change of occupancy (Gordium: Previous occupancy group, part d3): a group
    /// sent as the book writes it, a word that isn't one sent as typed and said, never set left out.</summary>
    [Fact]
    public void A_rooms_previous_occupancy_group_is_sent_as_a_group_or_as_typed()
    {
        var floor = new FakeFloor();
        floor.SetMark("A", Marks.PreviousOccupancyGroup, new(true, Text: " b "));
        floor.SetMark("B", Marks.PreviousOccupancyGroup, new(true, Text: "garage"));
        var read = InteriorReader.Read(floor.Model());
        Assert.Equal("B", Room(read, "A")["previous_occupancy_group"]!.GetValue<string>());
        Assert.Equal("garage", Room(read, "B")["previous_occupancy_group"]!.GetValue<string>());
        Assert.Contains("not one of the Building Code's groups", FakeFloor.Note(read, "B", "previous_occupancy_group"));
        Assert.Null(Room(read, "C")["previous_occupancy_group"]);
    }

    /// <summary>A room in an addition (Gordium: Addition, the rear addition): sent as marked, Yes as true and No as
    /// false; never set is left out (not known), so no stair's passes rest on it and no room's ceiling is read as an
    /// addition's.</summary>
    [Fact]
    public void A_rooms_addition_mark_is_sent_only_as_marked()
    {
        var floor = new FakeFloor();
        floor.SetMark("A", Marks.Addition, new(true, 1));
        floor.SetMark("B", Marks.Addition, new(true, 0));
        floor.SetMark("C", Marks.Addition, new(false, 0));                     // never set (Revit reads 0)
        var read = InteriorReader.Read(floor.Model());
        Assert.True(Room(read, "A")["in_addition"]!.GetValue<bool>());
        Assert.False(Room(read, "B")["in_addition"]!.GetValue<bool>());
        Assert.Null(Room(read, "C")["in_addition"]);
        Assert.Null(Room(read, "L")["in_addition"]);
    }

    /// <summary>The architect's "nobody occupies this room" (Gordium: Not occupied, route note decision 1b): sent as
    /// marked, Yes as true and No as false; never set (Revit reads 0) is left out, so the room is occupied and
    /// measured, never left out on a blank. The route code reads it: NFPA's figures leave that room's points out.</summary>
    [Fact]
    public void A_rooms_not_occupied_mark_is_sent_only_as_marked()
    {
        var floor = new FakeFloor();
        floor.SetMark("A", Marks.NotOccupied, new(true, 1));
        floor.SetMark("B", Marks.NotOccupied, new(true, 0));
        floor.SetMark("C", Marks.NotOccupied, new(false, 0));                  // never set (Revit reads 0)
        var read = InteriorReader.Read(floor.Model());
        Assert.True(Room(read, "A")["not_occupied"]!.GetValue<bool>());
        Assert.False(Room(read, "B")["not_occupied"]!.GetValue<bool>());
        Assert.Null(Room(read, "C")["not_occupied"]);
        Assert.Null(Room(read, "L")["not_occupied"]);                         // no mark at all: left out
        Assert.Contains("marked not occupied 1", string.Join(" | ", RouteReader.Summary(read)), StringComparison.Ordinal);
        var json = Routes(read)["not_occupied"]!;
        Assert.True(json[U("A")]!.GetValue<bool>());
        Assert.False(json[U("B")]!.GetValue<bool>());
        Assert.False(json[U("C")]!.GetValue<bool>());
    }

    /// <summary>The dwelling unit a room belongs to (Gordium: Unit): sent as typed, trimmed, as <c>rooms[].unit</c>,
    /// which the route code counts a story's dwelling units from (one per name); blank or never set is left out (no
    /// mark), and a mark naming two units is sent as typed, so the route code says so and the count needs review.</summary>
    [Fact]
    public void A_rooms_unit_mark_is_sent_as_typed_and_blank_is_left_out()
    {
        var floor = new FakeFloor();
        floor.SetMark("A", Marks.RoomUnit, new(true, Text: " Apt 1 "));
        floor.SetMark("B", Marks.RoomUnit, new(true, Text: "1A, 1B"));
        floor.SetMark("C", Marks.RoomUnit, new(true, Text: "   "));
        floor.SetMark("L", Marks.RoomUnit, new(false, Text: ""));              // never set
        var read = InteriorReader.Read(floor.Model());
        Assert.Equal("Apt 1", Room(read, "A")["unit"]!.GetValue<string>());
        Assert.Equal("1A, 1B", Room(read, "B")["unit"]!.GetValue<string>());
        Assert.Null(Room(read, "C")["unit"]);
        Assert.Null(Room(read, "L")["unit"]);
        Assert.Contains(Marks.RoomUnit, Marks.All);
        Assert.Equal((MarkValueKind.Text, MarkBinding.Instance, "rooms[].unit"), (Marks.RoomUnit.Kind, Marks.RoomUnit.Binding, Marks.RoomUnit.Feeds));
        Assert.Equal([Marks.Rooms], Marks.RoomUnit.Categories);
        // the route code reads the same key, and the words it says beside a count from the marks name the mark
        var json = JsonNode.Parse(Env.RunCode(
            "import json; from model_measurement.routes import dwelling_units as d; print(json.dumps({'key': d.UNIT, 'words': d.MARKED}))"))!;
        Assert.Equal("unit", json["key"]!.GetValue<string>());
        Assert.Contains(Marks.RoomUnit.Name, json["words"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_use_words_and_exit_words_reach_exactly_the_route_codes_words()
    {
        var json = JsonNode.Parse(Env.RunCode(
            "import json; from model_measurement.routes import floor; print(json.dumps({'uses': list(floor.USES), 'exits': list(floor.EXIT_KINDS)}))"))!;
        Assert.Equal(json["uses"]!.AsArray().Select(x => x!.GetValue<string>()), RoomUses.Words.Select(w => RoomUses.Table.Of(w)!));
        Assert.Equal(json["exits"]!.AsArray().Select(x => x!.GetValue<string>()), ExitKinds.Words.Select(w => ExitKinds.Table.Of(w)!));
        Assert.Equal("day_care", RoomUses.Table.Of(" day CARE "));
        Assert.Null(RoomUses.Table.Of("Day-care"));                            // near is not a word
        Assert.Null(RoomUses.Table.Of("Hall"));
    }

    // ---- exits: marked, never guessed; one stair is one exit ---------------------------------------------------

    [Fact]
    public void A_door_with_no_exit_mark_is_not_an_exit_and_an_unknown_word_is_not_one_either()
    {
        var floor = new FakeFloor();
        floor.SetMark("dE", Marks.Exit, null);
        floor.SetMark("dS", Marks.Exit, new(true, Text: "Stair"));
        var read = InteriorReader.Read(floor.Model());
        Assert.Null(Door(read, "dE")["exit_kind"]);
        Assert.Null(Door(read, "dS")["exit_kind"]);
        Assert.Contains("\"Stair\", not one of Gordium's", FakeFloor.Note(read, "dS", "doors.exit_kind"));
        // no exit marked: the route code says so, never a route
        Assert.Contains(StoryStops(Routes(read)), s => s.Contains("exit", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Every_door_into_one_stair_enclosure_is_one_exit()
    {
        var floor = new FakeFloor();
        floor.Door("dS3", "L", "S", horizontal: false, u: 20, n0: 10, n1: 10.5, exit: "Exit stair enclosure");
        var read = InteriorReader.Read(floor.Model());
        Assert.Equal(U("S"), Door(read, "dS")["exit_id"]!.GetValue<string>());
        Assert.Equal(U("S"), Door(read, "dS3")["exit_id"]!.GetValue<string>());
        Assert.Equal([], StoryStops(Routes(read)));
    }

    [Fact]
    public void A_stair_door_whose_enclosure_cant_be_told_is_not_read()
    {
        // a closet door into the stair room, unmarked: the stair room no longer has only exit doors, so which room the
        // marked door enters is not known: no exit id, and the route code reads the door as not read (needs review)
        var floor = new FakeFloor();
        floor.Door("dX", "S", "L", horizontal: false, u: 20, n0: 10, n1: 10.5);
        var read = InteriorReader.Read(floor.Model());
        Assert.Equal("exit_enclosure", Door(read, "dS")["exit_kind"]!.GetValue<string>());
        Assert.Null(Door(read, "dS")["exit_id"]);
        Assert.Contains("neither room it joins", FakeFloor.Note(read, "dS", "doors.exit_id"));
        Assert.Contains(StoryStops(Routes(read)), s => s.Contains("which exit the exit door leads into", StringComparison.Ordinal));

        // marked as a door to outside but between two rooms; a horizontal exit: neither is read as an exit
        floor = new FakeFloor();
        floor.SetMark("dA", Marks.Exit, new(true, Text: "Exterior door at discharge"));
        floor.SetMark("dB", Marks.Exit, new(true, Text: "Horizontal exit"));
        read = InteriorReader.Read(floor.Model());
        Assert.Null(Door(read, "dA")["exit_id"]);
        Assert.Contains("opens to no outside", FakeFloor.Note(read, "dA", "doors.exit_id"));
        Assert.Null(Door(read, "dB")["exit_id"]);
        Assert.Contains("horizontal exit", FakeFloor.Note(read, "dB", "doors.exit_id"));
    }

    // ---- a door's place and sides ------------------------------------------------------------------------------

    [Fact]
    public void A_doors_place_is_sent_only_from_its_confirmed_clear_width_and_two_flat_parallel_wall_faces()
    {
        var floor = new FakeFloor();
        floor.Marked[floor.MarkedIndex("dA")] = floor.Marked[floor.MarkedIndex("dA")] with
        {
            Type = new Dictionary<Guid, MarkValue>(floor.Marked[floor.MarkedIndex("dA")].Type) { [Marks.ClearConfirmed.Guid] = new(false) },
        };
        var i = floor.OpeningIndex("dB");
        floor.Openings[i] = floor.Openings[i] with { WallSides = [floor.Openings[i].WallSides![0], floor.Openings[i].WallSides![0] with { Normal = new(0.6, 0.8, 0) }] };
        var j = floor.OpeningIndex("dS");
        floor.Openings[j] = floor.Openings[j] with { WallSides = null };      // a curved wall, a curtain wall
        var read = InteriorReader.Read(floor.Model());
        Assert.Null(Door(read, "dA")["plan"]);                                  // never its type's width
        Assert.Contains("clear width isn't confirmed", FakeFloor.Note(read, "dA", "doors.plan"));
        Assert.NotNull(Door(read, "dA")["sides"]);                              // what it joins is read all the same
        Assert.Equal(0.5, read.Evidence["route_doors"]![U("dA")]!["wall_thickness"]!.GetValue<double>(), 12);   // its wall, for the trial
        Assert.Null(Door(read, "dB")["plan"]);
        Assert.Contains("aren't parallel", FakeFloor.Note(read, "dB", "doors.plan"));
        Assert.Null(Door(read, "dS")["plan"]);
        Assert.Contains(StoryStops(Routes(read)), s => s.Contains("plan", StringComparison.Ordinal));
    }

    [Fact]
    public void A_test_stamps_clear_width_never_places_a_door_on_the_routes()
    {
        // GOD-74 live re-check: a Record houses test stamp's width is made up, so never where a route passes (as with no
        // confirmed width: the story's escape routes aren't measured), though the stamp itself holds
        var floor = new FakeFloor();
        var k = floor.MarkedIndex("dA");
        var stamp = ClearStamp.Make(new ClearValues("type-dA", FakeFloor.Frame, FakeFloor.Height, "Side-hinged door", FakeFloor.Clear, 6.75, null,
                                                    "Maker catalogue 2026", Door: true), ClearStamp.TestBy, "2026-11-21");
        floor.Marked[k] = floor.Marked[k] with
        {
            Type = new Dictionary<Guid, MarkValue>(floor.Marked[k].Type) { [Marks.ClearConfirmed.Guid] = new(true, Text: stamp) },
        };
        var read = InteriorReader.Read(floor.Model());
        Assert.True(Door(read, "dA")["stated_clear"]!["test_stamp"]!.GetValue<bool>());
        Assert.Null(Door(read, "dA")["plan"]);
        Assert.Contains("rests on a test stamp", FakeFloor.Note(read, "dA", "doors.plan"));
        Assert.NotNull(Door(read, "dB")["plan"]);                               // an architect's stamp: placed
        Assert.Contains(StoryStops(Routes(read)), s => s.Contains("plan", StringComparison.Ordinal));
    }

    [Fact]
    public void A_door_whose_drawn_middle_isnt_where_it_is_placed_has_no_place()
    {
        // review round 1: dA's opening cut 9 in off where the door is placed: its clear opening isn't placed on a guess
        var floor = new FakeFloor();
        var i = floor.OpeningIndex("dA");
        List<Xyz> Cut(double x0, double x1) => [floor.Fake.Place(x0, 9.5, 0), floor.Fake.Place(x1, 10, 7)];
        floor.Openings[i] = floor.Openings[i] with { WallOpening = Cut(10.75 - 1.625, 10.75 + 1.625) };
        var read = InteriorReader.Read(floor.Model());
        Assert.Null(Door(read, "dA")["plan"]);
        Assert.Contains("centred 9 in from where it is placed", FakeFloor.Note(read, "dA", "doors.plan"));
        // round 2: a door-and-sidelight unit centred on itself (1.5 ft of sidelight each side, cut in the wall with it):
        // wider than the door and a frame, so its clear opening isn't placed either
        floor = new FakeFloor();
        floor.Openings[i] = floor.Openings[i] with { WallOpening = Cut(10 - 1.625 - 1.5, 10 + 1.625 + 1.5) };
        read = InteriorReader.Read(floor.Model());
        Assert.Null(Door(read, "dA")["plan"]);
        Assert.Contains("a sidelight or a pocket", FakeFloor.Note(read, "dA", "doors.plan"));
        // round 3: a 36-in door with 4-in casing on both faces of its wall: the casing isn't the opening, the door is placed
        floor = new FakeFloor();
        var casing = floor.Prism([(10 - 1.625 - 0.333, 9.4), (10 + 1.625 + 0.333, 9.4), (10 + 1.625 + 0.333, 9.5), (10 - 1.625 - 0.333, 9.5)], 0, 7)
            .Concat(floor.Prism([(10 - 1.625 - 0.333, 10), (10 + 1.625 + 0.333, 10), (10 + 1.625 + 0.333, 10.1), (10 - 1.625 - 0.333, 10.1)], 0, 7));
        floor.Openings[i] = floor.Openings[i] with { Placed = [.. floor.Openings[i].Placed!, .. casing.SelectMany(f => f.Points)] };
        Assert.Equal([10.0, 9.75], Door(InteriorReader.Read(floor.Model()), "dA")["plan"]!["centre"]!.AsArray().Select(x => x!.GetValue<double>()));
        // no cut found: what is drawn strictly between the faces alone; a frame flush with them and casing on them give
        // nothing there, so its place isn't read
        floor.Openings[i] = floor.Openings[i] with { WallOpening = null };
        Assert.Contains("between the wall's faces", FakeFloor.Note(InteriorReader.Read(floor.Model()), "dA", "doors.plan"));
    }

    [Fact]
    public void A_door_opens_to_outside_only_when_no_room_is_drawn_beyond_it()
    {
        // Revit gives no room beyond dA (as on a door whose far room is in another phase), but the corridor is there
        var floor = new FakeFloor();
        var i = floor.OpeningIndex("dA");
        floor.Openings[i] = floor.Openings[i] with { ToRoom = null };
        var read = InteriorReader.Read(floor.Model());
        Assert.Null(Door(read, "dA")["sides"]);
        Assert.Contains($"room {U("C")} is drawn there", FakeFloor.Note(read, "dA", "doors.sides"));

        // a room on one side that isn't one of the rooms read; the same room on both sides; no room at all
        floor = new FakeFloor();
        floor.Openings[i] = floor.Openings[i] with { ToRoom = "uid-elsewhere" };
        var j = floor.OpeningIndex("dB");
        floor.Openings[j] = floor.Openings[j] with { ToRoom = U("B") };
        var k = floor.OpeningIndex("dS2");
        floor.Openings[k] = floor.Openings[k] with { FromRoom = null };
        read = InteriorReader.Read(floor.Model());
        Assert.Null(Door(read, "dA")["sides"]);
        Assert.Null(Door(read, "dB")["sides"]);
        Assert.Null(Door(read, "dS2")["sides"]);
        Assert.Contains("no room on either side", FakeFloor.Note(read, "dS2", "doors.sides"));
        Assert.Contains("another phase or design option", FakeFloor.Note(read, "dA", "doors.sides"));

        // no room read at all: never said to be another phase's (the live eval, 422 Auburn)
        var door = new OpeningRecord { UniqueId = "d1", FromRoom = "r1", ToRoom = "r2" };
        Assert.Null(RouteReader.Sides(door, null, [], [], [], out var why));
        Assert.Equal("Revit gives a room on one side (r1), but no room is read from the model", why);
    }

    [Fact]
    public void A_door_beside_a_room_not_read_on_its_level_never_opens_to_outside()
    {
        // review round 1 of the unplaced Rooms PR: a Room not enclosed is sent with no floor, and Revit gives no room on
        // a door's side toward it; that side read as outside (716.1(2)'s door rules then not applicable). Room C not
        // enclosed: dA's far side may be it
        var floor = new FakeFloor();
        var i = floor.OpeningIndex("dA");
        floor.Openings[i] = floor.Openings[i] with { ToRoom = null };
        var c = floor.Marked.FindIndex(e => e.UniqueId == FakeFloor.Uid("C"));
        floor.Marked[c] = floor.Marked[c] with { Placement = RoomPlacement.NotEnclosed };
        var read = InteriorReader.Read(floor.Model());
        Assert.NotNull(read.Interior["rooms"]);                       // the other rooms are read
        Assert.Null(Door(read, "dA")["sides"]);
        Assert.Contains("a Room on its level isn't read there", FakeFloor.Note(read, "dA", "doors.sides"));
    }

    [Fact]
    public void A_door_onto_an_enclosed_area_with_no_room_names_it_never_outside()
    {
        // the Children's Odyssey (2026-11-21): 19 doors read "to outside", many of them into classroom toilets and
        // closets with no Room. An enclosed area beyond the lobby's door: the door joins the lobby and that space
        var floor = new FakeFloor();
        (double X, double Y)[] beyondE = [(20, 26.5), (30, 26.5), (30, 32), (20, 32)];
        floor.Areas.Add(new EnclosedArea("Level 1", 55, false, floor.Fake.Place(25, 29, 0), FakeFloor.Level,
                                         beyondE.Select(p => floor.Fake.Place(p.X, p.Y, 0)).ToList()));
        var read = InteriorReader.Read(floor.Model());
        var space = Assert.Single(read.Interior["unknown_spaces"]!.AsArray())!;
        Assert.Equal(55.0, space["area_sq_ft"]!.GetValue<double>());      // its size, for the story's one line (sq ft)
        var id = space["id"]!.GetValue<string>();
        Assert.Equal(4, space["outline"]!.AsArray().Count);
        Assert.Equal([U("L"), id], Door(read, "dE")["sides"]!.AsArray().Select(x => x!.GetValue<string>()));
        Assert.Null(Door(read, "dE")["exit_id"]);                               // an exterior door's mark, but no outside
        Assert.Equal([U("S"), RouteReader.Outside], Door(read, "dS2")["sides"]!.AsArray().Select(x => x!.GetValue<string>()));
        Assert.Contains(StoryStops(Routes(read)), s => s.Contains("enclosed space", StringComparison.Ordinal));

        // its outline not read: no door on that level with no room beyond it is called outside
        floor.Areas[^1] = floor.Areas[^1] with { Outline = null };
        read = InteriorReader.Read(floor.Model());
        Assert.Null(Door(read, "dE")["sides"]);
        Assert.Null(Door(read, "dS2")["sides"]);
        Assert.Contains("couldn't be outlined", FakeFloor.Note(read, "dS2", "doors.sides"));
        Assert.Equal([U("A"), U("C")], Door(read, "dA")["sides"]!.AsArray().Select(x => x!.GetValue<string>()));   // two rooms: as before

        // a 0 sq ft sliver Revit can't outline or locate (two walls face to face, the Children's Odyssey's two): too
        // small to be beyond any door, so the exterior doors open to outside and the exit is read (review: 2026-11-21,
        // every exterior door had lost its sides to the slivers)
        floor.Areas[^1] = new EnclosedArea("Level 1", 0, false, null, FakeFloor.Level);
        read = InteriorReader.Read(floor.Model());
        Assert.Equal([U("L"), RouteReader.Outside], Door(read, "dE")["sides"]!.AsArray().Select(x => x!.GetValue<string>()));
        Assert.Equal(U("dE"), Door(read, "dE")["exit_id"]!.GetValue<string>());
        Assert.Equal([U("S"), RouteReader.Outside], Door(read, "dS2")["sides"]!.AsArray().Select(x => x!.GetValue<string>()));
        // one just large enough to be beyond a door, not outlined: still never outside
        floor.Areas[^1] = new EnclosedArea("Level 1", RouteReader.SmallestBeyond, false, null, FakeFloor.Level);
        Assert.Null(Door(InteriorReader.Read(floor.Model()), "dE")["sides"]);
    }

    // ---- what stands in a room ---------------------------------------------------------------------------------

    [Fact]
    public void Anything_else_lower_than_the_headroom_over_a_rooms_floor_leaves_its_obstructions_not_read()
    {
        // a beam 6 ft up over the corridor: not an obstruction kind, so the corridor isn't read (never ignored)
        var floor = new FakeFloor();
        floor.AddOver("C", new NearbyElement("beam", "OST_StructuralFraming", "Beam", Faces: floor.Prism([(15, 12), (16, 12), (16, 14), (15, 14)], 6, 6.5)));
        var read = InteriorReader.Read(floor.Model());
        Assert.Null(Room(read, "C")["obstructions"]);
        Assert.Contains("Beam", FakeFloor.Note(read, "C", "obstructions"));
        Assert.Contains(StoryStops(Routes(read)), s => s.Contains("what stands on its floor", StringComparison.Ordinal));

        // the same beam at 7 ft (above the 80 in headroom) stands in no one's way; a light fixture at 8 ft neither
        floor = new FakeFloor();
        floor.AddOver("C", new NearbyElement("beam", "OST_StructuralFraming", "Beam", Faces: floor.Prism([(15, 12), (16, 12), (16, 14), (15, 14)], 7, 7.5)));
        floor.AddOver("C", new NearbyElement("light", "OST_LightingFixtures", "Pendant", Faces: floor.Prism([(20, 12), (21, 12), (21, 13), (20, 13)], 8, 8.5)));
        Assert.Empty(Room(InteriorReader.Read(floor.Model()), "C")["obstructions"]!.AsArray());

        // a generic model on the floor that Revit's solid test didn't find; casework whose geometry failed
        floor = new FakeFloor();
        floor.AddOver("C", new NearbyElement("gm", "OST_GenericModel", "Planter", Faces: floor.Prism([(15, 12), (16, 12), (16, 14), (15, 14)], 0, 3)));
        Assert.Null(Room(InteriorReader.Read(floor.Model()), "C")["obstructions"]);
        floor = new FakeFloor();
        floor.AddOver("A", new NearbyElement("cw", "OST_Casework", "Counter", GeometryFailed: true));
        Assert.Contains("couldn't be cut out", FakeFloor.Note(InteriorReader.Read(floor.Model()), "A", "obstructions"));

        // furniture Revit's solid test found standing in the room but that wasn't read with its geometry
        floor = new FakeFloor();
        var i = floor.RoomIndex("A");
        floor.Rooms[i] = floor.Rooms[i] with { Inside = [new NearbyElement("chair", "OST_Furniture", "Chair")] };
        Assert.Contains("Chair", FakeFloor.Note(InteriorReader.Read(floor.Model()), "A", "obstructions"));
    }

    [Fact]
    public void Each_rooms_floor_on_no_slab_is_sent_so_no_route_walks_over_it()
    {
        static double Area(JsonObject room) => room["floor_unconfirmed"]!.AsArray()
            .Sum(o => PlanGeometry.Area(o!.AsArray().Select(p => new P2(p![0]!.GetValue<double>(), p[1]!.GetValue<double>())).ToList()));
        // the slab under the whole story: none of any room's floor
        var floor = new FakeFloor();
        var read = InteriorReader.Read(floor.Model());
        foreach (var id in new[] { "A", "B", "C", "L", "S" })
            Assert.Empty(Room(read, id)["floor_unconfirmed"]!.AsArray());

        // an opening in the slab under office A (x 5 to 8, y 2 to 4): its 6 sq ft is sent, the floor elevation not
        floor = new FakeFloor();
        var i = floor.RoomIndex("A");
        SurfaceRecord Holed(double z, int up)
        {
            List<(double X, double Y)> outer = [(-1, -1), (41, -1), (41, 27), (-1, 27)], hole = [(5, 2), (8, 2), (8, 4), (5, 4)];
            LoopCurve L((double X, double Y) q) => new(floor.Fake.Place(q.X, q.Y, z), true);
            return new SurfaceRecord(true, floor.Fake.Place(0, 0, up) - floor.Fake.Place(0, 0, 0),
                [outer.Select(L).ToList(), Enumerable.Reverse(hole).Select(L).ToList()],
                [.. outer.Select(q => floor.Fake.Place(q.X, q.Y, z)), .. hole.Select(q => floor.Fake.Place(q.X, q.Y, z))]);
        }
        floor.Rooms[i] = floor.Rooms[i] with { Under = [new NearbyElement("slab", "OST_Floors", "Floor", Faces: [Holed(0, 1), Holed(-1, -1)])] };
        read = InteriorReader.Read(floor.Model());
        Assert.Equal(6.0, Area(Room(read, "A")), 6);
        Assert.Contains("no slab top was found under part of its floor", FakeFloor.Note(read, "A", "floor_elevation"));   // #418's words
        var xs = Room(read, "A")["floor_unconfirmed"]!.AsArray().SelectMany(o => o!.AsArray()).Select(p => p![0]!.GetValue<double>()).ToList();
        Assert.True(xs.Min() >= 5 - 1e-9 && xs.Max() <= 8 + 1e-9);

        // no slab found under it, or one whose geometry can't be read: the whole floor
        floor = new FakeFloor();
        floor.Rooms[i] = floor.Rooms[i] with { Under = [] };
        read = InteriorReader.Read(floor.Model());
        Assert.Equal(PlanGeometry.Area(Room(read, "A")["floor"]!.AsArray().Select(p => new P2(p![0]!.GetValue<double>(), p[1]!.GetValue<double>())).ToList()),
                     Area(Room(read, "A")), 6);
        floor = new FakeFloor();
        floor.Rooms[i] = floor.Rooms[i] with { Under = [new NearbyElement("slab", "OST_Floors", "Floor", GeometryFailed: true)] };
        read = InteriorReader.Read(floor.Model());
        Assert.Single(Room(read, "A")["floor_unconfirmed"]!.AsArray());
    }

    [Fact]
    public void Every_outline_of_a_face_is_a_footprint_never_its_largest_alone()
    {
        // a counter whose top and bottom Revit gives as one face of two outlines (a top cut in two by a gap, x 10 to 12
        // and 14 to 15): both stand in a route's way (the smaller was lost: floor a route crossed where something stands);
        // and a ring-shaped one (x 10 to 14, y 5 to 8, a hole 11 to 13 by 6 to 6.5): its outline whole, never the hole
        var floor = new FakeFloor();
        SurfaceRecord Face(double z, int up, params List<(double X, double Y)>[] loops) =>
            new(true, floor.Fake.Place(0, 0, up) - floor.Fake.Place(0, 0, 0),
                loops.Select(l => l.Select(q => new LoopCurve(floor.Fake.Place(q.X, q.Y, z), true)).ToList()).ToList(),
                loops.SelectMany(l => l.Select(q => floor.Fake.Place(q.X, q.Y, z))).ToList());
        List<(double X, double Y)> a = [(10, 1), (12, 1), (12, 2), (10, 2)], b = [(14, 1), (15, 1), (15, 2), (14, 2)];
        // the hole pinched where its two halves meet (12, 6.25), not a simple outline: within the ring, it adds nothing,
        // so it never refuses the room (review round 1); 6 in high, too small to stand in (round 3)
        List<(double X, double Y)> ring = [(10, 5), (14, 5), (14, 8), (10, 8)], hole = [(11, 6), (11, 6.5), (12, 6.25), (13, 6.5), (13, 6), (12, 6.25)];
        floor.AddOver("A", new NearbyElement("two", "OST_Casework", "Counter", Faces: [Face(3, 1, a, b), Face(0, -1, a, b)])
        {
            Banded = [Face(3, 1, a, b), Face(InteriorReader.Sixteenth, -1, a, b)],
        });
        floor.AddOver("A", new NearbyElement("ring", "OST_Casework", "Ring counter", Faces: [Face(3, 1, ring, hole), Face(0, -1, ring, hole)])
        {
            Banded = [Face(3, 1, ring, hole), Face(InteriorReader.Sixteenth, -1, ring, hole)],
        });
        var outlines = Room(InteriorReader.Read(floor.Model()), "A")["obstructions"]!.AsArray()
            .Select(o => o!["outline"]!.AsArray().Select(p => (p![0]!.GetValue<double>(), p[1]!.GetValue<double>())).ToList()).ToList();
        Assert.Equal(4, outlines.Count);                                                    // the desk, the two pieces, the ring
        Assert.Contains(outlines, o => o.Contains((15.0, 2.0)));                            // the smaller piece
        Assert.Contains(outlines, o => o.Contains((12.0, 2.0)));
        Assert.Contains(outlines, o => o.Contains((14.0, 8.0)));
        Assert.DoesNotContain(outlines, o => o.Contains((13.0, 6.5)));                      // no hole as a footprint

        // review round 2: a loop given twice is one footprint, never none; and a piece in a U-shaped one's notch, each
        // of its corners on the U's edges (x 16 to 19, y 1 to 4, its notch 17 to 18 by 2 to 4 holding a square 17 to 18
        // by 2 to 3), is its own footprint, never taken for a hole
        floor = new FakeFloor();
        List<(double X, double Y)> twice = [(10, 1), (12, 1), (12, 2), (10, 2)];
        List<(double X, double Y)> u = [(16, 1), (19, 1), (19, 4), (18, 4), (18, 2), (17, 2), (17, 4), (16, 4)], notch = [(17, 2), (18, 2), (18, 3), (17, 3)];
        floor.AddOver("A", new NearbyElement("dup", "OST_Casework", "Counter", Faces: [Face(3, 1, twice, twice)]) { Banded = [Face(3, 1, twice, twice), floor.Leg(10, 1, 3)] });
        floor.AddOver("A", new NearbyElement("u", "OST_Casework", "U counter", Faces: [Face(3, 1, u, notch)]) { Banded = [Face(3, 1, u, notch), floor.Leg(16, 1, 3)] });
        outlines = Room(InteriorReader.Read(floor.Model()), "A")["obstructions"]!.AsArray()
            .Select(o => o!["outline"]!.AsArray().Select(p => (p![0]!.GetValue<double>(), p[1]!.GetValue<double>())).ToList()).ToList();
        Assert.Equal(4, outlines.Count);                                                    // the desk, the counter, the U, the square
        Assert.Contains(outlines, o => o.Contains((12.0, 2.0)));
        Assert.Contains(outlines, o => o.Contains((17.0, 3.0)) && o.Contains((18.0, 3.0)));

        // review round 3: a hole a person may stand in, 24 in both ways (a ring counter's inside, 2 by 2 ft, staff standing in it) may be
        // floor it shuts in: the room's obstructions are refused; a grommet (3 in) is filled
        floor = new FakeFloor();
        List<(double X, double Y)> big = [(10, 4), (15, 4), (15, 8), (10, 8)], inside = [(11, 5), (11, 7), (13, 7), (13, 5)], grommet = [(11, 5), (11, 5.25), (11.25, 5.25), (11.25, 5)];
        floor.AddOver("A", new NearbyElement("ring", "OST_Casework", "Ring counter", Faces: [Face(3, 1, big, inside)]) { Banded = [Face(3, 1, big, inside)] });
        Assert.Contains("has a hole a person may stand in", FakeFloor.Note(InteriorReader.Read(floor.Model()), "A", "obstructions"));
        floor = new FakeFloor();
        floor.AddOver("A", new NearbyElement("desk2", "OST_Furniture", "Desk", Faces: [Face(2.5, 1, big, grommet)]) { Banded = [Face(2.5, 1, big, grommet), floor.Leg(10, 4, 2.5)] });
        Assert.Equal(2, Room(InteriorReader.Read(floor.Model()), "A")["obstructions"]!.AsArray().Count);
        // a sink cutout 23 in by 3 ft, under 24 in one way: no one stands in it, filled (the line is 24 in, its skeptic)
        floor = new FakeFloor();
        List<(double X, double Y)> cutout = [(11, 4.5), (11, 7.5), (11 + 23.0 / 12, 7.5), (11 + 23.0 / 12, 4.5)];
        floor.AddOver("A", new NearbyElement("top", "OST_Casework", "Counter top", Faces: [Face(3, 1, big, cutout)]) { Banded = [Face(3, 1, big, cutout), floor.Leg(10, 4, 3)] });
        Assert.Equal(2, Room(InteriorReader.Read(floor.Model()), "A")["obstructions"]!.AsArray().Count);
        // review round 4: a round one (its top's edges arcs, read as its points' hull) refuses the same way
        floor = new FakeFloor();
        var round = Face(3, 1, big, inside);
        round = round with { Loops = round.Loops.Select(l => l.Select(c => c with { IsLine = false }).ToList()).ToList() };
        floor.AddOver("A", new NearbyElement("round", "OST_Casework", "Round desk", Faces: [round]) { Banded = [round] });
        Assert.Contains("has a hole with a curved edge", FakeFloor.Note(InteriorReader.Read(floor.Model()), "A", "obstructions"));
        // its skeptic: a round ring as Revit draws circles, each of two half arcs (two points a loop): refused the same way
        floor = new FakeFloor();
        LoopCurve Arc(double x, double y) => new(floor.Fake.Place(x, y, 3), false);
        var halves = new SurfaceRecord(true, floor.Fake.Place(0, 0, 1) - floor.Fake.Place(0, 0, 0),
            [[Arc(10, 6), Arc(14, 6)], [Arc(11, 6), Arc(13, 6)]], [floor.Fake.Place(10, 6, 3), floor.Fake.Place(14, 6, 3), floor.Fake.Place(11, 6, 3), floor.Fake.Place(13, 6, 3)]);
        floor.AddOver("A", new NearbyElement("halves", "OST_Casework", "Round desk", Faces: [halves]) { Banded = [halves] });
        Assert.Contains("has a hole with a curved edge", FakeFloor.Note(InteriorReader.Read(floor.Model()), "A", "obstructions"));
        // its second skeptic: a counter with a basin (the rim's top open 2 by 2 ft, the basin's floor a face of its own
        // under the opening) shuts no floor in: read
        floor = new FakeFloor();
        var rim = Face(3, 1, big, inside);
        var basin = Face(2, 1, inside);
        floor.AddOver("A", new NearbyElement("sink", "OST_Casework", "Counter with sink", Faces: [rim, basin]) { Banded = [rim, basin, floor.Leg(10, 4, 2)] });
        Assert.Equal(3, Room(InteriorReader.Read(floor.Model()), "A")["obstructions"]!.AsArray().Count);   // the desk, the rim, the basin
        // the third skeptic: a square ring with a rounded C-shaped shelf over three of its sides (its hull reaching over
        // the ring's inside): the shelf covers nothing exactly, the ring still refuses; and a round hole of one closed arc
        floor = new FakeFloor();
        var top = Face(2.5, 1, big, inside);
        var shelf = Face(3.5, 1, [(10, 4), (15, 4), (15, 8), (10, 8), (10, 7), (14, 7), (14, 5), (10, 5)]);
        shelf = shelf with { Loops = [shelf.Loops[0].Select((c, i) => i == 1 ? c with { IsLine = false } : c).ToList()] };
        floor.AddOver("A", new NearbyElement("ringc", "OST_Casework", "Ring counter", Faces: [top, shelf]) { Banded = [top, shelf] });
        Assert.Contains("has a hole a person may stand in", FakeFloor.Note(InteriorReader.Read(floor.Model()), "A", "obstructions"));
        floor = new FakeFloor();
        var one = new SurfaceRecord(true, floor.Fake.Place(0, 0, 1) - floor.Fake.Place(0, 0, 0),
            [big.Select(q => new LoopCurve(floor.Fake.Place(q.X, q.Y, 3), true)).ToList(), [Arc(12, 6)]],
            [.. big.Select(q => floor.Fake.Place(q.X, q.Y, 3)), floor.Fake.Place(12, 6, 3)]);
        floor.AddOver("A", new NearbyElement("one", "OST_Casework", "Counter", Faces: [one]) { Banded = [one] });
        Assert.Contains("whose size isn't read", FakeFloor.Note(InteriorReader.Read(floor.Model()), "A", "obstructions"));
        // the confirming skeptic: a round desk whose outer circle is a 350 degree arc and a 10 degree one (its two starts
        // close together, (15.5, 6) and (15.454, 5.479)), round a straight 2 by 2 ft staff well: refused
        floor = new FakeFloor();
        LoopCurve Line(double x, double y) => new(floor.Fake.Place(x, y, 3), true);
        var longArc = new SurfaceRecord(true, floor.Fake.Place(0, 0, 1) - floor.Fake.Place(0, 0, 0),
            [[Arc(15.5, 6), Arc(15.454, 5.479)], [Line(11.5, 5), Line(11.5, 7), Line(13.5, 7), Line(13.5, 5)]],
            [floor.Fake.Place(15.5, 6, 3), floor.Fake.Place(15.454, 5.479, 3), floor.Fake.Place(11.5, 5, 3), floor.Fake.Place(11.5, 7, 3), floor.Fake.Place(13.5, 7, 3), floor.Fake.Place(13.5, 5, 3)]);
        floor.AddOver("A", new NearbyElement("round6", "OST_Casework", "Round desk", Faces: [longArc]) { Banded = [longArc] });
        Assert.Contains("has a hole with a curved edge", FakeFloor.Note(InteriorReader.Read(floor.Model()), "A", "obstructions"));
        // a desk with a round grommet (3 in, two half arcs): its size isn't read from its arcs' starts, so until the add-in
        // sends points along arcs it refuses too (the cautious side)
        floor = new FakeFloor();
        var grommeted = new SurfaceRecord(true, floor.Fake.Place(0, 0, 1) - floor.Fake.Place(0, 0, 0),
            [big.Select(q => new LoopCurve(floor.Fake.Place(q.X, q.Y, 2.5), true)).ToList(), [Arc(11, 5), Arc(11.25, 5)]],
            [.. big.Select(q => floor.Fake.Place(q.X, q.Y, 2.5)), floor.Fake.Place(11, 5, 2.5), floor.Fake.Place(11.25, 5, 2.5)]);
        floor.AddOver("A", new NearbyElement("desk3", "OST_Furniture", "Desk", Faces: [grommeted]) { Banded = [grommeted] });
        Assert.Contains("has a hole with a curved edge", FakeFloor.Note(InteriorReader.Read(floor.Model()), "A", "obstructions"));

        // the fourth skeptic: a straight-edged ledge a C whose arms hold the hole's corners while its channel (x 10 to
        // 12.5, y 5.25 to 6.75) runs into the hole: it doesn't hold the whole hole, refused; and a face of two big holes,
        // one covered by a shelf inside it, the other a staff well: refused
        floor = new FakeFloor();
        var work = Face(2.5, 1, big, inside);
        var ledge = Face(3.5, 1, [(10, 4), (15, 4), (15, 8), (10, 8), (10, 6.75), (12.5, 6.75), (12.5, 5.25), (10, 5.25)]);
        floor.AddOver("A", new NearbyElement("cashier", "OST_Casework", "Cashier desk", Faces: [work, ledge]) { Banded = [work, ledge] });
        Assert.Contains("has a hole a person may stand in", FakeFloor.Note(InteriorReader.Read(floor.Model()), "A", "obstructions"));
        floor = new FakeFloor();
        List<(double X, double Y)> wide = [(1, 0.5), (19, 0.5), (19, 9), (1, 9)], cubby = [(2, 1), (2, 3), (4, 3), (4, 1)], well = [(8, 5), (8, 8), (12, 8), (12, 5)];
        var both = Face(3, 1, wide, cubby, well);
        var inCubby = Face(2, 1, cubby);
        floor.AddOver("A", new NearbyElement("two-holes", "OST_Casework", "Counter", Faces: [both, inCubby]) { Banded = [both, inCubby] });
        Assert.Contains("has a hole a person may stand in", FakeFloor.Note(InteriorReader.Read(floor.Model()), "A", "obstructions"));
    }

    [Fact]
    public void A_curved_edge_sent_with_points_along_it_is_read_exactly()
    {
        // the arc-points PR: a curve's points along it (an inch apart) make a round face's outline exact, so its holes are
        // judged as a straight face's are, and its own outline isn't its hull (a real desk's curved side faces are still
        // read by their hulls, which cover a C's inside: a known gap, seen live on the twelve-unit's half ring)
        var floor = new FakeFloor();
        List<LoopCurve> Arc(double cx, double cy, double r, double z, double a0, double a1, bool reverse = false)
        {
            var n = (int)Math.Ceiling(r * Math.Abs(a1 - a0) * 12);
            var ts = Enumerable.Range(0, n).Select(i => a0 + (a1 - a0) * i / n).ToList();
            if (reverse)
                ts = ts.Select(t => a0 + a1 - t).ToList();
            Xyz At(double t) => floor.Fake.Place(cx + r * Math.Cos(t), cy + r * Math.Sin(t), z);
            return [new(At(ts[0]), false, ts.Skip(1).Select(At).ToList())];
        }
        List<LoopCurve> Circle(double cx, double cy, double r, double z, bool reverse = false) =>
            reverse ? [.. Arc(cx, cy, r, z, Math.PI, 2 * Math.PI, true), .. Arc(cx, cy, r, z, 0, Math.PI, true)]
                    : [.. Arc(cx, cy, r, z, 0, Math.PI), .. Arc(cx, cy, r, z, Math.PI, 2 * Math.PI)];
        SurfaceRecord Top(double z, params List<LoopCurve>[] loops) =>
            new(true, floor.Fake.Place(0, 0, 1) - floor.Fake.Place(0, 0, 0), loops.ToList(),
                loops.SelectMany(l => l.SelectMany(c => c.Along is { } along ? along.Prepend(c.Start) : new[] { c.Start })).ToList());

        // a round desk, 5 ft across, its inside 3 ft across: a person may stand there, refused
        var ring = Top(3, Circle(12, 5, 2.5, 3), Circle(12, 5, 1.5, 3, reverse: true));
        floor.AddOver("A", new NearbyElement("ring", "OST_Casework", "Round desk", Faces: [ring]) { Banded = [ring] });
        Assert.Contains("has a hole a person may stand in", FakeFloor.Note(InteriorReader.Read(floor.Model()), "A", "obstructions"));

        // its review: a hole exactly 24 in across, its arcs starting 30 degrees round (no point at its widest): its points
        // lie within the curve, so it is judged 1/8 in larger, and refuses
        floor = new FakeFloor();
        List<LoopCurve> Turned(double cx, double cy, double r, double z) =>
            [.. Arc(cx, cy, r, z, Math.PI / 6 + Math.PI, Math.PI / 6, true), .. Arc(cx, cy, r, z, Math.PI / 6 + 2 * Math.PI, Math.PI / 6 + Math.PI, true)];
        var exact = Top(3, Circle(12, 5, 2.5, 3), Turned(12, 5, 1, 3));
        floor.AddOver("A", new NearbyElement("ring24", "OST_Casework", "Round desk", Faces: [exact]) { Banded = [exact] });
        Assert.Contains("has a hole a person may stand in", FakeFloor.Note(InteriorReader.Read(floor.Model()), "A", "obstructions"));

        // a round grommet 3 in across in a round table 4 ft across: filled
        floor = new FakeFloor();
        var table = Top(2.5, Circle(12, 5, 2, 2.5), Circle(12, 5, 0.125, 2.5, reverse: true));
        floor.AddOver("A", new NearbyElement("table", "OST_Furniture", "Table", Faces: [table]) { Banded = [table, floor.Leg(12, 5, 2.5)] });
        Assert.Equal(2, Room(InteriorReader.Read(floor.Model()), "A")["obstructions"]!.AsArray().Count);

        // half a ring's flat top (outer 2.5 ft, inner 1.5 ft): its own outline, never the half disc a hull would fill
        floor = new FakeFloor();
        List<LoopCurve> half = [.. Arc(12, 5, 2.5, 3, 0, Math.PI), new(floor.Fake.Place(9.5, 5, 3), true), .. Arc(12, 5, 1.5, 3, Math.PI, 0), new(floor.Fake.Place(13.5, 5, 3), true)];
        var halfTop = Top(3, half);
        floor.AddOver("A", new NearbyElement("half", "OST_Casework", "Half desk", Faces: [halfTop]) { Banded = [halfTop, floor.Leg(12, 7, 3)] });
        var outline = Room(InteriorReader.Read(floor.Model()), "A")["obstructions"]!.AsArray()
            .Select(o => o!["outline"]!.AsArray().Select(p => new P2(p![0]!.GetValue<double>(), p[1]!.GetValue<double>())).ToList())
            .Single(o => o.Min(p => p.X) > 9);                                            // the half ring's, the desk's beside it
        Assert.Equal(Math.PI * (2.5 * 2.5 - 1.5 * 1.5) / 2, PlanGeometry.Area(outline), 1);   // 6.28 sq ft, not the 9.8 of a half disc
    }

    [Fact]
    public void The_overlay_union_holds_overlapping_folded_and_staggered_triangles()
    {
        // the union PR: Revit's triangles of a real face may overlap in plan (a tube's top over its underside), meet a
        // corner to an edge, or stand staggered (a curved side triangulated with its rows offset: live, both an
        // elliptical desk's side and a bent-tube chair failed an edge-pairing union); the overlay's area is the union's
        static double Net((List<List<P2>> Outers, List<List<P2>> Holes)? u) =>
            u!.Value.Outers.Sum(PlanGeometry.Area) - u.Value.Holes.Sum(PlanGeometry.Area);
        P2[] T(double ax, double ay, double bx, double by, double cx, double cy) => [new(ax, ay), new(bx, by), new(cx, cy)];
        // two squares' triangles overlapping by a quarter, far from the origin (survey coordinates)
        const double o = 100000;
        var two = new List<P2[]> { T(o, o, o + 2, o, o + 2, o + 2), T(o, o, o + 2, o + 2, o, o + 2), T(o + 1, o + 1, o + 3, o + 1, o + 3, o + 3), T(o + 1, o + 1, o + 3, o + 3, o + 1, o + 3) };
        Assert.Equal(7, Net(RouteReader.Overlay(two)), 9);
        // a corner of one triangle on another's edge (a T-junction): an L of area 3
        var tee = new List<P2[]> { T(0, 0, 2, 0, 2, 1), T(0, 0, 2, 1, 0, 1), T(0, 1, 1, 1, 1, 2), T(0, 1, 1, 2, 0, 2) };
        var u = RouteReader.Overlay(tee);
        Assert.Equal(3, Net(u), 9);
        Assert.Single(u!.Value.Outers);
        // a ring with a hole 1 ft across, and a triangle in the hole: the hole kept, less the triangle
        var ring = new List<P2[]>();
        for (var i = 0; i < 4; i++)
        {
            var (a0, a1) = (Math.PI / 2 * i, Math.PI / 2 * (i + 1));
            P2 P(double r, double a) => new(r * Math.Cos(a), r * Math.Sin(a));
            ring.Add([P(2, a0), P(2, a1), P(0.5, a1)]);
            ring.Add([P(2, a0), P(0.5, a1), P(0.5, a0)]);
        }
        u = RouteReader.Overlay(ring);
        Assert.Single(u!.Value.Holes);
        Assert.Equal(8 - 0.5, Net(u), 9);                                            // squares of half diagonals 2 and 0.5
        ring.Add(T(-0.1, -0.1, 0.1, -0.1, 0, 0.1));
        Assert.Equal(8 - 0.5 + 0.02, Net(RouteReader.Overlay(ring)), 9);
        // a staggered strip: a curve's two rows of corners offset half a step, its triangles zig-zagging both ways
        var strip = new List<P2[]>();
        for (var i = 0; i < 10; i++)
        {
            strip.Add(T(i, 0, i + 1, 0, i + 0.5, 0.01));
            strip.Add(T(i + 0.5, 0.01, i + 1, 0, i + 1.5, 0.01));
        }
        Assert.NotNull(RouteReader.Overlay(strip));
        Assert.Equal(20 * 0.01 / 2, Net(RouteReader.Overlay(strip)), 9);
        // two squares touching at one corner: two simple outlines, never one passing the corner twice (its skeptic)
        var pinch = new List<P2[]> { T(0, 0, 1, 0, 1, 1), T(0, 0, 1, 1, 0, 1), T(1, 1, 2, 1, 2, 2), T(1, 1, 2, 2, 1, 2) };
        u = RouteReader.Overlay(pinch);
        Assert.Equal(2, u!.Value.Outers.Count);
        Assert.All(u.Value.Outers, l => Assert.True(PlanGeometry.IsSimple(l)));
        // a corner a hair (4e-6 ft: Revit's single precision, live on a bent-tube chair) off the edge it meets, at
        // survey coordinates: one L, never refused
        var hair = new List<P2[]> { T(o, o, o + 2, o, o + 2, o + 1), T(o, o, o + 2, o + 1, o, o + 1), T(o, o + 1 + 4e-6, o + 1, o + 1 + 4e-6, o + 1, o + 2), T(o, o + 1 + 4e-6, o + 1, o + 2, o, o + 2) };
        u = RouteReader.Overlay(hair);
        Assert.NotNull(u);
        Assert.Equal(3, Net(u), 4);
        // a tube lying along x (2 ft long, 0.1 ft across) seen from above: its top's and underside's triangles over the same
        // strip, and its sides seen edge on, slivers a millionth of a foot across (live: a bent-tube chair's faces): the strip
        var tube = new List<P2[]>();
        for (var i = 0; i < 8; i++)
        {
            double x0 = 0.25 * i, x1 = 0.25 * (i + 1);
            tube.Add(T(x0, 0, x1, 0, x1, 0.1));
            tube.Add(T(x0, 0, x1, 0.1, x0, 0.1));
            tube.Add(T(x0, 0.05, x1, 0, x1, 0.1));                                  // the underside, its corners elsewhere
            tube.Add(T(x0, 0, x1, -3e-5, x1, 0));                                   // a side, nearly edge on (thin, kept)
            tube.Add(T(x0, 0.1, x1, 0.1, x0, 0.1 + 1e-6));                          // the other, edge on (a sliver, dropped)
        }
        u = RouteReader.Overlay(tube);
        Assert.NotNull(u);
        Assert.Equal(0.2 + 8 * 0.25 * 3e-5 / 2, Net(u), 9);
    }

    [Fact]
    public void A_curved_face_read_by_its_triangles_union_keeps_its_holes_and_both_turns()
    {
        // the union PR: a face whose hull would hide floor is read by its triangles' union; its holes judged as a flat
        // face's (24 in or more refuses, by its corners on the curve and an allowance of its longest edge), and its
        // triangles turning both ways in plan each kept
        FakeFloor floor = null!;
        Xyz At(double x, double y, double z) => floor.Fake.Place(x, y, z);
        InteriorReadResult Read(Func<List<SurfaceRecord>> faces)
        {
            floor = new FakeFloor();
            var list = faces();
            floor.AddOver("A", new NearbyElement("bench", "OST_Furniture", "Ring bench", Faces: list) { Banded = [.. list, floor.Leg(12, 7, 1.5)] });
            return InteriorReader.Read(floor.Model());
        }
        bool Covered(InteriorReadResult r, double x, double y) =>
            Room(r, "A")["obstructions"]!.AsArray().Any(o =>
            {
                var ring = o!["outline"]!.AsArray().Select(p => new P2(p![0]!.GetValue<double>(), p[1]!.GetValue<double>())).ToList();
                var inside = false;
                for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
                    if ((ring[i].Y > y) != (ring[j].Y > y) && x < (ring[j].X - ring[i].X) * (y - ring[i].Y) / (ring[j].Y - ring[i].Y) + ring[i].X)
                        inside = !inside;
                return inside;
            });
        // a ring bench's dished seat round (12, 5): a sloping ring from the hole's edge (radius inner, 1.5 ft up) to 2.5 ft
        // out (1.6 ft up), in steps round
        SurfaceRecord Seat(double inner, int steps, double turn = 0)
        {
            var outer = Enumerable.Range(0, steps).Select(i => At(12 + 2.5 * Math.Cos(2 * Math.PI * i / steps), 5 + 2.5 * Math.Sin(2 * Math.PI * i / steps), 1.6)).ToArray();
            var hole = Enumerable.Range(0, steps).Select(i => At(12 + inner * Math.Cos(2 * Math.PI * i / steps + turn), 5 + inner * Math.Sin(2 * Math.PI * i / steps + turn), 1.5)).ToArray();
            var tris = Enumerable.Range(0, steps).SelectMany(i => new[]
            {
                new[] { outer[i], outer[(i + 1) % steps], hole[(i + 1) % steps] },
                new[] { outer[i], hole[(i + 1) % steps], hole[i] },
            }).ToList();
            return new SurfaceRecord(false, new Xyz(0, 0, 0), [], [.. outer, .. hole], tris);
        }
        // a hole 3 ft across: a person may stand in it: refused
        Assert.Contains("has a hole a person may stand in", FakeFloor.Note(Read(() => [Seat(1.5, 48)]), "A", "obstructions"));
        // a hole 24.1 in across in 16 steps, turned half a step: its corners read 23.6 in across, judged larger by its
        // longest edge: refused
        Assert.Contains("has a hole a person may stand in", FakeFloor.Note(Read(() => [Seat(24.1 / 24, 16, Math.PI / 16)]), "A", "obstructions"));
        // the 3 ft hole with a second, separate piece of the same face beside it (a strip 1 ft off): the hole judged within
        // the outline round it, never the strip's (its skeptic: judged against the strip it isn't a hole, and was filled)
        SurfaceRecord SeatAndStrip()
        {
            var seat = Seat(1.5, 48);
            Xyz[] Tri(double ax, double ay, double bx, double by, double cx, double cy) => [At(ax, ay, 1.6), At(bx, by, 1.55), At(cx, cy, 1.5)];
            List<Xyz[]> tris = [.. seat.Triangles!, Tri(15.5, 3, 16.5, 3, 16.5, 7), Tri(15.5, 3, 16.5, 7, 15.5, 7)];
            return seat with { Points = [.. seat.Points, .. tris.Skip(seat.Triangles!.Count).SelectMany(t => t)], Triangles = tris };
        }
        Assert.Contains("has a hole a person may stand in", FakeFloor.Note(Read(() => [SeatAndStrip()]), "A", "obstructions"));
        // a hole 12 in across: filled, the bench read
        var read = Read(() => [Seat(0.5, 48)]);
        Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
        Assert.True(Covered(read, 12, 5));
        // a face turning both ways in plan: a strip round the inside of a half circle (radius 1.4 to 1.5 ft) one way, a
        // strip round its outside (2.6 to 2.7 ft) the other: both kept, the floor between them free
        SurfaceRecord Both()
        {
            List<Xyz[]> Strip(double r0, double r1, double z0, double z1, bool flip) =>
                Enumerable.Range(0, 24).SelectMany(i =>
                {
                    Xyz P(double r, int k, double z) => At(12 + r * Math.Cos(Math.PI * k / 24), 4 + r * Math.Sin(Math.PI * k / 24), z);
                    Xyz[] a = [P(r1, i, z1), P(r0, i, z0), P(r0, i + 1, z0)], b = [P(r1, i, z1), P(r0, i + 1, z0), P(r1, i + 1, z1)];
                    return flip ? new[] { Enumerable.Reverse(a).ToArray(), Enumerable.Reverse(b).ToArray() } : new[] { a, b };
                }).ToList();
            List<Xyz[]> tris = [.. Strip(1.4, 1.5, 2.9, 3, false), .. Strip(2.6, 2.7, 2.9, 3, true)];
            return new SurfaceRecord(false, new Xyz(0, 0, 0), [], tris.SelectMany(t => t).ToList(), tris);
        }
        read = Read(() => [Both()]);
        Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
        Assert.True(Covered(read, 12, 5.45));
        Assert.True(Covered(read, 12, 6.65));
        Assert.False(Covered(read, 12, 4.75));
        Assert.False(Covered(read, 12, 6.0));
    }

    [Fact]
    public void A_ring_with_curves_not_read_exactly_is_read_by_its_triangles_its_hole_judged()
    {
        // Europa round 7 (the Bar): a bar stool's footrest, a flat ring whose circles aren't arcs Gordium reads exactly (an
        // imported family's curves: no points along them), sent with its triangles. Its hole was refused unread ("whose
        // size isn't read"), which left the Bar out of its story's routes. Now the ring's hull is checked against its
        // triangles: the hole is floor the hull covers, so the ring is read by its triangles' union, and the hole judged
        FakeFloor floor = null!;
        Xyz At(double x, double y, double z) => floor.Fake.Place(x, y, z);
        SurfaceRecord Ring(double outerR, double innerR, double z, bool up, bool triangles = true)
        {
            const int steps = 48;
            (double X, double Y) On(double r, int i) => (12 + r * Math.Cos(2 * Math.PI * i / steps), 5 + r * Math.Sin(2 * Math.PI * i / steps));
            // each circle two half curves, read by their starts alone (no points along them)
            List<LoopCurve> Circle(double r) => [new(At(12 + r, 5, z), false), new(At(12 - r, 5, z), false)];
            var tris = Enumerable.Range(0, steps).SelectMany(i => new[]
            {
                new[] { On(outerR, i), On(outerR, i + 1), On(innerR, i + 1) },
                new[] { On(outerR, i), On(innerR, i + 1), On(innerR, i) },
            }).Select(t => t.Select(q => At(q.X, q.Y, z)).ToArray()).ToList();
            var loops = new List<IReadOnlyList<LoopCurve>> { Circle(outerR), Circle(innerR) };
            return new SurfaceRecord(true, up ? At(0, 0, 1) - At(0, 0, 0) : At(0, 0, -1) - At(0, 0, 0), loops,
                                     loops.SelectMany(l => l.Select(c => c.Start)).ToList(), triangles ? tris : null);
        }
        InteriorReadResult Stool(Func<List<SurfaceRecord>> faces)
        {
            floor = new FakeFloor();
            var list = faces();
            floor.AddOver("A", new NearbyElement("stool", "OST_Furniture", "Bar stool", Faces: list) { Banded = [.. list, floor.Leg(12, 5, 0.9)] });
            return InteriorReader.Read(floor.Model());
        }
        bool Covered(InteriorReadResult r, double x, double y) =>
            Room(r, "A")["obstructions"]!.AsArray().Any(o =>
            {
                var ring = o!["outline"]!.AsArray().Select(p => new P2(p![0]!.GetValue<double>(), p[1]!.GetValue<double>())).ToList();
                var inside = false;
                for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
                    if ((ring[i].Y > y) != (ring[j].Y > y) && x < (ring[j].X - ring[i].X) * (y - ring[i].Y) / (ring[j].Y - ring[i].Y) + ring[i].X)
                        inside = !inside;
                return inside;
            });

        // a footrest ring 24 in across, its hole 14.4 in: read, the ring standing where it is, its small hole filled
        var read = Stool(() => [Ring(1.0, 0.6, 1.0, true), Ring(1.0, 0.6, 0.9, false)]);
        Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
        Assert.True(Covered(read, 12.8, 5));                                       // the ring itself
        Assert.True(Covered(read, 12, 5));                                         // its small hole, filled
        Assert.False(Covered(read, 13.2, 5));                                      // the floor beside it
        // a ring 4 ft across, its hole 33.6 in: floor a person may stand in, shut in by the ring: refused (only the
        // union's own hole can say so: an exact face's holes are judged before, and the ring has none read exactly)
        read = Stool(() => [Ring(2.0, 1.4, 1.0, true), Ring(2.0, 1.4, 0.9, false)]);
        Assert.Contains("has a hole a person may stand in", FakeFloor.Note(read, "A", "obstructions"));
        // the same ring under a square table top (exact, 4 ft across, over the whole ring): the hole is under the top,
        // floor nobody reaches but under the table: the ring's hull is kept, the hole filled, and the table read
        SurfaceRecord Top(double z)
        {
            List<(double X, double Y)> sq = [(10, 3), (14, 3), (14, 7), (10, 7)];
            return new SurfaceRecord(true, At(0, 0, 1) - At(0, 0, 0), [sq.Select(q => new LoopCurve(At(q.X, q.Y, z), true)).ToList()],
                                     sq.Select(q => At(q.X, q.Y, z)).ToList());
        }
        read = Stool(() => [Ring(2.0, 1.4, 1.0, true), Ring(2.0, 1.4, 0.9, false), Top(2.5)]);
        Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
        Assert.True(Covered(read, 12, 5));
        // with no triangles sent (a record read before them), the hole isn't read: refused as before
        read = Stool(() => [Ring(1.0, 0.6, 1.0, true, triangles: false), Ring(1.0, 0.6, 0.9, false, triangles: false)]);
        Assert.Contains("whose size isn't read", FakeFloor.Note(read, "A", "obstructions"));
    }

    [Fact]
    public void A_C_shaped_desks_inside_is_floor_never_hidden_under_a_hull()
    {
        // the curved-face PR (the coordinator, 2026-12-02): a C-shaped desk (half a ring, outer 2.5 ft, inner 1.5 ft,
        // 3 ft high, open to the south) whose inside, where staff stand, could be the room's most remote point. Its
        // curved sides' hulls covered that floor (seen live on the arc-points PR's half ring), so it was never sampled
        FakeFloor floor = null!;
        Xyz At(double x, double y, double z) => floor.Fake.Place(x, y, z);
        List<(double X, double Y)> ArcXy(double r, double a0, double a1)
        {
            var n = (int)Math.Ceiling(r * Math.Abs(a1 - a0) * 12);
            return Enumerable.Range(0, n + 1).Select(i => a0 + (a1 - a0) * i / n).Select(t => (12 + r * Math.Cos(t), 4 + r * Math.Sin(t))).ToList();
        }
        var outer = ArcXy(2.5, 0, Math.PI);
        var inner = ArcXy(1.5, Math.PI, 0);
        // the cap's loop: the outer arc, a line, the inner arc back, a line; sent with points along its arcs, or (a curve
        // not read exactly) without, then with the cap's triangles
        List<LoopCurve> Cap(double z, bool exact) =>
        [
            new(At(outer[0].X, outer[0].Y, z), false, exact ? outer.Skip(1).SkipLast(1).Select(p => At(p.X, p.Y, z)).ToList() : null),
            new(At(9.5, 4, z), true),
            new(At(inner[0].X, inner[0].Y, z), false, exact ? inner.Skip(1).SkipLast(1).Select(p => At(p.X, p.Y, z)).ToList() : null),
            new(At(13.5, 4, z), true),
        ];
        // the cap's triangles: quads between the two arcs, 60 steps round
        List<Xyz[]> CapTriangles(double z)
        {
            (double X, double Y) On(double r, int i) => (12 + r * Math.Cos(Math.PI * i / 60), 4 + r * Math.Sin(Math.PI * i / 60));
            return Enumerable.Range(0, 60).SelectMany(i => new[]
            {
                new[] { On(2.5, i), On(2.5, i + 1), On(1.5, i + 1) },
                new[] { On(2.5, i), On(1.5, i + 1), On(1.5, i) },
            }).Select(t => t.Select(q => At(q.X, q.Y, z)).ToArray()).ToList();
        }
        SurfaceRecord Flat(double z, bool up, bool exact)
        {
            var loop = Cap(z, exact);
            var normal = up ? At(0, 0, 1) - At(0, 0, 0) : At(0, 0, -1) - At(0, 0, 0);
            // the add-in's points: along an arc, points on it; for a curve not read exactly, its start alone
            var points = exact ? outer.Concat(inner).Select(p => At(p.X, p.Y, z)).ToList() : loop.Select(c => c.Start).ToList();
            return new SurfaceRecord(true, normal, [loop], points, exact ? null : CapTriangles(z));
        }
        // an upright curved side along an arc: its triangles between the arc at the floor and at 3 ft (its top corners a
        // hair off, as Revit's can be where a side is cut: the live check)
        SurfaceRecord Side(List<(double X, double Y)> arc, bool triangles = true, double hair = 0)
        {
            var tris = Enumerable.Range(0, arc.Count - 1).SelectMany(i => new[]
            {
                new[] { At(arc[i].X, arc[i].Y, 0), At(arc[i + 1].X, arc[i + 1].Y, 0), At(arc[i + 1].X + hair, arc[i + 1].Y, 3) },
                new[] { At(arc[i].X, arc[i].Y, 0), At(arc[i + 1].X + hair, arc[i + 1].Y, 3), At(arc[i].X + hair, arc[i].Y, 3) },
            }).ToList();
            return new SurfaceRecord(false, new Xyz(0, 0, 0), [], arc.SelectMany(p => new[] { At(p.X, p.Y, 0), At(p.X, p.Y, 3) }).ToList(),
                                     triangles ? tris : null);
        }
        bool Covered(InteriorReadResult r, double x, double y) =>
            Room(r, "A")["obstructions"]!.AsArray().Any(o =>
            {
                var ring = o!["outline"]!.AsArray().Select(p => new P2(p![0]!.GetValue<double>(), p[1]!.GetValue<double>())).ToList();
                var inside = false;
                for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
                    if ((ring[i].Y > y) != (ring[j].Y > y) && x < (ring[j].X - ring[i].X) * (y - ring[i].Y) / (ring[j].Y - ring[i].Y) + ring[i].X)
                        inside = !inside;
                return inside;
            });
        InteriorReadResult Desk(Func<List<SurfaceRecord>> faces)
        {
            floor = new FakeFloor();
            var list = faces();
            floor.AddOver("A", new NearbyElement("cdesk", "OST_Casework", "C desk", Faces: list) { Banded = [.. list, floor.Leg(12, 6.25, 3)] });
            return InteriorReader.Read(floor.Model());
        }

        // caps read exactly, sides upright: the desk's own outline; its inside is floor, sampled like any other
        var read = Desk(() => [Flat(3, true, true), Flat(0.1, false, true), Side(outer), Side(inner)]);
        Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
        Assert.True(Covered(read, 12, 6.25));                                       // the desk itself
        Assert.False(Covered(read, 12, 4.75));                                      // its inside
        Assert.False(Covered(read, 12, 5.25));
        read = Desk(() => [Flat(3, true, true), Flat(0.1, false, true), Side(outer, hair: 1e-8), Side(inner, hair: 1e-8)]);
        Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
        Assert.False(Covered(read, 12, 4.75));

        // caps whose curves aren't read exactly (no points along them): their hull would cover the inside, so they are
        // read by their triangles' union instead (the union PR; the curved-face PR refused): the inside is floor
        read = Desk(() => [Flat(3, true, false), Flat(0.1, false, false), Side(outer), Side(inner)]);
        Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
        Assert.True(Covered(read, 12, 6.25));
        Assert.False(Covered(read, 12, 4.75));

        // a curved face not upright (a rounded edge sloping down inside the C): its hull would cover the inside: its
        // triangles' union, a strip along the arc, instead
        var fillet = ArcXy(1.5, 0, Math.PI);
        SurfaceRecord Rounded()
        {
            var lower = fillet.Select(p => (X: 12 + (p.X - 12) * 1.4 / 1.5, Y: 4 + (p.Y - 4) * 1.4 / 1.5)).ToList();
            var tris = Enumerable.Range(0, fillet.Count - 1).SelectMany(i => new[]
            {
                new[] { At(fillet[i].X, fillet[i].Y, 3), At(lower[i].X, lower[i].Y, 2.9), At(lower[i + 1].X, lower[i + 1].Y, 2.9) },
                new[] { At(fillet[i].X, fillet[i].Y, 3), At(lower[i + 1].X, lower[i + 1].Y, 2.9), At(fillet[i + 1].X, fillet[i + 1].Y, 3) },
            }).ToList();
            return new SurfaceRecord(false, new Xyz(0, 0, 0), [], tris.SelectMany(t => t).ToList(), tris);
        }
        read = Desk(() => [Flat(3, true, true), Flat(0.1, false, true), Side(outer), Side(inner), Rounded()]);
        Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
        Assert.True(Covered(read, 12, 5.45));                                       // the rounded edge itself
        Assert.False(Covered(read, 12, 4.75));
        // the same edge folding over itself in plan (a second strip lying over the first, a hair along, turned the same
        // way, its corners never the first's): the overlay holds both, the inside floor
        SurfaceRecord Folded()
        {
            var r = Rounded();
            var again = r.Triangles!.Select(t => t.Select(q => q with { X = q.X + 0.01 }).ToArray()).ToList();
            List<Xyz[]> tris = [.. r.Triangles!, .. again];
            return new SurfaceRecord(false, new Xyz(0, 0, 0), [], tris.SelectMany(t => t).ToList(), tris);
        }
        read = Desk(() => [Flat(3, true, true), Flat(0.1, false, true), Side(outer), Side(inner), Folded()]);
        Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
        Assert.True(Covered(read, 12.01, 5.45));
        Assert.False(Covered(read, 12, 4.75));

        // a small curved fixture (a basin's bowl, a cone 9 in across): its hull holds nowhere a person stands: read
        SurfaceRecord Bowl()
        {
            var rim = ArcXy(0.375, 0, 2 * Math.PI).Select(p => (X: p.X + 4, Y: p.Y + 1)).ToList();
            var tris = Enumerable.Range(0, rim.Count - 1)
                .Select(i => new[] { At(16, 5, 2), At(rim[i].X, rim[i].Y, 2.5), At(rim[i + 1].X, rim[i + 1].Y, 2.5) }).ToList();
            return new SurfaceRecord(false, new Xyz(0, 0, 0), [], tris.SelectMany(t => t).ToList(), tris);
        }
        read = Desk(() => [Bowl()]);
        Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
        Assert.True(Covered(read, 16, 5));

        // an oval table (ellipse edges, 3 by 2 ft half axes, round (8, 5)): its curves' starts alone sent, its triangles
        // holding its bulges (its upright sides are left out, whose hulls held them before: the curved-face PR's skeptics)
        SurfaceRecord Oval(double z, bool up)
        {
            var rim = Enumerable.Range(0, 48).Select(i => (X: 8 + 3 * Math.Cos(Math.PI * i / 24), Y: 5 + 2 * Math.Sin(Math.PI * i / 24))).ToList();
            var tris = Enumerable.Range(0, 48).Select(i => new[] { At(8, 5, z), At(rim[i].X, rim[i].Y, z), At(rim[(i + 1) % 48].X, rim[(i + 1) % 48].Y, z) }).ToList();
            List<LoopCurve> loop = [new(At(11, 5, z), false), new(At(5, 5, z), false)];
            return new SurfaceRecord(true, up ? At(0, 0, 1) - At(0, 0, 0) : At(0, 0, -1) - At(0, 0, 0), [loop], loop.Select(c => c.Start).ToList(), tris);
        }
        SurfaceRecord OvalSide(bool front)
        {
            var rim = Enumerable.Range(0, 25).Select(i => (X: 8 + 3 * Math.Cos(Math.PI * i / 24 + (front ? Math.PI : 0)), Y: 5 + 2 * Math.Sin(Math.PI * i / 24 + (front ? Math.PI : 0)))).ToList();
            return Side(rim);
        }
        read = Desk(() => [Oval(2.5, true), Oval(0.1, false), OvalSide(true), OvalSide(false)]);
        Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
        Assert.True(Covered(read, 8, 6.9));                                         // its bulge, 2 ft out
        Assert.True(Covered(read, 10.9, 5));

        // caps whose outer edge is an arc sent with points and whose inner edge is a curve not read exactly (its start
        // alone): the arc's slivers are told per Revit triangle, never as the whole half disc between its ends, which
        // would hold the C's inside (review round 4): read by its triangles' union and its arc's slivers, the inside floor
        SurfaceRecord Mixed(double z, bool up)
        {
            List<LoopCurve> loop =
            [
                new(At(outer[0].X, outer[0].Y, z), false, outer.Skip(1).SkipLast(1).Select(p => At(p.X, p.Y, z)).ToList()),
                new(At(9.5, 4, z), true),
                new(At(inner[0].X, inner[0].Y, z), false),
                new(At(13.5, 4, z), true),
            ];
            return new SurfaceRecord(true, up ? At(0, 0, 1) - At(0, 0, 0) : At(0, 0, -1) - At(0, 0, 0), [loop],
                                     outer.Select(p => At(p.X, p.Y, z)).Concat(loop.Select(c => c.Start)).ToList(), CapTriangles(z));
        }
        read = Desk(() => [Mixed(3, true), Mixed(0.1, false), Side(outer), Side(inner)]);
        Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
        Assert.True(Covered(read, 12 + 2.4995 * Math.Cos(Math.PI / 120), 4 + 2.4995 * Math.Sin(Math.PI / 120)));   // past Revit's chord: a sliver
        Assert.False(Covered(read, 12, 4.75));

        // a desk whose top has a curve not read exactly and a bay 6 in deep in its front (2 ft wide): the bay is floor
        // its hull covers, however shallow (the route code samples all floor: its skeptics): read by its triangles' union
        SurfaceRecord Bay(double z, bool up, double depth = 0.5, double dy = 0, bool south = false)
        {
            // a block 6 by 2 ft with a bay 2 ft wide and depth deep in its north side (or, south, in its south side)
            double y0 = 3 + dy, y1 = 5 + dy;
            (double X, double Y)[] corner = south
                ? [(10, y0), (12, y0), (12, y0 + depth), (14, y0 + depth), (14, y0), (16, y0), (16, y1), (10, y1)]
                : [(10, y0), (16, y0), (16, y1), (14, y1), (14, y1 - depth), (12, y1 - depth), (12, y1), (10, y1)];
            List<LoopCurve> loop = corner.Select((q, i) => new LoopCurve(At(q.X, q.Y, z), i != 0)).ToList();
            Xyz[] T(double ax, double ay, double bx, double by, double cx, double cy) => [At(ax, ay, z), At(bx, by, z), At(cx, cy, z)];
            double b0 = south ? y0 + depth : y0, b1 = south ? y1 : y1 - depth, t0 = south ? y0 : y1 - depth, t1 = south ? y0 + depth : y1;
            // Revit's triangles meet corner to corner: the block in three, under the bay and the two arms
            (double X0, double X1, double Y0, double Y1)[] rects = [(10, 12, b0, b1), (12, 14, b0, b1), (14, 16, b0, b1), (10, 12, t0, t1), (14, 16, t0, t1)];
            var tris = rects.SelectMany(r => new[] { T(r.X0, r.Y0, r.X1, r.Y0, r.X1, r.Y1), T(r.X0, r.Y0, r.X1, r.Y1, r.X0, r.Y1) }).ToList();
            return new SurfaceRecord(true, up ? At(0, 0, 1) - At(0, 0, 0) : At(0, 0, -1) - At(0, 0, 0), [loop], loop.Select(c => c.Start).ToList(), tris);
        }
        read = Desk(() => [Bay(3, true), Bay(0.1, false)]);
        Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
        Assert.False(Covered(read, 13, 4.75));                                      // the bay
        Assert.True(Covered(read, 13, 4.25));
        // an inch deep: still floor a route may be measured from (review round 2: 1/8 in clear, never 12 in)
        read = Desk(() => [Bay(3, true, depth: 1.0 / 12), Bay(0.1, false, depth: 1.0 / 12)]);
        Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
        Assert.False(Covered(read, 13, 4.96));
        // the bay outside the room (the desk against the south wall, its bay in the wall): no floor of the room covered
        read = Desk(() => [Bay(3, true, dy: -3.5, south: true), Bay(0.1, false, dy: -3.5, south: true)]);
        Assert.Null(FakeFloor.Note(read, "A", "obstructions"));

        // a D-shaped table top (2 ft radius, round (12, 4)): its arc sent with points an inch apart, its straight back a
        // curve not read exactly, so read by its hull; Revit's triangles round the arc far coarser (8 steps). The hull
        // checked is the triangles' corners', which meet them: read, never refused for the arc's points standing
        // outside the triangles' chords (review round 2)
        SurfaceRecord D(double z, bool up)
        {
            var arc = ArcXy(2, 0, Math.PI);
            List<LoopCurve> loop = [new(At(14, 4, z), false, arc.Skip(1).SkipLast(1).Select(p => At(p.X, p.Y, z)).ToList()), new(At(10, 4, z), false)];
            var coarse = Enumerable.Range(0, 9).Select(i => (X: 12 + 2 * Math.Cos(Math.PI * i / 8), Y: 4 + 2 * Math.Sin(Math.PI * i / 8))).ToList();
            var tris = Enumerable.Range(0, 8).Select(i => new[] { At(12, 4, z), At(coarse[i].X, coarse[i].Y, z), At(coarse[i + 1].X, coarse[i + 1].Y, z) }).ToList();
            return new SurfaceRecord(true, up ? At(0, 0, 1) - At(0, 0, 0) : At(0, 0, -1) - At(0, 0, 0), [loop],
                                     arc.Select(p => At(p.X, p.Y, z)).Append(At(10, 4, z)).ToList(), tris);
        }
        read = Desk(() => [D(2.5, true), D(0.1, false)]);
        Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
        Assert.True(Covered(read, 12 + 1.99 * Math.Cos(Math.PI / 16), 4 + 1.99 * Math.Sin(Math.PI / 16)));   // the arc's own reach, past Revit's chord

        // a counter whose front is two shallow arcs bowing out (each 3 ft long, 3 in deep) meeting at a dip, Revit's
        // triangles one chord each, its back a curve not read exactly: the floor in the dip between the arcs' bulges is
        // under its hull but beyond its triangles' corners (review round 3: the whole hull checked): read by its triangles' union and its arcs' slivers
        SurfaceRecord Dip(double z, bool up)
        {
            const double r = 4.625;
            List<(double X, double Y)> Bow(double cx, double from, double to) =>
                Enumerable.Range(0, 33).Select(i => from + (to - from) * i / 32).Select(t => (cx + r * Math.Cos(t), -0.375 + r * Math.Sin(t))).ToList();
            double a0 = Math.Atan2(4.375, 1.5), a1 = Math.Atan2(4.375, -1.5);
            var (east, west) = (Bow(14.5, a0, a1), Bow(11.5, a0, a1));
            List<LoopCurve> loop =
            [
                new(At(10, 2, z), false), new(At(16, 2, z), true),
                new(At(16, 4, z), false, east.Skip(1).SkipLast(1).Select(p => At(p.X, p.Y, z)).ToList()),
                new(At(13, 4, z), false, west.Skip(1).SkipLast(1).Select(p => At(p.X, p.Y, z)).ToList()),
                new(At(10, 4, z), true),
            ];
            Xyz[] T(double ax, double ay, double bx, double by, double cx, double cy) => [At(ax, ay, z), At(bx, by, z), At(cx, cy, z)];
            List<Xyz[]> tris = [T(10, 2, 16, 2, 16, 4), T(10, 2, 16, 4, 13, 4), T(10, 2, 13, 4, 10, 4)];
            return new SurfaceRecord(true, up ? At(0, 0, 1) - At(0, 0, 0) : At(0, 0, -1) - At(0, 0, 0), [loop],
                                     loop.SelectMany(c => c.Along is { } a ? a.Prepend(c.Start) : new[] { c.Start }).ToList(), tris);
        }
        read = Desk(() => [Dip(3, true), Dip(0.1, false)]);
        Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
        Assert.False(Covered(read, 13, 4.15));                                      // the dip
        Assert.True(Covered(read, 14.5, 4.2));                                      // a bulge, past Revit's chord

        // a record read before (no triangles): its curved sides' hulls, as before
        read = Desk(() => [Flat(3, true, true), Flat(0.1, false, true), Side(outer, triangles: false), Side(inner, triangles: false)]);
        Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
        Assert.True(Covered(read, 12, 5.25));
    }

    [Fact]
    public void A_piece_crossing_the_floor_or_drawn_in_2D_alone_is_never_dropped()
    {
        // review round 1, P0: a wall standing in the room from 1 ft under its floor to 10 ft up has no flat face in the
        // band: its footprint still stands in the way
        var floor = new FakeFloor();
        floor.AddOver("A", new NearbyElement("wall-in", "OST_Walls", "Partition", Faces: floor.Prism([(8, 5), (14, 5), (14, 6), (8, 6)], -1, 10)));
        var i = floor.RoomIndex("A");
        floor.Rooms[i] = floor.Rooms[i] with { Inside = [new NearbyElement("wall-in", "OST_Walls", "Partition")] };
        var obstructions = Room(InteriorReader.Read(floor.Model()), "A")["obstructions"]!.AsArray();
        Assert.Contains(obstructions, o => o!["outline"]!.AsArray().Any(p => p![0]!.GetValue<double>() == 14 && p[1]!.GetValue<double>() == 6));
        // round 3: a standing wall with a door's threshold (a small flat face) in its band: what Revit cuts out of it is
        // its whole body in the band, the threshold with it; the footprint is all of it, never the threshold's strip
        floor = new FakeFloor();
        var body = floor.Prism([(8, 5), (14, 5), (14, 6), (8, 6)], InteriorReader.Sixteenth, RouteReader.Headroom);
        var sill = floor.Face(new(0, 0, 1), [(10.0, 5.0, 0.1), (13.0, 5.0, 0.1), (13.0, 6.0, 0.1), (10.0, 6.0, 0.1)]);
        floor.Rooms[i] = floor.Rooms[i] with
        {
            Inside = [new NearbyElement("wall-in", "OST_Walls", "Partition")],
            Over = [.. floor.Rooms[i].Over!, new NearbyElement("wall-in", "OST_Walls", "Partition", Faces: body) { Banded = [sill, .. body] }],
        };
        var footprints = Room(InteriorReader.Read(floor.Model()), "A")["obstructions"]!.AsArray()
            .Select(o => o!["outline"]!.AsArray().Select(p => new P2(p![0]!.GetValue<double>(), p[1]!.GetValue<double>())).ToList()).ToList();
        Assert.Contains(footprints, o => Math.Abs(PlanGeometry.Area(o) - 6) < 1e-9);       // the wall's whole 6 by 1 ft
        // tall casework from under the floor past the headroom, the same
        floor = new FakeFloor();
        floor.AddOver("A", new NearbyElement("tall", "OST_Casework", "Tall cabinet", Faces: floor.Prism([(10, 0), (12, 0), (12, 2), (10, 2)], -0.5, 8)));
        Assert.Equal(2, Room(InteriorReader.Read(floor.Model()), "A")["obstructions"]!.AsArray().Count);   // the desk and the cabinet

        // round 2, P0: an L of tall casework (0 to 8 ft, past the headroom) keeps its exact footprint: its notch, (12, 9),
        // is never inside it (a hull would fill it, and a bigger obstruction can shorten the common path)
        floor = new FakeFloor();
        List<(double X, double Y)> l = [(10, 5), (14, 5), (14, 6), (11, 6), (11, 9.5), (10, 9.5)];
        floor.AddOver("A", new NearbyElement("l-case", "OST_Casework", "L counter", Faces: floor.Prism(l, 0, 8)));
        var ls = Room(InteriorReader.Read(floor.Model()), "A")["obstructions"]!.AsArray()
            .Select(o => o!["outline"]!.AsArray().Select(p => new P2(p![0]!.GetValue<double>(), p[1]!.GetValue<double>())).ToList()).ToList();
        Assert.DoesNotContain(ls, o => PlanGeometry.OverlapArea(o, [new(11.9, 8.9), new(12.1, 8.9), new(12.1, 9.1), new(11.9, 9.1)]) is > 1e-9);
        Assert.Contains(ls, o => o.Count == 6);

        // round 3: a shelf wholly above the band (7 ft 2 in to 8 ft): Revit's intersection gives nothing, no obstruction
        floor = new FakeFloor();
        var before = Room(InteriorReader.Read(floor.Model()), "A")["obstructions"]!.AsArray().Count;
        floor.AddOver("A", new NearbyElement("shelf", "OST_Casework", "High shelf", Faces: floor.Prism([(10, 5), (14, 5), (14, 6), (10, 6)], 7.17, 8)));
        Assert.Equal(before, Room(InteriorReader.Read(floor.Model()), "A")["obstructions"]!.AsArray().Count);
        // a wall standing in the room from the floor below (its base 10 ft down) to the ceiling: its whole body counts
        floor = new FakeFloor();
        floor.Rooms[i] = floor.Rooms[i] with { Inside = [new NearbyElement("wall-low", "OST_Walls", "Partition")] };
        floor.AddOver("A", new NearbyElement("wall-low", "OST_Walls", "Partition", Faces: floor.Prism([(8, 5), (14, 5), (14, 6), (8, 6)], -10, 9)));
        Assert.Contains(Room(InteriorReader.Read(floor.Model()), "A")["obstructions"]!.AsArray()
            .Select(o => o!["outline"]!.AsArray().Select(p => new P2(p![0]!.GetValue<double>(), p[1]!.GetValue<double>())).ToList()),
            o => Math.Abs(PlanGeometry.Area(o) - 6) < 1e-9);
        // the intersection refused (a mesh, Revit threw): the room's obstructions aren't read, and why is said
        floor = new FakeFloor();
        floor.AddOver("A", new NearbyElement("mesh", "OST_Furniture", "Sofa (mesh)") { Banded = [], BandFailed = true });
        var refused = InteriorReader.Read(floor.Model());
        Assert.Null(Room(refused, "A")["obstructions"]);
        Assert.Contains("couldn't be cut out", FakeFloor.Note(refused, "A", "obstructions"));
        // round 4: a piece of open surfaces (no volume: imported, a DirectShape from an open Brep) reaching the band:
        // Revit can't cut it, so it is never dropped as nothing in the band; the room's obstructions aren't read
        floor = new FakeFloor();
        floor.AddOver("A", new NearbyElement("shell", "OST_Furniture", "Imported sofa") { Banded = [], OpenShells = 1 });
        var shell = InteriorReader.Read(floor.Model());
        Assert.Null(Room(shell, "A")["obstructions"]);
        Assert.Contains("open surfaces", FakeFloor.Note(shell, "A", "obstructions"));
        // round 5: a generic model with no faces read but the band's cut saying open surfaces, or a failed cut (a null
        // instance, a kind not read): never passed over as nothing drawn
        floor = new FakeFloor();
        floor.AddOver("A", new NearbyElement("gm-shell", "OST_GenericModel", "Imported mass", Faces: []) { Banded = [], OpenShells = 1 });
        Assert.Contains("open surfaces", FakeFloor.Note(InteriorReader.Read(floor.Model()), "A", "obstructions"));
        floor = new FakeFloor();
        floor.AddOver("A", new NearbyElement("gm-null", "OST_GenericModel", "Generic", Faces: []) { Banded = [], BandFailed = true });
        Assert.Contains("couldn't be cut out", FakeFloor.Note(InteriorReader.Read(floor.Model()), "A", "obstructions"));

        // review round 1, P0: furniture drawn in 2D alone (no 3D faces) with its box over the floor: where it stands
        // isn't read, never "nothing drawn"; round 2: one whose box is beside the room changes nothing
        floor = new FakeFloor();
        floor.AddOver("A", new NearbyElement("desk-2d-beside", "OST_Furniture", "Desk (2D)", Faces: [],
                                             Box: new RevitBox(floor.Fake.Place(30, 2, 0), floor.Fake.Place(32, 4, 3))));
        Assert.NotNull(Room(InteriorReader.Read(floor.Model()), "A")["obstructions"]);
        floor = new FakeFloor();
        floor.AddOver("A", new NearbyElement("desk-2d", "OST_Furniture", "Desk (2D)", Faces: [],
                                             Box: new RevitBox(floor.Fake.Place(5, 6, 0), floor.Fake.Place(7, 8, 3))));
        var read = InteriorReader.Read(floor.Model());
        // drawn in plan alone and its plan lines not read: where it stands isn't read (its lines read: UnderFloorTests)
        Assert.Null(Room(read, "A")["obstructions"]);
        Assert.Contains("its plan lines weren't read", FakeFloor.Note(read, "A", "obstructions"));
        // a line or a base point of any other category is still nothing drawn
        floor = new FakeFloor();
        floor.AddOver("A", new NearbyElement("line", "OST_Lines", "Line", Faces: []));
        Assert.NotNull(Room(InteriorReader.Read(floor.Model()), "A")["obstructions"]);
    }

    [Fact]
    public void A_low_hung_obstruction_and_a_curved_one_count_by_their_whole_footprint()
    {
        var floor = new FakeFloor();
        // a wall cabinet from 4.5 to 7 ft (under the headroom) over a base cabinet: counts (GOD-14: it stands over what
        // reaches the floor; alone over bare floor it refuses, PlanOnlyAndHungTests); a round table (a curved face): its hull
        floor.AddOver("A", new NearbyElement("cab", "OST_Casework", "Wall cabinet", Faces: floor.Prism([(10, 0), (14, 0), (14, 1), (10, 1)], 4.5, 7)));
        floor.AddOver("A", new NearbyElement("base", "OST_Casework", "Base cabinet", Faces: floor.Prism([(10, 0), (14, 0), (14, 2), (10, 2)], 0, 3)));
        var round = Enumerable.Range(0, 12).Select(k => (X: 15 + Math.Cos(k * Math.PI / 6), Y: 5 + Math.Sin(k * Math.PI / 6))).ToList();
        floor.AddOver("A", new NearbyElement("table", "OST_Furniture", "Round table",
            Faces: [new SurfaceRecord(false, new Xyz(0, 0, 0), [], round.SelectMany(p => new[] { floor.Fake.Place(p.X, p.Y, 0), floor.Fake.Place(p.X, p.Y, 2.4) }).ToList())]));
        var obstructions = Room(InteriorReader.Read(floor.Model()), "A")["obstructions"]!.AsArray();
        Assert.Equal(4, obstructions.Count);
        Assert.Contains(obstructions, o => o!["kind"]!.GetValue<string>() == "casework" && o["fixed"]!.GetValue<bool>());
        Assert.Contains(obstructions, o => o!["outline"]!.AsArray().Count == 12);
    }

    // ---- a room's holes, the passages, the levels -------------------------------------------------------------

    [Fact]
    public void A_column_is_a_hole_in_any_room_and_a_bedrooms_floor_area_isnt_read_round_it()
    {
        // GOD-14 C: a sleeping room is sent with its holes too, its floor area not read (the house's floor area would
        // count the column: FloorRoleTests' bedroom tests); before, its floor was left out
        var floor = new FakeFloor();
        floor.SetMark("B", Marks.SleepingRoom, new(true, 1));
        var read = InteriorReader.Read(floor.Model());
        Assert.NotNull(Room(read, "B")["floor"]);
        Assert.Single(Room(read, "B")["holes"]!.AsArray());
        Assert.Contains("isn't taken off its floor area", Room(read, "B")["floor_area_not_read"]!.GetValue<string>());

        // an inner loop that crosses the outline is no hole
        floor = new FakeFloor();
        var i = floor.RoomIndex("B");
        floor.Rooms[i] = floor.Rooms[i] with
        {
            Boundary = [floor.Rooms[i].Boundary![0], [floor.Seg(39, 4, 41, 4, "col-1"), floor.Seg(41, 4, 41, 5, "col-1"), floor.Seg(41, 5, 39, 5, "col-1"), floor.Seg(39, 5, 39, 4, "col-1")]],
        };
        read = InteriorReader.Read(floor.Model());
        Assert.Null(Room(read, "B")["floor"]);
        Assert.Contains("isn't wholly inside", FakeFloor.Note(read, "B", "floor"));

        // the outline found by area, whatever order Revit gives the loops in
        floor = new FakeFloor();
        floor.Rooms[i] = floor.Rooms[i] with { Boundary = [floor.Rooms[i].Boundary![1], floor.Rooms[i].Boundary![0]] };
        read = InteriorReader.Read(floor.Model());
        Assert.Equal(4, Room(read, "B")["floor"]!.AsArray().Count);
        Assert.Single(Room(read, "B")["holes"]!.AsArray());
        Assert.Equal(1.0, PlanGeometry.Area(Room(read, "B")["holes"]![0]!.AsArray().Select(p => new P2(p![0]!.GetValue<double>(), p[1]!.GetValue<double>())).ToList()), 9);
    }

    [Fact]
    public void A_room_not_marked_is_sent_with_its_holes_and_a_wall_standing_in_a_room_is_an_obstruction()
    {
        // the Children's Odyssey model (2026-11-21): KITCHEN (10) round a chase, its Sleeping room not set; a wall
        // standing in ADMINISTRATION (18). Not marked, the house's measures read no room at all, so the holes are safe
        var floor = new FakeFloor();
        floor.SetMark("B", Marks.SleepingRoom, null);
        floor.AddOver("A", new NearbyElement("wall-in", "OST_Walls", "LS Existing 12\"", Faces: floor.Prism([(8, 5), (14, 5), (14, 6), (8, 6)], 0, 10)));
        var i = floor.RoomIndex("A");
        floor.Rooms[i] = floor.Rooms[i] with { Inside = [new NearbyElement("wall-in", "OST_Walls", "LS Existing 12\"")] };
        var read = InteriorReader.Read(floor.Model());
        Assert.Single(Room(read, "B")["holes"]!.AsArray());
        Assert.NotNull(Room(read, "A")["floor"]);
        var wall = Assert.Single(Room(read, "A")["obstructions"]!.AsArray(), o => o!["outline"]!.AsArray().Count == 4
                                 && o["outline"]!.AsArray().Any(p => p![0]!.GetValue<double>() == 14));
        Assert.Equal("fixture", wall!["kind"]!.GetValue<string>());
        Assert.True(wall["fixed"]!.GetValue<bool>());

        // the same wall in a sleeping room: its floor area would count it, so no floor (the house's reading as before)
        floor.SetMark("A", Marks.SleepingRoom, new(true, 1));
        Assert.Null(Room(InteriorReader.Read(floor.Model()), "A")["floor"]);

        // a column that doesn't bound it is walked round (StandingTests); a category not listed standing in a room still
        // leaves its floor out
        floor = new FakeFloor();
        floor.Rooms[i] = floor.Rooms[i] with { Inside = [new NearbyElement("col-x", "OST_Mass", "Mass")] };
        Assert.Null(Room(InteriorReader.Read(floor.Model()), "A")["floor"]);

        // a wall the solid test found standing in it, but whose geometry wasn't read: its obstructions aren't read
        floor = new FakeFloor();
        floor.Rooms[i] = floor.Rooms[i] with { Inside = [new NearbyElement("wall-in", "OST_Walls", "Partition")] };
        Assert.Null(Room(InteriorReader.Read(floor.Model()), "A")["obstructions"]);
    }

    // ---- the story's outlines (decision 8) ------------------------------------------------------------------------

    /// <summary>Revit's gross building area of the fake story as the Revit layer gives it: the walls' outer faces,
    /// each side with the wall bounding it (the south side in two pieces, one wall split in line).</summary>
    private static GrossArea Gross(FakeFloor floor, double northWidth = 0.5)
    {
        BoundarySegmentRecord S(double x0, double y0, double x1, double y1, string? by) =>
            new(floor.Fake.Place(x0, y0, 0), floor.Fake.Place(x1, y1, 0), true, by);
        return new GrossArea([[S(-0.5, -0.5, 20, -0.5, "wall-s1"), S(20, -0.5, 40.5, -0.5, "wall-s2"), S(40.5, -0.5, 40.5, 26.5, "wall-e"),
                               S(40.5, 26.5, -0.5, 26.5, "wall-n"), S(-0.5, 26.5, -0.5, -0.5, "wall-w")]],
                             new Dictionary<string, double> { ["wall-s1"] = 0.5, ["wall-s2"] = 0.5, ["wall-e"] = 0.5, ["wall-n"] = northWidth, ["wall-w"] = 0.5 });
    }

    private static string? OutlineNote(InteriorReadResult r)
    {
        var why = r.RouteNotes.SingleOrDefault(n => n.Field == "story_outlines")?.Why;
        // GOD-266: the same words sent beside the outlines for the level, so the ground's reason names them
        var sent = r.Interior["story_outlines_not_read"]?.AsArray();
        if (why is null)
            Assert.Null(sent);
        else
        {
            var one = Assert.Single(sent!)!;
            Assert.Equal(FakeFloor.Level, one["level"]!.GetValue<string>());
            Assert.Equal(why, one["why"]!.GetValue<string>() + ": the diagonal and the story's areas aren't measured");
        }
        return why;
    }

    [Fact]
    public void A_storys_outlines_are_revits_gross_area_and_its_walls_inside_faces()
    {
        var floor = new FakeFloor();
        floor.GrossAreas = new() { [FakeFloor.Level] = Gross(floor) };
        var read = InteriorReader.Read(floor.Model());
        var outline = Assert.Single(read.Interior["story_outlines"]!.AsArray())!;
        Assert.Equal(FakeFloor.Level, outline["level"]!.GetValue<string>());
        P2 At(JsonNode p) => new(p[0]!.GetValue<double>(), p[1]!.GetValue<double>());
        var outer = outline["outer"]!.AsArray().Select(p => At(p!)).ToList();
        Assert.Equal(4, outer.Count);                                      // the split south side taken as one
        Assert.Equal(41.0 * 27, PlanGeometry.Area(outer), 9);
        Assert.Equal(40.0 * 26, PlanGeometry.Area(outline["inner"]!.AsArray().Select(p => At(p!)).ToList()), 9);
        var routes = Routes(read);
        Assert.Null(routes["outlines"]![FakeFloor.Level]!["stop"]);
        Assert.Equal(41.0 * 27 * 144, routes["outlines"]![FakeFloor.Level]!["outer"]!.GetValue<double>(), 6);   // sq in

        // a thicker north wall: its inside face moved in by its own thickness
        floor.GrossAreas = new() { [FakeFloor.Level] = Gross(floor, northWidth: 1) };
        outline = InteriorReader.Read(floor.Model()).Interior["story_outlines"]![0]!;
        Assert.Equal(40.0 * 25.5, PlanGeometry.Area(outline["inner"]!.AsArray().Select(p => At(p!)).ToList()), 9);
    }

    [Fact]
    public void An_outline_a_wall_lies_beyond_or_a_non_room_bounding_exterior_wall_is_never_sent()
    {
        // #281's review (a false pass): a brick veneer set Room Bounding = No stands outside the ring Room's boundary, so
        // the outline stops at the backup wall, short by the veneer at each end, and close exits read as placed apart
        // under BCNYS 1007.1.1. Every wall on the level is read with its footprint; one beyond the outline, or one in the
        // exterior walls' band that isn't room-bounding, or one that can't be read: no outlines, the wall named
        var floor = new FakeFloor();
        WallFootprint W(string id, string? mark, bool bounding, params (double X, double Y)[] at) =>
            new(id, mark, bounding, at.Select(p => floor.Fake.Place(p.X, p.Y, 0)).ToList());
        var inside = W("wall-in", "P1", false, (10, 5), (10.3, 5), (10.3, 15), (10, 15));        // a partition, not bounding: fine
        var west = W("wall-w", "EW1", true, (-0.5, -0.5), (0, -0.5), (0, 26.5), (-0.5, 26.5));    // the west wall itself: fine
        var g = Gross(floor);
        floor.GrossAreas = new() { [FakeFloor.Level] = g with { Walls = [inside, west] } };
        Assert.Null(OutlineNote(InteriorReader.Read(floor.Model())));
        var veneer = W("wall-v", "V1", false, (-0.85, -0.85), (-0.5, -0.85), (-0.5, 26.85), (-0.85, 26.85));
        floor.GrossAreas = new() { [FakeFloor.Level] = g with { Walls = [inside, west, veneer] } };
        Assert.Contains("lies outside the building's outline", OutlineNote(InteriorReader.Read(floor.Model())));
        Assert.Contains("Mark V1", OutlineNote(InteriorReader.Read(floor.Model())));
        // a wall running a hair past the outline where it steps (the Children's Odyssey's W2, 0.14 in past W74's face): fine
        floor.GrossAreas = new() { [FakeFloor.Level] = g with { Walls = [W("wall-s", "W2", true, (5, -0.5), (25, -0.5), (25, -0.512), (5, -0.512))] } };
        Assert.Null(OutlineNote(InteriorReader.Read(floor.Model())));
        // a thin cladding (3/8 in) not set Room Bounding, drawn tight to the west wall: within the half inch beyond the
        // outline, but its inner face is a whole wall past the inside face: refused by the band (confirming review)
        floor.GrossAreas = new() { [FakeFloor.Level] = g with { Walls = [W("wall-c", "C1", false, (-0.53, -0.5), (-0.5, -0.5), (-0.5, 26.5), (-0.53, 26.5))] } };
        Assert.Contains("isn't set Room Bounding", OutlineNote(InteriorReader.Read(floor.Model())));
        // a partition that isn't room-bounding whose studs run half an inch into the exterior wall's lining: fine
        floor.GrossAreas = new() { [FakeFloor.Level] = g with { Walls = [W("wall-t", "P2", false, (10, -0.04), (10.3, -0.04), (10.3, 5), (10, 5))] } };
        Assert.Null(OutlineNote(InteriorReader.Read(floor.Model())));
        // a garden wall that isn't room-bounding standing 10 ft off: not the building's, fine
        floor.GrossAreas = new() { [FakeFloor.Level] = g with { Walls = [W("wall-gd", null, false, (55, 0), (70, 0), (70, 0.5), (55, 0.5))] } };
        Assert.Null(OutlineNote(InteriorReader.Read(floor.Model())));
        // a bounding wall beyond it too (a garden wall on the level): never guessed which is the building's face
        floor.GrossAreas = new() { [FakeFloor.Level] = g with { Walls = [W("wall-g", null, true, (45, 0), (60, 0), (60, 0.5), (45, 0.5))] } };
        Assert.Contains("lies outside the building's outline", OutlineNote(InteriorReader.Read(floor.Model())));
        // an exterior wall (in the band between the outer and inner outlines) that isn't room-bounding
        floor.GrossAreas = new() { [FakeFloor.Level] = g with { Walls = [W("wall-e2", "E2", false, (40.1, 2), (40.4, 2), (40.4, 8), (40.1, 8))] } };
        Assert.Contains("isn't set Room Bounding", OutlineNote(InteriorReader.Read(floor.Model())));
        // a wall whose footprint couldn't be read
        floor.GrossAreas = new() { [FakeFloor.Level] = g with { Walls = [new WallFootprint("wall-x", null, true, [])] } };
        Assert.Contains("couldn't be read", OutlineNote(InteriorReader.Read(floor.Model())));
    }

    [Fact]
    public void A_short_side_no_element_bounds_is_a_walls_end_kept_where_it_is()
    {
        // the Children's Odyssey's ring (2026-11-21): steps of 0.006 to 0.64 ft where two walls in line stand apart, or
        // a jamb ends at an opening, came back with no element: the wall's end, kept; the walls either side moved in
        var t = Transform3.Identity;
        BoundarySegmentRecord S(double x0, double y0, double x1, double y1, string? by) => new(new(x0, y0, 0), new(x1, y1, 0), true, by);
        var widths = new Dictionary<string, double> { ["s"] = 0.5, ["e"] = 0.5, ["n1"] = 0.5, ["n2"] = 0.5, ["w"] = 0.5 };
        GrossArea Ring(double step) => new([[S(-0.5, -0.5, 40.5, -0.5, "s"), S(40.5, -0.5, 40.5, 26.5, "e"), S(40.5, 26.5, 20, 26.5, "n1"),
                                             S(20, 26.5, 20, 26.5 + step, null), S(20, 26.5 + step, -0.5, 26.5 + step, "n2"), S(-0.5, 26.5 + step, -0.5, -0.5, "w")]], widths);
        var got = StoryOutlines.Of(Ring(0.1), t);
        Assert.Null(got.Why);
        Assert.Equal(40 * 26 + 20 * 0.1, PlanGeometry.Area(got.Inner!), 9);
        Assert.Equal(41 * 27 + 20.5 * 0.1, PlanGeometry.Area(got.Outer!), 9);
        // a side with no element longer than any wall is thick: an opening across, never guessed
        Assert.Contains("isn't bounded by a wall", StoryOutlines.Of(Ring(StoryOutlines.WallEnd + 0.5), t).Why);
    }

    [Fact]
    public void Without_a_closed_gross_area_bounded_by_walls_no_outline_is_sent_and_why_is_said()
    {
        var floor = new FakeFloor();
        Assert.Contains("weren't read", OutlineNote(InteriorReader.Read(floor.Model())));                 // not read at all
        floor.GrossAreas = [];
        Assert.Contains("wasn't read", OutlineNote(InteriorReader.Read(floor.Model())));                  // not for this level
        floor.GrossAreas = new() { [FakeFloor.Level] = new GrossArea(null, new Dictionary<string, double>(), "Revit closed no gross area on the level") };
        Assert.Equal("the building's outline couldn't be traced in Revit, as Revit closed no gross area on the level: the diagonal "
                     + "and the story's areas aren't measured", OutlineNote(InteriorReader.Read(floor.Model())));   // GOD-266: no "...: ...:"
        var g = Gross(floor);
        // a side bounded by an area boundary line, not a wall: its thickness unknown
        floor.GrossAreas = new() { [FakeFloor.Level] = g with { Loops = [[.. g.Loops![0].Take(4), g.Loops[0][4] with { Element = "area-line" }]] } };
        Assert.Contains("isn't bounded by a wall", OutlineNote(InteriorReader.Read(floor.Model())));
        // two walls of different thickness along one side
        floor.GrossAreas = new() { [FakeFloor.Level] = g with { WallWidths = new Dictionary<string, double>(g.WallWidths) { ["wall-s2"] = 1 } } };
        Assert.Contains("different thickness", OutlineNote(InteriorReader.Read(floor.Model())));
        Assert.Contains(", so where the inside face steps isn't read:", OutlineNote(InteriorReader.Read(floor.Model())));   // GOD-266
        // a second building: the ring Room meets two outlines
        BoundarySegmentRecord S(double x0, double y0, double x1, double y1) => new(floor.Fake.Place(x0, y0, 0), floor.Fake.Place(x1, y1, 0), true, "wall-c");
        floor.GrossAreas = new() { [FakeFloor.Level] = g with { Loops = [g.Loops![0], [S(50, 5, 50, 8), S(50, 8, 53, 8), S(53, 8, 53, 5), S(53, 5, 50, 5)]] } };
        Assert.Contains("2 separate pieces", OutlineNote(InteriorReader.Read(floor.Model())));
        // a courtyard: an enclosed area with no Room on the level, whose area the outline would count
        floor.GrossAreas = new() { [FakeFloor.Level] = g };
        floor.Areas.Add(new EnclosedArea("Level 1", 30, false, floor.Fake.Place(25, 29, 0), FakeFloor.Level));
        Assert.Contains("courtyard", OutlineNote(InteriorReader.Read(floor.Model())));
        floor.Areas.RemoveAt(floor.Areas.Count - 1);
        // a curved side
        floor.GrossAreas = new() { [FakeFloor.Level] = g with { Loops = [[.. g.Loops![0].Take(4), g.Loops[0][4] with { IsLine = false }]] } };
        var read = InteriorReader.Read(floor.Model());
        Assert.Contains("curved", OutlineNote(read));
        Assert.Null(read.Interior["story_outlines"]);
    }

    [Fact]
    public void Passages_and_levels_not_read_are_left_out_never_empty()
    {
        var floor = new FakeFloor { SeparationLines = null, Levels = null };
        var read = InteriorReader.Read(floor.Model());
        Assert.Null(read.Interior["passages"]);                                // never [] (that says the rooms meet nowhere)
        Assert.Null(read.Interior["levels"]);
        Assert.Null(Room(read, "C")["level"]);
        Assert.Null(Door(read, "dA")["level"]);
        var stops = StoryStops(Routes(read));
        Assert.Contains(stops, s => s.Contains("levels", StringComparison.Ordinal));

        // no separation line in the model: the corridor and lobby meet along nothing Gordium reads as one, so no passage
        floor = new FakeFloor { SeparationLines = [] };
        Assert.Empty(InteriorReader.Read(floor.Model()).Interior["passages"]!.AsArray());
    }

    [Fact]
    public void A_houses_description_measures_as_before()
    {
        // the houses of the step (InteriorTests) carry no levels: no route field is guessed for them
        var house = FakeHouse.Draw("1_ranch_compliant");
        var read = InteriorReader.Read(house.Model());
        Assert.Null(read.Interior["levels"]);
        Assert.All(read.Interior["rooms"]!.AsArray(), r => Assert.Null(r!["level"]));
        Assert.Equal([], InteriorTests.Problems(house, read));
        // review round 1: the route notes are kept apart, so a house's "values left out" stays its own
        string[] route = ["use", "lockable", "pass_through", "level", "holes", "obstructions", "levels", "passages", "story_outlines"];
        Assert.DoesNotContain(read.Notes, n => route.Contains(n.Field) || n.Field.StartsWith("doors.plan", StringComparison.Ordinal)
                                               || n.Field.StartsWith("doors.sides", StringComparison.Ordinal) || n.Field.StartsWith("doors.level", StringComparison.Ordinal)
                                               || n.Field.StartsWith("doors.exit_", StringComparison.Ordinal));
        Assert.NotEmpty(read.RouteNotes);
    }

    // ---- the marks in a project and in the list ----------------------------------------------------------------

    [Fact]
    public void A_project_with_gordiums_use_on_project_information_gets_it_on_rooms_too()
    {
        var bound = Marks.All.Select(m => new BoundParameter(m.Name, m.Guid, m.Kind, m.Kind.ToString(), m.Binding == MarkBinding.Instance,
                                                              m == Marks.Use ? [Marks.ProjectInformation] : m.Categories)).ToList();
        var step = MarkSetup.Plan(bound).Single(s => s.Mark == Marks.Use);
        Assert.Equal(MarkSetupAction.AddCategories, step.Action);
        Assert.Equal([Marks.ProjectInformation, Marks.Rooms], step.Categories);
    }

    [Fact]
    public void The_marking_list_shows_the_route_marks_a_name_only_ever_suggests_and_blank_needs_nothing()
    {
        var floor = new FakeFloor();
        floor.SetMark("C", Marks.Use, null);
        floor.SetMark("A", Marks.Use, new(true, Text: "Office"));
        floor.SetMark("dE", Marks.Exit, null);
        var list = MarkingList.Build(floor.Model());
        MarkCell Cell(string id, MarkDefinition m) => list.Rows.Single(r => r.Id == U(id)).Cells.Single(c => c.Mark == m);
        Assert.Equal(MarkState.LeftBlank, Cell("C", Marks.Use).State);
        Assert.StartsWith("suggested: Corridor", Cell("C", Marks.Use).Suggestion);
        Assert.False(Cell("C", Marks.Use).NeedsMarking);                       // a house never needs it
        Assert.Equal(MarkState.NotUnderstood, Cell("A", Marks.Use).State);      // a word Gordium doesn't read: to mark
        Assert.True(Cell("A", Marks.Use).NeedsMarking);
        Assert.Equal(MarkState.LeftBlank, Cell("dE", Marks.Exit).State);
        Assert.Contains("not an exit", Cell("dE", Marks.Exit).Words);
        Assert.Equal(MarkState.Given, Cell("dS", Marks.Exit).State);
        Assert.Contains(list.Summary, l => l.StartsWith("Escape routes: 3 of 5 rooms", StringComparison.Ordinal) && l.Contains("1 door is marked"));
        // the suggestion is never what is sent
        Assert.Null(Room(InteriorReader.Read(floor.Model()), "C")["use"]);
    }
}
