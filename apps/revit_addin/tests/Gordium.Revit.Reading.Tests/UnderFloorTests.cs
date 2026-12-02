using System.Text.Json.Nodes;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>What is under a room's floor and what stands on it, as an architect expects (Europa, 2026-12-02): several
/// slabs whose tops are level are one floor; a step between slabs is never walked unremarked (the room is left out of the
/// routes); a slab sloped 1:20 or less is a walking surface, its slope sent so no route over it is read short; steeper is
/// a ramp (BCNYS 1012.1); no slab at all is said so; a slab standing above the floor says how high and what to fix; a
/// casework, furniture, equipment or fixture symbol drawn in plan alone refuses its room (its extents may hide floor:
/// merge train 8), but for a plumbing symbol under 12 in both ways (a floor drain), walked over. Each test pins a
/// decision that keeps a false pass out.</summary>
public sealed class UnderFloorTests
{
    private static JsonObject Room(InteriorReadResult r, string id) => FakeFloor.Part(r, "rooms", id)!;

    private static double Unconfirmed(JsonObject room) => room["floor_unconfirmed"]!.AsArray()
        .Sum(o => PlanGeometry.Area(o!.AsArray().Select(p => new P2(p![0]!.GetValue<double>(), p[1]!.GetValue<double>())).ToList()));

    private static FakeFloor Under(params NearbyElement[] slabs)
    {
        var floor = new FakeFloor();
        var i = floor.RoomIndex("A");
        floor.Rooms[i] = floor.Rooms[i] with { Under = [.. slabs] };
        return floor;
    }

    [Fact]
    public void Two_level_slabs_under_one_room_are_one_floor_and_a_step_between_them_is_never_walked()
    {
        // office A (x 0 to 20) over two slabs meeting at x 10, both tops at its floor: confirmed, nothing on no slab
        var f = new FakeFloor();
        var read = InteriorReader.Read(Under(new NearbyElement("s1", "OST_Floors", "Slab", Faces: f.Prism([(-1, -1), (10, -1), (10, 27), (-1, 27)], -1, 0)),
                                             new NearbyElement("s2", "OST_Floors", "Slab", Faces: f.Prism([(10, -1), (41, -1), (41, 27), (10, 27)], -1, 0))).Model());
        Assert.Equal(0.0, Room(read, "A")["floor_elevation"]!.GetValue<double>(), 9);
        Assert.Equal(0.0, Unconfirmed(Room(read, "A")), 9);

        // the second slab's top 6 in higher: a step inside the room (BCNYS 1003.5): its whole floor left out of the
        // routes, never walked across unremarked, and the step's height said
        read = InteriorReader.Read(Under(new NearbyElement("s1", "OST_Floors", "Slab", Faces: f.Prism([(-1, -1), (10, -1), (10, 27), (-1, 27)], -1, 0)),
                                         new NearbyElement("s2", "OST_Floors", "Slab", Faces: f.Prism([(10, -1), (41, -1), (41, 27), (10, 27)], -1, 0.5))).Model());
        Assert.Null(Room(read, "A")["floor_elevation"]);
        Assert.Equal(190.0, Unconfirmed(Room(read, "A")), 6);                     // the whole 20 by 9.5 ft
        Assert.Contains("a step of 6 in inside the room (BCNYS 1003.5", FakeFloor.Note(read, "A", "floor_elevation"));
        // and the route code is told why, in these words (never "no slab" guessed from the area: review round 1)
        Assert.Contains("a step of 6 in", Room(read, "A")["floor_unconfirmed_why"]!.GetValue<string>());

        // review round 1: a footing under the slab (its top 4 in down, under part of the room) is hidden by the slab
        // over it: no step, the floor confirmed as before
        read = InteriorReader.Read(Under(new NearbyElement("s1", "OST_Floors", "Slab", Faces: f.Prism([(-1, -1), (41, -1), (41, 27), (-1, 27)], -1, 0)),
                                         new NearbyElement("ftg", "OST_StructuralFoundation", "Footing", Faces: f.Prism([(5, 2), (8, 2), (8, 5), (5, 5)], -2, -4.0 / 12))).Model());
        Assert.Equal(0.0, Room(read, "A")["floor_elevation"]!.GetValue<double>(), 9);
        Assert.Equal(0.0, Unconfirmed(Room(read, "A")), 9);
        Assert.Null(Room(read, "A")["floor_unconfirmed_why"]);
    }

