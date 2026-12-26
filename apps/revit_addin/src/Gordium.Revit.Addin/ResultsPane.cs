using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Gordium.Revit.Reading;

namespace Gordium.Revit.Addin;

/// <summary>
/// Check project's results as a Revit dockable pane, titled "Gordium" (RibbonPlan.PaneTitle) (tabbed with Properties on first use), registered at
/// startup. It holds the one <see cref="ResultsView"/>, the document last checked, and the panel's Revit actions,
/// each run on Revit's thread through <see cref="PanelActions"/>: Check again, select a row's elements (and zoom, on Show), open
/// Project Information. A check asked for by file (CheckProjectCommand.RunRequest) never uses the pane, unless it asks for
/// the pane's own check (its "pane": GOD-6's live proof of the read in slices).
/// </summary>
internal sealed class ResultsPane : IDockablePaneProvider
{
    /// <summary>The pane's id: never changed (Revit keeps where the architect docked it under this id).</summary>
    internal static readonly DockablePaneId Id = new(new Guid("6f4d2a1e-3b7c-4e58-9a0d-2c1b7e5f8a93"));

    private static ResultsView? _view;
    private static Document? _checked;

    internal static void Register(UIControlledApplication app) =>
        app.RegisterDockablePane(Id, RibbonPlan.PaneTitle, new ResultsPane());

    public void SetupDockablePane(DockablePaneProviderData data)
    {
        data.FrameworkElement = View();
        data.VisibleByDefault = false;
        data.InitialState = new DockablePaneState
        {
            DockPosition = DockPosition.Tabbed,
            TabBehind = DockablePanes.BuiltInDockablePanes.PropertiesPalette,
        };
    }

    /// <summary>Whether a check waits for Revit or runs: the pane's own busy state (from Save and check's or Check
    /// again's click) or the one check flow (a check begun from the ribbon). The ribbon's Export items are greyed and
    /// refuse then (<see cref="NotWhileChecking"/>, SaveSummaryCommand, ExportExcelCommand), as the pane's Export is.</summary>
    internal static bool CheckRuns => CheckRun.Flow.Running || _view?.CheckRuns == true;

    private static ResultsView View() => _view ??= new ResultsView(Zoom, Select, CheckAgain, OpenProjectInformation, Card, SetUp, _theme, SaveAnswers, MoreTime)
    {
        SaveSets = SaveSets, ConfirmReadings = ConfirmReadings, ConfirmNotStairs = ConfirmNotStairs, SaveTicks = SaveTicks, SaveTickSet = SaveTickSet, EditTypeOf = EditType,
        // Summary and Export to Excel in the results' foot (PR 7 of the redesign): the ribbon's own, run on Revit's thread
        SaveSummary = () => Post("Summary", _ => SaveSummaryCommand.Run()),
        ExportExcel = () => Post("Export to Excel", _ => ExportExcelCommand.Run()),
        // the two tabs (GOD-21 idea 3): never a check
        DetailsTab = DetailsTab, ResultsTabNone = ResultsTabNone,
    };

    /// <summary>The Project details tab: the setup flow of the project the pane shows (else the active one), where the
    /// architect left it (SetupRun.Resume), else opened as the ribbon's Project details opens it (the summary once set
    /// up, otherwise step 1: CheckProjectCommand.OpenDetails). Nothing is checked.</summary>
    private static void DetailsTab() => Post(PaneTabs.Details, ui =>
    {
        if (TabDocument(ui) is not { } doc)
        {
            Say("Open a project (not a family) to fill in its details.");
            return;
        }
        if (!SetupRun.Resume(ui, doc))
            CheckProjectCommand.OpenDetails(ui, doc);
    });

    /// <summary>The Results tab with no check held for the project shown: the first-time screen for a project never set
    /// up (as Check decides it, from Project Information: SetupRun.ShowBeforeRead), else "Not checked yet" with Check.
    /// Nothing is checked.</summary>
    private static void ResultsTabNone() => Post(PaneTabs.Results, ui =>
    {
        if (TabDocument(ui) is not { } doc)
            return;                                          // no project: the pane stays as it is
        if (PaneTabs.Decide(false, CheckRun.Flow.Running, SetupRun.ShowBeforeRead(doc)) == ResultsTabShows.FirstTime)
            FirstTime(ui, doc);
        else if (!CheckRun.Flow.Running)
        {
            _checked = doc;
            View().NotChecked(doc.Title, DocKeys.Of(doc));
        }
    });

    /// <summary>The project the tabs are for: the one the pane shows, else the active one; null with none open (or a family).</summary>
    private static Document? TabDocument(UIApplication ui) =>
        _checked is { IsValidObject: true } shown ? shown
        : ui.ActiveUIDocument?.Document is { IsFamilyDocument: false } active ? active : null;

    /// <summary>The check sets chosen in the pane, kept on Project Information (<see cref="CheckSetsMark"/>), so the
    /// team sees the same view; nothing is checked again (the checker ran every rule). A write Revit refuses is said,
    /// and the choice holds in the pane.</summary>
    private static void SaveSets(string words) => Post("Save the check sets", ui =>
    {
        if (_checked is not { IsValidObject: true } doc)
            return;
        if (CheckSetsMark.Write(doc, ui.Application, words) is { } why)
            Say(why);
    });

