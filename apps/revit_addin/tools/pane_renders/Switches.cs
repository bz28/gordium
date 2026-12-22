using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Gordium.Revit.Addin;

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
}
