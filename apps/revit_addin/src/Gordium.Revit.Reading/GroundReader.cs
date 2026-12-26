using System.Globalization;
using System.Text.Json.Nodes;

namespace Gordium.Revit.Reading;

/// <summary>
/// The ground just outside each window and each door whose clear bottom is bounded (<c>openings[].ground_outside</c>;
/// InteriorReader.DoorBottom,
/// docs/interior/interior_description_format.md), read from the Toposolids (and older topography surfaces) the
/// architect states show the finished ground (<see cref="Marks.ToposolidFinished"/>), so that the measuring works out
/// whether an escape opening's clear bottom is below grade and how deep its area well is at least
/// (model_measurement/interior/openings.py <c>ground_shows</c>; a mark set on the opening wins, and one the ground
/// contradicts needs review). The law: RCNYS R202 "GRADE. The finished ground level adjoining the building at all
/// exterior walls", so the ground is read <see cref="Adjoin"/> beyond the wall's outer face (clear of the face itself),
/// at each end of the opening (the wall opening it cuts) and at its middle, and the highest and lowest along its whole
/// width where they are neither (<see cref="Extremes"/>): shared coordinates.
///
/// Never a guess: nothing is sent unless every one of these holds, and why not is said for an escape opening.
/// <list type="bullet">
/// <item>The architect states the ground drawn is the finished one, or the phases show it (<see cref="PhasesShow"/>: the
/// existing ground drawn in an earlier phase and demolished, in the design option checked and under every place read,
/// every ground of the design checked made in the last); a
/// statement wins, and one the phases contradict leaves it unread (a survey's existing ground is never read as it).</item>
/// <item>Which side of its wall is outside is known: its one room on one side only, no room or enclosed space drawn on
/// the other (as the escape routes tell a door to outside, <see cref="RouteReader.Sides"/>).</item>
/// <item>Out to <see cref="Reach"/> from the face, at each place along it, a finished ground is drawn, one ground only
/// (a subdivision over its own host is its top), nothing else stands over it anywhere outside it below the opening's
/// top (an area well drawn as a family, a step, a slab, a deck: what the finished grade is there isn't known; nor a
/// linked model, whose contents aren't read, nor any coordination model), and the
/// ground nowhere rises more than 1/16 in above the ground at the face: a well cut into the ground, or ground sloping
/// toward the wall, leaves which ground adjoins the opening unclear (the well's floor at the face, the ground around it
/// farther out).</item>
/// </list>
/// Nothing drawn: no Toposolid or topography in the design checked, or the Revit layer not reading them, changes
/// nothing (no ground is sent, and nothing is said). A level's elevation alone is never the ground.
/// </summary>
public static class GroundReader
{
    /// <summary>How far beyond the wall's outer face the ground adjoining it is read (ft): 1 in, clear of the face.</summary>
    public const double Adjoin = 1.0 / 12;

    /// <summary>How far out from the face the ground is looked at (ft): 6 ft, GRADE PLANE's own distance beside the
    /// building (RCNYS R202), more than an area well's usual projection (at least 36 in, R319.4.1).</summary>
    public const double Reach = 6.0;

    /// <summary>How far the Revit layer widens the opening's box in plan to find what stands outside it (ft): more than
    /// <see cref="Reach"/> plus any wall's thickness.</summary>
    public const double Around = 10.0;

    /// <summary>How far under the opening's box the Revit layer looks (ft); a ground lower than that isn't read (what
    /// stands between wasn't looked at).</summary>
    public const double Below = 100.0;

    /// <summary>The distances out from the face the ground is read at (ft).</summary>
    public static IReadOnlyList<double> Out { get; } = [Adjoin, 1, 2, 3, 4, 5, Reach];

    private const double S = InteriorReader.Sixteenth;

    /// <summary>How far out from the wall's face a door's landing is read (ft): 44 in, BCNYS 1010.1.5 "Landings shall
    /// have a length measured in the direction of travel of not less than 44 inches (1118 mm)" (the longest it asks:
    /// its exception's 36 in, for Groups R-3 and U and within individual units of Group R-2, reads less ground, never
    /// more). GOD-246: a strip of ground at grade and then a drop or a pit within it isn't a landing at grade.</summary>
    public const double Landing = 44.0 / 12;

    /// <summary>How far out a door's landing is read where 1010.1.5's exception may apply (ft): 36 in, "Landing length in
    /// the direction of travel in Groups R-3 and U and within individual units of Group R-2 need not exceed 36 inches
    /// (914 mm)" (GOD-249). Read beside <see cref="Landing"/>, never instead of it: which length the law asks for is
    /// the building's occupancy, so the checker chooses (routes._door_grounds), never the reader.</summary>
    public const double LandingR3 = 36.0 / 12;

    /// <summary>How much an exterior landing may fall per foot out (ft per ft): BCNYS 1010.1.4 "Landings shall be level
    /// except for exterior landings, which are permitted to have a slope not to exceed 0.25 unit vertical in 12 units
    /// horizontal (2-percent slope)", so ground graded away from the house at 1:48 is still a landing at grade.</summary>
    public const double LandingSlope = 0.25 / 12;

    /// <summary>The finished grounds of the design checked, turned into shared coordinates, or why none can be read.
    /// Null when no ground is drawn in the design checked (or the Revit layer didn't read them): nothing changes.</summary>
    public sealed class Grounds
    {
        internal List<(GroundRecord Record, List<(Xyz A, Xyz B, Xyz C)> Triangles)> Each { get; } = [];
        public string? Why { get; internal set; }

        /// <summary>What says the grounds are the finished ones: the architect's mark ("stated") or the phases ("phases").</summary>
        public string? By { get; internal set; }

