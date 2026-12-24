using Xunit;
using System.Text.Json.Nodes;
using Gordium.Revit.Reading;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Table 601's walls and floors in the description (Chapters 5 and 6's B4): a wall's rating is the one read the
/// doors' host walls use (<see cref="InteriorRecords.WallRatings"/>), never read twice; its Function, Structural Usage and
/// level beside it; the floors' ratings and levels. Nothing sent where any of them wasn't read.</summary>
public class FireRatingsTests
{
    private static InteriorRecords Records() => new()
    {
        WallRatings = new Dictionary<string, WallRating>(StringComparer.Ordinal)
        {
            ["w-b"] = new("2 hr", Curtain: false),
            ["w-a"] = new(null, Curtain: false),
            ["w-c"] = new(null, Curtain: true),
        },
        WallElements = new Dictionary<string, WallElement>(StringComparer.Ordinal)
        {
            ["w-a"] = new(Exterior: false, Bearing: true, LevelId: "L1"),
            ["w-b"] = new(Exterior: true, Bearing: null, LevelId: "L1"),
            ["w-c"] = new(Exterior: true, Bearing: false, LevelId: "L2"),
        },
        FloorElements = [new("f-2", "1 hr", "L2"), new("f-1", null, "L1")],
        OtherWallsAndFloors = 0,
    };

    private static RevitModel Model(InteriorRecords records, IReadOnlyList<WorksetRecord>? worksets = null) =>
        new() { Document = "t.rvt", Marked = [], Interior = records, UserWorksets = worksets ?? [] };

    [Fact]
    public void Each_wall_carries_the_rating_its_door_reading_uses_and_each_floor_its_own()
    {
        var got = FireRatings.OfRecords(Records())!;
        Assert.Equal(
            """{"walls":[{"id":"w-a","fire_rating":null,"curtain":false,"exterior":false,"bearing":true,"on_outline":null,"level":"L1","type":null},""" +
            """{"id":"w-b","fire_rating":"2 hr","curtain":false,"exterior":true,"bearing":null,"on_outline":null,"level":"L1","type":null},""" +
            """{"id":"w-c","fire_rating":null,"curtain":true,"exterior":true,"bearing":false,"on_outline":null,"level":"L2","type":null}],""" +
            "\"floors\":[{\"id\":\"f-1\",\"fire_rating\":null,\"level\":\"L1\",\"faces\":null,\"type\":null}," +
            """{"id":"f-2","fire_rating":"1 hr","level":"L2","faces":null,"type":null}]}""",
            got.ToJsonString());
        // the same text the doors' host-wall rating reads (InteriorReader: records.WallRatings[host].FireRating)
        var records = Records();
        foreach (var w in got["walls"]!.AsArray())
            Assert.Equal(records.WallRatings![w!["id"]!.GetValue<string>()].FireRating, w["fire_rating"]?.GetValue<string>());
    }

    [Fact]
    public void Nothing_is_sent_where_the_walls_ratings_their_functions_or_the_floors_werent_read()
    {
        Assert.Null(FireRatings.OfRecords(null));
        Assert.Null(FireRatings.OfRecords(Records() with { WallRatings = null }));
        Assert.Null(FireRatings.OfRecords(Records() with { WallElements = null }));
        Assert.Null(FireRatings.OfRecords(Records() with { FloorElements = null }));
    }

    [Fact]
    public void Nothing_is_sent_where_a_link_a_closed_workset_or_an_in_place_wall_may_hold_another_wall()
    {
        // review round 1 of B4: every wall and floor must be read for a pass to rest on them
        Assert.NotNull(FireRatings.Of(Model(Records())));
        Assert.Empty(FireRatings.NotRead(Model(Records())));
        Assert.Null(FireRatings.Of(Model(Records() with { OtherWallsAndFloors = 2 })));
        Assert.Null(FireRatings.Of(Model(Records() with { OtherWallsAndFloors = null })));
        Assert.Contains("in-place", FireRatings.NotRead(Model(Records() with { OtherWallsAndFloors = 2 }))[0], StringComparison.Ordinal);
        Assert.Null(FireRatings.Of(Model(Records(), [new WorksetRecord("1", "Structure", IsOpen: false)])));
        Assert.NotNull(FireRatings.Of(Model(Records(), [new WorksetRecord("1", "Structure", IsOpen: true)])));
    }

