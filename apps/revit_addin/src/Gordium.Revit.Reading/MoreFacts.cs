namespace Gordium.Revit.Reading;

// Setup's last screen, More facts (GOD-21, the setup redesign Ben approved 2026-12-19): every optional fact, each with
// how many rules its answer settles, the most first, so the architect sees why one is worth answering; a fact filled
// from a map keeps its source; the top few shown, the rest under "N more facts". The counts are the last check's own
// (the worker's setup_fact_rules: design_checker/setup_facts.py settling_detail), never estimated: a fact the check
// gave no count for shows none. Revit-free: what the screen shows is decided here and tested; the Revit layer
// (MoreFactsStep) only draws it. Nothing here writes, and a blank fact stays blank (its rules say needs review).

/// <summary>One fact on the More facts screen.</summary>
/// <param name="Field">The fact's field.</param>
/// <param name="Title">How the screen asks it ("Corner lot (on two streets)?", else its label).</param>
public sealed record MoreFact(SetupField Field, string Title)
{
    /// <summary>The rules its answer alone settles, as the last check said, or null: no count known (no check held, a
    /// fact the check doesn't count, such as a zoning fact, or one answered already).</summary>
    public int? Rules { get; init; }

    /// <summary>How many more rules it settles only beside other answers (0: none).</summary>
    public int MoreRules { get; init; }

    /// <summary>The first fact those wait on, by its name on the screen (null: none named), and whether there are others.</summary>
    public string? MoreWith { get; init; }

    /// <inheritdoc cref="MoreWith"/>
    public bool MoreWithOthers { get; init; }

    /// <summary>Its answer can move the governing code, an occupant load or the routes: said in words, never a number.</summary>
    public bool Whole { get; init; }

    /// <summary>The map its shown answer came from ("City of Ithaca street centerlines"), or null: said in a chip.</summary>
    public string? Source { get; init; }
}

/// <summary>What the More facts screen shows, from a <see cref="SetupScreen"/> and the draft.</summary>
public static class MoreFacts
{
    /// <summary>The screen's name in the progress line and its question.</summary>
    public const string Name = "More facts";

    /// <summary>The note at the top.</summary>
    public const string Note = "Each one settles more rules. Blank is fine: those rules say needs review.";

    /// <summary>How many facts show before the fold.</summary>
    public const int Shown = 3;

    /// <summary>The fold's words after the top few: "14 more facts" (the view puts ▾ or ▸ before them).</summary>
    public static string FoldWords(int more) => more == 1 ? "1 more fact" : $"{more} more facts";

    /// <summary>The words under the note while no counts are held (no check yet, Revit restarted, or a core fact or the
    /// use changed since): the facts are then in the form's order, said so, never an order that looks ranked.</summary>
    public const string CountsLater = "How many rules each fact settles, and the biggest first, show after the next check.";

    /// <summary>The source chip's words: "from City of Ithaca street centerlines".</summary>
    public static string SourceWords(string source) => "from " + (source ?? throw new ArgumentNullException(nameof(source)));

    /// <summary>The screen's facts, the most rules settled first: those whose answer alone settles rules (most first),
    /// then those that settle rules only beside other answers (most first), then those that can move the whole check,
    /// then the rest in the form's order (a stable sort). The fields are the optional ones the form showed in its "More
    /// facts" fold (<see cref="SetupSteps.MoreFields"/>), never a fact that decides the code (asked with the code books)
    /// nor one folded under topics turned off.</summary>
    public static IReadOnlyList<MoreFact> Items(SetupScreen screen, SetupDraft draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(draft);
        const string building = "building.";
        static string? Key(MarkDefinition m) => m.Feeds.StartsWith(building, StringComparison.Ordinal) ? m.Feeds[building.Length..] : null;
        var fields = SetupSteps.MoreFields(screen).Where(f => !(screen.Governing?.Deciding.Contains(f.Mark) ?? false)).ToList();
        string? TitleOf(string fact) =>
            screen.Fields.FirstOrDefault(f => Key(f.Mark) == fact) is { } f ? SetupSteps.Question(f) ?? f.Label : null;
        var source = Sources(screen, draft);
        var items = new List<MoreFact>();
        foreach (var f in fields)
        {
            var item = new MoreFact(f, SetupSteps.Question(f) ?? f.Label);
            var shown = draft.Chosen(f.Mark) ?? f.CurrentChoice?.Value ?? f.Current;
            if (shown is not null && source.TryGetValue(f.Mark.Guid, out var map) && map.Value == shown)
                item = item with { Source = map.Source };
            // taken from the model by the last check: nothing for an answer to settle, so no count
            if (Key(f.Mark) is not { } fact || screen.ModelSettled.Contains(fact) || screen.SettleRules is not { } counts)
            {
                items.Add(item);
                continue;
            }
            if (counts.Whole.Contains(fact))
                item = item with { Whole = true };
            else if (counts.Alone.TryGetValue(fact, out var n))
            {
                var more = counts.With.TryGetValue(fact, out var w) ? w : null;
                item = item with
                {
                    Rules = n, MoreRules = more?.Rules ?? 0,
                    MoreWith = more?.With.Count > 0 ? TitleOf(more.With[0]) : null, MoreWithOthers = more?.With.Count > 1,
                };
            }
            items.Add(item);
        }
        static int Group(MoreFact i) => i.Rules is > 0 ? 0 : i.Rules is not null && i.MoreRules > 0 ? 1 : i.Whole ? 2 : 3;
        return [.. items.Select((item, i) => (item, i)).OrderBy(x => Group(x.item))
                        .ThenByDescending(x => x.item.Rules ?? 0).ThenByDescending(x => x.item.MoreRules)
                        .ThenBy(x => x.i).Select(x => x.item)];
    }