        /// <summary>With the phases: the existing grounds they read (made in an earlier phase, demolished since, in the
        /// design option checked), shared: the finished ground is read only where one of them is drawn under it too.</summary>
        internal List<(Xyz A, Xyz B, Xyz C)> Existing { get; } = [];
    }

    public static Grounds? Of(RevitModel model)
    {
        var drawn = Drawn(model, model.Interior?.Grounds ?? []);
        if (drawn.Count == 0)
            return null;
        var set = new Grounds();
        // the architect's word wins; else the phases, where they show it (PhasesShow); a word the phases contradict
        // leaves which is right unclear (Ben, 2026-11-26)
        var stated = Marks.YesNo(model.ProjectMarks.GetValueOrDefault(Marks.ToposolidFinished.Guid));
        var shown = PhasesShow(model, drawn);
        var names = Named(drawn[0]) + (drawn.Count > 1 ? $" and {drawn.Count - 1} more" : "");
        if (stated is false && shown)
        {
            // the phases' evidence is the design's (review round 2: at a window they speak only over the existing ground)
            set.Why = $"{Marks.ToposolidFinished.Name} is No on Project Information, yet the phases point to the ground drawn ({names}) " +
                      "being the finished ground (every Toposolid of the design created in the last phase anything is built in, and an existing ground " +
                      "drawn in an earlier one and demolished): which is right isn't clear, so it isn't read";
            return set;
        }
        if (stated is not true && !shown)
        {
            set.Why = $"{Marks.ToposolidFinished.Name} isn't Yes on Project Information, so the ground drawn ({names}) isn't read: " +
                      "it may be the existing ground of a survey, not the finished ground (nor do the phases show it: a ground " +
                      "created in the last phase anything is built in, the existing ground drawn in an earlier one and demolished)";
            return set;
        }
        set.By = stated is true ? "stated" : "phases";
        if (stated is not true)
            set.Existing.AddRange(ExistingGrounds(model).SelectMany(g => g.Triangles!).Select(x =>
                (model.InternalToShared.Apply(x.A), model.InternalToShared.Apply(x.B), model.InternalToShared.Apply(x.C))));
        var t = model.InternalToShared;
        foreach (var g in drawn)
        {
            if (g.Triangles is not { Count: > 0 } triangles)
            {
                set.Why = $"the geometry of the ground {Named(g)} couldn't be read, so no ground is read";
                return set;
            }
            set.Each.Add((g, triangles.Select(x => (t.Apply(x.A), t.Apply(x.B), t.Apply(x.C))).ToList()));
        }
        return set;
    }

    private static string Named(GroundRecord g) => $"{g.Kind} \"{g.Name ?? g.UniqueId}\"";

    /// <summary>Whether the phases show the grounds of the design checked (<paramref name="drawn"/>) to be the finished
    /// ground (Ben, 2026-11-26): the project draws its existing ground in an earlier phase (a ground created before the
    /// last phase anything is built in and demolished since, which is never read: SiteReader.InDesignChecked), and every
    /// ground of the design checked was created in that phase (PhaseChecked.BuiltLastOf: the phase checked, or the one
    /// before an empty phase checked holding the Rooms; nothing is built after it), the regraded ground. A project's phases alone say nothing (every template
    /// has two, and a survey's ground is often made in the last one); a ground of the design checked made earlier and
    /// never demolished may be the existing ground kept or not updated, so then they don't show it either.</summary>
    internal static bool PhasesShow(RevitModel model, IReadOnlyList<GroundRecord> drawn)
    {
        if (model.Phases.Count < 2)
            return false;
        var last = PhaseChecked.BuiltLastOf(model);
        return ExistingGrounds(model).Any() && drawn.All(g => g.PhaseCreated == last);
    }

    /// <summary>The existing grounds: made in a phase before the last one anything is built in (PhaseChecked.BuiltLastOf),
    /// demolished in a listed phase, in the main model or
    /// the design option checked (review round 1: never a ground in another option), with triangles read.</summary>
    private static IEnumerable<GroundRecord> ExistingGrounds(RevitModel model)
    {
        var last = PhaseChecked.BuiltLastOf(model);
        var earlier = model.Phases.TakeWhile(p => p != last).ToHashSet(StringComparer.Ordinal);
        return (model.Interior?.Grounds ?? []).Where(g => g.PhaseCreated is { } made && earlier.Contains(made)
                                                         && g.PhaseDemolished is { } gone && model.Phases.Contains(gone)
                                                         && SiteReader.InDesignChecked(model, null, g.DesignOption)
                                                         && g.Triangles is { Count: > 0 });
    }

    /// <summary>With the phases deciding: whether an existing ground is drawn under the plan point too, so the finished
    /// ground there is the one that replaced it (review round 1: an existing patio demolished elsewhere says nothing of
    /// the ground at this window).</summary>
    private static bool Replaces(Grounds set, P2 at) =>
        set.By != "phases" || set.Existing.Any(t => Height(t.A, t.B, t.C, at) is not null);

    /// <summary>The finished ground at a plan point (shared, ft), by the one rule the ground outside an opening is read by
    /// (<c>Outside</c>) and plain spot grades stated finished are held to (<see cref="SiteReader.MarkerHeights"/>,
    /// GOD-218): the grounds said finished (<see cref="Of"/>: "Gordium: Toposolid is finished ground" Yes, or the
    /// phases), one drawn there, and with the phases the existing ground it replaced drawn there too; or null with why.
    /// <paramref name="set"/> null: no ground of the design is drawn.</summary>
    internal static double? FinishedAt(Grounds? set, P2 at, string where, out string? by, out string? why)
    {
        by = null;
        if (set is null)
        {
            why = $"no ground is drawn {where}";
            return null;
        }
        if ((why = set.Why) is not null)
            return null;
        if (Ground(set, at, where, out by, out why) is not { } z)
            return null;
        if (!Replaces(set, at))
        {
            why = $"the phases show a finished ground only where it replaces the existing ground, and no existing ground is drawn {where}, so it isn't read there";
            return null;
        }
        return z;
    }

