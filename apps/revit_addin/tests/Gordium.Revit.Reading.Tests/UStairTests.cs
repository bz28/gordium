using System.Text.Json.Nodes;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>A U stair's flights (the twelve-unit apartment building's finding 2, test_data/test_sites/new_york/
/// ithaca_city/twelve_unit_apartment/README.md: every U stair had its width, headroom and handrails left out). Revit
/// gives each run and landing as its own element, and the stair element's geometry is all of them together: when it is
/// exactly its parts', face for face, each part is read as itself. The enclosure's walls stand one a story, so a side
/// is the wall faces of one plane together. The railing along the well, on a side with no wall, is the flight's handrail
/// there when it is the stair's and at handrail height over the flight (never then a railing beside a wall: the guards
/// stay unread). A railing Revit runs round the landing and up the next flight is judged over this flight's plan
/// alone. Another stair's railing over the flight wholly more than 80 in over the nosings is read as any solid is. And 1011.3's stretch one tread
/// depth past the bottom riser is read overhead too. Houses 2 and 3 drawn as fake Revit records (InteriorDrawing.cs).</summary>
public sealed class UStairTests
{
    private const string Two = "2_two_story_small_window";
    private const string Three = "3_tall_riser";

    private static JsonObject Flight(InteriorReadResult r, string houseId) =>
        r.Interior["stairs"]!.AsArray().Select(x => x!.AsObject()).First(x => x["id"]!.GetValue<string>() == "run-" + houseId);

    private static string? Note(InteriorReadResult r, string houseId, string field) =>
        r.Notes.FirstOrDefault(n => n.Part == "run-" + houseId && n.Field == field)?.Why;

    private static InteriorReadResult Read(FakeHouse h) => InteriorReader.Read(h.Model());

    // ---- the stair element and its parts --------------------------------------------------------------------

    /// <summary>House 2's stair with a landing of its own (beside it, out of its way) and its stair element's geometry
    /// as Revit gives it: the run's faces and the landing's, and <paramref name="extra"/> faces of its own.</summary>
    private static FakeHouse WithLanding(List<SurfaceRecord>? extra = null)
    {
        var house = FakeHouse.Draw(Two);
        var st = house.StairDrawing("s1");
        var landing = house.StairBox(st, 12.5, 15.5, 3.5, 6.5, 9.5, 10);
        house.Stairs[0] = house.Stairs[0] with { Landings = ["landing-1"] };
        house.AddNear("s1", new NearbyElement("landing-1", "OST_StairsLandings", "Landing", Faces: landing));
        house.AddNear("s1", new NearbyElement("stair-s1", "OST_Stairs", "Stair",
                                              Faces: [.. house.Stairs[0].Runs[0].Faces!, .. landing, .. extra ?? []]));
        return house;
    }

    [Fact]
    public void A_stair_whose_geometry_is_exactly_its_parts_has_each_part_read_as_itself()
    {
        var plain = Read(FakeHouse.Draw(Two));
        var read = Read(WithLanding());
        var s1 = Flight(read, "s1");
        Assert.Equal(Flight(plain, "s1")["sides"]!.ToJsonString(), s1["sides"]!.ToJsonString());
        Assert.Equal(Flight(plain, "s1")["overhead"]!.ToJsonString(), s1["overhead"]!.ToJsonString());
        Assert.NotNull(s1["handrails"]);
        Assert.Equal(Flight(plain, "s1")["nosings"]!.ToJsonString(), s1["nosings"]!.ToJsonString());
    }

    [Fact]
    public void A_stair_with_geometry_of_its_own_still_cant_be_told_apart()
    {
        // a face its parts don't have (a support drawn into the stair, a sketched piece): as before
        var house = FakeHouse.Draw(Two);
        var st = house.StairDrawing("s1");
        var read = Read(WithLanding(house.StairBox(st, 20, 21, 3.5, 4.5, 0, 1).Take(1).ToList()));
        Assert.Null(Flight(read, "s1")["sides"]);
        Assert.Contains("can't be told apart run by run", Note(read, "s1", "sides"));
        Assert.Null(Flight(read, "s1")["overhead"]);
        // a part it lists that isn't found near the run: the same
        house = WithLanding();
        house.SetRun("s1", r => r with { Near = r.Near!.Where(e => e.UniqueId != "landing-1").ToList() });
        Assert.Contains("can't be told apart run by run", Note(Read(house), "s1", "sides"));
    }

