using System.Text.Json;
using System.Text.Json.Nodes;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>GOD-264: stated facts that contradict the stated occupancy groups are asked in Setup before any check. The
/// card is the worker's model_shows answer (design_checker/code_scope.py contradiction) in the checker's own words; Check
/// project waits while it stands unanswered; "Check as stated" writes the stamp the checker reads (who, the day, its
/// key). Expected values typed from the issue and the checker's answer shape, never from the code under test.</summary>
public sealed class GroupsConfirmationTests
{
    private const string Headline = "Correct the occupancy groups or the dwelling units: they disagree";
    private const string Why = "Group R-3 is stated, but 4 dwelling units are stated on the lot, its only primary building: a " +
                               "building with more than two dwelling units is Group R-2 (BCNYS 310.3); Group R-3 holds at most two (BCNYS 310.4)";
    private const string Risk = "Gordium will check it by Group R-3's rules under the Building Code, not by Group R-2's, which a " +
                                "building of more than two dwelling units is (BCNYS 310.3).";

    /// <summary>A model_shows answer's <c>shown</c> object, as the worker sends it.</summary>
    private static JsonElement Shown(bool confirmable = true, string? by = null, bool lapsed = false, bool none = false, bool sure = true)
    {
        var c = new JsonObject
        {
            ["headline"] = Headline,
            ["conflicts"] = new JsonArray(new JsonObject
            {
                ["headline"] = Headline, ["why"] = Why,
                ["ask"] = "correct Gordium: Occupancy groups or Gordium: Dwelling units", ["cites"] = new JsonArray(),
                ["sure"] = sure,
            }),
            ["groups"] = confirmable ? new JsonArray("R-3") : null, ["confirmable"] = confirmable,
            ["risk"] = confirmable ? Risk : null, ["key"] = confirmable ? "de69aa0bf447aa68" : null,
            ["format"] = "gordium.groups_confirmed/1", ["mark"] = "Gordium: Groups confirmed as stated",
            ["confirmed"] = by is null ? null : new JsonObject { ["by"] = by, ["at"] = "2026-12-26" },
            ["stamp_lapsed"] = lapsed,
        };
        var shown = new JsonObject { ["features"] = new JsonObject() };
        if (!none)
            shown["contradiction"] = c;
        return JsonDocument.Parse(shown.ToJsonString()).RootElement;
    }

    [Fact]
    public void The_card_is_the_checkers_answer_in_its_own_words()
    {
        var c = GroupsContradiction.Parse(Shown())!;
        Assert.Equal(Headline, c.Headline);
        Assert.Equal(Why, Assert.Single(c.Conflicts).Why);
        Assert.Equal(Risk, c.Risk);
        Assert.Equal(["R-3"], c.Groups);
        Assert.True(c.Confirmable);
        Assert.False(c.Confirmed);
        Assert.Null(c.ConfirmedLine);
        Assert.Equal("Fix it", GroupsContradiction.FixWords);
        Assert.Equal("Check as stated", GroupsContradiction.CheckWords);
        Assert.Contains("correct Gordium: Occupancy groups or Gordium: Dwelling units", GroupsContradiction.FixTip(c));
    }

    [Fact]
    public void None_or_an_answer_that_cant_be_read_asks_nothing()
    {
        Assert.Null(GroupsContradiction.Parse(Shown(none: true)));
        Assert.Null(GroupsContradiction.Parse(JsonDocument.Parse("""{"contradiction": {"headline": 3}}""").RootElement));
        Assert.Null(GroupsContradiction.Parse(JsonDocument.Parse("""{"contradiction": {"conflicts": [], "confirmable": true, "format": "x"}}""").RootElement));
        // confirmable with no key: nothing the stamp could carry, so nothing asked
        Assert.Null(GroupsContradiction.Parse(JsonDocument.Parse(
            """{"contradiction": {"conflicts": [{"headline": "h", "why": "w"}], "confirmable": true, "groups": ["R-3"], "format": "f"}}""").RootElement));
    }

    [Fact]
    public void Check_as_stated_writes_who_the_day_and_the_checkers_key()
    {
        var c = GroupsContradiction.Parse(Shown())!;
        var write = c.Write("  Ben   Zhao ", new DateTime(2026, 12, 26))!;
        Assert.Equal(Marks.GroupsConfirmed, write.Mark);
        Assert.Equal(SetupFacts.ProjectInformation, write.Element);
        var stamp = JsonNode.Parse(write.Value.Text!)!.AsObject();
        Assert.Equal("gordium.groups_confirmed/1", (string?)stamp["format"]);
        Assert.Equal("de69aa0bf447aa68", (string?)stamp["key"]);
        Assert.Equal("R-3", (string?)stamp["groups"]![0]);
        Assert.Equal("Ben Zhao", (string?)stamp["by"]);
        Assert.Equal("2026-12-26", (string?)stamp["at"]);
        // given against exactly the holds the card showed (the checker honours it only while every hold is one of them)
        Assert.Equal([Headline], stamp["against"]!.AsArray().Select(x => (string?)x));
        // a Revit with no user name set: said so, never blank (the checker refuses a stamp with no one)
        Assert.Equal("a Revit user (no user name set)", (string?)JsonNode.Parse(c.Stamp("", "2026-12-26")!)!["by"]);
    }

