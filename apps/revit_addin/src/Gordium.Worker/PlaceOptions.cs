using System.Text.Json;

namespace Gordium.Worker;

/// <summary>One use a district's chart lists (design_checker check.use_choices): Gordium's word for it, its name as
/// the chart writes it, whether the chart permits it by right (null when the district has no use rule to say), and
/// the chart's words when it doesn't (a special permit, with the chart's page).</summary>
public sealed record UseChoice(string Id, string Name, bool? Permitted, string? Note);

/// <summary>One code in force at the place's addresses (design_checker codes_in_force.codes, the worker's words): its
/// title as the law names it, who makes it, its NYCRR part (null for the city's own), what it covers, whether Gordium
/// checks it (<see cref="Checks"/>, <see cref="CheckedPart"/>) and its link.</summary>
/// <param name="Title">Its title as the law names it.</param>
/// <param name="By">Who makes it ("City of Ithaca", "New York State"), or null.</param>
/// <param name="Part">Its NYCRR part, or null for the city's own.</param>
/// <param name="Covers">What it covers, in plain words.</param>
/// <param name="Gordium">"checks", "checks_part" or "not_yet"; a word the add-in doesn't know is read as not yet
/// (never as checked).</param>
/// <param name="CheckedPart">What Gordium checks of it (its results' heading), or null.</param>
/// <param name="Url">Where to read it, or null.</param>
public sealed record CodeInForce(string Title, string? By, string? Part, string Covers, string Gordium, string? CheckedPart, string? Url)
{
    /// <summary>The key a check names the book by where Gordium checks it ("zoning", or a state law's folder such as
    /// "new_york/new_york_state_building"): what the code book choice is kept and sent by; null for a book Gordium
    /// doesn't check, and from an older worker.</summary>
    public string? Key { get; init; }

    /// <summary>The edition Gordium's rulebook of it is (its source's year, "2025"), or null when the worker doesn't say
    /// (an older worker, or a code Gordium doesn't check).</summary>
    public string? Edition { get; init; }

    /// <summary>When and by what law that edition is in force, the source's own line, or null.</summary>
    public string? InForce { get; init; }

    /// <summary>Which buildings a check runs it for, its law's own word ("residential_code", "building_code": the code
    /// the check's code choice picks), or null: zoning, a book for every building, one Gordium doesn't check, an older
    /// worker (GOD-21's code books screen ticks it from the building's facts).</summary>
    public string? Scope { get; init; }

    /// <summary>The work a check runs it for, its law's own word ("existing_building_work": only where work on an
    /// existing building is stated), or null.</summary>
    public string? RunsFor { get; init; }

    /// <summary>The name the Setup form's code list and the results' coverage line say it by ("Ithaca Zoning (Ch. 325)",
    /// "NY Building Code", "plumbing": the data's own, codes_in_force.py `short`), or null: the title is then said.</summary>
    public string? Short { get; init; }

    /// <summary>Gordium checks it, whole or in part (anything else, a word it doesn't know included, is not yet).</summary>
    public bool Checks => Gordium is "checks" or "checks_part";
}

/// <summary>The place the options are for (the worker's <c>place</c>, check.place_answer): the place the project's address
/// is in; with no address, or one Gordium can't place, no place (<see cref="Jurisdiction"/> null: never one assumed).</summary>
/// <param name="Jurisdiction">The lot facts' jurisdiction for it, or null when the address can't be placed
/// (<see cref="Problem"/> says why: a check is then refused in the same words, never sent as another place's).</param>
/// <param name="Name">Its name ("City of Ithaca", "New York State"), or null.</param>
/// <param name="Zoning">Gordium has a zoning rulebook there: only then is a zoning district asked and checked.</param>
/// <param name="Why">Why this place, where the form should say it (no address yet), or null.</param>
/// <param name="NoZoningWords">What the results say of zoning where Gordium has none, or null.</param>
/// <param name="Problem">Why the address can't be placed, or null.</param>
public sealed record PlaceInfo(string? Jurisdiction, string? Name, bool Zoning, string? Why, string? NoZoningWords, string? Problem)
{
    /// <summary>The place Gordium checked before the address decided (an older worker sends no <c>place</c>).</summary>
    public static PlaceInfo Ithaca { get; } = new("regulations/jurisdictions/new_york/ithaca_city", "City of Ithaca", true, null, null, null);

