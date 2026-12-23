using Gordium.Revit.Reading;
using W = System.Windows;
using C = System.Windows.Controls;

namespace Gordium.Revit.Addin;

/// <summary>
/// The "Choose… ▾" menu the pane asks a question with when its answers aren't one Yes and one No (design pass sections 5,
/// 10 and 12; Decisions 5 and 6, Ben 2026-12-20), with "Clear answer" (<see cref="Menu"/>); a yes/no question is the
/// No | Yes switch (<see cref="YesNoSwitch.Answer"/>, GOD-54). It chooses into a draft only: nothing is written until
/// Save. What each pick does is <see cref="ChooseMenu"/>'s (Gordium.Revit.Reading, tested); this only draws it and passes
/// the pick on. A saved answer is never drawn in the pass green, nor with a pass tick.
/// </summary>
internal static class AnswerSwitch
{
    /// <summary>The tags the renders find the parts by.</summary>
    internal const string MenuTag = "answer.menu";
    internal const string ClearTag = "answer.clear";

    /// <summary>The "Choose… ▾" menu for a single question with more than two answers: a button with the answer shown
    /// (or "Choose…"), opening to every choice and "Clear answer".</summary>
    internal static C.Button Menu(string name, IReadOnlyList<FieldChoice> choices, string? chosen, string? held,
                                  Action<W.FrameworkElement, string> choose, Action<W.FrameworkElement> forget)
    {
        ArgumentNullException.ThrowIfNull(choices);
        ArgumentNullException.ThrowIfNull(choose);
        ArgumentNullException.ThrowIfNull(forget);
        var said = ChooseMenu.Words(choices, chosen, held);
        var blank = YesNoAnswer.Selected(chosen, held) is null;
        var words = new C.TextBlock { Text = said + " ▾", VerticalAlignment = W.VerticalAlignment.Center };
        EntryView.Typed(words, "type.body");
        words.SetResourceReference(C.TextBlock.ForegroundProperty, blank ? PanelTokens.TextMuted : PanelTokens.Text);
        var button = new C.Button
        {
            Content = words, Padding = new W.Thickness(8, 2, 8, 2), Tag = MenuTag, HorizontalAlignment = W.HorizontalAlignment.Right,
            VerticalAlignment = W.VerticalAlignment.Center, ToolTip = blank ? "Not answered: the rules that need it say needs review." : said,
        };
        W.Automation.AutomationProperties.SetName(button, name);
        W.Automation.AutomationProperties.SetItemStatus(button, blank ? ChooseMenu.NotAnswered : said);
        var menu = new C.ContextMenu { PlacementTarget = button, Placement = C.Primitives.PlacementMode.Bottom };
        var shown = YesNoAnswer.Selected(chosen, held);
        foreach (var c in choices)
        {
            var item = new C.MenuItem { Header = c.Label, IsCheckable = false, FontWeight = c.Value == shown ? W.FontWeights.SemiBold : W.FontWeights.Normal };
            var value = c.Value;
            item.Click += (_, _) =>
            {
                var tap = ChooseMenu.Pick(chosen, held, value);
                if (tap.Tap == YesNoTap.Choose)
                    choose(button, tap.Value!);
                else if (tap.Tap == YesNoTap.Forget)
                    forget(button);
            };
            menu.Items.Add(item);
        }
        menu.Items.Add(new C.Separator());
        var clear = new C.MenuItem
        {
            Header = ChooseMenu.ClearAnswer, IsEnabled = ChooseMenu.CanClear(chosen), Tag = ClearTag, ToolTip = ChooseMenu.ClearWords(chosen, held),
        };
        C.ToolTipService.SetShowOnDisabled(clear, true);
        clear.Click += (_, _) => forget(button);
        menu.Items.Add(clear);
        button.ContextMenu = menu;
        button.Click += (_, _) => menu.IsOpen = true;
        return button;
    }
}
