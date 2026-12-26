using Gordium.Revit.Reading;
using static Gordium.Revit.Addin.SetupControls;
using static Gordium.Revit.Addin.SetupView;
using W = System.Windows;
using C = System.Windows.Controls;
using M = System.Windows.Media;

namespace Gordium.Revit.Addin;

/// <summary>
/// The frame every Setup screen shares (Linear GOD-21, Ben approved 2026-12-19; docs/decisions/2026-12-19_setup_flow.md):
/// a four-part progress bar and "Step N of 4 · Name" (no question heading: Ben, 2026-12-20); and the summary screen a
/// project already set up opens on, one row per screen with its answers, the whole row opening its screen (GOD-57), the code books' row
/// highlighted while they must be confirmed again. Back / Continue are in the form's footer (SetupView.MakeFooter).
/// What each says comes from <see cref="SetupPages"/> and <see cref="SetupSummary"/>; plain WPF in the panel's tokens.
/// </summary>
internal static class SetupFrame
{
    /// <summary>The frame's head (its bar, step line and question), kept usable while a check runs.</summary>
    internal const string HeadTag = "setup.frame.head";

    /// <summary>One of the progress bar's four parts: a button to that screen.</summary>
    internal const string SegmentTag = "setup.frame.segment";

    /// <summary>"Project details · Step 1 of 4".</summary>
    internal const string StepTag = "setup.frame.step";

    /// <summary>A summary row (the whole row opens its step: GOD-57), and the code books row while it must be confirmed again.</summary>
    internal const string SummaryRowTag = "setup.summary.row";
    internal const string ConfirmRowTag = "setup.summary.confirm";

    /// <summary>A summary row's dot: filled when its step is done, hollow when partly (the design pass, screen 6).</summary>
    internal const string DoneDotTag = "setup.summary.dot_done", PartlyDotTag = "setup.summary.dot_partly";

    /// <summary>The Summary's rules-are-drafts line.</summary>
    internal const string DraftsTag = "setup.summary.drafts";

    /// <summary>The summary's line under its title.</summary>
    internal static readonly string SummaryLead = $"Your answers. Edit any one, then {CheckWords.RunAgain}.";

    /// <summary>The head of a step: its progress bar (the parts up to this screen in the marked colour, each a button to
    /// its screen, so every screen can be looked at, a check running or not), "Project details · Step N of 4", and its question.</summary>
    internal static C.StackPanel Head(SetupPage page, ISetupStep step, Action<SetupPage> go)
    {
        ArgumentNullException.ThrowIfNull(step);
        ArgumentNullException.ThrowIfNull(go);
        var head = new C.StackPanel { Tag = HeadTag, Margin = new W.Thickness(0, 4, 0, 0) };
        head.Children.Add(Bar(page, go));
        // "Step 1 of 4 · The project", and no question heading under it (Ben, 2026-12-20: all four setup question
        // headings removed; the step label says what the screen is)
        var words = Muted(SetupPages.StepName(page), top: 8);
        words.Tag = StepTag;
        W.Automation.AutomationProperties.SetHeadingLevel(words, W.Automation.AutomationHeadingLevel.Level2);
        head.Children.Add(words);
        return head;
    }

    /// <summary>The four parts, one per step, each a flat button to its screen: the screen shown and those before it in
    /// the marked colour (never the pass green: status colours are for results), the rest in the line colour.</summary>
    private static C.Grid Bar(SetupPage page, Action<SetupPage> go)
    {
        var grid = new C.Grid();
        foreach (var (step, i) in SetupPages.Steps.Select((s, i) => (s, i)))
        {
            grid.ColumnDefinitions.Add(new C.ColumnDefinition { Width = new W.GridLength(1, W.GridUnitType.Star) });
            var line = new C.Border { Height = 4, CornerRadius = new W.CornerRadius(2), VerticalAlignment = W.VerticalAlignment.Center };
            line.SetResourceReference(C.Border.BackgroundProperty, (int)step <= (int)page ? PanelTokens.Marked : PanelTokens.Line);
            var name = SetupPages.StepName(step);
            var part = new C.Button
            {
                Content = line, Height = 14, Padding = new W.Thickness(0), BorderThickness = new W.Thickness(0), Background = null,
                HorizontalContentAlignment = W.HorizontalAlignment.Stretch, Margin = new W.Thickness(i == 0 ? 0 : 4, 0, 0, 0),
                Cursor = W.Input.Cursors.Hand, Tag = SegmentTag, ToolTip = step == page ? name : "Go to " + name,
            };
            W.Automation.AutomationProperties.SetName(part, name + (step == page ? ", shown" : ""));
            part.Click += (_, _) =>
            {
                if (step != page)
                    go(step);
            };
            // the pane's button style draws its own box and centres its content, which left the line 0 px wide (CI's
            // render of part 1, 40f7b01): a bare template, the line filling the part
            part.Template = BareTemplate;
            C.Grid.SetColumn(part, i);
            grid.Children.Add(part);
        }
        return grid;
    }

