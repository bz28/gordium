using System.Text.RegularExpressions;

namespace Gordium.Revit.Reading;

/// <summary>What the architect already writes in Revit, read as suggestions only (the labelling decision,
/// docs/decisions/2026-12-05_labelling.md): a room's Occupancy and Department, a window's or door's Comments, its type's
/// Comments, type name and family name. Nothing read here is written by itself: each is a <see cref="Suggestion"/> the
/// architect accepts, saying what it is based on, and none is sent to the checker as a fact. One reading reaches what is
/// sent, always towards review: a Room left unplaced whose Occupancy or Department says sleeping is sent as a possible
/// bedroom, its rows in review (SleepingRooms.MayBe). Revit-free and tested.
/// <para>The safety rules: only a whole word the architect wrote is read, in any case; a word run into others
/// ("EGRESSWIN"), misspelt ("EGRES") or beside a negation anywhere in the same text ("NOT EGRESS", "Non-egress", "No
/// egress", "egress N/A") gives nothing; blank or missing gives nothing; nothing here is ever a suggested No (a No could
/// hide a bedroom or an escape opening).</para></summary>
public static class RevitNotes
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    /// <summary>"EGRESS" as a word: on a window, its escape opening (architects' usual "egress window"); on a door, the
    /// required egress door (R318.2's own term).</summary>
    private static readonly Regex Egress = new(@"(?<![A-Za-z])egress(?![A-Za-z])", Options);

    /// <summary>An emergency escape and rescue opening by its own name: "EERO" (with or without dots) or "escape".</summary>
    private static readonly Regex Escape = new(@"(?<![A-Za-z])(e\.?\s?e\.?\s?r\.?\s?o\.?|escape)(?![A-Za-z])", Options);

    /// <summary>A negation anywhere in the text: then nothing in it is read.</summary>
    private static readonly Regex Negation = new(
        // whole words, and contractions however typed ("isn't", "doesnt", "can't", "cannot": review round 1)
        @"(?<![A-Za-z])(not|non|no|none|n/?a|never|without|w/o|except|remove[ds]?|delete[ds]?|cannot|fail(s|ed|ing)?|" +
        @"n\.?i\.?c|tbd|tbc|under(sized)?|isnt|doesnt|dont|cant|wont|arent|aint|didnt|wasnt|shouldnt|wouldnt|" +
        // and doubt, or too little ("EGRESS?", "Verify egress", "Noncompliant egress", "existing too small": the fresh review
        // of the final commit, 2026-12-06): a note that isn't a plain statement reads nothing
        @"non[A-Za-z]*|verify|check|confirm|maybe|possibl[ey]|pending|insufficient|inadequate|substandard|small)(?![A-Za-z])|" +
        @"[A-Za-z]n['\u2019]t(?![A-Za-z])|\?", Options);

    /// <summary>One note read: what it says (as written), and where (in words: "its Comments").</summary>
    public sealed record Note(string Word, string Where, string Text)
    {
        /// <summary>The basis words: "its Comments say \"EGRESS WINDOW\"".</summary>
        public string Basis => $"{Where} {(Where.EndsWith("Comments", StringComparison.Ordinal) ? "say" : "is")} \"{Text.Trim()}\"";
    }

    private static IEnumerable<(string Where, string? Text)> Texts(MarkedElement e) =>
    [
        ("its Comments", e.Comments), ("its type's Comments", e.TypeComments), ("its type's name", e.Name), ("its family's name", e.Family),
    ];

    private static Note? First(MarkedElement e, Regex word, Regex? not = null)
    {
        // a negation in any of its texts (its own "NOT EGRESS" over a type named "EGRESS") reads nothing at all: the
        // element's own word overrides its type's (review round 1)
        if (Texts(e).Any(t => t.Text is { } x && Negation.IsMatch(x)))
            return null;
        foreach (var (where, text) in Texts(e))
        {
            if (string.IsNullOrWhiteSpace(text) || not?.IsMatch(text) == true)
                continue;
            if (word.Match(text) is { Success: true } m)
                return new(m.Value, where, text);
        }
        return null;
    }

    /// <summary>A window's note that it is an escape opening ("EGRESS", "EERO", "escape"), or a door's ("EERO",
    /// "escape": "EGRESS" on a door is its exit, <see cref="ExitDoor"/>); null for none.</summary>
    public static Note? EscapeOpening(MarkedElement e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return MarkReading.KindOf(e) switch
        {
            MarkedKind.Window => First(e, Escape) ?? First(e, Egress),
            MarkedKind.Door => First(e, Escape),
            _ => null,
        };
    }

    /// <summary>A door's note that it is the required exit door ("EGRESS", where the same text doesn't call it an escape
    /// opening); null for none, or for anything but a door.</summary>
    public static Note? ExitDoor(MarkedElement e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return MarkReading.KindOf(e) == MarkedKind.Door ? First(e, Egress, not: Escape) : null;
    }

    /// <summary>A room's Revit field that says it is for sleeping (<see cref="SleepingRooms.NameSays"/> on its
    /// Occupancy, then its Department), or null. Read only where its name says nothing of its own: a name with a sleeping
    /// word is read on its own (<see cref="SleepingRooms"/>), and one that names part of a bedroom ("Bedroom 2 closet")
    /// or another room (a kitchen, a corridor, a bath: a unit's Occupancy is often the whole unit's) is never overruled.</summary>
    public static Note? Sleeping(MarkedElement room)
    {
        ArgumentNullException.ThrowIfNull(room);
        if (!NameSaysNothing(room.Name))
            return null;
        foreach (var (where, text) in ReadableFields(room))
            if (SleepingRooms.WholeSays(text) is { } word)
                return new(word, where, text!);
        return null;
    }

    /// <summary>Whether a room's name says nothing a field could overrule: no sleeping word, no part-of-a-bedroom word,
    /// no use or function of its own (a kitchen, a corridor, a closet, a bath, a mechanical room).</summary>
    public static bool NameSaysNothing(string? name) => string.IsNullOrWhiteSpace(name) || BareName.IsMatch(name);

    /// <summary>A name that is only a number or a code ("101", "Room 101", "Rm 2B", "Space 3", "Unit 4A"): any word would
    /// name the room itself (a dining room, a garage, a laundry), which a unit-wide field never overrules (the fresh review
    /// of the final commit, 2026-12-06).</summary>
    private static readonly Regex BareName = new(@"^\s*((room|rm|space|unit)\.?\s*)?[#.\-]?\s*\d+[A-Za-z]?(\s*[#.\-]?\s*\d*[A-Za-z]?)?\s*$|^\s*[A-Za-z]\d*\s*$", Options);

    /// <summary>A room's Occupancy and Department that may be read, in that order: none at all when either holds a
    /// negation (review round 2: the one rule for the Sleeping, Function and Use suggestions), else each written one.</summary>
    public static IReadOnlyList<(string Where, string? Text)> ReadableFields(MarkedElement room)
    {
        ArgumentNullException.ThrowIfNull(room);
        var all = Fields(room).ToList();
        return all.Any(f => f.Text is { } x && Negation.IsMatch(x)) ? [] : [.. all.Where(f => !string.IsNullOrWhiteSpace(f.Text))];
    }

    /// <summary>A room's Occupancy and Department, in that order, with where each is in words.</summary>
    public static IEnumerable<(string Where, string? Text)> Fields(MarkedElement room)
    {
        ArgumentNullException.ThrowIfNull(room);
        return [("its Revit Occupancy", room.Occupancy), ("its Revit Department", room.Department)];
    }
}
