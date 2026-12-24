using System.Text.Json;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Linear GOD-160 (batch task T10, "Setup asks each thing once and counts honestly"): step 4 (More facts) never
/// asks again what the code books step asks (R101.2's "Designed to the Building Code", a fact deciding the code folded
/// under the topics that are off), and every count of the step (its summary row and dot, each topic's fold, the folded
/// facts' heading) is made from the one list it draws (<see cref="MoreFacts.Asked"/>): the same number everywhere for
/// the same screen. Expected words typed from the task, never from the code under test.</summary>
public sealed class StepFourCountsTests
{
    private const string RC = "new_york/new_york_state_residential";
    private const string BC = "new_york/new_york_state_building";

    private static readonly CodeInForce[] Codes =
    [
        new("City of Ithaca Code, Chapter 325 Zoning", "City of Ithaca", null, "Every lot", "checks_part", "Zoning", null) { Key = "zoning" },
        new("2025 Residential Code of New York State (RCNYS)", "New York State", "19 NYCRR Part 1220", "Houses", "checks_part", "Egress", null)
            { Key = RC, Scope = "residential_code", Edition = "2025" },
        new("2025 Building Code of New York State (BCNYS)", "New York State", "19 NYCRR Part 1221", "Every other building", "checks_part", "Egress", null)
            { Key = BC, Scope = "building_code", Edition = "2025" },
    ];

    private static readonly PlaceOptions Listed = new(
        ["R-1b", "R-3a"],
        [("one_family_detached", "One-family dwelling, detached"), ("two_family", "Two-family dwelling"), ("multiple_family", "Multiple family dwelling")],
        new Dictionary<string, IReadOnlyList<UseChoice>>())
    {
        BuildingCodeUses = ["multiple_family"], Codes = Codes, Place = PlaceInfo.Ithaca,
    };

    private static RevitModel Model(Dictionary<Guid, MarkValue>? project = null) =>
        new() { Document = "x.rvt", Marked = [], ProjectMarks = TestPlaces.Placed(project), ProjectAddress = TestPlaces.IthacaAddress };

    private static int Total(string line) => int.Parse(line.Split(' ')[2], System.Globalization.CultureInfo.InvariantCulture);

