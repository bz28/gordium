using Gordium.Revit.Reading;
using W = System.Windows;
using C = System.Windows.Controls;
using I = System.Windows.Input;
using M = System.Windows.Media;
using S = System.Windows.Shapes;

namespace Gordium.Revit.Addin;

/// <summary>
/// The two answer controls the pane asks with (design pass sections 5, 10 and 12; Decisions 5 and 6, Ben 2026-12-20):
/// a Yes / No toggle that starts blank (<see cref="Toggle"/>: knob in the middle, dashed outline, "Not answered"), and,
/// for a question with other answers, a "Choose… ▾" menu with "Clear answer" (<see cref="Menu"/>). Both choose into a
/// draft only: nothing is written until Save. What each click does is <see cref="YesNoToggle"/>'s and
/// <see cref="ChooseMenu"/>'s (Gordium.Revit.Reading, tested); this only draws it and passes the click on. A saved answer
/// is drawn in the marked colour, never the pass green, and never with a pass tick.
/// </summary>
internal static class AnswerSwitch
{
    /// <summary>The tags the renders find the parts by.</summary>
    internal const string ToggleTag = "answer.toggle";
    internal const string ToggleWordsTag = "answer.toggle.words";
    internal const string MenuTag = "answer.menu";
    internal const string ClearTag = "answer.clear";

    /// <summary>The track's size: 34 × 18 px, the knob 14 px.</summary>
    internal const double TrackWidth = 34, TrackHeight = 18, Knob = 14;

    /// <summary>A Yes / No toggle with its words to its left ("Not answered", "Yes", "No").</summary>
    /// <param name="name">The question, as a screen reader says it.</param>
    /// <param name="choices">The question's two choices (<see cref="YesNoToggle.Fits"/>).</param>
    /// <param name="chosen">The architect's answer not saved yet, or null.</param>
    /// <param name="held">What Project Information holds, or null (blank).</param>
    /// <param name="choose">A value chosen (the control kept where it is on screen).</param>
    /// <param name="forget">The unsaved answer taken back.</param>
    internal static C.StackPanel Toggle(string name, IReadOnlyList<FieldChoice> choices, string? chosen, string? held,
                                        Action<W.FrameworkElement, string> choose, Action<W.FrameworkElement> forget)
    {
        ArgumentNullException.ThrowIfNull(choices);
        ArgumentNullException.ThrowIfNull(choose);
        ArgumentNullException.ThrowIfNull(forget);
        var face = YesNoToggle.Face(choices, chosen, held);
        var help = YesNoToggle.Help(choices, chosen, held);
        var words = new C.TextBlock
        {
            Text = YesNoToggle.Words(face), VerticalAlignment = W.VerticalAlignment.Center, Margin = new W.Thickness(0, 0, 6, 0),
            Tag = ToggleWordsTag,
        };
        EntryView.Typed(words, face == ToggleFace.Blank ? "type.caption" : "type.body");
        words.SetResourceReference(C.TextBlock.ForegroundProperty, face == ToggleFace.Blank ? PanelTokens.TextMuted : PanelTokens.Text);

        // the track: filled in the marked colour for Yes, the line colour for No, the surface with a dashed muted outline
        // for blank; the knob right for Yes, left for No, in the middle for blank
        var track = new C.Grid { Width = TrackWidth, Height = TrackHeight };
        var fill = new S.Rectangle { RadiusX = TrackHeight / 2, RadiusY = TrackHeight / 2, StrokeThickness = 1 };
        if (face == ToggleFace.Blank)
        {
            fill.SetResourceReference(S.Shape.FillProperty, PanelTokens.BgSurface);
            fill.SetResourceReference(S.Shape.StrokeProperty, PanelTokens.TextMuted);
            fill.StrokeDashArray = new M.DoubleCollection([2.0, 2.0]);
        }
        else
        {
            fill.SetResourceReference(S.Shape.FillProperty, face == ToggleFace.Yes ? PanelTokens.Marked : PanelTokens.Line);
            fill.SetResourceReference(S.Shape.StrokeProperty, face == ToggleFace.Yes ? PanelTokens.Marked : PanelTokens.TextMuted);
        }
        track.Children.Add(fill);
        var knob = new S.Ellipse
        {
            Width = Knob, Height = Knob, VerticalAlignment = W.VerticalAlignment.Center,
            HorizontalAlignment = face switch
            {
                ToggleFace.Yes => W.HorizontalAlignment.Right,
                ToggleFace.No => W.HorizontalAlignment.Left,
                _ => W.HorizontalAlignment.Center,
            },
            Margin = new W.Thickness(2, 0, 2, 0),
        };
        if (face == ToggleFace.Blank)
            knob.SetResourceReference(S.Shape.FillProperty, PanelTokens.Line);
        else
        {
            knob.Fill = M.Brushes.White;
            knob.Stroke = new M.SolidColorBrush(M.Color.FromArgb(0x44, 0, 0, 0));
            knob.StrokeThickness = 0.5;
        }
        track.Children.Add(knob);

        var button = new C.Button
        {
            Content = track, Padding = new W.Thickness(0), BorderThickness = new W.Thickness(0), Background = M.Brushes.Transparent,
            Cursor = I.Cursors.Hand, Tag = ToggleTag, ToolTip = help, VerticalAlignment = W.VerticalAlignment.Center,
            Template = Bare.Value,
        };
        // named by its question alone, the same in the form drawn again (the pane keeps the control used by its name:
        // ResultsView.SetupAnchor); its state said as its status
        W.Automation.AutomationProperties.SetName(button, name);
        W.Automation.AutomationProperties.SetItemStatus(button, YesNoToggle.Words(face));
        W.Automation.AutomationProperties.SetHelpText(button, help);

        void Apply(ToggleTap tap)
        {
            switch (tap.Tap)
            {
                case YesNoTap.Choose:
                    choose(button, tap.Value!);
                    break;
                case YesNoTap.Forget:
                    forget(button);
                    break;
            }
        }
        // a mouse click answers by the half clicked when blank (a key's click, Space or Enter, has no half: it answers
        // nothing on a blank toggle, never a side the architect didn't pick)
        // the half comes only from the left button released on this toggle while pressed (ToggleRelease), for the click
        // that release makes (WPF's Button clicks in its own mouse-up handling, before the handler that clears it); a
        // click with none (a key, a screen reader's or voice control's invoke) has no half
        var release = new ToggleRelease();
        button.PreviewMouseLeftButtonUp += (_, e) => release.Released(e.GetPosition(button).X, button.ActualWidth, button.IsPressed);
        button.AddHandler(W.UIElement.MouseLeftButtonUpEvent, new I.MouseButtonEventHandler((_, _) => release.Clear()), handledEventsToo: true);
        button.Click += (_, _) => Apply(YesNoToggle.Click(choices, chosen, held, release.Take()));
        button.PreviewKeyDown += (_, e) =>
        {
            bool? yes = e.Key switch
            {
                I.Key.Y or I.Key.Right => true,
                I.Key.N or I.Key.Left => false,
                _ => null,
            };
            if (yes is { } y)
            {
                e.Handled = true;
                Apply(YesNoToggle.Set(choices, chosen, held, y));
            }
            else if (e.Key is I.Key.Delete or I.Key.Back && YesNoToggle.CanClear(chosen))
            {
                e.Handled = true;
                forget(button);
            }
        };
        button.ContextMenu = ClearMenu(chosen, held, () => forget(button));

        var row = new C.StackPanel { Orientation = C.Orientation.Horizontal, HorizontalAlignment = W.HorizontalAlignment.Right };
        row.Children.Add(words);
        row.Children.Add(button);
        return row;
    }

