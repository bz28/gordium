using System.Text.Json;
using Xunit;

namespace Gordium.Worker.Tests;

/// <summary>The place the options answer is for (the worker's <c>place</c>: the address decides the codes, Ben's adjustment
/// 6): read strictly when sent, none from an older worker (then the City of Ithaca, as before), and each code's key (what
/// a code book choice is kept by) read when sent.</summary>
public sealed class PlaceOptionsPlaceTests
{
    private const string Base = "\"zones\": [], \"uses\": {\"restaurant\": \"Restaurant\"}, \"district_uses\": {}";

    private static PlaceOptions Parse(string more)
    {
        using var doc = JsonDocument.Parse("{" + Base + more + "}");
        return PlaceOptions.Parse(doc.RootElement);
    }

    [Fact]
    public void The_place_is_read_whether_gordium_has_its_zoning_and_why()
    {
        var o = Parse(""", "place": {"jurisdiction": "regulations/jurisdictions/new_york/new_york_statewide", "name": "New York State", "zoning": false, "address": "288 Linwood Ave, Buffalo, NY", "why": null, "no_zoning_words": "Local zoning is not checked", "problem": null}""");
        Assert.Equal(new PlaceInfo("regulations/jurisdictions/new_york/new_york_statewide", "New York State", false, null, "Local zoning is not checked", null)
                     { Address = "288 Linwood Ave, Buffalo, NY" }, o.Place);
        Assert.True(o.Place!.IsFor(" 288  Linwood Ave, buffalo, NY "));
        Assert.False(o.Place.IsFor("106 Ithaca Rd, Ithaca, NY"));
        var nowhere = Parse(""", "place": {"jurisdiction": null, "name": null, "zoning": false, "address": "Brooklyn, NY", "why": null, "no_zoning_words": null, "problem": "New York City has its own building code"}""");
        Assert.Null(nowhere.Place!.Jurisdiction);
        Assert.Equal("New York City has its own building code", nowhere.Place.Problem);
        Assert.Null(Parse("").Place);                                  // an older worker: no place said
        Assert.True(PlaceInfo.Ithaca.Zoning);
        // a place whose zoning isn't true or false is refused, never read as having zoning (or not)
        Assert.Throws<WorkerProtocolException>(() => Parse(""", "place": {"jurisdiction": "x", "zoning": "no"}"""));
        Assert.Throws<WorkerProtocolException>(() => Parse(""", "place": "New York State" """));
    }

    [Fact]
    public void Each_code_s_key_is_read_when_sent_and_none_from_an_older_worker()
    {
        var o = Parse(""", "codes": [""" +
            """{"key": "new_york/new_york_state_building", "title": "2025 Building Code of New York State (BCNYS)", "by": "New York State", "part": "19 NYCRR Part 1221", "covers": "x", "gordium": "checks_part", "checks": "Egress", "url": null}, """ +
            """{"key": null, "title": "2025 Fire Code of New York State (FCNYS)", "by": "New York State", "part": "19 NYCRR Part 1225", "covers": "Fire", "gordium": "not_yet", "checks": null, "url": null}, """ +
            """{"title": "An older worker's", "by": null, "part": null, "covers": "x", "gordium": "checks_part", "checks": null, "url": null}]""");
        Assert.Equal(["new_york/new_york_state_building", null, null], o.Codes!.Select(c => c.Key));
        Assert.Throws<WorkerProtocolException>(() => Parse(""", "codes": [{"key": 3, "title": "x", "by": null, "part": null, "covers": "x", "gordium": "checks", "checks": null, "url": null}]"""));
    }
}
