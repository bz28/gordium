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
            Assert.Equal(Path.Combine(folder, "check_8.xlsx"), ExcelExport.Prepare(folder, new DateTime(8)));
            var left = Directory.GetFiles(folder).Select(f => Path.GetFileName(f)).OrderBy(n => n, StringComparer.Ordinal).ToList();
            // the four newest checks stay, each with its site file, so with the check about to be written five are kept
            Assert.Equal(["check_4.site.json", "check_4.xlsx", "check_5.site.json", "check_5.xlsx", "check_6.site.json",
                          "check_6.xlsx", "check_7.site.json", "check_7.xlsx", "notes.txt"], left);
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
        Assert.Equal("Nothing has been checked in this session yet: click Check project, then Export to Excel.",
                     ExcelExport.Refusal(null, At, written: true));
        Assert.Equal("The model changed after the check at 14:32, so its results may not hold: click Check project, then Export to Excel.",
                     ExcelExport.Refusal(ResultRows.Stale(Checked(), At), At, written: true));
        Assert.Equal("The checker couldn't save this check's workbook: click Check project, then Export to Excel.",
                     ExcelExport.Refusal(Checked(), At, written: false));
        Assert.Null(ExcelExport.Refusal(Checked(), At, written: true));
        // review round 1, finding 5: the checker's own reason, when it gave one, is said
        Assert.Equal("The checker couldn't save this check's workbook (the Excel export couldn't be made: KeyError: 'status'): " +
                     "click Check project, then Export to Excel.",
                     ExcelExport.Refusal(Checked(), At, written: false, error: "the Excel export couldn't be made: KeyError: 'status'\n"));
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

    [Fact]
    public void The_file_is_named_for_the_project_and_the_check()
    {
        Assert.Equal("106 Ithaca Rd Gordium zoning and code 2026-12-01 1432.xlsx", ExcelExport.FileName("106 Ithaca Rd", At));
        Assert.Equal("a_b_c Gordium zoning and code 2026-12-01 1432.xlsx", ExcelExport.FileName("a/b:c", At));
        Assert.Equal("Project Gordium zoning and code 2026-12-01 1432.xlsx", ExcelExport.FileName("  ", At));
    }
}
