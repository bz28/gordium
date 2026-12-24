using System.Globalization;
using System.Text.Json.Nodes;

namespace Gordium.Revit.Reading;

/// <summary>
/// The escape routes' part of the interior description (docs/revit/revit_interior_reading_design.md, section 10; the
/// keys: docs/interior/interior_description_format.md, "The route additions"): each story's levels, each room's use,
/// lock and pass-through marks, holes and obstructions, each door's place in its wall, the rooms it joins and which
/// exit it is, and the passages where two rooms meet with no wall. The route code reads them
/// (<c>model_measurement.routes.floor</c>). The one rule, as everywhere in the reader: a value is sent only when it is
/// read exactly; anything else is left out with its reason in <see cref="InteriorReadResult.Notes"/>, and a key left
/// out is "not read" (the route code then measures nothing it could get wrong), never a default.
/// </summary>
public static class RouteReader
{
    /// <summary>IBC 1003.3.1, headroom: "Protruding objects are permitted to extend below the minimum ceiling height
    /// ... provided a minimum headroom of 80 inches (2032 mm) shall be provided for any walking surface". Anything in
    /// a room lower than this stands in a route's way (ft).</summary>
    public const double Headroom = 80.0 / 12;

    /// <summary>The far side of a door that opens to no room.</summary>
    public const string Outside = "outside";

    private const double S = InteriorReader.Sixteenth;

    /// <summary>The least floor a door opens onto, sq ft: its narrowest clear width the route code reads (24 in) by an
    /// inch beyond its wall's face. An enclosed area with no Room smaller than this (a sliver between two walls drawn face
    /// to face, which Revit can't outline: the Children's Odyssey's two, 0 sq ft) can't be what is beyond a door, so it
    /// never stops a door's far side being read as outside; any larger one not outlined does.</summary>
    public const double SmallestBeyond = 2.0 * (1.0 / 12);

    /// <summary>How far the middle of the opening a door takes in its wall (the opening it cuts; only when no cut is found,
    /// what is drawn of it strictly between the wall's faces) may be from where the door is placed, ft: 1 in; farther,
    /// its clear opening isn't placed.</summary>
    public const double CentreAgree = 1.0 / 12;

    /// <summary>How much wider than the door (its type's width or its clear width, the larger) the opening it takes in its
    /// wall may be (the opening it cuts; only when no cut is found, what is drawn of it strictly between the wall's
    /// faces), ft: 8 in, two frame jambs of up to 4 in each; wider is a sidelight or a pocket.</summary>
    public const double FrameAllowance = 8.0 / 12;

    /// <summary>What stands in a route's way, by Revit category (the format's kinds: casework, furniture, equipment,
    /// fixture), with whether it is fixed in place: <see cref="CategoryRoles"/>' rows that stand on a floor
    /// (<see cref="FloorRole.Stands"/>). An element of any other category within <see cref="Headroom"/> of a room's
    /// floor over it leaves the room's obstructions not read (section 10: an unknown solid is never ignored).</summary>
    public static readonly IReadOnlyDictionary<string, (string Kind, bool Fixed)> ObstructionKinds =
        CategoryRoles.Table.Where(x => x.Value.Floor == FloorRole.Stands)
                     .ToDictionary(x => x.Key, x => (x.Value.Kind!, x.Value.Fixed), StringComparer.Ordinal);

    /// <summary>A wall standing in a room without bounding it (a room that isn't a sleeping room keeps its floor, section
    /// 10): the format has no wall kind, so it is sent as a fixed fixture, its footprint taken out of the floor.</summary>
    public static readonly (string Kind, bool Fixed) StandingWall = ("fixture", true);

    /// <summary>A Revit stair standing in the room, or a railing on one (a stair enclosure holds its stair), and an
    /// opening in a room's floor a stair passes through: sent as a fixed fixture, as a standing wall is.</summary>
    public static readonly (string Kind, bool Fixed) StandingStair = ("fixture", true);

    /// <summary>A plumbing fixture drawn in 2D alone smaller than this both ways (ft) is walked over: a floor drain, a
    /// cleanout, flush with the floor (12 in), except in a room marked a corridor or with no use read (RT-32: a plan
    /// symbol has no height, so a wall-hung eyewash can't be told from a drain; there it is sent with its drawing).
    /// Every other plan-only symbol over a room's floor is sent with its plan drawing (the plan-symbol PR), never stood
    /// in the way by its extents (merge train 8: they hide floor).</summary>
    public const double Symbol = 1.0;

    /// <summary>How far above the floor (ft) the lowest of a thing standing in a room may be and still stand on the floor
    /// (a glide, a leveller): 1 in. Higher, a person may be under it, so where it stands isn't read, unless all of it
    /// over the floor stands over what reaches the floor (a wall cabinet over a base cabinet: GOD-14).</summary>
    public const double OnFloor = 1.0 / 12;

    /// <summary>How high (ft) a top of a thing standing in a room is looked at as one a person may stand on (a platform,
    /// a stage, a low wide box): 4 ft. A top no higher, open above within the band (no more of the thing over it), with
    /// a part 24 in or more across both ways, refuses the room's obstructions: it may be floor someone stands on.</summary>
    public const double PlatformTop = 4.0;

    // ---- a room's marks ---------------------------------------------------------------------------------------

    /// <summary>A room's use, lock and pass-through marks: each sent only as the architect set it (a word through
    /// <see cref="RoomUses"/>); unset or not a word Gordium reads, left out (the room is then end-only: a route may
    /// start in it, never cross it).</summary>
    internal static void RoomMarks(RoomMarks r, JsonObject room, List<InteriorNote> notes)
    {
        if (r.Use is { } use)
            room["use"] = use;
        else
            notes.Add(new(r.Id, "use", r.UseWord is null
                ? Marks.Use.Name + " is not set: an escape route never passes through it"
                : $"{Marks.Use.Name} is \"{r.UseWord}\", not one of Gordium's ({RoomUses.Table.Listed}): an escape route never passes through it"));
        if (r.Lockable is { } lockable)
            room["lockable"] = lockable;
        else
            notes.Add(new(r.Id, "lockable", Marks.CanBeLocked.Name + " is not set: an escape route never passes through it"));
        if (r.PassThrough is { } through)
            room["pass_through"] = through;
        // a corridor too: left blank, routes/floor.py never crosses it (decision 1a), so its note is said (review round 5)
        else
            notes.Add(new(r.Id, "pass_through", Marks.PassThrough.Name + " is not set: an escape route never passes through it"));
        // the architect's statement that nobody occupies the room (route note decision 1b): sent as marked; unset is
        // left out, and the room is occupied (measured), so no note: blank is the usual answer
        if (r.NotOccupied is { } notOccupied)
            room["not_occupied"] = notOccupied;
        // in the work area (Gordium: Work area, EBCNYS 202): sent as marked, blank left out (not known), no note: only
        // work on an existing building reads it (design_checker/existing_work.py work_area_share)
        if (r.WorkArea is { } workArea)
            room["in_work_area"] = workArea;
        // in an addition to an existing house (Gordium: Addition, RCNYS R202 ADDITION): sent as marked, blank left out
        // (not known), no note: only work on an existing house reads it (model_measurement/interior/work_area.py)
        if (r.Addition is { } addition)
            room["in_addition"] = addition;
        // the group it had before a change of occupancy (Gordium: Previous occupancy group, EBCNYS Table 1011.5): one of
        // the Building Code's groups as the book writes it; a word that isn't one is sent as typed and said, so the
        // checker reads the room's part as not known (design_checker/existing_work.py); blank is left out, no note
        if (r.PreviousGroup is { } before)
        {
            if (OccupancyGroupWords.Parse(before) is [var group])
                room["previous_occupancy_group"] = group;
            else
            {
                room["previous_occupancy_group"] = before;
                notes.Add(new(r.Id, "previous_occupancy_group", $"{Marks.PreviousOccupancyGroup.Name} is \"{before}\", not one of the Building Code's groups ({OccupancyGroupWords.Listed}): sent as typed, so its part of the change of occupancy needs review"));
            }
        }
        // its Table 1004.5 function (the Building Code's occupant loads): one of Gordium's words as the table's row; a
        // word not in the list is sent as typed, so the checker says it and leaves the room's load, and its story's, not
        // worked out (the format's rule) and still sees a function stated on a corridor or an exit: never dropped, which
        // would read a closet or toilet as holding no load of its own (review round 7); blank is the usual answer
        if (r.Function is { } function)
            room["function"] = function;
        else if (r.FunctionWord is { } typed)
        {
            room["function"] = typed;
            notes.Add(new(r.Id, "function", $"{Marks.RoomFunction.Name} is \"{typed}\", not one of Table 1004.5's functions Gordium lists: sent as typed, so its occupant load and its story's need review"));
        }
        // the dwelling unit it belongs to (Gordium: Unit): sent as typed, trimmed, so the route code counts a story's
        // units from the names (one naming two units, or names the drawing disagrees with, it says); blank is left out
        if (r.Unit is { } unit)
            room["unit"] = unit;
        // a corridor's walls as the architect states them (the egress UI audit's finding 5): the rating in minutes, sent
        // in hours; a negative count is no rating Gordium reads (left out, and said); blank is left out (not stated)
        if (r.FireRatingMinutes is { } minutes)
        {
            if (minutes >= 0)
                room["fire_rating_hours"] = minutes / 60.0;
            else
                notes.Add(new(r.Id, "fire_rating_hours", $"{Marks.CorridorFireRating.Name} is {minutes}, not a rating in minutes: left out"));
        }
        if (r.SmokePartitions is { } smoke)
            room["walls_smoke_partitions"] = smoke;
    }

    /// <summary>For a room a door marked an exit enclosure or exit passageway touches: each piece of its boundary's
    /// wall type's Fire Rating as typed, or null where the piece isn't a wall of this model enclosing the story there
    /// (a room separation line, a curtain wall, a wall in a linked model, a column, a wall stopping below the floor
    /// above or raised off the floor, one with an edited profile, one an opening is cut through, a blank rating)
    /// (<c>boundary_ratings</c>). Whether every piece is such a wall and the floor above is drawn over it all
    /// (<c>Enclosing</c>, PR E) is kept as evidence only, never sent: the walls rule's pass waits on a proof that
    /// survives review.
    /// The checker takes the least only where every piece reads (model_measurement/routes _enclosure_rating); here
    /// nothing is decided. Every room's pieces, as read, are kept as evidence (<c>room_boundaries</c>), so a real
    /// model shows which walls were refused and why. Not sent where the walls or the room's boundary weren't read.</summary>
    internal static void BoundaryRatings(IReadOnlySet<string> exits, InteriorRecords records, RoomRecord rec, JsonObject room,
                                         List<InteriorNote> notes, JsonObject? evidence = null)
    {
        var touches = records.Openings.Any(o => exits.Contains(o.UniqueId) && (o.FromRoom == rec.UniqueId || o.ToRoom == rec.UniqueId));
        var (pieces, why) = Enclosing(records, rec);
        if (evidence is not null)
        {
            var seen = evidence["room_boundaries"] as JsonObject ?? new JsonObject();
            evidence["room_boundaries"] = seen;
            seen[rec.UniqueId] = new JsonObject
            {
                ["name"] = room["name"]?.GetValue<string>(), ["level"] = rec.Level,
                ["complete"] = pieces is not null && pieces.All(x => x.Why is null) && why is null,
                ["why"] = why,
                ["pieces"] = pieces is null ? null : new JsonArray(pieces.Select(x => (JsonNode)new JsonObject
                {
                    ["element"] = x.Element, ["rating"] = x.Rating, ["why"] = x.Why,
                }).ToArray()),
            };
        }
        if (!touches)
            return;
        if (pieces is null)
        {
            notes.Add(new(rec.UniqueId, "boundary_ratings", why + ", so its enclosure's rating isn't stated"));
            return;
        }
        room["boundary_ratings"] = new JsonArray(pieces.Select(x => x.Why is null && x.Rating is { } r ? JsonValue.Create(r) : null)
                                                       .Select(v => (JsonNode?)v).ToArray());
        // the proof itself (Enclosing) is kept as evidence only (room_boundaries, above): never sent as
        // boundary_walls_complete, so the walls rule never passes on it. Five rounds of review each found shapes it
        // missed (the last: a stair rising through a floor drawn with no opening, a corner hole under 2 in, a slanted
        // wall); it ships as groundwork, with every shape it missed listed in docs (the coordinator's rule, PR E)
    }

    /// <summary>A piece of a room's boundary as the enclosure check reads it: the element bounding it there, its wall
    /// type's Fire Rating, and why it doesn't enclose the story there (null: it does).</summary>
    internal sealed record EnclosingPiece(string? Element, string? Rating, string? Why);

    /// <summary>Each piece of the room's boundary, and whether it is a wall of this model from the room's floor to the
    /// floor above (PR E's proof); or null pieces with why the room's walls can't be read at all. A piece encloses the
    /// story only where it is a wall of this model (never a room separation line, a column, a wall in a linked
    /// model), not a curtain wall, standing on the room's floor and reaching the floor above (the next level holding
    /// rooms over this one, review rounds of PR D; 1/4 in of slack), its profile not edited and no opening cut
    /// through it; and the pieces' ends meet all round (each loop closed). Why the whole room isn't read: no walls
    /// or boundary read; a room taller than its story or of no height given; the top story (its roof isn't told from
    /// a ceiling's level).</summary>
    internal static (List<EnclosingPiece>? Pieces, string? Why) Enclosing(InteriorRecords records, RoomRecord rec)
    {
        if (records.WallRatings is not { } walls || rec.Boundary is not { Count: > 0 } loops || loops[0].Count == 0)
            return (null, "the walls bounding it, or its boundary, weren't read");
        // a room drawn taller than its story (a stair drawn as one room up the building): its walls are read on its own
        // level only (review round 1 of PR D); its height not given, the same
        var next = records.Levels?.Select(l => l.Elevation).Where(e => rec.LevelElevation is { } at && e > at + 1e-6)
            .DefaultIfEmpty(double.PositiveInfinity).Min();
        if (rec.UnboundedHeight is not { } height || rec.LevelElevation is not { } level || next is not { } top
            || level + (rec.BaseOffset ?? 0) + height > top + 1.0 / 48)
            return (null, "the room's height isn't given, or reaches past the next level: its walls on the stories above aren't read");
        // the floor above: the next level whose rooms stand over this one (never a datum between, a mezzanine holding
        // rooms elsewhere, nor the room's own top, drawn 8 ft tall by default: review rounds of PR D); on the top story
        // no level tells the roof from a ceiling's datum, so nothing is read
        // the story above: the lowest level whose rooms, in this room's phase and in the main model or its own design
        // option, cover this room's plan (points just inside each side, by the rooms' own outlines, never a rectangle
        // round them: an L-shaped room wrapping the stair isn't over it; the final skeptics' check of PR E)
        var points = InsidePoints(loops);
        if (points.Count == 0)
            return (null, "the room's plan couldn't be read for what stands over it");
        var above = (records.Levels ?? []).Where(l => l.Elevation > level + 1e-6).OrderBy(l => l.Elevation).ToList();
        double? found = null;
        foreach (var l in above)
        {
            var over = records.Rooms.Where(r => r.LevelId == l.UniqueId && r.UniqueId != rec.UniqueId && r.Phase == rec.Phase
                                                && (r.Option is null || r.Option == rec.Option)
                                                && r.Boundary is { Count: > 0 }).ToList();
            var covered = points.Count(p => over.Any(r => Inside(r.Boundary!, p)));
            if (covered == points.Count)
            {
                found = l.Elevation;
                break;
            }
            // a level between whose rooms stand over part of it (a loft inside the stair, open to it): never skipped
            // to a level above (the floor-above check's skeptics, PR E)
            if (covered > 0)
                return (null, "a room on the level above stands over only part of it (a loft or landing room open to it): what encloses it there isn't known");
        }
        if (found is not { } roomTop)
            return (null, "no story above it holds rooms over it all (the top story: its roof isn't told from a ceiling's level): whether its walls reach the floor or roof above isn't known");
        var floor = level + (rec.BaseOffset ?? 0);
        // a room above is no floor above: Revit's rooms don't see a floor's openings, so a room over an open-to-below
        // void or a ramp coming up through the floor covers it all the same (the repeat skeptics' check of PR E). The
        // floor above is shown only where a floor or roof drawn in the room's design option (or the main model), not
        // demolished, has a level face within a slab's depth of that level covering every point, by its own outline
        // with its openings cut out; a face with a curved edge (a round opening) isn't read exactly, so it shows nothing
        var capped = Capped(rec, loops, points, roomTop);
        var pieces = new List<EnclosingPiece>();
        foreach (var seg in loops.SelectMany(l => l))
        {
            string? why;
            WallRating? w = null;
            if (seg.Element is not { } id)
                why = "a piece of its boundary is no element (a gap)";
            else if (!walls.TryGetValue(id, out w))
                why = "a piece of its boundary isn't a wall of this model (a room separation line, a column, a wall in a linked model)";
            else if (w.Curtain)
                why = "a piece is a curtain wall";
            else if (w.Top is not { } t || t < roomTop - 1.0 / 48)
                why = "a wall stops below the floor above, or its top isn't known (its profile is edited)";
            else if (w.Bottom is not { } b || b > floor + 1.0 / 48)
                why = "a wall is raised off the room's floor, or its base isn't known";
            else if (w.Cut)
                why = "an opening is cut through a wall";
            else
                why = null;
            pieces.Add(new(seg.Element, w?.FireRating, why));
        }
        // refused explicitly, never left to geometry (the coordinator's last check of PR E): a model with design options
        // (what another option opens or closes isn't in the geometry read), and a Shaft Opening whose box reaches over
        // the room's plan at the floor above, however the floor's faces read
        if (records.HasDesignOptions is not false)
            return (pieces, "the model has design options (or they couldn't be told): what another option opens or closes over it isn't read");
        if (records.ShaftOpenings is not { } shafts)
            return (pieces, "the shaft openings couldn't be listed");
        var (bx0, by0, bx1, by1) = (loops.SelectMany(l => l).Min(g => Math.Min(g.Start.X, g.End.X)), loops.SelectMany(l => l).Min(g => Math.Min(g.Start.Y, g.End.Y)),
                                    loops.SelectMany(l => l).Max(g => Math.Max(g.Start.X, g.End.X)), loops.SelectMany(l => l).Max(g => Math.Max(g.Start.Y, g.End.Y)));
        if (shafts.Any(sh => sh.Transform is not null
                             || (sh.Min.X < bx1 && sh.Max.X > bx0 && sh.Min.Y < by1 && sh.Max.Y > by0 && sh.Min.Z <= roomTop + 1.0 / 48 && sh.Max.Z >= roomTop - 3)))
            return (pieces, "a shaft opening reaches over it at the floor above");
        if (Math.Abs(rec.BaseOffset ?? 1) > 1.0 / 48)
            return (pieces, "the room starts off its level (a base offset), so the floor under its walls isn't known");
        if (!capped)
            return (pieces, "no floor or roof is drawn over all of it at the floor above (an opening in it, a ramp or stair coming up through it, or none drawn)");
        // the pieces' ends meet all round: each loop closed, each piece's end the next one's start
        foreach (var loop in loops)
            for (var n = 0; n < loop.Count; n++)
            {
                var a = loop[n].End;
                var b = loop[(n + 1) % loop.Count].Start;
                if (Math.Abs(a.X - b.X) > 1.0 / 48 || Math.Abs(a.Y - b.Y) > 1.0 / 48)
                    return (pieces, "its boundary's pieces don't meet all round (a gap)");
            }
        return (pieces, null);
    }

    /// <summary>Whether a floor or roof over the room (<see cref="RoomRecord.Over"/>) covers the whole of it at the floor
    /// above: its top faces level and at that level (1/4 in), every edge straight, openings cut out (even-odd over each
    /// face's loops), in the room's design option or the main model, not demolished, not divided into parts, its
    /// geometry read. The whole room, never a few points: every point just inside each of its sides is covered, and
    /// along every edge of those faces that crosses the room, the room on both sides of the edge is covered too (an
    /// uncovered part of the room is bounded inside it by such an edge, so a hole of any size, a gap between two slabs
    /// or a slab stopping short shows; the floor-above check's skeptics, PR E).</summary>
    internal static bool Capped(RoomRecord rec, IReadOnlyList<IReadOnlyList<BoundarySegmentRecord>> loops,
                                List<(double X, double Y)> points, double roomTop)
    {
        if (rec.Over is not { } over || points.Count == 0)
            return false;
        var faces = over.Where(e => e.BuiltInCategory is "OST_Floors" or "OST_Roofs" && !e.GeometryFailed && !e.HasParts
                                    && e.PhaseDemolished is null && (e.DesignOption is null || e.DesignOption == rec.Option)
                                    && e.Faces is { Count: > 0 })
            .SelectMany(e => e.Faces!)
            .Where(f => f.Planar && f.Normal.Z > 0.999 && f.Loops.Count > 0 && f.Loops.All(l => l.Count >= 3 && l.All(c => c.IsLine))
                        && f.Points.Count > 0 && f.Points.All(p => Math.Abs(p.Z - roomTop) <= 1.0 / 48))
            .ToList();
        bool Covered((double X, double Y) p) => faces.Any(f => InFace(f, p));
        if (!points.All(Covered))
            return false;
        const double step = 0.25, off = 1.0 / 96;
        foreach (var loop in faces.SelectMany(f => f.Loops))
            for (var n = 0; n < loop.Count; n++)
            {
                var (a, b) = (loop[n].Start, loop[(n + 1) % loop.Count].Start);
                var (dx, dy) = (b.X - a.X, b.Y - a.Y);
                var len = Math.Sqrt(dx * dx + dy * dy);
                if (len < 1e-9)
                    continue;
                var (nx, ny) = (-dy / len * off, dx / len * off);
                var count = Math.Max(2, (int)Math.Ceiling(len / step));
                for (var k = 0; k <= count; k++)
                {
                    var t = (k + 0.5) / (count + 1);
                    var q = (a.X + dx * t, a.Y + dy * t);
                    foreach (var o in new[] { (q.Item1 + nx, q.Item2 + ny), (q.Item1 - nx, q.Item2 - ny) })
                        if (Inside(loops, o) && !Covered(o))
                            return false;
                }
            }
        return true;
    }

