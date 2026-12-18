using System.Text.Json.Nodes;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>A room holding a stair (the twelve-unit apartment building's finding 1, test_data/test_sites/new_york/
/// ithaca_city/twelve_unit_apartment/README.md: every stair enclosure holds its stair, so no story's escape routes were
/// measured). The room is read: its floor sent, the stair and the railings on it sent as fixed obstructions (the route
/// code only loses floor: more cautious), its ceilings left out (a flight's underside is no room's ceiling); an opening
/// in its floor a stair passes through (a stairwell) is confirmed as such and sent as an obstruction too. Anything else
/// standing in it, a stair in a sleeping room, or a stairwell the slab can't confirm, leaves it as before: never
/// guessed. The fake story's stair room S (RouteDrawing.cs) holds the stair, and the real route code reads it.</summary>
public sealed class StairRoomTests
{
    private static JsonObject Room(InteriorReadResult r, string id) => FakeFloor.Part(r, "rooms", id)!;

    private static List<List<P2>> Outlines(JsonObject room) =>
        room["obstructions"]!.AsArray().Select(o => o!["outline"]!.AsArray()
            .Select(p => new P2(p![0]!.GetValue<double>(), p[1]!.GetValue<double>())).ToList()).ToList();

    // the stair in S (x 0 to 10, y 16.5 to 26): one straight run up from the floor (x 3 to 7, y 18 to 24, to 9 ft)
    private static readonly List<(double X, double Y)> StairPlan = [(3, 18), (7, 18), (7, 24), (3, 24)];

    private static (RevitModel Model, FakeFloor Floor) WithStair(Action<FakeFloor>? change = null, bool railing = true,
                                                                 string category = "OST_Stairs", double runFrom = 0, double runTo = 9)
    {
        var floor = new FakeFloor();
        var i = floor.RoomIndex("S");
        List<NearbyElement> inside = [new("stair-1", category, "Stair")];
        if (railing)
            inside.Add(new("rail-1", "OST_StairsRailing", "Handrail"));
        floor.Rooms[i] = floor.Rooms[i] with { Inside = inside };
        floor.AddOver("S", new NearbyElement("stair-1", category, "Stair", Faces: floor.Prism(StairPlan, runFrom, runTo)));
        floor.AddOver("S", new NearbyElement("run-1", "OST_StairsRuns", "Run", Faces: floor.Prism(StairPlan, runFrom, runTo)));
        if (railing)
            floor.AddOver("S", new NearbyElement("rail-1", "OST_StairsRailing", "Handrail", Faces: floor.Prism([(3, 18), (3.2, 18), (3.2, 24), (3, 24)], 0, 9)));
        change?.Invoke(floor);
        var model = floor.Model();
        var stair = new StairRecord
        {
            UniqueId = "stair-1", Name = "Stair", IsByComponent = true, Railings = railing ? ["rail-1"] : [],
            Runs = [new RunRecord { UniqueId = "run-1", Style = "Straight", Faces = floor.Prism(StairPlan, runFrom, runTo) }],
        };
        var rail = new RailingRecord
        {
            UniqueId = "rail-1", Name = "Handrail", Host = "stair-1",
            Parts = [new RailingPart("rail-1", RailingPartKind.Railing, [floor.Prism([(3, 18), (3.2, 18), (3.2, 24), (3, 24)], 0, 9)])],
        };
        return (model with { Interior = model.Interior! with { Stairs = [stair], Railings = railing ? [rail] : [] } }, floor);
    }

    [Fact]
    public void A_room_holding_a_stair_is_read_with_the_stair_as_an_obstruction()
    {
        var (model, _) = WithStair();
        var read = InteriorReader.Read(model);
        var s = Room(read, "S");
        Assert.NotNull(s["floor"]);
        Assert.Equal(0.0, s["floor_elevation"]!.GetValue<double>(), 9);
        // the stair's footprint, a fixed fixture, and the railing's
        Assert.Contains(Outlines(s), o => Math.Abs(PlanGeometry.Area(o) - 24) < 1e-9);
        Assert.All(s["obstructions"]!.AsArray(), o => Assert.Equal("fixture", o!["kind"]!.GetValue<string>()));
        Assert.All(s["obstructions"]!.AsArray(), o => Assert.True(o!["fixed"]!.GetValue<bool>()));
        // a flight's underside is no room's ceiling
        Assert.Null(s["ceilings"]);
        Assert.Contains("a stair stands in it", FakeFloor.Note(read, "S", "ceilings"));
        // and the route code measures the story: no reason not to
        Assert.Empty(RouteTests.Routes(read)["stories"]!.AsObject().SelectMany(x => x.Value!.AsArray()));
        // the stair's door is still its exit's: routes reach it
        Assert.NotNull(FakeFloor.Part(read, "doors", "dS")!["exit_id"]);
    }

    [Fact]
    public void A_curved_rails_hull_is_checked_against_the_stair_and_its_railings_together()
    {
        // the curved-face PR's review round 2: a railing's curved face (a rail sloping round half a circle 3 ft across)
        // is read by its hull; floor its hull covers that neither the stair nor its railings stand on refuses, and floor
        // the stair stands on (its run, another element) doesn't
        SurfaceRecord Rail(FakeFloor f, double cx, double cy)
        {
            List<(double X, double Y)> Arc(double r) => Enumerable.Range(0, 25).Select(i => (cx + r * Math.Cos(-Math.PI / 2 + Math.PI * i / 24), cy + r * Math.Sin(-Math.PI / 2 + Math.PI * i / 24))).ToList();
            var (upper, lower) = (Arc(1.5), Arc(1.45));
            var tris = Enumerable.Range(0, 24).SelectMany(i => new[]
            {
                new[] { f.Fake.Place(upper[i].X, upper[i].Y, 3), f.Fake.Place(lower[i].X, lower[i].Y, 2.95), f.Fake.Place(lower[i + 1].X, lower[i + 1].Y, 2.95) },
                new[] { f.Fake.Place(upper[i].X, upper[i].Y, 3), f.Fake.Place(lower[i + 1].X, lower[i + 1].Y, 2.95), f.Fake.Place(upper[i + 1].X, upper[i + 1].Y, 3) },
            }).ToList();
            return new SurfaceRecord(false, new Xyz(0, 0, 0), [], tris.SelectMany(t => t).ToList(), tris);
        }
        void Curved(FakeFloor f, double cx, double cy)
        {
            var rail = Rail(f, cx, cy);
            f.AddOver("S", new NearbyElement("rail-1", "OST_StairsRailing", "Handrail", Faces: [rail]) { Banded = [rail] });
        }
        // beside the stair (x 8 to 9.5, off its run at x 3 to 7): floor covered: refused
        var (model, _) = WithStair(f => Curved(f, 8, 21));
        Assert.Contains("covers floor it doesn't stand on", FakeFloor.Note(InteriorReader.Read(model), "S", "obstructions"));
        // over the run (x 5 to 6.5): the floor its hull covers is the run's: read
        (model, _) = WithStair(f => Curved(f, 5, 21));
        Assert.Null(FakeFloor.Note(InteriorReader.Read(model), "S", "obstructions"));
    }

    [Fact]
    public void A_stair_piece_lying_within_another_isnt_sent_and_the_same_floor_is_taken_out()
    {
        // a baluster standing on the run (its footprint wholly inside the run's): not sent on its own; the run's
        // footprint is, once (the stair element and its run give the same outline); a rail post standing off the run is
        var (model, floor) = WithStair(f =>
        {
            f.AddOver("S", new NearbyElement("rail-1", "OST_StairsRailing", "Handrail", Faces: f.Prism([(5, 20), (5.1, 20), (5.1, 20.1), (5, 20.1)], 0, 3)));
            f.AddOver("S", new NearbyElement("rail-1", "OST_StairsRailing", "Handrail", Faces: f.Prism([(2, 24), (3.5, 24), (3.5, 24.5), (2, 24.5)], 0, 3)));
        });
        var outlines = Outlines(Room(InteriorReader.Read(model), "S"));
        Assert.Single(outlines, o => Math.Abs(PlanGeometry.Area(o) - 24) < 1e-9);
        Assert.DoesNotContain(outlines, o => Math.Abs(PlanGeometry.Area(o) - 0.01) < 1e-9);
        Assert.Contains(outlines, o => Math.Abs(PlanGeometry.Area(o) - 0.75) < 1e-9);      // the post, half off the run
        // two pieces covering the same floor drawn with different corners (one with a point midway along an edge):
        // one of them is always sent, never neither
        (model, floor) = WithStair(railing: false, change: f =>
        {
            var i = f.RoomIndex("S");
            f.Rooms[i] = f.Rooms[i] with { Over = f.Rooms[i].Over!.Where(e => e.UniqueId != "run-1").ToList() };
            f.AddOver("S", new NearbyElement("run-1", "OST_StairsRuns", "Run", Faces: f.Prism([(3, 18), (5, 18), (7, 18), (7, 24), (3, 24)], 0, 9)));
        });
        Assert.Single(Outlines(Room(InteriorReader.Read(model), "S")), o => Math.Abs(PlanGeometry.Area(o) - 24) < 1e-9);
    }

    [Fact]
    public void Only_a_revit_stair_and_its_own_railings_are_read_so()
    {
        // the same shape as a generic model (a stair drawn as something else), its run a stair part Gordium doesn't read as
        // a stair's: the generic model is walked round as a thing standing on the floor (CategoryRoles: it stands on floors), but
        // its run refuses the room's obstructions, so the room is never walked (it needs review)
        var (model, _) = WithStair(railing: false, category: "OST_GenericModel");
        model = model with { Interior = model.Interior! with { Stairs = [] } };
        var read = InteriorReader.Read(model);
        Assert.Null(Room(read, "S")["obstructions"]);
        Assert.Contains("StairsRuns", FakeFloor.Note(read, "S", "obstructions"));

        // a railing on no stair (a free-standing guard) standing in the room: left out
        (model, _) = WithStair();
        model = model with
        {
            Interior = model.Interior! with
            {
                Railings = [new RailingRecord { UniqueId = "rail-1", Name = "Guard", Host = null }],
                Stairs = [model.Interior.Stairs![0] with { Railings = [] }],
            },
        };
        // walked round as a barrier (CategoryRoles: it stands on floors): the room's floor read, the railing's footprint in the way
        var guarded = Room(InteriorReader.Read(model), "S");
        Assert.NotNull(guarded["floor"]);
        Assert.Contains(Outlines(guarded), o => Math.Abs(PlanGeometry.Area(o) - 0.2 * 6) < 1e-9);

        // the stairs couldn't be read at all: nothing says what stands there is a stair
        (model, _) = WithStair();
        model = model with { Interior = model.Interior! with { Stairs = null } };
        Assert.Null(Room(InteriorReader.Read(model), "S")["floor"]);

        // a stair demolished in the phase checked is no stair of the design
        (model, _) = WithStair();
        model = model with { Interior = model.Interior! with { Stairs = [model.Interior.Stairs![0] with { PhaseDemolished = FakeFloor.Phase }] } };
        Assert.Null(Room(InteriorReader.Read(model), "S")["floor"]);
    }

    [Fact]
    public void A_stair_found_standing_by_its_run_alone_is_read_whole()
    {
        // review round 3: Revit's solid test lists the stair's run, not the stair element: the stair stands there all the
        // same, and its element's footprint (the same as its run's) is its own, never something unknown in the band
        var (model, _) = WithStair(railing: false, change: f =>
        {
            var i = f.RoomIndex("S");
            f.Rooms[i] = f.Rooms[i] with { Inside = [new NearbyElement("run-1", "OST_StairsRuns", "Run")] };
        });
        var read = InteriorReader.Read(model);
        Assert.NotNull(Room(read, "S")["floor"]);
        Assert.Contains(Outlines(Room(read, "S")), o => Math.Abs(PlanGeometry.Area(o) - 24) < 1e-9);
    }

    [Fact]
    public void A_stair_over_a_room_it_doesnt_stand_in_is_no_footprint_of_its_own()
    {
        // review round 2: a hall under a flight (the flight 5 ft up, above the 4 ft Revit's solid test looks to): the
        // stair isn't standing in the hall, so what of it is in the band stays a thing the reader doesn't read there,
        // and the hall's obstructions aren't sent (its story unmeasured), as before this reading of stair rooms
        var (model, floor) = WithStair(f =>
        {
            f.AddOver("A", new NearbyElement("run-1", "OST_StairsRuns", "Run", Faces: f.Prism([(12, 3), (16, 3), (16, 6), (12, 6)], 5, 9)));
        });
        var read = InteriorReader.Read(model);
        Assert.NotNull(Room(read, "A")["floor"]);
        Assert.Null(Room(read, "A")["obstructions"]);
        Assert.Contains("Run", FakeFloor.Note(read, "A", "obstructions"));
    }

    [Fact]
    public void A_sleeping_room_holding_a_stair_is_left_out_as_before()
    {
        // its floor area would count the stair
        var (model, floor) = WithStair(f => f.SetMark("S", Marks.SleepingRoom, new(true, 1)));
        Assert.Null(Room(InteriorReader.Read(model), "S")["floor"]);
    }

    [Fact]
    public void The_stair_standing_in_it_must_be_read_with_its_geometry()
    {
        // Revit's solid test found the stair, but nothing of it was read over the room: its obstructions aren't sent
        var (model, floor) = WithStair(f =>
        {
            var i = f.RoomIndex("S");
            f.Rooms[i] = f.Rooms[i] with { Over = f.Rooms[i].Over!.Where(e => e.UniqueId is not ("stair-1" or "run-1")).ToList() };
        });
        var read = InteriorReader.Read(model);
        Assert.Null(Room(read, "S")["obstructions"]);
        Assert.Contains("Stair", FakeFloor.Note(read, "S", "obstructions"));
    }

    // ---- a stairwell: the opening in the floor a stair comes up through ----------------------------------------

    /// <summary>The slab under the stair room with an opening (x 3 to 7, y 18 to 24), its top at the floor.</summary>
    private static NearbyElement SlabWithOpening(FakeFloor f, List<(double X, double Y)>? opening = null, List<(double X, double Y)>? island = null)
    {
        var hole = opening ?? StairPlan;
        List<(double X, double Y)> outer = [(-1, -1), (41, -1), (41, 27), (-1, 27)];
        LoopCurve L(double x, double y, double z) => new(f.Fake.Place(x, y, z), true);
        SurfaceRecord Flat(double z, int up)
        {
            var loops = new List<List<LoopCurve>> { outer.Select(p => L(p.X, p.Y, z)).ToList(), Enumerable.Reverse(hole).Select(p => L(p.X, p.Y, z)).ToList() };
            if (island is not null)
                loops.Add(island.Select(p => L(p.X, p.Y, z)).ToList());
            return new(true, f.Fake.Place(0, 0, up) - f.Fake.Place(0, 0, 0), loops,
                [.. outer.Select(p => f.Fake.Place(p.X, p.Y, z)), .. hole.Select(p => f.Fake.Place(p.X, p.Y, z)), .. (island ?? []).Select(p => f.Fake.Place(p.X, p.Y, z))]);
        }
        return new NearbyElement("slab", "OST_Floors", "Floor", Faces: [Flat(0, 1), Flat(-1, -1)]);
    }

    [Fact]
    public void An_opening_a_stair_comes_up_through_is_a_void_the_route_never_crosses()
    {
        // the stair rises from 10 ft below to this floor (the story above its foot): nothing of it is in the band, only
        // the railing on it at the head; the slab's opening is where the stair passes
        var (model, _) = WithStair(f =>
        {
            var i = f.RoomIndex("S");
            f.Rooms[i] = f.Rooms[i] with
            {
                Under = [SlabWithOpening(f)],
                Inside = [new NearbyElement("rail-1", "OST_StairsRailing", "Handrail")],
                Over = f.Rooms[i].Over!.Where(e => e.UniqueId is not ("stair-1" or "run-1")).ToList(),
            };
        }, runFrom: -10, runTo: -0.5);
        var read = InteriorReader.Read(model);
        var s = Room(read, "S");
        Assert.Equal(0.0, s["floor_elevation"]!.GetValue<double>(), 9);       // confirmed where the slab is
        Assert.Contains(Outlines(s), o => Math.Abs(PlanGeometry.Area(o) - 24) < 1e-9 && o.All(p => p.X >= 3 - 1e-9 && p.X <= 7 + 1e-9));
        Assert.Null(s["ceilings"]);

        // the loops sweep's review: an island of slab in the opening (x 4 to 5, y 19 to 20) is floor, its own region,
        // never an opening the stair passes: no void of its own
        (model, _) = WithStair(f =>
        {
            var i = f.RoomIndex("S");
            f.Rooms[i] = f.Rooms[i] with
            {
                Under = [SlabWithOpening(f, island: [(4, 19), (5, 19), (5, 20), (4, 20)])],
                Inside = [new NearbyElement("rail-1", "OST_StairsRailing", "Handrail")],
                Over = f.Rooms[i].Over!.Where(e => e.UniqueId is not ("stair-1" or "run-1")).ToList(),
            };
        }, runFrom: -10, runTo: -0.5);
        Assert.DoesNotContain(Outlines(Room(InteriorReader.Read(model), "S")), o => Math.Abs(PlanGeometry.Area(o) - 1) < 1e-9);

        // the same opening with no stair through it (a shaft, an atrium): the floor isn't confirmed, and with a stair's
        // railing standing in the room its obstructions aren't sent either: an opening is never walked across
        (model, _) = WithStair(f =>
        {
            var i = f.RoomIndex("S");
            f.Rooms[i] = f.Rooms[i] with
            {
                Under = [SlabWithOpening(f, [(1, 18), (2, 18), (2, 24), (1, 24)])],
                Inside = [new NearbyElement("rail-1", "OST_StairsRailing", "Handrail")],
            };
        }, runFrom: -10, runTo: -0.5);
        read = InteriorReader.Read(model);
        Assert.Null(Room(read, "S")["floor_elevation"]);
        Assert.Contains("no slab top was found under part of its floor", FakeFloor.Note(read, "S", "floor_elevation"));   // #418's words
        Assert.Null(Room(read, "S")["obstructions"]);
        Assert.Contains("a stair stands in it and its floor isn't confirmed", FakeFloor.Note(read, "S", "obstructions"));

        // nothing of the stair rising above this floor (no railing on it, its handrails on the walls), nothing standing
        // in the room (review round 2): the stairwell is still a void, and the ceilings still left out
        (model, _) = WithStair(f =>
        {
            var i = f.RoomIndex("S");
            f.Rooms[i] = f.Rooms[i] with
            {
                Under = [SlabWithOpening(f)], Inside = [],
                Over = f.Rooms[i].Over!.Where(e => e.UniqueId is not ("stair-1" or "run-1" or "rail-1")).ToList(),
            };
        }, railing: false, runFrom: -10, runTo: -0.5);
        read = InteriorReader.Read(model);
        Assert.Equal(0.0, Room(read, "S")["floor_elevation"]!.GetValue<double>(), 9);
        Assert.Contains(Outlines(Room(read, "S")), o => Math.Abs(PlanGeometry.Area(o) - 24) < 1e-9);
        Assert.Null(Room(read, "S")["ceilings"]);
        Assert.Contains("a stair passes through an opening in its floor", FakeFloor.Note(read, "S", "ceilings"));

        // the stairwell and a second opening no stair comes up through (review round 1): the floor isn't confirmed,
        // never confirmed with the second opening left as floor to walk across
        (model, _) = WithStair(f =>
        {
            var i = f.RoomIndex("S");
            var slab = SlabWithOpening(f);
            var second = SlabWithOpening(f, [(8, 18), (9, 18), (9, 24), (8, 24)]);
            // one slab top with both openings: its outline, the stairwell and the second opening
            var top = slab.Faces![0];
            var both = top with { Loops = [.. top.Loops, second.Faces![0].Loops[1]] };
            f.Rooms[i] = f.Rooms[i] with
            {
                Under = [slab with { Faces = [both, slab.Faces[1]] }],
                Inside = [new NearbyElement("rail-1", "OST_StairsRailing", "Handrail")],
                Over = f.Rooms[i].Over!.Where(e => e.UniqueId is not ("stair-1" or "run-1")).ToList(),
            };
        }, runFrom: -10, runTo: -0.5);
        read = InteriorReader.Read(model);
        Assert.Null(Room(read, "S")["floor_elevation"]);
        Assert.Null(Room(read, "S")["obstructions"]);

        // a stair whose runs end more than a foot under this floor doesn't come up through it: not a stairwell
        (model, _) = WithStair(f =>
        {
            var i = f.RoomIndex("S");
            f.Rooms[i] = f.Rooms[i] with { Under = [SlabWithOpening(f)], Inside = [new NearbyElement("rail-1", "OST_StairsRailing", "Handrail")] };
        }, runFrom: -10, runTo: -2);
        Assert.Null(Room(InteriorReader.Read(model), "S")["floor_elevation"]);
    }

    [Fact]
    public void A_stairs_own_railing_is_never_joined_with_what_stands_beside_it()
    {
        // #505 review round 2's joined test took a Revit stair's own railings as open-ended pieces, though the route reader
        // walks round them with the stair (StandingStair, never the platform test). A 3 ft handrail along the flight and
        // a bench 22.8 in deep beside it, 1.2 in apart: joined, 26 in by 6 ft, a surface, and the room's floor was left
        // out; the bench alone is under 24 in one way, walked round. Fails if a stair's railings are joined again
        var (model, _) = WithStair(f =>
        {
            var i = f.RoomIndex("S");
            f.Rooms[i] = f.Rooms[i] with
            {
                Over = f.Rooms[i].Over!.Where(x => x.UniqueId != "rail-1").ToList(),
                Inside = [.. f.Rooms[i].Inside!, new NearbyElement("bench", "OST_GenericModel", "Bench")],
            };
            f.AddOver("S", new NearbyElement("rail-1", "OST_StairsRailing", "Handrail", Faces: f.Prism([(3, 18), (3.2, 18), (3.2, 24), (3, 24)], 0, 3)));
            f.AddOver("S", new NearbyElement("bench", "OST_GenericModel", "Bench", Faces: f.Prism([(1, 18), (2.9, 18), (2.9, 24), (1, 24)], 0, 1.5)));
        });
        var read = InteriorReader.Read(model);
        Assert.NotNull(Room(read, "S")["floor"]);
        Assert.Null(FakeFloor.Note(read, "S", "floor"));
    }
}
