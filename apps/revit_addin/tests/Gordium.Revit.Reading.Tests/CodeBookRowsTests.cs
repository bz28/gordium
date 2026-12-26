using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Linear GOD-21, Setup's code books screen (CodeBookRows): each book Gordium checks is ticked from the
/// building's facts with its reason, by the law's own words the worker sends (each law's scope and runs_for); a book that
/// doesn't apply is shown unticked but stays chosen (the check still decides); only the architect's own untick leaves a
/// book out, and it then says "left out by you, not checked" and is sent left out, so it can never pass. The one book
/// ticked by hand is the Building Code for a house (R101.2's exception), which writes Follows the Building Code. Every
/// building of the law's kinds: apartments, a house, a townhouse, new and existing work, and facts still blank.</summary>
public sealed class CodeBookRowsTests
{
    private const string Ithaca = "regulations/jurisdictions/new_york/ithaca_city";
    private const string Zoning = "zoning";
    private const string RC = "new_york/new_york_state";
    private const string BC = "new_york/new_york_state_building";
    private const string EB = "new_york/new_york_state_existing_building";

    private static CodeInForce Book(string title, string? key, string covers, string? scope = null, string? runsFor = null,
                                    string? part = "19 NYCRR Part 1220") =>
        new(title, "New York State", part, covers, key is null ? "not_yet" : "checks_part", key is null ? null : "Egress", null)
        { Key = key, Scope = scope, RunsFor = runsFor, Edition = key is null ? null : "2025" };

    /// <summary>The City of Ithaca's list as the worker sends it (codes_in_force.codes), its scope words included.</summary>
    private static readonly IReadOnlyList<CodeInForce> IthacaCodes =
    [
        Book("City of Ithaca Code, Chapter 325 Zoning", Zoning, "Every lot in City of Ithaca: what may be built where", part: null),
        Book("2025 Residential Code of New York State (RCNYS)", RC, "Detached one- and two-family houses (R101.2)", scope: "residential_code"),
        Book("2025 Building Code of New York State (BCNYS)", BC, "Every building the Residential Code doesn't cover (101.2)", scope: "building_code",
             part: "19 NYCRR Part 1221"),
        Book("2025 Plumbing Code of New York State (PCNYS)", null, "Plumbing systems and fixtures"),
        Book("2025 Existing Building Code of New York State (EBCNYS)", EB, "Work on an existing building", runsFor: "existing_building_work",
             part: "19 NYCRR Part 1227"),
        Book("2025 Fire Code of New York State (FCNYS)", null, "Fire prevention"),
    ];

    private static readonly IReadOnlyList<string> BuildingCodeUses = ["multiple_family", "dormitory", "restaurant_or_tavern"];

    private static PlaceOptions Options() =>
        new([], [("one_family_detached", "One-family dwelling, detached"), ("one_family_attached", "Townhouse unit"),
                 ("two_family", "Two-family dwelling"), ("multiple_family", "Apartments"), ("dormitory", "Dormitory"),
                 ("restaurant_or_tavern", "Restaurant or tavern")],
            new Dictionary<string, IReadOnlyList<UseChoice>>())
        { Place = PlaceInfo.Ithaca, Codes = IthacaCodes, BuildingCodeUses = BuildingCodeUses };

    private static RevitModel Model(string? use, string? work, bool? follows = null, string? books = null, string? edition = null,
                                    IReadOnlyDictionary<MarkDefinition, MarkValue>? saved = null)
    {
        var marks = new Dictionary<Guid, MarkValue> { [Marks.Address.Guid] = new(true, Text: "408 Franklin St, Ithaca, NY 14850") };
        foreach (var (m, v) in saved ?? new Dictionary<MarkDefinition, MarkValue>())
            marks[m.Guid] = v;
        if (use is not null)
            marks[Marks.Use.Guid] = new(true, Text: use);
        if (work is not null)
            marks[Marks.ProjectWork.Guid] = new(true, Text: work);
        if (follows is { } f)
            marks[Marks.FollowsBuildingCode.Guid] = new(true, f ? 1 : 0);
        if (books is not null)
            marks[Marks.CodeBooks.Guid] = new(true, Text: books);
        if (edition is not null)
            marks[Marks.CodeEdition.Guid] = new(true, Text: edition);
        return new RevitModel { Document = "b.rvt", ProjectMarks = marks };
    }

    // as SetupFlow.CheckedUnder does: the last check's decision is set aside once the draft chose a fact it reads
    private static SetupScreen Screen(RevitModel model, SetupDraft? draft = null, WhichCode? checkedUnder = null) =>
        SetupScreen.Build(model, [], Options(), draft, checkedUnder: checkedUnder,
                          decidingChangedSince: draft is not null && GoverningCode.StaleFacts.Any(draft.Chose));

    private static Dictionary<string, CodeBookRow> Rows(SetupScreen screen, SetupDraft? draft = null) =>
        CodeBookRows.Of(screen, draft ?? new SetupDraft()).ToDictionary(r => r.Book.Key!);

    private static HashSet<string> Ticked(Dictionary<string, CodeBookRow> rows) => [.. rows.Where(r => r.Value.Ticked).Select(r => r.Key)];

    // ---- the bug seen live: a new R-2 building ticked the Residential and Existing Building codes --------------------

    [Fact]
    public void A_new_apartment_building_ticks_zoning_and_the_Building_Code_only()
    {
        var rows = Rows(Screen(Model("multiple_family", "New building")));
        Assert.Equal(new HashSet<string> { Zoning, BC }, Ticked(rows));
        Assert.Equal(BookApplies.No, rows[RC].Applies);
        Assert.Equal(BookApplies.No, rows[EB].Applies);
        Assert.Equal("Apartments: not a 1–2 family house or townhouse (R101.2)", rows[BC].Reason);
        Assert.Equal("Only 1–2 family houses and townhouses, 3 stories or fewer (R101.2)", rows[RC].Reason);
        Assert.Equal("New work: no existing building to alter", rows[EB].Reason);
        Assert.Equal("Every lot in City of Ithaca", rows[Zoning].Reason);
        // neither book shown unticked is left out: both stay chosen, so if the check decides otherwise they still run
        Assert.All(rows.Values, r => Assert.False(r.LeftOut));
        Assert.Null(CodeBookTicks.Sent(Screen(Model("multiple_family", "New building")).BooksHeld, Ithaca, null));
        // and neither can be ticked by hand (the check wouldn't run it): nothing to click
        Assert.False(CodeBookRows.CanTick(rows[RC]));
        Assert.False(CodeBookRows.CanTick(rows[EB]));
        Assert.Empty(CodeBookRows.Click(Screen(Model("multiple_family", "New building")), new SetupDraft(), rows[RC], true));
        // the summary row says the same books, never the Residential Code chosen-but-not-applying
        Assert.Equal("City of Ithaca Code, Chapter 325 Zoning · 2025 Building Code of New York State (BCNYS)",
                     SetupSummary.BooksLine(Screen(Model("multiple_family", "New building")), new SetupDraft()));
    }