    /// <summary>The "Reviewed" ticks changed in the pane, kept on Project Information (<see cref="HandChecksMark"/>)
    /// in one transaction of Gordium's own (one Ctrl+Z; the results stay current); nothing is checked again. A write Revit
    /// refuses is said, and the tick holds in the pane until the next check.</summary>
    private static void SaveTicks(string key, bool done, Action<bool?> refused) => Post("Save the hand checks", ui =>
    {
        // any tick not saved is taken back off the pane (review round 3: only a busy Revit took it back, so a refused
        // write left the verdict resting on a tick the project doesn't keep), to what Project Information keeps (review
        // round 4: read here, on Revit's thread, so two refused clicks on one box never leave it ticked)
        if (_checked is not { IsValidObject: true } doc)
        {
            refused(null);
            Say($"The project checked is closed: open it and {CheckWords.RunAgain}.");
            return;
        }
        string? why;
        try
        {
            why = HandChecksMark.Write(doc, ui.Application, key, done);
        }
        catch
        {
            refused(Kept(doc, key));
            throw;
        }
        if (why is not null)
        {
            refused(Kept(doc, key));
            Say(why);
        }
    }, () => refused(null));

    /// <summary>A section's ticks (GOD-20's "I checked the by-hand rules here", as plan A5's) kept on Project Information in one
    /// write (one Ctrl+Z), as one tick is; a save not kept says why and hands back the section's fingerprints the project
    /// keeps (null when Revit never ran it).</summary>
    private static void SaveTickSet(IReadOnlyList<string> keys, bool done, Action<IReadOnlySet<string>?> refused) => Post("Save the hand checks", ui =>
    {
        if (_checked is not { IsValidObject: true } doc)
        {
            refused(null);
            Say($"The project checked is closed: open it and {CheckWords.RunAgain}.");
            return;
        }
        string? why;
        try
        {
            why = HandChecksMark.Write(doc, ui.Application, string.Join(" ", keys), done);
        }
        catch
        {
            refused(KeptOf(doc, keys));
            throw;
        }
        if (why is not null)
        {
            refused(KeptOf(doc, keys));
            Say(why);
        }
    }, () => refused(null));

