namespace Gordium.Revit.Reading;

/// <summary>
/// The topics card shown while a check runs, and the phase or topics picked on it (Ben's decisions 2 and 3 of
/// 2026-12-06), kept apart from what the pane draws so its rules are tested without Revit. A project is known by its
/// key: its document's key (DocKeys), else its title.
/// <list type="bullet">
/// <item>The card shows only on the form of the project being checked. That project is the document the check runs on,
/// told when the check begins (<see cref="Began"/>), never the form that happens to be on screen: Check project runs on
/// Revit's active document, which can be another project than the one the pane shows (review round 3).</item>
/// <item>A pick is that project's only: its results open on it, another project's never do.</item>
/// <item>Never over a zoning-only answer (its Zoning is forced: decision 1), and only when the answer has topics.</item>
/// <item>Forgotten when the check is cancelled or fails (<see cref="Forget"/>): nothing applies it later.</item>
/// </list>
/// </summary>
public sealed class CheckPreview
{
    /// <summary>The project being checked, or null when no check runs.</summary>
    public string? Checking { get; private set; }

    /// <summary>The project a pick waits for, or null when none waits.</summary>
    public string? PickedFor { get; private set; }

    /// <summary>The phase and topics picked, or null.</summary>
    public CheckSetChoice? Picked { get; private set; }

    /// <summary>A check of <paramref name="project"/> began (null: not known, so no card shows anywhere).</summary>
    public void Began(string? project) => Checking = project;

    /// <summary>The check ended (its answer shown, failed or cancelled): no form shows the card. A pick still waits for
    /// its project's results until they are shown or it is forgotten.</summary>
    public void Ended() => Checking = null;

    /// <summary>Whether the form of <paramref name="shown"/> shows the card: only the project being checked.</summary>
    public bool ShowsOn(string? shown) => Checking is not null && shown == Checking;

    /// <summary>The pick to draw pressed on <paramref name="shown"/>'s card, or null (none, or made for another project).</summary>
    public CheckSetChoice? PickOn(string? shown) => ShowsOn(shown) && PickedFor == Checking ? Picked : null;

    /// <summary>A phase or topic picked on the card: kept for the project being checked, whose key is given back (null
    /// when no check runs: nothing kept).</summary>
    public string? Pick(CheckSetChoice choice)
    {
        ArgumentNullException.ThrowIfNull(choice);
        if (Checking is null)
            return null;
        Picked = choice;
        PickedFor = Checking;
        return PickedFor;
    }

    /// <summary>Whether a pick waits for <paramref name="project"/>'s results.</summary>
    public bool WaitsFor(string project) => Picked is not null && PickedFor == project;

    /// <summary>What <paramref name="project"/>'s results open on: the pick made for it, or null (made for another
    /// project, none, an answer without topics, or a zoning-only answer, whose Zoning is forced).</summary>
    public CheckSetChoice? OpensOn(string project, bool hasTopics, bool zoningOnly) =>
        WaitsFor(project) && hasTopics && !zoningOnly ? Picked : null;

    /// <summary>The pick forgotten (the check cancelled or failed, or its results shown).</summary>
    public void Forget()
    {
        Picked = null;
        PickedFor = null;
    }
}