    // the summary row reads the same rows as the step (one source): work on an existing building names the Existing
    // Building Code where it runs, and says the check decides it while the code isn't decided (coordinator, GOD-21)
    [Fact]
    public void The_summary_row_names_the_Existing_Building_Code_for_work_on_an_existing_building()
    {
        Assert.Equal("City of Ithaca Code, Chapter 325 Zoning · 2025 Building Code of New York State (BCNYS) · 2025 Existing Building Code of New York State (EBCNYS)",
                     SetupSummary.BooksLine(Screen(Model("multiple_family", "Existing building work")), null));
        Assert.Equal("City of Ithaca Code, Chapter 325 Zoning · the state code, decided at the check · 2025 Existing Building Code of New York State (EBCNYS), decided at the check",
                     SetupSummary.BooksLine(Screen(Model("one_family_detached", "Existing building work")), null));
        // a house the last check put under the Residential Code: its work goes by Appendix BO, never the EBCNYS
        var rc = new WhichCode("residential_code", "2025 Residential Code of New York State", "A house (R101.2)", null, []);
        Assert.Equal("City of Ithaca Code, Chapter 325 Zoning · 2025 Residential Code of New York State (RCNYS)",
                     SetupSummary.BooksLine(Screen(Model("one_family_detached", "Existing building work"), checkedUnder: rc), null));
        // new work: never the Existing Building Code
        Assert.DoesNotContain("Existing", SetupSummary.BooksLine(Screen(Model("multiple_family", "New building")), null), StringComparison.Ordinal);
        // the EBCNYS left out by the architect: not named
        var draft = new SetupDraft();
        var model = Model("multiple_family", "Existing building work");
        var screen = Screen(model, draft);
        var off = Assert.Single(CodeBookRows.Click(screen, draft, Rows(screen, draft)[EB], false));
        draft.Choose(off.Mark, off.Value);
        Assert.Equal("City of Ithaca Code, Chapter 325 Zoning · 2025 Building Code of New York State (BCNYS)", SetupSummary.BooksLine(Screen(model, draft), draft));
    }

    // final review of GOD-21 PR 2: each book's row says which part Gordium checks, in the worker's words
    [Fact]
    public void Each_book_says_which_part_Gordium_checks()
    {
        Assert.Equal("Gordium checks: Egress", CodeBookRows.ChecksWords(IthacaCodes.Single(c => c.Key == BC)));
        Assert.Equal("Gordium checks: its rules", CodeBookRows.ChecksWords(IthacaCodes.Single(c => c.Key == BC) with { CheckedPart = null }));
    }

    // skeptic of the one-source change: a current worker's state law with no scope runs for every building (egress
    // runs a law with no scope), so the summary names it, never folds it into the two codes R101.2 decides between
    [Fact]
    public void A_state_law_for_every_building_is_named_on_the_summary_row()
    {
        var fire = Book("2025 Fire Code of New York State (FCNYS)", "new_york/new_york_state_fire", "Every building", part: "19 NYCRR Part 1225");
        var options = Options() with { Codes = [.. IthacaCodes.Where(c => c.Key is not null), fire] };
        var screen = SetupScreen.Build(Model("multiple_family", "New building"), [], options);
        Assert.Equal("City of Ithaca Code, Chapter 325 Zoning · 2025 Building Code of New York State (BCNYS) · 2025 Fire Code of New York State (FCNYS)",
                     SetupSummary.BooksLine(screen, null));
    }

    [Fact]
    public void Existing_work_on_an_apartment_building_ticks_the_Existing_Building_Code_too()
    {
        var rows = Rows(Screen(Model("multiple_family", "Existing building work")));
        Assert.Equal(new HashSet<string> { Zoning, BC, EB }, Ticked(rows));
        Assert.Equal("Work on an existing building (EBCNYS 101.2)", rows[EB].Reason);
    }

    [Fact]
    public void Work_not_answered_yet_never_ticks_the_Existing_Building_Code()
    {
        // the check runs it only where existing work is stated (existing_work.runs): blank is not ticked, and said why
        var rows = Rows(Screen(Model("multiple_family", null)));
        Assert.False(rows[EB].Ticked);
        Assert.Equal("Only for work on an existing building: new or existing isn't answered yet", rows[EB].Reason);
    }

    // ---- a house, a townhouse: the check decides, unless the last check did ----------------------------------------

    [Theory]
    [InlineData("one_family_detached")]
    [InlineData("one_family_attached")]
    [InlineData("two_family")]
    [InlineData(null)]
    public void A_dwelling_R101_2_may_cover_is_decided_at_the_check_and_both_codes_stay_ticked(string? use)
    {
        var rows = Rows(Screen(Model(use, "New building")));
        Assert.Equal(BookApplies.AtCheck, rows[RC].Applies);
        Assert.Equal(BookApplies.AtCheck, rows[BC].Applies);
        Assert.True(rows[RC].Ticked && rows[BC].Ticked);
        Assert.EndsWith("decided at the check", rows[RC].Reason, StringComparison.Ordinal);
        Assert.False(rows[EB].Ticked);
    }

