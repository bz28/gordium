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
    /// <summary>The Ground row's Place button (GOD-218): Revit's picks of the ground, each placing a spot-grade marker of
    /// the set Ground from names, at once, the session one undo step (SetupRun.PlaceSpots).</summary>
    public Action<SpotKind> PlaceSpots { get; init; } = _ => { };

    /// <summary>A tab chosen: "" for Project, <see cref="SetupView.RoomsTab"/> or <see cref="SetupView.CodesTab"/>.</summary>
    public Action<string> Tab { get; init; } = _ => { };

    /// <summary>"Check as stated" on the card where stated facts contradict the occupancy groups (GOD-264,
    /// <see cref="GroupsContradiction"/>): the stamp written on Project Information at once (one Ctrl+Z).</summary>
    public Action ConfirmGroups { get; init; } = () => { };

    /// <summary>A screen of the flow shown (GOD-21): by Back, Continue, a progress bar part, or the summary's Edit (its
    /// second argument true: Back and Continue then return to the summary). Nothing is written.</summary>
    public Action<SetupPage, bool> Page { get; init; } = (_, _) => { };

    /// <summary>Continue on the code books step: the books confirmed with the facts as they are now
    /// (<see cref="SetupSummary.ConfirmedKey"/>), then the next screen.</summary>
    public Action<SetupPage, bool> ConfirmBooks { get; init; } = (_, _) => { };

    /// <summary>Selects elements as Select does, saying nothing at the pane's top: the screen says it beside what was
    /// clicked (Ben's walkthrough of step 3, 2026-12-19: the long line pushed the screen down). The callback gets how many
    /// were found and selected, and runs only when the selection was made (never while another document is active: the
    /// pane's top says to switch; review round 2).</summary>
    public Action<IReadOnlyList<string>, Action<int>> SelectHere { get; init; } = (_, _) => { };

    /// <summary>The rooms Gordium can't read shown (GOD-236): selected with their tags, the plan of the level most are
    /// on opened and zoomed to them (they have no outline, so a selection alone highlights nothing); the callback gets
    /// what was done, and runs only when the selection was made, as <see cref="SelectHere"/>'s.</summary>
    public Action<IReadOnlyList<string>, Action<RoomsShown>> ShowRoomsHere { get; init; } = (_, _) => { };

    /// <summary>A list page's Accept (GOD-21's list pages, Ben 2026-12-19): the list's key, Gordium's suggestions written
    /// now as one undo step (as Accept), and the words step 3 says once they are written whole ("Saved 2 picks in Escape
    /// windows"): only then does the page close; a write refused keeps it open, saying why.</summary>
    public Action<string, IReadOnlyList<Suggestion>, string> AcceptList { get; init; } = (_, _, _) => { };

    /// <summary>A list page's Save: the list's key, its share of Save and check's writes (ListPages.Writes, made again on
    /// Revit's thread from the model read then) written now as one undo step, and the words step 3 says once written whole.</summary>
    public Action<string, string> SaveList { get; init; } = (_, _) => { };

    /// <summary>A flat tick list's Save, confirmed (Ben, 2026-12-20): the list's key, its name, and the rows as the
    /// confirmation showed them; FlatTicks.SaveWrites, made again on Revit's thread from the model read then (a window
    /// drawn or renamed since is never written), written now as one undo step; step 3 says what was saved.</summary>
    public Action<string, string, IReadOnlyList<SeenRow>> SavePage { get; init; } = (_, _, _) => { };

    /// <summary>"None of these" on an Escape openings list (the design pass, screen 4): every box it lists unticked by the
    /// architect (the mark, each element's UniqueId and the name it was shown under), the draft only, written on Save.</summary>
    public Action<MarkDefinition, IReadOnlyList<(string Id, string Name)>> UntickMarks { get; init; } = (_, _) => { };

    /// <summary>A row's name clicked on a list page: its elements selected in Revit and shown (zoomed to), as Revit's own
    /// Show does; said at the pane's top only when it can't be done.</summary>
    public Action<IReadOnlyList<string>> Zoom { get; init; } = _ => { };

    /// <summary>A room ticked or unticked in the Sleeping rooms tab (the draft only, written on Save).</summary>
    public Action<string, bool> TickRoom { get; init; } = (_, _) => { };

    /// <summary>A per-room Yes / No line's box ticked (true: Yes) or unticked (false: No) by the architect: the mark, the
    /// room's UniqueId and the name it was shown under (the draft only, written on Save: GOD-21 idea 2).</summary>
    public Action<MarkDefinition, string, string, bool> TickMark { get; init; } = (_, _, _, _) => { };

    /// <summary>A room's chip pressed (GOD-76): the list's key, its mark, the chip as drawn, and what was done (a click,
    /// or Mark No / a right-click). RoomChips.Press decides the answer from the draft as it is now (the draft only,
    /// written on Save); a plain click never makes a No.</summary>
    public Action<string, MarkDefinition, TickBox, ChipAction> Chip { get; init; } = (_, _, _, _) => { };

    /// <summary>A chip's own answer kept just before its click (RoomChips.Capture): what <see cref="ChipBack"/> puts back.</summary>
    public Action<string, MarkDefinition, TickBox> ChipBefore { get; init; } = (_, _, _) => { };

    /// <summary>A double click's second press on a chip: its first click undone (RoomChips.Restore, from the answer
    /// <see cref="ChipBefore"/> kept), never pressed again (review round 1 of GOD-76).</summary>
    public Action<string, MarkDefinition, TickBox> ChipBack { get; init; } = (_, _, _) => { };

    /// <summary>A word picked from an element's menu (GOD-21's drop-downs): the mark, what it is on, the name it was shown
    /// under, and the word (null: the pick taken back). The draft only, written on Save.</summary>
    public Action<MarkDefinition, string, string, string?> Pick { get; init; } = (_, _, _, _) => { };

    /// <summary>"The unticked ones are No" on a list (its key: TickList.Key), for exactly the rooms (UniqueIds) its boxes
    /// showed not answered; the flow covers only those still not answered (the draft only, written on Save).</summary>
    public Action<string, IReadOnlyList<string>> StateNo { get; init; } = (_, _) => { };

    /// <summary>The statement taken back on a list (its key): every box it covered blank again.</summary>
    public Action<string> TakeBackNo { get; init; } = _ => { };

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

    /// <summary>The district the lookup isn't sure of confirmed by the architect (ScreenOne.Doubt's Confirm): chosen with its
    /// map's source where the field doesn't show it yet, and confirmed (the draft only, written on Save).</summary>
    public Action<string> ConfirmZone { get; init; } = _ => { };

    /// <summary>Accept the five facts' suggestions (the draft only, written on Save: never a fact without this click).</summary>
    public Action<IReadOnlyList<FactSuggestion>> AcceptFacts { get; init; } = _ => { };

    /// <summary>The edition chosen in Code that governs ("" the edition in force, "earlier:2020"), kept on Project
    /// Information (Gordium: Code edition).</summary>
    public Action<string> Edition { get; init; } = _ => { };

    /// <summary>"Check zoning only": the check with only the district known, the results shown for Zoning alone.</summary>
    public Action ZoningOnly { get; init; } = () => { };

    /// <summary>A choice not saved taken back (the draft only): the fact shows what Project Information holds again, blank
    /// if it holds nothing. Takes back an unsaved choice: the Yes / No switch's selected side clicked again
    /// (SetupControls.ForgetFrom; a saved answer still shows, as Project Information holds it).</summary>
    public Action<MarkDefinition> Forget { get; init; } = _ => { };
}

