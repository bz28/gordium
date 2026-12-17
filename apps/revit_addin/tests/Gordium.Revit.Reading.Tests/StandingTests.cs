using System.Text.Json.Nodes;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>What stands on a room's floor besides casework, furniture and equipment (Europa, 2026-12-02: shelving drawn
/// as generic models in three cold rooms left their floors out, and the site's one Topography surface, a mesh Revit
/// can't cut, left every first-floor room's obstructions out). Shelving, a column, a railing standing alone are walked
/// round; whatever a person may stand on or under (a slab, a platform, something hung off the floor, ground above the
/// floor) is never walked round, so its room isn't read. Each test pins a decision that keeps a false pass out.</summary>
public sealed class StandingTests
{
    private static JsonObject Room(InteriorReadResult r, string id) => FakeFloor.Part(r, "rooms", id)!;

    /// <summary>Puts an element standing in office A (found by Revit's solid test) with its geometry over the room.</summary>
    private static FakeFloor With(NearbyElement e, FakeFloor? floor = null)
    {
        floor ??= new FakeFloor();
        var i = floor.RoomIndex("A");
        floor.Rooms[i] = floor.Rooms[i] with { Inside = [.. floor.Rooms[i].Inside!, new NearbyElement(e.UniqueId, e.BuiltInCategory, e.Name)] };
        floor.AddOver("A", e);
        return floor;
    }

    /// <summary>A shelving unit 4 by 2 ft at x 12 to 16, y 1 to 3: four posts from the floor to 6.5 ft and shelves at 3 in,
    /// 2 ft, 4 ft and 6 ft (each an inch thick), as Revit's cut to the band gives it.</summary>
    private static NearbyElement Shelving(FakeFloor floor, string id = "shelf-1")
    {
        List<SurfaceRecord> banded = [];
        foreach (var z in new[] { 0.25, 2.0, 4.0, 6.0 })
            banded.AddRange(floor.Prism([(12, 1), (16, 1), (16, 3), (12, 3)], z, z + 1.0 / 12));
        foreach (var (x, y) in new[] { (12.0, 1.0), (15.9, 1.0), (15.9, 2.9), (12.0, 2.9) })
            banded.AddRange(floor.Prism([(x, y), (x + 0.1, y), (x + 0.1, y + 0.1), (x, y + 0.1)], InteriorReader.Sixteenth, 6.5));
        return new NearbyElement(id, "OST_GenericModel", "Global Industrial-Shelving", Faces: banded) { Banded = banded };
    }

    [Fact]
    public void Shelving_standing_in_a_room_is_walked_round_and_the_rooms_floor_is_read()
    {
        var floor = With(Shelving(new FakeFloor()));
        var read = InteriorReader.Read(floor.Model());
        Assert.NotNull(Room(read, "A")["floor"]);
        var obstructions = Room(read, "A")["obstructions"]!.AsArray();
        // the shelving's footprint (its shelves' 4 by 2 ft) stands in the way, a fixed fixture
        Assert.Contains(obstructions, o => o!["kind"]!.GetValue<string>() == "fixture" && o["fixed"]!.GetValue<bool>()
                                           && Math.Abs(PlanGeometry.Area(o["outline"]!.AsArray().Select(p => new P2(p![0]!.GetValue<double>(), p[1]!.GetValue<double>())).ToList()) - 8) < 1e-9);
        // its shelves' undersides (3 in to 6 ft up) are never read as the room's ceiling (a false fail), nor left out of
        // it while it stands there (a low part of it over the floor): the ceilings aren't sent, and why is said
        Assert.Null(Room(read, "A")["ceilings"]);
        Assert.Contains("something stands on its floor", FakeFloor.Note(read, "A", "ceilings"));
        // and the route code reads the story: no stop, and a route from beside the shelving is drawn
        var routes = RouteTests.Routes(read, new() { ["by the shelving"] = (14, 6) });
        Assert.Equal([], routes["stops"]!.AsArray().Concat(routes["stories"]!.AsObject().SelectMany(s => s.Value!.AsArray())).Select(x => x!.GetValue<string>()));
        Assert.Null(routes["routes"]!["by the shelving"]!["stop"]);

        // a column that doesn't bound the room, standing in it: walked round too
        floor = new FakeFloor();
        With(new NearbyElement("col-x", "OST_Columns", "Column", Faces: floor.Prism([(12, 5), (13, 5), (13, 6), (12, 6)], 0, 10)), floor);
        read = InteriorReader.Read(floor.Model());
        Assert.NotNull(Room(read, "A")["floor"]);
        Assert.Contains(Room(read, "A")["obstructions"]!.AsArray(), o => o!["outline"]!.AsArray().Any(p => p![0]!.GetValue<double>() == 13 && p[1]!.GetValue<double>() == 6));
    }

    [Fact]
    public void A_sleeping_room_or_one_holding_something_people_stand_on_keeps_its_floor_out()
    {
        // a sleeping room (GOD-14 C): shelving 24 in deep, its top 6 ft up, may be a loft bed's deck (a top a person may
        // lie on, 24 in or more across both ways), so it isn't walked round in a bedroom (FloorRoleTests: a 22 in deep
        // wardrobe is)
        var floor = With(Shelving(new FakeFloor()));
        floor.SetMark("A", Marks.SleepingRoom, new(true, 1));
        var read = InteriorReader.Read(floor.Model());
        Assert.Null(Room(read, "A")["floor"]);
        Assert.Contains("something a person may sleep on stands in this sleeping room", FakeFloor.Note(read, "A", "floor"));

        // a slab standing in the room (a raised floor, a landing, a stage drawn as a floor): people stand on it, so its
        // floor is never walked round as an obstruction; the room isn't read, and why says so
        foreach (var category in new[] { "OST_Floors", "OST_StructuralFoundation", "OST_Ramps", "OST_Stairs" })
        {
            floor = new FakeFloor();
            With(new NearbyElement("slab-x", category, "Platform", Faces: floor.Prism([(12, 1), (18, 1), (18, 6), (12, 6)], 0, 1.5)), floor);
            read = InteriorReader.Read(floor.Model());
            Assert.Null(Room(read, "A")["floor"]);
            Assert.Contains("people may stand on", FakeFloor.Note(read, "A", "floor"));
            Assert.Equal(FakeFloor.Note(read, "A", "floor"), Room(read, "A")["floor_not_read"]!.GetValue<string>());
        }
    }

    [Fact]
    public void A_slab_a_quarter_inch_up_is_walked_as_the_floor_and_said()
    {
        // Europa round 7, New Dining (11): a foundation slab standing 1/4 in above the room's floor. A change in level of
        // 1/4 in or less may be vertical (ICC A117.1 303.2): the floor is read, the slab walked as it (never in a route's
        // way), and the room says so (`level_change_reading`), Gordium's reading to confirm. 0.26 in up is a step: the
        // floor isn't read, as before. A sleeping room's too (GOD-14 C: the slab is floor, and floor area)
        foreach (var (top, walked, sleeping) in new[] { (0.25, true, false), (0.26, false, false), (0.25, true, true), (0.26, false, true) })
        {
            var floor = new FakeFloor();
            With(new NearbyElement("slab-x", "OST_StructuralFoundation", "Foundation Slab",
                                   Faces: floor.Prism([(12, 1), (18, 1), (18, 6), (12, 6)], -4.0 / 12, top / 12)), floor);
            if (sleeping)
                floor.SetMark("A", Marks.SleepingRoom, new(true, 1));
            var read = InteriorReader.Read(floor.Model());
            if (walked)
            {
                Assert.NotNull(Room(read, "A")["floor"]);
                Assert.Contains("Foundation Slab", Room(read, "A")["level_change_reading"]!.GetValue<string>());
                Assert.Contains("0.25 in above its floor", Room(read, "A")["level_change_reading"]!.GetValue<string>());
                Assert.Null(Room(read, "A")["floor_elevation"]);         // its one elevation isn't confirmed (a ceiling
                Assert.Contains("1/4 in", FakeFloor.Note(read, "A", "floor_elevation"));   // over the slab is lower)
                Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
                Assert.DoesNotContain(Room(read, "A")["obstructions"]!.AsArray(),
                                      o => o!["outline"]!.AsArray().Any(p => p![0]!.GetValue<double>() == 18 && p[1]!.GetValue<double>() == 6));
            }
            else
            {
                Assert.Null(Room(read, "A")["floor"]);
                Assert.Null(Room(read, "A")["level_change_reading"]);
            }
        }
        // a curved face of it over the room: how high it rises isn't read exactly, so it is a step as before
        var curved = new FakeFloor();
        var faces = curved.Prism([(12, 1), (18, 1), (18, 6), (12, 6)], -4.0 / 12, 0.25 / 12);
        faces.Add(faces[0] with { Planar = false });
        With(new NearbyElement("slab-c", "OST_Floors", "Curved Slab", Faces: faces), curved);
        Assert.Null(Room(InteriorReader.Read(curved.Model()), "A")["floor"]);
    }

