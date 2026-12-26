using System.Diagnostics;
using System.Text.Json.Nodes;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>PR 8, a check that doesn't freeze Revit: every decision of one check (CheckFlow: idle, reading, checking,
/// then done, cancelled or failed; an answer fresh only for the model it read; Cancel back to what was there; one
/// check at a time; a crash or timeout the error state), its words (CheckWords), the panel's button and line
/// (CheckAgainState), the time Revit's thread was blocked (UiThreadTime), and the add-in's wiring of each (source
/// text: it builds only with Revit). The send and wait run against the stand-in worker (a crash, a hang) and the
/// real one.</summary>
public sealed class CheckFlowTests(RealWorker real) : IClassFixture<RealWorker>
{
    private static readonly ProjectRequest Request = new(
        JsonNode.Parse("""{"schema": "gordium.site/1"}""")!.AsObject(), JsonNode.Parse("""{"zone": "R-1b"}""")!.AsObject(), new JsonObject());

    private static Task<CheckResult> Answer() => Task.FromResult<CheckResult>(null!);           // an answer came back
    private static Task<CheckResult> Crash() => Task.FromException<CheckResult>(new WorkerExitedException("check_site", 3, ""));

    // ---- the stages ----------------------------------------------------------------------------------------

    [Fact]
    public void A_check_goes_idle_reading_checking_done_and_its_answer_is_fresh()
    {
        var flow = new CheckFlow();
        Assert.Equal(CheckStage.Idle, flow.Stage);
        Assert.False(flow.Running);
        var t = flow.TryStart(PanelHad.Nothing)!.Value;
        Assert.Equal(CheckStage.Reading, flow.Stage);
        Assert.True(flow.Running);
        Assert.True(flow.IsCurrent(t));
        Assert.True(flow.ReadDone(t));
        Assert.Equal(CheckStage.Checking, flow.Stage);
        Assert.False(flow.Token(t).IsCancellationRequested);
        Assert.Equal(AnswerUse.ShowFresh, flow.Arrived(t, Answer()));
        Assert.Equal(CheckStage.Done, flow.Stage);
        Assert.False(flow.Running);
        Assert.False(flow.IsCurrent(t));
        Assert.Equal(AnswerUse.Ignore, flow.Arrived(t, Answer()));             // answered once: never shown twice
    }

    [Fact]
    public void Nothing_sent_is_done_from_reading()
    {
        var flow = new CheckFlow();
        var t = flow.TryStart(PanelHad.Nothing)!.Value;
        Assert.True(flow.NothingSent(t));
        Assert.Equal(CheckStage.Done, flow.Stage);
        Assert.False(flow.NothingSent(t));
        Assert.False(flow.ReadDone(t));                                        // done: nothing is sent after it
    }

    // ---- staleness: an answer is fresh only for the model it read -------------------------------------------

    /// <summary>An edit committed after the read and before the answer leaves the new answer stale.</summary>
    [Fact]
    public void An_edit_between_the_read_and_the_answer_makes_the_answer_stale()
    {
        var flow = new CheckFlow();
        var t = flow.TryStart(PanelHad.Results)!.Value;
        flow.Edited();                                                         // during the read (its own drafts): read
        Assert.True(flow.ReadDone(t));
        flow.Edited();                                                         // the architect, while the checker works
        Assert.Equal(AnswerUse.ShowStale, flow.Arrived(t, Answer()));
        Assert.Equal(CheckStage.Done, flow.Stage);
    }

    [Fact]
    public void An_edit_before_the_read_ends_is_in_the_read_and_the_next_check_starts_fresh()
    {
        var flow = new CheckFlow();
        var t = flow.TryStart(PanelHad.Nothing)!.Value;
        flow.Edited();
        flow.Edited();
        Assert.True(flow.ReadDone(t));
        Assert.Equal(AnswerUse.ShowFresh, flow.Arrived(t, Answer()));
        flow.Edited();                                                         // after the answer: the panel's own stale
        var u = flow.TryStart(PanelHad.Results)!.Value;
        Assert.True(flow.ReadDone(u));                                         // read after that edit: it is in the read
        Assert.Equal(AnswerUse.ShowFresh, flow.Arrived(u, Answer()));
    }

    /// <summary>GOD-6: the request is made off Revit's thread after the model is copied; an edit made then is after
    /// the read (the answer stale), one before the copy ended is in it; a second copy (after a street pick) keeps its
    /// own count; the next check counts afresh.</summary>
    [Fact]
    public void An_edit_after_the_copy_of_the_model_but_before_the_send_makes_the_answer_stale()
    {
        var flow = new CheckFlow();
        var t = flow.TryStart(PanelHad.Nothing)!.Value;
        flow.Edited();                                                         // before the copy ended: in the read
        Assert.Equal(1, flow.Edits);
        Assert.True(flow.Copied(t));
        flow.Edited();                                                         // while the request is made off Revit's thread
        Assert.True(flow.ReadDone(t));
        Assert.Equal(AnswerUse.ShowStale, flow.Arrived(t, Answer()));

        var u = flow.TryStart(PanelHad.Results)!.Value;
        Assert.True(flow.Copied(u));
        flow.Edited();                                                         // the street pick's own edge... then read again
        Assert.True(flow.Copied(u));                                           // the second copy keeps its own count
        Assert.True(flow.ReadDone(u));
        Assert.Equal(AnswerUse.ShowFresh, flow.Arrived(u, Answer()));

        var v = flow.TryStart(PanelHad.Results)!.Value;                       // no copy kept: ReadDone keeps the count
        flow.Edited();
        Assert.True(flow.ReadDone(v));
        Assert.Equal(AnswerUse.ShowFresh, flow.Arrived(v, Answer()));
        Assert.False(flow.Copied(v));                                          // not reading: nothing kept
    }

    [Fact]
    public void Edits_from_many_threads_are_all_counted()
    {
        var flow = new CheckFlow();
        var t = flow.TryStart(PanelHad.Nothing)!.Value;
        Assert.True(flow.ReadDone(t));
        Parallel.For(0, 1000, _ => flow.Edited());
        Assert.Equal(AnswerUse.ShowStale, flow.Arrived(t, Answer()));
    }

    // ---- cancel ----------------------------------------------------------------------------------------------

    /// <summary>Cancel leaves the previous results stale, never shown as the new ones: the flow says the panel goes
    /// back to its earlier results, the wait's token is cancelled (the worker stopped), and the cancelled check's
    /// answer, or its stopped worker's error, is ignored.</summary>
    [Fact]
    public void Cancel_goes_back_to_the_earlier_results_and_its_answer_is_never_shown()
    {
        var flow = new CheckFlow();
        var t = flow.TryStart(PanelHad.Results)!.Value;
        Assert.True(flow.ReadDone(t));
        var token = flow.Token(t);
        Assert.Equal(PanelHad.Results, flow.Cancel());
        Assert.True(token.IsCancellationRequested);
        Assert.Equal(CheckStage.Cancelled, flow.Stage);
        Assert.False(flow.Running);
        Assert.Equal(AnswerUse.Ignore, flow.Arrived(t, Answer()));             // the worker answered just before: dropped
        Assert.Equal(AnswerUse.Ignore, flow.Arrived(t, Crash()));              // its stopped worker: not an error to show
        Assert.Equal(AnswerUse.Ignore, flow.Arrived(t, Task.FromCanceled<CheckResult>(token)));
        Assert.Equal(CheckStage.Cancelled, flow.Stage);
        Assert.Null(flow.Cancel());                                            // nothing running
    }

    [Theory]
    [InlineData(PanelHad.Nothing)]
    [InlineData(PanelHad.Missing)]
    [InlineData(PanelHad.Error)]
    [InlineData(PanelHad.Results)]
    public void Cancel_goes_back_to_what_the_panel_had_while_reading_or_checking(PanelHad had)
    {
        var flow = new CheckFlow();
        flow.TryStart(had);
        Assert.Equal(had, flow.Cancel());                                      // reading (before the read, or in a pick)
        var t = flow.TryStart(had)!.Value;
        Assert.True(flow.ReadDone(t));
        Assert.Equal(had, flow.Cancel());                                      // checking
    }

    [Fact]
    public void A_check_cancelled_while_reading_sends_nothing()
    {
        var flow = new CheckFlow();
        var t = flow.TryStart(PanelHad.Nothing)!.Value;
        flow.Cancel();
        Assert.False(flow.IsCurrent(t));                                       // the read action: not begun
        Assert.False(flow.ReadDone(t));                                        // the request: never sent
        Assert.True(flow.Token(t).IsCancellationRequested);
        Assert.False(flow.NothingSent(t));                                     // nor its "fill these in" shown
        Assert.False(flow.Fail(t));                                            // nor its read's error
    }

