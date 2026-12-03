using Gordium.Revit.Reading;
using W = System.Windows;
using C = System.Windows.Controls;

namespace Gordium.Revit.Addin;

/// <summary>
/// "Place Rooms for me"'s list (<see cref="PlaceRooms"/>), shown before anything is written, as the Gordium: Use
/// card's "Confirm the readings" list is (ResultsView.ConfirmUseReadings: the same window, owner and buttons): each
/// enclosed area found again, by level, the largest first, with a tick, the name proposed (editable; blank keeps
/// Revit's own), Revit's area for it, the room label it is named from and what it reads (to check, never written),
/// and why a row starts unticked. Plain WPF, no Revit: the pane renders tool draws it too.
/// </summary>
internal static class PlaceRoomsView
{
    /// <summary>The list's page, its tick boxes (each tagged with its area id) and name boxes (by area id), and its
    /// Place button (its words follow the ticks).</summary>
    internal sealed record Page(C.StackPanel Root, IReadOnlyList<C.CheckBox> Ticks, IReadOnlyDictionary<string, C.TextBox> Names,
                                C.Button Place, C.Button Cancel);

    /// <summary>Tag of a row's tick box, name box and second line (the renders find them by it).</summary>
    internal const string RowTag = "place_rooms.row";

    /// <summary>Builds the page: what it says, the rows by level, then Place and Cancel.</summary>
    internal static Page Build(IReadOnlyList<RoomProposal> rows, string? phase, IReadOnlyList<(string Level, int Areas)> noPlan, int notFound)
    {
        var list = new C.StackPanel();
        var ticks = new List<C.CheckBox>();
        var names = new Dictionary<string, C.TextBox>(StringComparer.Ordinal);
        foreach (var level in rows.GroupBy(r => r.LevelId, StringComparer.Ordinal))
        {
            var first = level.First();
            list.Children.Add(new C.TextBlock
            {
                Text = PlaceRooms.LevelHeading(first.LevelName, level.Count()), FontWeight = W.FontWeights.SemiBold,
                Margin = new W.Thickness(0, list.Children.Count == 0 ? 0 : 12, 0, 4),
            });
            foreach (var r in level)
            {
                var tick = new C.CheckBox { IsChecked = r.Ticked, Tag = r.AreaId, VerticalAlignment = W.VerticalAlignment.Center,
                                            ToolTip = "Place a Room here" };
                var name = new C.TextBox { Text = r.Name ?? "", Width = 220, Margin = new W.Thickness(6, 0, 8, 0), Tag = RowTag,
                                           VerticalContentAlignment = W.VerticalAlignment.Center,
                                           ToolTip = "The Room's name: change it here, or leave it blank for Revit's own (Room)" };
                var area = new C.TextBlock { Text = PlaceRooms.AreaWords(r.AreaSqFt), VerticalAlignment = W.VerticalAlignment.Center };
                var line = new C.DockPanel { LastChildFill = false };
                C.DockPanel.SetDock(tick, C.Dock.Left);
                C.DockPanel.SetDock(name, C.Dock.Left);
                C.DockPanel.SetDock(area, C.Dock.Left);
                line.Children.Add(tick);
                line.Children.Add(name);
                line.Children.Add(area);
                var row = new C.StackPanel { Margin = new W.Thickness(0, 3, 0, 3) };
                row.Children.Add(line);
                row.Children.Add(Small(PlaceRooms.Detail(r)));
                if (PlaceRooms.WhyUnticked(r) is { } why)
                    row.Children.Add(Small(why, italic: true));
                list.Children.Add(row);
                ticks.Add(tick);
                names[r.AreaId] = name;
            }
        }
        var place = new C.Button { Content = PlaceRooms.PlaceWords(ticks.Count(t => t.IsChecked == true)), IsDefault = true,
                                   Padding = new W.Thickness(12, 3, 12, 3) };
        var cancel = new C.Button { Content = "Cancel", IsCancel = true, Padding = new W.Thickness(12, 3, 12, 3), Margin = new W.Thickness(8, 0, 0, 0) };
        foreach (var t in ticks)
            t.Click += (_, _) => place.Content = PlaceRooms.PlaceWords(ticks.Count(x => x.IsChecked == true));
        var buttons = new C.StackPanel { Orientation = C.Orientation.Horizontal, HorizontalAlignment = W.HorizontalAlignment.Right,
                                         Margin = new W.Thickness(0, 10, 0, 0) };
        buttons.Children.Add(place);
        buttons.Children.Add(cancel);
        var page = new C.StackPanel { Margin = new W.Thickness(14) };
        page.Children.Add(Wrapped(PlaceRooms.Intro(rows.Count, phase)));
        page.Children.Add(Wrapped(PlaceRooms.ReadingsMeans));
        if (noPlan.Count > 0)
            page.Children.Add(Wrapped(PlaceRooms.NoPlanWords(noPlan)));
        if (notFound > 0)
            page.Children.Add(Wrapped(PlaceRooms.NotFoundWords(notFound)));
        page.Children.Add(new C.ScrollViewer { Content = list, MaxHeight = 460, VerticalScrollBarVisibility = C.ScrollBarVisibility.Auto });
        page.Children.Add(buttons);
        return new Page(page, ticks, names, place, cancel);
    }

    /// <summary>Shows the list (owned by Revit's main window, centred on it) and gives what the architect chose: the
    /// Rooms to place (the rows ticked, named as the list last showed them), or null when cancelled.</summary>
    internal static IReadOnlyList<RoomChosen>? Ask(IReadOnlyList<RoomProposal> rows, string? phase,
                                                   IReadOnlyList<(string Level, int Areas)> noPlan, int notFound)
    {
        var page = Build(rows, phase, noPlan, notFound);
        var dialog = new W.Window
        {
            Title = PlaceRooms.Title, Content = page.Root, Width = 640, SizeToContent = W.SizeToContent.Height,
            WindowStartupLocation = W.WindowStartupLocation.CenterOwner, ResizeMode = W.ResizeMode.NoResize, ShowInTaskbar = false,
        };
        // owned by Revit's main window, as the room-use confirm is: kept above Revit and centred on it
        var main = System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle;
        if (main != IntPtr.Zero)
            _ = new W.Interop.WindowInteropHelper(dialog) { Owner = main };
        else
            dialog.WindowStartupLocation = W.WindowStartupLocation.CenterScreen;
        page.Place.Click += (_, _) => dialog.DialogResult = true;
        if (dialog.ShowDialog() != true)
            return null;
        return Chosen(rows, page);
    }

    /// <summary>What the page says to place: the rows ticked, each named as its box last read.</summary>
    internal static IReadOnlyList<RoomChosen> Chosen(IReadOnlyList<RoomProposal> rows, Page page) =>
        PlaceRooms.Writes(rows, page.Ticks.Where(t => t.IsChecked == true).Select(t => t.Tag).OfType<string>(),
                          page.Names.ToDictionary(n => n.Key, n => n.Value.Text, StringComparer.Ordinal));

    private static C.TextBlock Wrapped(string text) =>
        new() { Text = text, TextWrapping = W.TextWrapping.Wrap, Margin = new W.Thickness(0, 0, 0, 8) };

    private static C.TextBlock Small(string text, bool italic = false) => new()
    {
        Text = text, TextWrapping = W.TextWrapping.Wrap, FontSize = 11, Margin = new W.Thickness(24, 1, 0, 0), Tag = RowTag,
        Foreground = W.Media.Brushes.DimGray, FontStyle = italic ? W.FontStyles.Italic : W.FontStyles.Normal,
    };
}
