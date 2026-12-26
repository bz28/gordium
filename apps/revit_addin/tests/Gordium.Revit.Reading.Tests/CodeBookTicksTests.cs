using System.Text.Json.Nodes;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Linear GOD-7 item 4: a tick per code book in Setup's Codes tab. Every book Gordium checks at the place is
/// ticked until one is unticked; at least one stays ticked; the choice is saved with the project (Gordium: Code books)
/// and sent as the lot fact code_books, only for the place it was made at.</summary>
public sealed class CodeBookTicksTests
{
    private const string Statewide = "regulations/jurisdictions/new_york/new_york_statewide";
    private const string RC = "new_york/new_york_state_residential";
    private const string BC = "new_york/new_york_state_building";
    private const string EB = "new_york/new_york_state_existing_building";
    private const string At = "288 Linwood Ave, Buffalo, NY 14209";

    private static readonly PlaceInfo NewYorkState = new(Statewide, "New York State", false, null,
                                                         "Local zoning is not checked: Gordium has no zoning rulebook for this address's town or city", null);

    private static CodeInForce Book(string title, string? key, string gordium = "checks") =>
        new(title, "New York State", null, "covers", gordium, "Egress", null) { Key = key };

    /// <summary>New York State's codes as the worker lists them: the three Gordium checks, and one it doesn't yet.</summary>
    private static readonly IReadOnlyList<CodeInForce> StateCodes =
    [
        Book("2025 Residential Code of New York State (RCNYS)", RC),
        Book("2025 Building Code of New York State (BCNYS)", BC),
        Book("2025 Existing Building Code of New York State (EBCNYS)", EB),
        Book("2025 Fire Code of New York State (FCNYS)", null, "not_yet"),
    ];

    private static SetupScreen Screen(string? held = null, PlaceInfo? place = null) =>
        new("house", [], [], [], []) { Codes = StateCodes, Place = place ?? NewYorkState, BooksHeld = held };

    private static RevitModel Model(string? books, string address = At) => new()
    {
        Document = "house.rvt", ProjectAddress = null,
        ProjectMarks = new Dictionary<Guid, MarkValue>
        {
            [Marks.Use.Guid] = new(true, Text: "restaurant"),
            [Marks.Address.Guid] = new(true, Text: address),
            [Marks.CodeBooks.Guid] = books is null ? new(false) : new(true, Text: books),
        },
    };

    [Fact]
    public void Every_book_Gordium_checks_takes_a_tick_and_all_are_ticked_until_one_is_unticked()
    {
        var screen = Screen();
        Assert.Equal([RC, BC, EB], CodeBookTicks.Books(screen).Select(b => b.Key));      // never a book not checked yet
        Assert.Equal(new HashSet<string> { RC, BC, EB }, CodeBookTicks.Ticked(screen, new SetupDraft()));
        // no place decided: nothing is ticked for it (the list isn't the place's yet)
        Assert.Empty(CodeBookTicks.Books(new SetupScreen("house", [], [], [], []) { Codes = StateCodes }));
    }

    [Fact]
    public void Unticking_a_book_keeps_the_others_for_this_place_and_ticking_all_again_is_blank()
    {
        var screen = Screen();
        var draft = new SetupDraft();
        var text = CodeBookTicks.Tick(screen, draft, EB, on: false);
        Assert.Equal(Statewide + " | " + RC + "; " + BC, text);
        draft.Choose(Marks.CodeBooks, text!);
        Assert.Equal(new HashSet<string> { RC, BC }, CodeBookTicks.Ticked(screen, draft));
        Assert.True(CodeBookTicks.Changed(screen, draft));
        Assert.Equal(1, PaneWords.Unsaved(screen, draft));                  // Save writes it: counted with the facts
        // every book ticked again: the draft keeps its place, and Save writes blank (every book), nothing left to save
        var all = CodeBookTicks.Tick(screen, draft, EB, on: true);
        Assert.Equal(Statewide + " | " + RC + "; " + BC + "; " + EB, all);
        draft.Choose(Marks.CodeBooks, all!);
        Assert.Equal("", CodeBookTicks.Written(screen, all!));
        Assert.False(CodeBookTicks.Changed(screen, draft));
    }

