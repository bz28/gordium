using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>GOD-6 PR 2's Revit layer, pinned in its source (it builds only on Windows with Revit): the check's read
/// runs in slices through the pane's queue (SlicedRead, tested in SlicedReadTests), each queued behind Revit's own work;
/// the read's own changes are never counted as the architect's; Cancel lets the read go at once; the edit count is kept
/// when the copy ends; the request is made off Revit's thread from what was copied, and nothing after the copy calls
/// Revit (a curved lot line's points worked out during the read: LotCurvePointsTests); the read in slices is the read
/// in one go (one iterator, run to its end by both).</summary>
public sealed class ReadWithoutFreezingTests
{
    private static string Addin(string file) =>
        File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", file)).Replace("\r\n", "\n");

    private static string Between(string text, string from, string to)
    {
        var a = text.IndexOf(from, StringComparison.Ordinal);
        Assert.True(a >= 0, $"not found: {from}");
        var b = text.IndexOf(to, a + from.Length, StringComparison.Ordinal);
        return text[a..(b < 0 ? text.Length : b)];
    }

    [Fact]
    public void The_read_in_one_go_and_the_read_in_slices_are_the_same_code()
    {
        var outside = Addin("RevitRead.cs");
        Assert.Contains("foreach (var _ in Slices(doc, version, vertexTolerance, 0, m => read = m))", outside);
        var inside = Addin("RevitInterior.cs");
        Assert.Contains("foreach (var _ in Slices(doc, m => read = m))", inside);
        Assert.Contains("foreach (var _ in ReadSlices(doc, r => read = r))", inside);
        var copy = Between(Addin("CheckRead.cs"), "    private IEnumerable<string?> Copy()", "\n    }\n");
        // (PR 3: with what the last read keeps, and handing back what it read)
        Assert.Contains("RevitRead.Slices(_doc, _version, _tolerance, 0, m => outside = m, reuse, (id, r) => outsideRead[id] = r)", copy);
        Assert.Contains("RevitInterior.Slices(_doc, m => inside = m, insideReuse)", copy);
        // no try with a catch round a yield (C# forbids it) and no transaction open across one: every model change of
        // the read (the door swings, the enclosed areas, the gross areas) is inside one piece
        var slices = Between(inside, "    private static IEnumerable<string?> ReadSlices(", "\n    }\n");
        Assert.DoesNotMatch(@"\bnew (Sub)?Transaction(Group)?\(", slices);
        Assert.DoesNotMatch(@"\btry\b", slices);
    }

    [Fact]
    public void Each_slice_is_queued_behind_revits_own_work_and_a_cancelled_or_closed_read_sends_nothing()
    {
        var read = Addin("CheckRead.cs");
        // queued on the pane's thread at StepPriority (ahead of pending input), a hop that only posts to Revit's ExternalEvent,
        // raised once Revit is idle, after that input: never run again inside the queue's own run (ActionQueue runs what is
        // queued meanwhile), so Revit draws and takes clicks between slices
        Assert.Contains("private void Next() => ResultsPane.AfterInput(() => ResultsPane.Post(\"Read the model\", Slice, refused: () =>", read);
        var slice = Between(read, "    private void Slice(UIApplication ui)", "\n    }\n");
        Assert.True(slice.IndexOf("if (!CheckRun.Flow.IsCurrent(_check.Ticket) || !_doc.IsValidObject)", StringComparison.Ordinal)
                    < slice.IndexOf("_sliced.Step()", StringComparison.Ordinal));
        Assert.Contains("_check.End(\"cancelled\");", slice);
        // Cancel lets the read go at once (its kept geometry and its set-aside memos), on Revit's thread
        Assert.Contains("CheckRead.StopRunning();", Between(Addin("CheckRun.cs"), "    internal static void Cancel(", "\n    }\n"));
    }

