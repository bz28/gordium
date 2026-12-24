using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Linear GOD-82 (under GOD-125, "Setup: No is always a deliberate choice"): step 4 asked "These are all the
/// stairs" and "These are all the guards and handrails" with nothing beside them, so a Yes or a No was given blind.
/// Beside each tick the form now lists what Gordium found, by level, bottom up, each with Show; the railings with the
/// handrails (on a stair) apart from the guards (on no stair). The tick stays blank until the architect clicks it.</summary>
public sealed class FoundBesideTicksTests
{
    private static DrawnFeature Stair(string id, string? level, double? elevation, string name = "Stair") =>
        new(NoneTicksDrawn.Stair, id, name, "Stairs") { Level = level, LevelElevation = elevation };

    private static DrawnFeature Railing(string kind, string id, string? level, double? elevation) =>
        new(kind, id, kind == NoneTicksDrawn.Guard ? "Guard 42\"" : "Handrail - Pipe", "Railings") { Level = level, LevelElevation = elevation };

    private static RevitModel Model(IReadOnlyList<DrawnFeature>? drawn, Dictionary<Guid, MarkValue>? project = null) =>
        new()
        {
            Document = "x.rvt", Marked = [], ProjectMarks = TestPlaces.Placed(project), ProjectAddress = TestPlaces.IthacaAddress,
            StairsAndRailings = drawn,
        };

    // the twelve-unit's shape: a stair on Level 1 and Level 2 (listed out of order), a guard on Level 3, handrails on the
    // stairs, and one stair demolished (never listed: not in the design checked)
    private static readonly DrawnFeature[] Drawn =
    [
        Stair("s2", "Level 2", 10, "Stair B"),
        Stair("s1", "Level 1", 0, "Stair A"),
        Stair("s3", "Level 1", 0, "Stair C"),
        Stair("gone", "Level 1", 0, "Old stair") with { PhaseDemolished = "p1" },
        Stair("fam", null, null, "Spiral stair family") with { NotRevitStair = true },
        Railing(NoneTicksDrawn.Guard, "g1", "Level 3", 20),
        Railing(NoneTicksDrawn.Handrail, "h1", "Level 1", 0),
        Railing(NoneTicksDrawn.Handrail, "h2", "Level 2", 10),
    ];

    private static MoreFact Fact(RevitModel model, MarkDefinition tick, SetupDraft? draft = null)
    {
        draft ??= new SetupDraft();
        return MoreFacts.Asked(SetupScreen.Build(model, [], null, draft), draft).Facts.Single(f => f.Field.Mark == tick);
    }

