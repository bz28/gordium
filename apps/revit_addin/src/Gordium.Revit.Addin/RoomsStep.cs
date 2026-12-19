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
/// Every per-room Yes / No line (Sleeping rooms, Locked rooms, Rooms you pass through) is drawn as tick boxes by level
/// (GOD-21 idea 2, TickBoxes): a tick is Yes, an unticked box with "No" beside it is No, an unticked box alone is not
/// answered, never written or read as No.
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
            Children.Add(Ink(Overline(RoomsMarks.SetHeading, top: 16), PanelTokens.TreePassInk));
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
        // the rooms' list, a per-room Yes / No line (its tick boxes: GOD-21 idea 2), or a line with suggestions, is
        // reviewed here; any other line's unset elements are selected
        var reviews = l is null ? _screen.Rooms.Count > 0 : l.YesNo.Count > 0 || l.Picks.Count > 0 || l.Suggestions.Count > 0;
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
        name.ToolTip = Tip(i.Tip + (l is { Notes.Count: > 0 } && (!reviews || l.YesNo.Count > 0) ? Environment.NewLine + string.Join(Environment.NewLine, l.Notes) : ""));
        words.Children.Add(name);
        words.Children.Add(Muted(i.Status, top: 0, wrap: true));
        card.Children.Add(words);
        var box = new C.Border { Child = card, CornerRadius = new W.CornerRadius(6), Padding = new W.Thickness(12, 10, 12, 10), Margin = new W.Thickness(0, 4, 0, 0) };
        box.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgHover);
        Children.Add(box);
        if (open && reviews)
            Children.Add(l is null ? RoomsInside(needs: true) : l.YesNo.Count > 0 ? Ticks(TickBoxes.Of(l, _draft), l, needs: true)
                         : l.Picks.Count > 0 ? Picks(l, needs: true) : Review(l));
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
        // a per-room Yes / No line (the sleeping rooms too) opens to its tick boxes (GOD-21 idea 2), Select in model in them
        var line = i.Line ?? _screen.Lines.FirstOrDefault(x => x.Key == SetupSteps.SleepingRoomsKey);
        if (i.Line is null)
            Children.Add(RoomsInside(needs: false));
        else if (i.Line.YesNo.Count > 0)
            Children.Add(Ticks(TickBoxes.Of(i.Line, _draft), i.Line, needs: false));
        else if (i.Line.Picks.Count > 0)
            Children.Add(Picks(i.Line, needs: false));
        else if (line is not null)
            Children.Add(Saved(line));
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
    /// and indented apart): ✓ at the left edge, the name over its count, › at the right edge; the whole row a button.</summary>
    private static C.Button SetRow(string name, string count, bool open, Action click)
    {
        var row = new C.DockPanel { LastChildFill = true };
        var chevron = Muted(open ? "⌄" : "›", top: 0);
        chevron.VerticalAlignment = W.VerticalAlignment.Center;
        C.DockPanel.SetDock(chevron, C.Dock.Right);
        row.Children.Add(chevron);
        var tick = Ink(Words("✓", Body, semibold: true), PanelTokens.TreePassInk);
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

    /// <summary>The sleeping rooms as tick boxes (<see cref="Ticks"/>), each as SleepingRooms ticks it, with the count
    /// line; or, with no room drawn, what to do.</summary>
    private W.UIElement RoomsInside(bool needs)
    {
        if (_screen.Rooms.Count == 0)
        {
            var none = new C.StackPanel { Margin = new W.Thickness(4, 4, 0, 8) };
            none.Children.Add(Muted(RoomsMarks.NoRooms(_screen.Noun), top: 0, wrap: true));
            return none;
        }
        return Ticks(TickBoxes.Sleeping(_screen.Rooms, _draft), _screen.Lines.FirstOrDefault(x => x.Key == SetupSteps.SleepingRoomsKey), needs);
    }

    /// <summary>The tags of the tick boxes' parts (GOD-21 idea 2).</summary>
    internal const string TicksTag = "setup.ticks";
    internal const string NotAnsweredTag = "setup.ticks_not_answered";
    internal const string AllNoTag = "setup.ticks_all_no";
    internal const string TakeBackTag = "setup.ticks_take_back";
    internal const string NoTag = "setup.ticks_no";
    internal const string SuggestedTag = "setup.ticks_suggested";
    internal const string FoldedNosTag = "setup.ticks_folded_nos";
    internal const string NoneMarkedTag = "setup.ticks_none_marked";

    /// <summary>A per-room Yes / No line as tick boxes (Ben, 2026-12-19): what a tick asks; the rooms by level, each level
    /// folding (its heading a button), two columns of boxes; a tick is Yes, an unticked box with "No" beside it is No, an
    /// unticked box alone is not answered (never written, never read as No); an amber line counting the not answered;
    /// "The unticked ones are No" for exactly the not-answered boxes shown (never a folded level's), Take back, and
    /// Select in model (<paramref name="needs"/>: the ones not set; else the ones holding a value); the key.</summary>
    private W.UIElement Ticks(TickList list, ChecklistLine? line, bool needs)
    {
        var inside = new C.StackPanel { Margin = new W.Thickness(18, 4, 0, 8), Tag = TicksTag };
        inside.Children.Add(Muted(TickBoxes.Ask(list.Key), top: 0, wrap: true));
        // the boxes in a drop-down under a face saying the line in short (the Occupancy groups' control on step 1:
        // SetupControls.GroupTicks; Ben, 2026-12-19): the groups, their boxes and the line's buttons inside it
        var drop = new C.StackPanel { Margin = new W.Thickness(10, 4, 10, 8) };
        // compact (Ben's look at it live, 2026-12-19): a window or door line one row per room, the room on the left and
        // its openings as small tick chips on the right, the rows in two columns where the drop-down is wide; a room line
        // a plain level label over a dense grid of room chips, three or four a row. No fold, no heading rows.
        if (list.Openings)
        {
            var rows = new C.Primitives.UniformGrid { Columns = 1, Tag = TwoColumnsTag };
            foreach (var (room, boxes) in TickBoxes.Levels(list))
                rows.Children.Add(OpeningsRow(list, room, boxes));
            drop.Children.Add(rows);
        }
        else
            foreach (var (level, boxes) in TickBoxes.Levels(list))
            {
                var label = Muted(level, top: 8, wrap: false);
                label.Tag = LevelTag;
                drop.Children.Add(label);
                var chips = new C.WrapPanel();                // each chip its own width: a tag never clipped
                foreach (var b in boxes)
                    chips.Children.Add(Box(list, b));
                drop.Children.Add(chips);
            }
        if (list.FoldedNos.Count > 0 && line is not null)
            drop.Children.Add(FoldedNos(list, line));
        inside.Children.Add(Drop(TickBoxes.DropKey(list.Key), TickBoxes.Summary(list), TickBoxes.Ask(list.Key), drop));
        if (list.NotAnswered > 0)
        {
            var amber = new C.Border { CornerRadius = new W.CornerRadius(4), Padding = new W.Thickness(10, 6, 10, 6), Margin = new W.Thickness(0, 10, 0, 0), Tag = NotAnsweredTag };
            amber.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.StatusReviewFill);
            amber.Child = Ink(Words(TickBoxes.NotAnsweredLine(list.NotAnswered, list.Openings), Caption, wrap: true), PanelTokens.StatusReview);
            W.Automation.AutomationProperties.SetName(amber, TickBoxes.NotAnsweredLine(list.NotAnswered, list.Openings));
            inside.Children.Add(amber);
        }
        var buttons = new C.WrapPanel { Margin = new W.Thickness(0, 8, 0, 2) };
        // a window or door line: Accept all takes every suggestion (written now, one undo step), as before
        if (list.Openings && line is { Suggestions.Count: > 0 })
        {
            var all = Button(RoomsMarks.AcceptAll(line.Suggestions.Count), primary: true,
                             (SetupSteps.SuggestsLine(line) is { } what ? what + " " : "") + "Writes every suggestion listed here as one undo step.");
            all.Tag = AcceptAllTag;
            all.Margin = new W.Thickness(0, 0, 8, 0);
            all.Click += (_, _) => _do.Accept(line.Suggestions);
            buttons.Children.Add(all);
        }
        var covers = TickBoxes.Covers(list, _open);
        if (list.NotAnswered > 0)
        {
            var folded = list.Boxes.Count(b => b.Answer == TickAnswer.Blank && !b.Pending) - TickBoxes.Shown(list, _open).Count(b => b.Answer == TickAnswer.Blank && !b.Pending);
            var no = Button(TickBoxes.AllNo, primary: !list.Openings, covers.Count == 0
                ? $"No {(list.Openings ? "opening" : "room")} shown here is left to mark No: open a folded {(list.Openings ? "room" : "level")}, or untick one yourself"
                : TickBoxes.AllNoTip(covers.Count, folded, list.Openings));
            no.Tag = AllNoTag;
            no.Margin = new W.Thickness(0, 0, 8, 0);
            no.IsEnabled = covers.Count > 0;
            var ids = covers.Select(b => b.Id).ToList();       // exactly the boxes this draw shows not answered
            no.Click += (_, _) => _do.StateNo(list.Key, ids);
            buttons.Children.Add(no);
        }
        if (Stated(list, line))
        {
            var back = Button(TickBoxes.TakeBack, primary: false, "Every room “The unticked ones are No” marked goes back to not answered");
            back.Tag = TakeBackTag;
            back.Margin = new W.Thickness(0, 0, 8, 0);
            back.Click += (_, _) => _do.TakeBackNo(list.Key);
            buttons.Children.Add(back);
        }
        var select = needs ? line?.Unset ?? [] : line?.SavedIds ?? [];
        if (select.Count > 0)
        {
            var sel = Button("Select in model", primary: false, needs ? $"Selects the {select.Count} not set in Revit" : $"Selects the {select.Count} holding these values in Revit");
            sel.Click += (_, _) => _do.SelectHere(select, n =>
            {
                if (_selected is { } old)
                    (old.Parent as C.Panel)?.Children.Remove(old);
                var said = Muted(needs && line is not null ? RoomsMarks.SelectedLine(line, n) : line is not null ? RoomsMarks.SelectedSavedLine(line, n) : RoomsMarks.NoneFound, top: 2, wrap: true);
                said.Tag = SelectedTag;
                drop.Children.Add(said);
                _selected = said;
            });
            buttons.Children.Add(sel);
        }
        drop.Children.Add(buttons);
        if (list.Key == RoomsMarks.SleepingKey && SleepingRooms.LeftOutWords(_screen.Rooms, _draft) is { } leftOut)
            drop.Children.Add(Muted(leftOut, top: 4));        // the rooms the button leaves out, named (their names say sleeping)
        drop.Children.Add(Muted(list.Openings ? TickBoxes.OpeningsLegend : TickBoxes.Legend, top: 6, wrap: true));
        return inside;
    }

    internal const string TicksFaceTag = "setup.ticks_face";
    internal const string TwoColumnsTag = "setup.ticks_two_columns";
    internal const string FourColumnsTag = "setup.ticks_four_columns";
    internal const string OpeningsRowTag = "setup.ticks_openings_row";

    /// <summary>One room's row in a window or door line: the room on the left (whole, wrapping), its openings as tick chips
    /// on the right (wrapping), and under them, for a sleeping room none of whose windows is marked Yes, that it needs
    /// review until one is (a suggestion not accepted is no answer: the model still holds a blank, review round 1).</summary>
    private W.UIElement OpeningsRow(TickList list, string room, IReadOnlyList<TickBox> boxes)
    {
        var row = new C.Grid { Margin = new W.Thickness(0, 4, 12, 4), Tag = OpeningsRowTag };
        row.ColumnDefinitions.Add(new C.ColumnDefinition { Width = new W.GridLength(2, W.GridUnitType.Star) });
        row.ColumnDefinitions.Add(new C.ColumnDefinition { Width = new W.GridLength(3, W.GridUnitType.Star) });
        var name = Words(room, Body, wrap: true);
        name.Margin = new W.Thickness(0, 4, 8, 0);
        row.Children.Add(name);
        var right = new C.StackPanel();
        C.Grid.SetColumn(right, 1);
        var chips = new C.WrapPanel();
        foreach (var b in boxes)
            chips.Children.Add(Box(list, b));
        right.Children.Add(chips);
        if (list.Key == "escape_opening" && boxes.Any(b => b.SleepingRoom) && !boxes.Any(b => b.Answer == TickAnswer.Yes && !b.Pending))
        {
            var none = Ink(Words(TickBoxes.NoneMarked(list.Key), Caption, wrap: true, top: 0), PanelTokens.StatusReview);
            none.Tag = NoneMarkedTag;
            right.Children.Add(none);
        }
        row.Children.Add(right);
        return row;
    }

    internal const string PicksTag = "setup.picks";
    internal const string PickTag = "setup.pick";

    /// <summary>A line answered with a word per element (How windows open, Room use, Exits, Room function) laid out as
    /// the tick lists (Ben, 2026-12-19): what each asks; a drop-down holding the elements by level (or Windows / Doors),
    /// each with a small menu in place of the tick; the amber line while any is not answered; Accept all, Select in
    /// model. A menu shows the architect's pick, else what the mark holds, else Gordium's suggestion ("suggested", written
    /// only by Accept); "Not set" is never written.</summary>
    private W.UIElement Picks(ChecklistLine line, bool needs)
    {
        var list = PickLists.Of(line, _draft);
        var inside = new C.StackPanel { Margin = new W.Thickness(18, 4, 0, 8), Tag = PicksTag };
        inside.Children.Add(Muted(PickLists.Ask(line.Key), top: 0, wrap: true));
        var drop = new C.StackPanel { Margin = new W.Thickness(10, 4, 10, 8) };
        foreach (var (group, boxes) in PickLists.Groups(list))
        {
            var label = Muted(group, top: 8, wrap: false);        // a plain label, as the tick lists' (no capitals)
            label.Tag = LevelTag;
            drop.Children.Add(label);
            var grid = new C.StackPanel();                    // one column: the name whole, its menu wide enough to read
            foreach (var b in boxes)
                grid.Children.Add(PickRow(list, b));
            drop.Children.Add(grid);
        }
        // what the suggestions rest on, each reason once with how many it covers, said before any Accept (a caveat such
        // as the room function's shared lounge included: review of 05f)
        var reasons = line.Suggestions.GroupBy(x => x.Basis, StringComparer.Ordinal).ToList();
        foreach (var r in reasons.Take(6))
            drop.Children.Add(Muted($"{(r.Count() == 1 ? r.First().Label + ": " + r.First().Words : $"{r.Count()} suggested {r.First().Words}")} · based on {r.Key}", top: 3, wrap: true));
        if (reasons.Count > 6)
            drop.Children.Add(Muted($"{reasons.Count - 6} more reasons: on each one's hover", top: 3, wrap: true));
        var buttons = new C.WrapPanel { Margin = new W.Thickness(0, 8, 0, 2) };
        if (line.Suggestions.Count > 0)
        {
            var all = Button(RoomsMarks.AcceptAll(line.Suggestions.Count), primary: true,
                             (SetupSteps.SuggestsLine(line) is { } what ? what + " " : "") + "Writes every suggestion listed here as one undo step.");
            all.Tag = AcceptAllTag;
            all.Margin = new W.Thickness(0, 0, 8, 0);
            all.Click += (_, _) => _do.Accept(line.Suggestions);
            buttons.Children.Add(all);
        }
        var select = needs ? line.Unset : line.SavedIds;
        if (select.Count > 0)
        {
            var sel = Button("Select in model", primary: false, needs ? $"Selects the {select.Count} not set in Revit" : $"Selects the {select.Count} holding these values in Revit");
            sel.Click += (_, _) => _do.SelectHere(select, n =>
            {
                if (_selected is { } old)
                    (old.Parent as C.Panel)?.Children.Remove(old);
                var said = Muted(needs ? RoomsMarks.SelectedLine(line, n) : RoomsMarks.SelectedSavedLine(line, n), top: 2, wrap: true);
                said.Tag = SelectedTag;
                drop.Children.Add(said);
                _selected = said;
            });
            buttons.Children.Add(sel);
        }
        drop.Children.Add(buttons);
        foreach (var n in line.Notes)
            drop.Children.Add(Muted(n, top: 3, wrap: true));
        inside.Children.Add(Drop(TickBoxes.DropKey(line.Key), PickLists.Summary(list), PickLists.Ask(line.Key), drop));
        if (list.NotAnswered > 0)
        {
            var amber = new C.Border { CornerRadius = new W.CornerRadius(4), Padding = new W.Thickness(10, 6, 10, 6), Margin = new W.Thickness(0, 10, 0, 0), Tag = NotAnsweredTag };
            amber.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.StatusReviewFill);
            amber.Child = Ink(Words(PickLists.NotAnsweredLine(list.NotAnswered), Caption, wrap: true), PanelTokens.StatusReview);
            W.Automation.AutomationProperties.SetName(amber, PickLists.NotAnsweredLine(list.NotAnswered));
            inside.Children.Add(amber);
        }
        return inside;
    }

    /// <summary>One element's row: its name (a click selects it in Revit), "suggested" beside a suggestion not taken, and
    /// its menu ("Not set" first). A pick is the draft's, written on Save; "Not set" or the word the mark holds takes the
    /// pick back (never a blank written, but "Not an exit").</summary>
    private W.UIElement PickRow(PickList list, PickBox b)
    {
        var row = new C.DockPanel { MinHeight = RowHeight + 2, LastChildFill = true, Tag = PickTag, ToolTip = Tip(b.Why), Margin = new W.Thickness(0, 0, 14, 2) };
        W.Automation.AutomationProperties.SetName(row, b.Name);
        var menu = new C.ComboBox { Width = 230, VerticalAlignment = W.VerticalAlignment.Center, IsEditable = false };
        menu.Items.Add(PickLists.NotSet);
        foreach (var w in b.Words)
            menu.Items.Add(w);
        menu.SelectedItem = b.Shown ?? PickLists.NotSet;
        W.Automation.AutomationProperties.SetName(menu, $"{b.Name}: {TickBoxes.Short(list.Mark)}");
        W.Automation.AutomationProperties.SetItemStatus(menu, b.Pending ? "suggested, not accepted" : b.Shown is null ? "not set" : b.Mine ? "chosen, not saved" : "saved");
        menu.SelectionChanged += (_, _) =>
        {
            var word = menu.SelectedItem as string;
            if (word is null || word == (b.Shown ?? PickLists.NotSet))
                return;
            // Not set, or back to what the mark holds: the pick taken back (a blank is never written)
            _do.Pick(list.Mark, b.Id, b.Name, word == PickLists.NotSet || word == b.Held ? null : word);
        };
        C.DockPanel.SetDock(menu, C.Dock.Right);
        row.Children.Add(menu);
        if (b.Pending)
        {
            var tag = Muted(TickBoxes.SuggestedWord, wrap: false);
            tag.Tag = SuggestedTag;
            tag.FontSize = 11;
            tag.VerticalAlignment = W.VerticalAlignment.Center;
            tag.Margin = new W.Thickness(5, 0, 5, 0);
            C.DockPanel.SetDock(tag, C.Dock.Right);
            row.Children.Add(tag);
        }
        var name = Words(b.Name, Body, wrap: true);              // whole, wrapping: never cut short
        name.VerticalAlignment = W.VerticalAlignment.Center;
        name.Cursor = System.Windows.Input.Cursors.Hand;
        name.MouseLeftButtonUp += (_, _) => _do.Select([b.Id]);
        row.Children.Add(name);
        return row;
    }


    /// <summary>The line's drop-down: a face the width of the card saying the line in short (TickBoxes.Summary) with ▾,
    /// opening <paramref name="drop"/> in a popup. It stays open while the form is drawn again under it (each tick, Accept
    /// or statement draws it anew: the open key kept in the frame's open set), and closes on a click outside or Escape.</summary>
    private W.UIElement Drop(string key, string summary, string name, C.StackPanel drop)
    {
        var said = new C.TextBlock { Text = summary, TextTrimming = W.TextTrimming.CharacterEllipsis, VerticalAlignment = W.VerticalAlignment.Center };
        var arrow = new C.TextBlock { Text = "▾", Margin = new W.Thickness(6, 0, 0, 0), VerticalAlignment = W.VerticalAlignment.Center };
        C.DockPanel.SetDock(arrow, C.Dock.Right);
        var faceInside = new C.DockPanel { LastChildFill = true };
        faceInside.Children.Add(arrow);
        faceInside.Children.Add(said);
        var face = new C.Primitives.ToggleButton
        {
            Content = faceInside, HorizontalContentAlignment = W.HorizontalAlignment.Stretch, Padding = new W.Thickness(8, 3, 6, 3),
            Margin = new W.Thickness(0, 6, 0, 0), Tag = TicksFaceTag, ToolTip = summary,
        };
        W.Automation.AutomationProperties.SetName(face, name);                          // the same name when drawn again
        W.Automation.AutomationProperties.SetItemStatus(face, summary);
        var frame = new C.Border { BorderThickness = new W.Thickness(1), CornerRadius = new W.CornerRadius(4) };
        frame.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgSurface);
        frame.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.Line);
        frame.Child = new C.ScrollViewer { Content = drop, VerticalScrollBarVisibility = C.ScrollBarVisibility.Auto, MaxHeight = 460 };
        var popup = new C.Primitives.Popup
        {
            Child = frame, PlacementTarget = face, Placement = C.Primitives.PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = false,
        };
        popup.Opened += (_, _) =>
        {
            frame.Width = Math.Max(face.ActualWidth, 360);
            // at most 60% of the pane's height, scrolling inside (Ben, 2026-12-19); two columns of rows, four of chips, where wide
            if (Top(face) is { ActualHeight: > 0 } pane)
                ((C.ScrollViewer)frame.Child).MaxHeight = Math.Max(200, pane.ActualHeight * 0.6);
            foreach (var g in Grids(drop))
                g.Columns = Equals(g.Tag, TwoColumnsTag) ? (frame.Width >= 560 ? 2 : 1) : (frame.Width >= 560 ? 4 : 3);
            face.IsChecked = true;
            face.IsHitTestVisible = false;                   // a click on the face while open closes it (the click outside)
        };
        var gone = false;                                    // drawn again: its own Unloaded closed it
        popup.Closed += (_, _) =>
        {
            face.IsChecked = false;
            face.IsHitTestVisible = true;
            // closed by the architect (a click outside, Escape) while still on screen: shut for good; closed because the
            // form was drawn again under it (taken off the window, or unloaded): the new one opens again
            if (!gone && W.PresentationSource.FromVisual(face) is not null)
                _open.Remove(key);
        };
        face.Click += (_, _) =>
        {
            if (face.IsChecked == true)
                _open.Add(key);
            popup.IsOpen = face.IsChecked == true;
        };
        frame.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Escape)
            {
                popup.IsOpen = false;
                e.Handled = true;
            }
        };
        var grid = new C.Grid();
        grid.Children.Add(face);
        grid.Children.Add(popup);
        grid.SizeChanged += (_, _) => faceInside.Width = Math.Max(0, grid.ActualWidth - face.Margin.Left - face.Margin.Right
                                                                   - face.Padding.Left - face.Padding.Right - face.BorderThickness.Left - face.BorderThickness.Right);
        grid.Loaded += (_, _) =>
        {
            if (_open.Contains(key))
                popup.IsOpen = true;                         // open before the redraw: open again
        };
        grid.Unloaded += (_, _) =>
        {
            gone = true;
            popup.IsOpen = false;
        };
        return grid;
    }

    /// <summary>The outermost element <paramref name="e"/> is drawn in (the pane).</summary>
    private static W.FrameworkElement? Top(W.DependencyObject e)
    {
        W.FrameworkElement? top = null;
        for (var at = e; at is not null; at = M.VisualTreeHelper.GetParent(at))
            if (at is W.FrameworkElement f)
                top = f;
        return top;
    }

    /// <summary>The drop-down's grids that change their columns with its width.</summary>
    private static IEnumerable<C.Primitives.UniformGrid> Grids(W.DependencyObject root)
    {
        for (var i = 0; i < M.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = M.VisualTreeHelper.GetChild(root, i);
            if (c is C.Primitives.UniformGrid { Tag: TwoColumnsTag or FourColumnsTag } g)
                yield return g;
            foreach (var d in Grids(c))
                yield return d;
        }
    }

    /// <summary>The suggested Nos of windows and doors serving no sleeping room, folded into one line with its own Accept
    /// (those alone, written now as one undo step); its › lists each with its reason.</summary>
    private W.UIElement FoldedNos(TickList list, ChecklistLine line)
    {
        var key = $"rooms.folded_nos:{list.Key}";
        var open = _open.Contains(key);
        var panel = new C.StackPanel { Margin = new W.Thickness(0, 10, 0, 0), Tag = FoldedNosTag };
        var row = new C.DockPanel { LastChildFill = true };
        var accept = Button("Accept", primary: false, $"Writes these {list.FoldedNos.Count} suggested Nos now, as one undo step");
        accept.Margin = new W.Thickness(8, 0, 0, 0);
        accept.Click += (_, _) => _do.Accept(list.FoldedNos);
        C.DockPanel.SetDock(accept, C.Dock.Right);
        row.Children.Add(accept);
        var words = TickBoxes.FoldedLine(list, line.YesNo);
        var head = new C.Button
        {
            Content = Words((open ? "⌄ " : "› ") + words, Caption, wrap: true), Cursor = System.Windows.Input.Cursors.Hand,
            HorizontalAlignment = W.HorizontalAlignment.Left, VerticalAlignment = W.VerticalAlignment.Center,
            ToolTip = open ? "Hide the list" : "Show each one with its reason", Template = Bare(),
        };
        W.Automation.AutomationProperties.SetName(head, words);
        head.Click += (_, _) => _c.Toggle(key);
        row.Children.Add(head);
        panel.Children.Add(row);
        if (open)
            foreach (var sug in list.FoldedNos)
                panel.Children.Add(_c.SuggestionRow(sug));
        return panel;
    }

    /// <summary>Whether the list's "The unticked ones are No" covers any box now (Take back then shows).</summary>
    private bool Stated(TickList list, ChecklistLine? line) =>
        list.Key == RoomsMarks.SleepingKey ? SleepingRooms.Covered(_screen.Rooms, _draft).Count > 0
        : line is not null && line.YesNo.Any(e => e.Value is null && _draft.MarkTick(line.Mark, e.Id, e.Name) is null && _draft.StatedMarkNo(line.Mark, e.Id, e.Name));

    /// <summary>One room's box, 28 px: the tick (Yes), the name (a click selects the room in Revit), and beside it "No"
    /// (a No) or "suggested" (Gordium's tick from its reading); nothing beside an unticked box: not answered. Why it says
    /// so on hover.</summary>
    private W.UIElement Box(TickList list, TickBox b)
    {
        // a chip: the tick, the short name (a window's or door's tag alone: its size and why on hover), then "suggested",
        // "suggested No" or "No" in small grey text; never cut short (the name wraps)
        var chip = new C.DockPanel
        {
            MinHeight = RowHeight, MinWidth = list.Openings ? 0 : 136, LastChildFill = false, Tag = RoomTag, Margin = new W.Thickness(0, 0, 14, 2),
            ToolTip = Tip(b.Detail is { } size ? $"{b.Name} · {size}{Environment.NewLine}{b.Why}" : b.Why),
        };
        W.Automation.AutomationProperties.SetName(chip, b.Name);
        W.Automation.AutomationProperties.SetHelpText(chip, b.Why);
        var tick = new C.CheckBox { IsChecked = b.Answer == TickAnswer.Yes, VerticalAlignment = W.VerticalAlignment.Center, Margin = new W.Thickness(0, 0, 5, 0) };
        W.Automation.AutomationProperties.SetName(tick, TickBoxes.BoxName(list, b));
        W.Automation.AutomationProperties.SetItemStatus(tick, TickBoxes.BoxStatus(b));
        tick.Click += (_, _) =>
        {
            if (list.Key == RoomsMarks.SleepingKey)
                _do.TickRoom(b.Id, tick.IsChecked == true);
            else
                _do.TickMark(list.Mark, b.Id, b.Name, tick.IsChecked == true);
        };
        C.DockPanel.SetDock(tick, C.Dock.Left);
        chip.Children.Add(tick);
        var name = Words(list.Openings ? TickBoxes.ChipName(b.Name) : b.Name, Body, semibold: b.Answer == TickAnswer.Yes && !b.Pending, wrap: true);
        name.VerticalAlignment = W.VerticalAlignment.Center;
        name.MaxWidth = list.Openings ? 140 : 170;
        name.Cursor = System.Windows.Input.Cursors.Hand;
        name.MouseLeftButtonUp += (_, _) => _do.Select([b.Id]);        // selected in Revit
        C.DockPanel.SetDock(name, C.Dock.Left);
        chip.Children.Add(name);
        if (b.Answer == TickAnswer.No || b.Suggested)
        {
            var tag = Muted(b.Pending && b.Answer == TickAnswer.No ? TickBoxes.SuggestsNoWord
                            : b.Suggested ? TickBoxes.SuggestedWord : TickBoxes.NoWord, wrap: false);
            tag.Tag = b.Suggested ? SuggestedTag : NoTag;
            tag.FontSize = 11;
            tag.VerticalAlignment = W.VerticalAlignment.Center;
            tag.Margin = new W.Thickness(5, 0, 0, 0);
            C.DockPanel.SetDock(tag, C.Dock.Left);
            chip.Children.Add(tag);
        }
        return chip;
    }

    /// <summary>A button's bare template: its content alone, WPF's own dashes showing the keyboard's focus.</summary>
    private static C.ControlTemplate Bare()
    {
        var face = new W.FrameworkElementFactory(typeof(C.Border));
        face.SetValue(C.Border.BackgroundProperty, M.Brushes.Transparent);
        face.AppendChild(new W.FrameworkElementFactory(typeof(C.ContentPresenter)));
        return new C.ControlTemplate(typeof(C.Button)) { VisualTree = face };
    }
}
