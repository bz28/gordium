using Gordium.Revit.Reading;
using W = System.Windows;
using C = System.Windows.Controls;
using M = System.Windows.Media;

namespace Gordium.Revit.Addin;

/// <summary>
/// The Yes / No switch Setup uses for every yes/no fact (GOD-21, Ben approved 2026-12-19), and, as No | Yes with an undo
/// arrow (<see cref="Answer"/>, GOD-54), the optional facts and the results pane's questions: one rounded frame split in
/// two, styled like an iPhone segmented control. Neither side is selected until the architect taps one;
/// the selected side tapped again takes their unsaved choice back (unanswered where nothing is saved). Never a toggle
/// that starts at No: a No the architect never gave can turn a fail into a pass. What each tap does is decided by
/// <see cref="YesNoAnswer"/> (Gordium.Revit.Reading, tested); this only draws it and passes the tap on. Works for any
/// short list of sides (a "has none" line's No / Yes, smokeproof enclosures' All / Some / None).
/// </summary>
internal static class YesNoSwitch
{
    /// <summary>The switch's frame's tag, and each side's (the renders find them).</summary>
    internal const string Tag = "setup.yes_no";

    /// <summary>A side's FocusVisualStyle: none drawn by WPF, because the side draws its own 2 px ring
    /// (<see cref="FocusRing"/>, shown while the keyboard is on it); two rings would stack. The one control that does
    /// (PanelThemeTests).</summary>
    internal static readonly W.Style? OwnRing = null;
    internal const string SideTag = "setup.yes_no.side";

    /// <summary>The undo arrow's tag (<see cref="Answer"/>; the renders find it).</summary>
    internal const string UndoTag = "setup.yes_no.undo";

    /// <summary>The tag of <see cref="Answer"/>'s row (the switch and its undo arrow; the renders find it).</summary>
    internal const string AnswerTag = "answer.yes_no";

    /// <summary>The undo arrow's padding on each side: blank space around the arrow that is already part of the gap
    /// before the switch.</summary>
    private const double UndoPad = 4;

    /// <summary>The margin to leave before an answer control so the gap the eye sees is <paramref name="gap"/>. An
    /// <see cref="Answer"/> row starts with its undo arrow's padding (blank, and the whole slot is blank while the arrow is
    /// hidden), so it needs that much less. A checklist line's title keeps that width (render 03f; GOD-54 once left five
    /// titles 78 px wide, under the 80 px floor).</summary>
    internal static double GapBefore(W.FrameworkElement control, double gap) =>
        Equals(control.Tag, AnswerTag) ? Math.Max(0, gap - UndoPad) : gap;