    /// <summary>The ground outside the opening (shared, ft): at one end, the middle and the other end, and the highest
    /// and lowest along its width where they are neither; or null with why. <paramref name="evidence"/> takes every
    /// sample read.</summary>
    internal static JsonArray? Outside(RevitModel model, Grounds set, OpeningRecord rec, string? room, string what,
                                     Dictionary<string, InteriorReader.RoomPlan> plans,
                                     List<(EnclosedArea Area, string Id, List<P2>? Outline)> unknown, JsonObject evidence,
                                     out string? why) =>
        Outside(model, set, rec, room, what, plans, unknown, evidence, out why, out _, out _);

    /// <summary><see cref="Outside(RevitModel, Grounds, OpeningRecord, string?, string, Dictionary{string, InteriorReader.RoomPlan}, List{ValueTuple{EnclosedArea, string, List{P2}}}, JsonObject, out string?)"/>,
    /// and for a door its landing (<see cref="LandingLow"/>; <c>openings[].landing_low</c>, out to <see cref="Landing"/>, and
    /// <c>openings[].landing_low_36</c>, out to <see cref="LandingR3"/>), each null where it isn't read (its ground still
    /// sent; why kept in the evidence).</summary>
    internal static JsonArray? Outside(RevitModel model, Grounds set, OpeningRecord rec, string? room, string what,
                                     Dictionary<string, InteriorReader.RoomPlan> plans,
                                     List<(EnclosedArea Area, string Id, List<P2>? Outline)> unknown, JsonObject evidence,
                                     out string? why, out double? landing, out double? landing36)
    {
        landing = null;
        landing36 = null;
        why = set.Why;
        if (why is not null)
            return null;
        if (room is null || !plans.TryGetValue(room, out var mine))
        {
            // each refusal said as it is (live session 11: doors between two rooms were logged as a floor not read)
            why = rec.FromRoom is { } from && rec.ToRoom is { } to && from != to
                ? "it has a room on each side, so no ground outside it is read"
                : rec.FromRoom is null && rec.ToRoom is null
                    ? "it opens from no room, so which side of its wall is outside isn't known"
                    : "its room's floor isn't read, so which side of its wall is outside isn't known";
            return null;
        }
        if (RouteReader.Place(model, rec, out why, what: what) is not { } p)
            return null;
        bool In(InteriorReader.RoomPlan r, P2 q) => RouteReader.StrictlyInside(q, r.Outer) && !r.Holes.Any(h => RouteReader.StrictlyInside(q, h));
        var reach = p.Thickness / 2 + Adjoin;
        var offPlan = InteriorReader.OffPlanLevels(model);      // read once (review round 2)
        P2 Probe(int s) => new(p.Centre.X + s * reach * p.Normal.X, p.Centre.Y + s * reach * p.Normal.Y);
        var sides = new[] { 1, -1 }.Where(s => In(mine, Probe(s))).ToList();
        if (sides.Count != 1)
        {
            why = "its own room isn't found on just one side of its wall, so which side is outside isn't known";
            return null;
        }
        var outward = new P2(-sides[0] * p.Normal.X, -sides[0] * p.Normal.Y);
        var t = model.InternalToShared;
        // the ends of the opening along its wall: the opening it cuts (its rough opening), else its type's width
        var uc = p.Centre.X * p.Along.X + p.Centre.Y * p.Along.Y;
        double lo, hi;
        if (rec.WallOpening is { Count: > 0 } cut)
        {
            var u = cut.Select(t.Apply).Select(q => q.X * p.Along.X + q.Y * p.Along.Y).ToList();
            (lo, hi) = (u.Min(), u.Max());
        }
        else if (rec.TypeWidth is > 0 and var w)
            (lo, hi) = (uc - w / 2, uc + w / 2);
        else
        {
            why = "neither the opening it cuts in its wall nor its type's width is read, so where its ends are isn't known";
            return null;
        }
        var top = rec.Placed!.Select(t.Apply).Max(q => q.Z);
        var level = mine.Record.LevelId;
        if (rec.Around is null)
        {
            why = "what stands outside it couldn't be looked for, so the ground there isn't read";
            return null;
        }
        // what may stand over the ground outside it: never the opening itself, its own wall, a ground, one of Gordium's
        // grade markers (an annotation of the ground placed on it; the Revit layer's Collect leaves them out already,
        // this is the second guard, GOD-262) or anything with no body (a model line: nothing to stand on, live session
        // 11); an element with no box can't be placed, so it may stand anywhere
        var around = rec.Around.Where(e => e.UniqueId != rec.UniqueId && e.UniqueId != rec.Host && !e.GradeMarker && !e.Bodiless
                                           && set.Each.All(g => g.Record.UniqueId != e.UniqueId)
                                           && !NotStanding.Contains(e.BuiltInCategory)
                                           && InteriorReader.InDesign(model, e)).ToList();
        if (around.FirstOrDefault(e => e.Box is null) is { } boxless)
        {
            why = $"{InteriorReader.Named(boxless)} near it has no box to place it by, so what stands outside it isn't known";
            return null;
        }
        var bottom = rec.Placed!.Select(t.Apply).Min(q => q.Z) - Below;
        var samples = new JsonArray();
        evidence["ground"] = new JsonObject { ["samples"] = samples, ["finished_by"] = set.By };
        var faces = new List<double>();
        var lowest = double.PositiveInfinity;
        P2 At(double a, double d) => new(p.Centre.X + (a - uc) * p.Along.X + (p.Thickness / 2 + d) * outward.X,
                                         p.Centre.Y + (a - uc) * p.Along.Y + (p.Thickness / 2 + d) * outward.Y);
        foreach (var a in new[] { lo, (lo + hi) / 2, hi })
        {
            double? atFace = null;
            foreach (var d in Out)
            {
                var off = p.Thickness / 2 + d;
                var at = new P2(p.Centre.X + (a - uc) * p.Along.X + off * outward.X, p.Centre.Y + (a - uc) * p.Along.Y + off * outward.Y);
                var where = Where(d);
                if (plans.Values.FirstOrDefault(r => r.Record.LevelId == level && In(r, at)) is { } there)
                {
                    why = $"room {there.Record.UniqueId} is drawn {where}, so the ground there isn't read";
                    return null;
                }
                // a Room on its level not read there (not enclosed or redundant) may be there: never outside (review
                // round 1 of the unplaced Rooms PR)
                if (offPlan.Any(l => l is null || l == level))
                {
                    why = $"a Room on its level isn't read there (not enclosed or redundant) and may be {where}, so the ground there isn't read";
                    return null;
                }
                // an enclosed area with no Room there is a space, never outside; one on its level that couldn't be outlined
                // may be it (a sliver too small to be one excepted, as the escape routes read a door's far side)
                if (unknown.Any(x => (x.Area.LevelId == level || x.Area.LevelId is null)
                                     && (x.Outline is { } outline ? RouteReader.StrictlyInside(at, outline) : x.Area.Area >= RouteReader.SmallestBeyond)))
                {
                    why = $"an enclosed area with no Room may be {where}, so the ground there isn't read";
                    return null;
                }
                if (FinishedAt(set, at, where, out var by, out why) is not { } z)
                    return null;
                samples.Add(new JsonObject { ["along"] = a - uc, ["out"] = d, ["z"] = z, ["ground"] = by });
                if (z < bottom)
                {
                    why = I($"the ground {where} is more than {Below:0} ft under it, below where what stands outside it was looked for");
                    return null;
                }
                lowest = Math.Min(lowest, z);
                if (atFace is not { } face)
                    atFace = z;
                else if (z > face + S)
                {
                    why = I($"the ground rises {(z - face) * 12:0.##} in from its wall's face to {d:0.##} ft out (an area well cut into the ground, or ground sloping toward the wall), so which ground adjoins it isn't clear");
                    return null;
                }
            }
            faces.Add(atFace!.Value);
        }
        // the ground adjoining it over the whole of its width, exactly (review round 1: a bump or a dip between the three
        // places could stand over its bottom, or more than 44 in from it, unseen): planar on each triangle, so along the
        // line 1 in out its highest and lowest are at the ends or where the line crosses a triangle's edge; each one
        // higher or lower than the three is sent too
        if (Extremes(set, At(lo, Adjoin), At(hi, Adjoin), Where(Adjoin), out why) is not { } along)
            return null;
        evidence["ground"]!["along_face"] = new JsonObject { ["low"] = along.Low, ["high"] = along.High };
        lowest = Math.Min(lowest, along.Low);
        // anything whose box reaches over the ground anywhere outside it, from the line 1 in out to 6 ft, over its width,
        // above the lowest ground found there and below its top (never only at the places read)
        P2[] outside = [At(lo, Adjoin), At(hi, Adjoin), At(hi, Reach), At(lo, Reach)];
        if (around.FirstOrDefault(e => Over(model, e.Box!, outside, lowest, top)) is { } over)
        {
            why = $"{InteriorReader.Named(over)} stands over the ground outside it, so what the finished grade is there isn't known";
            return null;
        }
        // what is in a linked model isn't read (a site model's patio, stoop or deck over the ground, review round 4), as
        // a linked model over a room leaves its floor unread: one reaching over the outside, or with no box to place it
        // by, leaves the ground unread; a coordination model's contents aren't known at all
        var records = model.Interior!;
        if (records.CoordinationModels > 0)
        {
            why = "a coordination model is linked, and what is in it isn't read, so what stands outside it isn't known";
            return null;
        }
        if (records.Links.FirstOrDefault(l => l.Box is null || Over(model, l.Box, outside, lowest, top)) is { } link)
        {
            why = link.Box is null
                ? $"the linked model \"{link.Name}\" has no box to place it by, and what is in a link isn't read, so what stands outside it isn't known"
                : $"the linked model \"{link.Name}\" reaches over the ground outside it, and what is in a link isn't read, so what the finished grade is there isn't known";
            return null;
        }
        // a door's landing, out to 44 in (GOD-246) and out to 36 in (GOD-249: 1010.1.5's exception), each read on its own:
        // never refusing its ground, only leaving a landing unread
        if (what == "door")
        {
            double? Read(double length, string key)
            {
                var low = LandingLow(set, At(lo, 0), p.Along, outward, hi - lo, out var no, out var high, length);
                // the ground rising anywhere over its landing, between the places read out to 6 ft (review round 1: a
                // mound 2.5 ft out unseen): never a landing at grade, as the ground rising away from the face isn't read
                if (low is not null && high > along.High + S)
                {
                    low = null;
                    no = I($"the ground over its landing rises {(high - along.High) * 12:0.##} in above the ground at its face, so it isn't a landing at grade");
                }
                evidence["ground"]![key] = low is { } l ? l : no;
                return low;
            }
            landing = Read(Landing, "landing_low");
            landing36 = Read(LandingR3, "landing_low_36");
            // the 36 in landing lies within the 44 in one: what leaves it unread (a hole, two grounds, a rise, seen on
            // its own rows) leaves the 44 in one unread too (review round 2: else the checker, given no 36 in reading,
            // took the 44 in one's number, the hole thrown away)
            if (landing36 is null && landing is not null)
            {
                landing = null;
                evidence["ground"]!["landing_low"] = evidence["ground"]!["landing_low_36"]!.DeepClone();
            }
        }
        var sent = new List<double>(faces);
        if (along.High > faces.Max() + 1e-9)
            sent.Add(along.High);
        if (along.Low < faces.Min() - 1e-9)
            sent.Add(along.Low);
        return new JsonArray(sent.Select(z => (JsonNode?)z).ToArray());
    }

