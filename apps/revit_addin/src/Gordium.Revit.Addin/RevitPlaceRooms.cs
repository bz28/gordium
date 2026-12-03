using System.Globalization;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Gordium.Revit.Reading;

namespace Gordium.Revit.Addin;

/// <summary>
/// "Place Rooms for me" in Revit (<see cref="PlaceRooms"/> holds every decision, Revit-free): the card's enclosed areas
/// found again by the id the reader gave them (<see cref="InteriorReader.AreaKey"/>), or, where no room is read, every
/// enclosed area of the model, on their level, in the phase Gordium checks (the last phase, as <see cref="RevitInterior"/>
/// reads rooms and areas). Each is outlined by a Room placed in it for the moment, with the text notes of the level's
/// floor plans inside it, whether a stair or shaft opening stands in it, whether a floor is drawn under it, and whether
/// a Room of another level already takes it in, all inside a transaction always rolled back (nothing changes). Then,
/// after the architect's list, a Room is placed in each area ticked, named as the list says, in one transaction (one
/// Ctrl+Z).
/// </summary>
internal static class RevitPlaceRooms
{
    /// <summary>What was found: the rows, the phase's name, the levels whose areas can't take a Room (no floor plan),
    /// how many of the card's areas weren't found again, and why nothing can be offered where Revit can't tell.</summary>
    internal sealed record Found(IReadOnlyList<RoomProposal> Rows, string? Phase, IReadOnlyList<(string Level, int Areas)> NoPlan,
                                 int NotFound, string? Refused);

    /// <summary>Two levels within this of each other are one floor (Auburn's "Level 1" and "First Floor", both at
    /// 0 ft): a note drawn in either's plan is looked for in the other's areas.</summary>
    private const double SameHeight = 0.01;

