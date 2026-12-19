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
    /// <summary>The screen's question.</summary>
    public const string Question = "Which rooms are for sleeping?";

    /// <summary>The level of a room with none.</summary>
    public const string NoLevel = "No level";

    /// <summary>The heading over the in-model marks.</summary>
    public const string MarksHeading = "WHAT THE MODEL CAN’T SHOW";

    /// <summary>The words that put the whole screen off.</summary>
    public const string Later = "Do this later";

    /// <summary>What "Do this later" does, said on its hover: nothing is assumed.</summary>
    public const string LaterTip = "Skips rooms and marks for now. Save still writes the rooms ticked here and any you said are not sleeping rooms; a room or mark left unset makes each result that needs it say needs review and ask for it.";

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
            RoomTickSource.You => r.Ticked ? "you ticked" : "you unticked",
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
