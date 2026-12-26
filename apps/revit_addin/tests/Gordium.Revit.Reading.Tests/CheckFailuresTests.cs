using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The check's waiting and failure states (UI polish changes 12 to 16, 39), Revit-free: progress as three
/// steps; one message per failure, each saying nothing was checked and never showing the technical words; the time-out
/// on silence with "Try again with more time" doubling it; the read failure in the pane, never a dialog; the slim stale
/// banner with its counts in the past tense.</summary>
public sealed class CheckFailuresTests
{
    private const string Details = "WorkerTimeoutException: The Gordium checker said nothing for 60 s (logged to C:\\x\\results.jsonl)";

    [Fact]
    public void Each_failure_has_its_own_message_and_none_shows_the_technical_words()
    {
        var all = new (Exception E, FailureKind Kind, FailureAction Action)[]
        {
            (new WorkerTimeoutException("t") { Limit = TimeSpan.FromSeconds(60), Silent = true, Command = "check_site" }, FailureKind.TookTooLong, FailureAction.TryAgainWithMoreTime),
            // review round 4: a checker that didn't start isn't a long check: plain Try again
            (new WorkerTimeoutException("t") { Limit = TimeSpan.FromSeconds(60), Command = "hello" }, FailureKind.CheckerStopped, FailureAction.TryAgain),
            // review round 5: another request (the read's question) or none named: stopped answering, plain Try again
            (new WorkerTimeoutException("t") { Limit = TimeSpan.FromSeconds(60), Command = "objects.left_out" }, FailureKind.CheckerStopped, FailureAction.TryAgain),
            (new WorkerExitedException("e", 1, ""), FailureKind.CheckerStopped, FailureAction.TryAgain),
            (new WorkerStoppedException("s"), FailureKind.CheckerStopped, FailureAction.TryAgain),
            (new WorkerProtocolException("p"), FailureKind.Unreadable, FailureAction.TryAgain),
            (new WorkerRefusedException("check_site", "facts: zone is missing", null), FailureKind.Refused, FailureAction.TryAgain),
            (new WorkerRefusedException("check_site", "KeyError: 'x'", "Traceback (most recent call last): ..."), FailureKind.CheckerStopped, FailureAction.TryAgain),
            (new InvalidOperationException("boom"), FailureKind.Other, FailureAction.TryAgain),
        };
        var titles = new HashSet<string>();
        foreach (var (e, kind, action) in all)
        {
            var f = CheckFailures.Of(e, Details);
            Assert.Equal(kind, f.Kind);
            Assert.Equal(action, f.Action);
            Assert.Equal(Details, f.Details);                                           // only behind Copy details
            foreach (var shown in new[] { f.Title, f.Safety, f.Words, f.Next ?? "" })
            {
                Assert.DoesNotContain("Exception", shown, StringComparison.Ordinal);    // change 14: no raw text
                Assert.DoesNotContain("results.jsonl", shown, StringComparison.Ordinal);
                Assert.DoesNotContain("Traceback", shown, StringComparison.Ordinal);
            }
            // the redesign's "Errors and empty states": the safety line first, every one saying nothing was checked, so
            // nothing passes or fails; the cause after it, never saying it again
            Assert.StartsWith("Nothing was checked, so nothing here passes or fails.", f.Safety, StringComparison.Ordinal);
            Assert.DoesNotContain("othing was checked", f.Words, StringComparison.Ordinal);
            titles.Add(f.Title);
        }
        Assert.Equal(8, titles.Count);                                                  // one per cause (the crashes, the start and a stopped answer differ)
        Assert.Equal("Gordium's checker didn't start", CheckFailures.Of(all[1].E, Details).Title);
        Assert.Equal("Gordium's checker stopped answering", CheckFailures.Of(all[2].E, Details).Title);
        Assert.Equal("Gordium's checker stopped answering", CheckFailures.Of(new WorkerTimeoutException("t"), Details).Title);
        Assert.DoesNotContain("Large models", CheckFailures.Of(all[1].E, Details).Next, StringComparison.Ordinal);
        var timeout = CheckFailures.Of(all[0].E, Details);
        Assert.Equal("The check took too long", timeout.Title);
        Assert.Equal("Gordium stopped waiting after 60 seconds without a word from the checker. Large models can need longer.", timeout.Words);
        Assert.Equal("Nothing was checked, so nothing here passes or fails. Your model wasn't changed.", timeout.Safety);
        Assert.Equal("Try again with more time", timeout.ActionWords);
        Assert.Equal("The checker couldn't use what was sent", CheckFailures.Of(all[6].E, Details).Title);
        // PR #653: zoning's rules not used until a restart, or while re-validated: what to do, never "fix what it says"
        foreach (var start in CheckFailures.RestartWords)
        {
            var restart = CheckFailures.Of(new WorkerRefusedException("check_site", start + ": close and reopen Revit (or Rhino) to check "
                                                                      + "with them. The zoning rules (R-1b.yaml) weren't used (a.yaml)", null), Details);
            Assert.Equal("Gordium's rules need a restart", restart.Title);
            Assert.Equal("Close and reopen Revit, then run the check again.", restart.Next);
            Assert.Equal(FailureAction.None, restart.Action);
            Assert.Equal(start + ", so it didn't use the zoning rules.", restart.Words);       // never cut mid-word
            Assert.Equal(CheckFailures.NothingChecked, restart.Safety);           // a refusal: no claim about the model
        }
        var again = CheckFailures.Of(new WorkerRefusedException("check_site", "Rules being re-validated: the zoning rules (R-1b.yaml) are "
                                                                + "validated before they are used, and Gordium is validating them again now. "
                                                                + "Run the check again in a few minutes: no certificate at x", null), Details);
        Assert.Equal("Gordium is re-validating its rules", again.Title);
        Assert.Equal("In a few minutes, run the check again.", again.Next);
        Assert.Equal("The zoning rules are being validated again before Gordium uses them.", again.Words);   // never cut mid-word
        Assert.Equal(FailureAction.TryAgain, again.Action);
        Assert.DoesNotContain("Fix what it says", again.Next, StringComparison.Ordinal);
        Assert.Equal("Facts: zone is missing.", CheckFailures.Of(all[6].E, Details).Words);
        // the checker refused what the read sent: the read may have written, so no claim about the model
        Assert.Equal(CheckFailures.NothingChecked, CheckFailures.Of(all[6].E, Details).Safety);
        Assert.Equal(CheckFailures.NothingChecked, CheckFailures.Of(all[5].E, Details).Safety);   // an answer it can't trust: no claim either
    }

