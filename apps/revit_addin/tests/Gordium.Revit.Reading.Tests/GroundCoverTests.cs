using System.Text.Json.Nodes;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary><see cref="GroundCover"/>'s margins, each deciding a small case on its own (review round 2: in the
/// reader's tests neither margin decided any).</summary>
public sealed class GroundCoverTests
{
    private static JsonObject Face(double x0, double y0, double x1, double y1, double z = 0) => new()
    {
        ["points"] = new JsonArray(new JsonArray(x0, y0, z), new JsonArray(x1, y0, z), new JsonArray(x1, y1, z), new JsonArray(x0, y1, z)),
    };

    private static List<(double X, double Y)> Ring(double x1, double y1) => [(0, 0), (x1, 0), (x1, y1), (0, y1)];

    [Fact]
    public void A_ground_drawn_just_short_of_the_lot_lines_covers_the_lot()
    {
        // 0.9 ft short of every line of a 10 ft lot: inside the 1 ft margin it covers all 64 samples needed; without
        // the margin it would cover 64 of 100
        Assert.True(GroundCover.Covers([Face(0.9, 0.9, 9.1, 9.1)], [], Ring(10, 10)));
        Assert.False(GroundCover.Covers([Face(2.1, 2.1, 7.9, 7.9)], [], Ring(10, 10)));
    }

    [Fact]
    public void A_ground_cut_back_from_the_house_covers_the_lot()
    {
        // a 4 ft house on a 14 ft lot, the ground cut 0.9 ft back from its walls: the 20 samples of that ring are
        // within the house's margin, so not needed; without it they'd be 20 of 128 uncovered
        JsonObject[] ground = [Face(-5, -5, 19, 4.1), Face(-5, 9.9, 19, 19), Face(-5, 4.1, 4.1, 9.9), Face(9.9, 4.1, 19, 9.9)];
        var house = new JsonObject { ["faces"] = new JsonArray(Face(5, 5, 9, 9), Face(5, 5, 9, 9, 10)) };
        Assert.True(GroundCover.Covers(ground, [house], Ring(14, 14)));
        JsonObject[] cutWide = [Face(-5, -5, 19, 3.1), Face(-5, 10.9, 19, 19), Face(-5, 3.1, 3.1, 10.9), Face(10.9, 3.1, 19, 10.9)];
        Assert.False(GroundCover.Covers(cutWide, [house], Ring(14, 14)));
    }
}
