namespace Gordium.Revit.Reading;

/// <summary>
/// Whether the results panel's Check again is waiting for Revit to run it, or a check runs, kept apart from what the
/// panel draws: a redraw while it waits or runs (the model edited, so the results are greyed) keeps the button as it
/// is and the progress line shown (review round 2: a redraw re-enabled it, and a second click queued a second check).
/// Two kinds of busy: <see cref="Start"/>, the click queued for Revit's thread (greyed, "Checking…"), and
/// <see cref="Running"/>, a check reading or checking (PR 8: the button is Cancel, usable, and the line is the
/// stage's progress, <see cref="CheckWords.Progress"/>).
/// </summary>
public sealed class CheckAgainState
{
    /// <summary>What the panel says while a click waits for Revit to take it.</summary>
    public const string Checking = CheckWords.Waiting;   // one spelling with the button's (review round 1 of GOD-12 PR 1)

    /// <summary>Whether a check was asked for and hasn't finished.</summary>
    public bool Busy { get; private set; }

    /// <summary>Whether a check runs (its button is Cancel).</summary>
    public bool IsRunning { get; private set; }

    /// <summary>Whether the header button can be clicked: when nothing waits (Check again), or while a check runs
    /// (Cancel); greyed only while a click waits for Revit.</summary>
    public bool Enabled => !Busy || IsRunning;

    /// <summary>The header button's words: Cancel while a check runs, "Checking…" from the click until Revit takes it
    /// (GOD-12 item 1: it said "Check again" while it waited), else "Check" until a check's results were shown, then
    /// "Check again" (<see cref="CheckWords.Idle"/>), out of date or not: the redesign's one name (never "Update").</summary>
    public string Button(bool everShownResults) =>
        IsRunning ? CheckWords.Cancel : Busy ? CheckWords.Waiting : CheckWords.Idle(everShownResults);

    /// <summary>The progress line shown while busy.</summary>
    public string Line { get; private set; } = Checking;

    /// <summary>A line a redraw wanted while busy ("Added 3 Gordium marks to this project."), shown once it ends.</summary>
    private string _held = "";

    /// <summary>A click queued for Revit's thread: greyed, "Checking…".</summary>
    public void Start()
    {
        Began();
        Busy = true;
        IsRunning = false;
        Line = Checking;
        _held = "";
    }

    /// <summary>A check runs, at the stage <paramref name="line"/> says: Cancel usable. Keeps what a redraw held.</summary>
    public void Running(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (!Busy)
        {
            _held = "";
            Began();
        }
        Busy = true;
        IsRunning = true;
        Line = line;
    }

    /// <summary>Ends the wait and gives the line to show next: while the panel still says the progress line, the line
    /// a redraw wanted meanwhile (review round 3: a Check again that added marks never said so), "" when none; any
    /// other line (a failure's words) unchanged.</summary>
    public string Stop(string currentStatus)
    {
        ArgumentNullException.ThrowIfNull(currentStatus);
        var line = Line;
        Busy = false;
        IsRunning = false;
        Line = Checking;
        var held = _held;
        _held = "";
        // a blank line while busy is the progress card saying it in the line's place (the redesign's "Check running"):
        // the held line too (review round 1 of PR 3)
        return currentStatus == line || currentStatus.Length == 0 ? held : currentStatus;
    }

    /// <summary>The line to show after a redraw that would show <paramref name="shown"/>: the progress line while
    /// busy, the line kept for <see cref="Stop"/> (a later redraw with nothing to say, a greyed one, never erases it).</summary>
    public string Status(string shown)
    {
        if (!Busy)
            return shown;
        if (shown.Length > 0)
            _held = shown;
        return Line;
    }

    /// <summary>A warning Save said with a Save that checks (<c>ExistingWorkFacts.SaveWarning</c>, GOD-59: New building
    /// beside answers only existing work has), "" when none.</summary>
    private string _notice = "";

    /// <summary>The project <see cref="_notice"/> was said for (its document's key): said only while the pane shows it.</summary>
    private string? _noticeFor;

    /// <summary>Whether <see cref="_notice"/> waits for the check its Save begins (that check keeps it; any later one
    /// drops it).</summary>
    private bool _noticeWaits;

    /// <summary>Keeps <paramref name="words"/> (Save's warning; null or "" for none) through the check the Save begins:
    /// past every progress line, and said with the line that check ends on (<see cref="WithNotice"/>), until the next
    /// check begins. Review round 1 of #616: said only before the check, the progress line replaced it at once, so the
    /// warning was never seen. Save and check makes the pane busy at its click (<see cref="Start"/>), before Save
    /// writes and gives the warning: that check has begun already, so the next one drops it (review round 2 of #616: it
    /// waited on, and a later check, another project's too, said it again). <paramref name="project"/>: the key of the
    /// project saved (DocKeys), so it is said only while the pane shows that project (the orchestrator's round on
    /// a37647324: project A's warning came up on project B's Project details).</summary>
    public void Notice(string? words, string? project)
    {
        _notice = project is null ? "" : words ?? "";
        _noticeFor = _notice.Length > 0 ? project : null;
        _noticeWaits = _notice.Length > 0 && !Busy;
    }

    /// <summary>The panel shows results: other results than the check that just ended (<paramref name="fresh"/>, not
    /// <paramref name="ended"/>: another project's, or the kept ones shown again) drop the notice, never while a check
    /// waits or runs (review round 2 of #616).</summary>
    public void Shown(bool fresh, bool ended)
    {
        if (!fresh || ended || Busy)
            return;
        _notice = "";
        _noticeWaits = false;
    }

    /// <summary>A check begins: the notice made for it kept, an older one dropped.</summary>
    private void Began()
    {
        if (_noticeWaits)
            _noticeWaits = false;
        else
            _notice = "";
    }

    /// <summary>The line to show once no check runs: <paramref name="line"/> (the results' "Checked 14:32 · …", a
    /// cancel's or failure's words) with the kept notice after it; while a check waits or runs, the line as it is (the
    /// progress line, never the notice over it); and only while the pane shows the project it was said for
    /// (<paramref name="shown"/>, the key of the project on screen), never another's.</summary>
    public string WithNotice(string line, string? shown)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (Busy || _notice.Length == 0 || shown != _noticeFor || line.Contains(_notice, StringComparison.Ordinal))
            return line;
        return line.Length == 0 ? _notice : $"{line} {_notice}";
    }

    /// <summary>The most lines the panel's line takes while it holds Save's warning (three otherwise), then it scrolls:
    /// room for the longest warning (every fact only existing work has held, each with how to settle it) after what
    /// Save did and "Confirm or change the zoning district to continue.", at <see cref="NarrowLineChars"/> a line, so it
    /// reads whole in the narrowest pane, yet a long list of refused writes never pushes the form or the results off a
    /// short dock (the orchestrator's round 2 on #616 at 556969a: the line had no limit).</summary>
    public const int WholeLines = 22;

    /// <summary>The characters a caption line holds in the narrowest pane (340 px, Gordium's renders and the dock's
    /// least: about 6.5 px a character of the italic caption type, less the pane's margins), for <see cref="WholeLines"/>.</summary>
    public const int NarrowLineChars = 45;

    /// <summary>Whether <paramref name="line"/> carries the kept notice for the project on screen (<paramref name="shown"/>):
    /// the panel then gives its line room for it whole (<see cref="WholeLines"/>).</summary>
    public bool Shows(string line, string? shown) =>
        _notice.Length > 0 && shown == _noticeFor && line.Contains(_notice, StringComparison.Ordinal);
}
