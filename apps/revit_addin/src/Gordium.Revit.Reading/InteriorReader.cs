using System.Globalization;
using System.Text.Json.Nodes;

namespace Gordium.Revit.Reading;

/// <summary>Why one value of one part was left out (the description has no place for a reason: the add-in shows it
/// beside the row, design note section 2).</summary>
/// <param name="Part">The part's id (its <c>UniqueId</c>).</param>
/// <param name="Field">The description's key left out (<c>floor</c>, <c>stated_clear</c>…).</param>
/// <param name="Why">In the architect's words.</param>
public sealed record InteriorNote(string Part, string Field, string Why);

/// <summary>What the interior reader sends, and why anything was left out.</summary>
/// <param name="Interior">The interior description (<c>gordium.interior/1</c>, feet, shared coordinates).</param>
/// <param name="RoomsNotRead">Why <c>rooms</c> was left out (empty when it was sent).</param>
/// <param name="OpeningsNotRead">Why <c>openings</c> was left out (empty when it was sent).</param>
/// <param name="Notes">Each value left out of a part, with its reason.</param>
/// <param name="Evidence">Per escape window: the sill line, the wall opening's bottom and the window's placed extents
/// the clear opening was checked against (shared coordinates, feet): the trial's record that the check can be made.</param>
public sealed record InteriorReadResult(JsonObject Interior, IReadOnlyList<string> RoomsNotRead,
                                        IReadOnlyList<string> OpeningsNotRead, IReadOnlyList<InteriorNote> Notes,
                                        JsonObject Evidence)
{
    /// <summary>Why <c>stairs</c> was left out (empty when it was sent; step 4).</summary>
    public IReadOnlyList<string> StairsNotRead { get; init; } = [];

    /// <summary>How many flights were sent as found only (<c>stairs_found</c>: read without the stairs being known to be
    /// all), 0 where none was; <see cref="StairsNotRead"/> then says why they may not be all.</summary>
    public int StairsFound { get; init; }

    /// <summary>Each escape-route value left out (section 10), apart from <see cref="InteriorReadResult.Notes"/>: a house
    /// never sets the route marks, so its count of values left out stays as it was (review round 1).</summary>
    public IReadOnlyList<InteriorNote> RouteNotes { get; init; } = [];

    /// <summary>Why <c>doors</c> was left out (empty when it was sent; step 5).</summary>
    public IReadOnlyList<string> DoorsNotRead { get; init; } = [];

    /// <summary>Why <c>guards</c> was left out (empty when it was sent; step 5).</summary>
    public IReadOnlyList<string> GuardsNotRead { get; init; } = [];

    /// <summary>Every "this house has none of" tick, read (step 6): the lists' and the claims', sent or not and why.</summary>
    public IReadOnlyList<NoneTick> Ticks { get; init; } = [];

    /// <summary>The checklist lines <c>features_drawn</c> shows, by mark, in words ("the model shows elevator or lift
    /// families drawn (…)": ChecklistFromModel.Shown): a No stated on one isn't used by the check, and What changed says so.</summary>
    public IReadOnlyDictionary<Guid, string> DrawnShown { get; init; } = new Dictionary<Guid, string>();

    /// <summary>Each enclosed area with no Room sent as a space whose use isn't known (<c>unknown_spaces</c>), in words.</summary>
    public IReadOnlyList<string> UnknownSpaces { get; init; } = [];

    /// <summary>Each level marked "no rooms on this level" (the mark then doesn't count) or "not a story" (no story is
    /// then placed) with a Room drawn on it.</summary>
    public IReadOnlyList<string> LevelConflicts { get; init; } = [];

    /// <summary>Each element the architect cleared with <c>Gordium: Not a stair</c>, a line per category and type
    /// (<see cref="StairReader.NotAStairLines"/>).</summary>
    public IReadOnlyList<string> NotAStair { get; init; } = [];

    /// <summary>Each Revit stair or railing marked <c>Gordium: Not a stair</c> Yes (the mark doesn't count).</summary>
    public IReadOnlyList<string> NotAStairConflicts { get; init; } = [];

    /// <summary>Each element still stopping the stairs being all whose name or OmniClass alone suggests it is no stair
    /// (<see cref="StairReader.NotAStairSuggestions"/>): what the pane's "Is this a stair?" asks of.</summary>
    public IReadOnlyList<NotAStairSuggestion> NotAStairSuggested { get; init; } = [];
}

/// <summary>
/// The interior reader, section 7 step 3 of docs/revit/revit_interior_reading_design.md: the rooms and the windows and
/// doors that can be escape openings, as the interior description (<c>gordium.interior/1</c>). Its rules are the
/// note's section 2: a mark never set is not given; nothing found is never "none" (a kind with nothing found is left
/// out, never an empty list); every room counts (an unplaced Room, a closed workset or an unloaded link leaves
/// <c>rooms</c> out; an enclosed area with no Room is sent as a space whose use isn't known, <c>unknown_spaces</c>, so
/// every sleeping-room rule needs review while the rooms drawn are still checked); a part found is never dropped (a value that can't be read exactly is left
/// out, with its reason in <see cref="InteriorReadResult.Notes"/>); a value is sent only when what is drawn agrees
/// with it (a room's floor elevation against the slab under it, a window's sill line against the opening it cuts).
/// The stairs (step 4) are <see cref="StairReader"/>'s. The doors (step 5) are read here: each door's exit mark,
/// operation and the maker's clear opening its type's stamp confirms (nothing drawn: door families don't model their
/// stops and leaf consistently); the guards (step 5) are <see cref="GuardReader"/>'s. What the house has none of (step
/// 6) is the architect's ticks, read by <see cref="HasNone"/>: an empty list or a <c>has_none</c> claim only on a tick.
/// </summary>
public static class InteriorReader
{
    /// <summary>1/16 in, in feet: the measuring code's drawing-noise allowance.</summary>
    public const double Sixteenth = 1.0 / 16 / 12;

    /// <summary>How far above or below a room's floor a slab top is looked for (ft).</summary>
    public const double SlabBand = 1.0;

    /// <summary>Not ceilings, and not what stands in a room's way as Revit's solid test finds it (casework, furniture,
    /// furniture systems, plumbing fixtures, specialty equipment and lighting fixtures: the route reader reads them from
    /// their cut through the band), with the room and its separation lines: <see cref="CategoryRoles"/>' rows never a
    /// ceiling (<see cref="OverRole.NotCeiling"/>).</summary>
    public static readonly IReadOnlySet<string> NotBuilding = CategoryRoles.Over(OverRole.NotCeiling);

    /// <summary>Building or services: what is over a room is read as its ceiling (its downward faces, the lowest
    /// counting): <see cref="CategoryRoles"/>' rows read as a ceiling (<see cref="OverRole.Ceiling"/>). Anything over a
    /// room in a category in neither list leaves its ceilings out.</summary>
    public static readonly IReadOnlySet<string> Building = CategoryRoles.Over(OverRole.Ceiling);

    /// <summary>What people walk or stand on (<see cref="FloorRole.WalkedOn"/>): standing inside a room above its floor
    /// (a raised floor, a landing, a step, a ramp, a stair that isn't a Revit stair's, ground, paving), it is floor of its
    /// own, never walked round as an obstruction (its floor's most remote point would go unmeasured), so the room's floor
    /// isn't read.</summary>
    public static readonly IReadOnlySet<string> WalkedOn = CategoryRoles.With(FloorRole.WalkedOn);

    /// <summary>How far an old Topography surface (a mesh, which Revit can't cut) rises above a room's floor anywhere
    /// over its outline (shared plan points), ft (<see cref="GroundSpan"/>'s highest); 0 or less where it lies at or under
    /// the floor everywhere there (the earth is under the surface, so nothing of it stands in the room); null where its
    /// triangles weren't read.</summary>
    internal static double? GroundRise(RevitModel model, NearbyElement e, List<P2> plan, double floor) =>
        GroundSpan(model, e, plan, floor) is { } span ? Math.Max(span.High, 0) : null;

    /// <summary>The lowest and highest an old Topography surface is over a room's outline (shared plan points), each
    /// above its floor (ft), from its triangles as the ground reader read them (<see cref="InteriorRecords.Grounds"/>):
    /// (0, 0) where none of it is over the room; null where its triangles weren't read. A triangle standing upright, or
    /// one that can't be cut to the outline, counts by its lowest and highest corners over the outline's box (the
    /// cautious side both ways).</summary>
    internal static (double Low, double High)? GroundSpan(RevitModel model, NearbyElement e, List<P2> plan, double floor)
    {
        if (model.Interior?.Grounds?.FirstOrDefault(g => g.UniqueId == e.UniqueId) is not { Triangles: { Count: > 0 } triangles })
            return null;
        var origin = plan[0];
        var room = PlanGeometry.Local(plan, origin);
        double x0 = room.Min(p => p.X), x1 = room.Max(p => p.X), y0 = room.Min(p => p.Y), y1 = room.Max(p => p.Y);
        double low = double.PositiveInfinity, high = double.NegativeInfinity;
        void Take(double z)
        {
            low = Math.Min(low, z - floor);
            high = Math.Max(high, z - floor);
        }
        foreach (var t in triangles)
        {
            var c = new[] { t.A, t.B, t.C }.Select(model.InternalToShared.Apply).ToArray();
            var q = c.Select(p => new P2(p.X - origin.X, p.Y - origin.Y)).ToArray();
            if (q.Max(p => p.X) < x0 || q.Min(p => p.X) > x1 || q.Max(p => p.Y) < y0 || q.Min(p => p.Y) > y1)
                continue;                                        // beside the room's box
            // the triangle's plane: z at a plan point; upright (no area in plan), its corners
            var a = q[1] - q[0];
            var b = q[2] - q[0];
            var det = P2.Cross(a, b);
            var size = Math.Max(Math.Max(a.X * a.X + a.Y * a.Y, b.X * b.X + b.Y * b.Y), 1e-12);
            if (Math.Abs(det) <= 1e-9 * size)
            {
                Take(c.Min(p => p.Z));
                Take(c.Max(p => p.Z));
                continue;
            }
            double Z(P2 p)
            {
                var d = p - q[0];
                var u = P2.Cross(d, b) / det;
                var v = P2.Cross(a, d) / det;
                return c[0].Z + u * (c[1].Z - c[0].Z) + v * (c[2].Z - c[0].Z);
            }
            var tri = det > 0 ? q.ToList() : Enumerable.Reverse(q).ToList();
            if (PlanGeometry.Overlap(tri, room) is not { } pieces)
            {
                Take(c.Min(p => p.Z));                           // can't be cut to the room: its corners
                Take(c.Max(p => p.Z));
                continue;
            }
            foreach (var p in pieces.SelectMany(x => x))         // a plane's least and most over a piece: at its corners
                Take(Z(p));
        }
        return double.IsInfinity(low) ? (0, 0) : (low, high);
    }

    public static InteriorReadResult Read(RevitModel model)
    {
        var notes = new List<InteriorNote>();
        var routeNotes = new List<InteriorNote>();           // the escape routes' own, kept apart from a house's
        var evidence = new JsonObject();
        var interior = new JsonObject { ["format"] = "gordium.interior/1", ["units"] = "ft" };
        var roomsNotRead = RoomsNotRead(model);
        var openingsNotRead = OpeningsNotRead(model);
        var records = model.Interior;

        var marks = MarkReading.Rooms(model);
        var rooms = new JsonArray();
        var plans = new Dictionary<string, RoomPlan>(StringComparer.Ordinal);
        if (roomsNotRead.Count == 0 && marks is not null && records is not null)
        {
            var marked = MarkReading.InDesign(model).ToDictionary(e => e.UniqueId, StringComparer.Ordinal);
            var exitDoors = MarkReading.Doors(model).Where(d => d.ExitKind is ExitKinds.Enclosure or ExitKinds.Passageway)
                .Select(d => d.Id).ToHashSet(StringComparer.Ordinal);       // read once (review round 1 of PR D)
            foreach (var r in marks)
            {
                var room = new JsonObject { ["id"] = r.Id, ["name"] = RoomName(marked[r.Id]) };
                if (r.Sleeping is { } sleeping)
                    room["sleeping"] = sleeping;
                else
                    notes.Add(new(r.Id, "sleeping", Marks.SleepingRoom.Name + " is not set"));
                var rec = records.Rooms.FirstOrDefault(x => x.UniqueId == r.Id);
                if (marked[r.Id].Placement is not RoomPlacement.Placed)
                {
                    // on the plan but not readable there (not enclosed, redundant), or unplaced and maybe a bedroom: sent
                    // with no floor and `on_plan: false`, so every rule about it needs review, never a pass or a fail
                    // (review round 2: with no opening linked it failed R319.1), while the other rooms are read
                    room["on_plan"] = false;
                    notes.Add(new(r.Id, "floor", NotOnPlanWhy(marked[r.Id].Placement)));
                }
                else if (rec is null)
                {
                    notes.Add(new(r.Id, "floor", "the Revit layer gave nothing for this room"));
                    room["floor_not_read"] = "the Revit layer gave nothing for this room";
                }
                else
                    ReadRoom(model, records, rec, room, notes, r.Sleeping, plans, routeNotes);
                RouteReader.RoomMarks(r, room, routeNotes);
                if (rec is not null && marked[r.Id].Placement is RoomPlacement.Placed)
                    RouteReader.BoundaryRatings(exitDoors, records, rec, room, routeNotes, evidence);
                rooms.Add(room);
            }
        }
        if (roomsNotRead.Count == 0 && rooms.Count == 0)
            roomsNotRead = new[] { AllUnplaced(model), RoomsInOtherPhases(model) }.OfType<string>().ToList() is { Count: > 0 } why
                ? why : [NoRoomsRead];
        var unknown = roomsNotRead.Count == 0 ? UnknownAreas(model) : [];
        if (roomsNotRead.Count == 0)
            interior["rooms"] = rooms;
        else    // why, in words: the checker's reason on every rule over the building's spaces (never "no spaces")
            interior["rooms_not_read"] = new JsonArray(roomsNotRead.Select(w => (JsonNode?)(w == NoRoomsRead ? NoRoomsSent : w)).ToArray());
        // an enclosed area with no Room doesn't stop the rooms drawn being read: each is sent as a space whose use
        // isn't known, a sleeping room that may not be one (every rule about it needs review, never a pass)
        if (unknown.Count > 0)
            interior["unknown_spaces"] = UnknownSpaces(model, unknown);

        var openings = new JsonArray();
        if (openingsNotRead.Count == 0 && records is not null)
        {
            var marked = MarkReading.InDesign(model).ToDictionary(e => e.UniqueId, StringComparer.Ordinal);
            // the ground outside each window, only where a ground is drawn in the design checked (GroundReader)
            var ground = GroundReader.Of(model) is { } grounds ? (grounds, UnknownSpaceList(model)) : ((GroundReader.Grounds, List<(EnclosedArea, string, List<P2>?)>)?)null;
            // every placed room on the plan, its floor read or not (Beside; MayBeRooms only where none is unread)
            var outlines = Outlines(model);
            foreach (var o in MarkReading.Openings(model))
                openings.Add(ReadOpening(model, records, marked[o.Id], o, notes, evidence, plans, ground,
                                         room => marked.TryGetValue(room, out var m) ? RoomName(m) : room, outlines));
        }
        if (openingsNotRead.Count == 0 && openings.Count == 0)
            openingsNotRead = ["No windows or doors are drawn: no escape opening is read (never read as having none)"];
        if (openingsNotRead.Count == 0)
            interior["openings"] = openings;
        // Table 601 (Chapters 5 and 6's B4): the walls' and floors' ratings, the walls' from the read the doors use
        if (FireRatings.Of(model) is { } fireRatings)
            interior["fire_ratings"] = fireRatings;
        else if (records is not null && FireRatings.NotRead(model) is { Count: > 0 } ratingsWhy)
            interior["fire_ratings_not_read"] = new JsonArray(ratingsWhy.Select(w => (JsonNode?)w).ToArray());

        // step 4: the stairs, one flight per run, only on the architect's tick and with nothing that could be a stair
        // the reader doesn't walk; nothing found is never "none": that is the tick "this house has no stairs" (step 6),
        // sent as an empty list only with no stair drawn and nothing that could hide one; ticked Yes and not sent (a
        // stair drawn: the two disagree), no stair is read
        var noStairs = HasNone.Read(model, HasNone.Stairs);
        var stairsNotRead = StairReader.NotRead(model);
        var stairEvidence = new JsonObject();
        var stairsFound = 0;
        StairReader.RailingUse? use = null;
        if (noStairs.Sent)
        {
            interior["stairs"] = new JsonArray();
            stairsNotRead = [];
            use = new StairReader.RailingUse();
        }
        else if (noStairs.Ticked is true)
            stairsNotRead = [.. noStairs.WhyNot];
        else if (stairsNotRead.Count == 0)
        {
            use = new StairReader.RailingUse();
            var flights = StairReader.Flights(model, notes, stairEvidence, use);
            if (flights.Count == 0)
                stairsNotRead = ["No stairs are drawn: no stair is read for egress (never read as having none)"];
            else
                interior["stairs"] = flights;
        }
        else if (model.Interior is { Stairs: not null })
        {
            // the stairs Revit knows as stairs, read without the architect's tick or beside something that may be a
            // stair the reader doesn't walk: each flight measured (`stairs_found`), never the building's stairs (the
            // list stays not given, so no rule over every stair passes, and nothing reads "none"); the measuring adds
            // a part for the stairs the model may leave out, saying why (`stairs_not_complete`: these reasons)
            var found = StairReader.Flights(model, notes, stairEvidence);
            if (found.Count > 0)
            {
                interior["stairs_found"] = found;
                interior["stairs_not_complete"] = new JsonArray(stairsNotRead.Select(w => (JsonNode?)w).ToArray());
                stairsFound = found.Count;
            }
        }
        if (stairEvidence.Count > 0)
            evidence["stairs"] = stairEvidence;

        // step 5: the doors (each one's exit mark, operation and maker's confirmed clear opening), and the guards, only
        // on the architect's tick and with every railing on a stair read as a handrail beside a wall; nothing found is
        // never "none": that is the ticks "this house has no doors" and "... no guards" (step 6), each as the stairs'
        var noDoors = HasNone.Read(model, HasNone.Doors);
        var doorsNotRead = OpeningsNotRead(model);
        if (noDoors.Sent)
        {
            interior["doors"] = new JsonArray();
            doorsNotRead = [];
        }
        else if (noDoors.Ticked is true)
            doorsNotRead = [.. noDoors.WhyNot];
        else if (doorsNotRead.Count == 0 && records is not null)
        {
            var marked = MarkReading.InDesign(model).ToDictionary(e => e.UniqueId, StringComparer.Ordinal);
            var doors = new JsonArray();
            foreach (var d in MarkReading.Doors(model))
                doors.Add(ReadDoor(records, marked[d.Id], d, notes, evidence));
            if (doors.Count == 0)
                doorsNotRead = ["No doors are drawn: no exit door is read (never read as having none)"];
            else
                interior["doors"] = doors;
        }
        var noGuards = HasNone.Read(model, HasNone.Guards, use);
        var guardsNotRead = GuardReader.NotRead(model, use);
        var guardEvidence = new JsonObject();
        if (noGuards.Sent)
        {
            interior["guards"] = new JsonArray();
            guardsNotRead = [];
        }
        else if (noGuards.Ticked is true)
            guardsNotRead = [.. noGuards.WhyNot];
        else if (guardsNotRead.Count == 0)
        {
            var guards = GuardReader.Guards(model, notes, guardEvidence);
            if (guards.Count == 0)
                guardsNotRead = ["No guards are drawn as railings off a stair: no guard is read for egress (never read as having none)"];
            else
                interior["guards"] = guards;
        }
        if (guardEvidence.Count > 0)
            evidence["guards"] = guardEvidence;

        // escape routes (section 10): each story's levels, rooms' holes and obstructions, doors' places, sides and
        // exits, and the passages between rooms, every one left out with its reason when it can't be read exactly
        if (records is not null)
            RouteReader.Add(model, records, interior, plans, routeNotes, evidence);

        // the elevators and shafts the model draws (features_drawn: the building checklist's own read, a shaft a stair
        // stands in left out; eval 2026-12-15, C1): a No stated over one isn't taken by the checker, its rows saying what
        // is drawn; nothing read, nothing sent (never "none")
        if (ChecklistFromModel.FeaturesDrawn(model) is { } features)
            interior["features_drawn"] = features;

        // step 6: the format's has_none claims, each only on its tick, with nothing drawn against it and nothing that
        // could hide one; every tick's reading kept as evidence
        List<NoneTick> ticks = [noStairs, noDoors, noGuards, .. HasNone.Claims.Select(k => HasNone.Read(model, k, use, interior))];
        if (HasNone.Entries(ticks) is { } claims)
            interior["has_none"] = claims;
        // each tick set Yes but held back, with why: words only, for the rows to say (GOD-223)
        if (HasNone.Held(ticks) is { } held)
            interior["has_none_held"] = held;
        evidence["has_none"] = new JsonObject(ticks.Select(t => KeyValuePair.Create(t.Kind.Kind, (JsonNode?)HasNone.Evidence(t))));
        return new(interior, roomsNotRead, openingsNotRead, notes, evidence)
        {
            RouteNotes = routeNotes,
            StairsNotRead = stairsNotRead, StairsFound = stairsFound, DoorsNotRead = doorsNotRead, GuardsNotRead = guardsNotRead, Ticks = ticks,
            DrawnShown = ChecklistFromModel.Shown(model),
            UnknownSpaces = unknown.Count > 0 ? UnknownAreaWords(model) : [], LevelConflicts = LevelConflicts(model),
            NotAStair = [.. StairReader.NotAStairLines(model), .. StairReader.NotAStairByFamilyLines(model)], NotAStairConflicts = StairReader.NotAStairConflicts(model),
            NotAStairSuggested = StairReader.NotAStairSuggestions(model),
        };
    }

