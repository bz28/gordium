using System.Text.RegularExpressions;

namespace Gordium.Revit.Reading;

/// <summary>What a thing the checker asks is, as a job of the architect's (plan A4, Ben approved 2026-12-15; GOD-20, Ben
/// approved 2026-12-18): a line of the building checklist, a question about the project, a fix in the model (grouped by
/// cause), each something to put in the model before Gordium can check the rule (the "Needs input" filter); or a place
/// where the code leaves the decision to the architect (the "Architect review" filter: <see cref="Review"/>).</summary>
public enum Job
{
    /// <summary>A building checklist fact (a mark on Project Information).</summary>
    Checklist,
    /// <summary>A question about the project: a fact the architect states as a mark on Project Information (the checker's
    /// <c>mark</c> kind on a <c>building.</c> or <c>facts.</c> field).</summary>
    Question,
    /// <summary>A fix in the model, a mark on an element, a survey or a measure.</summary>
    Fix,
    /// <summary>Architect review (GOD-20): a decision the code leaves to the architect (the checker's <c>decide</c>), an
    /// open question about the law (<c>open_question</c>: the model can't answer it), and every other result in review
    /// that asks nothing to put in the model (the code's words to check by hand: <c>confirm</c>, or no ask). Where
    /// "Your call" and "For you to check against the code's words" were.</summary>
    Review,
}

/// <summary>The jobs the results hold, counted as jobs (plan A4: "count tasks, not rules"): the rules that fail, the
/// building checklist's lines still asked, the questions, the fixes in the model by cause (103 doors and windows asked of
/// one twelve-unit building are some twenty fixes), the rules left to the architect's review, and the rules that pass.
/// Every count is of the checker's own asks (<see cref="FixCard"/>, one per ask key) and verdicts (<see cref="RuleWork"/>):
/// nothing here makes or changes a verdict, and a job is never counted as done.</summary>
/// <param name="Fail">The rules that fail (<see cref="RuleWork.Fails"/>).</param>
/// <param name="Checklist">The building checklist's facts asked (each once, whatever rules ask it).</param>
/// <param name="Questions">The questions about the project (each once).</param>
/// <param name="Fixes">The fixes in the model, each cause once (<see cref="PaneJobs.CauseOf"/>).</param>
/// <param name="Review">What is left to the architect's review (GOD-20): each rule under review that isn't to check by hand
/// against the code's words (a call to make, an open question, any other result in review asking nothing to put in the
/// model) one per rule, and the rules to check by hand one per law section (<see cref="Sections"/>), those ticked Reviewed included (GOD-30: a tick never changes a count).</param>
/// <param name="Pass">The rules that comply everywhere (<see cref="RuleWork.Complies"/>).</param>
public sealed record JobCounts(int Fail, int Checklist, int Questions, int Fixes, int Review, int Pass)
{
    public static JobCounts Zero { get; } = new(0, 0, 0, 0, 0, 0);

    /// <summary>What the "Needs input" button counts (GOD-20): the checklist lines, questions and fixes, each once.</summary>
    public int NeedsInput => Checklist + Questions + Fixes;

    /// <summary>The things to do: every job but a fail or a pass (the two buttons' counts added).</summary>
    public int ToDo => NeedsInput + Review;

    /// <summary>Of <see cref="Review"/>, the law sections of rules to check by hand still open (<see cref="HandSections"/>:
    /// a section counted once, reviewed or not: GOD-30).</summary>
    public int Sections { get; init; }

    /// <summary>The things to do but those sections: what the line says as "N to do".</summary>
    public int Items => ToDo - Sections;

    /// <summary>The count of one job.</summary>
    public int Of(Job j) => j switch
    {
        Job.Checklist => Checklist,
        Job.Question => Questions,
        Job.Fix => Fixes,
        _ => Review,
    };
}

