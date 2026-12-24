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
            Tag = MenuTag, IsEditable = false, IsTextSearchEnabled = false, MinWidth = 110, MaxDropDownHeight = SetupFacts.DropDownHeight(choices.Count + 1),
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
        // only the architect's own pick is a choice: selecting what is shown above is not
        combo.SelectionChanged += (_, _) =>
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
        };
        // closed, a key never answers (orchestrator review round 2 of #666): a WPF ComboBox moves its selection on the
        // arrows, Home, End and the page keys (and a typed letter, with text search on: off here), and each move would be
        // taken as the architect's pick. Those keys and Space open the list instead, as the button it replaced did (a
        // ComboBox opens by itself only on Alt+Up / Alt+Down and F4); in the open list WPF only moves the highlight, and a
        // choice is made by a click or Enter
        combo.PreviewKeyDown += (_, e) =>
        {
            if (!combo.IsDropDownOpen && W.Input.Keyboard.Modifiers == W.Input.ModifierKeys.None && OpensList(e.Key))
            {
                combo.IsDropDownOpen = true;
                e.Handled = true;
            }
        };
        var hint = new C.TextBlock { Text = ChooseMenu.Blank, IsHitTestVisible = false, Margin = new W.Thickness(9, 0, 24, 0), VerticalAlignment = W.VerticalAlignment.Center };
        EntryView.Typed(hint, "type.body");
        hint.SetResourceReference(C.TextBlock.ForegroundProperty, PanelTokens.TextMuted);
        hint.Visibility = blank ? W.Visibility.Visible : W.Visibility.Collapsed;
        var grid = new C.Grid { HorizontalAlignment = W.HorizontalAlignment.Right, VerticalAlignment = W.VerticalAlignment.Center };
        grid.Children.Add(combo);
        grid.Children.Add(hint);
        return grid;
    }

    /// <summary>The keys that open a closed <see cref="Menu"/>'s list, never moving its answer.</summary>
    internal static bool OpensList(W.Input.Key key) => key is W.Input.Key.Space or W.Input.Key.Up or W.Input.Key.Down or W.Input.Key.Left
        or W.Input.Key.Right or W.Input.Key.Home or W.Input.Key.End or W.Input.Key.PageUp or W.Input.Key.PageDown;

    /// <summary>The dropdown inside a <see cref="Menu"/>, or null: the control isn't one.</summary>
    internal static C.ComboBox? Box(W.DependencyObject control) =>
        control as C.ComboBox ?? (control as C.Grid)?.Children.OfType<C.ComboBox>().FirstOrDefault(c => Equals(c.Tag, MenuTag));
}
