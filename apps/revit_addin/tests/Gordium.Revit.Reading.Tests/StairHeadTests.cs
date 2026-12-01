using System.Text.Json.Nodes;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Each stair's first flight (the twelve-unit apartment building's finding 3, test_data/test_sites/new_york/
/// ithaca_city/twelve_unit_apartment/README.md: the first flight of each stair wasn't read). A landing whose top reaches
/// back over the last tread (Revit 2027.4's run type "3/4 in Nosing": the run's sloped riser meets the landing's top
/// 3/4 in back over the last tread) has its front edge read as the top nosing, the foremost projection 1011.5.2
/// measures to, where that edge is exact; the drawn treads are still checked against the typed depth. And a top lying
/// wholly under a slab (the Toposolid under Level 1's floor) is under that slab, never a second floor at the foot.
/// House 2 drawn as fake Revit records (InteriorDrawing.cs).</summary>
public sealed class StairHeadTests
{
    private const string Two = "2_two_story_small_window";

    private static JsonObject Flight(InteriorReadResult r) =>
        r.Interior["stairs"]!.AsArray().Select(x => x!.AsObject()).First(x => x["id"]!.GetValue<string>() == "run-s1");

    private static string? Note(InteriorReadResult r, string field) =>
        r.Notes.FirstOrDefault(n => n.Part == "run-s1" && n.Field == field)?.Why;

    private static InteriorReadResult Read(FakeHouse h) => InteriorReader.Read(h.Model());

    /// <summary>House 2 with its last tread's top run on 1 1/2 in under the floor at the head (as Revit draws a tread
    /// whose sloped riser meets the landing above it: the tread's top reaches back under the landing's nosing), and no
    /// riser board of its own: the floor's edge, on the riser line, reaches back over the last tread's top.</summary>
    private static FakeHouse UnderTheNosing()
    {
        var house = FakeHouse.Draw(Two);
        var st = house.StairDrawing("s1");
        double b = 0, r = 0.625, t = 10.0 / 12;
        var faces = new List<SurfaceRecord>();
        for (var k = 1; k < 16; k++)
            faces.AddRange(house.StairBox(st, (k - 1) * t, k * t + (k == 15 ? 1.5 / 12 : 0), -1.5, 1.5, b + k * r - 1.0 / 12, b + k * r));
        house.SetRun("s1", run => run with
        {
            Faces = faces,
            Near = run.Near!.Select(e => e.UniqueId == "run-s1" ? e with { Faces = faces } : e).ToList(),
        });
        return house;
    }

    [Fact]
    public void A_landings_edge_reaching_back_over_the_last_tread_is_the_top_nosing()
    {
        var plain = Flight(Read(FakeHouse.Draw(Two)));
        var read = Read(UnderTheNosing());
        var s1 = Flight(read);
        // the floor's edge on the riser line (12.5 ft) is the top nosing, 10 in from the last tread's: as drawn plainly
        Assert.Equal(plain["nosings"]!.ToJsonString(), s1["nosings"]!.ToJsonString());
        var ev = read.Evidence["stairs"]!["run-s1"]!;
        Assert.Equal(12.5, ev["head_nosing"]!.GetValue<double>(), 9);
        Assert.Equal(1.5 / 12, ev["head_reaches_back"]!.GetValue<double>(), 9);
        // the flight ends there: its sides and overhead read as before
        Assert.Equal(plain["sides"]!.ToJsonString(), s1["sides"]!.ToJsonString());
        Assert.NotNull(s1["overhead"]);
    }

