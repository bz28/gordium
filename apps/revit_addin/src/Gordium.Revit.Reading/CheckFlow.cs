using System.Diagnostics;
using System.Text.Json.Nodes;
using Gordium.Worker;

namespace Gordium.Revit.Reading;

/// <summary>Where one "Check my project" is (design pass section 2.6, PR 8): <see cref="Idle"/> before any, then
/// <see cref="Reading"/> (Revit's API is called on Revit's own thread, in short slices with Revit's own work between
/// them, GOD-6; then the request is made off it), then
/// <see cref="Checking"/> (the request sent and waited for off Revit's thread: Revit is free), then one of
/// <see cref="Done"/>, <see cref="Cancelled"/> or <see cref="Failed"/>.</summary>
public enum CheckStage
{
    Idle,
    Reading,
    Checking,
    Done,
    Cancelled,
    Failed,
}

/// <summary>What the panel showed when a check began: what Cancel goes back to.</summary>
public enum PanelHad
{
    /// <summary>Nothing checked yet (the empty state).</summary>
    Nothing,

    /// <summary>An earlier check's results: kept on Cancel, marked stale (never shown as the new ones).</summary>
    Results,

    /// <summary>An earlier "nothing was checked: fill these in first": shown again as it was.</summary>
    Missing,

    /// <summary>An earlier check that failed (the error state).</summary>
    Error,
}

/// <summary>What to do with a worker's answer when it reaches Revit's thread.</summary>
public enum AnswerUse
{
    /// <summary>Not this check's (cancelled, a later check began, or it already ended): never shown.</summary>
    Ignore,

    /// <summary>The model is as it was read: shown as the current results.</summary>
    ShowFresh,

    /// <summary>The model changed after the read (an edit committed while the checker worked): shown stale, greyed,
    /// never green; the answer is for a model that is no longer the one open.</summary>
    ShowStale,

    /// <summary>No answer (the worker crashed, timed out, or answered something unreadable): the error state, no row
    /// of this check shown, so never a partial pass.</summary>
    ShowError,
}

/// <summary>
/// One "Check my project" at a time, without Revit (PR 8: a check that doesn't freeze Revit). The add-in reads the
/// model on Revit's thread, sends it and waits off that thread, then shows the answer back on Revit's thread; this
/// class decides, for each of those steps, whether it still belongs to the check the panel is waiting for:
/// <list type="bullet">
/// <item>Each check has a ticket (<see cref="TryStart"/>); a step of any other ticket is ignored, so an answer that
/// arrives after Cancel, or after a later check began, is never shown.</item>
/// <item>A second check while one runs is refused (the panel's button is Cancel meanwhile): the read is the part
/// that makes Revit wait, and a check started on top of another would read the model twice; an edit made meanwhile
/// already makes the coming answer stale, and Check again after it reads the model as it is.</item>
/// <item>Edits of the model being checked are counted (<see cref="Edited"/>, from Revit's DocumentChanged); the
/// count is kept when the read ends (<see cref="ReadDone"/>), and an answer is shown fresh only when it hasn't moved
/// since (<see cref="Answered"/>): an edit committed after the read and before the answer makes it stale.</item>
/// <item>Cancel (<see cref="Cancel"/>) cancels the wait's token (the add-in's worker request is then stopped) and
/// says what the panel goes back to: the earlier results marked stale, or the empty, missing or error state.</item>
/// <item>A failure (<see cref="Fail"/>: the worker crashed, timed out, or answered something unreadable) is the error
/// state: no row of the failed check is ever shown, so never a partial pass.</item>
/// </list>
/// Thread-safe (the answer's task ends on a pool thread); every call is cheap.
/// </summary>
public sealed class CheckFlow
{
    private readonly object _lock = new();
    private long _last;
    private long _current;                        // the running or last check's ticket; 0 before any
    private CheckStage _stage = CheckStage.Idle;
    private PanelHad _had;
    private long _edits;
    private long _editsAtRead;
    private bool _copied;                         // the read's edit count kept when its copy of the model ended
    private CancellationTokenSource? _cancel;

    /// <summary>The stage of the running, or last, check.</summary>
    public CheckStage Stage
    {
        get { lock (_lock) return _stage; }
    }

    /// <summary>Whether a check is reading or checking (the panel's button is then Cancel).</summary>
    public bool Running
    {
        get { lock (_lock) return IsRunning(_stage); }
    }