    [Fact]
    public void The_readers_own_refusal_is_the_cards_cause_never_try_again_or_support()
    {
        // live eval 2026-12-25 (GOD-218): a marker moved off the Toposolid refused the check, and the pane said only
        // "Revit stopped the read... send the details to support"; the marker's place, its id and the fix were in the log
        const string why = "a grade marker stands where the ground's height isn't known: the one at (-46.86, 4.04; element id " +
                           "376118) (ft, shared coordinates): no ground is drawn where the marker stands: move it onto the " +
                           "Toposolid, or delete it. Each marker's height is read from the ground under it, never its own (a " +
                           "marker copied or moved keeps the height it was placed at)";
        foreach (var e in new Exception[] { new ReadRefusedException(why), new AggregateException(new ReadRefusedException(why)),
                                            new InvalidOperationException("wrapped", new ReadRefusedException(why)) })
        {
            var card = CheckFailures.OfRead(e, Details);
            Assert.Equal(FailureKind.ReadFailed, card.Kind);
            Assert.Equal("Gordium couldn't read the model", card.Title);
            Assert.Equal(DetailPages.Sentence(why), card.Words);                 // whole: the place, the id, the fix
            Assert.StartsWith("A grade marker stands where", card.Words, StringComparison.Ordinal);
            Assert.Contains("move it onto the Toposolid, or delete it", card.Words, StringComparison.Ordinal);
            Assert.DoesNotContain("support", card.Words + card.Next, StringComparison.OrdinalIgnoreCase);
            Assert.StartsWith("Fix what it says, then ", card.Next, StringComparison.Ordinal);
            Assert.Equal(CheckFailures.Safe, card.Safety);                       // nothing checked: no pass, no fail
        }
        // nothing in the model to fix: the refusal's own next step, never "Fix what it says"
        var again = CheckFailures.OfRead(new ReadRefusedException("the model changed between Gordium's two reads of it (phases), so nothing was sent")
            { Next = "Run the check again (the button at the top of the pane)." }, Details);
        Assert.Equal("Run the check again (the button at the top of the pane).", again.Next);
        // any other read failure keeps the general card
        Assert.Equal("Revit stopped the read, so nothing was sent to the checker.",
                     CheckFailures.OfRead(new InvalidOperationException("Revit"), Details).Words);
    }

