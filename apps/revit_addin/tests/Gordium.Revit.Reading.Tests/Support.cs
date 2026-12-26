using System.Diagnostics;
using System.Text;
using Gordium.Worker;
using Xunit;

[assembly: CollectionBehavior(MaxParallelThreads = 2)]   // at most two workers starting at once

namespace Gordium.Revit.Reading.Tests;

/// <summary>The project addresses the tests give their models (Ben, 2026-12-08: Gordium never assumes a place, so a
/// model with no address is checked nowhere; the City of Ithaca's test projects say their address, as an architect's
/// do). A real City of Ithaca lot (the NYS tax parcel 500700-25.-1-5, in B-2a on the City's zoning map, looked up
/// 2026-12-08); the address only places the project: each test's district is its own. Since the place is never read
/// from an address's words (Ben, 2026-12-08), the projects also hold the City as a Look up saves it (the Gordium: Place
/// mark, for that address): a Look up of it finds the lot on the City's parcel 500700-25.-1-5.</summary>
public static class TestPlaces
{
    public const string IthacaAddress = "408 Franklin St, Ithaca, NY 14850";

    /// <summary>The Gordium: Place mark a Look up of <see cref="IthacaAddress"/> saves.</summary>
    public static MarkValue CityFound { get; } = new(true, Text: SavedPlace.Write(ProjectFacts.Jurisdiction, IthacaAddress));

    /// <summary><paramref name="marks"/> with the City saved for <see cref="IthacaAddress"/> (a mark set already is kept).</summary>
    public static Dictionary<Guid, MarkValue> Placed(IReadOnlyDictionary<Guid, MarkValue>? marks)
    {
        var all = new Dictionary<Guid, MarkValue>(marks ?? new Dictionary<Guid, MarkValue>());
        all.TryAdd(Marks.Place.Guid, CityFound);
        return all;
    }
}

/// <summary>The checker's answers the tests read that are made, never committed (make_apartment_answer.py; CI makes both
/// before the C# tests): a test reading one that is missing fails and says how to make it, never skips (the twelve-unit's
/// tests once returned early on CI, which made only the four-unit's, and went stale unseen).</summary>
internal static class MadeAnswers
{
    public static string Folder { get; } = Path.Combine(Env.Repo, "apps", "revit_addin", "tests", "Gordium.Revit.Reading.Tests", "answers");

    /// <summary>Each made answer's file and the building make_apartment_answer.py names it by.</summary>
    public static IReadOnlyDictionary<string, string> Made { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["four_unit_apartment_check_answer.json"] = "four_unit", ["twelve_unit_apartment_check_answer.json"] = "twelve_unit",
    };

    /// <summary><paramref name="path"/> (a file name, under <see cref="Folder"/>, or a whole path), held to exist when it is a
    /// made answer: missing, it throws, saying how to make it.</summary>
    public static string Need(string path)
    {
        var full = Path.IsPathRooted(path) ? path : Path.Combine(Folder, path);
        if (Made.TryGetValue(Path.GetFileName(full), out var building) && !File.Exists(full))
            throw new InvalidOperationException($"no {Path.GetFileName(full)}: make it from the repository folder: "
                                                + $"python apps/revit_addin/tools/evals/make_apartment_answer.py {building}");
        return full;
    }

    /// <summary>Throws where <paramref name="name"/> (a file name, with or without ".json", or a path) is a made answer: a
    /// test may leave out an answer the pane doesn't draw (an older one, with no check sets), never a made one quietly
    /// (review round 3 of #578).</summary>
    public static void NotLeftOut(string name, string why)
    {
        var file = Path.GetFileName(name);
        if (Made.ContainsKey(file) || Made.ContainsKey(file + ".json"))
            throw new InvalidOperationException($"{file}: {why}, so the test would check nothing of it");
    }
}

