using Gordium.Revit.Reading;
using Gordium.Worker;
using static Gordium.Revit.Addin.SetupControls;
using static Gordium.Revit.Addin.SetupView;
using W = System.Windows;
using C = System.Windows.Controls;
using M = System.Windows.Media;
using S = System.Windows.Shapes;

namespace Gordium.Revit.Addin;

/// <summary>Step 1, The project (GOD-21): the address, what a Look up found, and the facts that decide which laws apply,
/// each a numbered step whose circle turns ✓ once set (docs/decisions/2026-11-22_setup_form.md). Drawn through
/// <see cref="SetupControls"/>; Gordium.Revit.Reading decides everything.</summary>
internal sealed class ProjectStep : ISetupStep
{
    private readonly SetupControls _c;
    private readonly SetupScreen _screen;
    private readonly SetupDraft _draft;
    private readonly SetupHandlers _do;
    private readonly C.StackPanel _body = new();
    private bool _drawn;

    internal ProjectStep(SetupControls controls)
    {
        _c = controls;
        _screen = controls.Screen;
        _draft = controls.Draft;
        _do = controls.Do;
    }

    public string Name => SetupPages.Name(SetupPage.Project);

    public string Question => SetupPages.Question(SetupPage.Project);

    public string SummaryLine => SetupSummary.ProjectLine(_screen, _draft);

    public bool NeedsConfirm => false;

    W.UIElement ISetupStep.Body()
    {
        if (!_drawn)
        {
            _drawn = true;
            Head();
            Steps();
        }
        return _body;
    }

    private C.UIElementCollection Children => _body.Children;

    /// <summary>A box typed in: the footer and the steps follow it (SetupView.SaveWords).</summary>
    private void SaveWords() => _c.Typed();

    /// <summary>The steps as typed (<paramref name="live"/>: SetupSteps.Of with the draft now): their circles, "Set", the
    /// count, its bar and the headline follow every keystroke, as Start does (eval of the UX stack: "4 of 5 set" and an
    /// open circle stood beside a typed fact and an enabled Start).</summary>
    internal void Refresh(IReadOnlyList<SetupTask> live)
    {
        foreach (var part in _stepParts)
        {
            if (live.FirstOrDefault(s => s.Key == part.Key) is not { } now || now.Done == part.Done)
                continue;
            part.Done = now.Done;
            part.Slot.Child = Circle(part.Number, now.Done);
            part.Set.Visibility = now.Done ? W.Visibility.Visible : W.Visibility.Collapsed;
            W.Automation.AutomationProperties.SetName(part.Row, $"Step {part.Number}: {part.Title}{(now.Done ? ", set" : "")}");
        }
        foreach (var (mark, chip) in _chips)
            chip.Visibility = _draft.SourceOf(mark) is null ? W.Visibility.Collapsed : W.Visibility.Visible;
        if (_count is not null && live.Count > 0)
            _count.Text = SetupSteps.Progress(live);
        if (_bar is not null && live.Count > 0)
            _bar.Child = ProgressBar(live.Count(s => s.Done), live.Count);
        if (_headline is not null)
            _headline.Text = _screen.Edition.Blocked ? _screen.Headline : SetupSteps.Headline(live, _screen.FactCount);
    }

    // ---- the head: what is left, as a task (never a warning) -------------------------------------------------------

    private void Head()
    {
        var card = new C.StackPanel();
        Address(card);
        var headline = Words(_screen.Headline, "type.title", wrap: true, top: 6);
        _headline = headline;
        headline.ToolTip = PaneWords.SetupWhy;            // the why on hover: every numbered step stays above the fold
        card.Children.Add(headline);
        var steps = _screen.Steps;
        if (steps.Count > 0)
        {
            // "0 of 7 set" and its bar on one line, so every numbered step fits above the fold of a docked pane; the
            // words wrap, never clip, in a narrow pane ("Address, 5 facts and 3 to correct: 0 of 9 set": review round 5
            // of the honest counts), leaving the bar at least BarRoom beside them
            var progress = new C.DockPanel { Margin = new W.Thickness(0, 6, 0, 0) };
            var count = Words(SetupSteps.Progress(steps), Caption, semibold: true, wrap: true);
            count.Tag = CountTag;
            _count = count;
            count.Margin = new W.Thickness(0, 0, 8, 0);
            count.VerticalAlignment = W.VerticalAlignment.Center;
            C.DockPanel.SetDock(count, C.Dock.Left);
            progress.SizeChanged += (_, e) => count.MaxWidth = Math.Max(0, e.NewSize.Width - BarRoom);
            progress.Children.Add(count);
            _bar = new C.Border { VerticalAlignment = W.VerticalAlignment.Center, Child = ProgressBar(steps.Count(s => s.Done), steps.Count) };
            progress.Children.Add(_bar);
            card.Children.Add(progress);
        }
        // the suggestions together: one Accept (Ben's tweak: only ever a suggestion until the architect accepts it)
        if (_screen.Suggestions.Count > 1)
        {
            var all = Button($"Accept {_screen.Suggestions.Count} suggestions", primary: true,
                             "Chooses each suggestion here; nothing is written until you click Save");
            all.HorizontalAlignment = W.HorizontalAlignment.Left;
            all.Margin = new W.Thickness(0, 8, 0, 0);
            all.Tag = AcceptAllTag;
            all.Click += (_, _) => _do.AcceptFacts(_screen.Suggestions);
            card.Children.Add(all);
        }
        foreach (var p in _screen.FixFirst)
            card.Children.Add(Banner(PanelStatus.Review, PanelTokens.StatusReviewFill, PanelTokens.StatusReview, Words(p, Caption, wrap: true), bottom: 0, top: 8));
        Children.Add(Card(card, top: 4));
    }

