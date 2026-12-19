using Gordium.Revit.Reading;
using W = System.Windows;
using C = System.Windows.Controls;
using static Gordium.Revit.Addin.StepBits;

namespace Gordium.Revit.Addin;

/// <summary>
/// Setup's screen 3, "Which rooms are for sleeping?" (Linear GOD-21, Ben approved 2026-12-19). One compact list of the
/// rooms by level, each level foldable, a count line that stays in view; each room ticked where SleepingRooms ticks it (its
/// name, a bed drawn, its Revit Occupancy or Department, its mark), with a chip saying which; a click on a room's name
/// selects it in Revit. Below, "What the model can't show": the in-model marks that sat in the "More facts (optional)"
/// fold under "IN THE MODEL" (RoomsMarks.Marks), each with its count and the actions it had (select the ones not set,
/// accept the suggestions). "Do this later" puts the whole screen off: nothing is saved for it, and every result that
/// needs a room or a mark says needs review. The ticks are the draft's until the last screen saves (SleepingRooms.Writes:
/// a No only where the architect says so).
/// </summary>
/// <param name="screen">What to show.</param>
/// <param name="draft">The architect's choices not saved yet.</param>
/// <param name="handlers">The actions (TickRoom, Select, Accept, OthersNotSleeping, Redraw).</param>
/// <param name="open">The frame's kept fold state: a level is folded while its <see cref="RoomsMarks.FoldKey"/> is in it.</param>
/// <param name="later">"Do this later": the frame moves on with nothing saved for this screen.</param>
internal sealed class RoomsStep(SetupScreen screen, SetupDraft draft, SetupHandlers handlers, ISet<string> open, Action later) : ISetupStep
{
    /// <summary>The tags the renders find the parts by.</summary>
    internal const string RoomTag = "setup.rooms_room";
    internal const string LevelTag = "setup.rooms_level";
    internal const string CountTag = "setup.rooms_count";
    internal const string ChipTag = "setup.rooms_chip";
    internal const string MarkTag = "setup.rooms_mark";
    internal const string LaterTag = "setup.rooms_later";
    internal const string OthersTag = "setup.rooms_others";

    /// <summary>One room row's height, as the design gives it (28 px).</summary>
    internal const double RowHeight = 28;

    public string Name => "Rooms & marks";

    public string Question => RoomsMarks.Question;

    public string SummaryLine => RoomsMarks.Summary(screen);

    public bool NeedsConfirm => false;

    /// <summary>The control a click came from, kept so the form drawn again anchors on it.</summary>
    internal W.FrameworkElement? Used { get; private set; }

