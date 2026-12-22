using System.Globalization;
using System.Text.Json;

namespace Gordium.Revit.Reading;

// The Setup form's address (GOD-6: "There needs to be a place to type in your address. It should be the first
// input."): the architect types it, Look up asks the City's and State's maps (design_checker.lookup_box, the same lookup
// the Rhino start box runs: site_lookup, plain code, no AI), and the form shows what they say. Every fact found is a
// suggestion, never written by the lookup: a fact it stands by is filled into the form's choices with its map's chip
// (ScreenOne.Fills: Ben's walkthrough, 2026-12-19), one it doubts asked, never filled; written with the other facts
// only on Save. Read
// tolerantly: a field missing or of another kind is as if not found, never a guess.

/// <summary>What one address lookup found (design_checker.lookup_box's last line), in the form's words.</summary>
/// <param name="Status">"found", "not_found", "outside_city", "error", or the lookup's other word.</param>
/// <param name="Message">The lookup's own words when it didn't find the lot ("This address is in the Town of
/// Ithaca..."), or empty.</param>
/// <param name="Address">The address as the State's geocoder writes it, or null.</param>
/// <param name="Zone">The district the City's zoning map draws the lot in, or null when it doesn't say one.</param>
/// <param name="Parcel">The tax parcel's id, or null.</param>
/// <param name="LotArea">The lot's area from the tax map, square feet, or null.</param>
/// <param name="CornerLot">"yes", "no", or null when the map leaves it to ask.</param>
/// <param name="Overlays">What else the maps draw on the lot (a historic district...), each in the lookup's words; null
/// when the lookup didn't say (never read as none).</param>
/// <param name="Asks">What the lookup asks the architect (a lot on two streets: which is the front).</param>
/// <param name="Checked">The day the maps were asked (the City's own day), or null.</param>
/// <param name="Sources">Each fact's source by its name in the lookup ("zone": "City of Ithaca zoning map, used live").</param>
public sealed record AddressFinding(string Status, string Message, string? Address, string? Zone, string? Parcel, double? LotArea,
                                    string? CornerLot, IReadOnlyList<string>? Overlays, IReadOnlyList<string> Asks, string? Checked,
                                    IReadOnlyDictionary<string, string> Sources)
{
    /// <summary>The lot was found.</summary>
    public bool Found => Status == "found";

    /// <summary>The address is outside the place Gordium's rules cover (the lookup's own test: the tax parcel's
    /// municipality code).</summary>
    public bool OutsidePlace => Status == "outside_city";

    /// <summary>Reads the lookup's answer; anything that isn't an object is a failed lookup.</summary>
    public static AddressFinding Read(JsonElement j)
    {
        if (j.ValueKind != JsonValueKind.Object)
            return Failed("The lookup gave no answer: set the facts yourself.");
        var facts = j.TryGetProperty("facts", out var f) && f.ValueKind == JsonValueKind.Object ? f : default;
        JsonElement Value(string name) => facts.ValueKind == JsonValueKind.Object && facts.TryGetProperty(name, out var fact)
                                          && fact.ValueKind == JsonValueKind.Object && fact.TryGetProperty("value", out var v) ? v : default;
        string? Text(JsonElement e) => e.ValueKind == JsonValueKind.String && e.GetString() is { } s && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;
        var lot = Value("lot");
        double? area = lot.ValueKind == JsonValueKind.Object && lot.TryGetProperty("area_sf", out var a) && a.ValueKind == JsonValueKind.Number
                       && a.GetDouble() is var sf && double.IsFinite(sf) && sf > 0 ? sf : null;
        var corner = Text(Value("corner_lot")) is "yes" or "no" ? Text(Value("corner_lot")) : null;
        // the overlays only as the lookup lists them: no list (not looked at, or another kind) is not "none"
        List<string>? overlays = Value("overlays") is { ValueKind: JsonValueKind.Array } o ? o.EnumerateArray().Select(Text).OfType<string>().ToList() : null;
        var asks = j.TryGetProperty("asks", out var ak) && ak.ValueKind == JsonValueKind.Array ? ak.EnumerateArray().Select(Text).OfType<string>().ToList() : [];
        // each fact's own standing (details[name].status: "suggested", or the lookup's doubt, "needs_review" or "ask",
        // with its reason): a fact the lookup doubts is said with its reason and never offered
        var statuses = new Dictionary<string, string>(StringComparer.Ordinal);
        var reasons = new Dictionary<string, string>(StringComparer.Ordinal);
        if (j.TryGetProperty("details", out var ds) && ds.ValueKind == JsonValueKind.Object)
            foreach (var d in ds.EnumerateObject())
            {
                if (d.Value.ValueKind != JsonValueKind.Object)
                    continue;
                if (Text(d.Value.TryGetProperty("status", out var dst) ? dst : default) is { } status)
                    statuses[d.Name] = status;
                if (Text(d.Value.TryGetProperty("reason", out var why) ? why : default) is { } reason)
                    reasons[d.Name] = reason;
            }
        var zones = Value("zone") is { ValueKind: JsonValueKind.Array } zs ? zs.EnumerateArray().Select(Text).OfType<string>().ToList() : [];
        var sources = new Dictionary<string, string>(StringComparer.Ordinal);
        if (j.TryGetProperty("labels", out var l) && l.ValueKind == JsonValueKind.Object)
            foreach (var p in l.EnumerateObject())
                if (Text(p.Value) is { } label)
                    sources[p.Name] = label;
        return new(Text(j.TryGetProperty("status", out var st) ? st : default) ?? "error",
                   Text(j.TryGetProperty("message", out var m) ? m : default) ?? "",
                   Text(Value("address")), Text(Value("zone")), Text(Value("parcel")), area, corner, overlays, asks,
                   Text(j.TryGetProperty("checked", out var c) ? c : default), sources)
        {
            Statuses = statuses, Reasons = reasons, ZoneList = zones,
            // the place the lot's own parcel map put it in, only with the lot found (lookup_box: never the address's words)
            Place = Text(j.TryGetProperty("status", out var s2) ? s2 : default) == "found"
                    ? Text(j.TryGetProperty("place", out var pl) ? pl : default) : null,
        };
    }

    /// <summary>The place the lot's own parcel map found it in (its jurisdiction, as the lot facts name it), or null:
    /// the one thing that places a lot where Gordium has zoning (Ben, 2026-12-08: never an address's words). Saved
    /// with the project for the address looked up (<see cref="SavedPlace"/>).</summary>
    public string? Place { get; init; }

    /// <summary>Each fact's standing in the lookup (details[name].status): "suggested", or its doubt ("needs_review",
    /// "ask"). A fact with none said is never offered.</summary>
    public IReadOnlyDictionary<string, string> Statuses { get; init; } = new Dictionary<string, string>();

    /// <summary>Why the lookup doubts a fact (details[name].reason), by the fact's name.</summary>
    public IReadOnlyDictionary<string, string> Reasons { get; init; } = new Dictionary<string, string>();

    /// <summary>The districts the map draws on the lot when it draws more than one (the zone's value a list), else empty.</summary>
    public IReadOnlyList<string> ZoneList { get; init; } = [];

    /// <summary>The lookup stands by the fact as found: its status "suggested", and the lot it was worked out on not
    /// doubted (a fact read off a lot that may be the wrong one is never offered).</summary>
    public bool Sure(string fact) =>
        Statuses.TryGetValue(fact, out var s) && s == "suggested"
        && (fact == "lot" || !Statuses.TryGetValue("lot", out var lot) || lot == "suggested");

    /// <summary>A lookup that couldn't run (Python missing, the maps unreachable past the time limit).</summary>
    public static AddressFinding Failed(string words) =>
        new("error", words, null, null, null, null, null, null, [], null, new Dictionary<string, string>());

    /// <summary>The lines the form shows under the address, each a plain sentence: what was found, or why not; a line
    /// the lookup doubts (its reason, a question it asks) marked so (the form shows it as one to check).</summary>
    public IReadOnlyList<AddressLine> Lines
    {
        get
        {
            if (!Found)
                return [new(Message.Length > 0 ? InForm(Message) : "Nothing found for this address: check it, or set the facts yourself.", true)];
            var lines = new List<AddressLine>();
            void Doubt(string fact)
            {
                if (Reasons.TryGetValue(fact, out var why) && !Asks.Contains(why) && lines.All(l => l.Words != why))
                    lines.Add(new(why, true));
            }
            if (Address is not null)
                lines.Add(new("Found: " + Address, !Sure("address")));
            Doubt("address");
            if (Zone is not null && Sure("zone"))
                lines.Add(new($"The City's zoning map shows {Zone}.", false));
            else if (ZoneList.Count > 1)
                lines.Add(new($"The City's zoning map draws more than one district on the lot ({PaneWords.And(ZoneList)}): choose it below.", true));
            else if (ZoneUnsureLine is { } unsure)
                lines.Add(new(unsure, true));
            else if (!Reasons.ContainsKey("zone"))         // a reason (the map unreachable...) says it instead
                lines.Add(new("The City's zoning map doesn't say a district here: choose it below.", false));
            Doubt("zone");
            var lot = new List<string>();
            if (Parcel is not null)
                lot.Add("tax parcel " + Parcel);
            if (LotArea is { } sf)
                lot.Add(string.Create(CultureInfo.InvariantCulture, $"about {sf:N0} sq ft on the tax map (±2 ft at its edges)"));
            if (lot.Count > 0)
                lines.Add(new(PaneWords.Capital(string.Join(", ", lot)) + ".", !Sure("lot")));
            Doubt("lot");
            if (CornerLot is not null && Sure("corner_lot"))
                lines.Add(new(CornerLot == "yes" ? "On two streets: a corner lot." : "On one street: not a corner lot.", false));
            else
                Doubt("corner_lot");
            if (Overlays is { } overlays && Sure("overlays"))
                lines.Add(new(overlays.Count == 0 ? "No historic district, gorge or flood overlay found on the City's or FEMA's maps."
                                                  : "Also on the lot: " + PaneWords.And(overlays) + ".", false));
            else
                Doubt("overlays");
            lines.AddRange(Asks.Select(a => new AddressLine(a, true)));
            return lines;
        }
    }

    /// <summary>The line saying the map's one district is one the lookup isn't sure of, or null (sure, none, or several).
    /// The form says it on the district field itself (ScreenOne.Doubt), so the fold of lines to review leaves it out
    /// there (ScreenOne.ToCheck).</summary>
    public string? ZoneUnsureLine =>
        Found && Zone is not null && !Sure("zone") && ZoneList.Count <= 1
            ? $"The City's zoning map shows {Zone}, but the lookup isn't sure of it: check the map and choose it below." : null;

    /// <summary>The lookup's own words (written for the Rhino start box, where the lot is drawn) as this form says
    /// them: the facts are set by hand here.</summary>
    private static string InForm(string words) => words
        .Replace("check it, or draw the lot.", "check it, or set the facts yourself.", StringComparison.Ordinal)
        .Replace("enter the site by hand.", "set the facts yourself.", StringComparison.Ordinal);

    /// <summary>Where the facts came from, and when: one line, the sources by name.</summary>
    public string? SourcesLine => Sources.Count == 0 ? null
        : "From " + PaneWords.And(Sources.Values.Distinct().ToList()) + (Checked is null ? "." : $", checked {Checked}.");

    /// <summary>The facts the form offers to choose from what was found (each written only on Save): the district, when
    /// it is one Gordium has rules for (<paramref name="zones"/>), and the corner lot, each only when the lookup stands by
    /// it (<see cref="Sure"/>); empty when nothing was found.</summary>
    public IReadOnlyList<(MarkDefinition Mark, string Value, string Words)> Offers(IReadOnlyCollection<string>? zones)
    {
        if (!Found)
            return [];
        var offers = new List<(MarkDefinition, string, string)>();
        if (Zone is { } z && Sure("zone") && zones is not null && zones.Contains(z))
            offers.Add((Marks.Zone, z, z));
        if (CornerLot is { } c && Sure("corner_lot"))
            offers.Add((Marks.CornerLot, c == "yes" ? "Yes" : "No", c == "yes" ? "a corner lot" : "not a corner lot"));
        return offers;
    }

    /// <summary>The button that chooses the offers: "Use R-1b and not a corner lot", or null for none.</summary>
    public static string? UseWords(IReadOnlyList<(MarkDefinition Mark, string Value, string Words)> offers) =>
        offers.Count == 0 ? null : "Use " + PaneWords.And(offers.Select(o => o.Words).ToList());
}

