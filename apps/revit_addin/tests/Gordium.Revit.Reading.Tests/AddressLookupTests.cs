using System.Text.Json;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The Setup form's address (AddressLookup.cs, GOD-6): the real lookup (design_checker.lookup_box over
/// site_lookup's recorded map answers, no live call) read into the form's words; the district offered only when it is
/// one Gordium has rules for, and never set by the lookup itself (the architect's Use, then Save); an address outside
/// the City, or not found, says so and offers nothing; a fact the lookup didn't give is never read as "none".</summary>
public sealed class AddressLookupTests
{
    private static readonly string[] Zones = ["R-1a", "R-1b", "R-2a"];

    /// <summary>The lookup's last line for a recorded address (site_lookup/tests/fixtures), run as the form runs it.</summary>
    private static AddressFinding Looked(string address, string fixture) =>
        AddressFinding.Read(AddressLookupRun.Run(Env.Real(), address, fixture));

    [Fact]
    public void A_found_lot_is_said_in_plain_words_with_its_sources()
    {
        var f = Looked("106 Ithaca Rd", "106_ithaca_rd");
        Assert.True(f.Found);
        Assert.False(f.OutsidePlace);
        Assert.Equal("R-1b", f.Zone);
        Assert.Equal("500700-84.-2-6", f.Parcel);
        Assert.Equal(7033.8, f.LotArea);
        Assert.Equal("no", f.CornerLot);
        Assert.Equal(
        [
            "Found: 106 Ithaca Road, Ithaca, NY, 14850",
            "The City's zoning map shows R-1b.",
            "Tax parcel 500700-84.-2-6, about 7,034 sq ft on the tax map (±2 ft at its edges).",
            "On one street: not a corner lot.",
            "No historic district, gorge or flood overlay found on the City's or FEMA's maps.",
        ], f.Lines.Select(l => l.Words));
        Assert.All(f.Lines, l => Assert.False(l.Doubt));
        Assert.StartsWith("From ", f.SourcesLine, StringComparison.Ordinal);
        Assert.Contains("City of Ithaca zoning map", f.SourcesLine, StringComparison.Ordinal);
        Assert.EndsWith("checked 2026-10-20.", f.SourcesLine, StringComparison.Ordinal);
    }

    /// <summary>The district is offered only by the architect's click, and only one Gordium has rules for; the corner
    /// lot beside it. Nothing is offered from a lot not found.</summary>
    [Fact]
    public void The_district_is_offered_only_when_gordium_has_its_rules()
    {
        var f = Looked("106 Ithaca Rd", "106_ithaca_rd");
        var offers = f.Offers(Zones);
        Assert.Equal([(Marks.Zone, "R-1b"), (Marks.CornerLot, "No")], offers.Select(o => (o.Mark, o.Value)));
        Assert.Equal("Use R-1b and not a corner lot", AddressFinding.UseWords(offers));
        // a district Gordium has no rulebook for is said, never offered; nor before the place's districts are known
        Assert.Equal([Marks.CornerLot], f.Offers(["R-2a"]).Select(o => o.Mark));
        Assert.Equal([Marks.CornerLot], f.Offers(null).Select(o => o.Mark));
        Assert.Null(AddressFinding.UseWords([]));
    }

    /// <summary>Found, the zoning district is still the architect's to choose: the lookup alone sets no field and no
    /// step (Marks.Zone: Gordium never fills it from a lookup); chosen with Use, Save writes it with the rest.</summary>
    [Fact]
    public void The_lookup_alone_sets_nothing()
    {
        var f = Looked("106 Ithaca Rd", "106_ithaca_rd");
        var model = new RevitModel { Document = "house.rvt", ProjectMarks = new Dictionary<Guid, MarkValue>() };
        var options = new PlaceOptions(Zones, [("one_family_detached", "One-family dwelling, detached")], new Dictionary<string, IReadOnlyList<UseChoice>>());
        var draft = new SetupDraft();
        var screen = SetupScreen.Build(model, [], options, draft, lookup: new AddressLookupState("106 Ithaca Rd", null, f));
        Assert.Null(screen.Fields.Single(x => x.Mark == Marks.Zone).Current);
        Assert.False(screen.Steps.Single(s => s.Field?.Mark == Marks.Zone).Done);
        Assert.Equal(0, PaneWords.Unsaved(screen, draft));
        Assert.Contains(Marks.Zone.Name, screen.Needed);
        foreach (var (mark, value, _) in f.Offers(screen.Zones))
            draft.Choose(mark, value);                     // the Use button
        var chosen = SetupScreen.Build(model, [], options, draft, lookup: screen.Lookup);
        Assert.True(chosen.Steps.Single(s => s.Field?.Mark == Marks.Zone).Done);
        var (writes, problems) = draft.Writes(chosen.Fields);
        Assert.Empty(problems);
        Assert.Equal([(Marks.Zone, "R-1b"), (Marks.CornerLot, (string?)null)], writes.Select(w => (w.Mark, w.Value.Text)));
        Assert.Equal(0, writes.Single(w => w.Mark == Marks.CornerLot).Value.Integer);
    }

