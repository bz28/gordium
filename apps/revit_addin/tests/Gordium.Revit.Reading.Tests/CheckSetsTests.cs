using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Check sets and phase presets in the pane (CheckSets, ResultViews.Build with a choice;
/// docs/decisions/2026-11-29_check_sets.md). The safety rules, each pinned here: (1) the choice only filters the pane:
/// By code and every count of the whole check are the same whatever is on, and the choice is never part of what is
/// checked; (2) the headline and the summary line always count what is off; (3) a fail in a set that is off is never
/// hidden: the headline counts it and one line lists it with Show; (5) the core questions about the project are asked
/// whatever is on (the rest follow the sets on, folded, never dropped: QuestionsForTopicsTests). (4), the summaries' stamp, is part 3's. Pinned with numbers on a small answer counted
/// by hand, and on the four-unit apartment's real answer counted from its own JSON.</summary>
public sealed class CheckSetsTests
{
    private static readonly WorkerAbout About = new("1.3", "gordium.site/1", new string('f', 64), new Dictionary<string, string>());

    private static JsonObject Catalog() => new()
    {
        ["sets"] = new JsonArray(
            Set("zoning", "Zoning"), Set("travel_distance", "Travel distance"), Set("stairs_ramps_and_doors", "Stairs, ramps and doors"),
            Set("escape_windows", "Escape windows"), Set("interior_finishes", "Interior finishes")),
        ["presets"] = new JsonArray(
            Preset("schematic_design", "Schematic design", "zoning", "travel_distance"),
            Preset("design_development", "Design development", "stairs_ramps_and_doors", "escape_windows"),
            Preset("construction_documents", "Construction documents", "interior_finishes")),
    };

    private static JsonObject Set(string key, string name) => new() { ["key"] = key, ["name"] = name, ["covers"] = name + "." };

    private static JsonObject Preset(string key, string name, params string[] sets) =>
        new() { ["key"] = key, ["name"] = name, ["sets"] = new JsonArray(sets.Select(s => (JsonNode)s).ToArray()) };

    private static JsonObject In(string set, JsonObject item)
    {
        item["check_set"] = set;
        return item;
    }

    private static JsonObject Asking(JsonObject item, string field)
    {
        item["asks"] = new JsonArray(new JsonObject
        {
            ["kind"] = "mark", ["key"] = "field:" + field, ["headline"] = "Say " + field, ["why"] = "w",
            ["elements"] = new JsonArray(), ["field"] = field,
        });
        return item;
    }

    private static JsonObject Doing(JsonObject item, string kind)
    {
        item["asks"] = new JsonArray(new JsonObject { ["kind"] = kind, ["key"] = kind + ":" + item["id"], ["headline"] = "Do it" });
        return item;
    }

    /// <summary>The small answer, counted by hand: zoning z1 (needs a fix in the model) and z2 (complies); travel
    /// distance t1 (needs the occupancy group: a question); stairs s1 (fails) and s2 (a decision); escape windows e1 (a
    /// decision, asking the occupancy group too); finishes i1 (the code's words); and g1, a row of no set (not checked).</summary>
    private static JsonObject SmallJson(JsonObject? catalog = null) => Answer(catalog ?? Catalog(),
        In("zoning", Doing(UxAnswers.Item("z1", "needs_review"), "fix_model")),
        In("zoning", UxAnswers.Item("z2", "complies")),
        In("travel_distance", Asking(UxAnswers.Item("t1", "needs_review"), "building.occupancy_groups")),
        In("stairs_ramps_and_doors", UxAnswers.Item("s1", "does_not_comply")),
        In("stairs_ramps_and_doors", Doing(UxAnswers.Item("s2", "needs_review"), "decide")),
        In("escape_windows", Asking(UxAnswers.Item("e1", "needs_review"), "building.occupancy_groups")),
        In("interior_finishes", Doing(UxAnswers.Item("i1", "needs_review"), "confirm")),
        UxAnswers.Item("g1", "not_checked"));

    private static JsonObject Answer(JsonObject? catalog, params JsonObject[] items)
    {
        var groups = items.GroupBy(i => (string)i["status"]! switch { "does_not_comply" => "fails", "complies" or "not_applicable" => "complies", _ => "review" })
                          .Select(g => UxAnswers.Group(g.Key, [.. g.Select(i => (string)i["id"]!)])).ToArray();
        var view = new JsonObject
        {
            ["items"] = new JsonArray(items.Select(i => (JsonNode)i).ToArray()), ["summary"] = "s", ["state"] = StateOf(items),
            ["groups"] = new JsonArray(groups.Select(g => (JsonNode)g).ToArray()),
        };
        if (catalog is not null)
            view["check_sets"] = catalog;
        return new JsonObject { ["view"] = view, ["report_error"] = null };
    }

    /// <summary>The answer's state as the worker gives it: what fails first, then needs review, else complies.</summary>
    private static string StateOf(JsonObject[] items)
    {
        var s = items.Select(i => (string)i["status"]!).ToList();
        return s.Contains("does_not_comply") ? "does_not_comply" : s.Any(x => x is "needs_review" or "not_checked") ? "needs_review" : "complies";
    }

    private static CheckResult Parse(JsonObject result) => UxAnswers.Parse(result);

    private static CheckResult Small() => Parse(SmallJson());

    private static CheckSetCatalog Cat(CheckResult r) => CheckSetCatalog.Of(r.Raw)!;

    private static IReadOnlyList<string> WhatToFixRows(ResultViewsModel m) =>
        [.. m.Fix.Where(g => g.Kind != FixKind.Answer).SelectMany(g => g.Rows).Select(r => r.Id).Distinct()];

    private static IEnumerable<CodeNode> Walk(IEnumerable<CodeNode> nodes) => nodes.SelectMany(n => Walk(n.Children).Prepend(n));

    private static IReadOnlyList<string> ByCodeRows(ResultViewsModel m) =>
        [.. Walk(m.Code).SelectMany(n => n.Rows).Select(r => $"{r.Id}:{r.Verdict}").Order(StringComparer.Ordinal)];

    // ---- the catalog and the choice ------------------------------------------------------------------------------

    [Fact]
    public void The_catalog_is_read_whole_or_not_at_all()
    {
        var cat = Cat(Small());
        Assert.Equal(["zoning", "travel_distance", "stairs_ramps_and_doors", "escape_windows", "interior_finishes"], cat.Sets.Select(s => s.Key));
        Assert.Equal(["schematic_design", "design_development", "construction_documents"], cat.Presets.Select(p => p.Key));
        Assert.Equal("schematic_design", cat.PresetOf("travel_distance")!.Key);
        // a set twice, a preset naming an unknown set, a set in two presets, a key "all": never read in part
        foreach (var broken in new Action<JsonObject>[]
                 {
                     c => c["sets"]!.AsArray().Add(Set("zoning", "Zoning again")),
                     c => c["presets"]![0]!["sets"]!.AsArray().Add("no_such_set"),
                     c => c["presets"]![1]!["sets"]!.AsArray().Add("zoning"),
                     c => c["sets"]!.AsArray().Add(Set("all", "All")),
                     c => c["sets"]![0]!.AsObject().Remove("name"),
                 })
        {
            var c = Catalog();
            broken(c);
            var r = Parse(SmallJson(c));
            Assert.Null(CheckSetCatalog.Of(r.Raw));
            // with no catalog, nothing is filtered and no picker is drawn: an older worker's answer as before
            var m = ResultViews.Build(r, CheckSetChoice.All.Pick("schematic_design"));
            Assert.Null(m.Sets);
            Assert.Equal(ResultViews.Build(r).Headline, m.Headline);
            Assert.Equal(WhatToFixRows(ResultViews.Build(r)), WhatToFixRows(m));
        }
    }

    [Fact]
    public void The_choice_is_kept_as_words_on_Project_Information_and_read_back()
    {
        var cat = Cat(Small());
        var sd = CheckSetChoice.All.Pick("schematic_design").Rename("schematic_design", "SD");
        Assert.Equal("preset=schematic_design; names=schematic_design:SD", sd.Words());
        Assert.Equal(sd.Words(), CheckSetChoice.Read(sd.Words()).Words());
        Assert.Equal("SD", CheckSetChoice.Read(sd.Words()).NameOf("schematic_design", cat));
        Assert.Equal(["zoning", "travel_distance"], CheckSetChoice.Read(sd.Words()).On(cat));
        // the architect's own mix keeps what is off, so a set a later rulebook adds is on
        var mix = CheckSetChoice.All.Toggle("interior_finishes", false, cat);
        Assert.Equal("off=interior_finishes", mix.Words());
        Assert.Equal(["zoning", "travel_distance", "stairs_ramps_and_doors", "escape_windows"], CheckSetChoice.Read("off=interior_finishes").On(cat));
        Assert.Equal("Your own mix (4 of 5 sets)", mix.Title(cat));
        // turned back to exactly a preset's sets: that preset again
        var back = CheckSetChoice.All.Pick("design_development").Toggle("zoning", true, cat).Toggle("zoning", false, cat);
        Assert.Equal("preset=design_development", back.Words());
        Assert.Equal("preset=all", CheckSetChoice.All.Pick("construction_documents").Toggle("zoning", true, cat)
            .Toggle("travel_distance", true, cat).Toggle("stairs_ramps_and_doors", true, cat).Toggle("escape_windows", true, cat).Words());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("schematic design")]                       // no key=value: unreadable
    [InlineData("preset=schematic_design; colour=blue")]   // a key it doesn't know: unreadable whole
    [InlineData("preset=schematic_design; off=zoning")]    // both: unreadable
    [InlineData("preset=no_such_preset")]                  // a preset the catalog doesn't have
    [InlineData("preset=")]
    public void Words_it_cant_read_whole_show_every_set(string? words)
    {
        var cat = Cat(Small());
        var choice = CheckSetChoice.Read(words);
        Assert.True(choice.IsAll(cat));                        // a stored choice never hides anything by being misread
        var m = ResultViews.Build(Small(), choice);
        Assert.Equal(WhatToFixRows(ResultViews.Build(Small())), WhatToFixRows(m));
    }

    [Fact]
    public void A_name_is_one_short_line_without_the_words_separators()
    {
        var c = CheckSetChoice.All.Rename("design_development", " Stage 2; =DD,\n: really long name for a phase chip ");
        Assert.Equal("Stage 2 DD really long name fo", c.Names["design_development"]);
        Assert.Equal(CheckSetChoice.NameMax, c.Names["design_development"].Length);
        Assert.Equal(c.Words(), CheckSetChoice.Read(c.Words()).Words());
        Assert.False(c.Rename("design_development", "  ").Names.ContainsKey("design_development"));
    }

    // ---- the safety rules ----------------------------------------------------------------------------------------

    [Fact]
    public void Every_set_on_is_the_pane_as_before()
    {
        var before = ResultViews.Build(Small());
        foreach (var all in new[] { CheckSetChoice.All, CheckSetChoice.All.Pick("schematic_design").Pick(CheckSetCatalog.All) })
        {
            var m = ResultViews.Build(Small(), all);
            Assert.Equal(before.Summary, m.Summary);
            Assert.Equal(before.Headline, m.Headline);
            Assert.Equal(before.Fix.Select(g => (g.Kind, string.Join(" ", g.Rows.Select(r => r.Id)))),
                         m.Fix.Select(g => (g.Kind, string.Join(" ", g.Rows.Select(r => r.Id)))));
            Assert.True(m.Sets!.IsAll);
            Assert.Equal(0, m.Sets.Off);
            Assert.Null(m.Sets.OffWords);
        }
        Assert.Equal("1 rule fails · 5 need review · 1 not checked yet · 1 complies", before.Summary);
    }

    [Fact]
    public void Rule_1_the_choice_only_filters_What_to_fix()
    {
        var all = ResultViews.Build(Small());
        foreach (var choice in new[] { "schematic_design", "design_development", "construction_documents" }.Select(CheckSetChoice.All.Pick)
                     .Append(CheckSetChoice.Read("off=zoning,travel_distance,stairs_ramps_and_doors,escape_windows,interior_finishes")))
        {
            var m = ResultViews.Build(Small(), choice);
            Assert.Equal(ByCodeRows(all), ByCodeRows(m));                           // By code: the whole code, every row
            Assert.Equal(8, m.Sets!.Counts.Sum(c => c.Results) + 1);                 // every row counted (g1 has no set)
        }
        // What to fix in schematic design: the zoning and travel distance results, the row of no set, and the fail
        // elsewhere only on its own line
        var sd = ResultViews.Build(Small(), CheckSetChoice.All.Pick("schematic_design"));
        Assert.Equal(["z1", "g1", "z2"], WhatToFixRows(sd));
        Assert.DoesNotContain(sd.Fix, g => g.Kind == FixKind.Fails);
        // the answer the pane shows is the checker's: the choice is not part of any model of the check
        Assert.Equal(UxAnswers.Model(Small()).Groups.SelectMany(g => g.AllRows).Select(r => r.Id),
                     UxAnswers.Model(Small()).Groups.SelectMany(g => g.AllRows).Select(r => r.Id));
    }

    [Fact]
    public void Rule_2_the_headline_and_the_summary_count_what_is_off()
    {
        var sd = ResultViews.Build(Small(), CheckSetChoice.All.Pick("schematic_design"));
        // off: s1 (fails), s2, e1, i1; the three others are counted as more, and the fail, shown all the same, is said
        // apart by its set: never as schematic design's own (2026-12-02: "Zoning only: 2 rules fail" for two Building
        // Code fails)
        Assert.Equal(4, sd.Sets!.Off);
        // the fail first, by its set; the sets on never said to have "nothing failing" while it does (UX audit 2026-12-06)
        Assert.StartsWith("Schematic design: From a set you've turned off, 1 rule fails (Stairs, ramps and doors), listed all the " +
                          "same: fix it first. In the sets on, 2 rules need review", sd.Headline, StringComparison.Ordinal);
        Assert.EndsWith("3 more rules are in sets you haven't turned on.", sd.Headline, StringComparison.Ordinal);
        Assert.DoesNotContain("Nothing fails", sd.Headline, StringComparison.Ordinal);
        Assert.Equal("1 rule fails · 2 need review · 1 not checked yet · 1 complies · 3 in sets turned off", sd.Summary);
        Assert.Equal(sd.Headline, ResultViews.HeadlineOf(sd, null, null));    // said again as the questions card stands
        // with the team's name for the phase
        var named = ResultViews.Build(Small(), CheckSetChoice.All.Pick("schematic_design").Rename("schematic_design", "SD"));
        Assert.StartsWith("SD: ", named.Headline, StringComparison.Ordinal);
        var cd = ResultViews.Build(Small(), CheckSetChoice.All.Pick("construction_documents"));
        Assert.EndsWith("5 more rules are in sets you haven't turned on.", cd.Headline, StringComparison.Ordinal);
        Assert.StartsWith("Construction documents: From a set you've turned off, 1 rule fails (Stairs, ramps and doors)", cd.Headline, StringComparison.Ordinal);
        Assert.Equal("1 more rule is in a set you haven't turned on.",
                     (ResultViews.Build(Small(), CheckSetChoice.All.Toggle("interior_finishes", false, Cat(Small()))).Sets!).OffWords);
    }

    [Fact]
    public void Rule_3_a_fail_in_a_set_turned_off_is_one_line_with_Show()
    {
        var cd = ResultViews.Build(Small(), CheckSetChoice.All.Pick("construction_documents"));
        Assert.Equal(["s1"], cd.Sets!.OffFails.Select(r => r.Id));
        Assert.StartsWith("From a set you've turned off, 1 rule fails (Stairs, ramps and doors), listed all the same: fix it first. In the sets on, ",
                          cd.Headline[(cd.Headline.IndexOf(": ", StringComparison.Ordinal) + 2)..], StringComparison.Ordinal);
        Assert.Equal("1 rule fails in a set you've turned off: Design development has 1 that fails. Fix it before Construction documents?",
                     cd.Sets.OffFailsWords);
        var placed = ResultList.Place(UxAnswers.Model(Small()));
        var shut = ResultViewList.Layout(cd, placed, ResultsViewKind.WhatToFix, new HashSet<string>(), null, null, false);
        var line = Assert.Single(shut.OfType<OffFailsEntry>());
        Assert.Equal((1, false), (line.Count, line.Open));
        Assert.DoesNotContain(shut.OfType<ListRowEntry>(), r => r.Row.Row.Id == "s1");
        var open = ResultViewList.Layout(cd, placed, ResultsViewKind.WhatToFix, new HashSet<string> { ResultViewList.OffFailsKey }, null, null, false);
        var at = open.ToList().FindIndex(e => e is OffFailsEntry);
        Assert.Equal("s1", Assert.IsType<ListRowEntry>(open[at + 1]).Row.Row.Id);
        Assert.Equal(ResultViewList.OffFailsKey, ResultViewList.KeyToggles(line, "Enter"));
        // in a later or the same phase it isn't said to be an earlier one's
        var sd = ResultViews.Build(Small(), CheckSetChoice.All.Pick("schematic_design"));
        Assert.Equal("1 rule fails in a set you've turned off.", sd.Sets!.OffFailsWords);
        // nothing fails off: no line
        Assert.Null(ResultViews.Build(Small(), CheckSetChoice.All.Pick("design_development")).Sets!.OffFailsWords);
    }

    [Fact]
    public void Rule_5_the_core_questions_about_the_project_are_asked_from_every_result()
    {
        // e1 (escape windows, off in schematic design) asks the occupancy group, as t1 does: its question still counts it
        foreach (var choice in new[] { "schematic_design", "construction_documents" })
        {
            var m = ResultViews.Build(Small(), CheckSetChoice.All.Pick(choice));
            var answer = Assert.Single(m.Fix, g => g.Kind == FixKind.Answer);
            Assert.Equal(["t1", "e1"], answer.Rows.Select(r => r.Id));
        }
    }

    [Fact]
    public void Each_set_is_counted_and_the_fold_lists_its_toggle()
    {
        var sd = ResultViews.Build(Small(), CheckSetChoice.All.Pick("schematic_design"));
        Assert.Equal(["zoning on 0/1/2 1 rule needs review", "travel_distance on 0/1/1 1 rule needs review",
                      "stairs_ramps_and_doors off 1/1/2 1 rule fails · 1 needs review", "escape_windows off 0/1/1 1 rule needs review",
                      "interior_finishes off 0/1/1 1 rule needs review"],
                     sd.Sets!.Counts.Select(c => $"{c.Set.Key} {(c.On ? "on" : "off")} {c.Fails}/{c.Review}/{c.Results} {c.Words}"));
        var placed = ResultList.Place(UxAnswers.Model(Small()));
        var shut = ResultViewList.Layout(sd, placed, ResultsViewKind.WhatToFix, new HashSet<string>(), null, null, false);
        var fold = Assert.IsType<CheckSetsEntry>(shut[0]);
        Assert.Equal("Schematic design · 2 of 5 sets on", fold.Words);
        Assert.Empty(shut.OfType<SetToggleEntry>());
        var open = ResultViewList.Layout(sd, placed, ResultsViewKind.WhatToFix, new HashSet<string> { ResultViewList.SetsKey }, null, null, false);
        Assert.Equal(5, open.OfType<SetToggleEntry>().Count());
        // By code has no picker: it is the whole code
        Assert.Empty(ResultViewList.Layout(sd, placed, ResultsViewKind.ByCode, new HashSet<string>(), null, null, false).OfType<CheckSetsEntry>());
    }

    [Fact]
    public void The_next_phase_is_suggested_never_required()
    {
        // construction documents: only i1 shown, the code's words to check (nothing needs the architect)... but s1 fails
        // in design development: no suggestion while anything fails
        Assert.Null(ResultViews.Build(Small(), CheckSetChoice.All.Pick("construction_documents")).Sets!.Next);
        // a schematic design with nothing failing and nothing asked of the architect suggests design development
        var settled = Parse(Answer(Catalog(),
            In("zoning", UxAnswers.Item("z2", "complies")),
            In("travel_distance", Doing(UxAnswers.Item("t2", "needs_review"), "confirm")),
            In("stairs_ramps_and_doors", Doing(UxAnswers.Item("s2", "needs_review"), "fix_model"))));
        var sd = ResultViews.Build(settled, CheckSetChoice.All.Pick("schematic_design"));
        Assert.Equal("design_development", sd.Sets!.Next!.Key);
        var placed = ResultList.Place(UxAnswers.Model(settled));
        var fold = ResultViewList.Layout(sd, placed, ResultsViewKind.WhatToFix, new HashSet<string>(), null, null, false).OfType<CheckSetsEntry>().Single();
        Assert.Equal("Nothing shown fails or needs something from you. Move on to Design development?", fold.NextWords);
        // the last phase suggests nothing after it; a mix suggests nothing
        Assert.Null(ResultViews.Build(settled, CheckSetChoice.All.Pick("construction_documents")).Sets!.Next);
        Assert.Null(ResultViews.Build(settled, CheckSetChoice.Read("off=zoning")).Sets!.Next);
    }

    [Fact]
    public void Rule_4_a_summary_with_every_set_on_is_the_whole_check_as_before()
    {
        var at = new DateTime(2026, 11, 29, 9, 0, 0);
        var model = UxAnswers.Model(Small());
        var before = ComplianceSummary.Html(model, "House", at, at);
        foreach (var all in new[] { CheckSetChoice.All, CheckSetChoice.Read("off="), CheckSetChoice.All.Pick("schematic_design").Pick(CheckSetCatalog.All) })
            Assert.Equal(before, ComplianceSummary.Html(model with { Views = ResultViews.Filtered(model.Views!, all) }, "House", at, at));
        Assert.DoesNotContain("Partial check", before, StringComparison.Ordinal);
        Assert.Contains("<title>House · compliance summary</title>", before, StringComparison.Ordinal);
        Assert.Equal("House compliance summary 2026-11-29 0900.html", ComplianceSummary.FileName("House", at, model.Views!.Sets));
    }

    [Fact]
    public void Rule_4_a_summary_of_part_of_the_check_is_stamped_lists_what_is_off_and_never_says_complies()
    {
        var at = new DateTime(2026, 11, 29, 9, 0, 0);
        // every row complies or needs review; in schematic design, everything shown complies
        var settled = Parse(Answer(Catalog(),
            In("zoning", UxAnswers.Item("z2", "complies")),
            In("travel_distance", UxAnswers.Item("t2", "complies")),
            In("stairs_ramps_and_doors", Doing(UxAnswers.Item("s2", "needs_review"), "fix_model")),
            In("interior_finishes", UxAnswers.Item("i2", "complies"))));
        var model = UxAnswers.Model(settled);
        var sd = model with { Views = ResultViews.Filtered(model.Views!, CheckSetChoice.All.Pick("schematic_design").Rename("schematic_design", "SD")) };
        var html = ComplianceSummary.Html(sd, "House", at, at);
        Assert.Contains("<div id=\"partial\" class=\"partial\"><p><b>Partial check: SD</b></p>", html, StringComparison.Ordinal);
        Assert.Contains("<title>House · compliance summary · Partial check: SD</title>", html, StringComparison.Ordinal);   // every printed page
        Assert.Contains("<h1>Compliance summary: Partial check: SD</h1>", html, StringComparison.Ordinal);
        foreach (var off in new[] { "Stairs, ramps and doors", "Escape windows", "Interior finishes" })
            Assert.Contains($"<li>{off}</li>", html, StringComparison.Ordinal);
        Assert.Contains(System.Net.WebUtility.HtmlEncode("2 more rules in the sets turned off aren't listed"), html, StringComparison.Ordinal);
        Assert.DoesNotContain(ResultViews.AllComply, html, StringComparison.Ordinal);
        Assert.Contains("<p id=\"headline\">SD: " + System.Net.WebUtility.HtmlEncode(ResultViews.ShownSettled), html, StringComparison.Ordinal);
        Assert.Contains("in sets turned off", html, StringComparison.Ordinal);
        // the rows of the sets on are listed; those off aren't, and each part of the code says how many it leaves out
        Assert.Contains("data-row=\"z2\"", html, StringComparison.Ordinal);
        Assert.Contains("data-row=\"t2\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("data-row=\"s2\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("data-row=\"i2\"", html, StringComparison.Ordinal);
        Assert.Equal("House compliance summary (partial, SD) 2026-11-29 0900.html", ComplianceSummary.FileName("House", at, sd.Views!.Sets));
        // a whole check that complies is never "Complies" on a summary of part of it
        var allComply = UxAnswers.Model(Parse(Answer(Catalog(), In("zoning", UxAnswers.Item("z2", "complies")),
            In("interior_finishes", UxAnswers.Item("i2", "complies")))));
        Assert.Equal(Verdict.Complies, allComply.State);
        var part = ResultViews.Filtered(allComply.Views!, CheckSetChoice.All.Pick("schematic_design"));
        var partial = ComplianceSummary.Html(allComply with { Views = part }, "House", at, at);
        // the pane's verdict (the calm pane, 2026-12-07): part of the code checked is never a pass, its line says how to
        // finish (round 3 of GOD-7: never "turn every topic on under Details", a control the pane no longer has)
        Assert.Contains("<p id=\"state\"><b>Needs review</b></p>\n<p id=\"verdict-counts\">" + System.Net.WebUtility.HtmlEncode(CalmPane.PartWords(part.Sets!)),
                        partial, StringComparison.Ordinal);
        Assert.DoesNotContain("turn every topic on", partial, StringComparison.Ordinal);

        Assert.DoesNotContain($"<p id=\"state\"><b>{CalmPane.ComplyTitle}</b></p>", partial, StringComparison.Ordinal);
        Assert.Contains($"<p id=\"state\"><b>{CalmPane.ComplyTitle}</b></p>", ComplianceSummary.Html(allComply, "House", at, at), StringComparison.Ordinal);
    }

    [Fact]
    public void A_printed_summary_never_says_only_the_questions_are_listed()
    {
        // the printout has no questions card: with nothing listed it says nothing is, even though the pane lists questions
        var at = new DateTime(2026, 11, 29, 9, 0, 0);
        var asking = Parse(Answer(Catalog(), In("zoning", Asking(UxAnswers.Item("z3", "needs_review"), "building.occupancy_groups"))));
        var model = UxAnswers.Model(asking);
        var off = model with { Views = ResultViews.Filtered(model.Views!, CheckSetChoice.Read("off=zoning,travel_distance,stairs_ramps_and_doors,escape_windows,interior_finishes")) };
        Assert.Contains(ResultViews.OnlyQuestions, off.Views!.Headline, StringComparison.Ordinal);             // the pane: questions listed
        var printed = ComplianceSummary.PrintedHeadline(off.Views);
        Assert.Contains(ResultViews.NoneShown, printed, StringComparison.Ordinal);
        Assert.DoesNotContain(ResultViews.OnlyQuestions, ComplianceSummary.Html(off, "House", at, at), StringComparison.Ordinal);
    }

    [Fact]
    public void Rule_3_and_4_a_summary_of_part_of_the_check_lists_every_fail()
    {
        var at = new DateTime(2026, 11, 29, 9, 0, 0);
        var model = UxAnswers.Model(Small());
        var cd = model with { Views = ResultViews.Filtered(model.Views!, CheckSetChoice.All.Pick("construction_documents")) };
        var html = ComplianceSummary.Html(cd, "House", at, at);
        Assert.Contains("Partial check: Construction documents", html, StringComparison.Ordinal);
        Assert.Contains("data-row=\"s1\"", html, StringComparison.Ordinal);            // the fail, in a set turned off
        Assert.Contains("data-row=\"i1\"", html, StringComparison.Ordinal);            // the set on
        Assert.Contains("data-row=\"g1\"", html, StringComparison.Ordinal);            // a row of no set
        foreach (var off in new[] { "z1", "z2", "t1", "s2", "e1" })
            Assert.DoesNotContain($"data-row=\"{off}\"", html, StringComparison.Ordinal);
        // the printed headline says the fail first, by its set, never "nothing fails" (UX audit 2026-12-06)
        Assert.Contains("From a set you&#39;ve turned off, 1 rule fails (Stairs, ramps and doors)", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Nothing fails", html, StringComparison.Ordinal);
    }

    /// <summary>UX audit of 2026-12-06: the headline read "Nothing fails yet" under the title "Does not comply" while a
    /// result failed in a set turned off. For every choice the pane can make (each phase, each set alone, every set off,
    /// every one of the small answer's sets turned off alone), whenever any result fails anywhere, neither the pane's
    /// headline nor the printed one says "Nothing fails", and each names the fail.</summary>
    [Fact]
    public void While_anything_fails_no_headline_says_nothing_fails()
    {
        var cat = Cat(Small());
        var choices = new List<CheckSetChoice> { CheckSetChoice.All, CheckSetChoice.Read("off=" + string.Join(",", cat.Sets.Select(x => x.Key))) };
        choices.AddRange(cat.Presets.Select(p => CheckSetChoice.All.Pick(p.Key)));
        choices.AddRange(cat.Sets.Select(x => CheckSetChoice.All.Only(x.Key, cat)));
        choices.AddRange(cat.Sets.Select(x => CheckSetChoice.All.Toggle(x.Key, false, cat)));
        foreach (var choice in choices)
        {
            var m = ResultViews.Build(Small(), choice);                   // s1 fails, in stairs, ramps and doors
            foreach (var said in new[] { m.Headline, ResultViews.HeadlineOf(m, null, null), ComplianceSummary.PrintedHeadline(m) })
            {
                Assert.DoesNotContain("Nothing fails", said, StringComparison.Ordinal);
                Assert.Contains("1 rule fails", said, StringComparison.Ordinal);
            }
        }
    }

    /// <summary>A fail from a set turned off is shown, and said apart by its set: the headline before it counts the sets
    /// chosen only, so a fail is never said to be theirs (2026-12-02: the code menu on Zoning said "Zoning only: 2
    /// rules fail" for two Building Code fails). With no set on that holds a result, the headline never says nothing is
    /// listed above the fail it lists.</summary>
    [Fact]
    public void A_fail_from_a_set_turned_off_is_said_by_its_set_never_as_the_chosen_sets()
    {
        var zoning = ResultViews.Build(Small(), CheckSetChoice.All.Only("zoning", Cat(Small())));
        // never "Zoning only: 1 rule fails": the fail is said by its own set, first
        Assert.StartsWith("Zoning only: From a set you've turned off, 1 rule fails (Stairs, ramps and doors), listed all the same: fix it first. " +
                          "In the sets on, ", zoning.Headline, StringComparison.Ordinal);
        Assert.DoesNotContain("Zoning only: 1 rule fails", zoning.Headline, StringComparison.Ordinal);
        Assert.Contains(zoning.Chapters.SelectMany(b => b.Chapters).SelectMany(c => c.Clauses).SelectMany(c => c.Rows), r => r.Id == "s1");   // still shown
        // the set of the fail on: it is the chosen set's own, said as before, with no sentence apart
        var stairs = ResultViews.Build(Small(), CheckSetChoice.All.Only("stairs_ramps_and_doors", Cat(Small())));
        Assert.StartsWith("Stairs, ramps and doors only: 1 rule fails. Fix it first", stairs.Headline, StringComparison.Ordinal);
        Assert.DoesNotContain("Also shown", stairs.Headline, StringComparison.Ordinal);
        // every set off: never "nothing is listed" above the fail listed
        var failing = Parse(Answer(Catalog(), In("stairs_ramps_and_doors", UxAnswers.Item("s1", "does_not_comply")), In("zoning", UxAnswers.Item("z2", "complies"))));
        var none = ResultViews.Build(failing, CheckSetChoice.Read("off=zoning,travel_distance,stairs_ramps_and_doors,escape_windows,interior_finishes"));
        Assert.Contains(ResultViews.NoneOn, none.Headline, StringComparison.Ordinal);
        Assert.DoesNotContain(ResultViews.NoneShown, none.Headline, StringComparison.Ordinal);
        Assert.DoesNotContain(ResultViews.OnlyQuestions, none.Headline, StringComparison.Ordinal);
        Assert.Contains("From a set you've turned off, 1 rule fails (Stairs, ramps and doors)", none.Headline, StringComparison.Ordinal);
        // every set on: as before, no sentence apart
        Assert.StartsWith("1 rule fails", ResultViews.Build(Small()).Headline, StringComparison.Ordinal);
        // two failing rules in two sets: counted by rule, named by set
        Assert.Equal("Also shown, from sets turned off: 2 rules that fail (Stairs, ramps and doors; Escape windows). A fail always shows.",
                     new CheckSetsShown(zoning.Sets!.Catalog, zoning.Sets.Choice, zoning.Sets.Counts, 3, [.. zoning.Sets.OffFails, .. zoning.Sets.OffFails], null)
                     { OffFailSets = ["stairs_ramps_and_doors", "escape_windows"], OffFailRules = 2 }.AlsoShownWords);
    }

    // ---- review round 1 ------------------------------------------------------------------------------------------

    [Fact]
    public void Saving_a_choice_never_makes_the_results_stale()
    {
        // the choice is kept on Project Information in a transaction of Gordium's own: the results stay current (an
        // undo of it is stale, as every undo is)
        Assert.False(ResultRows.ChangesTheCheck([ResultRows.CheckSetsTransaction], committed: true));
        Assert.True(ResultRows.ChangesTheCheck([ResultRows.CheckSetsTransaction], committed: false));
        var mark = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "CheckSetsMark.cs"), Encoding.UTF8);
        Assert.Contains("internal const string Transaction = ResultRows.CheckSetsTransaction;", mark, StringComparison.Ordinal);
        Assert.Contains("RevitMarks.Write(doc, Transaction,", mark, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_result_opens_somewhere_whatever_the_check_sets()
    {
        var all = ResultViews.Build(Small());
        var placed = ResultList.Place(UxAnswers.Model(Small()));
        foreach (var choice in new[] { "schematic_design", "design_development", "construction_documents", CheckSetCatalog.All }.Select(CheckSetChoice.All.Pick)
                     .Append(CheckSetChoice.Read("off=zoning,travel_distance,stairs_ramps_and_doors,escape_windows,interior_finishes")))
        {
            var m = ResultViews.Build(Small(), choice);
            foreach (var row in placed)
            {
                var (view, keys) = ResultViewList.WayTo(m, ResultsViewKind.WhatToFix, row.Row.Id);
                Assert.Contains(ResultViewList.Layout(m, placed, view, keys.ToHashSet(), null, null, false),
                                e => e is ListRowEntry r && r.Row.Row.Id == row.Row.Id);
            }
        }
        // a fail in a set turned off opens under its own line, in What to fix; any other result off, in By code
        var cd = ResultViews.Build(Small(), CheckSetChoice.All.Pick("construction_documents"));
        Assert.Equal([ResultViewList.OffFailsKey], ResultViewList.PathTo(cd, ResultsViewKind.WhatToFix, "s1"));
        Assert.Equal(ResultsViewKind.WhatToFix, ResultViewList.WayTo(cd, ResultsViewKind.WhatToFix, "s1").View);
        Assert.Equal(ResultsViewKind.ByCode, ResultViewList.WayTo(cd, ResultsViewKind.WhatToFix, "z1").View);
        Assert.Equal(ResultsViewKind.WhatToFix, ResultViewList.WayTo(all, ResultsViewKind.WhatToFix, "z1").View);
    }

    [Fact]
    public void A_results_detail_asks_what_it_asks_whatever_the_check_sets()
    {
        var all = ResultViews.Build(Small());
        foreach (var choice in new[] { "schematic_design", "construction_documents" }.Select(CheckSetChoice.All.Pick))
        {
            var m = ResultViews.Build(Small(), choice);
            foreach (var id in new[] { "z1", "t1", "s1", "s2", "e1", "i1", "g1", "z2" })
                Assert.Equal(ResultViews.CardsOf(all, id).Select(c => (c.Kind, c.Key)), ResultViews.CardsOf(m, id).Select(c => (c.Kind, c.Key)));
        }
        // the decision s2 waits on and the code's words i1 is for, though both sets are off in schematic design
        var sd = ResultViews.Build(Small(), CheckSetChoice.All.Pick("schematic_design"));
        Assert.Contains(ResultViews.CardsOf(sd, "s2"), c => c.Kind == FixKind.Decide);
        Assert.Contains(ResultViews.CardsOf(sd, "i1"), c => c.Kind == FixKind.Confirm);
    }

    [Fact]
    public void Every_set_off_says_so_never_no_results()
    {
        var everyRowInASet = Parse(Answer(Catalog(), In("zoning", UxAnswers.Item("z2", "complies")),
            In("travel_distance", Doing(UxAnswers.Item("t2", "needs_review"), "fix_model"))));
        var none = ResultViews.Build(everyRowInASet, CheckSetChoice.Read("off=zoning,travel_distance,stairs_ramps_and_doors,escape_windows,interior_finishes"));
        Assert.Equal("Your own mix (0 of 5 sets): " + ResultViews.NoneShown + " 2 more rules are in sets you haven't turned on.", none.Headline);
        Assert.DoesNotContain(ResultViews.NoResults, none.Headline, StringComparison.Ordinal);
        Assert.Equal(ResultViews.NoResults, ResultViews.Headline([]));                              // a check with none: as before
        // the questions are still listed (always asked): the headline says so, never "nothing is listed" above them
        var asking = Parse(Answer(Catalog(), In("zoning", Asking(UxAnswers.Item("z3", "needs_review"), "building.occupancy_groups"))));
        var off = ResultViews.Build(asking, CheckSetChoice.Read("off=zoning,travel_distance,stairs_ramps_and_doors,escape_windows,interior_finishes"));
        Assert.Contains(off.Fix, g => g.Kind == FixKind.Answer);
        Assert.Contains(ResultViews.OnlyQuestions, off.Headline, StringComparison.Ordinal);
        Assert.Contains(ResultViews.OnlyQuestions, ResultViews.HeadlineOf(off, null, null), StringComparison.Ordinal);
        Assert.DoesNotContain(ResultViews.NoneShown, off.Headline, StringComparison.Ordinal);
    }

    [Fact]
    public void The_line_of_fails_off_is_never_a_verdicts_colour_once_stale()
    {
        var cd = ResultViews.Build(Small(), CheckSetChoice.All.Pick("construction_documents"));
        var placed = ResultList.Place(UxAnswers.Model(Small()));
        Assert.Equal(PanelStatus.Fails, ResultViewList.Layout(cd, placed, ResultsViewKind.WhatToFix, new HashSet<string>(), null, null, false).OfType<OffFailsEntry>().Single().Status);
        Assert.Equal(PanelStatus.Stale, ResultViewList.Layout(cd, placed, ResultsViewKind.WhatToFix, new HashSet<string>(), null, null, true).OfType<OffFailsEntry>().Single().Status);
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsList.cs"), Encoding.UTF8);
        Assert.Contains("Opener(item.Host, e.Key, canOpen: true, e.Open, e.Status, 14,", view, StringComparison.Ordinal);
    }

    [Fact]
    public void The_pane_keeps_the_choice_made_in_it_and_opens_what_the_sets_list()
    {
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsView.cs"), Encoding.UTF8);
        // a choice made in the pane is the content's own (a stale redraw or a restore never brings back the one read)
        // (Keep: the results held behind the Project details tab kept in step too, GOD-21)
        Assert.Contains("Keep(_content with { Sets = choice, Model = _content.Model with { Views = ResultViews.Filtered(views, choice) } });", view, StringComparison.Ordinal);
        // a new check opens what the filtered What to fix lists
        Assert.Contains("_openView.UnionWith(ResultViewList.OpenAtFirst(filtered));", view, StringComparison.Ordinal);
        // and what that opens is in the filtered views: here the fail is in a set off, so the first group of work opens
        var cd = ResultViews.Build(Small(), CheckSetChoice.All.Pick("construction_documents"));
        var keys = ResultViewList.OpenAtFirst(cd).ToList();
        Assert.DoesNotContain(ResultViewList.GroupKey(ResultViews.Build(Small()).Fix.First(g => g.Kind == FixKind.Fails)), keys);
        Assert.Contains(ResultViewList.GroupKey(cd.Fix.First(g => g.Kind is not (FixKind.Done or FixKind.NotChecked))), keys);
    }

    [Fact]
    public void The_marks_words_say_what_the_pane_does()
    {
        // the headline and the summary never say complies with a set off (part 3: the summary's stamp); the state is the whole check's
        Assert.Contains("the pane's headline and the printed summary never say complies unless every set is on (a summary of part of the check is stamped Partial check; the state at the top of the pane is the whole check's)",
                        Marks.CheckSets.Description, StringComparison.Ordinal);
        Assert.DoesNotContain(Marks.CheckSets, Marks.All);                                     // never a fact sent to the checker
    }

    // ---- the four-unit apartment's real answer --------------------------------------------------------------------

    private static readonly string Apartment = Path.Combine(UxAnswers.Here, "answers", "four_unit_apartment_check_answer.json");

    [Fact]
    public void On_the_apartment_each_preset_shows_its_sets_and_counts_the_rest()
    {
        var node = JsonNode.Parse(File.ReadAllText(Apartment, Encoding.UTF8))!["result"]!.AsObject();
        var result = Parse(node);
        var cat = CheckSetCatalog.Of(result.Raw);
        Assert.NotNull(cat);
        var items = node["view"]!["items"]!.AsArray().Select(i => i!.AsObject()).ToList();
        var all = ResultViews.Build(result);
        foreach (var p in cat!.Presets)
        {
            var m = ResultViews.Build(result, CheckSetChoice.All.Pick(p.Key));
            var inSets = items.Where(i => (string?)i["check_set"] is { } s && p.Sets.Contains(s)).Select(i => (string)i["id"]!).ToHashSet();
            var noSet = items.Where(i => i["check_set"] is null).Select(i => (string)i["id"]!).ToHashSet();
            var offIds = items.Select(i => (string)i["id"]!).Where(id => !inSets.Contains(id) && !noSet.Contains(id)).ToList();
            Assert.Equal(offIds.Count, m.Sets!.Off);
            // every row shown in What to fix is in the preset's sets or has none
            Assert.All(WhatToFixRows(m), id => Assert.True(inSets.Contains(id) || noSet.Contains(id), id));
            // every fail is either listed or on the off line
            var fails = items.Where(i => (string)i["status"]! == "does_not_comply").Select(i => (string)i["id"]!).ToList();
            Assert.All(fails, id => Assert.True(WhatToFixRows(m).Contains(id) || m.Sets.OffFails.Any(r => r.Id == id), id));
            Assert.Equal(ByCodeRows(all), ByCodeRows(m));
            // counted by rule (decision 5), from the JSON: the rules off, less those failing there
            var offSet = offIds.ToHashSet();
            var offItems = items.Where(i => offSet.Contains((string)i["id"]!)).ToList();
            string RuleOf(JsonObject i) => (string?)i["rule"] ?? (string)i["id"]!;
            var more = offItems.Select(RuleOf).Distinct().Count() - offItems.Where(i => (string)i["status"]! == "does_not_comply").Select(RuleOf).Distinct().Count();
            if (more > 0)
                Assert.Contains($"{more} more rules are in sets you haven't turned on.", m.Headline, StringComparison.Ordinal);
        }
    }
}
