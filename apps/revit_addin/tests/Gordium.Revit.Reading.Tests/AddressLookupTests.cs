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
        // the lookup not sure of the district: never filled, asked "Map shows R-1b, not sure. Accept?"
        var doubted = f with { Statuses = new Dictionary<string, string>(f.Statuses) { ["zone"] = "needs_review" } };
        var asked = SetupScreen.Build(model, [], options, draft, lookup: new AddressLookupState("106 Ithaca Rd", null, doubted));
        Assert.DoesNotContain(ScreenOne.Fills(asked, draft), x => x.Mark == Marks.Zone);
        Assert.Equal(("R-1b", "Map shows R-1b, not sure. Accept?"), ScreenOne.ZoneAsk(asked, draft) is { } a ? (a.Value, a.Words) : default);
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