    [Fact]
    public void An_address_outside_the_city_or_not_found_says_so_and_offers_nothing()
    {
        var town = Looked("953 Danby Rd", "953_danby_rd_town");
        Assert.True(town.OutsidePlace);
        Assert.False(town.Found);
        Assert.Contains("Town of Ithaca", Assert.Single(town.Lines).Words, StringComparison.Ordinal);
        Assert.True(town.Lines[0].Doubt);
        Assert.Empty(town.Offers(["R-1b", "R-2a"]));
        var none = Looked("12345 Nowhere Blvd", "not_found");
        Assert.Equal("not_found", none.Status);
        Assert.Empty(none.Offers(Zones));
        Assert.StartsWith("Couldn't find this address", Assert.Single(none.Lines).Words, StringComparison.Ordinal);
    }

    /// <summary>A lot on two streets: the map leaves the corner lot to ask (never offered), and the lookup's question is
    /// said; the district the map doesn't say is said as not said, never guessed.</summary>
    [Fact]
    public void What_the_map_leaves_open_is_said_never_filled()
    {
        var f = Looked("601 Hancock St", "601_hancock_st");
        Assert.True(f.Found);
        Assert.Null(f.CornerLot);
        Assert.Null(f.Zone);
        Assert.Empty(f.Offers(Zones));
        var words = f.Lines.Select(l => l.Words).ToList();
        Assert.Contains("This lot isn't on the City's zoning map: choose the district.", words);   // the lookup's own reason
        Assert.DoesNotContain("The City's zoning map doesn't say a district here: choose it below.", words);   // said once, by it
        Assert.Contains(f.Lines, l => l.Doubt && l.Words.Contains("faces two streets", StringComparison.Ordinal));
        Assert.Contains(f.Lines, l => l.Doubt && l.Words.StartsWith("Overlays aren't checked", StringComparison.Ordinal));
        Assert.DoesNotContain(words, w => w.StartsWith("No historic district", StringComparison.Ordinal));   // never "none found"
    }

    /// <summary>Read tolerantly: a fact missing, or of another kind, is not found, and an overlays list the lookup didn't
    /// give is never said as "no overlay found".</summary>
    [Fact]
    public void A_fact_not_given_is_never_read_as_none()
    {
        using var doc = JsonDocument.Parse("""{"status": "found", "facts": {"zone": {"value": 5}, "lot": {"value": {"area_sf": "big"}}}}""");
        var f = AddressFinding.Read(doc.RootElement);
        Assert.True(f.Found);
        Assert.Null(f.Zone);
        Assert.Null(f.LotArea);
        Assert.Null(f.Overlays);
        Assert.DoesNotContain(f.Lines, l => l.Words.Contains("overlay", StringComparison.Ordinal));
        using var empty = JsonDocument.Parse("[]");
        Assert.Equal("error", AddressFinding.Read(empty.RootElement).Status);
        Assert.Empty(AddressFinding.Failed("x").Offers(Zones));
        Assert.Equal(["x"], AddressFinding.Failed("x").Lines.Select(l => l.Words));
    }

    /// <summary>A district the lookup itself doubts (part of the lot off the map, a lot that may be the wrong one) is
    /// said with the lookup's reason and never offered; a lot the map draws in two districts says so, offering neither;
    /// a fact with no standing said is never offered.</summary>
    [Fact]
    public void A_fact_the_lookup_doubts_is_said_with_its_reason_and_never_offered()
    {
        static AddressFinding Of(string json)
        {
            using var doc = JsonDocument.Parse(json);
            return AddressFinding.Read(doc.RootElement);
        }
        var partly = Of("""{"status": "found", "facts": {"zone": {"value": "R-1b"}, "corner_lot": {"value": "no"}}, "details": {"zone": {"status": "needs_review", "reason": "Only 62% of this lot is on the City's zoning map: check the district."}, "corner_lot": {"status": "suggested"}, "lot": {"status": "suggested"}}}""");
        Assert.Equal([Marks.CornerLot], partly.Offers(Zones).Select(o => o.Mark));
        Assert.Contains(partly.Lines, l => l.Doubt && l.Words == "Only 62% of this lot is on the City's zoning map: check the district.");
        Assert.DoesNotContain(partly.Lines, l => l.Words == "The City's zoning map shows R-1b.");
        // the lot itself doubted: nothing read off it is offered
        var wrongLot = Of("""{"status": "found", "facts": {"zone": {"value": "R-1b"}, "corner_lot": {"value": "no"}}, "details": {"zone": {"status": "suggested"}, "corner_lot": {"status": "suggested"}, "lot": {"status": "needs_review", "reason": "Worked out on a lot that may be the wrong one."}}}""");
        Assert.Empty(wrongLot.Offers(Zones));
        Assert.Contains(wrongLot.Lines, l => l.Doubt && l.Words == "Worked out on a lot that may be the wrong one.");
        // two districts on the lot
        var two = Of("""{"status": "found", "facts": {"zone": {"value": ["R-1b", "R-2a"]}}, "details": {"zone": {"status": "needs_review"}, "lot": {"status": "suggested"}}}""");
        Assert.Empty(two.Offers(Zones));
        Assert.Contains(two.Lines, l => l.Doubt && l.Words.Contains("more than one district on the lot (R-1b and R-2a)", StringComparison.Ordinal));
        // no standing said: never offered
        var unsaid = Of("""{"status": "found", "facts": {"zone": {"value": "R-1b"}}}""");
        Assert.Empty(unsaid.Offers(Zones));
        Assert.Contains(unsaid.Lines, l => l.Doubt && l.Words.StartsWith("The City's zoning map shows R-1b, but the lookup isn't sure", StringComparison.Ordinal));
    }