    [Theory]
    [InlineData(false, false, false, PanelHad.Nothing)]
    [InlineData(false, false, true, PanelHad.Error)]
    [InlineData(true, false, false, PanelHad.Missing)]
    [InlineData(true, true, false, PanelHad.Results)]
    public void What_the_panel_had(bool shown, bool rows, bool failed, PanelHad had) =>
        Assert.Equal(had, CheckFlow.Had(shown, rows, failed));

    // ---- one check at a time ---------------------------------------------------------------------------------

    /// <summary>A second Check while one runs is refused (the panel's button is Cancel meanwhile): the running check
    /// goes on untouched; once it ends, a new one starts, and an earlier check's late answer is never the new one's.</summary>
    [Fact]
    public void A_second_check_while_one_runs_is_refused_and_a_late_answer_is_never_the_new_checks()
    {
        var flow = new CheckFlow();
        var t = flow.TryStart(PanelHad.Nothing)!.Value;
        Assert.Null(flow.TryStart(PanelHad.Results));                          // reading
        Assert.True(flow.ReadDone(t));
        Assert.Null(flow.TryStart(PanelHad.Results));                          // checking
        Assert.True(flow.IsCurrent(t));
        Assert.False(flow.Token(t).IsCancellationRequested);
        flow.Cancel();
        var u = flow.TryStart(PanelHad.Results)!.Value;                        // after Cancel: a new check
        Assert.NotEqual(t, u);
        Assert.Equal(AnswerUse.Ignore, flow.Arrived(t, Answer()));             // the first's answer, late
        Assert.Equal(CheckStage.Reading, flow.Stage);                          // the new one untouched
        Assert.False(flow.ReadDone(t));
        Assert.True(flow.ReadDone(u));
        Assert.False(flow.Fail(t));
        Assert.Equal(AnswerUse.ShowFresh, flow.Arrived(u, Answer()));
    }

    // ---- failures: the error state, never a partial pass ---------------------------------------------------------

    [Fact]
    public void A_crash_or_a_timeout_is_the_error_state_and_never_an_answer()
    {
        foreach (var outcome in new[]
                 {
                     Crash(), Task.FromException<CheckResult>(new WorkerTimeoutException("check_site took longer than 60 s")),
                     Task.FromException<CheckResult>(new WorkerProtocolException("check_site's answer had no state")),
                 })
        {
            var flow = new CheckFlow();
            var t = flow.TryStart(PanelHad.Results)!.Value;
            Assert.True(flow.ReadDone(t));
            Assert.Equal(AnswerUse.ShowError, flow.Arrived(t, outcome));
            Assert.Equal(CheckStage.Failed, flow.Stage);
            Assert.Equal(AnswerUse.Ignore, flow.Arrived(t, Answer()));         // nothing of it shown afterwards
            Assert.Null(flow.Cancel());
        }
    }

    [Fact]
    public void A_read_that_throws_is_the_error_state()
    {
        var flow = new CheckFlow();
        var t = flow.TryStart(PanelHad.Results)!.Value;
        Assert.True(flow.Fail(t));
        Assert.Equal(CheckStage.Failed, flow.Stage);
        Assert.False(flow.ReadDone(t));
        Assert.NotNull(flow.TryStart(PanelHad.Error));                         // Check again works after it
    }

    // ---- the send and wait, off the caller's thread ------------------------------------------------------------

    private static string FakeWorker =>
        Path.Combine(Env.Repo, "apps", "revit_addin", "tests", "Gordium.Worker.Tests", "fake_worker.py");

    private static Task<WorkerClient> Fake(string mode, TimeSpan? timeout = null, string? record = null) =>
        WorkerClient.StartAsync(new WorkerOptions
    {
        PythonPath = Env.Python, WorkingDirectory = Env.Repo,
        Arguments = record is null ? [FakeWorker, mode] : [FakeWorker, mode, record],   // record: each line it read
        StartTimeout = TimeSpan.FromSeconds(30), RequestTimeout = timeout ?? TimeSpan.FromSeconds(30),
        Environment = new Dictionary<string, string> { ["GORDIUM_FAKE_PROTOCOL"] = "1.2" },   // a check with an interior
    });

    private static (Task Sent, TaskCompletionSource<(Task<CheckResult> Outcome, double Seconds)> Arrived) Send(
        CheckFlow flow, long ticket, Task<WorkerClient> worker)
    {
        var arrived = new TaskCompletionSource<(Task<CheckResult>, double)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sent = flow.Send(ticket, worker, Request, (outcome, seconds) => arrived.SetResult((outcome, seconds)));
        return (sent, arrived);
    }

    /// <summary>The caller (Revit's thread) never waits: Send returns while the worker hangs, and Cancel stops the
    /// worker and the check's outcome is ignored. Shown by what happened, not by a clock: Send returned to the test
    /// with no answer come (the stand-in worker never answers, so a Send that waited for it would never return),
    /// and the cancel comes only once the worker holds the request (its record file has the check's line). A cancel before that sends nothing and
    /// keeps the worker (the next test), so cancelling after a fixed 300 ms raced a slow machine (CI, PR #177:
    /// the request hadn't reached the worker yet, so it was rightly not stopped).</summary>
    [Fact]
    public async Task Send_returns_at_once_and_cancel_stops_the_hung_worker_and_is_ignored()
    {
        var record = Path.Combine(Path.GetTempPath(), $"gordium_send_{Guid.NewGuid():N}.jsonl");
        try
        {
            using var worker = await Fake("hang", record: record);
            var flow = new CheckFlow();
            var t = flow.TryStart(PanelHad.Results)!.Value;
            Assert.True(flow.ReadDone(t));
            var (sent, arrived) = Send(flow, t, Task.FromResult(worker));
            Assert.False(arrived.Task.IsCompleted);                            // Send returned with no answer yet
            await Received(record, "check_site");                              // the worker holds the request...
            Assert.False(arrived.Task.IsCompleted);                            // ...and hangs on it: no answer
            Assert.False(sent.IsCompleted);
            Assert.Equal(PanelHad.Results, flow.Cancel());
            var (outcome, _) = await arrived.Task.WaitAsync(TimeSpan.FromSeconds(20));
            await sent.WaitAsync(TimeSpan.FromSeconds(20));
            Assert.NotEqual(TaskStatus.RanToCompletion, outcome.Status);
            Assert.True(worker.IsStopped);                                     // the request killed, not left running
            Assert.Equal(AnswerUse.Ignore, flow.Arrived(t, outcome));
        }
        finally
        {
            try
            {
                File.Delete(record);
            }
            catch (IOException)
            {
                // the stopped worker's handle not let go yet: a temp file, left for the system to clear
            }
        }
    }