/// <summary>One line the form shows under the address: its words, and whether it is one to check (a doubt or a
/// question the lookup leaves the architect).</summary>
public sealed record AddressLine(string Words, bool Doubt);

/// <summary>Where the form's address lookup is: none yet, running (with its stage), or done.</summary>
/// <param name="Address">The address looked up.</param>
/// <param name="Step">The lookup's stage while it runs ("Reading the City zoning map…"), or null.</param>
/// <param name="Finding">What it found, once done; null while running.</param>
public sealed record AddressLookupState(string Address, string? Step, AddressFinding? Finding)
{
    public bool Running => Finding is null;
}

/// <summary>The place a Look up found the lot in, saved with the project (the Gordium: Place mark) for the address it
/// was found for: "&lt;jurisdiction&gt; | &lt;address&gt;". It places the lot only while the project's address is that one
/// (the address retyped: no place saved, so its strict ending decides the state-wide place, or it is asked for). Ben,
/// 2026-12-08: a lot is placed where Gordium has zoning only by that place's own parcel map, never by its address's
/// words.</summary>
public static class SavedPlace
{
    private const string Between = " | ";

    /// <summary>The mark's text for <paramref name="jurisdiction"/> found at <paramref name="address"/>.</summary>
    public static string Write(string jurisdiction, string address)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jurisdiction);
        ArgumentException.ThrowIfNullOrWhiteSpace(address);
        return jurisdiction.Trim() + Between + Same(address);
    }

    /// <summary>What a Look up said when the maps put the lot outside every place Gordium has zoning for, written
    /// with the address as a place is: "outside | &lt;address&gt;" (review round 6 of the place: a bare "" carried no
    /// address, so which address it went with had to be remembered elsewhere, and the form and the check parted).</summary>
    public const string OutsideWord = "outside";

    /// <summary>The mark's text for the lot found outside every place with zoning, at <paramref name="address"/>.</summary>
    public static string Outside(string address)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(address);
        return OutsideWord + Between + Same(address);
    }

    /// <summary>The jurisdiction <paramref name="held"/> saves for <paramref name="address"/>, or null: none saved, one
    /// saved for another address, the lot found outside (<see cref="Outside"/>), or a text Gordium didn't write. What
    /// the check sends (ProjectFacts.Placed).</summary>
    public static string? For(string? held, string? address) => Found(held, address) is { Length: > 0 } j ? j : null;

    /// <summary>What <paramref name="held"/> says of <paramref name="address"/>: the jurisdiction found, "" found outside,
    /// or null: nothing said of this address (none held, held for another address, or a text Gordium didn't write).</summary>
    public static string? Found(string? held, string? address)
    {
        // zoning off (GOD-109): every lot reads as found outside every place Gordium has zoning for, whatever a Look up
        // saved (kept in the model, unread, for when zoning is on again): its state's codes alone, no district
        if (!ZoningSwitch.On)
            return string.IsNullOrWhiteSpace(address) ? null : "";
        if (string.IsNullOrWhiteSpace(held) || string.IsNullOrWhiteSpace(address))
            return null;
        var at = held.IndexOf(Between, StringComparison.Ordinal);
        if (at <= 0)
            return null;
        var jurisdiction = held[..at].Trim();
        if (jurisdiction.Length == 0 || !SameAddress(held[(at + Between.Length)..], address))
            return null;
        return jurisdiction == OutsideWord ? "" : jurisdiction;
    }

    /// <summary>Whether two addresses are the same as a place is saved for them (case, spaces and lines aside).</summary>
    public static bool SameAddress(string? a, string? b) =>
        !string.IsNullOrWhiteSpace(a) && !string.IsNullOrWhiteSpace(b) && string.Equals(Same(a), Same(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>An address as compared: on one line (its lines joined by ", "), one space between words.</summary>
    private static string Same(string address) =>
        string.Join(' ', (Gordium.Worker.AddressLookupRun.OneLine(address) ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries));
}
