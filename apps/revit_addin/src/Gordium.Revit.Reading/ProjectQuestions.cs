namespace Gordium.Revit.Reading;

// "Answer N questions about the project" asks its questions in the card (UI polish changes 22 and 23; Ben approved
// 2026-11-23: answered in the pane, written only on Save, as one undo). Each question is one of the checker's asks for
// a project fact (asks[].field, "facts.corner_lot", "building.occupancy_groups"), matched to the Setup form's own field
// for that fact (the mark that feeds it: SetupField.Mark.Feeds), so the same control, the same allowed values and the
// same write (SetupDraft.Writes) answer it here as in Setup. Revit-free and tested. The rules: nothing is written until
// Save, and then only what the architect chose here (a blank stays blank); a question Gordium has no field for says so
// and is never dropped; "asked by N rules" is the count of the rules whose results wait on it, each once.

/// <summary>One question of the card: the checker's ask (its headline and the rows waiting on it) and the Setup field
/// that answers it, or null when Gordium has no field for it in Revit yet.</summary>
public sealed record ProjectQuestion(FixCard Card, SetupField? Field)
{
    /// <summary>How many of the checker's results wait on it.</summary>
    public int Affects => Card.Rows.Count;

    /// <summary>How many rules wait on it, each once (Ben's decision 5 of 2026-12-06: what the card says).</summary>
    public int Rules => RuleCounts.Rules(Card.Rows);
}

public static class ProjectQuestions
{
    /// <summary>How many questions show before "+ N more questions".</summary>
    public const int ShownAtFirst = 5;

    /// <summary>The card's line about saving (strings.md: "Set on Project Information. Nothing is saved until you click
    /// Save.").</summary>
    public const string NothingSaved = "Nothing is saved until you click Save at the foot of the pane. Save is one step you can undo (Ctrl+Z).";

    /// <summary>Why the checker still asks a question whose field already holds a usable value (GOD-12 item 4: the use and
    /// the occupancy group disagreeing asked "Set the building's use" again over a use already set, its reason hidden, so
    /// it looked like a question that wouldn't go away): "Asked again because " and the checker's own reason
    /// (<see cref="FixCard.Why"/>). Null when the field is blank or its own problem says why (<see cref="SetupField.Problem"/>),
    /// when the architect's choice in the card changes it (the reason is about what the field held), when the checker
    /// gave no reason, or when the results are out of date (<paramref name="stale"/>: the reason is the last check's,
    /// about what the fields held then, and the field shows what they hold now: review round 1). Never hides the
    /// question: asking again is right while the checker still asks.</summary>
    public static string? StillAsked(ProjectQuestion q, bool changed, bool stale)
    {
        ArgumentNullException.ThrowIfNull(q);
        if (changed || stale || q.Field is not { IsSet: true } || string.IsNullOrWhiteSpace(q.Card.Why))
            return null;
        return StillAskedLead + q.Card.Why.Trim();
    }

    /// <summary>The start of <see cref="StillAsked"/>'s line.</summary>
    public const string StillAskedLead = "Asked again because ";

    /// <summary>What a question Gordium has no field for says.</summary>
    public const string NoField = "Gordium has no field for this in Revit yet. Decide it by hand from its results.";

    /// <summary>The questions of an "Answer" group the card shows, each with its field: in its cards' order (the most
    /// results first), a follow-up right after the question it hangs on (<see cref="FixCard.DependsOn"/>). A follow-up
    /// whose parent is asked here is held back until the parent is answered (chosen in <paramref name="draft"/>, or
    /// what its mark holds), hidden once that answer makes it moot, and shown once it is answered otherwise. Its results
    /// are never dropped: a follow-up not shown leaves them on its nearest shown parent (they wait on that question
    /// first), still in review.</summary>
    public static IReadOnlyList<ProjectQuestion> Of(FixGroup group, IReadOnlyList<SetupField>? fields, SetupDraft? draft = null)
    {
        ArgumentNullException.ThrowIfNull(group);
        var all = fields ?? [];
        string? AnswerOf(FixCard parent) =>
            FieldFor(parent.Field, all) is not { } f ? null
            : draft?.Chosen(f.Mark) ?? (f.IsSet ? f.CurrentChoice?.Value ?? f.Current : null);
        return [.. Arrange(group.Cards, AnswerOf).Select(c => new ProjectQuestion(c, FieldFor(c.Field, all)))];
    }

    /// <summary>What a follow-up question is in the card now.</summary>
    private enum Shown { Yes, Held, Moot }

