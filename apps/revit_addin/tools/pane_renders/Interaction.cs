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
        if (rows.Views!.Sets is not null && TopicView.Of(rows.Views, fields, null) is { } topics)
        {
            // with check sets the questions are asked inside each topic (Ben's decision 4 of 2026-12-06; review round 1 of
            // PR 5: this drove What to fix, a view the switch no longer offers then): Topics, as the architect sees it,
            // each topic on opened to its questions (their boxes and lists) and its results
            view.UseView(ResultsViewKind.Topics);
            foreach (var box in topics.On.Where(b => !view.IsOpenKey(b.Key)))
                view.ToggleOpen(box.Key);
        }
        else
        {
            view.UseView(ResultsViewKind.WhatToFix);                 // without check sets the questions card is What to fix's
            // the questions card open (its boxes and lists), and the groups a person works through opened below it
            foreach (var g in rows.Views.Fix.Where(g => g.Kind is FixKind.OpenQuestion or FixKind.Decide or FixKind.Measure))
                view.ToggleOpen(ResultViewList.GroupKey(g));
        }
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
        var more = Program.FindAll<Expander>((SetupView)scroll.Content).Single(e => e.IsExpanded);   // More facts (the others folded)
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
        // a box with the keyboard, its cursor at the end: Enter draws the form again; the box keeps the keyboard and its
        // cursor stays at the end, so the next key typed goes after the value (review round 1: it went to the start)
        // (a fact's box: the address box's Enter looks the address up, drawing nothing until the lookup answers)
        if (Program.FindAll<TextBox>((SetupView)scroll.Content).FirstOrDefault(t => t.IsVisible && !Equals(t.Tag, SetupView.AddressTag)) is { } box)
        {
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset + box.TranslatePoint(new Point(0, 0), scroll).Y - 120);
            Program.Settle(view);
            var label = System.Windows.Automation.AutomationProperties.GetName(box);
            box.Focus();
            box.Text = "2";
            box.CaretIndex = box.Text.Length;
            box.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(box)!, 0, Key.Enter) { RoutedEvent = Keyboard.KeyDownEvent });
            Program.Settle(view);
            var now = Keyboard.FocusedElement as TextBox;
            Program.Check(now is not null && !ReferenceEquals(now, box) && System.Windows.Automation.AutomationProperties.GetName(now) == label
                          && now.CaretIndex == now.Text.Length && now.Text.Length > 0,
                          $"setup Enter in “{label}”: the box made again keeps the keyboard with its cursor after the value " +
                          $"(cursor {now?.CaretIndex} of {now?.Text.Length})");
        }
        // the keyboard on a control the wheel has scrolled out of view: a redraw nobody clicked (the place's options
        // arriving) keeps the view where it is (review round 1: putting the keyboard back scrolled the view to it)
        {
            var form = (SetupView)scroll.Content;
            var toggle = Program.FindAll<ToggleButton>(form).First(t => t.IsVisible && t.TranslatePoint(new Point(0, 0), scroll).Y is > 40 and < 300);
            toggle.Focus();
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset + scroll.ViewportHeight + 200);
            Program.Settle(view);
            var at = scroll.VerticalOffset;
            h.Redraw();
            Program.Settle(view);
            Program.Check(Math.Abs(scroll.VerticalOffset - at) < 1,
                          $"setup redraw with the keyboard on a control scrolled away: the view stays ({at:0} → {scroll.VerticalOffset:0})");
        }
        // the keyboard on a control half cut off at the top (the wheel moved it): a redraw nobody clicked leaves it there,
        // keyboard and all, rather than scrolling it into view (review round 3: giving the keyboard back did)
        {
            var form = (SetupView)scroll.Content;
            var toggle = Program.FindAll<ToggleButton>(form).First(t => t.IsVisible && t.TranslatePoint(new Point(0, 0), scroll).Y is > 40 and < 300);
            var name = System.Windows.Automation.AutomationProperties.GetName(toggle);
            toggle.Focus();
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset + toggle.TranslatePoint(new Point(0, 0), scroll).Y + toggle.ActualHeight / 2);
            Program.Settle(view);
            var at = scroll.VerticalOffset;
            h.Redraw();
            Program.Settle(view);
            var focused = Keyboard.FocusedElement as FrameworkElement;
            Program.Check(Math.Abs(scroll.VerticalOffset - at) < 1 && focused is not null
                          && System.Windows.Automation.AutomationProperties.GetName(focused) == name,
                          $"setup redraw with the keyboard on “{name}”, half cut off at the top: the view stays ({at:0} → {scroll.VerticalOffset:0}) and it keeps the keyboard");
        }
        window.Close();
    }
}
