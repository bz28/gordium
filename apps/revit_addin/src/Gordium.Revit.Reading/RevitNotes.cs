using System.Text.RegularExpressions;

namespace Gordium.Revit.Reading;

/// <summary>What the architect already writes in Revit, read as suggestions only (the labelling decision,
/// docs/decisions/2026-12-05_labelling.md): a room's Occupancy and Department, a window's or door's Comments, its type's
/// Comments, type name and family name. Nothing read here is written by itself: each is a <see cref="Suggestion"/> the
/// architect accepts, saying what it is based on, and none is sent to the checker as a fact. One reading reaches what is
/// sent, always towards review: a Room left unplaced whose Occupancy or Department says sleeping is sent as a possible
/// bedroom, its rows in review (SleepingRooms.MayBe). Revit-free and tested.
/// <para>The safety rules: a note is read only as its whole, one of a few affirmative forms (an allowlist: "EGRESS",
/// "Egress window W-7", "EERO", "EGRESS DOOR"; a type name of the note's word beside its operation and codes); anything
/// else, a negation, a doubt, a misspelling, a word run into others, is read as nothing, as is blank or missing; a text
/// of the element that mentions the word without being read whole stops every text of it; a room's field likewise
/// (read as its whole only). Nothing here is ever a suggested No (a No could hide a bedroom or an escape
/// opening).</para></summary>
public static class RevitNotes
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    /// <summary>How a note is read: as its whole, never a word inside it (the labelling decision's allowlist, 2026-12-06:
    /// a list of what negates or doubts a note grew every review round, so only affirmative forms are read now). A
    /// note's words, in capitals, every mark but letters and digits a space ("Egress-Window (W-7)" is EGRESS WINDOW W 7).
    /// Anything else the architect wrote ("NOT EGRESS", "Egress?", "verify egress", "egress, sill too high") is read as
    /// nothing; a "?" anywhere is doubt.</summary>
    private static List<string> Tokens(string text) =>
        [.. Regex.Split(text.ToUpperInvariant(), "[^A-Z0-9]+").Where(t => t.Length > 0)];

    private static readonly HashSet<string> Nouns = new(StringComparer.Ordinal) { "WINDOW", "WIN", "WDW", "DOOR", "DR", "OPENING" };

    /// <summary>The words a type or family name may hold beside the note's word: its operation (Gordium's own list), a
    /// noun, an operation code (<see cref="Codes"/>) or anything with a digit ("3040", "36X60").</summary>
    private static readonly HashSet<string> NameWords = new(StringComparer.Ordinal)
    {
        "CASEMENT", "DOUBLE", "SINGLE", "HUNG", "HORIZONTAL", "SLIDER", "SLIDING", "AWNING", "HOPPER", "PIVOT", "TILT", "TURN",
        "SIDE", "HINGED",
    };

    /// <summary>The window and door codes a type name may carry, each an operation's ("CW" casement, "DH" double hung):
    /// a closed list, so a short word ("NO", "NA") is never read as one (the fresh review of the allowlist).</summary>
    private static readonly HashSet<string> Codes = new(StringComparer.Ordinal) { "CW", "DH", "SH", "AW", "HP", "SL", "HS", "TT", "SD" };

    /// <summary>The note's own word at the start of its words, and how many words it takes: "egress" (EGRESS), or
    /// "escape" (EERO, E E R O, ESCAPE, EMERGENCY ESCAPE, EMERGENCY ESCAPE AND RESCUE); else null.</summary>
    private static (string Kind, int Length)? Keyword(List<string> t, int i)
    {
        string At(int k) => i + k < t.Count ? t[i + k] : "";
        if (At(0) == "EGRESS")
            return ("egress", 1);
        if (At(0) == "EERO")
            return ("escape", 1);
        if (At(0) == "E" && At(1) == "E" && At(2) == "R" && At(3) == "O")
            return ("escape", 4);
        if (At(0) == "ESCAPE")
            return ("escape", 1);
        if (At(0) == "EMERGENCY" && At(1) == "ESCAPE")
            return At(2) == "AND" && At(3) == "RESCUE" ? ("escape", 4) : ("escape", 2);
        return null;
    }

    /// <summary>A Comments note read whole: the note's word, then at most a noun (WINDOW, DOOR, OPENING), then at most a
    /// tag (a word with a digit, or a letter and a number: "W-7", "2"). "EGRESS", "Egress window", "EERO", "EGRESS DOOR",
    /// "Egress opening W-7"; null for anything else.</summary>
    private static string? CommentKind(string text)
    {
        if (text.Contains('?', StringComparison.Ordinal))
            return null;
        var t = Tokens(text);
        if (Keyword(t, 0) is not { } k)
            return null;
        var rest = t.Skip(k.Length).ToList();
        if (rest.Count > 0 && Nouns.Contains(rest[0]))
            rest.RemoveAt(0);
        bool Tag(List<string> r) => r.Count == 0 || r.Count == 1 && r[0].Any(char.IsDigit)
                                    || r.Count == 2 && r[0].Length == 1 && r[1].All(char.IsDigit);
        return Tag(rest) ? k.Kind : null;
    }

    /// <summary>A type or family name read whole: the note's word once, and every other word one of
    /// <see cref="NameWords"/>, a noun, an operation code, or a word with a digit ("CW 3040 EGRESS",
    /// "Egress-Casement", "Casement Egress 24x48"); null for anything else ("Non-egress casement", "Egress check").</summary>
    private static string? NameKind(string text)
    {
        if (text.Contains('?', StringComparison.Ordinal))
            return null;
        var t = Tokens(text);
        string? kind = null;
        for (var i = 0; i < t.Count;)
        {
            if (Keyword(t, i) is { } k)
            {
                if (kind is not null)
                    return null;                                 // twice, or both words: which it is isn't plain
                kind = k.Kind;
                i += k.Length;
                continue;
            }
            var w = t[i++];
            // a single letter only as a tag's, before a number ("W 7"): never a short word, "NO", "NA" (fresh review)
            if (w.Length == 1 && i < t.Count && t[i].All(char.IsDigit))
                continue;
            if (!(NameWords.Contains(w) || Nouns.Contains(w) || Codes.Contains(w) || w.Any(char.IsDigit)))
                return null;
        }
        return kind;
    }

    /// <summary>One note read: what it says (as written), and where (in words: "its Comments").</summary>
    public sealed record Note(string Where, string Text)
    {
        /// <summary>The basis words: "its Comments say \"EGRESS WINDOW\"".</summary>
        public string Basis => $"{Where} {(Where.EndsWith("Comments", StringComparison.Ordinal) ? "say" : "is")} \"{Text.Trim()}\"";
    }

    private static IEnumerable<(string Where, string? Text, bool Comment)> Texts(MarkedElement e) =>
    [
        ("its Comments", e.Comments, true), ("its type's Comments", e.TypeComments, true), ("its type's name", e.Name, false),
        ("its family's name", e.Family, false),
    ];

    /// <summary>The element's note of `kind`, from the first of its texts that reads it whole. A text that holds the note's
    /// word but isn't read whole ("NOT EGRESS" in its Comments, over a type named "EGRESS 3040") reads nothing at all for
    /// the element: its own words override its type's.</summary>
    private static Note? First(MarkedElement e, string kind)
    {
        Note? found = null;
        foreach (var (where, text, comment) in Texts(e))
        {
            if (string.IsNullOrWhiteSpace(text))
                continue;
            var t = Tokens(text);
            if (t.Any(w => RunIn.IsMatch(w)))
                return null;                                     // "NONEGRESS": the word run into another (review round 3)
            var mentions = Enumerable.Range(0, t.Count).Any(i => Keyword(t, i) is not null);
            if (!mentions)
                continue;
            var read = comment ? CommentKind(text) : NameKind(text);
            if (read is null)
                return null;                                     // it says something else about it: nothing read
            if (read == kind)
                found ??= new(where, text);
            else
                return null;                                     // another text calls it the other thing
        }
        return found;
    }

    // the note's word run into other letters ("NONEGRESS", "NOEGRESS", "EGRESSNO"): never read, and never a Yes either
    // (review round 2 of the labelling eval, 2026-12-06)
    private static readonly Regex RunIn = new("[A-Z](EGRESS|EERO|ESCAPE)|(EGRESS|EERO|ESCAPE)[A-Z]", RegexOptions.CultureInvariant);

    /// <summary>The first text of the element that mentions an escape or egress word but isn't read whole ("NOT EGRESS",
    /// "Non-egress", "Egress?", "EGRESS N/A"), or null: the architect's own words say something else of it, so no rule
    /// suggests it Yes as an escape opening or the exit door (the labelling eval, 2026-12-06: a door noted "NOT EGRESS"
    /// was still suggested as the exit door, from its being a door to the outside).</summary>
    public static Note? Contrary(MarkedElement e)
    {
        ArgumentNullException.ThrowIfNull(e);
        foreach (var (where, text, comment) in Texts(e))
        {
            if (string.IsNullOrWhiteSpace(text))
                continue;
            var t = Tokens(text);
            if (Enumerable.Range(0, t.Count).Any(i => Keyword(t, i) is not null) && (comment ? CommentKind(text) : NameKind(text)) is null)
                return new(where, text);
            if (t.Any(w => RunIn.IsMatch(w)))              // "NONEGRESS", "NOEGRESS": the word run into another
                return new(where, text);
        }
        return null;
    }

    /// <summary>A window's note that it is an escape opening (EGRESS, EERO or escape, read whole), or a door's (EERO or
    /// escape: EGRESS on a door is its exit, <see cref="ExitDoor"/>); null for none.</summary>
    public static Note? EscapeOpening(MarkedElement e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return MarkReading.KindOf(e) switch
        {
            MarkedKind.Window => First(e, "escape") ?? First(e, "egress"),
            MarkedKind.Door => First(e, "escape"),
            _ => null,
        };
    }

    /// <summary>A door's note that it is the required exit door (EGRESS, read whole, where no text of it calls it an
    /// escape opening); null for none, or for anything but a door.</summary>
    public static Note? ExitDoor(MarkedElement e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return MarkReading.KindOf(e) == MarkedKind.Door ? First(e, "egress") : null;
    }

    /// <summary>A room's Revit field that says it is for sleeping as its whole (<see cref="SleepingRooms.WholeSays"/> on
    /// its Occupancy, then its Department), or null. Read only where the room's name is blank or a bare number or code
    /// (<see cref="NameSaysNothing"/>): a room named for itself, a kitchen or a garage, is never overruled by a field that is
    /// often the whole unit's.</summary>
    public static Note? Sleeping(MarkedElement room)
    {
        ArgumentNullException.ThrowIfNull(room);
        if (!NameSaysNothing(room.Name))
            return null;
        foreach (var (where, text) in ReadableFields(room))
            if (SleepingRooms.WholeSays(text) is not null)
                return new(where, text!);
        return null;
    }

    /// <summary>Whether a room's name says nothing a field could overrule: blank, or only a number or code.</summary>
    public static bool NameSaysNothing(string? name) => string.IsNullOrWhiteSpace(name) || BareName.IsMatch(name);

    /// <summary>A name that is only a number or a code, a digit in it ("101", "Room 101", "Rm 2B", "Space 3", "Unit 4A",
    /// "B2"; never a letter alone, "K", or an ordinal, "2nd": plan abbreviations of a room): any word would
    /// name the room itself (a dining room, a garage, a laundry), which a unit-wide field never overrules (the fresh review
    /// of the final commit, 2026-12-06).</summary>
    // Revit's own default name, "Room" (or "Rm", "Space", "Unit") with no number, says nothing either (the labelling eval,
    // 2026-12-06: a room left named "Room" with Occupancy "Bedroom" was never suggested); "Room (5)" too
    private static readonly Regex BareName = new(
        @"^\s*(?:(?:room|rm|space|unit)\.?\s*(?:[#.\-]?\s*[A-Za-z]?\d+[A-Za-z]?)?(?:\s*\(\s*\d+\s*\))?|[#.\-]?\s*[A-Za-z]?\d+[A-Za-z]?)\s*$", Options);

    /// <summary>A room's Occupancy and Department that may be read, in that order: none at all when either mentions a
    /// room word without being one as its whole ("Not a bedroom", "2BR Unit A", "Residence Hall"): it says something
    /// else about the room, so neither field is read (one rule for the Sleeping, Function and Use suggestions); else each
    /// written one. A field naming no room word ("R-2") is simply not read.</summary>
    public static IReadOnlyList<(string Where, string? Text)> ReadableFields(MarkedElement room)
    {
        ArgumentNullException.ThrowIfNull(room);
        var all = Fields(room).Where(f => !string.IsNullOrWhiteSpace(f.Text)).ToList();
        return all.Any(f => Mentions(f.Text!) && !Whole(f.Text!)) ? [] : all;
    }

    private static bool Whole(string text) => !text.Contains('?', StringComparison.Ordinal)
        && (SleepingRooms.WholeSays(text) is not null || MarkingList.UseFromWholeText(text) is not null
            || MarkingList.FunctionFromName(text, null, ["R-2"], "multiple_family") is not null);

    private static bool Mentions(string text) => SleepingRooms.Read(text).Says is not null || SleepingRooms.Read(text).PartOf is not null
        || MarkingList.UseFromName(text) is not null || FunctionWord.IsMatch(text);

    private static readonly Regex FunctionWord = new(@"mech|boiler|furnace|storage|store\s*room|stock|living", Options);

    /// <summary>A room's Occupancy and Department, in that order, with where each is in words.</summary>
    public static IEnumerable<(string Where, string? Text)> Fields(MarkedElement room)
    {
        ArgumentNullException.ThrowIfNull(room);
        return [("its Revit Occupancy", room.Occupancy), ("its Revit Department", room.Department)];
    }
}
