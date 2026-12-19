namespace Gordium.Revit.Reading;

// The Setup form's suggestions for the five facts (the architect-experience redesign, Ben's tweaks of 2026-12-06): each
// only a suggestion with its source, never a fact until the architect's Accept (one each, or Accept all), and written
// only on Save with the other facts. Made only where the law or the model says it unambiguously:
// - the occupancy group from the use where the Building Code names that use in one group (GroupSuggestion: today a
//   multiple-family dwelling, BCNYS 310.3's R-2), with the code's words;
// - the stories above grade plane from the model's levels where the ground level is known (StoryCount), with the working
//   per level.
// The use itself is not suggested: a building of three or more units with a kitchen each is a multiple dwelling or
// one-family attached dwellings (row houses) under Ithaca §325-3B's two definitions, which the model's rooms can't tell
// apart, so the architect is asked. The zoning district comes from the address lookup's own "Use" (its source the
// City's map). Sprinklers and new or existing work: Revit can't show them, so no suggestion.

/// <summary>One suggestion: the fact, the value it would choose, what the form says, and why (its source).</summary>
public sealed record FactSuggestion(MarkDefinition Mark, string Value, string Words, string Basis)
{
    /// <summary>Where it comes from, as the form's chip says it beside Accept and once accepted (<see cref="SetupSources"/>).</summary>
    public string Source { get; init; } = SetupSources.Suggested;
}

public static class FactSuggestions
{
    /// <summary>The suggestions for the facts not set and not chosen in <paramref name="draft"/>: the occupancy group
    /// from the use (as chosen or held), the stories from <paramref name="stories"/>' count.</summary>
    public static IReadOnlyList<FactSuggestion> Of(IReadOnlyList<SetupField> fields, SetupDraft? draft, StoryCount? stories)
    {
        ArgumentNullException.ThrowIfNull(fields);
        var list = new List<FactSuggestion>();
        // open: not done, and nothing chosen; "" chosen is a choice taken back (#434's groups all unticked: not stated), so
        // the suggestion comes back (merge train 10, round 2)
        bool Open(MarkDefinition m) => fields.FirstOrDefault(f => f.Mark == m) is { } f && !SetupSteps.Done(f, draft)
                                       && string.IsNullOrWhiteSpace(draft?.Chosen(m));
        var use = draft?.Chosen(Marks.Use) ?? fields.FirstOrDefault(f => f.Mark == Marks.Use)?.Current;
        if (Open(Marks.OccupancyGroups) && GroupSuggestion.For(use) is { } g)
            list.Add(new FactSuggestion(Marks.OccupancyGroups, g.Group, g.Words, g.Basis) { Source = SetupSources.Use });
        if (Open(Marks.StoriesAboveGradePlane) && stories?.Suggested is { } n && stories.Words is { } words)
            list.Add(new FactSuggestion(Marks.StoriesAboveGradePlane, n.ToString(System.Globalization.CultureInfo.InvariantCulture), words,
                                        string.Join("\n", stories.Lines.Select(l => l.Words)) + "\n\n" + StoryCount.Law) { Source = SetupSources.Levels });
        return list;
    }

    /// <summary>Accept: each suggestion chosen in the draft (written only on Save), nothing else.</summary>
    public static void Accept(SetupDraft draft, IEnumerable<FactSuggestion> accepted)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(accepted);
        foreach (var s in accepted)
            draft.Choose(s.Mark, s.Value, s.Source);
    }
}
