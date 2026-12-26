using System.Text.Json;
using Gordium.Worker;

namespace Gordium.Revit.Reading;

// "What should Gordium check first?" (docs/decisions/2026-12-04_check_first_topics.md; Ben approved 2026-12-04): on a
// project's first check, before any result is listed, the pane shows the check sets (topics) that apply to this
// building, each with a one-line reason and its rule count, ticked by a phase preset, and the topics that don't apply,
// folded, each with why. Everything here is read from the check's own answer: the checker still ran every rule, and
// the card only chooses what the pane lists first (the check-sets safety rules, docs/decisions/2026-11-29_check_sets.md,
// hold as they are: a fail in a topic left off is always shown, and nothing says "complies" with a topic off).
// Revit-free and tested (CheckFirstTests).

/// <summary>One topic of the card: its set, whether it applies to this building, why (one line), how many of its
/// rules gave a result other than "doesn't apply" (<see cref="Rules"/>), how many of its rules fail, and whether
/// the choice ticks it.</summary>
public sealed record TopicLine(CheckSet Set, bool Applies, string Reason, int Rules, int Fails, bool On)
{
    /// <summary>How many of its results fail: the places of its <see cref="Fails"/> rules.</summary>
    public int FailPlaces { get; init; }

    /// <summary>"1 rule fails", "2 rules fail (3 places)", or null when none of its rules fails (said in the fails'
    /// colour). Counted by rule (Ben's decision 5 of 2026-12-06).</summary>
    public string? FailsWords => Fails == 0 ? null : RuleCounts.FailWords(Fails, FailPlaces);

    /// <summary>"14 rules", "1 rule"; "none ran yet" for a topic not ruled out whose rules wait on an open question
    /// (<see cref="CheckFirst.Gates"/>).</summary>
    public string RulesWords => Rules switch { 0 => "none ran yet", 1 => "1 rule", var n => $"{n} rules" };
}

/// <summary>The card: the topics that apply (in the pane's order), those that don't (folded, each with why), the choice
/// the ticks show, and the fails in topics left unticked (shown all the same once the results are listed).</summary>
public sealed record TopicsCard(CheckSetCatalog Catalog, CheckSetChoice Choice, IReadOnlyList<TopicLine> Applying,
                                IReadOnlyList<TopicLine> NotApplying)
{
    /// <summary>The card shown while the check runs (Ben's decision 3 of 2026-12-06): every topic, each with a reason from
    /// the facts stated, "checking" in place of its counts; which topics apply and their results come with the answer.</summary>
    public bool Checking { get; init; }

    /// <summary>Whether the phase was asked and not yet answered (the project keeps no choice): no phase is pressed until
    /// the architect picks one (Ben's decision 2 of 2026-12-06: asked once, one click, kept on Project Information).</summary>
    public bool PhaseAsked { get; init; }

    /// <summary>How many of the topics that apply are ticked.</summary>
    public int OnCount => Applying.Count(t => t.On);

    /// <summary>The card's first line: <see cref="CheckFirst.IntroOpen"/> when a topic is listed though none of its rules
    /// ran (not ruled out yet), else <see cref="CheckFirst.Intro"/>.</summary>
    public string IntroWords => Checking ? CheckFirst.CheckingIntro   // while it checks, no rule has an answer yet (decision 3)
        : LawDidntRunOpen || Applying.Any(t => t.Rules == 0) ? CheckFirst.IntroOpen : CheckFirst.Intro;

    /// <summary>Whether a law's own line is open (its rules refused, or waiting): then not every rule ran, whatever the
    /// topics hold (review round 4: every topic held another law's live results and the card said "checked every rule").</summary>
    public bool LawDidntRunOpen { get; init; }

    /// <summary>The phase the ticks are (a preset's key, or All), or null for the architect's own mix.</summary>
    public string? Preset => Choice.PresetShown(Catalog);

    /// <summary>"11 topics don't apply" (the fold's heading), or null when every topic applies.</summary>
    public string? NotApplyingWords => NotApplying.Count switch
    {
        0 => null,
        1 => "1 topic doesn't apply",
        var n => $"{n} topics don't apply",
    };

    /// <summary>The line at the card's top, above every topic, about the fails in topics that apply and aren't ticked: they are shown all
    /// the same (safety rule 3), so nobody reads an unticked topic as clear; null when none fails there.</summary>
    public string? OffFailsWords
    {
        get
        {
            var off = Applying.Where(t => !t.On && t.Fails > 0).ToList();
            if (off.Count == 0)
                return null;
            var n = off.Sum(t => t.Fails);
            var names = string.Join(", ", off.Select(t => t.Set.Name));
            return RuleCounts.FailWords(n, off.Sum(t => t.FailPlaces)) + $" in {(off.Count == 1 ? "a topic" : "topics")} you haven't ticked ({names}). " +
                   (n == 1 ? "It is" : "They are") + " listed all the same: a fail always shows.";
        }
    }
}

