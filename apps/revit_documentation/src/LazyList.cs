using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace GordiumDocs;

/// <summary>A scrolled list whose rows are made only as they come into view, so a model of a thousand rooms opens as fast
/// as one of ten.</summary>
internal sealed class LazyList : ItemsControl
{
    private sealed class Lazy : ContentControl
    {
        public Lazy()
        {
            Focusable = false;
            DataContextChanged += (_, e) => Content = (e.NewValue as Func<UIElement>)?.Invoke();
        }
    }

    internal LazyList()
    {
        var items = new FrameworkElementFactory(typeof(ItemsPresenter));
        items.SetValue(MarginProperty, new Thickness(12, 0, 12, 10));
        var scroll = new FrameworkElementFactory(typeof(ScrollViewer));
        scroll.SetValue(ScrollViewer.CanContentScrollProperty, true);
        scroll.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
        scroll.SetValue(FocusableProperty, false);
        scroll.AppendChild(items);
        Template = new ControlTemplate(typeof(ItemsControl)) { VisualTree = scroll };
        ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)));
        ItemTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(Lazy)) };
        Focusable = false;
        VirtualizingPanel.SetIsVirtualizing(this, true);
        VirtualizingPanel.SetScrollUnit(this, ScrollUnit.Pixel);
    }

    private ScrollViewer? Scroller => VisualTreeHelper.GetChildrenCount(this) > 0 ? VisualTreeHelper.GetChild(this, 0) as ScrollViewer : null;

    /// <summary>The rows, with the list left scrolled where it was.</summary>
    internal void Fill(IReadOnlyList<Func<UIElement>> rows)
    {
        var offset = Scroller?.VerticalOffset ?? 0;
        ItemsSource = rows;
        if (offset > 0)
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => Scroller?.ScrollToVerticalOffset(offset));
    }

    internal void ToTop()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => Scroller?.ScrollToVerticalOffset(0));
        Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () => Scroller?.ScrollToVerticalOffset(0));      // rows made on the way there moved it
    }

    /// <summary>A row brought into view; the rows above it may not be made yet, so the panel makes it first.</summary>
    internal void To(int index) => Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
    {
        if (index >= Items.Count || Panel(this) is not { } panel)
            return;
        panel.BringIndexIntoViewPublic(index);
        UpdateLayout();
        (ItemContainerGenerator.ContainerFromIndex(index) as FrameworkElement)?.BringIntoView();
    });

    private static VirtualizingPanel? Panel(DependencyObject from)
    {
        for (var n = 0; n < VisualTreeHelper.GetChildrenCount(from); n++)
        {
            var c = VisualTreeHelper.GetChild(from, n);
            if ((c as VirtualizingPanel ?? Panel(c)) is { } p)
                return p;
        }
        return null;
    }
}
