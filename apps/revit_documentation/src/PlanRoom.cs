namespace GordiumDocs;

/// <summary>A room as its outline on the plan, its level, and how high it is said to reach. Nothing here asks Revit, so
/// which rooms stand side by side is tested on its own (tools/plan_check).</summary>
internal sealed class PlanRoom(string id, string level, double floor, double top, IReadOnlyList<IReadOnlyList<(double X, double Y)>> loops)
{
    private const double Reach = 8;             // ft a room is taken to reach at the least: a height typed too low hides no neighbour
    private readonly (double X0, double Y0, double X1, double Y1) _box = loops.Sum(l => l.Count) == 0 ? (1, 1, 0, 0)
        : (loops.Min(l => l.Min(p => p.X)), loops.Min(l => l.Min(p => p.Y)), loops.Max(l => l.Max(p => p.X)), loops.Max(l => l.Max(p => p.Y)));

    internal string Id => id;
    internal string Level => level;
    internal double Floor => floor;
    internal double Top { get; } = Math.Max(top, floor + Reach);

    /// <summary>The place is inside the outline: a column or shaft cut out of the room isn't.</summary>
    internal bool Holds((double X, double Y) p)
    {
        if (p.X < _box.X0 || p.X > _box.X1 || p.Y < _box.Y0 || p.Y > _box.Y1)
            return false;
        var inside = false;
        foreach (var loop in loops)
            for (int i = 0, j = loop.Count - 1; i < loop.Count; j = i++)
                if (loop[i].Y > p.Y != loop[j].Y > p.Y && p.X < (loop[j].X - loop[i].X) * (p.Y - loop[i].Y) / (loop[j].Y - loop[i].Y) + loop[i].X)
                    inside = !inside;
        return inside;
    }
}

internal static class SideBySide
{
    private const double Overhead = 4;          // ft above a room's floor: a floor lower than this is a step or a stage in it, not the floor above it
    private const double Shared = 1;            // ft of height two rooms of different levels must share to stand side by side;
    private const double Stacked = 4;           // more where one is also over the other: a height left at Revit's default shares less, and the floor between them is looked at

    /// <summary>The rooms beside `r` across one stretch of its boundary. `near` is a place just inside `r`, `past` the places
    /// past what bounds it, nearest first. A room of the same level is a neighbour whatever its height; the nearest is taken.
    /// A room of another level (a split level, a room two stories high) is one where the two share some height, each taken up
    /// to the floor or the room above it there: Revit's default 10 ft reaches past the floor above, and a basement room is
    /// not beside the rooms over it. `slab`: the top of the lowest floor over a place, above a height, or null.
    /// `stacked`: whether one of two rooms is over the other somewhere on the plan (the read's `stacks`).</summary>
    internal static List<PlanRoom> Of(PlanRoom r, (double X, double Y) near, IEnumerable<(double X, double Y)> past, IReadOnlyList<PlanRoom> all,
                                      Func<(double X, double Y), double, double?> slab, Func<PlanRoom, PlanRoom, bool> stacked)
    {
        var found = new List<PlanRoom>();
        foreach (var p in past)
        {
            var here = all.Where(o => o.Holds(p)).ToList();
            if (here.Any(o => o.Id == r.Id))
                break;                          // this room again, past the end of a wall
            found.AddRange(here.Where(o => o.Level != r.Level && !found.Contains(o) && Meets(o)));
            var same = here.Where(o => o.Level == r.Level).ToList();
            found.AddRange(same);
            if (same.Count > 0)
                break;
            bool Meets(PlanRoom o)
            {
                var from = Math.Max(r.Floor, o.Floor) + (stacked(r, o) ? Stacked : Shared);
                return Math.Min(r.Top, o.Top) > from && Top(r, near) > from && Top(o, p) > from;
            }
        }
        return found;

        double Top(PlanRoom o, (double X, double Y) p)
        {
            var over = all.Where(x => x.Floor >= o.Floor + Overhead && x.Floor < o.Top && x.Holds(p)).Select(x => x.Floor).Append(o.Top).Min();
            return Math.Min(over, slab(p, o.Floor + Overhead) ?? over);
        }
    }
}