    [Fact]
    public void Something_a_person_may_stand_on_or_under_is_never_walked_round()
    {
        // a box 4 by 4 ft, 18 in high, drawn as a generic model: a stage or a platform a person may stand on; its top is
        // open above. Walked round, its floor's most remote point would go unmeasured: the room's obstructions aren't read
        var floor = new FakeFloor();
        With(new NearbyElement("stage", "OST_GenericModel", "Box", Faces: floor.Prism([(12, 1), (16, 1), (16, 5), (12, 5)], 0, 1.5)), floor);
        var read = InteriorReader.Read(floor.Model());
        Assert.Null(Room(read, "A")["obstructions"]);
        Assert.Contains("a platform or steps a person may stand on", FakeFloor.Note(read, "A", "obstructions"));
        // a box 30 in high with a shelf over it at 4.25 ft, 21 in above (covering its whole top): no one stands on it,
        // walked round (with 24 in or more clear it is a platform: below)
        floor = new FakeFloor();
        List<SurfaceRecord> covered = [.. floor.Prism([(12, 1), (16, 1), (16, 5), (12, 5)], InteriorReader.Sixteenth, 2.5),
                                       .. floor.Prism([(12, 1), (16, 1), (16, 5), (12, 5)], 4.25, 4.35)];
        With(new NearbyElement("stage", "OST_GenericModel", "Box", Faces: covered) { Banded = covered }, floor);
        Assert.NotNull(Room(InteriorReader.Read(floor.Model()), "A")["obstructions"]);
        // the train 8 to-do (round 4's skeptic T2): a stage 1 ft high under a canopy on a post, 6 ft up (within the band,
        // 80 in: one higher isn't read at all): 5 ft clear, a platform a person stands on, refused; a cabinet's base 30 in
        // high under its top 22 in above (51 in up): covered, walked round
        floor = new FakeFloor();
        List<SurfaceRecord> canopy = [.. floor.Prism([(12, 1), (16, 1), (16, 5), (12, 5)], InteriorReader.Sixteenth, 1),
                                      .. floor.Prism([(13.9, 2.9), (14.1, 2.9), (14.1, 3.1), (13.9, 3.1)], 1, 6),
                                      .. floor.Prism([(12, 1), (16, 1), (16, 5), (12, 5)], 6, 6.1)];
        With(new NearbyElement("stage", "OST_GenericModel", "Stage", Faces: canopy) { Banded = canopy }, floor);
        Assert.Contains("a platform or steps a person may stand on", FakeFloor.Note(InteriorReader.Read(floor.Model()), "A", "obstructions"));
        floor = new FakeFloor();
        List<SurfaceRecord> cabinet = [.. floor.Prism([(12, 1), (16, 1), (16, 4), (12, 4)], InteriorReader.Sixteenth, 2.5),
                                       .. floor.Prism([(12, 1), (16, 1), (16, 4), (12, 4)], 2.5 + 21.0 / 12, 2.5 + 22.0 / 12)];
        With(new NearbyElement("cab", "OST_GenericModel", "Cabinet", Faces: cabinet) { Banded = cabinet }, floor);
        Assert.NotNull(Room(InteriorReader.Read(floor.Model()), "A")["obstructions"]);
        // its skeptic: a raked stage, its top sloping from 1 to 3 ft, under a canopy 4.9 ft up: 23 in over its high end,
        // 47 in over its low end, where a person stands upright: refused (clear measured from the top's lowest point)
        floor = new FakeFloor();
        Xyz Q(double x, double y, double z) => floor.Fake.Place(x, y, z);
        var rake = new SurfaceRecord(true, Q(-0.5, 0, 1) - Q(0, 0, 0),
                                     [[new(Q(12, 1, 1), true), new(Q(16, 1, 3), true), new(Q(16, 5, 3), true), new(Q(12, 5, 1), true)]],
                                     [Q(12, 1, 1), Q(16, 1, 3), Q(16, 5, 3), Q(12, 5, 1)]);
        List<SurfaceRecord> raked = [rake, .. floor.Prism([(13.9, 2.9), (14.1, 2.9), (14.1, 3.1), (13.9, 3.1)], 3, 4.9),
                                     .. floor.Prism([(12, 1), (16, 1), (16, 5), (12, 5)], 4.9, 4.95),
                                     .. floor.Prism([(12, 1), (16, 1), (16, 5), (12, 5)], InteriorReader.Sixteenth, 1).Where(f => InteriorReader.Turned(floor.Model(), f.Normal).Z < 0.5)];
        With(new NearbyElement("rake", "OST_GenericModel", "Raked stage", Faces: raked) { Banded = raked }, floor);
        Assert.Contains("a platform or steps a person may stand on", FakeFloor.Note(InteriorReader.Read(floor.Model()), "A", "obstructions"));
        // a shelf over only half of it: the other half (4 by 2 ft) is still a platform
        floor = new FakeFloor();
        List<SurfaceRecord> half = [.. floor.Prism([(12, 1), (16, 1), (16, 5), (12, 5)], InteriorReader.Sixteenth, 2.5),
                                    .. floor.Prism([(12, 1), (16, 1), (16, 3), (12, 3)], 4.25, 4.35)];
        With(new NearbyElement("stage", "OST_GenericModel", "Box", Faces: half) { Banded = half }, floor);
        Assert.Contains("a platform or steps a person may stand on", FakeFloor.Note(InteriorReader.Read(floor.Model()), "A", "obstructions"));
        // review round 3: a stair drawn as a generic model, 3 ft wide, treads 11 in deep rising 7 in each from the floor:
        // no tread alone is 24 in deep, but together they are steps people stand on: refused, never walked round
        floor = new FakeFloor();
        List<SurfaceRecord> steps = [];
        for (var k = 0; k < 6; k++)
            steps.AddRange(floor.Prism([(12 + k * 11.0 / 12, 1), (12 + (k + 1) * 11.0 / 12, 1), (12 + (k + 1) * 11.0 / 12, 4), (12 + k * 11.0 / 12, 4)],
                                       InteriorReader.Sixteenth, (k + 1) * 7.0 / 12));
        With(new NearbyElement("gm-stair", "OST_GenericModel", "Steps", Faces: steps) { Banded = steps }, floor);
        Assert.Contains("a platform or steps a person may stand on", FakeFloor.Note(InteriorReader.Read(floor.Model()), "A", "obstructions"));
        // and a deck drawn as a generic model found standing in the room with nothing of it within 80 in of the floor (a
        // loft over a double-height room): what it is isn't read, never passed over
        floor = new FakeFloor();
        With(new NearbyElement("loft", "OST_GenericModel", "Loft", Faces: floor.Prism([(12, 1), (18, 1), (18, 7), (12, 7)], 9, 9.5)), floor);
        read = InteriorReader.Read(floor.Model());
        Assert.Null(Room(read, "A")["obstructions"]);
        Assert.Contains("a loft or a deck", FakeFloor.Note(read, "A", "obstructions"));
        // review round 4: a storage mezzanine drawn as one generic model, a 6 by 6 ft deck 7.5 ft up on four posts: its band
        // holds the posts alone, the deck over floor it doesn't stand on: refused, never walked round as its posts
        floor = new FakeFloor();
        List<(double X, double Y)> Post(double x, double y) => [(x, y), (x + 0.33, y), (x + 0.33, y + 0.33), (x, y + 0.33)];
        List<(double X, double Y)>[] posts = [Post(12, 1), Post(17.67, 1), Post(17.67, 6.67), Post(12, 6.67)];
        List<SurfaceRecord> whole = [.. floor.Prism([(12, 1), (18, 1), (18, 7), (12, 7)], 7.5, 8), .. posts.SelectMany(q => floor.Prism(q, 0, 7.5))];
        List<SurfaceRecord> inBand = [.. posts.SelectMany(q => floor.Prism(q, InteriorReader.Sixteenth, RouteReader.Headroom))];
        With(new NearbyElement("mezz", "OST_GenericModel", "Mezzanine", Faces: whole) { Banded = inBand }, floor);
        read = InteriorReader.Read(floor.Model());
        Assert.Null(Room(read, "A")["obstructions"]);
        Assert.Contains("a loft or a mezzanine", FakeFloor.Note(read, "A", "obstructions"));
        // its verify pass: a deck in the band (5.5 to 6 ft up on posts), and a 12 in deck from 6.5 to 7.5 ft whose underside
        // is in the band: the deck's own slice is never what it stands on, so both refuse the same way
        foreach (var (under, over) in new[] { (5.5, 6.0), (6.5, 7.5) })
        {
            floor = new FakeFloor();
            List<SurfaceRecord> deck = [.. floor.Prism([(12, 1), (18, 1), (18, 7), (12, 7)], under, over), .. posts.SelectMany(q => floor.Prism(q, 0, under))];
            List<SurfaceRecord> cut = [.. floor.Prism([(12, 1), (18, 1), (18, 7), (12, 7)], under, Math.Min(over, RouteReader.Headroom)),
                                       .. posts.SelectMany(q => floor.Prism(q, InteriorReader.Sixteenth, under))];
            With(new NearbyElement("deck", "OST_GenericModel", "Loft", Faces: deck) { Banded = cut }, floor);
            read = InteriorReader.Read(floor.Model());
            Assert.Null(Room(read, "A")["obstructions"]);
            Assert.Contains("a loft or a mezzanine", FakeFloor.Note(read, "A", "obstructions"));
        }
        // and a ramp drawn as a generic model, 4 ft wide, rising from the floor to 5 ft over 6 ft: its sloped top crosses
        // 4 ft, its lower part a top people walk on: refused
        floor = new FakeFloor();
        var slope = floor.Fake.Place(-5.0 / 6, 0, 1) - floor.Fake.Place(0, 0, 0);
        List<SurfaceRecord> ramp =
        [
            new SurfaceRecord(true, slope, [new List<(double X, double Y, double Z)> { (12, 1, InteriorReader.Sixteenth), (18, 1, 5), (18, 5, 5), (12, 5, InteriorReader.Sixteenth) }
                .Select(q => new LoopCurve(floor.Fake.Place(q.X, q.Y, q.Z), true)).ToList()],
                new List<(double X, double Y, double Z)> { (12, 1, InteriorReader.Sixteenth), (18, 1, 5), (18, 5, 5), (12, 5, InteriorReader.Sixteenth) }
                    .Select(q => floor.Fake.Place(q.X, q.Y, q.Z)).ToList()),
            floor.Face(new(0, 0, -1), [(12.0, 1.0, InteriorReader.Sixteenth), (18.0, 1.0, InteriorReader.Sixteenth), (18.0, 5.0, InteriorReader.Sixteenth), (12.0, 5.0, InteriorReader.Sixteenth)]),
        ];
        With(new NearbyElement("ramp", "OST_GenericModel", "Ramp", Faces: ramp) { Banded = ramp }, floor);
        Assert.Contains("a platform or steps a person may stand on", FakeFloor.Note(InteriorReader.Read(floor.Model()), "A", "obstructions"));
        // a box too small to stand on (1 by 1.5 ft, 3 ft high): walked round
        floor = new FakeFloor();
        With(new NearbyElement("bin", "OST_GenericModel", "Bin", Faces: floor.Prism([(12, 1), (13, 1), (13, 2.5), (12, 2.5)], 0, 3)), floor);
        Assert.NotNull(Room(InteriorReader.Read(floor.Model()), "A")["obstructions"]);

        // hung off the floor (3 to 5 ft up, a wall-hung shelf drawn as a generic model): a person may be under it, and
        // may not pass it: sent hung, the route code measuring it solid and taken as floor (GOD-14 review round 1)
        floor = new FakeFloor();
        With(new NearbyElement("hung", "OST_GenericModel", "Wall shelf", Faces: floor.Prism([(12, 1), (16, 1), (16, 3), (12, 3)], 3, 5)), floor);
        read = InteriorReader.Read(floor.Model());
        Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
        Assert.Contains(Room(read, "A")["obstructions"]!.AsArray(), o => o!["hung"]?.GetValue<string>() == "hung");

        // a generic model over the floor that Revit's solid test didn't find standing in it: an unknown height, refused
        floor = new FakeFloor();
        floor.AddOver("A", new NearbyElement("gm", "OST_GenericModel", "Planter", Faces: floor.Prism([(15, 1), (16, 1), (16, 3), (15, 3)], 0, 3)));
        Assert.Null(Room(InteriorReader.Read(floor.Model()), "A")["obstructions"]);
        // one found standing whose geometry wasn't read: refused, never skipped unseen
        floor = new FakeFloor();
        var i = floor.RoomIndex("A");
        floor.Rooms[i] = floor.Rooms[i] with { Inside = [new NearbyElement("gm-x", "OST_GenericModel", "Shelving")] };
        Assert.Contains("its geometry wasn't read", FakeFloor.Note(InteriorReader.Read(floor.Model()), "A", "obstructions"));
    }

