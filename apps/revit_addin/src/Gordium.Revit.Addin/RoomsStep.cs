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
/// Step 3 is a short list of cards, one per list: NEEDS YOU first (amber dot, plain name, one line of counts, "Review ›"),
/// then ALL SET (a muted ●, "Show ›"). A card opens its list's own page in place of the cards (ListPages, Ben 2026-12-19): "‹ Back"
/// and its name on top, how many are not answered yet, the one question, the list itself (a bedroom's or unit's one pick, a
/// room's tick chip, an element's menu, a line's suggestions), and its actions pinned at the pane's foot (Accept N picks,
/// Save, Show in model). Back, Esc and the foot's Back close it, every pick kept in the draft; the card then says how many
/// are not saved. Accept and Save write now, as one undo step, and only once written whole return to step 3, which says
/// what was saved. Done is the lines' own rule (ChecklistLine.Done; the rooms: SleepingRooms.LeftBlank), unchanged. Nothing
/// a suggestion proposes is written but by Accept; a tick or pick is the draft's until its list's Save or the last
/// screen's (SleepingRooms.Writes: a No only where the architect says so). A blank says needs review, never pass.
/// </summary>
internal sealed class RoomsStep : ISetupStep
{
    /// <summary>The undo of the chip click a double click began with (RoomChips.Restore, through SetupView.ChipBack), run
    /// by its second press, or null.</summary>
    private static Action? _lastChipClick;

    /// <summary>When <see cref="_lastChipClick"/> was set: a second press counts only within a double click's time of it
    /// (focused review: never a stale chip pressed later, from a keyboard press or a double click begun off any chip).</summary>
    private static long _lastChipClickAt;

    private readonly SetupControls _c;
    private readonly SetupScreen _screen;
    private readonly SetupDraft _draft;
    private readonly SetupHandlers _do;
    private readonly HashSet<string> _open;
    private readonly C.DockPanel _body = new() { LastChildFill = true };
    private readonly C.StackPanel _list = new();
    private bool _drawn;

    /// <summary>The keyboard's place on this draw, taken from the open set once (ListPages): the page's title, or the card
    /// the page closed back to.</summary>
    private readonly bool _focusTitle;
    private readonly string? _focusCard;

    /// <summary>A press anywhere in the page body (its list and the gaps between: a transparent background): a
    /// double click on a chip ends where it began (review rounds 1-3 of GOD-76). Its second press undoes the first wherever
    /// it lands (the chip is drawn again between the two, wider or narrower, and may wrap, leaving the pointer over another
    /// chip or over nothing), and any first press forgets an earlier chip click.</summary>
    private static void ChipSecondPress(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (!SetupPages.SecondClick(e.ClickCount))
        {
            _lastChipClick = null;                        // a first press: only a chip click it makes is undone
            return;
        }
        var undo = _lastChipClick;
        _lastChipClick = null;
        if (undo is not null && RoomChips.WithinDoubleClick(_lastChipClickAt, Environment.TickCount64, RoomChips.DoubleClickWindow(GetDoubleClickTime())))
        {
            e.Handled = true;
            undo();
        }
    }

    /// <summary>The open set, read only (the filter's own reading of it).</summary>
    private IReadOnlySet<string> _seen => _open as IReadOnlySet<string> ?? new HashSet<string>(_open);

    internal RoomsStep(SetupControls controls)
    {
        _c = controls;
        _screen = controls.Screen;
        _draft = controls.Draft;
        _do = controls.Do;
        _open = controls.Open;
        _body.Background = M.Brushes.Transparent;
        _body.PreviewMouseLeftButtonDown += ChipSecondPress;
        // the page open, while its list is still on the screen (a line gone from the model: step 3's cards)
        List = ListPages.Keep(_open, _screen);                // its list gone: forgotten, never reopened unasked (round 2)
        if (SetupPages.Of(_open) == SetupPage.Rooms)
        {
            _focusTitle = List is not null && _open.Remove(ListPages.FocusTitleKey);
            if (_open.FirstOrDefault(k => k.StartsWith(ListPages.FocusCardPrefix, StringComparison.Ordinal)) is { } card)
            {
                _open.Remove(card);
                _focusCard = card[ListPages.FocusCardPrefix.Length..];
            }
        }
    }

    /// <summary>The tags the renders find the parts by.</summary>
    internal const string RoomTag = "setup.rooms_room";
    internal const string LevelTag = "setup.rooms_level";
    internal const string CountTag = "setup.rooms_count";
    internal const string ChipTag = "setup.rooms_chip";
    internal const string MarkTag = "setup.rooms_mark";
    internal const string MarkWhyTag = "setup.rooms_mark_why";
    internal const string AcceptAllTag = ListPages.AcceptTag;

    /// <summary>One room row's height, as the design gives it (28 px).</summary>
    internal const double RowHeight = 28;

    public string Name => SetupPages.Name(SetupPage.Rooms);

    public string Question => SetupPages.Question(SetupPage.Rooms);

    public string SummaryLine => SetupSummary.RoomsLine(_screen);

    public bool Done => SetupSummary.RoomsDone(_screen, _draft);

    public bool NeedsConfirm => false;

    /// <summary>The list whose page is shown, or null for step 3's cards.</summary>
    internal string? List { get; }

    /// <summary>The page's foot (its actions and Back), for the form to pin in place of its own; null on step 3's cards.</summary>
    internal C.Border? PageFoot { get; private set; }

    W.UIElement ISetupStep.Body()
    {
        if (!_drawn)
        {
            _drawn = true;
            // every room on this step is noted as seen (SetupFlow.SeenRooms): Save writes a room's pre-tick (Yes, the
            // stricter answer) or the architect's own choice, never a No unseen
            _draft.SeeRooms(_screen.Rooms);
            if (List is { } key)
                ListPage(Items().First(i => i.Key == key));
            else
                RoomsPage();
        }
        return _body;
    }

    private C.UIElementCollection Children => _list.Children;

    /// <summary>The tags of the new screen's parts (GOD-21's step 3 redesign, Ben 2026-12-19).</summary>
    internal const string NeedsTag = "setup.rooms_needs";
    internal const string SetTag = "setup.rooms_set";
    internal const string ReviewTag = "setup.rooms_review";
    internal const string BlankNoteTag = "setup.rooms_blank_note";
    internal const string MoreSetTag = "setup.rooms_more_set";
    internal const string SelectedTag = "setup.rooms_selected";
    internal const string SavedTag = "setup.rooms_saved";
    internal const string UnsavedTag = "setup.rooms_unsaved";
    internal const string SavedLineTag = "setup.rooms_saved_line";

    /// <summary>The list page's parts' tags.</summary>
    internal const string PageHeadTag = "setup.page_head";
    internal const string PageBackTag = "setup.page_back";
    internal const string PageTitleTag = "setup.page_title";
    internal const string ProgressTag = "setup.page_progress";
    internal const string NeedsOnlyTag = "setup.page_needs_only";
    internal const string SaveListTag = ListPages.SaveTag;
    internal const string PageFootTag = "setup.page_foot";

    /// <summary>The last "Selected N" line drawn (one at a time).</summary>
    private C.TextBlock? _selected;

    /// <summary>The open set's keys: a list's page (ListPages), and the set lines past the first two.</summary>
    internal static string OpenKey(string key) => ListPages.Key(key);
    internal const string MoreSetKey = "rooms.more_set";

    /// <summary>One item of the screen: the sleeping rooms or a mark's line, done or not by the same rule as before
    /// (a line's Done; the rooms: none left blank after Save).</summary>
    private sealed record Item(string Key, string Name, string Tip, bool Done, string Status, ChecklistLine? Line);

    /// <summary>Step 3's items: the rooms Gordium can't read (when there are any), the sleeping rooms, then each mark's
    /// line, with its card's one line of counts.</summary>
    private List<Item> Items()
    {
        var items = new List<Item>();
        // the rooms Gordium can't read (not enclosed, redundant, not placed): first, as what the other lists can't see
        // (a bedroom not enclosed is on none of them), never done while any is left: only fixing it in Revit settles it
        // (GOD-221)
        if (_screen.RoomsNotRead.Count > 0)
            items.Add(new(RoomsNotRead.Key, RoomsNotRead.Name, RoomsNotRead.Tip, false, RoomsNotRead.CardLine(_screen.RoomsNotRead), null));
        // no room drawn: the card says to place them (review round 1: the words were behind a Review never offered)
        items.Add(new(RoomsMarks.SleepingKey, "Sleeping rooms", "Gordium: Sleeping room. " + SleepingRooms.TabSaveLine,
                      RoomsMarks.SleepingDone(_screen.Rooms, _draft),
                      _screen.Rooms.Count > 0 ? RoomsMarks.SleepingLine(_screen.Rooms, _draft)
                      : _screen.RoomsNotRead.Count > 0 ? RoomsNotRead.NoneReadable : RoomsMarks.NoRooms(_screen.Noun), null));
        // a flat tick list (Escape windows, Unit entry doors): the card counts its bedrooms or units with one ticked
        items.AddRange(RoomsMarks.Marks(_screen).Select(l => new Item(l.Key, RoomsMarks.PlainName(l), RoomsMarks.MarkTip(l),
                                                                      l.Done, FlatTicks.Applies(l) ? FlatTicks.CardLine(l, _draft)
                                                                              : l.Done ? RoomsMarks.DoneLine(l)
                                                                              : l.YesNo.Count > 0 || l.Picks.Count > 0 ? ListPages.CardLine(_screen, _draft, l)
                                                                                  : RoomsMarks.NeedsLine(l), l)));
        return items;
    }

    /// <summary>"Check what Gordium read from the model": NEEDS YOU, one card per item not done; ALL SET, each done item
    /// a row, the first two shown and the rest as "N more"; then the line that a blank never passes. A card or row opens
    /// its list's page. Nothing is written here.</summary>
    private void RoomsPage()
    {
        var items = Items();
        var needs = items.Where(i => !i.Done).ToList();
        var done = items.Where(i => i.Done).ToList();
        Children.Add(Muted(RoomsMarks.SubLine(needs.Count, done.Count), top: 0));
        if (ListPages.SavedLine(_open) is { } saved)
        {
            // what the page's Accept or Save wrote, once written whole (never an Undo here: Ctrl+Z, or Undo changes)
            var line = Ink(Words(saved, Caption, wrap: true, top: 8), ListPages.DoneInk);
            line.Tag = SavedLineTag;
            Children.Add(line);
        }
        if (needs.Count > 0)
        {
            Children.Add(Ink(Overline(RoomsMarks.NeedsHeading(needs.Count), top: 16), PanelTokens.TreeNeedsInk));
            foreach (var i in needs)
                Children.Add(Card(i));
        }
        if (done.Count > 0)
        {
            Children.Add(Ink(Overline(RoomsMarks.SetHeading, top: 16), ListPages.DoneInk));
            var showAll = done.Count <= 3 || _open.Contains(MoreSetKey) || done.Skip(2).Any(i => i.Key == _focusCard);
            foreach (var i in showAll ? done : done.Take(2))
                Children.Add(SetLine(i));
            if (!showAll)
            {
                var rest = done.Skip(2).ToList();
                var more = SetRow($"{rest.Count} more", string.Join(" · ", rest.Select(r => r.Name)), "›", null, () => _c.Toggle(MoreSetKey));
                more.Tag = MoreSetTag;
                Children.Add(more);
            }
        }
        var note = Muted(RoomsMarks.BlankNote, top: 16, wrap: true);
        note.Tag = BlankNoteTag;
        Children.Add(note);
        _body.Children.Add(_list);
    }

