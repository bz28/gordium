using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB.DirectContext3D;
using Autodesk.Revit.DB.ExternalService;
using Autodesk.Revit.UI;
using Gordium.Revit.Reading;

namespace GordiumDocs;

/// <summary>The groups shaded on the plan: drawn over the view by Revit's own graphics service, never put in the model, so
/// nothing is saved, printed or undone. A group only suggested is drawn lighter than one approved.</summary>
internal sealed class PlanPreview : IDirectContext3DServer
{
    internal static readonly PlanPreview Instance = new();
    private static readonly Guid Id = new("3f2b9c07-6e14-4f9a-8d43-a1c05be7d962");

    private sealed record Fill(VertexBuffer Vertices, int Points, IndexBuffer Indices, int Triangles, VertexFormat Format, EffectInstance Effect) : IDisposable
    {
        public bool Stands => Vertices.IsValid() && Indices.IsValid() && Format.IsValid() && Effect.IsValid();

        public void Dispose()
        {
            Vertices.Dispose();
            Indices.Dispose();
            Format.Dispose();
            Effect.Dispose();
        }
    }

    private readonly object _lock = new();                              // Revit may draw on a thread of its own
    private Document? _doc;
    private IReadOnlyList<Shade> _shades = [], _open = [];             // the groups; the rooms open in the pane
    private Dictionary<string, List<List<XYZ>>> _outlines = [];        // step 03: where each story's area was measured, by level
    private (string Level, List<List<XYZ>> Walls, List<List<XYZ>> Picked)? _tracing;    // an outline being drawn: the walls lit, the line so far
    private readonly Dictionary<string, List<Mesh>> _floors = [];      // a room's floor in triangles
    private readonly Dictionary<string, List<Fill>> _drawn = [];       // by level, made on the first draw

    internal static void Register()
    {
        var service = (MultiServerService)ExternalServiceRegistry.GetService(ExternalServices.BuiltInExternalServices.DirectContext3DService);
        service.AddServer(Instance);
        var on = service.GetActiveServerIds();
        on.Add(Id);
        service.SetActiveServers(on);
    }

    internal void Set(UIDocument ui, IReadOnlyList<Shade> shades)
        => Drawn(ui, true, () => _shades = shades);

    /// <summary>The rooms open in the pane, shaded in its accent so they are found on the plan.</summary>
    internal void Open(UIDocument ui, IEnumerable<Room> rooms)
        => Drawn(ui, false, () => _open = [.. rooms.Where(r => r.Level is not null).Select(r => new Shade(r.UniqueId, r.Level.UniqueId, Accent, true))]);

    private static readonly string Accent = Look.Hex(PanelTokens.Accent);

    /// <summary>Step 03: the outline each story's area was measured inside, drawn as a band on its plan; none to take it away.</summary>
    internal void Outline(UIDocument ui, Dictionary<string, List<List<XYZ>>> outlines)
        => Drawn(ui, false, () => _outlines = outlines);

    /// <summary>Step 03, while the architect draws a story's outline: every wall that can be picked lit up, and the outline
    /// of those picked so far; null when done.</summary>
    internal void Tracing(UIDocument ui, string? level, List<List<XYZ>>? walls, List<List<XYZ>>? picked)
        => Drawn(ui, false, () => _tracing = level is null ? null : (level, walls ?? [], picked ?? []));

    private void Drawn(UIDocument ui, bool moved, Action put)
    {
        lock (_lock)
        {
            Drop(moved);
            put();
            _doc = ui.Document;
            foreach (var id in _shades.Concat(_open).Select(s => s.Room).Distinct())
                if (!_floors.ContainsKey(id) && _doc.GetElement(id) is Room room)
                    _floors[id] = Floor(room);
        }
        ui.UpdateAllOpenViews();                // RefreshActiveView leaves the plan as it was when nothing in the model changed
    }

    internal void Clear()
    {
        lock (_lock)
        {
            Drop(true);
            (_doc, _shades, _open, _outlines, _tracing) = (null, [], [], [], null);
        }
    }

    /// <summary>What was drawn let go; the rooms' shapes too, when the model may have changed.</summary>
    private void Drop(bool shapes)
    {
        foreach (var f in _drawn.Values.SelectMany(x => x))
            f.Dispose();
        _drawn.Clear();
        if (shapes)
            _floors.Clear();
    }

    private static List<Mesh> Floor(Room room)
    {
        var found = new List<Mesh>();
        try
        {
            foreach (var solid in room.ClosedShell.OfType<Solid>())
                foreach (Face face in solid.Faces)
                    if (face is PlanarFace { FaceNormal.Z: < -0.99 } && face.Triangulate() is { } mesh)
                        found.Add(mesh);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException) { }       // a room Revit can't give the shape of isn't shaded
        return found;
    }

    public bool CanExecute(View view) => view is ViewPlan { GenLevel: { } level } && _doc is { IsValidObject: true }
        && view.Document.Equals(_doc) && (_shades.Concat(_open).Any(s => s.Level == level.UniqueId) || _outlines.ContainsKey(level.UniqueId) || _tracing?.Level == level.UniqueId);