    // ---- what stops a kind being read ---------------------------------------------------------------------------

    /// <summary>Why no room can be read: enclosed areas that couldn't be read, every closed workset and every link that
    /// could hold one (design note, section 2). The marking list shows these first. A Room not on the plan no longer
    /// stops the others (the live eval, 2026-12-01): one not enclosed or redundant is sent with no floor
    /// (<see cref="MarkReading.RoomBlockers"/>), an unplaced one is left out (<see cref="MarkReading.UnplacedRooms"/>).
    /// An enclosed area with no Room doesn't stop the rooms being read either: it is sent as a space whose use isn't
    /// known (<see cref="UnknownAreas"/>), whose every sleeping-room rule needs review.</summary>
    public static List<string> RoomsNotRead(RevitModel model)
    {
        var why = new List<string>();
        if (model.Interior is null)
        {
            why.Add("the model's inside wasn't read");
            return why;
        }
        why.AddRange(OtherRoomBlockers(model));
        return why;
    }

    /// <summary>The levels of the Rooms on the plan that aren't read there (<see cref="MarkReading.RoomBlockers"/>), by
    /// id, null for one whose level isn't given (it may be on any): the far side of a door or a window on such a level
    /// may be that Room, never outside (review round 1 of the unplaced Rooms PR: a door into a Room not enclosed read as
    /// a door to the outside, and 716.1(2)'s door rules as not applicable).</summary>
    internal static IReadOnlyCollection<string?> OffPlanLevels(RevitModel model)
    {
        var blockers = MarkReading.RoomBlockers(model);
        if (blockers.Count == 0)
            return [];
        var levels = (model.Interior?.Rooms ?? []).ToDictionary(r => r.UniqueId, r => r.LevelId, StringComparer.Ordinal);
        return blockers.Select(e => levels.TryGetValue(e.UniqueId, out var l) ? l : null).Distinct().ToList();
    }

    /// <summary>Why a Room on the plan isn't read there: it is sent with no floor, so every rule about it needs review.</summary>
    public static string NotOnPlanWhy(RoomPlacement? placement) => placement switch
    {
        RoomPlacement.Unplaced => "the Room isn't placed (in a schedule only, nowhere on the plan), but it is marked or named " +
                                  "a sleeping room, so its floor isn't read",
        RoomPlacement.NotEnclosed => "the Room isn't enclosed (its walls or room separation lines don't close round it), " +
                                     "so its floor isn't read",
        RoomPlacement.Redundant => "the Room is redundant (another Room is in the same area), so its floor isn't read",
        _ => "where the Room is placed can't be read, so its floor isn't read",
    };

    /// <summary>Where every Room of the design checked is unplaced (in schedules only), why none is read, in words; null
    /// otherwise.</summary>
    public static string? AllUnplaced(RevitModel model) =>
        MarkReading.UnplacedRooms(model).Count is var n and > 0
            ? (n == 1 ? "the model's 1 Room is" : $"the model's {n} Rooms are") + " not placed (in a schedule only, nowhere on the plan)"
            : null;

    /// <summary>Why no room is read where none is drawn, as the marking list and the pane say it.</summary>
    public const string NoRoomsRead = MarkingListResult.NoRooms + ": no room is read for egress (never read as having none)";

    /// <summary>The same, as the checker says it inside its reason on every rule over the building's spaces.</summary>
    public const string NoRoomsSent = "no Rooms are drawn in the model";

    /// <summary>Where no Room is in the phase checked (<see cref="PhaseChecked"/>) but the model has Rooms in another
    /// phase, why in words: "No room is in the phase Gordium checks, \"New Construction\" (the last): the model's
    /// 12 Rooms are in \"Existing\"" (Europa, the live eval: an architect reads "no rooms are drawn" as wrong); null
    /// otherwise. Only the Rooms in the design checked otherwise (the main model and the options checked, not
    /// demolished).</summary>
    public static string? RoomsInOtherPhases(RevitModel model)
    {
        if (model.Phases.Count < 2 || PhaseChecked.Of(model) is not { } phase)
            return null;
        var elsewhere = model.Marked
            .Where(e => MarkReading.KindOf(e) == MarkedKind.Room && e.PhaseCreated is { } p && p != phase
                        && model.Phases.Contains(p) && SiteReader.InDesignChecked(model, e.PhaseDemolished, e.DesignOption))
            .GroupBy(e => e.PhaseCreated!, StringComparer.Ordinal).ToList();
        if (elsewhere.Count == 0)
            return null;
        string Name(string id) => model.Phases.ToList().IndexOf(id) is var i && i >= 0 && i < model.PhaseNames.Count
            ? model.PhaseNames[i] : id;
        var count = elsewhere.Sum(g => g.Count());
        var where = string.Join(", ", elsewhere.OrderBy(g => model.Phases.ToList().IndexOf(g.Key))
                                               .Select(g => $"\"{Name(g.Key)}\"" + (elsewhere.Count > 1 ? $" ({g.Count()})" : "")));
        var why = PhaseChecked.WhyOf(model) is { } w && w != "the last phase" ? w : "the last";
        return $"No room is in the phase Gordium checks, \"{Name(phase)}\" ({why}): the model's " +
               (count == 1 ? "1 Room is" : $"{count} Rooms are") + $" in {where}";
    }

    /// <summary>What stops every room being read besides a Room not on the plan (the marking list lists those itself):
    /// enclosed areas that couldn't be read, each closed workset, each link that could hold a room. Empty when the
    /// model's inside wasn't read (the marking list alone).</summary>
    public static List<string> OtherRoomBlockers(RevitModel model) =>
        model.Interior is null ? [] : [.. AreasNotRead(model), .. WorksetAndLinkBlockers(model, rooms: true)];

    private static List<string> AreasNotRead(RevitModel model) =>
        model.Interior is { EnclosedAreas: null }
            ? ["the enclosed areas on each level couldn't be read, so Gordium can't tell every room has a Room"] : [];

    /// <summary>Each enclosed area with no Room that is sent as a space whose use isn't known (<see cref="UnknownAreas"/>),
    /// in words, with what the architect can do about it: a bedroom may be one, so every sleeping-room rule needs
    /// review while any is there (and no "no basements, attics or lofts" claim is sent). One line per level (a roof can
    /// hold 19): one area in full, several counted with their sizes, each area by its place in
    /// <see cref="InteriorReadResult.UnknownSpaces"/> and the description's <c>unknown_spaces</c>.</summary>
    public static List<string> AreaBlockers(RevitModel model) =>
        UnknownAreas(model).GroupBy(a => (a.LevelId, a.Level)).Select(g =>
        {
            var list = g.ToList();
            var placeless = list.Count(a => a.PointInside is null);
            // an area Revit can't give a point inside has no place to put a Room in: its fix is the walls
            var fixWalls = "find and fix the overlapping or doubled walls on " + g.Key.Level + " that close it off";
            var roof = "on a level with no rooms at all (a roof), mark the level " + Marks.NoRoomsOnLevel.Name + " Yes";
            if (list.Count == 1)
                return AreaWords(model, list[0]) + ": it may be a bedroom nobody placed a Room in, so every sleeping-room " +
                       "rule needs review: " + (placeless == 1 ? fixWalls
                                                                 : "place a Room in it (marked No if no one sleeps there), or open it up") +
                       "; " + roof;
            var what = placeless == 0
                ? "each listed with its place in the log): each may be a bedroom nobody placed a Room in, so every " +
                  "sleeping-room rule needs review: place a Room in each (marked No if no one sleeps there), or open it up"
                : placeless == list.Count
                    ? "each listed in the log; Revit couldn't locate any of them, often slivers between overlapping walls): " +
                      "each may be a bedroom nobody placed a Room in, so every sleeping-room rule needs review: " +
                      "find and fix the overlapping or doubled walls on " + g.Key.Level + " that close them off"
                    : string.Format(CultureInfo.InvariantCulture,
                          "each listed in the log, with its place where Revit gives one): each may be a bedroom nobody " +
                          "placed a Room in, so every sleeping-room rule needs review: place a Room in each of the {0} with " +
                          "a place (marked No if no one sleeps there), or open it up; the {1} Revit couldn't locate (no point " +
                          "inside, often a sliver between overlapping walls): find and fix the overlapping or doubled walls " +
                          "on {2} that close them off", list.Count - placeless, placeless, g.Key.Level);
            return string.Format(CultureInfo.InvariantCulture, "{0} enclosed areas on {1} have no Room ({2:0.#} to {3:0.#} sq ft; ",
                                 list.Count, g.Key.Level, list.Min(a => a.Area), list.Max(a => a.Area)) + what + "; " + roof;
        }).ToList();

    /// <summary>Each enclosed area sent as a space whose use isn't known, one line each, for the log.</summary>
    public static List<string> UnknownAreaWords(RevitModel model) => UnknownAreas(model).Select(a => AreaWords(model, a)).ToList();

    private static string AreaWords(RevitModel model, EnclosedArea a)
    {
        if (a.PointInside is not { } inside)
            return string.Format(CultureInfo.InvariantCulture,
                                 "An enclosed area on {0} has no Room ({1:0.#} sq ft; Revit couldn't give a point inside it, " +
                                 "often a sliver between overlapping walls)", a.Level, a.Area);
        var p = model.InternalToShared.Apply(inside);
        return string.Format(CultureInfo.InvariantCulture, "An enclosed area on {0} has no Room ({1:0.#} sq ft, around x {2:0.##}, y {3:0.##})",
                             a.Level, a.Area, p.X, p.Y);
    }

    /// <summary>The enclosed areas the reader sends as spaces whose use isn't known (<c>unknown_spaces</c>): every
    /// area Revit finds with no Room in it (<c>PlanCircuit.IsRoomLocated</c> false), except one that lies in a placed
    /// Room of the design checked on its level (its point inside within the Room's own outline, 1/16 in clear of
    /// it: Revit's circuits are the main model's, and a Room in the design option checked doesn't count in them),
    /// and, with <paramref name="levelMarks"/>, one on a level marked "no rooms on this level" whose mark stands
    /// (no Room is drawn on it: <see cref="LevelConflicts"/>). Empty when the areas couldn't be read (then no room is).</summary>
    public static List<EnclosedArea> UnknownAreas(RevitModel model, bool levelMarks = true)
    {
        if (model.Interior is not { EnclosedAreas: { } areas } records)
            return [];
        var cleared = levelMarks ? ClearedLevels(model) : [];
        var rooms = PlacedRooms(model).ToList();
        return areas.Where(a => !a.HasRoom && !(a.LevelId is { } l && cleared.Contains(l)) && !rooms.Any(r => Lies(a, r))).ToList();
    }

    /// <summary>The records of the placed Rooms of the design checked.</summary>
    private static IEnumerable<RoomRecord> PlacedRooms(RevitModel model)
    {
        var placed = MarkReading.InDesign(model).Where(e => MarkReading.KindOf(e) == MarkedKind.Room && e.Placement == RoomPlacement.Placed)
            .Select(e => e.UniqueId).ToHashSet(StringComparer.Ordinal);
        return (model.Interior?.Rooms ?? []).Where(r => placed.Contains(r.UniqueId));
    }

    /// <summary>The area's point inside lies within the room's own outline (inside an odd number of its loops, so not
    /// in a hole), more than 1/16 in from every edge, on the same level; a room with a curved edge, or a level not
    /// given, never holds it (read as a chord, the point could be outside the room).</summary>
    private static bool Lies(EnclosedArea a, RoomRecord r)
    {
        if (a.PointInside is not { } point || a.LevelId is null || r.LevelId != a.LevelId ||
            r.Boundary is not { Count: > 0 } loops || loops.Any(l => l.Count < 3 || l.Any(s => !s.IsLine)))
            return false;                                           // no point inside: never said to lie in a Room
        var (x, y) = (point.X, point.Y);
        var inside = false;
        foreach (var loop in loops)
            foreach (var s in loop)
            {
                double x1 = s.Start.X, y1 = s.Start.Y, x2 = s.End.X, y2 = s.End.Y;
                double dx = x2 - x1, dy = y2 - y1, len2 = dx * dx + dy * dy;
                var t = len2 > 0 ? Math.Clamp(((x - x1) * dx + (y - y1) * dy) / len2, 0, 1) : 0;
                if (Math.Sqrt(Math.Pow(x - x1 - t * dx, 2) + Math.Pow(y - y1 - t * dy, 2)) <= Sixteenth)
                    return false;                                   // on its edge: not clearly in it
                if ((y1 > y) != (y2 > y) && x < x1 + (y - y1) * dx / dy)
                    inside = !inside;
            }
        return inside;
    }

    /// <summary>The levels marked "no rooms on this level" Yes with no Room of the design checked drawn on them.</summary>
    private static HashSet<string> ClearedLevels(RevitModel model)
    {
        var withRooms = RoomLevels(model);
        return MarkReading.LevelsMarkedNoRooms(model).Select(l => l.UniqueId).Where(id => !withRooms.ContainsKey(id))
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Each level's Rooms of the design checked (placed or not), by the level's <c>UniqueId</c>.</summary>
    private static Dictionary<string, List<MarkedElement>> RoomLevels(RevitModel model)
    {
        var rooms = MarkReading.InDesign(model).Where(e => MarkReading.KindOf(e) == MarkedKind.Room)
            .ToDictionary(e => e.UniqueId, StringComparer.Ordinal);
        return (model.Interior?.Rooms ?? []).Where(r => r.LevelId is not null && rooms.ContainsKey(r.UniqueId))
            .GroupBy(r => r.LevelId!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(r => rooms[r.UniqueId]).ToList(), StringComparer.Ordinal);
    }

    /// <summary>Each level marked "no rooms on this level" Yes with a Room drawn on it: the two disagree, so the mark
    /// doesn't count (its enclosed areas with no Room are sent as spaces whose use isn't known) and the Room is read as
    /// any other; then each level marked "not a story" Yes with a Room drawn on it: the two disagree, and no story's
    /// place is measured (story_place.py). Listed first in the marking list, never dropped in silence.</summary>
    public static List<string> LevelConflicts(RevitModel model)
    {
        if (model.Interior is null)
            return [];
        var withRooms = RoomLevels(model);
        string Rooms(MarkedElement l) => string.Join(", ", withRooms[l.UniqueId].Select(r => $"Room \"{RoomName(r)}\"")) +
                                         (withRooms[l.UniqueId].Count == 1 ? " is" : " are");
        return MarkReading.LevelsMarkedNoRooms(model).Where(l => withRooms.ContainsKey(l.UniqueId))
            .Select(l => $"Level \"{l.Name ?? l.UniqueId}\" is marked {Marks.NoRoomsOnLevel.Name} Yes, but " + Rooms(l) +
                         " drawn on it: delete the Room or mark the level No " +
                         "(until then the mark doesn't count, and its enclosed areas with no Room each keep the sleeping-room rules needing review)")
            // a level said to be no story with Rooms on it: the two disagree, and no story's place is measured
            .Concat(MarkReading.LevelsMarkedNotAStory(model).Where(l => withRooms.ContainsKey(l.UniqueId))
                .Select(l => $"Level \"{l.Name ?? l.UniqueId}\" is marked {Marks.NotAStory.Name} Yes, but " + Rooms(l) +
                             " drawn on it: delete the Room or mark the level No (until then no story's place above or below grade plane is measured)"))
            .ToList();
    }

    /// <summary>The enclosed areas sent as spaces whose use isn't known, as the description's <c>unknown_spaces</c>
    /// (each <c>{id, name}</c>: an id from its level and place, the same at every read of the same model).</summary>
    private static JsonArray UnknownSpaces(RevitModel model, List<EnclosedArea> areas)
    {
        var spaces = new JsonArray();
        foreach (var (a, id, outline) in UnknownSpaceList(model, areas))
        {
            var space = new JsonObject { ["id"] = id, ["name"] = AreaWords(model, a) };
            // its size (Revit's own area of the circuit, square feet): the checker says the sizes of a story's areas
            // together, one line for the story, never a row each (Europa's 111: the enclosed-areas PR)
            if (double.IsFinite(a.Area) && a.Area >= 0)
                space["area_sq_ft"] = Math.Round(a.Area, 1);
            // its story (escape routes): an unknown space on a story keeps that story's routes needing review
            if (a.LevelId is { } level && (model.Interior?.Levels ?? []).Any(l => l.UniqueId == level))
                space["level"] = level;
            if (outline is not null)
                space["outline"] = new JsonArray(outline.Select(p => (JsonNode)new JsonArray(p.X, p.Y)).ToArray());
            spaces.Add(space);
        }
        return spaces;
    }

    /// <summary>Each enclosed area sent as a space whose use isn't known, with its id in the description (from its level
    /// and place, the same at every read of the same model) and its outline in shared plan points (the loop Revit gives a
    /// Room placed in it for the moment, <see cref="EnclosedArea.Outline"/>), null when that couldn't be read or isn't a
    /// simple outline of straight segments.</summary>
    internal static List<(EnclosedArea Area, string Id, List<P2>? Outline)> UnknownSpaceList(RevitModel model, List<EnclosedArea>? areas = null)
    {
        var list = new List<(EnclosedArea, string, List<P2>?)>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var a in areas ?? UnknownAreas(model))
        {
            var id = a.PointInside is { } inside
                ? string.Format(CultureInfo.InvariantCulture, "enclosed-area:{0}:{1:0.###},{2:0.###}", a.LevelId ?? a.Level,
                                model.InternalToShared.Apply(inside).X, model.InternalToShared.Apply(inside).Y)
                : string.Format(CultureInfo.InvariantCulture, "enclosed-area:{0}:no-point:{1:0.###}sf", a.LevelId ?? a.Level, a.Area);
            for (var n = 2; !ids.Add(id); n++)
                id = $"{id}#{n}";
            var outline = a.Outline is { Count: >= 3 } o
                ? PlanGeometry.Clean(o.Select(model.InternalToShared.Apply).Select(p => new P2(p.X, p.Y)).ToList()) : null;
            list.Add((a, id, outline is not null && PlanGeometry.IsSimple(outline) ? outline : null));
        }
        return list;
    }

    private static IEnumerable<string> WorksetAndLinkBlockers(RevitModel model, bool rooms)
    {
        if (rooms)
            foreach (var w in model.UserWorksets.Where(w => !w.IsOpen))
                yield return $"Workset \"{w.Name}\" is closed: a room could be in it (open it)";
        foreach (var link in model.Interior?.Links ?? [])
        {
            if (rooms && !link.Loaded)
                yield return $"Linked model \"{link.Name}\" isn't loaded: a room could be in it";
            else if (rooms && link.HasLinks)
                yield return $"Linked model \"{link.Name}\" holds links of its own, which aren't read: a room could be in one";
            else if (rooms && link.Rooms > 0)
                yield return $"Linked model \"{link.Name}\" holds {Count(link.Rooms, "Room")}: rooms in a linked model aren't read yet";
            else if (!rooms && link.Loaded && link.WindowsAndDoors > 0)
                yield return $"Linked model \"{link.Name}\" holds {Count(link.WindowsAndDoors, "window or door", "windows and doors")}: " +
                             "escape openings in a linked model aren't read yet";
        }
    }

