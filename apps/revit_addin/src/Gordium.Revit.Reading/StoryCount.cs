using System.Globalization;

namespace Gordium.Revit.Reading;

// "Stories above grade plane" from the model's levels (the architect-experience redesign, Ben's tweak of 2026-12-06: a
// suggestion only when the ground level is known, with the working per level against RCNYS R202's STORY ABOVE GRADE
// PLANE; otherwise ask). Revit-free and tested (StoryCountTests). Gordium's reading of the law, kept to what the levels
// prove: a level with rooms whose floor is at or above the grade plane is counted (its "finished floor surface entirely
// above grade plane", R202, read at the level's elevation: a sunken room is not seen here, so the working says so); a level
// the architect marked Not a story is skipped (their statement); anything else (a level with rooms below the grade plane,
// a level with no rooms and no mark, no grade plane known) can't be told from the levels: a story below the grade plane is
// still one above it when the floor next above is more than 12 ft over the finished ground at any point (R202 item 2),
// which only the ground at every point shows (docs/decisions/2026-11-25_story_facts_from_the_model.md: "a story is never
// proven a basement"), so no number is suggested and the architect is asked. A suggestion is only a suggestion: it becomes
// the fact only by the architect's Accept, and Save writes it.

/// <summary>One level as the count reads it: its name, its elevation (feet, project), whether rooms are drawn on it, and
/// whether the architect marked it Not a story.</summary>
public sealed record StoryLevel(string Name, double Elevation, bool HasRooms, bool NotAStory);

/// <summary>A level's line of the working: counted, skipped, or not told, and why in the law's terms.</summary>
public enum StoryCall { Counted, Skipped, NotTold }

/// <summary>One line of the working: "Level 2 (10'-0\"): counted: rooms on it, its floor above the grade plane".</summary>
public sealed record StoryLine(StoryLevel Level, StoryCall Call, string Why)
{
    public string Words => $"{Level.Name} ({EdgeWords.FeetInches(Level.Elevation)}): " + Call switch
    {
        StoryCall.Counted => "counted, " + Why,
        StoryCall.Skipped => "not counted, " + Why,
        _ => "can't tell, " + Why,
    };
}

/// <summary>The count: the working per level, and the number suggested only when every level is told.</summary>
public sealed record StoryCount(IReadOnlyList<StoryLine> Lines, int? Suggested, string? Ask)
{
    /// <summary>The law the working reads, its words (RCNYS R202, PDF p.52; code_scope.CITES).</summary>
    public const string Law = "RCNYS R202, STORY ABOVE GRADE PLANE: “Any story having its finished floor surface entirely above grade " +
                              "plane, or in which the finished surface of the floor next above is either of the following: 1. More than " +
                              "6 feet (1829 mm) above grade plane. 2. More than 12 feet (3658 mm) above the finished ground level at any " +
                              "point. 3. More than 6 feet (1829 mm) above the finished ground level for more than 50 percent of the total " +
                              "building perimeter.”";

    /// <summary>The suggestion's words: "Gordium counts 3 from the model's levels and the ground."</summary>
    public string? Words => Suggested is { } n ? $"Gordium counts {n} from the model's levels and the grade plane." : null;

    /// <summary>The working of <paramref name="levels"/> against the grade plane at <paramref name="gradePlane"/> (feet, the
    /// levels' own datum), or null when the ground isn't known: then every level with rooms is not told, and nothing is
    /// suggested.</summary>
    public static StoryCount Of(IReadOnlyList<StoryLevel> levels, double? gradePlane)
    {
        ArgumentNullException.ThrowIfNull(levels);
        var lines = new List<StoryLine>();
        foreach (var l in levels.OrderBy(l => l.Elevation))
        {
            if (l.NotAStory)
                lines.Add(new(l, StoryCall.Skipped, "you marked it Not a story"));
            else if (!l.HasRooms)
                lines.Add(new(l, StoryCall.NotTold, "no rooms are drawn on it: a story nobody drew rooms on, or a roof or datum level (mark it Not a story if it isn't one)"));
            else if (gradePlane is not { } g)
                lines.Add(new(l, StoryCall.NotTold, "the grade plane isn't known, so where its floor is against it can't be told"));
            else if (l.Elevation >= g)
                lines.Add(new(l, StoryCall.Counted, "rooms on it, its floor at or above the grade plane (" + EdgeWords.FeetInches(g) + ")"));
            else
                lines.Add(new(l, StoryCall.NotTold, "its floor is below the grade plane: it is still a story above it if the floor next above is " +
                                                    "more than 12 ft over the finished ground at any point (R202 item 2), which the levels can't show"));
        }
        var told = lines.Count > 0 && lines.All(x => x.Call != StoryCall.NotTold);
        var counted = lines.Count(x => x.Call == StoryCall.Counted);
        return told && counted > 0
            ? new StoryCount(lines, counted, null)
            : new StoryCount(lines, null, lines.Count == 0 ? "The model has no levels Gordium could read: type the stories above grade plane."
                                                         : "Gordium can't count them from the levels (below): type the stories above grade plane.");
    }
}
