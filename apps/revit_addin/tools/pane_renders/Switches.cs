using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using Gordium.Revit.Addin;
using Gordium.Revit.Reading;

namespace Gordium.Revit.PaneRenders;

/// <summary>The No | Yes switch as the renders read it (GOD-54, <see cref="YesNoSwitch.Answer"/>): its row, its name and
/// state, its sides and its undo arrow.</summary>
internal static class Switches
{
    /// <summary>Every visible yes/no switch row under <paramref name="root"/> (Setup's optional facts, the questions).</summary>
    internal static IEnumerable<StackPanel> All(DependencyObject root) =>
        Program.FindAll<StackPanel>(root).Where(s => s.IsVisible && Equals(s.Tag, YesNoSwitch.AnswerTag));

    /// <summary>The switch's frame (named by its question, its state as its status).</summary>
    internal static Border Frame(StackPanel row) => Program.FindAll<Border>(row).First(b => Equals(b.Tag, YesNoSwitch.Tag));

    internal static string Name(StackPanel row) => AutomationProperties.GetName(Frame(row));

    /// <summary>"Not answered", "Yes" or "No".</summary>
    internal static string Status(StackPanel row) => AutomationProperties.GetItemStatus(Frame(row));

    /// <summary>The sides, left to right.</summary>
    internal static List<ToggleButton> Sides(StackPanel row) =>
        [.. Program.FindAll<ToggleButton>(row).Where(t => Equals(t.Tag, YesNoSwitch.SideTag))];

    internal static ToggleButton Side(StackPanel row, string label) => Sides(row).Single(t => t.Content as string == label);

    /// <summary>Two sides, neither selected: not answered, never a No nobody gave.</summary>
    internal static bool NeitherSelected(StackPanel row) => Sides(row) is { Count: 2 } s && s.All(t => t.IsChecked != true);

    /// <summary>The selected side's words, or null.</summary>
    internal static string? Selected(StackPanel row) => Sides(row).FirstOrDefault(t => t.IsChecked == true)?.Content as string;

    /// <summary>The undo arrow, where it shows.</summary>
    internal static Button? Undo(StackPanel row) =>
        Program.FindAll<Button>(row).FirstOrDefault(b => b.IsVisible && Equals(b.Tag, YesNoSwitch.UndoTag));

    /// <summary>A click on a side or the arrow, as WPF's ButtonBase raises it (the keyboard put on it first, as a click
    /// does).</summary>
    internal static void Click(ButtonBase b)
    {
        b.Focus();
        b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, b));
    }

    /// <summary>A screen reader's Toggle, the keyboard's Space and a click each make the same tap (review of #617: the
    /// sides were plain ToggleButtons, and a screen reader's Toggle flipped a side with no Click, so the pane showed an
    /// answer the draft didn't hold). A blank question and one chosen Yes: the Yes side's peer toggled, the side shown is
    /// the draft's, and its toggle state says so. Fails on revert (a plain ToggleButton side: Yes shown, the draft
    /// blank; Yes cleared, the draft still Yes).</summary>
    internal static void ScreenReaderToggle()
    {
        FieldChoice[] choices = [new("Yes", "Yes"), new("No", "No")];
        foreach (var start in new string?[] { null, "Yes" })
        {
            foreach (var how in new[] { "screen reader", "Space" })
            {
                var draft = start;
                var row = YesNoSwitch.Answer("Corner lot", choices, start, null, (_, v) => draft = v, _ => draft = null);
                var window = new Window
                {
                    Content = row, Width = 340, Height = 120, WindowStyle = WindowStyle.None, ShowInTaskbar = false,
                    Left = -20000, Top = -20000, ShowActivated = false,
                };
                window.Show();
                Program.Settle(row);
                var yes = Side(row, "Yes");
                var peer = UIElementAutomationPeer.CreatePeerForElement(yes);
                var toggle = peer?.GetPattern(PatternInterface.Toggle) as IToggleProvider;
                if (how == "screen reader")
                    toggle?.Toggle();
                else
                {
                    yes.Focus();
                    var source = PresentationSource.FromVisual(yes)!;
                    yes.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Space) { RoutedEvent = Keyboard.KeyDownEvent });
                    yes.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Space) { RoutedEvent = Keyboard.KeyUpEvent });
                }
                Program.Settle(row);
                var shown = Selected(row);
                var want = start is null ? "Yes" : null;                  // blank: Yes chosen; Yes chosen: dropped
                var state = toggle?.ToggleState;
                Program.Check(toggle is not null && draft == want && shown == want
                              && state == (want == "Yes" ? ToggleState.On : ToggleState.Off),
                              $"switch side {how}, {(start is null ? "blank" : "Yes chosen")}: Yes pressed, the draft {draft ?? "blank"} and the side shown " +
                              $"{shown ?? "none"} agree ({want ?? "blank"} wanted; toggle state {state?.ToString() ?? "no toggle"})");
                window.Close();
            }
        }
    }
}