    /// <summary>An old Topography surface over the whole fake site (x and y from -50 to 90), its height at a plan point
    /// given by <paramref name="z"/>, as two triangles; and the element Revit lists over office A (a mesh: its cut
    /// failed).</summary>
    private static FakeFloor Ground(Func<double, double, double>? z)
    {
        var floor = new FakeFloor();
        floor.AddOver("A", new NearbyElement("topo", "OST_Topography", "Surface", Faces: [],
                                             Box: new RevitBox(floor.Fake.Place(-50, -50, -5), floor.Fake.Place(90, 90, 20))) { Banded = [], BandFailed = true });
        if (z is not null)
        {
            Xyz P(double x, double y) => floor.Fake.Place(x, y, z(x, y));
            floor.Grounds = [new GroundRecord("topo", "TopographySurface", "Surface",
                                              [new GroundTriangle(P(-50, -50), P(90, -50), P(90, 90)), new GroundTriangle(P(-50, -50), P(90, 90), P(-50, 90))])];
        }
        return floor;
    }

    [Fact]
    public void The_ground_under_a_rooms_floor_stands_in_no_ones_way_and_ground_above_it_is_never_walked_round()
    {
        // the site's surface a foot under the floor everywhere: nothing of it stands in office A, and it is no ceiling
        var read = InteriorReader.Read(Ground((x, y) => -1).Model());
        Assert.NotNull(Room(read, "A")["obstructions"]);
        Assert.NotNull(Room(read, "A")["ceilings"]);
        // the surface sloping up across the lot (a foot under the floor at x 0, 2 ft over it at x 30): over office A
        // (x 0 to 20) it rises a foot above the floor, so ground stands in the room: refused, never walked round
        read = InteriorReader.Read(Ground((x, y) => -1 + x / 10).Model());
        Assert.Null(Room(read, "A")["obstructions"]);
        Assert.Contains("(the ground) rises", FakeFloor.Note(read, "A", "obstructions"));
        Assert.Contains("(the ground) rises", FakeFloor.Note(read, "A", "ceilings"));
        // rising above the floor only past office A's east wall (x 20): under its floor over the whole room, read
        Assert.NotNull(Room(InteriorReader.Read(Ground((x, y) => (x - 20.5) / 10).Model()), "A")["obstructions"]);
        // review round 4: a basement under a lawn with no building pad, the surface 9 ft over its floor everywhere: nothing
        // of it within the 80 in band, so it stands in no one's way (as its box read before); still no ceiling read
        read = InteriorReader.Read(Ground((x, y) => 9).Model());
        Assert.NotNull(Room(read, "A")["obstructions"]);
        Assert.Contains("(the ground) rises", FakeFloor.Note(read, "A", "ceilings"));
        // its triangles not read: as before, what of it stands in the room isn't read
        read = InteriorReader.Read(Ground(null).Model());
        Assert.Null(Room(read, "A")["obstructions"]);
        Assert.Contains("couldn't be cut out", FakeFloor.Note(read, "A", "obstructions"));
    }

    /// <summary>A flat disc in plan, as the add-in sends it: two half arcs from <paramref name="start"/> (radians), each
    /// with the points <c>RevitInterior.Along</c> gives a bulging arc (the corners of the polygon of its tangents, as few
    /// as keep each chord within 1/16 in), and the face's own points on the arc (<c>OnFace</c>).</summary>
    private static SurfaceRecord Disc(FakeFloor floor, double cx, double cy, double r, double z, double start, bool up)
    {
        var step = Math.Min(2 * Math.Acos(1 - 1.0 / 192 / r), 2 * Math.PI / 3);
        var n = (int)Math.Clamp(Math.Ceiling(Math.PI / step), 2, 512);
        Xyz At(double a, double radius) => floor.Fake.Place(cx + radius * Math.Cos(a), cy + radius * Math.Sin(a), z);
        var loop = new List<LoopCurve>();
        var points = new List<Xyz>();
        foreach (var a0 in new[] { start, start + Math.PI })
        {
            loop.Add(new LoopCurve(At(a0, r), false, Enumerable.Range(1, n).Select(i => At(a0 + (i - 0.5) * Math.PI / n, r / Math.Cos(Math.PI / n / 2))).ToList()));
            points.AddRange(Enumerable.Range(0, n).Select(i => At(a0 + i * Math.PI / n, r)));
        }
        return new SurfaceRecord(true, floor.Fake.Place(0, 0, up ? 1 : -1) - floor.Fake.Place(0, 0, 0), [loop], points);
    }

    /// <summary>The upright side of a round or oval prism through the plan points given (its triangles upright, so it is a
    /// curve in plan with no footprint of its own: the curved-face PR).</summary>
    private static SurfaceRecord Side(FakeFloor floor, List<(double X, double Y)> ring, double z0, double z1)
    {
        var tris = new List<Xyz[]>();
        for (var i = 0; i < ring.Count; i++)
        {
            var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
            tris.Add([floor.Fake.Place(a.X, a.Y, z0), floor.Fake.Place(b.X, b.Y, z0), floor.Fake.Place(b.X, b.Y, z1)]);
            tris.Add([floor.Fake.Place(a.X, a.Y, z0), floor.Fake.Place(b.X, b.Y, z1), floor.Fake.Place(a.X, a.Y, z1)]);
        }
        var points = ring.SelectMany(q => new[] { floor.Fake.Place(q.X, q.Y, z0), floor.Fake.Place(q.X, q.Y, z1) }).ToList();
        return new SurfaceRecord(false, floor.Fake.Place(1, 0, 0) - floor.Fake.Place(0, 0, 0), [], points, tris);
    }

    private static List<(double X, double Y)> Ring(double cx, double cy, double rx, double ry, int n, double start = 0) =>
        Enumerable.Range(0, n).Select(i => (cx + rx * Math.Cos(start + 2 * Math.PI * i / n), cy + ry * Math.Sin(start + 2 * Math.PI * i / n))).ToList();

    [Fact]
    public void A_round_column_is_walked_round_and_a_round_or_oval_low_top_is_never_judged_smaller_than_it_is()
    {
        // merge train 8, F2: a round column 30 in across standing in the room without bounding it, floor to 10 ft. With
        // arcs sent with points (#339) its top had an outline, its curved side no footprint (#414), and its band's caps,
        // not straight-edged, were never what it stands on (#416), so it refused as "a loft or a mezzanine". Its caps now
        // count; the top's corners stand at other turns than the cap's (start 0.3 against 0), leaving tips 1/16 in out
        // all round, never a deck. Walked round
        var floor = new FakeFloor();
        var ring = Ring(14, 5, 1.25, 1.25, 64);
        List<SurfaceRecord> whole = [Disc(floor, 14, 5, 1.25, 10, 0.3, true), Disc(floor, 14, 5, 1.25, 0, 0, false), Side(floor, ring, 0, 10)];
        List<SurfaceRecord> band = [Disc(floor, 14, 5, 1.25, RouteReader.Headroom, 0, true), Disc(floor, 14, 5, 1.25, InteriorReader.Sixteenth, 0, false),
                                    Side(floor, ring, InteriorReader.Sixteenth, RouteReader.Headroom)];
        With(new NearbyElement("round-col", "OST_Columns", "Round column", Faces: whole) { Banded = band }, floor);
        var read = InteriorReader.Read(floor.Model());
        Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
        Assert.Contains(Room(read, "A")["obstructions"]!.AsArray(), o => o!["outline"]!.AsArray().Any(p => Math.Abs(p![0]!.GetValue<double>() - 14) < 1.3
                                                                                                           && p[1]!.GetValue<double>() > 6.2));
        // a 6 by 6 ft deck 7.5 ft up on four round posts drawn as one generic model: the posts' caps hold only their own
        // circles, the deck over floor it doesn't stand on: still refused
        floor = new FakeFloor();
        List<SurfaceRecord> posts = [], postBand = [];
        foreach (var (x, y) in new[] { (12.2, 1.2), (17.8, 1.2), (17.8, 6.8), (12.2, 6.8) })
        {
            var pr = Ring(x, y, 0.17, 0.17, 24);
            posts.AddRange([Disc(floor, x, y, 0.17, 0, 0, false), Side(floor, pr, 0, 7.5)]);
            postBand.AddRange([Disc(floor, x, y, 0.17, InteriorReader.Sixteenth, 0, false), Disc(floor, x, y, 0.17, RouteReader.Headroom, 0, true),
                               Side(floor, pr, InteriorReader.Sixteenth, RouteReader.Headroom)]);
        }
        List<SurfaceRecord> mezz = [.. floor.Prism([(12, 1), (18, 1), (18, 7), (12, 7)], 7.5, 8), .. posts];
        With(new NearbyElement("mezz", "OST_GenericModel", "Mezzanine", Faces: mezz) { Banded = postBand }, floor);
        read = InteriorReader.Read(floor.Model());
        Assert.Null(Room(read, "A")["obstructions"]);
        Assert.Contains("a loft or a mezzanine", FakeFloor.Note(read, "A", "obstructions"));

        // F3: a round platform exactly 24 in across, 18 in high, its arcs starting half a step round (no point at its
        // widest): its points on the arc span 23.9 in, which slipped under the 24 in test; its outline round the arc
        // doesn't. Refused, never walked round
        floor = new FakeFloor();
        var step = Math.PI / (int)Math.Ceiling(Math.PI / (2 * Math.Acos(1 - 1.0 / 192)));
        List<SurfaceRecord> platform = [Disc(floor, 14, 5, 1, 1.5, step / 2, true), Disc(floor, 14, 5, 1, InteriorReader.Sixteenth, step / 2, false),
                                        Side(floor, Ring(14, 5, 1, 1, 32, step / 2), InteriorReader.Sixteenth, 1.5)];
        With(new NearbyElement("round-stage", "OST_GenericModel", "Round platform", Faces: platform) { Banded = platform }, floor);
        read = InteriorReader.Read(floor.Model());
        Assert.Null(Room(read, "A")["obstructions"]);
        Assert.Contains("a platform or steps a person may stand on", FakeFloor.Note(read, "A", "obstructions"));

        // F4: an oval booth drawn as one generic model, 4 by 3 ft, its curved wall 6 ft high (past 4 ft, so not judged as a
        // low curved top) and its floor raised 18 in inside, that floor's edges two half ellipses (not arcs: their starts
        // alone sent), its triangles a fan: its points held no area, so the raised floor went unjudged and the booth was
        // walked round; its triangles' hull is the oval. Refused
        floor = new FakeFloor();
        var oval = Ring(14, 5, 2, 1.5, 48);
        SurfaceRecord OvalFace(double z, bool up)
        {
            var c = floor.Fake.Place(14, 5, z);
            var tris = oval.Select((q, i) => new[] { c, floor.Fake.Place(q.X, q.Y, z), floor.Fake.Place(oval[(i + 1) % oval.Count].X, oval[(i + 1) % oval.Count].Y, z) })
                           .Select(t => up ? t : new[] { t[0], t[2], t[1] }).ToList();
            List<LoopCurve> loop = [new(floor.Fake.Place(16, 5, z), false), new(floor.Fake.Place(12, 5, z), false)];
            return new SurfaceRecord(true, floor.Fake.Place(0, 0, up ? 1 : -1) - floor.Fake.Place(0, 0, 0), [loop], loop.Select(l => l.Start).ToList(), tris);
        }
        List<SurfaceRecord> ovalStage = [OvalFace(1.5, true), OvalFace(InteriorReader.Sixteenth, false), Side(floor, oval, InteriorReader.Sixteenth, 6)];
        With(new NearbyElement("oval-stage", "OST_GenericModel", "Oval platform", Faces: ovalStage) { Banded = ovalStage }, floor);
        read = InteriorReader.Read(floor.Model());
        Assert.Null(Room(read, "A")["obstructions"]);
        Assert.Contains("a platform or steps a person may stand on", FakeFloor.Note(read, "A", "obstructions"));
    }

