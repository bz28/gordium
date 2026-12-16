using System.Text.RegularExpressions;

namespace Gordium.Revit.Reading;

/// <summary>What the model shows of a building checklist line (plan A2): the answer it suggests and why, or only what it
/// found none of ("none in model": words, never an answer).</summary>
/// <param name="Mark">The line's mark.</param>
/// <param name="Value">The suggested value ("Yes"; "No" on a "has none" tick: the building has one), or null where the
/// model shows none: then nothing is suggested, since a feature not drawn is never "none" (a model may hold only part of
/// the building, a lift drawn as a generic box, a shaft cut by a floor's own boundary).</param>
/// <param name="Words">Why: "2 elevators or lifts drawn: Elevator - Hydraulic (Specialty Equipment), …", "none found: …" with where it looked, or what couldn't be read.</param>
public sealed record ChecklistHint(MarkDefinition Mark, string? Value, string Words)
{
    /// <summary>The model shows one: "None of the others" never answers this line none (plan A2: never "none" where one
    /// is drawn).</summary>
    public bool Drawn => Value is not null;

    /// <summary>None found, but the read can't be sure (eval 2026-12-15, S1 and S2: a linked model not loaded, a floor's
    /// outline not read, or only openings a stair stands in): nothing suggested, and "None of the others" never covers
    /// it either; the architect answers it.</summary>
    public bool Unsure { get; init; }

    /// <summary>Left for the architect: drawn, or not sure (never covered by "None of the others").</summary>
    public bool LeftToYou => Drawn || Unsure;
}

/// <summary>
/// The building checklist pre-ticked from the model (plan A2, Ben approved 2026-12-15): where Revit draws an elevator or
/// lift, a ramp, or a shaft opening, the card suggests Yes on its line, with what was found; the architect confirms it
/// (Use what the model shows), nothing is chosen without that click. Where none is drawn the line says so, and nothing
/// more: a feature not drawn is never suggested "none". A line the model shows one on is never answered "none" by "None
/// of the others" (<see cref="BuildingChecklist.NoneOfTheOthersChoices"/>). Exterior exit stairways aren't read: whether a
/// stair is outside the building isn't known from Revit's stairs alone. Revit-free: the Revit layer only lists the
/// elements (RevitMarks.ReadDrawn).
/// </summary>
public static class ChecklistFromModel
{
    public const string Elevator = "elevator";
    public const string Ramp = "ramp";
    public const string Shaft = "shaft";

