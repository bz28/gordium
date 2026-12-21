using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace GordiumDocs;

/// <summary>The pane worked without a hand on the mouse (trial runs and off-screen renders): what is pressed is the same
/// control an architect clicks, found by the name a screen reader reads.</summary>
internal static class PaneHands
{
    internal static bool Press(FrameworkElement root, string name)
    {
        var found = Find(root, name);
        switch (found)
        {
            case ToggleButton { IsEnabled: true } t:
                t.IsChecked = t.IsChecked != true;
                t.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                break;
            case ButtonBase { IsEnabled: true } b:
                b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                break;
            case Border card:
                card.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
                break;
            default:
                return false;
        }
        Settle(root);
        return true;
    }

    /// <summary>The control of that name, the list scrolled down to it as a hand would: rows out of view aren't made yet.</summary>
    private static FrameworkElement? Find(FrameworkElement root, string name)
    {
        Settle(root);
        FrameworkElement? Now() => All(root).OfType<FrameworkElement>()
            .FirstOrDefault(e => e is ButtonBase or Border or TextBox && e.ActualWidth > 0 && Named(AutomationProperties.GetName(e)));
        bool Named(string n) => System.Text.RegularExpressions.Regex.IsMatch(n, "^" + System.Text.RegularExpressions.Regex.Escape(name).Replace("\\*", ".*") + "$");
        if (Now() is { } here || All(root).OfType<ScrollViewer>().FirstOrDefault(s => s.ScrollableHeight > 0) is not { } list)
            return Now();
        for (var at = 0.0; at < list.ScrollableHeight + list.ViewportHeight; at += list.ViewportHeight * 0.7)
        {
            list.ScrollToVerticalOffset(at);
            Settle(root);
            if (Now() is { } found)
                return found;
        }
        return null;
    }

    /// <summary>A number typed in a box and left.</summary>
    internal static bool Type(FrameworkElement root, string name, string text)
    {
        if (Find(root, name) is not TextBox box)
            return false;
        box.Text = text;
        box.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, Environment.TickCount, box, null) { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
        (root as DocPane)?.SendTyped();
        Settle(root);
        return true;
    }

    private static IEnumerable<DependencyObject> All(DependencyObject from)
    {
        if (from is Popup { IsOpen: true, Child: { } child })
        {
            yield return child;
            foreach (var d in All(child))
                yield return d;
        }
        for (var n = 0; n < VisualTreeHelper.GetChildrenCount(from); n++)
        {
            var c = VisualTreeHelper.GetChild(from, n);
            yield return c;
            foreach (var d in All(c))
                yield return d;
        }
    }

    internal static void Scroll(FrameworkElement root, double to)
    {
        Settle(root);
        All(root).OfType<ScrollViewer>().FirstOrDefault(s => s.ScrollableHeight > 0)?.ScrollToVerticalOffset(to);
        Settle(root);
    }

    internal static void Settle(FrameworkElement root)
    {
        root.UpdateLayout();
        var frame = new DispatcherFrame();
        root.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => frame.Continue = false);
        Dispatcher.PushFrame(frame);
        root.UpdateLayout();
    }

    internal static void Shot(FrameworkElement root, string file)
    {
        const double scale = 1.5;
        var picture = new RenderTargetBitmap((int)(root.ActualWidth * scale), (int)(root.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        picture.Render(root);
        // an open drop-down is a window of its own: drawn where it stands
        foreach (var p in All(root).OfType<Popup>().Where(p => p is { IsOpen: true, Child: FrameworkElement }).ToList())
        {
            var (child, under) = ((FrameworkElement)p.Child, (FrameworkElement)p.PlacementTarget);
            var drawn = new DrawingVisual();
            using (var d = drawn.RenderOpen())
                d.DrawRectangle(new VisualBrush(child), null, new Rect(under.TranslatePoint(new Point(0, under.ActualHeight), root), child.RenderSize));
            picture.Render(drawn);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } };
        using var f = File.Create(file);
        png.Save(f);
    }
}
