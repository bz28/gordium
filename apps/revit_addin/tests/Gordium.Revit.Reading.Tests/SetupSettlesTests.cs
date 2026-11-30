using System.Text.Json;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The Setup form asks only the building facts the last check said can still settle a row (the worker's
/// <c>setup_facts</c>: design_checker/setup_facts.py, the needs-review audit of 2026-11-29), plus the facts it always
/// asks (occupancy groups, stories above grade plane, sprinkler system, new or existing work), the ones it needs, and
/// any fact already set or chosen: a stated fact is never hidden. No list (no check yet, an older worker, one not read):
/// every fact, as before.</summary>
public sealed class SetupSettlesTests
{
    private static RevitModel Model(Dictionary<Guid, MarkValue> marks) => new() { Document = "s.rvt", ProjectMarks = marks };

    private static HashSet<MarkDefinition> Shown(IReadOnlySet<string>? settles, Dictionary<Guid, MarkValue>? marks = null,
                                                 SetupDraft? draft = null) =>
        SetupScreen.Build(Model(marks ?? []), [], null, draft, settles: settles).Fields.Select(f => f.Mark).ToHashSet();

    [Fact]
    public void Only_the_facts_that_settle_a_row_are_asked_with_the_core_and_what_is_set()
    {
        var every = Shown(null);
        Assert.Contains(Marks.Mezzanines, every);
        Assert.Contains(Marks.CareFacility, every);
        var settles = new HashSet<string>(StringComparer.Ordinal) { "mezzanines" };
        var shown = Shown(settles);
        Assert.Contains(Marks.Mezzanines, shown);
        Assert.DoesNotContain(Marks.CareFacility, shown);                 // settles no row of the last check
        Assert.DoesNotContain(Marks.TownhouseUnits, shown);
        foreach (var always in SetupFacts.AlwaysAsked)
            Assert.Contains(always, shown);
        // every fact that isn't a building fact (the lot's, the zone, the use) is shown as before
        Assert.All(every.Where(m => !m.Feeds.StartsWith("building.", StringComparison.Ordinal)), m => Assert.Contains(m, shown));
        // a fact set, or chosen but not saved, is never hidden
        Assert.Contains(Marks.CareFacility, Shown(settles, new() { [Marks.CareFacility.Guid] = new(true, 0) }));
        var draft = new SetupDraft();
        draft.Choose(Marks.TownhouseUnits, "No");
        Assert.Contains(Marks.TownhouseUnits, Shown(settles, draft: draft));
        // a core fact chosen but not saved may change what settles: every fact shown until the next check says again
        var core = new SetupDraft();
        core.Choose(Marks.SprinklerSystem, "NFPA 13R");
        Assert.Contains(Marks.CareFacility, Shown(settles, draft: core));
        var use = new SetupDraft();                        // the use chosen may change which code governs
        use.Choose(Marks.Use, "Multiple family");
        Assert.Contains(Marks.CareFacility, Shown(settles, draft: use));
    }

    [Fact]
    public void The_lists_basis_changes_with_a_core_fact_or_the_use_and_nothing_else()
    {
        var before = SetupSettles.Basis(Model([]));
        Assert.Equal(before, SetupSettles.Basis(Model(new() { [Marks.CareFacility.Guid] = new(true, 1) })));
        Assert.NotEqual(before, SetupSettles.Basis(Model(new() { [Marks.ProjectWork.Guid] = new(true, Text: "Existing building") })));
    }

    [Fact]
    public void The_list_is_read_from_the_answer_and_one_not_read_hides_nothing()
    {
        JsonElement Of(string json) => JsonDocument.Parse(json).RootElement;
        Assert.Equal(["mezzanines", "standpipe_system"],
                     SetupSettles.Read(Of("{\"setup_facts\": [\"mezzanines\", \"standpipe_system\"]}"))!.Order(StringComparer.Ordinal));
        Assert.Empty(SetupSettles.Read(Of("{\"setup_facts\": []}"))!);
        Assert.Null(SetupSettles.Read(Of("{\"setup_facts\": null}")));
        Assert.Null(SetupSettles.Read(Of("{}")));
        Assert.Null(SetupSettles.Read(Of("{\"setup_facts\": [\"mezzanines\", 3]}")));
        Assert.Null(SetupSettles.Read(Of("[]")));
    }
}