public static class CheckFirst
{
    /// <summary>The card's title (Ben's decision 2 of 2026-12-06: the phase, asked once).</summary>
    public const string Title = "Which phase are you in?";

    /// <summary>The card's first line while the check runs.</summary>
    public const string CheckingIntro = "Every rule is checked either way. This only sets the order you see them in.";

    /// <summary>The card's foot while the check runs: the results open on these topics when it ends.</summary>
    public const string CheckingFoot = "The results open on your topics, in this order, when the check ends. Your phase is kept on Project Information.";

    /// <summary>A topic's state while the check runs.</summary>
    public const string CheckingWords = "checking";

    /// <summary>The card's first line: what ticking does and doesn't do.</summary>
    public const string Intro = "These topics apply to this building. Tick the ones to see first. Gordium has already " +
                                "checked every rule: this only chooses what is listed.";

    /// <summary>The card's first line when a topic is listed though not ruled out yet (a gate open, review round 3: "These
    /// topics apply" and "checked every rule" said of topics whose rules didn't run).</summary>
    public const string IntroOpen = "These topics apply to this building, or aren't ruled out yet (each says why). Tick " +
                                    "the ones to see first. Gordium has checked every rule it could run: this only chooses " +
                                    "what is listed.";

    /// <summary>The topics whose rules are the place's own (check_sets.yaml <c>places: zoning</c>), never a state law's:
    /// a state law's own line (rules refused, or waiting) never holds them (review round 3).</summary>
    public static IReadOnlySet<string> PlaceSets { get; } = new HashSet<string>(StringComparer.Ordinal) { "zoning" };

    /// <summary>The line at the card's foot (safety rules 3 and 4, said where the choice is made).</summary>
    public const string Foot = "A fail in a topic you leave unticked is always shown, and with any topic off the " +
                               "results never say the project complies.";

    /// <summary>The card's main button.</summary>
    public const string ShowWords = "Show results";

    /// <summary>The card's line on ordering (PR 3).</summary>
    public const string OrderWords = "Drag a topic by its dots, or Alt+Up and Alt+Down, to change the order its results " +
                                     "and questions come in. The order never changes what is checked.";

    /// <summary>Said under Show results while no topic is ticked.</summary>
    public const string NoneTicked = "Tick a topic to see first, or show every topic.";

    /// <summary>The card's other way on: every topic ticked (the permit view).</summary>
    public const string AllWords = "Show every topic";

    /// <summary>The phase the card ticks at first: design development (Ben's brief of 2026-12-04 and the design's own
    /// worked example, a house in design development). A preset the catalog doesn't have (a later rulebook) is All.</summary>
    public const string FirstPreset = "design_development";

    /// <summary>How many of a topic's code sections its reason names before "and N more".</summary>
    public const int SectionsNamed = 3;

    /// <summary>Whether the card is shown for a project: never (GOD-7, Ben 2026-12-07: "Which phase are you in?" is
    /// gone; every topic is always checked and listed), whatever Project Information keeps.</summary>
    public static bool Asks(string? words) => false;

    /// <summary>The topics a project's results list, whatever its kept words (<c>Gordium: Check sets</c>): every one
    /// (GOD-7: no phase or preset turns a topic off, so egress and every other topic is always listed and counted). A
    /// phase an older build kept on Project Information is read as every set on.</summary>
    public static CheckSetChoice Kept(string? words) => CheckSetChoice.All;