    [Fact]
    public void A_floor_reaching_back_over_part_of_the_last_treads_width_or_above_the_head_isnt_read()
    {
        // the floor at the head full width on the riser line, and a lip of the same floor reaching back over the last
        // tread's left half only: no one straight edge across the run
        var house = UnderTheNosing();
        var st = house.StairDrawing("s1");
        house.SetRun("s1", r => r with
        {
            Near = [.. r.Near!.Where(e => e.UniqueId != "head-s1"),
                    FakeHouse.Boxed(new("head-left", "OST_Floors", "Landing", Faces: house.StairBox(st, 12.5, 15.5, -1.5, 1.5, 9, 10))),
                    FakeHouse.Boxed(new("lip", "OST_Floors", "Lip", Faces: house.StairBox(st, 12.4, 12.5, 0, 1.5, 9, 10)))],
        });
        var read = Read(house);
        Assert.Null(Flight(read)["nosings"]);
        Assert.Contains("not over its whole width from one straight edge", Note(read, "nosings"));

        // something sloping up through the head's height over the last tread (a wedge at its edge): refused
        house = UnderTheNosing();
        var c = new List<(double X, double Y, double Z)>();
        foreach (var top in new[] { false, true })
            foreach (var (s, a) in new[] { (12.45, -1.5), (12.6, -1.5), (12.6, 1.5), (12.45, 1.5) })
            {
                var (x, y) = FakeHouse.StairAt(st, s, a);
                c.Add((x, y, top ? 9.5 + (s - 12.45) / 0.15 : 9.4));
            }
        house.AddNear("s1", new NearbyElement("wedge", "OST_GenericModel", "Wedge", Faces: house.Hexahedron(c)));
        read = Read(house);
        Assert.Null(Flight(read)["nosings"]);
        Assert.Contains("GenericModel \"Wedge\" crosses the head's height over the last tread", Note(read, "nosings"));
    }

    [Fact]
    public void Something_on_the_strip_the_landing_reaches_back_over_or_a_ledge_under_it_refuses()
    {
        // review round 1: a kerb 1/2 in deep on the landing between its edge and the riser line, set into it 1 in and
        // standing 3/4 in proud (round 2: so only the re-read of the floor from the edge back finds it)
        var house = UnderTheNosing();
        var st = house.StairDrawing("s1");
        house.AddNear("s1", new NearbyElement("kerb", "OST_GenericModel", "Kerb", Faces: house.StairBox(st, 12.52, 12.56, -1.5, 1.5, 10 - 1.0 / 12, 10 + 0.75 / 12)));
        var read = Read(house);
        Assert.Null(Flight(read)["nosings"]);
        Assert.Contains("from its edge back past the riser line", Note(read, "nosings"));

        // something resting on the floor behind its edge over the last tread, 3 ft tall (its underside at the head's
        // height, its top beyond the re-read's foot): refused by its underside
        house = UnderTheNosing();
        house.AddNear("s1", new NearbyElement("post", "OST_GenericModel", "Post", Faces: house.StairBox(st, 12.52, 12.56, -1.5, 1.5, 10, 13)));
        read = Read(house);
        Assert.Null(Flight(read)["nosings"]);
        Assert.Contains("GenericModel \"Post\" rests on the floor at its head", Note(read, "nosings"));

        // review round 2: a trim under the landing's edge, its top 1/8 in under the landing's, projecting 1/2 in ahead of
        // the edge over the last tread: the real foremost projection, not read
        house = UnderTheNosing();
        house.AddNear("s1", new NearbyElement("trim", "OST_GenericModel", "Trim", Faces: house.StairBox(st, 12.5 - 0.5 / 12, 12.5, -1.5, 1.5, 10 - 0.5 / 12, 10 - 0.125 / 12)));
        read = Read(house);
        Assert.Null(Flight(read)["nosings"]);
        Assert.Contains("ahead of the floor's edge (a trim", Note(read, "nosings"));
        // review round 3: the same trim drawn as a mesh (its box alone), and with no box at all
        foreach (var boxed in new[] { true, false })
        {
            house = UnderTheNosing();
            var trim = FakeHouse.Boxed(new NearbyElement("trim", "OST_GenericModel", "Trim",
                                                         Faces: house.StairBox(st, 12.5 - 0.5 / 12, 12.5, -1.5, 1.5, 10 - 0.5 / 12, 10 - 0.125 / 12)));
            house.AddNear("s1", trim with { Faces = null, GeometryFailed = true, Box = boxed ? trim.Box : null });
            read = Read(house);
            Assert.Null(Flight(read)["nosings"]);
            Assert.Contains("couldn't be read", Note(read, "nosings"));
        }

        // a structural slab 1 in under a finish floor at the head reaching 1 1/2 in on past it over the last tread: at
        // the head the slab's top is never set aside as under the finish (house 2 plain, its riser line at 12.5)
        house = FakeHouse.Draw(Two);
        house.SetRun("s1", r => r with
        {
            Near = [.. r.Near!.Where(e => e.UniqueId != "head-s1"),
                    FakeHouse.Boxed(new("finish", "OST_Floors", "Finish", Faces: house.StairBox(st, 12.5, 15.5, -1.5, 1.5, 10 - 1.0 / 12, 10))),
                    FakeHouse.Boxed(new("slab", "OST_Floors", "Slab", Faces: house.StairBox(st, 12.5 - 1.5 / 12, 15.5, -1.5, 1.5, 9, 10 - 1.0 / 12)))],
        });
        read = Read(house);
        Assert.Null(Flight(read)["nosings"]);
        Assert.Contains("at different heights", Note(read, "nosings"));
    }

