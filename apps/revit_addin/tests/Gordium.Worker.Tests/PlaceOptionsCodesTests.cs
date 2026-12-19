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

    /// <summary>Each code's edition and in-force line (the Setup form's Code that governs, 2026-12-06): read when sent,
    /// none from an older worker (never a guess), refused when of another kind.</summary>
    [Fact]
    public void Each_code_s_edition_and_in_force_line_are_read_when_sent()
    {
        var o = Parse(""", "codes": [""" +
            """{"title": "2025 Building Code of New York State (BCNYS)", "by": "New York State", "part": "19 NYCRR Part 1221", "covers": "x", "gordium": "checks_part", "checks": "Egress", "url": null, "edition": "2025", "in_force": "In force since 2025-12-31."}, """ +
            """{"title": "2025 Fire Code of New York State (FCNYS)", "by": "New York State", "part": "19 NYCRR Part 1225", "covers": "Fire", "gordium": "not_yet", "checks": null, "url": null, "edition": null, "in_force": null}, """ +
            """{"title": "An older worker's", "by": null, "part": null, "covers": "x", "gordium": "checks_part", "checks": null, "url": null}]""");
        Assert.Equal(("2025", "In force since 2025-12-31."), (o.Codes![0].Edition, o.Codes[0].InForce));
        Assert.Equal((null, null), (o.Codes[1].Edition, o.Codes[1].InForce));
        Assert.Equal((null, null), (o.Codes[2].Edition, o.Codes[2].InForce));
        Assert.Throws<WorkerProtocolException>(() => Parse(""", "codes": [{"title": "x", "by": null, "part": null, "covers": "x", "gordium": "checks", "checks": null, "url": null, "edition": 2025}]"""));
    }

    /// <summary>Each code's scope and runs_for (GOD-21's code books screen ticks each book from the facts by its law's own
    /// words): read when sent, none from an older worker, refused when of another kind.</summary>
    [Fact]
    public void Each_code_s_scope_and_runs_for_are_read_when_sent()
    {
        var o = Parse(""", "codes": [""" +
            """{"title": "2025 Building Code of New York State (BCNYS)", "by": "New York State", "part": "19 NYCRR Part 1221", "covers": "x", "gordium": "checks_part", "checks": "Egress", "url": null, "scope": "building_code", "runs_for": null}, """ +
            """{"title": "2025 Existing Building Code of New York State (EBCNYS)", "by": "New York State", "part": "19 NYCRR Part 1227", "covers": "x", "gordium": "checks_part", "checks": "Egress", "url": null, "scope": null, "runs_for": "existing_building_work"}, """ +
            """{"title": "An older worker's", "by": null, "part": null, "covers": "x", "gordium": "checks_part", "checks": null, "url": null}]""");
        Assert.Equal(("building_code", null), (o.Codes![0].Scope, o.Codes[0].RunsFor));
        Assert.Equal((null, "existing_building_work"), (o.Codes[1].Scope, o.Codes[1].RunsFor));
        Assert.Equal((null, null), (o.Codes[2].Scope, o.Codes[2].RunsFor));
        Assert.Throws<WorkerProtocolException>(() => Parse(""", "codes": [{"title": "x", "by": null, "part": null, "covers": "x", "gordium": "checks", "checks": null, "url": null, "scope": 1}]"""));
    }

    /// <summary>The topics with the options (asked with check_sets: the card shown while the first check runs, 2026-12-06):
    /// kept as sent when an object, none otherwise (an older worker), never made up.</summary>
    [Fact]
    public void The_topics_are_kept_as_sent_when_sent()
    {
        Assert.Null(Parse("").CheckSets);
        Assert.Null(Parse(""", "check_sets": null""").CheckSets);
        var o = Parse(""", "check_sets": {"sets": [{"key": "zoning", "name": "Zoning", "covers": "x"}], "presets": []}""");
        Assert.Equal("zoning", o.CheckSets!.Value.GetProperty("sets")[0].GetProperty("key").GetString());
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
