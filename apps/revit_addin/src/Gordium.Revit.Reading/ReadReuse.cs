namespace Gordium.Revit.Reading;

/// <summary>
/// What changed in one project since its last read (GOD-6, PR 3: read again only what changed), from Revit's
/// DocumentChanged: every element added, modified or deleted, by Revit's element id; and whether anything changed that
/// the reuse doesn't follow (a type, a level, a phase, a design option, a linked model, an element it can't tell), in
/// which case the next read is whole. A change while no last read is kept, or one the add-in couldn't classify, is
/// never dropped: it makes the next read whole. One per open project, on Revit's thread.
/// </summary>
public sealed class ModelChanges
{
    private readonly HashSet<long> _touched = [];

    /// <summary>Every element added, modified or deleted since the last read.</summary>
    public IReadOnlySet<long> Touched => _touched;

    /// <summary>Something changed that the reuse doesn't follow: the next read is whole.</summary>
    public bool Whole { get; private set; }

    /// <summary>Why the next read is whole (the first reason), for the log.</summary>
    public string? WholeBecause { get; private set; }

    /// <summary>Elements added, modified or deleted.</summary>
    public void Touch(IEnumerable<long> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        foreach (var id in ids)
            _touched.Add(id);
    }

    /// <summary>A change the reuse doesn't follow: the next read is whole.</summary>
    public void ReadWhole(string why)
    {
        if (Whole)
            return;
        Whole = true;
        WholeBecause = why;
    }
}

/// <summary>
/// Which parts of the last read can be kept and which are read again (GOD-6, PR 3), decided without Revit, so a read
/// again after a change is the full read of the model as it is now:
/// <list type="bullet">
/// <item>an element of the outside read is read again when it is new or touched (added, modified: Revit reports an
/// element whose geometry it regenerated, a wall joined to one moved, as modified) and kept otherwise; the list is the
/// model's as Revit lists it now, so the order and the elements deleted are the full read's;</item>
/// <item>a room or a window or door of the inside read is read again when it is new or touched, or when the box it
/// looks round (what stands in it, under it and over it; round a window, its ground) meets the box of an element
/// touched, before the change or after it: what it read of its neighbours is then read again too.</item>
/// </list>
/// Anything else (a type, a level, a linked model...) is <see cref="ModelChanges.Whole"/>: the whole model read.
/// </summary>
public static class ReadReuse
{
    /// <summary>How far round its box a part's reach is grown (ft): far more than Revit's tolerances, so a neighbour
    /// that comes near is always counted.</summary>
    public const double Pad = 1.0;

    /// <summary>Whether an element's record from the last read is kept (the add-in's outside read asks this of every
    /// element it lists): only when the last read has one (<paramref name="inLast"/>) and the element wasn't touched
    /// since.</summary>
    public static bool KeepElement(long id, bool inLast, IReadOnlySet<long> touched)
    {
        ArgumentNullException.ThrowIfNull(touched);
        return inLast && !touched.Contains(id);
    }

    /// <summary>What a window's or door's record was read from beyond itself (RevitInterior.AroundOf): its box (in
    /// model coordinates) grown by <see cref="GroundReader.Around"/> in plan and <see cref="GroundReader.Below"/>
    /// underneath, as the ground round it is looked for.</summary>
    public static Box3 OpeningReach(Box3 box) =>
        new(new Xyz(box.Min.X - GroundReader.Around, box.Min.Y - GroundReader.Around, box.Min.Z - GroundReader.Below),
            new Xyz(box.Max.X + GroundReader.Around, box.Max.Y + GroundReader.Around, box.Max.Z));

    /// <summary>How high over its floor a room's reach goes (ft): what is over a room is read to +1000 ft (RevitInterior).</summary>
    public const double OverRoom = 1000;

    /// <summary>What a room's record was read from beyond the room itself (RevitInterior.RoomOf): what stands in it,
    /// under its floor (within <see cref="InteriorReader.SlabBand"/>) and over it (to <see cref="OverRoom"/>), all
    /// within its outline's plan box; null when the room has no outline or floor (then its record reads nothing round it,
    /// and it is read again anyway), and null when any side of its outline is curved (review round 2: the box round the
    /// sides' ends misses an arc's bulge, where what stands in the room is still read, so such a room is read again
    /// every time).</summary>
    public static Box3? RoomReach(RoomRecord room)
    {
        ArgumentNullException.ThrowIfNull(room);
        if (room.Boundary is not { Count: > 0 } loops || room.LevelElevation is not { } level || room.BaseOffset is not { } offset)
            return null;
        if (loops.Any(l => l.Any(s => !s.IsLine)))
            return null;
        var points = loops.SelectMany(l => l).SelectMany(s => new[] { s.Start, s.End }).ToList();
        if (points.Count == 0)
            return null;
        var floor = level + offset;
        return new Box3(new Xyz(points.Min(p => p.X), points.Min(p => p.Y), floor - InteriorReader.SlabBand),
                        new Xyz(points.Max(p => p.X), points.Max(p => p.Y), floor + OverRoom));
    }

    /// <summary>Whether a room's last record is kept: it wasn't touched, and nothing touched is within its reach.</summary>
    public static bool KeepRoom(long id, Box3? reach, IReadOnlySet<long> touched, IReadOnlyList<Box3?> touchedBoxes) =>
        !touched.Contains(id) && !Reached(reach, touchedBoxes);

    /// <summary>Whether a window's or door's last record is kept: it wasn't touched, nor its host or the rooms on its two
    /// sides (by UniqueId: <paramref name="touchedIds"/>), and nothing touched is within its reach (what stands round
    /// it, its ground: RevitInterior.AroundOf).</summary>
    public static bool KeepOpening(long id, OpeningRecord opening, Box3? reach, IReadOnlySet<long> touched, IReadOnlySet<string> touchedIds,
                                   IReadOnlyList<Box3?> touchedBoxes)
    {
        ArgumentNullException.ThrowIfNull(opening);
        if (touched.Contains(id))
            return false;
        foreach (var other in new[] { opening.Host, opening.FromRoom, opening.ToRoom })
            if (other is not null && touchedIds.Contains(other))
                return false;
        return !Reached(reach, touchedBoxes);
    }

    /// <summary>Whether a part whose reach is <paramref name="reach"/> (null: not known, so read again) must be read
    /// again for the touched elements' boxes (<paramref name="touched"/>: each element's box before the change and
    /// after it; a box not known counts as everywhere).</summary>
    public static bool Reached(Box3? reach, IEnumerable<Box3?> touched)
    {
        ArgumentNullException.ThrowIfNull(touched);
        if (reach is not { IsFinite: true } r)
            return true;
        foreach (var b in touched)
            if (b is not { IsFinite: true } box || !box.ApartFrom(r, Pad))
                return true;
        return false;
    }
}
