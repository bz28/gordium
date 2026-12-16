using Gordium.Revit.Reading;
using Gordium.Worker;
using W = System.Windows;
using C = System.Windows.Controls;
using M = System.Windows.Media;
using S = System.Windows.Shapes;

namespace Gordium.Revit.Addin;

/// <summary>What the Setup form asks Revit (or the flow) to do: each queued for Revit's thread by
/// <see cref="SetupRun"/>, never a Revit call here.</summary>
internal sealed record SetupHandlers(
    Action<MarkDefinition, string> Choose,
    Action<MarkDefinition, string> Type,
    Action Save,
    Action Discard,
    Action<IReadOnlyList<Suggestion>> Accept,
    Action<IReadOnlyList<string>> Select,
    Action PickStreet,
    Action Anyway,
    Action ProjectInformation,
    Action Redraw)
{
    /// <summary>A tab chosen: "" for Project, <see cref="SetupView.RoomsTab"/> or <see cref="SetupView.CodesTab"/>.</summary>
    public Action<string> Tab { get; init; } = _ => { };

    /// <summary>A room ticked or unticked in the Sleeping rooms tab (the draft only, written on Save).</summary>
    public Action<string, bool> TickRoom { get; init; } = (_, _) => { };

    /// <summary>Look up the address given (off Revit's thread; the form shows what the maps say).</summary>
    public Action<string> LookUp { get; init; } = _ => { };

    /// <summary>The Sleeping rooms tab's statement that every room not ticked is not a sleeping room, made or taken
    /// back (the draft only, written on Save).</summary>
    public Action<bool> OthersNotSleeping { get; init; } = _ => { };

    /// <summary>The building checklist's "None of the others" ticked (true) or unticked (false): the architect's own
    /// statement, each blank line chosen as none, or those choices taken back (the draft only, written on Save).</summary>
    public Action<bool> NoneOfTheOthers { get; init; } = _ => { };

    /// <summary>"Use what the model shows" (plan A2): the drawn lines' suggestions chosen (the draft only, written on Save).</summary>
    public Action<IReadOnlyList<(MarkDefinition Mark, string Value)>> UseModel { get; init; } = _ => { };

    /// <summary>Choose what the lookup found, all at once (the draft only, written on Save).</summary>
    public Action<IReadOnlyList<(MarkDefinition Mark, string Value)>> ChooseAll { get; init; } = _ => { };

    /// <summary>Accept the five facts' suggestions (the draft only, written on Save: never a fact without this click).</summary>
    public Action<IReadOnlyList<FactSuggestion>> AcceptFacts { get; init; } = _ => { };

    /// <summary>The edition chosen in Code that governs ("" the edition in force, "earlier:2020"), kept on Project
    /// Information (Gordium: Code edition).</summary>
    public Action<string> Edition { get; init; } = _ => { };

    /// <summary>"Check zoning only": the check with only the district known, the results shown for Zoning alone.</summary>
    public Action ZoningOnly { get; init; } = () => { };
}

/// <summary>
/// The Setup form in the Gordium pane (docs/decisions/2026-11-22_setup_form.md; UI polish changes 1 to 8, Ben
/// approved 2026-11-23): only the things the check needs, as numbered steps above the fold ("Set 6 things to check
/// this project", "0 of 6 set"), each with its help and the law on its title's hover; a step's circle turns ✓ once set
/// (never an amber "needed": status colours are for results); every optional fact in one fold, "More facts
/// (optional)"; one sticky footer: Start check (enabled only with the five facts: Ben's decision 1 of 2026-12-06), Check zoning only
/// while only the district is known, and one line on what Save writes. Every
/// choice stays in the draft (<see cref="SetupDraft"/>) until Save writes them, in one transaction; a suggestion is
/// written only by its Accept. Drawn from <see cref="SetupScreen"/> and <see cref="SetupSteps"/> (Gordium.Revit.Reading
/// decides everything); plain WPF in the panel's tokens.
/// </summary>
internal sealed class SetupView : C.StackPanel
{
    private const string Body = "type.body";
    private const string Caption = "type.caption";

    private readonly SetupScreen _screen;
    private readonly SetupDraft _draft;
    private readonly SetupHandlers _do;
    private readonly HashSet<string> _open;

    /// <param name="screen">What to show.</param>
    /// <param name="draft">The architect's choices not saved yet.</param>
    /// <param name="handlers">The actions.</param>
    /// <param name="notice">Why the form is shown now (a check refused), or null.</param>
    /// <param name="open">The folds the architect opened (kept across every redraw).</param>
    internal SetupView(SetupScreen screen, SetupDraft draft, SetupHandlers handlers, string? notice, HashSet<string> open)
    {
        _screen = screen;
        _draft = draft;
        _do = handlers;
        _open = open;
        // the tab this form draws, kept as it was built: the open set is shared and changes before the next form is made
        // (review round 2 of the GOD-7 Setup: read live, the form shown before always seemed to be on the new tab)
        ShowsRooms = open.Contains(RoomsTab);
        ShowsCodes = !ShowsRooms && open.Contains(CodesTab);
        Margin = new W.Thickness(12, 4, 12, FootPad);
        Tabs();
        Children.Add(_gap);
        if (notice is { Length: > 0 })
            Children.Add(Banner(PanelStatus.Review, PanelTokens.StatusReviewFill, PanelTokens.StatusReview,
                                Words(notice, Body, wrap: true), bottom: 4, top: 6));
        if (ShowsRooms)
            RoomsPage();
        else if (ShowsCodes)
            CodesPage();
        else
        {
            Head();
            Steps();
            Governing();
            Checklist();
            More();
            OffTopicFacts();
        }
        Footer = MakeFooter();
    }

    /// <summary>The tabs' keys in the folds kept open (one at most: none is the Project tab).</summary>
    internal const string RoomsTab = "tab:rooms";
    internal const string CodesTab = "tab:codes";

    /// <summary>The Sleeping rooms tab is shown.</summary>
    internal bool ShowsRooms { get; }

    /// <summary>The Codes tab is shown (a check's progress then leaves it in view: ResultsView.Progress).</summary>
    internal bool ShowsCodes { get; }

    /// <summary>A tab's tag (the renders find the tabs by it).</summary>
    internal const string TabTag = "setup.tab";

    private C.Grid? _tabs;

    /// <summary>Read only while a check runs (GOD-7: the facts can be looked at during the check): every field, button and
    /// fold below the tabs is disabled, the tabs themselves stay usable. Before, the whole form was disabled, its tabs too,
    /// so Project, Sleeping rooms and Codes did nothing when clicked during a check (Luke's GOD-7 item 2).</summary>
    internal bool ReadOnly
    {
        get => _readOnly;
        set
        {
            _readOnly = value;
            // a fact's help, a code's address, a suggestion's source still shown on hover while the form is read only
            // (review round 4 of the GOD-7 Setup: only the step titles had it): set on each control that has one
            if (value)
                ShowTipsDisabled(this);
            foreach (var child in Children.OfType<W.UIElement>())
                if (!ReferenceEquals(child, _tabs))
                    child.IsEnabled = !value;
        }
    }

    private bool _readOnly;

    /// <summary>Every control under <paramref name="root"/> with a tooltip shows it while disabled (the form read only).</summary>
    private static void ShowTipsDisabled(W.DependencyObject root)
    {
        if (root is W.FrameworkElement { ToolTip: not null } tipped)
            C.ToolTipService.SetShowOnDisabled(tipped, true);
        foreach (var child in W.LogicalTreeHelper.GetChildren(root).OfType<W.DependencyObject>())
            ShowTipsDisabled(child);
    }

    // ---- the tabs: Project · Sleeping rooms · Codes (GOD-6) ---------------------------------------------------

    private void Tabs()
    {
        var tabs = new (string Key, string Words)[]
        {
            ("", "Project"),
            (RoomsTab, _screen.Rooms.Count == 0 ? "Sleeping rooms" : $"Sleeping rooms ({_screen.Rooms.Count(r => r.Ticked)})"),
            (CodesTab, "Codes"),
        };
        var shown = ShowsRooms ? RoomsTab : ShowsCodes ? CodesTab : "";
        var grid = new C.Grid { Margin = new W.Thickness(0, 2, 0, 2) };
        for (var i = 0; i < tabs.Length; i++)
        {
            grid.ColumnDefinitions.Add(new C.ColumnDefinition { Width = new W.GridLength(1, W.GridUnitType.Star) });
            var (key, words) = tabs[i];
            var t = new C.Primitives.ToggleButton
            {
                Content = words, IsChecked = key == shown, Padding = new W.Thickness(6, 2, 6, 2), Tag = TabTag,
                Margin = new W.Thickness(i == 0 ? 0 : 2, 0, 0, 0),
            };
            W.Automation.AutomationProperties.SetName(t, "Setup tab: " + words);
            t.Click += (_, _) => _do.Tab(key);
            C.Grid.SetColumn(t, i);
            grid.Children.Add(t);
        }
        _tabs = grid;
        Children.Add(grid);
    }

    private readonly C.Border _gap = new() { Height = 0 };
    private const double FootPad = 16;
    private double _bottomGap;

    /// <summary>A spacer under the form where rows below the control just used went away with the view scrolled to the
    /// end: the pane keeps the control, and every row, where they were (PaneScroll.Keep with a bottom). 0 unless the
    /// pane sets it.</summary>
    internal double BottomGap
    {
        get => _bottomGap;
        set
        {
            _bottomGap = Math.Max(0, value);
            Margin = new W.Thickness(Margin.Left, Margin.Top, Margin.Right, FootPad + _bottomGap);
        }
    }

