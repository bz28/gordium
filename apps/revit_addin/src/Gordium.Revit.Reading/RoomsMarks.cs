using System.Globalization;

namespace Gordium.Revit.Reading;

// Setup's Rooms & marks screen (Linear GOD-21, the Setup redesign Ben approved on 2026-12-19: "Which rooms are for
// sleeping?"). One compact list of the rooms by level, each ticked where SleepingRooms.Rows ticks it (its name, a bed
// drawn, its Revit Occupancy or Department, its mark), with a chip saying which; then the in-model marks that sat in the
// "More facts (optional)" fold under "IN THE MODEL" (SetupSteps.MoreLines). Nothing new is detected here: the ticks, the
// writes and the "not a sleeping room" statement are SleepingRooms' own. Revit-free: decided and tested here.

/// <summary>The rooms of one level on the list.</summary>
/// <param name="Level">The level's name as the model names it ("No level" for a room with none).</param>
/// <param name="Rooms">Its rooms, in the model's order.</param>
public sealed record RoomLevel(string Level, IReadOnlyList<SleepingRoomRow> Rooms)
{
    /// <summary>How many of its rooms are ticked.</summary>
    public int Ticked => Rooms.Count(r => r.Ticked);
}

public static class RoomsMarks
{
    /// <summary>The screen's question (GOD-21's step 3 redesign, Ben 2026-12-19).</summary>
    public const string Question = "Check what Gordium read from the model";

    /// <summary>The heading over what is not done yet ("NEEDS YOU · 4").</summary>
    public static string NeedsHeading(int count) => $"NEEDS YOU · {count}";

    /// <summary>The heading over what is done (Ben's design bar, 2026-12-19: done cards under "All set").</summary>
    public const string SetHeading = "ALL SET";

    /// <summary>The line above the footer: a blank never passes.</summary>
    public const string BlankNote = "Anything left blank shows as “needs review” in the results, never a pass.";

    /// <summary>Inside a Review: what a suggestion is, and that nothing is written until accepted.</summary>
    public const string NothingSaved = "Nothing is saved until you accept.";

    /// <summary>Inside a Review: what an element with no suggestion leaves.</summary>
    public const string NoSuggestionNote = "Any left with no suggestion stays “needs review” until you mark it.";

    /// <summary>The key of the sleeping rooms' item.</summary>
    public const string SleepingKey = "sleeping_room";

    /// <summary>The sub-line under the question: "Most of it is set. 4 things need you.", or that all is set.</summary>
    public static string SubLine(int needs, int done) => needs == 0 ? "Everything Gordium read is set."
        : (done >= needs ? "Most of it is set. " : "") + (needs == 1 ? "1 thing needs you." : $"{needs} things need you.");

    /// <summary>Each line's plain name and what it is for, by its key (the mark's own name stays on its hover).</summary>
    private static readonly IReadOnlyDictionary<string, (string Name, string For)> Plain = new Dictionary<string, (string, string)>(StringComparer.Ordinal)
    {
        ["sleeping_room"] = ("Sleeping rooms", "the rooms used for sleeping"),
        ["escape_opening"] = ("Escape openings", "which window or door each bedroom escapes by"),
        ["exit_door"] = ("Unit entry doors", "each dwelling’s own exit door"),
        ["exit"] = ("Building exits", "the doors that leave the building"),
        ["operation"] = ("How windows open", "how each window and door type opens"),
        ["clear_opening"] = ("Clear opening size", "from the maker’s sizes"),
        // GOD-79: the two room lists read alike ("Choose what each room is" / "... is used for"): each named by what reads it
        ["room_use"] = ("Room use (escape routes)", "which rooms an escape route may pass through"),
        ["can_be_locked"] = ("Locked rooms", "rooms locked against those passing through"),
        ["pass_through"] = ("Rooms you pass through", "rooms a route may pass through"),
        ["room_function"] = ("Room function (occupant count)", "each room's occupant load factor (BCNYS Table 1004.5)"),
    };

    /// <summary>A line's plain name ("Escape openings"), else its title.</summary>
    public static string PlainName(ChecklistLine l)
    {
        ArgumentNullException.ThrowIfNull(l);
        return Plain.TryGetValue(l.Key, out var p) ? p.Name : l.Title;
    }

