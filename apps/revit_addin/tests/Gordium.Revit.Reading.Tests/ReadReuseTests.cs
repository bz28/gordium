using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>GOD-6 PR 3's choice of what to read again (<see cref="ReadReuse"/>, <see cref="ModelChanges"/>), without
/// Revit: an element new or touched is read again, any other kept; a part is read again when its reach meets a touched
/// element's box before or after the change, or either isn't known; a change the reuse doesn't follow makes the read
/// whole.</summary>
public sealed class ReadReuseTests
{
    private static Box3 B(double x0, double y0, double z0, double x1, double y1, double z1) => new(new(x0, y0, z0), new(x1, y1, z1));

    [Fact]
    public void An_element_is_read_again_when_it_is_new_or_touched_and_kept_otherwise()
    {
        var touched = new HashSet<long> { 2, 9 };
        Assert.True(ReadReuse.KeepElement(1, inLast: true, touched));
        Assert.False(ReadReuse.KeepElement(2, inLast: true, touched));    // touched since
        Assert.False(ReadReuse.KeepElement(5, inLast: false, touched));   // new: the last read has no record of it
        Assert.False(ReadReuse.KeepElement(9, inLast: false, touched));
        Assert.True(ReadReuse.KeepElement(3, inLast: true, new HashSet<long>()));
    }

    [Fact]
    public void A_window_or_doors_reach_is_its_box_grown_as_its_ground_is_looked_for()
    {
        var reach = ReadReuse.OpeningReach(B(10, 20, 3, 13, 20.5, 10));
        Assert.Equal(new Xyz(10 - GroundReader.Around, 20 - GroundReader.Around, 3 - GroundReader.Below), reach.Min);
        Assert.Equal(new Xyz(13 + GroundReader.Around, 20.5 + GroundReader.Around, 10), reach.Max);
    }

    [Fact]
    public void A_part_is_read_again_when_its_reach_meets_a_touched_box_before_or_after_the_change()
    {
        var room = B(0, 0, 0, 20, 15, 1000);                          // a room's reach: its plan, from its floor up
        // a wall moved from inside the room's plan to far away: its box before the change reaches the room
        Assert.True(ReadReuse.Reached(room, [B(5, 5, 0, 6, 10, 9), B(100, 100, 0, 101, 105, 9)]));
        // a floor two stories up over the room: reached (what is over a room is read up to 1000 ft)
        Assert.True(ReadReuse.Reached(room, [B(-5, -5, 20, 30, 30, 21)]));
        // touching the reach, or within a foot of it: reached
        Assert.True(ReadReuse.Reached(room, [B(20.5, 0, 0, 25, 5, 9)]));
        // well apart, before and after: kept
        Assert.False(ReadReuse.Reached(room, [B(40, 0, 0, 45, 5, 9), B(50, 0, 0, 55, 5, 9)]));
        Assert.False(ReadReuse.Reached(room, []));
    }

    [Fact]
    public void A_box_or_a_reach_not_known_reads_the_part_again()
    {
        Assert.True(ReadReuse.Reached(null, [B(40, 0, 0, 45, 5, 9)]));
        Assert.True(ReadReuse.Reached(B(0, 0, 0, 1, 1, 1), [null]));
        Assert.True(ReadReuse.Reached(B(0, 0, 0, 1, 1, 1), [B(double.NaN, 0, 0, 45, 5, 9)]));
        Assert.True(ReadReuse.Reached(B(0, 0, 0, double.PositiveInfinity, 1, 1), [B(40, 0, 0, 45, 5, 9)]));
    }

    private static BoundarySegmentRecord S(double x0, double y0, double x1, double y1) => new(new(x0, y0, 0), new(x1, y1, 0), true, "wall");