    /// <summary>A button drawn as its content alone (a bar part: the line is the whole button).</summary>
    private static readonly C.ControlTemplate BareTemplate = MakeBare();

    private static C.ControlTemplate MakeBare()
    {
        // a transparent box under the line: the whole part's height takes the click, not the 4 px line alone
        var box = new W.FrameworkElementFactory(typeof(C.Border));
        box.SetValue(C.Border.BackgroundProperty, W.Media.Brushes.Transparent);
        box.AppendChild(new W.FrameworkElementFactory(typeof(C.ContentPresenter)));
        return new C.ControlTemplate(typeof(C.Button)) { VisualTree = box };
    }

    /// <summary>The summary screen: "Project details", its lead, and one row per step (its name, what it holds; the row opens it); a step that
    /// must be confirmed again (<see cref="ISetupStep.NeedsConfirm"/>) highlighted in the marked colour with why, the
    /// row opening the step to confirm it. <paramref name="edit"/> opens a step from the summary.</summary>
    internal static C.StackPanel Summary(IReadOnlyList<(SetupPage Page, ISetupStep Step)> steps, Action<SetupPage> edit)
    {
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(edit);
        var box = new C.StackPanel { Margin = new W.Thickness(0, 4, 0, 0) };
        var title = Words(SetupPages.Name(SetupPage.Summary), "type.title", semibold: true);
        W.Automation.AutomationProperties.SetHeadingLevel(title, W.Automation.AutomationHeadingLevel.Level2);
        box.Children.Add(title);
        box.Children.Add(Muted(SummaryLead, top: 2));
        foreach (var (page, step) in steps)
            box.Children.Add(Row(page, step, edit));
        // the rules are drafts, said where the architect starts a check (Decision 3, Ben 2026-12-20)
        var drafts = Muted(RulesDraft.Line, top: 12, wrap: true);
        drafts.Tag = DraftsTag;
        box.Children.Add(drafts);
        return box;
    }

    /// <summary>A source chip's tag (the renders find them).</summary>
    internal const string ChipTag = "setup.source";

