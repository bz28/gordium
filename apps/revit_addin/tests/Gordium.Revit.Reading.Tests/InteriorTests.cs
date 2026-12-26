using System.Text.Json.Nodes;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The interior reader, step 3 (docs/revit/revit_interior_reading_design.md, section 7): rooms and marked
/// escape windows. The houses of the step drawn as fake Revit records (InteriorDrawing.cs) must pass the interior
/// conformance check the recordings must pass in CI (<c>model_measurement.interior.recordings</c>: every measure of
/// the step equal to the hand-worked one, every other not measured); then each of Revit's traps, one change at a
/// time, must leave out exactly what it can't read, never send a guess. That Revit's API gives what the records say
/// is the Windows trial's (the recordings, README).</summary>
public sealed class InteriorTests
{
    private const string Ft = "ft";

    private static JsonObject? Room(InteriorReadResult r, string houseId) =>
        r.Interior["rooms"]?.AsArray().Select(x => x!.AsObject()).FirstOrDefault(x => x["id"]!.GetValue<string>() == FakeHouse.Uid(houseId));

    private static JsonObject? Opening(InteriorReadResult r, string houseId) =>
        r.Interior["openings"]?.AsArray().Select(x => x!.AsObject()).FirstOrDefault(x => x["id"]!.GetValue<string>() == FakeHouse.Uid(houseId));

    private static string? Note(InteriorReadResult r, string houseId, string field) =>
        r.Notes.FirstOrDefault(n => n.Part == FakeHouse.Uid(houseId) && n.Field == field)?.Why;

    internal static List<string> Problems(FakeHouse house, InteriorReadResult read)
    {
        var path = Path.Combine(Path.GetTempPath(), $"gordium_interior_{Guid.NewGuid():N}.json");
        File.WriteAllText(path, house.Recording(read).ToJsonString());
        try
        {
            return JsonNode.Parse(Env.RunModule("model_measurement.interior.recordings", "check", path))!.AsArray()
                .Select(p => p!.GetValue<string>()).ToList();
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ---- the houses of the step, end to end ---------------------------------------------------------------------

    public static TheoryData<string> Houses() => ["1_ranch_compliant", "2_two_story_small_window", "3_tall_riser", "4_loft",
                                                  "5_basement_window_well", "6_door_stated_clear",
                                                  "orangetown_ny_80_south_william"];   // the real house, placed by its layout.yaml

    [Theory]
    [MemberData(nameof(Houses))]
    public void Each_house_of_the_step_read_from_its_drawing_measures_as_worked_by_hand(string name)
    {
        var house = FakeHouse.Draw(name);
        var read = InteriorReader.Read(house.Model());
        Assert.Empty(read.RoomsNotRead);
        Assert.Empty(read.OpeningsNotRead);
        Assert.Equal(Ft, read.Interior["units"]!.GetValue<string>());
        // none drawn is never "none": a list is left out (not read) unless the architect ticked "this house has no ..."
        // (step 6), then it is the empty list
        var ticked = house.Drawing["has_none"]!.AsArray().Select(n => n!.GetValue<string>()).ToList();
        foreach (var key in new[] { "stairs", "doors", "guards" })
        {
            if (ticked.Contains(key))
                Assert.Empty(read.Interior[key]!.AsArray());
            else
                Assert.Equal(house.Drawing[key]!.AsArray().Count > 0, read.Interior[key] is not null);
        }
        if (house.Drawing["stairs"]!.AsArray().Count > 0 || ticked.Contains("stairs"))
            Assert.Empty(read.StairsNotRead);
        // the house's own has_none claims (the real house's seven; no hand-worked house has one), each sent back
        var claims = ticked.Where(k => !new[] { "stairs", "doors", "guards" }.Contains(k)).Order().ToList();
        if (claims.Count == 0)
            Assert.Null(read.Interior["has_none"]);
        else
            Assert.Equal(claims, read.Interior["has_none"]!.AsArray().Select(e => e!["kind"]!.GetValue<string>()).Order().ToList());
        Assert.All(read.Ticks.Where(t => ticked.Contains(t.Kind.Kind)), t => Assert.True(t.Sent, string.Join("; ", t.WhyNot)));
        Assert.All(read.Ticks.Where(t => !ticked.Contains(t.Kind.Kind)), t => Assert.False(t.Sent, t.Kind.Kind));
        Assert.Equal([], Problems(house, read));
    }

    [Fact]
    public void A_house_under_turned_and_moved_shared_coordinates_measures_the_same()
    {
        // true north turned 30 degrees and the survey point 875,000 ft out and 400 ft up: every point turned once
        var turn = Transform3.TurnThenMove(Math.PI / 6, new Xyz(875_000.25, -12_345.5, 400.0));
        foreach (var name in new[] { "1_ranch_compliant", "2_two_story_small_window", "3_tall_riser", "5_basement_window_well" })
        {
            var house = FakeHouse.Draw(name, turn);
            var read = InteriorReader.Read(house.Model());
            Assert.Equal([], Problems(house, read));
            if (name == "5_basement_window_well")
                Assert.Equal(-8.0, Room(read, "bbed")!["floor_elevation"]!.GetValue<double>(), 9);   // drawn in shared: internal -408
        }
    }

    [Fact]
    public void A_short_jog_in_a_room_far_out_in_survey_coordinates_is_kept()
    {
        // review round 1: the outline was cleaned with a tolerance grown by the coordinates themselves (0.77 sq ft at
        // 875,000 ft), so a 6 in x 1 ft notch vanished and a 99.5 sq ft room was sent as 100
        var turn = Transform3.TurnThenMove(Math.PI / 6, new Xyz(875_000.25, -12_345.5, 400.0));
        var house = FakeHouse.Draw("1_ranch_compliant", turn);
        var i = house.RoomIndex("bed1");
        (double X, double Y)[] notched = [(0, 0), (4.5, 0), (4.5, 0.5), (5.5, 0.5), (5.5, 0), (10, 0), (10, 10), (0, 10)];
        const double X0 = 875_000.25, Y0 = -12_345.5;                 // the room drawn there in shared coordinates
        var loop = notched.Select((p, k) => new BoundarySegmentRecord(house.Fake.Place(X0 + p.X, Y0 + p.Y, 0),
            house.Fake.Place(X0 + notched[(k + 1) % notched.Length].X, Y0 + notched[(k + 1) % notched.Length].Y, 0), true, "wall-0-ymin")).ToList();
        house.Rooms[i] = house.Rooms[i] with { Boundary = [loop] };
        var floor = Room(InteriorReader.Read(house.Model()), "bed1")!["floor"]!.AsArray()
            .Select(p => new P2(p![0]!.GetValue<double>(), p[1]!.GetValue<double>())).ToList();
        Assert.Equal(8, floor.Count);
        double area = 0;
        for (var k = 1; k < floor.Count - 1; k++)
            area += P2.Cross(floor[k] - floor[0], floor[k + 1] - floor[0]) / 2;
        Assert.Equal(99.5, Math.Abs(area), 6);
    }

    [Fact]
    public void The_sill_line_check_is_recorded_as_evidence()
    {
        var read = InteriorReader.Read(FakeHouse.Draw("1_ranch_compliant").Model());
        var w1 = read.Evidence[FakeHouse.Uid("w1")]!;
        Assert.Equal(2.5, w1["sill_line"]!.GetValue<double>(), 9);
        Assert.Equal(2.5, w1["wall_opening_bottom"]!.GetValue<double>(), 9);
        Assert.Equal(26.0 / 12, w1["placed"]!["width"]!.GetValue<double>(), 9);
        Assert.Null(read.Evidence[FakeHouse.Uid("w3")]);      // not confirmed: no clear opening to check
    }

    // ---- every room counts ------------------------------------------------------------------------------------

    // an enclosed area with no Room: sent as a space whose use isn't known, the rooms drawn still read (RealModelTests)

    [Fact]
    public void Enclosed_areas_not_read_leave_rooms_out()
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        var model = house.Model() with { Interior = house.Model().Interior! with { EnclosedAreas = null } };
        Assert.Null(InteriorReader.Read(model).Interior["rooms"]);
    }

    [Fact]
    public void A_closed_workset_or_an_unloaded_link_leaves_rooms_out_and_an_unplaced_room_never_does()
    {
        // an unplaced Room (nowhere on the plan) no longer stops every room (the live eval, Europa's 19); one marked or
        // named a sleeping room is still sent, with no floor and on_plan false (review round 1 of the unplaced Rooms PR)
        var house = FakeHouse.Draw("1_ranch_compliant");
        var i = house.MarkedIndex("living");
        var id = house.Marked[i].UniqueId;
        house.Marked[i] = house.Marked[i] with { Placement = RoomPlacement.Unplaced };
        var read = InteriorReader.Read(house.Model());
        Assert.DoesNotContain(id, read.Interior["rooms"]!.AsArray().Select(r => r!["id"]!.GetValue<string>()));
        // its Sleeping room mark not set (the ranch's living room says No: a Room marked No is never a bedroom)
        var unset = new Dictionary<Guid, MarkValue>(house.Marked[i].Instance);
        unset.Remove(Marks.SleepingRoom.Guid);
        house.Marked[i] = house.Marked[i] with { Name = "Bedroom 9", Instance = unset };
        read = InteriorReader.Read(house.Model());
        var sent = read.Interior["rooms"]!.AsArray().Single(r => r!["id"]!.GetValue<string>() == id)!;
        Assert.Null(sent["floor"]);
        Assert.False(sent["on_plan"]!.GetValue<bool>());
        Assert.Contains(read.Notes, n => n.Part == id && n.Field == "floor" && n.Why.StartsWith("the Room isn't placed", StringComparison.Ordinal));

        house = FakeHouse.Draw("1_ranch_compliant");
        house.Worksets.Add(new WorksetRecord("w9", "Upper floor", false));
        read = InteriorReader.Read(house.Model());
        Assert.Null(read.Interior["rooms"]);
        Assert.Contains("Workset \"Upper floor\" is closed: a room could be in it (open it)", read.RoomsNotRead);
        Assert.NotNull(read.Interior["openings"]);

        house = FakeHouse.Draw("1_ranch_compliant");
        house.Links.Add(new InteriorLink("link-1", "Structure.rvt", false, null, 0, 0, false));
        Assert.Null(InteriorReader.Read(house.Model()).Interior["rooms"]);

        house = FakeHouse.Draw("1_ranch_compliant");
        house.Links.Add(new InteriorLink("link-1", "Neighbour.rvt", true, new RevitBox(new(500, 500, 0), new(510, 510, 10)), 2, 0, false));
        Assert.Contains(InteriorReader.Read(house.Model()).RoomsNotRead, w => w.Contains("holds 2 Rooms"));
    }

    [Fact]
    public void Windows_in_a_linked_model_leave_openings_out()
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        house.Links.Add(new InteriorLink("link-1", "Windows.rvt", true, new RevitBox(new(500, 500, 0), new(510, 510, 10)), 0, 3, false));
        var read = InteriorReader.Read(house.Model());
        Assert.Null(read.Interior["openings"]);
        Assert.NotNull(read.Interior["rooms"]);              // the link is far from every room
    }