/// <summary>The results' jobs: each counted (<see cref="JobCounts"/>) and each result's jobs, so a filter button shows the
/// results of its jobs in the code-book tree.</summary>
/// <param name="Counts">The jobs counted.</param>
/// <param name="RowJobs">Each result's jobs, by result id (a result may ask several things): every result in review, and
/// every open place of a rule to check by hand (a place not checked yet too: architect review).</param>
public sealed record JobTally(JobCounts Counts, IReadOnlyDictionary<string, IReadOnlySet<Job>> RowJobs)
{
    public static JobTally None { get; } = new(JobCounts.Zero, new Dictionary<string, IReadOnlySet<Job>>());

    /// <summary>The results whose every fix asked is a limit of Gordium's own (GOD-18: each fix card's owner Gordium):
    /// said "Gordium can't measure this yet", never "Your fix".</summary>
    public IReadOnlySet<string> GordiumFix { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>Whether the result asks a job of <paramref name="job"/>.</summary>
    public bool Asks(string rowId, Job job) => RowJobs.TryGetValue(rowId, out var jobs) && jobs.Contains(job);

    /// <summary>Whether the result asks any of <paramref name="jobs"/>.</summary>
    public bool AsksAny(string rowId, IReadOnlyCollection<Job> jobs) =>
        RowJobs.TryGetValue(rowId, out var mine) && jobs.Any(mine.Contains);
}

public static class PaneJobs
{
    /// <summary>The fields the building checklist answers (each checklist mark's own: "building.elevators",
    /// "has_none: ramp"): an ask of one is a checklist line, wherever the results ask it.</summary>
    public static IReadOnlySet<string> ChecklistFields { get; } =
        BuildingChecklist.Facts.Select(f => f.Mark.Feeds).ToHashSet(StringComparer.Ordinal);

    /// <summary>The job an ask is, by the checker's own kind (never a rule's or an element's name): a question of a
    /// checklist fact a checklist line; any other fact to state on Project Information a question; a fix in the model, a
    /// mark in it, a survey or a measure a fix (each of these the model can be given: "Needs input"); a decision the code
    /// leaves to the architect, an open question about the law (the model can't answer it: Ben's default for GOD-20) and
    /// the code's words to check by hand: architect review; null for what isn't the architect's to do (not checked, a
    /// fail, what is done).</summary>
    public static Job? JobOf(FixCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        if (card.Field is { } f && ChecklistFields.Contains(f) && card.Kind is FixKind.Answer or FixKind.Mark)
            return Job.Checklist;
        return card.Kind switch
        {
            FixKind.Answer => Job.Question,
            FixKind.FixModel or FixKind.Mark or FixKind.Survey or FixKind.Measure => Job.Fix,
            FixKind.Decide or FixKind.OpenQuestion or FixKind.Confirm => Job.Review,
            _ => null,
        };
    }

    /// <summary>The jobs of the "Needs input" filter (GOD-20): something to add, mark or measure in the model.</summary>
    public static IReadOnlyList<Job> NeedsInput { get; } = [Job.Checklist, Job.Question, Job.Fix];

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