    /// <summary>The words a family or type name says it is an elevator, escalator, moving walk or lift with (BCNYS 202 and
    /// the checklist line's words), whole words only (a "liftgate" or "Uplift" isn't one); "_" and "-" separate words, as
    /// Revit's library names join them ("M_Elevator-Electric", "Lift_Platform": A2's review round 2); a sewage "Lift
    /// Station" or a garage "Car Lift" isn't one (round 4: only a car, vehicle, auto or truck LIFT is set aside, never an
    /// elevator: a "Car Elevator" or "Vehicle_Elevator" carries cars in a hoistway, ASME A17.1's freight elevator kind).
    /// Eval 2026-12-15 (C2): the names of the kind the eval found missed are read too: a moving walkway ("MovingWalk",
    /// "Travelator"), a lift joined to its kind ("Stairlift", "Platformlift", "Homelift", "Wheelchairlift"), a
    /// limited-use/limited-application elevator ("LULA"), a vertical platform lift ("VPL") and an inclined lift
    /// ("Inclinator"): a name missed makes the line "none in the model", which "None of the others" may then cover. A
    /// dumbwaiter isn't one (<see cref="DumbwaiterWords"/>: its hoistway is a shaft).</summary>
    public static readonly Regex ElevatorWords = new(
        @"(?<![A-Za-z0-9])("
        + @"elevators?|escalators?|inclinators?|lulas?|vpls?|trav[ae]lators?"
        + @"|moving[\s_-]*walk(ways?|s)?"
        + @"|(stair|platform|home|wheelchair|porch|chair)[\s_-]*lifts?"
        + @"|(?<!(car|vehicle|auto|truck)[\s_-]+)lifts?(?![\s_-]*stations?)"
        + @")(?![A-Za-z0-9])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>A dumbwaiter (eval 2026-12-15, C2, resolved from the code): not an elevator under the checklist's line.
    /// ASME A17.1 (adopted by BCNYS 3001.2) defines a dumbwaiter apart from an elevator, a car "used exclusively for
    /// carrying materials" too small to carry people, and the rules the Elevators line sets aside are people's (1003.7's
    /// elevators in the means of egress, 1009's accessible means of egress, 1023.10's lobbies, 3006's elevator lobbies);
    /// but its hoistway is a shaft (BCNYS 3002.1: "elevator, dumbwaiter and other hoistway enclosures shall be
    /// constructed in accordance with Section 713"; the Shafts line's own words name a dumbwaiter hoistway), so one
    /// drawn is read on the Shafts line.</summary>
    public static readonly Regex DumbwaiterWords = new(@"(?<![A-Za-z0-9])dumb[\s_-]*waiters?(?![A-Za-z0-9])",
                                                        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>Whether a family or type named <paramref name="name"/> is a dumbwaiter (read on the Shafts line).</summary>
    public static bool IsDumbwaiter(string? name) => name is not null && DumbwaiterWords.IsMatch(name);

    /// <summary>Whether a family or type named <paramref name="name"/> is read as an elevator or lift.</summary>
    public static bool IsElevator(string? name) => name is not null && ElevatorWords.IsMatch(name);

    /// <summary>Revit's own category for elevators and escalators (since Revit 2022), by its BuiltInCategory name.</summary>
    public const string VerticalCirculation = "OST_VerticalCirculation";

    private static readonly Regex StairOrRamp = new(@"(?<![A-Za-z0-9])(stairs?|ramps?)(?![A-Za-z0-9])",
                                                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>Whether a family instance is read as an elevator or lift: by its family or type name in any category
    /// (<see cref="IsElevator"/>: a "Stair Lift" is a platform lift); in Vertical Circulation, Revit's own category,
    /// also whatever its name ("Hydraulic Passenger 2500 lb"), but one named only a stair or ramp (A2's review rounds 2
    /// and 3).</summary>
    public static bool IsElevatorInstance(string category, string? family, string? type) =>
        IsElevator(family) || IsElevator(type)
        || category == VerticalCirculation && !(Named(StairOrRamp, family) || Named(StairOrRamp, type));

    /// <summary>The words that name a part of an elevator (live run on Snowdon Towers, 2026-12-16: "Elevator
    /// Door-Center" families counted as 15 more elevators): a door or entrance, a frame, jamb, sill or threshold, a
    /// button, panel or station, a fixture, lantern, indicator or signal, an interior, a controller, a rail.</summary>
    public static readonly IReadOnlySet<string> ElevatorPartWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "door", "doors", "entrance", "entrances", "frame", "frames", "jamb", "jambs", "sill", "sills", "threshold",
        "thresholds", "button", "buttons", "panel", "panels", "fixture", "fixtures", "lantern", "lanterns", "indicator",
        "indicators", "signal", "signals", "station", "stations", "interior", "interiors", "controller", "controllers",
        "rail", "rails",
    };

    /// <summary>The words that name a kind of elevator or lift (review round 3): one of these makes the family a whole
    /// one even with a part word in it ("Stair Lift - Rail", "Platform Lift - Door", "Elevator-Hydraulic").</summary>
    public static readonly IReadOnlySet<string> ElevatorKindWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "stair", "stairs", "stairlift", "stairlifts", "platform", "platformlift", "wheelchair", "wheelchairlift", "home",
        "homelift", "residential", "porch", "chair", "hydraulic", "traction", "mrl", "machine", "passenger", "freight",
        "service", "escalator", "escalators", "lula", "vpl", "inclined", "inclinator", "moving", "walk", "travelator",
        "travellator",
    };

    private static readonly Regex WordBreak = new(@"[^A-Za-z0-9]+|(?<=[a-z])(?=[A-Z])", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>A name's words: split at spaces, "-", "_" and other marks, and where a lower-case letter meets a
    /// capital ("ElevatorDoor": elevator, door).</summary>
    public static IReadOnlyList<string> Words(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return WordBreak.Split(name).Where(w => w.Length > 0).ToList();
    }

    /// <summary>Whether an elevator family instance is only a part of one (its door, frame, sill, button…), by its family
    /// name (its type's where the family has none): a part word in it (<see cref="ElevatorPartWords"/>) and no word naming a
    /// kind of elevator or lift (<see cref="ElevatorKindWords"/>), in any order ("Elevator Door-Center", "Door - Elevator",
    /// "Hall Lantern - Elevator" are parts; "Stair Lift - Rail", "Platform Lift - Door" are whole: review round 3). Still
    /// one drawn (an elevator's door shows the building has one, so the line still suggests Yes and it is sent when no
    /// whole one is), but never counted or named as an elevator.</summary>
    public static bool IsElevatorPart(string? family, string? type)
    {
        if ((family ?? type) is not { } name)
            return false;
        var words = Words(name);
        return words.Any(ElevatorPartWords.Contains) && !words.Any(ElevatorKindWords.Contains);
    }

    private static readonly Regex RampWords = new(@"(?<![A-Za-z0-9])ramps?(?![A-Za-z0-9])",
                                                  RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private static bool Named(Regex words, string? name) => name is not null && words.IsMatch(name);

    /// <summary>Whether a Vertical Circulation instance is read as a ramp: named a ramp, and no elevator or lift (a family
    /// placed there instead of Revit's Ramps: never left out of both lines).</summary>
    public static bool IsRampInstance(string category, string? family, string? type) =>
        category == VerticalCirculation && !IsElevatorInstance(category, family, type) && (Named(RampWords, family) || Named(RampWords, type));

    /// <summary>The categories the Revit reader reads elevators, lifts and dumbwaiters from by their family or type name
    /// (RevitMarks.ReadDrawnIn), as the words name them: only these, never every category (A2's eval fixes: a "Lift and
    /// Slide" door or window, or a "Lift-top" table, isn't a lift, and one read as drawn is sent to the checker, which
    /// then refuses the architect's No), so the "none found" words say which were looked in.</summary>
    public const string NamedIn = "Specialty Equipment, Generic Models or Mechanical Equipment";

    /// <summary>Each kind's line: the mark, the value that says the building has one, its words, and what was looked in
    /// (said where none was found: S1, never a bare "none in the model"; only what the reader looks in: A2's eval fixes).</summary>
    private static readonly (string Kind, MarkDefinition Mark, string Has, string One, string Many, string LookedIn)[] Lines =
    [
        (Elevator, Marks.ElevatorsOrLifts, "Yes", "elevator or lift", "elevators or lifts",
         $"nothing in Vertical Circulation but a stair, ramp or dumbwaiter, and nothing in {NamedIn} named an elevator, lift, escalator or moving walk, in this model or its loaded links"),
        (Ramp, Marks.NoRamps, "No", "Ramp element", "Ramp elements", "no Ramp in this model or its loaded links"),
        (Shaft, Marks.ShaftsOrFloorOpenings, "Yes", "shaft or floor opening", "shafts or floor openings",
         $"no Shaft Opening, floor opening or hole in a floor's outline, and nothing in Vertical Circulation, {NamedIn} named a dumbwaiter, in this model or its loaded links"),
    ];

    /// <summary>What the model shows of each line it can read, by mark: drawn (a suggestion and what was found), not sure
    /// (what couldn't be read, or only openings a stair stands in: S1, S2), or none found, with where it looked (words
    /// only). Only what is in the design checked (its phase, its design option). None when the model's features weren't
    /// read.</summary>
    public static IReadOnlyDictionary<Guid, ChecklistHint> Of(RevitModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var hints = new Dictionary<Guid, ChecklistHint>();
        if (model.Drawn is not { } drawn)
            return hints;
        foreach (var (kind, mark, has, one, many, lookedIn) in Lines)
        {
            var found = InDesign(model, drawn, kind).ToList();
            var stair = found.Where(d => d.AroundStair).ToList();
            var parts = found.Where(d => !d.AroundStair && d.Part).ToList();
            var sure = found.Where(d => !d.AroundStair && !d.Part).ToList();
            var gaps = model.DrawnGaps.Where(g => (g.Kind is null || g.Kind == kind) && SiteReader.InDesignChecked(model, g.PhaseDemolished, g.DesignOption))
                .GroupBy(g => g.Words, StringComparer.Ordinal).Select(Counted).ToList();
            if (sure.Count > 0)
            {
                var words = $"{sure.Count} {(sure.Count == 1 ? one : many)} drawn: {Named(sure)}";
                if (parts.Count > 0)
                    words += $"; and {PartWords(parts.Count)}";
                if (stair.Count > 0)
                    words += $"; and {StairWords(stair.Count)}";
                hints[mark.Guid] = new(mark, has, words);
            }
            else if (parts.Count > 0)                 // only an elevator's parts drawn: they show it has one
                hints[mark.Guid] = new(mark, has, $"{PartWords(parts.Count)} drawn: {Named(parts)}");
            else if (stair.Count > 0)
                hints[mark.Guid] = new(mark, null, $"{Cap(StairWords(stair.Count))} ({Named(stair)}): an interior exit stair's own enclosure isn't one, an open stair's opening is; answer it") { Unsure = true };
            else if (gaps.Count > 0)
                hints[mark.Guid] = new(mark, null, $"none found in what Gordium could read, but {string.Join("; ", gaps)}: answer it") { Unsure = true };
            else
                hints[mark.Guid] = new(mark, null, $"none found: {lookedIn}");
        }
        return hints;
    }

    /// <summary>A gap's words, those said the same counted together: elements that couldn't be read, one gap each, said
    /// once with their count ("2 openings' outlines couldn't be read": review round 3); any other gap said once.</summary>
    private static string Counted(IGrouping<string, DrawnGap> same)
    {
        var n = same.Count();
        return n > 1 && same.First().Counted is { } noun && same.Key.StartsWith($"1 {noun.One}", StringComparison.Ordinal)
            ? $"{n} {noun.Many}{same.Key[(2 + noun.One.Length)..]}"
            : same.Key;
    }

    private static string PartWords(int n) => n == 1 ? "1 elevator door or part" : $"{n} elevator doors or parts";

    /// <summary>The drawn ones that count, of a kind: the whole ones, none a stair stands in; an elevator's parts only
    /// where no whole one is drawn (they still show one).</summary>
    private static List<DrawnFeature> Shows(RevitModel model, IReadOnlyList<DrawnFeature> drawn, string kind)
    {
        var found = InDesign(model, drawn, kind).Where(d => !d.AroundStair).ToList();
        return found.Any(d => !d.Part) ? found.Where(d => !d.Part).ToList() : found;
    }

    /// <summary>Said where the architect states a line none that the model shows (features_drawn sent: the checker
    /// doesn't use the statement), by its mark: "the model shows 16 elevators or lifts" (live run on Snowdon Towers,
    /// 2026-12-16: What changed said nothing of the No not used). Only the lines sent (elevators, shafts).</summary>
    public static IReadOnlyDictionary<Guid, string> Shown(RevitModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var shown = new Dictionary<Guid, string>();
        if (model.Drawn is not { } drawn)
            return shown;
        foreach (var (kind, mark, _, one, many, _) in Lines.Where(l => l.Kind is Elevator or Shaft))
        {
            var found = Shows(model, drawn, kind);
            if (found.Count > 0)
                shown[mark.Guid] = found.All(d => d.Part) ? $"the model shows {PartWords(found.Count)}"
                    : $"the model shows {found.Count} {(found.Count == 1 ? one : many)}";
        }
        return shown;
    }

    /// <summary>The value that states a line none: "No" on a line whose Yes says the building has one (Elevators, Shafts),
    /// "Yes" on a "has none" tick (No ramps, and every other has-none mark).</summary>
    public static string NoneValue(MarkDefinition mark) =>
        Lines.Any(l => l.Mark.Guid == mark.Guid && l.Has == "Yes") ? "No" : "Yes";

    private static string StairWords(int n) => n == 1 ? "1 opening a stair stands in" : $"{n} openings a stair stands in";

    private static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    private static string Named(IReadOnlyList<DrawnFeature> found)
    {
        var named = found.Select(d => $"{d.Name} ({d.Category})").Distinct(StringComparer.Ordinal).ToList();
        return named.Count > 2 ? string.Join(", ", named.Take(2)) + $" and {named.Count - 2} more" : string.Join(", ", named);
    }

    private static IEnumerable<DrawnFeature> InDesign(RevitModel model, IReadOnlyList<DrawnFeature> drawn, string kind) =>
        drawn.Where(d => d.Kind == kind && SiteReader.InDesignChecked(model, d.PhaseDemolished, d.DesignOption));

    /// <summary>Said where none was found, as the line's words begin ("none found: …").</summary>
    public const string NoneWords = "none found";

    /// <summary>The description's <c>features_drawn</c> (docs/interior/interior_description_format.md; eval 2026-12-15,
    /// C1: never sent before, so the checker's guard against a No over a drawn elevator never ran): the elevators and
    /// the shafts the model draws in the design checked, by name, a shaft a stair stands in left out (an interior exit
    /// stair's enclosure isn't one: the checker reads every name listed as one drawn); null when the model's features
    /// weren't read (nothing sent: never "none"). What couldn't be read isn't sent: it never overrules the architect's
    /// own answer (the card leaves such a line to them instead).</summary>
    public static System.Text.Json.Nodes.JsonObject? FeaturesDrawn(RevitModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (model.Drawn is not { } drawn)
            return null;
        System.Text.Json.Nodes.JsonArray Names(string kind) =>
            [.. Shows(model, drawn, kind).Select(d => $"{d.Name} ({d.Category})")
                .Distinct(StringComparer.Ordinal).Select(n => (System.Text.Json.Nodes.JsonNode?)n)];
        return new() { ["elevator"] = Names(Elevator), ["shaft"] = Names(Shaft) };
    }

    /// <summary>The holes among a floor's sketched loops (S1): each loop lying inside an odd number of the others (a
    /// floor's outline holds its holes; an island in a hole is floor again). Plan points, in order.</summary>
    public static IReadOnlyList<IReadOnlyList<(double X, double Y)>> Holes(IReadOnlyList<IReadOnlyList<(double X, double Y)>> loops)
    {
        ArgumentNullException.ThrowIfNull(loops);
        var holes = new List<IReadOnlyList<(double X, double Y)>>();
        for (var i = 0; i < loops.Count; i++)
        {
            if (loops[i].Count < 3)
                continue;
            var p = loops[i][0];
            var around = Enumerable.Range(0, loops.Count).Count(j => j != i && loops[j].Count >= 3 && Inside(loops[j], p));
            if (around % 2 == 1)
                holes.Add(loops[i]);
        }
        return holes;
    }

    /// <summary>Whether a plan point lies inside an outline (ray casting; on the edge either way).</summary>
    public static bool Inside(IReadOnlyList<(double X, double Y)> outline, (double X, double Y) p)
    {
        ArgumentNullException.ThrowIfNull(outline);
        var inside = false;
        for (int i = 0, j = outline.Count - 1; i < outline.Count; j = i++)
        {
            var (xi, yi) = outline[i];
            var (xj, yj) = outline[j];
            if ((yi > p.Y) != (yj > p.Y) && p.X < (xj - xi) * (p.Y - yi) / (yj - yi) + xi)
                inside = !inside;
        }
        return inside;
    }

    /// <summary>The suggestions the card's "Use what the model shows" takes: each drawn line still blank, its value.</summary>
    public static IReadOnlyList<(MarkDefinition Mark, string Value)> Suggested(IReadOnlyList<ChecklistItem> items, SetupDraft? draft) =>
        (items ?? throw new ArgumentNullException(nameof(items)))
            .Where(i => i.Hint is { Drawn: true } && i.Blank(draft)).Select(i => (i.Mark, i.Hint!.Value!)).ToList();

    /// <summary>The button's words.</summary>
    public static string UseWords(int n) => n == 1 ? "Use what the model shows (1 line)" : $"Use what the model shows ({n} lines)";
}
