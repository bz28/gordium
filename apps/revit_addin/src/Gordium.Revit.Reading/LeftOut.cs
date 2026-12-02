using System.Text.Json;
using System.Text.Json.Nodes;
using Gordium.Worker;

namespace Gordium.Revit.Reading;

/// <summary>The worker's answer for one object sent to <c>objects.left_out</c>.</summary>
/// <param name="Id">The object's id, as sent.</param>
/// <param name="LeftOut">Left out of the check (on the lot, or with no box to tell).</param>
/// <param name="Touching">May be part of the house; null when it has no box (it counts as touching).</param>
public readonly record struct LeftOutDecision(string Id, bool LeftOut, bool? Touching);

/// <summary>Who decides which objects are left out and which touch the house: the worker's session command
/// <c>objects.left_out</c> (host_core/left_out.py), the one copy of those rules every host uses. The reader never
/// decides them itself.</summary>
public interface ILeftOutAsker
{
    /// <summary>One decision per object, in the order sent. What each argument holds: host_core/left_out.py.</summary>
    Task<IReadOnlyList<LeftOutDecision>> AskAsync(JsonObject? lot, JsonArray objects, JsonArray buildings,
                                                  JsonObject definitions, CancellationToken cancel);
}

/// <summary><see cref="ILeftOutAsker"/> over a running worker (<see cref="WorkerClient.LeftOutAsync"/>). Revit's
/// internal unit is the foot, so <c>feet_per_unit</c> is always 1. An object's plan points are sent only where the
/// worker reads them (<see cref="PointsWhereRead"/>; GOD-6: on the permit models nearly all of the question's 8 to 15
/// s was sending points never read); <paramref name="allPoints"/> sends every one (the tests that show the answers are
/// the same).</summary>
public sealed class WorkerLeftOut(WorkerClient worker, bool allPoints = false) : ILeftOutAsker
{
    /// <summary>How far into the lot an object must reach to be on it (ft): host_core.left_out.ON_LOT_REACH.</summary>
    public const double OnLotReach = 0.1;

    /// <summary>The foot added to <see cref="OnLotReach"/> before an object's points are left unsent: far more than any
    /// rounding of a box or a lot, so an object whose points the worker reads always has them.</summary>
    public const double PointsMargin = 1.0;

    public async Task<IReadOnlyList<LeftOutDecision>> AskAsync(JsonObject? lot, JsonArray objects, JsonArray buildings,
                                                               JsonObject definitions, CancellationToken cancel)
    {
        var sent = allPoints ? objects : PointsWhereRead(lot, objects);
        var answer = await worker.LeftOutAsync(lot, sent, buildings, definitions, 1.0, cancel).ConfigureAwait(false);
        return Read(objects, answer.Get("left_out"), answer.Get("touching"));   // a refused part throws: never "none"
    }

    /// <summary>The objects as the worker reads them: each object's plan points kept only when it reads them
    /// (host_core.left_out.left_out_decisions: a lot is sent, and the object's plan box comes within ON_LOT_REACH of
    /// the lot's box, grown to hold its ring: box_near_lot), here with <see cref="PointsMargin"/> to spare; every
    /// other field as sent. No lot: no points (nothing is outlined). An object with no box of 6 numbers keeps its
    /// points (the worker decides what it has). The answers are the same either way (LeftOutPointsTests).</summary>
    public static JsonArray PointsWhereRead(JsonObject? lot, JsonArray objects)
    {
        ArgumentNullException.ThrowIfNull(objects);
        var near = LotBox(lot);
        var sent = new JsonArray();
        foreach (var node in objects)
        {
            if (node is not JsonObject o || !o.ContainsKey("points") || (near is { } lotBox && !Far(o["box"], lotBox)))
            {
                // near the lot: the worker outlines it, so only its outline's corners are sent (Outline), when that
                // gives the worker the very outline all of its points give
                var copy = node?.DeepClone();
                if (copy is JsonObject c && c["points"] is JsonArray all && Outline(all) is { } corners)
                    c["points"] = corners;
                sent.Add(copy);
                continue;
            }
            var kept = new JsonObject();
            foreach (var (key, value) in o)
                if (key != "points")
                    kept[key] = value?.DeepClone();
            sent.Add(kept);
        }
        return sent;
    }