    [Fact]
    public void Something_below_the_heads_height_ahead_of_the_floors_edge_or_with_no_floor_over_it_refuses()
    {
        // a chamfer sloping up to the head's height ahead of the landing's edge (s 12.3 to 12.5, rising 9.9 to 10 ft)
        var house = UnderTheNosing();
        var st = house.StairDrawing("s1");
        var c = new List<(double X, double Y, double Z)>();
        foreach (var up in new[] { false, true })
            foreach (var (s, a) in new[] { (12.3, -1.5), (12.5, -1.5), (12.5, 1.5), (12.3, 1.5) })
            {
                var (x, y) = FakeHouse.StairAt(st, s, a);
                c.Add((x, y, up ? 9.9 + (s - 12.3) / 0.2 * 0.1 : 9.8));
            }
        house.AddNear("s1", new NearbyElement("chamfer", "OST_GenericModel", "Chamfer", Faces: house.Hexahedron(c)));
        var read = Read(house);
        Assert.Null(Flight(read)["nosings"]);
        Assert.Contains("ahead of the floor's edge", Note(read, "nosings"));

        // review round 3: a bevel within 1/16 in of the head's height ahead of the landing's edge (s 12.458 to 12.5,
        // from 1/32 in under the head up to it), its bottom on the last tread (round 4): only the under-ahead check sees it
        house = UnderTheNosing();
        var b = new List<(double X, double Y, double Z)>();
        foreach (var up in new[] { false, true })
            foreach (var (s, a) in new[] { (12.5 - 0.5 / 12, -1.5), (12.5, -1.5), (12.5, 1.5), (12.5 - 0.5 / 12, 1.5) })
            {
                var (x, y) = FakeHouse.StairAt(st, s, a);
                b.Add((x, y, up ? 10 - (0.03125 / 12) * (12.5 - s) / (0.5 / 12) : 9.375));
            }
        house.AddNear("s1", new NearbyElement("bevel", "OST_GenericModel", "Bevel", Faces: house.Hexahedron(b)));
        read = Read(house);
        Assert.Null(Flight(read)["nosings"]);
        Assert.Contains("something under the floor at its head's height reaches over the last tread ahead of", Note(read, "nosings"));

        // the same chamfer over the last tread of the plain house (the floor at its head on the riser line): something
        // at the head's height over the last tread with no floor top over it
        house = FakeHouse.Draw(Two);
        house.AddNear("s1", new NearbyElement("chamfer", "OST_GenericModel", "Chamfer", Faces: house.Hexahedron(c)));
        read = Read(house);
        Assert.Null(Flight(read)["nosings"]);
        Assert.Contains("with no floor top over it", Note(read, "nosings"));
    }

