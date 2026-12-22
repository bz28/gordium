using System.Text.RegularExpressions;

namespace Gordium.Revit.Reading;

// The Setup form's Sleeping rooms tab (GOD-6, Ben 2026-11-30: "the architect should manually select the sleeping
// rooms"): every room drawn, with a tick for "sleeping room". Gordium pre-ticks from what the model shows (a room's
// name, a bed drawn in it) and always says why ("Ticked because its name says Bedroom"), so nothing is guessed
// silently; the architect confirms or changes each tick. Save writes Gordium: Sleeping room Yes on each ticked room the
// tab showed, and No only on the architect's own untick or their statement (the tab's own tick) covering the rooms it
// showed unticked; any other room stays blank and egress waits on it (never a No of Gordium's: it could hide a
// bedroom). Revit-free: decided and tested here; the Revit layer only reads the rooms and beds, draws the rows and writes.

/// <summary>One room of the Sleeping rooms tab.</summary>
/// <param name="Id">The room's UniqueId.</param>
/// <param name="Name">The room as the architect names it ("Bedroom 1 (101)").</param>
/// <param name="Level">Its level's name, or null.</param>
/// <param name="Ticked">Whether the tab shows it ticked (what Save writes).</param>
/// <param name="Marked">What its Gordium: Sleeping room holds now: true, false, or null when not set.</param>
/// <param name="Why">Why it is ticked or not, in plain words, always said.</param>
/// <param name="ByYou">The architect ticked or unticked it in the tab (not saved yet).</param>
public sealed record SleepingRoomRow(string Id, string Name, string? Level, bool Ticked, bool? Marked, string Why, bool ByYou)
{
    /// <summary>Save changes its mark: not set yet, or set to the other answer.</summary>
    public bool Writes => Marked != Ticked;

    /// <summary>Where its tick comes from (the chip beside it on Setup's Rooms &amp; marks list, GOD-21).</summary>
    public RoomTickSource Source { get; init; } = RoomTickSource.None;

    /// <summary>Its floor area in square feet as Revit computes it, or null when not read.</summary>
    public double? Area { get; init; }

    /// <summary>Gordium ticks it from what the model shows (its name, a bed, its room data) and its mark is blank: what
    /// it shows with no answer of the architect's (GOD-76: a click clears it to blank, never to No).</summary>
    public bool PreTicked { get; init; }
}

/// <summary>Where a room's tick comes from: what <see cref="SleepingRooms.Rows"/> read it by (the same reading as its
/// <see cref="SleepingRoomRow.Why"/>).</summary>
public enum RoomTickSource
{
    /// <summary>Nothing says sleeping: not ticked, no chip.</summary>
    None,

    /// <summary>Its name says it ("Bedroom 2").</summary>
    Name,

    /// <summary>A bed is drawn in it.</summary>
    Bed,

    /// <summary>With no name of its own, its Revit Occupancy or Department says so.</summary>
    Note,

    /// <summary>Its Gordium: Sleeping room mark holds the answer already.</summary>
    Marked,

    /// <summary>The architect ticked or unticked it here (not saved yet).</summary>
    You,
}

/// <summary>What a room's name says: the sleeping word as written in it ("Bedroom", "BR"), and the word that says it is
/// only part of a bedroom ("Closet" in "Bedroom closet"), each null when none.</summary>
public sealed record RoomNameReading(string? Says, string? PartOf);

