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
}
