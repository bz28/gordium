using System.Globalization;
using Gordium.Worker;

namespace Gordium.Revit.Reading;

/// <summary>One row whose verdict differs between two checks, or that is in only one of them.</summary>
/// <param name="Id">The worker's row id (rows are matched by id, never by name).</param>
/// <param name="Name">Its name in the newer check (the older's when it is gone).</param>
/// <param name="Before">Its verdict in the check before, or null when it is new.</param>
/// <param name="After">Its verdict now, or null when it is gone.</param>
/// <param name="Words">"Travel distance now complies", "Dead end: needs review → does not comply".</param>
public sealed record RowChange(string Id, string Name, Verdict? Before, Verdict? After, string Words)
{
    /// <summary>The rule the row is of (<see cref="ResultRow.RuleKey"/>): what changed is counted by rule (Ben's decision 5
    /// of 2026-12-06).</summary>
    public string Rule { get; init; } = Id;

    /// <summary>For a row no longer in the check: whether its rule still has a place in the newer check (one door of 24
    /// deleted: the door rule is still checked on 23), so the rule hasn't left the check, only this place has.</summary>
    public bool RuleStays { get; init; }
}

/// <summary>What changed between two checks of one project, by row id.</summary>
/// <param name="Words">One line: "2 rows changed since 14:32: Travel distance now complies; Dead end: needs review → does
/// not comply", or "Nothing changed since the check at 14:32", or why it isn't compared.</param>
/// <param name="Rows">Each row whose verdict changed, is new, or is gone, worst now first.</param>
/// <param name="Said">Rows with the same verdict whose reason, figures or how far changed.</param>
/// <param name="Compared">Whether the two checks were compared (not when the new answer is already stale).</param>
public sealed record CheckChange(string Words, IReadOnlyList<RowChange> Rows, int Said, bool Compared)
{
    /// <summary>When the check before was made (what "Since 14:32" says), or null when not known.</summary>
    public DateTime? Since { get; init; }

    /// <summary>The laws whose rules didn't run on the newer check (its rules being re-validated, refused, or waiting
    /// on the rooms), each with why: their results aren't compared, so none is said to have left the check (GOD-222: a
    /// law held for a few minutes while it was re-validated read "907 rules left the check").</summary>
    public IReadOnlyList<LawNotRun> NotRun { get; init; } = [];

    /// <summary>The laws that ran on the newer check but not on the check before, each with how many of its rules are in
    /// the newer one: their results aren't compared either, so none is said to have changed (GOD-222: the check after
    /// the re-validation read "907 rules changed").</summary>
    public IReadOnlyList<LawRanAgain> RanAgain { get; init; } = [];
}

/// <summary>A law that ran on a check but not on the check before (<see cref="CheckChange.RanAgain"/>).</summary>
/// <param name="Name">Its name ("Egress (NY State Building Code 2025)").</param>
/// <param name="Rules">How many of its rules are in the newer check.</param>
public sealed record LawRanAgain(string Name, int Rules)
{
    /// <summary>Its other results new in the newer check, of no rule (its sections not checked yet, the interior
    /// drawing's problems): not compared either, so counted in its words (#699 round 2).</summary>
    public int Others { get; init; }
}

/// <summary>
/// Check again with what changed (docs/revit/ui_design_pass.md section 2.4, PR 6): the newer check's rows set
/// against the check before's, matched by row id, in the worker's verdicts only. Never a change the worker didn't
/// send: a row is changed only when its verdict (or its words) differ between the two answers; a row in only one is
/// new or gone; nothing is worked out from figures. An answer that is already stale when it arrives (the model changed
/// while it was checked) isn't compared: its rows may not be the model's.
/// </summary>
public static class CheckChanges
{
    /// <summary>How many changed rows the line names before "and N more".</summary>
    public const int Named = 3;

