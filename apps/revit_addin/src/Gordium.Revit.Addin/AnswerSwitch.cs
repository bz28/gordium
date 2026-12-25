using Gordium.Revit.Reading;
using W = System.Windows;
using C = System.Windows.Controls;

namespace Gordium.Revit.Addin;

/// <summary>
/// The menu the pane asks a question with when its answers aren't one Yes and one No (design pass sections 5, 10 and 12;
/// Decisions 5 and 6, Ben 2026-12-20): Setup's one dropdown (GOD-55, Ben's review of Dec 21: four menu styles were one
/// too many), the themed ComboBox the project's own fields use (PanelStyles.xaml), "Choose…" in it until answered, every
/// choice, then "Clear answer". Its list scrolls inside itself (<see cref="SetupFacts.DropDownHeight"/>), shows the
/// answer selected, and Escape closes it with the keyboard back on the field; the page under it stays still. It used to
/// be a button opening a context menu, built anew on every open (GOD-51: slow to open). A yes/no question is the No | Yes
/// switch (<see cref="YesNoSwitch.Answer"/>, GOD-54). It chooses into a draft only: nothing is written until Save. What
/// each pick does is <see cref="ChooseMenu"/>'s (Gordium.Revit.Reading, tested); this only draws it and passes the pick
/// on. A saved answer is never drawn in the pass green, nor with a pass tick.
/// </summary>
internal static class AnswerSwitch
{
    /// <summary>The tags the renders find the parts by.</summary>
    internal const string MenuTag = "answer.menu";
    internal const string ClearTag = "answer.clear";

    /// <summary>The dropdown for a single question with more than two answers, in a grid with "Choose…" over it while
    /// nothing is chosen or held (<see cref="Box"/> finds the dropdown in it).</summary>
    internal static C.Grid Menu(string name, IReadOnlyList<FieldChoice> choices, string? chosen, string? held,
                                Action<W.FrameworkElement, string> choose, Action<W.FrameworkElement> forget)
    {
        ArgumentNullException.ThrowIfNull(choices);
        ArgumentNullException.ThrowIfNull(choose);
        ArgumentNullException.ThrowIfNull(forget);
        var said = ChooseMenu.Words(choices, chosen, held);
        var shown = YesNoAnswer.Selected(chosen, held);
        var blank = shown is null;
        var combo = new C.ComboBox
        {
            Tag = MenuTag, IsEditable = false, MinWidth = 110, MaxDropDownHeight = SetupFacts.DropDownHeight(choices.Count + 1),
            HorizontalAlignment = W.HorizontalAlignment.Right, VerticalAlignment = W.VerticalAlignment.Center,
            ToolTip = blank ? "Not answered: the rules that need it say needs review." : said,
        };
        W.Automation.AutomationProperties.SetName(combo, name);
        W.Automation.AutomationProperties.SetItemStatus(combo, blank ? ChooseMenu.NotAnswered : said);
        foreach (var c in choices)
            combo.Items.Add(new C.ComboBoxItem { Content = c.Label, Tag = c.Value });
        // a held value that is none of the choices is said as it is held, never dropped (ChooseMenu.Words)
        if (shown is not null && choices.All(c => c.Value != shown))
            combo.Items.Insert(0, new C.ComboBoxItem { Content = said, Tag = shown });
        // a line between the choices and "Clear answer": a ComboBox wraps a bare Separator in a row that can be chosen,
        // so it is a row of its own that can't
        combo.Items.Add(new C.ComboBoxItem { Content = new C.Separator(), IsEnabled = false, Focusable = false, IsHitTestVisible = false });
        var clear = new C.ComboBoxItem
        {
            Content = ChooseMenu.ClearAnswer, IsEnabled = ChooseMenu.CanClear(chosen), Tag = ClearTag, ToolTip = ChooseMenu.ClearWords(chosen, held),
        };
        C.ToolTipService.SetShowOnDisabled(clear, true);
        combo.Items.Add(clear);
        combo.SelectedItem = shown is null ? null : combo.Items.OfType<C.ComboBoxItem>().FirstOrDefault(i => Equals(i.Tag, shown));
        PickOnly(combo, () =>
        {
            if (combo.SelectedItem is not C.ComboBoxItem item)
                return;
            if (ReferenceEquals(item, clear))
            {
                forget(combo);
                return;
            }
            var tap = ChooseMenu.Pick(chosen, held, (string)item.Tag);
            if (tap.Tap == YesNoTap.Choose)
                choose(combo, tap.Value!);
            else if (tap.Tap == YesNoTap.Forget)
                forget(combo);
        });
        var hint = new C.TextBlock { Text = ChooseMenu.Blank, IsHitTestVisible = false, Margin = new W.Thickness(9, 0, 24, 0), VerticalAlignment = W.VerticalAlignment.Center };
        EntryView.Typed(hint, "type.body");
        hint.SetResourceReference(C.TextBlock.ForegroundProperty, PanelTokens.TextMuted);
        hint.Visibility = blank ? W.Visibility.Visible : W.Visibility.Collapsed;
        var grid = new C.Grid { HorizontalAlignment = W.HorizontalAlignment.Right, VerticalAlignment = W.VerticalAlignment.Center };
        grid.Children.Add(combo);
        grid.Children.Add(hint);
        return grid;
    }

