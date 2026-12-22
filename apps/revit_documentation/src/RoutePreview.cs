using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.DirectContext3D;
using Autodesk.Revit.DB.ExternalService;
using Autodesk.Revit.UI;
using Gordium.Revit.Reading;

namespace GordiumDocs;

/// <summary>Step 07's routes on the plan: drawn over the view by Revit's own graphics service, as the groups' shading is
/// (PlanPreview), never put in the model, so nothing is saved, printed or undone. Each way out is a band from the room's
/// point through its doors to the exit: green when it counts, amber while something isn't answered, grey when it is ruled
/// out, with a red cross where. Each door's number is a small badge (Revit's temporary graphics), coloured by who can pass.</summary>
internal sealed class RoutePreview : IDirectContext3DServer
{
    internal static readonly RoutePreview Instance = new();
    private static readonly Guid Id = new("c436cb93-af35-49b6-a63a-b2fff3e34016");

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
    private RouteDrawing _drawing = RouteDrawing.None;
    private readonly Dictionary<string, double> _floor = [];            // each level's height
    private readonly Dictionary<string, List<Fill>> _drawn = [];        // by level, made on the first draw
    private readonly List<int> _badges = [];
    private Document? _badged;

    internal static void Register()
    {
        var service = (MultiServerService)ExternalServiceRegistry.GetService(ExternalServices.BuiltInExternalServices.DirectContext3DService);
        service.AddServer(Instance);
        var on = service.GetActiveServerIds();
        on.Add(Id);
        service.SetActiveServers(on);
    }

    /// <summary>Whether anything is drawn: another view coming to the front then needs its doors' numbers.</summary>
    internal bool Any => _drawing.Doors.Count > 0;

    internal void Set(UIDocument ui, RouteDrawing drawing)
    {
        lock (_lock)
        {
            Drop();
            (_drawing, _doc) = (drawing, ui.Document);
            _floor.Clear();
            foreach (var id in drawing.Routes.Select(r => r.Level).Concat(drawing.Doors.Select(d => d.Level)).Distinct())
                if (ui.Document.GetElement(id) is Level level)
                    _floor[id] = level.ProjectElevation;
        }
        Badges(ui);
        ui.UpdateAllOpenViews();
    }

    internal void Clear()
    {
        lock (_lock)
        {
            Drop();
            (_drawing, _doc) = (RouteDrawing.None, null);
        }
        Unbadge();
    }

    private void Drop()
    {
        foreach (var f in _drawn.Values.SelectMany(x => x))
            f.Dispose();
        _drawn.Clear();
    }

    public bool CanExecute(View view) => view is ViewPlan { GenLevel: { } level } && _doc is { IsValidObject: true }
        && view.Document.Equals(_doc) && _drawing.Routes.Any(r => r.Level == level.UniqueId);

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

    private const double Lift = 0.4;                // feet over the floor: over the groups' shading and step 03's outline

    private static string Colour(string state) => Look.Hex(state switch { "ok" => PanelTokens.TreePass, "cut" => PanelTokens.TextMuted, _ => PanelTokens.TreeNeeds });

    private List<Fill> Make(string level)
    {
        var fills = new List<Fill>();
        if (!_floor.TryGetValue(level, out var floor))
            return fills;
        var z = floor + Lift;
        XYZ At((double X, double Y) p) => new(p.X, p.Y, z);
        foreach (var same in _drawing.Routes.Where(r => r.Level == level).GroupBy(r => (r.State, r.Faint)))
            foreach (var part in same.Chunk(100))                       // a buffer's points are numbered in 16 bits
            {
                var legs = new List<(XYZ, XYZ, double)>();
                var half = same.Key.Faint ? 0.15 : 0.25;
                foreach (var r in part)
                    for (var n = 1; n < r.Points.Count; n++)
                    {
                        var (a, b) = (At(r.Points[n - 1]), At(r.Points[n]));
                        legs.AddRange(Dashes(a, b).Select(d => (d.A, d.B, half)));
                        if (same.Key.Faint || a.DistanceTo(b) < 6)
                            continue;
                        // an arrowhead half way along, pointing to the exit
                        var (mid, along) = ((a + b) / 2, (b - a).Normalize());
                        var side = new XYZ(-along.Y, along.X, 0);
                        legs.Add((mid, mid - along * 1.2 + side * 0.9, half * 0.8));
                        legs.Add((mid, mid - along * 1.2 - side * 0.9, half * 0.8));
                    }
                foreach (var some in legs.Chunk(8000))                  // four points a leg, numbered in 16 bits
                    if (Bands([.. some], Colour(same.Key.State), same.Key.Faint ? 0.6 : 0.1) is { } fill)
                        fills.Add(fill);
            }
        // where a way is ruled out: a cross, on an open room's own ways
        var crosses = _drawing.Routes.Where(r => r.Level == level && !r.Faint).SelectMany(r => r.Stops).Distinct().Select(At)
            .SelectMany(p => new (XYZ, XYZ, double)[] { (p + new XYZ(-1.2, -1.2, 0.05), p + new XYZ(1.2, 1.2, 0.05), 0.25), (p + new XYZ(-1.2, 1.2, 0.05), p + new XYZ(1.2, -1.2, 0.05), 0.25) }).ToList();
        if (Bands(crosses, Look.Hex(PanelTokens.TreeFail), 0.05) is { } cross)
            fills.Add(cross);
        return fills;
    }

    /// <summary>A link from a room to a door, or door to door, is a straight line that may cross walls: it is not the path
    /// walked, so it is drawn dashed (2 ft on, 1.5 ft off; at most 200 dashes a link) and the page says so.</summary>
    internal static IEnumerable<(XYZ A, XYZ B)> Dashes(XYZ a, XYZ b)
    {
        var length = a.DistanceTo(b);
        if (length < 1e-6)
            yield break;
        var (along, on) = ((b - a) / length, Math.Max(2.0, length / 200 * 4 / 7));
        for (var at = 0.0; at < length; at += on * 1.75)
            yield return (a + along * at, a + along * Math.Min(at + on, length));
    }

