using System.Text.Json;

namespace Gordium.Revit.Reading;

/// <summary>
/// The building facts a check said a Setup answer can still settle a row with (the worker's <c>setup_facts</c>:
/// design_checker/setup_facts.py, the needs-review audit of 2026-11-29): the Setup form asks only these, its always-asked
/// facts and what is set (<see cref="SetupFacts.Shown"/>). Words only: a fact left out is never read as answered.
/// </summary>
public static class SetupSettles
{
    /// <summary>The facts' names (<c>mezzanines</c>, the part after <c>building.</c> in a mark's Feeds), or null where
    /// the answer says none (no Building Code ran, an older worker) or says it in a form Gordium doesn't read: then the
    /// form shows every fact, as before.</summary>
    public static IReadOnlySet<string>? Read(JsonElement result)
    {
        if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty("setup_facts", out var list)
            || list.ValueKind != JsonValueKind.Array)
            return null;
        var facts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in list.EnumerateArray())
        {
            if (f.ValueKind != JsonValueKind.String || f.GetString() is not { Length: > 0 } name)
                return null;                              // one not read: never a fact hidden on it
            facts.Add(name);
        }
        return facts;
    }
}
