using Gordium.Revit.Reading;
using W = System.Windows;
using C = System.Windows.Controls;
using M = System.Windows.Media;

namespace Gordium.Revit.Addin;

/// <summary>
/// The Yes / No switch Setup uses for every yes/no fact (GOD-21, Ben approved 2026-12-19): one rounded frame split in
/// two, [ Yes | No ], styled like an iPhone segmented control. Neither side is selected until the architect taps one;
/// the selected side tapped again takes their unsaved choice back (unanswered where nothing is saved). Never a toggle
/// that starts at No: a No the architect never gave can turn a fail into a pass. What each tap does is decided by
/// <see cref="YesNoAnswer"/> (Gordium.Revit.Reading, tested); this only draws it and passes the tap on. Works for any
/// short list of sides (a "has none" line's No / Yes, smokeproof enclosures' All / Some / None).
/// </summary>
internal static class YesNoSwitch
{
    /// <summary>The switch's frame's tag, and each side's (the renders find them).</summary>
    internal const string Tag = "setup.yes_no";
    internal const string SideTag = "setup.yes_no.side";

    /// <summary>The switch for a fact.</summary>
    /// <param name="name">The fact's name, as a screen reader says it ("Corner lot: Yes").</param>
    /// <param name="choices">The sides, in order: each a label and the value it chooses.</param>
    /// <param name="chosen">The architect's choice not saved yet (the draft), or null.</param>
    /// <param name="held">What Project Information holds now, or null (blank).</param>
    /// <param name="choose">A side chosen: the side's control (kept where it is on screen) and its value.</param>
    /// <param name="forget">The architect's unsaved choice taken back (SetupDraft.Forget).</param>
    /// <param name="stretch">Fill the width (a required fact's own row), else as narrow as its words, on the right.</param>
    internal static C.Border Make(string name, IReadOnlyList<FieldChoice> choices, string? chosen, string? held,
                                  Action<W.FrameworkElement, string> choose, Action<W.FrameworkElement> forget, bool stretch)
    {
        ArgumentNullException.ThrowIfNull(choices);
        ArgumentNullException.ThrowIfNull(choose);
        ArgumentNullException.ThrowIfNull(forget);
        var selected = YesNoAnswer.Selected(chosen, held);
        string LabelOf(string value) => choices.FirstOrDefault(c => c.Value == value)?.Label ?? value;
        var words = YesNoAnswer.Words(chosen, held, LabelOf);
        var grid = new C.Grid();
        var sides = new List<(C.Primitives.ToggleButton Button, string Value)>();
        void Show(string? value)
        {
            foreach (var (b, v) in sides)
            {
                b.IsChecked = v == value;
                b.FontWeight = v == value ? W.FontWeights.SemiBold : W.FontWeights.Normal;
            }
        }
        for (var i = 0; i < choices.Count; i++)
        {
            var c = choices[i];
            if (i > 0)
            {
                // the hairline between two sides
                grid.ColumnDefinitions.Add(new C.ColumnDefinition { Width = new W.GridLength(1) });
                var line = new C.Border { Width = 1, Margin = new W.Thickness(0, 4, 0, 4) };
                line.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.Line);
                C.Grid.SetColumn(line, grid.ColumnDefinitions.Count - 1);
                grid.Children.Add(line);
            }
            grid.ColumnDefinitions.Add(new C.ColumnDefinition { Width = stretch ? new W.GridLength(1, W.GridUnitType.Star) : W.GridLength.Auto });
            var side = new C.Primitives.ToggleButton
            {
                Content = c.Label, IsChecked = selected == c.Value, MinWidth = stretch ? 0 : 48, Padding = new W.Thickness(12, 3, 12, 3),
                Margin = new W.Thickness(2), BorderThickness = new W.Thickness(1), BorderBrush = M.Brushes.Transparent,
                Background = M.Brushes.Transparent, Tag = SideTag, ToolTip = words,
                FontWeight = selected == c.Value ? W.FontWeights.SemiBold : W.FontWeights.Normal,
            };
            W.Automation.AutomationProperties.SetName(side, $"{name}: {c.Label}");
            W.Automation.AutomationProperties.SetHelpText(side, words);
            var value = c.Value;
            side.Click += (_, _) =>
            {
                // a ToggleButton flips itself on a click: the sides are set to what the tap means first, so nothing on
                // screen ever shows an answer the draft doesn't hold, even before the form is drawn again
                switch (YesNoAnswer.Tap(chosen, held, value))
                {
                    case YesNoTap.Choose:
                        Show(value);
                        choose(side, value);
                        break;
                    case YesNoTap.Forget:
                        Show(held);
                        forget(side);
                        break;
                    default:
                        Show(selected);                       // saved: kept as it is
                        break;
                }
            };
            C.Grid.SetColumn(side, grid.ColumnDefinitions.Count - 1);
            grid.Children.Add(side);
            sides.Add((side, value));
        }
        var frame = new C.Border
        {
            Child = grid, BorderThickness = new W.Thickness(1), CornerRadius = new W.CornerRadius(6), Tag = Tag,
            Margin = new W.Thickness(0, 4, 0, 0), ToolTip = words,
            HorizontalAlignment = stretch ? W.HorizontalAlignment.Stretch : W.HorizontalAlignment.Right,
        };
        frame.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.Line);
        W.Automation.AutomationProperties.SetName(frame, name);
        W.Automation.AutomationProperties.SetHelpText(frame, words);
        return frame;
    }
}