    [Fact]
    public void A_house_the_last_check_put_under_the_Residential_Code_unticks_the_Building_Code_which_alone_is_ticked_by_hand()
    {
        var model = Model("one_family_detached", "New building");
        var rc = new WhichCode("residential_code", "2025 Residential Code of New York State",
                               "A detached one-family dwelling, 2 stories above grade plane (R101.2)", null, []);
        var screen = Screen(model, checkedUnder: rc);
        var rows = Rows(screen);
        Assert.Equal(new HashSet<string> { Zoning, RC }, Ticked(rows));
        Assert.Equal("The last check: a detached one-family dwelling, 2 stories above grade plane (R101.2)", rows[RC].Reason);
        Assert.Equal("The last check found the Residential Code governs (R101.2)", rows[BC].Reason);
        // the Building Code's tick is R101.2's exception: it writes Follows the Building Code, never a code book choice
        Assert.True(rows[BC].Override);
        Assert.True(CodeBookRows.CanTick(rows[BC]));
        Assert.Equal([(Marks.FollowsBuildingCode, "Yes")], CodeBookRows.Click(screen, new SetupDraft(), rows[BC], true));
        Assert.False(rows[RC].Override);
        // the exception taken: the Building Code governs it, the Residential Code doesn't, and unticking takes it back
        var draft = new SetupDraft();
        draft.Choose(Marks.FollowsBuildingCode, "Yes");
        var chosen = Screen(model, draft, rc);
        var after = Rows(chosen, draft);
        Assert.Equal(new HashSet<string> { Zoning, BC }, Ticked(after));
        Assert.Equal("You chose the Building Code for this house (R101.2 exception)", after[BC].Reason);
        Assert.Equal("You chose the Building Code instead (R101.2 exception)", after[RC].Reason);
        Assert.Equal([(Marks.FollowsBuildingCode, "No")], CodeBookRows.Click(chosen, draft, after[BC], false));
    }

    [Fact]
    public void The_exception_is_offered_while_the_check_decides_but_never_for_a_use_the_Building_Code_already_covers()
    {
        var house = Screen(Model("one_family_detached", "New building"));
        Assert.True(CodeBookRows.OffersOverride(house, Rows(house)[BC]));
        var flats = Screen(Model("multiple_family", "New building"));
        Assert.All(Rows(flats).Values, r => Assert.False(CodeBookRows.OffersOverride(flats, r)));
        Assert.All(Rows(flats).Values, r => Assert.False(r.Override));      // never a weaker code by a click
    }

    [Fact]
    public void Existing_work_on_a_house_under_the_Residential_Code_isnt_the_Existing_Building_Codes()
    {
        var rc = new WhichCode("residential_code", "2025 Residential Code of New York State", "A house (R101.2)", null, []);
        var rows = Rows(Screen(Model("one_family_detached", "Existing building work"), checkedUnder: rc));
        Assert.False(rows[EB].Ticked);
        Assert.Equal("A house: its existing-building work is checked under the Residential Code (Appendix BO)", rows[EB].Reason);
        // while the check still decides the code, it may run: ticked
        var open = Rows(Screen(Model("one_family_detached", "Existing building work")));
        Assert.Equal(BookApplies.AtCheck, open[EB].Applies);
        Assert.True(open[EB].Ticked);
    }

    // review round 1 of GOD-21 PR 2: the exception's link wrote only Follows the Building Code, so a Building Code
    // left out governed while it stayed left out (the check then ran none of it); it is the tick's own choice now
    [Fact]
    public void Choosing_the_Building_Code_for_a_house_puts_it_back_when_it_was_left_out()
    {
        var model = Model("one_family_detached", "New building");
        var draft = new SetupDraft();
        var screen = Screen(model, draft);
        var untick = Assert.Single(CodeBookRows.Click(screen, draft, Rows(screen, draft)[BC], false));
        draft.Choose(untick.Mark, untick.Value);
        var left = Screen(model, draft);
        var bc = Rows(left, draft)[BC];
        Assert.True(bc.SaysLeftOut);
        var choices = CodeBookRows.BuildingCode(left, draft, bc);
        Assert.Equal((Marks.FollowsBuildingCode, "Yes"), choices[0]);
        var back = Assert.Single(choices, c => c.Mark == Marks.CodeBooks);
        Assert.Contains(BC, CodeBookTicks.Sent(back.Value, Ithaca, [Zoning, RC, BC, EB]) ?? [Zoning, RC, BC, EB]);
        // a Building Code not left out: the choice alone
        var fresh = new SetupDraft();
        var whole = Screen(model, fresh);
        Assert.Equal([(Marks.FollowsBuildingCode, "Yes")], CodeBookRows.BuildingCode(whole, fresh, Rows(whole, fresh)[BC]));
    }

    // ---- unticking: left out by you, never a pass -------------------------------------------------------------------

    [Fact]
    public void A_book_that_applies_unticked_is_left_out_by_you_and_sent_left_out()
    {
        var model = Model("multiple_family", "New building");
        var draft = new SetupDraft();
        var screen = Screen(model, draft);
        var rows = Rows(screen, draft);
        var click = Assert.Single(CodeBookRows.Click(screen, draft, rows[BC], false));
        Assert.Equal(Marks.CodeBooks, click.Mark);
        draft.Choose(click.Mark, click.Value);
        var after = Rows(Screen(model, draft), draft);
        Assert.True(after[BC].SaysLeftOut);
        Assert.False(after[BC].Ticked);
        Assert.Equal("Left out by you, not checked", CodeBookRows.LeftOutWords);
        // what the check is sent leaves it out (the worker then runs none of its rules and says "left out by you, not
        // checked": design_checker/code_books.py), and the books that don't apply stay chosen
        var sent = CodeBookTicks.Sent(click.Value, Ithaca, [Zoning, RC, BC, EB]);
        Assert.NotNull(sent);
        Assert.DoesNotContain(BC, sent!);
        Assert.Contains(RC, sent!);
        Assert.Contains(EB, sent!);
        // the summary row names only the books that run (PR 1's reviewed wording): the left-out book is not among them
        Assert.Equal("City of Ithaca Code, Chapter 325 Zoning", SetupSummary.BooksLine(Screen(model, draft), draft));
        // ticked again: back in
        var back = Assert.Single(CodeBookRows.Click(Screen(model, draft), draft, after[BC], true));
        draft.Choose(back.Mark, back.Value);
        Assert.True(Rows(Screen(model, draft), draft)[BC].Ticked);
    }

    [Fact]
    public void A_book_left_out_is_sent_left_out_by_the_project_facts_the_check_reads()
    {
        var text = SavedBooks.Write(Ithaca, [Zoning, RC, EB]);
        var plain = Model("multiple_family", "New building", books: text);
        // the City found for the address and saved (ProjectFacts sends the books only for the place sent)
        var model = plain with
        {
            ProjectMarks = new Dictionary<Guid, MarkValue>(plain.ProjectMarks)
            {
                [Marks.Place.Guid] = new(true, Text: SavedPlace.Write(Ithaca, "408 Franklin St, Ithaca, NY 14850")),
            },
        };
        var read = ProjectFacts.Read(model, PlaceInfo.Ithaca);
        Assert.Equal([Zoning, RC, EB], read.Facts["code_books"]!.AsArray().Select(n => (string?)n));
        var rows = Rows(Screen(model));
        Assert.True(rows[BC].SaysLeftOut);
    }