    /// <summary>The cards the questions card shows, in its order (<see cref="Of"/>), given the answer each parent question
    /// has (<paramref name="answerOf"/>: null while unanswered). A follow-up is held back or hidden only when the
    /// question it hangs on is one of <paramref name="cards"/> (else its parent is answered in the project already,
    /// and the checker still asks it); a shown card carries the results of the follow-ups not shown under it.</summary>
    public static IReadOnlyList<FixCard> Arrange(IReadOnlyList<FixCard> cards, Func<FixCard, string?> answerOf)
    {
        ArgumentNullException.ThrowIfNull(cards);
        ArgumentNullException.ThrowIfNull(answerOf);
        var byField = new Dictionary<string, FixCard>(StringComparer.Ordinal);
        foreach (var c in cards)
            if (c.Field is { Length: > 0 } f)
                byField.TryAdd(f, c);
        FixCard? Named(FixCard c) =>
            c.DependsOn is { } d && byField.TryGetValue(d.Field, out var p) && !ReferenceEquals(p, c) ? p : null;
        // a card whose chain of parents loops (two follow-ups naming each other) is asked as any other: never held
        // back on a question that is itself held back on it
        bool Loops(FixCard c)
        {
            var seen = new HashSet<FixCard>(ReferenceEqualityComparer.Instance) { c };
            for (var p = Named(c); p is not null; p = Named(p))
                if (!seen.Add(p))
                    return true;
            return false;
        }
        var looping = cards.Where(Loops).ToHashSet(ReferenceEqualityComparer.Instance);
        FixCard? ParentOf(FixCard c) => looping.Contains(c) ? null : Named(c);
        var state = new Dictionary<FixCard, Shown>(ReferenceEqualityComparer.Instance);
        Shown StateOf(FixCard c)
        {
            if (state.TryGetValue(c, out var s))
                return s;
            if (ParentOf(c) is not { } parent)
                return Shown.Yes;                                // no parent asked here (or a loop): asked as any other
            var ps = StateOf(parent);
            s = ps != Shown.Yes ? ps                             // under a parent held back or moot: so is this one
                : answerOf(parent) is not { } answer ? Shown.Held
                : c.DependsOn!.MootIf.Any(m => Same(m, answer)) ? Shown.Moot : Shown.Yes;
            state[c] = s;
            return s;
        }
        FixCard ShownAbove(FixCard c)
        {
            while (StateOf(c) != Shown.Yes && ParentOf(c) is { } p)    // a card not shown has a parent; no loop is followed
                c = p;
            return c;
        }
        // the results of the follow-ups not shown, on the question shown above each
        var carried = new Dictionary<FixCard, List<ResultRow>>(ReferenceEqualityComparer.Instance);
        foreach (var c in cards.Where(c => StateOf(c) != Shown.Yes))
        {
            var above = ShownAbove(c);
            if (!carried.TryGetValue(above, out var list))
                carried[above] = list = [.. above.Rows];
            foreach (var r in c.Rows)
                if (!list.Contains(r))
                    list.Add(r);
        }
        FixCard Carrying(FixCard c) =>
            carried.TryGetValue(c, out var rows) && rows.Count > c.Rows.Count ? c with { Rows = rows } : c;
        // each question shown, then the follow-ups shown under it (in the cards' order)
        var shown = cards.Where(c => StateOf(c) == Shown.Yes).ToList();
        var placed = new HashSet<FixCard>(ReferenceEqualityComparer.Instance);
        var order = new List<FixCard>();
        void Place(FixCard c)
        {
            if (!placed.Add(c))
                return;
            order.Add(Carrying(c));
            foreach (var child in shown.Where(x => ReferenceEquals(ParentOf(x), c)))
                Place(child);
        }
        foreach (var c in shown.Where(c => ParentOf(c) is null))   // a card shown has no parent, or one shown
            Place(c);
        return order;
    }

    /// <summary>Whether an answer is one of the moot ones: the same word (Yes, No, a choice's word, in any case), or
    /// the same number.</summary>
    private static bool Same(string moot, string answer) =>
        string.Equals(moot.Trim(), answer.Trim(), StringComparison.OrdinalIgnoreCase)
        || double.TryParse(moot, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var a)
           && double.TryParse(answer, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var b)
           && a == b;