    /// <summary>A small chip saying where a value came from ("From City of Ithaca zoning map, used live"), the whole of
    /// it on hover with <paramref name="more"/> (the sources and the day the maps were asked) when given. Muted, never a
    /// status colour: a source is no result.</summary>
    internal static C.Border Chip(string words, string? more = null)
    {
        ArgumentNullException.ThrowIfNull(words);
        var text = Words(words, Caption, top: 0);
        text.TextTrimming = W.TextTrimming.CharacterEllipsis;
        var chip = new C.Border
        {
            Child = Ink(text, PanelTokens.TextMuted), Padding = new W.Thickness(6, 0, 6, 1), CornerRadius = new W.CornerRadius(8),
            BorderThickness = new W.Thickness(1), Margin = new W.Thickness(6, 0, 0, 0), VerticalAlignment = W.VerticalAlignment.Center,
            HorizontalAlignment = W.HorizontalAlignment.Left, MaxWidth = 220, Tag = ChipTag,
            ToolTip = Tip(more is { Length: > 0 } && more != words ? words + "\n" + more : words),
        };
        chip.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgHover);
        chip.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.Line);
        W.Automation.AutomationProperties.SetName(chip, words);
        return chip;
    }

    /// <summary>A summary row's whole-row button (GOD-57): a click anywhere on it, Enter or Space opens its step.</summary>
    internal const string OpenRowTag = "setup.summary.open";

    /// <summary>One step's row (GOD-57, Ben's review of Dec 21): the whole row opens its step, by a click anywhere on it
    /// or Enter or Space, with no separate Edit link; a row that needs confirming only opens its step, never confirms
    /// it there. A chevron at its right says it opens.</summary>
    private static C.Button Row(SetupPage page, ISetupStep step, Action<SetupPage> edit)
    {
        var confirm = step.NeedsConfirm;
        var line = new C.DockPanel();
        var chevron = new W.Shapes.Path
        {
            Data = M.Geometry.Parse("M 0 0 L 4 4 L 0 8"), StrokeThickness = 1.5, VerticalAlignment = W.VerticalAlignment.Center,
            Margin = new W.Thickness(10, 0, 2, 0),
        };
        chevron.SetResourceReference(W.Shapes.Shape.StrokeProperty, PanelTokens.TextMuted);
        C.DockPanel.SetDock(chevron, C.Dock.Right);
        line.Children.Add(chevron);
        // a dot per row, neutral (the design pass, screen 6): filled in the accent when the step is done, a hollow ring when
        // partly; never green or a ✓, a step done is no pass
        var dot = new W.Shapes.Ellipse { Width = 8, Height = 8, Margin = new W.Thickness(0, 4, 8, 0), VerticalAlignment = W.VerticalAlignment.Top,
                                         StrokeThickness = 1.5, Tag = step.Done ? DoneDotTag : PartlyDotTag };
        if (step.Done)
            dot.SetResourceReference(W.Shapes.Shape.FillProperty, PanelTokens.Accent);
        dot.SetResourceReference(W.Shapes.Shape.StrokeProperty, step.Done ? PanelTokens.Accent : PanelTokens.TextMuted);
        W.Automation.AutomationProperties.SetName(dot, step.Done ? "done" : "partly done");
        C.DockPanel.SetDock(dot, C.Dock.Left);
        line.Children.Add(dot);
        var words = new C.StackPanel();
        words.Children.Add(Overline(step.Name.ToUpperInvariant(), top: 0));
        words.Children.Add(Words(step.SummaryLine, Body, wrap: true));
        if (confirm)
            words.Children.Add(Words(SetupSummary.ConfirmWords, Caption, wrap: true, top: 2));
        line.Children.Add(words);
        var row = new C.Border
        {
            Child = line, Padding = new W.Thickness(8, 6, 8, 6), Margin = new W.Thickness(0, 8, 0, 0), CornerRadius = new W.CornerRadius(6),
            BorderThickness = new W.Thickness(confirm ? 1 : 0, confirm ? 1 : 0, confirm ? 1 : 0, 1), Tag = confirm ? ConfirmRowTag : SummaryRowTag,
        };
        if (confirm)
        {
            // the marked colour, as the bar's: a to-do of the form's, never a status colour (those are for results)
            row.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.MarkedFill);
            row.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.Marked);
        }
        else
        {
            row.CornerRadius = new W.CornerRadius(0);
            row.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.Line);
        }
        var said = step.Name + (step.Done ? ", done: " : ", partly done: ") + step.SummaryLine + (confirm ? ". " + SetupSummary.ConfirmWords : "");
        W.Automation.AutomationProperties.SetName(row, said);
        // the whole row a button: no look of its own (the row's), the keyboard's ring round it, the row lit on hover
        var template = new C.ControlTemplate(typeof(C.Button)) { VisualTree = new W.FrameworkElementFactory(typeof(C.ContentPresenter)) };
        var open = new C.Button
        {
            Content = row, Template = template, Tag = OpenRowTag, Cursor = W.Input.Cursors.Hand,
            HorizontalContentAlignment = W.HorizontalAlignment.Stretch, Margin = new W.Thickness(0),
        };
        open.SetResourceReference(W.FrameworkElement.FocusVisualStyleProperty, "focus.ring");
        W.Automation.AutomationProperties.SetName(open, "Open " + said);
        if (!confirm)
        {
            // hit-testable everywhere (its padding, the chevron's side), not only over its words (review round 1 of PR 4)
            row.Background = M.Brushes.Transparent;
            open.MouseEnter += (_, _) => row.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgHover);
            open.MouseLeave += (_, _) => row.Background = M.Brushes.Transparent;
        }
        open.Click += (_, _) => edit(page);
        return open;
    }
}