    /// <summary>A gap under the tabs, where a banner that went away was: the pane keeps the control just used, and the
    /// rows above it, where they were on screen when more went away above them than the view was scrolled
    /// (PaneScroll.Keep; Europa's recording, 2026-12-02). 0 unless the pane sets it.</summary>
    internal double Gap
    {
        get => _gap.Height;
        set => _gap.Height = Math.Max(0, value);
    }

    /// <summary>The steps as drawn (the tests and the renders read them).</summary>
    internal IReadOnlyList<SetupTask> Shown => _screen.Steps;

    /// <summary>The control whose choice is drawing the form again (a dropdown, a Yes / No, a box's Enter, the groups'
    /// ticks), set just before the choice is passed on: the pane keeps it, and every row above it, where it was on
    /// screen (ResultsView.SetupAnchor). A dropdown's choice leaves the keyboard and the pointer in its list, outside the
    /// form, so the form can't find it by them (Europa's recording, 2026-12-02: a second click landed on another row).</summary>
    internal W.FrameworkElement? Used { get; private set; }

    /// <summary>The choice passed on, with the control it came from kept first (<see cref="Used"/>).</summary>
    private void ChooseFrom(W.FrameworkElement control, MarkDefinition mark, string value)
    {
        Used = control;
        _do.Choose(mark, value);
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

    /// <summary>The address box's tag, and the lookup's lines' (the renders find them).</summary>
    internal const string AddressTag = "setup.address";
    internal const string FoundTag = "setup.found";

    // ---- the Sleeping rooms tab (GOD-6) ----------------------------------------------------------------------

    /// <summary>Every room drawn, a tick each, grouped by level; why each is ticked or not under its name (never a
    /// silent guess); what Save writes said at the foot of the list.</summary>
    private void RoomsPage()
    {
        var head = new C.StackPanel();
        head.Children.Add(Words("Sleeping rooms", "type.title"));
        head.Children.Add(Muted(SleepingRooms.TabIntro, top: 3));
        Children.Add(Card(head, top: 4));
        if (_screen.Rooms.Count == 0)
        {
            Children.Add(Muted($"No rooms are drawn yet. Place Revit rooms in the {_screen.Noun}'s plans, then tick the ones used for sleeping here.", top: 10));
            return;
        }
        foreach (var level in _screen.Rooms.GroupBy(r => r.Level ?? "No level"))
        {
            Children.Add(Overline(level.Key.ToUpperInvariant(), top: 10));
            foreach (var r in level)
                Children.Add(RoomRow(r));
        }
        // the architect's own statement: only with it is a room left unticked written as not a sleeping room
        // ticked, it covers exactly the rooms unticked when the architect ticks it; a room drawn or renamed since is
        // not covered (the box shows unticked again, counting those): never a No for a room they didn't see under it
        var uncovered = SleepingRooms.Uncovered(_screen.Rooms, _draft).Count;
        var covered = SleepingRooms.Covered(_screen.Rooms, _draft).Count;
        if (uncovered > 0 || covered > 0)
        {
            // ticked while it covers any room (its Nos are pending: unticking takes it all back); a room drawn or
            // renamed since is listed as not covered, for the architect to tick again
            var n = covered > 0 ? covered : uncovered;
            var state = new C.CheckBox
            {
                IsChecked = covered > 0, Margin = new W.Thickness(0, 12, 0, 0), Tag = OthersTag,
                Content = Words(SleepingRooms.OthersWords(n), Body, wrap: true),
            };
            W.Automation.AutomationProperties.SetName(state, SleepingRooms.OthersWords(n));
            state.Click += (_, _) => _do.OthersNotSleeping(state.IsChecked == true);
            Children.Add(state);
            if (SleepingRooms.LeftOutWords(_screen.Rooms, _draft) is { } leftOut)     // the rooms its count leaves out, named
                Children.Add(Muted(leftOut, top: 2));
            if (covered > 0 && uncovered > 0)
                Children.Add(Muted($"Not covered (drawn, renamed or changed since): {PaneWords.And(SleepingRooms.Uncovered(_screen.Rooms, _draft).Select(r => r.Name).ToList())}. Untick and tick again to cover them too.", top: 2));
        }
        Children.Add(Muted(SleepingRooms.TabSaveLine, top: 8));
        if (SleepingRooms.LeftBlank(_screen.Rooms, _draft) is { Count: > 0 } blank)
            Children.Add(Ink(Words($"Left blank after Save: {PaneWords.And(blank.Select(r => r.Name).ToList())}. Egress waits on them. To mark one not a sleeping room, tick it and untick it.", Caption, wrap: true, top: 4),
                             PanelTokens.StatusReview));
    }

    /// <summary>The statement's tick's tag (the renders find it).</summary>
    internal const string OthersTag = "setup.others";

    /// <summary>A room's tag (the renders count the rows by it).</summary>
    internal const string RoomTag = "setup.room";

    private W.UIElement RoomRow(SleepingRoomRow r)
    {
        var box = new C.StackPanel { Margin = new W.Thickness(0, 5, 0, 0), Tag = RoomTag };
        var tick = new C.CheckBox { IsChecked = r.Ticked, Content = Words(r.Name, Body, semibold: r.Ticked), VerticalContentAlignment = W.VerticalAlignment.Center };
        W.Automation.AutomationProperties.SetName(tick, $"{r.Name}: sleeping room");
        tick.Click += (_, _) => _do.TickRoom(r.Id, tick.IsChecked == true);
        box.Children.Add(tick);
        var why = Muted(r.Why, top: 1);
        why.Margin = new W.Thickness(20, 1, 0, 0);
        box.Children.Add(why);
        return box;
    }

    // ---- the Codes tab (GOD-6) -------------------------------------------------------------------------------

    /// <summary>The codes in force at the address that Gordium checks, from the worker's list (and which part of each);
    /// the ones it doesn't check aren't listed (GOD-7, Ben 2026-12-07), and the heading says other codes and local laws
    /// may apply, to check by hand.</summary>
    private void CodesPage()
    {
        // at the address only when the lookup found that lot in the place; else the place's own list, by its name
        var where = _draft.Chosen(Marks.Address) ?? _screen.Fields.FirstOrDefault(x => x.Mark == Marks.Address)?.Current ?? _screen.ProjectAddress;
        // the place the address is in (the worker's: never the City of Ithaca for an address elsewhere), else the city's own
        var place = _screen.Place?.Name ?? _screen.Codes?.FirstOrDefault(c => c.Part is null)?.By;
        var found = _screen.Lookup is { Finding.Found: true } && SetupFacts.LookupFor(_screen.Lookup, where);
        var head = new C.StackPanel();
        head.Children.Add(Words(found ? "Codes in force at " + where : place is null ? "Codes in force" : "Codes in force in " + place, "type.title", wrap: true));
        // no place known yet: names no state's or city's codes (#456); else only the codes Gordium checks, others may apply
        head.Children.Add(Muted(SetupWords.CodesLead(SetupWords.CodesZoning(_screen.Place, _screen.Codes is not null)), top: 3));
        Children.Add(Card(head, top: 4));
        // what the address decides (Ben's adjustment 6): local zoning not checked where Gordium has none, an address it
        // can't place, or no address yet; each said plainly, never a code shown as checked that isn't
        var said = _screen.Place?.Problem ?? (_screen.Place is { Zoning: false } p ? p.NoZoningWords : null) ?? _screen.Place?.Why;
        if (said is not null)
            Children.Add(Banner(PanelStatus.Review, PanelTokens.StatusReviewFill, PanelTokens.StatusReview,
                                Words(said, Caption, wrap: true), bottom: 0, top: 8));
        if (_screen.Lookup is { Finding: { OutsidePlace: true } outside } looked && SetupFacts.LookupFor(looked, where)
            && _screen.Place is not { Zoning: false })
            Children.Add(Banner(PanelStatus.Review, PanelTokens.StatusReviewFill, PanelTokens.StatusReview,
                                Words(outside.Message, Caption, wrap: true), bottom: 0, top: 8));
        if (_screen.Codes is not { } codes)
        {
            // the banner above already says why (the address needed, or one Gordium can't place): never twice
            if (_screen.CodesProblem is not { } shown || shown != said)
                Children.Add(Muted(_screen.CodesProblem is { } problem
                    ? "The list couldn't be made: " + problem
                    : "The list comes from Gordium's checker: it shows once the checker has started.", top: 10));
            return;
        }
        var checks = codes.Where(c => c.Checks).ToList();
        if (checks.Count == 0)
            Children.Add(Muted(NoneChecked, top: 10));
        else
        {
            Children.Add(Overline("GORDIUM CHECKS", top: 12));
            // a tick per code book Gordium checks here (Linear GOD-7 item 4): all ticked until one is unticked, at least
            // one always; the choice is the draft's until Save writes it (Gordium: Code books)
            // one book alone takes no tick: it can't be unticked, and nothing else could be ticked (review of #457)
            var tickable = CodeBookTicks.Books(_screen) is { Count: > 1 } several ? several : [];
            var ticked = CodeBookTicks.Ticked(_screen, _draft);
            if (tickable.Count > 0)
                Children.Add(Muted(CodeBookTicks.Lead, top: 2));
            foreach (var c in checks)
                Children.Add(CodeRow(c, tickable.Contains(c) ? ticked.Contains(c.Key!) : null, ticked.Count == 1));
            Children.Add(Muted(_screen.BuildingCode
                ? "As set up (its use, or designed to the Building Code), the NY Building Code governs this building's egress."
                : "Which of the Residential and Building Codes governs this building is decided when it is checked (R101.2): its results say which.", top: 6));
        }
    }

    /// <summary>The Codes tab when Gordium checks none of the codes listed for the place (round 3 of the GOD-7 Setup: a
    /// heading over nothing).</summary>
    internal const string NoneChecked = "Gordium checks none of the codes here yet: check them yourself.";

    /// <summary>The Codes tab's line under its heading: only the codes Gordium checks are listed, and others may apply.</summary>
    internal const string OthersApply = SetupWords.OthersApply;

    /// <summary>A code's tag (the renders count the rows by it).</summary>
    internal const string CodeTag = "setup.code";

    /// <summary>A code book's tick's tag (the renders and the live eval find the ticks by it).</summary>
    internal const string CodeTickTag = "setup.code_tick";

    /// <summary>The "Not checked" beside an unticked book's title (the renders find it by this).</summary>
    internal const string CodeOffTag = "setup.code_off";

    /// <summary>The tick's name for screen readers and UI automation: "Check code book: " and the book's title.</summary>
    internal static string CodeTickName(CodeInForce c) => "Check code book: " + c.Title;

    /// <summary>A code's row; with <paramref name="ticked"/> given (a book that takes a tick), its tick beside its title,
    /// which can't be taken off while it is the only book ticked (<paramref name="onlyOne"/>). An unticked book's title
    /// and lines are faded, "Not checked" beside its title; its tick stays as clear as the others, to tick it again.</summary>
    private W.UIElement CodeRow(CodeInForce c, bool? ticked = null, bool onlyOne = false)
    {
        var box = new C.StackPanel { Margin = new W.Thickness(0, 6, 0, 0), Tag = CodeTag };
        var title = Words(c.Title, Body, semibold: true, wrap: true);
        if (c.Url is { } url)
            title.ToolTip = url;
        if (ticked is { } on)
        {
            var tick = new C.CheckBox
            {
                IsChecked = on, Tag = CodeTickTag, Margin = new W.Thickness(0, 1, 6, 0), VerticalAlignment = W.VerticalAlignment.Top,
                // the only book ticked stays ticked (at least one checked): said on hover, never a click that does nothing
                IsEnabled = !(on && onlyOne), ToolTip = on && onlyOne ? Tip(CodeBookTicks.LastOne) : null,
            };
            C.ToolTipService.SetShowOnDisabled(tick, true);
            W.Automation.AutomationProperties.SetName(tick, CodeTickName(c));
            var key = c.Key!;
            tick.Click += (_, _) =>
            {
                if (CodeBookTicks.Tick(_screen, _draft, key, tick.IsChecked == true) is { } text)
                    ChooseFrom(tick, Marks.CodeBooks, text);   // the form drawn again anchors on the tick
                else
                    tick.IsChecked = true;                      // refused (the last one): drawn as it is
            };
            var line = new C.DockPanel { LastChildFill = true };
            C.DockPanel.SetDock(tick, C.Dock.Left);
            line.Children.Add(tick);
            if (!on)
            {
                var off = Words(CodeBookTicks.NotChecked, Caption);
                off.Tag = CodeOffTag;
                off.Margin = new W.Thickness(8, 1, 0, 0);
                off.VerticalAlignment = W.VerticalAlignment.Top;
                C.DockPanel.SetDock(off, C.Dock.Right);
                line.Children.Add(off);
            }
            line.Children.Add(title);
            box.Children.Add(line);
        }
        else
            box.Children.Add(title);
        var by = string.Join(" · ", new[] { c.By, c.Part }.Where(x => !string.IsNullOrWhiteSpace(x)));
        if (by.Length > 0)
            box.Children.Add(Muted(by, top: 1));
        box.Children.Add(Muted(c.Covers, top: 1));
        box.Children.Add(Words("Gordium checks: " + (c.CheckedPart ?? "its rules"), Caption, wrap: true, top: 1));
        if (ticked == false)
        {
            title.Opacity = CodeBookTicks.Faded;
            foreach (var line in box.Children.OfType<C.TextBlock>())
                line.Opacity = CodeBookTicks.Faded;
        }
        return box;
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
        var help = helps.Count > 0 ? string.Join("\n\n", helps.Select(f => HelpOf(f))) : null;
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
        title.Children.Add(name);
        body.Children.Add(title);
        if (step.Field is { Mark: var am } && am == Marks.Address)
            body.Children.Add(Muted(SetupSteps.AddressAsk, top: 2));     // the box is the form's first input, above
        else if (step.Field is { } f)
            FieldBody(body, f);
        if (step.Second is { } second)
            FieldBody(body, second);
        if (step.Field is null && step.Line is { } l)
            LineBody(body, l);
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

    /// <summary>A step row's tag (the renders count the steps by it).</summary>
    internal const string StepTag = "setup.step";

    /// <summary>The count line above the steps ("Address and 5 facts: 0 of 6 set").</summary>
    internal const string CountTag = "setup.count";

    /// <summary>The width kept for the count's bar (and the gap before it) when the count's words wrap.</summary>
    internal const double BarRoom = 64;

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

    // ---- a project fact ------------------------------------------------------------------------------------------

    /// <summary>A step's field: its control, its problem; its help on the step title's hover.</summary>
    private void FieldBody(C.StackPanel box, SetupField f)
    {
        var chosen = _draft.Chosen(f.Mark);
        var shown = chosen ?? f.CurrentChoice?.Value ?? f.Current;
        box.Children.Add(Control(f, shown, chosen));
        foreach (var g in _screen.Suggestions.Where(x => x.Mark == f.Mark))
            box.Children.Add(Suggested(g));
        // the stories: how Gordium counts them from the levels, each level said against R202 (a suggestion only when every
        // level is told and the ground is known: Ben's tweak), folded under the field
        if (f.Mark == Marks.StoriesAboveGradePlane && _screen.Stories is { Lines.Count: > 0 } stories && stories.Suggested is null)
            box.Children.Add(StoriesWorking(stories));
        // a consequence that weakens the check is never only in the hover: traced from the tax map, lot area and coverage need
        // review (review round 1 of PR B)
        if (f.Mark == Marks.LotSurveyed && shown == "No" && SetupSteps.Help(f, shown) is { } weaker)
            box.Children.Add(Muted(weaker, top: 3, wrap: true));
        if (f.Problem is not null && (chosen is null || !_draft.Changes(f)))      // shown until a choice writes over it
            box.Children.Add(Ink(Words(f.Problem, Caption, wrap: true, top: 3), PanelTokens.StatusReview));
    }

    /// <summary>A fact's help as its title's hover says it: the one help sentence, then the law's whole words.</summary>
    private string HelpOf(SetupField f)
    {
        var shown = _draft.Chosen(f.Mark) ?? f.CurrentChoice?.Value ?? f.Current;
        return SetupSteps.Help(f, shown) is { Length: > 0 } help ? help + "\n\n" + f.Law : f.Law;
    }

    /// <summary>A step title's tag where it carries its fact's help on hover (the renders find it by it).</summary>
    internal const string HelpTag = "setup.help";

    /// <summary>A suggestion with its source on hover, chosen only by Accept (still written only on Save).</summary>
    private W.UIElement Suggested(FactSuggestion g)
    {
        var row = new C.WrapPanel { Margin = new W.Thickness(0, 4, 0, 0), Tag = SuggestionTag };
        var words = Muted(g.Words);
        words.VerticalAlignment = W.VerticalAlignment.Center;
        words.Margin = new W.Thickness(0, 0, 8, 0);
        row.Children.Add(words);
        var accept = Button($"Accept {g.Value}", primary: false, "Chooses it here; it is written only when you click Save");
        accept.Click += (_, _) => _do.AcceptFacts([g]);
        row.Children.Add(accept);
        var why = CauseCardsView.Link("Why?", () => { });
        why.ToolTip = Tip(g.Basis);
        why.Margin = new W.Thickness(8, 0, 0, 0);
        why.VerticalAlignment = W.VerticalAlignment.Center;
        row.Children.Add(why);
        return row;
    }

    /// <summary>The stories' working, folded: each level counted, not counted or not told, and why; what is asked.</summary>
    private W.UIElement StoriesWorking(StoryCount stories)
    {
        var inside = new C.StackPanel { Margin = new W.Thickness(0, 2, 0, 0) };
        foreach (var l in stories.Lines)
            inside.Children.Add(Muted("• " + l.Words, top: 1, wrap: true));
        if (stories.Ask is { } ask)
            inside.Children.Add(Muted(ask, top: 4, wrap: true));
        var fold = new C.Expander
        {
            Header = Words("How Gordium counts them", Caption, semibold: true), Content = inside, IsExpanded = _open.Contains(StoriesKey),
            Margin = new W.Thickness(0, 4, 0, 0), ToolTip = Tip(StoryCount.Law), Tag = StoriesTag,
        };
        fold.Expanded += (_, _) => _open.Add(StoriesKey);
        fold.Collapsed += (_, _) => _open.Remove(StoriesKey);
        return fold;
    }

    internal const string StoriesKey = "stories";
    internal const string StoriesTag = "setup.stories";

    /// <summary>The suggestions' and Accept all's tags (the renders find them by them).</summary>
    internal const string SuggestionTag = "setup.suggestion";
    internal const string AcceptAllTag = "setup.accept_all";
    internal const string GoverningTag = "setup.governing";

    // ---- Code that governs (Ben's tweak of 2026-12-06: never an unexplained assumption) ---------------------------

    /// <summary>The code, its edition and basis, why, the law's words; under Why / Change the facts that decide it (each a
    /// field) and the one legal choice, R101.2's exception (offered only where it can only make the code stronger); the
    /// edition's list (the editions Gordium has here, or an earlier one, which is said plainly not covered).</summary>
    private void Governing()
    {
        if (_screen.Governing is not { } g)
            return;
        // the calm Setup (docs/decisions/2026-12-07_calm_pane.md): one line naming the code, "Checks against: 2025 Building
        // Code of New York State (BCNYS) ›", opening the card as it was; an edition Gordium doesn't cover is said always
        var card = new C.StackPanel { Tag = GoverningTag };
        var whole = new C.StackPanel { Margin = new W.Thickness(0, 4, 0, 0) };
        whole.Children.Add(Words(g.Headline, Body, semibold: true, wrap: true));
        whole.Children.Add(Muted(g.Why, top: 2, wrap: true));
        foreach (var law in g.Law)
            whole.Children.Add(Muted(law, top: 2, wrap: true));
        if (g.Plus is { } plus)
            whole.Children.Add(Muted("Plus " + plus + ".", top: 2, wrap: true));
        // an edition Gordium doesn't check opens it, and it stays open once the edition is taken back (review round 2 of
        // PR B: opened only while blocked, it snapped shut on the very choice made in it)
        if (_screen.Edition.Blocked)
        {
            _open.Add(ChecksAgainstKey);
            _open.Add(GoverningKey);          // and Why / Change, where the edition's list is (review round 3 of PR B)
        }
        var line = new C.Expander
        {
            Header = Words(g.ChecksAgainst, Body, wrap: true), IsExpanded = _open.Contains(ChecksAgainstKey), Content = whole, Tag = ChecksAgainstTag,
        };
        // an edition Gordium doesn't check opens it, so the edition's list (under Why / Change) is in sight to take it back
        // (review round 1 of PR B)
        line.Expanded += (_, _) => _open.Add(ChecksAgainstKey);
        line.Collapsed += (_, _) => _open.Remove(ChecksAgainstKey);
        card.Children.Add(line);
        if (g.NotCovered is { } not)
            card.Children.Add(Banner(PanelStatus.Review, PanelTokens.StatusReviewFill, PanelTokens.StatusReview, Words(not, Caption, wrap: true), bottom: 0, top: 6));
        var inside = new C.StackPanel { Margin = new W.Thickness(0, 4, 0, 0) };
        // the edition in the architect's words, from the list's fields; never the source's provenance note (eval of the
        // UX stack: it read "sibling folder new_york_state/" and "README")
        if (g.Code?.Said is { } said)
            inside.Children.Add(Muted("Edition: " + said, top: 2, wrap: true));
        inside.Children.Add(Overline("THE FACTS THAT DECIDE IT", top: 8));
        foreach (var m in g.Deciding.Where(m => m != Marks.FollowsBuildingCode || g.ExceptionOffered))
            if (_screen.Fields.FirstOrDefault(f => f.Mark == m) is { } f && !_screen.Steps.Any(s => s.Field?.Mark == m))
                inside.Children.Add(MoreField(f));
        if (!g.ExceptionOffered)
            inside.Children.Add(Muted("The use already puts it under the Building Code: no weaker code can be chosen.", top: 4, wrap: true));
        inside.Children.Add(Overline("EDITION", top: 8));
        inside.Children.Add(EditionChoice(g));
        var head = Words("Why / Change", Caption, semibold: true);
        var fold = new C.Expander { Header = head, IsExpanded = _open.Contains(GoverningKey), Content = inside, Margin = new W.Thickness(0, 4, 0, 0) };
        fold.Expanded += (_, _) => _open.Add(GoverningKey);
        fold.Collapsed += (_, _) => _open.Remove(GoverningKey);
        whole.Children.Add(fold);
        Children.Add(Card(card, top: 12));
    }

    internal const string GoverningKey = "governing";

    /// <summary>The "Checks against" line's open key and tag.</summary>
    internal const string ChecksAgainstKey = "checks_against";
    internal const string ChecksAgainstTag = "setup.checks_against";

    /// <summary>The edition: a list of the editions Gordium has rulebooks for here (typing a letter jumps to it), and "An
    /// earlier edition", whose year is typed (said plainly not covered; nothing is checked against the wrong edition).
    /// Never an editable box: the pane's dropdown draws the choice WPF puts in SelectionBoxItem, which it fills only for a
    /// box that isn't editable, so an editable one showed blank with 2025 chosen (eval of the UX stack, live in Revit).</summary>
    private W.UIElement EditionChoice(GoverningCode g)
    {
        var box = new C.StackPanel();
        var combo = new C.ComboBox { Margin = new W.Thickness(0, 4, 0, 0), IsEditable = false, IsTextSearchEnabled = true };
        W.Automation.AutomationProperties.SetName(combo, "Code edition");
        foreach (var (words, tag) in GoverningCode.EditionItems(g.Editions))
            combo.Items.Add(new C.ComboBoxItem { Content = words, Tag = tag });
        // words Gordium can't read select nothing (the architect chooses: review round 2)
        combo.SelectedIndex = _screen.Edition.Earlier is not null ? combo.Items.Count - 1
            : _screen.Edition.Unreadable is not null ? -1 : 0;
        box.Children.Add(combo);
        var year = new C.TextBox { Text = _screen.Edition.Earlier ?? "", MaxWidth = 90, HorizontalAlignment = W.HorizontalAlignment.Left,
                                   Margin = new W.Thickness(0, 4, 0, 0), Visibility = _screen.Edition.Earlier is null ? W.Visibility.Collapsed : W.Visibility.Visible };
        W.Automation.AutomationProperties.SetName(year, "The earlier edition's year");
        var problem = Ink(Words("", Caption, wrap: true, top: 2), PanelTokens.StatusReview);
        void Kept()
        {
            var y = year.Text.Trim();
            if (y == _screen.Edition.Earlier)
                return;                                     // the year kept already (round 2: no codes list said it can't be set)
            if (GoverningCode.IsEarlier(y, g.Editions))
                _do.Edition("earlier:" + y);
            else
                problem.Text = g.Editions.Count == 0
                    ? "Gordium couldn't list the editions it checks here, so an earlier one can't be set: check again once the codes list loads."
                    : $"Type the year of an edition before {g.Editions[^1]} (four digits).";
        }
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is C.ComboBoxItem { Tag: "" })
                _do.Edition("");
            else if (combo.SelectedItem is C.ComboBoxItem { Tag: "earlier" })
                year.Visibility = W.Visibility.Visible;
        };
        year.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter)
                Kept();
        };
        year.LostFocus += (_, _) =>
        {
            if (year.Text.Trim().Length > 0)
                Kept();
        };
        box.Children.Add(year);
        box.Children.Add(problem);
        return box;
    }

    /// <summary>The field's control: a dropdown, a two-way switch (Yes / No, Survey / Tax map), a box, or Pick on plan.</summary>
    private W.UIElement Control(SetupField f, string? shown, string? chosen)
    {
        switch (f.Kind)
        {
            case FieldKind.Choice when f.Many:
                // the occupancy groups: one tick each, a mixed building ticking several (Europa: A-2, F-1 and S-2)
                return GroupTicks(SetupSteps.Title(f.Mark, f.Label), f.Choices, shown, (box, value) => ChooseFrom(box, f.Mark, value));
            case FieldKind.Choice:
            {
                var combo = new C.ComboBox { Margin = new W.Thickness(0, 4, 0, 0), MaxDropDownHeight = 280, IsEditable = false };
                W.Automation.AutomationProperties.SetName(combo, SetupSteps.Title(f.Mark, f.Label));
                foreach (var c in f.Choices)
                    combo.Items.Add(new C.ComboBoxItem { Content = c.Label, Tag = c.Value });
                var at = f.Choices.ToList().FindIndex(c => c.Value == shown);
                combo.SelectedIndex = at;
                // only the architect's own pick is a choice: setting the shown value above is not
                combo.SelectionChanged += (_, _) =>
                {
                    if (combo.SelectedItem is C.ComboBoxItem { Tag: string value })
                        ChooseFrom(combo, f.Mark, value);
                };
                // nothing chosen: says so in the box (never a value shown that isn't the mark's or the architect's)
                var hint = Muted(f.Mark == Marks.Zone ? "Choose the district" : f.Mark == Marks.Use ? "Choose the use"
                                 : f.Mark == Marks.SprinklerSystem ? "Choose the system" : "Choose one");
                hint.IsHitTestVisible = false;
                hint.Margin = new W.Thickness(8, 9, 24, 0);
                hint.Visibility = at < 0 ? W.Visibility.Visible : W.Visibility.Collapsed;
                var grid = new C.Grid();
                grid.Children.Add(combo);
                grid.Children.Add(hint);
                return grid;
            }
            case FieldKind.YesNo:
                return Segmented(f, SetupSteps.Choices(f), shown, stretch: f.Required);
            case FieldKind.StreetPick:
            {
                var row = new C.WrapPanel { Margin = new W.Thickness(0, 4, 0, 0) };
                var pick = Button(f.Current is null && chosen is null ? "Pick on plan" : "Pick again", primary: false,
                                  "Click the lot edge along the street in a site or floor plan that shows the property line");
                pick.Click += (_, _) => _do.PickStreet();
                pick.Margin = new W.Thickness(0, 0, 10, 0);
                row.Children.Add(pick);
                var state = Words(SetupSteps.StreetState(f, _draft, _screen.StreetWords), Body);
                state.VerticalAlignment = W.VerticalAlignment.Center;
                row.Children.Add(f.Problem is not null && chosen is null ? Ink(state, PanelTokens.StatusReview) : state);
                return row;
            }
            case FieldKind.Number:
            case FieldKind.Feet:
            case FieldKind.Text:
            default:
            {
                var number = f.Kind is FieldKind.Number or FieldKind.Feet;
                var text = new C.TextBox
                {
                    Text = shown ?? "", Margin = new W.Thickness(0, 4, 0, 0), MaxWidth = number ? 90 : double.PositiveInfinity,
                    HorizontalAlignment = number ? W.HorizontalAlignment.Left : W.HorizontalAlignment.Stretch,
                };
                W.Automation.AutomationProperties.SetName(text, f.Label);
                // the draft follows every keystroke, with no redraw (Save's words follow): a click on Save right after
                // typing writes what was typed; Enter draws the form again
                text.TextChanged += (_, _) =>
                {
                    _do.Type(f.Mark, text.Text);
                    SaveWords();
                };
                text.KeyDown += (_, e) =>
                {
                    if (e.Key == System.Windows.Input.Key.Enter && text.Text.Trim().Length > 0)
                        ChooseFrom(text, f.Mark, text.Text);
                };
                return text;
            }
        }
    }

    /// <summary>The groups' box's tag, and each group's tick's (the renders find them).</summary>
    internal const string GroupsTag = "setup.groups";
    internal const string GroupTag = "setup.group";

    /// <summary>What the groups' box says with none ticked: not stated (never a default group).</summary>
    internal const string NoGroups = "Tick the groups";

    /// <summary>The occupancy groups as ticks (a mixed building has several: Europa, a restaurant, is A-2, F-1 and S-2;
    /// 2026-12-02): a box the width of a dropdown saying the groups ticked ("A-2, F-1, S-2") that opens a list of every
    /// group, a tick each. The ticks are passed on once the list closes (<paramref name="choose"/>: the mark's whole
    /// text, the groups in the book's order, OccupancyGroupWords.Join; "" for none ticked, not stated), only when they
    /// changed; so ticking three groups draws the form again once, and nothing moves while ticking. The same control in
    /// the Setup form and on the results' questions card (the same field, the same values).</summary>
    internal static C.Grid GroupTicks(string name, IReadOnlyList<FieldChoice> choices, string? shown, Action<C.Control, string> choose)
    {
        ArgumentNullException.ThrowIfNull(choices);
        ArgumentNullException.ThrowIfNull(choose);
        var ticked = new HashSet<string>(OccupancyGroupWords.Set(shown), StringComparer.Ordinal);
        var start = OccupancyGroupWords.Join(ticked);
        var said = new C.TextBlock { TextTrimming = W.TextTrimming.CharacterEllipsis, VerticalAlignment = W.VerticalAlignment.Center };
        var arrow = new C.TextBlock { Text = "▾", Margin = new W.Thickness(6, 0, 0, 0), VerticalAlignment = W.VerticalAlignment.Center };
        C.DockPanel.SetDock(arrow, C.Dock.Right);
        var inside = new C.DockPanel { LastChildFill = true };
        inside.Children.Add(arrow);
        inside.Children.Add(said);
        var box = new C.Primitives.ToggleButton
        {
            Content = inside, HorizontalContentAlignment = W.HorizontalAlignment.Stretch, Padding = new W.Thickness(8, 3, 6, 3),
            Margin = new W.Thickness(0, 4, 0, 0), Tag = GroupsTag,
        };
        W.Automation.AutomationProperties.SetName(box, name);         // the same name in the form drawn again
        void Say()
        {
            var words = OccupancyGroupWords.Join(ticked);
            said.Text = words.Length == 0 ? NoGroups : words;
            said.FontStyle = words.Length == 0 ? W.FontStyles.Italic : W.FontStyles.Normal;
            said.Opacity = words.Length == 0 ? 0.7 : 1;
            box.ToolTip = words.Length == 0 ? "None ticked: not stated, so the rules that turn on the group need review" : words;
        }
        Say();
        var list = new C.Primitives.UniformGrid { Columns = 4, Margin = new W.Thickness(8, 6, 8, 6) };
        foreach (var c in choices)
        {
            var tick = new C.CheckBox
            {
                Content = c.Label, IsChecked = ticked.Contains(c.Value), Tag = GroupTag, Margin = new W.Thickness(0, 3, 6, 3),
                VerticalContentAlignment = W.VerticalAlignment.Center,
            };
            W.Automation.AutomationProperties.SetName(tick, $"{name}: {c.Label}");
            var value = c.Value;
            tick.Click += (_, _) =>
            {
                if (tick.IsChecked == true)
                    ticked.Add(value);
                else
                    ticked.Remove(value);
                Say();
            };
            list.Children.Add(tick);
        }
        var frame = new C.Border { Child = list, BorderThickness = new W.Thickness(1), CornerRadius = new W.CornerRadius(4) };
        frame.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgSurface);
        frame.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.Line);
        var popup = new C.Primitives.Popup
        {
            Child = frame, PlacementTarget = box, Placement = C.Primitives.PlacementMode.Bottom, StaysOpen = false,
            AllowsTransparency = false,
        };
        // a click on the box while the list is open closes it (the click outside the list), never opens it again
        popup.Opened += (_, _) =>
        {
            frame.MinWidth = box.ActualWidth;
            box.IsHitTestVisible = false;
            // the keyboard into the list (Space ticks, Tab moves, Escape or Enter closes it)
            if ((list.Children.OfType<C.CheckBox>().FirstOrDefault(t => t.IsChecked == true) ?? list.Children.OfType<C.CheckBox>().FirstOrDefault()) is { } first)
                first.Focus();
        };
        popup.Closed += (_, _) =>
        {
            box.IsChecked = false;
            box.IsHitTestVisible = true;
            var now = OccupancyGroupWords.Join(ticked);
            if (now != start)
            {
                start = now;
                choose(box, now);
            }
        };
        box.Click += (_, _) => popup.IsOpen = box.IsChecked == true;
        // seen before the ticks (a tick takes Enter as a click and marks it handled)
        frame.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is System.Windows.Input.Key.Escape or System.Windows.Input.Key.Enter)
            {
                popup.IsOpen = false;
                e.Handled = true;
            }
        };
        var grid = new C.Grid();
        grid.Children.Add(box);
        grid.Children.Add(popup);
        // the form drawn again under an open list (the place's options arriving): the list closes, its ticks passed on
        grid.Unloaded += (_, _) => popup.IsOpen = false;
        return grid;
    }

    /// <summary>A two-way switch: one button per choice, the one shown pressed; neither pressed is not stated.</summary>
    private W.UIElement Segmented(SetupField f, IReadOnlyList<FieldChoice> choices, string? shown, bool stretch, string? name = null)
    {
        var grid = new C.Grid { Margin = new W.Thickness(0, 4, 0, 0) };
        if (!stretch)
            grid.HorizontalAlignment = W.HorizontalAlignment.Right;
        for (var i = 0; i < choices.Count; i++)
        {
            grid.ColumnDefinitions.Add(new C.ColumnDefinition { Width = stretch ? new W.GridLength(1, W.GridUnitType.Star) : W.GridLength.Auto });
            var c = choices[i];
            var t = new C.Primitives.ToggleButton
            {
                Content = c.Label, IsChecked = shown == c.Value, MinWidth = stretch ? 0 : 48, Padding = new W.Thickness(10, 3, 10, 3),
                Margin = new W.Thickness(i == 0 ? 0 : 2, 0, 0, 0),
            };
            W.Automation.AutomationProperties.SetName(t, $"{name ?? SetupSteps.Title(f.Mark, f.Label)}: {c.Label}");
            t.Click += (_, _) => ChooseFrom(t, f.Mark, c.Value);
            C.Grid.SetColumn(t, i);
            grid.Children.Add(t);
        }
        return grid;
    }

    // ---- a fact inside the building ------------------------------------------------------------------------------

    private void LineBody(C.StackPanel box, ChecklistLine l)
    {
        var actions = new C.WrapPanel { Margin = new W.Thickness(0, 4, 0, 0) };
        if (l.Key == SetupSteps.SleepingRoomsKey)
        {
            // the rooms ticked one by one in their own tab, each with why it is ticked (GOD-6)
            var tick = Button("Tick them", primary: false, "Opens the Sleeping rooms tab: every room, ticked where its name or a bed says sleeping");
            tick.Click += (_, _) => _do.Tab(RoomsTab);
            tick.Margin = new W.Thickness(0, 0, 8, 0);
            actions.Children.Add(tick);
        }
        if (l.Unset.Count > 0)
        {
            var select = Button($"Select {l.Unset.Count}", primary: false,
                                l.PerType ? "Selects every element of the types not set: set it once per type with Edit Type in Properties"
                                          : "Selects them in Revit: set them together in Properties");
            select.Click += (_, _) => _do.Select(l.Unset);
            select.Margin = new W.Thickness(0, 0, 8, 0);
            actions.Children.Add(select);
        }
        if (l.Suggestions.Count > 0)
        {
            var all = Button($"Accept {l.Suggestions.Count} {(l.Suggestions.Count == 1 ? "suggestion" : "suggestions")}", primary: false,
                             (SetupSteps.SuggestsLine(l) is { } what ? what + " " : "") + "Writes every suggestion as one undo step: Why? lists what each is based on");
            all.Click += (_, _) => _do.Accept(l.Suggestions);
            all.Margin = new W.Thickness(0, 0, 8, 0);
            actions.Children.Add(all);
        }
        if (actions.Children.Count > 0)
            box.Children.Add(actions);
        // the count and "Why?" at its end, on one line where it fits (every numbered step above the fold of a docked
        // pane): what Gordium suggests is on Accept's hover and first under Why?, with each suggestion's basis
        var whyKey = "why:" + l.Key;
        var count = Muted(SetupSteps.LineCount(l) + " ", top: 3, wrap: true);
        var why = new W.Documents.Hyperlink(new W.Documents.Run(_open.Contains(whyKey) ? "Hide why" : "Why?"));
        why.SetResourceReference(W.Documents.TextElement.ForegroundProperty, PanelTokens.Accent);
        why.Click += (_, _) => Toggle(whyKey);
        count.Inlines.Add(why);
        box.Children.Add(count);
        if (!_open.Contains(whyKey))
            return;
        var more = new C.StackPanel { Margin = new W.Thickness(0, 4, 0, 0) };
        more.Children.Add(Muted(l.WhyAsked, wrap: true));
        if (!l.Done)
            more.Children.Add(Muted(l.IfBlank, top: 3, wrap: true));
        if (SetupSteps.SuggestsLine(l) is { } suggests)
            more.Children.Add(Muted(suggests, top: 3, wrap: true));
        foreach (var sug in l.Suggestions)
            more.Children.Add(SuggestionRow(sug));
        foreach (var n in l.Notes)
            more.Children.Add(Muted(n, top: 3, wrap: true));
        box.Children.Add(more);
    }

    private void Toggle(string key)
    {
        if (!_open.Remove(key))
            _open.Add(key);
        _do.Redraw();
    }

    private W.UIElement SuggestionRow(Suggestion s)
    {
        var row = new C.DockPanel { Margin = new W.Thickness(0, 5, 0, 0) };
        var accept = Button("Accept", primary: false, $"Writes {s.Mark.Name} = {s.Words} on {s.Label} (one undo step)");
        accept.Padding = new W.Thickness(8, 1, 8, 1);
        accept.VerticalAlignment = W.VerticalAlignment.Top;
        C.DockPanel.SetDock(accept, C.Dock.Right);
        accept.Click += (_, _) => _do.Accept([s]);
        row.Children.Add(accept);
        var words = new C.StackPanel { Margin = new W.Thickness(0, 0, 6, 0) };
        words.Children.Add(Words($"{s.Label}: {s.Words}", Caption, semibold: true, wrap: true));
        words.Children.Add(Muted("Based on: " + s.Basis, wrap: true));
        row.Children.Add(words);
        return row;
    }

    // ---- the building checklist (plan A1) ---------------------------------------------------------------------

    /// <summary>The building checklist's card (BuildingChecklist): each "does the building have it?" line with its
    /// answers, the first few shown and the rest folded, then "None of the others", the architect's own statement for
    /// the lines left blank. Nothing is answered for them: a blank line stays blank.</summary>
    private void Checklist()
    {
        var items = BuildingChecklist.Items(_screen);
        if (items.Count == 0)
            return;
        var card = new C.StackPanel { Tag = ChecklistTag };
        card.Children.Add(Words(BuildingChecklist.Heading, Caption, semibold: true));
        card.Children.Add(Muted(BuildingChecklist.Intro, top: 2, wrap: true));
        // no counts held (none checked yet, Revit restarted, or the use or a core fact changed since): said, never a
        // card order that looks ranked (U7)
        if (BuildingChecklist.CountsLaterWords(_screen, items) is { } later)
        {
            var note = Muted(later, top: 2, wrap: true);
            note.Tag = ChecklistCountsLaterTag;
            card.Children.Add(note);
        }
        // what the model shows, taken only with this click (plan A2): each drawn line still blank, its suggestion
        var fromModel = ChecklistFromModel.Suggested(items, _draft);
        if (fromModel.Count > 0)
        {
            var use = Button(ChecklistFromModel.UseWords(fromModel.Count), primary: false,
                             "Answers Yes on each line the model draws one on (it says what it found). Nothing is saved until Save.");
            use.Tag = UseModelTag;
            use.HorizontalAlignment = W.HorizontalAlignment.Left;
            use.Margin = new W.Thickness(0, 6, 0, 0);
            use.Click += (_, _) => _do.UseModel(fromModel);
            card.Children.Add(use);
        }
        foreach (var i in items.Take(BuildingChecklist.Shown))
            card.Children.Add(ChecklistRow(i));
        if (items.Count > BuildingChecklist.Shown)
        {
            var rest = new C.StackPanel();
            foreach (var i in items.Skip(BuildingChecklist.Shown))
                rest.Children.Add(ChecklistRow(i));
            var more = items.Count - BuildingChecklist.Shown;
            var fold = new C.Expander
            {
                Header = Words($"{more} more", Body), IsExpanded = _open.Contains(ChecklistMoreKey), Content = rest,
                Margin = new W.Thickness(0, 6, 0, 0),
            };
            // drawn again on open or close: what "None of the others" covers, and its count, are the lines on screen
            fold.Expanded += (_, _) => { if (_open.Add(ChecklistMoreKey)) _do.Redraw(); };
            fold.Collapsed += (_, _) => { if (_open.Remove(ChecklistMoreKey)) _do.Redraw(); };
            card.Children.Add(fold);
        }
        // ticked while the statement still answers a line (its choices pending: unticking takes them back); with no
        // blank line on screen and none of its choices pending there is nothing for it to state. It covers only the
        // lines on screen: those folded under a closed "N more" are never stated unseen (Revit eval 2026-12-15)
        var foldOpen = _open.Contains(ChecklistMoreKey);
        // (a line the model shows one of, Basements on a floor below the way in, is never covered: U2)
        var blank = BuildingChecklist.Coverable(BuildingChecklist.OnScreen(items, foldOpen), _draft).Count;
        var folded = BuildingChecklist.Coverable(items, _draft).Count - blank;
        var stated = _draft.NoneOfTheOthersCount;
        if (blank > 0 || stated > 0)
        {
            var words = BuildingChecklist.NoneWords(stated > 0 ? stated : blank);
            var box = new C.CheckBox
            {
                IsChecked = stated > 0, Margin = new W.Thickness(0, 10, 0, 0), Tag = NoneOfTheOthersTag,
                Content = Words(BuildingChecklist.NoneOfTheOthers, Body, semibold: true), ToolTip = Tip(words),
            };
            W.Automation.AutomationProperties.SetName(box, BuildingChecklist.NoneOfTheOthers);
            W.Automation.AutomationProperties.SetHelpText(box, words);
            box.Click += (_, _) => _do.NoneOfTheOthers(box.IsChecked == true);
            card.Children.Add(box);
            var said = Muted(words, top: 2, wrap: true);
            said.Margin = new W.Thickness(20, 2, 0, 0);
            card.Children.Add(said);
            if (stated > 0 && blank > 0)
                card.Children.Add(Muted($"{blank} more blank since (shown or changed after the tick): untick and tick again to cover them too.", top: 2));
        }
        else if (folded == 0 && BuildingChecklist.Blank(items, _draft).Count == 0)
            card.Children.Add(Muted(BuildingChecklist.AllAnswered, top: 8));
        if (BuildingChecklist.DrawnLeftWords(items, _draft) is { } left)
        {
            var said = Muted(left, top: 4, wrap: true);
            said.Tag = DrawnLeftTag;
            card.Children.Add(said);
        }
        if (folded > 0)
            card.Children.Add(Muted(BuildingChecklist.FoldedBlankWords(folded, items.Count - BuildingChecklist.Shown), top: 4, wrap: true));
        Children.Add(Card(card, top: 18));
    }

    /// <summary>A checklist line: its title (the law on hover) and its answers; none chosen is blank.</summary>
    private W.UIElement ChecklistRow(ChecklistItem i)
    {
        var line = ChecklistLine(i);
        if (HintRow(i) is not { } hint)
            return line;
        var box = new C.StackPanel();
        box.Children.Add(line);
        box.Children.Add(hint);
        return box;
    }

    private W.UIElement ChecklistLine(ChecklistItem i)
    {
        var row = new C.DockPanel { Margin = new W.Thickness(0, 6, 0, 0), Tag = ChecklistRowTag };
        var control = Segmented(i.Field, i.Choices, i.Shown(_draft), stretch: false, name: i.Title);
        ((W.FrameworkElement)control).Margin = new W.Thickness(8, 0, 0, 0);
        C.DockPanel.SetDock(control, C.Dock.Right);
        row.Children.Add(control);
        // what its answer can settle, beside its answers (plan A3: the biggest first; C6: alone, and with which others)
        if (BuildingChecklist.RulesWords(i) is { } count)
        {
            var settles = Muted(count);
            settles.Margin = new W.Thickness(8, 0, 0, 0);
            settles.VerticalAlignment = W.VerticalAlignment.Center;
            settles.MaxWidth = 190;                       // "9 rules; 13 more with Shafts or floor openings" wraps
            settles.TextAlignment = W.TextAlignment.Right;
            settles.Tag = ChecklistRulesTag;
            C.DockPanel.SetDock(settles, C.Dock.Right);
            row.Children.Add(settles);
        }
        var words = Words(i.Title, Body, wrap: true);
        words.VerticalAlignment = W.VerticalAlignment.Center;
        words.ToolTip = Tip(i.Field.Law);
        if (i.Shows is { } shows)
        {
            // what the model shows of it (U2: a floor of rooms below the way in), said under the title
            var both = new C.StackPanel { VerticalAlignment = W.VerticalAlignment.Center };
            both.Children.Add(words);
            both.Children.Add(Muted(shows, top: 2, wrap: true));
            row.Children.Add(both);
        }
        else
            row.Children.Add(words);
        W.Automation.AutomationProperties.SetName(row, i.Title + (i.Blank(_draft) ? ", blank" : ""));
        if (i.Shows is not null)
            W.Automation.AutomationProperties.SetHelpText(row, i.Shows);
        return row;
    }

    /// <summary>What the model shows of a line (plan A2), under it: "Suggested Yes · 2 shafts or floor openings drawn: …", or
    /// "none found: …" with where it looked (words only, never an answer).</summary>
    private static W.UIElement? HintRow(ChecklistItem i)
    {
        if (i.Hint is not { } h)
            return null;
        var said = h.Drawn ? $"From the model: {i.Choices.FirstOrDefault(c => c.Value == h.Value)?.Label ?? h.Value} · {h.Words}" : h.Words;
        var t = Muted(said, top: 0, wrap: true);
        t.Tag = ChecklistHintTag;
        t.Margin = new W.Thickness(0, 0, 0, 2);
        return t;
    }

    internal const string ChecklistHintTag = "setup.checklist.hint";
    internal const string UseModelTag = "setup.checklist.use_model";
    internal const string DrawnLeftTag = "setup.checklist.drawn_left";

    /// <summary>The checklist card's tag, its lines' and its statement's (the renders find them by them).</summary>
    internal const string ChecklistTag = "setup.checklist";
    internal const string ChecklistRowTag = "setup.checklist.line";
    internal const string NoneOfTheOthersTag = "setup.checklist.none";
    internal const string ChecklistMoreKey = "checklist_more";
    internal const string ChecklistRulesTag = "setup.checklist.rules";
    internal const string ChecklistCountsLaterTag = "setup.checklist.counts_later";

    // ---- More facts (optional) -----------------------------------------------------------------------------------

    private void More()
    {
        // the facts that decide the code are in Code that governs, never twice
        var fields = SetupSteps.MoreFields(_screen).Where(f => !(_screen.Governing?.Deciding.Contains(f.Mark) ?? false)).ToList();
        var lines = SetupSteps.MoreLines(_screen);
        if (fields.Count == 0 && lines.Count == 0)
            return;
        var inside = new C.StackPanel { Margin = new W.Thickness(0, 4, 0, 0) };
        foreach (var group in fields.GroupBy(f => f.Group))
        {
            inside.Children.Add(Overline(group.Key.ToUpperInvariant(), top: 10));
            foreach (var f in group)
                inside.Children.Add(MoreField(f));
        }
        if (lines.Count > 0)
        {
            inside.Children.Add(Overline(SetupSteps.InModel, top: 10));
            foreach (var l in lines)
            {
                var box = new C.StackPanel { Margin = new W.Thickness(0, 6, 0, 0) };
                box.Children.Add(Words(l.Title, Body, semibold: true));
                LineBody(box, l);
                inside.Children.Add(box);
            }
        }
        var info = CauseCardsView.Link("Open Project Information", () => _do.ProjectInformation());
        info.Margin = new W.Thickness(0, 10, 0, 0);
        info.HorizontalAlignment = W.HorizontalAlignment.Left;
        inside.Children.Add(info);
        inside.Children.Add(Muted("Each answer is saved to Project Information when you click Save. Blank is fine: Gordium says what it couldn't decide.", top: 6, wrap: true));
        // one line folded (the calm Setup): what it holds on hover
        var head = Words(SetupSteps.MoreTitle, Body, semibold: true);
        head.ToolTip = Tip(SetupSteps.MoreSummary(_screen));
        var fold = new C.Expander { Header = head, IsExpanded = _open.Contains(MoreKey), Content = inside };
        W.Automation.AutomationProperties.SetHelpText(fold, SetupSteps.MoreSummary(_screen));     // review round 2 of PR B
        fold.Expanded += (_, _) => _open.Add(MoreKey);
        fold.Collapsed += (_, _) => _open.Remove(MoreKey);
        Children.Add(Card(fold, top: 18));
    }

    internal const string MoreKey = "more";

    /// <summary>The facts that settle only results of topics turned off (SetupSteps.OffTopicFields), folded apart under
    /// "N more for topics that are off" (docs/decisions/2026-12-04_check_first_topics.md): never dropped, answered as
    /// any other; left blank, their results stay Needs review.</summary>
    private void OffTopicFacts()
    {
        var fields = SetupSteps.OffTopicFields(_screen);
        if (fields.Count == 0)
            return;
        var inside = new C.StackPanel { Margin = new W.Thickness(0, 4, 0, 0) };
        inside.Children.Add(Muted(ProjectQuestions.OffBlank, top: 2, wrap: true));
        foreach (var f in fields)
            inside.Children.Add(MoreField(f));
        var head = Words(ProjectQuestions.OffWords(fields.Count), Body, semibold: true);
        head.ToolTip = Tip("Facts only the topics you haven't ticked use. " + ProjectQuestions.OffBlank);
        var offWords = "Facts only the topics you haven't ticked use. " + ProjectQuestions.OffBlank;
        var fold = new C.Expander { Header = head, IsExpanded = _open.Contains(OffTopicKey), Content = inside, Tag = OffTopicTag };
        W.Automation.AutomationProperties.SetHelpText(fold, offWords);                            // review round 2 of PR B
        fold.Expanded += (_, _) => _open.Add(OffTopicKey);
        fold.Collapsed += (_, _) => _open.Remove(OffTopicKey);
        Children.Add(Card(fold, top: 12));
    }

    internal const string OffTopicKey = "offtopic";

    /// <summary>The fold's tag (the renders find it by it).</summary>
    internal const string OffTopicTag = "setup.off_topic";

    /// <summary>An optional fact on one line where it fits (a question and its Yes / No), else its label over its control.</summary>
    private W.UIElement MoreField(SetupField f)
    {
        var chosen = _draft.Chosen(f.Mark);
        var shown = chosen ?? f.CurrentChoice?.Value ?? f.Current;
        var box = new C.StackPanel { Margin = new W.Thickness(0, 6, 0, 0) };
        var label = SetupSteps.Question(f) ?? f.Label;
        if (f.Kind is FieldKind.YesNo or FieldKind.Number or FieldKind.Feet)
        {
            var row = new C.DockPanel();
            var control = f.Kind == FieldKind.YesNo ? Segmented(f, f.Choices, shown, stretch: false) : Control(f, shown, chosen);
            if (control is C.TextBox box1)
            {
                box1.Width = 70;
                box1.Margin = new W.Thickness(0);
                box1.VerticalAlignment = W.VerticalAlignment.Center;
            }
            ((W.FrameworkElement)control).Margin = new W.Thickness(8, 0, 0, 0);
            C.DockPanel.SetDock(control, C.Dock.Right);
            row.Children.Add(control);
            var words = Words(label, Body, wrap: true);
            words.VerticalAlignment = W.VerticalAlignment.Center;
            words.ToolTip = Tip(f.Law);
            row.Children.Add(words);
            box.Children.Add(row);
        }
        else
        {
            var words = Words(label, Body, wrap: true);
            words.ToolTip = Tip(f.Law);
            box.Children.Add(words);
            box.Children.Add(Control(f, shown, chosen));
        }
        if (f.Problem is not null && (chosen is null || !_draft.Changes(f)))
            box.Children.Add(Ink(Words(f.Problem, Caption, wrap: true, top: 2), PanelTokens.StatusReview));
        return box;
    }

    // ---- the footer: one primary action -------------------------------------------------------------------------

    /// <summary>The Save button's tag (the renders measure it).</summary>
    internal const string SaveTag = "setup.save";

    /// <summary>"Check zoning only"'s tag.</summary>
    internal const string ZoningOnlyTag = "setup.zoning_only";

    /// <summary>The footer's tag (the renders measure it).</summary>
    internal const string FootTag = "setup.foot";

    private C.Button? _save;
    private C.TextBlock? _footWords;
    private W.FrameworkElement? _undo;
    private C.TextBlock? _headline;
    private C.TextBlock? _count;
    private C.Border? _bar;
    private readonly List<StepParts> _stepParts = [];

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

    /// <summary>The Undo changes link's tag (the renders find it by it).</summary>
    internal const string UndoTag = "setup.undo";
    private W.FrameworkElement? _zoningOnly;

    /// <summary>The form's one action, for the pane to pin at its foot (never scrolled away): Save and check (greyed
    /// until the five facts are set), Check zoning only, Undo changes, and one line on what Save writes.</summary>
    internal C.Border Footer { get; private set; } = new();

    private C.Border MakeFooter()
    {
        var p = new C.StackPanel();
        var line = new C.WrapPanel();                           // the links under Save in a narrow pane
        var save = Button(PaneWords.SaveAndCheck(0), primary: true, SaveTip);
        _save = save;
        save.Click += (_, _) => _do.Save();
        // a slim button (GOD-6: "a lot smaller in vertical size"): the foot keeps more of the form in view
        save.Padding = new W.Thickness(10, 0, 10, 1);
        save.Margin = new W.Thickness(0, 0, 12, 2);
        save.Tag = SaveTag;
        line.Children.Add(save);
        // Ben's decision 1 of 2026-12-06: the five facts before checking ("Check without them" is gone); "Check zoning
        // only" while only the district is known: always made, shown as what is typed allows (SaveWords, run below and on
        // each keystroke; review round 2 of the eval fixes: made only when offered as drawn, it never came for a box emptied
        // after all five were chosen)
        {
            var zoning = CauseCardsView.Link(PaneWords.CheckZoningOnly, () => _do.ZoningOnly());
            zoning.ToolTip = "Checks with what is set now and shows Zoning alone, every other topic off (a fail anywhere still shows); the rules a blank fact decides need review, never a pass";
            zoning.VerticalAlignment = W.VerticalAlignment.Center;
            zoning.Margin = new W.Thickness(0, 0, 12, 2);
            zoning.Tag = ZoningOnlyTag;
            line.Children.Add(zoning);
            _zoningOnly = zoning;
        }
        // always made, shown while anything is chosen and not saved (SaveWords: typing brings it, an emptied box takes it)
        {
            var undo = CauseCardsView.Link("Undo changes", () => _do.Discard());
            undo.ToolTip = "Forget the choices not saved: the fields show what Project Information holds";
            undo.VerticalAlignment = W.VerticalAlignment.Center;
            undo.Margin = new W.Thickness(0, 0, 0, 2);
            undo.Tag = UndoTag;
            line.Children.Add(undo);
            _undo = undo;
        }
        p.Children.Add(line);
        // the calm Setup: one button, its sentence (what Save writes, what the check waits for) on its hover, and said
        // under it only when something blocks the check (a fact missing, an edition Gordium doesn't cover)
        _footWords = Muted("", top: 0, wrap: true);
        p.Children.Add(_footWords);
        SaveWords();
        var foot = new C.Border { Child = p, BorderThickness = new W.Thickness(0, 1, 0, 0), Padding = new W.Thickness(12, 6, 12, 6), Tag = FootTag };
        foot.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgSurface);
        foot.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.Line);
        return foot;
    }

    private static readonly string SaveTip =
        $"Writes what you chose to Project Information as one undo step ({SetupWrites.FactsTransaction}), then checks";

    private int Changes() => PaneWords.Unsaved(_screen, _draft);      // the footer's count too

    /// <summary>The Save button's words and whether it can be clicked, from the draft now (a box typed in updates it
    /// without the form being drawn again, so the click on Save is never lost to a redraw).</summary>
    private void SaveWords()
    {
        if (_save is null)
            return;
        var changes = Changes();
        // the check starts only with the five facts (decision 1), and never on an edition Gordium doesn't cover
        // with what was typed since the form was drawn, as the footer under it counts (eval of the UX stack)
        var start = SetupSteps.CanStart(_screen, _draft);
        // the steps as typed: their circles, "Set", the count, its bar and the headline follow every keystroke, as Start
        // does (eval of the UX stack: "4 of 5 set" and an open circle stood beside a typed fact and an enabled Start)
        var live = SetupSteps.Of(_screen, _draft);
        foreach (var part in _stepParts)
        {
            if (live.FirstOrDefault(s => s.Key == part.Key) is not { } now || now.Done == part.Done)
                continue;
            part.Done = now.Done;
            part.Slot.Child = Circle(part.Number, now.Done);
            part.Set.Visibility = now.Done ? W.Visibility.Visible : W.Visibility.Collapsed;
            W.Automation.AutomationProperties.SetName(part.Row, $"Step {part.Number}: {part.Title}{(now.Done ? ", set" : "")}");
        }
        if (_count is not null && live.Count > 0)
            _count.Text = SetupSteps.Progress(live);
        if (_bar is not null && live.Count > 0)
            _bar.Child = ProgressBar(live.Count(s => s.Done), live.Count);
        if (_headline is not null)
            _headline.Text = _screen.Edition.Blocked ? _screen.Headline : SetupSteps.Headline(live, _screen.FactCount);
        if (_undo is not null)
            _undo.Visibility = PaneWords.AnyUnsaved(_screen, _draft) ? W.Visibility.Visible : W.Visibility.Collapsed;
        // waiting, Start says what for, never a greyed "Save 2 and check" (eval of the UX stack)
        _save.Content = !start ? PaneWords.StartWaits(live.Count(s => !s.Done), _screen.Edition.Blocked)
            : changes > 0 ? PaneWords.SaveAndCheck(changes) : "Start check";
        W.Automation.AutomationProperties.SetName(_save, (string)_save.Content);
        _save.IsEnabled = start;
        // the zoning-only link as Start: gone once the last fact is typed, back if one is emptied (review rounds 1 and 2
        // of the eval fixes: both showed at once until the form was drawn again; a link not offered as drawn never came)
        if (_zoningOnly is not null)
            _zoningOnly.Visibility = SetupSteps.ZoningOnly(_screen, _draft) ? W.Visibility.Visible : W.Visibility.Collapsed;
        if (_footWords is not null)
        {
            var said = PaneWords.FactsFooter(_screen, _draft);
            _footWords.Text = said;
            _footWords.Visibility = start ? W.Visibility.Collapsed : W.Visibility.Visible;
            // ready, the sentence already says what Save writes and that it checks; waiting, it says why, then what Save does
            // (review round 1 of PR B: "then checks" was said twice, and the tooltip didn't wrap)
            _save.ToolTip = Tip(start ? said : said + "\n\n" + SaveTip);
        }
    }

    // ---- small pieces --------------------------------------------------------------------------------------------

    private static C.Border Card(W.UIElement content, double top)
    {
        var b = new C.Border
        {
            Child = content, BorderThickness = new W.Thickness(1), CornerRadius = new W.CornerRadius(6),
            Padding = new W.Thickness(12, 8, 12, 10), Margin = new W.Thickness(0, top, 0, 0),
        };
        b.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgSurface);
        b.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.Line);
        return b;
    }

    private static C.TextBlock Tip(string words) => new() { Text = words, TextWrapping = W.TextWrapping.Wrap, MaxWidth = 360 };

    private static C.Button Button(string words, bool primary, string tip)
    {
        var b = new C.Button { Content = words, Padding = new W.Thickness(10, 2, 10, 2), ToolTip = tip, Margin = new W.Thickness(0, 2, 0, 2) };
        if (primary)
            b.SetResourceReference(StyleProperty, "button.primary");
        W.Automation.AutomationProperties.SetName(b, words);
        return b;
    }

    private static C.TextBlock Words(string text, string token, bool semibold = false, bool wrap = false, double top = 0)
    {
        var t = EntryView.Typed(new C.TextBlock { Text = text, Margin = new W.Thickness(0, top, 0, 0) }, token);
        if (semibold)
            t.FontWeight = W.FontWeights.SemiBold;
        if (wrap)
            t.TextWrapping = W.TextWrapping.Wrap;
        return t;
    }

    private static C.TextBlock Ink(C.TextBlock t, string token) => EntryView.Ink(t, token);

    private static C.TextBlock Muted(string text, double top = 0, double bottom = 0, bool wrap = true)
    {
        var t = EntryView.Muted(text, top, bottom);
        t.TextWrapping = wrap ? W.TextWrapping.Wrap : W.TextWrapping.NoWrap;
        return t;
    }

    private static C.TextBlock Overline(string text, double top)
    {
        var t = Ink(Words(text, "type.overline", top: top), PanelTokens.TextMuted);
        t.Margin = new W.Thickness(0, top, 0, 2);
        return t;
    }

    private static C.DockPanel WithGlyph(PanelStatus status, W.UIElement words, double size)
    {
        var glyph = PanelLook.Glyph(status, size);
        glyph.Margin = new W.Thickness(0, 1, 6, 0);
        glyph.VerticalAlignment = W.VerticalAlignment.Top;
        var line = new C.DockPanel { LastChildFill = true };
        C.DockPanel.SetDock(glyph, C.Dock.Left);
        line.Children.Add(glyph);
        line.Children.Add(words);
        return line;
    }

    private static C.Border Banner(PanelStatus status, string fill, string outline, W.UIElement words, double bottom, double top = 0)
    {
        var b = new C.Border
        {
            Child = WithGlyph(status, words, 16), BorderThickness = new W.Thickness(1), CornerRadius = new W.CornerRadius(4),
            Padding = new W.Thickness(8, 5, 8, 5), Margin = new W.Thickness(0, top, 0, bottom),
        };
        b.SetResourceReference(C.Border.BackgroundProperty, fill);
        b.SetResourceReference(C.Border.BorderBrushProperty, outline);
        return b;
    }
}
