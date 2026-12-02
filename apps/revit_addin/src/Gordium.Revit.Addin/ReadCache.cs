using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Gordium.Revit.Reading;

namespace Gordium.Revit.Addin;

/// <summary>
/// GOD-6 PR 3: the last read of each open project, and what changed in it since (Revit's DocumentChanged), so the
/// next check reads again only what changed (docs/decisions/2026-12-01_read_without_freezing.md, "Re-reading only what
/// changed"). Kept: the outside read's record of every element (by Revit's id), and the inside read's record of every
/// room and every window and door, each with its reach (what it was read from round it). The rest of the read (the
/// marks, the stairs, the railings, the door swings, the enclosed and gross areas, the lot lines) is read again every
/// time. Whatever the reuse doesn't follow (a type, a level, a phase, a design option, a linked model, a parameter
/// bound, an element Revit can't give, an add-in's marks added, or what changes with no transaction: the settled
/// fingerprint) makes the next read whole. Revit's thread only.
/// </summary>
internal sealed class LastRead
{
    internal required Document Doc { get; init; }

    /// <summary>Every element's record of the outside read, by Revit's id (a linked model's with its model).</summary>
    internal required Dictionary<long, RevitElement> Outside { get; init; }

    internal required Dictionary<long, (RoomRecord Record, Box3? Reach)> Rooms { get; init; }

    internal required Dictionary<long, (OpeningRecord Record, Box3? Reach)> Openings { get; init; }

    /// <summary>Whether a ground was drawn (every window's and door's ground is read only then).</summary>
    internal required bool AnyGround { get; init; }

    /// <summary>What changes with no transaction, and the marks' bindings, as they were (CheckRead.Settled).</summary>
    internal required string Settled { get; init; }

    /// <summary>What changed since this read.</summary>
    internal ModelChanges Changes { get; } = new();
}

/// <summary>The inside read's rooms and openings kept or read, and handed back for the next read.</summary>
internal sealed class InsideReuse(LastRead? last, IReadOnlySet<long> touched, IReadOnlySet<string> touchedIds, IReadOnlyList<Box3?> touchedBoxes)
{
    internal readonly Dictionary<long, (RoomRecord Record, Box3? Reach)> Rooms = [];
    internal readonly Dictionary<long, (OpeningRecord Record, Box3? Reach)> Openings = [];
    internal bool AnyGround { get; private set; }
    private bool _groundSame;

    internal void Ground(bool any)
    {
        AnyGround = any;
        _groundSame = last is not null && last.AnyGround == any;
    }

    internal (RoomRecord Record, Box3? Reach)? KeptRoom(long id) =>
        last is not null && last.Rooms.TryGetValue(id, out var r) && ReadReuse.KeepRoom(id, r.Reach, touched, touchedBoxes) ? r : null;

    internal (OpeningRecord Record, Box3? Reach)? KeptOpening(long id) =>
        last is not null && _groundSame && last.Openings.TryGetValue(id, out var o)
        && ReadReuse.KeepOpening(id, o.Record, o.Reach, touched, touchedIds, touchedBoxes) ? o : null;

    internal void Room(long id, RoomRecord record, Box3? reach) => Rooms[id] = (record, reach);

    internal void Opening(long id, OpeningRecord record, Box3? reach) => Openings[id] = (record, reach);
}

/// <summary>The last read kept for each open project, and the changes since, from Revit's DocumentChanged.</summary>
internal static class ReadCache
{
    private static readonly List<LastRead> Kept = [];

    internal static LastRead? For(Document doc) => Kept.FirstOrDefault(k => k.Doc.IsValidObject && k.Doc.Equals(doc));

    internal static void Keep(LastRead read)
    {
        Kept.RemoveAll(k => !k.Doc.IsValidObject || k.Doc.Equals(read.Doc));
        Kept.Add(read);
    }

    internal static void Forget(Document doc) => Kept.RemoveAll(k => !k.Doc.IsValidObject || k.Doc.Equals(doc));