    [Fact]
    public void The_stairs_found_are_listed_beside_their_tick_by_level_bottom_up()
    {
        var model = Model(Drawn) with { Phases = ["p1"] };
        var found = Fact(model, Marks.AllStairs).Found;
        Assert.NotNull(found);
        var stairs = Assert.Single(found!.Groups);
        Assert.Equal(FoundBesideTicks.StairsHeading, stairs.Heading);
        // Level 1, then Level 2, then the stair whose level wasn't read; the demolished one left out
        Assert.Equal(["Level 1", "Level 2", FoundBesideTicks.NoLevel], stairs.Levels.Select(l => l.Level));
        Assert.Equal(["s1", "s3"], stairs.Levels[0].Elements.Select(e => e.UniqueId));
        Assert.DoesNotContain("gone", stairs.Levels.SelectMany(l => l.Elements).Select(e => e.UniqueId));
        Assert.Equal(4, found.Count);
        // the family stair is listed, said not measured (the stair read takes Revit Stairs only)
        Assert.True(stairs.Levels[2].Elements.Single().NotRead);
        Assert.Equal("Gordium found 4 stairs: 2 on Level 1, 1 on Level 2, 1 with no level read.", FoundBesideTicks.Words(found));
        // each level's Show all selects exactly that level's stairs, as FoundPanel builds it
        var step = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "MoreFactsStep.cs"));
        Assert.Contains("[.. level.Elements.Select(e => e.UniqueId)]", step, StringComparison.Ordinal);
        Assert.Equal(["s2"], stairs.Levels[1].Elements.Select(e => e.UniqueId));
    }

    [Fact]
    public void The_railings_are_listed_with_the_handrails_apart_from_the_guards()
    {
        var found = Fact(Model(Drawn), Marks.AllGuards).Found;
        Assert.NotNull(found);
        Assert.Equal([FoundBesideTicks.GuardsHeading, FoundBesideTicks.HandrailsHeading], found!.Groups.Select(g => g.Heading));
        Assert.Equal(["g1"], found.Groups[0].Levels.SelectMany(l => l.Elements).Select(e => e.UniqueId));
        Assert.Equal(["Level 1", "Level 2"], found.Groups[1].Levels.Select(l => l.Level));
        Assert.Equal("Gordium found 1 guard and 2 handrails.", FoundBesideTicks.Words(found));
        // a handrail is never counted as a guard: with only handrails drawn, the blank "no guards" tick is still asked
        var handrailsOnly = Model([Stair("s1", "Level 1", 0), Railing(NoneTicksDrawn.Handrail, "h1", "Level 1", 0)]);
        Assert.Equal(0, NoneTicksDrawn.Of(handrailsOnly)[Marks.NoGuards.Guid]);
        Assert.Contains(MoreFacts.Asked(SetupScreen.Build(handrailsOnly, [], null), null).Fields, f => f.Mark == Marks.NoGuards);
        // no other fact carries a list
        Assert.All(MoreFacts.Asked(SetupScreen.Build(Model(Drawn), [], null), null).Facts.Where(f => !FoundBesideTicks.Ticks.Contains(f.Field.Mark)),
                   f => Assert.Null(f.Found));
    }

    [Fact]
    public void The_tick_stays_blank_until_the_architect_clicks_it()
    {
        var model = Model(Drawn);
        var draft = new SetupDraft();
        var screen = SetupScreen.Build(model, [], null, draft);
        foreach (var tick in FoundBesideTicks.Ticks)
        {
            var fact = Fact(model, tick, draft);
            Assert.NotNull(fact.Found);
            // nothing chosen, nothing held, the switch blank (neither side), and no suggestion offers it
            Assert.Null(draft.Chosen(tick));
            Assert.Null(fact.Field.Current);
            Assert.Null(fact.Field.CurrentChoice);
            Assert.False(FactTopics.Answered(fact.Field, draft));
            Assert.DoesNotContain(screen.Suggestions, s => s.Mark == tick);
            Assert.DoesNotContain(ChecklistFromModel.Suggested(MoreFacts.Asked(screen, draft).Checklist, draft), x => x.Mark == tick);
        }
        // clicked: the click is the answer, the list still beside it
        draft.Choose(Marks.AllStairs, "No");
        var after = Fact(model, Marks.AllStairs, draft);
        Assert.Equal("No", draft.Chosen(Marks.AllStairs));
        Assert.NotNull(after.Found);
        Assert.Null(draft.Chosen(Marks.AllGuards));
    }

    [Fact]
    public void Nothing_found_and_not_read_are_said_apart()
    {
        var none = Fact(Model([]), Marks.AllStairs).Found!;
        Assert.True(none.Read);
        Assert.Equal(0, none.Count);
        Assert.Equal("Gordium found no stair drawn in the model.", FoundBesideTicks.Words(none));
        Assert.Equal("Gordium found no railing drawn in the model.", FoundBesideTicks.Words(Fact(Model([]), Marks.AllGuards).Found!));
        // the list couldn't be made: said so, never "none found"
        var unread = Fact(Model(null), Marks.AllGuards).Found!;
        Assert.False(unread.Read);
        Assert.Equal(FoundBesideTicks.NotListedWords, FoundBesideTicks.Words(unread));
    }

    [Fact]
    public void The_Revit_read_gives_each_its_level_and_the_step_draws_the_list_with_Show()
    {
        var marks = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "RevitMarks.cs"));
        Assert.Contains("Level = level?.Name, LevelElevation = level?.Elevation", marks, StringComparison.Ordinal);
        Assert.Contains("is Stairs ? NoneTicksDrawn.Handrail : NoneTicksDrawn.Guard", marks, StringComparison.Ordinal);
        var step = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "MoreFactsStep.cs"));
        Assert.Contains("both.Children.Add(FoundPanel(found));", step, StringComparison.Ordinal);
        Assert.Contains("CauseCardsView.Link(words, () => _do.Zoom(ids))", step, StringComparison.Ordinal);
        // the list never answers: the panel calls no Choose
        var panel = step[step.IndexOf("private W.UIElement FoundPanel(", StringComparison.Ordinal)..step.IndexOf("internal const string MoreFactsTag", StringComparison.Ordinal)];
        Assert.DoesNotContain("Choose", panel, StringComparison.Ordinal);
    }
}
