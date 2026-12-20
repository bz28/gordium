using Gordium.Revit.Reading;
using Gordium.Worker;
using static Gordium.Revit.Addin.SetupControls;
using static Gordium.Revit.Addin.SetupView;
using W = System.Windows;
using C = System.Windows.Controls;
using M = System.Windows.Media;
using S = System.Windows.Shapes;

namespace Gordium.Revit.Addin;

/// <summary>
/// Step 3, Rooms &amp; openings, "Check what Gordium read from the model" (Linear GOD-21; Ben's redesign of 2026-12-19).
/// NEEDS YOU: one card per item not done (the sleeping rooms while any room is left blank, each in-model mark line that
/// isn't Done), with Review where it has suggestions (inline: Accept all, Select in model, each suggestion's Accept, its
/// Why) or Show (selects what isn't set). SET FROM THE MODEL: each done item a ✓ line that opens; the sleeping rooms'
/// opens to the rooms by level, each ticked where SleepingRooms ticks it, and the statement that the others aren't
/// sleeping rooms. Done is the lines' own rule (ChecklistLine.Done; the rooms: SleepingRooms.LeftBlank), unchanged. Nothing
/// a suggestion proposes is written until Accept; the ticks are the draft's until the last screen saves (SleepingRooms.Writes:
/// a No only where the architect says so). A blank says needs review in the results, never pass.
/// </summary>
internal sealed class RoomsStep : ISetupStep
{
    private readonly SetupControls _c;
    private readonly SetupScreen _screen;
    private readonly SetupDraft _draft;
    private readonly SetupHandlers _do;
    private readonly HashSet<string> _open;
    private readonly C.DockPanel _body = new() { LastChildFill = true };
    private readonly C.StackPanel _list = new();
    private bool _drawn;

    internal RoomsStep(SetupControls controls)
    {
        _c = controls;
        _screen = controls.Screen;
        _draft = controls.Draft;
        _do = controls.Do;
        _open = controls.Open;
    }

    /// <summary>The tags the renders find the parts by.</summary>
    internal const string RoomTag = "setup.rooms_room";
    internal const string LevelTag = "setup.rooms_level";
    internal const string CountTag = "setup.rooms_count";
    internal const string ChipTag = "setup.rooms_chip";
    internal const string MarkTag = "setup.rooms_mark";
    internal const string MarkWhyTag = "setup.rooms_mark_why";
    internal const string AcceptAllTag = "setup.rooms_accept_all";

    /// <summary>One room row's height, as the design gives it (28 px).</summary>
    internal const double RowHeight = 28;

    public string Name => SetupPages.Name(SetupPage.Rooms);

    public string Question => SetupPages.Question(SetupPage.Rooms);

    public string SummaryLine => SetupSummary.RoomsLine(_screen);

    public bool NeedsConfirm => false;

    W.UIElement ISetupStep.Body()
    {
        if (!_drawn)
        {
            _drawn = true;
            RoomsPage();
        }
        return _body;
    }

    private C.UIElementCollection Children => _list.Children;

    /// <summary>The tags of the new screen's parts (GOD-21's step 3 redesign, Ben 2026-12-19).</summary>
    internal const string NeedsTag = "setup.rooms_needs";
    internal const string SetTag = "setup.rooms_set";
    internal const string ReviewTag = "setup.rooms_review";
    internal const string ShowTag = "setup.rooms_show";
    internal const string BlankNoteTag = "setup.rooms_blank_note";
    internal const string MoreSetTag = "setup.rooms_more_set";
    internal const string SelectedTag = "setup.rooms_selected";
    internal const string SavedTag = "setup.rooms_saved";

    /// <summary>The last "Selected N" line drawn under a card (one at a time).</summary>
    private C.TextBlock? _selected;

    /// <summary>The open set's keys: an item opened (its Review, or a set line's ›), and the set lines past the first two.</summary>
    internal static string OpenKey(string key) => "rooms.open:" + key;
    internal const string MoreSetKey = "rooms.more_set";

    /// <summary>One item of the screen: the sleeping rooms or a mark's line, done or not by the same rule as before
    /// (a line's Done; the rooms: none left blank after Save).</summary>
    private sealed record Item(string Key, string Name, string Tip, bool Done, string Status, ChecklistLine? Line);

