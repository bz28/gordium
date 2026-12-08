using Gordium.Revit.Reading;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The pane's lists move a useful step for each turn of the mouse wheel, over any control, and a Yes / No click
/// in Set up keeps the row clicked under the pointer (both reported 2026-11-29). The WPF views are driven, with the
/// wheel and the click, by tools/pane_renders (Interaction.cs: its "wheel:" and "setup click" lines); here, the step's
/// arithmetic and that the views use it.</summary>
public sealed class PaneScrollTests
{
    private static readonly string Src = Path.Combine(Env.Repo, "apps", "revit_addin", "src");

    [Theory]
    [InlineData(-120, 3, 800, 120)]      // one notch down at Windows' default 3 lines: 120 px, about five rows (WPF's own: 48)
    [InlineData(120, 3, 800, -120)]      // up
    [InlineData(-240, 3, 800, 240)]      // two notches at once
    [InlineData(-40, 3, 800, 40)]        // a touchpad's small step, in proportion
    [InlineData(-120, 1, 800, 40)]       // one line a notch, as the architect set it
    [InlineData(-120, 0, 800, 40)]       // never nothing
    [InlineData(-120, -1, 800, 760)]     // "one screen at a time": a screen less a line
    [InlineData(-120, -1, 30, 40)]       // a tiny list: never less than a line
    [InlineData(0, 3, 800, 0)]
    public void One_turn_of_the_wheel_moves_the_lines_Windows_says_at_a_rows_height(int delta, int lines, double viewport, double pixels) =>
        Assert.Equal(pixels, PaneScroll.WheelPixels(delta, lines, viewport), 6);

    [Theory]
    [InlineData(98, 46, 1159, 3000, 1107)]    // a 52 px banner above taken away: the view moves up 52 px with it
    [InlineData(98, 150, 1000, 3000, 1052)]   // a row added above: down by as much
    [InlineData(98, 98, 1000, 3000, 1000)]    // nothing moved: nothing moves
    [InlineData(98, 40, 30, 3000, 0)]         // never above the content's top
    [InlineData(98, 160, 2990, 3000, 3000)]   // never past its end
    [InlineData(98, 160, 0, -5, 0)]           // content shorter than the view
    public void A_control_made_again_is_put_back_where_it_was_on_screen(double wasTop, double nowTop, double offset, double scrollable,
                                                                        double expected) =>
        Assert.Equal(expected, PaneScroll.KeepAt(wasTop, nowTop, offset, scrollable), 6);

    [Theory]
    [InlineData(100, 30, 500, true)]
    [InlineData(-5, 30, 500, true)]       // half cut off at the top: still showing (review round 2)
    [InlineData(-30, 30, 500, false)]     // just above
    [InlineData(-200, 30, 500, false)]    // scrolled away
    [InlineData(499, 30, 500, true)]      // a pixel showing at the bottom, as at the top
    [InlineData(500, 30, 500, false)]     // just below
    public void A_control_counts_as_on_screen_when_any_part_of_it_shows(double top, double height, double viewport, bool shows) =>
        Assert.Equal(shows, PaneScroll.OnScreen(top, height, viewport));

