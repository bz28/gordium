namespace Gordium.Revit.Reading;

/// <summary>How step 3 reads and says rooms' names and numbers: a dwelling unit from a room's number, a level's own
/// number, a name in normal case, a sort key. Shown and grouped only: what is written and the draft's names are the
/// model's own. (Kept from the per-room menus of #541, which the flat tick lists replaced: Ben, 2026-12-20.)</summary>
public static class RoomNames
{
    /// <summary>Whether a room number's prefix may be its level's own number, so the number counts rooms on the level,
    /// not in a unit: a word of the level's ("10" of "Level 10", "B1" of "B1 - Basement"), or its number, with at most one
    /// letter before it, equal to any number in the level's name ("L1" or "01" of "Level 1", "01" of "L1", "1st Floor"
    /// or "Level 1 - EL 412.50"). A letter after the number is a unit's ("2B" of "Level 2").
    /// <para>Read broadly (review rounds 4 to 8 swung between too narrow and too wide), and a guess either way writes
    /// nothing wrong: a unit's heading groups the tick list's rows and writes nothing, so a level read as one apartment,
    /// or an apartment read as a level ("A1" of "Building A - Level 1"), costs only a heading. A level spelled
    /// in words ("First Floor") is not read, so its rooms "01-01"... are headed "Apartment 01" (a to-do).</para></summary>
    public static bool IsLevel(string prefix, string? level)
    {
        if (string.IsNullOrWhiteSpace(level) || string.IsNullOrWhiteSpace(prefix))
            return false;
        var p = prefix.Trim();
        if (level.Split([' ', '-', '_', '.'], StringSplitOptions.RemoveEmptyEntries)
                 .Any(w => string.Equals(Number(w), Number(p), StringComparison.OrdinalIgnoreCase)))
            return true;
        var m = System.Text.RegularExpressions.Regex.Match(p, @"^[A-Za-z]?(\d+)$");
        return m.Success && System.Text.RegularExpressions.Regex.Matches(level, @"\d+").Any(d => Number(d.Value) == Number(m.Groups[1].Value));
    }

    /// <summary>A number's digits without its leading zeros, zero itself kept ("00" and "0" are "0": review round 8, a
    /// ground floor numbered 0).</summary>
    private static string Number(string s) => s.TrimStart('0') is { Length: 0 } && s.Length > 0 ? "0" : s.TrimStart('0');

    /// <summary>A heading's or name's sort key: its numbers padded, so "Apartment 2" comes before "Apartment 10".</summary>
    public static string SortKey(string text) =>
        System.Text.RegularExpressions.Regex.Replace(text ?? "", @"\d+", m => m.Value.PadLeft(8, '0'));

    /// <summary>Room-tag abbreviations with a vowel, kept in capitals: a walk-in closet, an accessory dwelling unit.</summary>
    public static readonly IReadOnlySet<string> KeptAbbreviations = new HashSet<string>(["WIC", "ADU"], StringComparer.Ordinal);

    /// <summary>A room's name as a row shows it, in normal case (Ben, 2026-12-19: "BEDROOM 1" is "Bedroom 1", as the
    /// mockup): only a name written all in capitals changes, its first word capitalised and the rest lower case, a word
    /// with no vowel kept (an abbreviation: "BR 2", "MBR", "WIC", "LIVING RM"), and a single letter or a Roman numeral (a
    /// unit's or room's letter: "UNIT A", "BEDROOM 2B", "BEDROOM II"; review round 3); "DEN", "BED 2", "OFF THE HALL" read
    /// as words (review round 2: every word of three letters was kept, "Bedroom OFF THE hall"). Shown only: what is
    /// written and the draft's names are the model's own.</summary>
    public static string NormalCase(string name)
    {
        if (string.IsNullOrEmpty(name) || !name.Any(char.IsLetter) || name.Any(char.IsLower))
            return name ?? "";
        var first = true;
        return System.Text.RegularExpressions.Regex.Replace(name, @"\p{L}+", m =>
        {
            var w = m.Value;
            var keep = w.Length == 1 || w.All(c => c is 'I' or 'V' or 'X')
                       || !w.Any(c => "AEIOUY".Contains(char.ToUpperInvariant(c))) || KeptAbbreviations.Contains(w);
            var said = keep ? w : first ? w[0] + w[1..].ToLowerInvariant() : w.ToLowerInvariant();
            first = false;
            return said;
        });
    }

    /// <summary>A dwelling unit's key from a room's number, as drawn sets number an apartment's rooms: what comes before
    /// its last "-" when one or two letters or digits follow it ("101" of "101-1", "2B" of "2B-3"); else null (the model
    /// names no units: "B-101" is a building's room 101, "BR-1" a bedroom, "2-01" a level's room: never a unit). The
    /// unit part has a digit and two characters or more; the checklist takes it only where two rooms or more share it.</summary>
    public static string? UnitOf(string? number) =>
        number?.Trim() is { Length: > 3 } n && n.LastIndexOf('-') is > 1 and var at && n.Length - at - 1 is 1 or 2
        && n[(at + 1)..].All(char.IsLetterOrDigit) && n[..at].Any(char.IsDigit) ? n[..at].Trim() : null;
}
