using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Questions only for the topics turned on (docs/decisions/2026-12-04_check_first_topics.md, PR 2): the Setup
/// form's optional facts and the questions card ask what can settle a result of a topic that is on, and always the
/// required and core facts; the rest are folded under "N more for topics that are off", never dropped, and a fact left
/// blank keeps its results in review (nothing here touches a verdict). Pinned on small answers counted by hand, and on
/// the four-unit apartment's real answer against its own rows.</summary>
public sealed class QuestionsForTopicsTests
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

    private static CheckSetCatalog Cat() => CheckSetCatalog.Of(Answer().Raw)!;

    private static JsonObject In(string? set, JsonObject item, params (string Field, string? DependsOn)[] asks)
    {
        if (set is not null)
            item["check_set"] = set;
        if (asks.Length > 0)
            item["asks"] = new JsonArray(asks.Select(a =>
            {
                var ask = new JsonObject
                {
                    ["kind"] = "mark", ["key"] = "field:" + a.Field, ["headline"] = "Say " + a.Field, ["why"] = "w",
                    ["elements"] = new JsonArray(), ["field"] = a.Field,
                };
                if (a.DependsOn is { } parent)
                    ask["depends_on"] = new JsonObject { ["field"] = parent, ["moot_if"] = new JsonArray("No") };
                return (JsonNode)ask;
            }).ToArray());
        return item;
    }

    /// <summary>Counted by hand: z1 (zoning) asks the corner lot; t1 (travel distance) asks mezzanines; s1 (stairs) asks
    /// exterior exit stairways; e1 (escape windows) asks the occupancy groups (a core fact); i1 (finishes) asks the
    /// special interior finishes; i2 (finishes) asks the R-2 sleeping units, a follow-up of the mezzanines question
    /// (a made pair: only the shape matters); g1, of no set, asks the standpipe system; s2 (stairs) fails.</summary>
    private static CheckResult Answer() => Parse(
        In("zoning", UxAnswers.Item("z1", "needs_review"), ("facts.corner_lot", null)),
        In("travel_distance", UxAnswers.Item("t1", "needs_review"), ("building.mezzanines", null)),
        In("stairs_ramps_and_doors", UxAnswers.Item("s1", "needs_review"), ("building.exterior_exit_stairways", null)),
        In("escape_windows", UxAnswers.Item("e1", "needs_review"), ("building.occupancy_groups", null)),
        In("interior_finishes", UxAnswers.Item("i1", "needs_review"), ("building.special_interior_finishes", null)),
        In("interior_finishes", UxAnswers.Item("i2", "needs_review"), ("building.r2_sleeping_units", "building.mezzanines")),
        In(null, UxAnswers.Item("g1", "needs_review"), ("building.standpipe_system", null)),
        In("stairs_ramps_and_doors", UxAnswers.Item("s2", "does_not_comply")));

    private static CheckResult Parse(params JsonObject[] items)
    {
        var groups = items.GroupBy(i => (string)i["status"]! switch { "does_not_comply" => "fails", "complies" or "not_applicable" => "complies", _ => "review" })
                          .Select(g => UxAnswers.Group(g.Key, [.. g.Select(i => (string)i["id"]!)])).ToArray();
        return UxAnswers.Parse(new JsonObject
        {
            ["view"] = new JsonObject
            {
                ["items"] = new JsonArray(items.Select(i => (JsonNode)i).ToArray()), ["summary"] = "s",
                ["state"] = items.Any(i => (string)i["status"]! == "does_not_comply") ? "does_not_comply" : "needs_review",
                ["groups"] = new JsonArray(groups.Select(g => (JsonNode)g).ToArray()), ["check_sets"] = Catalog(),
            },
            ["report_error"] = null,
        });
    }

    private static IReadOnlyList<string> Fields(FixGroup? g) => g is null ? [] : [.. g.Cards.Select(c => c.Field!)];

    // ---- the questions card ------------------------------------------------------------------------------------------

    [Fact]
    public void Design_development_asks_its_topics_questions_and_the_core_and_folds_the_rest()
    {
        var m = ResultViews.Build(Answer(), CheckSetChoice.All.Pick("design_development"));
        var asked = Assert.Single(m.Fix, g => g.Kind == FixKind.Answer);
        // stairs (on), the occupancy groups (a core fact, asked whatever is on), the standpipe (a result of no set is
        // always listed)
        Assert.Equal(["building.exterior_exit_stairways", "building.occupancy_groups", "building.standpipe_system"], Fields(asked).Order());
        // the core fact asked though its only result is in a topic off (review round 2: e1's escape windows is on in
        // design development, so the line above held without the core-fact rule)
        var offOnly = Parse(In("interior_finishes", UxAnswers.Item("o1", "needs_review"), ("building.occupancy_groups", null)),
                            In("stairs_ramps_and_doors", UxAnswers.Item("s9", "complies")));
        var core = ResultViews.Build(offOnly, CheckSetChoice.All.Pick("design_development"));
        Assert.Equal(["building.occupancy_groups"], Fields(core.Fix.SingleOrDefault(g => g.Kind == FixKind.Answer)));
        Assert.Empty(Fields(core.OffAnswers));
        // folded, never dropped: zoning's corner lot, travel distance's mezzanines, finishes' two
        Assert.Equal(["building.mezzanines", "building.r2_sleeping_units", "building.special_interior_finishes", "facts.corner_lot"],
                     Fields(m.OffAnswers).Order());
        Assert.Equal("Answer 3 questions about the project", asked.Title);
        // nothing here is a verdict: every row's status is the answer's
        Assert.Equal(Answer().Items.Select(i => (i.Id, i.Status)), ResultViews.Build(Answer()).Source!.Items.Select(i => (i.Id, i.Status)));
    }

    [Fact]
    public void A_follow_up_is_never_asked_without_the_question_it_hangs_on()
    {
        // finishes on, travel distance off: i2's follow-up is asked, so mezzanines (t1's, off) comes with it
        var m = ResultViews.Build(Answer(), CheckSetChoice.All.Pick("construction_documents"));
        var asked = Assert.Single(m.Fix, g => g.Kind == FixKind.Answer);
        Assert.Contains("building.r2_sleeping_units", Fields(asked));
        Assert.Contains("building.mezzanines", Fields(asked));
        Assert.DoesNotContain("building.mezzanines", Fields(m.OffAnswers));
    }

    [Fact]
    public void Every_topic_on_asks_every_question_as_before()
    {
        var before = ResultViews.Build(Answer());
        var all = ResultViews.Build(Answer(), CheckSetChoice.All.Pick(CheckSetCatalog.All));
        Assert.Null(all.OffAnswers);
        Assert.Equal(Fields(before.Fix.Single(g => g.Kind == FixKind.Answer)), Fields(all.Fix.Single(g => g.Kind == FixKind.Answer)));
        Assert.Equal(7, Fields(all.Fix.Single(g => g.Kind == FixKind.Answer)).Count);
        Assert.Equal(before.Headline, all.Headline);
    }

    [Fact]
    public void Every_question_off_keeps_the_card_named_for_them_and_never_says_only_questions_are_listed()
    {
        var off = Parse(In("interior_finishes", UxAnswers.Item("i1", "needs_review"), ("building.special_interior_finishes", null)),
                        In("zoning", UxAnswers.Item("z2", "complies")));
        var m = ResultViews.Build(off, CheckSetChoice.All.Pick("schematic_design"));
        var group = Assert.Single(m.Fix, g => g.Kind == FixKind.Answer);
        Assert.Empty(group.Cards);
        Assert.Equal(ProjectQuestions.OnlyOffTitle, group.Title);
        Assert.Equal(["building.special_interior_finishes"], Fields(m.OffAnswers));
        Assert.DoesNotContain(ResultViews.OnlyQuestions, m.Headline, StringComparison.Ordinal);
        Assert.DoesNotContain(ResultViews.AllComply, m.Headline, StringComparison.Ordinal);       // never complies with a topic off
    }

    [Fact]
    public void The_list_folds_them_under_one_line_and_Save_writes_an_answer_to_one()
    {
        var m = ResultViews.Build(Answer(), CheckSetChoice.All.Pick("design_development"));
        var fields = SetupScreen.Build(new RevitModel { Document = "x.rvt", ProjectMarks = new Dictionary<Guid, MarkValue>() }, [], null).Fields;
        var key = ResultViewList.GroupKey(m.Fix.Single(g => g.Kind == FixKind.Answer));
        var closed = ResultViewList.Layout(m, [], ResultsViewKind.WhatToFix, new HashSet<string> { key }, null, null, false, fields);
        var line = Assert.Single(closed.OfType<OffQuestionsEntry>());
        // mezzanines, special interior finishes, the corner lot; R-2 sleeping units waits on mezzanines' answer
        Assert.Equal("3 more for topics that are off", line.Words);
        Assert.False(line.Open);
        Assert.Equal(3, closed.OfType<QuestionEntry>().Count());
        var foot = Assert.Single(closed.OfType<AnswerFootEntry>());
        Assert.Equal(6, foot.Questions.Count);                 // an answer chosen for a topic that is off is saved too
        var opened = ResultViewList.Layout(m, [], ResultsViewKind.WhatToFix, new HashSet<string> { key, ResultViewList.OffQuestionsKey },
                                           null, null, false, fields);
        Assert.Equal(6, opened.OfType<QuestionEntry>().Count());
        Assert.Equal("3 more for topics that are off, folded. " + ProjectQuestions.OffBlank, ResultViewList.Spoken(line));
        Assert.Equal(ResultViewList.OffQuestionsKey, ResultViewList.KeyToggles(line, "Enter"));
        Assert.True(ResultList.Stops(line));                   // the keyboard reaches the fold (review of PR 3, round 1)
        // a result's own questions opened from its detail: the fold too, when its question is off
        Assert.Contains(ResultViewList.OffQuestionsKey, ResultViewList.AnswerKeys(m, "t1", fields));
        Assert.DoesNotContain(ResultViewList.OffQuestionsKey, ResultViewList.AnswerKeys(m, "s1", fields));
    }

    [Fact]
    public void A_folded_follow_up_waits_on_its_asked_question_and_goes_when_it_is_moot()
    {
        // review round 1: f1 (stairs, on) asks mezzanines; f2 (finishes, off) asks R-2 sleeping units, a follow-up of
        // mezzanines that is moot on No. Folded, it waits for the mezzanines answer as it would in one card
        var r = Parse(In("stairs_ramps_and_doors", UxAnswers.Item("f1", "needs_review"), ("building.mezzanines", null)),
                      In("interior_finishes", UxAnswers.Item("f2", "needs_review"), ("building.r2_sleeping_units", "building.mezzanines")));
        var m = ResultViews.Build(r, CheckSetChoice.All.Pick("design_development"));
        var asked = m.Fix.Single(g => g.Kind == FixKind.Answer);
        Assert.Equal(["building.r2_sleeping_units"], Fields(m.OffAnswers));
        var fields = SetupScreen.Build(new RevitModel { Document = "x.rvt", ProjectMarks = new Dictionary<Guid, MarkValue>() }, [], null).Fields;
        Assert.Empty(ProjectQuestions.Folded(asked, m.OffAnswers!, fields));                   // held: mezzanines not answered
        var no = new SetupDraft();
        no.Choose(Marks.Mezzanines, "No");
        Assert.Empty(ProjectQuestions.Folded(asked, m.OffAnswers!, fields, no));               // moot
        var yes = new SetupDraft();
        yes.Choose(Marks.Mezzanines, "Yes");
        Assert.Single(ProjectQuestions.Folded(asked, m.OffAnswers!, fields, yes));
    }

    [Fact]
    public void A_folded_follow_up_held_on_an_asked_question_leads_to_that_question()
    {
        // review round 2: f2's only question, folded, waits on mezzanines (asked): Answer opens the card at mezzanines
        var r = Parse(In("stairs_ramps_and_doors", UxAnswers.Item("f1", "needs_review"), ("building.mezzanines", null)),
                      In("interior_finishes", UxAnswers.Item("f2", "needs_review"), ("building.r2_sleeping_units", "building.mezzanines")));
        var m = ResultViews.Build(r, CheckSetChoice.All.Pick("design_development"));
        var fields = SetupScreen.Build(new RevitModel { Document = "x.rvt", ProjectMarks = new Dictionary<Guid, MarkValue>() }, [], null).Fields;
        Assert.Equal([ResultViewList.GroupKey(m.Fix.Single(g => g.Kind == FixKind.Answer))], ResultViewList.AnswerKeys(m, "f2", fields));
        // once mezzanines is Yes, the follow-up shows in the fold: the fold opens too
        var yes = new SetupDraft();
        yes.Choose(Marks.Mezzanines, "Yes");
        Assert.Contains(ResultViewList.OffQuestionsKey, ResultViewList.AnswerKeys(m, "f2", fields, yes));
        // without the fields, a fold that would show no question isn't drawn ("0 more")
        var noFields = ResultViewList.Layout(m, [], ResultsViewKind.WhatToFix,
                                             new HashSet<string> { ResultViewList.GroupKey(m.Fix.Single(g => g.Kind == FixKind.Answer)) }, null, null, false);
        Assert.DoesNotContain(noFields, e => e is OffQuestionsEntry);
    }

    [Fact]
    public void A_card_of_only_folded_questions_is_never_the_first_step_opened()
    {
        // review round 1: no fail, every question off, a mark to set on a topic that is on: the mark's group opens first
        var r = Parse(In("interior_finishes", UxAnswers.Item("i1", "needs_review"), ("building.special_interior_finishes", null)),
                      In("zoning", UxAnswers.Item("z1", "needs_review"), ("rooms[].use", null)));
        var m = ResultViews.Build(r, CheckSetChoice.All.Pick("schematic_design"));
        var empty = m.Fix.Single(g => g.Kind == FixKind.Answer);
        Assert.Empty(empty.Cards);
        var opened = ResultViewList.OpenAtFirst(m).ToList();
        Assert.DoesNotContain(ResultViewList.GroupKey(empty), opened);
        Assert.Contains(ResultViewList.GroupKey(m.Fix.Single(g => g.Kind == FixKind.Mark)), opened);
    }

    // ---- the Setup form ------------------------------------------------------------------------------------------------

    private static readonly IReadOnlyDictionary<string, IReadOnlySet<string>> Sets = new Dictionary<string, IReadOnlySet<string>>
    {
        ["mezzanines"] = new HashSet<string> { "travel_distance" },
        ["exterior_exit_stairways"] = new HashSet<string> { "stairs_ramps_and_doors" },
        ["special_interior_finishes"] = new HashSet<string> { "interior_finishes", "zoning" },
        ["standpipe_system"] = new HashSet<string> { CheckSetCatalog.All },
        ["elevators"] = new HashSet<string> { "a_topic_gordium_doesnt_know" },
        ["occupancy_groups"] = new HashSet<string> { "zoning" },
    };

    [Fact]
    public void A_fact_is_off_only_when_every_one_of_its_topics_is_off()
    {
        var dd = CheckSetChoice.All.Pick("design_development");
        var off = SetupSettles.OffTopic(Sets, Cat(), dd);
        // mezzanines: travel distance only (off); finishes: interior finishes and zoning (both off); occupancy groups:
        // its topic is off, but the form never folds a core fact (below)
        Assert.Equal(["mezzanines", "occupancy_groups", "special_interior_finishes"], off.Order(StringComparer.Ordinal));
        // a topic on (stairs), "all" (the standpipe moves results of any topic), a topic Gordium doesn't know: asked
        Assert.DoesNotContain("exterior_exit_stairways", off);
        Assert.DoesNotContain("standpipe_system", off);
        Assert.DoesNotContain("elevators", off);
        // every topic on, or nothing known: nothing folded
        Assert.Empty(SetupSettles.OffTopic(Sets, Cat(), CheckSetChoice.All));
        Assert.Empty(SetupSettles.OffTopic(null, Cat(), dd));
        Assert.Empty(SetupSettles.OffTopic(Sets, null, dd));
        Assert.Empty(SetupSettles.OffTopic(Sets, Cat(), null));
        // one topic of the two on: asked
        Assert.DoesNotContain("special_interior_finishes", SetupSettles.OffTopic(Sets, Cat(), dd.Toggle("zoning", true, Cat())));
    }

    [Fact]
    public void The_form_folds_off_topic_facts_apart_never_a_required_core_or_stated_one()
    {
        var settles = new HashSet<string>(StringComparer.Ordinal) { "mezzanines", "exterior_exit_stairways", "special_interior_finishes" };
        var off = SetupSettles.OffTopic(Sets, Cat(), CheckSetChoice.All.Pick("design_development"));
        var screen = SetupScreen.Build(new RevitModel { Document = "x.rvt", ProjectMarks = new Dictionary<Guid, MarkValue>() }, [], null,
                                       settles: settles, offTopic: off);
        Assert.Equal([Marks.Mezzanines, Marks.SpecialInteriorFinishes], SetupSteps.OffTopicFields(screen).Select(f => f.Mark).OrderBy(m => m.Name));
        Assert.DoesNotContain(SetupSteps.MoreFields(screen), f => f.OffTopic);
        // a building checklist line is on the checklist's card (plan A1), never in More facts
        Assert.Contains(BuildingChecklist.Items(screen), i => i.Mark == Marks.ExteriorExitStairways);
        Assert.DoesNotContain(SetupSteps.MoreFields(screen), f => f.Mark == Marks.ExteriorExitStairways);
        // the core facts are never folded, whatever their topics
        Assert.All(SetupFacts.AlwaysAsked, m => Assert.False(screen.Fields.Single(f => f.Mark == m).OffTopic));
        // stated: never folded
        var stated = SetupScreen.Build(new RevitModel
        {
            Document = "x.rvt", ProjectMarks = new Dictionary<Guid, MarkValue> { [Marks.Mezzanines.Guid] = new(true, 0) },
        }, [], null, settles: settles, offTopic: off);
        Assert.False(stated.Fields.Single(f => f.Mark == Marks.Mezzanines).OffTopic);
        // chosen in the fold but not saved: it stays in the fold, with its choice, until the next check (review round 2:
        // a click made it jump to the closed More facts)
        var draft = new SetupDraft();
        draft.Choose(Marks.SpecialInteriorFinishes, "No");
        var chosen = SetupScreen.Build(new RevitModel { Document = "x.rvt", ProjectMarks = new Dictionary<Guid, MarkValue>() }, [], null,
                                       draft, settles: settles, offTopic: off);
        Assert.Contains(SetupSteps.OffTopicFields(chosen), f => f.Mark == Marks.SpecialInteriorFinishes);
        Assert.DoesNotContain(SetupSteps.MoreFields(chosen), f => f.Mark == Marks.SpecialInteriorFinishes);
        // a core fact chosen but not saved: what settles may change, so nothing is folded until the next check
        var core = new SetupDraft();
        core.Choose(Marks.SprinklerSystem, "NFPA 13R");
        Assert.Empty(SetupSteps.OffTopicFields(SetupScreen.Build(new RevitModel { Document = "x.rvt", ProjectMarks = new Dictionary<Guid, MarkValue>() },
                                                                 [], null, core, settles: settles, offTopic: off)));
    }

    [Fact]
    public void Each_facts_topics_are_read_whole_or_not_at_all()
    {
        static JsonElement Of(string json) => JsonDocument.Parse(json).RootElement;
        var got = SetupSettles.ReadSets(Of("{\"setup_fact_sets\": {\"mezzanines\": [\"travel_distance\"], \"standpipe_system\": [\"all\"]}}"))!;
        Assert.Equal(["travel_distance"], got["mezzanines"]);
        Assert.Equal(["all"], got["standpipe_system"]);
        foreach (var bad in new[] { "{}", "{\"setup_fact_sets\": null}", "{\"setup_fact_sets\": []}",
                                    "{\"setup_fact_sets\": {\"m\": \"zoning\"}}", "{\"setup_fact_sets\": {\"m\": [3]}}",
                                    "{\"setup_fact_sets\": {\"m\": []}}", "{\"setup_fact_sets\": {\"m\": [\"\"]}}" })
            Assert.Null(SetupSettles.ReadSets(Of(bad)));
    }

    // ---- the four-unit apartment's real answer ---------------------------------------------------------------------

    private static readonly string Apartment = Path.Combine(UxAnswers.Here, "answers", "four_unit_apartment_check_answer.json");

    [Fact]
    public void On_the_apartment_each_question_is_asked_or_folded_by_its_own_results_topics()
    {
        var node = JsonNode.Parse(File.ReadAllText(Apartment, Encoding.UTF8))!["result"]!.AsObject();
        var r = UxAnswers.Parse(node);
        var cat = CheckSetCatalog.Of(r.Raw)!;
        var dd = CheckSetChoice.All.Pick("design_development");
        var on = dd.On(cat).ToHashSet();
        var m = ResultViews.Build(r, dd);
        // each result's topic and status, from the answer's own JSON (not the pane's reading of it)
        var items = node["view"]!["items"]!.AsArray().Select(i => i!.AsObject())
                        .ToDictionary(i => (string)i["id"]!, i => ((string?)i["check_set"], (string)i["status"]!));
        bool Listed(string id) => items[id] is var (set, status) && (set is null || on.Contains(set) || status == "does_not_comply");
        var asked = m.Fix.Single(g => g.Kind == FixKind.Answer).Cards;
        Assert.NotNull(m.OffAnswers);
        // folded: none of its results listed, and not a fact always asked
        Assert.All(m.OffAnswers!.Cards, c => Assert.True(!c.Rows.Any(row => Listed(row.Id)) && !ProjectQuestions.AlwaysAsked(c.Field), c.Field));
        // asked: a result listed, a fact always asked, or a question an asked follow-up hangs on
        var parents = asked.Select(c => c.DependsOn?.Field).OfType<string>().ToHashSet();
        Assert.All(asked, c => Assert.True(c.Rows.Any(row => Listed(row.Id)) || ProjectQuestions.AlwaysAsked(c.Field) || parents.Contains(c.Field!), c.Field));
        // never dropped: every question of the whole check is asked or folded
        var whole = ResultViews.Build(r).Fix.Single(g => g.Kind == FixKind.Answer).Cards.Select(c => c.Key).Order().ToList();
        Assert.Equal(whole, asked.Concat(m.OffAnswers.Cards).Select(c => c.Key).Order().ToList());
        // the occupancy groups, a core fact, are asked with design development on
        Assert.Contains(asked, c => c.Field == "building.occupancy_groups");
    }
}