    [Fact]
    public void A_rooms_reach_is_its_plan_from_under_its_floor_to_a_thousand_feet_over_it()
    {
        var room = new RoomRecord
        {
            UniqueId = "room", LevelElevation = 10, BaseOffset = 0.5,
            Boundary = [[S(0, 0, 20, 0), S(20, 0, 20, 15), S(20, 15, 0, 15), S(0, 15, 0, 0)], [S(5, 5, 6, 5), S(6, 5, 6, 6), S(6, 6, 5, 5)]],
        };
        var reach = ReadReuse.RoomReach(room)!.Value;
        Assert.Equal(new Xyz(0, 0, 10.5 - InteriorReader.SlabBand), reach.Min);
        Assert.Equal(new Xyz(20, 15, 10.5 + ReadReuse.OverRoom), reach.Max);
        // no outline or no floor: no reach (read again every time)
        Assert.Null(ReadReuse.RoomReach(room with { Boundary = [] }));
        Assert.Null(ReadReuse.RoomReach(room with { LevelElevation = null }));
        Assert.Null(ReadReuse.RoomReach(room with { BaseOffset = null }));
    }

    /// <summary>Review round 2: a room with a curved side (a semicircular bay: every end on one line) has no reach, so it
    /// is read again every time: a box round the sides' ends would miss the arc's bulge, where what stands in the room
    /// is still read.</summary>
    [Fact]
    public void A_room_with_a_curved_side_has_no_reach_and_is_always_read_again()
    {
        var bay = new RoomRecord
        {
            UniqueId = "bay", LevelElevation = 0, BaseOffset = 0,
            Boundary = [[new BoundarySegmentRecord(new(0, 0, 0), new(10, 0, 0), false, "curved wall"), S(10, 0, 0, 0)]],
        };
        Assert.Null(ReadReuse.RoomReach(bay));
        Assert.False(ReadReuse.KeepRoom(1, ReadReuse.RoomReach(bay), new HashSet<long>(), [B(5, 4, 0, 5.5, 4.5, 9)]));
    }

    [Fact]
    public void A_room_is_kept_only_when_neither_it_nor_anything_within_its_reach_was_touched()
    {
        var reach = B(0, 0, 9.5, 20, 15, 1010.5);
        var touched = new HashSet<long> { 7 };
        Assert.True(ReadReuse.KeepRoom(1, reach, touched, [B(50, 50, 0, 51, 51, 9)]));
        Assert.False(ReadReuse.KeepRoom(7, reach, touched, []));                         // the room itself
        Assert.False(ReadReuse.KeepRoom(1, reach, touched, [B(10, 10, 9, 11, 11, 18)]));  // a wall in it moved
        Assert.False(ReadReuse.KeepRoom(1, null, touched, []));                          // no reach: always read
    }

    [Fact]
    public void A_window_or_door_is_kept_only_when_it_its_host_its_rooms_and_its_surroundings_are_untouched()
    {
        var door = new OpeningRecord { UniqueId = "door", Host = "wall-1", FromRoom = "hall", ToRoom = "bed" };
        var reach = B(-10, -10, -100, 13, 11, 7);
        var none = new HashSet<long>();
        var noIds = new HashSet<string>(StringComparer.Ordinal);
        Assert.True(ReadReuse.KeepOpening(3, door, reach, none, noIds, [B(40, 40, 0, 41, 41, 9)]));
        Assert.False(ReadReuse.KeepOpening(3, door, reach, new HashSet<long> { 3 }, noIds, []));
        foreach (var other in new[] { "wall-1", "hall", "bed" })
            Assert.False(ReadReuse.KeepOpening(3, door, reach, none, new HashSet<string>(StringComparer.Ordinal) { other }, []));
        Assert.False(ReadReuse.KeepOpening(3, door, reach, none, noIds, [B(5, 5, -2, 6, 6, 0)]));   // the ground beside it
        Assert.False(ReadReuse.KeepOpening(3, door, null, none, noIds, []));
    }

    [Fact]
    public void A_change_the_reuse_doesnt_follow_makes_the_read_whole_and_keeps_its_first_reason()
    {
        var changes = new ModelChanges();
        changes.Touch([4, 5, 4]);
        Assert.Equal([4L, 5L], changes.Touched.Order());
        Assert.False(changes.Whole);
        changes.ReadWhole("a window type changed");
        changes.ReadWhole("a level moved");
        Assert.True(changes.Whole);
        Assert.Equal("a window type changed", changes.WholeBecause);
    }
}