    /// <summary>The words under a fact's title: "settles 9 rules", "settles 9 rules; 13 more with Shafts",
    /// "settles 13 rules with Shafts", "can change results across the check", or null: no count known (never a number
    /// made up).</summary>
    public static string? RulesWords(MoreFact item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Whole)
            return BuildingChecklist.WholeWords;
        if (item.Rules is not { } n || (n == 0 && item.MoreRules == 0))
            return null;
        var with = item.MoreWith is null ? "other answers" : item.MoreWithOthers ? $"{item.MoreWith} and other answers" : item.MoreWith;
        return item.MoreRules == 0 ? "settles " + RuleCounts.RulesWords(n)
             : n == 0 ? $"settles {RuleCounts.RulesWords(item.MoreRules)} with {with}"
             : $"settles {RuleCounts.RulesWords(n)}; {item.MoreRules} more with {with}";
    }

    /// <summary><see cref="CountsLater"/> while no counts are held and a fact the check would count is on the screen;
    /// null otherwise (counts held, or only facts the check never counts, such as the lot's).</summary>
    public static string? CountsLaterWords(SetupScreen screen, IReadOnlyList<MoreFact> items) =>
        (screen ?? throw new ArgumentNullException(nameof(screen))).SettleRules is null && !screen.ResidentialHeld
        && (items ?? throw new ArgumentNullException(nameof(items))).Any(i => i.Field.Mark.Feeds.StartsWith("building.", StringComparison.Ordinal))
            ? CountsLater : null;

    /// <summary>The screen's line on the summary: "3 of 17 answered", or "Nothing else to answer".</summary>
    public static string SummaryLine(IReadOnlyList<MoreFact> items, SetupDraft draft)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(draft);
        if (items.Count == 0)
            return "Nothing else to answer";
        var answered = items.Count(i => (draft.Chosen(i.Field.Mark) ?? i.Field.CurrentChoice?.Value ?? i.Field.Current) is { Length: > 0 });
        return $"{answered} of {items.Count} answered";
    }

    /// <summary>The answers a map gave, by mark: what the address lookup the form holds offers (its value and the map it
    /// came from), only while the lookup is for the address in the box and stands by the fact (AddressFinding.Offers).</summary>
    private static Dictionary<Guid, (string Value, string Source)> Sources(SetupScreen screen, SetupDraft draft)
    {
        var out_ = new Dictionary<Guid, (string, string)>();
        var address = screen.Fields.FirstOrDefault(x => x.Mark == Marks.Address);
        var box = draft.Chosen(Marks.Address) ?? address?.Current ?? screen.ProjectAddress;
        if (screen.Lookup is not { Finding: { Found: true } found } lookup || !SetupFacts.LookupFor(lookup, box))
            return out_;
        foreach (var (mark, value, _) in found.Offers(screen.ZoningLeftOut ? null : screen.Zones))
            if (AddressFinding.FactOf(mark) is { } key && found.Sources.TryGetValue(key, out var source) && source.Length > 0)
                out_[mark.Guid] = (value, source);
        return out_;
    }
}