    [Fact]
    public void The_last_book_that_applies_can_never_be_unticked()
    {
        // zoning left out already: the Building Code is the only book that runs, and stays ticked
        var model = Model("multiple_family", "New building", books: SavedBooks.Write(Ithaca, [RC, BC, EB]));
        var screen = Screen(model);
        var rows = CodeBookRows.Of(screen, new SetupDraft());
        var bc = rows.Single(r => r.Book.Key == BC);
        Assert.False(CodeBookRows.CanUntick(rows, bc));
        Assert.Empty(CodeBookRows.Click(screen, new SetupDraft(), bc, false));
        // ... though the Residential and Existing Building codes are still chosen (they don't apply: never counted)
        Assert.True(CodeBookRows.CanUntick(CodeBookRows.Of(Screen(Model("multiple_family", "New building")), new SetupDraft()),
                                           Rows(Screen(Model("multiple_family", "New building")))[BC]));
    }

    // review round 2 of GOD-21 PR 2: the guard counted the codes "decided at the check" as applying, so Zoning and the
    // Residential Code could be unticked, leaving the Building Code alone; a house then ran no book at all
    [Fact]
    public void A_book_decided_at_the_check_never_stands_alone_for_the_books_that_run()
    {
        var model = Model("one_family_detached", "New building");
        var draft = new SetupDraft();
        var screen = Screen(model, draft);
        var rows = Rows(screen, draft);
        Assert.Equal(BookApplies.AtCheck, rows[RC].Applies);
        Assert.Equal(BookApplies.AtCheck, rows[BC].Applies);
        // Zoning ticked (it surely applies): either code may be left out
        Assert.True(CodeBookRows.CanUntick([.. rows.Values], rows[RC]));
        Assert.True(CodeBookRows.CanUntick([.. rows.Values], rows[BC]));
        // Zoning may go too while both codes the check decides between stay ticked (whichever it decides runs)
        Assert.True(CodeBookRows.CanUntick([.. rows.Values], rows[Zoning]));
        var off = Assert.Single(CodeBookRows.Click(screen, draft, rows[Zoning], false));
        draft.Choose(off.Mark, off.Value);
        var after = Screen(model, draft);
        var left = CodeBookRows.Of(after, draft);
        // ... and then neither code may be left out: the other might not run
        Assert.False(CodeBookRows.CanUntick(left, left.Single(r => r.Book.Key == RC)));
        Assert.False(CodeBookRows.CanUntick(left, left.Single(r => r.Book.Key == BC)));
        Assert.Equal(CodeBookRows.LastOne, CodeBookRows.KeptWords(left, left.Single(r => r.Book.Key == RC)));   // Zoning can be ticked back
    }

    [Fact]
    public void The_only_book_that_applies_says_it_cant_be_left_out_when_no_other_can_be_ticked()
    {
        var model = Model("multiple_family", "New building");
        var rows = CodeBookRows.Of(Screen(model), new SetupDraft()).Where(r => r.Book.Key != Zoning).ToList();
        var bc = rows.Single(r => r.Book.Key == BC);
        Assert.False(CodeBookRows.CanUntick(rows, bc));
        Assert.Equal(CodeBookRows.OnlyOne, CodeBookRows.KeptWords(rows, bc));
    }

    // review round 3: with no zoning row (a state-wide place) and the code still decided at the check, both codes stay
    // ticked, and neither is "the only book that applies"
    [Fact]
    public void Two_codes_the_check_decides_between_say_so_when_neither_can_come_off()
    {
        var rows = CodeBookRows.Of(Screen(Model("one_family_detached", "New building")), new SetupDraft())
                               .Where(r => r.Book.Key != Zoning).ToList();
        var rc = rows.Single(r => r.Book.Key == RC);
        Assert.Equal(BookApplies.AtCheck, rc.Applies);
        Assert.False(CodeBookRows.CanUntick(rows, rc));
        Assert.Equal(CodeBookRows.BothAtCheck, CodeBookRows.KeptWords(rows, rc));
        // review round 4: the last check decided the Residential Code at a place with no zoning; the Building Code's
        // override can be ticked, but it changes the code, never frees this one: "the only code book that applies"
        var rcDecided = new WhichCode("residential_code", "2025 Residential Code of New York State", "A house (R101.2)", null, []);
        var decided = CodeBookRows.Of(Screen(Model("one_family_detached", "New building"), checkedUnder: rcDecided), new SetupDraft())
                                  .Where(r => r.Book.Key != Zoning).ToList();
        var only = decided.Single(r => r.Book.Key == RC);
        Assert.True(decided.Single(r => r.Book.Key == BC).Override);
        Assert.False(CodeBookRows.CanUntick(decided, only));
        Assert.Equal(CodeBookRows.OnlyOne, CodeBookRows.KeptWords(decided, only));
        // a book that doesn't apply points to step 1, never to a fold that no longer exists (Ben's walkthrough, 2026-12-19)
        Assert.Contains("step 1", CodeBookRows.NotApplies, StringComparison.Ordinal);
        Assert.DoesNotContain("The facts that decide it", CodeBookRows.NotApplies, StringComparison.Ordinal);
    }

    [Fact]
    public void The_books_in_force_Gordium_doesnt_check_are_listed_apart_and_never_take_a_tick()
    {
        var screen = Screen(Model("multiple_family", "New building"));
        Assert.Equal(["2025 Plumbing Code of New York State (PCNYS)", "2025 Fire Code of New York State (FCNYS)"],
                     CodeBookRows.NotYet(screen).Select(c => c.Title));
        Assert.DoesNotContain(CodeBookRows.Of(screen, new SetupDraft()), r => r.Book.Key is null);
        // no place decided yet: nothing listed for it
        var nowhere = new SetupScreen("building", [], [], [], []) { Codes = IthacaCodes };
        Assert.Empty(CodeBookRows.NotYet(nowhere));
        Assert.Empty(CodeBookRows.Of(nowhere, new SetupDraft()));
    }

    [Fact]
    public void A_worker_that_sends_no_scope_shows_every_book_ticked_never_one_ticked_off_by_a_guess()
    {
        var old = IthacaCodes.Select(c => c with { Scope = null, RunsFor = null }).ToList();
        var options = Options() with { Codes = old };
        var screen = SetupScreen.Build(Model("multiple_family", "New building"), [], options);
        Assert.All(CodeBookRows.Of(screen, new SetupDraft()), r => Assert.True(r.Ticked));
    }

