using System.Windows;
using Gordium.Revit.Reading;

namespace Gordium.Revit.Addin;

/// <summary>The add-in's own results view, driven step by step as the pane is (the callbacks only note what was asked).</summary>
internal sealed class Pane
{
    private readonly ResultsView _view;

    /// <param name="theme">The pane's theme.</param>
    /// <param name="asked">What the pane asked of Revit, noted.</param>
    /// <param name="saveTicks">What saving a Done tick does (default: nothing, the save never answers); a render answers
    /// it to show a save refused.</param>
    public Pane(PanelTheme theme, List<string> asked, Action<string, bool, Action<bool?>>? saveTicks = null)
    {
        _view = new ResultsView(r => asked.Add("zoom " + r.Id), r => asked.Add("select " + r.Id), () => asked.Add("check again"),
                                () => asked.Add("project information"), c => asked.Add($"card {c.Action} {c.Elements.Count}"),
                                () => asked.Add("set up"), theme, saveAnswers: _ => SavedAnswers++)
        {
            SaveSets = w => asked.Add("sets " + w),
            EditTypeOf = (uid, _) => asked.Add("edit type " + uid),
            SaveTicks = saveTicks ?? ((_, _, _) => { }),
            DetailsTab = () => asked.Add("details tab"),
            ResultsTabNone = () => asked.Add("results tab none"),
        };
    }

    public FrameworkElement View => _view;

    /// <summary>How many times the results foot's Save N answers and check went ahead (ResultsPane's write, only counted).</summary>
    public int SavedAnswers { get; private set; }

    /// <summary>The check asked for ended with none begun (a write refused, ResultsPane.CheckAskEnded).</summary>
    public void EndProgress() => _view.EndProgress();

    /// <summary>What each flat list's Save wrote, in a live form (the flow's Revit write, here only recorded).</summary>
    public List<(string List, IReadOnlyList<MarkWrite> Writes)> Saved { get; } = [];

    /// <summary>How many times Save and check went ahead, in a live form (the flow's save and check, here only counted).</summary>
    public int SaveAndChecks { get; private set; }

    /// <summary>How many times the live form asked Revit to show (zoom to) elements.</summary>
    public int Zooms { get; private set; }

    /// <summary>The elements the last show asked for (their UniqueIds).</summary>
    public IReadOnlyList<string> Zoomed { get; private set; } = [];

    /// <summary>What Revit is taken to have done when the live form's rooms Gordium can't read are shown (GOD-236).</summary>
    public RoomsShown ShowsRooms { get; set; } = new(0, 0, 0, null, false, false, false, true);

    public void Setup(string title, SetupScreen screen, SetupDraft draft, HashSet<string>? open = null, string? key = null) =>
        Setup(title, screen, draft, open, key, live: false);

    /// <summary>The form, <paramref name="live"/>: drawn again on every redraw it asks for (a card opened, Back), its list
    /// page's Accept taken as written whole (as the flow does once Revit commits it: ListPages.Saved).</summary>
    public void Setup(string title, SetupScreen screen, SetupDraft draft, HashSet<string>? open, string? key, bool live)
    {
        open ??= [];
        if (live)
        {
            SetupHandlers? drawn = null;
            drawn = new SetupHandlers((_, _) => { }, (mark, value) => Typed(draft, mark, value), () => SaveAndChecks++, () => { }, _ => { }, _ => { }, () => { }, () => { }, () => { },
                                     () => _view.RedrawSetup(screen, draft, drawn!, null, open))
            {
                ZoningOnly = () => SaveAndChecks++,
                Zoom = ids =>
                {
                    Zooms++;
                    Zoomed = ids;
                },
                ShowRoomsHere = (_, done) => done(ShowsRooms),
                AcceptList = (list, _, words) =>
                {
                    ListPages.Forget(screen, draft, list);          // as the flow does once written (its own answers with it)
                    ListPages.Saved(open, list, words);
                    _view.RedrawSetup(screen, draft, drawn!, null, open);
                },
                // a room's chip pressed, as SetupFlow's (GOD-76; a per-room mark's chips: they read the draft as drawn)
                Chip = (list, mark, box, action) =>
                {
                    if (RoomChips.Press(draft, list, mark, box, action) == ChipResult.HeldYes)
                        open.Add(RoomChips.HeldKey(box.Id));
                    _view.RedrawSetup(screen, draft, drawn!, null, open);
                },
                TickMark = (mark, id, name, yes) =>
                {
                    draft.TickMark(mark, id, name, yes);
                    _view.RedrawSetup(screen, draft, drawn!, null, open);
                },
                // a list's "None of these", as SetupFlow's: each tick taken off in the draft, nothing written
                UntickMarks = (mark, boxes) =>
                {
                    foreach (var (id, name) in boxes)
                        draft.TickMark(mark, id, name, false);
                    _view.RedrawSetup(screen, draft, drawn!, null, open);
                },
                // a flat list's Save, as SetupFlow's: exactly the rows its confirmation showed, then forgotten
                SavePage = (list, name, seen) =>
                {
                    var line = screen.Lines.Single(l => l.Key == list);
                    var writes = FlatTicks.SaveWrites(line, draft, seen);
                    Saved.Add((list, writes));
                    ListPages.Forget(screen, draft, list);
                    ListPages.Saved(open, list, FlatTicks.SavedWords(writes, name));
                    _view.RedrawSetup(screen, draft, drawn!, null, open);
                },
            };
            _view.ShowSetup(title, screen, draft, drawn, null, open, key);
            return;
        }
        // a box typed in follows the draft as the flow's does (SetupFlow's Type: no redraw; emptied, nothing chosen,
        // except a number or length box, kept emptied: SetupDraft.Emptied)
        var h = new SetupHandlers((_, _) => { },
                                  (mark, value) => Typed(draft, mark, value),
                                  () => { }, () => { }, _ => { }, _ => { }, () => { }, () => { }, () => { }, () => { });
        _view.ShowSetup(title, screen, draft, h, null, open ?? [], key);
    }

