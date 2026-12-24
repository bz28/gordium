using System.Text.Json.Nodes;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>GOD-189: when the worker's answer says Gordium's files changed on disk since it started (GOD-185 part 3:
/// a dropped law's or zoning's refusal's <see cref="Protocol.FilesChanged"/>), the check asks a worker started afresh
/// the same check, once (<see cref="CheckerRestart"/>), its request made again with the fresh worker answering the
/// read's questions, so the architect gets the rows of the files as they are now with no restart of Revit. Never a
/// loop, never on any other answer, never after a cancel, and a fresh worker that still says changed is shown as it
/// says. Run against the stand-in worker (fake_worker.py), which answers each mode.</summary>
public sealed class CheckerRestartTests
{
    private static readonly ProjectRequest Request = new(
        JsonNode.Parse("""{"schema": "gordium.site/1"}""")!.AsObject(), JsonNode.Parse("""{"zone": "R-1b"}""")!.AsObject(), new JsonObject());

    /// <summary>The request made again (by the fresh worker): another object, so a test can tell which was sent.</summary>
    private static readonly ProjectRequest Remade = new(
        JsonNode.Parse("""{"schema": "gordium.site/1"}""")!.AsObject(), JsonNode.Parse("""{"zone": "R-1b"}""")!.AsObject(), new JsonObject());

    private static string FakeWorker =>
        Path.Combine(Env.Repo, "apps", "revit_addin", "tests", "Gordium.Worker.Tests", "fake_worker.py");

    private static Task<WorkerClient> Fake(string mode, TimeSpan? timeout = null) =>
        WorkerClient.StartAsync(new WorkerOptions
        {
            PythonPath = Env.Python, WorkingDirectory = Env.Repo, Arguments = [FakeWorker, mode],
            StartTimeout = TimeSpan.FromSeconds(30), RequestTimeout = timeout ?? TimeSpan.FromSeconds(30),
            Environment = new Dictionary<string, string> { ["GORDIUM_FAKE_PROTOCOL"] = "1.2" },
        });

    /// <summary>Each request sent, with the worker it went to.</summary>
    private sealed class Sent
    {
        public List<(WorkerClient Worker, ProjectRequest Request)> Each { get; } = [];

        public Task<CheckResult> Ask(WorkerClient w, ProjectRequest r)
        {
            lock (Each)
                Each.Add((w, r));
            return ProjectCheck.SendAsync(w, r);
        }
    }

    /// <summary>The restart's stand-ins for Trial.RestartAsync and CheckProjectCommand.Prepare: each call counted, with
    /// what it was given. The old worker is stopped as Trial stops it (its stop fired, never waited for) and a worker of
    /// the mode given started; the request is "made again" as <see cref="Remade"/>, with the worker that answered.</summary>
    private sealed class Fresh(string mode, Func<ProjectRequest?>? remade = null)
    {
        public List<WorkerClient> Calls { get; } = [];
        public List<WorkerClient> Started { get; } = [];
        public List<WorkerClient> MadeWith { get; } = [];
        public List<Task> Stops { get; } = [];

        public async Task<WorkerClient> StartAsync(WorkerClient old, CancellationToken cancel)
        {
            Calls.Add(old);
            Stops.Add(old.StopBetweenRequestsAsync(CheckerRestart.Why));      // as Trial: fired, not waited for
            var w = await Fake(mode);
            Started.Add(w);
            return w;
        }

        public Task<ProjectRequest?> RemakeAsync(WorkerClient w, CancellationToken cancel)
        {
            MadeWith.Add(w);
            return Task.FromResult(remade is null ? Remade : remade());
        }

        public CheckerRestart Restart() => new(StartAsync, RemakeAsync);

        public void Stop()
        {
            foreach (var w in Started)
                w.Dispose();
        }
    }

    private sealed class Steps : IProgress<string>
    {
        public List<string> Said { get; } = [];

        public void Report(string value)
        {
            lock (Said)
                Said.Add(value);
        }
    }

    [Theory]
    [InlineData("files_changed")]
    [InlineData("refused_files_changed")]
    public async Task An_answer_saying_the_files_changed_is_asked_again_once_of_a_fresh_worker(string mode)
    {
        using var old = await Fake(mode);
        var fresh = new Fresh("ok");
        try
        {
            var restart = fresh.Restart();
            var steps = new Steps();
            var sent = new Sent();
            var got = await restart.AskAsync(old, Request, sent.Ask, steps).WaitAsync(TimeSpan.FromSeconds(60));
            Assert.Single(fresh.Calls);
            Assert.Same(old, fresh.Calls[0]);
            await Task.WhenAll(fresh.Stops).WaitAsync(TimeSpan.FromSeconds(30));
            Assert.True(old.IsStopped);                                        // never asked again
            Assert.Equal(CheckerRestart.Why, old.StoppedBecause);
            // the request made again with the fresh worker answering its questions, and sent to it alone
            Assert.Equal([fresh.Started[0]], fresh.MadeWith);
            Assert.Equal(2, sent.Each.Count);
            Assert.Same(old, sent.Each[0].Worker);
            Assert.Same(Request, sent.Each[0].Request);
            Assert.Same(fresh.Started[0], sent.Each[1].Worker);
            Assert.Same(Remade, sent.Each[1].Request);
            Assert.True(got.AfterRestart);
            Assert.False(got.FilesChanged);
            Assert.Equal(Verdict.Complies, got.State);                         // the fresh worker's own answer
            Assert.Equal([CheckerRestart.Step], steps.Said);                   // the pane busy, its step saying why
            var log = restart.LogFields()!;
            Assert.Equal(CheckerRestart.Why, log["why"]);
            Assert.Equal(old.ProcessId, log["old_worker"]);                    // read after the old one was disposed
            Assert.Equal(fresh.Started[0].ProcessId, log["new_worker"]);
            Assert.Null(log["failed"]);
        }
        finally
        {
            fresh.Stop();
        }
    }

    /// <summary>Never a loop: a fresh worker that still says its files changed (they changed again meanwhile) is shown
    /// as it says, #653's own words or answer, after one restart.</summary>
    [Theory]
    [InlineData("files_changed")]
    [InlineData("refused_files_changed")]
    public async Task A_fresh_worker_that_still_says_changed_is_shown_as_it_says_after_one_restart(string mode)
    {
        using var old = await Fake(mode);
        var fresh = new Fresh(mode);
        try
        {
            var restart = fresh.Restart();
            var sent = new Sent();
            if (mode == "files_changed")
            {
                var got = await restart.AskAsync(old, Request, sent.Ask).WaitAsync(TimeSpan.FromSeconds(60));
                // shown as it says: never "restarted to read its files as they are now" beside rows saying close Revit
                Assert.True(got.FilesChanged);
                Assert.False(got.AfterRestart);
                Assert.Equal(Verdict.NeedsReview, got.State);
            }
            else
            {
                var e = await Assert.ThrowsAsync<WorkerRefusedException>(() => restart.AskAsync(old, Request, sent.Ask).WaitAsync(TimeSpan.FromSeconds(60)));
                Assert.True(e.FilesChanged);
                Assert.StartsWith("Gordium's files changed after it started: close and reopen Revit", e.Error, StringComparison.Ordinal);
            }
            Assert.Equal(CheckerRestart.StillChanged, restart.LogFields()!["failed"]);
            Assert.Single(fresh.Calls);
            Assert.Equal(2, sent.Each.Count);
            // asked again on the same restart (a second call for the same check): never another restart
            using var again = await Fake(mode);
            if (mode == "files_changed")
                Assert.True((await restart.AskAsync(again, Request, sent.Ask)).FilesChanged);
            else
                await Assert.ThrowsAsync<WorkerRefusedException>(() => restart.AskAsync(again, Request, sent.Ask));
            Assert.Single(fresh.Calls);
            Assert.Equal(3, sent.Each.Count);
            Assert.False(again.IsStopped);
        }
        finally
        {
            fresh.Stop();
        }
    }

    /// <summary>Only Gordium's files changed restarts: a law being re-validated, one that failed, a dropped law with no
    /// state, the restart words without the field, another field value, a plain refusal and a good answer never do.</summary>
    [Theory]
    [InlineData("ok")]
    [InlineData("dropped_running")]
    [InlineData("dropped_failed")]
    [InlineData("dropped_no_state")]
    [InlineData("refused_words_only")]
    [InlineData("refused_restart_other")]
    [InlineData("refused")]
    public async Task No_other_answer_restarts_the_worker(string mode)
    {
        using var old = await Fake(mode);
        var fresh = new Fresh("ok");
        try
        {
            var restart = fresh.Restart();
            var sent = new Sent();
            try
            {
                var got = await restart.AskAsync(old, Request, sent.Ask).WaitAsync(TimeSpan.FromSeconds(60));
                Assert.False(got.AfterRestart);
                Assert.False(got.FilesChanged);
            }
            catch (WorkerRefusedException e)
            {
                Assert.StartsWith("refused", mode, StringComparison.Ordinal);
                Assert.False(e.FilesChanged);
            }
            Assert.Empty(fresh.Calls);
            Assert.Empty(fresh.MadeWith);
            Assert.Single(sent.Each);
            Assert.False(old.IsStopped);
            Assert.Null(restart.LogFields());
        }
        finally
        {
            fresh.Stop();
        }
    }

    /// <summary>No fresh worker (its start fails, or it is the old one again), or no request made again: the old answer
    /// as it was (every law it dropped needs review), the reason logged; never an error the old answer didn't have.</summary>
    [Fact]
    public async Task No_fresh_worker_or_request_leaves_the_old_answer_as_it_was()
    {
        using var old = await Fake("files_changed");
        var sent = new Sent();
        var restart = new CheckerRestart((_, _) => Task.FromException<WorkerClient>(new WorkerUnavailableException("no clone")),
                                         (_, _) => Task.FromResult<ProjectRequest?>(Request));
        var got = await restart.AskAsync(old, Request, sent.Ask).WaitAsync(TimeSpan.FromSeconds(60));
        Assert.True(got.FilesChanged);
        Assert.False(got.AfterRestart);
        Assert.Equal(Verdict.NeedsReview, got.State);
        Assert.Contains("no clone", (string)restart.LogFields()!["failed"]!, StringComparison.Ordinal);

        var same = new CheckerRestart((w, _) => Task.FromResult(w), (_, _) => Task.FromResult<ProjectRequest?>(Request));
        Assert.False((await same.AskAsync(old, Request, sent.Ask).WaitAsync(TimeSpan.FromSeconds(60))).AfterRestart);
        Assert.Equal("no fresh checker was started", same.LogFields()!["failed"]);
        Assert.Equal(2, sent.Each.Count);                                      // never asked twice of the old one

        foreach (var remade in new Func<ProjectRequest?>[] { () => null, () => throw new WorkerProtocolException("objects.left_out: no answer") })
        {
            var fresh = new Fresh("ok", remade);
            try
            {
                using var first = await Fake("files_changed");
                var mine = new Sent();
                var r = fresh.Restart();
                var answer = await r.AskAsync(first, Request, mine.Ask).WaitAsync(TimeSpan.FromSeconds(60));
                Assert.True(answer.FilesChanged);
                Assert.False(answer.AfterRestart);
                Assert.Single(mine.Each);                                      // nothing sent to the fresh worker
                Assert.Equal([fresh.Started[0]], fresh.MadeWith);
                Assert.Contains("the check's request couldn't be made again", (string)r.LogFields()!["failed"]!, StringComparison.Ordinal);
            }
            finally
            {
                fresh.Stop();
            }
        }

        using var refusing = await Fake("refused_files_changed");
        var none = new CheckerRestart((_, _) => Task.FromException<WorkerClient>(new WorkerUnavailableException("no clone")),
                                      (_, _) => Task.FromResult<ProjectRequest?>(Request));
        Assert.True((await Assert.ThrowsAsync<WorkerRefusedException>(() => none.AskAsync(refusing, Request, sent.Ask))).FilesChanged);
    }

    /// <summary>The fresh worker stopped by a third check's restart before it took the request (the files changed
    /// again): the old answer as it was, logged so, never a second restart nor an error card saying it worked.</summary>
    [Fact]
    public async Task A_fresh_worker_another_restart_stopped_too_leaves_the_old_answer_and_never_restarts_again()
    {
        using var old = await Fake("files_changed");
        using var fresh = await Fake("ok");
        var starts = 0;
        var restart = new CheckerRestart((_, _) => { starts++; return Task.FromResult(fresh); },
                                         async (w, _) => { await w.StopBetweenRequestsAsync(CheckerRestart.Why); return Remade; });
        var sent = new Sent();
        var got = await restart.AskAsync(old, Request, sent.Ask).WaitAsync(TimeSpan.FromSeconds(60));
        Assert.True(got.FilesChanged);
        Assert.False(got.AfterRestart);
        Assert.Equal(1, starts);
        Assert.Equal(CheckerRestart.StoppedToo, restart.LogFields()!["failed"]);
        Assert.Equal(2, sent.Each.Count);                                      // the old worker once, the stopped one refused

        // stopped for its own reason (closed, a cancel, a timeout): logged as that, never as another restart
        using var old2 = await Fake("files_changed");
        using var closed = await Fake("ok");
        var own = new CheckerRestart((_, _) => Task.FromResult(closed), (w, _) => { w.Dispose(); return Task.FromResult<ProjectRequest?>(Remade); });
        Assert.True((await own.AskAsync(old2, Request, new Sent().Ask).WaitAsync(TimeSpan.FromSeconds(60))).FilesChanged);
        Assert.Equal("the fresh checker was stopped (it was closed)", own.LogFields()!["failed"]);

        // its own failure answering (it died): that failure shown, and logged as the restart's, never as one that worked
        using var old3 = await Fake("files_changed");
        using var dies = await Fake("die");
        var died = new CheckerRestart((_, _) => Task.FromResult(dies), (_, _) => Task.FromResult<ProjectRequest?>(Remade));
        await Assert.ThrowsAsync<WorkerExitedException>(() => died.AskAsync(old3, Request, new Sent().Ask).WaitAsync(TimeSpan.FromSeconds(60)));
        Assert.StartsWith("the fresh checker failed: WorkerExitedException", (string)died.LogFields()!["failed"]!, StringComparison.Ordinal);
    }

    /// <summary>The request sent to the fresh worker is the one logged (its answer is shown), the first kept beside it.</summary>
    [Fact]
    public async Task The_request_made_again_is_kept_for_the_log()
    {
        using var old = await Fake("files_changed");
        var fresh = new Fresh("ok");
        try
        {
            var restart = fresh.Restart();
            Assert.Null(restart.Remade);
            Assert.True((await restart.AskAsync(old, Request, new Sent().Ask).WaitAsync(TimeSpan.FromSeconds(60))).AfterRestart);
            Assert.Same(Remade, restart.Remade);
            var logged = JsonNode.Parse(CheckerRestart.RequestJson(Remade))!.AsObject();
            Assert.Equal(["site", "facts", "interior"], logged.Select(kv => kv.Key));
            Assert.Equal("R-1b", (string?)logged["facts"]!["zone"]);
        }
        finally
        {
            fresh.Stop();
        }
        var run = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "CheckRun.cs"));
        Assert.Contains("log[\"request_before_restart\"] = first;", run, StringComparison.Ordinal);
        Assert.Contains("log[\"request\"] = CheckerRestart.RequestJson(remade);", run, StringComparison.Ordinal);
    }

    /// <summary>A Cancel while the request is made again (its left-out question waiting on the fresh worker) ends the
    /// check at once, logged as cancelled: never after the question's own time limit.</summary>
    [Fact]
    public async Task A_cancel_while_the_request_is_made_again_ends_the_check_at_once()
    {
        using var old = await Fake("files_changed");
        using var fresh = await Fake("ok");
        using var cancel = new CancellationTokenSource();
        var restart = new CheckerRestart((_, _) => Task.FromResult(fresh),
                                         (_, _) => { cancel.Cancel(); return new TaskCompletionSource<ProjectRequest?>().Task; });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            restart.AskAsync(old, Request, new Sent().Ask, cancel: cancel.Token).WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.Equal("cancelled", restart.LogFields()!["failed"]);
    }

    /// <summary>A cancel before the restart: nothing restarted (a check started after the cancel restarts for itself).</summary>
    [Fact]
    public async Task A_cancelled_check_never_restarts_the_worker()
    {
        using var old = await Fake("files_changed");
        var fresh = new Fresh("ok");
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        var restart = fresh.Restart();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => restart.AskAsync(old, Request, new Sent().Ask, cancel: cancel.Token));
        Assert.Empty(fresh.Calls);
        Assert.False(old.IsStopped);
        Assert.Null(restart.LogFields());                                  // no restart logged for it
        // cancelled while the fresh worker starts: logged as tried and cancelled, never as a restart that worked
        using var during = new CancellationTokenSource();
        var slow = new CheckerRestart((_, c) => { during.Cancel(); return Task.Delay(Timeout.Infinite, c).ContinueWith(_ => (WorkerClient)null!, TaskScheduler.Default); },
                                      (_, _) => Task.FromResult<ProjectRequest?>(Request));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => slow.AskAsync(old, Request, new Sent().Ask, cancel: during.Token));
        Assert.Equal("cancelled", slow.LogFields()!["failed"]);
        Assert.Null(slow.LogFields()!["new_worker"]);
    }

    /// <summary>Two checks on one worker (the pane's and the check by file): the one whose request waited behind the
    /// other's is refused by the old worker, stopped by the other's restart, and is asked again of the fresh worker
    /// instead of failing; the other check's request in flight gets its answer first (the stop waits for it, however
    /// long past the worker's own request limit).</summary>
    [Fact]
    public async Task A_check_waiting_on_a_worker_another_restart_stopped_is_asked_again_of_the_fresh_worker()
    {
        using var old = await Fake("slow", TimeSpan.FromSeconds(1));       // each answer 1.5 s: past its 1 s limit
        var first = old.CheckSiteAsync(Request.Site, Request.Facts, silence: TimeSpan.FromSeconds(30));
        await Task.Delay(300);                                            // the first request in flight
        var stop = old.StopBetweenRequestsAsync(CheckerRestart.Why);      // another check's restart
        var fresh = new Fresh("ok");
        try
        {
            var restart = fresh.Restart();
            var got = await restart.AskAsync(old, Request, new Sent().Ask).WaitAsync(TimeSpan.FromSeconds(60));
            Assert.Equal(Verdict.Complies, Assert.Single((await first).Items).Status);     // answered, never killed
            await stop.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.True(got.AfterRestart);
            Assert.Single(fresh.Calls);
        }
        finally
        {
            fresh.Stop();
        }
    }

    /// <summary>The same when the request in flight on the old worker then failed for its own reason (a cancel) and
    /// stopped it first: the stop a restart asked for is still known, so the waiting check is asked again of the fresh
    /// worker, never shown "checker stopped" (GOD-189 round 5: it read only why the worker stopped).</summary>
    [Fact]
    public async Task A_check_on_a_worker_a_restart_asked_to_stop_restarts_even_when_another_failure_stopped_it_first()
    {
        using var old = await Fake("hang");
        using var cancel = new CancellationTokenSource();
        var first = old.CheckSiteAsync(Request.Site, Request.Facts, cancel: cancel.Token);
        await Task.Delay(300);                                            // the first request in flight
        var stop = old.StopBetweenRequestsAsync(CheckerRestart.Why);      // another check's restart
        cancel.Cancel();                                                  // its own failure stops the worker first
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(TimeSpan.FromSeconds(30)));
        await stop.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.NotEqual(CheckerRestart.Why, old.StoppedBecause);
        var fresh = new Fresh("ok");
        try
        {
            var got = await fresh.Restart().AskAsync(old, Request, new Sent().Ask).WaitAsync(TimeSpan.FromSeconds(60));
            Assert.True(got.AfterRestart);
            Assert.Single(fresh.Calls);
        }
        finally
        {
            fresh.Stop();
        }
    }

    /// <summary>A restart takes a start under way or another running worker as it is, and launches only when there is
    /// neither: never a start superseded or another check's worker stopped (Trial.RestartAsync's choice).</summary>
    [Fact]
    public async Task A_restart_takes_another_checks_worker_or_start_and_launches_only_when_there_is_none()
    {
        using var old = await Fake("ok");
        using var other = await Fake("ok");
        Assert.Equal(RestartUse.Starting, CheckerRestart.Choose(old, starting: true, old));
        Assert.Equal(RestartUse.Starting, CheckerRestart.Choose(null, starting: true, old));
        Assert.Equal(RestartUse.Running, CheckerRestart.Choose(other, starting: false, old));
        Assert.Equal(RestartUse.Launch, CheckerRestart.Choose(old, starting: false, old));
        Assert.Equal(RestartUse.Launch, CheckerRestart.Choose(null, starting: false, old));
        using var stopped = await Fake("ok");
        stopped.Dispose();
        Assert.Equal(RestartUse.Launch, CheckerRestart.Choose(stopped, starting: false, old));
    }

    /// <summary>The pane's own path (CheckFlow.Send, as CheckRun sends): the answer that arrives is the fresh worker's,
    /// shown fresh, its step line said while the pane stays busy (Checking), and "How it was checked" says the checker
    /// was restarted.</summary>
    [Fact]
    public async Task The_panes_check_shows_the_fresh_workers_answer_and_says_the_checker_was_restarted()
    {
        using var old = await Fake("files_changed");
        var fresh = new Fresh("ok");
        try
        {
            var flow = new CheckFlow();
            var t = flow.TryStart(PanelHad.Results)!.Value;
            Assert.True(flow.ReadDone(t));
            var steps = new Steps();
            var arrived = new TaskCompletionSource<Task<CheckResult>>(TaskCreationOptions.RunContinuationsAsynchronously);
            await flow.Send(t, Task.FromResult(old), Request, (o, _) => arrived.SetResult(o), step: steps, restart: fresh.Restart())
                      .WaitAsync(TimeSpan.FromSeconds(60));
            var outcome = await arrived.Task;
            Assert.Equal(TaskStatus.RanToCompletion, outcome.Status);
            Assert.Equal(CheckStage.Checking, flow.Stage);                     // busy until Revit's thread shows it
            Assert.Equal(AnswerUse.ShowFresh, flow.Arrived(t, outcome));
            var answer = await outcome;
            Assert.True(answer.AfterRestart);
            Assert.Contains(CheckerRestart.Step, steps.Said);
            Assert.Single(fresh.Calls);
            Assert.Equal([fresh.Started[0]], fresh.MadeWith);
            var model = ResultRows.Build(answer, null, [], null);
            Assert.EndsWith(" " + CheckerRestart.Done, model.Checked, StringComparison.Ordinal);
            Assert.EndsWith(" " + CheckerRestart.Done, ResultText.Format(answer, null, [], null).Checked, StringComparison.Ordinal);
        }
        finally
        {
            fresh.Stop();
        }
    }

    [Fact]
    public void How_it_was_checked_says_the_restart_only_for_an_answer_from_a_restarted_checker()
    {
        Assert.DoesNotContain(CheckerRestart.Done, ResultText.CheckedWords(null, [], null), StringComparison.Ordinal);
        Assert.Equal(ResultText.CheckedWords(null, [], null) + " " + CheckerRestart.Done,
                     ResultText.CheckedWords(null, [], null, restarted: true));
    }

    /// <summary>The marker is the worker's own constant (rule_format/revalidation.py CHANGED), and only Python's
    /// FilesChanged refusal carries it in the answer's "restart" field (design_checker/__main__.py).</summary>
    [Fact]
    public void The_marker_is_the_workers_own()
    {
        var py = File.ReadAllText(Path.Combine(Env.Repo, "packages", "rule_format", "rule_format", "revalidation.py"));
        Assert.Contains($"CHANGED = \"{Protocol.FilesChanged}\"", py, StringComparison.Ordinal);
        var main = File.ReadAllText(Path.Combine(Env.Repo, "packages", "design_checker", "design_checker", "__main__.py"));
        Assert.Contains("{\"restart\": revalidation.CHANGED} if isinstance(e, revalidation.FilesChanged)", main, StringComparison.Ordinal);
    }

    /// <summary>The add-in's wiring (it builds only with Revit): the pane's check and the check by file each restart
    /// through Trial.RestartAsync, making the request again from their own read of the model, and log it as
    /// worker_restarted; Trial launches every worker in one place; a restart looks at the cancel under the lock, takes
    /// what CheckerRestart.Choose says, and stops the old worker between requests.</summary>
    [Fact]
    public void The_addin_restarts_through_trial_and_logs_it()
    {
        string Src(string f) => File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", f))
                                    .Replace("\r\n", "\n", StringComparison.Ordinal);
        var run = Src("CheckRun.cs");
        Assert.Contains("var restart = new CheckerRestart(Trial.RestartAsync, (fresh, cancel) => models is (var outside, var inside, var place)", run, StringComparison.Ordinal);
        Assert.Contains("CheckProjectCommand.Prepare(outside, inside, Task.FromResult(fresh), Anyway, place).Request", run, StringComparison.Ordinal);
        Assert.Contains("report, restart);", run, StringComparison.Ordinal);
        Assert.Contains("Restarted(restart, Log, Ticket);", run, StringComparison.Ordinal);
        Assert.Contains("Trial.Log(\"worker_restarted\"", run, StringComparison.Ordinal);
        // the request made again from the same read and with Setup's place as it was at that read
        var read = Src("CheckRead.cs");
        Assert.Contains("var place = SetupRun.Place;", read, StringComparison.Ordinal);
        Assert.Contains("_check.Models = (outside, inside, place);", read, StringComparison.Ordinal);
        Assert.Contains("CheckProjectCommand.Prepare(outside, inside, worker, anyway, place)", read, StringComparison.Ordinal);
        var project = Src("CheckProject.cs");
        Assert.Contains("read: (o, i, p) => models = (o, i, p)", project, StringComparison.Ordinal);
        Assert.Contains("Prepare(outside, inside, Task.FromResult(fresh), anyway, place).Request", project, StringComparison.Ordinal);
        Assert.Contains("place: place).GetAwaiter().GetResult()", project, StringComparison.Ordinal);
        Assert.DoesNotContain("place: SetupRun.Place", project, StringComparison.Ordinal);
        // the check by file reads and sends on one worker: a request never goes to a worker its read didn't ask
        var byFile = project[project.IndexOf("    internal static Ran Run(", StringComparison.Ordinal)..];
        byFile = byFile[..byFile.IndexOf("\n    }\n", StringComparison.Ordinal)];
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(byFile, @"Trial\.WorkerAsync\(\)"));
        Assert.Contains("restart.AskAsync(await worker.ConfigureAwait(false), request, Ask)", byFile, StringComparison.Ordinal);
        // a read's question on a worker another check's restart stopped: asked once of the fresh worker
        Assert.Contains("catch (WorkerStoppedException) when (client.StopAskedFor(CheckerRestart.Why))\n            {\n                var fresh = await Trial.WorkerAsync().WaitAsync(cancel).ConfigureAwait(false);", project, StringComparison.Ordinal);
        Assert.Contains("return Answered(Asked(client, lot, objects, buildings, definitions, cancel), asked);", project, StringComparison.Ordinal);
        Assert.Contains("CheckRun.Restarted(restart, log, null);", project, StringComparison.Ordinal);
        var trial = Src("Trial.cs");
        var restartAsync = trial[trial.IndexOf("    internal static Task<WorkerClient> RestartAsync(", StringComparison.Ordinal)..];
        restartAsync = restartAsync[..restartAsync.IndexOf("\n    }\n", StringComparison.Ordinal)];
        Assert.True(restartAsync.IndexOf("lock (WorkerLock)", StringComparison.Ordinal) <
                    restartAsync.IndexOf("cancel.ThrowIfCancellationRequested();", StringComparison.Ordinal));
        Assert.Contains("switch (CheckerRestart.Choose(App.Worker, _starting is { IsCompleted: false }, old))", restartAsync, StringComparison.Ordinal);
        Assert.Contains("_ = old.StopBetweenRequestsAsync(CheckerRestart.Why);", restartAsync, StringComparison.Ordinal);
        // launched (its clone found) before the old worker is stopped: a missing clone leaves the old worker serving
        Assert.True(restartAsync.IndexOf("var launched = Launch();", StringComparison.Ordinal) is var l && l > 0 &&
                    l < restartAsync.IndexOf("_ = old.StopBetweenRequestsAsync(", StringComparison.Ordinal));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(trial, @"WorkerClient\.StartAsync\("));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(trial, @"return Launch\(\);"));
        // the worker's options (its clone and Python found) made before the launch's task: a missing one keeps the old worker
        Assert.Contains("var options = Options(Clone());", trial, StringComparison.Ordinal);
        Assert.Contains("WorkerClient.StartAsync(options)", trial, StringComparison.Ordinal);
        // a restart logged even when Revit refuses to show the answer
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(run, @"Restarted\(restart, Log, Ticket\);").Count);
        // a fresh worker is told apart from the old one by itself, never by a process id Windows may give again
        var flow = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Reading", "CheckFlow.cs"));
        Assert.DoesNotContain("ProcessId == oldId", flow, StringComparison.Ordinal);
    }
}
