using System.Text;
using System.Text.Json.Nodes;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>"What should Gordium check first?" (CheckFirst; docs/decisions/2026-12-04_check_first_topics.md): which
/// topics apply, why, how many rules each holds, which are ticked at first, and when the card is asked at all. Pinned on
/// a small answer counted by hand, and on the four-unit apartment's real answer against what the law says of it (the
/// Building Code governs a multiple-family building; the Existing Building Code runs only for work on an existing one).</summary>
public sealed class CheckFirstTests
{
    private static JsonObject Catalog() => new()
    {
        ["sets"] = new JsonArray(Set("zoning", "Zoning"), Set("travel_distance", "Travel distance"),
                                 Set("stairs_ramps_and_doors", "Stairs, ramps and doors"), Set("escape_windows", "Escape windows"),
                                 Set("interior_finishes", "Interior finishes")),
        ["presets"] = new JsonArray(Preset("schematic_design", "Schematic design", "zoning", "travel_distance"),
                                    Preset("design_development", "Design development", "stairs_ramps_and_doors", "escape_windows"),
                                    Preset("construction_documents", "Construction documents", "interior_finishes")),
    };

    private static JsonObject Set(string key, string name) => new() { ["key"] = key, ["name"] = name, ["covers"] = name + "." };

    private static JsonObject Preset(string key, string name, params string[] sets) =>
        new() { ["key"] = key, ["name"] = name, ["sets"] = new JsonArray(sets.Select(s => (JsonNode)s).ToArray()) };

    private static JsonObject In(string set, JsonObject item, string? section = null, string? rule = null)
    {
        item["check_set"] = set;
        if (rule is not null)
            item["rule"] = rule;
        if (section is not null)
            item["in_code"] = new JsonObject { ["document"] = "2025 Building Code of New York State (BCNYS)", ["section"] = section };
        return item;
    }

    /// <summary>Counted by hand: zoning z1 needs review and z2 complies (applies, 2 rules); travel distance t1 and t2
    /// don't apply, t1 and t2 for one reason, t3 for another (doesn't apply: the commonest reason); stairs s1 fails
    /// in 1010 and s2 needs review in 1011, s3 in 1010 again (applies, 3 rules); escape windows has no row (none of its
    /// rules ran); interior finishes i1 needs review (applies, 1 rule).</summary>
    private static CheckResult Small(JsonObject? whichCode = null)
    {
        JsonObject[] items =
        [
            In("zoning", UxAnswers.Item("z1", "needs_review"), rule: "R-3a.height"),
            In("zoning", UxAnswers.Item("z2", "complies"), rule: "R-3a.use"),
            In("travel_distance", UxAnswers.Item("t1", "not_applicable", reason: "Group R-3 only"), rule: "t.a"),
            In("travel_distance", UxAnswers.Item("t2", "not_applicable", reason: "Group R-3 only"), rule: "t.b"),
            In("travel_distance", UxAnswers.Item("t3", "not_applicable", reason: "No mezzanine"), rule: "t.c"),
            In("stairs_ramps_and_doors", UxAnswers.Item("s1", "does_not_comply"), "1010", "s.door"),
            In("stairs_ramps_and_doors", UxAnswers.Item("s2", "needs_review"), "1011", "s.stair"),
            In("stairs_ramps_and_doors", UxAnswers.Item("s3#2", "needs_review"), "1010", "s.door"),
            In("stairs_ramps_and_doors", UxAnswers.Item("s4", "needs_review"), "1014", "s.rail"),
            In("interior_finishes", UxAnswers.Item("i1", "needs_review"), "803", "i.wall"),
            UxAnswers.Item("g1", "not_checked"),
        ];
        var groups = items.GroupBy(i => (string)i["status"]! switch { "does_not_comply" => "fails", "complies" or "not_applicable" => "complies", _ => "review" })
                          .Select(g => UxAnswers.Group(g.Key, [.. g.Select(i => (string)i["id"]!)])).ToArray();
        var result = new JsonObject
        {
            ["view"] = new JsonObject
            {
                ["items"] = new JsonArray(items.Select(i => (JsonNode)i).ToArray()), ["summary"] = "s", ["state"] = "does_not_comply",
                ["groups"] = new JsonArray(groups.Select(g => (JsonNode)g).ToArray()), ["check_sets"] = Catalog(),
            },
            ["report_error"] = null,
        };
        if (whichCode is not null)
            result["which_code"] = whichCode;
        return UxAnswers.Parse(result);
    }

