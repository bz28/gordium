using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Linear GOD-88 ("ask only the remaining questions in other facts"): step 4's Other facts asked "This building
/// has no stairs / doors / guards" while the model draws them, where only No could be true. A blank tick isn't asked
/// while its kind is drawn; a Yes that what is drawn contradicts stays, said "Yes, but 8 stairs are drawn"; a saved value
/// is never cleared or hidden; a kind not read is asked as before (never read as none drawn).</summary>
public sealed class NoneTicksDrawnTests
{
    private static MarkedElement Door(string id) => new() { UniqueId = id, BuiltInCategory = Marks.Doors, Name = "Door " + id, Instance = new Dictionary<Guid, MarkValue>() };

    private static DrawnFeature Stair(string id) => new(NoneTicksDrawn.Stair, id, "Stair " + id, "Stairs");

    private static RevitModel Model(Dictionary<Guid, MarkValue>? project = null, IReadOnlyList<MarkedElement>? marked = null,
                                    IReadOnlyList<DrawnFeature>? stairsAndRailings = null) =>
        new()
        {
            Document = "x.rvt", Marked = marked ?? [], ProjectMarks = TestPlaces.Placed(project), ProjectAddress = TestPlaces.IthacaAddress,
            StairsAndRailings = stairsAndRailings,
        };

    private static IReadOnlyList<MarkDefinition> StepFour(RevitModel model, SetupDraft? draft = null) =>
        [.. MoreFacts.Asked(SetupScreen.Build(model, [], null, draft), draft).Fields.Select(f => f.Mark)];

    private static readonly DrawnFeature[] EightStairs = [.. Enumerable.Range(1, 8).Select(i => Stair("s" + i))];

    [Fact]
    public void A_blank_tick_is_not_asked_while_its_kind_is_drawn()
    {
        var model = Model(marked: [Door("d1"), Door("d2")], stairsAndRailings: EightStairs);
        var asked = StepFour(model);
        Assert.DoesNotContain(Marks.NoStairs, asked);
        Assert.DoesNotContain(Marks.NoDoors, asked);
        Assert.Contains(Marks.NoGuards, asked);                             // no railing off a stair drawn: still asked
        // the Other facts topic, as the step draws it, holds none of them
        var screen = SetupScreen.Build(model, [], null);
        var other = FactTopics.Group(MoreFacts.Items(screen, new SetupDraft())).Single(t => t.Name == FactTopics.Other);
        Assert.DoesNotContain(other.Facts, f => f.Field.Mark == Marks.NoStairs || f.Field.Mark == Marks.NoDoors);
        // and the step's count is what is asked: two fewer than a model drawing none
        Assert.Equal(MoreFacts.Asked(SetupScreen.Build(Model(stairsAndRailings: []), [], null), null).Total - 2, MoreFacts.Asked(screen, null).Total);
        // nothing drawn: all three asked
        var bare = StepFour(Model(stairsAndRailings: []));
        Assert.Contains(Marks.NoStairs, bare);
        Assert.Contains(Marks.NoDoors, bare);
        Assert.Contains(Marks.NoGuards, bare);
    }

    [Fact]
    public void A_kind_not_read_is_asked_as_before()
    {
        // no list of stairs or railings read (an older read, or one that failed): asked, never read as none drawn
        var model = Model(stairsAndRailings: null);
        Assert.False(SetupScreen.Build(model, [], null).NoneDrawn.ContainsKey(Marks.NoStairs.Guid));
        Assert.Contains(Marks.NoStairs, StepFour(model));
        Assert.Contains(Marks.NoGuards, StepFour(model));
        // a stair demolished, or in a secondary design option, isn't drawn in the design checked
        var gone = Model(stairsAndRailings: [Stair("s1") with { PhaseDemolished = "p1" }]) with { Phases = ["p1"] };
        Assert.Contains(Marks.NoStairs, StepFour(gone));
    }

    [Fact]
    public void A_Yes_drawn_against_stays_and_says_so_and_a_saved_value_is_never_hidden()
    {
        var yes = Model(new() { [Marks.NoStairs.Guid] = new(true, 1) }, stairsAndRailings: EightStairs);
        var screen = SetupScreen.Build(yes, [], null);
        var item = MoreFacts.Items(screen, new SetupDraft()).Single(i => i.Field.Mark == Marks.NoStairs);
        Assert.Equal("Yes, but 8 stairs are drawn, so Gordium doesn't use it", item.DrawnAgainst);
        // never cleared: the field still holds its Yes
        Assert.Equal("Yes", item.Field.CurrentChoice?.Value ?? item.Field.Current);
        // a saved No is the answer it can be: shown, nothing said
        var no = Model(new() { [Marks.NoStairs.Guid] = new(true, 0) }, stairsAndRailings: [Stair("s1")]);
        var noItem = MoreFacts.Items(SetupScreen.Build(no, [], null), new SetupDraft()).Single(i => i.Field.Mark == Marks.NoStairs);
        Assert.Null(noItem.DrawnAgainst);
        // chosen in the form, not saved: kept on screen with its choice; Yes said drawn against
        var draft = new SetupDraft();
        draft.Choose(Marks.NoDoors, "Yes");
        var chosen = Model(marked: [Door("d1")]);
        Assert.Contains(Marks.NoDoors, StepFour(chosen, draft));
        Assert.Equal("Yes, but 1 door is drawn, so Gordium doesn't use it",
                     MoreFacts.Items(SetupScreen.Build(chosen, [], null, draft), draft).Single(i => i.Field.Mark == Marks.NoDoors).DrawnAgainst);
        // nothing here chose anything for the architect
        var fresh = new SetupDraft();
        _ = MoreFacts.Asked(SetupScreen.Build(yes, [], null, fresh), fresh);
        Assert.Null(fresh.Chosen(Marks.NoStairs));
    }

    [Fact]
    public void Guards_are_railings_no_stair_hosts_and_the_inside_read_counts_when_held()
    {
        var guards = Model(stairsAndRailings: [new DrawnFeature(NoneTicksDrawn.Guard, "r1", "Guard", "Railings")]);
        Assert.Equal(1, SetupScreen.Build(guards, [], null).NoneDrawn[Marks.NoGuards.Guid]);
        Assert.DoesNotContain(Marks.NoGuards, StepFour(guards));
        // a check's model, its inside read: the stairs it read
        var inside = Model(stairsAndRailings: null) with
        {
            Interior = new InteriorRecords { Stairs = [new StairRecord { UniqueId = "s1" }], Railings = [] },
        };
        var drawn = NoneTicksDrawn.Of(inside);
        Assert.Equal(1, drawn[Marks.NoStairs.Guid]);
        Assert.Equal(0, drawn[Marks.NoGuards.Guid]);
    }

    [Fact]
    public void The_step_says_a_Yes_drawn_against_under_it()
    {
        var step = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "MoreFactsStep.cs"));
        Assert.Contains("i.DrawnAgainst is { } against", step, StringComparison.Ordinal);
        var marks = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "RevitMarks.cs"));
        Assert.Contains("StairsAndRailings = ReadStairsAndRailings(doc)", marks, StringComparison.Ordinal);
    }
}