    /// <summary>An oval face in plan, 4 by 3 ft round (14, 5) at <paramref name="z"/>: its edges two half ellipses (not arcs:
    /// their starts alone sent), its triangles a fan.</summary>
    private static SurfaceRecord Oval(FakeFloor floor, double z, bool up)
    {
        var oval = Ring(14, 5, 2, 1.5, 48);
        var c = floor.Fake.Place(14, 5, z);
        var tris = oval.Select((q, i) => new[] { c, floor.Fake.Place(q.X, q.Y, z), floor.Fake.Place(oval[(i + 1) % oval.Count].X, oval[(i + 1) % oval.Count].Y, z) })
                       .Select(t => up ? t : new[] { t[0], t[2], t[1] }).ToList();
        List<LoopCurve> loop = [new(floor.Fake.Place(16, 5, z), false), new(floor.Fake.Place(12, 5, z), false)];
        return new SurfaceRecord(true, floor.Fake.Place(0, 0, up ? 1 : -1) - floor.Fake.Place(0, 0, 0), [loop], loop.Select(l => l.Start).ToList(), tris);
    }

    [Fact]
    public void A_platform_in_an_l_shaped_room_an_oval_loft_and_a_curved_ramp_are_never_walked_round()
    {
        // merge train 8, round 2: in a room that isn't convex the plan geometry cuts a top into thin triangles; a filter of
        // pieces under 1/8 in thick dropped them, a whole platform among them. Office A drawn L-shaped
        FakeFloor L()
        {
            var floor = new FakeFloor();
            var i = floor.RoomIndex("A");
            floor.Rooms[i] = floor.Rooms[i] with
            {
                Boundary = [[floor.Seg(0, 0, 20, 0, "wall-s"), floor.Seg(20, 0, 20, 9.5, "wall-ab"), floor.Seg(20, 9.5, 10, 9.5, "wall-c1"),
                             floor.Seg(10, 9.5, 10, 6, "wall-l"), floor.Seg(10, 6, 0, 6, "wall-l"), floor.Seg(0, 6, 0, 0, "wall-w")]],
            };
            return floor;
        }
        void Refused(FakeFloor floor, string why)
        {
            var read = InteriorReader.Read(floor.Model());
            Assert.Null(Room(read, "A")["obstructions"]);
            Assert.Contains(why, FakeFloor.Note(read, "A", "obstructions"));
        }
        // a round platform 30 in across, 18 in high, drawn with 400 straight edges (a faceted import)
        var floor = L();
        var facets = Ring(5, 3, 1.25, 1.25, 400);
        List<SurfaceRecord> faceted = [floor.Face(new(0, 0, 1), facets.Select(q => (q.X, q.Y, 1.5))), floor.Face(new(0, 0, -1), facets.Select(q => (q.X, q.Y, InteriorReader.Sixteenth))),
                                       Side(floor, facets, InteriorReader.Sixteenth, 1.5)];
        With(new NearbyElement("faceted", "OST_GenericModel", "Round platform", Faces: faceted) { Banded = faceted }, floor);
        Refused(floor, "a platform or steps a person may stand on");
        // and a round platform exactly 24 in across, its arcs sent with points starting 0.3 radians round
        floor = L();
        List<SurfaceRecord> round = [Disc(floor, 5, 3, 1, 1.5, 0.3, true), Disc(floor, 5, 3, 1, InteriorReader.Sixteenth, 0.3, false),
                                     Side(floor, Ring(5, 3, 1, 1, 64), InteriorReader.Sixteenth, 1.5)];
        With(new NearbyElement("round", "OST_GenericModel", "Round platform", Faces: round) { Banded = round }, floor);
        Refused(floor, "a platform or steps a person may stand on");

        // an oval deck 7.5 ft up on four posts, drawn as one generic model (its edges not arcs: their starts alone sent):
        // its triangles' hull is the deck, over floor it doesn't stand on: refused
        floor = new FakeFloor();
        List<(double X, double Y)> Post(double x, double y) => [(x, y), (x + 0.25, y), (x + 0.25, y + 0.25), (x, y + 0.25)];
        List<(double X, double Y)>[] posts = [Post(13, 4), Post(14.75, 4), Post(14.75, 5.75), Post(13, 5.75)];
        List<SurfaceRecord> loft = [Oval(floor, 8, true), Oval(floor, 7.5, false), .. posts.SelectMany(q => floor.Prism(q, 0, 7.5))];
        List<SurfaceRecord> loftBand = [.. posts.SelectMany(q => floor.Prism(q, InteriorReader.Sixteenth, RouteReader.Headroom))];
        With(new NearbyElement("oval-loft", "OST_GenericModel", "Oval loft", Faces: loft) { Banded = loftBand }, floor);
        Refused(floor, "a loft or a mezzanine");
        // round 3: a round deck 30 in across, drawn with 800 straight edges (a faceted import), 7.5 ft up on one central
        // post, in the L-shaped room: cut into hair-thin triangles, every one under 1/8 in thick; only tips hugging the
        // post's edge are set aside, never these: refused
        floor = L();
        var deck = Ring(5, 3, 1.25, 1.25, 800);
        List<SurfaceRecord> faceted800 = [floor.Face(new(0, 0, 1), deck.Select(q => (q.X, q.Y, 8.0))), floor.Face(new(0, 0, -1), deck.Select(q => (q.X, q.Y, 7.5))),
                                          .. floor.Prism([(4.9, 2.9), (5.1, 2.9), (5.1, 3.1), (4.9, 3.1)], 0, 7.5)];
        List<SurfaceRecord> postOnly = [.. floor.Prism([(4.9, 2.9), (5.1, 2.9), (5.1, 3.1), (4.9, 3.1)], InteriorReader.Sixteenth, RouteReader.Headroom)];
        With(new NearbyElement("round-deck", "OST_GenericModel", "Round deck", Faces: faceted800) { Banded = postOnly }, floor);
        Refused(floor, "a loft or a mezzanine");
        // round 3 (skeptic R1): a loft 7 ft up over two tall cabinets with a 24.0 in walkway between them, a post standing
        // 0.12 in proud of one cabinet's face: the strip along that face is open floor under the deck, never a round
        // column's tip (only a footprint with arcs leaves those), so the walkway is 24 in: refused
        floor = new FakeFloor();
        List<(double X, double Y)> Box(double x0, double y0, double x1, double y1) => [(x0, y0), (x1, y0), (x1, y1), (x0, y1)];
        List<(double X, double Y)>[] stands = [Box(11, 1, 13, 9), Box(15, 1, 19, 9), Box(13 - 1.0 / 3 + 0.01, 1, 13.01, 1 + 1.0 / 3)];
        List<SurfaceRecord> storage = [.. floor.Prism(Box(11, 1, 19, 9), 7, 7.5), .. stands.SelectMany(q => floor.Prism(q, 0, 7))];
        List<SurfaceRecord> storageBand = [.. stands.SelectMany(q => floor.Prism(q, InteriorReader.Sixteenth, RouteReader.Headroom))];
        With(new NearbyElement("storage-loft", "OST_GenericModel", "Storage loft", Faces: storage) { Banded = storageBand }, floor);
        Refused(floor, "a loft or a mezzanine");
        // round 3 (its cold reviewer): a catwalk 24 in by 6 ft, 7.5 ft up, on four 3.5 in posts whose outer faces stand
        // 1/16 in in from its long edges: the strip along each edge from post to post is deck, never a tip: refused
        floor = new FakeFloor();
        const double leg = 3.5 / 12, inset = 1.0 / 192;
        List<(double X, double Y)>[] legs = [Box(12 + inset, 2 + inset, 12 + inset + leg, 2 + inset + leg), Box(14 - inset - leg, 2 + inset, 14 - inset, 2 + inset + leg),
                                             Box(14 - inset - leg, 8 - inset - leg, 14 - inset, 8 - inset), Box(12 + inset, 8 - inset - leg, 12 + inset + leg, 8 - inset)];
        List<SurfaceRecord> catwalk = [.. floor.Prism(Box(12, 2, 14, 8), 7.5, 8), .. legs.SelectMany(q => floor.Prism(q, 0, 7.5))];
        List<SurfaceRecord> catwalkBand = [.. legs.SelectMany(q => floor.Prism(q, InteriorReader.Sixteenth, RouteReader.Headroom))];
        With(new NearbyElement("catwalk", "OST_GenericModel", "Catwalk", Faces: catwalk) { Banded = catwalkBand }, floor);
        Refused(floor, "a loft or a mezzanine");

        // a curved ramp drawn as a generic model, 4 by 4 ft, its top rising from 6 in to 5 ft: its top crosses 4 ft, so it
        // was judged neither as a low top nor as a deck, and walked round (round 2, both skeptics): refused
        floor = new FakeFloor();
        double Z(double x) => 0.5 + 4.5 * Math.Pow((x - 12) / 4, 2);
        var ramp = new List<Xyz[]>();
        for (var a = 0; a < 8; a++)
            for (var b = 0; b < 8; b++)
            {
                double x0 = 12 + a * 0.5, x1 = x0 + 0.5, y0 = 1 + b * 0.5, y1 = y0 + 0.5;
                ramp.Add([floor.Fake.Place(x0, y0, Z(x0)), floor.Fake.Place(x1, y0, Z(x1)), floor.Fake.Place(x1, y1, Z(x1))]);
                ramp.Add([floor.Fake.Place(x0, y0, Z(x0)), floor.Fake.Place(x1, y1, Z(x1)), floor.Fake.Place(x0, y1, Z(x0))]);
            }
        var top = new SurfaceRecord(false, floor.Fake.Place(0, 0, 1) - floor.Fake.Place(0, 0, 0), [], ramp.SelectMany(t => t).Distinct().ToList(), ramp);
        List<SurfaceRecord> curved = [top, floor.Face(new(0, 0, -1), [(12.0, 1.0, InteriorReader.Sixteenth), (16.0, 1.0, InteriorReader.Sixteenth),
                                                                    (16.0, 5.0, InteriorReader.Sixteenth), (12.0, 5.0, InteriorReader.Sixteenth)])];
        With(new NearbyElement("curved-ramp", "OST_GenericModel", "Curved ramp", Faces: curved) { Banded = curved }, floor);
        Refused(floor, "has a curved top");
    }