    [Fact]
    public void The_last_book_ticked_cannot_be_unticked()
    {
        var screen = Screen(held: SavedBooks.Write(Statewide, [BC]));
        var draft = new SetupDraft();
        Assert.Equal(new HashSet<string> { BC }, CodeBookTicks.Ticked(screen, draft));
        Assert.Null(CodeBookTicks.Tick(screen, draft, BC, on: false));      // at least one is checked
        Assert.Null(CodeBookTicks.Tick(screen, draft, "zoning", on: true));  // a book that isn't here: refused
        Assert.Throws<ArgumentException>(() => SavedBooks.Write(Statewide, []));
    }

    [Fact]
    public void A_choice_made_at_another_place_ticks_every_book_here()
    {
        // ticked at the City of Ithaca (zoning left out), the project now at an address of New York State's
        var screen = Screen(held: SavedBooks.Write(ProjectFacts.Jurisdiction, [RC]));
        Assert.Equal(new HashSet<string> { RC, BC, EB }, CodeBookTicks.Ticked(screen, new SetupDraft()));
        Assert.Null(SavedBooks.For(SavedBooks.Write(ProjectFacts.Jurisdiction, [RC]), Statewide));
        Assert.Null(SavedBooks.For("new_york/new_york_state_building", Statewide));   // a text Gordium didn't write
        Assert.Null(SavedBooks.For("", Statewide));
    }

    [Fact]
    public void The_books_ticked_are_sent_only_for_the_place_sent()
    {
        var read = ProjectFacts.Read(Model(SavedBooks.Write(Statewide, [RC, BC])), NewYorkState);
        Assert.Equal(Statewide, (string?)read.Facts["jurisdiction"]);
        Assert.Equal([RC, BC], read.Facts["code_books"]!.AsArray().Select(n => (string?)n));
        // blank: every book (no code_books sent, the worker's default)
        Assert.Null(ProjectFacts.Read(Model(null), NewYorkState).Facts["code_books"]);
        // ticked at another place: every book here, never another place's choice
        Assert.Null(ProjectFacts.Read(Model(SavedBooks.Write(ProjectFacts.Jurisdiction, [RC])), NewYorkState).Facts["code_books"]);
        // no place sent (the worker places the address itself): every book, never a choice for a place not decided
        Assert.Null(ProjectFacts.Read(Model(SavedBooks.Write(Statewide, [RC]))).Facts["code_books"]);
    }

    [Fact]
    public void Save_writes_the_ticks_once_in_the_facts_undo()
    {
        var draft = new SetupDraft();
        var screen = Screen();
        Assert.Null(SetupFacts.BooksWrite(Model(null), draft, screen));
        var text = SavedBooks.Write(Statewide, [RC, BC]);
        draft.Choose(Marks.CodeBooks, text);
        var write = SetupFacts.BooksWrite(Model(null), draft, screen);
        Assert.NotNull(write);
        Assert.Equal(Marks.CodeBooks, write.Mark);
        Assert.Equal(SetupFacts.ProjectInformation, write.Element);
        Assert.Equal(text, write.Value.Text);
        Assert.Null(SetupFacts.BooksWrite(Model(text), draft, screen));     // the mark holds it already
        // every book ticked again over a choice saved: the mark emptied
        draft.Choose(Marks.CodeBooks, SavedBooks.Write(Statewide, [RC, BC, EB]));
        Assert.Equal("", SetupFacts.BooksWrite(Model(text), draft, Screen(held: text))!.Value.Text);
    }

