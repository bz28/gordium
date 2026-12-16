using System.Text.RegularExpressions;

namespace Gordium.Revit.Reading;

/// <summary>What a thing the checker asks is, as a job of the architect's (plan A4, Ben approved 2026-12-15): a line of
/// the building checklist, another question, a fix in the model (grouped by cause), or a call the code leaves to them.</summary>
public enum Job { Checklist, Question, Fix, YourCall }

/// <summary>The jobs the results hold, counted as jobs (plan A4: "count tasks, not rules"): the rules that fail, the
/// building checklist's lines still asked, the other questions, the fixes in the model by cause (103 doors and windows
/// asked of one twelve-unit building are some twenty fixes), the calls left to the architect, and the rules that pass.
/// Every count is of the checker's own asks (<see cref="FixCard"/>, one per ask key) and verdicts (<see cref="RuleWork"/>):
/// nothing here makes or changes a verdict, and a job is never counted as done.</summary>
/// <param name="Fail">The rules that fail (<see cref="RuleWork.Fails"/>).</param>
/// <param name="Checklist">The building checklist's facts asked (each once, whatever rules ask it).</param>
/// <param name="Questions">The other questions (each once).</param>
/// <param name="Fixes">The fixes in the model, each cause once (<see cref="PaneJobs.CauseOf"/>).</param>
/// <param name="YourCall">The calls the code leaves to the architect: one per rule (each place's ask is its own key).</param>
/// <param name="Pass">The rules that comply everywhere (<see cref="RuleWork.Complies"/>).</param>
public sealed record JobCounts(int Fail, int Checklist, int Questions, int Fixes, int YourCall, int Pass)
{
    public static JobCounts Zero { get; } = new(0, 0, 0, 0, 0, 0);

    /// <summary>The things to do: every job but a fail or a pass.</summary>
    public int ToDo => Checklist + Questions + Fixes + YourCall;

    /// <summary>The count of one job.</summary>
    public int Of(Job j) => j switch
    {
        Job.Checklist => Checklist,
        Job.Question => Questions,
        Job.Fix => Fixes,
        _ => YourCall,
    };
}

/// <summary>The results' jobs: each counted (<see cref="JobCounts"/>) and each result's jobs, so a filter button shows the
/// results of its job in the code-book tree.</summary>
/// <param name="Counts">The jobs counted.</param>
/// <param name="RowJobs">Each result in review's jobs, by result id (a result may ask several things).</param>
public sealed record JobTally(JobCounts Counts, IReadOnlyDictionary<string, IReadOnlySet<Job>> RowJobs)
{
    public static JobTally None { get; } = new(JobCounts.Zero, new Dictionary<string, IReadOnlySet<Job>>());

    /// <summary>Whether the result asks a job of <paramref name="job"/>.</summary>
    public bool Asks(string rowId, Job job) => RowJobs.TryGetValue(rowId, out var jobs) && jobs.Contains(job);
}

public static class PaneJobs
{
    /// <summary>The fields the building checklist answers (each checklist mark's own: "building.elevators",
    /// "has_none: ramp"): an ask of one is a checklist line, wherever the results ask it.</summary>
    public static IReadOnlySet<string> ChecklistFields { get; } =
        BuildingChecklist.Facts.Select(f => f.Mark.Feeds).ToHashSet(StringComparer.Ordinal);

    /// <summary>The job an ask is: a question of a checklist fact a checklist line; any other question (an answer about
    /// the project, an open question about the law) a question; a fix in the model, a mark in it, a survey or a measure a
    /// fix; a call left to the architect (decide) theirs; null for what isn't the architect's to do (check by hand,
    /// not checked, a fail, what is done).</summary>
    public static Job? JobOf(FixCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        if (card.Field is { } f && ChecklistFields.Contains(f) && card.Kind is FixKind.Answer or FixKind.Mark)
            return Job.Checklist;
        return card.Kind switch
        {
            FixKind.Answer or FixKind.OpenQuestion => Job.Question,
            FixKind.FixModel or FixKind.Mark or FixKind.Survey or FixKind.Measure => Job.Fix,
            FixKind.Decide => Job.YourCall,
            _ => null,
        };
    }