    /// <summary>What is never something standing over the ground: a Room's or an area's box, lines, levels, views
    /// (<see cref="SiteReader.NotLookedAt"/>), and room separation lines, as every reader leaves them out (review
    /// round 1: an L-shaped room's box covers the ground outside a wall).</summary>
    private static readonly IReadOnlySet<string> NotStanding =
        new HashSet<string>(SiteReader.NotLookedAt.Append("OST_RoomSeparationLines"), StringComparer.Ordinal);

    /// <summary>The lowest and highest finished ground along the plan segment <paramref name="a"/> to
    /// <paramref name="b"/>, exactly: at its ends and wherever it crosses a triangle's edge, and each stretch between
    /// read at its middle, the plane there taken at the stretch's ends (the ground is planar within a stretch: a hole or
    /// a cliff cut into it is seen); null, with why, where any of those has no one ground (<see cref="Ground"/>).</summary>
    internal static (double Low, double High)? Extremes(Grounds set, P2 a, P2 b, string where, out string? why)
    {
        var d = b - a;
        var at = new List<double> { 0, 1 };
        foreach (var (_, triangles) in set.Each)
            foreach (var (p, q, r) in triangles)
                foreach (var (u, v) in new[] { (p, q), (q, r), (r, p) })
                    if (Crossing(a, d, u, v) is { } x)
                        at.Add(x);
        double low = double.PositiveInfinity, high = double.NegativeInfinity;
        P2 On(double x) => new(a.X + x * d.X, a.Y + x * d.Y);
        var xs = at.Distinct().Order().ToList();
        foreach (var x in xs)
        {
            if (Ground(set, On(x), where, out _, out why) is not { } z)
                return null;
            (low, high) = (Math.Min(low, z), Math.Max(high, z));
        }
        // between two crossings the ground is one triangle's plane, which may not be the one read at the crossings (a
        // hole or a cliff cut into the Toposolid there: its rim is the highest at the crossings, review round 2): the
        // stretch's middle is read, no ground there refusing, and that plane taken at both its ends
        for (var i = 0; i + 1 < xs.Count; i++)
        {
            if (xs[i + 1] - xs[i] < 1e-12)
                continue;
            if (Top(set, On((xs[i] + xs[i + 1]) / 2), where, out _, out why) is not { } top)
                return null;
            foreach (var z in new[] { Plane(top.Triangle, On(xs[i])), Plane(top.Triangle, On(xs[i + 1])) })
                (low, high) = (Math.Min(low, z), Math.Max(high, z));
        }
        why = null;
        return (low, high);
    }