    /// <summary>Finds where to place (rolled back: the model is left as it was). An area whose level is gone, or whose
    /// id no room-less area on its level has now, is counted as not found; one on a level with no floor plan (Revit
    /// places no Room there) is said by level; none is ever proposed on a guess.</summary>
    internal static Found Propose(Document doc, PlaceRoomsOffer offer, List<string> log)
    {
        var phase = doc.Phases.Cast<Phase>().LastOrDefault();
        var wanted = offer.Areas.Where(a => a.LevelId is not null).Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
        if (phase is null || doc.IsReadOnly || (!offer.EveryLevel && wanted.Count == 0))
            return new Found([], phase?.Name, [], wanted.Count, null);
        List<Level> levels;
        if (offer.EveryLevel)
        {
            // no room is read: every level but one marked Gordium: No rooms on this level, unless something could hold
            // a Room Gordium can't see (a Room placed beside it would be a second one)
            if (PlaceRooms.RefusedEveryLevel(ClosedWorksets(doc), LinksWithRooms(doc)) is { } refused)
                return new Found([], phase.Name, [], 0, refused);
            levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>()
                .Where(l => l.get_Parameter(Marks.NoRoomsOnLevel.Guid) is not { HasValue: true } m || m.AsInteger() != 1)
                .OrderBy(l => l.ProjectElevation).ToList();
        }
        else
            levels = offer.Areas.Select(a => a.LevelId).OfType<string>().Distinct(StringComparer.Ordinal)
                .Select(id => doc.GetElement(id) as Level).OfType<Level>().ToList();
        var toShared = RevitRead.InternalToShared(doc);
        var notes = NotesByLevel(doc);
        var standing = Boxes(doc, BuiltInCategory.OST_Stairs, BuiltInCategory.OST_ShaftOpening);
        var floors = Boxes(doc, BuiltInCategory.OST_Floors);
        var plans = new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>()
            .Where(v => !v.IsTemplate && v.ViewType == ViewType.FloorPlan && v.GenLevel is not null)
            .Select(v => v.GenLevel.Id).ToHashSet();
        var found = new List<FoundArea>();
        var noPlan = new List<(string, int)>();
        var matchedIds = 0;
        using var t = new Transaction(doc, PlaceRooms.LookTransaction);
        if (!doc.IsModifiable)
            t.Start();
        try
        {
            foreach (var level in levels)
            {
                var matched = Matching(doc, phase, level, toShared, offer.EveryLevel ? null : wanted, log);
                matchedIds += matched.Count;
                if (matched.Count == 0)
                    continue;
                if (!plans.Contains(level.Id))
                {
                    // Revit refuses a Room on a level with no floor plan ("Cannot find view for the room")
                    noPlan.Add((level.Name, matched.Count));
                    continue;
                }
                var outlines = Outlines(doc, level, phase, matched.Select(m => (m.Key, m.Circuit)).ToList(), log);
                var levelNotes = notes.Where(n => Math.Abs(n.Elevation - level.ProjectElevation) < SameHeight).SelectMany(n => n.Notes).ToList();
                var notStory = level.get_Parameter(Marks.NotAStory.Guid) is { HasValue: true } mark && mark.AsInteger() == 1;
                foreach (var (key, _, _, inside) in matched)
                {
                    if (!outlines.TryGetValue(key, out var outline))
                        continue;                                  // Revit refuses a Room in it: not proposed
                    var (loops, roomArea) = outline;
                    var z = level.ProjectElevation;
                    found.Add(new FoundArea(key, level.UniqueId, level.Name, z, roomArea, inside.U, inside.V, loops,
                                            levelNotes.Where(p => PlaceRooms.Inside(loops, p.X, p.Y)).ToList(),
                                            standing.Any(s => Reaches(s, z, 1.0, 0.1) && Over(s, loops, inside)),
                                            floors.Any(f => TopNear(f, z) && Under(f, inside)),
                                            RoomOver(doc, phase, level, inside), notStory));
                }
            }
        }
        finally
        {
            if (t.HasStarted() && !t.HasEnded())
                t.RollBack();
        }
        if (!offer.EveryLevel && matchedIds < wanted.Count)
            log.Add($"{wanted.Count - matchedIds} of the card's areas matched no room-less area now");
        return new Found(PlaceRooms.Proposals(found), phase.Name, noPlan, offer.EveryLevel ? 0 : wanted.Count - matchedIds, null);
    }

