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
        var drawn = (model.Interior?.Grounds ?? [])
            .Where(g => SiteReader.InDesignChecked(model, g.PhaseDemolished, g.DesignOption)).ToList();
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

    /// <summary>The ground outside the opening (shared, ft): at one end, the middle and the other end, and the highest
    /// and lowest along its width where they are neither; or null with why. <paramref name="evidence"/> takes every
    /// sample read.</summary>
    internal static JsonArray? Outside(RevitModel model, Grounds set, OpeningRecord rec, string? room, string what,
                                     Dictionary<string, InteriorReader.RoomPlan> plans,
                                     List<(EnclosedArea Area, string Id, List<P2>? Outline)> unknown, JsonObject evidence,
                                     out string? why) =>
        Outside(model, set, rec, room, what, plans, unknown, evidence, out why, out _);

    /// <summary><see cref="Outside(RevitModel, Grounds, OpeningRecord, string?, string, Dictionary{string, InteriorReader.RoomPlan}, List{ValueTuple{EnclosedArea, string, List{P2}}}, JsonObject, out string?)"/>,
    /// and for a door its landing (<see cref="LandingLow"/>; <c>openings[].landing_low</c>), null where it isn't read
    /// (its ground still sent; why kept in the evidence).</summary>
    internal static JsonArray? Outside(RevitModel model, Grounds set, OpeningRecord rec, string? room, string what,
                                     Dictionary<string, InteriorReader.RoomPlan> plans,
                                     List<(EnclosedArea Area, string Id, List<P2>? Outline)> unknown, JsonObject evidence,
                                     out string? why, out double? landing)
    {
        landing = null;
        why = set.Why;
        if (why is not null)
            return null;
        if (room is null || !plans.TryGetValue(room, out var mine))
        {
            why = "its room's floor isn't read, so which side of its wall is outside isn't known";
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
        // what may stand over the ground outside it: never the opening itself, its own wall or a ground; an element with
        // no box can't be placed, so it may stand anywhere
        var around = rec.Around.Where(e => e.UniqueId != rec.UniqueId && e.UniqueId != rec.Host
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
                if (Ground(set, at, where, out var by, out why) is not { } z)
                    return null;
                if (!Replaces(set, at))
                {
                    why = $"the phases show a finished ground only where it replaces the existing ground, and no existing ground is drawn {where}, so it isn't read there";
                    return null;
                }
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
        // a door's landing, out to 44 in (GOD-246): never refusing its ground, only leaving its landing unread
        if (what == "door")
        {
            landing = LandingLow(set, At(lo, 0), p.Along, outward, hi - lo, out var no, out var high);
            // the ground rising anywhere over its landing, between the places read out to 6 ft (review round 1: a mound
            // 2.5 ft out unseen): never a landing at grade, as the ground rising away from the face isn't read at all
            if (landing is not null && high > along.High + S)
            {
                landing = null;
                no = I($"the ground over its landing rises {(high - along.High) * 12:0.##} in above the ground at its face, so it isn't a landing at grade");
            }
            evidence["ground"]!["landing_low"] = landing is { } l ? l : no;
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

    /// <summary>The lowest finished ground over a door's landing, each place's raised by the fall an exterior landing
    /// may have that far out (<see cref="LandingSlope"/>): over the rectangle <paramref name="width"/> along the wall
    /// from <paramref name="origin"/> (the face, at one end of the door), from <see cref="Adjoin"/> to
    /// <see cref="Landing"/> out. Exact: each ground triangle's piece of the rectangle is cut along the edges of every
    /// other triangle over it (another ground, a subdivision on its host, a solid's bottom under its top; the existing
    /// ground's where the phases decide) into convex pieces, over each of which one triangle is the ground or another is
    /// (<see cref="Top"/>, read at its middle), and the ground plus the fall, linear over a piece, is lowest at one of its
    /// corners. Two grounds over any of it, ground missing from any of it (a hole, past the Toposolid's edge: the pieces
    /// whose own triangle is the ground fall short of the rectangle), with the phases deciding no existing ground under
    /// any of it (<see cref="Replaces"/>), or more than <see cref="MaxNear"/> triangles or pieces there leave it unread
    /// (null, with why). <paramref name="high"/>: its highest ground, with no fall.</summary>
    internal static double? LandingLow(Grounds set, P2 origin, P2 along, P2 outward, double width, out string? why,
                                       out double high)
    {
        why = null;
        high = double.NegativeInfinity;
        const string there = "over its landing (within 44 in of its face)";
        if (width <= 1e-9)
        {
            why = "its width isn't known, so its landing isn't read";
            return null;
        }
        P2 Plan(P2 l) => new(origin.X + l.X * along.X + l.Y * outward.X, origin.Y + l.X * along.Y + l.Y * outward.Y);
        P2 Local(Xyz q) => new((q.X - origin.X) * along.X + (q.Y - origin.Y) * along.Y,
                               (q.X - origin.X) * outward.X + (q.Y - origin.Y) * outward.Y);
        bool Near((Xyz A, Xyz B, Xyz C) tr)
        {
            P2[] t = [Local(tr.A), Local(tr.B), Local(tr.C)];
            return !(t.Max(q => q.X) < -1e-9 || t.Min(q => q.X) > width + 1e-9
                     || t.Max(q => q.Y) < Adjoin - 1e-9 || t.Min(q => q.Y) > Landing + 1e-9);
        }
        // only the triangles near the landing are looked at again (review round 2: every cell read the whole site's), each
        // ground's record kept (a subdivision's host is found by it)
        var near = new Grounds { By = set.By };
        foreach (var (g, triangles) in set.Each)
            near.Each.Add((g, triangles.Where(Near).ToList()));
        near.Existing.AddRange(set.Existing.Where(Near));
        var all = near.Each.SelectMany(g => g.Triangles.Select(tr => (g.Record.UniqueId, Tr: tr))).ToList();
        var under = near.By == "phases" ? near.Existing : [];
        if (all.Count + under.Count > MaxNear)
        {
            why = I($"the ground is drawn too finely over its landing to read it exactly (over {MaxNear} triangles near it, its solid's bottom and sides counted)");
            return null;
        }
        // each triangle's piece of the landing, cut along the edges of every other triangle over it (another ground, a
        // subdivision, a solid's bottom; the existing ground's where the phases decide: a hole in it seen), so that over
        // each cut piece one triangle is the ground or none is, read at its middle (review round 2: never one piece
        // judged whole, nor the landing cut along every edge's whole line, whose pieces grow as its square)
        List<P2> Of((Xyz A, Xyz B, Xyz C) tr) => [Local(tr.A), Local(tr.B), Local(tr.C)];
        // where two triangles' planes are at one height, in plan (local), as a segment spanning the box; null where
        // they are parallel (or one is on edge in plan)
        (P2 A, P2 B)? PlanesMeet((Xyz A, Xyz B, Xyz C) t, (Xyz A, Xyz B, Xyz C) u, (double X0, double Y0, double X1, double Y1) box)
        {
            double F(P2 q) => Plane(t, Plan(q)) - Plane(u, Plan(q));
            double f0 = F(new P2(0, 0)), fx = F(new P2(1, 0)) - f0, fy = F(new P2(0, 1)) - f0;
            var g = fx * fx + fy * fy;
            if (double.IsNaN(g) || g < 1e-18)
                return null;
            var p0 = new P2(-f0 * fx / g, -f0 * fy / g);
            var dir = new P2(-fy / Math.Sqrt(g), fx / Math.Sqrt(g));
            var reach = Math.Abs(p0.X) + Math.Abs(p0.Y) + Math.Abs(box.X0) + Math.Abs(box.X1) + Math.Abs(box.Y0) + Math.Abs(box.Y1) + 1;
            return (new P2(p0.X - reach * dir.X, p0.Y - reach * dir.Y), new P2(p0.X + reach * dir.X, p0.Y + reach * dir.Y));
        }
        static (double X0, double Y0, double X1, double Y1) Box(List<P2> q) =>
            (q.Min(p => p.X), q.Min(p => p.Y), q.Max(p => p.X), q.Max(p => p.Y));
        var rect = new List<P2> { new(0, Adjoin), new(width, Adjoin), new(width, Landing), new(0, Landing) };
        var shapes = all.Select(x => Of(x.Tr)).Concat(under.Select(Of)).ToList();
        var boxes = shapes.Select(Box).ToList();
        double low = double.PositiveInfinity, covered = 0;
        var total = 0;
        for (var k = 0; k < all.Count; k++)
        {
            var (id, tr) = all[k];
            if (Math.Abs(PlanGeometry.SignedArea(shapes[k])) < 1e-12)
                continue;                                        // on edge in plan: a side of the solid
            var piece = Inside(rect, shapes[k]);
            if (piece.Count < 3 || Math.Abs(PlanGeometry.SignedArea(piece)) < 1e-12)
                continue;
            var pieces = new List<List<P2>> { piece };
            var bp = Box(piece);
            for (var m = 0; m < shapes.Count; m++)
            {
                if (m == k || boxes[m].X1 < bp.X0 || boxes[m].X0 > bp.X1 || boxes[m].Y1 < bp.Y0 || boxes[m].Y0 > bp.Y1)
                    continue;
                for (var e = 0; e < 3; e++)
                    pieces = Cut(pieces, shapes[m][e], shapes[m][(e + 1) % 3]);
                // and along where the two grounds' planes cross (review round 3: a subdivision level with its host to
                // within 1/16 in, whose plane crosses its host's, is the ground on one side and not the other)
                if (m < all.Count && PlanesMeet(tr, all[m].Tr, bp) is { } line)
                    pieces = Cut(pieces, line.A, line.B);
                if (pieces.Count > MaxNear)
                {
                    why = I($"the ground is drawn too finely over its landing to read it exactly (over {MaxNear} pieces there)");
                    return null;
                }
            }
            if ((total += pieces.Count) > MaxPieces)
            {
                why = I($"the ground is drawn too finely over its landing to read it exactly (over {MaxPieces} pieces there)");
                return null;
            }
            foreach (var cell in pieces)
            {
                var mid = new P2(cell.Average(q => q.X), cell.Average(q => q.Y));
                if (Top(near, Plan(mid), there, out var by, out why) is not { } top)
                    return null;                                 // two grounds over it
                // the ground there is this very triangle: the first of its ground's drawn the same and at its height
                // (review round 3: one drawn twice, the same by value, was counted twice, and could hide a hole)
                if (by != id || all.FindIndex(x => x.UniqueId == by && x.Tr == top.Triangle) != k)
                    continue;                                    // another triangle is the ground there
                covered += Math.Abs(PlanGeometry.SignedArea(cell));
                foreach (var q in cell.Append(mid))
                {
                    if (!Replaces(near, Plan(q)))
                    {
                        why = "the phases show a finished ground only where it replaces the existing ground, and no existing ground is drawn under all of its landing, so it isn't read";
                        return null;
                    }
                    var z = Plane(tr, Plan(q));
                    low = Math.Min(low, z + q.Y * LandingSlope);
                    high = Math.Max(high, z);
                }
            }
        }
        // each place of the landing is in one piece whose own triangle is the ground there, or in none: the pieces cover
        // the landing exactly where a ground is drawn
        var area = width * (Landing - Adjoin);
        if (covered > area * (1 + 1e-9) + 1e-9)
        {
            why = "more than one ground is counted over its landing, so it isn't read";
            return null;
        }
        if (covered < area * (1 - 1e-9) - 1e-9)
        {
            why = I($"no finished ground is drawn over all of its landing ({covered:0.##} of {area:0.##} sq ft within 44 in of its face: past the Toposolid's edge, or cut out of it)");
            return null;
        }
        return low;
    }

    /// <summary>The convex polygon <paramref name="poly"/> cut to the triangle <paramref name="t"/>.</summary>
    private static List<P2> Inside(List<P2> poly, List<P2> t)
    {
        var turn = PlanGeometry.SignedArea(t) >= 0 ? 1 : -1;
        for (var e = 0; e < 3 && poly.Count >= 3; e++)
        {
            P2 a = t[e], b = t[(e + 1) % 3];
            var n = new P2(-(b.Y - a.Y) * turn, (b.X - a.X) * turn);    // toward the triangle's inside
            poly = Clip(poly, n, n.X * a.X + n.Y * a.Y);
        }
        return poly;
    }

    /// <summary>Each convex piece the segment <paramref name="a"/> to <paramref name="b"/> crosses, cut in two along its line.</summary>
    private static List<List<P2>> Cut(List<List<P2>> pieces, P2 a, P2 b)
    {
        var d = b - a;
        var size = Math.Sqrt(d.X * d.X + d.Y * d.Y);
        if (size < 1e-9)
            return pieces;
        var n = new P2(-d.Y / size, d.X / size);
        var c = n.X * a.X + n.Y * a.Y;
        var next = new List<List<P2>>(pieces.Count + 2);
        foreach (var cell in pieces)
        {
            var side = cell.Select(q => n.X * q.X + n.Y * q.Y - c).ToList();
            if (side.All(x => x >= -1e-9) || side.All(x => x <= 1e-9) || !Crosses(cell, a, b))
            {
                next.Add(cell);
                continue;
            }
            foreach (var half in new[] { Clip(cell, n, c), Clip(cell, new P2(-n.X, -n.Y), -c) })
                if (half.Count >= 3 && Math.Abs(PlanGeometry.SignedArea(half)) > 1e-12)
                    next.Add(half);
        }
        return next;
    }

    /// <summary>Whether the segment <paramref name="a"/> to <paramref name="b"/> passes through the convex polygon's
    /// inside (Cyrus-Beck: the part of it left after each of the polygon's sides, any length at all).</summary>
    private static bool Crosses(List<P2> poly, P2 a, P2 b)
    {
        double t0 = 0, t1 = 1;
        var d = b - a;
        var turn = PlanGeometry.SignedArea(poly) >= 0 ? 1 : -1;
        for (var i = 0; i < poly.Count; i++)
        {
            P2 p = poly[i], q = poly[(i + 1) % poly.Count];
            var e = q - p;
            var inward = new P2(-e.Y * turn, e.X * turn);            // toward the polygon's inside
            var num = inward.X * (a.X - p.X) + inward.Y * (a.Y - p.Y);
            var den = inward.X * d.X + inward.Y * d.Y;
            if (Math.Abs(den) < 1e-15)
            {
                if (num < 0)
                    return false;                                   // parallel, outside this side
                continue;
            }
            var t = -num / den;
            if (den > 0)
                t0 = Math.Max(t0, t);
            else
                t1 = Math.Min(t1, t);
            if (t0 > t1 + 1e-12)
                return false;
        }
        return t1 - t0 > 1e-12;
    }

    /// <summary>The most triangles over a door's landing, or pieces of one triangle's part of it, that are read
    /// (<see cref="LandingLow"/>): far more than a Toposolid's mesh gives over 44 in by a door's width (a 1 ft mesh,
    /// about 30); past it the landing isn't read, never guessed.</summary>
    private const int MaxNear = 5000;

    /// <summary>The most pieces a door's landing is cut into in all (<see cref="LandingLow"/>; review round 3: each
    /// triangle's alone was capped), each read against the triangles near it.</summary>
    private const int MaxPieces = 20000;

    /// <summary>The convex polygon cut to the half-plane n·q ≥ c (Sutherland-Hodgman).</summary>
    private static List<P2> Clip(List<P2> poly, P2 n, double c)
    {
        var kept = new List<P2>();
        for (var i = 0; i < poly.Count; i++)
        {
            P2 a = poly[i], b = poly[(i + 1) % poly.Count];
            double da = n.X * a.X + n.Y * a.Y - c, db = n.X * b.X + n.Y * b.Y - c;
            if (da >= 0)
                kept.Add(a);
            if ((da >= 0) != (db >= 0))
            {
                var t = da / (da - db);
                kept.Add(new P2(a.X + t * (b.X - a.X), a.Y + t * (b.Y - a.Y)));
            }
        }
        return kept;
    }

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