    // an element's UniqueId (a GUID and its element id, "7c40392f-...-0005bafa"), as a reason lists the elements it names
    private static readonly Regex UniqueIds = new(@"[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}-[0-9a-f]{8}(?:, )?",
                                                  RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>A fix's cause: what one change to the model settles. A fix in the model whose ask the checker keys
    /// <c>model:{part kind}:{measure}:{reason}</c> (design_checker/panel_data.py) is one cause per part kind and reason,
    /// the elements a reason lists taken out (54 doors "another story's occupants may pass through the door" are one
    /// fix); a reason left empty, one per part kind (the twelve-unit's sixteen window measures not given). Any other
    /// fix (a mark in the model, a survey, a measure, a solid that isn't closed) is its own cause, by its key.</summary>
    public static string CauseOf(FixCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        if (card.Kind == FixKind.FixModel && card.Key.StartsWith("model:", StringComparison.Ordinal))
        {
            var parts = card.Key.Split(':', 4);
            if (parts.Length == 4)
                return $"model:{parts[1]}:{UniqueIds.Replace(parts[3], "").Trim()}";
        }
        return card.Key;
    }

    /// <summary>The rules to check by hand (<see cref="RuleWork.ByHand"/>) with a call left to the architect (a decide ask
    /// on a place in review), whatever is ticked: RuleWork counts them to check by hand (a decide ask is no work "from you"
    /// there) and their calls are things to do, so the line says the calls are among the rules to check by hand while one
    /// of these is still open (not ticked done: <see cref="Line"/>'s callsAmong; review rounds 1 to 3 of A4).</summary>
    public static IReadOnlySet<string> CallRules(ResultViewsModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var work = model.Work;
        var rules = new HashSet<string>(StringComparer.Ordinal);
        if (!work.Told)
            return rules;
        foreach (var g in model.WholeFix ?? model.Fix)
            foreach (var c in g.Cards.Where(c => c.Kind == FixKind.Decide))
                foreach (var r in c.Rows.Where(r => r.Verdict == Gordium.Worker.Verdict.NeedsReview && !work.LawsDown.Contains(r.RuleKey)))
                    if (work.ByHand.Contains(r.RuleKey))
                        rules.Add(r.RuleKey);
        return rules;
    }

    /// <summary>The jobs of <paramref name="model"/>: every ask of every result (What to fix's groups of every result,
    /// whatever the check sets: <see cref="ResultViewsModel.WholeFix"/>), each card once, of results in review only. A
    /// call whose rules are all ticked "Done, I checked it" (<paramref name="checks"/>: <see cref="HandChecks.DoneRules"/>)
    /// is done, never counted or listed as to do (review round 1 of A4). An answer that tells nothing apart (an older
    /// checker: <see cref="RuleWork.Told"/> false, every row a card of its own) counts no job.</summary>
    public static JobTally Of(ResultViewsModel model, HandChecks? checks = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        var work = model.Work;
        if (!work.Told)
            return new JobTally(JobCounts.Zero with { Fail = work.Fails.Count, Pass = work.Complies }, new Dictionary<string, IReadOnlySet<Job>>());
        var done = HandChecks.DoneRules(work, checks);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var keys = new Dictionary<Job, HashSet<string>>();
        var rows = new Dictionary<string, HashSet<Job>>(StringComparer.Ordinal);
        foreach (var g in model.WholeFix ?? model.Fix)
            foreach (var c in g.Cards)
            {
                if (JobOf(c) is not { } job || !seen.Add(c.Kind + "|" + c.Key))
                    continue;
                var waiting = c.Rows.Where(r => r.Verdict == Gordium.Worker.Verdict.NeedsReview && !work.LawsDown.Contains(r.RuleKey)
                                                && !(job == Job.YourCall && done.Contains(r.RuleKey))).ToList();
                if (waiting.Count == 0)
                    continue;
                if (!keys.TryGetValue(job, out var set))
                    keys[job] = set = new HashSet<string>(StringComparer.Ordinal);
                // a call is one per rule: the checker keys a decide ask per place (reason:{row id}), so Europa's 70
                // rules with a call were 317 "calls" (the live eval of 2026-12-15, finding U9)
                if (job == Job.YourCall)
                    set.UnionWith(waiting.Select(r => r.RuleKey));
                else
                    set.Add(job == Job.Fix ? CauseOf(c) : job == Job.Checklist ? c.Field! : c.Key);
                foreach (var r in waiting)
                {
                    if (!rows.TryGetValue(r.Id, out var mine))
                        rows[r.Id] = mine = [];
                    mine.Add(job);
                }
            }
        int N(Job j) => keys.TryGetValue(j, out var s) ? s.Count : 0;
        return new JobTally(new JobCounts(work.Fails.Count, N(Job.Checklist), N(Job.Question), N(Job.Fix), N(Job.YourCall), work.Complies),
                            rows.ToDictionary(kv => kv.Key, kv => (IReadOnlySet<Job>)kv.Value, StringComparer.Ordinal));
    }

    /// <summary>"20 on the checklist", "2 questions", "20 fixes", "33 your calls": a job's count in words.</summary>
    public static string Words(Job j, int n) => j switch
    {
        Job.Checklist => $"{n} on the checklist",
        Job.Question => n == 1 ? "1 question" : $"{n} questions",
        Job.Fix => n == 1 ? "1 fix" : $"{n} fixes",
        _ => n == 1 ? "1 your call" : $"{n} your calls",
    };

    /// <summary>The pane's line under the verdict, in jobs (plan A4): "2 fail · 100 to do · 272 to check by hand, calls
    /// included · 8 not checked yet", then what isn't checked as the rule count says it (<see cref="CalmPane.CountLine"/>).
    /// The passes are the ✓ button's, beside it (the words before the first fail stay under 100: render 40). Zero counts
    /// are left out. The Summary, Excel and the ribbon's badge keep the rule counts (a permit's record counts
    /// rules); the verdict above is the same everywhere.</summary>
    /// <remarks>The rules to check by hand are RuleWork's, as the ✎ button and the tree's lines count them (one count:
    /// safety rule 4); <paramref name="done"/>, those ticked done. A rule with a call left to the architect is one of
    /// them and its call one of the things to do, so the line says so while a call rule is still open ("272 to check
    /// by hand, calls included": reviews 2 and 3, never a count that seems to add the two).</remarks>
    public static string Line(RuleWork work, JobCounts jobs, int done = 0, bool callsAmong = false)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(jobs);
        var parts = new List<string>();
        if (work.Fails.Count > 0)
            parts.Add(work.Fails.Count == 1 ? "1 fail" : $"{work.Fails.Count} fail");
        // an older checker that sends no asks: nothing is told apart, so its rules in review are said as rules
        if (!work.Told && work.FromYou.Count > 0)
            parts.Add($"{RuleCounts.RulesWords(work.FromYou.Count)} {(work.FromYou.Count == 1 ? "needs" : "need")} review");
        else if (jobs.ToDo > 0)
            parts.Add($"{jobs.ToDo} to do");
        else if (work.FromYou.Count > 0)
            // rules waiting on the architect with no ask this pane counts as a job: said as rules, never hidden
            parts.Add($"{RuleCounts.RulesWords(work.FromYou.Count)} {(work.FromYou.Count == 1 ? "waits" : "wait")} on you");
        // said of the rules themselves (a call rule open among them), never of the Your call count, whose calls may sit on
        // rules that wait on something else or fail (review round 3)
        var among = callsAmong ? ", calls included" : "";
        var left = work.ByHand.Count - done;
        if (done > 0 && left > 0)
            parts.Add($"{left} left to check by hand{among} ({done} done)");
        else if (done > 0)
            parts.Add($"{done} to check by hand, {(done == 1 ? "done" : $"all {done} done")} by you");
        else if (work.ByHand.Count > 0)
            parts.Add($"{work.ByHand.Count} to check by hand{among}");
        var notCheckedRules = work.NotChecked.Count - work.NotCheckedBooks.Count;
        if (notCheckedRules > 0)
            parts.Add($"{notCheckedRules} not checked yet");
        parts.AddRange(work.NotCheckedBooks);
        if (work.LawsDown.Count > 0)
            parts.Add(work.LawsDown.Count == 1 ? "1 law didn't run" : $"{work.LawsDown.Count} laws didn't run");
        return string.Join(" · ", parts);
    }
}
