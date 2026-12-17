namespace Gordium.Revit.Reading;

/// <summary>One element whose name or OmniClass suggests it is no stair (<see cref="StairReader.NameSays"/>): what the
/// pane's "Is this a stair?" shows and, on the architect's confirm, writes.</summary>
/// <param name="Id">The element's UniqueId.</param>
/// <param name="Category">Its category's built-in name (<c>OST_GenericModel</c>).</param>
/// <param name="Name">Its type's name (or its family's, or its id, when Revit gives none).</param>
/// <param name="Family">Its family's name, or null.</param>
/// <param name="Says">What its labels suggest ("named a drain", "classed a door (OmniClass 23.30.10.00)").</param>
public sealed record NotAStairSuggestion(string Id, string Category, string Name, string? Family, string Says);

/// <summary>
/// "Is this a stair?" on each stair result's page (ST-16, Ben's rule of 2026-12-17: a name may only pre-fill a suggestion the
/// architect confirms, or push toward needs review; it never takes anything out of checking). Revit-free so it is
/// tested. The reader keeps every element its name alone suggests is no stair as something that may hide a stair, so the
/// stair rules need review (<see cref="StairReader.Blockers"/>); the pane lists them, each pre-ticked "Not a stair" with
/// what its name says, and only the architect's confirm writes <c>Gordium: Not a stair</c> Yes on the ticked ones
/// (through the pane's one writer, RevitMarks.Write), then checks again. Never a No: an element unticked stays blank, so
/// it still stops the stairs being all. The same confirm-the-readings step as the room uses' (<see cref="UseReadings"/>).
/// </summary>
public static class NotAStairReadings
{
    /// <summary>The one transaction the confirm writes in (one Ctrl+Z takes it all back).</summary>
    public const string Transaction = "Gordium: confirm the elements that are not stairs";

    /// <summary>What the confirm says above the list.</summary>
    public const string Intro = "Is this a stair? Gordium can't tell from these elements' shape, and their names (or " +
                                "classes) suggest no one walks up them. A name never clears one on its own: until you " +
                                "confirm, each keeps the stair rules needing review. Confirming writes Gordium: Not a stair " +
                                "Yes on each one ticked, as if you had set it, and checks again. Untick any that is a stair " +
                                "or part of one.";

    /// <summary>Whether a card offers the confirm: suggestions to confirm, and the card is the stairs' (it asks for the
    /// stairs, field <c>stairs</c>, or says the stairs aren't all or aren't in the drawing: a <c>drawing:</c> card naming
    /// the stairs).</summary>
    public static bool Offered(string? key, string? field, IReadOnlyList<NotAStairSuggestion> readings)
    {
        ArgumentNullException.ThrowIfNull(readings);
        return readings.Count > 0
               && (field == "stairs" || key is not null && key.StartsWith("drawing:", StringComparison.Ordinal)
                                                        && key.Contains("stairs", StringComparison.Ordinal));
    }

    /// <summary>How many elements a result's page asks "Is this a stair?" of: all the check's suggestions where one of
    /// the result's own asks is the stairs card's (<see cref="Offered"/>), else 0. The calm pane (an answer with check
    /// sets) lists no cards, so its results' pages carry the button (review round 2).</summary>
    public static int AskedOn(ResultViewsModel views, string rowId, IReadOnlyList<NotAStairSuggestion> readings)
    {
        ArgumentNullException.ThrowIfNull(views);
        ArgumentNullException.ThrowIfNull(readings);
        return readings.Count > 0 && ResultViews.CardsOf(views, rowId).Any(c => Offered(c.Key, c.Field, readings)) ? readings.Count : 0;
    }

    /// <summary>The button's tag (the renders find it by it).</summary>
    public const string ButtonTag = "pane.not_a_stair";

    /// <summary>The button on a stair result's page: "Is this a stair?…", or "Is this a stair? (14 elements)…" (the words
    /// the blocker lines name, <see cref="StairReader.SuggestionAsk"/>: review round 3).</summary>
    public static string ButtonWords(int n) => n == 1 ? "Is this a stair?…" : $"Is this a stair? ({n} elements)…";

