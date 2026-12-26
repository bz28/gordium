using System.Text.Json.Nodes;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The ground just outside each window, and each door whose type's clear height is confirmed (its clear bottom
/// then bounded, InteriorReader.DoorBottom) (<c>openings[].ground_outside</c>, GroundReader), read from a
/// Toposolid the architect states shows the finished ground (Gordium: Toposolid is finished ground): RCNYS R202 "GRADE.
/// The finished ground level adjoining the building at all exterior walls", read 1 in beyond the wall's outer face at
/// each end of the opening and its middle. From it the measuring works out whether an escape opening is below grade and
/// how deep its well is at least; a mark the architect sets wins, and one the ground contradicts needs review. With no
/// ground drawn nothing changes. The houses are test_data/interior_houses (house 1's windows' clear bottoms 2.5 ft and
/// 2 ft over a floor at 0; house 5's basement windows' at -5 ft and -4 1/6 ft).</summary>
public sealed class GroundTests
{
    private static JsonObject Opening(InteriorReadResult read, string id) =>
        read.Interior["openings"]!.AsArray().Select(o => o!.AsObject()).Single(o => o["id"]!.GetValue<string>() == FakeHouse.Uid(id));

    private static List<double>? Ground(InteriorReadResult read, string id) =>
        Opening(read, id)["ground_outside"]?.AsArray().Select(z => z!.GetValue<double>()).ToList();

    private static string? Why(InteriorReadResult read, string id) =>
        read.Notes.SingleOrDefault(n => n.Part == FakeHouse.Uid(id) && n.Field == "ground_outside")?.Why;

    private static FakeHouse Drawn(string house, Func<double, double, double> z, bool? finished = true, string by = "Fake Architect")
    {
        var h = FakeHouse.Draw(house, by: by);
        h.Grounds = [h.Toposolid(z)];
        h.FinishedGround(finished);
        return h;
    }

    private static void SetMark(FakeHouse house, string id, MarkDefinition mark, MarkValue value)
    {
        var i = house.MarkedIndex(id);
        house.Marked[i] = house.Marked[i] with { Instance = new Dictionary<Guid, MarkValue>(house.Marked[i].Instance) { [mark.Guid] = value } };
    }

