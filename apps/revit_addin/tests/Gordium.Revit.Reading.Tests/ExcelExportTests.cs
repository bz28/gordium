using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Export to Excel (Linear GOD-5), Revit-free: each check's workbook is named by the check's own time (so the
/// button saves the workbook of the check the pane follows, never another's), only the newest checks' files are kept,
/// and it is refused, saying why, when nothing was checked, the results no longer stand or no workbook was written.</summary>
public sealed class ExcelExportTests
{
    private static readonly DateTime At = new(2026, 12, 1, 14, 32, 5);

    private static ResultModel Checked() => UxAnswers.Model(UxAnswers.Answer("complies", UxAnswers.Item("front", "complies", "Front yard")));

    [Fact]
    public void Each_check_s_workbook_is_named_by_its_own_time()
    {
        var folder = Path.Combine("x", "Gordium", "reports");
        Assert.Equal(folder, ExcelExport.Folder("x"));
        Assert.Equal(Path.Combine(folder, $"check_{At.Ticks}.xlsx"), ExcelExport.ReportPath(folder, At));
        Assert.NotEqual(ExcelExport.ReportPath(folder, At), ExcelExport.ReportPath(folder, At.AddSeconds(1)));
    }

    [Fact]
    public void Preparing_a_check_keeps_only_the_newest_checks_files()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"gordium_excel_{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        try
        {
            for (var i = 1; i <= 7; i++)
            {
                File.WriteAllText(Path.Combine(folder, $"check_{i}.xlsx"), "x");
                File.WriteAllText(Path.Combine(folder, $"check_{i}.site.json"), "{}");
            }
            File.WriteAllText(Path.Combine(folder, "notes.txt"), "not Gordium's");
            // the checker's hidden part files, left by a check cancelled while it wrote (review round 2, finding 2)
            File.WriteAllText(Path.Combine(folder, ".check_2.site.json.part"), "{");
            File.WriteAllText(Path.Combine(folder, ".check_6.interior.json.part"), "{");
            Assert.Equal(Path.Combine(folder, "check_8.xlsx"), ExcelExport.Prepare(folder, new DateTime(8)));
            var left = Directory.GetFiles(folder).Select(f => Path.GetFileName(f)).OrderBy(n => n, StringComparer.Ordinal).ToList();
            // the four newest checks stay, each with its site file, so with the check about to be written five are kept
            Assert.Equal([".check_6.interior.json.part", "check_4.site.json", "check_4.xlsx", "check_5.site.json", "check_5.xlsx",
                          "check_6.site.json", "check_6.xlsx", "check_7.site.json", "check_7.xlsx", "notes.txt"], left);
            Assert.Equal(5, ExcelExport.Kept);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void It_is_refused_saying_why_unless_the_check_stands_and_its_workbook_was_written()
    {
        Assert.Equal("Nothing has been checked in this session yet: run a check, then Export to Excel.",
                     ExcelExport.Refusal(null, At, checking: false, written: true));
        Assert.Equal("The model changed after the check at 14:32, so its results may not hold: run the check again, then Export to Excel.",
                     ExcelExport.Refusal(ResultRows.Stale(Checked(), At), At, checking: false, written: true));
        Assert.Equal("The checker couldn't save this check's workbook: run the check again, then Export to Excel.",
                     ExcelExport.Refusal(Checked(), At, checking: false, written: false));
        Assert.Null(ExcelExport.Refusal(Checked(), At, checking: false, written: true));
        // a check waiting or running: refused first, never the previous check's workbook (design pass, screens 7 and 14)
        Assert.Equal("A check is running: Export to Excel once it ends, from its results. Nothing was saved.",
                     ExcelExport.Refusal(Checked(), At, checking: true, written: true));
        // review round 1, finding 5: the checker's own reason, when it gave one, is said
        Assert.Equal("The checker couldn't save this check's workbook (the Excel export couldn't be made: KeyError: 'status'): " +
                     "run the check again, then Export to Excel.",
                     ExcelExport.Refusal(Checked(), At, checking: false, written: false, error: "the Excel export couldn't be made: KeyError: 'status'\n"));
    }

    [Fact]
    public void The_checkers_reason_is_kept_beside_the_workbook_and_cleared_with_it()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"gordium_excel_{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        try
        {
            var report = ExcelExport.ReportPath(folder, new DateTime(3));
            Assert.Null(ExcelExport.ErrorOf(report));
            ExcelExport.KeepError(report, "Permission denied");
            Assert.Equal(Path.Combine(folder, "check_3.error.txt"), ExcelExport.ErrorPath(report));
            Assert.Equal("Permission denied", ExcelExport.ErrorOf(report));
            for (var i = 4; i <= 8; i++)
                File.WriteAllText(ExcelExport.Prepare(folder, new DateTime(i))!, "x");
            Assert.False(File.Exists(ExcelExport.ErrorPath(report)));      // an old check's reason goes with it
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>Review round 2, finding 4: the button saves the workbook of the check the pane follows, because the
    /// add-in names it by the same time twice: the read's time when the check is sent (CheckRun), and the followed
    /// check's When when it is exported (PaneExtras), which is that read's time (CheckProject.Show).</summary>
    [Fact]
    public void The_add_in_names_the_workbook_by_the_checks_own_time_on_send_and_on_export()
    {
        static string Addin(string f) => File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", f));
        const string Folder = "ExcelExport.Folder(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData))";
        var run = Addin("CheckRun.cs");
        Assert.Contains($"var report = ExcelExport.Prepare({Folder}, ReadAt);", run, StringComparison.Ordinal);
        Assert.Contains("ResultsPane.Step(step))),\n            report, restart);", run, StringComparison.Ordinal);
        Assert.Contains("ExcelExport.KeepError(report, why);", run, StringComparison.Ordinal);
        var extras = Addin("PaneExtras.cs");
        Assert.Contains($"var folder = {Folder};", extras, StringComparison.Ordinal);
        Assert.Contains("ExcelExport.ReportPath(folder, check.When)", extras, StringComparison.Ordinal);
        Assert.Contains("new FollowedCheck(content.Project, content.When,", extras, StringComparison.Ordinal);
        var check = Addin("CheckProject.cs");
        Assert.Contains("Show(ui, doc, run, check.MarksAdded, check.Ask, check.Clear, check.ReadAt, stale:", check, StringComparison.Ordinal);
        Assert.Contains("new PanelContent(doc.Title, when, model,", check, StringComparison.Ordinal);
    }

    [Fact]
    public void Saved_it_is_offered_never_opened_unasked()
    {
        // eval of the UX stack: Excel opened over Revit after every export; saved, it says where and offers to open it
        var (title, where) = ExcelExport.Saved(Path.Combine("C:", "Jobs", "106 Ithaca Rd Gordium zoning and code 2026-12-01 1432.xlsx"));
        Assert.Equal("Saved: 106 Ithaca Rd Gordium zoning and code 2026-12-01 1432.xlsx", title);
        Assert.Equal("In " + Path.Combine("C:", "Jobs"), where);
        Assert.Equal(["Open in Excel", "Show in folder"], ExcelExport.SavedChoices);
        // the workbook opens only on the architect's choice, after the dialog (review round 1 of the eval fixes: the
        // check by exact text had line breaks in a plain string); one that won't open is said as saved all the same
        var extras = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "PaneExtras.cs"));
        var command = extras[extras.IndexOf("class ExportExcelCommand", StringComparison.Ordinal)..];
        var copied = command.IndexOf("File.Copy(written, dialog.FileName", StringComparison.Ordinal);
        var shown = command.IndexOf("saved.Show()", StringComparison.Ordinal);
        Assert.True(copied > 0 && shown > copied, "saved, then the dialog");
        Assert.DoesNotContain("Process.Start", command[..shown], StringComparison.Ordinal);
        Assert.Contains("if (chose == TaskDialogResult.CommandLink1)", command, StringComparison.Ordinal);
        Assert.StartsWith("The workbook is saved (C:", ExcelExport.OpenFailed(Path.Combine("C:", "x.xlsx"), "no app"), StringComparison.Ordinal);
    }

    [Fact]
    public void The_file_is_named_for_the_project_and_the_check()
    {
        Assert.Equal("106 Ithaca Rd Gordium zoning and code 2026-12-01 1432.xlsx", ExcelExport.FileName("106 Ithaca Rd", At));
        Assert.Equal("a_b_c Gordium zoning and code 2026-12-01 1432.xlsx", ExcelExport.FileName("a/b:c", At));
        Assert.Equal("Project Gordium zoning and code 2026-12-01 1432.xlsx", ExcelExport.FileName("  ", At));
    }
}
