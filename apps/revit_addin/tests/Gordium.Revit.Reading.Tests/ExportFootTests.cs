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
        Assert.Contains("said.ToolTip = label.Length > 0 ? PaneWords.ExportWords(sets, Stale) : PaneWords.FootHint;", view, StringComparison.Ordinal);
        // the Summary button's tooltip says what it prints (review round 2): never "every result" with topics off
        Assert.DoesNotContain("every result", PaneWords.SummaryTip(Shown(CheckSetChoice.All.Pick("schematic_design"))), StringComparison.Ordinal);
        Assert.StartsWith("A printable summary stamped “Partial check”", PaneWords.SummaryTip(Shown(CheckSetChoice.All.Pick("schematic_design"))), StringComparison.Ordinal);
        Assert.Equal("A printable summary of every result, with the law's words", PaneWords.SummaryTip(Shown(CheckSetChoice.All)));
        Assert.Contains("Header = PaneWords.SummaryItem, ToolTip = PaneWords.SummaryTip(sets)",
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
}