    /// <summary>The measuring's escape opening, run on the description the reader sends.</summary>
    private static JsonNode Measured(InteriorReadResult read, string id)
    {
        var path = Path.Combine(Path.GetTempPath(), $"gordium_ground_{Guid.NewGuid():N}.json");
        File.WriteAllText(path, read.Interior.ToJsonString());
        try
        {
            const string Code = "import json, sys\nfrom model_measurement.interior import measure\n" +
                                "d = json.load(open(sys.argv[1], encoding='utf-8'))\n" +
                                "p = [p for p in measure(d)['parts']['emergency_escape_opening'] if p['id'] == sys.argv[2]][0]\n" +
                                "print(json.dumps({'m': p['measures'], 'not': p['not_measured'], 'confirm': p.get('confirm', {})}))";
            return JsonNode.Parse(Env.RunCode(Code, path, FakeHouse.Uid(id)))!;
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ---- the five fixtures ------------------------------------------------------------------------------------------

    /// <summary>Sloped ground, rising along the wall: the ground is read at each end and the middle (1/2 ft per ft
    /// along x, 2.5 ft at the window's middle), and over one end it stands above the clear bottom, so the opening is
    /// below grade there.</summary>
    [Fact]
    public void Sloped_ground_is_read_at_each_end_and_the_middle_and_over_one_end_is_below_grade()
    {
        var read = InteriorReader.Read(Drawn("1_ranch_compliant", (x, _) => 2.5 + (x - 6) / 2).Model());
        var at = Ground(read, "w1")!;
        Assert.Equal(3, at.Count);
        var half = 2.1666666666666665 / 2 / 2;                         // half the window's width, at 1/2 ft per ft
        Assert.Equal([2.5 - half, 2.5, 2.5 + half], at.Select(z => Math.Round(z, 9)).ToList(), (a, b) => Math.Abs(a - b) < 1e-9);
        var m = Measured(read, "w1");
        Assert.True(m["m"]!["opening_below_grade"]!.GetValue<bool>());
        // 6.5 in over the bottom: at least 6.5 in deep, which settles nothing (not past 44 in)
        Assert.Null(m["m"]!["area_well_depth"]);
        Assert.Contains("6.5 in above its clear opening's bottom, so the well is at least that deep", m["not"]!["area_well_depth"]!.GetValue<string>());
    }

    /// <summary>A window above grade: flat finished ground at 0 under a clear bottom 2.5 ft up.</summary>
    [Fact]
    public void The_ground_beside_a_room_not_read_on_its_level_is_never_read_as_outside()
    {
        // review rounds 1 and 2 of the unplaced Rooms PR: a Room not enclosed has no floor read, and the ground past a
        // window on its level was read as the outside's; it may be that Room (the house's rooms have no level given,
        // so it may be on any)
        var house = Drawn("1_ranch_compliant", (_, _) => 0);
        Assert.NotNull(Ground(InteriorReader.Read(house.Model()), "w1"));
        var i = house.MarkedIndex("living");
        house.Marked[i] = house.Marked[i] with { Placement = RoomPlacement.NotEnclosed };
        var read = InteriorReader.Read(house.Model());
        var openings = read.Interior["openings"]!.AsArray().Select(o => o!.AsObject()).ToList();
        Assert.All(openings, o => Assert.Null(o["ground_outside"]));   // no ground read beside it, on any level
        Assert.Contains(read.Notes, n => n.Field == "ground_outside" && n.Why.Contains("isn't read there", StringComparison.Ordinal));
    }

    [Fact]
    public void A_window_above_the_ground_is_measured_not_below_grade()
    {
        var read = InteriorReader.Read(Drawn("1_ranch_compliant", (_, _) => 0).Model());
        Assert.Equal([0.0, 0.0, 0.0], Ground(read, "w1"));
        Assert.Null(Why(read, "w1"));
        var m = Measured(read, "w1");
        Assert.False(m["m"]!["opening_below_grade"]!.GetValue<bool>());
        Assert.Null(m["m"]!["area_well_depth"]);
    }

    /// <summary>A window below grade: house 5's basement window, its clear bottom 60 in under finished ground at 0:
    /// below grade, and its well at least 60 in deep, handed to the rules as a reading to confirm.</summary>
    [Fact]
    public void A_basement_window_under_the_ground_is_below_grade_and_its_well_at_least_as_deep()
    {
        var read = InteriorReader.Read(Drawn("5_basement_window_well", (_, _) => 0).Model());
        Assert.Equal([0.0, 0.0, 0.0], Ground(read, "we1"));
        var m = Measured(read, "we1");
        Assert.True(m["m"]!["opening_below_grade"]!.GetValue<bool>());
        Assert.Equal(60.0, m["m"]!["area_well_depth"]!.GetValue<double>(), 6);
        Assert.StartsWith("Gordium's reading: an area well's floor is at or below the bottom", m["confirm"]!["area_well_depth"]!.GetValue<string>());
    }

    /// <summary>No Toposolid: nothing changes (no ground sent, nothing said), and the marks are what the rules use.</summary>
    [Fact]
    public void With_no_ground_drawn_nothing_changes()
    {
        var before = InteriorReader.Read(FakeHouse.Draw("5_basement_window_well").Model());
        Assert.Null(Ground(before, "we1"));
        Assert.DoesNotContain(before.Notes, n => n.Field == "ground_outside");
        var empty = FakeHouse.Draw("5_basement_window_well");
        empty.Grounds = [];
        empty.FinishedGround(true);
        var read = InteriorReader.Read(empty.Model());
        Assert.Equal(before.Interior.ToJsonString(), read.Interior.ToJsonString());
        Assert.Equal(before.Notes.Select(n => (n.Part, n.Field, n.Why)), read.Notes.Select(n => (n.Part, n.Field, n.Why)));
        // a ground demolished in the design checked is none too
        var gone = FakeHouse.Draw("5_basement_window_well");
        gone.Grounds = [gone.Toposolid((_, _) => 0) with { PhaseDemolished = FakeHouse.LastPhase }];
        gone.FinishedGround(true);
        Assert.Equal(before.Interior.ToJsonString(), InteriorReader.Read(gone.Model()).Interior.ToJsonString());
        // and the marks reach the rules as before
        SetMark(empty, "we1", Marks.BelowGrade, new(true, 1));
        var m = Measured(InteriorReader.Read(empty.Model()), "we1");
        Assert.True(m["m"]!["opening_below_grade"]!.GetValue<bool>());
        Assert.Null(m["m"]!["area_well_depth"]);
    }

    /// <summary>A mark that disagrees with the ground: house 5's window marked not below grade, 60 in under the
    /// finished ground: neither is used, the reason naming both.</summary>
    [Fact]
    public void A_mark_the_ground_contradicts_is_needs_review_naming_both()
    {
        var house = Drawn("5_basement_window_well", (_, _) => 0);
        SetMark(house, "we1", Marks.BelowGrade, new(true, 0));
        SetMark(house, "we1", Marks.WellDepth, new(true, Number: 3.0));          // 36 in, under the 60 the ground shows
        var m = Measured(InteriorReader.Read(house.Model()), "we1");
        Assert.Null(m["m"]!["opening_below_grade"]);
        Assert.Contains("is stated not to be below the adjacent grade, yet the model shows the ground outside it at 0 in, above its clear opening's bottom",
                        m["not"]!["opening_below_grade"]!.GetValue<string>());
        Assert.Null(m["m"]!["area_well_depth"]);
        Assert.Contains("states its area well's vertical depth as 36 in, yet the model shows the ground outside it 60 in above",
                        m["not"]!["area_well_depth"]!.GetValue<string>());
        // a mark the ground agrees with wins, and a deeper stated well is the architect's
        SetMark(house, "we1", Marks.BelowGrade, new(true, 1));
        SetMark(house, "we1", Marks.WellDepth, new(true, Number: 5.5));
        m = Measured(InteriorReader.Read(house.Model()), "we1");
        Assert.True(m["m"]!["opening_below_grade"]!.GetValue<bool>());
        Assert.Equal(66.0, m["m"]!["area_well_depth"]!.GetValue<double>(), 6);
        Assert.Null(m["confirm"]!["area_well_depth"]);
    }

    // ---- never a guess ---------------------------------------------------------------------------------------------

    [Fact]
    public void A_toposolid_not_stated_to_be_the_finished_ground_isnt_read_and_an_escape_opening_says_why()
    {
        foreach (var said in new bool?[] { null, false })
        {
            var read = InteriorReader.Read(Drawn("5_basement_window_well", (_, _) => 0, said).Model());
            Assert.Null(Ground(read, "we1"));
            Assert.StartsWith("Gordium: Toposolid is finished ground isn't Yes on Project Information, so the ground drawn (Toposolid \"Finished grade\") isn't read",
                              Why(read, "we1"));
        }
    }

    /// <summary>A well cut into the ground (the ground at the face 5 ft lower than 3 ft out), or ground rising toward
    /// the wall: which ground adjoins the opening isn't clear, so none is sent (the well's floor at the face would make
    /// a buried window look above grade).</summary>
    [Fact]
    public void Ground_rising_away_from_the_wall_is_never_read_as_the_ground_at_the_face()
    {
        // house 5's window wall is at y = 0, its outside toward -y
        var deep = FakeHouse.Draw("5_basement_window_well");
        deep.Grounds = [deep.Toposolid((_, y) => y > -3.25 ? -5.5 : 0, ys: [-3.3, -3.2])];
        deep.FinishedGround(true);
        var cut = InteriorReader.Read(deep.Model());
        Assert.Null(Ground(cut, "we1"));
        Assert.Contains("the ground rises 66 in from its wall's face to 3 ft out (an area well cut into the ground, or ground sloping toward the wall)", Why(cut, "we1"));
        var rising = InteriorReader.Read(Drawn("5_basement_window_well", (_, y) => -y / 10).Model());
        Assert.Null(Ground(rising, "we1"));
        Assert.Contains("the ground rises", Why(rising, "we1"));
        // falling away is the usual: the ground at the face is read
        var falling = InteriorReader.Read(Drawn("5_basement_window_well", (_, y) => y / 10).Model());
        Assert.NotNull(Ground(falling, "we1"));
    }

    [Fact]
    public void Something_standing_over_the_ground_outside_it_leaves_the_ground_unread()
    {
        var house = Drawn("5_basement_window_well", (_, _) => 0);
        var i = house.OpeningIndex("we1");
        var well = new NearbyElement("well-1", "OST_GenericModel", "Area well", Box: new RevitBox(
            house.Fake.Place(2, -4, -6), house.Fake.Place(5.5, -0.2, 0.5)));
        house.Openings[i] = house.Openings[i] with { Around = [well] };
        var read = InteriorReader.Read(house.Model());
        Assert.Null(Ground(read, "we1"));
        Assert.Equal("GenericModel \"Area well\" stands over the ground outside it, so what the finished grade is there isn't known",
                     Why(read, "we1"));
        // the window's own box and its own wall are never what stands outside it; one gone in the design checked isn't
        house.Openings[i] = house.Openings[i] with
        {
            Around = [well with { UniqueId = house.Openings[i].UniqueId }, well with { UniqueId = house.Openings[i].Host! },
                      well with { UniqueId = "gone", PhaseDemolished = FakeHouse.LastPhase }],
        };
        Assert.NotNull(Ground(InteriorReader.Read(house.Model()), "we1"));
        // nothing looked for: not read
        house.Openings[i] = house.Openings[i] with { Around = null };
        Assert.Equal("what stands outside it couldn't be looked for, so the ground there isn't read", Why(InteriorReader.Read(house.Model()), "we1"));
    }

    [Fact]
    public void Two_grounds_over_one_point_are_read_only_as_a_subdivision_on_its_host()
    {
        var house = Drawn("5_basement_window_well", (_, _) => 0);
        house.Grounds!.Add(house.Toposolid((_, _) => 0.1, "topo-2", "Old grade"));
        var read = InteriorReader.Read(house.Model());
        Assert.Null(Ground(read, "we1"));
        Assert.Contains("two grounds are drawn just outside it (Toposolid \"Old grade\" at 0.1 ft, Toposolid \"Finished grade\" at 0 ft)", Why(read, "we1"));
        house.Grounds[1] = house.Grounds[1] with { Host = "topo-1", Name = "Path" };      // a path on the grade
        Assert.Equal([0.1, 0.1, 0.1], Ground(InteriorReader.Read(house.Model()), "we1")!.Select(z => Math.Round(z, 9)));
    }

    [Fact]
    public void A_ground_whose_edge_or_geometry_isnt_there_leaves_the_ground_unread()
    {
        var house = Drawn("5_basement_window_well", (_, _) => 0);
        house.Grounds = [house.Toposolid((_, _) => 0, reach: 2)];                           // ends 2 ft from the origin
        Assert.Contains("no finished ground is drawn", Why(InteriorReader.Read(house.Model()), "we1"));
        house.Grounds = [house.Toposolid((_, _) => 0) with { Triangles = null }];
        Assert.Equal("the geometry of the ground Toposolid \"Finished grade\" couldn't be read, so no ground is read", Why(InteriorReader.Read(house.Model()), "we1"));
    }

    // ---- review round 1 ---------------------------------------------------------------------------------------------

    /// <summary>A bump or a dip of the ground between the three places read (a point of the Toposolid a quarter of the
    /// way along house 1's window, x = 5.5; its clear bottom at 2.5 ft): the highest and lowest along the whole width
    /// are sent too, so a bump over the bottom is below grade, and a dip more than 44 in under it is no grade-floor
    /// opening (before: three places at 2 ft, read as above grade).</summary>
    [Theory]
    [InlineData(3.0, true)]
    [InlineData(-2.0, false)]
    public void A_bump_or_a_dip_between_the_places_read_is_sent_too(double peak, bool below)
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        house.Grounds = [house.Toposolid((x, _) => Math.Abs(x - 5.5) < 1e-9 ? peak : 2.0, xs: [5.0, 5.5, 6.0])];
        house.FinishedGround(true);
        var read = InteriorReader.Read(house.Model());
        var at = Ground(read, "w1")!;
        Assert.Contains(at, z => Math.Abs(z - peak) < 1e-9);
        var m = Measured(read, "w1");
        if (below)
            Assert.True(m["m"]!["opening_below_grade"]!.GetValue<bool>());
        else
        {
            Assert.False(m["m"]!["opening_below_grade"]!.GetValue<bool>());
            Assert.Null(m["m"]!["opening_at_grade"]);               // within 44 in of 2 ft, not of -2 ft: mixed
        }
    }

    /// <summary>Something narrower than the places read apart, standing between them (a step 4 in wide in front of
    /// house 1's window, between its end, x 4.92, and its middle, x 6): what stands over the ground is looked for over
    /// the whole of the outside, never only at the places read.</summary>
    [Fact]
    public void Something_standing_between_the_places_read_is_found()
    {
        var house = Drawn("1_ranch_compliant", (_, _) => 0);
        var i = house.OpeningIndex("w1");
        var step = new NearbyElement("step-1", "OST_GenericModel", "Step", Box: new RevitBox(
            house.Fake.Place(5.2, -2.5, -0.2), house.Fake.Place(5.53, -1.5, 0.6)));
        house.Openings[i] = house.Openings[i] with { Around = [step] };
        var read = InteriorReader.Read(house.Model());
        Assert.Null(Ground(read, "w1"));
        Assert.Equal("GenericModel \"Step\" stands over the ground outside it, so what the finished grade is there isn't known", Why(read, "w1"));
        // above the window's top it stands over nothing that matters to it
        house.Openings[i] = house.Openings[i] with { Around = [step with { Box = new RevitBox(house.Fake.Place(5.2, -2.5, 6), house.Fake.Place(5.53, -1.5, 7)) }] };
        Assert.NotNull(Ground(InteriorReader.Read(house.Model()), "w1"));
    }

    /// <summary>A Room's box (an L-shaped room's covers the ground outside a wall), an area's or a line's is never
    /// something standing over the ground.</summary>
    [Theory]
    [InlineData("OST_Rooms")]
    [InlineData("OST_Areas")]
    [InlineData("OST_RoomSeparationLines")]
    [InlineData("OST_Lines")]
    public void A_rooms_box_or_a_lines_is_never_something_standing_over_the_ground(string category)
    {
        var house = Drawn("5_basement_window_well", (_, _) => 0);
        var i = house.OpeningIndex("we1");
        house.Openings[i] = house.Openings[i] with
        {
            Around = [new NearbyElement("room-box", category, "Bedroom", Box: new RevitBox(house.Fake.Place(-20, -20, -10), house.Fake.Place(20, 20, 10)))],
        };
        Assert.NotNull(Ground(InteriorReader.Read(house.Model()), "we1"));
    }

    [Fact]
    public void A_test_stamps_clear_height_never_bounds_a_doors_clear_bottom()
    {
        // GOD-74 live re-check: a test stamp's size is made up, so never a bound on where the door's clear bottom is
        var house = Drawn("1_ranch_compliant", (_, _) => 1.0, by: ClearStamp.TestBy);
        var i = house.OpeningIndex("d1");
        house.Openings[i] = house.Openings[i] with
        {
            WallSides = [new WallFace(house.Fake.Place(7.666666666666666, 25.5, 0), house.Fake.Place(0, 1, 0) - house.Fake.Place(0, 0, 0)),
                         new WallFace(house.Fake.Place(7.666666666666666, 25, 0), house.Fake.Place(0, -1, 0) - house.Fake.Place(0, 0, 0))],
            Around = [],
        };
        SetMark(house, "d1", Marks.EscapeOpening, new(true, 1));
        SetMark(house, "living", Marks.SleepingRoom, new(true, 1));
        var read = InteriorReader.Read(house.Model());
        Assert.Null(Opening(read, "d1")["clear_bottom_between"]);
        Assert.StartsWith("its clear height rests on a test stamp", Why(read, "d1"));
    }

    /// <summary>A door's threshold isn't drawn, so its clear bottom is bounded (InteriorReader.DoorBottom): at least the
    /// door's own bottom, at most its top less its confirmed clear height. House 1's d1 (its type's clear height
    /// confirmed, 6 ft 8 in, as tall as the door: bounds 0 to 0) sends its ground and bounds, and the measuring settles
    /// below grade from them; d2 (none confirmed) sends no ground, and says why.</summary>
    [Theory]
    [InlineData(1.0, true)]
    [InlineData(-0.5, false)]
    public void A_doors_ground_is_sent_with_its_clear_bottoms_bounds(double at, bool below)
    {
        var house = Drawn("1_ranch_compliant", (_, _) => at);
        // the doors' wall faces, as the windows' (the room's at the centre line, the outside one a wall's thickness out
        // toward +y): without them no door could be placed
        foreach (var (d, x) in new[] { ("d1", 7.666666666666666), ("d2", 15.333333333333332) })
        {
            var i = house.OpeningIndex(d);
            house.Openings[i] = house.Openings[i] with
            {
                WallSides = [new WallFace(house.Fake.Place(x, 25.5, 0), house.Fake.Place(0, 1, 0) - house.Fake.Place(0, 0, 0)),
                             new WallFace(house.Fake.Place(x, 25, 0), house.Fake.Place(0, -1, 0) - house.Fake.Place(0, 0, 0))],
                Around = [],
            };
            SetMark(house, d, Marks.EscapeOpening, new(true, 1));
        }
        SetMark(house, "living", Marks.SleepingRoom, new(true, 1));       // so the measuring checks the door as one
        var read = InteriorReader.Read(house.Model());
        Assert.Equal([at, at, at], Ground(read, "d1")!.Select(z => Math.Round(z, 9)));
        Assert.Equal([0.0, 0.0], Opening(read, "d1")["clear_bottom_between"]!.AsArray().Select(z => z!.GetValue<double>()));
        var m = Measured(read, "d1");
        Assert.Equal(below, m["m"]!["opening_below_grade"]!.GetValue<bool>());
        Assert.Null(m["m"]!["area_well_depth"]);                          // at least 12 in deep: settles nothing
        Assert.Null(Ground(read, "d2"));
        Assert.Null(Opening(read, "d2")["clear_bottom_between"]);
        Assert.StartsWith("its clear height isn't confirmed on its type", Why(read, "d2"));
        // the door's ground is kept in the evidence beside what its door reading keeps (review round 1)
        var kept = read.Evidence[FakeHouse.Uid("d1")]!.AsObject();
        Assert.Equal(21, kept["ground"]!["samples"]!.AsArray().Count);
        Assert.NotNull(kept["placed"]);
        // the ground not stated (nor shown) finished: the door says so first, never its clear height (review round 3)
        house.FinishedGround(null);
        read = InteriorReader.Read(house.Model());
        Assert.StartsWith("Gordium: Toposolid is finished ground isn't Yes on Project Information", Why(read, "d2"));
        Assert.StartsWith("Gordium: Toposolid is finished ground isn't Yes on Project Information", Why(read, "d1"));
        Assert.Null(Opening(read, "d1")["clear_bottom_between"]);
        // no ground drawn: no bounds either (nothing changes)
        house.Grounds = null;
        Assert.Null(Opening(InteriorReader.Read(house.Model()), "d1")["clear_bottom_between"]);
    }

    // ---- a door's landing (GOD-246) -----------------------------------------------------------------------------------

    /// <summary>House 1's d1 (its clear height confirmed, its outside face at y 25.5, outside toward +y, its type 2.85 ft wide about
    /// x 7.67) on the ground <paramref name="z"/>, its wall faces placed as the doors' test above.</summary>
    private static InteriorReadResult DoorOn(Func<double, double, double> z, double[]? xs = null, double[]? ys = null,
                                             Action<FakeHouse>? also = null)
    {
        var house = FakeHouse.Draw("1_ranch_compliant", by: "Fake Architect");
        house.Grounds = [house.Toposolid(z, xs: xs, ys: ys)];
        house.FinishedGround(true);
        var i = house.OpeningIndex("d1");
        house.Openings[i] = house.Openings[i] with
        {
            WallSides = [new WallFace(house.Fake.Place(7.666666666666666, 25.5, 0), house.Fake.Place(0, 1, 0) - house.Fake.Place(0, 0, 0)),
                         new WallFace(house.Fake.Place(7.666666666666666, 25, 0), house.Fake.Place(0, -1, 0) - house.Fake.Place(0, 0, 0))],
            Around = [],
        };
        also?.Invoke(house);
        return InteriorReader.Read(house.Model());
    }

    private static double? LandingLow(InteriorReadResult read) => Opening(read, "d1")["landing_low"]?.GetValue<double>();

    private static double? LandingLow36(InteriorReadResult read) => Opening(read, "d1")["landing_low_36"]?.GetValue<double>();

    /// <summary>GOD-249: the landing read out to 36 in too (BCNYS 1010.1.5's exception for Groups R-3 and U), on its own:
    /// a drop 3.3 ft out (between 36 and 44 in) is in the 44 in landing's lowest, not the 36 in one's; flat ground gives
    /// both the same; and a lawn at RCNYS R401.3's 5 percent is under either by more than 1/2 in (1.28 in at 44 in, 1.05
    /// in at 36 in), so neither landing is at grade. Both are in the evidence.</summary>
    [Fact]
    public void A_doors_landing_is_read_out_to_36_in_beside_44_in()
    {
        var flat = DoorOn((_, _) => 0);
        Assert.Equal(LandingLow(flat)!.Value, LandingLow36(flat)!.Value, 9);
        Assert.Null(Opening(flat, "w1")["landing_low_36"]);
        var drop = DoorOn((_, y) => y <= 28.8 ? 0 : -0.5, ys: [28.8, 28.85]);
        Assert.Equal(GroundReader.Adjoin * GroundReader.LandingSlope, LandingLow36(drop)!.Value, 9);
        Assert.Equal(-0.5 + 3.35 * GroundReader.LandingSlope, LandingLow(drop)!.Value, 9);
        Assert.Equal(LandingLow36(drop)!.Value,
                     drop.Evidence[FakeHouse.Uid("d1")]!["ground"]!["landing_low_36"]!.GetValue<double>(), 9);
        var lawn = DoorOn((_, y) => -(y - 25.5) * 0.05, ys: [25.5]);
        Assert.Equal(-(0.05 - 1.0 / 48) * 44 / 12, LandingLow(lawn)!.Value, 9);
        Assert.Equal(-(0.05 - 1.0 / 48) * 36 / 12, LandingLow36(lawn)!.Value, 9);
        Assert.True(LandingLow36(lawn)!.Value * 12 < -0.5);
    }

    /// <summary>GOD-249: a hole only between 36 and 44 in out leaves the 44 in landing unread and the 36 in one read;
    /// one within 36 in leaves both unread (never a landing read over ground not there).</summary>
    [Fact]
    public void A_hole_in_the_ground_leaves_only_the_landings_it_is_in_unread()
    {
        // a hole cut through the Toposolid: one cell of its mesh left out (as A_mound_a_hole_or_no_existing_ground...)
        InteriorReadResult Hole(double y0, double y1) => DoorOn((_, _) => 0, xs: [7.4, 7.9], ys: [y0, y1], also: h =>
            h.Grounds = [h.Grounds![0] with { Triangles = h.Grounds[0].Triangles!.Where(t => !new[] { t.A, t.B, t.C }
                .Select(h.Fake.InternalToShared.Apply)
                .All(q => q.X is >= 7.4 - 1e-9 and <= 7.9 + 1e-9 && q.Y >= y0 - 1e-9 && q.Y <= y1 + 1e-9)).ToList() }]);
        var far = Hole(28.7, 29.0);       // 38.4 to 42 in out from the face (y 25.5)
        var near = Hole(27.0, 27.3);      // 18 to 21.6 in out
        Assert.Null(LandingLow(far));
        Assert.NotNull(LandingLow36(far));
        Assert.Null(LandingLow(near));
        Assert.Null(LandingLow36(near));
        // review round 2: a gap 33 to 34.2 in out, on a row only the 36 in grid has (34.06 in): the 36 in landing is
        // unread, so the 44 in one is too (never its number with the gap thrown away)
        var own36 = Hole(25.5 + 33.0 / 12, 25.5 + 34.2 / 12);
        Assert.Null(LandingLow36(own36));
        Assert.Null(LandingLow(own36));
        Assert.StartsWith("no finished ground is drawn over its landing",
                          own36.Evidence[FakeHouse.Uid("d1")]!["ground"]!["landing_low"]!.GetValue<string>());
        // and 34.15 to 34.3 in out, on a row only the 44 in grid has (34.23 in): the 36 in landing sees it too
        var own44 = Hole(25.5 + 34.15 / 12, 25.5 + 34.3 / 12);
        Assert.Null(LandingLow36(own44));
    }

    /// <summary>GOD-249: the reasons say the length read.</summary>
    [Fact]
    public void A_landings_reason_says_its_length()
    {
        var src = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Reading", "GroundReader.cs"));
        Assert.Contains("var there = I($\"over its landing (within {length * 12:0} in of its face)\");", src, StringComparison.Ordinal);
        Assert.Contains("public const double LandingR3 = 36.0 / 12;", src, StringComparison.Ordinal);
        Assert.Contains("Rows(Landing).Where(v => v <= length + 1e-9)", src, StringComparison.Ordinal);   // 44 in's rows too
    }

    /// <summary>Flat ground at 0: the landing's lowest is 0, raised by the 2 percent fall allowed 1 in out (its nearest
    /// place); a window gets none (a landing is a door's).</summary>
    [Fact]
    public void A_doors_landing_on_flat_ground_is_at_the_ground()
    {
        var read = DoorOn((_, _) => 0);
        Assert.NotNull(Ground(read, "d1"));
        Assert.Equal(GroundReader.Adjoin * GroundReader.LandingSlope, LandingLow(read)!.Value, 9);
        Assert.Null(Opening(read, "w1")["landing_low"]);
        Assert.Equal(GroundReader.Adjoin * GroundReader.LandingSlope,
                     read.Evidence[FakeHouse.Uid("d1")]!["ground"]!["landing_low"]!.GetValue<double>(), 9);
    }

    /// <summary>GOD-262 (live session 10, a four-unit stoop model): a spot-grade marker placed on the ground 1 ft out from
    /// d1, the ground falling away 1 in per foot past it. The marker's box (its cross, 1 ft each way, flat at the ground
    /// under it) stands above the lowest ground out to 6 ft, so it was taken for something standing over the ground and
    /// d1's ground was never read. Gordium's own marker is an annotation of the ground: the ground and its landing are
    /// read with it there.</summary>
    private static NearbyElement MarkerBy(FakeHouse h, double fall, bool gradeMarker)
    {
        var z = -1 * fall;                                   // the ground under it, 1 ft out (the face at y 25.5)
        return new NearbyElement("marker-1", "OST_GenericModel", SpotGrades.MarkerName(SpotKind.Plain),
                                 Box: new RevitBox(h.Fake.Place(7.67 - SpotGrades.Arm, 26.5 - SpotGrades.Arm, z),
                                                   h.Fake.Place(7.67 + SpotGrades.Arm, 26.5 + SpotGrades.Arm, z)))
        { GradeMarker = gradeMarker };
    }

    [Fact]
    public void A_grade_marker_beside_a_door_never_stands_over_the_ground_falling_away()
    {
        const double fall = 1.0 / 12;
        var read = DoorOn((_, y) => -(y - 25.5) * fall, ys: [25.5], also: h =>
        {
            var i = h.OpeningIndex("d1");
            h.Openings[i] = h.Openings[i] with { Around = [MarkerBy(h, fall, gradeMarker: true)] };
        });
        Assert.NotNull(Ground(read, "d1"));
        Assert.NotNull(LandingLow(read));
        Assert.DoesNotContain(FakeHouse.Uid("d1"), InteriorReader.GroundsNotRead(read).Keys);
    }

    /// <summary>The same box as anything else (not Gordium's marker) still stands over the ground (the cause, as the
    /// reader saw it before GOD-262), and so do a wall and a stair there: each refuses the ground, and the refusal is
    /// traced in the evidence and the check's log line (<see cref="InteriorReader.GroundsNotRead"/>), a door no escape
    /// opening too (no note is said for one).</summary>
    [Theory]
    [InlineData("OST_GenericModel", "Gordium spot grade", 0.0)]
    [InlineData("OST_Walls", "Garden wall", 3.0)]
    [InlineData("OST_Stairs", "Stoop stair", 2.5)]
    public void Something_real_beside_a_door_still_stands_over_the_ground(string category, string name, double height)
    {
        const double fall = 1.0 / 12;
        var read = DoorOn((_, y) => -(y - 25.5) * fall, ys: [25.5], also: h =>
        {
            var i = h.OpeningIndex("d1");
            var marker = MarkerBy(h, fall, gradeMarker: false);
            var thing = marker with { UniqueId = "thing-1", BuiltInCategory = category, Name = name,
                                      Box = new RevitBox(marker.Box!.Min, marker.Box.Max + (h.Fake.Place(0, 0, height) - h.Fake.Place(0, 0, 0))) };
            h.Openings[i] = h.Openings[i] with { Around = [thing] };
        });
        Assert.Null(Ground(read, "d1"));
        Assert.Null(LandingLow(read));
        var why = InteriorReader.GroundsNotRead(read)[FakeHouse.Uid("d1")];
        Assert.Contains($"\"{name}\" stands over the ground outside it", why);
        Assert.Equal(why, read.Evidence[FakeHouse.Uid("d1")]![InteriorReader.GroundNotRead]!.GetValue<string>());
    }

    /// <summary>Live session 11: a twelve-unit's sketch lines beside D21 (OST_SketchLines, live session 12), flat at the
    /// ground 1 ft out, the ground falling away, were taken for something standing over the ground. Every category here
    /// is outside the ones the readers already pass over (Lines among them, so a plain Model Line can't tell the builds
    /// apart): a line style's own, sketch lines, and a Generic Model of lines alone, flat at the ground or raised 1 ft
    /// (above the ground, below the door's top). Anything with no body (the Revit layer's Bodiless: only curves and
    /// points) never stands over it: d1's ground and landing are read. A 3 ft wall in the same place, a body, still
    /// refuses. Each line case fails with the Bodiless filter taken out.</summary>
    [Theory]
    [InlineData("INVALID", 0.0, true)]
    [InlineData("OST_SketchLines", 0.0, true)]
    [InlineData("OST_GenericModel", 0.0, true)]
    [InlineData("OST_GenericModel", 1.0, true)]
    [InlineData("OST_Walls", 3.0, false)]
    public void A_model_line_beside_a_door_never_stands_over_the_ground_a_wall_still_does(string category, double up, bool line)
    {
        const double fall = 1.0 / 12;
        Assert.DoesNotContain(category, SiteReader.NotLookedAt);
        var read = DoorOn((_, y) => -(y - 25.5) * fall, ys: [25.5], also: h =>
        {
            var i = h.OpeningIndex("d1");
            var at = MarkerBy(h, fall, gradeMarker: false);
            var lift = h.Fake.Place(0, 0, up) - h.Fake.Place(0, 0, 0);
            var thing = line
                ? at with { UniqueId = "line-1", BuiltInCategory = category, Name = "Lines beside", Bodiless = true,
                            Box = new RevitBox(at.Box!.Min + lift, at.Box.Max + lift) }
                : at with { UniqueId = "wall-9", BuiltInCategory = category, Name = "Garden wall",
                            Box = new RevitBox(at.Box!.Min, at.Box.Max + lift) };
            h.Openings[i] = h.Openings[i] with { Around = [thing] };
        });
        Assert.Equal(line, Ground(read, "d1") is not null);
        Assert.Equal(line, LandingLow(read) is not null);
        if (!line)
            Assert.Contains("\"Garden wall\" stands over the ground outside it", InteriorReader.GroundsNotRead(read)[FakeHouse.Uid("d1")]);
    }

    /// <summary>Live session 11: a door between two rooms was traced as "its room's floor isn't read". Each refusal for
    /// want of its room says what it is: a room on each side (a porch or a deck drawn as a Room may be one, so never
    /// "no outside wall", review), from no room, or its one room's floor not read (a room not read: "r-a" isn't one).</summary>
    [Theory]
    [InlineData("r-a", "r-b", "it has a room on each side, so no ground outside it is read")]
    [InlineData(null, null, "it opens from no room, so which side of its wall is outside isn't known")]
    [InlineData("r-a", "r-a", "its room's floor isn't read, so which side of its wall is outside isn't known")]
    [InlineData("r-a", null, "its room's floor isn't read, so which side of its wall is outside isn't known")]
    public void A_door_with_no_room_of_its_own_is_traced_as_it_is(string? from, string? to, string want)
    {
        var read = DoorOn((_, _) => 0, also: h =>
        {
            var i = h.OpeningIndex("d1");
            h.Openings[i] = h.Openings[i] with { FromRoom = from, ToRoom = to };
        });
        Assert.Null(Ground(read, "d1"));
        Assert.Equal(want, InteriorReader.GroundsNotRead(read)[FakeHouse.Uid("d1")]);
    }

    /// <summary>A refusal before the ground outside is looked at is traced too (review round 1 of #743): the ground not
    /// stated to be the finished ground, so the set's own why, for an escape window and for d1, a door no escape opening
    /// (no note is said for it).</summary>
    [Fact]
    public void A_ground_not_stated_finished_is_traced_for_every_opening()
    {
        var read = InteriorReader.Read(Drawn("1_ranch_compliant", (_, _) => 0, finished: null).Model());
        var refused = InteriorReader.GroundsNotRead(read);
        Assert.Null(Ground(read, "d1"));
        Assert.Equal(Why(read, "w1"), refused[FakeHouse.Uid("w1")]);
        Assert.False(string.IsNullOrEmpty(refused[FakeHouse.Uid("d1")]));
        Assert.Null(Why(read, "d1"));
    }

    /// <summary>Ground graded away from the house at 2 percent (BCNYS 1010.1.4's exterior landing) is a landing at
    /// grade (its lowest, raised by the fall allowed, 0); at 4 percent its far edge stands 0.84 in under what the fall
    /// allows, so the routes (`landing_low` more than 1/2 in under the floor) don't take the door to be at grade.</summary>
    [Theory]
    [InlineData(1.0 / 48, 0.0)]
    [InlineData(0.04, -(0.04 - 1.0 / 48) * 44 / 12)]
    public void Ground_falling_away_is_read_with_the_fall_a_landing_may_have(double fall, double want)
    {
        var read = DoorOn((_, y) => -(y - 25.5) * fall, ys: [25.5]);
        Assert.Equal(want, LandingLow(read)!.Value, 9);
    }

    /// <summary>The gap GOD-246 closes: a strip at grade 2 ft deep, then a drop of 6 in (the ground just outside and
    /// every place the ground is read out to 6 ft, at 1 ft steps, saw no rise, so the ground was read at grade); and a
    /// pit 2 ft down between the places read (x 7.4 to 7.9, y 28 to 28.4). The landing's lowest sees each, exactly.</summary>
    [Fact]
    public void A_strip_at_grade_then_a_drop_or_a_pit_within_the_landing_is_its_lowest()
    {
        var strip = DoorOn((_, y) => y <= 27.5 ? 0 : -0.5, ys: [27.5, 27.6]);
        Assert.Equal([0.0, 0.0, 0.0], Ground(strip, "d1")!.Select(z => Math.Round(z, 9)));   // at grade just outside
        Assert.Equal(-0.5 + 2.1 * GroundReader.LandingSlope, LandingLow(strip)!.Value, 9);
        var pit = DoorOn((x, y) => x is >= 7.4 and <= 7.9 && y is >= 28 and <= 28.4 ? -2 : 0,
                         xs: [7.3, 7.4, 7.9, 8.0], ys: [27.9, 28, 28.4, 28.5]);
        Assert.Equal([0.0, 0.0, 0.0], Ground(pit, "d1")!.Select(z => Math.Round(z, 9)));
        Assert.Equal(-2 + 2.5 * GroundReader.LandingSlope, LandingLow(pit)!.Value, 9);
    }

    /// <summary>Its lowest at a corner of the ground's triangles inside the landing, not on its edges: a dimple whose
    /// lowest point (x 7.67, y 27) is a vertex of the mesh, 3 in down.</summary>
    [Fact]
    public void The_landings_lowest_is_found_at_a_triangle_corner_inside_it()
    {
        var read = DoorOn((x, y) => Math.Abs(x - 7.666666666666666) < 1e-9 && Math.Abs(y - 27) < 1e-9 ? -0.25 : 0,
                          xs: [7.166666666666666, 7.666666666666666, 8.166666666666666], ys: [26.5, 27, 27.5]);
        Assert.Equal(-0.25 + 1.5 * GroundReader.LandingSlope, LandingLow(read)!.Value, 9);
    }

    /// <summary>A second ground over part of the landing, between the places the ground is read out from the face (a
    /// pad at x 5 to 10, y 26.6 to 27.4, not hosted on the Toposolid): which is the ground there isn't known, so no
    /// landing is sent (the door then never taken to be at grade), its ground still is, and why is kept.</summary>
    [Fact]
    public void Two_grounds_over_the_landing_leave_it_unread()
    {
        var read = DoorOn((_, _) => 0, also: h =>
        {
            Xyz P(double x, double y) => h.Fake.Place(x, y, 0.2);
            h.Grounds = [.. h.Grounds!, new GroundRecord("topo-2", "Toposolid", "Patio pad",
                [new GroundTriangle(P(5, 26.6), P(10, 26.6), P(10, 27.4)), new GroundTriangle(P(5, 26.6), P(10, 27.4), P(5, 27.4))])];
        });
        Assert.NotNull(Ground(read, "d1"));
        Assert.Null(LandingLow(read));
        Assert.Contains("two grounds are drawn over its landing",
                        read.Evidence[FakeHouse.Uid("d1")]!["ground"]!["landing_low"]!.GetValue<string>());
        // a patio drawn as a subdivision of the Toposolid, 2.4 in up from the face out to y 27.4, the host beyond: its top
        // is the ground there, and the landing is read (review round 1: never refused as two grounds); the same
        // patio starting 1.1 ft out is a step up within the landing, never one at grade
        static GroundRecord patio(FakeHouse h, double from)
        {
            Xyz P(double x, double y) => h.Fake.Place(x, y, 0.2);
            return new GroundRecord("topo-2", "Toposolid", "Patio", [new GroundTriangle(P(5, from), P(10, from), P(10, 27.4)),
                                                                     new GroundTriangle(P(5, from), P(10, 27.4), P(5, 27.4))], Host: "topo-1");
        }
        read = DoorOn((_, _) => 0, also: h => h.Grounds = [.. h.Grounds!, patio(h, 25.5)]);
        Assert.Equal(0.2, Ground(read, "d1")!.Max(), 9);
        // a lower bound (review round 4): the host's triangle runs under the patio to the face, so its ground 1 in out
        // is taken, not the exact lowest 1.9 ft out; never above it (a raised patio reads as the lawn under it: safe)
        Assert.Equal(GroundReader.Adjoin * GroundReader.LandingSlope, LandingLow(read)!.Value, 9);
        Assert.True(LandingLow(read)!.Value <= 1.9 * GroundReader.LandingSlope);
        read = DoorOn((_, _) => 0, also: h => h.Grounds = [.. h.Grounds!, patio(h, 26.6)]);
        Assert.Null(LandingLow(read));
        Assert.StartsWith("the ground over its landing rises 2.4 in above the ground at its face",
                          read.Evidence[FakeHouse.Uid("d1")]!["ground"]!["landing_low"]!.GetValue<string>());
    }

    /// <summary>Review round 1: what the places read out to 6 ft (at 1 ft steps, at each end of the door and its middle)
    /// don't see, the landing does. A mound 1 ft high at x 7.3, y 28 (between the places read): the ground rises over
    /// the landing, so it isn't one at grade. A hole cut through the Toposolid there: no ground over all of it. Under
    /// the Toposolid's top, its bottom (a solid's) is never its ground. With the phases deciding, an existing ground
    /// with that hole leaves the landing unread. Each leaves the door's ground just outside it read.</summary>
    [Fact]
    public void A_mound_a_hole_or_no_existing_ground_within_the_landing_leaves_it_unread()
    {
        double[] xs = [7.0, 7.3, 7.6], ys = [27.7, 28.0, 28.3];
        var mound = DoorOn((x, y) => Math.Abs(x - 7.3) < 1e-9 && Math.Abs(y - 28) < 1e-9 ? 1 : 0, xs: xs, ys: ys);
        Assert.Equal([0.0, 0.0, 0.0], Ground(mound, "d1")!.Select(z => Math.Round(z, 9)));
        Assert.Null(LandingLow(mound));
        Assert.StartsWith("the ground over its landing rises 12 in above the ground at its face",
                          mound.Evidence[FakeHouse.Uid("d1")]!["ground"]!["landing_low"]!.GetValue<string>());
        static bool InHole(FakeHouse h, GroundTriangle t) => new[] { t.A, t.B, t.C }.Select(h.Fake.InternalToShared.Apply)
            .All(q => q.X is >= 7.0 - 1e-9 and <= 7.3 + 1e-9 && q.Y is >= 27.7 - 1e-9 and <= 28.0 + 1e-9);
        var hole = DoorOn((_, _) => 0, xs: xs, ys: ys, also: h =>
            h.Grounds = [h.Grounds![0] with { Triangles = h.Grounds[0].Triangles!.Where(t => !InHole(h, t)).ToList() }]);
        Assert.NotNull(Ground(hole, "d1"));
        Assert.Null(LandingLow(hole));
        Assert.StartsWith("no finished ground is drawn over its landing",
                          hole.Evidence[FakeHouse.Uid("d1")]!["ground"]!["landing_low"]!.GetValue<string>());
        // the hole, and a triangle over the landing drawn twice (review round 3: counted twice, it made up the hole's area)
        var twice = DoorOn((_, _) => 0, xs: xs, ys: ys, also: h =>
        {
            var kept = h.Grounds![0].Triangles!.Where(t => !InHole(h, t)).ToList();
            var over = kept.First(t => new[] { t.A, t.B, t.C }.Select(h.Fake.InternalToShared.Apply)
                                        .All(q => q.X is >= 7.3 - 1e-9 and <= 7.6 + 1e-9 && q.Y is >= 28.0 - 1e-9 and <= 28.3 + 1e-9));
            // drawn twice more: as much again as the hole (0.3 by 0.3 ft)
            h.Grounds = [h.Grounds[0] with { Triangles = [.. kept, over, over] }];
        });
        Assert.Null(LandingLow(twice));
        var solid = DoorOn((_, _) => 0, also: h => h.Grounds = [h.Grounds![0] with
        {
            Triangles = [.. h.Grounds[0].Triangles!, .. h.Grounds[0].Triangles!.Select(t =>
                new GroundTriangle(t.A with { Z = t.A.Z - 10 }, t.C with { Z = t.C.Z - 10 }, t.B with { Z = t.B.Z - 10 }))],
        }]);
        Assert.Equal(GroundReader.Adjoin * GroundReader.LandingSlope, LandingLow(solid)!.Value, 9);
        // review round 4: the usual bottom, two big triangles 5 ft down, under a top in 2 ft triangles; each bottom
        // triangle's own middle is far off, with nothing over it near the landing: never taken (it read 5 ft low)
        var fine = Enumerable.Range(0, 15).Select(i => i * 2.0).ToArray();
        var slab = DoorOn((_, _) => 0, xs: fine, ys: fine.Select(y => y + 20).ToArray(), also: h =>
        {
            Xyz P(double x, double y) => h.Fake.Place(x, y, -5);
            h.Grounds = [h.Grounds![0] with
            {
                Triangles = [.. h.Grounds[0].Triangles!, new GroundTriangle(P(-100, -100), P(100, 100), P(100, -100)),
                             new GroundTriangle(P(-100, -100), P(-100, 100), P(100, 100))],
            }];
        });
        Assert.Equal(GroundReader.Adjoin * GroundReader.LandingSlope, LandingLow(slab)!.Value, 9);
        var phased = DoorOn((_, _) => 0, xs: xs, ys: ys, also: h =>
        {
            var old = h.Toposolid((_, _) => 0.3, "topo-old", "Existing grade", xs: xs, ys: ys);
            h.Grounds = [old with { PhaseCreated = "phase-1", PhaseDemolished = FakeHouse.LastPhase,
                                    Triangles = old.Triangles!.Where(t => !InHole(h, t)).ToList() },
                         h.Grounds![0] with { PhaseCreated = FakeHouse.LastPhase }];
            h.FinishedGround(null);
        });
        Assert.NotNull(Ground(phased, "d1"));
        Assert.Null(LandingLow(phased));
        Assert.StartsWith("the phases show a finished ground only where it replaces the existing ground",
                          phased.Evidence[FakeHouse.Uid("d1")]!["ground"]!["landing_low"]!.GetValue<string>());
    }

    /// <summary>Review round 4: a walk drawn as a subdivision lying on its host's surface (the same plane, its own
    /// triangles), at a real elevation (702.3 ft, tilted), where which of the two is the higher is drawing noise: the
    /// landing is read, its lowest the plane's.</summary>
    [Theory]
    [InlineData(0.0)]
    [InlineData(702.3)]
    [InlineData(1234.5)]
    public void A_walk_on_its_hosts_surface_is_read_at_any_elevation(double z0)
    {
        double Z(double x, double y) => z0 + 0.01 * (x - 7.666666666666666) - 0.02 * (y - 25.5);
        var read = DoorOn((x, y) => Z(x, y), also: h =>
        {
            Xyz P(double x, double y) => h.Fake.Place(x, y, Z(x, y));
            h.Grounds = [.. h.Grounds!, new GroundRecord("topo-2", "Toposolid", "Walk",
                [new GroundTriangle(P(6, 26.5), P(7.5, 26.5), P(7.5, 27.7)), new GroundTriangle(P(6, 26.5), P(7.5, 27.7), P(6, 27.7)),
                 new GroundTriangle(P(7.5, 26.5), P(9.5, 26.5), P(9.5, 27.7)), new GroundTriangle(P(7.5, 26.5), P(9.5, 27.7), P(7.5, 27.7))], Host: "topo-1")];
        });
        Assert.NotNull(Ground(read, "d1"));
        var low = LandingLow(read);
        Assert.NotNull(low);
        // the plane plus the fall (1 in 48, steeper than the ground's 1 in 50) is lowest at the landing's near corner on
        // the low side: x 6.24, 1 in out
        var exact = Z(7.666666666666666 - 2.8541666666666665 / 2, 25.5 + GroundReader.Adjoin) + GroundReader.Adjoin * GroundReader.LandingSlope;
        Assert.Equal(exact, low!.Value, 6);
    }

    /// <summary>Review round 4: ground falling 5 percent sideways one way past the door's end and level the other, on a
    /// mesh whose triangles reach well past the door's ends and out from the landing: read, never refused as a rise (a
    /// triangle's corners past the door's ends, or its plane past its own edges, are never read), and exactly.</summary>
    [Fact]
    public void A_crowned_slope_past_the_doors_ends_is_read_exactly()
    {
        double Z(double x, double y) => x > 7.666666666666666 ? -0.05 * (x - 7.666666666666666) : 0;
        var read = DoorOn((x, y) => Z(x, y), xs: [3.0, 7.666666666666666, 13.0], ys: [24.0, 31.0]);
        Assert.NotNull(Ground(read, "d1"));
        var low = LandingLow(read);
        Assert.NotNull(low);
        Assert.Equal(-0.05 * 2.8541666666666665 / 2 + GroundReader.Adjoin * GroundReader.LandingSlope, low!.Value, 6);
    }

    /// <summary>Review round 4: a jittered sloped mesh (the smallest of the reviewer's brute-forced sites refused, six
    /// triangles, in the landing's own frame: 3 ft wide) whose triangles reach past the door's ends and under the house.
    /// Its highest over the landing is the face's (-0.019632), never a triangle's corner past the door's end nor its
    /// plane past its edges (that read 0.00025, a rise of 0.24 in, and refused it); its lowest -0.192633, as brute force.</summary>
    [Fact]
    public void A_sloped_mesh_reaching_past_the_landing_is_read_only_over_it()
    {
        static Xyz P(double u, double v, double z) => new(u, v, z);
        GroundTriangle T(Xyz a, Xyz b, Xyz c) => new(a, b, c);
        Xyz a = P(3.2324, -2.1614, -0.17848), b = P(4.597, 0.5475, -0.27667), c = P(1.2328, 3.2906, -0.11568),
            d = P(-0.605, 0.1963, 0.01278), e = P(-0.4773, 4.4502, -0.11414), f = P(6.3034, 2.7125, -0.50075),
            g = P(3.1938, 5.5154, -0.34573);
        List<GroundTriangle> mesh = [T(a, b, c), T(a, c, d), T(d, c, e), T(b, f, c), T(f, g, c), T(c, g, e)];
        var set = new GroundReader.Grounds { By = "stated" };
        set.Each.Add((new GroundRecord("topo-1", "Toposolid", "Finished grade", mesh), mesh.Select(t => (t.A, t.B, t.C)).ToList()));
        var low = GroundReader.LandingLow(set, new P2(0, 0), new P2(1, 0), new P2(0, 1), 3.0, out var why, out var high);
        Assert.Null(why);
        Assert.Equal(-0.192633, low!.Value, 5);
        Assert.Equal(-0.019632, high, 5);
    }

    /// <summary>Review round 2: ground sloping sideways along the wall (1 in 100) is a landing at grade, the rise over it
    /// never more than at its face; a Toposolid drawn so finely over the landing (a 0.03 ft mesh, some 23,000 triangles
    /// there) that reading it exactly would take too long leaves it unread, and says so.</summary>
    [Fact]
    public void Ground_sloping_along_the_wall_is_read_and_a_mesh_too_fine_is_not()
    {
        var sideways = DoorOn((x, _) => (x - 7.666666666666666) * 0.01);
        Assert.Equal(-0.01 * 2.8541666666666665 / 2 + GroundReader.Adjoin * GroundReader.LandingSlope, LandingLow(sideways)!.Value, 6);
        var fine = Enumerable.Range(0, 110).Select(i => 6.1 + i * 0.03).ToArray();
        var deep = Enumerable.Range(0, 130).Select(i => 25.4 + i * 0.03).ToArray();
        var dense = DoorOn((_, _) => 0, xs: fine, ys: deep);
        Assert.NotNull(Ground(dense, "d1"));
        Assert.Null(LandingLow(dense));
        Assert.StartsWith("the ground is drawn too finely near its landing",
                          dense.Evidence[FakeHouse.Uid("d1")]!["ground"]!["landing_low"]!.GetValue<string>());
    }

    /// <summary>The bounds as DoorBottom makes them (review round 1): house 1's d1 drawn 3 in taller than its confirmed
    /// clear height (head trim) has its bottom between 0 and 3 in, so a ground 1.2 in up settles nothing; the opening it
    /// cuts in its wall starting 1 in up raises the lowest to 1 in; drawn 3 in shorter than its clear height, it gives no
    /// bounds and no ground, and says so.</summary>
    [Fact]
    public void A_doors_bounds_come_from_its_drawing_its_wall_opening_and_its_clear_height()
    {
        FakeHouse House(double at, Func<Xyz, Xyz> placed, bool cut = false)
        {
            var house = Drawn("1_ranch_compliant", (_, _) => at);
            var i = house.OpeningIndex("d1");
            var points = house.Openings[i].Placed!.Select(placed).ToList();
            house.Openings[i] = house.Openings[i] with
            {
                Placed = points,
                WallOpening = cut ? points.Select(p => p with { Z = p.Z < 1e-9 ? 1.0 / 12 : p.Z }).ToList() : null,
                WallSides = [new WallFace(house.Fake.Place(7.666666666666666, 25.5, 0), house.Fake.Place(0, 1, 0) - house.Fake.Place(0, 0, 0)),
                             new WallFace(house.Fake.Place(7.666666666666666, 25, 0), house.Fake.Place(0, -1, 0) - house.Fake.Place(0, 0, 0))],
                Around = [],
            };
            SetMark(house, "d1", Marks.EscapeOpening, new(true, 1));
            SetMark(house, "living", Marks.SleepingRoom, new(true, 1));
            return house;
        }
        List<double>? Bounds(InteriorReadResult read) =>
            Opening(read, "d1")["clear_bottom_between"]?.AsArray().Select(z => Math.Round(z!.GetValue<double>(), 9)).ToList();
        Xyz Taller(Xyz p) => p.Z > 1 ? p with { Z = p.Z + 0.25 } : p;
        var read = InteriorReader.Read(House(0.1, Taller).Model());
        Assert.Equal([0.0, 0.25], Bounds(read));
        var m = Measured(read, "d1");
        Assert.Null(m["m"]!["opening_below_grade"]);
        Assert.Contains("lies between the lowest and the highest its clear opening's bottom could be (0 in to 3 in", m["not"]!["opening_below_grade"]!.GetValue<string>());
        Assert.Equal([Math.Round(1.0 / 12, 9), 0.25], Bounds(InteriorReader.Read(House(0.1, Taller, cut: true).Model())));
        read = InteriorReader.Read(House(0.1, p => p.Z > 1 ? p with { Z = p.Z - 0.25 } : p).Model());
        Assert.Null(Bounds(read));
        Assert.Null(Ground(read, "d1"));
        Assert.Contains("is more than the door as placed leaves over its bottom", Why(read, "d1"));
    }

    /// <summary>An older topography's subregion (a walk, a patio) lies on its host, as a Toposolid subdivision does:
    /// the Revit layer names its host, so it isn't read as a second ground.</summary>
    [Fact]
    public void An_older_topographys_subregion_is_read_on_its_host()
    {
        var source = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "RevitInterior.cs"));
        Assert.Contains("grounds.Add(GroundOf(doc, s, \"TopographySurface\", s.IsSiteSubRegion ? s.AsSiteSubRegion()?.HostId : null));", source);
        Assert.Contains("grounds.Add(GroundOf(doc, s, \"Toposolid\", s.HostTopoId));", source);
    }

    /// <summary>A window's reason never speaks of a door, a sidelight or a pocket (its rough opening 1 ft wider than
    /// its type).</summary>
    [Fact]
    public void A_windows_reason_speaks_of_a_window()
    {
        var house = Drawn("5_basement_window_well", (_, _) => 0);
        var i = house.OpeningIndex("we1");
        house.Openings[i] = house.Openings[i] with { TypeWidth = house.Openings[i].TypeWidth - 1 };
        var why = Why(InteriorReader.Read(house.Model()), "we1")!;
        Assert.StartsWith("the opening it takes in its wall is 30 in wide, more than the window (18 in) and a frame (8 in), so where", why);
        Assert.DoesNotContain("door", why, StringComparison.Ordinal);
        Assert.DoesNotContain("sidelight", why, StringComparison.Ordinal);
    }

    // ---- review round 2 ---------------------------------------------------------------------------------------------

    /// <summary>A hole or a cliff cut into the Toposolid between the places read (a cell of the grid across the line
    /// 1 in out from house 1's window, x 5 to 5.33, between its end and its middle), so each stretch between the edges
    /// the line crosses is read too, its plane taken at both ends. A hole: its rim is the ground at both its sides, no
    /// ground between, nothing sent. A cliff whose floor slopes from 4 ft down at x 5 to 1 ft at x 5.33 (review round 3:
    /// a flat floor was read at its own diagonal, so it pinned nothing): its lowest, 4 ft down at the rim's foot, is
    /// sent (read along the cell's diagonal alone it would be some 3.5 ft), and the window, more than 44 in over it, is
    /// no grade-floor opening.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_hole_or_a_cliff_between_the_edges_the_face_line_crosses_is_read(bool cliff)
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        var whole = house.Toposolid((_, _) => 0, xs: [5.0, 5.33], ys: [-0.6, -0.5]);
        bool InCell(GroundTriangle t)
        {
            double x = (t.A.X + t.B.X + t.C.X) / 3, y = (t.A.Y + t.B.Y + t.C.Y) / 3;
            return x > 5.0 && x < 5.33 && y > -0.6 && y < -0.5;
        }
        var kept = whole.Triangles!.Where(t => !InCell(t)).ToList();
        Xyz Floor(Xyz v) => v with { Z = v.X < 5.0 + 1e-9 ? -4 : -1 };      // the cell's floor, its sides sheer
        if (cliff)
            kept.AddRange(whole.Triangles!.Where(InCell).Select(t => new GroundTriangle(Floor(t.A), Floor(t.B), Floor(t.C))));
        house.Grounds = [whole with { Triangles = kept }];
        house.FinishedGround(true);
        var read = InteriorReader.Read(house.Model());
        if (!cliff)
        {
            Assert.Null(Ground(read, "w1"));
            Assert.StartsWith("no finished ground is drawn just outside it", Why(read, "w1"));
            return;
        }
        Assert.Contains(Ground(read, "w1")!, z => Math.Abs(z + 4) < 1e-9);
        var m = Measured(read, "w1");
        Assert.False(m["m"]!["opening_below_grade"]!.GetValue<bool>());
        Assert.Null(m["m"]!["opening_at_grade"]);                       // within 44 in of 0, not of -4 ft
    }

    /// <summary>A subregion level with its host (an older topography's lies on its host's surface), listed after or
    /// before it: the ground is read, never "two grounds".</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_subregion_level_with_its_host_is_read_on_it(bool subFirst)
    {
        var house = FakeHouse.Draw("5_basement_window_well");
        var host = house.Toposolid((_, _) => 0);
        var sub = house.Toposolid((_, _) => 0, "topo-2", "Walk", host: "topo-1");
        house.Grounds = subFirst ? [sub, host] : [host, sub];
        house.FinishedGround(true);
        var read = InteriorReader.Read(house.Model());
        Assert.Equal([0.0, 0.0, 0.0], Ground(read, "we1"));
        Assert.Null(Why(read, "we1"));
        // a host standing above its own subdivision is two grounds still
        house.Grounds = [host with { Triangles = house.Toposolid((_, _) => 0.5).Triangles }, sub];
        Assert.Contains("two grounds are drawn", Why(InteriorReader.Read(house.Model()), "we1"));
    }

    /// <summary>A window whose type has no width (an instance-width family): said as such, never "(0 in)".</summary>
    [Fact]
    public void A_window_with_no_type_width_says_so()
    {
        var house = Drawn("5_basement_window_well", (_, _) => 0);
        var i = house.OpeningIndex("we1");
        house.Openings[i] = house.Openings[i] with { TypeWidth = null };
        var why = Why(InteriorReader.Read(house.Model()), "we1")!;
        Assert.Equal("its type's width isn't read, so whether the opening it takes in its wall holds more than the window isn't known", why);
    }

    /// <summary>The marks' words say where the ground is read: at each window, and at a door only with its type's clear
    /// height confirmed.</summary>
    [Fact]
    public void The_marks_say_where_the_ground_is_read()
    {
        Assert.DoesNotContain("window and door", Marks.ToposolidFinished.Description, StringComparison.Ordinal);
        Assert.DoesNotContain("each window and door", File.ReadAllText(Path.Combine(Env.Repo, "docs", "revit", "revit_reading_design.md")), StringComparison.Ordinal);
        Assert.Contains("a door's only where its type's clear height is confirmed", Marks.ToposolidFinished.Description, StringComparison.Ordinal);
        Assert.Contains("for a door, only with its type's clear height confirmed", Marks.BelowGrade.Description, StringComparison.Ordinal);
        Assert.Contains("(a door with its type's clear height confirmed)", Marks.WellDepth.Description, StringComparison.Ordinal);
        // and blank where the phases show it (review round 1 of the phases)
        Assert.Contains("or blank and the phases show the finished ground", Marks.WellDepth.Description, StringComparison.Ordinal);
        Assert.Contains("or blank and the phases show the finished ground", Marks.BelowGrade.Description, StringComparison.Ordinal);
    }

    // ---- review round 4 ---------------------------------------------------------------------------------------------

    /// <summary>What is in a linked model isn't read (a site model's patio or stoop over the ground outside house 1's
    /// window): a link reaching over the outside, or with no box, or any coordination model, leaves the ground unread;
    /// a link elsewhere changes nothing.</summary>
    [Fact]
    public void A_linked_model_over_the_ground_outside_it_leaves_the_ground_unread()
    {
        var house = Drawn("1_ranch_compliant", (_, _) => 0);
        house.Links.Add(new InteriorLink("link-1", "Site", true, new RevitBox(house.Fake.Place(4, -3, 0), house.Fake.Place(8, -0.6, 1)), 0, 0, false));
        var read = InteriorReader.Read(house.Model());
        Assert.Null(Ground(read, "w1"));
        Assert.Equal("the linked model \"Site\" reaches over the ground outside it, and what is in a link isn't read, so what the finished grade is there isn't known",
                     Why(read, "w1"));
        house.Links[0] = house.Links[0] with { Box = null };
        Assert.StartsWith("the linked model \"Site\" has no box to place it by", Why(InteriorReader.Read(house.Model()), "w1"));
        house.Links[0] = house.Links[0] with { Box = new RevitBox(house.Fake.Place(60, 60, 0), house.Fake.Place(70, 70, 1)) };
        Assert.Equal([0.0, 0.0, 0.0], Ground(InteriorReader.Read(house.Model()), "w1"));
        house.CoordinationModels = 1;
        Assert.StartsWith("a coordination model is linked", Why(InteriorReader.Read(house.Model()), "w1"));
    }

    /// <summary>The Revit layer keeps a linked model's and a CAD import's instance among what stands round an opening,
    /// whatever its category says (whether Revit Links is a model category is to check).</summary>
    [Fact]
    public void The_revit_layer_keeps_links_and_imports_round_an_opening()
    {
        var source = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "RevitInterior.cs"));
        Assert.Contains("var kept = e is RevitLinkInstance || (e is ImportInstance && !e.ViewSpecific);", source);
        Assert.Contains("if (!kept && (e.ViewSpecific || e.Category is not { CategoryType: Autodesk.Revit.DB.CategoryType.Model }))", source);
    }

    // ---- the phases (Ben, 2026-11-26): derived first where Revit shows it --------------------------------------------

    /// <summary>House 5 with its survey's ground (made in phase-1, demolished in the last phase, 0.3 ft higher) and the
    /// regraded ground (made in the last phase), each over the whole drawing; the mark as given.</summary>
    private static FakeHouse Phased(bool? mark, string? madeIn = FakeHouse.LastPhase)
    {
        var house = FakeHouse.Draw("5_basement_window_well");
        house.Grounds =
        [
            house.Toposolid((_, _) => 0.3, "topo-old", "Existing grade") with { PhaseCreated = "phase-1", PhaseDemolished = FakeHouse.LastPhase },
            house.Toposolid((_, _) => 0, "topo-new", "Finished grade") with { PhaseCreated = madeIn },
        ];
        house.FinishedGround(mark);
        return house;
    }

    /// <summary>Phased, mark blank: the ground made in the last phase is the finished ground, and the existing one,
    /// demolished, is never read.</summary>
    [Fact]
    public void With_the_existing_ground_demolished_the_last_phases_ground_is_the_finished_ground()
    {
        var read = InteriorReader.Read(Phased(null).Model());
        Assert.Equal([0.0, 0.0, 0.0], Ground(read, "we1"));
        Assert.Null(Why(read, "we1"));
        Assert.Equal("phases", read.Evidence[FakeHouse.Uid("we1")]!["ground"]!["finished_by"]!.GetValue<string>());
        // the mark Yes is the architect's word, and says so
        read = InteriorReader.Read(Phased(true).Model());
        Assert.Equal([0.0, 0.0, 0.0], Ground(read, "we1"));
        Assert.Equal("stated", read.Evidence[FakeHouse.Uid("we1")]!["ground"]!["finished_by"]!.GetValue<string>());
    }

    /// <summary>Phased, with an empty phase after the last one anything is built in (a template's "Project Completion":
    /// the live eval's Auburn model, 2026-12-08): the ground built in the phase checked is the finished ground, as
    /// where it is the last (review round 1 of the phase rule: the last phase, empty, showed nothing).</summary>
    [Fact]
    public void An_empty_last_phase_after_the_regrading_still_shows_the_finished_ground()
    {
        var model = Phased(null).Model();
        var later = model with
        {
            Phases = [.. model.Phases, "phase-3"], PhaseChecked = FakeHouse.LastPhase, PhaseBuiltLast = FakeHouse.LastPhase,
        };
        var read = InteriorReader.Read(later);
        Assert.Equal([0.0, 0.0, 0.0], Ground(read, "we1"));
        Assert.Equal("phases", read.Evidence[FakeHouse.Uid("we1")]!["ground"]!["finished_by"]!.GetValue<string>());
        // the phase built in last not read (an older read): the phase checked stands for it, as here
        Assert.Equal([0.0, 0.0, 0.0], Ground(InteriorReader.Read(later with { PhaseBuiltLast = null }), "we1"));
        // never the phase checked's own: the ground made in phase-1 and kept is no regraded ground
        var kept = Phased(null, madeIn: "phase-1").Model();
        Assert.Null(Ground(InteriorReader.Read(kept with
        {
            Phases = [.. kept.Phases, "phase-3"], PhaseChecked = FakeHouse.LastPhase, PhaseBuiltLast = FakeHouse.LastPhase,
        }), "we1"));
    }

    /// <summary>Phased, the mark No: the two disagree, so the ground isn't read, the reason naming both.</summary>
    [Fact]
    public void The_mark_no_where_the_phases_show_the_finished_ground_is_needs_review()
    {
        var read = InteriorReader.Read(Phased(false).Model());
        Assert.Null(Ground(read, "we1"));
        Assert.StartsWith("Gordium: Toposolid is finished ground is No on Project Information, yet the phases point to the ground drawn " +
                          "(Toposolid \"Finished grade\") being the finished ground", Why(read, "we1"));
        // the tooltip says what happens: the ground isn't read, the window's own marks decide (review round 2)
        Assert.DoesNotContain("is the finished ground needs review", Marks.ToposolidFinished.Description, StringComparison.Ordinal);
        Assert.Contains("Read inside notes that the two disagree", Marks.ToposolidFinished.Description, StringComparison.Ordinal);
        Assert.EndsWith("which is right isn't clear, so it isn't read", Why(read, "we1"));
    }

    /// <summary>Where the phases don't show it, it is the mark or nothing, as before: no existing ground drawn in an
    /// earlier phase (every template has two phases: they alone say nothing), a project of one phase, a ground of the
    /// design made in an earlier phase and never demolished, or one with no phase.</summary>
    [Fact]
    public void Where_the_phases_dont_show_it_it_is_the_mark_or_nothing()
    {
        var unphased = FakeHouse.Draw("5_basement_window_well");
        unphased.Grounds = [unphased.Toposolid((_, _) => 0) with { PhaseCreated = FakeHouse.LastPhase }];
        unphased.FinishedGround(null);
        Assert.StartsWith("Gordium: Toposolid is finished ground isn't Yes on Project Information", Why(InteriorReader.Read(unphased.Model()), "we1"));
        Assert.Contains("nor do the phases show it", Why(InteriorReader.Read(unphased.Model()), "we1"));
        var onePhase = Phased(null);
        Assert.NotNull(Why(InteriorReader.Read(onePhase.Model() with { Phases = [FakeHouse.LastPhase] }), "we1"));
        Assert.NotNull(Why(InteriorReader.Read(Phased(null, madeIn: "phase-1").Model()), "we1"));   // made earlier, kept
        Assert.NotNull(Why(InteriorReader.Read(Phased(null, madeIn: null).Model()), "we1"));        // no phase read
        // and where they don't, the mark No and Yes stand as before
        Assert.NotNull(Why(InteriorReader.Read(Phased(false, madeIn: "phase-1").Model()), "we1"));
        Assert.Equal([0.0, 0.0, 0.0], Ground(InteriorReader.Read(Phased(true, madeIn: "phase-1").Model()), "we1"));
    }

    /// <summary>The phases speak of the ground at a window only where the existing ground it replaced is drawn there,
    /// in the design option checked (review round 1: an existing patio demolished elsewhere, or a ground in another
    /// option, says nothing of a survey's ground made in the last phase); the mark Yes reads it whatever.</summary>
    [Fact]
    public void The_phases_speak_only_where_the_existing_ground_is_drawn_under_the_finished_one()
    {
        var far = Phased(null);
        far.Grounds![0] = far.Toposolid((_, _) => 0.3, "topo-old", "Existing patio", reach: 2) with
        {
            PhaseCreated = "phase-1", PhaseDemolished = FakeHouse.LastPhase,
            Triangles = far.Toposolid((_, _) => 0.3, reach: 2).Triangles!.Select(t => new GroundTriangle(
                t.A with { X = t.A.X + 50 }, t.B with { X = t.B.X + 50 }, t.C with { X = t.C.X + 50 })).ToList(),
        };
        var read = InteriorReader.Read(far.Model());
        Assert.Null(Ground(read, "we1"));
        Assert.StartsWith("the phases show a finished ground only where it replaces the existing ground, and no existing ground is drawn just outside it", Why(read, "we1"));
        far.FinishedGround(true);
        Assert.Equal([0.0, 0.0, 0.0], Ground(InteriorReader.Read(far.Model()), "we1"));
        // an existing ground in a design option not checked says nothing either
        var other = Phased(null);
        other.Grounds![0] = other.Grounds[0] with { DesignOption = "option-b" };
        var model = other.Model() with
        {
            OptionSets = [new OptionSet("set-1", "Grading", [new DesignOptionRecord("option-a", "A", true), new DesignOptionRecord("option-b", "B", false)])],
        };
        Assert.StartsWith("Gordium: Toposolid is finished ground isn't Yes on Project Information", Why(InteriorReader.Read(model), "we1"));
    }

    /// <summary>The existing ground, demolished, is never read, even with the mark Yes: with no other ground drawn,
    /// nothing is (no ground, nothing said).</summary>
    [Fact]
    public void A_demolished_existing_ground_is_never_read()
    {
        var house = Phased(true);
        house.Grounds!.RemoveAt(1);
        var read = InteriorReader.Read(house.Model());
        Assert.Null(Ground(read, "we1"));
        Assert.Null(Why(read, "we1"));
    }

    [Fact]
    public void Only_an_escape_opening_says_why_its_ground_isnt_read()
    {
        var read = InteriorReader.Read(Drawn("1_ranch_compliant", (_, _) => 0, finished: null).Model());
        Assert.NotNull(Why(read, "w1"));
        Assert.Null(Why(read, "w3"));                                                     // the living room's fixed window
    }

    /// <summary>The turn into shared coordinates (true north 30 degrees, survey-scale offsets) changes nothing: the
    /// ground is read in shared coordinates, where the description is.</summary>
    [Fact]
    public void The_ground_is_read_in_shared_coordinates_whatever_the_turn()
    {
        var house = FakeHouse.Draw("5_basement_window_well", Transform3.TurnThenMove(Math.PI / 6, new Xyz(875000, -420000, 312)));
        house.Grounds = [house.Toposolid((_, _) => 0)];
        house.FinishedGround(true);
        Assert.Equal([0.0, 0.0, 0.0], Ground(InteriorReader.Read(house.Model()), "we1")!.Select(z => Math.Round(z, 6)));
    }
}