    /// <summary>One line of the list: "6\" Wide (family Trench_Drain_3936): named a drain; Revit id 374732", the id
    /// telling apart the many alike (Auburn's 14 trench drains) and finding each with Select by ID (review round 1).</summary>
    public static string Line(NotAStairSuggestion s)
    {
        ArgumentNullException.ThrowIfNull(s);
        var family = s.Family is { Length: > 0 } f && !string.Equals(f, s.Name, StringComparison.Ordinal) ? $" (family {f})" : "";
        var id = RevitId(s.Id) is { } n ? "; Revit id " + n.ToString(System.Globalization.CultureInfo.InvariantCulture) : "";
        return $"{s.Name}{family}: {s.Says}{id}";
    }

    /// <summary>Revit's element id from its UniqueId (an episode GUID, then the id as 8 hex digits:
    /// "462e4f8b-65b0-401f-9d57-049536f7f2dc-0005b7cc" is 374732), or null when it isn't one.</summary>
    public static long? RevitId(string uniqueId) =>
        uniqueId is { Length: 45 } u && u[36] == '-' && Guid.TryParse(u[..36], out _)
        && long.TryParse(u[37..], System.Globalization.NumberStyles.AllowHexSpecifier, System.Globalization.CultureInfo.InvariantCulture, out var n)
            ? n : null;

    /// <summary>The confirm's own button: "Not a stair: 12" (the elements ticked).</summary>
    public static string ConfirmWords(int ticked) => ticked == 1 ? "Confirm 1 is not a stair" : $"Confirm {ticked} are not stairs";

    /// <summary>What the confirm writes: <c>Gordium: Not a stair</c> Yes on each element shown and not unticked
    /// (<paramref name="leftOut"/>, by id), each once. Never an element the list didn't show, never a No.</summary>
    public static IReadOnlyList<MarkWrite> Writes(IReadOnlyList<NotAStairSuggestion> shown, IEnumerable<string> leftOut)
    {
        ArgumentNullException.ThrowIfNull(shown);
        ArgumentNullException.ThrowIfNull(leftOut);
        var skip = leftOut.ToHashSet(StringComparer.Ordinal);
        return shown.Where(s => !skip.Contains(s.Id)).DistinctBy(s => s.Id)
                    .Select(s => new MarkWrite(s.Id, false, Marks.NotAStair, new MarkValue(true, 1), $"{s.Category.Replace("OST_", "")} {s.Name}"))
                    .ToList();
    }

    /// <summary>What the pane says when nothing is ticked.</summary>
    public const string NothingTicked = "Nothing confirmed: no element was ticked, so each still keeps the stair rules needing review.";

    /// <summary>What the pane says when Revit didn't take every write: what was confirmed, if anything (one Ctrl+Z undoes
    /// it), what wasn't and the likely reason (Gordium: Not a stair not on Generic Models in this project), and that
    /// nothing was checked.</summary>
    public static string NotWritten(IReadOnlyList<string> refused, int applied, string status)
    {
        ArgumentNullException.ThrowIfNull(refused);
        var done = applied > 0 && status == "Committed";
        var why = refused.Count > 0 ? string.Join("; ", refused) : $"Revit didn't take the change ({status})";
        var fix = refused.Any(r => r.Contains(UseReadings.NoParameter, StringComparison.Ordinal))
            ? " Gordium: Not a stair isn't on those elements in this project: click Mark for egress, then confirm again." : "";
        return done
            ? $"Confirmed {applied} not a stair (Ctrl+Z undoes it); these weren't written: {why}. Nothing was checked.{fix}"
            : $"Nothing was confirmed not a stair, so nothing was checked: {why}.{fix}";
    }

    /// <summary>What the pane says after a confirm Revit took.</summary>
    public static string Done(int applied) =>
        applied == 1 ? "Confirmed 1 element is not a stair (Ctrl+Z undoes it)." : $"Confirmed {applied} elements are not stairs (Ctrl+Z undoes it).";
}
