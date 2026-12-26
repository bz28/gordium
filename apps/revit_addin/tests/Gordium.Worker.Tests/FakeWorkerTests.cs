using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using Xunit;

namespace Gordium.Worker.Tests;

/// <summary>Each way a worker's answer can go wrong, given on purpose by the stand-in worker (fake_worker.py).
/// Every one must be an error, never a result: Gordium's rule is never a false pass.</summary>
public sealed class FakeWorkerTests
{
    private static readonly JsonObject Site = Json.Obj("""{"schema": "gordium.site/1"}""");
    private static readonly JsonObject Facts = Json.Obj("""{"zone": "R-1b"}""");

    private static async Task<WorkerClient> Start(string mode, TimeSpan? timeout = null) =>
        await WorkerClient.StartAsync(Env.Fake(mode, timeout: timeout));

    private sealed class Said : IProgress<string>
    {
        public List<string> Lines { get; } = [];

        public void Report(string value)
        {
            lock (Lines)
                Lines.Add(value);
        }
    }

    /// <summary>The silence limit of the timing tests: far longer than any gap between the stand-in's lines (0.1 s,
    /// 0.25 s), so a slow machine's pause is read as silence only if it lasts the whole 5 s. At 1 s, a Windows runner
    /// once paused the stand-in that long and the silence limit stopped a worker that was talking (CI, PR #526, 2026-12-18).</summary>
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(5);

    /// <summary>UI polish change 15: with a silence limit the worker is asked for its progress lines, each starts the
    /// silence again (a 6 s check, a line every 0.25 s, answers within a 5 s silence limit), and each is handed on;
    /// the answer is read as ever.</summary>
    [Fact]
    public async Task A_long_check_that_keeps_talking_is_never_stopped()
    {
        using var client = await Start("beats");
        var said = new Said();
        var clock = Stopwatch.StartNew();
        var result = await client.CheckSiteAsync(Site, Facts, silence: Quiet, step: said);
        // longer than the silence limit: only the lines can have kept it going (and they were asked for)
        Assert.True(clock.Elapsed > Quiet, $"took {clock.Elapsed}: the check ended inside one silence");
        Assert.Equal(Verdict.Complies, Assert.Single(result.Items).Status);
        Assert.Equal(24, said.Lines.Count);
        Assert.All(said.Lines, l => Assert.Equal("Measuring the building…", l));
        Assert.False(client.IsStopped);
    }