    [Theory]
    [InlineData("2025 Building Code of New York State (BCNYS)", "BCNYS")]
    [InlineData("City of Ithaca Code, Chapter 325 Zoning", "City of Ithaca Code, Chapter 325 Zoning")]
    [InlineData("Energy Conservation Construction Code of New York State", "Energy Conservation Construction Code of New York State")]
    public void A_books_short_name_is_its_letters(string title, string shortName) => Assert.Equal(shortName, CodeBookRows.ShortName(title));

    // ---- GOD-21's redesign (Ben, 2026-12-19): names, the Add list's editions, the results' coverage line, the facts asked ----

    [Fact]
    public void A_book_is_named_by_the_datas_short_name_with_its_edition_else_its_results_heading_else_its_title()
    {
        var bc = IthacaCodes.First(c => c.Key == BC) with { Short = "NY Building Code" };
        Assert.Equal("NY Building Code 2025", CodeBookRows.Name(bc));
        // an earlier edition chosen: the book said by that year, never as the edition Gordium checks
        Assert.Equal("NY Building Code 2020", CodeBookRows.Name(bc, "2020"));
        // no short name: the results heading's book, its own year replaced by the earlier one
        var headed = IthacaCodes.First(c => c.Key == BC) with { CheckedPart = "Egress (NY State Building Code 2025)" };
        Assert.Equal("NY State Building Code 2025", CodeBookRows.Name(headed));
        Assert.Equal("NY State Building Code 2020", CodeBookRows.Name(headed, "2020"));
        // a place's own law takes no edition; one Gordium doesn't check is its short name alone
        Assert.Equal("Ithaca Zoning (Ch. 325)", CodeBookRows.Name(IthacaCodes[0] with { Short = "Ithaca Zoning (Ch. 325)", Edition = "2026" }));
        Assert.Equal("plumbing", CodeBookRows.Name(IthacaCodes.First(c => c.Title.Contains("Plumbing")) with { Short = "plumbing" }));
        Assert.Equal("2025 Fire Code of New York State (FCNYS)", CodeBookRows.Name(IthacaCodes.First(c => c.Title.Contains("Fire"))));
    }

    [Fact]
    public void The_results_coverage_line_names_only_the_books_the_check_ran_and_every_book_in_force_it_doesnt_check()
    {
        var codes = IthacaCodes.Select(c => c with
        {
            Short = c.Key switch { Zoning => "Ithaca Zoning (Ch. 325)", BC => "NY Building Code", RC => "NY Residential Code", _ => c.Key is null ? c.Title[5..c.Title.IndexOf(" Code", StringComparison.Ordinal)].ToLowerInvariant() : null },
            CheckedPart = c.Key is Zoning ? "Zoning: the rules of the lot's district" : c.CheckedPart is null ? null : "Egress (NY State Building Code 2025)",
        }).ToList();
        var line = CodeBookRows.CoverageLine([(Zoning, "Zoning"), (BC, "2025 Building Code of New York State (BCNYS)")], codes);
        Assert.Equal("Checked: Ithaca Zoning (Ch. 325), NY Building Code 2025 (egress) · Not checked: plumbing, fire", line);
        // the Residential Code didn't run: never said checked
        Assert.DoesNotContain("Residential", line, StringComparison.Ordinal);
        // a book the codes list doesn't hold is said by the answer's own title; an answer naming no book says nothing
        Assert.StartsWith("Checked: Some Book", CodeBookRows.CoverageLine([("x", "Some Book")], null), StringComparison.Ordinal);
        Assert.Null(CodeBookRows.CoverageLine([], codes));
        // a book the architect left out is said not checked, by them, ahead of those Gordium doesn't check
        Assert.Equal("Checked: NY Building Code 2025 (egress) · Not checked: Ithaca Zoning (Ch. 325) (left out by you), plumbing, fire",
                     CodeBookRows.CoverageLine([(BC, "BCNYS")], codes, [(Zoning, "Zoning")]));
    }

