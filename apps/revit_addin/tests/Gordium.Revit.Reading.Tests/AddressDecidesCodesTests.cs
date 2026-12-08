using System.Text.Json.Nodes;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>"The address decides the codes" (Ben's adjustment 6; Linear GOD-7), add-in side: the place the worker
/// decided from the address picks the facts sent (no district where Gordium has no zoning rulebook for the place, such
/// as Buffalo, New York), the Setup form asks the district only where the place has zoning, and the results' code menu
/// lists the code books the check ran by name, each filtering to its own lines (a fail elsewhere still shown).</summary>
public sealed class AddressDecidesCodesTests
{
    private const string Statewide = "regulations/jurisdictions/new_york/new_york_statewide";

    private static readonly PlaceInfo NewYorkState = new(Statewide, "New York State", false, null,
                                                         "Local zoning is not checked: Gordium has no zoning rulebook for this address's town or city", null);

    private static RevitModel Model(Dictionary<Guid, MarkValue> marks, string? projectAddress = null) =>
        new() { Document = "house.rvt", ProjectMarks = marks, ProjectAddress = projectAddress };

    private static Dictionary<Guid, MarkValue> Facts(bool zone) => new()
    {
        [Marks.Use.Guid] = new(true, Text: "restaurant"), [Marks.LotSurveyed.Guid] = new(true, 1),
        [Marks.StreetEdge.Guid] = new(true, Text: StreetEdges.Format([(new Xyz(0, 0, 0), new Xyz(60, 0, 0))])),
        [Marks.Address.Guid] = new(true, Text: "365 Connecticut St, Buffalo, NY"),
        // a district kept from before the address decided (the stand-in Ithaca district the Buffalo models were given)
        [Marks.Zone.Guid] = zone ? new(true, Text: "R-3a") : new(false),
    };

    [Fact]
    public void At_a_place_with_no_zoning_rulebook_no_district_is_needed_or_sent_and_the_address_s_place_is()
    {
        foreach (var zone in new[] { false, true })
        {
            var read = ProjectFacts.Read(Model(Facts(zone)), NewYorkState);
            Assert.Empty(read.Missing);                                     // no "Zone: type the lot's zoning district"
            Assert.False(read.Zoning);
            Assert.Equal(Statewide, (string?)read.Facts["jurisdiction"]);   // never the City of Ithaca for Buffalo
            Assert.Null(read.Facts["zone"]);                                // a kept district is never sent there
            Assert.Equal("365 Connecticut St, Buffalo, NY", (string?)read.Facts["address"]);
            Assert.DoesNotContain(Marks.Zone, SetupFacts.NotSent(Model(Facts(zone)), read));
        }
        // the City of Ithaca, as the worker said: the district needed, and sent
        var ithaca = ProjectFacts.Read(Model(Facts(false)), PlaceInfo.Ithaca);
        Assert.Contains(ithaca.Missing, m => m.StartsWith(Marks.Zone.Name, StringComparison.Ordinal));
        Assert.Equal(ProjectFacts.Jurisdiction, (string?)ithaca.Facts["jurisdiction"]);
        Assert.Equal("R-3a", (string?)ProjectFacts.Read(Model(Facts(true)), PlaceInfo.Ithaca).Facts["zone"]);
        // no address: the City of Ithaca, as before
        var none = new Dictionary<Guid, MarkValue>(Facts(false));
        none.Remove(Marks.Address.Guid);
        Assert.Equal(ProjectFacts.Jurisdiction, (string?)ProjectFacts.Read(Model(none)).Facts["jurisdiction"]);
    }

    /// <summary>Live eval of 288 Linwood (Buffalo): the lot's own facts, surveyed or traced and the street edge, are
    /// zoning's alone; a place with no zoning rulebook neither asks for them nor says it checked without them. The City
    /// of Ithaca still asks for both.</summary>
    [Fact]
    public void At_a_place_with_no_zoning_rulebook_the_lot_s_own_facts_are_neither_asked_nor_listed_as_left_out()
    {
        var marks = new Dictionary<Guid, MarkValue>(Facts(false));
        marks.Remove(Marks.LotSurveyed.Guid);
        marks.Remove(Marks.StreetEdge.Guid);
        var read = ProjectFacts.Read(Model(marks), NewYorkState);
        Assert.Empty(read.Missing);
        var left = SetupFacts.NotSent(Model(marks), read);
        Assert.DoesNotContain(Marks.LotSurveyed, left);
        Assert.DoesNotContain(Marks.StreetEdge, left);
        // the City of Ithaca: both asked, and listed when sent without them
        var ithaca = ProjectFacts.Read(Model(marks), PlaceInfo.Ithaca);
        Assert.Contains(ithaca.Missing, m => m.StartsWith(Marks.LotSurveyed.Name, StringComparison.Ordinal));
        Assert.Contains(ProjectFacts.StreetNotSet, ithaca.Missing);
        var leftIthaca = SetupFacts.NotSent(Model(marks), ithaca);
        Assert.Contains(Marks.LotSurveyed, leftIthaca);
        Assert.Contains(Marks.StreetEdge, leftIthaca);
        // the use is still asked at both (the code decision reads it)
        marks.Remove(Marks.Use.Guid);
        Assert.Contains(Marks.Use, SetupFacts.NotSent(Model(marks), ProjectFacts.Read(Model(marks), NewYorkState)));
    }

    /// <summary>Review round 1: the add-in never assumes the place of an address the worker hasn't placed (its options
    /// not answered, or the address typed after they said "no address yet"): no jurisdiction is sent, only the address,
    /// so the worker places it or refuses it in its words (a New York City project was checked as the City of
    /// Ithaca's).</summary>
    [Fact]
    public void An_address_the_worker_has_not_placed_is_sent_with_no_place_assumed()
    {
        var noAddressYet = new PlaceInfo(ProjectFacts.Jurisdiction, "City of Ithaca", true, "No address yet", null, null);
        // ... nor one decided for an earlier address (review round 2)
        var earlier = PlaceInfo.Ithaca with { Address = "106 Ithaca Rd, Ithaca, NY" };
        foreach (var place in new PlaceInfo?[] { null, noAddressYet, earlier })
        {
            var read = ProjectFacts.Read(Model(Facts(false)), place);
            Assert.Null(read.Facts["jurisdiction"]);
            Assert.Equal("365 Connecticut St, Buffalo, NY", (string?)read.Facts["address"]);
            Assert.DoesNotContain(read.Missing, m => m.StartsWith(Marks.Zone.Name, StringComparison.Ordinal));
            Assert.Equal("R-3a", (string?)ProjectFacts.Read(Model(Facts(true)), place).Facts["zone"]);   // the worker decides
        }
    }

    [Fact]
    public void An_address_the_worker_could_not_place_sends_no_jurisdiction_so_the_check_is_refused_in_its_words()
    {
        var nowhere = new PlaceInfo(null, null, false, null, null, "New York City has its own building code");
        var read = ProjectFacts.Read(Model(Facts(false)), nowhere);
        Assert.Null(read.Facts["jurisdiction"]);
        Assert.Equal("365 Connecticut St, Buffalo, NY", (string?)read.Facts["address"]);
    }

    [Fact]
    public void The_project_s_address_is_the_gordium_mark_else_revit_s_own_never_its_placeholder()
    {
        Assert.Equal("365 Connecticut St, Buffalo, NY", ProjectFacts.Address(Model(Facts(false), "1 Other St")));
        var none = new Dictionary<Guid, MarkValue>();
        Assert.Equal("1 Other St, Buffalo, NY", ProjectFacts.Address(Model(none, " 1 Other St, Buffalo, NY ")));
        Assert.Null(ProjectFacts.Address(Model(none, "Enter address here")));      // Revit's placeholder
        Assert.Null(ProjectFacts.Address(Model(none, "  ")));
        // no address (the four-unit test model): none sent, the place the worker said it is checked as named
        var noAddress = new PlaceInfo(ProjectFacts.Jurisdiction, "City of Ithaca", true, "No address yet", null, null);
        Assert.Null(ProjectFacts.Read(Model(none), noAddress).Facts["address"]);
        // review round 4: the address cleared since the place was decided for it: the City of Ithaca, never that place
        var stale = NewYorkState with { Address = "288 Linwood Ave, Buffalo, NY 14209" };
        Assert.Equal(ProjectFacts.Jurisdiction, (string?)ProjectFacts.Read(Model(none), stale).Facts["jurisdiction"]);
    }

    [Fact]
    public void Setup_asks_the_district_only_where_the_place_has_zoning_and_offers_no_zoning_only_check()
    {
        var options = new PlaceOptions([], [], new Dictionary<string, IReadOnlyList<UseChoice>>()) { Place = NewYorkState };
        var screen = SetupScreen.Build(Model(Facts(false)), [], options);
        Assert.DoesNotContain(screen.Fields, f => f.Mark == Marks.Zone);
        Assert.DoesNotContain(screen.Steps, s => s.Field?.Mark == Marks.Zone);
        Assert.DoesNotContain(Marks.Zone.Name, screen.Needed);
        Assert.False(SetupSteps.ZoningOnly(screen));
        Assert.Equal(NewYorkState, screen.Place);
        // where Gordium has the zoning (or the worker hasn't said): the district is a step, as before
        var ithaca = SetupScreen.Build(Model(Facts(false)), [], options with { Place = PlaceInfo.Ithaca });
        Assert.Contains(ithaca.Steps, s => s.Field?.Mark == Marks.Zone);
        Assert.Contains(SetupScreen.Build(Model(Facts(false)), [], null).Steps, s => s.Field?.Mark == Marks.Zone);
        // the results' zoning-only view never at a place with no zoning (nothing of zoning was checked)
        var blank = new Dictionary<Guid, MarkValue>();
        Assert.True(FiveFacts.ZoningOnly(Model(blank)));
        Assert.False(FiveFacts.ZoningOnly(Model(blank), zoning: false));
    }

    // ---- the code menu: the books the check ran, by name ----------------------------------------------------------

    private const string Bc = "new_york/new_york_state_building";
    private const string Eb = "new_york/new_york_state_existing_building";

    private static JsonObject Law(JsonObject item, string law)
    {
        item["law_key"] = law;
        item["check_set"] = "stairs";
        return item;
    }

    private static ResultViewsModel Views(CheckSetChoice? choice = null, bool books = true)
    {
        JsonObject[] items =
        [
            Law(UxAnswers.Item("b1", "needs_review"), Bc), Law(UxAnswers.Item("b2", "does_not_comply"), Bc),
            Law(UxAnswers.Item("e1", "needs_review"), Eb),
            new JsonObject { ["id"] = "code_books.zoning", ["name"] = "Local zoning: not checked", ["group"] = "code_books",
                             ["status"] = "not_checked", ["reason"] = "Local zoning is not checked", ["code_book"] = "zoning",
                             ["objects"] = new JsonArray() },
        ];
        var view = new JsonObject
        {
            ["items"] = new JsonArray(items.Select(i => (JsonNode)i).ToArray()), ["summary"] = "s", ["state"] = "does_not_comply",
            ["groups"] = new JsonArray(UxAnswers.Group("review", ["b1", "b2", "e1", "code_books.zoning"])),
            ["check_sets"] = new JsonObject
            {
                ["sets"] = new JsonArray(new JsonObject { ["key"] = "stairs", ["name"] = "Stairs", ["covers"] = "c" }),
                ["presets"] = new JsonArray(),
            },
        };
        if (books)
            view["code_books"] = new JsonArray(
                new JsonObject { ["key"] = "new_york/new_york_state", ["title"] = "2025 Residential Code of New York State (RCNYS)", ["chosen"] = true, ["ran"] = false },
                new JsonObject { ["key"] = Bc, ["title"] = "2025 Building Code of New York State (BCNYS)", ["chosen"] = true, ["ran"] = true },
                new JsonObject { ["key"] = Eb, ["title"] = "2025 Existing Building Code of New York State (EBCNYS)", ["chosen"] = true, ["ran"] = true });
        var r = UxAnswers.Parse(new JsonObject { ["view"] = view, ["report_error"] = null });
        return ResultViews.Build(r, choice);
    }

    [Fact]
    public void The_code_menu_lists_the_books_the_check_ran_by_name_not_the_topics()
    {
        var all = Views();
        var items = CodeMenu.Items(all.Sets!);
        // a book that didn't run (the Residential Code: the Building Code covers this building) isn't listed
        Assert.Equal(["All codes", "2025 Building Code of New York State (BCNYS)", "2025 Existing Building Code of New York State (EBCNYS)"],
                     items.Select(i => i.Words));
        Assert.Equal(["all", "book", "book"], items.Select(i => i.Group));
        Assert.Equal(0, CodeMenu.Selected(items, all.Sets!));
        // an older worker's answer (no books named): the phases and topics, as before
        Assert.Equal(["All codes", "Stairs"], CodeMenu.Items(Views(books: false).Sets!).Select(i => i.Words));
    }

    [Fact]
    public void A_book_picked_shows_its_own_lines_and_every_fail_wherever_it_is()
    {
        var all = Views();
        var existing = CodeMenu.Items(all.Sets!)[2].Choice;
        Assert.Equal(Eb, existing.Book);
        Assert.False(CodeMenu.SameSets(existing, all.Sets!));
        var shown = Views(existing);
        Assert.Equal(2, CodeMenu.Selected(CodeMenu.Items(shown.Sets!), shown.Sets!));
        Assert.False(shown.Sets!.IsAll);                                    // never "the whole check" while one book shows
        // every row of another book is off the view, its fail included (OffIds), and the fail is listed all the same
        Assert.Equal(["b1", "b2", "code_books.zoning"], shown.Sets.OffIds.Order(StringComparer.Ordinal));
        Assert.Contains(shown.Sets.OffFails, r => r.Id == "b2");             // a fail in another book is still shown
        Assert.DoesNotContain(Eb, existing.Words(), StringComparison.Ordinal);   // never kept on Project Information
        // review round 1: the fail shown from another book is named by its book, never as from "a set you've turned off"
        // (every topic is on), and the topics view shows the book's rows and the fail, not the other book's others
        Assert.Equal("From another code book, 1 rule fails (2025 Building Code of New York State (BCNYS)), listed all the same: fix it first.",
                     shown.Sets.OffFailsLead);
        Assert.DoesNotContain("set", shown.Sets.AlsoShownWords!, StringComparison.Ordinal);
        Assert.Equal(["stairs"], shown.Sets.OffFailSets);
        // review round 3: the choice is called by its book, never "All sets" (the headline, the printout's stamp, the
        // file's name), and the count line says the rest are in other books
        Assert.Equal("2025 Existing Building Code of New York State (EBCNYS) only", shown.Sets.Choice.Title(shown.Sets.Catalog));
        Assert.Contains("in other code books", shown.Summary, StringComparison.Ordinal);
        Assert.DoesNotContain("sets turned off", shown.Summary, StringComparison.Ordinal);
        var topics = TopicView.Of(shown)!;
        var rows = topics.Topics.SelectMany(t => t.Rows.Concat(t.SettledRows)).Select(r => r.Id).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(["b2", "e1"], rows);
    }

    /// <summary>Live eval of 288 Linwood: the Codes tab names the city's zoning only where the place has a rulebook.</summary>
    [Fact]
    public void The_codes_tab_names_the_city_s_zoning_only_where_the_place_has_a_rulebook()
    {
        Assert.Contains("the city's zoning", SetupWords.CodesLead(true), StringComparison.Ordinal);
        Assert.DoesNotContain("city's zoning", SetupWords.CodesLead(false), StringComparison.Ordinal);
        Assert.Contains("Local zoning", SetupWords.CodesLead(false), StringComparison.Ordinal);
    }
}
