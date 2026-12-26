using Gordium.Revit.Reading;
using Gordium.Worker;
using static Gordium.Revit.Addin.SetupControls;
using static Gordium.Revit.Addin.SetupView;
using W = System.Windows;
using C = System.Windows.Controls;
using M = System.Windows.Media;
using S = System.Windows.Shapes;

namespace Gordium.Revit.Addin;

/// <summary>Step 4, More facts (GOD-21; design pass section 5, Ben 2026-12-20): the optional facts
/// (<see cref="MoreFacts"/>) grouped by topic (<see cref="FactTopics"/>), the building checklist one of them, with a
/// search over every fact; each saying how many rules it settles, a map's answer with its source chip, each yes/no a
/// No | Yes switch with both sides empty until answered (<see cref="YesNoSwitch.Answer"/>, GOD-54) and any other single
/// answer a "Choose… ▾" menu (<see cref="AnswerSwitch"/>); then the facts
/// only topics turned off use. Drawn through <see cref="SetupControls"/>; Gordium.Revit.Reading decides everything.</summary>
internal sealed class MoreFactsStep : ISetupStep
{
    private readonly SetupControls _c;
    private readonly SetupScreen _screen;
    private readonly SetupDraft _draft;
    private readonly SetupHandlers _do;
    private readonly HashSet<string> _open;
    private readonly C.StackPanel _body = new();
    private bool _drawn;

    internal MoreFactsStep(SetupControls controls)
    {
        _c = controls;
        _screen = controls.Screen;
        _draft = controls.Draft;
        _do = controls.Do;
        _open = controls.Open;
    }

    public string Name => SetupPages.Name(SetupPage.MoreFacts);

    public string Question => SetupPages.Question(SetupPage.MoreFacts);

    public string SummaryLine => SetupSummary.MoreLine(_screen, _draft);

    public bool Done => SetupSummary.MoreDone(_screen, _draft);

    public bool NeedsConfirm => false;

    /// <summary>The More facts card said "counts show after the next check": the checklist below doesn't say it again.</summary>
    private bool _countsLaterSaid;

    W.UIElement ISetupStep.Body()
    {
        if (!_drawn)
        {
            _drawn = true;
            Topics();
            OffTopicFacts();
            Filter();
        }
        return _body;
    }

    // ---- the topics and the search (design pass section 5, Ben 2026-12-20) ---------------------------------------

    /// <summary>The search typed, kept in the form's open set across redraws (an answer draws the form again).</summary>
    internal const string SearchKey = "facts.search:";

    /// <summary>A topic's open key; the first topic is open until closed (its own closed key).</summary>
    internal static string TopicKey(string topic) => "facts.topic:" + topic;
    internal static string TopicShutKey(string topic) => "facts.topic.shut:" + topic;

    /// <summary>The tags the renders find the parts by.</summary>
    internal const string TopicTag = "setup.facts.topic";
    internal const string SearchTag = "setup.facts.search";
    internal const string NoMatchTag = "setup.facts.no_match";

    private string Search => _open.FirstOrDefault(k => k.StartsWith(SearchKey, StringComparison.Ordinal))?[SearchKey.Length..] ?? "";

    /// <summary>Every row a search can hide, with its words, and the topic it sits in.</summary>
    private readonly List<(W.FrameworkElement Row, string Title, C.Expander Topic)> _rows = [];
    private readonly List<(C.Expander Topic, string Key, bool Default)> _topics = [];
    private readonly List<W.UIElement> _noneParts = [];
    // "Use what the model shows" when it answers a reading of none, and what's said in its place while a search hides
    // lines (GOD-97 review round 3)
    private W.UIElement? _useNone, _useHidden;
    private C.Expander? _checklistFold;
    private C.TextBlock? _noneHidden, _noMatch;
    private bool _filtering;