    /// <summary>A slab under the whole fake story whose top rises <paramref name="slope"/> (rise over run) eastward from
    /// its floor at x 0.</summary>
    private static NearbyElement Sloped(FakeFloor f, double slope) =>
        new("ramp-slab", "OST_StructuralFoundation", "Foundation Slab",
            Faces: [f.Face(new(-slope, 0, 1), [(-1.0, -1.0, -slope), (41.0, -1.0, 41 * slope), (41.0, 27.0, 41 * slope), (-1.0, 27.0, -slope)]),
                    f.Face(new(0, 0, -1), [(-1.0, -1.0, -2.0), (41.0, -1.0, -2.0), (41.0, 27.0, -2.0), (-1.0, 27.0, -2.0)])]);

    [Fact]
    public void A_slab_sloped_1_in_20_or_less_is_a_walking_surface_and_steeper_is_a_ramp()
    {
        // a kitchen's slab sloped 1:48 to its drains: walked, its slope sent (the route code lengthens every figure by it)
        var f = new FakeFloor();
        var read = InteriorReader.Read(Under(Sloped(f, 1.0 / 48)).Model());
        Assert.Equal(0.0, Unconfirmed(Room(read, "A")), 9);
        Assert.Equal(1.0 / 48, Room(read, "A")["floor_slope"]!.GetValue<double>(), 9);
        Assert.Null(Room(read, "A")["floor_elevation"]);                            // its one elevation isn't confirmed
        Assert.Contains("slopes 1:48 (a walking surface", FakeFloor.Note(read, "A", "floor_elevation"));
        // 1:20 exactly: still a walking surface
        Assert.Equal(1.0 / 20, Room(InteriorReader.Read(Under(Sloped(f, 1.0 / 20)).Model()), "A")["floor_slope"]!.GetValue<double>(), 9);
        // 1:12: a ramp (BCNYS 1012.1), not read as floor: the whole floor on no slab, no slope sent
        read = InteriorReader.Read(Under(Sloped(f, 1.0 / 12)).Model());
        Assert.Equal(190.0, Unconfirmed(Room(read, "A")), 6);
        Assert.Null(Room(read, "A")["floor_slope"]);
        Assert.Contains("steeper than 1:20: a ramp", FakeFloor.Note(read, "A", "floor_elevation"));
        // review round 1: two slabs each sloped 1:48, the second's top 6 in lower where they meet (a recessed wash-down
        // area): a step, never walked as one floor
        var lower = new NearbyElement("recess", "OST_Floors", "Recess",
            Faces: [f.Face(new(-1.0 / 48, 0, 1), [(10.0, -1.0, 10.0 / 48 - 0.5), (41.0, -1.0, 41.0 / 48 - 0.5), (41.0, 27.0, 41.0 / 48 - 0.5), (10.0, 27.0, 10.0 / 48 - 0.5)])]);
        var upper = new NearbyElement("main", "OST_Floors", "Main",
            Faces: [f.Face(new(-1.0 / 48, 0, 1), [(-1.0, -1.0, -1.0 / 48), (10.0, -1.0, 10.0 / 48), (10.0, 27.0, 10.0 / 48), (-1.0, 27.0, -1.0 / 48)])]);
        read = InteriorReader.Read(Under(upper, lower).Model());
        Assert.Equal(190.0, Unconfirmed(Room(read, "A")), 6);
        Assert.Null(Room(read, "A")["floor_slope"]);
        Assert.Contains("meet at different heights, a step of 6 in", FakeFloor.Note(read, "A", "floor_elevation"));
        // the same two at one height where they meet: one surface, walked
        var level2 = new NearbyElement("recess", "OST_Floors", "Recess",
            Faces: [f.Face(new(-1.0 / 48, 0, 1), [(10.0, -1.0, 10.0 / 48), (41.0, -1.0, 41.0 / 48), (41.0, 27.0, 41.0 / 48), (10.0, 27.0, 10.0 / 48)])]);
        read = InteriorReader.Read(Under(upper, level2).Model());
        Assert.Equal(0.0, Unconfirmed(Room(read, "A")), 9);
        Assert.Equal(1.0 / 48, Room(read, "A")["floor_slope"]!.GetValue<double>(), 9);
        // a sloped slab beside a level one: where they meet may be a step: never walked
        read = InteriorReader.Read(Under(Sloped(f, 1.0 / 48), new NearbyElement("s1", "OST_Floors", "Slab", Faces: f.Prism([(-1, -1), (5, -1), (5, 27), (-1, 27)], -1, 0))).Model());
        Assert.Equal(190.0, Unconfirmed(Room(read, "A")), 6);
        Assert.Contains("may be a step (BCNYS 1003.5)", FakeFloor.Note(read, "A", "floor_elevation"));
    }