    /// <summary>A needs-you card's one status line: "15 suggested · which window or door each bedroom escapes by", or what is
    /// not set yet.</summary>
    public static string NeedsLine(ChecklistLine l)
    {
        ArgumentNullException.ThrowIfNull(l);
        var left = Math.Max(0, l.Total - l.Set);
        // a stamp confirmed per type from the maker's tables: "2 window and door types to confirm from the maker's sizes"
        if (l.Suggestions.Count == 0 && l.Key == ConfirmedKey && Plain.TryGetValue(l.Key, out var c))
            return $"{left} {(left == 1 ? One(l.Noun) : l.Noun)} to confirm {c.For}";
        var state = l.Suggestions.Count > 0 ? $"{l.Suggestions.Count} suggested"
            : l.CountWords is not null ? MarkState(l).TrimEnd('.')
            : $"{left} of {l.Total} {l.Noun} not set";
        return Plain.TryGetValue(l.Key, out var p) ? $"{state} · {p.For}" : state;
    }

    /// <summary>A needs-you card's line in the list's own count words (the exits marked; a room to clear), never the
    /// suggestions' count over them (review round 3 of the walkthrough fixes: "2 suggested" hid "1 to clear").</summary>
    /// <param name="l">The line.</param>
    /// <param name="suggested">Gordium's suggestions still waiting for the architect's click, said after the count words
    /// ("Exits: 7 doors marked as exits · 1 suggested"): GOD-98's live check, a door out offered behind count words that
    /// read as finished.</param>
    public static string OwnLine(ChecklistLine l, int suggested = 0)
    {
        ArgumentNullException.ThrowIfNull(l);
        var state = l.CountWords is not null ? MarkState(l).TrimEnd('.') : NeedsLine(l);
        if (l.CountWords is not null && suggested > 0)
            state += $" · {suggested} suggested";
        return l.CountWords is not null && Plain.TryGetValue(l.Key, out var p) ? $"{state} · {p.For}" : state;
    }

    /// <summary>A needs-you card's line for a list answered on its page (chips or menus): the page's own count, so card
    /// and page agree (Revit walkthrough test16: the card said "1 suggested" over a page saying "All answered"):
    /// "3 of 12 not answered · which window or door each bedroom escapes by", or "All answered · ..." with answers not saved.</summary>
    public static string NeedsLine(ChecklistLine l, int need, int total)
    {
        ArgumentNullException.ThrowIfNull(l);
        var state = need <= 0 ? "All answered" : $"{need} of {total} not answered";
        return Plain.TryGetValue(l.Key, out var p) ? $"{state} · {p.For}" : state;
    }

    /// <summary>A card's tooltip: the parameter the list writes, named once, then why it is asked ("Gordium: Escape opening.
    /// ..."; the line's title only where it says more: walkthrough test16 showed "Gordium: Gordium: Escape opening (Escape
    /// opening)").</summary>
    public static string MarkTip(ChecklistLine l)
    {
        ArgumentNullException.ThrowIfNull(l);
        var name = l.Mark.Name.StartsWith("Gordium: ", StringComparison.Ordinal) ? l.Mark.Name : "Gordium: " + l.Mark.Name;
        var bare = name["Gordium: ".Length..];
        var title = string.Equals(l.Title, bare, StringComparison.OrdinalIgnoreCase) ? "" : $" ({l.Title})";
        return $"{name}{title}. {l.WhyAsked}";
    }

    /// <summary>One of <paramref name="noun"/>: "window and door types" → "window or door type" (an "and" of a list is
    /// one "or" the other; each part's last word's plural s dropped: "windows and doors" → "window or door").</summary>
    public static string One(string noun)
    {
        ArgumentNullException.ThrowIfNull(noun);
        static string Single(string w) => w.EndsWith("ies", StringComparison.Ordinal) ? w[..^3] + "y"
            : w.EndsWith('s') && !w.EndsWith("ss", StringComparison.Ordinal) ? w[..^1] : w;
        return string.Join(" or ", noun.Split(" and ").Select(Single));
    }

    /// <summary>The line confirmed per type from the makers' tables (the clear opening's stamp).</summary>
    private const string ConfirmedKey = "clear_opening";

    /// <summary>The short line under a card after Show: "Selected 33 rooms. Set them in Properties." (a type's mark: "Set
    /// their types in Edit Type."); the long words (<see cref="SetupSteps.SelectedWords"/>) on its hover.</summary>
    public static string SelectedLine(ChecklistLine l)
    {
        ArgumentNullException.ThrowIfNull(l);
        return SelectedLine(l, l.Unset.Count);
    }

