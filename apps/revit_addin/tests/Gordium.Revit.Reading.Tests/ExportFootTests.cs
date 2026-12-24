using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Summary and Export to Excel in the results' foot (PR 7 of the architect-experience redesign, 2026-12-06): the
/// ribbon's own actions, so a stale check is refused as there; the foot says the stamp they print before the click.</summary>
public sealed class ExportFootTests
{
    [Fact]
    public void The_foot_says_partial_stale_or_every_topic()
    {
        var catalog = new CheckSetCatalog([new CheckSet("zoning", "Zoning", "x"), new CheckSet("escape_windows", "Escape windows", "y")],
                                          [new PhasePreset("schematic_design", "Schematic design", ["zoning"])]);
        CheckSetsShown Shown(CheckSetChoice c) => new(catalog, c, [], 0, [], null);
        // the Summary is stamped partial; the Excel workbook is the checker's own, every result, never said partial
        // (review round 1): its name takes no topics (ExcelExport.FileName(project, checkedAt)), and it is the file the
        // checker wrote, copied (PaneExtras: File.Copy(written, …))
        Assert.Equal("The Summary says “Partial check”: some topics are off. Excel lists every result.", PaneWords.ExportWords(Shown(CheckSetChoice.All.Pick("schematic_design")), stale: false));
        Assert.Contains("File.Copy(written, dialog.FileName, overwrite: true);",
                        File.ReadAllText(Path.Combine(Env.Repo, "apps/revit_addin/src/Gordium.Revit.Addin/PaneExtras.cs")), StringComparison.Ordinal);
        Assert.Equal("Summary and Excel list every topic.", PaneWords.ExportWords(Shown(CheckSetChoice.All), stale: false));
        // one line beside the buttons: a short label, the sentence on hover (review round 4)
        Assert.Equal("Partial check", PaneWords.ExportLabel(Shown(CheckSetChoice.All.Pick("schematic_design")), stale: false));
        Assert.Equal("", PaneWords.ExportLabel(Shown(CheckSetChoice.All), stale: false));
        Assert.Equal(PaneWords.StaleTopic, PaneWords.ExportLabel(Shown(CheckSetChoice.All), stale: true));   // the topics' own words
        // and is the topics' constant itself, never a copy of its words (review round 7: equal values alone can't tell)
        Assert.Contains("stale ? StaleTopic :", File.ReadAllText(Path.Combine(Env.Repo, "apps/revit_addin/src/Gordium.Revit.Reading/PaneWords.cs")), StringComparison.Ordinal);
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps/revit_addin/src/Gordium.Revit.Addin/ResultsView.cs"));
        Assert.Contains("said.TextWrapping = W.TextWrapping.NoWrap;", view, StringComparison.Ordinal);
        Assert.Contains("said.ToolTip = label.Length > 0 ? PaneWords.ExportWords(sets, Stale, CheckRuns) : PaneWords.FootHint;", view, StringComparison.Ordinal);
        // the Summary button's tooltip says what it prints (review round 2): never "every result" with topics off
        Assert.DoesNotContain("every result", PaneWords.SummaryTip(Shown(CheckSetChoice.All.Pick("schematic_design"))), StringComparison.Ordinal);
        Assert.StartsWith("A printable summary stamped “Partial check”", PaneWords.SummaryTip(Shown(CheckSetChoice.All.Pick("schematic_design"))), StringComparison.Ordinal);
        Assert.Equal("A printable summary of every result, with the law's words", PaneWords.SummaryTip(Shown(CheckSetChoice.All)));
        // the menu's caption says the same (review round 3 of #569: it promised every result on a partial check)
        Assert.DoesNotContain("every result", PaneWords.SummaryCaption(Shown(CheckSetChoice.All.Pick("schematic_design"))), StringComparison.Ordinal);
        Assert.Contains("Partial check", PaneWords.SummaryCaption(Shown(CheckSetChoice.All.Pick("schematic_design"))), StringComparison.Ordinal);
        Assert.StartsWith("Verdict, every result", PaneWords.SummaryCaption(Shown(CheckSetChoice.All)), StringComparison.Ordinal);
        Assert.Equal(PaneWords.SummaryCaption(null), PaneWords.SummaryCaption(Shown(CheckSetChoice.All)));
        Assert.Contains("Header = ExportHeader(PaneWords.SummaryItem, PaneWords.SummaryCaption(sets)), ToolTip = PaneWords.SummaryTip(sets)",
                        File.ReadAllText(Path.Combine(Env.Repo, "apps/revit_addin/src/Gordium.Revit.Addin/ResultsView.cs")), StringComparison.Ordinal);
        Assert.Equal("Summary and Excel list every topic.", PaneWords.ExportWords(null, stale: false));
        Assert.Equal("Summary and Excel wait for a fresh check: these results are stale.", PaneWords.ExportWords(Shown(CheckSetChoice.All), stale: true));
        // the pane's buttons run the ribbon's own actions (one path: a stale check refused as there)
        var src = Path.Combine(Env.Repo, "apps/revit_addin/src/Gordium.Revit.Addin");
        var pane = File.ReadAllText(Path.Combine(src, "ResultsPane.cs"));
        Assert.Contains("SaveSummary = () => Post(\"Summary\", _ => SaveSummaryCommand.Run())", pane, StringComparison.Ordinal);
        Assert.Contains("ExportExcel = () => Post(\"Export to Excel\", _ => ExportExcelCommand.Run())", pane, StringComparison.Ordinal);
        var extras = File.ReadAllText(Path.Combine(src, "PaneExtras.cs"));
        Assert.Contains("public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements) => Run(ref message);", extras, StringComparison.Ordinal);
    }
    /// <summary>GOD-21 walkthrough (2026-12-19, 53_recheck_64s): 64 s into a re-check, "Save 1 answer and check again" was
    /// still clickable and the foot still said "Stale: run the check again". While a check waits or runs, the foot says
    /// it runs, and Save, Summary and Excel are greyed (an Enter on the card's foot refused too); back when it ends.</summary>
    [Fact]
    public void While_a_check_runs_the_actions_wait_and_the_foot_says_so()
    {
        Assert.Equal(CheckWords.Waiting, PaneWords.ExportLabel(null, stale: true, checking: true));    // never "Stale: run…"
        Assert.Equal(CheckWords.Waiting, PaneWords.ExportLabel(null, stale: false, checking: true));
        Assert.Equal(PaneWords.StaleTopic, PaneWords.ExportLabel(null, stale: true, checking: false));
        Assert.Equal(PaneWords.CheckingFoot, PaneWords.ExportWords(null, stale: true, checking: true));
        Assert.False(PaneWords.ActionsOpen(checking: true));
        Assert.True(PaneWords.ActionsOpen(checking: false));
        var src = Path.Combine(Env.Repo, "apps/revit_addin/src/Gordium.Revit.Addin");
        var view = File.ReadAllText(Path.Combine(src, "ResultsView.cs"));
        // the pane foot's one Save (GOD-29: none in a card) greyed while a check waits or runs, saying why on its hover,
        // the foot's buttons too
        Assert.Contains("f.Button.IsEnabled = n > 0 && PaneWords.ActionsOpen(CheckRuns);", view, StringComparison.Ordinal);
        Assert.Contains("f.Button.ToolTip = CheckRuns ? PaneWords.CheckingFoot : ProjectQuestions.SaveTip;", view, StringComparison.Ordinal);
        Assert.Contains("public bool CheckRuns => _checkAgainState.Busy;", view, StringComparison.Ordinal);
        Assert.Contains("PaneWords.ExportLabel(sets, Stale, CheckRuns)", view, StringComparison.Ordinal);
        // the one Export ▾ button holds Summary and Excel: greyed as a whole, saying why on hover (GOD-28 over GOD-21's two buttons)
        Assert.Contains("_exportButton.IsEnabled = open;", view, StringComparison.Ordinal);
        Assert.Contains("_exportButton.ToolTip = open ? words : PaneWords.CheckingFoot;", view, StringComparison.Ordinal);
        // Busy(true), the first Progress of a check begun without a click, and EndProgress each redraw them
        Assert.True(Count(view, "ActionsFollowCheck();") >= 3);
        var flat = view.Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Contains("if (began)\n            ActionsFollowCheck();", flat, StringComparison.Ordinal);
        // Enter on a card's foot goes through SaveAll, which refuses while a check runs (as SaveFields does)
        Assert.Contains("if (CheckRuns)\n        {\n            Say(PaneWords.SaveWhileChecking);", flat, StringComparison.Ordinal);
    }

    private static int Count(string text, string what)
    {
        var n = 0;
        for (var at = text.IndexOf(what, StringComparison.Ordinal); at >= 0; at = text.IndexOf(what, at + what.Length, StringComparison.Ordinal))
            n++;
        return n;
    }
}
