using System.Text.Json;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Setup's More facts screen (GOD-21, Ben approved 2026-12-19): each fact with how many rules its answer
/// settles, the most first, taken from the last check's own counts (never a number made up: a fact the check didn't
/// count shows none); a fact filled from a map keeps its source; the top few shown, the rest folded.</summary>
public sealed class MoreFactsTests
{
    private static RevitModel Model(Dictionary<Guid, MarkValue>? project = null) =>
        new() { Document = "x.rvt", Marked = [], ProjectMarks = TestPlaces.Placed(project), ProjectAddress = TestPlaces.IthacaAddress };

    private static SettleCounts Counts(Dictionary<string, int> alone, Dictionary<string, SettledWith>? together = null,
                                       IEnumerable<string>? whole = null) =>
        new(alone, together ?? new(StringComparer.Ordinal), (whole ?? []).ToHashSet(StringComparer.Ordinal));

    private static IReadOnlyList<MoreFact> Items(SettleCounts? counts, SetupDraft? draft = null, AddressLookupState? lookup = null,
                                                 RevitModel? model = null)
    {
        draft ??= new SetupDraft();
        return MoreFacts.Items(SetupScreen.Build(model ?? Model(), [], null, draft, lookup: lookup, settleRules: counts), draft);
    }

    [Fact]
    public void The_facts_are_the_optional_ones_and_the_most_rules_come_first()
    {
        var counts = Counts(new(StringComparer.Ordinal) { ["mezzanines"] = 4, ["ambulatory_care_facility"] = 11 },
                            new(StringComparer.Ordinal) { ["corridors_within_dwelling_units"] = new(6, ["mezzanines"]) },
                            ["occupied_outdoor_areas"]);
        var items = Items(counts);
        // every optional fact the old fold showed, none dropped and none added
        var draft = new SetupDraft();
        var screen = SetupScreen.Build(Model(), [], null, draft, settleRules: counts);
        var fold = SetupSteps.MoreFields(screen).Where(f => !(screen.Governing?.Deciding.Contains(f.Mark) ?? false)).Select(f => f.Mark).ToHashSet();
        Assert.Equal(fold, items.Select(i => i.Field.Mark).ToHashSet());
        Assert.Equal(fold.Count, items.Count);
        // the counted first, the most first; then one that settles rules only with another; then one moving the whole check
        Assert.Equal(Marks.AmbulatoryCareFacility, items[0].Field.Mark);
        Assert.Equal("settles 11 rules", MoreFacts.RulesWords(items[0]));
        Assert.Equal(Marks.Mezzanines, items[1].Field.Mark);
        Assert.Equal("settles 4 rules", MoreFacts.RulesWords(items[1]));
        var with = items.Single(i => i.Field.Mark == Marks.CorridorsWithinDwellingUnits);
        Assert.Null(with.Rules);                                       // not in setup_fact_rules: no count alone
        Assert.Null(MoreFacts.RulesWords(with));
        // a fact with no count is never given one: every other item says none
        Assert.All(items.Skip(2).Where(i => !i.Whole), i => Assert.Null(MoreFacts.RulesWords(i)));
        // no count held: no count shown, and the form's own order (never one that looks ranked)
        var none = Items(null);
        Assert.All(none, i => Assert.Null(MoreFacts.RulesWords(i)));
        Assert.Equal(fold.Count, none.Count);
        Assert.Equal(MoreFacts.CountsLater, MoreFacts.CountsLaterWords(SetupScreen.Build(Model(), [], null, draft), none));
        Assert.Null(MoreFacts.CountsLaterWords(screen, items));
    }

    [Fact]
    public void A_fact_settling_rules_only_with_another_says_so()
    {
        var counts = Counts(new(StringComparer.Ordinal) { ["mezzanines"] = 0, ["ambulatory_care_facility"] = 2 },
                            new(StringComparer.Ordinal) { ["mezzanines"] = new(13, ["ambulatory_care_facility"]) });
        var items = Items(counts);
        Assert.Equal(Marks.AmbulatoryCareFacility, items[0].Field.Mark);
        Assert.Equal(Marks.Mezzanines, items[1].Field.Mark);
        Assert.StartsWith("settles 13 rules with ", MoreFacts.RulesWords(items[1]), StringComparison.Ordinal);
        // whole-check facts said in words, never a number
        var whole = Items(Counts(new(StringComparer.Ordinal), whole: ["mezzanines"])).Single(i => i.Field.Mark == Marks.Mezzanines);
        Assert.Equal(BuildingChecklist.WholeWords, MoreFacts.RulesWords(whole));
    }

    [Fact]
    public void The_top_few_show_and_the_rest_fold()
    {
        Assert.Equal(3, MoreFacts.Shown);
        Assert.Equal("14 more facts", MoreFacts.FoldWords(14));
        Assert.Equal("1 more fact", MoreFacts.FoldWords(1));
    }

    private static AddressLookupState Lookup(string corner, string address = TestPlaces.IthacaAddress, string status = "suggested")
    {
        using var doc = JsonDocument.Parse(
            "{\"status\": \"found\", \"message\": \"\", \"facts\": {\"corner_lot\": {\"value\": \"" + corner + "\"}}, " +
            "\"details\": {\"lot\": {\"status\": \"suggested\"}, \"corner_lot\": {\"status\": \"" + status + "\"}}, " +
            "\"labels\": {\"corner_lot\": \"City street centerlines\"}}");
        return new AddressLookupState(address, null, AddressFinding.Read(doc.RootElement.Clone()));
    }

    [Fact]
    public void A_fact_filled_from_a_map_keeps_its_source()
    {
        var draft = new SetupDraft();
        draft.Choose(Marks.CornerLot, "Yes");
        var corner = Items(null, draft, Lookup("yes")).Single(i => i.Field.Mark == Marks.CornerLot);
        Assert.Equal("City street centerlines", corner.Source);
        Assert.Equal("from City street centerlines", MoreFacts.SourceWords(corner.Source!));
        // the architect's other answer: not the map's, no chip
        var other = new SetupDraft();
        other.Choose(Marks.CornerLot, "No");
        Assert.Null(Items(null, other, Lookup("yes")).Single(i => i.Field.Mark == Marks.CornerLot).Source);
        // unanswered: nothing to credit (the map's answer is only offered until chosen)
        Assert.Null(Items(null, new SetupDraft(), Lookup("yes")).Single(i => i.Field.Mark == Marks.CornerLot).Source);
        // a lookup the map doubts, or one for another address: no chip
        Assert.Null(Items(null, draft, Lookup("yes", status: "needs_review")).Single(i => i.Field.Mark == Marks.CornerLot).Source);
        Assert.Null(Items(null, draft, Lookup("yes", address: "1 Elsewhere Rd, Ithaca, NY 14850")).Single(i => i.Field.Mark == Marks.CornerLot).Source);
    }

    [Fact]
    public void The_summary_counts_answers_and_never_a_blank_as_one()
    {
        var draft = new SetupDraft();
        var items = Items(null, draft);
        Assert.Equal($"0 of {items.Count} answered", MoreFacts.SummaryLine(items, draft));
        draft.Choose(Marks.CornerLot, "No");
        Assert.Equal($"1 of {items.Count} answered", MoreFacts.SummaryLine(Items(null, draft), draft));
        Assert.Equal("Nothing else to answer", MoreFacts.SummaryLine([], draft));
    }
}
