namespace Gordium.Revit.Reading;

// Linear GOD-56 (Ben's review of Dec 21: "keep, with a wording fix"): an unfamiliar question gets a short "What's this?"
// fold under it: what it asks, one example, and when to answer No. The advice must match the checker: for Occupant load
// increased a blank is read as Yes (each room's larger reading at least its area / 7: occupant_load.py), so the fold says
// "Answer No if you design to Table 1004.5's count", never "leave it blank if there is no increase". Data: a question
// added is one entry, its words checked against the mark's own description (Marks.cs) and the checker.

/// <summary>A question's "What's this?" fold: what it asks, an example, and how to answer.</summary>
/// <param name="Asks">What the question asks, in plain words.</param>
/// <param name="Example">One worked example, with real numbers.</param>
/// <param name="Answer">How to answer it, as the checker reads each answer (blank included).</param>
/// <param name="Law">The section it comes from.</param>
public sealed record FactHelpText(string Asks, string Example, string Answer, string Law);

/// <summary>The "What's this?" folds of step 4's unfamiliar questions (GOD-56), by mark.</summary>
public static class FactHelp
{
    /// <summary>The fold's heading.</summary>
    public const string Heading = "What's this?";

    private static readonly Dictionary<Guid, FactHelpText> ByMark = new()
    {
        [Marks.OccupantLoadIncreased.Guid] = new(
            Asks: "Whether the design is for more people than Table 1004.5's occupant load factors give. BCNYS 1004.5.1 allows it, up to one " +
                  "occupant per 7 sq ft of occupiable floor, when every other requirement is met for that number.",
            Example: "A 1,000 sq ft apartment is 5 occupants at Table 1004.5's 200 sq ft gross per occupant. Designed for 8, it takes the " +
                     "increase: answer Yes.",
            Answer: "Answer No if you design to Table 1004.5's count. Left blank, Gordium reads it as Yes: each room's load is taken as high " +
                    "as its area / 7, so rules an increase could fail need review.",
            Law: "BCNYS 1004.5 and 1004.5.1"),
    };

    /// <summary>The fold for a question, or null: it needs none.</summary>
    public static FactHelpText? Of(MarkDefinition mark) =>
        ByMark.TryGetValue((mark ?? throw new ArgumentNullException(nameof(mark))).Guid, out var help) ? help : null;

    /// <summary>Every question with a fold.</summary>
    public static IReadOnlyCollection<Guid> Marks_ => ByMark.Keys;
}