    /// <summary>The Setup field that answers <paramref name="field"/> (an ask's fact: the mark that feeds it), or null
    /// when Gordium has none in Revit for it (or the fact is the street edge, picked on the plan).</summary>
    public static SetupField? FieldFor(string? field, IReadOnlyList<SetupField> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        if (field is not { Length: > 0 })
            return null;
        // a mark's Feeds is the fact ("facts.corner_lot") or the fact and where else it is used ("facts.use (on
        // Project Information), rooms[].use (on a Room)")
        var f = fields.FirstOrDefault(x => x.Mark.Feeds == field || x.Mark.Feeds.StartsWith(field + " ", StringComparison.Ordinal));
        return f is { Kind: FieldKind.StreetPick } ? null : f;
    }

    // ---- questions for the topics turned on (docs/decisions/2026-12-04_check_first_topics.md, PR 2) ---------------

    /// <summary>Whether a question about <paramref name="field"/> is asked whatever topics are on: the facts the check
    /// sends nothing without (zone, use, lot surveyed, street edge) and the core building facts (occupancy groups,
    /// stories above grade plane, sprinkler system, new or existing), which decide which code governs (check-sets safety
    /// rule 5).</summary>
    public static bool AlwaysAsked(string? field) =>
        // the lot's facts too: no longer the form's gate (Ben's decision 1 of 2026-12-06), still never folded away (review round 1)
        field is { Length: > 0 } f && SetupFacts.Required.Concat(SetupFacts.AlwaysAsked).Concat(SetupSteps.AskedOfEveryProject)
            .Concat([Marks.LotSurveyed, Marks.StreetEdge])
            .Any(m => m.Feeds == f || m.Feeds.StartsWith(f + " ", StringComparison.Ordinal));

    /// <summary>The questions split by topic: those asked (always asked, <see cref="AlwaysAsked"/>, or any of whose results
    /// is listed for the topics turned on: <paramref name="listed"/>), with every question they hang on
    /// (<see cref="FixCard.DependsOn"/>: a follow-up is never asked without its parent); and the rest, for topics that
    /// are off: folded, never dropped. Each in the cards' order.</summary>
    public static (IReadOnlyList<FixCard> On, IReadOnlyList<FixCard> Off) ByTopic(IReadOnlyList<FixCard> cards, Func<ResultRow, bool> listed)
    {
        ArgumentNullException.ThrowIfNull(cards);
        ArgumentNullException.ThrowIfNull(listed);
        var on = cards.Where(c => AlwaysAsked(c.Field) || c.Rows.Any(listed)).ToHashSet(ReferenceEqualityComparer.Instance);
        var byField = new Dictionary<string, FixCard>(StringComparer.Ordinal);
        foreach (var c in cards)
            if (c.Field is { Length: > 0 } f)
                byField.TryAdd(f, c);
        for (var grew = true; grew;)
        {
            grew = false;
            foreach (var c in cards.Where(on.Contains).ToList())
                if (c.DependsOn is { } d && byField.TryGetValue(d.Field, out var parent) && on.Add(parent))
                    grew = true;
        }
        return ([.. cards.Where(on.Contains)], [.. cards.Where(c => !on.Contains(c))]);
    }

    /// <summary>The questions folded for topics that are off (<paramref name="off"/>), as the card shows them: arranged
    /// beside the questions asked (<paramref name="on"/>), so a folded follow-up whose question is asked waits for its
    /// answer and goes once that answer makes it moot, as it would in one card (review round 1); only the folded ones
    /// are given back.</summary>
    public static IReadOnlyList<ProjectQuestion> Folded(FixGroup? on, FixGroup off, IReadOnlyList<SetupField>? fields, SetupDraft? draft = null)
    {
        ArgumentNullException.ThrowIfNull(off);
        var mine = off.Cards.Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
        var both = off with { Cards = [.. on?.Cards ?? [], .. off.Cards] };
        return [.. Of(both, fields, draft).Where(q => mine.Contains(q.Card.Key))];
    }

    /// <summary>The questions in the architect's order of the topics (PR 3: <paramref name="order"/>, set keys first
    /// first): the always-asked facts first, then each question by the earliest topic of its results (a result of no
    /// topic after every topic), ties as they were (the most results first). Order only: no question added or left out.</summary>
    public static IReadOnlyList<FixCard> InTopicOrder(IReadOnlyList<FixCard> cards, IReadOnlyList<string> order, Func<ResultRow, string?> setOf)
    {
        ArgumentNullException.ThrowIfNull(cards);
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(setOf);
        int Rank(FixCard c) => AlwaysAsked(c.Field) ? -1
            : c.Rows.Select(r => setOf(r) is { } s && order.ToList().IndexOf(s) is var i and >= 0 ? i : order.Count).DefaultIfEmpty(order.Count).Min();
        return [.. cards.Select((c, i) => (c, i)).OrderBy(x => Rank(x.c)).ThenBy(x => x.i).Select(x => x.c)];
    }