    [Fact]
    public void Each_wall_says_whether_it_bounds_the_buildings_outline_where_its_levels_outline_was_read()
    {
        // review round 2 of B4: a Function label is trusted only where the outline Revit's rooms give agrees with it
        var o = new Xyz(0, 0, 0);
        var gross = new Dictionary<string, GrossArea>(StringComparer.Ordinal)
        {
            ["L1"] = new([[new BoundarySegmentRecord(o, o, true, "w-b"), new BoundarySegmentRecord(o, o, true, null)]],
                         new Dictionary<string, double>()),
            ["L2"] = new(null, new Dictionary<string, double>(), Why: "the ring Room isn't enclosed"),
        };
        var walls = FireRatings.OfRecords(Records() with { GrossAreas = gross })!["walls"]!.AsArray()
            .ToDictionary(w => w!["id"]!.GetValue<string>(), w => w!["on_outline"]?.GetValue<bool>());
        Assert.True(walls["w-b"]);           // on L1's outline
        Assert.False(walls["w-a"]);          // on L1, whose outline was read, and not on it
        Assert.Null(walls["w-c"]);           // L2's outline wasn't read: where it stands isn't known
    }

    [Fact]
    public void A_wall_or_floor_demolished_or_in_an_option_not_checked_is_left_out()
    {
        // review round 3 of B4: never a fail on what isn't in the design, nor a story's floor that was taken out
        var records = Records() with
        {
            WallElements = new Dictionary<string, WallElement>(StringComparer.Ordinal)
            {
                ["w-a"] = new(Exterior: false, Bearing: true, LevelId: "L1", PhaseDemolished: "new"),
                ["w-b"] = new(Exterior: true, Bearing: null, LevelId: "L1", DesignOption: "w2"),
                ["w-c"] = new(Exterior: true, Bearing: false, LevelId: "L2", DesignOption: "w1"),
            },
            FloorElements = [new("f-2", "1 hr", "L2", PhaseDemolished: "new"), new("f-1", null, "L1")],
        };
        var model = Model(records) with
        {
            Phases = ["existing", "new"],
            OptionSets = [new("wing", "Wing", [new("w1", "Narrow", true), new("w2", "Wide", false)])],
        };
        var got = FireRatings.Of(model)!;
        Assert.Equal(["w-c"], got["walls"]!.AsArray().Select(w => w!["id"]!.GetValue<string>()));
        Assert.Equal(["f-1"], got["floors"]!.AsArray().Select(f => f!["id"]!.GetValue<string>()));
        // without the model (the records alone), nothing is left out
        Assert.Equal(3, FireRatings.OfRecords(records)!["walls"]!.AsArray().Count);
    }