    [Fact]
    public void A_topic_applies_when_any_of_its_results_is_other_than_doesnt_apply()
    {
        var card = CheckFirst.Of(Small(), CheckFirst.FirstChoice(CheckSetCatalog.Of(Small().Raw)!))!;
        Assert.Equal(["zoning", "stairs_ramps_and_doors", "interior_finishes"], card.Applying.Select(t => t.Set.Key));
        Assert.Equal(["travel_distance", "escape_windows"], card.NotApplying.Select(t => t.Set.Key));
        // rules, not results: s3#2 is s.door again
        Assert.Equal([2, 3, 1], card.Applying.Select(t => t.Rules));
        Assert.Equal("3 rules", card.Applying[1].RulesWords);
        Assert.Equal("1 rule", card.Applying[2].RulesWords);
        Assert.Equal([0, 1, 0], card.Applying.Select(t => t.Fails));
        Assert.Equal("2 topics don't apply", card.NotApplyingWords);
    }

    [Fact]
    public void Each_reason_says_where_in_the_code_and_what_came_of_it()
    {
        var card = CheckFirst.Of(Small(), CheckSetChoice.All)!;
        // counted by rule (decision 5): s.door fails at s1 (and needs review at s3: its worst is the fail), s.stair and
        // s.rail need review
        Assert.Equal("BCNYS 1010, 1011, 1014: 1 rule fails, 2 need review", card.Applying[1].Reason);
        Assert.Equal("1 rule fails", card.Applying[1].FailsWords);          // said apart, in the fails' colour
        Assert.Null(card.Applying[0].FailsWords);
        Assert.Equal("BCNYS 803: 1 rule needs review", card.Applying[2].Reason);
        Assert.Equal("1 rule needs review, 1 complies", card.Applying[0].Reason);         // no place in a code sent: the counts
        // doesn't apply: the commonest of its results' own reasons
        Assert.Equal("Group R-3 only (and 1 other reason).", card.NotApplying[0].Reason);
        // no result at all, no code choice sent
        Assert.Equal("None of its rules ran for this building.", card.NotApplying[1].Reason);
    }

    [Fact]
    public void A_topic_with_no_result_names_the_code_the_building_is_checked_under()
    {
        var which = new JsonObject
        {
            ["code"] = "residential_code", ["title"] = "2025 Residential Code of New York State",
            ["cites"] = new JsonArray(
                new JsonObject { ["section"] = "BCNYS 101.2", ["document"] = "2025 Building Code of New York State" },
                new JsonObject { ["section"] = "RCNYS R101.2", ["document"] = "2025 Residential Code of New York State" }),
        };
        var card = CheckFirst.Of(Small(which), CheckSetChoice.All)!;
        // the citation of the code that governs, never the other book's
        Assert.Equal("None of its rules ran for this building: Gordium checks it under the 2025 Residential Code of New York State (RCNYS R101.2).",
                     card.NotApplying[1].Reason);
    }

    [Fact]
    public void A_long_reason_is_shortened_and_the_other_reasons_are_still_counted()
    {
        // review round 2: a reason of 140 characters or more lost "(and 1 other reason)" to a second shortening
        var rows = new[] { new string('x', 200), "Other" }.Select((reason, i) => UxAnswers.Parse(new JsonObject
        {
            ["view"] = new JsonObject
            {
                ["items"] = new JsonArray(In("zoning", UxAnswers.Item("n" + i, "not_applicable", reason: reason))),
                ["summary"] = "s", ["state"] = "needs_review", ["groups"] = new JsonArray(UxAnswers.Group("complies", ["n" + i])),
            },
            ["report_error"] = null,
        }).Items[0]).ToList();
        rows.Add(rows[0]);                                   // the long one is the commonest
        var said = CheckFirst.AsideWhy(rows);
        Assert.EndsWith("… (and 1 other reason).", said, StringComparison.Ordinal);
        Assert.StartsWith(new string('x', 160), said, StringComparison.Ordinal);
    }

