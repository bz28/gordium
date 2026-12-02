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
        var last = new HashSet<long> { 1, 2, 3, 4 };
        var touched = new HashSet<long> { 2, 9 };                     // 9: deleted since (not listed now)
        Assert.Equal([false, true, false, true], ReadReuse.ReadAgain([1, 2, 4, 5], last, touched));
        // nothing touched, nothing new: everything kept
        Assert.Equal([false, false], ReadReuse.ReadAgain([3, 1], last, new HashSet<long>()));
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
