namespace Gordium.Revit.Reading;

/// <summary>
/// The occupancy groups follow the use they were set for (GOD-64): Gordium keeps the use the groups were last confirmed
/// under (<see cref="Marks.GroupsSetForUse"/> on Project Information), and while the use is another (changed since, in
/// this form or in Properties) or none was kept (a project set up before this: confirmed once), the groups step isn't
/// done: it says "confirm them for the new use", the groups held still shown. A use changed from a house to a bed and
/// breakfast with A-1 still ticked was "Set" and checked as Group A-1, so its sleeping-room rules never ran. Ticking the
/// groups again, or "Keep these groups", confirms them for the use now; Save keeps that use beside them.
/// </summary>
public static class GroupsFollowUse
{
    /// <summary>The button that confirms the groups held for the use now (chooses them again, written on Save).</summary>
    public const string KeepWords = "Keep these groups";

    /// <summary>Why the groups held need confirming for the use now, or null: they don't (none held, ticked in this form,
    /// no use given, or kept for this very use).</summary>
    public static string? Stale(SetupScreen screen, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        var groups = screen.Fields.FirstOrDefault(f => f.Mark == Marks.OccupancyGroups);
        var useField = screen.Fields.FirstOrDefault(f => f.Mark == Marks.Use);
        var now = UseNow(screen, draft);
        // ticked (or kept) in this form: confirmed for the use they were ticked under (Confirm notes it), so a use
        // chosen after them asks again; ticked with no use noted (a caller choosing them directly): for the use now
        if (draft?.Chosen(Marks.OccupancyGroups) is { } ticked)
            return ticked.Trim().Length == 0 ? null       // every group unticked: not stated, the step's own ask (focused review)
                : draft.Chosen(Marks.GroupsSetForUse) is { } at && now is not null && at != now
                ? $"Ticked for {Label(useField, at)}, before the use changed: confirm them for {Label(useField, now)}."
                : null;
        if (groups is not { IsSet: true })
            return null;                         // nothing held to go stale
        if (now is null)
            return null;                         // no use to confirm them for: the use's own step asks it first
        var kept = screen.GroupsSetFor;
        if (kept == now)
            return null;
        var nowWords = Label(useField, now);
        return kept is null
            ? $"Confirm these groups are right for {nowWords}: Gordium doesn't know which use they were set for."
            : $"Set for {Label(useField, kept)}, before the use changed: confirm them for {nowWords}.";
    }

    /// <summary>Notes, in the form, the use the groups are ticked (or kept) under: the pane calls it with each groups
    /// choice, so a use chosen after them asks for them again (review round 1).</summary>
    public static void Confirm(SetupScreen screen, SetupDraft draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(draft);
        if (UseNow(screen, draft) is { } now)
            draft.Choose(Marks.GroupsSetForUse, now);
        else
            draft.Forget(Marks.GroupsSetForUse);
    }

    /// <summary>The writes of a save outside the Setup form (the results pane's questions, review round 1) with the use
    /// the groups written are confirmed for beside them: the use written with them, else the one the project holds.</summary>
    public static IReadOnlyList<MarkWrite> WithUse(IReadOnlyList<MarkWrite> writes, string? useHeld)
    {
        ArgumentNullException.ThrowIfNull(writes);
        if (!writes.Any(w => w.Mark == Marks.OccupancyGroups) || writes.Any(w => w.Mark == Marks.GroupsSetForUse))
            return writes;
        var use = writes.FirstOrDefault(w => w.Mark == Marks.Use)?.Value.Text?.Trim() ?? useHeld?.Trim();
        return use is { Length: > 0 }
            ? [.. writes, new MarkWrite(SetupFacts.ProjectInformation, false, Marks.GroupsSetForUse, new MarkValue(true, Text: use), "Project Information")]
            : writes;
    }

    /// <summary>The use the groups are confirmed for now: the one chosen in the form, else the one the project holds.</summary>
    public static string? UseNow(SetupScreen screen, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        var chosen = draft?.Chosen(Marks.Use);
        var now = chosen is { Length: > 0 } c ? c.Trim()
            : screen.Fields.FirstOrDefault(f => f.Mark == Marks.Use)?.Current?.Trim();
        return now is { Length: > 0 } ? now : null;
    }

    /// <summary>What Save writes beside the groups: the use they are confirmed for, when they are ticked (or kept) in this
    /// form and a use is given; null otherwise (a use changed alone leaves the kept one, so the groups stay to confirm).</summary>
    public static MarkWrite? Write(SetupScreen screen, SetupDraft draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(draft);
        if (draft.Chosen(Marks.OccupancyGroups) is not { } ticked || OccupancyGroupWords.Parse(ticked) is null
            || Stale(screen, draft) is not null)
            return null;                         // nothing confirmed (or confirmed for another use than the one now)
        var groups = screen.Fields.FirstOrDefault(f => f.Mark == Marks.OccupancyGroups);
        if (groups is not null && draft.Writes([groups]).Problems.Count > 0)
            return null;                         // the groups' own write refused: no use kept beside groups not saved
        if (UseNow(screen, draft) is not { } now || now == screen.GroupsSetFor)
            return null;
        return new MarkWrite(SetupFacts.ProjectInformation, false, Marks.GroupsSetForUse, new MarkValue(true, Text: now), "Project Information");
    }

    /// <summary>The use by its plain name, never the dropdown's label with its zoning note (the note is said under Use;
    /// GOD-64 live eval: "confirm them for “Bed-and-breakfast inn (Not permitted by right in B-2a: …)”").</summary>
    private static string Label(SetupField? use, string value) =>
        use?.Choices.FirstOrDefault(c => c.Value == value)?.Name is { } name ? $"“{name}”" : $"“{value}”";
}