    /// <summary>Setup's one rule for a dropdown (#666, GOD-208): it answers only on a pick in its open list, by a click
    /// or by Enter / F4 / Alt+Up / Alt+Down there (<paramref name="pick"/> is then called, the selection being the pick).
    /// A WPF ComboBox moves a closed list's selection on the arrows, Home, End, Left and Right (with or without Shift or
    /// Ctrl), on a typed letter (text search is turned off here) and on the wheel while it has the keyboard, and a Save
    /// then wrote an answer nobody chose. Closed, those keys and Space open the list first, so they never move it (any
    /// modifier but Alt: a ComboBox opens by itself only on Alt+Up / Alt+Down and F4). Any other change of selection
    /// (the wheel, a UI Automation Select while the list is closed, one set from code) is put back as it was and passes
    /// nothing on. Call it once the dropdown shows its first selection, in place of a SelectionChanged
    /// handler of its own.</summary>
    internal static void PickOnly(C.ComboBox combo, Action pick)
    {
        ArgumentNullException.ThrowIfNull(combo);
        ArgumentNullException.ThrowIfNull(pick);
        combo.IsTextSearchEnabled = false;
        var start = combo.SelectedItem;
        var committing = false;
        var reverting = false;
        combo.SelectionChanged += (_, _) =>
        {
            if (reverting)
                return;
            if (!combo.IsDropDownOpen && !committing)
            {
                reverting = true;
                combo.SelectedItem = start;
                reverting = false;
                return;
            }
            pick();
        };
        combo.PreviewKeyDown += (_, e) =>
        {
            var alt = (W.Input.Keyboard.Modifiers & W.Input.ModifierKeys.Alt) != 0;
            var key = e.Key == W.Input.Key.System ? e.SystemKey : e.Key;
            if (!combo.IsDropDownOpen && !alt && OpensList(key))
            {
                combo.IsDropDownOpen = true;
                e.Handled = true;
            }
            else if (combo.IsDropDownOpen && key == W.Input.Key.Tab)
            {
                // Tab in the open list leaves it: closed with the answer as it was (no pick), the keyboard on to the
                // next field, or the one before with Shift (live eval of #666, 2026-12-25: WPF keeps the list open and
                // moves through its lines)
                var back = (W.Input.Keyboard.Modifiers & W.Input.ModifierKeys.Shift) != 0;
                combo.IsDropDownOpen = false;
                combo.Focus();
                combo.MoveFocus(new W.Input.TraversalRequest(back ? W.Input.FocusNavigationDirection.Previous : W.Input.FocusNavigationDirection.Next));
                e.Handled = true;
            }
            else if (combo.IsDropDownOpen && (key is W.Input.Key.Enter or W.Input.Key.F4 || alt && key is W.Input.Key.Up or W.Input.Key.Down))
            {
                // WPF closes the list, then selects the highlighted line: that selection is the pick
                committing = true;
                combo.Dispatcher.BeginInvoke(() => committing = false, W.Threading.DispatcherPriority.Loaded);
            }
        };
        // the list no taller than the pane gives it, toward the side with room, so a long one scrolls inside on a short
        // pane (live eval of #666): every dropdown sharing this rule
        combo.DropDownOpened += (_, _) => FitList(combo, combo.Items.Count);
    }