    [Fact]
    public void With_no_groups_stated_nothing_can_be_confirmed()
    {
        var c = GroupsContradiction.Parse(Shown(confirmable: false))!;
        Assert.False(c.Confirmable);
        Assert.Null(c.Stamp("Ben Zhao", "2026-12-26"));
        Assert.Null(c.Write("Ben Zhao", new DateTime(2026, 12, 26)));
    }

    [Fact]
    public void Confirmed_the_card_says_who_and_when()
    {
        var c = GroupsContradiction.Parse(Shown(by: "Ben Zhao"))!;
        Assert.True(c.Confirmed);
        Assert.Equal("Checked as Group R-3, as Ben Zhao confirmed on 2026-12-26.", c.ConfirmedLine);
        Assert.True(GroupsContradiction.Parse(Shown(lapsed: true))!.StampLapsed);
    }

    private static MarkValue Text(string s) => new(true, Text: s);

    private static readonly PlaceOptions Options = new(
        ["R-3a"], [("multiple_family", "Multiple family dwelling")], new Dictionary<string, IReadOnlyList<UseChoice>>())
    {
        BuildingCodeUses = ["multiple_family"],
    };

    private static RevitModel Model(string? stamp = null) =>
        new()
        {
            Document = "x.rvt",
            ProjectAddress = TestPlaces.IthacaAddress,
            ProjectMarks = TestPlaces.Placed(new Dictionary<Guid, MarkValue>
            {
                [Marks.Zone.Guid] = Text("R-3a"), [Marks.Use.Guid] = Text("multiple_family"),
                [Marks.StoriesAboveGradePlane.Guid] = new(true, 2), [Marks.SprinklerSystem.Guid] = Text("None"),
                [Marks.ProjectWork.Guid] = Text("New building"), [Marks.OccupancyGroups.Guid] = Text("R-3"),
                [Marks.GroupsSetForUse.Guid] = Text("multiple_family"), [Marks.DwellingUnits.Guid] = new(true, 4),
                [Marks.GroupsConfirmed.Guid] = stamp is null ? new(false) : Text(stamp),
            }),
        };

    private static SetupTask GroupsStep(SetupScreen s) => s.Steps.Single(t => t.Field?.Mark == Marks.OccupancyGroups);

    [Fact]
    public void Unanswered_check_project_waits_and_never_sends_it_anyway()
    {
        var built = SetupScreen.Build(Model(), [], Options);
        Assert.DoesNotContain(SetupScreen.ContradictionKey, built.Needed);      // not known yet: nothing waits on it
        var s = SetupScreen.WithContradiction(built, null, GroupsContradiction.Parse(Shown()));
        Assert.Contains(SetupScreen.ContradictionKey, s.Needed);
        Assert.True(SetupGate.NeverSent(s.Needed));
        Assert.False(GroupsStep(s).Done);
        Assert.True(GroupsStep(s).ToConfirm);
        Assert.False(SetupSteps.ZoningOnly(s, null));
    }

    [Fact]
    public void Confirmed_nothing_waits()
    {
        var s = SetupScreen.WithContradiction(SetupScreen.Build(Model(), [], Options), null,
                                              GroupsContradiction.Parse(Shown(by: "Ben Zhao")));
        Assert.DoesNotContain(SetupScreen.ContradictionKey, s.Needed);
        Assert.True(GroupsStep(s).Done);
    }

    [Fact]
    public void With_no_groups_stated_check_project_shows_the_card_but_anyway_still_checks()
    {
        var s = SetupScreen.WithContradiction(SetupScreen.Build(Model(), [], Options), null,
                                              GroupsContradiction.Parse(Shown(confirmable: false)));
        Assert.Contains(SetupScreen.ContradictionFixKey, s.Needed);
        Assert.False(SetupGate.NeverSent(s.Needed));
    }

    [Fact]
    public void A_fact_it_reads_chosen_and_not_saved_waits_for_save_instead()
    {
        var draft = new SetupDraft();
        draft.Choose(Marks.DwellingUnits, "2");
        var s = SetupScreen.WithContradiction(SetupScreen.Build(Model(), [], Options, draft), draft,
                                              GroupsContradiction.Parse(Shown()));
        Assert.False(GroupsContradiction.Open(s, draft));
        Assert.DoesNotContain(SetupScreen.ContradictionKey, s.Needed);
    }

    [Fact]
    public void The_stamp_held_is_sent_as_it_is_for_the_checker_to_match()
    {
        const string stamp = """{"format":"gordium.groups_confirmed/1","key":"k","groups":["R-3"],"by":"B","at":"2026-12-26"}""";
        Assert.Equal(stamp, (string?)BuildingFacts.Read(Model(stamp)).Building!["groups_confirmed"]);
        Assert.False(BuildingFacts.Read(Model()).Building!.ContainsKey("groups_confirmed"));
        // never a fact of the form's, nor one every project is asked
        Assert.DoesNotContain(Marks.GroupsConfirmed, Marks.All);
    }

