using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;
using Gordium.Revit.Reading;

namespace GordiumDocs;

/// <summary>A plan's own filled regions are drawn over any shading, and its own room colours mix with it, so there a room
/// shows its group in a small badge too: Revit's temporary graphics, which sit on top and are never part of the model.</summary>
internal static class PlanBadges
{
    private static Document? _doc;
    private static ElementId _view = ElementId.InvalidElementId;
    private static readonly List<int> Put = [];
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "GordiumDocs");

    internal static void Show(UIDocument ui, IReadOnlyList<Shade> shades)
    {
        Clear();
        if (shades.Count == 0 || ui.ActiveView is not ViewPlan { GenLevel: { } level } view)
            return;
        var over = new FilteredElementCollector(ui.Document, view.Id).OfClass(typeof(FilledRegion)).Select(f => f.get_BoundingBox(view)).OfType<BoundingBoxXYZ>().ToList();
        var own = view.GetColorFillSchemeId(new ElementId(BuiltInCategory.OST_Rooms)) != ElementId.InvalidElementId;
        if (over.Count == 0 && !own)
            return;
        var on = TemporaryGraphicsManager.GetTemporaryGraphicsManager(ui.Document);
        (_doc, _view) = (ui.Document, view.Id);
        foreach (var s in shades.Where(s => s.Level == level.UniqueId))
            if (ui.Document.GetElement(s.Room) is Room { Location: LocationPoint { Point: var p } }
                && (own || over.Any(b => p.X >= b.Min.X && p.X <= b.Max.X && p.Y >= b.Min.Y && p.Y <= b.Max.Y)))
                Put.Add(on.AddControl(new InCanvasControlData(Picture(s), p), view.Id));
    }

    internal static void Clear()
    {
        if (_doc is { IsValidObject: true } && Put.Count > 0)
        {
            var on = TemporaryGraphicsManager.GetTemporaryGraphicsManager(_doc);
            foreach (var n in Put)
                on.RemoveControl(n);
        }
        Put.Clear();
        _doc = null;
    }

    /// <summary>The group's letter on its colour, the same as its swatch in the legend: lighter until approved.</summary>
    private static string Picture(Shade s)
    {
        var file = Path.Combine(Folder, $"{s.Group}_{s.Colour.TrimStart('#')}_{(s.Approved ? 1 : 0)}.bmp");
        if (File.Exists(file))
            return file;
        Directory.CreateDirectory(Folder);
        var words = new System.Windows.Controls.TextBlock
        {
            Text = s.Group, FontFamily = new FontFamily("Segoe UI"), FontSize = 13, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = new SolidColorBrush((System.Windows.Media.Color)ColorConverter.ConvertFromString(Look.Hex(PanelTokens.Text))),
        };
        var fill = (System.Windows.Media.Color)ColorConverter.ConvertFromString(s.Colour);
        var line = new SolidColorBrush(System.Windows.Media.Color.FromRgb((byte)(fill.R * 0.6), (byte)(fill.G * 0.6), (byte)(fill.B * 0.6)));
        if (!s.Approved)
            fill = System.Windows.Media.Color.FromRgb((byte)(fill.R + (255 - fill.R) * 0.6), (byte)(fill.G + (255 - fill.G) * 0.6), (byte)(fill.B + (255 - fill.B) * 0.6));
        var card = new System.Windows.Controls.Border { Background = new SolidColorBrush(fill), BorderBrush = line, BorderThickness = new Thickness(1), Padding = new Thickness(6, 1, 6, 1), MinWidth = 28, Child = words };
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
}