    /// <summary>The keys of the code books Gordium checks here (the options' codes with a key), or null when not known: the
    /// code books ticked in Setup are sent only among these (a key saved that isn't one never refuses the check).</summary>
    public IReadOnlyList<string>? Books { get; init; }

    /// <summary>Each code book's key and the lot facts its rules read (<see cref="PlaceOptions.FactsRead"/>), or null.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>>? FactsRead { get; init; }

    /// <summary>The address the worker placed (the options asked for it), or null: a place is the project's only while
    /// its address is the one placed (review round 2: options kept from an earlier address named its place).</summary>
    public string? Address { get; init; }

    /// <summary>Whether this is the place of <paramref name="address"/>: the address it was decided for (spaces and
    /// case aside), or one not said (an older worker's, or the add-in's own default).</summary>
    public bool IsFor(string? address) =>
        Address is null || string.Equals(Squeeze(Address), Squeeze(address), StringComparison.OrdinalIgnoreCase);

    private static string Squeeze(string? s) => string.Join(' ', (s ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Reads the worker's <c>place</c> strictly (a field of another kind is refused).</summary>
    internal static PlaceInfo Parse(JsonElement p, string where)
    {
        if (p.ValueKind != JsonValueKind.Object)
            throw new WorkerProtocolException($"{where} is {StrictJson.Kind(p)}, not a place");
        var zoning = StrictJson.Field(p, "zoning", where);
        if (zoning.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new WorkerProtocolException($"{where}.zoning is {StrictJson.Kind(zoning)}, not true or false");
        string? Opt(string name) => p.TryGetProperty(name, out _) ? StrictJson.StringOrNull(p, name, where) : null;
        return new PlaceInfo(Opt("jurisdiction"), Opt("name"), zoning.ValueKind == JsonValueKind.True, Opt("why"),
                             Opt("no_zoning_words"), Opt("problem")) { Address = Opt("address") };
    }
}

/// <summary>What the older <c>options</c> command answers (<see cref="WorkerClient.OptionsAsync"/>): the place's
/// districts that have a rulebook, the city's use words with their names, and each district's uses, all read from the
/// rulebooks and the city's uses file by the worker, never kept by hand here. The add-in's Setup form offers them as
/// its Zone and Use choices.</summary>
/// <param name="Zones">The districts with a rulebook, in the worker's order.</param>
/// <param name="Uses">Every use word of the city and its name, in the file's order.</param>
/// <param name="DistrictUses">Each district's uses, permitted first, as its chart lists them.</param>
public sealed record PlaceOptions(IReadOnlyList<string> Zones, IReadOnlyList<(string Id, string Name)> Uses,
                                  IReadOnlyDictionary<string, IReadOnlyList<UseChoice>> DistrictUses)
{
    /// <summary>The uses whose buildings the Building Code covers whatever else is stated (check.building_code_uses:
    /// New York's code choice by the use alone), where the place's laws split buildings between books; empty
    /// elsewhere, and from a worker that doesn't send them. The Setup form then requires the occupancy group and the
    /// sprinkler system (Ben, 2026-11-23).</summary>
    public IReadOnlyList<string> BuildingCodeUses { get; init; } = [];

    /// <summary>Every code in force at the place's addresses, the city's first, then the state's books in the
    /// order of their Parts, each saying whether Gordium checks it (asked with <c>"codes": true</c>); null from a worker that sends
    /// none (an older one), or when the worker couldn't make the list (<see cref="CodesProblem"/> says why).</summary>
    public IReadOnlyList<CodeInForce>? Codes { get; init; }

    /// <summary>Each code book's key and the lot facts its rules read (the worker's <c>facts_read</c>, asked with the
    /// codes), or null from a worker that sends none (GOD-109: with zoning off, a fact no book in use reads isn't asked).</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>>? FactsRead { get; init; }

    /// <summary>Why the worker couldn't make the codes list, or null.</summary>
    public string? CodesProblem { get; init; }

    /// <summary>The place's topics (check sets and phases) as the worker sends them with <c>"check_sets": true</c>, the same
    /// catalog a check's answer carries (<c>view.check_sets</c>), kept as sent for the reader to read; null from a worker
    /// that sends none (an older one): then no topics card shows before the answer.</summary>
    public JsonElement? CheckSets { get; init; }

    /// <summary>The place these options are for (the worker's <c>place</c>), or null from an older worker or before it
    /// answers (then none is assumed: the worker places the address itself).</summary>
    public PlaceInfo? Place { get; init; }

    /// <summary>Reads the answer strictly: a field missing or of another kind is refused (the worker is then stopped
    /// by the client, as for any answer it can't read). Fields the form doesn't use (follow_ups, implied) are left.</summary>
    internal static PlaceOptions Parse(JsonElement result)
    {
        const string where = "options";
        var zones = StrictJson.Field(result, "zones", where);
        if (zones.ValueKind != JsonValueKind.Array)
            throw new WorkerProtocolException($"{where}.zones is {StrictJson.Kind(zones)}, not a list");
        var zoneList = zones.EnumerateArray().Select((z, i) => z.ValueKind == JsonValueKind.String && z.GetString()!.Length > 0
            ? z.GetString()! : throw new WorkerProtocolException($"{where}.zones[{i}] is {StrictJson.Kind(z)}, not a district")).ToList();
        var uses = new List<(string, string)>();
        foreach (var p in StrictJson.Object(result, "uses", where).EnumerateObject())
            uses.Add((p.Name, p.Value.ValueKind == JsonValueKind.String
                ? p.Value.GetString()! : throw new WorkerProtocolException($"{where}.uses[\"{p.Name}\"] is {StrictJson.Kind(p.Value)}, not a name")));
        var district = new Dictionary<string, IReadOnlyList<UseChoice>>(StringComparer.Ordinal);
        foreach (var d in StrictJson.Object(result, "district_uses", where).EnumerateObject())
        {
            if (d.Value.ValueKind != JsonValueKind.Array)
                throw new WorkerProtocolException($"{where}.district_uses[\"{d.Name}\"] is {StrictJson.Kind(d.Value)}, not a list");
            district[d.Name] = d.Value.EnumerateArray().Select((u, i) =>
            {
                var at = $"{where}.district_uses[\"{d.Name}\"][{i}]";
                if (u.ValueKind != JsonValueKind.Object)
                    throw new WorkerProtocolException($"{at} is {StrictJson.Kind(u)}, not a use");
                var permitted = StrictJson.Field(u, "permitted", at);
                return new UseChoice(StrictJson.String(u, "id", at, nonEmpty: true), StrictJson.String(u, "name", at),
                    permitted.ValueKind switch
                    {
                        JsonValueKind.True => true,
                        JsonValueKind.False => false,
                        JsonValueKind.Null => (bool?)null,
                        _ => throw new WorkerProtocolException($"{at}.permitted is {StrictJson.Kind(permitted)}, not true, false or null"),
                    },
                    StrictJson.StringOrNull(u, "note", at));
            }).ToList();
        }
        // optional (an older worker sends none): a list of use words, anything else refused
        var building = new List<string>();
        if (result.TryGetProperty("building_code_uses", out var bc))
        {
            if (bc.ValueKind != JsonValueKind.Array)
                throw new WorkerProtocolException($"{where}.building_code_uses is {StrictJson.Kind(bc)}, not a list");
            building.AddRange(bc.EnumerateArray().Select((u, i) => u.ValueKind == JsonValueKind.String && u.GetString()!.Length > 0
                ? u.GetString()! : throw new WorkerProtocolException($"{where}.building_code_uses[{i}] is {StrictJson.Kind(u)}, not a use")));
        }
        // optional too (asked for, but an older worker sends none): a list of codes, null, or anything else refused
        List<CodeInForce>? codes = null;
        if (result.TryGetProperty("codes", out var cs) && cs.ValueKind != JsonValueKind.Null)
        {
            if (cs.ValueKind != JsonValueKind.Array)
                throw new WorkerProtocolException($"{where}.codes is {StrictJson.Kind(cs)}, not a list");
            codes = cs.EnumerateArray().Select((c, i) =>
            {
                var at = $"{where}.codes[{i}]";
                if (c.ValueKind != JsonValueKind.Object)
                    throw new WorkerProtocolException($"{at} is {StrictJson.Kind(c)}, not a code");
                return new CodeInForce(StrictJson.String(c, "title", at, nonEmpty: true), StrictJson.StringOrNull(c, "by", at),
                                       StrictJson.StringOrNull(c, "part", at), StrictJson.String(c, "covers", at),
                                       StrictJson.String(c, "gordium", at, nonEmpty: true), StrictJson.StringOrNull(c, "checks", at),
                                       StrictJson.StringOrNull(c, "url", at))
                {
                    Key = c.TryGetProperty("key", out _) ? StrictJson.StringOrNull(c, "key", at) : null,
                    // an older worker sends neither: no edition said, never a guess
                    Edition = c.TryGetProperty("edition", out _) ? StrictJson.StringOrNull(c, "edition", at) : null,
                    InForce = c.TryGetProperty("in_force", out _) ? StrictJson.StringOrNull(c, "in_force", at) : null,
                    // an older worker sends neither: each book is shown ticked, and the check decides which run (never one ticked off by a guess)
                    Scope = c.TryGetProperty("scope", out _) ? StrictJson.StringOrNull(c, "scope", at) : null,
                    RunsFor = c.TryGetProperty("runs_for", out _) ? StrictJson.StringOrNull(c, "runs_for", at) : null,
                    // an older worker sends none: the title is said
                    Short = c.TryGetProperty("short", out _) ? StrictJson.StringOrNull(c, "short", at) : null,
                };
            }).ToList();
        }
        string? codesProblem = null;
        if (result.TryGetProperty("codes_problem", out var cp) && cp.ValueKind != JsonValueKind.Null)
            codesProblem = cp.ValueKind == JsonValueKind.String ? cp.GetString()
                : throw new WorkerProtocolException($"{where}.codes_problem is {StrictJson.Kind(cp)}, not words");
        // the topics: kept as sent (read tolerantly by CheckSetCatalog, as a check's answer's are); an object or nothing
        JsonElement? sets = result.TryGetProperty("check_sets", out var cks) && cks.ValueKind == JsonValueKind.Object ? cks.Clone() : null;
        // the place (from the address: an older worker sends none)
        PlaceInfo? place = result.TryGetProperty("place", out var pl) && pl.ValueKind != JsonValueKind.Null ? PlaceInfo.Parse(pl, $"{where}.place") : null;
        return new PlaceOptions(zoneList, uses, district) { BuildingCodeUses = building, Codes = codes, CodesProblem = codesProblem, CheckSets = sets, Place = place,
                                                             FactsRead = ReadFactsRead(result) };
    }

    /// <summary>The worker's <c>facts_read</c> (design_checker code_books.facts_read): each book's key and the lot facts
    /// its rules read; null when it sends none or in a form Gordium doesn't read (then every fact is asked, as before).</summary>
    private static IReadOnlyDictionary<string, IReadOnlyList<string>>? ReadFactsRead(JsonElement result)
    {
        if (!result.TryGetProperty("facts_read", out var map) || map.ValueKind != JsonValueKind.Object)
            return null;
        var read = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var book in map.EnumerateObject())
        {
            if (book.Value.ValueKind != JsonValueKind.Array)
                return null;
            var facts = new List<string>();
            foreach (var f in book.Value.EnumerateArray())
            {
                if (f.ValueKind != JsonValueKind.String || f.GetString() is not { Length: > 0 } name)
                    return null;
                facts.Add(name);
            }
            read[book.Name] = facts;
        }
        return read;
    }
}