    private static void Typed(SetupDraft draft, MarkDefinition mark, string value)
    {
        if (value.Trim().Length == 0 && mark.Kind is not (MarkValueKind.Integer or MarkValueKind.Length or MarkValueKind.Area))
            draft.Forget(mark);
        else
            draft.Choose(mark, value);
    }

    /// <summary>A check cancelled: the pane back to what it had (CheckFlow.Restored), the progress ended.</summary>
    public void Cancelled(PanelHad had)
    {
        _view.EndProgress(cancelled: true);                 // as ResultsPane.Cancelled does, in its order (review round 1)
        _view.Restore(had, null);
    }

    /// <summary>A check that failed, as ResultsPane.Failed shows it: the progress ended first (the check no longer runs),
    /// then the error card.</summary>
    public void FailedAfterCheck(CheckFailure failure)
    {
        _view.EndProgress();
        _view.Failed(failure);
    }

    /// <summary>A check ended with nothing sent (a fact still missing), as CheckProject ends it: the pane told, the
    /// progress ended (ResultsPane.ShowSetup ends it before the form is shown again).</summary>
    public void NothingSent()
    {
        _view.NothingSent();
        _view.EndProgress();
    }

    /// <summary>A click on the header's Check again, before Revit takes it (ResultsPane.CheckAgain: View().Busy(true)).</summary>
    public void Click() => _view.Busy(true);

    /// <summary>The street pick waiting for its click (the card over the form).</summary>
    public void Picking(bool on, PickCardWords? words = null) => _view.Picking(on, () => { }, words);

    /// <summary>A check's progress; <paramref name="checking"/>: the project being checked (its document's key), given when
    /// it begins, as CheckRun.Start gives the active document's.</summary>
    public void Progress(CheckStage stage, DateTime since, string? checking = null) => _view.Progress(stage, since, checking);

    /// <summary>An answer chosen in the questions card (the draft only), as a click on its control does it.</summary>
    public void Answer(MarkDefinition mark, string value)
    {
        _view.Answers.Choose(mark, value);
        _view.Answered(mark);
    }

    /// <summary>A check's results shown, in the pane's first view (Topics with check sets, else What to fix) or in
    /// <paramref name="view"/> as the switch picks it. <paramref name="sets"/>: the topics Project Information keeps, as
    /// CheckProject reads them with the check (blank words read as every topic), or null for an answer read without them.</summary>
    public void Show(string project, DateTime when, ResultModel model, IReadOnlyDictionary<string, string> labels,
                     IReadOnlyList<SetupField>? questions = null, string? key = null, ResultsViewKind? view = null,
                     bool chooseFirst = false, bool zoningOnly = false, CheckSetChoice? sets = null,
                     IReadOnlyDictionary<string, ElementFacts>? facts = null, string? coverage = null)
    {
        _view.EndProgress();
        _view.Show(new PanelContent(project, when, model, [], 0, labels, "", "", Questions: questions, Key: key, ChooseFirst: chooseFirst,
                                    ZoningOnly: zoningOnly, Sets: sets) { Facts = facts ?? new Dictionary<string, ElementFacts>(), Coverage = coverage });
        if (view is { } v)
            _view.UseView(v);
    }