    /// <summary>The choice the card starts from: <see cref="FirstPreset"/>, the team's phase names kept.</summary>
    public static CheckSetChoice FirstChoice(CheckSetCatalog catalog, CheckSetChoice? kept = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var from = kept ?? CheckSetChoice.All;
        return from.Pick(catalog.Preset(FirstPreset) is not null ? FirstPreset : CheckSetCatalog.All);
    }

    /// <summary>"Show every topic": every topic on, in the order the architect has on the card (review round 2: picking
    /// all dropped an order just dragged; only a phase resets the order, to its own).</summary>
    public static CheckSetChoice Every(TopicsCard card) => card.Choice.Pick(CheckSetCatalog.All);

    /// <summary>A topic dragged onto another on the card (PR 3): the choice with <paramref name="set"/> just before
    /// <paramref name="target"/> (after it, <paramref name="after"/>) in the order; what is on is unchanged. A set
    /// dropped on itself, or one the catalog doesn't have, changes nothing.</summary>
    public static CheckSetChoice Dropped(TopicsCard card, string set, string target, bool after)
    {
        ArgumentNullException.ThrowIfNull(card);
        if (set == target || card.Catalog.Set(set) is null || card.Catalog.Set(target) is null)
            return card.Choice;
        var order = card.Choice.Ordered(card.Catalog).Where(k => k != set).ToList();
        return card.Choice.Move(set, order.IndexOf(target) + (after ? 1 : 0), card.Catalog);
    }

    /// <summary>A topic moved one place up (<paramref name="by"/> -1) or down (+1) among the topics the card lists that
    /// apply (the keyboard's Alt+Up and Alt+Down: a drag's equal); at the top or the bottom, nothing changes.</summary>
    public static CheckSetChoice Nudged(TopicsCard card, string set, int by)
    {
        ArgumentNullException.ThrowIfNull(card);
        var listed = card.Applying.Select(t => t.Set.Key).ToList();
        var at = listed.IndexOf(set);
        var to = at + Math.Sign(by);
        return at < 0 || to < 0 || to >= listed.Count ? card.Choice : Dropped(card, set, listed[to], after: by > 0);
    }

