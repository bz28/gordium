using System.Text.Json.Nodes;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>A room's floor area outline (<c>area_outline</c>, InteriorReader.AreaOutline): the outer loop of its
/// boundary at the finished faces, sent even where <c>floor</c> isn't, so the room's occupant load (BCNYS 1004.5) is
/// worked out whatever its routes. Never less floor than the room has: a column's loop isn't taken off, and a curved
/// segment, a gap, a loop that isn't simple or one lying outside the outline sends none (the room needs review).</summary>
public sealed class AreaOutlineTests
{
    private static BoundarySegmentRecord S(double x0, double y0, double x1, double y1, bool line = true) =>
        new(new Xyz(x0, y0, 0), new Xyz(x1, y1, 0), line, "wall");

    private static List<BoundarySegmentRecord> Loop(params (double X, double Y)[] p) =>
        p.Select((a, k) => S(a.X, a.Y, p[(k + 1) % p.Length].X, p[(k + 1) % p.Length].Y)).ToList();

    private static RoomRecord Room(params List<BoundarySegmentRecord>[] loops) =>
        new() { UniqueId = "r", Boundary = loops.Select(l => (IReadOnlyList<BoundarySegmentRecord>)l).ToList() };

    private static readonly List<BoundarySegmentRecord> Square = Loop((0, 0), (20, 0), (20, 30), (0, 30));

    [Fact]
    public void The_outer_loop_is_the_outline_and_a_column_is_never_taken_off()
    {
        var column = Loop((5, 5), (5, 6), (6, 6), (6, 5));                    // given first: the largest loop wins
        var got = InteriorReader.AreaOutline(Room(column, Square), Transform3.Identity, out var why);
        Assert.Null(why);
        Assert.Equal(600.0, PlanGeometry.Area(got!), 9);
    }

    [Fact]
    public void A_column_against_a_wall_still_lies_within_the_outline()
    {
        var column = Loop((0, 5), (1, 5), (1, 6), (0, 6));                    // touching the wall at x = 0
        Assert.Equal(600.0, PlanGeometry.Area(InteriorReader.AreaOutline(Room(Square, column), Transform3.Identity, out _)!), 9);
    }

    [Fact]
    public void The_outline_is_in_shared_coordinates_and_keeps_its_area()
    {
        var turn = Transform3.TurnThenMove(Math.PI / 6, new Xyz(875_000.25, -12_345.5, 400.0));
        var got = InteriorReader.AreaOutline(Room(Square), turn, out _)!;
        Assert.Equal(600.0, PlanGeometry.Area(got), 6);
        Assert.True(got.All(p => p.X > 800_000));
    }

    [Theory]
    [InlineData("curved", "curved segment")]
    [InlineData("gap", "isn't a simple outline")]
    [InlineData("crossing", "isn't a simple outline")]
    [InlineData("outside", "lies partly outside")]
    [InlineData("none", "no boundary")]
    [InlineData("empty_loop", "no boundary")]
    public void What_could_cut_the_area_short_sends_none(string trap, string words)
    {
        var room = trap switch
        {
            // a curved wall: its chord would cut the floor short
            "curved" => Room([S(0, 0, 20, 0, line: false), .. Square.Skip(1)]),
            // a segment ending a foot short of where the next starts: the floor between isn't known
            "gap" => Room([S(0, 0, 19, 0), .. Square.Skip(1)]),
            // a bow tie: its two halves' areas cancel
            "crossing" => Room(Loop((0, 0), (20, 30), (20, 0), (0, 30))),
            // a second loop beside the outline, not in it: the room may be two areas, the larger alone too little
            "outside" => Room(Square, Loop((19, 10), (25, 10), (25, 12), (19, 12))),
            "none" => new RoomRecord { UniqueId = "r" },
            _ => Room(Square, []),
        };
        Assert.Null(InteriorReader.AreaOutline(room, Transform3.Identity, out var why));
        Assert.Contains(words, why);
        Assert.Contains("floor area isn't measured", why);
    }

    [Fact]
    public void A_sleeping_room_round_a_column_sends_its_floor_and_area_outline_its_floor_area_not_read()
    {
        // the house measuring reads a bedroom's floor area from `floor` alone, which a hole would overstate. Since GOD-14 C
        // (#508) the floor and its hole are sent (routes walked round the column) with `floor_area_not_read`, so the
        // bedroom's floor area needs review; the occupant load's area is sent all the same, the column not taken off
        var house = FakeHouse.Draw("1_ranch_compliant");
        var i = house.RoomIndex("bed1");
        var outer = house.Rooms[i].Boundary![0];
        // a foot-square column round the middle of the room (in Revit's internal coordinates, as the records are)
        double cx = outer.Average(s => s.Start.X), cy = outer.Average(s => s.Start.Y), z = outer[0].Start.Z;
        Xyz C(double dx, double dy) => new(cx + dx, cy + dy, z);
        var column = new List<BoundarySegmentRecord>
        {
            new(C(-0.5, -0.5), C(-0.5, 0.5), true, null),
            new(C(-0.5, 0.5), C(0.5, 0.5), true, null),
            new(C(0.5, 0.5), C(0.5, -0.5), true, null),
            new(C(0.5, -0.5), C(-0.5, -0.5), true, null),
        };
        house.Rooms[i] = house.Rooms[i] with { Boundary = [outer, column] };
        var room = InteriorReader.Read(house.Model()).Interior["rooms"]!.AsArray().Select(x => x!.AsObject())
            .First(x => x["id"]!.GetValue<string>() == FakeHouse.Uid("bed1"));
        Assert.NotNull(room["floor"]);
        Assert.Single(room["holes"]!.AsArray());
        Assert.Contains("a column or a chase inside it (a hole in its outline) isn't taken off its floor area yet", room["floor_area_not_read"]!.GetValue<string>());
        var outline = room["area_outline"]!.AsArray().Select(p => new P2(p![0]!.GetValue<double>(), p[1]!.GetValue<double>())).ToList();
        var whole = InteriorReader.AreaOutline(house.Rooms[i] with { Boundary = [outer] }, house.Model().InternalToShared, out _)!;
        Assert.Equal(PlanGeometry.Area(whole), PlanGeometry.Area(outline), 9);
    }

    [Fact]
    public void A_room_with_no_area_outline_is_a_route_note_never_a_houses_value_left_out()
    {
        // the area outline is the Building Code's (the occupant load): a house's count of values left out stays as it
        // was (InteriorReadResult.RouteNotes), so a curved-wall bedroom reports no more than before (review round 1)
        var house = FakeHouse.Draw("1_ranch_compliant");
        var i = house.RoomIndex("bed1");
        var outer = house.Rooms[i].Boundary![0];
        house.Rooms[i] = house.Rooms[i] with { Boundary = [[outer[0] with { IsLine = false }, .. outer.Skip(1)]] };
        var read = InteriorReader.Read(house.Model());
        Assert.DoesNotContain(read.Notes, n => n.Field == "area_outline");
        Assert.Contains("curved segment", read.RouteNotes.Single(n => n.Part == FakeHouse.Uid("bed1") && n.Field == "area_outline").Why);
    }
}
