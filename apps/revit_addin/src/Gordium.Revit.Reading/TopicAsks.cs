namespace Gordium.Revit.Reading;

// The questions inside each topic (the architect-experience redesign, Ben's decision of 2026-12-06: "Questions sit inside
// each topic: at most 3 shown, ranked by rules settled; the rest under 'N more questions' in the topic, never dropped;
// their rules stay needs review, counted and exported"). What a topic's results wait on, asked where the architect is
// looking: the questions about the project (the questions card's), the marks to set on elements, a survey, each card once
// per topic, ranked by how many of the topic's rules in review it affects (#438's count, by rule: the rules with a place
// waiting on it; the asks line says apart how many the shown asks fully settle). Display only: no question is
// dropped (the rest folded under "N more"), no result changes, and a question left blank leaves its rules in review.

/// <summary>One thing a topic's results wait on: its card (a question, a mark, a survey) holding only the topic's results
/// in review waiting on it, the question as the card asks it where it is one (with its Setup field, on that same card),
/// and how many of the topic's rules it affects (a place of the rule waits on it; whether answering it alone settles the
/// rule is the asks line's count, <see cref="TopicAskList.RulesSettled"/>).</summary>
public sealed record TopicAsk(FixCard Card, ProjectQuestion? Question, int Rules);

/// <summary>A topic's asks: those shown (at most <see cref="TopicAsks.Shown"/>) and the rest, folded.</summary>
public sealed record TopicAskList(IReadOnlyList<TopicAsk> First, IReadOnlyList<TopicAsk> More, int RulesSettled, int RulesInTopic)
{
    /// <summary>"3 answers settle 14 of 18 rules here", or "1 answer settles 2 of 5 rules here": the shown asks' rules
    /// (each rule once) of the topic's rules in review.</summary>
    public string Words
    {
        get
        {
            var n = First.Count;
            // every rule in review here also fails here: no answer settles one, so none is promised
            if (RulesInTopic == 0)
                return n == 1 ? "1 thing to answer here" : $"{n} things to answer here";
            return $"{n} {(n == 1 ? "answer settles" : "answers settle")} {RulesSettled} of {RuleCounts.RulesWords(RulesInTopic)} here";
        }
    }

    /// <summary>"2 more questions", folded under the shown ones (never dropped).</summary>
    public string MoreWords => More.Count == 1 ? "1 more question" : $"{More.Count} more questions";
}

public static class TopicAsks
{
    /// <summary>How many asks a topic shows before "N more questions" (Ben's decision: at most 3).</summary>
    public const int Shown = 3;

    /// <summary>The kinds of work asked inside a topic: what the architect answers or sets (a question about the project,
    /// a mark on elements, a survey). The code's words to check and the decisions it leaves to judgment stay on each
    /// result's own page (they are a person's reading, not a question).</summary>
    public static bool AskedInTopic(FixKind kind) => kind is FixKind.Answer or FixKind.Mark or FixKind.Survey;

    /// <summary>The asks of <paramref name="box"/>'s results in review in <paramref name="model"/>'s What to fix groups,
    /// each card once, ranked by the topic's rules it affects (then the answer's order); the questions as the questions
    /// card asks them (<paramref name="fields"/>, <paramref name="draft"/>: a follow-up held back isn't one yet).</summary>
    public static TopicAskList Of(ResultViewsModel model, TopicBox box, IReadOnlyList<SetupField>? fields, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(box);
        var mine = box.Rows.Where(r => r.Verdict == Gordium.Worker.Verdict.NeedsReview).ToList();
        var ids = mine.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        // the questions as the card shows them (a follow-up held back until its parent is answered is asked on its
        // parent, the parent's card carrying its results: review round 1, those cards are new copies, so they are taken as
        // the card gives them, never looked up among the group's own); the marks and surveys as their groups hold them
        var asks = new List<TopicAsk>();
        foreach (var g in model.Fix.Where(g => AskedInTopic(g.Kind)))
        {
            var cards = g.Kind == FixKind.Answer
                ? ProjectQuestions.Of(g, fields, draft).Select(q => (q.Card, (ProjectQuestion?)q))
                : g.Cards.Select(c => (c, (ProjectQuestion?)null));
            foreach (var (c, q) in cards)
            {
                var here = c.Rows.Where(r => ids.Contains(r.Id)).ToList();
                if (here.Count == 0)
                    continue;
                // the topic's slice of the card (review round 1): its count, its spoken words and the results it opens
                // to are this topic's, as its rank is, never every topic's results waiting on it
                var slice = c with { Rows = here };
                asks.Add(new TopicAsk(slice, q is null ? null : q with { Card = slice }, RuleCounts.Rules(here)));
            }
        }
        var ranked = asks.Select((a, i) => (a, i)).OrderByDescending(x => x.a.Rules).ThenBy(x => x.i).Select(x => x.a).ToList();
        var first = ranked.Take(Shown).ToList();
        // what the shown asks settle (independent review of PR 4: any place of a rule on a shown ask counted the rule, though
        // that place could also wait on a folded ask, a held-back follow-up or the code's words, another place of it on
        // something else, or the rule fail elsewhere in the topic): a rule only when it is in review here, not failing
        // (its worst over the topic), and every one of its places in review waits on nothing but the shown asks' cards
        var shownCards = first.Select(a => (a.Card.Kind, a.Card.Key)).ToHashSet();
        var waitsOn = model.Fix.SelectMany(g => g.Cards).SelectMany(c => c.Rows.Select(r => (r.Id, Card: (c.Kind, c.Key))))
                           .ToLookup(x => x.Id, x => x.Card, StringComparer.Ordinal);
        var worst = RuleCounts.ByRule(box.Rows.Concat(box.SettledRows).Select(r => (r.Verdict, r.RuleKey)));
        var inReview = mine.Where(r => worst[r.RuleKey] == Gordium.Worker.Verdict.NeedsReview).ToList();
        bool Settled(ResultRow r) => waitsOn[r.Id].Any() && waitsOn[r.Id].All(shownCards.Contains);
        var settled = inReview.GroupBy(r => r.RuleKey, StringComparer.Ordinal).Count(g => g.All(Settled));
        return new TopicAskList(first, ranked.Skip(Shown).ToList(), settled, RuleCounts.Rules(inReview));
    }
}