    /// <summary>Review of #457: the ticks were compared with the mark by their text, so the same books sent read as a
    /// change: Check again refused, "Saves 1 fact", and Save erased a choice saved for another place.</summary>
    [Fact]
    public void Ticks_that_send_the_books_the_mark_sends_are_no_change()
    {
        // a choice saved at another place: every book here; unticked and ticked again here, every book still
        var elsewhere = SavedBooks.Write(ProjectFacts.Jurisdiction, [RC]);
        var screen = Screen(held: elsewhere);
        var draft = new SetupDraft();
        draft.Choose(Marks.CodeBooks, CodeBookTicks.Tick(screen, draft, EB, on: false)!);
        draft.Choose(Marks.CodeBooks, CodeBookTicks.Tick(screen, draft, EB, on: true)!);
        Assert.False(CodeBookTicks.Changed(screen, draft));
        Assert.False(SetupGate.Unsaved(screen, draft));
        Assert.Equal(0, PaneWords.Unsaved(screen, draft));
        Assert.Null(SetupFacts.BooksWrite(Model(elsewhere), draft, screen));           // the other place's choice kept
        // a key the place no longer has: the same books sent, no change either
        var gone = "regulations/jurisdictions/new_york/new_york_statewide | " + RC + "; new_york/gone";
        var withGone = Screen(held: gone);
        var same = new SetupDraft();
        same.Choose(Marks.CodeBooks, SavedBooks.Write(Statewide, [RC]));
        Assert.False(CodeBookTicks.Changed(withGone, same));
        Assert.Null(SetupFacts.BooksWrite(Model(gone), same, withGone));
        // other books: a change, written
        same.Choose(Marks.CodeBooks, SavedBooks.Write(Statewide, [RC, BC]));
        Assert.True(CodeBookTicks.Changed(withGone, same));
        Assert.True(SetupGate.Unsaved(withGone, same));
        Assert.NotNull(SetupFacts.BooksWrite(Model(gone), same, withGone));
        // ticks not saved stop Check project with the form off screen too: its gate asks with them, the check reads the
        // books saved (review of #457: zoning unticked, the form reopened asking for a district it hid)
        var flow = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "SetupFlow.cs"));
        Assert.Contains("return SetupGate.Unsaved(Screen(), Draft) ? PaneWords.CheckUnsaved : null;", flow, StringComparison.Ordinal);   // every unsaved fact (GOD-21 review round 2)
        Assert.Contains("|| CodeBookTicks.Changed(screen, draft)", File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Reading", "Setup.cs")), StringComparison.Ordinal);
        // one book alone at a place can't be unticked (nothing else could be ticked): the code books screen (GOD-21)
        // leaves the last book that applies ticked
        var alone = new SetupScreen("house", [], [], [], []) { Codes = [Book("2025 Building Code of New York State (BCNYS)", BC)], Place = NewYorkState };
        var rows = CodeBookRows.Of(alone, new SetupDraft());
        Assert.True(Assert.Single(rows).Ticked);
        Assert.False(CodeBookRows.CanUntick(rows, rows[0]));
    }

    [Fact]
    public void The_results_menu_lists_only_the_books_that_ran()
    {
        // the worker's answer with the Existing Building Code unticked: it isn't chosen and didn't run
        var answer = System.Text.Json.JsonDocument.Parse($$$"""
            {"view": {"code_books": [
              {"key": "{{{RC}}}", "title": "2025 Residential Code of New York State (RCNYS)", "chosen": true, "ran": true},
              {"key": "{{{BC}}}", "title": "2025 Building Code of New York State (BCNYS)", "chosen": true, "ran": true},
              {"key": "{{{EB}}}", "title": "2025 Existing Building Code of New York State (EBCNYS)", "chosen": false, "ran": false}]}}
            """).RootElement;
        Assert.Equal([RC, BC], CodeBookRun.Of(answer).Select(b => b.Key));
    }
    // ---- review round 1 ---------------------------------------------------------------------------------------------

    private static readonly PlaceInfo Ithaca = PlaceInfo.Ithaca;

    private static PlaceOptions Options(PlaceInfo place, IReadOnlyList<CodeInForce> codes) =>
        new(["R-3a"], [("multiple_family", "Multiple family dwelling")], new Dictionary<string, IReadOnlyList<UseChoice>>())
        { Place = place, Codes = codes };

    private static readonly IReadOnlyList<CodeInForce> IthacaCodes =
        [Book("City of Ithaca Code, Chapter 325 Zoning", CodeBookTicks.Zoning), .. StateCodes];

    [Fact]
    public void The_ticks_are_no_form_field_and_one_untick_is_one_fact_saved()
    {
        // as a field the raw text showed under More facts, and one untick counted twice ("Save 2", "Saves 1 fact")
        var model = Model(null);
        var draft = new SetupDraft();
        var screen = SetupScreen.Build(model, [], Options(NewYorkState, StateCodes), draft);
        Assert.DoesNotContain(screen.Fields, f => f.Mark == Marks.CodeBooks);
        draft.Choose(Marks.CodeBooks, CodeBookTicks.Tick(screen, draft, EB, on: false)!);
        screen = SetupScreen.Build(model, [], Options(NewYorkState, StateCodes), draft);
        Assert.DoesNotContain(screen.Fields, f => f.Mark == Marks.CodeBooks);
        Assert.Equal(1, PaneWords.Unsaved(screen, draft));
        Assert.Contains("Saves 1 fact", PaneWords.FactsFooter(screen, draft), StringComparison.Ordinal);
        // and unsaved for a check: the check reads the books saved, so neither the header's Check again nor a check
        // starting by itself runs while a tick isn't saved (review of the ticks: they ran the saved books, the tab
        // showing the new ticks)
        Assert.True(CodeBookTicks.Changed(screen, draft));
        var waiting = SetupScreen.Build(Model(null), [], Options(NewYorkState, StateCodes), null) with { Needed = ["Stories above grade plane"] };
        var ready = screen with { Needed = [] };
        Assert.False(SetupGate.RunsByItself(waiting, ready, draft));
        Assert.True(SetupGate.RunsByItself(waiting, ready, new SetupDraft()));
        var flow = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "SetupFlow.cs"));
        Assert.True(SetupGate.Unsaved(screen, draft));
        Assert.False(SetupGate.Unsaved(screen, new SetupDraft()));
        Assert.Contains("return SetupGate.Unsaved(Screen(), Draft) ? PaneWords.CheckUnsaved : null;", flow, StringComparison.Ordinal);
        // and written by the one Save the pane calls
        Assert.Contains(SetupFacts.SaveWrites(model, draft, screen).Writes, w => w.Mark == Marks.CodeBooks);
    }

    [Fact]
    public void A_key_saved_that_is_no_book_here_is_never_sent_as_the_form_never_shows_it()
    {
        // the form showed RC and BC ticked while the check sent X too, and the worker refused the whole check
        var held = Statewide + " | " + RC + "; " + BC + "; new_york/gone";
        var place = NewYorkState with { Books = [RC, BC, EB] };
        Assert.Equal([RC, BC], ProjectFacts.Read(Model(held), place).Facts["code_books"]!.AsArray().Select(n => (string?)n));
        Assert.Equal(new HashSet<string> { RC, BC }, CodeBookTicks.Ticked(Screen(held), new SetupDraft()));
        // none of them a book here: every book, sent as none chosen, shown all ticked
        Assert.Null(ProjectFacts.Read(Model(Statewide + " | new_york/gone"), place).Facts["code_books"]);
        // the books not known (the options not answered): as saved, the worker refusing a key it doesn't have in words
        Assert.Equal(3, ProjectFacts.Read(Model(held), NewYorkState).Facts["code_books"]!.AsArray().Count);
    }

    [Fact]
    public void Zoning_unticked_asks_no_district_and_waits_on_no_lot_fact()
    {
        // the form waited on a district the check never used, and offered "Check zoning only" for a check with no zoning
        const string at = "408 Franklin St, Ithaca, NY 14850";
        var noZoning = SavedBooks.Write(ProjectFacts.Jurisdiction, [RC, BC, EB]);
        var marks = new Dictionary<Guid, MarkValue>(Model(noZoning, at).ProjectMarks)
        {
            [Marks.Place.Guid] = new(true, Text: SavedPlace.Write(ProjectFacts.Jurisdiction, at)),
        };
        var model = new RevitModel { Document = "house.rvt", ProjectMarks = marks };
        var place = Ithaca with { Books = [CodeBookTicks.Zoning, RC, BC, EB] };
        var read = ProjectFacts.Read(model, place);
        Assert.False(read.Zoning);
        Assert.DoesNotContain(read.Missing, m => m.StartsWith(Marks.Zone.Quoted, StringComparison.Ordinal));
        Assert.DoesNotContain(Marks.Zone, SetupFacts.NotSent(model, read));
        Assert.DoesNotContain(Marks.LotSurveyed, SetupFacts.NotSent(model, read));
        var screen = SetupScreen.Build(model, [], Options(Ithaca, IthacaCodes), new SetupDraft());
        Assert.DoesNotContain(screen.Fields, f => f.Mark == Marks.Zone);
        Assert.False(SetupSteps.ZoningOnly(screen.Steps));
        // zoning ticked again (in the form, not saved yet): the district asked again
        var again = new SetupDraft();
        again.Choose(Marks.CodeBooks, SavedBooks.Write(ProjectFacts.Jurisdiction, [CodeBookTicks.Zoning, RC, BC, EB]));
        Assert.Contains(SetupScreen.Build(model, [], Options(Ithaca, IthacaCodes), again).Fields, f => f.Mark == Marks.Zone);
        // with zoning ticked, the district is needed, as before
        var ticked = new RevitModel { Document = "house.rvt", ProjectMarks = new Dictionary<Guid, MarkValue>(marks) { [Marks.CodeBooks.Guid] = new(false) } };
        Assert.True(ProjectFacts.Read(ticked, place).Zoning);
    }

    [Fact]
    public void The_lead_promises_a_not_checked_line_only_where_the_book_applies()
    {
        // a book that doesn't apply to the building (the Residential Code where the Building Code governs) adds no line
        Assert.Contains("if it applies to this building", CodeBookTicks.Lead, StringComparison.Ordinal);
    }
    // ---- review round 2 ---------------------------------------------------------------------------------------------

    [Fact]
    public void A_choice_made_at_another_place_before_saving_never_shows_here_nor_overwrites_the_one_saved()
    {
        // saved for the state's address with the Existing Building Code unticked; zoning unticked at an Ithaca address
        // looked up since, then the address set back: the saved choice shows, and Save has nothing to write
        var held = SavedBooks.Write(Statewide, [RC, BC]);
        var screen = Screen(held: held);
        var draft = new SetupDraft();
        draft.Choose(Marks.CodeBooks, SavedBooks.Write(ProjectFacts.Jurisdiction, [RC, BC, EB]));
        Assert.Null(CodeBookTicks.Chosen(screen, draft));
        Assert.Equal(new HashSet<string> { RC, BC }, CodeBookTicks.Ticked(screen, draft));
        Assert.False(CodeBookTicks.Changed(screen, draft));
        Assert.Equal(0, PaneWords.Unsaved(screen, draft));
        Assert.Null(SetupFacts.BooksWrite(Model(held), draft, screen));
        // a tick made now starts from the saved choice here
        Assert.Equal(SavedBooks.Write(Statewide, [RC]), CodeBookTicks.Tick(screen, draft, BC, on: false));
    }

    [Fact]
    public void Zoning_unticked_a_look_up_offers_no_district()
    {
        // the form asks no district then; a "Use R-1b" a Look up offered chose one Save never wrote
        const string at = "408 Franklin St, Ithaca, NY 14850";
        var marks = new Dictionary<Guid, MarkValue>(Model(SavedBooks.Write(ProjectFacts.Jurisdiction, [RC, BC, EB]), at).ProjectMarks)
        {
            [Marks.Place.Guid] = new(true, Text: SavedPlace.Write(ProjectFacts.Jurisdiction, at)),
        };
        var model = new RevitModel { Document = "house.rvt", ProjectMarks = marks };
        Assert.True(SetupScreen.Build(model, [], Options(Ithaca, IthacaCodes), new SetupDraft()).ZoningLeftOut);
        // a choice made at another place, not saved: the one saved here still decides
        var elsewhere = new SetupDraft();
        elsewhere.Choose(Marks.CodeBooks, SavedBooks.Write(Statewide, [RC]));
        Assert.True(SetupScreen.Build(model, [], Options(Ithaca, IthacaCodes), elsewhere).ZoningLeftOut);
        var ticked = new RevitModel { Document = "house.rvt", ProjectMarks = new Dictionary<Guid, MarkValue>(marks) { [Marks.CodeBooks.Guid] = new(false) } };
        Assert.False(SetupScreen.Build(ticked, [], Options(Ithaca, IthacaCodes), new SetupDraft()).ZoningLeftOut);
        // zoning unticked, no district filled in from a lookup nor asked (ScreenOne: Ben's walkthrough moved the offer there)
        var reading = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Reading", "SetupPages.cs"));
        Assert.Contains("found.Offers(screen.ZoningLeftOut ? null : screen.Zones)", reading, StringComparison.Ordinal);
        Assert.Contains("if (screen.ZoningLeftOut || screen.Zones is not { } zones", reading, StringComparison.Ordinal);
    }
}