    /// <summary>An address is sent as one argument, never one the lookup would read as its own option.</summary>
    [Theory]
    [InlineData("  106 Ithaca Rd ", "106 Ithaca Rd")]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    [InlineData("--fixture x", null)]
    [InlineData("-1 Main St", null)]
    [InlineData("106 Ithaca Rd\r\nIthaca, NY 14850", "106 Ithaca Rd, Ithaca, NY 14850")]   // Revit's Project Address, two lines
    [InlineData("106 Ithaca Rd\n\n  Ithaca ", "106 Ithaca Rd, Ithaca")]
    public void Only_an_address_is_sent(string? typed, string? sent) => Assert.Equal(sent, AddressLookupRun.Sendable(typed));

    // ---- screen 1 after the lookup (Ben's walkthrough, 2026-12-19) -----------------------------------------------------

    private static (RevitModel Model, PlaceOptions Options) House() =>
        (new RevitModel { Document = "house.rvt", ProjectMarks = new Dictionary<Guid, MarkValue>() },
         new PlaceOptions(Zones, [("one_family_detached", "One-family dwelling, detached")], new Dictionary<string, IReadOnlyList<UseChoice>>()));

    /// <summary>What the lookup stands by fills in by itself (with its map as source), never a fact it doubts, never over a
    /// value chosen or held; a district it isn't sure of is asked on its own row, never filled.</summary>
    [Fact]
    public void Sure_facts_fill_in_unsure_ones_are_asked_never_filled()
    {
        var f = Looked("106 Ithaca Rd", "106_ithaca_rd");
        var (model, options) = House();
        var draft = new SetupDraft();
        draft.Choose(Marks.Address, "106 Ithaca Rd");
        var lookup = new AddressLookupState("106 Ithaca Rd", null, f);
        var screen = SetupScreen.Build(model, [], options, draft, lookup: lookup);
        var fills = ScreenOne.Fills(screen, draft);
        Assert.Equal([(Marks.Zone, "R-1b"), (Marks.CornerLot, "No")], fills.Select(x => (x.Mark, x.Value)));
        Assert.Equal("From " + f.Sources["zone"], fills.Single(x => x.Mark == Marks.Zone).Source);   // the map named, never the fallback
        Assert.Null(ScreenOne.ZoneAsk(screen, draft));                      // sure and nothing held: filled, not asked
        // the architect's own district stands: never filled over, and the map's asked beside it
        var own = new SetupDraft();
        own.Choose(Marks.Address, "106 Ithaca Rd");
        own.Choose(Marks.Zone, "R-2a");
        var ownScreen = SetupScreen.Build(model, [], options with { }, own, lookup: lookup);
        Assert.DoesNotContain(ScreenOne.Fills(ownScreen, own), x => x.Mark == Marks.Zone);
        // the lookup not sure of the district: never filled; nothing shown, its doubt said on the district field itself
        // (ScreenOne.Doubt), never a second "Accept?" row; another district held: "Map shows R-1b, not sure. Accept?"
        var doubted = f with { Statuses = new Dictionary<string, string>(f.Statuses) { ["zone"] = "needs_review" } };
        var asked = SetupScreen.Build(model, [], options, draft, lookup: new AddressLookupState("106 Ithaca Rd", null, doubted));
        Assert.DoesNotContain(ScreenOne.Fills(asked, draft), x => x.Mark == Marks.Zone);
        Assert.Null(ScreenOne.ZoneAsk(asked, draft));
        Assert.Equal(("R-1b", false), ScreenOne.Doubt(asked, draft) is { } d ? (d.Zone, d.Shown) : default);
        var heldOther = model with { ProjectMarks = new Dictionary<Guid, MarkValue> { [Marks.Zone.Guid] = new(true, Text: "R-2a") } };
        var other = SetupScreen.Build(heldOther, [], options, draft, lookup: new AddressLookupState("106 Ithaca Rd", null, doubted));
        Assert.Equal(("R-1b", "Map shows R-1b, not sure. Accept?"), ScreenOne.ZoneAsk(other, draft) is { } a ? (a.Value, a.Words) : default);
        Assert.Null(ScreenOne.Doubt(other, draft));                         // R-2a is the architect's own: no doubt on it
        // a lookup for another address fills nothing
        var moved = new SetupDraft();
        moved.Choose(Marks.Address, "110 Ithaca Rd");
        Assert.Empty(ScreenOne.Fills(SetupScreen.Build(model, [], options, moved, lookup: lookup), moved));
        // the found line, short; every line to check kept, folded under one
        Assert.StartsWith("Found 106 Ithaca R", ScreenOne.FoundShort(f, zoning: true), StringComparison.Ordinal);
        Assert.EndsWith(" · R-1b", ScreenOne.FoundShort(f, zoning: true), StringComparison.Ordinal);
        Assert.DoesNotContain("R-1b", ScreenOne.FoundShort(f, zoning: false), StringComparison.Ordinal);
        Assert.Equal(f.Lines.Where(l => l.Doubt).Select(l => l.Words), ScreenOne.ToCheck(f));
        Assert.Equal("1 thing to review", ScreenOne.ToCheckLine(1));
        Assert.Equal("3 things to review", ScreenOne.ToCheckLine(3));
    }

