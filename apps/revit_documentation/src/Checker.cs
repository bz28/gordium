using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;

namespace GordiumDocs;

/// <summary>The Python checker (documentation_steps), kept running: one JSON line in, one JSON line out, as Gordium's own worker talks.
/// Only <see cref="Ask"/> is called from outside, off Revit's thread, one question at a time. A checker that stops, says
/// something that isn't an answer or runs past the limit is an error, never an empty answer.</summary>
internal sealed class Checker
{
    internal static readonly Checker Instance = new();
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);
    private readonly SemaphoreSlim _one = new(1);
    private readonly StringBuilder _said = new();
    private Process? _python;

    internal async Task<JsonObject> Ask(JsonObject question)
    {
        await _one.WaitAsync().ConfigureAwait(false);
        try
        {
            var p = Running();
            await p.StandardInput.WriteLineAsync(question.ToJsonString()).ConfigureAwait(false);
            await p.StandardInput.FlushAsync().ConfigureAwait(false);
            string? line;
            try { line = await p.StandardOutput.ReadLineAsync().WaitAsync(Limit).ConfigureAwait(false); }
            catch (TimeoutException) { Stop(); throw new InvalidOperationException($"the checker gave no answer in {Limit.TotalSeconds:0} seconds"); }
            if (line is null)
            {
                string why;
                lock (_said) why = _said.ToString().Trim();
                Stop();
                throw new InvalidOperationException("the checker stopped" + (why.Length > 0 ? ": " + why.Split('\n')[^1].Trim() : ""));
            }
            var answer = JsonNode.Parse(line) as JsonObject ?? throw new InvalidOperationException("the checker's answer isn't an answer");
            return answer["error"]?.GetValue<string>() is { } error ? throw new InvalidOperationException(error) : answer;
        }
        catch (Exception x) when (x is IOException or System.Text.Json.JsonException)
        {
            Stop();
            throw new InvalidOperationException("the checker stopped: " + x.Message, x);
        }
        finally { _one.Release(); }
    }

    private Process Running()
    {
        if (_python is { HasExited: false })
            return _python;
        var (python, folder) = Settings.Read();
        var utf8 = new UTF8Encoding(false);
        var start = new ProcessStartInfo(python)
        {
            WorkingDirectory = folder, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true,
            StandardInputEncoding = utf8, StandardOutputEncoding = utf8, StandardErrorEncoding = utf8,
        };
        foreach (var a in new[] { "-m", "documentation_steps", "serve" })
            start.ArgumentList.Add(a);
        start.Environment["PYTHONIOENCODING"] = "utf-8";
        start.Environment["PYTHONDONTWRITEBYTECODE"] = "1";
        // rule_format (utf8_console) from this clone too, so any Python with PyYAML runs it
        // and model_measurement: step 06's paths are measured by Gordium's own route code
        start.Environment["PYTHONPATH"] = string.Join(Path.PathSeparator, new[] { "rule_format", "model_measurement" }.Select(p => Path.GetFullPath(Path.Combine(folder, "..", p))));
        lock (_said) _said.Clear();
        _python = Process.Start(start) ?? throw new InvalidOperationException("the checker didn't start");
        _python.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (_said) _said.AppendLine(e.Data); };
        _python.BeginErrorReadLine();
        return _python;
    }

    internal void Stop()
    {
        var p = _python;
        _python = null;
        if (p is null)
            return;
        try { if (!p.HasExited) p.Kill(true); }
        catch (InvalidOperationException) { }
        p.Dispose();
    }
}

/// <summary>Where the checker is: settings.json beside the add-in, written by install.ps1.</summary>
internal static class Settings
{
    internal static readonly string Here = Path.GetDirectoryName(typeof(Settings).Assembly.Location)!;

    /// <summary>Whether this computer runs the hands-free trials (Trial.cs).</summary>
    internal static bool Trial
    {
        get
        {
            var file = Path.Combine(Here, "settings.json");
            return File.Exists(file) && JsonNode.Parse(File.ReadAllText(file))?["trial"]?.GetValue<bool>() == true;
        }
    }

    internal static (string Python, string Folder) Read()
    {
        var file = Path.Combine(Here, "settings.json");
        var s = File.Exists(file) ? JsonNode.Parse(File.ReadAllText(file)) : null;
        var (python, folder) = (s?["python"]?.GetValue<string>(), s?["folder"]?.GetValue<string>());
        if (python is null || !File.Exists(python) || folder is null || !Directory.Exists(Path.Combine(folder, "documentation_steps")))
            throw new InvalidOperationException("the checker isn't where settings.json says: run install.ps1 again");
        return (python, folder);
    }

    internal static void Log(string words)
    {
        try
        {
            var dir = Directory.CreateDirectory(Path.Combine(Here, "work"));
            File.AppendAllText(Path.Combine(dir.FullName, "log.txt"), $"{DateTime.Now:o} {words}{Environment.NewLine}");
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
    }
}