    /// <summary>"Check what Gordium read from the model": NEEDS YOU, one card per item not done (Review where it has
    /// suggestions, else Show); SET FROM THE MODEL, each done item a ✓ line that opens (› ), the first two shown and the
    /// rest as "N more, all set"; then the line that a blank never passes. Nothing is written here but by Accept, a
    /// room's tick and the statement (as before).</summary>
    private void RoomsPage()
    {
        // every room on this step is noted as seen (SetupFlow.SeenRooms): Save writes a room's pre-tick (Yes, the
        // stricter answer) or the architect's own choice, never a No unseen
        _draft.SeeRooms(_screen.Rooms);
        var items = new List<Item>
        {
            // no room drawn: the card says to place them (review round 1: the words were behind a Review never offered)
            new(RoomsMarks.SleepingKey, "Sleeping rooms", "Gordium: Sleeping room. " + SleepingRooms.TabSaveLine,
                RoomsMarks.SleepingDone(_screen.Rooms, _draft),
                _screen.Rooms.Count == 0 ? RoomsMarks.NoRooms(_screen.Noun) : RoomsMarks.SleepingLine(_screen.Rooms, _draft), null),
        };
        items.AddRange(RoomsMarks.Marks(_screen).Select(l => new Item(l.Key, RoomsMarks.PlainName(l), $"Gordium: {l.Mark.Name} ({l.Title}). {l.WhyAsked}",
                                                                      l.Done, l.Done ? RoomsMarks.DoneLine(l) : RoomsMarks.NeedsLine(l), l)));
        var needs = items.Where(i => !i.Done).ToList();
        var done = items.Where(i => i.Done).ToList();
        Children.Add(Muted(RoomsMarks.SubLine(needs.Count, done.Count), top: 0));
        if (needs.Count > 0)
        {
            Children.Add(Ink(Overline(RoomsMarks.NeedsHeading(needs.Count), top: 14), PanelTokens.TreeNeedsInk));
            foreach (var i in needs)
                Card(i);
        }
        if (done.Count > 0)
        {
            Children.Add(Ink(Overline(RoomsMarks.SetHeading, top: 16), PanelTokens.TextMuted));
            var showAll = done.Count <= 3 || _open.Contains(MoreSetKey);
            foreach (var i in showAll ? done : done.Take(2))
                SetLine(i);
            if (!showAll)
            {
                var rest = done.Skip(2).ToList();
                var more = SetRow($"{rest.Count} more, all set", string.Join(" · ", rest.Select(r => r.Name)), false, () => _c.Toggle(MoreSetKey));
                more.Tag = MoreSetTag;
                Children.Add(more);
            }
        }
        var note = Muted(RoomsMarks.BlankNote, top: 16, wrap: true);
        note.Tag = BlankNoteTag;
        Children.Add(note);
        _body.Children.Add(_list);
    }