    [Fact]
    public void A_loft_is_judged_by_all_its_tops_together_and_never_read_narrow_beside_a_rounded_footprint()
    {
        static List<(double X, double Y)> Box(double x0, double y0, double x1, double y1) => [(x0, y0), (x1, y0), (x1, y1), (x0, y1)];
        static string? Loft(FakeFloor floor, List<SurfaceRecord> whole, List<SurfaceRecord> band)
        {
            With(new NearbyElement("loft", "OST_GenericModel", "Loft", Faces: whole) { Banded = band }, floor);
            var read = InteriorReader.Read(floor.Model());
            return Room(read, "A")["obstructions"] is null ? FakeFloor.Note(read, "A", "obstructions") : null;
        }
        // merge train 8, round 4 (skeptic T1): a loft 4 by 4 ft, 7.5 ft up on four 3.5 in posts, drawn as three boards
        // (each 16 in): each board was judged alone and the loft walked round; its open parts are judged together
        var floor = new FakeFloor();
        const double s = 3.5 / 12;
        List<(double X, double Y)>[] posts = [Box(12, 2, 12 + s, 2 + s), Box(16 - s, 2, 16, 2 + s), Box(16 - s, 6 - s, 16, 6), Box(12, 6 - s, 12 + s, 6)];
        List<SurfaceRecord> boards = [.. Enumerable.Range(0, 3).SelectMany(k => floor.Prism(Box(12 + 4.0 * k / 3, 2, 12 + 4.0 * (k + 1) / 3, 6), 7.5, 8)),
                                      .. posts.SelectMany(q => floor.Prism(q, 0, 7.5))];
        Assert.Contains("a loft or a mezzanine", Loft(floor, boards, [.. posts.SelectMany(q => floor.Prism(q, InteriorReader.Sixteenth, RouteReader.Headroom))]));

        // round 4 (its cold reviewer, and its verify pass): a 24.0 in walkway between two cabinets, each with one rounded
        // back corner (an arc sent with points), the deck flush with both straight faces, a post 0.12 in proud of each
        // face (one at each end): the strips along the faces are open floor; only a strip along an arc itself may be a
        // tip. Measured to every edge of a face with an arc, both strips were set aside and the walkway read 23.76 in,
        // past even the 1/8 in allowed beside an arc. Refused
        floor = new FakeFloor();
        SurfaceRecord Rounded(double z, bool up, bool left)
        {
            Xyz P(double x, double y) => floor.Fake.Place(x, y, z);
            List<LoopCurve> loop;
            if (left)
            {
                var along = new[] { 100.0, 115, 130, 145, 160, 175 }.Select(a => P(11.5 + 0.5 * Math.Cos(a * Math.PI / 180), 8.5 + 0.5 * Math.Sin(a * Math.PI / 180))).ToList();
                loop = [new(P(11, 1), true), new(P(13, 1), true), new(P(13, 9), true), new(P(11.5, 9), false, along), new(P(11, 8.5), true)];
            }
            else
            {
                var along = new[] { 5.0, 20, 35, 50, 65, 80 }.Select(a => P(16.5 + 0.5 * Math.Cos(a * Math.PI / 180), 8.5 + 0.5 * Math.Sin(a * Math.PI / 180))).ToList();
                loop = [new(P(15, 1), true), new(P(17, 1), true), new(P(17, 8.5), false, along), new(P(16.5, 9), true), new(P(15, 9), true)];
            }
            return new SurfaceRecord(true, floor.Fake.Place(0, 0, up ? 1 : -1) - floor.Fake.Place(0, 0, 0), [loop], loop.Select(c => c.Start).ToList());
        }
        var proud = Box(13 - 1.0 / 3 + 0.01, 1, 13.01, 1 + 1.0 / 3);
        var proud2 = Box(14.99, 9 - 1.0 / 3, 15 + 1.0 / 3 - 0.01, 9);
        List<SurfaceRecord> walkway = [.. floor.Prism(Box(13, 1, 15, 9), 7, 7.5), Rounded(0, false, true), Rounded(0, false, false),
                                       .. floor.Prism(proud, 0, 7), .. floor.Prism(proud2, 0, 7)];
        List<SurfaceRecord> walkwayBand = [Rounded(InteriorReader.Sixteenth, false, true), Rounded(InteriorReader.Sixteenth, false, false),
                                           .. floor.Prism(proud, InteriorReader.Sixteenth, RouteReader.Headroom), .. floor.Prism(proud2, InteriorReader.Sixteenth, RouteReader.Headroom)];
        Assert.Contains("a loft or a mezzanine", Loft(floor, walkway, walkwayBand));

        // round 4 (skeptic T2): a round pedestal 40 in across, floor to 7.5 ft, carrying a deck 30 in wide whose part over
        // open floor is 24.04 in long: the pedestal's outline round its arcs stood up to 1/16 in out, so that part read
        // 23.98 in; now its footprint is read on its material's side. Refused; 23.4 in out, walked round (review round 6:
        // 23.8 in out was walked round only with no allowance; beside an arc 1/8 in is allowed again, and 23.8 in out, read
        // where the deck's edges cut the pedestal's arcs on its material's side, comes within it: refused, the safe side)
        var r = 20.0 / 12;
        var reach = Math.Sqrt(r * r - 1.25 * 1.25);
        foreach (var (open, refused) in new[] { (2.0 + 0.04 / 12, true), (2.0 - 0.6 / 12, false) })
        {
            floor = new FakeFloor();
            var ring = Ring(8, 5, r, r, 128);
            List<SurfaceRecord> pedestal = [.. floor.Prism(Box(8, 3.75, 8 + reach + open, 6.25), 7.5, 8), Disc(floor, 8, 5, r, 0, 0, false), Side(floor, ring, 0, 7.5)];
            List<SurfaceRecord> pedestalBand = [Disc(floor, 8, 5, r, InteriorReader.Sixteenth, 0, false), Disc(floor, 8, 5, r, RouteReader.Headroom, 0, true),
                                                Side(floor, ring, InteriorReader.Sixteenth, RouteReader.Headroom)];
            var why = Loft(floor, pedestal, pedestalBand);
            if (refused)
                Assert.Contains("a loft or a mezzanine", why);
            else
                Assert.Null(why);
        }

        // the train 8 to-do (its verify pass V2): a deck 30 to 39 in wide on that pedestal, its edges cutting the circle
        // at a slant, 24.0005 in of it truly over open floor along its edges. The pedestal read by the outline that holds
        // it (the polygon round its arcs) left up to 0.4 in less open, walked round; read on its material's side (its
        // arcs' tangent points), whatever the turn of its corners: refused, every one
        foreach (var halfIn in new[] { 15.0, 18, 19, 19.5 })
            for (var k = 0; k < 16; k++)
            {
                floor = new FakeFloor();
                var wd = 2 * halfIn / 12;
                var xc = Math.Sqrt(r * r - wd / 2 * (wd / 2));
                var start = k * Math.PI / (20 * 16);
                var ring = Ring(8, 5, r, r, 128);
                List<SurfaceRecord> deck = [.. floor.Prism(Box(8, 5 - wd / 2, 8 + xc + 2 + 0.0005 / 12, 5 + wd / 2), 7.5, 8),
                                            Disc(floor, 8, 5, r, 0, start, false), Side(floor, ring, 0, 7.5)];
                List<SurfaceRecord> deckBand = [Disc(floor, 8, 5, r, InteriorReader.Sixteenth, start, false), Disc(floor, 8, 5, r, RouteReader.Headroom, start, true),
                                                Side(floor, ring, InteriorReader.Sixteenth, RouteReader.Headroom)];
                Assert.Contains("a loft or a mezzanine", Loft(floor, deck, deckBand));
            }

        // and an arc bending into the material, which V2's port left out: a pedestal 4 ft square with a round bite cut into
        // one side (a C counter's front), 28.02 in across and 24.01 in deep, under a deck as large as the pedestal. The
        // add-in sends the bite's arcs by points on them (the outline holding the material: the bite read up to 1/16 in
        // shallower), so with no allowance it was walked round; read on the material's side (the polygon round its arcs),
        // whatever the turn of its points: refused
        SurfaceRecord Bitten(FakeFloor f, double z, bool up, double turn, double rb = 14.01 / 12, double depth = 10.0 / 12)
        {
            Xyz P(double x, double y) => f.Fake.Place(x, y, z);
            var m = Math.Sqrt(rb * rb - depth * depth);
            var (t1, t2) = (Math.Atan2(depth, m), Math.PI - Math.Atan2(depth, m));
            var step = Math.Min(2 * Math.Acos(1 - 1.0 / 192 / rb), 2 * Math.PI / 3);
            LoopCurve Arc(double a0, double a1)
            {
                var n = (int)Math.Clamp(Math.Ceiling(Math.Abs(a1 - a0) / step), 2, 512);
                Xyz At(double a) => P(8 + rb * Math.Cos(a), 7 - depth + rb * Math.Sin(a));
                return new(At(a0), false, Enumerable.Range(1, n - 1).Select(k => At(a0 + (a1 - a0) * k / n)).ToList());
            }
            var mid = -Math.PI / 2 + turn;
            List<LoopCurve> loop = [new(P(6, 3), true), new(P(10, 3), true), new(P(10, 7), true), Arc(t1, mid), Arc(mid, t2 - 2 * Math.PI),
                                    new(P(8 - m, 7), true), new(P(6, 7), true)];
            return new SurfaceRecord(true, f.Fake.Place(0, 0, up ? 1 : -1) - f.Fake.Place(0, 0, 0), [loop], loop.Select(c => c.Start).ToList());
        }
        foreach (var turn in new[] { 0.0, 0.07, 0.19 })
        {
            floor = new FakeFloor();
            List<SurfaceRecord> bitten = [.. floor.Prism(Box(6, 3, 10, 7), 7.5, 8), Bitten(floor, 0, false, turn)];
            List<SurfaceRecord> bittenBand = [Bitten(floor, InteriorReader.Sixteenth, false, turn), Bitten(floor, RouteReader.Headroom, true, turn)];
            Assert.Contains("a loft or a mezzanine", Loft(floor, bitten, bittenBand));
        }
        // its round 2: a bite reaching the edge through a mouth 0.155 in wide (12.00025 in round, its centre 12 in in): the
        // open pieces at its mouth, each too small alone and hugging its arcs, were dropped, and the bite read 0.008 in
        // shallow. A piece sharing a corner with open floor kept is that floor's: refused
        // (round 3: a mouth 0.219 in wide, its piece there just large enough to stand alone, was set aside as a tip; any
        // piece joined to open floor is that floor's)
        foreach (var (turn, rbIn) in new[] { (0.0, 12.00025), (0.19, 12.00025), (0.0, 12.0005), (0.19, 12.001) })
        {
            floor = new FakeFloor();
            List<SurfaceRecord> narrow = [.. floor.Prism(Box(6, 3, 10, 7), 7.5, 8), Bitten(floor, 0, false, turn, rbIn / 12, 1)];
            List<SurfaceRecord> narrowBand = [Bitten(floor, InteriorReader.Sixteenth, false, turn, rbIn / 12, 1),
                                              Bitten(floor, RouteReader.Headroom, true, turn, rbIn / 12, 1)];
            Assert.Contains("a loft or a mezzanine", Loft(floor, narrow, narrowBand));
        }
        // its round 5: that narrow bite under a deck whose front, over the bite's mouth, is an arc sent with points (a front
        // so flat its points lie along the pedestal's edge): the mouth's pieces hug the deck's own arc, so round 4's own
        // ring set them aside and the bite read 0.008 in short, walked round. A ring is only what, within the deck read on
        // its material's side, the pedestal read by its outline covers (the bracket shelf below pins the other half):
        // refused, wherever the arc's points fall and whatever the turn of the bite's. A bite 23.5 in deep and 23.6 in
        // across: walked round
        SurfaceRecord FlatFront(FakeFloor f, double z, bool up, double phase)
        {
            Xyz P(double x, double y) => f.Fake.Place(x, y, z);
            List<LoopCurve> loop = [new(P(6, 3), true), new(P(10, 3), true), new(P(10, 7), false, Enumerable.Range(0, 8).Select(j => P(10 - (j + phase) / 2, 7)).ToList()),
                                    new(P(6, 7), true)];
            return new SurfaceRecord(true, f.Fake.Place(0, 0, up ? 1 : -1) - f.Fake.Place(0, 0, 0), [loop], loop.Select(c => c.Start).ToList());
        }
        string? FlatCase(double rbIn, double dIn, double turn, int k)
        {
            floor = new FakeFloor();
            var phase = (k + 1) / 17.0;
            var (rb, d) = (rbIn / 12, dIn / 12);
            List<SurfaceRecord> flat = [FlatFront(floor, 8, true, phase), FlatFront(floor, 7.5, false, phase), .. floor.Prism(Box(6, 3, 10, 7), 7.5, 8).Skip(2),
                                        Bitten(floor, 0, false, turn, rb, d)];
            List<SurfaceRecord> flatBand = [Bitten(floor, InteriorReader.Sixteenth, false, turn, rb, d), Bitten(floor, RouteReader.Headroom, true, turn, rb, d)];
            return Loft(floor, flat, flatBand);
        }
        foreach (var (rbIn, dIn, refused) in new[] { (12.00025, 12.0, true), (12.0005, 12.0, true), (12.001, 12.0, true), (11.8, 11.7, false) })
            foreach (var turn in new[] { 0.0, 0.19 })
                for (var k = 0; k < 16; k++)
                {
                    var why = FlatCase(rbIn, dIn, turn, k);
                    if (refused)
                        Assert.True(why?.Contains("a loft or a mezzanine") == true, $"bite {rbIn} in round, turn {turn}, arc's points {k}: {why ?? "walked round"}");
                    else
                        Assert.True(why is null, $"bite {rbIn} in round, turn {turn}, arc's points {k}: {why}");
                }

        // its round 6: that narrow bite under a deck whose front is a true arc bulging out of it (its ends delta below the
        // pedestal's edge, its top on it, shifted along it), its points as the add-in sends them (the polygon round it):
        // at the rim a tip joined to the bite was kept, but the piece past it, the bite's true top, touched only that tip
        // and was dropped (one step of joining), the bite read 23.992 in and walked round in 46 of 96. Joined through
        // any chain of pieces kept: refused, every one
        SurfaceRecord ArcFront(FakeFloor f, double z, bool up, double delta, double shift)
        {
            Xyz P(double x, double y) => f.Fake.Place(x, y, z);
            // the circle through (10, 7 - delta), (6, 7 - delta) and (8 + shift, 7)
            var (ax, ay, bx, by, qx, qy) = (10.0, 7 - delta, 6.0, 7 - delta, 8 + shift, 7.0);
            var dd = 2 * (ax * (by - qy) + bx * (qy - ay) + qx * (ay - by));
            var cx = ((ax * ax + ay * ay) * (by - qy) + (bx * bx + by * by) * (qy - ay) + (qx * qx + qy * qy) * (ay - by)) / dd;
            var cy = ((ax * ax + ay * ay) * (qx - bx) + (bx * bx + by * by) * (ax - qx) + (qx * qx + qy * qy) * (bx - ax)) / dd;
            var r = Math.Sqrt((ax - cx) * (ax - cx) + (ay - cy) * (ay - cy));
            var (a0, a1) = (Math.Atan2(ay - cy, ax - cx), Math.Atan2(by - cy, bx - cx));
            var sweep = a1 - a0;
            var step = Math.Min(2 * Math.Acos(Math.Max(-1, 1 - 1.0 / 192 / r)), 2 * Math.PI / 3);
            var n = (int)Math.Clamp(Math.Ceiling(sweep / step), 2, 512);
            var grow = 1 / Math.Cos(sweep / n / 2);
            var along = Enumerable.Range(1, n).Select(i => a0 + sweep * (i - 0.5) / n).Select(t => P(cx + r * grow * Math.Cos(t), cy + r * grow * Math.Sin(t))).ToList();
            List<LoopCurve> loop = [new(P(6, 3), true), new(P(10, 3), true), new(P(ax, ay), false, along), new(P(bx, by), true)];
            return new SurfaceRecord(true, f.Fake.Place(0, 0, up ? 1 : -1) - f.Fake.Place(0, 0, 0), [loop], loop.Select(c => c.Start).ToList());
        }
        foreach (var rbIn in new[] { 12.00025, 12.001 })
            foreach (var turn in new[] { 0.0, 0.19 })
                foreach (var delta in new[] { 0.002, 0.005, 0.02, 0.1 })
                    foreach (var shift in new[] { 0.0, 0.002, -0.004, 0.006 })
                    {
                        floor = new FakeFloor();
                        List<SurfaceRecord> arced = [ArcFront(floor, 8, true, delta, shift), ArcFront(floor, 7.5, false, delta, shift),
                                                     .. floor.Prism(Box(6, 3, 10, 7), 7.5, 8).Skip(2), Bitten(floor, 0, false, turn, rbIn / 12, 1)];
                        List<SurfaceRecord> arcedBand = [Bitten(floor, InteriorReader.Sixteenth, false, turn, rbIn / 12, 1),
                                                         Bitten(floor, RouteReader.Headroom, true, turn, rbIn / 12, 1)];
                        var why = Loft(floor, arced, arcedBand);
                        Assert.True(why?.Contains("a loft or a mezzanine") == true,
                                    $"bite {rbIn} in round, turn {turn}, front delta {delta} ft, shift {shift} ft: {why ?? "walked round"}");
                    }

        // review round 6: beside an arc what is set aside as a top's ring may hold up to 1/16 in of true open floor, so 1/8 in
        // is allowed there, as on main. A deck on a 4 ft square pedestal (floor to 7.5 ft) overhanging it by 23.88 and 23.95
        // in, the deck's far corner rounded (an arc sent with points, over the pedestal): refused. With no arc in the deck
        // or its footprint the overhang is read exactly and walked round
        SurfaceRecord Overhang(FakeFloor f, double z, bool up, double over, bool rounded)
        {
            Xyz P(double x, double y) => f.Fake.Place(x, y, z);
            const double rc = 0.5;
            var (x1, sweep) = (10 + over, Math.PI / 2);
            var step = Math.Min(2 * Math.Acos(1 - 1.0 / 192 / rc), 2 * Math.PI / 3);
            var n = (int)Math.Clamp(Math.Ceiling(sweep / step), 2, 512);
            var grow = 1 / Math.Cos(sweep / n / 2);
            // the corner's arc from (6, 3 + rc) round to (6 + rc, 3), its centre (6 + rc, 3 + rc), the polygon round it
            var corner = Enumerable.Range(1, n).Select(i => Math.PI + sweep * (i - 0.5) / n)
                                   .Select(t => P(6 + rc + rc * grow * Math.Cos(t), 3 + rc + rc * grow * Math.Sin(t))).ToList();
            List<LoopCurve> loop = rounded
                ? [new(P(6 + rc, 3), true), new(P(x1, 3), true), new(P(x1, 7), true), new(P(6, 7), true), new(P(6, 3 + rc), false, corner)]
                : [new(P(6, 3), true), new(P(x1, 3), true), new(P(x1, 7), true), new(P(6, 7), true)];
            return new SurfaceRecord(true, f.Fake.Place(0, 0, up ? 1 : -1) - f.Fake.Place(0, 0, 0), [loop], loop.Select(c => c.Start).ToList());
        }
        foreach (var overIn in new[] { 23.88, 23.95 })
            foreach (var rounded in new[] { true, false })
            {
                floor = new FakeFloor();
                List<SurfaceRecord> overhung = [Overhang(floor, 8, true, overIn / 12, rounded), Overhang(floor, 7.5, false, overIn / 12, rounded),
                                                .. floor.Prism(Box(6, 3, 10, 7), 0, 7.5)];
                var why = Loft(floor, overhung, [.. floor.Prism(Box(6, 3, 10, 7), InteriorReader.Sixteenth, RouteReader.Headroom)]);
                if (rounded)
                    Assert.True(why?.Contains("a loft or a mezzanine") == true, $"overhang {overIn} in beside an arc: {why ?? "walked round"}");
                else
                    Assert.True(why is null, $"overhang {overIn} in, no arc: {why}");
            }

        // its skeptic: a curved base wall 12 in thick (radii 7 and 8 ft, a quarter turn), floor to 7.5 ft, carrying a deck
        // 30 in wide out past its outer arc, 24.001 in of it truly over open floor. A probe in the arc's cap missed the
        // thin wall, read its outer arc as bending, the footprint 0.12 in out: walked round. Read by the loop's turn: refused
        SurfaceRecord Curved(FakeFloor f, double z, bool up)
        {
            const double cx = 2, cy = 6, R = 8, ri = 7, q = Math.PI / 4;
            Xyz At(double a, double rr) => f.Fake.Place(cx + rr * Math.Cos(a), cy + rr * Math.Sin(a), z);
            LoopCurve Arc(double a0, double a1, double rr, bool bulging)
            {
                var step = Math.Min(2 * Math.Acos(1 - 1.0 / 192 / rr), 2 * Math.PI / 3);
                var n = (int)Math.Clamp(Math.Ceiling(Math.Abs(a1 - a0) / step), 2, 512);
                var grow = 1 / Math.Cos(Math.Abs(a1 - a0) / n / 2);
                return new(At(a0, rr), false, bulging ? Enumerable.Range(1, n).Select(k => At(a0 + (a1 - a0) * (k - 0.5) / n, rr * grow)).ToList()
                                                      : Enumerable.Range(1, n - 1).Select(k => At(a0 + (a1 - a0) * k / n, rr)).ToList());
            }
            List<LoopCurve> loop = [Arc(-q, q, R, true), new(At(q, R), true), Arc(q, -q, ri, false), new(At(-q, ri), true)];
            return new SurfaceRecord(true, f.Fake.Place(0, 0, up ? 1 : -1) - f.Fake.Place(0, 0, 0), [loop], loop.Select(c => c.Start).ToList());
        }
        {
            floor = new FakeFloor();
            const double hw = 1.25;
            var xc = Math.Sqrt(64 - hw * hw);
            List<SurfaceRecord> curved = [.. floor.Prism(Box(2 + 7.2, 6 - hw, 2 + xc + 2 + 0.001 / 12, 6 + hw), 7.5, 8), Curved(floor, 0, false)];
            List<SurfaceRecord> curvedBand = [Curved(floor, InteriorReader.Sixteenth, false), Curved(floor, RouteReader.Headroom, true)];
            Assert.Contains("a loft or a mezzanine", Loft(floor, curved, curvedBand));
        }

        // its skeptic, again: a ring pedestal (4.7 ft out, a 4 ft hole) with a round island in its hole, one face, under a
        // deck 30 in wide from the centre out, the floor between the island and the hole's edge truly 24.001 in. The
        // island, held by two loops, was read as a hole, its arcs bending, its footprint 0.12 in out: walked round. A
        // loop held by an odd number of loops is a hole: refused
        SurfaceRecord Islanded(FakeFloor f, double z, bool up, double ri)
        {
            const double cx = 10, cy = 4.75;
            Xyz At(double a, double rr) => f.Fake.Place(cx + rr * Math.Cos(a), cy + rr * Math.Sin(a), z);
            LoopCurve Arc(double a0, double a1, double rr, bool bulging)
            {
                var step = Math.Min(2 * Math.Acos(1 - 1.0 / 192 / rr), 2 * Math.PI / 3);
                var n = (int)Math.Clamp(Math.Ceiling(Math.Abs(a1 - a0) / step), 2, 512);
                var grow = 1 / Math.Cos(Math.Abs(a1 - a0) / n / 2);
                return new(At(a0, rr), false, bulging ? Enumerable.Range(1, n).Select(k => At(a0 + (a1 - a0) * (k - 0.5) / n, rr * grow)).ToList()
                                                      : Enumerable.Range(1, n - 1).Select(k => At(a0 + (a1 - a0) * k / n, rr)).ToList());
            }
            List<LoopCurve> outer = [Arc(0, Math.PI, 4.7, true), Arc(Math.PI, 2 * Math.PI, 4.7, true)];
            List<LoopCurve> hole = [Arc(0, -Math.PI, 4, false), Arc(-Math.PI, -2 * Math.PI, 4, false)];
            List<LoopCurve> island = [Arc(0.3, 0.3 + Math.PI, ri, true), Arc(0.3 + Math.PI, 0.3 + 2 * Math.PI, ri, true)];
            return new SurfaceRecord(true, f.Fake.Place(0, 0, up ? 1 : -1) - f.Fake.Place(0, 0, 0), [outer, hole, island],
                                     [.. outer.Select(c => c.Start), .. hole.Select(c => c.Start), .. island.Select(c => c.Start)]);
        }
        {
            floor = new FakeFloor();
            const double hw = 1.25;
            var ri = Math.Sqrt(Math.Pow(4 - 2 - 0.001 / 12, 2) + hw * hw);
            List<SurfaceRecord> islanded = [.. floor.Prism(Box(10, 4.75 - hw, 14.5, 4.75 + hw), 7.5, 8), Islanded(floor, 0, false, ri)];
            List<SurfaceRecord> islandedBand = [Islanded(floor, InteriorReader.Sixteenth, false, ri), Islanded(floor, RouteReader.Headroom, true, ri)];
            // (the reader refuses a face with a hole 24 in across before it asks: the loft check asked directly, as the
            // notch's below, so its own reading of the island is pinned)
            var e = new NearbyElement("islanded", "OST_GenericModel", "Ring", Faces: islanded) { Banded = islandedBand };
            Assert.Contains("a loft or a mezzanine", RouteReader.StandingProblem(floor.Model(), e, 0, [new(0, 0), new(20, 0), new(20, 9.5), new(0, 9.5)], new P2(0, 0)));
        }

        // its round 2: a tall cabinet (its body 4 by 2 ft, floor to 6 ft) whose top overhangs one side by 12 in, Revit's
        // cut moving its band's corners in by 1e-7 ft: the slivers that leaves along its body, joined to the overhang, read
        // it 3 ft deep and refused it. Only open floor thicker than that noise joins: walked round (12 in over open floor)
        {
            floor = new FakeFloor();
            const double j = 1e-7;
            List<SurfaceRecord> tall = [.. floor.Prism(Box(12, 1, 16, 3), 0, 6), .. floor.Prism(Box(12, 1, 16, 4), 6, 6.1)];
            List<SurfaceRecord> tallBand = [.. floor.Prism([(12 + j, 1 + j), (16 - j, 1 + j), (16 - j, 3 - j), (12 + j, 3 - j)], InteriorReader.Sixteenth, 6),
                                            .. floor.Prism(Box(12, 1, 16, 4), 6, 6.1)];
            Assert.Null(Loft(floor, tall, tallBand));
        }

        // round 4: a round column 30 in across, floor to 7 ft, its top one face with a bracket shelf 22 in wide reaching 16
        // in past the circle (truly 22 by 20.8 in open): the ring of tips round its top, joined to the shelf, read it 24.4 in
        // and refused it. A ring hugging the top's own arcs is never joined: walked round
        {
            floor = new FakeFloor();
            const double ccx = 14, ccy = 5, cr = 1.25, halfw = 11.0 / 12, proj = 16.0 / 12;
            var ya = Math.Sqrt(cr * cr - halfw * halfw);
            var (ta, tb) = (Math.Atan2(ya, halfw), Math.PI - Math.Atan2(ya, halfw));
            Xyz At(double a, double rr, double z) => floor.Fake.Place(ccx + rr * Math.Cos(a), ccy + rr * Math.Sin(a), z);
            var sweep = ta + 2 * Math.PI - tb;
            var step = Math.Min(2 * Math.Acos(1 - 1.0 / 192 / cr), 2 * Math.PI / 3);
            var n = (int)Math.Clamp(Math.Ceiling(sweep / step), 2, 512);
            var grow = 1 / Math.Cos(sweep / n / 2);
            List<LoopCurve> capLoop = [new(At(tb, cr, 7), false, Enumerable.Range(1, n).Select(k => At(tb + sweep * (k - 0.5) / n, cr * grow, 7)).ToList()),
                                       new(floor.Fake.Place(ccx + halfw, ccy + ya, 7), true), new(floor.Fake.Place(ccx + halfw, ccy + cr + proj, 7), true),
                                       new(floor.Fake.Place(ccx - halfw, ccy + cr + proj, 7), true)];
            var capped = new SurfaceRecord(true, floor.Fake.Place(0, 0, 1) - floor.Fake.Place(0, 0, 0), [capLoop], capLoop.Select(c => c.Start).ToList());
            var ring = Ring(ccx, ccy, cr, cr, 128);
            List<SurfaceRecord> column = [capped, Disc(floor, ccx, ccy, cr, 0, 0, false), Side(floor, ring, 0, 7)];
            List<SurfaceRecord> columnBand = [Disc(floor, ccx, ccy, cr, InteriorReader.Sixteenth, 0.3, false), Disc(floor, ccx, ccy, cr, RouteReader.Headroom, 0.3, true),
                                              Side(floor, ring, InteriorReader.Sixteenth, RouteReader.Headroom)];
            Assert.Null(Loft(floor, column, columnBand));
        }

        // its skeptic: a pedestal 10 by 4 ft whose edge has a shallow V notch (its sides 75 degrees from upright) with a
        // 1 in fillet at its tip (an arc bending into the material, one point along it), 12.01 in deep, under a deck that
        // overhangs that edge by 12 in: 24.01 in of open floor deep, all of it in survey coordinates (875,000 ft out,
        // shared: the reader's own). The fillet's centre worked from absolute coordinates was lost by up to 0.5 in, and at
        // (874996.45, -12381.999) the notch read 23.993 in, walked round; worked from the arc's start: refused
        foreach (var (ox, oy) in new[] { (874996.4524193425, -12381.99856068564), (875003.1886192448, -12347.788255060857) })
        {
            floor = new FakeFloor();
            SurfaceRecord Notched(double z, bool up)
            {
                Xyz P(double x, double y) => floor.Fake.Place(ox + x, oy + y, z);
                const double rf = 1.0 / 12;
                var bottom = 5 - 12.01 / 12;
                var (ccx, ccy) = (10.0, bottom + rf);
                (double X, double Y) T(double deg) => (ccx + rf * Math.Cos(deg * Math.PI / 180), ccy + rf * Math.Sin(deg * Math.PI / 180));
                var (tr, tl, b0) = (T(-75), T(-105), T(-90));
                var tan75 = Math.Tan(75 * Math.PI / 180);
                var (xr, xl) = (tr.X + (5 - tr.Y) * tan75, tl.X - (5 - tl.Y) * tan75);
                List<LoopCurve> loop = [new(P(5, 1), true), new(P(15, 1), true), new(P(15, 5), true), new(P(xr, 5), true),
                                        new(P(tr.X, tr.Y), false, [P(b0.X, b0.Y)]), new(P(tl.X, tl.Y), true), new(P(xl, 5), true), new(P(5, 5), true)];
                return new SurfaceRecord(true, floor.Fake.Place(0, 0, up ? 1 : -1) - floor.Fake.Place(0, 0, 0), [loop], loop.Select(c => c.Start).ToList());
            }
            List<SurfaceRecord> notched = [.. floor.Prism(Box(ox + 5, oy + 1, ox + 15, oy + 6), 7.5, 8), Notched(0, false)];
            List<SurfaceRecord> notchedBand = [Notched(InteriorReader.Sixteenth, false), Notched(RouteReader.Headroom, true)];
            var e = new NearbyElement("notched", "OST_GenericModel", "Notched", Faces: notched) { Banded = notchedBand };
            Assert.Contains("a loft or a mezzanine", RouteReader.StandingProblem(floor.Model(), e, 0, [new(0, 0), new(20, 0), new(20, 9.5), new(0, 9.5)], new P2(ox, oy)));
        }
    }