    /// <summary>The toggle's right-click menu: "Clear answer", greyed (saying why on hover) where there is nothing of the
    /// architect's to take back.</summary>
    private static C.ContextMenu ClearMenu(string? chosen, string? held, Action clear)
    {
        var item = new C.MenuItem
        {
            Header = YesNoToggle.ClearAnswer, IsEnabled = YesNoToggle.CanClear(chosen), Tag = ClearTag,
            ToolTip = YesNoToggle.ClearWords(chosen, held),
        };
        C.ToolTipService.SetShowOnDisabled(item, true);
        item.Click += (_, _) => clear();
        var menu = new C.ContextMenu();
        menu.Items.Add(item);
        return menu;
    }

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
        W.Automation.AutomationProperties.SetItemStatus(button, blank ? YesNoToggle.NotAnswered : said);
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
            Header = YesNoToggle.ClearAnswer, IsEnabled = YesNoToggle.CanClear(chosen), Tag = ClearTag, ToolTip = YesNoToggle.ClearWords(chosen, held),
        };
        C.ToolTipService.SetShowOnDisabled(clear, true);
        clear.Click += (_, _) => forget(button);
        menu.Items.Add(clear);
        button.ContextMenu = menu;
        button.Click += (_, _) => menu.IsOpen = true;
        return button;
    }

    /// <summary>A button drawn as its content, with the shared 2 px focus ring round it when the keyboard is on it.</summary>
    private static readonly Lazy<C.ControlTemplate> Bare = new(() =>
    {
        var root = new W.FrameworkElementFactory(typeof(C.Grid));
        var box = new W.FrameworkElementFactory(typeof(C.Border));
        box.SetValue(C.Border.BackgroundProperty, M.Brushes.Transparent);
        box.SetValue(C.Border.PaddingProperty, new W.Thickness(2));
        box.AppendChild(new W.FrameworkElementFactory(typeof(C.ContentPresenter)));
        root.AppendChild(box);
        var template = new C.ControlTemplate(typeof(C.Button)) { VisualTree = root };
        template.Seal();
        return template;
    });
}
