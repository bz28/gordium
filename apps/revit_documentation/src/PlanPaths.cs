using Autodesk.Revit.DB;
using Autodesk.Revit.DB.DirectContext3D;
using Autodesk.Revit.UI;

namespace GordiumDocs;

/// <summary>Step 06's paths, drawn over the plan with the groups' shading (PlanPreview.cs) and like it never put in the
/// model: a dashed line from the point, a dot at the point, an open ring at the decision point and a short arrow down
/// each way on.</summary>
internal sealed partial class PlanPreview
{
    private IReadOnlyList<PathLine> _paths = [];
    private readonly Dictionary<string, double> _heights = [];          // each level's height, for what is drawn on it
    private readonly Dictionary<string, double> _tops = [];             // each level's plan: just under its cut plane
    private const double Under = 0.05;                                  // ft under the cut plane: still in what the plan shows
    private const double Lift = 0.3;                                    // ft over the floor: the first copy
    private static readonly Color Ink = new(0xD6, 0x1F, 0x45);          // a red no group, wall or outline is drawn in

    /// <summary>The paths to draw; none takes them away.</summary>
    internal void Paths(UIDocument ui, IReadOnlyList<PathLine> paths)
        => Drawn(ui, false, () =>
        {
            _paths = paths;
            foreach (var level in paths.Select(p => p.Level).Distinct())
                if (!_heights.ContainsKey(level) && ui.Document.GetElement(level) is Level l)
                    _heights[level] = l.ProjectElevation;
            // the plan's own cut plane: a second copy of each path is drawn just under it, over whatever the model draws
            // lower (a filled region laid over the floor hid a path drawn 4 in above it: Europa, Revit run part 3)
            if (ui.ActiveView is ViewPlan { GenLevel: { } shown } plan && plan.GetViewRange() is { } range
                && ui.Document.GetElement(range.GetLevelId(PlanViewPlane.CutPlane)) is Level cut)
                _tops[shown.UniqueId] = cut.ProjectElevation + range.GetOffset(PlanViewPlane.CutPlane) - Under;
        });

    private bool AnyPath(string level) => _paths.Any(p => p.Level == level);

    private IEnumerable<Fill> PathFills(string level)
    {
        if (!_heights.TryGetValue(level, out var z))
            yield break;
        var heights = _tops.TryGetValue(level, out var top) && top > z + Lift + 0.1 ? new[] { z + Lift, top } : [z + Lift];
        foreach (var h in heights)
        foreach (var strong in new[] { false, true })
        {
            foreach (var p in _paths.Where(p => p.Level == level && p.Strong == strong))
            {
                var quads = new List<(XYZ A, XYZ B, double Half)>();        // each path its own: a floor of many rooms never outgrows one buffer
                var fans = new List<(XYZ At, double From, double To)>();
                XYZ At((double X, double Y) q) => new(q.X, q.Y, h);
                Dashes(quads, [.. p.Line.Select(At)], 1.5, 0.9, 0.14);
                foreach (var way in p.Ways.Where(w => w.Count > 1))
                {
                    var points = way.Select(At).ToList();
                    Dashes(quads, points, 0.6, 0.6, 0.09);
                    var (tip, back) = (points[^1], (points[^1] - points[^2]).Normalize());
                    var side = new XYZ(-back.Y, back.X, 0);
                    quads.Add((tip - back * 1.1 + side * 0.7, tip, 0.09));          // the arrow's two barbs
                    quads.Add((tip - back * 1.1 - side * 0.7, tip, 0.09));
                }
                if (p.From is { } from)
                    fans.Add((At(from), 0, 0.55));                                   // the point: a dot
                if (p.Stop is { } stop)
                    fans.Add((At(stop), 0.75, 1.05));                                // the decision point: an open ring
                if (Filled(quads, fans, Ink, strong ? 0.0 : 0.6) is { } fill)
                    yield return fill;
            }
        }
    }

    /// <summary>A line as dashes of that length and gap, each a thin band.</summary>
    private static void Dashes(List<(XYZ, XYZ, double)> quads, List<XYZ> points, double dash, double gap, double half)
    {
        var (on, left) = (true, dash);
        for (var i = 0; i + 1 < points.Count; i++)
        {
            var (a, b) = (points[i], points[i + 1]);
            var length = a.DistanceTo(b);
            if (length < 1e-6)
                continue;
            var along = (b - a) / length;
            var at = 0.0;
            while (at < length - 1e-9)
            {
                var step = Math.Min(left, length - at);
                if (on)
                    quads.Add((a + along * at, a + along * (at + step), half));
                at += step;
                left -= step;
                if (left <= 1e-9)
                    (on, left) = (!on, on ? gap : dash);
            }
        }
    }

    private static Fill? Filled(List<(XYZ A, XYZ B, double Half)> quads, List<(XYZ At, double From, double To)> rings, Color colour, double see)
    {
        var points = new List<XYZ>();
        var triangles = new List<(int, int, int)>();
        foreach (var (a, b, half) in quads)
        {
            if (a.DistanceTo(b) < 1e-6)
                continue;
            var dir = (b - a).Normalize();
            var side = new XYZ(-dir.Y, dir.X, 0) * half;
            var n = points.Count;
            points.AddRange([a + side, a - side, b + side, b - side]);
            triangles.Add((n, n + 1, n + 2));
            triangles.Add((n + 1, n + 3, n + 2));
        }
        const int around = 24;
        foreach (var (at, from, to) in rings)
            for (var k = 0; k < around; k++)
            {
                var (t0, t1) = (2 * Math.PI * k / around, 2 * Math.PI * (k + 1) / around);
                XYZ On(double r, double t) => at + new XYZ(r * Math.Cos(t), r * Math.Sin(t), 0);
                var n = points.Count;
                points.AddRange([On(from, t0), On(to, t0), On(from, t1), On(to, t1)]);
                triangles.Add((n, n + 1, n + 2));
                triangles.Add((n + 1, n + 3, n + 2));
            }
        if (triangles.Count == 0 || points.Count > short.MaxValue)
            return null;
        var vertices = new VertexBuffer(points.Count * VertexPosition.GetSizeInFloats());
        vertices.Map(points.Count * VertexPosition.GetSizeInFloats());
        using (var put = vertices.GetVertexStreamPosition())
            foreach (var p in points)
                put.AddVertex(new VertexPosition(p));
        vertices.Unmap();
        var indices = new IndexBuffer(triangles.Count * IndexTriangle.GetSizeInShortInts());
        indices.Map(triangles.Count * IndexTriangle.GetSizeInShortInts());
        using (var put = indices.GetIndexStreamTriangle())
            foreach (var (x, y, z) in triangles)
                put.AddTriangle(new IndexTriangle(x, y, z));
        indices.Unmap();
        var effect = new EffectInstance(VertexFormatBits.Position);
        effect.SetColor(colour);
        effect.SetTransparency(see);
        return new Fill(vertices, points.Count, indices, triangles.Count, new VertexFormat(VertexFormatBits.Position), effect);
    }
}