    /// <summary>A lower bound of the door's landing: the lowest its ground, plus the fall a landing may have that far out
    /// (<see cref="LandingSlope"/>), may be over the rectangle <paramref name="width"/> along the wall from
    /// <paramref name="origin"/> (the face, at one end of the door), from <see cref="Adjoin"/> to <paramref name="length"/> (<see cref="Landing"/>, or <see cref="LandingR3"/>)
    /// out. Simple and safe (review round 4: three rounds found flaws in reading it exactly, piece by piece):
    /// <list type="bullet">
    /// <item>the grounds: each triangle near it that is the ground (<see cref="Top"/>) at the middle of its part of it or at a place
    /// of a <see cref="Grid"/> over it; more triangles only lower it;</item>
    /// <item>for each, its plane plus the fall, linear, at the corners of its part of the rectangle (the triangle cut to
    /// it): exact over that part, and so never above the lowest there;</item>
    /// <item>a place of the grid with two grounds, none (a hole, past the Toposolid's edge), or, with the phases
    /// deciding, no existing ground under it (<see cref="Replaces"/>), leaves it unread (null, with why), as does an
    /// unknown width or more than <see cref="MaxNear"/> triangles near it.</item>
    /// </list>
    /// What it can't see: a hole or a separate ground that fits between the grid's places (up to about 2.8 in across),
    /// or a small triangle of ground that does and is not the ground at the middle of its part. Too low, never too high: a triangle's part
    /// under a subdivision on it is taken too (a raised patio drawn on the lawn may read as the lawn under it).
    /// <paramref name="high"/>: its highest ground, with no fall (the same corners).</summary>
    internal static double? LandingLow(Grounds set, P2 origin, P2 along, P2 outward, double width, out string? why,
                                       out double high, double length = Landing)
    {
        why = null;
        high = double.NegativeInfinity;
        var there = I($"over its landing (within {length * 12:0} in of its face)");
        if (width <= 1e-9)
        {
            why = "its width isn't known, so its landing isn't read";
            return null;
        }
        P2 Plan(P2 l) => new(origin.X + l.X * along.X + l.Y * outward.X, origin.Y + l.X * along.Y + l.Y * outward.Y);
        P2 Local(Xyz q) => new((q.X - origin.X) * along.X + (q.Y - origin.Y) * along.Y,
                               (q.X - origin.X) * outward.X + (q.Y - origin.Y) * outward.Y);
        (double U0, double V0, double U1, double V1)? Box((Xyz A, Xyz B, Xyz C) tr)
        {
            P2[] t = [Local(tr.A), Local(tr.B), Local(tr.C)];
            double u0 = Math.Max(0, t.Min(q => q.X)), u1 = Math.Min(width, t.Max(q => q.X));
            double v0 = Math.Max(Adjoin, t.Min(q => q.Y)), v1 = Math.Min(length, t.Max(q => q.Y));
            return u0 <= u1 + 1e-9 && v0 <= v1 + 1e-9 ? (u0, v0, Math.Max(u0, u1), Math.Max(v0, v1)) : null;
        }
        // only the triangles near the landing are looked at, each ground's record kept (a subdivision's host is found by it)
        var near = new Grounds { By = set.By };
        foreach (var (g, triangles) in set.Each)
            near.Each.Add((g, triangles.Where(t => Box(t) is not null).ToList()));
        near.Existing.AddRange(set.Existing.Where(t => Box(t) is not null));
        if (near.Each.Sum(g => g.Triangles.Count) + near.Existing.Count > MaxNear)
        {
            why = I($"the ground is drawn too finely near its landing to read it (over {MaxNear} triangles near it, its solid's bottom and sides counted)");
            return null;
        }
        List<P2> ToLanding((Xyz A, Xyz B, Xyz C) tr)
        {
            List<P2> poly = [Local(tr.A), Local(tr.B), Local(tr.C)];
            foreach (var (n, c) in new[] { (new P2(1, 0), 0.0), (new P2(-1, 0), -width), (new P2(0, 1), Adjoin), (new P2(0, -1), -length) })
                poly = Clip(poly, n, c);
            return poly;
        }
        var grounds = new HashSet<(Xyz A, Xyz B, Xyz C)>();
        // the grid: every place has one ground, and with the phases deciding an existing ground under it
        // (a shorter landing, GOD-249 skeptic A: its own rows and every row the 44 in landing's grid has within it, so a
        // hole the 44 in reading sees within 36 in is never missed by the 36 in one)
        IEnumerable<double> Rows(double to)
        {
            var n = (int)Math.Ceiling((to - Adjoin) / Grid);
            return Enumerable.Range(0, n + 1).Select(j => Adjoin + (to - Adjoin) * j / n);
        }
        var rows = Rows(length).Concat(length < Landing ? Rows(Landing).Where(v => v <= length + 1e-9) : []).Distinct().ToList();
        int nu = (int)Math.Ceiling(width / Grid);
        for (var i = 0; i <= nu; i++)
            foreach (var v in rows)
            {
                var at = Plan(new P2(width * i / nu, v));
                if (Top(near, at, there, out _, out why) is not { } top)
                    return null;
                if (!Replaces(near, at))
                {
                    why = "the phases show a finished ground only where it replaces the existing ground, and no existing ground is drawn under all of its landing, so it isn't read";
                    return null;
                }
                grounds.Add(top.Triangle);
            }
        // and each triangle that is the ground at the middle of its own part of the landing (a small one between the
        // grid's places): there, every triangle over it is near (review round 4: at the whole triangle's middle, far
        // off, a solid's big bottom triangle found nothing over it and was taken, the landing read 5 ft low)
        foreach (var (_, triangles) in near.Each)
            foreach (var tr in triangles)
            {
                var part = ToLanding(tr);
                if (part.Count < 3 || Math.Abs(PlanGeometry.SignedArea(part)) < 1e-12)
                    continue;
                var mid = Plan(new P2(part.Average(q => q.X), part.Average(q => q.Y)));
                if (Top(near, mid, there, out _, out _) is { } top && top.Triangle == tr)
                    grounds.Add(tr);
            }
        var low = double.PositiveInfinity;
        foreach (var tr in grounds)
        {
            // its part of the landing (the triangle cut to the rectangle, both convex): the plane, plus the fall, linear
            // over it, is lowest and highest at its corners, never read past the triangle's own edges (review round 4:
            // its corners past the door's ends, or its plane past its edges, refused ordinary slopes)
            var part = ToLanding(tr);
            foreach (var q in part)
            {
                var z = Plane(tr, Plan(q));
                low = Math.Min(low, z + q.Y * LandingSlope);
                high = Math.Max(high, z);
            }
        }
        return double.IsFinite(low) ? low : null;
    }

