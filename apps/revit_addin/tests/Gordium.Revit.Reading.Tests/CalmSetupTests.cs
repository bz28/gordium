using System.Text;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The calm Setup (docs/decisions/2026-12-07_calm_pane.md): the code that governs said in one line, "Checks
/// against: … ›", its card (the headline, why, the law) opening under it; never a code said to govern while the edition
/// isn't one Gordium checks.</summary>
public sealed class CalmSetupTests
{
    private static GoverningCode Code(CodeEditionLine? line) => new(line, "why", [], [], true, null, [], null);

    [Fact]
    public void The_code_is_said_in_one_line()
    {
        var bc = Code(new CodeEditionLine("2025 Building Code of New York State (BCNYS)", "2025", "2025-12-31", null));
        Assert.Equal("Checks against: 2025 Building Code of New York State (BCNYS)", bc.ChecksAgainst);
        Assert.Equal("Checks against: decided when it is checked", Code(null).ChecksAgainst);
    }

    [Fact]
    public void An_edition_Gordium_does_not_check_is_never_said_to_govern()
    {
        // through the form's own path (GoverningCode.Of), an earlier edition chosen: nothing is said to be checked
        var earlier = GoverningCode.Of(null, null, false, "multiple_family", null, new EditionChoice("2020"));
        Assert.Equal("Checks against: nothing yet: the 2020 edition isn't one Gordium checks", earlier.ChecksAgainst);
        Assert.DoesNotContain("2025", earlier.ChecksAgainst, StringComparison.Ordinal);
        Assert.DoesNotContain("Building Code", earlier.ChecksAgainst, StringComparison.Ordinal);
        // words Gordium can't read on Project Information: the edition isn't known, nothing checked yet
        var unreadable = GoverningCode.Of(null, null, false, "multiple_family", null, EditionChoice.InForce with { Unreadable = "2020 IRC" });
        Assert.Equal("Checks against: nothing yet: the edition isn't known", unreadable.ChecksAgainst);
        // the edition in force: the code, never "nothing yet"
        Assert.DoesNotContain("nothing yet", GoverningCode.Of(null, null, false, "multiple_family", null, EditionChoice.InForce).ChecksAgainst,
                              StringComparison.Ordinal);
    }

    /// <summary>The client-model eval of 2026-12-07: "5 facts decide which laws apply" over "Save 6 and check" (step 5
    /// holds two facts, and Save writes the address and More facts too). The button says no count; the steps' count is
    /// the only one.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(6)]
    public void The_button_says_no_count_beside_the_steps(int chosen)
    {
        Assert.Equal("Save and check", PaneWords.SaveAndCheck(chosen));
        Assert.DoesNotMatch("[0-9]", PaneWords.SaveAndCheck(chosen));
    }

    // ---- GOD-7 (Ben, 2026-12-07, Luke's tester notes) -----------------------------------------------------------------

    private static string Source(string file) =>
        File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", file), Encoding.UTF8).Replace("\r\n", "\n");

    [Fact]
    public void Zero_stories_above_grade_plane_is_accepted_never_a_stop_and_a_negative_count_still_is()
    {
        // item 4: "0" blocked Check; it is a count (R202: no story's floor above grade plane), kept as typed, never defaulted
        Assert.Equal(0, SetupFacts.Least(Marks.StoriesAboveGradePlane));
        static RevitModel With(int n) => new() { Document = "b.rvt", ProjectMarks = new Dictionary<Guid, MarkValue> { [Marks.StoriesAboveGradePlane.Guid] = new(true, n) } };
        var zero = BuildingFacts.Read(With(0));
        Assert.Equal(0, zero.Building!["stories_above_grade_plane"]!.GetValue<int>());
        Assert.DoesNotContain(zero.Missing, w => w.StartsWith(Marks.StoriesAboveGradePlane.Name, StringComparison.Ordinal));
        var negative = BuildingFacts.Read(With(-1));
        Assert.Contains(negative.Missing, w => w.StartsWith(Marks.StoriesAboveGradePlane.Name + " is -1: type the stories above grade plane, 0 or more", StringComparison.Ordinal));
    }