    private static bool IsRunning(CheckStage s) => s is CheckStage.Reading or CheckStage.Checking;

    /// <summary>What a panel shows, for <see cref="TryStart"/>: results when it shows a check's rows, the list of what
    /// to fill in when it shows a check that sent nothing, the error state after a failure, else nothing.</summary>
    public static PanelHad Had(bool shown, bool rows, bool failed) =>
        shown ? (rows ? PanelHad.Results : PanelHad.Missing) : failed ? PanelHad.Error : PanelHad.Nothing;

    /// <summary>What Cancel can go back to: what the panel had when the check began (<paramref name="had"/>), when it
    /// still shows it (<paramref name="now"/>: the earlier results or the list of what to fill in); else no rows (the
    /// earlier project closed meanwhile, say): the error state when either was one, else nothing. Cancel's words
    /// (<see cref="CheckWords.Cancelled"/>) are this one's, never "the results below" with none below.</summary>
    public static PanelHad Restored(PanelHad had, PanelHad now) =>
        had == now ? had : had == PanelHad.Error || now == PanelHad.Error ? PanelHad.Error : PanelHad.Nothing;

    /// <summary>Begins a check: its ticket, its stage Reading; null (and nothing changes) when one is running.
    /// <paramref name="had"/> is what the panel showed, for Cancel.</summary>
    public long? TryStart(PanelHad had)
    {
        lock (_lock)
        {
            if (IsRunning(_stage))
                return null;
            _cancel?.Dispose();
            _cancel = new CancellationTokenSource();
            _current = ++_last;
            _stage = CheckStage.Reading;
            _copied = false;
            _had = had;
            return _current;
        }
    }

    /// <summary>Whether <paramref name="ticket"/> is the check running now.</summary>
    public bool IsCurrent(long ticket)
    {
        lock (_lock)
            return ticket == _current && IsRunning(_stage);
    }

    /// <summary>The token that cancels <paramref name="ticket"/>'s wait (already cancelled when the ticket isn't the
    /// running check's).</summary>
    public CancellationToken Token(long ticket)
    {
        lock (_lock)
            return ticket == _current && IsRunning(_stage) && _cancel is { } c ? c.Token : new CancellationToken(canceled: true);
    }

    /// <summary>An edit of the model being checked, committed (Revit's DocumentChanged, the check's own transactions
    /// left out: ResultRows.ChangesTheCheck).</summary>
    public void Edited()
    {
        lock (_lock)
            _edits++;
    }

    /// <summary>How many edits of the model being checked were counted (<see cref="Edited"/>): a read in slices begins
    /// again when it moves between two slices (SlicedRead).</summary>
    public long Edits
    {
        get { lock (_lock) return _edits; }
    }

    /// <summary>The read's copy of the model ended (GOD-6: the request is then made off Revit's thread, while the
    /// architect may edit): the edit count is kept now, so an edit from here on makes the answer stale, as one after
    /// the read always did. Kept again by a later copy (the read made again after a street pick). False (nothing
    /// changes) when the ticket isn't the running check's or it isn't reading.</summary>
    public bool Copied(long ticket)
    {
        lock (_lock)
        {
            if (ticket != _current || _stage != CheckStage.Reading)
                return false;
            _editsAtRead = _edits;
            _copied = true;
            return true;
        }
    }

    /// <summary>The read ended and the request is about to be sent: Reading becomes Checking, and the model's edit
    /// count is kept (unless <see cref="Copied"/> kept it when the copy of the model ended: an edit since then is
    /// already after the read), so any later edit makes the answer stale. False (nothing changes) when the ticket
    /// isn't the running check's or it isn't reading (cancelled meanwhile: nothing is sent).</summary>
    public bool ReadDone(long ticket)
    {
        lock (_lock)
        {
            if (ticket != _current || _stage != CheckStage.Reading)
                return false;
            if (!_copied)
                _editsAtRead = _edits;
            _stage = CheckStage.Checking;
            return true;
        }
    }

    /// <summary>The check ended with nothing sent (a fact missing: the panel lists what to fill in): Done. False when
    /// the ticket isn't the running check's.</summary>
    public bool NothingSent(long ticket)
    {
        lock (_lock)
        {
            if (ticket != _current || _stage != CheckStage.Reading)
                return false;
            _stage = CheckStage.Done;
            return true;
        }
    }

