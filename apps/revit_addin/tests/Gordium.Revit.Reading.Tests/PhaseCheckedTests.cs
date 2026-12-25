using System.Text;
using System.Text.Json;
using Gordium.Revit.Reading;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>
/// The phase checked (PhaseChecked): the proposed building, never simply the last phase. The pattern is the live eval's
/// Auburn model (2026-12-08): phases Existing, New Construction and an empty Project Completion, 15 Rooms in Existing
/// and 6 in New Construction, none in Project Completion; the last phase was checked, so no room was read at all.
/// </summary>
public class PhaseCheckedTests
{
    private static readonly string[] Three = ["p-existing", "p-new", "p-completion"];
    private static readonly string[] Names = ["Existing", "New Construction", "Project Completion"];

    [Fact]
    public void An_empty_last_phase_checks_the_last_phase_anything_is_built_in()
    {
        // Auburn: the walls built in Existing and New Construction, nothing in Project Completion
        var (id, why) = PhaseChecked.Decide(Three, Names, built: true, lastBuilt: "p-new",
                                            roomPhases: ["p-existing", "p-existing", "p-new"]);
        Assert.Equal("p-new", id);
        Assert.Equal("the last phase anything is built or demolished in: nothing is in \"Project Completion\"", why);
    }

    [Fact]
    public void A_last_phase_with_work_in_it_is_checked_whatever_phase_the_rooms_are_in()
    {
        // a wall demolished in the last phase: the building there isn't New Construction's, so its Rooms aren't read
        Assert.Equal(("p-completion", "the last phase"),
                     PhaseChecked.Decide(Three, Names, true, "p-completion", ["p-new", "p-existing"]));
    }

    [Fact]
    public void Rooms_in_an_empty_phase_after_the_last_built_one_are_the_proposed_rooms()
    {
        // walls in New Construction, the Rooms placed in Project Completion (nothing built there): the same building
        Assert.Equal(("p-completion", "the last phase"), PhaseChecked.Decide(Three, Names, true, "p-new", ["p-completion"]));
        // four phases, the Rooms in the third, the fourth empty too
        string[] four = ["a", "b", "c", "d"];
        var (id, why) = PhaseChecked.Decide(four, ["A", "B", "C", "D"], true, "b", ["a", "c"]);
        Assert.Equal("c", id);
        Assert.Equal("the last phase with Rooms: nothing is built or demolished after \"B\"", why);
    }

    [Fact]
    public void Rooms_only_in_an_earlier_phase_are_never_the_proposed_ones()
    {
        // the Rooms all in Existing (the house as it was), the work in New Construction: New Construction is checked,
        // and its areas with no Room are spaces whose use isn't known (never the Existing Rooms' uses)
        Assert.Equal("p-new", PhaseChecked.Decide(Three, Names, true, "p-new", ["p-existing"]).Id);
    }

    [Fact]
    public void Where_Revit_couldnt_tell_the_last_phase_is_checked_as_before()
    {
        Assert.Equal(("p-completion", "the last phase"), PhaseChecked.Decide(Three, Names, false, null, ["p-new"]));
        // a phase the document doesn't list: not taken
        Assert.Equal(("p-completion", "the last phase"), PhaseChecked.Decide(Three, Names, true, "gone", ["p-new"]));
    }

    [Fact]
    public void Nothing_built_anywhere_checks_the_first_phase_or_the_last_holding_rooms()
    {
        Assert.Equal(("p-existing", "nothing is built or demolished in any phase: the first phase"),
                     PhaseChecked.Decide(Three, Names, true, null, []));
        Assert.Equal(("p-new", "the last phase with Rooms: nothing is built or demolished in any phase"),
                     PhaseChecked.Decide(Three, Names, true, null, ["p-new", null]));
        Assert.Equal((null, null), PhaseChecked.Decide([], [], true, null, []));
    }