/// <summary>
/// The Setup form in the Gordium pane (docs/decisions/2026-11-22_setup_form.md; UI polish changes 1 to 8, Ben
/// approved 2026-11-23): only the things the check needs, as numbered steps above the fold ("Set 6 things to check
/// this project", "0 of 6 set"), each with its help and the law on its title's hover; a step's circle turns ✓ once set
/// (never an amber "needed": status colours are for results); every optional fact in one fold, "More facts
/// (optional)"; one sticky footer: Check, or Check again once checked (enabled only with the five facts: Ben's decision 1 of 2026-12-06), Check zoning only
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

    /// <summary>Whether a check's results were shown in this pane (the footer's word: Check, then Check again).</summary>
    private readonly bool _checkedBefore;
    private readonly SetupDraft _draft;
    private readonly SetupHandlers _do;
    private readonly HashSet<string> _open;

    /// <param name="screen">What to show.</param>
    /// <param name="draft">The architect's choices not saved yet.</param>
    /// <param name="handlers">The actions.</param>
    /// <param name="notice">Why the form is shown now (a check refused), or null.</param>
    /// <param name="open">The folds the architect opened (kept across every redraw).</param>
    /// <param name="checkedBefore">Whether a check's results were shown in this pane: the footer's check is "Check" before,
    /// then "Check again", the header's names (the redesign: one name, never Start check).</param>
    internal SetupView(SetupScreen screen, SetupDraft draft, SetupHandlers handlers, string? notice, HashSet<string> open, bool checkedBefore = false)
    {
        _checkedBefore = checkedBefore;
        _screen = screen;
        _draft = draft;
        _do = handlers;
        _open = open;
        // the screen this form draws, kept as it was built: the open set is shared and changes before the next form is
        // made (review round 2 of the GOD-7 Setup: read live, the form shown before always seemed to be on the new tab)
        Page = SetupPages.Of(open);
        FromSummary = SetupPages.FromSummary(open);
        ShowsRooms = Page == SetupPage.Rooms;
        ShowsCodes = Page == SetupPage.CodeBooks;
        Margin = new W.Thickness(12, 4, 12, FootPad);
        // every screen draws through one set of controls (SetupControls) and one step contract (ISetupStep), in one frame
        // (SetupFrame, GOD-21): its progress bar, "Step N of 4 · Name" and question; the summary for a project set up
        _controls = new SetupControls(screen, draft, handlers, open, SaveWords);
        _project = new ProjectStep(_controls);
        _steps = new Dictionary<SetupPage, ISetupStep>
        {
            [SetupPage.Project] = _project,
            [SetupPage.CodeBooks] = new CodeBooksStep(_controls),
            [SetupPage.Rooms] = new RoomsStep(_controls),
            [SetupPage.MoreFacts] = new MoreFactsStep(_controls),
        };
        W.UIElement? page = null;
        if (_steps.GetValueOrDefault(Page) is RoomsStep { List: not null } rooms)
        {
            // a list's own page: "‹ Back" and its name in place of the steps' bar and question, usable while a check runs
            // (read only, as the bar is); its body made first, the head counting only what the body doesn't say
            page = ((ISetupStep)rooms).Body();
            _tabs = rooms.PageHead();
            Children.Add(_tabs);
        }
        else if (Page != SetupPage.Summary)
        {
            _tabs = SetupFrame.Head(Page, _steps[Page], p => _do.Page(p, FromSummary));
            Children.Add(_tabs);
        }
        Children.Add(_gap);
        if (notice is { Length: > 0 })
            Children.Add(Banner(PanelStatus.Review, PanelTokens.StatusReviewFill, PanelTokens.StatusReview,
                                Words(notice, Body, wrap: true), bottom: 4, top: 6));
        if (Page == SetupPage.Summary)
            Children.Add(_tabs = SetupFrame.Summary(SetupPages.Steps.Select(p => (p, _steps[p])).ToList(), p => _do.Page(p, true)));
        else
        {
            Children.Add(page ?? _steps[Page].Body());
        }
        // a list's own page on step 3 (GOD-21's list pages): its actions pinned in place of the form's foot
        Footer = _steps.GetValueOrDefault(Page) is RoomsStep { PageFoot: { } foot } ? foot : MakeFooter();
    }

    /// <summary>The list whose page step 3 shows, as the open set held it when the form was built; null for its cards.</summary>
    internal string? ListKey => _steps.GetValueOrDefault(Page) is RoomsStep { List: { } list } ? list : null;

    /// <summary>The list's page closed (‹ Back, Esc, the foot's Back): step 3's cards again, every pick kept in the draft.</summary>
    internal void CloseList()
    {
        ListPages.Close(_open);
        _do.Redraw();
    }

    /// <summary>The screens' keys in the folds kept open (one at most: none is step 1, The project).</summary>
    internal const string RoomsTab = SetupPages.RoomsKey;
    internal const string CodesTab = SetupPages.CodeBooksKey;

    /// <summary>The screen this form draws (<see cref="SetupPages.Of"/>, as the open set held it when it was built).</summary>
    internal SetupPage Page { get; }

    /// <summary>The step shown was opened by the summary's Edit: Back and Continue return to it.</summary>
    internal bool FromSummary { get; }

    private readonly Dictionary<SetupPage, ISetupStep> _steps;

    /// <summary>The Rooms step is shown.</summary>
    internal bool ShowsRooms { get; }

    /// <summary>The Code books step is shown (a check's progress then leaves it in view: ResultsView.Progress).</summary>
    internal bool ShowsCodes { get; }

    /// <summary>The frame's head (its progress bar), or the summary (its rows, Edit only going to a screen): usable while a
    /// check runs, every screen can be looked at (review round 1 of part 1).</summary>
    private readonly C.StackPanel? _tabs;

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

    /// <summary>A check asked for and not yet ended (from the click on Save and check, Save anyway and check or Check
    /// zoning only until the check begins, or the save ends without one: ResultsView.Busy; the live check of 2026-12-20
    /// found the foot still clickable while Revit hadn't taken the click, so two saves or checks could be queued): the
    /// whole foot greyed and its clicks ignored. Kept on the
    /// form, never on a button, so the foot's own gates (SaveWords, each keystroke) never enable a button under it.</summary>
    internal bool Waiting
    {
        get => _waiting;
        set
        {
            _waiting = value;
            Footer.IsEnabled = !value;
            if (value)
                ShowTipsDisabled(Footer);                    // each control's own tip (what it does) still shown while greyed
        }
    }

    private bool _waiting;

    /// <summary>Every control under <paramref name="root"/> with a tooltip shows it while disabled (the form read only).</summary>
    private static void ShowTipsDisabled(W.DependencyObject root)
    {
        if (root is W.FrameworkElement { ToolTip: not null } tipped)
            C.ToolTipService.SetShowOnDisabled(tipped, true);
        foreach (var child in W.LogicalTreeHelper.GetChildren(root).OfType<W.DependencyObject>())
            ShowTipsDisabled(child);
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

    /// <summary>A Yes / No tap of this form is being passed on: the redraw it asks for waits until the pane has shown the
    /// tap (<see cref="SetupControls.InPlace"/>, GOD-52).</summary>
    internal bool InPlace => _controls.InPlace;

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

    /// <summary>The tick's name for screen readers and UI automation: "Check code book: " and the book's title.</summary>
    internal static string CodeTickName(CodeInForce c) => "Check code book: " + c.Title;

    /// <summary>A step row's tag (the renders count the steps by it).</summary>
    internal const string StepTag = "setup.step";

    /// <summary>A step title's tag where it carries its fact's help on hover (the renders find it by it).</summary>
    internal const string HelpTag = "setup.help";

    internal const string StoriesKey = "stories";
    internal const string StoriesTag = "setup.stories";

    /// <summary>The suggestions' and Accept all's tags (the renders find them by them).</summary>
    internal const string SuggestionTag = "setup.suggestion";
    internal const string AcceptAllTag = "setup.accept_all";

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
    internal const string ChecklistRulesUnderTag = "setup.checklist.rules_under";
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

    /// <summary>Continue (or Done), when this screen has one: greyed while the address is missing (SaveWords).</summary>
    private C.Button? _continue;
    private C.TextBlock? _footWords;
    private W.FrameworkElement? _undo;
    /// <summary>The Undo changes link's tag (the renders find it by it).</summary>
    internal const string UndoTag = "setup.undo";
    private W.FrameworkElement? _zoningOnly;

    /// <summary>The form's one action, for the pane to pin at its foot (never scrolled away): Save and check (greyed
    /// until the five facts are set), Check zoning only, Undo changes, and one line on what Save writes.</summary>
    internal C.Border Footer { get; private set; } = new();

    /// <summary>Back's and Continue's tags (the renders find them).</summary>
    internal const string BackTag = "setup.back";
    internal const string ContinueTag = "setup.continue";

    /// <summary>Save and check is the footer's action on the last step and on the summary; Back / Continue on the steps
    /// before it, nothing written until the end (GOD-21). The Save button is made on every screen (its words and whether
    /// it can be clicked follow the draft there too) and shown only where it is the action.</summary>
    private bool SaveShown => Page is SetupPage.MoreFacts or SetupPage.Summary;

    /// <summary>A double click's second press on Back or Continue: never taken (SetupPages.SecondClick).</summary>
    private static void SecondClickIgnored(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (SetupPages.SecondClick(e.ClickCount))
            e.Handled = true;
    }

    private C.Border MakeFooter()
    {
        var p = new C.StackPanel();
        var line = new C.WrapPanel();                           // the links under Save in a narrow pane
        if (SetupPages.Back(Page, FromSummary) is { } back)
        {
            var b = Button(back == SetupPage.Summary ? "Back to summary" : "Back", primary: false, "Goes to " + SetupPages.StepName(back) + "; nothing is written");
            b.Padding = new W.Thickness(10, 0, 10, 1);
            b.Margin = new W.Thickness(0, 0, 8, 2);
            b.Tag = BackTag;
            b.Click += (_, _) => _do.Page(back, false);
            b.PreviewMouseLeftButtonDown += SecondClickIgnored;
            line.Children.Add(b);
        }
        if (SetupPages.Next(Page, FromSummary) is { } next)
        {
            var words = next == SetupPage.Summary ? "Done" : "Continue";
            var c = Button(words, primary: true, "Goes to " + SetupPages.StepName(next) + "; nothing is written until Save and check");
            c.Padding = new W.Thickness(10, 0, 10, 1);
            c.Margin = new W.Thickness(0, 0, 12, 2);
            c.Tag = ContinueTag;
            _continue = c;
            // Continue on the code books confirms them with the facts as they are (the summary's highlight goes)
            c.PreviewMouseLeftButtonDown += SecondClickIgnored;
            c.Click += (_, _) =>
            {
                if (Page == SetupPage.CodeBooks)
                    _do.ConfirmBooks(next, false);
                else
                    _do.Page(next, false);
            };
            line.Children.Add(c);
        }
        // Save and check is a save: where it would write a flat tick list's No that leaves a bedroom (or unit) with none,
        // it says so first, as the page's Save does (FlatTicks.SaveAndCheckWarning; coordinator, 2026-12-20), and saves
        // and checks only on "Save anyway and check"; Go back saves nothing and checks nothing
        var open = _controls.Open;
        _anyway = null;                                      // this foot's own, if it draws one
        var confirming = SaveConfirmation(open);
        if (confirming is not null)
            p.Children.Add(confirming);
        var save = Button(PaneWords.SaveAndCheck(0), primary: true, SaveTip);
        _save = save;
        // its tooltip says what it waits for, so it shows while greyed too (GOD-64 live re-check: "Confirm the occupancy
        // groups for the use to start the check" sat on a disabled button and was never seen)
        C.ToolTipService.SetShowOnDisabled(save, true);
        save.Click += (_, _) => Confirmed(open, FlatTicks.SaveCheckConfirmKey, _do.Save);
        // a slim button (GOD-6: "a lot smaller in vertical size"): the foot keeps more of the form in view
        save.Padding = new W.Thickness(10, 0, 10, 1);
        save.Margin = new W.Thickness(0, 0, 12, 2);
        save.Tag = SaveTag;
        save.Visibility = SaveShown && confirming is null ? W.Visibility.Visible : W.Visibility.Collapsed;
        line.Children.Add(save);
        // Ben's decision 1 of 2026-12-06: the five facts before checking ("Check without them" is gone); "Check zoning
        // only" while only the district is known: always made, shown as what is typed allows (SaveWords, run below and on
        // each keystroke; review round 2 of the eval fixes: made only when offered as drawn, it never came for a box emptied
        // after all five were chosen)
        {
            var zoning = CauseCardsView.Link(PaneWords.CheckZoningOnly, () => Confirmed(open, FlatTicks.ZoningOnlyConfirmKey, _do.ZoningOnly));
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

    /// <summary>Save and check's confirmation's tags (the renders find them).</summary>
    internal const string SaveCheckConfirmTag = "setup.save_check_confirm", SaveCheckConfirmTextTag = "setup.save_check_confirm_text",
                          SaveAnywayTag = "setup.save_anyway", SaveCheckBackTag = "setup.save_check_back";

    /// <summary>Whether the confirmation's "Save anyway and check" may act, as the button it came from: Save and check with
    /// the five facts and the code books confirmed, Check zoning only while it is offered (review rounds 3 and 4 of #546).</summary>
    private bool AnywayAllowed(string key, HashSet<string> open) =>
        key == FlatTicks.SaveCheckConfirmKey
            ? SetupSteps.CanStart(_screen, _draft) && !SetupSummary.BooksNeedConfirm(_screen, _draft, open)
            : SetupSteps.ZoningOnly(_screen, _draft);

    // the open confirmation's Save anyway and the key it came from, kept enabled as the gates change with each keystroke
    private (C.Button Button, string Key)? _anyway;

    /// <summary>Save and check (or Check zoning only) clicked: straight on where nothing it writes needs saying; else its
    /// confirmation opened in the foot, nothing written and nothing checked.</summary>
    private void Confirmed(HashSet<string> open, string key, Action go)
    {
        if (Waiting)                                         // a check already asked for: never a second (GOD-45)
            return;
        if (FlatTicks.SaveAndCheckWarning(_screen, _draft) is null)
        {
            open.Remove(FlatTicks.SaveCheckConfirmKey);
            open.Remove(FlatTicks.ZoningOnlyConfirmKey);
            go();
            return;
        }
        open.Remove(key == FlatTicks.SaveCheckConfirmKey ? FlatTicks.ZoningOnlyConfirmKey : FlatTicks.SaveCheckConfirmKey);
        open.Add(key);
        _do.Redraw();
    }

    /// <summary>The confirmation over the foot's buttons while one is open and still has something to say, else null
    /// (a tick changed since that leaves nothing to say: the key goes, the buttons act at once).</summary>
    private C.StackPanel? SaveConfirmation(HashSet<string> open)
    {
        var key = open.Contains(FlatTicks.SaveCheckConfirmKey) ? FlatTicks.SaveCheckConfirmKey
                : open.Contains(FlatTicks.ZoningOnlyConfirmKey) ? FlatTicks.ZoningOnlyConfirmKey : null;
        if (key is null)
            return null;
        if (FlatTicks.SaveAndCheckWarning(_screen, _draft) is not { } words)
        {
            open.Remove(key);
            return null;
        }
        var panel = new C.StackPanel { Tag = SaveCheckConfirmTag, Margin = new W.Thickness(0, 0, 0, 8) };
        var text = Ink(Words(words, Body, wrap: true), PanelTokens.StatusReview);
        text.Tag = SaveCheckConfirmTextTag;
        var said = new C.Border { Child = new C.ScrollViewer { Content = text, MaxHeight = FlatTicks.WordsMaxHeight, VerticalScrollBarVisibility = C.ScrollBarVisibility.Auto }, CornerRadius = new W.CornerRadius(4), Padding = new W.Thickness(10, 6, 10, 6), Margin = new W.Thickness(0, 0, 0, 8) };
        said.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.StatusReviewFill);
        W.Automation.AutomationProperties.SetLiveSetting(said, W.Automation.AutomationLiveSetting.Assertive);
        panel.Children.Add(said);
        var buttons = new C.WrapPanel();
        var anyway = Button(FlatTicks.SaveAnyway, primary: false, "Saves exactly what is said above, then checks");
        anyway.Tag = SaveAnywayTag;
        // only while what it came from could act itself (review round 3 of #546), followed as the architect types (round 4)
        anyway.IsEnabled = AnywayAllowed(key, open);
        _anyway = (anyway, key);
        anyway.Padding = new W.Thickness(10, 0, 10, 1);
        anyway.Margin = new W.Thickness(0, 0, 8, 0);
        anyway.Click += (_, _) =>
        {
            if (Waiting)                                     // a check already asked for: never a second (GOD-45)
                return;
            // asked again at the click: a box typed in since the foot was drawn (no redraw) may have closed its gate
            if (!AnywayAllowed(key, open))
            {
                anyway.IsEnabled = false;
                return;
            }
            open.Remove(key);
            if (key == FlatTicks.SaveCheckConfirmKey)
                _do.Save();
            else
                _do.ZoningOnly();
        };
        var back = Button(FlatTicks.GoBack, primary: true, "Nothing is saved and nothing is checked");
        back.Tag = SaveCheckBackTag;
        back.Padding = new W.Thickness(10, 0, 10, 1);
        back.Click += (_, _) =>
        {
            open.Remove(key);
            _do.Redraw();
        };
        buttons.Children.Add(back);                          // Go back first and the primary: a fail is never saved unread
        buttons.Children.Add(anyway);
        panel.Children.Add(buttons);
        return panel;
    }

    private static readonly string SaveTip =
        $"Writes what you chose to Project Information as one undo step ({SetupWrites.FactsTransaction}), then checks";

    private int Changes() => PaneWords.Unsaved(_screen, _draft);      // the footer's count too

    /// <summary>The Save button's words and whether it can be clicked, from the draft now (a box typed in updates it
    /// without the form being drawn again, so the click on Save is never lost to a redraw).</summary>
    private void SaveWords()
    {
        if (_anyway is { } a)
            a.Button.IsEnabled = AnywayAllowed(a.Key, _controls.Open);
        if (_save is null)
            return;
        var changes = Changes();
        // the check starts only with the five facts (decision 1), and never on an edition Gordium doesn't cover
        // with what was typed since the form was drawn, as the footer under it counts (eval of the UX stack)
        // and, from the last step or the summary, never while the code books are to be confirmed again (GOD-21: a fact
        // that decides them changed; Continue on the code books step confirms them)
        var confirm = SetupSummary.BooksNeedConfirm(_screen, _draft, _controls.Open);
        var start = SetupSteps.CanStart(_screen, _draft) && !confirm;
        // the steps as typed: each row's "Set", its source chip and the address's "needed" line follow every keystroke, as
        // Start does (eval of the UX stack: an unset row stood beside a typed fact and an enabled Start)
        var live = SetupSteps.Of(_screen, _draft);
        _project.Refresh(live);
        // Continue looks and is disabled while the address is missing: every later step waits for it, as the footer says
        // (Ben's walkthrough, 2026-12-19: an accent Continue stood over "Add the address to continue")
        // and on screen 1, until every answer on it is in: the address looked up (or the lookup failed), each fact
        // answered; the footer names what is missing (Ben's walkthrough, 2026-12-19)
        var waits = Page == SetupPage.Project ? ScreenOne.ContinueWaits(_screen, _draft, live) : null;
        if (_continue is not null)
            _continue.IsEnabled = Page == SetupPage.Project ? waits is null : !SetupSteps.AddressMissing(live);
        if (_undo is not null)
            _undo.Visibility = PaneWords.AnyUnsaved(_screen, _draft) ? W.Visibility.Visible : W.Visibility.Collapsed;
        // waiting, Start says what for, never a greyed "Save 2 and check" (eval of the UX stack)
        _save.Content = !SetupSteps.CanStart(_screen, _draft) ? PaneWords.StartWaits(live, _screen.Edition.Blocked)
            : confirm ? PaneWords.ConfirmBooksFirst
            : PaneWords.SetupCheck(changes, _checkedBefore);
        W.Automation.AutomationProperties.SetName(_save, (string)_save.Content);
        _save.IsEnabled = start;
        // the zoning-only link as Start: gone once the last fact is typed, back if one is emptied (review rounds 1 and 2
        // of the eval fixes: both showed at once until the form was drawn again; a link not offered as drawn never came)
        if (_zoningOnly is not null)
            _zoningOnly.Visibility = Page == SetupPage.Project && SetupSteps.ZoningOnly(_screen, _draft) ? W.Visibility.Visible : W.Visibility.Collapsed;
        if (_footWords is not null)
        {
            // waiting only for the code books to be confirmed again: said so, never "Saves N facts... Then checks" under a
            // greyed button (review round 1 of part 1)
            var said = confirm && SetupSteps.CanStart(_screen, _draft) ? PaneWords.ConfirmBooksWhy : PaneWords.FactsFooter(_screen, _draft);
            _footWords.Text = said;
            // only what is missing on this step (SetupPages.FootSays): never step 1's facts under step 3's foot
            _footWords.Visibility = start || !SetupPages.FootSays(Page, confirm && SetupSteps.CanStart(_screen, _draft)) ? W.Visibility.Collapsed : W.Visibility.Visible;
            if (Page == SetupPage.Project)
            {
                _footWords.Text = waits ?? "";
                _footWords.Visibility = waits is null ? W.Visibility.Collapsed : W.Visibility.Visible;
            }
            // ready, the sentence already says what Save writes and that it checks; waiting, it says why, then what Save does
            // (review round 1 of PR B: "then checks" was said twice, and the tooltip didn't wrap)
            _save.ToolTip = Tip(start ? said : said + "\n\n" + SaveTip);
        }
    }
}
