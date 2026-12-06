using Gordium.Worker;

namespace Gordium.Revit.Reading;

// One unit on screen (the architect-experience redesign, Ben's decision 5 of 2026-12-06: "count rules, not places,
// everywhere on screen"): the checker answers a rule once per place it checks it in (a door width rule is 24 results on 24
// doors), so a count of results read as 24 problems where there is one rule to fix. Every count the pane says is of rules,
// each rule once, with how many places in brackets where they differ ("2 rules fail (3 places)"); the places stay one click
// away (the rule's rows) and in Excel. Display only: a verdict is never changed, merged or dropped.

/// <summary>How many rules have a verdict as their worst, and in how many places they have it.</summary>
/// <param name="Verdict">The verdict.</param>
/// <param name="Rules">The rules whose worst verdict this is (each rule once, whatever its places say).</param>
/// <param name="Places">The results of those rules with this verdict.</param>
public sealed record RuleTally(Verdict Verdict, int Rules, int Places);

/// <summary>Counting by rule. A rule's verdict is its worst place's (<see cref="Worst"/>): a rule that fails in one place
/// and complies in nine fails, never complies, so no count is ever kinder than a place it stands for. Each rule is counted
/// once, so the counts of a set of results add up to its rules.</summary>
public static class RuleCounts
{
    /// <summary>The verdicts worst first: a rule is counted under the first of them any of its places has.</summary>
    public static IReadOnlyList<Verdict> Worst { get; } =
        [Verdict.DoesNotComply, Verdict.NeedsReview, Verdict.NotChecked, Verdict.MetAsStated, Verdict.Complies, Verdict.NotApplicable];

    /// <summary>The order the tallies are said in: the pane's summary order (what complies before what is met as stated,
    /// as the line always said them).</summary>
    public static IReadOnlyList<Verdict> Said { get; } =
        [Verdict.DoesNotComply, Verdict.NeedsReview, Verdict.NotChecked, Verdict.Complies, Verdict.MetAsStated, Verdict.NotApplicable];

    private static int Rank(Verdict v) => Worst.ToList().IndexOf(v) is var i and >= 0 ? i : 1;   // an unknown word: needs review

    /// <summary>Each rule's worst verdict, by its key.</summary>
    public static IReadOnlyDictionary<string, Verdict> ByRule(IEnumerable<(Verdict Verdict, string Rule)> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        var worst = new Dictionary<string, Verdict>(StringComparer.Ordinal);
        foreach (var (v, rule) in results)
            if (!worst.TryGetValue(rule, out var had) || Rank(v) < Rank(had))
                worst[rule] = v;
        return worst;
    }

    /// <summary>The tallies of <paramref name="results"/> (a verdict and its rule each), in the said order, zero counts
    /// left out: each rule under its worst verdict, with the places it has that verdict in.</summary>
    public static IReadOnlyList<RuleTally> Of(IEnumerable<(Verdict Verdict, string Rule)> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        var list = results.ToList();
        var worst = ByRule(list);
        return [.. Said.Select(v => new RuleTally(v, worst.Count(w => w.Value == v),
                                                    list.Count(r => r.Verdict == v && worst[r.Rule] == v)))
                        .Where(t => t.Rules > 0)];
    }

    /// <summary>The tallies of result rows (<see cref="ResultRow.RuleKey"/>).</summary>
    public static IReadOnlyList<RuleTally> Of(IEnumerable<ResultRow> rows) =>
        Of((rows ?? throw new ArgumentNullException(nameof(rows))).Select(r => (r.Verdict, r.RuleKey)));

    /// <summary>How many distinct rules <paramref name="rows"/> are of.</summary>
    public static int Rules(IEnumerable<ResultRow> rows) =>
        (rows ?? throw new ArgumentNullException(nameof(rows))).Select(r => r.RuleKey).Distinct(StringComparer.Ordinal).Count();

    /// <summary>How many of <paramref name="rows"/>' rules have <paramref name="verdict"/> as their worst.</summary>
    public static int Rules(IEnumerable<ResultRow> rows, Verdict verdict) =>
        Of(rows).FirstOrDefault(t => t.Verdict == verdict)?.Rules ?? 0;

    /// <summary>" (3 places)" after a count of rules, or "" when every rule is one place (the count says it all).</summary>
    public static string PlacesWords(int rules, int places) =>
        places == rules ? "" : places == 1 ? " (1 place)" : $" ({places} places)";

    /// <summary>"1 rule", "12 rules".</summary>
    public static string RulesWords(int n) => n == 1 ? "1 rule" : $"{n} rules";

    /// <summary>"2 rules fail (3 places)", "1 rule fails".</summary>
    public static string FailWords(int rules, int places) =>
        (rules == 1 ? "1 rule fails" : $"{rules} rules fail") + PlacesWords(rules, places);

    /// <summary>The words of one tally, as the summary line says them: "2 rules fail", "600 need review", "41 comply".
    /// The first tally of a line names "rules"; the rest follow it ("2 rules fail · 600 need review").</summary>
    public static string Words(RuleTally t, bool first, bool past = false)
    {
        ArgumentNullException.ThrowIfNull(t);
        var one = t.Rules == 1;
        var verb = (past, t.Verdict) switch
        {
            (false, Verdict.DoesNotComply) => one ? "fails" : "fail",
            (false, Verdict.NeedsReview) => one ? "needs review" : "need review",
            (false, Verdict.NotChecked) => "not checked yet",
            (false, Verdict.MetAsStated) => "met (as you stated)",
            (false, Verdict.Complies) => one ? "complies" : "comply",
            (false, Verdict.NotApplicable) => one ? "doesn't apply" : "don't apply",
            (true, Verdict.DoesNotComply) => "failed",
            (true, Verdict.NeedsReview) => "needed review",
            (true, Verdict.NotChecked) => one ? "wasn't checked yet" : "weren't checked yet",
            (true, Verdict.MetAsStated) => one ? "was met (as you stated)" : "were met (as you stated)",
            (true, Verdict.Complies) => "complied",
            (true, Verdict.NotApplicable) => "didn't apply",
            _ => one ? "needs review" : "need review",
        };
        return first ? $"{RulesWords(t.Rules)} {verb}" : $"{t.Rules} {verb}";
    }

    /// <summary>The summary line: "2 rules fail · 600 need review · 41 comply · 22 don't apply" (each rule once, worst
    /// first), "No results" for none. Places aren't said here: the headline says them where they differ.</summary>
    public static string Line(IReadOnlyList<RuleTally> tallies, bool past = false)
    {
        ArgumentNullException.ThrowIfNull(tallies);
        return tallies.Count == 0 ? "No results" : string.Join(" · ", tallies.Select((t, i) => Words(t, i == 0, past)));
    }

    /// <summary>"1,233 results" said as places: "on 1,233 places" for the tooltip that keeps the places one look away.</summary>
    public static string PlacesTooltip(IReadOnlyList<RuleTally> tallies)
    {
        ArgumentNullException.ThrowIfNull(tallies);
        return string.Join("\n", tallies.Select(t => $"{Words(t, true)}: {(t.Places == 1 ? "1 place" : $"{t.Places} places")}"));
    }
}