    /// <summary>The level's circuits with no Room whose id is one of <paramref name="wanted"/> (null: every one with a
    /// point inside): the id, the circuit (taken afresh from the level's topology, never one held across a change), its
    /// area, and its point inside (internal feet), in the list's order. The ids of the card's areas on the level that
    /// match none are logged.</summary>
    private static List<(string Key, PlanCircuit Circuit, double Area, UV Inside)> Matching(Document doc, Phase phase, Level level,
                                                                                         Reading.Transform3 toShared, HashSet<string>? wanted, List<string> log)
    {
        var found = new List<(string, PlanCircuit, double, UV)>();
        List<PlanCircuit> circuits;
        try
        {
            circuits = doc.get_PlanTopology(level, phase)?.Circuits?.Cast<PlanCircuit>().ToList() ?? [];
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.ArgumentException)
        {
            log.Add($"{level.Name}: Revit gave no enclosed areas ({x.GetType().Name}: {x.Message})");
            return found;
        }
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var c in circuits)
        {
            if (c.IsRoomLocated)
                continue;
            UV? uv = null;
            try
            {
                uv = c.GetPointInside();
            }
            catch (Autodesk.Revit.Exceptions.InvalidOperationException)
            {
            }
            // the id exactly as the reader made it (InteriorReader.UnknownSpaceList), a twin's "#2" included
            var a = new EnclosedArea(level.Name, c.Area, false, uv is null ? null : new Xyz(uv.U, uv.V, level.ProjectElevation), level.UniqueId);
            var key = InteriorReader.AreaKey(a, toShared);
            for (var n = 2; !ids.Add(key); n++)
                key = $"{InteriorReader.AreaKey(a, toShared)}#{n}";
            if (uv is not null && (wanted is null || wanted.Contains(key)))
                found.Add((key, c, c.Area, uv));
        }
        if (wanted is not null)
        {
            var prefix = "enclosed-area:" + level.UniqueId + ":";
            var missing = wanted.Where(w => w.StartsWith(prefix, StringComparison.Ordinal) && !ids.Contains(w)).ToList();
            if (missing.Count > 0)
                log.Add($"{level.Name}: {missing.Count} of the card's areas match none of its {ids.Count} room-less areas now " +
                        $"(card {string.Join(" ", missing.Take(6))}; now {string.Join(" ", ids.Take(12))})");
        }
        return found;
    }

    /// <summary>Each area's boundary loops (internal feet, every loop: its islands too) and Revit's area for a Room in
    /// it, by its id: a Room placed in each for the moment, all of the level's at once (one regeneration, as the reader
    /// outlines them: RevitInterior.OutlinesTogether), inside a <c>SubTransaction</c> always rolled back. A Room never
    /// bounds another, so each outline is the one its Room alone gives. An area Revit refuses a Room in is left out:
    /// never proposed.</summary>
    private static Dictionary<string, (List<IReadOnlyList<P2>> Loops, double Area)> Outlines(Document doc, Level level, Phase phase,
                                                                                         List<(string Key, PlanCircuit Circuit)> areas,
                                                                                         List<string> log)
    {
        var got = new Dictionary<string, (List<IReadOnlyList<P2>>, double)>(StringComparer.Ordinal);
        if (areas.Count == 0)
            return got;
        using var st = new SubTransaction(doc);
        try
        {
            st.Start();
            var rooms = new List<(string Key, Room Room)>();
            foreach (var (key, circuit) in areas)
            {
                var room = doc.Create.NewRoom(phase);
                try
                {
                    doc.Create.NewRoom(room, circuit);
                    rooms.Add((key, room));
                }
                catch (Exception x) when (x is Autodesk.Revit.Exceptions.ArgumentException or Autodesk.Revit.Exceptions.InvalidOperationException)
                {
                    log.Add($"{level.Name}: {key}: Revit refused a Room in it ({x.GetType().Name}: {x.Message})");
                }
            }
            doc.Regenerate();
            foreach (var (key, room) in rooms)
            {
                var loops = room.GetBoundarySegments(new SpatialElementBoundaryOptions { SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish });
                if (loops is null || loops.Count == 0 || !(room.Area > 0))
                {
                    log.Add($"{level.Name}: {key}: a Room in it has no boundary (area {room.Area.ToString("0.##", CultureInfo.InvariantCulture)})");
                    continue;
                }
                // each segment's points along it (an arc's too, not only its ends), so a note inside a curved room is
                // inside its outline
                got[key] = (loops.Select(l => (IReadOnlyList<P2>)l.SelectMany(seg =>
                {
                    var pts = seg.GetCurve().Tessellate();
                    return pts.Take(Math.Max(1, pts.Count - 1));
                }).Select(q => new P2(q.X, q.Y)).ToList()).ToList(), room.Area);
            }
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.ArgumentException
                                       or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            log.Add($"{level.Name}: the areas couldn't be outlined ({x.GetType().Name}: {x.Message})");
            got.Clear();
        }
        finally
        {
            if (st.HasStarted() && !st.HasEnded())
                st.RollBack();
        }
        return got;
    }

    /// <summary>Every text note drawn in a floor plan (or an area plan), by its plan's level height, where its text sits
    /// (internal feet). A note in a ceiling plan, a section, a drafting view or a sheet names no room on the level.</summary>
    private static List<(double Elevation, List<PlanNote> Notes)> NotesByLevel(Document doc)
    {
        var by = new Dictionary<ElementId, (double, List<PlanNote>)>();
        foreach (var note in new FilteredElementCollector(doc).OfClass(typeof(TextNote)).Cast<TextNote>().ToList())
        {
            if (doc.GetElement(note.OwnerViewId) is not ViewPlan { GenLevel: { } level } view
                || view.ViewType is not (ViewType.FloorPlan or ViewType.AreaPlan) || string.IsNullOrWhiteSpace(note.Text))
                continue;
            if (!by.TryGetValue(level.Id, out var entry))
                by[level.Id] = entry = (level.ProjectElevation, []);
            entry.Item2.Add(new PlanNote(note.Text, note.Coord.X, note.Coord.Y));
        }
        return by.Values.ToList();
    }

    /// <summary>Every element's box (internal feet: min and max corners, turned by its transform) in the categories.</summary>
    private static List<(XYZ Min, XYZ Max)> Boxes(Document doc, params BuiltInCategory[] categories)
    {
        var found = new List<(XYZ, XYZ)>();
        foreach (var cat in categories)
            foreach (var e in new FilteredElementCollector(doc).OfCategory(cat).WhereElementIsNotElementType().ToElements())
                if (e.get_BoundingBox(null) is { } b)
                {
                    var p = b.Transform.OfPoint(b.Min);
                    var q = b.Transform.OfPoint(b.Max);
                    found.Add((new XYZ(Math.Min(p.X, q.X), Math.Min(p.Y, q.Y), Math.Min(p.Z, q.Z)),
                               new XYZ(Math.Max(p.X, q.X), Math.Max(p.Y, q.Y), Math.Max(p.Z, q.Z))));
                }
        return found;
    }

    /// <summary>A box reaching the level: from below its floor up to above it, or standing on it (a stair rising from
    /// it, one arriving at it, a shaft through it).</summary>
    private static bool Reaches((XYZ Min, XYZ Max) b, double z, double above, double below) =>
        b.Min.Z <= z + above && b.Max.Z >= z - below;

    /// <summary>A floor whose top is at the level (within 1.5 ft below to 1 ft above: a slab, a raised floor).</summary>
    private static bool TopNear((XYZ Min, XYZ Max) b, double z) => b.Max.Z >= z - 1.5 && b.Max.Z <= z + 1.0;

    /// <summary>The area's point inside within the box's plan.</summary>
    private static bool Under((XYZ Min, XYZ Max) b, UV p) => p.U >= b.Min.X && p.U <= b.Max.X && p.V >= b.Min.Y && p.V <= b.Max.Y;

    /// <summary>A box over the area: its centre or a corner (drawn in a tenth) inside the area's loops, or the area's
    /// point inside within the box's plan.</summary>
    private static bool Over((XYZ Min, XYZ Max) b, List<IReadOnlyList<P2>> loops, UV inside)
    {
        if (Under(b, inside))
            return true;
        double cx = (b.Min.X + b.Max.X) / 2, cy = (b.Min.Y + b.Max.Y) / 2, dx = (b.Max.X - b.Min.X) * 0.4, dy = (b.Max.Y - b.Min.Y) * 0.4;
        return new[] { (cx, cy), (cx - dx, cy - dy), (cx + dx, cy - dy), (cx + dx, cy + dy), (cx - dx, cy + dy) }
            .Any(c => PlaceRooms.Inside(loops, c.Item1, c.Item2));
    }

    /// <summary>The Room of another level, in the phase checked, whose height takes in the area's point a foot above its
    /// level (Revit's own GetRoomAtPoint: the room's volume), as "“Bar” on 1st floor"; null when none does.</summary>
    private static string? RoomOver(Document doc, Phase phase, Level level, UV p)
    {
        try
        {
            return doc.GetRoomAtPoint(new XYZ(p.U, p.V, level.ProjectElevation + 1.0), phase) is { } room && room.LevelId != level.Id
                ? $"“{room.Name}” on {room.Level?.Name ?? "another level"}" : null;
        }
        catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.ArgumentException)
        {
            return null;
        }
    }

    /// <summary>The project's user worksets that are closed (their Rooms aren't loaded: Gordium can't see them).</summary>
    private static List<string> ClosedWorksets(Document doc) =>
        !doc.IsWorkshared ? []
        : new FilteredWorksetCollector(doc).OfKind(WorksetKind.UserWorkset).ToWorksets().Where(w => !w.IsOpen).Select(w => w.Name).ToList();

    /// <summary>The linked models that could hold Rooms Gordium doesn't read: one not loaded, or one holding Rooms.</summary>
    private static List<string> LinksWithRooms(Document doc) =>
        new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>()
            .Where(li => li.GetLinkDocument() is not { } linked
                         || new FilteredElementCollector(linked).OfCategory(BuiltInCategory.OST_Rooms).WhereElementIsNotElementType().GetElementCount() > 0)
            .Select(li => li.Name).Distinct().ToList();

    /// <summary>Places a Room in each area of <paramref name="rows"/>, found again by its id on its level, named as the
    /// list says (blank: Revit's own), in one transaction named <see cref="PlaceRooms.Transaction"/>. An area not found
    /// again, or one Revit refuses a Room in, is said and left as it is (the Room made for it taken away again); the rest
    /// are placed. Nothing is committed when none is placed.</summary>
    internal static (int Placed, List<string> Refused, string Status) Place(Document doc, IReadOnlyList<RoomChosen> rows, List<string> log)
    {
        var refused = new List<string>();
        var phase = doc.Phases.Cast<Phase>().LastOrDefault();
        if (phase is null)
            return (0, ["the model has no phase"], "Nothing");
        var toShared = RevitRead.InternalToShared(doc);
        var placed = 0;
        using var t = new Transaction(doc, PlaceRooms.Transaction);
        t.Start();
        try
        {
            foreach (var level in rows.GroupBy(r => r.LevelId, StringComparer.Ordinal))
            {
                if (doc.GetElement(level.Key) is not Level lv)
                {
                    refused.AddRange(level.Select(r => $"{r.Name ?? "a Room"}: its level is gone"));
                    continue;
                }
                // the level's circuits found once, before any Room is placed on it (Revit works them out again only
                // on a commit), each by its id
                var at = Matching(doc, phase, lv, toShared, level.Select(r => r.AreaId).ToHashSet(StringComparer.Ordinal), log)
                    .ToDictionary(m => m.Key, m => m.Circuit, StringComparer.Ordinal);
                foreach (var r in level.DistinctBy(r => r.AreaId))
                {
                    if (!at.TryGetValue(r.AreaId, out var circuit))
                    {
                        refused.Add($"{r.Name ?? "a Room"} on {lv.Name}: the area couldn't be found again");
                        continue;
                    }
                    Room? room = null;
                    try
                    {
                        room = doc.Create.NewRoom(phase);
                        doc.Create.NewRoom(room, circuit);
                        if (r.Name is { } name)
                            room.Name = name;
                        placed++;
                    }
                    catch (Exception x) when (x is Autodesk.Revit.Exceptions.ApplicationException or Autodesk.Revit.Exceptions.ArgumentException
                                                   or Autodesk.Revit.Exceptions.InvalidOperationException)
                    {
                        // never a Room left behind that the list didn't show: unplaced, or placed but not named as
                        // listed, the Room made for it is taken away again
                        if (room is { IsValidObject: true })
                            doc.Delete(room.Id);
                        refused.Add($"{r.Name ?? "a Room"} on {lv.Name}: Revit refused it ({x.Message})");
                    }
                }
            }
            if (placed == 0)
            {
                t.RollBack();
                return (0, refused, "Nothing");
            }
            return (placed, refused, t.Commit().ToString());
        }
        finally
        {
            if (t.HasStarted() && !t.HasEnded())
                t.RollBack();
        }
    }
}
