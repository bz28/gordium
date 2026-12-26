using System.Text.Json.Nodes;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Live session 19 of #750 (GOD-264): on a real model Setup sent the worker no rooms (its model has the marks,
/// never the inside), so the rooms' unit marks never raised the card and the stamp's key never matched the check's.
/// Here Setup's request is built from the model as Setup holds it (<see cref="GroupsShown.SetupModel"/>: the marks, the
/// worksets and the links), the check's from the whole model as the check reads it (InteriorReader.Read), and the real
/// worker answers both: the card from unit marks alone, and the same key.</summary>
public sealed class GroupsShownWorkerTests(RealWorker worker) : IClassFixture<RealWorker>
{
    /// <summary>The ranch house stated Group R-3, its rooms marked as three dwelling units (one level), no dwelling-unit
    /// count stated: the unit marks alone contradict the group (BCNYS 310.4: at most two).</summary>
    private static RevitModel ThreeUnits()
    {
        var model = FakeHouse.Draw("1_ranch_compliant").Model();
        var rooms = model.Interior!.Rooms.Select(r => r.UniqueId).ToList();
        var marked = model.Marked.Select(e =>
        {
            var at = rooms.IndexOf(e.UniqueId);
            if (at < 0)
                return e;
            var marks = new Dictionary<Guid, MarkValue>(e.Instance) { [Marks.RoomUnit.Guid] = new(true, Text: "Unit " + "ABC"[at % 3]) };
            return e with { Instance = marks };
        }).ToList();
        var project = new Dictionary<Guid, MarkValue>(model.ProjectMarks) { [Marks.OccupancyGroups.Guid] = new(true, Text: "R-3") };
        project.Remove(Marks.DwellingUnits.Guid);
        return model with { Marked = marked, ProjectMarks = project };
    }

    private async Task<GroupsContradiction?> Card(JsonObject interior, JsonObject facts)
    {
        var w = await worker.RunningAsync();
        var answer = await w.ModelShowsAsync(interior, facts, TimeSpan.FromSeconds(60));
        return answer.Result.TryGetProperty("shown", out var shown) ? GroupsContradiction.Parse(shown) : null;
    }

    [Fact]
    public async Task Setups_card_comes_from_unit_marks_alone_and_its_key_is_the_checks_own()
    {
        var model = ThreeUnits();
        Assert.True(model.Interior!.Rooms.Count >= 3);
        // the check's request, as ProjectCheck builds it: the lot facts, the inside read, the building block in it
        var facts = ProjectFacts.Read(model, null).Facts.DeepClone().AsObject();
        var inside = InteriorReader.Read(model).Interior;
        if (BuildingFacts.Read(model).Building is { } building)
            inside["building"] = building.DeepClone();
        // Setup's, from the model as Setup reads it: the marks, the worksets and the links, no inside
        var setupModel = GroupsShown.SetupModel(model with { Interior = null }, model.UserWorksets, model.Interior.Links);
        var (setupFacts, setupInterior) = GroupsShown.Request(setupModel, null);
        Assert.True(setupInterior["rooms"]!.AsArray().Count >= 3, setupInterior.ToJsonString());

        var check = await Card(inside, facts);
        var setup = await Card(setupInterior, setupFacts);
        Assert.NotNull(check);
        Assert.NotNull(setup);                                // from the unit marks alone: no dwelling units stated
        Assert.Contains(setup!.Conflicts, c => c.Headline.Contains("unit marks", StringComparison.Ordinal));
        Assert.Equal(check!.Key, setup.Key);
        Assert.Equal(check.Conflicts.Select(c => c.Headline), setup.Conflicts.Select(c => c.Headline));
    }