    /// <summary>The jobs of <paramref name="model"/>: every ask of every result (What to fix's groups of every result,
    /// whatever the check sets: <see cref="ResultViewsModel.WholeFix"/>), each card once, of results in review only; then
    /// every other result in review that asks nothing to put in the model, and every open place of a rule to check by
    /// hand (<see cref="RuleWork.ByHandPlaces"/>, a place not checked yet too), is architect review (GOD-20: where "For you
    /// to check against the code's words" listed them, so none is reachable under All alone). Architect review counts a
    /// call or an open question one per rule, and the rules to check against the code's words one per law section
    /// (<see cref="HandSections"/>, <see cref="JobCounts.Sections"/>): a rule whose every place is ticked "Done, I checked
    /// it" (<paramref name="checks"/>:
    /// <see cref="HandChecks.DoneRules"/>) stays counted (GOD-30, the pane design pass: a Reviewed tick never changes a count; it
    /// was taken off the count since review round 1 of A4), and its results stay
    /// under the filter (in their section's "Checked by you"). An answer that tells nothing apart (an older checker:
    /// <see cref="RuleWork.Told"/> false, every row a card of its own, none to check by hand) asks nothing the pane can
    /// tell apart: each of its results in review is architect review (review round 1 of GOD-20: they were reachable
    /// under All alone), its line still saying its rules in review (<see cref="Line"/>).</summary>
    public static JobTally Of(ResultViewsModel model, HandChecks? checks = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        var work = model.Work;
        // the rules to check by hand by law section: each section counted once under Architect review (GOD-20)
        var hand = work.Told ? HandSections.Of(model) : null;
        var sections = new HashSet<string>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var keys = new Dictionary<Job, HashSet<string>>();
        var rows = new Dictionary<string, HashSet<Job>>(StringComparer.Ordinal);
        var fixOwners = new Dictionary<string, HashSet<BlockerOwner?>>(StringComparer.Ordinal);  // each result's fixes' owners
        bool InReview(ResultRow r) => r.Verdict == Gordium.Worker.Verdict.NeedsReview && !work.LawsDown.Contains(r.RuleKey);
        HashSet<string> Keys(Job job)
        {
            if (!keys.TryGetValue(job, out var set))
                keys[job] = set = new HashSet<string>(StringComparer.Ordinal);
            return set;
        }
        void Add(ResultRow r, Job job)
        {
            if (!rows.TryGetValue(r.Id, out var mine))
                rows[r.Id] = mine = [];
            mine.Add(job);
            // architect review is one per rule (the checker keys a decide ask per place, reason:{row id}: Europa's 70
            // rules with a call were 317 "calls", the live eval of 2026-12-15, finding U9), and the rules to check by hand
            // one per law section (GOD-20); a rule ticked Reviewed is still to do: a tick never changes a count (GOD-30,
            // the pane design pass: the rule stays open, its row saying "Reviewed by you · still open")
            if (job != Job.Review)
                return;
            if (hand is not null && hand.ByRule.TryGetValue(r.RuleKey, out var section))
            {
                sections.Add(section.Key);
                Keys(Job.Review).Add(SectionItem + section.Key);
            }
            else
                Keys(Job.Review).Add(r.RuleKey);
        }
        IEnumerable<FixGroup> groups = work.Told ? model.WholeFix ?? model.Fix : [];   // untold: no ask told apart
        foreach (var g in groups)
            foreach (var c in g.Cards)
            {
                if (JobOf(c) is not { } job || !seen.Add(c.Kind + "|" + c.Key))
                    continue;
                var waiting = c.Rows.Where(InReview).ToList();
                if (waiting.Count == 0)
                    continue;
                if (job != Job.Review)
                    Keys(job).Add(job == Job.Fix ? CauseOf(c) : job == Job.Checklist ? c.Field! : c.Key);
                foreach (var r in waiting)
                {
                    Add(r, job);
                    if (job == Job.Fix)
                    {
                        if (!fixOwners.TryGetValue(r.Id, out var owners))
                            fixOwners[r.Id] = owners = [];
                        owners.Add(c.Owner);
                    }
                }
            }
        // every other result in review, and every open place of a rule to check by hand: architect review (never only
        // under All: GOD-20's "nothing hidden")
        var byHandPlaces = work.ByHandPlaces.Values.SelectMany(p => p).Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var r in AllRows(model).Concat(work.ByHandPlaces.Values.SelectMany(p => p)))
            if ((InReview(r) || byHandPlaces.Contains(r.Id)) && !rows.ContainsKey(r.Id))
                Add(r, Job.Review);
        int N(Job j) => keys.TryGetValue(j, out var s) ? s.Count : 0;
        return new JobTally(new JobCounts(work.Fails.Count, N(Job.Checklist), N(Job.Question), N(Job.Fix), N(Job.Review), work.Complies)
                            { Sections = sections.Count },
                            rows.ToDictionary(kv => kv.Key, kv => (IReadOnlySet<Job>)kv.Value, StringComparer.Ordinal))
        {
            // a result said Gordium's limit only where every fix it asks is one (one of the architect's: "Your fix")
            GordiumFix = fixOwners.Where(kv => kv.Value.All(o => o == BlockerOwner.Gordium)).Select(kv => kv.Key).ToHashSet(StringComparer.Ordinal),
        };
    }