    /// <summary>A side's look: the panel's ToggleButton (PanelStyles.xaml) but for keyboard focus, a 2 px dashed ring in
    /// the muted ink inside the side (its own, in place of the shared focus.ring: <see cref="OwnRing"/>), never the accent
    /// outline the selected side wears. A side just clicked to take its
    /// answer back keeps the keyboard, and in the accent it would look half selected on a switch left unanswered.</summary>
    internal static readonly Lazy<C.ControlTemplate> SideTemplate = new(() =>
    {
        var frame = new W.FrameworkElementFactory(typeof(C.Border), "Frame");
        frame.SetValue(C.Border.BackgroundProperty, new W.TemplateBindingExtension(C.Control.BackgroundProperty));
        frame.SetValue(C.Border.BorderBrushProperty, new W.TemplateBindingExtension(C.Control.BorderBrushProperty));
        frame.SetValue(C.Border.BorderThicknessProperty, new W.TemplateBindingExtension(C.Control.BorderThicknessProperty));
        frame.SetValue(C.Border.PaddingProperty, new W.TemplateBindingExtension(C.Control.PaddingProperty));
        frame.SetValue(C.Border.CornerRadiusProperty, new W.CornerRadius(4));
        var words = new W.FrameworkElementFactory(typeof(C.ContentPresenter));
        words.SetValue(W.FrameworkElement.HorizontalAlignmentProperty, W.HorizontalAlignment.Center);
        words.SetValue(W.FrameworkElement.VerticalAlignmentProperty, W.VerticalAlignment.Center);
        words.SetValue(C.ContentPresenter.RecognizesAccessKeyProperty, true);
        frame.AppendChild(words);
        var focus = new W.FrameworkElementFactory(typeof(System.Windows.Shapes.Rectangle), FocusRing);
        focus.SetValue(W.UIElement.VisibilityProperty, W.Visibility.Collapsed);
        focus.SetValue(W.FrameworkElement.MarginProperty, new W.Thickness(3));
        focus.SetValue(System.Windows.Shapes.Rectangle.RadiusXProperty, 3.0);
        focus.SetValue(System.Windows.Shapes.Rectangle.RadiusYProperty, 3.0);
        focus.SetValue(System.Windows.Shapes.Shape.StrokeThicknessProperty, PanelTokens.FocusRing);   // the 2 px ring (Shared rules)
        focus.SetValue(System.Windows.Shapes.Shape.StrokeDashArrayProperty, new M.DoubleCollection([2.0, 2.0]));
        focus.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, PanelTokens.TextMuted);
        focus.SetValue(W.UIElement.IsHitTestVisibleProperty, false);
        var root = new W.FrameworkElementFactory(typeof(C.Grid));
        root.AppendChild(frame);
        root.AppendChild(focus);
        var template = new C.ControlTemplate(typeof(C.Primitives.ToggleButton)) { VisualTree = root };
        W.Trigger On(W.DependencyProperty p, object value, params W.Setter[] setters)
        {
            var t = new W.Trigger { Property = p, Value = value };
            foreach (var x in setters)
                t.Setters.Add(x);
            return t;
        }
        W.Setter Token(W.DependencyProperty p, string key, string? target) =>
            target is null ? new(p, new W.DynamicResourceExtension(key)) : new(p, new W.DynamicResourceExtension(key), target);
        template.Triggers.Add(On(W.UIElement.IsMouseOverProperty, true, Token(C.Border.BackgroundProperty, PanelTokens.BgHover, "Frame")));
        template.Triggers.Add(On(C.Primitives.ToggleButton.IsCheckedProperty, true,
                                 Token(C.Border.BackgroundProperty, PanelTokens.BgSelected, "Frame"),
                                 Token(C.Border.BorderBrushProperty, PanelTokens.Accent, "Frame")));
        // keyboard focus: the dashed ring, never the accent (the selected look)
        template.Triggers.Add(On(W.UIElement.IsKeyboardFocusedProperty, true, new W.Setter(W.UIElement.VisibilityProperty, W.Visibility.Visible, FocusRing)));
        template.Triggers.Add(On(W.UIElement.IsEnabledProperty, false, Token(C.Control.ForegroundProperty, PanelTokens.TextMuted, null)));
        template.Seal();
        return template;
    });

    /// <summary>The name of a side's keyboard focus ring in <see cref="SideTemplate"/> (the renders look for it).</summary>
    internal const string FocusRing = "FocusRing";

    /// <summary>The switch for a fact.</summary>
    /// <param name="name">The fact's name, as a screen reader says it ("Corner lot: Yes").</param>
    /// <param name="choices">The sides, in order: each a label and the value it chooses.</param>
    /// <param name="chosen">The architect's choice not saved yet (the draft), or null.</param>
    /// <param name="held">What Project Information holds now, or null (blank).</param>
    /// <param name="choose">A side chosen: the side's control (kept where it is on screen) and its value.</param>
    /// <param name="forget">The architect's unsaved choice taken back (SetupDraft.Forget).</param>
    /// <param name="stretch">Fill the width (a required fact's own row), else as narrow as its words, on the right.</param>
    /// <param name="current">The draft's choice as it is now, read after each tap (GOD-52: the form is drawn again only
    /// after the pane shows the tap, so the switch shows what the draft holds at once, never what it guessed); null: the
    /// value the tap chose (the form drawn again at once, as before).</param>
    /// <param name="changed">Called after each tap with the choice now held, once the switch shows it.</param>
    internal static C.Border Make(string name, IReadOnlyList<FieldChoice> choices, string? chosen, string? held,
                                  Action<W.FrameworkElement, string> choose, Action<W.FrameworkElement> forget, bool stretch,
                                  Func<string?>? current = null, Action<string?>? changed = null) =>
        Built(name, choices, chosen, held, choose, forget, stretch, current, changed).Frame;

    /// <summary><see cref="Make"/>'s switch, with what sets it to a choice held now (the sides, their hover words and the
    /// switch's status, as the form drawn again would make them: GOD-52).</summary>
    private static (C.Border Frame, Action<string?> Set) Built(string name, IReadOnlyList<FieldChoice> choices, string? chosen, string? held,
                                                               Action<W.FrameworkElement, string> choose, Action<W.FrameworkElement> forget, bool stretch,
                                                               Func<string?>? current, Action<string?>? changed)
    {
        ArgumentNullException.ThrowIfNull(choices);
        ArgumentNullException.ThrowIfNull(choose);
        ArgumentNullException.ThrowIfNull(forget);
        var selected = YesNoAnswer.Selected(chosen, held);
        string LabelOf(string value) => choices.FirstOrDefault(c => c.Value == value)?.Label ?? value;
        // the hover says what the status says: words Revit holds that are neither side read as not answered (round 2)
        var sideHeld = YesNoSwitchState.HeldSide(choices, held);
        var words = YesNoAnswer.Words(chosen, sideHeld, LabelOf);
        var grid = new C.Grid();
        C.Border frame = null!;                               // made below, once its sides are (Set reads it)
        // the selected side in the panel's selected fill and accent outline (the ToggleButton style), never in heavier
        // type: a side that grew on a tap would move the one beside it from under the pointer
        var sides = new List<(C.Primitives.ToggleButton Button, string Value)>();
        void Show(string? value)
        {
            foreach (var (b, v) in sides)
                b.IsChecked = v == value;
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
            var side = new Side
            {
                Content = c.Label, IsChecked = selected == c.Value, MinWidth = stretch ? 0 : 48, Padding = new W.Thickness(12, 3, 12, 3),
                Margin = new W.Thickness(2), BorderThickness = new W.Thickness(1), BorderBrush = M.Brushes.Transparent,
                Background = M.Brushes.Transparent, Tag = SideTag, ToolTip = YesNoSwitchState.SideWords(chosen, sideHeld, c.Value, LabelOf),
                Template = SideTemplate.Value, FocusVisualStyle = OwnRing,
            };
            W.Automation.AutomationProperties.SetName(side, $"{name}: {c.Label}");
            W.Automation.AutomationProperties.SetHelpText(side, (string)side.ToolTip);
            var value = c.Value;
            side.Click += (_, _) =>
            {
                // a side never flips itself (Side.OnToggle): it shows what the tap means, so nothing on screen ever shows
                // an answer the draft doesn't hold, even before the form is drawn again; then what the draft holds now
                // (GOD-52: the form is drawn again after the pane shows this, and a second tap before it reads the
                // switch as it is now, never as it was drawn)
                switch (YesNoAnswer.Tap(chosen, held, value))
                {
                    case YesNoTap.Choose:
                        Show(value);
                        choose(side, value);
                        Set(current is null ? value : current());
                        break;
                    case YesNoTap.Forget:
                        Show(held);
                        forget(side);
                        Set(current is null ? null : current());
                        break;
                    default:
                        Show(YesNoAnswer.Selected(chosen, held));    // saved: kept as it is
                        break;
                }
            };
            C.Grid.SetColumn(side, grid.ColumnDefinitions.Count - 1);
            grid.Children.Add(side);
            sides.Add((side, value));
        }
        frame = new C.Border
        {
            Child = grid, BorderThickness = new W.Thickness(1), CornerRadius = new W.CornerRadius(6), Tag = Tag,
            Margin = new W.Thickness(0, 4, 0, 0), ToolTip = words,
            HorizontalAlignment = stretch ? W.HorizontalAlignment.Stretch : W.HorizontalAlignment.Right,
        };
        frame.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.Line);
        W.Automation.AutomationProperties.SetName(frame, name);
        W.Automation.AutomationProperties.SetHelpText(frame, words);
        W.Automation.AutomationProperties.SetItemStatus(frame, YesNoSwitchState.Status(choices, chosen, held));
        // the switch set to the choice held now: what the form drawn again would show (its sides, their hover words, its
        // status), then the caller told (GOD-52)
        void Set(string? now)
        {
            chosen = now;
            Show(YesNoAnswer.Selected(now, held));
            foreach (var (b, v) in sides)
            {
                b.ToolTip = YesNoSwitchState.SideWords(now, sideHeld, v, LabelOf);
                W.Automation.AutomationProperties.SetHelpText(b, (string)b.ToolTip);
            }
            var said = YesNoAnswer.Words(now, sideHeld, LabelOf);
            frame.ToolTip = said;
            W.Automation.AutomationProperties.SetHelpText(frame, said);
            W.Automation.AutomationProperties.SetItemStatus(frame, YesNoSwitchState.Status(choices, now, held));
            changed?.Invoke(now);
        }
        return (frame, Set);
    }

    /// <summary>A yes/no question's No | Yes switch where it is one line among others (Setup's optional facts, the results
    /// pane's questions; GOD-54): both sides empty until the architect clicks one, the selected side clicked again
    /// dropping their unsaved choice, and, beside a changed answer (chosen here, not saved), an undo arrow that drops it
    /// too, so the switch shows what the model holds again. The arrow never writes anything (a saved answer is undone
    /// with Revit's Ctrl+Z). The arrow sits on the switch's left, its place kept while hidden, so the switch never moves.</summary>
    /// <param name="name">The question, as a screen reader says it (each side "Corner lot: No").</param>
    /// <param name="choices">The question's one Yes and one No (<see cref="YesNoSwitchState.Fits"/>), in any order.</param>
    /// <param name="chosen">The architect's choice not saved yet (the draft), or null.</param>
    /// <param name="held">What Project Information holds now, as one of the choices, or null (blank).</param>
    /// <param name="choose">A side chosen: the side's control (kept where it is on screen) and its value.</param>
    /// <param name="forget">The unsaved choice dropped; passed the side to keep the keyboard on (the arrow goes away).</param>
    /// <param name="current">The draft's choice as it is now (<see cref="Make"/>'s): with it, a tap shows at once on the
    /// switch and its undo arrow, before the form is drawn again (GOD-52).</param>
    /// <param name="changed">Called after each tap (a side, or the arrow), once the switch and its arrow show it.</param>
    internal static C.StackPanel Answer(string name, IReadOnlyList<FieldChoice> choices, string? chosen, string? held,
                                        Action<W.FrameworkElement, string> choose, Action<W.FrameworkElement> forget,
                                        Func<string?>? current = null, Action? changed = null)
    {
        ArgumentNullException.ThrowIfNull(forget);
        C.Button undo = null!;                               // made below (the switch's tap shows or hides it)
        var canUndo = YesNoSwitchState.CanUndo(chosen, held);
        void Changed(string? now)
        {
            canUndo = YesNoSwitchState.CanUndo(now, held);
            undo.Visibility = canUndo ? W.Visibility.Visible : W.Visibility.Hidden;
            changed?.Invoke();
        }
        var (frame, set) = Built(name, YesNoSwitchState.Sides(choices), chosen, held, choose, forget, stretch: false, current, Changed);
        frame.Margin = new W.Thickness(0);
        frame.VerticalAlignment = W.VerticalAlignment.Center;
        var row = new C.StackPanel
        {
            Orientation = C.Orientation.Horizontal, HorizontalAlignment = W.HorizontalAlignment.Right, VerticalAlignment = W.VerticalAlignment.Center,
            Tag = AnswerTag,
        };
        string LabelOf(string value) => choices.FirstOrDefault(c => c.Value == value)?.Label ?? value;
        var words = YesNoSwitchState.UndoWords(held, LabelOf);
        // a curved arrow back, in the muted ink: never the accent, never a tick
        var arrow = new System.Windows.Shapes.Path
        {
            Data = M.Geometry.Parse("M 4.5,1.5 L 1.5,4.5 L 4.5,7.5 M 1.5,4.5 L 8.5,4.5 A 3.5,3.5 0 0 1 8.5,11.5 L 5,11.5"),
            StrokeThickness = 1.5, Width = 13, Height = 13, Stretch = M.Stretch.None,
            StrokeStartLineCap = M.PenLineCap.Round, StrokeEndLineCap = M.PenLineCap.Round, StrokeLineJoin = M.PenLineJoin.Round,
        };
        arrow.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, PanelTokens.TextMuted);
        // its place kept while hidden (nothing unsaved to undo), so the switch never moves when it comes or goes, in a
        // row held to the right (Setup) or to the left (the questions) alike; 2 px from the switch, whose frame and side
        // margin add 3 more, so the arrow reads as the switch's own while the title beside it keeps its width (03f)
        undo = new C.Button
        {
            Content = arrow, Tag = UndoTag, ToolTip = words, Padding = new W.Thickness(UndoPad), Margin = new W.Thickness(0, 0, 2, 0),
            BorderThickness = new W.Thickness(0), Background = M.Brushes.Transparent, VerticalAlignment = W.VerticalAlignment.Center,
            Cursor = System.Windows.Input.Cursors.Hand, Visibility = canUndo ? W.Visibility.Visible : W.Visibility.Hidden,
        };
        // the keyboard's ring drawn inside the arrow's padding (focus.ring.inside), never round it: the shared ring draws
        // 4 px outside, over the switch 2 px away and the title beside it (review of #617, round 3)
        undo.SetResourceReference(W.FrameworkElement.FocusVisualStyleProperty, "focus.ring.inside");
        W.Automation.AutomationProperties.SetName(undo, YesNoSwitchState.UndoName(name));
        W.Automation.AutomationProperties.SetHelpText(undo, words);
        // it only forgets, never chooses: the keyboard goes to the side the answer was on first (the arrow hides with the
        // choice it undoes; the form drawn again keeps the side used, keyboard and all)
        undo.Click += (_, _) =>
        {
            if (!canUndo)
                return;
            var side = Sides(frame).FirstOrDefault(b => b.IsChecked == true) ?? Sides(frame).First();
            side.Focus();
            forget(side);
            set(current is null ? null : current());           // the switch and the arrow at once (GOD-52)
        };
        row.Children.Add(undo);
        row.Children.Add(frame);
        return row;
    }

    /// <summary>A switch's side: a ToggleButton (the panel's style) that never flips itself. Its Click alone sets what it
    /// shows (Make's handler, from <see cref="YesNoAnswer.Tap"/>), whether the tap came from the mouse, the keyboard
    /// (Space, Enter) or a screen reader: its automation peer's Toggle presses it as a click does (review of #617: a
    /// screen reader's Toggle flipped IsChecked with no Click, so the pane showed an answer it wouldn't save, or hid one
    /// it would, and the switch's status went stale).</summary>
    internal sealed class Side : C.Primitives.ToggleButton, IPressesAsClick
    {
        internal Side() => SetResourceReference(StyleProperty, typeof(C.Primitives.ToggleButton));   // the panel's ToggleButton style

        /// <summary>Never flips itself: Click's handler shows the side the tap chose.</summary>
        protected override void OnToggle() { }

        /// <summary>A press, as a click: the same tap a mouse or the keyboard makes.</summary>
        internal void Press() => OnClick();

        protected override W.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new Peer(this);

        /// <summary>The ToggleButton's peer (its name, its toggle state read from IsChecked), with Toggle pressing the side.</summary>
        private sealed class Peer(Side side) : W.Automation.Peers.ToggleButtonAutomationPeer(side), W.Automation.Provider.IToggleProvider
        {
            void W.Automation.Provider.IToggleProvider.Toggle()
            {
                if (!IsEnabled())
                    throw new W.Automation.ElementNotEnabledException();
                side.Press();
            }
        }
    }

    /// <summary>The sides of a switch (<see cref="Make"/> or <see cref="Answer"/>), left to right.</summary>
    internal static IEnumerable<C.Primitives.ToggleButton> Sides(W.DependencyObject control)
    {
        foreach (var child in W.LogicalTreeHelper.GetChildren(control).OfType<W.DependencyObject>())
        {
            if (child is C.Primitives.ToggleButton { Tag: SideTag } side)
                yield return side;
            else
                foreach (var s in Sides(child))
                    yield return s;
        }
    }
}