    /// <summary>A needs-you card: amber dot, plain name (the mark's own on hover), one status line, one button.</summary>
    private void Card(Item i)
    {
        var open = _open.Contains(OpenKey(i.Key));
        var l = i.Line;
        // the rooms' list, or a line with suggestions, is reviewed here; any other line's unset elements are selected
        var reviews = l is null ? _screen.Rooms.Count > 0 : l.Suggestions.Count > 0;
        var card = new C.DockPanel { LastChildFill = true, Tag = NeedsTag };
        var button = reviews ? Button(open ? "Close" : "Review", primary: !open, open ? "Close the review" : "Look over what Gordium suggests, and accept it")
                             : Button("Show", primary: false, l is null || l.Unset.Count == 0 ? "Nothing to select"
                                 : l.PerType ? $"Selects every element of the types not set ({l.Unset.Count}): set it once per type with Edit Type in Properties"
                                 : $"Selects the {l.Unset.Count} not set in Revit: set them together in Properties");
        button.Tag = reviews ? ReviewTag : ShowTag;
        button.VerticalAlignment = W.VerticalAlignment.Center;
        if (reviews)
            button.Click += (_, _) => _c.Toggle(OpenKey(i.Key));
        else if (l is { Unset.Count: > 0 })
            button.Click += (_, _) =>
            {
                // said under the card, never at the pane's top (Ben's walkthrough, 2026-12-19)
                // the line written once Revit has selected them, with the count it found (review round 2)
                _do.SelectHere(l.Unset, n =>
                {
                    if (_selected is { } old)
                        (old.Parent as C.Panel)?.Children.Remove(old);
                    var said = Muted(RoomsMarks.SelectedLine(l, n), top: 2, wrap: true);
                    said.Tag = SelectedTag;
                    said.ToolTip = Tip(SetupSteps.SelectedWords(n, opened: false));
                    (button.Parent as C.DockPanel)?.Children.OfType<C.StackPanel>().LastOrDefault()?.Children.Add(said);
                    _selected = said;
                });
            };
        else
            button.IsEnabled = false;
        C.DockPanel.SetDock(button, C.Dock.Right);
        card.Children.Add(button);
        var dot = new S.Ellipse { Width = 8, Height = 8, Margin = new W.Thickness(0, 0, 10, 0), VerticalAlignment = W.VerticalAlignment.Center };
        dot.SetResourceReference(S.Shape.FillProperty, PanelTokens.TreeNeeds);          // the tree's Needs you amber
        C.DockPanel.SetDock(dot, C.Dock.Left);
        card.Children.Add(dot);
        var words = new C.StackPanel { Margin = new W.Thickness(0, 0, 8, 0) };
        var name = Words(i.Name, Body, semibold: true, wrap: true);
        name.ToolTip = Tip(i.Tip + (l is { Notes.Count: > 0 } && !reviews ? Environment.NewLine + string.Join(Environment.NewLine, l.Notes) : ""));
        words.Children.Add(name);
        words.Children.Add(Muted(i.Status, top: 0, wrap: true));
        card.Children.Add(words);
        var box = new C.Border { Child = card, CornerRadius = new W.CornerRadius(6), Padding = new W.Thickness(12, 10, 12, 10), Margin = new W.Thickness(0, 4, 0, 0) };
        box.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgHover);
        Children.Add(box);
        if (open && reviews)
            Children.Add(l is null ? RoomsInside() : Review(l));
    }

    /// <summary>A line's Review, inline: what it is and that nothing is saved until accepted, Accept all and Select in
    /// model, each suggestion with its basis and its own Accept, the line's notes (its Why fold: WhyLine/WhyBody), and
    /// that one with no suggestion stays needs review.</summary>
    private W.UIElement Review(ChecklistLine l)
    {
        var inside = new C.StackPanel { Margin = new W.Thickness(18, 4, 0, 8), Tag = MarkWhyTag };
        inside.Children.Add(Muted(l.WhyAsked + " " + RoomsMarks.NothingSaved, top: 0, wrap: true));
        var buttons = new C.WrapPanel { Margin = new W.Thickness(0, 6, 0, 2) };
        var all = Button(RoomsMarks.AcceptAll(l.Suggestions.Count), primary: true,
                         (SetupSteps.SuggestsLine(l) is { } what ? what + " " : "") + "Writes every suggestion listed here as one undo step.");
        all.Tag = AcceptAllTag;
        all.Margin = new W.Thickness(0, 0, 8, 0);
        all.Click += (_, _) => _do.Accept(l.Suggestions);
        buttons.Children.Add(all);
        if (l.Unset.Count > 0)
        {
            var select = Button("Select in model", primary: false, $"Selects the {l.Unset.Count} not set in Revit");
            select.Click += (_, _) => _do.Select(l.Unset);
            buttons.Children.Add(select);
        }
        inside.Children.Add(buttons);
        foreach (var sug in l.Suggestions)
            inside.Children.Add(_c.SuggestionRow(sug));
        foreach (var n in l.Notes)
            inside.Children.Add(Muted(n, top: 3, wrap: true));
        // what a blank leaves (the Why fold's words; each suggestion's caveats are in its basis above: never listed twice)
        if (!l.Done)
            inside.Children.Add(Muted(l.IfBlank, top: 6, wrap: true));
        inside.Children.Add(Ink(Words(RoomsMarks.NoSuggestionNote, Caption, wrap: true, top: 6), PanelTokens.StatusReview));
        return inside;
    }

    /// <summary>A done line: ✓, the plain name and its short count, › to open it (the rooms' list, or the line's Why).</summary>
    private void SetLine(Item i)
    {
        var open = _open.Contains(OpenKey(i.Key));
        var head = SetRow(i.Name, i.Status, open, () => _c.Toggle(OpenKey(i.Key)));
        head.Tag = SetTag;
        head.ToolTip = Tip(i.Tip);
        W.Automation.AutomationProperties.SetName(head, $"{i.Name}: {i.Status}");
        Children.Add(head);
        if (!open)
            return;
        // the values saved on its elements as tags, and one Select in model (Ben, 2026-12-19); why the law needs it is the
        // name's hover. The sleeping rooms' line is the checklist's own (its saved Yes and No), its rooms' ticks under it.
        var line = i.Line ?? _screen.Lines.FirstOrDefault(x => x.Key == SetupSteps.SleepingRoomsKey);
        if (line is not null)
            Children.Add(Saved(line));
        if (i.Line is null)
            Children.Add(RoomsInside());
    }

    /// <summary>A set line opened: its saved values as small tags (only what the marks hold: a blank is never counted),
    /// then Select in model, which selects the elements holding them and says so under it.</summary>
    private W.UIElement Saved(ChecklistLine l)
    {
        var inside = new C.StackPanel { Margin = new W.Thickness(42, 2, 12, 6), Tag = SavedTag };
        var tags = new C.WrapPanel();
        foreach (var v in l.Saved)
        {
            var tag = new C.Border { CornerRadius = new W.CornerRadius(10), Padding = new W.Thickness(9, 2, 9, 2), Margin = new W.Thickness(0, 0, 6, 6),
                                     Child = Words(RoomsMarks.SavedTag(v), Caption) };
            tag.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgSelected);
            tags.Children.Add(tag);
        }
        inside.Children.Add(tags);
        if (l.SavedIds.Count > 0)
        {
            var select = Button("Select in model", primary: false, $"Selects the {l.SavedIds.Count} holding these values in Revit");
            select.HorizontalAlignment = W.HorizontalAlignment.Left;
            select.Click += (_, _) =>
            {
                // already set: the line says what was selected, never to set them (review round 2)
                _do.SelectHere(l.SavedIds, n =>
                {
                    if (_selected is { } old)
                        (old.Parent as C.Panel)?.Children.Remove(old);
                    var said = Muted(RoomsMarks.SelectedSavedLine(l, n), top: 2, wrap: true);
                    said.Tag = SelectedTag;
                    inside.Children.Add(said);
                    _selected = said;
                });
            };
            inside.Children.Add(select);
        }
        return inside;
    }

    /// <summary>One row of SET FROM THE MODEL, on the cards' grid (Ben's walkthrough, 2026-12-19: the rows sat centred
    /// and indented apart): a muted ● at the left edge, the name over its count, › at the right edge; the whole row a button.</summary>
    private static C.Button SetRow(string name, string count, bool open, Action click)
    {
        var row = new C.DockPanel { LastChildFill = true };
        var chevron = Muted(open ? "⌄" : "›", top: 0);
        chevron.VerticalAlignment = W.VerticalAlignment.Center;
        C.DockPanel.SetDock(chevron, C.Dock.Right);
        row.Children.Add(chevron);
        var tick = Ink(Words("●", Body, semibold: true), PanelTokens.TextMuted);   // never ✓ or green: a measured pass's alone
        tick.Width = 18;
        tick.VerticalAlignment = W.VerticalAlignment.Top;
        C.DockPanel.SetDock(tick, C.Dock.Left);
        row.Children.Add(tick);
        var words = new C.StackPanel { Margin = new W.Thickness(0, 0, 8, 0) };
        words.Children.Add(Words(name, Body, wrap: true));
        words.Children.Add(Muted(count, top: 0, wrap: true));
        row.Children.Add(words);
        // a bare template: the row fills the pane's width and lines up with the cards above (padding as theirs)
        var face = new W.FrameworkElementFactory(typeof(C.Border));
        face.SetValue(C.Border.BackgroundProperty, M.Brushes.Transparent);
        face.SetValue(C.Border.PaddingProperty, new W.Thickness(12, 8, 12, 8));
        face.AppendChild(new W.FrameworkElementFactory(typeof(C.ContentPresenter)));
        var button = new C.Button
        {
            Content = row, Template = new C.ControlTemplate(typeof(C.Button)) { VisualTree = face },
            HorizontalAlignment = W.HorizontalAlignment.Stretch, HorizontalContentAlignment = W.HorizontalAlignment.Stretch,
            Cursor = System.Windows.Input.Cursors.Hand, Margin = new W.Thickness(0, 2, 0, 0),
        };
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>The rooms by level, each ticked as SleepingRooms ticks it, and the statement that the others aren't
    /// sleeping rooms: inside the sleeping rooms' Review or ›.</summary>
    private W.UIElement RoomsInside()
    {
        var inside = new C.StackPanel { Margin = new W.Thickness(4, 4, 0, 8) };
        if (_screen.Rooms.Count == 0)
        {
            inside.Children.Add(Muted(RoomsMarks.NoRooms(_screen.Noun), top: 0, wrap: true));
            return inside;
        }
        var count = Words(RoomsMarks.Count(_screen.Rooms), Caption, wrap: true);
        count.Tag = CountTag;
        count.ToolTip = Tip(SleepingRooms.TabSaveLine);
        inside.Children.Add(count);
        foreach (var level in RoomsMarks.Levels(_screen.Rooms))
        {
            var head = Overline(level.Level.ToUpperInvariant(), top: 10);
            head.Tag = LevelTag;
            inside.Children.Add(head);
            foreach (var r in level.Rooms)
                inside.Children.Add(Room(r));
        }
        foreach (var e in Others())
            inside.Children.Add(e);
        return inside;
    }

    /// <summary>One room, 28 px: tick, name, area, its chip; a click on the name selects it in Revit; why it is ticked
    /// or not on hover (never a silent guess).</summary>
    private W.UIElement Room(SleepingRoomRow r)
    {
        var row = new C.DockPanel { Height = RowHeight, LastChildFill = true, Tag = RoomTag, ToolTip = Tip(r.Why) };
        W.Automation.AutomationProperties.SetName(row, r.Name);
        W.Automation.AutomationProperties.SetHelpText(row, r.Why);
        var tick = new C.CheckBox { IsChecked = r.Ticked, VerticalAlignment = W.VerticalAlignment.Center, Margin = new W.Thickness(0, 0, 8, 0) };
        W.Automation.AutomationProperties.SetName(tick, $"{r.Name}: sleeping room");
        tick.Click += (_, _) => _do.TickRoom(r.Id, tick.IsChecked == true);
        C.DockPanel.SetDock(tick, C.Dock.Left);
        row.Children.Add(tick);
        if (RoomsMarks.Chip(r) is { } chip)
        {
            var c = SetupFrame.Chip(chip);         // the frame's one chip style (GOD-21)
            c.Tag = ChipTag;                        // a room's chip, found apart from the facts' sources
            C.DockPanel.SetDock(c, C.Dock.Right);
            row.Children.Add(c);
        }
        if (RoomsMarks.AreaWords(r) is { } area)
        {
            var a = Muted(area, wrap: false);
            a.VerticalAlignment = W.VerticalAlignment.Center;
            a.Margin = new W.Thickness(6, 0, 0, 0);
            C.DockPanel.SetDock(a, C.Dock.Right);
            row.Children.Add(a);
        }
        var name = Words(r.Name, Body, semibold: r.Ticked);
        name.TextTrimming = W.TextTrimming.CharacterEllipsis;
        name.VerticalAlignment = W.VerticalAlignment.Center;
        name.Cursor = System.Windows.Input.Cursors.Hand;
        name.MouseLeftButtonUp += (_, _) => _do.Select([r.Id]);        // the room selected in Revit
        row.Children.Add(name);
        return row;
    }

    /// <summary>The architect's own statement that the rooms not ticked are not sleeping rooms: only with it is an
    /// unticked room written No (SleepingRooms.Uncovered); without it, an unticked room stays blank and egress waits on
    /// it. Ticked, it covers exactly the rooms unticked when the architect ticks it.</summary>
    private List<W.UIElement> Others()
    {
        var add = new List<W.UIElement>();
        var uncovered = SleepingRooms.Uncovered(_screen.Rooms, _draft).Count;
        var covered = SleepingRooms.Covered(_screen.Rooms, _draft).Count;
        if (uncovered > 0 || covered > 0)
        {
            var n = covered > 0 ? covered : uncovered;
            var state = new C.CheckBox
            {
                IsChecked = covered > 0, Margin = new W.Thickness(0, 12, 0, 0), Tag = OthersTag,
                Content = Words(SleepingRooms.OthersWords(n), Body, wrap: true),
            };
            W.Automation.AutomationProperties.SetName(state, SleepingRooms.OthersWords(n));
            // the statement writes No for every room it covers: drawn only with every room listed above it, no level
            // folded (review round 1 of GOD-21 PR 2: a "Den" used for sleeping, folded away, would skip its egress)
            state.Click += (_, _) => _do.OthersNotSleeping(state.IsChecked == true);
            add.Add(state);
            if (SleepingRooms.LeftOutWords(_screen.Rooms, _draft) is { } leftOut)     // the rooms its count leaves out, named
                add.Add(Muted(leftOut, top: 2));
            if (covered > 0 && uncovered > 0)
                add.Add(Muted($"Not covered (drawn, renamed or changed since): {PaneWords.And(SleepingRooms.Uncovered(_screen.Rooms, _draft).Select(r => r.Name).ToList())}. Untick and tick again to cover them too.", top: 2));
        }
        if (SleepingRooms.LeftBlank(_screen.Rooms, _draft) is { Count: > 0 } blank)
            add.Add(Ink(Words($"Left blank after Save: {PaneWords.And(blank.Select(r => r.Name).ToList())}. Egress waits on them. To mark one not a sleeping room, tick it and untick it.", Caption, wrap: true, top: 4),
                             PanelTokens.StatusReview));
        return add;
    }
}