    /// <summary>"3 more for topics that are off" (the fold under the questions).</summary>
    public static string OffWords(int n) => n == 1 ? "1 more for a topic that is off" : $"{n} more for topics that are off";

    /// <summary>The questions card's title when every question is for a topic that is off.</summary>
    public const string OnlyOffTitle = "Questions for topics that are off";

    /// <summary>Said under the fold: what leaving them blank does.</summary>
    public const string OffBlank = "Left blank, their results stay Needs review, never a pass.";

    /// <summary>"asked by 28 rules": how many rules ask the question, each once. Not what answering it settles: a rule
    /// that also waits on another question, a mark or a check by hand stays open after it (client-model eval of
    /// 2026-12-08: answering "No" to a question said to "affect 67 rules" moved the count by 2, as 65 of them also waited
    /// on another question). The questions are ranked by this same number (CalmPane.Asks).</summary>
    public static string AskedBy(int n) => n == 1 ? "asked by 1 rule" : $"asked by {n} rules";

    /// <summary>"Asked by 67 rules", beside a question: its rules, each once (its places are in its hover: the line beside
    /// a question stays as short as it was, so the questions card's Save stays in view).</summary>
    public static string AskedByWords(IReadOnlyCollection<ResultRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return "Asked by " + RuleCounts.RulesWords(RuleCounts.Rules(rows));
    }

    /// <summary>The fields the questions answer, each once.</summary>
    public static IReadOnlyList<SetupField> Fields(IReadOnlyList<ProjectQuestion> questions)
    {
        ArgumentNullException.ThrowIfNull(questions);
        return [.. questions.Select(q => q.Field).OfType<SetupField>().DistinctBy(f => f.Mark.Guid)];
    }

    /// <summary>How many answers a Save would write (SetupDraft.Changes: chosen, and not what the mark holds already).</summary>
    public static int Unsaved(IReadOnlyList<ProjectQuestion> questions, SetupDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        return Fields(questions).Count(draft.Changes);
    }

    /// <summary>How many answers the pane foot's one Save would write (Decision 6): every field of the project's facts
    /// the draft changes (chosen, and not what the mark holds already), each once.</summary>
    public static int PendingCount(IReadOnlyList<SetupField> fields, SetupDraft draft)
    {
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(draft);
        return fields.DistinctBy(f => f.Mark.Guid).Count(draft.Changes);
    }

    /// <summary>The writes a Save makes, and the answers it refuses with why: SetupDraft.Writes over the questions'
    /// fields only (an answer to anything else is never written from here).</summary>
    public static (IReadOnlyList<MarkWrite> Writes, IReadOnlyList<string> Problems) Writes(IReadOnlyList<ProjectQuestion> questions, SetupDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        return draft.Writes(Fields(questions));
    }

    /// <summary>The pane foot's one Save button (Decision 6, Ben 2026-12-20): "Save 2 answers and check". Shown only while
    /// an answer is pending (<paramref name="unsaved"/> above 0); its words for none are kept for a screen reader.</summary>
    public static string SaveWords(int unsaved) => unsaved switch
    {
        0 => "Save and check",
        1 => "Save 1 answer and check",
        _ => $"Save {unsaved} answers and check",
    };

    /// <summary>The words beside the foot's Save: one undo step for every answer.</summary>
    public const string OneUndo = "One undo";

    /// <summary>The foot's Save's hover words.</summary>
    public const string SaveTip = "Writes every answer you chose to Project Information as one step (Ctrl+Z undoes it), then checks the project again";

    /// <summary>The unit said beside a length's or an area's box: its symbol, and when Gordium can't read the project's
    /// units, what to type instead (feet for a length, square feet for an area: after #193 an area said "type feet").</summary>
    public static string UnitWords(LengthUnit unit)
    {
        ArgumentNullException.ThrowIfNull(unit);
        return unit.Known ? unit.Symbol
            : $"{unit.Symbol} (this project's units aren't ones Gordium reads: type {(unit.Quantity == "area" ? "square feet" : "feet")})";
    }

    /// <summary>"+ 4 more questions" / "Fewer questions".</summary>
    public static string MoreWords(int hidden, bool open) =>
        open ? "Fewer questions" : hidden == 1 ? "+ 1 more question" : $"+ {hidden} more questions";
}