    /// <summary>The list's page opened from its card.</summary>
    private void Open(string key)
    {
        ListPages.Show(_open, key);
        _do.Redraw();
    }

    /// <summary>The list's page closed: step 3's cards again, every pick kept in the draft.</summary>
    private void Close()
    {
        ListPages.Close(_open);
        _do.Redraw();
    }

    /// <summary>A card's "N unsaved picks" line, or null.</summary>
    private string? Unsaved(Item i) => ListPages.UnsavedWords(_screen, _draft, i.Key);

    /// <summary>A needs-you card, the whole card one button to its page: amber dot, plain name (the mark's own on hover),
    /// one line of counts, any answers not saved, "Review ›".</summary>
    private C.Button Card(Item i)
    {
        var card = new C.DockPanel { LastChildFill = true, Tag = NeedsTag };
        var go = Ink(Words("Review ›", Body, semibold: true), PanelTokens.Accent);
        go.VerticalAlignment = W.VerticalAlignment.Center;
        C.DockPanel.SetDock(go, C.Dock.Right);
        card.Children.Add(go);
        var dot = new S.Ellipse { Width = 8, Height = 8, Margin = new W.Thickness(0, 0, 8, 0), VerticalAlignment = W.VerticalAlignment.Center };
        dot.SetResourceReference(S.Shape.FillProperty, PanelTokens.TreeNeeds);          // the tree's Needs you amber
        C.DockPanel.SetDock(dot, C.Dock.Left);
        card.Children.Add(dot);
        var words = new C.StackPanel { Margin = new W.Thickness(0, 0, 8, 0) };
        words.Children.Add(Words(i.Name, Body, semibold: true, wrap: true));
        words.Children.Add(Muted(i.Status, top: 0, wrap: true));
        var unsaved = Unsaved(i);
        if (unsaved is not null)
        {
            var u = Ink(Words(unsaved, Caption, wrap: true), PanelTokens.StatusReview);
            u.Tag = UnsavedTag;
            words.Children.Add(u);
        }
        card.Children.Add(words);
        var l = i.Line;
        var button = RowButton(card, PanelTokens.BgHover, PanelTokens.BgSelected, new W.Thickness(0, 8, 0, 0));
        button.Tag = ReviewTag;
        button.ToolTip = Tip(i.Tip + (l is { Notes.Count: > 0 } ? Environment.NewLine + string.Join(Environment.NewLine, l.Notes) : ""));
        W.Automation.AutomationProperties.SetName(button, $"{i.Name}: {i.Status}{(unsaved is null ? "" : ", " + unsaved)}. Review");
        button.Click += (_, _) => Open(i.Key);
        Focus(button, i.Key == _focusCard);
        return button;
    }

    /// <summary>A done item's row: a muted ●, the plain name over its count (any answers not saved under it), "Show ›" to its page.</summary>
    private C.Button SetLine(Item i)
    {
        var unsaved = Unsaved(i);
        var head = SetRow(i.Name, i.Status, "Show ›", unsaved, () => Open(i.Key));
        head.Tag = SetTag;
        head.ToolTip = Tip(i.Tip);
        W.Automation.AutomationProperties.SetName(head, $"{i.Name}: {i.Status}{(unsaved is null ? "" : ", " + unsaved)}. Show");
        Focus(head, i.Key == _focusCard);
        return head;
    }

    /// <summary>The keyboard given to <paramref name="e"/> once it is laid out, when <paramref name="now"/>.</summary>
    private static void Focus(W.FrameworkElement e, bool now)
    {
        if (now)
            e.Loaded += (_, _) => e.Focus();
    }

    /// <summary>A list's own page: its question, the list, and its actions in the foot (<see cref="PageFoot"/>). A needs
    /// item shows what it still needs; a done one what is set, each changeable as on the needs page.</summary>
    private void ListPage(Item i)
    {
        var l = i.Line;
        var needs = !i.Done;
        _foot = new C.WrapPanel();
        W.UIElement content =
            i.Key == RoomsNotRead.Key ? NotRead()
            : l is null ? RoomsInside(needs)
            : FlatTicks.Applies(l) ? Flat(l)
            : l.YesNo.Count > 0 ? Ticks(TickBoxes.Of(l, _draft), l, needs)
            : l.Picks.Count > 0 ? Picks(l, needs)
            : l.Suggestions.Count > 0 ? Review(l)
            : needs ? Unset(l)
            : Saved(l);
        Children.Add(content);
        _body.Children.Add(_list);
        PageFoot = l is not null && FlatTicks.Applies(l) ? FlatFoot(i, l) : Foot(i);
        // the foot is pinned outside the page body, and the first chip click can redraw it taller (a Save or a statement
        // button added, wrapping in a narrow pane) over the list's bottom: a double click's second press landing on it
        // still undoes the chip click, and never presses a foot button (an All No or a Save the architect never chose:
        // orchestrator review round 2 of GOD-76). Its own surface fill (bg.surface, Foot / FlatFoot) makes it hit-testable
        PageFoot.PreviewMouseLeftButtonDown += FootPress;
    }

    /// <summary>A press on a list page's foot: an armed double click's second press undoes the chip click
    /// (<see cref="ChipSecondPress"/>); any other second press is never taken by a foot button (as the form footer's Back and
    /// Continue: SetupView.SecondClickIgnored).</summary>
    private static void FootPress(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        ChipSecondPress(sender, e);
        if (!e.Handled && SetupPages.SecondClick(e.ClickCount))
            e.Handled = true;
    }

    /// <summary>The page's head: "‹ Back" and the list's name on one line (the name a heading, the keyboard's on opening),
    /// then how many are not answered yet and, on a long list, "Hide answered".</summary>
    internal C.StackPanel PageHead()
    {
        var i = Items().First(x => x.Key == List);
        var head = new C.StackPanel { Tag = PageHeadTag, Margin = new W.Thickness(0, 8, 0, 0) };
        var top = new C.DockPanel { LastChildFill = true };
        var back = Ghost(Button("‹ Back", primary: false, $"Back to {SetupPages.Name(SetupPage.Rooms)}; your picks are kept until you save them"));
        back.Tag = PageBackTag;
        back.Margin = new W.Thickness(-8, 0, 8, 0);            // the arrow on the form's left edge, its hover round it
        back.Click += (_, _) => Close();
        W.Automation.AutomationProperties.SetName(back, "Back to " + SetupPages.Name(SetupPage.Rooms));
        C.DockPanel.SetDock(back, C.Dock.Left);
        top.Children.Add(back);
        var title = Words(i.Name, "type.title", semibold: true, wrap: true);
        title.Tag = PageTitleTag;
        title.VerticalAlignment = W.VerticalAlignment.Center;
        title.Focusable = true;                                 // the keyboard lands here as the page opens
        W.Automation.AutomationProperties.SetHeadingLevel(title, W.Automation.AutomationHeadingLevel.Level2);
        Focus(title, _focusTitle);
        top.Children.Add(title);
        head.Children.Add(top);
        // a chip page's task under its heading, its Yes / No / not answered counts beside "Hide answered" (GOD-76)
        var chips = ChipList(i);
        if (chips is not null)
        {
            var ask = Words(TickBoxes.Ask(chips.Key), Body, wrap: true, top: 4);
            ask.Tag = AskTag;
            head.Children.Add(ask);
        }
        var (need, total) = ListPages.Counts(_screen, _draft, i.Key);
        var line = new C.DockPanel { LastChildFill = true, Margin = new W.Thickness(0, 8, 0, 0) };
        if (total > ListPages.FilterAbove && (need > 0 || _open.Contains(ListPages.NeedsOnlyKey)) && i.Key != RoomsNotRead.Key)
        {
            var only = new ClickTick
            {
                Content = Words(ListPages.NeedsOnly, Caption), IsChecked = _open.Contains(ListPages.NeedsOnlyKey), Tag = NeedsOnlyTag,
                VerticalAlignment = W.VerticalAlignment.Center, Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = "Hides what is answered; nothing is changed or written",
            };
            only.Click += (_, _) => _c.Toggle(ListPages.NeedsOnlyKey);
            C.DockPanel.SetDock(only, C.Dock.Right);
            line.Children.Add(only);
        }
        // the page's one count of what is not answered (its amber line says only what that leaves); a flat tick list's
        // how many bedrooms (or units) have one ticked (Ben, 2026-12-20)
        // the Escape openings page counts what is not answered, as the design's "14 of 36 not answered" (Ben, 2026-12-21),
        // its bedrooms' line in the page under the pre-tick line
        var progress = Muted(i.Key == RoomsNotRead.Key ? RoomsNotRead.CardLine(_screen.RoomsNotRead)
                             : i.Key == RoomsMarks.SleepingKey && _screen.Rooms.Count == 0 ? RoomsNotRead.NothingToAnswer // the page says why
                             : chips is not null ? RoomChips.CountWords(chips)
                             : i.Line is { } fl && FlatTicks.Applies(fl) && !FlatTicks.Split(fl) && FlatTicks.Header(fl, _draft) is { } counted ? counted
                             : ListPages.Progress(need, total), top: 0, wrap: true);
        progress.Tag = ProgressTag;
        line.Children.Add(progress);
        head.Children.Add(line);
        return head;
    }

    /// <summary>The page's chips (the sleeping rooms, Locked rooms, Rooms you pass through), or null for any other list.</summary>
    private TickList? ChipList(Item i) =>
        i.Line is null ? (i.Key == RoomsMarks.SleepingKey && _screen.Rooms.Count > 0 ? TickBoxes.Sleeping(_screen.Rooms, _draft) : null)
        : i.Line.YesNo.Count > 0 && !FlatTicks.Applies(i.Line) ? TickBoxes.Of(i.Line, _draft) : null;

    /// <summary>Whether the page shows only what is not answered (its filter on).</summary>
    private bool NeedsOnly => List is not null && _open.Contains(ListPages.NeedsOnlyKey);

    /// <summary>The page's actions as its content made them, for the foot.</summary>
    private C.WrapPanel _foot = new();