    [Fact]
    public void Each_floor_sends_its_faces_and_type_and_the_roofs_levels_and_the_tall_generic_models_are_sent()
    {
        // the Stack B eval: a story passes only where its rated floors cover its gross area and no roof sits below the
        // top story (P0), and no row passes on every wall while a tall Generic Model or Mass may be a bearing wall
        var records = Records() with
        {
            FloorElements = [new("f-1", "1 hr", "L1", Faces: [[[new Xyz(0, 0, 10), new Xyz(10, 0, 10), new Xyz(10, 10, 10)]]],
                                 TypeName: "Slab 6in")],
            RoofElements = [new OtherElement("r-2", "L2", FireRating: "1 hr", TypeName: "Roof 1hr",
                                             Faces: [[[new Xyz(0, 0, 30), new Xyz(10, 0, 30), new Xyz(10, 10, 31)]]]),
                            new OtherElement("r-1", "L1", PhaseDemolished: "new")],
            TallGenericOrMass = [new OtherElement("g-1", "L1"), new OtherElement("g-2", "L1", DesignOption: "w2")],
            OtherRoofs = 2,
        };
        var got = FireRatings.OfRecords(records)!;
        // GOD-100: each roof's type's Gordium: Roof fire rating, type and top faces (in plan), and the roofs that aren't
        // Revit roofs, counted; a blank rating is sent as null, never 0
        Assert.Equal("1 hr", got["roofs"]![1]!["fire_rating"]!.GetValue<string>());
        Assert.Equal("Roof 1hr", got["roofs"]![1]!["type"]!.GetValue<string>());
        Assert.Equal("[[[[0,0],[10,0],[10,10]]]]", got["roofs"]![1]!["faces"]!.ToJsonString());
        Assert.Null(got["roofs"]![0]!["fire_rating"]);
        Assert.Null(got["roofs"]![0]!["faces"]);
        Assert.Equal(2, got["roofs_other"]!.GetValue<int>());
        Assert.False(FireRatings.OfRecords(Records() with { RoofElements = [] })!.ContainsKey("roofs_other"));
        Assert.Equal("[[[[0,0],[10,0],[10,10]]]]", got["floors"]![0]!["faces"]!.ToJsonString());
        Assert.Equal("Slab 6in", got["floors"]![0]!["type"]!.GetValue<string>());
        Assert.Equal(["r-1", "r-2"], got["roofs"]!.AsArray().Select(r => r!["id"]!.GetValue<string>()));
        Assert.Equal("L2", got["roofs"]![1]!["level"]!.GetValue<string>());
        Assert.Equal("[\"g-1\",\"g-2\"]", got["generic_or_mass"]!.ToJsonString());
        // with the model, those not in the design checked are left out
        var model = Model(records) with
        {
            Phases = ["existing", "new"],
            OptionSets = [new("wing", "Wing", [new("w1", "Narrow", true), new("w2", "Wide", false)])],
            InternalToShared = Transform3.TurnThenMove(Math.PI / 2, new Xyz(100, 200, 5)),
        };
        var inDesign = FireRatings.Of(model)!;
        // the faces in shared coordinates, as story_outlines are (review round 2 of the fixes): each point through the
        // model's InternalToShared, never internal
        var shared = new[] { new Xyz(0, 0, 10), new Xyz(10, 0, 10), new Xyz(10, 10, 10) }
            .Select(model.InternalToShared.Apply).ToList();
        var loop = inDesign["floors"]![0]!["faces"]![0]![0]!.AsArray();
        Assert.Equal(shared.Count, loop.Count);
        for (var i = 0; i < shared.Count; i++)
        {
            Assert.Equal(shared[i].X, loop[i]![0]!.GetValue<double>(), 9);
            Assert.Equal(shared[i].Y, loop[i]![1]!.GetValue<double>(), 9);
        }
        Assert.Equal(100.0, loop[1]![0]!.GetValue<double>(), 9);     // (10, 0) turned a quarter, then moved: (100, 210)
        Assert.Equal(210.0, loop[1]![1]!.GetValue<double>(), 9);
        Assert.NotEqual(got["floors"]![0]!["faces"]!.ToJsonString(), inDesign["floors"]![0]!["faces"]!.ToJsonString());
        Assert.Equal(["r-2"], inDesign["roofs"]!.AsArray().Select(r => r!["id"]!.GetValue<string>()));
        Assert.Equal("[\"g-1\"]", inDesign["generic_or_mass"]!.ToJsonString());
        // not read: neither key is sent (the checker then passes neither the floors nor a row on every wall)
        var none = FireRatings.OfRecords(Records())!;
        Assert.False(none.ContainsKey("roofs"));
        Assert.False(none.ContainsKey("generic_or_mass"));
        // a wall's type name
        var named = Records() with
        {
            WallElements = new Dictionary<string, WallElement>(StringComparer.Ordinal)
            {
                ["w-a"] = new(Exterior: false, Bearing: true, LevelId: "L1", TypeName: "Interior 4in"),
            },
        };
        Assert.Equal("Interior 4in", FireRatings.OfRecords(named)!["walls"]!.AsArray()
            .Single(w => w!["id"]!.GetValue<string>() == "w-a")!["type"]!.GetValue<string>());
    }
}
