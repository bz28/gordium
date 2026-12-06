using Gordium.Revit.Reading;
using W = System.Windows;
using C = System.Windows.Controls;
using I = System.Windows.Input;

namespace Gordium.Revit.Addin;

/// <summary>What the card asks the pane to do: draw it again for another choice (a tick, a phase), or keep a choice and
/// list the results for it.</summary>
internal sealed record TopicsCardHandlers(Action<CheckSetChoice> Draft, Action<CheckSetChoice> Confirm);

/// <summary>
/// "What should Gordium check first?" as the pane draws it (docs/decisions/2026-12-04_check_first_topics.md; the design's
/// "In Revit: what applies" board): the phases as chips, each topic that applies with its tick, its rule count and its
/// reason, a line for any fail in a topic left unticked (listed all the same), the topics that don't apply folded with
/// why, then Show results and Show every topic. What is on the card and every decision in it is CheckFirst's (tested in
/// Gordium.Revit.Reading.Tests); this file only draws it. Every colour a token; every control named for the keyboard
/// and a screen reader.
/// </summary>
internal static class TopicsCardView
{
    /// <summary>The card's tag (the renders find it by it).</summary>
    internal const string Tag = "pane.first_card";

    private const string Body = "type.body";
    private const string Caption = "type.caption";