    /// <summary>The coordinator's final pass (2026-12-08): blank must never read as 0 stories. Revit gives a whole-number
    /// parameter that was never set as HasValue false with AsInteger() 0 (RevitMarks.ProjectMarks); once set, Revit's own
    /// Project Information dialog refuses an empty value ("Enter a value or a formula starting with \"=\"", seen live on
    /// the 4-unit copy, 2026-12-08). Blank: not sent (the worker's stories_bound says "not known" and asks), the form's
    /// box empty and the step not done. Only a stored 0 is 0.</summary>
    [Fact]
    public void Blank_stories_above_grade_plane_is_not_set_never_0_and_only_a_stored_0_is_0()
    {
        static RevitModel With(MarkValue v) => new() { Document = "b.rvt", Marked = [], ProjectMarks = new Dictionary<Guid, MarkValue> { [Marks.StoriesAboveGradePlane.Guid] = v } };
        var blank = With(new MarkValue(false, 0));          // as RevitMarks reads a never-set Integer parameter
        var read = BuildingFacts.Read(blank);
        Assert.False(read.Building?.ContainsKey("stories_above_grade_plane") ?? false);
        Assert.DoesNotContain(read.Missing, w => w.StartsWith(Marks.StoriesAboveGradePlane.Name, StringComparison.Ordinal));
        var box = SetupScreen.Build(blank, [], null).Fields.Single(f => f.Mark == Marks.StoriesAboveGradePlane);
        Assert.Null(box.Current);
        Assert.False(box.IsSet);
        var zero = SetupScreen.Build(With(new MarkValue(true, 0)), [], null).Fields.Single(f => f.Mark == Marks.StoriesAboveGradePlane);
        Assert.Equal("0", zero.Current);
        Assert.True(zero.IsSet);
        Assert.Equal(0, BuildingFacts.Read(With(new MarkValue(true, 0))).Building!["stories_above_grade_plane"]!.GetValue<int>());
        // the reader passes Revit's own HasValue, never the integer alone
        var marks = Source("RevitMarks.cs");
        Assert.Contains("values[m.Guid] = new MarkValue(\n                p.HasValue,\n                p.StorageType == StorageType.Integer ? p.AsInteger() : null,", marks, StringComparison.Ordinal);
    }

