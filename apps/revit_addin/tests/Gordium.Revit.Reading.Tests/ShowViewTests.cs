using Xunit;
using static Gordium.Revit.Reading.ShowView;

namespace Gordium.Revit.Reading.Tests;

/// <summary>GOD-21 walkthrough (2026-12-19, 50_show): "Show in model" from a Level 1 plan on a Level 3 door made Revit ask
/// "There is no open view that shows any of the highlighted elements… Continue?" and search for about 7 s. A view that
/// shows the element is opened first: its level's floor plan, else a 3D view (ShowView, ResultsPane.OpenViewShowing).</summary>
public sealed class ShowViewTests
{
    private static readonly ViewCandidate[] Views =
    [
        new(1, ViewKind.FloorPlan, 10, "Level 1"),
        new(3, ViewKind.FloorPlan, 30, "Level 3"),
        new(4, ViewKind.FloorPlan, 30, "Level 3 - furniture"),
        new(5, ViewKind.ThreeD, null, "Camera", Perspective: true),
        new(6, ViewKind.ThreeD, null, "Axo"),
        new(7, ViewKind.ThreeD, null, Default3D),
        new(8, ViewKind.Other, null, "Section 1"),
        new(9, ViewKind.FloorPlan, 30, "A Level 3 plan"),
    ];

    [Fact]
    public void The_elements_level_plans_come_first_then_the_3d_views()
    {
        // a door on Level 3: its level's plans (by name), then {3D}, then the other 3D views; never a camera or a section
        Assert.Equal([9L, 3L, 4L, 7L, 6L], Order(Views, 30));
        // no level (a level the model has no plan of, or none at all): a 3D view
        Assert.Equal([7L, 6L], Order(Views, 99));
        Assert.Equal([7L, 6L], Order(Views, null));
        Assert.Empty(Order([new(8, ViewKind.Other, null, "Section 1")], 10));
    }

    [Fact]
    public void The_level_is_the_one_most_elements_are_on()
    {
        Assert.Equal(30L, LevelOf([30, 10, 30, null]));
        Assert.Equal(10L, LevelOf([30, 10]));                // a tie: the lowest id, never the order given
        Assert.Equal(10L, LevelOf([10, 30]));
        Assert.Null(LevelOf([null, null]));
        Assert.Null(LevelOf([]));
    }

    /// <summary>Show opens that view before it selects and zooms (only for Show: a row's selection never moves the view).</summary>
    [Fact]
    public void Show_opens_a_view_that_shows_the_element_before_zooming()
    {
        var pane = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsPane.cs"));
        var open = pane.IndexOf("            OpenViewShowing(uidoc, doc, found);", StringComparison.Ordinal);
        var zoom = pane.IndexOf("            uidoc.ShowElements(found);", StringComparison.Ordinal);
        Assert.True(open > 0 && zoom > open, "OpenViewShowing runs before ShowElements");
        Assert.Contains("foreach (var id in ShowView.Order(Candidates(doc), level))", pane, StringComparison.Ordinal);
        Assert.Contains("uidoc.ActiveView = view;", pane, StringComparison.Ordinal);
    }
}
