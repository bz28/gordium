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
/// <item>Forgotten when the check ends without its results shown: cancelled, failed, or nothing sent (a fact still
/// missing: <see cref="Forget"/>); and whenever a check begins, so no earlier check's pick waits past it (review round
/// 4): nothing applies it later.</item>
/// <item>While it runs, the Setup form's scroll holds the card in the form's place, or, on the Codes tab, the card over
/// the codes (<see cref="Holds"/>).</item>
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

    /// <summary>A check of <paramref name="project"/> began (null: not known, so no card shows anywhere). A pick an
    /// earlier check left (it ended without results: nothing sent) is dropped: only this check's own pick applies.</summary>
    public void Began(string? project)
    {
        Forget();
        Checking = project;
    }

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

    /// <summary>The pick forgotten: the check cancelled or failed, it sent nothing, its results shown, or a new check begun.</summary>
    public void Forget()
    {
        Picked = null;
        PickedFor = null;
    }

    /// <summary>What the Setup form's scroll holds: <paramref name="running"/>, whether a check runs;
    /// <paramref name="card"/>, whether this form has the topics card (<see cref="ShowsOn"/>, a catalog to draw);
    /// <paramref name="codesTab"/>, whether the form is on its Codes tab (where Save leaves it: GOD-6). No check: the
    /// form. A check with the card: the card in the form's place, or on the Codes tab the card over the codes, both in
    /// view (decision 3 shows the card after Save, and GOD-6 the codes: review round 4). A check without it (every check
    /// since GOD-7: the pane never draws the card): the form, on whichever tab, to look at while the check runs.</summary>
    public static SetupHolds Holds(bool running, bool card, bool codesTab) =>
        // GOD-7 (Ben, 2026-12-07): the form stays in view while a check runs, on whichever tab, to look at (read only)
        !running || !card ? SetupHolds.Form
        : codesTab ? SetupHolds.CardOverCodes : SetupHolds.Card;
}

/// <summary>What the Setup form's scroll holds (<see cref="CheckPreview.Holds"/>).</summary>
public enum SetupHolds
{
    /// <summary>The form (read only while a check runs).</summary>
    Form,

    /// <summary>Nothing: the progress alone.</summary>
    Hidden,

    /// <summary>The topics card in the form's place.</summary>
    Card,

    /// <summary>The topics card, the form's Codes page under it.</summary>
    CardOverCodes,
}