    /// <summary>Which of <paramref name="keys"/> Project Information keeps now; null when it can't be read.</summary>
    private static IReadOnlySet<string>? KeptOf(Document doc, IReadOnlyList<string> keys)
    {
        try
        {
            var kept = HandChecksMark.Read(doc).Keys;
            return keys.Where(kept.Contains).ToHashSet(StringComparer.Ordinal);
        }
        catch (Exception e) when (e is InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
        {
            return null;
        }
    }

    /// <summary>Whether Project Information keeps the tick <paramref name="key"/> now; null when it can't be read.</summary>
    private static bool? Kept(Document doc, string key)
    {
        try
        {
            return HandChecksMark.Read(doc).Keys.Contains(key);
        }
        catch (Exception e) when (e is InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
        {
            return null;
        }
    }

    /// <summary>"Save and check again" in the questions card (UI polish changes 22, 23): the answers written to Project
    /// Information in one transaction (one Ctrl+Z, named for Gordium like the Setup form's Save), then the project
    /// checked again; nothing is checked when a write is refused (the pane says why, and the answers stay chosen).</summary>
    private static void SaveAnswers(IReadOnlyList<MarkWrite> writes) => PostCheck("Save the answers", ui =>
    {
        if (_checked is not { IsValidObject: true } doc)
        {
            Say($"The project checked is closed: open it and {CheckWords.RunAgain}.");
            return;
        }
        // groups ticked here are confirmed for the project's use, kept beside them as Setup's Save keeps it (GOD-64)
        var use = doc.ProjectInformation?.get_Parameter(Marks.Use.Guid) is { StorageType: StorageType.String } u ? u.AsString() : null;
        writes = GroupsUseMark.Ready(doc, ui.Application, GroupsFollowUse.WithUse(writes, use));
        var (applied, refused, status) = RevitMarks.Write(doc, SetupWrites.FactsTransaction, writes);
        Trial.Log("answers", new Dictionary<string, object?>
        {
            ["document"] = doc.Title, ["transaction"] = SetupWrites.FactsTransaction, ["status"] = status,
            ["applied"] = applied, ["refused"] = refused,
        });
        if (refused.Count > 0 || status is not ("Committed" or "Nothing"))
        {
            Say(PaneWords.AnswersNotSaved(refused, applied.Count, status));
            return;
        }
        Say(applied.Count == 0 ? "" : $"Saved {applied.Count} (Ctrl+Z undoes it).");
        if (CheckRun.Start(ui, doc) is { } refusedCheck)
            Say(refusedCheck);
    });

    /// <summary>"Confirm the readings" on the page of a result waiting on the Gordium: Use card (UseReadings): each room use confirmed written into the
    /// room's Gordium: Use in one transaction (one Ctrl+Z), as the questions card's Save writes, then the project checked
    /// again so the rows decide as if the architect had set them; nothing is checked when a write is refused.</summary>
    private static void ConfirmReadings(IReadOnlyList<MarkWrite> writes) => PostCheck("Confirm the room uses", ui =>
    {
        if (_checked is not { IsValidObject: true } doc)
        {
            Say($"The project checked is closed: open it and {CheckWords.RunAgain}.");
            return;
        }
        var (applied, refused, status) = RevitMarks.Write(doc, UseReadings.Transaction, writes);
        Trial.Log("use_readings", new Dictionary<string, object?>
        {
            ["document"] = doc.Title, ["transaction"] = UseReadings.Transaction, ["status"] = status,
            ["applied"] = applied, ["refused"] = refused,
        });
        if (refused.Count > 0 || status is not ("Committed" or "Nothing"))
        {
            Say(UseReadings.NotWritten(refused, applied.Count, status));
            return;
        }
        Say(applied.Count == 0 ? "" : $"Confirmed {applied.Count} room use{(applied.Count == 1 ? "" : "s")} (Ctrl+Z undoes it).");
        if (CheckRun.Start(ui, doc) is { } refusedCheck)
            Say(refusedCheck);
    });

    /// <summary>"Is this a stair?" on a stair result's page (NotAStairReadings, ST-16): Gordium: Not a stair Yes written on each
    /// element the architect confirmed, in one transaction (one Ctrl+Z), then the project checked again; nothing is
    /// checked when a write is refused.</summary>
    private static void ConfirmNotStairs(IReadOnlyList<MarkWrite> writes) => PostCheck("Confirm the elements that are not stairs", ui =>
    {
        if (_checked is not { IsValidObject: true } doc)
        {
            Say($"The project checked is closed: open it and {CheckWords.RunAgain}.");
            return;
        }
        var (applied, refused, status) = RevitMarks.Write(doc, NotAStairReadings.Transaction, writes);
        Trial.Log("not_a_stair_confirmed", new Dictionary<string, object?>
        {
            ["document"] = doc.Title, ["transaction"] = NotAStairReadings.Transaction, ["status"] = status,
            ["applied"] = applied, ["refused"] = refused,
        });
        if (refused.Count > 0 || status is not ("Committed" or "Nothing"))
        {
            Say(NotAStairReadings.NotWritten(refused, applied.Count, status));
            return;
        }
        Say(applied.Count == 0 ? "" : NotAStairReadings.Done(applied.Count));
        if (CheckRun.Start(ui, doc) is { } refusedCheck)
            Say(refusedCheck);
    });

    /// <summary>Revit's theme as the panel last read it (light until read).</summary>
    private static PanelTheme _theme = PanelTheme.Light;

    /// <summary>Follows Revit's light or dark theme (UIThemeManager.CurrentTheme): read at startup and on every
    /// ThemeChanged (Revit 2024+), the panel's token dictionary swapped when it differs. Never throws out of Revit's
    /// event: a theme that can't be read keeps the panel as it is, and says so in the log.</summary>
    internal static void FollowTheme()
    {
        try
        {
            var theme = PanelLook.OfRevit(UIThemeManager.CurrentTheme);
            if (theme == _theme && _view is not null)
                return;
            _theme = theme;
            _view?.UseTheme(theme);
        }
        catch (Exception x)       // never out of Revit's event
        {
            Trial.Log("results_panel", new Dictionary<string, object?> { ["theme"] = $"{x.GetType().Name}: {x.Message}" });
        }
    }

    /// <summary>Revit's ThemeChanged: the UI theme or the canvas theme changed; the panel follows the UI theme.</summary>
    internal static void OnThemeChanged(object? sender, Autodesk.Revit.UI.Events.ThemeChangedEventArgs e) => FollowTheme();

    /// <summary>Shows a check in the pane and brings the pane up (on Revit's thread: a command or a panel action).
    /// The check's progress ends first, unless a check is still running (an earlier one's redraw).</summary>
    internal static void Show(UIApplication ui, Document doc, PanelContent content)
    {
        _checked = doc;
        if (!CheckRun.Flow.Running)
            View().EndProgress();
        View().Show(content);
        ui.GetDockablePane(Id).Show();
    }

    /// <summary>What the pane holds now, for Check's KeptCheck: the results' document, time, rows, grey and facts sent
    /// without, and whether the badge's own follow of them (PaneExtras) holds them stale. Null with no pane yet.</summary>
    internal static PaneHolds? Holds()
    {
        if (_view?.Held is not { } held)
            return null;
        var followed = PaneExtras.State.Check;
        var followedStale = followed is not { Model: { Stale: null } } || followed.Key != held.Key || followed.When != held.When
                            || PaneExtras.State.Failed;
        return held with { FollowedStale = followedStale };
    }

    /// <summary>Check's first-time screen (a project never set up: SetupGate.ShowBeforeRead), and the pane brought up:
    /// its one button opens Project details at step 1 (Revit's thread).</summary>
    internal static void FirstTime(UIApplication ui, Document doc)
    {
        _checked = doc;
        View().FirstTime(doc.Title, DocKeys.Of(doc), () => Post(PaneWords.FirstTimeButton, app =>
        {
            if (doc.IsValidObject)
                CheckProjectCommand.OpenDetails(app, doc);
        }));
        ui.GetDockablePane(Id).Show();
    }

    /// <summary>The kept results shown again, exactly as the pane holds them (Check, nothing changed since: KeptCheck),
    /// and the pane brought up. False, and nothing shown, when the pane doesn't hold them any more.</summary>
    internal static bool ShowKept(UIApplication ui, Document doc, KeptAnswer kept)
    {
        if (_view is null || !_view.ShowKept(kept))
            return false;
        _checked = doc;
        ui.GetDockablePane(Id).Show();
        return true;
    }

    /// <summary>Shows the Setup form for <paramref name="doc"/> in the pane and brings the pane up (Revit's thread).</summary>
    internal static void ShowSetup(UIApplication ui, Document doc, SetupScreen screen, SetupDraft draft, SetupHandlers handlers,
                                   string? notice, HashSet<string> open, bool fresh = false)
    {
        _checked = doc;
        if (!CheckRun.Flow.Running)
            View().EndProgress();
        View().ShowSetup(doc.Title, screen, draft, handlers, notice, open, DocKeys.Of(doc), fresh);
        ui.GetDockablePane(Id).Show();
    }

    /// <summary>Whether the pane shows the Setup form now.</summary>
    internal static bool ShowsSetup() => _view?.ShowsSetup == true;

    /// <summary>Whether the pane is shown now (GOD-181's line): WPF's IsVisible, false when the pane is closed, true when
    /// docked in front or floating; for a pane tabbed behind another, as Revit's docking sets it (PR #664's live check 4).</summary>
    internal static bool PaneShown() => _view?.IsVisible == true;

    /// <summary>A Look up doubts the district on the field of <paramref name="doc"/>: the answer Check may show again
    /// forgotten (Check runs, and the setup gate asks for the district first), and the results held for it greyed, saying
    /// why (ScreenOne.DoubtedSince). Never the old passes shown as current on a district now in doubt.</summary>
    internal static void ZoneDoubted(Document doc)
    {
        CheckProjectCommand.Kept.Changed(DocKeys.Of(doc));
        PaneExtras.ZoneDoubted(DocKeys.Of(doc));             // the ribbon's badge, Summary and Excel too
        if (_view is not null && Held.Is(_checked, doc))
            _view.MarkStale(StaleReason.ZoneDoubted);
    }

    /// <summary>The Setup form drawn again (the panel's thread): after a choice, or when the place's options arrive;
    /// only while the pane shows it.</summary>
    internal static void RedrawSetup(SetupScreen screen, SetupDraft draft, SetupHandlers handlers, string? notice, HashSet<string> open) =>
        _view?.RedrawSetup(screen, draft, handlers, notice, open);

    /// <summary>A check that failed: the last check's rows taken down (never shown as this one's), and why. From any
    /// thread (put on the panel's).</summary>
    internal static void Failed(CheckFailure failure) => Ui(() =>
    {
        if (_view is null)
            return;
        if (!CheckRun.Flow.Running)
            _view.EndProgress();
        _view.Failed(failure);
    });

    /// <summary>The checker's progress line (its stage, as it says it), under the check's step.</summary>
    internal static void Step(string words) => _view?.Step(words);

    /// <summary>"Try again with more time": the next check's silence doubled, then the check.</summary>
    private static void MoreTime()
    {
        CheckRun.MoreTime();
        CheckAgain();
    }

    /// <summary>A line in the panel (a click's result, a problem), when the panel exists. From any thread.</summary>
    internal static void Say(string words) => Ui(() => _view?.Say(words));

    /// <summary>Clears the pane's line when it is one of <paramref name="lines"/>, and no other line. From any
    /// thread.</summary>
    internal static void Unsay(IReadOnlyList<string> lines) => Ui(() => _view?.Unsay(lines));

    /// <summary>Save's warning (null: none) for the project <paramref name="project"/> (its key), kept through the check
    /// the Save begins and said with the line it ends on while that project is shown (CheckAgainState.Notice: review
    /// round 1 of #616). From any thread.</summary>
    internal static void Notice(string? words, string? project) => Ui(() => _view?.Notice(words, project));

    /// <summary>A line holding Save's warning (<paramref name="whole"/>): room for it whole (ResultsView.Say). From any
    /// thread.</summary>
    internal static void Say(string words, bool whole) => Ui(() => _view?.Say(words, whole));

    /// <summary>While Revit waits for the street edge's click: the pane says so, with Cancel (UI polish change 9: the
    /// status bar alone is easy to miss, and the pane looked frozen); drawn at once (the pick runs on Revit's thread).</summary>
    internal static void Picking(bool on, PickCardWords? words = null)
    {
        if (_view is null)
            return;
        _view.Picking(on, CancelPick, words);
        if (on)
            _view.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Render);
    }

    /// <summary>Cancel on the picking card: Esc to Revit's main window, as the status bar says (PickObject then ends
    /// with OperationCanceledException, its own way out).</summary>
    private static void CancelPick()
    {
        var main = System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle;
        if (main != IntPtr.Zero)
        {
            NativeKeys.PostMessage(main, NativeKeys.KeyDown, (IntPtr)NativeKeys.Escape, IntPtr.Zero);
            NativeKeys.PostMessage(main, NativeKeys.KeyUp, (IntPtr)NativeKeys.Escape, IntPtr.Zero);
        }
    }

    /// <summary>Runs <paramref name="act"/> on the panel's thread (Revit's: WPF and Revit share it): now when called
    /// there, else queued to it (a pool thread's refusal). Never calls Revit's API.</summary>
    internal static void Ui(Action act)
    {
        var dispatcher = _view?.Dispatcher ?? System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
            act();
        else
            dispatcher.BeginInvoke(act);
    }

    /// <summary>What the panel shows now, for a check's Cancel to go back to.</summary>
    internal static PanelHad Had() => _view?.Had ?? PanelHad.Nothing;

    /// <summary>A check's failure (Revit's thread, in an API context): the pane brought into view, so its error card is
    /// seen even when the architect hid the pane during the check (the read failure's dialog did this before PR 5). Best
    /// effort: Revit refusing to show it never keeps the error card from being drawn (confirm round after 4077716d).</summary>
    internal static void Reveal(UIApplication ui)
    {
        try
        {
            ui.GetDockablePane(Id).Show();
        }
        catch (Exception e) when (e is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException)
        {
            // the card is still drawn in the pane; the architect opens it from the ribbon
        }
    }

    /// <summary>The pane made the front tab of its dock again after another pane was shown in front of it (Properties,
    /// by Setup's "Select N"). Show alone does nothing to a pane already in a tab (Revit's API: it shows a pane only
    /// when it isn't visible or in a tab), and Europa's live check (2026-12-07) left the Setup form behind Properties'
    /// tab; hidden and shown again, the pane comes back at its last docked place, in front.
    /// <para>It is hidden and shown again also where Properties docks apart (a brief flicker; a floating pane closes and
    /// opens where it was): Revit's API doesn't say where a pane docks, and the form's own visibility doesn't either.
    /// Behind Properties' tab it still reads as visible, read at once, after drawing, and once Revit is idle (Europa's
    /// live recheck, 2026-12-07: each left the form behind Properties).</para></summary>
    internal static void BringToFront(UIApplication ui) => HideAndShow(ui);

    /// <summary>The pane hidden and shown again (Revit's thread, in an API context). A Show refused after the Hide is
    /// tried once more, so the pane isn't left closed by a passing refusal.</summary>
    private static void HideAndShow(UIApplication ui)
    {
        DockablePane pane;
        try
        {
            pane = ui.GetDockablePane(Id);
            pane.Hide();
        }
        catch (Exception e) when (e is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException)
        {
            return;                                                      // nothing hidden: the pane is as it was
        }
        for (var tries = 2; tries > 0; tries--)
        {
            try
            {
                pane.Show();
                return;
            }
            catch (Exception e) when (e is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException)
            {
                // tried again once; then the card is still drawn in the pane and the architect opens it from the ribbon
            }
        }
    }

    /// <summary>A check began (Revit's thread, in an API context): the pane brought up, saying "Reading the
    /// model...", its button Cancel. <paramref name="checking"/>: the document checked's key (DocKeys), the project
    /// whose form shows the topics card while it runs, whatever the pane shows now (review round 3).</summary>
    internal static void Reading(UIApplication ui, string checking)
    {
        View().Progress(CheckStage.Reading, DateTime.Now, checking);
        ui.GetDockablePane(Id).Show();
    }

    /// <summary>The read ended and the checker works: "Checking (... s)...", Cancel; Revit is free.</summary>
    internal static void Checking(DateTime since) => View().Progress(CheckStage.Checking, since);

    /// <summary>The priority the check's own steps are queued at on the pane's thread (the read's slices, the request, the
    /// send): Loaded, the lowest WPF posts at once. Never Background or lower: WPF runs those only once it finds no input
    /// pending, and inside Revit it can go on finding some while Revit sits idle, so the step never ran. Live on Europa
    /// (2026-12-07), two checks from a freshly opened copy: one stopped after 2 slices for 10 minutes ("2,000 of 12,726"),
    /// the next ran no slice in 5 minutes, Revit idle, while the phase pick's write through the same ExternalEvent ran at
    /// once. Loaded is below Render, so what the pane was just given is laid out and drawn first; and the step's own work
    /// goes through Revit's ExternalEvent, which Revit raises only when idle, so a click queued meanwhile (Cancel during
    /// the read) is still handled before the next slice.</summary>
    internal const System.Windows.Threading.DispatcherPriority StepPriority = System.Windows.Threading.DispatcherPriority.Loaded;

    /// <summary>Runs <paramref name="act"/> once the panel has drawn what it was just given (WPF lays out and draws at
    /// Render priority, above <see cref="StepPriority"/>): the read's first slice follows on Revit's thread, so its line
    /// is on screen first.</summary>
    internal static void AfterDrawn(Action act) =>
        View().Dispatcher.BeginInvoke(StepPriority, act);

    /// <summary>Runs <paramref name="act"/> once the pane's thread is free, at <see cref="StepPriority"/>: posted at once,
    /// so ahead of a click Revit queued meanwhile. Every caller only posts to Revit's ExternalEvent (a slice, the read's
    /// end, the send), which Revit raises once it is idle, after that click: so a Cancel made while Revit's thread was
    /// busy is handled first. Never real work in the hop itself.</summary>
    internal static void AfterInput(Action act) =>
        View().Dispatcher.BeginInvoke(StepPriority, act);

    /// <summary>A check ended with nothing sent (a fact still missing: the Setup form shown next): a phase picked while
    /// it read applies to no later check (review round 4).</summary>
    internal static void NothingSent() => View().NothingSent();

    /// <summary>A check cancelled: the panel back to what it showed before it (<see cref="ResultsView.Restore"/>).</summary>
    internal static void Cancelled(PanelHad had, string? why)
    {
        View().EndProgress(cancelled: true);                    // the form a check moved away from kept for Restore
        View().Restore(had, why);
    }

    /// <summary>Queues a Revit action; on a refusal (or no queue) <paramref name="refused"/> runs and the panel says so.
    /// From any thread (ExternalEvent.Raise may be called from any).</summary>
    internal static void Post(string what, Action<UIApplication> act, Action? refused = null)
    {
        if (PanelActions.Current is not { } actions)
        {
            refused?.Invoke();
            Say("The Gordium add-in didn't start its pane's actions: restart Revit.");
            return;
        }
        if (actions.Post(what, act, refused) is { } said)
            Say($"Revit didn't take \"{what}\" ({said}): finish what Revit is doing, then click again.");
    }

    /// <summary>The header button: Cancel while a check runs (CheckWords.Button), else Check again, queued for Revit's
    /// thread (greyed until Revit takes it, so a double click never queues two).</summary>
    private static void CheckAgain()
    {
        if (CheckRun.Flow.Running)
        {
            CheckRun.Cancel();
            return;
        }
        var words = View().AgainWords;                                     // as clicked, before Busy greys it
        View().Busy(true);
        Post(words, ui =>
        {
            try
            {
                CheckProjectCommand.Check(ui, again: true);       // the pane's Check again: always a new check
            }
            finally
            {
                if (!CheckRun.Flow.Running)                // not begun (no project): usable again; begun: its end ends it
                    View().EndProgress();
            }
        }, refused: () => Ui(() => View().EndProgress()));  // refused: Check again usable again, as the words say
    }

    /// <summary>The Setup form's Save and check (or Check zoning only, or Save anyway and check) clicked: the pane busy at
    /// once, as Check again's click makes it (the header "Checking…", the Setup foot greyed: GOD-45), so no second save
    /// or check is queued while Revit hasn't taken this one. False, and nothing asked, while a check already waits or
    /// runs. Every caller ends it with <see cref="CheckAskEnded"/>, on every path.</summary>
    internal static bool CheckAsked()
    {
        if (View().CheckRuns)
        {
            Say(PaneWords.SaveWhileChecking);
            return false;
        }
        View().Busy(true);
        return true;
    }

    /// <summary>A write that checks after it, the pane already busy from its click (ResultsView.AskCheck): queued as
    /// <see cref="Post"/> does, the busy state ended on every path (<see cref="CheckAskEnded"/>: Revit refusing it, the
    /// write refused or throwing, no check begun; a check begun ends it itself). GOD-45.</summary>
    private static void PostCheck(string what, Action<UIApplication> act) => Post(what, ui =>
    {
        try
        {
            act(ui);
        }
        finally
        {
            CheckAskEnded();
        }
    }, refused: CheckAskEnded);

    /// <summary>The save <see cref="CheckAsked"/> began is over (Revit ran it, refused it, or it threw): a check it began
    /// ends the busy state itself when it ends; with none begun (a write refused, a fact still missing, the project
    /// closed) the pane is usable again now.</summary>
    internal static void CheckAskEnded() => Ui(() =>
    {
        if (!CheckRun.Flow.Running)
            View().EndProgress();
    });

    /// <summary>Revit's DocumentChanged: a change other than the check's own (ResultRows.ChangesTheCheck), to the
    /// project being checked, is counted (CheckFlow.Edited: an answer read before it arrives stale); to the project
    /// whose results are shown, greys them and says the model changed since the check (ResultRows.Stale).</summary>
    internal static void OnDocumentChanged(object? sender, Autodesk.Revit.DB.Events.DocumentChangedEventArgs e)
    {
        // every change kept for the next read (PR 3), the check's own too: only what changed is read again; it never
        // throws (a change it can't follow lets every kept read go), so it can't keep what follows from running
        ReadCache.Changed(e);
        // the answer Check may show again forgotten by any change to its project (KeptCheck), first and on its own: a
        // change it can't read forgets it too (fail closed: never a cached answer for a model that changed)
        try
        {
            if (ResultRows.ChangesTheCheck(e.GetTransactionNames().ToList(), committed: e.Operation == Autodesk.Revit.DB.Events.UndoOperation.TransactionCommitted))
                CheckProjectCommand.Kept.Changed(e.GetDocument() is { } changed ? DocKeys.Of(changed) : null);
        }
        catch (Exception)
        {
            CheckProjectCommand.Kept.Forget();
        }
        try
        {
            // the readings of none rest on the model as checked: any change to it drops them (GOD-162), before the
            // form is read again below (its own try: never in the way of greying the results; a document not known
            // drops every project's, fail closed)
            try
            {
                if (e.GetDocument() is { } changed)
                    SetupRun.ModelChanged(changed, e.GetTransactionNames().ToList(), committed: e.Operation == Autodesk.Revit.DB.Events.UndoOperation.TransactionCommitted);
                else
                    SetupRun.ForgetReadings();
            }
            catch (Exception x)
            {
                SetupRun.ForgetReadings();
                Trial.Log("results_panel", new Dictionary<string, object?> { ["readings_dropped"] = $"{x.GetType().Name}: {x.Message}" });
            }
            var doc = e.GetDocument();
            if (!ResultRows.ChangesTheCheck(e.GetTransactionNames().ToList(), committed: e.Operation == Autodesk.Revit.DB.Events.UndoOperation.TransactionCommitted))
                return;
            // a change made while a slice of the read runs is the read's own (GOD-6: never the architect's, who can't
            // edit then); counted, it would begin the read again for ever
            if (CheckRun.Reads(doc) && !CheckRead.InSlice)
                CheckRun.Flow.Edited();
            if (_view is not null && Held.Is(_checked, doc))
            {
                _view.MarkStale();
                SetupRun.Changed(doc);                       // the Setup form shown: its facts read again
            }
        }
        catch (Exception x)       // never out of Revit's event
        {
            Trial.Log("results_panel", new Dictionary<string, object?> { ["document_changed"] = $"{x.GetType().Name}: {x.Message}" });
        }
    }

    /// <summary>Revit's DocumentClosing: the project checked closing takes its rows down.</summary>
    internal static void OnDocumentClosing(object? sender, Autodesk.Revit.DB.Events.DocumentClosingEventArgs e)
    {
        try
        {
            SetupRun.Forget(e.Document);                      // the form's project let go with it, first (GOD-227)
            ReadCache.Forget(e.Document);                     // the project's last read let go with it (PR 3)
            CheckProjectCommand.Kept.Changed(DocKeys.Of(e.Document));   // its kept answer too
            var checking = CheckRun.Reads(e.Document);
            if (checking)
                CheckRun.Cancel(CheckWords.Closed);           // the answer would be for a project no longer open
            if (!Held.LetGo(_checked, e.Document))
                return;
            var shown = Held.Is(_checked, e.Document);         // the results shown were this project's (not one closed before)
            _checked = null;
            if (shown)
                // "before the check finished" only while one ran for it; its results otherwise (GOD-227)
                Failed(CheckFailures.OnClose(checking, results: _view?.HasResults == true));
        }
        catch (Exception x)       // never out of Revit's event
        {
            Trial.Log("results_panel", new Dictionary<string, object?> { ["document_closing"] = $"{x.GetType().Name}: {x.Message}" });
        }
    }

    internal static void OpenProjectInformation() => Post("Open Project Information", ui =>
    {
        var id = RevitCommandId.LookupPostableCommandId(PostableCommand.ProjectInformation);
        if (id is null || !ui.CanPostCommand(id))
            Say("Open Manage > Project Information to fill in Gordium's marks.");
        else
            ui.PostCommand(id);
    });

    /// <summary>The results' "Set up the facts" (a check sent anyway): the Setup form for the project checked.</summary>
    private static void SetUp() => Post("Open project details", ui =>
    {
        if (_checked is { IsValidObject: true } doc)
            SetupRun.Show(ui, doc);
        else
            Say($"The project checked is closed: open it and {CheckWords.RunAgain}.");
    });

    private static void Zoom(ResultRow row) => Post("Show in model", ui => ShowElements(ui, row, zoom: true));

    /// <summary>A cause card's Show (its elements, or one room it names: selected and zoomed to), or Show and open
    /// Properties (selected and zoomed to, then Revit's Properties palette brought up, the mark to set named:
    /// CauseCards.AfterProperties). The API can't scroll Properties to a field, so the panel names it.</summary>
    private static void Card(CardRequest request) => Post(
        request.Action == CardAction.ShowAndProperties ? "Show and open Properties" : "Show the cause's elements", ui =>
        {
            var selected = ShowElements(ui, request.Elements, request.What, zoom: true);
            if (request.Action != CardAction.ShowAndProperties || selected == 0)
                return;
            ui.GetDockablePane(DockablePanes.BuiltInDockablePanes.PropertiesPalette).Show();
            Say(CauseCards.AfterProperties(request.Card, selected));
        });

    /// <summary>An issue group's Edit type (GOD-17): the element selected (so Revit's Type Properties opens on its type),
    /// then Type Properties posted; said plainly when it can't (the project closed or not active, the element gone, the
    /// active view not showing it (EditTypeNotInView: Type Properties would open the view's own type), or the command not
    /// available here). Editing the type is the architect's own act in Revit's dialog: nothing here
    /// changes the model.</summary>
    private static void EditType(string uid, string type) => Post("Edit type", ui =>
    {
        if (ShowElements(ui, [uid], type, zoom: false) == 0)
            return;
        // Revit keeps no selection of an element the active view doesn't show, and Type Properties then opens on the
        // view's own type (live eval of #518: "Floor Plan" for a stair on another level): never posted unless the
        // element is what is selected now
        // and the active view shows it (focused review: what the selection reads back is checked as well as the view itself)
        if (_checked is not { } doc || doc.GetElement(uid)?.Id is not { } wanted || ui.ActiveUIDocument is not { } uidoc
            || !uidoc.Selection.GetElementIds().Contains(wanted) || !Shows(doc, uidoc.ActiveView, wanted))
        {
            Say(EditTypeNotInView(type));
            return;
        }
        var id = RevitCommandId.LookupPostableCommandId(PostableCommand.TypeProperties);
        if (id is null || !ui.CanPostCommand(id))
            Say("Open Type Properties (Modify › Type Properties) for the selected element to edit its type.");
        else
            ui.PostCommand(id);
    });

    /// <summary>Whether <paramref name="view"/> shows the element (a view of the model, the element drawn in it, not hidden).</summary>
    private static bool Shows(Document doc, Autodesk.Revit.DB.View? view, ElementId id) =>
        view is { IsTemplate: false } && doc.GetElement(id) is { } e && !e.IsHidden(view)
        && new FilteredElementCollector(doc, view.Id).WhereElementIsNotElementType().WherePasses(new ElementIdSetFilter([id])).Any();

    /// <summary>Whether the active view shows one of <paramref name="ids"/> (after Show: whether anything was shown).</summary>
    internal static bool ShowsAny(UIDocument uidoc, Document doc, IReadOnlyList<ElementId> ids) =>
        ids.Any(id => Shows(doc, uidoc.ActiveView, id));

    /// <summary>Opens a view that shows one of <paramref name="ids"/> when the active view shows none (ShowView.Order: the
    /// floor plans of the level most of them are on, then the 3D views, the first one that shows an element), so Revit's
    /// ShowElements zooms there at once instead of asking to search its closed views. The active view kept when it shows
    /// one, or when no view does (Revit's own search then, as before). Each view is tried on its own
    /// (<see cref="ShowView.FirstOpened"/>): one Revit won't open is passed over. True when the active view shows one now
    /// (kept or opened); false when none of the views tried does: the caller's ShowElements then runs Revit's own search.
    /// Never changes the model.</summary>
    internal static bool OpenViewShowing(UIDocument uidoc, Document doc, IReadOnlyList<ElementId> ids)
    {
        try
        {
            if (ShowsAny(uidoc, doc, ids))
                return true;
            // the level as Setup reads it (a stair's base level: its LevelId is invalid), so its plan is tried first
            var level = ShowView.LevelOf(ids.Select(id => doc.GetElement(id) is { } el && RevitMarks.LevelIdOf(doc, el) is { } l
                                                                && l != ElementId.InvalidElementId ? l.Value : (long?)null));
            // each view tried on its own: one Revit won't open is passed over, never ending the search
            return ShowView.FirstOpened(ShowView.Order(Candidates(doc), level), id =>
            {
                if (doc.GetElement(new ElementId(id)) is not Autodesk.Revit.DB.View view || !ids.Any(e => Shows(doc, view, e)))
                    return false;
                uidoc.ActiveView = view;
                return true;
            }, e => e is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException or ArgumentException) is not null;
        }
        catch (Exception e) when (e is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException or ArgumentException)
        {
            // the candidates or the level couldn't be read: Revit's own search then, as before (never a failed Show)
        }
        return false;
    }

    /// <summary>A floor plan of <paramref name="level"/> made the active view (GOD-236: the rooms Gordium can't read, zoomed
    /// to there): one <paramref name="draws"/> says draws them first (a plan of another phase draws no room of this one),
    /// the active view kept when it is such a plan, else the first in ShowView.Order; failing that, any floor plan of the
    /// level, the active one first. Null when none can be opened. Never changes the model.</summary>
    internal static ViewPlan? OpenPlanOf(UIDocument uidoc, Document doc, long level, Func<ViewPlan, bool> draws)
    {
        try
        {
            bool Of(Autodesk.Revit.DB.View? v) => v is ViewPlan { ViewType: ViewType.FloorPlan, IsTemplate: false } p && p.GenLevel?.Id.Value == level;
            var plans = ShowView.Order(Candidates(doc), level).Select(id => doc.GetElement(new ElementId(id))).OfType<ViewPlan>().Where(Of).ToList();
            var active = Of(uidoc.ActiveView) ? (ViewPlan)uidoc.ActiveView : null;
            var pick = ShowView.Pick(active, plans, draws);
            if (pick is not null && pick.Id != uidoc.ActiveView?.Id)
                uidoc.ActiveView = pick;
            return pick;
        }
        catch (Exception e) when (e is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException or ArgumentException)
        {
            // a view Revit won't open from here: none
        }
        return null;
    }

    /// <summary>The views the add-in could open, for ShowView.Order.</summary>
    private static List<ShowView.ViewCandidate> Candidates(Document doc) =>
        new FilteredElementCollector(doc).OfClass(typeof(Autodesk.Revit.DB.View)).Cast<Autodesk.Revit.DB.View>()
            .Where(v => !v.IsTemplate && v.CanBePrinted)
            .Select(v => new ShowView.ViewCandidate(v.Id.Value,
                                                v is ViewPlan { ViewType: ViewType.FloorPlan } ? ShowView.ViewKind.FloorPlan
                                                : v is View3D ? ShowView.ViewKind.ThreeD : ShowView.ViewKind.Other,
                                                v is ViewPlan p && p.GenLevel is { } g ? g.Id.Value : null, v.Name,
                                                v is View3D { IsPerspective: true }))
            .ToList();

    /// <summary>What Edit type says when the active view doesn't show the element: its type isn't opened (the view's would
    /// be), and how to get there.</summary>
    internal static string EditTypeNotInView(string type) =>
        $"{type}: the active view doesn't show it, so Revit can't select it and Type Properties would open the view's own type. Open a view that shows it (Show in model), then Edit type.";

    /// <summary>A row selected in the list (a click, Up or Down): its elements selected in Revit, the view not moved
    /// (design pass section 2.7: zoom is only an explicit Show), so Properties follows the panel.</summary>
    private static void Select(ResultRow row) => Post("Select in model", ui => ShowElements(ui, row, zoom: false));

    /// <summary>Selects the row's elements and, with <paramref name="zoom"/>, zooms to them, in the project that was
    /// checked, by their UniqueIds; says plainly when it can't (the project closed or not the active one, an element
    /// gone or not in this model). A row selected that names no element clears Revit's selection (what is selected is
    /// always the row's), quietly.</summary>
    private static void ShowElements(UIApplication ui, ResultRow row, bool zoom) => ShowElements(ui, row.Elements, row.Name, zoom);

    /// <summary>Selects <paramref name="uids"/> (each once) and, with <paramref name="zoom"/>, zooms to them, as
    /// the row's ShowElements does; <paramref name="what"/> names them in
    /// the panel's line. Gives how many were selected (0 when none could be).</summary>
    private static int ShowElements(UIApplication ui, IReadOnlyList<string> uids, string what, bool zoom)
    {
        var doc = _checked;
        if (doc is null || !doc.IsValidObject)
        {
            Say($"The project checked is closed: open it and {CheckWords.RunAgain}.");
            return 0;
        }
        var uidoc = ui.ActiveUIDocument;
        if (!zoom && uids.Count == 0)
        {
            if (uidoc is not null && uidoc.Document.Equals(doc))
            {
                PaneExtras.OwnSelection([]);
                uidoc.Selection.SetElementIds(new List<ElementId>());
            }
            return 0;
        }
        if (uidoc is null || !uidoc.Document.Equals(doc))
        {
            Say($"Switch to {doc.Title} to show it: the check was of that project.");
            return 0;
        }
        var found = new List<ElementId>();
        var asked = uids.Distinct(StringComparer.Ordinal).ToList();
        foreach (var uid in asked)
            if (doc.GetElement(uid) is { } e && !found.Contains(e.Id))
                found.Add(e.Id);
        var gone = asked.Count - found.Count;
        if (found.Count == 0)
        {
            Say(PaneWords.NotInModelNow());
            return 0;
        }
        // a view that shows them opened first (GOD-21 walkthrough: Revit's "There is no open view that shows any of the
        // highlighted elements" and its ~7 s search of the closed views): the elements' level's floor plan, else a 3D view
        if (zoom)
            OpenViewShowing(uidoc, doc, found);
        PaneExtras.OwnSelection(found);                    // the pane's own selection: the selection strip leaves it be
        uidoc.Selection.SetElementIds(found);
        if (zoom)
            uidoc.ShowElements(found);
        Say($"Selected {found.Count} element{(found.Count == 1 ? "" : "s")} for {what}" +
            (gone > 0 ? $"; {gone} not in this model now" : "") + (zoom ? "." : " (Show or Space zooms to them)."));
        return found.Count;
    }
}

/// <summary>The one Windows call the picking card's Cancel makes: Esc posted to Revit's main window.</summary>
internal static class NativeKeys
{
    internal const uint KeyDown = 0x0100;
    internal const uint KeyUp = 0x0101;
    internal const int Escape = 0x1B;

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    internal static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
}
