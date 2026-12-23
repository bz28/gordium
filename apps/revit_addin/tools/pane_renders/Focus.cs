using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Gordium.Revit.Addin;
using Gordium.Revit.Reading;
using Gordium.Worker;

namespace Gordium.Revit.PaneRenders;

/// <summary>The pane's setup_pane_activated line (GOD-168), driven with real WPF focus on the add-in's own view and the
/// add-in's own <see cref="PaneFocus"/> (review round 4 of #622: four rounds of focus bugs slipped past checks of the
/// source text). The pane sits beside a box outside it, as Revit's view is; the clock is the test's, so "a second or
/// more away" needs no wait. Each is a <see cref="Program.Check"/> line.</summary>
internal static class Focus
{
    private sealed class Rig
    {
        internal required ResultsView View { get; init; }
        internal required Window Window { get; init; }
        internal required TextBox Outside { get; init; }
        internal required ScrollViewer Scroll { get; set; }
        internal List<(string How, double? Away)> Logged { get; } = [];
        internal DateTime Now { get; set; } = new(2026, 12, 22, 14, 0, 0);
    }

    private static Rig Build(RevitModel model, List<OpeningSides> sides, PlaceOptions options, SetupDraft draft)
    {
        var view = new ResultsView(_ => { }, _ => { }, () => { }, () => { }, _ => { }, () => { }, PanelTheme.Light);
        var outside = new TextBox { Width = 80 };                        // Revit's view, or another app: outside the pane
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(view);
        Grid.SetColumn(outside, 1);
        grid.Children.Add(outside);
        var window = new Window
        {
            Content = grid, Width = 440, Height = 740, WindowStyle = WindowStyle.None, ShowInTaskbar = false,
            Left = -20000, Top = -20000, ShowActivated = false, SizeToContent = SizeToContent.Manual,
        };
        window.Show();
        var open = new HashSet<string>();
        SetupHandlers? h = null;
        void Redraw() => view.RedrawSetup(SetupScreen.Build(model, sides, options, draft), draft, h!, null, open);
        h = new SetupHandlers((m, v) => { draft.Choose(m, v); Redraw(); }, (m, v) => draft.Choose(m, v), () => { }, () => { },
                              _ => { }, _ => { }, () => { }, () => { }, () => { }, Redraw);
        view.ShowSetup("Four-unit apartment", SetupScreen.Build(model, sides, options, draft), draft, h, null, open);
        Program.Settle(view);
        var rig = new Rig
        {
            View = view, Window = window, Outside = outside,
            Scroll = Program.FindAll<ScrollViewer>(view).First(v => v.Content is SetupView),
        };
        _ = new PaneFocus(view, (how, away) => rig.Logged.Add((how, away)), () => rig.Now);
        return rig;
    }

    private static string Said(Rig r) => r.Logged.Count == 0 ? "none" : string.Join(", ", r.Logged.Select(l => $"{l.How} {l.Away?.ToString("0.0") ?? "null"}"));

    private static string On() => Keyboard.FocusedElement is FrameworkElement f
        ? f.GetType().Name + (System.Windows.Automation.AutomationProperties.GetName(f) is { Length: > 0 } n ? " “" + n + "”" : "")
        : Keyboard.FocusedElement?.GetType().Name ?? "nothing";

    internal static void Run(RevitModel model, List<OpeningSides> sides, PlaceOptions options, SetupDraft filled, CheckResult answer,
                             IReadOnlyDictionary<string, string> labels)
    {
        SaveAndCheck(model, sides, options, filled, answer, labels);
        DropdownPick(model, sides, options);
        AwayAndBack(model, sides, options, filled);
    }

    /// <summary>(a) Save and check, as SetupFlow runs it: the footer's button has the keyboard; the form drawn again
    /// (Save's own redraw), the progress put in its place (Progress(Reading): the Results tab), then the results in the
    /// progress's place. The keyboard stays in the pane through each, and the next click in the pane, long after, is no
    /// return. Fails on revert of the hand-back (ResultsView.ShowBody, KeepKeyboard): the keyboard left with the form.</summary>
    private static void SaveAndCheck(RevitModel model, List<OpeningSides> sides, PlaceOptions options, SetupDraft filled, CheckResult answer,
                                     IReadOnlyDictionary<string, string> labels)
    {
        var r = Build(model, sides, options, filled);
        var save = FootButton(r);
        if (save is null)
        {
            Program.Check(false, "focus (a): the form's foot button");
            r.Window.Close();
            return;
        }
        save.Focus();
        Program.Settle(r.View);
        r.Logged.Clear();                                                // the first focus, from nothing, is a return
        var first = r.View.IsKeyboardFocusWithin;
        r.View.RedrawSetup(SetupScreen.Build(model, sides, options, filled), filled, Handlers(), null, []);
        Program.Settle(r.View);
        var afterRedraw = r.View.IsKeyboardFocusWithin;
        r.View.Progress(CheckStage.Reading, r.Now);
        Program.Settle(r.View);
        var afterProgress = r.View.IsKeyboardFocusWithin;
        r.View.Progress(CheckStage.Checking, r.Now);
        r.View.Show(new PanelContent("Four-unit apartment", DateTime.Now, ResultRows.Build(answer, "New Construction", [], null), [], 0, labels, "", ""));
        Program.Settle(r.View);
        var afterResults = r.View.IsKeyboardFocusWithin;
        var on = On();
        r.Now = r.Now.AddSeconds(30);
        var inPane = Program.FindAll<Control>(r.View).FirstOrDefault(c => c.IsVisible && c.Focusable && c.IsEnabled && c is not ScrollViewer
            && !ReferenceEquals(c, Keyboard.FocusedElement) && c.Focus());
        Program.Settle(r.View);
        Program.Check(first && afterRedraw && afterProgress && afterResults && inPane is not null && r.Logged.All(l => l.How != "focus"),
                      $"focus (a): Save and check's redraw, progress and results keep the keyboard in the pane (in it: {first}, " +
                      $"{afterRedraw}, {afterProgress}, {afterResults}; on {on}), and a click in the pane 30 s later is no return (logged: {Said(r)})");
        r.Window.Close();
    }

