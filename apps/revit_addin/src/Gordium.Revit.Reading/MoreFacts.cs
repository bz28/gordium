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
    /// fact the check doesn't count, such as a zoning fact, or one the last check took from the model).</summary>
    public int? Rules { get; init; }

    /// <summary>How many more rules it settles only beside other answers (0: none).</summary>
    public int MoreRules { get; init; }

    /// <summary>The first fact those wait on, by its name on the screen (null: none named), and whether there are others.</summary>
    public string? MoreWith { get; init; }

    /// <inheritdoc cref="MoreWith"/>
    public bool MoreWithOthers { get; init; }

    /// <summary>Its answer can move the governing code, an occupant load or the routes: said in words, never a number.</summary>
    public bool Whole { get; init; }

    /// <summary>"Yes, but 8 stairs are drawn, so Gordium doesn't use it": a "has none" tick saying Yes while the model
    /// draws its kind (GOD-88), said under it; null otherwise.</summary>
    public string? DrawnAgainst { get; init; }

    /// <summary>What Gordium found of the kind a "these are all the stairs / guards and handrails" tick states, listed
    /// beside it by level (GOD-82); null for every other fact. It never answers the tick.</summary>
    public FoundList? Found { get; init; }

    /// <summary>Another fact on step 4 whose answer alone settles exactly the rules this one's does, by its name on the
    /// screen (null: none), and whether more do (T10: "settles 62 rules" twice was one set of 62).</summary>
    public string? SameAs { get; init; }

    /// <inheritdoc cref="SameAs"/>
    public bool SameAsOthers { get; init; }

    /// <summary>Where its answer came from ("From City street centerlines": SetupDraft.SourceOf, set as the lookup's
    /// "Use …" chooses it, SetupSources.Found), or null: said in a chip. Never for an answer chosen by hand.</summary>
    public string? Source { get; init; }

    /// <summary>A line said under it, or null: the alteration level held under another method than the work area
    /// method, not used (<see cref="ExistingWorkFacts.LevelWords"/>, GOD-81).</summary>
    public string? Note { get; init; }
}

/// <summary>Step 4's questions (<see cref="MoreFacts.Asked"/>): every count of the step (its summary row, its dot, each
/// topic's fold, the folded facts' heading) is made from this one list, so they never disagree.</summary>
/// <param name="Facts">The optional facts, drawn by topic.</param>
/// <param name="Checklist">The building checklist's lines, the "What's in the building" topic.</param>
/// <param name="OffTopic">The facts only topics turned off use, folded apart.</param>
public sealed record StepFour(IReadOnlyList<MoreFact> Facts, IReadOnlyList<ChecklistItem> Checklist, IReadOnlyList<SetupField> OffTopic)
{
    /// <summary>Every field the step asks, each once.</summary>
    public IReadOnlyList<SetupField> Fields => [.. Facts.Select(f => f.Field), .. Checklist.Select(i => i.Field), .. OffTopic];

    /// <summary>How many questions the step asks.</summary>
    public int Total => Fields.Count;

    /// <summary>How many hold an answer, chosen here or saved (<see cref="FactTopics.Answered"/>: what each toggle or
    /// menu shows; a blank is never counted).</summary>
    public int Answered(SetupDraft? draft) => Fields.Count(f => FactTopics.Answered(f, draft ?? new SetupDraft()));
}

/// <summary>What the More facts screen shows, from a <see cref="SetupScreen"/> and the draft.</summary>
public static class MoreFacts
{
    /// <summary>The note at the top.</summary>
    public const string Note = "Each one settles more rules. Blank is fine: those rules say needs review.";

    /// <summary>How many facts show before the fold.</summary>
    public const int Shown = 3;

    /// <summary>The fold's words after the top few: "14 more facts" (the view puts ▾ or ▸ before them).</summary>
    public static string FoldWords(int more) => more == 1 ? "1 more fact" : $"{more} more facts";

    /// <summary>The words under the note while no counts are held (no check yet, Revit restarted, or a core fact or the
    /// use changed since): the facts are then in the form's order, said so, never an order that looks ranked.</summary>
    public const string CountsLater = "How many rules each fact settles, and the biggest first, show after the next check.";