    // ---- the sides --------------------------------------------------------------------------------------------

    [Fact]
    public void Walls_stacked_a_story_each_make_one_side_and_a_gap_between_them_doesnt()
    {
        var plain = Flight(Read(FakeHouse.Draw(Two)), "s1")["sides"]!.ToJsonString();
        foreach (var (top, bottom, reads) in new[] { (9.0, 9.0, true), (9.0, 9.5, false) })
        {
            var house = FakeHouse.Draw(Two);
            var st = house.StairDrawing("s1");
            house.SetRun("s1", r => r with { Near = r.Near!.Where(e => e.UniqueId != "wall-s1-left").ToList() });
            // the left wall (its face at a = 1.5 ft, 6 in thick) as two walls, one above the other
            house.AddNear("s1", new NearbyElement("wall-low", "OST_Walls", "Stair wall", Faces: house.StairBox(st, -5.0 / 6, 40.0 / 3, 1.5, 2.0, 0, top)));
            house.AddNear("s1", new NearbyElement("wall-high", "OST_Walls", "Stair wall", Faces: house.StairBox(st, -5.0 / 6, 40.0 / 3, 1.5, 2.0, bottom, 17)));
            var read = Read(house);
            if (reads)
                Assert.Equal(plain, Flight(read, "s1")["sides"]!.ToJsonString());
            else
            {
                Assert.Null(Flight(read, "s1")["sides"]);
                Assert.Contains("doesn't run the whole flight", Note(read, "s1", "sides"));
            }
        }
    }

    [Fact]
    public void A_sweep_on_a_stacked_wall_standing_into_the_width_leaves_the_side_out()
    {
        // review round 2: the upper wall carries a sweep with no flat face toward the stair (curved), 3/4 in proud
        var house = FakeHouse.Draw(Two);
        var st = house.StairDrawing("s1");
        house.SetRun("s1", r => r with { Near = r.Near!.Where(e => e.UniqueId != "wall-s1-left").ToList() });
        house.AddNear("s1", new NearbyElement("wall-low", "OST_Walls", "Stair wall", Faces: house.StairBox(st, -5.0 / 6, 40.0 / 3, 1.5, 2.0, 0, 9)));
        var high = house.StairBox(st, -5.0 / 6, 40.0 / 3, 1.5, 2.0, 9, 17);
        var sweep = house.StairBox(st, -5.0 / 6, 40.0 / 3, 1.5 - 0.75 / 12, 1.5, 9, 9.5)[0] with { Planar = false };
        house.AddNear("s1", new NearbyElement("wall-high", "OST_Walls", "Stair wall", Faces: [.. high, sweep]));
        var read = Read(house);
        Assert.Null(Flight(read, "s1")["sides"]);
    }

    /// <summary>A rail along house 3's flight on its open right side, its top <paramref name="top"/> over the line of
    /// nosings, across the run from <paramref name="a0"/> to <paramref name="a1"/>, from s0 to s1 along it.</summary>
    private static List<SurfaceRecord> Rail(FakeHouse house, JsonObject st, double a0, double a1, double top, double s0 = 0, double s1 = 9.75)
    {
        double b = 0 + st["base"]!.GetValue<double>(), r = st["riser"]!.GetValue<double>(), t = st["tread"]!.GetValue<double>();
        double Nosing(double s) => b + r + Math.Clamp(s, 0, 9.75) * r / t;
        var corners = new List<(double X, double Y, double Z)>();
        foreach (var lift in new[] { top - house.Rail, top })
            foreach (var (s, a) in new[] { (s0, a0), (s1, a0), (s1, a1), (s0, a1) })
            {
                var (x, y) = FakeHouse.StairAt(st, s, a);
                corners.Add((x, y, Nosing(s) + lift));
            }
        return house.Hexahedron(corners);
    }

