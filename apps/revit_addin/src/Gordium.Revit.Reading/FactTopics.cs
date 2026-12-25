namespace Gordium.Revit.Reading;

// Step 4's facts grouped by topic (design pass section 5, Ben 2026-12-20: "grouped by topic, with search"): each optional
// fact under the topic an architect looks for it in, the building checklist its own topic ("What's in the building"),
// and a search over every fact's question. Grouping only changes where a fact is drawn: every fact is in exactly one
// topic, none is dropped, and a blank stays blank. Revit-free: decided and tested here; MoreFactsStep only draws it.

/// <summary>One topic on step 4 and the facts drawn under it, in the More facts screen's order (most rules first).</summary>
public sealed record FactTopic(string Name, IReadOnlyList<MoreFact> Facts);

/// <summary>Which topic each step 4 fact sits under.</summary>
public static class FactTopics
{
    public const string Lot = "Lot and site";
    public const string Building = "What's in the building";
    public const string Use = "Use and units";
    public const string Parking = "Parking and garages";
    public const string Fire = "Fire protection and construction";
    public const string Existing = "Existing building work";
    public const string Egress = "Exits and egress";
    public const string Other = "Other facts";

    /// <summary>The topics in the order drawn (the building checklist, <see cref="Building"/>, second, as the design's).</summary>
    public static IReadOnlyList<string> Order { get; } = [Lot, Building, Use, Parking, Fire, Existing, Egress, Other];

    /// <summary>Each fact's topic by the fact it feeds (the mark's Feeds, before any " (on …)" words). A fact named in
    /// none falls to its prefix's topic: a zoning fact (<c>facts.</c>) to <see cref="Other"/>, a building one
    /// (<c>building.</c>) to <see cref="Egress"/>: never dropped.</summary>
    private static readonly Dictionary<string, string> ByFact = new(StringComparer.Ordinal)
    {
        // the lot and the site (zoning)
        ["facts.corner_lot"] = Lot, ["facts.abuts_r1_district"] = Lot, ["facts.street_line"] = Lot, ["facts.stream_near_lot"] = Lot,
        ["facts.stream_distance"] = Lot, ["facts.lot_surveyed"] = Lot, ["facts.grade_from"] = Lot, ["facts.primary_buildings"] = Lot,
        ["facts.primary_buildings_same_use"] = Lot, ["facts.primary_floor_area"] = Lot,
        // the use and its units
        ["facts.dwelling_units"] = Use, ["facts.attached_units_in_building"] = Use, ["facts.accessory_dwelling_unit"] = Use,
        ["facts.adu_bedrooms"] = Use, ["facts.adu_detached"] = Use, ["facts.adu_existing_building"] = Use, ["facts.adu_floor_area"] = Use,
        ["facts.adus_on_parcel"] = Use, ["facts.functional_family_unit"] = Use, ["facts.unrelated_persons"] = Use,
        ["facts.owner_occupied"] = Use, ["facts.home_occupation"] = Use, ["facts.home_occupation_area"] = Use,
        ["facts.home_occupation_unit_area"] = Use, ["facts.rooms_let_for_profit"] = Use, ["facts.conversion"] = Use,
        ["building.bed_and_breakfast"] = Use, ["building.townhouse_units"] = Use, ["building.r2_sleeping_units"] = Use,
        ["building.care_facility"] = Use, ["building.ambulatory_care_facility"] = Use, ["building.occupancy_groups"] = Use,
        ["building.aircraft_related_occupancy"] = Use, ["building.merchandise_pads"] = Use,
        // parking
        ["facts.garage_cars"] = Parking, ["facts.private_garages"] = Parking,
        // fire protection and construction
        ["building.sprinkler_system"] = Fire, ["building.standpipe_system"] = Fire, ["building.manual_fire_alarm_system"] = Fire,
        ["building.emergency_voice_alarm_system"] = Fire, ["building.nfpa_13r_heights_within"] = Fire,
        ["building.construction_type"] = Fire, ["building.high_rise_building"] = Fire, ["building.underground_building"] = Fire,
        ["building.special_height_area_provisions"] = Fire, ["building.stories_above_grade_plane"] = Fire,
        // work on an existing building: only the facts work on an existing building has (existing_work.py WORK_SIGNS
        // and the work itself), so a new building may leave the topic out while it is empty (ExistingWorkFacts.Hidden)
        ["building.existing_building_work"] = Existing, ["building.existing_building_method"] = Existing,
        ["building.alteration_level"] = Existing, ["building.change_of_occupancy"] = Existing,
        ["building.previous_occupancy_groups"] = Existing,
        // exits and egress: the occupant load's increase is the Building Code's for any building (1004.5.1,
        // occupant_load.py), never existing work's (review of GOD-59: filed there, a new building hid it)
        ["building.occupant_load_increased"] = Egress,
    };