    /// <summary>The fewest points that give the worker an object's outline exactly: host_core.left_out reads an
    /// object's points only as their convex hull (reaches_into_lot: <c>_hull(points)</c>, Andrew's monotone chain on
    /// the sorted distinct points), so the hull's own corners are sent instead of every point (up to 50,000 an object:
    /// 365 Connecticut's left-out question took about 15 s outlining them in plain Python). <see cref="Hull"/> is that
    /// function step for step, in the same double arithmetic, so the corners are the worker's own; they are sent only
    /// when the hull of the corners alone is the very same hull, to the bit and in the same order (checked here, for
    /// each object), else every point is (null). Null too for fewer than 4 points, or any point that isn't two finite
    /// numbers (the worker then refuses or reads them as sent).</summary>
    public static JsonArray? Outline(JsonArray points)
    {
        ArgumentNullException.ThrowIfNull(points);
        if (points.Count < 4)
            return null;
        var read = new List<(double X, double Y)>(points.Count);
        try
        {
            foreach (var p in points)
            {
                if (p is not JsonArray { Count: 2 } xy)
                    return null;
                double x = xy[0]!.GetValue<double>(), y = xy[1]!.GetValue<double>();
                if (!double.IsFinite(x) || !double.IsFinite(y))
                    return null;
                read.Add((x, y));
            }
        }
        catch (Exception e) when (e is InvalidOperationException or FormatException or NullReferenceException)
        {
            return null;
        }
        var hull = Hull(read);
        if (hull.Count >= read.Count || !Hull(hull).SequenceEqual(hull))
            return null;
        return new JsonArray(hull.Select(h => (JsonNode)new JsonArray(h.X, h.Y)).ToArray());
    }