    /// <summary>Revit's DocumentChanged, for the project's last read (none kept: nothing to do). A change made while a
    /// slice of the read runs is the read's own (rolled back: never kept); any other is kept, the check's own too (its
    /// marks and drafts change the model as any edit does).</summary>
    internal static void Changed(DocumentChangedEventArgs e)
    {
        try
        {
            Follow(e);
        }
        catch (Exception)
        {
            // a change that couldn't be followed (review round 1): every project's last read let go, so the next read
            // is whole, never one reusing what may have changed
            Kept.Clear();
        }
    }

    private static void Follow(DocumentChangedEventArgs e)
    {
        if (CheckRead.InSlice)
            return;
        var doc = e.GetDocument();
        if (For(doc) is not { } last)
            return;
        var changes = last.Changes;
        foreach (var id in e.GetAddedElementIds().Concat(e.GetModifiedElementIds()))
        {
            if (changes.Whole)
                return;
            if (Unfollowed(doc.GetElement(id)) is { } why)
                changes.ReadWhole(why);
            else
                changes.Touch([id.Value]);
        }
        foreach (var id in e.GetDeletedElementIds())
        {
            if (changes.Whole)
                return;
            // only what the last read listed is followed: a type, a family or anything it didn't list makes it whole
            if (!last.Outside.TryGetValue(id.Value, out var gone))
                changes.ReadWhole("something Gordium didn't read as an element was deleted");
            else if (gone.Kind is ElementKind.LinkInstance or ElementKind.CoordinationModel || gone.BuiltInCategory is "OST_Levels")
                changes.ReadWhole($"a {gone.Category} was deleted");
            else
                changes.Touch([id.Value]);
        }
    }

    /// <summary>Why a change to <paramref name="e"/> isn't followed (the next read whole), or null when it is.</summary>
    private static string? Unfollowed(Element? e) => e switch
    {
        null => "an element Revit couldn't give changed",
        ElementType t => $"a type changed ({t.Name})",
        Family f => $"a family changed ({f.Name})",
        Level l => $"a level changed ({l.Name})",
        Phase => "a phase changed",
        DesignOption => "a design option changed",
        RevitLinkInstance or RevitLinkType => "a linked model changed",
        ImportInstance or CADLinkType => "an imported or linked CAD file changed",
        ParameterElement => "a parameter changed",
        _ => null,
    };

    /// <summary>Everything about the changes the reuse reads: the ids touched, their UniqueIds (before, from the last
    /// read, and now), and their boxes before the change (the last read's) and now.</summary>
    internal static (IReadOnlySet<long> Touched, IReadOnlySet<string> TouchedIds, IReadOnlyList<Box3?> TouchedBoxes) Touched(Document doc, LastRead last)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var boxes = new List<Box3?>();
        foreach (var id in last.Changes.Touched)
        {
            // a box counts only for a model element drawn in 3D: the inside read never reads anything else round a
            // room or a window (a tag, a view, a detail line), so it never reads one again for it
            if (last.Outside.TryGetValue(id, out var before))
            {
                ids.Add(before.UniqueId);
                if (before.CategoryType == Reading.CategoryType.Model && !before.ViewSpecific)
                    boxes.Add(BoxOf(before.BoundingBox));
            }
            if (doc.GetElement(new ElementId(id)) is { } now)
            {
                ids.Add(now.UniqueId);
                if (now.ViewSpecific || now.Category is { CategoryType: not Autodesk.Revit.DB.CategoryType.Model })
                    continue;
                var b = now.get_BoundingBox(null);
                boxes.Add(b is null ? null : Box3.Turned(RevitInterior.P(b.Min), RevitInterior.P(b.Max),
                                                         b.Transform is { } t ? T(t) : Reading.Transform3.Identity));
            }
        }
        return (last.Changes.Touched, ids, boxes);
    }

    /// <summary>A record's box in model coordinates; an element with no box was never anywhere to be near, so none.</summary>
    private static Box3? BoxOf(RevitBox? b) =>
        b is null ? null : Box3.Turned(b.Min, b.Max, b.Transform ?? Reading.Transform3.Identity);

    private static Reading.Transform3 T(Transform t) =>
        new(RevitInterior.P(t.Origin), RevitInterior.P(t.BasisX), RevitInterior.P(t.BasisY), RevitInterior.P(t.BasisZ));
}