    /// <summary>What changed from <paramref name="before"/> (checked at <paramref name="beforeAt"/>) to
    /// <paramref name="after"/>; null when there is no check before to compare with.</summary>
    public static CheckChange? Between(ResultModel? before, DateTime beforeAt, ResultModel after)
    {
        ArgumentNullException.ThrowIfNull(after);
        if (before is null)
            return null;
        var at = beforeAt.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (after.Stale is not null)
            return new CheckChange($"Not compared with the check at {at}: the model changed while this one ran, so its rows may not be the model's.",
                                   [], 0, Compared: false) { Since = beforeAt };
        // a law that didn't run in either check is said apart (GOD-222): its own line saying it didn't run is never new or
        // gone; its results gone when it stopped running (its rules' rows, the lines it sends only when it runs) aren't
        // said gone, nor those new when it ran again (counted in its words); a line of it in both checks, or new or gone
        // while it didn't run in either (the "which code governs" line, the alteration level: sent while it is held,
        // round 4), is compared as ever. A law that didn't run on the check before nor runs now (left out in Setup, no
        // longer applies) is compared as before: never "ran"
        var old = Rows(before);
        var now = Rows(after);
        var notRun = after.LawsNotRun;
        var ranAgain = new List<LawRanAgain>();
        var downNow = notRun.Select(l => l.Key).ToHashSet(StringComparer.Ordinal);
        // the laws that ran on the check before: rows of their rules in it (never "not down": a law left out in Setup
        // didn't run either, its left-out line said gone when it is held next, round 5)
        var ranBefore = old.Values.Where(r => r.Rule is not null && r.Law is not null).Select(r => r.Law!).ToHashSet(StringComparer.Ordinal);
        var back = new HashSet<string>(StringComparer.Ordinal);       // the laws that ran this time but not last time
        foreach (var l in before.LawsNotRun.Where(l => !downNow.Contains(l.Key)))
            if (now.Values.Where(r => r.Law == l.Key && r.Rule is not null).Select(r => r.RuleKey).Distinct(StringComparer.Ordinal).Count() is > 0 and var rules)
            {
                ranAgain.Add(new LawRanAgain(l.Name, rules)
                {
                    Others = now.Values.Count(r => r.Law == l.Key && r.Rule is null && !old.ContainsKey(Key(r))),
                });
                back.Add(l.Key);
            }
        bool Of(ResultRow r, HashSet<string> laws) => r.Law is { } law && laws.Contains(law);
        // new in the newer check and not said: a law's down line, or a result of a law that ran again (counted in its words)
        bool NewHeld(ResultRow r) => r.LawDownLine && Of(r, downNow) || Of(r, back);
        // gone from it and not said: a held law's down line, or any result of a law that stopped running (it ran last time)
        bool GoneHeld(ResultRow r) => r.LawDownLine && (Of(r, downNow) || Of(r, back)) || Of(r, downNow) && Of(r, ranBefore);
        var changes = new List<(RowChange Change, int Rank, int Order)>();
        var said = 0;
        var n = 0;
        foreach (var (id, r) in now)
        {
            n++;
            if (!old.TryGetValue(id, out var o))
            {
                if (!NewHeld(r))
                    changes.Add((new RowChange(r.Id, r.Name, null, r.Verdict, $"{r.Name}: new, {Word(r)}") { Rule = r.RuleKey }, Rank(r.Verdict), n));
            }
            else if (o.Verdict != r.Verdict || o.VerdictWords != r.VerdictWords)
                changes.Add((new RowChange(r.Id, r.Name, o.Verdict, r.Verdict,
                                           r.Verdict == Verdict.Complies && Known(r) ? $"{r.Name} now complies" : $"{r.Name}: {Word(o)} → {Word(r)}") { Rule = r.RuleKey },
                             Rank(r.Verdict), n));
            else if (o.Reason != r.Reason || o.Figures != r.Figures || o.HowFar != r.HowFar)
                said++;
        }
        // the rules the newer check still has a place of: a row gone from one of them is a place gone, not its rule
        var rulesNow = now.Values.Select(r => r.RuleKey).ToHashSet(StringComparer.Ordinal);
        foreach (var (id, o) in old)
            if (!now.ContainsKey(id) && !GoneHeld(o))
                changes.Add((new RowChange(o.Id, o.Name, o.Verdict, null, $"{o.Name}: no longer in the check (it was {Word(o)})")
                             { Rule = o.RuleKey, RuleStays = rulesNow.Contains(o.RuleKey) }, 5, ++n));
        var rows = changes.OrderBy(c => c.Rank).ThenBy(c => c.Order).Select(c => c.Change).ToList();
        var laws = PaneWords.LawsWords(notRun, ranAgain);
        var lead = laws.Length == 0 ? "" : laws + ". ";
        if (rows.Count == 0 && said == 0)
            // "No other result changed" after a law's words, never "nothing else": beside "You changed: …" the facts the
            // architect changed are no result (#699 round 2, as ChangeWords' "No result changed")
            return new CheckChange(laws.Length == 0 ? $"Nothing changed since the check at {at}." : $"{lead}No other result changed since the check at {at}.",
                                   rows, 0, Compared: true)
                   { Since = beforeAt, NotRun = notRun, RanAgain = ranAgain };
        var words = lead + (rows.Count == 0
            ? $"No {(laws.Length == 0 ? "" : "other ")}verdict changed since the check at {at}"
            : $"{rows.Count} row{(rows.Count == 1 ? "" : "s")} changed since {at}: " + string.Join("; ", rows.Take(Named).Select(c => c.Words))
              + (rows.Count > Named ? $"; and {rows.Count - Named} more" : ""));
        if (said > 0)
            words += rows.Count == 0
                ? $": {said} row{(said == 1 ? "" : "s")} say{(said == 1 ? "s" : "")} something new (figures or reason)"
                : $". {said} more say{(said == 1 ? "s" : "")} something new with the same verdict";
        return new CheckChange(words + ".", rows, said, Compared: true) { Since = beforeAt, NotRun = notRun, RanAgain = ranAgain };
    }