    private static int AnsweredOf(string line) => int.Parse(line.Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>T10 (a): R101.2's "Designed to the Building Code anyway?" is the code books step's own choice (the Building
    /// Code row's tick), never asked again on step 4 while the books are listed. While there is no list (awaited, a list
    /// the worker couldn't make, or an options call that failed or timed out, which leaves no list and no problem said:
    /// review of #611, finding 2) the code books step asks nothing, so step 4 is its one place, as for every other fact
    /// deciding the code: asked once in every state, never on neither step. A saved Yes is never cleared: the code that
    /// governs still reads it.</summary>
    [Fact]
    public void Designed_to_the_Building_Code_is_asked_once_and_never_on_neither_step()
    {
        var saved = Model(new() { [Marks.Use.Guid] = new(true, Text: "one_family_detached"), [Marks.FollowsBuildingCode.Guid] = new(true, 1) });
        var blank = Model(new() { [Marks.Use.Guid] = new(true, Text: "one_family_detached") });
        foreach (var model in new[] { saved, blank })
        {
            // listed: the code books step asks it (the Building Code row), step 4 doesn't
            var listed = SetupScreen.Build(model, [], Listed);
            var four = MoreFacts.Asked(listed, null);
            Assert.Contains(Marks.FollowsBuildingCode, CodeBookRows.AskedUnderBooks(listed, null));
            Assert.DoesNotContain(Marks.FollowsBuildingCode, four.Fields.Select(f => f.Mark));
            Assert.DoesNotContain(Marks.FollowsBuildingCode, MoreFacts.Items(listed, new SetupDraft()).Select(i => i.Field.Mark));
            Assert.DoesNotContain(FactTopics.Group(four.Facts).SelectMany(t => t.Facts), f => f.Title.Contains("Building Code", StringComparison.Ordinal));
            // no list: the code books step asks nothing, so step 4 asks it, whether a problem is said or not (the options
            // call failed or timed out: SetupFlow only logs it; no options at all; a worker that sends no list)
            foreach (var (what, screen) in new[]
            {
                ("awaited or the call failed", SetupScreen.Build(model, [], Listed with { Codes = null })),
                ("no options", SetupScreen.Build(model, [], null)),
                ("the list couldn't be made", SetupScreen.Build(model, [], Listed with { Codes = null, CodesProblem = "the list failed" })),
            })
            {
                Assert.Empty(CodeBookRows.AskedUnderBooks(screen, null));
                Assert.True(MoreFacts.Asked(screen, null).Fields.Any(f => f.Mark == Marks.FollowsBuildingCode), $"{what}: asked on step 4, its one place");
            }
        }
        // never cleared: the saved Yes still decides the code (the Building Code, by the architect's own choice)
        var held = SetupScreen.Build(saved, [], Listed);
        Assert.Equal("Yes", held.Fields.Single(f => f.Mark == Marks.FollowsBuildingCode).CurrentChoice?.Value
                            ?? held.Fields.Single(f => f.Mark == Marks.FollowsBuildingCode).Current);
        Assert.Contains("Building Code of New York State", held.Governing?.Code?.Title ?? "", StringComparison.Ordinal);
        Assert.StartsWith("You chose to design it to the Building Code", held.Governing!.Why, StringComparison.Ordinal);
    }

    /// <summary>Review of #611, finding 1: step 4 leaves out only what the code books step draws. An apartment's use alone
    /// decides its code, so the code books step draws no deciding fact; Care facility, which the checker still reads for
    /// R-2 (BCNYS 308.5's flags), was left out of step 4 as a fact deciding the code, so it was asked on neither step,
    /// with its topic on or off. Now step 4 asks it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_apartments_care_facility_is_asked_on_step_four_with_its_topic_on_or_off(bool off)
    {
        var model = Model(new() { [Marks.Use.Guid] = new(true, Text: "multiple_family") });
        var topics = off ? new HashSet<string>(StringComparer.Ordinal) { "care_facility" } : null;
        var screen = SetupScreen.Build(model, [], Listed, offTopic: topics);
        Assert.NotNull(screen.Codes);
        Assert.Equal(off, SetupSteps.OffTopicFields(screen).Any(f => f.Mark == Marks.CareFacility));
        Assert.DoesNotContain(Marks.CareFacility, CodeBookRows.AskedDeciding(screen, new SetupDraft()).Select(f => f.Mark));
        var four = MoreFacts.Asked(screen, null);
        Assert.Contains(Marks.CareFacility, (off ? four.OffTopic : four.Facts.Select(i => i.Field)).Select(f => f.Mark));
        Assert.Equal(four.Total, Total(SetupSummary.MoreLine(screen, null)));
        // asked on step 4 with a count, it is named there like any fact (review round of the fix: a line settling the same
        // rules couldn't name it); folded under the topics turned off, it draws no count, so it isn't
        Assert.Equal(!off, BuildingChecklist.StepTitle(screen, "care_facility") is not null);
    }

    /// <summary>Review of #611, finding 1, the general rule: on every screen a project meets (uses the code books step asks
    /// deciding facts for and uses it asks none for; the books listed, awaited, failed, or an edition Gordium doesn't check;
    /// topics on and off; facts blank, typed on step 4, typed as a conflict, and saved) each optional fact is asked exactly
    /// once: on step 4 or under the code books, never both, never neither. R101.2's choice is the Building Code row's own
    /// once the books are listed. A fact typed on step 4 stays there while typed and nothing else changes.</summary>
    [Fact]
    public void Every_optional_fact_is_asked_exactly_once_on_every_screen()
    {
        var states = new (string What, PlaceOptions? Options, EditionChoice? Edition)[]
        {
            ("listed", Listed, null), ("awaited", Listed with { Codes = null }, null),
            ("failed", Listed with { Codes = null, CodesProblem = "the list failed" }, null), ("no options", null, null),
            ("earlier edition", Listed, EditionChoice.Read("earlier:2020")),
        };
        var deciding = new[] { Marks.DwellingUnits, Marks.SeparateMeansOfEgress, Marks.TownhouseUnits, Marks.CareFacility, Marks.BedAndBreakfast };
        var drafts = new (string What, Func<SetupDraft> Make, Dictionary<Guid, MarkValue> Saved)[]
        {
            ("blank", () => new SetupDraft(), new()),
            ("typed", () => { var d = new SetupDraft(); d.Choose(Marks.BedAndBreakfast, "No"); d.Choose(Marks.CareFacility, "No"); d.Choose(Marks.SeparateMeansOfEgress, "Yes"); return d; }, new()),
            ("saved", () => new SetupDraft(), new() { [Marks.BedAndBreakfast.Guid] = new(true, 0), [Marks.TownhouseUnits.Guid] = new(true, 0) }),
        };
        var checkedCount = 0;
        foreach (var use in new[] { "one_family_detached", "two_family", "multiple_family" })
            foreach (var (what, options, edition) in states)
                foreach (var (how, make, saved) in drafts)
                    foreach (var off in new[] { null, new HashSet<string>(StringComparer.Ordinal) { "care_facility", "bed_and_breakfast" } })
                    {
                        var marks = new Dictionary<Guid, MarkValue>(saved) { [Marks.Use.Guid] = new(true, Text: use) };
                        var draft = make();
                        var screen = SetupScreen.Build(Model(marks), [], options, draft, offTopic: off, edition: edition);
                        var four = MoreFacts.Asked(screen, draft).Fields.Select(f => f.Mark).ToList();
                        var books = CodeBookRows.AskedDeciding(screen, draft).Select(f => f.Mark).ToList();
                        var at = $"{use}, {what}, {how}, topics {(off is null ? "on" : "off")}";
                        Assert.True(four.Count == four.Distinct().Count(), $"{at}: step 4 asks a fact twice");
                        Assert.Empty(four.Intersect(books));
                        foreach (var f in SetupSteps.MoreFields(screen).Concat(SetupSteps.OffTopicFields(screen))
                                                   .Where(f => !screen.Steps.Any(s => s.Field?.Mark == f.Mark)))
                        {
                            // R101.2's choice: the Building Code row's tick once the books are listed (drawn there where the
                            // use lets it be chosen; moot where the use alone decides)
                            if (f.Mark == Marks.FollowsBuildingCode && screen.Codes is not null)
                                continue;
                            // a fact the project's work leaves out while it holds nothing (the alteration level with no
                            // work area method: ExistingWorkFacts.Hidden, GOD-81): asked on neither step, nothing lost
                            if (ExistingWorkFacts.Hidden(f, screen, draft))
                            {
                                Assert.False(four.Contains(f.Mark) || books.Contains(f.Mark), $"{at}: {f.Mark.Name} hidden, yet asked");
                                continue;
                            }
                            Assert.True(four.Contains(f.Mark) || books.Contains(f.Mark), $"{at}: {f.Mark.Name} asked on neither step");
                            checkedCount += deciding.Contains(f.Mark) ? 1 : 0;
                        }
                        // typed on step 4 for a use where it doesn't decide the code: still on step 4, never moved while typed
                        if (how == "typed" && use == "one_family_detached" && screen.Codes is not null && !screen.Edition.Blocked)
                        {
                            Assert.Contains(Marks.BedAndBreakfast, four.Concat(SetupSteps.OffTopicFields(screen).Select(x => x.Mark)));
                            Assert.DoesNotContain(Marks.BedAndBreakfast, books);
                        }
                    }
        Assert.True(checkedCount > 100, $"only {checkedCount} deciding facts met");
    }

    /// <summary>T10 (a), the other repeat: a fact deciding the code that only topics turned off use was folded on step 4
    /// under "N more for topics that are off" (and counted in the summary row) while the code books step asked it too.
    /// Asked once: under the code books.</summary>
    [Fact]
    public void A_deciding_fact_folded_under_the_topics_that_are_off_is_asked_only_under_the_code_books()
    {
        var model = Model(new() { [Marks.Use.Guid] = new(true, Text: "two_family") });
        var draft = new SetupDraft();
        draft.Choose(Marks.SeparateMeansOfEgress, "Yes");
        var off = new HashSet<string>(StringComparer.Ordinal) { "separate_means_of_egress" };
        var screen = SetupScreen.Build(model, [], Listed, draft, offTopic: off);
        Assert.Contains(Marks.SeparateMeansOfEgress, SetupSteps.OffTopicFields(screen).Select(f => f.Mark));     // folded by the topics
        Assert.Contains(Marks.SeparateMeansOfEgress, CodeBookRows.AskedDeciding(screen, draft).Select(f => f.Mark));   // asked under the books
        var four = MoreFacts.Asked(screen, draft);
        Assert.DoesNotContain(Marks.SeparateMeansOfEgress, four.Fields.Select(f => f.Mark));
        Assert.Empty(four.Fields.Select(f => f.Mark).Intersect(CodeBookRows.AskedDeciding(screen, draft).Select(f => f.Mark)));
        Assert.Equal(four.Total, Total(SetupSummary.MoreLine(screen, draft)));
    }

    /// <summary>T10 (b): one total for step 4 (it read 41, 71 or 94 for the same project): the summary row's count, the
    /// sum of the topics' folds (each fact in exactly one, the building checklist one of them), plus the folded facts'
    /// heading, are one number; its answered count is what the toggles and menus show. On every screen a project meets:
    /// no check yet, after the four-unit apartment's real check, with topics turned off, and with the list of books
    /// failed.</summary>
    [Fact]
    public void Every_count_of_step_four_is_the_same_number_for_the_same_screen()
    {
        var raw = JsonDocument.Parse(File.ReadAllText(Path.Combine(UxAnswers.Here, "answers", "four_unit_apartment_check_answer.json")))
                              .RootElement.GetProperty("result").Clone();
        var settles = SetupSettles.Read(raw);
        var rules = SetupSettles.ReadRules(raw);
        var apartment = Model(new() { [Marks.Use.Guid] = new(true, Text: "multiple_family"), [Marks.CornerLot.Guid] = new(true, 0) });
        var corner = new SetupDraft();
        corner.Choose(Marks.Mezzanines, "No");
        var screens = new (string What, SetupScreen Screen, SetupDraft? Draft)[]
        {
            ("no check", SetupScreen.Build(apartment, [], Listed), null),
            ("no check, one chosen", SetupScreen.Build(apartment, [], Listed, corner), corner),
            ("checked", SetupScreen.Build(apartment, [], Listed, settles: settles, settleRules: rules), null),
            ("checked, topics off", SetupScreen.Build(apartment, [], Listed, settles: settles, settleRules: rules,
                                                      offTopic: new HashSet<string>(StringComparer.Ordinal) { "mezzanines", "building_has_atrium" }), null),
            ("list failed", SetupScreen.Build(apartment, [], Listed with { Codes = null, CodesProblem = "the list failed" }, settles: settles, settleRules: rules), null),
        };
        foreach (var (what, screen, draft) in screens)
        {
            var four = MoreFacts.Asked(screen, draft);
            var d = draft ?? new SetupDraft();
            // each field once, in one of the three
            Assert.Equal(four.Total, four.Fields.Select(f => f.Mark.Guid).Distinct().Count());
            // the folds as MoreFactsStep draws them: each topic's facts, the checklist's own topic, the off-topic fold
            var topics = FactTopics.Group(four.Facts);
            var drawn = topics.Sum(t => t.Facts.Count) + four.Checklist.Count + four.OffTopic.Count;
            var answeredDrawn = topics.Sum(t => t.Facts.Count(f => FactTopics.Answered(f.Field, d)))
                                + four.Checklist.Count(i => FactTopics.Answered(i.Field, d)) + four.OffTopic.Count(f => FactTopics.Answered(f, d));
            var line = SetupSummary.MoreLine(screen, draft);
            Assert.True(Total(line) == drawn, $"{what}: the summary row says {line}, the step draws {drawn}");
            Assert.True(AnsweredOf(line) == answeredDrawn, $"{what}: the summary row says {line}, the step shows {answeredDrawn} answered");
            Assert.Equal(four.Total, Total(line));
            Assert.Equal(four.Answered(draft), AnsweredOf(line));
            Assert.Equal(four.Answered(draft) == four.Total, SetupSummary.MoreDone(screen, draft));
            // the facts the step asks are those MoreFacts.Items ranks, and the checklist's card lines
            Assert.Equal(MoreFacts.Items(screen, d).Select(i => i.Field.Mark), four.Facts.Select(i => i.Field.Mark));
            Assert.Equal(BuildingChecklist.Items(screen).Select(i => i.Mark), four.Checklist.Select(i => i.Mark));
        }
        // the topics turned off fold some facts: counted once, under their own heading, in the same total
        var offScreen = screens[3].Screen;
        Assert.NotEmpty(MoreFacts.Asked(offScreen, null).OffTopic);
        Assert.Equal(Total(SetupSummary.MoreLine(screens[2].Screen, null)), Total(SetupSummary.MoreLine(offScreen, null)));
    }

    /// <summary>The step draws its facts, its checklist and its folded facts from the one list (MoreFacts.Asked), and its
    /// summary row reads the same: none counts on its own.</summary>
    [Fact]
    public void The_step_draws_from_the_one_list_its_counts_read()
    {
        var step = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "MoreFactsStep.cs"));
        Assert.Contains("MoreFacts.Asked(_screen, _draft)", step, StringComparison.Ordinal);
        Assert.DoesNotContain("SetupSteps.OffTopicFields(", step, StringComparison.Ordinal);
        Assert.DoesNotContain("BuildingChecklist.Items(_screen)", step, StringComparison.Ordinal);
        Assert.DoesNotContain("MoreFacts.Items(_screen", step, StringComparison.Ordinal);
    }
}

