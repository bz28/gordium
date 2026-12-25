using Gordium.Worker;

namespace Gordium.Revit.Reading;

// The check's waiting and failure states (UI polish changes 12 to 16; Ben approved 2026-11-23): progress as three
// steps; one message per failure, each saying what happened, what is safe, and what to do; no raw text anywhere on
// screen or in a tooltip (the exception and the log's path go only to "Copy details for support"); a time-out on the
// checker's silence, not on the whole check, with "Try again with more time". Revit-free and tested. The rule they keep:
// a failure shows no result of the check (nothing passes or fails), and says so.

/// <summary>What went wrong, as the pane tells it apart (strings.md, Errors).</summary>
public enum FailureKind
{
    /// <summary>The checker said nothing for the time limit, and was stopped.</summary>
    TookTooLong,

    /// <summary>The checker's process ended before answering.</summary>
    CheckerStopped,

    /// <summary>The checker answered something Gordium can't trust.</summary>
    Unreadable,

    /// <summary>The checker refused what was sent, with its reason.</summary>
    Refused,

    /// <summary>Reading the model in Revit failed: nothing was sent.</summary>
    ReadFailed,

    /// <summary>The project being checked was closed.</summary>
    ProjectClosed,

    /// <summary>Revit didn't run the check's next step (its ExternalEvent refused).</summary>
    NotStarted,

    /// <summary>Anything else.</summary>
    Other,
}

/// <summary>The card's main button.</summary>
public enum FailureAction { TryAgain, TryAgainWithMoreTime, None }

/// <summary>One failure as the pane shows it: a title, the safety line first (<see cref="Safety"/>: nothing was checked,
/// so nothing passes or fails; the model unchanged only when nothing was written), then the cause in plain words
/// (<paramref name="Words"/>), what to do, its one button, and the technical details (only on the clipboard through
/// "Copy details for support", never on screen). The redesign's "Errors and empty states" (Ben approved 2026-12-19).</summary>
public sealed record CheckFailure(FailureKind Kind, string Title, string Words, string? Next, FailureAction Action, string Details)
{
    /// <summary>The button's words.</summary>
    public string? ActionWords => Action switch
    {
        FailureAction.TryAgain => CheckFailures.TryAgain,
        FailureAction.TryAgainWithMoreTime => CheckFailures.MoreTime,
        _ => null,
    };

    /// <summary>The name of the project whose check failed, said in the pane's header (the design pass, screen 15: the
    /// error screen keeps the project's name on top), or null (the project closed: no name, never the last one's).</summary>
    public string? Project { get; init; }

    /// <summary>What Gordium had already written to the project before it failed (the makers' clear openings filled as
    /// drafts, or why they couldn't be: ClearPrefills.Head), shown on screen under the words, or null.</summary>
    public string? Done { get; init; }

    /// <summary>Whether the card may say the model wasn't changed: only for a failure before anything could be written,
    /// and never once the check wrote marks, drafts or a street edge (<see cref="CheckFailures.After"/>).</summary>
    public bool ModelUnchanged { get; init; }

    /// <summary>The safety line, said first on the card, in bold: <see cref="CheckFailures.Safe"/>, or
    /// <see cref="CheckFailures.NothingChecked"/> where the model may have been written to.</summary>
    public string Safety => SafetyLine ?? (ModelUnchanged ? CheckFailures.Safe : CheckFailures.NothingChecked);

    /// <summary>A safety line of the failure's own, in place of the two above, where neither is true (a project closed
    /// after its check finished: it was checked, and nothing failed; GOD-227).</summary>
    public string? SafetyLine { get; init; }
}

