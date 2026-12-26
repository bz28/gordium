using Gordium.Revit.Reading;
using W = System.Windows;
using C = System.Windows.Controls;
using M = System.Windows.Media;
using I = System.Windows.Input;

namespace Gordium.Revit.Addin;

/// <summary>What a cause card asks Revit (on its thread, through PanelActions): select its elements and zoom to
/// them, and, for a mark, bring up Properties; What names them in the panel's line.</summary>
internal sealed record CardRequest(CauseCard Card, CardAction Action, IReadOnlyList<string> Elements, string What);

/// <summary>What one check put in the panel: the rows (or what to fill in first), with the project's labels for each
/// element, made on Revit's thread when the check ran (the panel never asks Revit anything itself).</summary>
/// <param name="Project">The project checked (its title).</param>
/// <param name="When">When it was checked.</param>
/// <param name="Model">The rows, or null when nothing was sent (<see cref="Missing"/> says why).</param>
/// <param name="Missing">What to fill in before anything is checked.</param>
/// <param name="MarksAdded">How many of Gordium's marks this run added to the project.</param>
/// <param name="Labels">Each element's label ("Windows id 341207"), by UniqueId; one not in the model is absent.</param>
/// <param name="Files">Where every row, the request and the answer are kept (the answer in its own file when it was kept in one, GOD-187).</param>
/// <param name="ClearWords">What happened to the makers' clear openings this run (<c>ClearPrefills.Head</c>: filled as
/// drafts, or why they couldn't be written), "" when nothing.</param>
/// <param name="Ids">Each element's Revit id by UniqueId (a result's detail shows it in Show's tooltip, for Select by ID).</param>
/// <param name="NotStated">A check sent anyway (the Setup form's "Check now anyway"): each fact left out, in words
/// (SetupWords.SentWithout), shown first, with Set up the facts.</param>
/// <param name="Key">The document checked by identity (DocKeys.Of), never its title (a Save As changes it): what a
/// check is compared with and its ticks carried by; null for the Setup form (UI changes 13-15, review round 2).</param>
/// <param name="Questions">The project's facts as the Setup form's fields (SetupRun.Questions), read when the answer was
/// shown: what "Answer N questions about the project" asks with (UI polish changes 22, 23); null when not read.</param>
/// <param name="Sets">The check sets chosen, as Project Information keeps them (Gordium: Check sets), read with the
/// check; null when not read (every set on).</param>
/// <param name="ChooseFirst">Whether the pane opens on "What should Gordium check first?" before the results (CheckFirst):
/// never since GOD-7 (no phase; Show sets it false whatever the content says).</param>
/// <param name="ZoningOnly">Whether this is a zoning-only check (FiveFacts.ZoningOnly: a fact of the five but the district
/// left blank): the results shown for Zoning alone, every other topic off, stamped partial (a fail anywhere still shows);
/// its topic choice is never kept on Project Information (KeepSets).</param>
internal sealed record PanelContent(string Project, DateTime When, ResultModel? Model, IReadOnlyList<string> Missing,
                                    int MarksAdded, IReadOnlyDictionary<string, string> Labels, string Files,
                                    string ClearWords, IReadOnlyDictionary<string, long>? Ids = null,
                                    IReadOnlyList<string>? NotStated = null, string? Key = null,
                                    IReadOnlyList<SetupField>? Questions = null, CheckSetChoice? Sets = null,
                                    bool ChooseFirst = false, bool ZoningOnly = false)
{
    /// <summary>The "Reviewed" ticks Project Information keeps (Gordium: Hand checks done: HandChecksMark), read
    /// with the check; a tick changed in the pane is the content's own from then on.</summary>
    public HandChecks Ticks { get; init; } = HandChecks.None;

    /// <summary>What Revit said of the results' elements when the check ran (their types, how many of each type the model
    /// holds, their levels), by UniqueId: what splits an issue group by type or level (GOD-17); empty when not read.</summary>
    public IReadOnlyDictionary<string, ElementFacts> Facts { get; init; } = new Dictionary<string, ElementFacts>();

    /// <summary>Why each "has none" tick stated Yes wasn't used by this check, by its mark (HasNone.NotUsed: not sent by
    /// the add-in, or refused by the checker): What changed says it beside the tick, never as used (U2).</summary>
    public IReadOnlyDictionary<Guid, string> NotUsed { get; init; } = new Dictionary<Guid, string>();

    /// <summary>The line under the verdict saying which codes were checked and which in force weren't (GOD-21:
    /// CodeBookRows.CoverageLine), or null.</summary>
    public string? Coverage { get; init; }
}

/// <summary>
/// The results panel itself (a WPF view in Revit's dockable pane, beside Properties), matching the agreed mockup
/// (docs/revit/ui_design_pass.md section 2.4): the header with Check again, the worker's state and counts, the filter
/// chips and the search, then the results list: a virtualized ListBox (an entry is made only when it scrolls into
/// view), worst first (<see cref="ResultList"/>: does not comply, needs review, check by hand or not checked, then what
/// complies, folded), every row in exactly one place. A click selects a row and its elements in Revit without moving
/// the view; Show (or Space) zooms; Enter or a double click opens its detail in place of the list (DetailView: why,
/// what to do, the figures, the law's words with Open the law, the elements by name; Back returns to the same row and
/// scroll position); Up/Down move; Ctrl+C
/// copies the row as the text file says it; Ctrl+F searches and Esc clears the search. Plain WPF: every Revit call
/// goes through the callbacks, which queue it for Revit's thread (<see cref="PanelActions"/>). Every colour is a
/// token of the theme's dictionary (<see cref="PanelLook"/>), named with SetResourceReference so it follows Revit's
/// theme; every status is drawn as its glyph and said in words, never by colour alone (<see cref="StatusLook"/>).
/// </summary>
internal sealed class ResultsView : C.UserControl, IListHost, IDetailHost, ICauseHost
{
    private readonly Action<ResultRow> _zoom;
    private readonly Action<CardRequest> _card;
    private readonly Action<ResultRow> _select;
    private readonly Action _checkAgain;
    private readonly Action _projectInformation;
    private readonly Action _setUp;
    private readonly Action<IReadOnlyList<MarkWrite>> _saveAnswers;
    private readonly Action _moreTime;                        // "Try again with more time" (UI polish change 15)
    /// <summary>Keeps the check sets chosen on Project Information (their words), on Revit's thread; nothing by default.</summary>
    internal Action<string> SaveSets { get; init; } = _ => { };
    /// <summary>An issue group's Edit type (GOD-17): the element (its UniqueId, the first argument) selected in Revit and
    /// Revit's Type Properties opened on its type (its name, the second, said when it is selected), on Revit's thread;
    /// nothing by default.</summary>
    internal Action<string, string> EditTypeOf { get; init; } = (_, _) => { };
    /// <summary>Keeps the "Reviewed" ticks on Project Information (their words: HandChecks.Words), on Revit's
    /// thread; nothing by default.</summary>
    internal Action<string, bool, Action<bool?>> SaveTicks { get; init; } = (_, _, _) => { };

    /// <summary>A section's ticks saved together (GOD-20's "I checked the by-hand rules here", as plan A5's): the fingerprints,
    /// ticked or not, and what to do when the save isn't kept: the section's fingerprints Project Information keeps (null
    /// when not known: Revit never ran it).</summary>
    internal Action<IReadOnlyList<string>, bool, Action<IReadOnlySet<string>?>> SaveTickSet { get; init; } = (_, _, _) => { };

    /// <summary>Writes the room uses confirmed (Gordium: Use, UseReadings.Writes) on Revit's thread, then checks again;
    /// nothing by default.</summary>
    internal Action<IReadOnlyList<MarkWrite>> ConfirmReadings { get; init; } = _ => { };

    /// <summary>Writes Gordium: Not a stair Yes on the elements confirmed (NotAStairReadings.Writes) on Revit's thread,
    /// then checks again; nothing by default.</summary>
    internal Action<IReadOnlyList<MarkWrite>> ConfirmNotStairs { get; init; } = _ => { };
    // UI polish changes 22, 23: the answers chosen in the questions card, not saved yet (each new check starts afresh)
    private SetupDraft _answers = new();
    private readonly C.TextBlock _sub = Small("");
    private readonly C.TextBlock _title;
    private readonly C.Button _again;

    /// <summary>The header button's words as shown now (Check, Check again): what a refused click names.</summary>
    public string AgainWords => _again.Content as string ?? CheckWords.Check;

    private readonly C.TextBlock _status = Small("");

    /// <summary>The line under the header's frame: it scrolls past <see cref="CheckAgainState.WholeLines"/> while the line
    /// holds Save's warning (any other line is trimmed at three lines).</summary>
    private readonly C.ScrollViewer _statusScroll = new()
    {
        VerticalScrollBarVisibility = C.ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = C.ScrollBarVisibility.Disabled,
    };
    // GOD-12 item 5: "Model changed after 14:32" pinned under the header while the results are out of date (the banner in
    // the list scrolls away with it)
    private readonly C.Border _staleStrip = new() { Visibility = W.Visibility.Collapsed, Tag = StaleStripTag };
    private readonly C.TextBlock _staleWords = Small("");

    /// <summary>The out-of-date banner's one button, Check again (the redesign's "Check again / what changed": one banner,
    /// one button); the header's is hidden while it shows.</summary>
    private readonly C.Button _staleAgain;
    private readonly C.Border _bodyHost = new();
    private readonly C.StackPanel _missing = new() { Margin = new W.Thickness(12, 4, 12, 12) };
    private readonly C.ScrollViewer _missingScroll;
    private readonly C.Grid _results = new();

    /// <summary>The results' foot: what Summary and Excel say, and the two buttons (<see cref="ExportFoot"/>).</summary>
    private readonly C.Border _exportFoot = new() { BorderThickness = new W.Thickness(0, 1, 0, 0), Padding = new W.Thickness(12, 5, 12, 6), Tag = ExportTag };

    /// <summary>The results' foot's tag (the renders find it by it).</summary>
    internal const string ExportTag = "pane.export";

    /// <summary>Summary, as the ribbon's (SaveSummaryCommand.Run): the add-in's own action, queued for Revit's thread.</summary>
    internal Action SaveSummary { get; init; } = () => { };

    /// <summary>Export to Excel, as the ribbon's (ExportExcelCommand.Run).</summary>
    internal Action ExportExcel { get; init; } = () => { };

