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
/// Step 3, Rooms &amp; marks, "Which rooms are for sleeping?" (Linear GOD-21, Ben approved 2026-12-19). One compact list
/// of the rooms by level, each level foldable, a count line that stays in view above it; each room ticked where
/// SleepingRooms ticks it (its name, a bed drawn, its Revit Occupancy or Department, its mark), with a chip saying which;
/// a click on a room's name selects it in Revit. Below, "What the model can't show": the in-model marks that sat in the
/// "More facts (optional)" fold under "IN THE MODEL" (RoomsMarks.Marks), each with its count and the actions it had
/// (select the ones not set, accept the suggestions). "Do this later" puts the whole screen off and goes on, as Continue does:
/// what was ticked here is still saved, and every result that needs a room or mark left unset says needs review. The ticks are the draft's until the last screen saves
/// (SleepingRooms.Writes: a No only where the architect says so). Gordium.Revit.Reading decides everything.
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
    internal const string LaterTag = "setup.rooms_later";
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

    /// <summary>The count line docked at the top (it stays in view while the list under it scrolls), the rooms, the
    /// statement, the marks, then "Do this later".</summary>
    private void RoomsPage()
    {
        var levels = RoomsMarks.Levels(_screen.Rooms);
        // every room on this step is shown, a folded level's too (the form notes them all as seen, SetupFlow.SeenRooms):
        // Save writes a room's pre-tick (Yes, the stricter answer) or the architect's own choice, never a No unseen
        _draft.SeeRooms(_screen.Rooms);
        if (_screen.Rooms.Count == 0)
            Children.Add(Muted(RoomsMarks.NoRooms(_screen.Noun), top: 4));
        else
        {
            var count = Words(RoomsMarks.Count(_screen.Rooms), Caption, wrap: true);
            count.Tag = CountTag;
            count.ToolTip = Tip(SleepingRooms.TabSaveLine);
            var band = new C.Border { Child = count, CornerRadius = new W.CornerRadius(6), Padding = new W.Thickness(10, 5, 10, 5), Margin = new W.Thickness(0, 0, 0, 4) };
            band.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgHover);
            C.DockPanel.SetDock(band, C.Dock.Top);
            _body.Children.Add(band);
            foreach (var level in levels)
                Level(level);
            Others();
        }
        Marks();
        {
            // on to where Continue goes (More facts, or the summary for a step opened from it): never back to step 1
            // (review round 2 of GOD-21 PR 2), nothing chosen here taken back
            var fromSummary = SetupPages.FromSummary(_open);
            var next = SetupPages.Next(SetupPage.Rooms, fromSummary) ?? SetupPage.Summary;
            var foot = CauseCardsView.Link(RoomsMarks.Later, () => _do.Page(next, fromSummary));
            foot.Tag = LaterTag;
            foot.Margin = new W.Thickness(0, 14, 0, 0);
            foot.ToolTip = Tip(RoomsMarks.LaterTip);
            Children.Add(foot);
        }
        _body.Children.Add(_list);
    }

    private void Level(RoomLevel level)
    {
        var key = RoomsMarks.FoldKey(level.Level);
        var folded = _open.Contains(key);
        var words = Overline((folded ? "▸ " : "▾ ") + RoomsMarks.LevelHeading(level, folded), top: 0);
        words.Margin = new W.Thickness(0);
        var head = CauseCardsView.Link("", () => _c.Toggle(key));
        head.Content = words;
        head.Tag = LevelTag;
        head.Margin = new W.Thickness(0, 10, 0, 2);
        W.Automation.AutomationProperties.SetName(head, (folded ? "Unfold " : "Fold ") + level.Level);
        Children.Add(head);
        if (folded)
            return;
        foreach (var r in level.Rooms)
            Children.Add(Room(r));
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
    private void Others()
    {
        var uncovered = SleepingRooms.Uncovered(_screen.Rooms, _draft).Count;
        var levels = RoomsMarks.Levels(_screen.Rooms);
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
            // the statement writes No for every room it covers, a folded level's too: never stated over rooms out of
            // sight (review round 1 of GOD-21 PR 2: a "Den" used for sleeping, folded away, would skip its egress)
            if (covered == 0 && !RoomsMarks.CanStateOthers(levels, _open))
            {
                state.IsEnabled = false;
                state.ToolTip = Tip(RoomsMarks.OpenLevelsFirst);
                C.ToolTipService.SetShowOnDisabled(state, true);
            }
            state.Click += (_, _) => _do.OthersNotSleeping(state.IsChecked == true);
            Children.Add(state);
            if (SleepingRooms.LeftOutWords(_screen.Rooms, _draft) is { } leftOut)     // the rooms its count leaves out, named
                Children.Add(Muted(leftOut, top: 2));
            if (covered > 0 && uncovered > 0)
                Children.Add(Muted($"Not covered (drawn, renamed or changed since): {PaneWords.And(SleepingRooms.Uncovered(_screen.Rooms, _draft).Select(r => r.Name).ToList())}. Untick and tick again to cover them too.", top: 2));
        }
        if (SleepingRooms.LeftBlank(_screen.Rooms, _draft) is { Count: > 0 } blank)
            Children.Add(Ink(Words($"Left blank after Save: {PaneWords.And(blank.Select(r => r.Name).ToList())}. Egress waits on them. To mark one not a sleeping room, tick it and untick it.", Caption, wrap: true, top: 4),
                             PanelTokens.StatusReview));
    }

    /// <summary>What the model can't show: each in-model mark, its state, and its actions (the same row style).</summary>
    private void Marks()
    {
        var marks = RoomsMarks.Marks(_screen);
        if (marks.Count == 0)
            return;
        Children.Add(Overline(RoomsMarks.MarksHeading, top: 16));
        foreach (var l in marks)
        {
            var row = new C.DockPanel { LastChildFill = true, Margin = new W.Thickness(0, 6, 0, 0), Tag = MarkTag };
            var actions = new C.StackPanel { Orientation = C.Orientation.Horizontal, VerticalAlignment = W.VerticalAlignment.Center };
            if (l.Unset.Count > 0)
            {
                var select = Button("Select in model", primary: false,
                                    l.PerType ? $"Selects every element of the types not set ({l.Unset.Count}): set it once per type with Edit Type in Properties"
                                              : $"Selects the {l.Unset.Count} not set in Revit: set them together in Properties");
                select.Click += (_, _) => _do.Select(l.Unset);
                actions.Children.Add(select);
            }
            C.DockPanel.SetDock(actions, C.Dock.Right);
            row.Children.Add(actions);
            var words = new C.StackPanel { Margin = new W.Thickness(0, 0, 8, 0) };
            var title = Words(l.Title, Body);
            title.ToolTip = Tip(l.WhyAsked + (l.Done ? "" : " " + l.IfBlank));
            words.Children.Add(title);
            // a mark with suggestions or notes has its "Why?" fold, as step 4's lines had: each suggestion with what it
            // is based on and its own Accept, the line's notes; Accept all only inside it, never a blind bulk write
            // (the live eval of GOD-21: a room function's caveat, "a shared lounge or dining room is Assembly
            // unconcentrated instead", was on no screen)
            var hasWhy = l.Suggestions.Count > 0 || l.Notes.Count > 0;
            words.Children.Add(hasWhy ? _c.WhyLine(l, RoomsMarks.MarkLine(l)) : Muted(RoomsMarks.MarkState(l), top: 0));
            row.Children.Add(words);
            Children.Add(row);
            if (hasWhy && _c.WhyBody(l) is { } more)
            {
                more.Tag = MarkWhyTag;
                more.Margin = new W.Thickness(0, 2, 0, 4);
                if (l.Suggestions.Count > 0)
                {
                    var all = Button(RoomsMarks.AcceptAll(l.Suggestions.Count), primary: false,
                                     (SetupSteps.SuggestsLine(l) is { } what ? what + " " : "") + "Writes every suggestion listed here as one undo step.");
                    all.HorizontalAlignment = W.HorizontalAlignment.Left;
                    all.Tag = AcceptAllTag;
                    all.Click += (_, _) => _do.Accept(l.Suggestions);
                    all.Margin = new W.Thickness(0, 6, 0, 2);
                    more.Children.Add(all);                 // under every suggestion and its basis, never above them
                }
                Children.Add(more);
            }
        }
    }
}
