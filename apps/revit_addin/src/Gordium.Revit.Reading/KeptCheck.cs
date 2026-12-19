namespace Gordium.Revit.Reading;

/// <summary>What Check does when it is clicked (Ben, 2026-12-19), in order: a project never set up gets the first-time
/// screen (<see cref="FirstTime"/>); the last results shown again with no new run (<see cref="ShowKept"/>) only when
/// every signal says they still stand; otherwise a new check (<see cref="Run"/>).</summary>
public enum CheckStart
{
    /// <summary>A new check, as before: set up and never checked, checked and changed since, or any doubt.</summary>
    Run,
    /// <summary>Never set up: one short screen first, then Project details at step 1; its Save and check runs the check.</summary>
    FirstTime,
    /// <summary>Checked and nothing changed since: the last results shown again, exactly as the pane holds them.</summary>
    ShowKept,
}

/// <summary>The answer a check gave, kept so Check can show it again instead of running a new check while it still
/// stands: the document it is of (by identity: DocKeys, never a title or path), when it was checked, and what checked
/// it (the worker's code and rules, its protocol and schema, as the answer's <c>about</c> said them, and the add-in's
/// build), and the model's state no change event marks (<paramref name="Context"/>: the active design option, which
/// decides the design checked but is switched without a change to the model).</summary>
public sealed record KeptAnswer(string Key, DateTime When, KeptChecker Checker, string Context);

/// <summary>What checked an answer: the worker's protocol and site schema, the sha256 of its code (worker_fingerprint),
/// each place's rulebook sha256 (rulebook), all read by the worker at that moment, and the add-in's build.</summary>
public sealed record KeptChecker(string Protocol, string SiteSchema, string WorkerFingerprint,
                                 IReadOnlyDictionary<string, string> Rulebook, string AddinBuild)
{
    /// <summary>Whether <paramref name="now"/> is the same checker: every part equal and none blank (a part that
    /// can't be read is never "the same").</summary>
    public bool Same(KeptChecker? now) =>
        now is not null
        && new[] { Protocol, SiteSchema, WorkerFingerprint, AddinBuild }.All(s => !string.IsNullOrWhiteSpace(s))
        && string.Equals(Protocol, now.Protocol, StringComparison.Ordinal)
        && string.Equals(SiteSchema, now.SiteSchema, StringComparison.Ordinal)
        && string.Equals(WorkerFingerprint, now.WorkerFingerprint, StringComparison.Ordinal)
        && string.Equals(AddinBuild, now.AddinBuild, StringComparison.Ordinal)
        && Rulebook.Count == now.Rulebook.Count
        && Rulebook.All(kv => !string.IsNullOrWhiteSpace(kv.Value) && now.Rulebook.TryGetValue(kv.Key, out var v)
                              && string.Equals(kv.Value, v, StringComparison.Ordinal));
}

/// <summary>What the pane shows of the kept answer's project now, read when Check is clicked.</summary>
/// <param name="Key">The document the pane's results are of, or null when it shows none.</param>
/// <param name="When">When those results were checked.</param>
/// <param name="HasRows">Whether they are a check's rows (not a list of facts to fill in, not an error).</param>
/// <param name="Stale">Whether the pane shows them greyed (the model changed since, a cancelled check after them).</param>
/// <param name="SentWithout">How many facts the check was sent without ("Check now anyway").</param>
/// <param name="FollowedStale">Whether the ribbon's badge and the summary (PaneExtras' FollowedState) hold them
/// stale, or don't follow them (a second, separate reading of the same project's changes).</param>
public sealed record PaneHolds(string? Key, DateTime When, bool HasRows, bool Stale, int SentWithout, bool FollowedStale);