    /// <summary>The card for <paramref name="model"/>'s answer and the choice the ticks show, or null when the answer
    /// sends no check sets (an older worker: nothing to choose) or wasn't kept.</summary>
    public static TopicsCard? Of(ResultViewsModel model, CheckSetChoice choice)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(choice);
        return model.Source is { } source ? Of(source, choice) : null;
    }

    /// <summary>The card for an answer (<see cref="Of(ResultViewsModel, CheckSetChoice)"/>). A topic applies when any
    /// of its results is other than "doesn't apply" (a result in review included: Gordium can't yet rule it out). Its
    /// reason names where its results are in the code (the code sections of its results that apply) and their counts;
    /// a topic that doesn't apply gives its results' own reason (the commonest), or, with no result at all, that none
    /// of its rules ran and which code Gordium checks the building under (the answer's code choice).</summary>
    public static TopicsCard? Of(CheckResult result, CheckSetChoice choice)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(choice);
        if (CheckSetCatalog.Of(result.Raw) is not { } catalog)
            return null;
        var on = choice.On(catalog).ToHashSet(StringComparer.Ordinal);
        var applying = new List<TopicLine>();
        var not = new List<TopicLine>();
        // in the architect's order (PR 3: dragged on the card; a phase picked is its own order)
        foreach (var set in choice.Ordered(catalog).Select(k => catalog.Set(k)!))
        {
            var mine = result.Items.Where(i => CheckSetCatalog.SetOf(i.Raw) == set.Key).ToList();
            var live = mine.Where(i => i.Status != Verdict.NotApplicable).ToList();
            if (live.Count > 0)
            {
                var rules = live.Select(i => Text(i.Raw, "rule") ?? i.Id).Distinct(StringComparer.Ordinal).Count();
                // counted by rule, each rule once at its worst place (Ben's decision 5 of 2026-12-06)
                var fails = RuleCounts.Of(live.Select(i => (i.Status, Text(i.Raw, "rule") ?? i.Id))).FirstOrDefault(t => t.Verdict == Verdict.DoesNotComply);
                applying.Add(new TopicLine(set, true, AppliesWhy(live), rules, fails?.Rules ?? 0, on.Contains(set.Key)) { FailPlaces = fails?.Places ?? 0 });
            }
            // none of its rules ran only because a question is still open (new building or work on an existing one):
            // not ruled out, so listed with the topics that apply, never folded as settled (a topic is ruled out only
            // when the answer settles it: never a false "doesn't apply")
            // (also when its only results don't apply: whether they do can turn on the same question; review round 1)
            else if (OpenGate(result, set.Key) is { } waits)
                applying.Add(new TopicLine(set, true, waits.Reason, 0, 0, on.Contains(set.Key)));
            else
                not.Add(new TopicLine(set, false, mine.Count > 0 ? AsideWhy(mine) : NoneRanWhy(result.Raw), 0, 0, on.Contains(set.Key)));
        }
        return new TopicsCard(catalog, choice, applying, not) { LawDidntRunOpen = result.Items.Any(i => Open(i) && LawDown(i)) };
    }

    /// <summary>The card while the check runs (Ben's decision 3 of 2026-12-06): every topic of <paramref name="catalog"/> in
    /// the choice's order, ticked as it is, each with a reason from the facts the form holds (<see cref="FactsWhy"/>), or
    /// what the topic covers; no counts and no "doesn't apply" until the answer says so. <paramref name="asked"/>: the
    /// project keeps no choice yet, so the phase is asked (none pressed).</summary>
    public static TopicsCard Preview(CheckSetCatalog catalog, CheckSetChoice choice, SetupScreen? screen, bool asked)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(choice);
        var on = choice.On(catalog).ToHashSet(StringComparer.Ordinal);
        var lines = choice.Ordered(catalog).Select(k => catalog.Set(k)!)
                          .Select(set => new TopicLine(set, true, FactsWhy(set, screen) ?? set.Covers, 0, 0, on.Contains(set.Key))).ToList();
        return new TopicsCard(catalog, choice, lines, []) { Checking = true, PhaseAsked = asked };
    }

    /// <summary>A topic's reason from the facts stated, while the check runs ("24 sleeping rooms", "R-3a"), or null when
    /// the form holds none for it (its covers is said instead). Facts only, never a result.</summary>
    public static string? FactsWhy(CheckSet set, SetupScreen? screen)
    {
        ArgumentNullException.ThrowIfNull(set);
        if (screen is null)
            return null;
        string? Held(MarkDefinition m) => screen.Fields.FirstOrDefault(f => f.Mark == m) is { IsSet: true } f ? f.CurrentLabel : null;
        return set.Key switch
        {
            "zoning" when Held(Marks.Zone) is { } zone => $"{zone}: yards, height, coverage" + (Held(Marks.Use) is { } use ? $" for a {use.ToLowerInvariant()}" : ""),
            "escape_windows" when screen.Rooms.Count(r => r.Ticked) is var n and > 0 => n == 1 ? "1 sleeping room" : $"{n} sleeping rooms",
            "sprinklers" when Held(Marks.SprinklerSystem) is { } sprinklers => $"Sprinkler system: {sprinklers}" + (Held(Marks.OccupancyGroups) is { } g ? $", Group {g}" : ""),
            "occupancy_and_special_uses" when Held(Marks.OccupancyGroups) is { } groups => $"Group {groups}",
            "stairs_ramps_and_doors" or "occupant_load_and_exits" or "travel_distance" when Held(Marks.StoriesAboveGradePlane) is { } stories =>
                $"{stories} {(stories == "1" ? "story" : "stories")} above grade plane",
            "existing_building" when Held(Marks.ProjectWork) is { } work => work,
            _ => null,
        };
    }


    /// <summary>The topics whose whole book runs only once a project fact is answered, with that fact (the field the
    /// checker's question asks) and what the card says while it is open: the Existing Building Code (and the Residential
    /// Code's Appendix BO) run only for work stated on an existing building (design_checker/existing_work.py asks
    /// <c>building.existing_building_work</c> until it is stated).</summary>
    public static IReadOnlyList<(string Set, string Field, string Words)> Gates { get; } =
    [
        ("existing_building", "building.existing_building_work",
         "Not ruled out yet: its rules run only for work on an existing building, and whether this is one isn't settled: " +
         "see \"Gordium: Project work\" and its question. Until it is, its results can't be checked."),
    ];

    /// <summary>Why a topic isn't ruled out though none of its results is live: the card's reason and the Topics view's
    /// badge.</summary>
    public sealed record Gate(string Reason, string Badge);

    /// <summary>The badge of a topic waiting on Gordium: Project work.</summary>
    public const string WaitsOnProjectWork = "Waits on \"Gordium: Project work\"";

    /// <summary>The badge of a topic whose law didn't run on this check.</summary>
    public const string LawDidntRun = "Its rules didn't run";

    /// <summary>Why <paramref name="set"/> isn't ruled out though none of its results is live, or null when the answer
    /// settles it: a question still open (a result in review or not checked yet that asks the gate's fact) that decides
    /// whether its rules run; or a law that didn't run on this check (its rules refused, or waiting on the rooms: the
    /// law's own line, of no rule, id "&lt;law&gt;.rules" or "&lt;law&gt;.waiting", design_checker/egress.py), whose topics
    /// the catalog doesn't name, so no topic is ruled out while it is open (review round 2: every topic of a law whose
    /// rules were refused was folded as "doesn't apply").</summary>
    internal static Gate? OpenGate(CheckResult result, string set)
    {
        foreach (var (key, field, words) in Gates)
            if (key == set && result.Items.Any(i => Open(i) && Asks(i.Raw, field)))
                return new Gate(words, WaitsOnProjectWork);
        if (!PlaceSets.Contains(set) && result.Items.FirstOrDefault(i => Open(i) && LawDown(i)) is { } down)
            return new Gate($"Not ruled out yet: the rules of {Text(down.Raw, "law") ?? "a law"} didn't run on this check (its " +
                            $"line under Other results says why), so whether this topic applies isn't known.", LawDidntRun);
        return null;
    }

    private static bool Open(CheckItem i) => i.Status is Verdict.NeedsReview or Verdict.NotChecked;

    /// <summary>Whether a result is a law's own line saying its rules didn't run ("…rules", "…waiting": no rule of its own).</summary>
    /// The worker's "—" is no rule, as the row's own rule key reads it (ResultRows.Text; review round 3 of the calm exports:
    /// a ".waiting" line with rule "—" was a law that didn't run to the workbook and a rule not checked to the pane).
    /// A second law of the same short name ("Egress": each NY law) has its line's id made its own by its key
    /// ("egress.waiting#new_york/new_york_state_building", design_checker/egress.py), so the id is read before the "#"
    /// (GOD-31 review round 1: where the governing code isn't decided, the second law waiting was said Checked).
    internal static bool LawDown(CheckItem i)
    {
        if (ResultRows.Text(i.Raw, "rule") is not null || ResultRows.Text(i.Raw, "law_key") is null)
            return false;
        var id = i.Id.IndexOf('#', StringComparison.Ordinal) is var hash and >= 0 ? i.Id[..hash] : i.Id;
        return id.EndsWith(".rules", StringComparison.Ordinal) || id.EndsWith(".waiting", StringComparison.Ordinal);
    }

    private static readonly string[] AskLists = ["asks", "causes"];

    private static bool Asks(JsonElement raw, string field)
    {
        if (raw.ValueKind != JsonValueKind.Object)
            return false;
        foreach (var name in AskLists)
            if (raw.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array
                && list.EnumerateArray().Any(a => Text(a, "field") == field))
                return true;
        return false;
    }

    /// <summary>"BCNYS 1010, 1011, 1014 and 6 more: 2 rules fail, 112 need review" (each book its own, in the code's order).</summary>
    internal static string AppliesWhy(IReadOnlyList<CheckItem> live)
    {
        var where = new List<string>();
        foreach (var book in live.Select(i => ResultViews.InCodeOf(i.Raw)).OfType<ResultViews.InCode>()
                                 .Where(c => c.Section is { Length: > 0 }).GroupBy(c => c.Document))
        {
            var sections = book.Select(c => c.Section!).Distinct(StringComparer.Ordinal).Order(CodeOrder.Instance).ToList();
            var named = string.Join(", ", sections.Take(SectionsNamed));
            where.Add($"{Short(book.Key)} {named}" + (sections.Count > SectionsNamed ? $" and {sections.Count - SectionsNamed} more" : ""));
        }
        var counts = Counts(live);
        return where.Count == 0 ? counts : $"{string.Join("; ", where)}: {counts}";
    }

    /// <summary>"2 rules fail, 112 need review, 3 comply" (zero counts left out), counted by rule: each rule once, at its
    /// worst place (Ben's decision 5 of 2026-12-06). The first count says "rules", as the rule count beside it does.</summary>
    internal static string Counts(IReadOnlyList<CheckItem> live)
    {
        var tallies = RuleCounts.Of(live.Select(i => (i.Status, Text(i.Raw, "rule") ?? i.Id)));
        int Of(Verdict v) => tallies.FirstOrDefault(t => t.Verdict == v)?.Rules ?? 0;
        var parts = new List<string>();
        void Add(int n, string one, string many)
        {
            if (n <= 0)
                return;
            var unit = parts.Count > 0 ? "" : n == 1 ? "rule " : "rules ";
            parts.Add($"{n} {unit}{(n == 1 ? one : many)}");
        }
        Add(Of(Verdict.DoesNotComply), "fails", "fail");
        Add(Of(Verdict.NeedsReview), "needs review", "need review");
        Add(Of(Verdict.NotChecked), "not checked yet", "not checked yet");
        Add(Of(Verdict.MetAsStated), "met as stated", "met as stated");
        Add(Of(Verdict.Complies), "complies", "comply");
        return string.Join(", ", parts);
    }

    /// <summary>A topic whose every result doesn't apply: the commonest reason its results give (each row's own),
    /// "and N other reasons" when they differ.</summary>
    internal static string AsideWhy(IReadOnlyList<CheckItem> rows)
    {
        var reasons = rows.Select(i => (i.Reason ?? "").Trim()).Where(r => r.Length > 0)
                          .GroupBy(r => r, StringComparer.Ordinal).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
                          .Select(g => g.Key).ToList();
        if (reasons.Count == 0)
        {
            var n = rows.Select(i => Text(i.Raw, "rule") ?? i.Id).Distinct(StringComparer.Ordinal).Count();   // by rule (decision 5)
            return n == 1 ? "Its 1 rule doesn't apply to this building." : $"Its {n} rules don't apply to this building.";
        }
        if (reasons.Count == 1)
            return Trimmed(reasons[0]);
        // one sentence: the commonest reason, then how many others, then its full stop (review round 1)
        // (only the reason is shortened: the count of the others is always said, review round 2)
        return Trimmed(reasons[0]).TrimEnd('.') + $" (and {reasons.Count - 1} other {(reasons.Count == 2 ? "reason" : "reasons")}).";
    }

    /// <summary>A topic with no result at all: none of its rules ran, with the code Gordium checks the building under
    /// when the answer says (its first citation: "RCNYS R101.2").</summary>
    internal static string NoneRanWhy(JsonElement raw)
    {
        const string none = "None of its rules ran for this building";
        if (raw.ValueKind != JsonValueKind.Object || !raw.TryGetProperty("which_code", out var w) || w.ValueKind != JsonValueKind.Object
            || Text(w, "title") is not { } title)
            return none + ".";
        // the citation from the book that governs (its document is the title), never the other book's
        var cite = w.TryGetProperty("cites", out var cites) && cites.ValueKind == JsonValueKind.Array
                   && cites.EnumerateArray().FirstOrDefault(c => c.ValueKind == JsonValueKind.Object && Text(c, "document") == title) is
                       { ValueKind: JsonValueKind.Object } c && Text(c, "section") is { } s
            ? $" ({s})" : "";
        return $"{none}: Gordium checks it under the {title}{cite}.";
    }

    /// <summary>A book's short name: its own abbreviation where its title gives one ("(BCNYS)"), else the section
    /// sign ("§ 325-8": a place's own code, whose title is long).</summary>
    internal static string Short(string document)
    {
        var open = document.LastIndexOf('(');
        if (open > 0 && document.EndsWith(')') && document[(open + 1)..^1] is { Length: > 1 and <= 8 } a && a.All(ch => char.IsUpper(ch) || char.IsDigit(ch)))
            return a;
        return "§";
    }

    private static string Trimmed(string words)
    {
        const int max = 160;
        var s = words.Length <= max ? words : words[..max].TrimEnd() + "…";
        return s.EndsWith('.') || s.EndsWith('…') ? s : s + ".";
    }

    private static string? Text(JsonElement o, string name) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
        && v.GetString() is { Length: > 0 } s ? s : null;
}