    /// <summary>Straight legs drawn as bands astride their lines, so a route reads at any plan scale.</summary>
    private static Fill? Bands(List<(XYZ A, XYZ B, double Half)> legs, string colour, double see)
    {
        var points = new List<XYZ>();
        var triangles = new List<(int, int, int)>();
        foreach (var (a, b, half) in legs)
        {
            if (a.DistanceTo(b) < 1e-6)
                continue;
            var along = (b - a).Normalize();
            var side = new XYZ(-along.Y, along.X, 0) * half;
            var n = points.Count;
            points.AddRange([a + side, a - side, b + side, b - side]);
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
        var rgb = Convert.ToInt32(colour.TrimStart('#'), 16);
        var effect = new EffectInstance(VertexFormatBits.Position);
        effect.SetColor(new Autodesk.Revit.DB.Color((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        effect.SetTransparency(see);
        return new Fill(vertices, points.Count, indices, triangles.Count, new VertexFormat(VertexFormatBits.Position), effect);
    }

    // ---- the doors' numbers -------------------------------------------------------------------------------------------

    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "GordiumDocs");

    /// <summary>Another view of the project in front: its doors' numbers put on it.</summary>
    internal void Seen(UIDocument ui)
    {
        if (_doc is { IsValidObject: true } && ui.Document.Equals(_doc))
            Badges(ui);
    }

    private void Badges(UIDocument ui)
    {
        Unbadge();
        if (_drawing.Doors.Count == 0 || ui.ActiveView is not ViewPlan { GenLevel: { } level } view)
            return;
        // The numbers are an overlay, never in the model, and need no transaction; yet Revit has once refused one with
        // "Attempt to modify the model outside of transaction" (seen once, right after another job; not reproduced).
        // They are decoration: a refusal leaves them off until the view is next seen, and is never an error on the page.
        try
        {
            if (ui.Document.IsModifiable || ui.Document.IsReadOnly)
                return;                     // something else has the document open for a change: next time
            var on = TemporaryGraphicsManager.GetTemporaryGraphicsManager(ui.Document);
            _badged = ui.Document;
            foreach (var d in _drawing.Doors.Where(d => d.Level == level.UniqueId))
                _badges.Add(on.AddControl(new InCanvasControlData(Picture(d), new XYZ(d.X, d.Y, level.ProjectElevation)), view.Id));
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException) { Unbadge(); }
    }

    private void Unbadge()
    {
        if (_badged is { IsValidObject: true } && _badges.Count > 0)
        {
            try
            {
                var on = TemporaryGraphicsManager.GetTemporaryGraphicsManager(_badged);
                foreach (var n in _badges)
                    on.RemoveControl(n);
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException) { }     // Revit clears its temporary graphics itself
        }
        _badges.Clear();
        _badged = null;
    }

    /// <summary>A door's number in a small box: white for a door the public can pass, amber for staff only, red for one that
    /// can be locked, grey while nobody has said.</summary>
    private static string Picture(DoorBadge d)
    {
        var (key, fill, ink) = d.Access switch
        {
            "Public" => ("public", "#FFFFFF", Look.Hex(PanelTokens.Text)),
            "Staff only" => ("staff", Look.Hex(PanelTokens.TreeNeeds), "#FFFFFF"),
            "Can be locked" => ("locked", Look.Hex(PanelTokens.TreeFail), "#FFFFFF"),
            _ => ("blank", "#D9D9D9", Look.Hex(PanelTokens.Text)),
        };
        var file = Path.Combine(Folder, $"door_{d.N}_{key}.bmp");
        if (File.Exists(file))
            return file;
        Directory.CreateDirectory(Folder);
        static SolidColorBrush Brush(string hex) => new((System.Windows.Media.Color)ColorConverter.ConvertFromString(hex));
        var words = new System.Windows.Controls.TextBlock
        {
            Text = d.Access is null ? $"{d.N}?" : d.N.ToString(System.Globalization.CultureInfo.InvariantCulture), FontFamily = new FontFamily("Segoe UI"), FontSize = 12,
            FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Foreground = Brush(ink),
        };
        var card = new System.Windows.Controls.Border
        {
            Background = Brush(fill), BorderBrush = Brush(Look.Hex(PanelTokens.Text)), BorderThickness = new Thickness(1), Padding = new Thickness(4, 0, 4, 1), MinWidth = 20, Child = words,
        };
        card.Measure(new Size(200, 60));
        card.Arrange(new Rect(card.DesiredSize));
        card.UpdateLayout();
        var picture = new RenderTargetBitmap((int)Math.Ceiling(card.ActualWidth), (int)Math.Ceiling(card.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        picture.Render(card);
        var bmp = new BmpBitmapEncoder { Frames = { BitmapFrame.Create(new FormatConvertedBitmap(picture, PixelFormats.Bgr24, null, 0)) } };
        using var f = File.Create(file);
        bmp.Save(f);
        return file;
    }

    public bool UseInTransparentPass(View view) => true;
    public bool UsesHandles() => false;
    public Outline? GetBoundingBox(View view) => null;
    public string GetApplicationId() => "";
    public string GetSourceId() => "";
    public Guid GetServerId() => Id;
    public ExternalServiceId GetServiceId() => ExternalServices.BuiltInExternalServices.DirectContext3DService;
    public string GetName() => "Gordium Documentation routes";
    public string GetDescription() => "Draws each room's ways to the exits";
    public string GetVendorId() => "GORDIUM";
}
