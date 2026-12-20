namespace Gordium.Revit.Reading;

// The two tabs always at the top of the Gordium pane, "Project details | Results" (Linear GOD-21, idea 3, Ben
// 2026-12-19). Switching tabs never runs anything: Project details opens the setup flow where the architect left it, and
// Results shows the last check as the pane holds it (greyed with Check again once the model changed, as ever), or what
// stands in for one. Revit-free: decided and tested here; the add-in draws the tabs and does what they say.

/// <summary>A tab of the pane.</summary>
public enum PaneTab
{
    /// <summary>The setup flow (Project details).</summary>
    Details,

    /// <summary>The last check's results, or what stands in for them.</summary>
    Results,
}

/// <summary>What the Results tab shows.</summary>
public enum ResultsTabShows
{
    /// <summary>The last check of this project, as the pane holds it (stale ones greyed, with Check again).</summary>
    LastResults,

    /// <summary>A check is running and none is held: its progress.</summary>
    Progress,

    /// <summary>The project was never set up: the first-time screen (#538), "Fill in project details".</summary>
    FirstTime,

    /// <summary>Set up, never checked: "Not checked yet" with a Check button.</summary>
    NotChecked,
}

public static class PaneTabs
{
    /// <summary>The first tab's words: the setup flow's own name (SetupPages.Title).</summary>
    public const string Details = SetupPages.Title;

    /// <summary>The second tab's words.</summary>
    public const string Results = "Results";

    /// <summary>A tab's words.</summary>
    public static string Words(PaneTab tab) => tab == PaneTab.Details ? Details : Results;

    /// <summary>A tab's name to a screen reader ("Project details tab, selected").</summary>
    public static string Name(PaneTab tab, bool selected) => $"{Words(tab)} tab{(selected ? ", selected" : "")}";

    /// <summary>A tab's tooltip: what a click does, and that it never runs a check.</summary>
    public static string Tip(PaneTab tab) => tab == PaneTab.Details
        ? "The project's details, where you left them. Switching tabs never runs a check."
        : "The last check's results. Switching tabs never runs a check.";

    /// <summary>The tab selected for what the pane shows: Project details while the setup flow is on screen, else
    /// Results (the results, the first-time screen, a check's progress or failure, the welcome).</summary>
    public static PaneTab Selected(bool showsSetup) => showsSetup ? PaneTab.Details : PaneTab.Results;

    /// <summary>What the Results tab shows: the last check held for this project, whatever its state (a stale one is
    /// shown stale, never as current); else a check's progress while one runs; else the first-time screen for a project
    /// never set up (SetupGate.ShowBeforeRead, as Check decides it), or "Not checked yet". Never a check started.</summary>
    /// <param name="heldForProject">The pane holds a check's results for the project shown.</param>
    /// <param name="running">A check is running.</param>
    /// <param name="neverSetUp">The project was never set up (null: not known yet: decided on Revit's thread).</param>
    public static ResultsTabShows? Decide(bool heldForProject, bool running, bool? neverSetUp) =>
        heldForProject ? ResultsTabShows.LastResults
        : running ? ResultsTabShows.Progress
        : neverSetUp switch
        {
            true => ResultsTabShows.FirstTime,
            false => ResultsTabShows.NotChecked,
            null => null,
        };

    /// <summary>The Results tab's card for a project set up and never checked.</summary>
    public const string NotCheckedWords = "No results to show for this project yet. Check reads the model and checks it against the project's details as saved.";

    /// <summary>The card's one button.</summary>
    public const string CheckButton = "Check";
}
