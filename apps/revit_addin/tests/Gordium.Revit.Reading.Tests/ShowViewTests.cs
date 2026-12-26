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

    /// <summary>The rooms' Show (GOD-236) opens the active plan when it draws them, else the first plan that does, else the
    /// active plan, else the first: a plan of another phase draws none, so it is passed over while one that draws them is
    /// there (cold review 3 of #719).</summary>
    [Theory]
    [InlineData("active draws", "A", "A,B,C", "A,C", "A")]
    [InlineData("active doesn't, another does", "A", "A,B,C", "C", "C")]
    [InlineData("none draws: the active one kept", "A", "A,B,C", "", "A")]
    [InlineData("no active plan, none draws: the first", "", "B,C", "", "B")]
    [InlineData("no active plan: the first that draws", "", "B,C", "C", "C")]
    [InlineData("no plan at all", "", "", "", "")]
    public void The_rooms_plan_is_the_active_one_when_it_draws_them_else_the_first_that_does(string why, string active, string plans,
                                                                                         string drawing, string picked)
    {
        static List<string> Of(string s) => [.. s.Split(',', StringSplitOptions.RemoveEmptyEntries)];
        var draws = Of(drawing);
        var pick = Pick(active.Length == 0 ? null : active, Of(plans), p => draws.Contains(p));
        Assert.True((pick ?? "") == picked, why);
    }

    /// <summary>The rooms' zoom is said only where the view's corners hold the box asked for (live eval of #719, session
    /// 7: a plan opened in the same call took its own saved zoom, and the line said zoomed).</summary>
    [Theory]
    [InlineData("exactly the box", 0, 0, 20, 10, true)]
    [InlineData("the box fitted to a wide view: one side matches, the other wider", -15, 0, 35, 10, true)]
    [InlineData("rounded a little inside the box", 0.5, 0.5, 19.5, 9.5, true)]
    [InlineData("the plan's own saved zoom: the whole floor", -200, -150, 220, 160, false)]
    [InlineData("moved off the box", 30, 0, 50, 10, false)]
    [InlineData("zoomed in closer than the box", 5, 2, 15, 8, false)]
    [InlineData("not read", double.NaN, 0, 20, 10, false)]
    [InlineData("padded 1.4 times on its tighter side", -14, -2, 34, 12, true)]
    [InlineData("padded 1.6 times on its tighter side: a wider zoom than asked", -16, -3, 36, 13, false)]
    public void The_rooms_zoom_holds_only_where_the_view_shows_the_box(string why, double zx0, double zy0, double zx1, double zy1, bool holds) =>
        Assert.True(ZoomHolds(0, 0, 20, 10, zx0, zy0, zx1, zy1) == holds, why);

    /// <summary>The add-in opens the plan <see cref="Pick{T}"/> chooses.</summary>
    [Fact]
    public void The_rooms_show_opens_the_plan_pick_chooses()
    {
        var pane = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsPane.cs"));
        Assert.Contains("var pick = ShowView.Pick(active, plans, draws);", pane, StringComparison.Ordinal);
        Assert.Contains("uidoc.ActiveView = pick;", pane, StringComparison.Ordinal);
    }

    /// <summary>Show opens that view before it selects and zooms (only for Show: a row's selection never moves the view).</summary>
    [Fact]
    public void Show_opens_a_view_that_shows_the_element_before_zooming()
    {
        var pane = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsPane.cs"));
        var open = pane.IndexOf("            OpenViewShowing(uidoc, doc, found);", StringComparison.Ordinal);
        var zoom = pane.IndexOf("            uidoc.ShowElements(found);", StringComparison.Ordinal);
        Assert.True(open > 0 && zoom > open, "OpenViewShowing runs before ShowElements");
        Assert.Contains("ShowView.FirstOpened(ShowView.Order(Candidates(doc), level), id =>", pane, StringComparison.Ordinal);   // each view tried on its own (#659)
        Assert.Contains("uidoc.ActiveView = view;", pane, StringComparison.Ordinal);
    }
}