    [Fact]
    public void Save_and_check_waits_for_the_groups_answer_unless_it_came_or_failed()
    {
        Assert.True(GroupsShown.Waiting("req", null, null));
        Assert.True(GroupsShown.Waiting("req", "older", "other"));
        Assert.False(GroupsShown.Waiting("req", "req", null));       // answered: checks, or shows the card
        Assert.False(GroupsShown.Waiting("req", null, "req"));       // the worker couldn't say: checks (the check holds)
        Assert.False(GroupsShown.Waiting(null, null, null));         // no model read
        var flow = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "SetupFlow.cs"))
            .Replace("\r\n", "\n", StringComparison.Ordinal);
        // Save and check's check goes through the wait, and the answer resumes it
        var saved = flow[flow.IndexOf("private static void CheckSaved(", StringComparison.Ordinal)..];
        Assert.True(saved.IndexOf("GroupsShown.Waiting(", StringComparison.Ordinal) < saved.IndexOf("CheckRun.Start(", StringComparison.Ordinal));
        Assert.Contains("CheckSaved(ui, doc, told, said, whole, warning);", flow, StringComparison.Ordinal);
        Assert.Contains("ResumeAfterShown();", flow, StringComparison.Ordinal);
        // a check begun meanwhile: the waiting one dropped unsaid, never CheckAsked's "Nothing was written" after Save wrote
        var resume = flow[flow.IndexOf("private static void ResumeAfterShown(", StringComparison.Ordinal)..];
        Assert.Contains("if (ResultsPane.CheckRunning() || !ResultsPane.CheckAsked())", resume[..resume.IndexOf("ResultsPane.Post(", StringComparison.Ordinal)], StringComparison.Ordinal);
    }

    [Fact]
    public void A_confirmed_card_with_a_fact_it_reads_unsaved_says_save_to_see()
    {
        var draft = new SetupDraft();
        Assert.False(GroupsContradiction.Unsaved(draft));
        draft.Choose(Marks.DwellingUnits, "13");
        Assert.True(GroupsContradiction.Unsaved(draft));
        var ui = Env.SetupUi;
        var confirmed = ui[ui.IndexOf("if (c.Confirmed)", StringComparison.Ordinal)..];
        confirmed = confirmed[..confirmed.IndexOf("return card;", StringComparison.Ordinal)];
        Assert.Contains("GroupsContradiction.Unsaved(_draft)", confirmed, StringComparison.Ordinal);
        Assert.Contains("GroupsContradiction.AfterSave", confirmed, StringComparison.Ordinal);
    }

    [Fact]
    public void Fix_its_hover_names_the_field_it_opens()
    {
        Assert.StartsWith("Opens the occupancy groups' list above (Gordium: Occupancy groups)", GroupsContradiction.FixOpens, StringComparison.Ordinal);
        var c = new GroupsContradiction("h", [new("h", "why", "correct Gordium: Occupancy groups or Gordium: Dwelling units")], ["R-3"],
                                        true, "risk", "k", "gordium.groups_confirmed/1", null, null, false);
        var tip = GroupsContradiction.FixTip(c);
        Assert.StartsWith(GroupsContradiction.FixOpens, tip, StringComparison.Ordinal);
        Assert.EndsWith(": correct Gordium: Occupancy groups or Gordium: Dwelling units.", tip, StringComparison.Ordinal);
        Assert.DoesNotContain("correct correct", tip, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("the other fact", tip, StringComparison.Ordinal);
        // Fix it opens the groups' list (as a click on its box), never only a focus sent into the closed list (live session 19)
        var ui = Env.SetupUi;
        Assert.Contains("fix.Click += (_, _) => OpenGroups(groups);", ui, StringComparison.Ordinal);
        var body = ui[ui.IndexOf("internal static void OpenGroups(", StringComparison.Ordinal)..];
        body = body[..body.IndexOf("private static ClickToggle? GroupsBox(", StringComparison.Ordinal)];
        Assert.Contains("box.BringIntoView();", body, StringComparison.Ordinal);
        Assert.True(body.IndexOf("if (box.IsChecked != true)", StringComparison.Ordinal) is var guard and >= 0
                    && body.IndexOf("box.Press();", StringComparison.Ordinal) > guard, body);
    }
}