/// <summary>
/// The answer Check may show again (Ben, 2026-12-19: "checked and nothing changed since: show the last results right away,
/// with no new run"), Revit-free so every case is tested. Shown again only when every signal says it still stands, and
/// any doubt runs the check (never a cached answer for a model, a fact or a checker that changed: a false pass):
/// <list type="bullet">
/// <item>the answer was shown fresh (not stale, not sent without a fact, not a list of facts to fill in);</item>
/// <item>no change to its document since (<see cref="Changed"/>: any committed change that isn't the check's own, any
/// undo or redo, a change whose document can't be told, or a change Revit's event couldn't be read for), and it isn't
/// closed;</item>
/// <item>the pane still holds those very results, not greyed, and the badge's own follow of the project agrees;</item>
/// <item>the same checker: the worker's code, every rulebook, its protocol and schema read again now, and the same
/// add-in build;</item>
/// <item>the same document in the same context (the active design option; a workshared project is never kept: a
/// reload from central is no edit of the architect's), and no check running.</item>
/// </list>
/// The pane's own Check again always runs a new check.
/// </summary>
public sealed class KeptCheck
{
    private readonly object _lock = new();
    private KeptAnswer? _kept;

    /// <summary>The answer kept, or null.</summary>
    public KeptAnswer? Kept
    {
        get { lock (_lock) return _kept; }
    }

    /// <summary>An answer shown: kept only when shown fresh (<paramref name="fresh"/>), with every part known; any other
    /// answer (stale, sent without facts, an error) forgets what was kept.</summary>
    public void Answered(KeptAnswer? answer, bool fresh)
    {
        lock (_lock)
            _kept = fresh && answer is { Key.Length: > 0, Context.Length: > 0 } ? answer : null;
    }

    /// <summary>A change that changes the check (ResultRows.ChangesTheCheck), to the document keyed
    /// <paramref name="key"/>, or null when it can't be told which: the kept answer of that document (or any, for
    /// null) is forgotten.</summary>
    public void Changed(string? key)
    {
        lock (_lock)
            if (_kept is { } k && (key is null || string.Equals(k.Key, key, StringComparison.Ordinal)))
                _kept = null;
    }

    /// <summary>Forgets the kept answer (a check that failed or was cancelled, a project closed, an event that couldn't
    /// be read).</summary>
    public void Forget()
    {
        lock (_lock)
            _kept = null;
    }

    /// <summary>What Check does for the document keyed <paramref name="key"/>, before asking the worker anything:
    /// <see cref="CheckStart.FirstTime"/> when the project was never set up (<paramref name="neverSetUp"/>: SetupGate's
    /// ShowBeforeRead), <see cref="CheckStart.ShowKept"/> when the kept answer may still stand (to be confirmed by
    /// <see cref="StillStands"/> with the checker read now), else <see cref="CheckStart.Run"/>.</summary>
    public CheckStart Decide(string? key, string? context, bool running, bool neverSetUp, PaneHolds? pane)
    {
        if (running)
            return CheckStart.Run;                       // the running check's own refusal says so, as before
        if (neverSetUp)
            return CheckStart.FirstTime;
        return MayStand(key, context, pane) is null ? CheckStart.Run : CheckStart.ShowKept;
    }

    /// <summary>The kept answer, when the cheap signals all say it may stand: the same document, shown fresh, held by
    /// the pane exactly (the same check, rows, not greyed, nothing sent without), and the badge's follow agreeing.</summary>
    public KeptAnswer? MayStand(string? key, string? context, PaneHolds? pane)
    {
        var kept = Kept;
        if (kept is null || string.IsNullOrEmpty(key) || !string.Equals(kept.Key, key, StringComparison.Ordinal)
            || string.IsNullOrEmpty(context) || !string.Equals(kept.Context, context, StringComparison.Ordinal))
            return null;
        if (pane is not { HasRows: true, Stale: false, SentWithout: 0, FollowedStale: false } p
            || !string.Equals(p.Key, key, StringComparison.Ordinal) || p.When != kept.When)
            return null;
        return kept;
    }

    /// <summary>Whether the kept answer <paramref name="seen"/> (from <see cref="MayStand"/>) still stands with the checker
    /// read now (<paramref name="now"/>, null when it couldn't be read): still the one kept (nothing changed while the
    /// worker was asked), and the same checker.</summary>
    public bool StillStands(KeptAnswer seen, KeptChecker? now, string? key, string? context, PaneHolds? pane)
    {
        ArgumentNullException.ThrowIfNull(seen);
        return ReferenceEquals(MayStand(key, context, pane), seen) && seen.Checker.Same(now);
    }
}
