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
        // a sleeping room: its floor area would count the shelving's (the house's reading, as before)
        var floor = With(Shelving(new FakeFloor()));
        floor.SetMark("A", Marks.SleepingRoom, new(true, 1));
        var read = InteriorReader.Read(floor.Model());
        Assert.Null(Room(read, "A")["floor"]);
        Assert.Contains("something stands inside its outline", FakeFloor.Note(read, "A", "floor"));

        // a slab standing in the room (a raised floor, a landing, a stage drawn as a floor): people stand on it, so its
        // floor is never walked round as an obstruction; the room isn't read, and why says so
        foreach (var category in new[] { "OST_Floors", "OST_StructuralFoundation", "OST_Ramps", "OST_Stairs" })
        {
            floor = new FakeFloor();
            With(new NearbyElement("slab-x", category, "Platform", Faces: floor.Prism([(12, 1), (18, 1), (18, 6), (12, 6)], 0, 1.5)), floor);
            read = InteriorReader.Read(floor.Model());
            Assert.Null(Room(read, "A")["floor"]);
            Assert.Contains("people may stand on", FakeFloor.Note(read, "A", "floor"));
        }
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
        // the same box with a shelf over it at 4.5 ft (covering its whole top): no one stands on it, walked round
        floor = new FakeFloor();
        List<SurfaceRecord> covered = [.. floor.Prism([(12, 1), (16, 1), (16, 5), (12, 5)], InteriorReader.Sixteenth, 1.5),
                                       .. floor.Prism([(12, 1), (16, 1), (16, 5), (12, 5)], 4.5, 4.6)];
        With(new NearbyElement("stage", "OST_GenericModel", "Box", Faces: covered) { Banded = covered }, floor);
        Assert.NotNull(Room(InteriorReader.Read(floor.Model()), "A")["obstructions"]);
        // a shelf over only half of it: the other half (4 by 2 ft) is still a platform
        floor = new FakeFloor();
        List<SurfaceRecord> half = [.. floor.Prism([(12, 1), (16, 1), (16, 5), (12, 5)], InteriorReader.Sixteenth, 1.5),
                                    .. floor.Prism([(12, 1), (16, 1), (16, 3), (12, 3)], 4.5, 4.6)];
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

        // hung off the floor (3 to 5 ft up, a wall-hung shelf drawn as a generic model): a person may be under it, so
        // where it stands isn't read (an unknown height blocks)
        floor = new FakeFloor();
        With(new NearbyElement("hung", "OST_GenericModel", "Wall shelf", Faces: floor.Prism([(12, 1), (16, 1), (16, 3), (12, 3)], 3, 5)), floor);
        read = InteriorReader.Read(floor.Model());
        Assert.Null(Room(read, "A")["obstructions"]);
        Assert.Contains("stands off its floor", FakeFloor.Note(read, "A", "obstructions"));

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
}