    /// <summary>The worker answered, on Revit's thread now: Done, and how to show it (fresh only when no edit was
    /// counted since the read); <see cref="AnswerUse.Ignore"/> (nothing changes) for any other ticket, or one not
    /// checking (cancelled, failed, or already answered).</summary>
    public AnswerUse Answered(long ticket)
    {
        lock (_lock)
        {
            if (ticket != _current || _stage != CheckStage.Checking)
                return AnswerUse.Ignore;
            _stage = CheckStage.Done;
            return _edits == _editsAtRead ? AnswerUse.ShowFresh : AnswerUse.ShowStale;
        }
    }

    /// <summary>What to do with the outcome of <paramref name="ticket"/>'s wait (<see cref="Send"/>), on Revit's thread
    /// now: an answer is <see cref="Answered"/>'s; no answer (a fault or a cancel) is <see cref="AnswerUse.ShowError"/>
    /// when the check is still the running one (<see cref="Fail"/>), else ignored (a cancelled check's stopped worker).</summary>
    public AnswerUse Arrived(long ticket, Task<CheckResult> sent)
    {
        ArgumentNullException.ThrowIfNull(sent);
        if (sent.Status == TaskStatus.RanToCompletion)
            return Answered(ticket);
        return Fail(ticket) ? AnswerUse.ShowError : AnswerUse.Ignore;
    }

