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
        Assert.Equal("", CodeBookTicks.Tick(screen, draft, EB, on: true));  // every book ticked: blank, every book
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
        Assert.Null(SetupFacts.BooksWrite(Model(null), draft));
        var text = SavedBooks.Write(Statewide, [RC, BC]);
        draft.Choose(Marks.CodeBooks, text);
        var write = SetupFacts.BooksWrite(Model(null), draft);
        Assert.NotNull(write);
        Assert.Equal(Marks.CodeBooks, write.Mark);
        Assert.Equal(SetupFacts.ProjectInformation, write.Element);
        Assert.Null(SetupFacts.BooksWrite(Model(text), draft));             // the mark holds it already
        // every book ticked again over a choice saved: the mark emptied
        draft.Choose(Marks.CodeBooks, "");
        Assert.Equal("", SetupFacts.BooksWrite(Model(text), draft)!.Value.Text);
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
}
