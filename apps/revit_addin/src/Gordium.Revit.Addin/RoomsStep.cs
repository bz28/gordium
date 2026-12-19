using Gordium.Revit.Reading;
using Gordium.Worker;
using static Gordium.Revit.Addin.SetupControls;
using static Gordium.Revit.Addin.SetupView;
using W = System.Windows;
using C = System.Windows.Controls;
using M = System.Windows.Media;
using S = System.Windows.Shapes;

namespace Gordium.Revit.Addin;

/// <summary>Step 3, Rooms &amp; marks (GOD-21): every room drawn, a tick each where it is used for sleeping. Today's
/// Sleeping rooms tab inside the step frame until GOD-21's second pull request redesigns it. Drawn through
/// <see cref="SetupControls"/>; Gordium.Revit.Reading decides everything.</summary>
internal sealed class RoomsStep : ISetupStep
{
    private readonly SetupControls _c;
    private readonly SetupScreen _screen;
    private readonly SetupDraft _draft;
    private readonly SetupHandlers _do;
    private readonly HashSet<string> _open;
    private readonly C.StackPanel _body = new();
    private bool _drawn;

    internal RoomsStep(SetupControls controls)
    {
        _c = controls;
        _screen = controls.Screen;
        _draft = controls.Draft;
        _do = controls.Do;
        _open = controls.Open;
    }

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

    private C.UIElementCollection Children => _body.Children;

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
                Children.Add(_c.RoomRow(r));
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
}