    /// <summary>House 3 with a railing of its stair along its open right side (inside the tread ends), its top rail
    /// the handrail (its type marked so), and any more of the railing given.</summary>
    private static FakeHouse WithWellRail(double top, List<IReadOnlyList<SurfaceRecord>>? more = null, bool marked = true)
    {
        var house = FakeHouse.Draw(Three);
        house.ProjectMarks[Marks.AllGuards.Guid] = new(true, 1);    // every guard and handrail is drawn as a railing
        var st = house.StairDrawing("s");
        var parts = new List<RailingPart>
        {
            new("well-rail", RailingPartKind.Railing, more ?? []),
            new("well-top", RailingPartKind.TopRail, [Rail(house, st, -1.5, -1.5 + house.Rail, top)]),
        };
        house.Railings!.Add(new RailingRecord
        {
            UniqueId = "well-rail", Name = "Well rail", Host = "stair-s", Parts = parts,
            TypeMarks = marked ? new Dictionary<Guid, MarkValue> { [Marks.TopRailIsHandrail.Guid] = new(true, 1) } : new Dictionary<Guid, MarkValue>(),
        });
        house.Stairs[0] = house.Stairs[0] with { Railings = [.. house.Stairs[0].Railings, "well-rail"] };
        foreach (var p in parts)
            house.AddNear("s", FakeHouse.PartNear(p));
        return house;
    }

    [Fact]
    public void A_railing_beside_a_wall_reaching_beyond_the_flight_keeps_the_guards_unread()
    {
        // review round 1: house 2's handrail beside its wall run on 2 ft past the head along the landing, 42 in up there
        // (a landing guard): this flight's handrail all the same, but never beside a wall for the guards
        var house = FakeHouse.Draw(Two);
        var st = house.StairDrawing("s1");
        house.SetRailing("railing-s1-right", r => r with
        {
            Parts = [r.Parts[0] with { Solids = [house.StairBox(st, 12.6, 14.5, -1.5 + 2.0 / 12, -1.5 + 3.5 / 12, 10 + 3.4, 10 + 3.5)] }, r.Parts[1]],
        });
        var read = Read(house);
        Assert.NotNull(Flight(read, "s1")["sides"]);
        Assert.NotNull(Flight(read, "s1")["handrails"]);
        Assert.Null(read.Interior["guards"]);
        Assert.Contains(read.GuardsNotRead, w => w.Contains("isn't read as a handrail beside a wall"));
        // the plain house: the railing, wholly beside the flight, is beside a wall
        Assert.DoesNotContain(Read(FakeHouse.Draw(Two)).GuardsNotRead, w => w.Contains("isn't read as a handrail beside a wall"));
    }

    [Fact]
    public void The_stairs_own_railing_over_the_flight_not_its_handrail_still_refuses_the_overhead()
    {
        // review round 1: a rail of this stair 3 ft over the flight's middle, no balusters, reaching past 38 in: never a
        // ceiling 34 in up
        var house = FakeHouse.Draw(Two);
        var st = house.StairDrawing("s1");
        house.SetRailing("railing-s1-right", r => r with
        {
            Parts = [r.Parts[0] with { Solids = [house.StairBox(st, 4, 6, -0.2, 0.2, 7, 7.2)] }, r.Parts[1]],
        });
        var read = Read(house);
        Assert.Null(Flight(read, "s1")["overhead"]);
        Assert.Contains("isn't read as its handrail", Note(read, "s1", "overhead"));
    }

    [Fact]
    public void The_stairs_railing_along_an_open_side_is_its_handrail_there_and_the_guards_stay_unread()
    {
        var house = WithWellRail(36.0 / 12);
        var read = Read(house);
        var s = Flight(read, "s");
        Assert.Equal("open", s["sides"]!["right"]!.GetValue<string>());
        var rail = Assert.Single(s["handrails"]!.AsArray(), h => h!["side"]!.GetValue<string>() == "right")!;
        var edge = rail["inner_edge"]![0]!;
        Assert.Equal(-1.5 + house.Rail, FakeHouse.StairFrame(house.StairDrawing("s"), edge[0]!.GetValue<double>(), edge[1]!.GetValue<double>()).A, 9);
        // never a railing beside a wall: a railing along an open side may be a guard, so the guards aren't read
        // (review round 3: the guard reader names it, whether or not other guards are drawn)
        Assert.Null(read.Interior["guards"]);
        Assert.Contains(read.GuardsNotRead, w => w.Contains("\"Well rail\"") && w.Contains("isn't read as a handrail beside a wall"));
    }