    [Fact]
    public void The_results_list_the_first_screen_and_Setup_scroll_by_it_and_Setup_keeps_the_row_clicked()
    {
        var view = File.ReadAllText(Path.Combine(Src, "Gordium.Revit.Addin", "ResultsView.cs")).Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Contains("_list.PreviewMouseWheel += (_, e) => Wheel(Find<C.ScrollViewer>(_list), e);", view, StringComparison.Ordinal);
        Assert.Contains("_missingScroll.PreviewMouseWheel += (_, e) => Wheel(_missingScroll, e);", view, StringComparison.Ordinal);
        Assert.Contains("setupScroll.PreviewMouseWheel += (_, e) => Wheel(setupScroll, e);", view, StringComparison.Ordinal);
        Assert.Contains("PaneScroll.WheelPixels(e.Delta, W.SystemParameters.WheelScrollLines, scroll.ViewportHeight)", view, StringComparison.Ordinal);
        // an open dropdown keeps its wheel
        Assert.Contains("I.Mouse.Captured is C.ComboBox { IsDropDownOpen: true }", view, StringComparison.Ordinal);
        // the form made again keeps the control just used where it was, and gives it the keyboard back
        var redraw = view[view.IndexOf("internal void RedrawSetup(", StringComparison.Ordinal)..];
        redraw = redraw[..redraw.IndexOf("\n    }\n", StringComparison.Ordinal)];
        Assert.Contains("var anchor = SetupAnchor(_setup, _setupScroll);", redraw, StringComparison.Ordinal);
        Assert.Contains("KeepAnchor(_setup, _setupScroll, a, _setupPad);", redraw, StringComparison.Ordinal);
        Assert.True(redraw.IndexOf("SetupAnchor(", StringComparison.Ordinal) < redraw.IndexOf("new SetupView(", StringComparison.Ordinal),
                    "the control is found in the form before it is made again");
        // put back by Keep (KeepAt's arithmetic pinned above, a gap's in EuropaSetupTests); a box gets its cursor back;
        // only a control on screen anchors
        Assert.Contains("PaneScroll.Keep(anchor.Top, same.TranslatePoint(new W.Point(0, 0), scroll).Y, scroll.VerticalOffset, scroll.ExtentHeight - scroll.ViewportHeight, pad, form.BottomGap)",
                        view, StringComparison.Ordinal);
        Assert.Contains("box.Select(start, Math.Min(anchor.SelectionLength, box.Text.Length - start));", view, StringComparison.Ordinal);
        Assert.Contains("if (!PaneScroll.OnScreen(top, c.ActualHeight, scroll.ViewportHeight))", view, StringComparison.Ordinal);
        // the kept offset again after the keyboard is given back (focus brings a control partly out of view into it)
        var keep = view[view.IndexOf("internal static double KeepAnchor(", StringComparison.Ordinal)..];
        keep = keep[..keep.IndexOf("\n    }\n", StringComparison.Ordinal)];
        Assert.True(keep.LastIndexOf("scroll.ScrollToVerticalOffset(to);", StringComparison.Ordinal) > keep.IndexOf("same.Focus();", StringComparison.Ordinal),
                    "the kept offset is put back after the focus");
    }

    /// <summary>The pane renders' "groups: the box stays where it was" (280 → 294 px) once #456 met the calm pane: with
    /// the view scrolled to the form's end, the suggestion under the occupancy groups' box went away when a group was
    /// ticked, the view couldn't stay scrolled where it was, and every row moved down. A spacer under the form holds
    /// them, as the gap at the top does; given back as the content below grows, dropped on a wheel turn.</summary>
    [Fact]
    public void Rows_gone_below_with_the_view_at_the_end_are_held_by_a_spacer_under_the_form()
    {
        // the box at 280, scrolled to the end (500 of 500); 46 px under it gone: the content scrolls to 454 only
        Assert.Equal((500.0, 0.0, 46.0), PaneScroll.Keep(280, 280, 500, 454, 0, 0));
        // the keep without a spacer clamps there: the rows move (the render's 14 px, here 46)
        Assert.Equal(454.0, PaneScroll.Keep(280, 280, 500, 454, 0).Offset);
        // the render's own case: scrolled 14 to the end, the content 32 shorter than the view once 46 went: 46 held
        Assert.Equal((14.0, 0.0, 46.0), PaneScroll.Keep(280, 280, 14, -32, 0, 0));
        // the content below grows again by 30 (scrollable 530 with the 46 still in it): the spacer gives back 30
        Assert.Equal((500.0, 0.0, 16.0), PaneScroll.Keep(280, 280, 500, 530, 0, 46));
        // nothing gone below: no spacer, as before
        Assert.Equal((300.0, 0.0, 0.0), PaneScroll.Keep(280, 280, 300, 500, 0, 0));
        // more gone above than scrolled: the gap at the top, no spacer needed
        Assert.Equal((0.0, 20.0, 0.0), PaneScroll.Keep(300, 280, 0, 100, 0, 10));
        // kept from redraw to redraw, dropped on a wheel turn or the pointer leaving with the gap at the top (ReleaseGap)
        var view = File.ReadAllText(Path.Combine(Src, "Gordium.Revit.Addin", "ResultsView.cs")).Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Contains("_setup.BottomGap = _setupBelow;", view, StringComparison.Ordinal);
        Assert.Contains("_setupBelow = _setup.BottomGap;", view, StringComparison.Ordinal);
        var release = view[view.IndexOf("internal void ReleaseGap()", StringComparison.Ordinal)..];
        release = release[..release.IndexOf("\n    }\n", StringComparison.Ordinal)];
        Assert.Contains("_setup.BottomGap = 0;", release, StringComparison.Ordinal);
        Assert.Contains("_setupPad <= 0 && _setupBelow <= 0", release, StringComparison.Ordinal);
    }
}
