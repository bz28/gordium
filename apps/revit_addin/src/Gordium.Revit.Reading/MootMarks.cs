using System.Text.RegularExpressions;

namespace Gordium.Revit.Reading;

/// <summary>Which windows and doors need no escape-opening or exit-door mark because the law makes it moot, so the
/// Setup checklist doesn't ask for them (the labelling decision, docs/decisions/2026-12-05_labelling.md). The checker
/// decides it again from what the add-in sends (model_measurement/interior/moot.py, the source of truth); this side only
/// chooses what to ask, and errs towards asking: a mark it doesn't ask that the checker still needs shows in the results
/// as before, never as a pass. Revit-free and tested.
/// <list type="bullet">
/// <item>Escape opening: a window or door between two Rooms, neither of which is or may be outdoors (an emergency escape
/// and rescue opening opens to the outside: R319.1, BCNYS 1031.2). The checker also sets aside a window of a Room
/// marked not a sleeping room where the house law governs and the house says it has no basements, habitable attics or
/// sleeping lofts (moot.py); the checklist never leaves that one unasked, since which code governs is the checker's to
/// decide on facts the form doesn't read (review of the final commit, 2026-12-06: the Building Code's check never reads
/// those ticks).</item>
/// <item>Exit door: a door between two Rooms, neither of which is or may be outdoors (the required egress door opens to
/// the outside: RCNYS R318.1, R318.2).</item>
/// </list>
/// A Room is "maybe outdoors" when its name or Gordium: Function holds a porch, balcony, deck or terrace root
/// (routes/outdoor.py) or one of moot.py's wider words (a patio, a lanai, a yard drawn as a Room).</summary>
public static class MootMarks
{
    /// <summary>The words a Room's name or function may hold that make it maybe outdoors: routes/outdoor.py's roots and
    /// moot.py's MAY_BE_OUTSIDE, every one (a test reads both from Python).</summary>
    public static readonly IReadOnlyList<string> OutdoorWords =
    [
        "porch", "balcon", "deck", "terrac", "patio", "lanai", "veranda", "loggia", "breezeway", "carport", "stoop", "court",
        "yard", "garden", "roof", "exterior", "outdoor", "outside", "gallery", "pergola", "gazebo", "screen",
        // the labelling eval (2026-12-06): a window well or areaway, a bulkhead, an "Ext." stair or landing, a walkway or
        // sidewalk, a fire escape; regular expressions as moot.py writes them ("well" a word of its own or after window,
        // light, egress: "Window_Well", "Lightwell", never a "Stairwell")
        @"(?<![a-z])well(?![a-z])", @"window[\W_]*well", @"light[\W_]*well", @"egress[\W_]*well", @"area[\W_]*way", "bulkhead",
        @"(?<![a-z])ext(?![a-z])", @"(?<![a-z])ext[\W_]*stair", @"(?<![a-z])ext[\W_]*landing", "walkway", "sidewalk",
        @"fire[\W_]*escape",
    ];

    private static readonly Regex MaybeOutdoors = new(string.Join("|", OutdoorWords), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Why an escape-opening mark isn't asked, in the checklist's words.</summary>
    public const string EscapeWhy = "between two rooms: an escape opening opens to the outside";

    /// <summary>Why an exit-door mark isn't asked, in the checklist's words.</summary>
    public const string ExitWhy = "between two rooms: the required exit door opens to the outside";

    /// <summary>Whether a Room is or may be outdoors (its name, its number, or its Gordium: Function, as typed). The
    /// number too: the add-in sends the checker "Name (Number)" (InteriorReader.RoomName), so "Entry" numbered "EXT-1" is
    /// maybe outdoors to the checker and stays asked here too (review round 2 of the labelling eval, 2026-12-06).</summary>
    public static bool MayBeOutdoors(MarkedElement room)
    {
        ArgumentNullException.ThrowIfNull(room);
        var function = Marks.Text(MarkReading.Value(room, Marks.RoomFunction));
        return (room.Name is { } n && MaybeOutdoors.IsMatch(n)) || (room.Number is { } num && MaybeOutdoors.IsMatch(num))
               || (function is not null && MaybeOutdoors.IsMatch(function))
               || RoomFunctions.Of(function) is { } f && RoomFunctions.Outdoor.Contains(f);
    }

    /// <summary>The two Rooms an opening is between, both drawn and neither maybe outdoors, or null.</summary>
    private static (MarkedElement A, MarkedElement B)? TwoRooms(OpeningSides? s, IReadOnlyDictionary<string, MarkedElement> rooms)
    {
        if (s?.FromRoom is not { } from || s.ToRoom is not { } to || from == to
            || !rooms.TryGetValue(from, out var a) || !rooms.TryGetValue(to, out var b))
            return null;
        return MayBeOutdoors(a) || MayBeOutdoors(b) ? null : (a, b);
    }

    /// <summary>Whether a window's or door's escape-opening mark is moot: it is between two Rooms.</summary>
    public static bool Escape(OpeningSides? s, IReadOnlyDictionary<string, MarkedElement> rooms)
    {
        ArgumentNullException.ThrowIfNull(rooms);
        return TwoRooms(s, rooms) is not null;
    }

    /// <summary>Whether a door's exit-door mark is moot: it is between two Rooms.</summary>
    public static bool Exit(OpeningSides? s, IReadOnlyDictionary<string, MarkedElement> rooms)
    {
        ArgumentNullException.ThrowIfNull(rooms);
        return TwoRooms(s, rooms) is not null;
    }
}
