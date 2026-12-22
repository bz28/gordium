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
    /// Code row's tick), never asked again on step 4: not while the books are listed, nor while they are still awaited
    /// (today's main asked it on step 4 then: "Designed to the Building Code anyway?" under Exits and egress). Only where
    /// the list couldn't be made, so the code books step asks nothing, is step 4 its one place. A saved Yes is never
    /// cleared: the code that governs still reads it.</summary>
    [Fact]
    public void Designed_to_the_Building_Code_is_asked_once_on_the_code_books_step()
    {
        var saved = Model(new() { [Marks.Use.Guid] = new(true, Text: "one_family_detached"), [Marks.FollowsBuildingCode.Guid] = new(true, 1) });
        var blank = Model(new() { [Marks.Use.Guid] = new(true, Text: "one_family_detached") });
        foreach (var (what, options) in new[] { ("listed", Listed), ("awaited", Listed with { Codes = null }) })
            foreach (var model in new[] { saved, blank })
            {
                var screen = SetupScreen.Build(model, [], options);
                var four = MoreFacts.Asked(screen, null);
                Assert.DoesNotContain(Marks.FollowsBuildingCode, four.Fields.Select(f => f.Mark));
                Assert.DoesNotContain(Marks.FollowsBuildingCode, MoreFacts.Items(screen, new SetupDraft()).Select(i => i.Field.Mark));
                Assert.DoesNotContain(FactTopics.Group(four.Facts).SelectMany(t => t.Facts), f => f.Title.Contains("Building Code", StringComparison.Ordinal));
                _ = what;
            }
        // never cleared: the saved Yes still decides the code (the Building Code, by the architect's own choice)
        var held = SetupScreen.Build(saved, [], Listed);
        Assert.Equal("Yes", held.Fields.Single(f => f.Mark == Marks.FollowsBuildingCode).CurrentChoice?.Value
                            ?? held.Fields.Single(f => f.Mark == Marks.FollowsBuildingCode).Current);
        Assert.Contains("Building Code of New York State", held.Governing?.Code?.Title ?? "", StringComparison.Ordinal);
        Assert.StartsWith("You chose to design it to the Building Code", held.Governing!.Why, StringComparison.Ordinal);
        // the list couldn't be made (its problem said, final): step 4 is then its one place
        var failed = SetupScreen.Build(blank, [], Listed with { Codes = null, CodesProblem = "the list failed" });
        Assert.Contains(Marks.FollowsBuildingCode, MoreFacts.Asked(failed, null).Fields.Select(f => f.Mark));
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
