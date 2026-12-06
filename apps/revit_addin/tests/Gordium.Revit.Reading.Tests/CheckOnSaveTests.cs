using System.Text.Json;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The check starts when the facts are saved, and the topics card shows while it runs (Ben's decisions 2 and 3
/// of 2026-12-06): the place's topics come with the worker's options (the same catalog a check's answer carries), each
/// topic "checking" with a reason from the facts stated, never a count or a "doesn't apply" before the answer says so; the
/// phase asked once, none pressed until the architect picks one. Expected values typed from the catalog and the facts,
/// never from the code under test.</summary>
public sealed class CheckOnSaveTests
{
    private const string Catalog = """
        {"sets": [{"key": "zoning", "name": "Zoning", "covers": "The district's rules."},
                  {"key": "escape_windows", "name": "Escape windows", "covers": "Emergency escape openings."},
                  {"key": "sprinklers", "name": "Sprinklers", "covers": "Sprinkler systems."},
                  {"key": "existing_building", "name": "Existing building", "covers": "Work on an existing building."}],
         "presets": [{"key": "schematic_design", "name": "Schematic design", "sets": ["zoning"]},
                     {"key": "design_development", "name": "Design development", "sets": ["escape_windows", "sprinklers"]},
                     {"key": "construction_documents", "name": "Construction documents", "sets": ["existing_building"]}]}
        """;

    private static PlaceOptions Options(bool sets = true) => new(
        ["R-3a"], [("multiple_family", "Multiple family dwelling")], new Dictionary<string, IReadOnlyList<UseChoice>>())
    {
        BuildingCodeUses = ["multiple_family"],
        CheckSets = sets ? JsonDocument.Parse(Catalog).RootElement.Clone() : null,
    };

    private static RevitModel Model(Dictionary<Guid, MarkValue>? project = null) => new()
    {
        Document = "x.rvt", ProjectMarks = project ?? [],
        Marked =
        [
            new() { UniqueId = "b1", BuiltInCategory = Marks.Rooms, Name = "Bedroom 1", Number = "1", Placement = RoomPlacement.Placed,
                    Instance = new Dictionary<Guid, MarkValue> { [Marks.SleepingRoom.Guid] = new(true, 1) } },
            new() { UniqueId = "b2", BuiltInCategory = Marks.Rooms, Name = "Bedroom 2", Number = "2", Placement = RoomPlacement.Placed,
                    Instance = new Dictionary<Guid, MarkValue> { [Marks.SleepingRoom.Guid] = new(true, 1) } },
            new() { UniqueId = "k1", BuiltInCategory = Marks.Rooms, Name = "Kitchen", Number = "3", Placement = RoomPlacement.Placed,
                    Instance = new Dictionary<Guid, MarkValue> { [Marks.SleepingRoom.Guid] = new(true, 0) } },
        ],
    };

    private static readonly Dictionary<Guid, MarkValue> Saved = new()
    {
        [Marks.Zone.Guid] = new(true, Text: "R-3a"), [Marks.Use.Guid] = new(true, Text: "multiple_family"),
        [Marks.OccupancyGroups.Guid] = new(true, Text: "R-2"), [Marks.StoriesAboveGradePlane.Guid] = new(true, 3),
        [Marks.SprinklerSystem.Guid] = new(true, Text: "None"), [Marks.ProjectWork.Guid] = new(true, Text: "New building"),
    };

    [Fact]
    public void The_options_topics_are_read_as_an_answers_are()
    {
        var cat = CheckSetCatalog.OfCatalog(JsonDocument.Parse(Catalog).RootElement)!;
        Assert.Equal(["zoning", "escape_windows", "sprinklers", "existing_building"], cat.Sets.Select(s => s.Key));
        Assert.Equal(["schematic_design", "design_development", "construction_documents"], cat.Presets.Select(p => p.Key));
        Assert.Null(CheckSetCatalog.OfCatalog(JsonDocument.Parse("[]").RootElement));
        // an older worker sends no topics: no card before the answer (never one made up)
        Assert.Null(SetupScreen.Build(Model(Saved), [], Options(sets: false)).Preview);
    }

    [Fact]
    public void While_it_checks_every_topic_says_checking_with_a_reason_from_the_facts()
    {
        var card = SetupScreen.Build(Model(Saved), [], Options(), setsAsked: true).Preview!;
        Assert.True(card.Checking);
        Assert.True(card.PhaseAsked);
        Assert.Empty(card.NotApplying);                                   // nothing said not to apply before the answer
        Assert.Equal(["zoning", "escape_windows", "sprinklers", "existing_building"], card.Applying.Select(t => t.Set.Key));
        Assert.All(card.Applying, t => Assert.Equal((0, 0), (t.Rules, t.Fails)));
        // reasons from the facts stated (two rooms marked sleeping rooms; the system and group; the work), never a result
        Assert.Equal(["R-3a: yards, height, coverage for a multiple family dwelling", "2 sleeping rooms", "Sprinkler system: None, Group R-2", "New building"],
                     card.Applying.Select(t => t.Reason));
        Assert.Equal("Which phase are you in?", CheckFirst.Title);
        // a topic with no fact to say: what it covers
        var blank = SetupScreen.Build(Model(), [], Options(), setsAsked: true);
        var catalog = CheckSetCatalog.OfCatalog(JsonDocument.Parse(Catalog).RootElement)!;
        Assert.Equal("The district's rules.", CheckFirst.Preview(catalog, CheckSetChoice.All, blank, true).Applying[0].Reason);
    }

    [Fact]
    public void A_phase_already_kept_is_the_cards_choice_and_not_asked_again()
    {
        var kept = CheckSetChoice.Read("preset=design_development");
        var card = SetupScreen.Build(Model(Saved), [], Options(), sets: kept, setsAsked: false).Preview!;
        Assert.False(card.PhaseAsked);
        Assert.Equal("design_development", card.Preset);
        Assert.Equal(["escape_windows", "sprinklers"], card.Applying.Where(t => t.On).Select(t => t.Set.Key));
    }

    /// <summary>Review round 2: the card shows only for the full check. A zoning-only check (a fact still blank: "Check
    /// zoning only") shows Zoning alone, so no card promises "the results open on your topics"; an earlier edition checks
    /// nothing. The pane's own logic (a pick is that project's only, forgotten when cancelled, never over a zoning-only
    /// answer, the card answered on a read-only model, "checking" to a screen reader) is drawn and checked by renders 02l,
    /// 02n, 02o and 07b on CI.</summary>
    [Fact]
    public void No_card_for_a_check_that_shows_zoning_alone_or_checks_nothing()
    {
        var noUse = new Dictionary<Guid, MarkValue>(Saved);
        noUse.Remove(Marks.Use.Guid);
        var zoningOnly = SetupScreen.Build(Model(noUse), [], Options(), setsAsked: true);
        Assert.True(SetupSteps.ZoningOnly(zoningOnly));                    // Check zoning only is what starts it
        Assert.Null(zoningOnly.Preview);
        Assert.Null(SetupScreen.Build(Model(Saved), [], Options(), setsAsked: true, edition: EditionChoice.Read("earlier:2020")).Preview);
        Assert.NotNull(SetupScreen.Build(Model(Saved), [], Options(), setsAsked: true).Preview);
    }
}