    /// <summary>A shelving unit over this plan rectangle: four posts from the floor to 6.5 ft and shelves at 3 in, 2 ft, 4 ft
    /// and 6 ft (each an inch thick), as Revit's cut to the band gives it.</summary>
    private static NearbyElement ShelvingAt(FakeFloor floor, string id, double x0, double y0, double x1, double y1)
    {
        List<SurfaceRecord> banded = [];
        foreach (var z in new[] { 0.25, 2.0, 4.0, 6.0 })
            banded.AddRange(floor.Prism([(x0, y0), (x1, y0), (x1, y1), (x0, y1)], z, z + 1.0 / 12));
        foreach (var (x, y) in new[] { (x0, y0), (x1 - 0.1, y0), (x1 - 0.1, y1 - 0.1), (x0, y1 - 0.1) })
            banded.AddRange(floor.Prism([(x, y), (x + 0.1, y), (x + 0.1, y + 0.1), (x, y + 0.1)], InteriorReader.Sixteenth, 6.5));
        return new NearbyElement(id, "OST_GenericModel", "Global Industrial-Shelving", Faces: banded) { Banded = banded };
    }

    [Fact]
    public void Shelving_units_side_by_side_are_walked_round_never_joined_as_a_surface()
    {
        // #505 review round 3: the joined test counted shelving's shelves as tops, though each is covered by the shelf
        // over it (the platform test's covering rule): two 18 in deep units back to back, or in an L, joined into "a
        // surface a person may stand on" and the room's floor was left out (Europa's cold rooms, again). Shelves under
        // shelving's own shelves are no tops in either reader. Fails if the joined test counts covered tops again
        foreach (var (name, a, b) in new[]
                 {
                     ("end to end", (8.0, 1.0, 12.0, 2.5), (12.0, 1.0, 16.0, 2.5)),
                     ("back to back", (12.0, 1.0, 16.0, 2.5), (12.0, 2.5, 16.0, 4.0)),
                     ("in an L", (12.0, 1.0, 16.0, 2.5), (16.0, 1.0, 17.5, 5.0)),
                 })
        {
            var floor = new FakeFloor();
            With(ShelvingAt(floor, "shelf-1", a.Item1, a.Item2, a.Item3, a.Item4), floor);
            With(ShelvingAt(floor, "shelf-2", b.Item1, b.Item2, b.Item3, b.Item4), floor);
            var read = InteriorReader.Read(floor.Model());
            Assert.NotNull(Room(read, "A")["floor"]);
            Assert.Null(FakeFloor.Note(read, "A", "floor"));
            Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
            var outlines = Room(read, "A")["obstructions"]!.AsArray()
                .Select(o => o!["outline"]!.AsArray().Select(q => new P2(q![0]!.GetValue<double>(), q[1]!.GetValue<double>())).ToList()).ToList();
            foreach (var (x0, y0, x1, y1) in new[] { a, b })
                Assert.Contains(outlines, o => Math.Abs(PlanGeometry.Area(o) - (x1 - x0) * (y1 - y0)) < 1e-9);
        }
    }