    /// <summary>Why no opening can be read: a window or door found inside a linked model (design note, section 4).
    /// A closed workset or an unloaded link doesn't stop them: an escape opening missed can only make a bedroom fail.</summary>
    public static List<string> OpeningsNotRead(RevitModel model) =>
        model.Interior is null ? ["the model's inside wasn't read"] : WorksetAndLinkBlockers(model, rooms: false).ToList();

    private static string Count(int n, string one, string? many = null) =>
        n == 1 ? $"1 {one}" : $"{n} {many ?? one + "s"}";

    private static string RoomName(MarkedElement e) =>
        string.IsNullOrWhiteSpace(e.Number) ? e.Name ?? e.UniqueId
        : string.IsNullOrWhiteSpace(e.Name) ? $"Room {e.Number}" : $"{e.Name} ({e.Number})";

    // ---- a room --------------------------------------------------------------------------------------------------

    /// <summary>A room's floor as read (shared plan points): its outline, the holes in it (a column or chase it goes
    /// round: its second and later boundary loops), the floor's elevation its level and offset give (null when they
    /// can't be read), and the elements bounding it. What the escape routes are read over (<see cref="RouteReader"/>).
    /// <c>Unconfirmed</c>: the parts of its outline no slab top found under its floor covers, as convex pieces (an
    /// opening in the floor, or a floor not read); null until the slab under it is read (then the whole outline).</summary>
    /// <remarks><c>StandingStairs</c>: the stair (and the railings on it) standing in a room that isn't a sleeping room,
    /// by id: the room's own stair, an exit enclosure's when a door marked an exit enters it. <c>Voids</c>: the room's
    /// part of each opening in the slab under it that a stair's runs come up through (their plan's hull overlaps the
    /// opening), the whole opening's part, wherever the stair stands in it (a stairwell): never floor anyone walks on, so
    /// sent as obstructions.</remarks>
    internal sealed record RoomPlan(List<P2> Outer, List<List<P2>> Holes, double? Floor, HashSet<string> Bounding, RoomRecord Record,
                                    HashSet<string>? StandingWalls = null, List<List<P2>>? Unconfirmed = null)
    {
        public HashSet<string>? StandingStairs { get; init; }

        public List<List<P2>>? Voids { get; init; }

        /// <summary>What else Revit's solid test found standing on its floor, by id (<see cref="FloorRole.Stands"/>:
        /// shelving, a column, a range): sent as obstructions where each passes the route reader's standing tests.</summary>
        public HashSet<string>? StandingThings { get; init; }

        /// <summary>Why some of its floor isn't walked (`floor_unconfirmed_why`): the slab check's own words (no slab, a
        /// step, a ramp, part on no slab); null where it gives none.</summary>
        public string? SlabWhy { get; init; }

        /// <summary>The floor's elevation is confirmed by the slab under it (so are its <see cref="Voids"/>).</summary>
        public bool FloorConfirmed { get; init; }

        /// <summary>The slabs standing in it at most <see cref="RaisedStep"/> above its floor, by id: its floor, never what
        /// stands in a route's way.</summary>
        public HashSet<string>? LowSlabs { get; init; }
    }

    /// <summary>Every element of a Revit stair in the design checked, by id: the stair itself, its runs, landings and
    /// supports, every railing on it (it lists the railing, or hosts it) and that railing's parts (its top rail, its
    /// handrails). A stair standing in a room is the room's stair, never something unknown in its way (the twelve-unit
    /// building's finding 1: every stair enclosure holds its stair). Empty when the stairs or railings weren't read.</summary>
    internal static HashSet<string> StairElements(RevitModel model) => StairOwners(model).Keys.ToHashSet(StringComparer.Ordinal);

    /// <summary>Each element of <see cref="StairElements"/> with what it belongs to: a stair's own parts to the stair,
    /// a railing (and its parts) to the railing and every stair it stands on. A room's obstructions take a stair's
    /// footprint only where that stair, or a railing on it, stands in the room (review round 2: a flight crossing a
    /// room's band above the 4 ft its solid test looks to, over a hall under the stair, is no stair standing in it).</summary>
    internal static Dictionary<string, HashSet<string>> StairOwners(RevitModel model)
    {
        var owners = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        void Add(string id, IEnumerable<string> of)
        {
            if (!owners.TryGetValue(id, out var set))
                owners[id] = set = new HashSet<string>(StringComparer.Ordinal);
            set.UnionWith(of);
        }
        if (model.Interior is not { Stairs: { } stairs })
            return owners;
        var inDesign = stairs.Where(s => SiteReader.InDesignChecked(model, s.PhaseDemolished, s.DesignOption)).ToList();
        // each element its own owner too (review round 3): Revit's solid test may list a run or a railing's part alone
        foreach (var s in inDesign)
            foreach (var id in s.Runs.Select(r => r.UniqueId).Concat(s.Landings).Concat(s.Supports).Prepend(s.UniqueId))
                Add(id, [s.UniqueId, id]);
        foreach (var r in model.Interior.Railings ?? [])
            if (SiteReader.InDesignChecked(model, r.PhaseDemolished, r.DesignOption) && inDesign.Where(s => StairReader.OnStair(s, r)).ToList() is { Count: > 0 } on)
                foreach (var id in r.Parts.Select(p => p.UniqueId).Prepend(r.UniqueId))
                    Add(id, [r.UniqueId, id, .. on.Select(s => s.UniqueId)]);
        return owners;
    }

    /// <summary>The room's floor area outline (<c>area_outline</c>): the outer loop of its boundary at the finished wall
    /// faces (<see cref="RoomRecord.Boundary"/>, which Revit gives at <c>SpatialElementBoundaryLocation.Finish</c>
    /// whatever the project's Area and Volume Computations setting), in shared coordinates. The loop with the largest
    /// area is the outline; every other loop (a column, a chase) must lie within it, so the outline holds the whole room
    /// (its area isn't taken off: the measuring never counts less floor than the room has). Null, with why, where Revit
    /// gives no boundary, a segment is curved (never its chord, which would cut the floor area short), or a loop isn't a
    /// simple outline or lies partly outside the outline.</summary>
    internal static List<P2>? AreaOutline(RoomRecord rec, Transform3 t, out string? why)
    {
        why = null;
        if (rec.Boundary is not { Count: > 0 } loops || loops.Any(l => l.Count == 0))
        {
            why = "Revit gives no boundary for this room, so its floor area isn't measured";
            return null;
        }
        if (loops.Any(l => l.Any(s => !s.IsLine)))
        {
            why = "its boundary has a curved segment, never read as its chord (which would cut its floor area short), so its floor area isn't measured";
            return null;
        }
        // each segment ends where the next starts (the outline is read from their starts: a gap would drop floor)
        static bool Joined(Xyz a, Xyz b) => Math.Abs(a.X - b.X) <= Sixteenth && Math.Abs(a.Y - b.Y) <= Sixteenth;
        var cleaned = loops.Select(l => l.Select((s, i) => Joined(s.End, l[(i + 1) % l.Count].Start)).All(x => x)
            ? PlanGeometry.Clean(l.Select(s => t.Apply(s.Start)).Select(p => new P2(p.X, p.Y)).ToList()) : null).ToList();
        if (cleaned.Any(c => c is null || !PlanGeometry.IsSimple(c)))
        {
            why = "its boundary isn't a simple outline, so its floor area isn't measured";
            return null;
        }
        var outer = cleaned.OrderByDescending(c => PlanGeometry.Area(c!)).First()!;
        foreach (var inner in cleaned.Where(c => !ReferenceEquals(c, outer)))
        {
            // within the outline, touching it allowed (a column against a wall): its area all overlaps the outline's
            var overlap = PlanGeometry.OverlapArea(PlanGeometry.Local(inner!, outer[0]), PlanGeometry.Local(outer, outer[0]));
            if (overlap is not { } a || PlanGeometry.Area(inner!) - a > 1e-9 * PlanGeometry.Area(outer) + 1e-9)
            {
                why = "an inner boundary loop lies partly outside its outline (the room may be more than one area), so its floor area isn't measured";
                return null;
            }
        }
        return outer;
    }

    private static void ReadRoom(RevitModel model, InteriorRecords records, RoomRecord rec, JsonObject room,
                                 List<InteriorNote> notes, bool? sleeping, Dictionary<string, RoomPlan> plans,
                                 List<InteriorNote> routeNotes)
    {
        var id = rec.UniqueId;
        var t = model.InternalToShared;
        // the first reason the floor outline isn't sent, sent with the room too (`floor_not_read`), so its routes stop
        // says the real reason (Europa round 7: a 6.5 in slab was said to be a curved wall)
        string? floorWhy = null;
        void Out(string field, string why)
        {
            notes.Add(new(id, field, why));
            if (field == "floor")
                floorWhy ??= why;
        }

        // the floor area's outline (`area_outline`: the area the room's occupant load is worked out from, BCNYS 1004.5),
        // sent even where `floor` isn't (something stands inside it, a link reaches over it): the measuring reads it for the floor area alone, never for routes or a minimum area
        if (AreaOutline(rec, t, out var areaWhy) is { } areaOutline)
            room["area_outline"] = new JsonArray(areaOutline.Select(p => (JsonNode)new JsonArray(p.X, p.Y)).ToArray());
        else                            // the Building Code's (occupant load), never a house's value left out
            routeNotes.Add(new(id, "area_outline", areaWhy!));

        // the floor's outline: loops of straight segments at the finished faces, nothing inside it unbounded; a loop
        // inside the outline is a hole (a column, a chase), sent as one for any room. The house's floor area reads the
        // outline alone, so a bedroom's would count the column's floor: a sleeping room with a hole, or with something
        // standing in it, is sent with `floor_area_not_read` (GOD-14 C), so its floor area needs review (never a pass)
        // while its routes are walked round the hole as any room's
        List<P2>? plan = null;
        var areaNotRead = new List<string>();
        List<List<P2>> holes = [];
        HashSet<string> walls = [];
        HashSet<string>? stairsIn = null;
        HashSet<string>? thingsIn = null;
        Dictionary<string, string>? lowSlabs = null;
        var bounding = new HashSet<string>(StringComparer.Ordinal);
        if (rec.Boundary is not { } loops || loops.Count == 0)
            Out("floor", "Revit gives no boundary for this room");
        else if (loops.Any(l => l.Any(s => !s.IsLine)))
            Out("floor", "its boundary has a curved segment, which isn't read yet (never as its chord, which would count more or less floor than it has)");
        else
        {
            foreach (var s in loops.SelectMany(l => l).Where(s => s.Element is not null))
                bounding.Add(s.Element!);
            var cleaned = loops.Select(l => PlanGeometry.Clean(l.Select(s => t.Apply(s.Start)).Select(p => new P2(p.X, p.Y)).ToList())).ToList();
            if (cleaned.Any(c => c is null || !PlanGeometry.IsSimple(c)))
                Out("floor", "its boundary isn't a simple outline");
            else
            {
                // the outline is the loop with the largest area (Revit doesn't promise the outer loop comes first)
                var outer = cleaned.OrderByDescending(c => PlanGeometry.Area(c!)).First()!;
                var inner = cleaned.Where(c => !ReferenceEquals(c, outer)).Select(c => c!).ToList();
                if (RouteReader.HolesProblem(outer, inner) is { } holesWhy)
                    Out("floor", holesWhy);
                else
                {
                    (plan, holes) = (outer, inner);
                    if (inner.Count > 0 && sleeping is true)
                        areaNotRead.Add(inner.Count == 1 ? "a column or a chase inside it (a hole in its outline) isn't taken off its floor area yet"
                                                         : $"{inner.Count} columns or chases inside it (holes in its outline) aren't taken off its floor area yet");
                }
            }
        }
        if (plan is not null)
        {
            if (rec.Inside is not { } inside)
            {
                Out("floor", "what stands inside it couldn't be looked for");
                plan = null;
            }
            else if (inside.Where(e => InDesign(model, e) && !bounding.Contains(e.UniqueId) && !NotBuilding.Contains(e.BuiltInCategory)
                                       && !InBoundingWall(e, bounding)).ToList() is { Count: > 0 } standing)
            {
                // a wall standing in a room that isn't a sleeping room is sent with the floor, as an obstruction (the
                // route code then only loses floor: more cautious); so is a Revit stair, and the railings on it: a
                // room holding a stair is how a stair enclosure is drawn, and the stair is the room's own (an exit
                // enclosure's where a door marked an exit enters it; the measuring code finds which room each flight
                // stands in from its nosings). A wall or a stair standing in a sleeping room still leaves its floor out
                // (a wall may make it two bedrooms, a stair leads to a loft over it: neither read yet), and anything else
                // standing in any room leaves it out
                // what stands on its floor (shelving, a column, a range, any category CategoryRoles says stands on a
                // floor) is sent with the floor too, the route code walking round it, each one checked there by the same
                // tests whatever its category (Europa, 2026-12-02: shelving in three cold rooms left their floors out;
                // GOD-14: a range, Mechanical Equipment, was walked round by the route reader and dropped the floor here).
                // Something people may stand on (a slab, a ramp, a stair not a Revit stair's, ground: WalkedOn), the
                // building's own parts, or a category Gordium doesn't read still leaves the floor out: floor hidden under
                // it is floor whose most remote point would go unmeasured
                var stairElements = StairElements(model);
                // a slab 1/4 in or less above its floor is walked as the same floor (RaisedStep: Gordium's reading, said)
                var low = standing.GroupBy(e => e.UniqueId).Select(g => (Id: g.Key, Words: LowSlab(model, rec, g.First(), plan)))
                                  .Where(x => x.Words is not null).ToDictionary(x => x.Id, x => x.Words!, StringComparer.Ordinal);
                lowSlabs = low.Count > 0 ? low : null;
                standing = standing.Where(e => !low.ContainsKey(e.UniqueId)).ToList();
                // a low built-in drawn as a Floor (a shower seat, a plant shelf) with no top a person may stand on stands
                // in it as shelving does (GOD-14 B); a platform, a stage, a landing, a loft or a slab over the room is
                // floor people stand on, and still leaves the floor out
                string? together = null;
                var builtIns = BuiltIns(model, rec, standing.Where(e => e.BuiltInCategory == "OST_Floors").Select(e => e.UniqueId).Distinct(),
                                        standing.Where(e => CategoryRoles.Of(e.BuiltInCategory) is { Floor: FloorRole.Stands, Open: true }
                                                            && !stairElements.Contains(e.UniqueId))   // a stair's own railings: the stair's
                                                .GroupBy(e => e.UniqueId).Select(g => g.First()), plan, sleeping is true, out together);
                // a sleeping room (GOD-14 C): what stands in it is walked round as in any room, but an open-ended thing (a
                // generic model, a column) with a top a person may lie on, at any height, may be a bunk, a loft bed or a
                // sleeping platform: never walked round (SleepingTopProblem). A wall or a stair standing in it still
                // leaves its floor out
                var sleepTops = sleeping is not true ? new Dictionary<string, string>(StringComparer.Ordinal)
                    : standing.Where(e => CategoryRoles.Of(e.BuiltInCategory) is { Floor: FloorRole.Stands, Open: true })
                              .GroupBy(e => e.UniqueId).Select(g => (Id: g.Key, Why: SleepingTopProblem(model, rec, g.First(), plan)))
                              .Where(x => x.Why is not null).ToDictionary(x => x.Id, x => x.Why!, StringComparer.Ordinal);
                bool SleepingRefuses(NearbyElement e) => sleeping is true && (e.BuiltInCategory == "OST_Walls" || stairElements.Contains(e.UniqueId));
                bool Allowed(NearbyElement e) => (e.BuiltInCategory == "OST_Walls" || stairElements.Contains(e.UniqueId)
                                                  || CategoryRoles.Of(e.BuiltInCategory).Floor == FloorRole.Stands
                                                  || builtIns.Contains(e.UniqueId))
                                                 && !SleepingRefuses(e) && !sleepTops.ContainsKey(e.UniqueId);
                if (together is not null)
                {
                    Out("floor", together);                  // pieces a person may stand on, or a bed or loft, together (said first: a
                    plan = null;                             // Floor of them is no built-in either)
                }
                else if (!standing.All(Allowed))
                {
                    var walkedOn = standing.Where(e => !Allowed(e) && WalkedOn.Contains(e.BuiltInCategory) && !stairElements.Contains(e.UniqueId))
                        .GroupBy(e => e.UniqueId).Select(g => RaisedWords(model, rec, g.First(), plan)).Distinct().ToList();
                    var sleptOn = standing.Where(e => sleepTops.ContainsKey(e.UniqueId)).GroupBy(e => e.UniqueId)
                        .Select(g => $"{Named(g.First())}: {sleepTops[g.Key]}").Distinct().ToList();
                    Out("floor", walkedOn.Count > 0
                        ? "something people may stand on stands inside it above its floor: " + string.Join("; ", walkedOn) +
                          " (its floor isn't walked as this room's)"
                        : sleptOn.Count > 0
                        ? "something a person may sleep on stands in this sleeping room: " + string.Join("; ", sleptOn) +
                          " (a bunk, a loft bed or a sleeping platform isn't walked round)"
                        // only what leaves the floor out is named (the live eval: a kitchen named its range, walked round,
                        // beside the door that left it out)
                        : "something stands inside its outline without bounding it (" +
                          string.Join(", ", standing.Where(e => !Allowed(e)).Select(Named).Distinct()) +
                          "): it may be two rooms, or smaller than its outline");
                    plan = null;
                }
                else
                {
                    walls = standing.Where(e => e.BuiltInCategory == "OST_Walls").Select(e => e.UniqueId).ToHashSet(StringComparer.Ordinal);
                    var stairs = standing.Where(e => stairElements.Contains(e.UniqueId)).Select(e => e.UniqueId).ToHashSet(StringComparer.Ordinal);
                    stairsIn = stairs.Count > 0 ? stairs : null;
                    var things = standing.Where(e => e.BuiltInCategory != "OST_Walls" && !stairElements.Contains(e.UniqueId))
                        .Select(e => e.UniqueId).ToHashSet(StringComparer.Ordinal);
                    thingsIn = things.Count > 0 ? things : null;
                    // a column, a wardrobe drawn as a generic model, a shower seat drawn as a Floor: its footprint may not
                    // be floor area, and the house's floor area reads the outline alone (GOD-14 C)
                    if (sleeping is true && thingsIn is not null)
                        areaNotRead.Add("what stands on its floor (" + string.Join(", ", standing.Where(e => things.Contains(e.UniqueId)).Select(Named).Distinct()) +
                                        ") may not count as floor area, and how much of its floor does isn't measured yet");
                }
            }
        }
        // a loaded link reaching over the room: what's in it (a slab, a beam) isn't read yet
        if (plan is not null && records.Links.Where(l => l.Loaded && l.Box is not null && Reaches(model, l.Box!, plan))
                                    .Select(l => l.Name).ToList() is { Count: > 0 } over)
        {
            Out("floor", "linked model " + string.Join(", ", over.Select(n => $"\"{n}\"")) +
                         " reaches over this room, and what is in a link isn't read yet");
            Out("floor_elevation", "a linked model reaches over this room");
            Out("ceilings", "a linked model reaches over this room");
            room["floor_not_read"] = floorWhy;
            return;
        }
        if (plan is null)
        {
            Out("floor_elevation", "checked against the slab under the whole floor, which needs the floor's outline");
            Out("ceilings", "clipped to the floor's outline, which wasn't read");
            if (floorWhy is not null)
                room["floor_not_read"] = floorWhy;
            return;
        }
        room["floor"] = new JsonArray(plan.Select(p => (JsonNode)new JsonArray(p.X, p.Y)).ToArray());
        // a sleeping room's floor sent for its routes, its floor area not read from it (a hole, something standing in it)
        if (areaNotRead.Count > 0)
            room["floor_area_not_read"] = string.Join("; ", areaNotRead);
        plans[id] = new(plan, holes, null, bounding, rec, walls) { StandingStairs = stairsIn, StandingThings = thingsIn,
                                                                     LowSlabs = lowSlabs?.Keys.ToHashSet(StringComparer.Ordinal) };
        // a slab 1/4 in or less above its floor stands in it: walked as the same floor, Gordium's reading, said (RaisedStep)
        if (lowSlabs is not null)
            room["level_change_reading"] = string.Join("; ", lowSlabs.Values.Distinct());

        // the floor's elevation: its level and offset, checked against the slab top under the whole room
        if (rec.LevelElevation is not { } level || rec.BaseOffset is not { } offset)
        {
            Out("floor_elevation", "its level or base offset couldn't be read");
            Out("ceilings", "worked out above the floor's elevation, which couldn't be read");
            return;
        }
        var at = rec.Boundary![0][0].Start;
        var claimed = t.Apply(new Xyz(at.X, at.Y, level + offset)).Z;
        plans[id] = plans[id] with { Floor = claimed };
        var slab = SlabProblem(model, rec, plan, claimed, out var uncovered, out var voids, out var slope, out var unwalked,
                               out var stepped);
        // slab tops under it 1/4 in or less apart: walked as one floor, Gordium's reading said beside the slabs standing in it
        if (stepped is not null)
            room["level_change_reading"] = room["level_change_reading"] is JsonValue said ? said.GetValue<string>() + "; " + stepped : stepped;
        // a slab 1/4 in or less up standing in it: its floor's one elevation isn't confirmed either (a ceiling or a sill
        // measured from it could be off by the step)
        if (lowSlabs is not null && slab is null)
            slab = "a slab stands in it up to 1/4 in above its floor (walked as one floor, a change in level of 1/4 in or less), " +
                   "so its floor's one elevation isn't confirmed";
        // a floor sloped 1:20 or less, sent so the route code never reads a route over it shorter than it is (it measures
        // in plan; the slope lengthens it by up to 0.125%)
        if (slope > 0)
            room["floor_slope"] = slope;
        plans[id] = plans[id] with { Unconfirmed = uncovered, SlabWhy = unwalked };
        if (slab is not null)
            Out("floor_elevation", slab);
        else
        {
            room["floor_elevation"] = claimed;
            plans[id] = plans[id] with { FloorConfirmed = true, Voids = voids is { Count: > 0 } ? voids : null };
        }

        // a stair standing in it, or an opening in its floor a stair passes through: what is over the floor is the
        // stair's own flights and landings, never its ceiling (a ceiling height read off a flight's underside, or
        // over an opening, would be no room's), so the ceilings are left out
        if (stairsIn is not null || plans[id].Voids is { Count: > 0 })
        {
            Out("ceilings", stairsIn is not null
                ? "a stair stands in it: its flights and landings over the floor aren't read as the room's ceiling"
                : "a stair passes through an opening in its floor: what is over the opening isn't read as the room's ceiling");
            return;
        }
        // shelving, a column standing on its floor: its shelves' undersides would read as a ceiling inches over the floor
        // (a false fail), and leaving it out could miss a low part of it over the floor (a false pass): left out
        if (thingsIn is not null)
        {
            Out("ceilings", "something stands on its floor (shelving, a column): its undersides aren't read as the room's ceiling");
            return;
        }
        if (Ceilings(model, rec, plan, claimed, bounding, out var why) is { } pieces)
            room["ceilings"] = pieces;
        else
            Out("ceilings", why!);
    }