    /// <summary>The note, the search box, then one fold per topic (the building checklist's among them), the first open.</summary>
    private void Topics()
    {
        // the one list the step's every count reads (MoreFacts.Asked: T10, one total for step 4)
        var four = MoreFacts.Asked(_screen, _draft);
        var items = four.Facts;
        var checklist = four.Checklist;
        if (items.Count == 0 && checklist.Count == 0)
            return;
        var top = new C.StackPanel { Tag = MoreFactsTag };
        var note = new C.Border { CornerRadius = new W.CornerRadius(6), Padding = new W.Thickness(10, 6, 10, 6), Tag = MoreNoteTag };
        note.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgSelected);
        note.Child = Words(MoreFacts.Note, Caption, wrap: true);
        top.Children.Add(note);
        if (MoreFacts.CountsLaterWords(_screen, items) is { } later)
        {
            top.Children.Add(Muted(later, top: 6, wrap: true));
            _countsLaterSaid = true;
        }
        top.Children.Add(SearchBox());
        _noMatch = Muted(FactTopics.NoMatchWords, top: 8);
        _noMatch.Tag = NoMatchTag;
        _noMatch.Visibility = W.Visibility.Collapsed;
        top.Children.Add(_noMatch);
        Children.Add(top);
        var groups = FactTopics.Group(items).ToDictionary(g => g.Name, StringComparer.Ordinal);
        var first = true;
        // the project's own order: existing building work, its topic first; a new building, last (GOD-59)
        foreach (var name in ExistingWorkFacts.TopicOrder(_screen, _draft))
        {
            if (name == FactTopics.Building)
            {
                if (checklist.Count == 0)
                    continue;
                var (fold, inside, recount) = Topic(name, () => checklist.Count(i => FactTopics.Answered(i.Field, _draft)), checklist.Count, first);
                Checklist(inside, fold, checklist, recount);
                first = false;
                continue;
            }
            if (!groups.TryGetValue(name, out var g))
                continue;
            var (topic, body, count) = Topic(name, () => g.Facts.Count(f => FactTopics.Answered(f.Field, _draft)), g.Facts.Count, first);
            foreach (var f in g.Facts)
            {
                var row = (W.FrameworkElement)FactRow(f, count);
                body.Children.Add(row);
                _rows.Add((row, f.Title, topic));
            }
            first = false;
        }
        var info = CauseCardsView.Link("Open Project Information", () => _do.ProjectInformation());
        info.Margin = new W.Thickness(0, 12, 0, 0);
        info.HorizontalAlignment = W.HorizontalAlignment.Left;
        Children.Add(info);
    }

    /// <summary>A topic's fold: its name and "N answered" (or how many facts it holds), the facts inside; and what counts
    /// them again in place after a Yes / No tap inside it (GOD-52: the count changes with the switch, before the form is
    /// drawn again, by recounting this topic's facts only).</summary>
    private (C.Expander Fold, C.StackPanel Inside, Action Recount) Topic(string name, Func<int> answeredNow, int facts, bool first)
    {
        var answered = answeredNow();
        var head = new C.DockPanel { LastChildFill = true };
        var count = Muted(FactTopics.CountWords(answered, facts));
        count.Tag = TopicCountTag;
        count.VerticalAlignment = W.VerticalAlignment.Center;
        C.DockPanel.SetDock(count, C.Dock.Right);
        head.Children.Add(count);
        head.Children.Add(Words(name, Body, semibold: true));
        var inside = new C.StackPanel { Margin = new W.Thickness(0, 0, 0, 6) };
        var open = first ? !_open.Contains(TopicShutKey(name)) : _open.Contains(TopicKey(name));
        var fold = new C.Expander
        {
            Header = head, Content = inside, IsExpanded = open, Margin = new W.Thickness(0, 10, 0, 0), Tag = TopicTag,
            HorizontalContentAlignment = W.HorizontalAlignment.Stretch,
        };
        static string Named(string name, int answered, int facts) => $"{name}, {FactTopics.CountWords(answered, facts)}{(answered > 0 ? "" : " facts")}";
        W.Automation.AutomationProperties.SetName(fold, Named(name, answered, facts));
        fold.Expanded += SetupControls.OwnFold(fold, () =>
        {
            if (_filtering)
                return;
            _open.Add(TopicKey(name));
            _open.Remove(TopicShutKey(name));
        });
        fold.Collapsed += SetupControls.OwnFold(fold, () =>
        {
            if (_filtering)
                return;
            _open.Remove(TopicKey(name));
            _open.Add(TopicShutKey(name));
        });
        _topics.Add((fold, name, first));
        Children.Add(Card(fold, top: 10));
        void Recount()
        {
            var now = answeredNow();
            count.Text = FactTopics.CountWords(now, facts);
            W.Automation.AutomationProperties.SetName(fold, Named(name, now, facts));
        }
        return (fold, inside, Recount);
    }

    /// <summary>How long typing pauses before the search is applied (GOD-53, Ben's review of 2026-12-21: "search about 120
    /// ms after typing pauses, always on the latest text"): the first letter opened every topic with a match, laying their
    /// rows out for the first time in the keystroke (57-84 ms measured with one topic open), so the box lagged the typing.</summary>
    internal static readonly TimeSpan SearchPause = TimeSpan.FromMilliseconds(120);

    /// <summary>How many times a search has been applied to a form (<see cref="Filter"/>), for the renders to count (GOD-53:
    /// none in a keystroke, one after the pause).</summary>
    internal static int FilterPasses { get; private set; }

    /// <summary>Whether a part is the element or inside it (its own visual or logical parents).</summary>
    private static bool Within(W.DependencyObject element, W.DependencyObject? part)
    {
        for (var at = part; at is not null; at = at is M.Visual or System.Windows.Media.Media3D.Visual3D ? M.VisualTreeHelper.GetParent(at) ?? W.LogicalTreeHelper.GetParent(at) : W.LogicalTreeHelper.GetParent(at))
            if (ReferenceEquals(at, element))
                return true;
        return false;
    }

    /// <summary>A topic's "N answered" (the renders find it).</summary>
    internal const string TopicCountTag = "setup.facts.topic_count";

    /// <summary>The search over every fact's question: typed, the topics with a match open and the rest hide, the form
    /// not drawn again (the keyboard stays in the box). Each keystroke keeps the text (the box, its caret, the search kept
    /// in the open set) at once and applies it once typing pauses (<see cref="SearchPause"/>), on the box's latest text,
    /// pasted or cleared alike; Enter, Tab, a click in the step, or the keyboard leaving the box, applies it at once
    /// (GOD-53).</summary>
    private W.UIElement SearchBox()
    {
        var box = new C.TextBox { Text = Search, Margin = new W.Thickness(0, 8, 0, 0), Tag = SearchTag };
        W.Automation.AutomationProperties.SetName(box, FactTopics.SearchHint);
        var hint = Muted(FactTopics.SearchHint);
        hint.IsHitTestVisible = false;
        hint.Margin = new W.Thickness(6, 11, 0, 0);
        hint.Visibility = box.Text.Length == 0 ? W.Visibility.Visible : W.Visibility.Collapsed;
        var pause = new System.Windows.Threading.DispatcherTimer { Interval = SearchPause };
        void Apply()
        {
            pause.Stop();
            Filter();
        }
        pause.Tick += (_, _) => Apply();
        box.TextChanged += (_, _) =>
        {
            _open.RemoveWhere(k => k.StartsWith(SearchKey, StringComparison.Ordinal));
            if (box.Text.Length > 0)
                _open.Add(SearchKey + box.Text);
            hint.Visibility = box.Text.Length == 0 ? W.Visibility.Visible : W.Visibility.Collapsed;
            pause.Stop();                                    // the pause counts from the latest keystroke
            pause.Start();
        };
        box.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter && pause.IsEnabled)
                Apply();
        };
        // Tab: applied before the keyboard picks its next stop, so it never lands on a fold the search then hides
        // (GOD-53 review round 2)
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Tab && pause.IsEnabled)
                Apply();
        };
        // a click in the step mid-pause applies the search and is spent on it: the lines under the pointer are about to
        // open, move or hide, so it never opens or shuts a fold, or answers a line, the click didn't aim at (GOD-53
        // review round 2); a click in the box itself only places the caret
        _body.PreviewMouseDown += (_, e) =>
        {
            if (!pause.IsEnabled || Within(box, e.OriginalSource as W.DependencyObject))
                return;
            Apply();
            e.Handled = true;
        };
        // the keyboard gone from the box (Tab, a click elsewhere): never a search typed and not applied (a form drawn
        // again applies the kept search itself: Body)
        box.LostKeyboardFocus += (_, _) =>
        {
            if (pause.IsEnabled)
                Apply();
        };
        box.Unloaded += (_, _) =>
        {
            if (pause.IsEnabled)
                Apply();                                     // the form put away mid-pause (drawn again, another step): applied
        };
        var grid = new C.Grid();
        grid.Children.Add(box);
        grid.Children.Add(hint);
        return grid;
    }

    /// <summary>The search applied: a row shows when its question matches; a topic shows (open) when any of its rows
    /// does; "None of the others" hides while a search is typed (it states only lines on screen). No search: every row,
    /// and each topic opened or closed as the architect left it.</summary>
    private void Filter()
    {
        FilterPasses++;
        var search = Search;
        var any = search.Trim().Length > 0;
        _filtering = true;
        try
        {
            foreach (var (row, title, _) in _rows)
                row.Visibility = FactTopics.Matches(title, search) ? W.Visibility.Visible : W.Visibility.Collapsed;
            var shown = 0;
            foreach (var (topic, name, first) in _topics)
            {
                var hits = _rows.Count(r => ReferenceEquals(r.Topic, topic) && r.Row.Visibility == W.Visibility.Visible);
                shown += hits;
                ((W.FrameworkElement)topic.Parent).Visibility = !any || hits > 0 ? W.Visibility.Visible : W.Visibility.Collapsed;
                topic.IsExpanded = any ? hits > 0 : first ? !_open.Contains(TopicShutKey(name)) : _open.Contains(TopicKey(name));
            }
            if (_checklistFold is not null)
                _checklistFold.IsExpanded = any || _open.Contains(ChecklistMoreKey);
            foreach (var p in _noneParts)
                p.Visibility = any ? W.Visibility.Collapsed : W.Visibility.Visible;
            if (_useNone is not null && _useHidden is not null)
            {
                _useNone.Visibility = any ? W.Visibility.Collapsed : W.Visibility.Visible;
                _useHidden.Visibility = any ? W.Visibility.Visible : W.Visibility.Collapsed;
            }
            if (_noneHidden is not null)
                _noneHidden.Visibility = any && _noneParts.Count > 0 ? W.Visibility.Visible : W.Visibility.Collapsed;
            if (_noMatch is not null)
                _noMatch.Visibility = any && shown == 0 ? W.Visibility.Visible : W.Visibility.Collapsed;
        }
        finally
        {
            _filtering = false;
        }
    }

    private C.UIElementCollection Children => _body.Children;

    // ---- the building checklist (plan A1) ---------------------------------------------------------------------

    /// <summary>The building checklist's card (BuildingChecklist): each "does the building have it?" line with its
    /// answers, the first few shown and the rest folded, then "None of the others", the architect's own statement for
    /// the lines left blank. Nothing is answered for them: a blank line stays blank.</summary>
    private void Checklist(C.StackPanel inside, C.Expander topic, IReadOnlyList<ChecklistItem> items, Action recount)
    {
        // its topic's fold is its heading ("What's in the building": design pass section 5)
        var card = new C.StackPanel { Tag = ChecklistTag };
        card.Children.Add(Muted(BuildingChecklist.Intro, top: 2, wrap: true));
        // no counts held (none checked yet, Revit restarted, or the use or a core fact changed since): said, never a
        // card order that looks ranked (U7)
        // said once on the step: the More facts card above already said it (review round 2)
        if (!_countsLaterSaid && BuildingChecklist.CountsLaterWords(_screen, items) is { } later)
        {
            var note = Muted(later, top: 2, wrap: true);
            note.Tag = ChecklistCountsLaterTag;
            card.Children.Add(note);
        }
        // what the model shows, taken only with this click (plan A2): each drawn line still blank, its suggestion, and
        // each reading of none (GOD-97)
        // (a reading of none only on a line shown: never over the closed "N more", review round 2)
        var fromModel = ChecklistFromModel.Suggested(items, _draft, BuildingChecklist.OnScreen(items, _open.Contains(SetupView.ChecklistMoreKey)));
        if (fromModel.Count > 0)
        {
            var use = Button(ChecklistFromModel.UseWords(fromModel.Count), primary: false,
                             "Answers each line the model draws one on (Yes: it says what it found), and each line the last check read none of (No: it says why, yours to confirm). Nothing is saved until Save.");
            use.Tag = UseModelTag;
            use.HorizontalAlignment = W.HorizontalAlignment.Left;
            use.Margin = new W.Thickness(0, 6, 0, 0);
            use.Click += (_, _) => _do.UseModel(fromModel);
            card.Children.Add(use);
            // a search hides lines: a reading of none is stated only over lines on screen, so the button hides with
            // them, said (lines the model draws one on answer Yes, the safe side, but one click takes every line)
            if (fromModel.Any(x => items.Any(i => i.Mark == x.Mark && i.Hint is { ReadNone: true })))
            {
                _useNone = use;
                _useHidden = Muted(FactTopics.UseHiddenWords, top: 6);
                _useHidden.Visibility = W.Visibility.Collapsed;
                card.Children.Add(_useHidden);
            }
        }
        foreach (var i in items.Take(BuildingChecklist.Shown))
        {
            var row = (W.FrameworkElement)ChecklistRow(i, recount);
            card.Children.Add(row);
            _rows.Add((row, i.Title, topic));
        }
        if (items.Count > BuildingChecklist.Shown)
        {
            var rest = new C.StackPanel();
            foreach (var i in items.Skip(BuildingChecklist.Shown))
            {
                var row = (W.FrameworkElement)ChecklistRow(i, recount);
                rest.Children.Add(row);
                _rows.Add((row, i.Title, topic));
            }
            var more = items.Count - BuildingChecklist.Shown;
            var fold = new C.Expander
            {
                Header = Words($"{more} more", Body), IsExpanded = _open.Contains(ChecklistMoreKey), Content = rest,
                Margin = new W.Thickness(0, 6, 0, 0),
            };
            // drawn again on open or close: what "None of the others" covers, and its count, are the lines on screen
            fold.Expanded += SetupControls.OwnFold(fold, () => { if (!_filtering && _open.Add(ChecklistMoreKey)) _do.Redraw(); });
            fold.Collapsed += SetupControls.OwnFold(fold, () => { if (!_filtering && _open.Remove(ChecklistMoreKey)) _do.Redraw(); });
            _checklistFold = fold;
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
            var box = new ClickTick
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
            _noneParts.Add(box);
            _noneParts.Add(said);
            // the lines it covers, named before it is ticked (GOD-87; BuildingChecklist.Coverable stays the rule)
            var covered = BuildingChecklist.NoneCovers(items, _draft, foldOpen);
            if (BuildingChecklist.CoversWords(covered) is { } covers)
            {
                var named = Muted(covers, top: 2, wrap: true);
                named.Margin = new W.Thickness(20, 2, 0, 0);
                named.Tag = NoneCoversTag;
                named.ToolTip = Tip(BuildingChecklist.CoversAll(covered));
                card.Children.Add(named);
                _noneParts.Add(named);
            }
            if (stated > 0 && blank > 0)
            {
                var since = Muted($"{blank} more blank since (shown or changed after the tick): untick and tick again to cover them too.", top: 2);
                card.Children.Add(since);
                _noneParts.Add(since);
            }
            // a search hides lines: "None of the others" states only lines on screen, so it hides with them, said
            _noneHidden = Muted(FactTopics.NoneHiddenWords, top: 10);
            _noneHidden.Visibility = W.Visibility.Collapsed;
            card.Children.Add(_noneHidden);
        }
        else if (folded == 0 && BuildingChecklist.AllAnsweredWords(items, _draft) is { } answered)
            card.Children.Add(Muted(answered, top: 8));
        if (BuildingChecklist.DrawnLeftWords(items, _draft) is { } left)
        {
            var said = Muted(left, top: 4, wrap: true);
            said.Tag = DrawnLeftTag;
            card.Children.Add(said);
        }
        if (folded > 0)
            card.Children.Add(Muted(BuildingChecklist.FoldedBlankWords(folded, items.Count - BuildingChecklist.Shown), top: 4, wrap: true));
        // what the model scan found none of, folded under one short heading (GOD-87), never under each line
        var notFound = BuildingChecklist.NotFound(items, _draft);
        if (notFound.Count > 0)
        {
            var list = new C.StackPanel();
            foreach (var i in notFound)
            {
                var t = Muted(BuildingChecklist.NotFoundLine(i, _draft), top: 2, wrap: true);
                t.Tag = NotFoundLineTag;
                list.Children.Add(t);
            }
            var nf = new C.Expander
            {
                Header = Words(BuildingChecklist.NotFoundHeading, Caption, semibold: true), IsExpanded = _open.Contains(NotFoundKey),
                Content = list, Margin = new W.Thickness(0, 8, 0, 0), Tag = NotFoundTag,
            };
            nf.Expanded += SetupControls.OwnFold(nf, () => _open.Add(NotFoundKey));
            nf.Collapsed += SetupControls.OwnFold(nf, () => _open.Remove(NotFoundKey));
            card.Children.Add(nf);
        }
        inside.Children.Add(card);
    }

    /// <summary>The "Not found in model" fold's open key and tags, and the tag of the lines "None of the others" covers.</summary>
    internal const string NotFoundKey = "facts.checklist.not_found";
    internal const string NotFoundTag = "setup.checklist.not_found";
    internal const string NotFoundLineTag = "setup.checklist.not_found_line";
    internal const string NoneCoversTag = "setup.checklist.none_covers";

    /// <summary>A checklist line: its title (the law on hover) and its answers; none chosen is blank.</summary>
    private W.UIElement ChecklistRow(ChecklistItem i, Action recount)
    {
        var line = ChecklistLine(i, recount);
        if (HintRow(i) is not { } hint)
            return line;
        var box = new C.StackPanel();
        box.Children.Add(line);
        box.Children.Add(hint);
        return box;
    }

    private W.UIElement ChecklistLine(ChecklistItem i, Action recount)
    {
        var row = new C.DockPanel { Margin = new W.Thickness(0, 6, 0, 0), Tag = ChecklistRowTag };
        var control = (W.FrameworkElement)_c.Answer(i.Field, i.Choices, i.Title, inPlace: true, recount);
        // 8 px seen before the answer; a switch's undo arrow brings its own blank padding (the title keeps its width, 03f)
        control.Margin = new W.Thickness(YesNoSwitch.GapBefore(control, 8), 0, 0, 0);
        C.DockPanel.SetDock(control, C.Dock.Right);
        row.Children.Add(control);
        // what its answer can settle (plan A3: the biggest first; C6: alone, and with which others): the count beside its
        // answers, what it settles only with other answers under its title, so the title keeps its width
        if (BuildingChecklist.RulesBeside(i) is { } count)
        {
            var settles = Muted(count);
            settles.Margin = new W.Thickness(8, 0, 0, 0);
            settles.VerticalAlignment = W.VerticalAlignment.Center;
            settles.TextAlignment = W.TextAlignment.Right;
            settles.Tag = ChecklistRulesTag;
            C.DockPanel.SetDock(settles, C.Dock.Right);
            row.Children.Add(settles);
        }
        var words = Words(i.Title, Body, wrap: true);
        words.VerticalAlignment = W.VerticalAlignment.Center;
        words.ToolTip = Tip(i.Field.Law);
        var under = BuildingChecklist.RulesUnder(i);
        if (i.Shows is not null || under is not null)
        {
            // what the model shows of it (U2: a floor of rooms below the way in), and what it settles only with other
            // answers, said under the title
            var both = new C.StackPanel { VerticalAlignment = W.VerticalAlignment.Center };
            both.Children.Add(words);
            if (under is not null)
            {
                var more = Muted(under, top: 1, wrap: true);
                more.Tag = ChecklistRulesUnderTag;
                both.Children.Add(more);
            }
            if (i.Shows is { } shows)
                both.Children.Add(Muted(shows, top: 2, wrap: true));
            row.Children.Add(both);
        }
        else
            row.Children.Add(words);
        W.Automation.AutomationProperties.SetName(row, BuildingChecklist.RowName(i, _draft));
        if (i.Shows is not null)
            W.Automation.AutomationProperties.SetHelpText(row, i.Shows);
        return row;
    }

    /// <summary>What the model shows of a line (plan A2), under it: "Suggested Yes · 2 shafts or floor openings drawn: …", or
    /// "none found: …" with where it looked (words only, never an answer).</summary>
    private W.UIElement? HintRow(ChecklistItem i)
    {
        if (ChecklistFromModel.LineWords(i, _draft) is not { } said)    // "none found" folded under Not found in model
            return null;
        var t = Muted(said, top: 0, wrap: true);
        t.Tag = ChecklistHintTag;
        t.Margin = new W.Thickness(0, 0, 0, 2);
        return t;
    }

    // ---- More facts (GOD-21) ----------------------------------------------------------------------------------

    /// <summary>One fact: its question (the law on hover) over what it settles and where its answer came from; its answer
    /// on the right (a Yes / No switch, a number box), or under it where it needs the width (a list, a text).</summary>
    private W.UIElement FactRow(MoreFact i, Action recount)
    {
        var f = i.Field;
        var chosen = _draft.Chosen(f.Mark);
        var shown = chosen ?? f.CurrentChoice?.Value ?? f.Current;
        var row = new C.DockPanel { Margin = new W.Thickness(0, 10, 0, 0), Tag = MoreFactTag };
        var said = new C.StackPanel { VerticalAlignment = W.VerticalAlignment.Center };
        var title = Words(i.Title, Body, semibold: true, wrap: true);
        title.ToolTip = Tip(f.Law);
        said.Children.Add(title);
        var under = new C.WrapPanel { Margin = new W.Thickness(0, 2, 0, 0) };
        if (MoreFacts.RulesWords(i) is { } rules)
        {
            var count = Muted(rules, wrap: true);              // "settles 62 rules; 1 more with …" wraps, never cut (round 3)
            count.Tag = MoreRulesTag;
            count.VerticalAlignment = W.VerticalAlignment.Center;
            count.Margin = new W.Thickness(0, 0, 6, 0);
            under.Children.Add(count);
        }
        if (i.DrawnAgainst is { } against)
        {
            // a "no stairs" Yes while stairs are drawn (GOD-88): said, never cleared
            var drawn = Muted(against, wrap: true);
            drawn.Tag = MoreDrawnTag;
            drawn.VerticalAlignment = W.VerticalAlignment.Center;
            drawn.Margin = new W.Thickness(0, 0, 6, 0);
            under.Children.Add(drawn);
        }
        if (i.Source is { } source)
        {
            var chip = SetupFrame.Chip(source);
            chip.Margin = new W.Thickness(0);
            under.Children.Add(chip);
        }
        if (under.Children.Count > 0)
            said.Children.Add(under);
        if (i.Note is { } note)
        {
            // the alteration level held under another method: not used, and how to clear it (GOD-81)
            var line = Muted(note, top: 2, wrap: true);
            line.Tag = MoreNoteLineTag;
            said.Children.Add(line);
        }
        var picked = f.Kind == FieldKind.YesNo || f.Kind == FieldKind.Choice && !f.Many;
        var inline = picked || f.Kind is FieldKind.Number or FieldKind.Feet;
        if (inline)
        {
            var control = (W.FrameworkElement)(picked ? _c.Answer(f, f.Kind == FieldKind.YesNo ? SetupSteps.Choices(f) : f.Choices, i.Title, inPlace: true, recount) : _c.Control(f, shown, chosen));
            if (control is C.TextBox box)
                box.Width = 64;
            control.Margin = new W.Thickness(YesNoSwitch.GapBefore(control, 8), 0, 0, 0);
            control.VerticalAlignment = W.VerticalAlignment.Center;
            C.DockPanel.SetDock(control, C.Dock.Right);
            row.Children.Add(control);
            row.Children.Add(said);
        }
        else
        {
            var stack = new C.StackPanel();
            stack.Children.Add(said);
            stack.Children.Add(_c.Control(f, shown, chosen));
            row.Children.Add(stack);
        }
        // the Ground row's place line under the whole row, its full width (never squeezed beside the menu)
        if (f.Mark == Marks.GroundFrom)
            return new C.StackPanel { Children = { row, PlaceRow(shown) } };
        // what Gordium found of the kind "These are all the stairs / guards and handrails" states, beside the tick, so it
        // is never answered blind (GOD-82); the tick stays as it is: blank until clicked
        if (i.Found is not { } found)
            return row;                            // no problem line: SetupSteps.MoreFields asks only fields without one
        var both = new C.StackPanel();
        both.Children.Add(row);
        both.Children.Add(FoundPanel(found));
        return both;
    }

    /// <summary>A found list's open key: open until closed, kept across redraws.</summary>
    internal static string FoundShutKey(MarkDefinition tick) => "facts.found.shut:" + tick.Guid.ToString("N");

    /// <summary>The list beside a "These are all …" tick (GOD-82): "Gordium found 3 stairs: 2 on Level 1, 1 on Level 2"
    /// (folds the list), then each kind (stairs; railings on a stair, other railings, then those not measured) by level, bottom up, each element with Show (it
    /// is selected and zoomed to in Revit), each level with Show all; then that the answer is the architect's.</summary>
    private W.UIElement FoundPanel(FoundList found)
    {
        var box = new C.Border { CornerRadius = new W.CornerRadius(6), Padding = new W.Thickness(10, 6, 10, 8), Margin = new W.Thickness(0, 6, 0, 0), Tag = FoundTag };
        box.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgSelected);
        var head = Words(FoundBesideTicks.Words(found), Caption, semibold: true, wrap: true);
        head.Tag = FoundWordsTag;
        if (found.Count == 0)
        {
            var none = new C.StackPanel();
            none.Children.Add(head);
            if (found.Read)
                none.Children.Add(Muted(FoundBesideTicks.LinksWords, top: 4, wrap: true));
            none.Children.Add(Muted(FoundBesideTicks.YoursWords, top: 4, wrap: true));
            box.Child = none;
            return box;
        }
        var inside = new C.StackPanel { Margin = new W.Thickness(0, 2, 0, 0) };
        foreach (var g in found.Groups)
        {
            if (found.Tick != Marks.AllStairs || found.Groups.Count > 1)
                inside.Children.Add(Words($"{g.Heading}: {g.Count}", Caption, semibold: true, top: 6));
            foreach (var level in g.Levels)
            {
                var line = new C.DockPanel { Margin = new W.Thickness(0, 6, 0, 0), Tag = FoundLevelTag };
                if (level.Elements.Count > 1)
                {
                    var all = ShowLink($"Show all {level.Elements.Count}", $"Show all {level.Elements.Count} {FoundBesideTicks.Noun(g)} on {level.Level}",
                                       [.. level.Elements.Select(e => e.UniqueId)]);
                    C.DockPanel.SetDock(all, C.Dock.Right);
                    line.Children.Add(all);
                }
                line.Children.Add(Words(level.Level, Caption, semibold: true));
                inside.Children.Add(line);
                foreach (var e in level.Elements)
                {
                    var el = new C.DockPanel { Margin = new W.Thickness(12, 2, 0, 0), Tag = FoundElementTag };
                    var show = ShowLink("Show", $"Show {e.Name} on {level.Level}", [e.UniqueId]);
                    C.DockPanel.SetDock(show, C.Dock.Right);
                    el.Children.Add(show);
                    el.Children.Add(Words(FoundBesideTicks.Line(e, level, stair: g.Heading == FoundBesideTicks.StairsHeading), Caption, wrap: true));
                    W.Automation.AutomationProperties.SetName(el, $"{e.Name}, {level.Level}");
                    inside.Children.Add(el);
                }
            }
        }
        inside.Children.Add(Muted(FoundBesideTicks.LinksWords, top: 8, wrap: true));
        inside.Children.Add(Muted(FoundBesideTicks.YoursWords, top: 4, wrap: true));
        var key = FoundShutKey(found.Tick);
        var fold = new C.Expander
        {
            Header = head, Content = inside, IsExpanded = !_open.Contains(key), Tag = FoundFoldTag,
            HorizontalContentAlignment = W.HorizontalAlignment.Stretch,
        };
        W.Automation.AutomationProperties.SetName(fold, FoundBesideTicks.Words(found));
        fold.Expanded += SetupControls.OwnFold(fold, () => _open.Remove(key));      // its own event only (GOD-49, #666)
        fold.Collapsed += SetupControls.OwnFold(fold, () => _open.Add(key));
        box.Child = fold;
        return box;
    }

    /// <summary>A Show link: the elements selected and zoomed to in Revit (<see cref="SetupHandlers.Zoom"/>); nothing is
    /// answered or written.</summary>
    private C.Button ShowLink(string words, string name, IReadOnlyList<string> ids)
    {
        var link = CauseCardsView.Link(words, () => _do.Zoom(ids));
        W.Automation.AutomationProperties.SetName(link, name);
        link.Tag = FoundShowTag;
        link.Margin = new W.Thickness(8, 0, 0, 0);
        link.VerticalAlignment = W.VerticalAlignment.Center;
        return link;
    }

    /// <summary>The Ground row's place line (GOD-218): a Place button for the set Ground from names (chosen, else held)
    /// and what the project holds of it (SpotGrades.State); with no set named, the choice is asked first.</summary>
    private W.UIElement PlaceRow(string? groundWord)
    {
        var line = new C.StackPanel { Margin = new W.Thickness(0, 4, 0, 0), Tag = SpotsTag };
        if (SpotGrades.KindFor(groundWord) is not { } kind)
        {
            var ask = Muted(SpotGrades.ChooseFirst, wrap: true);
            ask.Tag = SpotsStateTag;
            line.Children.Add(ask);
            return line;
        }
        var place = Button(SpotGrades.Button(kind, _screen.Spots), primary: false, SpotGrades.ButtonTip(kind));
        place.Click += (_, _) => _do.PlaceSpots(kind);
        place.HorizontalAlignment = W.HorizontalAlignment.Left;
        place.Tag = SpotsButtonTag;
        line.Children.Add(place);
        var state = Muted(SpotGrades.State(kind, _screen.Spots, SpotGrades.PlainStated(_screen, _draft),
                                                SpotGrades.ToposolidStated(_screen, _draft)), top: 2, wrap: true);
        state.Tag = SpotsStateTag;
        line.Children.Add(_screen.Spots.Of(kind) == 0 ? Ink(state, PanelTokens.StatusReview) : state);
        return line;
    }

    /// <summary>The Ground row's place line, its button and its state (the renders find them by them).</summary>
    internal const string SpotsTag = "setup.more_facts.spots";
    internal const string SpotsButtonTag = "setup.more_facts.spots.place";
    internal const string SpotsStateTag = "setup.more_facts.spots.state";

    /// <summary>The screen's tags (the renders find them by them).</summary>
    internal const string MoreFactsTag = "setup.more_facts";
    internal const string MoreNoteTag = "setup.more_facts.note";
    internal const string MoreFactTag = "setup.more_facts.fact";
    internal const string MoreRulesTag = "setup.more_facts.rules";
    internal const string MoreDrawnTag = "setup.more_facts.drawn_against";
    internal const string MoreFoldTag = "setup.more_facts.fold";
    internal const string MoreNoteLineTag = "setup.more_facts.fact_note";
    internal const string FoundTag = "setup.more_facts.found";
    internal const string FoundWordsTag = "setup.more_facts.found.words";
    internal const string FoundFoldTag = "setup.more_facts.found.fold";
    internal const string FoundLevelTag = "setup.more_facts.found.level";
    internal const string FoundElementTag = "setup.more_facts.found.element";
    internal const string FoundShowTag = "setup.more_facts.found.show";

    /// <summary>The facts that settle only results of topics turned off (MoreFacts.Asked's OffTopic), folded apart under
    /// "N more for topics that are off" (docs/decisions/2026-12-04_check_first_topics.md): never dropped, answered as
    /// any other; left blank, their results stay Needs review.</summary>
    private void OffTopicFacts()
    {
        var fields = MoreFacts.Asked(_screen, _draft).OffTopic;  // less those the code books ask (T10) and those the project's work hides (GOD-81)
        if (fields.Count == 0)
            return;
        var inside = new C.StackPanel { Margin = new W.Thickness(0, 4, 0, 0) };
        inside.Children.Add(Muted(ProjectQuestions.OffBlank, top: 2, wrap: true));
        foreach (var f in fields)
        {
            inside.Children.Add(_c.MoreField(f));
            if (ExistingWorkFacts.NoteOf(f, _screen, _draft) is { } note)
            {
                // the alteration level held under another method, folded here too: not used, and how to clear it (GOD-81)
                var line = Muted(note, top: 2, wrap: true);
                line.Tag = MoreNoteLineTag;
                inside.Children.Add(line);
            }
        }
        var head = Words(ProjectQuestions.OffWords(fields.Count), Body, semibold: true);
        head.ToolTip = Tip("Facts only the topics you haven't ticked use. " + ProjectQuestions.OffBlank);
        var offWords = "Facts only the topics you haven't ticked use. " + ProjectQuestions.OffBlank;
        var fold = new C.Expander { Header = head, IsExpanded = _open.Contains(OffTopicKey), Content = inside, Tag = OffTopicTag };
        W.Automation.AutomationProperties.SetHelpText(fold, offWords);                            // review round 2 of PR B
        fold.Expanded += SetupControls.OwnFold(fold, () => _open.Add(OffTopicKey));
        fold.Collapsed += SetupControls.OwnFold(fold, () => _open.Remove(OffTopicKey));
        Children.Add(Card(fold, top: 12));
    }
}
