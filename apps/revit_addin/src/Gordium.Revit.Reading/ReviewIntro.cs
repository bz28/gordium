namespace Gordium.Revit.Reading;

/// <summary>The Architect review filter's first line (GOD-30, the pane design pass, step 11): one sentence saying what
/// the list is and that a tick never makes a rule pass, over the list, in the review blue's words (never a status of its
/// own: nothing passes or fails by it).</summary>
/// <param name="Stale">The results are out of date: the line drawn muted, as every line then.</param>
public sealed record ReviewIntroEntry(bool Stale = false) : ListEntry
{
    /// <summary>"The code leaves these to you to review. Read its words, decide, then tick Reviewed. Reviewed never makes a
    /// rule pass." The tick's own word (<see cref="HandChecks.TickWords"/>) said, so the sentence names what is on screen.</summary>
    public static readonly string Words =
        $"The code leaves these to you to review. Read its words, decide, then tick {HandChecks.TickWords}. "
        + $"{HandChecks.TickWords} never makes a rule pass.";
}