/// <summary>Linear GOD-160 (T10, "say when two facts settle the same rules"): two step 4 lines each saying "settles 62
/// rules" were one set of 62, read as 124. The checker names the facts settling exactly the same rules alone
/// (<c>setup_fact_rules_same</c>), and each such line says "the same 62 rules as …", never a count that looks added.</summary>
public sealed class SameRulesTests
{
    private static JsonElement Of(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static RevitModel Model() =>
        new() { Document = "x.rvt", Marked = [], ProjectMarks = TestPlaces.Placed(null), ProjectAddress = TestPlaces.IthacaAddress };

    private const string Answer =
        "{\"setup_fact_rules\": {\"special_height_area_provisions\": 62, \"unwalled_covered_areas\": 62, \"construction_type\": 70, " +
        "\"fire_rated_glazing\": 29, \"special_rooms_or_uses\": 29, \"elevators\": 9, \"shafts_or_floor_openings\": 0}, " +
        "\"setup_fact_rules_with\": {\"elevators\": {\"rules\": 13, \"with\": [\"shafts_or_floor_openings\"]}, " +
        "\"shafts_or_floor_openings\": {\"rules\": 13, \"with\": [\"elevators\"]}}, \"setup_fact_whole\": [], " +
        "\"setup_fact_rules_same\": {\"special_height_area_provisions\": [\"unwalled_covered_areas\"], " +
        "\"unwalled_covered_areas\": [\"special_height_area_provisions\"], \"fire_rated_glazing\": [\"special_rooms_or_uses\"], " +
        "\"special_rooms_or_uses\": [\"fire_rated_glazing\"]}}";

    [Fact]
    public void The_answer_names_the_facts_settling_the_same_rules()
    {
        var read = SetupSettles.ReadRules(Of(Answer))!;
        Assert.Equal(["unwalled_covered_areas"], read.Same["special_height_area_provisions"]);
        Assert.False(read.Same.ContainsKey("construction_type"));
        // an older worker says none: none named, the counts still read
        Assert.Empty(SetupSettles.ReadRules(Of("{\"setup_fact_rules\": {\"elevators\": 9}}"))!.Same);
        Assert.Empty(SetupSettles.ReadRules(Of("{\"setup_fact_rules\": {\"elevators\": 9}, \"setup_fact_rules_same\": null}"))!.Same);
        // one not read: nothing read (never a guess), as the other parts
        Assert.Null(SetupSettles.ReadRules(Of("{\"setup_fact_rules\": {}, \"setup_fact_rules_same\": [\"elevators\"]}")));
        Assert.Null(SetupSettles.ReadRules(Of("{\"setup_fact_rules\": {}, \"setup_fact_rules_same\": {\"elevators\": [3]}}")));
    }

    [Fact]
    public void A_line_never_names_a_fact_step_four_doesnt_ask()
    {
        // review round 1: the occupancy groups (a step's own fact) settle the same rules as the glazing line; the glazing
        // line names no fact off step 4, so it reads as a count of its own
        var answer = Answer.Replace("\"fire_rated_glazing\": [\"special_rooms_or_uses\"]", "\"fire_rated_glazing\": [\"occupancy_groups\"]",
                                    StringComparison.Ordinal);
        var rules = SetupSettles.ReadRules(Of(answer))!;
        var screen = SetupScreen.Build(Model(), [], null, null, settleRules: rules);
        Assert.Null(BuildingChecklist.StepTitle(screen, "occupancy_groups"));
        Assert.Null(rules.SameAs("fire_rated_glazing", f => BuildingChecklist.StepTitle(screen, f)));
    }

    [Fact]
    public void Two_lines_settling_the_same_rules_say_so_and_never_read_as_adding_up()
    {
        var rules = SetupSettles.ReadRules(Of(Answer))!;
        var screen = SetupScreen.Build(Model(), [], null, null, settleRules: rules);
        var facts = MoreFacts.Items(screen, new SetupDraft());
        var height = facts.Single(i => i.Field.Mark == Marks.SpecialHeightAreaProvisions);
        var covered = facts.Single(i => i.Field.Mark == Marks.UnwalledCoveredAreas);
        Assert.Equal($"settles the same 62 rules as {covered.Title}", MoreFacts.RulesWords(height));
        Assert.Equal($"settles the same 62 rules as {height.Title}", MoreFacts.RulesWords(covered));
        // a count of its own, the same size as no other's rules: said as before
        Assert.Equal("settles 70 rules", MoreFacts.RulesWords(facts.Single(i => i.Field.Mark == Marks.ConstructionType)));
        // the checklist's lines too, by their titles on the card
        var lines = BuildingChecklist.Items(screen);
        Assert.Equal("the same 29 rules as Special rooms or uses", BuildingChecklist.RulesWords(lines.Single(i => i.Mark == Marks.FireRatedGlazing)));
        Assert.Equal("the same 29 rules as Fire-rated glazing", BuildingChecklist.RulesWords(lines.Single(i => i.Mark == Marks.SpecialRoomsOrUses)));
        Assert.Equal("9 rules; 13 more with Shafts or floor openings", BuildingChecklist.RulesWords(lines.Single(i => i.Mark == Marks.ElevatorsOrLifts)));
        // with no count held, nothing named
        var none = SetupScreen.Build(Model(), [], null);
        Assert.All(MoreFacts.Items(none, new SetupDraft()), i => Assert.Null(i.SameAs));
    }

    /// <summary>On the four-unit apartment's real answer: every pair the checker names says "the same" on both lines,
    /// and two lines saying the same count of rules alone, without saying "the same", are ones the checker says settle
    /// different rules (named by neither) where it says which share; with an older answer, nothing is named.</summary>
    [Fact]
    public void On_the_real_answer_every_shared_set_is_said_the_same()
    {
        var raw = JsonDocument.Parse(File.ReadAllText(Path.Combine(UxAnswers.Here, "answers", "four_unit_apartment_check_answer.json")))
                              .RootElement.GetProperty("result").Clone();
        var rules = SetupSettles.ReadRules(raw)!;
        var screen = SetupScreen.Build(Model(), [], null, null, settles: SetupSettles.Read(raw), settleRules: rules);
        var four = MoreFacts.Asked(screen, null);
        var said = four.Facts.Select(i => (Fact: i.Field.Mark.Feeds["building.".Length..], Words: MoreFacts.RulesWords(i)))
                       .Concat(four.Checklist.Select(i => (Fact: i.Mark.Feeds["building.".Length..], Words: BuildingChecklist.RulesWords(i))))
                       .Where(x => x.Words is not null).ToDictionary(x => x.Fact, x => x.Words!);
        foreach (var (fact, others) in rules.Same)
            if (said.TryGetValue(fact, out var words) && others.Any(said.ContainsKey))
                Assert.Contains("the same ", words, StringComparison.Ordinal);
        // the checker of this branch names the apartment's shared set (Special height and area provisions and Covered
        // areas without walls: one set of 62), so the test is never empty where the answer says one
        if (rules.Same.Count > 0)
            Assert.Contains(said.Values, w => w.Contains("the same ", StringComparison.Ordinal));
        Console.WriteLine(string.Join(" | ", said.Where(x => x.Value.Contains("the same", StringComparison.Ordinal)).Select(x => $"{x.Key}: {x.Value}")));
    }
}
