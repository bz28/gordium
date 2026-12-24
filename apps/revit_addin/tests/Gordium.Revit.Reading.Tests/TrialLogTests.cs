using System.Text.Json;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The trial's results log kept to a size (Linear GOD-187: it grew to 16 GB): it rolls over to one previous
/// file at its cap, no line is ever lost (two writers at once, a roll that fails), and each check's whole answer is kept
/// beside its workbook, pruned with the newest checks' files, the latest always found.</summary>
[Collection(nameof(TrialLogTests))]                  // the roll-failed note is said once per session: one test at a time
public sealed class TrialLogTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"gordium_triallog_{Guid.NewGuid():N}");

    public TrialLogTests()
    {
        Directory.CreateDirectory(_folder);
        TrialLog.ForgetRollFailed();
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Log => Path.Combine(_folder, "results.jsonl");

    private static string[] Lines(string path) => File.Exists(path) ? File.ReadAllLines(path) : [];

    [Fact]
    public void The_cap_is_64_MB_and_the_previous_file_sits_beside_the_log()
    {
        Assert.Equal(64L * 1024 * 1024, TrialLog.MaxBytes);
        Assert.Equal(Path.Combine(_folder, "results.previous.jsonl"), TrialLog.PreviousPath(Log));
    }

    [Fact]
    public void A_line_past_the_cap_rolls_the_log_over_keeping_one_previous_file()
    {
        var line = new string('a', 99);                                     // 100 bytes with its newline
        for (var i = 0; i < 3; i++)
            TrialLog.Append(Log, line, maxBytes: 300);
        Assert.Equal(300, new FileInfo(Log).Length);                       // at the cap exactly: not rolled
        Assert.False(File.Exists(TrialLog.PreviousPath(Log)));
        TrialLog.Append(Log, "b", maxBytes: 300);                          // past it: rolled first, then written
        Assert.Equal(["b"], Lines(Log));
        Assert.Equal(3, Lines(TrialLog.PreviousPath(Log)).Length);
        for (var i = 0; i < 3; i++)
            TrialLog.Append(Log, line, maxBytes: 300);                     // rolls again: the oldest file gone
        Assert.Equal(["b", line, line], Lines(TrialLog.PreviousPath(Log)));
        Assert.Equal([line], Lines(Log));
        Assert.False(File.Exists(Path.Combine(_folder, "results.previous.previous.jsonl")));
    }

    [Fact]
    public void A_log_already_three_times_the_cap_keeps_at_most_the_cap_from_a_line_s_start()
    {
        // a log written before the cap (16 GB on the trial laptop): 3,000 bytes of 7-byte lines against a 1,000 cap
        var old = Enumerable.Range(0, 429).Select(i => $"l{i:00000}").ToList();
        File.WriteAllText(Log, string.Join("\n", old) + "\n");
        Assert.Equal(3003, new FileInfo(Log).Length);
        TrialLog.Append(Log, "new", maxBytes: 1000);
        var previous = TrialLog.PreviousPath(Log);
        Assert.True(new FileInfo(previous).Length <= 1000);
        var kept = Lines(previous);
        // whole lines only, the newest ones, ending with the old log's last line; nothing else left beside it
        Assert.All(kept, l => Assert.Contains(l, old));
        Assert.Equal(old[^kept.Length..], kept);
        Assert.Equal(1000 / 7, kept.Length);
        Assert.Equal(["new"], Lines(Log));
        Assert.Equal(["results.jsonl", "results.previous.jsonl"],
                     Directory.GetFiles(_folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_cut_that_starts_exactly_on_a_line_keeps_that_line()
    {
        // 10 lines of 10 bytes, cap 50: the last 50 bytes are exactly the last 5 lines
        var old = Enumerable.Range(0, 10).Select(i => $"line_{i:0000}").ToList();
        File.WriteAllText(Log, string.Join("\n", old) + "\n");
        TrialLog.Append(Log, "new", maxBytes: 50);
        Assert.Equal(old[5..], Lines(TrialLog.PreviousPath(Log)));
    }

    [Fact]
    public void A_line_bigger_than_the_cap_is_still_written()
    {
        var big = new string('x', 1000);
        TrialLog.Append(Log, big, maxBytes: 300);                          // an empty log is never rolled
        TrialLog.Append(Log, big, maxBytes: 300);
        Assert.Equal([big], Lines(Log));
        Assert.Equal([big], Lines(TrialLog.PreviousPath(Log)));
    }

    [Fact]
    public void Lines_written_at_once_from_many_threads_are_all_kept_whole_across_a_roll()
    {
        // 400 lines of 73 bytes with their newlines (29,200) against a 20,000-byte cap: one roll while eight threads write
        var lines = Enumerable.Range(0, 400).Select(i => $"{{\"n\":\"{i:000}\",\"pad\":\"{new string('p', 52)}\"}}").ToList();
        Assert.All(lines, l => Assert.Equal(72, l.Length));
        Parallel.ForEach(lines, new ParallelOptions { MaxDegreeOfParallelism = 8 }, l => TrialLog.Append(Log, l, maxBytes: 20_000));
        Assert.True(File.Exists(TrialLog.PreviousPath(Log)));
        var kept = Lines(TrialLog.PreviousPath(Log)).Concat(Lines(Log)).ToList();
        // every line there once, whole (none cut, interleaved, dropped or written twice)
        Assert.All(kept, l => JsonDocument.Parse(l).Dispose());
        Assert.Equal(lines.Order(StringComparer.Ordinal), kept.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_roll_that_fails_still_writes_the_line_and_says_so_once()
    {
        TrialLog.Append(Log, "first", maxBytes: 10);
        // the move refused (here: a folder holding a file where the previous file goes, on every system; in the trial,
        // the file open in another program)
        var blocker = TrialLog.PreviousPath(Log);
        Directory.CreateDirectory(blocker);
        File.WriteAllText(Path.Combine(blocker, "x"), "");
        TrialLog.Append(Log, "second", maxBytes: 10);
        TrialLog.Append(Log, "third", maxBytes: 10);
        Directory.Delete(blocker, recursive: true);
        var lines = Lines(Log);
        Assert.Equal("first", lines[0]);
        using (var said = JsonDocument.Parse(lines[1]))
            Assert.Equal("log_roll_failed", said.RootElement.GetProperty("what").GetString());
        Assert.Equal(["second", "third"], lines[2..]);                    // said once, every line kept
        TrialLog.Append(Log, "fourth", maxBytes: 10);                       // free again: rolled at the next line
        Assert.Equal(["fourth"], Lines(Log));
    }

    [Fact]
    public void A_check_s_answer_is_kept_beside_its_workbook_and_the_latest_is_always_found()
    {
        var reports = Path.Combine(_folder, "reports");
        string? latest = null;
        for (var i = 1; i <= 8; i++)
        {
            // as the pane's check does: its workbook path prepared (the older checks pruned), then its answer kept
            var report = ExcelExport.Prepare(reports, new DateTime(i));
            latest = TrialLog.KeepAnswer($"{{\"check\":{i}}}", report, reports, DateTime.Now);
            Assert.Equal(Path.Combine(reports, $"check_{i}.answer.json"), latest);
        }
        Assert.Equal("{\"check\":8}", File.ReadAllText(latest!));
        var answers = Directory.GetFiles(reports, "*.answer.json").Select(Path.GetFileName).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(Enumerable.Range(4, 5).Select(i => $"check_{i}.answer.json"), answers);    // the newest five checks
    }

    [Fact]
    public void A_check_with_no_workbook_keeps_its_answer_as_a_new_check_s_and_none_when_it_can_t_be_written()
    {
        var reports = Path.Combine(_folder, "reports");
        var at = new DateTime(2026, 12, 24, 3, 0, 0);
        Assert.Equal(Path.Combine(reports, $"check_{at.Ticks}.answer.json"), TrialLog.KeepAnswer("{}", null, reports, at));
        // a folder that is a file: nothing written, so the caller keeps the answer in the line itself
        var blocked = Path.Combine(_folder, "a_file");
        File.WriteAllText(blocked, "");
        Assert.Null(TrialLog.KeepAnswer("{}", null, blocked, at));
    }

    [Fact]
    public void The_add_in_keeps_the_answer_in_a_file_and_logs_through_the_rolling_log()
    {
        var addin = Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin");
        var check = File.ReadAllText(Path.Combine(addin, "CheckProject.cs"));
        Assert.Contains("log[\"answer_file\"] = kept;", check, StringComparison.Ordinal);
        Assert.DoesNotContain("log[\"answer\"] = result.Raw.GetRawText();", check, StringComparison.Ordinal);
        // the pane's Details names the answer's own file (review round 2)
        Assert.Contains("return new Ran(prepared, result, words, full, model, kept);", check, StringComparison.Ordinal);
        Assert.Contains("? $\"Every row: {file}. The answer: {answer}. The request: {Trial.LogPath()}\"", check, StringComparison.Ordinal);
        var trial = File.ReadAllText(Path.Combine(addin, "Trial.cs"));
        Assert.Contains("TrialLog.Append(LogPath(), ", trial, StringComparison.Ordinal);
        Assert.DoesNotContain("AppendAllText", trial, StringComparison.Ordinal);
    }
}