    /// <summary>The foot drawn for the results shown (the pane redesign, 2026-12-20: one primary button a screen, Check
    /// again in the header): the hint "Fixed something? Check again." and one secondary "Export ▾" menu, Summary and the
    /// Excel workbook, which says the check it exports (its time and verdict: PaneWords.ExportFrom) and what each file
    /// says of it (PaneWords.ExportWords on hover). Stale, the menu's two files refuse when clicked, saying why, as the
    /// ribbon's do; while a check runs the menu is disabled (greyed, never clickable: <see cref="ExportEnabled"/>).</summary>
    private void ExportFoot()
    {
        _exportFoot.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgSurface);
        _exportFoot.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.Line);
        _saveBar.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgSurface);
        _saveBar.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.Line);
        _saveBar.Visibility = W.Visibility.Collapsed;
        var line = new C.DockPanel();
        var sets = _content?.Model?.Views?.Sets;
        // while a check runs it waits for its results (GOD-21 walkthrough, 53_recheck_64s), saying why on hover
        var open = PaneWords.ActionsOpen(CheckRuns);
        var menu = new C.ContextMenu();
        // each item its name over a caption (the design pass, screen 14), then Permit sheets greyed, "later"
        var summary = new C.MenuItem { Header = ExportHeader(PaneWords.SummaryItem, PaneWords.SummaryCaption(sets)), ToolTip = PaneWords.SummaryTip(sets), Tag = ExportSummaryTag };
        W.Automation.AutomationProperties.SetName(summary, PaneWords.SummaryItem);
        summary.Click += (_, _) => SaveSummary();
        var excel = new C.MenuItem { Header = ExportHeader(PaneWords.ExcelItem, PaneWords.ExcelCaption), ToolTip = PaneWords.ExcelTip,
                                     Tag = ExportExcelTag };
        W.Automation.AutomationProperties.SetName(excel, PaneWords.ExcelItem);
        excel.Click += (_, _) => ExportExcel();
        var permit = new C.MenuItem { Header = ExportHeader(PaneWords.PermitSheetsItem, null, PaneWords.Later), IsEnabled = false, Tag = ExportPermitTag };
        W.Automation.AutomationProperties.SetName(permit, $"{PaneWords.PermitSheetsItem}, {PaneWords.Later}");
        menu.Items.Add(summary);
        menu.Items.Add(excel);
        menu.Items.Add(permit);
        string? from = null;
        if (_content is { Model: { } m } c)
        {
            from = PaneWords.ExportFrom(c.When, CalmPane.Verdict(m, c.When, c.Ticks).Title, Stale, m.StaleKind ?? StaleReason.ModelChanged);
            menu.Items.Add(new C.Separator());
            menu.Items.Add(new C.MenuItem { Header = from, IsEnabled = false, Tag = ExportFromTag });
        }
        // the pane's theme on the menu, light or dark (review round 1: the add-in's styles have no menu, so it drew in
        // the system's light colours over a dark pane)
        menu.SetResourceReference(C.Control.BackgroundProperty, PanelTokens.BgSurface);
        menu.SetResourceReference(C.Control.BorderBrushProperty, PanelTokens.Line);
        menu.SetResourceReference(C.Control.ForegroundProperty, PanelTokens.Text);
        foreach (var mi in menu.Items.OfType<C.MenuItem>())
            mi.SetResourceReference(C.Control.ForegroundProperty, mi.IsEnabled ? PanelTokens.Text : PanelTokens.TextMuted);
        _exportButton.ContextMenu = menu;
        menu.PlacementTarget = _exportButton;
        menu.Placement = C.Primitives.PlacementMode.Top;
        // which check it exports said on the button too, on hover and to a screen reader (review round 1: only in the
        // menu's greyed line, which the keyboard can't reach)
        var words = from is null ? PaneWords.ExportWords(sets, Stale, CheckRuns) : $"{from}. {PaneWords.ExportWords(sets, Stale, CheckRuns)}";
        _exportButton.ToolTip = open ? words : PaneWords.CheckingFoot;
        C.ToolTipService.SetShowOnDisabled(_exportButton, true);
        W.Automation.AutomationProperties.SetName(_exportButton, "Export: " + words);
        _exportButton.IsEnabled = open;
        C.DockPanel.SetDock(_exportButton, C.Dock.Right);
        if (_exportButton.Parent is C.Panel old)
            old.Children.Remove(_exportButton);
        line.Children.Add(_exportButton);
        // the hint where a second button was (one primary a screen: Check again, in the header); a partial or stale
        // check says so first, one line, its sentence on hover
        var label = PaneWords.ExportLabel(sets, Stale, CheckRuns);
        var said = Small(label.Length > 0 ? label : PaneWords.FootHint);
        said.TextWrapping = W.TextWrapping.NoWrap;
        said.TextTrimming = W.TextTrimming.CharacterEllipsis;
        said.Tag = FootHintTag;
        said.ToolTip = label.Length > 0 ? PaneWords.ExportWords(sets, Stale, CheckRuns) : PaneWords.FootHint;
        W.Automation.AutomationProperties.SetName(said, said.ToolTip as string ?? said.Text);
        said.VerticalAlignment = W.VerticalAlignment.Center;
        line.Children.Add(said);
        // the one Save for every answer chosen in place (Decision 6, Ben 2026-12-20): shown only while one is pending
        var foot = new C.StackPanel();
        var saveLine = new C.DockPanel { Margin = new W.Thickness(0, 0, 0, 6), Tag = SaveFootTag };
        var save = new C.Button { Padding = new W.Thickness(12, 2, 12, 2), Tag = SaveFootTag, ToolTip = ProjectQuestions.SaveTip };
        save.SetResourceReference(StyleProperty, "button.primary");
        save.Click += (_, _) => SaveAll();
        C.DockPanel.SetDock(save, C.Dock.Left);
        saveLine.Children.Add(save);
        var undo = Small(ProjectQuestions.OneUndo);
        undo.VerticalAlignment = W.VerticalAlignment.Center;
        undo.Margin = new W.Thickness(8, 0, 0, 0);
        saveLine.Children.Add(undo);
        _saveFoot = (saveLine, save);
        _saveBar.Child = saveLine;
        foot.Children.Add(line);
        _exportFoot.Child = foot;
        SaveFootNow();
        _exportFoot.Visibility = _content?.Model is null ? W.Visibility.Collapsed : W.Visibility.Visible;
    }

    /// <summary>The foot's Save line's tag (the renders find it by it).</summary>
    internal const string SaveFootTag = "pane.save_answers";

    private (C.DockPanel Line, C.Button Button)? _saveFoot;

    /// <summary>The foot's Save, under the body so it shows below a result's page as below the list (an answer given on
    /// the page is saved from there: render 18).</summary>
    private readonly C.Border _saveBar = new() { BorderThickness = new W.Thickness(0, 1, 0, 0), Padding = new W.Thickness(12, 6, 12, 0),
                                                Visibility = W.Visibility.Collapsed };   // none before results (review round 2)

    /// <summary>Whether the body shown is the results list or a result's page (the foot's Save shows only there).</summary>
    private bool ShowsAnswers => _bodyHost.Child is { } b && (ReferenceEquals(b, _results) || ReferenceEquals(b, _detail));

    /// <summary>The fields the foot's Save counts and writes: those of the questions the results ask now (a follow-up
    /// hidden by its parent's answer is not one: review round 1), or none before results.</summary>
    private IReadOnlyList<SetupField> AskedFields() =>
        _content is { Questions: { } fields, Model.Views: { } views } ? ResultViews.AskedFields(views, fields, _answers) : [];

    /// <summary>How many answers chosen in place a Save would write: every asked question's field the draft changes.</summary>
    internal int PendingAnswers => ProjectQuestions.PendingCount(AskedFields(), _answers);

    /// <summary>The foot's Save as the draft stands: "Save N answers and check", shown only while an answer is pending,
    /// greyed while a check runs (no second check starts).</summary>
    private void SaveFootNow()
    {
        if (_saveFoot is not { } f)
            return;
        var n = PendingAnswers;
        f.Line.Visibility = n > 0 ? W.Visibility.Visible : W.Visibility.Collapsed;
        _saveBar.Visibility = n > 0 && ShowsAnswers ? W.Visibility.Visible : W.Visibility.Collapsed;
        f.Button.Content = ProjectQuestions.SaveWords(n);
        W.Automation.AutomationProperties.SetName(f.Button, ProjectQuestions.SaveWords(n));
        f.Button.IsEnabled = n > 0 && PaneWords.ActionsOpen(CheckRuns);
        f.Button.ToolTip = CheckRuns ? PaneWords.CheckingFoot : ProjectQuestions.SaveTip;   // why it is greyed (GOD-21 walkthrough)
        C.ToolTipService.SetShowOnDisabled(f.Button, true);
    }

    /// <summary>The foot's Save: every answer chosen in place, written as one undo, then the check.</summary>
    private void SaveAll()
    {
        // never a write while a check runs or waits to start (the button is greyed then; Enter on a card's foot comes here too)
        if (CheckRuns)
        {
            Say(PaneWords.SaveWhileChecking);
            return;
        }
        SaveFields(AskedFields());
    }

    /// <summary>The foot's one secondary button, "Export ▾": opens its menu (Summary, Excel workbook).</summary>
    private readonly C.Button _exportButton = NewExportButton();

    private static C.Button NewExportButton()
    {
        var b = new C.Button { Content = PaneWords.ExportButton, Padding = new W.Thickness(10, 1, 10, 1), Margin = new W.Thickness(6, 0, 0, 0), Tag = ExportButtonTag };
        C.ToolTipService.SetShowOnDisabled(b, true);
        b.Click += (_, _) =>
        {
            if (b.ContextMenu is { } m)
                m.IsOpen = true;
        };
        return b;
    }

    /// <summary>Whether Export can be used: not while a check runs or waits to run (nothing half-finished is exported).</summary>
    private bool ExportEnabled => PaneWords.ActionsOpen(CheckRuns);

    /// <summary>The tags of the foot's Export button, its menu's items and its hint (the renders find them by them).</summary>
    internal const string ExportButtonTag = "pane.export_button";
    internal const string ExportSummaryTag = "pane.export_summary";
    internal const string ExportPermitTag = "pane.export_permit";

    /// <summary>An Export item's header: its name, then its caption muted under it, or a small "later" chip beside a name
    /// not offered yet (the design pass, screen 14).</summary>
    private static C.StackPanel ExportHeader(string name, string? caption, string? chip = null)
    {
        var head = new C.StackPanel { MaxWidth = 300 };
        var line = new C.StackPanel { Orientation = C.Orientation.Horizontal };
        line.Children.Add(new C.TextBlock { Text = name, FontWeight = W.FontWeights.SemiBold });
        if (chip is not null)
        {
            var later = new C.TextBlock { Text = chip, FontSize = 11, Margin = new W.Thickness(0) };
            later.SetResourceReference(C.TextBlock.ForegroundProperty, PanelTokens.TextMuted);
            var pill = new C.Border { Child = later, CornerRadius = new W.CornerRadius(8), Padding = new W.Thickness(6, 0, 6, 1), Margin = new W.Thickness(6, 0, 0, 0), VerticalAlignment = W.VerticalAlignment.Center };
            pill.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgHover);
            line.Children.Add(pill);
        }
        head.Children.Add(line);
        if (caption is not null)
        {
            var said = new C.TextBlock { Text = caption, FontSize = 11, TextWrapping = W.TextWrapping.Wrap, Margin = new W.Thickness(0, 1, 0, 0) };
            said.SetResourceReference(C.TextBlock.ForegroundProperty, PanelTokens.TextMuted);
            head.Children.Add(said);
        }
        return head;
    }
    internal const string ExportExcelTag = "pane.export_excel";
    internal const string ExportFromTag = "pane.export_from";
    internal const string FootHintTag = "pane.foot_hint";

    private Func<W.UIElement>? _summary;                     // the state and the counts: the list's first entry
    private readonly C.WrapPanel _chips = new() { Margin = new W.Thickness(0, 4, 0, 0) };
    private readonly C.TextBox _search = new() { MinWidth = 120, Margin = new W.Thickness(0, 6, 0, 0) };
    private C.Grid? _searchBox;
    private readonly C.TextBlock _searchHint = Small("Search rules, sections, elements (Ctrl+F)");
    private readonly C.TextBlock _shown = Small("");

    /// <summary>The summary's headline sentence of the results shown, or null (none drawn).</summary>
    private C.TextBlock? _headline;
    private readonly C.ListBox _list = new();
    // each hand check's clicks counted, by fingerprint: a refused save puts its box back only when it was the latest click
    // on it (review round 4)
    private readonly Dictionary<string, int> _tickClicks = new(StringComparer.Ordinal);
    // UI changes 13-15: every write of _content goes through this one setter, which raises Shown (PaneExtras follows
    // it for the ribbon badge, the selection strip and the summary); never write _contentValue but here
    private PanelContent? _contentValue;
    private PanelContent? _content
    {
        get => _contentValue;
        set
        {
            _contentValue = value;
            Shown?.Invoke(this, value);
        }
    }

    // the list's state, kept across every redraw (a stale redraw, a new check): the filter, the folds, what is open
    private IReadOnlyList<ListRow> _placed = [];
    private IReadOnlyList<ListEntry> _entries = [];
    private List<ListItem> _items = [];
    private ListFilter _filter = ListFilter.All;
    private readonly HashSet<ListSection> _opened = [];
    private readonly HashSet<string> _openCounts = new(StringComparer.Ordinal);   // laws whose "+N more" is open
    private readonly HashSet<string> _openFolds = new(StringComparer.Ordinal);
    private string? _selectedId;
    // UI polish PR 3: the two views of one answer, the one shown remembered per project (change 17), and what is open
    private ResultsViewKind _view = ResultsViewKind.WhatToFix;
    private static readonly ViewChoices Views = new(ViewChoices.DefaultFile);      // per project, across sessions
    private readonly HashSet<string> _openView = new(StringComparer.Ordinal);
    private bool _openFiltered;                               // a new check whose first opened groups follow the check sets
    // the check sets chosen, per project (by the document's identity): what Project Information said at the last check,
    // or what was chosen here since
    private readonly Dictionary<string, CheckSetChoice> _chosen = new(StringComparer.Ordinal);
    private string? _detailId;                                // the row whose detail is shown, or null for the list
    private string? _detailKey;                               // the project (key) that detail was opened on
    private double _listOffset;                               // where the list was scrolled when the detail opened
    private bool _quiet;                                      // a selection the panel makes itself: never sent to Revit

    // PR 6: the cause cards, the "looked at" ticks, and what changed since the check before
    private bool _allCards;                                   // "+N more causes" opened
    private readonly HashSet<string> _openCards = new(StringComparer.Ordinal);
    private LookedAt _looked = new();
    private CheckChange? _change;
    private string? _factsChanged;                            // "You changed: …" since the check before (change 40)
    private bool _changesAll;                                 // What changed's "Show all" opened
    private (string Project, DateTime When)? _shownCheck;     // the check shown (a stale redraw is the same check)
    // GOD-12 item 1: a check just ended (its results shown next say so), and the line that says it ("Checked 14:32 ·
    // no result changed"), kept under the header until the next action
    private bool _ended;
    private string? _checkedLine;
    // per project: the last check that arrived current (what the next is compared with), and the last check's ticks
    private readonly Dictionary<string, (DateTime When, ResultModel Model, IReadOnlyList<SetupField>? Fields)> _compared = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (ResultModel Model, LookedAt Looked, IReadOnlyDictionary<string, string> Labels)> _ticked = new(StringComparer.Ordinal);

    internal ResultsView(Action<ResultRow> zoom, Action<ResultRow> select, Action checkAgain, Action projectInformation,
                         Action<CardRequest> card, Action setUp, PanelTheme theme, Action<IReadOnlyList<MarkWrite>>? saveAnswers = null,
                         Action? moreTime = null)
    {
        _saveAnswers = saveAnswers ?? (_ => { });
        _moreTime = moreTime ?? checkAgain;
        _zoom = zoom;
        _card = card;
        _select = select;
        _checkAgain = checkAgain;
        _projectInformation = projectInformation;
        _setUp = setUp;
        PanelLook.Apply(this, theme);
        SetResourceReference(BackgroundProperty, PanelTokens.BgPane);
        SetResourceReference(ForegroundProperty, PanelTokens.Text);
        FontFamily = new M.FontFamily(PanelTokens.TypeOf(Body).Family);
        FontSize = PanelTokens.TypeOf(Body).Size;

        _again = new C.Button { Content = CheckWords.Check, Padding = new W.Thickness(10, 2, 10, 2), Margin = new W.Thickness(8, 0, 0, 0),
                                Visibility = W.Visibility.Collapsed, VerticalAlignment = W.VerticalAlignment.Center };
        _again.SetResourceReference(StyleProperty, "button.primary");
        _again.Click += (_, _) => _checkAgain();
        // compact header: the title and Check again on one line, when and which project under it
        var head = new C.StackPanel { Margin = new W.Thickness(12, 8, 12, 2) };
        var titleLine = new C.DockPanel();
        C.DockPanel.SetDock(_again, C.Dock.Right);
        titleLine.Children.Add(_again);
        // the project's name (UI polish change 47: the dock tab already says Gordium), "Gordium" until one is known
        _title = Typed(new C.TextBlock { Text = PaneWords.HeaderTitle(null), VerticalAlignment = W.VerticalAlignment.Center,
                                         TextTrimming = W.TextTrimming.CharacterEllipsis }, "type.title");
        titleLine.Children.Add(_title);
        head.Children.Add(titleLine);
        // the two tabs, always there (GOD-21 idea 3): Project details | Results; switching never runs anything
        head.Children.Add(TabStrip());
        head.Children.Add(_sub);
        _status.Visibility = W.Visibility.Collapsed;
        _status.FontStyle = W.FontStyles.Italic;
        // the panel's one channel for problems and what to do about them, which comes last ("...: click Check again"):
        // wrapped, at most three lines (so it never pushes the list off), the last trimmed, the whole on hover; a line
        // holding Save's warning whole, up to CheckAgainState.WholeLines, then it scrolls (never pushing the list off
        // a short dock: the orchestrator's round 2 on #616)
        _status.TextWrapping = W.TextWrapping.Wrap;
        _status.TextTrimming = W.TextTrimming.CharacterEllipsis;
        _status.MaxHeight = 3 * 1.4 * PanelTokens.TypeOf(Caption).Size;
        // a live region (GOD-12 item 1): a screen reader says "Checking…" and "Checked 14:32 · no result changed" as they come
        W.Automation.AutomationProperties.SetLiveSetting(_status, W.Automation.AutomationLiveSetting.Polite);
        _statusScroll.Content = _status;
        head.Children.Add(_statusScroll);
        // out of date (GOD-12 item 5): one line pinned here, the clock and "Model changed after 14:32", never scrolled away
        _staleWords.FontWeight = W.FontWeights.SemiBold;
        // the redesign: one banner over everything greyed, its one button Check again (the header's hidden meanwhile)
        _staleWords.TextWrapping = W.TextWrapping.Wrap;
        _staleWords.VerticalAlignment = W.VerticalAlignment.Center;
        _staleAgain = CauseCardsView.Primary(CheckWords.CheckAgain, () => _checkAgain());
        _staleAgain.Margin = new W.Thickness(8, 0, 0, 0);
        _staleAgain.VerticalAlignment = W.VerticalAlignment.Center;
        _staleAgain.Tag = StaleAgainTag;
        var staleLine = new C.DockPanel();
        C.DockPanel.SetDock(_staleAgain, C.Dock.Right);
        staleLine.Children.Add(_staleAgain);
        staleLine.Children.Add(WithGlyph(PanelStatus.Stale, _staleWords, size: 14));
        _staleStrip.Child = staleLine;
        _staleStrip.BorderThickness = new W.Thickness(1);
        _staleStrip.CornerRadius = new W.CornerRadius(4);
        _staleStrip.Padding = new W.Thickness(8, 5, 8, 5);
        _staleStrip.Margin = new W.Thickness(0, 4, 0, 2);
        _staleStrip.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgSurface);
        _staleStrip.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.Line);
        head.Children.Add(_staleStrip);

        // what to fill in first (nothing checked): one scrolling column
        _missingScroll = new C.ScrollViewer
        {
            VerticalScrollBarVisibility = C.ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = C.ScrollBarVisibility.Disabled,
            Content = _missing,
        };
        _missingScroll.PreviewMouseWheel += (_, e) => Wheel(_missingScroll, e);

        // the results: only the compact toolbar (filter chips, search, what they show) pinned at the top; the state
        // and the counts are the list's first entry and scroll away with the rows (Revit trial, 106 Ithaca Rd: pinned,
        // they filled the whole docked pane, ~340 by 430 px, and the list got nothing). The list is in the Grid's star
        // row (a list inside a ScrollViewer is measured at full height and builds every row).
        _results.RowDefinitions.Add(new C.RowDefinition { Height = W.GridLength.Auto });
        _results.RowDefinitions.Add(new C.RowDefinition { Height = new W.GridLength(1, W.GridUnitType.Star) });
        var tools = Tools();
        C.Grid.SetRow(tools, 0);
        _results.Children.Add(tools);
        _list.SetResourceReference(StyleProperty, "list");
        _list.Margin = new W.Thickness(12, 4, 12, 8);
        _list.ItemTemplate = EntryView.Template();
        _list.ItemContainerStyleSelector = new EntryStyles();
        _list.SelectionChanged += (_, _) => Selected();
        _list.PreviewKeyDown += ListKeys;
        _list.PreviewMouseWheel += (_, e) => Wheel(Find<C.ScrollViewer>(_list), e);
        // the keyboard going into an entry's control (a click into a question's dropdown or Yes / No): that entry is
        // selected too (quietly: never sent to Revit), so the selection is always the line the keyboard is on (review
        // round 3: a stale selection on the card's foot let Enter on a question's line save)
        _list.PreviewGotKeyboardFocus += (_, e) =>
        {
            // only focus going into a control inside a question, "+ N more" or the card's foot, never onto a list item
            // itself (review round 4: a click on a row gives it focus first, and a quiet selection then kept the click
            // from sending the row to Revit)
            if (Within<C.ListBoxItem>(e.NewFocus) is { DataContext: QuestionItem or MoreQuestionsItem or OffQuestionsItem or AnswerFootItem } item
                && !ReferenceEquals(e.NewFocus, item) && !ReferenceEquals(item, _list.ItemContainerGenerator.ContainerFromItem(_list.SelectedItem))
                && _list.ItemContainerGenerator.IndexFromContainer(item) is var i and >= 0)
            {
                _quiet = true;
                try
                {
                    _list.SelectedIndex = i;
                }
                finally
                {
                    _quiet = false;
                }
            }
        };
        _list.MouseDoubleClick += (_, e) =>
        {
            // any button in a row (a "Reviewed" box too: review round 1, a double-click on it opened the row and
            // ticked it twice) keeps its own clicks
            if (Within<C.Primitives.ButtonBase>(e.OriginalSource) is not null)
                return;
            // a numbered fail opens its result too (review round 3), under any filter
            if (Within<C.ListBoxItem>(e.OriginalSource)?.DataContext is FailItemItem fail)
            {
                e.Handled = true;
                OpenResult(fail.Entry.Fail.Rows[0].Id);
                return;
            }
            if (Within<C.ListBoxItem>(e.OriginalSource)?.DataContext is not RowItem row)
                return;
            e.Handled = true;
            OpenDetail(row.Row.Row.Id);
        };
        W.Automation.AutomationProperties.SetName(_list, "Results");
        C.Grid.SetRow(_list, 1);
        _results.Children.Add(_list);
        // the results' foot (the architect-experience redesign, PR 7 of 2026-12-06): Summary and Export to Excel where the
        // results are, as the ribbon has them (each refuses stale results, saying why), with whether they say partial
        _results.RowDefinitions.Add(new C.RowDefinition { Height = W.GridLength.Auto });
        C.Grid.SetRow(_exportFoot, 2);
        _results.Children.Add(_exportFoot);
        PreviewKeyDown += PanelKeys;

        var all = new C.DockPanel();
        var band = new C.Border { Child = head, Tag = HeaderBandTag };       // the header band: the brand's sand (Decision 7)
        band.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgHeader);
        C.DockPanel.SetDock(band, C.Dock.Top);
        all.Children.Add(band);
        C.DockPanel.SetDock(SelectionSlot, C.Dock.Top);         // the selection strip's slot (UI change 14: PaneExtras)
        all.Children.Add(SelectionSlot);
        // the body, then the one Save under it (under the list and under a result's page): after the body in the tree, so
        // Tab reaches the results before Save (review round 2: docked first, Tab went to Save before the list)
        var bodyAndSave = new C.Grid();
        bodyAndSave.RowDefinitions.Add(new C.RowDefinition { Height = new W.GridLength(1, W.GridUnitType.Star) });
        bodyAndSave.RowDefinitions.Add(new C.RowDefinition { Height = W.GridLength.Auto });
        bodyAndSave.Children.Add(_bodyHost);
        C.Grid.SetRow(_saveBar, 1);
        bodyAndSave.Children.Add(_saveBar);
        all.Children.Add(bodyAndSave);
        Content = all;
        ShowBody(_missingScroll);
        _sub.Text = PaneWords.NotCheckedYet;
        _again.Visibility = PaneWords.HeaderCheckAgain(PaneShows.Welcome, _everShown) ? W.Visibility.Visible : W.Visibility.Collapsed;
        Welcome();
        PaneTips.Attach(this);                                  // a tip never left over a Revit dialog (GOD-45)
    }

    /// <summary>Whether a check's results were ever shown in this pane (the welcome shows until then: PaneWords.WelcomeShows).</summary>
    private bool _everShown;

    // ---- the tabs (GOD-21 idea 3, Ben 2026-12-19): "Project details | Results" ------------------------------------

    /// <summary>The Project details tab clicked: the setup flow where the architect left it (on Revit's thread: the
    /// summary once set up, else step 1); nothing is checked. Nothing by default.</summary>
    internal Action DetailsTab { get; init; } = () => { };

    /// <summary>The Results tab clicked with no check held for the project shown and none running: decides on Revit's
    /// thread between the first-time screen and "Not checked yet" (<see cref="NotChecked"/>); nothing is checked.
    /// Nothing by default.</summary>
    internal Action ResultsTabNone { get; init; } = () => { };

    /// <summary>The tabs' tag, and each tab's (the renders find them by it).</summary>
    internal const string TabsTag = "pane.tabs";
    internal const string DetailsTabTag = "pane.tab.details";
    internal const string ResultsTabTag = "pane.tab.results";
    internal const string NotCheckedTag = "pane.not_checked";

    private readonly Dictionary<PaneTab, (C.Button Button, C.Border Line, C.TextBlock Words)> _tabs = [];

    /// <summary>The last check's results the pane holds (kept while the setup flow is on screen, greyed by every change
    /// to the project as the results on screen are): what the Results tab shows again, never a new check. Only one
    /// project's: another project shown lets it go.</summary>
    private PanelContent? _last;

    /// <summary>The two tabs under the title: each a button (Tab reaches it, Enter or Space clicks it), its name saying
    /// which is selected; the selected one underlined in the accent and bold.</summary>
    private C.Border TabStrip()
    {
        var strip = new C.StackPanel { Orientation = C.Orientation.Horizontal };
        foreach (var tab in new[] { PaneTab.Details, PaneTab.Results })
        {
            var words = Typed(new C.TextBlock { Text = PaneTabs.Words(tab) }, Body);
            var line = new C.Border { BorderThickness = new W.Thickness(0, 0, 0, 2), Padding = new W.Thickness(10, 6, 10, 5), Child = words };
            line.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.Accent);
            // a bare template: the words and their underline only, the button's keyboard focus the pane's 2 px focus ring (PanelStyles' Button style)
            var face = new W.FrameworkElementFactory(typeof(C.Border));
            face.SetValue(C.Border.BackgroundProperty, new M.SolidColorBrush());   // see-through (no colour): the whole tab takes the click
            face.AppendChild(new W.FrameworkElementFactory(typeof(C.ContentPresenter)));
            var button = new C.Button
            {
                Content = line, Template = new C.ControlTemplate(typeof(C.Button)) { VisualTree = face },
                Cursor = I.Cursors.Hand, Tag = tab == PaneTab.Details ? DetailsTabTag : ResultsTabTag, ToolTip = PaneTabs.Tip(tab),
            };
            var which = tab;
            button.Click += (_, _) => ClickTab(which);
            strip.Children.Add(button);
            _tabs[tab] = (button, line, words);
        }
        var frame = new C.Border { Child = strip, BorderThickness = new W.Thickness(0, 0, 0, 1), Margin = new W.Thickness(0, 6, 0, 4), Tag = TabsTag };
        frame.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.Line);
        UpdateTabs();
        return frame;
    }

    /// <summary>The tab selected follows what the pane shows (PaneTabs.Selected): Project details while the setup flow
    /// is on screen, else Results.</summary>
    private void UpdateTabs()
    {
        var selected = PaneTabs.Selected(ShowsSetup || _beforePick is not null && _setupPage is not null && ReferenceEquals(_beforePick, _setupPage));
        foreach (var (tab, (button, line, words)) in _tabs)
        {
            var on = tab == selected;
            line.BorderThickness = new W.Thickness(0, 0, 0, on ? 2 : 0);
            line.Padding = new W.Thickness(10, 6, 10, on ? 5 : 7);
            words.FontWeight = on ? W.FontWeights.SemiBold : W.FontWeights.Normal;
            if (on)
                words.ClearValue(C.TextBlock.ForegroundProperty);
            else
                words.SetResourceReference(C.TextBlock.ForegroundProperty, PanelTokens.TextMuted);
            W.Automation.AutomationProperties.SetName(button, PaneTabs.Name(tab, on));
            W.Automation.AutomationProperties.SetItemStatus(button, on ? "selected" : "");
        }
    }

    /// <summary>What the pane's body shows, its tabs following at once (Revit walkthrough test16: results drawn by Save
    /// and check under a "Project details" tab still selected; every body change now goes through here).</summary>
    private void ShowBody(W.UIElement? body)
    {
        _bodyHost.Child = body;
        UpdateTabs();
        SaveFootNow();
    }

    /// <summary>Which tab is selected now (the renders read it).</summary>
    internal PaneTab SelectedTab => PaneTabs.Selected(ShowsSetup);

    /// <summary>A tab clicked: never a check. Project details: the setup flow where it was left (DetailsTab, on Revit's
    /// thread). Results: the last check held for the project shown, as it is (stale ones greyed); with none, a running
    /// check's progress, else the first-time screen or "Not checked yet" (ResultsTabNone decides on Revit's thread).</summary>
    internal void ClickTab(PaneTab tab)
    {
        if (_beforePick is not null)
        {
            UpdateTabs();                                       // a street edge being picked: its card (with Cancel) stays (review round 1)
            return;
        }
        if (tab == PaneTab.Details)
        {
            if (!ShowsSetup)
                DetailsTab();
            UpdateTabs();
            return;
        }
        if (ShowsResultsTab)
        {
            UpdateTabs();
            return;
        }
        var key = _content is { } c ? c.Key ?? c.Project : null;
        var held = _last is { } last && key is not null && (last.Key ?? last.Project) == key;
        switch (PaneTabs.Decide(held, _checkAgainState.IsRunning, neverSetUp: null))
        {
            case ResultsTabShows.LastResults:
                Show(_last!);
                break;
            case ResultsTabShows.Progress:
                ProgressBody();
                break;
            default:
                ResultsTabNone();                               // decided on Revit's thread: first time, or not checked
                break;
        }
        UpdateTabs();
    }

    /// <summary>The results shown changed in place (a by-hand tick, a sets choice): the copy the Results tab keeps (_last)
    /// changes with them, never showing the old ticks when the tab is clicked again (review round 1).</summary>
    private void Keep(PanelContent next)
    {
        if (ReferenceEquals(_last, _content))
            _last = next;
        _content = next;
    }

    /// <summary>The Results tab while a check runs and no results are held: the check's progress card as the body.</summary>
    private void ProgressBody()
    {
        _sub.Text = CheckWords.Waiting;                         // "Checking…": never "Checked 14:32" over no results
        // _detailId kept (review round 1): a check begun from a result's detail lands back on it when the answer comes
        // (Show opens it again if its row is still listed, else the list)
        _placed = [];
        _summary = null;
        _missing.Children.Clear();
        var progress = Progressing();
        progress.Margin = new W.Thickness(0, 0, 0, 12);
        _missing.Children.Add(progress);
        ShowBody(_missingScroll);
        Relayout();
    }

    /// <summary>The setup form's content when a check begun from it moved the pane to the Results tab: a cancelled check
    /// with no results to go back to brings the form back as it was (Restore).</summary>
    private PanelContent? _formBehind;

    /// <summary>Whether the Results tab's own content is on screen already (a check's results, the first-time screen,
    /// "Not checked yet", a failure, the welcome): a click on it changes nothing.</summary>
    private bool ShowsResultsTab => !ShowsSetup && _beforePick is null
                                    && (ReferenceEquals(_bodyHost.Child, _results) || _missing.Children.Count > 0 && ReferenceEquals(_bodyHost.Child, _missingScroll)
                                        && !_missing.Children.OfType<W.FrameworkElement>().Any(e => Equals(e.Tag, ProgressTag)));

    /// <summary>The Results tab for a project set up and never checked: "Not checked yet" and one Check button (the
    /// header's Check: a new check). Nothing is checked until it is clicked.</summary>
    internal void NotChecked(string project, string key)
    {
        _content = new PanelContent(project, DateTime.Now, null, [], 0, new Dictionary<string, string>(), "", "", Key: key);
        if ((_last?.Key ?? _last?.Project) != key)
            _last = null;
        StaleStrip();
        if (!_checkAgainState.IsRunning)
            HeaderButton();
        _failed = false;
        _detailId = null;
        _placed = [];
        _summary = null;
        _title.Text = PaneWords.HeaderTitle(project);
        _checkingProject = project;
        _again.Visibility = PaneWords.HeaderCheckAgain(PaneShows.Results, _everShown) ? W.Visibility.Visible : W.Visibility.Collapsed;
        Say(_checkAgainState.Status(""), announce: true);
        _missing.Children.Clear();
        var card = new C.StackPanel { Tag = NotCheckedTag };
        card.Children.Add(Typed(new C.TextBlock { Text = PaneTabs.NotCheckedWords, TextWrapping = W.TextWrapping.Wrap }, Body));
        var go = CauseCardsView.Primary(PaneTabs.CheckButton, () => _checkAgain());
        go.HorizontalAlignment = W.HorizontalAlignment.Left;
        go.Margin = new W.Thickness(0, 12, 0, 0);
        card.Children.Add(go);
        var frame = new C.Border { Child = card, BorderThickness = new W.Thickness(1), CornerRadius = new W.CornerRadius(4), Padding = new W.Thickness(12, 10, 12, 12) };
        frame.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgSurface);
        frame.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.Line);
        _missing.Children.Add(frame);
        _sub.Text = PaneWords.NotCheckedYet;
        ShowBody(_missingScroll);
        UpdateTabs();
    }

    /// <summary>The empty body (the intuitive pane, change 1): the check's progress card while one runs, and the
    /// first-run welcome while no results were ever shown here (PaneWords.WelcomeShows); never over results or the
    /// Setup form (those replace the body). In the pane, never a dialog.</summary>
    private void Welcome(string? checking = null)
    {
        _missing.Children.Clear();
        if (checking is not null)
        {
            var progress = Progressing();
            progress.Margin = new W.Thickness(0, 0, 0, 12);
            _missing.Children.Add(progress);
        }
        if (!PaneWords.WelcomeShows(PaneShows.Welcome, _everShown))
            return;
        var card = new C.StackPanel { Tag = WelcomeTag };
        card.Children.Add(Typed(new C.TextBlock { Text = PaneWords.WelcomeTitle, TextWrapping = W.TextWrapping.Wrap }, "type.title"));
        card.Children.Add(Small(PaneWords.WelcomeIntro, top: 4));
        foreach (var (icon, words) in PaneWords.WelcomeLines)
        {
            var line = new C.DockPanel { Margin = new W.Thickness(0, 10, 0, 0) };
            var mark = PanelLook.Icon(icon, 14);
            mark.Margin = new W.Thickness(0, 1, 8, 0);
            mark.VerticalAlignment = W.VerticalAlignment.Top;
            C.DockPanel.SetDock(mark, C.Dock.Left);
            line.Children.Add(mark);
            line.Children.Add(Typed(new C.TextBlock { Text = words, TextWrapping = W.TextWrapping.Wrap }, Body));
            card.Children.Add(line);
        }
        if (checking is null)
        {
            var go = CauseCardsView.Primary("Check", () => _checkAgain());
            go.HorizontalAlignment = W.HorizontalAlignment.Left;
            go.Margin = new W.Thickness(0, 14, 0, 0);
            card.Children.Add(go);
            card.Children.Add(Small(PaneWords.WelcomeAlso, top: 6));
        }
        var frame = new C.Border { Child = card, BorderThickness = new W.Thickness(1), CornerRadius = new W.CornerRadius(4), Padding = new W.Thickness(12, 10, 12, 12) };
        frame.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgSurface);
        frame.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.Line);
        _missing.Children.Add(frame);
    }

    /// <summary>While Revit waits for the street edge's click (UI polish change 9): the body is a card saying what to
    /// click, Esc and Cancel; the form (or whatever was shown) comes back as it was when the pick ends.</summary>
    internal void Picking(bool on, Action cancel, PickCardWords? words = null)
    {
        if (on)
        {
            if (_beforePick is not null)
                return;
            _beforePick = _bodyHost.Child ?? new C.Border();
            ShowBody(PickCard(cancel, words ?? PaneWords.StreetPick));
            return;
        }
        if (_beforePick is null)
            return;
        ShowBody(_beforePick);
        _beforePick = null;
        UpdateTabs();
    }

    private W.UIElement? _beforePick;

    /// <summary>The picking card's tag (the renders find it by it).</summary>
    internal const string PickTag = "pane.picking";

    private W.UIElement PickCard(Action cancel, PickCardWords said)
    {
        var words = new C.StackPanel();
        words.Children.Add(Typed(new C.TextBlock { Text = said.Title, TextWrapping = W.TextWrapping.Wrap }, "type.title"));
        words.Children.Add(Small(said.Words, top: 4));
        words.Children.Add(Small(said.Esc, top: 6));
        var stop = CauseCardsView.Link(said.Stop, cancel);
        stop.HorizontalAlignment = W.HorizontalAlignment.Left;
        stop.Margin = new W.Thickness(0, 8, 0, 0);
        words.Children.Add(stop);
        var line = new C.DockPanel();
        var pin = PanelLook.Icon(PaneIcon.Pin, 16);
        pin.Margin = new W.Thickness(0, 1, 8, 0);
        pin.VerticalAlignment = W.VerticalAlignment.Top;
        C.DockPanel.SetDock(pin, C.Dock.Left);
        line.Children.Add(pin);
        line.Children.Add(words);
        var card = new C.Border { Child = line, BorderThickness = new W.Thickness(1), CornerRadius = new W.CornerRadius(6), Padding = new W.Thickness(12, 10, 12, 12), Tag = PickTag };
        card.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgSelected);
        card.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.Accent);
        var page = new C.StackPanel { Margin = new W.Thickness(12, 8, 12, 12) };
        page.Children.Add(card);
        if (_setupPage is not null && ReferenceEquals(_beforePick, _setupPage))
            page.Children.Add(Small(PaneWords.PickFormStays, top: 10));
        return page;
    }

    /// <summary>The welcome card's tag (the tests find it by it).</summary>
    internal const string WelcomeTag = "pane.welcome";

    /// <summary>The header band's tag (the renders find it by it): the brand's sand behind the title, its line and the
    /// out-of-date strip (Decision 7).</summary>
    internal const string HeaderBandTag = "pane.header";

    /// <summary>The check's progress as one card (UI polish change 12): "Checking {project}", three steps (Read the
    /// model ● 2 s · Checking zoning and egress rules ◐ 34 s · ○ Showing results), the checker's own stage under the one
    /// running, and one line on what is safe (keep working while it reads, an edit starting the read again; free while
    /// it checks; after 40 s, that large models take a minute or two). Redrawn each second while the checker works.</summary>
    private C.Border Progressing()
    {
        _progressCard = new C.Border { BorderThickness = new W.Thickness(1), CornerRadius = new W.CornerRadius(4), Padding = new W.Thickness(12, 10, 12, 12), Tag = ProgressTag };
        _progressCard.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgSurface);
        _progressCard.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.Line);
        DrawSteps();
        return _progressCard;
    }

    /// <summary>The progress card's tag (the renders find it by it).</summary>
    internal const string ProgressTag = "pane.progress";

    /// <summary>The progress card's bar's tag (the renders find it by it).</summary>
    internal const string ProgressBarTag = "pane.progress.bar";

    private void DrawSteps()
    {
        if (_progressCard is null)
            return;
        var checking = _stage == CheckStage.Checking ? DateTime.Now - _checkSince : TimeSpan.Zero;
        var p = new C.StackPanel();
        p.Children.Add(Typed(new C.TextBlock { Text = PaneWords.Checking(_checkingProject), TextWrapping = W.TextWrapping.Wrap }, "type.title"));
        foreach (var step in CheckSteps.Of(_stage, _readTook, checking))
        {
            var line = new C.DockPanel { Margin = new W.Thickness(0, 8, 0, 0) };
            if (step.Time is { } time)
            {
                var t = Small(time);
                C.DockPanel.SetDock(t, C.Dock.Right);
                line.Children.Add(t);
            }
            var mark = step.State switch
            {
                StepState.Done => Ink(Typed(new C.TextBlock { Text = "●", Width = 18 }, Body), PanelTokens.TextMuted),   // never ✓: that is a measured pass's alone
                StepState.Running => Ink(Typed(new C.TextBlock { Text = "◐", Width = 18 }, Body), PanelTokens.Accent),
                _ => Ink(Typed(new C.TextBlock { Text = "○", Width = 18 }, Body), PanelTokens.TextMuted),
            };
            C.DockPanel.SetDock(mark, C.Dock.Left);
            line.Children.Add(mark);
            var words = new C.StackPanel();
            var w = Typed(new C.TextBlock { Text = step.Words, TextWrapping = W.TextWrapping.Wrap }, Body);
            words.Children.Add(step.State == StepState.Waiting ? Ink(w, PanelTokens.TextMuted) : w);
            // the running stage's own words: the read's slice ("rooms, 12 of 60", GOD-6), the checker's stage ("Measuring
            // the building…")
            // its line is kept, blank, while there are none yet: the card is the same height whatever the checker says, so
            // the topics card under it (decision 3) never moves under the architect's pointer (eval of the UX stack, live
            // in Revit: the phase buttons jumped ~20 px as "Reading rooms, 57 of 60" came and went)
            // one line, whatever the checker says: a longer stage is cut with "…", its whole words on hover and to a screen
            // reader, so a message that would wrap never grows the card (eval of the UX stack)
            if (step.State == StepState.Running)
                words.Children.Add(_checkerStep is { Length: > 0 } said ? OneLine(Small(said, top: 1), said)
                                   : Hidden(Small("·", top: 1)));
            line.Children.Add(words);
            p.Children.Add(line);
        }
        // a bar that fills by step (the redesign's "Check running"): never a spinner with no end, never full before the end
        var bar = new C.ProgressBar
        {
            Minimum = 0, Maximum = 1, Value = CheckSteps.Filled(CheckSteps.Of(_stage, _readTook, checking)), Height = 4,
            Margin = new W.Thickness(0, 10, 0, 0), BorderThickness = new W.Thickness(0), Tag = ProgressBarTag,
        };
        bar.SetResourceReference(C.Control.ForegroundProperty, PanelTokens.Accent);
        bar.SetResourceReference(C.Control.BackgroundProperty, PanelTokens.Line);
        p.Children.Add(bar);
        // the note in the room of its longest words (reading; checking; checking a long while): it grows by a line after
        // 40 s, and the topics card under it would move (eval of the UX stack)
        var note = new C.Grid { Margin = new W.Thickness(0, 8, 0, 0) };
        foreach (var room in new[] { CheckSteps.Note(CheckStage.Reading, TimeSpan.Zero), CheckSteps.Note(CheckStage.Checking, TimeSpan.Zero),
                                     CheckSteps.Note(CheckStage.Checking, TimeSpan.FromHours(1)) })
            note.Children.Add(Hidden(Small(room)));
        note.Children.Add(Small(CheckSteps.Note(_stage, checking)));
        p.Children.Add(note);
        W.Automation.AutomationProperties.SetName(p, string.Join(", ", CheckSteps.Of(_stage, _readTook, checking).Select(s => $"{s.Words}: {s.State}")));
        _progressCard.Child = p;
    }

    /// <summary>The checker's progress line (its stage in its words), under the running step.</summary>
    internal void Step(string words)
    {
        _checkerStep = words;
        DrawSteps();
    }

    private string? _checkingProject;
    private C.Border? _progressCard;
    private CheckStage _stage = CheckStage.Idle;
    private DateTime _readSince, _checkSince;
    private TimeSpan? _readTook;
    private string? _checkerStep;

    private const string CheckingNoResults = "Checking: no results yet";

    /// <summary>The filter chips (the count bar's kinds) and the search box, with what they show.</summary>
    private C.StackPanel Tools()
    {
        var tools = new C.StackPanel { Margin = new W.Thickness(12, 0, 12, 0) };
        tools.Children.Add(_chips);
        var box = new C.Grid();
        _search.ToolTip = "Matches rule names, sections and element names (Esc clears)";
        W.Automation.AutomationProperties.SetName(_search, "Search the results");
        _search.TextChanged += (_, _) =>
        {
            _searchHint.Visibility = _search.Text.Length == 0 ? W.Visibility.Visible : W.Visibility.Collapsed;
            Relayout();
        };
        _search.PreviewKeyDown += SearchKeys;
        box.Children.Add(_search);
        _searchHint.IsHitTestVisible = false;
        _searchHint.Margin = new W.Thickness(7, 9, 0, 0);
        _searchHint.TextWrapping = W.TextWrapping.NoWrap;
        _searchHint.TextTrimming = W.TextTrimming.CharacterEllipsis;
        box.Children.Add(_searchHint);
        _searchBox = box;
        box.Visibility = W.Visibility.Collapsed;               // opened by Search or Ctrl+F (the intuitive pane, change 7)
        tools.Children.Add(box);
        _shown.Margin = new W.Thickness(0, 4, 0, 0);
        _shown.Visibility = W.Visibility.Collapsed;
        tools.Children.Add(_shown);
        return tools;
    }

    /// <summary>Revit's theme changed: the theme's brushes swapped, everything on screen recoloured in place.</summary>
    internal void UseTheme(PanelTheme theme) => PanelLook.Apply(this, theme);

    // ---- what the panel shows ------------------------------------------------------------------------------

    internal void Show(PanelContent content)
    {
        // topics picked while the check ran (decision 3): they are the choice, never asked again by the first card, even
        // if their write to Project Information hasn't reached the model yet
        // that project's only, and never over a zoning-only check's forced Zoning (decision 1: review round 1)
        if (_preview.OpensOn(content.Key ?? content.Project, content.Model?.Views?.Sets is not null, content.ZoningOnly) is { } picked)
            content = content with { ChooseFirst = false, Sets = picked };
        var ended = _ended;                                      // a check just ended: these are its results (GOD-12 item 1)
        _ended = false;
        var fresh = _shownCheck != (content.Key ?? content.Project, content.When);
        _checkAgainState.Shown(fresh, ended);                   // Save's warning only with the check it was made for
        // GOD-7 (Ben, 2026-12-07): "Which phase are you in?" is never asked, whatever the caller says: the results at once
        content = content with { ChooseFirst = false };
        NewCheck(content);
        content = WithSets(content);
        if (_openFiltered && content.Model?.Views is { Sets: not null } filtered)
        {
            // a new check: what opens at first is what the check sets list (the first group of work, what fails), under
            // the filter the check chose (NewCheck)
            var filter = PaneTree.FilterOf(_openView);
            _openView.Clear();
            _openView.UnionWith(ResultViewList.OpenAtFirst(filtered));
            PaneTree.Choose(_openView, filter);
            // and the topic the architect was in, so a check again lands back on it, not at the top (PR 3)
            if (_topicIn.TryGetValue(content.Key ?? content.Project, out var topic))
            {
                _openView.Add(topic);                              // (no topic is drawn since GOD-7: kept for none)
                _landOn = topic;
            }
        }
        _openFiltered = false;
        _content = content;
        // what the Results tab shows again (GOD-21 idea 3): this check; a check that sent nothing has no results to keep
        _last = content.Model is not null ? content : null;
        _failed = false;
        UpdateTabs();
        _again.Visibility = W.Visibility.Visible;
        _again.IsEnabled = _checkAgainState.Enabled;             // a check still waiting keeps it greyed
        _exportButton.IsEnabled = ExportEnabled;                  // nothing exported while a check runs
        _everShown |= content.Model is not null;
        if (!_checkAgainState.IsRunning)                        // a check running keeps Cancel; a click waiting, "Checking…"
            HeaderButton();                                     // out of date: the banner's Check again, the header's hidden
        StaleStrip();
        _title.Text = PaneWords.HeaderTitle(content.Project);
        _sub.Text = SubWords(content);
        // the check that just ended says so, and what changed, until the next action (GOD-12 item 1: before, the line was
        // cleared and a fast check looked like nothing happened); a stale redraw of it drops the words (the model changed)
        if (fresh)
            _checkedLine = ended && content.Model is not null && !_checkAgainState.Busy ? CheckWords.Checked(_change) : null;
        else if (content.Model?.Stale is not null)
            _checkedLine = null;
        Say(_checkAgainState.Status(CheckWords.WithChecked(_checkedLine,
            ClearPrefills.PanelStatus(content.MarksAdded, content.ClearWords, stale: content.Model?.Stale is not null))), announce: true, ifChanged: true);   // a redraw
        _summary = null;
        _missing.Children.Clear();
        // a check running: what was held is redrawn (an edit greys it, a tick) but never shown, the progress in its place
        // (the redesign's "Check running": the old results simply go); the check's own answer comes after it ended
        // (ResultsPane.Show ends the progress first), and a cancel's Restore after EndProgress
        if (_checkAgainState.IsRunning)
        {
            ProgressBody();
            Say("", announce: false);                           // the card says the progress: not the line under the header too
            return;
        }
        // "What should Gordium check first?" before any result: never since GOD-7 (Show sets ChooseFirst false, no
        // phase); kept for a content made otherwise (the check itself ran every rule, the results waiting under the card)
        if (FirstCard(content) is { } first)
        {
            _placed = [];
            _missing.Children.Add(first);
            ShowBody(_missingScroll);
            _missingScroll.ScrollToTop();
            Relayout();
            return;
        }
        if (content.Model is not { } model)
        {
            _placed = [];
            ShowMissing(content.Missing);
            _missing.Children.Add(Small(content.Files, top: 8));
            ShowBody(_missingScroll);
            Relayout();
            return;
        }
        var stale = model.Stale is not null;                     // stale: every status the clock, never a verdict's colour
        var folds = new List<FoldItem>();
        var parts = ResultRows.Layout(model);
        foreach (var part in parts)
            switch (part)
            {
                case PanelPart.Groups:
                    _placed = ResultList.Place(model);
                    break;
                case PanelPart.Inside:
                    folds.Add(new FoldItem(this, "What wasn't read from the model", () => Small(model.Inside)));
                    break;
                case PanelPart.Details:
                    folds.Add(new FoldItem(this, DetailsEntry.HowCheckedWords, () =>
                    {
                        var d = new C.StackPanel();
                        d.Children.Add(Small(model.Checked, top: 2));
                        d.Children.Add(Small(content.Files, top: 4));
                        return d;
                    }));
                    break;
            }
        // made afresh each time its entry scrolls into view (a virtualized container is made again; an element has one parent)
        _headline = null;            // the entries made again: Details sets it when drawn (review round 3)
        _summary = () => Summary(model, parts, stale);
        _folds = folds;
        Chips(stale);
        ShowBody(_results);
        Relayout();
        if (_detailId is { } open)                               // a detail open: shown again from this answer if its
        {                                                        // row is still listed (stale: saying so), else the list
            // only the project the detail was open on (row ids are rule ids, shared across projects: review round 3); a new
            // check folds the list afresh, so a row it still holds may sit under a fold: its folds opened, never the filter,
            // search or view the architect chose (a row they hide: the list, as before)
            if (_detailKey != (content.Key ?? content.Project))
                _detailId = null;
            else
            {
                if (Details.Among(_entries, open).Item2 < 0 && _placed.Any(r => r.Row.Id == open))
                    OpenFoldsTo(open);
                OpenDetail(open, keepOffset: true);
            }
        }
        else if (_landOn is { } land && _view == ResultsViewKind.Topics
                 && _items.FindIndex(i => i is TopicItem t && t.Entry.Key == land) is var at and >= 0)
            _list.ScrollIntoView(_items[at]);
        _landOn = null;
    }

    /// <summary>The header's second line: "Checked 13:11 · Read the New Construction phase" (the phase read, never a
    /// phase pick: GOD-7), or the stale words once the model changed.</summary>
    private static string SubWords(PanelContent content) =>
        content.Model?.Stale is not null ? PaneWords.StaleSub(content.Model.StaleKind ?? StaleReason.ModelChanged, content.When)
        : PaneWords.CheckedSub(content.When, content.Model?.PhaseRead);

    /// <summary>Whether the list is the calm pane's (an answer with check sets: CalmPane). Its view keeps the kind Topics,
    /// the one view offered with check sets (ResultViewList.Switch); it lists the results by code book (GOD-7).</summary>
    private bool Calm => _view == ResultsViewKind.Topics && _content?.Model?.Views?.Sets is not null;

    /// <summary>The key of the folded "Reviewed by you" (GOD-12 item 2b), or the folded issue group (GOD-17), holding
    /// result <paramref name="id"/> when <paramref name="entries"/> don't show its row, else null (the calm pane only):
    /// opened, so every way to a result (its page, the selection strip, Show) finds its row.</summary>
    private string? OpenByYouHolding(string? id, IReadOnlyList<ListEntry> entries) =>
        id is null || !Calm || entries.OfType<ListRowEntry>().Any(e => e.Row.Row.Id == id) ? null
        : entries.OfType<CheckedByYouEntry>().FirstOrDefault(y => !y.Open && y.Holds.Contains(id))?.Key
          ?? entries.OfType<IssueGroupEntry>().FirstOrDefault(g => !g.Open && g.Group.Holds.Contains(id))?.Key;

    /// <summary>The list's entries as the view shown lays them out (the calm pane's in Topics).</summary>
    private IReadOnlyList<ListEntry> LayoutNow()
    {
        var labels = _content?.Labels;
        var stale = _content?.Model?.Stale is not null;
        if (_content?.Model?.Views is not { } views)
            return ResultList.WithCauses(ResultList.Layout(_placed, _filter, _search.Text, labels, stale, _opened),
                                         _summary is not null && AllCards.Count > 0, _filter, _search.Text);
        if (_view == ResultsViewKind.Topics
            && CalmPane.Layout(views, _placed, _openView, _search.Text, labels, stale, _content?.Questions, _answers, _content?.Ticks,
                               facts: _content?.Facts, checkerFails: _content?.Model?.State == Gordium.Worker.Verdict.DoesNotComply) is { } calm)
            return calm;
        return ResultViewList.Layout(views, _placed, _view, _openView, _search.Text, labels, stale, _content?.Questions, _answers);
    }

    // ---- "What should Gordium check first?" (CheckFirst; docs/decisions/2026-12-04_check_first_topics.md) -------------

    // the projects whose card was answered here (a write Project Information refused never asks again this session),
    // and each project's ticks on the card not confirmed yet (a check again keeps them)
    private readonly HashSet<string> _firstAnswered = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CheckSetChoice> _firstDraft = new(StringComparer.Ordinal);

    /// <summary>The card for <paramref name="content"/>, or null when it isn't asked: the project keeps a choice, the
    /// card was answered here, or the answer sends no check sets (an older worker: nothing to choose).</summary>
    private W.UIElement? FirstCard(PanelContent content)
    {
        var key = content.Key ?? content.Project;
        // stale (the model changed since this check): no card, whose counts would read as current (review round 3); the
        // results show stale as ever, and the next check that isn't stale asks
        if (!(content.ChooseFirst && !_firstAnswered.Contains(key) || _choosingAgain == key) || content.Model?.Stale is not null
            || content.Model?.Views is not { Sets: { } sets } views)
            return null;
        if (!_firstDraft.TryGetValue(key, out var choice))
            _firstDraft[key] = choice = CheckFirst.FirstChoice(sets.Catalog, content.Sets);
        return CheckFirst.Of(views, choice) is { } card
            ? TopicsCardView.Build(card, new TopicsCardHandlers(c => DraftFirst(key, c), ConfirmFirst,
                                                                _choosingAgain == key ? () => CancelChoosing(content) : null))
            : null;
    }

    /// <summary>A tick or a phase on the card: the card drawn again from the same answer (nothing saved yet).</summary>
    private void DraftFirst(string key, CheckSetChoice choice)
    {
        _firstDraft[key] = choice;
        if (_content is not { } content || (content.Key ?? content.Project) != key || FirstCard(content) is not { } card)
            return;
        var keyboard = TopicsCardView.FocusedKey(_missing);
        _missing.Children.Clear();
        _missing.Children.Add(card);
        TopicsCardView.Focus(card, keyboard);
    }

    /// <summary>Show results (or Show every topic): the choice kept on Project Information for the team, as the code menu
    /// keeps it, and the results listed for it, opened at what fails and the first group of work.</summary>
    private void ConfirmFirst(CheckSetChoice choice)
    {
        if (_content is not { } content)
            return;
        var key = content.Key ?? content.Project;
        _firstAnswered.Add(key);
        _firstDraft.Remove(key);
        _choosingAgain = null;
        _chosen[key] = choice;
        _openFiltered = true;
        // the results in the architect's order of the topics (PR 3), the view kept for the project
        _view = ResultsViewKind.Topics;
        if (content.Key is { } doc)
            Views.Set(doc, ResultsViewKind.Topics);
        Show(content with { Sets = choice, ChooseFirst = false });
        KeepSets(choice);
    }

    /// <summary>Whether the pane shows the card now: the selection strip is put away under it and no result opens over
    /// it (PaneExtras, OpenResult); the renders read it too.</summary>
    internal bool ShowsFirstCard => ReferenceEquals(_bodyHost.Child, _missingScroll) && _missing.Children.OfType<W.FrameworkElement>()
                                        .Any(e => Equals(e.Tag, TopicsCardView.Tag));

    /// <summary>A check of <paramref name="content"/>'s project that isn't the one shown (a stale redraw or a cancelled
    /// check's restore is the same check): what changed since the project's check before (CheckChanges: not compared
    /// when this answer arrived stale, nor is it then what the next one is compared with), and the ticks carried over
    /// (LookedAt.Carry: only to what is still the same). A check with no rows (a fact missing) has neither.</summary>
    private void NewCheck(PanelContent content)
    {
        if (_shownCheck == (content.Key ?? content.Project, content.When))
            return;
        // the filter the architect had on this project's check before (none on its first check here): kept by a check again
        var filterBefore = _shownCheck is { } shownBefore && shownBefore.Project == (content.Key ?? content.Project) ? PaneTree.FilterOf(_openView) : (PaneFilter?)null;
        _shownCheck = (content.Key ?? content.Project, content.When);
        _answers = new SetupDraft();
        _openCards.Clear();
        _openView.Clear();
        if (content.Model?.Views is { } views)
        {
            _openView.UnionWith(ResultViewList.OpenAtFirst(views));
            PaneTree.Choose(_openView, PaneTree.OpensOn(views, filterBefore));     // a first check on Fail when anything fails
        }
        _openFiltered = true;                                    // Show opens them again from the check sets' views
        _view = content.Key is { } k ? Views.Of(k) : ResultsViewKind.Topics;         // Topics (decision 4), unless the project was left in By code
        // topics picked while the check ran (decision 3): the results open on them, in their order
        if (_preview.WaitsFor(content.Key ?? content.Project))
        {
            if (!content.ZoningOnly)
            {
                _view = ResultsViewKind.Topics;
                if (content.Key is { } pk)
                    Views.Set(pk, ResultsViewKind.Topics);
            }
            _preview.Forget();
        }
        _view = ResultViewList.Shown(_view, content.Model?.Views?.Sets is not null);   // Topics only with check sets
        _allCards = false;
        _groups = null;
        if (content.Model is not { } model)
        {
            _change = null;
            _factsChanged = null;
            _looked = new LookedAt();
            return;
        }
        // by the document's identity, never its title (a Save As renames it); none known: nothing compared or carried
        var key = content.Key;
        (DateTime When, ResultModel Model, IReadOnlyList<SetupField>? Fields)? before =
            key is not null && _compared.TryGetValue(key, out var was) ? was : null;
        _change = before is { } b ? CheckChanges.Between(b.Model, b.When, model) : null;
        _factsChanged = _change is { Compared: true } ? PaneWords.FactsChanged(before?.Fields, content.Questions, content.NotUsed) : null;
        _changesAll = false;
        if (key is not null && model.Stale is null)
            _compared[key] = (content.When, model, content.Questions);
        // the fixes' ticks too (by fix key, made with each check's own element names), where the fix is the same;
        // by the document's identity (none known: nothing carried)
        _looked = key is not null && _ticked.TryGetValue(key, out var t)
            ? LookedAt.Carry(t.Looked, t.Model, model, t.Labels, content.Labels) : new LookedAt();
        if (key is not null)
            _ticked[key] = (model, _looked, content.Labels);
    }

    /// <summary>The list's first entry: the stale notice (when stale), the worker's state (grey once stale, never
    /// green) and its counts, one wrap line per law. It scrolls away with the rows.</summary>
    private W.UIElement Summary(ResultModel model, IReadOnlyList<PanelPart> parts, bool stale)
    {
        if (model.Views?.Sets is not null && _view == ResultsViewKind.Topics)
            return CalmSummary(model, parts, stale);
        var summary = new C.StackPanel { Margin = new W.Thickness(0, 2, 0, 2) };
        _headline = null;                                        // drawn below only when the state is (not stale)
        if (_content?.NotStated is { Count: > 0 } notStated)
        {
            // checked anyway: what was left out first, each making its rules need review, and the way back to Setup
            var words = new C.StackPanel();
            words.Children.Add(Typed(new C.TextBlock
            {
                Text = $"Checked without {notStated.Count} {(notStated.Count == 1 ? "fact" : "facts")}: the rules they decide need review",
                FontWeight = W.FontWeights.SemiBold, TextWrapping = W.TextWrapping.Wrap,
            }, Body));
            foreach (var n in notStated)
                words.Children.Add(Small("• " + n, top: 2));
            words.Children.Add(SetUpButton());
            summary.Children.Add(Banner(PanelStatus.Review, PanelTokens.StatusReviewFill, PanelTokens.StatusReview, words, bottom: 6));
        }
        // What changed at the top (change 40), after the stale notice when there is one (review round 1: the notice
        // that the results may not hold is always read first)
        if (model.Views is not null && _change is { } top && !parts.Contains(PanelPart.Stale))
            summary.Children.Add(ChangeLine(top, stale));
        foreach (var part in parts)
            switch (part)
            {
                case PanelPart.Stale:
                    // no banner: the strip pinned under the header is the one stale notice, its longer words on hover
                    // (StaleStrip; the Revit spot-check of GOD-12 saw the banner say it again under the strip)
                    if (model.Views is not null && _change is { } afterStale)
                        summary.Children.Add(ChangeLine(afterStale, stale));
                    break;
                // which code and why: By code says it under the book (change 36), so here only without the two views
                // or while it isn't decided (needs review: the architect must see that before any result)
                case PanelPart.Code when model.Code is { } code && (model.Views is not { ShowsWhichCode: true } || !code.Decided):
                    // which code and why, the worker's words: plain when decided (never green), needs review when not,
                    // the clock once stale; the law's quoted words on hover; at most two lines (the whole on hover)
                    var codeStatus = code.Status(stale);
                    var codeWords = Typed(new C.TextBlock
                    {
                        Text = code.Words, TextWrapping = W.TextWrapping.Wrap, TextTrimming = W.TextTrimming.CharacterEllipsis,
                        MaxHeight = 2 * 1.4 * PanelTokens.TypeOf(Caption).Size, VerticalAlignment = W.VerticalAlignment.Center,
                    }, Caption);
                    Ink(codeWords, codeStatus is { } cs ? StatusLook.Colour(cs) : PanelTokens.TextMuted);
                    W.UIElement codeLine = codeStatus is { } s2 ? WithGlyph(s2, codeWords, size: 12) : codeWords;
                    var codeBox = new C.Border
                    {
                        Child = codeLine, Margin = new W.Thickness(0, 0, 0, 4),
                        ToolTip = string.Join("\n\n", new[] { code.Words, code.Tooltip }.Where(t => t is not null)),
                    };
                    W.Automation.AutomationProperties.SetName(codeBox, code.Words);
                    summary.Children.Add(codeBox);
                    break;
                case PanelPart.State when !stale:
                    // the state, then where to start (the intuitive pane, change 7): what fails, then fix 1
                    var fails = PaneWords.FilterCount(_placed, ListFilter.Fails);
                    var st = StatusLook.Of(model.StateTone, stale);
                    summary.Children.Add(WithGlyph(st, Ink(Typed(new C.TextBlock { Text = ResultText.StateWords(model.State), TextWrapping = W.TextWrapping.Wrap }, "type.verdict"), StatusLook.Colour(st)), size: 18));
                    // the headline as the questions card stands (said again when an answer chosen there changes it)
                    _headline = Typed(new C.TextBlock
                    {
                        Text = HeadlineNow(model, fails),
                        TextWrapping = W.TextWrapping.Wrap, Margin = new W.Thickness(0, 2, 0, 2),
                    }, Body);
                    summary.Children.Add(_headline);
                    if (model.Views is not null)
                    {
                        summary.Children.Add(ProportionBarView(model, stale));
                        // the counts as the check log says them, what each counts on hover (Europa's recording, 2026-12-02)
                        var counted = Small(PaneWords.SummaryLine(model), bottom: 2);
                        counted.ToolTip = PaneWords.CountsMean;
                        summary.Children.Add(counted);
                    }
                    break;
                case PanelPart.State:
                    var state = StatusLook.Of(model.StateTone, stale);
                    summary.Children.Add(WithGlyph(state, Ink(Typed(new C.TextBlock
                    {
                        Text = model.Stale is null ? ResultText.StateWords(model.State)
                            : PaneWords.StaleState(ResultText.StateWords(model.State), _content?.When ?? DateTime.Now),
                        TextWrapping = W.TextWrapping.Wrap,
                    }, stale ? "type.title" : "type.verdict"), StatusLook.Colour(state)), size: stale ? 16 : 18));   // stale: smaller, its "(at 14:32)" on one line
                    // the counts in the past tense (change 39): what the check said then, never what holds now
                    if (stale && model.Views is not null)
                        summary.Children.Add(Small(ResultViews.SummaryPast(model.Groups.SelectMany(g => g.AllRows), model.Views?.Work.NotCheckedBooks ?? []), top: 2, bottom: 2));
                    break;
                case PanelPart.Counts:
                    // the compact count bar (CountBar): one line per law, its short name and its most important
                    // counts (every failure), the rest behind "+N more" (opened in place), all of them in the tooltip
                    // (the intuitive pane, change 7) the filters above carry the counts, so the count by law is one fold
                    // away, open once stale (the clock on every count says the results may not hold)
                    var byLaw = (_openCounts.Contains(ByLaw) || stale) && model.Views is null;   // By code is the count by law
                    if (!stale && model.Views is null)
                    {
                        var fold = CauseCardsView.Link(PaneWords.CountsByLaw(model.Counts.Select(c => CountBar.Short(c.Title)), byLaw), () =>
                        {
                            if (!_openCounts.Remove(ByLaw))
                                _openCounts.Add(ByLaw);
                            Relayout();
                        });
                        fold.Margin = new W.Thickness(0, 2, 0, 0);
                        summary.Children.Add(fold);
                    }
                    if (byLaw)
                        foreach (var line in model.Counts)
                            summary.Children.Add(CountLineView(line, stale, CountBar.Keep));
                    if (_change is { } change && model.Views is null)
                        summary.Children.Add(ChangeLine(change, stale));
                    break;
            }
        return summary;
    }

    /// <summary>The fold key of the count by law.</summary>
    private const string ByLaw = "pane.counts_by_law";

    /// <summary>The calm pane's top (CalmPane; Ben approved 2026-12-07): the stale notice when stale, which code while it
    /// isn't decided (needs review: seen before any result), then the verdict over every rule, its glyph, its title and
    /// its one count line. Everything else the top said before is under Details (<see cref="DetailsTop"/>).</summary>
    private W.UIElement CalmSummary(ResultModel model, IReadOnlyList<PanelPart> parts, bool stale)
    {
        var summary = new C.StackPanel { Margin = new W.Thickness(0, 2, 0, 2) };
        // stale: no banner here, the strip pinned under the header is the one notice (StaleStrip, the Revit spot-check)
        if (model.Code is { Decided: false } code)
            summary.Children.Add(CodeLine(code, stale));
        // the checker's accuracy warnings (GOD-122): a thin banner above the verdict, its words, only where they warn
        if (model.Accuracy.Count > 0)
            summary.Children.Add(AccuracyBanner(model.Accuracy));
        var verdict = CalmPane.Verdict(model, _content?.When ?? DateTime.Now, _content?.Ticks);
        // ONE line (Ben, 2026-12-20): "✕ Does not comply · 2 rules fail · 253 need input · 253 for architect review · 8 not checked yet" (GOD-121), always visible; a
        // zoning-only check says what the list shows on it ("Showing zoning only"); which codes were checked is under
        // Details (DetailsTop)
        var showing = CalmPane.Showing(model, verdict);
        var said = CalmPane.OneLine(verdict, showing);
        var box = new C.StackPanel { Tag = VerdictTag };
        var words = Ink(Typed(new C.TextBlock { TextWrapping = W.TextWrapping.Wrap, Tag = VerdictLineTag }, stale ? "type.title" : "type.verdict"),
                        StatusLook.Colour(verdict.Status));
        words.Inlines.Add(new W.Documents.Run(verdict.Title));
        if (said.Length > verdict.Title.Length)
        {
            // the counts in the title size, plain: the verdict word leads, the counts read as its line
            var rest = new W.Documents.Run(said[verdict.Title.Length..]) { FontWeight = W.FontWeights.Normal, FontSize = PanelTokens.TypeOf("type.title").Size };
            rest.SetResourceReference(W.Documents.TextElement.ForegroundProperty, PanelTokens.Text);
            words.Inlines.Add(rest);
        }
        words.ToolTip = verdict.Mean;      // a line that counts says what (round 4, F7); one with no counts, nothing
        box.Children.Add(WithGlyph(verdict.Status, words, size: stale ? 16 : 18));
        // which codes were checked, and which in force Gordium doesn't check, under the line, always shown (review round 3:
        // folded under Details, a Complies named none of the codes in force it never checked, which the line's "N not
        // checked" doesn't count: they have no results)
        if (_content?.Coverage is { } coverage)
            box.Children.Add(Ink(Typed(new C.TextBlock { Text = coverage, TextWrapping = W.TextWrapping.Wrap, Margin = new W.Thickness(24, 0, 0, 2), Tag = CoverageTag },
                                       Caption), PanelTokens.TextMuted));
        W.Automation.AutomationProperties.SetName(box, VerdictSpoken(said));
        summary.Children.Add(box);
        return summary;
    }

    /// <summary>The checker's accuracy warnings as one thin banner (GOD-122): an amber edge, each line of the checker's own
    /// words on its own line, small; hover says what they are. Never a button: the Rhino commands beside them aren't Revit's.</summary>
    private static C.Border AccuracyBanner(IReadOnlyList<string> lines)
    {
        var words = new C.StackPanel();
        foreach (var line in lines)
        {
            words.Children.Add(Typed(new C.TextBlock { Text = line, TextWrapping = W.TextWrapping.Wrap }, Caption));
            // under an existing-ground line, what plain spot grades mean in Revit (Gordium can't tell they're finished;
            // GOD-122 rounds 2-4: the checker's "Set grade…" is Rhino's)
            if (AccuracyWarnings.HowTo(line) is { } how)
                words.Children.Add(Typed(new C.TextBlock { Text = how, TextWrapping = W.TextWrapping.Wrap, Tag = AccuracyHowTag }, Caption));
        }
        var banner = new C.Border
        {
            Child = words, Tag = AccuracyTag, BorderThickness = new W.Thickness(3, 0, 0, 0), Padding = new W.Thickness(8, 2, 4, 2),
            Margin = new W.Thickness(0, 2, 0, 4), ToolTip = AccuracyWarnings.TipOf(lines),
        };
        banner.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.StatusReview);
        banner.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.StatusReviewFill);
        W.Automation.AutomationProperties.SetName(banner, AccuracyWarnings.Spoken(lines));
        return banner;
    }

    /// <summary>The verdict box's words: its line, then which codes weren't checked (the coverage line drawn under it).</summary>
    private string VerdictSpoken(string said) => _content?.Coverage is { } c ? $"{said}. {c}" : said;

    /// <summary>The headline the pane before the calm one draws under its state.</summary>
    private string HeadlineNow(ResultModel model, int fails) =>
        model.Views is { } v ? ResultViews.InView(ResultViews.HeadlineOf(v, _content?.Questions, _answers), _view, v.Sets is not null) : PaneWords.StartHere(fails, Groups.Count);

    /// <summary>The accuracy banner's tag (the renders find it by it).</summary>
    internal const string AccuracyTag = "pane.accuracy";

    /// <summary>The tag of the banner's how-to line under an existing-ground line (the renders find it by it).</summary>
    internal const string AccuracyHowTag = "pane.accuracy.how";

    /// <summary>The verdict's tag (the renders find it by it).</summary>
    internal const string VerdictTag = "pane.verdict";

    /// <summary>The tag of the verdict's one line of words (its title, then its counts).</summary>
    internal const string VerdictLineTag = "pane.verdict_line";

    /// <summary>The tag of the line saying which codes were checked and which weren't.</summary>
    internal const string CoverageTag = "pane.coverage";

    /// <summary>The tag of the line saying what a partial check shows (CalmPane.Showing).</summary>
    internal const string ShowingTag = "pane.showing";

    /// <summary>The top of the open Details (CalmPane): the code menu and Search; the facts the check was sent
    /// without; what changed since the check before; which code; the full sentence of the topics shown, the bar and every
    /// count, as the pane's top said them before (in the calm pane's words: never a pass word while anything is open).</summary>
    private W.UIElement DetailsTop()
    {
        var top = new C.StackPanel { Margin = new W.Thickness(0, 2, 0, 4) };
        if (_content?.Model is not { Views: { } views } model)
            return top;
        var stale = model.Stale is not null;
        // Tab moves between the code menu and Search once Enter has gone in (review round 1: the keyboard reaches them);
        // no By code button and no topics view: the calm list is by code book already (GOD-7)
        var tools = new C.WrapPanel { Margin = new W.Thickness(0, 0, 0, 6) };
        I.KeyboardNavigation.SetTabNavigation(tools, I.KeyboardNavigationMode.Cycle);

        if (views.Sets is { } sets)
        {
            var menu = CodeMenuBox(sets);
            menu.Margin = new W.Thickness(0, 0, 8, 4);
            tools.Children.Add(menu);
        }
        tools.Children.Add(SearchToggle(new W.Thickness(0, 0, 0, 4)));
        top.Children.Add(tools);
        if (_content.NotStated is { Count: > 0 } notStated)
            top.Children.Add(NotStatedBanner(notStated));
        if (_change is { } change)
            top.Children.Add(ChangeLine(change, stale));
        if (model.Code is { Decided: true } code)
            top.Children.Add(CodeLine(code, stale));
        if (!stale)
        {
            _headline = Typed(new C.TextBlock { Text = HeadlineWords(model), TextWrapping = W.TextWrapping.Wrap, Margin = new W.Thickness(0, 2, 0, 2) }, Body);
            top.Children.Add(_headline);
            top.Children.Add(ProportionBarView(model, stale));
            var counted = Small(CalmPane.DetailsCounts(model, CalmPane.DetailsLine(model), _content.When), bottom: 2);
            counted.ToolTip = CalmPane.DetailsMeanOf(model, _content.When);
            top.Children.Add(counted);
        }
        else
            top.Children.Add(Small(ResultViews.SummaryPast(model.Groups.SelectMany(g => g.AllRows), model.Views?.Work.NotCheckedBooks ?? []), top: 2, bottom: 2));
        // each code book's words the tree's one lines leave out: which code governs, what its rules came to, what isn't
        // checked yet (the compact lines, 2026-12-14), stale or not
        if (Calm)
            foreach (var words in CalmPane.Coverage(views))
            {
                var said = Small(words, top: 2);
                said.Tag = EntryView.CoverageTag;
                top.Children.Add(said);
            }
        // where the grade came from, the checker's own line (GOD-241: the height is measured from ground the architect
        // stated, or waits on it), as on the spreadsheet's Check sheet; stale or not: the check's ground doesn't change.
        // (No "rules are drafts" line: GOD-122, Ben 2026-12-21, says it nowhere.)
        if (model.Grade is { } grade)
        {
            var said = Small(grade, top: 4);
            said.Tag = GradeTag;
            top.Children.Add(said);
        }
        return top;
    }

    /// <summary>The tag of Details' grade line (ResultModel.Grade; the renders find it by it).</summary>
    internal const string GradeTag = "pane.grade";

    /// <summary>The full sentence of the topics shown: under Details in the calm pane (its words: CalmPane.DetailsSentence),
    /// as the pane's top said it before elsewhere; said again as the questions card's answers change it.</summary>
    private string HeadlineWords(ResultModel model) =>
        model.Views is not { } v ? model.Headline
        : Calm ? CalmPane.DetailsSentence(model, _content?.Questions, _answers, _content?.When ?? DateTime.Now)
        : ResultViews.InView(ResultViews.HeadlineOf(v, _content?.Questions, _answers), _view, v.Sets is not null);

    /// <summary>"Checked without 2 facts: the rules they decide need review", each fact, and Set up the facts.</summary>
    private C.Border NotStatedBanner(IReadOnlyList<string> notStated)
    {
        var words = new C.StackPanel();
        words.Children.Add(Typed(new C.TextBlock
        {
            Text = ComplianceSummary.NotStatedTitle(notStated.Count), FontWeight = W.FontWeights.SemiBold, TextWrapping = W.TextWrapping.Wrap,
        }, Body));
        foreach (var n in notStated)
            words.Children.Add(Small("\u2022 " + n, top: 2));
        words.Children.Add(SetUpButton());
        return Banner(PanelStatus.Review, PanelTokens.StatusReviewFill, PanelTokens.StatusReview, words, bottom: 6);
    }

    /// <summary>Which code and why, the worker's words: plain when decided (never green), needs review when not, the
    /// clock once stale; the law's quoted words on hover; at most two lines (the whole on hover).</summary>
    private static C.Border CodeLine(WhichCode code, bool stale)
    {
        var codeStatus = code.Status(stale);
        var codeWords = Typed(new C.TextBlock
        {
            Text = code.Words, TextWrapping = W.TextWrapping.Wrap, TextTrimming = W.TextTrimming.CharacterEllipsis,
            MaxHeight = 2 * 1.4 * PanelTokens.TypeOf(Caption).Size, VerticalAlignment = W.VerticalAlignment.Center,
        }, Caption);
        Ink(codeWords, codeStatus is { } cs ? StatusLook.Colour(cs) : PanelTokens.TextMuted);
        W.UIElement codeLine = codeStatus is { } s2 ? WithGlyph(s2, codeWords, size: 12) : codeWords;
        var codeBox = new C.Border
        {
            Child = codeLine, Margin = new W.Thickness(0, 0, 0, 4),
            ToolTip = string.Join("\n\n", new[] { code.Words, code.Tooltip }.Where(t => t is not null)),
        };
        W.Automation.AutomationProperties.SetName(codeBox, code.Words);
        return codeBox;
    }

    /// <summary>What changed since the check before (CheckChanges; the intuitive pane, change 9), under the counts: a
    /// short list, each result with its new verdict's glyph (the worker's; green only for its complies), the rest
    /// counted; the whole sentence on hover.</summary>
    private C.Border ChangeLine(CheckChange change, bool stale)
    {
        var p = new C.StackPanel();
        if (!PaneWords.ChangeIsList(change))                   // no verdict changed: the worker's one line, as it says
        {
            p.Children.Add(Typed(new C.TextBlock { Text = PaneWords.ChangeWords(change, _factsChanged is not null), TextWrapping = W.TextWrapping.Wrap }, Caption));
            if (_factsChanged is { } changed)                  // what the architect changed, said either way (review round 1)
                p.Children.Add(Small(changed, top: 2));
        }
        else
        {
            // change 40: "Since 14:32 · 9 results changed", what the architect changed, the first four, "Show all 9"
            p.Children.Add(Typed(new C.TextBlock { Text = PaneWords.ChangeHeading(change), TextWrapping = W.TextWrapping.Wrap, FontWeight = W.FontWeights.SemiBold }, Body));
            if (_factsChanged is { } facts)
                p.Children.Add(Small(facts, top: 2));
            foreach (var r in PaneWords.ChangesShown(change, _changesAll))
            {
                var w = Typed(new C.TextBlock { Text = r.Words, TextWrapping = W.TextWrapping.Wrap }, Caption);
                var line = WithGlyph(PaneWords.ChangeStatus(r, stale), w, size: 11, gap: 5);     // stale: the clock, never green
                line.Margin = new W.Thickness(0, 4, 0, 0);
                p.Children.Add(line);
            }
            if (PaneWords.ChangesSaid(change) is { } said)
                p.Children.Add(Small(said, top: 4));
            if (PaneWords.ChangesMore(change, _changesAll) is { } more)
            {
                var all = CauseCardsView.Link(more, () =>
                {
                    _changesAll = !_changesAll;
                    Relayout();
                });
                all.Margin = new W.Thickness(0, 4, 0, 0);
                p.Children.Add(all);
            }
        }
        var b = new C.Border
        {
            Child = p, BorderThickness = new W.Thickness(1), CornerRadius = new W.CornerRadius(4),
            Padding = new W.Thickness(8, 4, 8, 8), Margin = new W.Thickness(0, 4, 0, 8), Tag = ChangeTag,
        };
        b.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgSurface);
        b.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.Line);
        // the words a screen reader says are the ones on screen (review round 3): a list's every change, else the line
        // shown and what the architect changed
        W.Automation.AutomationProperties.SetName(b, PaneWords.ChangeIsList(change)
            ? string.Join(" ", new[] { PaneWords.ChangeHeading(change) + ".", _factsChanged, PaneWords.ChangesAll(change) }.OfType<string>())
            : string.Join(" ", new[] { PaneWords.ChangeWords(change, _factsChanged is not null), _factsChanged }.OfType<string>()));
        return b;
    }

    /// <summary>What changed's card tag (the renders find it by it).</summary>
    internal const string ChangeTag = "pane.changed";

    /// <summary>The proportion bar (change 18; ProportionBar decides every segment's status: never green while anything
    /// is unsettled, the clock once stale), its words for a screen reader the summary line's.</summary>
    private static W.UIElement ProportionBarView(ResultModel model, bool stale)
    {
        // counted by rule, as the summary line under it (Ben's decision 5 of 2026-12-06)
        var grid = new C.Grid { Height = 6, Margin = new W.Thickness(0, 4, 0, 4), Tag = BarTag };
        var segments = ProportionBar.Segments(RuleCounts.Of(model.Groups.SelectMany(g => g.AllRows)), stale);
        for (var i = 0; i < segments.Count; i++)
        {
            grid.ColumnDefinitions.Add(new C.ColumnDefinition { Width = new W.GridLength(segments[i].Count, W.GridUnitType.Star) });
            var seg = new System.Windows.Shapes.Rectangle { Margin = new W.Thickness(i == 0 ? 0 : 1, 0, 0, 0), ToolTip = segments[i].Words };
            seg.SetResourceReference(System.Windows.Shapes.Shape.FillProperty,
                                     StatusLook.Bar(segments[i].Status));
            C.Grid.SetColumn(seg, i);
            grid.Children.Add(seg);
        }
        W.Automation.AutomationProperties.SetName(grid, model.Views?.Summary ?? "");
        return grid;
    }

    /// <summary>The proportion bar's tag (the renders find it by it).</summary>
    internal const string BarTag = "pane.bar";

    /// <summary>A law's line of the count bar (CountBar.Row): its short name, the counts kept, "+N" (opens every
    /// count in place; all of them in the tooltip). A line that wraps at the pane's width is made again keeping one
    /// count fewer (CountBar.Row still shows every failure), so each law stays one line at the docked width.</summary>
    private C.WrapPanel CountLineView(CountLine line, bool stale, int keep)
    {
        var key = line.Title ?? "";
        var opened = _openCounts.Contains(key);
        var row = CountBar.Row(line, open: opened, keep: keep);
        var chips = new C.WrapPanel { Margin = new W.Thickness(0, 4, 0, 0), ToolTip = row.Tooltip };
        if (row.Title is not null)
            chips.Children.Add(Ink(Typed(new C.TextBlock
            {
                Text = row.Title, FontWeight = W.FontWeights.SemiBold,
                Margin = new W.Thickness(0, 3, 4, 0), VerticalAlignment = W.VerticalAlignment.Center,
            }, Caption), PanelTokens.TextMuted));
        foreach (var chip in row.Shown)
            chips.Children.Add(Chip(chip, stale));
        if (row.More is not null || opened)
        {
            var toggle = new C.Button
            {
                Content = Typed(new C.TextBlock { Text = opened ? "fewer" : row.More }, Caption),
                Padding = new W.Thickness(4, 0, 4, 0), Margin = new W.Thickness(0, 2, 0, 0), Focusable = false,
                ToolTip = opened ? "Show only the most important counts" : row.Tooltip,
            };
            W.Automation.AutomationProperties.SetName(toggle, opened ? $"Fewer {row.Title} counts" : $"{row.MoreWords}: {row.Title}");
            toggle.Click += (_, e) =>
            {
                e.Handled = true;
                if (!_openCounts.Remove(key))
                    _openCounts.Add(key);
                Relayout();
            };
            chips.Children.Add(toggle);
        }
        if (!opened && keep > 0)
            chips.SizeChanged += (_, _) =>
            {
                // wrapped: the first and last child on different lines; made again with one count fewer
                if (chips.Children.Count < 2 || chips.Parent is not C.Panel parent)
                    return;
                var first = chips.Children[0].TranslatePoint(new W.Point(0, 0), chips).Y;
                var last = chips.Children[^1].TranslatePoint(new W.Point(0, 0), chips).Y;
                if (last - first < 8)
                    return;
                var at = parent.Children.IndexOf(chips);
                parent.Children.RemoveAt(at);
                parent.Children.Insert(at, CountLineView(line, stale, keep - 1));
            };
        return chips;
    }

    /// <summary>The folds after the rows (what wasn't read, the details), shown when the list shows every row.</summary>
    private List<FoldItem> _folds = [];

    /// <summary>The model changed since the check: everything shown greyed (ResultRows.Stale), with why, once.</summary>
    internal void MarkStale(StaleReason reason = StaleReason.ModelChanged)
    {
        // the results kept behind the setup flow greyed too: the Results tab never shows them as current (GOD-21 idea 3)
        if (_last is { Model: { Stale: null } kept } last && !ReferenceEquals(last, _content))
            _last = last with { Model = ResultRows.Stale(kept, last.When, Why(reason, last.When), reason), MarksAdded = 0, ClearWords = "" };
        if (_content is not { Model: { Stale: null } model } content)
            return;
        if (ShowsSetup)
        {
            // the form shown over them: greyed as they are kept, drawn greyed when shown again, never drawn over the form
            var greyed = content with { Model = ResultRows.Stale(model, content.When, Why(reason, content.When), reason), MarksAdded = 0, ClearWords = "" };
            if (ReferenceEquals(_last, content))
                _last = greyed;                                 // the Results tab's copy greyed with it
            _content = greyed;
            return;
        }
        Show(content with { Model = ResultRows.Stale(model, content.When, Why(reason, content.When), reason), MarksAdded = 0, ClearWords = "" });
    }

    private static string? Why(StaleReason reason, DateTime when) =>
        reason == StaleReason.ZoneDoubted ? ScreenOne.DoubtedSince(when) : null;

    /// <summary>A check that failed: every row of the last check taken down, and why (held while a check runs: its
    /// progress line stays).</summary>
    internal void Failed(CheckFailure? failure)
    {
        _preview.Forget();                                      // a pick made while it ran applies to no later check
        _ended = false;                                         // no results of this check: nothing says "Checked"
        _failed = true;
        _title.Text = PaneWords.HeaderTitle(failure?.Project);  // the failed project's own name (screen 15), never the last one's
        _content = null;
        _last = null;                                           // the rows taken down: the Results tab never shows them again
        UpdateTabs();
        if (!_checkAgainState.IsRunning)
            HeaderButton();                                     // no results: no banner
        StaleStrip();
        _detailId = null;
        _placed = [];
        _summary = null;
        _missing.Children.Clear();
        ShowBody(_missingScroll);
        Relayout();
        _sub.Text = "Not checked";
        if (failure is null)
        {
            _sub.Text = _everShown ? "Not checked" : PaneWords.NotCheckedYet;
            Say("");
            Welcome();                                          // a cancelled first check: back to the empty pane
            return;
        }
        // one message per failure (UI polish change 13), as the redesign's "Errors and empty states" orders it: its title,
        // the safety line first and in bold (nothing was checked, so nothing passes or fails), then the cause in plain
        // words, what to do, and one primary button, Copy details a link; the technical words (the exception, the log's
        // path) only on the clipboard, never on screen or in a tooltip (change 14). An error is not a result: the grey
        // stopped icon, never the "?" of needs review.
        var words = failure.Details;
        var card = new C.StackPanel { Tag = ErrorTag };
        card.Children.Add(Typed(new C.TextBlock { Text = failure.Title, FontWeight = W.FontWeights.SemiBold, TextWrapping = W.TextWrapping.Wrap }, Body));
        card.Children.Add(Typed(new C.TextBlock { Text = failure.Safety, FontWeight = W.FontWeights.SemiBold, TextWrapping = W.TextWrapping.Wrap, Margin = new W.Thickness(0, 4, 0, 0), Tag = SafetyTag }, Body));
        card.Children.Add(Typed(new C.TextBlock { Text = failure.Words, TextWrapping = W.TextWrapping.Wrap, Margin = new W.Thickness(0, 4, 0, 0) }, Body));
        if (failure.Done is { } done)                           // what was already written to the project, on screen
            card.Children.Add(Small(done, top: 4));
        if (failure.Next is { } next)
            card.Children.Add(Small(next, top: 4));
        var buttons = new C.WrapPanel { Margin = new W.Thickness(0, 8, 0, 0) };
        if (failure.ActionWords is { } act)
        {
            var again = CauseCardsView.Primary(act, failure.Action == FailureAction.TryAgainWithMoreTime ? _moreTime : _checkAgain);
            again.Margin = new W.Thickness(0, 0, 8, 4);
            buttons.Children.Add(again);
        }
        if (words.Length > 0)
        {
            var copy = CauseCardsView.Link(CheckFailures.CopyDetails, () =>
            {
                try
                {
                    W.Clipboard.SetText(words);
                    Say("The details are copied: paste them into your message to support.");
                }
                catch (System.Runtime.InteropServices.ExternalException)
                {
                    Say("The clipboard is in use by another program: try Copy details again.");
                }
            });
            copy.Margin = new W.Thickness(0, 0, 0, 4);
            copy.VerticalAlignment = W.VerticalAlignment.Center;     // a link beside the one button, on its line
            buttons.Children.Add(copy);
        }
        card.Children.Add(buttons);
        _missing.Children.Add(Banner(PanelStatus.Stopped, StatusLook.ChipBackground(PanelStatus.Stopped), PanelTokens.Line, card, bottom: 6));
        Say("");
    }

    /// <summary>The error card's safety line's tag (the renders find it by it).</summary>
    internal const string SafetyTag = "pane.error.safety";


    /// <summary>The error card's tag (the tests find it by it).</summary>
    internal const string ErrorTag = "pane.error";

    /// <summary>Whether the last thing shown was a failure (the error state).</summary>
    private bool _failed;

    /// <summary>What the panel shows now (CheckFlow.Had): what a cancelled check goes back to.</summary>
    internal PanelHad Had => CheckFlow.Had(_content is not null, _content?.Model is not null, _failed);

    /// <summary>Whether the pane shows a check's results: rows read from an answer, not the Setup form's, the first-time
    /// screen's or "Not checked yet"'s placeholder (no model), nor a failure's card (GOD-227: the closed card's words).</summary>
    internal bool HasResults => _content?.Model is not null && !_failed;

    /// <summary>The results this pane holds, for Check's KeptCheck (FollowedStale is the caller's), or null with none.</summary>
    internal PaneHolds? Held => _content is { } c && !_failed
        ? new PaneHolds(c.Key, c.When, c.Model is not null && c.Missing.Count == 0, c.Model?.Stale is not null, c.NotStated?.Count ?? 0, false)
        : null;

    /// <summary>The kept results shown again, the very content this pane holds (never a copy of an older one): only
    /// while it is still that check's, with rows, not greyed and sent with every fact.</summary>
    internal bool ShowKept(KeptAnswer kept)
    {
        if (_content is not { Model: { Stale: null } } content || _failed || content.Key != kept.Key || content.When != kept.When
            || content.Missing.Count > 0 || content.NotStated is { Count: > 0 })
            return false;
        Show(content);
        return true;
    }

    /// <summary>Check's first-time screen (a project never set up): one short card and one button, "Fill in project
    /// details", which opens Project details at step 1 (<paramref name="fill"/>). Another project's results are taken
    /// down, as the Setup form takes them down (skeptic round 2: left held, an edit to this project greyed and showed
    /// them again under their own name).</summary>
    internal void FirstTime(string project, string key, Action fill)
    {
        _content = new PanelContent(project, DateTime.Now, null, [], 0, new Dictionary<string, string>(), "", "", Key: key);
        if ((_last?.Key ?? _last?.Project) != key)
            _last = null;                                       // another project's results let go
        StaleStrip();
        if (!_checkAgainState.IsRunning)
            HeaderButton();
        _failed = false;
        _detailId = null;
        _placed = [];
        _summary = null;
        _title.Text = PaneWords.HeaderTitle(project);
        _checkingProject = project;
        // Project details: the form's foot holds the one check button; a check running keeps Cancel in the header
        _again.Visibility = PaneWords.HeaderCheckAgain(PaneShows.Setup, _everShown) || _checkAgainState.IsRunning ? W.Visibility.Visible : W.Visibility.Collapsed;
        // the last project's line ("Check done", "Check cancelled") never left under this one (review round 3)
        Say(_checkAgainState.Status(""), announce: true, ifChanged: true);
        _missing.Children.Clear();
        var card = new C.StackPanel { Tag = FirstTimeTag };
        card.Children.Add(Typed(new C.TextBlock { Text = PaneWords.FirstTimeWords, TextWrapping = W.TextWrapping.Wrap }, Body));
        var go = CauseCardsView.Primary(PaneWords.FirstTimeButton, fill);
        go.HorizontalAlignment = W.HorizontalAlignment.Left;
        go.Margin = new W.Thickness(0, 12, 0, 0);
        card.Children.Add(go);
        var frame = new C.Border { Child = card, BorderThickness = new W.Thickness(1), CornerRadius = new W.CornerRadius(4), Padding = new W.Thickness(12, 10, 12, 12) };
        frame.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgSurface);
        frame.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.Line);
        _missing.Children.Add(frame);
        _sub.Text = SetupPages.Title;
        ShowBody(_missingScroll);
        UpdateTabs();
    }

    /// <summary>The first-time card's tag (the renders find it).</summary>
    internal const string FirstTimeTag = "first_time";

    /// <summary>The header button's words (CheckAgainState.Button): "Check" before a check's results were shown, then
    /// "Check again", out of date or not (the redesign: never "Update"). Out of date with nothing waiting it is hidden:
    /// the out-of-date banner's own Check again is the one button (<see cref="StaleStrip"/>).</summary>
    private void HeaderButton()
    {
        var stale = _content is { Model.Stale: not null };
        _again.Content = _checkAgainState.Button(_everShown);
        _again.ClearValue(W.Automation.AutomationProperties.NameProperty);
        // out of date with nothing waiting: the banner's Check again is the one button, the header's hidden; a click
        // waiting or a check running, the header's back ("Checking…", Cancel)
        // and shown again once nothing out of date is held (review round 1: a check that failed over out-of-date results
        // left its error card with no header button)
        if (stale)
            _again.Visibility = _checkAgainState.Busy ? W.Visibility.Visible : W.Visibility.Collapsed;
        else if (_hiddenForStale)
            _again.Visibility = W.Visibility.Visible;
        _hiddenForStale = stale && !_checkAgainState.Busy;
        StaleStrip();
        SaveFootNow();                                          // the foot's Save greyed while a check runs
    }

    /// <summary>The strip pinned under the header (GOD-12 item 5): shown exactly while the results shown are out of date,
    /// "Model changed after 14:32" (PaneWords.StaleStrip), the longer words on hover.</summary>
    private void StaleStrip()
    {
        // never while a check runs: its results are gone from the body then (the progress in their place); while a click
        // waits for Revit the results are still on screen, so the banner stays, its button gone (the header's says
        // "Checking…": one button)
        if (_content is { Model: { Stale: not null } m } c && !_checkAgainState.IsRunning)
        {
            var why = m.StaleKind ?? StaleReason.ModelChanged;
            _staleWords.Text = PaneWords.StaleStrip(why, c.When);
            _staleStrip.ToolTip = PaneWords.StaleWords(why, c.When);
            W.Automation.AutomationProperties.SetName(_staleStrip, _staleWords.Text);
            W.Automation.AutomationProperties.SetName(_staleAgain, CheckWords.StaleName(why, c.When));
            _staleAgain.Visibility = _checkAgainState.Busy ? W.Visibility.Collapsed : W.Visibility.Visible;
            _staleStrip.Visibility = W.Visibility.Visible;
        }
        else
            _staleStrip.Visibility = W.Visibility.Collapsed;
    }

    /// <summary>Whether <see cref="HeaderButton"/> hid the header's button for the out-of-date banner's (so it shows it
    /// again, and only it, once nothing out of date is held).</summary>
    private bool _hiddenForStale;

    /// <summary>The out-of-date banner's Check again's tag (the renders find it by it).</summary>
    internal const string StaleAgainTag = "pane.stale_again";

    /// <summary>The pinned strip's tag (the renders find it by it).</summary>
    internal const string StaleStripTag = "pane.stale_strip";

    /// <summary>A line under the header (a click's result, a problem); empty hides it.</summary>
    internal void Say(string words) => Say(words, announce: true);

    /// <summary>A line under the header that holds Save's warning (<paramref name="whole"/>): room for it whole, never
    /// trimmed at three lines, whether or not a check keeps it (the orchestrator's round on a37647324: a Save that
    /// started no check cut it off).</summary>
    internal void Say(string words, bool whole) => Say(words, announce: true, whole: whole);

    /// <summary>Save's warning for the project <paramref name="project"/> (its key), kept through the check the Save
    /// begins (<see cref="CheckAgainState.Notice"/>).</summary>
    internal void Notice(string? words, string? project) => _checkAgainState.Notice(words, project);

    /// <summary>Whether the line under the header was said whole (Save's warning in it): kept when the same line is said
    /// again.</summary>
    private bool _statusWhole;

    /// <summary>The key of the project the pane shows (its results, Project details or first screen), or null.</summary>
    private string? ShownKey => _content is { } c ? c.Key ?? c.Project : null;

    /// <summary>The line under the header: a live region (GOD-12 item 1), so a screen reader says each new line
    /// (Checking…, Checked 14:32 · no result changed, a problem) without the focus moving; the checker's seconds ticking
    /// aren't announced (<paramref name="announce"/> false). Any other words end "Checked 14:32 · …" (the next action).
    /// <paramref name="ifChanged"/>: a redraw (Show, ShowSetup, EndProgress) says its line again only when the words change, since
    /// the same line redrawn (choosing topics, a cancel) is not news; a click's answer (a refused Save, "Nothing to save
    /// yet", a clipboard retry) is said every time, the same words included (review rounds 2 and 3 of GOD-12 PR 1).</summary>
    private void Say(string words, bool announce, bool ifChanged = false, bool whole = false)
    {
        // Save's warning after every line once the check its Save began has ended (the results' line, a cancel's),
        // never over the progress line, until the next check, write or other results (CheckAgainState.WithNotice:
        // review rounds 1 and 2 of #616: said only before the check, then at each way it could end, it was still
        // overwritten); never as a line alone (review round 3: an empty line, another project's Project details or
        // first screen, came up as the warning; and the end of the check said it alone, then with the results: twice)
        // (and only the project's it was said for: the orchestrator's round on a37647324)
        var shown = ShownKey;
        if (words.Length > 0)
            words = _checkAgainState.WithNotice(words, shown);
        if (_checkedLine is not null && !words.StartsWith(_checkedLine, StringComparison.Ordinal))
            _checkedLine = null;
        var changed = !ifChanged || !string.Equals(_status.Text, words, StringComparison.Ordinal);
        // a line said whole stays whole when said again as it is (a check's end, or Save's, says the line it found)
        whole |= _statusWhole && words.Length > 0 && string.Equals(_status.Text, words, StringComparison.Ordinal);
        _statusWhole = whole;
        _status.Text = words;
        _status.ToolTip = words.Length == 0 ? null : words;
        // Save's warning whole, never trimmed, however narrow the pane (review rounds of #616), its frame bounded at
        // CheckAgainState.WholeLines and scrolling past it; any other line at most three lines
        var lineHeight = 1.4 * PanelTokens.TypeOf(Caption).Size;
        whole |= _checkAgainState.Shows(words, shown);
        _status.MaxHeight = whole ? double.PositiveInfinity : 3 * lineHeight;
        _statusScroll.MaxHeight = whole ? CheckAgainState.WholeLines * lineHeight : double.PositiveInfinity;
        _statusScroll.ScrollToTop();
        _status.Visibility = words.Length == 0 ? W.Visibility.Collapsed : W.Visibility.Visible;
        if (announce && changed && words.Length > 0
            && (W.Automation.Peers.UIElementAutomationPeer.FromElement(_status)
                ?? W.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(_status)) is { } peer)
            peer.RaiseAutomationEvent(W.Automation.Peers.AutomationEvents.LiveRegionChanged);
    }

    private const string Checking = CheckAgainState.Checking;

    /// <summary>Whether a Check again waits or runs: kept across every redraw (a greyed redraw after an edit).</summary>
    private readonly CheckAgainState _checkAgainState = new();

    /// <summary>Ticks the checking line's seconds while the checker works (Revit's thread is free then).</summary>
    private W.Threading.DispatcherTimer? _ticks;

    /// <summary>A click on Check again, queued for Revit's thread: greyed and "Checking…" until Revit takes it
    /// (a double click never queues two). The rows stay as they are (stale ones stale).</summary>
    internal void Busy(bool busy)
    {
        if (!busy)
        {
            EndProgress();
            return;
        }
        _checkAgainState.Start();
        _checkedLine = null;
        Say(Checking);
        HeaderButton();                                         // "Checking…" at once (GOD-12 item 1), greyed till Revit takes it
        _again.IsEnabled = _checkAgainState.Enabled;
        ActionsFollowCheck();
        SetupFootFollows();                                     // the Setup foot greyed too: never a second save or check (GOD-45)
    }

    /// <summary>The Setup form's foot greyed, its clicks ignored, exactly while a check waits or runs
    /// (<see cref="CheckRuns"/>): from Save and check's click until Revit takes it, and back when the check ends or
    /// never begins (EndProgress, on every path: a refused or failed save, a cancel, the checker not answering).</summary>
    private void SetupFootFollows()
    {
        if (_setup is not null)
            _setup.Waiting = CheckRuns;
    }

    /// <summary>A check at <paramref name="stage"/> (CheckFlow), begun at <paramref name="since"/>: its progress line
    /// (CheckWords.Progress), the button Cancel. The earlier results stay as they are until the answer (stale ones
    /// stale, never green; an edit greys them as ever); with none, the header says no results yet. While the checker
    /// works the line counts its seconds (Revit's thread is free then; during the read nothing is drawn).
    /// <paramref name="checking"/>: the project being checked (its document's key), told when the check begins; only its
    /// form shows the topics card (review round 3: never the form on screen, which can be another project's).</summary>
    internal void Progress(CheckStage stage, DateTime since, string? checking = null)
    {
        if (stage == CheckStage.Reading && _stage != CheckStage.Reading)
        {
            _readSince = since;
            _readTook = null;
            _checkerStep = null;
        }
        if (stage == CheckStage.Checking && _stage == CheckStage.Reading)
        {
            _readTook = since - _readSince;
            _checkerStep = null;                                      // the read's last words never shown under the check
        }
        if (stage == CheckStage.Checking)
            _checkSince = since;
        _stage = stage;
        var began = !_checkAgainState.Busy;
        if (!_checkAgainState.IsRunning)
            _preview.Began(checking);                           // the document checked, never the form on screen (review round 3)
        _checkAgainState.Running(CheckWords.Progress(stage, DateTime.Now - since) ?? Checking);
        Say(_checkAgainState.Line);
        _again.Content = CheckWords.Button(stage);
        _again.ClearValue(W.Automation.AutomationProperties.NameProperty);   // Cancel: its words are its name
        _again.Visibility = W.Visibility.Visible;
        _again.IsEnabled = _checkAgainState.Enabled;
        SaveFootNow();                                          // no second check from the foot's Save while one runs
        SetupFootFollows();                                     // nor from the Setup form's (GOD-45)
        if (began)
            ActionsFollowCheck();                               // a check begun without a click (Save's own): greyed too
        // the progress as a card where the architect is looking (the intuitive pane, change 12): in the empty body
        // (with the welcome under it on a first run), or in the Setup form's foot; over results, the results go and the
        // card takes their place on the Results tab (the redesign's "Check running": never shown greyed as "being
        // replaced"; a cancel brings them back, marked out of date)
        StaleStrip();                                           // the out-of-date banner gone with the results
        if (_content is null)
        {
            _sub.Text = CheckingNoResults;
            Welcome(_checkAgainState.Line);
            Say("");
        }
        else if (!ShowsSetup && ReferenceEquals(_bodyHost.Child, _missingScroll)
                 && _missing.Children.OfType<C.Border>().Any(b => b.Child is C.StackPanel { Tag: NotCheckedTag }))
        {
            ProgressBody();                                     // "Not checked yet"'s Check: the progress in its place, its button gone (review round 1)
            Say(_checkAgainState.Line);
        }
        else if (ShowsSetup && stage == CheckStage.Reading && !ReferenceEquals(_formBehind, _content))
        {
            // a check begun from Project details (Check, Save and check): the Results tab at once, the progress there
            // (GOD-21 idea 3: Check selects Results), the last results under it when held, else the progress card
            _formBehind = _content;
            var key = _content is { } c ? c.Key ?? c.Project : null;
            if (_last is { } last && key is not null && (last.Key ?? last.Project) == key)
                _content = last;                                // held for the tab and a cancel, never drawn while it runs
            ProgressBody();
            Say("");                                            // the card says the progress: not the line under the header too
            UpdateTabs();
        }
        else if (!ShowsSetup)
        {
            ProgressBody();                                     // over results: they go, the progress in their place
            Say("");
        }
        else
        {
            // Project details opened again while the check runs: its progress over the form, as before
            var card = Progressing();
            card.Margin = new W.Thickness(12, 8, 12, 12);
            _setupFoot.Child = card;
            ProgressOverSetup();
        }
        _ticks?.Stop();
        if (stage != CheckStage.Checking)
            return;
        _ticks = new W.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _ticks.Tick += (_, _) =>
        {
            if (!_checkAgainState.IsRunning)
                return;
            var showing = _status.Text == _checkAgainState.Line;
            _checkAgainState.Running(CheckWords.Checking(DateTime.Now - since));
            if (showing)
                Say(_checkAgainState.Line, announce: false);        // the seconds ticking: not read out each second
            DrawSteps();
        };
        _ticks.Start();
    }

    /// <summary>The Setup form while a check runs, its progress card in the form's foot: the card at the top, where the
    /// results' progress is (change 12: one thing on screen while waiting), the form under it read only below its tabs,
    /// which stay usable (SetupView.ReadOnly: GOD-7), on whichever tab, and Cancel in the header. Called again whenever the form is shown anew during the check (Save's
    /// own write reads the facts again, and so does an edit in Revit: the form then came back with the card at its foot
    /// and no Cancel, 2026-12-02); the form comes back as it was when the check ends (cancelled, or a fact still
    /// missing).</summary>
    private void ProgressOverSetup()
    {
        C.DockPanel.SetDock(_setupFoot, C.Dock.Top);
        // the form under the progress while the check runs, on whichever tab, to look at (GOD-7): read only, its tabs
        // still usable (before, the whole form was disabled, its tabs too, so they did nothing when clicked)
        FillSetupScroll();
        if (_setup is not null)
            _setup.ReadOnly = true;
        _again.Content = CheckWords.Button(_stage);
        _again.ClearValue(W.Automation.AutomationProperties.NameProperty);   // Cancel: its words are its name
        _again.Visibility = W.Visibility.Visible;
        _again.IsEnabled = _checkAgainState.Enabled;
        _exportButton.IsEnabled = ExportEnabled;                  // nothing exported while a check runs
        Say("");                                            // the card says the progress: not the line under the header too
    }

    /// <summary>The check ended (shown, failed, cancelled) or never began: the button Check again, usable, and the
    /// line a redraw held meanwhile (or a failure's words) shown.</summary>
    internal void EndProgress(bool cancelled = false)
    {
        _ticks?.Stop();
        _ticks = null;
        _ended = _checkAgainState.Busy;                         // a check ended: the results shown next say "Checked 14:32 · …"
        Say(_checkAgainState.Stop(_status.Text), announce: true, ifChanged: true);   // what the check's redraw had to say, or a failure's words: said only when new (an idle redraw)
        HeaderButton();                                         // "Check" until a check's results were shown, then "Check again" (out of date: the banner's)
        _again.IsEnabled = _checkAgainState.Enabled;
        _exportButton.IsEnabled = ExportEnabled;                  // nothing exported while a check runs
        _progressCard = null;
        _stage = CheckStage.Idle;
        if (!cancelled)
            _formBehind = null;                                 // the check over (a cancel's Restore, next, uses it and lets go)
        _preview.Ended();                                       // no check runs: no form shows the topics card
        ActionsFollowCheck();                                   // Save, Summary and Excel back as the results stand
        C.DockPanel.SetDock(_setupFoot, C.Dock.Bottom);
        FillSetupScroll();                                      // the form back as it was (no check runs)
        if (_setup is not null)
            _setup.ReadOnly = false;
        SetupFootFollows();                                     // the Setup foot usable again (GOD-45)
        if (ShowsSetup && _setup is not null)
            _setupFoot.Child = _setup.Footer;                   // the form's own foot back
        if (_content is null && _sub.Text == CheckingNoResults)
        {
            _sub.Text = _failed ? "Not checked" : PaneWords.NotCheckedYet;
            if (!_failed)
                Welcome();                                      // the progress card gone, the welcome as it was
        }
        if (_content is null && !_failed)
            _again.Visibility = PaneWords.HeaderCheckAgain(PaneShows.Welcome, _everShown) ? W.Visibility.Visible : W.Visibility.Collapsed;
        SummaryHeader();                                        // on the summary: its footer's the one check button
    }

    /// <summary>A check ended with nothing sent (a fact still missing): the pick made while it read is forgotten, as on a
    /// cancel or a failure; no results of that check will come to use it (review round 4).</summary>
    internal void NothingSent() => _preview.Forget();

    /// <summary>A cancelled check: back to what the panel showed before it (CheckFlow.Cancel's <paramref name="had"/>):
    /// the earlier results, marked stale (never shown as the new ones: CheckWords.CancelledStale), the earlier list of
    /// what to fill in, or the empty or error state; then why (<paramref name="why"/>, or CheckWords.Cancelled).</summary>
    internal void Restore(PanelHad had, string? why)
    {
        // what is actually restored (CheckFlow.Restored), and its words: never "the results below" with none below
        _ended = false;                                         // cancelled: the earlier results never say "Checked"
        _preview.Forget();                                      // cancelled: the pick made while it ran applies to no later check
        if (_formBehind is { } form && _setupPage is not null)
        {
            // a check begun from Project details (the pane moved to Results): back to the form as it was, whatever the
            // Results tab showed meanwhile; the results kept read as the cancelled check's earlier ones (review round 1:
            // the form never came back, and held results were wiped)
            _formBehind = null;
            if (_last is { Model: { Stale: null } kept } held)
                _last = held with { Model = ResultRows.Stale(kept, held.When, CheckWords.CancelledStale(held.When), StaleReason.Cancelled), MarksAdded = 0, ClearWords = "" };
            if (!ReferenceEquals(_bodyHost.Child, _setupPage))
            {
                _content = form;
                ShowBody(_setupPage);
                FillSetupScroll();
            }
            _sub.Text = _everShown ? SetupPages.Title : PaneWords.NotCheckedYet;   // never "Checking…" left over the form
            SummaryHeader();                                    // back on the summary: its footer's the one check button
            UpdateTabs();
            Say(why ?? CheckWords.Cancelled(PanelHad.Missing));
            return;
        }
        var restored = CheckFlow.Restored(had, Had);
        switch (restored)
        {
            case PanelHad.Results when _content is { Model: { } model } content:
                // greyed already for a doubted district: its words kept (it, not the cancel, is what to act on)
                Show(model.StaleKind == StaleReason.ZoneDoubted ? content
                     : content with { Model = ResultRows.Stale(model, content.When, CheckWords.CancelledStale(content.When), StaleReason.Cancelled), MarksAdded = 0, ClearWords = "" });
                break;
            case PanelHad.Missing:
                // the results kept behind the form read as the cancelled check's earlier ones, never as current
                if (_last is { Model: { Stale: null } kept } last)
                    _last = last with { Model = ResultRows.Stale(kept, last.When, CheckWords.CancelledStale(last.When), StaleReason.Cancelled), MarksAdded = 0, ClearWords = "" };
                if (_content is { Model: null, Missing.Count: 0 } notChecked && !ShowsSetup)
                    NotChecked(notChecked.Project, notChecked.Key ?? notChecked.Project);   // "Not checked yet" again, never an empty list (review round 1)
                else if (_content is { Model: null } missing && !ShowsSetup)
                {
                    // what to fill in, as it was (the progress took its place); drawn here, never through Show, which
                    // would let go of the results kept for the Results tab
                    _placed = [];
                    _missing.Children.Clear();
                    ShowMissing(missing.Missing);
                    _missing.Children.Add(Small(missing.Files, top: 8));
                    _sub.Text = SubWords(missing);
                    ShowBody(_missingScroll);
                    Relayout();
                }
                break;
            default:
                Failed(null);                               // the empty or error state: no rows
                if (restored == PanelHad.Nothing)
                    _failed = false;
                break;
        }
        Say(why ?? CheckWords.Cancelled(restored));
    }

    private void ShowMissing(IReadOnlyList<string> missing)
    {
        _missing.Children.Add(Banner(PanelStatus.Review, PanelTokens.StatusReviewFill, PanelTokens.StatusReview,
                                     Typed(new C.TextBlock { Text = "Nothing was checked: fill these in first", TextWrapping = W.TextWrapping.Wrap },
                                           "type.title"), bottom: 6));
        foreach (var m in missing)
            _missing.Children.Add(new C.TextBlock { Text = "• " + m, TextWrapping = W.TextWrapping.Wrap, Margin = new W.Thickness(0, 0, 0, 6) });
        _missing.Children.Add(SetUpButton());
    }

    /// <summary>"Set up the facts": the Setup form for the project shown.</summary>
    private C.Button SetUpButton()
    {
        var open = new C.Button
        {
            Content = "Open project details", Padding = new W.Thickness(10, 3, 10, 3), Margin = new W.Thickness(0, 4, 0, 4),
            HorizontalAlignment = W.HorizontalAlignment.Left,
        };
        open.Click += (_, _) => _setUp();
        return open;
    }

    // ---- the Setup form (SetupView; docs/decisions/2026-11-22_setup_form.md) ---------------------------------

    private SetupView? _setup;

    /// <summary>The project being checked: CheckPreview keeps which document the check runs on (no topics card is drawn
    /// any more: GOD-7, Ben 2026-12-07, no phase).</summary>
    private readonly CheckPreview _preview = new();

    /// <summary>The notice the Setup form was last shown with (ShowSetup: a new one opens the form at its top).</summary>
    private string? _setupNotice;

    /// <summary>The Setup form's scroll filled: the form, on whichever tab, always in view, a check running or not
    /// (GOD-7: the Setup facts can be looked at while the check runs, read only, its tabs usable: SetupView.ReadOnly). No
    /// topics card is drawn in its place any more (no phase).</summary>
    private void FillSetupScroll()
    {
        if (_setupScroll is null)
            return;
        var holds = CheckPreview.Holds(_checkAgainState.IsRunning, card: false, _setup?.ShowsCodes == true);
        if (_setup is not null && _setup.Parent is C.Panel panel)
            panel.Children.Remove(_setup);
        _setupScroll.Content = holds == SetupHolds.Form ? _setup : null;
        _setupScroll.Visibility = holds == SetupHolds.Form ? W.Visibility.Visible : W.Visibility.Collapsed;
    }

    private C.ScrollViewer? _setupScroll;

    /// <summary>Whether the Setup form is what the pane shows.</summary>
    internal bool ShowsSetup => _setupPage is not null && ReferenceEquals(_bodyHost.Child, _setupPage);

    private C.DockPanel? _setupPage;
    private readonly C.Border _setupFoot = new();

    /// <summary>The gap kept under the Setup form's tabs (<see cref="SetupView.Gap"/>) so the control just used, and the
    /// rows above it, never move when what was above them went away at the top of the view (<see cref="PaneScroll.Keep(double, double, double, double, double)"/>);
    /// none when the form is shown anew.</summary>
    private double _setupPad;

    /// <summary>The spacer kept under the Setup form (<see cref="SetupView.BottomGap"/>) so the control just used never
    /// moves when rows below it went away with the view scrolled to the end; none when the form is shown anew.</summary>
    private double _setupBelow;

    /// <summary>The Setup form in place of the results: "what to fill in" for a cancelled check to go back to (its
    /// content has no rows, as the missing state's: CheckFlow.Had says Missing).</summary>
    internal void ShowSetup(string project, SetupScreen screen, SetupDraft draft, SetupHandlers handlers, string? notice, HashSet<string> open,
                            string? key = null, bool fresh = false)
    {
        // the same project's form shown anew on the same tab with the same notice (a write read its facts again: Accept,
        // Select, a value set in Revit): kept where it was scrolled (GOD-7 item 5: Accept on the escape openings or exit
        // doors line sent it to the top). Opened afresh (another tab, a new notice: a check refused, Mark facts): its top,
        // where the notice says why (review round 1 of the GOD-7 Setup)
        // (round 3: a check refused again with the same notice is opened afresh too, SetupFlow.Show's fresh, so the notice
        // saying why is in view; the kept offset less the gap under the tabs, which the form shown anew no longer has)
        // (round 4: the notice compared is the one the form shows, which RedrawSetup keeps too; a notice that went away,
        // the refusal settled by the write itself, keeps the place: only a new notice opens at the top)
        var sameView = !fresh && ShowsSetup && _setup is not null && (notice is null || notice == _setupNotice)
                       && _setup.Page == SetupPages.Of(open);
        var kept = PaneScroll.KeptOnShow(sameView, _content is { } was ? was.Key ?? was.Project : null, key ?? project,
                                         PaneScroll.Release(_setupScroll?.VerticalOffset ?? 0, _setupPad));
        _setupNotice = notice;
        _formBehind = null;
        // the results stay behind the form for the Results tab (GOD-21 idea 3), only this project's
        if ((_last?.Key ?? _last?.Project) != (key ?? project))
            _last = null;
        // the project's identity kept with the form (a topic picked while its check runs is that project's only: review round 1)
        _content = new PanelContent(project, DateTime.Now, null, [], 0, new Dictionary<string, string>(), "", "", Key: key);
        StaleStrip();                                           // the form: no results, no strip
        if (!_checkAgainState.IsRunning)
            HeaderButton();
        _failed = false;
        _detailId = null;
        _placed = [];
        _summary = null;
        // Project details: the form's foot holds the one check button; a check running keeps Cancel in the header
        _again.Visibility = PaneWords.HeaderCheckAgain(PaneShows.Setup, _everShown) || _checkAgainState.IsRunning ? W.Visibility.Visible : W.Visibility.Collapsed;
        _again.IsEnabled = _checkAgainState.Enabled;
        _exportButton.IsEnabled = ExportEnabled;                  // nothing exported while a check runs
        _title.Text = PaneWords.HeaderTitle(project);
        _sub.Text = _everShown ? SetupPages.Title : PaneWords.NotCheckedYet;
        _checkingProject = project;
        Say(_checkAgainState.Status(""), announce: true, ifChanged: true);   // a redraw
        _setupScroll = new C.ScrollViewer
        {
            VerticalScrollBarVisibility = C.ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = C.ScrollBarVisibility.Disabled,
        };
        var setupScroll = _setupScroll;
        // the gap a choice kept (PaneScroll.Keep) given back once no click is pending: the pointer gone from the form, or
        // the wheel turned (review round 1: at the top of a form that fits, it was never given back)
        setupScroll.MouseLeave += (_, _) => ReleaseGap();
        setupScroll.PreviewMouseWheel += (_, _) => ReleaseGap();
        setupScroll.PreviewMouseWheel += (_, e) => Wheel(setupScroll, e);
        // the form scrolls; its one action (SetupView.Footer) is pinned at the pane's foot (the intuitive pane, change 3)
        var page = new C.DockPanel();
        if (_setupFoot.Parent is C.Panel before)
            before.Children.Remove(_setupFoot);                 // the form shown again (the facts read again): one foot
        C.DockPanel.SetDock(_setupFoot, C.Dock.Bottom);
        page.Children.Add(_setupFoot);
        page.Children.Add(_setupScroll);
        _setupPage = page;
        ShowBody(page);
        _setupPad = 0;                                          // shown anew: no gap kept from an earlier form
        _setupBelow = 0;
        RedrawSetup(screen, draft, handlers, notice, open, force: true);
        if (kept is { } at)
        {
            setupScroll.ScrollToVerticalOffset(at);
            // laid out now, so the offset is the form's at once: a write shows the form anew twice before WPF lays it out
            // (the write's own read, then Revit's DocumentChanged read), and the second kept the new scroll's 0, sending
            // the form to its top (live in Revit, 2026-12-08: the code edition written)
            setupScroll.UpdateLayout();
        }
        if (_checkAgainState.IsRunning)
        {
            // shown anew while a check runs (Save's own write reads the facts again): its progress stays on top, with
            // Cancel, as Progress put it (a card made here when the check began over another screen)
            var card = _progressCard;
            if (card is null || card.Parent is not null && !ReferenceEquals(card.Parent, _setupFoot))
            {
                card = Progressing();
                card.Margin = new W.Thickness(12, 8, 12, 12);
            }
            _setupFoot.Child = card;
            ProgressOverSetup();
        }
        Relayout();
        UpdateTabs();
    }

    /// <summary>The Project details summary has one check button, its footer's (the redesign's "Summary": Start check
    /// and "Check again" sat on one screen): the header's is hidden there while nothing waits or runs (a click waiting
    /// says "Checking…" there, a check running Cancel), and shown again as Project details shows it on any other page
    /// (review round 1: Edit from the summary left every step page with no check button).</summary>
    private void SummaryHeader()
    {
        if (!ShowsSetup || _checkAgainState.Busy || _setup is null)
            return;
        _again.Visibility = _setup.Page == SetupPage.Summary ? W.Visibility.Collapsed
            : PaneWords.HeaderCheckAgain(PaneShows.Setup, _everShown) ? W.Visibility.Visible : W.Visibility.Collapsed;
    }

    /// <summary>The form drawn again at the same scroll position; only while it is shown (never over results). The
    /// control just used (a Yes / No clicked, a box where Enter was pressed) stays where it was on screen, and keeps the
    /// keyboard: the form is made anew on every choice, and what changed above it (a banner gone, a fact moved into or
    /// out of the steps, a line of help) would otherwise move every row under the pointer, so a quick second click
    /// landed on another row (reported 2026-11-29).</summary>
    /// <remarks>A Yes / No tap's redraw (<see cref="SetupView.InPlace"/>, GOD-52) waits: the tap is already shown in place
    /// (the switch, its arrow, the topic's count, the footer), and the form is drawn whole once the pane has painted it, at
    /// the dispatcher's Loaded priority: after its render, before any input, so no click ever lands on the form drawn
    /// before. Only the latest one asked for is drawn, and any other draw (a page, Save's, the form shown anew) takes its
    /// place. The draft it draws is the one already changed: nothing about what is saved, or when, changes.</remarks>
    internal void RedrawSetup(SetupScreen screen, SetupDraft draft, SetupHandlers handlers, string? notice, HashSet<string> open, bool force = false)
    {
        if (_setupScroll is null || !force && !ShowsSetup)
            return;
        if (!force && _setup is { InPlace: true })
        {
            Action later = null!;
            later = () =>
            {
                if (!ReferenceEquals(_setupLater, later))
                    return;                                     // drawn since, or a later tap's draw waits
                _setupLater = null;
                RedrawSetup(screen, draft, handlers, notice, open);
            };
            _setupLater = later;
            SetupRedrawsWaited++;
            Dispatcher.BeginInvoke(later, System.Windows.Threading.DispatcherPriority.Loaded);
            return;
        }
        _setupLater = null;
        SetupRedraws++;
        var offset = _setupScroll.VerticalOffset;
        var anchor = SetupAnchor(_setup, _setupScroll);
        SetupPage? tab = _setup?.Page;
        var list = _setup?.ListKey;
        _setup = new SetupView(screen, draft, handlers, notice, open, checkedBefore: _everShown) { ReadOnly = _checkAgainState.IsRunning, Waiting = CheckRuns };
        SummaryHeader();
        _setupNotice = notice;                                  // the notice the form shows (ShowSetup compares it)
        // a list's page opened or closed on step 3 is another screen too: at its top (GOD-21's list pages)
        var otherPage = tab is { } was && (was != _setup.Page || list != _setup.ListKey);
        if (otherPage)
        {
            _setupPad = 0;                                      // another screen: its page starts at the top, no gap
            _setupBelow = 0;
            offset = 0;                                         // at its top, its step line and question in view (GOD-21:
            anchor = null;                                      // Continue and Back are in the footer, never in the form)
        }
        _setup.Gap = _setupPad;                                 // the gap kept from the redraw before, until given back
        _setup.BottomGap = _setupBelow;
        // the scroll holds the form, on whichever tab, a check running or not (FillSetupScroll: GOD-7, no topics card)
        FillSetupScroll();
        if (!_checkAgainState.IsRunning)                        // while a check runs, its progress holds the foot
            _setupFoot.Child = _setup.Footer;
        _setupScroll.ScrollToVerticalOffset(offset);
        if (anchor is { } a)
        {
            _setupPad = KeepAnchor(_setup, _setupScroll, a, _setupPad);
            _setupBelow = _setup.BottomGap;
        }
    }

    /// <summary>The gap under the Setup form's tabs taken away, the view scrolled up by as much so the rows stay where
    /// they are (PaneScroll.Release); at the form's top they move up once, with the pointer away from them.</summary>
    internal void ReleaseGap()
    {
        if (_setup is null || _setupScroll is null || _setupPad <= 0 && _setupBelow <= 0)
            return;
        var to = PaneScroll.Release(_setupScroll.VerticalOffset, _setupPad);
        _setupPad = 0;
        _setup.Gap = 0;
        _setupBelow = 0;                                        // the spacer under the form too: the view ends at the form's end
        _setup.BottomGap = 0;
        _setupScroll.UpdateLayout();
        _setupScroll.ScrollToVerticalOffset(to);
        // the scroll only queued: laid out now, so a wheel turn that gave the gap back scrolls on from the released
        // offset, never from the old one (review round 2 of #434: the rows jumped by the gap), as KeepAnchor does
        _setupScroll.UpdateLayout();
    }

    /// <summary>A Yes / No tap's redraw waiting to be drawn (<see cref="RedrawSetup"/>), or null.</summary>
    private Action? _setupLater;

    /// <summary>The Setup form drawn whole (a new form), and the taps' redraws put off till after the paint, in this
    /// pane so far (the renders count them: GOD-52, a tap draws nothing whole in its click).</summary>
    internal int SetupRedraws { get; private set; }
    internal int SetupRedrawsWaited { get; private set; }

    /// <summary>A Yes / No tap's redraw is waiting (<see cref="RedrawSetup"/>).</summary>
    internal bool SetupRedrawWaits => _setupLater is not null;

    /// <summary>A control of the Setup form by its accessible name and kind, where it was in the scrolled view, whether
    /// it had the keyboard, and a box's cursor and selection.</summary>
    internal sealed record SetupAnchorAt(string Name, Type Kind, double Top, bool Focused, int SelectionStart, int SelectionLength);

    /// <summary>The form's control the architect is using: the one with the keyboard (a click gives it), else the one
    /// under the pointer; by its accessible name (each of the form's Yes, No, boxes and lists has its own, and the same
    /// in the form drawn again), with where it is in the scrolled view. Only a control at least partly on screen
    /// (<see cref="PaneScroll.OnScreen"/>): the keyboard stays on a control the wheel has scrolled away, and putting it
    /// back would scroll the view back to it (review round 1); then the one under the pointer; else none.</summary>
    internal static SetupAnchorAt? SetupAnchor(SetupView? form, C.ScrollViewer scroll)
    {
        if (form is null || !form.IsVisible)
            return null;
        // the control whose choice drew the form again, first: a dropdown's choice leaves the keyboard and the pointer
        // in its list, outside the form (Europa's recording, 2026-12-02: the form moved under the next click)
        if (form.Used is C.Control used && used.IsVisible && IsWithin(used, form)
            && W.Automation.AutomationProperties.GetName(used) is { Length: > 0 } usedName)
        {
            var at = used.TranslatePoint(new W.Point(0, 0), scroll).Y;
            if (PaneScroll.OnScreen(at, used.ActualHeight, scroll.ViewportHeight))
                return new SetupAnchorAt(usedName, used.GetType(), at, used.IsKeyboardFocusWithin,
                                         (used as C.TextBox)?.SelectionStart ?? 0, (used as C.TextBox)?.SelectionLength ?? 0);
        }
        foreach (var (start, focused) in new[] { (I.Keyboard.FocusedElement as W.DependencyObject, true), (I.Mouse.DirectlyOver as W.DependencyObject, false) })
            for (var d = start; d is not null && !ReferenceEquals(d, form); d = d is W.Media.Visual ? M.VisualTreeHelper.GetParent(d) : W.LogicalTreeHelper.GetParent(d))
                if (d is C.Control c && c.TemplatedParent is null && W.Automation.AutomationProperties.GetName(c) is { Length: > 0 } name && c.IsVisible
                    && IsWithin(c, form))
                {
                    var top = c.TranslatePoint(new W.Point(0, 0), scroll).Y;
                    // any part of it showing, at either edge alike (review round 2: a box half cut off at the top lost
                    // the keyboard, one a pixel inside the bottom kept it)
                    if (!PaneScroll.OnScreen(top, c.ActualHeight, scroll.ViewportHeight))
                        break;
                    var box = c as C.TextBox;
                    return new SetupAnchorAt(name, c.GetType(), top, focused, box?.SelectionStart ?? 0, box?.SelectionLength ?? 0);
                }
        return null;
    }

    /// <summary>The same control in the form drawn again put back where it was on screen (and given the keyboard, if
    /// it had it, a box its cursor and selection too: a new box's cursor is at its start, and the next key typed went
    /// in front of the value, review round 1); nothing moves when the form has no such control now. When more went away
    /// above it than the view was scrolled, a gap under the form's tabs holds it (and the rows above it) where it was
    /// (<see cref="PaneScroll.Keep(double, double, double, double, double)"/>); returns the gap now kept (<paramref name="pad"/>: the one the form was made with).</summary>
    internal static double KeepAnchor(SetupView form, C.ScrollViewer scroll, SetupAnchorAt anchor, double pad = 0)
    {
        scroll.UpdateLayout();
        var same = Descendants(form).OfType<C.Control>().FirstOrDefault(c => c.GetType() == anchor.Kind && c.TemplatedParent is null && c.IsVisible
                                                                            && W.Automation.AutomationProperties.GetName(c) == anchor.Name);
        if (same is null)
            return pad;
        var (to, kept, below) = PaneScroll.Keep(anchor.Top, same.TranslatePoint(new W.Point(0, 0), scroll).Y, scroll.VerticalOffset, scroll.ExtentHeight - scroll.ViewportHeight, pad, form.BottomGap);
        if (Math.Abs(kept - form.Gap) > 0.5 || Math.Abs(below - form.BottomGap) > 0.5)
        {
            form.Gap = kept;
            form.BottomGap = below;                             // rows gone below with the view at the end: a spacer holds them
            scroll.UpdateLayout();
        }
        if (Math.Abs(to - scroll.VerticalOffset) > 0.5)
        {
            scroll.ScrollToVerticalOffset(to);
            scroll.UpdateLayout();
        }
        if (!anchor.Focused)
            return kept;
        same.Focus();
        if (same is C.TextBox box)
        {
            var start = Math.Min(anchor.SelectionStart, box.Text.Length);
            box.Select(start, Math.Min(anchor.SelectionLength, box.Text.Length - start));
        }
        // the keyboard given back brings a control partly out of view fully into it (WPF's BringIntoView on focus),
        // which would undo the place just kept: the kept offset again, after it (review round 3)
        scroll.ScrollToVerticalOffset(to);
        scroll.UpdateLayout();
        return kept;
    }

    private static bool IsWithin(W.DependencyObject d, W.DependencyObject root)
    {
        for (var p = d; p is not null; p = p is W.Media.Visual ? M.VisualTreeHelper.GetParent(p) : W.LogicalTreeHelper.GetParent(p))
            if (ReferenceEquals(p, root))
                return true;
        return false;
    }

    /// <summary>The mouse wheel over one of the pane's scrolling views: <see cref="PaneScroll.WheelPixels"/> a turn,
    /// whatever is under the pointer (a box, a list of choices, a button), so it never stops on a control or turns a
    /// list's choice by itself; an open dropdown keeps its own wheel.</summary>
    internal static void Wheel(C.ScrollViewer? scroll, I.MouseWheelEventArgs e)
    {
        if (e.Handled || scroll is null || I.Mouse.Captured is C.ComboBox { IsDropDownOpen: true })
            return;
        e.Handled = true;
        if (scroll.ScrollableHeight <= 0)
            return;
        var to = scroll.VerticalOffset + PaneScroll.WheelPixels(e.Delta, W.SystemParameters.WheelScrollLines, scroll.ViewportHeight);
        scroll.ScrollToVerticalOffset(Math.Clamp(to, 0, scroll.ScrollableHeight));
    }

    // ---- the list ------------------------------------------------------------------------------------------

    /// <summary>The filter chips, one pressed: the count bar's kinds (ResultList.Chips), each with its glyph (the
    /// clock once stale).</summary>
    private void Chips(bool stale)
    {
        _chips.Children.Clear();
        // the calm pane: the phase menu, By code and Search are under Details (CalmPane), never a line above the verdict
        _chips.Visibility = Calm ? W.Visibility.Collapsed : W.Visibility.Visible;
        if (Calm)
            return;
        if (_content?.Model?.Views is not null)
        {
            // the code menu (Ben, 2026-12-01): every code that applies is checked, and the menu filters what is listed
            // by the check sets (All codes, each phase, each set), never a starting choice
            if (_content.Model.Views.Sets is { } sets)
            {
                _chips.Children.Add(CodeMenuBox(sets));
                _chips.Children.Add(new C.Border { Width = 4000, Height = 0 });     // the views' switch on a line of its own
            }
            // the switch: Topics (the default) and By code with check sets, What to fix and By code without; filters go
            // (change 20), Search stays
            _filter = ListFilter.All;
            foreach (var view in ResultViewList.SwitchFor(_content.Model.Views.Sets is not null))
            {
                var b = new ClickToggle
                {
                    Content = Typed(new C.TextBlock { Text = ResultViewList.Words(view) }, Caption), IsChecked = view == _view,
                    Padding = new W.Thickness(9, 2, 9, 2), Margin = new W.Thickness(0, 0, 0, 4),
                    ToolTip = view switch
                    {
                        ResultsViewKind.Topics => "The results by topic, in your order of the topics (drag them on Reorder or change topics)",
                        ResultsViewKind.Chapters => "The results by the code's chapters and clauses, in the code's order",
                        ResultsViewKind.WhatToFix => "The results grouped by what you can do next",
                        _ => "Every part of the code, checked or not, in its order",
                    },
                };
                W.Automation.AutomationProperties.SetName(b, ResultViewList.Words(view));
                b.Click += (_, _) => UseView(view);
                _chips.Children.Add(b);
            }
            _chips.Children.Add(SearchToggle(new W.Thickness(8, 0, 0, 4)));
            return;
        }
        foreach (var chip in ResultList.Chips(_placed, stale))
        {
            // each filter says how many results it shows (the intuitive pane, change 7)
            W.UIElement words = Typed(new C.TextBlock { Text = $"{chip.Words} {PaneWords.FilterCount(_placed, chip.Filter)}", VerticalAlignment = W.VerticalAlignment.Center }, Caption);
            var button = new ClickToggle
            {
                Content = chip.Status is { } s ? WithGlyph(s, words, size: 11) : words, IsChecked = chip.Filter == _filter,
                Padding = new W.Thickness(7, 1, 8, 1), Margin = new W.Thickness(0, 0, 4, 4),
                ToolTip = chip.Filter switch
                {
                    ListFilter.All => "Every result",
                    ListFilter.Fails => "Only what does not comply",
                    ListFilter.Review => "What needs review, is for architect review, or isn't checked",
                    _ => "Only what complies or doesn't apply",
                },
            };
            var filter = chip.Filter;
            button.Click += (_, _) =>
            {
                _filter = filter;
                foreach (var b in _chips.Children.OfType<C.Primitives.ToggleButton>().Where(b => !Equals(b.Tag, SearchTag)))
                    b.IsChecked = ReferenceEquals(b, button);
                Relayout();
            };
            _chips.Children.Add(button);
        }
        _chips.Children.Add(SearchToggle(new W.Thickness(0, 0, 4, 4)));
    }

    private C.Primitives.ToggleButton SearchToggle(W.Thickness margin)
    {
        var search = new ClickToggle
        {
            Content = Typed(new C.TextBlock { Text = "Search" }, Caption), Padding = new W.Thickness(7, 1, 8, 1), Margin = margin,
            ToolTip = "Search rules, sections and elements (Ctrl+F)", IsChecked = _searchBox?.Visibility == W.Visibility.Visible, Tag = SearchTag,
        };
        W.Automation.AutomationProperties.SetName(search, "Search");
        search.Click += (_, _) =>
        {
            ShowSearch(search.IsChecked == true);
            if (search.IsChecked == true)
                _search.Focus();
        };
        return search;
    }

    /// <summary>The switch (change 17): the view shown, remembered for this project.</summary>
    internal void UseView(ResultsViewKind view)
    {
        _view = view;
        if (_content?.Key is { } key)                             // by the document's identity, never its title
            Views.Set(key, view);
        Chips(Stale);
        Relayout();
    }

    /// <summary>The results view shown (the renders read it).</summary>
    internal ResultsViewKind ViewShown => _view;

    /// <summary>Whether a group, card or fold of the list is open (the renders read it).</summary>
    internal bool IsOpenKey(string key) => _openView.Contains(key);

    /// <summary>A group, card or node opened or folded (UI polish PR 3); a topic opened is the one the architect is in
    /// (a check again lands back on it).</summary>
    public void ToggleOpen(string key)
    {
        // a filter button (the one tree, 2026-12-14): one filter at a time; pressed again, or All, shows everything
        if (PaneTree.FilterFromKey(key) is { } pressed)
        {
            PaneTree.Choose(_openView, PaneTree.Pressed(PaneTree.FilterOf(_openView), pressed));
            var keyboard = _list.IsKeyboardFocusWithin;
            Relayout();
            // the list drawn again took the button pressed with it: the keyboard back on that button (review round 2)
            if (keyboard)
                FocusFilter(pressed);
            return;
        }
        if (!_openView.Remove(key))
        {
            _openView.Add(key);
            if (key.StartsWith("topic:", StringComparison.Ordinal) && _content is { } c)
                _topicIn[c.Key ?? c.Project] = key;
        }
        Relayout();
    }

    // ---- the topics, in the architect's order (docs/decisions/2026-12-04_check_first_topics.md, PR 3) ----------------

    // per project, the topic the architect was last in (a check again lands back on it); and the one to scroll to
    private readonly Dictionary<string, string> _topicIn = new(StringComparer.Ordinal);
    private string? _landOn;

    /// <summary>"Next topic": the next topic opened and the keyboard on it; the one left stays open, unfinished as it is
    /// (topics are never gates: its badge stays until it is fixed).</summary>
    public void NextTopic(string from, string to)
    {
        _openView.Add(to);
        if (_content is { } c)
            _topicIn[c.Key ?? c.Project] = to;
        Relayout();
        var at = _items.FindIndex(i => i is TopicItem t && t.Entry.Key == to);
        if (at >= 0)
        {
            _list.ScrollIntoView(_items[at]);
            FocusEntry(at);
        }
    }

    /// <summary>"Reorder or change topics": the card again, ticked and ordered as the choice shown.</summary>
    public void ChooseTopics()
    {
        if (_content is not { Model.Views.Sets: { } sets } content)
            return;
        var key = content.Key ?? content.Project;
        _choosingAgain = key;
        _firstDraft[key] = sets.Choice;
        Show(content);
    }

    private string? _choosingAgain;

    /// <summary>The keyboard on section <paramref name="key"/>'s "I checked the by-hand rules here" line, once drawn again: on the
    /// line (never its box), so Enter or Space ticks it again and again (review round 4 of GOD-20: on the box, Enter did
    /// nothing after the first).</summary>
    private void FocusSectionTick(string key) => FocusEntry(_items.FindIndex(i => i is HandSectionTickItem h && h.Entry.Key == key));

    /// <summary>The keyboard on the "Reviewed" box of result <paramref name="id"/>'s row, once drawn again.</summary>
    private void FocusTick(string id)
    {
        var at = _items.FindIndex(i => i is RowItem r && r.Row.Row.Id == id);
        if (at < 0)                                              // ticked into "Reviewed by you", folded (GOD-12 item 2b)
        {
            FocusEntry(_items.FindIndex(i => i is CheckedByYouItem y && y.Entry.Holds.Contains(id)));
            return;
        }
        FocusEntry(at);
        if (at >= 0 && _list.ItemContainerGenerator.ContainerFromIndex(at) is C.ListBoxItem item)
            Descendants(item).OfType<C.CheckBox>().FirstOrDefault(b => Equals(b.Tag, EntryView.DoneTickTag))?.Focus();
    }

    /// <summary>"Reviewed" ticked or not (HandChecks): the content's ticks changed for that one result alone, the
    /// verdict, the counts and the list drawn again, and the ticks kept on Project Information (one Ctrl+Z). Nothing is
    /// checked again, and a tick never makes a row pass. Not while stale: the result may not hold now.</summary>
    public void TickHandCheck(ResultRow row, bool done)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (_content?.Model is not { Views: not null, Stale: null })
            return;
        var before = _content.Ticks;
        var ticks = before.With(row, done);
        if (ticks.Words() == before.Words())
            return;
        Keep(_content with { Ticks = ticks });
        // the summary's verdict reads the content's ticks when drawn again: the list made again draws it; the keyboard
        // back on the box it ticked (review round 2: the list drawn again took the box with it)
        var keyboard = _list.IsKeyboardFocusWithin;
        Relayout();
        if (keyboard)
            FocusTick(row.Id);
        var shown = _content;
        // the save not made (Revit busy or refused it, the project closed): this one tick put back as it was, so "click
        // again" ticks it again (review round 1: it stayed ticked, and the click again unticked it); on the same check
        // alone, whatever else changed on the pane since, and every other tick as it is now (review round 4: a second
        // tick since skipped the first's restore, then put back a copy holding the first tick)
        // the box's latest click alone decides (a later click's own save says what the project keeps), set to what
        // Project Information keeps (review round 4: ticked then unticked, both refused, it came back ticked)
        var key = HandChecks.KeyOf(row);
        var click = _tickClicks[key] = _tickClicks.GetValueOrDefault(key) + 1;
        SaveTicks(key, done, kept =>
        {
            if (_tickClicks.GetValueOrDefault(key) != click)
                return;
            if (_content is not { } now || now.When != shown.When || now.Project != shown.Project || now.Key != shown.Key)
                return;
            var back = now.Ticks.Refused(row, done, kept);
            if (ReferenceEquals(back, now.Ticks))
                return;
            Keep(now with { Ticks = back });
            Relayout();
            RefreshTicks();                     // the result page's tick too: Relayout leaves the page as it is (review round 1)
        });
    }

    /// <summary>A section's "I checked the by-hand rules here" under Architect review (GOD-20, as plan A5's section line): every
    /// open place of its rules to check by hand ticked or not together, kept on Project Information in one save (one
    /// Ctrl+Z), as one row's tick is. A save not kept puts the section back as Project Information keeps it. Never while
    /// stale; never a pass.</summary>
    public void TickHandChecks(IReadOnlyList<ResultRow> rows, bool done)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (_content?.Model is not { Views: not null, Stale: null } || rows.Count == 0)
            return;
        var before = _content.Ticks;
        var ticks = before.WithAll(rows, done);
        if (ticks.Words() == before.Words())
            return;
        Keep(_content with { Ticks = ticks });
        // the keyboard back on the section's box it ticked (as a row's: review round 1 of A5)
        var keyboard = _list.IsKeyboardFocusWithin;
        var section = _items.OfType<HandSectionTickItem>().FirstOrDefault(h => h.Entry.Section.Places.SequenceEqual(rows))?.Entry.Key;
        Relayout();
        if (keyboard && section is not null)
            FocusSectionTick(section);
        var shown = _content;
        var keys = rows.Select(HandChecks.KeyOf).Distinct(StringComparer.Ordinal).ToList();
        // each place's own click count: a later click on any of them (its row, or the section again) decides it
        var clicks = keys.ToDictionary(k => k, k => _tickClicks[k] = _tickClicks.GetValueOrDefault(k) + 1, StringComparer.Ordinal);
        SaveTickSet(keys, done, kept =>
        {
            if (_content is not { } now || now.When != shown.When || now.Project != shown.Project || now.Key != shown.Key)
                return;
            // only the places no later click has touched; each as the project keeps it, else this click's change taken back
            var mine = rows.Where(r => _tickClicks.GetValueOrDefault(HandChecks.KeyOf(r)) == clicks[HandChecks.KeyOf(r)]).ToList();
            var back = now.Ticks.RefusedAll(mine, done, kept, before);
            if (back.Words() == now.Ticks.Words())
                return;
            Keep(now with { Ticks = back });
            Relayout();
            RefreshTicks();                     // the result page's tick too: Relayout leaves the page as it is (review round 1)
        });
    }

    /// <summary>A topic dropped on another on the card (the drag's own step; the renders call it as a drop does).</summary>
    internal void DropTopic(string set, string target, bool after)
    {
        if (_content is not { } content || !_firstDraft.TryGetValue(content.Key ?? content.Project, out var choice)
            || content.Model?.Views is not { } views || CheckFirst.Of(views, choice) is not { } card)
            return;
        DraftFirst(content.Key ?? content.Project, CheckFirst.Dropped(card, set, target, after));
    }

    /// <summary>"Cancel" on the card chosen again: the results as they were, nothing saved.</summary>
    private void CancelChoosing(PanelContent content)
    {
        var key = content.Key ?? content.Project;
        _choosingAgain = null;
        _firstDraft.Remove(key);
        if (_content is { } now)
            Show(now);
    }

    /// <summary>The list again, from the rows placed, the filter, the search and the folds; the selected row kept
    /// when it is still shown.</summary>
    private void Relayout()
    {
        ExportFoot();                                            // the foot follows what is shown (partial, stale)
        var layout = LayoutNow();
        // the result whose page is open, ticked done (from its page or anywhere), gathered into its section's folded
        // "Reviewed by you" (GOD-12 item 2b): that group opened, so the open page keeps its row (review round 1: the row
        // left the entries, and the page's untick, Copy, Show in model, Alt+Up/Down and Back found nothing)
        if (OpenByYouHolding(_detailId, layout) is { } byYou)
        {
            _openView.Add(byYou);
            layout = LayoutNow();
        }
        _entries = _summary is null ? layout : ResultList.WithSummary(layout);
        var items = new List<ListItem>(_entries.Count + 2);
        RowItem? selected = null;
        foreach (var e in _entries)
            switch (e)
            {
                case ListSummary:
                    items.Add(new SummaryItem(this, _summary!));
                    break;
                case ListCauses:
                    items.Add(new CausesItem(this, () => CauseCardsView.Build(this)));
                    break;
                case ListHeading h:
                    items.Add(new HeadingItem(this, h));
                    break;
                case ListSubheading s:
                    items.Add(new SubItem(this, s));
                    break;
                case FixGroupEntry g:
                    items.Add(new FixGroupItem(this, g));
                    break;
                case FixCardEntry c:
                    items.Add(new FixCardItem(this, c));
                    break;
                case CodeNodeEntry n:
                    items.Add(new CodeNodeItem(this, n));
                    break;
                case QuestionEntry q:
                    items.Add(new QuestionItem(this, q));
                    break;
                case MoreQuestionsEntry m:
                    items.Add(new MoreQuestionsItem(this, m));
                    break;
                case TopicAskEntry a:
                    items.Add(new TopicAskItem(this, a));
                    break;
                case RuleLineEntry rl:
                    items.Add(new RuleLineItem(this, rl));
                    break;
                case PinnedFailsEntry pf:
                    items.Add(new PinnedFailsItem(this, pf));
                    break;
                case OffTopicsEntry ot:
                    items.Add(new OffTopicsItem(this, ot));
                    break;
                case OffQuestionsEntry o:
                    items.Add(new OffQuestionsItem(this, o));
                    break;
                case TopicsStripEntry t:
                    items.Add(new TopicsStripItem(this, t));
                    break;
                case TopicEntry t:
                    items.Add(new TopicItem(this, t));
                    break;
                case TopicMoreEntry m:
                    items.Add(new TopicMoreItem(this, m));
                    break;
                case TopicNextEntry n:
                    items.Add(new TopicNextItem(this, n));
                    break;
                case StillOpenEntry o:
                    items.Add(new StillOpenItem(this, o));
                    break;
                case AnswerFootEntry f:
                    items.Add(new AnswerFootItem(this, f));
                    break;
                case CheckSetsEntry s:
                    items.Add(new CheckSetsItem(this, s));
                    break;
                case SetToggleEntry s:
                    items.Add(new SetToggleItem(this, s));
                    break;
                case PhaseNamesEntry n:
                    items.Add(new PhaseNamesItem(this, n));
                    break;
                case OffFailsEntry f:
                    items.Add(new OffFailsItem(this, f));
                    break;
                case CodeBookEntry b:
                    items.Add(new CodeBookItem(this, b));
                    break;
                case ChapterEntry c:
                    items.Add(new ChapterItem(this, c));
                    break;
                case ClauseEntry c:
                    items.Add(new ClauseItem(this, c));
                    break;
                case ClauseDetailEntry d:
                    items.Add(new ClauseDetailItem(this, d));
                    break;
                case ClauseMoreEntry m:
                    items.Add(new ClauseMoreItem(this, m));
                    break;
                case ChapterEndEntry end:
                    items.Add(new ChapterEndItem(this, end));
                    break;
                case NotCheckedEntry n:
                    items.Add(new NotCheckedItem(this, n));
                    break;
                case LogoEntry:
                    items.Add(new LogoItem(this));
                    break;
                // the calm pane's (CalmPane)
                case FilterBarEntry fb:
                    items.Add(new FilterBarItem(this, fb));
                    break;
                case DetailsEntry de:
                    items.Add(new DetailsItem(this, de));
                    break;
                case CheckedByYouEntry ye:
                    items.Add(new CheckedByYouItem(this, ye));
                    break;
                case HandSectionTickEntry he:
                    items.Add(new HandSectionTickItem(this, he));
                    break;
                case ReviewIntroEntry ri:
                    items.Add(new ReviewIntroItem(this, ri));
                    break;
                case IssueGroupEntry ge:
                    items.Add(new IssueGroupItem(this, ge));
                    break;
                case BlockerEntry be:
                    items.Add(new BlockerItem(this, be));
                    break;
                case BlockersHeadEntry bh:
                    items.Add(new BlockersHeadItem(this, bh));
                    break;
                case DetailsTopEntry:
                    items.Add(new DetailsTopItem(this, DetailsTop));
                    break;
                // the fails' letter and a filter's grey lines (the pane redesign, 2026-12-20)
                case FailItemEntry fi:
                    items.Add(new FailItemItem(this, fi));
                    break;
                case FailHeadEntry fh:
                    items.Add(new FailHeadItem(this, fh));
                    break;
                case NoFailsEntry nf:
                    items.Add(new NoFailsItem(this, nf));
                    break;
                case OverlineEntry ol:
                    items.Add(new OverlineItem(this, ol));
                    break;
                case HiddenBookEntry hb:
                    items.Add(new HiddenBookItem(this, hb));
                    break;
                case ListRowEntry r:
                    var row = new RowItem(this, r.Row, r.Mark);
                    if (r.Row.Row.Id == _selectedId)
                        selected ??= row;                        // its first place (a result can be listed twice)
                    items.Add(row);
                    break;
            }
        var narrowed = _filter != ListFilter.All || ResultList.Terms(_search.Text).Count > 0;
        if (!narrowed && _placed.Count > 0)
            foreach (var f in _folds)
            {
                f.Open = _openFolds.Contains(f.Title);
                items.Add(f);
            }
        _items = items;
        _quiet = true;
        try
        {
            _list.ItemsSource = items;
            _list.SelectedItem = selected;
        }
        finally
        {
            _quiet = false;
        }
        var rows = _entries.Count(e => e is ListRowEntry);
        _shown.Text = !narrowed ? "" : rows == 0
            ? ResultList.Terms(_search.Text).Count > 0 ? $"No result matches “{_search.Text.Trim()}” here." : "No result here."
            : $"Showing {rows} of {PaneWords.Results(_placed.Count)}.";
        _shown.Visibility = _shown.Text.Length == 0 ? W.Visibility.Collapsed : W.Visibility.Visible;
    }

    /// <summary>A row the architect selected (a click, Up or Down): its elements selected in Revit, the view unmoved.</summary>
    private void Selected()
    {
        if (_list.SelectedItem is not RowItem row)
        {
            // a heading is never the selection; an opener of the two views is (the keyboard is on it), sent to Revit never
            if (!_quiet && _list.SelectedItem is not null and not (FixGroupItem or FixCardItem or CodeNodeItem or QuestionItem or MoreQuestionsItem or OffQuestionsItem or AnswerFootItem)
                && _list.SelectedItem is not (CheckSetsItem or SetToggleItem or OffFailsItem)
                && _list.SelectedItem is not (ChapterItem or ClauseItem or ClauseMoreItem or ClauseDetailItem or ChapterEndItem or NotCheckedItem or CodeBookItem)
                && _list.SelectedItem is not (FilterBarItem or DetailsItem or DetailsTopItem)      // the calm pane's: the filter buttons and Details
                && _list.SelectedItem is not (HandSectionTickItem or ReviewIntroItem)              // a section's tick (GOD-20), the explainer (GOD-30)
                && _list.SelectedItem is not (FailItemItem or NoFailsItem or HiddenBookItem)        // the fails' letter, a filter's grey lines
                && _list.SelectedItem is not (TopicsStripItem or TopicItem or TopicMoreItem or TopicNextItem or StillOpenItem or TopicAskItem or OffTopicsItem or RuleLineItem or IssueGroupItem or BlockerItem))

                _list.SelectedItem = null;
            return;
        }
        _selectedId = row.Row.Row.Id;                            // kept while a filter or a search hides it
        if (!_quiet)
            _select(row.Row.Row);
    }

    private RowItem? SelectedRow => _list.SelectedItem as RowItem;

    /// <summary>The keyboard on a filter button of the bar, the bar's line selected.</summary>
    private void FocusFilter(PaneFilter filter)
    {
        var at = _items.FindIndex(i => i is FilterBarItem);
        FocusEntry(at);
        if (at >= 0 && _list.ItemContainerGenerator.ContainerFromIndex(at) is C.ListBoxItem bar)
            Descendants(bar).OfType<C.Primitives.ToggleButton>()
                .FirstOrDefault(b => Equals(b.Tag, FilterChipTag(filter)))?.Focus();
    }

    /// <summary>A filter button's tag ("pane.filter:fail").</summary>
    internal static string FilterChipTag(PaneFilter filter) => EntryView.FilterChipTag + filter.ToString().ToLowerInvariant();

    /// <summary>Selects entry <paramref name="index"/> (a row), brings it into view and gives it the keyboard focus.</summary>
    private void FocusEntry(int index)
    {
        if (index < 0 || index >= _items.Count)
            return;
        _list.SelectedIndex = index;
        _list.ScrollIntoView(_items[index]);
        _list.UpdateLayout();
        (_list.ItemContainerGenerator.ContainerFromIndex(index) as C.ListBoxItem)?.Focus();
    }

    private void ListKeys(object sender, I.KeyEventArgs e)
    {
        // only a key on a row, or on the list itself: never one meant for a fold after the rows (Space on Details)
        // an open dropdown's own item (a ComboBoxItem is a ListBoxItem, in the dropdown's popup): its keys are the
        // dropdown's, never the list's (review round 2: Enter, Up and Down were taken from an open question's dropdown)
        if (OwnKeys(e.OriginalSource))
        {
            if (Within<C.ComboBoxItem>(e.OriginalSource) is not null)
                return;
        }
        var on = Within<C.ListBoxItem>(e.OriginalSource)?.DataContext;
        // in a question's controls, or the filter buttons: Tab and Shift+Tab move between them (Yes, No; Fail … All), Esc goes back to its line in the list
        // (the list takes Tab once: without this the keyboard could never reach No; review round 1)
        // an Architect review row: Tab goes into its controls, its "Reviewed" box among them (Space ticks it there;
        // review round 1: the keyboard could never reach the tick), Esc back to the row
        if (on is RowItem { Mark.Done: not null } && e.Key == I.Key.Tab && (I.Keyboard.Modifiers & (I.ModifierKeys.Shift | I.ModifierKeys.Control)) == 0
            && !OwnKeys(e.OriginalSource) && Within<C.ListBoxItem>(e.OriginalSource) is { } rowBox && Controls(rowBox).FirstOrDefault() is { } first)
        {
            first.Focus();
            e.Handled = true;
            return;
        }
        if (on is QuestionItem or FilterBarItem or RowItem && OwnKeys(e.OriginalSource) && Within<C.ListBoxItem>(e.OriginalSource) is { } inItem)
        {
            if (e.Key == I.Key.Escape)
            {
                FocusEntry(_list.ItemContainerGenerator.IndexFromContainer(inItem));   // selected and focused, together
                e.Handled = true;
                return;
            }
            if (e.Key == I.Key.Tab)
            {
                var controls = Controls(inItem);
                var here = controls.FindIndex(c => c.IsKeyboardFocusWithin);
                var shift = (I.Keyboard.Modifiers & I.ModifierKeys.Shift) != 0;
                var to = here + (shift ? -1 : 1);
                if (here >= 0 && to >= 0 && to < controls.Count)
                {
                    controls[to].Focus();
                    e.Handled = true;
                    return;
                }
            }
        }
        if (!ResultList.ListTakesKey(onRow: on is RowItem or FixGroupItem or FixCardItem or CodeNodeItem or QuestionItem or MoreQuestionsItem or OffQuestionsItem or AnswerFootItem
                                            or CheckSetsItem or SetToggleItem or OffFailsItem or ChapterItem or ClauseItem or ClauseMoreItem
                                            or ClauseDetailItem or ChapterEndItem or NotCheckedItem or CodeBookItem
                                            or TopicsStripItem or TopicItem or TopicMoreItem or TopicNextItem or StillOpenItem or TopicAskItem
                                            or OffTopicsItem or RuleLineItem or IssueGroupItem or BlockerItem or FilterBarItem or DetailsItem or DetailsTopItem
                                            or HandSectionTickItem or ReviewIntroItem   // the explainer's words reached (GOD-30); a section's "I reviewed the rules here": Enter or Space ticks it (GOD-20)
                                            or FailItemItem or NoFailsItem or HiddenBookItem,   // the fails' letter: Space or Enter shows a fail
                                     onList: ReferenceEquals(e.OriginalSource, _list)))
            return;
        // a key in a question's own control (its dropdown, its box, its Yes / No) is the control's: never the list's
        // (UI polish changes 22, 23: Up and Down choose in a dropdown, Space presses a button); but Enter on a section's
        // "I checked the by-hand rules here" box (a box does nothing on Enter) ticks it, as on its line (review round 4 of GOD-20)
        if (OwnKeys(e.OriginalSource) && !(on is HandSectionTickItem && e.Key == I.Key.Enter && I.Keyboard.Modifiers == I.ModifierKeys.None))
            return;
        var ctrl = (I.Keyboard.Modifiers & I.ModifierKeys.Control) != 0;
        // a question: Enter or Space goes into its control; the card's foot: Enter or Space saves (review round 1)
        // the entry the key is on: the list item it came from (never a selection left elsewhere), else the selected one
        var at = Within<C.ListBoxItem>(e.OriginalSource) is { } from && _list.ItemContainerGenerator.IndexFromContainer(from) is var fi and >= 0
            ? fi : _list.SelectedIndex;
        if (!ctrl && at >= 0 && at < _entries.Count && ResultViewList.EntersControl(_entries[at], e.Key.ToString())
            && _list.ItemContainerGenerator.ContainerFromIndex(at) is C.ListBoxItem item)
        {
            Controls(item).FirstOrDefault()?.Focus();
            e.Handled = true;
            return;
        }
        // Enter on a card's foot is the pane foot's one Save (Decision 6): every answer chosen in place, never only this
        // card's, so what is written is always what "Save N answers and check" counted
        if (!ctrl && at >= 0 && at < _entries.Count && ResultViewList.Saves(_entries[at], e.Key.ToString()) && _entries[at] is AnswerFootEntry)
        {
            SaveAll();
            e.Handled = true;
            return;
        }
        // the topics view's actions (PR 3, review round 1): Enter or Space on Next topic opens the next topic, on the
        // strip brings back the card to reorder or change the topics
        if (!ctrl && at >= 0 && at < _entries.Count && ResultViewList.TopicAction(_entries[at], e.Key.ToString()) is { } action)
        {
            e.Handled = true;
            if (action.Next is { } nextKey && action.From is { } fromKey)
                NextTopic(fromKey, nextKey);
            else
                ChooseTopics();
            return;
        }
        // a set's line: Enter or Space turns it on or off, as a click on its box does, the keyboard kept on it
        if (!ctrl && at >= 0 && at < _entries.Count && _entries[at] is SetToggleEntry toggle && e.Key is I.Key.Enter or I.Key.Space
            && Sets is { } shownSets)
        {
            PickSets(shownSets.Choice.Toggle(toggle.Count.Set.Key, !toggle.Count.On, shownSets.Catalog));
            var again = _items.FindIndex(i => i is SetToggleItem x && x.Entry.Key == toggle.Key);
            if (again >= 0)
                FocusEntry(again);
            e.Handled = true;
            return;
        }
        // a section's "I checked the by-hand rules here" (GOD-20): Enter or Space ticks it or not, as a click on its box does, the
        // keyboard kept on it (TickHandChecks); nothing while stale
        if (!ctrl && at >= 0 && at < _entries.Count && _entries[at] is HandSectionTickEntry sectionTick && e.Key is I.Key.Enter or I.Key.Space)
        {
            if (!sectionTick.Stale)
                TickHandChecks(sectionTick.Section.Places, !sectionTick.Done);
            e.Handled = true;
            return;
        }
        // an opener of the two views: the key opens or folds it, as a click does, and the keyboard stays on it
        if (!ctrl && at >= 0 && at < _entries.Count && ResultViewList.KeyToggles(_entries[at], e.Key.ToString()) is { } toggles)
        {
            ToggleOpen(toggles);
            FocusEntry(at);
            e.Handled = true;
            return;
        }
        switch (e.Key)
        {
            case I.Key.Down or I.Key.Up when !ctrl:
                FocusEntry(ResultList.Next(_entries, at, e.Key == I.Key.Down ? 1 : -1));
                e.Handled = true;
                break;
            case I.Key.Enter when SelectedRow is { } row:
                OpenDetail(row.Row.Row.Id);
                e.Handled = true;
                break;
            case I.Key.Space when SelectedRow is { } row:
                ShowRow(row);
                e.Handled = true;
                break;
            case I.Key.Space when !ctrl && _list.SelectedItem is FailItemItem fail:   // a numbered fail's Show
                ShowFail(fail.Entry.Fail);
                e.Handled = true;
                break;
            // Enter opens its result, as a row's (review round 3: under Fail the letter is the whole list, so it was the
            // only way to the reason, the law's words and the fix); OpenResult reaches it under any filter
            case I.Key.Enter when !ctrl && _list.SelectedItem is FailItemItem opened:
                OpenResult(opened.Entry.Fail.Rows[0].Id);
                e.Handled = true;
                break;
            case I.Key.Space when !ctrl && _list.SelectedItem is IssueGroupItem group:   // Select all N in model (GOD-17)
                SelectAll(group.Entry.Group);
                e.Handled = true;
                break;
            case I.Key.E when !ctrl && _list.SelectedItem is IssueGroupItem { Entry.Group.Split.By: SplitBy.Type } typed:   // Edit type
                EditType(typed.Entry.Group);
                e.Handled = true;
                break;
            case I.Key.C when ctrl && SelectedRow is { } row:
                Copy(row);
                e.Handled = true;
                break;
        }
    }

    /// <summary>A question's own controls, in order (its dropdown, its Yes and No, its box).</summary>
    private static List<C.Control> Controls(W.DependencyObject item) =>
        [.. Descendants(item).OfType<C.Control>().Where(c => c is C.ComboBox or C.Primitives.ToggleButton or C.TextBox && c.TemplatedParent is null && c.IsVisible && c.Focusable && c.IsEnabled)];

    /// <summary>Whether a key's source is a control inside an entry that takes keys itself (a dropdown or an item of
    /// its open list, a text box, a button): the list leaves the key to it.</summary>
    internal static bool OwnKeys(object? source) =>
        Within<C.ComboBoxItem>(source) is not null || Within<C.ComboBox>(source) is not null || Within<C.TextBox>(source) is not null
        || Within<C.Primitives.ButtonBase>(source) is not null;

    private void SearchKeys(object sender, I.KeyEventArgs e)
    {
        if (e.Key == I.Key.Escape)
        {
            if (_search.Text.Length > 0)
                _search.Clear();
            else
                FocusEntry(_list.SelectedIndex >= 0 ? _list.SelectedIndex : ResultList.Next(_entries, -1, 1));   // back to the list
            e.Handled = true;
        }
        else if (e.Key == I.Key.Down)
        {
            FocusEntry(_list.SelectedIndex >= 0 ? _list.SelectedIndex : ResultList.Next(_entries, -1, 1));   // into the list
            e.Handled = true;
        }
    }

    private void PanelKeys(object sender, I.KeyEventArgs e)
    {
        // Esc on a list's page (GOD-21's list pages): back to step 3's cards, its picks kept; never while a menu's list is
        // open (Esc closes that first, as it always has)
        if (e.Key == I.Key.Escape && I.Keyboard.Modifiers == I.ModifierKeys.None && _setup is { ListKey: not null } form
            && ReferenceEquals(_bodyHost.Child, _setupPage) && !MenuOpen(form))
        {
            form.CloseList();
            e.Handled = true;
            return;
        }
        // never while a dropdown's list is open on the page (Esc closes the list first, GOD-55: the question's menu is a
        // ComboBox since #666, and its open list's keys tunnel through here), nor a dropdown's own keys (Alt+Up / Alt+Down
        // open and close it; Space opens the question's menu, AnswerSwitch.Menu's own handler): orchestrator review of #666
        if (_detail is not null && ReferenceEquals(_bodyHost.Child, _detail) && !MenuOpen(_detail) && !MenusOwnKey(e) && DetailKey(e))
        {
            e.Handled = true;
            return;
        }
        if (e.Key == I.Key.F && (I.Keyboard.Modifiers & I.ModifierKeys.Control) != 0 && ReferenceEquals(_bodyHost.Child, _results))
        {
            ShowSearch(true);
            _search.Focus();
            _search.SelectAll();
            e.Handled = true;
        }
    }

    /// <summary>A key a dropdown takes for itself, pressed on one: Alt+Up / Alt+Down (WPF opens or closes its list) and
    /// Space (the question's menu opens its list: AnswerSwitch.Menu).</summary>
    private static bool MenusOwnKey(I.KeyEventArgs e)
    {
        if (Within<C.ComboBox>(e.OriginalSource) is null)
            return false;
        var key = e.Key == I.Key.System ? e.SystemKey : e.Key;
        return key is I.Key.Up or I.Key.Down && I.Keyboard.Modifiers == I.ModifierKeys.Alt
               || key == I.Key.Space && I.Keyboard.Modifiers == I.ModifierKeys.None;
    }

    /// <summary>Whether a menu (a combo box) on <paramref name="root"/> has its list open.</summary>
    private static bool MenuOpen(W.DependencyObject root)
    {
        if (root is C.ComboBox { IsDropDownOpen: true })
            return true;
        for (var i = 0; i < M.VisualTreeHelper.GetChildrenCount(root); i++)
            if (MenuOpen(M.VisualTreeHelper.GetChild(root, i)))
                return true;
        return false;
    }

    /// <summary>The search box shown or folded (Search on the filters' line, or Ctrl+F); a folded box keeps no words.</summary>
    private void ShowSearch(bool show)
    {
        if (_searchBox is null)
            return;
        _searchBox.Visibility = show ? W.Visibility.Visible : W.Visibility.Collapsed;
        foreach (var t in _chips.Children.OfType<C.Primitives.ToggleButton>().Where(t => Equals(t.Tag, SearchTag)))
            t.IsChecked = show;
        if (!show && _search.Text.Length > 0)
            _search.Clear();
    }

    private const string SearchTag = "pane.search";

    /// <summary>Ctrl+C: the row as the text file writes it (stale: when it was checked), on the clipboard.</summary>
    private void Copy(RowItem row) => Copy(row.Row);

    private void Copy(ListRow row)
    {
        var text = ResultList.CopyText(row.Row, _content?.Labels, _content?.Model?.Stale is null ? null : _content.When,
                                       _content?.Model?.StaleKind ?? StaleReason.ModelChanged);
        try
        {
            W.Clipboard.SetText(text);
            Say("Copied: " + (text.Length > 100 ? text[..100] + "…" : text));
        }
        catch (Exception x) when (x is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            Say($"Couldn't copy (the clipboard is in use: {x.Message}); try again.");
        }
    }

    // ---- what a list entry asks (IListHost) ----------------------------------------------------------------

    /// <summary>A heading clicked: the complies place shown or folded again (no other place is ever folded:
    /// ResultList.Layout).</summary>
    public void Toggle(ListSection section)
    {
        if (section != ListSection.Complies)
            return;
        if (!_opened.Remove(section))
            _opened.Add(section);
        Relayout();
    }

    /// <summary>A type group's "Edit type" (GOD-17, or E on its line): Revit's Type Properties for its type.</summary>
    public void EditType(IssueGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        if (group.Split is not { By: SplitBy.Type, Element: { } uid, Name: var type })
            return;
        EditTypeOf(uid, type);
    }

    /// <summary>An issue group's "Select all N in model" (GOD-17): its results' elements, each once, selected together in
    /// Revit and zoomed to, as one row's Show does.</summary>
    public void SelectAll(IssueGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        if (group.Elements.Count == 0)
        {
            Say($"{group.RuleName}: these name no element in the model to select.");
            return;
        }
        _zoom(group.Rows[0] with { Name = $"{group.CountWords} · {group.RuleName}", Elements = group.Elements });
    }

    /// <summary>A numbered fail's Show (or Space on it): every element its failing results name, selected together in
    /// Revit and zoomed to, as an issue group's Select all does.</summary>
    public void ShowFail(FailItem fail)
    {
        ArgumentNullException.ThrowIfNull(fail);
        if (fail.Elements.Count == 0)
        {
            Say($"{fail.Name} names no element in the model to show.");
            return;
        }
        _zoom(fail.Rows[0] with { Name = fail.Rows.Count > 1 ? $"{fail.Place} · {fail.Name}" : fail.Rows[0].Name, Elements = fail.Elements });
    }

    /// <summary>Show (or Space): the row selected and its elements zoomed to.</summary>
    public void ShowRow(RowItem row)
    {
        _quiet = true;                                            // the zoom selects them too: one request, not two
        try
        {
            _list.SelectedItem = row;
            _selectedId = row.Row.Row.Id;
        }
        finally
        {
            _quiet = false;
        }
        if (row.Row.Row.Elements.Count == 0)
        {
            Say($"{row.Row.Row.Name} names no element in the model to show.");
            return;
        }
        _zoom(row.Row.Row);
    }

    // ---- the detail (IDetailHost) ---------------------------------------------------------------------------

    private W.FrameworkElement? _detail;

    /// <summary>The detail's keys: Backspace, Esc or Alt+Left back; Alt+Up / Alt+Down the previous or next row; Space
    /// shows the elements (not on a button: Space presses it); Ctrl+C copies the row. Any other is the control's own.</summary>
    private bool DetailKey(I.KeyEventArgs e)
    {
        var mods = I.Keyboard.Modifiers;
        var key = e.Key == I.Key.System ? e.SystemKey : e.Key;
        switch (key)
        {
            case I.Key.Back or I.Key.Escape when mods == I.ModifierKeys.None:
            case I.Key.Left when mods == I.ModifierKeys.Alt:
                Back();
                return true;
            case I.Key.Up or I.Key.Down when mods == I.ModifierKeys.Alt:
                Step(key == I.Key.Down ? 1 : -1);
                return true;
            case I.Key.Space when mods == I.ModifierKeys.None && e.OriginalSource is not C.Primitives.ButtonBase:
                ShowElements(null);
                return true;
            case I.Key.C when mods == I.ModifierKeys.Control && DetailRow() is { } row:
                Copy(row);
                return true;
        }
        return false;
    }

    /// <summary>The row whose detail is open, as the list shows it now, or null.</summary>
    private ListRow? DetailRow() =>
        _detailId is { } id ? _entries.OfType<ListRowEntry>().Select(e => e.Row).FirstOrDefault(r => r.Row.Id == id) : null;

    /// <summary>Enter or a double click: row <paramref name="id"/>'s detail in place of the list (the list kept as it
    /// is, its scroll position remembered); a row the list no longer shows (a new check without it) leaves the list.</summary>
    private void OpenDetail(string id, bool keepOffset = false)
    {
        var (rows, index) = Details.Among(_entries, id);
        if (index < 0)
        {
            _detailId = null;
            ShowBody(_content?.Model is null ? _missingScroll : _results);
            return;
        }
        if (!keepOffset && _detailId is null && Find<C.ScrollViewer>(_list) is { } sv)
            _listOffset = sv.VerticalOffset;
        _detailId = id;
        _detailKey = _content is { } shown ? shown.Key ?? shown.Project : null;
        _selectedId = id;
        var stale = _content?.Model?.Stale is not null ? _content.When : (DateTime?)null;
        var detail = Details.Of(rows[index], index, rows.Count, _content?.Labels, stale, _content?.Ids, _content?.Model?.StaleKind ?? StaleReason.ModelChanged);
        // UI polish changes 28 to 32: the page laid out from the checker's asks for this result (an answer without the
        // two views keeps the page as before)
        if (_content?.Model?.Views is { } views)
            detail = detail with { Page = DetailPages.Of(detail, rows[index], ResultViews.CardsOf(views, id, _content?.Questions, _answers), DoneOf(id)) };
        _detail = DetailView.Build(detail, this, canStepBack: index > 0, canStepOn: index < rows.Count - 1);
        ShowBody(_detail);
        _detail.Focus();
    }

    /// <summary>Result <paramref name="id"/>'s saved "Reviewed" where the tree offers it (its TreeMark.Done:
    /// HandChecks.Offered), as the content's ticks say now; null where it isn't offered (GOD-12 item 2a).</summary>
    private bool? DoneOf(string id)
    {
        return _content?.Model?.Views is { } views ? HandChecks.DoneOf(id, views, _content.Ticks) : null;
    }

    /// <summary>Back to the list, at the same row, selected and focused, and the same scroll position.</summary>
    public void Back()
    {
        if (_detailId is not { } id)
            return;
        _detailId = null;
        ShowBody(_results);
        _results.UpdateLayout();
        if (Find<C.ScrollViewer>(_list) is { } sv)
            sv.ScrollToVerticalOffset(_listOffset);
        // the place it was opened from when the list still has it there (a result listed under two open cards: the
        // card it was opened from, review round 2), else its first place
        var at = _list.SelectedItem is RowItem s && s.Row.Row.Id == id ? _list.SelectedIndex
            : _items.FindIndex(i => i is RowItem r && r.Row.Row.Id == id);
        if (at < 0)
            return;
        _quiet = true;                                            // already selected in Revit
        try
        {
            _list.SelectedIndex = at;
        }
        finally
        {
            _quiet = false;
        }
        _list.UpdateLayout();
        (_list.ItemContainerGenerator.ContainerFromIndex(at) as C.ListBoxItem)?.Focus();
    }

    /// <summary>The previous or next row's detail, its elements selected in Revit (the view unmoved).</summary>
    public void Step(int step)
    {
        if (_detailId is not { } id)
            return;
        var (rows, index) = Details.Among(_entries, id);
        var to = index + step;
        if (index < 0 || to < 0 || to >= rows.Count)
            return;
        OpenDetail(rows[to].Row.Id, keepOffset: true);
        _select(rows[to].Row);
    }

    /// <summary>Show: zoom to the row's elements, or to one of them.</summary>
    public void ShowElements(string? uid)
    {
        if (DetailRow() is not { } row)
            return;
        if (row.Row.Elements.Count == 0)
        {
            Say($"{row.Row.Name} names no element in the model to show.");
            return;
        }
        _zoom(uid is null ? row.Row : row.Row with { Elements = [uid] });
    }

    /// <summary>Open the law: the worker's link, in the architect's browser or PDF reader.</summary>
    public void OpenLaw(LawLink link)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(link.Url) { UseShellExecute = true });
            Say($"Opened {link.Citation}.");
        }
        catch (Exception x) when (x is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Say($"Couldn't open {link.Citation} ({x.Message}): its address is {link.Url}");
        }
    }

    public void CheckAgain() => _checkAgain();

    /// <summary>The questions the open result asks, answered on its page (design pass section 12).</summary>
    public IReadOnlyList<ProjectQuestion> QuestionsOf(string resultId) =>
        _content?.Model?.Views is { } views ? ResultViews.QuestionsOf(views, resultId, _content.Questions, _answers) : [];

    // ---- the questions card (UI polish changes 22, 23; IListHost) --------------------------------------------

    public SetupDraft Answers => _answers;

    /// <summary>A question answered (in the draft only): the card's Save says how many answers it would write; and when
    /// the answer brings in or hides a follow-up question ("Is the ADU detached?" once "Is there an ADU?" is Yes), or the
    /// question answered (<paramref name="answered"/>) is a pick shown elsewhere too (two open topics: review rounds 1 and
    /// 2), the list again, the keyboard kept on the question answered.</summary>
    public void Answered(MarkDefinition answered)
    {
        if (_content?.Model?.Views is { } views)
        {
            var after = LayoutNow();
            if (_headline is not null && _content.Model.Stale is null)
            {
                _headline.Text = HeadlineWords(_content.Model);
                // the summary entry's spoken name says the headline as now drawn (round 8, F27: a relayout makes it again;
                // an answer that brings none changes the words in place)
                if (_items.OfType<SummaryItem>().FirstOrDefault() is { } top && _list.ItemContainerGenerator.ContainerFromItem(top) is W.DependencyObject c)
                    EntryView.NameSummary(c);
            }
            if (ResultViewList.Redraws(_entries, after, answered))
            {
                var on = Within<C.ListBoxItem>(I.Keyboard.FocusedElement as W.DependencyObject)?.DataContext is QuestionItem q ? q.Entry.Key : null;
                Relayout();
                var at = on is null ? -1 : _items.FindIndex(i => i is QuestionItem x && x.Entry.Key == on);
                if (at >= 0)
                    FocusEntry(at);
            }
        }
        SaveFootNow();
        // the same question's toggle or menu shown elsewhere (its result's page, another open topic) drawn again from the
        // draft, the one clicked left as it draws itself (it keeps the keyboard)
        foreach (var e in Descendants(this).ToList())
            if (e is C.ContentControl { Tag: EntryView.LiveAnswerBox live } box && live.Mark == answered && !box.IsKeyboardFocusWithin)
                live.Redraw();
        foreach (var e in Descendants(this).ToList())
            // the same typed question shown elsewhere (two open topics: review round 1; its result's page) says what was typed, the box
            // being typed in left alone; set as the pane's, never as a choice of its own
            if (e is C.TextBox { Tag: TypedAnswer typed } box && !box.IsKeyboardFocusWithin
                     && (_answers.Chosen(typed.Field.Mark) ?? typed.Field.CurrentChoice?.Value ?? typed.Field.Current ?? "") is var said
                     && box.Text != said)
            {
                typed.Syncing = true;
                box.Text = said;
                typed.Syncing = false;
            }
    }

    /// <summary>Whether a check waits or runs (the foot's Save and actions greyed then: GOD-21 walkthrough, 53_recheck_64s).</summary>
    public bool CheckRuns => _checkAgainState.Busy;

    /// <summary>A check began or ended: the foot follows (its Save and actions greyed while it runs, the foot saying it
    /// runs, never "Stale: run the check again" over the check it asked for).</summary>
    private void ActionsFollowCheck() => ExportFoot();

    /// <summary>The answers chosen for <paramref name="fields"/> written as one undo (on Revit's thread), then the check:
    /// SetupDraft.Writes, the very writes the Setup form's Save makes of the same choices (SetupFacts.SaveWrites); an answer
    /// that isn't one of its field's values is said and nothing is written.</summary>
    private void SaveFields(IReadOnlyList<SetupField> fields)
    {
        if (CheckRuns)
        {
            Say(PaneWords.SaveWhileChecking);
            return;
        }
        var (writes, problems) = _answers.Writes(fields);
        if (problems.Count > 0)
        {
            Say(string.Join(" ", problems));
            return;
        }
        if (writes.Count == 0)
        {
            Say("Nothing to save yet: choose an answer first.");
            return;
        }
        AskCheck(() => _saveAnswers(writes));
    }

    /// <summary>A write that checks after it (the foot's Save N answers and check, a room use or a not-a-stair confirmed)
    /// asked for: the pane busy at the click, as Check again's (the header "Checking…", the foot's Save greyed), so no
    /// second is queued while Revit hasn't taken this one (GOD-45, as Setup's Save); refused while one already waits or
    /// runs. The pane's handler ends it on every path (ResultsPane.PostCheck).</summary>
    private void AskCheck(Action go)
    {
        if (CheckRuns)
        {
            Say(PaneWords.SaveWhileChecking);
            return;
        }
        Busy(true);
        go();
    }

    public void OpenProjectInformation() => _projectInformation();

    // ---- the room uses read from their Functions (UseReadings; IDetailHost) ------------------------------------

    public IReadOnlyList<UseReading> UseReadings => _content?.Model?.UseReadings ?? [];

    public int UseReadingsAsked(string resultId) =>
        _content?.Model is { Views: { } views } model ? Reading.UseReadings.AskedOn(views, resultId, model.UseReadings) : 0;

    /// <summary>The list (room, the use read, the Function it came from), each ticked, then "Confirm N rooms": the
    /// ticked ones written into Gordium: Use (one transaction) and the project checked again. Cancel writes nothing.</summary>
    public void ConfirmUseReadings()
    {
        // never a dialog while a check waits or runs: its ticks could only be refused once confirmed (review round 5 of
        // GOD-45); said before anything is chosen
        if (CheckRuns)
        {
            Say(PaneWords.ConfirmWhileChecking);
            return;
        }
        var shown = UseReadings;
        if (shown.Count == 0 || _content?.Model?.Stale is not null)
        {
            Say(shown.Count == 0 ? "" : $"The model changed since this check: {CheckWords.RunAgain}{CheckWords.AtTop} first.");
            return;
        }
        // the end-only rooms first, then those a route may cross once confirmed, under what confirming them says
        // (the cold review's finding 2: confirming Other says the room is no corridor or lobby)
        var list = new C.StackPanel();
        var boxes = new List<C.CheckBox>();
        foreach (var (group, words) in new[] { (Reading.UseReadings.EndOnly(shown), Reading.UseReadings.EndOnlyMeans),
                                               (Reading.UseReadings.MayBeCrossed(shown), Reading.UseReadings.OtherMeans) })
        {
            if (group.Count == 0)
                continue;
            list.Children.Add(new C.TextBlock { Text = words, TextWrapping = W.TextWrapping.Wrap, FontWeight = W.FontWeights.SemiBold,
                                                Margin = new W.Thickness(0, boxes.Count == 0 ? 0 : 10, 0, 4) });
            foreach (var r in group)
            {
                // the line wraps (Europa's live check, 2026-12-07: a string as Content is one line, and "Accessory
                // storage or mechanical equipment room" was cut off at the dialog's edge, unread)
                var b = new ClickTick { Content = new C.TextBlock { Text = Reading.UseReadings.Line(r), TextWrapping = W.TextWrapping.Wrap },
                                         IsChecked = true, Tag = r.Id, Margin = new W.Thickness(0, 2, 0, 2) };
                boxes.Add(b);
                list.Children.Add(b);
            }
        }
        var ok = new C.Button { Content = Reading.UseReadings.ConfirmWords(boxes.Count), IsDefault = true, Padding = new W.Thickness(12, 3, 12, 3) };
        var cancel = new C.Button { Content = "Cancel", IsCancel = true, Padding = new W.Thickness(12, 3, 12, 3), Margin = new W.Thickness(8, 0, 0, 0) };
        foreach (var b in boxes)
            b.Click += (_, _) => ok.Content = Reading.UseReadings.ConfirmWords(boxes.Count(x => x.IsChecked == true));
        var buttons = new C.StackPanel { Orientation = C.Orientation.Horizontal, HorizontalAlignment = W.HorizontalAlignment.Right,
                                         Margin = new W.Thickness(0, 10, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var page = new C.StackPanel { Margin = new W.Thickness(14) };
        page.Children.Add(new C.TextBlock { Text = Reading.UseReadings.Intro, TextWrapping = W.TextWrapping.Wrap, Margin = new W.Thickness(0, 0, 0, 8) });
        if (Reading.UseReadings.SaysMechanical(shown))
            page.Children.Add(new C.TextBlock { Text = Reading.UseReadings.MechanicalMeans, TextWrapping = W.TextWrapping.Wrap,
                                                Margin = new W.Thickness(0, 0, 0, 8) });
        page.Children.Add(new C.ScrollViewer { Content = list, MaxHeight = 420, VerticalScrollBarVisibility = C.ScrollBarVisibility.Auto });
        page.Children.Add(buttons);
        var dialog = new W.Window
        {
            Title = "Gordium: confirm the room uses", Content = page, Width = 520, SizeToContent = W.SizeToContent.Height,
            WindowStartupLocation = W.WindowStartupLocation.CenterOwner, ResizeMode = W.ResizeMode.NoResize,
            ShowInTaskbar = false,
        };
        // owned by Revit's main window (the cold review's finding 6), as the picking card's Esc finds it
        // (ResultsPane.CancelPick): kept above Revit and centred on it, never left behind or above other programs
        var main = System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle;
        if (main != IntPtr.Zero)
            _ = new W.Interop.WindowInteropHelper(dialog) { Owner = main };
        else
            dialog.WindowStartupLocation = W.WindowStartupLocation.CenterScreen;
        ok.Click += (_, _) => dialog.DialogResult = true;
        if (dialog.ShowDialog() != true)
            return;
        var leftOut = boxes.Where(b => b.IsChecked != true).Select(b => b.Tag).OfType<string>().ToList();
        var writes = Reading.UseReadings.Writes(shown, leftOut);
        if (writes.Count == 0)
        {
            Say(Reading.UseReadings.NothingTicked);
            return;
        }
        AskCheck(() => ConfirmReadings(writes));
    }

    // ---- "Is this a stair?": the elements only their names say are no stair (NotAStairReadings; IDetailHost; ST-16) --

    public IReadOnlyList<NotAStairSuggestion> NotAStairReadings => _content?.Model?.NotAStairReadings ?? [];

    public int NotAStairAsked(string resultId) =>
        _content?.Model is { Views: { } views } model ? Reading.NotAStairReadings.AskedOn(views, resultId, model.NotAStairReadings) : 0;

    /// <summary>The list (each element and what its name says), each ticked "not a stair", then "Confirm N are not
    /// stairs": Gordium: Not a stair Yes written on the ticked ones (one transaction) and the project checked again.
    /// Cancel writes nothing; an element unticked is left blank (never a No), so it still keeps the stairs in review.</summary>
    public void ConfirmNotAStair()
    {
        // never a dialog while a check waits or runs: its ticks could only be refused once confirmed (review round 5 of
        // GOD-45); said before anything is chosen
        if (CheckRuns)
        {
            Say(PaneWords.ConfirmWhileChecking);
            return;
        }
        var shown = NotAStairReadings;
        if (shown.Count == 0 || _content?.Model?.Stale is not null)
        {
            Say(shown.Count == 0 ? "" : $"The model changed since this check: {CheckWords.RunAgain}{CheckWords.AtTop} first.");
            return;
        }
        var list = new C.StackPanel();
        var boxes = new List<C.CheckBox>();
        foreach (var s in shown)
        {
            var b = new ClickTick { Content = new C.TextBlock { Text = Reading.NotAStairReadings.Line(s), TextWrapping = W.TextWrapping.Wrap },
                                     IsChecked = true, Tag = s.Id, Margin = new W.Thickness(0, 2, 0, 2) };
            boxes.Add(b);
            list.Children.Add(b);
        }
        var ok = new C.Button { Content = Reading.NotAStairReadings.ConfirmWords(boxes.Count), IsDefault = true, Padding = new W.Thickness(12, 3, 12, 3) };
        var cancel = new C.Button { Content = "Cancel", IsCancel = true, Padding = new W.Thickness(12, 3, 12, 3), Margin = new W.Thickness(8, 0, 0, 0) };
        foreach (var b in boxes)
            b.Click += (_, _) => ok.Content = Reading.NotAStairReadings.ConfirmWords(boxes.Count(x => x.IsChecked == true));
        var buttons = new C.StackPanel { Orientation = C.Orientation.Horizontal, HorizontalAlignment = W.HorizontalAlignment.Right,
                                         Margin = new W.Thickness(0, 10, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var page = new C.StackPanel { Margin = new W.Thickness(14) };
        page.Children.Add(new C.TextBlock { Text = Reading.NotAStairReadings.Intro, TextWrapping = W.TextWrapping.Wrap, Margin = new W.Thickness(0, 0, 0, 8) });
        page.Children.Add(new C.ScrollViewer { Content = list, MaxHeight = 420, VerticalScrollBarVisibility = C.ScrollBarVisibility.Auto });
        page.Children.Add(buttons);
        var dialog = new W.Window
        {
            Title = "Gordium: is this a stair?", Content = page, Width = 520, SizeToContent = W.SizeToContent.Height,
            WindowStartupLocation = W.WindowStartupLocation.CenterOwner, ResizeMode = W.ResizeMode.NoResize,
            ShowInTaskbar = false,
        };
        // owned by Revit's main window, as the room uses' confirm is
        var main = System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle;
        if (main != IntPtr.Zero)
            _ = new W.Interop.WindowInteropHelper(dialog) { Owner = main };
        else
            dialog.WindowStartupLocation = W.WindowStartupLocation.CenterScreen;
        ok.Click += (_, _) => dialog.DialogResult = true;
        if (dialog.ShowDialog() != true)
            return;
        var leftOut = boxes.Where(b => b.IsChecked != true).Select(b => b.Tag).OfType<string>().ToList();
        var writes = Reading.NotAStairReadings.Writes(shown, leftOut);
        if (writes.Count == 0)
        {
            Say(Reading.NotAStairReadings.NothingTicked);
            return;
        }
        AskCheck(() => ConfirmNotStairs(writes));
    }

    // ---- check sets (docs/decisions/2026-11-29_check_sets.md; IListHost) --------------------------------------

    /// <summary>The check's views for the check sets chosen: the choice the project keeps, read with this check (a
    /// teammate's change too: a choice made here is written before the next check reads it, as the two are queued in
    /// order); none read, the one chosen here for this project; none at all, every set.</summary>
    private PanelContent WithSets(PanelContent content)
    {
        var key = content.Key ?? content.Project;
        if (content.Sets is { } stored)
            _chosen[key] = stored;
        return content.Model?.Views is { } all && _chosen.TryGetValue(key, out var choice)
            ? content with { Model = content.Model with { Views = ResultViews.Filtered(all, choice) } }
            : content;
    }

    /// <summary>The code menu's tag (the renders find it by it).</summary>
    internal const string CodeMenuTag = "pane.code_menu";

    /// <summary>The code menu: All codes, then each code book the check ran, by name (CodeMenu: no phase, no pick that turns a
    /// topic off), the choice shown selected.</summary>
    private C.ComboBox CodeMenuBox(CheckSetsShown sets)
    {
        var items = CodeMenu.Items(sets);
        var menu = new C.ComboBox
        {
            MinWidth = 200, MaxDropDownHeight = 420, Margin = new W.Thickness(0, 0, 0, 4), Tag = CodeMenuTag,
            ToolTip = PaneWords.CodeMenuTip,
        };
        W.Automation.AutomationProperties.SetName(menu, "Codes shown");
        string? group = null;
        foreach (var item in items)
        {
            if (item.Group != group && item.Group != "all")
                menu.Items.Add(new C.ComboBoxItem
                {
                    Content = Typed(new C.TextBlock { Text = item.Group == "phase" ? "PHASES" : item.Group == "book" ? "CODE BOOKS" : "CHECK SETS" }, "type.overline"),
                    IsEnabled = false, Focusable = false,
                });
            group = item.Group;
            menu.Items.Add(new C.ComboBoxItem { Content = item.Words, Tag = item.Choice });
        }
        var at = CodeMenu.Selected(items, sets);
        if (at >= 0)
            menu.SelectedItem = menu.Items.OfType<C.ComboBoxItem>().First(i => ReferenceEquals(i.Tag, items[at].Choice));
        else
        {
            // the architect's own mix: its title, shown and not pickable
            var mix = new C.ComboBoxItem { Content = sets.Choice.Title(sets.Catalog), IsEnabled = false };
            menu.Items.Insert(0, mix);
            menu.SelectedItem = mix;
        }
        // a pick is applied once, when the list closes on it (a click, or Enter), never on each line Up and Down pass: on
        // the closed menu they open the list instead (review round 1: each line passed rebuilt the pane and wrote the
        // choice to Project Information); the keyboard stays on the new menu
        // review round 2: every key that would change the closed menu (Up, Down, Home, End, Page Up, Page Down; typed
        // letters with text search off) opens the list instead, so what the menu shows is always what is applied
        menu.IsTextSearchEnabled = false;
        menu.PreviewKeyDown += (_, e) =>
        {
            if (!menu.IsDropDownOpen && e.Key is I.Key.Up or I.Key.Down or I.Key.Home or I.Key.End or I.Key.PageUp or I.Key.PageDown)
            {
                menu.IsDropDownOpen = true;
                e.Handled = true;
            }
        };
        var applied = false;
        void Apply()
        {
            if (applied || menu.SelectedItem is not C.ComboBoxItem { Tag: CheckSetChoice choice } || CodeMenu.SameSets(choice, sets))
                return;
            applied = true;
            var keyboard = menu.IsKeyboardFocusWithin;
            // after the menu's own closing is done (PickSets draws a new menu in its place)
            Dispatcher.InvokeAsync(() =>
            {
                PickSets(choice);
                if (keyboard)
                    (_chips.Children.OfType<C.ComboBox>().FirstOrDefault(c => Equals(c.Tag, CodeMenuTag))
                     ?? Descendants(_list).OfType<C.ComboBox>().FirstOrDefault(c => Equals(c.Tag, CodeMenuTag)))?.Focus();
            });
        }
        menu.DropDownClosed += (_, _) => Apply();
        // and a selection made any other way with the list closed is applied too (never shown and not applied)
        menu.SelectionChanged += (_, _) =>
        {
            if (!menu.IsDropDownOpen)
                Apply();
        };
        return menu;
    }

    public CheckSetsShown? Sets => _content?.Model?.Views?.Sets;

    /// <summary>The chapters the pane lists for the check sets chosen (the code menu's pick).</summary>
    internal IReadOnlyList<CodeBook> Chapters => _content?.Model?.Views?.Chapters ?? [];

    /// <summary>The check sets chosen: the views made again from the same answer (nothing checked again: the checker
    /// ran every rule), the chips and the list redrawn, and the choice kept on Project Information for the team.</summary>
    public void PickSets(CheckSetChoice choice)
    {
        ArgumentNullException.ThrowIfNull(choice);
        if (_content?.Model?.Views is not { } views)
            return;
        _chosen[_content.Key ?? _content.Project] = choice;
        // the choice is the content's own from here (a stale redraw or a restore shows it again, never the one read
        // with the check)
        Keep(_content with { Sets = choice, Model = _content.Model with { Views = ResultViews.Filtered(views, choice) } });
        if (_headline is not null && _content.Model.Stale is null)
            _headline.Text = HeadlineWords(_content.Model);
        _sub.Text = SubWords(_content);                          // the header's time (or stale words) with the choice
        var model = _content.Model;
        _headline = null;            // the entries made again: Details sets it when drawn (review round 3)
        _summary = () => Summary(model, ResultRows.Layout(model), model.Stale is not null);
        Chips(Stale);
        Relayout();
        KeepSets(choice);
    }

    /// <summary>Keeps a topic choice on Project Information: every write of it goes here. Never on a zoning-only check,
    /// whose choice is forced for it (Ben's decision 1 of 2026-12-06): the project's own is kept as it was (review rounds 1
    /// and 2).</summary>
    private void KeepSets(CheckSetChoice choice)
    {
        if (_content?.ZoningOnly != true)
            SaveSets(choice.Words());
    }

    private static T? Find<T>(W.DependencyObject root) where T : W.DependencyObject
    {
        for (var i = 0; i < M.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = M.VisualTreeHelper.GetChild(root, i);
            if (c is T t)
                return t;
            if (Find<T>(c) is { } d)
                return d;
        }
        return null;
    }

    /// <summary>A fold after the rows opened or closed: kept across redraws.</summary>
    public void FoldChanged(FoldItem fold)
    {
        if (fold.Open)
            _openFolds.Add(fold.Title);
        else
            _openFolds.Remove(fold.Title);
    }

    private static T? Within<T>(object? source) where T : W.DependencyObject
    {
        for (var d = source as W.DependencyObject; d is not null; d = d is W.Media.Visual or W.Media.Media3D.Visual3D ? M.VisualTreeHelper.GetParent(d) : W.LogicalTreeHelper.GetParent(d))
            if (d is T t)
                return t;
        return null;
    }

    // ---- the cause cards and the looked-at ticks (ICauseHost, PR 6) ----------------------------------------

    public IReadOnlyList<CauseCard> AllCards => _content?.Model?.Causes ?? [];

    /// <summary>The worker's cards joined where they share one fix, ranked (Fixes.Of; the intuitive pane, change 4).</summary>
    public IReadOnlyList<Fix> Groups => _groups ??= Fixes.Of(AllCards, Labels);

    private IReadOnlyList<Fix>? _groups;

    public bool AllShown => _allCards;

    public void ShowAllCards(bool all)
    {
        _allCards = all;
        Relayout();
    }

    public bool IsOpen(Fix group) => _openCards.Contains(group.Key);

    public void SetOpen(Fix group, bool open)
    {
        if (open)
            _openCards.Add(group.Key);
        else
            _openCards.Remove(group.Key);
        Relayout();
    }

    /// <summary>A card's one button: Show or Set in Properties (its elements selected, on Revit's thread), Open
    /// Project Information, or the card opened on its results (measure by hand, decide).</summary>
    public void Act(Fix group, CardAction action)
    {
        var first = group.Members[0];
        switch (action)
        {
            case CardAction.Show or CardAction.ShowAndProperties:
                _card(new CardRequest(first, action, Fixes.ShowIds(group, Labels), Short(group.Title)));
                break;
            case CardAction.ProjectInformation:
                _projectInformation();
                Say(Fixes.Note(group) ?? "");
                break;
            case CardAction.ByHand or CardAction.Decide:
                if (!IsOpen(group))
                    SetOpen(group, true);
                break;
        }
    }

    public void ShowRoom(CauseCard card, CauseRoom room) => _card(new CardRequest(card, CardAction.Show, [room.Id], room.Name));

    public void OpenRow(string id)
    {
        if (!ShowsFirstCard)                                     // no result opens over the first-check card
            OpenDetail(id);
    }

    /// <summary>Every write of the pane's content (its one setter): a check's (stale once the model changed), the
    /// Setup form's (no rows, nothing to set), or null when its rows are taken down (UI changes 13 to 15: PaneExtras).</summary>
    internal static event Action<ResultsView, PanelContent?>? Shown;

    /// <summary>The selection strip's place, under the header (UI change 14: PaneExtras fills it).</summary>
    internal C.Border SelectionSlot { get; } = new();

    /// <summary>The folds over a result opened (its code book's way, its issue group, its "Reviewed by you"), keeping the
    /// filter, search and view: a check begun from its detail lands back on it (review rounds 1 and 3 of PR 3). A row the
    /// filter or search still hides opens nothing: the folds are put back as the new check opened them (round 4).</summary>
    private void OpenFoldsTo(string id)
    {
        if (_content?.Model?.Views is not { } views)
            return;
        var before = new HashSet<string>(_openView, StringComparer.Ordinal);
        var keys = Calm ? CalmPane.PathTo(views, id, _content?.Questions, _answers)
            : ResultViewList.WayTo(views, _view, id, _content?.Questions, _answers) is var (to, way) && to == _view ? way : null;
        if (keys is { Count: > 0 })
            _openView.UnionWith(keys);
        Relayout();
        if (OpenByYouHolding(id, _entries) is { } held)
        {
            _openView.Add(held);
            Relayout();
        }
        if (Details.Among(_entries, id).Item2 < 0)
        {
            _openView.Clear();
            _openView.UnionWith(before);
            Relayout();
        }
    }

    /// <summary>A result opened from the selection strip (UI change 14): its detail, after clearing a filter, a search
    /// or the fold that hides it in the list.</summary>
    internal void OpenResult(string id)
    {
        // no result opens over "What should Gordium check first?": the choice is made first (review round 1)
        if (ShowsFirstCard)
            return;
        // ticked done, it is in its section's "Reviewed by you", folded (GOD-12 item 2b): that opened first, so the filter
        // and the search it is shown under are kept (review round 2: the fallbacks below reset them before this ran)
        if (OpenByYouHolding(id, _entries) is { } byYou)
        {
            _openView.Add(byYou);
            Relayout();
        }
        // the calm pane: a fail opens in its code book, the way to it opened (the one tree), and the issue group holding it
        // opened too (GOD-17: repeated fails of one cause are one red line), so the filter it is shown under is kept
        if (Calm && _content?.Model?.Views is { } calmViews && _search.Text.Length == 0
            && _placed.FirstOrDefault(p => p.Row.Id == id)?.Row.Verdict == Gordium.Worker.Verdict.DoesNotComply
            && CalmPane.PathTo(calmViews, id, _content?.Questions, _answers) is { Count: > 0 } failWay && !failWay.All(_openView.Contains))
        {
            _openView.UnionWith(failWay);
            Relayout();
            if (OpenByYouHolding(id, _entries) is { } failGroup)          // (GOD-17 review round 1)
            {
                _openView.Add(failGroup);
                Relayout();
            }
        }
        // a filter may prune the result (a fail never): the tree shows everything again to reach it
        if (Calm && !_entries.OfType<ListRowEntry>().Any(e => e.Row.Row.Id == id) && PaneTree.FilterOf(_openView) != PaneFilter.All)
        {
            PaneTree.Choose(_openView, PaneFilter.All);
            Relayout();
        }
        if (!_entries.OfType<ListRowEntry>().Any(e => e.Row.Row.Id == id))

        {
            _filter = ListFilter.All;
            _opened.Add(ListSection.Complies);
            if (_content?.Model?.Views is { } views)
            {
                // the calm pane: a fail in the fails stack, any other result in its code book (GOD-7: the calm list holds
                // By code's tree under the same keys, so the way By code finds is opened in the calm list itself)
                var calm = Calm ? CalmPane.PathTo(views, id, _content?.Questions, _answers) : null;
                var (to, keys) = calm is { Count: > 0 } ? (ResultsViewKind.Topics, calm)
                    : ResultViewList.WayTo(views, Calm ? ResultsViewKind.ByCode : _view, id, _content?.Questions, _answers);
                _view = Calm ? ResultsViewKind.Topics : to;
                _openView.UnionWith(keys);
            }
            _search.Text = "";
            Chips(_content?.Model?.Stale is not null);
            Relayout();
        }
        // still folded once the way to it opened (it was under another filter, or the search hid it): that opened too
        if (OpenByYouHolding(id, _entries) is { } held)
        {
            _openView.Add(held);
            Relayout();
        }
        OpenDetail(id);
    }

    public IReadOnlyDictionary<string, string>? Labels => _content?.Labels;

    public IReadOnlyList<ListRow> Placed => _placed;

    public bool Stale => _content?.Model?.Stale is not null;

    public LookedAt Looked => _looked;

    public void TickCard(Fix group, bool ticked)
    {
        _looked.SetCard(group.Key, ticked);
        RefreshTicks();
    }

    public void TickRow(ListRow row, bool ticked)
    {
        _looked.SetRow(row, ticked);
        RefreshTicks();
    }

    public bool IsLooked(string id) => _looked.Row(id);

    /// <summary>The open result's saved "Reviewed" (GOD-12 item 2a): the row's own tick (TickHandCheck: kept in
    /// the project, one Ctrl+Z, never a pass, not while stale).</summary>
    public void TickDetailDone(bool done)
    {
        if (DetailRow() is { } r)
            TickHandCheck(r.Row, done);
    }

    /// <summary>Every tick and progress line on screen shown as the ticks are now (a tick in a card's rows, in the list
    /// and in the detail is one tick; the result page's Done tick as the hand checks say it), without making the list again (its scroll and selection stay).</summary>
    private void RefreshTicks()
    {
        foreach (var root in new W.DependencyObject?[] { _list, _detail })
            if (root is not null)
                foreach (var e in Descendants(root))
                    switch (e)
                    {
                        case C.CheckBox { Tag: CauseCardsView.TickTag t } box:
                            box.IsChecked = t.Card ? _looked.Card(t.Key) : _looked.Row(t.Key);
                            break;
                        // the result page's "Reviewed" (GOD-12 item 2a), as the ticks say now: a save refused
                        // puts it back as Project Information keeps it (review round 1: it stayed ticked)
                        case C.CheckBox { Tag: DetailView.DoneTag } done:
                            done.IsChecked = _detailId is { } id && DoneOf(id) == true;
                            break;
                        case C.TextBlock { Tag: CauseCardsView.ProgressTag } line:
                            line.Text = Fixes.Progress(_looked, Groups, _placed);        // the same words as when drawn
                            break;
                    }
    }

    private static IEnumerable<W.DependencyObject> Descendants(W.DependencyObject root)
    {
        for (var i = 0; i < M.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = M.VisualTreeHelper.GetChild(root, i);
            yield return c;
            foreach (var d in Descendants(c))
                yield return d;
        }
    }

    /// <summary>A cause's words up to its first ": " (the names after it are on the card), for the panel's line.</summary>
    private static string Short(string words) =>
        words.IndexOf(": ", StringComparison.Ordinal) is var at and > 0 ? words[..at] : words;

    // ---- small pieces --------------------------------------------------------------------------------------

    private const string Body = "type.body";
    private const string Caption = "type.caption";

    /// <summary>The text with its type token's style (size, weight, family).</summary>
    private static C.TextBlock Typed(C.TextBlock t, string token) => EntryView.Typed(t, token);

    /// <summary>The text in a colour token.</summary>
    private static C.TextBlock Ink(C.TextBlock t, string token) => EntryView.Ink(t, token);

    /// <summary>The status's glyph, then the words that say it: shape and word together, never colour alone.</summary>
    private static C.DockPanel WithGlyph(PanelStatus status, W.UIElement words, double size, double gap = 6)
    {
        var glyph = PanelLook.Glyph(status, size);
        glyph.Margin = new W.Thickness(0, 0, gap, 0);
        var line = new C.DockPanel { LastChildFill = true };
        C.DockPanel.SetDock(glyph, C.Dock.Left);
        line.Children.Add(glyph);
        line.Children.Add(words);
        return line;
    }

    /// <summary>A banner: a glyph and its words on a fill, outlined.</summary>
    private static C.Border Banner(PanelStatus status, string fill, string outline, W.UIElement words, double bottom)
    {
        var b = new C.Border
        {
            Child = WithGlyph(status, words, size: 16), BorderThickness = new W.Thickness(1), CornerRadius = new W.CornerRadius(4),
            Padding = new W.Thickness(8, 5, 8, 5), Margin = new W.Thickness(0, 0, 0, bottom),
        };
        b.SetResourceReference(C.Border.BackgroundProperty, fill);
        b.SetResourceReference(C.Border.BorderBrushProperty, outline);
        return b;
    }

    /// <summary>One count as the worker said it, with its status's glyph, on its status's fill.</summary>
    private static C.Border Chip(CountChip chip, bool stale)
    {
        var status = StatusLook.Of(chip.Tone, stale);
        var b = new C.Border
        {
            Child = WithGlyph(status, Typed(new C.TextBlock { Text = PaneWords.Count(chip.Words) }, Caption), size: 10, gap: 4),
            BorderThickness = new W.Thickness(1), CornerRadius = new W.CornerRadius(8), Padding = new W.Thickness(5, 1, 6, 1),
            Margin = new W.Thickness(0, 2, 3, 0),
        };
        b.SetResourceReference(C.Border.BackgroundProperty, StatusLook.ChipBackground(status));
        b.SetResourceReference(C.Border.BorderBrushProperty, StatusLook.Colour(status));
        return b;
    }

    /// <summary>A text that keeps its room but isn't drawn (WPF marks it off-screen for screen readers): the progress
    /// card's steady height.</summary>
    private static C.TextBlock Hidden(C.TextBlock t)
    {
        t.Visibility = W.Visibility.Hidden;
        return t;
    }

    /// <summary>The tag of the progress card's line of the checker's stage.</summary>
    internal const string StepLineTag = "progress.step";

    /// <summary>A line held to one line: cut with "…" where it is longer, its whole words on hover and to a screen reader.</summary>
    private static C.TextBlock OneLine(C.TextBlock t, string whole)
    {
        t.TextWrapping = W.TextWrapping.NoWrap;
        t.TextTrimming = W.TextTrimming.CharacterEllipsis;
        t.ToolTip = whole;
        t.Tag = StepLineTag;
        W.Automation.AutomationProperties.SetName(t, whole);
        return t;
    }

    /// <summary>Small muted words: the caption type in text.muted (a colour token, never a faded opacity, so its
    /// contrast is the one tested).</summary>
    private static C.TextBlock Small(string text, double top = 0, double right = 0, double bottom = 0) =>
        Ink(Typed(new C.TextBlock { Text = text, TextWrapping = W.TextWrapping.Wrap, Margin = new W.Thickness(0, top, right, bottom) }, Caption),
            PanelTokens.TextMuted);
}
