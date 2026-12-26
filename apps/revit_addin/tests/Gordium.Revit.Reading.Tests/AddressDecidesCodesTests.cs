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

    /// <summary>The marks with the City of Ithaca saved for their own address, as a Look up that found the lot on a City
    /// parcel saves it (Ben, 2026-12-08: the only way a lot is placed where Gordium has zoning).</summary>
    private static Dictionary<Guid, MarkValue> Placed(Dictionary<Guid, MarkValue> marks) =>
        new(marks) { [Marks.Place.Guid] = new(true, Text: SavedPlace.Write(ProjectFacts.Jurisdiction, Marks.Text(marks[Marks.Address.Guid])!)) };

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
        // the City of Ithaca, as its own parcel map found the lot (saved for this address) and the worker said: the
        // district needed, and sent
        var ithaca = ProjectFacts.Read(Model(Placed(Facts(false))), PlaceInfo.Ithaca);
        Assert.Contains(ithaca.Missing, m => m.StartsWith(Marks.Zone.Quoted, StringComparison.Ordinal));
        Assert.Equal(ProjectFacts.Jurisdiction, (string?)ithaca.Facts["jurisdiction"]);
        Assert.Equal("R-3a", (string?)ProjectFacts.Read(Model(Placed(Facts(true))), PlaceInfo.Ithaca).Facts["zone"]);
        // no address: no place assumed (Ben, 2026-12-08), the address asked for: never the City of Ithaca by default
        var none = new Dictionary<Guid, MarkValue>(Facts(true));
        none.Remove(Marks.Address.Guid);
        var blank = ProjectFacts.Read(Model(none));
        Assert.Null(blank.Facts["jurisdiction"]);
        Assert.Equal(ProjectFacts.AddressNeeded, blank.Missing[0]);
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
        Assert.Contains(ithaca.Missing, m => m.StartsWith(Marks.LotSurveyed.Quoted, StringComparison.Ordinal));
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
            Assert.DoesNotContain(read.Missing, m => m.StartsWith(Marks.Zone.Quoted, StringComparison.Ordinal));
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
        // no address, whatever place the options said (the worker's "no address yet", one decided for an address
        // cleared since: review round 4, or the City of Ithaca): nothing placed, the address asked for (Ben, 2026-12-08)
        var noAddress = new PlaceInfo(null, null, false, "Address: needed to know which codes apply", null, null);
        var stale = NewYorkState with { Address = "288 Linwood Ave, Buffalo, NY 14209" };
        foreach (var place in new PlaceInfo?[] { null, noAddress, stale, PlaceInfo.Ithaca, NewYorkState })
        {
            var read = ProjectFacts.Read(Model(none), place);
            Assert.Null(read.Facts["address"]);
            Assert.Null(read.Facts["jurisdiction"]);
            Assert.Contains(ProjectFacts.AddressNeeded, read.Missing);
        }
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
        // an older worker's answer (no books named): All codes alone (the calm pane, Ben 2026-12-07: no phase, and no
        // pick that turns a topic off)
        Assert.Equal(["All codes"], CodeMenu.Items(Views(books: false).Sets!).Select(i => i.Words));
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

    /// <summary>Ben, 2026-12-08: a blank address no longer checks as the City of Ithaca. With neither Gordium: Address
    /// nor Revit's Project Address, the address is a step in Setup, first ("needed to know which codes apply"), the gate
    /// waits for it, nothing is sent (anyway neither), and Check zoning only isn't offered; Revit's own Project Address
    /// counts as given.</summary>
    [Fact]
    public void With_no_address_setup_asks_for_it_first_and_the_check_waits_for_it_anyway_too()
    {
        var marks = new Dictionary<Guid, MarkValue>(Facts(true));
        marks.Remove(Marks.Address.Guid);
        var screen = SetupScreen.Build(Model(marks), [], null);
        var first = screen.Steps[0];
        Assert.Equal(Marks.Address, first.Field?.Mark);
        Assert.Equal(SetupSteps.Where, first.Section);
        Assert.False(first.Done);
        Assert.Contains(Marks.Address.Name, screen.Needed);
        Assert.False(screen.Ready);
        Assert.False(SetupSteps.CanStart(screen));
        Assert.False(SetupSteps.ZoningOnly(screen));                        // the district is set: still not without the address
        Assert.True(SetupGate.NeverSent(screen.Needed));                    // never "Check now anyway" without it
        Assert.Equal(PaneWords.NoAddress, PaneWords.FactsFooter(screen, new SetupDraft()));   // the footer: the address first, alone
        // Ben's walkthrough, 2026-12-19: said once, short (the line under the box says why); Continue waits for it
        Assert.Equal("Add the address to continue.", PaneWords.NoAddress);
        Assert.True(SetupSteps.AddressMissing(screen.Steps));
        var noZone = new Dictionary<Guid, MarkValue>(marks);
        noZone.Remove(Marks.Zone.Guid);
        Assert.Equal("Add the address to continue.", PaneWords.FactsFooter(SetupScreen.Build(Model(noZone), [], null), new SetupDraft()));
        // a fact chosen too: the steps where Save is say what it writes, then the address alone; screen 1 says only the
        // address (ScreenOne.ContinueWaits: no Save there)
        var chose = new SetupDraft();
        chose.Choose(Marks.SprinklerSystem, "NFPA 13");
        var chosen = SetupScreen.Build(Model(noZone), [], null, chose);
        Assert.EndsWith(". Add the address to continue.", PaneWords.FactsFooter(chosen, chose), StringComparison.Ordinal);
        Assert.StartsWith("Saves 1 fact", PaneWords.FactsFooter(chosen, chose), StringComparison.Ordinal);
        Assert.Equal("Add the address to continue.", ScreenOne.ContinueWaits(chosen, chose, SetupSteps.Of(chosen, chose)));
        Assert.Equal(SetupStep.Show, SetupGate.Decide(screen.Needed, screen.Needed.ToHashSet()));
        // typed in the box (not saved yet): the step is done
        var draft = new SetupDraft();
        draft.Choose(Marks.Address, "408 Franklin St, Ithaca, NY 14850");
        Assert.True(SetupSteps.Of(screen, draft)[0].Done);
        Assert.False(SetupSteps.AddressMissing(SetupSteps.Of(screen, draft)));
        // Revit's own Project Address counts; its placeholder doesn't
        Assert.DoesNotContain(SetupScreen.Build(Model(marks, "408 Franklin St, Ithaca, NY 14850"), [], null).Steps, s => s.Field?.Mark == Marks.Address);
        Assert.DoesNotContain(Marks.Address.Name, SetupScreen.Build(Model(marks, "408 Franklin St, Ithaca, NY 14850"), [], null).Needed);
        Assert.Contains(SetupScreen.Build(Model(marks, ProjectFacts.RevitPlaceholder), [], null).Steps, s => s.Field?.Mark == Marks.Address);
        Assert.Contains(Marks.Address.Name, SetupScreen.Build(Model(marks, ProjectFacts.RevitPlaceholder), [], null).Needed);
    }

    [Fact]
    public void A_mark_holding_revit_s_placeholder_is_no_address_so_revit_s_own_is_read_by_the_gate_and_the_form_alike()
    {
        // cold review of the blank address: the gate waited for an address the form showed as given, so Save and check
        // only redrew the form
        var marks = new Dictionary<Guid, MarkValue>(Facts(true)) { [Marks.Address.Guid] = new(true, Text: ProjectFacts.RevitPlaceholder) };
        var given = Model(marks, "408 Franklin St, Ithaca, NY 14850");
        Assert.Equal("408 Franklin St, Ithaca, NY 14850", ProjectFacts.Address(given));
        var screen = SetupScreen.Build(given, [], null);
        Assert.DoesNotContain(Marks.Address.Name, screen.Needed);
        Assert.Null(SetupSteps.AddressStep(screen));
        // with Revit's own not given either, both wait for it
        var none = SetupScreen.Build(Model(marks), [], null);
        Assert.Contains(Marks.Address.Name, none.Needed);
        Assert.NotNull(SetupSteps.AddressStep(none));
        // ... and its step is never ticked for the placeholder, kept or typed (cold review round 7: Start lit while the
        // check waited for an address); a real address typed is
        var step = SetupSteps.Of(none, new SetupDraft()).Single(st => st.Field?.Mark == Marks.Address);
        Assert.False(step.Done);
        Assert.False(SetupSteps.CanStart(none));
        var typed = new SetupDraft();
        typed.Choose(Marks.Address, ProjectFacts.RevitPlaceholder);
        Assert.False(SetupSteps.Of(none, typed).Single(st => st.Field?.Mark == Marks.Address).Done);
        typed.Choose(Marks.Address, "408 Franklin St, Ithaca, NY 14850");
        Assert.True(SetupSteps.Of(none, typed).Single(st => st.Field?.Mark == Marks.Address).Done);
    }

    [Fact]
    public async Task With_no_address_nothing_is_sent_even_anyway()
    {
        var marks = new Dictionary<Guid, MarkValue>(Facts(true));
        marks.Remove(Marks.Address.Guid);
        var model = Model(marks);
        var prepared = await ProjectCheck.PrepareAsync(model, model, new NoAsk(), anyway: true, place: PlaceInfo.Ithaca);
        Assert.Null(prepared.Request);
        Assert.Contains(ProjectFacts.AddressNeeded, prepared.Missing);
    }

    private sealed class NoAsk : ILeftOutAsker
    {
        public Task<IReadOnlyList<LeftOutDecision>> AskAsync(JsonObject? lot, JsonArray objects, JsonArray buildings,
                                                             JsonObject definitions, CancellationToken cancel) =>
            throw new InvalidOperationException("never asked: nothing is read without the address");
    }

    /// <summary>Live eval of 288 Linwood: the Codes tab names the city's zoning only where the place has a rulebook.</summary>
    [Fact]
    public void The_codes_tab_names_the_city_s_zoning_only_where_the_place_has_a_rulebook()
    {
        // the calm Setup's line wherever a place is known: no city's zoning named, other laws said to apply
        Assert.Equal(SetupWords.OthersApply, SetupWords.CodesLead(true));
        Assert.Equal(SetupWords.OthersApply, SetupWords.CodesLead(false));
        Assert.DoesNotContain("city's zoning", SetupWords.CodesLead(false), StringComparison.Ordinal);
        Assert.Contains("local laws may apply", SetupWords.CodesLead(false), StringComparison.Ordinal);
    }

    /// <summary>Cold review of the blank address: with no place known the Codes tab named "the state's building codes",
    /// and a check started anyway with no address said only "Set the facts above".</summary>
    [Fact]
    public void With_no_address_the_codes_tab_names_no_place_s_codes_and_a_check_anyway_names_the_address()
    {
        var nowhere = new PlaceInfo(null, null, false, "Address: needed to know which codes apply.", null, null);
        Assert.Null(SetupWords.CodesZoning(nowhere, listed: false));
        Assert.Null(SetupWords.CodesZoning(null, listed: false));
        Assert.Equal(SetupWords.CodesLeadNowhere, SetupWords.CodesLead(null));
        Assert.DoesNotContain("state", SetupWords.CodesLead(null), StringComparison.OrdinalIgnoreCase);
        Assert.True(SetupWords.CodesZoning(PlaceInfo.Ithaca, listed: true));
        Assert.False(SetupWords.CodesZoning(NewYorkState, listed: true));
        Assert.True(SetupWords.CodesZoning(null, listed: true));          // a list with no place answer: the City's, as before
        var marks = new Dictionary<Guid, MarkValue>(Facts(true));
        marks.Remove(Marks.Address.Guid);
        var model = Model(marks);
        var notSet = SetupFacts.NotSent(model, ProjectFacts.Read(model, PlaceInfo.Ithaca));
        Assert.Equal(Marks.Address, notSet[0]);
        Assert.Equal(SetupWords.NoAddressSent, SetupWords.NothingSent(StreetRefusal.None, notSet, "building"));
    }

    /// <summary>Ben, 2026-12-08: the place is never read from the address's words. A place with zoning is sent only as
    /// a Look up found the lot there, saved for the address it was found at; a worker's answer naming the City for the
    /// address alone (an older worker, one that read the words) is never sent.</summary>
    [Fact]
    public void The_city_is_sent_only_as_a_look_up_saved_it_for_this_address_never_from_the_worker_s_reading_of_the_words()
    {
        // a Look up's place, for this address: sent, with no answer from the worker yet
        var saved = ProjectFacts.Read(Model(Placed(Facts(true))));
        Assert.Equal(ProjectFacts.Jurisdiction, (string?)saved.Facts["jurisdiction"]);
        Assert.Equal(ProjectFacts.Jurisdiction, ProjectFacts.Placed(Model(Placed(Facts(true)))));
        // the City said by the worker with none saved: never sent (the worker places the address itself)
        var unsaved = ProjectFacts.Read(Model(Facts(true)), PlaceInfo.Ithaca);
        Assert.Null(unsaved.Facts["jurisdiction"]);
        // saved for another address (retyped since): no place, the state-wide place's answer taken again
        var moved = new Dictionary<Guid, MarkValue>(Placed(Facts(true))) { [Marks.Address.Guid] = new(true, Text: "1 Main St, Lansing, NY 14850") };
        Assert.Null(ProjectFacts.Placed(Model(moved)));
        Assert.Null(ProjectFacts.Read(Model(moved), PlaceInfo.Ithaca).Facts["jurisdiction"]);
        Assert.Equal(Statewide, (string?)ProjectFacts.Read(Model(moved), NewYorkState).Facts["jurisdiction"]);
        // ... and the state-wide answer never stands beside a place saved for this address
        Assert.Equal(ProjectFacts.Jurisdiction, (string?)ProjectFacts.Read(Model(Placed(Facts(true))), NewYorkState).Facts["jurisdiction"]);
    }

    [Fact]
    public void A_saved_place_holds_only_for_the_address_it_was_found_at()
    {
        var mark = SavedPlace.Write(ProjectFacts.Jurisdiction, "408 Franklin St, Ithaca, NY 14850");
        Assert.Equal(ProjectFacts.Jurisdiction, SavedPlace.For(mark, "408 Franklin St, Ithaca, NY 14850"));
        Assert.Equal(ProjectFacts.Jurisdiction, SavedPlace.For(mark, "408  franklin st\r\nIthaca, NY 14850"));   // Revit's two lines
        Assert.Null(SavedPlace.For(mark, "408 Franklin St, Ithaca, NY 14851"));
        Assert.Null(SavedPlace.For(mark, null));
        Assert.Null(SavedPlace.For("regulations/jurisdictions/new_york/ithaca_city", "408 Franklin St, Ithaca, NY 14850"));  // typed by hand
        Assert.Null(SavedPlace.For("", "408 Franklin St, Ithaca, NY 14850"));
        Assert.Null(SavedPlace.For(" | 408 Franklin St, Ithaca, NY 14850", "408 Franklin St, Ithaca, NY 14850"));
    }

    private static AddressFinding Found(string status, string? place, string address = "suggested") =>
        AddressFinding.Read(System.Text.Json.JsonDocument.Parse(
            "{\"status\": \"" + status + "\", \"message\": \"\", \"facts\": {}, \"details\": {\"address\": {\"status\": \"" + address + "\"}}"
            + (place is null ? "" : ", \"place\": \"" + place + "\"") + "}").RootElement);

    [Fact]
    public void A_look_up_saves_the_place_only_where_the_parcel_map_found_the_lot()
    {
        const string at = "408 Franklin St, Ithaca, NY 14850";
        Assert.Equal(SavedPlace.Write(ProjectFacts.Jurisdiction, at), SetupFacts.PlaceFound(Found("found", ProjectFacts.Jurisdiction), at));
        // a place said beside any other answer is never taken (only a lot found on the place's own parcel)
        Assert.Null(Found("outside_city", ProjectFacts.Jurisdiction).Place);
        // the maps placing the lot in another town take a place back, for this address (review round 6: with its address)
        Assert.Equal(SavedPlace.Outside(at), SetupFacts.PlaceFound(Found("outside_city", ProjectFacts.Jurisdiction), at));
        // review of 000e13026: a point the lookup doubts never places the lot (it may be another address's parcel)...
        Assert.Null(SetupFacts.PlaceFound(Found("found", ProjectFacts.Jurisdiction, "needs_review"), at));
        // ... and an answer a service down can give changes nothing (a place found before for this address stays)
        foreach (var status in new[] { "offline", "not_found", "multiple", "error" })
            Assert.Null(SetupFacts.PlaceFound(Found(status, null), at));
        Assert.Null(SetupFacts.PlaceFound(Found("found", null), at));                    // found, but no place said
        Assert.Null(SetupFacts.PlaceFound(AddressFinding.Failed("The maps didn't answer"), at));
        // written on Save beside the facts, once (none when the mark holds it already), for the address saved
        const string buffalo = "365 Connecticut St, Buffalo, NY";
        var draft = new SetupDraft();
        Assert.Null(SetupFacts.PlaceWrite(Model(Facts(true)), draft, buffalo));
        draft.Choose(Marks.Place, SavedPlace.Write(ProjectFacts.Jurisdiction, buffalo));
        var write = SetupFacts.PlaceWrite(Model(Facts(true)), draft, buffalo);
        Assert.NotNull(write);
        Assert.Equal(Marks.Place, write.Mark);
        Assert.Equal(SetupFacts.ProjectInformation, write.Element);
        Assert.Null(SetupFacts.PlaceWrite(Model(Facts(true)), draft, at));               // another address saved: never
    }

    /// <summary>The place a Look up found is no form field (cold review of the code-book ticks, #457): its raw text
    /// ("regulations/jurisdictions/… | address") showed as a box under More facts, and Save counted the address and
    /// the place as two facts. It is written with the address, by PlaceWrite.</summary>
    [Fact]
    public void The_place_a_look_up_found_is_no_form_field_and_goes_with_its_address()
    {
        const string at = "408 Franklin St, Ithaca, NY 14850";
        var model = Model(Facts(false));
        var draft = new SetupDraft();
        draft.Choose(Marks.Address, at);
        draft.Choose(Marks.Place, SavedPlace.Write(ProjectFacts.Jurisdiction, at));
        var screen = SetupScreen.Build(model, [], null, draft);
        Assert.DoesNotContain(screen.Fields, f => f.Mark == Marks.Place);
        Assert.Equal(1, PaneWords.Unsaved(screen, draft));                  // the address alone
        Assert.NotNull(SetupFacts.PlaceWrite(model, draft, at));            // still saved, with it
        // a Look up that changes only the place (the address saved already): one fact to save, unsaved for a check
        // from the header (review of 6ee3d2924: Check again ran under the saved place, the Codes tab showing the new one)
        var saved = Model(new Dictionary<Guid, MarkValue>(Facts(false)) { [Marks.Address.Guid] = new(true, Text: at) });
        var placeOnly = new SetupDraft();
        placeOnly.Choose(Marks.Place, SavedPlace.Write(ProjectFacts.Jurisdiction, at));
        var only = SetupScreen.Build(saved, [], null, placeOnly);
        Assert.True(SetupFacts.PlaceChanged(only, placeOnly));
        Assert.True(SetupGate.Unsaved(only, placeOnly));
        Assert.Equal(1, PaneWords.Unsaved(only, placeOnly));
        Assert.True(PaneWords.AnyUnsaved(only, placeOnly));
        Assert.Contains("Saves 1 fact", PaneWords.FactsFooter(only, placeOnly), StringComparison.Ordinal);
        // the lot found outside the place since: outside over the place saved is a change too
        var placed = Model(new Dictionary<Guid, MarkValue>(Facts(false))
        {
            [Marks.Address.Guid] = new(true, Text: at), [Marks.Place.Guid] = new(true, Text: SavedPlace.Write(ProjectFacts.Jurisdiction, at)),
        });
        var outside = new SetupDraft();
        outside.Choose(Marks.Place, SavedPlace.Outside(at));
        Assert.True(SetupFacts.PlaceChanged(SetupScreen.Build(placed, [], null, outside), outside));
        Assert.False(SetupFacts.PlaceChanged(SetupScreen.Build(placed, [], null, new SetupDraft()), new SetupDraft()));
        var flow = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "SetupFlow.cs"));
        Assert.Contains("return SetupGate.Unsaved(Screen(), Draft) ? PaneWords.CheckUnsaved : null;", flow, StringComparison.Ordinal);
    }

    /// <summary>Review round 6 of the place: rounds 2 to 5 each found a way the form's place and the check's parted,
    /// because a bare "" carried no address and the last lookup was remembered beside the place. Now the place is one
    /// state, the place and the address it was found for, and each round's case is a consequence of it.</summary>
    [Fact]
    public void The_place_is_one_state_the_place_and_the_address_it_was_found_for()
    {
        const string h = "408 Franklin St, Ithaca, NY 14850", a = "10 Main St, Buffalo, NY 14202";
        const string j = ProjectFacts.Jurisdiction;
        var cityH = SavedPlace.Write(j, h);
        var model = Model(new Dictionary<Guid, MarkValue>(Facts(false))
        {
            [Marks.Address.Guid] = new(true, Text: h), [Marks.Place.Guid] = new(true, Text: cityH),
        });
        // a place says something only of the address it was found for (its case and spaces aside)
        Assert.Equal(j, SavedPlace.Found(cityH, h));
        Assert.Null(SavedPlace.Found(cityH, a));
        Assert.Equal("", SavedPlace.Found(SavedPlace.Outside(a), "10 MAIN ST,  Buffalo, NY 14202"));
        Assert.Null(SavedPlace.For(SavedPlace.Outside(a), a));                         // outside: no jurisdiction sent
        Assert.Null(SavedPlace.Found("", a));                                          // a bare "" from before: nothing said
        foreach (var foundForA in new[] { SavedPlace.Write(j, a), SavedPlace.Outside(a) })
        {
            var d = new SetupDraft();
            SetupFacts.LookingUp(d, h, a);
            d.Choose(Marks.Place, foundForA);                                         // the lookup's answer for A
            Assert.Equal(SavedPlace.Found(foundForA, a), SetupFacts.PlaceAt(d, cityH, SetupFacts.AddressNow(d, h)));
            Assert.NotNull(SetupFacts.PlaceWrite(model, d, a));                       // saved with A: right
            // round 2: H typed back, or the box emptied: THE place is H's saved one, and A's is never written over it
            foreach (var typed in new[] { h, "" })
            {
                SetupFacts.Typed(d, Marks.Address, typed);
                Assert.Equal(j, SetupFacts.PlaceAt(d, cityH, SetupFacts.AddressNow(d, h)));
                Assert.Null(SetupFacts.PlaceWrite(model, d, h));
                var screen = SetupScreen.Build(model, [], null, d);
                Assert.False(SetupFacts.PlaceChanged(screen, d));
                Assert.Equal(0, PaneWords.Unsaved(screen, d));
            }
            // round 4: the box back at A, a space typed: A's place again, as found
            SetupFacts.Typed(d, Marks.Address, a + " ");
            Assert.Equal(SavedPlace.Found(foundForA, a), SetupFacts.PlaceAt(d, cityH, SetupFacts.AddressNow(d, h)));
        }
        // round 3: H typed back while A's lookup ran; the answer, back after, is A's and says nothing of H
        foreach (var answer in new[] { Found("found", j), Found("outside_city", j) })
        {
            var racing = new SetupDraft();
            SetupFacts.LookingUp(racing, h, a);
            SetupFacts.Typed(racing, Marks.Address, h);
            SetupFacts.LookedUp(racing, answer, a);
            Assert.Equal(j, SetupFacts.PlaceAt(racing, cityH, SetupFacts.AddressNow(racing, h)));
            Assert.Null(SetupFacts.PlaceWrite(model, racing, h));
        }
        // round 5: the lookup's words show only while what it found is THE place (Undo changes, Revit's Undo)
        var outsideA = new AddressLookupState(a, null, Found("outside_city", j));
        var inCityA = new AddressLookupState(a, null, Found("found", j));
        var none = new SetupDraft();
        Assert.Null(SetupFacts.LookupShown(outsideA, none, SavedPlace.Write(j, a), a));  // outside found, the City saved
        Assert.Same(outsideA, SetupFacts.LookupShown(outsideA, none, SavedPlace.Outside(a), a));
        Assert.Null(SetupFacts.LookupShown(inCityA, none, null, a));                      // the City found, none held
        Assert.Same(inCityA, SetupFacts.LookupShown(inCityA, none, SavedPlace.Write(j, a), a));
        Assert.Same(outsideA, SetupFacts.LookupShown(outsideA, none, cityH, h));          // another address: "Found for A…"
        var running = new AddressLookupState(a, null, null);
        Assert.Same(running, SetupFacts.LookupShown(running, none, cityH, a));
        var doubtful = new AddressLookupState(a, null, Found("found", j, "needs_review"));
        Assert.Same(doubtful, SetupFacts.LookupShown(doubtful, none, null, a));           // it placed nothing for sure
        // the pane uses these, and decides the place nowhere else
        var flow = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "SetupFlow.cs"));
        Assert.Contains("Type: (mark, value) => SetupFacts.Typed(Draft, mark, value),", flow, StringComparison.Ordinal);
        Assert.Contains("SetupFacts.LookingUp(Draft, ", flow, StringComparison.Ordinal);
        Assert.Contains("SetupFacts.LookedUp(Draft, found, sent);", flow, StringComparison.Ordinal);
        Assert.Contains("SetupFacts.LookupShown(_lookup, Draft, PlaceSaved(), AddressNow()),", flow, StringComparison.Ordinal);
        Assert.Contains("return SetupFacts.SaveWrites(_model!, Draft, Screen());", flow, StringComparison.Ordinal);
        Assert.Contains("SetupFacts.PlaceAt(Draft, PlaceSaved(), AddressNow())", flow, StringComparison.Ordinal);
        Assert.DoesNotContain("Draft.Choose(Marks.Place", flow, StringComparison.Ordinal);
        Assert.DoesNotContain("SavedPlace.For(", flow, StringComparison.Ordinal);
        // round 6: the options shown are those asked for the place held, and the view tests an address as the place does
        Assert.Contains("SetupFacts.OptionsFor(_options, _optionsAddress, _optionsPlace, AddressNow(), PlaceNow())", flow, StringComparison.Ordinal);
        Assert.Contains("ProjectFacts.Address(model), ProjectFacts.Placed(model))).Fields;", flow, StringComparison.Ordinal);
        var view = Env.SetupUi;
        // the lookup's lines on step 1 and the code books step's outside-the-place banner (GOD-21: the step's heading names
        // the place, never "Codes in force at" an address, so its own LookupFor went)
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(view, @"SetupFacts\.LookupFor\(").Count);
        Assert.True(SetupFacts.LookupFor(new AddressLookupState(h, null, null), "408 FRANKLIN ST,  ithaca, NY 14850"));
        Assert.Null(SetupFacts.OptionsFor(new PlaceOptions([], [], new Dictionary<string, IReadOnlyList<UseChoice>>()), a, j, a, null));
    }
}