    /// <summary>The polygon cut to the half-plane n·q ≥ c (Sutherland-Hodgman; convex stays convex).</summary>
    private static List<P2> Clip(List<P2> poly, P2 n, double c)
    {
        var kept = new List<P2>();
        for (var i = 0; i < poly.Count; i++)
        {
            P2 a = poly[i], b = poly[(i + 1) % poly.Count];
            double da = n.X * a.X + n.Y * a.Y - c, db = n.X * b.X + n.Y * b.Y - c;
            if (da >= 0)
                kept.Add(a);
            if (da >= 0 != db >= 0)
            {
                var t = da / (da - db);
                kept.Add(new P2(a.X + t * (b.X - a.X), a.Y + t * (b.Y - a.Y)));
            }
        }
        return kept;
    }

    /// <summary>The spacing of the places a door's landing is read at for holes and two grounds
    /// (<see cref="LandingLow"/>): 2 in; a hole that fits between its places (up to about 2.8 in across) is not seen (said
    /// in the description format and the derived door's reading).</summary>
    public const double Grid = 2.0 / 12;

    /// <summary>The most triangles near a door's landing that are read (<see cref="LandingLow"/>): far more than a
    /// Toposolid's mesh gives over 44 in by a door's width (a 1 ft mesh, about 30); past it the landing isn't read,
    /// never guessed.</summary>
    private const int MaxNear = 5000;