    [Fact]
    public void The_reads_own_changes_are_never_counted_and_the_edit_count_is_kept_when_the_copy_ends()
    {
        var changed = Between(Addin("ResultsPane.cs"), "    internal static void OnDocumentChanged(", "\n    }\n");
        Assert.Contains("if (CheckRun.Reads(doc) && !CheckRead.InSlice)\n                CheckRun.Flow.Edited();", changed);
        var read = Addin("CheckRead.cs");
        Assert.Contains("() => CheckRun.Flow.Edits, () => Settled(doc), Budget,", read);
        var slice = Between(read, "    private void Slice(UIApplication ui)", "\n    }\n");
        var copied = slice.IndexOf("CheckRun.Flow.Copied(_check.Ticket);", StringComparison.Ordinal);
        Assert.True(copied > 0 && copied < slice.IndexOf("Task.Run(", StringComparison.Ordinal), "the count is kept before the request is made");
        // what changes with no transaction is compared at the read's start and end
        var settled = Between(read, "    internal static string Settled(Document doc)", "\n    }\n");
        foreach (var part in new[] { "DesignOption.GetActiveDesignOptionId(doc)", "doc.Phases", "WorksetKind.UserWorkset", "RevitLinkInstance", "GetLinkedFileStatus()" })
            Assert.Contains(part, settled);
    }

    [Fact]
    public void The_request_is_made_off_revits_thread_and_what_followed_the_read_runs_back_on_it()
    {
        var read = Addin("CheckRead.cs");
        var slice = Between(read, "    private void Slice(UIApplication ui)", "\n    }\n");
        Assert.Contains("return (Prepared: CheckProjectCommand.Prepare(outside, inside, worker, anyway, place), Seconds: took.Elapsed.TotalSeconds);", slice);
        Assert.Contains("app => Made(app, outside, made), refused: () => _check.Refused(\"the model's read\")", slice);
        var made = Between(read, "    private void Made(UIApplication ui,", "\n    }\n");
        Assert.Contains("CheckProjectCommand.AfterRead(ui, _doc, _check, _before, prepared);", made);
        Assert.Contains("CheckProjectCommand.ReadFailed(ui, _check, e, _before.Clear, _before.MarksAdded);", made);
        // a curved lot line's points worked out during the read, so nothing in the request's making calls Revit
        Assert.Contains("LotCurvePoints.Ready(c.Length, t => P(c.Evaluate(t, true)))", Addin("RevitRead.cs"));
        // the checker's start never waited for on Revit's thread
        var check = Addin("CheckProject.cs");
        var begin = Between(check, "    internal static void ReadAndSend(", "\n    }\n");
        // (only when the gate will ask it: with the districts known the read overlaps the start, review round 1)
        var wait = begin.IndexOf("if (!check.Anyway && !SetupRun.HasOptions && !check.Worker.IsCompleted)", StringComparison.Ordinal);
        Assert.True(wait >= 0 && wait < begin.IndexOf("SetupRun.Options(check.Worker, log, doc);", StringComparison.Ordinal));
        Assert.Contains("internal static bool HasOptions => _options is not null;", Addin("SetupFlow.cs"));
        Assert.DoesNotContain("ReadModel(", begin);
    }

    [Fact]
    public void What_follows_the_read_is_what_always_followed_it()
    {
        var after = Between(Addin("CheckProject.cs"), "    internal static void AfterRead(", "\n    }\n");
        // the street edge asked for again once, then read again in slices; never once cancelled
        Assert.Contains("if (!before.Again && CheckRun.Flow.IsCurrent(check.Ticket) && StreetEdges.NeedsNewPick(prepared))", after);
        Assert.Contains("CheckRead.Begin(doc, check, before with { Ask = ask, Again = true });", after);
        Assert.Contains("var shown = CheckRun.Flow.NothingSent(check.Ticket);", after);
        Assert.Contains("if (check.ReadEnded())\n                ResultsPane.AfterInput(() => ResultsPane.Post(\"Send the check\", _ => check.Send(request),\n                    refused: () => check.Refused(\"the check's send\")));", after);
    }
}
