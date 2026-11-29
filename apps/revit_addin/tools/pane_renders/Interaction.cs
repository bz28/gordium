using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Gordium.Revit.Addin;
using Gordium.Revit.Reading;
using Gordium.Worker;

namespace Gordium.Revit.PaneRenders;

/// <summary>Two things a picture can't show, driven as an architect does them on the add-in's own views: the mouse
/// wheel over the results list and the Setup form (one notch moves <see cref="PaneScroll.WheelPixels"/>, over a box, a
/// list of choices or a button alike; an open dropdown keeps its wheel), and a Yes / No click in Set up › More facts
/// (the form is made anew; the row clicked stays under the pointer and keeps the keyboard, even when a banner above it
/// goes away, so a quick second click lands where the architect aimed). Each is a <see cref="Program.Check"/> line.</summary>
internal static class Interaction
{
    private static Window Host(FrameworkElement view, int height)
    {
        var window = new Window
        {
            Content = view, Width = 340, Height = height, WindowStyle = WindowStyle.None, ShowInTaskbar = false,
            Left = -20000, Top = -20000, ShowActivated = false, SizeToContent = SizeToContent.Manual,
        };
        window.Show();
        return window;
    }

    /// <summary>One notch of the wheel down over <paramref name="over"/>, as Windows sends it (the tunnelling event,
    /// then the bubbling one unless handled).</summary>
    private static void WheelDown(UIElement over)
    {
        var preview = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -PaneScroll.Notch) { RoutedEvent = UIElement.PreviewMouseWheelEvent };
        over.RaiseEvent(preview);
        if (!preview.Handled)
            over.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -PaneScroll.Notch) { RoutedEvent = UIElement.MouseWheelEvent });
    }

    internal static void Wheel(CheckResult answer, IReadOnlyDictionary<string, string> labels, IReadOnlyList<SetupField> fields)
    {
        var rows = ResultRows.Build(answer, "New Construction", [], null);
        var view = new ResultsView(_ => { }, _ => { }, () => { }, () => { }, _ => { }, () => { }, PanelTheme.Light);
        var window = Host(view, 900);
        view.Show(new PanelContent("Four-unit apartment", DateTime.Now, rows, [], 0, labels, "", "", Questions: fields));
        // the questions card open (its boxes and lists), and the groups a person works through opened below it
        foreach (var g in rows.Views!.Fix.Where(g => g.Kind is FixKind.OpenQuestion or FixKind.Decide or FixKind.Measure))
            view.ToggleOpen(ResultViewList.GroupKey(g));
        Program.Settle(view);
        var list = Program.FindAll<ListBox>(view).First();
        var scroll = Program.FindAll<ScrollViewer>(list).First();
        var notch = PaneScroll.WheelPixels(-PaneScroll.Notch, SystemParameters.WheelScrollLines, scroll.ViewportHeight);
        foreach (var kind in new[] { typeof(TextBox), typeof(ComboBox), typeof(ToggleButton), typeof(TextBlock) })
        {
            scroll.ScrollToVerticalOffset(0);
            Program.Settle(view);
            var over = Program.FindAll<FrameworkElement>(list).FirstOrDefault(e => e.GetType() == kind && e.IsVisible && e.TemplatedParent is null
                                                                                   && e.TranslatePoint(new Point(0, 0), scroll).Y is > 0 and < 700);
            if (over is null)
                continue;                                                 // none on screen in this answer
            var choice = (over as ComboBox)?.SelectedIndex;
            WheelDown(over);
            Program.Settle(view);
            Program.Check(Math.Abs(scroll.VerticalOffset - notch) < 1 && (over as ComboBox)?.SelectedIndex == choice,
                          $"wheel: one notch over a {kind.Name} in the results list moves it {notch:0} px ({scroll.VerticalOffset:0}), never its choice");
        }
        // an open dropdown keeps its wheel: the list under it doesn't move
        scroll.ScrollToVerticalOffset(0);
        Program.Settle(view);
        if (Program.FindAll<ComboBox>(list).FirstOrDefault(c => c.IsVisible) is { } combo)
        {
            combo.IsDropDownOpen = true;
            Program.Settle(view);
            WheelDown(combo);
            Program.Settle(view);
            Program.Check(scroll.VerticalOffset < 1, $"wheel: an open dropdown keeps its wheel (the list stays at {scroll.VerticalOffset:0})");
            combo.IsDropDownOpen = false;
        }
        window.Close();
    }

    internal static void SetupClicks(RevitModel model, List<OpeningSides> sides, PlaceOptions options, SetupDraft draft)
    {
        var view = new ResultsView(_ => { }, _ => { }, () => { }, () => { }, _ => { }, () => { }, PanelTheme.Light);
        var window = Host(view, 740);
        var open = new HashSet<string> { SetupView.MoreKey };
        SetupHandlers? h = null;
        // as SetupFlow does it: the choice in the draft, the form made again; the banner of a check refused goes (here
        // always, to move everything above the More facts)
        void Redraw() => view.RedrawSetup(SetupScreen.Build(model, sides, options, draft), draft, h!, null, open);
        h = new SetupHandlers((m, v) => { draft.Choose(m, v); Redraw(); }, (m, v) => draft.Choose(m, v), () => { }, () => { },
                              _ => { }, _ => { }, () => { }, () => { }, () => { }, Redraw);
        view.ShowSetup("Four-unit apartment", SetupScreen.Build(model, sides, options, draft), draft, h,
                       "Gordium couldn't check yet: set what is missing below, then check again.", open);
        Program.Settle(view);
        var scroll = Program.FindAll<ScrollViewer>(view).First(v => v.Content is SetupView);
        var more = Program.FindAll<Expander>((SetupView)scroll.Content).Single();
        scroll.ScrollToVerticalOffset(more.TranslatePoint(new Point(0, 0), (SetupView)scroll.Content).Y + 200);
        Program.Settle(view);
        for (var click = 0; click < 3; click++)
        {
            var form = (SetupView)scroll.Content;
            var (target, top) = Program.FindAll<ToggleButton>(form).Where(t => t.IsVisible && t.IsChecked != true)
                .Select(t => (t, top: t.TranslatePoint(new Point(0, 0), scroll).Y)).First(x => x.top > 40 && x.top < scroll.ViewportHeight - 40);
            var name = System.Windows.Automation.AutomationProperties.GetName(target);
            var left = target.TranslatePoint(new Point(0, 0), scroll).X;
            target.Focus();                                                   // a click gives it the keyboard
            target.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, target));
            Program.Settle(view);
            var under = Program.FindAll<ToggleButton>((SetupView)scroll.Content).FirstOrDefault(t => t.IsVisible
                && t.TranslatePoint(new Point(0, 0), scroll).Y is var y && y <= top + 5 && y + t.ActualHeight >= top + 5
                && t.TranslatePoint(new Point(0, 0), scroll).X is var x && Math.Abs(x - left) < 1);
            var focused = Keyboard.FocusedElement as FrameworkElement;
            Program.Check(under is not null && System.Windows.Automation.AutomationProperties.GetName(under) == name
                          && ReferenceEquals(focused, under),
                          $"setup click {click + 1}: “{name}” stays under the pointer and keeps the keyboard after the form is made again " +
                          $"(under it now: {(under is null ? "nothing" : System.Windows.Automation.AutomationProperties.GetName(under))}; keyboard on " +
                          $"{(focused is null ? "nothing" : System.Windows.Automation.AutomationProperties.GetName(focused) is { Length: > 0 } f ? f : focused.GetType().Name)})");
        }
        window.Close();
    }
}
