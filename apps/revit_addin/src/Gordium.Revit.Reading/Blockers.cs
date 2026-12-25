using System.Globalization;

namespace Gordium.Revit.Reading;

/// <summary>Whose fix a blocker is (GOD-18, the checker's <c>owner</c> on an ask, from its reviewed table
/// design_checker/blockers.yaml).</summary>
public enum BlockerOwner
{
    /// <summary>The architect's: something in the model to fix, or a fact to state.</summary>
    You,
    /// <summary>A limit of Gordium's own: the model may be fine; Gordium can't measure this yet.</summary>
    Gordium,
}

/// <summary>One thing many results wait on (GOD-18): a cause the checker asks of the architect (a fix in the model by
/// cause, a checklist line, a question), how many results in review wait on it, how many it alone holds back, and whose
/// fix it is.</summary>
/// <param name="Key">Its key: the job and its cause (<see cref="PaneJobs.CauseOf"/> for a fix).</param>
/// <param name="Job">The job it is (a fix, a checklist line, a question; an open question about the law): the filter that
/// lists it (Needs input; Architect review for an open question).</param>
/// <param name="Card">Its first card (its headline and elements).</param>
/// <param name="Owner">Whose fix: Gordium's only where every card of the cause says so; null where the checker says neither.</param>
/// <param name="Waiting">The results in review waiting on it, each once.</param>
/// <param name="Settles">Of those, the results nothing else holds back (every thing they ask of the architect is this).</param>
/// <param name="Elements">The elements its cards name, each once.</param>
public sealed record Blocker(string Key, Job Job, FixCard Card, BlockerOwner? Owner, IReadOnlyList<ResultRow> Waiting, int Settles,
                             IReadOnlyList<string> Elements)
{
    /// <summary>The filter that lists its results (GOD-121: a filter lists its own rules', <see cref="PaneTree.FilterRules"/>):
    /// the one whose rules hold most of them, Needs input on a tie; its job's (<see cref="PaneTree.FilterOf(Job)"/>) where
    /// none is in either (they fail).</summary>
    public PaneFilter Filter { get; init; } = PaneTree.FilterOf(Job);

    /// <summary>"12 rooms", "57 doors": the elements it names, counted by its results' part; null where it names none.</summary>
    public string? ElementWords => Elements.Count == 0 ? null : IssueGroups.Count(Elements.Count, Waiting.Select(r => r.Part).FirstOrDefault(p => p is not null));
}

/// <summary>The blockers line of the tree: one blocker, said once with its reach, opening the filter that lists it.</summary>
public sealed record BlockerEntry(Blocker Blocker, bool Stale) : ListEntry
{
    /// <summary>Its key: the filter it opens (a key toggles it, as a filter button does).</summary>
    public string Key => PaneTree.FilterKey(Blocker.Filter);
}

/// <summary>The head over the blockers: "What holds most results back".</summary>
public sealed record BlockersHeadEntry(int Shown, int More) : ListEntry;

/// <summary>
/// The real blockers (GOD-18; docs/decisions/2026-12-17_blockers.md): when many results wait on one thing, the tree says
/// it once at its top, with its reach ("Fix the model so the door occupant load can be measured · 57 doors · 57 results
/// wait on this · settles 57"), whose fix it is ("Your fix" or "Gordium can't measure this yet": never "Fix the model"
/// for a Gordium limit, the checker's reviewed table), and a press opens the filter that lists it (Needs input, or
/// Architect review for an open question about the law: GOD-20). Only what the checker asks counts; nothing here makes or changes a verdict, a count or a job.
/// </summary>
public static class Blockers
{
    /// <summary>The fewest results a blocker holds back to be said at the top: fewer are said on their own rows.</summary>
    public const int MinReach = 5;

    /// <summary>How many blockers are said at the top, the biggest first (the rest are under their filters).</summary>
    public const int Shown = 3;

    /// <summary>"Your fix".</summary>
    public const string YourFix = "Your fix";

    /// <summary>"Gordium can't measure this yet".</summary>
    public const string GordiumLimit = "Gordium can't measure this yet";