    /// <summary>GOD-31: a book goes under Checked only if its law ran. Egress waiting on the rooms (its law's own
    /// "…waiting" line, rule "—") is said under Not checked with why; a law that ran stays under Checked.</summary>
    [Fact]
    public void A_book_whose_law_didnt_run_is_said_not_checked_with_why_and_one_that_ran_stays_checked()
    {
        var codes = IthacaCodes.Select(c => c with
        {
            Short = c.Key switch { Zoning => "Ithaca Zoning (Ch. 325)", BC => "NY Building Code", RC => "NY Residential Code", _ => c.Key is null ? c.Title[5..c.Title.IndexOf(" Code", StringComparison.Ordinal)].ToLowerInvariant() : null },
            CheckedPart = c.Key is Zoning ? "Zoning: the rules of the lot's district" : c.CheckedPart is null ? null : "Egress (NY State Building Code 2025)",
        }).ToList();
        System.Text.Json.Nodes.JsonObject Law(string id, string status, string? waiting = null)
        {
            var item = UxAnswers.Item(id, status);
            item["law_key"] = BC;
            if (waiting is not null)
                item["waiting"] = waiting;
            return item;
        }
        System.Text.Json.Nodes.JsonObject Zoned() => CalmPaneTests.In("zoning", UxAnswers.Item("z1", "complies"));   // a node has one parent: a new one each answer
        // egress waiting on the rooms: its own line, no rule of its own, and none of its rules ran
        var waits = Law("egress.waiting", "not_checked", "no rooms drawn yet");
        waits["rule"] = "—";
        var down = CodeBookRun.DownOf(CalmPaneTests.Answer("needs_review", Zoned(), waits));
        Assert.Equal("no rooms drawn yet", Assert.Single(down, d => d.Key == BC).Value);
        Assert.DoesNotContain(Zoning, down.Keys);
        var ran = new List<(string, string)> { (Zoning, "Zoning"), (BC, "2025 Building Code of New York State (BCNYS)") };
        var line = CodeBookRows.CoverageLine(ran, codes, null, down);
        Assert.Equal("Checked: Ithaca Zoning (Ch. 325) · Not checked: NY Building Code 2025 (egress didn't run: no rooms drawn yet), plumbing, fire", line);
        Assert.DoesNotContain("Checked: Ithaca Zoning (Ch. 325), NY Building Code", line, StringComparison.Ordinal);
        // its rules refused (python -m rule_format): not run either, said so
        var refused = Law("egress.rules", "needs_review");
        refused["rule"] = "—";
        Assert.Equal(CodeBookRun.RulesNotUsed, CodeBookRun.DownOf(CalmPaneTests.Answer("needs_review", Zoned(), refused))[BC]);
        // its rules unused for a reason with something to do (PR #653): the line says what, not "couldn't be used"
        foreach (var words in new[] { "Gordium's files changed after it started; close and reopen Revit or Rhino to check with them",
                                      "its rules are being re-validated; run the check again in a few minutes" })
        {
            var told = Law("egress.rules", "needs_review");
            told["rule"] = "—";
            told["down"] = words;
            var downTold = CodeBookRun.DownOf(CalmPaneTests.Answer("needs_review", Zoned(), told));
            Assert.Equal(words, downTold[BC]);
            Assert.Contains($"NY Building Code 2025 (egress didn't run: {words})",
                            CodeBookRows.CoverageLine(ran, codes, null, downTold), StringComparison.Ordinal);
        }
        // the law ran (a rule of it with a result, no line saying it didn't): it stays under Checked
        var ranDown = CodeBookRun.DownOf(CalmPaneTests.Answer("complies", Zoned(), Law("e1", "complies")));
        Assert.Empty(ranDown);
        Assert.Equal("Checked: Ithaca Zoning (Ch. 325), NY Building Code 2025 (egress) · Not checked: plumbing, fire",
                     CodeBookRows.CoverageLine(ran, codes, null, ranDown));
        // review round 1: where the governing code isn't decided both NY laws wait, and the second's line is made its own
        // by its key ("egress.waiting#<key>", design_checker/egress.py); neither is said checked
        var first = Law("egress.waiting", "not_checked", "no rooms drawn yet");
        first["law_key"] = RC;
        first["rule"] = "—";
        var second = Law("egress.waiting#" + BC, "not_checked", "no rooms drawn yet");
        second["rule"] = "—";
        var both = CodeBookRun.DownOf(CalmPaneTests.Answer("needs_review", Zoned(), first, second));
        Assert.Equal([RC, BC], both.Keys.Order(StringComparer.Ordinal).ToArray());
        var twoLine = CodeBookRows.CoverageLine([(Zoning, "Zoning"), (RC, "IRC"), (BC, "BCNYS")], codes, null, both);
        Assert.StartsWith("Checked: Ithaca Zoning (Ch. 325) · Not checked: ", twoLine, StringComparison.Ordinal);
        Assert.Contains("NY Building Code 2025 (egress didn't run: no rooms drawn yet)", twoLine, StringComparison.Ordinal);
        var refusedTwice = Law("egress.rules#" + BC, "needs_review");
        refusedTwice["rule"] = "—";
        Assert.Equal(CodeBookRun.RulesNotUsed, CodeBookRun.DownOf(CalmPaneTests.Answer("needs_review", Zoned(), refusedTwice))[BC]);
        // every book's law down: no "Checked:" with nothing after it
        Assert.Equal("Not checked: NY Building Code 2025 (egress didn't run: no rooms drawn yet), plumbing, fire",
                     CodeBookRows.CoverageLine([(BC, "BCNYS")], codes, null, down));
    }

    [Theory]
    [InlineData("two_family")]
    [InlineData("one_family_attached")]
    public void A_blank_fact_that_decides_the_code_is_asked_and_the_two_codes_wait_on_it_never_ticked_as_decided(string use)
    {
        var screen = Screen(Model(use, "New building"));
        var draft = new SetupDraft();
        var blank = CodeBookRows.BlankDeciding(screen, draft);
        Assert.NotEmpty(blank);
        var asked = CodeBookRows.AskedDeciding(screen, draft).Select(x => x.Mark).ToList();
        Assert.All(blank, f => Assert.Contains(f.Mark, asked));
        // never the exception (the Building Code's row), never a fact step 1 asks
        Assert.DoesNotContain(Marks.FollowsBuildingCode, asked);
        Assert.DoesNotContain(asked, m => screen.Steps.Any(s => s.Field?.Mark == m));
        var rows = Rows(screen);
        Assert.True(CodeBookRows.NeedsAnswer(screen, draft, rows[RC]));
        Assert.True(CodeBookRows.NeedsAnswer(screen, draft, rows[BC]));
        Assert.False(CodeBookRows.NeedsAnswer(screen, draft, rows[Zoning]));
        // the screen draws a book waiting on it half-set, never a confident tick
        Assert.Contains("IsChecked = waits ? null : r.Ticked || added,", Env.SetupUi, StringComparison.Ordinal);
    }

    [Fact]
    public void A_one_family_house_asks_only_what_its_code_reads_and_never_waits_on_a_reading_to_confirm()
    {
        // code_scope.decide reads dwelling units and care for a house, a blank taken as a reading to confirm: shown, never
        // holding the books; a townhouse's, a two-unit dwelling's and a bed and breakfast's facts aren't shown at all
        var screen = Screen(Model("one_family_detached", "New building"));
        var draft = new SetupDraft();
        var asked = CodeBookRows.AskedDeciding(screen, draft).Select(f => f.Mark).ToList();
        Assert.Contains(Marks.DwellingUnits, asked);
        Assert.Contains(Marks.CareFacility, asked);
        Assert.DoesNotContain(Marks.BedAndBreakfast, asked);
        Assert.DoesNotContain(Marks.TownhouseUnits, asked);
        Assert.DoesNotContain(Marks.SeparateMeansOfEgress, asked);
        Assert.Empty(CodeBookRows.BlankDeciding(screen, draft));
        Assert.False(CodeBookRows.NeedsAnswer(screen, draft, Rows(screen)[RC]));
    }

    // ---- review round 2: the facts follow the unit count code_scope.decide reads -----------------------------------

    private static (SetupScreen Screen, SetupDraft Draft) Answered(string use, params (MarkDefinition Mark, string Value)[] facts)
    {
        var draft = new SetupDraft();
        foreach (var (m, v) in facts)
            draft.Choose(m, v);
        return (Screen(Model(use, "New building"), draft), draft);
    }

    private static List<MarkDefinition> Marks_(IReadOnlyList<SetupField> fields) => [.. fields.Select(f => f.Mark)];

