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

    /// <summary>The facts' names (<c>mezzanines</c>, the part after <c>building.</c> in a mark's Feeds), or null where
    /// the answer says none (no Building Code ran, an older worker) or says it in a form Gordium doesn't read: then the
    /// form shows every fact, as before.</summary>
    public static IReadOnlySet<string>? Read(JsonElement result) => Names(result, "setup_facts");

    /// <summary>The building facts nothing the check would run reads (the worker's <c>setup_facts_unread</c>,
    /// design_checker/egress.py _facts_unread: said only where the Residential Code alone governs and runs, each fact
    /// tried against the code choice too), or null where the answer says none (the Building Code or a law for existing
    /// work runs, an older worker) or says it in a form Gordium doesn't read: then every checklist line is shown. The
    /// form leaves out the building checklist's blank lines among them (<see cref="SetupFacts.Shown"/>; Revit eval
    /// 2026-12-15: a house listed every Building Code feature fact). Words only: a fact left out is never answered.</summary>
    public static IReadOnlySet<string>? ReadUnread(JsonElement result) => Names(result, "setup_facts_unread");

    /// <summary>The facts the unread list rests on as the model holds them now: the always-asked core and every fact the
    /// code choice reads (<see cref="GoverningCode.StaleFacts"/>, the use among them). A list kept from a check is used
    /// only while these are the same: a change to one (Follows Building Code Yes, another use, work on an existing
    /// building) may put the building under a code that reads the facts, so every line comes back until the next check.</summary>
    public static string UnreadBasis(RevitModel model) =>
        string.Join("\u001f", SetupFacts.AlwaysAsked.Concat(GoverningCode.StaleFacts).Distinct()
            .Select(m => SetupFacts.Value(model, m) is { HasValue: true } v ? m.Name + "=" + v.ToString() : m.Name + "="));

    /// <summary>A list of fact names under <paramref name="key"/>, or null: none, or one not read.</summary>
    private static IReadOnlySet<string>? Names(JsonElement result, string key)
    {
        if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty(key, out var list)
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