    /// <summary>Where along the segment <paramref name="a"/> + x <paramref name="d"/> (x from 0 to 1) it crosses the
    /// edge <paramref name="u"/> to <paramref name="v"/> in plan, or null (apart, or parallel: a parallel edge's ends
    /// are other edges' crossings). Worked out about <paramref name="a"/>, for survey-scale coordinates.</summary>
    private static double? Crossing(P2 a, P2 d, Xyz u, Xyz v)
    {
        double wx = u.X - a.X, wy = u.Y - a.Y, ex = v.X - u.X, ey = v.Y - u.Y;
        var den = d.X * ey - d.Y * ex;
        if (Math.Abs(den) < 1e-15)
            return null;
        var x = (wx * ey - wy * ex) / den;
        var s = (wx * d.Y - wy * d.X) / den;
        const double Edge = 1e-9;
        return x < -Edge || x > 1 + Edge || s < -Edge || s > 1 + Edge ? null : Math.Clamp(x, 0, 1);
    }

    private static string Where(double d) => d <= Adjoin + 1e-9 ? "just outside it" : I($"{d:0.##} ft outside it");

    /// <summary>The finished ground's top at a plan point (shared): the highest triangle over it; null, with why, where
    /// no ground is drawn there, or two grounds are (a subdivision over its own host excepted: its top counts).</summary>
    internal static double? Ground(Grounds set, P2 at, string where, out string? by, out string? why) =>
        Top(set, at, where, out by, out why)?.Z;

    /// <summary><see cref="Ground"/>, with the triangle the ground is read from.</summary>
    private static (double Z, (Xyz A, Xyz B, Xyz C) Triangle)? Top(Grounds set, P2 at, string where, out string? by, out string? why)
    {
        by = why = null;
        var hits = new List<(GroundRecord G, double Z, (Xyz, Xyz, Xyz) T)>();
        foreach (var (g, triangles) in set.Each)
        {
            (double Z, (Xyz, Xyz, Xyz) T)? best = null;
            foreach (var tr in triangles)
                if (Height(tr.A, tr.B, tr.C, at) is { } z && (best is null || z > best.Value.Z))
                    best = (z, tr);
            if (best is { } found)
                hits.Add((g, found.Z, found.T));
        }
        if (hits.Count == 0)
        {
            why = $"no finished ground is drawn {where} (past the Toposolid's edge, or cut out of it)";
            return null;
        }
        var highest = hits.MaxBy(h => h.Z);
        foreach (var (g, z, _) in hits.Where(h => h.G != highest.G))
        {
            // a subdivision on its host: its top is the ground; one level with it (an older topography's subregion lies
            // on its host's surface, review round 2) may come out the lower by drawing noise
            if (Hosts(set, g, highest.G) || (Hosts(set, highest.G, g) && highest.Z - z <= S))
                continue;
            why = $"two grounds are drawn {where} ({Named(highest.G)} at {Feet(highest.Z)}, {Named(g)} at {Feet(z)}), so which is the ground isn't known";
            return null;
        }
        by = highest.G.UniqueId;
        return (highest.Z, highest.T);
    }

    /// <summary>The ground's elevation at <paramref name="at"/> (internal coordinates) for a spot grade placed there,
    /// by <see cref="Top"/>'s own rule over every ground of the design checked (the highest; a subdivision's top over its
    /// host), or null with why: the grounds couldn't be listed, a ground of the design couldn't be read (whether it lies
    /// there isn't known), none lies there, or two do (a survey Toposolid kept under a regrade, higher where the site is
    /// cut; a subdivision on its own host aside), so which is the finished ground isn't known (review round 5; the
    /// clicked ground's own top alone sat below a subdivision on it: skeptic, after the live check of 2026-12-25).</summary>
    internal static double? SpotAt(RevitModel model, IReadOnlyList<GroundRecord>? grounds, P2 at, out string? why,
                                   out bool two, IReadOnlyList<InteriorLink>? links = null, int coordination = 0,
                                   string where = "where you clicked")
    {
        ArgumentNullException.ThrowIfNull(model);
        why = null;
        two = false;
        if (grounds is null)
        {
            why = "the grounds of the model couldn't be listed";
            return null;
        }
        // ground in a linked model isn't read (nor clickable): a link over the click, or with no box to place it by, or
        // a coordination model, may hold the finished ground there, so the host's Toposolid there isn't known to be it
        // (skeptic, 2026-12-25: a placeholder Toposolid under a linked civil site model; as Outside's own rule)
        if (coordination > 0)
        {
            why = "a coordination model is linked, and what is in it isn't read, so whether the finished ground is in it isn't known";
            return null;
        }
        if ((links ?? []).FirstOrDefault(l => l.Box is null || Covers(l.Box, at)) is { } link)
        {
            why = link.Box is null
                ? $"the linked model \"{link.Name}\" has no box to place it by, and what is in a link isn't read, so whether the finished ground is in it isn't known"
                : $"the linked model \"{link.Name}\" reaches over {where}, and what is in a link isn't read, so whether the finished ground there is in it isn't known";
            return null;
        }
        var drawn = Drawn(model, grounds);
        if (drawn.FirstOrDefault(g => g.Triangles is not { Count: > 0 }) is { } unread)
        {
            why = $"the shape of the ground {Named(unread)} couldn't be read, so the ground there isn't known";
            return null;
        }
        var set = new Grounds();
        foreach (var g in drawn)
            set.Each.Add((g, g.Triangles!.Select(x => (x.A, x.B, x.C)).ToList()));
        if (!set.Each.Any(e => e.Triangles.Any(t => Height(t.A, t.B, t.C, at) is not null)))
        {
            why = $"no ground is drawn {where} (past the Toposolid's edge, or cut out of it)";
            return null;
        }
        var hits = set.Each.Select(e => e.Triangles.Select(t => Height(t.A, t.B, t.C, at)).Max()).OfType<double>().ToList();
        if (Top(set, at, where, out _, out why) is not { } top)
        {
            two = hits.Count > 1;
            return null;
        }
        // a subdivision lying up to 1/16 in under its host (drawing noise, Top lets it through) is placed at the lower:
        // never above any ground drawn there (skeptic, 2026-12-25)
        return Math.Min(top.Z, hits.Where(h => top.Z - h <= S).Min());
    }