    /// <summary>Sends <paramref name="ticket"/>'s request and waits off the caller's thread (Revit's never waits): the
    /// worker being started waited for, then the check_site, both under the check's token (Cancel stops the worker:
    /// WorkerClient stops it on a cancel); the outcome (the answer, or the fault or cancel) and the seconds waited are
    /// given to <paramref name="arrived"/> on a pool thread, whatever happens. The task ends after it. With
    /// <paramref name="report"/>, the checker also writes the check's workbook there (<see cref="ExcelExport"/>). With
    /// <paramref name="restart"/>, an answer that says Gordium's files changed on disk since the worker started is
    /// asked again, once, of a worker started afresh (<see cref="CheckerRestart"/>, GOD-189).</summary>
    public Task Send(long ticket, Task<WorkerClient> worker, ProjectRequest request, Action<Task<CheckResult>, double> arrived,
                     TimeSpan? silence = null, IProgress<string>? step = null, string? report = null,
                     CheckerRestart? restart = null)
    {
        ArgumentNullException.ThrowIfNull(worker);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(arrived);
        var cancel = Token(ticket);
        var started = Stopwatch.GetTimestamp();
        return Task.Run(async () =>
            {
                var client = await worker.WaitAsync(cancel).ConfigureAwait(false);
                Task<CheckResult> Ask(WorkerClient w, ProjectRequest r) => ProjectCheck.SendAsync(w, r, cancel, silence, step, report);
                return restart is null ? await Ask(client, request).ConfigureAwait(false)
                                       : await restart.AskAsync(client, request, Ask, step, cancel).ConfigureAwait(false);
            }, cancel)
            .ContinueWith(sent => arrived(sent, Stopwatch.GetElapsedTime(started).TotalSeconds),
                          CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    /// <summary>The running check failed (the read threw, the worker crashed, timed out or answered something
    /// unreadable): Failed, the panel's error state. False (nothing changes) for any other ticket or a check no
    /// longer running: a cancelled check's stopped worker is not a failure to show.</summary>
    public bool Fail(long ticket)
    {
        lock (_lock)
        {
            if (ticket != _current || !IsRunning(_stage))
                return false;
            _stage = CheckStage.Failed;
            return true;
        }
    }

    /// <summary>Cancels the running check (the architect's Cancel, or the project checked closing): Cancelled, its
    /// wait's token cancelled, and what the panel goes back to; null when nothing is running.</summary>
    public PanelHad? Cancel()
    {
        CancellationTokenSource? cancel;
        PanelHad had;
        lock (_lock)
        {
            if (!IsRunning(_stage))
                return null;
            _stage = CheckStage.Cancelled;
            cancel = _cancel;
            had = _had;
        }
        cancel?.Cancel();                                 // outside the lock: its callbacks stop the worker
        return had;
    }
}

/// <summary>
/// One check's restart of its worker (GOD-189). The worker holds the code and law files it read when it started, so
/// once any of Gordium's files changes on disk (a pull or merge while Revit is open) it uses none of the law's rules
/// and says so (GOD-185 part 3: a refusal's or a dropped law's <see cref="Protocol.FilesChanged"/>). Then the check
/// asks its <c>fresh</c> for a worker launched since the old one was replaced (the old one stopped between requests), and
/// asks it the same check, once, its request made again from the same read of the model with the fresh worker
/// answering the request's own questions (which objects are left out: the old worker's code answered them), Setup's
/// place and code books as they were at the read (the architect's choices, carried over): the architect gets the rows of the files as they are now, with no restart of Revit.
/// Never a loop: at most one restart per check, and a fresh worker that still says its files changed (they changed
/// again) is shown as it says, with #653's own words and no restart line. Nothing is ever kinder for it: every law the old answer
/// dropped needs review, and the new answer is the checker's own.
/// </summary>
/// <param name="fresh">A worker launched since the old one (given) was replaced, the old one stopped: the
/// add-in's Trial.RestartAsync. Its task may end on any thread.</param>
/// <param name="remake">The check's request made again from the same read of the model, the given worker answering its
/// questions (CheckProjectCommand.Prepare); null when the read no longer gives one (then the old answer is shown).</param>
public sealed class CheckerRestart(Func<WorkerClient, CancellationToken, Task<WorkerClient>> fresh,
                                   Func<WorkerClient, CancellationToken, Task<ProjectRequest?>> remake)
{
    /// <summary>The check's step while the worker restarts (the panel's usual busy state, this its step line).</summary>
    public const string Step = "Restarting the checker to read Gordium's files as they are now…";

    /// <summary>"How it was checked"'s line for an answer from a restarted worker (<see cref="CheckResult.AfterRestart"/>).</summary>
    public const string Done = "Gordium restarted its checker to read its files as they are on disk now.";

    /// <summary>What a restart does with the session's worker (Trial.RestartAsync, under its lock): a start under way
    /// (<paramref name="starting"/>) or a running worker that isn't <paramref name="old"/> is taken as it is (only a
    /// restart, this check's or another's, or a failure replaces the old one, and a restart comes only once a worker
    /// said its files changed, so it reads them as they were since); never a start superseded or another check's worker stopped. Else a new worker is launched.</summary>
    public static RestartUse Choose(WorkerClient? current, bool starting, WorkerClient old) =>
        starting ? RestartUse.Starting
        : current is { IsStopped: false } && !ReferenceEquals(current, old) ? RestartUse.Running
        : RestartUse.Launch;

    /// <summary>Why the worker was restarted, for the log (<c>worker_restarted</c>).</summary>
    public const string Why = "Gordium's files changed, or couldn't be read, since the checker started";

    /// <summary>The log's <c>failed</c> when the fresh worker's answer still says its files changed.</summary>
    public const string StillChanged = "the fresh checker says Gordium's files changed too";

    /// <summary>The log's <c>failed</c> when the fresh worker was stopped (another check's restart) before it answered.</summary>
    public const string StoppedToo = "the fresh checker was stopped too";

    private int _tried;

    /// <summary>The request made again and sent to the fresh worker, or null: logged in place of the first (the
    /// answer shown is its answer), the first kept beside it (CheckRun.Restarted).</summary>
    public ProjectRequest? Remade { get; private set; }

    /// <summary>A request as the check's log keeps it (CheckProjectCommand.Logged's <c>request</c>).</summary>
    public static string RequestJson(ProjectRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new JsonObject
        {
            ["site"] = request.Site.DeepClone(), ["facts"] = request.Facts.DeepClone(), ["interior"] = request.Interior.DeepClone(),
        }.ToJsonString();
    }

    /// <summary>Whether the restart was tried for this check (at most once).</summary>
    public bool Tried => Volatile.Read(ref _tried) == 1;

    /// <summary>The old worker's process id, once the restart was tried.</summary>
    public int? Old { get; private set; }

    /// <summary>The fresh worker's process id, once it started.</summary>
    public int? New { get; private set; }

    /// <summary>Why no fresh worker could be had (its start failed) or the request couldn't be made again, or null: the
    /// old answer is then shown as it was.</summary>
    public string? Failed { get; private set; }

    /// <summary>The log line's fields (<c>worker_restarted</c>), or null when no restart was tried. Read after the
    /// check's outcome (its task's end orders the writes before).</summary>
    public Dictionary<string, object?>? LogFields() => Tried
        ? new() { ["why"] = Why, ["old_worker"] = Old, ["new_worker"] = New, ["failed"] = Failed }
        : null;

    /// <summary><paramref name="request"/> <paramref name="ask"/>ed of <paramref name="client"/>; when its answer says
    /// Gordium's files changed on disk since the worker started (a refusal's or a dropped law's
    /// <see cref="Protocol.FilesChanged"/>), or the worker was stopped for that before it took the request (another
    /// check's restart: <see cref="Why"/>), asked again of a fresh worker (<see cref="AgainAsync"/>). Any other answer
    /// or failure is as it came.</summary>
    public async Task<CheckResult> AskAsync(WorkerClient client, ProjectRequest request,
                                            Func<WorkerClient, ProjectRequest, Task<CheckResult>> ask,
                                            IProgress<string>? step = null, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(ask);
        CheckResult first;
        try
        {
            first = await ask(client, request).ConfigureAwait(false);
        }
        catch (WorkerRefusedException e) when (e.FilesChanged)  // zoning's refusal: the files changed
        {
            return await AgainAsync(client, () => throw e, ask, step, cancel).ConfigureAwait(false);
        }
        catch (WorkerStoppedException e) when (client.StopAskedFor(Why))      // stopped by another check's restart
        {
            return await AgainAsync(client, () => throw e, ask, step, cancel).ConfigureAwait(false);
        }
        return first.FilesChanged ? await AgainAsync(client, () => first, ask, step, cancel).ConfigureAwait(false) : first;
    }

    /// <summary>The check asked again of a fresh worker: once only (a second call gives <paramref name="asWas"/>), not
    /// after a cancel; <paramref name="asWas"/> (the old answer, or its refusal thrown) when no fresh worker can be
    /// had; else the fresh worker's own answer (marked <see cref="CheckResult.AfterRestart"/>, unless it too says the files
    /// changed: then shown as it says) or its own failure.</summary>
    internal async Task<CheckResult> AgainAsync(WorkerClient old, Func<CheckResult> asWas,
                                                Func<WorkerClient, ProjectRequest, Task<CheckResult>> ask,
                                                IProgress<string>? step, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();              // a cancelled check never restarts, nor logs one
        if (Interlocked.Exchange(ref _tried, 1) == 1)
            return asWas();
        var oldId = old.ProcessId;                          // read now: the old worker is stopped and disposed next
        Old = oldId;
        step?.Report(Step);
        WorkerClient client;
        try
        {
            client = await fresh(old, cancel).WaitAsync(cancel).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            Failed = "cancelled";
            throw;
        }
        catch (Exception e)
        {
            Failed = $"{e.GetType().Name}: {e.Message}";
            return asWas();                                  // the old answer: every law it dropped needs review
        }
        if (ReferenceEquals(client, old))                    // never by pid: Windows gives a dead process's id again
        {
            Failed = "no fresh checker was started";
            return asWas();
        }
        New = client.ProcessId;
        // the request made again with the fresh worker: never one the old worker's code helped make
        ProjectRequest? request;
        try
        {
            request = await remake(client, cancel).WaitAsync(cancel).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            Failed = "cancelled";
            throw;
        }
        catch (Exception e)
        {
            Failed = $"the check's request couldn't be made again: {e.GetType().Name}: {e.Message}";
            return asWas();
        }
        if (request is null)
        {
            Failed = "the check's request couldn't be made again";
            return asWas();
        }
        Remade = request;
        CheckResult again;
        try
        {
            again = await ask(client, request).ConfigureAwait(false);
        }
        catch (WorkerRefusedException e) when (e.FilesChanged)
        {
            Failed = StillChanged;                           // its refusal shown as it says
            throw;
        }
        catch (WorkerStoppedException)
        {
            // another check's restart stopped it too (never a second one), or it stopped for its own reason
            Failed = client.StopAskedFor(Why) ? StoppedToo : $"the fresh checker was stopped ({client.StoppedBecause})";
            return asWas();                                  // the old answer: every law it dropped needs review
        }
        catch (OperationCanceledException)
        {
            Failed = "cancelled";
            throw;
        }
        catch (Exception e)                                  // its own failure (a time-out, a crash, an answer not
        {                                                    // trusted): shown as that, and logged, never as a restart
            Failed = $"the fresh checker failed: {e.GetType().Name}: {e.Message}";      // that worked (round 5)
            throw;
        }
        if (!again.FilesChanged)
            return again.FromRestartedWorker();
        Failed = StillChanged;                               // changed again: shown as it says, never "as they are now"
        return again;
    }
}

/// <summary>What <see cref="CheckerRestart.Choose"/> says a restart does with the session's worker.</summary>
public enum RestartUse
{
    /// <summary>The worker being started: taken when it has started.</summary>
    Starting,

    /// <summary>The session's running worker, another than the old one: taken as it is.</summary>
    Running,

    /// <summary>A new worker launched, the old one stopped between requests.</summary>
    Launch,
}

/// <summary>The panel's words for each stage of a check (<see cref="CheckFlow"/>), kept here so they are tested.</summary>
public static class CheckWords
{
    /// <summary>The header button while a check runs.</summary>
    public const string Cancel = "Cancel";

    /// <summary>The header button otherwise, once a check's results were shown.</summary>
    public const string CheckAgain = "Check again";

    /// <summary>The header button before any check's results were shown (2026-12-02: "Check again" before a first
    /// check read as if one had run).</summary>
    public const string Check = "Check";

    /// <summary>The header button when no check runs: "Check" until a check's results were shown, then "Check again".</summary>
    public static string Idle(bool everShownResults) => everShownResults ? CheckAgain : Check;

    /// <summary>The header button from the click until Revit takes it (GOD-12 item 1: it kept saying "Check again"
    /// while it waited, so a click looked like nothing happened).</summary>
    public const string Waiting = "Checking…";

    /// <summary>What any words outside the header button say to send the architect to it (GOD-12 PR 5, review round 5).
    /// The button has two names (Check, Check again: the redesign's one name, never "Update" or "Start check") and an edit in the model changes it under any words that
    /// name it, so no words but its own label name it: they say this, which is true whatever it shows. A source scan
    /// (DetailTests.No_words_name_the_header_button) holds every other string to it.</summary>
    public const string RunAgain = "run the check again";

    /// <summary><see cref="RunAgain"/> where nothing was checked in this session yet (Save summary's and Export to
    /// Excel's refusals): names no button either, since the ribbon's command and the header's button are both "Check"
    /// (GOD-21 ribbon) and the header's changes under any words that name it.</summary>
    public const string RunFirst = "run a check";

    /// <summary><see cref="RunAgain"/> at the start of a sentence.</summary>
    public const string RunAgainStart = "Run the check again";

    /// <summary>Where <see cref="RunAgain"/> is done, said after it where the words sit away from the pane's header (a fix
    /// card's note, a refusal, the Setup list).</summary>
    public const string AtTop = " (the button at the top of the pane)";

    /// <summary>What a screen reader says for the out-of-date banner's <see cref="CheckAgain"/> (the redesign: one name,
    /// "Check again", where GOD-12 item 5 had "Update"): "Check again: the model changed after the 14:32 check", or for
    /// the earlier results after a cancel, "Check again: these are from the 14:32 check, before the check you
    /// cancelled".</summary>
    public static string StaleName(StaleReason reason, DateTime checkedAt)
    {
        var at = checkedAt.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        return reason switch
        {
            StaleReason.Cancelled or StaleReason.ZoneDoubted => $"Check again: these are from the {at} check, {PaneWords.StaleBefore(reason)}",
            _ => $"Check again: the model changed after the {at} check",
        };
    }

    /// <summary>The line under the header once a check's results are shown, until the next action (GOD-12 item 1:
    /// before, the line was cleared and nothing said the check had ended): "Check done · no result changed",
    /// "Check done · 3 rules changed · 1 rule left the check" (by rule, as What changed's heading counts them:
    /// <see cref="PaneWords.ChangeTally"/>), "Check done" on a project's first check here, and never "no result
    /// changed" for an answer not compared (the model changed while it ran: its rows may not be the model's). Never
    /// "nothing changed": the facts the architect changed are not results (review round 1, beside "You changed: …").
    /// No time: the header's line above says "Checked 14:32" (the Revit spot-check of GOD-12 saw it twice). When no
    /// verdict changed but some results say something new (an answered question, a figure), it says how many: the counts
    /// above moved, so "no verdict changed" alone read as nothing happening (the same spot-check).</summary>
    public static string Checked(CheckChange? change)
    {
        const string at = "Check done";
        if (change is null)
            return at;
        if (!change.Compared)
            return $"{at} · the model changed while it ran";
        // only a law that didn't run (or ran this time but not last): its words, then what the rest did, as below with
        // "other" (#699 round 2: "Egress … didn't run" alone dropped "1 result says something new")
        if (change.Rows.Count == 0 && PaneWords.LawsWords(change.NotRun, change.RanAgain) is { Length: > 0 } laws)
            return $"{at} · {laws} · " + (change.Said == 0 ? "no other result changed"
                : $"no other verdict changed · {(change.Said == 1 ? "1 result says" : $"{change.Said} results say")} something new");
        if (PaneWords.ChangeTally(change) is { Length: > 0 } tally)
            return $"{at} · {tally}";
        return change.Said == 0 ? $"{at} · no result changed"
            : $"{at} · no verdict changed · {(change.Said == 1 ? "1 result says" : $"{change.Said} results say")} something new";
    }

    /// <summary>The line under the header after a check: <see cref="Checked"/>'s words first, then any line the
    /// check's redraw had to say ("Added 3 Gordium marks to this project.").</summary>
    public static string WithChecked(string? checkedWords, string said)
    {
        ArgumentNullException.ThrowIfNull(said);
        return checkedWords is null ? said : said.Length == 0 ? checkedWords : $"{checkedWords}. {said}";
    }

    /// <summary>The button's word for a stage.</summary>
    public static string Button(CheckStage stage) =>
        stage is CheckStage.Reading or CheckStage.Checking ? Cancel : CheckAgain;

    /// <summary>The progress line while reading: Revit is free between the read's slices (GOD-6), and an edit then
    /// begins the read again (SlicedRead).</summary>
    public const string Reading = "Reading the model... You can keep working: an edit now starts the read again.";

    /// <summary>The progress line while the checker works, with how long it has: Revit is free.</summary>
    public static string Checking(TimeSpan waited) =>
        $"Checking (Gordium's checker, {Math.Max(0, (int)waited.TotalSeconds)} s)... You can keep working: an edit now " +
        "makes this answer stale.";

    /// <summary>The progress line for a running stage; null for any other.</summary>
    public static string? Progress(CheckStage stage, TimeSpan waited) => stage switch
    {
        CheckStage.Reading => Reading,
        CheckStage.Checking => Checking(waited),
        _ => null,
    };

    /// <summary>A second check asked for while one runs.</summary>
    public const string Refused = "A check is already running. Wait for it, or cancel it first (Cancel, at the top of the Gordium pane).";

    /// <summary>What the panel says after Cancel, by what it went back to.</summary>
    public static string Cancelled(PanelHad had) => had switch
    {
        PanelHad.Results => "Check cancelled: the results below are the earlier check's, and may not hold.",
        PanelHad.Missing => "Check cancelled: nothing new was checked.",
        _ => "Check cancelled: nothing was checked.",
    };

    /// <summary>The stale notice on the earlier results after Cancel (made at <paramref name="checkedAt"/>).</summary>
    public static string CancelledStale(DateTime checkedAt) =>
        $"These results are from {checkedAt:HH:mm}, {PaneWords.StaleBefore(StaleReason.Cancelled)}; the model may have changed since: {CheckWords.RunAgain}";

    /// <summary>The stale notice on an answer whose model was edited while the checker worked (read at
    /// <paramref name="readAt"/>).</summary>
    public static string ChangedWhileChecking(DateTime readAt) =>
        $"The model changed while this check ran (read at {readAt:HH:mm}): these results may not hold: {CheckWords.RunAgain}";

    /// <summary>The error state's line: the checker stopped (crashed, timed out, or answered something unreadable);
    /// no row of this check is shown.</summary>
    public static string CheckerStopped(string why) =>
        $"Gordium's checker stopped before answering ({why}): nothing was checked. {RunAgainStart}{AtTop}.";

    /// <summary>The project being checked was closed before the answer.</summary>
    public const string Closed = "The project being checked was closed: nothing was checked. Open it and " + RunAgain + ".";
}