    /// <summary>The same for <paramref name="n"/> elements of <paramref name="l"/>'s kind (a set line's saved ones).</summary>
    public static string SelectedLine(ChecklistLine l, int n)
    {
        ArgumentNullException.ThrowIfNull(l);
        if (n == 0)
            return NoneFound;
        var what = n == 1 ? "Selected 1" : l.PerType ? $"Selected {n} elements" : $"Selected {n} {l.Noun}";
        return what + (l.PerType ? (n == 1 ? ". Set its type in Edit Type." : ". Set their types in Edit Type.")
                                 : (n == 1 ? ". Set it in Properties." : ". Set them in Properties."));
    }

    /// <summary>The short line after a set line's Select in model: "Selected 21 rooms holding these values." (already set:
    /// nothing to set, so no instruction; review round 2).</summary>
    public static string SelectedSavedLine(ChecklistLine l, int n)
    {
        ArgumentNullException.ThrowIfNull(l);
        return n == 0 ? NoneFound : n == 1 ? "Selected 1 holding this value." : $"Selected {n} {(l.PerType ? "elements" : l.Noun)} holding these values.";
    }

    /// <summary>Said when none of the elements was found in the model to select.</summary>
    public const string NoneFound = "None of them was found in the model to select.";

    /// <summary>A saved value's tag: "Bedroom 21".</summary>
    public static string SavedTag((string Words, int Count) v) => $"{v.Words} {v.Count}";

    /// <summary>A done line's short count ("7 doors", "12 of 12 window and door types").</summary>
    public static string DoneLine(ChecklistLine l)
    {
        ArgumentNullException.ThrowIfNull(l);
        return l.CountWords is not null ? MarkState(l).TrimEnd('.') : $"{l.Set} of {l.Total} {l.Noun}";
    }

    /// <summary>Whether the sleeping rooms are all decided: rooms drawn, and none left blank after Save (each ticked, or
    /// stated not a sleeping room: SleepingRooms.LeftBlank, the same rule Save writes by).</summary>
    public static bool SleepingDone(IReadOnlyList<SleepingRoomRow> rooms, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(rooms);
        return rooms.Count > 0 && SleepingRooms.LeftBlank(rooms, draft).Count == 0;
    }

    /// <summary>The sleeping rooms' status line: "5 of 12 rooms · 4 from the model" when decided, else how many are
    /// not decided yet.</summary>
    public static string SleepingLine(IReadOnlyList<SleepingRoomRow> rooms, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(rooms);
        if (rooms.Count == 0)
            return "no rooms drawn yet";
        var ticked = rooms.Count(r => r.Ticked);
        var model = rooms.Count(FromModel);
        var words = $"{ticked} of {rooms.Count} {(rooms.Count == 1 ? "room" : "rooms")}" + (model > 0 ? $" · {model} from the model" : "");
        var blank = SleepingRooms.LeftBlank(rooms, draft).Count;
        return blank == 0 ? words : $"{blank} not decided · {words}";
    }

    /// <summary>The level of a room with none.</summary>
    public const string NoLevel = "No level";

    /// <summary>The heading over the in-model marks.</summary>
    public const string MarksHeading = "WHAT THE MODEL CAN’T SHOW";

    /// <summary>Why "the others aren't sleeping rooms" can't be ticked while a level is folded.</summary>
    public const string OpenLevelsFirst = "Open every level first: this says No for every unticked room, the folded ones too.";

    /// <summary>Whether the statement that the unticked rooms aren't sleeping rooms may be made: only with every level
    /// open, so it never says No for a room out of sight (it covers every unticked room, folded or not).</summary>
    public static bool CanStateOthers(IEnumerable<RoomLevel> levels, ISet<string> open)
    {
        ArgumentNullException.ThrowIfNull(levels);
        ArgumentNullException.ThrowIfNull(open);
        return !levels.Any(l => open.Contains(FoldKey(l.Level)));
    }

    /// <summary>The line said with no room drawn.</summary>
    public static string NoRooms(string noun) =>
        $"No rooms are drawn yet. Place Revit rooms in the {noun}'s plans, then tick the ones used for sleeping here.";

