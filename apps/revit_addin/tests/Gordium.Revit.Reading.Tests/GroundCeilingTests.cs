using System.Text.Json.Nodes;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>A Toposolid whose box reaches over the rooms (the twelve-unit apartment building's finding 4,
/// test_data/test_sites/new_york/ithaca_city/twelve_unit_apartment/README.md: the lot rises behind the building, so the
/// ground's box is over every room, and 36 rooms' ceilings were left out though the ground is below every floor). The
/// ground is passed over where its top over the room's plan is at or under the floor (then none of it is over the
/// floor); ground standing in a room, or a curved face or edge where its box reaches over the room, still leaves the
/// ceilings out. The fake
/// story's office A (RouteDrawing.cs: x 0 to 20, y 0 to 9.5, its floor at 0, its ceiling 9 ft up).</summary>
public sealed class GroundCeilingTests
{
    private static JsonObject Room(InteriorReadResult r, string id) => FakeFloor.Part(r, "rooms", id)!;

    /// <summary>The ground: a flat top <paramref name="under"/> high over x -10 to 30 (office A and round it), and from
    /// there rising to 16 ft at x 60 (out beyond the building), its underside 4 ft down.</summary>
    private static NearbyElement Ground(FakeFloor f, double under = -0.5)
    {
        var flat = f.Face(new(0, 0, 1), [(-10, -10, under), (30, -10, under), (30, 20, under), (-10, 20, under)]);
        var slope = new Xyz(-(16 - under) / 30, 0, 1);
        var len = Math.Sqrt(slope.X * slope.X + 1);
        var rising = f.Face(new(slope.X / len, 0, 1 / len), [(30, -10, under), (60, -10, 16), (60, 20, 16), (30, 20, under)]);
        var bottom = f.Face(new(0, 0, -1), [(-10, -10, -4), (-10, 20, -4), (60, 20, -4), (60, -10, -4)]);
        return new NearbyElement("topo", "OST_Toposolid", "Grassland", Faces: [flat, rising, bottom]);
    }

    [Fact]
    public void Ground_whose_box_reaches_over_a_room_but_lies_under_its_floor_leaves_its_ceilings_read()
    {
        var floor = new FakeFloor();
        var before = Room(InteriorReader.Read(floor.Model()), "A")["ceilings"]!.ToJsonString();
        floor.AddOver("A", Ground(floor));
        var read = InteriorReader.Read(floor.Model());
        Assert.Equal(before, Room(read, "A")["ceilings"]!.ToJsonString());
        Assert.Null(FakeFloor.Note(read, "A", "ceilings"));
    }

    [Fact]
    public void Ground_standing_in_a_room_or_curved_over_it_leaves_its_ceilings_out()
    {
        // its top a foot over the floor across the room (a room dug into the slope)
        var floor = new FakeFloor();
        floor.AddOver("A", Ground(floor, under: 1));
        var read = InteriorReader.Read(floor.Model());
        Assert.Null(Room(read, "A")["ceilings"]);
        Assert.Contains("(the ground) rises", FakeFloor.Note(read, "A", "ceilings"));
        // its rising face curved and over the room's box: never read as a chord
        floor = new FakeFloor();
        var g = Ground(floor);
        var faces = g.Faces!.ToList();
        faces[1] = faces[1] with { Points = [.. faces[1].Points, floor.Fake.Place(10, 5, 8)] };   // a point over office A
        floor.AddOver("A", g with { Faces = faces.Select((x, k) => k == 1 ? x with { Planar = false } : x).ToList() });
        read = InteriorReader.Read(floor.Model());
        Assert.Null(Room(read, "A")["ceilings"]);
        Assert.Contains("(the ground) is curved or has a curved edge", FakeFloor.Note(read, "A", "ceilings"));

        // review round 1: a top sloping across the room, a foot under the floor at x 0 and 3 in over it at x 20: its
        // highest over the room is at a corner of its part there, read on the slope's own plane
        floor = new FakeFloor();
        var rise = 1.25 / 20;
        var len = Math.Sqrt(rise * rise + 1);
        var sloped = floor.Face(new(-rise / len, 0, 1 / len), [(0, -10, -1), (20, -10, 0.25), (20, 20, 0.25), (0, 20, -1)]);
        var under = floor.Face(new(0, 0, -1), [(0, -10, -4), (0, 20, -4), (20, 20, -4), (20, -10, -4)]);
        floor.AddOver("A", new NearbyElement("topo", "OST_Toposolid", "Grassland", Faces: [sloped, under]));
        read = InteriorReader.Read(floor.Model());
        Assert.Null(Room(read, "A")["ceilings"]);
        Assert.Contains("(the ground) rises 3 in above its floor", FakeFloor.Note(read, "A", "ceilings"));

        // review round 2: a raised top beside the room (x 24 to 60, 3 ft up) with one arc edge, whose bulge may reach over
        // the room though its corners don't: the ground's box reaches over the room above its floor, so it refuses
        floor = new FakeFloor();
        var top = floor.Face(new(0, 0, 1), [(24, -20, 3), (60, -20, 3), (60, 30, 3), (24, 30, 3)]);
        top = top with { Loops = [top.Loops[0].Select((c, k) => k == 3 ? c with { IsLine = false } : c).ToList()] };
        var bottom = floor.Face(new(0, 0, -1), [(15, -20, 2), (15, 30, 2), (60, 30, 2), (60, -20, 2)]);
        floor.AddOver("A", FakeHouse.Boxed(new NearbyElement("topo", "OST_Toposolid", "Grassland", Faces: [top, bottom])));
        read = InteriorReader.Read(floor.Model());
        Assert.Null(Room(read, "A")["ceilings"]);
        Assert.Contains("has a curved edge", FakeFloor.Note(read, "A", "ceilings"));

        // review round 3: ground a basement cuts through (its top 3 ft up and its underside 1 ft up, each with a hole
        // round office A): no face of it over the room, so its underside, read by its outer loop alone, is no ceiling
        floor = new FakeFloor();
        var before = Room(InteriorReader.Read(floor.Model()), "A")["ceilings"]!.ToJsonString();
        SurfaceRecord Holed(double z, int up)
        {
            List<(double X, double Y)> outer = [(-20, -20), (60, -20), (60, 40), (-20, 40)], hole = [(-1, -1), (21, -1), (21, 11), (-1, 11)];
            LoopCurve L((double X, double Y) p) => new(floor.Fake.Place(p.X, p.Y, z), true);
            return new SurfaceRecord(true, floor.Fake.Place(0, 0, up) - floor.Fake.Place(0, 0, 0),
                [outer.Select(L).ToList(), Enumerable.Reverse(hole).Select(L).ToList()],
                [.. outer.Select(p => floor.Fake.Place(p.X, p.Y, z)), .. hole.Select(p => floor.Fake.Place(p.X, p.Y, z))]);
        }
        floor.AddOver("A", FakeHouse.Boxed(new NearbyElement("topo", "OST_Toposolid", "Grassland", Faces: [Holed(3, 1), Holed(1, -1)])));
        read = InteriorReader.Read(floor.Model());
        Assert.Equal(before, Room(read, "A")["ceilings"]!.ToJsonString());
    }
}
