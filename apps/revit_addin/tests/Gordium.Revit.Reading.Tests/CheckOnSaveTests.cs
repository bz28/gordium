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
        Document = "x.rvt", ProjectMarks = TestPlaces.Placed(project), ProjectAddress = TestPlaces.IthacaAddress,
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
        [Marks.GroupsSetForUse.Guid] = new(true, Text: "multiple_family"),       // the groups confirmed for this use (GOD-64)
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
        // its intro while it checks: no rule has an answer yet (never the answered card's "checked every rule" words)
        Assert.Equal(CheckFirst.CheckingIntro, card.IntroWords);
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
    /// nothing. Which form shows the card, what its scroll holds and which results open on a pick are CheckPreview's (the
    /// tests below); how the pane wires them is drawn and checked step by step on CI: render 07d is the check started on
    /// Save (the form on its Codes tab, as Save leaves it, the card over the codes), 02l the same card from a form on its
    /// Project tab (Check project from the ribbon), and 02n, 02o, 02p, 02q and 07c the rest (the checked document's key,
    /// the pick forgotten on cancel, failure and nothing sent, the card answered on a read-only model, "checking" to a
    /// screen reader).</summary>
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

    private static readonly CheckSetChoice Schematic = CheckSetChoice.Read("preset=schematic_design");

    /// <summary>Review round 3: the card shows on the form of the document being checked, told when the check begins, and
    /// on no other project's (Check project runs on Revit's active document, which can be another than the pane shows);
    /// no check running, or its project not known, no form shows it.</summary>
    [Fact]
    public void The_card_shows_on_the_checked_projects_form_only()
    {
        var preview = new CheckPreview();
        Assert.False(preview.ShowsOn("doc:1"));
        Assert.False(preview.ShowsOn(null));
        preview.Began("doc:1");
        Assert.True(preview.ShowsOn("doc:1"));
        Assert.False(preview.ShowsOn("doc:2"));                          // another project's form, opened while it runs
        Assert.False(preview.ShowsOn(null));
        preview.Ended();
        Assert.False(preview.ShowsOn("doc:1"));                          // the check over: no form shows it
        preview.Began(null);                                             // a check whose project isn't known: none
        Assert.False(preview.ShowsOn(null));
        Assert.Null(preview.Pick(Schematic));                            // and nothing picked for anyone
        Assert.False(preview.WaitsFor("doc:1"));
    }

    /// <summary>Review rounds 1 and 3: a pick opens its own project's results only, never another's, never a zoning-only
    /// answer (its Zoning is forced) nor an answer without topics; it is drawn pressed on its own project's card only.</summary>
    [Fact]
    public void A_pick_opens_its_own_projects_results_only()
    {
        var preview = new CheckPreview();
        preview.Began("doc:1");
        Assert.Equal("doc:1", preview.Pick(Schematic));
        Assert.Same(Schematic, preview.PickOn("doc:1"));
        Assert.Null(preview.PickOn("doc:2"));
        preview.Ended();
        Assert.Null(preview.OpensOn("doc:2", hasTopics: true, zoningOnly: false));
        Assert.False(preview.WaitsFor("doc:2"));
        Assert.Null(preview.OpensOn("doc:1", hasTopics: true, zoningOnly: true));
        Assert.Null(preview.OpensOn("doc:1", hasTopics: false, zoningOnly: false));
        Assert.Same(Schematic, preview.OpensOn("doc:1", hasTopics: true, zoningOnly: false));   // the check's end keeps it for its results
        // the next check, of another project: the first project's pick never drawn pressed on its card
        preview.Began("doc:2");
        Assert.Null(preview.PickOn("doc:2"));
    }

    /// <summary>Review round 1: a pick is forgotten when its check is cancelled or fails; nothing applies it later.</summary>
    [Fact]
    public void A_forgotten_pick_opens_nothing()
    {
        var preview = new CheckPreview();
        preview.Began("doc:1");
        preview.Pick(Schematic);
        preview.Forget();
        Assert.False(preview.WaitsFor("doc:1"));
        Assert.Null(preview.OpensOn("doc:1", hasTopics: true, zoningOnly: false));
        Assert.Null(preview.PickOn("doc:1"));
    }

    /// <summary>Review round 4: a check that ends with nothing sent (a fact still missing) never shows results, so the pick
    /// made while it read waits for nothing; the next check begins without it, and the add-in forgets it at that end.</summary>
    [Fact]
    public void A_pick_from_a_check_that_sent_nothing_never_reaches_the_next_check()
    {
        var preview = new CheckPreview();
        preview.Began("doc:1");
        preview.Pick(Schematic);
        preview.Ended();                                                 // nothing sent: the Setup form shown again
        preview.Began("doc:1");                                          // the project's next check
        Assert.False(preview.WaitsFor("doc:1"));
        Assert.Null(preview.OpensOn("doc:1", hasTopics: true, zoningOnly: false));
        Assert.Null(preview.PickOn("doc:1"));
        // and the add-in forgets it where the check ends with nothing sent (both ways: the Setup form first, or nothing
        // sent after the read), before the form is shown again
        var project = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "CheckProject.cs"))
                          .Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(project,
            @"var shown = CheckRun\.Flow\.NothingSent\(check\.Ticket\);(?:\n\s*//[^\n]*)*\n\s*if \(shown\)\n\s*\{\n\s*ResultsPane\.NothingSent\(\);").Count);
    }

    /// <summary>Review round 4: what the Setup form's scroll holds. Save leaves the form on its Codes tab (GOD-6) and starts
    /// the check, whose card decision 3 shows: both, the card over the codes; on another tab the card in the form's
    /// place; no card, the Codes tab still in view and any other tab hidden under the progress; no check, the form.</summary>
    [Fact]
    public void While_it_checks_the_form_holds_the_card_and_on_the_codes_tab_the_codes_too()
    {
        Assert.Equal(SetupHolds.CardOverCodes, CheckPreview.Holds(running: true, card: true, codesTab: true));
        Assert.Equal(SetupHolds.Card, CheckPreview.Holds(running: true, card: true, codesTab: false));
        Assert.Equal(SetupHolds.Form, CheckPreview.Holds(running: true, card: false, codesTab: true));
        Assert.Equal(SetupHolds.Form, CheckPreview.Holds(running: true, card: false, codesTab: false));     // GOD-7: in view
        Assert.Equal(SetupHolds.Form, CheckPreview.Holds(running: false, card: true, codesTab: true));
        Assert.Equal(SetupHolds.Form, CheckPreview.Holds(running: false, card: false, codesTab: false));
    }
}
