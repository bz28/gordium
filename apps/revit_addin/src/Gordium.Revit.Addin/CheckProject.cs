using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using Gordium.Revit.Reading;
using Gordium.Worker;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;
using RevitApplication = Autodesk.Revit.ApplicationServices.Application;

namespace Gordium.Revit.Addin;

/// <summary>
/// "Check my project" (docs/revit/revit_reading_design.md, section 9): the open project read outside
/// (<see cref="RevitRead"/>, then SiteReader) and inside (<see cref="RevitInterior"/>, then InteriorReader), with the
/// lot facts from Gordium's marks on Project Information, sent as one check_site, and shown in the results panel
/// (<see cref="ResultsPane"/>, rows from ResultRows): the worker's state and counts, the phase and design options
/// checked, the groups in the worker's order with every row; every row also in check_project_result.txt (ResultText).
/// Its first run adds the marks (as Mark for egress does); a street edge not set is asked for by a pick; any other
/// fact missing and nothing is sent: the panel lists what to fill in. The request goes to the log, and the answer
/// to a file beside the check's workbook that the log names (GOD-187).
/// <para>A check that doesn't freeze Revit (design pass PR 8; <see cref="CheckFlow"/> decides each step, tested
/// without Revit): the panel says "Reading the model..." first, then the model is read on Revit's thread (Revit's API is
/// called only there) in short slices with Revit's own work between them (<see cref="CheckRead"/>: Revit stays free);
/// the request is made from the copy and sent and waited for on a pool thread (Revit is free:
/// "Checking…" with Cancel); the answer comes back to Revit's thread through the panel's ExternalEvent and is
/// shown fresh only if no edit was committed since the read, else stale. Where Revit's thread went is the log's
/// <c>ui_thread</c>.</para>
/// </summary>
[Transaction(TransactionMode.Manual)]
public sealed class CheckProjectCommand : IExternalCommand
{
    private const string Title = "Check my project";       // Revit puts "Gordium - " before it (client-model eval, 2026-12-07)

    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var (result, why) = Check(commandData.Application);
        if (why is not null)
            message = why;
        return result;
    }

    /// <summary>The button's check of the active project, and the panel's Check again (on Revit's thread: a command,
    /// or a panel action raised through its ExternalEvent): begins the check (<see cref="CheckRun.Start"/>), whose read
    /// runs once the panel has drawn "Reading the model...". Refused, and said, while another check runs.
    /// <paramref name="again"/>: the pane's own Check again (and its welcome's Check), which always runs a new check,
    /// never the kept results (Ben, 2026-12-19).</summary>
    internal static (Result Result, string? Why) Check(UIApplication ui, bool again = false)
    {
        var doc = ui.ActiveUIDocument?.Document;
        if (doc is null || doc.IsFamilyDocument)
        {
            TaskDialog.Show(Title, "Gordium checks projects. Open a project (not a family) to check it.");
            return (Result.Cancelled, null);
        }
        if (!CheckRun.Flow.Running && SetupRun.Unsaved(doc) is { } unsaved)
        {
            TaskDialog.Show(Title, unsaved);                 // never a check of what the model holds under a form showing otherwise
            return (Result.Cancelled, null);
        }
        // what Check does (Ben, 2026-12-19; KeptCheck): a project never set up gets the first-time screen, decided from
        // Project Information before any progress is drawn (no "Reading the model..." flash); the last results again,
        // with no new run, only when every signal says they still stand (confirmed with the checker read now); else a
        // check, as before. The pane is brought up either way (closed with its X: reopened first)
        var key = DocKeys.Of(doc);
        var running = CheckRun.Flow.Running;
        var start = Kept.Decide(key, KeptContext(doc), running, !running && SetupRun.ShowBeforeRead(doc), again ? null : ResultsPane.Holds());
        if (start == CheckStart.FirstTime)
        {
            Trial.Log("check_project", new Dictionary<string, object?> { ["document"] = doc.Title, ["start"] = "first_time" });
            ResultsPane.FirstTime(ui, doc);
            return (Result.Succeeded, null);
        }
        if (start == CheckStart.ShowKept && !again && !SetupRun.ResultsDoubted(doc)
            && Kept.MayStand(key, KeptContext(doc), ResultsPane.Holds()) is { } seen && App.Worker is { IsStopped: false } worker)
        {
            ShowKeptIfStands(ui, doc, key, seen, worker);
            return (Result.Succeeded, null);
        }
        return Run(ui, doc);
    }

    /// <summary>The answer Check may show again instead of a check (Ben, 2026-12-19): kept only when shown fresh, and
    /// forgotten by any change to its project, its closing, or a new check (KeptCheck).</summary>
    internal static readonly KeptCheck Kept = new();

    /// <summary>The add-in's own build, by its assemblies' module ids (a rebuilt add-in is another checker).</summary>
    internal static readonly string AddinBuild =
        $"{typeof(CheckProjectCommand).Assembly.ManifestModule.ModuleVersionId:N}/{typeof(KeptCheck).Assembly.ManifestModule.ModuleVersionId:N}";

    /// <summary>What a reading of none is held with (NoneReadings.Held.Context; GOD-162): the model's state no change
    /// event marks (CheckRead.Settled: the design option, phases, worksets, links) and the parameters bound, compared at
    /// every form screen, so lighter than <see cref="KeptContext"/> (no phase checked, which follows from the phases and
    /// the elements: an element changed drops the readings anyway, NoneReadings.AfterChange). Null (never offered) where
    /// it can't be relied on, as for a kept answer: a workshared project, one with links, one that can't be read.</summary>
    internal static string? ReadingsContext(Document doc)
    {
        try
        {
            return doc.IsWorkshared || CheckRead.HasLinks(doc) ? null : $"{CheckRead.Settled(doc)}|{CheckRead.Bindings(doc)}";
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>The model's state no change event marks, kept with an answer (KeptAnswer.Context): what the read
    /// compares at every slice (CheckRead.Settled: the active design option, the phases), the parameters bound
    /// (CheckRead.Bindings) and the phase checked. Null (never kept) for a workshared project (a reload from central), a
    /// project with a linked model or CAD file (reloaded with no change Gordium can rely on: CheckRead.HasLinks, as
    /// ReadCache treats it; skeptic round 1) or one that can't be read.</summary>
    internal static string? KeptContext(Document doc)
    {
        try
        {
            return doc.IsWorkshared || CheckRead.HasLinks(doc) ? null
                : $"{CheckRead.Settled(doc)}|{CheckRead.Bindings(doc)}|checked {RevitPhases.Checked(doc).Id}";
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>What checked an answer, as KeptCheck compares it.</summary>
    internal static KeptChecker Checker(WorkerAbout about) =>
        new(about.Protocol, about.SiteSchema, about.WorkerFingerprint, about.Rulebook, AddinBuild);

    /// <summary>The worker asked who it is now (its code and every rulebook read again: protocol.about), off Revit's
    /// thread; then, on Revit's thread, the kept results shown again only if they still stand, else a check. The pane is
    /// brought up at once; nothing else is drawn while the worker answers (a second at most, or a check).</summary>
    private static void ShowKeptIfStands(UIApplication ui, Document doc, string key, KeptAnswer seen, WorkerClient worker)
    {
        ResultsPane.Reveal(ui);
        Task.Run(async () =>
        {
            try
            {
                using var cancel = new CancellationTokenSource(KeptHelloTimeout);
                return Checker(await worker.HelloAsync(cancel.Token).ConfigureAwait(false));
            }
            catch (Exception)                             // a checker that can't be read is never "the same": a check
            {
                return null;
            }
        }).ContinueWith(t => ResultsPane.Post("Show the last results", app =>
        {
            if (!doc.IsValidObject || CheckRun.Flow.Running)
                return;                                   // closed meanwhile, or a check began: nothing to add
            var now = t.Status == TaskStatus.RanToCompletion ? t.Result : null;
            var stands = Kept.StillStands(seen, now, DocKeys.Of(doc), KeptContext(doc), ResultsPane.Holds()) && ResultsPane.ShowKept(app, doc, seen);
            Trial.Log("check_project", new Dictionary<string, object?>
            {
                ["document"] = doc.Title, ["start"] = stands ? "shown_kept" : "run", ["checked_at"] = seen.When.ToString("o"),
                ["checker_read"] = now is not null,
            });
            if (!stands)
                AfterKept(app, doc);
        }), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    /// <summary>The kept results didn't stand: Check's own gates again, as a click now would meet them (review round 3:
    /// a form edited while the worker answered is never checked under), then the first-time screen or a check.</summary>
    private static void AfterKept(UIApplication ui, Document doc)
    {
        if (SetupRun.Unsaved(doc) is { } unsaved)
        {
            ResultsPane.Say(unsaved);
            return;
        }
        if (Kept.Decide(DocKeys.Of(doc), KeptContext(doc), CheckRun.Flow.Running, SetupRun.ShowBeforeRead(doc), null) == CheckStart.FirstTime)
            ResultsPane.FirstTime(ui, doc);
        else
            Run(ui, doc);
    }

    /// <summary>How long the worker may take to say who it is before Check runs a new check instead.</summary>
    private static readonly TimeSpan KeptHelloTimeout = TimeSpan.FromSeconds(10);

    /// <summary>A new check of the document, as before.</summary>
    private static (Result Result, string? Why) Run(UIApplication ui, Document doc)
    {
        if (CheckRun.Start(ui, doc) is { } refused)
        {
            TaskDialog.Show(Title, refused);
            return (Result.Cancelled, null);
        }
        return (Result.Succeeded, null);
    }

    /// <summary>Project details at step 1, from the first-time screen's "Fill in project details", with no progress
    /// drawn: Gordium's fields added and the makers' clear openings filled as drafts (as the check's own gate does before
    /// it shows the form), then the form; its Save and check runs the check. Nothing is sent.</summary>
    internal static (Result Result, string? Why) OpenDetails(UIApplication ui, Document doc)
    {
        var log = new Dictionary<string, object?> { ["document"] = doc.Title, ["open_details"] = true };
        try
        {
            var added = RevitMarks.AddMarks(doc, ui.Application, MarkSetup.Plan(RevitMarks.Bindings(doc)));
            log["marks_added"] = added.Select(s => $"{s.Action}: {s.Mark.Name}").ToList();
            var (filled, failed) = RevitMarks.TryPrefill(doc, RevitMarks.Model(doc), log);
            var clear = ClearPrefills.Head(filled.Count, failed);
            var (setup, _) = SetupRun.Needs(doc);
            log["setup"] = setup.Needed;
            Trial.Log("check_project", log);
            SetupRun.Show(ui, doc, setup);
            // said after the form shows (its own status line would clear it: review round 2)
            if (added.Count > 0 || filled.Count > 0 || failed is not null)
                ResultsPane.Say(ClearPrefills.StatusLine(added.Count, clear));
            return (Result.Succeeded, null);
        }
        catch (Exception e)
        {
            log["error"] = $"{e.GetType().Name}: {e.Message}";
            Trial.Log("check_project", log);
            TaskDialog.Show(Title, $"Project details couldn't be opened: {e.GetType().Name}\n{e.Message}");
            return (Result.Failed, e.Message);
        }
    }

    /// <summary>The check's read, on Revit's thread (the read action <see cref="CheckRun.Start"/> queues): Gordium's
    /// marks added, the makers' clear openings filled as drafts, the street edge asked for, the model read; then the
    /// request sent off Revit's thread (<see cref="CheckRun.Send"/>), or, with nothing to send, the panel says what to
    /// fill in. A failure is the panel's error state (no row of this check): one card in the pane, brought into view,
    /// with what was already written under its words (UI polish PR 5).</summary>
    internal static void ReadAndSend(UIApplication ui, Document doc, CheckRun check)
    {
        var log = check.Log;
        var started = Stopwatch.GetTimestamp();
        var picked = check.Clock.ArchitectSeconds;
        // the read's blocked time: all of it but the architect's picks (Revit answers while it waits for a click)
        void Blocked() => check.Clock.Blocked("read", Stopwatch.GetElapsedTime(started).TotalSeconds - (check.Clock.ArchitectSeconds - picked));
        // the makers' clear openings' words, kept outside the try: a check that fails after the drafts were written
        // still says they were (review round 7)
        var clear = "";
        var marksAdded = 0;
        if (!CheckRun.Flow.IsCurrent(check.Ticket) || !doc.IsValidObject)
        {
            check.End("cancelled");                       // cancelled (or the project closed) before the read began
            return;
        }
        // GOD-6: the checker being started is never waited for on Revit's thread (the Setup gate below asks it the
        // place's districts, unless they are known): this begins again once it has started, or couldn't (then the gate
        // says so, as before); with them known the read goes on at once, the start overlapping it (review round 1)
        if (!check.Anyway && !SetupRun.HasOptions && !check.Worker.IsCompleted)
        {
            ResultsPane.Step(CheckRead.StartingChecker);
            // (back on the pane's thread, then Revit's own queue: its ExternalEvent, raised once Revit is idle, after its queued input)
            check.Worker.ContinueWith(_ => ResultsPane.Ui(() => ResultsPane.AfterInput(() => ResultsPane.Post("Read the model",
                                          app => ReadAndSend(app, doc, check), refused: () => check.Refused("the model's read")))),
                                      CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
            Blocked();
            return;
        }
        try
        {
            var added = RevitMarks.AddMarks(doc, ui.Application, MarkSetup.Plan(RevitMarks.Bindings(doc)));
            marksAdded = added.Count;
            check.Wrote = added.Count > 0;
            log["marks_added"] = added.Select(s => $"{s.Action}: {s.Mark.Name}").ToList();
            // each window type a maker's formula covers, its three Clear marks empty: filled as a draft the architect
            // confirms (never the stamp, so this check sends no clear opening for it)
            // (a failure is shown and the check goes on: the types stay empty, so their clear opening needs review)
            var (filled, failed) = RevitMarks.TryPrefill(doc, RevitMarks.Model(doc), log);
            clear = ClearPrefills.Head(filled.Count, failed);
            check.Wrote |= filled.Count > 0;
            // the street edge asked for only when it is the one fact left and the view shows a property line to click,
            // and only in the project being checked while it is the active one (the read is queued after the click: the
            // architect may have switched projects since; a pick, and the mark it writes, would land in another one)
            bool Active() => ui.ActiveUIDocument?.Document.Equals(doc) == true;
            // the Setup form (docs/decisions/2026-11-22_setup_form.md): a fact the check needs missing, and the form
            // shows instead of a check (unless the architect chose Check now anyway for exactly these): nothing sent
            // the place's districts and uses known before the gate decides (a stated zone or use is checked against
            // them whatever the form was opened before): the worker being started is waited for here, as the read does
            // the address's place too (Ben's adjustment 6). Not for a check sent anyway (review round 4: never waited
            // for on Revit's thread there): it is sent with the place known, else the address alone for the worker to place
            if (!check.Anyway)
            {
                var asked = Stopwatch.GetTimestamp();
                SetupRun.Options(check.Worker, log, doc);
                log["setup_options_s"] = Stopwatch.GetElapsedTime(asked).TotalSeconds;
                log["place"] = SetupRun.Place?.Jurisdiction;
            }
            var (setup, step) = check.Anyway ? (null, SetupStep.SendAnyway) : SetupRun.Needs(doc);
            // an earlier edition than Gordium has: the form, never a check against the wrong edition, anyway too (review
            // round 1 of the five facts)
            if (step != SetupStep.Show && CodeEditionMark.Read(doc).Blocked)
                (setup, step) = (SetupRun.Needs(doc).Screen, SetupStep.Show);
            // nor on a district the address lookup isn't sure of and the architect hasn't confirmed, anyway too (the GOD-21
            // walkthrough: never a pass resting on it; SetupGate.NeverSent)
            if (step != SetupStep.Show && SetupRun.ZoneDoubted(doc) is { } doubted)
                (setup, step) = (doubted, SetupStep.Show);
            // always sent with what is stated (Ben's decision 1 of 2026-12-06): the five facts are the form's gate, and every
            // other fact left blank (the property line's source, the street edge) makes the rules it decides need review,
            // never a pass; it is asked in the topic that uses it, never before the check
            var anyway = step is SetupStep.SendAnyway or SetupStep.Send;
            log["setup_step"] = step.ToString();
            if (step == SetupStep.Show && setup is not null)
            {
                log["setup"] = setup.Needed;
                var shown = CheckRun.Flow.NothingSent(check.Ticket);
                if (shown)
                {
                    ResultsPane.NothingSent();                  // a phase picked while it read applies to no later check
                    if (clear.Length > 0)
                        ResultsPane.Say(clear.Trim());
                    SetupRun.Show(ui, doc, setup);
                }
                Blocked();
                check.End(shown ? "setup" : "cancelled");
                return;
            }
            var read = ProjectFacts.Read(RevitMarks.Model(doc));
            var view = Active() && ShowsPropertyLine(ui.ActiveUIDocument!);
            // checked anyway: never a pick first (the form's Pick on plan is the way to give it)
            var ask = anyway ? StreetAsk.NotNeeded : StreetEdges.Ask(read, read.StreetEdges is null, view, Active());
            log["street_ask"] = ask.ToString();
            if (ask == StreetAsk.Pick && Active() && check.Clock.Architect("street_pick", () => PickStreet(ui.ActiveUIDocument!, log)))
                check.Wrote = true;                       // the edge picked is written to its mark
            if (!CheckRun.Flow.IsCurrent(check.Ticket))
            {
                Blocked();
                check.End("cancelled");                   // cancelled during the pick (Revit answers then): not read
                return;
            }
            // the model read in slices, Revit free between them, the request made off its thread (GOD-6,
            // docs/decisions/2026-12-01_read_without_freezing.md); what follows the read is AfterRead's
            CheckRead.Begin(doc, check, new CheckRead.Before(added.Count, clear, view, ask, anyway, Again: false));
            Blocked();
        }
        catch (Exception e)
        {
            Blocked();
            ReadFailed(ui, check, e, clear, marksAdded);
        }
    }

    /// <summary>The read failed (before it, in a slice, making the request, or after it): the panel's error state, no
    /// row of this check shown, unless it was cancelled meanwhile.</summary>
    internal static void ReadFailed(UIApplication ui, CheckRun check, Exception e, string clear, int marksAdded)
    {
        var log = check.Log;
        log["error"] = $"{e.GetType().Name}: {e.Message}";
        log["where"] = e.StackTrace?.Split('\n').Take(8).Select(l => l.Trim()).ToList();
        if (!CheckRun.Flow.Fail(check.Ticket))
        {
            check.End("cancelled");                       // cancelled meanwhile (a pick, the project closed): not shown
            return;
        }
        check.End("failed");
        // the last check's rows taken down: never left showing as if they were this one's; in the pane, never a
        // dialog that blocks Revit (UI polish change 16), the technical words only behind Copy details
        ResultsPane.Reveal(ui);                           // the old dialog always showed: a hidden pane is brought up
        ResultsPane.Failed(CheckFailures.OfRead(e, clear + $"Nothing was checked: {e.GetType().Name}: {e.Message} (logged to {Trial.LogPath()})")
                                        .After(ClearPrefills.StatusLine(marksAdded, clear), check.Wrote) with { Project = check.ProjectName });
    }

    /// <summary>What follows the read (Revit's thread, queued once the request was made off it: <see cref="CheckRead"/>):
    /// the street edge asked for again when the one kept isn't on the lot read (then read again), else what the read
    /// gave: the request sent, or with nothing to send the Setup form saying what to fill in. As the read in one go
    /// always went on.</summary>
    internal static void AfterRead(UIApplication ui, Document doc, CheckRun check, CheckRead.Before before, ProjectPrepared prepared)
    {
        var log = check.Log;
        var started = Stopwatch.GetTimestamp();
        var picked = check.Clock.ArchitectSeconds;
        void Blocked() => check.Clock.Blocked("read", Stopwatch.GetElapsedTime(started).TotalSeconds - (check.Clock.ArchitectSeconds - picked));
        var (clear, ask, anyway, view) = (before.Clear, before.Ask, before.Anyway, before.View);
        if (!doc.IsValidObject)
        {
            Blocked();
            check.End("cancelled");                       // the project closed meanwhile: nothing sent
            return;
        }
        try
        {
            bool Active() => ui.ActiveUIDocument?.Document.Equals(doc) == true;
            // the edge kept can't be sent (no longer a lot edge, or matching two): asked for again at once, as its
            // message says, and checked once more (the typed reason, never its words); in a view that can show it
            if (!before.Again && CheckRun.Flow.IsCurrent(check.Ticket) && StreetEdges.NeedsNewPick(prepared))
            {
                ask = StreetEdges.Ask(ProjectFacts.Read(RevitMarks.Model(doc)), needed: true, view && Active(), Active());
                log["street_ask_again"] = ask.ToString();
                // (not read again once cancelled during that pick: Send then sends nothing)
                if (ask == StreetAsk.Pick && Active() && check.Clock.Architect("street_pick", () => PickStreet(ui.ActiveUIDocument!, log)))
                {
                    check.Wrote = true;                   // the edge picked is written to its mark
                    if (CheckRun.Flow.IsCurrent(check.Ticket))
                    {
                        CheckRead.Begin(doc, check, before with { Ask = ask, Again = true });
                        Blocked();
                        return;
                    }
                }
            }
            check.Read(prepared, before.MarksAdded, ask, clear);
            if (prepared.Request is not { } request)
            {
                // nothing sent: what to fill in, shown now (Done), unless the check was cancelled during a pick
                var shown = CheckRun.Flow.NothingSent(check.Ticket);
                // the Setup form, saying why nothing was sent (the zone missing on Check now anyway, a street edge
                // no longer on the lot): every way to give the fact is there
                if (shown)
                {
                    ResultsPane.NothingSent();                  // a phase picked while it read applies to no later check
                    // in plain words from what is missing (the old typing instructions stay in the log's "missing")
                    var marks = RevitMarks.Model(doc);
                    var notSet = SetupFacts.NotSent(marks, ProjectFacts.Read(marks, SetupRun.Place));
                    SetupRun.Show(ui, doc, notice: clear + SetupWords.NothingSent(prepared.StreetRefused, notSet,
                        SetupWords.Noun(Marks.Text(marks.ProjectMarks.GetValueOrDefault(Marks.Use.Guid))), LengthUnits.Of(marks.DisplayUnits).Symbol,
                        AreaUnits.Of(marks.AreaDisplayUnits).Symbol));
                }
                Blocked();
                check.End(shown ? "nothing_sent" : "cancelled");
                return;
            }
            // the district this request sends, if this session's lookup doubts it and the architect hasn't confirmed it:
            // nothing sent, the form asks (judged on the request itself: review rounds 5 to 9 of #542)
            if (SetupRun.Doubts(doc, request))
            {
                Blocked();
                var asked = CheckRun.Flow.NothingSent(check.Ticket);
                if (asked)
                {
                    ResultsPane.NothingSent();
                    SetupRun.Show(ui, doc, notice: clear + ScreenOne.DoubtWords);
                }
                check.End(asked ? "setup" : "cancelled");
                return;
            }
            Blocked();
            // the read's end, then the send through the panel's ExternalEvent, which Revit raises only once it is idle,
            // after the input it queued meanwhile: a Cancel clicked during the read is handled first, and then nothing is
            // sent and the worker keeps running (the edit count was kept when the model's copy ended: CheckFlow.Copied).
            // Never sent from the pane's hop itself: that runs at StepPriority, posted at once, ahead of a queued click
            if (check.ReadEnded())
                ResultsPane.AfterInput(() => ResultsPane.Post("Send the check", _ => check.Send(request),
                    refused: () => check.Refused("the check's send")));
        }
        catch (Exception e)
        {
            Blocked();
            ReadFailed(ui, check, e, clear, before.MarksAdded);
        }
    }

    /// <summary>The worker's answer, back on Revit's thread (the panel's ExternalEvent): shown fresh, shown stale (an
    /// edit was committed after the read), or ignored (cancelled, or not the check the panel waits for), as
    /// <see cref="CheckFlow"/> decides now, on this thread, where every edit is counted. A failed wait (the worker
    /// crashed, timed out, or answered something unreadable) is the error state: no row of it is ever shown.</summary>
    internal static void Answered(UIApplication ui, Document doc, CheckRun check, Task<CheckResult> sent)
    {
        var log = check.Log;
        var started = Stopwatch.GetTimestamp();
        // the time this took on Revit's thread, added before the log line is written
        void End(string how)
        {
            check.Clock.Blocked("show", Stopwatch.GetElapsedTime(started).TotalSeconds);
            check.End(how);
        }
        try
        {
            var use = CheckRun.Flow.Arrived(check.Ticket, sent);
            log["answer_use"] = use.ToString();
            if (sent.Status != TaskStatus.RanToCompletion)
            {
                var e = sent.Exception?.GetBaseException() ?? new OperationCanceledException("the check was cancelled");
                log["error"] = $"{e.GetType().Name}: {e.Message}";
            }
            if (use == AnswerUse.Ignore)
            {
                End("cancelled");                         // cancelled (its stopped worker's error too): nothing shown
                return;
            }
            if (use == AnswerUse.ShowError)
            {
                End("failed");
                // one message per failure (UI polish change 13), from what the wait ended with
                var why = sent.Exception is { } failed ? CheckFailures.Unwrap(failed) : new OperationCanceledException("the check was cancelled");
                ResultsPane.Reveal(ui);
                ResultsPane.Failed(CheckFailures.Of(why, CheckWords.CheckerStopped((string)log["error"]!) + $" (logged to {Trial.LogPath()})")
                                                .After(ClearPrefills.StatusLine(check.MarksAdded, check.Clear), check.Wrote) with { Project = check.ProjectName });
                return;
            }
            // where the show's time goes (the pane's draw, 2026-12-14): the answer's words and rows, then the project's
            // marks read for the pane (RevitMarks.Reads), the rest the labels and the pane's own
            var answering = Stopwatch.GetTimestamp();
            var run = Answer(doc, check.Prepared!, sent.Result, log);
            log["show_answer_s"] = Stopwatch.GetElapsedTime(answering).TotalSeconds;
            var marksBefore = RevitMarks.Reads;
            Show(ui, doc, run, check.MarksAdded, check.Ask, check.Clear, check.ReadAt, stale: use == AnswerUse.ShowStale,
                 readContext: check.ReadContext);
            log["show_marks"] = new Dictionary<string, object?>
            {
                ["reads"] = RevitMarks.Reads.Count - marksBefore.Count,
                ["seconds"] = Math.Round(RevitMarks.Reads.Seconds - marksBefore.Seconds, 3),
            };
            End(use == AnswerUse.ShowStale ? "shown_stale" : "shown");
        }
        catch (Exception e)
        {
            // an answer that can't be shown (its words or rows can't be made): the error state, never part of it
            log["error"] = $"{e.GetType().Name}: {e.Message}";
            log["where"] = e.StackTrace?.Split('\n').Take(8).Select(l => l.Trim()).ToList();
            End("failed");
            ResultsPane.Reveal(ui);
            ResultsPane.Failed(CheckFailures.Of(e, check.Clear + $"Nothing was checked: {e.GetType().Name}: {e.Message} (logged to {Trial.LogPath()})")
                                            .After(ClearPrefills.StatusLine(check.MarksAdded, check.Clear), check.Wrote) with { Project = check.ProjectName });
        }
    }

    internal sealed record Ran(ProjectPrepared Prepared, CheckResult? Result, ResultWords? Words, string? FullText,
                               ResultModel? Model = null, string? AnswerFile = null);

    /// <summary>Reads, sends and logs one check of the document, all on this thread (the check asked for by file:
    /// no panel, nothing to keep free); everything in the log, whatever happens.</summary>
    internal static Ran Run(Document doc, RevitApplication app, Dictionary<string, object?> log, bool anyway = false)
    {
        (RevitModel Outside, RevitModel Inside, PlaceInfo? Place)? models = null;
        // one worker for the read's question and the send: a request is never sent to a worker its read didn't ask (GOD-189)
        var worker = Trial.WorkerAsync();
        var prepared = ReadModel(doc, app, log, worker, anyway, read: (o, i, p) => models = (o, i, p));
        if (prepared.Request is not { } request)
        {
            Trial.Log("check_project", log);
            return new Ran(prepared, null, null, null);
        }
        var sw = Stopwatch.StartNew();
        // timed as the pane's Check is (CheckFlow): stopped only when the checker says nothing for the first silence, its
        // progress lines and heartbeats keeping it going, up to the ceiling; a fixed 60 s for the whole answer stopped
        // the twelve-unit building's check once its stair rooms were read and its three stories' routes measured (about
        // 3 minutes on the trial laptop under load, every silence 15 s)
        // and asked again, once, of a checker started afresh when Gordium's files changed on disk since it started (GOD-189)
        // (its request made again from the same read, the fresh worker answering the read's questions)
        var restart = new CheckerRestart(Trial.RestartAsync, (fresh, cancel) => models is (var outside, var inside, var place)
            ? Task.Run(() => Prepare(outside, inside, Task.FromResult(fresh), anyway, place).Request, cancel)
            : Task.FromResult<ProjectRequest?>(null));
        static Task<CheckResult> Ask(WorkerClient w, ProjectRequest r) => ProjectCheck.SendAsync(w, r, silence: CheckFailures.FirstSilence);
        CheckResult result;
        try
        {
            result = Task.Run(async () => await restart.AskAsync(await worker.ConfigureAwait(false), request, Ask)
                                                       .ConfigureAwait(false))
                         .GetAwaiter().GetResult();
        }
        finally
        {
            CheckRun.Restarted(restart, log, null);
        }
        log["check_s"] = sw.Elapsed.TotalSeconds;
        var run = Answer(doc, prepared, result, log);
        Trial.Log("check_project", log);
        return run;
    }

    /// <summary>Reads the document into the request, on Revit's thread (where the read's time went: the log's
    /// read_steps, README "The results log"; kept on this thread for this read only, never in a record or the request;
    /// logged with whatever was read, a failure's too). <paramref name="worker"/> is the worker being started: waited
    /// for here only when the read asks it which objects are left out.</summary>
    internal static ProjectPrepared ReadModel(Document doc, RevitApplication app, Dictionary<string, object?> log, Task<WorkerClient> worker,
                                              bool anyway = false, Action<RevitModel, RevitModel, PlaceInfo?>? read = null)
    {
        var steps = new ReadSteps();
        using var keep = ReadSteps.Begin(steps);
        try
        {
            return ReadModel(doc, app, log, worker, steps, anyway, read);
        }
        catch
        {
            log["read_steps"] = steps.ToLog();
            throw;
        }
    }

    private static ProjectPrepared ReadModel(Document doc, RevitApplication app, Dictionary<string, object?> log, Task<WorkerClient> worker,
                                             ReadSteps steps, bool anyway, Action<RevitModel, RevitModel, PlaceInfo?>? read = null)
    {
        var sw = Stopwatch.StartNew();
        // both reads on Revit's thread, one after the other, of the same document: the same phases and options
        var outside = ReadSteps.Time("outside", () => RevitRead.Model(doc, app.VersionNumber, app.VertexTolerance));
        var inside = ReadSteps.Time("inside", () => RevitInterior.Model(doc));
        var place = SetupRun.Place;
        read?.Invoke(outside, inside, place);
        var prepared = Prepare(outside, inside, worker, anyway, place);
        Logged(log, outside, prepared, steps, sw.Elapsed.TotalSeconds);
        return prepared;
    }

    /// <summary>The request made from the read's two models (on any thread: nothing in it calls Revit, a curved lot
    /// line's points having been worked out during the read, LotCurvePoints), with <paramref name="place"/>: Setup's
    /// place and code books as they were at the read (SetupRun.Place, read on Revit's thread), the same when the request
    /// is made again for a restarted worker (GOD-189).</summary>
    internal static ProjectPrepared Prepare(RevitModel outside, RevitModel inside, Task<WorkerClient> worker, bool anyway, PlaceInfo? place)
    {
        // (its two readers timed apart, prepare.interior_reader and prepare.site_reader, the worker's left-out answer in
        // the second as prepare.left_out_ask)
        // the place the address is in, as the worker decided it with the Setup options (null: none known, so the worker places the address itself; with no address nothing is sent)
        return ReadSteps.Time("prepare", () => ProjectCheck.PrepareAsync(outside, inside, new StartedLeftOut(worker), anyway: anyway,
                                                                         timed: name => ReadSteps.Step(name), place: place).GetAwaiter().GetResult());
    }

    /// <summary>What the read gave, in the log (Revit's thread: the check's log line is written there): its seconds,
    /// what is missing, the lot's edges, the request, and where the read's time went (read_steps).</summary>
    internal static void Logged(Dictionary<string, object?> log, RevitModel outside, ProjectPrepared prepared, ReadSteps steps, double seconds)
    {
        log["read_s"] = seconds;
        log["missing"] = prepared.Missing;
        log["not_stated"] = prepared.NotStated.Select(m => m.Name).ToList();
        // each opening whose ground outside wasn't read, with why (GOD-262: a stair door's refusal was said nowhere)
        if (prepared.Inside is { } inside)
            log["ground_not_read"] = InteriorReader.GroundsNotRead(inside);
        // in Revit's internal coordinates, as the Street edge mark keeps them (the request's site is in shared ones)
        log["lot_edges_internal"] = outside.LotLines.Where(l => l.IsPropertyLine).Select(l => new Dictionary<string, object?>
        {
            ["property_line"] = l.UniqueId,
            ["edges"] = l.Curves.Select(c => StreetEdges.Format([(c.Start, c.End)])).ToList(),
        }).ToList();
        if (prepared.Request is { } request)
            using (ReadSteps.Step("log_request"))
                log["request"] = new JsonObject
                {
                    ["site"] = request.Site.DeepClone(), ["facts"] = request.Facts.DeepClone(), ["interior"] = request.Interior.DeepClone(),
                }.ToJsonString();
        log["read_steps"] = steps.ToLog();
    }

    /// <summary>The worker's left-out question (<see cref="WorkerLeftOut"/>), the worker being started waited for only
    /// when it is asked (on Revit's thread, as the read's step worker_wait): its start overlaps the read.</summary>
    private sealed class StartedLeftOut(Task<WorkerClient> worker) : ILeftOutAsker
    {
        public Task<IReadOnlyList<LeftOutDecision>> AskAsync(JsonObject? lot, JsonArray objects, JsonArray buildings,
                                                             JsonObject definitions, CancellationToken cancel)
        {
            // the whole question timed, the worker waited for included, ended when its answer is in (on whichever
            // thread that is, while Revit's waits for it); a question that throws is still timed
            var asked = ReadSteps.Step("prepare.left_out_ask");
            ReadSteps.Count("prepare.left_out_objects", objects.Count);
            WorkerClient client;
            try
            {
                client = ReadSteps.Time("worker_wait", () => worker.GetAwaiter().GetResult());
            }
            catch (Exception e) when (e is not WorkerException and not OperationCanceledException)
            {
                // the worker couldn't be started (no Gordium folder, Revit closing): the checker's failure, said as such
                // in the pane, never as Revit's read (UI polish PR 5 review round 6)
                asked.Dispose();
                throw new WorkerUnavailableException($"The Gordium checker couldn't be started: {e.Message}", e);
            }
            catch
            {
                asked.Dispose();
                throw;
            }
            return Answered(Asked(client, lot, objects, buildings, definitions, cancel), asked);
        }

        /// <summary>The question asked of <paramref name="client"/>; when another check's restart stopped it before it
        /// took the question (GOD-189: <see cref="CheckerRestart.Why"/>), asked once of the session's fresh worker
        /// (launched after that stop, so it reads Gordium's files as they are now). The check's send, to that stopped
        /// worker, then restarts too, or, in a request made again for a restart already tried, leaves the old answer.</summary>
        private static async Task<IReadOnlyList<LeftOutDecision>> Asked(WorkerClient client, JsonObject? lot, JsonArray objects,
                                                                        JsonArray buildings, JsonObject definitions, CancellationToken cancel)
        {
            try
            {
                return await new WorkerLeftOut(client).AskAsync(lot, objects, buildings, definitions, cancel).ConfigureAwait(false);
            }
            catch (WorkerStoppedException) when (client.StopAskedFor(CheckerRestart.Why))
            {
                var fresh = await Trial.WorkerAsync().WaitAsync(cancel).ConfigureAwait(false);
                return await new WorkerLeftOut(fresh).AskAsync(lot, objects, buildings, definitions, cancel).ConfigureAwait(false);
            }
        }

        private static async Task<IReadOnlyList<LeftOutDecision>> Answered(Task<IReadOnlyList<LeftOutDecision>> answer, ReadSteps.Timer asked)
        {
            try
            {
                return await answer.ConfigureAwait(false);
            }
            finally
            {
                asked.Dispose();
            }
        }
    }

    /// <summary>The answer in words and rows (each element's label and the phase read here, on Revit's thread), and
    /// logged.</summary>
    private static Ran Answer(Document doc, ProjectPrepared prepared, CheckResult result, Dictionary<string, object?> log)
    {
        // the whole answer (about 30 MB on a large model) kept beside the check's workbook, the newest checks' only, and
        // named in the line; in the line itself only when that file can't be written (GOD-187: the log grew to 16 GB).
        // Written here, before the check's line: the file is there when its line is
        var raw = result.Raw.GetRawText();
        var kept = TrialLog.KeepAnswer(raw, log.GetValueOrDefault("report") as string,
                                       ExcelExport.Folder(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)), DateTime.Now);
        if (kept is not null)
            log["answer_file"] = kept;
        else
            log["answer"] = raw;
        // the ground read from a Toposolid, by Revit's id (Select by ID finds it; GOD-244)
        var ground = prepared.Ground is { } g
            ? ResultText.GroundWords(g.Toposolid, g.Type, doc.GetElement(g.UniqueId)?.Id.Value) : null;
        var model = ResultRows.Build(result, PhaseName(doc, prepared.PhaseChecked), prepared.OptionsChecked, prepared.Inside, prepared.Street,
                                     prepared.PhaseWhy, ground);
        // the log says the counts as the pane does, with what each counts (Europa's recording, 2026-12-02)
        var words = ResultText.Format(result, PhaseName(doc, prepared.PhaseChecked), prepared.OptionsChecked, prepared.Inside,
                                      uid => Label(doc, uid), street: prepared.Street, phaseWhy: prepared.PhaseWhy, ground: ground) with { Counts = model.CountsSaid };
        var full = (ResultText.Format(result, PhaseName(doc, prepared.PhaseChecked), prepared.OptionsChecked, prepared.Inside,
                                      uid => Label(doc, uid), maxOtherRows: int.MaxValue, street: prepared.Street, phaseWhy: prepared.PhaseWhy, ground: ground) with { Counts = model.CountsSaid }).ToString();
        log["street"] = prepared.Street;
        log["state"] = result.State.ToString();
        log["summary"] = result.Summary;
        log["counts"] = model.CountsSaid;           // the pane's counts beside the checker's line ("822 to review": parts)
        log["shown"] = words.ToString();
        log["notes"] = prepared.Inside?.Notes.Select(n => $"{n.Part} {n.Field}: {n.Why}").ToList();
        log["route_notes"] = prepared.Inside?.RouteNotes.Select(n => $"{n.Part} {n.Field}: {n.Why}").ToList();   // the escape routes, apart
        return new Ran(prepared, result, words, full, model, kept);
    }

    /// <summary>The run in the results panel (what to fill in first when nothing was sent), every row in the text
    /// file; each element's label read here, on Revit's thread, for the panel. <paramref name="clear"/> is
    /// <see cref="ClearPrefills.Head"/>'s words (the makers' clear openings filled, or why they couldn't be): shown in
    /// the panel's status line beside the marks added, and first in the text file. <paramref name="when"/> is when the
    /// model was read; <paramref name="stale"/>: an answer whose model was edited after its read (shown greyed, saying
    /// so, never green).</summary>
    private static void Show(UIApplication ui, Document doc, Ran run, int marksAdded, StreetAsk ask, string clear, DateTime when, bool stale,
                             string? readContext = null)
    {
        var labels = new Dictionary<string, string>(StringComparer.Ordinal);
        var ids = new Dictionary<string, long>(StringComparer.Ordinal);
        var facts = new Dictionary<string, ElementFacts>(StringComparer.Ordinal);
        string files;
        var model = run.Model;
        if (model is not null)
        {
            var file = Path.Combine(Path.GetDirectoryName(Trial.LogPath())!, "check_project_result.txt");
            File.WriteAllText(file, clear + run.FullText + "\n", new UTF8Encoding(false));
            foreach (var uid in model.Groups.SelectMany(g => g.AllRows).SelectMany(r => r.Elements).Distinct(StringComparer.Ordinal))
                if (Label(doc, uid) is { } label)
                {
                    labels[uid] = label;
                    ids[uid] = doc.GetElement(uid).Id.Value;
                }
            // the types and levels of the elements a rule fixed on one names (GOD-17: an issue group splits by them),
            // read here once; never what decides a result
            try
            {
                Facts(doc, model.Groups.SelectMany(g => g.AllRows).Where(r => r.FixedOn is not null).SelectMany(r => r.Elements), facts);
            }
            catch (Exception x)                 // a fact Revit won't give leaves its group unsplit, never the check undone
            {
                Trial.Log("results_panel", new Dictionary<string, object?> { ["element_facts"] = $"{x.GetType().Name}: {x.Message}" });
            }
            // the answer's own file when it was kept in one (GOD-187), else the log holds it with the request
            files = run.AnswerFile is { } answer
                ? $"Every row: {file}. The answer: {answer}. The request: {Trial.LogPath()}"
                : $"Every row: {file}. The request and the answer: {Trial.LogPath()}";
            if (stale)
                model = ResultRows.Stale(model, when, CheckWords.ChangedWhileChecking(when));
        }
        else
            files = $"Logged to {Trial.LogPath()}";
        // a Look up that ended while the checker worked doubts the district it was sent with: shown greyed, never kept
        // (merge of #541's review: the doubt was asked only as a check began)
        var doubted = model is { Stale: null } && SetupRun.Doubts(doc, run.Prepared.Request);
        if (doubted)
            model = ResultRows.Stale(model!, when, ScreenOne.DoubtedSince(when), StaleReason.ZoneDoubted);
        // what these results were checked with, recorded: a later Look up's doubt is judged against it (SetupRun.Sent)
        if (model is not null && run.Prepared.Request is { } checkedWith)
            SetupRun.Sent(doc, checkedWith);
        // the project's marks read once for everything below (a full read of its rooms, doors, windows and levels with
        // their marks, and the phase checked): read once each by the four of them, it was 3.1 s of Europa's 4.4 s show on
        // Revit's thread (live, 2026-12-14; one read 0.9 s). Nothing below writes to the model, so one read is what
        // each of the four read; a read Revit refuses is refused to each, as its own read was (Lazy keeps the exception)
        var marks = new Lazy<RevitModel>(() => RevitMarks.Model(doc));
        // the project's facts as the Setup form's fields: what the questions card asks with, and what What changed says
        // the architect changed since the check before (UI polish change 40)
        // what the Setup form asks from now on (setup_facts); a check gone stale while it ran keeps nothing
        SetupRun.Checked(doc, marks, run.Model is not null && !stale ? run.Model.SetupFacts : null,
                         run.Model is not null && !stale ? run.Model.SetupFactSets : null, run.Model?.Views?.Sets?.Catalog,
                         run.Model is not null && !stale ? run.Model.SetupFactsUnread : null,
                         // a check gone stale still keeps a floor below the way in (it only ever withholds the statement)
                         run.Model?.BasementShown, answered: run.Model is not null,
                         rules: run.Model is not null && !stale ? run.Model.SetupFactRules : null,
                         // a reading of none only from a check that isn't stale (it may suggest a statement)
                         readings: run.Model is not null && !stale ? run.Model.NoneReadings : null,
                         // offered only while the model's state no event marks is the one read (the read's own
                         // KeptContext still the same now; never for a workshared project or one with links)
                         readingsContext: KeptContext(doc) is { } readNow && readNow == readContext ? ReadingsContext(doc) : null);
        // the code the check said governs, for the Setup form's Code that governs (while its deciding facts stand)
        SetupRun.CheckedUnder(doc, run.Model is not null && !stale ? run.Model.Code : null, marks);
        // "Check zoning only" (some of the five facts left blank: decision 1): the results shown for Zoning alone, every other
        // topic off (a fail anywhere still shows, and the check is stamped partial); never kept on Project Information
        // whether zoning ran is the answer's own (its code books), never a place kept from an earlier address (review
        // round 5); an older worker names no books: the place as known, else zoning as before
        var zoningRan = model?.Views?.Sets?.Books is { Count: > 0 } ranBooks
            ? ranBooks.Any(b => b.Key == "zoning") : SetupRun.Place?.Zoning ?? true;
        var zoningOnly = FiveFacts.ZoningOnly(marks.Value, zoningRan);
        var sets = model?.Views?.Sets is { } shownSets ? CheckSetsMark.Read(doc) : null;
        if (zoningOnly && sets is not null && model?.Views?.Sets?.Catalog is { } cat && cat.Set(FiveFacts.ZoningSet) is not null)
            sets = sets.Only(FiveFacts.ZoningSet, cat);
        var questions = model?.Views is not null ? SetupRun.Questions(marks) : null;
        // New building beside answers only existing work has, as the model holds it now: said after the results' line
        // on every check, not only after the Save that made it (the orchestrator's live check of #616)
        ResultsPane.Notice(model is not null ? SetupRun.NewButExisting(marks) : null, DocKeys.Of(doc));
        // kept for Check to show again only when shown fresh, with rows, nothing sent without and nothing to fill in
        // (KeptCheck); any other answer forgets what was kept
        // and only for the context the model was read in (skeptic round 1: a design option switched while the checker
        // worked raises no change: the answer kept under the new one would be the old one's)
        Kept.Answered(run.Result is { } answered && model is not null && KeptContext(doc) is { } context && context == readContext
                          ? new KeptAnswer(DocKeys.Of(doc), when, Checker(answered.About), context) : null,
                      fresh: !stale && !doubted && model?.Stale is null && run.Prepared.Missing.Count == 0 && run.Prepared.NotStated.Count == 0);
        ResultsPane.Show(ui, doc, new PanelContent(doc.Title, when, model,
                                                   StreetEdges.MissingAsShown(run.Prepared.Missing, ask), marksAdded, labels, files,
                                                   ClearWords: clear, Ids: ids, Key: DocKeys.Of(doc), Questions: questions,
                                                   Sets: sets,
                                                   ChooseFirst: model?.Views?.Sets is not null && !zoningOnly && CheckSetsMark.AsksFirst(doc),
                                                   ZoningOnly: zoningOnly,
                                                   NotStated: run.Prepared.NotStated.Select(m => SetupWords.SentWithout(m, SetupWords.Noun(
                                                       run.Prepared.Request?.Facts["use"]?.GetValue<string>()), LengthUnits.Of(doc.GetUnits()
                                                       .GetFormatOptions(SpecTypeId.Length).GetUnitTypeId().TypeId).Symbol,
                                                       AreaUnits.Of(doc.GetUnits().GetFormatOptions(SpecTypeId.Area).GetUnitTypeId().TypeId).Symbol)).ToList())
        {
            Facts = facts,
            // the "Reviewed" ticks the project keeps (HandChecks): each matches only its own result, unchanged
            Ticks = HandChecksMark.Read(doc),
            // a "has none" tick stated Yes but not used (not sent, or refused by the checker), with why (U2); and an
            // Elevators or Shafts No the model's drawing overrules (features_drawn sent)
            NotUsed = HasNone.NotUsed(run.Prepared.Inside?.Ticks, model?.HasNoneNotUsed, run.Prepared.Inside?.DrawnShown),
            // the books the answer says ran, and the place's books in force Gordium doesn't check (GOD-21)
            Coverage = CodeBookRows.CoverageLine([.. (model?.Views?.Sets?.Books ?? []).Select(b => (b.Key, b.Title))], SetupRun.Codes,
                                                 [.. (model?.Views?.Sets?.LeftOutBooks ?? []).Select(b => (b.Key, b.Title))],
                                                 // a book whose law didn't run (waiting on the rooms, rules refused): not checked, with why (GOD-31)
                                                 run.Result is { } ranResult ? CodeBookRun.DownOf(ranResult) : null,
                                                 // what of each book the check covered, from its results (GOD-121)
                                                 model?.Views is { } coveredViews ? CalmPane.ScopeLine(coveredViews) : null),
        });
    }

    /// <summary>Whether the active view is a plan (a site plan or floor plan) with a property line visible in it:
    /// the only view a street-edge click can land in.</summary>
    internal static bool ShowsPropertyLine(UIDocument ui) =>
        ui.ActiveView is ViewPlan { IsTemplate: false } plan
        && new FilteredElementCollector(ui.Document, plan.Id).OfClass(typeof(PropertyLine)).Any();

    /// <summary>Asks the architect to click the lot edges along the street, and keeps them in the Street edge mark.
    /// True when an edge was kept. (The check's own pick; the Setup form picks with <see cref="PickEdges"/> and writes
    /// the edge only on Save.)</summary>
    internal static bool PickStreet(UIDocument ui, Dictionary<string, object?> log)
    {
        var doc = ui.Document;
        var kept = PickEdges(ui, log);
        if (kept.Count == 0)
            return false;
        using var t = new Transaction(doc, ResultRows.StreetTransaction);
        t.Start();
        var p = doc.ProjectInformation.get_Parameter(Marks.StreetEdge.Guid)
                ?? throw new InvalidOperationException($"{Marks.StreetEdge.Quoted} isn't on Project Information");
        // Set's false throws naming the mark (the transaction then rolls back) and nothing is logged as kept
        StreetEdges.Keep(kept, p.Set, log);
        t.Commit();
        return true;
    }

    /// <summary>Revit's pick of the lot edges along the street, each said back in the architect's words ("the south
    /// edge of the lot, 100'-0\" long") and confirmed (UI polish changes 10 and 11): "Use this edge" ends the pick,
    /// "Use it, and pick another street edge" asks for one more, "Pick a different edge" forgets the click; never a
    /// silent wait for Esc after a confirmation (Ben hit it in the trial). The edges kept, nothing written (empty when
    /// none was, or no property line is drawn). The coordinates go only to the log.</summary>
    internal static List<PickedEdge> PickEdges(UIDocument ui, Dictionary<string, object?> log)
    {
        var doc = ui.Document;
        var all = RevitRead.LotLines(doc);
        var lines = all.Where(l => l.IsPropertyLine).ToDictionary(l => l.UniqueId);
        if (lines.Count == 0)
            return [];                                               // no property line: the dialog says what is missing
        var toShared = RevitRead.InternalToShared(doc);
        var tol = doc.Application.VertexTolerance;
        var session = new PickSession();
        var said = new List<string>();
        ResultsPane.Picking(true);                                   // the pane says what Revit is waiting for
        try
        {
        while (session.Asking)
        {
            Reference picked;
            try
            {
                picked = ui.Selection.PickObject(ObjectType.Element, new PropertyLines(), session.Prompt);
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                session.Escape();
                break;
            }
            var e = doc.GetElement(picked);
            if (e is null || !lines.TryGetValue(e.UniqueId, out var line))
                continue;
            var (edge, why) = StreetEdges.Nearest(line, RevitInterior.P(picked.GlobalPoint));
            if (edge is { } got)
            {
                // said back before it is kept: Revit highlights the whole property line, never the edge it took
                var words = EdgeWords.Of(got.A, got.B, all, toShared, tol) ?? new EdgeDescription(null, EdgeWords.FeetInches(got.Length));
                var (instruction, content, use, another, different) = PickSession.Confirm(words);
                var ask = new TaskDialog(StreetEdges.PickTitle)
                {
                    MainInstruction = instruction, MainContent = content, CommonButtons = TaskDialogCommonButtons.Cancel,
                    AllowCancellation = true,
                };
                ask.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, use);
                ask.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, another);
                ask.AddCommandLink(TaskDialogCommandLinkId.CommandLink3, different);
                var answer = ask.Show() switch
                {
                    TaskDialogResult.CommandLink1 => PickAnswer.Use,
                    TaskDialogResult.CommandLink2 => PickAnswer.UseAndAnother,
                    TaskDialogResult.CommandLink3 => PickAnswer.Different,
                    _ => PickAnswer.Close,
                };
                session.Answer(got, answer);
                said.Add($"{answer}: {StreetEdges.Describe(got, toShared)} ({words.Words})");
            }
            else
            {
                said.Add(why!);
                TaskDialog.Show(StreetEdges.PickTitle, why);
            }
        }
        }
        finally
        {
            ResultsPane.Picking(false);
        }
        log["street_picks"] = said;
        return [.. session.Kept];
    }

    /// <summary>The edges picked, in words ("the south edge, 100'-0\" and the east edge, 60'-0\""), or null when any
    /// can't be said.</summary>
    internal static string? EdgesInWords(Document doc, IReadOnlyList<PickedEdge> kept)
    {
        var all = RevitRead.LotLines(doc);
        var toShared = RevitRead.InternalToShared(doc);
        var said = kept.Select(e => EdgeWords.Of(e.A, e.B, all, toShared, doc.Application.VertexTolerance)?.Words).ToList();
        return said.Count == 0 || said.Any(w => w is null) ? null : PaneWords.And(said!);
    }

    private sealed class PropertyLines : ISelectionFilter
    {
        public bool AllowElement(Element elem) => elem is PropertyLine;

        public bool AllowReference(Reference reference, XYZ position) => true;
    }

    private static string? PhaseName(Document doc, string? id) =>
        id is null ? null : long.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
            ? doc.GetElement(new ElementId(n))?.Name ?? id : id;

    /// <summary>What Revit says of each element in <paramref name="uids"/> (GOD-17, <see cref="ElementFacts"/>): its type
    /// (a stair run's, its stair's: the riser and tread are the stair type's, and Edit type opens the stair), how many of
    /// that type the whole model holds (for a stair type, its stairs' runs, as results count them), and its level, into
    /// <paramref name="facts"/> by the element's own UniqueId (rows' elements already are, ResultText.Elements; GOD-230:
    /// <see cref="ElementFacts.UidOf"/> leaves one as it is). Each type counted once, over every element of the model.</summary>
    internal static void Facts(Document doc, IEnumerable<string> uids, Dictionary<string, ElementFacts> facts)
    {
        Dictionary<ElementId, int>? counts = null;
        foreach (var uid in uids.Select(ElementFacts.UidOf).Distinct(StringComparer.Ordinal))
        {
            if (doc.GetElement(uid) is not { } e)
                continue;
            var typed = e is Autodesk.Revit.DB.Architecture.StairsRun run && run.GetStairs() is { } stairs ? stairs : e;
            string? typeKey = null, typeName = null;
            var count = 0;
            if (typed.GetTypeId() is { } typeId && typeId != ElementId.InvalidElementId && doc.GetElement(typeId) is ElementType type)
            {
                typeKey = type.UniqueId;
                typeName = type.FamilyName is { Length: > 0 } family && family != type.Name ? $"{family}: {type.Name}" : type.Name;
                // each element of a type once; a stair type's, its stairs' runs (each run a result: "2 stair runs")
                counts ??= new FilteredElementCollector(doc).WhereElementIsNotElementType().ToElements()
                                                            .GroupBy(x => x.GetTypeId())
                                                            .ToDictionary(g => g.Key, g => g.Any(IsSketchedStair) ? 0 : g.Sum(RunsOf));
                count = counts.TryGetValue(typeId, out var n) ? n : 0;            // 0: not counted, no reach said
            }
            var levelId = typed.LevelId != ElementId.InvalidElementId ? typed.LevelId
                : typed.get_Parameter(BuiltInParameter.STAIRS_BASE_LEVEL_PARAM)?.AsElementId() ?? ElementId.InvalidElementId;
            var level = levelId != ElementId.InvalidElementId ? doc.GetElement(levelId)?.Name : null;
            facts[uid] = new ElementFacts(typeKey, typeName, count, level) { TypeElement = typed.UniqueId };
        }
    }

    // what one element of a type counts as, as its results count it: a component stair its runs, anything else 1
    private static int RunsOf(Element x) => x is Autodesk.Revit.DB.Architecture.Stairs st ? Math.Max(1, st.GetStairsRuns().Count) : 1;

    // a stair sketched the old way (a plain Element in Stairs: RevitInterior.LegacySketched's own test): its runs aren't
    // counted here, so a type holding one is left uncounted (never "1 stair run" beside its 2 here: review round 2)
    private static bool IsSketchedStair(Element x) =>
        x.GetType() == typeof(Element) && x.Category?.BuiltInCategory == BuiltInCategory.OST_Stairs;

    /// <summary>A UniqueId as the architect names the element (ElementNames: "CLOSET (40)", "Door D06", "Level: 1st
    /// floor"), by Revit's id only when nothing else names it; null for one not in the model.</summary>
    internal static string? Label(Document doc, string uid)
    {
        if (doc.GetElement(uid) is not { } e)
            return null;
        var room = e as SpatialElement;
        var name = room is not null ? e.get_Parameter(BuiltInParameter.ROOM_NAME)?.AsString() : e.Name;
        var mark = room is null ? e.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() : null;
        return ElementNames.Of(e.Category?.Name, name, room?.Number, mark, e.Id.Value);
    }

    /// <summary>A check asked for by file while Revit is idle, no clicks (check_project_request.json:
    /// <c>{"model": "&lt;path&gt;.rvt", "marks": {"Gordium: Zone": "R-1b", "Gordium: Lot surveyed": true, ...}}</c>,
    /// "marks" optional): the model opened, the marks given set (Gordium's marks added first), checked as the button
    /// checks it but with no street pick, logged (the result's words too) and closed unsaved. <c>"anyway": true</c>
    /// (optional) is the Setup form's Check now anyway: sent with what is set, each fact left out logged in
    /// <c>not_stated</c> (a model with no lot drawn, such as a permit set's; never without the zone). With
    /// <c>"pane": true</c> (GOD-6's live proof of the read in slices): the model opened as the active project, the marks
    /// set, and the pane's own check begun (<see cref="CheckRun.Start"/>, <c>"anyway"</c> its Check now anyway), read in
    /// slices as the architect's click reads it; logged as that check is, and left open (the trial closes Revit after its
    /// line).</summary>
    internal static string RequestPath => Path.Combine(Path.GetDirectoryName(Trial.LogPath())!, "check_project_request.json");

    internal static void RunRequest(UIApplication ui, string requestFile)
    {
        var request = JsonNode.Parse(File.ReadAllText(requestFile, Encoding.UTF8))!;
        var path = request["model"]!.GetValue<string>();
        if (request["pane"]?.GetValue<bool>() == true)
        {
            // through the pane's queue: a project is opened and made active from an API call, not from Revit's Idling
            ResultsPane.Post("Check a project by file", app => PaneRequest(app, path, request));
            return;
        }
        var app = ui.Application;
        var log = new Dictionary<string, object?> { ["file"] = path };
        var doc = app.OpenDocumentFile(path);
        try
        {
            log["document"] = doc.Title;
            if (request["marks"] is JsonObject marks)
                SetRequestMarks(doc, app, marks);
            var anyway = request["anyway"]?.GetValue<bool>() == true;
            log["anyway"] = anyway;
            var run = Run(doc, app, log, anyway);
            if (run.FullText is { } text)
                File.WriteAllText(Path.Combine(Path.GetDirectoryName(Trial.LogPath())!, "check_project_result.txt"), text + "\n",
                                  new UTF8Encoding(false));
        }
        catch (Exception e)
        {
            log["error"] = $"{e.GetType().Name}: {e.Message}";
            log["where"] = e.StackTrace?.Split('\n').Take(8).Select(l => l.Trim()).ToList();
            Trial.Log("check_project", log);
        }
        finally
        {
            doc.Close(false);
        }
    }

    /// <summary>The request's marks set on Project Information (Gordium's marks added first), each by its own kind.</summary>
    private static void SetRequestMarks(Document doc, RevitApplication app, JsonObject marks)
    {
        RevitMarks.AddMarks(doc, app, MarkSetup.Plan(RevitMarks.Bindings(doc)));
        using var t = new Transaction(doc, "Gordium: the request's marks");
        t.Start();
        foreach (var (name, value) in marks)
        {
            var m = Marks.All.FirstOrDefault(x => x.Name == name)
                    ?? throw new InvalidOperationException($"{name} is not one of Gordium's marks");
            var p = doc.ProjectInformation.get_Parameter(m.Guid)
                    ?? throw new InvalidOperationException($"{name} isn't on Project Information");
            // by the mark's own kind: a value of another kind, or a Set Revit refuses, and nothing is checked
            var (yesNo, words) = ProjectFacts.RequestValue(m, value);
            ProjectFacts.Write(m, value?.ToJsonString() ?? "null", () => yesNo is { } i ? p.Set(i) : p.Set(words!));
        }
        t.Commit();
    }

    /// <summary>The pane's own check of a project opened by file (<see cref="RunRequest"/>'s <c>"pane"</c>).</summary>
    private static void PaneRequest(UIApplication ui, string path, JsonNode request)
    {
        var log = new Dictionary<string, object?> { ["file"] = path, ["pane"] = true };
        try
        {
            var doc = ui.OpenAndActivateDocument(path).Document;
            // GOD-6 PR 3's live proof that a read again after a change is the full read: edits made as an architect
            // would make them (each its own transaction, so Revit reports what it changed), then no check; and a check
            // made with the project's last read let go (a full read, to compare with)
            if (request["edits"] is JsonArray edits)
            {
                log["edits"] = Edit(doc, edits);
                Trial.Log("check_project_edits", log);
                return;
            }
            if (request["forget"]?.GetValue<bool>() == true)
                ReadCache.Forget(doc);
            if (request["marks"] is JsonObject marks)
                SetRequestMarks(doc, ui.Application, marks);
            if (CheckRun.Start(ui, doc, anyway: request["anyway"]?.GetValue<bool>() == true) is { } refused)
            {
                log["error"] = refused;
                Trial.Log("check_project", log);
            }
        }
        catch (Exception e)
        {
            log["error"] = $"{e.GetType().Name}: {e.Message}";
            log["where"] = e.StackTrace?.Split('\n').Take(8).Select(l => l.Trim()).ToList();
            Trial.Log("check_project", log);
        }
    }

    /// <summary>The trial's edits (<see cref="PaneRequest"/>'s <c>"edits"</c>), each in its own transaction:
    /// <c>{"move": uid, "by": [dx, dy, dz]}</c> (feet), <c>{"delete": uid}</c>, <c>{"set": uid, "parameter": built-in
    /// name, "text": words}</c>. What each did, or why it couldn't.</summary>
    private static List<string> Edit(Document doc, JsonArray edits)
    {
        var said = new List<string>();
        foreach (var edit in edits.OfType<JsonObject>())
        {
            var uid = (edit["move"] ?? edit["delete"] ?? edit["set"])?.GetValue<string>() ?? "";
            if (doc.GetElement(uid) is not { } e)
            {
                said.Add($"{uid}: not in the model");
                continue;
            }
            var label = $"{uid} ({e.Category?.Name} {e.Name})";
            using var t = new Transaction(doc, "Gordium trial: an edit");
            t.Start();
            if (edit["move"] is not null && edit["by"] is JsonArray by)
                ElementTransformUtils.MoveElement(doc, e.Id, new XYZ(by[0]!.GetValue<double>(), by[1]!.GetValue<double>(), by[2]!.GetValue<double>()));
            else if (edit["delete"] is not null)
                doc.Delete(e.Id);
            else if (edit["set"] is not null && Enum.TryParse<BuiltInParameter>(edit["parameter"]?.GetValue<string>(), out var bip)
                     && e.get_Parameter(bip) is { IsReadOnly: false } p)
                p.Set(edit["text"]?.GetValue<string>() ?? "");
            else
            {
                t.RollBack();
                said.Add($"{uid}: not an edit the trial makes");
                continue;
            }
            said.Add($"{label}: {t.Commit()}");
        }
        return said;
    }
}