    /// <summary>What the architect reads about a slab (or anything people stand on) standing inside a room above its floor:
    /// how high it stands (its highest top over the room, from the floor its level and offset give), and what to fix: one
    /// covering the whole room is likely the room's own floor ("set the Room's Base Offset"), one covering part of it a
    /// step or a platform. Its name alone where its height can't be read.</summary>
    internal static string RaisedWords(RevitModel model, RoomRecord rec, NearbyElement e, List<P2> plan)
    {
        if (e.BuiltInCategory is "OST_Stairs" or "OST_StairsRuns" or "OST_StairsLandings" or "OST_StairsSupports" or "OST_Ramps")
            return $"{Named(e)}, a stair or ramp Gordium doesn't read as one (a stair neither made of components nor read as sketched, or one not in the design checked)";
        if (Raised(model, rec, e, plan) is not { } got)
            return $"{Named(e)} (how high isn't read): is it a step or a platform?";
        var (high, covered, roomArea) = got;
        return covered >= roomArea * (1 - 1e-6)
            ? $"{Named(e)} covers the whole room {ClearStamp.Inches(high)} above the floor its level and offset give: if it is this room's floor, set the Room's Base Offset to it"
            : $"a slab stands {ClearStamp.Inches(high)} above this room's floor ({Named(e)}): is it a step or a platform?";
    }

    /// <summary>How high a slab standing in a room rises over its floor (its highest top over the room, from the floor its
    /// level and offset give, ft), how much of the room its tops cover, and the room's area; null where that isn't read:
    /// its faces or the floor's level aren't, no flat top of it is over the room, or a curved face of it is (whose top
    /// its points' highest may miss).</summary>
    internal static (double High, double Covered, double RoomArea)? Raised(RevitModel model, RoomRecord rec, NearbyElement e, List<P2> plan)
    {
        var over = rec.Over?.FirstOrDefault(x => x.UniqueId == e.UniqueId && x.Faces is { Count: > 0 });
        if (over is null || rec.LevelElevation is not { } level || rec.BaseOffset is not { } offset || rec.Boundary is not { Count: > 0 } b || b[0].Count == 0)
            return null;
        var at = b[0][0].Start;
        var floor = model.InternalToShared.Apply(new Xyz(at.X, at.Y, level + offset)).Z;
        var origin = plan[0];
        var room = PlanGeometry.Local(plan, origin);
        var roomArea = PlanGeometry.Area(room);
        double high = double.NegativeInfinity, covered = 0;
        foreach (var f in over.Faces!)
        {
            var pts = Shared(model, f.Points);
            if (pts.Count == 0)
                continue;
            if (!f.Planar)
            {
                if (PlanBoxesOverlap(pts, plan))
                    return null;                             // a curved face over the room: its top isn't read exactly
                continue;
            }
            if (Turned(model, f.Normal).Z <= 1e-9)
                continue;                                    // a side or an underside
            if (PlanGeometry.Over(room, PlanLoops(model, f, origin)) is not { } on || on.Sum(PlanGeometry.Area) <= roomArea * 1e-9)
                continue;
            high = Math.Max(high, pts.Max(p => p.Z) - floor);
            covered = Math.Max(covered, on.Sum(PlanGeometry.Area));
        }
        return double.IsNegativeInfinity(high) ? null : (high, covered, roomArea);
    }

    /// <summary>The Floor elements standing in a room walked round as low built-ins (<see cref="BuiltInProblem"/>), judged
    /// together with every open-ended thing standing there (#505 review rounds 1 and 2: a platform drawn as two Floor
    /// strips, as riser tiers one Floor each, or as a Floor beside a generic model, passed piece by piece, the surface
    /// they make together taken out of the floor walked). Gordium's reading: pieces whose tops come nearer each other
    /// than 24 in (<see cref="RouteReader.Stand"/>, the width the route reader's own rule fills a slot or a hole
    /// narrower than: one top with a slot under 24 in is one surface, so two tops that far apart are too) are one
    /// surface, at any heights (tiers are steps), through any chain, measured between their tops' plan boxes (nearer
    /// than the tops themselves: the cautious side). A group of two or more whose tops together span 24 in or more both
    /// ways (by their plan box) is floor a person may stand on: none of its Floors is a built-in, and, where an
    /// open-ended thing is among them, <paramref name="together"/> says so (the room's floor left out). A Floor's tops count at any height (its top is
    /// a walking surface by what it is); an open-ended thing's (a generic model, a column) its open tops 4 ft or less
    /// above the floor, as the route reader's platform test reads them: its flat tops (<see cref="RouteReader.OpenTops"/>)
    /// and its curved ones by their hulls (<see cref="RouteReader.CurvedTops"/>), each less what a flat face of it
    /// covers (a shelf or a round rod under shelving's own board is none, nor a tall shelf's top), never a Revit stair's own railings (the stair's,
    /// walked round with it), and a closed category's (casework, furniture) never: a furnishing's top, as #497 reads it.
    /// A <paramref name="sleeping"/> room runs this same test, never laxer, and on top of it <see cref="BedroomBuiltIns"/>
    /// (tops at any height, covered or not, at one level and under 24 in apart, 24 in or more across both ways
    /// together: may be a bed or a loft): either refusing refuses (#508 review rounds 4 to 7).</summary>
    internal static HashSet<string> BuiltIns(RevitModel model, RoomRecord rec, IEnumerable<string> floors, IEnumerable<NearbyElement> open,
                                             List<P2> plan, bool sleeping, out string? together)
    {
        var kept = StandingBuiltIns(model, rec, floors, open, plan, out together);
        if (sleeping)
        {
            kept.IntersectWith(BedroomBuiltIns(model, rec, floors, open, plan, out var lie));
            together ??= lie;
        }
        return kept;
    }

    /// <summary><see cref="BuiltIns"/>' joined standing test, run in every room, a sleeping room too.</summary>
    private static HashSet<string> StandingBuiltIns(RevitModel model, RoomRecord rec, IEnumerable<string> floors, IEnumerable<NearbyElement> open,
                                                    List<P2> plan, out string? together)
    {
        together = null;
        var pieces = new List<(string Id, string Name, bool Floor, double X0, double X1, double Y0, double Y1)>();
        foreach (var id in floors)
            if (BuiltInProblem(model, rec, id, plan, out var tops) is null)
                pieces.Add((id, Named(rec.Over!.First(x => x.UniqueId == id)), true, tops.Min(p => p.X), tops.Max(p => p.X), tops.Min(p => p.Y), tops.Max(p => p.Y)));
        foreach (var e in open)
        {
            var tops = OpenTops(model, rec, e.UniqueId, plan);   // the open tops the route reader's platform test reads
            if (tops.Count > 0)
                pieces.Add((e.UniqueId, Named(e), false, tops.Min(p => p.X), tops.Max(p => p.X), tops.Min(p => p.Y), tops.Max(p => p.Y)));
        }
        var group = Enumerable.Range(0, pieces.Count).ToArray();
        int Root(int i) => group[i] == i ? i : group[i] = Root(group[i]);
        static double Gap(double a0, double a1, double b0, double b1) => Math.Max(0, Math.Max(a0 - b1, b0 - a1));
        for (var i = 0; i < pieces.Count; i++)
            for (var j = i + 1; j < pieces.Count; j++)
                if (Math.Sqrt(Math.Pow(Gap(pieces[i].X0, pieces[i].X1, pieces[j].X0, pieces[j].X1), 2)
                              + Math.Pow(Gap(pieces[i].Y0, pieces[i].Y1, pieces[j].Y0, pieces[j].Y1), 2)) < RouteReader.Stand - 1e-9)
                    group[Root(i)] = Root(j);
        var kept = new HashSet<string>(StringComparer.Ordinal);
        foreach (var g in Enumerable.Range(0, pieces.Count).GroupBy(Root))
        {
            var all = g.Select(i => pieces[i]).ToList();
            if (all.Count > 1 && all.Max(x => x.X1) - all.Min(x => x.X0) >= RouteReader.Stand - 1e-9
                && all.Max(x => x.Y1) - all.Min(x => x.Y0) >= RouteReader.Stand - 1e-9)
            {
                if (all.Any(x => !x.Floor))                  // Floors alone: each said as a raised slab (RaisedWords)
                    together ??= "what stands inside it makes together a surface a person may stand on (" +
                          string.Join(", ", all.Select(x => x.Name).Distinct()) + ": tops under 24 in apart, 24 in or more " +
                          "across both ways together), so its floor isn't walked as this room's";
                continue;
            }
            kept.UnionWith(all.Where(x => x.Floor).Select(x => x.Id));
        }
        return kept;
    }

    /// <summary>How near in height two tops in a sleeping room are grouped as one deck, ft: 3 in, Gordium's reading (#508
    /// review round 3: a deck drawn as strips is one level; a mattress's sag or a strip's thickness
    /// drawn a little off is within it; a wardrobe's top 7 ft up and a column's at the ceiling beside it aren't).</summary>
    internal const double SameLevel = 3.0 / 12;

    /// <summary>The sleeping room's bed test, run on top of <see cref="StandingBuiltIns"/> (GOD-14 C, #508 review rounds 2
    /// to 7): the Floors it doesn't refuse. Every top of the room's Floors (as <see cref="BuiltInProblem"/> reads them)
    /// and of its open-ended things (<see cref="TopFaces"/>: at any height and whether or not the same element covers
    /// them, as <see cref="SleepingTopProblem"/> reads one alone: a loft bed 5 ft up, a lower bunk under the upper one)
    /// is a piece. Two pieces are grouped when their heights come within <see cref="SameLevel"/> of each other and they
    /// come nearer each other in plan than 24 in (<see cref="RouteReader.Stand"/>), through any chain. A group of two
    /// elements or more whose pieces span 24 in or more both ways together, by their plan box, may be a bed or a loft
    /// drawn in parts (strips touching, apart or splayed, a bunk drawn as halves); Gordium can't tell from the model, so
    /// the floor is left out and a person checks it. Never a pass for a deck split into parts at one level (within 3 in):
    /// every arrangement a person may lie on spans 24 in both ways. The 3 in level tolerance is Gordium's reading: a bed's
    /// top is flat, so parts more than 3 in apart in height aren't one surface a person lies on. The cost, accepted: generic-model wardrobes at one height in an L (or a column as tall as
    /// a wardrobe in front of it) need review too; tops at other heights (a wardrobe beside a column to the ceiling)
    /// aren't grouped, and furniture and casework, the usual wardrobes, aren't read here at all (a furnishing's top, as
    /// #497 reads it). None of such a group's Floors is kept, and <paramref name="together"/> says so where an open-ended
    /// thing is among them.</summary>
    private static HashSet<string> BedroomBuiltIns(RevitModel model, RoomRecord rec, IEnumerable<string> floors, IEnumerable<NearbyElement> open,
                                                   List<P2> plan, out string? together)
    {
        together = null;
        var units = new List<(string Id, string Name, bool Floor, TopFace Top, double X0, double X1, double Y0, double Y1)>();
        void Add(string id, string name, bool floor, IReadOnlyList<SurfaceRecord> faces, bool curvedByTriangles)
        {
            if (TopFaces(model, faces, plan, curvedByTriangles, out var tops) is not null)
                return;                                      // one not read refuses by itself (BuiltInProblem, SleepingTopProblem)
            foreach (var t in tops)
            {
                var all = t.Pieces.SelectMany(q => q).ToList();
                units.Add((id, name, floor, t, all.Min(p => p.X), all.Max(p => p.X), all.Min(p => p.Y), all.Max(p => p.Y)));
            }
        }
        foreach (var id in floors)
            if (BuiltInProblem(model, rec, id, plan, out _) is null && rec.Over!.First(x => x.UniqueId == id) is { Faces: { } faces } over)
                Add(id, Named(over), true, faces, curvedByTriangles: false);
        foreach (var e in open)
            if (rec.Over?.FirstOrDefault(x => x.UniqueId == e.UniqueId) is { GeometryFailed: false, Faces: { Count: > 0 } faces })
                Add(e.UniqueId, Named(e), false, faces, curvedByTriangles: true);
        var group = Enumerable.Range(0, units.Count).ToArray();
        int Root(int i) => group[i] == i ? i : group[i] = Root(group[i]);
        static double Gap(double a0, double a1, double b0, double b1) => Math.Max(0, Math.Max(a0 - b1, b0 - a1));
        for (var i = 0; i < units.Count; i++)
            for (var j = i + 1; j < units.Count; j++)
                if (Gap(units[i].Top.Lo, units[i].Top.Hi, units[j].Top.Lo, units[j].Top.Hi) <= SameLevel + 1e-9
                    && Math.Sqrt(Math.Pow(Gap(units[i].X0, units[i].X1, units[j].X0, units[j].X1), 2)
                                 + Math.Pow(Gap(units[i].Y0, units[i].Y1, units[j].Y0, units[j].Y1), 2)) < RouteReader.Stand - 1e-9
                    && Distance(units[i].Top.Pieces, units[j].Top.Pieces) < RouteReader.Stand - 1e-9)
                    group[Root(i)] = Root(j);
        var refused = new HashSet<string>(StringComparer.Ordinal);
        foreach (var g in Enumerable.Range(0, units.Count).GroupBy(Root))
        {
            var all = g.Select(i => units[i]).ToList();
            if (all.Select(x => x.Id).Distinct().Count() < 2)
                continue;                                    // one element alone: SleepingTopProblem's (by its plan box)
            if (all.Max(x => x.X1) - all.Min(x => x.X0) < RouteReader.Stand - 1e-9 || all.Max(x => x.Y1) - all.Min(x => x.Y0) < RouteReader.Stand - 1e-9)
                continue;
            refused.UnionWith(all.Select(x => x.Id));
            if (all.Any(x => !x.Floor))                      // Floors alone: each said as a raised slab (RaisedWords)
                together ??= "what stands in this sleeping room may together be a bed or a loft (" +
                             string.Join(", ", all.Select(x => x.Name).Distinct()) + ": tops within 3 in of one height, under 24 in apart, " +
                             "24 in or more across both ways together); Gordium can't tell from the model, so a person checks it, and its floor isn't walked as this room's";
        }
        return [.. floors.Where(id => !refused.Contains(id) && BuiltInProblem(model, rec, id, plan, out _) is null)];
    }

    /// <summary>The least plan distance between two sets of convex pieces, ft (0 where they touch or overlap).</summary>
    private static double Distance(IReadOnlyList<List<P2>> a, IReadOnlyList<List<P2>> b)
    {
        var best = double.PositiveInfinity;
        foreach (var p in a)
            foreach (var q in b)
            {
                if (p.Any(v => InConvex(v, q)) || q.Any(v => InConvex(v, p)))
                    return 0;
                for (var i = 0; i < p.Count; i++)
                    for (var j = 0; j < q.Count; j++)
                        best = Math.Min(best, SegmentDistance(p[i], p[(i + 1) % p.Count], q[j], q[(j + 1) % q.Count]));
            }
        return best;
    }

    private static bool InConvex(P2 v, List<P2> poly)
    {
        int sign = 0;
        for (var i = 0; i < poly.Count; i++)
        {
            var cr = P2.Cross(poly[(i + 1) % poly.Count] - poly[i], v - poly[i]);
            if (Math.Abs(cr) < 1e-12)
                continue;
            var sg = Math.Sign(cr);
            if (sign != 0 && sg != sign)
                return false;
            sign = sg;
        }
        return true;
    }

    private static double SegmentDistance(P2 a, P2 b, P2 c, P2 d)
    {
        double d1 = P2.Cross(b - a, c - a), d2 = P2.Cross(b - a, d - a), d3 = P2.Cross(d - c, a - c), d4 = P2.Cross(d - c, b - c);
        if (((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0)))
            return 0;
        static double ToSegment(P2 p, P2 a, P2 b)
        {
            var ab = b - a;
            var len = ab.X * ab.X + ab.Y * ab.Y;
            var t = len <= 0 ? 0 : Math.Clamp(((p.X - a.X) * ab.X + (p.Y - a.Y) * ab.Y) / len, 0, 1);
            return Math.Sqrt(Math.Pow(p.X - a.X - t * ab.X, 2) + Math.Pow(p.Y - a.Y - t * ab.Y, 2));
        }
        return Math.Min(Math.Min(ToSegment(a, c, d), ToSegment(b, c, d)), Math.Min(ToSegment(c, a, b), ToSegment(d, a, b)));
    }

    /// <summary>The plan points of an element's open tops over a room (local plan from the room's first corner): what of
    /// its flat tops 4 ft up or less nothing of it covers (<see cref="RouteReader.OpenTops"/>, as the route reader's
    /// platform test reads them: a shelf under shelving's own top is no top: #505 review round 3, Europa's cold-room
    /// shelving), and its low curved tops by their hulls less what a flat face of it covers (<see cref="RouteReader.CurvedTops"/>,
    /// as that test reads them: review round 4, a curved-top generic model beside a Floor strip was walked round; round 5,
    /// wire shelving's rods under its boards were joined).
    /// Empty where none is, or its geometry, its cut to the band or the floor's elevation isn't read (the route reader
    /// refuses those).</summary>
    private static List<P2> OpenTops(RevitModel model, RoomRecord rec, string id, List<P2> plan)
    {
        var e = rec.Over?.FirstOrDefault(x => x.UniqueId == id);
        if (e is null || e.GeometryFailed || e.BandFailed || e.Banded is not { Count: > 0 }
            || rec.LevelElevation is not { } level || rec.BaseOffset is not { } offset || rec.Boundary is not { Count: > 0 } b || b[0].Count == 0)
            return [];
        var at = b[0][0].Start;
        var floor = model.InternalToShared.Apply(new Xyz(at.X, at.Y, level + offset)).Z;
        var origin = plan[0];
        var room = PlanGeometry.Local(plan, origin);
        return [.. RouteReader.OpenTops(model, e, floor, room, origin, out _, out _) ?? [], .. RouteReader.CurvedTops(model, e, floor, room, origin)];
    }