    public void RenderScene(View view, DisplayStyle style)
    {
        if (!DrawContext.IsTransparentPass() || (view as ViewPlan)?.GenLevel is not { } level)
            return;
        lock (_lock)
        {
            if (!_drawn.TryGetValue(level.UniqueId, out var fills) || !fills.All(f => f.Stands))
            {
                fills?.ForEach(f => f.Dispose());
                _drawn[level.UniqueId] = fills = Make(level.UniqueId);
            }
            foreach (var f in fills)
                DrawContext.FlushBuffer(f.Vertices, f.Points, f.Indices, f.Triangles * 3, f.Format, f.Effect, PrimitiveType.TriangleList, 0, f.Triangles);
        }
    }

    private List<Fill> Make(string level)
    {
        var fills = new List<Fill>();
        var open = _open.Select(s => s.Room).ToHashSet();
        foreach (var same in _shades.Where(s => !open.Contains(s.Room)).Concat(_open).Where(s => s.Level == level).GroupBy(s => (s.Colour, s.Approved)))
            foreach (var part in same.Chunk(200))                         // a buffer's points are numbered in 16 bits
                if (One(part.SelectMany(s => _floors.GetValueOrDefault(s.Room) ?? []).ToList(), same.Key.Colour, same.Key.Approved) is { } fill)
                    fills.Add(fill);
        if (_tracing is { } t && t.Level == level)
        {
            foreach (var part in t.Walls.Chunk(400))                    // a buffer's points are numbered in 16 bits
                if (Band([.. part], 0.35, new Color(0xFF, 0xB0, 0x60), 0.35) is { } lit)
                    fills.Add(lit);
            if (Band(t.Picked, 0.5, new Color(0xF0, 0x6A, 0x00), 0.1) is { } line)
                fills.Add(line);
        }
        else if (_outlines.TryGetValue(level, out var loops) && Band(loops, 0.5, new Color(0xF0, 0x6A, 0x00), 0.1) is { } band)
            fills.Add(band);
        return fills;
    }

    /// <summary>A loop drawn as a band 1 ft wide astride its line, in an orange no group or wall is drawn in, so the measured
    /// outline reads at any plan scale.</summary>
    private static Fill? Band(List<List<XYZ>> loops, double half, Color colour, double see)
    {
        var points = new List<XYZ>();
        var triangles = new List<(int, int, int)>();
        foreach (var loop in loops)
            for (var i = 0; i < loop.Count; i++)
            {
                var (a, b) = (loop[i], loop[(i + 1) % loop.Count]);
                if (a.DistanceTo(b) < 1e-6)
                    continue;
                var side = new XYZ(-(b - a).Normalize().Y, (b - a).Normalize().X, 0) * half;
                var lift = new XYZ(0, 0, 0.2);
                var n = points.Count;
                points.AddRange([a + side + lift, a - side + lift, b + side + lift, b - side + lift]);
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

    private static Fill? One(List<Mesh> meshes, string colour, bool approved)
    {
        var (points, triangles) = (meshes.Sum(m => m.Vertices.Count), meshes.Sum(m => m.NumTriangles));
        if (triangles == 0 || points > short.MaxValue)
            return null;
        var vertices = new VertexBuffer(points * VertexPosition.GetSizeInFloats());
        vertices.Map(points * VertexPosition.GetSizeInFloats());
        using (var put = vertices.GetVertexStreamPosition())
            foreach (var p in meshes.SelectMany(m => m.Vertices))
                put.AddVertex(new VertexPosition(new XYZ(p.X, p.Y, p.Z + 0.1)));       // just over the floor
        vertices.Unmap();
        var indices = new IndexBuffer(triangles * IndexTriangle.GetSizeInShortInts());
        indices.Map(triangles * IndexTriangle.GetSizeInShortInts());
        using (var put = indices.GetIndexStreamTriangle())
        {
            var from = 0;
            foreach (var m in meshes)
            {
                for (var n = 0; n < m.NumTriangles; n++)
                {
                    var t = m.get_Triangle(n);
                    put.AddTriangle(new IndexTriangle(from + (int)t.get_Index(0), from + (int)t.get_Index(1), from + (int)t.get_Index(2)));
                }
                from += m.Vertices.Count;
            }
        }
        indices.Unmap();
        var rgb = Convert.ToInt32(colour.TrimStart('#'), 16);
        var effect = new EffectInstance(VertexFormatBits.Position);
        effect.SetColor(new Color((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        effect.SetTransparency(approved ? 0.3 : 0.55);
        return new Fill(vertices, points, indices, triangles, new VertexFormat(VertexFormatBits.Position), effect);
    }

    public bool UseInTransparentPass(View view) => true;
    public bool UsesHandles() => false;
    public Outline? GetBoundingBox(View view) => null;
    public string GetApplicationId() => "";
    public string GetSourceId() => "";
    public Guid GetServerId() => Id;
    public ExternalServiceId GetServiceId() => ExternalServices.BuiltInExternalServices.DirectContext3DService;
    public string GetName() => "Gordium Documentation plan shading";
    public string GetDescription() => "Shades each room in its occupancy group's colour";
    public string GetVendorId() => "GORDIUM";
}