    /// <summary>A round rod 1 in across along x from <paramref name="x0"/> to <paramref name="x1"/>, its axis at
    /// (<paramref name="y"/>, <paramref name="z"/>): one curved face (a tube of 8 sides, as Revit's triangles give it).</summary>
    private static SurfaceRecord Rod(FakeFloor floor, double x0, double x1, double y, double z)
    {
        const double r = 0.5 / 12;
        var ring = Enumerable.Range(0, 8).Select(k => (Y: y + r * Math.Cos(k * Math.PI / 4), Z: z + r * Math.Sin(k * Math.PI / 4))).ToList();
        var tris = new List<Xyz[]>();
        for (var k = 0; k < 8; k++)
        {
            var (a, b) = (ring[k], ring[(k + 1) % 8]);
            tris.Add([floor.Fake.Place(x0, a.Y, a.Z), floor.Fake.Place(x1, a.Y, a.Z), floor.Fake.Place(x1, b.Y, b.Z)]);
            tris.Add([floor.Fake.Place(x0, a.Y, a.Z), floor.Fake.Place(x1, b.Y, b.Z), floor.Fake.Place(x0, b.Y, b.Z)]);
        }
        return new SurfaceRecord(false, floor.Fake.Place(0, 0, 0) - floor.Fake.Place(0, 0, 0), [], tris.SelectMany(t => t).Distinct().ToList(), tris);
    }

