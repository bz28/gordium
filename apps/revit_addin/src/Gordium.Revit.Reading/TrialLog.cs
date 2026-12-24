using System.Text;
using System.Text.Json;

namespace Gordium.Revit.Reading;

/// <summary>
/// The trial's results log (<c>%LOCALAPPDATA%\Gordium\trial\results.jsonl</c>), kept to a size (Linear GOD-187: it
/// grew without limit, to 16 GB on the trial laptop). Revit-free, so it is tested. Each line is appended whole; a line
/// that would take the file past <see cref="MaxBytes"/> first moves the file to <see cref="PreviousPath"/> (the one
/// before it replaced), so while the moves succeed the log and its previous file together stay under about twice the
/// cap. The line being written is never dropped: when the file can't be moved (another program has it open without
/// letting it be moved, such as a script reading it at that moment), the line is appended anyway, the move tried again
/// by the next line, and the first such failure said in a <c>log_roll_failed</c> line; a line bigger than the cap is
/// written whole. A log already bigger than the cap when it rolls (written before there was one) keeps only its last
/// <see cref="MaxBytes"/> as the previous file (<see cref="KeepTail"/>). Each check's whole answer is kept beside its workbook instead
/// (<see cref="KeepAnswer"/>), with the newest checks' files only.
/// </summary>
public static class TrialLog
{
    /// <summary>How big the log may grow before it rolls over: 64 MB. A check's line, without its answer, is about
    /// 3 MB on the largest models tried (the permit models' requests, 2.4 to 2.7 MB, logged as the request sent): about
    /// twenty such checks in one file, forty with the previous one, and both together under 130 MB.</summary>
    public const long MaxBytes = 64L * 1024 * 1024;

    /// <summary>For tests: the next failed roll is said again.</summary>
    internal static void ForgetRollFailed()
    {
        lock (Lock)
            _rollFailedSaid = false;
    }

    private const string AnswerSuffix = ".answer.json";

    /// <summary>One writer at a time in this Revit: a line is never written while the file is being moved, and two
    /// lines never interleave (Log is called from Revit's thread and from pool threads: a check's end, the worker's
    /// start). It covers one Revit only: two Revits writing the log at once is how it already was before the cap
    /// (each line one append, the move refused while the other has the file open: see <see cref="Append"/>), and no
    /// lock across Revits is built.</summary>
    private static readonly object Lock = new();

    /// <summary>Whether this Revit has already logged that a roll failed (<c>log_roll_failed</c>, once per session:
    /// a log that keeps growing because its moves keep failing shows in the log, never silently).</summary>
    private static bool _rollFailedSaid;

    /// <summary>The previous file beside <paramref name="path"/>: <c>results.previous.jsonl</c>.</summary>
    public static string PreviousPath(string path) =>
        Path.Combine(Path.GetDirectoryName(path) ?? "", Path.GetFileNameWithoutExtension(path) + ".previous" + Path.GetExtension(path));

    /// <summary>Appends <paramref name="line"/> (a newline added) to <paramref name="path"/>, rolling the file over
    /// first when the line would take it past <paramref name="maxBytes"/> (a file already empty is never rolled: a
    /// line bigger than the cap is still written). An error writing the line itself is thrown, as before.</summary>
    public static void Append(string path, string line, long maxBytes = MaxBytes)
    {
        var bytes = new UTF8Encoding(false).GetBytes(line + "\n");
        lock (Lock)
        {
            try
            {
                var size = new FileInfo(path) is { Exists: true } file ? file.Length : 0;
                if (size > 0 && size + bytes.Length > maxBytes)
                {
                    File.Move(path, PreviousPath(path), overwrite: true);
                    if (size > maxBytes)
                        KeepTail(PreviousPath(path), maxBytes);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // kept as it is (open elsewhere): the line still goes in, and the next line tries the move again; the
                // first failure this session said in the log, before the line
                if (!_rollFailedSaid)
                {
                    _rollFailedSaid = true;
                    var said = JsonSerializer.Serialize(new Dictionary<string, object?>
                    {
                        ["at"] = DateTimeOffset.Now.ToString("o"), ["what"] = "log_roll_failed",
                        ["error"] = $"{e.GetType().Name}: {e.Message}", ["max_bytes"] = maxBytes,
                    });
                    bytes = [.. new UTF8Encoding(false).GetBytes(said + "\n"), .. bytes];
                }
            }
            using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            stream.Write(bytes, 0, bytes.Length);
        }
    }

    /// <summary>A previous file bigger than the cap (a log written before there was one: 16 GB on the trial laptop)
    /// cut to its last <paramref name="maxBytes"/> at most, from a line's start, so the first roll frees the disk
    /// rather than keeping it all for one more roll (kept whole when its last line alone is bigger than the cap); when it can't be cut it is deleted (the previous file is a
    /// convenience, not a record), and when it can't be deleted either it stays, as a roll that failed would.</summary>
    private static void KeepTail(string previous, long maxBytes)
    {
        var part = previous + ".part";
        try
        {
            using (var source = new FileStream(previous, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var start = source.Length - maxBytes;
                source.Seek(start - 1, SeekOrigin.Begin);
                // at a line's start when the byte before it ends a line; else from the next line's start
                if (source.ReadByte() != '\n')
                    for (int b; (b = source.ReadByte()) != -1 && b != '\n';)
                    {
                    }
                // no whole line in the tail (its last line alone is bigger than the cap): kept whole, as such a line
                // always is (review round 4: it was cut to nothing)
                if (source.Position >= source.Length)
                    return;
                using var tail = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None);
                source.CopyTo(tail);
            }
            File.Move(part, previous, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try
            {
                File.Delete(part);
                File.Delete(previous);
            }
            catch (Exception again) when (again is IOException or UnauthorizedAccessException)
            {
                // left as it is: the next roll replaces it
            }
        }
    }

    /// <summary>The file a check's whole answer is kept in, beside its workbook <paramref name="report"/>
    /// (<c>check_&lt;time&gt;.xlsx</c> → <c>check_&lt;time&gt;.answer.json</c>): named as the check's other files are,
    /// so <see cref="ExcelExport.Prepare"/> keeps it with the newest checks' and deletes it with the rest.</summary>
    public static string AnswerPath(string report) =>
        Path.Combine(Path.GetDirectoryName(report) ?? "", Path.GetFileNameWithoutExtension(report) + AnswerSuffix);

    /// <summary>Writes the checker's whole answer <paramref name="raw"/> beside the check's workbook path
    /// <paramref name="report"/> (or, with none, a new check's in <paramref name="folder"/> named by
    /// <paramref name="now"/>, the older checks' files pruned as a check's are), and gives its path; null when it
    /// can't be written, and the caller logs the answer in the line itself (nothing lost).</summary>
    public static string? KeepAnswer(string raw, string? report, string folder, DateTime now)
    {
        try
        {
            report ??= ExcelExport.Prepare(folder, now);
            if (report is null)
                return null;
            var file = AnswerPath(report);
            File.WriteAllText(file, raw, new UTF8Encoding(false));
            return file;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