    internal static W.FrameworkElement Build(TopicsCard card, TopicsCardHandlers on)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(on);
        var page = new C.StackPanel { Tag = Tag };
        var box = new C.StackPanel();
        box.Children.Add(EntryView.Typed(new C.TextBlock { Text = CheckFirst.Title, TextWrapping = W.TextWrapping.Wrap }, "type.title"));
        box.Children.Add(EntryView.Muted(CheckFirst.Intro, top: 4));
        // a fail in a topic left unticked: said at the top, in the fails' colour with their glyph, above any topic (the
        // UX audit of 2026-12-06: under the list it was below the fold, and grey)
        if (card.OffFailsWords is { } offFails)
            box.Children.Add(FailLine(offFails, OffFailsTag, new W.Thickness(0, 10, 0, 0), Body));
        box.Children.Add(Phases(card, on));
        foreach (var t in card.Applying)
            box.Children.Add(Topic(card, t, on));
        page.Children.Add(Frame(box));
        if (card.NotApplying.Count > 0)
            page.Children.Add(Frame(NotApplying(card), top: 10));
        page.Children.Add(Foot(card, on));
        return page;
    }

    /// <summary>The phases, one chip each (the team's names) and All; the one the ticks are, pressed.</summary>
    private static C.WrapPanel Phases(TopicsCard card, TopicsCardHandlers on)
    {
        var chips = new C.WrapPanel { Margin = new W.Thickness(0, 10, 0, 6) };
        W.Automation.AutomationProperties.SetName(chips, "Phases");
        var keys = card.Catalog.Presets.Select(p => p.Key).Append(CheckSetCatalog.All);
        foreach (var key in keys)
        {
            var words = card.Choice.NameOf(key, card.Catalog);
            var chip = new C.Primitives.ToggleButton
            {
                Content = EntryView.Typed(new C.TextBlock { Text = key == CheckSetCatalog.All ? "All" : words }, Caption),
                IsChecked = card.Preset == key, Padding = new W.Thickness(9, 2, 9, 2), Margin = new W.Thickness(0, 0, 4, 4),
                Tag = "preset:" + key,
                ToolTip = key == CheckSetCatalog.All ? "Every topic: the permit view" : $"Tick the topics usually settled in {words}",
            };
            W.Automation.AutomationProperties.SetName(chip, key == CheckSetCatalog.All ? "All topics" : words);
            chip.Click += (_, e) =>
            {
                e.Handled = true;
                on.Draft(card.Choice.Pick(key));
            };
            chips.Children.Add(chip);
        }
        return chips;
    }

    /// <summary>One topic that applies: its tick, its name and rule count, its reason under them. The words sit beside
    /// the tick in a grid of their own (the pane renders, PR 1: inside the tick's content they were measured unbounded,
    /// so the reasons ran past the pane's edge and the rule counts were cut); a click on them ticks too.</summary>
    private static C.Grid Topic(TopicsCard card, TopicLine t, TopicsCardHandlers on)
    {
        var line = new C.Grid { Margin = new W.Thickness(0, 8, 0, 0) };
        line.ColumnDefinitions.Add(new C.ColumnDefinition { Width = W.GridLength.Auto });
        line.ColumnDefinitions.Add(new C.ColumnDefinition { Width = new W.GridLength(1, W.GridUnitType.Star) });
        line.ColumnDefinitions.Add(new C.ColumnDefinition { Width = W.GridLength.Auto });
        var box = new C.CheckBox
        {
            IsChecked = t.On, VerticalAlignment = W.VerticalAlignment.Top, Margin = new W.Thickness(0, 2, 6, 0),
            Tag = "set:" + t.Set.Key, ToolTip = t.Set.Covers,
        };
        W.Automation.AutomationProperties.SetName(box, $"{t.Set.Name}, {t.RulesWords}. {t.Reason}");
        // one way to tick, whichever is clicked: the box flips, then the choice follows it (review round 4: the words'
        // own handler worked out the new state apart from the box's)
        void Ticked() => on.Draft(card.Choice.Toggle(t.Set.Key, box.IsChecked == true, card.Catalog));
        box.Click += (_, e) =>
        {
            e.Handled = true;
            Ticked();
        };
        line.Children.Add(box);
        var name = new C.StackPanel { Cursor = I.Cursors.Hand, Background = W.Media.Brushes.Transparent, ToolTip = t.Set.Covers };
        name.Children.Add(EntryView.Typed(new C.TextBlock { Text = t.Set.Name, TextWrapping = W.TextWrapping.Wrap, FontWeight = W.FontWeights.SemiBold }, Body));
        // a topic's own fails, in the fails' colour, ticked or not
        if (t.FailsWords is { } fails)
            name.Children.Add(FailLine(fails, TopicFailsTag, new W.Thickness(0, 2, 0, 0), Caption));
        name.Children.Add(EntryView.Muted(t.Reason, top: 1));
        name.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            box.IsChecked = box.IsChecked != true;
            Ticked();
        };
        C.Grid.SetColumn(name, 1);
        line.Children.Add(name);
        var rules = EntryView.Muted(t.RulesWords);
        rules.TextWrapping = W.TextWrapping.NoWrap;
        rules.Margin = new W.Thickness(8, 1, 0, 0);
        rules.VerticalAlignment = W.VerticalAlignment.Top;
        C.Grid.SetColumn(rules, 2);
        line.Children.Add(rules);
        return line;
    }

    /// <summary>The tag of the line about fails in topics left unticked (the renders find it by it).</summary>
    internal const string OffFailsTag = "card.off_fails";

    /// <summary>The tag of a topic's own fail count (the renders find it by it).</summary>
    internal const string TopicFailsTag = "card.topic_fails";

    /// <summary>Words about what fails, in the fails' colour with their glyph (never grey: a fail must stand out).</summary>
    private static C.DockPanel FailLine(string words, string tag, W.Thickness margin, string type)
    {
        var line = new C.DockPanel { Margin = margin, Tag = tag };
        var glyph = PanelLook.Glyph(PanelStatus.Fails, 12);
        glyph.Margin = new W.Thickness(0, 2, 6, 0);
        glyph.VerticalAlignment = W.VerticalAlignment.Top;
        C.DockPanel.SetDock(glyph, C.Dock.Left);
        line.Children.Add(glyph);
        line.Children.Add(EntryView.Ink(EntryView.Typed(new C.TextBlock { Text = words, TextWrapping = W.TextWrapping.Wrap, FontWeight = W.FontWeights.SemiBold }, type),
                                        StatusLook.Ink(PanelStatus.Fails)));
        return line;
    }

    /// <summary>The topics that don't apply, folded: each with why, so nothing leaves the list unsaid.</summary>
    private static C.Expander NotApplying(TopicsCard card)
    {
        var list = new C.StackPanel { Margin = new W.Thickness(0, 6, 0, 0) };
        foreach (var t in card.NotApplying)
        {
            var line = new C.StackPanel { Margin = new W.Thickness(0, 6, 0, 0) };
            line.Children.Add(EntryView.Typed(new C.TextBlock { Text = t.Set.Name, TextWrapping = W.TextWrapping.Wrap }, Body));
            line.Children.Add(EntryView.Muted(t.Reason, top: 1));
            list.Children.Add(line);
        }
        var fold = new C.Expander
        {
            Header = EntryView.Typed(new C.TextBlock { Text = card.NotApplyingWords, FontWeight = W.FontWeights.SemiBold, TextWrapping = W.TextWrapping.Wrap }, Body),
            Content = list, IsExpanded = false, Tag = "not_applying",
        };
        W.Automation.AutomationProperties.SetName(fold, card.NotApplyingWords ?? "");
        return fold;
    }

    /// <summary>Show results (nothing ticked: greyed, saying why), Show every topic, and the safety line.</summary>
    private static C.StackPanel Foot(TopicsCard card, TopicsCardHandlers on)
    {
        var foot = new C.StackPanel { Margin = new W.Thickness(0, 12, 0, 0) };
        var buttons = new C.WrapPanel();
        var show = CauseCardsView.Primary(CheckFirst.ShowWords, () => on.Confirm(card.Choice));
        show.Tag = "show";
        show.IsEnabled = card.OnCount > 0;
        show.Margin = new W.Thickness(0, 0, 12, 4);
        buttons.Children.Add(show);
        var all = CauseCardsView.Link(CheckFirst.AllWords, () => on.Confirm(card.Choice.Pick(CheckSetCatalog.All)));
        all.Tag = "all";
        all.VerticalAlignment = W.VerticalAlignment.Center;
        all.Margin = new W.Thickness(0, 0, 0, 4);
        buttons.Children.Add(all);
        foot.Children.Add(buttons);
        if (card.OnCount == 0)
            foot.Children.Add(EntryView.Muted(CheckFirst.NoneTicked, top: 2));
        foot.Children.Add(EntryView.Muted(CheckFirst.Foot, top: 4));
        return foot;
    }

    private static C.Border Frame(W.UIElement child, double top = 0)
    {
        var frame = new C.Border
        {
            Child = child, BorderThickness = new W.Thickness(1), CornerRadius = new W.CornerRadius(6), Padding = new W.Thickness(12, 10, 12, 12),
            Margin = new W.Thickness(0, top, 0, 0),
        };
        frame.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgSurface);
        frame.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.Line);
        return frame;
    }

    /// <summary>The tag of the card's control the keyboard is on, or null (kept across a redraw for a tick or a phase).</summary>
    internal static string? FocusedKey(W.DependencyObject root) =>
        I.Keyboard.FocusedElement is W.FrameworkElement { Tag: string tag } f && IsWithin(f, root) ? tag : null;

    /// <summary>The keyboard back on the control with <paramref name="key"/>, if there is one.</summary>
    internal static void Focus(W.DependencyObject card, string? key)
    {
        if (key is null)
            return;
        foreach (var e in Descendants(card))
            if (e is W.FrameworkElement { Tag: string tag, Focusable: true } f && tag == key)
            {
                f.Focus();
                return;
            }
    }

    private static bool IsWithin(W.DependencyObject d, W.DependencyObject root)
    {
        for (var p = d; p is not null; p = W.Media.VisualTreeHelper.GetParent(p) ?? W.LogicalTreeHelper.GetParent(p))
            if (ReferenceEquals(p, root))
                return true;
        return false;
    }

    private static IEnumerable<W.DependencyObject> Descendants(W.DependencyObject root)
    {
        foreach (var child in W.LogicalTreeHelper.GetChildren(root).OfType<W.DependencyObject>())
        {
            yield return child;
            foreach (var d in Descendants(child))
                yield return d;
        }
    }
}
