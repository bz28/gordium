using System.Text.Json.Nodes;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>A face's loops as the regions they bound (the loops sweep, after PR #337): Revit gives a face cut in two (a
/// counter's top by a gap, a bulkhead's underside, a wall's face by a door) as one face of two outlines, neither
/// within the other. Every reader measuring a face's area now takes each region, less its holes, never the largest loop
/// alone (the smaller one was lost: a lower ceiling, an overhead piece, a floor top, a step on a landing unread).</summary>
public sealed class LoopRegionsTests
{
    private static List<P2> Sq(double x0, double y0, double x1, double y1) => [new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1)];

    [Fact]
    public void Each_outline_not_within_another_is_its_own_region()
    {
        // two pieces apart: two regions, the larger first
        var two = PlanGeometry.Regions([Sq(0, 0, 4, 4), Sq(6, 0, 7, 1)]);
        Assert.Equal(2, two.Count);
        Assert.Equal(16, PlanGeometry.Area(two[0].Outer), 9);
        Assert.Equal(1, PlanGeometry.Area(two[1].Outer), 9);
        // an outline with a hole, and an island in the hole: two regions, the hole the outline's
        var island = PlanGeometry.Regions([Sq(0, 0, 10, 10), Sq(2, 2, 8, 8), Sq(4, 4, 6, 6)]);
        Assert.Equal(2, island.Count);
        Assert.Single(island[0].Holes);
        Assert.Empty(island[1].Holes);
        // a loop given twice is one
        Assert.Single(PlanGeometry.Regions([Sq(0, 0, 2, 1), Sq(0, 0, 2, 1)]));
    }

    [Fact]
    public void Where_an_area_meets_a_face_is_every_region_less_its_holes()
    {
        // only the smaller piece is over the area: its part, never nothing
        var over = PlanGeometry.Over(Sq(5.5, -1, 8, 2), [Sq(0, 0, 4, 4), Sq(6, 0, 7, 1)])!;
        Assert.Equal(1, over.Sum(PlanGeometry.Area), 9);
        // over a hole: nothing
        Assert.Equal(0, PlanGeometry.Over(Sq(3, 3, 7, 7), [Sq(0, 0, 10, 10), Sq(2, 2, 8, 8)])!.Sum(PlanGeometry.Area), 9);
    }

    [Fact]
    public void A_ceiling_given_as_one_face_of_two_outlines_is_read_where_the_smaller_is_over_the_room()
    {
        // a soffit's underside 7 ft up, one face of two outlines: the larger beside office A (x 22 to 38, y 1 to 9), the
        // smaller over it (x 5 to 8, y 2 to 4): its 7 ft piece is the room's lowest ceiling (it was beside it, unread)
        var floor = new FakeFloor();
        List<(double X, double Y)> beside = [(22, 1), (22, 9), (38, 9), (38, 1)], over = [(5, 2), (5, 4), (8, 4), (8, 2)];
        LoopCurve L((double X, double Y) q) => new(floor.Fake.Place(q.X, q.Y, 7), true);
        var under = new SurfaceRecord(true, floor.Fake.Place(0, 0, -1) - floor.Fake.Place(0, 0, 0),
            [beside.Select(L).ToList(), over.Select(L).ToList()],
            [.. beside.Select(q => floor.Fake.Place(q.X, q.Y, 7)), .. over.Select(q => floor.Fake.Place(q.X, q.Y, 7))]);
        floor.AddOver("A", new NearbyElement("soffit", "OST_GenericModel", "Soffit", Faces: [under]));
        var ceilings = FakeFloor.Part(InteriorReader.Read(floor.Model()), "rooms", "A")!["ceilings"]!.AsArray();
        Assert.Contains(ceilings, piece => piece!.AsArray().All(p => Math.Abs(p![2]!.GetValue<double>() - 7) < 1e-9));
    }
}
