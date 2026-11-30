using System.Text.Json.Nodes;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The floor in front of a flight's first riser, a landing's depth (36 in, R311.7.6) deep: anything standing
/// on it from 1/16 in to a foot up, whatever its category (a step drawn as casework, furniture or a generic model), or a
/// drop anywhere within it, is a riser the flight doesn't count, so its first riser is refused (the skeptic of review
/// round 4 of the first-flights PR: only the 1 in strip in front of the riser was looked at, and furniture, casework and
/// specialty equipment never). House 2 drawn as fake Revit records (InteriorDrawing.cs): its floor at the foot is 3 ft
/// deep, the flight 3 ft wide (a from -1.5 to 1.5), its first riser at s 0.</summary>
public sealed class StairFootTests
{
    private const string Two = "2_two_story_small_window";

    private static JsonObject Flight(InteriorReadResult r) =>
        r.Interior["stairs"]!.AsArray().Select(x => x!.AsObject()).First(x => x["id"]!.GetValue<string>() == "run-s1");

    private static string? Note(InteriorReadResult r, string field) =>
        r.Notes.FirstOrDefault(n => n.Part == "run-s1" && n.Field == field)?.Why;

    private static InteriorReadResult Read(FakeHouse h) => InteriorReader.Read(h.Model());

    private static InteriorReadResult With(params Func<FakeHouse, JsonObject, NearbyElement>[] make)
    {
        var house = FakeHouse.Draw(Two);
        var st = house.StairDrawing("s1");
        foreach (var m in make)
            house.AddNear("s1", m(house, st));
        return Read(house);
    }

    [Fact]
    public void A_step_on_the_landing_whatever_its_category_refuses_the_first_riser()
    {
        Assert.Equal(0.0, Flight(Read(FakeHouse.Draw(Two)))["bottom_elevation"]!.GetValue<double>(), 9);
        // a 4 in step a foot deep, 2 ft out (beyond the 1 in strip), drawn in each category the floor search passes over
        foreach (var category in new[] { "OST_Casework", "OST_Furniture", "OST_SpecialityEquipment", "OST_GenericModel" })
        {
            var read = With((h, st) => FakeHouse.Boxed(new("step", category, "Step", Faces: h.StairBox(st, -3, -2, -1.5, 1.5, 0, 4.0 / 12))));
            Assert.Null(Flight(read)["bottom_elevation"]);
            Assert.Contains("stands on the floor in front of its first riser", Note(read, "bottom_elevation"));
            Assert.Null(Flight(read)["nosings"]);
        }
        // a table 30 in high, 2 ft 9 in out at its far edge: its legs stand on the landing
        var table = With((h, st) => FakeHouse.Boxed(new("table", "OST_Furniture", "Table", Faces: h.StairBox(st, -2.75, -1.5, -1, 1, 0, 2.5))));
        Assert.Contains("Furniture \"Table\" stands on the floor", Note(table, "bottom_elevation"));
    }

    [Fact]
    public void What_is_overhead_a_door_or_beyond_the_landing_leaves_the_first_riser_read()
    {
        // a light 7 ft up over the landing, a door's leaf drawn open over it, a step 3 ft 1 in out (beyond 36 in)
        var read = With((h, st) => FakeHouse.Boxed(new("light", "OST_LightingFixtures", "Pendant", Faces: h.StairBox(st, -2, -1, -0.5, 0.5, 7, 7.5))),
                        (h, st) => FakeHouse.Boxed(new("door", "OST_Doors", "Door", Faces: h.StairBox(st, -3, -0.2, 1.3, 1.45, 0, 7))),
                        (h, st) => FakeHouse.Boxed(new("step", "OST_GenericModel", "Step", Faces: h.StairBox(st, -4, -3.1, -1.5, 1.5, 0, 4.0 / 12))));
        Assert.Equal(0.0, Flight(read)["bottom_elevation"]!.GetValue<double>(), 9);
        Assert.Null(Note(read, "bottom_elevation"));
    }

    [Fact]
    public void A_block_filling_the_whole_landing_refuses_the_first_riser()
    {
        // review round 2: 18 in high and exactly the landing (s -3 to 0, the flight's width): no face of it within the
        // landing over the floor, the block itself is
        var read = With((h, st) => FakeHouse.Boxed(new("block", "OST_GenericModel", "Block", Faces: h.StairBox(st, -3, 0, -1.5, 1.5, 0, 1.5))));
        Assert.Null(Flight(read)["bottom_elevation"]);
        Assert.Contains("GenericModel \"Block\" stands on the floor in front of its first riser", Note(read, "bottom_elevation"));
    }

    [Fact]
    public void A_wall_a_hair_inside_the_side_line_is_beside_the_landing_not_on_it()
    {
        // review round 3: a wall carrying on past the first riser, its face 1/32 in inside the tread ends' line (a = 1.5):
        // within the 1/16 in margin, its top and bottom meeting in a sliver of the landing, it stands beside it
        var read = With((h, st) => FakeHouse.Boxed(new("wall", "OST_Walls", "Wall", Faces: h.StairBox(st, -3, -0.1, 1.5 - 1.0 / 32 / 12, 2, 0, 9))));
        Assert.Equal(0.0, Flight(read)["bottom_elevation"]!.GetValue<double>(), 9);
    }