    /// <summary>Every result the code books' tree lists, and every result What to fix's groups hold.</summary>
    private static IEnumerable<ResultRow> AllRows(ResultViewsModel model)
    {
        IEnumerable<ResultRow> Under(CodeNode n) => n.Rows.Concat(n.Children.SelectMany(Under));
        return model.Code.SelectMany(Under)
                    .Concat((model.WholeFix ?? model.Fix).SelectMany(g => g.Rows.Concat(g.Cards.SelectMany(c => c.Rows))));
    }

    /// <summary>What a law section of rules to check by hand is counted under (never a rule key: those have no unit separator).</summary>
    private const string SectionItem = "\u001fsection:";

    /// <summary>"36 sections to check by hand" (GOD-20).</summary>
    public static string SectionsWords(int n) => n == 1 ? "1 section to review" : $"{n} sections to review";

    /// <summary>"20 on the checklist", "2 questions", "20 fixes", "33 for architect review": a job's count in words.</summary>
    public static string Words(Job j, int n) => j switch
    {
        Job.Checklist => $"{n} on the checklist",
        Job.Question => n == 1 ? "1 question" : $"{n} questions",
        Job.Fix => n == 1 ? "1 fix" : $"{n} fixes",
        _ => $"{n} for architect review",
    };

    /// <summary>The pane's line under the verdict, in jobs (plan A4): "2 fail · 100 to do · 36 sections to check by hand ·
    /// 8 not checked yet" (the passes are the ✓ button's, beside it). The two job buttons' counts added (Needs input and
    /// Architect review, GOD-20) are said as "N to do" and, the law sections of rules to check by hand among them, "M
    /// sections to check by hand" (<see cref="JobCounts.Sections"/>), so nothing is counted twice or left out. Zero
    /// counts are left out. The Summary, Excel and the ribbon's badge
    /// keep the rule counts (a permit's record counts rules); the verdict above is the same everywhere.</summary>
    /// <remarks><paramref name="reviewDone"/>: the rules the architect ticked done, which leave Architect review's count
    /// but are still open: said ("2 rules checked by you"), never left out of the line (A4's review round 2).</remarks>
    public static string Line(RuleWork work, JobCounts jobs, int reviewDone = 0)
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
        {
            if (jobs.Items > 0)
                parts.Add($"{jobs.Items} to do");
            if (jobs.Sections > 0)
                parts.Add(SectionsWords(jobs.Sections));
        }
        else if (work.FromYou.Count > 0)
            // a safety net: since GOD-20 every result waiting on the architect has a job, so this shouldn't be reached;
            // were one ever left without, its rules are said, never hidden
            parts.Add($"{RuleCounts.RulesWords(work.FromYou.Count)} {(work.FromYou.Count == 1 ? "waits" : "wait")} on you");
        if (reviewDone > 0)
            parts.Add($"{RuleCounts.RulesWords(reviewDone)} checked by you");
        var notCheckedRules = work.NotChecked.Count - work.NotCheckedBooks.Count;
        if (notCheckedRules > 0)
            parts.Add($"{notCheckedRules} not checked yet");
        parts.AddRange(work.NotCheckedBooks);
        if (work.LawsDown.Count > 0)
            parts.Add(work.LawsDown.Count == 1 ? "1 law didn't run" : $"{work.LawsDown.Count} laws didn't run");
        return string.Join(" · ", parts);
    }
}