/// <summary>Where the tests find Python and the repository (as Gordium.Worker.Tests' Env).</summary>
internal static class Env
{
    public static string Python => Environment.GetEnvironmentVariable("GORDIUM_PYTHON") is { Length: > 0 } p ? p : "python";

    public static string Repo { get; } = FindRepo();

    /// <summary>The Setup form's whole source, as one text (line ends as LF): SetupView.cs first, then the step contract,
    /// the shared controls and each screen's own file (GOD-21 split the one SetupView.cs among them). The tests that read
    /// the form's code read this, so a line moved between those files is still found; one taken out is not.</summary>
    public static string SetupUi => string.Join("\n", SetupUiFiles.Select(f =>
        File.ReadAllText(Path.Combine(Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", f), System.Text.Encoding.UTF8).Replace("\r\n", "\n", StringComparison.Ordinal)));

    /// <summary>The Setup form's files, in <see cref="SetupUi"/>'s order (SetupFlow.cs, the flow, is not the form's).</summary>
    public static IReadOnlyList<string> SetupUiFiles { get; } =
        ["SetupView.cs", "SetupStep.cs", "SetupControls.cs", "SetupFrame.cs", "ProjectStep.cs", "CodeBooksStep.cs", "RoomsStep.cs", "MoreFactsStep.cs", "YesNoSwitch.cs"];

    private static string FindRepo()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "pyproject.toml"))
                && Directory.Exists(Path.Combine(d.FullName, "test_data", "host_conformance")))
                return d.FullName;
        throw new InvalidOperationException("no Gordium repository above " + AppContext.BaseDirectory);
    }

    public static WorkerOptions Real() => new() { PythonPath = Python, WorkingDirectory = Repo };

    /// <summary>Runs one of the tests' own Python scripts and gives its standard output.</summary>
    public static string RunPython(string script, params string[] args) =>
        Run([Path.Combine(AppContext.BaseDirectory, script), .. args], script);

    /// <summary>Runs a module of Gordium's Python packages (<c>python -m</c>) and gives its standard output.</summary>
    public static string RunModule(string module, params string[] args) => Run(["-m", module, .. args], module);

    /// <summary>Runs a line of Python (<c>python -c</c>, its arguments after it) and gives its standard output.</summary>
    public static string RunCode(string code, params string[] args) => Run(["-c", code, .. args], "python -c");

    private static string Run(string[] argv, string script)
    {
        var info = new ProcessStartInfo(Python)
        {
            WorkingDirectory = Repo,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            // Python writes its output in UTF-8 and it is read as UTF-8, on every machine: on Windows both sides
            // otherwise use the console's code page, so a "·" Python wrote (cp1252 0xB7) came back as "╖" (cp437 0xB7)
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        info.Environment["PYTHONIOENCODING"] = "utf-8";
        foreach (var a in argv)
            info.ArgumentList.Add(a);
        using var p = Process.Start(info)!;
        var stderr = p.StandardError.ReadToEndAsync();
        var stdout = p.StandardOutput.ReadToEnd();
        if (!p.WaitForExit(120_000))
        {
            p.Kill(true);
            throw new TimeoutException(script + " didn't finish in 120 s");
        }
        if (p.ExitCode != 0)
            throw new InvalidOperationException($"{script} failed ({p.ExitCode}): {stderr.Result}");
        return stdout;
    }
}

/// <summary>One real worker shared by a test class; a new one when a test's refusal stopped it.</summary>
public sealed class RealWorker : IAsyncLifetime
{
    public WorkerClient Client { get; private set; } = null!;

    public async Task<WorkerClient> RunningAsync()
    {
        if (Client.IsStopped)
        {
            Client.Dispose();
            Client = await WorkerClient.StartAsync(Env.Real());
        }
        return Client;
    }

    public async Task InitializeAsync() => Client = await WorkerClient.StartAsync(Env.Real());

    public Task DisposeAsync()
    {
        Client.Dispose();
        return Task.CompletedTask;
    }
}