    [Fact]
    public void The_request_is_the_checks_facts_and_building_and_each_rooms_marks()
    {
        var (facts, interior) = GroupsShown.Request(Model(), null);
        Assert.Equal("multiple_family", (string?)facts["use"]);
        Assert.Equal("R-3", (string?)interior["building"]!["occupancy_groups"]![0]);
        Assert.Equal("gordium.interior/1", (string?)interior["format"]);
        Assert.NotNull(interior["rooms"]);
        // the same request gives the same fingerprint; a fact changed, another
        var again = GroupsShown.Request(Model(), null);
        Assert.Equal(GroupsShown.Fingerprint(facts, interior), GroupsShown.Fingerprint(again.Facts, again.Interior));
        var other = GroupsShown.Request(Model("x"), null);
        Assert.NotEqual(GroupsShown.Fingerprint(facts, interior), GroupsShown.Fingerprint(other.Facts, other.Interior));
    }
    /// <summary>Coordinator, 2026-12-26: Setup's request names each room's level exactly as the check's description does
    /// (Room.Level.UniqueId, never its name), with the same unit, use and function marks, so the key model_shows gives in
    /// Setup is the check's own: a model whose level names aren't its ids (two levels, a unit named on each) and an
    /// unplaced room, its level still sent as the check sends it.</summary>
    [Fact]
    public void Setups_rooms_carry_the_checks_own_levels_and_marks()
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        var model = house.Model();
        var levels = new[] { new LevelRecord("lvl-a-uid", "Level 1", 0), new LevelRecord("lvl-b-uid", "Level 2", 10) };
        var records = model.Interior!.Rooms.Select((r, i) => r with { LevelId = levels[i % 2].UniqueId, Level = levels[i % 2].Name }).ToList();
        var marked = model.Marked.Select(e =>
        {
            var at = records.FindIndex(r => r.UniqueId == e.UniqueId);
            if (at < 0)
                return e;
            var marks = new Dictionary<Guid, MarkValue>(e.Instance) { [Marks.RoomUnit.Guid] = new(true, Text: at < 2 ? "Unit A" : "Unit B") };
            return e with
            {
                LevelId = records[at].LevelId, LevelName = records[at].Level, Instance = marks,
                Placement = at == 0 ? RoomPlacement.Unplaced : e.Placement,
            };
        }).ToList();
        model = model with { Marked = marked, Interior = model.Interior with { Rooms = records, Levels = levels } };

        static Dictionary<string, string> Seen(JsonArray rooms) => rooms.Select(r => r!.AsObject()).ToDictionary(
            r => r["id"]!.GetValue<string>(),
            r => string.Join("|", new[] { "level", "unit", "use", "function" }.Select(k => r[k]?.ToJsonString() ?? "-")));
        var check = Seen(InteriorReader.Read(model).Interior["rooms"]!.AsArray());
        // Setup's model as Setup holds it: the marks, the worksets and the links, never the inside (live session 19)
        var setup = Seen(GroupsShown.Rooms(GroupsShown.SetupModel(model with { Interior = null }, model.UserWorksets, model.Interior!.Links)));
        Assert.True(check.Count >= 2 && check.Values.All(v => v.Contains("-uid", StringComparison.Ordinal)), string.Join("; ", check));
        Assert.Equal(check, setup);
    }
    /// <summary>Review round 2 of #750: a hold only a tall building gives (Setup can't count the drawn stories) is shown
    /// and can be confirmed, but Check project never waits on it, and the card says why.</summary>
    [Fact]
    public void A_hold_not_sure_whatever_the_stories_is_shown_but_never_waited_on()
    {
        var c = GroupsContradiction.Parse(Shown(sure: false))!;
        Assert.False(Assert.Single(c.Conflicts).Sure);
        var s = SetupScreen.WithContradiction(SetupScreen.Build(Model(), [], Options), null, c);
        Assert.True(GroupsContradiction.Open(s, null));
        Assert.False(GroupsContradiction.Waits(s, null));
        Assert.DoesNotContain(SetupScreen.ContradictionKey, s.Needed);
        Assert.Contains("stories above grade plane", GroupsContradiction.OnStories, StringComparison.Ordinal);
        // never a button's name the pane doesn't have (review round 3 of #750: there is no "Check project" button)
        foreach (var words in new[] { GroupsContradiction.OnStories, GroupsContradiction.CheckTip, GroupsContradiction.Lapsed,
                                      GroupsContradiction.AfterSave, GroupsContradiction.NotConfirmable })
            Assert.DoesNotContain("Check project", words, StringComparison.Ordinal);
        Assert.True(GroupsContradiction.Parse(Shown())!.Conflicts.Single().Sure);     // sure by default, and waited on
    }
}