    /// <summary>Why a Floor element Revit's solid test found standing in a room isn't a low built-in walked round (a shower
    /// seat, a plant shelf drawn as a Floor: GOD-14 B), null when it is: something of it within 80 in of the floor
    /// (its geometry and its cut to the band read), every top of it over the room flat and, all of them together by
    /// their plan box (larger than any one: the cautious side), under 24 in across one way at least, at any height (a
    /// Floor's top is a walking surface by what it is: a platform, a stage, a landing, a loft, the room's own floor
    /// drawn over it), and none of the open-ended standing tests failing (<see cref="RouteReader.StandingProblem"/>: a
    /// top a person may stand on, a deck over floor it doesn't stand on). One standing off the floor is walked round as
    /// any hung thing is (the route reader measures what of it is over bare floor both ways).</summary>
    internal static string? BuiltInProblem(RevitModel model, RoomRecord rec, string id, List<P2> plan, out List<P2> tops)
    {
        tops = [];
        var e = rec.Over?.FirstOrDefault(x => x.UniqueId == id);
        if (e is null || e.GeometryFailed || e.Faces is not { Count: > 0 } faces || e.BandFailed || e.OpenShells > 0)
            return "its geometry isn't read";
        if (e.Banded is not { Count: > 0 })
            return $"nothing of it is within {RouteReader.Headroom * 12:0} in of the floor";
        if (rec.LevelElevation is not { } level || rec.BaseOffset is not { } offset || rec.Boundary is not { Count: > 0 } b || b[0].Count == 0)
            return "the floor's elevation isn't read";
        var at = b[0][0].Start;
        var floor = model.InternalToShared.Apply(new Xyz(at.X, at.Y, level + offset)).Z;
        var origin = plan[0];
        var room = PlanGeometry.Local(plan, origin);
        if (TopsOver(model, faces, plan, curvedByTriangles: false, out tops) is { } why)
            return why;
        if (tops.Count == 0)
            return "no top of it is over the room";
        if (tops.Max(p => p.X) - tops.Min(p => p.X) >= RouteReader.Stand - 1e-9 && tops.Max(p => p.Y) - tops.Min(p => p.Y) >= RouteReader.Stand - 1e-9)
            return "its tops span 24 in or more both ways: floor a person may stand on";
        return RouteReader.StandingProblem(model, e, floor, room, origin);
    }

    /// <summary>Why an open-ended thing standing in a sleeping room (a generic model, a column: <see cref="CategoryRole.Open"/>)
    /// may be something a person sleeps on, so isn't walked round (GOD-14 C), null when it isn't: its geometry read, and
    /// its tops over the room, at any height (a loft bed's or a top bunk's deck may be 5 ft up, over its own posts or a
    /// solid box, which the standing tests' 4 ft platform test doesn't see), under 24 in across one way at least, all of
    /// them together by their plan box (larger than any one: the cautious side). A flat face facing up is a top; a curved
    /// face is one too unless every triangle of it stands upright (a round column's side), and with no triangles to
    /// tell, a curved face over the room refuses. A wardrobe 22 in deep, a column or a shelf is walked round; a bunk, a
    /// loft bed or a sleeping platform drawn as a generic model refuses the floor, never walked round.</summary>
    internal static string? SleepingTopProblem(RevitModel model, RoomRecord rec, NearbyElement e, List<P2> plan)
    {
        var over = rec.Over?.FirstOrDefault(x => x.UniqueId == e.UniqueId);
        if (over is null || over.GeometryFailed || over.Faces is not { Count: > 0 } faces)
            return "its geometry isn't read, so whether a person may sleep on it isn't known";
        if (TopsOver(model, faces, plan, curvedByTriangles: true, out var tops) is { } why)
            return why + ", so whether a person may sleep on it isn't known";
        if (tops.Count > 0 && tops.Max(p => p.X) - tops.Min(p => p.X) >= RouteReader.Stand - 1e-9
                           && tops.Max(p => p.Y) - tops.Min(p => p.Y) >= RouteReader.Stand - 1e-9)
            return "its tops span 24 in or more both ways, a top a person may lie on";
        return null;
    }

    /// <summary>The plan points of an element's tops over a room (local plan from the room's first point), for the built-in
    /// and the sleeping-room tests' 24 in spans; null when read, else why not. Each flat face facing up counts by its part
    /// over the room, its arcs read by the points the add-in sends along them (round a bulging arc, never inside it: #508
    /// review round 1, a 30 in loft bed with a curved front read 20 in by its chords); a flat top over the room with a
    /// curve not read exactly (an ellipse, a spline, an arc sent with no points along it) refuses. A curved face over the
    /// room refuses, or, with <paramref name="curvedByTriangles"/>, counts by its triangles that don't stand upright (a
    /// round column's side adds nothing), refusing where it has no triangles.</summary>
    internal static string? TopsOver(RevitModel model, IReadOnlyList<SurfaceRecord> faces, List<P2> plan, bool curvedByTriangles, out List<P2> tops)
    {
        var why = TopFaces(model, faces, plan, curvedByTriangles, out var parts);
        tops = [.. parts.SelectMany(t => t.Pieces).SelectMany(q => q)];
        return why;
    }

    /// <summary>One top of an element over a room (<see cref="TopFaces"/>): its lowest and highest points (shared
    /// coordinates, ft) and its part over the room as convex pieces (local plan from the room's first point; a curved
    /// face's, its triangles that don't stand upright).</summary>
    internal readonly record struct TopFace(double Lo, double Hi, List<List<P2>> Pieces);

    /// <summary><see cref="TopsOver"/>, each top face kept apart with its height, for the sleeping room's joined
    /// test (<see cref="BedroomBuiltIns"/>).</summary>
    internal static string? TopFaces(RevitModel model, IReadOnlyList<SurfaceRecord> faces, List<P2> plan, bool curvedByTriangles, out List<TopFace> tops)
    {
        tops = [];
        var origin = plan[0];
        var room = PlanGeometry.Local(plan, origin);
        foreach (var f in faces)
        {
            var pts = Shared(model, f.Points);
            if (pts.Count == 0)
                continue;
            if (!f.Planar)
            {
                if (curvedByTriangles && f.Triangles is { Count: > 0 } tris)
                {
                    var lying = tris.Where(t => !RouteReader.Upright(t)).Select(t => Shared(model, t)).ToList();
                    if (PlanBoxesOverlap(lying.SelectMany(t => t), plan))
                        tops.Add(new TopFace(lying.Min(t => t.Min(q => q.Z)), lying.Max(t => t.Max(q => q.Z)),
                                             [.. lying.Select(t => t.Select(q => new P2(q.X - origin.X, q.Y - origin.Y)).ToList())]));
                }
                else if (PlanBoxesOverlap(pts, plan))
                    return "a curved face of it is over the room";
                continue;
            }
            if (Turned(model, f.Normal).Z <= 1e-9)
                continue;                                    // a side or an underside
            if (f.Loops.Any(l => l.Any(c => !c.IsLine && c.Along is not { Count: > 0 })))
            {
                if (PlanBoxesOverlap(pts, plan))
                    return "a top of it isn't read exactly (a curved edge with no points along it)";
                continue;
            }
            var loops = f.Loops.Select(l => l.SelectMany(c => c.IsLine ? [c.Start] : c.Along!.Prepend(c.Start))
                                              .Select(model.InternalToShared.Apply).Select(q => new P2(q.X - origin.X, q.Y - origin.Y)).ToList())
                               .OrderByDescending(l => PlanGeometry.Area(l)).ToList();
            if (PlanGeometry.Over(room, loops) is not { } on)
                return "a top of it isn't a simple outline";
            var pieces = on.Where(q => PlanGeometry.Area(q) > 1e-9).ToList();
            if (pieces.Count > 0)
                tops.Add(new TopFace(pts.Min(q => q.Z), pts.Max(q => q.Z), pieces));
        }
        return null;
    }

    /// <summary>A slab (a floor or a foundation slab) standing in a room whose highest top over it is at most
    /// <see cref="RaisedStep"/> above its floor: walked as the same floor, Gordium's reading (the words say how high);
    /// null for anything else.</summary>
    internal static string? LowSlab(RevitModel model, RoomRecord rec, NearbyElement e, List<P2> plan) =>
        e.BuiltInCategory is "OST_Floors" or "OST_StructuralFoundation" && Raised(model, rec, e, plan) is { } got
        && got.High <= RaisedStep + 1e-9
            ? $"{Named(e)} stands {ClearStamp.Inches(Math.Max(got.High, 0))} above its floor"
            : null;

    /// <summary>A window or door in one of the walls bounding the room: part of that boundary, so neither something
    /// standing inside the room nor a ceiling over it (its trim may reach into the room). Only windows and doors:
    /// anything else a bounding wall hosts (a wall-hosted bulkhead, a shelf, a soffit) is read like any other element
    /// (review round 1: a wall-hosted Generic Model 6.5 ft up was never a ceiling).</summary>
    internal static bool InBoundingWall(NearbyElement e, HashSet<string> bounding) =>
        e.BuiltInCategory is "OST_Windows" or "OST_Doors" && e.Host is { } h && bounding.Contains(h);

    /// <summary>In the design checked (the outside reader's one rule, as the stairs' and guards' surroundings): an
    /// element demolished by the phase checked, or in a design option that isn't the one checked of its set (a secondary
    /// option's wall, roof or floor: Revit's collectors give every option's), isn't in, under or over the room.</summary>
    internal static bool InDesign(RevitModel model, NearbyElement e) => SiteReader.InDesignChecked(model, e.PhaseDemolished, e.DesignOption);

    internal static string Named(NearbyElement e) =>
        string.IsNullOrWhiteSpace(e.Name) ? e.BuiltInCategory.Replace("OST_", "") : $"{e.BuiltInCategory.Replace("OST_", "")} \"{e.Name}\"";

    private static bool Reaches(RevitModel model, RevitBox box, List<P2> plan)
    {
        var b = Box3.Turned(box.Min, box.Max, box.Transform is { } own ? model.InternalToShared.After(own) : model.InternalToShared);
        double x0 = plan.Min(p => p.X), x1 = plan.Max(p => p.X), y0 = plan.Min(p => p.Y), y1 = plan.Max(p => p.Y);
        return b.Min.X < x1 && b.Max.X > x0 && b.Min.Y < y1 && b.Max.Y > y0;
    }

    internal static List<Xyz> Shared(RevitModel model, IEnumerable<Xyz> points) => points.Select(model.InternalToShared.Apply).ToList();

    internal static Xyz Turned(RevitModel model, Xyz v)
    {
        var t = model.InternalToShared;
        return v.X * t.BasisX + v.Y * t.BasisY + v.Z * t.BasisZ;
    }

    private static bool PlanBoxesOverlap(IEnumerable<Xyz> points, List<P2> plan)
    {
        var pts = points.ToList();
        if (pts.Count == 0)
            return false;
        double x0 = plan.Min(p => p.X), x1 = plan.Max(p => p.X), y0 = plan.Min(p => p.Y), y1 = plan.Max(p => p.Y);
        return pts.Min(p => p.X) < x1 && pts.Max(p => p.X) > x0 && pts.Min(p => p.Y) < y1 && pts.Max(p => p.Y) > y0;
    }

    /// <summary>A face's loops in plan, in shared coordinates, moved by <paramref name="origin"/>; the outer loop
    /// (the largest) first.</summary>
    private static List<List<P2>> PlanLoops(RevitModel model, SurfaceRecord f, P2 origin) =>
        f.Loops.Select(l => l.Select(c => model.InternalToShared.Apply(c.Start)).Select(p => new P2(p.X - origin.X, p.Y - origin.Y)).ToList())
               .OrderByDescending(l => PlanGeometry.Area(l)).ToList();

    /// <summary>Why the floor elevation can't be confirmed by the slab under the whole room (null when it is): no slab
    /// top found within a foot of it, tops at different heights, a sloped or curved top, one that doesn't cover the
    /// whole room but for stairwells (<see cref="Stairwells"/>, then given in <paramref name="voids"/>), or one more than
    /// 1/16 in from it (design note, section 4: a cross-check that can't be made counts as a failed one).
    /// <paramref name="uncovered"/>: the parts of the outline no top found within a foot of the floor covers (convex
    /// pieces, shared plan points): an opening in the floor the escape routes mustn't walk over (a stairwell's, sent
    /// as an obstruction too, is walked by no route already), or a floor not read; the whole outline when the tops
    /// there can't be read.</summary>
    private static string? SlabProblem(RevitModel model, RoomRecord rec, List<P2> plan, double claimed,
                                       out List<List<P2>> uncovered, out List<List<P2>>? voids, out double slope, out string? unwalked,
                                       out string? stepped)
    {
        var why = SlabCheck(model, rec, plan, claimed, out uncovered, out voids, out slope, out var refused, out stepped);
        // why some of the floor isn't walked, in its own words (review round 2 of #418: a room with part of its floor on
        // no slab was told of its gentle slope, or of its slab's height): the refusal's where the whole floor is refused,
        // else that part of it is on no slab
        var left = uncovered.Sum(PlanGeometry.Area);
        unwalked = refused ? why
            : left > PlanGeometry.Area(plan) * 1e-9
                ? string.Format(CultureInfo.InvariantCulture, "no slab top was found under part of its floor ({0:0.##} sq ft: an opening, or a floor not drawn)", left)
                : null;
        return why;
    }

    private static string? SlabCheck(RevitModel model, RoomRecord rec, List<P2> plan, double claimed,
                                     out List<List<P2>> uncovered, out List<List<P2>>? voids, out double slope, out bool refused,
                                     out string? stepped)
    {
        stepped = null;
        refused = true;
        uncovered = [plan];
        voids = null;
        slope = 0;
        if (rec.Under is not { } under)
            return "the slab under it couldn't be looked for";
        var origin = plan[0];
        var room = PlanGeometry.Local(plan, origin);
        var roomArea = PlanGeometry.Area(room);
        var found = new List<Top>();
        foreach (var e in under.Where(e => InDesign(model, e)))
        {
            if (e.GeometryFailed || e.Faces is null)
                return $"the geometry of {Named(e)} under it couldn't be read";
            foreach (var f in e.Faces)
            {
                var pts = Shared(model, f.Points);
                if (pts.Count == 0 || pts.Max(p => p.Z) < claimed - SlabBand || pts.Min(p => p.Z) > claimed + SlabBand)
                    continue;
                if (!f.Planar)
                {
                    if (PlanBoxesOverlap(pts, plan))
                        return $"a curved face of {Named(e)} is under it";
                    continue;
                }
                var n = Turned(model, f.Normal);
                if (n.Z <= 1e-9)
                    continue;                                   // a side or an underside
                var loops = PlanLoops(model, f, origin);
                if (PlanGeometry.Over(room, loops) is not { } on)   // every region
                    return $"a top face of {Named(e)} under it isn't a simple outline";
                if (on.Sum(PlanGeometry.Area) <= roomArea * 1e-9)
                    continue;
                if (f.Loops.Any(l => l.Any(c => !c.IsLine)))
                    return $"the top of {Named(e)} under it has a curved edge, which isn't read exactly";
                var s = pts.Max(p => p.Z) - pts.Min(p => p.Z) > Sixteenth ? Math.Sqrt(n.X * n.X + n.Y * n.Y) / n.Z : 0;
                // a sloped top: a walking surface where its slope is 1:20 or less (steeper is a ramp, BCNYS 1012.1, never
                // read as floor here); its floor's one elevation is never confirmed
                if (s > WalkingSlope + 1e-9)
                    return $"the top of {Named(e)} under it slopes {SlopeWords(s)}, steeper than 1:20: a ramp (BCNYS 1012.1), " +
                           "which isn't read as floor yet";
                found.Add(new Top(pts.Min(p => p.Z), pts.Max(p => p.Z), pts.Average(p => p.Z), s, loops, on, n,
                                  pts.Select(p => (new P2(p.X - origin.X, p.Y - origin.Y), p.Z)).ToList(), Named(e)));
            }
        }
        // what every top found covers together (several slabs under one room are one floor where they meet: Europa's
        // dining room), a gentle slope's too: the rest is floor on no slab, sent so (never walked)
        if (Uncovered(room, found.Select(x => x.Loops).ToList(), origin) is not { } pieces)
            return "the slab tops under it can't be cut to its outline exactly";
        uncovered = UncoveredPieces(pieces);
        refused = false;
        var left = uncovered.Sum(PlanGeometry.Area);
        if (found.Count == 0)
        {
            refused = true;
            return "no floor slab is drawn under it (no slab top within a foot of its floor)";
        }
        // only what of each top can be seen from above is floor: a footing under the slab, a structural slab under a
        // finish floor, wholly under a higher top where they overlap, is hidden there (review round 1 of this PR: such a
        // footing read as a step)
        var exposed = found.Where(t => Seen(t, found, roomArea)).ToList();
        var level = exposed.Where(t => t.Slope == 0).ToList();
        var sloped = exposed.Where(t => t.Slope > 0).ToList();
        if (sloped.Count > 0 && level.Count > 0)
        {
            // a sloped top beside a level one: where they meet may be a step (BCNYS 1003.5), which no route crosses
            // unremarked: the whole floor left out of the routes (its room needs review)
            (uncovered, refused) = ([plan], true);
            return $"the slab tops under it are a sloped one ({sloped[0].By}) and a level one ({level[0].By}): where they meet may be a " +
                   "step (BCNYS 1003.5), so its floor isn't walked";
        }
        if (sloped.Count > 0)
        {
            // several sloped tops (a slab sloped to drains in planes, or two slabs): a step where they meet at different
            // heights (review round 1: a recessed wash-down area beside the kitchen's slab), never walked unremarked
            if (Stepped(sloped) is { } step)
            {
                (uncovered, refused) = ([plan], true);
                return string.Format(CultureInfo.InvariantCulture, "its sloped slab tops meet at different heights, a step of {0} inside the room " +
                                     "(BCNYS 1003.5: {1}), so its floor isn't walked", ClearStamp.Inches(step), string.Join(", ", sloped.Select(x => x.By).Distinct()));
            }
            slope = sloped.Max(x => x.Slope);
            return $"the top of {sloped.MaxBy(x => x.Slope)!.By} under it slopes {SlopeWords(slope)} (a walking surface, 1:20 or less), " +
                   "so its floor's one elevation isn't confirmed";
        }
        var spread = level.Max(x => x.Z) - level.Min(x => x.Z);
        var reach = level.Max(x => x.Hi) - level.Min(x => x.Lo);   // the whole change, each top's own 1/16 in with it
        var nearest = level.MinBy(x => Math.Abs(x.Z - claimed))!;
        if (spread > Sixteenth && reach <= RaisedStep + 1e-9 && Math.Abs(nearest.Z - claimed) <= Sixteenth)
        {
            // level tops 1/4 in or less apart, one of them the floor's own: one floor, walked (RaisedStep, said). Its one
            // elevation isn't confirmed (not refused): a ceiling or a sill measured from it could be off by the step (the
            // cold reviewer of the quarter-inch PR: a 90.1 in ceiling over a 1/4 in slab is 89.85 in), so neither is
            stepped = string.Format(CultureInfo.InvariantCulture, "the slab tops under it are {0} apart (", ClearStamp.Inches(reach)) +
                      string.Join(", ", level.Select(x => ClearStamp.Inches(x.Z - claimed) + " from its floor, " + x.By).Distinct()) + ")";
            return stepped + ": walked as one floor (a change in level of 1/4 in or less), but its floor's one elevation isn't confirmed";
        }
        if (spread > Sixteenth)
        {
            // a step inside the room (BCNYS 1003.5: an elevation change in the means of egress): never crossed by a route
            // unremarked, so the whole floor is left out of the routes (its room needs review) until steps are read
            (uncovered, refused) = ([plan], true);
            return string.Format(CultureInfo.InvariantCulture, "the slab tops under it are at different heights, a step of {0} inside the room (BCNYS 1003.5: ",
                                 ClearStamp.Inches(level.Max(x => x.Z) - level.Min(x => x.Z))) +
                   string.Join(", ", level.Select(x => ClearStamp.Inches(x.Z - claimed) + " from its floor, " + x.By).Distinct()) +
                   "), so its floor isn't walked";
        }
        var z = level[0].Z;
        if (Math.Abs(z - claimed) > Sixteenth)
            return $"the slab top under it ({level[0].By}) is {ClearStamp.Inches(z - claimed)} from the floor its level and offset give";
        if (left <= roomArea * 1e-9)
            return null;                                     // one slab or several, level with its floor, over all of it
        var NotCovered = string.Format(CultureInfo.InvariantCulture,
            "no slab top was found under part of its floor ({0:0.##} sq ft: an opening, or a floor not drawn), so its floor isn't confirmed", left);
        // a stairwell: the slab top covers the room but for openings drawn in it that a stair passes through (the
        // twelve-unit building's upper stair rooms). The floor is confirmed where the slab is; each opening's part of the
        // room is a void, sent as an obstruction (nobody walks there). Anything else uncovered (the slab's edge short of
        // the room, an opening no stair passes through) leaves the floor unconfirmed, as before
        if (Stairwells(model, room, roomArea, claimed, origin, found.Select(x => x.Loops).ToList()) is not { } wells)
            return NotCovered;
        voids = wells.Select(w => w.Select(p => p + origin).ToList()).ToList();
        return null;
    }