    [Theory]
    [InlineData("one_family_detached")]
    [InlineData("one_family_detached_zero_lot_line")]
    public void A_house_with_an_accessory_dwelling_unit_attached_waits_on_a_separate_means_of_egress(string use)
    {
        // decide: the ADU attached makes two dwelling units in one building, R101.2 item 2, a blank egress undecided
        var (screen, draft) = Answered(use, (Marks.AccessoryDwellingUnit, "Yes"), (Marks.AduDetached, "No"));
        Assert.Contains(Marks.SeparateMeansOfEgress, Marks_(CodeBookRows.BlankDeciding(screen, draft)));
        Assert.True(CodeBookRows.NeedsAnswer(screen, draft, Rows(screen, draft)[RC]));
        // detached, it is the house's one unit: nothing to wait on
        var (alone, d2) = Answered(use, (Marks.AccessoryDwellingUnit, "Yes"), (Marks.AduDetached, "Yes"));
        Assert.Empty(CodeBookRows.BlankDeciding(alone, d2));
    }

    [Fact]
    public void A_bed_and_breakfast_with_an_accessory_dwelling_unit_attached_waits_only_on_whether_it_is_R202s()
    {
        // decide reads whether it is R202's bed and breakfast dwelling first (review round 3), then answers an attached ADU
        // by hand before reading any other fact: egress and townhouse units are never waited on
        var (screen, draft) = Answered("bed_and_breakfast_inn", (Marks.AccessoryDwellingUnit, "Yes"), (Marks.AduDetached, "No"));
        Assert.Equal([Marks.BedAndBreakfast], Marks_(CodeBookRows.BlankDeciding(screen, draft)));
        var (yes, d1) = Answered("bed_and_breakfast_inn", (Marks.AccessoryDwellingUnit, "Yes"), (Marks.AduDetached, "No"), (Marks.BedAndBreakfast, "Yes"));
        Assert.Empty(CodeBookRows.BlankDeciding(yes, d1));
        var (plain, d2) = Answered("bed_and_breakfast_inn");
        Assert.Equal([Marks.BedAndBreakfast], Marks_(CodeBookRows.BlankDeciding(plain, d2)));
    }

    [Theory]
    [InlineData(null, new[] { "units" })]
    [InlineData("2", new[] { "egress" })]
    [InlineData("3", new[] { "townhouse" })]
    [InlineData("5", new[] { "townhouse" })]
    public void An_attached_use_waits_on_the_fact_its_unit_count_makes_decide_read(string? units, string[] waits)
    {
        // units blank: decide asks them first; two: a two-family dwelling, its egress decides; three or more: a townhouse
        // only if each is a townhouse unit (and townhouse units Yes of two units is a conflict, never asked for)
        var (screen, draft) = units is null ? Answered("one_family_attached") : Answered("one_family_attached", (Marks.UnitsInAttachedBuilding, units));
        var names = new Dictionary<string, MarkDefinition>
        {
            ["units"] = Marks.UnitsInAttachedBuilding, ["egress"] = Marks.SeparateMeansOfEgress, ["townhouse"] = Marks.TownhouseUnits,
        };
        Assert.Equal(waits.Select(w => names[w]).ToList(), Marks_(CodeBookRows.BlankDeciding(screen, draft)));
    }

    [Theory]
    [InlineData("one_family_detached", "SeparateMeansOfEgress", "No")]
    [InlineData("two_family", "TownhouseUnits", "Yes")]
    [InlineData("one_family_detached", "TownhouseUnits", "Yes")]
    public void An_answer_the_check_reads_as_a_conflict_stays_shown_so_it_can_be_corrected(string use, string mark, string value)
    {
        var m = mark == "TownhouseUnits" ? Marks.TownhouseUnits : Marks.SeparateMeansOfEgress;
        var (blank, d0) = Answered(use);
        Assert.DoesNotContain(m, Marks_(CodeBookRows.AskedDeciding(blank, d0)));
        // saved on the model: shown under the code books, where it can be corrected
        var screen = Screen(Model(use, "New building", saved: new Dictionary<MarkDefinition, MarkValue> { [m] = new(true, value == "Yes" ? 1 : 0) }));
        Assert.Contains(m, Marks_(CodeBookRows.AskedDeciding(screen, new SetupDraft())));
        // typed and not saved yet, for a use where it doesn't decide the code: asked, its answer shown, on step 4, which
        // asks every fact the code books don't draw, so it stays there while typed and nothing else changes (review of #611)
        var (typed, d1) = Answered(use, (m, value));
        Assert.DoesNotContain(m, Marks_(CodeBookRows.AskedDeciding(typed, d1)));
        Assert.DoesNotContain(m, CodeBookRows.AskedUnderBooks(typed, d1));
        var four = MoreFacts.Asked(typed, d1);
        Assert.Contains(m, four.Fields.Select(f => f.Mark));
        Assert.Equal(value, d1.Chosen(m));
    }

    [Fact]
    public void A_fact_step_4_asks_too_moves_under_the_code_books_only_once_saved_never_while_typed()
    {
        // the units of the whole attached building typed on step 4 for a detached house: they stay on step 4 (review round 3)
        var (typed, draft) = Answered("one_family_detached", (Marks.UnitsInAttachedBuilding, "2"));
        Assert.DoesNotContain(Marks.UnitsInAttachedBuilding, Marks_(CodeBookRows.AskedDeciding(typed, draft)));
        Assert.DoesNotContain(Marks.UnitsInAttachedBuilding, CodeBookRows.AskedUnderBooks(typed, draft));
        var saved = Screen(Model("one_family_detached", "New building", saved: new Dictionary<MarkDefinition, MarkValue> { [Marks.UnitsInAttachedBuilding] = new(true, 2) }));
        Assert.Contains(Marks.UnitsInAttachedBuilding, Marks_(CodeBookRows.AskedDeciding(saved, new SetupDraft())));
    }

