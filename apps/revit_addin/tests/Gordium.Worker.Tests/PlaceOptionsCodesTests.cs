using System.Text.Json;
using Xunit;

namespace Gordium.Worker.Tests;

/// <summary>The codes in force the options answer carries when asked (PlaceOptions.Codes, GOD-6's Codes view): read
/// strictly when sent, none from a worker that sends none, the worker's problem kept when it couldn't make the list,
/// and a word for Gordium's checking the add-in doesn't know read as not checked, never as checked.</summary>
public sealed class PlaceOptionsCodesTests
{
    private const string Base = "\"zones\": [\"R-1b\"], \"uses\": {\"one_family_detached\": \"One-family dwelling, detached\"}, \"district_uses\": {}";

    private static PlaceOptions Parse(string more)
    {
        using var doc = JsonDocument.Parse("{" + Base + more + "}");
        return PlaceOptions.Parse(doc.RootElement);
    }

    [Fact]
    public void An_older_worker_sends_no_codes_and_that_is_no_list_never_an_empty_one()
    {
        var o = Parse("");
        Assert.Null(o.Codes);
        Assert.Null(o.CodesProblem);
        Assert.Null(Parse(""", "codes": null""").Codes);
    }

    [Fact]
    public void Each_code_is_read_with_whether_gordium_checks_it()
    {
        var o = Parse(""", "codes": [""" +
            """{"title": "City of Ithaca Code, Chapter 325 Zoning", "by": "City of Ithaca", "part": null, "covers": "Every lot", "gordium": "checks", "checks": "Zoning", "url": "https://ecode360.com/8393835"}, """ +
            """{"title": "2025 Fire Code of New York State (FCNYS)", "by": "New York State", "part": "19 NYCRR Part 1225", "covers": "Fire", "gordium": "not_yet", "checks": null, "url": null}, """ +
            """{"title": "A later code", "by": null, "part": null, "covers": "x", "gordium": "checks_soon", "checks": null, "url": null}]""");
        Assert.Equal(3, o.Codes!.Count);
        Assert.True(o.Codes[0].Checks);
        Assert.Equal("19 NYCRR Part 1225", o.Codes[1].Part);
        Assert.False(o.Codes[1].Checks);
        Assert.False(o.Codes[2].Checks);                      // a word the add-in doesn't know is never "checks"
    }

    [Theory]
    [InlineData(""", "codes": {}""")]
    [InlineData(""", "codes": [1]""")]
    [InlineData(""", "codes": [{"title": "", "by": null, "part": null, "covers": "x", "gordium": "checks", "checks": null, "url": null}]""")]
    [InlineData(""", "codes": [{"title": "x", "by": null, "part": null, "covers": "x", "checks": null, "url": null}]""")]
    [InlineData(""", "codes_problem": 5""")]
    public void A_codes_list_of_another_shape_is_refused(string more) =>
        Assert.Throws<WorkerProtocolException>(() => Parse(more));

    [Fact]
    public void The_worker_s_problem_is_kept()
    {
        var o = Parse(""", "codes": null, "codes_problem": "CodesProblem: a law is missing" """);
        Assert.Null(o.Codes);
        Assert.Equal("CodesProblem: a law is missing", o.CodesProblem);
    }
}
