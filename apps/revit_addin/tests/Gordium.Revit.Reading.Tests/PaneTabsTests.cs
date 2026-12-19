using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Linear GOD-21 idea 3 (Ben, 2026-12-19): the pane's two tabs, "Project details | Results" (PaneTabs). The
/// Results tab shows the last check held for the project, whatever its state; else a running check's progress, the
/// first-time screen for a project never set up, or "Not checked yet": never a check started.</summary>
public sealed class PaneTabsTests
{
    [Fact]
    public void The_results_tab_shows_the_last_check_before_anything_else()
    {
        Assert.Equal(ResultsTabShows.LastResults, PaneTabs.Decide(heldForProject: true, running: true, neverSetUp: true));
        Assert.Equal(ResultsTabShows.Progress, PaneTabs.Decide(false, running: true, neverSetUp: false));
        Assert.Equal(ResultsTabShows.FirstTime, PaneTabs.Decide(false, false, neverSetUp: true));
        Assert.Equal(ResultsTabShows.NotChecked, PaneTabs.Decide(false, false, neverSetUp: false));
        Assert.Null(PaneTabs.Decide(false, false, neverSetUp: null));          // decided on Revit's thread
    }

    [Fact]
    public void The_tab_selected_follows_what_the_pane_shows_and_says_so()
    {
        Assert.Equal(PaneTab.Details, PaneTabs.Selected(showsSetup: true));
        Assert.Equal(PaneTab.Results, PaneTabs.Selected(showsSetup: false));
        Assert.Equal("Project details", PaneTabs.Words(PaneTab.Details));
        Assert.Equal(SetupPages.Title, PaneTabs.Details);
        Assert.Equal("Results tab, selected", PaneTabs.Name(PaneTab.Results, selected: true));
        Assert.Equal("Project details tab", PaneTabs.Name(PaneTab.Details, selected: false));
        Assert.All(new[] { PaneTab.Details, PaneTab.Results }, t => Assert.Contains("never runs a check", PaneTabs.Tip(t), StringComparison.Ordinal));
    }
}
