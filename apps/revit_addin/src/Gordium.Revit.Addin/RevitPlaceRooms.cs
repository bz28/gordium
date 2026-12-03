using System.Globalization;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Gordium.Revit.Reading;

namespace Gordium.Revit.Addin;

/// <summary>
/// "Place Rooms for me" in Revit (<see cref="PlaceRooms"/> holds every decision, Revit-free): the card's enclosed areas
/// found again, on their level, in the phase Gordium checks (the last phase, as <see cref="RevitInterior"/> reads the
/// rooms and the areas), by the same id the reader gave them (<see cref="InteriorReader.AreaKey"/>); each outlined by a
/// Room placed in it for the moment, with the text notes drawn in the level's floor plans inside it, and whether a
/// stair or a shaft opening stands in it, all inside a transaction always rolled back (nothing changes). Then, after
/// the architect's list, a Room placed in each area ticked, named as the list says, in one transaction (one Ctrl+Z).
/// </summary>
internal static class RevitPlaceRooms
{
    /// <summary>What was found: the rows, the phase's name, and how many of the card's areas weren't found again.</summary>
    internal sealed record Found(IReadOnlyList<RoomProposal> Rows, string? Phase, int NotFound);

    /// <summary>Finds the card's <paramref name="areas"/> again and proposes a Room in each (rolled back: the model is
    /// left as it was). An area whose level is gone, whose id no room-less area on its level has now, or that Revit
    /// refuses a Room in, is counted as not found, never proposed on a guess.</summary>
    internal static Found Propose(Document doc, IReadOnlyList<AreaToPlace> areas, List<string> log)
    {
        var phase = doc.Phases.Cast<Phase>().LastOrDefault();
        var wanted = areas.Where(a => a.LevelId is not null).Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
        if (phase is null || wanted.Count == 0 || doc.IsReadOnly)
            return new Found([], phase?.Name, wanted.Count);
        var toShared = RevitRead.InternalToShared(doc);
        var notes = NotesByLevel(doc);
        var standing = StairsAndShafts(doc);
        var rows = new List<RoomProposal>();
        using var t = new Transaction(doc, PlaceRooms.LookTransaction);
        if (!doc.IsModifiable)
            t.Start();
        try
        {
            foreach (var levelId in areas.Select(a => a.LevelId).OfType<string>().Distinct(StringComparer.Ordinal).ToList())
            {
                if (doc.GetElement(levelId) is not Level level)
                {
                    log.Add($"level {levelId}: not in the model");
                    continue;
                }
                var matched = Matching(doc, phase, level, toShared, wanted, log);
                var outlines = Outlines(doc, level, phase, matched.Select(m => (m.Key, m.Circuit)).ToList(), log);
                var levelNotes = notes.Where(n => Math.Abs(n.Elevation - level.ProjectElevation) < SameHeight).SelectMany(n => n.Notes).ToList();
                foreach (var (key, _, _, inside) in matched)
                {
                    if (!outlines.TryGetValue(key, out var outline))
                        continue;                                  // Revit refuses a Room in it: not proposed
                    var (loops, roomArea) = outline;
                    var here = levelNotes.Where(p => PlaceRooms.Inside(loops, p.X, p.Y)).ToList();
                    var holds = standing.Any(s => Spans(s.Box, level.ProjectElevation) && Over(s.Box, loops, inside));
                    var notStory = level.get_Parameter(Marks.NotAStory.Guid) is { HasValue: true } mark && mark.AsInteger() == 1;
                    rows.Add(PlaceRooms.Propose(key, level.UniqueId, level.Name, roomArea, here, inside.U, inside.V, holds, notStory));
                }
            }
        }
        finally
        {
            if (t.HasStarted() && !t.HasEnded())
                t.RollBack();
        }
        return new Found(PlaceRooms.Ordered(rows, areas), phase.Name, wanted.Count - rows.Count);
    }

