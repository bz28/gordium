using System.Text.RegularExpressions;

namespace Gordium.Revit.Reading;

/// <summary>What the model shows of a building checklist line (plan A2): the answer it suggests and why, or only what it
/// found none of ("none in model": words, never an answer).</summary>
/// <param name="Mark">The line's mark.</param>
/// <param name="Value">The suggested value ("Yes"; "No" on a "has none" tick: the building has one), or null where the
/// model shows none: then nothing is suggested, since a feature not drawn is never "none" (a model may hold only part of
/// the building, a lift drawn as a generic box, a shaft cut by a floor's own boundary).</param>
/// <param name="Words">Why: "2 drawn: Elevator - Hydraulic (Specialty Equipment), …", or "none in the model".</param>
public sealed record ChecklistHint(MarkDefinition Mark, string? Value, string Words)
{
    /// <summary>The model shows one: "None of the others" never answers this line none (plan A2: never "none" where one
    /// is drawn).</summary>
    public bool Drawn => Value is not null;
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
    /// Station" or a garage "Car Lift" isn't one (round 4).</summary>
    public static readonly Regex ElevatorWords = new(@"(?<![A-Za-z0-9])(?<!(car|vehicle|auto|truck)[\s_-]+)(elevators?|lifts?(?![\s_-]*stations?)|escalators?|moving[\s_-]+walks?|wheelchair[\s_-]+lifts?)(?![A-Za-z0-9])",
                                                      RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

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

    private static readonly Regex RampWords = new(@"(?<![A-Za-z0-9])ramps?(?![A-Za-z0-9])",
                                                  RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private static bool Named(Regex words, string? name) => name is not null && words.IsMatch(name);

    /// <summary>Whether a Vertical Circulation instance is read as a ramp: named a ramp, and no elevator or lift (a family
    /// placed there instead of Revit's Ramps: never left out of both lines).</summary>
    public static bool IsRampInstance(string category, string? family, string? type) =>
        category == VerticalCirculation && !IsElevatorInstance(category, family, type) && (Named(RampWords, family) || Named(RampWords, type));

    /// <summary>Each kind's line: the mark and the value that says the building has one.</summary>
    private static readonly (string Kind, MarkDefinition Mark, string Has, string One, string Many)[] Lines =
    [
        (Elevator, Marks.ElevatorsOrLifts, "Yes", "elevator or lift", "elevators or lifts"),
        (Ramp, Marks.NoRamps, "No", "Ramp element", "Ramp elements"),
        (Shaft, Marks.ShaftsOrFloorOpenings, "Yes", "Shaft Opening", "Shaft Openings"),
    ];

    /// <summary>What the model shows of each line it can read, by mark: drawn (a suggestion and what was found) or none
    /// in the model (words only). Only what is in the design checked (its phase, its design option). None when the
    /// model's features weren't read.</summary>
    public static IReadOnlyDictionary<Guid, ChecklistHint> Of(RevitModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var hints = new Dictionary<Guid, ChecklistHint>();
        if (model.Drawn is not { } drawn)
            return hints;
        foreach (var (kind, mark, has, one, many) in Lines)
        {
            var found = drawn.Where(d => d.Kind == kind && SiteReader.InDesignChecked(model, d.PhaseDemolished, d.DesignOption)).ToList();
            if (found.Count == 0)
            {
                hints[mark.Guid] = new(mark, null, NoneWords);
                continue;
            }
            var named = found.Select(d => $"{d.Name} ({d.Category})").Distinct(StringComparer.Ordinal).ToList();
            var shown = named.Count > 2 ? string.Join(", ", named.Take(2)) + $" and {named.Count - 2} more" : string.Join(", ", named);
            hints[mark.Guid] = new(mark, has, $"{found.Count} {(found.Count == 1 ? one : many)} drawn: {shown}");
        }
        return hints;
    }

    /// <summary>Said where the model shows none: words only.</summary>
    public const string NoneWords = "none in the model";

    /// <summary>The suggestions the card's "Use what the model shows" takes: each drawn line still blank, its value.</summary>
    public static IReadOnlyList<(MarkDefinition Mark, string Value)> Suggested(IReadOnlyList<ChecklistItem> items, SetupDraft? draft) =>
        (items ?? throw new ArgumentNullException(nameof(items)))
            .Where(i => i.Hint is { Drawn: true } && i.Blank(draft)).Select(i => (i.Mark, i.Hint!.Value!)).ToList();

    /// <summary>The button's words.</summary>
    public static string UseWords(int n) => n == 1 ? "Use what the model shows (1 line)" : $"Use what the model shows ({n} lines)";
}