    /// <summary>A wire-shelving unit as a generic model over this plan rectangle: four posts from the floor to 6.5 ft, flat
    /// boards (an inch thick) at these heights, and at those, shelves of four round rods along its length.</summary>
    private static NearbyElement WireShelving(FakeFloor floor, string id, double x0, double y0, double x1, double y1, double[] boards, double[] rods)
    {
        List<SurfaceRecord> banded = [];
        foreach (var z in boards)
            banded.AddRange(floor.Prism([(x0, y0), (x1, y0), (x1, y1), (x0, y1)], z, z + 1.0 / 12));
        foreach (var z in rods)
            foreach (var y in new[] { y0 + 0.1, y0 + (y1 - y0) / 3, y0 + 2 * (y1 - y0) / 3, y1 - 0.1 })
                banded.Add(Rod(floor, x0, x1, y, z));
        foreach (var (x, y) in new[] { (x0, y0), (x1 - 0.1, y0), (x1 - 0.1, y1 - 0.1), (x0, y1 - 0.1) })
            banded.AddRange(floor.Prism([(x, y), (x + 0.1, y), (x + 0.1, y + 0.1), (x, y + 0.1)], InteriorReader.Sixteenth, 6.5));
        return new NearbyElement(id, "OST_GenericModel", "Wire shelving", Faces: banded) { Banded = banded };
    }

    [Fact]
    public void Round_rods_under_shelvings_own_boards_are_no_tops_and_bare_rods_read_as_boards_would()
    {
        // #505 review round 5: the joined test read every low curved face's whole hull (RouteReader.CurvedTops), with no
        // cover rule, so two wire-shelving units 18 by 48 in, 12 in apart, whose round-rod shelves (1 and 3 ft) each sit
        // under a board of the unit (2 and 4 ft) joined into "a surface a person may stand on" and the room's floor was
        // left out. A curved top is now less what a flat face of the element covers, as a flat top is (Uncovered): the
        // floor is kept. Fails if curved tops are joined uncovered again
        var floor = new FakeFloor();
        With(WireShelving(floor, "wire-1", 12, 1, 16, 2.5, [2, 4, 6], [1, 3]), floor);
        With(WireShelving(floor, "wire-2", 12, 3.5, 16, 5, [2, 4, 6], [1, 3]), floor);
        var read = InteriorReader.Read(floor.Model());
        Assert.NotNull(Room(read, "A")["floor"]);
        Assert.Null(FakeFloor.Note(read, "A", "floor"));

        // and rods with nothing of the unit within 24 in over them (rods at 1 and 2.5 ft, its top at 6 ft) are read as
        // boards there would be: a shelf 2.5 ft up with 3.5 ft clear over it, 12 in from the next unit's, joins into
        // 48 by 48 in (the flat rule since round 2), so the floor is left out for both. Fails if rods are skipped
        // wholesale (a deck of round slats would then be walked round)
        foreach (var (boards, rods) in new[] { (new double[] { 6 }, new double[] { 1, 2.5 }), (new double[] { 1, 2.5, 6 }, new double[0]) })
        {
            floor = new FakeFloor();
            With(WireShelving(floor, "wire-1", 12, 1, 16, 2.5, boards, rods), floor);
            With(WireShelving(floor, "wire-2", 12, 3.5, 16, 5, boards, rods), floor);
            read = InteriorReader.Read(floor.Model());
            Assert.Null(Room(read, "A")["floor"]);
            Assert.Contains("a surface a person may stand on", FakeFloor.Note(read, "A", "floor"));
        }
    }
}