    /// <summary>The fact a mark feeds: its Feeds up to the first space ("facts.use (on Project Information), …" is
    /// "facts.use").</summary>
    public static string FactOf(MarkDefinition mark)
    {
        ArgumentNullException.ThrowIfNull(mark);
        var feeds = mark.Feeds;
        var space = feeds.IndexOf(' ', StringComparison.Ordinal);
        return space < 0 ? feeds : feeds[..space];
    }

    /// <summary>The topic a fact sits under (never <see cref="Building"/>: that topic is the checklist's own).</summary>
    public static string Of(MarkDefinition mark)
    {
        var fact = FactOf(mark);
        return ByFact.TryGetValue(fact, out var t) ? t : fact.StartsWith("building.", StringComparison.Ordinal) ? Egress : Other;
    }

    /// <summary>The More facts screen's facts by topic, in <see cref="Order"/>, each topic's facts in the screen's order;
    /// topics with none left out. Every fact given is in exactly one topic.</summary>
    public static IReadOnlyList<FactTopic> Group(IReadOnlyList<MoreFact> facts) => Group(facts, Order);

    /// <summary><see cref="Group(IReadOnlyList{MoreFact})"/> in <paramref name="order"/> (a project's own:
    /// <see cref="ExistingWorkFacts.TopicOrder"/>, GOD-59), every topic of <see cref="Order"/> in it.</summary>
    public static IReadOnlyList<FactTopic> Group(IReadOnlyList<MoreFact> facts, IReadOnlyList<string> order)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(order);
        var by = facts.GroupBy(f => Of(f.Field.Mark)).ToDictionary(g => g.Key, g => (IReadOnlyList<MoreFact>)[.. g], StringComparer.Ordinal);
        return [.. order.Where(by.ContainsKey).Select(t => new FactTopic(t, by[t]))];
    }

    /// <summary>Whether a fact's question matches the search (every word typed found in it, case ignored); an empty
    /// search matches every fact.</summary>
    public static bool Matches(string title, string? search)
    {
        ArgumentNullException.ThrowIfNull(title);
        if (string.IsNullOrWhiteSpace(search))
            return true;
        return search.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                     .All(w => title.Contains(w, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A topic's line: "2 answered" once something is answered, else how many facts it holds ("14"); never
    /// "0 of 14", so optional facts never read as overdue.</summary>
    public static string CountWords(int answered, int facts) =>
        answered > 0 ? $"{answered} answered" : facts.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Whether a field holds an answer, chosen here or saved (a blank is not answered). A field with choices
    /// holds one only as one of its choices (<see cref="ChooseMenu.Held"/>, what its switch or menu shows: review round
    /// 1, words Revit holds that match no choice counted as answered beside a blank toggle); a many-answer field (the
    /// occupancy groups, and those before a change) holds one when its text reads as groups, every one a choice
    /// (<see cref="SetupFacts.Reads"/>: "B, R-3"); a typed field (a number, a length, words) holds what it says.</summary>
    public static bool Answered(SetupField field, SetupDraft draft)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(draft);
        // a many-answer field holds a list ("B, R-3"), which is no single choice: read as the groups it is (orchestrator
        // review round 5 of #666: two saved groups counted as not answered); words that aren't groups still count as not
        var held = field.Many
            ? field.Current is { } c && SetupFacts.Reads(field.Mark, c, field.Choices) ? c : null
            : field.Choices.Count > 0 ? ChooseMenu.Held(field) : field.Current;
        return (draft.Chosen(field.Mark) ?? held) is { Length: > 0 };
    }

    /// <summary>Words an architect may search by that the law says otherwise (GOD-61, Ben's review of Dec 21: "B&amp;B",
    /// "lodging", "alteration"): a word typed matches a fact that holds it or any of its other words. Data: a word
    /// added is one line.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> Synonyms { get; } = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
    {
        ["b&b"] = ["bed and breakfast", "bed-and-breakfast"],
        ["bnb"] = ["bed and breakfast", "bed-and-breakfast"],
        ["lodging"] = ["bed and breakfast", "bed-and-breakfast", "rooms let", "boarding", "sleeping unit", "transient"],
        ["inn"] = ["bed and breakfast", "bed-and-breakfast"],
        ["alteration"] = ["alteration", "existing building", "work area"],
        ["renovation"] = ["alteration", "existing building", "work area"],
        ["sprinkler"] = ["sprinkler", "nfpa 13"],
        ["handrail"] = ["handrail", "guard", "railing"],
        ["railing"] = ["handrail", "guard", "railing"],
        ["adu"] = ["accessory dwelling unit"],
    };

    /// <summary>What a fact's search reads (GOD-61): its question and the law it answers (the mark's description), so
    /// "1004.5" or "lodging" finds it, not only words of the question.</summary>
    public static string SearchText(SetupField field, string title)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(title);
        return title + "\n" + field.Law;
    }

    /// <summary>Whether a fact's search text matches: every word typed found in it, or one of that word's other words
    /// (<see cref="Synonyms"/>); case ignored; an empty search matches every fact.</summary>
    public static bool MatchesText(string text, string? search)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (string.IsNullOrWhiteSpace(search))
            return true;
        return search.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                     .All(w => text.Contains(w, StringComparison.OrdinalIgnoreCase)
                               || Synonyms.TryGetValue(w, out var others) && others.Any(o => text.Contains(o, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Whether a fact is shown under the search and "Unanswered only" (GOD-60): it matches, and the filter
    /// doesn't hide it (<paramref name="hiddenByFilter"/>: answered when the box was ticked, <see cref="AnsweredWhenTicked"/>).</summary>
    public static bool Shown(SetupField field, string title, string? search, bool hiddenByFilter) =>
        MatchesText(SearchText(field ?? throw new ArgumentNullException(nameof(field)), title), search) && !hiddenByFilter;

    /// <summary>The facts "Unanswered only" hides: those answered when it was ticked (review round 1 of PR 4). A fact
    /// answered after stays in place until the box is ticked again, so answering never takes a row away under the
    /// pointer (the rows below would move up, and a quick second click land on the next fact: RedrawSetup's own
    /// 2026-11-29 report), and a wrong answer stays in view to correct.</summary>
    public static IReadOnlySet<Guid> AnsweredWhenTicked(IEnumerable<SetupField> fields, SetupDraft draft)
    {
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(draft);
        return fields.Where(f => Answered(f, draft)).Select(f => f.Mark.Guid).ToHashSet();
    }

    /// <summary>Whether "Unanswered only" hides a fact: answered when the box was ticked (<paramref name="snapshot"/>, see
    /// <see cref="AnsweredWhenTicked"/>) and still answered now, so one blank again (Undo changes, a value cleared in
    /// Project Information) shows again (review round 2 of PR 4); with no snapshot taken, any fact answered.</summary>
    public static bool HiddenByFilter(SetupField field, SetupDraft draft, IReadOnlySet<Guid>? snapshot)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(draft);
        return Answered(field, draft) && (snapshot is null || snapshot.Contains(field.Mark.Guid));
    }

    /// <summary>The snapshot less the facts blank now (review round 3 of PR 4): a fact once blank again leaves it for
    /// good, so answering it again keeps its row in place, until the box is ticked again.</summary>
    public static IReadOnlySet<Guid> StillAnswered(IReadOnlySet<Guid> snapshot, IEnumerable<SetupField> fields, SetupDraft draft)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(draft);
        var blank = fields.Where(f => !Answered(f, draft)).Select(f => f.Mark.Guid).ToHashSet();
        return snapshot.Where(g => !blank.Contains(g)).ToHashSet();
    }

    /// <summary>What is said in place of a part that states only lines on screen ("None of the others", "Use what the
    /// model shows") while lines are hidden, by what hides them: the search, "Unanswered only", or both (review round 1
    /// of PR 4: "Clear the search" was said with no search typed).</summary>
    public static string HiddenWords(string what, bool searchTyped, bool unansweredOnly) =>
        searchTyped && unansweredOnly ? $"Clear the search and untick \"{UnansweredOnlyWords}\" to use {what}."
        : unansweredOnly ? $"Untick \"{UnansweredOnlyWords}\" to use {what}."
        : $"Clear the search to use {what}.";

    /// <summary>The "Unanswered only" box's words.</summary>
    public const string UnansweredOnlyWords = "Unanswered only";

    /// <summary>Said when "Unanswered only" hides every fact the search matches.</summary>
    public const string AllAnsweredWords = "Every fact here is answered.";

    /// <summary>A topic's line while a search or "Unanswered only" hides some of its facts (GOD-60: counts follow what
    /// is shown): "2 of 5 shown", never the whole topic's count over a part of it.</summary>
    public static string ShownWords(int shown, int facts) => $"{shown} of {facts} shown";

    /// <summary>The search box's hint.</summary>
    public const string SearchHint = "Search the facts";

    /// <summary>Said while a search is typed and the building checklist's "None of the others" is hidden: it states only
    /// lines on screen, and a search hides some.</summary>
    public const string NoneHiddenWords = "Clear the search to use \"None of the others\".";

    /// <summary>Said in place of "Use what the model shows" while a search hides lines and the button would answer a
    /// reading of none: a "none" is stated only over lines on screen (GOD-97 review round 3, as "None of the
    /// others").</summary>
    public const string UseHiddenWords = "Clear the search to use what the model shows.";

    /// <summary>Said when no fact matches the search.</summary>
    public const string NoMatchWords = "No fact matches the search.";
}