    /// <summary>A slab top found under a room (local plan, from the room's first corner): its lowest, highest and mean
    /// height, its slope (0: level), its loops, its part in the room, its normal and its corners with their heights.</summary>
    private sealed record Top(double Lo, double Hi, double Z, double Slope, List<List<P2>> Loops, List<List<P2>> In, Xyz Normal,
                              List<(P2 At, double Z)> Corners, string By)
    {
        /// <summary>Its plane's height over a plan point.</summary>
        public double At(P2 q) => Corners[0].Z - (Normal.X * (q.X - Corners[0].At.X) + Normal.Y * (q.Y - Corners[0].At.Y)) / Normal.Z;
    }

    /// <summary>Whether any of a top's part in the room is seen from above: not under a top wholly higher than it (its
    /// lowest more than 1/16 in over this one's highest).</summary>
    private static bool Seen(Top t, List<Top> all, double roomArea)
    {
        var left = t.In;
        foreach (var u in all.Where(u => !ReferenceEquals(u, t) && u.Lo > t.Hi + Sixteenth))
            foreach (var piece in u.In)
                left = PlanGeometry.Subtract(left, piece) ?? left;   // can't be cut: kept (seen), the cautious side
        return left.Sum(PlanGeometry.Area) > roomArea * 1e-9;
    }

    /// <summary>The least height (ft) two sloped tops may meet apart and still be one surface: 1/8 in. A corner is checked
    /// against the other top's plane carried to it, so drawing noise is twice the 1/16 in a level check allows (Europa's
    /// kitchen slab, sloped to its drains in several planes, met itself 0.066 in apart). A vertical change in level up to
    /// 1/4 in needs no treatment (ICC A117.1 303.2; BCNYS 1003.5 is read with it), so 1/8 in fails nothing and needs no
    /// remark (the coordinator, 2026-12-02).</summary>
    public const double SlopedStep = 1.0 / 8 / 12;

    /// <summary>The most (ft) a slab standing in a room may rise over its floor, or slab tops under it differ, and its floor
    /// still be walked as one: 1/4 in, the change in level ICC A117.1 303.2 lets be vertical (BCNYS 1003.5 is read with
    /// it). Gordium's reading, never a plain pass: the room is sent with <c>level_change_reading</c> saying where, and its
    /// story's route figures and BCNYS 1003.5's row say it, to confirm (the coordinator, 2026-12-02: New Dining's
    /// foundation slab, 1/4 in up). More is a step: the floor isn't walked. A seam between sloped tops up to
    /// <see cref="SlopedStep"/> is drawing noise, no change in level at all. The quotes, why the two are read together,
    /// Group I-2 and what was searched: docs/decisions/2026-12-06_quarter_inch_change_in_level.md.</summary>
    public const double RaisedStep = 1.0 / 4 / 12;

    /// <summary>Where two sloped tops meet at different heights, the step (ft); null where every corner of each lying on
    /// or in another (within 1/16 in in plan) is at that other's height within <see cref="SlopedStep"/>: one surface.</summary>
    private static double? Stepped(List<Top> tops)
    {
        double? step = null;
        foreach (var a in tops)
            foreach (var b in tops.Where(b => !ReferenceEquals(a, b)))
                foreach (var (at, z) in a.Corners)
                    if (OnOrIn(at, b.Loops) && Math.Abs(z - b.At(at)) > SlopedStep)
                        step = Math.Max(step ?? 0, Math.Abs(z - b.At(at)));
        return step;
    }

