using System.Text.RegularExpressions;

namespace Gordium.Revit.Reading;

/// <summary>
/// The one setting that turns zoning on or off in the Revit add-in (Linear GOD-109, Ben's decision of 2026-12-21: "hide
/// zoning behind a switch; keep a State + ZIP field and one 'Zoning: not checked' line; delete nothing"). Off (as
/// shipped now): Setup asks only the project's state and ZIP code (enough to pick the state's codes and to refuse a New
/// York City project), never a street address, a Look up, a zoning district or a zoning option; the check is sent as at
/// a place Gordium has no zoning for (no place found by a Look up, no district, no lot facts), with the lot fact
/// <see cref="Fact"/>, so the checker runs no zoning rule and its results carry one "Zoning: not checked" line
/// (design_checker/code_books.py). Nothing is deleted: the zoning code stays, and a project's saved address, place and
/// district stay in the model, unread, for when the switch is turned back on.
/// </summary>
public static class ZoningSwitch
{
    /// <summary>THE switch: whether the add-in offers and checks zoning. Off until Gordium has enough local zoning data
    /// (GOD-109). Turning it on brings back the address, Look up, district and zoning checks as they were.</summary>
    public const bool Shipped = false;

    private static readonly AsyncLocal<bool?> Here = new();
    private static bool? _process;

    /// <summary>Whether zoning is on now: <see cref="Shipped"/>, unless a test or the renders tool set it otherwise.</summary>
    public static bool On => Here.Value ?? _process ?? Shipped;

    /// <summary>For the test assemblies and the renders tool only: the switch for the whole process (null: as shipped).
    /// The tests keep the zoning code tested with it on; each test of the shipped state turns it off for itself
    /// (<see cref="Scoped"/>).</summary>
    public static void ForProcess(bool? on) => _process = on;

    /// <summary>For tests and the renders tool only: the switch for this flow of work until the result is disposed (a
    /// test's own, never another test's running beside it).</summary>
    public static IDisposable Scoped(bool on)
    {
        var before = Here.Value;
        Here.Value = on;
        return new Undo(() => Here.Value = before);
    }

    private sealed class Undo(Action undo) : IDisposable
    {
        private Action? _undo = undo;

        public void Dispose()
        {
            _undo?.Invoke();
            _undo = null;
        }
    }

    /// <summary>The lot fact a check sends while zoning is off: the checker then says zoning wasn't checked in these
    /// words, never a place's own "no rulebook here" (design_checker/code_books.py ZONING_OFF).</summary>
    public const string Fact = "zoning_off";

    /// <summary>With zoning off, the lot facts a code book in use reads: the union of what the worker says each book
    /// reads (<paramref name="read"/>, its <c>facts_read</c>) over the books in use (<paramref name="books"/>: the ones
    /// ticked, null for every book it names). Null (every fact asked, sent and checked as before) with zoning on, or with
    /// no map from the worker. Derived, never a hand list: with zoning off the place's zoning isn't a book there, so
    /// its facts drop out on their own.</summary>
    public static IReadOnlySet<string>? LotFactsInUse(IReadOnlyDictionary<string, IReadOnlyList<string>>? read, IReadOnlyCollection<string>? books)
    {
        if (On || read is null)
            return null;
        return read.Where(kv => books is null || books.Contains(kv.Key)).SelectMany(kv => kv.Value).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Whether a fact <paramref name="mark"/> holds is read by a book in use (<see cref="LotFactsInUse"/>): every
    /// fact that isn't a lot fact (<c>facts.</c>), and every one while the set isn't known. A fact not read is never
    /// asked, sent or counted as missing; its saved value stays in the model, unread.</summary>
    public static bool Reads(IReadOnlySet<string>? inUse, MarkDefinition mark)
    {
        var fact = FactTopics.FactOf(mark);
        return inUse is null || !fact.StartsWith("facts.", StringComparison.Ordinal) || inUse.Contains(fact["facts.".Length..]);
    }

    /// <summary>The one line the results and Setup say of zoning while it is off.</summary>
    public const string NotChecked = "Zoning: not checked";

    /// <summary>The results' line for zoning while it is off, where a filter would have said it "Hidden".</summary>
    public const string NotCheckedLine = "Zoning: not checked for now (review it against the local code)";

    /// <summary>Why, said under <see cref="NotChecked"/> in Setup (the checker's own words in the results).</summary>
    public const string Why = "Gordium doesn't check zoning for now: it checks the building codes. Review zoning against the local zoning code yourself.";
}

/// <summary>
/// The project's state and ZIP code, read from and written into its address (Gordium: Address) while zoning is off
/// (<see cref="ZoningSwitch"/>): the same strict ending the checker reads (rule_format.place.state_zip: "..., NY 14850",
/// "NY, 14850-1234", a closing "USA"), so the form and the check agree on which codes apply. A street address already
/// saved is kept: a new state and ZIP code replaces only its ending.
/// </summary>
public static class StateZip
{
    // rule_format/place.py _STATE_ZIP_AT_END, word for word
    private static readonly Regex AtEnd = new(
        @"(?:^|[\s,])([A-Za-z]{2})\s*,?\s+(\d{5})(?:-\d{4})?(?:\s*,?\s*(?:usa|u\.s\.a\.|united states))?\s*\.?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The field's label, its hint and the words when it is needed.</summary>
    public const string Label = "State and ZIP code", Hint = "NY 14850",
        Needed = "Needed to know which codes apply: type the project's state and ZIP code (NY 14850).";

    /// <summary>The address as the checker reads it (rule_format.place._one_line): its lines joined by ", ", one space
    /// between words, no comma, period or space at its ends.</summary>
    public static string OneLine(string? address) =>
        string.Join(' ', Regex.Replace(address ?? "", @"[\r\n]+", ", ").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim(' ', ',', '.');

    /// <summary>"NY 14850": the address's state and ZIP code, from its strict ending, or null when it has none.</summary>
    public static string? Of(string? address)
    {
        var m = AtEnd.Match(OneLine(address));
        return m.Success ? m.Groups[1].Value.ToUpperInvariant() + " " + m.Groups[2].Value : null;
    }

    /// <summary>The address without its state and ZIP code ending (the street and town kept for later), or all of it
    /// when it has none.</summary>
    public static string Street(string? address)
    {
        var one = OneLine(address);
        var m = AtEnd.Match(one);
        return (m.Success ? one[..m.Index] : one).Trim(' ', ',', '.');
    }

    /// <summary>The address to save when <paramref name="typed"/> is typed in the field over <paramref name="saved"/>:
    /// the saved street and town, then the state and ZIP code typed ("109 E Seneca St, Ithaca, NY 14850"); only what is
    /// typed where nothing was saved.</summary>
    public static string Into(string? saved, string? typed)
    {
        var street = Street(saved);
        var t = OneLine(typed);
        return street.Length == 0 ? t : t.Length == 0 ? street : street + ", " + t;
    }

    /// <summary>What the field shows: the state and ZIP code of the address chosen in the form (as typed, while it is
    /// typed), else of the saved one.</summary>
    public static string Shown(string? chosen, string? saved)
    {
        if (chosen is null)
            return Of(saved) ?? "";
        var street = Street(saved);
        var one = OneLine(chosen);
        return street.Length > 0 && one.StartsWith(street, StringComparison.Ordinal) ? one[street.Length..].TrimStart(' ', ',') : one;
    }
}
