using System.Text.Json;

namespace Gordium.Revit.Reading;

/// <summary>
/// The building facts a check said a Setup answer can still settle a row with (the worker's <c>setup_facts</c>:
/// design_checker/setup_facts.py, the needs-review audit of 2026-11-29): the Setup form asks only these, its always-asked
/// facts and what is set (<see cref="SetupFacts.Shown"/>). Words only: a fact left out is never read as answered.
/// </summary>
public static class SetupSettles
{
    /// <summary>The facts a check's list rests on as the model holds them now (the always-asked core and the use):
    /// a list kept from a check is used only while these are the same (a change in Project Information, Properties
    /// or an undo since may change what settles).</summary>
    public static string Basis(RevitModel model) =>
        string.Join("\u001f", SetupFacts.AlwaysAsked.Append(Marks.Use)
            .Select(m => SetupFacts.Value(model, m) is { HasValue: true } v ? m.Name + "=" + v.ToString() : m.Name + "="));

    /// <summary>Each fact's topics: the check sets of the results it can settle, or <see cref="CheckSetCatalog.All"/>
    /// where it can move results of any topic (the worker's <c>setup_fact_sets</c>, design_checker/egress.py), or null
    /// where the answer says none or says it in a form Gordium doesn't read: then no fact is folded away.</summary>
    public static IReadOnlyDictionary<string, IReadOnlySet<string>>? ReadSets(JsonElement result)
    {
        if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty("setup_fact_sets", out var map)
            || map.ValueKind != JsonValueKind.Object)
            return null;
        var out_ = new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal);
        foreach (var fact in map.EnumerateObject())
        {
            if (fact.Value.ValueKind != JsonValueKind.Array)
                return null;
            var sets = new HashSet<string>(StringComparer.Ordinal);
            foreach (var s in fact.Value.EnumerateArray())
            {
                if (s.ValueKind != JsonValueKind.String || s.GetString() is not { Length: > 0 } key)
                    return null;                          // one not read: never a fact folded on it
                sets.Add(key);
            }
            if (sets.Count == 0)
                return null;
            out_[fact.Name] = sets;
        }
        return out_;
    }

    /// <summary>The facts that settle only results of topics turned off: each of whose topics is a set the catalog
    /// knows and the choice turns off (never one of any topic, <see cref="CheckSetCatalog.All"/>, nor one with a topic
    /// Gordium doesn't know). Empty with every topic on, or when the topics, the catalog or the choice aren't known:
    /// then nothing is folded. The form folds these (never drops them); left blank, their results stay in review.</summary>
    public static IReadOnlySet<string> OffTopic(IReadOnlyDictionary<string, IReadOnlySet<string>>? sets, CheckSetCatalog? catalog,
                                                CheckSetChoice? choice)
    {
        var none = new HashSet<string>(StringComparer.Ordinal);
        if (sets is null || catalog is null || choice is null || choice.IsAll(catalog))
            return none;
        var on = choice.On(catalog).ToHashSet(StringComparer.Ordinal);
        return sets.Where(kv => kv.Value.All(s => s != CheckSetCatalog.All && catalog.Set(s) is not null && !on.Contains(s)))
                   .Select(kv => kv.Key).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Each fact's count of the rules an answer to it can settle (the worker's <c>setup_fact_rules</c>: plan A3,
    /// the building checklist asks the biggest first), or null where the answer says none or says it in a form Gordium
    /// doesn't read: then the checklist keeps its own order. Words only: an order, never a verdict.</summary>
    public static IReadOnlyDictionary<string, int>? ReadRules(JsonElement result)
    {
        if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty("setup_fact_rules", out var map)
            || map.ValueKind != JsonValueKind.Object)
            return null;
        var out_ = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var fact in map.EnumerateObject())
        {
            if (fact.Value.ValueKind != JsonValueKind.Number || !fact.Value.TryGetInt32(out var n) || n < 0)
                return null;                              // one not read: the order as it was, never a guess
            out_[fact.Name] = n;
        }
        return out_;
    }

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