    /// <summary>host_core.left_out._hull, step for step: the distinct points sorted by x then y, the lower chain then
    /// the upper, a point dropped whenever the turn it makes is not to the left (<c>&lt;= 0</c>), counterclockwise.</summary>
    public static List<(double X, double Y)> Hull(IReadOnlyList<(double X, double Y)> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        var sorted = points.OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
        var pts = new List<(double X, double Y)>(sorted.Count);
        foreach (var p in sorted)
            if (pts.Count == 0 || pts[^1].X != p.X || pts[^1].Y != p.Y)
                pts.Add(p);
        if (pts.Count < 3)
            return pts;
        static double Turn((double X, double Y) o, (double X, double Y) a, (double X, double Y) b) =>
            (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
        var lower = new List<(double X, double Y)>();
        foreach (var p in pts)
        {
            while (lower.Count >= 2 && Turn(lower[^2], lower[^1], p) <= 0)
                lower.RemoveAt(lower.Count - 1);
            lower.Add(p);
        }
        var upper = new List<(double X, double Y)>();
        for (var i = pts.Count - 1; i >= 0; i--)
        {
            var p = pts[i];
            while (upper.Count >= 2 && Turn(upper[^2], upper[^1], p) <= 0)
                upper.RemoveAt(upper.Count - 1);
            upper.Add(p);
        }
        return [.. lower.Take(lower.Count - 1), .. upper.Take(upper.Count - 1)];
    }

    /// <summary>The lot's plan box (its sent box grown to hold its ring, as the worker grows it), grown by the reach
    /// and the margin; null for no lot, or one whose box or ring can't be read here (then every object keeps its
    /// points: the worker decides).</summary>
    private static (double X0, double Y0, double X1, double Y1)? LotBox(JsonObject? lot)
    {
        if (lot is null)
            return null;
        try
        {
            if (lot["box"] is not JsonArray { Count: 4 } b || lot["ring"] is not JsonArray { Count: > 0 } ring)
                return (double.NegativeInfinity, double.NegativeInfinity, double.PositiveInfinity, double.PositiveInfinity);
            double x0 = b[0]!.GetValue<double>(), y0 = b[1]!.GetValue<double>(), x1 = b[2]!.GetValue<double>(), y1 = b[3]!.GetValue<double>();
            foreach (var p in ring)
            {
                double x = p![0]!.GetValue<double>(), y = p[1]!.GetValue<double>();
                (x0, y0, x1, y1) = (Math.Min(x0, x), Math.Min(y0, y), Math.Max(x1, x), Math.Max(y1, y));
            }
            var grow = OnLotReach + PointsMargin;
            return double.IsFinite(x0 + y0 + x1 + y1) ? (x0 - grow, y0 - grow, x1 + grow, y1 + grow)
                : (double.NegativeInfinity, double.NegativeInfinity, double.PositiveInfinity, double.PositiveInfinity);
        }
        catch (Exception e) when (e is InvalidOperationException or FormatException or NullReferenceException)
        {
            return (double.NegativeInfinity, double.NegativeInfinity, double.PositiveInfinity, double.PositiveInfinity);
        }
    }

    /// <summary>Whether an object's sent box lies wholly clear of the grown lot box (its points are then never read);
    /// a box that isn't 6 finite numbers is never far.</summary>
    private static bool Far(JsonNode? box, (double X0, double Y0, double X1, double Y1) lot)
    {
        try
        {
            if (box is not JsonArray { Count: 6 } b)
                return false;
            double x0 = b[0]!.GetValue<double>(), y0 = b[1]!.GetValue<double>(), x1 = b[3]!.GetValue<double>(), y1 = b[4]!.GetValue<double>();
            if (!double.IsFinite(x0 + y0 + x1 + y1))
                return false;
            return x0 > lot.X1 || x1 < lot.X0 || y0 > lot.Y1 || y1 < lot.Y0;
        }
        catch (Exception e) when (e is InvalidOperationException or FormatException or NullReferenceException)
        {
            return false;
        }
    }

    /// <summary>The two answers read strictly: one entry per object sent, each with that object's id in the same
    /// place, <c>left_out</c> true or false, <c>touching</c> true, false or null. Anything else is an error, never
    /// read as "nothing left out" or "not touching": the checker's answer can't be trusted (WorkerProtocolException, so
    /// the pane says so, never that Revit's read failed: UI polish PR 5 review round 6).</summary>
    internal static IReadOnlyList<LeftOutDecision> Read(JsonArray objects, JsonElement leftOut, JsonElement touching)
    {
        if (leftOut.ValueKind != JsonValueKind.Array || touching.ValueKind != JsonValueKind.Array
            || leftOut.GetArrayLength() != objects.Count || touching.GetArrayLength() != objects.Count)
            throw new WorkerProtocolException(
                $"objects.left_out answered for a different number of objects than the {objects.Count} sent");
        var out_ = new List<LeftOutDecision>(objects.Count);
        for (var i = 0; i < objects.Count; i++)
        {
            var id = objects[i]!["id"]!.GetValue<string>();
            JsonElement a = leftOut[i], t = touching[i];
            if (a.ValueKind != JsonValueKind.Object || t.ValueKind != JsonValueKind.Object
                || !a.TryGetProperty("id", out var aid) || aid.ValueKind != JsonValueKind.String || aid.GetString() != id
                || !t.TryGetProperty("id", out var tid) || tid.ValueKind != JsonValueKind.String || tid.GetString() != id)
                throw new WorkerProtocolException($"objects.left_out's answer {i + 1} isn't for {id}");
            if (!a.TryGetProperty("left_out", out var lo) || lo.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                throw new WorkerProtocolException($"objects.left_out gave no left_out (true or false) for {id}");
            if (!t.TryGetProperty("touching", out var to) || to.ValueKind is not (JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null))
                throw new WorkerProtocolException($"objects.left_out gave no touching (true, false or null) for {id}");
            out_.Add(new LeftOutDecision(id, lo.GetBoolean(), to.ValueKind == JsonValueKind.Null ? null : to.GetBoolean()));
        }
        return out_;
    }
}