    [Fact]
    public void A_floor_edge_reaching_back_farther_than_the_typed_tread_is_still_refused_by_the_treads_check()
    {
        // review round 1's 8.5 in tread: read to the edge, the last tread is drawn 8.5 in, the typed 10 in: not sent
        var house = FakeHouse.Draw(Two);
        var st = house.StairDrawing("s1");
        house.SetRun("s1", r => r with
        {
            Near = [.. r.Near!.Where(e => e.UniqueId != "head-s1"),
                    FakeHouse.Boxed(new("head2", "OST_Floors", "Landing", Faces: house.StairBox(st, 12.5 - 1.5 / 12, 15.5, -1.5, 1.5, 10 - 1.0 / 12, 10)))],
        });
        var read = Read(house);
        Assert.Null(Flight(read)["nosings"]);
        Assert.Contains("is drawn 8.5 in deep", Note(read, "nosings"));
    }

    // ---- a top under a slab at the foot --------------------------------------------------------------------

    [Fact]
    public void The_ground_under_the_floor_at_the_foot_is_under_the_slab_never_a_second_floor()
    {
        // house 2's floor at the foot is a slab 1 ft thick (its top 0, its underside -1); the ground's top meets its
        // underside, as a Toposolid under Level 1's slab does (the twelve-unit building, 6 in down)
        var house = FakeHouse.Draw(Two);
        var st = house.StairDrawing("s1");
        house.AddNear("s1", new NearbyElement("topo", "OST_Toposolid", "Grassland", Faces: house.StairBox(st, -6, 20, -5, 5, -4, -1)));
        var read = Read(house);
        Assert.Equal(0.0, Flight(read)["bottom_elevation"]!.GetValue<double>(), 9);
        Assert.Equal(16, Flight(read)["nosings"]!.AsArray().Count);
        Assert.Contains("Toposolid", read.Evidence["stairs"]!["run-s1"]!["tops_under_a_slab"]![0]!.GetValue<string>());

        // review round 4: a step in front of the first riser (4 in deep, 3 in high, resting on the floor: its top and underside over the strip) hides no
        // floor: the floor under it and the step at different heights, refused
        house = FakeHouse.Draw(Two);
        house.AddNear("s1", new NearbyElement("step", "OST_Floors", "Step", Faces: house.StairBox(st, -4.0 / 12, 0, -1.5, 1.5, 0, 0.25)));
        read = Read(house);
        Assert.Null(Flight(read)["bottom_elevation"]);
        Assert.Contains("at different heights", Note(read, "bottom_elevation"));

        // the skeptic of review round 4: the same step on the ground, no floor slab at the foot (an outside stair): the
        // step covers no landing, so the ground isn't under a slab, the ground and the step at different heights, refused
        house = FakeHouse.Draw(Two);
        house.SetRun("s1", r => r with { Near = r.Near!.Where(e => e.UniqueId != "foot-s1").ToList() });
        house.AddNear("s1", new NearbyElement("topo", "OST_Toposolid", "Grassland", Faces: house.StairBox(st, -6, 20, -5, 5, -4, -0.625)));
        house.AddNear("s1", new NearbyElement("step", "OST_Floors", "Step", Faces: house.StairBox(st, -4.0 / 12, 0, -1.5, 1.5, -0.625, 0)));
        read = Read(house);
        Assert.Null(Flight(read)["bottom_elevation"]);
        Assert.Contains("at different heights", Note(read, "bottom_elevation"));

        // a top inside the slab's thickness (two floors drawn into each other) is no slab's underside: refused
        house = FakeHouse.Draw(Two);
        house.AddNear("s1", new NearbyElement("topo", "OST_Toposolid", "Grassland", Faces: house.StairBox(st, -6, 20, -5, 5, -4, -0.5)));
        read = Read(house);
        Assert.Null(Flight(read)["bottom_elevation"]);
        Assert.Contains("at different heights", Note(read, "bottom_elevation"));
    }
}
