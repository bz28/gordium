using System.Globalization;
using System.Text.RegularExpressions;
using Gordium.Worker;

namespace Gordium.Revit.Reading;

// "Code that governs" on the Setup form (the architect-experience redesign, Ben's tweaks of 2026-12-06): never an
// unexplained assumption. It says the code with its reason and the law's words, the edition with its basis (the rulebook
// source's own in-force line, from the worker's codes list: never words of the pane's own), and under "Why / Change" the
// facts that decide it (each one a field of the form) and the one real legal choice, RCNYS R101.2's exception: design a
// house to the Building Code (Gordium: Follows building code). Never a weaker code than the facts require: the exception is
// offered only where the facts don't already put the building under the Building Code, and it can only choose the
// Building Code. The edition: Gordium checks only the editions it has rulebooks for at this place (from the data: today
// New York's 2025 books); a project whose permit was applied for under an earlier edition is said plainly not covered,
// and never checked against the wrong edition (the check doesn't start). Revit-free and tested (FiveFactsTests).

/// <summary>The edition the project is checked under, as kept on Project Information (<see cref="Marks.CodeEdition"/>):
/// blank is the edition Gordium has in force; "earlier:2020" an earlier one the architect said the permit was applied
/// for under.</summary>
public sealed record EditionChoice(string? Earlier)
{
    /// <summary>The edition in force (nothing said).</summary>
    public static EditionChoice InForce { get; } = new((string?)null);

    /// <summary>Words kept on Project Information that Gordium can't read ("2020", "2020 IRC"), or null: the architect
    /// may have meant an earlier edition, so nothing is checked until the edition is chosen (review round 2: read as the
    /// edition in force, a project marked "2020" was checked against the 2025 books).</summary>
    public string? Unreadable { get; init; }

    /// <summary>Whether nothing may be checked: an earlier edition, or words Gordium can't read.</summary>
    public bool Blocked => Earlier is not null || Unreadable is not null;

    /// <summary>The words kept on Project Information.</summary>
    public string Words => Earlier is null ? Unreadable ?? "" : "earlier:" + Earlier;

    /// <summary>Reads the kept words: blank is the edition in force; "earlier:YYYY" an earlier edition; anything else
    /// unreadable (never taken as the edition in force: principle 4).</summary>
    public static EditionChoice Read(string? words)
    {
        var w = (words ?? "").Trim();
        if (w.Length == 0)
            return InForce;
        var m = Regex.Match(w, @"^earlier:(\d{4})$", RegexOptions.CultureInvariant);
        return m.Success ? new EditionChoice(m.Groups[1].Value) : new EditionChoice((string?)null) { Unreadable = w };
    }
}

/// <summary>One code the building is checked under, as the form says it.</summary>
/// <param name="Title">"2025 Building Code of New York State (BCNYS)".</param>
/// <param name="Edition">"2025", or null when the worker didn't say.</param>
/// <param name="Since">"2025-12-31", the date its in-force line names, or null.</param>
/// <param name="InForce">The source's whole in-force line: its maintainers' provenance note (citations, the dates they
/// were read, pointers into the repository), kept for the record, never shown to the architect as it is.</param>
/// <param name="Part">The law that brings it in force ("19 NYCRR Part 1221"), or null.</param>
public sealed record CodeEditionLine(string Title, string? Edition, string? Since, string? InForce, string? Part = null)
{
    /// <summary>"2025 Building Code of New York State (BCNYS) · in force since 2025-12-31".</summary>
    public string Words => Since is null ? Title : $"{Title} · in force since {Since}";

    /// <summary>The edition as Why / Change says it, in the architect's words from the list's fields: "2025, in force
    /// since 2025-12-31 under 19 NYCRR Part 1221." (eval of the UX stack: the source's whole line read "sibling folder
    /// new_york_state/" and "README", words for the repository's maintainers), or null when the worker names no edition.</summary>
    public string? Said
    {
        get
        {
            // no edition from the worker (an older one): none said, never a guess (CI of the eval fixes)
            if (Edition is null)
                return null;
            var words = Edition;
            if (Since is not null)
                words += $", in force since {Since}";
            if (Part is not null)
                words += (Since is null ? ", in force" : "") + $" under {Part}";
            return words + ".";
        }
    }
}