    [Fact]
    public void With_no_list_of_books_nothing_is_said_asked_under_them_so_step_4_keeps_the_units()
    {
        // the checker not started: the code books screen asks nothing, so no fact is left out of step 4 for it
        var screen = SetupScreen.Build(Model("one_family_attached", "New building"), [], null);
        Assert.Null(screen.Codes);
        Assert.Empty(CodeBookRows.AskedDeciding(screen, new SetupDraft()));
        Assert.Empty(CodeBookRows.BlankDeciding(screen, new SetupDraft()));
        // and step 4 leaves nothing out for it, the facts that decide the code included (review round 4)
        Assert.Empty(CodeBookRows.AskedUnderBooks(screen, null));
        // the summary's More facts line: no number until the list is known (a count made before it, "1 of 94", became
        // "1 of 86" by itself once the list came: never a number that changes with no action of the architect's)
        static int Total(string line) => int.Parse(line.Split(" of ")[1].Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture);
        var listed = Screen(Model("one_family_attached", "New building"));
        Assert.NotEmpty(CodeBookRows.AskedUnderBooks(listed, null));
        Assert.Equal(SetupSummary.MoreWaits, SetupSummary.MoreLine(screen, null));
        Assert.DoesNotMatch(@"\d", SetupSummary.MoreLine(screen, null));
        Assert.Matches(@"^\d+ of \d+ answered · optional$", SetupSummary.MoreLine(listed, null));
        // a list the worker couldn't make is final: every fact counted, as step 4 shows them all
        var failed = screen with { CodesProblem = "The checker couldn't list the code books." };
        Assert.True(Total(SetupSummary.MoreLine(failed, null)) > Total(SetupSummary.MoreLine(listed, null)));
        Assert.Contains("CodeBookRows.AskedUnderBooks(screen, draft)", File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Reading", "MoreFacts.cs")), StringComparison.Ordinal);
    }

    [Fact]
    public void The_units_of_the_attached_building_are_asked_once_under_the_code_books_never_again_on_step_4()
    {
        var (screen, draft) = Answered("one_family_attached");
        Assert.Contains(Marks.UnitsInAttachedBuilding, Marks_(CodeBookRows.AskedDeciding(screen, draft)));
        // step 4's items leave out what the code books ask (MoreFacts.Items, PR 3's list of step 4)
        Assert.DoesNotContain(MoreFacts.Items(screen, draft), i => i.Field.Mark == Marks.UnitsInAttachedBuilding);
        Assert.Contains(Marks.UnitsInAttachedBuilding, CodeBookRows.AskedUnderBooks(screen, draft));
        // and the step's count leaves it out too (T10: the summary row counts MoreFacts.Asked, the one list the step draws)
        Assert.DoesNotContain(Marks.UnitsInAttachedBuilding, MoreFacts.Asked(screen, draft).Fields.Select(f => f.Mark));
        Assert.Contains("MoreFacts.Asked(screen, draft)", File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Reading", "SetupPages.cs")), StringComparison.Ordinal);
    }

    [Fact]
    public void A_fact_answered_stays_asked_so_it_can_be_corrected_and_no_longer_holds_the_books()
    {
        var screen = Screen(Model("two_family", "New building"));
        var first = CodeBookRows.BlankDeciding(screen, new SetupDraft());
        var draft = new SetupDraft();
        foreach (var f in first)
            draft.Choose(f.Mark, f.Kind == FieldKind.Number ? "2" : f.Choices.FirstOrDefault()?.Value ?? "Yes");
        var after = Screen(Model("two_family", "New building"), draft);
        Assert.Empty(CodeBookRows.BlankDeciding(after, draft));
        var asked = CodeBookRows.AskedDeciding(after, draft).Select(f => f.Mark).ToList();
        Assert.All(first, f => Assert.Contains(f.Mark, asked));
        Assert.False(CodeBookRows.NeedsAnswer(after, draft, Rows(after, draft)[RC]));
    }

    [Fact]
    public void A_book_left_out_never_draws_as_waiting_on_an_answer()
    {
        var screen = Screen(Model("two_family", "New building", books: SavedBooks.Write(Ithaca, [Zoning, BC, EB])));
        var rows = Rows(screen);
        Assert.True(rows[RC].LeftOut);
        Assert.False(CodeBookRows.NeedsAnswer(screen, new SetupDraft(), rows[RC]));
    }

    [Theory]
    [InlineData("multiple_family")]
    [InlineData("dormitory")]
    public void A_use_only_the_Building_Code_covers_asks_no_deciding_fact_and_nothing_waits(string use)
    {
        // R101.2 can't apply: no blank fact changes which book is ticked, so none is shown
        var screen = Screen(Model(use, "New building"));
        Assert.Empty(CodeBookRows.AskedDeciding(screen, new SetupDraft()));
        Assert.All(Rows(screen).Values, r => Assert.False(CodeBookRows.NeedsAnswer(screen, new SetupDraft(), r)));
    }

    [Fact]
    public void An_earlier_edition_asks_no_deciding_fact_and_is_kept_as_the_edition_choice_always_was()
    {
        var screen = SetupScreen.Build(Model("one_family_detached", "New building"), [], Options(), edition: EditionChoice.Read("earlier:2020"));
        Assert.True(screen.Edition.Blocked);
        Assert.Empty(CodeBookRows.AskedDeciding(screen, new SetupDraft()));
        // a saved earlier edition is still read and said in one line, never offered (Ben's walkthrough, 2026-12-19);
        // Use 2025 writes the blank the edition list wrote (no stored format changed)
        Assert.Equal("Edition 2020: Gordium has no rules for it, not checked", CodeBookRows.EditionLine(screen.Edition));
        Assert.Equal("Use 2025", CodeBookRows.UseEdition(["2025"]));
        Assert.DoesNotContain("\"earlier:\"", Env.SetupUi, StringComparison.Ordinal);
        Assert.Contains("_do.Edition(\"\");", Env.SetupUi, StringComparison.Ordinal);
    }

    [Fact]
    public void A_book_the_facts_rule_out_can_be_added_by_hand_says_why_and_is_never_sent_as_chosen_or_checked()
    {
        // a new apartment building: the Residential and Existing Building codes don't apply
        var screen = Screen(Model("multiple_family", "New building"));
        var rows = Rows(screen);
        var rc = rows[RC];
        Assert.Equal(BookApplies.No, rc.Applies);
        Assert.Equal("You added this. Only 1–2 family houses and townhouses, 3 stories or fewer (R101.2). The check runs only the codes your answers decide, so it isn't checked.",
                     CodeBookRows.AddedWords(rc));
        // adding it by hand is the form's own state: Gordium: Code books never changes (the check runs what it ran)
        Assert.Contains("_c.Toggle(CodeBookRows.AddedKey(r.Book.Key!));", Env.SetupUi, StringComparison.Ordinal);
        Assert.Contains("var canClick = added || (r.Ticked ? CodeBookRows.CanUntick(rows, r) : true);", Env.SetupUi, StringComparison.Ordinal);
        // the governing code can still be left out only by the architect's untick, said left out (the checker then never
        // says the design complies: design_checker test_any_one_book_left_out_by_the_architect_never_lets_the_design_pass)
        Assert.Equal([(Marks.CodeBooks, SavedBooks.Write(screen.Place!.Jurisdiction!, [Zoning, RC, EB]))],
                     CodeBookRows.Click(screen, new SetupDraft(), rows[BC], false));
    }
}