    /// <summary>A dropdown's list held to the room the pane gives it (<see cref="SetupFacts.DropDownIn"/>): down while the
    /// lines fit below or below has the more room, else up, no taller than that side's room inside the pane's own window
    /// (a dockable pane's window is the pane), so a long list scrolls inside rather than running past the pane.</summary>
    internal static void FitList(C.ComboBox combo, int lines)
    {
        ArgumentNullException.ThrowIfNull(combo);
        if (W.PresentationSource.FromVisual(combo)?.RootVisual is not W.FrameworkElement root || !root.IsAncestorOf(combo))
            return;
        var top = combo.TransformToAncestor(root).Transform(new W.Point(0, 0)).Y;
        var below = root.ActualHeight - (top + combo.ActualHeight);
        var (height, up) = SetupFacts.DropDownIn(lines, below, top);
        combo.MaxDropDownHeight = height;
        // the list opens toward the side it was held to, never down past a short pane (WPF flips it only at the monitor)
        if (combo.Template?.FindName("PART_Popup", combo) is C.Primitives.Popup popup)
            popup.Placement = up ? C.Primitives.PlacementMode.Top : C.Primitives.PlacementMode.Bottom;
    }

    /// <summary>A popup of the form's own (the groups' ticks) fitted as a dropdown's list is (<see cref="FitList"/>):
    /// toward the side of <paramref name="anchor"/> with room inside the pane, <paramref name="frame"/> no taller than that
    /// side's room, so it scrolls inside rather than running past a short pane (orchestrator review round 5 of #666).</summary>
    internal static void FitPopup(W.FrameworkElement anchor, C.Primitives.Popup popup, W.FrameworkElement frame, int lines)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        ArgumentNullException.ThrowIfNull(popup);
        ArgumentNullException.ThrowIfNull(frame);
        if (W.PresentationSource.FromVisual(anchor)?.RootVisual is not W.FrameworkElement root || !root.IsAncestorOf(anchor))
            return;
        var top = anchor.TransformToAncestor(root).Transform(new W.Point(0, 0)).Y;
        var below = root.ActualHeight - (top + anchor.ActualHeight);
        var (height, up) = SetupFacts.DropDownIn(lines, below, top);
        frame.MaxHeight = height;
        popup.Placement = up ? C.Primitives.PlacementMode.Top : C.Primitives.PlacementMode.Bottom;
    }

    /// <summary>The keys that open a closed <see cref="Menu"/>'s list, never moving its answer.</summary>
    internal static bool OpensList(W.Input.Key key) => key is W.Input.Key.Space or W.Input.Key.Up or W.Input.Key.Down or W.Input.Key.Left
        or W.Input.Key.Right or W.Input.Key.Home or W.Input.Key.End or W.Input.Key.PageUp or W.Input.Key.PageDown;

    /// <summary>The dropdown inside a <see cref="Menu"/>, or null: the control isn't one.</summary>
    internal static C.ComboBox? Box(W.DependencyObject control) =>
        control as C.ComboBox ?? (control as C.Grid)?.Children.OfType<C.ComboBox>().FirstOrDefault(c => Equals(c.Tag, MenuTag));
}