    [Fact]
    public void Part_of_a_floor_on_no_slab_is_said_so_whatever_else_the_slab_check_found()
    {
        // review round 2: a slab with a 3 by 3 ft hole under office A (no stair through it), its top sloped 1:48, or level
        // 2 in under the floor: the card says part of the floor is on no slab, never only the slope or the height
        var f = new FakeFloor();
        SurfaceRecord Holed(Func<double, double> z, Xyz up)
        {
            List<(double X, double Y)> outer = [(-1, -1), (41, -1), (41, 27), (-1, 27)], hole = [(5, 2), (8, 2), (8, 5), (5, 5)];
            LoopCurve L((double X, double Y) q) => new(f.Fake.Place(q.X, q.Y, z(q.X)), true);
            return new SurfaceRecord(true, f.Fake.Place(up.X, up.Y, up.Z) - f.Fake.Place(0, 0, 0),
                [outer.Select(L).ToList(), Enumerable.Reverse(hole).Select(L).ToList()],
                [.. outer.Select(q => f.Fake.Place(q.X, q.Y, z(q.X))), .. hole.Select(q => f.Fake.Place(q.X, q.Y, z(q.X)))]);
        }
        foreach (var (z, up) in new (Func<double, double>, Xyz)[] { (x => x / 48, new Xyz(-1.0 / 48, 0, 1)), (_ => -2.0 / 12, new Xyz(0, 0, 1)) })
        {
            var read = InteriorReader.Read(Under(new NearbyElement("holed", "OST_Floors", "Slab", Faces: [Holed(z, up)])).Model());
            Assert.Equal(9.0, Unconfirmed(Room(read, "A")), 6);
            var why = Room(read, "A")["floor_unconfirmed_why"]!.GetValue<string>();
            Assert.Contains("no slab top was found under part of its floor (9 sq ft", why);
            Assert.DoesNotContain("elevation", why);
        }
    }

    [Fact]
    public void A_room_with_no_slab_under_it_says_so()
    {
        var read = InteriorReader.Read(Under().Model());
        Assert.Equal(190.0, Unconfirmed(Room(read, "A")), 6);
        Assert.Contains("no floor slab is drawn under it", FakeFloor.Note(read, "A", "floor_elevation"));
        Assert.Contains("no floor slab is drawn under it", Room(read, "A")["floor_unconfirmed_why"]!.GetValue<string>());
    }

    [Fact]
    public void A_slab_standing_above_a_rooms_floor_says_how_high_and_what_to_fix()
    {
        // over part of office A, 6 in up: a step or a platform
        var floor = new FakeFloor();
        var i = floor.RoomIndex("A");
        floor.Rooms[i] = floor.Rooms[i] with { Inside = [new NearbyElement("plat", "OST_Floors", "Platform")] };
        floor.AddOver("A", new NearbyElement("plat", "OST_Floors", "Platform", Faces: floor.Prism([(12, 1), (18, 1), (18, 6), (12, 6)], 0, 0.5)));
        var read = InteriorReader.Read(floor.Model());
        Assert.Null(Room(read, "A")["floor"]);
        Assert.Contains("a slab stands 6 in above this room's floor (Floors \"Platform\"): is it a step or a platform?", FakeFloor.Note(read, "A", "floor"));
        // over the whole room 4 in up: likely the room's own floor, its offset wrong
        floor = new FakeFloor();
        floor.Rooms[i] = floor.Rooms[i] with { Inside = [new NearbyElement("raised", "OST_Floors", "Wood Joist")] };
        floor.AddOver("A", new NearbyElement("raised", "OST_Floors", "Wood Joist", Faces: floor.Prism([(-1, -1), (21, -1), (21, 10), (-1, 10)], -1, 4.0 / 12)));
        Assert.Contains("covers the whole room 4 in above the floor its level and offset give: if it is this room's floor, set the Room's Base Offset",
                        FakeFloor.Note(InteriorReader.Read(floor.Model()), "A", "floor"));
    }