public static class SleepingRooms
{
    /// <summary>Words a room is named by when it is for sleeping, case-insensitive, each a whole word of the name
    /// (letters only: "BR2" reads as "BR", "Bed room" as "Bed"): bedroom and its short forms (BR, MBR, Bdrm, Bedrm),
    /// bed, sleeping, nursery, bunk room, dorm.</summary>
    private static readonly HashSet<string> SleepingWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "bedroom", "bedrooms", "bed", "beds", "br", "brs", "mbr", "bdrm", "bdrms", "bdr", "bedrm", "bedrms", "sleeping",
        "sleep", "nursery", "nurseries", "bunk", "bunkroom", "bunks", "dorm", "dorms", "dormitory", "guestroom",
        "bedchamber",
    };

    /// <summary>Words that make a room named with a sleeping word only a part of a bedroom ("Bedroom closet", "BR 2
    /// bath", "Bedroom hall"): never pre-ticked, and the tab says why.</summary>
    private static readonly HashSet<string> PartWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "closet", "closets", "clo", "clos", "wic", "wardrobe", "bath", "bathroom", "ba", "toilet", "wc", "ensuite",
        "lav", "lavatory", "powder", "hall", "hallway", "corridor", "stair", "stairs", "landing", "vestibule",
    };

    /// <summary>Words a furniture family or type is named by when it is a bed (a bunk bed, a crib, a sofa bed...).</summary>
    private static readonly HashSet<string> BedWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "bed", "beds", "bunk", "bunkbed", "crib", "cot", "daybed", "futon", "mattress", "sofabed",
    };

    private static readonly Regex Word = new("[A-Za-z]+", RegexOptions.CultureInvariant);

    private static IEnumerable<string> Words(string? text) =>
        text is null ? [] : Word.Matches(text).Select(m => m.Value);

    /// <summary>What <paramref name="name"/> says (<see cref="RoomNameReading"/>).</summary>
    public static RoomNameReading Read(string? name)
    {
        var words = Words(name).ToList();
        return new(words.FirstOrDefault(SleepingWords.Contains), words.FirstOrDefault(PartWords.Contains));
    }

    /// <summary>The sleeping word a room's name says it is for sleeping by, as written ("Bedroom", "BR"), or null: none,
    /// or the name says it is only part of a bedroom ("Bedroom closet"). The one test the tab's ticks and the Setup
    /// checklist's suggestions both use.</summary>
    public static string? NameSays(string? name) => Read(name) is { Says: { } says, PartOf: null } ? says : null;

    /// <summary>The sleeping word a field says as its whole ("Bedroom", "Bedroom 2", "BR", "Sleeping room", "Nursery 3"),
    /// or null: every word of it a sleeping word (or "room"), with at most a number or a letter after; a unit type
    /// ("2BR Unit A") or a zone ("Bedroom wing") is never read (the fresh review of the final commit, 2026-12-06).</summary>
    public static string? WholeSays(string? text)
    {
        if (text is null || !WholeField.IsMatch(text))
            return null;
        var words = Words(text).ToList();
        if (words.Count > 0 && words[^1].Length == 1 && !SleepingWords.Contains(words[^1]))
            words.RemoveAt(words.Count - 1);                     // "Bedroom 2B": the letter of its number
        return words.Count > 0 && words.All(w => SleepingWords.Contains(w) || w.Equals("room", StringComparison.OrdinalIgnoreCase))
            ? words.FirstOrDefault(SleepingWords.Contains) : null;
    }

    private static readonly Regex WholeField = new(@"^\s*[A-Za-z]+(\s+[A-Za-z]+)?\s*[#.\-]?\s*(\d+[A-Za-z]?|[A-Za-z])?\s*$",
                                                   RegexOptions.CultureInvariant);

    /// <summary>The old, wider test a Room unplaced is held to (MarkingList.UnplacedMaybeSleeping: one that may be a
    /// sleeping room is sent off the plan, so its rows need review): any sleeping word in its name, even beside a part
    /// word ("Bedroom closet"), or "bedroom" or "sleeping" run into other letters ("Sleepingloft"), or its Occupancy or
    /// Department saying so. Wider than <see cref="NameSays"/> on purpose: there it only ever asks for more review.</summary>
    public static bool MayBe(MarkedElement room)
    {
        ArgumentNullException.ThrowIfNull(room);
        return Read(room.Name).Says is not null || room.Name is { } n && MaybeWords.IsMatch(n)
               || RevitNotes.Fields(room).Any(f => f.Text is { } t && (Read(t).Says is not null || MaybeWords.IsMatch(t)));
    }

    private static readonly Regex MaybeWords = new(@"\b(bed\s*room|sleeping)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Whether a furniture family or type named so is a bed (any word of either is a bed word: "M_Bed-Box",
    /// "Bunk Bed", "Crib"; never "Bedside Table", whose word is "Bedside").</summary>
    public static bool IsBed(string? family, string? type) => Words(family).Concat(Words(type)).Any(BedWords.Contains);

    /// <summary>The rooms of the design checked (placed, in the phase checked, the main model and the option checked),
    /// each with its tick and why, in the order the model gives them, grouped by level as first met; the draft's ticks
    /// over what the model shows.</summary>
    public static IReadOnlyList<SleepingRoomRow> Rows(RevitModel model, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(model);
        var beds = model.Beds.GroupBy(b => b.RoomId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var rows = new List<SleepingRoomRow>();
        foreach (var r in MarkReading.InDesign(model).Where(e => MarkReading.KindOf(e) == MarkedKind.Room && e.Placement == RoomPlacement.Placed))
        {
            var name = ElementNames.Of("Rooms", r.Name, r.Number, null, 0);
            var marked = Marks.YesNo(MarkReading.Value(r, Marks.SleepingRoom));
            var said = Read(r.Name);
            var (ticked, why, source) = marked switch
            {
                true => (true, "Marked a sleeping room", RoomTickSource.Marked),
                false when NameSays(r.Name) is { } word => (false, $"Marked not a sleeping room, though its name says {word}", RoomTickSource.Marked),
                false when beds.TryGetValue(r.UniqueId, out var b) => (false, $"Marked not a sleeping room, though a bed is drawn in it ({BedLabel(b)})", RoomTickSource.Marked),
                false => (false, "Marked not a sleeping room", RoomTickSource.Marked),
                null when NameSays(r.Name) is { } word => (true, $"Ticked because its name says {word}", RoomTickSource.Name),
                null when beds.TryGetValue(r.UniqueId, out var b) => (true, $"Ticked because a bed is drawn in it ({BedLabel(b)})", RoomTickSource.Bed),
                null when RevitNotes.Sleeping(r) is { } note => (true, $"Ticked because {note.Basis}", RoomTickSource.Note),
                null when said is { Says: { } s, PartOf: { } part } => (false, $"Not ticked: its name says {s}, but also {part}", RoomTickSource.None),
                null => (false, "Not ticked: nothing in its name or furniture says sleeping", RoomTickSource.None),
            };
            var pre = marked is null && ticked;                  // Gordium's pre-tick, whatever the architect chose since
            if (draft?.RoomTick(r.UniqueId) is { } mine)
            {
                rows.Add(new(r.UniqueId, name, r.LevelName, mine, marked, mine ? YesByYou : NoByYou, true)
                         { Source = RoomTickSource.You, Area = r.Area, PreTicked = pre });
                continue;
            }
            // Gordium's pre-tick cleared by the architect (GOD-76): blank, never written, its rules in review
            if (pre && draft?.RoomLeftBlank(r.UniqueId) == true)
            {
                rows.Add(new(r.UniqueId, name, r.LevelName, false, marked, $"Left blank by you ({why[0..1].ToLowerInvariant()}{why[1..]}): its sleeping-room rules need review", false)
                         { Source = RoomTickSource.You, Area = r.Area, PreTicked = pre });
                continue;
            }
            if (!ticked && marked is null && draft?.StatedNot(r.UniqueId, name) == true)
                why += "; you said it isn't one";
            rows.Add(new(r.UniqueId, name, r.LevelName, ticked, marked, why, false) { Source = source, Area = r.Area, PreTicked = pre });
        }
        return rows;
    }

    private static string BedLabel(BedInRoom b) =>
        string.Join(": ", new[] { b.Family, b.Type }.Where(s => !string.IsNullOrWhiteSpace(s))) is { Length: > 0 } w ? w : "a bed";

    /// <summary>The writes Save makes for the tab, only for rooms the tab has shown (<see cref="SetupDraft.Saw"/>) whose
    /// mark changes: a ticked room Yes (the cautious answer: its sleeping-room rules are checked); a room unticked No
    /// only where the architect unticked it themselves, or stated with the tab's own tick that every other room is not
    /// a sleeping room (<see cref="SetupDraft.StatedNot"/>: only the rooms shown when they ticked it, by the names they had; never a room Gordium pre-ticks that the architect left blank). Otherwise an unticked room not marked stays blank,
    /// and egress keeps waiting on it: never a No Gordium chose (it could hide a bedroom).</summary>
    public static IReadOnlyList<MarkWrite> Writes(IReadOnlyList<SleepingRoomRow> rows, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (draft is null)
            return [];
        return rows.Where(r => r.Writes && draft.Saw(r.Id, r.Name) && (r.Ticked || r.ByYou || draft.StatedNot(r.Id, r.Name) && r.Marked is null && !r.PreTicked))
                   .Select(r => new MarkWrite(r.Id, false, Marks.SleepingRoom, new MarkValue(true, r.Ticked ? 1 : 0), r.Name)).ToList();
    }

    /// <summary>The rooms the tab shows that would still be blank after Save (not ticked, not marked, and not stated
    /// as no sleeping room): the ones egress still waits on.</summary>
    public static IReadOnlyList<SleepingRoomRow> LeftBlank(IReadOnlyList<SleepingRoomRow> rows, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var written = Writes(rows, draft).Select(w => w.Element).ToHashSet(StringComparer.Ordinal);
        return rows.Where(r => r.Marked is null && !written.Contains(r.Id)).ToList();
    }

    /// <summary>The rooms the tab shows unticked, not marked and not unticked by the architect, that their statement
    /// doesn't cover yet (a room drawn or renamed since they ticked it included): what ticking it now would cover. Never
    /// a room whose name says sleeping ("Master Bedroom &amp; Bath"), nor one Gordium pre-ticks that the architect left
    /// blank (<see cref="LeftOutCleared"/>): each needs its own Mark No, never one click for many.</summary>
    public static IReadOnlyList<SleepingRoomRow> Uncovered(IReadOnlyList<SleepingRoomRow> rows, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows.Where(r => !r.Ticked && !r.ByYou && r.Marked is null && !r.PreTicked && draft?.StatedNot(r.Id, r.Name) != true
                               && Read(r.Name).Says is null).ToList();
    }

    /// <summary>The rooms the tab shows unticked that the statement never covers because their name says sleeping
    /// ("Bedroom 1 closet": a part of a bedroom, so not pre-ticked): each needs its own untick.</summary>
    public static IReadOnlyList<SleepingRoomRow> LeftOutByName(IReadOnlyList<SleepingRoomRow> rows, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows.Where(r => !r.Ticked && !r.ByYou && r.Marked is null && draft?.StatedNot(r.Id, r.Name) != true
                               && Read(r.Name).Says is not null).ToList();
    }

    /// <summary>The rooms Gordium pre-ticks (a bed, its room data) that the architect left blank, whose names don't say
    /// sleeping (those are <see cref="LeftOutByName"/>'s): the statement never covers them (GOD-76, review round 1:
    /// clearing Gordium's tick then "the unticked ones are No" saved a room with a bed drawn as not sleeping); each needs
    /// its own Mark No.</summary>
    public static IReadOnlyList<SleepingRoomRow> LeftOutCleared(IReadOnlyList<SleepingRoomRow> rows, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows.Where(r => !r.Ticked && !r.ByYou && r.Marked is null && r.PreTicked && Read(r.Name).Says is null).ToList();
    }

    /// <summary>The line under the statement naming the rooms it leaves out (by their names, or left blank over Gordium's
    /// tick), so its count matches what the tab shows unticked (2026-12-02: "The 3 rooms not ticked" above 4 rooms not
    /// ticked); null when none.</summary>
    public static string? LeftOutWords(IReadOnlyList<SleepingRoomRow> rows, SetupDraft? draft)
    {
        var parts = new List<string>();
        if (LeftOutByName(rows, draft) is { Count: > 0 } left)
            parts.Add((left.Count == 1 ? $"Not in that count, as its name says {Read(left[0].Name).Says}: {left[0].Name}. To mark it"
                                       : $"Not in that count, as their names say sleeping: {PaneWords.And(left.Select(r => r.Name).ToList())}. To mark one") +
                      " not a sleeping room, use its Mark No.");
        if (LeftOutCleared(rows, draft) is { Count: > 0 } cleared)
            parts.Add((cleared.Count == 1 ? $"Not in that count, as you cleared Gordium's tick on it: {cleared[0].Name}. To mark it"
                                          : $"Not in that count, as you cleared Gordium's tick on them: {PaneWords.And(cleared.Select(r => r.Name).ToList())}. To mark one") +
                      " not a sleeping room, use its Mark No.");
        return parts.Count > 0 ? string.Join(" ", parts) : null;
    }

    /// <summary>The rooms the architect's statement covers, as the tab shows them (unticked, not marked).</summary>
    public static IReadOnlyList<SleepingRoomRow> Covered(IReadOnlyList<SleepingRoomRow> rows, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows.Where(r => !r.Ticked && !r.ByYou && r.Marked is null && !r.PreTicked && draft?.StatedNot(r.Id, r.Name) == true).ToList();
    }

    /// <summary>The tab's own statement, beside its tick: every other room it shows (not ticked) is not a sleeping room.</summary>
    public static string OthersWords(int n) =>
        n == 1 ? "The 1 room not ticked is not a sleeping room" : $"The {n} rooms not ticked are not sleeping rooms";

    /// <summary>What Save does to the rooms, in words ("Marks 3 rooms as sleeping rooms and 9 as not."), or null when it
    /// writes none.</summary>
    public static string? SaveWords(IReadOnlyList<SleepingRoomRow> rows, SetupDraft? draft)
    {
        var writes = Writes(rows, draft);
        if (writes.Count == 0)
            return null;
        var yes = writes.Count(w => w.Value.Integer == 1);
        var no = writes.Count - yes;
        string Rooms(int n) => n == 1 ? "1 room" : $"{n} rooms";
        return yes > 0 && no > 0 ? $"Marks {Rooms(yes)} as {(yes == 1 ? "a sleeping room" : "sleeping rooms")} and {no} as not."
            : yes > 0 ? $"Marks {Rooms(yes)} as {(yes == 1 ? "a sleeping room" : "sleeping rooms")}."
            : $"Marks {Rooms(no)} as not {(no == 1 ? "a sleeping room" : "sleeping rooms")}.";
    }

    /// <summary>Why a room the architect chose Yes for says so.</summary>
    public const string YesByYou = "Yes, chosen by you";

    /// <summary>Why a room the architect marked No (its Mark No) says so.</summary>
    public const string NoByYou = "Marked No by you";

    /// <summary>The tab's one line on what Save does with a tick, said before anything is saved.</summary>
    public const string TabSaveLine = "Save marks each ticked room as a sleeping room (Gordium: Sleeping room). A room not ticked is marked not one only when you say so below; otherwise it stays blank and egress waits on it.";

    /// <summary>The tab's heading line.</summary>
    public const string TabIntro = "Tick every room used or meant for sleeping. Gordium ticked the rooms whose name, bed, or (with no name of their own) Revit Occupancy or Department says so: check each.";
}
