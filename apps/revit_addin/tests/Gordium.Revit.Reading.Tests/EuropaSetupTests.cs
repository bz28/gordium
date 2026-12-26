using System.Text.Json;
using System.Text.Json.Nodes;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The four things a live Revit recording on Europa (a restaurant: Groups A-2, F-1 and S-2 on its permit set;
/// 2026-12-02) showed in Setup and the pane: (1) the occupancy group took one group, so a mixed building couldn't be
/// stated; now each group is ticked and the mark holds the list, never read as one group; (2) "Select 23" left the Setup
/// form behind Properties' tab; (3) the form moved under the pointer after a dropdown choice; (4) the pane said "1,837
/// results" while the check log said "822 to review", two counts of different things said as if of one. Each test fails
/// when its change is taken out.</summary>
public sealed class EuropaSetupTests
{
    private static readonly string Addin = Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin");

    private static string Read(string file) =>
        File.ReadAllText(Path.Combine(Addin, file)).Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>A method's text: its signature to its closing brace at four spaces (or a lambda body's "});").</summary>
    private static string Method(string text, string signature)
    {
        var at = text.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(at >= 0, signature);
        var body = text[at..];
        var ends = new[] { body.IndexOf("\n    }\n", StringComparison.Ordinal), body.IndexOf("\n    });\n", StringComparison.Ordinal) }
            .Where(i => i >= 0).ToList();
        Assert.NotEmpty(ends);
        return body[..ends.Min()];
    }

    private static readonly PlaceOptions Options = new(
        ["R-1b", "CBD-60"],
        [("multiple_family", "Multiple family dwelling"), ("restaurant", "Restaurant")],
        new Dictionary<string, IReadOnlyList<UseChoice>>())
    {
        BuildingCodeUses = ["multiple_family", "restaurant"],
    };

    private static RevitModel Model(string? groups) => new()
    {
        Document = "europa.rvt",
        ProjectMarks = groups is null ? new Dictionary<Guid, MarkValue>() : new Dictionary<Guid, MarkValue> { [Marks.OccupancyGroups.Guid] = new(true, Text: groups) },
    };

    private static SetupField Groups(string? held, SetupDraft? draft = null) =>
        SetupScreen.Build(Model(held), [], Options, draft).Fields.Single(f => f.Mark == Marks.OccupancyGroups);

    private static SetupDraft Ticked(string text)
    {
        var d = new SetupDraft();
        d.Choose(Marks.OccupancyGroups, text);
        return d;
    }

    // ---- 1: the occupancy groups, a list ----------------------------------------------------------------------------

    /// <summary>The mark's text and the list round-trip: each group once, in the book's order, in any case; none is "",
    /// never a default group; a word that isn't a group is never read (nothing sent).</summary>
    [Fact]
    public void The_groups_round_trip_as_a_list_in_the_book_s_order()
    {
        Assert.Equal(["A-2", "F-1", "S-2"], OccupancyGroupWords.Parse("s-2, A-2 ,F-1, a-2"));
        Assert.Equal("A-2, F-1, S-2", OccupancyGroupWords.Join(["S-2", "a-2", "F-1", "A-2"]));
        Assert.Equal("A-2, F-1, S-2", OccupancyGroupWords.Join(OccupancyGroupWords.Parse("A-2, F-1, S-2")!));
        Assert.Equal(["R-2"], OccupancyGroupWords.Parse("R-2"));                     // a single-group mark still reads
        Assert.Equal("R-2", OccupancyGroupWords.Join(OccupancyGroupWords.Parse("r-2,")!));
        Assert.Equal("", OccupancyGroupWords.Join([]));                               // none ticked: not stated
        Assert.Equal("", OccupancyGroupWords.Join(["office"]));                       // never written
        Assert.Null(OccupancyGroupWords.Parse(""));
        Assert.Null(OccupancyGroupWords.Parse("A-2, office"));
        Assert.Equal("", OccupancyGroupWords.Normal(null));
        Assert.Equal("", OccupancyGroupWords.Normal("  "));
        Assert.Equal("A-2, S-2", OccupancyGroupWords.Normal("S-2, a-2"));
        Assert.Equal("garage", OccupancyGroupWords.Normal(" garage "));               // unreadable: kept, never blank
        Assert.Equal("A-2, F-1", OccupancyGroupWords.Tick("A-2", "F-1", ticked: true));
        Assert.Equal("F-1", OccupancyGroupWords.Tick("A-2, F-1", "A-2", ticked: false));
        Assert.Equal("", OccupancyGroupWords.Tick("A-2", "A-2", ticked: false));
        Assert.Empty(OccupancyGroupWords.Set("A-2, office"));
    }

    /// <summary>The field ticks several; held as a list, it is set and never read as one of its groups (the dropdown
    /// showed the first match before); one group held reads as that group, as before.</summary>
    [Fact]
    public void A_mixed_building_s_groups_are_one_set_field_never_one_group()
    {
        var mixed = Groups("A-2, F-1, S-2");
        Assert.True(mixed.Many);
        Assert.Equal(FieldKind.Choice, mixed.Kind);
        Assert.Equal(OccupancyGroupWords.Words, mixed.Choices.Select(c => c.Value));  // each group a choice, never the list
        Assert.True(mixed.IsSet);
        Assert.Null(mixed.Problem);
        Assert.Null(mixed.CurrentChoice);                                             // never read as A-2 alone
        Assert.Equal("A-2, F-1, S-2", mixed.CurrentLabel);
        Assert.False(SetupFacts.Reads(Marks.OccupancyGroups, "A-2, F-1, S-2", [new FieldChoice("A-2", "A-2")]));
        Assert.True(SetupFacts.Reads(Marks.OccupancyGroups, "A-2, F-1, S-2", mixed.Choices));
        var one = Groups("R-2");
        Assert.Equal("R-2", one.CurrentChoice?.Value);
        Assert.True(one.IsSet);
        Assert.NotNull(Groups("A-2, restaurant").Problem);
        Assert.False(Groups("A-2, restaurant").IsSet);
    }

    /// <summary>Ticking A-2, F-1 and S-2 writes the one text the checker reads as three groups; the request sends them
    /// as a list of three (the checker's occupancy_group is then "mixed": the Python test pins that side).</summary>
    [Fact]
    public void Three_groups_ticked_are_written_and_sent_as_three()
    {
        var draft = Ticked("S-2, A-2, F-1");
        var field = Groups(null, draft);
        Assert.True(draft.Changes(field));
        Assert.True(SetupSteps.Done(field, draft));
        var (writes, problems) = draft.Writes([field]);
        Assert.Empty(problems);
        Assert.Equal("A-2, F-1, S-2", Assert.Single(writes).Value.Text);
        var read = BuildingFacts.Read(Model(writes[0].Value.Text));
        Assert.Empty(read.Missing);
        Assert.Empty(read.NotRead);
        Assert.Equal("[\"A-2\",\"F-1\",\"S-2\"]", read.Building!["occupancy_groups"]!.ToJsonString());
    }

    /// <summary>Every group unticked is not stated: over groups held it clears the mark (Save writes ""), the step is
    /// not set, and nothing is sent; with nothing held it changes nothing. Never a default group.</summary>
    [Fact]
    public void None_ticked_is_not_stated_never_a_default_group()
    {
        var cleared = Ticked("");
        var held = Groups("R-2", cleared);
        Assert.True(cleared.Changes(held));
        Assert.False(SetupSteps.Done(held, cleared));
        var (writes, problems) = cleared.Writes([held]);
        Assert.Empty(problems);
        Assert.Equal("", Assert.Single(writes).Value.Text);
        Assert.Null(BuildingFacts.Read(Model("")).Building?["occupancy_groups"]);       // blank: nothing sent
        var blank = Groups(null, cleared);
        Assert.False(cleared.Changes(blank));
        Assert.Empty(cleared.Writes([blank]).Writes);
        Assert.False(SetupSteps.Done(blank, cleared));
        Assert.Null(SetupScreen.Build(Model(null), [], Options, Ticked("")).Fields.Single(f => f.Mark == Marks.OccupancyGroups).Current);
    }

    /// <summary>The same groups in another order or case are no change (nothing written, "Save" not counted); a text
    /// that isn't groups is refused, never written; what changed says nothing changed for the same list.</summary>
    [Fact]
    public void Order_and_case_are_normalised_and_a_word_that_isn_t_a_group_is_refused()
    {
        var same = Ticked("s-2, A-2");
        var field = Groups("A-2, S-2", same);
        Assert.False(same.Changes(field));
        Assert.Empty(same.Writes([field]).Writes);
        Assert.True(SetupSteps.Done(field, same));
        var wrong = Ticked("A-2, office");
        var (writes, problems) = wrong.Writes([Groups(null, wrong)]);
        Assert.Empty(writes);
        Assert.Single(problems);
        Assert.Null(PaneWords.FactsChanged([Groups("S-2, A-2")], [Groups("A-2, S-2")]));
    }

    /// <summary>Review round 1: over a mark holding text that isn't groups ("A-2 F-1", no comma), a tick and an untick
    /// (none ticked) change nothing: Save never erases the architect's text, the step stays open and its warning stays
    /// shown (in the form, the More facts fold and the questions card); ticking groups writes over it.</summary>
    [Fact]
    public void None_ticked_over_unreadable_text_keeps_the_text_and_its_warning()
    {
        var untouched = Ticked("");
        var held = Groups("A-2 F-1", untouched);
        Assert.NotNull(held.Problem);
        Assert.False(untouched.Changes(held));
        Assert.Empty(untouched.Writes([held]).Writes);
        Assert.False(SetupSteps.Done(held, untouched));
        var ticked = Ticked("A-2, F-1");
        Assert.True(ticked.Changes(Groups("A-2 F-1", ticked)));
        Assert.Equal("A-2, F-1", Assert.Single(ticked.Writes([Groups("A-2 F-1", ticked)]).Writes).Value.Text);
        // the warning is shown until a choice writes over it
        var view = Env.SetupUi;
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(view, @"if \(f\.Problem is not null && \(chosen is null \|\| !_draft\.Changes\(f\)\)\)").Count);
        Assert.Contains("if (f.Problem is not null && (chosen is null || !answers.Changes(f)))", Read("ResultsList.cs"), StringComparison.Ordinal);
    }

    /// <summary>The control: one tick per group, passed on as the whole list once the list closes, and the same control
    /// on the questions card (never a dropdown of one group for a list of them).</summary>
    [Fact]
    public void The_form_and_the_questions_card_tick_the_groups()
    {
        var view = Env.SetupUi;
        Assert.Contains("case FieldKind.Choice when f.Many:", view, StringComparison.Ordinal);
        Assert.True(view.IndexOf("case FieldKind.Choice when f.Many:", StringComparison.Ordinal) < view.IndexOf("case FieldKind.Choice:", StringComparison.Ordinal),
                    "the groups' case comes before the dropdown's");
        var ticks = Method(view, "internal static C.Grid GroupTicks(");
        Assert.Contains("new ClickTick", ticks, StringComparison.Ordinal);
        Assert.Contains("var now = OccupancyGroupWords.Join(ticked);", ticks, StringComparison.Ordinal);
        Assert.Contains("choose(box, now);", ticks, StringComparison.Ordinal);
        Assert.Contains("NoGroups", ticks, StringComparison.Ordinal);
        var card = Read("ResultsList.cs");
        var many = card.IndexOf("case FieldKind.Choice when f.Many:", StringComparison.Ordinal);
        Assert.True(many >= 0 && many < card.IndexOf("case FieldKind.Choice:", StringComparison.Ordinal), "the questions card ticks the groups too");
        Assert.Contains("SetupControls.GroupTicks(name, f.Choices, shown,", card, StringComparison.Ordinal);
    }

    // ---- 2: Select N keeps the Setup form in view ---------------------------------------------------------------------

    /// <summary>GOD-265 (live sessions 13 to 15): on a model just opened, a Setup selection as the first action was set in
    /// the model but not taken up by Revit's window (no count, no Modify tab) until a click in the view; the results'
    /// Show selected at once. Only a zoom to the elements (ShowElements) got it taken up; a redraw or a zoom to the view's
    /// own corners didn't. Every Setup selection goes through one helper that marks it the pane's own, sets it and, for
    /// an action that shows (Show, "Show in model"), zooms to it, as the results' Show; any pane is shown before it.
    /// "Select N" (a pure select, for Properties) selects without ShowElements; the rooms' Show zooms to what has something
    /// to zoom to (GOD-271), then to its own box.</summary>
    [Fact]
    public void Setup_selects_last_after_any_pane_is_shown_as_the_results_show_does()
    {
        var flow = Read("SetupFlow.cs");
        // one way to select elements: marked the pane's own, then set, then zoomed to when asked; the only other call
        // clears (the rooms' Show with no room left), never marked the pane's own, as before
        Assert.Equal(2, flow.Split("Selection.SetElementIds(").Length - 1);
        Assert.Equal(1, flow.Split("uidoc.Selection.SetElementIds(new List<ElementId>());").Length - 1);
        Assert.Equal(1, flow.Split("uidoc.ShowElements(").Length - 1);          // only in the helper
        Assert.DoesNotContain("RefreshActiveView", flow, StringComparison.Ordinal);   // session 15: a redraw didn't do it
        var last = Method(flow, "private static bool SelectLast(UIDocument uidoc, List<ElementId> ids, bool show, List<ElementId>? zoomTo = null)");
        var own = last.IndexOf("PaneExtras.OwnSelection(ids);", StringComparison.Ordinal);
        var set = last.IndexOf("uidoc.Selection.SetElementIds(ids);", StringComparison.Ordinal);
        var zoomed = System.Text.RegularExpressions.Regex.Match(last, @"\n\s+uidoc\.ShowElements\(zoomTo \?\? ids\);");
        Assert.True(own > 0 && own < set && zoomed.Success && set < zoomed.Index, "marked the pane's own, set, then zoomed to");
        Assert.Contains("if (!show)\n            return true;", last, StringComparison.Ordinal);
        // who shows: Show and "Show in model" zoom; Select N doesn't; the rooms' Show zooms to what has something to zoom to
        Assert.Contains("SelectHere = (uids, done) => Select(uids, say: false, done, show: true),", flow, StringComparison.Ordinal);
        Assert.Contains("private static void Select(IReadOnlyList<string> uids) => Select(uids, say: true, done: null, show: false);", flow, StringComparison.Ordinal);
        var shows = new[] { "ResultsPane.Reveal(ui)", "PropertiesShown(ui)", "ResultsPane.BringToFront(ui)" };
        foreach (var (signature, call) in new[]
                 {
                     ("private static void Zoom(IReadOnlyList<string> uids)", "SelectLast(uidoc, ids, show: true)"),
                     ("private static void Select(IReadOnlyList<string> uids, bool say, Action<int>? done, bool show)", "SelectLast(uidoc, ids, show: show && ids.Count > 0)"),
                     ("private static void ShowRooms(IReadOnlyList<string> uids, Action<RoomsShown> done)", "tags.Select(t => t.Id)], show: zoomTo.Count > 0, zoomTo)"),
                 })
        {
            var body = Method(flow, signature);
            var selected = body.LastIndexOf(call, StringComparison.Ordinal);
            Assert.True(selected > 0, $"{signature} selects through SelectLast");
            Assert.All(shows, show => Assert.DoesNotContain(show, body[selected..], StringComparison.Ordinal));
        }
        // the rooms' Show (GOD-271, live session 17): zoomed to at once, only what has something to zoom to in the plan
        // opened (its tags; a room placed with an area and drawn there: never one of another phase or hidden, which would
        // send Revit searching other views); a room with no outline has nothing; never when no plan opened; then its own
        // box zoom, the view left
        var shown = Method(flow, "private static void ShowRooms(IReadOnlyList<string> uids, Action<RoomsShown> done)");
        var to = shown.IndexOf("List<ElementId> zoomTo = plan is null ? []\n            : [.. tags.Select(t => t.Id), .. here.Where(r => r.Area > 0 && ResultsPane.Shows(doc, plan, r.Id)).Select(r => r.Id)];", StringComparison.Ordinal);
        var roomsSelected = shown.IndexOf("show: zoomTo.Count > 0, zoomTo);", StringComparison.Ordinal);
        Assert.True(to > 0 && to < roomsSelected && roomsSelected < shown.IndexOf("ZoomThenSay(ui, uidoc, plan.Id,", StringComparison.Ordinal),
                    "the rooms' tags and placed rooms zoomed to as they are selected, before their own box zoom");
        // Show: the form in view, the plan opened, then selected and zoomed to; "Show in model": the plan opened first too
        var zoom = Method(flow, "private static void Zoom(IReadOnlyList<string> uids)");
        var reveal = zoom.IndexOf("ResultsPane.Reveal(ui);", StringComparison.Ordinal);
        var plan = zoom.IndexOf("ResultsPane.OpenViewShowing(uidoc, doc, ids);", StringComparison.Ordinal);
        Assert.True(reveal > 0 && reveal < plan && plan < zoom.IndexOf("SelectLast(uidoc, ids, show: true)", StringComparison.Ordinal),
                    "the form in view, the plan opened, then selected and zoomed to");
        var select = Method(flow, "private static void Select(IReadOnlyList<string> uids, bool say, Action<int>? done, bool show)");
        var opens = select.IndexOf("ResultsPane.OpenViewShowing(uidoc, doc, ids);", StringComparison.Ordinal);
        Assert.True(opens > 0 && opens < select.IndexOf("SelectLast(", StringComparison.Ordinal), "Show in model opens the plan before it selects");
        // "Show in model" says it zooms
        var rooms = Read("RoomsStep.cs");
        Assert.DoesNotContain("in Revit\"", rooms, StringComparison.Ordinal);
        Assert.DoesNotContain("in Revit: set them", rooms, StringComparison.Ordinal);
        Assert.Contains("and zooms to them: set it once per type", rooms, StringComparison.Ordinal);
        // no other Setup file selects by itself
        foreach (var file in Directory.GetFiles(Addin, "Setup*.cs").Where(f => !f.EndsWith("SetupFlow.cs", StringComparison.Ordinal)))
            Assert.DoesNotContain("Selection.SetElementIds(", File.ReadAllText(file), StringComparison.Ordinal);
    }

    /// <summary>"Select 23": Properties is opened only when closed, and the Gordium pane is brought back to the front
    /// after, so the form is never left behind Properties' tab; the line says where Properties is.</summary>
    [Fact]
    public void Select_keeps_the_setup_form_in_view()
    {
        var flow = Read("SetupFlow.cs");
        var select = Method(flow, "private static void Select(IReadOnlyList<string> uids, bool say, Action<int>? done, bool show)");
        // Properties shown, then the form brought back: one helper, used by Select and the rooms' Show (GOD-236)
        var properties = Method(flow, "private static bool PropertiesShown(UIApplication ui)");
        Assert.Contains("var opened = PropertiesShown(ui);", select, StringComparison.Ordinal);
        // the rooms Gordium can't read: their own Show, wired, Properties shown with it (cold review 2 of #719)
        Assert.Contains("ShowRoomsHere = ShowRooms,", flow, StringComparison.Ordinal);
        var rooms = Method(flow, "private static void ShowRooms(IReadOnlyList<string> uids, Action<RoomsShown> done)");
        Assert.Contains("var opened = PropertiesShown(ui);", rooms, StringComparison.Ordinal);
        // what it shows (cold review 3 of #719): a plan draws the rooms by phase; the rooms and their tags are selected;
        // the plan is zoomed to them, the margin named
        Assert.Contains("bool Draws(ViewPlan v) => here.Any(r => SamePhase(r, v) != false);", rooms, StringComparison.Ordinal);
        Assert.Contains("ResultsPane.OpenPlanOf(uidoc, doc, on, Draws)", rooms, StringComparison.Ordinal);
        Assert.Contains("SelectLast(uidoc, [.. rooms.Select(r => r.Id), .. tags.Select(t => t.Id)], show: zoomTo.Count > 0, zoomTo);", rooms, StringComparison.Ordinal);
        Assert.Contains("var m = RoomsZoomMargin;", rooms, StringComparison.Ordinal);
        // zoomed is said only once read back from the view on a later idle pass: a plan opened in the same call takes its
        // own saved zoom after Gordium's (live eval of #719, session 7); never claimed where it can't be read
        Assert.Contains("ZoomThenSay(ui, uidoc, plan.Id,", rooms, StringComparison.Ordinal);
        Assert.DoesNotContain("zoomed = true", rooms, StringComparison.Ordinal);
        var zoom = Method(flow, "private static void ZoomThenSay(UIApplication ui, UIDocument uidoc, ElementId planId, XYZ lo, XYZ hi, Action<bool> said)");
        Assert.Contains("ui.Idling += OnIdle;", zoom, StringComparison.Ordinal);
        Assert.Contains("if (pass < ZoomPasses)", zoom, StringComparison.Ordinal);
        Assert.Contains("zoomed = Holds();", zoom, StringComparison.Ordinal);
        Assert.Contains("ShowView.ZoomHolds(box.Min(R), box.Min(U), box.Max(R), box.Max(U), R(c[0]), U(c[0]), R(c[1]), U(c[1]))", zoom, StringComparison.Ordinal);
        Assert.Contains("zoomed = false;", zoom, StringComparison.Ordinal);
        Assert.Contains("catch (Exception)                 // the view or project closed", zoom, StringComparison.Ordinal);   // always taken off
        Assert.Contains("p.DotProduct(right)", zoom, StringComparison.Ordinal);       // in the plan's own axes
        Assert.Contains("if (press == _roomsShown)", rooms, StringComparison.Ordinal);  // only the latest press says its line
        Assert.DoesNotContain("zoomed = true", zoom, StringComparison.Ordinal);
        Assert.True(zoom.IndexOf("ui.Idling -= OnIdle;", StringComparison.Ordinal) is var off && off > 0
                    && zoom.IndexOf("said(z);", StringComparison.Ordinal) > off, "the handler is taken off before the line is said");
        var shown = properties.IndexOf("if (!properties.IsShown())", StringComparison.Ordinal);
        var show = properties.IndexOf("properties.Show();", StringComparison.Ordinal);
        var back = properties.IndexOf("ResultsPane.BringToFront(ui);", StringComparison.Ordinal);
        Assert.True(shown >= 0 && show > shown, "Properties is shown only when it isn't");
        Assert.True(back > show, "the Gordium pane is brought back after Properties");
        Assert.Contains("if (opened)", properties[show..back], StringComparison.Ordinal);
        // Europa's live check (2026-12-07): Properties in a tab of the form's own dock was reported not shown, Show put
        // it in front, and the pane's Show did nothing (Revit shows a pane only when it isn't visible or in a tab), so
        // the form stayed behind Properties. Hidden and shown again, the pane comes back in front.
        var pane = Read("ResultsPane.cs");
        var again = Method(pane, "private static void HideAndShow(UIApplication ui)");
        var hide = again.IndexOf("pane.Hide();", StringComparison.Ordinal);
        Assert.True(hide >= 0 && again.IndexOf("pane.Show();", StringComparison.Ordinal) > hide,
                    "the pane is hidden and shown again, so it comes back as the front tab");
        // the cold review (P3): a Show refused after the Hide is tried once more, never the pane left closed at once
        Assert.True(again.IndexOf("for (var tries = 2; tries > 0; tries--)", StringComparison.Ordinal) is var loop && loop > hide
                    && again.IndexOf("pane.Show();", loop, StringComparison.Ordinal) > loop, "the Show after the Hide is tried twice");
        // always hidden and shown again: the form's visibility can't tell Properties took its place (Europa's live
        // recheck, 2026-12-07: behind Properties' tab it still read as visible, at once, after drawing and once idle,
        // and a skip on it left the form behind Properties)
        Assert.Contains("internal static void BringToFront(UIApplication ui) => HideAndShow(ui);", pane, StringComparison.Ordinal);
        Assert.Contains("SetupSteps.SelectedWords(ids.Count, opened)", select, StringComparison.Ordinal);
        Assert.StartsWith("Selected 23: set them together in Properties", SetupSteps.SelectedWords(23, opened: false), StringComparison.Ordinal);
        Assert.StartsWith("Selected 23 and opened Properties", SetupSteps.SelectedWords(23, opened: true), StringComparison.Ordinal);
        Assert.Contains("Project details stays open here", SetupSteps.SelectedWords(1, opened: false), StringComparison.Ordinal);
    }

    // ---- 3: a choice never moves the rows above it --------------------------------------------------------------------

    /// <summary>A banner taken away above the control at the top of the view: a gap holds the rows where they were
    /// (KeepAt alone could only scroll to 0, and every row moved up under the pointer); a gap from before is given back
    /// first when the content above grows again; the rest as KeepAt.</summary>
    [Theory]
    [InlineData(98, 46, 0, 3000, 0, 0, 52)]          // a 52 px banner gone at the top: a 52 px gap, nothing moves
    [InlineData(98, 46, 20, 3000, 0, 0, 32)]         // scrolled 20: 20 by scrolling, 32 by the gap
    [InlineData(98, 46, 1159, 3000, 0, 1107, 0)]     // scrolled far enough: scrolled, no gap (KeepAt's answer)
    [InlineData(98, 150, 0, 3000, 52, 0, 0)]         // the banner back: the gap given back, nothing scrolled
    [InlineData(98, 160, 0, 3000, 52, 10, 0)]        // more than the gap came back: the gap, then scrolled
    [InlineData(98, 120, 0, 3000, 52, 0, 30)]        // less came back: part of the gap given back
    [InlineData(98, 98, 500, 3000, 10, 490, 0)]      // nothing moved: the gap given back by scrolling up as much
    [InlineData(98, 98, 0, 3000, -5, 0, 0)]          // never a negative gap
    public void A_choice_keeps_every_row_above_it_where_it_was(double wasTop, double nowTop, double offset, double scrollable, double pad,
                                                                double expectedOffset, double expectedPad)
    {
        var (to, kept) = PaneScroll.Keep(wasTop, nowTop, offset, scrollable, pad);
        Assert.Equal(expectedOffset, to, 6);
        Assert.Equal(expectedPad, kept, 6);
        // the control lands where it was: its top now, less the scroll moved, plus the gap added
        Assert.Equal(wasTop, nowTop - (to - offset) + (kept - Math.Max(0, pad)), 6);
    }

    /// <summary>Review round 1: the gap is given back once no click is pending (the pointer leaves the form, or the wheel
    /// turns), the view scrolled up by as much so nothing moves, never above the top; before, at the top of a form
    /// that fits, a blank band stayed for the whole session.</summary>
    [Theory]
    [InlineData(500, 52, 448)]
    [InlineData(20, 52, 0)]
    [InlineData(0, 52, 0)]
    [InlineData(300, 0, 300)]
    [InlineData(300, -5, 300)]
    public void The_gap_is_given_back_once_no_click_is_pending(double offset, double pad, double expected)
    {
        Assert.Equal(expected, PaneScroll.Release(offset, pad), 6);
        var pane = Read("ResultsView.cs");
        var show = Method(pane, "internal void ShowSetup(");
        Assert.Contains("setupScroll.MouseLeave += (_, _) => ReleaseGap();", show, StringComparison.Ordinal);
        Assert.True(show.IndexOf("setupScroll.PreviewMouseWheel += (_, _) => ReleaseGap();", StringComparison.Ordinal) is var release && release >= 0
                    && release < show.IndexOf("setupScroll.PreviewMouseWheel += (_, e) => Wheel(setupScroll, e);", StringComparison.Ordinal),
                    "the gap is given back before the wheel scrolls");
        var gap = Method(pane, "internal void ReleaseGap()");
        Assert.Contains("PaneScroll.Release(_setupScroll.VerticalOffset, _setupPad)", gap, StringComparison.Ordinal);
        Assert.Contains("_setup.Gap = 0;", gap, StringComparison.Ordinal);
        Assert.Contains("_setupPad = 0;", gap, StringComparison.Ordinal);
    }

    /// <summary>The dropdown's choice (and every other control's) names its control before the form is drawn again,
    /// and the pane anchors on it first: a dropdown's list holds the keyboard and the pointer outside the form, so before
    /// this the form found no control and the rows moved; the gap is kept across redraws and dropped when shown anew.</summary>
    [Fact]
    public void The_control_used_anchors_the_form_drawn_again()
    {
        var view = Env.SetupUi;
        Assert.Contains("ChooseFrom(combo, f.Mark, value);", view, StringComparison.Ordinal);
        // the Yes / No switch (GOD-21): its side named first, whether a tap chooses or takes the choice back
        Assert.Contains("(control, value) => ChooseFrom(control, f.Mark, value), control => ForgetFrom(control, f.Mark)", view, StringComparison.Ordinal);
        var forget = Method(view, "internal void ForgetFrom(");
        Assert.True(forget.IndexOf("Used = control;", StringComparison.Ordinal) is var named and >= 0
                    && named < forget.IndexOf("_do.Forget(mark);", StringComparison.Ordinal), "the side is named before the form is drawn again");
        Assert.Contains("ChooseFrom(text, f.Mark, text.Text);", view, StringComparison.Ordinal);
        Assert.Contains("(box, value) => ChooseFrom(box, f.Mark, value)", view, StringComparison.Ordinal);
        var choose = Method(view, "internal void ChooseFrom(");
        Assert.True(choose.IndexOf("Used = control;", StringComparison.Ordinal) < choose.IndexOf("_do.Choose(mark, value);", StringComparison.Ordinal),
                    "the control is named before the choice draws the form again");
        // every choice of a field goes through ChooseFrom (the address lookup's Use goes through ChooseAll)
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(view, @"_do\.Choose\("));
        var pane = Read("ResultsView.cs");
        var anchor = Method(pane, "internal static SetupAnchorAt? SetupAnchor(");
        var used = anchor.IndexOf("form.Used is C.Control used", StringComparison.Ordinal);
        Assert.True(used >= 0 && used < anchor.IndexOf("I.Keyboard.FocusedElement", StringComparison.Ordinal), "the control used comes first");
        var redraw = Method(pane, "internal void RedrawSetup(");
        Assert.Contains("_setup.Gap = _setupPad;", redraw, StringComparison.Ordinal);
        Assert.True(view.IndexOf("Children.Add(_tabs);", StringComparison.Ordinal) < view.IndexOf("Children.Add(_gap);", StringComparison.Ordinal)
                    && view.IndexOf("Children.Add(_gap);", StringComparison.Ordinal) < view.IndexOf("if (notice is { Length: > 0 })", StringComparison.Ordinal),
                    "the gap is under the frame's head (GOD-21: where the tabs were), where the banner was");
        Assert.Contains("_setupPad = KeepAnchor(_setup, _setupScroll, a, _setupPad);", redraw, StringComparison.Ordinal);
        Assert.Contains("_setupPad = 0;", Method(pane, "internal void ShowSetup("), StringComparison.Ordinal);
        // another tab starts at its top, never under a gap kept for the Project tab (cold review round 1)
        Assert.True(redraw.IndexOf("_setupPad = 0;", StringComparison.Ordinal) is var reset && reset >= 0
                    && reset < redraw.IndexOf("_setup.Gap = _setupPad;", StringComparison.Ordinal), "the gap is dropped when the tab changes");
        // Enter and Escape close the groups' list: seen before a tick takes Enter as a click (cold review round 1)
        Assert.Contains("frame.PreviewKeyDown += (_, e) =>", Method(view, "internal static C.Grid GroupTicks("), StringComparison.Ordinal);
        Assert.Contains("PaneScroll.Keep(anchor.Top,", Method(pane, "internal static double KeepAnchor("), StringComparison.Ordinal);
    }

    // ---- 4: the pane and the log count alike ---------------------------------------------------------------------------

    private static readonly WorkerAbout About = new("1.2", "gordium.site/1", new string('f', 64),
                                                    new Dictionary<string, string> { ["new_york/ithaca_city"] = new('a', 64) });

    private static CheckResult Answer(string summary)
    {
        var items = new JsonArray();
        var ids = new JsonArray();
        // three results to review on two parts (a door's two rules, a room's one), and one that complies; d1 and d2 are one
        // rule checked in two places, so the pane counts them once (#444; merge train 10, round 2)
        foreach (var (id, status, rule) in new[] { ("d1", "needs_review", "door_width"), ("d2", "needs_review", "door_width"),
                                                   ("r1", "needs_review", "r1"), ("r2", "complies", "r2") })
        {
            items.Add(new JsonObject { ["id"] = id, ["name"] = $"Row {id}", ["group"] = "building", ["status"] = status, ["reason"] = null, ["rule"] = rule });
            ids.Add(id);
        }
        var view = new JsonObject
        {
            ["items"] = items, ["summary"] = summary, ["state"] = "needs_review",
            ["groups"] = new JsonArray(new JsonObject { ["key"] = "all", ["title"] = "All", ["items"] = ids }),
        };
        return CheckResult.Parse(new WorkerAnswer(JsonDocument.Parse(new JsonObject { ["view"] = view, ["report_error"] = null }.ToJsonString()).RootElement, About));
    }

    /// <summary>Review round 1: the parts figure is each law's, under its name, read from the checker's line as it
    /// really is (present.summary: "Zoning: …" counts results, "N need review", never parts; a building-code law's
    /// grouping.summary counts parts, "N to review", and the parts not read yet): zoning's reviews are never dropped
    /// from a total of parts, because no total is made; they are in the results' count.</summary>
    [Theory]
    [InlineData("Zoning: 3 need review · Egress: 819 to review · 13 parts not read yet", "Egress: 819 parts need review, 13 not read yet")]
    [InlineData("Zoning: 1 does not comply · 13 comply · 1 to answer · 1 not checked in this release · 2 use details to answer · Egress: 8 to review · 8 parts not read yet · 86 sections not checked yet",
                "Egress: 8 parts need review, 8 not read yet")]
    [InlineData("Zoning: nothing checked · Egress: 88 to review · 7 comply · 1 part not read yet", "Egress: 88 parts need review, 1 not read yet")]
    [InlineData("8 to review · 8 parts not read yet · 86 sections not checked yet", "8 parts need review, 8 not read yet")]
    [InlineData("Zoning complies · Egress: 1 to review · sections not checked yet: can't tell which", "Egress: 1 part needs review")]
    [InlineData("Zoning: 2 need review · Egress: 4 do not comply · 12 comply · 2 parts not read yet", "Egress: 2 parts not read yet")]
    [InlineData("Zoning: 3 need review · Egress waiting: no rooms drawn yet", "")]
    [InlineData("1 does not comply · 9 need review · 10 comply", "")]
    public void Each_law_s_parts_are_said_under_its_name_never_summed_across_laws(string summary, string parts)
    {
        Assert.Equal(parts, string.Join("; ", PaneWords.PartsByLaw(summary).Select(PaneWords.PartsWords)));
        var said = PaneWords.CountsSaid([(Verdict.NeedsReview, "a"), (Verdict.Complies, "b")], summary);
        Assert.Equal(parts.Length == 0 ? "1 rule needs review · 1 complies (2 results)" : $"1 rule needs review · 1 complies (2 results); {parts}", said);
        Assert.Empty(PaneWords.PartsByLaw(null));
    }

    /// <summary>The checker's "to review" counts parts, each once; the pane counts results: both said, each by what it
    /// counts, in the same words in the pane and the log.</summary>
    [Fact]
    public void The_pane_and_the_log_say_the_same_counts_each_by_what_it_counts()
    {
        Assert.Equal("822 parts need review", PaneWords.Count("822 to review"));
        Assert.Equal("1 part needs review", PaneWords.Count("1 to review"));
        Assert.Equal("Egress: 4 parts need review", PaneWords.Count("Egress: 4 to review"));
        Assert.Equal("1 does not comply", PaneWords.Count("1 does not comply"));

        var result = Answer("2 to review · 1 complies");
        var model = ResultRows.Build(result, null, [], null);
        Assert.Equal("2 rules need review · 1 complies (4 results); 2 parts need review", model.CountsSaid);
        Assert.Equal(model.CountsSaid, PaneWords.SummaryLine(model));                 // the pane's line, all sets on
        var log = (ResultText.Format(result, null, [], null) with { Counts = model.CountsSaid }).ToString();
        Assert.Contains(model.CountsSaid, log, StringComparison.Ordinal);              // the log's: the same words
        Assert.Contains(PaneWords.CountsMean, log, StringComparison.Ordinal);
        // the log's line is the whole check's, said so: true whether or not the pane has check sets turned off (round 1)
        Assert.StartsWith("Needs review: 2 to review · 1 complies\nWhole check, every check set: 2 rules need review", log, StringComparison.Ordinal);
        Assert.DoesNotContain(PaneWords.WholeCheck, ResultText.Format(result, null, [], null).ToString(), StringComparison.Ordinal);   // none given: as before
        Assert.DoesNotContain("as the pane counts", log, StringComparison.Ordinal);
        // the add-in writes it to the check log and shows it under the headline, what each counts on hover
        Assert.Contains("with { Counts = model.CountsSaid }", Read("CheckProject.cs"), StringComparison.Ordinal);
        Assert.Contains("log[\"counts\"] = model.CountsSaid;", Read("CheckProject.cs"), StringComparison.Ordinal);
        var pane = Read("ResultsView.cs");
        Assert.Contains("Small(PaneWords.SummaryLine(model), bottom: 2);", pane, StringComparison.Ordinal);
        Assert.Contains("counted.ToolTip = PaneWords.CountsMean;", pane, StringComparison.Ordinal);
    }
}