    /// <summary>A row's id across two checks: its law's (<see cref="ResultRow.Law"/>) and its id without the "#&lt;law&gt;"
    /// the checker adds where two laws give one id ("egress.interior#1": each NY law's short name is "Egress",
    /// design_checker/egress.py "one id per item"), so a row is matched only with its own law's: with the Building Code
    /// held, the Existing Building Code's line takes the plain id the Building Code's had (#699 round 3).</summary>
    private static string Key(ResultRow r) =>
        r.Law is { } law ? law + "\u0001" + (r.Id.EndsWith("#" + law, StringComparison.Ordinal) ? r.Id[..^(law.Length + 1)] : r.Id) : r.Id;

    /// <summary>Every row of a check by its <see cref="Key"/>, in the worker's order (one given twice keeps its first).</summary>
    private static Dictionary<string, ResultRow> Rows(ResultModel m)
    {
        var rows = new Dictionary<string, ResultRow>(StringComparer.Ordinal);
        foreach (var r in m.Groups.SelectMany(g => g.AllRows))
            rows.TryAdd(Key(r), r);
        return rows;
    }

    /// <summary>Whether the row's verdict is a word the add-in knows (ResultText.RowWords: an unknown one is "needs
    /// review (the checker said ...)").</summary>
    private static bool Known(ResultRow r) => !r.VerdictWords.StartsWith("needs review (the checker said", StringComparison.Ordinal);

    /// <summary>Worst first: does not comply, needs review, not checked, met as stated, complies, doesn't apply
    /// (grouping.py's CAUTION).</summary>
    private static int Rank(Verdict v) => v switch
    {
        Verdict.DoesNotComply => 0,
        Verdict.NotChecked => 2,
        Verdict.MetAsStated => 3,
        Verdict.Complies => 4,
        Verdict.NotApplicable => 5,
        _ => 1,
    };

    /// <summary>A verdict in plain lower-case words ("does not comply"); a word the add-in doesn't know, the row's own.</summary>
    private static string Word(ResultRow r) => !Known(r) ? r.VerdictWords : r.Verdict switch
    {
        Verdict.DoesNotComply => "does not comply",
        Verdict.Complies => "complies",
        Verdict.NotChecked => "not checked",
        Verdict.NotApplicable => "doesn't apply",
        Verdict.MetAsStated => "met (as you stated)",
        _ => "needs review",
    };
}