    /// <summary>Review round 1: a worker that keeps saying the same stage forever (alive, but getting nowhere) is still
    /// stopped at the ceiling on the whole answer, and the error says it wasn't silence. The ceiling (8 s) is past the
    /// silence limit (5 s): a worker that said nothing would have been stopped for silence at 5 s, so the lines kept
    /// the silence off until the client waited on the ceiling alone (its last 5 s).</summary>
    [Fact]
    public async Task A_check_that_talks_forever_is_stopped_at_the_ceiling()
    {
        using var client = await Start("beats_forever");
        var ceiling = TimeSpan.FromSeconds(8);
        var clock = Stopwatch.StartNew();
        var e = await Assert.ThrowsAsync<WorkerTimeoutException>(() =>
            client.CheckSiteAsync(Site, Facts, silence: Quiet, total: ceiling));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), $"took {clock.Elapsed}");
        Assert.False(e.Silent);
        Assert.Equal(ceiling, e.Limit);
        Assert.True(client.IsStopped);
    }

    /// <summary>A worker that falls silent is stopped after the silence limit, and the error says it was silence.</summary>
    [Fact]
    public async Task A_check_that_falls_silent_is_stopped_after_the_silence()
    {
        using var client = await Start("beats_then_hang");
        var pid = client.ProcessId;
        var clock = Stopwatch.StartNew();
        var e = await Assert.ThrowsAsync<WorkerTimeoutException>(() => client.CheckSiteAsync(Site, Facts, silence: TimeSpan.FromSeconds(1)));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), $"took {clock.Elapsed}");
        Assert.True(e.Silent);
        Assert.Equal(TimeSpan.FromSeconds(1), e.Limit);
        Assert.Equal("check_site", e.Command);
        Assert.True(client.IsStopped);
        Assert.True(Exited(pid), "the silent worker was not stopped");
    }

    [Fact]
    public async Task A_well_formed_answer_is_read()
    {
        using var client = await Start("ok");
        var result = await client.CheckSiteAsync(Site, Facts);
        Assert.Equal(Verdict.Complies, Assert.Single(result.Items).Status);
        Assert.Equal("R-1b.height", result.Items[0].Id);
        Assert.Equal("1 complies", result.Summary);
        Assert.Null(result.ReportError);
    }

    [Theory]
    [InlineData("complies_beside_not_covered", Verdict.Complies)]
    [InlineData("review_with_every_row_complying", Verdict.NeedsReview)]
    public async Task An_overall_state_the_rows_back_is_read(string mode, Verdict state)
    {
        using var client = await Start(mode);
        Assert.Equal(state, (await client.CheckSiteAsync(Site, Facts)).State);
    }

    // ---- not applicable, and a status this add-in doesn't know ----

    [Fact]
    public async Task A_rule_that_doesnt_apply_is_shown_with_its_reason_folded_with_what_complies_never_counted()
    {
        using var client = await Start("not_applicable");
        var result = await client.CheckSiteAsync(Site, Facts);
        var na = Assert.Single(result.Items, i => i.Id == "irc.has_none.ramp");
        Assert.Equal(Verdict.NotApplicable, na.Status);
        Assert.Equal("not_applicable", na.StatusWord);
        Assert.StartsWith("Not applicable: the description says the house has no ramps (A-2)", na.Reason);
        Assert.NotEqual(Verdict.Complies, result.ById()["irc.has_none.ramp"]);
        // the worker's grouping, as the Rhino panel shows it: in its law's Complies group, folded, on its own line
        var group = Assert.Single(result.Groups, g => g.Items.Contains("irc.has_none.ramp"));
        Assert.Equal("irc:complies", group.Key);
        Assert.True(group.Folded);
        // the heading's number is the worker's, read as given (present.grouped decides what it counts)
        Assert.Equal(result.Raw.GetProperty("view").GetProperty("groups")[1].GetProperty("count").GetInt32(), group.Count);
        var line = Assert.Single(group.Lines, l => l.Items.Contains("irc.has_none.ramp"));
        Assert.Equal(["irc.has_none.ramp"], line.Items);
        Assert.Equal(Verdict.NotApplicable, line.Status);
        Assert.Equal(line, LineOf(result, "irc.has_none.ramp"));
        Assert.StartsWith("Ramps: not applicable", line.Title);
        Assert.Contains("the description says the house has no ramps", line.Title);
        // the design complies on the rows that comply (zoning's height, egress's stair), never on the ramps
        Assert.Equal(Verdict.Complies, result.State);
        Assert.Equal(["complies", "irc:complies"], result.Groups.Select(g => g.Key));
        Assert.Equal(result.Items.Select(i => i.Id).Order(), result.Groups.SelectMany(g => g.Items).Order());
    }

    /// <summary>The line a row is on, in whichever group the worker put it.</summary>
    private static CheckLine LineOf(CheckResult result, string id) =>
        Assert.Single(result.Groups.SelectMany(g => g.Lines), l => l.Items.Contains(id));

    [Fact]
    public async Task A_rule_that_doesnt_apply_beside_one_to_review_leaves_the_check_to_review()
    {
        using var client = await Start("not_applicable_in_review");
        var result = await client.CheckSiteAsync(Site, Facts);
        Assert.Equal(Verdict.NeedsReview, result.State);
        Assert.Equal(Verdict.NotApplicable, result.ById()["irc.has_none.ramp"]);
    }

    [Fact]
    public async Task A_requirement_met_as_stated_is_shown_with_its_statement_folded_never_counted()
    {
        using var client = await Start("met_as_stated");
        var result = await client.CheckSiteAsync(Site, Facts);
        var met = Assert.Single(result.Items, i => i.Id == "bc.907_2_9_1");
        Assert.Equal(Verdict.MetAsStated, met.Status);
        Assert.Equal("met_as_stated", met.StatusWord);
        Assert.Contains("You stated: Manual fire alarm system = Yes.", met.Reason, StringComparison.Ordinal);
        var group = Assert.Single(result.Groups, g => g.Items.Contains("bc.907_2_9_1"));
        Assert.Equal("irc:complies", group.Key);
        Assert.True(group.Folded);
        Assert.Equal(Verdict.MetAsStated, LineOf(result, "bc.907_2_9_1").Status);
        // the design complies on the rows that comply (zoning's height, egress's stair), never on the statement
        Assert.Equal(Verdict.Complies, result.State);
    }

    [Fact]
    public async Task A_requirement_met_without_its_statement_needs_review()
    {
        using var client = await Start("met_without_reason");
        var result = await client.CheckSiteAsync(Site, Facts);
        var met = Assert.Single(result.Items, i => i.Id == "bc.907_2_9_1");
        Assert.Equal(Verdict.NeedsReview, met.Status);
        Assert.Equal("met_as_stated", met.StatusWord);
        Assert.Equal(Verdict.NeedsReview, LineOf(result, "bc.907_2_9_1").Status);     // its line no kinder than it
    }

    [Fact]
    public async Task A_rule_set_aside_without_saying_why_needs_review()
    {
        using var client = await Start("not_applicable_without_reason");
        var result = await client.CheckSiteAsync(Site, Facts);
        var na = Assert.Single(result.Items, i => i.Id == "irc.has_none.ramp");
        Assert.Equal(Verdict.NeedsReview, na.Status);
        Assert.Equal("not_applicable", na.StatusWord);
        Assert.Equal(Verdict.NeedsReview, LineOf(result, "irc.has_none.ramp").Status);     // its line no kinder than it
        Assert.False(LineOf(result, "irc.has_none.ramp").Folded);                          // and shown open
        Assert.False(Assert.Single(result.Groups, g => g.Key == "irc:complies").Folded);
    }

    [Fact]
    public async Task A_status_this_add_in_doesnt_know_is_shown_as_needs_review_never_a_pass()
    {
        using var client = await Start("unknown_status_in_review");
        var result = await client.CheckSiteAsync(Site, Facts);
        var row = Assert.Single(result.Items, i => i.Id == "irc.has_none.ramp");
        Assert.Equal(Verdict.NeedsReview, row.Status);
        Assert.Equal("set_aside", row.StatusWord);                                // its own word kept, to show
        var line = LineOf(result, "irc.has_none.ramp");
        Assert.Equal(Verdict.NeedsReview, line.Status);
        Assert.Equal("set_aside", line.StatusWord);
        Assert.Equal(Verdict.NeedsReview, Verdicts.Parse("set_aside"));
        Assert.Equal(Verdict.NeedsReview, Verdicts.Parse(""));
        Assert.Equal(Verdict.NeedsReview, Verdicts.Parse("Complies"));            // exactly the word, or not known
        Assert.False(Verdicts.IsKnown("set_aside"));
    }

    [Fact]
    public async Task A_line_is_never_read_kinder_than_its_rows()
    {
        using var client = await Start("line_kinder_than_its_rows");
        var line = LineOf(await client.CheckSiteAsync(Site, Facts), "irc.has_none.ramp");
        Assert.Equal("complies", line.StatusWord);
        Assert.Equal(Verdict.NeedsReview, line.Status);
    }

    [Fact]
    public async Task A_failure_is_never_shown_folded_whatever_the_answer_says()
    {
        using var client = await Start("failing_row_in_a_folded_group");
        var result = await client.CheckSiteAsync(Site, Facts);
        var group = Assert.Single(result.Groups, g => g.Items.Contains("irc.stair_width#s1"));
        Assert.False(group.Folded);
        var line = LineOf(result, "irc.stair_width#s1");
        Assert.Equal("complies", line.StatusWord);
        Assert.Equal(Verdict.DoesNotComply, line.Status);       // its most cautious row, not its word
        Assert.False(line.Folded);
        Assert.True(Assert.Single(result.Groups, g => g.Key == "complies").Folded);   // the rest as the worker said
    }

    [Fact]
    public async Task A_status_not_known_is_never_shown_folded_with_what_complies()
    {
        using var client = await Start("unknown_status_in_a_folded_group");
        var result = await client.CheckSiteAsync(Site, Facts);
        var group = Assert.Single(result.Groups, g => g.Items.Contains("irc.has_none.ramp"));
        Assert.Equal("irc:complies", group.Key);                  // where the worker put it, folded
        Assert.False(group.Folded);
        var line = LineOf(result, "irc.has_none.ramp");
        Assert.Equal(Verdict.NeedsReview, line.Status);
        Assert.False(line.Folded);
        Assert.True(LineOf(result, "irc.stair_width#s1").Folded);   // the line that complies stays as the worker said
    }

    [Theory]
    [InlineData("unknown_line_word_in_a_folded_group", Verdict.NeedsReview)]
    [InlineData("failing_line_word_in_a_folded_group", Verdict.DoesNotComply)]
    public async Task A_line_word_not_known_or_failing_opens_its_line_and_its_group(string mode, Verdict status)
    {
        using var client = await Start(mode);
        var result = await client.CheckSiteAsync(Site, Facts);
        var line = LineOf(result, "irc.stair_width#s1");
        Assert.Equal(status, line.Status);
        Assert.False(line.Folded);
        Assert.False(Assert.Single(result.Groups, g => g.Key == "irc:complies").Folded);
    }

    [Fact]
    public async Task A_headings_number_is_the_workers_not_its_rows()
    {
        using var client = await Start("two_to_review_on_one_part");
        var group = Assert.Single((await client.CheckSiteAsync(Site, Facts)).Groups, g => g.Key == "irc:review");
        Assert.Equal(2, group.Items.Count);
        Assert.Equal(1, group.Count);           // one part to review (present.grouped counts lines to review)
    }

    [Theory]
    [InlineData("state_unknown")]
    [InlineData("state_not_applicable")]       // a row's status, never a design's
    [InlineData("state_met_as_stated")]        // likewise
    public async Task An_overall_state_this_add_in_doesnt_know_is_needs_review(string mode)
    {
        using var client = await Start(mode);
        Assert.Equal(Verdict.NeedsReview, (await client.CheckSiteAsync(Site, Facts)).State);
    }

    // ---- hello: the versions ----

    [Fact]
    public async Task A_worker_reporting_protocol_2_is_refused()
    {
        var e = await Assert.ThrowsAsync<WorkerVersionException>(() => Start("hello_2"));
        Assert.Contains("protocol 2.0", e.Message);
    }

    [Theory]
    [InlineData("hello_other_schema", typeof(WorkerVersionException))]
    [InlineData("hello_no_schema", typeof(WorkerProtocolException))]
    [InlineData("hello_bad_version", typeof(WorkerProtocolException))]
    [InlineData("hello_version_newline", typeof(WorkerProtocolException))]
    [InlineData("hello_version_other_digit", typeof(WorkerProtocolException))]
    [InlineData("hello_version_overflow", typeof(WorkerProtocolException))]
    public async Task A_hello_that_isnt_protocol_1_and_site_1_is_refused(string mode, Type error)
    {
        var e = await Assert.ThrowsAnyAsync<WorkerProtocolException>(() => Start(mode));
        Assert.IsType(error, e);
    }

    [Fact]
    public async Task Every_answer_is_checked_for_its_version_not_only_hello()
    {
        using var client = await Start("about_2");
        await Assert.ThrowsAsync<WorkerVersionException>(() => client.CheckSiteAsync(Site, Facts));
        Assert.True(client.IsStopped);
    }

    [Fact]
    public async Task A_worker_that_crashes_at_start_says_so_with_its_log()
    {
        var e = await Assert.ThrowsAsync<WorkerExitedException>(() => Start("hello_crash"));
        Assert.Equal(7, e.ExitCode);
        Assert.Contains("no module named shapely", e.Message);
    }

    /// <summary>GOD-239: the worker's log (stderr) reaches the message as written, past ASCII too, even where the
    /// machine's Python would write it in another code page (cp1252, Western Windows' ANSI code page): the client asks for
    /// UTF-8.</summary>
    [Fact]
    public async Task A_worker_log_past_ascii_reaches_the_message_as_written()
    {
        var fake = Env.Fake("hello_crash_unicode");
        var options = new WorkerOptions
        {
            PythonPath = fake.PythonPath, WorkingDirectory = fake.WorkingDirectory, Arguments = fake.Arguments,
            StartTimeout = fake.StartTimeout, RequestTimeout = fake.RequestTimeout,
            Environment = new Dictionary<string, string> { ["PYTHONIOENCODING"] = "cp1252" },   // Western Windows' ANSI code page
        };
        var e = await Assert.ThrowsAsync<WorkerExitedException>(() => WorkerClient.StartAsync(options));
        Assert.Contains("C:\\Projets\\Café 3½ \u2192 Façade", e.Message);
        Assert.DoesNotContain("\uFFFD", e.Message);
    }

    [Fact]
    public async Task A_worker_that_never_says_hello_times_out()
    {
        var options = Env.Fake("hello_hang");
        options = new WorkerOptions
        {
            PythonPath = options.PythonPath, WorkingDirectory = options.WorkingDirectory,
            Arguments = options.Arguments, StartTimeout = TimeSpan.FromSeconds(2),
        };
        var clock = Stopwatch.StartNew();
        var e = await Assert.ThrowsAsync<WorkerTimeoutException>(() => WorkerClient.StartAsync(options));
        Assert.Equal("hello", e.Command);                    // the pane says the checker didn't start (UI polish PR 5)
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), $"took {clock.Elapsed}");
    }

    // ---- a check's answer that can't be trusted ----

    [Theory]
    [InlineData("unknown_status")]
    [InlineData("missing_status")]
    [InlineData("null_status")]
    [InlineData("missing_id")]
    [InlineData("missing_reason")]
    [InlineData("reason_not_text")]
    [InlineData("empty_row_id")]
    [InlineData("missing_name")]
    [InlineData("missing_group")]
    [InlineData("missing_summary")]
    [InlineData("complies_with_only_not_applicable")]
    [InlineData("complies_beside_not_applicable_without_reason")]
    [InlineData("complies_beside_an_unknown_status")]
    [InlineData("missing_groups")]
    [InlineData("groups_not_a_list")]
    [InlineData("row_in_no_group")]
    [InlineData("row_in_two_groups")]
    [InlineData("group_twice")]
    [InlineData("group_names_no_row")]
    [InlineData("row_in_no_line")]
    [InlineData("line_row_not_its_groups")]
    [InlineData("group_folded_not_bool")]
    [InlineData("group_count_not_a_number")]
    [InlineData("group_count_negative")]
    [InlineData("lines_not_a_list")]
    [InlineData("line_with_no_rows")]
    [InlineData("row_in_two_lines")]
    [InlineData("complies_beside_a_fail")]
    [InlineData("complies_beside_a_review")]
    [InlineData("complies_with_a_use_detail")]
    [InlineData("complies_with_nothing_complying")]
    [InlineData("complies_beside_a_not_checked")]
    [InlineData("complies_beside_a_release_gap")]
    [InlineData("complies_use_detail_not_bool")]
    [InlineData("report_error_not_text")]
    [InlineData("about_other_schema")]
    [InlineData("about_empty_fingerprint")]
    [InlineData("about_rulebook_not_text")]
    [InlineData("about_rulebook_empty")]
    [InlineData("refused_error_not_text")]
    [InlineData("duplicate_key")]
    [InlineData("duplicate_status")]
    [InlineData("nan")]
    [InlineData("error_bad_escape")]
    [InlineData("status_bad_escape")]
    [InlineData("empty_items")]
    [InlineData("items_not_a_list")]
    [InlineData("row_twice")]
    [InlineData("missing_state")]
    [InlineData("missing_view")]
    [InlineData("missing_report_error")]
    [InlineData("no_about")]
    [InlineData("no_result")]
    [InlineData("no_ok")]
    [InlineData("ok_text")]
    [InlineData("refused_no_error")]
    [InlineData("wrong_id")]
    [InlineData("id_as_text")]
    [InlineData("null_id")]
    [InlineData("not_json")]
    [InlineData("progress_line")]
    [InlineData("not_utf8")]
    public async Task An_answer_that_cant_be_trusted_is_an_error_and_stops_the_worker(string mode)
    {
        using var client = await Start(mode);
        await Assert.ThrowsAnyAsync<WorkerProtocolException>(() => client.CheckSiteAsync(Site, Facts));
        Assert.True(client.IsStopped);
        // and never an answer afterwards: a later line could be this request's, read as the next one's
        await Assert.ThrowsAsync<WorkerStoppedException>(() => client.CheckSiteAsync(Site, Facts));
    }

    // each guard on a "complies" answer, and on the groups, is reached by its own case, never caught by another
    // guard first
    [Theory]
    [InlineData("complies_beside_a_fail", "is does_not_comply")]
    [InlineData("complies_beside_a_review", "is needs_review")]
    [InlineData("complies_beside_a_not_checked", "is not_checked")]
    [InlineData("complies_beside_a_release_gap", "is not_checked")]
    [InlineData("complies_with_a_use_detail", "is a use detail still to answer")]
    [InlineData("complies_with_nothing_complying", "none of its rows complies")]
    [InlineData("complies_with_only_not_applicable", "none of its rows complies")]
    [InlineData("complies_beside_not_applicable_without_reason", "is not_applicable without saying why")]
    [InlineData("complies_with_only_met", "none of its rows complies")]
    [InlineData("complies_beside_met_without_reason", "is met_as_stated without saying why")]
    [InlineData("unknown_status", "is passes, a status this add-in doesn't know")]
    [InlineData("complies_beside_an_unknown_status", "is set_aside, a status this add-in doesn't know")]
    [InlineData("missing_groups", "has no \"groups\"")]
    [InlineData("row_in_no_group", "the row R-1b.height is in no group")]
    [InlineData("row_in_two_groups", "the row irc.has_none.ramp is in two groups")]
    [InlineData("group_twice", "the group rows is given twice")]
    [InlineData("group_names_no_row", "\"R-1b.ghost\", not one of the check's rows")]
    [InlineData("row_in_no_line", "the row irc.has_none.ramp is in none of its lines")]
    [InlineData("line_row_not_its_groups", "the row R-1b.height is not one of its group's")]
    [InlineData("groups_not_a_list", "result.view.groups is an object, not a list")]
    [InlineData("group_folded_not_bool", ".folded is text, not true or false")]
    [InlineData("group_count_not_a_number", ".count is text, not a whole number")]
    [InlineData("group_count_negative", ".count is a number, not a whole number")]
    [InlineData("lines_not_a_list", ".lines is an object, not a list")]
    [InlineData("line_with_no_rows", "lines[1] has no rows")]
    [InlineData("row_in_two_lines", "the row R-1b.height is in two lines")]
    public async Task Each_complies_guard_is_what_refuses_its_case(string mode, string words)
    {
        using var client = await Start(mode);
        var e = await Assert.ThrowsAsync<WorkerProtocolException>(() => client.CheckSiteAsync(Site, Facts));
        Assert.Contains(words, e.Message);
    }

    // a key given twice, or an escape that isn't text, is refused by the strict reading itself (on .NET 8 and
    // .NET 10), never by a later guard, and the worker is stopped
    [Theory]
    [InlineData("duplicate_key", "\"ok\" is given twice")]
    [InlineData("duplicate_status", "\"status\" is given twice")]
    [InlineData("error_bad_escape", "a text value isn't valid text")]
    [InlineData("status_bad_escape", "a text value isn't valid text")]
    public async Task Each_strict_reading_refusal_is_what_refuses_its_case(string mode, string words)
    {
        using var client = await Start(mode);
        var e = await Assert.ThrowsAsync<WorkerProtocolException>(() => client.CheckSiteAsync(Site, Facts));
        Assert.Contains(words, e.Message);
        Assert.True(client.IsStopped);
    }

    [Fact]
    public async Task A_refusal_gives_the_workers_words_and_the_worker_keeps_serving()
    {
        using var client = await Start("refused");
        var e = await Assert.ThrowsAsync<WorkerRefusedException>(() => client.CheckSiteAsync(Site, Facts));
        Assert.Equal("facts: zone is missing", e.Error);
        Assert.Equal("Traceback ...", e.Trace);
        Assert.False(client.IsStopped);
    }

    [Fact]
    public async Task A_worker_that_dies_before_answering_is_a_clear_error()
    {
        using var client = await Start("die");
        var e = await Assert.ThrowsAsync<WorkerExitedException>(() => client.CheckSiteAsync(Site, Facts));
        Assert.Equal(3, e.ExitCode);
        Assert.True(client.IsStopped);
    }

    [Fact]
    public async Task A_worker_that_hangs_times_out_and_is_stopped()
    {
        using var client = await Start("hang", TimeSpan.FromSeconds(2));
        var pid = client.ProcessId;
        var clock = Stopwatch.StartNew();
        await Assert.ThrowsAsync<WorkerTimeoutException>(() => client.CheckSiteAsync(Site, Facts));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), $"took {clock.Elapsed}");
        Assert.True(client.IsStopped);
        Assert.True(Exited(pid), "the hung worker was not stopped");
    }

    [Fact]
    public async Task A_cancelled_request_stops_the_worker()
    {
        using var client = await Start("hang");
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.CheckSiteAsync(Site, Facts, cancel: cancel.Token));
        Assert.True(client.IsStopped);
        await Assert.ThrowsAsync<WorkerStoppedException>(() => client.CheckSiteAsync(Site, Facts));
    }

    private static bool Exited(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return p.WaitForExit(10_000);
        }
        catch (ArgumentException)
        {
            return true;            // gone already
        }
    }

    // ---- session answers ----

    [Theory]
    [InlineData("session_refused_and_answered", "facts.validate", null)]
    [InlineData("session_refused_unknown_part", "facts.validate", null)]
    [InlineData("session_refused_words_not_text", "facts.validate", null)]
    [InlineData("session_half_a_part", "box.pick", null)]
    [InlineData("session_wanted_not_given", "facts.validate", "value")]
    public async Task A_session_answer_that_cant_be_trusted_is_an_error(string mode, string command, string? want)
    {
        using var client = await Start(mode);
        await Assert.ThrowsAsync<WorkerProtocolException>(() =>
            client.SessionAsync(command, new JsonObject(), want is null ? null : [want]));
        Assert.True(client.IsStopped);
    }

    // ---- what the client sends ----

    [Fact]
    public async Task Requests_are_utf8_without_a_bom_one_line_each_with_increasing_ids()
    {
        var record = Path.Combine(Path.GetTempPath(), $"gordium_record_{Guid.NewGuid():N}.bin");
        try
        {
            using (var client = await WorkerClient.StartAsync(Env.Fake("record", record)))
            {
                await client.CheckSiteAsync(Json.Obj("""{"name": "Café – ½ lot"}"""), Facts);
                await client.SessionAsync("session.undo", new JsonObject());
            }
            var bytes = File.ReadAllBytes(record);
            Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, "a byte-order mark was sent");
            // only ASCII: non-English text goes as JSON \u escapes, which no code page or encoding mix-up can change
            Assert.All(bytes, b => Assert.True(b < 0x80, $"a byte {b:X2} that isn't ASCII was sent"));
            var text = new UTF8Encoding(false, true).GetString(bytes);
            Assert.DoesNotContain('\r', text);
            var lines = text.Split('\n');
            Assert.Equal("", lines[^1]);                    // every request ends its line
            var requests = lines[..^1].Select(l => JsonNode.Parse(l)!.AsObject()).ToList();
            Assert.Equal([1L, 2L, 3L], requests.Select(r => r["id"]!.GetValue<long>()));
            Assert.Equal(["hello", "check_site", "session.undo"], requests.Select(r => r["cmd"]!.GetValue<string>()));
            Assert.All(requests, r => Assert.Equal(Protocol.Version, r["protocol"]!.GetValue<string>()));
            Assert.Equal("Café – ½ lot", requests[1]["site"]!["name"]!.GetValue<string>());
            Assert.False(requests[1].ContainsKey("report"));      // an optional field left null is not sent
        }
        finally
        {
            File.Delete(record);
        }
    }

    [Fact]
    public async Task An_interior_is_never_sent_to_a_worker_older_than_1_2_and_the_worker_keeps_serving()
    {
        // the stand-in worker says protocol 1.0: it would ignore an interior and say egress waits, as if no rooms
        // were drawn, so the client refuses before sending anything (protocol 1.2, check_site's interior)
        var record = Path.Combine(Path.GetTempPath(), $"gordium_record_{Guid.NewGuid():N}.bin");
        try
        {
            using (var client = await WorkerClient.StartAsync(Env.Fake("record", record)))
            {
                Assert.Equal("1.0", client.About.Protocol);
                var e = await Assert.ThrowsAsync<WorkerVersionException>(
                    () => client.CheckSiteAsync(Site, Facts, interior: Json.Obj("""{"format": "gordium.interior/1"}""")));
                Assert.Contains("1.2 or later", e.Message);
                Assert.False(client.IsStopped);
                await client.CheckSiteAsync(Site, Facts);         // without one it is answered as before
            }
            var sent = File.ReadAllText(record).Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(l => JsonNode.Parse(l)!.AsObject()).ToList();
            Assert.Equal(["hello", "check_site"], sent.Select(r => r["cmd"]!.GetValue<string>()));
            Assert.All(sent, r => Assert.False(r.ContainsKey("interior")));
        }
        finally
        {
            File.Delete(record);
        }
    }

    [Fact]
    public async Task A_value_JSON_cant_carry_is_refused_before_sending_and_the_worker_keeps_serving()
    {
        using var client = await Start("ok");
        var facts = new JsonObject { ["grade_elevation"] = double.NaN };
        await Assert.ThrowsAsync<ArgumentException>(() => client.CheckSiteAsync(Site, facts));
        Assert.False(client.IsStopped);
        Assert.NotEmpty((await client.CheckSiteAsync(Site, Facts)).Items);
    }

    [Theory]
    [InlineData("id")]
    [InlineData("cmd")]
    [InlineData("protocol")]
    [InlineData("progress")]
    [InlineData("want")]
    public async Task A_requests_own_field_is_never_sent_as_a_commands(string field)
    {
        using var client = await Start("ok");
        await Assert.ThrowsAsync<ArgumentException>(() => client.SendAsync("future.command", new JsonObject { [field] = 1 }));
        await Assert.ThrowsAsync<ArgumentException>(() => client.SessionAsync("session.undo", new JsonObject { [field] = 1 }));
        Assert.False(client.IsStopped);
    }

    [Theory]
    [InlineData("check")]
    [InlineData("start")]
    [InlineData("facts")]
    [InlineData("options")]
    [InlineData("sample_site")]
    public async Task The_older_commands_are_not_sent(string command)
    {
        using var client = await Start("ok");
        await Assert.ThrowsAsync<ArgumentException>(() => client.SendAsync(command));
    }

    public static TheoryData<string> TypedCommands()
    {
        var data = new TheoryData<string>();
        foreach (var c in Protocol.ModelCommands.Concat(Protocol.SessionCommands.Keys))
            data.Add(c);
        return data;
    }

    [Theory]
    [MemberData(nameof(TypedCommands))]
    public async Task A_command_with_a_typed_method_is_never_sent_unread(string command)
    {
        using var client = await Start("ok");
        await Assert.ThrowsAsync<ArgumentException>(() => client.SendAsync(command));
        Assert.False(client.IsStopped);
    }

    [Fact]
    public async Task A_command_a_later_worker_adds_is_sent_with_its_envelope_checked()
    {
        using var client = await Start("ok");
        var answer = await client.SendAsync("future.command", new JsonObject { ["x"] = 1 });
        Assert.Equal("gordium.site/1", answer.About.SiteSchema);
    }

    [Fact]
    public async Task A_worker_that_stops_reading_times_out_and_is_stopped_never_a_hang()
    {
        using var client = await Start("no_read", TimeSpan.FromSeconds(2));
        var big = new JsonObject { ["schema"] = new string('x', 20_000_000) };     // far more than a pipe holds
        var check = client.CheckSiteAsync(big, Facts);
        var first = await Task.WhenAny(check, Task.Delay(TimeSpan.FromSeconds(30)));
        Assert.Same(check, first);                                                   // it ended: no hang
        await Assert.ThrowsAsync<WorkerTimeoutException>(() => check);
        Assert.True(client.IsStopped);
    }

    [Fact]
    public async Task One_time_limit_covers_sending_a_request_and_its_answer()
    {
        // the stand-in reads the request's first byte as it arrives, then waits 1.5 s before reading the rest (the
        // request is more than a pipe holds, so sending it takes that long), then 1.5 s to answer: at least 3 s from
        // the start of the send, over the 2 s limit (each part alone under it where 20 MB moves in under 0.5 s). The
        // 1.5 s is counted from the request arriving, not from the hello: a slow machine that took 1.5 s to build the
        // request used up the wait before the send began, so the check answered inside the limit (CI, 2026-11-20)
        using var client = await Start("slow", TimeSpan.FromSeconds(2));
        var big = new JsonObject { ["schema"] = new string('x', 20_000_000) };     // more than a pipe holds
        await Assert.ThrowsAsync<WorkerTimeoutException>(() => client.CheckSiteAsync(big, Facts));
        Assert.True(client.IsStopped);
    }

    [Fact]
    public void A_verdict_never_set_is_never_a_pass()
    {
        Assert.Equal(Verdict.NeedsReview, default(Verdict));
        var none = new Dictionary<string, Verdict>();
        Assert.Equal(Verdict.NeedsReview, none.GetValueOrDefault("R-1b.height"));
    }

    [Fact]
    public async Task A_row_the_worker_didnt_send_is_never_read_as_a_pass()
    {
        using var client = await Start("ok");
        var rows = (await client.CheckSiteAsync(Site, Facts)).ById();
        Assert.NotEqual(Verdict.Complies, rows.GetValueOrDefault("R-1b.front_yard"));
    }

    [Fact]
    public async Task Session_commands_and_answers_outside_the_protocol_are_refused()
    {
        using var client = await Start("ok");
        await Assert.ThrowsAsync<ArgumentException>(() => client.SessionAsync("facts.everything", new JsonObject()));
        await Assert.ThrowsAsync<ArgumentException>(() => client.SessionAsync("box.view", new JsonObject(), ["colour"]));
        await Assert.ThrowsAsync<ArgumentException>(() => client.SessionAsync("box.view", new JsonObject(), []));
    }

    [Fact]
    public async Task The_callers_objects_are_not_changed()
    {
        using var client = await Start("ok");
        var site = Json.Obj("""{"schema": "gordium.site/1"}""");
        await client.CheckSiteAsync(site, Facts);
        await client.CheckSiteAsync(site, Facts);            // the same objects sent twice
        Assert.Equal("""{"schema":"gordium.site/1"}""", site.ToJsonString());
    }

    // ---- GOD-189: Gordium's files changed on disk, and the worker stopped between requests --------------------------

    [Theory]
    [InlineData("files_changed", true)]
    [InlineData("dropped_running", false)]
    [InlineData("dropped_failed", false)]
    [InlineData("dropped_no_state", false)]
    [InlineData("ok", false)]
    public async Task A_check_says_the_files_changed_only_by_a_dropped_laws_changed_since_start(string mode, bool changed)
    {
        using var client = await Start(mode);
        var result = await client.CheckSiteAsync(Site, Facts);
        Assert.Equal(changed, result.FilesChanged);
        Assert.False(result.AfterRestart);
        var restarted = result.FromRestartedWorker();
        Assert.True(restarted.AfterRestart);
        Assert.Equal(changed, restarted.FilesChanged);                    // the same answer, every row as it was
        Assert.Equal(result.Items, restarted.Items);
        Assert.Equal(result.State, restarted.State);
        Assert.Equal(result.Summary, restarted.Summary);
    }

    [Theory]
    [InlineData("refused_files_changed", true)]
    [InlineData("refused_words_only", false)]
    [InlineData("refused_restart_other", false)]
    [InlineData("refused", false)]
    public async Task A_refusal_says_the_files_changed_only_by_its_restart_field(string mode, bool changed)
    {
        using var client = await Start(mode);
        var e = await Assert.ThrowsAsync<WorkerRefusedException>(() => client.CheckSiteAsync(Site, Facts));
        Assert.Equal(changed, e.FilesChanged);
        Assert.False(client.IsStopped);                                    // a refusal leaves the worker serving
    }

    /// <summary>Stopped between requests: the request it is answering gets its answer first, and it never answers
    /// again (a later request is refused as stopped, never sent).</summary>
    [Fact]
    public async Task A_worker_stopped_between_requests_answers_the_request_it_holds_first()
    {
        using var client = await Start("slow", TimeSpan.FromSeconds(30));
        var check = client.CheckSiteAsync(Site, Facts);                    // 1.5 s or more to answer
        await Task.Delay(200);
        var waiting = client.CheckSiteAsync(Site, Facts);                  // queued behind it before the stop came
        await Task.Delay(100);
        var stop = client.StopBetweenRequestsAsync("Gordium's files changed");
        Assert.False(check.IsCompleted);
        Assert.Equal(Verdict.Complies, Assert.Single((await check).Items).Status);
        // the request already waiting is never sent to the worker being stopped: refused, its why the stop's
        var refused = await Assert.ThrowsAsync<WorkerStoppedException>(() => waiting.WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.Contains("Gordium's files changed", refused.Message, StringComparison.Ordinal);
        Assert.Equal("Gordium's files changed", client.StoppedBecause);
        await stop.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(client.IsStopped);
        var e = await Assert.ThrowsAsync<WorkerStoppedException>(() => client.CheckSiteAsync(Site, Facts));
        Assert.Contains("Gordium's files changed", e.Message, StringComparison.Ordinal);
    }

    /// <summary>A stop between requests asked while the request in flight then fails for its own reason (a cancel, a
    /// time-out): the worker is stopped for that reason, but the stop asked is still known, so a check waiting behind it
    /// restarts rather than showing "checker stopped" (GOD-189 round 5).</summary>
    [Fact]
    public async Task A_stop_asked_between_requests_is_known_after_the_request_in_flight_failed_first()
    {
        using var client = await Start("hang");
        using var cancel = new CancellationTokenSource();
        var check = client.CheckSiteAsync(Site, Facts, cancel: cancel.Token);
        await Task.Delay(200);
        var waiting = client.CheckSiteAsync(Site, Facts);
        await Task.Delay(100);
        var stop = client.StopBetweenRequestsAsync("Gordium's files changed");
        cancel.Cancel();                                                   // the request in flight fails first
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => check.WaitAsync(TimeSpan.FromSeconds(30)));
        await Assert.ThrowsAsync<WorkerStoppedException>(() => waiting.WaitAsync(TimeSpan.FromSeconds(30)));
        await stop.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.NotEqual("Gordium's files changed", client.StoppedBecause);   // stopped for the cancel
        Assert.True(client.StopAskedFor("Gordium's files changed"));
        Assert.False(client.StopAskedFor("something else"));
    }

    /// <summary>A worker stopped while it publishes a law (its fresh compile, a child process: rule_format/published.py)
    /// takes the child with it, where the tree can be walked: not behind Windows' venv launcher, whose job ends the real
    /// Python the moment the launcher is killed, before its children can be found. A child left so writes nothing (the
    /// worker writes the certificate from its answer) and holds no lock (the worker's own is taken at once, its owner
    /// gone: published._lock); it ends when its compile does.</summary>
    [Fact]
    public async Task A_worker_stopped_between_requests_stops_the_processes_it_started()
    {
        var pidFile = Path.Combine(Path.GetTempPath(), $"gordium_child_{Guid.NewGuid():N}.txt");
        try
        {
            var client = await WorkerClient.StartAsync(Env.Fake("publishing", record: pidFile));
            var said = File.ReadAllText(pidFile).Split(' ');
            using var child = Process.GetProcessById(int.Parse(said[0], System.Globalization.CultureInfo.InvariantCulture));
            Assert.False(child.HasExited);
            await client.StopBetweenRequestsAsync("Gordium's files changed").WaitAsync(TimeSpan.FromSeconds(30));
            Assert.True(client.IsStopped);
            if (said[1] == "0")
                Assert.True(child.WaitForExit(20_000), "the worker's child process was left running");
            else if (!child.HasExited)
                child.Kill();                                              // the launcher's case: the test's own
            client.Dispose();                                              // twice: harmless
        }
        finally
        {
            File.Delete(pidFile);
        }
    }
}