    /// <summary>The screen: the count line docked at the top (it stays in view while the list scrolls under it), the
    /// rooms, the marks, then "Do this later".</summary>
    public W.UIElement Body()
    {
        var levels = RoomsMarks.Levels(screen.Rooms);
        // the rooms on screen are the ones shown: only they can be written on Save (a folded level's rooms are not)
        draft.SeeRooms(levels.Where(l => !open.Contains(RoomsMarks.FoldKey(l.Level))).SelectMany(l => l.Rooms));
        var whole = new C.DockPanel { LastChildFill = true };
        var list = new C.StackPanel();
        if (screen.Rooms.Count == 0)
            list.Children.Add(Muted(RoomsMarks.NoRooms(screen.Noun), top: 4));
        else
        {
            var count = Words(RoomsMarks.Count(screen.Rooms), StepBits.Caption, wrap: true);
            count.Tag = CountTag;
            count.ToolTip = Tip(SleepingRooms.TabSaveLine);
            var band = new C.Border { Child = count, CornerRadius = new W.CornerRadius(6), Padding = new W.Thickness(10, 5, 10, 5) };
            band.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgHover);
            C.DockPanel.SetDock(band, C.Dock.Top);
            whole.Children.Add(band);
            foreach (var level in levels)
                Level(list, level);
            Others(list);
        }
        Marks(list);
        var foot = Link(RoomsMarks.Later, later, LaterTag);
        foot.Margin = new W.Thickness(0, 14, 0, 0);
        foot.ToolTip = Tip(RoomsMarks.LaterTip);
        list.Children.Add(foot);
        var scroll = new C.ScrollViewer { Content = list, VerticalScrollBarVisibility = C.ScrollBarVisibility.Auto };
        whole.Children.Add(scroll);
        return whole;
    }

    private void Level(C.StackPanel list, RoomLevel level)
    {
        var key = RoomsMarks.FoldKey(level.Level);
        var folded = open.Contains(key);
        var words = Overline((folded ? "▸ " : "▾ ") + RoomsMarks.LevelHeading(level, folded), top: 0);
        words.Margin = new W.Thickness(0);
        var head = new C.Button
        {
            Content = words, Tag = LevelTag, HorizontalAlignment = W.HorizontalAlignment.Left, Padding = new W.Thickness(0),
            Margin = new W.Thickness(0, 10, 0, 2), BorderThickness = new W.Thickness(0),
            Background = System.Windows.Media.Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand,
        };
        W.Automation.AutomationProperties.SetName(head, (folded ? "Unfold " : "Fold ") + level.Level);
        head.Click += (_, _) =>
        {
            if (!open.Remove(key))
                open.Add(key);
            Used = head;
            handlers.Redraw();
        };
        list.Children.Add(head);
        if (folded)
            return;
        foreach (var r in level.Rooms)
            list.Children.Add(Room(r));
    }

    /// <summary>One room: tick, name, area, and its chip; a click on the name or area selects it in Revit.</summary>
    private W.UIElement Room(SleepingRoomRow r)
    {
        var row = new C.DockPanel { Height = RowHeight, LastChildFill = true, Tag = RoomTag };
        W.Automation.AutomationProperties.SetName(row, r.Name);
        row.ToolTip = Tip(r.Why);                                         // why it is ticked or not, always said
        var tick = new C.CheckBox { IsChecked = r.Ticked, VerticalAlignment = W.VerticalAlignment.Center, Margin = new W.Thickness(0, 0, 8, 0) };
        W.Automation.AutomationProperties.SetName(tick, $"{r.Name}: sleeping room");
        tick.Click += (_, _) =>
        {
            Used = tick;
            handlers.TickRoom(r.Id, tick.IsChecked == true);
        };
        C.DockPanel.SetDock(tick, C.Dock.Left);
        row.Children.Add(tick);
        if (RoomsMarks.Chip(r) is { } chip)
        {
            var c = Chip(chip, ChipTag);
            c.Margin = new W.Thickness(6, 0, 0, 0);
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
        var name = Words(r.Name, StepBits.BodyType, semibold: r.Ticked);
        name.TextTrimming = W.TextTrimming.CharacterEllipsis;
        name.VerticalAlignment = W.VerticalAlignment.Center;
        name.Cursor = System.Windows.Input.Cursors.Hand;
        name.MouseLeftButtonUp += (_, _) => handlers.Select([r.Id]);    // the room selected in Revit
        row.Children.Add(name);
        return row;
    }

    /// <summary>The architect's own statement that the rooms not ticked are not sleeping rooms: only with it is an
    /// unticked room written No (SleepingRooms.Uncovered); without it, an unticked room stays blank and egress waits on it.</summary>
    private void Others(C.StackPanel list)
    {
        var uncovered = SleepingRooms.Uncovered(screen.Rooms, draft).Count;
        var covered = SleepingRooms.Covered(screen.Rooms, draft).Count;
        if (uncovered > 0 || covered > 0)
        {
            var n = covered > 0 ? covered : uncovered;
            var state = new C.CheckBox
            {
                IsChecked = covered > 0, Margin = new W.Thickness(0, 12, 0, 0), Tag = OthersTag,
                Content = Words(SleepingRooms.OthersWords(n), StepBits.BodyType, wrap: true),
            };
            W.Automation.AutomationProperties.SetName(state, SleepingRooms.OthersWords(n));
            state.Click += (_, _) =>
            {
                Used = state;
                handlers.OthersNotSleeping(state.IsChecked == true);
            };
            list.Children.Add(state);
            if (SleepingRooms.LeftOutWords(screen.Rooms, draft) is { } leftOut)
                list.Children.Add(Muted(leftOut, top: 2));
            if (covered > 0 && uncovered > 0)
                list.Children.Add(Muted($"Not covered (drawn, renamed or changed since): {PaneWords.And(SleepingRooms.Uncovered(screen.Rooms, draft).Select(r => r.Name).ToList())}. Untick and tick again to cover them too.", top: 2));
        }
        if (SleepingRooms.LeftBlank(screen.Rooms, draft) is { Count: > 0 } blank)
            list.Children.Add(EntryView.Ink(Words($"Left blank after Save: {PaneWords.And(blank.Select(r => r.Name).ToList())}. Egress waits on them.", StepBits.Caption, wrap: true, top: 4),
                                            PanelTokens.StatusReview));
    }

    /// <summary>What the model can't show: each in-model mark with its state and its actions, the same row style.</summary>
    private void Marks(C.StackPanel list)
    {
        var marks = RoomsMarks.Marks(screen);
        if (marks.Count == 0)
            return;
        list.Children.Add(Overline(RoomsMarks.MarksHeading, top: 16));
        foreach (var l in marks)
        {
            var row = new C.DockPanel { LastChildFill = true, Margin = new W.Thickness(0, 6, 0, 0), Tag = MarkTag };
            var actions = new C.StackPanel { Orientation = C.Orientation.Horizontal, VerticalAlignment = W.VerticalAlignment.Center };
            if (l.Unset.Count > 0)
            {
                var select = Button("Select in model", primary: false,
                                    l.PerType ? $"Selects every element of the {l.Unset.Count} not set: set it once per type with Edit Type in Properties"
                                              : $"Selects the {l.Unset.Count} not set in Revit: set them together in Properties");
                select.Click += (_, _) => handlers.Select(l.Unset);
                actions.Children.Add(select);
            }
            if (l.Suggestions.Count > 0)
            {
                var accept = Button($"Accept {l.Suggestions.Count}", primary: false,
                                    (SetupSteps.SuggestsLine(l) is { } what ? what + " " : "") + "Writes every suggestion as one undo step.");
                accept.Margin = new W.Thickness(6, 2, 0, 2);
                accept.Click += (_, _) => handlers.Accept(l.Suggestions);
                actions.Children.Add(accept);
            }
            C.DockPanel.SetDock(actions, C.Dock.Right);
            row.Children.Add(actions);
            var words = new C.StackPanel { Margin = new W.Thickness(0, 0, 8, 0) };
            var title = Words(l.Title, StepBits.BodyType);
            title.ToolTip = Tip(l.WhyAsked + (l.Done ? "" : " " + l.IfBlank));
            words.Children.Add(title);
            words.Children.Add(Muted(RoomsMarks.MarkState(l), top: 0));
            row.Children.Add(words);
            list.Children.Add(row);
        }
    }
}
