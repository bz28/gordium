using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Every Python the add-in starts once (PythonOnce.Run) runs the trial clone's own packages: each call passes
/// Trial.PythonEnvironment(clone), its PYTHONPATH, as the worker does (Trial.Options). Without it, a trial installed
/// on another clone's venv (stack_revit's combined build runs on main's) ran that clone's packages: Record scenes'
/// scene 27 stopped on an AttributeError (finished_spot_grades) in the live eval of 2026-12-25. The add-in needs
/// Revit to run, so its source is read.</summary>
public sealed class TrialPythonTests
{
    private static readonly string Addin = Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin");

    /// <summary>Each PythonOnce.Run call's arguments, up to its closing parenthesis, in every add-in source file.</summary>
    private static List<(string File, string Args)> Calls()
    {
        const string call = "PythonOnce.Run(";
        var found = new List<(string, string)>();
        foreach (var path in Directory.GetFiles(Addin, "*.cs", SearchOption.AllDirectories)
                     .Where(p => !p.Split(Path.DirectorySeparatorChar).Contains("obj")).Order(StringComparer.Ordinal))
        {
            var source = File.ReadAllText(path);
            for (var at = source.IndexOf(call, StringComparison.Ordinal); at >= 0; at = source.IndexOf(call, at + 1, StringComparison.Ordinal))
            {
                var start = at + call.Length;
                var depth = 1;
                var i = start;
                for (; i < source.Length && depth > 0; i++)
                    depth += source[i] switch { '(' => 1, ')' => -1, _ => 0 };
                found.Add((Path.GetFileName(path), source[start..(i - 1)]));
            }
        }
        return found;
    }

    [Fact]
    public void Every_python_the_add_in_starts_once_runs_the_trial_clone_s_own_packages()
    {
        var calls = Calls();
        // Record houses (2), Record scenes (2) and the trial's own Python (1): the scan finds them all
        Assert.True(calls.Count >= 5, $"only {calls.Count} PythonOnce.Run calls found in {Addin}");
        Assert.Contains(calls, c => c.File == "RecordScenes.cs" && c.Args.Contains("scene_data.py", StringComparison.Ordinal));
        Assert.Contains(calls, c => c.File == "RecordScenes.cs" && c.Args.Contains("check_recording.py", StringComparison.Ordinal));
        var missing = calls.Where(c => !c.Args.Contains("PythonEnvironment(clone)", StringComparison.Ordinal)).ToList();
        Assert.True(missing.Count == 0,
                    "PythonOnce.Run without the clone's PYTHONPATH (Trial.PythonEnvironment(clone)): "
                    + string.Join("; ", missing.Select(m => $"{m.File}: {m.Args}")));
    }

    [Fact]
    public void The_clone_s_environment_puts_each_of_its_packages_on_the_python_path()
    {
        var trial = File.ReadAllText(Path.Combine(Addin, "Trial.cs"));
        Assert.Contains("[\"PYTHONPATH\"] = string.Join(Path.PathSeparator, Directory.GetDirectories(packages)", trial);
        Assert.Contains("Environment = PythonEnvironment(clone)", trial);                  // the worker's, the same
    }
}
