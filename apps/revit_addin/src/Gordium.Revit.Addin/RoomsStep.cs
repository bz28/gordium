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
/// then ALL SET (✓, "Show ›"). A card opens its list's own page in place of the cards (ListPages, Ben 2026-12-19): "‹ Back"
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

    internal RoomsStep(SetupControls controls)
    {
        _c = controls;
        _screen = controls.Screen;
        _draft = controls.Draft;
        _do = controls.Do;
        _open = controls.Open;
        // the page open, while its list is still on the screen (a line gone from the model: step 3's cards)
        if (ListPages.Open(_open) is { } key && (key == RoomsMarks.SleepingKey || RoomsMarks.Marks(_screen).Any(l => l.Key == key)))
            List = key;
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
    internal const string AcceptAllTag = "setup.rooms_accept_all";

    /// <summary>One room row's height, as the design gives it (28 px).</summary>
    internal const double RowHeight = 28;

    public string Name => SetupPages.Name(SetupPage.Rooms);

    public string Question => SetupPages.Question(SetupPage.Rooms);

    public string SummaryLine => SetupSummary.RoomsLine(_screen);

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
    internal const string SaveListTag = "setup.page_save";
    internal const string PageFootTag = "setup.page_foot";

    /// <summary>The last "Selected N" line drawn (one at a time).</summary>
    private C.TextBlock? _selected;

    /// <summary>The open set's keys: a list's page (ListPages), and the set lines past the first two.</summary>
    internal static string OpenKey(string key) => ListPages.Key(key);
    internal const string MoreSetKey = "rooms.more_set";

    /// <summary>One item of the screen: the sleeping rooms or a mark's line, done or not by the same rule as before
    /// (a line's Done; the rooms: none left blank after Save).</summary>
    private sealed record Item(string Key, string Name, string Tip, bool Done, string Status, ChecklistLine? Line);

    /// <summary>Step 3's items: the sleeping rooms, then each mark's line, with its card's one line of counts.</summary>
    private List<Item> Items()
    {
        var items = new List<Item>
        {
            // no room drawn: the card says to place them (review round 1: the words were behind a Review never offered)
            new(RoomsMarks.SleepingKey, "Sleeping rooms", "Gordium: Sleeping room. " + SleepingRooms.TabSaveLine,
                RoomsMarks.SleepingDone(_screen.Rooms, _draft),
                _screen.Rooms.Count == 0 ? RoomsMarks.NoRooms(_screen.Noun) : RoomsMarks.SleepingLine(_screen.Rooms, _draft), null),
        };
        // a bedroom's or unit's one pick: the card counts its rows, adding up to them (Ben, 2026-12-19)
        items.AddRange(RoomsMarks.Marks(_screen).Select(l => new Item(l.Key, RoomsMarks.PlainName(l), $"Gordium: {l.Mark.Name} ({l.Title}). {l.WhyAsked}",
                                                                      l.Done, l.OnePick.Count > 0 ? OnePicks.CardLine(l, _draft)
                                                                              : l.Done ? RoomsMarks.DoneLine(l) : RoomsMarks.NeedsLine(l), l)));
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
            var line = Ink(Words("✓ " + saved, Caption, wrap: true, top: 8), PanelTokens.TreePassInk);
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
            Children.Add(Ink(Overline(RoomsMarks.SetHeading, top: 16), PanelTokens.TreePassInk));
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
    private string? Unsaved(Item i) => ListPages.UnsavedWords(ListPages.Unsaved(_screen, _draft, i.Key), ListPages.Noun(i.Line));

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

    /// <summary>A done item's row: ✓, the plain name over its count (any answers not saved under it), "Show ›" to its page.</summary>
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
            l is null ? RoomsInside(needs)
            : l.YesNo.Count > 0 ? Ticks(TickBoxes.Of(l, _draft), l, needs)
            : l.Picks.Count > 0 ? Picks(l, needs)
            : l.Suggestions.Count > 0 ? Review(l)
            : needs ? Unset(l)
            : Saved(l);
        Children.Add(content);
        _body.Children.Add(_list);
        PageFoot = Foot(i);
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
        var (need, total) = ListPages.Counts(_screen, _draft, i.Key);
        var line = new C.DockPanel { LastChildFill = true, Margin = new W.Thickness(0, 8, 0, 0) };
        if (total > ListPages.FilterAbove && (need > 0 || _open.Contains(ListPages.NeedsOnlyKey)))
        {
            var only = new C.CheckBox
            {
                Content = Words(ListPages.NeedsOnly, Caption), IsChecked = _open.Contains(ListPages.NeedsOnlyKey), Tag = NeedsOnlyTag,
                VerticalAlignment = W.VerticalAlignment.Center, Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = "Hides what is answered; nothing is changed or written",
            };
            only.Click += (_, _) => _c.Toggle(ListPages.NeedsOnlyKey);
            C.DockPanel.SetDock(only, C.Dock.Right);
            line.Children.Add(only);
        }
        // the count, unless the page's amber line says it (never the same words twice)
        var progress = Muted(_amber ? "" : ListPages.Progress(need, total), top: 0, wrap: true);
        progress.Tag = ProgressTag;
        line.Children.Add(progress);
        if (line.Children.Count > 1 || !_amber)
            head.Children.Add(line);
        return head;
    }

    /// <summary>The page's body holds the amber line counting what is not answered (the head then doesn't).</summary>
    private bool _amber;

    /// <summary>Whether the page shows only what is not answered (its filter on).</summary>
    private bool NeedsOnly => List is not null && _open.Contains(ListPages.NeedsOnlyKey);

    /// <summary>The page's actions as its content made them, for the foot.</summary>
    private C.WrapPanel _foot = new();

    /// <summary>The page's foot, pinned: Back, then the one primary action (Accept, else Save, else the statement, else
    /// Show in model), every other a text button.</summary>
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
        var unsaved = ListPages.Unsaved(_screen, _draft, i.Key);
        if (unsaved > 0)
        {
            var noun = ListPages.Noun(i.Line);
            // the rooms' Save said as the form's foot says it ("Marks 4 rooms as sleeping rooms."): a pre-tick is written Yes
            var save = Button($"Save {ListPages.Count(unsaved, noun)}", primary: false,
                              i.Key == RoomsMarks.SleepingKey && SleepingRooms.SaveWords(_screen.Rooms, _draft) is { } marks
                                  ? marks + " Written to the model now, as one undo step."
                                  : $"Writes your {ListPages.Count(unsaved, noun)} on this page to the model now, as one undo step");
            save.Tag = SaveListTag;
            save.Click += (_, _) => _do.SaveList(i.Key, ListPages.SavedWords(unsaved, noun, i.Name));
            _foot.Children.Insert(0, save);
        }
        var actions = _foot.Children.OfType<C.Button>().ToList();
        _foot.Children.Clear();
        var primary = actions.FirstOrDefault(b => Equals(b.Tag, AcceptAllTag)) ?? actions.FirstOrDefault(b => Equals(b.Tag, SaveListTag))
                      ?? actions.FirstOrDefault(b => Equals(b.Tag, AllNoTag)) ?? actions.FirstOrDefault();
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
        var all = Button(RoomsMarks.AcceptAll(l.Suggestions.Count), primary: true,
                         (SetupSteps.SuggestsLine(l) is { } what ? what + " " : "") + "Writes every suggestion listed here as one undo step.");
        all.Tag = AcceptAllTag;
        all.Click += (_, _) => _do.AcceptList(l.Key, l.Suggestions, ListPages.SavedWords(l.Suggestions.Count, "answer", RoomsMarks.PlainName(l)));
        _foot.Children.Add(all);
        if (l.Unset.Count > 0)
            _foot.Children.Add(ShowButton(l.Unset, inside, n => RoomsMarks.SelectedLine(l, n), $"Selects the {l.Unset.Count} not set in Revit"));
        foreach (var sug in l.Suggestions)
            inside.Children.Add(_c.SuggestionRow(sug));
        foreach (var n in l.Notes)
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
        foreach (var n in l.Notes)
            inside.Children.Add(Muted(n, top: 4, wrap: true));
        inside.Children.Add(Muted(l.IfBlank, top: 8, wrap: true));
        if (l.Unset.Count > 0)
            _foot.Children.Add(ShowButton(l.Unset, inside, n => RoomsMarks.SelectedLine(l, n),
                l.PerType ? $"Selects every element of the types not set ({l.Unset.Count}): set it once per type with Edit Type in Properties"
                          : $"Selects the {l.Unset.Count} not set in Revit: set them together in Properties"));
        return inside;
    }

    /// <summary>"Show in model": selects <paramref name="ids"/> in Revit, then says what it selected at the foot of
    /// <paramref name="under"/> (one such line at a time; said there, never at the pane's top).</summary>
    private C.Button ShowButton(IReadOnlyList<string> ids, C.Panel under, Func<int, string> said, string tip)
    {
        var sel = Button(ShowInModel, primary: false, tip);
        sel.Click += (_, _) => _do.SelectHere(ids, n =>
        {
            if (_selected is { } old)
                (old.Parent as C.Panel)?.Children.Remove(old);
            var words = Muted(said(n), top: 4, wrap: true);
            words.Tag = SelectedTag;
            words.ToolTip = Tip(SetupSteps.SelectedWords(n, opened: false));
            under.Children.Add(words);
            _selected = words;
        });
        return sel;
    }

    /// <summary>A done line with nothing to change here, on its page: its saved values as small tags (only what the marks
    /// hold: a blank is never counted); Show in model in the foot selects the elements holding them.</summary>
    private W.UIElement Saved(ChecklistLine l)
    {
        var inside = new C.StackPanel { Margin = new W.Thickness(0, 8, 0, 8), Tag = SavedTag };
        inside.Children.Add(Muted(l.WhyAsked, top: 0, wrap: true));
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

    /// <summary>One row of ALL SET, on the cards' grid: ✓ at the left edge, the name over its count, <paramref name="go"/>
    /// at the right edge; the whole row a button, its hover a fill.</summary>
    private static C.Button SetRow(string name, string count, string go, string? unsaved, Action click)
    {
        var row = new C.DockPanel { LastChildFill = true };
        var right = Ink(Words(go, Body), PanelTokens.TextMuted);
        right.VerticalAlignment = W.VerticalAlignment.Center;
        C.DockPanel.SetDock(right, C.Dock.Right);
        row.Children.Add(right);
        var tick = Ink(Words("✓", Body, semibold: true), PanelTokens.TreePassInk);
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
    internal const string BlankTag = "setup.ticks_blank";

    /// <summary>A per-room Yes / No line, on its page (Ben, 2026-12-19: no drop-down). A window or door line asks
    /// one question, then a row per bedroom (or dwelling unit) with one pick from its own windows (or doors) and a tag
    /// (Gordium's pick, ✓ in model, needs you: OnePicks), under its apartment, then one line saying why Gordium picked
    /// what it did; any other window or door as a tick chip. A room line: its rooms as chips under level labels, a tap
    /// switching Yes and No (dark Yes, light Gordium's tick, white No or not answered, "No" or "?" saying which). An
    /// unanswered one is never written, never read as No. Accept N picks, the statement and Show in model in the foot.
    /// Within each apartment the rows not answered come first; "Hide answered" hides the rest (never what
    /// a button covers: the statement covers only boxes not answered, all shown).</summary>
    private W.UIElement Ticks(TickList list, ChecklistLine? line, bool needs)
    {
        var inside = new C.StackPanel { Margin = new W.Thickness(0, 8, 0, 8), Tag = TicksTag };
        var rows = line is { OnePick.Count: > 0 } ? OnePicks.Rows(line, _draft) : [];
        inside.Children.Add(Words(rows.Count > 0 ? OnePicks.Question(list.Key) : TickBoxes.Ask(list.Key), Body, wrap: true));
        if (rows.Count > 0 && line is not null)
        {
            foreach (var g in rows.GroupBy(r => r.Row.Group))
            {
                var shown = g.Where(r => !NeedsOnly || ListPages.Needs(r)).OrderBy(r => ListPages.Needs(r) ? 0 : 1).ToList();
                if (shown.Count == 0)
                    continue;
                if (!string.IsNullOrEmpty(g.Key))
                {
                    var label = Ink(Words(g.Key, Caption, semibold: true, top: 16), PanelTokens.TextMuted);
                    label.Tag = LevelTag;
                    inside.Children.Add(label);
                }
                foreach (var r in shown)
                    inside.Children.Add(OnePickRow(line, r));
            }
            var why = Muted(OnePicks.WhyPicks(list.Key), top: 8, wrap: true);
            why.Tag = WhyPicksTag;
            inside.Children.Add(why);
        }
        // any other window or door (serving no bedroom) as tick chips, two columns where wide; a room line's chips by level
        if (list.Openings && list.Boxes.Count > 0)
        {
            if (rows.Count > 0)
                inside.Children.Add(Ink(Words(TickBoxes.OtherOpenings(list.Key), Caption, semibold: true, top: 12), PanelTokens.TextMuted));
            var grid = new C.Primitives.UniformGrid { Columns = 1, Tag = TwoColumnsTag };
            foreach (var (room, boxes) in TickBoxes.Levels(list))
                if (OpeningsRow(list, room, boxes) is { } row)
                    grid.Children.Add(row);
            inside.Children.Add(grid);
        }
        else if (!list.Openings)
            foreach (var (level, all) in TickBoxes.Levels(list))
            {
                var boxes = all.Where(b => !NeedsOnly || ListPages.Needs(b)).ToList();
                if (boxes.Count == 0)
                    continue;
                var label = Ink(Words(level, Caption, semibold: true, top: 8), PanelTokens.TextMuted);
                label.Tag = LevelTag;
                inside.Children.Add(label);
                var chips = new C.WrapPanel { Margin = new W.Thickness(0, 4, 0, 0) };
                foreach (var b in boxes)
                    chips.Children.Add(Box(list, b));
                inside.Children.Add(chips);
            }
        inside.SizeChanged += (_, _) =>
        {
            foreach (var g in Grids(inside))
                g.Columns = inside.ActualWidth >= 560 ? 2 : 1;
        };
        if (list.FoldedNos.Count > 0 && line is not null)
            inside.Children.Add(FoldedNos(list, line));
        if (!list.Openings)
            inside.Children.Add(ChipLegend(list));
        // the room lists' amber line (what is still blank); a window or door line's rows say "needs you" themselves
        var blankBoxes = list.Boxes.Count(b => b.Answer == TickAnswer.Blank || b.Pending);
        if (!list.Openings && list.NotAnswered > 0 || list.Openings && blankBoxes > 0)
        {
            var amber = new C.Border { CornerRadius = new W.CornerRadius(4), Padding = new W.Thickness(10, 6, 10, 6), Margin = new W.Thickness(0, 10, 0, 0), Tag = NotAnsweredTag };
            amber.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.StatusReviewFill);
            amber.Child = Ink(Words(TickBoxes.AmberLine(list), Caption, wrap: true), PanelTokens.StatusReview);
            W.Automation.AutomationProperties.SetName(amber, TickBoxes.AmberLine(list));
            inside.Children.Add(amber);
            _amber = rows.Count == 0;                         // a pick list's amber line counts its other chips alone
        }
        var buttons = _foot;                                   // the page's foot (Foot: one primary, the rest text)
        // Accept N picks: Gordium's picks on the rows showing them, N the card's count (as a pick: the one Yes, the
        // others No; an exit door row its Yes alone). Its suggestions on the other chips their own button (the folded Nos theirs). Written now, one
        // undo step; never a row the model or the architect answered.
        if (list.Openings && line is not null)
        {
            var n = OnePicks.AcceptRows(line, _draft).Count;
            if (n > 0)
            {
                var take = OnePicks.Accepts(line, _draft);
                var all = Button(OnePicks.AcceptWords(n), primary: true,
                                 OnePicks.YesOnly(line)
                                     ? $"Writes Gordium's {(n == 1 ? "pick" : "picks")} shown above as Yes, nothing else: the other doors stay as they are, below. One undo step."
                                     : $"Writes Gordium's {(n == 1 ? "pick" : "picks")} shown above as Yes, and its suggested No on the others in the same room where it has one; any other stays blank until you pick. One undo step.");
                all.Tag = AcceptAllTag;
                // written whole, back to step 3 saying so (a write refused keeps the page, saying why)
                all.Click += (_, _) => _do.AcceptList(list.Key, take, ListPages.SavedWords(n, "pick", RoomsMarks.PlainName(line)));
                buttons.Children.Add(all);
            }
            var shown = list.Boxes.Where(b => b.Pending).Select(b => b.Id).ToHashSet(StringComparer.Ordinal);
            var others = line.Suggestions.Where(x => !x.OnType && shown.Contains(x.Element)).ToList();
            if (others.Count > 0)
            {
                var more = Button(rows.Count > 0 ? $"Accept {others.Count} more" : RoomsMarks.AcceptAll(others.Count), primary: rows.Count == 0,
                                  "Writes Gordium's suggestions on the chips marked “suggested”: " + string.Join("; ", others.Take(4).Select(x => $"{x.Label}: {x.Words}")) +
                                  (others.Count > 4 ? $"; {others.Count - 4} more" : "") + ". One undo step.");
                more.Tag = rows.Count == 0 ? AcceptAllTag : AcceptMoreTag;
                if (rows.Count == 0)
                    more.Click += (_, _) => _do.AcceptList(list.Key, others, ListPages.SavedWords(others.Count, "answer", RoomsMarks.PlainName(line)));
                else
                    more.Click += (_, _) => _do.Accept(others);       // the chips' own: the page stays, its picks to do
                buttons.Children.Add(more);
            }
        }
        var covers = TickBoxes.Covers(list, _open);
        if (covers.Count > 0)
        {
            var no = Button(TickBoxes.AllNo, primary: !list.Openings, TickBoxes.AllNoTip(covers.Count, 0, list.Openings));
            no.Tag = AllNoTag;
            var ids = covers.Select(b => b.Id).ToList();       // exactly the boxes this draw shows not answered
            no.Click += (_, _) => _do.StateNo(list.Key, ids);
            buttons.Children.Add(no);
        }
        if (Stated(list, line))
        {
            var back = Button(TickBoxes.TakeBack, primary: false, $"Every {(list.Openings ? "window or door" : "room")} “The unticked ones are No” marked goes back to not answered");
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
        return inside;
    }

    /// <summary>The button selecting a line's elements in Revit.</summary>
    internal const string ShowInModel = "Show in model";

    internal const string WhyPicksTag = "setup.picks_why";
    internal const string AcceptMoreTag = "setup.accept_more";
    internal const string OnePickTag = "setup.one_pick";
    internal const string PickStateTag = "setup.pick_state";
    internal const string PickReasonTag = "setup.pick_reason";
    internal const string ChipLegendTag = "setup.chip_legend";

    /// <summary>A bedroom's (or dwelling unit's) row: its name (a click selects its windows or doors in Revit), its menu
    /// (each window that opens, with its frame and the largest said, a window the model marks Yes that the menu wouldn't
    /// offer, then None of these; "+1" on the shown one where the model marks two Yes), its tag, and under it, when it
    /// needs the architect, why. A pick is the draft's, written on Save (the one Yes, the others No; an exit door row its Yes alone, OnePicks.YesOnly); choosing what the
    /// model holds takes it back.</summary>
    private W.UIElement OnePickRow(ChecklistLine line, PickRowView r)
    {
        var g = r.Row;
        var panel = new C.StackPanel { Tag = OnePickTag };
        var name = Words(g.Name, Body, wrap: true);
        name.VerticalAlignment = W.VerticalAlignment.Center;
        name.Margin = new W.Thickness(6, 0, 8, 0);
        name.Cursor = System.Windows.Input.Cursors.Hand;
        name.ToolTip = Tip($"Selects {g.Name}'s {(line.Key == TickBoxes.ExitDoorKey ? "doors out" : "windows and doors")} in Revit and zooms to them");
        Clickable(name, () => _do.Zoom(g.Members));
        var menu = new C.ComboBox { VerticalAlignment = W.VerticalAlignment.Center, IsEditable = false };
        var names = line.YesNo.ToDictionary(e => e.Id, e => e, StringComparer.Ordinal);
        C.ComboBoxItem Item(string label, string? value) => new() { Content = label, Tag = value };
        if (r.Shown is null || r.State == PickState.YourPick)
            menu.Items.Add(Item(OnePicks.Choose, null));     // your pick: Choose… takes it back (review round 4)
        foreach (var o in g.Options)
            menu.Items.Add(Item(OnePicks.Label(o, o.Id == r.Shown ? r.More : 0), o.Id));
        if (r.Shown is { } held && held != OnePicks.None && g.Options.All(o => o.Id != held))
            menu.Items.Add(Item(OnePicks.Label(new PickOption(held, names.TryGetValue(held, out var e) ? TickBoxes.ChipName(e.Name) : held, null, false), r.More), held));
        if (!OnePicks.YesOnly(line) || r.Shown == OnePicks.None)
            menu.Items.Add(Item(OnePicks.None, OnePicks.None));   // an exit door's None would write nothing (round 8)
        menu.SelectedItem = menu.Items.Cast<C.ComboBoxItem>().First(i => (string?)i.Tag == r.Shown);
        W.Automation.AutomationProperties.SetName(menu, $"{g.Name}: {TickBoxes.Short(line.Mark)}");
        W.Automation.AutomationProperties.SetItemStatus(menu, OnePicks.Tag(r.State));
        menu.SelectionChanged += (_, _) =>
        {
            if (menu.SelectedItem is not C.ComboBoxItem { Tag: var v } || (string?)v == r.Shown)
                return;
            var value = (string?)v;
            // Choose…, or back to what the model already holds whole (that one Yes, every other No; an exit door row the Yes it shows by itself): the pick taken back,
            // nothing written; any other choice a pick (review round 3)
            var back = value is null || OnePicks.Complete(line, g, value);
            _do.Pick(line.Mark, g.Key, g.Name, back ? null : value);
        };
        var tag = PickTagChip(r.State, r.Shown == OnePicks.None);
        var row = Line(name, (menu, 230), (tag, 120));
        var hover = new C.Border { CornerRadius = new W.CornerRadius(5), Padding = new W.Thickness(0, 2, 0, 2), Child = row, Background = M.Brushes.Transparent };
        hover.MouseEnter += (_, _) => hover.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgSelected);
        hover.MouseLeave += (_, _) => hover.Background = M.Brushes.Transparent;
        panel.Children.Add(hover);
        if (r.Reason is { } why)
        {
            var said = Muted(why, top: 0, wrap: true);
            said.Margin = new W.Thickness(6, 0, 0, 4);
            said.Tag = PickReasonTag;
            panel.Children.Add(said);
        }
        return panel;
    }

    /// <summary>A row's tag: Gordium's pick (light accent), ✓ in model (green ink), needs you (amber), your pick.</summary>
    private static C.Border PickTagChip(PickState state, bool none)
    {
        var words = Words(OnePicks.Tag(state, none), Caption);
        if (none && state == PickState.InModel)
            state = PickState.NeedsYou;                      // none marked: amber, never a green tick
        var chip = new C.Border
        {
            CornerRadius = new W.CornerRadius(10), Padding = new W.Thickness(8, 1, 8, 1), Margin = new W.Thickness(8, 0, 0, 0),
            HorizontalAlignment = W.HorizontalAlignment.Left, VerticalAlignment = W.VerticalAlignment.Center, Child = words, Tag = PickStateTag,
        };
        switch (state)
        {
            case PickState.GordiumsPick:
                chip.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgSelected);
                Ink(words, PanelTokens.Accent);
                break;
            case PickState.InModel:
                Ink(words, PanelTokens.TreePassInk);
                break;
            case PickState.NeedsYou:
                chip.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.StatusReviewFill);
                Ink(words, PanelTokens.StatusReview);
                break;
            default:
                chip.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgHover);
                break;
        }
        return chip;
    }

    /// <summary>The room chips' key, drawn as the chips are.</summary>
    private W.UIElement ChipLegend(TickList list)
    {
        var key = new C.WrapPanel { Margin = new W.Thickness(0, 8, 0, 0), Tag = ChipLegendTag };
        void Add(TickAnswer a, bool gordiums, string words)
        {
            var w = Words(words, Caption);
            var chip = Pill(a, gordiums, w);
            chip.Child = w;
            chip.Margin = new W.Thickness(0, 0, 6, 2);
            key.Children.Add(chip);
        }
        Add(TickAnswer.Yes, false, "Yes");
        Add(TickAnswer.Yes, true, list.Key == RoomsMarks.SleepingKey ? TickBoxes.PreTickedLegend : "Gordium's pick");
        Add(TickAnswer.No, false, "No");
        Add(TickAnswer.Blank, false, "? not answered");
        var tap = Muted(TickBoxes.TapWords, top: 2);
        tap.Margin = new W.Thickness(4, 2, 0, 0);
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

    internal const string TwoColumnsTag = "setup.ticks_two_columns";
    internal const string FourColumnsTag = "setup.ticks_four_columns";
    internal const string OpeningsRowTag = "setup.ticks_openings_row";

    /// <summary>One room's row in a window or door line: the room on the left (whole, wrapping), its openings as tick chips
    /// on the right (wrapping), and under them, for a sleeping room none of whose windows is marked Yes, that it needs
    /// review until one is (a suggestion not accepted is no answer: the model still holds a blank, review round 1).</summary>
    private W.UIElement? OpeningsRow(TickList list, string room, IReadOnlyList<TickBox> boxes)
    {
        // a sleeping room none of whose windows is marked Yes needs review, decided on all of its boxes (never on those the
        // filter shows); the filter hides a room only when nothing in it needs the architect
        var noneMarked = list.Key == "escape_opening" && boxes.Any(b => b.SleepingRoom) && !boxes.Any(b => b.Answer == TickAnswer.Yes && !b.Pending);
        var shown = boxes.Where(b => !NeedsOnly || ListPages.Needs(b)).ToList();
        if (shown.Count == 0 && !noneMarked)
            return null;
        var row = new C.Grid { Margin = new W.Thickness(0, 4, 12, 4), Tag = OpeningsRowTag };
        row.ColumnDefinitions.Add(new C.ColumnDefinition { Width = new W.GridLength(2, W.GridUnitType.Star) });
        row.ColumnDefinitions.Add(new C.ColumnDefinition { Width = new W.GridLength(3, W.GridUnitType.Star) });
        var name = Words(room, Body, wrap: true);
        name.Margin = new W.Thickness(0, 4, 8, 0);
        row.Children.Add(name);
        var right = new C.StackPanel();
        C.Grid.SetColumn(right, 1);
        var chips = new C.WrapPanel();
        foreach (var b in shown)
            chips.Children.Add(Box(list, b));
        right.Children.Add(chips);
        if (noneMarked)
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
        var inside = new C.StackPanel { Margin = new W.Thickness(0, 8, 0, 8), Tag = PicksTag };
        inside.Children.Add(Muted(PickLists.Ask(line.Key), top: 0, wrap: true));
        var drop = new C.StackPanel { Margin = new W.Thickness(0, 2, 0, 0) };
        foreach (var (group, all) in PickLists.Groups(list))
        {
            // the ones not answered first; "Hide answered" hides the rest
            var boxes = all.Where(b => !NeedsOnly || ListPages.Needs(b, list.NoneWord)).OrderBy(b => ListPages.Needs(b, list.NoneWord) ? 0 : 1).ToList();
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
        if (line.Suggestions.Count > 0)
        {
            var all = Button(RoomsMarks.AcceptAll(line.Suggestions.Count), primary: true,
                             (SetupSteps.SuggestsLine(line) is { } what ? what + " " : "") + "Writes every suggestion listed here as one undo step.");
            all.Tag = AcceptAllTag;
            all.Click += (_, _) => _do.AcceptList(line.Key, line.Suggestions, ListPages.SavedWords(line.Suggestions.Count, "pick", RoomsMarks.PlainName(line)));
            _foot.Children.Add(all);
        }
        var select = needs ? line.Unset : line.SavedIds;
        if (select.Count > 0)
            _foot.Children.Add(ShowButton(select, drop, n => needs ? RoomsMarks.SelectedLine(line, n) : RoomsMarks.SelectedSavedLine(line, n),
                needs ? $"Selects the {select.Count} not set in Revit" : $"Selects the {select.Count} holding these values in Revit"));
        foreach (var n in line.Notes)
            drop.Children.Add(Muted(n, top: 3, wrap: true));
        inside.Children.Add(drop);                            // on its page, no drop-down (Ben, 2026-12-19)
        if (list.NotAnswered > 0)
        {
            var amber = new C.Border { CornerRadius = new W.CornerRadius(4), Padding = new W.Thickness(10, 6, 10, 6), Margin = new W.Thickness(0, 10, 0, 0), Tag = NotAnsweredTag };
            amber.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.StatusReviewFill);
            amber.Child = Ink(Words(PickLists.NotAnsweredLine(list.NotAnswered), Caption, wrap: true), PanelTokens.StatusReview);
            W.Automation.AutomationProperties.SetName(amber, PickLists.NotAnsweredLine(list.NotAnswered));
            inside.Children.Add(amber);
            _amber = true;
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
        menu.SelectionChanged += (_, _) =>
        {
            var word = menu.SelectedItem as string;
            if (word is null || word == (b.Shown ?? PickLists.NotSet))
                return;
            // Not set, or back to what the mark holds: the pick taken back (a blank is never written)
            _do.Pick(list.Mark, b.Id, b.Name, word == PickLists.NotSet || word == b.Held ? null : word);
        };
        // "suggested" after the menu, as a one-pick row's tag (one place for a row's state on every page)
        var tag = Muted(b.Pending ? TickBoxes.SuggestedWord : "", wrap: false);
        tag.Tag = b.Pending ? SuggestedTag : null;
        tag.FontSize = 11;
        tag.VerticalAlignment = W.VerticalAlignment.Center;
        tag.Margin = new W.Thickness(8, 0, 0, 0);
        var name = Words(b.Name, Body, wrap: true);              // whole, wrapping: never cut short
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

    /// <summary>The grids that change their columns with the page's width.</summary>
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

    /// <summary>One room's (or window's) chip: a tick box drawn as a pill (Ben, 2026-12-19), a tap switching it: dark
    /// for Yes, light for Gordium's own tick, white for No ("No" beside the name) or not answered ("?"). Why it says so on
    /// hover. A tap on a blank one ticks it Yes; it never becomes No but by a tap on a Yes, or the statement.</summary>
    private W.UIElement Box(TickList list, TickBox b)
    {
        var name = Words(list.Openings ? TickBoxes.ChipName(b.Name) : b.Name, Body, semibold: b.Answer == TickAnswer.Yes && !b.Suggested, wrap: true);
        name.MaxWidth = list.Openings ? 150 : 190;
        var mark = b.Answer == TickAnswer.No ? (b.Pending ? TickBoxes.SuggestsNoWord : TickBoxes.NoWord)
                 : b.Answer == TickAnswer.Blank ? "?" : b.Suggested ? (list.Key == RoomsMarks.SleepingKey ? TickBoxes.PreTickedWord : TickBoxes.SuggestedWord) : null;
        var content = new C.StackPanel { Orientation = C.Orientation.Horizontal };
        content.Children.Add(name);
        var pill = Pill(b.Answer, b.Suggested, name);
        if (mark is not null)
        {
            var tag = Words(mark, Caption);
            tag.Tag = b.Answer == TickAnswer.Blank ? BlankTag : b.Suggested ? SuggestedTag : NoTag;
            tag.FontSize = 11;
            tag.VerticalAlignment = W.VerticalAlignment.Center;
            tag.Margin = new W.Thickness(6, 0, 0, 0);
            Ink(tag, b.Answer == TickAnswer.Yes ? PanelTokens.Accent : b.Answer == TickAnswer.Blank ? PanelTokens.StatusReview : PanelTokens.TextMuted);
            content.Children.Add(tag);
        }
        pill.Child = content;
        var tick = new C.CheckBox
        {
            IsChecked = b.Answer == TickAnswer.Yes, Content = pill, Template = Plain(), Cursor = System.Windows.Input.Cursors.Hand,
            MinHeight = RowHeight - 4, Margin = new W.Thickness(0, 0, 6, 6), Tag = RoomTag, VerticalAlignment = W.VerticalAlignment.Center,
            ToolTip = Tip(b.Detail is { } size ? $"{b.Name} · {size}{Environment.NewLine}{b.Why}" : b.Why),
        };
        W.Automation.AutomationProperties.SetName(tick, TickBoxes.BoxName(list, b));
        W.Automation.AutomationProperties.SetItemStatus(tick, TickBoxes.BoxStatus(b));
        W.Automation.AutomationProperties.SetHelpText(tick, b.Why);
        // its hover: the pill's line in the accent (a Yes's already is: its fill lightens instead)
        var line = b.Answer == TickAnswer.Yes ? PanelTokens.Accent : PanelTokens.Line;
        tick.MouseEnter += (_, _) =>
        {
            pill.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.Accent);
            pill.Opacity = b.Answer == TickAnswer.Yes ? 0.85 : 1;
        };
        tick.MouseLeave += (_, _) =>
        {
            pill.SetResourceReference(C.Border.BorderBrushProperty, line);
            pill.Opacity = 1;
        };
        tick.Click += (_, _) =>
        {
            if (list.Key == RoomsMarks.SleepingKey)
                _do.TickRoom(b.Id, tick.IsChecked == true);
            else
                _do.TickMark(list.Mark, b.Id, b.Name, tick.IsChecked == true);
        };
        return tick;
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
