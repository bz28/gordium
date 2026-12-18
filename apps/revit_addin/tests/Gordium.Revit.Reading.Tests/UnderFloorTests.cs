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
        // the coordinator, 2026-12-02 (live, Europa): sloped planes of one slab meeting 0.066 in apart (drawing noise,
        // its kitchen) are one surface, walked; 0.414 in apart (its employee room) is a step, left out, with its card.
        // Up to 1/8 in between sloped planes (a vertical change up to 1/4 in needs no treatment, ICC A117.1 303.2)
        foreach (var (apart, walked) in new[] { (0.066, true), (0.414, false) })
        {
            var off = apart / 12;
            var near = new NearbyElement("recess", "OST_Floors", "Recess",
                Faces: [f.Face(new(-1.0 / 48, 0, 1), [(10.0, -1.0, 10.0 / 48 - off), (41.0, -1.0, 41.0 / 48 - off), (41.0, 27.0, 41.0 / 48 - off), (10.0, 27.0, 10.0 / 48 - off)])]);
            read = InteriorReader.Read(Under(upper, near).Model());
            if (walked)
            {
                Assert.Equal(0.0, Unconfirmed(Room(read, "A")), 9);
                Assert.Equal(1.0 / 48, Room(read, "A")["floor_slope"]!.GetValue<double>(), 9);
            }
            else
            {
                Assert.Equal(190.0, Unconfirmed(Room(read, "A")), 6);
                Assert.Contains("a step of 0.414 in", Room(read, "A")["floor_unconfirmed_why"]!.GetValue<string>());
            }
        }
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
    public void A_plan_symbol_is_sent_with_its_plan_drawing_and_a_floor_drain_is_walked_over()
    {
        // a toilet drawn in plan alone (no 3D geometry): its plan lines and fills are sent (the plan-symbol PR: the route
        // code works its exact outline out, never its box, which hid floor round a U kitchen or a turned counter)
        var floor = new FakeFloor();
        floor.AddOver("A", new NearbyElement("wc", "OST_PlumbingFixtures", "Toilet-2D", Faces: [],
                                             Box: new RevitBox(floor.Fake.Place(12, 1, 0), floor.Fake.Place(13.5, 3.5, 0))));
        List<(double X, double Y)> tank = [(12, 1), (13.5, 1), (13.5, 3.5), (12, 3.5)];
        floor.PlanSymbols = new()
        {
            ["wc"] = new PlanSymbol(tank.Select((p, k) => new PlanLine([floor.Fake.Place(p.X, p.Y, 0), floor.Fake.Place(tank[(k + 1) % 4].X, tank[(k + 1) % 4].Y, 0)],
                                                                       "Plumbing Fixtures", true)).ToList(), []),
        };
        var read = InteriorReader.Read(floor.Model());
        var wc = Assert.Single(Room(read, "A")["obstructions"]!.AsArray(), o => o!["plan_lines"] is not null)!;
        Assert.Equal("fixture", wc["kind"]!.GetValue<string>());
        Assert.Equal(4, wc["plan_lines"]!.AsArray().Count);
        Assert.Equal([13.5, 1.0], wc["plan_lines"]![0]!["points"]![1]!.AsArray().Select(x => x!.GetValue<double>()));
        Assert.True(wc["plan_lines"]![0]!["solid"]!.GetValue<bool>());
        Assert.Null(wc["outline"]);                                               // never its box
        // the route code reads it and the story is measured
        Assert.Equal([], RouteTests.Routes(read)["stories"]!.AsObject().SelectMany(x => x.Value!.AsArray()).Select(x => x!.GetValue<string>()));
        // its drawing not read, or read with nothing drawn: where it stands isn't read
        floor.PlanSymbols = new() { ["wc"] = new PlanSymbol([], [], "Revit gave no plan geometry for it") };
        Assert.Contains("Revit gave no plan geometry for it", FakeFloor.Note(InteriorReader.Read(floor.Model()), "A", "obstructions"));
        floor.PlanSymbols = new() { ["wc"] = new PlanSymbol([], []) };
        Assert.Contains("no plan lines", FakeFloor.Note(InteriorReader.Read(floor.Model()), "A", "obstructions"));
        floor.PlanSymbols = null;
        Assert.Contains("its plan lines weren't read", FakeFloor.Note(InteriorReader.Read(floor.Model()), "A", "obstructions"));
        // a floor drain drawn in plan alone, 6 by 6 in (Europa's toilets): flush with the floor, walked over: the room is
        // read with its desk alone
        floor = new FakeFloor();
        floor.AddOver("A", new NearbyElement("fd", "OST_PlumbingFixtures", "Floor Drain-2D", Faces: [],
                                             Box: new RevitBox(floor.Fake.Place(12, 1, 0), floor.Fake.Place(12.5, 1.5, 0))));
        Assert.Single(Room(InteriorReader.Read(floor.Model()), "A")["obstructions"]!.AsArray());
        // RT-32: in a corridor the same small 2D plumbing fixture (11 by 11 in: a wall-hung eyewash can't be told from
        // a drain, a plan symbol has no height) is never walked over: sent with its drawing, it narrows the corridor
        // (BCNYS 1020.2, 1003.3.3)
        floor = new FakeFloor();
        double e0 = 20, e1 = 20 + 11.0 / 12, n0 = 10, n1 = 10 + 11.0 / 12;
        floor.AddOver("C", new NearbyElement("eye", "OST_PlumbingFixtures", "Eyewash-2D", Faces: [],
                                             Box: new RevitBox(floor.Fake.Place(e0, n0, 0), floor.Fake.Place(e1, n1, 0))));
        List<(double X, double Y)> eye = [(e0, n0), (e1, n0), (e1, n1), (e0, n1)];
        floor.PlanSymbols = new()
        {
            ["eye"] = new PlanSymbol(eye.Select((p, k) => new PlanLine([floor.Fake.Place(p.X, p.Y, 0), floor.Fake.Place(eye[(k + 1) % 4].X, eye[(k + 1) % 4].Y, 0)],
                                                                       "Plumbing Fixtures", true)).ToList(), []),
        };
        var eyewash = Assert.Single(Room(InteriorReader.Read(floor.Model()), "C")["obstructions"]!.AsArray(), o => o!["plan_lines"] is not null)!;
        Assert.Contains("Eyewash-2D", eyewash["name"]!.GetValue<string>());
        Assert.Equal(4, eyewash["plan_lines"]!.AsArray().Count);
        // a corridor with no use read (it may be one): the same
        floor.SetMark("C", Marks.Use, null);
        Assert.Single(Room(InteriorReader.Read(floor.Model()), "C")["obstructions"]!.AsArray(), o => o!["plan_lines"] is not null);
        // a small symbol of any other category (an extinguisher cabinet, 6 by 6 in) narrows a corridor: never walked
        // over (here its drawing isn't read: refused)
        floor = new FakeFloor();
        floor.AddOver("A", new NearbyElement("ext", "OST_SpecialityEquipment", "Extinguisher-2D", Faces: [],
                                             Box: new RevitBox(floor.Fake.Place(12, 1, 0), floor.Fake.Place(12.5, 1.5, 0))));
        Assert.Null(Room(InteriorReader.Read(floor.Model()), "A")["obstructions"]);
        // merge train 8, F5: a range drawn in plan alone (food service equipment, never in Revit's solid test) is never
        // skipped as nothing drawn: its drawing is read like any other (here not read: refused)
        floor = new FakeFloor();
        floor.AddOver("A", new NearbyElement("range", "OST_FoodServiceEquipment", "Range-2D", Faces: [],
                                             Box: new RevitBox(floor.Fake.Place(12, 1, 0), floor.Fake.Place(14.5, 3.5, 3))));
        Assert.Contains("its plan lines weren't read", FakeFloor.Note(InteriorReader.Read(floor.Model()), "A", "obstructions"));
        // with no extents at all: where it stands isn't read
        floor = new FakeFloor();
        floor.AddOver("A", new NearbyElement("nobox", "OST_Furniture", "Chair-2D", Faces: []));
        Assert.Contains("no extents", FakeFloor.Note(InteriorReader.Read(floor.Model()), "A", "obstructions"));
    }
}
