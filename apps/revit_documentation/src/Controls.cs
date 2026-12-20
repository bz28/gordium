using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Gordium.Revit.Reading;

namespace GordiumDocs;

/// <summary>A choice of a tick list: what it keeps, its words, its heading, and whether it is one of those offered first.</summary>
internal sealed record Choice(string Value, string Label, string List, bool First = false, string? Colour = null, string? Note = null);

/// <summary>The pane's two ways to answer: an iPhone-style toggle for a fact with two answers, and a tick list in a drop-down
/// for any more. Both record on the click.</summary>
internal static class Controls
{
    /// <summary>The two answers either side of a switch. Not answered: the knob in the middle, the track dashed; never a
    /// side it wasn't given. A click on a side answers; the answer clicked again takes it back (null).</summary>
    internal static FrameworkElement Toggle(string name, string left, string right, string? value, Action<string?> choose)
    {
        const double w = 36, h = 20, knob = 14;
        var on = value == right;
        var blank = value is null;
        var track = new Rectangle { Width = w, Height = h, RadiusX = h / 2, RadiusY = h / 2, StrokeThickness = 1.2 };
        track.SetResourceReference(Shape.StrokeProperty, blank ? PanelTokens.TextMuted : PanelTokens.Accent);
        track.SetResourceReference(Shape.FillProperty, blank ? PanelTokens.BgSurface : PanelTokens.Accent);
        if (blank)
            track.StrokeDashArray = [3, 2];
        var dot = new Ellipse { Width = knob, Height = knob, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                                Margin = new Thickness(blank ? (w - knob) / 2 : on ? w - knob - 3 : 3, 0, 0, 0) };
        dot.SetResourceReference(Shape.FillProperty, blank ? PanelTokens.TextMuted : PanelTokens.AccentInk);
        var box = new Grid { Width = w, Height = h, Background = Brushes.Transparent, Margin = new Thickness(6, 0, 6, 0), Children = { track, dot } };

        ToggleButton Side(string words)
        {
            var mine = value == words;
            var t = Look.Words(words, ink: mine ? PanelTokens.Text : PanelTokens.TextMuted);
            if (mine)
                t.Bold();
            var b = new ToggleButton { Content = t, IsChecked = mine, Template = Bare.Value, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(b, $"{name}: {words}");
            b.Click += (_, _) => choose(mine ? null : words);
            return b;
        }
        var (a, z) = (Side(left), Side(right));
        ((TextBlock)a.Content).TextAlignment = TextAlignment.Right;
        box.Cursor = Cursors.Hand;
        box.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            // answered: the switch flips; not answered: the half clicked
            choose(blank ? e.GetPosition(box).X < w / 2 ? left : right : on ? left : right);
        };
        var all = new Grid { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 2, 0, 0) };
        foreach (var (width, child) in new (GridLength, UIElement)[] { (new(1, GridUnitType.Auto), a), (GridLength.Auto, box), (new(1, GridUnitType.Auto), z) })
        {
            all.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
            Grid.SetColumn(child, all.ColumnDefinitions.Count - 1);
            all.Children.Add(child);
        }
        AutomationProperties.SetName(all, $"{name}: {value ?? "not answered"}");
        return all;
    }

    /// <summary>A side of the switch: its words alone; the keyboard shown by the shared focus ring.</summary>
    private static readonly Lazy<ControlTemplate> Bare = new(() =>
    {
        var frame = new FrameworkElementFactory(typeof(Border), "Frame");
        frame.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        frame.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        var template = new ControlTemplate(typeof(ToggleButton)) { VisualTree = frame };
        template.Seal();
        return template;
    });

    private const int Searchable = 12;

    /// <summary>A drop-down whose choices are ticks, one at a time: the ones offered first on top, the rest under their
    /// headings, with a search box once there are many. A tick records and closes it; the ticked one unticked takes it back.</summary>
    internal static FrameworkElement TickList(string name, string blank, IReadOnlyList<Choice> choices, string? value, Action<string?> choose)
    {
        var now = choices.FirstOrDefault(c => c.Value == value);
        var words = Look.Words(now?.Label ?? blank, ink: now is null ? PanelTokens.TextMuted : PanelTokens.Text, wrap: false);
        var arrow = Look.Words("▾", ink: PanelTokens.TextMuted);
        arrow.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(arrow, Dock.Right);
        var inside = new DockPanel { Children = { arrow, words } };
        var box = new ToggleButton { Content = inside, Padding = new Thickness(8, 4, 8, 4), HorizontalContentAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(box, $"{name}: {now?.Label ?? "not chosen"}");

        var list = new StackPanel { Margin = new Thickness(8, 2, 8, 6) };
        var popup = new Popup { PlacementTarget = box, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = false };
        void Fill(string find)
        {
            list.Children.Clear();
            string? heading = null;
            foreach (var c in choices.Where(c => c.First).Concat(choices.Where(c => !c.First).GroupBy(c => c.List).SelectMany(g => g)))
            {
                if (find.Length > 0 && !c.Label.Contains(find, StringComparison.CurrentCultureIgnoreCase))
                    continue;
                var under = c.First ? "Suggested" : c.List;
                if (under != heading)
                {
                    heading = under;
                    if (under.Length > 0)
                        list.Children.Add(Look.Words(under, "type.overline", PanelTokens.TextMuted, list.Children.Count == 0 ? 4 : 8));
                }
                list.Children.Add(Tick(c));
            }
            if (list.Children.Count == 0)
                list.Children.Add(Look.Muted("Nothing by that name", 4));
        }
        CheckBox Tick(Choice c)
        {
            var line = new DockPanel();
            if (c.Colour is not null)
                line.Children.Add(Look.Swatch(c.Colour, true));
            if (c.Note is not null)
            {
                var note = Look.Muted(c.Note);
                note.Margin = new Thickness(8, 0, 0, 0);
                DockPanel.SetDock(note, Dock.Right);
                line.Children.Add(note);
            }
            line.Children.Add(Look.Words(c.Label));
            var tick = new CheckBox { Content = line, IsChecked = c.Value == value, Margin = new Thickness(0, 4, 0, 4) };
            AutomationProperties.SetName(tick, $"{name}: {c.Label}");
            tick.Click += (_, _) =>
            {
                popup.IsOpen = false;
                choose(tick.IsChecked == true ? c.Value : null);
            };
            return tick;
        }
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 320, Content = list };
        var page = new DockPanel();
        var search = new TextBox { Margin = new Thickness(8, 8, 8, 2) };
        if (choices.Count > Searchable)
        {
            AutomationProperties.SetName(search, $"Find in {name}");
            DockPanel.SetDock(search, Dock.Top);
            search.TextChanged += (_, _) => Fill(search.Text.Trim());
            page.Children.Add(search);
        }
        page.Children.Add(scroll);
        var frame = new Border { Child = page, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4) };
        frame.SetResourceReference(Border.BackgroundProperty, PanelTokens.BgSurface);
        frame.SetResourceReference(Border.BorderBrushProperty, PanelTokens.Line);
        popup.Child = frame;
        popup.Opened += (_, _) =>
        {
            Fill("");
            frame.MinWidth = Math.Max(box.ActualWidth, 200);
            frame.MaxWidth = 320;
            box.IsHitTestVisible = false;                       // the click that closes it never opens it again
            if (choices.Count > Searchable)
                search.Focus();
            else
                list.Children.OfType<CheckBox>().FirstOrDefault()?.Focus();
        };
        popup.Closed += (_, _) => { box.IsChecked = false; box.IsHitTestVisible = true; };
        box.Click += (_, _) => popup.IsOpen = box.IsChecked == true;
        frame.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape)
                return;
            popup.IsOpen = false;
            e.Handled = true;
        };
        var grid = new Grid { Children = { box, popup } };
        grid.SizeChanged += (_, _) => inside.Width = Math.Max(0, grid.ActualWidth - 20);       // its words at the left, its arrow at the right
        grid.Unloaded += (_, _) => popup.IsOpen = false;
        return grid;
    }

    /// <summary>A count: recorded on Enter or when the keyboard leaves it, and only when it is a whole number.</summary>
    internal static FrameworkElement Number(string name, string? value, Action<string?, bool> choose)
    {
        var box = new TextBox { Text = value ?? "", Width = 72, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(box, name);
        var sent = value ?? "";
        box.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(char.IsAsciiDigit);
        void Send(bool now)
        {
            var text = box.Text.Replace(",", "").Trim();
            if (text == sent || text.Length > 0 && !(text.Length < 8 && text.All(char.IsAsciiDigit)))
                return;
            sent = text;
            choose(text.Length == 0 ? null : text, now);
        }
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Send(true); } };
        box.LostKeyboardFocus += (_, _) => Send(false);
        return box;
    }
}
