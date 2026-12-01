using System.Globalization;
using System.Text.Json;

namespace Gordium.Revit.Reading;

// The Setup form's address (GOD-6: "There needs to be a place to type in your address. It should be the first
// input."): the architect types it, Look up asks the City's and State's maps (design_checker.lookup_box, the same lookup
// the Rhino start box runs: site_lookup, plain code, no AI), and the form shows what they say. Every fact found is a
// suggestion, never written by the lookup: the zoning district is chosen only by the architect's own click (Use R-1b),
// then written with the other facts on Save (Marks.Zone: Gordium never fills the district from a lookup). Read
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
            return Failed("The lookup gave no answer: type the facts by hand.");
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
        var sources = new Dictionary<string, string>(StringComparer.Ordinal);
        if (j.TryGetProperty("labels", out var l) && l.ValueKind == JsonValueKind.Object)
            foreach (var p in l.EnumerateObject())
                if (Text(p.Value) is { } label)
                    sources[p.Name] = label;
        return new(Text(j.TryGetProperty("status", out var st) ? st : default) ?? "error",
                   Text(j.TryGetProperty("message", out var m) ? m : default) ?? "",
                   Text(Value("address")), Text(Value("zone")), Text(Value("parcel")), area, corner, overlays, asks,
                   Text(j.TryGetProperty("checked", out var c) ? c : default), sources);
    }

    /// <summary>A lookup that couldn't run (Python missing, the maps unreachable past the time limit).</summary>
    public static AddressFinding Failed(string words) =>
        new("error", words, null, null, null, null, null, null, [], null, new Dictionary<string, string>());

    /// <summary>The lines the form shows under the address, each a plain sentence: what was found, or why not.</summary>
    public IReadOnlyList<string> Lines
    {
        get
        {
            if (!Found)
                return [Message.Length > 0 ? Message : "Nothing found for this address: check it, or set the facts by hand."];
            var lines = new List<string>();
            if (Address is not null)
                lines.Add("Found: " + Address);
            lines.Add(Zone is null ? "The City's zoning map doesn't say a district here: choose it below."
                                   : $"The City's zoning map shows {Zone}.");
            var lot = new List<string>();
            if (Parcel is not null)
                lot.Add("tax parcel " + Parcel);
            if (LotArea is { } sf)
                lot.Add(string.Create(CultureInfo.InvariantCulture, $"about {sf:N0} sq ft on the tax map (±2 ft at its edges)"));
            if (lot.Count > 0)
                lines.Add(PaneWords.Capital(string.Join(", ", lot)) + ".");
            if (CornerLot is not null)
                lines.Add(CornerLot == "yes" ? "On two streets: a corner lot." : "On one street: not a corner lot.");
            if (Overlays is { } overlays)
                lines.Add(overlays.Count == 0 ? "No historic district, gorge or flood overlay found on the City's maps."
                                              : "Also on the lot: " + PaneWords.And(overlays) + ".");
            lines.AddRange(Asks);
            return lines;
        }
    }

    /// <summary>Where the facts came from, and when: one line, the sources by name.</summary>
    public string? SourcesLine => Sources.Count == 0 ? null
        : "From " + PaneWords.And(Sources.Values.Distinct().ToList()) + (Checked is null ? "." : $", checked {Checked}.");

    /// <summary>The facts the form offers to choose from what was found (each written only on Save): the district, when
    /// it is one Gordium has rules for (<paramref name="zones"/>), and the corner lot; empty when nothing was found.</summary>
    public IReadOnlyList<(MarkDefinition Mark, string Value, string Words)> Offers(IReadOnlyCollection<string>? zones)
    {
        if (!Found)
            return [];
        var offers = new List<(MarkDefinition, string, string)>();
        if (Zone is { } z && zones is not null && zones.Contains(z))
            offers.Add((Marks.Zone, z, z));
        if (CornerLot is { } c)
            offers.Add((Marks.CornerLot, c == "yes" ? "Yes" : "No", c == "yes" ? "a corner lot" : "not a corner lot"));
        return offers;
    }

    /// <summary>The button that chooses the offers: "Use R-1b and not a corner lot", or null for none.</summary>
    public static string? UseWords(IReadOnlyList<(MarkDefinition Mark, string Value, string Words)> offers) =>
        offers.Count == 0 ? null : "Use " + PaneWords.And(offers.Select(o => o.Words).ToList());
}

/// <summary>Where the form's address lookup is: none yet, running (with its stage), or done.</summary>
/// <param name="Address">The address looked up.</param>
/// <param name="Step">The lookup's stage while it runs ("Reading the City zoning map…"), or null.</param>
/// <param name="Finding">What it found, once done; null while running.</param>
public sealed record AddressLookupState(string Address, string? Step, AddressFinding? Finding)
{
    public bool Running => Finding is null;
}
