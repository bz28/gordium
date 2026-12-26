using Gordium.Revit.Reading;
using Gordium.Worker;
using static Gordium.Revit.Addin.SetupControls;
using static Gordium.Revit.Addin.SetupView;
using W = System.Windows;
using C = System.Windows.Controls;

namespace Gordium.Revit.Addin;

/// <summary>Step 1, The project (GOD-21): the address, what a Look up found, and the facts that decide which laws apply,
/// each a plain row saying Set once answered, under one THE BUILDING heading (docs/decisions/2026-11-22_setup_form.md). Drawn through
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

    public bool Done => SetupSummary.ProjectDone(_screen, _draft);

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

    /// <summary>The rows as typed (<paramref name="live"/>: SetupSteps.Of with the draft now): each row's "Set", its
    /// source chip and the address's "needed" line follow every keystroke, as Start does (eval of the UX stack: an unset
    /// row stood beside a typed fact and an enabled Start).</summary>
    internal void Refresh(IReadOnlyList<SetupTask> live)
    {
        foreach (var part in _stepParts)
        {
            if (live.FirstOrDefault(s => s.Key == part.Key) is not { } now || SetupSteps.Tag(now) == part.Word)
                continue;
            part.Word = SetupSteps.Tag(now);
            NeededLook((C.TextBlock)part.Set, now);
            W.Automation.AutomationProperties.SetName(part.Row, RowName(part.Title, now));
        }
        // the address's "needed" line goes once one is typed (review of screen 1: it stayed under a typed address)
        if (_addressAsk is not null)
            _addressAsk.Visibility = live.Any(s => s.Section == SetupSteps.Where && !s.Done) ? W.Visibility.Visible : W.Visibility.Collapsed;
        foreach (var (mark, chip) in _chips)
            chip.Visibility = SetupSources.Shown(_screen, _draft, mark) is null ? W.Visibility.Collapsed : W.Visibility.Visible;
    }

    // ---- the head: the address and what was found (GOD-21) ----------------------------------------------------------

    private void Head()
    {
        var card = new C.StackPanel();
        if (ZoningSwitch.On)
            Address(card);
        else
            StateZipField(card);                          // zoning off (GOD-109): the state and ZIP code alone
        // GOD-21 (the design's screen 1): no headline nor count line here; the frame's step bar is the progress, and the
        // footer says what the check waits for (Start's words). The address, when the check waits for it, says why
        if (SetupSteps.AddressStep(_screen) is { } where && !SetupSteps.Done(where, _draft))
        {
            _addressAsk = Muted(ZoningSwitch.On ? SetupSteps.AddressAsk : StateZip.Needed, top: 4, wrap: true);
            card.Children.Add(_addressAsk);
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
            card.Children.Add(Locked(all, ScreenOne.Settled(_screen, _draft)));   // as the rows it fills
        }
        foreach (var p in _screen.FixFirst)
            card.Children.Add(Banner(PanelStatus.Review, PanelTokens.StatusReviewFill, PanelTokens.StatusReview, Words(p, Caption, wrap: true), bottom: 0, top: 8));
        Children.Add(Card(card, top: 4));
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
        // the label on the box's own line: every fact row stays above the fold of a docked pane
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
        hint.Margin = new W.Thickness(6, 0, 0, 0);           // on the box's text line, centred whatever the box's height
        hint.VerticalAlignment = W.VerticalAlignment.Center;
        hint.Visibility = (shown ?? "").Length == 0 ? W.Visibility.Visible : W.Visibility.Collapsed;
        box.TextChanged += (_, _) => hint.Visibility = box.Text.Length == 0 ? W.Visibility.Visible : W.Visibility.Collapsed;
        hint.TextWrapping = W.TextWrapping.NoWrap;         // never broken letter by letter: cut with "…" if it must be
        hint.TextTrimming = W.TextTrimming.CharacterEllipsis;
        var field = new C.Grid { MinWidth = AddressMinWidth };
        field.Children.Add(box);
        field.Children.Add(hint);
        row.Children.Add(field);
        // a narrow pane: the label above the box and Look up under it, so the box keeps the full width (GOD-21)
        row.SizeChanged += (_, _) => Stack(row, label, look);
        row.Loaded += (_, _) => Stack(row, label, look);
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
        // Ben's walkthrough, 2026-12-19: one short line said found ("Found 109 E Seneca St · CBD-60"), its maps in a chip
        // ("From 2 maps", each named on its hover with what else was found); no Use button (what the lookup stands by is
        // filled in by itself: SetupFlow, ScreenOne.Fills); every line to check folded under one amber line
        if (ScreenOne.FoundShort(found, zoning: !_screen.ZoningLeftOut) is { } summary)
        {
            var head = new C.WrapPanel { Margin = new W.Thickness(0, 0, 0, 2) };
            var said = Words(summary, Body, semibold: true, wrap: true);
            said.VerticalAlignment = W.VerticalAlignment.Center;
            head.Children.Add(said);
            var more = string.Join(System.Environment.NewLine, found.Lines.Where(l => !l.Doubt).Select(l => l.Words)
                                              .Append(found.SourcesLine is { } from ? from + " Filled in only where the map is sure; written on Save." : "")
                                              .Where(w => w.Length > 0));
            head.Children.Add(SetupFrame.Chip(SetupSources.FoundChip(found, _screen.Place?.Name, !_screen.ZoningLeftOut), more));
            lines.Children.Add(head);
        }
        else
        {
            // not found (or the lookup failed): said in full, in the review colour; the rows open to type the answers
            foreach (var line in found.Lines)
                lines.Children.Add(Ink(Words(line.Words, Caption, wrap: true), PanelTokens.StatusReview));
        }
        // the district's doubt is said on its field (ZoneDoubtRow), never only in this fold
        var check = ScreenOne.ToCheck(found, ScreenOne.Doubt(_screen, _draft));
        if (check.Count > 0)
        {
            var inside = new C.StackPanel { Margin = new W.Thickness(12, 2, 0, 0) };
            foreach (var w in check)
                inside.Children.Add(Ink(Words("• " + w, Caption, wrap: true), PanelTokens.StatusReview));
            var fold = new C.Expander
            {
                Header = Ink(Words(ScreenOne.ToCheckLine(check.Count), Caption, semibold: true), PanelTokens.StatusReview),
                Content = inside, IsExpanded = _c.Open.Contains(ToCheckKey), Margin = new W.Thickness(0, 2, 0, 0), Tag = ToCheckTag,
            };
            fold.Expanded += SetupControls.OwnFold(fold, () => _c.Open.Add(ToCheckKey));
            fold.Collapsed += SetupControls.OwnFold(fold, () => _c.Open.Remove(ToCheckKey));
            lines.Children.Add(fold);
        }
        card.Children.Add(lines);
    }

    /// <summary>The tag of the state and ZIP code box, and of the line saying zoning isn't checked (zoning off).</summary>
    internal const string StateZipTag = "setup.state_zip", ZoningOffTag = "setup.zoning_off";

    /// <summary>Zoning off (GOD-109, <see cref="ZoningSwitch"/>): the project's state and ZIP code, the one thing that
    /// decides which codes apply, in place of the address and Look up; typed into the saved address's ending (a street
    /// saved before is kept: <see cref="StateZip.Into"/>), written on Save. Then one line: zoning isn't checked.</summary>
    private void StateZipField(C.StackPanel card)
    {
        var f = _screen.Fields.FirstOrDefault(x => x.Mark == Marks.Address);
        if (f is null)
            return;
        var saved = f.Current ?? _screen.ProjectAddress;
        var row = new C.DockPanel();
        var label = Words(StateZip.Label, Body, semibold: true);
        label.Margin = new W.Thickness(0, 0, 8, 0);
        label.VerticalAlignment = W.VerticalAlignment.Center;
        C.DockPanel.SetDock(label, C.Dock.Left);
        row.Children.Add(label);
        var shown = StateZip.Shown(_draft.Chosen(f.Mark), saved);
        var box = new C.TextBox { Text = shown, VerticalContentAlignment = W.VerticalAlignment.Center, Tag = StateZipTag, MaxWidth = 160,
                                  HorizontalAlignment = W.HorizontalAlignment.Left, MinWidth = 110 };
        W.Automation.AutomationProperties.SetName(box, StateZip.Label);
        box.ToolTip = Tip("The project's state and ZIP code decide which building codes apply (and keep a New York City project off the State's code).");
        box.TextChanged += (_, _) =>
        {
            _do.Type(f.Mark, StateZip.Into(saved, box.Text));
            SaveWords();
        };
        var hint = Muted(StateZip.Hint);
        hint.IsHitTestVisible = false;
        hint.Margin = new W.Thickness(6, 0, 0, 0);
        hint.VerticalAlignment = W.VerticalAlignment.Center;
        hint.Visibility = shown.Length == 0 ? W.Visibility.Visible : W.Visibility.Collapsed;
        box.TextChanged += (_, _) => hint.Visibility = box.Text.Length == 0 ? W.Visibility.Visible : W.Visibility.Collapsed;
        var field = new C.Grid { HorizontalAlignment = W.HorizontalAlignment.Left };
        field.Children.Add(box);
        field.Children.Add(hint);
        row.Children.Add(field);
        card.Children.Add(row);
        var off = Muted(ZoningSwitch.NotChecked + ". " + ZoningSwitch.Why, top: 6, wrap: true);
        off.Tag = ZoningOffTag;
        card.Children.Add(off);
    }

    /// <summary>The address box's narrowest: wide enough for its "Address of the lot" hint and a short street number and name; the docked default (340 px) keeps one line.</summary>
    internal const double AddressMinWidth = 120;

    /// <summary>The label, the box and Look up on one line when the box still gets <see cref="AddressMinWidth"/>;
    /// otherwise the label above the box and Look up under it. Measured on the row's own width, which its
    /// parent sets, so moving them never changes it back.</summary>
    private static void Stack(C.DockPanel row, W.FrameworkElement label, W.FrameworkElement look)
    {
        label.Measure(new W.Size(double.PositiveInfinity, double.PositiveInfinity));
        look.Measure(new W.Size(double.PositiveInfinity, double.PositiveInfinity));
        static double Bare(W.FrameworkElement e) => e.DesiredSize.Width - e.Margin.Left - e.Margin.Right;
        // the one-line margins (8 + 6) counted either way, so the choice never flips on its own margins
        var oneLine = row.ActualWidth >= Bare(label) + 8 + Bare(look) + 6 + AddressMinWidth;
        var labelDock = oneLine ? C.Dock.Left : C.Dock.Top;
        if (C.DockPanel.GetDock(label) == labelDock)
            return;
        C.DockPanel.SetDock(label, labelDock);
        C.DockPanel.SetDock(look, oneLine ? C.Dock.Right : C.Dock.Bottom);
        label.Margin = oneLine ? new W.Thickness(0, 0, 8, 0) : new W.Thickness(0, 0, 0, 2);
        look.Margin = oneLine ? new W.Thickness(6, 0, 0, 0) : new W.Thickness(0, 4, 0, 0);
        look.HorizontalAlignment = oneLine ? W.HorizontalAlignment.Stretch : W.HorizontalAlignment.Left;
        label.HorizontalAlignment = oneLine ? W.HorizontalAlignment.Stretch : W.HorizontalAlignment.Left;
    }

    // ---- the fact rows (GOD-21: no numbers) -----------------------------------------------------------------------------------

    private void Steps()
    {
        // GOD-21: the address is the box above (never a second row); the zoning district right under it (it belongs with
        // where the lot is); then one "THE BUILDING" heading over the other facts, each a clean row (no numbers); any fact
        // to correct under its own heading
        // Ben's walkthrough, 2026-12-19: the zoning and building rows greyed until the lookup has answered (or failed:
        // they open to type the answers), the zoning district's row always on screen
        var open = ScreenOne.Settled(_screen, _draft);
        var facts = _screen.Steps.Where(SetupSteps.IsFact).ToList();
        var zone = facts.FirstOrDefault(s => s.Field?.Mark == Marks.Zone);
        // zoning off (GOD-109): no district row, placeholder or ask (the zoning line is under the state and ZIP code)
        if (ZoningSwitch.On)
            Children.Add(Locked(zone is not null ? Step(zone) : ZonePlaceholder(), open));
        if (ZoningSwitch.On && ScreenOne.ZoneAsk(_screen, _draft) is { } ask && !_c.Open.Contains(AskKey + ask.Value))
            Children.Add(Locked(Ask(ask.Value, ask.Words, ask.Source), open));
        var building = facts.Where(s => s.Field?.Mark is { } m && m != Marks.Zone && m != Marks.Address).ToList();
        if (building.Count > 0)
        {
            Children.Add(Overline(SetupSteps.Building, top: 8));
            if (SetupSteps.BuildingNote(_screen) is { } note)
                Children.Add(Muted(note, top: 0, bottom: 2));
            foreach (var step in building)
                Children.Add(Locked(Step(step), open));
        }
        var correct = _screen.Steps.Where(SetupSteps.IsCorrection).ToList();
        if (correct.Count > 0)
        {
            Children.Add(Overline(SetupSteps.ToCorrect, top: 8));
            foreach (var step in correct)
                Children.Add(Step(step));
        }
        var already = SetupSteps.AlreadySet(_screen);
        if (already.Count > 0)
            Children.Add(Muted("Already set: " + PaneWords.And(already.Select(l => SetupSteps.Title(l).ToLowerInvariant()).ToList()) + ".", top: 8));
        var nothing = _screen.Lines.Where(SetupSteps.NothingDrawn).ToList();
        if (nothing.Count > 0)
            Children.Add(Muted("Nothing to mark yet for " + PaneWords.And(nothing.Select(l => l.Title.ToLowerInvariant()).ToList()) +
                               $": none is drawn. Egress waits until the {_screen.Noun}'s rooms, windows and doors are drawn.", top: 8));
    }

    private W.UIElement Step(SetupTask step)
    {
        var body = new C.StackPanel();
        var title = new C.DockPanel();
        // "Set" follows what is typed (SaveWords): made always, shown as the step stands; not set yet, "Needed" in the
        // amber of what waits on the architect (Decision 4, Ben 2026-12-20: amber for needed facts in setup)
        var set = Muted("");
        NeededLook(set, step);
        C.DockPanel.SetDock(set, C.Dock.Right);
        title.Children.Add(set);
        // each fact's help sentence and the law's words on its title's hover, and said to a screen reader with its step
        // (GOD-7, Ben 2026-12-07: the circled info icon beside the title did nothing when clicked, so it is gone); the
        // title takes the keyboard (its help shown on focus, as the icon's was) and shows it while the form is read only
        // during a check (review round 1 of the GOD-7 Setup)
        // (the work's help on its own label, below: review of the walkthrough)
        var helps = new[] { step.Field }.OfType<SetupField>().ToList();
        var help = helps.Count > 0 ? string.Join("\n\n", helps.Select(f => _c.HelpOf(f))) : null;
        // the sprinklers and the work: one step, drawn as two labelled rows (Ben's walkthrough, 2026-12-19)
        var name = Words(step.Second is null ? step.Title : SetupSteps.SprinklersLabel, Body, semibold: true);
        if (help is not null)
        {
            name.ToolTip = Tip(help);
            name.Tag = HelpTag;
            name.Focusable = true;
            C.ToolTipService.SetShowOnDisabled(name, true);
            W.Automation.AutomationProperties.SetName(name, name.Text);
            W.Automation.AutomationProperties.SetHelpText(name, help);
        }
        // the label and its source chip in one wrapping line: the chip goes under the label when both don't fit, never
        // over it (02d3: a long "…zoning map, not sure" chip, docked beside it, left the label "Zoni")
        var named = new C.WrapPanel { Tag = TitleTag };
        name.Margin = new W.Thickness(0, 0, 6, 0);
        named.Children.Add(name);
        // where a value chosen here came from (the City's map, the model's levels, the use), until Save (GOD-21)
        if (helps.FirstOrDefault(f => SetupSources.Shown(_screen, _draft, f.Mark) is not null) is { } sourced)
        {
            var source = SetupSources.Shown(_screen, _draft, sourced.Mark)!;
            var chip = SetupFrame.Chip(sourced.Mark == Marks.Zone ? ScreenOne.ChipWords(source, ScreenOne.Doubt(_screen, _draft)) : source);
            chip.Margin = new W.Thickness(0, 1, 6, 1);
            named.Children.Add(chip);
            _chips.Add((sourced.Mark, chip));
        }
        title.Children.Add(named);
        body.Children.Add(title);
        if (step.Field is { } f)
            _c.FieldBody(body, f);
        // a district the lookup isn't sure of: said on the field itself, with Confirm and Change under the picker (GOD-21
        // walkthrough, 2026-12-19: it sat in a closed fold while the field showed it "used live")
        var doubted = step.Field?.Mark == Marks.Zone ? ScreenOne.Doubt(_screen, _draft) : null;
        if (doubted is { } doubt)
            body.Children.Add(ZoneDoubtRow(doubt));
        if (step.Second is { } second)
        {
            var label = Words(SetupSteps.ProjectWorkLabel, Body, semibold: true, top: 8);
            label.ToolTip = Tip(_c.HelpOf(second));
            body.Children.Add(label);
            _c.FieldBody(body, second);
        }
        if (step.Field is null && step.Line is { } l)
            _c.LineBody(body, l);
        var row = new C.DockPanel { Margin = new W.Thickness(0, 6, 0, 0), Tag = StepTag };
        if (doubted is not null)
        {
            // the doubt frames the whole field in amber, its label, picker and buttons (the design pass, screen 2: "The
            // doubt sits on the district field itself, in amber"; Decision 4: amber is what waits on the architect)
            var frame = new C.Border { Child = body, BorderThickness = new W.Thickness(1), CornerRadius = new W.CornerRadius(6), Padding = new W.Thickness(8, 6, 8, 8), Tag = ZoneFrameTag };
            frame.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.StatusReview);
            frame.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.StatusReviewFill);
            row.Children.Add(frame);
        }
        else
            row.Children.Add(body);
        W.Automation.AutomationProperties.SetName(row, RowName(step.Title, step));
        if (help is not null)
            W.Automation.AutomationProperties.SetHelpText(row, help);
        _stepParts.Add(new StepParts(step.Key, step.Title, row, set, SetupSteps.Tag(step)));
        return row;
    }

    private readonly List<StepParts> _stepParts = [];

    /// <summary>The tag of a needed fact's "Needed" (the renders find it by it).</summary>
    internal const string NeededTag = "setup.needed";

    /// <summary>A step's name as a screen reader says it: its title, with ", set" once answered or ", to confirm" over a
    /// value waiting to be confirmed (GOD-64).</summary>
    private static string RowName(string title, SetupTask step) =>
        title + (step.Done ? ", set" : step.ToConfirm ? ", " + SetupSteps.ConfirmWord.ToLowerInvariant() : "");

    /// <summary>A step's mark beside its title: "Set" muted once answered, else "Needed" (or "To confirm" over a value
    /// shown and waiting to be confirmed: GOD-64 live eval) in the needs-input amber (never a status's pass green: a fact
    /// set is no result).</summary>
    private static void NeededLook(C.TextBlock mark, SetupTask step)
    {
        var done = step.Done;
        mark.Text = SetupSteps.Tag(step);
        mark.Tag = done ? null : NeededTag;
        mark.FontWeight = done ? W.FontWeights.Normal : W.FontWeights.SemiBold;
        mark.SetResourceReference(C.TextBlock.ForegroundProperty, done ? PanelTokens.TextMuted : PanelTokens.StatusReview);
    }

    /// <summary>The fold of the lines a lookup leaves to review, and its open key.</summary>
    internal const string ToCheckTag = "setup.tocheck", ToCheckKey = "setup.tocheck";

    /// <summary>A row asking about what the map shows, not filled in by itself.</summary>
    internal const string AskTag = "setup.ask", AskKey = "setup.ask.changed:";

    /// <summary>A row greyed (and not usable) until the lookup has answered; usable once it has, or failed.</summary>
    internal const string LockedTag = "setup.locked";

    private static W.UIElement Locked(W.UIElement row, bool open)
    {
        if (!open && row is W.FrameworkElement e)
        {
            e.IsEnabled = false;
            e.Opacity = 0.55;
            e.ToolTip ??= "Look up the address first: what it finds fills these in";
            C.ToolTipService.SetShowOnDisabled(e, true);
            if (e.Tag is null)
                e.Tag = LockedTag;
        }
        return row;
    }

    private static T? First<T>(W.DependencyObject root) where T : W.DependencyObject
    {
        for (var i = 0; i < W.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = W.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T t)
                return t;
            if (First<T>(child) is { } deeper)
                return deeper;
        }
        return null;
    }

    /// <summary>The zoning district's row where no district is asked yet: its place not known until the address is
    /// looked up, or a place whose zoning Gordium doesn't check (the row always on screen: Ben's walkthrough).</summary>
    private W.UIElement ZonePlaceholder()
    {
        var body = new C.StackPanel { Margin = new W.Thickness(0, 6, 0, 0) };
        body.Children.Add(Words(SetupSteps.Title(Marks.Zone, ""), Body, semibold: true));
        // the lookup failed, found nothing, or doubted the lot: no place, so no district list; said, never a district guessed,
        // nor the state's place read off the address's words (review)
        var failed = _screen.Lookup is { Running: false } && SetupFacts.PlaceAt(_draft, _screen.PlaceHeld, ScreenOne.AddressNow(_screen, _draft)) is null;
        body.Children.Add(Muted(_screen.ZoningLeftOut ? "Zoning not checked: unticked on the Code books step."
                                : failed ? "The lookup didn't place the lot, so zoning can't be checked: Look up again, or the check leaves zoning out."
                                : _screen.Place?.Name is { } place ? $"Gordium doesn't check {place}'s zoning: no district to choose."
                                : "Chosen once the address is looked up: the place decides the districts.", top: 2, wrap: true));
        W.Automation.AutomationProperties.SetName(body, SetupSteps.Title(Marks.Zone, ""));
        return body;
    }

    /// <summary>The district field's doubt: "Gordium isn't sure of the district: confirm or change." in the review colour,
    /// then "Confirm CBD-60" (the district the map shows: chosen if not shown, and confirmed) and "Change" (opens the
    /// picker above, its list dropped: the design pass, screen 2); the lookup's reason on hover.</summary>
    internal const string ZoneDoubtTag = "setup.zone_doubt";

    /// <summary>The amber frame round a doubted district's field, and a step's label line (its label and source chip).</summary>
    internal const string ZoneFrameTag = "setup.zone_frame", TitleTag = "setup.step_title";

    /// <summary>The doubt's Change button.</summary>
    internal const string ZoneChangeTag = "setup.zone_change";

    private W.UIElement ZoneDoubtRow(ZoneDoubt doubt)
    {
        var row = new C.WrapPanel { Margin = new W.Thickness(0, 4, 0, 0), Tag = ZoneDoubtTag };
        var said = Ink(Words(doubt.Words, Caption, wrap: true, semibold: true), PanelTokens.StatusReview);
        said.VerticalAlignment = W.VerticalAlignment.Center;
        said.Margin = new W.Thickness(0, 0, 8, 0);
        if (doubt.Why is { } why)
            said.ToolTip = Tip(why);
        row.Children.Add(said);
        var buttons = new C.StackPanel { Orientation = C.Orientation.Horizontal, Margin = new W.Thickness(0, 4, 0, 0) };
        // Confirm filled, Change plain, as the design draws them (screen 2)
        var confirm = Button($"Confirm {doubt.Zone}", primary: true,
                             $"Confirms {doubt.Zone} as the lot's district; it is written only when you click Save");
        confirm.Margin = new W.Thickness(0, 0, 6, 0);
        confirm.Click += (_, _) => _do.ConfirmZone(doubt.Zone);
        buttons.Children.Add(confirm);
        var change = Button("Change", primary: false, "Choose another district in the box above; the one there stays unconfirmed until you confirm it or pick another");
        change.Tag = ZoneChangeTag;
        change.Click += (_, _) => OpenZonePicker();
        buttons.Children.Add(change);
        row.Children.Add(buttons);
        W.Automation.AutomationProperties.SetName(row, doubt.Words);
        return row;
    }

    /// <summary>"Map shows CBD-60, not sure. Accept?" [Accept] [Change]: Accept chooses it with its source; Change leaves the
    /// district to choose in its dropdown (never filled in by itself).</summary>
    private W.UIElement Ask(string value, string words, string source)
    {
        var row = new C.WrapPanel { Margin = new W.Thickness(0, 4, 0, 0), Tag = AskTag };
        var said = Ink(Words(words, Caption, wrap: true), PanelTokens.StatusReview);
        said.VerticalAlignment = W.VerticalAlignment.Center;
        said.Margin = new W.Thickness(0, 0, 8, 0);
        row.Children.Add(said);
        var accept = Button("Accept", primary: false, $"Chooses {value} here ({source}); it is written only when you click Save");
        accept.Margin = new W.Thickness(0, 0, 6, 0);
        accept.Click += (_, _) =>
        {
            _do.ChooseAll([(Marks.Zone, value)]);
            // accepted over the lookup's own doubt ("not sure"): the architect's confirmation, never asked twice
            if (_screen.Lookup?.Finding is { } found && !found.Sure("zone"))
                _do.ConfirmZone(value);
        };
        row.Children.Add(accept);
        var change = Button("Change", primary: false, "Choose the district yourself in the box above");
        change.Click += (_, _) =>
        {
            row.Visibility = W.Visibility.Collapsed;
            _c.Open.Add(AskKey + value);                   // kept through redraws (review: it came back under the architect's pick)
            OpenZonePicker();
        };
        row.Children.Add(change);
        return row;
    }

    /// <summary>The district's picker focused with its list dropped, for the architect's own choice (a Change).</summary>
    private void OpenZonePicker()
    {
        if (_stepParts.FirstOrDefault(p => p.Key == Marks.Zone.Name) is { } z && First<C.ComboBox>(z.Row) is { } box)
        {
            box.Focus();
            box.IsDropDownOpen = true;
        }
    }

    /// <summary>The line under the address box saying why it is needed, while none is given (null otherwise).</summary>
    private C.TextBlock? _addressAsk;

    /// <summary>The source chips drawn, by their fact: a value typed over goes without its chip at once (Refresh), the
    /// form not drawn again while typing (review round 1 of part 1).</summary>
    private readonly List<(MarkDefinition Mark, W.UIElement Chip)> _chips = [];

    /// <summary>A step as drawn, what SaveWords redraws of it as the architect types: its "Set".</summary>
    private sealed class StepParts(string key, string title, C.DockPanel row, W.UIElement set, string word)
    {
        public string Key { get; } = key;
        public string Title { get; } = title;
        public C.DockPanel Row { get; } = row;
        public W.UIElement Set { get; } = set;
        public string Word { get; set; } = word;
    }
}