    /// <summary>The rooms grouped by level, the levels in the order the model first gives them.</summary>
    public static IReadOnlyList<RoomLevel> Levels(IReadOnlyList<SleepingRoomRow> rooms)
    {
        ArgumentNullException.ThrowIfNull(rooms);
        return rooms.GroupBy(r => string.IsNullOrWhiteSpace(r.Level) ? NoLevel : r.Level!, StringComparer.Ordinal)
                    .Select(g => new RoomLevel(g.Key, g.ToList())).ToList();
    }

    /// <summary>The fold key of a level (kept in the frame's open set while the level is folded).</summary>
    public static string FoldKey(string level) => "rooms.folded:" + level;

    /// <summary>The ticks that came from the model (its name, a bed, its Occupancy or Department): what the architect
    /// only confirms.</summary>
    public static bool FromModel(SleepingRoomRow r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return r.Ticked && r.Source is RoomTickSource.Name or RoomTickSource.Bed or RoomTickSource.Note;
    }

    /// <summary>The sticky count line: "5 of 12 rooms are sleeping rooms · 4 ticked from the model".</summary>
    public static string Count(IReadOnlyList<SleepingRoomRow> rooms)
    {
        ArgumentNullException.ThrowIfNull(rooms);
        var ticked = rooms.Count(r => r.Ticked);
        var words = rooms.Count == 1 ? $"{ticked} of 1 room is a sleeping room" : $"{ticked} of {rooms.Count} rooms are sleeping rooms";
        var model = rooms.Count(FromModel);
        return model > 0 ? words + $" · {model} ticked from the model" : words;
    }

    /// <summary>A level's heading: "LEVEL 2", and folded, what it holds: "LEVEL 3 · 7 ROOMS, 2 TICKED".</summary>
    public static string LevelHeading(RoomLevel level, bool folded)
    {
        ArgumentNullException.ThrowIfNull(level);
        var name = level.Level.ToUpperInvariant();
        if (!folded)
            return name;
        var rooms = level.Rooms.Count == 1 ? "1 ROOM" : $"{level.Rooms.Count} ROOMS";
        return $"{name} · {rooms}, {level.Ticked} TICKED";
    }

    /// <summary>A mark's state with what Gordium suggests for it, folded ("not set yet · 10 suggested"), so a folded
    /// mark still says it has suggestions to look at.</summary>
    public static string MarkLine(ChecklistLine l)
    {
        ArgumentNullException.ThrowIfNull(l);
        return l.Suggestions.Count == 0 ? MarkState(l) : $"{MarkState(l)} · {l.Suggestions.Count} suggested";
    }

    /// <summary>The button that accepts every suggestion of a mark, inside its "Why?" fold under the list of them.</summary>
    public static string AcceptAll(int count) => count == 1 ? "Accept the suggestion" : $"Accept all {count}";

    /// <summary>The chip beside a room: where Gordium's tick (or the architect's change) comes from, or null where a chip
    /// adds nothing (a room already saved in the model, or one nothing ticks: the live eval of GOD-21 had "saved" on
    /// every row).</summary>
    public static string? Chip(SleepingRoomRow r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return r.Source switch
        {
            RoomTickSource.Name => "room name",
            RoomTickSource.Bed => "bed drawn",
            RoomTickSource.Note => "room data",
            RoomTickSource.You => r.Ticked ? "you ticked" : r.ByYou ? "you unticked" : "left blank by you",
            _ => null,
        };
    }

    /// <summary>A room's area in whole square feet ("132 sf"), or null when not read (or not positive).</summary>
    public static string? AreaWords(SleepingRoomRow r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return r.Area is { } a && a > 0 ? Math.Round(a, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture) + " sf" : null;
    }

    /// <summary>The in-model marks listed under the rooms: every line of the checklist with something drawn
    /// (<see cref="SetupSteps.MoreLines"/>), less the sleeping rooms, which the list above is.</summary>
    public static IReadOnlyList<ChecklistLine> Marks(SetupScreen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        return SetupSteps.MoreLines(screen).Where(l => l.Key != SetupSteps.SleepingRoomsKey).ToList();
    }

    /// <summary>A mark's state under its title: "not set yet", or its count ("3 of 10 doors marked.").</summary>
    public static string MarkState(ChecklistLine l)
    {
        ArgumentNullException.ThrowIfNull(l);
        return l.Set == 0 && l.Total > 0 && l.CountWords is null ? "not set yet" : SetupSteps.LineCount(l);
    }
}