    [Fact]
    public void A_loaded_link_reaching_over_a_room_leaves_its_floor_and_ceilings_out()
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        house.Links.Add(new InteriorLink("link-1", "Structure.rvt", true, new RevitBox(new(1, 1, -2), new(5, 5, 12)), 0, 0, false));
        var read = InteriorReader.Read(house.Model());
        var bed1 = Room(read, "bed1")!;
        Assert.Null(bed1["floor"]);
        Assert.Null(bed1["floor_elevation"]);
        Assert.Null(bed1["ceilings"]);
        Assert.Contains("\"Structure.rvt\" reaches over this room", Note(read, "bed1", "floor"));
        Assert.NotNull(Room(read, "bed2")!["floor"]);         // a room it doesn't reach
    }

    [Fact]
    public void Rooms_only_in_another_phase_are_said_so_never_that_none_is_drawn()
    {
        // Europa (the live eval): its Rooms in an earlier phase than the one checked read "no rooms are drawn"
        var house = FakeHouse.Draw("1_ranch_compliant");
        for (var i = 0; i < house.Marked.Count; i++)
            if (MarkReading.KindOf(house.Marked[i]) == MarkedKind.Room)
                house.Marked[i] = house.Marked[i] with { PhaseCreated = "phase-1" };
        var rooms = house.Marked.Count(e => MarkReading.KindOf(e) == MarkedKind.Room);
        var read = InteriorReader.Read(house.Model() with { PhaseNames = ["Existing", "New Construction"] });
        Assert.Null(read.Interior["rooms"]);
        var why = Assert.Single(read.RoomsNotRead);
        Assert.Equal($"No room is in the phase Gordium checks, \"New Construction\" (the last): the model's {rooms} Rooms are " +
                     "in \"Existing\"", why);
        Assert.Equal(why, Assert.Single(read.Interior["rooms_not_read"]!.AsArray())!.GetValue<string>());
        // the marking list says it too, never "No rooms are drawn" (review round 2)
        var lines = MarkingList.Build(house.Model() with { PhaseNames = ["Existing", "New Construction"] }).Summary;
        Assert.Contains(why + ": egress needs review until the Rooms are in the phase checked.", lines);
        Assert.DoesNotContain(lines, l => l.StartsWith(MarkingListResult.NoRooms, StringComparison.Ordinal));

        // the phases' names not read: each said by its id; a room in the last phase: read as before
        Assert.Contains("\"phase-2\" (the last)", Assert.Single(InteriorReader.Read(house.Model()).RoomsNotRead));
        Assert.NotNull(InteriorReader.Read(FakeHouse.Draw("1_ranch_compliant").Model()).Interior["rooms"]);
        Assert.Null(InteriorReader.Read(FakeHouse.Draw("1_ranch_compliant").Model()).Interior["rooms_not_read"]);
    }

    [Fact]
    public void Nothing_drawn_is_never_none()
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        house.Marked.Clear();
        var read = InteriorReader.Read(house.Model());
        Assert.Null(read.Interior["rooms"]);                  // never rooms: [] (a house not drawn read as none)
        Assert.Null(read.Interior["openings"]);
        // and why, sent: the checker says it on every rule over the building's spaces (never "no spaces")
        Assert.Equal(InteriorReader.NoRoomsSent, Assert.Single(read.Interior["rooms_not_read"]!.AsArray())!.GetValue<string>());
        Assert.Equal(InteriorReader.NoRoomsRead, Assert.Single(read.RoomsNotRead));      // the pane's words, as before
        Assert.Null(InteriorReader.Read(new RevitModel { Document = "x" }).Interior["rooms"]);   // inside not read
    }

    [Fact]
    public void An_unmarked_room_is_sent_with_no_sleeping_flag_so_no_room_is_read()
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        var i = house.MarkedIndex("living");
        house.Marked[i] = house.Marked[i] with { Instance = new Dictionary<Guid, MarkValue>() };
        var read = InteriorReader.Read(house.Model());
        Assert.Null(Room(read, "living")!["sleeping"]);
        Assert.Contains(Problems(house, read), p => p.Contains("sleeping_room not read"));
    }

    // ---- a room's floor -----------------------------------------------------------------------------------------

    [Fact]
    public void A_floor_is_one_loop_of_straight_segments_with_nothing_inside_it_unbounded()
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        var i = house.RoomIndex("bed1");
        var loop = house.Rooms[i].Boundary![0];
        house.Rooms[i] = house.Rooms[i] with { Boundary = [loop, loop.Take(3).ToList()] };     // a column inside it
        Assert.Contains("an inner boundary loop isn't wholly inside its outline", Note(InteriorReader.Read(house.Model()), "bed1", "floor"));

        house = FakeHouse.Draw("1_ranch_compliant");
        house.Rooms[i] = house.Rooms[i] with { Boundary = [loop.Select((s, k) => k == 1 ? s with { IsLine = false } : s).ToList()] };
        var read = InteriorReader.Read(house.Model());
        Assert.Null(Room(read, "bed1")!["floor"]);
        Assert.Contains("curved segment", Note(read, "bed1", "floor"));
        // the reason is sent with the room too (`floor_not_read`), the note's own words; a room whose floor is sent has none
        Assert.Equal(Note(read, "bed1", "floor"), Room(read, "bed1")!["floor_not_read"]!.GetValue<string>());
        Assert.All(read.Interior["rooms"]!.AsArray().Where(x => x!["floor"] is not null), x => Assert.Null(x!["floor_not_read"]));

        house = FakeHouse.Draw("1_ranch_compliant");
        house.Rooms[i] = house.Rooms[i] with
        {
            Inside = [new NearbyElement("wall-x", "OST_Walls", "Partition"), new NearbyElement("bed", "OST_Furniture", "Bed"),
                      new NearbyElement("w1-frame", "OST_Windows", Host: "wall-0-ymin")],
        };
        read = InteriorReader.Read(house.Model());
        Assert.Null(Room(read, "bed1")!["floor"]);            // the partition set not to bound rooms
        Assert.Contains("Walls \"Partition\"", Note(read, "bed1", "floor"));
        Assert.DoesNotContain("Bed", Note(read, "bed1", "floor"));          // furniture changes nothing
        Assert.DoesNotContain("Windows", Note(read, "bed1", "floor"));      // nor a window in a wall bounding it

        house = FakeHouse.Draw("1_ranch_compliant");
        house.Rooms[i] = house.Rooms[i] with { Inside = [new NearbyElement("bed", "OST_Furniture", "Bed")] };
        Assert.Equal([], Problems(house, InteriorReader.Read(house.Model())));   // a furnished bedroom measures the same

        house = FakeHouse.Draw("1_ranch_compliant");
        house.Rooms[i] = house.Rooms[i] with { Inside = null };
        Assert.Null(Room(InteriorReader.Read(house.Model()), "bed1")!["floor"]);
    }

    [Fact]
    public void A_floor_elevation_is_sent_only_when_one_slab_top_under_the_whole_room_agrees()
    {
        string? Elevation(FakeHouse h) => Note(InteriorReader.Read(h.Model()), "bed1", "floor_elevation");
        var house = FakeHouse.Draw("1_ranch_compliant");
        var i = house.RoomIndex("bed1");
        Assert.Null(Elevation(house));

        house.Rooms[i] = house.Rooms[i] with { Under = [] };
        Assert.Contains("no floor slab is drawn under it", Elevation(house));   // #418's words

        house = FakeHouse.Draw("1_ranch_compliant");      // the slab drawn an inch high
        house.Rooms[i] = house.Rooms[i] with
        {
            Under = [new NearbyElement("slab", "OST_Floors", "Floor", Faces: house.Prism([(-1, -1), (30, -1), (30, 30), (-1, 30)], -1, 1.0 / 12))],
        };
        Assert.Contains("1 in from the floor", Elevation(house));

        house = FakeHouse.Draw("1_ranch_compliant");      // two slabs at two heights under it
        house.Rooms[i] = house.Rooms[i] with
        {
            Under = [new NearbyElement("a", "OST_Floors", "A", Faces: house.Prism([(-1, -1), (6, -1), (6, 30), (-1, 30)], -1, 0)),
                     new NearbyElement("b", "OST_Floors", "B", Faces: house.Prism([(6, -1), (30, -1), (30, 30), (6, 30)], -1, 0.5))],
        };
        Assert.Contains("different heights", Elevation(house));

        // two slab tops 1/4 in apart, the floor's at its level: one floor, walked (ICC A117.1 303.2), Gordium's reading
        // said with the room (RaisedStep); 0.26 in apart is a step, as before
        foreach (var (apart, walked) in new[] { (0.25, true), (0.26, false) })
        {
            house = FakeHouse.Draw("1_ranch_compliant");
            house.Rooms[i] = house.Rooms[i] with
            {
                Under = [new NearbyElement("a", "OST_Floors", "A", Faces: house.Prism([(-1, -1), (6, -1), (6, 30), (-1, 30)], -1, 0)),
                         new NearbyElement("b", "OST_StructuralFoundation", "B", Faces: house.Prism([(6, -1), (30, -1), (30, 30), (6, 30)], -1, apart / 12))],
            };
            var read = InteriorReader.Read(house.Model());
            if (walked)
            {
                // walked (its floor sent), but its one elevation isn't confirmed: a ceiling or a sill measured from it
                // could be off by the step, so neither is (the quarter-inch PR's cold reviewer)
                Assert.NotNull(Room(read, "bed1")!["floor"]);
                Assert.Empty(Room(read, "bed1")!["floor_unconfirmed"]!.AsArray());     // walked: none of it on no slab
                Assert.Null(Room(read, "bed1")!["floor_elevation"]);
                Assert.Contains("walked as one floor", Note(read, "bed1", "floor_elevation"));
                Assert.Contains("0.25 in apart", Room(read, "bed1")!["level_change_reading"]!.GetValue<string>());
            }
            else
            {
                Assert.Contains("different heights", Note(read, "bed1", "floor_elevation"));
                Assert.Null(Room(read, "bed1")!["level_change_reading"]);
            }
        }

        house = FakeHouse.Draw("1_ranch_compliant");      // a slab under part of it only
        house.Rooms[i] = house.Rooms[i] with
        {
            Under = [new NearbyElement("a", "OST_Floors", "A", Faces: house.Prism([(-1, -1), (6, -1), (6, 30), (-1, 30)], -1, 0))],
        };
        Assert.Contains("no slab top was found under part of its floor", Elevation(house));   // #418's words

        house = FakeHouse.Draw("1_ranch_compliant");      // the room's base offset 1 in, the slab at the level
        house.Rooms[i] = house.Rooms[i] with { BaseOffset = 1.0 / 12 };
        Assert.Contains("from the floor its level and offset give", Elevation(house));
        Assert.Contains(Problems(house, InteriorReader.Read(house.Model())), p => p.Contains("bed1 sleeping_room_floor_area not measured"));
    }

    // ---- a room's ceilings --------------------------------------------------------------------------------------

    [Fact]
    public void A_soffit_under_the_ceiling_is_its_lowest_and_furniture_is_never_a_ceiling()
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        var i = house.RoomIndex("bed1");
        var over = house.Rooms[i].Over!.ToList();
        over.Add(new NearbyElement("soffit", "OST_GenericModel", "Soffit", Faces: house.Prism([(0, 9), (12, 9), (12, 11), (0, 11)], 6.5, 8)));
        over.Add(new NearbyElement("wardrobe", "OST_Furniture", "Wardrobe", Faces: house.Prism([(0, 0), (2, 0), (2, 2), (0, 2)], 0, 6)));
        house.Rooms[i] = house.Rooms[i] with { Over = over };
        var read = InteriorReader.Read(house.Model());
        var problems = Problems(house, read);
        Assert.Contains(problems, p => p.Contains("bed1 least_ceiling_height = 78.0, expected 96.0"));   // the soffit, 6.5 ft up
        Assert.DoesNotContain(problems, p => p.Contains("72.0"));                                        // never the wardrobe
    }

    [Fact]
    public void Only_a_window_or_door_in_a_bounding_wall_is_set_aside_never_anything_else_the_wall_hosts()
    {
        // review round 1: everything a bounding wall hosted was set aside, so a wall-hosted bulkhead 6.5 ft up was
        // never a ceiling (8 ft read) and never something standing in the room
        var house = FakeHouse.Draw("1_ranch_compliant");
        var i = house.RoomIndex("bed1");
        var bulkhead = new NearbyElement("bulkhead", "OST_GenericModel", "Bulkhead", Host: "wall-0-ymin",
                                         Faces: house.Prism([(0, 0), (12, 0), (12, 1), (0, 1)], 6.5, 8));
        house.Rooms[i] = house.Rooms[i] with { Over = [.. house.Rooms[i].Over!, bulkhead] };
        Assert.Contains(Problems(house, InteriorReader.Read(house.Model())),
                        p => p.Contains("bed1 least_ceiling_height = 78.0, expected 96.0"));
        house = FakeHouse.Draw("1_ranch_compliant");
        house.Rooms[i] = house.Rooms[i] with { Inside = [bulkhead with { Faces = null }] };
        var read = InteriorReader.Read(house.Model());
        Assert.Null(Room(read, "bed1")!["floor"]);
        Assert.Contains("GenericModel \"Bulkhead\"", Note(read, "bed1", "floor"));
    }

    [Fact]
    public void Anything_over_a_room_that_cant_be_read_exactly_leaves_its_ceilings_out()
    {
        foreach (var (element, words) in new[]
                 {
                     (new NearbyElement("m", "OST_Mass", "Mass", Faces: [new SurfaceRecord(true, new(0, 0, -1), [], [new(2, 2, 7)])]),
                      "a category Gordium doesn't read"),
                     (new NearbyElement("d", "OST_DuctCurves", "Duct", GeometryFailed: true), "couldn't be read"),
                     (new NearbyElement("c", "OST_Ceilings", "Vault", Faces: [new SurfaceRecord(false, new(0, 0, 0), [], [new(2, 2, 9), new(4, 4, 9)])]),
                      "a curved face"),
                 })
        {
            var house = FakeHouse.Draw("1_ranch_compliant");
            var i = house.RoomIndex("bed1");
            house.Rooms[i] = house.Rooms[i] with { Over = [.. house.Rooms[i].Over!, element] };
            var read = InteriorReader.Read(house.Model());
            Assert.Null(Room(read, "bed1")!["ceilings"]);
            Assert.Contains(words, Note(read, "bed1", "ceilings"));
        }
        var empty = FakeHouse.Draw("1_ranch_compliant");
        var k = empty.RoomIndex("bed1");
        empty.Rooms[k] = empty.Rooms[k] with { Over = [] };
        Assert.Equal("nothing was found over it", Note(InteriorReader.Read(empty.Model()), "bed1", "ceilings"));
        // something with nothing drawn (the project base point, a model line) is nothing over it, whatever its category
        var point = FakeHouse.Draw("1_ranch_compliant");
        point.Rooms[k] = point.Rooms[k] with { Over = [.. point.Rooms[k].Over!, new NearbyElement("pbp", "OST_ProjectBasePoint", Faces: [])] };
        Assert.Equal([], Problems(point, InteriorReader.Read(point.Model())));
    }

    // ---- an escape window's clear opening -----------------------------------------------------------------------

    [Fact]
    public void A_confirmed_window_sends_the_makers_clear_opening_from_its_sill_line()
    {
        var read = InteriorReader.Read(FakeHouse.Draw("2_two_story_small_window").Model());
        var w5 = Opening(read, "w5")!;
        Assert.Equal(FakeHouse.Uid("bed3"), w5["room"]!.GetValue<string>());
        Assert.Equal("casement", w5["operation"]!.GetValue<string>());
        Assert.True(w5["escape"]!.GetValue<bool>());
        Assert.Equal(20.5 / 12, w5["stated_clear"]!["width"]!.GetValue<double>(), 12);
        Assert.Equal(12.0, w5["stated_clear"]!["bottom"]!.GetValue<double>(), 12);          // level 10 ft + sill 2 ft + 0
        Assert.Null(w5["frame"]);                                                            // never a frame or sash
        Assert.Null(w5["ground_outside"]);                                                   // no ground drawn
    }

    public static TheoryData<string, string> UnconfirmedWindows() => new()
    {
        { "no stamp", "isn't confirmed" },
        { "offset blank", "Clear offset (blank is not 0)" },
        { "offset 0 in a schedule", "Gordium: Clear offset" },
        { "source edited", "Gordium: Clear source" },
        { "operation changed", "Gordium: Operation" },
        { "duplicated", "another type" },
        { "resized", "the type's Width" },
        { "no type size", "own Width and Height" },
        { "stamp typed over", "can't be read" },
        { "mapped value changed", "the maker's parameter Rough Width" },
        { "opening an inch below the sill line", "-1 in from its sill line" },
        { "no wall opening", "no opening it cuts in a wall was found" },
        { "hosted in no wall", "no opening it cuts in a wall was found" },
        { "clear wider than the window", "doesn't fit inside the window as placed" },
        { "no geometry", "drawn geometry couldn't be read" },
    };

    [Theory]
    [MemberData(nameof(UnconfirmedWindows))]
    public void A_window_whose_clear_opening_cant_be_trusted_sends_none(string what, string words)
    {
        var house = FakeHouse.Draw("5_basement_window_well");
        var w = house.OpeningIndex("we2");
        var m = house.MarkedIndex("we2");
        var stamp = Marks.Text(house.Marked[m].Type[Marks.ClearConfirmed.Guid])!;
        switch (what)
        {
            case "no stamp": house.SetType("we2", Marks.ClearConfirmed, null); break;
            case "offset blank": house.SetType("we2", Marks.ClearOffset, null); break;
            case "offset 0 in a schedule":
                house.SetType("we2", Marks.ClearOffset, new MarkValue(true, Number: 0.25));
                Restamp(house, "we2");                                                    // confirmed at 3 in
                house.SetType("we2", Marks.ClearOffset, new MarkValue(true, Number: 0));  // then bulk-filled as 0
                break;
            case "source edited": house.SetType("we2", Marks.ClearSource, new MarkValue(true, Text: "another catalogue")); break;
            case "operation changed": house.SetType("we2", Marks.Operation, new MarkValue(true, Text: "Hopper")); break;
            case "duplicated": house.Marked[m] = house.Marked[m] with { TypeUniqueId = "type-copy" }; break;
            case "resized": house.Openings[w] = house.Openings[w] with { TypeWidth = 1.5 }; break;
            case "no type size": house.Openings[w] = house.Openings[w] with { TypeWidth = null }; break;
            case "stamp typed over": house.SetType("we2", Marks.ClearConfirmed, new MarkValue(true, Text: stamp[..20])); break;
            case "mapped value changed":
                house.Openings[w] = house.Openings[w] with { TypeLengths = new Dictionary<string, double> { ["Rough Width"] = 2.0 } };
                Restamp(house, "we2", mapped: "Rough Width");
                house.Openings[w] = house.Openings[w] with { TypeLengths = new Dictionary<string, double> { ["Rough Width"] = 1.75 } };
                break;
            case "opening an inch below the sill line":
                house.Openings[w] = house.Openings[w] with { WallOpening = house.Openings[w].WallOpening!.Select(p => p with { Z = p.Z - 1.0 / 12 }).ToList() };
                break;
            case "no wall opening": house.Openings[w] = house.Openings[w] with { WallOpening = null }; break;
            case "hosted in no wall": house.Openings[w] = house.Openings[w] with { HostIsWall = false }; break;
            case "clear wider than the window":
                house.SetType("we2", Marks.ClearWidth, new MarkValue(true, Number: 2.5));
                Restamp(house, "we2");
                break;
            case "no geometry": house.Openings[w] = house.Openings[w] with { Placed = null }; break;
        }
        var read = InteriorReader.Read(house.Model());
        Assert.Null(Opening(read, "we2")!["stated_clear"]);
        Assert.Contains(words, Note(read, "we2", "stated_clear"));
        Assert.NotNull(Opening(read, "we1")!["stated_clear"]);                            // its neighbour, untouched
        // so its clear opening and sill need review, never a pass
        Assert.Contains(Problems(house, read), p => p.Contains("we2 opening_net_clear_area not measured"));
    }

    private static void Restamp(FakeHouse house, string id, string? mapped = null)
    {
        var e = house.Marked[house.MarkedIndex(id)];
        var rec = house.Openings[house.OpeningIndex(id)];
        var now = InteriorReader.ClearNow(e, rec) with { MappedName = mapped, MappedValue = mapped is null ? null : rec.TypeLengths[mapped] };
        house.SetType(id, Marks.ClearConfirmed, new MarkValue(true, Text: ClearStamp.Make(now, "Fake Architect", FakeHouse.Confirmed)));
    }

    [Fact]
    public void A_stamp_is_never_made_half_way()
    {
        var full = new ClearValues("t", 2, 3, "Casement", 1.9, 2.9, 0, "catalogue");
        Assert.Null(ClearStamp.Why(ClearStamp.Make(full, "A", "2026-11-20"), full, new Dictionary<string, double>()));
        Assert.Throws<ArgumentException>(() => ClearStamp.Make(full with { ClearOffset = null }, "A", "2026-11-20"));
        Assert.Throws<ArgumentException>(() => ClearStamp.Make(full with { Width = null }, "A", "2026-11-20"));
        Assert.Throws<ArgumentException>(() => ClearStamp.Make(full, "", "2026-11-20"));
        Assert.Contains("isn't Gordium's stamp", ClearStamp.Why("{\"stamp\": \"x\"}", full, new Dictionary<string, double>()));
    }

    [Fact]
    public void An_escape_window_between_two_rooms_or_in_none_has_no_room()
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        var w = house.OpeningIndex("w1");
        house.Openings[w] = house.Openings[w] with { FromRoom = FakeHouse.Uid("bed2") };
        var read = InteriorReader.Read(house.Model());
        Assert.Null(Opening(read, "w1")!["room"]);
        Assert.Contains("between two rooms", Note(read, "w1", "room"));
        Assert.Contains(Problems(house, read), p => p.Contains("w1 opening_sill_height not measured"));
        house.Openings[w] = house.Openings[w] with { FromRoom = null, ToRoom = null };
        Assert.Contains("no room", Note(InteriorReader.Read(house.Model()), "w1", "room"));
    }

    /// <summary>GOD-202: Revit names a window's room at one calculation point, and a moved point (or a partition met
    /// within its width) names a room it isn't beside: Bedroom 2 then had Bedroom 1's window and passed BCNYS 1031.2
    /// with none of its own. The room is taken only where it is beside the window, on one side of its wall, at its
    /// middle and an inch in from each end; else no room, and words naming the rooms.</summary>
    [Fact]
    public void A_window_revit_puts_in_a_room_it_isnt_beside_has_no_room_and_says_which()
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        var w = house.OpeningIndex("w1");
        // its own room, in its own wall: still its room (no regression on an outside window)
        var plain = InteriorReader.Read(house.Model());
        Assert.Equal(FakeHouse.Uid("bed1"), Opening(plain, "w1")!["room"]!.GetValue<string>());
        Assert.Null(Opening(plain, "w1")!["room_unsure"]);
        Assert.Equal(FakeHouse.Uid("bed2"), Opening(plain, "w2")!["room"]!.GetValue<string>());
        // a moved Room Calculation Point: Revit says Bedroom 2, the window stands in Bedroom 1's wall
        house.Openings[w] = house.Openings[w] with { ToRoom = FakeHouse.Uid("bed2"), FromRoom = null };
        var moved = InteriorReader.Read(house.Model());
        Assert.Null(Opening(moved, "w1")!["room"]);
        var said = Opening(moved, "w1")!["room_unsure"]!.GetValue<string>();
        Assert.StartsWith("Revit puts it in Bedroom 2", said);
        Assert.Contains("beside Bedroom 1", said);
        Assert.Equal(said, Note(moved, "w1", "room"));
    }

    /// <summary>#681 round 5: a window or door Revit puts between two Rooms (a bedroom's door onto a balcony drawn as a
    /// Room) is sent between them, never as either one's: BCNYS 1031.2's opening must open "into a public way or to a
    /// yard or court that opens to a public way, or to an egress balcony that leads to a public way", which a balcony
    /// drawn as a Room isn't read to be, so the checker credits it to no room and every sleeping room's 1031.2 needs
    /// review (design_checker test_a_bedroom_s_opening_onto_a_balcony_drawn_as_a_room_never_passes_1031_2). The Setup
    /// page lists it under the bedroom (Served) only to be ticked; that never makes it the bedroom's here.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_opening_between_two_rooms_is_sent_between_them_never_as_either_rooms(bool bedroomFrom)
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        var w = house.OpeningIndex("w1");
        var (bed, other) = (FakeHouse.Uid("bed1"), FakeHouse.Uid("bed2"));
        house.Openings[w] = house.Openings[w] with { FromRoom = bedroomFrom ? bed : other, ToRoom = bedroomFrom ? other : bed };
        var read = InteriorReader.Read(house.Model());
        var o = Opening(read, "w1")!;
        Assert.Null(o["room"]);
        Assert.Equal(bedroomFrom ? [bed, other] : [other, bed], o["between_rooms"]!.AsArray().Select(x => x!.GetValue<string>()));
        Assert.StartsWith("it is between two rooms", Note(read, "w1", "room"));
    }

    /// <summary>GOD-202 follow-up: a room whose floor isn't walked (a partition set not to bound rooms stands in it) is
    /// still on the plan, so the rooms beside a window are read from every room's outline, never only those whose floor
    /// is read: Revit putting Bedroom 1's window in Bedroom 2 (a moved calculation point), Bedroom 2's floor unread,
    /// gave it to Bedroom 2; and Bedroom 1's floor unread, a window Revit gave Bedroom 2 within Bedroom 1's width wasn't
    /// seen beside Bedroom 1.</summary>
    [Theory]
    [InlineData("bed2")]
    [InlineData("bed1")]
    public void A_window_is_beside_a_room_whose_floor_isnt_read(string unread)
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        var i = house.Rooms.FindIndex(r => r.UniqueId == FakeHouse.Uid(unread));
        house.Rooms[i] = house.Rooms[i] with { Inside = [new NearbyElement("wall-x", "OST_Walls", "Partition")] };
        var w = house.OpeningIndex("w1");
        house.Openings[w] = house.Openings[w] with { ToRoom = FakeHouse.Uid("bed2"), FromRoom = null };
        var read = InteriorReader.Read(house.Model());
        Assert.Null(Room(read, unread)!["floor"]);                 // its floor not read, as the case asks
        Assert.Null(Opening(read, "w1")!["room"]);
        var said = Opening(read, "w1")!["room_unsure"]!.GetValue<string>();
        Assert.Contains("Bedroom 1", said);
    }

    /// <summary>A room on the plan whose outline can't be read (a curved segment) whose boundary reaches the window may
    /// be beside it: the window has no room, naming it, never Revit's room taken.</summary>
    [Fact]
    public void A_room_whose_outline_isnt_read_beside_a_window_leaves_it_no_room()
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        var w = house.OpeningIndex("w1");
        var host = house.Openings[w].Host;
        // Window 1 moved 6 ft along its wall to the partition (x 12): its far end along Bedroom 2's stretch of it
        Xyz Moved(Xyz p) => p with { X = p.X + 6 };
        var o = house.Openings[w];
        house.Openings[w] = o with
        {
            Location = Moved(o.Location!.Value), Placed = o.Placed!.Select(Moved).ToList(), WallOpening = o.WallOpening!.Select(Moved).ToList(),
            WallSides = o.WallSides!.Select(f => f with { Point = Moved(f.Point) }).ToList(),
        };
        // Bedroom 2's outline unread (a curve on a piece of it not along that wall)
        var i = house.Rooms.FindIndex(r => r.UniqueId == FakeHouse.Uid("bed2"));
        var loop = house.Rooms[i].Boundary![0];
        Assert.Contains(loop, x => x.Element == host);
        var k = loop.ToList().FindIndex(x => x.Element != host);
        house.Rooms[i] = house.Rooms[i] with { Boundary = [loop.Select((x, n) => n == k ? x with { IsLine = false } : x).ToList()] };
        var w1 = Opening(InteriorReader.Read(house.Model()), "w1")!;
        Assert.Null(w1["room"]);
        var said = w1["room_unsure"]!.GetValue<string>();
        Assert.Contains("may stand beside it too", said);
        Assert.Contains("Bedroom 2", said);
    }

    /// <summary>Review round 2: Revit's own room with its outline unread (a curved piece), or a placed room with no
    /// record at all, leaves the window no room, saying why.</summary>
    [Theory]
    [InlineData("curved")]
    [InlineData("no record")]
    public void Revits_room_unread_or_a_room_unrecorded_leaves_the_window_no_room(string how)
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        string expect;
        if (how == "curved")
        {
            var i = house.Rooms.FindIndex(r => r.UniqueId == FakeHouse.Uid("bed1"));
            var loop = house.Rooms[i].Boundary![0];
            house.Rooms[i] = house.Rooms[i] with { Boundary = [loop.Select((x, n) => n == 1 ? x with { IsLine = false } : x).ToList()] };
            expect = "outline on the plan isn't read, so whether it is beside";
        }
        else
        {
            house.Rooms.RemoveAll(r => r.UniqueId == FakeHouse.Uid("living"));
            expect = "may stand beside it too";
        }
        var w1 = Opening(InteriorReader.Read(house.Model()), "w1")!;
        Assert.Null(w1["room"]);
        Assert.Contains(expect, w1["room_unsure"]!.GetValue<string>());
    }

    /// <summary>Review round 2: a room across the window's wall (a sunroom) whose piece along its face is bounded by
    /// something else (a room separation line on the face, a finish wall joined to it), its outline read or not,
    /// leaves the window no room: its face piece, straight, near the window counts, whatever bounds it there (unread
    /// by a second loop outside its outline, every piece straight, so only the face piece can count). One 3 ft off
    /// the wall's outer face, far past its inner one, or past either of the window's ends along it, changes nothing (round 3: the box was unpinned).</summary>
    [Theory]
    [InlineData("separation-0-porch", false, 0.0, 0.0)]
    [InlineData("separation-0-porch", true, 0.0, 0.0)]
    [InlineData("finish-wall-1", true, 0.0, 0.0)]
    [InlineData("wall-0-ymin", true, 0.0, 0.0)]
    [InlineData("separation-0-porch", true, -3.0, 0.0)]
    [InlineData("separation-0-porch", true, 0.0, 5.0)]
    [InlineData("separation-0-porch", true, 0.0, -5.0)]
    [InlineData("separation-0-porch", true, 80.0, 0.0)]
    public void A_room_across_the_wall_leaves_the_window_no_room(string faceBy, bool unread, double dy, double dx)
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        var f = house.Fake;
        BoundarySegmentRecord Seg(double ax, double ay, double bx, double by, string el, bool line = true) =>
            new(f.Place(ax, ay, 0), f.Place(bx, by, 0), line, el);
        var uid = FakeHouse.Uid("porch");
        house.Marked.Add(new MarkedElement
        {
            UniqueId = uid, BuiltInCategory = Marks.Rooms, Name = "Sunroom", Number = "9",
            PhaseCreated = FakeHouse.LastPhase, Placement = RoomPlacement.Placed,
        });
        house.Rooms.Add(new RoomRecord
        {
            UniqueId = uid, Level = "Level 0", LevelElevation = f.Place(0, 0, 0).Z, BaseOffset = 0,
            Boundary = [[Seg(3 + dx, -6 + dy, 9 + dx, -6 + dy, "porch-wall-s"), Seg(9 + dx, -6 + dy, 9 + dx, -0.5 + dy, "porch-wall-e"),
                         Seg(9 + dx, -0.5 + dy, 3 + dx, -0.5 + dy, faceBy), Seg(3 + dx, -0.5 + dy, 3 + dx, -6 + dy, "porch-wall-w")],
                        .. (unread ? new[] { new List<BoundarySegmentRecord> { Seg(60, -60, 62, -60, "far"), Seg(62, -60, 62, -62, "far"),
                                                                             Seg(62, -62, 60, -62, "far"), Seg(60, -62, 60, -60, "far") } }
                                   : [])],
            Inside = [], Under = [], Over = [],
        });
        var w1 = Opening(InteriorReader.Read(house.Model()), "w1")!;
        if (dx != 0 || dy != 0)
        {
            Assert.Equal(FakeHouse.Uid("bed1"), w1["room"]?.GetValue<string>());
            return;
        }
        Assert.Null(w1["room"]);
        Assert.Contains("Sunroom", w1["room_unsure"]!.GetValue<string>());
    }

    /// <summary>A room whose outline isn't read leaves no room only to the windows its boundary may reach: one far along
    /// the same wall keeps its room (review: one room made every window on its facade unsure). Bedroom 2 unread by a
    /// second loop lying outside its outline (two pieces: RouteReader.HolesProblem), every piece straight, none near
    /// Window 1; a curved piece, whose bulge isn't read, may reach anywhere.</summary>
    [Fact]
    public void A_room_whose_outline_isnt_read_far_along_the_wall_changes_nothing()
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        var f = house.Fake;
        var i = house.Rooms.FindIndex(r => r.UniqueId == FakeHouse.Uid("bed2"));
        BoundarySegmentRecord Seg(double ax, double ay, double bx, double by) => new(f.Place(ax, ay, 0), f.Place(bx, by, 0), true, "far-wall");
        List<BoundarySegmentRecord> far = [Seg(60, 60, 62, 60), Seg(62, 60, 62, 62), Seg(62, 62, 60, 62), Seg(60, 62, 60, 60)];
        house.Rooms[i] = house.Rooms[i] with { Boundary = [house.Rooms[i].Boundary![0], far] };
        var read = InteriorReader.Read(house.Model());
        Assert.Equal(FakeHouse.Uid("bed1"), Opening(read, "w1")!["room"]?.GetValue<string>());
        // its own window has no room: Revit's room, its outline unread
        Assert.Null(Opening(read, "w2")!["room"]);
    }

    /// <summary>Review round 1: where a window stands in its wall is read without its type's width or its placement
    /// point (asked only of a door's clear opening): an instance-width family, a rough opening wider than the window and
    /// a frame, or a cut off its placement point, in its own room's wall, keeps its room.</summary>
    [Theory]
    [InlineData("no type width")]
    [InlineData("wide cut")]
    [InlineData("off its point")]
    public void A_window_whose_clear_opening_isnt_placed_keeps_its_room_beside_it(string how)
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        var w = house.OpeningIndex("w1");
        var o = house.Openings[w];
        house.Openings[w] = how switch
        {
            "no type width" => o with { TypeWidth = null },
            "wide cut" => o with { TypeWidth = 1.0 },
            _ => o with { Location = o.Location!.Value with { X = o.Location!.Value.X + 0.5 } },
        };
        var read = InteriorReader.Read(house.Model());
        Assert.Equal(FakeHouse.Uid("bed1"), Opening(read, "w1")!["room"]?.GetValue<string>());
        Assert.Null(Opening(read, "w1")!["room_unsure"]);
    }

    /// <summary>Review round 4: an opening not in a wall (a roof's skylight) is its room's where its placement point is
    /// within that room and no other room on its level; over the next room, or over no room, or with no point read, no
    /// room, naming the rooms. Its point is read in shared coordinates (round 5: a house turned and moved far out).</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_window_not_in_a_wall_is_its_room_by_its_placement_point(bool turned)
    {
        var house = turned ? FakeHouse.Draw("1_ranch_compliant", Transform3.TurnThenMove(Math.PI / 6, new Xyz(875_000.25, -12_345.5, 400.0)))
                           : FakeHouse.Draw("1_ranch_compliant");
        var w = house.OpeningIndex("w1");
        var o = house.Openings[w];
        JsonObject At(double x, double y)       // Window 1 (Bedroom 1's, at x 6 on its outside wall y 0) hosted in no wall
        {
            house.Openings[w] = o with { HostIsWall = false, Location = house.Fake.Place(x, y, 0) };
            return Opening(InteriorReader.Read(house.Model()), "w1")!;
        }
        // inside Bedroom 1, over no other room: its room
        Assert.Equal(FakeHouse.Uid("bed1"), At(6, 2)["room"]?.GetValue<string>());
        // over Bedroom 2 while Revit says Bedroom 1
        var over = At(18, 2);
        Assert.Null(over["room"]);
        Assert.Contains("Revit puts it in Bedroom 1", over["room_unsure"]!.GetValue<string>());
        Assert.Contains("over Bedroom 2", over["room_unsure"]!.GetValue<string>());
        // over no room at all (5 ft outside the house): never Revit's room
        var outside = At(6, -5);
        Assert.Null(outside["room"]);
        Assert.Contains("its placement point isn't within Bedroom 1", outside["room_unsure"]!.GetValue<string>());
        // no placement point read
        house.Openings[w] = o with { HostIsWall = false, Location = null };
        var none = Opening(InteriorReader.Read(house.Model()), "w1")!;
        Assert.Null(none["room"]);
        Assert.Contains("its placement point isn't read", none["room_unsure"]!.GetValue<string>());
    }

    [Fact]
    public void A_window_a_partition_meets_within_its_width_is_beside_both_rooms_and_neither_room_has_it()
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        var w = house.OpeningIndex("w1");
        // Window 1 moved 6 ft along its wall, its middle on the line between Bedroom 1 and Bedroom 2 (x 12): Revit keeps
        // Bedroom 1, but its far end stands beside Bedroom 2
        Xyz Moved(Xyz p) => p with { X = p.X + 6 };
        var o = house.Openings[w];
        house.Openings[w] = o with
        {
            Location = Moved(o.Location!.Value), Placed = o.Placed!.Select(Moved).ToList(), WallOpening = o.WallOpening!.Select(Moved).ToList(),
            WallSides = o.WallSides!.Select(f => f with { Point = Moved(f.Point) }).ToList(),
        };
        var read = InteriorReader.Read(house.Model());
        Assert.Null(Opening(read, "w1")!["room"]);
        var said = Opening(read, "w1")!["room_unsure"]!.GetValue<string>();
        // GOD-220: both rooms named alike, in their order along the wall, Revit's pick said apart
        Assert.StartsWith("it stands beside Bedroom 1 (1) and Bedroom 2 (2) in its wall (Revit puts it in Bedroom 1 (1))", said);
        // and the rooms it may be the escape opening of: those two, every one, never another bedroom
        var near = Opening(read, "w1")!["room_candidates"]!.AsArray().Select(n => n!.GetValue<string>()).ToHashSet();
        Assert.Equal(new HashSet<string> { FakeHouse.Uid("bed1"), FakeHouse.Uid("bed2") }, near);
    }

    /// <summary>GOD-220 (Setup): the openings Setup lists under no room are exactly the ones the check sends as no
    /// room's (<c>room_unsure</c>), with the same words: as drawn (Window 1 its bedroom's) and with Window 1 moved to
    /// the partition.</summary>
    [Fact]
    public void Setup_is_told_the_windows_whose_room_isnt_known_with_the_checks_words()
    {
        static Dictionary<string, string> Sent(RevitModel model) =>
            InteriorReader.Read(model).Interior["openings"]!.AsArray().Select(x => x!.AsObject())
                .Where(x => x["room_unsure"] is not null)
                .ToDictionary(x => x["id"]!.GetValue<string>(), x => x["room_unsure"]!.GetValue<string>());
        static Dictionary<string, string> Told(RevitModel model) => InteriorReader.RoomsUnsure(model).ToDictionary(kv => kv.Key, kv => kv.Value.Words);
        var drawn = FakeHouse.Draw("1_ranch_compliant").Model();
        Assert.Equal(Sent(drawn), Told(drawn));
        Assert.DoesNotContain(FakeHouse.Uid("w1"), Told(drawn).Keys);
        var moved = PartitionMidWidth().Model();
        Assert.Equal(Sent(moved), Told(moved));
        // and the rooms it may be in, the check's own room_candidates
        var candidates = Opening(InteriorReader.Read(moved), "w1")!["room_candidates"]!.AsArray().Select(x => x!.GetValue<string>()).ToHashSet();
        Assert.Equal(candidates, InteriorReader.RoomsUnsure(moved)[FakeHouse.Uid("w1")].Rooms!.ToHashSet());
    }

    /// <summary>GOD-220 review: Revit's own room is always among the rooms an unsure window may be in, even where its
    /// outline stops short of the strip beside the wall, past the 2 ft any room is reached by: never left out, so its
    /// bedroom needs review rather than failing on the window it may have. A read sunroom outside covers the outer face.</summary>
    [Fact]
    public void Revits_own_room_is_always_one_an_unsure_window_may_be_in()
    {
        var house = PartitionMidWidth();
        var f = house.Fake;
        BoundarySegmentRecord Seg(double ax, double ay, double bx, double by) => new(f.Place(ax, ay, 0), f.Place(bx, by, 0), true, "porch-wall");
        var uid = FakeHouse.Uid("porch");
        house.Marked.Add(new MarkedElement
        {
            UniqueId = uid, BuiltInCategory = Marks.Rooms, Name = "Sunroom", Number = "9",
            PhaseCreated = FakeHouse.LastPhase, Placement = RoomPlacement.Placed,
        });
        house.Rooms.Add(new RoomRecord
        {
            UniqueId = uid, Level = "Level 0", LevelElevation = f.Place(0, 0, 0).Z, BaseOffset = 0,
            Boundary = [[Seg(3, -6, 20, -6), Seg(20, -6, 20, -0.5), Seg(20, -0.5, 3, -0.5), Seg(3, -0.5, 3, -6)]],
            Inside = [], Under = [], Over = [],
        });
        var model = house.Model();
        var outlines = InteriorReader.Outlines(model);
        var bed1 = FakeHouse.Uid("bed1");
        // Bedroom 1's outline held 3 ft off the wall (past MayBeReach): its points nearest the window's wall moved in
        var o = outlines.Read[bed1];
        var low = o.Outer.Min(q => q.Y);
        outlines.Read[bed1] = o with { Outer = [.. o.Outer.Select(q => Math.Abs(q.Y - low) < 1e-6 ? new P2(q.X, q.Y + 3) : q)] };
        var rec = model.Interior!.Openings.Single(r => r.UniqueId == FakeHouse.Uid("w1"));
        var near = InteriorReader.MayBeRooms(model, rec, bed1, "window", outlines);
        Assert.NotNull(near);
        Assert.Contains(uid, near!);                       // the strip met the sunroom: the shift was on the window's wall
        Assert.Contains(bed1, near!);
    }

    /// <summary>GOD-220 review round 1: both bedrooms held 3 in off the wall's face (a lining wall joined to it), two
    /// porches outside covering the outer face, Revit's room a porch: both bedrooms are still rooms the window may be
    /// in (never dropped, so neither fails 1031.2 where it needs review).</summary>
    [Fact]
    public void Rooms_held_off_the_wall_by_a_lining_are_still_ones_an_unsure_window_may_be_in()
    {
        var house = PartitionMidWidth();
        var f = house.Fake;
        BoundarySegmentRecord Seg(double ax, double ay, double bx, double by) => new(f.Place(ax, ay, 0), f.Place(bx, by, 0), true, "porch-wall");
        void Porch(string key, double x0, double x1)
        {
            var uid = FakeHouse.Uid(key);
            house.Marked.Add(new MarkedElement { UniqueId = uid, BuiltInCategory = Marks.Rooms, Name = "Porch " + key, Number = key,
                PhaseCreated = FakeHouse.LastPhase, Placement = RoomPlacement.Placed });
            house.Rooms.Add(new RoomRecord { UniqueId = uid, Level = "Level 0", LevelElevation = f.Place(0, 0, 0).Z, BaseOffset = 0,
                Boundary = [[Seg(x0, -6, x1, -6), Seg(x1, -6, x1, -0.5), Seg(x1, -0.5, x0, -0.5), Seg(x0, -0.5, x0, -6)]],
                Inside = [], Under = [], Over = [] });
        }
        Porch("p1", 3, 12);
        Porch("p2", 12, 20);
        var model = house.Model();
        var outlines = InteriorReader.Outlines(model);
        foreach (var b in new[] { FakeHouse.Uid("bed1"), FakeHouse.Uid("bed2") })
        {
            var o = outlines.Read[b];
            var low = o.Outer.Min(q => q.Y);
            outlines.Read[b] = o with { Outer = [.. o.Outer.Select(q => Math.Abs(q.Y - low) < 1e-6 ? new P2(q.X, q.Y + 0.25) : q)] };
        }
        var rec = model.Interior!.Openings.Single(r => r.UniqueId == FakeHouse.Uid("w1"));
        var near = InteriorReader.MayBeRooms(model, rec, FakeHouse.Uid("p1"), "window", outlines);
        Assert.NotNull(near);
        Assert.Contains(FakeHouse.Uid("bed1"), near!);
        Assert.Contains(FakeHouse.Uid("bed2"), near!);
    }

    /// <summary>GOD-220 cold review: a partition with its own thickness meeting the window (Revit bounds the rooms at its
    /// finish faces, so its footprint is no room's) still sends the two rooms; an unroomed stretch of the window's width
    /// wider than an escape opening's least width (20 in) sends none.</summary>
    [Theory]
    [InlineData(4.5, true)]
    [InlineData(19.0, true)]
    [InlineData(22.0, false)]
    public void A_partition_with_thickness_still_names_both_rooms_a_wide_unroomed_stretch_none(double inches, bool named)
    {
        var model = PartitionMidWidth().Model();
        var outlines = InteriorReader.Outlines(model);
        var (bed1, bed2) = (FakeHouse.Uid("bed1"), FakeHouse.Uid("bed2"));
        // the shared edge at x 12 ft pulled back half the gap on each side
        var half = inches / 24;
        InteriorReader.RoomOutlines Pulled(InteriorReader.RoomOutlines r)
        {
            foreach (var (id, dx) in new[] { (bed1, -half), (bed2, half) })
            {
                var o = r.Read[id];
                var edge = id == bed1 ? o.Outer.Max(q => q.X) : o.Outer.Min(q => q.X);
                r.Read[id] = o with { Outer = [.. o.Outer.Select(q => Math.Abs(q.X - edge) < 1e-6 ? new P2(q.X + dx, q.Y) : q)] };
            }
            return r;
        }
        var rec = model.Interior!.Openings.Single(r => r.UniqueId == FakeHouse.Uid("w1"));
        var near = InteriorReader.MayBeRooms(model, rec, bed1, "window", Pulled(outlines));
        if (!named)
        {
            Assert.Null(near);
            return;
        }
        Assert.NotNull(near);
        Assert.Equal(new HashSet<string> { bed1, bed2 }, near!.ToHashSet());
    }

    /// <summary>Window 1 (26 in rough) moved 6 ft along its wall, a partition (Bedroom 1 | Bedroom 2, x 12) meeting it
    /// mid-width; <paramref name="further"/> ft more puts that much more of it before Bedroom 2.</summary>
    private static FakeHouse PartitionMidWidth(double further = 0)
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        var w = house.OpeningIndex("w1");
        Xyz Moved(Xyz p) => p with { X = p.X + 6 + further };
        var o = house.Openings[w];
        house.Openings[w] = o with
        {
            Location = Moved(o.Location!.Value), Placed = o.Placed!.Select(Moved).ToList(), WallOpening = o.WallOpening!.Select(Moved).ToList(),
            WallSides = o.WallSides!.Select(f => f with { Point = Moved(f.Point) }).ToList(),
        };
        return house;
    }

    /// <summary>GOD-220: the rooms an unsure window may be the escape opening of are sent only where they are all of
    /// them: never with a model linked in (its rooms aren't read), nor where an area beside it has no room read (it
    /// may open from there: Bedroom 2 left unread), nor where a room isn't read on the plan. The words are sent as before.</summary>
    [Theory]
    [InlineData("a link")]
    [InlineData("an unroomed area beside it")]
    [InlineData("a narrow unroomed area beside it")]
    [InlineData("a room not on the plan")]
    public void The_rooms_beside_an_unsure_window_are_sent_only_where_none_can_be_missing(string how)
    {
        // Bedroom 2's share of the opening: 22 in where it is left unroomed (more than an escape opening's least width,
        // 20 in, so the window may be that area's), 13 in where narrow (it can't be: Bedroom 1 alone is sent)
        var house = PartitionMidWidth(how == "an unroomed area beside it" ? 0.75 : 0);
        var bed2 = FakeHouse.Uid("bed2");
        switch (how)
        {
            case "a link":
                house.Links.Add(new InteriorLink("link-1", "Neighbour.rvt", true, null, 4, 2, false));
                break;
            case "an unroomed area beside it":
            case "a narrow unroomed area beside it":
                house.Rooms.RemoveAll(r => r.UniqueId == bed2);
                house.Marked.RemoveAll(m => m.UniqueId == bed2);
                break;
            default:
                var m = house.MarkedIndex("living");          // a room elsewhere not enclosed: no room left out is shown
                house.Marked[m] = house.Marked[m] with { Placement = RoomPlacement.NotEnclosed };
                break;
        }
        var model = house.Model();
        var w1 = Opening(InteriorReader.Read(model), "w1");
        if (how == "a link")
        {
            // a link leaves every opening unread before this (nothing sent); the rule itself never narrows with one
            Assert.Null(w1);
            var rec = model.Interior!.Openings.Single(r => r.UniqueId == FakeHouse.Uid("w1"));
            Assert.Null(InteriorReader.MayBeRooms(model, rec, FakeHouse.Uid("bed1"), "window", InteriorReader.Outlines(model)));
            return;
        }
        Assert.Null(w1!["room"]);
        Assert.NotNull(w1["room_unsure"]);
        if (how == "a narrow unroomed area beside it")
            Assert.Equal([FakeHouse.Uid("bed1")], w1["room_candidates"]!.AsArray().Select(n => n!.GetValue<string>()));
        else
            Assert.Null(w1["room_candidates"]);
    }

    /// <summary>A room of another level in the same place on the plan is one it may be only where it reaches the window in
    /// height (a room two stories tall is never left out); a bedroom on the story above or below never is (the live eval
    /// of 2026-12-25: WN09 on Level 1 named 204-1 to 304-2), nor one whose height isn't read. The strip beside it is still
    /// roomed by rooms on its own level.</summary>
    [Theory]
    [InlineData("above", false)]
    [InlineData("below", false)]
    [InlineData("tall from below", true)]
    [InlineData("height not read", false)]
    public void A_room_of_another_level_is_one_an_unsure_window_may_be_in_only_where_it_reaches_it(string how, bool named)
    {
        var house = PartitionMidWidth();
        var bed2 = house.Rooms.Single(r => r.UniqueId == FakeHouse.Uid("bed2"));
        var w1 = house.Openings.Single(o => o.UniqueId == FakeHouse.Uid("w1"));
        var zs = (w1.WallOpening ?? w1.Placed!).Select(q => q.Z).ToList();
        var floor = bed2.LevelElevation!.Value;
        var story = 10.0;                                                    // a story's height, well over the window's
        var other = how switch
        {
            "above" => bed2 with { LevelElevation = floor + story, BaseOffset = 0, UnboundedHeight = story },
            "below" => bed2 with { LevelElevation = floor - story, BaseOffset = 0, UnboundedHeight = story - 0.5 },
            "tall from below" => bed2 with { LevelElevation = floor - story, BaseOffset = 0, UnboundedHeight = story + zs.Max() - floor },
            _ => bed2 with { LevelElevation = floor + story, UnboundedHeight = null },
        };
        Assert.True(zs.Max() < floor + story && zs.Min() > floor, "the window is within its own story");
        house.Rooms.Add(other with { UniqueId = "uid-other", Level = "Level 10", LevelId = "level-10" });
        var mark = house.Marked.Single(m => m.UniqueId == FakeHouse.Uid("bed2"));
        house.Marked.Add(mark with { UniqueId = "uid-other", Number = "99" });
        var near = Opening(InteriorReader.Read(house.Model()), "w1")!["room_candidates"]!.AsArray()
            .Select(n => n!.GetValue<string>()).ToHashSet();
        var expected = new HashSet<string> { FakeHouse.Uid("bed1"), FakeHouse.Uid("bed2") };
        if (named)
            expected.Add("uid-other");
        Assert.Equal(expected, near);
    }

    /// <summary>The area a room's outline shares with a strip: a concave loop clipped edge by edge (an L round the
    /// strip's corner, a notch over it), never its points alone.</summary>
    [Fact]
    public void A_rooms_share_of_a_strip_is_its_area_over_it()
    {
        List<P2> Sq(double x0, double y0, double x1, double y1) => [new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1)];
        var strip = Sq(0, 0, 3, 1);
        Assert.Equal(3.0, InteriorReader.Shared(Sq(-1, -1, 4, 2), strip), 9);
        Assert.Equal(0.5, InteriorReader.Shared(Sq(2.5, -1, 4, 2), strip), 9);
        // an L whose notch takes the middle third of the strip away
        List<P2> notch = [new(-1, -1), new(4, -1), new(4, 2), new(2, 2), new(2, 0.5), new(1, 0.5), new(1, 2), new(-1, 2)];
        Assert.Equal(3.0 - 0.5, InteriorReader.Shared(notch, strip), 9);
        // clockwise or not, the same
        Assert.Equal(3.0 - 0.5, InteriorReader.Shared(notch.AsEnumerable().Reverse().ToList(), strip), 9);
        Assert.Equal(0.0, InteriorReader.Shared(Sq(5, 5, 6, 6), strip), 9);
    }

    [Fact]
    public void A_demolished_window_marked_as_an_escape_opening_is_not_read()
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        var m = house.MarkedIndex("w1");
        house.Marked[m] = house.Marked[m] with { PhaseDemolished = FakeHouse.LastPhase };
        var read = InteriorReader.Read(house.Model());
        Assert.Null(Opening(read, "w1"));
        Assert.Contains(Problems(house, read), p => p.Contains("w1 wasn't measured"));
    }

    [Fact]
    public void A_door_is_an_opening_with_its_marks_and_no_clear_opening_yet()
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        house.Marked.Add(new MarkedElement
        {
            UniqueId = "door-1", BuiltInCategory = Marks.Doors, Name = "36 x 80", Family = "Single", PhaseCreated = FakeHouse.LastPhase,
            Instance = new Dictionary<Guid, MarkValue> { [Marks.EscapeOpening.Guid] = new(true, 0), [Marks.ExitDoor.Guid] = new(true, 1) },
            Type = new Dictionary<Guid, MarkValue> { [Marks.Operation.Guid] = new(true, Text: "Side-hinged door") },
        });
        house.Openings.Add(new OpeningRecord { UniqueId = "door-1", ToRoom = FakeHouse.Uid("living"), HostIsWall = true });
        var read = InteriorReader.Read(house.Model());
        var door = read.Interior["openings"]!.AsArray().Single(o => o!["id"]!.GetValue<string>() == "door-1")!;
        Assert.Equal("side_hinged_door", door["operation"]!.GetValue<string>());
        Assert.False(door["escape"]!.GetValue<bool>());
        Assert.Null(door["stated_clear"]);                     // as an escape opening: its bottom isn't stated
        // as a door (step 5): its marks, and no clear opening its type doesn't confirm
        var asDoor = read.Interior["doors"]!.AsArray().Single(o => o!["id"]!.GetValue<string>() == "door-1")!;
        Assert.True(asDoor["exit"]!.GetValue<bool>());
        Assert.Equal("side_hinged", asDoor["operation"]!.GetValue<string>());
        Assert.Null(asDoor["stated_clear"]);
        Assert.Contains(read.Notes, n => n.Part == "door-1" && n.Field == "doors.stated_clear" && n.Why.Contains("isn't confirmed"));
    }

    // ---- the pieces of floor on no slab, as sent (review round 4 of #433) ------------------------------------------

    private static List<P2> Ring(params (double X, double Y)[] p) => p.Select(q => new P2(q.X, q.Y)).ToList();

    [Fact]
    public void A_piece_of_floor_on_no_slab_that_crosses_itself_is_sent_as_its_hull_a_simple_outline()
    {
        // a bowtie with lobes of unequal size (Europa round 7's New Dining: the cut's corners meeting)
        var bowtie = Ring((0, 0), (2, 2), (2, 0), (0, 1));
        Assert.False(PlanGeometry.IsSimple(bowtie));
        var sent = Assert.Single(InteriorReader.UncoveredPieces([bowtie]));
        Assert.True(PlanGeometry.IsSimple(sent));
        Assert.Equal(PlanGeometry.Area(RouteReader.Hull(bowtie)!), PlanGeometry.Area(sent), 9);
        Assert.Equal(3.0, PlanGeometry.Area(sent), 9);                // the hull (0,0) (2,0) (2,2) (0,1): holds the whole piece
    }

    [Fact]
    public void A_piece_of_floor_on_no_slab_with_no_area_is_left_out()
    {
        Assert.Empty(InteriorReader.UncoveredPieces([Ring((0, 0), (1, 0), (2, 0))]));             // a seam cut to a line
        Assert.Empty(InteriorReader.UncoveredPieces([Ring((0, 0), (1, 0), (2, 0), (3, 0))]));     // one that also crosses itself
        Assert.Empty(InteriorReader.UncoveredPieces([Ring((0, 0), (1, 0))]));
    }

    [Fact]
    public void A_simple_piece_of_floor_on_no_slab_is_sent_unchanged()
    {
        var square = Ring((0, 0), (1, 0), (1, 1), (0, 1));
        var tiny = Ring((5, 5), (5.001, 5), (5.001, 5.001));
        var sent = InteriorReader.UncoveredPieces([square, tiny]);
        Assert.Equal(2, sent.Count);
        Assert.Same(square, sent[0]);
        Assert.Same(tiny, sent[1]);
    }

    [Fact]
    public void A_bowtie_whose_lobes_cancel_is_sent_as_its_hull_never_left_out()
    {
        // two equal lobes winding opposite ways: its signed area is 0, yet it holds 2 sq ft of floor on no slab
        var bowtie = Ring((0, 0), (2, 2), (2, 0), (0, 2));
        Assert.Equal(0.0, PlanGeometry.Area(bowtie), 12);
        var sent = Assert.Single(InteriorReader.UncoveredPieces([bowtie]));
        Assert.True(PlanGeometry.IsSimple(sent));
        Assert.Equal(4.0, PlanGeometry.Area(sent), 9);
    }
}