    /// <summary>"4 of 6 set" as a bar of segments, one per step, the set ones in the marked colour (never the pass green).</summary>
    private static C.Grid ProgressBar(int done, int total)
    {
        var grid = new C.Grid { Height = 5 };
        for (var i = 0; i < total; i++)
        {
            grid.ColumnDefinitions.Add(new C.ColumnDefinition { Width = new W.GridLength(1, W.GridUnitType.Star) });
            var seg = new C.Border { CornerRadius = new W.CornerRadius(2), Margin = new W.Thickness(i == 0 ? 0 : 2, 0, 0, 0) };
            seg.SetResourceReference(C.Border.BackgroundProperty, i < done ? PanelTokens.Marked : PanelTokens.Line);
            C.Grid.SetColumn(seg, i);
            grid.Children.Add(seg);
        }
        W.Automation.AutomationProperties.SetName(grid, $"{done} of {total} set");
        return grid;
    }

    // ---- the address: the form's first input (GOD-6) ---------------------------------------------------------

    /// <summary>The address box and Look up, on one line, and what the lookup found under it: each fact a suggestion,
    /// chosen only by the architect's click (Use ...), written with the other facts on Save.</summary>
    private void Address(C.StackPanel card)
    {
        var f = _screen.Fields.FirstOrDefault(x => x.Mark == Marks.Address);
        if (f is null)
            return;
        var chosen = _draft.Chosen(f.Mark);
        var shown = chosen ?? f.Current ?? _screen.ProjectAddress;
        var row = new C.DockPanel();
        // the label on the box's own line: every numbered step stays above the fold of a docked pane
        var label = Words("Address", Body, semibold: true);
        label.Margin = new W.Thickness(0, 0, 8, 0);
        label.VerticalAlignment = W.VerticalAlignment.Center;
        C.DockPanel.SetDock(label, C.Dock.Left);
        row.Children.Add(label);
        var look = Button(_screen.Lookup is { Running: true } ? "Looking up…" : "Look up", primary: false,
                          "Asks the City's and State's maps what they say about this address (nothing is written until you choose it and Save)");
        look.Margin = new W.Thickness(6, 0, 0, 0);
        look.IsEnabled = _screen.Lookup is not { Running: true };
        C.DockPanel.SetDock(look, C.Dock.Right);
        row.Children.Add(look);
        var box = new C.TextBox { Text = shown ?? "", VerticalContentAlignment = W.VerticalAlignment.Center, Tag = AddressTag };
        W.Automation.AutomationProperties.SetName(box, "Address");
        box.ToolTip = Tip(f.Law);
        box.TextChanged += (_, _) =>
        {
            _do.Type(f.Mark, box.Text);
            SaveWords();
        };
        box.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter && AddressLookupRun.Sendable(box.Text) is { } a)
                _do.LookUp(a);
        };
        look.Click += (_, _) =>
        {
            if (AddressLookupRun.Sendable(box.Text) is { } a)
                _do.LookUp(a);
        };
        var hint = Muted("Address of the lot");
        hint.IsHitTestVisible = false;
        hint.Margin = new W.Thickness(6, 4, 0, 0);
        hint.Visibility = (shown ?? "").Length == 0 ? W.Visibility.Visible : W.Visibility.Collapsed;
        box.TextChanged += (_, _) => hint.Visibility = box.Text.Length == 0 ? W.Visibility.Visible : W.Visibility.Collapsed;
        var field = new C.Grid();
        field.Children.Add(box);
        field.Children.Add(hint);
        row.Children.Add(field);
        card.Children.Add(row);
        if (chosen is null && f.Current is null && _screen.ProjectAddress is not null)
            card.Children.Add(Muted("From Revit's Project Address. Look up keeps it for Gordium.", top: 2));
        if (_screen.Lookup is not { } lookup)
            return;
        if (lookup.Running)
        {
            card.Children.Add(Muted(lookup.Step ?? $"Looking up {lookup.Address}… (up to {AddressLookupRun.Limit.TotalSeconds:0} s)", top: 4));
            return;
        }
        var found = lookup.Finding!;
        var lines = new C.StackPanel { Margin = new W.Thickness(0, 4, 0, 0), Tag = FoundTag };
        // found for another address than the box holds now: said so, nothing offered (Look up the new one)
        if (!SetupFacts.LookupFor(lookup, shown))
        {
            lines.Children.Add(Ink(Words($"Found for {lookup.Address}, not the address above: Look up again.", Caption, wrap: true), PanelTokens.StatusReview));
            card.Children.Add(lines);
            return;
        }
        // the one line it found (the place, the district, the corner lot: GOD-21), with its source's chip
        if (SetupSources.FoundLine(found, _screen.Place?.Name, zoning: !_screen.ZoningLeftOut) is { } summary)
        {
            var head = new C.WrapPanel { Margin = new W.Thickness(0, 0, 0, 2) };
            var said = Words(summary, Body, semibold: true, wrap: true);
            said.VerticalAlignment = W.VerticalAlignment.Center;
            head.Children.Add(said);
            head.Children.Add(SetupFrame.Chip(SetupSources.FoundChip(found, _screen.Place?.Name, !_screen.ZoningLeftOut), found.SourcesLine));
            lines.Children.Add(head);
        }
        foreach (var line in found.Lines)                  // a doubt or a question in the review colour: one to check
            lines.Children.Add(line.Doubt ? Ink(Words(line.Words, Caption, wrap: true), PanelTokens.StatusReview) : Words(line.Words, Caption, wrap: true));
        var offers = found.Offers(_screen.ZoningLeftOut ? null : _screen.Zones);   // zoning unticked: no district offered (review round 2 of the ticks)
        if (AddressFinding.UseWords(offers) is { } use && offers.Any(o => (_draft.Chosen(o.Mark) ?? _screen.Fields.FirstOrDefault(x => x.Mark == o.Mark)?.Current) != o.Value))
        {
            var take = Button(use, primary: false, "Chooses them here, as yours; they are written only when you click Save");
            take.HorizontalAlignment = W.HorizontalAlignment.Left;
            take.Margin = new W.Thickness(0, 4, 0, 0);
            take.Click += (_, _) => _do.ChooseAll(offers.Select(o => (o.Mark, o.Value)).ToList());
            lines.Children.Add(take);
        }
        if (found.SourcesLine is { } from)
            lines.Children.Add(Muted(from + " Each is a suggestion: you choose it.", top: 3));
        card.Children.Add(lines);
    }

    // ---- the numbered steps --------------------------------------------------------------------------------------

    private void Steps()
    {
        var n = 0;
        foreach (var section in _screen.Steps.GroupBy(s => s.Section))
        {
            Children.Add(Overline(section.Key, top: 8));
            if (section.Key == SetupSteps.Building && SetupSteps.BuildingNote(_screen) is { } note)
                Children.Add(Muted(note, top: 0, bottom: 2));
            foreach (var step in section)
                Children.Add(Step(++n, step));
        }
        var already = SetupSteps.AlreadySet(_screen);
        if (already.Count > 0)
            Children.Add(Muted("Already set: " + PaneWords.And(already.Select(l => SetupSteps.Title(l).ToLowerInvariant()).ToList()) + ".", top: 8));
        var nothing = _screen.Lines.Where(SetupSteps.NothingDrawn).ToList();
        if (nothing.Count > 0)
            Children.Add(Muted("Nothing to mark yet for " + PaneWords.And(nothing.Select(l => l.Title.ToLowerInvariant()).ToList()) +
                               $": none is drawn. Egress waits until the {_screen.Noun}'s rooms, windows and doors are drawn.", top: 8));
    }

    private W.UIElement Step(int number, SetupTask step)
    {
        var body = new C.StackPanel();
        var title = new C.DockPanel();
        // "Set" and the circle follow what is typed (SaveWords): made always, shown as the step stands
        var set = Muted("Set");
        set.Visibility = step.Done ? W.Visibility.Visible : W.Visibility.Collapsed;
        C.DockPanel.SetDock(set, C.Dock.Right);
        title.Children.Add(set);
        // each fact's help sentence and the law's words on its title's hover, and said to a screen reader with its step
        // (GOD-7, Ben 2026-12-07: the circled info icon beside the title did nothing when clicked, so it is gone); the
        // title takes the keyboard (its help shown on focus, as the icon's was) and shows it while the form is read only
        // during a check (review round 1 of the GOD-7 Setup)
        var helps = new[] { step.Field, step.Second }.OfType<SetupField>().ToList();
        var help = helps.Count > 0 ? string.Join("\n\n", helps.Select(f => _c.HelpOf(f))) : null;
        var name = Words(step.Title, Body, semibold: true);
        if (help is not null)
        {
            name.ToolTip = Tip(help);
            name.Tag = HelpTag;
            name.Focusable = true;
            C.ToolTipService.SetShowOnDisabled(name, true);
            W.Automation.AutomationProperties.SetName(name, step.Title);
            W.Automation.AutomationProperties.SetHelpText(name, help);
        }
        // where a value chosen here came from (the City's map, the model's levels, the use), until Save (GOD-21)
        if (helps.FirstOrDefault(f => _draft.SourceOf(f.Mark) is not null) is { } sourced)
        {
            var chip = SetupFrame.Chip(_draft.SourceOf(sourced.Mark)!);
            C.DockPanel.SetDock(chip, C.Dock.Right);
            chip.Margin = new W.Thickness(6, 0, 6, 0);
            title.Children.Add(chip);
            _chips.Add((sourced.Mark, chip));
        }
        title.Children.Add(name);
        body.Children.Add(title);
        if (step.Field is { Mark: var am } && am == Marks.Address)
            body.Children.Add(Muted(SetupSteps.AddressAsk, top: 2));     // the box is the form's first input, above
        else if (step.Field is { } f)
            _c.FieldBody(body, f);
        if (step.Second is { } second)
            _c.FieldBody(body, second);
        if (step.Field is null && step.Line is { } l)
            _c.LineBody(body, l);
        var row = new C.DockPanel { Margin = new W.Thickness(0, 4, 0, 0), Tag = StepTag };
        var slot = new C.Border { Child = Circle(number, step.Done), VerticalAlignment = W.VerticalAlignment.Top };
        C.DockPanel.SetDock(slot, C.Dock.Left);
        row.Children.Add(slot);
        row.Children.Add(body);
        W.Automation.AutomationProperties.SetName(row, $"Step {number}: {step.Title}{(step.Done ? ", set" : "")}");
        if (help is not null)
            W.Automation.AutomationProperties.SetHelpText(row, help);
        _stepParts.Add(new StepParts(step.Key, step.Title, number, row, slot, set, step.Done));
        return row;
    }

    /// <summary>A step's circle: its number, or ✓ once set (in the marked colour, never the pass green).</summary>
    private static W.FrameworkElement Circle(int number, bool done)
    {
        var b = new C.Border { Width = 20, Height = 20, CornerRadius = new W.CornerRadius(10), Margin = new W.Thickness(0, 0, 10, 0), VerticalAlignment = W.VerticalAlignment.Top };
        if (done)
        {
            b.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.MarkedFill);
            var tick = new S.Path { Data = M.Geometry.Parse("M 5.5,10 L 8.5,13 L 14.5,7"), StrokeThickness = 1.6, StrokeStartLineCap = M.PenLineCap.Round, StrokeEndLineCap = M.PenLineCap.Round };
            tick.SetResourceReference(S.Shape.StrokeProperty, PanelTokens.Marked);
            b.Child = tick;
        }
        else
        {
            b.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgHover);
            var t = Words(number.ToString(System.Globalization.CultureInfo.InvariantCulture), Caption, semibold: true);
            t.HorizontalAlignment = W.HorizontalAlignment.Center;
            t.VerticalAlignment = W.VerticalAlignment.Center;
            b.Child = Ink(t, PanelTokens.TextMuted);
        }
        return b;
    }

    private C.TextBlock? _headline;
    private C.TextBlock? _count;
    private C.Border? _bar;
    private readonly List<StepParts> _stepParts = [];

    /// <summary>The source chips drawn, by their fact: a value typed over goes without its chip at once (Refresh), the
    /// form not drawn again while typing (review round 1 of part 1).</summary>
    private readonly List<(MarkDefinition Mark, W.UIElement Chip)> _chips = [];

    /// <summary>A step as drawn, what SaveWords redraws of it as the architect types: its circle and "Set".</summary>
    private sealed class StepParts(string key, string title, int number, C.DockPanel row, C.Border slot, W.UIElement set, bool done)
    {
        public string Key { get; } = key;
        public string Title { get; } = title;
        public int Number { get; } = number;
        public C.DockPanel Row { get; } = row;
        public C.Border Slot { get; } = slot;
        public W.UIElement Set { get; } = set;
        public bool Done { get; set; } = done;
    }
}