    /// <summary>The live run of the final pass (2026-12-08, the 4-unit copy): Stories above grade plane held 0, the box
    /// was emptied and Save and check pressed: nothing was written or said, and the check ran with 0. An emptied number
    /// box over a held value is now refused, said with what the model holds, the step not set, the check waiting.</summary>
    [Theory]
    [InlineData(0, "")]
    [InlineData(3, "  ")]
    public void A_stories_box_emptied_over_a_held_count_is_refused_and_said_never_checked_as_that_count(int held, string typed)
    {
        var model = new RevitModel { Document = "b.rvt", Marked = [], ProjectMarks = new Dictionary<Guid, MarkValue> { [Marks.StoriesAboveGradePlane.Guid] = new(true, held) } };
        var draft = new SetupDraft();
        draft.Choose(Marks.StoriesAboveGradePlane, typed);
        // no address given: the footer says only the address after the emptied box (Ben's walkthrough, 2026-12-19)
        var noAddress = PaneWords.FactsFooter(SetupScreen.Build(model, [], null, draft), draft);
        Assert.Equal($"Stories above grade plane left blank: the model holds {held}. {PaneWords.NoAddress}", noAddress);
        model = model with { ProjectAddress = "408 Franklin St, Ithaca, NY 14850" };      // the rest as before, an address given
        var screen = SetupScreen.Build(model, [], null, draft);
        var box = screen.Fields.Single(f => f.Mark == Marks.StoriesAboveGradePlane);
        Assert.True(draft.Emptied(box));
        Assert.True(draft.Changes(box));
        var (writes, problems) = draft.Writes([box]);
        Assert.Empty(writes);
        Assert.Equal($"Stories above grade plane: left blank, but the model still holds {held} (Revit can't empty a number once set): type the right whole number, 0 or more: not saved",
                     Assert.Single(problems));
        Assert.False(SetupSteps.Done(box, draft));
        Assert.Equal(0, PaneWords.Unsaved(screen, draft));                // never said "Saves 1 fact" (the live run)
        Assert.DoesNotContain("Saves", PaneWords.FactsFooter(screen, draft), StringComparison.Ordinal);
        // said as it is typed (the footer), Undo offered, never Check zoning only (its Save would refuse it): review round
        var foot = PaneWords.FactsFooter(screen, draft);
        Assert.Contains($"Stories above grade plane left blank: the model holds {held}.", foot, StringComparison.Ordinal);
        Assert.Equal("Stories above grade plane (count)", box.Label);          // the label's unit never in the words
        // and what blocks or waits is still said after it (review round 2: the emptied words stood in their place)
        Assert.Contains(PaneWords.NoZone, foot, StringComparison.Ordinal);
        Assert.True(PaneWords.AnyUnsaved(screen, draft));
        Assert.False(SetupSteps.ZoningOnly(screen, draft));
        Assert.Contains("_undo.Visibility = PaneWords.AnyUnsaved(_screen, _draft)", Env.SetupUi, StringComparison.Ordinal);
        // Check project and Check again over the form showing it: said, never a check of the held count (the final pass's
        // live run: Check again checked the 0 with the box blank)
        Assert.Contains("SetupRun.Unsaved(doc) is { } unsaved", Source("CheckProject.cs"), StringComparison.Ordinal);
        Assert.Contains("return SetupGate.Unsaved(Screen(), Draft) ? PaneWords.CheckUnsaved : null;", Source("SetupFlow.cs"), StringComparison.Ordinal);
        Assert.Contains(screen.Fields, f => draft.Changes(f));              // the emptied box is what blocks it
        Assert.True(SetupGate.Unsaved(screen, draft));
        // a number box emptied is no choice where a choice changes what the form shows (all facts, the code the last check
        // decided); every occupancy group unticked is one (it clears the mark): review rounds 1 and 2
        Assert.False(draft.Chose(Marks.StoriesAboveGradePlane));
        var unticked = new SetupDraft();
        unticked.Choose(Marks.OccupancyGroups, "");
        Assert.True(unticked.Chose(Marks.OccupancyGroups));
        Assert.False(new SetupDraft().Chose(Marks.OccupancyGroups));
        Assert.Contains("GoverningCode.StaleFacts.Any(Draft.Chose)", Source("SetupFlow.cs"), StringComparison.Ordinal);
        Assert.Contains("SetupFacts.AlwaysAsked.Append(Marks.Use).Any(draft.Chose)",
                        File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Reading", "Setup.cs"), Encoding.UTF8), StringComparison.Ordinal);
        // a box never touched, or one typed: as before
        Assert.False(new SetupDraft().Emptied(box));
        Assert.True(SetupSteps.Done(box, new SetupDraft()));
        var typedOne = new SetupDraft();
        typedOne.Choose(Marks.StoriesAboveGradePlane, "2");
        Assert.False(typedOne.Emptied(box));
        Assert.True(typedOne.Chose(Marks.StoriesAboveGradePlane));
        Assert.Single(typedOne.Writes([box]).Writes);
        // a blank box over nothing held: nothing to refuse (a blank stays blank)
        var none = SetupScreen.Build(new RevitModel { Document = "b.rvt", Marked = [], ProjectMarks = new Dictionary<Guid, MarkValue>() }, [], null, draft)
            .Fields.Single(f => f.Mark == Marks.StoriesAboveGradePlane);
        Assert.False(draft.Emptied(none));
        Assert.Empty(draft.Writes([none]).Problems);
        // the check waits on any Save problem; the form keeps an emptied number box in the draft (never forgotten, which
        // left the step "Set" and Start check offered over the held value: the live run)
        var flow = Source("SetupFlow.cs");
        Assert.Contains("if (checkAfter && problems.Count == 0 && refused.Count == 0", flow, StringComparison.Ordinal);
        Assert.Contains("Type: (mark, value) => SetupFacts.Typed(Draft, mark, value", flow, StringComparison.Ordinal);
        var typedBlank = new SetupDraft();
        SetupFacts.Typed(typedBlank, Marks.StoriesAboveGradePlane, "");    // a number box emptied: kept emptied
        Assert.Equal("", typedBlank.Chosen(Marks.StoriesAboveGradePlane));
        SetupFacts.Typed(typedBlank, Marks.Address, "  ");                  // a text box emptied: nothing chosen
        Assert.Null(typedBlank.Chosen(Marks.Address));
        Assert.Equal(MarkValueKind.Integer, Marks.StoriesAboveGradePlane.Kind);
    }

    [Theory]
    [InlineData(true, "doc-a", "doc-a", 640.0, 640.0)]       // the same project's form shown anew (Accept, Select): kept
    [InlineData(true, "doc-a", "doc-b", 640.0, null)]        // another project's form: its top
    [InlineData(false, "doc-a", "doc-a", 640.0, null)]       // the form shown over results: its top
    [InlineData(true, null, "doc-a", 640.0, null)]           // nothing shown before: its top
    public void The_setup_form_shown_anew_for_the_same_project_keeps_its_scroll(bool shown, string? before, string now, double offset, double? kept) =>
        // item 5: Accept on the escape openings or exit doors line wrote, read the facts again and sent the form to its top
        Assert.Equal(kept, PaneScroll.KeptOnShow(shown, before, now, offset));

    [Fact]
    public void The_info_icons_are_gone_the_tabs_work_during_a_check_and_the_codes_tab_lists_only_what_gordium_checks()
    {
        var setup = Env.SetupUi;
        var view = Source("ResultsView.cs");
        // item 1: no ⓘ, which did nothing when clicked; each fact's help is on its title's hover
        Assert.DoesNotContain("\u24D8", setup, StringComparison.Ordinal);
        Assert.DoesNotContain("private static C.Label Info(", setup, StringComparison.Ordinal);
        Assert.Contains("name.ToolTip = Tip(help);", setup, StringComparison.Ordinal);
        // its help reached by the keyboard and shown while the form is read only during a check (review round 1)
        Assert.Contains("name.Focusable = true;\n            C.ToolTipService.SetShowOnDisabled(name, true);", setup, StringComparison.Ordinal);
        // item 2 (root cause): while a check ran the whole form was disabled, its tabs too; now read only below the tabs
        Assert.Contains("if (!ReferenceEquals(child, _tabs))\n                    child.IsEnabled = !value;", setup, StringComparison.Ordinal);
        Assert.DoesNotContain("_setup.IsEnabled = false", view, StringComparison.Ordinal);
        Assert.Contains("_setup.ReadOnly = true;", view, StringComparison.Ordinal);
        // (GOD-45 adds Waiting beside it: the foot alone greyed while a check is asked for, never the tabs nor the form)
        Assert.Contains("open, checkedBefore: _everShown) { ReadOnly = _checkAgainState.IsRunning, Waiting = CheckRuns };", view, StringComparison.Ordinal);
        Assert.Contains("_waiting = value;\n            Footer.IsEnabled = !value;", setup, StringComparison.Ordinal);
        // item 3: the form stays in view while the check runs, on every tab
        Assert.Equal(SetupHolds.Form, CheckPreview.Holds(running: true, card: false, codesTab: false));
        // item 5: the kept scroll applied when the form is shown anew
        Assert.Contains("if (kept is { } at)\n        {\n            setupScroll.ScrollToVerticalOffset(at);", view, StringComparison.Ordinal);
        // laid out at once: shown anew twice before WPF lays it out, the second kept 0 (live in Revit; the render pins it)
        Assert.Contains("the form to its top (live in Revit, 2026-12-08: the code edition written)\n            setupScroll.UpdateLayout();", view, StringComparison.Ordinal);
        // only on the same tab with the same notice: a form opened afresh (a check refused, its notice) starts at its top
        // (review round 4: compared with the notice the form shows, which RedrawSetup keeps; a notice gone keeps the place)
        Assert.Contains("var sameView = !fresh && ShowsSetup && _setup is not null && (notice is null || notice == _setupNotice)", view, StringComparison.Ordinal);
        Assert.Contains("_setupNotice = notice;                                  // the notice the form shows", view, StringComparison.Ordinal);
        Assert.Contains("if (value)\n                ShowTipsDisabled(this);", setup, StringComparison.Ordinal);
        // round 3: a check refused again (the same notice) opens afresh, at its top; the kept offset less the dropped gap
        var flow = Source("SetupFlow.cs");
        Assert.Contains("ShowKept(ui, doc, screen, notice, fresh: true);", flow, StringComparison.Ordinal);
        Assert.Contains("ResultsPane.ShowSetup(ui, doc, screen, Draft, Handlers, notice, Open, fresh);", flow, StringComparison.Ordinal);
        Assert.Contains("View().ShowSetup(doc.Title, screen, draft, handlers, notice, open, DocKeys.Of(doc), fresh);", Source("ResultsPane.cs"), StringComparison.Ordinal);
        Assert.Contains("PaneScroll.Release(_setupScroll?.VerticalOffset ?? 0, _setupPad));", view, StringComparison.Ordinal);
        Assert.Equal((double?)560.0, PaneScroll.KeptOnShow(true, "doc-a", "doc-a", PaneScroll.Release(600, 40)));
        // the form's tab as it was built, never read live from the shared open set (round 2: always the new tab then)
        Assert.Contains("internal bool ShowsRooms { get; }", setup, StringComparison.Ordinal);
        Assert.Contains("internal bool ShowsCodes { get; }", setup, StringComparison.Ordinal);
        // C: GOD-21's redesign (Ben, 2026-12-19): the screen lists only the books that apply, the rest under "+ Add another
        // code"; the books in force Gordium doesn't check are said with the results (CodeBookRows.CoverageLine: under the
        // verdict's one line, always shown and in its spoken name: review round 3 of GOD-28), never on the screen
        Assert.DoesNotContain("NotYet", setup, StringComparison.Ordinal);
        Assert.Contains("Coverage = CodeBookRows.CoverageLine(", Source("CheckProject.cs"), StringComparison.Ordinal);
        // GOD-31: the line is given the books whose law didn't run (waiting on the rooms, rules refused), so it says them
        // not checked, never Checked (review round 3: the call site was the one place no test pinned)
        Assert.Contains("run.Result is { } ranResult ? CodeBookRun.DownOf(ranResult) : null,", Source("CheckProject.cs"), StringComparison.Ordinal);
        // GOD-121: and what of each book the check covered, from its results (CalmPane.ScopeLine)
        Assert.Contains("model?.Views is { } coveredViews ? CalmPane.ScopeLine(coveredViews) : null),", Source("CheckProject.cs"), StringComparison.Ordinal);
        Assert.Contains("if (_content?.Coverage is { } coverage)\n            box.Children.Add(", view, StringComparison.Ordinal);
        Assert.Contains("W.Automation.AutomationProperties.SetName(box, VerdictSpoken(said));", view, StringComparison.Ordinal);
        Assert.Contains("private string VerdictSpoken(string said) => _content?.Coverage is { } c ? $\"{said}. {c}\" : said;", view, StringComparison.Ordinal);
        // round 3: none checked is said, never a heading over nothing
        Assert.Contains("else\n            Children.Add(Muted(NoneChecked, top: 6));", setup, StringComparison.Ordinal);
    }
}