    /// <summary>A plan point in a face's outline (its first, largest loop) or within 1/16 in of its edge, and not well
    /// inside one of its holes.</summary>
    private static bool OnOrIn(P2 p, List<List<P2>> loops)
    {
        static bool Inside(P2 p, List<P2> ring)
        {
            var inside = false;
            for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
                if ((ring[i].Y > p.Y) != (ring[j].Y > p.Y) && p.X < ring[j].X + (p.Y - ring[j].Y) * (ring[i].X - ring[j].X) / (ring[i].Y - ring[j].Y))
                    inside = !inside;
            return inside;
        }
        static double Distance(P2 p, List<P2> ring)
        {
            var least = double.PositiveInfinity;
            for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
            {
                var (a, b) = (ring[j], ring[i]);
                double dx = b.X - a.X, dy = b.Y - a.Y, len2 = dx * dx + dy * dy;
                var t = len2 > 0 ? Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2, 0, 1) : 0;
                least = Math.Min(least, Math.Sqrt(Math.Pow(a.X + t * dx - p.X, 2) + Math.Pow(a.Y + t * dy - p.Y, 2)));
            }
            return least;
        }
        if (loops.Count == 0 || !(Inside(p, loops[0]) || Distance(p, loops[0]) <= Sixteenth))
            return false;
        return !loops.Skip(1).Any(h => Inside(p, h) && Distance(p, h) > Sixteenth);
    }

    /// <summary>The steepest slope a floor is read at (rise over run): 1:20. Steeper is a ramp (BCNYS 1012.1: "a slope
    /// steeper than one unit vertical in 20 units horizontal"), which isn't read as floor yet.</summary>
    public const double WalkingSlope = 1.0 / 20;

    /// <summary>A slope in words: "1:48".</summary>
    internal static string SlopeWords(double s) =>
        s <= 0 ? "0" : string.Format(CultureInfo.InvariantCulture, "1:{0:0.#}", 1 / s);

    /// <summary>The parts of the room (local plan, from <paramref name="origin"/>) no slab top covers, when each lies in
    /// an opening of a slab top (one of its inner loops) that a Revit stair of the design checked passes through: the
    /// plan of the stair's runs overlaps the opening, and the runs reach from below the floor to within
    /// <see cref="SlabBand"/> of it. Null when any part of the room is uncovered otherwise, or a shape can't be read.</summary>
    private static List<List<P2>>? Stairwells(RevitModel model, List<P2> room, double roomArea, double floor, P2 origin,
                                              List<List<List<P2>>> tops)
    {
        // what the slab tops cover: each one's outline less its openings
        var uncovered = PlanGeometry.Overlap(room, room);
        foreach (var loops in tops)
        {
            if (uncovered is null || PlanGeometry.Over(room, loops) is not { } on)    // every region, less its holes
                return null;
            if (on is null)
                return null;
            foreach (var piece in on)
                uncovered = uncovered is null ? null : PlanGeometry.Subtract(uncovered, piece);
        }
        if (uncovered is null || uncovered.Sum(PlanGeometry.Area) <= roomArea * 1e-9)
            return null;
        // the plan of each stair's runs that reach this floor from below, as a hull (local plan)
        var stairs = new List<List<P2>>();
        foreach (var s in model.Interior?.Stairs ?? [])
        {
            if (!SiteReader.InDesignChecked(model, s.PhaseDemolished, s.DesignOption))
                continue;
            var pts = s.Runs.SelectMany(r => r.Faces ?? []).SelectMany(f => f.Points).Select(model.InternalToShared.Apply).ToList();
            if (pts.Count == 0 || pts.Min(p => p.Z) >= floor || pts.Max(p => p.Z) < floor - SlabBand)
                continue;
            if (RouteReader.Hull(pts.Select(p => new P2(p.X - origin.X, p.Y - origin.Y))) is { } hull)
                stairs.Add(hull);
        }
        // every uncovered part in an opening a stair passes through
        var rest = uncovered;
        var wells = new List<List<P2>>();
        // each top's holes by nesting (the loops sweep's review: a second outline, or an island in an opening, is no
        // opening of its own; an island within an opening is still in that opening's void, the cautious side)
        foreach (var hole in tops.SelectMany(l => PlanGeometry.Regions(l).SelectMany(r => r.Holes)))
        {
            if (!stairs.Any(h => PlanGeometry.OverlapArea(hole, h) is > 0))
                continue;
            if (PlanGeometry.Overlap(room, hole) is not { } inRoom || PlanGeometry.Subtract(rest, hole) is not { } left)
                return null;
            wells.AddRange(inRoom);
            rest = left;
        }
        return wells.Count > 0 && rest.Sum(PlanGeometry.Area) <= roomArea * 1e-9 ? wells : null;
    }

    /// <summary>Why a Toposolid over the room's plan box can't be read as lying under its floor (null when it can): a top
    /// face of it (one facing up) over the room's plan (local, from <paramref name="origin"/>) higher than the floor
    /// anywhere there, a curved one reaching over it above the floor, or a top that isn't a simple outline. Its plane's
    /// height is taken at the corners of its part over the room, where it is least and most.</summary>
    private static string? GroundInRoom(RevitModel model, NearbyElement e, List<P2> room, P2 origin, double floor)
    {
        var roomArea = PlanGeometry.Area(room);
        var plan = room.Select(p => p + origin).ToList();
        // an arc edge on a face facing up: its bulge between its ends is among no face's points (review round 2), so
        // wherever the ground's box reaches over the room's and above its floor, it isn't read exactly
        var box = e.Box is { } b ? Box3.Turned(b.Min, b.Max, b.Transform is { } own ? model.InternalToShared.After(own) : model.InternalToShared) : (Box3?)null;
        // a curved face too: it bows between the points it is given (review round 3)
        if ((e.Faces ?? []).Any(f => !f.Planar || (f.Loops.Any(l => l.Any(c => !c.IsLine)) && Turned(model, f.Normal).Z > 1e-9))
            && (box is not { } bx || (bx.Max.Z > floor + Sixteenth && Reaches(model, e.Box!, plan))))
            return $"a face of {Named(e)} (the ground) is curved or has a curved edge, and its box reaches over it above its floor: its height there isn't read exactly";
        foreach (var f in e.Faces ?? [])
        {
            var pts = Shared(model, f.Points);
            if (pts.Count == 0 || pts.Max(p => p.Z) <= floor + Sixteenth)
                continue;                                    // at or under the floor everywhere
            if (!f.Planar)
            {
                if (PlanBoxesOverlap(pts, room.Select(p => p + origin).ToList()))
                    return $"a curved face of {Named(e)} (the ground) reaches over it above its floor, which isn't read exactly";
                continue;
            }
            var n = Turned(model, f.Normal);
            if (n.Z <= 1e-9 || f.Loops.Count == 0)
                continue;                                    // a side, or an underside (read as any solid's)
            var loops = PlanLoops(model, f, origin);
            var over = PlanGeometry.Overlap(room, loops[0]);
            foreach (var hole in loops.Skip(1))
                over = over is null ? null : PlanGeometry.Subtract(over, hole);
            if (over is null)
                return $"a top face of {Named(e)} (the ground) over it isn't a simple outline";
            if (over.Sum(PlanGeometry.Area) <= roomArea * 1e-9)
                continue;                                    // beside it
            var p0 = pts[0];
            var q0 = new P2(p0.X - origin.X, p0.Y - origin.Y);
            var high = over.SelectMany(piece => piece).Max(q => p0.Z - (n.X * (q.X - q0.X) + n.Y * (q.Y - q0.Y)) / n.Z);
            if (high > floor + Sixteenth)
                return $"{Named(e)} (the ground) rises {ClearStamp.Inches(high - floor)} above its floor over it: ground standing in the room isn't read";
        }
        return null;
    }

    /// <summary>The pieces of floor on no slab as sent: a piece that crosses itself (the cut's corners meeting, Europa
    /// round 7's New Dining: 0.004 sq ft) is sent as its hull, which holds it (more floor never walked, the cautious
    /// side), never a shape the route reader refuses, leaving the room unread; then a piece with no area (a seam cut to
    /// a line) is no floor on no slab: left out. Hulled first, then judged by area: a crossing piece's area is its
    /// lobes' signed areas summed, which can cancel (a bowtie's two equal lobes: 0), so judged before the hull it
    /// would be dropped, floor never sent (review round 4 of #433).</summary>
    internal static List<List<P2>> UncoveredPieces(IEnumerable<List<P2>> pieces) =>
        pieces.Select(q => q.Count >= 3 && !PlanGeometry.IsSimple(q) ? RouteReader.Hull(q) : q)
              .Where(q => q is { Count: >= 3 } && PlanGeometry.Area(q) > 1e-12)
              .Select(q => q!).ToList();

    /// <summary>The room's outline (moved by <paramref name="origin"/>) less what the tops cover (each its outer loop
    /// less its holes), as convex pieces in shared plan points; null when an outline can't be cut exactly.</summary>
    private static List<List<P2>>? Uncovered(List<P2> room, List<List<List<P2>>> tops, P2 origin)
    {
        if (PlanGeometry.Triangulate(room) is not { } tris)
            return null;
        var left = tris.Select(t => t.ToList()).ToList();
        foreach (var loops in tops)
        {
            if (PlanGeometry.Subtract(left, loops[0]) is not { } next)
                return null;
            foreach (var hole in loops.Skip(1))                 // a hole in the top (an opening) is still uncovered
                foreach (var piece in left)
                {
                    if (PlanGeometry.Overlap(piece, hole) is not { } inHole)
                        return null;
                    next.AddRange(inHole);
                }
            left = next;
        }
        return left.Select(p => p.Select(q => q + origin).ToList()).ToList();
    }

    /// <summary>The room's ceilings: the downward flat faces of everything building or services over it, clipped to
    /// its floor, as flat pieces of 3D points (the lowest counts in the measuring code). Null, with why, when anything
    /// over it can't be read exactly.</summary>
    private static JsonArray? Ceilings(RevitModel model, RoomRecord rec, List<P2> plan, double floor,
                                       HashSet<string> bounding, out string? why)
    {
        why = null;
        if (rec.Over is not { } over)
        {
            why = "what is over it couldn't be looked for";
            return null;
        }
        var origin = plan[0];
        var room = PlanGeometry.Local(plan, origin);
        var roomArea = PlanGeometry.Area(room);
        var pieces = new JsonArray();
        foreach (var e in over.Where(e => InDesign(model, e)))
        {
            if (e.UniqueId == rec.UniqueId || NotBuilding.Contains(e.BuiltInCategory) || InBoundingWall(e, bounding))
                continue;                                    // a window or door in a wall bounding it isn't over it
            var ground = e.BuiltInCategory == "OST_Toposolid";
            // an old Topography surface (a mesh) whose box reaches over the room (a site's surface spans the lot): read from
            // its triangles, passed over where it lies at or under the floor everywhere over the room (Europa: its one
            // surface left every first-floor room's ceilings out); rising above the floor, or not read, as before
            if (e.BuiltInCategory == "OST_Topography" && GroundRise(model, e, plan, floor) is { } rise)
            {
                if (rise <= Sixteenth)
                    continue;
                why = $"{Named(e)} (the ground) rises {ClearStamp.Inches(rise)} above its floor over it: ground standing in the room isn't read";
                return null;
            }
            if (!Building.Contains(e.BuiltInCategory) && !ground && e is { GeometryFailed: false, Faces.Count: 0 })
                continue;                                    // nothing drawn (a base point, a line): nothing over it
            if (!Building.Contains(e.BuiltInCategory) && !ground)
            {
                why = $"{Named(e)} is over it, in a category Gordium doesn't read as a ceiling or as furniture";
                return null;
            }
            if (e.GeometryFailed || e.Faces is null)
            {
                why = $"the geometry of {Named(e)} over it couldn't be read";
                return null;
            }
            // a Toposolid (the ground) whose box reaches over the room (a lot rising behind the building): passed over
            // where its top over the room's plan is at or under the floor (then nothing of it is over the floor); ground
            // over the floor anywhere there (earth against a wall, a room dug into a slope) leaves the ceilings out
            if (ground && GroundInRoom(model, e, room, origin, floor) is { } inRoom)
            {
                why = inRoom;
                return null;
            }
            // wholly under the floor over the room: nothing of it is over the floor, so none of its faces is a ceiling
            // (review round 3: a bottom face with a hole where a basement cuts through it, read by its outer loop alone,
            // was a ceiling 4 ft over the basement's floor)
            if (ground)
                continue;
            foreach (var f in e.Faces)
            {
                var pts = Shared(model, f.Points);
                if (pts.Count == 0 || pts.Max(p => p.Z) <= floor + Sixteenth)
                    continue;                                // at or under the floor
                if (!f.Planar)
                {
                    if (PlanBoxesOverlap(pts, plan))
                    {
                        why = $"a curved face of {Named(e)} is over it, which isn't read exactly";
                        return null;
                    }
                    continue;
                }
                var n = Turned(model, f.Normal);
                if (n.Z >= -1e-9)
                    continue;                                // faces up, or a side
                var loops = PlanLoops(model, f, origin);
                // every region of the underside less its holes (the loops sweep: an underside Revit gives as two
                // outlines, the smaller over the room, was beside it; an opening in it is no ceiling)
                var overlap = PlanGeometry.Over(room, loops);
                if (overlap is null)
                {
                    why = $"an underside of {Named(e)} over it isn't a simple outline";
                    return null;
                }
                if (overlap.Sum(PlanGeometry.Area) <= roomArea * 1e-9)
                    continue;                                // beside it, not over it
                if (f.Loops.Any(l => l.Any(c => !c.IsLine)))
                {
                    why = $"an underside of {Named(e)} over it has a curved edge, which isn't read exactly";
                    return null;
                }
                if (pts.Min(p => p.Z) <= floor + Sixteenth)
                {
                    why = $"an underside of {Named(e)} reaches down to its floor";
                    return null;
                }
                var p0 = pts[0];
                double Z(P2 q) => p0.Z - (n.X * (q.X + origin.X - p0.X) + n.Y * (q.Y + origin.Y - p0.Y)) / n.Z;
                foreach (var piece in overlap)
                    pieces.Add(new JsonArray(piece.Select(q => (JsonNode)new JsonArray(q.X + origin.X, q.Y + origin.Y, Z(q))).ToArray()));
            }
        }
        if (pieces.Count == 0)
        {
            why = "nothing was found over it";
            return null;
        }
        return pieces;
    }

    // ---- a window or door ----------------------------------------------------------------------------------------

    /// <summary>How far in from each end of an opening its room is looked for along its wall (ft): an inch, or a quarter of
    /// its width where that is less.</summary>
    internal const double BesideInset = 1.0 / 12;

    /// <summary>Whether <paramref name="room"/>, the one Revit names for the opening (its From/To Room, taken at one
    /// calculation point), is the room beside it in its wall: on one side of the wall, the same side, an inch beyond
    /// the wall's face at the opening's middle and an inch in from each of its ends (a quarter of its width in, where that
    /// is less; its ends those of its rough opening, else of what is drawn of it
    /// between the wall's faces), and no other room there. Every room on the plan is looked at, its floor read or not
    /// (<see cref="Outlines"/>: a room whose floor isn't walked is still beside its walls); Revit's room with no outline
    /// read, or a room whose outline isn't read and may be beside it (bounded by its wall, or its wall bounding no room
    /// read), leaves it no room. Else false, with <paramref name="unsure"/> saying why in words naming the rooms
    /// (GOD-202): never a room guessed.</summary>
    internal static bool Beside(RevitModel model, OpeningRecord rec, string room, string what,
                                RoomOutlines outlines, Func<string, string> roomName, out string? unsure)
    {
        unsure = null;
        var plans = outlines.Read;
        var named = roomName(room);
        if (!plans.TryGetValue(room, out var mine))
        {
            unsure = $"Revit puts it in {named}, but {named}'s outline on the plan isn't read, so whether it is beside {named} isn't known";
            return false;
        }
        static bool In(Outline r, P2 q) => RouteReader.StrictlyInside(q, r.Outer) && !r.Holes.Any(h => RouteReader.StrictlyInside(q, h));
        // a room on another level is never beside it (its level's id, else its name; one with neither may be)
        static string? Level(RoomRecord r) => r.LevelId ?? r.Level;
        var level = Level(mine.Record);
        bool OnLevel(Outline r) => level is null || Level(r.Record) is not { } theirs || theirs == level;
        // a room on the plan whose outline isn't read (a curved or tangled boundary, nothing read of it), on its level,
        // that may be beside it: bounded by its wall, or its wall bounding no room read (it may not bound rooms)
        var hostBounds = rec.Host is { } host && plans.Values.Any(r => r.Record.Boundary?.Any(l => l.Any(x => x.Element == host)) == true);
        // near: whether a piece of its boundary may be beside it (GOD-202 review: never every window in a long wall for
        // one room along it); a room with no boundary read may be anywhere
        string? MaybeBeside(Func<BoundarySegmentRecord, bool> near)
        {
            var maybe = outlines.Unread.Where(r => (level is null || Level(r) is not { } theirs || theirs == level)
                                                   && (!hostBounds || r.Boundary is null
                                                       || r.Boundary.Any(l => l.Any(near))))
                                       .Select(r => r.UniqueId).ToList();
            return maybe.Count == 0 ? null
                : $"Revit puts it in {named}, but {string.Join(" and ", maybe.Select(roomName))} may stand beside it too: " +
                  $"{string.Join(" and ", maybe.Select(r => $"{roomName(r)}'s"))} {(maybe.Count == 1 ? "outline on the plan isn't" : "outlines on the plan aren't")} read, so which room it is " +
                  "the escape opening of isn't known";
        }
        if (!rec.HostIsWall)
        {
            if ((unsure = MaybeBeside(_ => true)) is not null)
                return false;
            // not in a wall (a roof's skylight, a floor's hatch): its placement point in plan, within its room alone
            // (review round 4: such a window lost its room, and a blank escape mark in a room not slept in was asked)
            if (rec.Location is not { } at)
            {
                unsure = $"Revit puts it in {named}, but it isn't in a wall and its placement point isn't read, so whether it is in {named} isn't known";
                return false;
            }
            var w = model.InternalToShared.Apply(at);
            var q0 = new P2(w.X, w.Y);
            var over = plans.Where(kv => kv.Key != room && OnLevel(kv.Value) && In(kv.Value, q0)).Select(kv => kv.Key).ToList();
            if (In(mine, q0) && over.Count == 0)
                return true;
            unsure = over.Count > 0
                ? $"Revit puts it in {named}, but it stands over {string.Join(" and ", over.Select(roomName))}: which room it is the escape opening of isn't known"
                : $"Revit puts it in {named}, but its placement point isn't within {named}: which room it is the escape opening of isn't known";
            return false;
        }
        // where it stands in its wall only (its type's width and placement point aren't asked: review round 1, an
        // instance-width family lost its room)
        if (RouteReader.Place(model, rec, out var why, what: what, whereOnly: true) is not { } p)
        {
            unsure = $"Revit puts it in {named}, but where it stands in its wall isn't read ({why}), so whether it is beside {named} isn't known";
            return false;
        }
        var uc = p.Centre.X * p.Along.X + p.Centre.Y * p.Along.Y;
        var (lo, hi) = (p.Lo, p.Hi);
        var inset = Math.Min(BesideInset, (hi - lo) / 4);
        var reach = p.Thickness / 2 + GroundReader.Adjoin;
        // a piece of its boundary, whatever bounds it there (its wall, a room separation line, a finish wall joined to
        // it, a link), in the box from the wall's middle to an inch past either face and within an inch of its ends
        // along it (round 2: a sunroom bounded by a separation line on the wall's face was missed); a curved one, or
        // one whose ends aren't known, may be
        double AlongOf(Xyz q) { var w = model.InternalToShared.Apply(q); return w.X * p.Along.X + w.Y * p.Along.Y; }
        double Across(Xyz q) { var w = model.InternalToShared.Apply(q); return (w.X - p.Centre.X) * p.Normal.X + (w.Y - p.Centre.Y) * p.Normal.Y; }
        if ((unsure = MaybeBeside(x => !x.IsLine || !double.IsFinite(lo) || !double.IsFinite(hi)
                             || (Math.Max(AlongOf(x.Start), AlongOf(x.End)) >= lo - GroundReader.Adjoin
                                 && Math.Min(AlongOf(x.Start), AlongOf(x.End)) <= hi + GroundReader.Adjoin
                                 && Math.Max(Across(x.Start), Across(x.End)) >= -reach
                                 && Math.Min(Across(x.Start), Across(x.End)) <= reach))) is not null)
            return false;
        int? side = null;
        var beside = new List<string>();
        var seen = false;                        // Revit's room found beside it somewhere along it
        var ok = true;
        foreach (var a in new[] { lo + inset, (lo + hi) / 2, hi - inset })
        {
            var mineAt = new List<int>();
            foreach (var s in new[] { 1, -1 })
            {
                var q = new P2(p.Centre.X + (a - uc) * p.Along.X + s * reach * p.Normal.X,
                               p.Centre.Y + (a - uc) * p.Along.Y + s * reach * p.Normal.Y);
                foreach (var (id, r) in plans)
                {
                    if (!OnLevel(r) || !In(r, q))
                        continue;
                    if (id == room)
                    {
                        mineAt.Add(s);
                        if (!seen)
                            beside.Add(id);
                        seen = true;
                    }
                    else if (!beside.Contains(id))
                        beside.Add(id);
                }
            }
            if (mineAt.Count != 1 || (side is { } was && was != mineAt[0]))
                ok = false;
            side ??= mineAt.Count == 1 ? mineAt[0] : null;
        }
        var others = beside.Where(b => b != room).ToList();
        if (ok && others.Count == 0)
            return true;
        // the rooms in the order met along its wall: neither leaned towards where Revit's is among them (GOD-220: a
        // partition meeting the wall within its width puts it beside both), Revit's pick said apart
        unsure = others.Count > 0 && seen
            ? $"it stands beside {string.Join(" and ", beside.Select(roomName))} in its wall (Revit puts it in {named}): which room it is the escape opening of isn't known"
            : others.Count > 0
            ? $"Revit puts it in {named}, but it stands beside {string.Join(" and ", others.Select(roomName))} in its wall: which room it is the escape opening of isn't known"
            : $"Revit puts it in {named}, but {named} isn't found on one side of its wall, the same side, at its middle and near each end (it is on neither side somewhere, or on both): which room it is the escape opening of isn't known";
        return false;
    }

    /// <summary>The area a room's outline (its <paramref name="outer"/> loop) shares with a convex quadrilateral
    /// <paramref name="box"/> (sq ft): the loop clipped to it, edge by edge (Sutherland and Hodgman, whose result for a
    /// concave loop may hold edges run there and back, which add no area).</summary>
    internal static double Shared(IReadOnlyList<P2> outer, IReadOnlyList<P2> box)
    {
        var got = outer.ToList();
        var turn = Math.Sign(Cross(box[0], box[1], box[2]));
        for (var i = 0; i < box.Count && got.Count > 0; i++)
        {
            var (a, b) = (box[i], box[(i + 1) % box.Count]);
            bool Inside(P2 q) => turn * Cross(a, b, q) >= 0;
            var next = new List<P2>();
            for (var j = 0; j < got.Count; j++)
            {
                var (c, d) = (got[j], got[(j + 1) % got.Count]);
                if (Inside(c))
                    next.Add(c);
                if (Inside(c) != Inside(d))
                {
                    var (u, v) = (Cross(a, b, c), Cross(a, b, d));
                    var t = u / (u - v);
                    next.Add(new P2(c.X + t * (d.X - c.X), c.Y + t * (d.Y - c.Y)));
                }
            }
            got = next;
        }
        var area = 0.0;
        for (var j = 0; j < got.Count; j++)
            area += got[j].X * got[(j + 1) % got.Count].Y - got[(j + 1) % got.Count].X * got[j].Y;
        return Math.Abs(area) / 2;
    }

    private static double Cross(P2 a, P2 b, P2 q) => (b.X - a.X) * (q.Y - a.Y) - (b.Y - a.Y) * (q.X - a.X);

    /// <summary>How far past each face of its wall a room counts as one an unsure opening may be in (ft): far past the
    /// inch the coverage is proven over, so a room held off the wall's face by a lining wall or furring joined to it (a
    /// few inches) is never left out (GOD-220 review round 1: two bedrooms 3 in off the face, the porch side roomed,
    /// were dropped and failed 1031.2 where they need review). A room met that the opening isn't in only adds a needs
    /// review, never a pass; a room left out could fail wrongly, so the reach errs wide.</summary>
    internal const double MayBeReach = 2.0;

    /// <summary>How much of an opening's width (ft) may have no room in the inch past its face, all told, and its rooms
    /// still be shown to be all of them: the minimum net clear width of an escape opening, 20 in (BCNYS 1031.3.2;
    /// RCNYS 2025 R319.2.2). A space with less of the opening before it than that can't have it as its escape opening, so
    /// it needs no doubt from it; a partition meeting the opening mid-width (its own footprint, a few inches, no
    /// room's: Revit bounds rooms at its finish faces) is such a gap (GOD-220 cold review: a 4.5 in partition left
    /// the doubt on every bedroom).</summary>
    internal const double UnroomedFrontage = 20.0 / 12;

    /// <summary>A room of another level reaches an opening in height only past this (ft, 1/8 in): one whose floor is the
    /// opening's head, or whose top its sill, never does.</summary>
    internal const double HeightOverlap = 1.0 / 96;

    /// <summary>Less than this (sq ft, about 1/7 sq in) shared with a strip beside an opening is no room met there.</summary>
    internal const double MetArea = 1e-3;

    /// <summary>A strip beside an opening left unroomed by less than this (sq ft, about 1/70 sq in): float error, no gap.</summary>
    internal const double GapArea = 1e-4;

    /// <summary>Every room an opening whose room isn't known may be the escape opening of, where that can be shown
    /// (GOD-220), else null (then any sleeping room may be its, as before: never a narrowing on a guess). An opening
    /// opens from a room its wall bounds, so its room is one whose outline meets its wall beside it: every room whose
    /// outline shares area with the strip from the wall's middle out to 2 ft past either face (MayBeReach),
    /// along its whole rough opening, on its own level (Revit's room's), or on another whose room reaches it in height (a
    /// two-story room is never left out; a bedroom on the story above never is one: the live eval of 2026-12-25, WN09
    /// naming 204-1 to 304-2). Shown only where nothing beside it can be a room left unread: the opening is in a wall, where it
    /// stands in it is read, every room of the model is read on the plan (none unplaced, not enclosed, redundant or
    /// with nothing read), no model is linked in (its rooms aren't read), and on one side the inch past the face is
    /// rooms all along it (Revit's rooms on its level, which never overlap, sharing all of it): an unroomed area there
    /// may be where it opens from. Room outlines are read at the walls' finish faces whatever the model's own
    /// boundary setting (RevitInterior: SpatialElementBoundaryLocation.Finish), the strip reaching the wall's middle
    /// so a room read to its centre or core still meets it.</summary>
    internal static List<string>? MayBeRooms(RevitModel model, OpeningRecord rec, string room, string what,
                                             RoomOutlines? outlines)
    {
        if (!rec.HostIsWall || outlines is not { Unread.Count: 0 } || model.Interior is not { } records || records.Links.Count > 0
            || MarkReading.InDesign(model).Any(e => MarkReading.KindOf(e) == MarkedKind.Room && e.Placement is not RoomPlacement.Placed)
            || !outlines.Read.TryGetValue(room, out var mine) || LevelOf(mine) is not { } level
            || outlines.Read.Values.Any(r => LevelOf(r) is null))
            return null;
        if (RouteReader.Place(model, rec, out _, what: what, whereOnly: true) is not { } p
            || !double.IsFinite(p.Lo) || !double.IsFinite(p.Hi) || p.Hi - p.Lo <= 0 || !(p.Thickness > 0))
            return null;
        static string? LevelOf(Outline r) => r.Record.LevelId ?? r.Record.Level;
        var plans = outlines.Read;
        var uc = p.Centre.X * p.Along.X + p.Centre.Y * p.Along.Y;
        P2 At(double a, double n) => new(p.Centre.X + (a - uc) * p.Along.X + n * p.Normal.X,
                                         p.Centre.Y + (a - uc) * p.Along.Y + n * p.Normal.Y);
        List<P2> Box(double n0, double n1) => [At(p.Lo, n0), At(p.Hi, n0), At(p.Hi, n1), At(p.Lo, n1)];
        var face = p.Thickness / 2;
        // the opening's height (its wall opening, else its own geometry) and each room's (its floor up its unbounded
        // height): a room of another level counts only where they overlap, read; on its own level always
        var zs = (rec.WallOpening is { Count: > 0 } w ? w : rec.Placed ?? []).Select(q => q.Z).Where(double.IsFinite).ToList();
        bool Reaches(Outline r)
        {
            if (LevelOf(r) == level)
                return true;
            var c = r.Record;
            if (zs.Count == 0 || c.LevelElevation is not { } e || c.UnboundedHeight is not { } h || !double.IsFinite(e) || !(h > 0))
                return false;
            var floor = e + (c.BaseOffset ?? 0);
            return floor < zs.Max() - HeightOverlap && floor + h > zs.Min() + HeightOverlap;
        }
        var met = new List<string>();
        var covered = false;
        foreach (var s in new[] { 1, -1 })
        {
            var half = Box(0, s * (face + MayBeReach));
            met.AddRange(plans.Where(kv => !met.Contains(kv.Key) && Reaches(kv.Value) && Shared(kv.Value.Outer, half) > MetArea).Select(kv => kv.Key));
            var past = Box(s * face, s * (face + GroundReader.Adjoin));
            var roomed = plans.Values.Where(r => LevelOf(r) == level)
                              .Sum(r => Shared(r.Outer, past) - r.Holes.Sum(h => Shared(h, past)));
            covered |= roomed >= (Math.Max(0, p.Hi - p.Lo - UnroomedFrontage)) * GroundReader.Adjoin - GapArea;
        }
        // Revit's own room always among them (review: a lining wall more than an inch thick holding it off the strip
        // left it out, and a bedroom with no other window failed 1031.2 where it needs review)
        if (covered && !met.Contains(room))
            met.Insert(0, room);
        return covered ? met : null;
    }

    /// <summary>A room's outline on the plan, at its walls' finish faces in shared coordinates (its largest loop, the
    /// others its holes), and its record.</summary>
    internal sealed record Outline(List<P2> Outer, List<List<P2>> Holes, RoomRecord Record);

    /// <summary>Every placed room's outline (<see cref="Read"/>, by id), and the placed rooms whose outline can't be read
    /// (<see cref="Unread"/>: nothing read for it, a curved or tangled boundary).</summary>
    internal sealed record RoomOutlines(Dictionary<string, Outline> Read, List<RoomRecord> Unread);

    /// <summary>Every placed room of the design checked, read from its boundary alone (never only the rooms whose floor is
    /// walked: something standing in a room leaves its floor unread, never its walls), at the walls' finish faces
    /// (RevitInterior: SpatialElementBoundaryLocation.Finish).</summary>
    internal static RoomOutlines Outlines(RevitModel model)
    {
        var read = new Dictionary<string, Outline>(StringComparer.Ordinal);
        var unread = new List<RoomRecord>();
        var placed = MarkReading.InDesign(model).Where(e => MarkReading.KindOf(e) == MarkedKind.Room && e.Placement is RoomPlacement.Placed)
                                .Select(e => e.UniqueId).ToHashSet(StringComparer.Ordinal);
        var records = (model.Interior?.Rooms ?? []).Where(r => placed.Contains(r.UniqueId)).ToList();
        foreach (var id in placed.Where(id => records.All(r => r.UniqueId != id)))
            unread.Add(new RoomRecord { UniqueId = id });                  // placed, nothing read of it: may be anywhere
        foreach (var rec in records)
        {
            var cleaned = rec.Boundary is { Count: > 0 } loops && loops.All(l => l.Count >= 3 && l.All(x => x.IsLine))
                ? loops.Select(l => PlanGeometry.Clean(l.Select(x => model.InternalToShared.Apply(x.Start)).Select(q => new P2(q.X, q.Y)).ToList())).ToList()
                : null;
            if (cleaned is null || cleaned.Any(c => c is null || !PlanGeometry.IsSimple(c)))
            {
                unread.Add(rec);
                continue;
            }
            var outer = cleaned.OrderByDescending(c => PlanGeometry.Area(c!)).First()!;
            var holes = cleaned.Where(c => !ReferenceEquals(c, outer)).Select(c => c!).ToList();
            if (RouteReader.HolesProblem(outer, holes) is not null)
            {
                unread.Add(rec);                                   // a loop not inside its outline: two pieces, or tangled
                continue;
            }
            read[rec.UniqueId] = new(outer, holes, rec);
        }
        return new(read, unread);
    }

    /// <summary>Each window or door whose one room Revit gives (its From or To Room) isn't shown to be the room beside it
    /// in its wall (<see cref="Beside"/>), with the words why and the rooms it may be in (<see cref="MayBeRooms"/>, its
    /// <c>room_candidates</c>; null: any): the opening the check counts as no room's (its <c>room_unsure</c>), so Setup's
    /// tick list doesn't credit it to that room (GOD-220). Read from the openings' and
    /// rooms' records alone (<see cref="InteriorRecords.Openings"/>, the rooms' boundaries): the same rule the check runs.</summary>
    public static Dictionary<string, (string Words, IReadOnlyList<string>? Rooms)> RoomsUnsure(RevitModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var got = new Dictionary<string, (string Words, IReadOnlyList<string>? Rooms)>(StringComparer.Ordinal);
        if (model.Interior is not { } records)
            return got;
        var marked = MarkReading.InDesign(model).ToDictionary(e => e.UniqueId, StringComparer.Ordinal);
        var byId = records.Openings.GroupBy(r => r.UniqueId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        RoomOutlines? outlines = null;
        foreach (var o in MarkReading.Openings(model))
        {
            if (!byId.TryGetValue(o.Id, out var rec) || (rec.FromRoom ?? rec.ToRoom) is not { } room
                || (rec.FromRoom is not null && rec.ToRoom is not null && rec.FromRoom != rec.ToRoom))
                continue;                                  // no room, or two: never credited to one (ReadOpening)
            outlines ??= Outlines(model);
            var what = o.Kind == MarkedKind.Door ? "door" : "window";
            if (!Beside(model, rec, room, what, outlines, r => marked.TryGetValue(r, out var m) ? RoomName(m) : r, out var unsure))
                got[o.Id] = (unsure!, MayBeRooms(model, rec, room, what, outlines));
        }
        return got;
    }

    private static JsonObject ReadOpening(RevitModel model, InteriorRecords records, MarkedElement e, OpeningMarks o,
                                          List<InteriorNote> notes, JsonObject evidence, Dictionary<string, RoomPlan> plans,
                                          (GroundReader.Grounds Set, List<(EnclosedArea Area, string Id, List<P2>? Outline)> Unknown)? ground,
                                          Func<string, string>? roomName = null, RoomOutlines? outlines = null)
    {
        var id = o.Id;
        void Out(string field, string why) => notes.Add(new(id, field, why));
        var opening = new JsonObject { ["id"] = id, ["name"] = MarkingList.Label(e) };
        var rec = records.Openings.FirstOrDefault(x => x.UniqueId == id);
        if (rec is null)
            Out("room", "the Revit layer gave nothing for this " + (o.Kind == MarkedKind.Door ? "door" : "window"));
        else if (rec.FromRoom is null && rec.ToRoom is null)
            Out("room", "it opens from no room");
        else if (rec.FromRoom is not null && rec.ToRoom is not null && rec.FromRoom != rec.ToRoom)
        {
            Out("room", "it is between two rooms: which one it is the escape opening of isn't read yet");
            // the two Rooms it joins: the checker sets its escape mark aside when left blank (interior/moot.py)
            opening["between_rooms"] = new JsonArray(rec.FromRoom, rec.ToRoom);
        }
        else if (Beside(model, rec, (rec.FromRoom ?? rec.ToRoom)!, o.Kind == MarkedKind.Door ? "door" : "window", outlines ?? Outlines(model),
                        roomName ?? (r => r), out var unsure))
            opening["room"] = rec.FromRoom ?? rec.ToRoom;
        else
        {
            // Revit's room for it (its From/To Room: one calculation point) isn't the room beside it in its wall
            // everywhere along it (a moved Room Calculation Point, a partition meeting the wall within its width): it
            // is no room's, so every sleeping room it may be in needs review, the words naming the rooms (GOD-202:
            // a bedroom with no window of its own passed 1031.2 on the closet's)
            Out("room", unsure!);
            opening["room_unsure"] = unsure;
            // the rooms it stands beside, every one, where that is shown: only theirs is its doubt (GOD-220)
            if (MayBeRooms(model, rec, (rec.FromRoom ?? rec.ToRoom)!, o.Kind == MarkedKind.Door ? "door" : "window",
                           outlines) is { } near)
                opening["room_candidates"] = new JsonArray(near.Select(r => (JsonNode?)r).ToArray());
        }
        if (o.Escape is { } escape)
            opening["escape"] = escape;
        else
            Out("escape", Marks.EscapeOpening.Name + " is not set");
        if (o.Operation is { } operation)
            opening["operation"] = operation;
        else
            Out("operation", Marks.Operation.Name + " is not set on its type, or isn't a word Gordium reads");
        // a window replacing an existing one (Gordium: Replacement window, RCNYS BO102.6): sent as marked, blank left out
        // (no replacement), no note: only the house guard reads it, for work on an existing house (existing_work.py)
        if (o.Replacement is { } replacement)
            opening["replacement"] = replacement;
        if (o.Kind == MarkedKind.Window && rec is not null)
        {
            if (StatedClear(model, e, rec, evidence, out var why) is { } clear)
                opening["stated_clear"] = clear;
            else
                Out("stated_clear", why!);
        }
        else if (o.Kind == MarkedKind.Door)
            Out("stated_clear", "a door's maker's clear opening is sent with the door (doors); as an escape opening its " +
                                "bottom isn't stated, only bounded where a ground is read (clear_bottom_between)");
        opening["stated_well"] = StatedWell(e, o, Out);
        // the ground just outside it, from a Toposolid stated to show the finished ground (GroundReader): below grade
        // and the well's least depth are then measured; only an escape opening's reason why not is said (its rules
        // read it), and nothing at all where no ground is drawn. A door's only beside the bounds of its clear bottom
        // (DoorBottom: its threshold isn't drawn); without them its ground could only unsettle its Below grade mark
        if (ground is { } g && rec is not null)
        {
            string? why = g.Set.Why;
            JsonArray? between = null;
            // the ground's own reason first (not stated, nor shown, finished: review round 3), then a door's bounds
            if (why is not null || (o.Kind == MarkedKind.Door && (between = DoorBottom(model, e, rec, out why)) is null))
            {
                if (o.Escape is true)
                    Out("ground_outside", why!);
                return opening;
            }
            if (evidence[id] is not JsonObject seen)
                evidence[id] = seen = new JsonObject();
            var noun = o.Kind == MarkedKind.Door ? "door" : "window";
            if (GroundReader.Outside(model, g.Set, rec, opening["room"]?.GetValue<string>() ?? (opening["room_unsure"] is null ? null : rec.FromRoom ?? rec.ToRoom),
                                     noun, plans, g.Unknown, seen, out why, out var landing, out var landing36) is { } at)
            {
                opening["ground_outside"] = at;
                if (between is not null)
                    opening["clear_bottom_between"] = between;
                // a door's landing (GOD-246): the lowest ground out to 44 in, raised by an exterior landing's 2 percent
                // fall; left out where it isn't read (why in the evidence), so the door is never taken to be at grade
                if (landing is { } low)
                    opening["landing_low"] = low;
                // and out to 36 in (GOD-249: 1010.1.5's exception for R-3, U and within R-2 units; the checker chooses)
                if (landing36 is { } low36)
                    opening["landing_low_36"] = low36;
            }
            else if (o.Escape is true)
                Out("ground_outside", why!);
        }
        return opening;
    }

    /// <summary>The lowest and highest a door's clear opening's bottom could be (shared, ft; <c>clear_bottom_between</c>):
    /// its threshold isn't drawn (door families don't model it consistently), but its clear opening lies within the
    /// door as placed and the opening it cuts in its wall, so its bottom is at least the higher of their bottoms, and at
    /// most the door's top less its stamp-confirmed clear height. Null, with why, without a confirmed clear height or the
    /// door's drawn geometry, or where the clear height is more than the door as placed.</summary>
    internal static JsonArray? DoorBottom(RevitModel model, MarkedElement e, OpeningRecord rec, out string? why)
    {
        why = null;
        var now = ClearNow(e, rec, door: true);
        if (ClearStamp.Why(Marks.Text(MarkReading.Value(e, Marks.ClearConfirmed)), now, rec.TypeLengths) is { } stamp
            || now.ClearHeight is not { } clearHeight)
        {
            why = "its clear height isn't confirmed on its type, so how high its clear opening's bottom could be isn't known (its ground isn't read)";
            return null;
        }
        // a test stamp's height is made up: never a bound (GOD-74, as the clear opening itself: TestStamped)
        if (ClearStamp.IsTest(Marks.Text(MarkReading.Value(e, Marks.ClearConfirmed))))
        {
            why = "its clear height rests on a test stamp (the trial's Record houses, a made-up size), so how high its clear opening's bottom could be isn't known (its ground isn't read)";
            return null;
        }
        if (rec.Placed is not { Count: > 0 } placed)
        {
            why = "its drawn geometry couldn't be read, so where its clear opening's bottom lies isn't known (its ground isn't read)";
            return null;
        }
        var t = model.InternalToShared;
        var z = placed.Select(t.Apply).Select(p => p.Z).ToList();
        var low = z.Min();
        if (rec.WallOpening is { Count: > 0 } cut)
            low = Math.Max(low, cut.Select(t.Apply).Min(p => p.Z));
        var high = z.Max() - clearHeight;
        if (high < low - Sixteenth)
        {
            why = $"its clear height ({ClearStamp.Inches(clearHeight)}) is more than the door as placed leaves over its bottom, so where its clear opening's bottom lies isn't known (its ground isn't read)";
            return null;
        }
        return new JsonArray(low, Math.Max(high, low));
    }

    /// <summary>What the architect states of the opening and its area well (<c>stated_well</c>, BCNYS 1031.5): every
    /// <see cref="Marks.WellMarks"/> mark set, as typed (a length in feet and an area in square feet, the description's
    /// units); one blank is left out, which the measuring reads as not stated (never 0 or No), naming the field and the
    /// mark. Always sent, so a blank one is said by name. A word Gordium can't read is said here and not sent. Only an
    /// escape opening's blanks are noted (its rules read them): every other window's would be noise.</summary>
    private static JsonObject StatedWell(MarkedElement e, OpeningMarks o, Action<string, string> note)
    {
        var well = new JsonObject();
        foreach (var (mark, key) in Marks.WellMarks)
        {
            var v = MarkReading.Value(e, mark);
            switch (mark.Kind)
            {
                case MarkValueKind.YesNo when Marks.YesNo(v) is { } yes:
                    well[key] = yes;
                    break;
                case MarkValueKind.Length when Marks.Length(v) is { } feet:
                    well[key] = feet;
                    break;
                case MarkValueKind.Area when Marks.Area(v) is { } squareFeet:
                    well[key] = squareFeet;
                    break;
                case MarkValueKind.Text when Marks.Text(v) is { } word:
                    if (WellLadderWords.Table.Of(word) is { } said)
                        well[key] = said;
                    else
                        note("stated_well." + key, $"{mark.Name} is \"{word}\", not one of: {WellLadderWords.Listed}");
                    break;
                default:
                    if (o.Escape is true)
                        note("stated_well." + key, mark.Name + " is not set");
                    break;
            }
        }
        return well;
    }

    /// <summary>The window's (or, with <paramref name="door"/>, the door's) values the stamp is checked against, read
    /// now.</summary>
    public static ClearValues ClearNow(MarkedElement e, OpeningRecord rec, bool door = false)
    {
        var mapped = MappedName(Marks.Text(MarkReading.Value(e, Marks.ClearConfirmed)));
        return new(e.TypeUniqueId, rec.TypeWidth, rec.TypeHeight, Marks.Text(MarkReading.Value(e, Marks.Operation)),
                   Marks.Length(MarkReading.Value(e, Marks.ClearWidth)), Marks.Length(MarkReading.Value(e, Marks.ClearHeight)),
                   door ? null : Marks.Length(MarkReading.Value(e, Marks.ClearOffset)), Marks.Text(MarkReading.Value(e, Marks.ClearSource)),
                   mapped, mapped is not null && rec.TypeLengths.TryGetValue(mapped, out var v) ? v : null, door);
    }

    // ---- a door (step 5) -------------------------------------------------------------------------------------

    /// <summary>A door: its exit mark and operation (a mark never set is not given), and the maker's clear opening its
    /// type's stamp confirms. Nothing drawn is sent (its stops, hinge pin, leaf, threshold): door families don't model
    /// them consistently (decision 2), so a drawn size is never read from a family's geometry.</summary>
    private static JsonObject ReadDoor(InteriorRecords records, MarkedElement e, DoorMarks d, List<InteriorNote> notes,
                                       JsonObject evidence)
    {
        // a door is an opening too: its notes as a door say so (doors.stated_clear, never the opening's stated_clear)
        void Out(string field, string why) => notes.Add(new(d.Id, "doors." + field, why));
        var door = new JsonObject { ["id"] = d.Id, ["name"] = MarkingList.Label(e) };
        // the two Rooms it joins (Revit's From Room and To Room), only where both are Rooms and differ: the checker sets
        // its exit and escape marks aside when left blank (interior/moot.py); a door to no Room or the outside has none
        if (records.Openings.FirstOrDefault(x => x.UniqueId == d.Id) is { FromRoom: { } from, ToRoom: { } to } && from != to)
            door["between_rooms"] = new JsonArray(from, to);
        if (d.Exit is { } exit)
            door["exit"] = exit;
        else
            Out("exit", Marks.ExitDoor.Name + " is not set");
        if (d.Operation is { } operation)
            door["operation"] = operation;
        else
            Out("operation", Marks.Operation.Name + " is not set on its type, or isn't a door's word Gordium reads");
        // how many leaves its type's opening has (BCNYS 1010.1.1): sent only as 1 or 2; blank or another number is said
        // and not sent, so the door width rule needs review for it (never a pass)
        if (d.Leaves is 1 or 2)
            door["leaves"] = d.Leaves.Value;
        else
            Out("leaves", d.Leaves is { } n
                ? $"{Marks.DoorLeaves.Name} is {n.ToString(System.Globalization.CultureInfo.InvariantCulture)} on its type, not 1 or 2"
                : Marks.DoorLeaves.Name + " is not set on its type");
        // what latches or locks it (BCNYS 1010.2.8): sent only as one of the list's words; blank or another word is said
        // and not sent, so the panic hardware rule needs review for it (never a pass)
        if (d.Hardware is { } hardware)
            door["hardware"] = hardware;
        else
            Out("hardware", d.HardwareWord is { } typed
                ? $"{Marks.DoorHardware.Name} is \"{typed}\", not one of: {HardwareWords.Table.Listed}"
                : Marks.DoorHardware.Name + " is not set");
        Out("threshold_top", "a door's drawn stops, hinge, leaf, threshold and head stop aren't read from its family (door " +
                             "families don't model them consistently): its maker's clear opening is read instead");
        var opening = records.Openings.FirstOrDefault(x => x.UniqueId == d.Id);
        if (opening is { TypeFireRating: { } rating })
            door["fire_rating"] = rating;          // as typed on its type: the checker reads it as a duration, or says not
        else
            Out("fire_rating", opening is null ? "the Revit layer gave nothing for this door" : "its type's Fire Rating is blank");
        // the wall it is in (Table 716.1(2) reads the door's rating from that wall's): its type's Fire Rating as typed,
        // never a curtain wall's, never one of a wall not in this model (review round 1 of PR D)
        if (opening is { HostIsWall: true, Host: { } host } && records.WallRatings is { } walls
            && walls.TryGetValue(host, out var w) && !w.Curtain && w.FireRating is { } wr)
            door["wall_fire_rating"] = wr;
        else
            Out("wall_fire_rating", "the wall it is in gives no Fire Rating (blank, a curtain wall, not a wall of this model, or the walls weren't read)");
        if (records.Openings.FirstOrDefault(x => x.UniqueId == d.Id) is not { } rec)
            Out("stated_clear", "the Revit layer gave nothing for this door");
        else if (DoorClear(e, rec, evidence, out var why) is { } clear)
            door["stated_clear"] = clear;
        else
            Out("stated_clear", why!);
        return door;
    }

    /// <summary>The door's maker's clear opening, sent only when its type's stamp, made for a door, confirms every
    /// value now (the type's id, size and operation, the clear width and height, the source, a mapped maker's
    /// parameter), and it fits inside the door as placed (its width along the wall, its height), 1/16 in to spare.</summary>
    private static JsonObject? DoorClear(MarkedElement e, OpeningRecord rec, JsonObject evidence, out string? why)
    {
        why = null;
        var now = ClearNow(e, rec, door: true);
        if (ClearStamp.Why(Marks.Text(MarkReading.Value(e, Marks.ClearConfirmed)), now, rec.TypeLengths) is { } stamp)
        {
            why = stamp;
            return null;
        }
        if (rec.Placed is not { Count: > 0 } placed || rec.Along is not { } along)
        {
            why = "its drawn geometry couldn't be read, so the clear opening can't be checked to fit inside it";
            return null;
        }
        var length = Math.Sqrt(along.X * along.X + along.Y * along.Y);
        if (length < 1e-9)
        {
            why = "its direction along the wall couldn't be read";
            return null;
        }
        var u = placed.Select(p => (p.X * along.X + p.Y * along.Y) / length).ToList();
        double width = u.Max() - u.Min(), height = placed.Max(p => p.Z) - placed.Min(p => p.Z);
        double clearWidth = now.ClearWidth!.Value, clearHeight = now.ClearHeight!.Value;
        // added to what is kept of the door already (its ground, read with it as an opening: review round 1), never in
        // its place
        if (evidence[e.UniqueId] is not JsonObject kept)
            evidence[e.UniqueId] = kept = new JsonObject();
        kept["placed"] = new JsonObject { ["width"] = width, ["height"] = height };
        kept["wall_opening_by"] = rec.WallOpeningBy;
        kept["revit_layer"] = new JsonArray(rec.Diagnostics.Select(x => (JsonNode?)x).ToArray());
        if (clearWidth > width + Sixteenth || clearHeight > height + Sixteenth)
        {
            why = $"its clear opening ({ClearStamp.Inches(clearWidth)} by {ClearStamp.Inches(clearHeight)}) doesn't fit inside the door " +
                  $"as placed ({ClearStamp.Inches(width)} by {ClearStamp.Inches(height)})";
            return null;
        }
        return TestStamped(e, new JsonObject { ["width"] = clearWidth, ["height"] = clearHeight, ["source"] = now.Source });
    }

    internal static string? MappedName(string? stamp)
    {
        try
        {
            return stamp is null ? null : JsonNode.Parse(stamp)?["mapped"]?["name"]?.GetValue<string>();
        }
        catch (Exception x) when (x is System.Text.Json.JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    /// <summary>The maker's clear opening, sent only when the type's stamp confirms every value now, the sill line
    /// agrees with the bottom of the opening the window cuts in its wall, and the clear opening fits inside the window
    /// as placed (design note, section 4).</summary>
    private static JsonObject? StatedClear(RevitModel model, MarkedElement e, OpeningRecord rec, JsonObject evidence,
                                           out string? why)
    {
        why = null;
        var now = ClearNow(e, rec);
        if (ClearStamp.Why(Marks.Text(MarkReading.Value(e, Marks.ClearConfirmed)), now, rec.TypeLengths) is { } stamp)
        {
            why = stamp;
            return null;
        }
        if (rec.LevelElevation is not { } level || rec.SillHeight is not { } sill || rec.Location is not { } at)
        {
            why = "its level, Sill Height or place couldn't be read";
            return null;
        }
        var t = model.InternalToShared;
        var sillLine = level + sill;
        var record = new JsonObject
        {
            ["sill_line"] = t.Apply(new Xyz(at.X, at.Y, sillLine)).Z, ["wall_opening_by"] = rec.WallOpeningBy,
            ["revit_layer"] = new JsonArray(rec.Diagnostics.Select(d => (JsonNode?)d).ToArray()),
        };
        evidence[e.UniqueId] = record;
        if (!rec.HostIsWall || rec.WallOpening is not { Count: > 0 } cut)
        {
            record["wall_opening_bottom"] = null;
            why = rec.HostIsWall && rec.WallOpeningUnread
                ? "its wall's geometry couldn't be read (Revit gave no edges for one of its faces, or refused), so the opening " +
                  "it cuts, and so its sill line (Sill Height), can't be checked against anything drawn"
                : "no opening it cuts in a wall was found, so its sill line (Sill Height) can't be checked against anything drawn";
            return null;
        }
        var bottomCut = cut.Min(p => p.Z);
        record["wall_opening_bottom"] = t.Apply(new Xyz(at.X, at.Y, bottomCut)).Z;
        if (Math.Abs(bottomCut - sillLine) > Sixteenth)
        {
            why = $"the opening it cuts in its wall is {ClearStamp.Inches(bottomCut - sillLine)} from its sill line (Sill Height): " +
                  "they must agree within 1/16 in";
            return null;
        }
        if (rec.Placed is not { Count: > 0 } placed || rec.Along is not { } along)
        {
            why = "its drawn geometry couldn't be read, so the clear opening can't be checked to fit inside it";
            return null;
        }
        var length = Math.Sqrt(along.X * along.X + along.Y * along.Y);
        if (length < 1e-9)
        {
            why = "its direction along the wall couldn't be read";
            return null;
        }
        double low = placed.Min(p => p.Z), high = placed.Max(p => p.Z);
        var u = placed.Select(p => (p.X * along.X + p.Y * along.Y) / length).ToList();
        var width = u.Max() - u.Min();
        double clearWidth = now.ClearWidth!.Value, clearHeight = now.ClearHeight!.Value;
        var bottom = sillLine + now.ClearOffset!.Value;
        var top = bottom + clearHeight;
        record["placed"] = new JsonObject
        {
            ["bottom"] = t.Apply(new Xyz(at.X, at.Y, low)).Z, ["top"] = t.Apply(new Xyz(at.X, at.Y, high)).Z, ["width"] = width,
        };
        if (bottom < low - Sixteenth || top > high + Sixteenth || clearWidth > width + Sixteenth)
        {
            why = "its clear opening doesn't fit inside the window as placed (" +
                  $"clear {ClearStamp.Inches(clearWidth)} wide from {ClearStamp.Inches(bottom - sillLine)} to " +
                  $"{ClearStamp.Inches(top - sillLine)} above the sill line; the window {ClearStamp.Inches(width)} wide from " +
                  $"{ClearStamp.Inches(low - sillLine)} to {ClearStamp.Inches(high - sillLine)})";
            return null;
        }
        return TestStamped(e, new JsonObject
        {
            ["width"] = clearWidth,
            ["height"] = clearHeight,
            ["bottom"] = t.Apply(new Xyz(at.X, at.Y, bottom)).Z,
            ["source"] = now.Source,
        });
    }

    /// <summary><paramref name="clear"/>, said to rest on a test stamp where its type's stamp is one (<c>test_stamp</c>:
    /// the trial's Record houses, a made-up size; ClearStamp.IsTest). The checker then measures nothing from it, so every
    /// rule that needs it is needs review, never a pass (GOD-74 live re-check: four doors "complied" with BCNYS 1010.1.1
    /// on a made-up size). Sent rather than left out, so the reason names the test stamp.</summary>
    internal static JsonObject TestStamped(MarkedElement e, JsonObject clear)
    {
        if (ClearStamp.IsTest(Marks.Text(MarkReading.Value(e, Marks.ClearConfirmed))))
            clear["test_stamp"] = true;
        return clear;
    }
}