    /// <summary>Waits until the stand-in worker has read a request naming <paramref name="command"/> (its record
    /// file holds each line it reads, written as it reads it). The bound is only so a broken worker fails the test
    /// instead of hanging it: 60 s, far past any slow machine's start of a Python process and one pipe write.</summary>
    private static async Task Received(string record, string command)
    {
        var clock = Stopwatch.StartNew();
        while (!Holds(record, $"\"cmd\": \"{command}\"") && !Holds(record, $"\"cmd\":\"{command}\""))
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(60), $"the worker never read a {command} request");
            await Task.Delay(20);
        }
    }

    private static bool Holds(string path, string text)
    {
        try
        {
            using var read = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return new StreamReader(read).ReadToEnd().Contains(text, StringComparison.Ordinal);
        }
        catch (IOException)
        {
            return false;                                                      // not made yet, or being written
        }
    }

    [Fact]
    public async Task A_worker_that_dies_before_answering_is_the_error_state()
    {
        using var worker = await Fake("die");
        var flow = new CheckFlow();
        var t = flow.TryStart(PanelHad.Results)!.Value;
        Assert.True(flow.ReadDone(t));
        var (_, arrived) = Send(flow, t, Task.FromResult(worker));
        var (outcome, _) = await arrived.Task.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(outcome.Exception!.GetBaseException() is WorkerExitedException, outcome.Exception!.GetBaseException().ToString());
        Assert.Equal(AnswerUse.ShowError, flow.Arrived(t, outcome));
    }

    [Fact]
    public async Task A_worker_that_hangs_past_its_limit_is_the_error_state()
    {
        using var worker = await Fake("hang", TimeSpan.FromSeconds(2));
        var flow = new CheckFlow();
        var t = flow.TryStart(PanelHad.Nothing)!.Value;
        Assert.True(flow.ReadDone(t));
        var (_, arrived) = Send(flow, t, Task.FromResult(worker));
        var (outcome, seconds) = await arrived.Task.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(outcome.Exception!.GetBaseException() is WorkerTimeoutException, outcome.Exception!.GetBaseException().ToString());
        Assert.True(seconds >= 1.5, $"waited {seconds} s");
        Assert.Equal(AnswerUse.ShowError, flow.Arrived(t, outcome));
    }

    [Fact]
    public async Task A_worker_that_fails_to_start_is_the_error_state()
    {
        var flow = new CheckFlow();
        var t = flow.TryStart(PanelHad.Nothing)!.Value;
        Assert.True(flow.ReadDone(t));
        var (_, arrived) = Send(flow, t, Task.FromException<WorkerClient>(new InvalidOperationException("no clone")));
        var (outcome, _) = await arrived.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(AnswerUse.ShowError, flow.Arrived(t, outcome));
    }

    /// <summary>The real worker: the box house checked off the caller's thread is shown fresh; the same answer with an
    /// edit committed after the read and before it is handled is shown stale.</summary>
    [Fact]
    public async Task The_real_workers_answer_is_fresh_and_stale_after_an_edit_made_while_it_worked()
    {
        var client = await real.RunningAsync();
        var house = FakeHouse.Draw("1_ranch_compliant");
        var scene = SceneDrawing.Named("01_box_house");
        var outside = scene.Model(scene.Steps[0]) with { Phases = house.Model().Phases };
        foreach (var (m, v) in new (MarkDefinition, MarkValue)[]
                 {
                     (Marks.Zone, new(true, Text: "R-1b")), (Marks.Use, new(true, Text: "one_family_detached")),
                     (Marks.LotSurveyed, new(true, 1)), (Marks.CornerLot, new(true, 0)),
                 })
            house.ProjectMarks[m.Guid] = v;
        var c = outside.LotLines[0].Curves.Single(c => Math.Abs(c.Start.Y - c.End.Y) < 1e-9 && Math.Min(c.Start.Y, c.End.Y) < 1);
        house.ProjectMarks[Marks.StreetEdge.Guid] = new(true, Text: StreetEdges.Format([(c.Start, c.End)]));
        var prepared = await ProjectCheck.PrepareAsync(outside, house.Model(), new WorkerLeftOut(client));
        Assert.NotNull(prepared.Request);

        foreach (var edit in new[] { false, true })
        {
            var flow = new CheckFlow();
            var t = flow.TryStart(PanelHad.Nothing)!.Value;
            Assert.True(flow.ReadDone(t));
            var arrived = new TaskCompletionSource<Task<CheckResult>>(TaskCreationOptions.RunContinuationsAsynchronously);
            await flow.Send(t, Task.FromResult(client), prepared.Request!, (o, _) => arrived.SetResult(o)).WaitAsync(TimeSpan.FromSeconds(60));
            var outcome = await arrived.Task;
            Assert.Equal(TaskStatus.RanToCompletion, outcome.Status);
            if (edit)
                flow.Edited();                                                 // committed before Revit's thread shows it
            Assert.Equal(edit ? AnswerUse.ShowStale : AnswerUse.ShowFresh, flow.Arrived(t, outcome));
        }
    }

    /// <summary>Review round 1 (P3): a Cancel clicked during the read is handled before the send (which waits behind
    /// Revit's queued input): with the check's token already cancelled, nothing reaches the worker and it keeps
    /// running (it isn't killed and restarted), and the outcome is ignored.</summary>
    [Fact]
    public async Task A_cancel_before_the_send_sends_nothing_and_keeps_the_worker()
    {
        using var worker = await Fake("hang");
        var flow = new CheckFlow();
        var t = flow.TryStart(PanelHad.Results)!.Value;
        Assert.True(flow.ReadDone(t));                                         // the read ended: its edits counted
        Assert.Equal(PanelHad.Results, flow.Cancel());                          // the click queued during the read
        Assert.False(flow.IsCurrent(t));                                       // CheckRun.Send: nothing sent
        var (_, arrived) = Send(flow, t, Task.FromResult(worker));             // even if it were sent: token cancelled
        var (outcome, _) = await arrived.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(TaskStatus.Canceled, outcome.Status);
        Assert.False(worker.IsStopped);                                        // never asked anything, never killed
        Assert.Equal(AnswerUse.Ignore, flow.Arrived(t, outcome));
    }

    /// <summary>Review round 1 (P3): Cancel's words are what was restored, never "the results below" with none
    /// below (the earlier project closed during the check, say).</summary>
    [Theory]
    [InlineData(PanelHad.Results, PanelHad.Results, PanelHad.Results)]
    [InlineData(PanelHad.Results, PanelHad.Nothing, PanelHad.Nothing)]
    [InlineData(PanelHad.Results, PanelHad.Error, PanelHad.Error)]
    [InlineData(PanelHad.Missing, PanelHad.Missing, PanelHad.Missing)]
    [InlineData(PanelHad.Missing, PanelHad.Error, PanelHad.Error)]
    [InlineData(PanelHad.Error, PanelHad.Nothing, PanelHad.Error)]
    [InlineData(PanelHad.Nothing, PanelHad.Nothing, PanelHad.Nothing)]
    public void Cancel_says_what_was_restored(PanelHad had, PanelHad now, PanelHad restored)
    {
        Assert.Equal(restored, CheckFlow.Restored(had, now));
        if (restored != PanelHad.Results)
            Assert.DoesNotContain("results below", CheckWords.Cancelled(restored), StringComparison.Ordinal);
    }

    /// <summary>Review round 1 (P2): the street edge is never picked in a project that isn't the one being checked
    /// (the architect switched projects after clicking Check): not asked, and the panel says to switch.</summary>
    [Fact]
    public void The_street_edge_is_never_picked_in_another_project()
    {
        var h = FakeHouse.Draw("5_basement_window_well");
        foreach (var m in new[] { Marks.StreetEdge })
            h.ProjectMarks.Remove(m.Guid);
        h.ProjectMarks[Marks.Zone.Guid] = new(true, Text: "R-1b");
        h.ProjectMarks[Marks.Use.Guid] = new(true, Text: "one_family_detached");
        h.ProjectMarks[Marks.LotSurveyed.Guid] = new(true, 1);
        var read = ProjectFacts.Read(h.Model());
        Assert.Equal([ProjectFacts.StreetNotSet], read.Missing);
        Assert.Equal(StreetAsk.Pick, StreetEdges.Ask(read, needed: true, viewShowsPropertyLine: true, active: true));
        foreach (var view in new[] { true, false })
            Assert.Equal(StreetAsk.NotActive, StreetEdges.Ask(read, needed: true, viewShowsPropertyLine: view, active: false));
        Assert.Equal([StreetEdges.SwitchToIt], StreetEdges.MissingAsShown(read.Missing, StreetAsk.NotActive));
        Assert.Contains("switch to it", StreetEdges.SwitchToIt, StringComparison.Ordinal);
        // the add-in: every pick behind the guard, the view read only in the active project
        var check = Addin("CheckProject.cs");
        var readAndSend = Between(check, "    internal static void ReadAndSend(", "\n    }\n");
        // (GOD-6: the second ask, after the read, is AfterRead's: the read now ends off Revit's thread)
        var afterRead = Between(check, "    internal static void AfterRead(", "\n    }\n");
        foreach (var part in new[] { readAndSend, afterRead })
            Assert.Contains("bool Active() => ui.ActiveUIDocument?.Document.Equals(doc) == true;", part, StringComparison.Ordinal);
        Assert.Contains("var view = Active() && ShowsPropertyLine(ui.ActiveUIDocument!);", readAndSend, StringComparison.Ordinal);
        // each pick behind the guard (UI polish PR 5: both written one way, so a pick that wrote is known: CheckRun.Wrote)
        var both = readAndSend + afterRead;
        Assert.Equal(2, both.Split("if (ask == StreetAsk.Pick && Active() && check.Clock.Architect(\"street_pick\", () => PickStreet(").Length - 1);
        Assert.Equal(2, both.Split("PickStreet(").Length - 1);
        Assert.Equal(2, both.Split(", Active());").Length - 1);            // both asks told whether it is active
    }

    /// <summary>Review round 1 (P3): every worker start and stop goes through Trial's lock; no other file sets the
    /// session's worker (a check's background start and the box house's own could make two, one left running).</summary>
    [Fact]
    public void Only_trial_sets_the_sessions_worker()
    {
        var dir = Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin");
        foreach (var file in Directory.GetFiles(dir, "*.cs"))
        {
            var text = File.ReadAllText(file);
            var name = Path.GetFileName(file);
            var sets = System.Text.RegularExpressions.Regex.Matches(text, @"App\.Worker\s*=(?!=)").Count;
            Assert.True(name == "Trial.cs" || sets == 0, $"{name} sets App.Worker");
            Assert.DoesNotContain("WorkerClient.StartAsync(", name == "Trial.cs" ? "" : text, StringComparison.Ordinal);
        }
        // each of Trial's two worker methods keeps its own doc comment (review round 2)
        var t = File.ReadAllText(Path.Combine(dir, "Trial.cs")).Replace("\r\n", "\n");
        var beforeStart = t[..t.IndexOf("    internal static Task<WorkerClient> WorkerAsync()", StringComparison.Ordinal)].TrimEnd();
        Assert.EndsWith("trial tool's never make two.</summary>", beforeStart);
        var beforeStop = t[..t.IndexOf("    internal static WorkerClient? StopWorker()", StringComparison.Ordinal)].TrimEnd();
        var lastLines = beforeStop[(beforeStop.LastIndexOf(";", StringComparison.Ordinal) + 1)..];
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(lastLines, "<summary>"));
        var app = File.ReadAllText(Path.Combine(dir, "App.cs"));
        Assert.DoesNotContain("Worker = null", app, StringComparison.Ordinal);
        Assert.Contains("var worker = Trial.StopWorker();", app, StringComparison.Ordinal);
        var trial = File.ReadAllText(Path.Combine(dir, "Trial.cs"));
        Assert.Equal(4, System.Text.RegularExpressions.Regex.Matches(trial, @"App\.Worker\s*=(?!=)").Count);   // GOD-189: RestartAsync, Launch
        Assert.Equal(4, System.Text.RegularExpressions.Regex.Matches(trial, @"lock \(WorkerLock\)").Count);
    }

    // ---- the words, the button, the stale notice ----------------------------------------------------------------

    /// <summary>The header button says "Check" until a check's results were shown, then "Check again" (2026-12-02:
    /// "Check again" before any check read as if one had run); a running check keeps Cancel.</summary>
    [Fact]
    public void The_header_button_says_check_until_a_checks_results_were_shown()
    {
        Assert.Equal("Check", CheckWords.Idle(everShownResults: false));
        Assert.Equal("Check again", CheckWords.Idle(everShownResults: true));
        var view = Addin("ResultsView.cs");
        Assert.Contains("_again = new C.Button { Content = CheckWords.Check,", view, StringComparison.Ordinal);
        Assert.Contains("HeaderButton();                                         // \"Check\" until a check's results were shown, then \"Check again\" (out of date: the banner's)", view, StringComparison.Ordinal);
        Assert.Contains("if (!_checkAgainState.IsRunning)                        // a check running keeps Cancel; a click waiting, \"Checking…\"\n            HeaderButton();", view, StringComparison.Ordinal);
        Assert.Contains("_again.Content = _checkAgainState.Button(_everShown);", Between(view, "    private void HeaderButton()", "\n    }\n"), StringComparison.Ordinal);
        Assert.DoesNotContain("_again.Content = CheckWords.CheckAgain;", view, StringComparison.Ordinal);
    }

    // ---- GOD-12 item 1: Check again says it was clicked, and what the check came to ------------------------------

    /// <summary>The button says "Checking…" from the click until Revit takes it (it kept saying "Check again", so a
    /// click looked like nothing), Cancel while the check runs, then Check again.</summary>
    [Fact]
    public void The_button_says_checking_at_once_on_a_click_then_cancel_then_check_again()
    {
        var state = new CheckAgainState();
        Assert.Equal("Check again", state.Button(everShownResults: true));
        Assert.Equal("Check", state.Button(everShownResults: false));
        state.Start();                                                         // the click, queued for Revit
        Assert.Equal("Checking…", state.Button(everShownResults: true));
        Assert.Equal(CheckWords.Waiting, state.Button(everShownResults: false));
        state.Running(CheckWords.Reading);
        Assert.Equal("Cancel", state.Button(everShownResults: true));
        state.Stop(CheckWords.Reading);
        Assert.Equal("Check again", state.Button(everShownResults: true));
        // the view: the click sets the words at once, and every redraw while the click waits keeps them
        var view = Addin("ResultsView.cs");
        var busy = Between(view, "    internal void Busy(bool busy)", "\n    }\n");
        Assert.Contains("HeaderButton();", busy, StringComparison.Ordinal);
    }

    /// <summary>The redesign's "Check again / what changed" (Ben approved 2026-12-19): out of date, the button is "Check
    /// again" (never "Update"), the one button of one banner pinned under the header, the header's own hidden meanwhile;
    /// a click waiting or a check running still says "Checking…" or Cancel in the header, the banner gone; a screen
    /// reader hears why on the banner's button.</summary>
    [Fact]
    public void Out_of_date_results_show_one_banner_with_one_check_again_button_never_update()
    {
        // review round 1 of PR 3: a line a redraw held while the progress card blanked the line is said when it ends
        var held = new CheckAgainState();
        held.Running(CheckWords.Reading);
        held.Status("Added 3 Gordium marks to this project.");
        Assert.Equal("Added 3 Gordium marks to this project.", held.Stop(""));
        // the header's button shown again once nothing out of date is held, and on Project details' other pages
        var source = Addin("ResultsView.cs");
        Assert.Contains("else if (_hiddenForStale)\n            _again.Visibility = W.Visibility.Visible;", Between(source, "    private void HeaderButton()", "\n    }\n"), StringComparison.Ordinal);
        var summary = Between(source, "    private void SummaryHeader()", "\n    }\n");
        Assert.Contains(": PaneWords.HeaderCheckAgain(PaneShows.Setup, _everShown) ? W.Visibility.Visible : W.Visibility.Collapsed;", summary, StringComparison.Ordinal);
        var state = new CheckAgainState();
        Assert.Equal("Check again", state.Button(everShownResults: true));
        Assert.Equal("Check", state.Button(everShownResults: false));
        state.Start();
        Assert.Equal("Checking…", state.Button(everShownResults: true));
        state.Running(CheckWords.Reading);
        Assert.Equal("Cancel", state.Button(everShownResults: true));
        var at = new DateTime(2026, 12, 16, 14, 32, 0);
        Assert.Equal("Check again: the model changed after the 14:32 check", CheckWords.StaleName(StaleReason.ModelChanged, at));
        Assert.Equal("Check again: these are from the 14:32 check, before the check you cancelled", CheckWords.StaleName(StaleReason.Cancelled, at));
        Assert.Equal("Model changed after 14:32: these results may not hold", PaneWords.StaleStrip(StaleReason.ModelChanged, at));
        Assert.Equal("Results from 14:32, before the check you cancelled: they may not hold", PaneWords.StaleStrip(StaleReason.Cancelled, at));
        // no word "Update" left for the button anywhere in the pane's code
        foreach (var file in new[] { "ResultsView.cs", "DetailView.cs", "SetupView.cs" })
        {
            Assert.DoesNotContain("CheckWords.Update", Addin(file), StringComparison.Ordinal);
            Assert.DoesNotContain("\"Start check\"", Addin(file), StringComparison.Ordinal);
        }
        var view = Addin("ResultsView.cs");
        var button = Between(view, "    private void HeaderButton()", "\n    }\n");
        Assert.Contains("var stale = _content is { Model.Stale: not null };", button, StringComparison.Ordinal);
        Assert.Contains("_again.Visibility = _checkAgainState.Busy ? W.Visibility.Visible : W.Visibility.Collapsed;", button, StringComparison.Ordinal);
        Assert.Contains("StaleStrip();", button, StringComparison.Ordinal);
        Assert.Contains("head.Children.Add(_staleStrip);", view, StringComparison.Ordinal);
        Assert.Contains("_staleAgain = CauseCardsView.Primary(CheckWords.CheckAgain, () => _checkAgain());", view, StringComparison.Ordinal);
        var strip = Between(view, "    private void StaleStrip()", "\n    }\n");
        Assert.Contains("if (_content is { Model: { Stale: not null } m } c && !_checkAgainState.IsRunning)", strip, StringComparison.Ordinal);
        Assert.Contains("_staleAgain.Visibility = _checkAgainState.Busy ? W.Visibility.Collapsed : W.Visibility.Visible;", strip, StringComparison.Ordinal);
        Assert.Contains("_staleWords.Text = PaneWords.StaleStrip(why, c.When);", strip, StringComparison.Ordinal);
        Assert.Contains("W.Automation.AutomationProperties.SetName(_staleAgain, CheckWords.StaleName(why, c.When));", strip, StringComparison.Ordinal);
        var show = Between(view, "    internal void Show(PanelContent content)", "\n    }\n");
        Assert.Contains("StaleStrip();", show, StringComparison.Ordinal);
        foreach (var other in new[] { "    internal void Failed(CheckFailure? failure)", "    internal void ShowSetup(" })
            Assert.Contains("StaleStrip();", Between(view, other, "\n    }\n"), StringComparison.Ordinal);
    }

    /// <summary>When a check ends, the line under the header says it ended and what changed ("Check done · no result
    /// changed", "Check done · 3 rules changed · 1 rule left the check"), by rule with the rules gone apart, the
    /// very count of What changed's heading; never "nothing changed" (facts changed are not results) and never "no
    /// result changed" for an answer not compared. Never the time, which the header's line above says (the Revit
    /// spot-check of GOD-12); and when no verdict changed, how many results say something new.</summary>
    [Fact]
    public void The_line_under_the_header_says_the_check_ended_and_what_changed()
    {
        var at = new DateTime(2026, 12, 16, 14, 32, 0);
        ResultRow Row(string id, Verdict v, string words, string? figures = null) =>
            new(id, id, v, words, Tone.Neutral, figures, null, null, "325-8", [], []);
        ResultModel Model(params ResultRow[] rows) =>
            new(Verdict.NeedsReview, "Needs review", "c", [], [new ResultGroup("g", "G", rows.Length, false, Tone.Neutral, rows, [])], "");
        var before = Model(Row("a", Verdict.Complies, "complies"), Row("b", Verdict.NeedsReview, "needs review"), Row("c", Verdict.DoesNotComply, "does not comply"));
        Assert.Equal("Check done", CheckWords.Checked(null));          // a project's first check here
        Assert.Equal("Check done · no result changed", CheckWords.Checked(CheckChanges.Between(before, at.AddMinutes(-9), before)));
        var after = Model(Row("a", Verdict.DoesNotComply, "does not comply"), Row("b", Verdict.Complies, "complies"), Row("d", Verdict.Complies, "complies"));
        var mixed = CheckChanges.Between(before, at.AddMinutes(-9), after)!;
        // a, b changed and d new (3 rules); c's rule left the check, said apart, as the heading of What changed says it
        Assert.Equal("Check done · 3 rules changed · 1 rule left the check", CheckWords.Checked(mixed));
        Assert.Equal("Since 14:23 · 3 rules changed · 1 rule left the check", PaneWords.ChangeHeading(mixed));
        Assert.Equal("Check done · 1 rule changed",
                     CheckWords.Checked(CheckChanges.Between(before, at, Model(Row("a", Verdict.Complies, "complies"), Row("b", Verdict.NeedsReview, "needs review"), Row("c", Verdict.Complies, "complies")))));
        // no verdict changed, but a's figures did (an answered question moves a result's words, not its verdict)
        Assert.Equal("Check done · no verdict changed · 1 result says something new",
                     CheckWords.Checked(CheckChanges.Between(before, at, Model(Row("a", Verdict.Complies, "complies", "6,100 sf"), Row("b", Verdict.NeedsReview, "needs review"), Row("c", Verdict.DoesNotComply, "does not comply")))));
        var stale = ResultRows.Stale(after, at, CheckWords.ChangedWhileChecking(at));
        Assert.Equal("Check done · the model changed while it ran", CheckWords.Checked(CheckChanges.Between(before, at, stale)));
        // a line the check's redraw had to say comes after it, never in place of it
        Assert.Equal("Check done · no result changed. Added 3 Gordium marks to this project.",
                     CheckWords.WithChecked("Check done · no result changed", "Added 3 Gordium marks to this project."));
        // places: two places of one rule changed are one rule, its places in brackets (the heading's own words)
        var two = Model(Row("p1", Verdict.NeedsReview, "needs review") with { Rule = "r" }, Row("p2", Verdict.NeedsReview, "needs review") with { Rule = "r" });
        var twoAfter = Model(Row("p1", Verdict.Complies, "complies") with { Rule = "r" }, Row("p2", Verdict.DoesNotComply, "does not comply") with { Rule = "r" });
        var places = CheckChanges.Between(two, at, twoAfter)!;
        Assert.Equal("Check done · 1 rule changed (2 places)", CheckWords.Checked(places));
        Assert.EndsWith(" · " + PaneWords.ChangeTally(places), PaneWords.ChangeHeading(places), StringComparison.Ordinal);
        // one spelling of "Checking…": the button's and the line's while a click waits
        Assert.Equal(CheckWords.Waiting, CheckAgainState.Checking);
        Assert.Equal("Check done", CheckWords.WithChecked("Check done", ""));
        Assert.Equal("x", CheckWords.WithChecked(null, "x"));
    }

    /// <summary>The view's wiring of item 1 (source text: it builds only with Revit): a check that ended marks the results
    /// shown next, which say <see cref="CheckWords.Checked"/> until the next action; the line is a polite live region,
    /// announced on each new line but not on the checker's ticking seconds; the primary button has a pressed look.</summary>
    [Fact]
    public void The_view_says_the_check_ended_in_a_live_region_and_the_button_presses()
    {
        var view = Addin("ResultsView.cs");
        var end = Between(view, "    internal void EndProgress(bool cancelled = false)", "\n    }\n");
        Assert.Contains("_ended = _checkAgainState.Busy;", end[..end.IndexOf("_checkAgainState.Stop(", StringComparison.Ordinal)], StringComparison.Ordinal);
        var show = Between(view, "    internal void Show(PanelContent content)", "\n    }\n");
        // read before NewCheck takes the check as shown (the pinned "ChooseFirst = false" then NewCheck pair kept whole)
        var freshAt = show.IndexOf("var fresh = _shownCheck != (content.Key ?? content.Project, content.When);", StringComparison.Ordinal);
        Assert.InRange(freshAt, 0, show.IndexOf("content = content with { ChooseFirst = false };\n        NewCheck(content);", StringComparison.Ordinal));
        Assert.Contains("_checkedLine = ended && content.Model is not null && !_checkAgainState.Busy ? CheckWords.Checked(_change) : null;", show, StringComparison.Ordinal);
        Assert.Contains("else if (content.Model?.Stale is not null)\n            _checkedLine = null;", show, StringComparison.Ordinal);
        Assert.Contains("Say(_checkAgainState.Status(CheckWords.WithChecked(_checkedLine,", show, StringComparison.Ordinal);
        foreach (var reset in new[] { "    internal void Failed(CheckFailure? failure)", "    internal void Restore(PanelHad had, string? why)" })
            Assert.Contains("_ended = false;", Between(view, reset, "\n    }\n"), StringComparison.Ordinal);
        Assert.Contains("W.Automation.AutomationProperties.SetLiveSetting(_status, W.Automation.AutomationLiveSetting.Polite);", view, StringComparison.Ordinal);
        var say = Between(view, "    private void Say(string words, bool announce, bool ifChanged = false, bool whole = false)", "\n    }\n");
        Assert.Contains("peer.RaiseAutomationEvent(W.Automation.Peers.AutomationEvents.LiveRegionChanged);", say, StringComparison.Ordinal);
        // a redraw (ifChanged) says its line only when the words change (review round 2); a click's answer is said
        // every time, the same words again included (round 3: a refused Save, Copy details' clipboard retry)
        Assert.Contains("var changed = !ifChanged || !string.Equals(_status.Text, words, StringComparison.Ordinal);", say, StringComparison.Ordinal);
        Assert.Contains("internal void Say(string words) => Say(words, announce: true);", view, StringComparison.Ordinal);
        Assert.Equal(4, view.Split("ifChanged: true").Length - 1);                         // only the four redraws compare
        // the idle redraw after a check (review round 4): the line it keeps is said again only when it is new
        Assert.Contains("Say(_checkAgainState.Stop(_status.Text), announce: true, ifChanged: true);",
                        Between(view, "    internal void EndProgress(bool cancelled = false)", "\n    }\n"), StringComparison.Ordinal);
        Assert.Contains("ifChanged: true", Between(view, "    internal void Show(PanelContent content)", "\n    }\n"), StringComparison.Ordinal);
        Assert.Contains("ifChanged: true", Between(view, "    internal void ShowSetup(", "\n    }\n"), StringComparison.Ordinal);
        // the first-time screen (GOD-21 ribbon, review round 3) is the fourth redraw: the last project's line cleared,
        // said again only when its words are new
        Assert.Contains("ifChanged: true", Between(view, "    internal void FirstTime(string project, string key, Action fill)", "\n    }\n"), StringComparison.Ordinal);
        var save = Between(view, "    private void SaveFields(IReadOnlyList<SetupField> fields)", "\n    }\n");   // the foot's one Save (GOD-29)
        Assert.Contains("Say(\"Nothing to save yet: choose an answer first.\");", save, StringComparison.Ordinal);
        Assert.Contains("Say(string.Join(\" \", problems));", save, StringComparison.Ordinal);
        Assert.Contains("Say(\"The clipboard is in use by another program: try Copy details again.\");", view, StringComparison.Ordinal);
        Assert.Contains("if (announce && changed && words.Length > 0", say, StringComparison.Ordinal);
        Assert.True(say.IndexOf("var changed =", StringComparison.Ordinal) < say.IndexOf("_status.Text = words;", StringComparison.Ordinal));
        Assert.Contains("if (_checkedLine is not null && !words.StartsWith(_checkedLine, StringComparison.Ordinal))\n            _checkedLine = null;", say, StringComparison.Ordinal);
        Assert.Contains("Say(_checkAgainState.Line, announce: false);", view, StringComparison.Ordinal);
        var styles = Addin("PanelStyles.xaml");
        var primary = styles[styles.IndexOf("x:Key=\"button.primary\"", StringComparison.Ordinal)..];
        primary = primary[..primary.IndexOf("</Style>", StringComparison.Ordinal)];
        Assert.Contains("<Trigger Property=\"IsPressed\" Value=\"True\">\n              <Setter Property=\"Foreground\" Value=\"{DynamicResource text}\" />\n" +
                        "              <Setter TargetName=\"Frame\" Property=\"Background\" Value=\"{DynamicResource bg.selected}\" />", primary, StringComparison.Ordinal);
        // greyed wins over pressed: the disabled trigger comes after it
        Assert.True(primary.IndexOf("Property=\"IsPressed\"", StringComparison.Ordinal) < primary.IndexOf("Property=\"IsEnabled\"", StringComparison.Ordinal));
    }

    [Fact]
    public void The_button_is_cancel_while_a_check_runs_and_the_line_says_the_stage()
    {
        Assert.Equal("Cancel", CheckWords.Button(CheckStage.Reading));
        Assert.Equal("Cancel", CheckWords.Button(CheckStage.Checking));
        foreach (var s in new[] { CheckStage.Idle, CheckStage.Done, CheckStage.Cancelled, CheckStage.Failed })
        {
            Assert.Equal("Check again", CheckWords.Button(s));
            Assert.Null(CheckWords.Progress(s, TimeSpan.Zero));
        }
        Assert.StartsWith("Reading the model...", CheckWords.Progress(CheckStage.Reading, TimeSpan.FromSeconds(5)));
        Assert.Contains("You can keep working: an edit now starts the read again", CheckWords.Reading, StringComparison.Ordinal);
        Assert.StartsWith("Checking (Gordium's checker, 12 s)...", CheckWords.Progress(CheckStage.Checking, TimeSpan.FromSeconds(12.7)));
        Assert.Contains("an edit now makes this answer stale", CheckWords.Checking(TimeSpan.Zero), StringComparison.Ordinal);
    }

    [Fact]
    public void The_cancel_and_stale_words_never_say_the_earlier_results_are_the_new_ones()
    {
        var at = new DateTime(2026, 11, 22, 14, 32, 0);
        Assert.Equal("These results are from 14:32, before the check you cancelled; the model may have changed since: run the check again",
                     CheckWords.CancelledStale(at));
        Assert.Contains("earlier check's", CheckWords.Cancelled(PanelHad.Results), StringComparison.Ordinal);
        Assert.Equal("Check cancelled: nothing was checked.", CheckWords.Cancelled(PanelHad.Nothing));
        Assert.Equal("Check cancelled: nothing was checked.", CheckWords.Cancelled(PanelHad.Error));
        Assert.Contains("read at 14:32", CheckWords.ChangedWhileChecking(at), StringComparison.Ordinal);
        Assert.Contains("nothing was checked", CheckWords.CheckerStopped("WorkerTimeoutException: x"), StringComparison.Ordinal);
    }

    /// <summary>The stale notice given (an answer whose model changed while it ran, or the earlier results after
    /// Cancel) greys every colour as the panel's own stale does: never a green complies.</summary>
    [Fact]
    public void A_stale_answer_or_cancelled_check_is_grey_throughout_with_its_own_words()
    {
        var row = new ResultRow("z.lot", "Lot area", Verdict.Complies, "complies", Tone.Complies, "6,000 sf", null, null, "325-8", [], []);
        var model = new ResultModel(Verdict.Complies, "Complies", "c", [new CountLine("Zoning", [new CountChip("1 complies", Tone.Complies)])],
                                    [new ResultGroup("complies", "Complies", 1, false, Tone.Complies, [row], [])], "");
        var at = new DateTime(2026, 11, 22, 14, 32, 0);
        foreach (var why in new[] { CheckWords.ChangedWhileChecking(at), CheckWords.CancelledStale(at) })
        {
            var stale = ResultRows.Stale(model, at, why);
            Assert.Equal(why, stale.Stale);
            Assert.Equal(Tone.Neutral, stale.StateTone);
            Assert.All(stale.Counts.SelectMany(c => c.Chips), c => Assert.Equal(Tone.Neutral, c.Tone));
            Assert.All(stale.Groups, g => Assert.Equal(Tone.Neutral, g.Tone));
            Assert.All(stale.Groups.SelectMany(g => g.AllRows), r => Assert.Equal(Tone.Neutral, r.Tone));
            Assert.Equal(PanelPart.Stale, ResultRows.Layout(stale)[0]);
        }
        Assert.Equal("The model changed since this check (14:32): run the check again", ResultRows.Stale(model, at).Stale);
    }

    /// <summary>A redraw while a check runs (an edit greys the earlier results) keeps Cancel usable and the stage's
    /// line shown; the line a redraw wanted is said once the check ends.</summary>
    [Fact]
    public void A_redraw_while_a_check_runs_keeps_cancel_and_the_progress_line()
    {
        var state = new CheckAgainState();
        state.Start();                                                         // the click, queued: greyed
        Assert.False(state.Enabled);
        state.Running(CheckWords.Reading);
        Assert.True(state.Enabled);                                            // Cancel
        Assert.True(state.IsRunning);
        Assert.Equal(CheckWords.Reading, state.Status("Added 3 Gordium marks to this project."));
        var checking = CheckWords.Checking(TimeSpan.FromSeconds(3));
        state.Running(checking);
        Assert.Equal(checking, state.Status(""));
        Assert.True(state.Enabled);
        Assert.Equal("Added 3 Gordium marks to this project.", state.Stop(checking));
        Assert.False(state.Busy);
        Assert.True(state.Enabled);
        Assert.Equal("x", state.Status("x"));
        state.Running(CheckWords.Reading);                                     // begun by the ribbon (no click held)
        Assert.Equal("Nothing was checked: IOException: x", state.Stop("Nothing was checked: IOException: x"));
    }

    // ---- where Revit's thread went -------------------------------------------------------------------------------

    [Fact]
    public void Blocked_time_is_revits_threads_own_never_the_architects_or_the_wait_off_it()
    {
        var clock = new UiThreadTime();
        clock.Blocked("start", 0.0042);
        clock.Blocked("read", 48.9);
        clock.Architect("street_pick", 6.5);
        clock.OffThread("check", 3.2);
        clock.Blocked("show", 0.21);
        Assert.Equal(49.114, clock.BlockedSeconds);
        Assert.Equal(6.5, clock.ArchitectSeconds);
        Assert.Throws<InvalidOperationException>(() => clock.Blocked<int>("read", () => throw new InvalidOperationException()));
        var log = clock.ToLog();
        Assert.Equal(["blocked_s", "blocked", "architect", "off_thread"], log.Keys);
        var blocked = Assert.IsType<Dictionary<string, object?>>(log["blocked"]);
        Assert.Equal(["read", "show", "start"], blocked.Keys);
        Assert.Equal(2, Assert.IsType<Dictionary<string, object?>>(blocked["read"])["calls"]);   // a throw still counted
        Assert.Equal(0.004, Assert.IsType<Dictionary<string, object?>>(blocked["start"])["seconds"]);
        Assert.Equal(3.2, Assert.IsType<Dictionary<string, object?>>(Assert.IsType<Dictionary<string, object?>>(log["off_thread"])["check"])["seconds"]);
        Assert.True((double)log["blocked_s"]! >= 49.114);
    }

    [Fact]
    public void A_timed_piece_adds_its_own_time()
    {
        var clock = new UiThreadTime();
        Assert.Equal(7, clock.Architect("street_pick", () =>
        {
            Thread.Sleep(30);
            return 7;
        }));
        Assert.True(clock.ArchitectSeconds >= 0.025, $"{clock.ArchitectSeconds}");
        Assert.Equal(0, clock.BlockedSeconds);
    }

    // ---- the add-in's wiring (source text: it builds only with Revit) ---------------------------------------------

    private static string Addin(string file) =>
        File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", file)).Replace("\r\n", "\n", StringComparison.Ordinal);

    private static string Between(string text, string from, string to)
    {
        var i = text.IndexOf(from, StringComparison.Ordinal);
        Assert.True(i >= 0, from);
        var j = text.IndexOf(to, i + from.Length, StringComparison.Ordinal);
        return text[i..(j < 0 ? text.Length : j)];
    }

    [Fact]
    public void The_add_in_reads_on_revits_thread_after_the_line_is_drawn_and_waits_off_it()
    {
        var run = Addin("CheckRun.cs");
        var start = Between(run, "    internal static string? Start(", "\n    }\n");
        Assert.Contains("if (Flow.TryStart(ResultsPane.Had()) is not { } ticket)\n            return CheckWords.Refused;", start, StringComparison.Ordinal);
        Assert.Contains("check.Worker = StartWorker();", start, StringComparison.Ordinal);       // Python starts during the read
        // the progress told which document is checked (its key), so only that project's form shows the topics card
        // (PR 3 review round 3: never the form on screen, which can be another project's)
        Assert.Contains("ResultsPane.Reading(ui, DocKeys.Of(doc));", start, StringComparison.Ordinal);
        Assert.Contains("View().Progress(CheckStage.Reading, DateTime.Now, checking);", Addin("ResultsPane.cs"), StringComparison.Ordinal);
        // the read queued after the panel has drawn "Reading the model...", through the ExternalEvent (Revit's thread)
        Assert.Contains("ResultsPane.AfterDrawn(() => ResultsPane.Post(\"Read the model\", app => CheckProjectCommand.ReadAndSend(app, doc, check),", start, StringComparison.Ordinal);
        Assert.Contains("View().Dispatcher.BeginInvoke(StepPriority, act);", Addin("ResultsPane.cs"), StringComparison.Ordinal);
        // the read's end keeps the edit count at once (ReadDone); the send, through the ExternalEvent behind Revit's input, sends nothing
        // once cancelled; off Revit's thread, the answer back on it
        var ended = Between(run, "    internal bool ReadEnded()", "\n    }\n");
        Assert.Contains("if (!Flow.ReadDone(Ticket))", ended, StringComparison.Ordinal);
        var send = Between(run, "    internal void Send(ProjectRequest request)", "\n    }\n");
        var guard = send.IndexOf("if (!Flow.IsCurrent(Ticket))\n        {\n            Log[\"cancelled_before_send\"] = true;\n            End(\"cancelled\");", StringComparison.Ordinal);
        Assert.True(guard >= 0 && guard < send.IndexOf("Flow.Send(Ticket, Worker, request,", StringComparison.Ordinal), "a cancelled check is sent");
        Assert.Contains("ResultsPane.Post(\"Show the check's answer\", app =>", send, StringComparison.Ordinal);
        Assert.Contains("CheckProjectCommand.Answered(app, Doc, this, sent);", send, StringComparison.Ordinal);
        Assert.DoesNotContain("GetResult()", run, StringComparison.Ordinal);
        Assert.DoesNotContain(".Wait(", run, StringComparison.Ordinal);
        // the flow's send: the worker and the check_site under the check's token, on a pool thread
        var flow = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Reading", "CheckFlow.cs"));
        Assert.Contains("var client = await worker.WaitAsync(cancel).ConfigureAwait(false);", flow, StringComparison.Ordinal);
        Assert.Contains("Task<CheckResult> Ask(WorkerClient w, ProjectRequest r) => ProjectCheck.SendAsync(w, r, cancel, silence, step, report);", flow, StringComparison.Ordinal);
        Assert.Contains("return restart is null ? await Ask(client, request).ConfigureAwait(false)", flow, StringComparison.Ordinal);   // GOD-189
        // and the command no longer waits for the worker on Revit's thread
        var check = Addin("CheckProject.cs");
        var readAndSend = Between(check, "    internal static void ReadAndSend(", "\n    }\n");
        var afterRead = Between(check, "    internal static void AfterRead(", "\n    }\n");      // GOD-6: what follows the read
        Assert.DoesNotContain("SendAsync", readAndSend + afterRead, StringComparison.Ordinal);
        Assert.Contains("if (check.ReadEnded())\n                ResultsPane.AfterInput(() => ResultsPane.Post(\"Send the check\", _ => check.Send(request),\n                    refused: () => check.Refused(\"the check's send\")));", afterRead, StringComparison.Ordinal);
    }

    [Fact]
    public void The_checks_steps_are_queued_at_a_priority_wpf_posts_at_once()
    {
        // Live on Europa (2026-12-07): queued at Background, the read's next slice never ran while Revit sat idle (WPF runs
        // Background and lower only once it finds no input pending): 2 slices in 10 minutes, then none in 5. Loaded is the
        // lowest priority WPF posts at once, and it stays below Render, so the step's line is drawn first.
        var pane = Addin("ResultsPane.cs");
        Assert.Contains("internal const System.Windows.Threading.DispatcherPriority StepPriority = System.Windows.Threading.DispatcherPriority.Loaded;",
                        pane, StringComparison.Ordinal);
        Assert.Contains("internal static void AfterDrawn(Action act) =>\n        View().Dispatcher.BeginInvoke(StepPriority, act);", pane, StringComparison.Ordinal);
        Assert.Contains("internal static void AfterInput(Action act) =>\n        View().Dispatcher.BeginInvoke(StepPriority, act);", pane, StringComparison.Ordinal);
        // posted at once, the hop is ahead of a click Revit queued meanwhile: so it only posts to the ExternalEvent (raised
        // once Revit is idle, after that click), never real work, or a Cancel made during the read comes after the send
        // (PR #452 review round 1: the send ran in the hop itself)
        var hops = 0;
        foreach (var file in Directory.GetFiles(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin"), "*.cs"))
        {
            var text = File.ReadAllText(file);
            foreach (var hop in new[] { "ResultsPane.AfterInput(() => ", "ResultsPane.AfterDrawn(() => " })
                for (var at = text.IndexOf(hop, StringComparison.Ordinal); at >= 0; at = text.IndexOf(hop, at + 1, StringComparison.Ordinal))
                {
                    hops++;
                    Assert.True(string.CompareOrdinal(text, at + hop.Length, "ResultsPane.Post(", 0, "ResultsPane.Post(".Length) == 0,
                                $"{Path.GetFileName(file)}: a hop at StepPriority does more than post to the ExternalEvent: "
                                + text.Substring(at, Math.Min(120, text.Length - at)));
                }
        }
        Assert.True(hops >= 5, $"the check's hops not found ({hops})");
        // and no hop written another way (a method group, a line break, unqualified, or a dispatcher call of its own):
        // every AfterInput( and AfterDrawn( is one counted above or the helper's own definition, and StepPriority is
        // queued only by the two helpers
        var calls = 0;
        var queued = 0;
        foreach (var file in Directory.GetFiles(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin"), "*.cs"))
        {
            var text = File.ReadAllText(file);
            foreach (var name in new[] { "AfterInput(", "AfterDrawn(" })
                for (var at = text.IndexOf(name, StringComparison.Ordinal); at >= 0; at = text.IndexOf(name, at + 1, StringComparison.Ordinal))
                    calls++;
            for (var at = text.IndexOf("BeginInvoke(StepPriority", StringComparison.Ordinal); at >= 0;
                 at = text.IndexOf("BeginInvoke(StepPriority", at + 1, StringComparison.Ordinal))
                queued++;
        }
        Assert.Equal(hops + 2, calls);
        Assert.Equal(2, queued);
        // nothing in the add-in waits on WPF finding no input pending
        var src = Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin");
        foreach (var file in Directory.GetFiles(src, "*.cs"))
        {
            var text = File.ReadAllText(file);
            foreach (var low in new[] { "Background", "Input", "ContextIdle", "ApplicationIdle", "SystemIdle" })
                Assert.False(text.Contains("DispatcherPriority." + low, StringComparison.Ordinal),
                             $"{Path.GetFileName(file)} queues work at DispatcherPriority.{low}, which WPF runs only once no input is pending");
        }
    }

    [Fact]
    public void The_add_in_shows_the_answer_as_the_flow_decides_on_revits_thread()
    {
        var check = Addin("CheckProject.cs");
        var answered = Between(check, "    internal static void Answered(", "\n    internal sealed record Ran(");
        Assert.Contains("var use = CheckRun.Flow.Arrived(check.Ticket, sent);", answered, StringComparison.Ordinal);
        Assert.True(answered.IndexOf("if (use == AnswerUse.Ignore)", StringComparison.Ordinal) < answered.IndexOf("Answer(doc, check.Prepared!, sent.Result, log)", StringComparison.Ordinal));
        Assert.True(answered.IndexOf("if (use == AnswerUse.ShowError)", StringComparison.Ordinal) < answered.IndexOf("Answer(doc, check.Prepared!, sent.Result, log)", StringComparison.Ordinal));
        Assert.Contains("ResultsPane.Failed(CheckFailures.Of(why, CheckWords.CheckerStopped(", answered, StringComparison.Ordinal);
        Assert.Contains("stale: use == AnswerUse.ShowStale", answered, StringComparison.Ordinal);
        var show = Between(check, "    private static void Show(UIApplication ui, Document doc, Ran run,", "\n    }\n");
        Assert.Contains("if (stale)\n                model = ResultRows.Stale(model, when, CheckWords.ChangedWhileChecking(when));", show, StringComparison.Ordinal);
        Assert.Contains("new PanelContent(doc.Title, when, model,", show, StringComparison.Ordinal);
        // a read cancelled before it began, or during a pick, reads nothing more
        var read = Between(check, "    internal static void ReadAndSend(", "\n    }\n");
        Assert.Contains("if (!CheckRun.Flow.IsCurrent(check.Ticket) || !doc.IsValidObject)", read, StringComparison.Ordinal);
        Assert.True(read.IndexOf("check.Clock.Architect(\"street_pick\", () => PickStreet(", StringComparison.Ordinal)
                    < read.IndexOf("if (!CheckRun.Flow.IsCurrent(check.Ticket))\n", StringComparison.Ordinal));
        // (GOD-6: a failure is ReadFailed's, before, during or after the read; nothing sent is AfterRead's too)
        Assert.Contains("ReadFailed(ui, check, e, clear, marksAdded);", read, StringComparison.Ordinal);
        Assert.Contains("if (!CheckRun.Flow.Fail(check.Ticket))", Between(check, "    internal static void ReadFailed(", "\n    }\n"), StringComparison.Ordinal);
        Assert.Contains("var shown = CheckRun.Flow.NothingSent(check.Ticket);", read, StringComparison.Ordinal);
        Assert.Contains("var shown = CheckRun.Flow.NothingSent(check.Ticket);", Between(check, "    internal static void AfterRead(", "\n    }\n"), StringComparison.Ordinal);
    }

    [Fact]
    public void The_panel_counts_edits_of_the_model_being_checked_and_cancel_restores_stale()
    {
        var pane = Addin("ResultsPane.cs");
        var changed = Between(pane, "    internal static void OnDocumentChanged(", "\n    }\n");
        Assert.True(changed.IndexOf("if (!ResultRows.ChangesTheCheck(", StringComparison.Ordinal) < changed.IndexOf("CheckRun.Flow.Edited();", StringComparison.Ordinal));
        // GOD-6: a change made while a slice of the read runs is the read's own, never counted
        Assert.Contains("if (CheckRun.Reads(doc) && !CheckRead.InSlice)\n                CheckRun.Flow.Edited();", changed, StringComparison.Ordinal);
        Assert.Contains("_view.MarkStale();", changed, StringComparison.Ordinal);
        var closing = Between(pane, "    internal static void OnDocumentClosing(", "\n    }\n");
        Assert.Contains("var checking = CheckRun.Reads(e.Document);\n            if (checking)\n                CheckRun.Cancel(CheckWords.Closed);", closing, StringComparison.Ordinal);
        var again = Between(pane, "    private static void CheckAgain()", "\n    }\n");
        Assert.Contains("if (CheckRun.Flow.Running)\n        {\n            CheckRun.Cancel();\n            return;\n        }", again, StringComparison.Ordinal);
        var view = Addin("ResultsView.cs");
        var restore = Between(view, "    internal void Restore(PanelHad had, string? why)", "\n    }\n");
        Assert.Contains("var restored = CheckFlow.Restored(had, Had);", restore, StringComparison.Ordinal);
        Assert.Contains("switch (restored)", restore, StringComparison.Ordinal);
        Assert.Contains("Say(why ?? CheckWords.Cancelled(restored));", restore, StringComparison.Ordinal);
        Assert.Contains("case PanelHad.Results when _content is { Model: { } model } content:", restore, StringComparison.Ordinal);
        Assert.Contains(": content with { Model = ResultRows.Stale(model, content.When, CheckWords.CancelledStale(content.When), StaleReason.Cancelled),", restore, StringComparison.Ordinal);
        // a doubted district's greying keeps its words over a cancel (review round 2 of the #541 merge)
        Assert.Contains("Show(model.StaleKind == StaleReason.ZoneDoubted ? content", restore, StringComparison.Ordinal);
        Assert.Contains("Failed(null);", restore, StringComparison.Ordinal);
        Assert.Contains("_again.Content = CheckWords.Button(stage);", view, StringComparison.Ordinal);
        Assert.Contains("internal PanelHad Had => CheckFlow.Had(_content is not null, _content?.Model is not null, _failed);", view, StringComparison.Ordinal);
        var cancel = Between(Addin("CheckRun.cs"), "    internal static void Cancel(", "\n    }\n");
        Assert.Contains("if (Flow.Cancel() is not { } had)", cancel, StringComparison.Ordinal);
        Assert.Contains("ResultsPane.Cancelled(had, why);", cancel, StringComparison.Ordinal);
    }

    [Fact]
    public void The_log_line_says_where_revits_thread_went()
    {
        var run = Addin("CheckRun.cs");
        Assert.Contains("check.Clock.Blocked(\"start\", Stopwatch.GetElapsedTime(started).TotalSeconds);", run, StringComparison.Ordinal);
        Assert.Contains("Clock.OffThread(\"check\", seconds);", run, StringComparison.Ordinal);
        var end = Between(run, "    internal void End(string how)", "\n    }\n");
        Assert.Contains("Log[\"ui_thread\"] = Clock.ToLog();", end, StringComparison.Ordinal);
        Assert.Contains("Trial.Log(\"check_project\", Log);", end, StringComparison.Ordinal);
        var check = Addin("CheckProject.cs");
        Assert.Contains("void Blocked() => check.Clock.Blocked(\"read\", Stopwatch.GetElapsedTime(started).TotalSeconds - (check.Clock.ArchitectSeconds - picked));", check, StringComparison.Ordinal);
        Assert.Contains("check.Clock.Blocked(\"show\", Stopwatch.GetElapsedTime(started).TotalSeconds);", check, StringComparison.Ordinal);
        Assert.Equal(2, check.Split("check.Clock.Architect(\"street_pick\", () => PickStreet(").Length - 1);
    }

    [Fact]
    public void Showing_an_answer_reads_the_projects_marks_once()
    {
        // the pane's draw (2026-12-14): each RevitMarks.Model is a full read of the project's rooms, doors, windows and
        // levels and its phase checked, on Revit's thread; Show read it four times (3.1 s of Europa's 4.4 s show, live 2026-12-14)
        var show = Between(Addin("CheckProject.cs"), "    private static void Show(UIApplication ui, Document doc, Ran run,", "\n    }\n");
        Assert.Equal(1, show.Split("RevitMarks.Model(").Length - 1);
        Assert.Contains("var marks = new Lazy<RevitModel>(() => RevitMarks.Model(doc));", show, StringComparison.Ordinal);
        Assert.Contains("SetupRun.Checked(doc, marks,", show, StringComparison.Ordinal);
        Assert.Contains("SetupRun.CheckedUnder(doc, run.Model is not null && !stale ? run.Model.Code : null, marks);", show, StringComparison.Ordinal);
        Assert.Contains("FiveFacts.ZoningOnly(marks.Value, zoningRan)", show, StringComparison.Ordinal);
        Assert.Contains("SetupRun.Questions(marks)", show, StringComparison.Ordinal);
        // and the three keep no read of their own
        var flow = Addin("SetupFlow.cs");
        foreach (var (from, name) in new[] { ("    internal static void CheckedUnder(", "CheckedUnder"), ("    internal static void Checked(", "Checked"),
                                             ("    internal static IReadOnlyList<SetupField>? Questions(", "Questions") })
            Assert.False(Between(flow, from, "\n    }\n").Contains("RevitMarks.Model(", StringComparison.Ordinal), $"{name} reads the marks again");
        // the log says what the show spent on them
        Assert.Contains("log[\"show_marks\"] = new Dictionary<string, object?>", Addin("CheckProject.cs"), StringComparison.Ordinal);
    }
}