    [Fact]
    public void A_model_read_without_the_rule_checks_its_last_phase()
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        Assert.Equal(FakeHouse.LastPhase, PhaseChecked.Of(house.Model()));
        Assert.Equal("phase-1", PhaseChecked.Of(house.Model() with { PhaseChecked = "phase-1" }));
        Assert.Equal(FakeHouse.LastPhase, PhaseChecked.Of(house.Model() with { PhaseChecked = "not-a-phase" }));
    }

    /// <summary>The house with its Rooms in the earlier phase, as Auburn's New Construction ones are against its last.</summary>
    private static FakeHouse EarlierRooms()
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        for (var i = 0; i < house.Marked.Count; i++)
            if (MarkReading.KindOf(house.Marked[i]) == MarkedKind.Room)
                house.Marked[i] = house.Marked[i] with { PhaseCreated = "phase-1" };
        return house;
    }

    [Fact]
    public void The_rooms_of_the_phase_checked_are_read()
    {
        var house = EarlierRooms();
        var named = house.Model() with { PhaseNames = ["New Construction", "Project Completion"] };
        // the last phase checked: no room read, and why (the eval's Auburn before this rule)
        Assert.Null(InteriorReader.Read(named).Interior["rooms"]);
        // the phase checked the one holding the Rooms: every Room read, and none left out
        var read = InteriorReader.Read(named with
        {
            PhaseChecked = "phase-1",
            PhaseCheckedWhy = "the last phase anything is built or demolished in: nothing is in \"Project Completion\"",
        });
        var rooms = house.Marked.Count(e => MarkReading.KindOf(e) == MarkedKind.Room);
        Assert.Equal(rooms, read.Interior["rooms"]!.AsArray().Count);
        Assert.Empty(read.RoomsNotRead);
        Assert.Null(read.Interior["rooms_not_read"]);
        // and the marking list lists them as rooms of the design
        Assert.Equal(rooms, MarkReading.InDesign(named with { PhaseChecked = "phase-1" }).Count(e => MarkReading.KindOf(e) == MarkedKind.Room));
    }

    [Fact]
    public void Rooms_of_another_phase_than_the_one_checked_are_named_with_why()
    {
        // the Rooms in the last phase, the phase checked the first (a made case: Rooms after the phase checked never
        // happen under the rule, but the words name the phase checked, never "the last", and why it is that one)
        var house = FakeHouse.Draw("1_ranch_compliant");
        var model = house.Model() with
        {
            PhaseNames = ["New Construction", "Project Completion"],
            PhaseChecked = "phase-1",
            PhaseCheckedWhy = "the last phase anything is built or demolished in: nothing is in \"Project Completion\"",
        };
        var rooms = house.Marked.Count(e => MarkReading.KindOf(e) == MarkedKind.Room);
        Assert.Equal($"No room is in the phase Gordium checks, \"New Construction\" (the last phase anything is built or demolished " +
                     $"in: nothing is in \"Project Completion\"): the model's {rooms} Rooms are in \"Project Completion\"",
                     Assert.Single(InteriorReader.Read(model).RoomsNotRead));
    }

    [Fact]
    public void The_finished_ground_is_built_in_the_last_phase_anything_is_built_in()
    {
        var model = FakeHouse.Draw("1_ranch_compliant").Model() with { Phases = ["a", "b", "c"], PhaseChecked = "c", PhaseBuiltLast = "b" };
        Assert.Equal("b", PhaseChecked.BuiltLastOf(model));                        // Rooms in an empty phase after it
        Assert.Equal("c", PhaseChecked.BuiltLastOf(model with { PhaseBuiltLast = null }));
        Assert.Equal("c", PhaseChecked.BuiltLastOf(model with { PhaseBuiltLast = "gone" }));
        // never a phase after the phase checked (a made record: nothing is built after it)
        Assert.Equal("b", PhaseChecked.BuiltLastOf(model with { PhaseChecked = "b", PhaseBuiltLast = "c" }));
    }

    [Fact]
    public void The_outside_read_names_the_same_phase_and_why()
    {
        var model = FakeHouse.Draw("1_ranch_compliant").Model() with { PhaseChecked = "phase-1", PhaseCheckedWhy = "why words" };
        Assert.Equal("phase-1", PhaseChecked.Of(model));
        Assert.Equal("why words", PhaseChecked.WhyOf(model));
        Assert.Equal("the last phase", PhaseChecked.WhyOf(model with { PhaseChecked = null }));
    }

    [Fact]
    public void The_pane_says_which_phase_was_read()
    {
        var at = new DateTime(2026, 12, 8, 14, 32, 0, DateTimeKind.Local);
        Assert.Equal("Checked 14:32 · Read the New Construction phase", PaneWords.CheckedSub(at, "New Construction"));
        Assert.Equal("Checked 14:32", PaneWords.CheckedSub(at, null));
        // a phase named "Phase 2" is never "the Phase 2 phase" (review round 2)
        Assert.Equal("Checked 14:32 · Read \"Phase 2\"", PaneWords.CheckedSub(at, "Phase 2"));
        Assert.StartsWith("Checked: \"Phase 2\" (the last phase);", ResultText.CheckedWords("Phase 2", [], null, "the last phase"), StringComparison.Ordinal);
        Assert.Equal("Checked 14:32 · Read \"Phase2\"", PaneWords.CheckedSub(at, "Phase2"));
        Assert.Equal("Checked 14:32 · Read \"New Phases 1-3\"", PaneWords.CheckedSub(at, "New Phases 1-3"));

        Assert.Equal("Checked: the New Construction phase (the last phase anything is built or demolished in: nothing is in " +
                     "\"Project Completion\"); design options: the main model (no design options).",
                     ResultText.CheckedWords("New Construction", [], null,
                                             "the last phase anything is built or demolished in: nothing is in \"Project Completion\""));
    }

    /// <summary>GOD-244: the ground read from a Toposolid is said in Details, on its own line under the phase read, and
    /// in the copied words, from the reader's words; none when no ground was read.</summary>
    [Fact]
    public void The_ground_read_from_a_toposolid_is_said_under_the_phase_read()
    {
        // the words, exact: by type and Revit's id; a topography surface by its id alone; three outcomes said
        Assert.Equal("The Toposolid (type Finished grade, id 341207) covers the lot, so it isn't counted as a possible " +
                     "building. Gordium's reading, to confirm: a podium or plinth shaped into it is neither measured nor held " +
                     "for review. Model such a part with walls, or with floors under the house's walls or roof, so it is " +
                     "measured with the building; drawn on its own and not marked (a mass, or a floor beside the house), it " +
                     "isn't measured, and the rules it could change need review.", ResultText.GroundWords(true, "Finished grade", 341207));
        Assert.StartsWith("The topography surface (id 9) covers the lot,", ResultText.GroundWords(false, null, 9), StringComparison.Ordinal);
        Assert.StartsWith("The Toposolid covers the lot,", ResultText.GroundWords(true, null, null), StringComparison.Ordinal);
        var ground = ResultText.GroundWords(true, "Finished grade", 341207);
        var plain = ResultText.CheckedWords("New Construction", [], null);
        Assert.Equal(plain + "\n" + ground, ResultText.CheckedWords("New Construction", [], null, ground: ground));
        var about = new WorkerAbout("1.3", "gordium.site/1", new string('f', 64), new Dictionary<string, string>());
        var path = Path.Combine(Env.Repo, "apps", "revit_addin", "tests", "Gordium.Revit.Reading.Tests", "answers",
                                "ithaca_106_house_check_answer.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
        var r = CheckResult.Parse(new WorkerAnswer(doc.RootElement.GetProperty("result").Clone(), about));
        Assert.EndsWith("\n" + ground, ResultRows.Build(r, "New Construction", [], null, ground: ground).Checked, StringComparison.Ordinal);
        Assert.EndsWith("\n" + ground, ResultText.Format(r, "New Construction", [], null, ground: ground).Checked, StringComparison.Ordinal);
        Assert.DoesNotContain("covers the lot", ResultRows.Build(r, "New Construction", [], null).Checked, StringComparison.Ordinal);
        Assert.DoesNotContain("covers the lot", ResultText.Format(r, "New Construction", [], null).Checked, StringComparison.Ordinal);
        // the exported summary keeps it on its own line (review round 1: a paragraph ran the two together)
        var at = new DateTime(2026, 12, 25, 9, 0, 0);
        Assert.Contains("(no design options).<br>The Toposolid (type",
                        ComplianceSummary.Html(ResultRows.Build(r, "New Construction", [], null, ground: ground), "House", at, at),
                        StringComparison.Ordinal);
    }
}