    [Fact]
    public void The_read_failure_the_closed_project_and_a_busy_revit_say_what_to_do()
    {
        var read = CheckFailures.ReadFailed(Details);
        Assert.Equal("Gordium couldn't read the model", read.Title);
        Assert.Equal("Revit stopped the read, so nothing was sent to the checker.", read.Words);
        Assert.Equal(CheckFailures.Safe, read.Safety);
        Assert.Equal(FailureAction.TryAgain, read.Action);
        var closed = CheckFailures.Closed();
        Assert.Equal("The project was closed", closed.Title);
        // the form alone open (the ribbon's Project details) closes with nothing checked yet: never "again" (review round
        // 2 of PR #540)
        Assert.Equal("The project was closed before the check finished. Open it and run a check.", closed.Words);
        Assert.Equal(CheckFailures.NothingChecked, closed.Safety);                     // never a claim about a closed model
        Assert.Equal(FailureAction.None, closed.Action);                                // nothing to try until it's open
        Assert.Null(closed.ActionWords);
        Assert.Equal("Revit was busy and didn't start the check", CheckFailures.NotStarted(Details).Title);
        // after the read (review after 4077716d): the check did start; nothing of it shown, never a pass
        var after = CheckFailures.NotStarted(Details, afterRead: true);
        Assert.Equal("Revit was busy and didn't show the check's answer", after.Title);
        Assert.Equal(CheckFailures.NothingChecked, after.Safety);                      // nothing of it shown: no pass, no fail
        Assert.Equal(FailureAction.TryAgain, after.Action);
        // review round 5: the read waits for the checker too; its failures there are the checker's, never Revit's read
        Assert.Equal("Gordium's checker didn't start", CheckFailures.OfRead(new WorkerTimeoutException("t") { Command = "hello" }, Details).Title);
        Assert.Equal(FailureKind.CheckerStopped, CheckFailures.OfRead(new AggregateException(new WorkerExitedException("e", 1, "")), Details).Kind);
        Assert.Equal(FailureKind.ReadFailed, CheckFailures.OfRead(new InvalidOperationException("Revit"), Details).Kind);
        // review round 6: the worker that couldn't be started, and a malformed left-out answer, are the checker's too
        Assert.NotEqual(FailureKind.ReadFailed, CheckFailures.OfRead(new WorkerUnavailableException("no clone"), Details).Kind);
        // review round 7: as thrown, with the start's own error inside it, and a non-JSON answer with its JsonException
        // inside: the worker's failure is found from the outside in, never dug past
        var notStarted = CheckFailures.OfRead(new WorkerUnavailableException("x", new InvalidOperationException("no pyproject")), Details);
        Assert.Equal("Gordium's checker didn't start", notStarted.Title);
        var notJson = new WorkerProtocolException("not JSON", new System.Text.Json.JsonException("bad"));
        Assert.Equal(FailureKind.Unreadable, CheckFailures.OfRead(notJson, Details).Kind);
        Assert.Equal(FailureKind.Unreadable, CheckFailures.Of(new AggregateException(notJson), Details).Kind);
        Assert.Equal(FailureKind.Unreadable, CheckFailures.Of(Task.FromException(notJson).Exception!, Details).Kind);
        // review round 8: the start's failure is wrapped where the worker task is made, so the check's own wait (no
        // read question asked) gets the same card
        var run = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "CheckRun.cs"));
        Assert.Contains("return Started(Trial.WorkerAsync());", run, StringComparison.Ordinal);
        Assert.Contains("catch (Exception e) when (e is not WorkerException and not OperationCanceledException)", run, StringComparison.Ordinal);
        var client = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Worker", "WorkerClient.cs"));
        Assert.Contains("throw new WorkerUnavailableException($\"The Gordium checker couldn't be started with", client, StringComparison.Ordinal);
        var answered = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "CheckProject.cs"));
        Assert.Contains("var why = sent.Exception is { } failed ? CheckFailures.Unwrap(failed)", answered, StringComparison.Ordinal);
        var objects = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["id"] = "a" });
        var bad = Assert.Throws<WorkerProtocolException>(() => WorkerLeftOut.Read(objects, System.Text.Json.JsonDocument.Parse("[]").RootElement,
                                                                                  System.Text.Json.JsonDocument.Parse("[]").RootElement));
        Assert.Equal(FailureKind.Unreadable, CheckFailures.OfRead(bad, Details).Kind);
        var started = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "CheckProject.cs"));
        Assert.Contains("throw new WorkerUnavailableException(", started, StringComparison.Ordinal);
        // change 16: the read failure is in the pane, never a dialog that blocks Revit
        var check = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "CheckProject.cs"));
        Assert.Contains("ResultsPane.Failed(CheckFailures.OfRead(e, ", check, StringComparison.Ordinal);
        Assert.DoesNotContain("TaskDialog.Show(Title, clear + $\"Nothing was checked", check, StringComparison.Ordinal);
    }

    [Fact]
    public void More_time_doubles_the_silence_up_to_a_ceiling()
    {
        Assert.Equal(TimeSpan.FromSeconds(60), CheckFailures.FirstSilence);
        Assert.Equal(TimeSpan.FromSeconds(120), CheckFailures.More(CheckFailures.FirstSilence));
        Assert.Equal(TimeSpan.FromMinutes(16), CheckFailures.More(TimeSpan.FromMinutes(12)));
        // review round 1: a ceiling on the whole check, whatever the checker says meanwhile
        Assert.Equal(TimeSpan.FromMinutes(10), CheckFailures.Ceiling(TimeSpan.FromSeconds(60)));
        Assert.Equal(TimeSpan.FromMinutes(20), CheckFailures.Ceiling(TimeSpan.FromSeconds(120)));
        var check = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Reading", "ProjectCheck.cs"));
        Assert.Contains("total: silence is { } s ? CheckFailures.Ceiling(s) : null", check, StringComparison.Ordinal);
        Assert.StartsWith("Gordium stopped waiting after 2 minutes",
                          CheckFailures.Of(new WorkerTimeoutException("t") { Limit = TimeSpan.FromSeconds(120), Command = "check_site" }, "").Words, StringComparison.Ordinal);
        // the add-in sends the check with the silence and doubles it on "Try again with more time"
        var run = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "CheckRun.cs"));
        Assert.Contains("Silence, new Said(", run, StringComparison.Ordinal);
        Assert.Contains("internal static void MoreTime() => Silence = CheckFailures.More(Silence);", run, StringComparison.Ordinal);
    }

    [Fact]
    public void Progress_is_three_steps_with_the_reads_seconds_and_a_note_after_forty_seconds()
    {
        var reading = CheckSteps.Of(CheckStage.Reading, null, TimeSpan.Zero);
        Assert.Equal([CheckSteps.Read, CheckSteps.Check, CheckSteps.Show], reading.Select(s => s.Words));
        Assert.Equal([StepState.Running, StepState.Waiting, StepState.Waiting], reading.Select(s => s.State));
        var checking = CheckSteps.Of(CheckStage.Checking, TimeSpan.FromSeconds(2.4), TimeSpan.FromSeconds(34.9));
        Assert.Equal([StepState.Done, StepState.Running, StepState.Waiting], checking.Select(s => s.State));
        Assert.Equal(["2 s", "34 s", null], checking.Select(s => s.Time));
        Assert.Equal(CheckSteps.ReadingNote, CheckSteps.Note(CheckStage.Reading, TimeSpan.Zero));
        Assert.Equal(CheckSteps.KeepWorking, CheckSteps.Note(CheckStage.Checking, TimeSpan.FromSeconds(39)));
        Assert.EndsWith(CheckSteps.Long, CheckSteps.Note(CheckStage.Checking, TimeSpan.FromSeconds(40)), StringComparison.Ordinal);
    }

    [Fact]
    public void Stale_counts_are_in_the_past_tense()
    {
        Assert.Equal("1 rule failed · 132 needed review · 1 complied",
                     ResultViews.SummaryPast(UxAnswers.Each([Verdict.DoesNotComply, .. Enumerable.Repeat(Verdict.NeedsReview, 132), Verdict.Complies])));
        Assert.Equal("1 rule wasn't checked yet · 2 didn't apply",
                     ResultViews.SummaryPast(UxAnswers.Each([Verdict.NotChecked, Verdict.NotApplicable, Verdict.NotApplicable])));
        Assert.Equal("Does not comply (at 14:32)", PaneWords.StaleState("Does not comply", new DateTime(2026, 11, 22, 14, 32, 0)));
    }

    /// <summary>Live eval of #592 (2026-12-25): out of date with zoning not checked, Details' past counts said "1 wasn't
    /// checked yet" where the verdict line says "Zoning: not checked". A whole book not checked is named by its own line,
    /// as the verdict line (CalmPane.CountLine) names it; other rules not checked are still counted. Fails without the fix
    /// (the book counted as a rule).</summary>
    [Fact]
    public void Stale_counts_name_a_book_not_checked_as_the_verdict_line_does()
    {
        string[] books = [ZoningSwitch.NotChecked];
        Assert.Equal("1 rule failed · 2 needed review · Zoning: not checked",
                     ResultViews.SummaryPast(UxAnswers.Each([Verdict.DoesNotComply, Verdict.NeedsReview, Verdict.NeedsReview, Verdict.NotChecked]), books));
        Assert.Equal("1 rule failed · 1 wasn't checked yet · Zoning: not checked",
                     ResultViews.SummaryPast(UxAnswers.Each([Verdict.DoesNotComply, Verdict.NotChecked, Verdict.NotChecked]), books));
        Assert.Equal("Zoning: not checked", ResultViews.SummaryPast(UxAnswers.Each([Verdict.NotChecked]), books));
        // review round 1: the book beside the open counts, before the settled ones (as CalmPane.CountLine and DetailsLine)
        Assert.Equal("1 rule needed review · Zoning: not checked · 1 complied · 1 didn't apply",
                     ResultViews.SummaryPast(UxAnswers.Each([Verdict.NeedsReview, Verdict.NotChecked, Verdict.Complies, Verdict.NotApplicable]), books));
        Assert.Equal("Zoning: not checked · 1 rule complied",
                     ResultViews.SummaryPast(UxAnswers.Each([Verdict.NotChecked, Verdict.Complies]), books));
        // no book not checked: as before
        Assert.Equal("1 rule wasn't checked yet · 2 didn't apply",
                     ResultViews.SummaryPast(UxAnswers.Each([Verdict.NotChecked, Verdict.NotApplicable, Verdict.NotApplicable]), []));
    }

    /// <summary>The redesign's "Errors and empty states" (Ben approved 2026-12-19): a check that stopped has its own grey
    /// stopped icon, never the "?" of needs review (an error is not a result); the card says the safety line first, then
    /// the cause, then one primary button, Copy details a link.</summary>
    [Fact]
    public void A_stopped_check_has_its_own_grey_icon_and_says_the_safety_line_first()
    {
        var stopped = StatusLook.GlyphOf(PanelStatus.Stopped);
        Assert.NotEqual(StatusLook.GlyphOf(PanelStatus.Review).Mark, stopped.Mark);
        Assert.Null(stopped.Fill);                                                    // drawn open, never a verdict's disc
        Assert.Equal(PanelTokens.StatusNa, StatusLook.Colour(PanelStatus.Stopped));    // grey, never amber, never green
        Assert.Equal(PanelTokens.StatusNaFill, StatusLook.ChipBackground(PanelStatus.Stopped));
        Assert.Equal("Stopped: nothing was checked", StatusLook.Word(PanelStatus.Stopped));
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsView.cs")).Replace("\r\n", "\n", StringComparison.Ordinal);
        var failed = Between(view, "    internal void Failed(CheckFailure? failure)", "\n    }\n");
        Assert.Contains("Banner(PanelStatus.Stopped, ", failed, StringComparison.Ordinal);
        Assert.DoesNotContain("PanelStatus.Review", failed, StringComparison.Ordinal);
        var safety = failed.IndexOf("Text = failure.Safety", StringComparison.Ordinal);
        var cause = failed.IndexOf("Text = failure.Words", StringComparison.Ordinal);
        Assert.True(safety > 0 && cause > safety, "the safety line before the cause");
        Assert.Contains("var copy = CauseCardsView.Link(CheckFailures.CopyDetails, ", failed, StringComparison.Ordinal);   // one primary: Copy details a link
        Assert.Equal(1, failed.Split("CauseCardsView.Primary(").Length - 1);
    }

    /// <summary>The redesign's "Check running": the bar fills by step (a step done whole, the one running half), never a
    /// spinner with no end and never full while a step is to come.</summary>
    [Fact]
    public void The_progress_bar_fills_by_step_and_never_full_before_the_end()
    {
        var reading = CheckSteps.Filled(CheckSteps.Of(CheckStage.Reading, null, TimeSpan.Zero));
        var checking = CheckSteps.Filled(CheckSteps.Of(CheckStage.Checking, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30)));
        Assert.Equal(1.0 / 6, reading, 6);
        Assert.Equal(0.5, checking, 6);
        Assert.True(reading < checking && checking < 1);
        // the same however long a step takes: by step, never by time
        Assert.Equal(checking, CheckSteps.Filled(CheckSteps.Of(CheckStage.Checking, TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(9))));
        Assert.Equal(0, CheckSteps.Filled([]));
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsView.cs"));
        Assert.Contains("Value = CheckSteps.Filled(CheckSteps.Of(_stage, _readTook, checking))", view, StringComparison.Ordinal);
        Assert.DoesNotContain("IsIndeterminate = true", view, StringComparison.Ordinal);
    }

    private static string Between(string text, string from, string to)
    {
        var start = text.IndexOf(from, StringComparison.Ordinal);
        Assert.True(start >= 0, from);
        var end = text.IndexOf(to, start, StringComparison.Ordinal);
        return text[start..(end < 0 ? text.Length : end)];
    }
}