    /// <summary>The grounds of the design checked: never demolished, never in an option left out (one rule for the
    /// openings' reader and the spot grades placed: <see cref="Of"/>, <see cref="SpotAt"/>).</summary>
    internal static List<GroundRecord> Drawn(RevitModel model, IEnumerable<GroundRecord> grounds) =>
        grounds.Where(g => SiteReader.InDesignChecked(model, g.PhaseDemolished, g.DesignOption)).ToList();

    /// <summary>Whether a box (internal coordinates, with its own placement) covers <paramref name="at"/> in plan,
    /// within 1/16 in.</summary>
    private static bool Covers(RevitBox b, P2 at)
    {
        var box = Box3.Turned(b.Min, b.Max, b.Transform ?? Transform3.Identity);
        return at.X >= box.Min.X - S && at.X <= box.Max.X + S && at.Y >= box.Min.Y - S && at.Y <= box.Max.Y + S;
    }

    /// <summary>Whether <paramref name="host"/> is <paramref name="sub"/>'s host, or its host's, and so on.</summary>
    private static bool Hosts(Grounds set, GroundRecord host, GroundRecord sub)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var h = sub.Host; h is not null && seen.Add(h); h = set.Each.FirstOrDefault(x => x.Record.UniqueId == h).Record?.Host)
            if (h == host.UniqueId)
                return true;
        return false;
    }

    /// <summary>The height of the triangle over a plan point, or null where the point isn't over it (its edges
    /// included) or it stands on edge. Worked out about the point, so survey-scale coordinates keep their
    /// precision.</summary>
    internal static double? Height(Xyz a, Xyz b, Xyz c, P2 at) => Weights(a, b, c, at, bounded: true);

    /// <summary>The triangle's plane's height over a plan point, anywhere (its stretch's ends, on its edges).</summary>
    private static double Plane((Xyz A, Xyz B, Xyz C) t, P2 at) => Weights(t.A, t.B, t.C, at, bounded: false) ?? double.NaN;

    private static double? Weights(Xyz a, Xyz b, Xyz c, P2 at, bool bounded)
    {
        double ax = a.X - at.X, ay = a.Y - at.Y, bx = b.X - at.X, by = b.Y - at.Y, cx = c.X - at.X, cy = c.Y - at.Y;
        var area = (bx - ax) * (cy - ay) - (cx - ax) * (by - ay);
        if (Math.Abs(area) < 1e-12)
            return null;                                     // on edge in plan: a wall of the solid, no top here
        // the point's barycentric weights: (0,0) inside the triangle, each weight 0 or more (edges included)
        var wa = (bx * cy - cx * by) / area;
        var wb = (cx * ay - ax * cy) / area;
        var wc = (ax * by - bx * ay) / area;
        const double Edge = -1e-9;
        if (bounded && (wa < Edge || wb < Edge || wc < Edge))
            return null;
        return wa * a.Z + wb * b.Z + wc * c.Z;
    }

    /// <summary>Whether an element's or a link's box (shared, around all 8 corners: only ever bigger) meets the plan rectangle
    /// <paramref name="outside"/> (four corners in order) and reaches above <paramref name="ground"/> (the lowest
    /// ground found there), below the opening's top: something that may stand over the ground outside it.</summary>
    private static bool Over(RevitModel model, RevitBox b, P2[] outside, double ground, double top)
    {
        var box = Box3.Turned(b.Min, b.Max, model.InternalToShared.After(b.Transform ?? Transform3.Identity));
        if (box.Max.Z <= ground + S || box.Min.Z >= top)
            return false;
        // the two shapes meet unless one of the four directions (the plan's two, the rectangle's two) sets them apart;
        // worked out about the rectangle's first corner, for survey-scale coordinates
        var o = outside[0];
        P2[] square = [new(box.Min.X - o.X, box.Min.Y - o.Y), new(box.Max.X - o.X, box.Min.Y - o.Y),
                       new(box.Max.X - o.X, box.Max.Y - o.Y), new(box.Min.X - o.X, box.Max.Y - o.Y)];
        var rect = outside.Select(c => c - o).ToArray();
        foreach (var axis in new[] { new P2(1, 0), new P2(0, 1), rect[1] - rect[0], rect[3] - rect[0] })
        {
            var size = Math.Sqrt(axis.X * axis.X + axis.Y * axis.Y);
            if (size < 1e-12)
                continue;
            double Along(P2 c) => (c.X * axis.X + c.Y * axis.Y) / size;
            if (square.Max(Along) + S < rect.Min(Along) || rect.Max(Along) + S < square.Min(Along))
                return false;
        }
        return true;
    }

    private static string Feet(double z) => I($"{z:0.###} ft");

    private static string I(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);
}