    /// <summary>The page's foot, pinned: the one primary action (Accept, else Save, else the statement; nothing left to
    /// answer, "Done"), every other a text button. Back is the head's alone (walkthrough test16: Back shown twice).</summary>
    private C.Border Foot(Item i)
    {
        var line = new C.WrapPanel { Tag = PageFootTag };
        var back = Button("Back", primary: false, $"Back to {SetupPages.Name(SetupPage.Rooms)}; your picks are kept until you save them");
        back.Tag = BackTag;
        back.Padding = new W.Thickness(10, 0, 10, 1);
        back.Margin = new W.Thickness(0, 0, 8, 0);
        back.Click += (_, _) => Close();
        line.Children.Add(back);
        // this list's own answers not saved: its Save writes them now (exactly its share of Save and check's)
        // the rooms' Save counts the rooms it marks (Gordium's pre-ticks with the architect's own: "Save 4 rooms"); any
        // other list's, the architect's own answers (a bedroom's pick one, however many windows it writes)
        var sleeping = i.Key == RoomsMarks.SleepingKey;
        var unsaved = sleeping ? ListPages.Writes(_screen, _draft, i.Key).Count : ListPages.Unsaved(_screen, _draft, i.Key);
        // the page's Accept writes its own answers too (walkthrough test16): said on it, no Save beside it
        var accepting = _foot.Children.OfType<C.Button>().FirstOrDefault(x => Equals(x.Tag, AcceptAllTag));
        if (unsaved > 0 && accepting is { Content: string acceptWords })
        {
            accepting.Content = ListPages.AcceptLabel(acceptWords, _screen, _draft, i.Key);
            // a screen reader says the label as shown (review round 2 of the walkthrough fixes: it kept "Accept all 14")
            System.Windows.Automation.AutomationProperties.SetName(accepting, (string)accepting.Content);
            if (accepting.ToolTip is C.ToolTip { Content: C.TextBlock { Text: var said } } t)
                t.Content = new C.TextBlock { Text = ListPages.AcceptTip(said, _screen, _draft, i.Key), TextWrapping = W.TextWrapping.Wrap, MaxWidth = 360 };
            else if (accepting.ToolTip is string plain)
                accepting.ToolTip = ListPages.AcceptTip(plain, _screen, _draft, i.Key);
        }
        else if (unsaved > 0)
        {
            var (picks, answers) = ListPages.UnsavedParts(_screen, _draft, i.Key);
            var said = sleeping ? ListPages.Count(unsaved, "room") : ListPages.PartsWords(picks, answers);
            // the rooms' Save said as the form's foot says it ("Marks 4 rooms as sleeping rooms."): a pre-tick is written Yes
            var save = Button($"Save {said}", primary: false,
                              i.Key == RoomsMarks.SleepingKey && SleepingRooms.SaveWords(_screen.Rooms, _draft) is { } marks
                                  ? marks + " Written to the model now, as one undo step."
                                  : $"Writes your {said} on this page to the model now, as one undo step");
            save.Tag = SaveListTag;
            save.Click += (_, _) => _do.SaveList(i.Key, i.Name);   // the words counted from what is written (SavedNow)
            _foot.Children.Insert(0, save);
        }
        var actions = _foot.Children.OfType<C.Button>().ToList();
        _foot.Children.Clear();
        // one primary, an answer's (Accept, Save, the unticked ones are No); none left to answer, "Done" (going back) is,
        // never "Show in model" (Ben, 2026-12-19)
        var primary = ListPages.Primary(actions.Select(b => b.Tag as string).ToList()) is { } tag ? actions.First(b => Equals(b.Tag, tag)) : null;
        if (ListPages.BackIsDone(primary is null, ListPages.Counts(_screen, _draft, i.Key).Need))
        {
            back.Content = ListPages.Done;
            back.ToolTip = $"Back to {SetupPages.Name(SetupPage.Rooms)}: nothing on this page is left to accept";
            back.SetResourceReference(W.FrameworkElement.StyleProperty, "button.primary");
        }
        else
            line.Children.Remove(back);                       // the head's "‹ Back" is the page's one Back (walkthrough test16)
        foreach (var b in actions.OrderBy(b => ReferenceEquals(b, primary) ? 0 : 1))
        {
            if (ReferenceEquals(b, primary))
            {
                b.SetResourceReference(W.FrameworkElement.StyleProperty, "button.primary");
                b.Padding = new W.Thickness(10, 0, 10, 1);
                b.Margin = new W.Thickness(0, 0, 8, 0);
            }
            else
            {
                Ghost(b);
                b.Margin = new W.Thickness(0, 0, 4, 0);
            }
            line.Children.Add(b);
        }
        var foot = new C.Border { Child = line, BorderThickness = new W.Thickness(0, 1, 0, 0), Padding = new W.Thickness(12, 8, 12, 8), Tag = FootTag };
        foot.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgSurface);
        foot.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.Line);
        return foot;
    }

    /// <summary>A line's Review, on its page: what it is and that nothing is saved until accepted, each suggestion with
    /// its basis and its own Accept, the line's notes, and that one with no suggestion stays needs review; Accept all and
    /// Show in model in the foot.</summary>
    private W.UIElement Review(ChecklistLine l)
    {
        var inside = new C.StackPanel { Margin = new W.Thickness(0, 8, 0, 8), Tag = MarkWhyTag };
        inside.Children.Add(Muted(l.WhyAsked + " " + RoomsMarks.NothingSaved, top: 0, wrap: true));
        var taken = ListPages.NotAnswered(_screen, _draft, l.Key, l.Suggestions);
        var all = Button(RoomsMarks.AcceptAll(taken.Count), primary: true,
                         (SetupSteps.SuggestsLine(l) is { } what ? what + " " : "") + "Writes every suggestion listed here as one undo step.");
        all.Tag = AcceptAllTag;
        // counted as written (one per element and mark: SetupWrites.Accept), never one the architect answered
        all.Click += (_, _) => _do.AcceptList(l.Key, taken, ListPages.AcceptSaid(_screen, _draft, l.Key, taken, 0, SetupWrites.Accept(taken).Count, RoomsMarks.PlainName(l)));
        _foot.Children.Add(all);
        if (l.Unset.Count > 0)
            _foot.Children.Add(ShowButton(l.Unset, inside, n => RoomsMarks.SelectedLine(l, n), $"Selects the {l.Unset.Count} not set in Revit"));
        // each suggestion with what it rests on, no Accept of its own: the foot's Accept all is the page's one (Ben)
        foreach (var sug in l.Suggestions)
        {
            var row = new C.StackPanel { Margin = new W.Thickness(0, 8, 0, 0), Tag = SuggestionTag };
            row.Children.Add(Words($"{RoomNames.NormalCase(sug.Label)}: {sug.Words}", Caption, semibold: true, wrap: true));
            row.Children.Add(Muted("Based on: " + sug.Basis, wrap: true));
            inside.Children.Add(row);
        }
        foreach (var n in l.Notes.Concat(l.Sources))      // each set one's source after the notes (GOD-74)
            inside.Children.Add(Muted(n, top: 4, wrap: true));
        // what a blank leaves (the Why fold's words; each suggestion's caveats are in its basis above: never listed twice)
        if (!l.Done)
            inside.Children.Add(Muted(l.IfBlank, top: 8, wrap: true));
        inside.Children.Add(Ink(Words(RoomsMarks.NoSuggestionNote, Caption, wrap: true, top: 8), PanelTokens.StatusReview));
        return inside;
    }

    /// <summary>A line Gordium has nothing to suggest for, on its page: why it is asked, its notes, what a blank leaves;
    /// Show in model in the foot selects what isn't set, to set together in Properties.</summary>
    private W.UIElement Unset(ChecklistLine l)
    {
        var inside = new C.StackPanel { Margin = new W.Thickness(0, 8, 0, 8), Tag = MarkWhyTag };
        inside.Children.Add(Muted(l.WhyAsked, top: 0, wrap: true));
        foreach (var n in l.Notes.Concat(l.Sources))      // each set one's source after the notes (GOD-74)
            inside.Children.Add(Muted(n, top: 4, wrap: true));
        // what its count counts, named (never a count over an empty page)
        for (var n = 0; n < l.UnsetNames.Count; n++)
        {
            var row = Words(l.UnsetNames[n], Body, wrap: true, top: 4);
            row.Tag = UnsetNameTag;
            if (n < l.UnsetTags.Count && l.UnsetTags[n] is { } said)
            {
                // its tag beside it, where the architect reads the type ("Test stamp", "To confirm": GOD-74 live re-check)
                var named = new C.WrapPanel { Margin = new W.Thickness(0, 4, 0, 0) };
                row.Margin = new W.Thickness(0, 0, 8, 0);
                named.Children.Add(row);
                named.Children.Add(TypeTag(said));
                inside.Children.Add(named);
            }
            else
                inside.Children.Add(row);
        }
        inside.Children.Add(Muted(l.IfBlank, top: 8, wrap: true));
        if (l.Unset.Count > 0)
            _foot.Children.Add(ShowButton(l.Unset, inside, n => RoomsMarks.SelectedLine(l, n),
                l.PerType ? $"Selects every element of the types not set ({l.Unset.Count}): set it once per type with Edit Type in Properties"
                          : $"Selects the {l.Unset.Count} not set in Revit: set them together in Properties"));
        return inside;
    }

    /// <summary>A small tag beside an unset type's name (<see cref="ChecklistLine.UnsetTags"/>), as a done line's saved tags look.</summary>
    internal const string UnsetTypeTag = "unset-type-tag";

    private static C.Border TypeTag(string said)
    {
        var tag = new C.Border { CornerRadius = new W.CornerRadius(10), Padding = new W.Thickness(8, 1, 8, 1), Child = Words(said, Caption),
                                 VerticalAlignment = W.VerticalAlignment.Center, Tag = UnsetTypeTag };
        tag.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgSelected);
        return tag;
    }

    /// <summary>"Show in model": selects <paramref name="ids"/> in Revit, then says what it selected at the foot of
    /// <paramref name="under"/> (one such line at a time; said there, never at the pane's top).</summary>
    private C.Button ShowButton(IReadOnlyList<string> ids, C.Panel under, Func<int, string> said, string tip)
    {
        var sel = Button(ShowInModel, primary: false, tip);
        sel.Click += (_, _) => _do.SelectHere(ids, n => Said(under, said(n), SetupSteps.SelectedWords(n, opened: false)));
        return sel;
    }

    /// <summary>The line said under a page after Show in model, in place of the one before.</summary>
    private void Said(C.Panel under, string said, string? tip = null)
    {
        if (_selected is { } old)
            (old.Parent as C.Panel)?.Children.Remove(old);
        var words = Muted(said, top: 4, wrap: true);
        words.Tag = SelectedTag;
        if (tip is not null)
            words.ToolTip = Tip(tip);
        under.Children.Add(words);
        _selected = words;
    }

    /// <summary>A done line with nothing to change here, on its page: its saved values as small tags (only what the marks
    /// hold: a blank is never counted); Show in model in the foot selects the elements holding them.</summary>
    private W.UIElement Saved(ChecklistLine l)
    {
        var inside = new C.StackPanel { Margin = new W.Thickness(0, 8, 0, 8), Tag = SavedTag };
        inside.Children.Add(Muted(l.WhyAsked, top: 0, wrap: true));
        // its notes too, as on the needs page: each confirmed clear opening's source, seen once every type is confirmed
        // (GOD-74: "each confirmed type shows its source")
        foreach (var n in l.Notes.Concat(l.Sources))      // each set one's source after the notes (GOD-74)
            inside.Children.Add(Muted(n, top: 4, wrap: true));
        var tags = new C.WrapPanel { Margin = new W.Thickness(0, 8, 0, 0) };
        foreach (var v in l.Saved)
        {
            var tag = new C.Border { CornerRadius = new W.CornerRadius(10), Padding = new W.Thickness(8, 2, 8, 2), Margin = new W.Thickness(0, 0, 8, 8),
                                     Child = Words(RoomsMarks.SavedTag(v), Caption) };
            tag.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgSelected);
            tags.Children.Add(tag);
        }
        inside.Children.Add(tags);
        // already set: the line says what was selected, never to set them (review round 2)
        if (l.SavedIds.Count > 0)
            _foot.Children.Add(ShowButton(l.SavedIds, inside, n => RoomsMarks.SelectedSavedLine(l, n), $"Selects the {l.SavedIds.Count} holding these values in Revit"));
        return inside;
    }

    /// <summary>One row of ALL SET, on the cards' grid: a muted ● at the left edge, the name over its count,
    /// <paramref name="go"/> at the right edge; the whole row a button, its hover a fill.</summary>
    private static C.Button SetRow(string name, string count, string go, string? unsaved, Action click)
    {
        var row = new C.DockPanel { LastChildFill = true };
        var right = Ink(Words(go, Body), PanelTokens.TextMuted);
        right.VerticalAlignment = W.VerticalAlignment.Center;
        C.DockPanel.SetDock(right, C.Dock.Right);
        row.Children.Add(right);
        var tick = Ink(Words("●", Body, semibold: true), ListPages.DoneInk);   // never ✓ or green: a measured pass's alone
        tick.Width = 16;
        tick.VerticalAlignment = W.VerticalAlignment.Top;
        C.DockPanel.SetDock(tick, C.Dock.Left);
        row.Children.Add(tick);
        var words = new C.StackPanel { Margin = new W.Thickness(0, 0, 8, 0) };
        words.Children.Add(Words(name, Body, wrap: true));
        words.Children.Add(Muted(count, top: 0, wrap: true));
        if (unsaved is not null)
        {
            var u = Ink(Words(unsaved, Caption, wrap: true), PanelTokens.StatusReview);
            u.Tag = UnsavedTag;
            words.Children.Add(u);
        }
        row.Children.Add(words);
        var button = RowButton(row, null, PanelTokens.BgHover, new W.Thickness(0, 4, 0, 0));
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>A whole row as one button (a card, an ALL SET row): its fill (<paramref name="fill"/>, or none), a
    /// stronger fill on hover, WPF's own dashes showing the keyboard's focus.</summary>
    private static C.Button RowButton(W.UIElement content, string? fill, string hover, W.Thickness margin)
    {
        var face = new W.FrameworkElementFactory(typeof(C.Border));
        face.SetValue(C.Border.BackgroundProperty, new W.TemplateBindingExtension(C.Control.BackgroundProperty));
        face.SetValue(C.Border.CornerRadiusProperty, new W.CornerRadius(6));
        face.SetValue(C.Border.PaddingProperty, new W.Thickness(12, 8, 12, 8));
        face.AppendChild(new W.FrameworkElementFactory(typeof(C.ContentPresenter)));
        var button = new C.Button
        {
            Content = content, Template = new C.ControlTemplate(typeof(C.Button)) { VisualTree = face },
            HorizontalAlignment = W.HorizontalAlignment.Stretch, HorizontalContentAlignment = W.HorizontalAlignment.Stretch,
            Cursor = System.Windows.Input.Cursors.Hand, Margin = margin, Background = M.Brushes.Transparent,
        };
        void Rest()
        {
            if (fill is null)
                button.Background = M.Brushes.Transparent;
            else
                button.SetResourceReference(C.Control.BackgroundProperty, fill);
        }
        Rest();
        button.MouseEnter += (_, _) => button.SetResourceReference(C.Control.BackgroundProperty, hover);
        button.MouseLeave += (_, _) => Rest();
        return button;
    }

    /// <summary>A button drawn as text (a secondary action): the accent's words, no box, a light fill on hover, WPF's own
    /// dashes showing the keyboard's focus; dimmed while disabled.</summary>
    private static C.Button Ghost(C.Button b)
    {
        var face = new W.FrameworkElementFactory(typeof(C.Border));
        face.SetValue(C.Border.BackgroundProperty, new W.TemplateBindingExtension(C.Control.BackgroundProperty));
        face.SetValue(C.Border.PaddingProperty, new W.TemplateBindingExtension(C.Control.PaddingProperty));
        face.SetValue(C.Border.CornerRadiusProperty, new W.CornerRadius(4));
        var presenter = new W.FrameworkElementFactory(typeof(C.ContentPresenter));
        presenter.SetValue(W.FrameworkElement.VerticalAlignmentProperty, W.VerticalAlignment.Center);
        face.AppendChild(presenter);
        b.ClearValue(W.FrameworkElement.StyleProperty);
        b.Template = new C.ControlTemplate(typeof(C.Button)) { VisualTree = face };
        b.Background = M.Brushes.Transparent;
        b.BorderThickness = new W.Thickness(0);
        b.Padding = new W.Thickness(8, 4, 8, 4);
        b.Cursor = System.Windows.Input.Cursors.Hand;
        b.SetResourceReference(C.Control.ForegroundProperty, PanelTokens.Accent);
        b.MouseEnter += (_, _) => b.SetResourceReference(C.Control.BackgroundProperty, PanelTokens.BgHover);
        b.MouseLeave += (_, _) => b.Background = M.Brushes.Transparent;
        b.IsEnabledChanged += (_, _) => b.Opacity = b.IsEnabled ? 1 : 0.5;
        return b;
    }

    /// <summary>The sleeping rooms as tick boxes (<see cref="Ticks"/>), each as SleepingRooms ticks it, with the count
    /// line; or, with no room drawn, what to do.</summary>
    private W.UIElement RoomsInside(bool needs)
    {
        if (_screen.Rooms.Count == 0)
        {
            var none = new C.StackPanel { Margin = new W.Thickness(0, 8, 0, 8) };
            // every room one Gordium can't read: said so as the list's note is, never "no rooms are drawn yet" (GOD-221)
            if (RoomsNotRead.SleepingNote(_screen.RoomsNotRead.Count) is { } unread)
            {
                var note = Ink(Words(unread, Caption, wrap: true), PanelTokens.StatusReview);
                note.Tag = NotReadNoteTag;
                none.Children.Add(note);
            }
            else
                none.Children.Add(Muted(RoomsMarks.NoRooms(_screen.Noun), top: 0, wrap: true));
            return none;
        }
        return Ticks(TickBoxes.Sleeping(_screen.Rooms, _draft), _screen.Lines.FirstOrDefault(x => x.Key == SetupSteps.SleepingRoomsKey), needs);
    }

    /// <summary>The rooms Gordium can't read, on their page (GOD-221): each by its name and level, what is wrong and what
    /// to do, and what it leaves; the other rooms only in schedules counted; Show in model in the foot selects those on a
    /// plan. Nothing here is answered: each stays to review until it is fixed in Revit.</summary>
    private W.UIElement NotRead()
    {
        var inside = new C.StackPanel { Margin = new W.Thickness(0, 8, 0, 8), Tag = NotReadTag };
        foreach (var r in _screen.RoomsNotRead)
        {
            var row = new C.StackPanel { Margin = new W.Thickness(0, 8, 0, 0), Tag = NotReadRoomTag };
            row.Children.Add(Words($"{r.Name} · {r.Level ?? RoomsMarks.NoLevel}", Body, semibold: true, wrap: true));
            row.Children.Add(Ink(Words(r.Line, Caption, wrap: true), PanelTokens.StatusReview));
            row.Children.Add(Muted(r.Leaves, top: 0, wrap: true));
            W.Automation.AutomationProperties.SetName(row, $"{r.Name}, {r.Level ?? RoomsMarks.NoLevel}. {r.Line} {r.Leaves}");
            inside.Children.Add(row);
        }
        if (RoomsNotRead.OthersLine(_screen.OthersUnplaced) is { } others)
            inside.Children.Add(Muted(others, top: 12, wrap: true));
        var ids = _screen.RoomsNotRead.Where(r => r.Selectable).Select(r => r.Id).ToList();
        var notPlaced = _screen.RoomsNotRead.Count - ids.Count;
        if (ids.Count > 0)
        {
            // selected with their tags and zoomed to on their plan (GOD-236: a room with no outline highlights nothing)
            var sel = Button(ShowInModel, primary: false, $"Selects the {(ids.Count == 1 ? "room" : $"{ids.Count} rooms")} in Revit and zooms to {(ids.Count == 1 ? "it" : "them")}, to fix there");
            sel.Click += (_, _) => _do.ShowRoomsHere(ids, shown => Said(inside, RoomsNotRead.ShownLine(shown, notPlaced), RoomsNotRead.ShownTip(shown.PropertiesOpened)));
            _foot.Children.Add(sel);
        }
        else
            inside.Children.Add(Muted(RoomsNotRead.NoneSelectable(notPlaced), top: 8, wrap: true));
        return inside;
    }

    /// <summary>The tags of the rooms-not-read page's parts (GOD-221).</summary>
    internal const string NotReadTag = "setup.not_read";
    internal const string NotReadRoomTag = "setup.not_read_room";
    internal const string NotReadNoteTag = "setup.not_read_note";

    /// <summary>The tags of the tick boxes' parts (GOD-21 idea 2).</summary>
    internal const string TicksTag = "setup.ticks";
    internal const string NotAnsweredTag = "setup.ticks_not_answered";
    internal const string AllNoTag = ListPages.AllNoTag;
    internal const string TakeBackTag = "setup.ticks_take_back";
    internal const string NoTag = "setup.ticks_no";
    internal const string SuggestedTag = "setup.ticks_suggested";
    internal const string NoneMarkedTag = "setup.ticks_none_marked";
    internal const string BlankTag = "setup.ticks_blank";

    /// <summary>A per-room Yes / No line, on its page (Ben, 2026-12-19: no drop-down): its rooms as chips under level
    /// labels, each answered on the chip (GOD-76: a click Yes, a second click clears it, Mark No or a right-click No;
    /// <see cref="Box"/>). An unanswered one is never written, never read as No. The statement and Show in model in the foot;
    /// "Hide answered" hides what is answered (never what a button covers: the statement covers only boxes not answered,
    /// all shown). The windows and doors are flat tick lists of their own (<see cref="Flat"/>).</summary>
    private W.UIElement Ticks(TickList list, ChecklistLine? line, bool needs)
    {
        var inside = new C.StackPanel { Margin = new W.Thickness(0, 8, 0, 8), Tag = TicksTag };   // its ask: the head's (GOD-76)
        foreach (var (level, all) in TickBoxes.Levels(list))
        {
            var boxes = all.Where(b => ListPages.Shown(_seen, b.Id, ListPages.Needs(b))).ToList();
            if (boxes.Count == 0)
                continue;
            var label = Ink(Words(level, Caption, semibold: true, top: 8), PanelTokens.TextMuted);
            label.Tag = LevelTag;
            inside.Children.Add(label);
            var chips = new C.WrapPanel { Margin = new W.Thickness(0, 4, 0, 0) };
            foreach (var b in boxes)
                chips.Children.Add(Box(list, b));
            inside.Children.Add(chips);
            // a saved Yes clicked: nothing changed, how to change it said (GOD-76: a blank can't be written over it), in
            // its own level's block, under the chip clicked (the Revit eval: below every level, it was screens away)
            foreach (var held in RoomChips.HeldIn(all, _seen))
            {
                var note = Muted(RoomChips.HeldWords(RoomNames.NormalCase(held.Name)), top: 4, wrap: true);
                note.Tag = HeldTag;
                inside.Children.Add(note);
            }
        }
        if (list.Boxes.Count > 0)
            inside.Children.Add(ChipLegend(list));            // one key for every page's chips
        // the amber line: what a chip not answered leaves (its count is the head's, said once)
        if (list.NotAnswered > 0)
        {
            var amber = new C.Border { CornerRadius = new W.CornerRadius(4), Padding = new W.Thickness(10, 6, 10, 6), Margin = new W.Thickness(0, 8, 0, 0), Tag = NotAnsweredTag };
            amber.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.StatusReviewFill);
            amber.Child = Ink(Words(ListPages.ChipsWhy, Caption, wrap: true), PanelTokens.StatusReview);
            W.Automation.AutomationProperties.SetName(amber, ListPages.ChipsWhy);
            inside.Children.Add(amber);
        }
        var buttons = _foot;                                   // the page's foot (Foot: one primary, the rest text)
        var covers = TickBoxes.Covers(list, _open);
        if (covers.Count > 0)
        {
            var no = Button(TickBoxes.AllNo, primary: false, TickBoxes.AllNoTip(covers.Count, 0));
            no.Tag = AllNoTag;
            var ids = covers.Select(b => b.Id).ToList();       // exactly the boxes this draw shows not answered
            no.Click += (_, _) => _do.StateNo(list.Key, ids);
            buttons.Children.Add(no);
        }
        if (Stated(list, line))
        {
            var back = Button(TickBoxes.TakeBack, primary: false, "Every room “The unticked ones are No” marked goes back to not answered");
            back.Tag = TakeBackTag;
            back.Click += (_, _) => _do.TakeBackNo(list.Key);
            buttons.Children.Add(back);
        }
        var select = needs ? line?.Unset ?? [] : line?.SavedIds ?? [];
        if (select.Count > 0)
            buttons.Children.Add(ShowButton(select, inside,
                n => needs && line is not null ? RoomsMarks.SelectedLine(line, n) : line is not null ? RoomsMarks.SelectedSavedLine(line, n) : RoomsMarks.NoneFound,
                needs ? $"Selects the {select.Count} not set in Revit" : $"Selects the {select.Count} holding these values in Revit"));
        if (list.Key == RoomsMarks.SleepingKey && SleepingRooms.LeftOutWords(_screen.Rooms, _draft) is { } leftOut)
            inside.Children.Add(Muted(leftOut, top: 4));        // the rooms the button leaves out, named (their names say sleeping)
        // the rooms not on this list because Gordium can't read them: a bedroom never just vanishes (GOD-221)
        if (list.Key == RoomsMarks.SleepingKey && RoomsNotRead.SleepingNote(_screen.RoomsNotRead.Count) is { } unread)
        {
            var note = Ink(Words(unread, Caption, wrap: true, top: 8), PanelTokens.StatusReview);
            note.Tag = NotReadNoteTag;
            inside.Children.Add(note);
        }
        return inside;
    }

    /// <summary>The flat tick lists' parts' tags (Ben, 2026-12-20).</summary>
    internal const string FlatTag = "setup.flat";
    internal const string FlatRowTag = "setup.flat_row";
    internal const string FlatBoxTag = "setup.flat_box";
    internal const string FlatLabelTag = "setup.flat_label";
    internal const string PreTickTag = "setup.flat_pre_ticked";
    internal const string SaveRuleTag = "setup.flat_save_rule";
    internal const string ConfirmTag = "setup.flat_confirm";
    internal const string ConfirmTextTag = "setup.flat_confirm_text";
    internal const string ConfirmSaveTag = "setup.flat_confirm_save";
    internal const string GoBackTag = "setup.flat_go_back";
    internal const string NoListTag = "setup.flat_no_list";
    private const string NoListSuffix = ":nos";
    internal const string PageSaveTag = ListPages.PageSaveTag;
    internal const string DropTag = "setup.flat_drop";
    internal const string DropLabelTag = "setup.flat_drop_label";

    /// <summary>A drop-down list's closed-box words: what is ticked in it, or "None ticked".</summary>
    internal const string DropSaysTag = "setup.flat_drop_says";

    /// <summary>A drop-down list's closed-box count of rows not answered ("12 not answered"), drawn whole.</summary>
    internal const string DropBlankTag = "setup.flat_drop_blank";
    internal const string DropListTag = "setup.flat_drop_list";
    internal const string NoneOfTheseTag = "setup.flat_none_of_these";
    internal const string BedroomsTag = "setup.flat_bedrooms";

    /// <summary>The open set's key of a drop-down list folded shut (each opens by default, as the design draws them).</summary>
    internal static string DropKey(string line, string list) => $"{ListPages.FoldPrefix}{line}:{list}";

    /// <summary>The Escape windows or Unit entry doors page as one flat tick list (Ben, 2026-12-20): one line saying what
    /// Gordium pre-ticked, then every window (or door) asked in one flat list in apartment order, a bedroom's together, each
    /// a tick box with its mark, size, room and apartment; then what Save does with an unticked one. Nothing is written here: a tick is
    /// the draft's until the page's Save, which says first what it will save (<see cref="FlatFoot"/>).</summary>
    private W.UIElement Flat(ChecklistLine l)
    {
        var inside = new C.StackPanel { Margin = new W.Thickness(0, 8, 0, 8), Tag = FlatTag };
        if (FlatTicks.PreTickLine(l, _draft) is { } pre)
        {
            var said = Words(pre, Body, wrap: true);
            said.Tag = PreTickTag;
            inside.Children.Add(said);
        }
        var rows = FlatTicks.Rows(l, _draft);
        if (FlatTicks.Split(l))
        {
            // Escape openings (Ben, 2026-12-21; the design pass, screen 4): the bedrooms with one ticked said once, then two
            // drop-down tick lists in the Groups box's style, Windows on top and Doors below, each ending "None of these"
            if (FlatTicks.Header(l, _draft) is { } bedrooms)
            {
                var b = Muted(bedrooms, top: 6, wrap: true);
                b.Tag = BedroomsTag;
                inside.Children.Add(b);
            }
            // each bedroom with no window or door in its walls, named at the top (GOD-72): nothing to tick, so to review
            foreach (var g in FlatTicks.Unlinked(l, _draft))
                inside.Children.Add(UnlinkedRow(g));
            foreach (var (name, all) in FlatTicks.Lists(rows))
                inside.Children.Add(Drop(l, name, all));
        }
        else
        {
            // one flat list, no headings (Ben, 2026-12-20): each row says its room and apartment, in apartment order
            var list = new C.StackPanel { Margin = new W.Thickness(0, 8, 0, 0) };
            foreach (var r in rows.Where(r => ListPages.Shown(_seen, r.E.Id, r.Needs)))
                list.Children.Add(FlatRowView(l, r));
            inside.Children.Add(list);
        }
        var rule = Muted(FlatTicks.SaveRule(l.Key), top: 12, wrap: true);
        rule.Tag = SaveRuleTag;
        inside.Children.Add(rule);
        return inside;
    }

    /// <summary>A bedroom with no escape window linked (GOD-72), its parts' tags.</summary>
    internal const string UnlinkedTag = "setup.flat_unlinked";
    internal const string UnlinkedTitleTag = "setup.flat_unlinked_title";
    internal const string UnlinkedStatusTag = "setup.flat_unlinked_status";
    internal const string UnlinkedHelpTag = "setup.flat_unlinked_help";
    internal const string UnlinkedShowTag = "setup.flat_unlinked_show";

    /// <summary>A bedroom with no window or door linked to it (GOD-72): its title ("Bedroom 2, Apt 304 (Level 3): no escape
    /// window linked") with "To review" beside it in the review colour, the words saying what to check in Revit, and
    /// Show in model, which opens its level's plan, then selects and zooms to the room (as a row's click: SetupFlow.Zoom).
    /// No tick and no button here clears it: it goes only once a read links a window or door to the room.</summary>
    private C.Border UnlinkedRow(NeedsOne g)
    {
        var inside = new C.StackPanel();
        var head = new C.DockPanel { LastChildFill = true };
        var status = Ink(Words(FlatTicks.UnlinkedStatus, Caption), PanelTokens.StatusReview);
        status.Tag = UnlinkedStatusTag;
        status.VerticalAlignment = W.VerticalAlignment.Top;
        status.Margin = new W.Thickness(8, 1, 0, 0);
        C.DockPanel.SetDock(status, C.Dock.Right);
        head.Children.Add(status);
        var title = Words(FlatTicks.UnlinkedTitle(g), Body, semibold: true, wrap: true);
        title.Tag = UnlinkedTitleTag;
        head.Children.Add(title);
        inside.Children.Add(head);
        var help = Muted(FlatTicks.UnlinkedHelpFor(g), top: 4, wrap: true);
        help.Tag = UnlinkedHelpTag;
        inside.Children.Add(help);
        var show = Button(ShowInModel, primary: false, $"Opens {g.Name}'s level plan and selects it in Revit");
        show.Tag = UnlinkedShowTag;
        show.HorizontalAlignment = W.HorizontalAlignment.Left;
        show.Margin = new W.Thickness(0, 6, 0, 0);
        W.Automation.AutomationProperties.SetName(show, $"{ShowInModel}: {g.Name}");
        show.Click += (_, _) => _do.Zoom([g.Key]);
        inside.Children.Add(show);
        var card = new C.Border
        {
            Child = inside, BorderThickness = new W.Thickness(1), CornerRadius = new W.CornerRadius(4), Padding = new W.Thickness(10, 6, 10, 8),
            Margin = new W.Thickness(0, 8, 0, 0), Tag = UnlinkedTag,
        };
        card.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.StatusReviewFill);
        card.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.Line);
        return card;
    }

    /// <summary>One of the Escape openings page's drop-down tick lists (the design pass, screen 4: "styled like Groups"):
    /// its name, a box saying what is ticked ("WN32, WN33", or "None ticked") with ▴ while open and ▾ while folded, and
    /// under it, while open, its rows (each as <see cref="FlatRowView"/>: the box ticks, the rest of the row shows it in
    /// the model) and "None of these", which unticks every one in the list (the draft only: Save says first what becomes
    /// No). Open by default, as the design draws both; folding one is kept through redraws. Drawn in the page, never in a
    /// popup, so a click that shows a window in Revit leaves the list and its ticks as they are.</summary>
    private W.UIElement Drop(ChecklistLine l, string name, IReadOnlyList<FlatRow> all)
    {
        var key = DropKey(l.Key, name);
        var open = !_open.Contains(key);
        var part = new C.StackPanel { Margin = new W.Thickness(0, 10, 0, 0), Tag = DropTag };
        var label = Words(name, Body, semibold: true);
        label.Tag = DropLabelTag;
        W.Automation.AutomationProperties.SetHeadingLevel(label, W.Automation.AutomationHeadingLevel.Level3);
        part.Children.Add(label);
        var says = FlatTicks.ListSays(all);
        var ticks = FlatTicks.ListTicked(all);
        var said = Words(ticks, Body);
        said.Tag = DropSaysTag;
        said.TextTrimming = W.TextTrimming.CharacterEllipsis;
        said.VerticalAlignment = W.VerticalAlignment.Center;
        said.Opacity = ticks == FlatTicks.NoneTicked ? 0.7 : 1;          // as the Groups box says none ticked
        var arrow = Words(open ? "▴" : "▾", Body);
        arrow.Margin = new W.Thickness(6, 0, 0, 0);
        arrow.VerticalAlignment = W.VerticalAlignment.Center;
        var inBox = new C.DockPanel { LastChildFill = true };
        C.DockPanel.SetDock(arrow, C.Dock.Right);
        inBox.Children.Add(arrow);
        // the count of rows not answered, in the review colour as on each row, docked apart: never cut off by the marks
        if (FlatTicks.ListBlank(all) is { } blankWords)
        {
            var blank = Ink(Words(blankWords, Caption), PanelTokens.StatusReview);
            blank.Tag = DropBlankTag;
            blank.VerticalAlignment = W.VerticalAlignment.Center;
            blank.Margin = new W.Thickness(8, 0, 0, 0);
            C.DockPanel.SetDock(blank, C.Dock.Right);
            inBox.Children.Add(blank);
        }
        inBox.Children.Add(said);
        var box = new C.Border
        {
            Child = inBox, BorderThickness = new W.Thickness(1), Padding = new W.Thickness(8, 3, 6, 3), Margin = new W.Thickness(0, 4, 0, 0),
            CornerRadius = open ? new W.CornerRadius(4, 4, 0, 0) : new W.CornerRadius(4), Cursor = System.Windows.Input.Cursors.Hand,
            Focusable = true, ToolTip = Tip(open ? $"Folds the {name.ToLowerInvariant()} list; its ticks are kept" : $"Opens the {name.ToLowerInvariant()} list"),
        };
        box.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgSurface);
        box.SetResourceReference(C.Border.BorderBrushProperty, open ? PanelTokens.Accent : PanelTokens.Line);
        W.Automation.AutomationProperties.SetName(box, $"{name}: {says}");
        W.Automation.AutomationProperties.SetItemStatus(box, open ? "open" : "folded");
        // only a click begun on the box, never a double click's second press (as the rows: the card's double click
        // landed its second press and release on whatever the page drew under it; review round 1 of #569)
        var pressed = false;
        box.MouseLeftButtonDown += (_, e) => pressed = !SetupPages.SecondClick(e.ClickCount);
        box.MouseLeave += (_, _) => pressed = false;
        box.MouseLeftButtonUp += (_, e) =>
        {
            var mine = pressed;
            pressed = false;
            e.Handled = true;
            if (mine)
                _c.Toggle(key);
        };
        box.KeyDown += (_, e) =>
        {
            if (e.Key is System.Windows.Input.Key.Enter or System.Windows.Input.Key.Space)
            {
                e.Handled = true;
                _c.Toggle(key);
            }
        };
        part.Children.Add(box);
        if (!open)
            return part;
        var list = new C.StackPanel { Margin = new W.Thickness(4, 4, 4, 4) };
        foreach (var r in all.Where(r => ListPages.Shown(_seen, r.E.Id, r.Needs)))
            list.Children.Add(FlatRowView(l, r));
        // "None of these": every tick in this list taken off (the draft only), after a line, muted, as the design draws it
        var none = FlatTicks.NoneOf(all);
        var noneWords = Words(FlatTicks.NoneOfThese, Body);
        noneWords.SetResourceReference(C.TextBlock.ForegroundProperty, PanelTokens.TextMuted);
        var noneRow = new C.Button
        {
            Content = noneWords, Template = Bare(), HorizontalAlignment = W.HorizontalAlignment.Stretch, HorizontalContentAlignment = W.HorizontalAlignment.Left,
            Padding = new W.Thickness(6, 4, 6, 4), Cursor = System.Windows.Input.Cursors.Hand, Tag = NoneOfTheseTag,
            IsEnabled = none.Count > 0, ToolTip = Tip(FlatTicks.NoneOfTheseTip),
        };
        C.ToolTipService.SetShowOnDisabled(noneRow, true);
        // a double click's second press is never taken: the card's double click could land it here (review round 1 of #569)
        noneRow.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (SetupPages.SecondClick(e.ClickCount))
                e.Handled = true;
        };
        W.Automation.AutomationProperties.SetName(noneRow, $"{name}: {FlatTicks.NoneOfThese}");
        noneRow.Click += (_, _) =>
        {
            foreach (var (id, _) in none)
                ListPages.Touch(_open, id);                   // kept in view under Hide answered until the page is left
            _open.Remove(ListPages.ConfirmKey(l.Key));        // a change ends a confirmation that no longer says it
            _open.Remove(ListPages.ConfirmKey(l.Key) + NoListSuffix);
            _do.UntickMarks(l.Mark, none);
        };
        var noneLine = new C.Border { Child = noneRow, BorderThickness = new W.Thickness(0, 1, 0, 0), Margin = new W.Thickness(0, 4, 0, 0) };
        noneLine.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.Line);
        list.Children.Add(noneLine);
        var frame = new C.Border { Child = list, BorderThickness = new W.Thickness(1, 0, 1, 1), CornerRadius = new W.CornerRadius(0, 0, 4, 4), Tag = DropListTag };
        frame.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgSurface);
        frame.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.Line);
        part.Children.Add(frame);
        return part;
    }

    /// <summary>The folded list of Nos' greatest height in the page's pinned foot, scrolling past it, so Go back and Save
    /// stay in view however many Nos (review round 7 of #546).</summary>
    internal const double NoListMaxHeight = 160;

    /// <summary>One window's or door's row: its tick box (a click ticks or unticks it, nothing else), its mark, size and
    /// room, and "not answered" in amber while the model holds a blank and nothing ticks it. A pre-tick looks like any
    /// tick (Ben, 2026-12-20; the line at the top says Gordium made them). Hovering the row greys it and nothing else (the
    /// design pass, screen 4: the architect's selection in Revit never changes on a hover); a click anywhere else on the
    /// row (or Enter on its box) opens the opening's level plan, then selects and zooms to it (SetupFlow.Zoom).</summary>

    private W.UIElement FlatRowView(ChecklistLine l, FlatRow r)
    {
        var row = new C.DockPanel { LastChildFill = true, MinHeight = RowHeight };
        var box = new ClickTick
        {
            IsChecked = r.Ticked, Tag = FlatBoxTag, VerticalAlignment = W.VerticalAlignment.Center, Margin = new W.Thickness(0, 0, 8, 0),
            Cursor = System.Windows.Input.Cursors.Hand,
        };
        W.Automation.AutomationProperties.SetName(box, FlatTicks.AccessibleName(l, r));
        W.Automation.AutomationProperties.SetItemStatus(box, FlatTicks.Status(r));
        W.Automation.AutomationProperties.SetHelpText(box, r.Why);
        box.Click += (_, _) =>
        {
            ListPages.Touch(_open, r.E.Id);                   // kept in view under Hide answered until the page is left
            _open.Remove(ListPages.ConfirmKey(l.Key));        // a change ends a confirmation that no longer says it
            _open.Remove(ListPages.ConfirmKey(l.Key) + NoListSuffix);   // and its list's fold (review round 7)
            _do.TickMark(l.Mark, r.E.Id, r.E.Name, box.IsChecked == true);
        };
        box.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter)
            {
                _do.Zoom([r.E.Id]);
                e.Handled = true;
            }
        };
        C.DockPanel.SetDock(box, C.Dock.Left);
        row.Children.Add(box);
        if (r.Source == FlatSource.NotAnswered)
        {
            var blank = Ink(Words(FlatTicks.NotAnsweredWord, Caption), PanelTokens.StatusReview);
            blank.Tag = BlankTag;
            blank.VerticalAlignment = W.VerticalAlignment.Center;
            blank.Margin = new W.Thickness(8, 0, 0, 0);
            C.DockPanel.SetDock(blank, C.Dock.Right);
            row.Children.Add(blank);
        }
        var label = Words(FlatTicks.Label(r), Body, wrap: true);
        label.Tag = FlatLabelTag;
        label.VerticalAlignment = W.VerticalAlignment.Center;
        row.Children.Add(label);
        var face = new C.Border
        {
            Child = row, CornerRadius = new W.CornerRadius(4), Padding = new W.Thickness(6, 2, 6, 2), Background = M.Brushes.Transparent,
            Cursor = System.Windows.Input.Cursors.Hand, Tag = FlatRowTag,
            ToolTip = Tip($"{r.Why}{Environment.NewLine}Click the row to show it in the model."),
        };
        // the hover greys the row, nothing more: it never selects in Revit (the design pass, screen 4)
        face.MouseEnter += (_, _) => face.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgHover);
        face.MouseLeave += (_, _) => face.Background = M.Brushes.Transparent;
        // the box handles its own click (a tick only); anywhere else on the row shows it in the model, for a press that
        // began on this row: the release of the click that opened the page (on step 3's card) lands on whichever row
        // the page draws under the cursor, and must do nothing there (live check of build 19)
        var pressed = false;
        // a double click's second press is never a row's own (review round 6: the card's double click landed its second
        // press and release on the row drawn under it)
        face.MouseLeftButtonDown += (_, e) => pressed = !SetupPages.SecondClick(e.ClickCount);
        face.MouseLeave += (_, _) => pressed = false;
        face.MouseLeftButtonUp += (_, e) =>
        {
            var mine = pressed;
            pressed = false;
            if (e.Handled || !mine)
                return;
            _do.Zoom([r.E.Id]);
        };
        return face;
    }

    /// <summary>A flat tick list's foot: Save (the one primary) while it would write anything, else Done. Save first
    /// shows, in the foot, what it will save: how many become No and Yes, how many ticks are Gordium's untouched, and
    /// every bedroom (or unit) left with none ticked, which fails (Ben, 2026-12-20); then Save writes exactly that, for
    /// the rows it showed (<see cref="FlatTicks.SaveWrites"/>), or Go back changes nothing.</summary>
    private C.Border FlatFoot(Item i, ChecklistLine l)
    {
        var line = new C.WrapPanel { Tag = PageFootTag };
        var seen = FlatTicks.Seen(FlatTicks.Rows(l, _draft));  // the rows as this draw shows them
        var confirm = FlatTicks.Confirm(l, _draft, seen);
        var key = ListPages.ConfirmKey(i.Key);
        W.UIElement content = line;
        if (_open.Contains(key) && confirm.Writes.Count > 0)
        {
            var panel = new C.StackPanel { Tag = ConfirmTag };
            var text = Words(confirm.Text, Body, wrap: true);
            text.Tag = ConfirmTextTag;
            var said = new C.Border { Child = new C.ScrollViewer { Content = text, MaxHeight = FlatTicks.WordsMaxHeight, VerticalScrollBarVisibility = C.ScrollBarVisibility.Auto }, CornerRadius = new W.CornerRadius(4), Padding = new W.Thickness(10, 6, 10, 6), Margin = new W.Thickness(0, 0, 0, 8) };
            if (confirm.Without.Count > 0)
            {
                said.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.StatusReviewFill);
                Ink(text, PanelTokens.StatusReview);
            }
            W.Automation.AutomationProperties.SetLiveSetting(said, W.Automation.AutomationLiveSetting.Assertive);
            panel.Children.Add(said);
            // more Nos than its words name: each one in a list folded under them (live check of build 19)
            if (confirm.Folded)
            {
                var names = new C.StackPanel();
                foreach (var n in confirm.NoNames)
                    names.Children.Add(Words(n, Caption, wrap: true));
                var listKey = key + NoListSuffix;             // kept open across redraws, as every fold here (round 6)
                var fold = new C.Expander
                {
                    Header = Words($"The {confirm.No} saved as No", Body), Tag = NoListTag,
                    Content = new C.ScrollViewer { Content = names, MaxHeight = NoListMaxHeight, VerticalScrollBarVisibility = C.ScrollBarVisibility.Auto },
                    Margin = new W.Thickness(0, 0, 0, 8), IsExpanded = _open.Contains(listKey),
                };
                fold.Expanded += SetupControls.OwnFold(fold, () => _open.Add(listKey));
                fold.Collapsed += SetupControls.OwnFold(fold, () => _open.Remove(listKey));
                panel.Children.Add(fold);
            }
            // something would fail: Go back is the primary and first, Save plain (live check of build 19), as Save and
            // check's own confirmation; nothing would: Save is
            var warns = confirm.Without.Count > 0;
            var save = Button(FlatTicks.ConfirmSave, primary: !warns, "Writes exactly what is said above to the model now, as one undo step");
            save.Tag = ConfirmSaveTag;
            save.Padding = new W.Thickness(10, 0, 10, 1);
            save.Margin = new W.Thickness(0, 0, 8, 0);
            save.Click += (_, _) =>
            {
                _open.Remove(key);
                _open.Remove(key + NoListSuffix);
                _do.SavePage(i.Key, i.Name, seen);             // exactly the rows this confirmation showed
            };
            var back = Button(FlatTicks.GoBack, primary: warns, "Back to the list: nothing is saved");
            if (!warns)
                back = Ghost(back);
            else
                back.Margin = new W.Thickness(0, 0, 8, 0);
            back.Tag = GoBackTag;
            back.Click += (_, _) =>
            {
                _open.Remove(key);
                _open.Remove(key + NoListSuffix);
                _do.Redraw();
            };
            if (warns)
            {
                line.Children.Add(back);
                line.Children.Add(save);
            }
            else
            {
                line.Children.Add(save);
                line.Children.Add(back);
            }
            // the keyboard on Go back when something would fail: Enter never saves a fail unread
            Focus(warns ? back : save, true);
            panel.Children.Add(line);
            content = panel;
        }
        else if (confirm.Writes.Count > 0)
        {
            var save = Button(FlatTicks.SaveWord, primary: true, FlatTicks.SaveTip);
            save.Tag = PageSaveTag;
            save.Padding = new W.Thickness(10, 0, 10, 1);
            save.Click += (_, _) =>
            {
                _open.Add(key);
                _do.Redraw();
            };
            line.Children.Add(save);
        }
        else
        {
            // nothing to save: every one answered in the model and nothing changed here
            var done = Button(ListPages.Done, primary: true, $"Back to {SetupPages.Name(SetupPage.Rooms)}: nothing on this page is left to save");
            done.Tag = BackTag;
            done.Padding = new W.Thickness(10, 0, 10, 1);
            done.Click += (_, _) => Close();
            line.Children.Add(done);
        }
        var foot = new C.Border { Child = content, BorderThickness = new W.Thickness(0, 1, 0, 0), Padding = new W.Thickness(12, 8, 12, 8), Tag = FootTag };
        foot.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgSurface);
        foot.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.Line);
        return foot;
    }

    /// <summary>The button selecting a line's elements in Revit.</summary>
    internal const string ShowInModel = "Show in model";

    internal const string UnsetNameTag = "setup.page_unset_name";
    internal const string YesTag = "setup.chip_yes";
    internal const string ChipLegendTag = "setup.chip_legend";

    /// <summary>The chips' key, the same on every page (GOD-76): each mark as the chips draw it beside its word, never a
    /// pill that reads as a button (Ben, 2026-12-19), then what a click and Mark No do.</summary>
    private W.UIElement ChipLegend(TickList list)
    {
        var key = new C.WrapPanel { Margin = new W.Thickness(0, 8, 0, 0), Tag = ChipLegendTag };
        void Add(W.FrameworkElement? sample, string words)
        {
            var item = new C.StackPanel { Orientation = C.Orientation.Horizontal, Margin = new W.Thickness(0, 0, 16, 4) };
            if (sample is not null)
            {
                sample.VerticalAlignment = W.VerticalAlignment.Center;
                item.Children.Add(sample);
            }
            var w = Muted(words, top: 0, wrap: false);
            w.Margin = new W.Thickness(sample is null ? 0 : 2, 0, 0, 0);
            w.VerticalAlignment = W.VerticalAlignment.Center;
            item.Children.Add(w);
            key.Children.Add(item);
        }
        Add(ChipMark(true, false), "Yes");
        var no = Ink(Words(TickBoxes.NoWord, Caption), PanelTokens.TextMuted);
        no.FontSize = 11;
        no.Margin = new W.Thickness(0, 0, 4, 0);
        Add(no, "No");
        Add(ChipMark(false, false), "not answered");
        var dot = new S.Ellipse { Width = 6, Height = 6, Margin = new W.Thickness(0, 0, 4, 0) };
        dot.SetResourceReference(S.Shape.FillProperty, PanelTokens.Accent);
        Add(dot, RoomChips.DraftWords);
        if (list.Key == RoomsMarks.SleepingKey)
            Add(null, TickBoxes.PreTickedLegend);
        var tap = Muted(TickBoxes.TapWords, top: 0, wrap: true);
        tap.Margin = new W.Thickness(0, 0, 0, 4);
        key.Children.Add(tap);
        return key;
    }

    /// <summary>A chip's pill, inking its <paramref name="words"/>: dark accent for Yes, light for Gordium's own (not
    /// saved by you), white with a line round it for No or not answered.</summary>
    private static C.Border Pill(TickAnswer a, bool gordiums, C.TextBlock words)
    {
        var pill = new C.Border { CornerRadius = new W.CornerRadius(12), BorderThickness = new W.Thickness(1), Padding = new W.Thickness(10, 3, 10, 3) };
        var (fill, line, ink) = a == TickAnswer.Yes && !gordiums ? (PanelTokens.Accent, PanelTokens.Accent, PanelTokens.AccentInk)
                              : a == TickAnswer.Yes ? (PanelTokens.BgSelected, PanelTokens.Accent, PanelTokens.Accent)
                              : (PanelTokens.BgSurface, PanelTokens.Line, PanelTokens.Text);
        pill.SetResourceReference(C.Border.BackgroundProperty, fill);
        pill.SetResourceReference(C.Border.BorderBrushProperty, line);
        Ink(words, ink);
        return pill;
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
        var inside = new C.StackPanel { Margin = new W.Thickness(0, 8, 0, 8), Tag = PicksTag };
        inside.Children.Add(Muted(PickLists.Ask(line.Key), top: 0, wrap: true));
        var drop = new C.StackPanel { Margin = new W.Thickness(0, 2, 0, 0) };
        foreach (var (group, all) in PickLists.Groups(list))
        {
            // the ones not answered first; "Hide answered" hides the rest
            var boxes = all.Where(b => ListPages.Shown(_seen, b.Id, ListPages.Needs(b, list.NoneWord))).OrderBy(b => ListPages.Needs(b, list.NoneWord) ? 0 : 1).ToList();
            if (boxes.Count == 0)
                continue;
            var label = Muted(group, top: 8, wrap: true);         // a plain label, as the tick lists' (no capitals)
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
        // the suggestions on rows the architect hasn't picked: a picked row is saved as picked, counted once (review
        // round 2 of the walkthrough fixes)
        var taken = ListPages.NotAnswered(_screen, _draft, line.Key, line.Suggestions);
        if (taken.Count > 0)
        {
            var all = Button(RoomsMarks.AcceptAll(taken.Count), primary: true,
                             (SetupSteps.SuggestsLine(line) is { } what ? what + " " : "") + "Writes every suggestion listed here as one undo step.");
            all.Tag = AcceptAllTag;
            all.Click += (_, _) => _do.AcceptList(line.Key, taken, ListPages.AcceptSaid(_screen, _draft, line.Key, taken, SetupWrites.Accept(taken).Count, 0, RoomsMarks.PlainName(line)));
            _foot.Children.Add(all);
        }
        var select = needs ? line.Unset : line.SavedIds;
        if (select.Count > 0)
            _foot.Children.Add(ShowButton(select, drop, n => needs ? RoomsMarks.SelectedLine(line, n) : RoomsMarks.SelectedSavedLine(line, n),
                needs ? $"Selects the {select.Count} not set in Revit" : $"Selects the {select.Count} holding these values in Revit"));
        foreach (var n in line.Notes.Concat(line.Sources))      // each set one's source after the notes (GOD-74)
            drop.Children.Add(Muted(n, top: 3, wrap: true));
        inside.Children.Add(drop);                            // on its page, no drop-down (Ben, 2026-12-19)
        if (list.NotAnswered > 0)
        {
            var amber = new C.Border { CornerRadius = new W.CornerRadius(4), Padding = new W.Thickness(10, 6, 10, 6), Margin = new W.Thickness(0, 10, 0, 0), Tag = NotAnsweredTag };
            amber.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.StatusReviewFill);
            amber.Child = Ink(Words(ListPages.PicksWhy, Caption, wrap: true), PanelTokens.StatusReview);
            W.Automation.AutomationProperties.SetName(amber, ListPages.PicksWhy);
            inside.Children.Add(amber);
        }
        return inside;
    }

    /// <summary>One element's row: its name (a click selects it in Revit), "suggested" beside a suggestion not taken, and
    /// its menu ("Not set" first). A pick is the draft's, written on Save; "Not set" or the word the mark holds takes the
    /// pick back (never a blank written, but "Not an exit").</summary>
    private W.UIElement PickRow(PickList list, PickBox b)
    {
        var row = new C.DockPanel { MinHeight = RowHeight + 2, LastChildFill = true, Tag = PickTag, ToolTip = Tip(b.Why), Margin = new W.Thickness(0, 0, 0, 2) };
        W.Automation.AutomationProperties.SetName(row, b.Name);
        var menu = new C.ComboBox { VerticalAlignment = W.VerticalAlignment.Center, IsEditable = false };
        menu.Items.Add(PickLists.NotSet);
        foreach (var w in b.Words)
            menu.Items.Add(w);
        menu.SelectedItem = b.Shown ?? PickLists.NotSet;
        W.Automation.AutomationProperties.SetName(menu, $"{b.Name}: {TickBoxes.Short(list.Mark)}");
        W.Automation.AutomationProperties.SetItemStatus(menu, b.Pending ? "suggested, not accepted" : b.Shown is null ? "not set" : b.Mine ? "chosen, not saved" : "saved");
        // only a pick in the open list (GOD-208: Setup's one dropdown rule, AnswerSwitch.PickOnly): a key or the wheel on the
        // closed list never changes a room's function
        AnswerSwitch.PickOnly(menu, () =>
        {
            var word = menu.SelectedItem as string;
            if (word is null || word == (b.Shown ?? PickLists.NotSet))
                return;
            // Not set, or back to what the mark holds: the pick taken back (a blank is never written)
            ListPages.Touch(_open, b.Id);
            _do.Pick(list.Mark, b.Id, b.Name, word == PickLists.NotSet || word == b.Held ? null : word);
        });
        // "suggested" after the menu, as a one-pick row's tag (one place for a row's state on every page)
        var tag = Muted(b.Pending ? TickBoxes.SuggestedWord : "", wrap: false);
        tag.Tag = b.Pending ? SuggestedTag : null;
        tag.FontSize = 11;
        tag.VerticalAlignment = W.VerticalAlignment.Center;
        tag.Margin = new W.Thickness(8, 0, 0, 0);
        var name = Words(RoomNames.NormalCase(b.Name), Body, wrap: true);   // whole, wrapping, in normal case
        name.VerticalAlignment = W.VerticalAlignment.Center;
        name.Margin = new W.Thickness(0, 0, 8, 0);
        name.ToolTip = Tip($"Selects {b.Name} in Revit and zooms to it");
        Clickable(name, () => _do.Zoom([b.Id]));
        row.Children.Add(Line(name, (menu, 230), (tag, 80)));
        return row;
    }


    /// <summary>A row's name and its parts (its menu, its tag) on one line where the page is wide enough, each part in a
    /// column of its own width so the menus line up; on a narrow page the name whole on its own line and the parts under
    /// it, the first stretching (never a name broken letter by letter beside a fixed menu: the docked pane's 05f render).</summary>
    private static C.Grid Line(W.FrameworkElement name, params (W.FrameworkElement Part, double Width)[] parts)
    {
        var grid = new C.Grid { MinHeight = RowHeight + 4 };
        grid.RowDefinitions.Add(new C.RowDefinition { Height = W.GridLength.Auto });
        grid.RowDefinitions.Add(new C.RowDefinition { Height = W.GridLength.Auto });
        grid.ColumnDefinitions.Add(new C.ColumnDefinition { Width = new W.GridLength(1, W.GridUnitType.Star) });
        foreach (var _ in parts)
            grid.ColumnDefinitions.Add(new C.ColumnDefinition());
        grid.Children.Add(name);
        foreach (var (part, _) in parts)
            grid.Children.Add(part);
        var least = parts.Sum(p => p.Width) + 140;              // the name's least room before it would break a word
        void Lay(bool narrow)
        {
            C.Grid.SetColumnSpan(name, narrow ? parts.Length + 1 : 1);
            for (var i = 0; i < parts.Length; i++)
            {
                var (part, width) = parts[i];
                C.Grid.SetRow(part, narrow ? 1 : 0);
                C.Grid.SetColumn(part, narrow && i == 0 ? 0 : i + 1);
                grid.ColumnDefinitions[i + 1].Width = narrow ? W.GridLength.Auto : new W.GridLength(width);
            }
            if (parts.Length > 0)
                parts[0].Part.Margin = new W.Thickness(narrow ? 6 : 0, narrow ? 4 : 0, 0, narrow ? 4 : 0);
        }
        Lay(false);
        grid.SizeChanged += (_, e) =>
        {
            if (e.WidthChanged)
                Lay(e.NewSize.Width < least);
        };
        return grid;
    }

    /// <summary>A row's name made a link: the hand, underlined on hover, <paramref name="click"/> on a click.</summary>
    private static void Clickable(C.TextBlock name, Action click)
    {
        name.Cursor = System.Windows.Input.Cursors.Hand;
        name.MouseEnter += (_, _) => name.TextDecorations = W.TextDecorations.Underline;
        name.MouseLeave += (_, _) => name.TextDecorations = null;
        name.MouseLeftButtonUp += (_, _) => click();
    }

    /// <summary>Whether the list's "The unticked ones are No" covers any box now (Take back then shows).</summary>
    private bool Stated(TickList list, ChecklistLine? line) =>
        list.Key == RoomsMarks.SleepingKey ? SleepingRooms.Covered(_screen.Rooms, _draft).Count > 0
        : line is not null && line.YesNo.Any(e => e.Value is null && _draft.MarkTick(line.Mark, e.Id, e.Name) is null && _draft.StatedMarkNo(line.Mark, e.Id, e.Name));

    internal const string MarkNoTag = "setup.chip_mark_no";
    internal const string DraftTag = "setup.chip_draft";
    internal const string HeldTag = "setup.chip_held";

    /// <summary>The system's double-click time (ms): Windows' own setting, never a fixed figure.</summary>
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDoubleClickTime();
    internal const string AskTag = "setup.chip_ask";

    /// <summary>A chip that never toggles itself: its press goes to RoomChips (GOD-76), which decides the answer from
    /// the draft as it is now; the chip is drawn again from it. A click, Space and a screen reader's Toggle are the one
    /// press (<see cref="Pressed"/>, a plain click: never a No); a click no longer also toggles (OnClick doesn't call
    /// OnToggle), so the screen reader's Toggle, which calls OnToggle alone, is never lost (review round 1 of GOD-76).</summary>
    private sealed class ChipBox : C.CheckBox, IPressesAsClick
    {
        internal Action? Pressed { get; set; }

        protected override void OnClick() => Pressed?.Invoke();

        protected override void OnToggle() => Pressed?.Invoke();
    }

    /// <summary>One room's chip (GOD-76: the answer on the chip itself): a pill with a drawn check for Yes, an empty
    /// outline for not answered, the word "No" for a No, a small dot for an answer not saved yet, and its own "Mark No".
    /// A click gives Yes and a second click clears it; a No only by Mark No or a right-click (RoomChips.Next). Why it
    /// says so on hover.</summary>
    private W.UIElement Box(TickList list, TickBox b)
    {
        var sleeping = list.Key == RoomsMarks.SleepingKey;
        var dark = b.Answer == TickAnswer.Yes && !b.Suggested;     // the architect's or the model's Yes: the filled pill
        var name = Words(list.Openings ? TickBoxes.ChipName(b.Name) : RoomNames.NormalCase(b.Name), Body, semibold: dark, wrap: true);
        name.MaxWidth = list.Openings ? 150 : 190;
        name.VerticalAlignment = W.VerticalAlignment.Center;
        var content = new C.StackPanel { Orientation = C.Orientation.Horizontal };
        if (b.Answer != TickAnswer.No)
            content.Children.Add(ChipMark(b.Answer == TickAnswer.Yes, dark));
        content.Children.Add(name);
        var pill = Pill(b.Answer, b.Suggested, name);
        // the word after the name: "No", "pre-ticked", "suggested"; none for a Yes (its check) or a blank (its outline)
        if (TickBoxes.ChipLabel(b, sleeping) is { } word)
        {
            var tag = Words(word, Caption);
            tag.Tag = b.Suggested || b.Pending ? SuggestedTag : NoTag;
            tag.FontSize = 11;
            tag.VerticalAlignment = W.VerticalAlignment.Center;
            tag.Margin = new W.Thickness(6, 0, 0, 0);
            Ink(tag, b.Answer == TickAnswer.Yes ? (dark ? PanelTokens.AccentInk : PanelTokens.Accent) : PanelTokens.TextMuted);
            content.Children.Add(tag);
        }
        // the draft marker: an answer the model doesn't hold yet (Save writes it), never a blank
        if (b.Unsaved)
        {
            var dot = new S.Ellipse { Width = 6, Height = 6, Margin = new W.Thickness(6, 0, 0, 0), VerticalAlignment = W.VerticalAlignment.Center, Tag = DraftTag, ToolTip = Tip("Not saved yet: written when you save") };
            dot.SetResourceReference(S.Shape.FillProperty, dark ? PanelTokens.AccentInk : PanelTokens.Accent);
            content.Children.Add(dot);
        }
        var tick = new ChipBox
        {
            IsThreeState = true, IsChecked = b.Answer switch { TickAnswer.Yes => true, TickAnswer.No => false, _ => null },
            Content = content, Template = Plain(), Cursor = System.Windows.Input.Cursors.Hand,
            MinHeight = RowHeight - 10, Tag = RoomTag, VerticalAlignment = W.VerticalAlignment.Center,
            ToolTip = Tip(b.Detail is { } size ? $"{b.Name} · {size}{Environment.NewLine}{b.Why}" : b.Why),
        };
        W.Automation.AutomationProperties.SetName(tick, TickBoxes.BoxName(list, b));
        W.Automation.AutomationProperties.SetItemStatus(tick, TickBoxes.BoxStatus(b) + (b.Unsaved ? ", " + RoomChips.DraftWords : ""));
        W.Automation.AutomationProperties.SetHelpText(tick, b.Why + ". " + TickBoxes.TapWords);
        var face = new C.StackPanel { Orientation = C.Orientation.Horizontal };
        face.Children.Add(tick);
        void Press(ChipAction a)
        {
            ListPages.Touch(_open, b.Id);                     // kept in view under Hide answered until the page is left
            _do.Chip(list.Key, list.Mark, b, a);
        }
        var byMouse = false;                                  // this press began with the mouse on this chip
        tick.Pressed = () =>
        {
            _do.ChipBefore(list.Key, list.Mark, b);           // what a double click's second press puts back
            var mouse = byMouse;
            byMouse = false;
            Press(ChipAction.Click);
            // only a mouse click can begin a double click: a key or a screen reader's Toggle is never undone by one
            _lastChipClick = mouse ? () => _do.ChipBack(list.Key, list.Mark, b) : null;
            _lastChipClickAt = Environment.TickCount64;
        };
        // Mark No: on every chip not showing a No (a No is cleared by a click on it)
        if (b.Answer != TickAnswer.No || b.Pending)
        {
            var noWords = Ink(Words(RoomChips.MarkNo, Caption), dark ? PanelTokens.AccentInk : PanelTokens.TextMuted);
            noWords.FontSize = 11;
            var markNo = new C.Button
            {
                Content = noWords, Template = Bare(), Cursor = System.Windows.Input.Cursors.Hand, Tag = MarkNoTag,
                Margin = new W.Thickness(8, 0, 0, 0), VerticalAlignment = W.VerticalAlignment.Center, ToolTip = Tip(RoomChips.MarkNoTip),
            };
            W.Automation.AutomationProperties.SetName(markNo, $"Mark {b.Name} No");
            markNo.MouseEnter += (_, _) => noWords.TextDecorations = W.TextDecorations.Underline;
            markNo.MouseLeave += (_, _) => noWords.TextDecorations = null;
            markNo.Click += (_, _) => Press(ChipAction.MarkNo);
            face.Children.Add(markNo);
        }
        pill.Child = face;
        pill.Margin = new W.Thickness(0, 0, 6, 6);
        pill.MinHeight = RowHeight - 4;
        pill.VerticalAlignment = W.VerticalAlignment.Center;
        // a double click ends where it began (orchestrator, Ben delegated, Dec 22): never an answer left by an accidental
        // double click. Its second press undoes the first (RoomChips.Restore, through the list's own handler in Ticks,
        // which runs first); one that undoes nothing is still never taken by the chip under the pointer now (the next
        // chip: a Yes not chosen; review round 1), and a double click that began on a Mark No is Mark No once
        pill.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (SetupPages.SecondClick(e.ClickCount))
                e.Handled = true;
            else
                byMouse = true;
        };
        pill.MouseLeave += (_, _) => byMouse = false;          // a press let go off the chip never clicked it
        // nor one let go on its Mark No or its padding (after the chip's own click, which runs first: review round 3)
        pill.AddHandler(W.UIElement.MouseLeftButtonUpEvent, new System.Windows.Input.MouseButtonEventHandler((_, _) => byMouse = false), handledEventsToo: true);
        // a right-click on the chip does as its Mark No (no menu); only one begun on this chip, never a double
        // right-click's second (it would mark the next chip No)
        var right = false;
        pill.PreviewMouseRightButtonDown += (_, e) => right = !SetupPages.SecondClick(e.ClickCount);
        pill.MouseLeave += (_, _) => right = false;
        pill.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            var mine = right;
            right = false;
            if (mine)
                Press(ChipAction.MarkNo);
        };
        // its hover: the pill's line in the accent (a Yes's already is: its fill lightens instead)
        var line = b.Answer == TickAnswer.Yes ? PanelTokens.Accent : PanelTokens.Line;
        pill.MouseEnter += (_, _) =>
        {
            pill.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.Accent);
            pill.Opacity = dark ? 0.85 : 1;
        };
        pill.MouseLeave += (_, _) =>
        {
            pill.SetResourceReference(C.Border.BorderBrushProperty, line);
            pill.Opacity = 1;
        };
        return pill;
    }

    /// <summary>A chip's mark before its name: a small box with a drawn check for Yes (never the ✓ glyph, nor green: a
    /// measured pass's alone), an empty outline for not answered.</summary>
    private static C.Border ChipMark(bool yes, bool dark)
    {
        var box = new C.Border
        {
            Width = 12, Height = 12, CornerRadius = new W.CornerRadius(3), BorderThickness = new W.Thickness(1.2),
            Margin = new W.Thickness(0, 0, 6, 0), VerticalAlignment = W.VerticalAlignment.Center, Tag = yes ? YesTag : BlankTag,
        };
        box.SetResourceReference(C.Border.BorderBrushProperty, dark ? PanelTokens.AccentInk : yes ? PanelTokens.Accent : PanelTokens.TextMuted);
        if (yes)
        {
            var check = new S.Path
            {
                Data = M.Geometry.Parse("M 1.5,5 L 4,7.5 L 8.2,2.2"), StrokeThickness = 1.6, Stretch = M.Stretch.None,
                StrokeStartLineCap = M.PenLineCap.Round, StrokeEndLineCap = M.PenLineCap.Round, StrokeLineJoin = M.PenLineJoin.Round,
            };
            check.SetResourceReference(S.Shape.StrokeProperty, dark ? PanelTokens.AccentInk : PanelTokens.Accent);
            box.Child = check;
        }
        return box;
    }

    /// <summary>A tick box's plain template: its content alone (the pill), WPF's own dashes showing the keyboard's focus.</summary>
    private static C.ControlTemplate Plain()
    {
        var face = new W.FrameworkElementFactory(typeof(C.Border));
        face.SetValue(C.Border.BackgroundProperty, M.Brushes.Transparent);
        face.AppendChild(new W.FrameworkElementFactory(typeof(C.ContentPresenter)));
        return new C.ControlTemplate(typeof(C.CheckBox)) { VisualTree = face };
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