    [Fact]
    public void A_drop_within_a_landings_depth_refuses_the_first_riser()
    {
        // the floor at the foot only 2 ft deep, a floor 7 1/2 in lower beyond it: a riser 2 ft out
        var house = FakeHouse.Draw(Two);
        var st = house.StairDrawing("s1");
        house.SetRun("s1", r => r with { Near = r.Near!.Where(e => e.UniqueId != "foot-s1").ToList() });
        house.AddNear("s1", FakeHouse.Boxed(new("foot2", "OST_Floors", "Floor", Faces: house.StairBox(st, -2, 0, -1.5, 1.5, -1, 0))));
        house.AddNear("s1", FakeHouse.Boxed(new("lower", "OST_Floors", "Floor", Faces: house.StairBox(st, -6, -2, -1.5, 1.5, -1.5, -7.5 / 12))));
        var read = Read(house);
        Assert.Null(Flight(read)["bottom_elevation"]);
        Assert.Contains("isn't at its height for a landing's depth (36 in)", Note(read, "bottom_elevation"));
        Assert.Contains("from 24 in out", Note(read, "bottom_elevation"));
        // two floors at its height meeting across the landing (a joint): one floor, read
        house = FakeHouse.Draw(Two);
        house.SetRun("s1", r => r with { Near = r.Near!.Where(e => e.UniqueId != "foot-s1").ToList() });
        house.AddNear("s1", FakeHouse.Boxed(new("foot2", "OST_Floors", "Floor", Faces: house.StairBox(st, -2, 0, -1.5, 1.5, -1, 0))));
        house.AddNear("s1", FakeHouse.Boxed(new("foot3", "OST_Floors", "Floor", Faces: house.StairBox(st, -4, -2, -1.5, 1.5, -1, 0))));
        Assert.Equal(0.0, Flight(Read(house))["bottom_elevation"]!.GetValue<double>(), 9);

        // review round 4: the drop covered by a cabinet's top flush with the floor, or by a floor divided into parts
        // (an excluded part a hole its faces don't show): neither is floor, refused
        foreach (var cover in new[]
                 {
                     new NearbyElement("cab", "OST_Casework", "Cabinet", Faces: house.StairBox(st, -3, -2, -1.5, 1.5, -7.5 / 12, 0)),
                     new NearbyElement("parts", "OST_Floors", "Floor", Faces: house.StairBox(st, -3, -2, -1.5, 1.5, -1, 0)) { HasParts = true },
                     // its skeptic: a structural foundation's slab divided into parts, and a mass flush with the floor
                     new NearbyElement("pad", "OST_StructuralFoundation", "Slab", Faces: house.StairBox(st, -3, -2, -1.5, 1.5, -1, 0)) { HasParts = true },
                     new NearbyElement("mass", "OST_Mass", "Mass", Faces: house.StairBox(st, -3, -2, -1.5, 1.5, -1, 0)),
                 })
        {
            house = FakeHouse.Draw(Two);
            house.SetRun("s1", r => r with { Near = r.Near!.Where(e => e.UniqueId != "foot-s1").ToList() });
            house.AddNear("s1", FakeHouse.Boxed(new("foot2", "OST_Floors", "Floor", Faces: house.StairBox(st, -2, 0, -1.5, 1.5, -1, 0))));
            house.AddNear("s1", FakeHouse.Boxed(cover));
            Assert.Null(Flight(Read(house))["bottom_elevation"]);
        }
    }

    [Fact]
    public void A_linked_model_over_the_landing_alone_leaves_the_flight_out()
    {
        // review round 1: a loaded link whose box covers only the floor 1 to 3 ft in front of the first riser
        var house = FakeHouse.Draw(Two);
        var st = house.StairDrawing("s1");
        var box = FakeHouse.Boxed(new("x", "OST_GenericModel", "X", Faces: house.StairBox(st, -3, -1, -1.5, 1.5, 0, 0.5))).Box!;
        house.Links.Add(new InteriorLink("link-1", "Casework.rvt", true, box, 0, 0, false));
        Assert.Contains("linked model \"Casework.rvt\" reaches over this flight", Note(Read(house), "bottom_elevation"));
    }

    [Fact]
    public void Something_unreadable_on_the_landing_refuses_the_first_riser()
    {
        var read = With((h, st) => FakeHouse.Boxed(new("box", "OST_GenericModel", "Block", Faces: h.StairBox(st, -2.5, -2, -1, 1, 0, 0.5))) with
        {
            Faces = null, GeometryFailed = true,
        });
        Assert.Contains("couldn't be read", Note(read, "bottom_elevation"));
        // a curved face standing there, by its box whatever its points say: each face kept only at a point on the floor
        // (review rounds 1 and 2: its points alone never refuse it, so the box does; added as it is, its box the prism's)
        var house = FakeHouse.Draw(Two);
        var st = house.StairDrawing("s1");
        var planter = FakeHouse.Boxed(new("planter", "OST_GenericModel", "Planter", Faces: house.StairBox(st, -2.5, -2, -1, 1, 0, 0.5)));
        var floorZ = planter.Faces!.SelectMany(f => f.Points).Min(p => p.Z);
        planter = planter with { Faces = [.. planter.Faces!.Select(f => f with { Planar = false, Points = [f.Points[0] with { Z = floorZ }] })] };
        house.SetRun("s1", r => r with { Near = [.. r.Near!, planter] });
        read = Read(house);
        Assert.Contains("stands on the floor in front of its first riser", Note(read, "bottom_elevation"));
    }
}