    private static bool InFace(SurfaceRecord f, (double X, double Y) p)
    {
        var inside = false;
        foreach (var loop in f.Loops)
            for (var n = 0; n < loop.Count; n++)
            {
                var (a, b) = (loop[n].Start, loop[(n + 1) % loop.Count].Start);
                if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < a.X + (p.Y - a.Y) * (b.X - a.X) / (b.Y - a.Y))
                    inside = !inside;
            }
        return inside;
    }

    /// <summary>A point just inside each side of the room (6 in in from its middle, on the side the room is), each one
    /// inside the room by its own outline; empty where none can be found.</summary>
    internal static List<(double X, double Y)> InsidePoints(IReadOnlyList<IReadOnlyList<BoundarySegmentRecord>> loops)
    {
        var out_ = new List<(double, double)>();
        foreach (var seg in loops.SelectMany(l => l))
        {
            var (mx, my) = ((seg.Start.X + seg.End.X) / 2, (seg.Start.Y + seg.End.Y) / 2);
            var (dx, dy) = (seg.End.X - seg.Start.X, seg.End.Y - seg.Start.Y);
            var len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1e-6)
                continue;
            foreach (var side in new[] { 1.0, -1.0 })
            {
                var p = (mx - side * dy / len * 0.5, my + side * dx / len * 0.5);
                if (Inside(loops, p))
                {
                    out_.Add(p);
                    break;
                }
            }
        }
        return out_;
    }

    /// <summary>Whether a plan point is inside a room's boundary: inside its loops by the even-odd rule (a hole in it,
    /// a column or chase, is outside), each segment taken as the straight line between its ends.</summary>
    internal static bool Inside(IReadOnlyList<IReadOnlyList<BoundarySegmentRecord>> loops, (double X, double Y) p)
    {
        var inside = false;
        foreach (var seg in loops.SelectMany(l => l))
        {
            var (ax, ay, bx, by) = (seg.Start.X, seg.Start.Y, seg.End.X, seg.End.Y);
            if ((ay > p.Y) != (by > p.Y) && p.X < ax + (p.Y - ay) * (bx - ax) / (by - ay))
                inside = !inside;
        }
        return inside;
    }


    // ---- everything else, once the rooms and doors are read ----------------------------------------------------

    internal static void Add(RevitModel model, InteriorRecords records, JsonObject interior,
                             Dictionary<string, InteriorReader.RoomPlan> plans, List<InteriorNote> notes, JsonObject evidence)
    {
        // each door's place in its wall as read, sent or not (the trial's record that it can be read)
        var routeEvidence = new JsonObject();
        evidence["route_doors"] = routeEvidence;
        var levels = records.Levels?.GroupBy(l => l.UniqueId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var used = new HashSet<string>(StringComparer.Ordinal);
        string? Level(string part, string? id, string field = "level")
        {
            var why = levels is null ? "the model's levels weren't read"
                : id is null ? "its level couldn't be read"
                : !levels.ContainsKey(id) ? "its level isn't one of the model's levels" : null;
            if (why is not null)
            {
                notes.Add(new(part, field, why + ": its story's escape routes aren't measured"));
                return null;
            }
            used.Add(id!);
            return id;
        }

        var roomObjects = interior["rooms"]?.AsArray().Select(x => x!.AsObject()).ToList() ?? [];
        var roomLevel = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var room in roomObjects)
        {
            var id = room["id"]!.GetValue<string>();
            var rec = records.Rooms.FirstOrDefault(x => x.UniqueId == id);
            if (Level(id, rec?.LevelId) is { } level)
                room["level"] = level;
            roomLevel[id] = rec?.LevelId;
            if (!plans.TryGetValue(id, out var plan))
            {
                notes.Add(new(id, "obstructions", "read over its floor's outline, which isn't read: its story's escape routes aren't measured"));
                continue;
            }
            room["holes"] = new JsonArray(plan.Holes.Select(Outline).ToArray());
            // where no slab top was found under its floor: never walked as floor (any of it left where a route may walk stops its story's routes)
            room["floor_unconfirmed"] = new JsonArray((plan.Unconfirmed ?? [plan.Outer]).Select(Outline).ToArray());
            // why, in the slab check's own words, so the room's card says what is under it (a step, a ramp, no slab)
            if (plan.Unconfirmed is { Count: > 0 } && plan.SlabWhy is { } slabWhy)
                room["floor_unconfirmed_why"] = slabWhy;
            // a room marked a corridor, or with no use read (it may be one): its 2D plumbing fixtures are never walked over
            var corridorMaybe = room["use"]?.GetValue<string>() is null or "corridor";
            var highTops = new List<string>();
            if (Obstructions(model, plan, out var why, corridorMaybe, highTops) is { } obstructions)
            {
                room["obstructions"] = obstructions;
                if (highTops.Count > 0)                      // RT-28: Gordium's reading, said on the story's figures
                    room["high_top_reading"] = string.Join("; ", highTops.Distinct());
            }
            else
                notes.Add(new(id, "obstructions", why! + ": its story's escape routes aren't measured"));
        }
        foreach (var space in interior["unknown_spaces"]?.AsArray().Select(x => x!.AsObject()) ?? [])
            if (space["level"] is JsonNode l)
                used.Add(l.GetValue<string>());
            else
                notes.Add(new(space["id"]!.GetValue<string>(), "level", "its level couldn't be read: no story's escape routes are measured"));

        // the passages first: a room open to another along a separation line is never an exit enclosure
        var joined = new HashSet<string>(StringComparer.Ordinal);
        if (interior["rooms"] is not null)
        {
            if (records.SeparationLines is null)
                notes.Add(new("model", "passages", "the room separation lines weren't read: no story's escape routes are measured"));
            else
            {
                var passages = Passages(model, records, roomObjects.Select(r => r["id"]!.GetValue<string>()).ToHashSet(StringComparer.Ordinal));
                interior["passages"] = passages;
                foreach (var p in passages)
                    foreach (var r in p!["rooms"]!.AsArray())
                        joined.Add(r!.GetValue<string>());
            }
        }

        if (interior["doors"] is JsonArray doors)
            Doors(model, records, doors, roomObjects, plans, notes, joined, routeEvidence,
                  id => Level(id, records.Openings.FirstOrDefault(o => o.UniqueId == id)?.LevelId, "doors.level"));

        // each story's outlines (the diagonal and the areas, decision 8): only where they close exactly
        if (levels is not null)
        {
            var outlines = new JsonArray();
            foreach (var level in records.Levels!.Where(l => used.Contains(l.UniqueId)))
            {
                var (outer, inner, why) = Outlines(model, level.UniqueId);
                if (outer is not null && inner is not null)
                    outlines.Add(new JsonObject { ["level"] = level.UniqueId, ["outer"] = Outline(outer), ["inner"] = Outline(inner) });
                else
                    notes.Add(new(level.UniqueId, "story_outlines", why! + ": the diagonal and the story's areas aren't measured"));
            }
            if (outlines.Count > 0)
                interior["story_outlines"] = outlines;
        }

        // every level of the model, a level with nothing drawn on it too (an open parking story, a roof, a datum): which
        // story is the first above grade plane can't be told while one may be missing (story_place.py: every place
        // needs review without them)
        // a level the architect ticks "not a story" (a datum, a roof) is sent so, never tried as a story; blank or No is
        // left out (tried both ways)
        var notStories = MarkReading.LevelsMarkedNotAStory(model).Select(e => e.UniqueId).ToHashSet(StringComparer.Ordinal);
        // a level ticked "no rooms on this level" is sent so (`no_rooms`): the checker then looks for no room nobody drew
        // there (a garage or roof level with a door on it), the architect's statement; blank or No is left out
        var noRooms = MarkReading.LevelsMarkedNoRooms(model).Select(e => e.UniqueId).ToHashSet(StringComparer.Ordinal);
        if (levels is not null && used.Count > 0)
            interior["all_levels"] = new JsonArray(levels.Values.Select(l =>
            {
                var level = new JsonObject
                {
                    ["id"] = l.UniqueId, ["name"] = l.Name, ["elevation"] = model.InternalToShared.Apply(new Xyz(0, 0, l.Elevation)).Z,
                };
                if (notStories.Contains(l.UniqueId))
                    level["not_a_story"] = true;
                if (noRooms.Contains(l.UniqueId))
                    level["no_rooms"] = true;
                return (JsonNode)level;
            }).ToArray());
        if (levels is not null && used.Count > 0)
            interior["levels"] = new JsonArray(records.Levels!.Where(l => used.Remove(l.UniqueId)).Select(l => (JsonNode)new JsonObject
            {
                ["id"] = l.UniqueId, ["name"] = l.Name, ["elevation"] = model.InternalToShared.Apply(new Xyz(0, 0, l.Elevation)).Z,
            }).ToArray());
        else if (levels is null)
            notes.Add(new("model", "levels", "the model's levels weren't read: no story's escape routes are measured"));
    }

    /// <summary>A face's loops in plan, shared coordinates, cleaned (a loop with no area dropped).</summary>
    private static List<List<P2>> PlanLoops(RevitModel model, SurfaceRecord f) =>
        f.Loops.Select(l => PlanGeometry.Clean(l.SelectMany(c => c.Along is { } along ? along.Prepend(c.Start) : new[] { c.Start })
                                                   .Select(model.InternalToShared.Apply).Select(q => new P2(q.X, q.Y)).ToList()))
            .OfType<List<P2>>().ToList();

    /// <summary>A flat face read exactly in plan: every edge a line, or an arc sent with points along it (its outline holds
    /// the face's material, within 1/16 in of the arc).</summary>
    private static bool Exact(SurfaceRecord f) => f.Loops.All(l => l.All(c => c.IsLine || c.Along is { Count: > 0 }));

    /// <summary>The loops not within another (the footprints), a loop given twice kept once.</summary>
    internal static List<List<P2>> Outers(List<List<P2>> loops) =>
        loops.Where((l, i) => !loops.Where((o, j) => j != i && Within(l, o) && (j < i || !Within(o, l))).Any()).ToList();

    /// <summary>The holes of the face (a loop strictly within another: a copy of a loop isn't one, review round 4) 24 in
    /// or more across both ways by their plan boxes (<see cref="Stand"/>).</summary>
    internal static List<List<P2>> BigHoles(List<List<P2>> loops, double slack = 0) =>
        loops.Where((l, i) => loops.Where((o, j) => j != i && Within(l, o) && !Within(o, l)).Any())
             .Where(l => l.Max(q => q.X) - l.Min(q => q.X) >= Stand - slack - 1e-9 && l.Max(q => q.Y) - l.Min(q => q.Y) >= Stand - slack - 1e-9).ToList();

    /// <summary>A curved hole is judged 1/8 in larger (its review: a 24 in round hole turned 30 degrees, read by points on
    /// the arc, came to 23.99 in; points set out to the chords' touching hold the arc, the allowance the cautious side
    /// still).</summary>
    private const double CurveSlack = 1.0 / 96;

    /// <summary>The least hole a person may stand in, both ways (ft): 24 in clear, the narrowest a person occupies (the
    /// coordinator, 2026-11-30: smaller holes, grommets, sink cutouts, basins, are filled, which only lengthens routes);
    /// skeptic: a foot let a 10 in slot behind a counter be filled); a grommet, 3 in, is filled.</summary>
    internal const double Stand = 2.0;

    /// <summary>Whether loop <paramref name="a"/> lies within loop <paramref name="b"/> (a face's loops never cross):
    /// none of its corners outside b, and one inside it, or, every corner on b's edge, an edge's middle inside.</summary>
    internal static bool Within(List<P2> a, List<P2> b)
    {
        var inside = false;
        foreach (var p in a)
        {
            var at = Side(p, b);
            if (at < 0)
                return false;
            inside |= at > 0;
        }
        if (inside)
            return true;
        for (var i = 0; i < a.Count; i++)
        {
            var (p, q) = (a[i], a[(i + 1) % a.Count]);
            var at = Side(new P2((p.X + q.X) / 2, (p.Y + q.Y) / 2), b);
            if (at != 0)
                return at > 0;
        }
        return true;                                              // the same loop twice
    }

    /// <summary>1 strictly inside the ring, 0 on its edge (within 1e-9 ft), -1 outside (even-odd).</summary>
    private static int Side(P2 p, List<P2> ring)
    {
        var inside = false;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
        {
            var (a, b) = (ring[i], ring[j]);
            double dx = b.X - a.X, dy = b.Y - a.Y, len2 = dx * dx + dy * dy;
            if (len2 > 0)
            {
                var t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2, 0, 1);
                double fx = a.X + t * dx - p.X, fy = a.Y + t * dy - p.Y;
                if (Math.Sqrt(fx * fx + fy * fy) <= 1e-9)
                    return 0;
            }
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X)
                inside = !inside;
        }
        return inside ? 1 : -1;
    }

    private static JsonArray Outline(List<P2> p) => new(p.Select(q => (JsonNode)new JsonArray(q.X, q.Y)).ToArray());

    /// <summary>One story's outlines (<see cref="StoryOutlines"/>) from Revit's gross building area of its level.</summary>
    internal static (List<P2>? Outer, List<P2>? Inner, string? Why) Outlines(RevitModel model, string level)
    {
        if (model.Interior?.GrossAreas is not { } gross)
            return (null, null, "the building's outlines weren't read");
        // a courtyard is an enclosed area with no Room inside the building's outline: its area isn't told apart
        if (InteriorReader.UnknownSpaceList(model).Any(u => u.Area.LevelId == level && u.Area.Area >= SmallestBeyond))
            return (null, null, "an enclosed area with no Room on the level may be a courtyard, whose area the outline would count");
        var got = StoryOutlines.Of(gross.GetValueOrDefault(level), model.InternalToShared);
        return (got.Outer, got.Inner, got.Why);
    }

    private static string Xy(P2 p) => I($"({p.X:0.###}, {p.Y:0.###})");

    private static string I(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

    /// <summary>What was read for the escape routes, counted, for Read inside's log and dialog (the trial's check on a
    /// real model): the levels, the rooms with each field, the doors with each, the passages.</summary>
    public static List<string> Summary(InteriorReadResult read)
    {
        var i = read.Interior;
        var rooms = i["rooms"]?.AsArray().Select(r => r!.AsObject()).ToList() ?? [];
        var doors = i["doors"]?.AsArray().Select(d => d!.AsObject()).ToList() ?? [];
        int Rooms(string key) => rooms.Count(r => r[key] is not null);
        int Doors(string key) => doors.Count(d => d[key] is not null);
        return
        [
            i["levels"] is JsonArray levels
                ? $"levels: {levels.Count} ({string.Join(", ", levels.Select(l => l!["name"]!.GetValue<string>()))})" : "levels: not sent",
            $"rooms: {rooms.Count}; with a level {Rooms("level")}, a floor {Rooms("floor")}, holes {Rooms("holes")} " +
            $"({rooms.Sum(r => r["holes"]?.AsArray().Count ?? 0)} in all), obstructions {Rooms("obstructions")} " +
            $"({rooms.Sum(r => r["obstructions"]?.AsArray().Count ?? 0)} footprints); use {Rooms("use")}, can be locked {Rooms("lockable")}, " +
            $"pass through {Rooms("pass_through")}, marked not occupied {rooms.Count(r => r["not_occupied"]?.GetValue<bool>() == true)}",
            $"doors: {doors.Count}; with a level {Doors("level")}, a place in its wall {Doors("plan")} (its wall read " +
            $"{(read.Evidence["route_doors"] as JsonObject)?.Count(e => e.Value?["centre"] is not null) ?? 0}), sides {Doors("sides")} " +
            $"({doors.Count(d => d["sides"]?.AsArray().Any(s => s!.GetValue<string>() == Outside) == true)} to outside), " +
            $"exits {Doors("exit_kind")} ({doors.Where(d => d["exit_id"] is not null).Select(d => d["exit_id"]!.GetValue<string>()).Distinct().Count()} exits by id)",
            i["passages"] is JsonArray passages ? $"passages: {passages.Count}" : "passages: not sent",
            $"unknown spaces: {i["unknown_spaces"]?.AsArray().Count ?? 0}",
            i["story_outlines"] is JsonArray so ? $"story outlines: {so.Count}" : "story outlines: not sent (the notes say why)",
        ];
    }

    // ---- a room's holes ---------------------------------------------------------------------------------------

    /// <summary>Why a room's inner loops can't be read as holes in its outline (null when they can): each must lie
    /// wholly inside the outline, clear of its edges, and no two may overlap.</summary>
    public static string? HolesProblem(List<P2> outer, List<List<P2>> holes)
    {
        foreach (var h in holes)
            if (h.Any(p => !StrictlyInside(p, outer)))
                return "an inner boundary loop isn't wholly inside its outline";
        for (var i = 0; i < holes.Count; i++)
            for (var j = i + 1; j < holes.Count; j++)
                if (PlanGeometry.OverlapArea(PlanGeometry.Local(holes[i], outer[0]), PlanGeometry.Local(holes[j], outer[0])) is not { } a
                    || a > 1e-9 * PlanGeometry.Area(outer))
                    return "two of its inner boundary loops overlap";
        return null;
    }

    /// <summary>Inside the polygon (even-odd) and more than 1/16 in from every edge.</summary>
    internal static bool StrictlyInside(P2 p, List<P2> poly)
    {
        var inside = false;
        for (var i = 0; i < poly.Count; i++)
        {
            P2 a = poly[i], b = poly[(i + 1) % poly.Count];
            if (DistanceToSegment(p, a, b) <= S)
                return false;
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < a.X + (p.Y - a.Y) * (b.X - a.X) / (b.Y - a.Y))
                inside = !inside;
        }
        return inside;
    }

    private static double DistanceToSegment(P2 p, P2 a, P2 b)
    {
        var d = b - a;
        var len2 = d.X * d.X + d.Y * d.Y;
        var t = len2 > 0 ? Math.Clamp(((p.X - a.X) * d.X + (p.Y - a.Y) * d.Y) / len2, 0, 1) : 0;
        return Math.Sqrt(Math.Pow(p.X - a.X - t * d.X, 2) + Math.Pow(p.Y - a.Y - t * d.Y, 2));
    }

    // ---- a room's obstructions --------------------------------------------------------------------------------

    /// <summary>Every piece of casework, furniture, equipment and fixture standing in the room (a face of it lower than
    /// <see cref="Headroom"/> over the room's floor), as the plan footprints of its faces (each face that isn't vertical:
    /// a flat one's outline, a curved one's points' convex hull; together they cover the piece's shadow, which the route
    /// code unites); <c>[]</c> when there is none. Null, with why, when anything else is within the headroom over the
    /// floor (a beam, a bulkhead, a low ceiling, an element of a category Gordium doesn't read), when an element's
    /// geometry couldn't be read, or when the floor's elevation isn't known. <paramref name="corridor"/>: the room is
    /// marked a corridor or has no use read (it may be one): a small plumbing fixture drawn in plan alone is then sent
    /// with its drawing, never walked over (RT-32).</summary>
    internal static JsonArray? Obstructions(RevitModel model, InteriorReader.RoomPlan plan, out string? why, bool corridor = true,
                                            List<string>? highTops = null)
    {
        why = null;
        var rec = plan.Record;
        var ceiling = StoryOver(model, rec) is { } storyOver ? model.InternalToShared.Apply(new Xyz(0, 0, storyOver)).Z : double.PositiveInfinity;
        if (plan.Floor is not { } floor)
        {
            why = "its floor's elevation couldn't be read, so what stands on it can't be told from what is over it";
            return null;
        }
        if (rec.Over is not { } over || rec.Inside is not { } inside)
        {
            why = "what stands in it couldn't be looked for";
            return null;
        }
        // a stair stands in it: its floor is confirmed by the slab under it, with any opening a stair passes through
        // worked out (the opening is never walked across), or its routes aren't read
        if (plan.StandingStairs is not null && !plan.FloorConfirmed)
        {
            why = "a stair stands in it and its floor isn't confirmed by the slab under it, so an opening in that floor (a stairwell) can't be told";
            return null;
        }
        // the stairs standing in it, their parts and the railings on them: only these are its stairs' footprints
        var owners = InteriorReader.StairOwners(model);
        // (whatever of a stair Revit's solid test listed standing, a run or a rail alone: its whole stair stands there)
        var standing = (plan.StandingStairs ?? []).SelectMany(x => owners.TryGetValue(x, out var of) ? of : [x]).ToHashSet(StringComparer.Ordinal);
        var stairElements = owners.Where(o => o.Value.Overlaps(standing)).Select(o => o.Key).ToHashSet(StringComparer.Ordinal);
        var origin = plan.Outer[0];
        var outer = PlanGeometry.Local(plan.Outer, origin);
        var holes = plan.Holes.Select(h => PlanGeometry.Local(h, origin)).ToList();
        var roomArea = PlanGeometry.Area(outer) - holes.Sum(PlanGeometry.Area);
        double? AreaIn(List<P2> shape)
        {
            if (PlanGeometry.Overlap(outer, PlanGeometry.Local(shape, origin)) is not { } pieces)
                return null;
            foreach (var h in holes)
                if (PlanGeometry.Subtract(pieces, h) is { } left)
                    pieces = left;
                else
                    return null;
            return pieces.Sum(PlanGeometry.Area);
        }
        var seen = new HashSet<string>(StringComparer.Ordinal);
        // what stands off the floor (its lowest more than 1 in up), with its footprints and kind, and the footprints of
        // all that reaches the floor: each hung one sent once every element is read (GOD-14 (d))
        var hung = new List<(NearbyElement E, List<List<P2>> Shapes, (string Kind, bool Fixed) Kind)>();
        var reach = new List<List<P2>>();
        var list = new JsonArray();
        var others = new List<List<P2>>();
        var stairPieces = new List<List<P2>>();
        var looked = new HashSet<string>(StringComparer.Ordinal);
        var stairHulls = new List<List<P2>>();
        var stairCover = new List<List<P2>>();
        // the room's own floor, where a hull may cover floor (a hull reaching into a wall covers none there)
        var planOuter = plan.Outer.ToList();
        var planHoles = plan.Holes.Select(h => h.ToList()).ToList();
        bool OnFloor(P2 c) => Side(c, planOuter) > 0 && planHoles.All(h => Side(c, h) < 0);
        foreach (var e in over.Where(e => InteriorReader.InDesign(model, e)))
        {
            if (e.UniqueId == rec.UniqueId || plan.Bounding.Contains(e.UniqueId) || InteriorReader.InBoundingWall(e, plan.Bounding)
                || e.BuiltInCategory is "OST_Rooms" or "OST_RoomSeparationLines")
                continue;                                    // the room, what bounds it, a window or door in its walls
            if (plan.LowSlabs?.Contains(e.UniqueId) == true)
                continue;                                    // a slab 1/4 in or less up: its floor (InteriorReader.RaisedStep)
            looked.Add(e.UniqueId);
            // an old Topography surface (a mesh: Revit can't cut it to the band) read from its triangles: at or under
            // the floor everywhere over the room, nothing of it stands there (the site's surface spans the lot, so its
            // box reaches over every room: Europa's whole first floor); rising above the floor, ground stands in the room
            // where a person may stand too: refused, never walked round
            if (e.BuiltInCategory == "OST_Topography" && InteriorReader.GroundSpan(model, e, plan.Outer, floor) is { } span)
            {
                // under the floor everywhere over the room, or over the headroom everywhere (a basement under a lawn with
                // no building pad: nothing of the surface in the band, as its box read before; review round 4)
                if (span.High <= InteriorReader.Sixteenth || span.Low >= Headroom)
                    continue;
                why = $"{InteriorReader.Named(e)} (the ground) rises {ClearStamp.Inches(span.High)} above its floor over it: ground standing in the room isn't read";
                return null;
            }
            // what it is: CategoryRoles' one table (GOD-14), never its name. Whatever stands on a floor is checked by
            // the same tests, whatever its category: it reaches the floor or stands over what does (below, once every
            // element is read), it shuts in no floor a person may stand in, drawn in plan alone its drawing is read; an
            // open-ended category's (a generic model, a column) is also found standing by Revit's solid test and has no
            // top a person may stand on. A wall or a stair standing in it is its own rule
            var role = CategoryRoles.Of(e.BuiltInCategory);
            var stands = role.Floor == FloorRole.Stands;
            var known = stands;
            (string Kind, bool Fixed) kind = stands ? (role.Kind!, role.Fixed) : default;
            var open = stands && role.Open;
            var thing = plan.StandingThings?.Contains(e.UniqueId) == true;
            if (plan.StandingWalls?.Contains(e.UniqueId) == true)
                (known, stands, open, kind) = (true, false, false, StandingWall);    // a wall standing in it: its footprint
            else if (stairElements.Contains(e.UniqueId))
                (known, stands, open, kind) = (true, false, false, StandingStair);   // a stair, or a railing on one: its footprint too
            else if (thing && e.BuiltInCategory == "OST_Floors")
                (known, stands, open, kind) = (true, true, true, ("fixture", true));  // a low built-in drawn as a Floor the
                                                                     // interior reader found no top of to stand on (GOD-14 B):
                                                                     // the open-ended tests again, and the hung one
            // no 3D faces, and the band's cut agrees nothing is there (round 5: an open shell or a failed cut is never
            // passed over as nothing drawn)
            if (e is { GeometryFailed: false, Faces.Count: 0, BandFailed: false, OpenShells: 0 })
            {
                // nothing drawn (a base point, a line) of a category that doesn't stand on floors. Whatever stands on a
                // floor drawn in plan alone is never in Revit's solid test (it has no solid), so it is read as a plan
                // symbol below, never skipped, whatever its category (merge train 8, F5: a plan-only range was walked
                // through; GOD-14 (c): a plan-only generic model, column, electrical fixture or sign was skipped as
                // nothing, and routes walked through it)
                if (!known)
                    continue;
                // casework, furniture, equipment or a fixture drawn in 2D alone (a plan symbol: no 3D geometry). With no
                // box to tell where it is: not read (review round 1: it was skipped as nothing drawn). Its box beside the
                // room, or above the headroom: nothing in it (round 2). A plumbing fixture under 12 in both ways (a floor
                // drain, a cleanout: flush with the floor) is walked over. Any other (food service and medical equipment too) is sent with its plan drawing (its
                // lines and fills, PlanSymbol), from which the route code works out its exact outline, or refuses the room
                // where the drawing doesn't close or a face of it may be floor (the plan-symbol PR: its box, axis-aligned,
                // hid floor round a U kitchen or a turned counter, train 8's review)
                if (e.Box is not { } flat)
                {
                    why = $"{InteriorReader.Named(e)} is drawn with no 3D faces and no extents, so where it stands isn't read";
                    return null;
                }
                var fb = Box3.Turned(flat.Min, flat.Max, flat.Transform is { } fown ? model.InternalToShared.After(fown) : model.InternalToShared);
                List<P2> symbol = [new(fb.Min.X, fb.Min.Y), new(fb.Max.X, fb.Min.Y), new(fb.Max.X, fb.Max.Y), new(fb.Min.X, fb.Max.Y)];
                if (fb.Max.X - fb.Min.X <= 0 || fb.Max.Y - fb.Min.Y <= 0 || AreaIn(symbol) is not { } over2d)
                {
                    why = $"{InteriorReader.Named(e)} is drawn with no 3D faces, and its plan extents can't be read, so where it stands isn't read";
                    return null;
                }
                if (over2d <= roomArea * 1e-9 || fb.Min.Z >= floor + Headroom)
                    continue;
                if (!corridor && e.BuiltInCategory == "OST_PlumbingFixtures" && fb.Max.X - fb.Min.X < Symbol && fb.Max.Y - fb.Min.Y < Symbol)
                    continue;                                // a floor drain, a cleanout: flush, walked over (any other
                                                             // small symbol stands in the way: it narrows a corridor too).
                                                             // Never in a corridor (RT-32): a plan symbol has no height, so a
                                                             // wall-hung eyewash 11.5 in deep can't be told from a drain, and
                                                             // walked over it left a 44 in corridor reading 44 in clear, 32.5
                                                             // really (BCNYS 1020.2, 1003.3.3): sent with its drawing there
                if (model.Interior?.PlanSymbols is not { } drawings || !drawings.TryGetValue(e.UniqueId, out var drawing))
                {
                    why = $"{InteriorReader.Named(e)} is drawn in plan alone (no 3D faces), and its plan lines weren't read, so where it stands isn't read";
                    return null;
                }
                if (drawing.NotRead is { } unread)
                {
                    why = $"{InteriorReader.Named(e)} is drawn in plan alone (no 3D faces): {unread}, so where it stands isn't read";
                    return null;
                }
                if (drawing.Lines.Count == 0 && drawing.Fills.Count == 0)
                {
                    why = $"{InteriorReader.Named(e)} is drawn with no 3D faces and no plan lines, so where it stands isn't read";
                    return null;
                }
                JsonArray Plan(IEnumerable<Xyz> points) =>
                    new(points.Select(model.InternalToShared.Apply).Select(q => (JsonNode)new JsonArray(q.X, q.Y)).ToArray());
                list.Add(new JsonObject
                {
                    ["name"] = InteriorReader.Named(e),
                    ["family"] = drawing.Family,
                    ["plan_lines"] = new JsonArray(drawing.Lines.Select(l => (JsonNode)new JsonObject
                    {
                        ["points"] = Plan(l.Points), ["style"] = l.Style, ["solid"] = l.Solid,
                    }).ToArray()),
                    ["fills"] = new JsonArray(drawing.Fills.Select(f => (JsonNode)new JsonArray(f.Select(l => (JsonNode)Plan(l)).ToArray())).ToArray()),
                    ["kind"] = kind.Kind, ["fixed"] = kind.Fixed,
                });
                continue;
            }
            // what of it lies in the room's band, from just above its floor to the headroom: the Revit layer's
            // intersection of each of its solids with that slab (review round 3: picking faces by height kept only a
            // sill's strip of a standing wall). Its footprint is the plan outlines of the result's faces that aren't
            // vertical (a curved face by its points' hull), which together cover what of it is in the band
            if (e.OpenShells > 0)
            {
                why = $"{InteriorReader.Named(e)} is drawn with open surfaces (no volume) reaching within {Headroom * 12:0} in of its floor, which can't be cut to it, so what of it stands there isn't read";
                return null;
            }
            if (e.BandFailed || e.Banded is null)
            {
                if (e.Box is { } box && Box3.Turned(box.Min, box.Max, box.Transform is { } own ? model.InternalToShared.After(own)
                                                                                                : model.InternalToShared).Min.Z >= floor + Headroom)
                    continue;                                // wholly above the headroom
                why = e.Banded is null && !e.BandFailed
                    ? $"what of {InteriorReader.Named(e)} stands within {Headroom * 12:0} in of its floor wasn't read"
                    : $"what of {InteriorReader.Named(e)} stands within {Headroom * 12:0} in of its floor couldn't be cut out (Revit refused, or a mesh)";
                return null;
            }
            var shapes = new List<List<P2>>();
            var meets = false;
            // each face's footprints and holes, and the holes a person may stand in: one is floor the element shuts in
            // unless another face of it covers it (a basin's floor under a rim's opening: its skeptic)
            // (each with the margin a hole must keep inside it: 0 for a face read exactly, else half its longest chord)
            var faces = new List<(int Face, List<List<P2>> Outers, List<List<P2>> Holes, double Margin)>();
            var big = new List<(int Face, List<P2> Hole)>();
            var arcHole = false;
            // the hulls read with the triangles of their faces, and what of the floor the element stands over (its exact
            // footprints, those triangles, a hull read without them): a hull over floor it doesn't stand on, where a person
            // may be, refuses (the curved-face PR)
            var hulls = new List<List<P2>>();
            var cover = new List<List<P2>>();
            // the faces read by their hulls with their triangles, and where those hulls stand among its shapes: sent when
            // they hide no floor, else each such face is read by its triangles' union in their place (the union PR)
            var hullRead = new List<(int Face, SurfaceRecord Record)>();
            var hullShapes = new HashSet<int>();
            foreach (var (f, k) in e.Banded.Select((f, k) => (f, k)))
            {
                List<List<P2>> outlines;
                var faceHoles = new List<List<P2>>();
                if (f.Planar)
                {
                    if (Math.Abs(InteriorReader.Turned(model, f.Normal).Z) <= 1e-9)
                        continue;                            // a side: no footprint of its own
                    if (!Exact(f))
                    {
                        // an arc edge: its hull. A loop besides its outline is a hole (or a piece) whose size and place
                        // its arcs' starts never tell (a circle of one arc is one point; a 350 degree arc's starts are 2 in
                        // apart; a turned desk's starts' box misjudges both: review round 4 and its skeptics), and the hull
                        // would fill it. With the face's triangles sent (every flat face not read exactly comes with them:
                        // an ellipse or a spline an imported family draws, an arc whose side couldn't be told; Europa's bar
                        // stool's ring), its hull is checked against all the element stands over (Hidden, below). Where the
                        // hull covers floor nothing of the element stands over (the hole, on this room's floor), the face is
                        // read by its triangles' union (a stair's or a railing's refuses instead), each hole judged 24 in
                        // across or not by its longest edge, and one a person may stand in refuses; where another of its
                        // faces stands over the hole (a seat over a footrest), or the hole is off the room's floor, the
                        // hull is kept and the hole filled, which only lengthens routes. Without triangles (a record read
                        // before they were sent), it refuses as before. Such a face's outer curves have no points along
                        // them, so its outline is Revit's chords: inside a curve bulging out by Revit's triangle tolerance,
                        // as for any face read by its hull (HiddenClear's note); a route still keeps 12 in from each chord's
                        // corners, so it can only pass that close where the chords are over 2 ft long
                        if (f.Loops.Count > 1 && f.Triangles is not { Count: > 0 })
                            arcHole = true;
                        outlines = Hull(HullPoints(model, f)) is { } arc ? new() { arc } : new();
                        Covers(model, f, outlines, hulls, cover);
                    }
                    else
                    {
                        // every outline of the face, none only its largest (a face in two pieces, a top cut in two by a
                        // gap, is two footprints: the smaller one lost was floor a route crossed where something stands);
                        // a hole in it too small to stand in (under 24 in clear either way: a grommet, a sink cutout) is filled; a larger one may
                        // be floor shut in by it (a ring counter, staff inside), which a filled footprint would never
                        // sample: refused (review round 3)
                        var loops = PlanLoops(model, f);
                        // a loop within another is a hole (or an island in one): the outer footprint holds it; of a loop
                        // drawn twice, the first kept
                        outlines = Outers(loops);
                        faceHoles.AddRange(loops.Where((l, i) => loops.Where((o, j) => j != i && Within(l, o) && !Within(o, l)).Any()));
                        foreach (var hole in BigHoles(loops, f.Loops.Any(l => l.Any(c => !c.IsLine)) ? CurveSlack : 0))   // every one (the fourth skeptic)
                            big.Add((k, hole));
                        // each footprint kept must be a simple outline (a hole within one adds nothing, whatever its shape:
                        // review round 1)
                        if (outlines.Any(l => !PlanGeometry.IsSimple(l)))
                        {
                            why = $"a face of {InteriorReader.Named(e)} in it isn't a simple outline in plan";
                            return null;
                        }
                    }
                }
                else
                {
                    // a curved face standing upright (a desk's curved side, a round column's: every triangle of it upright)
                    // is a curve in plan, no footprint of its own, as a flat side; its solid's other faces hold what
                    // it stands over (the curved-face PR: its hull covered a C-shaped desk's inside, floor where a person
                    // stands, so the most remote point there was never measured)
                    if (f.Triangles is { Count: > 0 } upright && upright.All(Upright))
                        continue;
                    outlines = Hull(HullPoints(model, f)) is { } hull ? new() { hull } : new();
                    Covers(model, f, outlines, hulls, cover);
                }
                if (f.Planar && Exact(f))
                    cover.AddRange(outlines);
                // a flat face read exactly covers a hole (straight edges, or curves sent with points along them); a curved
                // face's hull may reach over floor it doesn't cover, so it covers none. A flat face with a curve not read
                // exactly (its arcs' starts alone: an imported family's rounded top) covers by its triangles' union, the
                // hole kept at least half the union's longest chord inside it (GOD-14 (e), a fridge whose rounded top
                // was never counted over the hole its merged faces leave in plan): Revit's chords lie on the arcs, so an
                // arc bulging out is inside its chord's side and one bending in lies within half the chord of it (an arc
                // of at most a half circle), so what the hole is checked against is never larger than the top
                if (f.Planar && Exact(f))
                    faces.Add((k, outlines, faceHoles, 0));
                else if (f.Planar && f.Triangles is { Count: > 0 } flatTris && Union(model, flatTris) is { } flatPiece)
                    faces.Add((k, flatPiece.Outers, flatPiece.Holes, ChordSlack(model, f, flatPiece.Outers.Concat(flatPiece.Holes))));
                else
                    faces.Add((k, new(), faceHoles, 0));
                foreach (var shape in outlines)                  // none: a face with no area in plan
                {
                    if (AreaIn(shape) is not { } a)
                    {
                        why = $"a face of {InteriorReader.Named(e)} in it couldn't be read in plan";
                        return null;
                    }
                    meets |= a > roomArea * 1e-9;
                    if (IsHullRead(f))
                        hullShapes.Add(shapes.Count);
                    shapes.Add(shape);
                }
                if (IsHullRead(f))
                    hullRead.Add((k, f));
            }
            // a hole with a curved edge in a face sent with no triangles: where it is isn't read either (a circle of half
            // arcs has no outline of its own), so it refuses whether or not the element is seen to meet the room
            if (arcHole)
            {
                why = $"{InteriorReader.Named(e)} has a hole with a curved edge in it, whose size isn't read (only its arcs' starts are), which may be floor it shuts in";
                return null;
            }
            if (!meets && thing && open)
            {
                // found standing in the room by Revit's solid test, but nothing of it in the band: above the headroom
                // (a loft or deck people stand on, review round 3) or beside it; never passed over
                why = $"{InteriorReader.Named(e)} stands in it, but nothing of it is within {Headroom * 12:0} in of its floor (a loft or a deck people may stand on?), so what it is isn't read";
                return null;
            }
            if (!meets)
                continue;                                    // beside the room, or above the headroom
            // a cover holds the whole hole, by area (the fourth skeptic: a C whose arms hold a hole's corners while its
            // channel runs into the hole has every corner within it), the hole at least the cover's margin inside its
            // outline and clear of its own holes (GOD-14: a cover read by its triangles is never taken larger than it is)
            bool Uncovered() => big.FirstOrDefault(b => !faces.Any(r => r.Face != b.Face
                                                        && r.Outers.Any(o => PlanGeometry.OverlapArea(b.Hole, o) is { } on && on >= PlanGeometry.Area(b.Hole) * (1 - 1e-9)
                                                                             && (r.Margin <= 0 || Apart(b.Hole, o) >= r.Margin))
                                                        && !r.Holes.Any(h => PlanGeometry.OverlapArea(h, b.Hole) is not { } ov || ov > 1e-9
                                                                             || r.Margin > 0 && Apart(h, b.Hole) < r.Margin))).Hole is not null;
            if (Uncovered())
            {
                why = $"{InteriorReader.Named(e)} has a hole a person may stand in (24 in or more across), which may be floor it shuts in";
                return null;
            }
            // an open-ended category's (a generic model, a column): a top a person may stand on, or a deck over floor it
            // doesn't stand on, refuses; one Revit's solid test didn't find standing in the room isn't read (its height
            // there unknown). A closed category's tops are a furnishing's (a counter, a table, an appliance): never floor
            if (open && thing && StandingProblem(model, e, floor, outer, origin) is { } thingWhy)
            {
                why = thingWhy;
                return null;
            }
            // walked round, but a flat top of it higher than the platform height with room above it (RT-28: a solid box
            // loft reached by a stair): its top is never floor here, so the story's figures stand on Gordium's reading
            if (open && thing && highTops is not null && HighTop(model, e, floor, ceiling, outer, origin) is { } topWords)
                highTops.Add(topWords);
            if (open && !thing)
            {
                why = $"{InteriorReader.Named(e)} is lower than {Headroom * 12:0} in over its floor, but Revit's solid test didn't " +
                      "find it standing in the room, so what it is isn't read";
                return null;
            }
            if (!known)
            {
                why = $"{InteriorReader.Named(e)} is lower than {Headroom * 12:0} in over its floor, and only casework, furniture, " +
                      "equipment and fixtures are read as what stands in a route's way";
                return null;
            }
            // a hull over floor the element doesn't stand on: floor no route is measured from (the curved-face PR); a stair
            // and the railings on it are one: their hulls checked against all of them together, below
            if (stairElements.Contains(e.UniqueId))
            {
                stairHulls.AddRange(hulls);
                stairCover.AddRange(cover);
            }
            else if (Hidden(hulls, cover, OnFloor) is { } spot)
            {
                // the hulls hide floor: each hull-read face is read by its triangles' union in their place, exactly what
                // it stands over (the union PR: a C desk whose curves aren't arcs, a bent-tube chair, a curved bench read,
                // never refused); a union that can't be told (an outline that won't close) refuses as before
                shapes = shapes.Where((_, i) => !hullShapes.Contains(i)).ToList();
                foreach (var (k, f) in hullRead)
                {
                    if (Union(model, f.Triangles!) is not { } piece)
                    {
                        why = HiddenWhy(InteriorReader.Named(e), spot);
                        return null;
                    }
                    var id = -1 - k;                            // its own face for the holes' covers
                    // its union covers another face's hole kept half its longest chord inside it (GOD-14: never larger
                    // than the face; a curved face's by its longest triangle edge, every one a chord of it)
                    faces.Add((id, piece.Outers, piece.Holes, f.Planar ? ChordSlack(model, f, piece.Outers.Concat(piece.Holes))
                                                                       : LongestEdge(model, f.Triangles!) / 2));
                    // each hole judged larger by its longest edge (its corners lie on its curve, Revit's chords inside it,
                    // each bowing in by at most half its length: its skeptic, a 24.1 in round hole in 16 steps read 23.6
                    // in, filled), against the least outline holding it (an island in a hole is no hole)
                    foreach (var h in piece.Holes)
                        if (piece.Outers.Where(o => Within(h, o)).MinBy(PlanGeometry.Area) is { } around)
                            foreach (var hole in BigHoles([around, h], h.Select((q, i) => Math.Sqrt(Math.Pow(h[(i + 1) % h.Count].X - q.X, 2) + Math.Pow(h[(i + 1) % h.Count].Y - q.Y, 2))).Max()))
                                big.Add((id, hole));
                    var outers = new List<List<P2>>(piece.Outers);
                    // a flat face's arcs: the material between Revit's chords and the arcs' points
                    if (f.Planar)
                        outers.AddRange(Slivers(model, f));
                    foreach (var shape in outers)
                    {
                        if (AreaIn(shape) is null)
                        {
                            why = $"a face of {InteriorReader.Named(e)} in it couldn't be read in plan";
                            return null;
                        }
                        shapes.Add(shape);
                    }
                }
                if (Uncovered())
                {
                    why = $"{InteriorReader.Named(e)} has a hole a person may stand in (24 in or more across), which may be floor it shuts in";
                    return null;
                }
            }
            // GOD-14 (d): whatever stands on a floor, of any category, reaches it, or stands over what does (a wall
            // cabinet over a base cabinet, a lamp on a table, a hood over a range); else a person may be under it, on
            // floor its footprint would take out of the floor a route is measured from (casework and equipment were taken
            // out hung, unchecked, so the most remote point could be missed by a wall cabinet's depth)
            if (stands && Lowest(model, e) is { } lowest && lowest > floor + InteriorReader.Sixteenth + RouteReader.OnFloor)
            {
                hung.Add((e, shapes.ToList(), kind));
                continue;
            }
            reach.AddRange(shapes);
            Send(e, shapes, kind);
        }
        static string Key(List<P2> shape) =>
            string.Join(";", shape.Select(p => $"{p.X.ToString("R", CultureInfo.InvariantCulture)},{p.Y.ToString("R", CultureInfo.InvariantCulture)}").Order(StringComparer.Ordinal));
        void Send(NearbyElement e, List<List<P2>> shapes, (string Kind, bool Fixed) kind)
        {
            foreach (var shape in shapes)
                if (seen.Add(Key(shape)))
                {
                    if (stairElements.Contains(e.UniqueId))
                        stairPieces.Add(shape);                 // sent below, less any lying wholly within another
                    else
                    {
                        others.Add(shape);
                        list.Add(new JsonObject { ["outline"] = Outline(shape), ["kind"] = kind.Kind, ["fixed"] = kind.Fixed });
                    }
                }
        }
        if (Hidden(stairHulls, stairCover, OnFloor) is { } stairSpot)
        {
            why = HiddenWhy("a stair or a railing on it", stairSpot);
            return null;
        }
        // what stands off the floor over floor nothing reaching it stands on (a wall-hung lavatory or WC, a grab bar, a
        // mirror, a sconce, a countertop past its base cabinets, a wall cabinet over a range drawn in plan alone): a person
        // may be under it, and may not pass it. Its footprint over that bare floor is sent as a piece measured both ways
        // (`hung`: the route code takes it solid, and again as floor, the greater figure kept, as a piece drawn in plan
        // alone), so the floor under it is sampled and no route passes through it shorter than with it solid; its
        // footprint over what reaches the floor (a footprint sent solid, a stair's, an opening a stair passes through) is
        // that floor's already. Only a strip under 1/16 in wide along an edge (the drawing's noise) over bare floor: its
        // footprints sent solid, as before (review round 1 of GOD-14: refusing the room hid most bathrooms and kitchens)
        var under = reach.Concat(stairPieces).Concat(plan.Voids ?? []).Select(r => PlanGeometry.Local(r, origin)).ToList();
        // a wall edge of the room: each segment of its boundary drawn by an element of this model that isn't a room
        // separation line (a wall, a column it goes round; #497 round 5, P1: a thing on an open boundary between two
        // rooms isn't on a wall)
        var separations = model.Interior?.SeparationLines?.ToHashSet(StringComparer.Ordinal) ?? [];
        P2 Here(Xyz q) { var t = model.InternalToShared.Apply(q); return new P2(t.X - origin.X, t.Y - origin.Y); }
        var wallEdges = (plan.Record.Boundary ?? []).SelectMany(l => l)
            .Where(s => s.Element is { } by && !separations.Contains(by))
            .Select(s => (A: Here(s.Start), B: Here(s.End))).ToList();
        foreach (var (e, footprints, hungKind) in hung)
        {
            // GOD-14 eval, P2: a thing on a wall standing out of it 4 in or less (a switch, an outlet, a panel, a sconce:
            // every corner of it within 4 in of one wall edge, so all of it is) is sent solid, never a piece of the floor
            // measured again taken as floor (the live eval: a room's switches and outlets, each 1/4 in deep, were sent as
            // pieces, more than the route code measures again). Never dropped (#497 round 5, P0: dropped, a 4 in panel
            // no longer narrowed a corridor's measured width): sent solid, it narrows the measured width by its full
            // depth. Gordium's cautious reading: BCNYS 1005.7.3 brings in 1003.3, whose 1003.3.4 says "Protruding
            // objects shall not reduce the minimum clear width of accessible routes"; 1005.7.2's 1 1/2 in allowance for
            // trim isn't applied, since what is trim isn't read, so a width can only come out short, never pass wrongly.
            // Nothing walks under it that a route needs
            if (footprints.Count > 0 && footprints.All(shape => wallEdges.Any(w => PlanGeometry.Local(shape, origin)
                    .All(q => Distance(q, [w.A, w.B]) <= WallMounted + 1e-9))))
            {
                Send(e, footprints, hungKind);
                continue;
            }
            var bare = new List<List<P2>>();
            // each footprint once (a top and a bottom face give the same one: sent twice, its pieces overlapped)
            foreach (var shape in footprints.DistinctBy(Key))
            {
                var on = PlanGeometry.Overlap(outer, PlanGeometry.Local(shape, origin));
                foreach (var h in holes)
                    on = on is null ? null : PlanGeometry.Subtract(on, h);
                if (on is null)
                {
                    why = $"a face of {InteriorReader.Named(e)} in it couldn't be read in plan";
                    return null;
                }
                bare.AddRange(on);
            }
            // each piece cut only by what stands under it near it (a piece clear of a shape's box is whole, as Subtract
            // leaves it, never split into slivers round it: the live eval, a bench's bare floor sent as 100,449 pieces)
            foreach (var r in under)
            {
                var (rx0, rx1, ry0, ry1) = (r.Min(q => q.X), r.Max(q => q.X), r.Min(q => q.Y), r.Max(q => q.Y));
                bool Near(List<P2> p) => p.Max(q => q.X) > rx0 && p.Min(q => q.X) < rx1 && p.Max(q => q.Y) > ry0 && p.Min(q => q.Y) < ry1;
                var near = bare.Where(Near).ToList();
                if (near.Count == 0)
                    continue;
                if (PlanGeometry.Subtract(near, r) is { } left)
                    bare = [.. bare.Where(p => !Near(p)), .. left];
                else
                {
                    why = $"what stands under {InteriorReader.Named(e)} couldn't be read in plan";
                    return null;
                }
            }
            if (!bare.Any(p => PlanGeometry.Area(p) > 1e-4 && 2 * PlanGeometry.Area(p) / Perimeter(p) >= InteriorReader.Sixteenth))
            {
                Send(e, footprints, hungKind);
                continue;
            }
            // its pieces over bare floor joined into the regions they make (Overlay: their union exactly, corners a hair
            // apart taken as one), each sent once with its holes (where what reaches the floor stands inside it), back
            // in survey coordinates, its element named: one record per region, never one per piece (the live eval: a
            // bench's 100,449 pieces made a 98 MB request and Revit's read 141 s). The union is the pieces' area, never
            // less but slivers under 1e-5 ft across (the route code closes gaps under 1/16 in between them anyway)
            var tris = bare.Where(p => PlanGeometry.Area(p) > 1e-10)
                           .SelectMany(p => (PlanGeometry.SignedArea(p) > 0 ? p : Enumerable.Reverse(p).ToList()) is var q
                                            ? Enumerable.Range(1, q.Count - 2).Select(i => new[] { q[0], q[i], q[i + 1] }) : [])
                           .Where(t => PlanGeometry.SignedArea(t) > 0).ToList();
            if ((JoinOverride.Value ?? Overlay)(tris) is not { } joined)
            {
                // its pieces couldn't be joined (the live eval of #497: a grab bar's in a restaurant's men's room, the
                // whole room refused, its 141 obstructions and the story's routes lost): its footprints sent solid, as
                // a thing on a wall and a strip under 1/16 in are. Solid is always the cautious side: nobody walks
                // under it, so a route comes out as long or longer and a width as narrow or narrower, never a false
                // pass. Refused only if even its solid footprint can't be read
                if (footprints.Count == 0 || footprints.Any(s => s.Count < 3 || s.Any(q => !double.IsFinite(q.X) || !double.IsFinite(q.Y))))
                {
                    why = $"what of {InteriorReader.Named(e)} is over open floor couldn't be read in plan";
                    return null;
                }
                Send(e, footprints, hungKind);
                continue;
            }
            foreach (var (o, hs) in PlanGeometry.Regions([.. joined.Outers, .. joined.Holes]))
                list.Add(new JsonObject
                {
                    ["outline"] = Outline(o.Select(q => q + origin).ToList()), ["kind"] = hungKind.Kind, ["fixed"] = hungKind.Fixed,
                    ["name"] = InteriorReader.Named(e), ["hung"] = e.UniqueId,
                    // a hole thinner than 1/16 in (a seam between pieces) none: the route code closes such gaps anyway
                    ["holes"] = new JsonArray(hs.Where(h => 2 * PlanGeometry.Area(h) / Perimeter(h) >= InteriorReader.Sixteenth)
                                                .Select(h => (JsonNode)Outline(h.Select(q => q + origin).ToList())).ToArray()),
                });
        }
        // what the solid test found standing in the room must have been looked at above: never skipped unseen
        if (inside.Where(e => InteriorReader.InDesign(model, e) && (ObstructionKinds.ContainsKey(e.BuiltInCategory) || plan.StandingWalls?.Contains(e.UniqueId) == true
                                                                   || plan.StandingStairs?.Contains(e.UniqueId) == true
                                                                   || plan.StandingThings?.Contains(e.UniqueId) == true)
                              && !looked.Contains(e.UniqueId))
                  .Select(InteriorReader.Named).FirstOrDefault() is { } missed)
        {
            why = $"{missed} stands in it, but its geometry wasn't read";
            return null;
        }
        // each opening in its floor a stair passes through (a stairwell): nobody walks there; and each piece of a stair's
        // footprint but those lying wholly within another piece sent (a baluster on a tread, a rail over a flight, the
        // stair's own geometry beside its runs': the same floor taken out, exactly, with far fewer corners for the route
        // code to walk round: the twelve-unit building's stair rooms held 144 to 180 pieces each)
        var pieces = (plan.Voids ?? []).Concat(stairPieces).ToList();
        var dropped = new HashSet<int>();
        bool Dropped(int j) => dropped.Contains(j);
        for (var k = 0; k < pieces.Count; k++)
        {
            var area = PlanGeometry.Area(pieces[k]);
            var within = k >= (plan.Voids?.Count ?? 0) && others.Concat(pieces.Where((_, j) => j != k && !Dropped(j)))
                .Any(o => PlanGeometry.Area(o) >= area && PlanGeometry.OverlapArea(pieces[k], o) is { } shared && shared >= area * (1 - 1e-9));
            if (within)
                dropped.Add(k);
            else
                list.Add(new JsonObject { ["outline"] = Outline(pieces[k]), ["kind"] = StandingStair.Kind, ["fixed"] = StandingStair.Fixed });
        }
        return list;
    }

    /// <summary>A hull-read face's part in the hidden-floor check: with its triangles, its hull (the outline sent) checked,
    /// and what it stands over its triangles in plan and, for a flat face, its arcs' slivers between Revit's chords and
    /// the points sent along them (<see cref="Slivers"/>: Revit's triangles chord an arc more coarsely than the points an
    /// inch apart, review round 2; the whole hull checked, so floor in a dip between two such arcs is found, review
    /// round 3); without triangles (a record read before the curved-face PR), its hull taken as what it
    /// stands over, as before.</summary>
    private static void Covers(RevitModel model, SurfaceRecord f, List<List<P2>> outlines, List<List<P2>> hulls, List<List<P2>> cover)
    {
        if (f.Triangles is { Count: > 0 } tris)
        {
            hulls.AddRange(outlines);
            cover.AddRange(Flat(model, tris));
            if (f.Planar)
                cover.AddRange(Slivers(model, f));
        }
        else
            cover.AddRange(outlines);
    }

    /// <summary>A flat face's arcs' slivers in plan: where an edge of one of Revit's triangles is a chord of an arc sent
    /// with points along it (both its corners on the arc's points, 1/8 in at most), the polygon from one corner along
    /// those points to the other, when they bow away from the triangle's third corner: the face's material between
    /// Revit's chord and the arc (the chord lies within the face, the triangle on one side of it; the arc is the face's
    /// edge, so what lies between them is the face's; an arc bending into the face bows toward the triangle: none).
    /// Told per triangle, never by the loop's turn, which a concave curve sent as its start alone can hide or flip (review
    /// round 4).</summary>
    internal static List<List<P2>> Slivers(RevitModel model, SurfaceRecord f)
    {
        var slivers = new List<List<P2>>();
        if (f.Triangles is not { Count: > 0 } triangles)
            return slivers;
        P2 Plan(Xyz q)
        {
            var t = model.InternalToShared.Apply(q);
            return new P2(t.X, t.Y);
        }
        var tris = triangles.Select(t => t.Select(Plan).ToArray()).ToList();
        foreach (var loop in f.Loops)
            for (var i = 0; i < loop.Count; i++)
            {
                if (loop[i].IsLine || loop[i].Along is not { Count: > 0 } along)
                    continue;
                var arc = along.Prepend(loop[i].Start).Append(loop[(i + 1) % loop.Count].Start).Select(Plan).ToList();
                foreach (var t in tris)
                    for (var k = 0; k < 3; k++)
                    {
                        P2 a = t[k], b = t[(k + 1) % 3], c = t[(k + 2) % 3];
                        if (Along(arc, a) is not { } ta || Along(arc, b) is not { } tb || Math.Abs(ta - tb) < 1e-9)
                            continue;
                        if (ta > tb)
                            (a, b, ta, tb) = (b, a, tb, ta);
                        var sliver = new List<P2> { a };
                        for (var j = (int)Math.Floor(ta) + 1; j < tb; j++)
                            sliver.Add(arc[j]);
                        sliver.Add(b);
                        if (sliver.Count < 3)
                            continue;
                        var bow = sliver.Skip(1).SkipLast(1).Select(q => P2.Cross(b - a, q - a)).ToList();
                        var third = P2.Cross(b - a, c - a);
                        // every point between bows to one side, the triangle's third corner on the other
                        if (bow.All(x => x > 1e-12) && third < 0 || bow.All(x => x < -1e-12) && third > 0)
                            slivers.Add(PlanGeometry.SignedArea(sliver) >= 0 ? sliver : Enumerable.Reverse(sliver).ToList());
                    }
            }
        return slivers;
    }

    /// <summary>Where a point lies along a polyline (its segment's index plus how far along it), when it is within 1/8 in
    /// of it; else null.</summary>
    private static double? Along(List<P2> line, P2 p)
    {
        (double Far, double At) best = (double.PositiveInfinity, 0);
        for (var j = 0; j + 1 < line.Count; j++)
        {
            var (a, b) = (line[j], line[j + 1]);
            double dx = b.X - a.X, dy = b.Y - a.Y, len2 = dx * dx + dy * dy;
            var t = len2 > 0 ? Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2, 0, 1) : 0;
            var far = Math.Sqrt(Math.Pow(a.X + t * dx - p.X, 2) + Math.Pow(a.Y + t * dy - p.Y, 2));
            if (far < best.Far)
                best = (far, j + t);
        }
        return best.Far <= 0.125 / 12 ? best.At : null;
    }

    /// <summary>A face read by its hull with its triangles sent (a curved face; a flat one with a curve not read exactly).</summary>
    private static bool IsHullRead(SurfaceRecord f) => (!f.Planar || !Exact(f)) && f.Triangles is { Count: > 0 };

    /// <summary>A face's triangles' union in plan (shared coordinates): its outlines and holes (each anticlockwise),
    /// exactly the floor its triangles stand over, upright ones left out; null when it can't be told (an outline that
    /// won't close, or one triangle's middle left outside it). An overlay of the triangles' edges (<see cref="Overlay"/>):
    /// it holds whatever the triangles do, overlapping, folding over each other (a tube's top and underside), meeting
    /// corner to edge, or staggered (a curved side Revit triangulates with its rows offset). The union PR: an
    /// edge-pairing union failed live on both an elliptical desk's side and a bent-tube chair.</summary>
    internal static (List<List<P2>> Outers, List<List<P2>> Holes)? Union(RevitModel model, IReadOnlyList<Xyz[]> triangles)
    {
        var plan = new List<P2[]>();
        foreach (var t in triangles)
        {
            var q = InteriorReader.Shared(model, t).Select(p => new P2(p.X, p.Y)).ToArray();
            var a = PlanGeometry.SignedArea(q);
            if (Upright(t) || a == 0)
                continue;
            plan.Add(a > 0 ? q : [q[0], q[2], q[1]]);
        }
        if (plan.Count == 0)
            return ([], []);
        return Overlay(plan);
    }

    /// <summary>Tests only: stands in for <see cref="Overlay"/> where a hung element's pieces are joined (null: Overlay),
    /// so a union that can't be told can be pinned. Async-local, so tests running side by side never see another's.</summary>
    internal static readonly AsyncLocal<Func<List<P2[]>, (List<List<P2>> Outers, List<List<P2>> Holes)?>?> JoinOverride = new();

    /// <summary>The union of anticlockwise triangles (<see cref="Union"/>), worked out round the first corner (so
    /// survey-sized coordinates keep their precision): each edge split where another meets it (corners within
    /// <see cref="Tolerance"/> taken as one), each piece kept where the triangles cover one side of it and not the
    /// other, the pieces joined into loops turning right where several leave a corner and cut where one passes a corner
    /// twice; its outlines and holes, each anticlockwise, or null.</summary>
    internal static (List<List<P2>> Outers, List<List<P2>> Holes)? Overlay(List<P2[]> triangles)
    {
        // a sliver under Tolerance across (twice its area over its perimeter) dropped: a tube's side seen edge on
        // (live, a bent-tube chair), material no route could pass anyway
        triangles = triangles.Where(t =>
        {
            var perimeter = Enumerable.Range(0, 3).Sum(i => Math.Sqrt(Math.Pow(t[(i + 1) % 3].X - t[i].X, 2) + Math.Pow(t[(i + 1) % 3].Y - t[i].Y, 2)));
            return perimeter > 0 && 2 * PlanGeometry.Area(t) / perimeter >= Tolerance;
        }).ToList();
        if (triangles.Count == 0)
            return ([], []);
        var origin = triangles[0][0];
        var tris = triangles.Select(t => t.Select(p => p - origin).ToArray()).ToList();
        var segs = tris.SelectMany(t => Enumerable.Range(0, 3).Select(i => (A: t[i], B: t[(i + 1) % 3]))).ToList();
        // the edges' boxes in foot-square cells, so each edge meets only those near it
        const double cell = 1.0;
        (int, int) Cell(double x, double y) => ((int)Math.Floor(x / cell), (int)Math.Floor(y / cell));
        var grid = new Dictionary<(int, int), List<int>>();
        for (var i = 0; i < segs.Count; i++)
        {
            var (a, b) = segs[i];
            var (x0, y0) = Cell(Math.Min(a.X, b.X) - Tolerance, Math.Min(a.Y, b.Y) - Tolerance);
            var (x1, y1) = Cell(Math.Max(a.X, b.X) + Tolerance, Math.Max(a.Y, b.Y) + Tolerance);
            for (var x = x0; x <= x1; x++)
                for (var y = y0; y <= y1; y++)
                {
                    if (!grid.TryGetValue((x, y), out var l))
                        grid[(x, y)] = l = [];
                    l.Add(i);
                }
        }
        // each edge split where another meets it: a corner of either lying on the other (within Tolerance: Revit's
        // corners come in single precision, a hair apart), or a crossing, each point found once for both edges
        var snapped = new Dictionary<(long, long), List<P2>>();
        P2 Snap(P2 p)
        {
            var (kx, ky) = ((long)Math.Floor(p.X / Tolerance), (long)Math.Floor(p.Y / Tolerance));
            for (var ax = kx - 1; ax <= kx + 1; ax++)
                for (var ay = ky - 1; ay <= ky + 1; ay++)
                    if (snapped.TryGetValue((ax, ay), out var l))
                        foreach (var w in l)
                            if (Math.Abs(w.X - p.X) <= Tolerance && Math.Abs(w.Y - p.Y) <= Tolerance)
                                return w;
            if (!snapped.TryGetValue((kx, ky), out var here))
                snapped[(kx, ky)] = here = [];
            here.Add(p);
            return p;
        }
        static bool On(P2 w, P2 a, P2 b)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y, len2 = dx * dx + dy * dy;
            var t = ((w.X - a.X) * dx + (w.Y - a.Y) * dy) / len2;
            return t >= 0 && t <= 1 && Math.Abs(dx * (w.Y - a.Y) - dy * (w.X - a.X)) / Math.Sqrt(len2) <= Tolerance;
        }
        var splits = segs.Select(s => new List<P2> { s.A, s.B }).ToList();
        for (var i = 0; i < segs.Count; i++)
        {
            var (p, q) = segs[i];
            double dx = q.X - p.X, dy = q.Y - p.Y, len2 = dx * dx + dy * dy;
            if (len2 == 0)
                continue;
            var (x0, y0) = Cell(Math.Min(p.X, q.X) - Tolerance, Math.Min(p.Y, q.Y) - Tolerance);
            var (x1, y1) = Cell(Math.Max(p.X, q.X) + Tolerance, Math.Max(p.Y, q.Y) + Tolerance);
            var near = new HashSet<int>();
            for (var x = x0; x <= x1; x++)
                for (var y = y0; y <= y1; y++)
                    if (grid.TryGetValue((x, y), out var l))
                        near.UnionWith(l);
            foreach (var j in near)
            {
                if (j <= i)
                    continue;
                var (r, s) = segs[j];
                double ex = s.X - r.X, ey = s.Y - r.Y, len2j = ex * ex + ey * ey;
                if (len2j == 0)
                    continue;
                var touching = false;
                foreach (var w in new[] { r, s })
                    if (On(w, p, q))
                    {
                        splits[i].Add(w);
                        touching = true;
                    }
                foreach (var w in new[] { p, q })
                    if (On(w, r, s))
                    {
                        splits[j].Add(w);
                        touching = true;
                    }
                if (touching)
                    continue;
                var den = dx * ey - dy * ex;
                if (Math.Abs(den) <= 1e-12 * Math.Sqrt(len2 * len2j))
                    continue;                                     // parallel and apart
                double wx = r.X - p.X, wy = r.Y - p.Y;
                double t = (wx * ey - wy * ex) / den, u = (wx * dy - wy * dx) / den;
                if (t > 0 && t < 1 && u > 0 && u < 1)
                {
                    var c = new P2(p.X + dx * t, p.Y + dy * t);
                    splits[i].Add(c);
                    splits[j].Add(c);
                }
            }
        }
        var pieces = new HashSet<(P2, P2)>();
        for (var i = 0; i < segs.Count; i++)
        {
            var (p, q) = segs[i];
            double dx = q.X - p.X, dy = q.Y - p.Y;
            var points = splits[i].OrderBy(w => (w.X - p.X) * dx + (w.Y - p.Y) * dy).Select(Snap).ToList();
            for (var k = 0; k + 1 < points.Count; k++)
                if (points[k] != points[k + 1])
                    pieces.Add(Ordered(points[k], points[k + 1]));
        }
        // the triangles by cell, for whether a point is covered
        var at = new Dictionary<(int, int), List<int>>();
        for (var i = 0; i < tris.Count; i++)
        {
            var t = tris[i];
            var (x0, y0) = Cell(t.Min(p => p.X) - Tolerance, t.Min(p => p.Y) - Tolerance);
            var (x1, y1) = Cell(t.Max(p => p.X) + Tolerance, t.Max(p => p.Y) + Tolerance);
            for (var x = x0; x <= x1; x++)
                for (var y = y0; y <= y1; y++)
                {
                    if (!at.TryGetValue((x, y), out var l))
                        at[(x, y)] = l = [];
                    l.Add(i);
                }
        }
        // which sides of a piece the triangles cover: one holding its middle inside covers both; one with the piece along
        // an edge (within Tolerance) covers the side its middle is on (told exactly, never by looking a step aside, which
        // missed a tube's thin triangles, live)
        (bool Left, bool Right) Sides(P2 a, P2 b)
        {
            var m = new P2((a.X + b.X) / 2, (a.Y + b.Y) / 2);
            var along = b - a;
            var (left, right) = (false, false);
            if (!at.TryGetValue(Cell(m.X, m.Y), out var l))
                return (false, false);
            foreach (var i in l)
            {
                var t = tris[i];
                var d = Enumerable.Range(0, 3).Select(k =>
                {
                    var e = t[(k + 1) % 3] - t[k];
                    return P2.Cross(e, m - t[k]) / Math.Sqrt(e.X * e.X + e.Y * e.Y);
                }).ToArray();
                if (d.Min() < -Tolerance)
                    continue;                                        // outside it
                if (d.All(x => x > Tolerance))
                    return (true, true);                             // inside it
                // near it by its edges' lines alone, beyond a sharp corner's tip: near only within Tolerance of the
                // triangle itself (its skeptic: needles' tips reached a hole's edges and filled the hole)
                if (Enumerable.Range(0, 3).Min(k => SegmentDistance(m, t[k], t[(k + 1) % 3])) > Tolerance)
                    continue;
                var c = new P2((t[0].X + t[1].X + t[2].X) / 3, (t[0].Y + t[1].Y + t[2].Y) / 3);
                var side = P2.Cross(along, c - a);
                if (side > 0)
                    left = true;
                else if (side < 0)
                    right = true;
                if (left && right)
                    return (true, true);
            }
            return (left, right);
        }
        // a piece is the union's edge where one side of it is covered and the other isn't, the covered side on its left
        var leaving = new Dictionary<P2, List<P2>>();
        var count = 0;
        foreach (var (a, b) in pieces)
        {
            var (left, right) = Sides(a, b);
            if (left == right)
                continue;
            var (from, to) = left ? (a, b) : (b, a);
            if (!leaving.TryGetValue(from, out var l))
                leaving[from] = l = [];
            l.Add(to);
            count++;
        }
        // the edges joined into loops, turning right where several leave a corner
        var loops = new List<List<P2>>();
        var used = new HashSet<(P2, P2)>();
        foreach (var start in leaving.Keys.ToList())
            foreach (var first in leaving[start].ToList())
            {
                if (used.Contains((start, first)))
                    continue;
                var loop = new List<P2> { start };
                used.Add((start, first));
                var (prev, cur) = (start, first);
                var steps = 0;
                while (cur != start)
                {
                    loop.Add(cur);
                    if (!leaving.TryGetValue(cur, out var outs) || steps++ > count)
                        return null;
                    var back = Math.Atan2(prev.Y - cur.Y, prev.X - cur.X);
                    P2? next = null;
                    var best = double.PositiveInfinity;
                    foreach (var c in outs)
                    {
                        if (used.Contains((cur, c)))
                            continue;
                        var turn = Math.Atan2(c.Y - cur.Y, c.X - cur.X) - back;
                        while (turn <= 0)
                            turn += 2 * Math.PI;
                        if (turn < best)
                            (best, next) = (turn, c);
                    }
                    if (next is not { } to)
                        return null;
                    used.Add((cur, to));
                    (prev, cur) = (cur, to);
                }
                // a loop passing a corner twice (two pieces touching at a point) cut there into simple loops
                var stack = new List<P2>();
                foreach (var p in loop)
                {
                    var k = stack.IndexOf(p);
                    if (k >= 0)
                    {
                        loops.Add(stack.GetRange(k, stack.Count - k));
                        stack.RemoveRange(k + 1, stack.Count - k - 1);
                    }
                    else
                        stack.Add(p);
                }
                loops.Add(stack);
            }
        if (used.Count != count)
            return null;
        loops.RemoveAll(l => l.Count < 3);
        var outers = loops.Where(l => PlanGeometry.SignedArea(l) > 0).Select(l => l.Select(p => p + origin).ToList()).ToList();
        var holes = loops.Where(l => PlanGeometry.SignedArea(l) < 0).Select(l => l.Select(p => p + origin).Reverse().ToList()).ToList();
        // every triangle's middle within the union (inside its loops by the even-odd rule): else it can't be told
        foreach (var t in triangles)
        {
            var c = new P2((t[0].X + t[1].X + t[2].X) / 3, (t[0].Y + t[1].Y + t[2].Y) / 3);
            if (outers.Concat(holes).Count(l => Side(c, l) > 0) % 2 == 0)
                return null;
        }
        return (outers, holes);
    }

    /// <summary>How near two points or a point and an edge must be to be one (ft): Revit gives a mesh's corners in single
    /// precision, about 4e-6 ft apart at 36 ft from the origin (a bent-tube chair's corners failed at 1e-9, live).</summary>
    private const double Tolerance = 1e-5;


    /// <summary>A point's distance to a segment.</summary>
    private static double SegmentDistance(P2 p, P2 a, P2 b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, len2 = dx * dx + dy * dy;
        var t = len2 > 0 ? Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2, 0, 1) : 0;
        double fx = a.X + t * dx - p.X, fy = a.Y + t * dy - p.Y;
        return Math.Sqrt(fx * fx + fy * fy);
    }

    private static (P2, P2) Ordered(P2 a, P2 b) => a.X < b.X || a.X == b.X && a.Y < b.Y ? (a, b) : (b, a);

    /// <summary>A triangle standing upright: its plan area at most 1e-5 of its own (its normal within 1e-5 of level: a
    /// lean under 0.001 degree; Revit's corners where a curved side is cut can stand a hair apart, review of the
    /// curved-face PR's live check).</summary>
    internal static bool Upright(Xyz[] t)
    {
        double ux = t[1].X - t[0].X, uy = t[1].Y - t[0].Y, uz = t[1].Z - t[0].Z;
        double vx = t[2].X - t[0].X, vy = t[2].Y - t[0].Y, vz = t[2].Z - t[0].Z;
        double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
        return Math.Abs(nz) <= 1e-5 * Math.Sqrt(nx * nx + ny * ny + nz * nz);
    }

    /// <summary>The points a hull-read face's hull is taken round, in plan: its points and its triangles' corners (a flat
    /// face with an ellipse or a spline sends its curves' starts alone: its triangles hold its bulges, which its upright
    /// sides' hulls held before they were left out: the curved-face PR's skeptics).</summary>
    private static IEnumerable<P2> HullPoints(RevitModel model, SurfaceRecord f) =>
        InteriorReader.Shared(model, f.Points.Concat(f.Triangles?.SelectMany(t => t) ?? [])).Select(q => new P2(q.X, q.Y));

    /// <summary>Triangles in plan (shared coordinates), anticlockwise, those standing upright left out.</summary>
    internal static List<List<P2>> Flat(RevitModel model, IReadOnlyList<Xyz[]> triangles)
    {
        var flat = new List<List<P2>>();
        foreach (var t in triangles)
        {
            if (Upright(t))
                continue;
            var q = InteriorReader.Shared(model, t).Select(p => new P2(p.X, p.Y)).ToList();
            var a = PlanGeometry.SignedArea(q);
            if (a == 0)
                continue;
            if (a < 0)
                q.Reverse();
            flat.Add(q);
        }
        return flat;
    }

    /// <summary>The refusal's words for floor a hull covers that the element doesn't stand on.</summary>
    private static string HiddenWhy(string named, P2 spot) =>
        $"{named} is read by the outline round its points (a curved face of it, or a flat one with curves other than " +
        $"arcs), which covers floor it doesn't stand on (at {spot.X:0.##}, {spot.Y:0.##}), floor no escape route would be " +
        "measured from";

    /// <summary>The grid the hidden-floor check looks at a hull on (ft): every half inch.</summary>
    private const double HiddenStep = 0.5 / 12;

    /// <summary>How far a spot in a hull must be from all the element stands over to be floor it covers (ft): 1/8 in.
    /// A hull is taken round the face's points and the very corners of its triangles, and what it stands over holds its
    /// triangles and its arcs' slivers, so where the element is convex they meet; an exact outline or an arc's points
    /// stand at most 1/16 in out. Two tolerances remain: floor under a hull narrower than about an inch (a spot 1/8 in
    /// clear and the half-inch grid's half diagonal) may go unseen, nobody standing there; and where a curve bends into
    /// the element (an arc bending in, or any curve not an arc), Revit's triangles chord across the floor it bends
    /// round, by Revit's triangle tolerance (review rounds 2 and 4); and floor behind a throat under 1/8 in wide, where
    /// another curve's corner comes within 1/8 in of an arc sent with points, may be taken for the arc's sliver (its
    /// verifying skeptic: no one passes such a throat).</summary>
    private const double HiddenClear = 0.125 / 12;

    /// <summary>A spot within one of <paramref name="hulls"/> at least <see cref="HiddenClear"/> from everything in
    /// <paramref name="cover"/> (what the element stands over: its exact footprints, its triangles in plan): floor the
    /// hull covers that the element doesn't stand on, so floor the route code never samples, its most remote point
    /// possibly there, however narrow or shallow (the curved-face PR: the coordinator, 2026-12-02, and its skeptics:
    /// the route code samples all floor, so no width of it may be hidden); only spots on the room's floor
    /// (<paramref name="onFloor"/>: a hull reaching into a wall covers no floor there); null when there is none.</summary>
    internal static P2? Hidden(List<List<P2>> hulls, List<List<P2>> cover, Func<P2, bool> onFloor)
    {
        if (hulls.Count == 0)
            return null;
        // the cover by foot-square cells, each polygon in every cell its box (grown by the clearance) meets
        var cells = new Dictionary<(int, int), List<int>>();
        for (var i = 0; i < cover.Count; i++)
        {
            var c = cover[i];
            int cx0 = (int)Math.Floor(c.Min(p => p.X) - HiddenClear), cx1 = (int)Math.Floor(c.Max(p => p.X) + HiddenClear);
            int cy0 = (int)Math.Floor(c.Min(p => p.Y) - HiddenClear), cy1 = (int)Math.Floor(c.Max(p => p.Y) + HiddenClear);
            for (var x = cx0; x <= cx1; x++)
                for (var y = cy0; y <= cy1; y++)
                {
                    if (!cells.TryGetValue((x, y), out var list))
                        cells[(x, y)] = list = [];
                    list.Add(i);
                }
        }
        bool Uncovered(P2 c)
        {
            if (!cells.TryGetValue(((int)Math.Floor(c.X), (int)Math.Floor(c.Y)), out var near))
                return true;
            foreach (var i in near)
                if (Side(c, cover[i]) >= 0 || Distance(c, cover[i]) < HiddenClear)
                    return false;
            return true;
        }
        foreach (var hull in hulls)
        {
            int x0 = (int)Math.Floor(hull.Min(p => p.X) / HiddenStep), x1 = (int)Math.Ceiling(hull.Max(p => p.X) / HiddenStep);
            int y0 = (int)Math.Floor(hull.Min(p => p.Y) / HiddenStep), y1 = (int)Math.Ceiling(hull.Max(p => p.Y) / HiddenStep);
            for (var i = x0; i <= x1; i++)
                for (var j = y0; j <= y1; j++)
                {
                    var c = new P2(i * HiddenStep, j * HiddenStep);
                    if (Side(c, hull) > 0 && onFloor(c) && Uncovered(c))
                        return c;
                }
        }
        return null;
    }

    /// <summary>How far out of a wall a thing on it may stand and be sent solid, never a piece of the floor measured
    /// again taken as floor (ft): 4 in (a switch, an outlet, a panel). Solid, it narrows the measured width by its full
    /// depth: Gordium's cautious reading of BCNYS 1005.7.3 and 1003.3.4, 1005.7.2's 1 1/2 in trim allowance not applied
    /// (what is trim isn't read).</summary>
    internal const double WallMounted = 4.0 / 12;

    /// <summary>A point's distance to a loop's edges (ft).</summary>
    private static double Distance(P2 p, List<P2> ring)
    {
        var least = double.PositiveInfinity;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
        {
            var (a, b) = (ring[i], ring[j]);
            double dx = b.X - a.X, dy = b.Y - a.Y, len2 = dx * dx + dy * dy;
            var t = len2 > 0 ? Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2, 0, 1) : 0;
            double fx = a.X + t * dx - p.X, fy = a.Y + t * dy - p.Y;
            least = Math.Min(least, Math.Sqrt(fx * fx + fy * fy));
        }
        return least;
    }

    /// <summary>The lowest point of what of an element is in a room's band (shared, ft); null when none of it is.</summary>
    internal static double? Lowest(RevitModel model, NearbyElement e) =>
        (e.Banded ?? []).SelectMany(f => InteriorReader.Shared(model, f.Points)).Select(p => (double?)p.Z).Min();

    /// <summary>A loop's perimeter (ft).</summary>
    private static double Perimeter(List<P2> ring) =>
        ring.Select((p, i) => Math.Sqrt(Math.Pow(ring[(i + 1) % ring.Count].X - p.X, 2) + Math.Pow(ring[(i + 1) % ring.Count].Y - p.Y, 2))).Sum();

    /// <summary>How far apart two loops' edges come (ft): the least distance from a corner of either to an edge of the
    /// other (where the edges don't cross, the least between them).</summary>
    internal static double Apart(List<P2> a, List<P2> b) =>
        Math.Min(a.Min(p => Distance(p, b)), b.Min(p => Distance(p, a)));

    /// <summary>How far a face read by its triangles' union may reach past the face in plan (ft): half its longest edge
    /// not on a straight edge of the face. Every other edge is one of Revit's chords of a curve, its corners on the curve;
    /// a curve of at most a half circle between them (one turning more would hold a third corner) lies within half the
    /// chord of it, so an arc bending into the face makes the union no larger than that (GOD-14: never outward).</summary>
    internal static double ChordSlack(RevitModel model, SurfaceRecord f, IEnumerable<List<P2>> rings)
    {
        P2 Plan(Xyz q) { var t = model.InternalToShared.Apply(q); return new P2(t.X, t.Y); }
        var straight = f.Loops.SelectMany(l => l.Select((c, i) => (c, i)).Where(x => x.c.IsLine)
                                                .Select(x => (A: Plan(x.c.Start), B: Plan(l[(x.i + 1) % l.Count].Start)))).ToList();
        var most = 0.0;
        foreach (var ring in rings)
            for (var i = 0; i < ring.Count; i++)
            {
                var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
                // on a straight edge within 1e-4 ft (Revit gives triangles in single precision: corners 1e-5 ft off)
                if (straight.Any(x => DistanceToSegment(a, x.A, x.B) <= 1e-4 && DistanceToSegment(b, x.A, x.B) <= 1e-4))
                    continue;
                most = Math.Max(most, Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Y - a.Y, 2)));
            }
        return most / 2;
    }

    /// <summary>The longest edge of a face's triangles in plan (ft).</summary>
    private static double LongestEdge(RevitModel model, IReadOnlyList<Xyz[]> triangles) =>
        triangles.Select(t => t.Select(model.InternalToShared.Apply).ToArray())
                 .SelectMany(t => t.Select((p, i) => Math.Sqrt(Math.Pow(t[(i + 1) % t.Length].X - p.X, 2) + Math.Pow(t[(i + 1) % t.Length].Y - p.Y, 2))))
                 .DefaultIfEmpty(0).Max();

    /// <summary>What of an element's flat tops in the band (<see cref="NearbyElement.Banded"/>; its curved ones are
    /// <see cref="CurvedTops"/>) any part of which is 4 ft up or less (<see cref="PlatformTop"/>) nothing of it covers, in plan within the room (local from
    /// <paramref name="origin"/>), as the points of those open parts (pieces more than a hair: 1e-4 sq ft), with the
    /// lowest such top's height (<paramref name="lowest"/>): what a person may stand on of it. A top covered by a flat
    /// face of straight edges of the same element higher than it but under 24 in above its lowest point (a shelf in a
    /// cabinet, shelving's shelves under its top) is no open top. A top is taken by its outline where it is read exactly,
    /// else by its hull (larger). Null, with why, where a top or a face covering it isn't a simple outline. The route
    /// reader's platform test (<see cref="StandingProblem"/>) and the interior reader's joined test
    /// (<see cref="InteriorReader.BuiltIns"/>: #505 review round 3, shelving's covered shelves were joined as tops) read
    /// it alike.</summary>
    internal static List<P2>? OpenTops(RevitModel model, NearbyElement e, double floor, List<P2> room, P2 origin, out double lowest, out string? why)
    {
        why = null;
        lowest = double.PositiveInfinity;
        static bool Standable(List<P2> piece) => piece.Count >= 3 && PlanGeometry.Area(piece) > 1e-4;
        var faces = (e.Banded ?? []).Select(f => (Face: f, Points: InteriorReader.Shared(model, f.Points))).Where(x => x.Points.Count > 0).ToList();
        List<List<P2>> Local(IEnumerable<List<P2>> loops) => loops.Select(l => PlanGeometry.Local(l, origin)).ToList();
        static bool Read(SurfaceRecord f) => f.Planar && Exact(f);
        List<P2>? Hulled(SurfaceRecord f) => Hull(HullPoints(model, f).Select(p => new P2(p.X - origin.X, p.Y - origin.Y)));
        var open = new List<P2>();
        foreach (var (f, pts) in faces)
        {
            if (!f.Planar || InteriorReader.Turned(model, f.Normal).Z <= 1e-9)
                continue;                                    // a side, an underside, or a curved face (its hull below)
            // a top any part of which is 4 ft up or less (a ramp's sloped top crossing 4 ft too: its verify pass), judged
            // by what of the thing is over its highest point
            var top = pts.Max(p => p.Z);
            if (pts.Min(p => p.Z) > floor + PlatformTop)
                continue;
            // the top's part in the room: its outline read exactly, or its hull (larger)
            var region = Read(f) ? PlanGeometry.Over(room, Local(PlanLoops(model, f)))
                : Hulled(f) is { } hull ? PlanGeometry.Overlap(room, hull) : new List<List<P2>>();
            if (region is null)
            {
                why = $"a top of {InteriorReader.Named(e)} in it isn't a simple outline in plan, so whether a person may stand on it isn't read";
                return null;
            }
            // less what of it is over that top: every flat face of straight edges higher than it, but under 24 in above
            // its lowest point all of it (a shelf in a cabinet; a raked stage's low end too, its skeptic; the train 8 to-do, round 4's skeptic T2: a stage under a canopy on a
            // post was covered however much clearance was between them; the coordinator, 2026-12-02: with 24 in or more
            // clear a person stands or sits upright on it, a platform), by its own region
            if (Uncovered(model, faces, f, top, pts.Min(p => p.Z), region, origin) is not { } left)
            {
                why = $"a face of {InteriorReader.Named(e)} in it isn't a simple outline in plan, so whether a person may stand on it isn't read";
                return null;
            }
            if (left.Count == 0)
                continue;
            open.AddRange(left.Where(Standable).SelectMany(p => p));
            lowest = Math.Min(lowest, top);
        }
        return open;
    }

    /// <summary>Whether a face in the band is a curved top a person may stand on, its lowest point at the platform height
    /// over the floor or lower (<see cref="PlatformTop"/>: a curved ramp crossing 4 ft too, merge train 8, round 2), and
    /// never a curved face standing upright (all its triangles <see cref="Upright"/>: a column's or a shelf's side), nor,
    /// with no triangles (a record read before them), one any part of which is higher. The platform test
    /// (<see cref="StandingProblem"/>) and the low curved tops it shares (<see cref="CurvedTops"/>) read it alike.</summary>
    internal static bool LowCurved(SurfaceRecord f, List<Xyz> pts, double floor) =>
        !f.Planar && pts.Count > 0 && pts.Min(p => p.Z) <= floor + PlatformTop
        && !(f.Triangles is { Count: > 0 } tris && tris.All(Upright))
        && !(f.Triangles is not { Count: > 0 } && pts.Max(p => p.Z) > floor + PlatformTop);

    /// <summary>The plan points of an element's low curved tops in the band (<see cref="LowCurved"/>), each by the hull of
    /// its points (larger than it), clipped to the room (local plan from <paramref name="origin"/>; where the clip isn't
    /// read, the whole hull: larger still), less what a flat face of the element covers, as for a flat top
    /// (<see cref="Uncovered"/>: a round rod under a board is no top). A curved top is never an open top (<see cref="OpenTops"/>, flat tops alone);
    /// the platform test judges each alone by its hull, and the interior reader's joined test
    /// (<see cref="InteriorReader.BuiltIns"/>) joins these with its pieces' open tops (#505 review round 4: a Floor strip
    /// beside a curved-top generic model, 20 in each, was walked round piece by piece).</summary>
    internal static List<P2> CurvedTops(RevitModel model, NearbyElement e, double floor, List<P2> room, P2 origin)
    {
        static bool Standable(List<P2> piece) => piece.Count >= 3 && PlanGeometry.Area(piece) > 1e-4;
        var faces = (e.Banded ?? []).Select(f => (Face: f, Points: InteriorReader.Shared(model, f.Points))).Where(x => x.Points.Count > 0).ToList();
        var got = new List<P2>();
        foreach (var (f, pts) in faces)
        {
            if (!LowCurved(f, pts, floor) || Hull(HullPoints(model, f).Select(p => new P2(p.X - origin.X, p.Y - origin.Y))) is not { } h)
                continue;
            var region = PlanGeometry.Overlap(room, h) ?? [h];
            // less what of it a flat face of the element covers, as for a flat top (#505 review round 5: wire shelving's
            // round rods under its boards were joined as tops); where that isn't read, all of it (larger)
            var left = Uncovered(model, faces, f, pts.Max(p => p.Z), pts.Min(p => p.Z), region, origin) ?? region;
            got.AddRange(left.Where(Standable).SelectMany(p => p));
        }
        return got;
    }

    /// <summary>What of a top's region in plan (local from <paramref name="origin"/>) nothing of the same element covers:
    /// less every flat face of straight edges of it (an arc's outline stands up to 1/16 in out of it, which would cover a
    /// hair more than it does) higher than the top (<paramref name="top"/>, its highest point) but under 24 in above its
    /// lowest point (<paramref name="lowest"/>) all of it, by its own outline: a shelf in a cabinet, a rod under a board;
    /// a raked stage's low end too (its skeptic); with 24 in or more clear a person stands or sits upright on it, a
    /// platform (the coordinator, 2026-12-02; the train 8 to-do, round 4's skeptic T2: a stage under a canopy on a post
    /// was covered however much clearance was between them). Null where a face's outline isn't simple. The flat tops'
    /// reading (<see cref="OpenTops"/>) and the curved tops' (<see cref="CurvedTops"/>) share it.</summary>
    private static List<List<P2>>? Uncovered(RevitModel model, List<(SurfaceRecord Face, List<Xyz> Points)> faces, SurfaceRecord self,
                                             double top, double lowest, List<List<P2>> region, P2 origin)
    {
        static bool Straight(SurfaceRecord f) => f.Planar && f.Loops.All(l => l.All(c => c.IsLine));
        var left = region;
        foreach (var (g, gp) in faces)
        {
            if (ReferenceEquals(g, self) || !Straight(g) || Math.Abs(InteriorReader.Turned(model, g.Normal).Z) <= 1e-9
                || gp.Min(p => p.Z) <= top + InteriorReader.Sixteenth || gp.Max(p => p.Z) >= lowest + Stand - 1e-9)
                continue;
            var loops = PlanLoops(model, g).Select(l => PlanGeometry.Local(l, origin)).ToList();
            var next = new List<List<P2>>();
            foreach (var piece in left)
            {
                if (PlanGeometry.Over(piece, loops) is not { } covered)
                    return null;
                var rest = new List<List<P2>> { piece };
                foreach (var c in covered)
                    rest = PlanGeometry.Subtract(rest, c) ?? rest;
                next.AddRange(rest);
            }
            left = next;
        }
        return left;
    }

    /// <summary>Why a thing of an open-ended category standing in a room (<see cref="CategoryRole.Open"/>: shelving, a
    /// column) can't be walked round as an obstruction, from what of it is in the band (null when it can; whether it
    /// reaches the floor is every category's test, <see cref="Obstructions"/>): its tops no higher than
    /// <see cref="PlatformTop"/> with no more of it
    /// over them, 24 in or more across both ways together (a stair's treads, each under 24 in deep, together are steps
    /// people stand on: review round 3) within the room (<paramref name="room"/>, local plan from
    /// <paramref name="origin"/>): a platform or a stage a person may stand on, whose floor would go unmeasured. A top
    /// counts as covered only under a flat face of straight edges above it, all of it under 24 in above the top (exact; with
    /// 24 in or more clear a person stands or sits upright on it: a platform); a top is taken by its outline where
    /// it is read exactly (straight edges, or arcs sent with points: the outline never smaller than the face), else by
    /// the hull of its points and its triangles' corners (larger: the cautious side), and the parts left uncovered are
    /// judged by their plan box together (larger than any one part: the cautious side).</summary>
    internal static string? StandingProblem(RevitModel model, NearbyElement e, double floor, List<P2> room, P2 origin)
    {
        // a piece of an open top left after what covers it is taken off, more than a hair: Revit's cut can move a corner
        // by about 1e-7 ft, and slivers along a shelf's edges (areas near 1e-6 sq ft), together, could span 24 in (its
        // verify pass); 1e-4 sq ft (1/70 sq in) is far above that and far below anything a person stands on
        static bool Standable(List<P2> piece) => piece.Count >= 3 && PlanGeometry.Area(piece) > 1e-4;
        var faces = (e.Banded ?? []).Select(f => (Face: f, Points: InteriorReader.Shared(model, f.Points))).Where(x => x.Points.Count > 0).ToList();
        if (faces.Count == 0)
            return null;
        List<List<P2>> Local(IEnumerable<List<P2>> loops) => loops.Select(l => PlanGeometry.Local(l, origin)).ToList();
        // a top and what it stands on: a flat face read exactly, straight edges or arcs sent with points (merge train 8, F2
        // and F3: an arc-edged top was judged by its points on the arc, inside it, so a 24.0 in round top read 23.9 in,
        // and a round column's caps were never what it stands on)
        static bool Read(SurfaceRecord f) => f.Planar && Exact(f);
        // any other face by the hull of its points and its triangles' corners (a curve that isn't an arc sends its start
        // alone, so its points may hold no area: merge train 8, F4)
        List<P2>? Hulled(SurfaceRecord f) => Hull(HullPoints(model, f).Select(p => new P2(p.X - origin.X, p.Y - origin.Y)));
        // a face's arcs sent with points, each as the polyline its outline holds (its start, its points, the next curve's
        // start), in plan
        List<List<P2>> ArcLines(SurfaceRecord f) =>
            f.Loops.SelectMany(l => l.Select((c, i) => (c, i)).Where(x => !x.c.IsLine && x.c.Along is { Count: > 0 })
                                     .Select(x => x.c.Along!.Prepend(x.c.Start).Append(l[(x.i + 1) % l.Count].Start)
                                                   .Select(model.InternalToShared.Apply).Select(q => new P2(q.X, q.Y)).ToList()))
             .ToList();
        // a face's arcs read on its material's side (the train 8 to-do, its verify pass V2: what a deck stands on read by
        // the outline that holds it stood up to 1/16 in out of each arc, so where a deck's edge cuts a round footprint at a
        // slant the open part read up to 0.4 in short): the add-in sends each arc's points on its open side (the polygon
        // round a bulging arc, points on one bending into the material), so a bulging arc is read by the points where
        // that polygon touches it (its corners' midpoints) and a bending one by the polygon round it (where the tangents
        // at its points meet). Which, exactly (its skeptic: a probe in the arc's cap missed a thin curved base, read
        // bending, its footprint 0.12 in out): an outer loop holds its material inside, a hole outside; the loop's turn
        // (its area's sign) says which hand that is (a hole when an odd number of loops hold it), and the arc bulges where its middle point lies on the other hand
        // of its chord
        P2 Plan(Xyz q) { var t = model.InternalToShared.Apply(q); return new P2(t.X, t.Y); }
        List<(int Loop, int Curve, List<P2> Points)> MaterialArcs(SurfaceRecord f)
        {
            var polys = f.Loops.Select(l => l.SelectMany(c => c.Along is { } al ? al.Prepend(c.Start) : new[] { c.Start }).Select(Plan).ToList()).ToList();
            var out_ = new List<(int, int, List<P2>)>();
            for (var k = 0; k < f.Loops.Count; k++)
            {
                var l = f.Loops[k];
                var poly = polys[k];
                // a hole when an odd number of loops hold it (an island in a hole is an outline again, as Regions counts:
                // its skeptic, an island read as a hole, its footprint 0.12 in out)
                var hole = polys.Where((o, j) => j != k && Within(poly, o) && !Within(o, poly)).Count() % 2 == 1;
                var turn = poly.Select((p, j) => p.X * poly[(j + 1) % poly.Count].Y - poly[(j + 1) % poly.Count].X * p.Y).Sum();
                var materialLeft = hole ? turn < 0 : turn > 0;
                for (var i = 0; i < l.Count; i++)
                {
                    if (l[i].IsLine || l[i].Along is not { Count: > 0 } along)
                        continue;
                    var (from, to) = (Plan(l[i].Start), Plan(l[(i + 1) % l.Count].Start));
                    var a = along.Select(Plan).ToList();
                    var bow = a[a.Count / 2];
                    var cross = (to.X - from.X) * (bow.Y - from.Y) - (to.Y - from.Y) * (bow.X - from.X);
                    if (Math.Abs(cross) < 1e-12)
                    {
                        out_.Add((k, i, a));                 // no bow to read: its points as sent
                        continue;
                    }
                    if (materialLeft ? cross < 0 : cross > 0)
                    {
                        out_.Add((k, i, a.Zip(a.Skip(1), (p, q) => new P2((p.X + q.X) / 2, (p.Y + q.Y) / 2)).ToList()));
                        continue;
                    }
                    // bending into the material: its points are on the arc; its centre from three of them
                    var on = a.Prepend(from).Append(to).ToList();
                    // worked from its start (its skeptic: in survey coordinates, 875,000 ft out, the centre was lost by up
                    // to 0.5 in on a 1 in fillet)
                    var (bx, by, cx, cy) = (bow.X - from.X, bow.Y - from.Y, to.X - from.X, to.Y - from.Y);
                    var d = 2 * (bx * cy - cx * by);
                    if (Math.Abs(d) < 1e-12)
                    {
                        out_.Add((k, i, a));                 // no bow to read: its points as sent
                        continue;
                    }
                    var ux = from.X + (cy * (bx * bx + by * by) - by * (cx * cx + cy * cy)) / d;
                    var uy = from.Y + (bx * (cx * cx + cy * cy) - cx * (bx * bx + by * by)) / d;
                    var r2 = (from.X - ux) * (from.X - ux) + (from.Y - uy) * (from.Y - uy);
                    out_.Add((k, i, on.Zip(on.Skip(1), (p, q) =>
                    {
                        var (mx, my) = ((p.X + q.X) / 2 - ux, (p.Y + q.Y) / 2 - uy);
                        var m2 = mx * mx + my * my;
                        return m2 <= 1e-18 ? new P2(ux, uy) : new P2(ux + mx * r2 / m2, uy + my * r2 / m2);
                    }).ToList()));
                }
            }
            return out_;
        }
        // the face's loops so (its curves' starts, each arc's points on its material's side)
        List<List<P2>> MaterialLoops(SurfaceRecord f)
        {
            var arcs = MaterialArcs(f).ToDictionary(x => (x.Loop, x.Curve), x => x.Points);
            return f.Loops.Select((l, k) => PlanGeometry.Clean(l.SelectMany((c, i) =>
                       arcs.TryGetValue((k, i), out var pts) ? pts.Prepend(Plan(c.Start)) : new[] { Plan(c.Start) }).ToList()))
                   .OfType<List<P2>>().ToList();
        }
        // each arc as that polyline (its start, its points, the next curve's start)
        List<List<P2>> MaterialLines(SurfaceRecord f) =>
            MaterialArcs(f).Select(x => x.Points.Prepend(Plan(f.Loops[x.Loop][x.Curve].Start))
                                                .Append(Plan(f.Loops[x.Loop][(x.Curve + 1) % f.Loops[x.Loop].Count].Start)).ToList()).ToList();
        // what of its low tops nothing of it covers, judged together (review round 3: each tread of a stair drawn as a
        // generic model is under 24 in deep alone; together they are a stair people stand on): OpenTops, which the
        // interior reader's joined test reads too
        if (OpenTops(model, e, floor, room, origin, out var lowest, out var topsWhy) is not { } open)
            return topsWhy;
        if (open.Count > 0 && open.Max(p => p.X) - open.Min(p => p.X) >= Stand - 1e-9 && open.Max(p => p.Y) - open.Min(p => p.Y) >= Stand - 1e-9)
            return $"{InteriorReader.Named(e)} has a top {ClearStamp.Inches(lowest - floor)} above its floor with nothing of it over it " +
                   "(its open tops together 24 in or more across): a platform or steps a person may stand on, so where it stands isn't read";
        // a deck higher than the platform height over floor the thing doesn't stand on (a loft or a storage mezzanine on
        // posts drawn as one generic model: its band holds the posts alone; review round 4): from its whole geometry, any
        // top higher than 4 ft with a part 24 in or more across both ways not over its own footprint in the band (a tall
        // shelf's top is over the shelves under it). Its geometry not read: whether it has one isn't known
        if (e.GeometryFailed || e.Faces is null)
            return $"the geometry of {InteriorReader.Named(e)} isn't read whole, so whether it holds a deck a person may stand on isn't read";
        // what it stands on is its band faces at a person's height (4 ft up or less): a deck's own slice of the band is
        // never what the deck stands on (its verify pass: a loft 5.5 to 6 ft up on posts was "over itself")
        var footprint = faces.Where(x => Read(x.Face) && Math.Abs(InteriorReader.Turned(model, x.Face.Normal).Z) > 1e-9
                                         && x.Points.Max(p => p.Z) <= floor + PlatformTop)
                             .Select(x => (Loops: Local(MaterialLoops(x.Face)), Arcs: Local([.. ArcLines(x.Face), .. MaterialLines(x.Face)]),
                                           Outline: Local(PlanLoops(model, x.Face)))).ToList();
        // a tip left a hair beyond what it stands on (its arcs hug either the outline's or the material's polyline: the
        // train 8 to-do, V2): a round column's top and its band's cap, each drawn round its circle
        // with corners at other turns, stand up to 1/16 in out of each other all round, tips that together spanned 24 in
        // (merge train 8, F2: a round column refused as a loft). A piece under 1/8 in thick (twice its area over its
        // perimeter) all of whose edges, looked at every inch, lie within 1/8 in both of an arc of a footprint (its start,
        // its points along it and the next curve's start: never a straight edge of the same face, round 4: a cabinet with
        // one rounded corner) and of the top's own outline; never a piece judged by thickness alone (round 2: a room or a
        // top that isn't convex is cut into thin triangles, a whole platform among them), nor a strip along a straight
        // footprint (round 3, skeptic R1: a walkway beside a cabinet, a post standing proud of it, lost its 1/8 in edge),
        // nor one whose corners alone are near (round 3, its cold reviewer: a strip along a catwalk's edge)
        bool Tip(List<P2> piece, List<List<P2>> top)
        {
            var perimeter = piece.Select((p, i) => Math.Sqrt(Math.Pow(piece[(i + 1) % piece.Count].X - p.X, 2) + Math.Pow(piece[(i + 1) % piece.Count].Y - p.Y, 2))).Sum();
            if (perimeter <= 0 || 2 * PlanGeometry.Area(piece) / perimeter >= CurveSlack)
                return false;
            bool Near(P2 v) => footprint.Any(x => x.Arcs.Any(arc => Along(arc, v) is not null)) && top.Any(l => Distance(v, l) <= CurveSlack);
            for (var i = 0; i < piece.Count; i++)
            {
                var (a, b) = (piece[i], piece[(i + 1) % piece.Count]);
                var steps = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Y - a.Y, 2)) * 12));
                for (var k = 0; k < steps; k++)
                    if (!Near(new P2(a.X + (b.X - a.X) * k / steps, a.Y + (b.Y - a.Y) * k / steps)))
                        return false;
            }
            return true;
        }
        // a footprint read on its material's side is never larger than it is (the train 8 to-do: read by its outline, a
        // deck's edge cutting a round footprint at a slant left up to 0.4 in less open). But beside an arc, a footprint's
        // or a top's, what is set aside as its ring may still hold up to 1/16 in of true open floor (the band between a
        // top's arcs read on its material's side and its outline: review round 6): there 1/8 in is allowed, as on main,
        // so a deck that may read short beside an arc is refused, never walked round
        var arcs = footprint.Any(x => x.Arcs.Count > 0);
        // what of its high tops is over floor it doesn't stand on, judged together (round 4, skeptic T1: a loft drawn as
        // three boards, each 16 in, was walked round: its open parts are judged together, as its low tops' are)
        var decks = new List<P2>();
        var deckTop = double.PositiveInfinity;
        foreach (var f in e.Faces)
        {
            var pts = InteriorReader.Shared(model, f.Points);
            if (pts.Count == 0 || pts.Min(p => p.Z) <= floor + PlatformTop || (f.Planar && InteriorReader.Turned(model, f.Normal).Z <= 1e-9))
                continue;                                    // low (read above), a side or an underside
            var outline = Read(f) ? Local(PlanLoops(model, f)) : Hulled(f) is { } hull ? new List<List<P2>> { hull } : new List<List<P2>>();
            var region = Read(f) ? PlanGeometry.Over(room, outline)
                : outline.Count > 0 ? PlanGeometry.Overlap(room, outline[0]) : new List<List<P2>>();
            if (region is null)
                return $"a top of {InteriorReader.Named(e)} in it isn't a simple outline in plan, so whether a person may stand on it isn't read";
            var left = region;
            foreach (var (loops, _, _) in footprint)
            {
                var next = new List<List<P2>>();
                foreach (var piece in left)
                {
                    if (PlanGeometry.Over(piece, loops) is not { } under)
                        return $"a face of {InteriorReader.Named(e)} in it isn't a simple outline in plan, so whether a person may stand on it isn't read";
                    var rest = new List<List<P2>> { piece };
                    foreach (var c in under)
                        rest = PlanGeometry.Subtract(rest, c) ?? rest;
                    next.AddRange(rest);
                }
                left = next;
            }
            // a piece too small alone, or hugging an arc, is noise only alone: one sharing a corner with a piece kept (or
            // with one so joined) is part of that open floor (its skeptic: with no allowance, the fragments of a bite near its narrow mouth, dropped, read
            // it 0.008 in short)
            var whole = left.Where(p => Standable(p) && !Tip(p, outline)).ToList();
            // (never set aside as a tip then: a tip joined to open floor is that floor's edge, its round 2), thicker than
            // Revit's cut noise (twice its area over its perimeter 1e-6 ft or more: its round 2, a cabinet's overhanging
            // top refused by slivers 1e-7 ft thick along its body joined to the overhang)
            static double Thick(List<P2> q) => 2 * PlanGeometry.Area(q) / Math.Max(1e-12, q.Select((v, i) => Math.Sqrt(Math.Pow(q[(i + 1) % q.Count].X - v.X, 2) + Math.Pow(q[(i + 1) % q.Count].Y - v.Y, 2))).Sum());
            // a ring lies in the two readings' bands alone: what of it is within the top read on its material's side (its
            // arcs' tangent points: the top's own outline stands up to 1/16 in out of them, never more of it) the
            // footprint read by its outline (the polygon round its arcs, larger than its material's side) covers. Open
            // floor within the top and beyond the footprint's outline is floor, never a ring (its round 5: the mouth of a
            // narrow bite under a deck's arc, whose pieces hug that arc too, was set aside, the bite read 0.008 in short
            // and walked round). Covered when what is left is under 1e-9 sq ft (the cut's own noise); a face whose
            // outline can't be cut covers none of it, and a top not read exactly is all within itself
            var ownMaterial = Read(f) ? Local(MaterialLoops(f)) : null;
            bool Banded(List<P2> piece)
            {
                var rest = ownMaterial is null ? new List<List<P2>> { piece } : PlanGeometry.Over(piece, ownMaterial);
                if (rest is null)
                    return false;
                foreach (var (_, _, outline) in footprint)
                {
                    var next = new List<List<P2>>();
                    foreach (var r in rest)
                    {
                        if (PlanGeometry.Over(r, outline) is not { } under)
                            return false;
                        var uncovered = new List<List<P2>> { r };
                        foreach (var c in under)
                            uncovered = PlanGeometry.Subtract(uncovered, c) ?? uncovered;
                        next.AddRange(uncovered);
                    }
                    rest = next;
                }
                return rest.Sum(PlanGeometry.Area) <= 1e-9;
            }
            // but never the ring a round top leaves round itself, every edge of it hugging the top's own arcs (round 4: a
            // round column's ring joined to its bracket shelf, 22 in wide, read it 24.4 in and refused it)
            var ownArcs = Local(ArcLines(f));
            arcs |= ownArcs.Count > 0;
            bool OwnRing(List<P2> piece)
            {
                if (ownArcs.Count == 0 || !Banded(piece))
                    return false;
                for (var i = 0; i < piece.Count; i++)
                {
                    var (a, b) = (piece[i], piece[(i + 1) % piece.Count]);
                    var steps = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Y - a.Y, 2)) * 12));
                    for (var k = 0; k < steps; k++)
                    {
                        var v = new P2(a.X + (b.X - a.X) * k / steps, a.Y + (b.Y - a.Y) * k / steps);
                        if (!ownArcs.Any(arc => Along(arc, v) is not null))
                            return false;
                    }
                }
                return true;
            }
            // joined through any chain of pieces kept, never one step alone (its round 6: at a deck's arc front a tip
            // joined to the bite was kept, the bite's true top beyond it touching only that tip was dropped, the bite read
            // 23.992 in and walked round)
            static bool Touch(List<P2> a, List<P2> b) => a.Any(v => b.Any(u => Math.Abs(u.X - v.X) <= 1e-7 && Math.Abs(u.Y - v.Y) <= 1e-7));
            var joined = new List<List<P2>>(whole);
            var candidates = left.Where(p => !whole.Contains(p) && p.Count >= 3 && Thick(p) >= 1e-6 && !OwnRing(p)).ToList();
            for (var grown = true; grown;)
            {
                var reached = candidates.Where(p => joined.Any(w => Touch(p, w))).ToList();
                grown = reached.Count > 0;
                joined.AddRange(reached);
                candidates.RemoveAll(reached.Contains);
            }
            var kept = joined.SelectMany(p => p).ToList();
            if (kept.Count == 0)
                continue;
            decks.AddRange(kept);
            deckTop = Math.Min(deckTop, pts.Max(p => p.Z));
        }
        var reach = arcs ? Stand - CurveSlack : Stand;
        if (decks.Count > 0 && decks.Max(p => p.X) - decks.Min(p => p.X) >= reach - 1e-9 && decks.Max(p => p.Y) - decks.Min(p => p.Y) >= reach - 1e-9)
            return $"{InteriorReader.Named(e)} has a top {ClearStamp.Inches(deckTop - floor)} above its floor over floor it doesn't stand " +
                   "on (a loft or a mezzanine people may stand on?), so where it stands isn't read";
        // a curved top any part of which is at the platform height or lower (a curved ramp crossing 4 ft too: merge train
        // 8, round 2; a curved face standing upright, a column's or a shelf's side, is no top): its hull refuses the same
        // way where it is 24 in across
        foreach (var (f, pts) in faces.Where(x => LowCurved(x.Face, x.Points, floor)))
        {
            if (Hulled(f) is { } h
                && h.Max(p => p.X) - h.Min(p => p.X) >= Stand - 1e-9 && h.Max(p => p.Y) - h.Min(p => p.Y) >= Stand - 1e-9)
                return $"{InteriorReader.Named(e)} has a curved top, part of it {PlatformTop * 12:0} in or less over its floor, 24 in or more across, " +
                       "so whether a person may stand on it isn't read";
        }
        return null;
    }

    /// <summary>The elevation (internal) of the story over the room, for RT-28's high tops: the lowest level above its
    /// own whose rooms, in its phase and in the main model or its design option, stand over all of it (points just inside
    /// each side, as <see cref="Enclosing"/> finds the floor above) and where a floor or roof at that level covers the
    /// whole room (<see cref="Capped"/>: a room drawn over an open-to-below void is no floor). Never merely the next Level
    /// (round 1 of RT-28's review: a helper level, a loft's own level at its deck or a top of plate, dropped the reading),
    /// nor a level whose rooms stand over part of it only (a loft room open to it); null where none is found or proven
    /// (the top story, rooms, levels or the floor above not read): every top is then looked at, the cautious side.</summary>
    internal static double? StoryOver(RevitModel model, RoomRecord rec)
    {
        if (model.Interior is not { Levels: { } levels, Rooms: { } rooms } || rec.LevelElevation is not { } level
            || rec.Boundary is not { Count: > 0 } loops || loops[0].Count == 0)
            return null;
        var points = InsidePoints(loops);
        if (points.Count == 0)
            return null;
        foreach (var l in levels.Where(l => l.Elevation > level + 1e-6).OrderBy(l => l.Elevation))
        {
            var over = rooms.Where(r => r.LevelId == l.UniqueId && r.UniqueId != rec.UniqueId && r.Phase == rec.Phase
                                        && (r.Option is null || r.Option == rec.Option) && r.Boundary is { Count: > 0 }).ToList();
            var covered = points.Count(p => over.Any(r => Inside(r.Boundary!, p)));
            // a room above is no floor above (Revit's rooms don't see a floor's openings: a room drawn over a double-height
            // void covers it all the same; round 2 of RT-28's review): the level counts only where a floor or roof at it
            // covers the whole room, as Enclosing proves it (Capped); else none, the cautious side
            if (covered == points.Count)
                return Capped(rec, loops, points, l.Elevation) ? l.Elevation : null;
            if (covered > 0)
                return null;
        }
        return null;
    }

    /// <summary>RT-28: words where a thing of an open-ended category walked round has a flat top facing up higher than
    /// <see cref="PlatformTop"/> over its floor and more than <see cref="Stand"/> below <paramref name="ceiling"/> (the next
    /// story over the room, <see cref="StoryOver"/>, shared; room above it for a person, as <see cref="StandingProblem"/>'s 24 in clear), with what of it no
    /// more of the thing covers 24 in or more across both ways together within the room (<see cref="Stand"/>, judged by
    /// the plan box of the pieces left: the cautious side). <see cref="StandingProblem"/> refuses such a top only over
    /// floor the thing doesn't stand on (a deck on posts); a solid box of any height (a loft drawn as one generic model,
    /// reached by a stair) is walked round, so its top, where the story's most remote point may lie, is never measured
    /// (BCNYS 1017.3, 1006.2.1). Not refused (a tall cabinet's top is no floor either), but never a plain pass: the room
    /// is sent with <c>high_top_reading</c>, and every figure on its story says it, to confirm. A top not read exactly is
    /// taken by its hull (larger: the cautious side); a top whose outline can't be cut is said too. Null: none.</summary>
    internal static string? HighTop(RevitModel model, NearbyElement e, double floor, double ceiling, List<P2> room, P2 origin)
    {
        if (e.Faces is null)
            return null;                                     // (StandingProblem refused it already: its geometry not read)
        var faces = e.Faces.Select(f => (Face: f, Points: InteriorReader.Shared(model, f.Points))).Where(x => x.Points.Count > 0).ToList();
        List<List<P2>> Outline(SurfaceRecord f) =>
            f.Planar && Exact(f) ? PlanLoops(model, f).Select(l => PlanGeometry.Local(l, origin)).ToList()
            : Hull(HullPoints(model, f).Select(p => new P2(p.X - origin.X, p.Y - origin.Y))) is { } h ? [h] : [];
        foreach (var (f, pts) in faces)
        {
            var top = pts.Max(p => p.Z);
            if (!f.Planar || InteriorReader.Turned(model, f.Normal).Z <= 1e-9 || pts.Min(p => p.Z) <= floor + PlatformTop
                || top >= ceiling - Stand)
                continue;                                    // a side, an underside, low (StandingProblem's), or no room above
            var said = $"{InteriorReader.Named(e)} has a flat top {ClearStamp.Inches(top - floor)} above its floor, 24 in or more across, walked round";
            var outline = Outline(f);
            if (outline.Count == 0)
                continue;
            if (PlanGeometry.Over(room, outline) is not { } left)
                return said;                                 // its outline can't be cut: the cautious side
            foreach (var (g, over) in faces)
            {
                if (g == f || over.Min(p => p.Z) <= top + InteriorReader.Sixteenth || g.Planar && Math.Abs(InteriorReader.Turned(model, g.Normal).Z) <= 1e-9)
                    continue;                                // only more of the thing above it covers it (never its sides)
                foreach (var cover in Outline(g))
                {
                    var next = new List<List<P2>>();
                    foreach (var piece in left)
                        next.AddRange(PlanGeometry.Subtract([piece], cover) ?? [piece]);
                    left = next;
                }
            }
            var open = left.Where(p => p.Count >= 3 && PlanGeometry.Area(p) > 1e-4).SelectMany(p => p).ToList();
            if (open.Count > 0 && open.Max(p => p.X) - open.Min(p => p.X) >= Stand - 1e-9 && open.Max(p => p.Y) - open.Min(p => p.Y) >= Stand - 1e-9)
                return said;
        }
        return null;
    }

    /// <summary>The convex hull (anticlockwise), or null when the points have no area.</summary>
    internal static List<P2>? Hull(IEnumerable<P2> points)
    {
        var p = points.Distinct().OrderBy(q => q.X).ThenBy(q => q.Y).ToList();
        if (p.Count < 3)
            return null;
        var h = new List<P2>();
        foreach (var pass in new[] { p, Enumerable.Reverse(p).ToList() })
        {
            var start = h.Count;
            foreach (var q in pass)
            {
                while (h.Count >= start + 2 && P2.Cross(h[^1] - h[^2], q - h[^2]) <= 0)
                    h.RemoveAt(h.Count - 1);
                h.Add(q);
            }
            h.RemoveAt(h.Count - 1);
        }
        return PlanGeometry.Clean(h);
    }

    // ---- doors ------------------------------------------------------------------------------------------------

    private static void Doors(RevitModel model, InteriorRecords records, JsonArray doors, List<JsonObject> rooms,
                              Dictionary<string, InteriorReader.RoomPlan> plans, List<InteriorNote> notes, HashSet<string> joined, JsonObject evidence,
                              Func<string, string?> level)
    {
        var sent = rooms.Select(r => r["id"]!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
        var offPlan = InteriorReader.OffPlanLevels(model);
        var marks = MarkReading.Doors(model).ToDictionary(d => d.Id, StringComparer.Ordinal);
        var openings = records.Openings.ToDictionary(o => o.UniqueId, StringComparer.Ordinal);
        var unknown = InteriorReader.UnknownSpaceList(model);
        var sides = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var door in doors.Select(d => d!.AsObject()))
        {
            var id = door["id"]!.GetValue<string>();
            void Out(string field, string why) => notes.Add(new(id, "doors." + field, why));
            if (level(id) is { } l)
                door["level"] = l;
            if (!openings.TryGetValue(id, out var rec))
            {
                Out("plan", "the Revit layer gave nothing for this door");
                continue;
            }
            // the door's bottom (its level's elevation and its Sill Height, in shared coordinates): which story a door
            // to the outside leaves from, a split entry's door between two floors told from a door at its floor
            // (story_place.building); left out where either isn't read (the door's height not known)
            if (rec.LevelElevation is { } at && rec.SillHeight is { } sill)
                door["sill_elevation"] = model.InternalToShared.Apply(new Xyz(0, 0, at + sill)).Z;
            // a test stamp's width is made up (InteriorReader.TestStamped; GOD-74): never where a route passes, as with none
            var testStamped = door["stated_clear"] is JsonObject sc && sc["test_stamp"] is not null;
            var width = testStamped ? null : (door["stated_clear"] as JsonObject)?["width"]?.GetValue<double>();
            var place = Place(model, rec, out var whyNot, width);
            evidence[id] = place is { } q
                ? new JsonObject
                {
                    ["centre"] = new JsonArray(q.Centre.X, q.Centre.Y), ["along"] = new JsonArray(q.Along.X, q.Along.Y),
                    ["wall_thickness"] = q.Thickness, ["clear_width"] = width,
                }
                : new JsonObject { ["not_read"] = whyNot };
            if (place is { } p && width is { } w)
                door["plan"] = new JsonObject
                {
                    ["centre"] = new JsonArray(p.Centre.X, p.Centre.Y), ["along"] = new JsonArray(p.Along.X, p.Along.Y),
                    ["clear_width"] = w, ["wall_thickness"] = p.Thickness,
                };
            else
                Out("plan", (place is null ? whyNot! : testStamped
                                ? "its maker's clear width rests on a test stamp (the trial's Record houses, a made-up size), so where a route passes it isn't read"
                                : "its maker's clear width isn't confirmed (no stated_clear is sent), so where a route passes it isn't read")
                            + ": its story's escape routes aren't measured");
            if (Sides(rec, place, sent, plans, unknown, out whyNot, offPlan) is { } joins)
            {
                door["sides"] = new JsonArray(joins.Select(s => (JsonNode)s).ToArray());
                sides[id] = joins;
                var operation = door["operation"] is JsonValue op && op.TryGetValue<string>(out var o) ? o : null;
                if (place is null)
                    Out("swings_into", "its place in its wall isn't read, so which side it swings into isn't read");
                else if (SwingsInto(model, rec, place, joins, plans, Math.Max(rec.TypeWidth ?? 0, width ?? 0), operation, out var swingWhy) is { } into)
                    door["swings_into"] = into;
                else
                    Out("swings_into", swingWhy!);
            }
            else
                Out("sides", whyNot! + ": its story's escape routes aren't measured");
        }
        // which exit each marked door is: decided once every door's sides are known
        foreach (var door in doors.Select(d => d!.AsObject()))
        {
            var id = door["id"]!.GetValue<string>();
            if (!marks.TryGetValue(id, out var d) || d.ExitWord is null)
                continue;                                    // not an exit (never guessed)
            if (d.ExitKind is not { } kind)
            {
                notes.Add(new(id, "doors.exit_kind", $"{Marks.Exit.Name} is \"{d.ExitWord}\", not one of Gordium's ({ExitKinds.Listed}): read as not an exit"));
                continue;
            }
            door["exit_kind"] = kind;
            if (ExitId(id, kind, sides, marks, openings, joined, out var why) is { } exit)
                door["exit_id"] = exit;
            else
                notes.Add(new(id, "doors.exit_id", why! + ": the door isn't read, so its story's escape routes aren't measured"));
        }
    }

    // ---- which side a door swings into ------------------------------------------------------------------------

    /// <summary>How far a swing arc's centre (its hinge) may stand off the wall's middle beyond half the wall's
    /// thickness, and off a jamb along the wall; how far its middle must stand clear of the wall's face.</summary>
    internal const double HingeOff = 2.0 / 12, JambOff = 6.0 / 12, ClearOfFace = 1.0 / 12;

    /// <summary>The shortest arc read as a leaf's swing: 9 in, whatever the door's width, under the narrowest leaf a
    /// pair is made with (12 in, or 300 mm, which is 11.8 in, drawn to its panel a little less), so a pair's narrow
    /// leaf is always counted and a pair hung opposite ways is seen to swing both ways; a lever's arc is shorter (about
    /// 5 in). An arc counted that isn't a leaf's (a closer's arm, drawn rarely, on the push side) can only add a side
    /// beside the leaf's own, which leaves the swing unstated.</summary>
    internal const double LeastLeaf = 9.0 / 12;

    /// <summary>The side of its wall a door's plan symbol draws its swing on, as the sign along the wall's normal
    /// (<see cref="DoorPlace.Normal"/>): see <see cref="SwingsInto"/>; null with why where the drawing doesn't settle
    /// it. Also what the Revit trial's swing check (SwingCheck) holds against the side the model was built to.</summary>
    internal static int? SwingSide(RevitModel model, OpeningRecord rec, DoorPlace p, double width, out string? why) =>
        SwingRead(model, rec, p, width, out why, out _);

    /// <summary><see cref="SwingSide"/>, and the jambs its counted arcs are hinged at (each the sign along the wall,
    /// <see cref="DoorPlace.Along"/>, of its centre from the door's).</summary>
    internal static int? SwingRead(RevitModel model, OpeningRecord rec, DoorPlace p, double width, out string? why, out HashSet<int> jambs)
    {
        why = null;
        jambs = [];
        if (rec.Swing is not { } drawn)
        {
            why = "its plan symbol wasn't read, so which side it swings into isn't read";
            return null;
        }
        if (drawn.NotRead is { } notRead)
        {
            why = notRead + ", so which side it swings into isn't read";
            return null;
        }
        if (width <= 0)
        {
            why = "its width isn't read, so its swing can't be told from other arcs it draws";
            return null;
        }
        var t = model.InternalToShared;
        var half = p.Thickness / 2;
        var found = new HashSet<int>();
        foreach (var arc in drawn.Arcs)
        {
            var c3 = t.Apply(arc.Centre);
            var m3 = t.Apply(arc.Mid);
            var c = new P2(c3.X, c3.Y) - p.Centre;
            var m = new P2(m3.X, m3.Y) - p.Centre;
            double uC = P2Dot(c, p.Along), nC = P2Dot(c, p.Normal), nM = P2Dot(m, p.Normal);
            var hinge = Math.Abs(nC) <= half + HingeOff && Math.Abs(Math.Abs(uC) - width / 2) <= JambOff;
            var leaf = arc.Radius >= LeastLeaf && arc.Radius <= width + JambOff;
            if (!hinge || !leaf)
                continue;
            if (Math.Abs(nM) <= half + ClearOfFace)
            {
                why = "its plan symbol draws a swing that ends within its wall, so which side it swings into isn't read";
                return null;
            }
            found.Add(Math.Sign(nM));
            jambs.Add(Math.Sign(uC));
        }
        if (found.Count == 0)
        {
            why = drawn.Arcs.Count == 0
                ? "its plan symbol draws no swing at Fine detail (none drawn, or drawn some other way), so which side it swings into isn't read (never read as a door that doesn't swing)"
                : I($"none of the {drawn.Arcs.Count} arcs its plan symbol draws is a leaf's swing from a jamb, so which side it swings into isn't read (never read as a door that doesn't swing)");
            return null;
        }
        if (found.Count > 1)
        {
            why = "its plan symbol draws swings on both sides of its wall (a double-acting door, or a pair hung opposite ways), so which side it swings into isn't read";
            return null;
        }
        return found.Single();
    }

    /// <summary>One door of the Revit trial's swing check: the side its plan symbol's swing is read on (+1 or -1 along
    /// its wall's normal, or null with why) beside the side the model was built to swing it (the build data's
    /// <c>swing_dir</c>, internal, along the same normal).</summary>
    public sealed record SwingCheckRow(string Id, int? Read, int? Built, string? Why);

    /// <summary>The Revit trial's swing check (SwingCheck.cs): each door given a built swing direction (internal plan
    /// vector, by <c>UniqueId</c>), its read side beside its built one. Plain reading code: the same
    /// <see cref="SwingSide"/> the check uses, with the door's type width only (the check's own reading also takes a
    /// stamped clear width): the side alone. SwingCheck's room rows are the whole reading's own (InteriorReader.Read),
    /// held against Revit's room on the built side.</summary>
    public static List<SwingCheckRow> CheckSwings(RevitModel model, IReadOnlyDictionary<string, Xyz> built)
    {
        var rows = new List<SwingCheckRow>();
        foreach (var rec in model.Interior?.Openings ?? [])
        {
            if (!built.TryGetValue(rec.UniqueId, out var dir))
                continue;
            if (Place(model, rec, out var why) is not { } place)
            {
                rows.Add(new(rec.UniqueId, null, null, why));
                continue;
            }
            var d = InteriorReader.Turned(model, dir);
            var b = Math.Sign(P2Dot(new P2(d.X, d.Y), place.Normal));
            rows.Add(new(rec.UniqueId, SwingSide(model, rec, place, rec.TypeWidth ?? 0, out why), b == 0 ? null : b, why));
        }
        return rows;
    }

    /// <summary>One door as the model build reads it back (ModelBuild: flipped until what Revit draws is what the data
    /// says, never by a family's facing or hand convention): the side its plan symbol swings to and the jamb its single
    /// leaf is hinged at (each a sign along the wall's normal and along the wall, from what is drawn; null when not
    /// read: the hinge of a pair, or of a swing not read), and the same for the data (null where it gives none).</summary>
    public sealed record BuildSwing(string Id, int? Side, int? Hinge, int? DataSide, int? DataHinge, string? Why)
    {
        /// <summary>The flips that bring what is read to the data: facing when both sides are known and differ; hand
        /// when both hinges are known and differ. Nothing is flipped on what isn't read.</summary>
        public bool FlipFacing => Side is { } s && DataSide is { } d && s != d;

        public bool FlipHand => Hinge is { } h && DataHinge is { } d && d != 0 && h != d;

        /// <summary>Read as the data says: the side read and equal to the data's, and the hinge too where the data
        /// gives one (a data hinge at the door's centre, 0, is never matched: build review round 1).</summary>
        public bool AsTheData => Side is { } s && s == DataSide && (DataHinge is null || DataHinge != 0 && Hinge == DataHinge);
    }

    /// <summary>Each door the build gives a swing (by <c>UniqueId</c>: its <c>swing_dir</c>, its centre and, for a single
    /// door, its hinge point, all internal), read back from its plan symbol (<see cref="SwingSide"/>, the door's type
    /// width). The data's side is the sign of its swing across the wall, none within 1e-6 of along it; its hinge, the
    /// sign along the wall of the hinge from the data's own centre, 0 within 1/16 in (so a turned model's rounding never
    /// makes a side or a jamb the data didn't give: build review round 3). A door whose place in its wall isn't read has
    /// nothing read.</summary>
    public static List<BuildSwing> ReadBuildSwings(RevitModel model, IReadOnlyDictionary<string, (Xyz Dir, Xyz? Hinge, Xyz Centre)> data)
    {
        var rows = new List<BuildSwing>();
        var t = model.InternalToShared;
        foreach (var rec in model.Interior?.Openings ?? [])
        {
            if (!data.TryGetValue(rec.UniqueId, out var d))
                continue;
            if (Place(model, rec, out var why) is not { } place)
            {
                rows.Add(new(rec.UniqueId, null, null, null, null, why));
                continue;
            }
            var dir = InteriorReader.Turned(model, d.Dir);
            var size = Math.Sqrt(dir.X * dir.X + dir.Y * dir.Y);
            var across = size > 0 ? P2Dot(new P2(dir.X / size, dir.Y / size), place.Normal) : 0;
            var dataSide = Math.Abs(across) <= 1e-6 ? 0 : Math.Sign(across);
            int? dataHinge = null;
            if (d.Hinge is { } h)
            {
                var h3 = t.Apply(h);
                var c3 = t.Apply(d.Centre);
                var off = P2Dot(new P2(h3.X - c3.X, h3.Y - c3.Y), place.Along);
                dataHinge = Math.Abs(off) <= S ? 0 : Math.Sign(off);
            }
            var side = SwingRead(model, rec, place, rec.TypeWidth ?? 0, out why, out var jambs);
            int? hinge = side is not null && jambs.Count == 1 ? jambs.Single() : null;
            // the data's own side or hinge that says neither way (a swing along the wall, a hinge at the door's centre):
            // kept so the door is never matched on it, and said (build review round 1)
            var dataWhy = dataSide == 0 ? "the data's swing runs along its wall, so which side it should swing to isn't told"
                : dataHinge == 0 ? "the data's hinge is at the door's centre along its wall, so which jamb it should hang at isn't told"
                : null;
            if (dataWhy is not null)
                why = why is null ? dataWhy : $"{why}; {dataWhy}";      // both said (build review round 2)
            rows.Add(new(rec.UniqueId, side, hinge, dataSide == 0 ? null : dataSide, dataHinge, why));
        }
        return rows;
    }

    /// <summary>The side a door swings into (BCNYS 1010.1.2.1), read only from the swing its own plan symbol draws
    /// (<see cref="OpeningRecord.Swing"/>), never from its facing or hand (which side a family swings to from them is
    /// the family's own convention): one of <paramref name="joins"/> (a room's id, or <see cref="Outside"/>), or null
    /// with why. A swing arc is one hinged at a jamb (its centre within <see cref="HingeOff"/> of the wall's middle
    /// band and within <see cref="JambOff"/> of half the door's width from its centre along the wall), as long as a
    /// leaf (<see cref="LeastLeaf"/> to the door's width and <see cref="JambOff"/>), and its middle beyond a face of
    /// the wall. Not read: no arc drawn, or none that is a swing (never read as a door that doesn't swing), arcs on
    /// both sides (a double-acting door, or a pair hung opposite ways), an arc whose middle is within the wall, a
    /// stated operation that doesn't swing, or a side whose room isn't found where the arcs are.</summary>
    internal static string? SwingsInto(RevitModel model, OpeningRecord rec, DoorPlace p, string[] joins,
                                       Dictionary<string, InteriorReader.RoomPlan> plans, double width, string? operation, out string? why)
    {
        why = null;
        if (operation is "sliding" or "folding" or "pocket")
        {
            why = $"its operation is {operation}: it has no swing to read";
            return null;
        }
        if (SwingSide(model, rec, p, width, out why) is not { } side)
            return null;
        var reach = p.Thickness / 2 + ClearOfFace;
        P2 Probe(int s) => new(p.Centre.X + s * reach * p.Normal.X, p.Centre.Y + s * reach * p.Normal.Y);
        bool In(string room, P2 q) => plans.TryGetValue(room, out var r) && StrictlyInside(q, r.Outer) && !r.Holes.Any(h => StrictlyInside(q, h));
        string? Room(int s)
        {
            var hits = joins.Where(j => j != Outside && In(j, Probe(s))).ToList();
            if (hits.Count == 1)
                return hits[0];
            // outside: no room of the door's on that side, and its one room on the other
            return hits.Count == 0 && joins.Contains(Outside) && joins.Any(j => j != Outside && In(j, Probe(-s))) ? Outside : null;
        }
        if (Room(side) is { } into && Room(-side) is { } other && other != into)
            return into;
        why = "the rooms on its two sides aren't found one on each side of its wall where it swings, so which side it swings into isn't read";
        return null;
    }

    /// <summary>A door's place in its wall, in shared plan coordinates: its clear opening's centre in the middle of the
    /// wall (half way between the wall's two side faces, at the middle along the wall of the opening it cuts, or, only
    /// when no cut is found, of what is drawn of it strictly between the faces), a unit direction along the wall, the maker's clear width (the stamp-confirmed <c>stated_clear</c>, never
    /// a size Gordium works out), and the wall's thickness between its faces.</summary>
    /// <summary>Where an opening stands in its wall: its middle on the wall's centre plane, along the wall, the wall's
    /// thickness and normal, and (<see cref="Lo"/>, <see cref="Hi"/>) the ends along <see cref="Along"/> of the opening it
    /// cuts in the wall (else of what is drawn of it between the wall's faces).</summary>
    internal sealed record DoorPlace(P2 Centre, P2 Along, double Thickness, P2 Normal, double Lo = double.NaN, double Hi = double.NaN);

    internal static DoorPlace? Place(RevitModel model, OpeningRecord rec, out string? why, double? clearWidth = null,
                                     string what = "door", bool whereOnly = false)
    {
        // whereOnly: only where it stands in its wall (InteriorReader.Beside, GOD-202), never where its clear opening is:
        // its type's width and its placement point aren't asked
        // a door's opening wider than it, or off its middle, may hold a sidelight or a pocket; a window's is only wider
        var hint = what == "door" ? " (a sidelight or a pocket?)" : "";
        why = null;
        if (!rec.HostIsWall || rec.WallSides is not { Count: >= 2 } faces)
        {
            why = "its wall's two side faces couldn't be read as flat (its host isn't a straight wall, or Revit gave no flat side faces)";
            return null;
        }
        if (rec.Along is not { } alongRaw || rec.Placed is not { Count: > 0 } placed)
        {
            why = "its direction along the wall or its drawn geometry couldn't be read";
            return null;
        }
        var t = model.InternalToShared;
        var planes = faces.Select(f => (N: InteriorReader.Turned(model, f.Normal), P: t.Apply(f.Point))).ToList();
        if (planes.Any(p => Math.Abs(p.N.Z) > 1e-6 || Math.Sqrt(p.N.X * p.N.X + p.N.Y * p.N.Y) < 1e-9))
        {
            why = "a side face of its wall isn't vertical";
            return null;
        }
        var n0 = Unit(new P2(planes[0].N.X, planes[0].N.Y));
        var offsets = new List<(int Sign, double C)>();
        foreach (var (n, p) in planes)
        {
            var dot = P2Dot(Unit(new P2(n.X, n.Y)), n0);
            if (Math.Abs(Math.Abs(dot) - 1) > 1e-6)
            {
                why = "its wall's side faces aren't parallel";
                return null;
            }
            offsets.Add((Math.Sign(dot), P2Dot(new P2(p.X, p.Y), n0)));
        }
        var plus = offsets.Where(o => o.Sign > 0).Select(o => o.C).ToList();
        var minus = offsets.Where(o => o.Sign < 0).Select(o => o.C).ToList();
        if (plus.Count == 0 || minus.Count == 0)
        {
            why = "only one side of its wall was read";
            return null;
        }
        if (plus.Max() - plus.Min() > S || minus.Max() - minus.Min() > S)
        {
            why = "a side of its wall isn't one flat face (its faces there are more than 1/16 in apart)";
            return null;
        }
        double a = plus.Average(), b = minus.Average(), thickness = Math.Abs(a - b);
        if (thickness <= S)
        {
            why = "its wall's faces couldn't be told apart";
            return null;
        }
        var along3 = InteriorReader.Turned(model, alongRaw);
        var alongPlan = new P2(along3.X, along3.Y);
        var size = Math.Sqrt(P2Dot(alongPlan, alongPlan));
        if (size < 1e-9 || Math.Abs(P2Dot(alongPlan, n0)) > 1e-6 * size)
        {
            why = "its direction along the wall isn't along its wall's faces";
            return null;
        }
        var along = new P2(-n0.Y, n0.X);
        if (P2Dot(alongPlan, along) < 0)
            along = new P2(-along.X, -along.Y);
        // where the door is along its wall: the opening it cuts in the wall (its rough opening: never the casing on the
        // wall's faces, round 3), else what is drawn of it strictly between the wall's faces (a point on a face may be
        // a casing's back); neither, and it isn't told
        var cutAlong = rec.WallOpening is { Count: > 0 } cut
            ? cut.Select(t.Apply).Select(p => P2Dot(new P2(p.X, p.Y), along)).ToList() : null;
        var inWall = cutAlong ?? placed.Select(t.Apply).Select(p => new P2(p.X, p.Y))
            .Where(p => P2Dot(p, n0) > Math.Min(a, b) + S && P2Dot(p, n0) < Math.Max(a, b) - S).Select(p => P2Dot(p, along)).ToList();
        if (inWall.Count == 0)
        {
            why = "it cuts no opening found in its wall and none of its drawn geometry is between the wall's faces, so where it is along the wall isn't read";
            return null;
        }
        var u = (inWall.Min() + inWall.Max()) / 2;
        var c = (a + b) / 2;
        if (whereOnly)
            return new(new P2(u * along.X + c * n0.X, u * along.Y + c * n0.Y), along, thickness, n0, inWall.Min(), inWall.Max());
        // an opening wider than the door itself (its type's width, or its clear width) and a frame (FrameAllowance) holds
        // a sidelight or a pocket even when the unit is centred: where its clear opening is isn't told (round 2)
        var door = Math.Max(rec.TypeWidth ?? 0, clearWidth ?? 0);
        if (door <= 0)
        {
            // nothing to hold the opening against (review round 2: never "more than the window (0 in)")
            why = $"its type's width isn't read, so whether the opening it takes in its wall holds more than the {what} isn't known";
            return null;
        }
        if (inWall.Max() - inWall.Min() > door + FrameAllowance)
        {
            why = I($"the opening it takes in its wall is {(inWall.Max() - inWall.Min()) * 12:0.##} in wide, more than the {what} ({door * 12:0.##} in) and a frame ({FrameAllowance * 12:0} in)") + (what == "door" ? ": a sidelight or a pocket?" : "") + ", so where its clear opening is isn't told";
            return null;
        }
        // the middle of that opening must agree with where the door is placed (round 1)
        if (rec.Location is not { } placedAt)
        {
            why = "its placement point couldn't be read, so its opening's middle can't be checked against it";
            return null;
        }
        var atPoint = t.Apply(placedAt);
        var uPoint = P2Dot(new P2(atPoint.X, atPoint.Y), along);
        if (Math.Abs(u - uPoint) > CentreAgree)
        {
            why = I($"the opening it takes in its wall is centred {Math.Abs(u - uPoint) * 12:0.##} in from where it is placed") +
                  hint + ", so where its clear opening is isn't told";
            return null;
        }
        var centre = new P2(u * along.X + c * n0.X, u * along.Y + c * n0.Y);
        return new(centre, along, thickness, n0, inWall.Min(), inWall.Max());
    }

    private static double P2Dot(P2 a, P2 b) => a.X * b.X + a.Y * b.Y;

    private static P2 Unit(P2 v)
    {
        var l = Math.Sqrt(P2Dot(v, v));
        return new(v.X / l, v.Y / l);
    }

    /// <summary>What a door joins: its two rooms (<c>FromRoom</c>, <c>ToRoom</c>, both among the rooms read), or its one
    /// room and outside when Revit gives no room on its other side and no room read is drawn there (1 in beyond the
    /// wall's face). Null, with why, otherwise.</summary>
    internal static string[]? Sides(OpeningRecord rec, DoorPlace? place, HashSet<string> sent,
                                    Dictionary<string, InteriorReader.RoomPlan> plans,
                                    List<(EnclosedArea Area, string Id, List<P2>? Outline)> unknown, out string? why,
                                    IReadOnlyCollection<string?>? offPlan = null)
    {
        why = null;
        var (from, to) = (rec.FromRoom, rec.ToRoom);
        if (from is null && to is null)
        {
            why = "Revit gives no room on either side of it";
            return null;
        }
        if (from == to)
        {
            why = "Revit gives the same room on both sides of it";
            return null;
        }
        if (new[] { from, to }.OfType<string>().FirstOrDefault(r => !sent.Contains(r)) is { } other)
        {
            // no room read at all (none drawn, or one not on the plan stopping every room: InteriorReader.RoomsNotRead):
            // never said to be another phase's (the live eval, 422 Auburn: the rooms simply weren't read)
            why = sent.Count == 0
                ? $"Revit gives a room on one side ({other}), but no room is read from the model"
                : $"Revit gives a room on one side ({other}) that isn't one of the rooms read (another phase or design option)";
            return null;
        }
        if (from is not null && to is not null)
            return [from, to];
        var room = (from ?? to)!;
        if (place is not { } p)
        {
            why = "Revit gives no room on one side, and without its place in the wall that side can't be checked to be outside";
            return null;
        }
        if (!plans.TryGetValue(room, out var mine))
        {
            why = "Revit gives no room on one side, and its room's floor isn't read, so that side can't be checked to be outside";
            return null;
        }
        var reach = p.Thickness / 2 + 1.0 / 12;
        P2 Probe(int s) => new(p.Centre.X + s * reach * p.Normal.X, p.Centre.Y + s * reach * p.Normal.Y);
        bool In(InteriorReader.RoomPlan r, P2 q) => StrictlyInside(q, r.Outer) && !r.Holes.Any(h => StrictlyInside(q, h));
        var sides = new[] { 1, -1 }.Where(s => In(mine, Probe(s))).ToList();
        if (sides.Count != 1)
        {
            why = "Revit gives no room on one side, and its own room isn't found on just one side of it";
            return null;
        }
        var beyond = Probe(-sides[0]);
        if (plans.Values.FirstOrDefault(r => r.Record.LevelId == mine.Record.LevelId && In(r, beyond)) is { } there)
        {
            why = $"Revit gives no room on one side, but room {there.Record.UniqueId} is drawn there";
            return null;
        }
        // an enclosed area with no Room beyond it is that unknown space, never outside (the Children's Odyssey's
        // classroom toilets and closets, 2026-11-21); one on its level whose outline couldn't be read could be it
        var level = mine.Record.LevelId;
        if ((offPlan ?? []).Any(l => l is null || l == level))
        {
            why = "Revit gives no room on one side, and a Room on its level isn't read there (not enclosed or redundant), " +
                  "so that side may be it: never read as outside";
            return null;
        }
        foreach (var (area, id, outline) in unknown.Where(u => u.Area.LevelId == level || u.Area.LevelId is null))
        {
            if (outline is null && area.Area < SmallestBeyond)
                continue;                                    // a sliver: too small to be what a door opens onto
            if (outline is null)
            {
                why = "Revit gives no room on one side, and an enclosed area with no Room on its level couldn't be outlined, " +
                      "so that side may be it: never read as outside";
                return null;
            }
            if (StrictlyInside(beyond, outline))
                return [room, id];
        }
        return [room, Outside];
    }

    /// <summary>Which exit a door marked as one enters (<c>exit_id</c>): an exterior door's own id (it must open to
    /// outside); for a door into an exit stair enclosure or exit passageway, the Room it enters, the one of the two it
    /// joins whose every door either opens to outside or is marked the same kind of exit (and that is open to no other
    /// room along a separation line), so that every door into one
    /// stair is one exit. A horizontal exit (its compartment beyond isn't a Room of its own), or a door where both or
    /// neither of its rooms qualify, isn't read.</summary>
    internal static string? ExitId(string id, string kind, Dictionary<string, string[]> sides, Dictionary<string, DoorMarks> marks,
                                   Dictionary<string, OpeningRecord> openings, HashSet<string> joined, out string? why)
    {
        why = null;
        if (!sides.TryGetValue(id, out var joins))
        {
            why = "which exit it is isn't read, since what it joins isn't";
            return null;
        }
        if (kind is ExitKinds.Discharge or ExitKinds.OutsideStair)
        {
            if (joins.Contains(Outside))
                return id;
            why = $"it is marked {ExitKinds.Table.WordFor(kind)}, but it opens to no outside (it joins two rooms)";
            return null;
        }
        if (joins.Contains(Outside))
        {
            why = $"it is marked {ExitKinds.Table.WordFor(kind)}, but it opens to outside";
            return null;
        }
        if (kind == ExitKinds.Horizontal)
        {
            why = "which exit a horizontal exit enters (the area beyond its wall) isn't read yet";
            return null;
        }
        bool Only(string room) => !joined.Contains(room) && openings.Values.Where(o => marks.ContainsKey(o.UniqueId) && (o.FromRoom == room || o.ToRoom == room))
            .All(o => (o.FromRoom is null || o.ToRoom is null) || marks[o.UniqueId].ExitKind == kind);
        var enters = joins.Where(Only).ToList();
        if (enters.Count == 1)
            return enters[0];
        why = enters.Count == 0
            ? $"neither room it joins has only doors marked {ExitKinds.Table.WordFor(kind)} (or to outside), so which one it enters isn't known: " +
              "mark every door into the enclosure"
            : $"both rooms it joins have only doors marked {ExitKinds.Table.WordFor(kind)}, so which one it enters isn't known";
        return null;
    }

    // ---- passages ---------------------------------------------------------------------------------------------

    /// <summary>Every place two rooms read on one level meet along a room separation line (each room's boundary has a
    /// straight segment drawn by the same line, the two on one line within 1/16 in, sharing more than 1/16 in of
    /// it), as <c>{rooms, line}</c>; <c>[]</c> when there is none.</summary>
    internal static JsonArray Passages(RevitModel model, InteriorRecords records, HashSet<string> sent)
    {
        var lines = records.SeparationLines!.ToHashSet(StringComparer.Ordinal);
        var t = model.InternalToShared;
        var rooms = records.Rooms.Where(r => sent.Contains(r.UniqueId) && r.Boundary is not null && r.LevelId is not null)
            .OrderBy(r => r.UniqueId, StringComparer.Ordinal).ToList();
        List<(string Line, P2 A, P2 B)> Segments(RoomRecord r) => r.Boundary!.SelectMany(l => l)
            .Where(s => s.IsLine && s.Element is { } e && lines.Contains(e))
            .Select(s => (s.Element!, Plan(t.Apply(s.Start)), Plan(t.Apply(s.End)))).ToList();
        var passages = new JsonArray();
        for (var i = 0; i < rooms.Count; i++)
            for (var j = i + 1; j < rooms.Count; j++)
            {
                if (rooms[i].LevelId != rooms[j].LevelId)
                    continue;
                foreach (var a in Segments(rooms[i]))
                    foreach (var b in Segments(rooms[j]).Where(b => b.Line == a.Line))
                    {
                        var d = b.A - b.B;
                        var len = Math.Sqrt(P2Dot(a.B - a.A, a.B - a.A));
                        if (len <= S || DistanceToLine(b.A, a.A, a.B) > S || DistanceToLine(b.B, a.A, a.B) > S || P2Dot(d, d) <= S * S)
                            continue;
                        var dir = new P2((a.B.X - a.A.X) / len, (a.B.Y - a.A.Y) / len);
                        double ub1 = P2Dot(b.A - a.A, dir), ub2 = P2Dot(b.B - a.A, dir);
                        double lo = Math.Max(0, Math.Min(ub1, ub2)), hi = Math.Min(len, Math.Max(ub1, ub2));
                        if (hi - lo <= S)
                            continue;
                        passages.Add(new JsonObject
                        {
                            ["rooms"] = new JsonArray(rooms[i].UniqueId, rooms[j].UniqueId),
                            ["line"] = new JsonArray(new JsonArray(a.A.X + lo * dir.X, a.A.Y + lo * dir.Y),
                                                     new JsonArray(a.A.X + hi * dir.X, a.A.Y + hi * dir.Y)),
                        });
                    }
            }
        return passages;
    }

    private static P2 Plan(Xyz p) => new(p.X, p.Y);

    private static double DistanceToLine(P2 p, P2 a, P2 b)
    {
        var d = b - a;
        return Math.Abs(P2.Cross(d, p - a)) / Math.Sqrt(P2Dot(d, d));
    }
}