public static class CheckFailures
{
    /// <summary>The failure with what this check had already written to the project before it (<paramref name="done"/>:
    /// ClearPrefills.StatusLine's words, the marks added and the makers' clear openings filled as drafts), on screen in
    /// plain words (ClearPrefills.OnScreen: never Revit's exception text, change 14). A check that fails after the drafts
    /// were written still says so (review round 7 of the clear openings; PR 5 moved the failure from a dialog into the
    /// pane). When the check <paramref name="wrote"/> anything (marks, drafts, a street edge picked), the card never says
    /// "your model wasn't changed" (review after main 4077716d).</summary>
    public static CheckFailure After(this CheckFailure failure, string? done, bool wrote)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return failure with
        {
            ModelUnchanged = failure.ModelUnchanged && !wrote,
            Done = string.IsNullOrWhiteSpace(done) ? null : ClearPrefills.OnScreen(done.Trim()),
        };
    }

    /// <summary><see cref="Safe"/> without its claim about the model, for a check that may have written to it.</summary>
    public const string NothingChecked = "Nothing was checked, so nothing here passes or fails.";

    public const string TryAgain = "Try again";

    public const string MoreTime = "Try again with more time";

    public const string CopyDetails = "Copy details for support";

    /// <summary>What every failure says first when nothing was written to the model.</summary>
    public const string Safe = "Nothing was checked, so nothing here passes or fails. Your model wasn't changed.";

    /// <summary>The checker's failure, from the exception the wait ended with; <paramref name="details"/> is what Copy
    /// details puts on the clipboard (the exception and the log's path).</summary>
    public static CheckFailure Of(Exception e, string details)
    {
        ArgumentNullException.ThrowIfNull(e);
        ArgumentNullException.ThrowIfNull(details);
        return Unwrap(e) switch
        {
            // the worker couldn't be started at all (no Gordium folder, Python missing, Revit closing)
            WorkerUnavailableException => new(FailureKind.CheckerStopped, "Gordium's checker didn't start",
                "Gordium's checker couldn't be started.", "Restart Revit and try again; if it happens again, send the details to support.",
                FailureAction.TryAgain, details) { ModelUnchanged = true },
            // the checker didn't start (its hello timed out): more time for the check wouldn't help (review round 4)
            WorkerTimeoutException { Command: "hello" } => new(FailureKind.CheckerStopped, "Gordium's checker didn't start",
                "Gordium's checker didn't start in time.", "Try again; if it happens again, restart Revit, then send the details to support.",
                FailureAction.TryAgain, details) { ModelUnchanged = true },
            // any other request than the check itself (the read's question about what is left out): it stopped
            // answering; more time for the check wouldn't help either (review round 5)
            WorkerTimeoutException { Command: not "check_site" } => new(FailureKind.CheckerStopped, "Gordium's checker stopped answering",
                "Gordium's checker stopped answering before the check began.", "Try again; if it happens again, send the details to support.",
                FailureAction.TryAgain, details) { ModelUnchanged = true },
            WorkerTimeoutException t => new(FailureKind.TookTooLong, "The check took too long",
                $"Gordium stopped waiting after {Seconds(t.Limit)}{(t.Silent ? " without a word from the checker" : "")}. Large models can need longer.",
                "Try again with more time; if it keeps stopping, send the details to support.",
                FailureAction.TryAgainWithMoreTime, details) { ModelUnchanged = true },
            WorkerExitedException or WorkerStoppedException => new(FailureKind.CheckerStopped, "Gordium's checker stopped",
                "Gordium's checker closed before answering.", "Try again; if it happens again, send the details to support.",
                FailureAction.TryAgain, details) { ModelUnchanged = true },
            WorkerProtocolException => new(FailureKind.Unreadable, "Gordium couldn't read the checker's answer",
                "Its answer couldn't be trusted, so none of it is shown. This is a Gordium bug: send the details to support.",
                null, FailureAction.TryAgain, details),
            // the checker crashed on the request (it sent its traceback): a bug, never the architect's input
            WorkerRefusedException { Trace: not null } => new(FailureKind.CheckerStopped, "Gordium's checker hit an error",
                "Gordium's checker failed on this check before answering.", "This is a Gordium bug: send the details to support.",
                FailureAction.TryAgain, details) { ModelUnchanged = true },
            // PR #653: the zoning rules not used because Gordium's files changed after the checker started (or couldn't
            // be read, or a re-validation stopped part-way), or because they are being re-validated: nothing for the
            // architect to fix in the model, so the card says what to do instead (rule_format/revalidation.py words); as
            // any refusal, no claim the model is unchanged (the read may have written)
            WorkerRefusedException r when RestartWords.FirstOrDefault(w => r.Error.StartsWith(w, StringComparison.Ordinal)) is { } why =>
                new(FailureKind.Refused, "Gordium's rules need a restart", why + RestartCause,
                    $"Close and reopen Revit, then {CheckWords.RunAgain}.", FailureAction.None, details),
            WorkerRefusedException r when r.Error.StartsWith(RevalidatingWords, StringComparison.Ordinal) =>
                new(FailureKind.Refused, "Gordium is re-validating its rules", RevalidatingCause,
                    $"In a few minutes, {CheckWords.RunAgain}.", FailureAction.TryAgain, details),
            // the checker's refusals are written for the architect ("Gordium doesn't have rules for district B-1a yet…",
            // "lot facts: no zone given"): its first line, plain, with what to do
            WorkerRefusedException r => new(FailureKind.Refused, "The checker couldn't use what was sent",
                Plain(r.Error), $"Fix what it says, then {CheckWords.RunAgain}{CheckWords.AtTop}.", FailureAction.TryAgain, details),
            _ => new(FailureKind.Other, "Gordium couldn't finish this check",
                "Something went wrong before the check could finish.", null, FailureAction.TryAgain, details) { ModelUnchanged = true },
        };
    }

    /// <summary>What a failure during the model's read says (review round 5: the read waits for the checker too, so a
    /// checker that didn't start or crashed then is said as the checker's failure, never as Revit's read).</summary>
    public static CheckFailure OfRead(Exception e, string details)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (Unwrap(e) is WorkerException w)
            return Of(w, details);
        // the reader's own refusal (a grade marker off the ground, a Toposolid stated not finished under finished
        // markers...): written for the architect, its words are the card's cause, never "try again" (live eval
        // 2026-12-25: the marker's place, its id and the fix were only in the log)
        for (var x = e; x is not null; x = x is AggregateException { InnerExceptions.Count: 1 } a ? a.InnerExceptions[0] : x.InnerException)
            if (x is ReadRefusedException r)
                return Refused(r, details);
        return ReadFailed(details);
    }

    /// <summary>The reader refused to send the model, with its reason (<see cref="ReadRefusedException"/>): the
    /// reason whole (it names what to move or set), then what to do.</summary>
    public static CheckFailure Refused(ReadRefusedException r, string details)
    {
        ArgumentNullException.ThrowIfNull(r);
        return new(FailureKind.ReadFailed, "Gordium couldn't read the model", DetailPages.Sentence(r.Message),
            r.Next ?? $"Fix what it says, then {CheckWords.RunAgain}{CheckWords.AtTop}.", FailureAction.TryAgain, details) { ModelUnchanged = true };
    }

    /// <summary>The failure an exception stands for: a task's AggregateException opened (one inner each time), then the
    /// outermost WorkerException along the inner exceptions, else the exception itself (review round 7: never
    /// GetBaseException, which digs past a WorkerException to the JsonException or the start's own error inside it).</summary>
    public static Exception Unwrap(Exception e)
    {
        ArgumentNullException.ThrowIfNull(e);
        while (e is AggregateException { InnerExceptions.Count: 1 } a)
            e = a.InnerExceptions[0];
        for (var x = e; x is not null; x = x.InnerException is AggregateException { InnerExceptions.Count: 1 } ai ? ai.InnerExceptions[0] : x.InnerException)
            if (x is WorkerException)
                return x;
        return e;
    }

    /// <summary>Reading the model in Revit failed (change 16: in the pane, never a dialog): nothing was sent.</summary>
    public static CheckFailure ReadFailed(string details) => new(FailureKind.ReadFailed, "Gordium couldn't read the model",
        "Revit stopped the read, so nothing was sent to the checker.",
        "Try again; if it happens again, send the details to support.", FailureAction.TryAgain, details) { ModelUnchanged = true };

    /// <summary>The project the pane shows was closed: during a check, or with only the form open and nothing checked yet
    /// (the ribbon's Project details, the first-time screen), so "run a check", never "again".</summary>
    public static CheckFailure Closed(string details = "") => new(FailureKind.ProjectClosed, "The project was closed",
        $"The project was closed before the check finished. Open it and {CheckWords.RunFirst}.", null, FailureAction.None, details);

    /// <summary>The project whose results the pane showed was closed after its check had finished (GOD-227: it said
    /// "closed before the check finished", untrue then): its results go with it, and its kept answer too (Kept.Changed),
    /// so reopening it shows nothing old: the check is run again.</summary>
    public static CheckFailure ClosedAfterCheck(string details = "") => new(FailureKind.ProjectClosed, "The project was closed",
        $"The project these results were for was closed. Open it and {CheckWords.RunAgain}.", null, FailureAction.None, details)
        { SafetyLine = ClosedResults };

    /// <summary>The safety line of <see cref="ClosedAfterCheck"/>: its check ran, so never "nothing was checked".</summary>
    public const string ClosedResults = "Its results were cleared when it closed, so nothing here passes or fails.";

    /// <summary>The project the pane showed with no results (the Setup form, the first-time screen, "Not checked yet",
    /// a failed check's card) was closed, no check running for it: never "before the check finished", nor "these
    /// results" (GOD-227, wording skeptic).</summary>
    public static CheckFailure ClosedNoResults(string details = "") => new(FailureKind.ProjectClosed, "The project was closed",
        "The project shown here was closed. Open it to carry on.", null, FailureAction.None, details) { SafetyLine = ClosedNothing };

    /// <summary>The safety line of <see cref="ClosedNoResults"/>.</summary>
    public const string ClosedNothing = "Nothing is shown for it now, so nothing here passes or fails.";

    /// <summary>What the pane says as the project it shows closes: before the check finished only while one ran for
    /// it (<paramref name="checking"/>); otherwise its results were cleared with it (<paramref name="results"/>: the
    /// pane held results, not a form or a failure), or there were none.</summary>
    public static CheckFailure OnClose(bool checking, bool results) =>
        checking ? Closed() : results ? ClosedAfterCheck() : ClosedNoResults();

    /// <summary>Revit didn't take the check's next step (its ExternalEvent was refused).</summary>
    public static CheckFailure NotStarted(string details, bool afterRead = false) => afterRead
        // the read had run (and may have written marks and drafts): Revit didn't take the step that shows the answer
        ? new(FailureKind.NotStarted, "Revit was busy and didn't show the check's answer",
              "Revit was busy, so the check's answer wasn't shown.", null, FailureAction.TryAgain, details)
        : new(FailureKind.NotStarted, "Revit was busy and didn't start the check",
              "Revit was busy, so the check didn't start.", null, FailureAction.TryAgain, details);

    /// <summary>"60 seconds", "2 minutes".</summary>
    private static string Seconds(TimeSpan? limit)
    {
        if (limit is not { } l)
            return "its time limit";
        var s = (int)Math.Round(l.TotalSeconds);
        return s % 60 == 0 && s >= 120 ? $"{s / 60} minutes" : $"{s} seconds";
    }

    /// <summary>How the checker's refusal starts when its rules can't be used until Revit is restarted (rule_format/
    /// revalidation.py RESTART_WORDS, UNREADABLE_WORDS, STOPPED_WORDS; test_revalidation pins they match).</summary>
    public static readonly string[] RestartWords =
    [
        "Gordium's files changed after it started",
        "Gordium couldn't read its own files after it started",
        "Gordium's check of its files after publishing rules didn't finish",
    ];

    /// <summary>How the checker's refusal starts while it re-validates the zoning rules (project_report/report.py).</summary>
    public const string RevalidatingWords = "Rules being re-validated";

    /// <summary>The restart card's cause after its reason (one of <see cref="RestartWords"/>): fixed words, as the
    /// worker's line names the rules' paths and the changed files and runs past <see cref="Plain"/>'s 200 characters
    /// (they stay behind Copy details); what to do is the card's next line.</summary>
    public const string RestartCause = ", so it didn't use the zoning rules.";

    /// <summary>The re-validating card's cause in fixed words: the worker's line names the rules' paths first and runs
    /// past <see cref="Plain"/>'s 200 characters (the paths stay behind Copy details).</summary>
    public const string RevalidatingCause = "The zoning rules are being validated again before Gordium uses them.";

    /// <summary>The checker's refusal in one plain line: its first line, no traceback, at most 200 characters, ending
    /// with a full stop.</summary>
    public static string Plain(string error)
    {
        ArgumentNullException.ThrowIfNull(error);
        var first = error.Split('\n')[0].Trim();
        if (first.Length > 200)
            first = first[..199].TrimEnd() + "…";
        return first.Length == 0 ? "It gave no reason." : DetailPages.Sentence(first);
    }

    /// <summary>The silence the checker gets first (change 15: it is stopped only when it says nothing this long).</summary>
    public static readonly TimeSpan FirstSilence = TimeSpan.FromSeconds(60);

    /// <summary>The longest a whole check may take, whatever the checker says meanwhile (review round 1: its progress
    /// lines prove it is alive, not that it is getting anywhere): ten times the silence, at least 10 minutes.</summary>
    public static TimeSpan Ceiling(TimeSpan silence) => silence * 10 > TimeSpan.FromMinutes(10) ? silence * 10 : TimeSpan.FromMinutes(10);

    /// <summary>The silence after "Try again with more time": twice the last (at most 16 minutes).</summary>
    public static TimeSpan More(TimeSpan silence) => silence * 2 > TimeSpan.FromMinutes(16) ? TimeSpan.FromMinutes(16) : silence * 2;
}