    /// <summary>The level's circuits with no Room whose id is one of <paramref name="wanted"/>: the id, the circuit (taken
    /// afresh from the level's topology, never one held across a change), its area, and its point inside (internal
    /// feet), in the list's order.</summary>
    private static List<(string Key, PlanCircuit Circuit, double Area, UV Inside)> Matching(Document doc, Phase phase, Level level,
                                                                                         Reading.Transform3 toShared, HashSet<string> wanted, List<string> log)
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
        for (var k = 0; k < circuits.Count; k++)
        {
            var c = circuits[k];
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
            if (uv is not null && wanted.Contains(key))
                found.Add((key, c, c.Area, uv));
        }
        return found;
    }

    /// <summary>Each area's boundary loops (internal feet, every loop: its islands too) and Revit's area for a Room in
    /// it, by its id: a Room placed in each for the moment, all of the level's at once (one regeneration, as the reader
    /// outlines them: RevitInterior.OutlinesTogether), inside a <c>SubTransaction</c> always rolled back. A Room never
    /// bounds another, so each outline is the one its Room alone gives. An area Revit refuses a Room in (a sliver with
    /// no room in it, a level with no plan view) is left out: never proposed.</summary>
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
                    log.Add($"{level.Name}: {key}: a Room in it has no boundary (area {room.Area:0.##})");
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

    /// <summary>Two levels within this of each other are one floor (Auburn's "Level 1" and "First Floor", both at
    /// 0 ft): a note drawn in either's plan is looked for in the other's areas.</summary>
    private const double SameHeight = 0.01;

    /// <summary>Every text note drawn in a floor plan (or an area plan), by its plan's level and that level's height,
    /// where its text sits (internal feet). A note in a ceiling plan, a section, a drafting view or a sheet names no
    /// room on the level.</summary>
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

    /// <summary>Every stair and shaft opening's box (internal feet): an area one stands in starts unticked.</summary>
    private static List<(BoundingBoxXYZ Box, string What)> StairsAndShafts(Document doc)
    {
        var found = new List<(BoundingBoxXYZ, string)>();
        foreach (var (cat, what) in new[] { (BuiltInCategory.OST_Stairs, "stair"), (BuiltInCategory.OST_ShaftOpening, "shaft opening") })
            foreach (var e in new FilteredElementCollector(doc).OfCategory(cat).WhereElementIsNotElementType().ToElements())
                if (e.get_BoundingBox(null) is { } box)
                    found.Add((box, what));
        return found;
    }

    /// <summary>A box reaching the level: from below its floor up to above it, or standing on it (a stair rising from
    /// it, one arriving at it, a shaft through it).</summary>
    private static bool Spans(BoundingBoxXYZ box, double elevation)
    {
        var (lo, hi) = Z(box);
        return lo <= elevation + 1.0 && hi >= elevation - 0.1;
    }

    private static (double Lo, double Hi) Z(BoundingBoxXYZ b)
    {
        var a = b.Transform.OfPoint(b.Min).Z;
        var c = b.Transform.OfPoint(b.Max).Z;
        return (Math.Min(a, c), Math.Max(a, c));
    }

    /// <summary>A box over the area: its centre or a corner (drawn in a tenth) inside the area's loops, or the area's
    /// point inside within the box's plan.</summary>
    private static bool Over(BoundingBoxXYZ b, List<IReadOnlyList<P2>> loops, UV inside)
    {
        var p = b.Transform.OfPoint(b.Min);
        var q = b.Transform.OfPoint(b.Max);
        double x0 = Math.Min(p.X, q.X), x1 = Math.Max(p.X, q.X), y0 = Math.Min(p.Y, q.Y), y1 = Math.Max(p.Y, q.Y);
        if (inside.U >= x0 && inside.U <= x1 && inside.V >= y0 && inside.V <= y1)
            return true;
        double cx = (x0 + x1) / 2, cy = (y0 + y1) / 2, dx = (x1 - x0) * 0.4, dy = (y1 - y0) * 0.4;
        return new[] { (cx, cy), (cx - dx, cy - dy), (cx + dx, cy - dy), (cx + dx, cy + dy), (cx - dx, cy + dy) }
            .Any(c => PlaceRooms.Inside(loops, c.Item1, c.Item2));
    }

    /// <summary>Places a Room in each area of <paramref name="rows"/>, found again by its id on its level, named as the
    /// list says (blank: Revit's own), in one transaction named <see cref="PlaceRooms.Transaction"/>. An area not found
    /// again, or one Revit refuses a Room in, is said and left as it is; the rest are placed. Nothing is committed when
    /// none is placed.</summary>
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
