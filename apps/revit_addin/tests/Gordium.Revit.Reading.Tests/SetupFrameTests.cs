using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>GOD-21 part 1: the step frame and the summary as drawn (SetupFrame, SetupView), each value's source said in a
/// chip (SetupSources, SetupDraft.SourceOf), and the address's hover text with no example address. Expected words typed
/// from the design, never from the code under test.</summary>
public sealed class SetupFrameTests
{
    private static string Src(string file) =>
        File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", file)).Replace("\r\n", "\n", StringComparison.Ordinal);

    private static AddressFinding Found(string? zone = "R-3a", string? corner = "no", string? place = "ithaca", bool sure = true,
                                        Dictionary<string, string>? sources = null) =>
        new("found", "", "408 Franklin St", zone, "1.-2-3", 5000, corner, [], [], "2026-12-19",
            sources ?? new Dictionary<string, string> { ["zone"] = "City of Ithaca zoning map, used live", ["corner_lot"] = "City of Ithaca zoning map, used live" })
        {
            Place = place,
            Statuses = new Dictionary<string, string>
            {
                ["address"] = "suggested", ["lot"] = "suggested", ["zone"] = sure ? "suggested" : "needs_review", ["corner_lot"] = sure ? "suggested" : "ask",
            },
        };

    // ---- the address's hover text: no example address -----------------------------------------------------------------

    [Fact]
    public void The_address_hover_names_no_example_address()
    {
        var words = Marks.Address.Description;
        Assert.DoesNotContain("106 Ithaca Rd", words, StringComparison.Ordinal);
        Assert.DoesNotContain("Linwood", words, StringComparison.Ordinal);
        Assert.DoesNotContain("Buffalo", words, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"\d+ [A-Z][a-z]+ (Rd|Ave|St|Road|Street|Avenue)\b", words);    // no street number at all
        // what it still says: what to write and why
        Assert.Contains("town, state and ZIP code", words, StringComparison.Ordinal);
        Assert.Contains("decides which codes apply", words, StringComparison.Ordinal);
    }

    // ---- sources --------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_value_keeps_its_source_only_while_it_is_the_value_from_there()
    {
        var d = new SetupDraft();
        d.Choose(Marks.Zone, "R-3a", "From City of Ithaca zoning map, used live");
        Assert.Equal("From City of Ithaca zoning map, used live", d.SourceOf(Marks.Zone));
        d.Choose(Marks.Zone, "R-1b");                                   // chosen by hand since: none
        Assert.Null(d.SourceOf(Marks.Zone));
        d.Choose(Marks.Zone, "R-3a");                                   // the map's value typed by hand: the architect's, no chip
        Assert.Null(d.SourceOf(Marks.Zone));
        d.Choose(Marks.Zone, "R-3a", "From City of Ithaca zoning map, used live");
        d.Choose(Marks.Zone, "R-3a");                                   // a box's Enter over the same value: still the map's
        Assert.Equal("From City of Ithaca zoning map, used live", d.SourceOf(Marks.Zone));
        d.Forget(Marks.Zone);
        Assert.Null(d.SourceOf(Marks.Zone));
        d.Choose(Marks.CornerLot, "No", SetupSources.Model);
        d.Clear();
        Assert.Null(d.SourceOf(Marks.CornerLot));
        Assert.Null(new SetupDraft().SourceOf(Marks.Use));              // typed or nothing: none
    }

    [Fact]
    public void An_accepted_suggestion_says_where_it_came_from()
    {
        var d = new SetupDraft();
        FactSuggestions.Accept(d, [
            new FactSuggestion(Marks.OccupancyGroups, "R-2", "R-2", "BCNYS 310.3") { Source = SetupSources.Use },
            new FactSuggestion(Marks.StoriesAboveGradePlane, "3", "3", "levels") { Source = SetupSources.Levels },
        ]);
        Assert.Equal("From the use", d.SourceOf(Marks.OccupancyGroups));
        Assert.Equal("From the model's levels", d.SourceOf(Marks.StoriesAboveGradePlane));
        Assert.Equal("Suggested by Gordium", new FactSuggestion(Marks.Use, "x", "x", "y").Source);
    }