    [Fact]
    public void A_railing_along_an_open_side_higher_than_a_handrail_or_not_the_stairs_leaves_the_side_out()
    {
        var read = Read(WithWellRail(42.0 / 12));               // a guard's 42 in: it narrows the width above a handrail
        Assert.Null(Flight(read, "s")["sides"]);
        Assert.Contains("where there is no wall, and isn't read as its handrail there", Note(read, "s", "sides"));
        var house = WithWellRail(36.0 / 12);
        house.Stairs[0] = house.Stairs[0] with { Railings = [] };
        house.Railings![^1] = house.Railings[^1] with { Host = null };
        Assert.Null(Flight(Read(house), "s")["sides"]);
    }

    [Fact]
    public void A_railing_running_on_past_the_flight_is_judged_over_the_flights_plan_alone()
    {
        // the same railing run on round a landing and up the next flight beyond the well, 5 ft higher, 6 in past the
        // tread ends: no part of this flight's width or headroom
        var house = FakeHouse.Draw(Three);
        var st = house.StairDrawing("s");
        var beyond = Rail(house, st, -1.5 - 0.5 - house.Rail, -1.5 - 0.5, 36.0 / 12 + 5);
        var read = Read(WithWellRail(36.0 / 12, [beyond]));
        Assert.Equal("open", Flight(read, "s")["sides"]!["right"]!.GetValue<string>());
        Assert.NotNull(Flight(read, "s")["handrails"]);
        // the same piece over the flight's own plan (2 in inside the tread ends) stands in its way
        var over = Rail(house, st, -1.5 + 2.0 / 12, -1.5 + 2.0 / 12 + house.Rail, 36.0 / 12 + 5);
        Assert.Null(Flight(Read(WithWellRail(36.0 / 12, [over])), "s")["sides"]);
    }

    [Fact]
    public void A_top_rail_not_stated_a_handrail_still_lets_the_sides_be_read_but_sends_no_handrails()
    {
        // wholly at or under handrail height over the flight, it never narrows the width above it; which of it is a
        // handrail isn't stated, so the width at the handrail and the handrails aren't measured
        var read = Read(WithWellRail(36.0 / 12, marked: false));
        Assert.Equal("open", Flight(read, "s")["sides"]!["right"]!.GetValue<string>());
        Assert.Null(Flight(read, "s")["handrails"]);
        Assert.Contains("isn't set on the type of railing", Note(read, "s", "handrails"));
    }

    // ---- overhead ---------------------------------------------------------------------------------------------

    [Fact]
    public void Another_stairs_railing_over_the_flight_is_read_as_any_solid_is()
    {
        // the next stair's railing 12 ft up over house 2's flight (more than 80 in over its nosings): its underside is
        // overhead, never a refusal
        FakeHouse NextRail(double z0, double z1, bool onAStair = true)
        {
            var h = FakeHouse.Draw(Two);
            var faces = h.StairBox(h.StairDrawing("s1"), 8, 12.5, -1, 1, z0, z1);
            h.AddNear("s1", new NearbyElement("next-rail", "OST_StairsRailing", "Next stair's railing", Faces: faces));
            if (onAStair)
            {
                h.Stairs.Add(new StairRecord { UniqueId = "stair-next", Name = "Next stair", IsByComponent = true, Railings = ["next-rail"] });
                h.Railings!.Add(new RailingRecord { UniqueId = "next-rail", Name = "Next stair's railing", Host = "stair-next", Parts = [new("next-rail", RailingPartKind.Railing, [faces])] });
            }
            return h;
        }
        var over = Flight(Read(NextRail(17.5, 17.7)), "s1")["overhead"]!.AsArray();
        Assert.Contains(over, piece => piece!.AsArray().All(p => Math.Abs(p![2]!.GetValue<double>() - 17.5) < 1e-9));
        // one standing across the line of nosings refuses it
        Assert.Contains("crosses the flight", Note(Read(NextRail(1, 12.2)), "s1", "overhead"));
        // review round 2: one within 80 in over the nosings (a wall handrail, a guard's top rail overhanging the treads)
        // is never read as a ceiling: refused; and a railing on no stair Gordium read, the same
        Assert.Contains("within 80 in over its nosings", Note(Read(NextRail(12, 12.2)), "s1", "overhead"));
        Assert.Contains("isn't read as its handrail", Note(Read(NextRail(17.5, 17.7, onAStair: false)), "s1", "overhead"));
    }