    /// <summary>The head's words.</summary>
    public const string HeadWords = "What holds most results back";

    /// <summary>The checker's owner word as an owner ("you", "gordium"); null for none or a word this doesn't know.</summary>
    public static BlockerOwner? OwnerOf(string? word) => word switch
    {
        "you" => BlockerOwner.You,
        "gordium" => BlockerOwner.Gordium,
        _ => null,
    };

    /// <summary>"Your fix" or "Gordium can't measure this yet".</summary>
    public static string Words(BlockerOwner owner) => owner == BlockerOwner.Gordium ? GordiumLimit : YourFix;

    /// <summary>A blocker's hover on its owner: what it means.</summary>
    public static string OwnerTip(BlockerOwner owner) => owner == BlockerOwner.Gordium
        ? "A limit of Gordium's own: the model may be fine. Gordium can't measure this yet, so a person reviews these results."
        : "Yours to fix: something in the model to fix, or a fact to state. Once it is, run the check again.";

    /// <summary>The filter that lists a job's results (<see cref="PaneTree.FilterOf(Job)"/>).</summary>
    public static PaneFilter FilterOf(Job job) => PaneTree.FilterOf(job);

    /// <summary>"57 results wait on this · settles 40", or "· settles all" where it holds back every one alone.</summary>
    public static string ReachWords(Blocker b)
    {
        ArgumentNullException.ThrowIfNull(b);
        var n = b.Waiting.Count;
        var waiting = n.ToString(CultureInfo.InvariantCulture) + (n == 1 ? " result waits on this" : " results wait on this");
        return b.Settles == n ? waiting + " · settles " + (n == 1 ? "it" : "all " + n.ToString(CultureInfo.InvariantCulture))
             : b.Settles > 0 ? waiting + " · settles " + b.Settles.ToString(CultureInfo.InvariantCulture)
             : waiting;
    }

    /// <summary>A blocker's headline under its owner's label, never saying the label again: a Gordium limit's
    /// "Gordium can't measure this yet (door occupant load): review it" under "Gordium can't measure this yet" is
    /// "door occupant load: review it" (review round 2); any other headline as it is.</summary>
    public static string LineWords(Blocker b)
    {
        ArgumentNullException.ThrowIfNull(b);
        var h = b.Card.Headline;
        // a measure by hand says it too: "Measure the serves sleeping loft by hand: Gordium doesn't measure it yet"
        // (live eval of #518) is "Serves sleeping loft: measure it by hand"
        if (b.Owner == BlockerOwner.Gordium && MeasureByHand.Match(h) is { Success: true } m)
            return char.ToUpperInvariant(m.Groups["what"].Value[0]) + m.Groups["what"].Value[1..] + ": measure it by hand";
        if (b.Owner is not { } o || !h.StartsWith(Words(o), StringComparison.Ordinal))
            return h;
        var rest = h[Words(o).Length..].Trim();
        if (rest.StartsWith('(') && rest.IndexOf(')', StringComparison.Ordinal) is var close and > 0)
            rest = rest[1..close] + rest[(close + 1)..];
        rest = rest.TrimStart(':', ' ');
        return rest.Length == 0 ? h : char.ToUpperInvariant(rest[0]) + rest[1..];
    }

