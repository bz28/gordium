using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Linear GOD-21 (Ben approved the design on 2026-12-19): Setup as four steps (The project, Code books, Rooms
/// &amp; marks, More facts) and a summary screen for a project already set up. Each step's name, question and summary
/// line, which screen is shown, and when the code books must be confirmed again. Expected words typed from the design,
/// never from the code under test.</summary>
public sealed class SetupPagesTests
{
    private const string RC = "new_york/new_york_state_residential";
    private const string BC = "new_york/new_york_state_building";

    private static readonly CodeInForce[] Codes =
    [
        new("City of Ithaca Code, Chapter 325 Zoning", "City of Ithaca", null, "Every lot", "checks_part", "Zoning", null) { Key = "zoning" },
        new("2025 Residential Code of New York State (RCNYS)", "New York State", "19 NYCRR Part 1220", "Houses", "checks_part", "Egress", null) { Key = RC },
        new("2025 Building Code of New York State (BCNYS)", "New York State", "19 NYCRR Part 1221", "Every other building", "checks_part", "Egress", null) { Key = BC },
        new("2025 Plumbing Code of New York State (PCNYS)", "New York State", "19 NYCRR Part 1222", "Plumbing", "not_yet", null, null),
    ];

    private static readonly PlaceOptions Options = new(
        ["R-1b", "R-3a"],
        [("one_family_detached", "One-family dwelling, detached"), ("multiple_family", "Multiple family dwelling")],
        new Dictionary<string, IReadOnlyList<UseChoice>>())
    {
        BuildingCodeUses = ["multiple_family"], Codes = Codes,
    };

    private static RevitModel Model(Dictionary<Guid, MarkValue>? project = null) =>
        new() { Document = "x.rvt", Marked = [], ProjectMarks = TestPlaces.Placed(project), ProjectAddress = TestPlaces.IthacaAddress };

    private static SetupDraft Draft(params (MarkDefinition Mark, string Value)[] chosen)
    {
        var d = new SetupDraft();
        foreach (var (m, v) in chosen)
            d.Choose(m, v);
        return d;
    }

    private static readonly (MarkDefinition, string)[] AllFive =
    [
        (Marks.Zone, "R-3a"), (Marks.Use, "multiple_family"), (Marks.OccupancyGroups, "R-2"), (Marks.StoriesAboveGradePlane, "3"),
        (Marks.SprinklerSystem, "None"), (Marks.ProjectWork, "New building"),
        (Marks.GroupsSetForUse, "multiple_family"),                                // the groups confirmed for this use (GOD-64)
    ];

    private static Dictionary<Guid, MarkValue> Saved(params (MarkDefinition Mark, string Value)[] facts) =>
        facts.ToDictionary(f => f.Mark.Guid, f => f.Mark.Kind == MarkValueKind.Integer
            ? new MarkValue(true, int.Parse(f.Value, System.Globalization.CultureInfo.InvariantCulture))
            : new MarkValue(true, Text: f.Value));

    // ---- the steps ------------------------------------------------------------------------------------------------

    [Fact]
    public void Four_steps_each_with_its_name_and_one_question()
    {
        Assert.Equal([SetupPage.Project, SetupPage.CodeBooks, SetupPage.Rooms, SetupPage.MoreFacts], SetupPages.Steps);
        Assert.Equal(4, SetupPages.Count);
        Assert.Equal(["The project", "Code books", "Rooms & openings", "More facts"], SetupPages.Steps.Select(SetupPages.Name));
        Assert.Equal("Where is it, and what is it?", SetupPages.Question(SetupPage.Project));
        Assert.Equal("Which codes apply", SetupPages.Question(SetupPage.CodeBooks));
        Assert.Equal("Check what Gordium read from the model", SetupPages.Question(SetupPage.Rooms));
        // the screens are "Project details" (Ben, 2026-12-19: the ribbon button's name, over every step and as the
        // summary's title); a link to a step names it ("Go to Step 2 of 4 · Code books")
        Assert.Equal("Project details", SetupPages.Title);
        Assert.Equal("Project details · Step 1 of 4", SetupPages.StepWords(SetupPage.Project));
        Assert.Equal("Project details · Step 3 of 4", SetupPages.StepWords(SetupPage.Rooms));
        Assert.Equal("Project details", SetupPages.StepWords(SetupPage.Summary));
        Assert.Equal("Project details", SetupPages.Name(SetupPage.Summary));
        Assert.Equal("Step 2 of 4 · Code books", SetupPages.StepName(SetupPage.CodeBooks));
        Assert.Equal("Project details", SetupPages.StepName(SetupPage.Summary));
    }

    [Fact]
    public void One_screen_is_kept_at_a_time_and_the_old_tabs_keys_still_name_theirs()
    {
        var open = new HashSet<string>(StringComparer.Ordinal) { "more", "checklist_more" };     // folds kept as they are
        Assert.Equal(SetupPage.Project, SetupPages.Of(open));
        SetupPages.Show(open, SetupPage.Rooms);
        Assert.Equal(SetupPage.Rooms, SetupPages.Of(open));
        Assert.Contains("tab:rooms", open);                         // the Sleeping rooms tab's own key
        SetupPages.Show(open, SetupPage.CodeBooks, fromSummary: true);
        Assert.Equal(SetupPage.CodeBooks, SetupPages.Of(open));
        Assert.Contains("tab:codes", open);                         // the Codes tab's own key: a check's progress keeps it in view
        Assert.DoesNotContain("tab:rooms", open);
        Assert.True(SetupPages.FromSummary(open));
        SetupPages.Show(open, SetupPage.Summary);
        Assert.Equal(SetupPage.Summary, SetupPages.Of(open));
        Assert.False(SetupPages.FromSummary(open));
        SetupPages.Show(open, SetupPage.Project);
        Assert.Equal(SetupPage.Project, SetupPages.Of(open));
        Assert.Equal(new HashSet<string> { "more", "checklist_more" }, open);   // only the screen's keys ever changed
    }

    [Theory]
    [InlineData(SetupPage.Project, false, SetupPage.CodeBooks, null)]
    [InlineData(SetupPage.CodeBooks, false, SetupPage.Rooms, SetupPage.Project)]
    [InlineData(SetupPage.Rooms, false, SetupPage.MoreFacts, SetupPage.CodeBooks)]
    [InlineData(SetupPage.MoreFacts, false, null, SetupPage.Rooms)]             // Continue is Save and check there
    [InlineData(SetupPage.Rooms, true, SetupPage.Summary, SetupPage.Summary)]   // opened by the summary's Edit
    [InlineData(SetupPage.Project, true, SetupPage.Summary, SetupPage.Summary)]
    [InlineData(SetupPage.Summary, false, null, null)]
    public void Back_and_Continue_go_one_step_or_back_to_the_summary(SetupPage page, bool fromSummary, SetupPage? next, SetupPage? back)
    {
        Assert.Equal(next, SetupPages.Next(page, fromSummary));
        Assert.Equal(back, SetupPages.Back(page, fromSummary));
    }

    [Fact]
    public void A_project_opens_on_the_summary_only_once_set_up_as_saved()
    {
        var blank = SetupScreen.Build(Model(), [], Options);
        Assert.Equal(SetupPage.Project, SetupPages.Opening(blank, null));
        // chosen in the form and not saved is not set up: what Project Information holds decides
        Assert.Equal(SetupPage.Project, SetupPages.Opening(SetupScreen.Build(Model(), [], Options, Draft(AllFive)), null));
        var saved = SetupScreen.Build(Model(Saved(AllFive)), [], Options);
        Assert.True(SetupPages.SetUp(saved));
        Assert.Equal(SetupPage.Summary, SetupPages.Opening(saved, null));
        // a check refused says why on step 1, where the facts are
        Assert.Equal(SetupPage.Project, SetupPages.Opening(saved, "The check needs the zoning district."));
        // an edition Gordium doesn't check is not set up
        var earlier = SetupScreen.Build(Model(Saved(AllFive)), [], Options, edition: EditionChoice.Read("earlier:2020"));
        Assert.False(SetupPages.SetUp(earlier));
    }

    // ---- the summary's rows -----------------------------------------------------------------------------------------

    [Fact]
    public void The_project_row_says_each_fact_held_and_how_many_are_blank_never_filling_one_in()
    {
        var blank = SetupScreen.Build(Model(), [], Options);
        Assert.Equal("408 Franklin St, Ithaca, NY 14850 · 5 of 5 facts blank", SetupSummary.ProjectLine(blank, null));
        var draft = Draft(AllFive);
        var all = SetupScreen.Build(Model(), [], Options, draft);
        Assert.Equal("408 Franklin St, Ithaca, NY 14850 · district R-3a · Multiple family dwelling · R-2 · 3 stories",
                     SetupSummary.ProjectLine(all, draft));
        var some = Draft((Marks.Use, "one_family_detached"), (Marks.StoriesAboveGradePlane, "1"));
        Assert.Equal("408 Franklin St, Ithaca, NY 14850 · One-family dwelling, detached · 1 story · 3 of 5 facts blank",
                     SetupSummary.ProjectLine(SetupScreen.Build(Model(), [], Options, some), some));
        // no address anywhere: said, never one made up
        var nowhere = new RevitModel { Document = "x.rvt", Marked = [], ProjectMarks = new Dictionary<Guid, MarkValue>() };
        Assert.StartsWith("No address yet · ", SetupSummary.ProjectLine(SetupScreen.Build(nowhere, [], Options), null), StringComparison.Ordinal);
    }

    [Fact]
    public void The_code_books_row_names_the_books_ticked_or_why_none_is_listed()
    {
        var place = PlaceInfo.Ithaca;
        var screen = new SetupScreen("house", [], [], [], []) { Codes = Codes, Place = place };
        // the code that governs not known yet: never both state codes named, the check decides
        Assert.Equal("City of Ithaca Code, Chapter 325 Zoning · the state code, decided at the check", SetupSummary.BooksLine(screen, null));
        var unticked = new SetupDraft();
        unticked.Choose(Marks.CodeBooks, CodeBookTicks.Tick(screen, unticked, "zoning", false)!);
        Assert.Equal("The state code, decided at the check", SetupSummary.BooksLine(screen, unticked));
        // a state code left out while the check still decides: said it may be that one (then none is checked)
        var noRc = new SetupDraft();
        noRc.Choose(Marks.CodeBooks, CodeBookTicks.Tick(screen, noRc, RC, false)!);
        Assert.Equal("City of Ithaca Code, Chapter 325 Zoning · the state code, decided at the check, if it is one ticked",
                     SetupSummary.BooksLine(screen, noRc));
        // the Plumbing Code isn't one Gordium checks: never named as checked
        Assert.DoesNotContain("Plumbing", SetupSummary.BooksLine(screen, null), StringComparison.Ordinal);
        Assert.Equal("Listed once Gordium's checker has started", SetupSummary.BooksLine(new SetupScreen("house", [], [], [], []), null));
        Assert.Equal("Known once the address places the project",
                     SetupSummary.BooksLine(new SetupScreen("house", [], [], [], []) { Codes = Codes }, null));
    }

    [Fact]
    public void The_code_books_row_names_only_the_books_that_apply()
    {
        // GOD-21 PR 2's review: a new R-2 apartment's row named the Residential Code too. A multiple-family dwelling is the
        // Building Code's by its use (Options.BuildingCodeUses): zoning and the Building Code, never the Residential Code
        var placed = Options with { Place = PlaceInfo.Ithaca };
        var apartment = SetupScreen.Build(Model(Saved(AllFive)), [], placed);
        Assert.Equal("City of Ithaca Code, Chapter 325 Zoning · 2025 Building Code of New York State (BCNYS)", SetupSummary.BooksLine(apartment, null));
        // a house the last check put under the Residential Code: zoning and the Residential Code, never the Building Code
        var house = SetupScreen.Build(Model(Saved((Marks.Zone, "R-1b"), (Marks.Use, "one_family_detached"), (Marks.OccupancyGroups, "R-3"),
                                                  (Marks.StoriesAboveGradePlane, "2"), (Marks.SprinklerSystem, "None"), (Marks.ProjectWork, "New building"))),
                                      [], placed, checkedUnder: new WhichCode("residential", "2025 Residential Code of New York State (RCNYS)", "R-3", null, []));
        Assert.Equal("City of Ithaca Code, Chapter 325 Zoning · 2025 Residential Code of New York State (RCNYS)", SetupSummary.BooksLine(house, null));
        // the governing book unticked by the architect: not named as checked
        var off = new SetupDraft();
        off.Choose(Marks.CodeBooks, CodeBookTicks.Tick(apartment, off, BC, false)!);
        Assert.Equal("City of Ithaca Code, Chapter 325 Zoning", SetupSummary.BooksLine(apartment, off));
        // zoning unticked too, the Residential Code still ticked: it doesn't apply, so no book is said checked
        off.Choose(Marks.CodeBooks, CodeBookTicks.Tick(apartment, off, "zoning", false)!);
        Assert.Equal("None ticked that applies", SetupSummary.BooksLine(apartment, off));
    }

    [Fact]
    public void The_rooms_and_more_facts_rows_count_what_is_answered()
    {
        var none = new SetupScreen("house", [], [], [], []);
        Assert.Equal("No rooms drawn yet", SetupSummary.RoomsLine(none));
        var rooms = none with
        {
            Rooms = [new("a", "Bedroom", "Level 1", true, true, "named Bedroom", false), new("b", "Kitchen", "Level 1", false, null, "", false)],
        };
        Assert.Equal("1 of 2 rooms ticked as sleeping rooms", SetupSummary.RoomsLine(rooms));
        var screen = SetupScreen.Build(Model(), [], Options);
        var more = SetupSummary.MoreLine(screen, null);
        Assert.Matches(@"^\d+ of \d+ answered · optional$", more);
        var answered = int.Parse(more.Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture);
        var total = int.Parse(more.Split(' ')[2], System.Globalization.CultureInfo.InvariantCulture);
        Assert.True(answered < total);
        // one more answered in the form (not saved yet) counts at once
        var corner = Draft((Marks.CornerLot, "Yes"));
        Assert.Equal($"{answered + 1} of {total} answered · optional", SetupSummary.MoreLine(SetupScreen.Build(Model(), [], Options, corner), corner));
    }

    /// <summary>The summary's dots (the design pass, screen 6): filled only when the step is done, hollow when partly;
    /// never done before it can be known (review round 1 of #569: the four were untested, step 4's read its own words).</summary>
    [Fact]
    public void The_summary_dots_are_done_only_when_their_step_is()
    {
        var empty = new SetupScreen("house", [], [], [], []);
        Assert.False(SetupSummary.ProjectDone(empty, null));                   // no address
        Assert.False(SetupSummary.BooksDone(empty, null));                     // no books listed yet
        Assert.False(SetupSummary.RoomsDone(empty, null));                     // no rooms drawn
        Assert.False(SetupSummary.MoreDone(empty, null));                      // not counted yet (MoreWaits)
        // an address and no facts: step 1 partly; step 4 with facts left blank partly (and said optional)
        var bare = SetupScreen.Build(Model(), [], Options);
        Assert.False(SetupSummary.ProjectDone(bare, null));
        Assert.EndsWith(" · optional", SetupSummary.MoreLine(bare, null), StringComparison.Ordinal);
        Assert.False(SetupSummary.MoreDone(bare, null));
        // every fact of step 1 saved: done; the books that apply ticked: done; only a book that doesn't apply: partly
        var placed = Options with { Place = PlaceInfo.Ithaca };
        var apartment = SetupScreen.Build(Model(Saved(AllFive)), [], placed);
        Assert.True(SetupSummary.ProjectDone(apartment, null));
        Assert.True(SetupSummary.BooksDone(apartment, null));
        var off = new SetupDraft();
        off.Choose(Marks.CodeBooks, CodeBookTicks.Tick(apartment, off, BC, false)!);
        Assert.True(SetupSummary.BooksDone(apartment, off));                       // zoning still ticked
        off.Choose(Marks.CodeBooks, CodeBookTicks.Tick(apartment, off, "zoning", false)!);
        // the Residential Code still ticked, which doesn't govern an apartment: the line and the dot agree (round 4 of #569)
        Assert.Equal("None ticked that applies", SetupSummary.BooksLine(apartment, off));
        Assert.False(SetupSummary.BooksDone(apartment, off));
        // a Code books row to confirm again is never a filled dot
        var books = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "CodeBooksStep.cs"));
        Assert.Contains("public bool Done => SetupSummary.BooksDone(_screen, _draft) && !NeedsConfirm;", books, StringComparison.Ordinal);
        // a rooms step with a sleeping room left blank: partly
        var rooms = empty with { Rooms = [new("a", "Bedroom", "Level 1", true, null, "named Bedroom", false)] };
        Assert.False(SetupSummary.RoomsDone(rooms, null));
        // every room's sleeping room answer saved, and no list left to answer: done (review round 2 of #569: never
        // shown true before)
        var decided = empty with { Rooms = [new("a", "Bedroom", "Level 1", true, true, "named Bedroom", false), new("b", "Kitchen", "Level 1", false, false, "", false)] };
        Assert.Empty(RoomsMarks.Marks(decided));
        Assert.True(SetupSummary.RoomsDone(decided, null));
    }

    [Fact]
    public void The_more_facts_row_leaves_out_the_facts_asked_under_the_code_books()
    {
        // review round 1 of part 0: the facts drawn under the code books (MoreFactsStep leaves them out of its fold) are
        // never counted in the More facts row; only those it draws (review of #611: a fact deciding the code that the code
        // books step doesn't draw is asked, and counted, on step 4)
        var screen = SetupScreen.Build(Model(new() { [Marks.Use.Guid] = new(true, Text: "one_family_detached") }), [], Options);
        var books = CodeBookRows.AskedDeciding(screen, new SetupDraft()).Select(f => f.Mark).ToList();
        Assert.NotEmpty(books);
        static int Total(string line) => int.Parse(line.Split(' ')[2], System.Globalization.CultureInfo.InvariantCulture);
        var four = MoreFacts.Asked(screen, null);
        Assert.Equal(four.Total, Total(SetupSummary.MoreLine(screen, null)));
        Assert.Empty(four.Fields.Select(f => f.Mark).Intersect(books));
        // every optional fact counted once: on step 4, or drawn under the code books (R101.2's choice the Building Code row's)
        // (but one the project's work leaves out while it holds nothing, asked nowhere: the alteration level with no work
        // area method, GOD-81)
        var hidden = SetupSteps.MoreFields(screen).Concat(SetupSteps.OffTopicFields(screen))
                               .Where(f => ExistingWorkFacts.Hidden(f, screen, null)).Select(f => f.Mark).ToHashSet();
        Assert.Empty(four.Fields.Select(f => f.Mark).Intersect(hidden));
        var optional = SetupSteps.MoreFields(screen).Concat(SetupSteps.OffTopicFields(screen)).Select(f => f.Mark)
                                 .Where(m => m != Marks.FollowsBuildingCode && !hidden.Contains(m)).Distinct().ToList();
        Assert.All(optional, m => Assert.True(four.Fields.Any(f => f.Mark == m) || books.Contains(m), m.Name));
    }

    // ---- confirming the code books again ----------------------------------------------------------------------------

    [Fact]
    public void The_code_books_ask_to_be_confirmed_again_when_a_fact_deciding_them_changes()
    {
        var open = new HashSet<string>(StringComparer.Ordinal);
        var decided = new WhichCode("building", "2025 Building Code of New York State (BCNYS)", "R-2", null, []);
        SetupScreen Checked(SetupDraft? d = null) => SetupScreen.Build(Model(Saved(AllFive)), [], Options, d, checkedUnder: decided);
        var saved = Checked();
        Assert.False(SetupSummary.BooksNeedConfirm(saved, new SetupDraft(), open));       // nothing changed
        // a fact the code choice reads chosen and not saved: confirm again
        var four = Draft((Marks.StoriesAboveGradePlane, "4"));
        var changed = Checked(four);
        Assert.True(SetupSummary.BooksNeedConfirm(changed, four, open));
        // confirmed with the facts as they are: no longer
        open.Add(SetupSummary.ConfirmedKey(changed, four));
        Assert.False(SetupSummary.BooksNeedConfirm(changed, four, open));
        // changed again after that: asked again
        var five = Draft((Marks.StoriesAboveGradePlane, "5"));
        Assert.True(SetupSummary.BooksNeedConfirm(Checked(five), five, open));
        // the saved value chosen again changes nothing: never asks (review round 1 of part 1)
        var same = Draft((Marks.StoriesAboveGradePlane, "3"), (Marks.Use, "multiple_family"));
        Assert.False(SetupSummary.BooksNeedConfirm(Checked(same), same, new HashSet<string>(StringComparer.Ordinal)));
        // a fact that doesn't decide the code books (corner lot) never asks
        var corner = Draft((Marks.CornerLot, "Yes"));
        Assert.False(SetupSummary.BooksNeedConfirm(Checked(corner), corner, open));
        // changed in Revit since the last check decided the code: asked too
        Assert.True(SetupSummary.BooksNeedConfirm(saved with { DecidingChangedSince = true }, new SetupDraft(), open));
        // a first setup (no check kept) walks through the books in order: never asked to confirm them again
        var fresh = new HashSet<string>(StringComparer.Ordinal);
        Assert.False(SetupSummary.BooksNeedConfirm(SetupScreen.Build(Model(Saved(AllFive)), [], Options, four), four, fresh));
        Assert.False(SetupScreen.Build(Model(Saved(AllFive)), [], Options).CheckedBefore);
        Assert.True(saved.CheckedBefore);
    }

    [Fact]
    public void A_change_in_revit_counts_only_when_a_check_decided_the_code()
    {
        var model = Model(Saved(AllFive));
        Assert.False(SetupScreen.Build(model, [], Options, decidingChangedSince: true).DecidingChangedSince);
        var decided = new WhichCode("building", "2025 Building Code of New York State (BCNYS)", "R-2", null, []);
        Assert.True(SetupScreen.Build(model, [], Options, checkedUnder: decided, decidingChangedSince: true).DecidingChangedSince);
        Assert.False(SetupScreen.Build(model, [], Options, checkedUnder: decided, decidingChangedSince: false).DecidingChangedSince);
    }

    // ---- Forget: an unsaved choice taken back ---------------------------------------------------------------------

    [Fact]
    public void Forget_takes_back_only_the_choice_not_saved()
    {
        var model = Model(Saved((Marks.SprinklerSystem, "None")));
        var draft = Draft((Marks.SprinklerSystem, "NFPA 13"), (Marks.CornerLot, "Yes"));
        draft.Forget(Marks.SprinklerSystem);
        Assert.Null(draft.Chosen(Marks.SprinklerSystem));
        Assert.Equal("Yes", draft.Chosen(Marks.CornerLot));                             // the other choice kept
        var field = SetupScreen.Build(model, [], Options, draft).Fields.Single(f => f.Mark == Marks.SprinklerSystem);
        Assert.Equal("None", field.Current);                                            // what Project Information holds, untouched
        Assert.Empty(draft.Writes([field]).Writes);                                     // and nothing to write over it
        // the form's handler takes it back and draws the form again
        var flow = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "SetupFlow.cs")).Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Contains("Forget = mark =>\n        {\n            Draft.Forget(mark);\n            Redraw(\"forget\");\n        },", flow, StringComparison.Ordinal);
    }

    // ---- the contract ------------------------------------------------------------------------------------------------

    [Fact]
    public void Every_screen_draws_through_the_one_step_contract()
    {
        var contract = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "SetupStep.cs"));
        foreach (var member in new[] { "string Name { get; }", "string Question { get; }", "W.UIElement Body();", "string SummaryLine { get; }", "bool NeedsConfirm { get; }" })
            Assert.Contains(member, contract, StringComparison.Ordinal);
        foreach (var (file, page) in new[] { ("ProjectStep.cs", "Project"), ("CodeBooksStep.cs", "CodeBooks"), ("RoomsStep.cs", "Rooms"), ("MoreFactsStep.cs", "MoreFacts") })
        {
            var step = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", file));
            Assert.Contains(": ISetupStep", step, StringComparison.Ordinal);
            Assert.Contains($"SetupPages.Name(SetupPage.{page})", step, StringComparison.Ordinal);
            Assert.Contains($"SetupPages.Question(SetupPage.{page})", step, StringComparison.Ordinal);
        }
        Assert.All(Env.SetupUiFiles, f => Assert.True(File.Exists(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", f)), f));
    }
}
