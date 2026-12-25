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
        // less what the code books ask (none while there is no list of books: step 4 keeps them, review round 4 of #536)
        var asked = CodeBookRows.AskedUnderBooks(screen, draft);
        // (R101.2's "Designed to the Building Code" among them once the list of books comes: the code books step's own
        // choice, T10: never asked twice; while there is no list, step 4 is its one place: review of #611)
        // and the alteration level, asked only under the work area method (GOD-81: no method here, nothing held)
        var fold = SetupSteps.MoreFields(screen).Where(f => !asked.Contains(f.Mark) && f.Mark != Marks.AlterationLevel)
                             .Select(f => f.Mark).ToHashSet();
        Assert.Contains(SetupSteps.MoreFields(screen), f => f.Mark == Marks.AlterationLevel);
        Assert.Equal(fold, items.Select(i => i.Field.Mark).ToHashSet());
        Assert.Equal(fold.Count, items.Count);
        // the counted first, the most first; a fact counted only with another (no count alone) is never ranked with them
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
        // the lookup's "Use …" clicked: each offer chosen with its source, as SetupRun's ChooseAll does
        var lookup = Lookup("yes");
        var found = lookup.Finding!;
        var draft = new SetupDraft();
        foreach (var (mark, value, _) in found.Offers(null))
            draft.Choose(mark, value, SetupSources.Found(found, mark));
        var corner = Items(null, draft, lookup).Single(i => i.Field.Mark == Marks.CornerLot);
        Assert.Equal("From City street centerlines", corner.Source);
        // changed by hand since: the architect's own, no chip; taken back: no chip, even chosen again by hand
        draft.Choose(Marks.CornerLot, "No");
        Assert.Null(Items(null, draft, lookup).Single(i => i.Field.Mark == Marks.CornerLot).Source);
        draft.Choose(Marks.CornerLot, "Yes");                           // the map's value again, by hand: still no chip
        Assert.Null(Items(null, draft, lookup).Single(i => i.Field.Mark == Marks.CornerLot).Source);
        draft.Forget(Marks.CornerLot);
        draft.Choose(Marks.CornerLot, "Yes");
        Assert.Null(Items(null, draft, lookup).Single(i => i.Field.Mark == Marks.CornerLot).Source);
        // review round 1: the same answer chosen by hand, or saved before, while a lookup agrees, is never credited to
        // the map (the chip says where the answer came from, not that the map agrees)
        var byHand = new SetupDraft();
        byHand.Choose(Marks.CornerLot, "Yes");
        Assert.Null(Items(null, byHand, lookup).Single(i => i.Field.Mark == Marks.CornerLot).Source);
        var saved = Model(new() { [Marks.CornerLot.Guid] = new(true, 1) });
        Assert.Null(Items(null, new SetupDraft(), lookup, saved).Single(i => i.Field.Mark == Marks.CornerLot).Source);
    }

    /// <summary>Review round 2: with no counts held, "counts show after the next check" is said once on the step (the
    /// More facts card's), never again by the checklist under it.</summary>
    [Fact]
    public void Counts_later_is_said_once_on_the_step()
    {
        var ui = Env.SetupUi;
        Assert.Contains("_countsLaterSaid = true;", ui, StringComparison.Ordinal);
        Assert.Contains("if (!_countsLaterSaid && BuildingChecklist.CountsLaterWords(_screen, items) is { } later)", ui, StringComparison.Ordinal);
        // the note is said over the topics, before the building checklist's topic draws it (GOD-29: step 4 by topic)
        Assert.True(ui.IndexOf("_countsLaterSaid = true;", StringComparison.Ordinal) is var said and > 0
                    && said < ui.IndexOf("Checklist(inside, fold, checklist, recount);", StringComparison.Ordinal));
        Assert.Contains("var count = Muted(rules, wrap: true);", ui, StringComparison.Ordinal);   // round 3: the count wraps
        // round 4: the note only over facts; GOD-29 (Decision 5): a yes/no fact is the toggle that starts blank, named by
        // its question (its state said as its status), the survey's own words kept (SetupSteps.Choices)
        Assert.Contains("_c.Answer(f, f.Kind == FieldKind.YesNo ? SetupSteps.Choices(f) : f.Choices, i.Title, inPlace: true, recount)", ui, StringComparison.Ordinal);
    }

    /// <summary>Review round 1: with nothing to ask the screen draws no card (never the note promising rules to settle
    /// over nothing).</summary>
    [Fact]
    public void Nothing_to_ask_draws_no_card()
    {
        var ui = Env.SetupUi;
        var more = ui.IndexOf("    private void Topics()", StringComparison.Ordinal);
        Assert.True(more >= 0);
        var body = ui[more..ui.IndexOf("    private W.UIElement FactRow(", more, StringComparison.Ordinal)];
        var early = body.IndexOf("if (items.Count == 0 && checklist.Count == 0)\n            return;", StringComparison.Ordinal);
        Assert.True(early >= 0 && early < body.IndexOf("MoreFacts.Note", StringComparison.Ordinal), "returns before the note is drawn");
    }

    /// <summary>Live Revit test of GOD-21 (2026-12-19): the marks inside the building (exit doors, escape openings, the
    /// sleeping rooms' tick) are step 3's (Rooms &amp; marks), never listed on step 4 again.</summary>
    [Fact]
    public void The_marks_in_the_model_are_step_3s_only()
    {
        var step4 = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "MoreFactsStep.cs"));
        Assert.DoesNotContain("MoreLines", step4, StringComparison.Ordinal);
        Assert.DoesNotContain("SetupSteps.InModel", step4, StringComparison.Ordinal);
        Assert.DoesNotContain("LineBody", step4, StringComparison.Ordinal);
        // step 3 draws every one (RoomsStep.Marks, and the room list for the sleeping rooms)
        var step3 = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "RoomsStep.cs"));
        Assert.Contains("RoomsMarks.Marks(_screen)", step3, StringComparison.Ordinal);
    }
}
