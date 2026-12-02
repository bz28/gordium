using System.Text.Json;

namespace Gordium.Worker;

/// <summary>
/// The address lookup, run as its own short-lived Python (<c>python -m design_checker.lookup_box ADDRESS</c>), never
/// through the worker, which answers one request at a time (a lookup given up on would leave it out of step): the same
/// lookup the Rhino start box runs (design_checker/lookup_box.py: site_lookup over the City's and State's map services,
/// plain code, no AI). Its answer is its last line, one JSON object; what it means is Gordium.Revit.Reading's
/// (AddressFinding). Never on Revit's thread: the maps may take tens of seconds.
/// </summary>
public static class AddressLookupRun
{
    /// <summary>The whole lookup's limit: the Rhino start box's (host_core.start_box.LOOKUP_LIMIT_S, 45 s).</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(45);

    /// <summary>The address as given to the lookup: trimmed, or null when it can't be looked up (blank, or starting
    /// with "-", which the lookup would read as one of its own options).</summary>
    public static string? Sendable(string? address) =>
        OneLine(address) is { Length: > 0 } a && !a.StartsWith('-') ? a : null;

    private static readonly char[] LineBreaks = ['\r', '\n'];

    /// <summary>An address on one line: its lines (Revit's Project Address is often typed on two) joined by ", ",
    /// each trimmed, blank ones left out; null for none.</summary>
    public static string? OneLine(string? address) =>
        address is null ? null
            : string.Join(", ", address.Split(LineBreaks, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                                       .Where(l => l.Length > 0));

    /// <summary>Runs the lookup for <paramref name="address"/> and gives its answer (the last line, parsed). The address
    /// is passed as one argument (never through a shell). <paramref name="fixture"/>: a recorded lookup's name
    /// (site_lookup's test fixtures), for tests: no live call.</summary>
    /// <exception cref="ArgumentException">The address can't be looked up (<see cref="Sendable"/>).</exception>
    /// <exception cref="TimeoutException">It ran past <paramref name="timeout"/> (<see cref="Limit"/> when not given).</exception>
    /// <exception cref="InvalidOperationException">Python didn't start, failed, or printed no JSON answer.</exception>
    public static JsonElement Run(WorkerOptions python, string address, string? fixture = null, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(python);
        var sent = Sendable(address) ?? throw new ArgumentException("no address to look up", nameof(address));
        var args = new List<string> { "-m", "design_checker.lookup_box", sent };
        if (fixture is not null)
            args.AddRange(new[] { "--fixture", fixture });
        var output = PythonOnce.Run(python.PythonPath, python.WorkingDirectory, args, timeout ?? Limit, python.Environment);
        var last = output.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0)
                   ?? throw new InvalidOperationException("the address lookup printed nothing");
        try
        {
            using var doc = JsonDocument.Parse(last);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException("the address lookup's answer isn't a JSON object");
            return doc.RootElement.Clone();
        }
        catch (JsonException e)
        {
            throw new InvalidOperationException("the address lookup's answer isn't JSON: " + e.Message, e);
        }
    }
}