    [Fact]
    public void A_toposolid_whose_box_reaches_over_the_flight_is_read_as_any_solid_is()
    {
        // the ground under house 2's stair, rising far behind it (its box over the flight): wholly under the flight,
        // nothing of it is overhead and the overhead is still read (the twelve-unit building's lot, Revit 2027.4)
        var house = FakeHouse.Draw(Two);
        var st = house.StairDrawing("s1");
        var under = house.StairBox(st, -5, 20, -5, 5, -4, -1.5);            // more than a foot under the floor at the foot
        var high = house.StairBox(st, 30, 40, -5, 5, -4, 16);                 // the lot rising out of the flight's way
        house.AddNear("s1", new NearbyElement("topo", "OST_Toposolid", "Grassland", Faces: [.. under, .. high]));
        var read = Read(house);
        Assert.Equal(Flight(Read(FakeHouse.Draw(Two)), "s1")["overhead"]!.ToJsonString(), Flight(read, "s1")["overhead"]!.ToJsonString());
        // ground standing across the flight (a stair dug into a slope): refused, never passed over
        house = FakeHouse.Draw(Two);
        house.AddNear("s1", new NearbyElement("topo", "OST_Toposolid", "Grassland", Faces: house.StairBox(st, 6, 20, -5, 5, -4, 12)));
        Assert.Contains("crosses the flight", Note(Read(house), "s1", "overhead"));
    }

    [Fact]
    public void The_stretch_one_tread_depth_past_the_bottom_riser_is_read_overhead_too()
    {
        // house 2: the upper floor's underside, 9 ft up, runs back past its bottom riser (s 0) over the floor at the foot
        var house = FakeHouse.Draw(Two);
        var st = house.StairDrawing("s1");
        var read = Read(house);
        var pts = Flight(read, "s1")["overhead"]!.AsArray().SelectMany(piece => piece!.AsArray())
            .Select(p => FakeHouse.StairFrame(st, p![0]!.GetValue<double>(), p[1]!.GetValue<double>()).S).ToList();
        Assert.True(pts.Min() < -10.0 / 12 + 1e-9, $"overhead reaches back to s {pts.Min()}");   // a tread depth (10 in) and more
        // a bar floating in that stretch, above the line carried down to the floor (s -0.8 to -0.7 ft: the line there
        // 0.025 to 0.1 ft up) and more than a foot over the floor: it is overhead
        var bar = FakeHouse.Draw(Two);
        bar.AddNear("s1", new NearbyElement("bar", "OST_GenericModel", "Bar", Faces: bar.StairBox(st, -0.8, -0.7, -1, 1, 1.5, 1.6)));
        Assert.Contains(Flight(Read(bar), "s1")["overhead"]!.AsArray(), piece => piece!.AsArray().All(p => Math.Abs(p![2]!.GetValue<double>() - 1.5) < 1e-9));
        // one under the first tread's height (review round 1: judged against that height it was under the line and
        // dropped), or something standing in that stretch from the floor up, stands on the landing in front of the first
        // riser (the foot's landing PR): the first riser is refused, and with it the stretch
        bar = FakeHouse.Draw(Two);
        bar.AddNear("s1", new NearbyElement("bar", "OST_GenericModel", "Bar", Faces: bar.StairBox(st, -0.8, -0.7, -1, 1, 0.15, 0.3)));
        Assert.Contains("stands on the floor in front of its first riser", Note(Read(bar), "s1", "bottom_elevation"));
        house.AddNear("s1", new NearbyElement("post", "OST_Columns", "Post", Faces: house.StairBox(st, -0.5, -0.3, -1, -0.8, 0, 9)));
        read = Read(house);
        Assert.Null(Flight(read, "s1")["bottom_elevation"]);
        Assert.Contains("Columns \"Post\" stands on the floor in front of its first riser", Note(read, "s1", "bottom_elevation"));
    }
}