    /// <summary>The form's foot's button (Continue, or Save and check on the summary): outside the form's scroll.</summary>
    private static Button? FootButton(Rig r) =>
        Program.FindAll<Button>(r.View).LastOrDefault(b => b.IsVisible && b.IsEnabled && b.Focusable
                                                          && !Program.FindAll<Button>(r.Scroll).Contains(b) && IsIn(b, System.Windows.Media.VisualTreeHelper.GetParent(r.Scroll)));

    private static bool IsIn(DependencyObject d, DependencyObject? root)
    {
        for (var p = d; p is not null; p = System.Windows.Media.VisualTreeHelper.GetParent(p))
            if (ReferenceEquals(p, root))
                return true;
        return false;
    }

    private static SetupHandlers Handlers() =>
        new((_, _) => { }, (_, _) => { }, () => { }, () => { }, _ => { }, _ => { }, () => { }, () => { }, () => { }, () => { });

    /// <summary>(b) A dropdown opened, an item in its list taking the keyboard, and the choice made two seconds later:
    /// the list is the pane's own (a popup, a window of its own), so nothing is logged. Fails on revert of
    /// PaneFocus.Inside to the visual parents alone: the open list read as leaving the pane, the choice as a return.</summary>
    private static void DropdownPick(RevitModel model, List<OpeningSides> sides, PlaceOptions options)
    {
        var draft = new SetupDraft();
        var r = Build(model, sides, options, draft);
        var combo = Program.FindAll<ComboBox>(r.View).FirstOrDefault(c => c.IsVisible && c.TemplatedParent is null && c.Items.Count > 1);
        if (combo is null)
        {
            Program.Check(false, "focus (b): a dropdown in the form");
            r.Window.Close();
            return;
        }
        combo.Focus();
        Program.Settle(r.View);
        r.Logged.Clear();
        combo.IsDropDownOpen = true;
        Program.Settle(r.View);
        var item = combo.ItemContainerGenerator.ContainerFromIndex(combo.SelectedIndex == 1 ? 0 : 1) as ComboBoxItem;
        var inList = item is not null && item.Focus();
        Program.Settle(r.View);
        var inPopup = item is not null && PresentationSource.FromVisual(item) is { } ps && !ReferenceEquals(ps, PresentationSource.FromVisual(r.View));
        r.Now = r.Now.AddSeconds(2);
        combo.SelectedIndex = combo.SelectedIndex == 1 ? 0 : 1;           // the pick: the form is made again in its handler
        combo.IsDropDownOpen = false;
        Program.Settle(r.View);
        Program.Check(inList && inPopup && r.View.IsKeyboardFocusWithin && r.Logged.All(l => l.How != "focus"),
                      $"focus (b): a dropdown's list taking the keyboard, its choice made 2 s later, is no leaving and no return " +
                      $"(item focused: {inList}, in its own window: {inPopup}; keyboard on {On()}; logged: {Said(r)})");
        r.Window.Close();
    }

    /// <summary>(c) The keyboard to a box outside the pane (Revit's view), two seconds there, then back on a control in
    /// the pane: one return logged, two seconds away. Fails on revert of the leaving's record (PaneFocus's
    /// LostKeyboardFocus) or a swap flag hiding it (review round 3 of #622).</summary>
    private static void AwayAndBack(RevitModel model, List<OpeningSides> sides, PlaceOptions options, SetupDraft filled)
    {
        var r = Build(model, sides, options, filled);
        var save = FootButton(r);
        save?.Focus();
        Program.Settle(r.View);
        r.Logged.Clear();
        var outside = r.Outside.Focus();
        Program.Settle(r.View);
        r.Now = r.Now.AddSeconds(2);
        var back = save is not null && save.Focus();
        Program.Settle(r.View);
        var focus = r.Logged.Where(l => l.How == "focus").ToList();
        Program.Check(outside && back && focus.Count == 1 && focus[0].Away is >= 1,
                      $"focus (c): away to a box outside the pane for 2 s and back logs one return, away 1 s or more (button: {save is not null}, outside focused: {outside}; logged: {Said(r)})");
        r.Window.Close();
    }
}