/// <summary>What the form says about the code that governs.</summary>
/// <param name="Code">The code, or null when it isn't known yet (decided at the check from the facts above it on the form).</param>
/// <param name="Why">Why that code, the worker's words or the place's list, or what decides it.</param>
/// <param name="Law">The law's words it rests on (the worker's citations), each "section, page: quote".</param>
/// <param name="Deciding">The facts that decide it, each a field of the form (by mark), in the law's order.</param>
/// <param name="ExceptionOffered">Whether R101.2's exception (design it to the Building Code) is offered: only where the
/// facts don't already put it there.</param>
/// <param name="Plus">The place's own law checked too ("City of Ithaca Code, Chapter 325 Zoning"), or null.</param>
/// <param name="Editions">The editions Gordium has rulebooks for at this place, for the Change list.</param>
/// <param name="NotCovered">When the architect said an earlier edition, or the edition's words can't be read: the plain
/// words why nothing is checked.</param>
public sealed record GoverningCode(CodeEditionLine? Code, string Why, IReadOnlyList<string> Law, IReadOnlyList<MarkDefinition> Deciding,
                                   bool ExceptionOffered, string? Plus, IReadOnlyList<string> Editions, string? NotCovered)
{
    /// <summary>The card's title.</summary>
    public const string Title = "Code that governs";

    /// <summary>The facts R101.2 and 101.2 decide the code by, in the law's order (RCNYS R101.2: the dwelling's kind and
    /// units, not more than three stories above grade plane, a separate means of egress; and the exception).</summary>
    public static IReadOnlyList<MarkDefinition> DecidingFacts { get; } =
        [Marks.Use, Marks.StoriesAboveGradePlane, Marks.OccupancyGroups, Marks.DwellingUnits, Marks.SeparateMeansOfEgress,
         Marks.TownhouseUnits, Marks.CareFacility, Marks.BedAndBreakfast, Marks.FollowsBuildingCode];

    /// <summary>The editions Gordium has rulebooks for at this place: each code it checks, by its edition (from the
    /// worker's list, which reads each rulebook source's own edition), newest first. Empty when the worker sends none.</summary>
    public static IReadOnlyList<string> EditionsOf(IReadOnlyList<CodeInForce>? codes) =>
        [.. (codes ?? []).Where(c => c.Checks && c.Part is not null && c.Edition is not null).Select(c => c.Edition!)
                         .Distinct(StringComparer.Ordinal).OrderByDescending(e => e, StringComparer.Ordinal)];

    /// <summary>"Gordium checks the 2025 codes only; this project's 2020 code isn't covered yet." (Ben, 2026-12-06).</summary>
    public static string NotCoveredWords(IReadOnlyList<string> editions, string earlier) =>
        $"Gordium checks the {(editions.Count == 0 ? "current" : PaneWords.And([.. editions]))} codes only; this project's {earlier} code isn't covered yet. " +
        "Nothing is checked against the wrong edition: the check waits until you choose the edition in force.";

    /// <summary>Words on Gordium: Code edition Gordium can't read: said, and nothing checked until one is chosen.</summary>
    public static string UnreadableWords(string words) =>
        $"Gordium can't read “{words}” in \"Gordium: Code edition\". Choose the edition on the Code books step: nothing is checked until then.";

    /// <summary>Every Project Information fact the code choice reads (code_scope.decide: the building block's facts that
    /// decide it and the lot's READS): a change to any makes the last check's decision stale (review round 2). Wider than
    /// <see cref="DecidingFacts"/>, the ones shown under Why / Change.</summary>
    public static IReadOnlyList<MarkDefinition> StaleFacts { get; } =
        [.. DecidingFacts, Marks.Stories, Marks.UnitsInAttachedBuilding, Marks.AccessoryDwellingUnit, Marks.AduDetached, Marks.AdusOnParcel,
         Marks.HomeOccupation, Marks.RoomsLetForProfit, Marks.Conversion, Marks.PreviousOccupancyGroups, Marks.ProjectWork];

    /// <summary>Whether <paramref name="year"/> is an edition the Change list may take as earlier: four digits before every
    /// edition Gordium has.</summary>
    public static bool IsEarlier(string year, IReadOnlyList<string> editions) =>
        // no editions known (the worker sent no codes list): no year is known to be earlier (independent review of PR 2:
        // any year, 2025 and 2030 included, was taken as earlier and blocked the check)
        editions.Count > 0 && Regex.IsMatch(year, @"^\d{4}$", RegexOptions.CultureInvariant)
        && editions.All(e => string.CompareOrdinal(year, e) < 0);

    /// <summary>The code line for a code title: its entry in the worker's list (the list's title starts with the
    /// worker's title, "2025 Building Code of New York State" for "… (BCNYS)"), with its edition and in-force date.</summary>
    public static CodeEditionLine? LineOf(string title, IReadOnlyList<CodeInForce>? codes)
    {
        var c = (codes ?? []).FirstOrDefault(x => x.Title.StartsWith(title, StringComparison.Ordinal));
        if (c is null)
            return new CodeEditionLine(title, null, null, null);
        var since = c.InForce is { } f && Regex.Match(f, @"since (\d{4}-\d{2}-\d{2})", RegexOptions.CultureInvariant) is { Success: true } m
            ? m.Groups[1].Value : null;
        return new CodeEditionLine(c.Title, c.Edition, since, c.InForce, c.Part);
    }

    /// <summary>What the form says: from the last check's own decision (<paramref name="checkedUnder"/>, the worker's
    /// which_code: its title, its why and the law's words) when there is one and no deciding fact changed since; else
    /// from the place's list where the use alone puts the building under the Building Code (the worker's
    /// building_code_uses), or where the architect chose the Building Code (R101.2's exception); else not known yet: the
    /// facts that decide it are listed, and the check decides. <paramref name="use"/>, <paramref name="follows"/>: as the
    /// form holds them (chosen or saved).</summary>
    public static GoverningCode Of(PlaceOptions? options, WhichCode? checkedUnder, bool decidingChangedSince, string? use, bool? follows,
                                   EditionChoice edition)
    {
        ArgumentNullException.ThrowIfNull(edition);
        var g = OfEdition(options, checkedUnder, decidingChangedSince, use, follows, edition);
        // an edition Gordium doesn't cover, or words it can't read: no code of the editions Gordium has is said to govern
        // this building (independent review of PR 2: "This building: 2025 Building Code" over "its 2020 code isn't covered")
        return edition.Blocked
            ? g with
            {
                Code = null,
                BlockedHeadline = edition.Earlier is { } y ? $"This building: its {y} code, which Gordium doesn't check yet"
                                                           : "This building: the edition isn't known yet",
                BlockedChecks = edition.Earlier is { } e ? $"nothing yet: the {e} edition isn't one Gordium checks"
                                                         : "nothing yet: the edition isn't known",
                // never the last check's reason and the law's words of the edition Gordium has under another edition's
                // headline (independent review round 2 of PR 2)
                Why = BlockedWhy,
                Law = [],
            }
            : g;
    }

    /// <summary>Why, when the edition is blocked: nothing is decided until it is one Gordium checks.</summary>
    public const string BlockedWhy = "Which code governs is decided once the edition is one Gordium checks.";

    /// <summary>The edition list's items, each its words and its tag ("" the edition in force, "earlier" an earlier one):
    /// each edition Gordium has, or, with none listed (no codes list from the worker), "The edition in force", so an
    /// earlier or unreadable edition can always be taken back (independent review of PR 2); then "An earlier edition".</summary>
    public static IReadOnlyList<(string Words, string Tag)> EditionItems(IReadOnlyList<string> editions) =>
        [.. (editions.Count == 0 ? ["The edition in force (Gordium checks it)"] : editions.Select(e => e + " (Gordium checks it)"))
            .Select(w => (w, "")),
         ("An earlier edition (the permit was applied for before)", "earlier")];

    /// <summary>The headline when the edition is blocked (<see cref="EditionChoice.Blocked"/>), or null.</summary>
    public string? BlockedHeadline { get; init; }

    /// <summary>What "Checks against" says when the edition is blocked ("nothing yet: the 2020 edition isn't one Gordium
    /// checks"), or null.</summary>
    public string? BlockedChecks { get; init; }

    private static GoverningCode OfEdition(PlaceOptions? options, WhichCode? checkedUnder, bool decidingChangedSince, string? use, bool? follows,
                                           EditionChoice edition)
    {
        var codes = options?.Codes;
        var editions = EditionsOf(codes);
        var plus = codes?.FirstOrDefault(c => c.Part is null && c.Checks)?.Title;
        var notCovered = edition.Earlier is { } e ? NotCoveredWords(editions, e)
            : edition.Unreadable is { } u ? UnreadableWords(u) : null;
        var byUse = use is not null && options is not null && options.BuildingCodeUses.Contains(use, StringComparer.Ordinal);
        // never a weaker code than the facts require: the exception is offered only where the use doesn't already put it
        // under the Building Code, and only ever chooses the Building Code
        var offered = !byUse;
        if (checkedUnder is { Decided: true } w && !decidingChangedSince)
            return new GoverningCode(LineOf(w.Title!, codes), w.Why ?? "As the check decided it.",
                                     [.. w.Cites.Select(c => string.Join(", ", new[] { c.Section, c.Page is null ? null : "p." + c.Page }.OfType<string>())
                                                             + (c.Quote is null ? "" : ": “" + c.Quote + "”"))],
                                     DecidingFacts, offered, plus, editions, notCovered);
        if (byUse)
            return new GoverningCode(BuildingCode(codes), "A use the Building Code covers whatever else is stated: none of RCNYS R101.2's " +
                                     "dwellings (one- and two-family dwellings, townhouses) can be it.", [], DecidingFacts, false, plus, editions, notCovered);
        if (follows == true)
            return new GoverningCode(BuildingCode(codes), "You chose to design it to the Building Code (RCNYS R101.2's exception: " +
                                     "permitted, provided all of the Building Code's provisions are applied).", [], DecidingFacts, true, plus, editions, notCovered);
        return new GoverningCode(null, "Decided when it is checked, from the facts above (RCNYS R101.2: a one- or two-family dwelling or " +
                                 "townhouse not more than three stories above grade plane is the Residential Code's; every other building the Building Code's).",
                                 [], DecidingFacts, true, plus, editions, notCovered);
    }

    private static CodeEditionLine? BuildingCode(IReadOnlyList<CodeInForce>? codes) =>
        (codes ?? []).FirstOrDefault(c => c.Checks && c.Part is not null && c.Title.Contains("Building Code", StringComparison.Ordinal)
                                          && !c.Title.Contains("Existing", StringComparison.Ordinal)) is { } bc
            ? LineOf(bc.Title, codes) : null;

    /// <summary>The card's first line: "This building: 2025 Building Code of New York State (BCNYS) · in force since
    /// 2025-12-31", or that the check decides it.</summary>
    public string Headline => BlockedHeadline ?? (Code is { } c ? "This building: " + c.Words : "This building: decided when it is checked");

    /// <summary>Setup's one line naming the code (the calm Setup, docs/decisions/2026-12-07_calm_pane.md): "Checks against:
    /// 2025 Building Code of New York State (BCNYS)", or that the check decides it, or that nothing is checked yet while the
    /// edition isn't one Gordium checks; the card's whole words (<see cref="Headline"/>, why, the law) open under it (the
    /// fold's own arrow is its "›").</summary>
    public string ChecksAgainst => "Checks against: " +
        (BlockedChecks ?? (Code is { } c ? c.Title : "decided when it is checked"));
}
