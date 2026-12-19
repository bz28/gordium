using Gordium.Revit.Reading;
using Gordium.Worker;
using static Gordium.Revit.Addin.SetupControls;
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

    /// <summary>A choice not saved taken back (the draft only): the fact shows what Project Information holds again, blank
    /// if it holds nothing. Nothing calls it yet: part 3 of GOD-21's Yes / No switch will, a tap on the chosen side taking
    /// back an unsaved choice (a saved answer still shows, as Project Information holds it).</summary>
    public Action<MarkDefinition> Forget { get; init; } = _ => { };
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
    /// <summary>The panel's type tokens for body text and captions (every Setup screen draws with them).</summary>
    internal const string Body = "type.body";
    internal const string Caption = "type.caption";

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
        // every screen draws through one set of controls (SetupControls) and one step contract (ISetupStep, GOD-21);
        // the tabs are as before until the step frame replaces them
        _controls = new SetupControls(screen, draft, handlers, open, SaveWords);
        _project = new ProjectStep(_controls);
        var codes = new CodeBooksStep(_controls);
        var more = new MoreFactsStep(_controls);
        if (ShowsRooms)
            Children.Add(((ISetupStep)new RoomsStep(_controls)).Body());
        else if (ShowsCodes)
            Children.Add(((ISetupStep)codes).Body());
        else
        {
            Children.Add(((ISetupStep)_project).Body());
            if (codes.GoverningCard() is { } governing)
                Children.Add(governing);
            Children.Add(((ISetupStep)more).Body());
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
    internal W.FrameworkElement? Used => _controls.Used;

    private readonly SetupControls _controls;
    private readonly ProjectStep _project;

    /// <summary>The address box's tag, and the lookup's lines' (the renders find them).</summary>
    internal const string AddressTag = "setup.address";
    internal const string FoundTag = "setup.found";

    /// <summary>The statement's tick's tag (the renders find it).</summary>
    internal const string OthersTag = "setup.others";

    /// <summary>A room's tag (the renders count the rows by it).</summary>
    internal const string RoomTag = "setup.room";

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

    /// <summary>A step row's tag (the renders count the steps by it).</summary>
    internal const string StepTag = "setup.step";

    /// <summary>The count line above the steps ("Address and 5 facts: 0 of 6 set").</summary>
    internal const string CountTag = "setup.count";

    /// <summary>The width kept for the count's bar (and the gap before it) when the count's words wrap.</summary>
    internal const double BarRoom = 64;

    /// <summary>A step title's tag where it carries its fact's help on hover (the renders find it by it).</summary>
    internal const string HelpTag = "setup.help";

    internal const string StoriesKey = "stories";
    internal const string StoriesTag = "setup.stories";

    /// <summary>The suggestions' and Accept all's tags (the renders find them by them).</summary>
    internal const string SuggestionTag = "setup.suggestion";
    internal const string AcceptAllTag = "setup.accept_all";
    internal const string GoverningTag = "setup.governing";

    internal const string GoverningKey = "governing";

    /// <summary>The "Checks against" line's open key and tag.</summary>
    internal const string ChecksAgainstKey = "checks_against";
    internal const string ChecksAgainstTag = "setup.checks_against";

    /// <summary>The groups' box's tag, and each group's tick's (the renders find them).</summary>
    internal const string GroupsTag = "setup.groups";
    internal const string GroupTag = "setup.group";

    /// <summary>What the groups' box says with none ticked: not stated (never a default group).</summary>
    internal const string NoGroups = "Tick the groups";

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

    internal const string MoreKey = "more";

    internal const string OffTopicKey = "offtopic";

    /// <summary>The fold's tag (the renders find it by it).</summary>
    internal const string OffTopicTag = "setup.off_topic";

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
        _project.Refresh(live);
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
}
