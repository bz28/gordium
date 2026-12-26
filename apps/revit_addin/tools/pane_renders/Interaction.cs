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
        if (rows.Views!.Sets is not null)
        {
            // the calm list (the one tree, 2026-12-14), as an architect working through it has it: the Needs input filter
            // (the questions' boxes and lists among them) and Details opened
            view.UseView(ResultsViewKind.Topics);
            foreach (var key in new[] { PaneTree.FilterKey(PaneFilter.NeedsInput), CalmPane.DetailsKey }.Where(k => !view.IsOpenKey(k)))
                view.ToggleOpen(key);
            // the Needs input filter (GOD-20; was Questions) is the tree by chapter (GOD-12 item 7): its lines that need you opened, the questions on their rows
            for (var i = 0; i < 40; i++)
            {
                Program.Settle(view);
                var shut = Program.FindAll<ListBox>(view).First().Items.OfType<CodeNodeItem>()
                                  .FirstOrDefault(n => n.Entry.CanOpen && !n.Entry.Open && n.Entry.Counts is { NeedsYou: > 0 });
                if (shut is null)
                    break;
                view.ToggleOpen(shut.Entry.Key);
            }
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
        // step 4 (GOD-21), every topic open (GOD-29: the facts by topic), so the form is long enough to scroll
        var open = new HashSet<string>([SetupView.MoreKey, SetupPages.MoreFactsKey, .. FactTopics.Order.Select(MoreFactsStep.TopicKey)]);
        SetupHandlers? h = null;
        // as SetupFlow does it: the choice in the draft, the form made again; the banner of a check refused goes (here
        // always, to move everything above the More facts)
        void Redraw() => view.RedrawSetup(SetupScreen.Build(model, sides, options, draft), draft, h!, null, open);
        h = new SetupHandlers((m, v) => { draft.Choose(m, v); Redraw(); }, (m, v) => draft.Choose(m, v), () => { }, () => { },
                              _ => { }, _ => { }, () => { }, () => { }, () => { }, Redraw) { Forget = m => { draft.Forget(m); Redraw(); } };
        view.ShowSetup("Four-unit apartment", SetupScreen.Build(model, sides, options, draft), draft, h,
                       "Gordium couldn't check yet: set what is missing below, then check again.", open);
        Program.Settle(view);
        var scroll = Program.FindAll<ScrollViewer>(view).First(v => v.Content is SetupView);
        // step 4's first topic, open (GOD-29: the facts by topic, the first open)
        var more = Program.FindAll<Expander>((SetupView)scroll.Content).First(e => e.IsExpanded && Equals(e.Tag, MoreFactsStep.TopicTag));
        scroll.ScrollToVerticalOffset(more.TranslatePoint(new Point(0, 0), (SetupView)scroll.Content).Y);
        Program.Settle(view);
        // a switch answered (GOD-54: a click on its No or Yes side): the form is made again, the side clicked stays under
        // the pointer, keeps the keyboard and shows selected, the undo arrow beside it (on its left, so the side never
        // moves)
        static string Name(FrameworkElement e) => System.Windows.Automation.AutomationProperties.GetName(e);
        IEnumerable<StackPanel> Rows() => Switches.All((SetupView)scroll.Content);
        for (var click = 0; click < 3; click++)
        {
            var label = click % 2 == 0 ? "Yes" : "No";
            var (row, top) = Rows().Where(Switches.NeitherSelected)
                .Select(r => (r, top: r.TranslatePoint(new Point(0, 0), scroll).Y)).First(x => x.top > 40 && x.top < scroll.ViewportHeight - 40);
            var target = Switches.Side(row, label);
            var name = Name(target);
            var left = target.TranslatePoint(new Point(0, 0), scroll).X;
            Switches.Click(target);
            Program.Settle(view);
            var under = Rows().SelectMany(Switches.Sides).FirstOrDefault(t => t.TranslatePoint(new Point(0, 0), scroll).Y is var y && y <= top + 5 && y + t.ActualHeight >= top + 5
                && t.TranslatePoint(new Point(0, 0), scroll).X is var x && Math.Abs(x - left) < 1);
            var focused = Keyboard.FocusedElement as FrameworkElement;
            var now = Rows().FirstOrDefault(r => Switches.Sides(r).Any(t => Name(t) == name));
            Program.Check(under is not null && Name(under) == name && under.IsChecked == true && ReferenceEquals(focused, under)
                          && now is not null && Switches.Status(now) == label && Switches.Undo(now) is not null,
                          $"setup switch {click + 1}: “{name}” clicked, selected, stays under the pointer and keeps the keyboard after the form is " +
                          $"made again, the undo arrow beside it (under it now: {(under is null ? "nothing" : Name(under) + (under.IsChecked == true ? ", selected" : ""))}; " +
                          $"keyboard on {(focused is null ? "nothing" : Name(focused) is { Length: > 0 } f ? f : focused.GetType().Name)}; " +
                          $"arrow {(now is not null && Switches.Undo(now) is not null ? "shown" : "missing")})");
        }
        // GOD-54: a switch answered, then its selected side clicked again: neither side selected, nothing chosen, the
        // keyboard on the side; answered again, then its undo arrow: neither side selected again, nothing chosen, the
        // keyboard on the side the answer was on
        {
            var row = Rows().First(r => Switches.NeitherSelected(r)
                && r.TranslatePoint(new Point(0, 0), scroll).Y is var y && y > 20 && y < scroll.ViewportHeight - 40);
            var name = Switches.Name(row);
            StackPanel Now() => Rows().First(r => Switches.Name(r) == name);
            var chosenBefore = draft.Count;
            Switches.Click(Switches.Side(Now(), "Yes"));
            Program.Settle(view);
            Switches.Click(Switches.Side(Now(), "Yes"));
            Program.Settle(view);
            var back = Keyboard.FocusedElement as FrameworkElement;
            Program.Check(Switches.NeitherSelected(Now()) && Switches.Undo(Now()) is null && draft.Count == chosenBefore
                          && back is not null && Name(back) == $"{name}: Yes",
                          $"setup switch “{name}”: Yes clicked twice drops the choice, neither side selected, the keyboard on Yes " +
                          $"({Switches.Status(Now())}, {draft.Count - chosenBefore} chosen, keyboard on {(back is null ? "nothing" : Name(back))})");
            Switches.Click(Switches.Side(Now(), "No"));
            Program.Settle(view);
            Program.Check(draft.Count == chosenBefore + 1 && Switches.Undo(Now()) is not null, $"setup switch “{name}”: No chosen, the undo arrow beside it");
            var overlap = Switches.Undo(Now()) is { } arrow ? Switches.RingOverlap(Now(), arrow) : "no arrow";
            Program.Check(overlap is null, $"setup switch “{name}”: the undo arrow's keyboard ring stays clear of the switch and the title ({overlap ?? "clear"})");
            Switches.Click(Switches.Undo(Now())!);
            Program.Settle(view);
            back = Keyboard.FocusedElement as FrameworkElement;
            Program.Check(Switches.NeitherSelected(Now()) && Switches.Status(Now()) == ChooseMenu.NotAnswered && Switches.Undo(Now()) is null
                          && draft.Count == chosenBefore && back is not null && Name(back) == $"{name}: No",
                          $"setup switch “{name}”: the undo arrow drops the No, neither side selected, nothing chosen, the keyboard on No " +
                          $"({Switches.Status(Now())}, {draft.Count - chosenBefore} chosen, keyboard on {(back is null ? "nothing" : Name(back))})");
        }
        // a box with the keyboard, its cursor at the end: Enter draws the form again; the box keeps the keyboard and its
        // cursor stays at the end, so the next key typed goes after the value (review round 1: it went to the start)
        // (a fact's box: the address box's Enter looks the address up, drawing nothing until the lookup answers)
        if (Program.FindAll<TextBox>((SetupView)scroll.Content).FirstOrDefault(t => t.IsVisible && !Equals(t.Tag, SetupView.AddressTag) && !Equals(t.Tag, MoreFactsStep.SearchTag)) is { } box)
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
            var toggle = Switches.All(form).SelectMany(Switches.Sides).First(t => t.IsVisible && t.TranslatePoint(new Point(0, 0), scroll).Y is > 40 and < 300);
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
            var toggle = Switches.All(form).SelectMany(Switches.Sides).First(t => t.IsVisible && t.TranslatePoint(new Point(0, 0), scroll).Y is > 40 and < 300);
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
        // GOD-7 item 5, live in Revit (2026-12-08): a write shows the form anew twice before WPF lays it out (the write's
        // own read, then Revit's DocumentChanged read); the second kept the new scroll's 0, so the form went to its top
        {
            view.ReleaseGap();
            Program.Settle(view);
            var before = Program.FindAll<ScrollViewer>(view).First(v => v.Content is SetupView);
            before.ScrollToVerticalOffset(before.ScrollableHeight / 2);
            Program.Settle(view);
            var at = before.VerticalOffset;
            const string refused = "Gordium couldn't check yet: set what is missing below, then check again.";
            // the write's reads pass no notice, as the form on screen has none (SetupFlow.Refreshed → ShowKept)
            view.ShowSetup("Four-unit apartment", SetupScreen.Build(model, sides, options, draft), draft, h!, null, open);
            view.ShowSetup("Four-unit apartment", SetupScreen.Build(model, sides, options, draft), draft, h!, null, open);
            Program.Settle(view);
            var after = Program.FindAll<ScrollViewer>(view).First(v => v.Content is SetupView);
            Program.Check(at > 0 && !ReferenceEquals(after, before) && Math.Abs(after.VerticalOffset - at) < 1,
                          $"setup shown anew twice before it is laid out (a write's read, then Revit's): the scroll kept at {at:0} ({after.VerticalOffset:0})");
            // a new notice (a check refused) opens at the top, where it says why
            view.ShowSetup("Four-unit apartment", SetupScreen.Build(model, sides, options, draft), draft, h!, refused, open);
            Program.Settle(view);
            var refusedAt = Program.FindAll<ScrollViewer>(view).First(v => v.Content is SetupView);
            Program.Check(refusedAt.VerticalOffset < 1, $"setup shown with a new notice: at its top ({refusedAt.VerticalOffset:0})");
            // review round 4: the notice went away (the write set what the refusal asked for), the form scrolled down
            // meanwhile: kept where it was, compared with the notice the form shows, never a stale one
            refusedAt.ScrollToVerticalOffset(refusedAt.ScrollableHeight / 2);
            Program.Settle(view);
            var down = refusedAt.VerticalOffset;
            view.ShowSetup("Four-unit apartment", SetupScreen.Build(model, sides, options, draft), draft, h!, null, open);
            Program.Settle(view);
            var settled = Program.FindAll<ScrollViewer>(view).First(v => v.Content is SetupView);
            Program.Check(down > 0 && Math.Abs(settled.VerticalOffset - down) < 80,
                          $"setup's notice gone with the write that settled it: the place kept ({down:0} → {settled.VerticalOffset:0}, less the notice)");
            // read only (a check running): the hover help still shows on every disabled control that has one (review round 4)
            var readOnly = (SetupView)settled.Content;
            readOnly.ReadOnly = true;
            var tipped = Program.FindAll<FrameworkElement>(readOnly).Where(e => e.ToolTip is not null).ToList();
            var hidden = tipped.Where(e => !ToolTipService.GetShowOnDisabled(e)).Select(e => e.GetType().Name).ToList();
            Program.Check(tipped.Count > 0 && hidden.Count == 0,
                          $"setup read only: every tooltip shows while disabled ({tipped.Count} tooltips; hidden: {string.Join(", ", hidden)})");
            readOnly.ReadOnly = false;
            // opened afresh (a check refused again: SetupFlow.Show's fresh) it starts at its top, where the notice says why
            view.ShowSetup("Four-unit apartment", SetupScreen.Build(model, sides, options, draft), draft, h!, refused, open, fresh: true);
            Program.Settle(view);
            Program.Check(Program.FindAll<ScrollViewer>(view).First(v => v.Content is SetupView).VerticalOffset < 1,
                          "setup opened afresh with the same notice: at its top, where the notice says why");
        }
        window.Close();
    }

    /// <summary>The Setup form as SetupFlow drives it: a choice goes into the draft and the form is made again; the
    /// banner of a check refused goes with the first redraw (as when the facts it named are set).</summary>
    private static (ResultsView View, Window Window, ScrollViewer Scroll, SetupHandlers Handlers) Form(
        RevitModel model, List<OpeningSides> sides, PlaceOptions options, SetupDraft draft, string? notice)
    {
        var view = new ResultsView(_ => { }, _ => { }, () => { }, () => { }, _ => { }, () => { }, PanelTheme.Light);
        var window = Host(view, 740);
        var open = new HashSet<string>();
        SetupHandlers? h = null;
        void Redraw() => view.RedrawSetup(SetupScreen.Build(model, sides, options, draft), draft, h!, null, open);
        h = new SetupHandlers((m, v) => { draft.Choose(m, v); Redraw(); }, (m, v) => draft.Choose(m, v), () => { }, () => { },
                              _ => { }, _ => { }, () => { }, () => { }, () => { }, Redraw);
        view.ShowSetup("Four-unit apartment", SetupScreen.Build(model, sides, options, draft), draft, h, notice, open);
        Program.Settle(view);
        return (view, window, Program.FindAll<ScrollViewer>(view).First(v => v.Content is SetupView), h);
    }

    /// <summary>"Do this later" on Rooms &amp; marks goes on as Continue does: to More facts, or back to the summary for
    /// a step opened from it; never back to step 1 (review round 2 of GOD-21 PR 2).</summary>
    internal static void RoomsLaterGoesOn(RevitModel model, List<OpeningSides> sides, PlaceOptions options)
    {
        foreach (var fromSummary in new[] { false, true })
        {
            var draft = new SetupDraft();
            var view = new ResultsView(_ => { }, _ => { }, () => { }, () => { }, _ => { }, () => { }, PanelTheme.Light);
            var window = Host(view, 740);
            var open = new HashSet<string>();
            SetupPages.Show(open, SetupPage.Rooms, fromSummary);
            (SetupPage Page, bool FromSummary)? went = null;
            var h = new SetupHandlers((m, v) => draft.Choose(m, v), (m, v) => draft.Choose(m, v), () => { }, () => { },
                                      _ => { }, _ => { }, () => { }, () => { }, () => { }, () => { })
            {
                Page = (p, f) => went = (p, f),
            };
            view.ShowSetup("Four-unit apartment", SetupScreen.Build(model, sides, options, draft), draft, h, null, open);
            Program.Settle(view);
            // GOD-21's step 3 redesign (Ben, 2026-12-19): "Do this later" is gone (it did what Continue does); the line
            // that a blank never passes is said instead
            var later = Program.FindAll<Button>(view).Any(b => b.IsVisible && Program.FindAll<TextBlock>(b).Any(t => t.Text == "Do this later"));
            var note = Program.FindAll<TextBlock>(view).Any(t => t.IsVisible && Equals(t.Tag, RoomsStep.BlankNoteTag));
            Program.Check(!later && note && went is null, $"rooms: no Do this later, the blank note said (from the summary: {fromSummary})");
            window.Close();
        }
    }

    private static double Top(FrameworkElement e, ScrollViewer scroll) => e.TranslatePoint(new Point(0, 0), scroll).Y;

    /// <summary>A dropdown choice at the very top of the form (Europa's recording, 2026-12-02): the banner above goes
    /// with the redraw, and the view can't scroll above its top, so every row moved up under the pointer and the
    /// second click landed on another row. Now the dropdown chosen in, and each step above it, stay where they were
    /// (a gap under the tabs holds them), and the next step is still under the pointer.</summary>
    internal static void SetupChoiceAtTop(RevitModel model, List<OpeningSides> sides, PlaceOptions options)
    {
        var draft = new SetupDraft();
        var (view, window, scroll, _) = Form(model, sides, options, draft, "Gordium couldn't check yet: set what is missing below, then check again.");
        var form = (SetupView)scroll.Content;
        Program.Check(scroll.VerticalOffset < 1, "setup dropdown at the top: the view is at its top");
        // the second step's dropdown (the use, under the zone), with a step above it
        var combos = Program.FindAll<ComboBox>(form).Where(c => c.IsVisible && c.TemplatedParent is null).ToList();
        if (combos.Count < 2)
        {
            Program.Check(false, $"setup dropdown at the top: two dropdowns in the steps ({combos.Count} found)");
            window.Close();
            return;
        }
        var combo = combos[1];
        var name = System.Windows.Automation.AutomationProperties.GetName(combo);
        var top = Top(combo, scroll);
        var steps = Program.FindAll<DockPanel>(form).Where(d => d.IsVisible && Equals(d.Tag, SetupView.StepTag)).ToList();
        var above = steps.Where(d => Top(d, scroll) < top - 1).Select(d => (Name: System.Windows.Automation.AutomationProperties.GetName(d), Top: Top(d, scroll))).ToList();
        var below = steps.Where(d => Top(d, scroll) > top + combo.ActualHeight).Select(d => (Name: System.Windows.Automation.AutomationProperties.GetName(d), Top: Top(d, scroll))).FirstOrDefault();
        combo.IsDropDownOpen = true;                                          // the list open, as the architect has it
        Program.Settle(view);
        combo.SelectedIndex = combo.SelectedIndex == 1 ? 0 : 1;              // the pick: the form is made again in its handler
        Program.Settle(view);
        var now = (SetupView)scroll.Content;
        var same = Program.FindAll<ComboBox>(now).FirstOrDefault(c => c.IsVisible && System.Windows.Automation.AutomationProperties.GetName(c) == name);
        var nowSteps = Program.FindAll<DockPanel>(now).Where(d => d.IsVisible && Equals(d.Tag, SetupView.StepTag)).ToList();
        double? At(string? step) => nowSteps.FirstOrDefault(d => (System.Windows.Automation.AutomationProperties.GetName(d) ?? "").Split(',')[0] == (step ?? "").Split(',')[0]) is { } d ? Top(d, scroll) : null;
        var moved = above.Where(a => At(a.Name) is not { } y || Math.Abs(y - a.Top) > 1).Select(a => a.Name).ToList();
        Program.Check(!ReferenceEquals(now, form) && same is not null && Math.Abs(Top(same, scroll) - top) < 1 && moved.Count == 0,
                      $"setup dropdown at the top: “{name}” stays at {top:0} px ({(same is null ? "gone" : $"{Top(same, scroll):0}")}) and the " +
                      $"{above.Count} step(s) above it stay too ({(moved.Count == 0 ? "none moved" : "moved: " + string.Join("; ", moved))}), the banner gone");
        if (below.Name is { } next)
            Program.Check(At(next) is { } y && Math.Abs(y - below.Top) < 1,
                          $"setup dropdown at the top: the next step (“{next}”) is still where the pointer goes ({below.Top:0} → {At(next):0})");
        // the pointer leaves the form: the gap is given back (review round 1: it stayed for the whole session)
        var gap = now.Gap;
        scroll.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = Mouse.MouseLeaveEvent });
        Program.Settle(view);
        Program.Check(gap > 0 && ((SetupView)scroll.Content).Gap == 0,
                      $"setup dropdown at the top: the gap under the tabs ({gap:0} px) is given back once the pointer leaves the form ({((SetupView)scroll.Content).Gap:0} px)");
        window.Close();
    }

    /// <summary>A wheel turn with the gap under the tabs still kept and the form scrolled some other way (the scrollbar,
    /// Tab, PageDown): the gap is given back and the rows move by the wheel's own step only, never by the gap too
    /// (review round 2 of #434: the release's scroll was only queued, so the wheel scrolled on from the old offset).</summary>
    internal static void SetupWheelWithGapKept(RevitModel model, List<OpeningSides> sides, PlaceOptions options)
    {
        var (view, window, scroll, _) = Form(model, sides, options, new SetupDraft(), "Gordium couldn't check yet: set what is missing below, then check again.");
        var form = (SetupView)scroll.Content;
        var combos = Program.FindAll<ComboBox>(form).Where(c => c.IsVisible && c.TemplatedParent is null).ToList();
        if (combos.Count < 2)
        {
            Program.Check(false, $"setup wheel with the gap kept: two dropdowns in the steps ({combos.Count} found)");
            window.Close();
            return;
        }
        var combo = combos[1];
        combo.IsDropDownOpen = true;
        Program.Settle(view);
        combo.SelectedIndex = combo.SelectedIndex == 1 ? 0 : 1;              // the banner goes: a gap is kept
        Program.Settle(view);
        var now = (SetupView)scroll.Content;
        var pad = now.Gap;
        // the gap kept at the pane's own height (as SetupChoiceAtTop), then the pane made short: room below the released
        // view for a whole step (a short pane from the start scrolls the dropdown into view, and no gap is kept)
        window.Height = 360;
        Program.Settle(view);
        var wheel = PaneScroll.WheelPixels(-PaneScroll.Notch, SystemParameters.WheelScrollLines, scroll.ViewportHeight);
        var o0 = pad + 40;                                                   // scrolled past the gap, not by the wheel
        // the scenario only shows the jump with room for a whole step and the gap below the released view: without it
        // the wheel's clamp at the bottom would hide the extra move (review round 3 of #434), so a short form fails here
        if (pad <= 0 || wheel <= 0 || scroll.ScrollableHeight - o0 < wheel + pad)
        {
            Program.Check(false, $"setup wheel with the gap kept: a gap kept ({pad:0} px) and room below it for a whole step and the gap " +
                                 $"({scroll.ScrollableHeight:0} px scrollable, {o0 + wheel + pad:0} px needed)");
            window.Close();
            return;
        }
        scroll.ScrollToVerticalOffset(o0);
        scroll.UpdateLayout();
        var step = Program.FindAll<DockPanel>(now).Where(d => d.IsVisible && Equals(d.Tag, SetupView.StepTag))
            .OrderBy(d => Math.Abs(Top(d, scroll) - scroll.ViewportHeight / 2)).FirstOrDefault();
        if (step is null)
        {
            Program.Check(false, "setup wheel with the gap kept: a step in view");
            window.Close();
            return;
        }
        var r0 = Top(step, scroll);
        WheelDown(scroll);
        Program.Settle(view);
        var moved = r0 - Top(step, scroll);
        Program.Check(now.Gap == 0 && Math.Abs(moved - wheel) < 1,
                      $"setup wheel with the gap kept: the gap ({pad:0} px) given back and the rows moved by the wheel's step ({wheel:0} px), never the gap too ({moved:0} px)");
        window.Close();
    }

    /// <summary>The occupancy groups ticked (Europa: a restaurant, A-2, F-1 and S-2): the box opens a list, a tick per
    /// group; ticking draws nothing (the form stays still), and the list closing passes the groups on once, as one text
    /// in the book's order; unticking them all is not stated, never a default group. With <c>screenReader</c>, the box
    /// and the ticks are pressed by a screen reader's Toggle, not clicked (GOD-182: a plain CheckBox's Toggle ticked it
    /// with no Click, so the group showed ticked and was never chosen).</summary>
    internal static void GroupTicks(RevitModel model, List<OpeningSides> sides, PlaceOptions options, SetupDraft draft, bool screenReader = false)
    {
        var how = screenReader ? "groups (screen reader)" : "groups";
        var (view, window, scroll, _) = Form(model, sides, options, draft, null);
        var form = (SetupView)scroll.Content;
        var box = Program.FindAll<ToggleButton>(form).FirstOrDefault(t => t.IsVisible && Equals(t.Tag, SetupView.GroupsTag));
        if (box is null)
        {
            Program.Check(false, $"{how}: the occupancy groups' box is in the form");
            window.Close();
            return;
        }
        scroll.ScrollToVerticalOffset(Math.Max(0, Top(box, scroll) - 200));
        Program.Settle(view);
        var top = Top(box, scroll);
        void Tick(ToggleButton b, string[] groups, bool on)
        {
            if (screenReader)
                Toggles.Toggle(b);                                              // the box toggled: its list opens
            else
            {
                b.IsChecked = true;
                b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, b));   // the box clicked: its list opens
            }
            Program.Settle(view);
            var popup = Program.FindAll<Popup>((SetupView)scroll.Content).Single(p => ReferenceEquals(p.PlacementTarget, b));
            Program.Check(popup.IsOpen, $"{how}: the box opens the list of groups");
            // fitted to the pane before it opened (orchestrator review round 6 of #666, F9): toward the side DropDownIn
            // chooses for its rows, no taller than that side's room
            var paneRoot = (FrameworkElement)PresentationSource.FromVisual(b)!.RootVisual;
            var boxTop = b.TransformToAncestor(paneRoot).Transform(new Point(0, 0)).Y;
            var boxBelow = paneRoot.ActualHeight - (boxTop + b.ActualHeight);
            var fit = SetupFacts.DropDownIn((OccupancyGroupWords.Words.Count + 3) / 4, boxBelow, boxTop);
            var frameHeight = ((Border)popup.Child).MaxHeight;
            var opensUp = popup.Placement == PlacementMode.Top;
            Program.Check(opensUp == fit.Up && (frameHeight <= (opensUp ? boxTop : boxBelow) - 8 || frameHeight <= SetupFacts.DropDownLeast)
                          && Math.Abs(frameHeight - fit.Height) < 0.5,
                          $"{how}: the list of groups opens {(opensUp ? "up" : "down")} as its room says, held to {frameHeight:0} px (room {(opensUp ? boxTop : boxBelow):0})");
            var ticks = ((UniformGrid)((ScrollViewer)((Border)popup.Child).Child).Content).Children.OfType<CheckBox>().ToList();
            Program.Check(ticks.Count == OccupancyGroupWords.Words.Count && ticks.All(t => Equals(t.Tag, SetupView.GroupTag)),
                          $"{how}: a tick for each of the book's {OccupancyGroupWords.Words.Count} groups ({ticks.Count})");
            var before = scroll.Content;
            foreach (var g in groups)
            {
                var t = ticks.Single(c => Equals(c.Content, g));
                if (screenReader)
                {
                    if (t.IsChecked != on)
                        Toggles.Toggle(t);
                }
                else
                {
                    t.IsChecked = on;
                    t.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, t));
                }
            }
            Program.Settle(view);
            Program.Check(ReferenceEquals(scroll.Content, before), $"{how}: ticking draws nothing (the form stays still under the list)");
            popup.IsOpen = false;                                             // the list closed: the ticks passed on, once
            Program.Settle(view);
        }
        Tick(box, ["S-2", "A-2", "F-1"], on: true);
        var shown = Program.FindAll<ToggleButton>((SetupView)scroll.Content).Single(t => t.IsVisible && Equals(t.Tag, SetupView.GroupsTag));
        var words = Program.FindAll<TextBlock>(shown).Select(t => t.Text).FirstOrDefault(t => t.Contains('-', StringComparison.Ordinal) || t == SetupView.NoGroups);
        var field = SetupScreen.Build(model, sides, options, draft).Fields.Single(f => f.Mark == Marks.OccupancyGroups);
        var (writes, problems) = draft.Writes([field]);
        Program.Check(draft.Chosen(Marks.OccupancyGroups) == "A-2, F-1, S-2" && words == "A-2, F-1, S-2"
                      && problems.Count == 0 && writes.SingleOrDefault()?.Value.Text == "A-2, F-1, S-2" && SetupSteps.Done(field, draft),
                      $"{how}: A-2, F-1 and S-2 ticked are chosen as one list (“{draft.Chosen(Marks.OccupancyGroups)}”, the box says “{words}”), " +
                      "written as the checker reads three groups, the step set");
        Program.Check(Math.Abs(Top(shown, scroll) - top) < 1, $"{how}: the box stays where it was after the form is made again ({top:0} → {Top(shown, scroll):0})");
        Tick(shown, ["A-2", "F-1", "S-2"], on: false);
        var cleared = Program.FindAll<ToggleButton>((SetupView)scroll.Content).Single(t => t.IsVisible && Equals(t.Tag, SetupView.GroupsTag));
        var said = Program.FindAll<TextBlock>(cleared).Select(t => t.Text).FirstOrDefault(t => t == SetupView.NoGroups);
        field = SetupScreen.Build(model, sides, options, draft).Fields.Single(f => f.Mark == Marks.OccupancyGroups);
        Program.Check(draft.Chosen(Marks.OccupancyGroups) == "" && said == SetupView.NoGroups && !SetupSteps.Done(field, draft)
                      && (field.Current is not null || draft.Writes([field]).Writes.Count == 0),
                      $"{how}: all unticked is not stated (“{draft.Chosen(Marks.OccupancyGroups)}”, the box says “{said}”), never a default group");
        // a short pane, the box near its foot (orchestrator review round 7 of #666, F11: at 740 px the list opened down at
        // its default height, so a lost fit passed): it must open up, held under the default, or the check says so
        scroll.ScrollToVerticalOffset(0);
        Program.Settle(view);
        var low = Program.FindAll<ToggleButton>((SetupView)scroll.Content).Single(t => t.IsVisible && Equals(t.Tag, SetupView.GroupsTag));
        var root = (FrameworkElement)PresentationSource.FromVisual(low)!.RootVisual;
        // the box scrolled to about 220 px from the pane's top, then the window cut to end 48 px under it: little room
        // below, and less above than the list's default height (CI at 60a39ce: at 366 px above it was held to its default)
        var natural = low.TransformToAncestor(root).Transform(new Point(0, 0)).Y;
        window.Height = 220 + low.ActualHeight + 48;
        Program.Settle(view);
        scroll.ScrollToVerticalOffset(Math.Max(0, natural - 220));
        Program.Settle(view);
        low = Program.FindAll<ToggleButton>((SetupView)scroll.Content).Single(t => t.IsVisible && Equals(t.Tag, SetupView.GroupsTag));
        var lowTop = low.TransformToAncestor(root).Transform(new Point(0, 0)).Y;
        var lowBelow = root.ActualHeight - (lowTop + low.ActualHeight);
        var want = SetupFacts.DropDownIn((OccupancyGroupWords.Words.Count + 3) / 4, lowBelow, lowTop);
        Program.Check(want.Up && want.Height < SetupFacts.DropDownHeight((OccupancyGroupWords.Words.Count + 3) / 4),
                      $"{how}: the short-pane case puts the box low enough that its list must open up, held under the default (below {lowBelow:0}, above {lowTop:0} px)");
        if (screenReader)
            Toggles.Toggle(low);
        else
        {
            low.IsChecked = true;
            low.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, low));
        }
        Program.Settle(view);
        var lowPopup = Program.FindAll<Popup>((SetupView)scroll.Content).Single(p => ReferenceEquals(p.PlacementTarget, low));
        var lowHeight = ((Border)lowPopup.Child).MaxHeight;
        Program.Check(lowPopup.IsOpen && lowPopup.Placement == PlacementMode.Top && Math.Abs(lowHeight - want.Height) < 0.5,
                      $"{how}: on a short pane, the box low in it, its list opens up, held to {lowHeight:0} px (wanted {want.Height:0})");
        lowPopup.IsOpen = false;
        Program.Settle(view);
        window.Close();
    }

    /// <summary>GOD-49: "16 more" folded in What's in the building closed the whole topic. A fold's Collapsed bubbles up
    /// to the topic's fold, whose handler kept the topic as closed, and the redraw that folding asks for drew it shut.
    /// Here, as the architect does it: the topic and its "N more" open, "N more" folded (the form drawn again), then
    /// opened again; the topic stays open throughout, and only "N more" folds.</summary>
    internal static void NestedFoldKeepsTopic(RevitModel model, List<OpeningSides> sides, PlaceOptions options, SetupDraft draft)
    {
        var view = new ResultsView(_ => { }, _ => { }, () => { }, () => { }, _ => { }, () => { }, PanelTheme.Light);
        var window = Host(view, 740);
        var open = new HashSet<string>([SetupPages.MoreFactsKey, MoreFactsStep.TopicKey(FactTopics.Building), SetupView.ChecklistMoreKey]);
        SetupHandlers? h = null;
        var redraws = 0;
        void Redraw()
        {
            redraws++;
            view.RedrawSetup(SetupScreen.Build(model, sides, options, draft), draft, h!, null, open);
        }
        h = new SetupHandlers((m, v) => { draft.Choose(m, v); Redraw(); }, (m, v) => draft.Choose(m, v), () => { }, () => { },
                              _ => { }, _ => { }, () => { }, () => { }, () => { }, Redraw);
        view.ShowSetup("Four-unit apartment", SetupScreen.Build(model, sides, options, draft), draft, h, null, open);
        Program.Settle(view);
        var scroll = Program.FindAll<ScrollViewer>(view).First(v => v.Content is SetupView);
        Expander? Topic() => Program.FindAll<Expander>((SetupView)scroll.Content)
            .FirstOrDefault(e => Equals(e.Tag, MoreFactsStep.TopicTag) && Program.FindAll<TextBlock>((DependencyObject)e.Header).Any(t => t.Text == FactTopics.Building));
        Expander? More() => Topic() is { } t
            ? Program.FindAll<Expander>((DependencyObject)t.Content).FirstOrDefault(e => e.Header is TextBlock { Text: var w } && w.EndsWith(" more", StringComparison.Ordinal))
            : null;
        if (Topic() is not { IsExpanded: true } || More() is not { IsExpanded: true } more)
        {
            Program.Check(false, $"GOD-49: What's in the building and its \"N more\" are open to start ({Topic()?.IsExpanded}, {More()?.IsExpanded})");
            window.Close();
            return;
        }
        more.IsExpanded = false;                                          // "N more" folded: the form is drawn again
        Program.Settle(view);
        Program.Check(redraws == 1 && Topic() is { IsExpanded: true } && More() is { IsExpanded: false },
                      $"GOD-49: folding \"N more\" folds only it; What's in the building stays open ({redraws} redraw, topic {Topic()?.IsExpanded}, more {More()?.IsExpanded})");
        More()!.IsExpanded = true;                                        // and opened again
        Program.Settle(view);
        Program.Check(redraws == 2 && Topic() is { IsExpanded: true } && More() is { IsExpanded: true }
                      && open.Contains(MoreFactsStep.TopicKey(FactTopics.Building)) && !open.Contains(MoreFactsStep.TopicShutKey(FactTopics.Building)),
                      $"GOD-49: opening \"N more\" again opens only it, the topic kept open ({Topic()?.IsExpanded}, {More()?.IsExpanded})");
        // the topic's own fold still answers its own click
        Topic()!.IsExpanded = false;
        Program.Settle(view);
        Program.Check(!open.Contains(MoreFactsStep.TopicKey(FactTopics.Building)), "GOD-49: the topic's own fold still closes it");
        window.Close();
    }

    /// <summary>GOD-58 (its scroll part): a page left and shown again opens where it was left; a page never seen yet at
    /// its top. As SetupFlow does it: the page's key in the open set, the form drawn again. More facts scrolled down,
    /// Back to Rooms (its top), then Continue to More facts: where it was.</summary>
    internal static void PageScrollKept(RevitModel model, List<OpeningSides> sides, PlaceOptions options, SetupDraft draft)
    {
        var view = new ResultsView(_ => { }, _ => { }, () => { }, () => { }, _ => { }, () => { }, PanelTheme.Light);
        var window = Host(view, 520);
        var open = new HashSet<string>([SetupPages.MoreFactsKey, .. FactTopics.Order.Select(MoreFactsStep.TopicKey)]);
        SetupHandlers? h = null;
        void Redraw() => view.RedrawSetup(SetupScreen.Build(model, sides, options, draft), draft, h!, null, open);
        h = new SetupHandlers((m, v) => { draft.Choose(m, v); Redraw(); }, (m, v) => draft.Choose(m, v), () => { }, () => { },
                              _ => { }, _ => { }, () => { }, () => { }, () => { }, Redraw);
        view.ShowSetup("Four-unit apartment", SetupScreen.Build(model, sides, options, draft), draft, h, null, open);
        Program.Settle(view);
        ScrollViewer Scroll() => Program.FindAll<ScrollViewer>(view).First(v => v.Content is SetupView);
        void Go(string? key)
        {
            open.RemoveWhere(k => k is SetupPages.MoreFactsKey or SetupPages.RoomsKey or SetupPages.CodeBooksKey or SetupPages.SummaryKey);
            if (key is not null)
                open.Add(key);
            Redraw();
            Program.Settle(view);
        }
        var more = Scroll();
        if (more.ScrollableHeight < 200)
        {
            Program.Check(false, $"GOD-58: More facts is long enough to scroll ({more.ScrollableHeight:0} px)");
            window.Close();
            return;
        }
        more.ScrollToVerticalOffset(200);
        Program.Settle(view);
        var left = Scroll().VerticalOffset;
        Go(SetupPages.RoomsKey);                                     // Back: Rooms & marks, never seen yet
        Program.Check(((SetupView)Scroll().Content).Page == SetupPage.Rooms && Scroll().VerticalOffset < 1,
                      $"GOD-58: a page never seen yet opens at its top ({Scroll().VerticalOffset:0} px)");
        Go(SetupPages.MoreFactsKey);                                 // Continue: back to More facts
        Program.Check(((SetupView)Scroll().Content).Page == SetupPage.MoreFacts && Math.Abs(Scroll().VerticalOffset - left) < 1,
                      $"GOD-58: More facts opens where it was left ({left:0} px → {Scroll().VerticalOffset:0} px)");
        window.Close();
    }

    /// <summary>GOD-208: Setup's own dropdowns (the district, the use, the sprinkler system) answer only on a pick in their
    /// open list. Before, Down, End, a letter, Shift+Down or the wheel on a closed one moved its answer, and Save wrote it.
    /// Here each closed dropdown on step 1: Down opens it and moves nothing; a move while closed (as Shift+Down or the wheel
    /// make it) is put back and chooses nothing; a pick in the open list still chooses.</summary>
    internal static void ClosedDropdownsNeverAnswer(RevitModel model, List<OpeningSides> sides, PlaceOptions options)
    {
        var draft = new SetupDraft();
        var (view, window, scroll, _) = Form(model, sides, options, draft, null);
        var fields = SetupScreen.Build(model, sides, options, draft).Fields.Select(f => f.Mark).ToList();
        string Chosen() => string.Join("|", fields.Select(m => draft.Chosen(m) ?? ""));
        var combos = Program.FindAll<ComboBox>((SetupView)scroll.Content).Where(c => c.IsVisible && c.TemplatedParent is null).Take(2).ToList();
        Program.Check(combos.Count == 2, $"GOD-208: two of step 1's dropdowns to try ({combos.Count})");
        foreach (var combo in combos)
        {
            var name = System.Windows.Automation.AutomationProperties.GetName(combo);
            var was = combo.SelectedIndex;
            var chosen = Chosen();
            combo.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(combo)!, 0, Key.Down) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            combo.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(combo)!, 0, Key.Down) { RoutedEvent = Keyboard.KeyDownEvent });
            Program.Settle(view);
            Program.Check(combo.IsDropDownOpen && combo.SelectedIndex == was && Chosen() == chosen,
                          $"GOD-208: Down on “{name}” closed opens its list and chooses nothing (selected {combo.SelectedIndex}, was {was})");
            combo.IsDropDownOpen = false;
            Program.Settle(view);
            combo.SelectedIndex = was + 1 < combo.Items.Count ? was + 1 : 0;
            Program.Settle(view);
            Program.Check(combo.SelectedIndex == was && Chosen() == chosen,
                          $"GOD-208: “{name}” moved while closed is put back, nothing chosen (selected {combo.SelectedIndex}, was {was})");
        }
        // a pick in the open list still chooses
        var first = combos[0];
        var firstName = System.Windows.Automation.AutomationProperties.GetName(first);
        var before = Chosen();
        first.IsDropDownOpen = true;
        Program.Settle(view);
        first.SelectedIndex = first.SelectedIndex + 1 < first.Items.Count ? first.SelectedIndex + 1 : 0;
        Program.Settle(view);
        Program.Check(Chosen() != before, $"GOD-208: a pick in “{firstName}”'s open list chooses it");
        window.Close();
    }
}