    [Fact]
    public void The_found_line_says_only_what_the_lookup_stands_by()
    {
        Assert.Equal("City of Ithaca · district R-3a · not a corner lot", SetupSources.FoundLine(Found(), "City of Ithaca"));
        Assert.Equal("district R-1b · a corner lot", SetupSources.FoundLine(Found(zone: "R-1b", corner: "yes"), null));
        // no place found by the parcel map: never named from the worker's guess
        Assert.Equal("district R-3a · not a corner lot", SetupSources.FoundLine(Found(place: null), "City of Ithaca"));
        // zoning unticked: no district said (none is offered)
        Assert.Equal("City of Ithaca · not a corner lot", SetupSources.FoundLine(Found(), "City of Ithaca", zoning: false));
        // the lot doubted, the address not: the place is still taken, so said
        var lotDoubted = Found() with { Statuses = new Dictionary<string, string> { ["address"] = "suggested", ["lot"] = "needs_review", ["corner_lot"] = "suggested" } };
        Assert.Equal("City of Ithaca", SetupSources.FoundLine(lotDoubted, "City of Ithaca"));
        // the address doubted: the place it was found in isn't said
        var doubted = Found() with { Statuses = new Dictionary<string, string> { ["address"] = "needs_review", ["zone"] = "suggested", ["corner_lot"] = "suggested" } };
        Assert.Equal("district R-3a · not a corner lot", SetupSources.FoundLine(doubted, "City of Ithaca"));
        // doubted facts are left to the lines that say the doubt
        Assert.Null(SetupSources.FoundLine(Found(place: null, sure: false), null));
        Assert.Null(SetupSources.FoundLine(AddressFinding.Failed("no"), "City of Ithaca"));
    }

    [Fact]
    public void The_found_chip_names_its_source()
    {
        Assert.Equal("From City of Ithaca zoning map, used live", SetupSources.FoundChip(Found()));
        var two = Found(sources: new Dictionary<string, string> { ["zone"] = "City of Ithaca zoning map", ["address"] = "Tompkins County parcel map", ["lot"] = "Tompkins County tax map" });
        Assert.Equal("From 2 maps", SetupSources.FoundChip(two, "City of Ithaca"));   // the lot's map says nothing on the line
        // only what the line says: no place named, the parcel map not counted; zoning unticked, nor the zoning map
        Assert.Equal("From City of Ithaca zoning map", SetupSources.FoundChip(two, null));
        Assert.Equal("From Tompkins County parcel map", SetupSources.FoundChip(two, "City of Ithaca", zoning: false));
        Assert.Equal("From the address lookup", SetupSources.FoundChip(Found(sources: [])));
        Assert.Equal("From City of Ithaca zoning map", SetupSources.Found(two, Marks.Zone));
        Assert.Equal("From the address lookup", SetupSources.Found(two, Marks.CornerLot));   // its map not named
    }

    // ---- the frame, as drawn ------------------------------------------------------------------------------------------

    [Fact]
    public void The_form_draws_one_frame_over_every_step_and_the_summary_on_its_own()
    {
        var view = Src("SetupView.cs");
        Assert.DoesNotContain("ToggleButton", view, StringComparison.Ordinal);                  // the tabs are gone
        Assert.Contains("Page = SetupPages.Of(open);", view, StringComparison.Ordinal);
        Assert.Contains("SetupFrame.Head(Page, _steps[Page], p => _do.Page(p, FromSummary))", view, StringComparison.Ordinal);
        Assert.Contains("SetupFrame.Summary(SetupPages.Steps.Select(p => (p, _steps[p])).ToList(), p => _do.Page(p, true))", view, StringComparison.Ordinal);
        // Back / Continue from the flow's own rules; Continue on the code books confirms them
        Assert.Contains("SetupPages.Back(Page, FromSummary)", view, StringComparison.Ordinal);
        Assert.Contains("SetupPages.Next(Page, FromSummary)", view, StringComparison.Ordinal);
        Assert.Contains("_do.ConfirmBooks(next, false);", view, StringComparison.Ordinal);
        // Save and check on the last step and the summary only; never while the books are to be confirmed again
        Assert.Contains("private bool SaveShown => Page is SetupPage.MoreFacts or SetupPage.Summary;", view, StringComparison.Ordinal);
        Assert.Contains("var start = SetupSteps.CanStart(_screen, _draft) && !confirm;", view, StringComparison.Ordinal);
        Assert.Contains("SetupSummary.BooksNeedConfirm(_screen, _draft, _controls.Open)", view, StringComparison.Ordinal);
        // Check zoning only on step 1 only
        Assert.Contains("Page == SetupPage.Project && SetupSteps.ZoningOnly(_screen, _draft)", view, StringComparison.Ordinal);
        // the bar stays usable while a check runs (it is the head, kept enabled by ReadOnly)
        Assert.Contains("if (!ReferenceEquals(child, _tabs))", view, StringComparison.Ordinal);
    }

    [Fact]
    public void The_summary_highlights_only_a_step_to_confirm()
    {
        var frame = Src("SetupFrame.cs");
        Assert.Contains("var confirm = step.NeedsConfirm;", frame, StringComparison.Ordinal);
        Assert.Contains("Tag = confirm ? ConfirmRowTag : SummaryRowTag", frame, StringComparison.Ordinal);
        Assert.Contains("PanelTokens.MarkedFill", frame, StringComparison.Ordinal);             // the marked colour: status colours are for results
        Assert.DoesNotContain("StatusReview", frame, StringComparison.Ordinal);
        Assert.DoesNotContain("StatusPass", frame, StringComparison.Ordinal);
        Assert.DoesNotContain("StatusFail", frame, StringComparison.Ordinal);
        Assert.Contains("SetupSummary.ConfirmWords", frame, StringComparison.Ordinal);
        // the bar's parts: the marked colour up to the screen shown, each a button to its screen
        Assert.Contains("(int)step <= (int)page ? PanelTokens.Marked : PanelTokens.Line", frame, StringComparison.Ordinal);
    }