    /// <summary>A topic none of whose rules ran is "doesn't apply" only when the answer settles it: while the checker
    /// still asks whether this is work on an existing building (a result in review asking Gordium: Project work), the
    /// Existing building topic is listed with the topics that apply, saying it waits on that question; stated (the
    /// question gone, or settled), it is folded with why (eval of 2026-12-06, never a false "doesn't apply").</summary>
    [Fact]
    public void A_topic_waiting_on_an_open_question_is_never_folded_as_not_applying()
    {
        CheckResult With(string? questionStatus, bool asideResult = false)
        {
            var items = new JsonArray(In("zoning", UxAnswers.Item("z1", "needs_review")));
            if (asideResult)
                items.Add(In("existing_building", UxAnswers.Item("b1", "not_applicable", reason: "No room in the work area")));
            if (questionStatus is not null)
            {
                var q = UxAnswers.Item("existing_building.question", questionStatus);
                q["asks"] = new JsonArray(new JsonObject { ["key"] = "field:building.existing_building_work", ["field"] = "building.existing_building_work" });
                items.Add(q);
            }
            var catalog = new JsonObject
            {
                ["sets"] = new JsonArray(Set("zoning", "Zoning"), Set("existing_building", "Existing building")),
                ["presets"] = new JsonArray(Preset("design_development", "Design development", "zoning")),
            };
            var groups = items.GroupBy(i => (string)i!["status"]! is "complies" or "not_applicable" ? "complies" : "review")
                              .Select(g => (JsonNode)UxAnswers.Group(g.Key, [.. g.Select(i => (string)i!["id"]!)])).ToArray();
            return UxAnswers.Parse(new JsonObject
            {
                ["view"] = new JsonObject
                {
                    ["items"] = items, ["summary"] = "s", ["state"] = "needs_review",
                    ["groups"] = new JsonArray(groups), ["check_sets"] = catalog,
                },
                ["report_error"] = null,
            });
        }
        var open = CheckFirst.Of(With("needs_review"), CheckSetChoice.All)!;
        Assert.Empty(open.NotApplying);
        var waits = open.Applying.Single(t => t.Set.Key == "existing_building");
        Assert.Equal(CheckFirst.Gates.Single().Words, waits.Reason);
        Assert.Equal(CheckFirst.WaitsOnProjectWork, CheckFirst.OpenGate(With("needs_review"), "existing_building")!.Badge);
        Assert.Equal(0, waits.Rules);
        // its words never say "not answered" to an architect who typed a word Gordium can't read (the checker asks the
        // same field then: existing_work.py SAID, review round 1 of the eval fixes)
        Assert.Contains("isn't settled", waits.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("answered", waits.Reason, StringComparison.Ordinal);
        // results that only don't apply while the question is open: not ruled out either (whether they apply can turn on
        // the same answer; review round 1)
        Assert.Contains(CheckFirst.Of(With("needs_review", asideResult: true), CheckSetChoice.All)!.Applying, t => t.Set.Key == "existing_building");
        Assert.Equal(["existing_building"], CheckFirst.Of(With(null, asideResult: true), CheckSetChoice.All)!.NotApplying.Select(t => t.Set.Key));
        // stated (no question left), or the question settled: none of its rules ran, folded with why
        foreach (var settled in new[] { null, "complies" })
        {
            var card = CheckFirst.Of(With(settled), CheckSetChoice.All)!;
            Assert.Equal(["existing_building"], card.NotApplying.Select(t => t.Set.Key));
            Assert.DoesNotContain(card.Applying, t => t.Set.Key == "existing_building");
        }
    }

    /// <summary>Review round 2: when a law's rules were refused (its certificate missing or stale, or its rules failing
    /// their checks) the answer holds only the law's own line, of no rule and no topic; every topic of that law then had
    /// no result and was folded as "doesn't apply". While such a line is open no topic is ruled out; the law's line for
    /// the sections it has no rules for (".not_checked_yet") is no such line.</summary>
    [Fact]
    public void No_topic_is_ruled_out_while_a_law_didnt_run()
    {
        CheckResult With(params JsonObject[] extra)
        {
            var items = new JsonArray(In("zoning", UxAnswers.Item("z1", "needs_review")));
            foreach (var e in extra)
                items.Add(e);
            var catalog = new JsonObject
            {
                ["sets"] = new JsonArray(Set("zoning", "Zoning"), Set("stairs_ramps_and_doors", "Stairs, ramps and doors")),
                ["presets"] = new JsonArray(Preset("design_development", "Design development", "zoning")),
            };
            // one group of them all (a group key is given once: the worker's answer never repeats one)
            var groups = new JsonNode[] { UxAnswers.Group("review", [.. items.Select(i => (string)i!["id"]!)]) };
            return UxAnswers.Parse(new JsonObject
            {
                ["view"] = new JsonObject
                {
                    ["items"] = items, ["summary"] = "s", ["state"] = "needs_review",
                    ["groups"] = new JsonArray(groups), ["check_sets"] = catalog,
                },
                ["report_error"] = null,
            });
        }
        JsonObject Law(string id, string status)
        {
            var i = UxAnswers.Item(id, status);
            i["law"] = "Egress (NY State Building Code 2025)";
            i["law_key"] = "new_york/new_york_state_building";
            return i;
        }
        foreach (var (id, status) in new[] { ("egress.rules", "needs_review"), ("egress.waiting", "not_checked") })
        {
            var card = CheckFirst.Of(With(Law(id, status)), CheckSetChoice.All)!;
            Assert.Empty(card.NotApplying);
            var stairs = card.Applying.Single(t => t.Set.Key == "stairs_ramps_and_doors");
            Assert.StartsWith("Not ruled out yet: the rules of Egress (NY State Building Code 2025) didn't run", stairs.Reason, StringComparison.Ordinal);
            Assert.Equal(CheckFirst.LawDidntRun, CheckFirst.OpenGate(With(Law(id, status)), "stairs_ramps_and_doors")!.Badge);
            // review round 3: zoning's rules are the place's own, never a state law's: no law line holds it
            Assert.Null(CheckFirst.OpenGate(With(Law(id, status)), "zoning"));
            // and the card's first line says some topics aren't ruled out yet, never "Gordium has already checked every rule"
            Assert.Equal(CheckFirst.IntroOpen, card.IntroWords);
        }
        Assert.Equal(CheckFirst.Intro, CheckFirst.Of(With(), CheckSetChoice.All)!.IntroWords);
        // review round 4: every topic holding live results (another law's) while a law's line is open: still not every
        // rule ran
        var stairsLive = In("stairs_ramps_and_doors", UxAnswers.Item("s1", "needs_review"));
        Assert.Equal(CheckFirst.IntroOpen, CheckFirst.Of(With(stairsLive, Law("egress.rules", "needs_review")), CheckSetChoice.All)!.IntroWords);
        Assert.Equal(CheckFirst.Intro, CheckFirst.Of(With(In("stairs_ramps_and_doors", UxAnswers.Item("s1", "needs_review"))), CheckSetChoice.All)!.IntroWords);
        // the law's not-checked-yet line, or no law line at all: none of stairs' rules ran, folded with why
        foreach (var extra in new JsonObject[][] { [Law("egress.not_checked_yet", "needs_review")], [] })
            Assert.Equal(["stairs_ramps_and_doors"], CheckFirst.Of(With(extra), CheckSetChoice.All)!.NotApplying.Select(t => t.Set.Key));
    }

    /// <summary>A topic's reason counts results, the count beside it rules (eval of 2026-12-06: "36 rules … 139 need
    /// review" read as 139 of 36): the first count says "results".</summary>
    [Fact]
    public void A_reason_says_rules_as_the_rule_count_beside_it_does()
    {
        // counted by rule (Ben's decision 5 of 2026-12-06): the reason's counts and the rule count beside it are one unit
        // (by hand: s.door fails at s1 and needs review at s3, s.stair and s.rail need review: 3 rules)
        var card = CheckFirst.Of(Small(), CheckSetChoice.All)!;
        Assert.All(card.Applying, t => Assert.Matches(@":? ?\d+ rules? ", t.Reason));
        Assert.EndsWith("1 rule fails, 2 need review", card.Applying[1].Reason, StringComparison.Ordinal);
        Assert.Equal("3 rules", card.Applying[1].RulesWords);
    }

    [Fact]
    public void More_than_three_sections_are_said_as_and_N_more()
    {
        var live = Enumerable.Range(0, 5).Select(i => UxAnswers.Parse(new JsonObject
        {
            ["view"] = new JsonObject
            {
                ["items"] = new JsonArray(In("zoning", UxAnswers.Item("x" + i, "needs_review"), (1000 + 9 - i).ToString(System.Globalization.CultureInfo.InvariantCulture))),
                ["summary"] = "s", ["state"] = "needs_review", ["groups"] = new JsonArray(UxAnswers.Group("review", ["x" + i])),
            },
            ["report_error"] = null,
        }).Items[0]).ToList();
        Assert.Equal("BCNYS 1005, 1006, 1007 and 2 more: 5 rules need review", CheckFirst.AppliesWhy(live));
    }

    [Fact]
    public void The_card_ticks_design_development_at_first_and_follows_the_choice()
    {
        var r = Small();
        var cat = CheckSetCatalog.Of(r.Raw)!;
        var first = CheckFirst.FirstChoice(cat);
        Assert.Equal("preset=design_development", first.Words());
        var card = CheckFirst.Of(r, first)!;
        Assert.Equal([false, true, false], card.Applying.Select(t => t.On));
        Assert.Equal("design_development", card.Preset);
        Assert.Equal(1, card.OnCount);
        // the team's phase names are kept
        Assert.Equal("DD", CheckFirst.FirstChoice(cat, CheckSetChoice.All.Rename("design_development", "DD")).NameOf("design_development", cat));
        // ticking a topic is the choice's own toggle (the architect's own mix)
        var mix = CheckFirst.Of(r, first.Toggle("zoning", true, cat))!;
        Assert.Equal([true, true, false], mix.Applying.Select(t => t.On));
        Assert.Null(mix.Preset);
        // a catalog without design development (a later rulebook) starts on every topic, never on none
        var other = new JsonObject
        {
            ["sets"] = new JsonArray(Set("zoning", "Zoning")),
            ["presets"] = new JsonArray(Preset("schematic_design", "Schematic design", "zoning")),
        };
        var noDd = CheckSetCatalog.Of(UxAnswers.Parse(new JsonObject
        {
            ["view"] = new JsonObject
            {
                ["items"] = new JsonArray(UxAnswers.Item("a", "needs_review")), ["summary"] = "s", ["state"] = "needs_review",
                ["groups"] = new JsonArray(UxAnswers.Group("review", ["a"])), ["check_sets"] = other,
            },
            ["report_error"] = null,
        }).Raw)!;
        Assert.True(CheckFirst.FirstChoice(noDd).IsAll(noDd));
    }

    [Fact]
    public void A_fail_in_a_topic_left_unticked_is_said_to_show_all_the_same()
    {
        var r = Small();
        var cat = CheckSetCatalog.Of(r.Raw)!;
        Assert.Null(CheckFirst.Of(r, CheckFirst.FirstChoice(cat))!.OffFailsWords);      // the stairs' fail is ticked
        var off = CheckFirst.Of(r, CheckSetChoice.All.Pick("schematic_design"))!;
        Assert.Equal("1 rule fails in a topic you haven't ticked (Stairs, ramps and doors). It is listed all the same: a fail always shows.",
                     off.OffFailsWords);
        // and the results' own safety rule holds for the same choice: the fail is listed, the headline never says complies
        var views = ResultViews.Build(r, CheckSetChoice.All.Pick("schematic_design"));
        Assert.Contains(views.Sets!.OffFails, row => row.Id == "s1");
        Assert.DoesNotContain(ResultViews.AllComply, views.Headline, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("  ", true)]
    [InlineData("preset=all", false)]                     // every topic, chosen: never asked again
    [InlineData("preset=design_development", false)]
    [InlineData("off=zoning", false)]
    [InlineData("names=design_development:DD", false)]    // a team that named its phases has been here
    public void The_card_is_asked_only_while_no_choice_is_kept(string? words, bool asks) =>
        Assert.Equal(asks, CheckFirst.Asks(words));

    [Fact]
    public void An_answer_with_no_check_sets_has_no_card()
    {
        var r = UxAnswers.Answer("needs_review", UxAnswers.Item("a", "needs_review"));
        Assert.Null(CheckFirst.Of(r, CheckSetChoice.All));
        Assert.Null(CheckFirst.Of(ResultViews.Build(r), CheckSetChoice.All));
    }

    [Fact]
    public void The_card_changes_no_result()
    {
        // the card reads the answer; the views made for its choice are the views the code menu makes for the same choice
        var r = Small();
        var cat = CheckSetCatalog.Of(r.Raw)!;
        var first = CheckFirst.FirstChoice(cat);
        var before = ResultViews.Build(r, first);
        _ = CheckFirst.Of(r, first);
        var after = ResultViews.Build(r, first);
        Assert.Equal(before.Headline, after.Headline);
        Assert.Equal(before.Summary, after.Summary);
        Assert.Equal(r.Items.Select(i => (i.Id, i.Status)), Small().Items.Select(i => (i.Id, i.Status)));
    }

    // ---- the four-unit apartment's real answer ---------------------------------------------------------------------

    private static readonly string Apartment = Path.Combine(UxAnswers.Here, "answers", "four_unit_apartment_check_answer.json");

    [Fact]
    public void On_the_apartment_every_topic_applies_and_the_existing_building_waits_on_its_open_question()
    {
        var node = JsonNode.Parse(File.ReadAllText(Apartment, Encoding.UTF8))!["result"]!.AsObject();
        var r = UxAnswers.Parse(node);
        var cat = CheckSetCatalog.Of(r.Raw)!;
        var card = CheckFirst.Of(r, CheckFirst.FirstChoice(cat))!;
        // what the law says of it: a multiple-family building is the Building Code's (R101.2 lists only one- and
        // two-family dwellings and townhouses), whose rules reach every topic; the Existing Building Code runs only for
        // work on an existing building, which the recorded request doesn't state: an open question (the checker's own
        // "New building, or work on an existing building?" line), so the topic isn't ruled out (eval of 2026-12-06:
        // it sat folded under "doesn't apply" while Project work was blank)
        Assert.Equal("building_code", (string?)node["which_code"]!["code"]);
        Assert.Contains(r.Items, i => i.Id == "existing_building.question" && i.Status == Verdict.NeedsReview);
        Assert.Empty(card.NotApplying);
        Assert.Null(card.NotApplyingWords);
        var existing = card.Applying.Single(t => t.Set.Key == "existing_building");
        Assert.Contains("Gordium: Project work", existing.Reason, StringComparison.Ordinal);
        Assert.Equal("none ran yet", existing.RulesWords);
        Assert.Equal(cat.Sets.Count, card.Applying.Count);
        // each topic's rules counted from the answer's own rows, independently of CheckFirst
        var items = node["view"]!["items"]!.AsArray().Select(i => i!.AsObject()).ToList();
        foreach (var t in card.Applying)
        {
            var live = items.Where(i => (string?)i["check_set"] == t.Set.Key && (string)i["status"]! != "not_applicable").ToList();
            Assert.Equal(live.Select(i => (string?)i["rule"] ?? (string)i["id"]!).Distinct().Count(), t.Rules);
            Assert.Equal(live.Count(i => (string)i["status"]! == "does_not_comply"), t.Fails);
        }
        // design development ticks its own five topics
        Assert.Equal(["exit_separation_and_corridors", "accessible_exits", "stairs_ramps_and_doors", "rated_walls_and_shafts", "escape_windows"],
                     card.Applying.Where(t => t.On).Select(t => t.Set.Key));
        Assert.StartsWith("BCNYS 1031", card.Applying.Single(t => t.Set.Key == "escape_windows").Reason, StringComparison.Ordinal);
    }
}