    [Fact]
    public void A_plan_symbol_refuses_its_room_and_a_floor_drain_is_walked_over()
    {
        // merge train 8, F1: a plan symbol's extents are a box square to the shared axes, which hides floor the symbol
        // doesn't stand on, floor the route code never samples: a U-shaped kitchen symbol (8 by 6 ft, its inside free)
        // read 5.3 ft short in the route code, and a 2 by 8 ft counter turned 45 degrees (its box 7.1 ft square) 2.3 ft
        // short. Each refuses its room, as on main (the coordinator, 2026-12-02), never stands in the way by its box
        void Refuses(Func<FakeFloor, NearbyElement> make)
        {
            var f = new FakeFloor();
            f.AddOver("A", make(f));
            var read = InteriorReader.Read(f.Model());
            Assert.Null(Room(read, "A")["obstructions"]);
            Assert.Contains("is drawn in plan alone", FakeFloor.Note(read, "A", "obstructions"));
        }
        Refuses(f => new NearbyElement("kitchen", "OST_Casework", "U Kitchen-2D", Faces: [],
                                       Box: new RevitBox(f.Fake.Place(11, 1, 0), f.Fake.Place(19, 7, 3))));
        Refuses(f => new NearbyElement("counter", "OST_Casework", "Counter-2D", Faces: [],
                                       Box: new RevitBox(new Xyz(-1, -4, 0), new Xyz(1, 4, 3), Transform3.TurnThenMove(Math.PI / 4, f.Fake.Place(14, 5, 0)))));
        // a toilet drawn in plan alone (1.5 by 2.5 ft), and a small symbol of another category (a fire extinguisher
        // cabinet, 6 by 6 in): refused the same way
        Refuses(f => new NearbyElement("wc", "OST_PlumbingFixtures", "Toilet-2D", Faces: [],
                                       Box: new RevitBox(f.Fake.Place(12, 1, 0), f.Fake.Place(13.5, 3.5, 0))));
        Refuses(f => new NearbyElement("ext", "OST_SpecialityEquipment", "Extinguisher-2D", Faces: [],
                                       Box: new RevitBox(f.Fake.Place(12, 1, 0), f.Fake.Place(12.5, 1.5, 0))));
        // F5: a range drawn in plan alone (food service equipment, never in Revit's solid test): refused, never skipped as
        // nothing drawn
        Refuses(f => new NearbyElement("range", "OST_FoodServiceEquipment", "Range-2D", Faces: [],
                                       Box: new RevitBox(f.Fake.Place(12, 1, 0), f.Fake.Place(14.5, 3.5, 3))));
        // a floor drain drawn in plan alone, 6 by 6 in (Europa's toilets): flush with the floor, walked over: the room is
        // read with its desk alone
        var floor = new FakeFloor();
        floor.AddOver("A", new NearbyElement("fd", "OST_PlumbingFixtures", "Floor Drain-2D", Faces: [],
                                             Box: new RevitBox(floor.Fake.Place(12, 1, 0), floor.Fake.Place(12.5, 1.5, 0))));
        Assert.Single(Room(InteriorReader.Read(floor.Model()), "A")["obstructions"]!.AsArray());
        // 12 in one way and 6 in the other: no longer a drain, refused
        Refuses(f => new NearbyElement("sink", "OST_PlumbingFixtures", "Sink-2D", Faces: [],
                                       Box: new RevitBox(f.Fake.Place(12, 1, 0), f.Fake.Place(13, 1.5, 0))));
        // with no extents at all: where it stands isn't read
        floor = new FakeFloor();
        floor.AddOver("A", new NearbyElement("nobox", "OST_Furniture", "Chair-2D", Faces: []));
        Assert.Contains("no extents", FakeFloor.Note(InteriorReader.Read(floor.Model()), "A", "obstructions"));
    }
}
