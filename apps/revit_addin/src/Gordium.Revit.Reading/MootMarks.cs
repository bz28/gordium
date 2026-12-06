using System.Text.RegularExpressions;

namespace Gordium.Revit.Reading;

/// <summary>Which windows and doors need no escape-opening or exit-door mark because the law makes it moot, so the
/// Setup checklist doesn't ask for them (the labelling decision, docs/decisions/2026-12-05_labelling.md). The checker
/// decides it again from what the add-in sends (model_measurement/interior/moot.py, the source of truth); this side only
/// chooses what to ask, and errs towards asking: a mark it doesn't ask that the checker still needs shows in the results
/// as before, never as a pass. Revit-free and tested.
/// <list type="bullet">
/// <item>Escape opening: a window or door between two Rooms, neither of which is or may be outdoors (an emergency escape
/// and rescue opening opens to the outside: R319.1, BCNYS 1031.2); or one of a single Room marked not a sleeping room,
/// where Project Information says the house has no basements, habitable attics or sleeping lofts (R319.1 asks only
/// those and sleeping rooms).</item>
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
    ];

    private static readonly Regex MaybeOutdoors = new(string.Join("|", OutdoorWords), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The has_none kinds whose claims all rule out a room marked not sleeping being R319.1's other space.</summary>
    private static readonly string[] OtherSpaces = ["basement", "habitable_attic", "sleeping_loft"];

    /// <summary>Why an escape-opening mark isn't asked, in the checklist's words.</summary>
    public const string EscapeWhy = "between two rooms, or in a room not used for sleeping with no basement, attic or loft: " +
                                    "never an escape opening the law asks for";

    /// <summary>Why an exit-door mark isn't asked, in the checklist's words.</summary>
    public const string ExitWhy = "between two rooms: the required exit door opens to the outside";

    /// <summary>Whether a Room is or may be outdoors (its name or its Gordium: Function, as typed).</summary>
    public static bool MayBeOutdoors(MarkedElement room)
    {
        ArgumentNullException.ThrowIfNull(room);
        var function = Marks.Text(MarkReading.Value(room, Marks.RoomFunction));
        return (room.Name is { } n && MaybeOutdoors.IsMatch(n)) || (function is not null && MaybeOutdoors.IsMatch(function))
               || RoomFunctions.Of(function) is { } f && RoomFunctions.Outdoor.Contains(f);
    }

    /// <summary>Whether the model's Project Information says the house has no basements, habitable attics or sleeping
    /// lofts, each claim as it is sent (ticked, nothing drawn against it).</summary>
    public static bool NoOtherSpaces(RevitModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return OtherSpaces.All(k => HasNone.Claims.FirstOrDefault(c => c.Kind == k) is { } kind && HasNone.Read(model, kind).Sent);
    }

    /// <summary>The two Rooms an opening is between, both drawn and neither maybe outdoors, or null.</summary>
    private static (MarkedElement A, MarkedElement B)? TwoRooms(OpeningSides? s, IReadOnlyDictionary<string, MarkedElement> rooms)
    {
        if (s?.FromRoom is not { } from || s.ToRoom is not { } to || from == to
            || !rooms.TryGetValue(from, out var a) || !rooms.TryGetValue(to, out var b))
            return null;
        return MayBeOutdoors(a) || MayBeOutdoors(b) ? null : (a, b);
    }

    /// <summary>Whether a window's or door's escape-opening mark is moot: between two Rooms, or of one Room marked not a
    /// sleeping room in a house with no other space R319.1 asks (<paramref name="noOtherSpaces"/>).</summary>
    public static bool Escape(OpeningSides? s, IReadOnlyDictionary<string, MarkedElement> rooms, bool noOtherSpaces)
    {
        ArgumentNullException.ThrowIfNull(rooms);
        if (TwoRooms(s, rooms) is not null)
            return true;
        if (!noOtherSpaces || s is null || (s.FromRoom is { } f && s.ToRoom is { } t && f != t))
            return false;
        return (s.FromRoom ?? s.ToRoom) is { } id && rooms.TryGetValue(id, out var room)
               && Marks.YesNo(MarkReading.Value(room, Marks.SleepingRoom)) == false && !MayBeOutdoors(room);
    }

    /// <summary>Whether a door's exit-door mark is moot: it is between two Rooms.</summary>
    public static bool Exit(OpeningSides? s, IReadOnlyDictionary<string, MarkedElement> rooms)
    {
        ArgumentNullException.ThrowIfNull(rooms);
        return TwoRooms(s, rooms) is not null;
    }
}