    /// <summary>The screen's facts, the most rules settled first: those whose answer alone settles rules (most first),
    /// then those that settle rules only beside other answers (most first), then those that can move the whole check,
    /// then the rest in the form's order (a stable sort). The fields are the optional ones the form showed in its "More
    /// facts" fold (<see cref="SetupSteps.MoreFields"/>), never a fact the code books step asks
    /// (<see cref="CodeBookRows.AskedUnderBooks"/>; one deciding the code that it doesn't draw is asked here) nor one folded
    /// under topics turned off.</summary>
    public static IReadOnlyList<MoreFact> Items(SetupScreen screen, SetupDraft draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(draft);
        const string building = "building.";
        static string? Key(MarkDefinition m) => m.Feeds.StartsWith(building, StringComparison.Ordinal) ? m.Feeds[building.Length..] : null;
        // nor one asked under the code books for this project (the units of the whole attached building: review round 2 of #536)
        var fields = Fields(screen, draft, SetupSteps.MoreFields(screen));
        string? TitleOf(string fact) =>
            screen.Fields.FirstOrDefault(f => Key(f.Mark) == fact) is { } f ? SetupSteps.Question(f) ?? f.Label : null;
        var items = new List<MoreFact>();
        foreach (var f in fields)
        {
            var item = new MoreFact(f, SetupSteps.Question(f) ?? f.Label);
            if (draft.SourceOf(f.Mark) is { } map)
                item = item with { Source = map };
            if (ExistingWorkFacts.NoteOf(f, screen, draft) is { } note)
                item = item with { Note = note };
            // the plain spot grades' finished question, while Ground from says Finished spot grades: not read (GOD-218)
            else if (f.Mark == Marks.SpotGradesFinished && SpotGrades.FinishedNotReadNow(screen, draft))
                item = item with { Note = SpotGrades.FinishedNotRead };
            // a "no stairs" Yes while stairs are drawn: said, never hidden nor cleared (GOD-88)
            if (NoneTicksDrawn.ContradictedWords(f, screen.NoneDrawn, draft) is { } drawnAgainst)
                item = item with { DrawnAgainst = drawnAgainst };
            // the stairs or railings found, listed beside "These are all …" so it isn't answered blind (GOD-82)
            if (screen.Found.TryGetValue(f.Mark.Guid, out var found))
                item = item with { Found = found };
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
                var same = n > 0 ? counts.SameAs(fact, x => BuildingChecklist.StepTitle(screen, x)) : null;
                item = item with
                {
                    Rules = n, MoreRules = more?.Rules ?? 0,
                    MoreWith = more?.With.Count > 0 ? TitleOf(more.With[0]) : null, MoreWithOthers = more?.With.Count > 1,
                    SameAs = same?.Title, SameAsOthers = same?.Others ?? false,
                };
            }
            items.Add(item);
        }
        static int Group(MoreFact i) => i.Rules is > 0 ? 0 : i.Rules is not null && i.MoreRules > 0 ? 1 : i.Whole ? 2 : 3;
        return [.. items.Select((item, i) => (item, i)).OrderBy(x => Group(x.item))
                        .ThenByDescending(x => x.item.Rules ?? 0).ThenByDescending(x => x.item.MoreRules)
                        .ThenBy(x => x.i).Select(x => x.item)];
    }

    /// <summary>The fields step 4 asks from <paramref name="from"/>: never a blank "has none" list tick whose kind the
    /// model draws (<see cref="NoneTicksDrawn.Moot"/>, GOD-88); never one the code books step draws for this project
    /// (<see cref="CodeBookRows.AskedUnderBooks"/>: its facts asked inline, and R101.2's "Designed to the Building Code",
    /// the Building Code row's own choice: T10, never asked twice), nor one the project's work hides while it holds nothing
    /// (<see cref="ExistingWorkFacts.Hidden"/>, GOD-81), and every other: a fact the code books step doesn't
    /// draw is asked here, never on neither step (review of #611). While there is no list of books (awaited, failed, or a
    /// worker that sends none) the code books step asks nothing, so step 4 asks them all, R101.2's choice included, as it
    /// did before T10 (review of #611: a list that never came, the options call failed, left it asked nowhere). A saved
    /// answer is never cleared: only where it is asked changes.</summary>
    private static List<SetupField> Fields(SetupScreen screen, SetupDraft? draft, IEnumerable<SetupField> from)
    {
        var asked = CodeBookRows.AskedUnderBooks(screen, draft);
        // nor a blank "no stairs / doors / guards" tick while the model draws its kind: no question then (GOD-88); nor one
        // this project's work leaves out while it holds nothing (ExistingWorkFacts.Hidden: GOD-81, GOD-59), so every
        // count of the step leaves it out too
        return [.. from.Where(f => !asked.Contains(f.Mark) && !NoneTicksDrawn.Moot(f, screen.NoneDrawn, draft)
                                   && !ExistingWorkFacts.Hidden(f, screen, draft))];
    }

    /// <summary>Step 4's questions, the one list every count of the step reads (T10, "one total for step 4": its
    /// summary row read 94 where its topics added up to 83, the facts folded under the topics that are off counted in
    /// one and not the other): the facts by topic (<see cref="Items"/>), the building checklist's lines
    /// (<see cref="BuildingChecklist.Items"/>), and the facts only topics turned off use
    /// (<see cref="SetupSteps.OffTopicFields"/>, less those asked elsewhere, as <see cref="Items"/>). Each is drawn
    /// once, in exactly one of the three.</summary>
    public static StepFour Asked(SetupScreen screen, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        draft ??= new SetupDraft();
        return new(Items(screen, draft), BuildingChecklist.Items(screen), Fields(screen, draft, SetupSteps.OffTopicFields(screen)));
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
        // a count another fact says too, said as the same rules (T10: never two lines read as adding up)
        var alone = n > 0 && item.SameAs is { } same ? BuildingChecklist.SameWords(n, same, item.SameAsOthers) : RuleCounts.RulesWords(n);
        return item.MoreRules == 0 ? "settles " + alone
             : n == 0 ? $"settles {RuleCounts.RulesWords(item.MoreRules)} with {with}"
             : $"settles {alone}; {item.MoreRules} more with {with}";
    }

    /// <summary><see cref="CountsLater"/> while no counts are held and a fact the check would count is on the screen;
    /// null otherwise (counts held, or only facts the check never counts, such as the lot's).</summary>
    public static string? CountsLaterWords(SetupScreen screen, IReadOnlyList<MoreFact> items) =>
        (screen ?? throw new ArgumentNullException(nameof(screen))).SettleRules is null && !screen.ResidentialHeld
        && (items ?? throw new ArgumentNullException(nameof(items))).Any(i => i.Field.Mark.Feeds.StartsWith("building.", StringComparison.Ordinal))
            ? CountsLater : null;
}