    /// <summary>GOD-21 walkthrough (2026-12-19, 05_step1_review): the lookup wasn't sure of the district (CBD-60), yet the
    /// field showed it with its map's chip and the doubt sat in a closed fold. A district the lookup doubts, shown on the
    /// field (held, or filled), is said on the field itself and is no answer until the architect confirms it or changes
    /// it: the step isn't done, Continue waits, and no check is sent on it, anyway or not (never a pass resting on it).</summary>
    /// <summary>GOD-21 walkthrough (05_step1_review): the doubted district's chip said "…zoning map, used live" beside the
    /// doubt. While the doubt is said on the field the chip names the map, "not sure"; otherwise it is unchanged.</summary>
    [Fact]
    public void A_doubted_districts_chip_says_not_sure_never_used_live()
    {
        const string source = "From City of Ithaca zoning map, used live";
        var shown = new ZoneDoubt("CBD-60", true, ScreenOne.DoubtWords, null);
        Assert.Equal("From City of Ithaca zoning map, not sure", ScreenOne.ChipWords(source, shown));
        Assert.Equal(source, ScreenOne.ChipWords(source, null));
        Assert.Equal(source, ScreenOne.ChipWords(source, shown with { Shown = false }));
        Assert.Contains("ScreenOne.ChipWords(source, ScreenOne.Doubt(_screen, _draft))",
                        File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ProjectStep.cs")), StringComparison.Ordinal);
    }

    /// <summary>Merge of #541 (the Project details / Results tabs): the Results tab shows the kept results again, so a
    /// Look up that doubts the district they were checked on (with the field showing it) forgets the answer Check may
    /// show again (Check runs, and the setup gate asks for the district) and greys them, every stale wording saying the
    /// district is in doubt, never that the model changed or that they stand.</summary>
    [Fact]
    public void Results_checked_on_a_district_now_in_doubt_are_greyed_and_never_kept()
    {
        var at = new DateTime(2026, 12, 20, 14, 32, 0);
        var doubted = ResultRows.Stale(new ResultModel(Verdict.Complies, "Complies", "c", [], [], ""), at, ScreenOne.DoubtedSince(at), StaleReason.ZoneDoubted);
        Assert.Equal(StaleReason.ZoneDoubted, doubted.StaleKind);
        Assert.StartsWith("Gordium isn't sure of the district since this check (14:32)", doubted.Stale, StringComparison.Ordinal);
        Assert.Equal("District in doubt after 14:32", PaneWords.StaleStrip(StaleReason.ZoneDoubted, at));
        foreach (var words in new[]
                 {
                     PaneWords.StaleSub(StaleReason.ZoneDoubted, at), PaneWords.StaleDetail(at, StaleReason.ZoneDoubted),
                     PaneWords.StaleStep(StaleReason.ZoneDoubted), PaneWords.StaleBadgeTip(StaleReason.ZoneDoubted, "14:32"),
                     PaneWords.StaleSelection("2 results mentioned it", "14:32", StaleReason.ZoneDoubted),
                     PaneWords.StaleSummaryRefusal("14:32", StaleReason.ZoneDoubted), PaneWords.StaleTitle(StaleReason.ZoneDoubted, at),
                     PaneWords.StaleWords(StaleReason.ZoneDoubted, at), CheckWords.UpdateName(StaleReason.ZoneDoubted, at),
                 })
        {
            Assert.DoesNotContain("model changed", words, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("district", words, StringComparison.Ordinal);
        }
        // the district the results rest on is the saved one (review round 2 of the merge): R-1b saved and doubted stays
        // in doubt when another district is picked in the form (not saved) and until R-1b itself is confirmed
        var f = Looked("106 Ithaca Rd", "106_ithaca_rd");
        var unsure = f with { Statuses = new Dictionary<string, string>(f.Statuses) { ["zone"] = "needs_review" } };
        var lookup = new AddressLookupState("106 Ithaca Rd", null, unsure);
        var (house, options) = House();
        // the saved address and district: what a check is sent with
        var held = house with { ProjectAddress = "106 Ithaca Rd", ProjectMarks = new Dictionary<Guid, MarkValue> { [Marks.Zone.Guid] = new(true, Text: "R-1b") } };
        var draft = new SetupDraft();
        SetupScreen Screen() => SetupScreen.Build(held, [], options, draft, lookup: lookup);
        Assert.True(ScreenOne.HeldDoubted(Screen(), draft));
        Assert.Equal("R-1b", Screen().ZoneHeld);
        // Zoning unticked in the form, not saved: the district row goes, and changes nothing: the check was sent with the
        // saved books and the saved, doubted district (review round 5 of #542)
        var ithaca = options with { Place = PlaceInfo.Ithaca,                 // no books, as the worker sends it: PlaceSent fills them
                                    Codes = [new("City of Ithaca Code, Chapter 325 Zoning", "City of Ithaca", null, "covers", "checks", "Zoning", null) { Key = CodeBookTicks.Zoning },
                                             new("2025 Residential Code of New York State (RCNYS)", "New York State", null, "covers", "checks", "Egress", null) { Key = "new_york/new_york_state_residential" }] };
        var untick = new SetupDraft();
        untick.Choose(Marks.CodeBooks, SavedBooks.Write(ProjectFacts.Jurisdiction, ["new_york/new_york_state_residential"]));
        var unticked = SetupScreen.Build(held, [], ithaca, untick, lookup: lookup);
        Assert.DoesNotContain(unticked.Fields, x => x.Mark == Marks.Zone);
        Assert.True(ScreenOne.HeldDoubted(unticked, untick));
        // the same books saved: the check sends no district, so a stale district mark is held by none, never doubted,
        // never blocking a check the form gives no way to confirm (review round 6 of #542)
        var savedOut = held with { ProjectMarks = new Dictionary<Guid, MarkValue>(held.ProjectMarks)
        {
            [Marks.CodeBooks.Guid] = new(true, Text: SavedBooks.Write(ProjectFacts.Jurisdiction, ["new_york/new_york_state_residential"])),
            [Marks.Place.Guid] = new(true, Text: SavedPlace.Write(ProjectFacts.Jurisdiction, "106 Ithaca Rd")),
        } };
        Assert.Null(ProjectFacts.Read(savedOut, CodeBookTicks.PlaceSent(ithaca)).Facts["zone"]);    // the check itself sends no district
        var outScreen = SetupScreen.Build(savedOut, [], ithaca, new SetupDraft(), lookup: lookup);
        Assert.Null(outScreen.ZoneHeld);
        Assert.False(ScreenOne.HeldDoubted(outScreen, null));
        // another address typed (not saved), its options the state-wide place with no zoning: the check in flight was
        // sent with the saved address and R-1b, so its results stay in doubt (review round 7 of #542)
        var typedB = new SetupDraft();
        typedB.Choose(Marks.Address, "953 Danby Rd");
        var stateWide = options with { Place = new PlaceInfo("regulations/jurisdictions/new_york/new_york_statewide", "New York State", false, null, "Local zoning is not checked", null) { Address = "953 Danby Rd" } };   // the worker names the address it placed
        var typedScreen = SetupScreen.Build(held, [], stateWide, typedB, lookup: lookup);
        Assert.Equal("R-1b", typedScreen.ZoneHeld);
        Assert.True(ScreenOne.HeldDoubted(typedScreen, typedB));
        // and the zone sent is exactly the check's own (one rule, never two copies)
        Assert.Equal((string?)ProjectFacts.Read(savedOut, CodeBookTicks.PlaceSent(ithaca)).Facts["zone"], outScreen.ZoneHeld);
        // saved books none of which is a book here any more: the check sends every book, zoning with them, and R-1b; the
        // form holds R-1b too, in doubt (review round 8 of #542: the form read the books unfiltered and held none)
        var retired = savedOut with { ProjectMarks = new Dictionary<Guid, MarkValue>(savedOut.ProjectMarks)
        {
            [Marks.CodeBooks.Guid] = new(true, Text: SavedBooks.Write(ProjectFacts.Jurisdiction, ["new_york/retired_key"])),
        } };
        Assert.Equal("R-1b", (string?)ProjectFacts.Read(retired, CodeBookTicks.PlaceSent(ithaca)).Facts["zone"]);
        var retiredScreen = SetupScreen.Build(retired, [], ithaca, new SetupDraft(), lookup: lookup);
        Assert.Equal("R-1b", retiredScreen.ZoneHeld);
        Assert.True(ScreenOne.HeldDoubted(retiredScreen, null));
        // another address typed (not saved) changes nothing: the check was sent with the saved one (review round 3)
        var typed = new SetupDraft();
        typed.Choose(Marks.Address, "953 Danby Rd");
        Assert.True(ScreenOne.HeldDoubted(SetupScreen.Build(held, [], options, typed, lookup: lookup), typed));
        // a lookup of another address than the saved one says nothing of the saved district
        Assert.False(ScreenOne.HeldDoubted(SetupScreen.Build(held with { ProjectAddress = "953 Danby Rd" }, [], options, new SetupDraft(), lookup: lookup), null));
        // the doubted district only chosen in the form (another saved): no results rest on it, nothing greyed
        var chip = new SetupDraft();
        chip.Choose(Marks.Address, "106 Ithaca Rd");
        chip.Choose(Marks.Zone, "R-1b", "From the map");
        var savedOther = house with { ProjectAddress = "106 Ithaca Rd", ProjectMarks = new Dictionary<Guid, MarkValue> { [Marks.Zone.Guid] = new(true, Text: "R-2a") } };
        Assert.False(ScreenOne.HeldDoubted(SetupScreen.Build(savedOther, [], options, chip, lookup: lookup), chip));
        draft.Choose(Marks.Zone, "R-2a");                                   // picked, not saved: confirms R-2a only
        Assert.Null(ScreenOne.Doubt(Screen(), draft));                      // the form shows no doubt
        Assert.True(ScreenOne.HeldDoubted(Screen(), draft));                // the saved R-1b's results still in doubt
        draft.Choose(Marks.Zone, "R-1b");                                   // R-1b picked by hand: confirmed
        Assert.False(ScreenOne.HeldDoubted(Screen(), draft));
        var saved = held with { ProjectMarks = new Dictionary<Guid, MarkValue> { [Marks.Zone.Guid] = new(true, Text: "R-2a") } };
        Assert.False(ScreenOne.HeldDoubted(SetupScreen.Build(saved, [], options, new SetupDraft(), lookup: lookup), null));   // another saved
        // the kept answer forgotten: Check runs, never shows the old passes as standing
        var kept = new KeptCheck();
        kept.Answered(new KeptAnswer("doc", at, new KeptChecker("1", "s", "f", new Dictionary<string, string>(), "b"), "ctx"), fresh: true);
        Assert.NotNull(kept.Kept);
        kept.Changed("doc");
        Assert.Null(kept.Kept);
        // wired: the lookup's end calls it while the field shows the doubted district; it forgets and greys
        var src = Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin");
        var flow = File.ReadAllText(Path.Combine(src, "SetupFlow.cs")).Replace("\r\n", "\n", StringComparison.Ordinal);
        // on every redraw of the form (the lookup ending, or the field changed back to the doubted district)
        Assert.Contains("if (ScreenOne.HeldDoubted(_shown, Draft))\n            ResultsPane.ZoneDoubted(_doc);", flow, StringComparison.Ordinal);
        // the ribbon's followed check greyed too (badge, Summary, Excel), saying the district is in doubt
        var followed = new FollowedState();
        var shownModel = new ResultModel(Verdict.Complies, "Complies", "c", [], [], "");
        followed.Shown(new FollowedCheck("p", at, shownModel, Key: "doc"));
        Assert.True(followed.Changed("doc", StaleReason.ZoneDoubted));
        Assert.Equal(StaleReason.ZoneDoubted, followed.Check!.Model!.StaleKind);
        Assert.StartsWith("Gordium isn't sure of the district", followed.Check.Model.Stale, StringComparison.Ordinal);
        Assert.Contains("PaneExtras.ZoneDoubted(DocKeys.Of(doc));", File.ReadAllText(Path.Combine(src, "ResultsPane.cs")), StringComparison.Ordinal);
        // an answer arriving while the district is in doubt is greyed and never kept; Check never shows kept results then
        var checkSrc = File.ReadAllText(Path.Combine(src, "CheckProject.cs"));
        Assert.Contains("var doubted = model is { Stale: null } && SetupRun.ResultsDoubted(doc);", checkSrc, StringComparison.Ordinal);
        Assert.Contains("fresh: !stale && !doubted &&", checkSrc, StringComparison.Ordinal);
        Assert.Contains("!again && !SetupRun.ResultsDoubted(doc)", checkSrc, StringComparison.Ordinal);
        // the send gate blocks on the saved district too, not only on what the form shows (review round 4)
        Assert.Contains("return screen.Needed.Contains(SetupScreen.ZoneDoubtKey) || ScreenOne.HeldDoubted(screen, Draft) ? screen : null;",
                        File.ReadAllText(Path.Combine(src, "SetupFlow.cs")), StringComparison.Ordinal);
        var pane = File.ReadAllText(Path.Combine(src, "ResultsPane.cs"));
        Assert.Contains("CheckProjectCommand.Kept.Changed(DocKeys.Of(doc));", pane, StringComparison.Ordinal);
        Assert.Contains("_view.MarkStale(StaleReason.ZoneDoubted);", pane, StringComparison.Ordinal);
        // the copy the Results tab keeps greyed too, with the doubt's words
        Assert.Contains("ResultRows.Stale(kept, last.When, Why(reason, last.When), reason)", File.ReadAllText(Path.Combine(src, "ResultsView.cs")), StringComparison.Ordinal);
    }

    [Fact]
    public void A_district_the_lookup_doubts_is_said_on_its_field_and_checks_nothing_until_confirmed()
    {
        var f = Looked("106 Ithaca Rd", "106_ithaca_rd");
        var doubted = f with
        {
            Statuses = new Dictionary<string, string>(f.Statuses) { ["zone"] = "needs_review" },
            Reasons = new Dictionary<string, string>(f.Reasons) { ["zone"] = "Ord. 2025-12 may have rezoned this lot: check the current zoning map." },
        };
        var lookup = new AddressLookupState("106 Ithaca Rd", null, doubted);
        var (model, options) = House();
        var held = model with { ProjectMarks = new Dictionary<Guid, MarkValue> { [Marks.Zone.Guid] = new(true, Text: "R-1b") } };
        var draft = new SetupDraft();
        foreach (var (m, v) in new[] { (Marks.Address, "106 Ithaca Rd"), (Marks.Use, "one_family_detached"), (Marks.OccupancyGroups, "R-3"),
                                       (Marks.StoriesAboveGradePlane, "2"), (Marks.SprinklerSystem, "None"), (Marks.ProjectWork, "New building") })
            draft.Choose(m, v);
        SetupScreen Screen() => SetupScreen.Build(held, [], options, draft, lookup: lookup);
        var screen = Screen();
        // said on the field, the lookup's reason with it; the fold doesn't say it a second time
        var doubt = ScreenOne.Doubt(screen, draft);
        Assert.NotNull(doubt);
        Assert.True(doubt.Shown);
        Assert.Equal("Gordium isn't sure of the district: confirm or change.", doubt.Words);
        Assert.Equal("Ord. 2025-12 may have rezoned this lot: check the current zoning map.", doubt.Why);
        Assert.DoesNotContain(doubted.ZoneUnsureLine, ScreenOne.ToCheck(doubted, doubt));
        Assert.Contains(doubted.ZoneUnsureLine, ScreenOne.ToCheck(doubted));
        // no answer yet: the step open, Continue waiting, the gate never sending (Check now anyway included)
        Assert.False(screen.Steps.Single(s => s.Field?.Mark == Marks.Zone).Done);
        Assert.False(SetupSteps.CanStart(screen, draft));
        Assert.False(SetupSteps.ZoningOnly(screen, draft));
        Assert.Equal(ScreenOne.ConfirmZoneFirst, ScreenOne.ContinueWaits(screen, draft, SetupSteps.Of(screen, draft)));
        Assert.Contains(SetupScreen.ZoneDoubtKey, screen.Needed);
        Assert.True(SetupGate.NeverSent(screen.Needed));
        Assert.Equal(SetupStep.Show, SetupGate.Decide(screen.Needed, screen.Needed));
        Assert.False(SetupPages.SetUp(screen));                             // opens on step 1, where the field says it
        // a fill with the map's source is no confirmation; Confirm is
        draft.Choose(Marks.Zone, "R-1b", "From the map");
        Assert.NotNull(ScreenOne.Doubt(Screen(), draft));
        Assert.False(ScreenOne.Confirm(Screen(), draft, "R-2a"));           // only the district the button named
        Assert.True(ScreenOne.Confirm(Screen(), draft, "R-1b"));
        var confirmed = Screen();
        Assert.Null(ScreenOne.Doubt(confirmed, draft));
        Assert.True(confirmed.Steps.Single(s => s.Field?.Mark == Marks.Zone).Done);
        Assert.DoesNotContain(SetupScreen.ZoneDoubtKey, confirmed.Needed);
        Assert.Null(ScreenOne.ContinueWaits(confirmed, draft, SetupSteps.Of(confirmed, draft)));
        // kept through Save (the choice forgotten once written), asked again after a new lookup or Undo changes
        draft.Forget(Marks.Zone);
        Assert.Null(ScreenOne.Doubt(Screen(), draft));
        draft.ForgetZoneConfirmed();
        Assert.NotNull(ScreenOne.Doubt(Screen(), draft));
        // changed by hand: another district, or the same one picked by hand, is the architect's own answer
        draft.Choose(Marks.Zone, "R-2a");
        Assert.Null(ScreenOne.Doubt(Screen(), draft));
        draft.Choose(Marks.Zone, "R-1b");
        Assert.Null(ScreenOne.Doubt(Screen(), draft));
        draft.Clear();
        draft.Choose(Marks.Address, "106 Ithaca Rd");
        Assert.NotNull(ScreenOne.Doubt(Screen(), draft));
        // nothing shown: Confirm chooses the map's district with its source, and confirms it
        var blank = new SetupDraft();
        blank.Choose(Marks.Address, "106 Ithaca Rd");
        var empty = SetupScreen.Build(model, [], options, blank, lookup: lookup);
        Assert.Equal("Gordium isn't sure of the district (the map shows R-1b): confirm or change.", ScreenOne.Doubt(empty, blank)?.Words);
        Assert.True(ScreenOne.Confirm(empty, blank, "R-1b"));
        Assert.Equal("R-1b", blank.Chosen(Marks.Zone));
        Assert.NotNull(blank.SourceOf(Marks.Zone));
        Assert.Null(ScreenOne.Doubt(SetupScreen.Build(model, [], options, blank, lookup: lookup), blank));
        // a sure lookup: nothing to say
        Assert.Null(ScreenOne.Doubt(SetupScreen.Build(held, [], options, new SetupDraft(), lookup: new AddressLookupState("106 Ithaca Rd", null, f)), new SetupDraft()));
    }

    /// <summary>A check never goes on a doubted district by another door: the results' Check again and Check now anyway
    /// (CheckProject's gate asks SetupRun.ZoneDoubted), and Save and check (step 1 shown, the field saying why).</summary>
    [Fact]
    public void No_check_door_sends_a_doubted_district()
    {
        static string Addin(string file) => File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", file));
        var check = Addin("CheckProject.cs");
        Assert.Contains("if (step != SetupStep.Show && SetupRun.ZoneDoubted(doc) is { } doubted)", check, StringComparison.Ordinal);
        var flow = Addin("SetupFlow.cs");
        Assert.Contains("screen.Needed.Contains(SetupScreen.ZoneDoubtKey) || ScreenOne.HeldDoubted(screen, Draft) ? screen : null", flow, StringComparison.Ordinal);
        Assert.Contains("Draft.ForgetZoneConfirmed();", flow, StringComparison.Ordinal);
        Assert.Contains("ScreenOne.Confirm(Screen(), Draft, zone)", flow, StringComparison.Ordinal);
        var step = Addin("ProjectStep.cs");
        Assert.Contains("ScreenOne.Doubt(_screen, _draft) is { } doubt", step, StringComparison.Ordinal);
        Assert.Contains("body.Children.Add(ZoneDoubtRow(doubt));", step, StringComparison.Ordinal);
    }

    /// <summary>The rows open once the lookup answers (found or failed), never while it runs or before it; Continue waits
    /// for every screen 1 answer and the footer names what is missing.</summary>
    [Fact]
    public void Screen_one_waits_for_the_lookup_and_every_answer()
    {
        var (model, options) = House();
        var draft = new SetupDraft();
        draft.Choose(Marks.Address, "106 Ithaca Rd");
        var none = SetupScreen.Build(model, [], options, draft);
        Assert.False(ScreenOne.Settled(none, draft));                       // typed, not looked up
        Assert.Equal(ScreenOne.LookUpFirst, ScreenOne.ContinueWaits(none, draft, SetupSteps.Of(none, draft)));
        var running = SetupScreen.Build(model, [], options, draft, lookup: new AddressLookupState("106 Ithaca Rd", "Reading the map…", null));
        Assert.False(ScreenOne.Settled(running, draft));
        var failed = SetupScreen.Build(model, [], options, draft, lookup: new AddressLookupState("106 Ithaca Rd", null, AddressFinding.Failed("The lookup failed: set the facts by hand.")));
        Assert.True(ScreenOne.Settled(failed, draft));                     // failed: the rows open to type the answers
        var found = SetupScreen.Build(model, [], options, draft, lookup: new AddressLookupState("106 Ithaca Rd", null, Looked("106 Ithaca Rd", "106_ithaca_rd")));
        Assert.True(ScreenOne.Settled(found, draft));
        var waits = ScreenOne.ContinueWaits(found, draft, SetupSteps.Of(found, draft));
        Assert.StartsWith("Answer zoning district, use, occupancy groups, stories", waits, StringComparison.Ordinal);
        Assert.EndsWith("sprinklers and new or existing to continue.", waits, StringComparison.Ordinal);
        // every answer in: Continue opens
        foreach (var (m, v) in new[] { (Marks.Zone, "R-1b"), (Marks.Use, "one_family_detached"), (Marks.OccupancyGroups, "R-3"),
                                       (Marks.StoriesAboveGradePlane, "2"), (Marks.SprinklerSystem, "None"), (Marks.ProjectWork, "New building") })
            draft.Choose(m, v);
        var all = SetupScreen.Build(model, [], options, draft, lookup: found.Lookup);
        Assert.Null(ScreenOne.ContinueWaits(all, draft, SetupSteps.Of(all, draft)));
        draft.Choose(Marks.StoriesAboveGradePlane, "");
        Assert.Equal("Answer stories to continue.", ScreenOne.ContinueWaits(all, draft, SetupSteps.Of(all, draft)));
        // review: an address placed only by the worker's options (its words: "NY 14850"), never looked up, is not settled;
        // one whose place a lookup saved for it is
        var revit = new RevitModel { Document = "house.rvt", ProjectMarks = new Dictionary<Guid, MarkValue>(), ProjectAddress = "106 Ithaca Rd, Ithaca, NY 14850" };
        var placedByWords = options with { Place = new PlaceInfo("regulations/jurisdictions/new_york/new_york_statewide", "New York State", false, null, null, null) };
        Assert.False(ScreenOne.Settled(SetupScreen.Build(revit, [], placedByWords, new SetupDraft()), new SetupDraft()));
        var saved = revit with { ProjectMarks = new Dictionary<Guid, MarkValue> { [Marks.Place.Guid] = new(true, Text: SavedPlace.Write(ProjectFacts.Jurisdiction, revit.ProjectAddress)) } };
        Assert.True(ScreenOne.Settled(SetupScreen.Build(saved, [], options, new SetupDraft()), new SetupDraft()));
        // no address at all: the address first, alone
        var blank = SetupScreen.Build(model, [], options, new SetupDraft());
        Assert.Equal(PaneWords.NoAddress, ScreenOne.ContinueWaits(blank, new SetupDraft(), SetupSteps.Of(blank, new SetupDraft())));
    }
}
