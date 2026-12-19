using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Check on a project not set up goes straight to Project details, with no progress drawn first (Ben, 2026-12-19:
/// "Reading the model..." flashed for a second, then Project details). The gate is decided from Project Information
/// alone (SetupGate.ShowBeforeRead) before the check starts, and only where the full gate, read after the model, would
/// show the form too: never a set-up project held back.</summary>
public sealed class BeforeReadGateTests
{
    private static MarkValue Text(string v) => new(true, Text: v);

    private const string Address = "108 E Green St, Ithaca, NY 14850";

    /// <summary>The five facts with a value each (the district among them).</summary>
    private static Dictionary<Guid, MarkValue> AllFive() => new()
    {
        [Marks.Zone.Guid] = Text("R-3a"),
        [Marks.Use.Guid] = Text("multiple_family"),
        [Marks.OccupancyGroups.Guid] = Text("R-2"),
        [Marks.StoriesAboveGradePlane.Guid] = new(true, Integer: 3),
        [Marks.SprinklerSystem.Guid] = Text("NFPA 13R"),
        [Marks.ProjectWork.Guid] = Text("New"),
    };

    private static readonly PlaceOptions Options = new(
        ["R-1b", "R-3a"],
        [("one_family_detached", "One-family dwelling, detached"), ("multiple_family", "Multiple family dwelling")],
        new Dictionary<string, IReadOnlyList<UseChoice>>())
    {
        BuildingCodeUses = ["multiple_family"], Place = PlaceInfo.Ithaca,
    };

    [Fact]
    public void A_project_never_set_up_opens_Project_details_before_any_progress()
    {
        // no Gordium mark at all, and Revit's Project Address blank: the address and the four facts every place asks
        var none = new Dictionary<Guid, MarkValue>();
        Assert.Equal([Marks.Address.Name, Marks.Use.Name, Marks.OccupancyGroups.Name, Marks.StoriesAboveGradePlane.Name,
                      Marks.SprinklerSystem.Name, Marks.ProjectWork.Name],
                     SetupGate.NeededBeforeRead(none, null));
        Assert.True(SetupGate.ShowBeforeRead(none, null, null));
        // "Check now anyway" never skips a missing address (it decides the place), as the full gate
        Assert.True(SetupGate.ShowBeforeRead(none, null, SetupGate.NeededBeforeRead(none, null)));
        // with the address given, "anyway" for exactly what is missing starts the check, as the full gate does
        var addressed = new Dictionary<Guid, MarkValue> { [Marks.Address.Guid] = Text(Address) };
        Assert.False(SetupGate.ShowBeforeRead(addressed, null, SetupGate.NeededBeforeRead(addressed, null)));
    }

    [Fact]
    public void A_project_set_up_starts_its_check_at_once()
    {
        // the five facts and the address, typed in Gordium's mark or in Revit's own Project Address: nothing asked first
        var marks = AllFive();
        Assert.Empty(SetupGate.NeededBeforeRead(marks, Address));
        Assert.False(SetupGate.ShowBeforeRead(marks, Address, null));
        marks[Marks.Address.Guid] = Text(Address);
        Assert.False(SetupGate.ShowBeforeRead(marks, null, null));
        // the district alone missing: never decided here (a place without Gordium's zoning never asks it): the full gate's
        marks.Remove(Marks.Zone.Guid);
        Assert.False(SetupGate.ShowBeforeRead(marks, null, null));
        // Revit's placeholder is no address
        Assert.True(SetupGate.ShowBeforeRead(AllFive(), "Enter address here", null));
        Assert.Equal([Marks.Address.Name], SetupGate.NeededBeforeRead(AllFive(), "  "));
    }

    /// <summary>What it finds is always part of what the full gate finds once the model is read: so it shows the form only
    /// where the check would have shown it anyway (never a false hold on a project set up).</summary>
    [Fact]
    public void What_it_needs_is_always_part_of_what_the_full_gate_needs()
    {
        var cases = new List<(Dictionary<Guid, MarkValue> Marks, string? Address)>
        {
            (new(), null),
            (new(), Address),
            (AllFive(), null),
            (AllFive(), Address),
        };
        foreach (var m in SetupFacts.Required)
        {
            var one = AllFive();
            one.Remove(m.Guid);
            cases.Add((one, Address));
            cases.Add((new Dictionary<Guid, MarkValue> { [m.Guid] = AllFive()[m.Guid] }, Address));
            // a value held but empty (HasValue false): unset for both
            var empty = AllFive();
            empty[m.Guid] = new MarkValue(false);
            cases.Add((empty, Address));
        }
        foreach (var (marks, address) in cases)
        {
            var model = new RevitModel { Document = "x.rvt", Marked = [], ProjectMarks = marks, ProjectAddress = address };
            var full = SetupScreen.Build(model, [], Options).Needed;
            var before = SetupGate.NeededBeforeRead(marks, address);
            Assert.All(before, n => Assert.Contains(n, full));
            if (SetupGate.ShowBeforeRead(marks, address, null))
                Assert.Equal(SetupStep.Show, SetupGate.Decide(full, null));
        }
    }

    /// <summary>The add-in asks it before the check starts (before CheckRun.Start draws "Reading the model..."), never
    /// while a check runs; the first-time screen draws no progress, and its button opens Project details.</summary>
    [Fact]
    public void Check_decides_it_before_the_check_starts()
    {
        var src = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "CheckProject.cs"));
        var check = src[src.IndexOf("internal static (Result Result, string? Why) Check(UIApplication ui, bool again = false)", StringComparison.Ordinal)..];
        var gate = check.IndexOf("!running && SetupRun.ShowBeforeRead(doc)", StringComparison.Ordinal);
        var first = check.IndexOf("ResultsPane.FirstTime(ui, doc);", StringComparison.Ordinal);
        var start = check.IndexOf("CheckRun.Start(ui, doc)", StringComparison.Ordinal);
        Assert.True(gate > 0 && first > gate && start > first, "the gate is decided, and the first-time screen shown, before a check starts");
        var open = src[src.IndexOf("internal static (Result Result, string? Why) OpenDetails(", StringComparison.Ordinal)..];
        open = open[..open.IndexOf("/// <summary>", StringComparison.Ordinal)];
        Assert.Contains("SetupRun.Show(ui, doc, setup);", open, StringComparison.Ordinal);
        foreach (var progress in new[] { "ResultsPane.Reading(", "CheckRun.Start(", "Progress(" })
            Assert.DoesNotContain(progress, open, StringComparison.Ordinal);
        var pane = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsPane.cs"));
        var firstTime = pane[pane.IndexOf("internal static void FirstTime(UIApplication ui, Document doc)", StringComparison.Ordinal)..];
        firstTime = firstTime[..firstTime.IndexOf("/// <summary>", StringComparison.Ordinal)];
        Assert.Contains("CheckProjectCommand.OpenDetails(app, doc)", firstTime, StringComparison.Ordinal);
        Assert.Contains("ui.GetDockablePane(Id).Show();", firstTime, StringComparison.Ordinal);   // a pane closed with its X reopens
        Assert.DoesNotContain("Progress(", firstTime, StringComparison.Ordinal);
        // its words, as Ben approved them
        Assert.Equal("Before the first check, Gordium needs this project's details: address, codes, rooms, a few facts. About 2 minutes.",
                     PaneWords.FirstTimeWords);
        Assert.Equal("Fill in project details", PaneWords.FirstTimeButton);
    }
}
