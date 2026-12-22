using System.Globalization;

namespace Gordium.Revit.Reading;

/// <summary>
/// "Export to Excel" (Linear GOD-5), Revit-free so it is tested: every check the pane sends asks the checker to write
/// its workbook (the City's zoning worksheet, the building codes' tabs and the full check: packages/excel_export) to a
/// file of Gordium's own, named by when the check read the model; the button copies the workbook of the check the pane
/// follows to where the architect saves it. So the workbook is always that check's, written by the checker itself, and
/// saving it is instant. Refused, saying why, when nothing was checked, the model changed after the check, or the
/// checker couldn't write the workbook.
/// </summary>
public static class ExcelExport
{
    /// <summary>How many checks' workbooks are kept (each with the site and interior files the checker keeps beside it):
    /// the newest, so a check the pane still follows while a newer one runs keeps its own.</summary>
    public const int Kept = 5;

    private const string Prefix = "check_";

    /// <summary>The folder Gordium's workbooks are written to: %LOCALAPPDATA%\Gordium\reports.</summary>
    public static string Folder(string localAppData) => Path.Combine(localAppData, "Gordium", "reports");

    /// <summary>The workbook of the check whose read ended at <paramref name="readAt"/> (the check's "Checked" time,
    /// FollowedCheck.When), in <paramref name="folder"/>.</summary>
    public static string ReportPath(string folder, DateTime readAt) =>
        Path.Combine(folder, Prefix + readAt.Ticks.ToString(CultureInfo.InvariantCulture) + ".xlsx");

    /// <summary>The workbook path for a check about to be sent: the folder made, and every older check's files but the
    /// newest <see cref="Kept"/> deleted. Null when the folder can't be made: the check is sent without a workbook (it
    /// never stops a check), and Export to Excel then says the workbook wasn't written.</summary>
    public static string? Prepare(string folder, DateTime readAt)
    {
        try
        {
            Directory.CreateDirectory(folder);
            // each check's files, with the checker's hidden part files (".check_<time>.site.json.part"), which a check
            // cancelled or stopped while it wrote leaves behind
            var checks = Directory.GetFiles(folder, Prefix + "*").Concat(Directory.GetFiles(folder, "." + Prefix + "*"))
                                  .GroupBy(f => Path.GetFileName(f).TrimStart('.')[Prefix.Length..].Split('.')[0], StringComparer.Ordinal)
                                  .OrderByDescending(g => long.TryParse(g.Key, NumberStyles.None, CultureInfo.InvariantCulture, out var t) ? t : 0)
                                  .Skip(Kept - 1);
            foreach (var file in checks.SelectMany(g => g))
            {
                try
                {
                    File.Delete(file);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // open in Excel, say: kept, and tried again after the next check
                }
            }
            return ReportPath(folder, readAt);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Why the check followed can't be exported now, or null when it can: nothing checked, results that no
    /// longer stand (the summary's own refusal), or no workbook written for that check (with the checker's own reason,
    /// <paramref name="error"/>, when it gave one: <see cref="KeepError"/>). <paramref name="checking"/>: a check is
    /// waiting or running; then it is refused first, whatever was checked before (the design pass, screens 7 and 14:
    /// the workbook would be the previous check's).</summary>
    public static string? Refusal(ResultModel? model, DateTime checkedAt, bool checking, bool written, string? error = null)
    {
        if (checking)
            return PaneWords.ExportWhileChecking("Export to Excel");
        if (model is null)
            return $"Nothing has been checked in this session yet: {CheckWords.RunFirst}, then Export to Excel.";
        if (ComplianceSummary.Refusal(model, checkedAt) is { } stale)
            return stale.Replace("save the summary", "Export to Excel", StringComparison.Ordinal);
        if (!written)
            return "The checker couldn't save this check's workbook" + (string.IsNullOrWhiteSpace(error) ? "" : $" ({error.Trim()})") +
                   $": {CheckWords.RunAgain}, then Export to Excel.";
        return null;
    }

    /// <summary>The file beside a check's workbook that keeps why the checker couldn't write it (its answer's
    /// <c>report_error</c>): check_&lt;time&gt;.error.txt, kept and cleared with the check's other files.</summary>
    public static string ErrorPath(string report) => Path.ChangeExtension(report, ".error.txt");

    /// <summary>Keeps <paramref name="error"/> beside the check's workbook (best effort: a file that can't be written
    /// only leaves Export to Excel's refusal without the reason).</summary>
    public static void KeepError(string report, string error)
    {
        try
        {
            File.WriteAllText(ErrorPath(report), error);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // the refusal still says the workbook wasn't written
        }
    }

    /// <summary>The checker's reason kept beside the check's workbook, or null when there is none.</summary>
    public static string? ErrorOf(string report)
    {
        try
        {
            return File.Exists(ErrorPath(report)) ? File.ReadAllText(ErrorPath(report)) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>What the architect is told once the workbook is saved, and offered (eval of the UX stack: Excel opened on
    /// its own over Revit after every export; an architect exporting to attach or file it doesn't want that): where it
    /// went, then Open in Excel or Show in folder, or Close.</summary>
    public static (string Title, string Where) Saved(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return ("Saved: " + Path.GetFileName(path), "In " + (Path.GetDirectoryName(path) ?? path));
    }

    /// <summary>What is said when the saved workbook (or its folder) won't open: it is saved all the same.</summary>
    public static string OpenFailed(string path, string why) =>
        $"The workbook is saved ({path}), but it couldn't be opened: {why}";

    /// <summary>The choices offered once it is saved, in order.</summary>
    public static IReadOnlyList<string> SavedChoices { get; } = ["Open in Excel", "Show in folder"];

    /// <summary>A file name for the workbook: the project's title, "Gordium zoning and code" and when it was checked,
    /// with any character Windows doesn't take in a file name replaced.</summary>
    public static string FileName(string project, DateTime checkedAt)
    {
        ArgumentNullException.ThrowIfNull(project);
        var bad = new HashSet<char>("<>:\"/\\|?*");
        var safe = new string([.. project.Select(c => c < 32 || bad.Contains(c) ? '_' : c)]).Trim().TrimEnd('.');
        // zoning off (GOD-109): the workbook has no zoning in it, so its name says code only
        return $"{(safe.Length == 0 ? "Project" : safe)} Gordium {(ZoningSwitch.On ? "zoning and code" : "code")} {checkedAt.ToString("yyyy-MM-dd HHmm", CultureInfo.InvariantCulture)}.xlsx";
    }
}
