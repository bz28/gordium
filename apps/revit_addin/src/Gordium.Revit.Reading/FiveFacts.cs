namespace Gordium.Revit.Reading;

/// <summary>The five facts a check starts with (Ben's decision 1 of 2026-12-06; <see cref="SetupFacts.Required"/>), and
/// "Check zoning only": a check sent with some of them blank shows Zoning alone.</summary>
public static class FiveFacts
{
    /// <summary>The check set of the place's zoning (the City's own law).</summary>
    public const string ZoningSet = "zoning";

    /// <summary>The five facts' marks blank on Project Information (no value held) in <paramref name="model"/>.</summary>
    public static IReadOnlyList<MarkDefinition> Blank(RevitModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return [.. SetupFacts.Required.Where(m => SetupFacts.Value(model, m) is not { HasValue: true })];
    }

    /// <summary>Whether a check of <paramref name="model"/> is a zoning-only check: any of the five facts but the district
    /// blank (the district never is: nothing is checked without it). Never at a place whose zoning Gordium doesn't check
    /// (<paramref name="zoning"/> false: the address decides, Ben's adjustment 6), where no zoning is checked at all.</summary>
    public static bool ZoningOnly(RevitModel model, bool zoning = true) => zoning && Blank(model).Any(m => m != Marks.Zone);
}