    // the checker's headline for a measure Gordium doesn't take (design_checker/ui_data.py _from_cause)
    private static readonly System.Text.RegularExpressions.Regex MeasureByHand =
        new(@"^Measure the (?<what>.+) by hand: Gordium doesn't measure it yet$", System.Text.RegularExpressions.RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1));

    /// <summary>"Open in Needs input".</summary>
    public static string OpenWords(Blocker b) => "Open in " + PaneTree.FilterWord((b ?? throw new ArgumentNullException(nameof(b))).Filter);

    /// <summary>A blocker as a screen reader says it.</summary>
    public static string Spoken(BlockerEntry e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var b = e.Blocker;
        return string.Join(", ", new[] { b.Owner is { } o ? Words(o) : null, LineWords(b), b.ElementWords, ReachWords(b), OpenWords(b) }.OfType<string>());
    }

    /// <summary>
    /// The blockers of <paramref name="model"/>, biggest first: each fix by cause (<see cref="PaneJobs.CauseOf"/>), each
    /// checklist line and each question, with the results in review waiting on it (never a result whose law isn't in
    /// force: <see cref="RuleWork.LawsDown"/>); those holding back at least <see cref="MinReach"/> results.
    /// </summary>
    public static IReadOnlyList<Blocker> Of(ResultViewsModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var work = model.Work;
        if (!work.Told)
            return [];
        var cards = new Dictionary<string, (Job Job, List<FixCard> Cards)>(StringComparer.Ordinal);
        var order = new List<string>();
        // each result's blockers: what it asks of the architect, by key (what "settles" counts)
        var asked = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var g in model.WholeFix ?? model.Fix)
            foreach (var c in g.Cards)
            {
                // a decision, or the code's words to check, is no blocker (docs/decisions/2026-12-17_blockers.md); an open
                // question about the law may be one, as before GOD-20 moved it to Architect review
                if (PaneJobs.JobOf(c) is not { } job || c.Kind is FixKind.Decide or FixKind.Confirm || !seen.Add(c.Kind + "|" + c.Key))
                    continue;
                var key = job + ":" + (job == Job.Fix ? PaneJobs.CauseOf(c) : job == Job.Checklist ? c.Field! : c.Key);
                if (!cards.TryGetValue(key, out var had))
                {
                    cards[key] = had = (job, []);
                    order.Add(key);
                }
                had.Cards.Add(c);
                foreach (var r in c.Rows.Where(r => Waits(r, work)))
                {
                    if (!asked.TryGetValue(r.Id, out var mine))
                        asked[r.Id] = mine = new HashSet<string>(StringComparer.Ordinal);
                    mine.Add(key);
                }
            }
        var list = new List<Blocker>();
        foreach (var key in order)
        {
            var (job, cs) = cards[key];
            var waiting = cs.SelectMany(c => c.Rows).Where(r => Waits(r, work)).DistinctBy(r => r.Id).ToList();
            if (waiting.Count < MinReach)
                continue;
            var owners = cs.Select(c => c.Owner).ToList();
            BlockerOwner? owner = owners.All(o => o == BlockerOwner.Gordium) ? BlockerOwner.Gordium
                                : owners.Any(o => o is not null) ? BlockerOwner.You : null;
            var settles = waiting.Count(r => asked.TryGetValue(r.Id, out var mine) && mine.Count == 1);
            int input = waiting.Count(r => work.FromYou.Contains(r.RuleKey)), review = waiting.Count(r => work.ByHand.Contains(r.RuleKey));
            list.Add(new Blocker(key, job, cs[0], owner, waiting, settles, [.. cs.SelectMany(c => c.Elements).Distinct(StringComparer.Ordinal)])
            {
                Filter = input == 0 && review == 0 ? PaneTree.FilterOf(job) : input >= review ? PaneFilter.NeedsInput : PaneFilter.Review,
            });
        }
        return [.. list.OrderByDescending(b => b.Waiting.Count)];          // stable: ties keep the answer's order
    }

    private static bool Waits(ResultRow r, RuleWork work) =>
        r.Verdict == Gordium.Worker.Verdict.NeedsReview && !work.LawsDown.Contains(r.RuleKey);

    /// <summary>The blockers said at the top of the tree (under All: the whole of what is open): a head and the biggest
    /// <see cref="Shown"/>, each opening its filter; nothing where none holds back <see cref="MinReach"/> results.</summary>
    internal static void Entries(List<ListEntry> entries, ResultViewsModel model, PaneFilter filter, bool stale)
    {
        if (filter != PaneFilter.All)
            return;
        var all = Of(model);
        if (all.Count == 0)
            return;
        entries.Add(new BlockersHeadEntry(Math.Min(Shown, all.Count), Math.Max(0, all.Count - Shown)));
        foreach (var b in all.Take(Shown))
            entries.Add(new BlockerEntry(b, stale));
    }
}