    [Fact]
    public void The_flow_opens_on_the_summary_for_a_project_set_up_and_confirms_books_on_continue()
    {
        var flow = Src("SetupFlow.cs");
        Assert.Contains("SetupPages.Show(Open, SetupPages.Opening(screen, notice));", flow, StringComparison.Ordinal);
        Assert.Contains("Open.Add(SetupSummary.ConfirmedKey(Screen(), Draft));", flow, StringComparison.Ordinal);
        // a value found by the lookup, or taken from the model, keeps its source
        Assert.Contains("Draft.Choose(mark, value, SetupSources.Found(done.Finding, mark));", flow, StringComparison.Ordinal);
        Assert.Contains("Draft.Choose(mark, value, SetupSources.Model);", flow, StringComparison.Ordinal);
        var pane = Src("ResultsView.cs");
        Assert.Contains("_setup.Page == SetupPages.Of(open)", pane, StringComparison.Ordinal);   // same screen: kept where it was
        // another screen never takes the step before's scroll (review round 1 of part 1): it opens where it was itself
        // left, else at its top (GOD-58, SetupPageScroll)
        Assert.Contains("offset = _pageScroll.Open(SetupPageScroll.Key(_setup.Page, _setup.ListKey));", pane, StringComparison.Ordinal);
        Assert.Contains("anchor = null;", pane, StringComparison.Ordinal);
        // the summary stays usable while a check runs (a row only opens its screen: GOD-57)
        Assert.Contains("Children.Add(_tabs = SetupFrame.Summary(", Src("SetupView.cs"), StringComparison.Ordinal);
        // waiting only for the books, the footer says so
        Assert.Contains("confirm && SetupSteps.CanStart(_screen, _draft) ? PaneWords.ConfirmBooksWhy", Src("SetupView.cs"), StringComparison.Ordinal);
    }

    // ---- Ben's walkthrough of screen 1, 2026-12-19 ----------------------------------------------------------------------

    /// <summary>The five changes Ben approved in his live Revit walkthrough: the sprinklers and the work as two labelled
    /// rows (the work New | Existing, nothing pressed until clicked), Continue greyed while the address is missing, the
    /// stories box as wide as a number field, a suggestion's source chip before Accept, and the group ticks' words at the
    /// left in regular type as a dropdown's are. Pinned in the source here and measured in the pane renders (02j, 02 no
    /// address).</summary>
    [Fact]
    public void Screen_1_as_Ben_approved_it_in_his_walkthrough()
    {
        Assert.Equal("Sprinklers", SetupSteps.SprinklersLabel);
        Assert.Equal("New or existing work", SetupSteps.ProjectWorkLabel);
        var step = Src("ProjectStep.cs");
        Assert.Contains("step.Second is null ? step.Title : SetupSteps.SprinklersLabel", step, StringComparison.Ordinal);
        Assert.Contains("Words(SetupSteps.ProjectWorkLabel, Body, semibold: true", step, StringComparison.Ordinal);
        var controls = Src("SetupControls.cs");
        Assert.Contains("case FieldKind.Choice when f.Mark == Marks.ProjectWork:", controls, StringComparison.Ordinal);
        Assert.Contains("Label = SetupSteps.ProjectWorkShort(c.Value) ?? c.Label", controls, StringComparison.Ordinal);
        Assert.Contains("MinWidth = number ? 90 : 0", controls, StringComparison.Ordinal);
        Assert.Contains("box1.MinWidth = 0;", controls, StringComparison.Ordinal);       // More facts' boxes keep their 70 px
        Assert.Contains("SetupFrame.Chip(g.Source)", controls, StringComparison.Ordinal);
        Assert.DoesNotContain("W.FontStyles.Italic", controls, StringComparison.Ordinal);
        // the groups' words at the box's left, the chevron at its right: now the dropdowns' own look (GOD-55, menu.box)
        Assert.Contains("box.SetResourceReference(W.FrameworkElement.StyleProperty, MenuBoxStyle);", controls, StringComparison.Ordinal);
        Assert.Contains("HorizontalContentAlignment = W.HorizontalAlignment.Left", controls, StringComparison.Ordinal);
        Assert.DoesNotContain("box.SizeChanged", controls, StringComparison.Ordinal);       // the box's own width never shrinks
        Assert.Contains("_continue.IsEnabled = Page == SetupPage.Project ? waits is null : !SetupSteps.AddressMissing(live)", Src("SetupView.cs"), StringComparison.Ordinal);
        // each button writes the mark's own word, named short on the button
        Assert.Equal(["New building", "Existing building work"], ProjectWorkWords.Table.Words);
        Assert.Equal(["New", "Existing"], ProjectWorkWords.Table.Words.Select(SetupSteps.ProjectWorkShort));
        Assert.Null(SetupSteps.ProjectWorkShort("new"));
    }
}