    /// <summary>The selection strip in its slot (as PaneExtras puts it there when something is selected in Revit).</summary>
    public void Strip(SelectionAnswer answer) =>
        _view.SelectionSlot.Child = SelectionStrip.Build(answer, _ => { }, () => _view.SelectionSlot.Child = null, all: false, showAll: () => { });

    /// <summary>The detail's "Answer N questions": back to the questions card.</summary>

    public IReadOnlyList<string> FirstFixRows => _view.Groups.Count == 0 ? [] : _view.Groups[0].Rows;

    public void OpenFirstFix() => _view.SetOpen(_view.Groups[0], true);

    public void OpenRow(string id) => _view.OpenRow(id);

    /// <summary>A result opened wherever it is (the way to it opened first), as the selection strip opens one.</summary>
    public void OpenResult(string id) => _view.OpenResult(id);

    /// <summary>The open result's page steps to the next (1) or previous (-1) result, as Alt+Down and Alt+Up do.</summary>
    public void StepDetail(int by) => _view.Step(by);

    /// <summary>The page's "‹ Back": the list again.</summary>
    public void BackToList() => _view.Back();

    /// <summary>Fixes shown at first, fixes in all, and the worker's cause cards.</summary>
    public (int Shown, int Total, int Cards) Cards => (Fixes.Shown(_view.Groups, _view.AllShown).Count, _view.Groups.Count, _view.AllCards.Count);

    public void Stale() => _view.MarkStale();

    /// <summary>A Look up doubts the district the held results were checked on (ResultsPane.ZoneDoubted).</summary>
    public void ZoneDoubted() => _view.MarkStale(StaleReason.ZoneDoubted);

    /// <summary>A tab clicked (GOD-21 idea 3).</summary>
    public void ClickTab(PaneTab tab) => _view.ClickTab(tab);

    /// <summary>The tab selected now.</summary>
    public PaneTab Tab => _view.SelectedTab;

    /// <summary>The Results tab's "Not checked yet", as ResultsPane shows it for a project set up and never checked.</summary>
    public void NotChecked(string project, string key) => _view.NotChecked(project, key);

    /// <summary>The switch (Topics or By code with check sets, What to fix or By code without), or a view the switch
    /// no longer offers forced for its render (the chapters).</summary>
    public void UseView(ResultsViewKind view) =>
        // with check sets By code is no view of its own (GOD-7): its books are the calm list's, under the same keys
        _view.UseView(view == ResultsViewKind.ByCode && _view.Sets is not null ? ResultsViewKind.Topics : view);

    /// <summary>The check sets chosen, as the phase chips and the set toggles choose them.</summary>
    public void Sets(CheckSetChoice choice) => _view.PickSets(choice);

    /// <summary>A topic dragged onto another on the card.</summary>
    public void DropTopic(string set, string target, bool after) => _view.DropTopic(set, target, after);

    /// <summary>"Next topic" pressed on <paramref name="from"/>.</summary>
    public void NextTopic(string from, string to) => _view.NextTopic(from, to);

    /// <summary>"Reorder or change topics".</summary>
    public void ChooseTopics() => _view.ChooseTopics();

    /// <summary>The view shown.</summary>
    public ResultsViewKind View_ => _view.ViewShown;

    /// <summary>The phase the results shown are filtered by (the filter applied to the views, whether it came with the
    /// answer or was kept from an earlier choice: review round 3), or null.</summary>
    public string? Phase => _view.Sets?.Choice.Preset;

    /// <summary>Whether the pane shows "What should Gordium check first?" (CheckFirst).</summary>
    public bool ShowsFirstCard => _view.ShowsFirstCard;

    /// <summary>The check sets the pane is showing, or null.</summary>
    public CheckSetsShown? ShownSets => _view.Sets;

    /// <summary>The chapters the pane lists now (the code menu's pick applied).</summary>
    public IReadOnlyList<CodeBook> ShownChapters => _view.Chapters;

    /// <summary>A group, card or node opened (or folded) by its key.</summary>
    public void Toggle(string key) => _view.ToggleOpen(key);

    /// <summary>Whether a group or a fold of the list is open.</summary>
    public bool IsOpen(string key) => _view.IsOpenKey(key);

    public void Failed(CheckFailure failure) => _view.Failed(failure);

    /// <summary>The checker's progress line (its stage).</summary>
    public void Step(string words) => _view.Step(words);
}
