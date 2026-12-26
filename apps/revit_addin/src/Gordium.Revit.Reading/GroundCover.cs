using System.Text.Json.Nodes;

namespace Gordium.Revit.Reading;

/// <summary>
/// Whether a Toposolid (or an older topography surface) is the ground of the lot, so that it is no left-out object
/// that could be a building (GOD-242). Revit has no "This is the ground" answer (Rhino's pane does: the picked terrain
/// is never a candidate, <c>gordium_rhino._left_out</c>), so the reader decides, and only where it is plain: the
/// element's own flat faces, seen from above, cover the open lot (the lot's ring, past <see cref="Margin"/> of its
/// lines, and past <see cref="Margin"/> of the building's own footprint), <see cref="MinShare"/> of it at least.
/// A plan box spanning the lot is never enough: a long diagonal berm, an L-shaped planter or a path around the
/// house has a lot-sized box and covers little of the lot, and a pad, podium or plinth drawn as a Toposolid covers
/// only its own patch; each stays left out (needs review), as anything doubtful does.
/// </summary>
/// <remarks>Only a flat face is ever counted (<c>Read.Walk</c> sends no other): its outline seen from above is exactly
/// what it covers, and a ground shape a face isn't sent for counts as uncovered, never covered (the cautious way).
/// Whichever flat faces are sent count: a Toposolid with a sculpted (curved) top is read by its flat bottom, which
/// covers what the solid does; a subdivision (a lawn, a path) is judged by the same cover as any Toposolid.
/// The building's footprint is its sent faces seen from above; a building part sent without faces covers nothing,
/// so the ground around it counts as needed and uncovered (cautious again).</remarks>
internal static class GroundCover
{
    /// <summary>How far apart the lot is sampled (ft): 1 ft, finer than any berm, path or planter that matters.</summary>
    public const double Spacing = 1.0;

    /// <summary>How near a lot line or the building's footprint a sample may be without being needed (ft): the
    /// lot-reach the ground label already allows (<see cref="SiteReader.GroundReach"/>), for a ground drawn to just
    /// short of the lot line or cut back from the walls (Revit cuts a Toposolid around a floor or foundation).</summary>
    public const double Margin = SiteReader.GroundReach;

    /// <summary>The least share of the open lot the ground must cover: 90%. The ground of a real model is cut by more
    /// than the house: an area well, a pool, a patio or driveway floor that excavates it, so a tenth is let go;
    /// a berm, planter, pad or path whose box spans the lot covers far less (the diagonal berm pinned in the tests:
    /// about a quarter). Short of it, the element stays left out (needs review), never read as the ground.</summary>
    public const double MinShare = 0.9;

    /// <summary>The most samples taken (a very large lot is sampled more coarsely, never left unread).</summary>
    public const int MaxSamples = 1_000_000;

    /// <summary>Whether <paramref name="ground"/>'s faces (shared coordinates, as sent) cover <see cref="MinShare"/> of
    /// the lot's ring outside the building's footprint (<paramref name="buildings"/>' faces).</summary>
    public static bool Covers(IReadOnlyList<JsonObject> ground, IEnumerable<JsonObject> buildings, IReadOnlyList<(double X, double Y)> ring)
    {
        if (ground.Count == 0 || ring.Count < 3)
            return false;
        double x0 = ring.Min(p => p.X), y0 = ring.Min(p => p.Y), x1 = ring.Max(p => p.X), y1 = ring.Max(p => p.Y);
        var step = Math.Max(Spacing, Math.Sqrt((x1 - x0) * (y1 - y0) / MaxSamples));
        int nx = Math.Max(1, (int)Math.Ceiling((x1 - x0) / step)), ny = Math.Max(1, (int)Math.Ceiling((y1 - y0) / step));
        var covered = new bool[nx, ny];
        var house = new bool[nx, ny];
        foreach (var f in ground)
            Mark(f, covered, x0, y0, step);
        foreach (var f in buildings.SelectMany(b => b["faces"] is JsonArray a ? a.OfType<JsonObject>() : []))
            Mark(f, house, x0, y0, step);
        var near = (int)Math.Ceiling(Margin / step);
        int needed = 0, hit = 0;
        for (var i = 0; i < nx; i++)
            for (var j = 0; j < ny; j++)
            {
                var p = (X: x0 + (i + 0.5) * step, Y: y0 + (j + 0.5) * step);
                if (!ChecklistFromModel.Inside(ring, p) || Distance(ring, p) < Margin || NearHouse(house, i, j, near))
                    continue;
                needed++;
                if (covered[i, j])
                    hit++;
            }
        return needed > 0 && hit >= MinShare * needed;
    }

    /// <summary>Marks each sample a face covers seen from above: inside its outline and in none of its holes. A wall's
    /// upright face covers nothing.</summary>
    private static void Mark(JsonObject face, bool[,] cells, double x0, double y0, double step)
    {
        if (Plan(face["points"]) is not { Count: >= 3 } outer)
            return;
        var holes = face["holes"] is JsonArray h ? h.Select(Plan).OfType<List<(double X, double Y)>>().ToList() : [];
        int nx = cells.GetLength(0), ny = cells.GetLength(1);
        int i0 = Math.Max(0, (int)Math.Floor((outer.Min(p => p.X) - x0) / step - 0.5)),
            i1 = Math.Min(nx - 1, (int)Math.Ceiling((outer.Max(p => p.X) - x0) / step - 0.5)),
            j0 = Math.Max(0, (int)Math.Floor((outer.Min(p => p.Y) - y0) / step - 0.5)),
            j1 = Math.Min(ny - 1, (int)Math.Ceiling((outer.Max(p => p.Y) - y0) / step - 0.5));
        for (var i = i0; i <= i1; i++)
            for (var j = j0; j <= j1; j++)
            {
                if (cells[i, j])
                    continue;
                var p = (X: x0 + (i + 0.5) * step, Y: y0 + (j + 0.5) * step);
                if (ChecklistFromModel.Inside(outer, p) && !holes.Any(k => ChecklistFromModel.Inside(k, p)))
                    cells[i, j] = true;
            }
    }

    private static List<(double X, double Y)>? Plan(JsonNode? points) =>
        points is JsonArray a ? a.OfType<JsonArray>().Where(q => q.Count >= 2)
                                 .Select(q => (q[0]!.GetValue<double>(), q[1]!.GetValue<double>())).ToList() : null;

    private static bool NearHouse(bool[,] house, int i, int j, int near)
    {
        for (var a = Math.Max(0, i - near); a <= Math.Min(house.GetLength(0) - 1, i + near); a++)
            for (var b = Math.Max(0, j - near); b <= Math.Min(house.GetLength(1) - 1, j + near); b++)
                if (house[a, b])
                    return true;
        return false;
    }

    /// <summary>A plan point's distance to the ring's nearest edge (ft).</summary>
    private static double Distance(IReadOnlyList<(double X, double Y)> ring, (double X, double Y) p)
    {
        var best = double.MaxValue;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
        {
            var (ax, ay) = ring[j];
            var (bx, by) = ring[i];
            double dx = bx - ax, dy = by - ay, len = dx * dx + dy * dy;
            var t = len == 0 ? 0 : Math.Clamp(((p.X - ax) * dx + (p.Y - ay) * dy) / len, 0, 1);
            best = Math.Min(best, Math.Sqrt(Math.Pow(p.X - ax - t * dx, 2) + Math.Pow(p.Y - ay - t * dy, 2)));
        }
        return best;
    }
}
