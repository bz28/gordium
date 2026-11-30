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
        // only over its left half: no one straight edge across the run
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
        Assert.Contains("reaches back over the last tread", Note(read, "nosings"));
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

        // a top inside the slab's thickness (two floors drawn into each other) is no slab's underside: refused
        house = FakeHouse.Draw(Two);
        house.AddNear("s1", new NearbyElement("topo", "OST_Toposolid", "Grassland", Faces: house.StairBox(st, -6, 20, -5, 5, -4, -0.5)));
        read = Read(house);
        Assert.Null(Flight(read)["bottom_elevation"]);
        Assert.Contains("at different heights", Note(read, "bottom_elevation"));
    }
}
