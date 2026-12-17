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
            """{"walls":[{"id":"w-a","fire_rating":null,"curtain":false,"exterior":false,"bearing":true,"on_outline":null,"level":"L1"},""" +
            """{"id":"w-b","fire_rating":"2 hr","curtain":false,"exterior":true,"bearing":null,"on_outline":null,"level":"L1"},""" +
            """{"id":"w-c","fire_rating":null,"curtain":true,"exterior":true,"bearing":false,"on_outline":null,"level":"L2"}],""" +
            "\"floors\":[{\"id\":\"f-1\",\"fire_rating\":null,\"level\":\"L1\"},{\"id\":\"f-2\",\"fire_rating\":\"1 hr\",\"level\":\"L2\"}]}",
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
}