/// <summary>Where a step of the check's progress is.</summary>
public enum StepState { Waiting, Running, Done }

/// <summary>One of the three steps (change 12): its words, where it is, and its seconds.</summary>
public sealed record CheckStep(string Words, StepState State, string? Time);

public static class CheckSteps
{
    public const string Read = "Read the model";
    public static string Check => ZoningSwitch.On ? "Checking zoning and egress rules" : "Checking egress rules";   // zoning off: GOD-109
    public const string Show = "Showing results";

    /// <summary>The line under the steps while Gordium reads (in slices, Revit free between them: GOD-6).</summary>
    public const string ReadingNote = "You can keep working in Revit while Gordium reads the model. If you edit the model now, the read starts again.";

    /// <summary>The line under the steps while the checker works (Revit is free).</summary>
    public const string KeepWorking = "You can keep working in Revit. If you edit the model now, these results will be marked out of date.";

    /// <summary>After 40 s of checking.</summary>
    public const string Long = "Large models can take a minute or two.";

    /// <summary>When the long note shows.</summary>
    public static readonly TimeSpan LongAfter = TimeSpan.FromSeconds(40);

    /// <summary>The three steps at <paramref name="stage"/>: the read's seconds once done, the check's while it runs.</summary>
    public static IReadOnlyList<CheckStep> Of(CheckStage stage, TimeSpan? read, TimeSpan checking)
    {
        static string S(TimeSpan t) => $"{Math.Max(0, (int)t.TotalSeconds)} s";
        return stage switch
        {
            CheckStage.Reading => [new(Read, StepState.Running, null), new(Check, StepState.Waiting, null), new(Show, StepState.Waiting, null)],
            _ => [new(Read, StepState.Done, read is { } r ? S(r) : null), new(Check, StepState.Running, S(checking)), new(Show, StepState.Waiting, null)],
        };
    }

    /// <summary>How full the progress bar is, 0 to 1, by step (the redesign's "Check running": a bar that fills by step,
    /// never a guess at time left): each step done counts whole, the one running half, so it moves only when a step
    /// begins or ends and never reaches full while a step is still to come (reading 1/6, checking 1/2).</summary>
    public static double Filled(IReadOnlyList<CheckStep> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        if (steps.Count == 0)
            return 0;
        var done = steps.Count(s => s.State == StepState.Done) + 0.5 * steps.Count(s => s.State == StepState.Running);
        return Math.Min(1, done / steps.Count);
    }

    /// <summary>The note under the steps.</summary>
    public static string Note(CheckStage stage, TimeSpan checking) =>
        stage == CheckStage.Reading ? ReadingNote : checking >= LongAfter ? KeepWorking + " " + Long : KeepWorking;
}
