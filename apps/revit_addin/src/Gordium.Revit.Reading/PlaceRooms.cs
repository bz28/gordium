using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Gordium.Revit.Reading;

/// <summary>One enclosed area with no Room the checker's card is about (the worker's <c>view.place_rooms.areas[]</c>:
/// model_measurement/interior/enclosed.py <c>to_place</c>), as "Place Rooms for me" finds it again in Revit.</summary>
/// <param name="Id">The area's id in the description (<see cref="InteriorReader.AreaKey"/>: its level and place).</param>
/// <param name="LevelId">Its level's <c>UniqueId</c>, or null when the worker gave none (then it can't be found again).</param>
/// <param name="LevelName">Its level's name, as the worker says it.</param>
/// <param name="AreaSqFt">Revit's own area of it when read, or null.</param>
public sealed record AreaToPlace(string Id, string? LevelId, string? LevelName, double? AreaSqFt);

/// <summary>Where "Place Rooms for me" places, as the answer sends it (<c>view.place_rooms</c>): the cards the button is
/// on, and the card's areas, or every enclosed area of the model where no room is read (<paramref name="EveryLevel"/>).</summary>
public sealed record PlaceRoomsOffer(IReadOnlySet<string> Cards, IReadOnlyList<AreaToPlace> Areas, bool EveryLevel)
{
    /// <summary>No offer: the answer sends none.</summary>
    public static PlaceRoomsOffer None { get; } = new(new HashSet<string>(StringComparer.Ordinal), [], false);
}

/// <summary>A text note drawn in a floor plan of the area's level: its words and where its text sits (internal feet,
/// <c>TextNote.Coord</c>).</summary>
public sealed record PlanNote(string Text, double X, double Y);

/// <summary>What a room label says, read from its words: the name, and, as readings only, the occupancy group in
/// brackets, the area and the occupants it states ("BREWERY (F-2) – 1,734 SF – 9 OCCUPANTS").</summary>
/// <param name="Name">The name: the first line up to a group in brackets, a dash or a figure ("BREWERY"), or null.</param>
/// <param name="Group">The occupancy group in brackets ("F-2"), or null. A reading: never written.</param>
/// <param name="AreaSqFt">The area it states, square feet ("1,734 SF": 1734), or null. A reading: never written.</param>
/// <param name="Occupants">The occupants it states ("9 OCCUPANTS"), or null. A reading: never written.</param>
public sealed record NoteLabel(string? Name, string? Group, double? AreaSqFt, int? Occupants)
{
    /// <summary>A room label: it names something and states a group or an area beside the name.</summary>
    public bool IsRoomLabel => Name is not null && (Group is not null || AreaSqFt is not null);
}

/// <summary>Why a row starts unticked (the architect can tick it). The first that holds, in this order.</summary>
public enum Unticked
{
    /// <summary>Ticked.</summary>
    No,
    /// <summary>Under <see cref="PlaceRooms.SliverSqFt"/>: a wall cavity, a chase, a sliver between walls.</summary>
    Sliver,
    /// <summary>A stair or a shaft opening stands in it: a stair's enclosure or a shaft, a Room only by choice.</summary>
    StairOrShaft,
    /// <summary>It lies inside a Room of another level, whose height takes it in (Revit's own GetRoomAtPoint).</summary>
    InRoom,
    /// <summary>No floor is drawn under it at its level: a roof inside parapets, a top plate's or a datum's area.</summary>
    NoFloor,
    /// <summary>On a level marked Gordium: Not a story, or named as a roof or reference level.</summary>
    NotAStory,
    /// <summary>The same space as an area ticked on a level less than a story below (or at the same height).</summary>
    SameFloor,
    /// <summary>The name read would be one Gordium reads as outdoors (Porch, Balcony, Deck, Terrace).</summary>
    OutdoorName,
}

/// <summary>One enclosed area found again in Revit, with what the Revit layer read round it: what
/// <see cref="PlaceRooms.Proposals"/> proposes from.</summary>
/// <param name="AreaId">Its id (<see cref="InteriorReader.AreaKey"/>).</param>
/// <param name="LevelId">Its level's <c>UniqueId</c>.</param>
/// <param name="LevelName">Its level's name.</param>
/// <param name="Elevation">Its level's height (feet).</param>
/// <param name="AreaSqFt">The area Revit measures for a Room in it.</param>
/// <param name="X">Its point inside, internal feet.</param>
/// <param name="Y">Its point inside, internal feet.</param>
/// <param name="Loops">Its boundary loops (internal feet), islands too.</param>
/// <param name="Notes">The text notes of its level's floor plans whose text sits inside it.</param>
/// <param name="HoldsStairOrShaft">A stair or shaft opening stands in it.</param>
/// <param name="HasFloor">A floor is drawn under its point at its level.</param>
/// <param name="InRoom">The Room of another level whose height takes in its point ("Bar (18) on 1st floor"), or null.</param>
/// <param name="LevelNotAStory">Its level is marked Gordium: Not a story.</param>
public sealed record FoundArea(string AreaId, string LevelId, string LevelName, double Elevation, double AreaSqFt, double X, double Y,
                               IReadOnlyList<IReadOnlyList<P2>> Loops, IReadOnlyList<PlanNote> Notes, bool HoldsStairOrShaft,
                               bool HasFloor, string? InRoom, bool LevelNotAStory);

/// <summary>One row of the list: an enclosed area found again in Revit, the Room proposed in it, and what the notes
/// inside it say.</summary>
/// <param name="AreaId">The area id it was found by.</param>
/// <param name="LevelId">Its level's <c>UniqueId</c>.</param>
/// <param name="LevelName">Its level's name.</param>
/// <param name="Elevation">Its level's height (feet), for the order.</param>
/// <param name="AreaSqFt">The area Revit measures for a Room in it (square feet).</param>
/// <param name="Name">The name proposed (from a room label), or null: Revit's own default name ("Room").</param>
/// <param name="Note">The label the name was read from, as written (lines joined by " / "), or null.</param>
/// <param name="Label">What that label says, read (its group, area and occupants are readings only), or null.</param>
/// <param name="Others">The names of the labels inside it, where they name different rooms (then none is proposed).</param>
/// <param name="NotesInside">The other notes inside it (no room label), as written, for the architect to see.</param>
/// <param name="Why">Why it starts unticked, or <see cref="Unticked.No"/>.</param>
/// <param name="Over">What it lies in or repeats: the Room (<see cref="Unticked.InRoom"/>) or the level
/// (<see cref="Unticked.SameFloor"/>), else null.</param>
public sealed record RoomProposal(string AreaId, string LevelId, string LevelName, double Elevation, double AreaSqFt, string? Name,
                                  string? Note, NoteLabel? Label, IReadOnlyList<string> Others, IReadOnlyList<string> NotesInside,
                                  Unticked Why, string? Over = null)
{
    /// <summary>Whether the row starts ticked.</summary>
    public bool Ticked => Why == Unticked.No;
}

/// <summary>One Room to place: the area it goes in (found again by its id) and the name the architect left in the
/// list (blank: Revit's own default).</summary>
public sealed record RoomChosen(string AreaId, string LevelId, string? Name);

/// <summary>
/// "Place Rooms for me" on the enclosed-areas card, and on the "no room is read" cards (the coordinator's item,
/// 2026-12-02; docs/decisions/2026-12-02_place_rooms_for_me.md), Revit-free so it is tested: the card's areas found
/// again in Revit (by their id, on their level, in the phase Gordium checks), or every one where no room is read, each
/// shown before anything is written, with the Room proposed in it and the room label it is named from. Only the name
/// is ever written, and only on the rows the architect leaves ticked, in one transaction (one Ctrl+Z); a group, an
/// area or occupants a label states is shown beside the name as a reading for the architect to check, never written
/// and never taken as the room's use (a placed Room is a Room with no Gordium marks, as one the architect drew: its use
/// and sleeping-room marks are still asked). Cancel writes nothing.
/// </summary>
public static class PlaceRooms
{
    /// <summary>The enclosed-areas card (design_checker/panel_data.py ENCLOSED_KEY).</summary>
    public const string CardKey = "enclosed_areas";

    /// <summary>The one transaction the Rooms are placed in (one Ctrl+Z takes them all back).</summary>
    public const string Transaction = "Gordium: place Rooms in the enclosed areas";

    /// <summary>The transaction the areas are found and outlined in, always rolled back (nothing changes).</summary>
    public const string LookTransaction = "Gordium: find the enclosed areas to place Rooms in (rolled back)";

    /// <summary>
    /// Below this an area starts unticked, square feet. The smallest room a code sizes that a person enters is a water
    /// closet compartment, 30 in by 56 in for a wall-hung one (11.7 sq ft) and 30 in by 60 in floor-mounted (12.5 sq ft;
    /// IPC 405.3.1, the NYS Plumbing Code's same section); a habitable room is 70 sq ft or more (IRC R304.1). Below
    /// 10 sq ft Revit's enclosed areas are wall cavities, chases, furred-out columns and slivers between overlapping
    /// walls (Europa's 1.1 to 8.7 sq ft; the Children's Odyssey's 0.0004). A reach-in closet can be that small: it
    /// starts unticked too, and the architect ticks it. Unticked only: never dropped, and its area keeps the card.
    /// </summary>
    public const double SliverSqFt = 10.0;

    /// <summary>Two levels closer than this hold one floor, not two stories over the same plan (feet): the lowest
    /// ceiling a code allows an occupied space is 7 ft (IRC R305.1; IBC 1208.2 asks 7 ft 6 in). Europa's "Patio Level"
    /// (0.9 ft), "Kitchen Slab Level" (1.46 ft) and "Kitchen Crawl Space" (2 ft) over its "1st floor" (0 ft).</summary>
    public const double OneStoryFt = 7.0;

    /// <summary>The card's button.</summary>
    public const string ButtonWords = "Place Rooms for me…";

    /// <summary>The button's tooltip.</summary>
    public const string ButtonTip = "See each enclosed area with no Room, the name read from the room label inside it, and " +
                                    "place a Room in the ones you tick (one Ctrl+Z undoes it)";

    /// <summary>The dialog's title.</summary>
    public const string Title = "Gordium: place Rooms in the enclosed areas";

    /// <summary>The offer the answer sends (<c>view.place_rooms</c>), or <see cref="PlaceRoomsOffer.None"/>: its cards,
    /// each once; its areas, in its order, each once, one without an id left out (never found again).</summary>
    public static PlaceRoomsOffer Read(JsonElement raw)
    {
        if (raw.ValueKind != JsonValueKind.Object || !raw.TryGetProperty("view", out var view) || view.ValueKind != JsonValueKind.Object
            || !view.TryGetProperty("place_rooms", out var offer) || offer.ValueKind != JsonValueKind.Object)
            return PlaceRoomsOffer.None;
        var cards = new HashSet<string>(StringComparer.Ordinal);
        if (offer.TryGetProperty("cards", out var cs) && cs.ValueKind == JsonValueKind.Array)
            foreach (var c in cs.EnumerateArray())
                if (c.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(c.GetString()))
                    cards.Add(c.GetString()!);
        var list = new List<AreaToPlace>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (offer.TryGetProperty("areas", out var areas) && areas.ValueKind == JsonValueKind.Array)
            foreach (var a in areas.EnumerateArray())
            {
                if (Text(a, "id") is not { } id || !seen.Add(id))
                    continue;
                double? sf = a.ValueKind == JsonValueKind.Object && a.TryGetProperty("area_sq_ft", out var v) && v.ValueKind == JsonValueKind.Number
                             && v.TryGetDouble(out var d) && double.IsFinite(d) && d >= 0 ? d : null;
                list.Add(new AreaToPlace(id, Text(a, "level"), Text(a, "level_name"), sf));
            }
        var every = offer.TryGetProperty("every_level", out var e) && e.ValueKind == JsonValueKind.True;
        return new PlaceRoomsOffer(cards, list, every);
    }

    /// <summary>Whether a card offers the button: one of the offer's cards, with somewhere to place (an area on a level,
    /// or every level).</summary>
    public static bool Offered(string? cardKey, PlaceRoomsOffer offer)
    {
        ArgumentNullException.ThrowIfNull(offer);
        return cardKey is not null && offer.Cards.Contains(cardKey) && (offer.EveryLevel || offer.Areas.Any(a => a.LevelId is not null));
    }

    // ---- a note's words ----------------------------------------------------------------------------------------

    // the occupancy groups of the Building Code (BCNYS 302.1), in brackets: "(F-2)", "(U)", "(A-2)"
    private static readonly Regex GroupIn = new(@"\(\s*(A-[1-5]|B|E|F-[12]|H-[1-5]|I-[1-4]|M|R-[1-4]|S-[12]|U)\s*\)",
                                                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    // an area: "1,734 SF", "587.5 S.F.", "138 SQ FT", "120 sq. ft."
    private static readonly Regex AreaIn = new(@"(\d{1,3}(?:,\d{3})+|\d+)(\.\d+)?\s*(?:S\.?\s?F\.?|SQ\.?\s*FT\.?|SQUARE\s+FEET)(?![A-Z])",
                                               RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex OccupantsIn = new(@"\b(\d+)\s*OCCUPANTS?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    // where a label's name stops on its first line: a bracket, or a dash or colon standing between words ("UTILITY
    // ROOM - 138 SF"); an area or occupants on the first line stop it too (a name's own figure stays: "BEDROOM 2")
    private static readonly Regex NameEnd = new(@"\(|\s[-–—:]\s|[-–—]\s", RegexOptions.CultureInvariant);

    /// <summary>What a note says (<see cref="NoteLabel"/>): the name from its first line, and the group, area and
    /// occupants anywhere in it. Lines are broken at Revit's <c>\r</c> or <c>\n</c>.</summary>
    public static NoteLabel Label(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var lines = Lines(text);
        if (lines.Count == 0)
            return new NoteLabel(null, null, null, null);
        var all = string.Join(" ", lines);
        var group = GroupIn.Match(all) is { Success: true } g ? g.Groups[1].Value.ToUpperInvariant() : null;
        double? area = AreaIn.Match(all) is { Success: true } a
            && double.TryParse(a.Groups[1].Value.Replace(",", "", StringComparison.Ordinal) + a.Groups[2].Value,
                               NumberStyles.Float, CultureInfo.InvariantCulture, out var sf) ? sf : null;
        int? occupants = OccupantsIn.Match(all) is { Success: true } o
            && int.TryParse(o.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;
        var first = lines[0];
        var end = new[] { NameEnd.Match(first), AreaIn.Match(first), OccupantsIn.Match(first) }
            .Where(m => m.Success).Select(m => m.Index).DefaultIfEmpty(first.Length).Min();
        var name = first[..end].Trim().TrimEnd(':', ',', ';', '-', '–', '—').Trim();
        return new NoteLabel(name.Any(char.IsLetter) && name.Length <= 60 ? name : null, group, area, occupants);
    }

    /// <summary>The room label in an area that clearly names it, and the names read where labels inside disagree. A room
    /// label (a name with a group or an area beside it: <see cref="NoteLabel.IsRoomLabel"/>) names it where every room
    /// label inside names the same (copies of one label count once); two different names: none is proposed (the
    /// architect names it), and both are said. A note that isn't a room label never names a room (Europa's "FE", a fire
    /// extinguisher's tag, and "not part of work area" did, in the first live run): it is shown, never taken. The label
    /// nearest the area's point inside is the one shown.</summary>
    public static (PlanNote? Note, string? Name, NoteLabel? Label, IReadOnlyList<string> Others) Name(
        IReadOnlyList<PlanNote> inside, double x, double y)
    {
        ArgumentNullException.ThrowIfNull(inside);
        var labels = inside.Select(n => (Note: n, Label: Label(n.Text))).Where(t => t.Label.IsRoomLabel).ToList();
        if (labels.Count == 0)
            return (null, null, null, []);
        var names = labels.Select(f => f.Label.Name!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (names.Count > 1)
            return (null, null, null, names);                   // two names: neither clearly applies
        var nearest = labels.OrderBy(f => Math.Pow(f.Note.X - x, 2) + Math.Pow(f.Note.Y - y, 2)).First();
        return (nearest.Note, nearest.Label.Name, nearest.Label, []);
    }

    /// <summary>Whether a point lies in a region given as its boundary loops (Revit's Room boundary: the outer loop and
    /// any islands), by the even-odd rule, so a point in an island (a column, a shaft inside) is outside it.</summary>
    public static bool Inside(IReadOnlyList<IReadOnlyList<P2>> loops, double x, double y)
    {
        ArgumentNullException.ThrowIfNull(loops);
        var inside = false;
        foreach (var loop in loops)
            for (int i = 0, j = loop.Count - 1; i < loop.Count; j = i++)
            {
                var (a, b) = (loop[i], loop[j]);
                if ((a.Y > y) != (b.Y > y) && x < a.X + (y - a.Y) * (b.X - a.X) / (b.Y - a.Y))
                    inside = !inside;
            }
        return inside;
    }

    // a level a person never stands on as a story, by its name: a roof, a parapet's or a wall's top, a top plate, a
    // reference or datum level, a footing or pad, a crawl space ("Brewery Roof", "T.O. Parapet", "t.o. masonry",
    // "b.o. concrete", "First Floor Top Plate", "Building Pad 1", "Kitchen Crawl Space": Europa's and Auburn's)
    private static readonly Regex NotAStoryName = new(
        @"(^|[^A-Za-z])(roof|parapet|plate|t\.\s?o\.|b\.\s?o\.|t\.o\.s|top\s+of|bottom\s+of|datum|ridge|eaves?|bearing|truss|" +
        @"pad|footing|foundation|crawl)($|[^A-Za-z])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Whether a level's name says it is a roof or a reference level ("Brewery Roof", "t.o. masonry").</summary>
    public static bool NamedNotAStory(string? level) => level is not null && NotAStoryName.IsMatch(level);

    /// <summary>The names Gordium reads as an outdoor room on their own (model_measurement/routes/outdoor.py OUTDOOR):
    /// its area then isn't floor area, so such a name never starts ticked.</summary>
    public static readonly IReadOnlySet<string> OutdoorNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "porch", "balcony", "deck", "terrace",
    };

    /// <summary>One row: what names it, and why it starts unticked, if it does: the first that holds of a sliver, a
    /// stair or shaft in it, inside another level's Room, no floor under it, a level that isn't a story, a name Gordium
    /// reads as outdoors (<see cref="Proposals"/> adds one floor drawn on two levels).</summary>
    public static RoomProposal Propose(FoundArea a)
    {
        ArgumentNullException.ThrowIfNull(a);
        var (note, name, label, others) = Name(a.Notes, a.X, a.Y);
        var why = !(a.AreaSqFt >= SliverSqFt) ? Unticked.Sliver
            : a.HoldsStairOrShaft ? Unticked.StairOrShaft
            : a.InRoom is not null ? Unticked.InRoom
            : !a.HasFloor ? Unticked.NoFloor
            : a.LevelNotAStory || NamedNotAStory(a.LevelName) ? Unticked.NotAStory
            : name is not null && OutdoorNames.Contains(name.Trim()) ? Unticked.OutdoorName
            : Unticked.No;
        var rest = a.Notes.Where(n => !Label(n.Text).IsRoomLabel).Select(n => string.Join(" / ", Lines(n.Text)))
                          .Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(3).ToList();
        return new RoomProposal(a.AreaId, a.LevelId, a.LevelName, a.Elevation, a.AreaSqFt, name,
                                note is null ? null : string.Join(" / ", Lines(note.Text)), label, others, rest, why,
                                why == Unticked.InRoom ? a.InRoom : null);
    }

    /// <summary>The list's rows: each area proposed (<see cref="Propose"/>), then one floor drawn on two levels unticked
    /// on the higher (Auburn's "Level 1" and "First Floor", both at 0 ft; Europa's datum levels just over its 1st floor):
    /// a row still ticked whose point lies in a row ticked on a level less than <see cref="OneStoryFt"/> below or at the
    /// same height (or that row's point in it), the lower kept (the first in the list at the same height). In the list's
    /// order: by level, lowest first, the largest area first.</summary>
    public static IReadOnlyList<RoomProposal> Proposals(IReadOnlyList<FoundArea> found)
    {
        ArgumentNullException.ThrowIfNull(found);
        var rows = found.Select(f => (Found: f, Row: Propose(f)))
                        .OrderBy(t => t.Found.Elevation).ThenBy(t => t.Found.LevelName, StringComparer.Ordinal)
                        .ThenByDescending(t => t.Found.AreaSqFt).ThenBy(t => t.Found.AreaId, StringComparer.Ordinal).ToList();
        var kept = new List<FoundArea>();
        for (var i = 0; i < rows.Count; i++)
        {
            var (f, row) = rows[i];
            if (!row.Ticked)
                continue;
            var under = kept.FirstOrDefault(k => k.LevelId != f.LevelId && f.Elevation - k.Elevation < OneStoryFt
                                                 && (Inside(k.Loops, f.X, f.Y) || Inside(f.Loops, k.X, k.Y)));
            if (under is null)
                kept.Add(f);
            else
                rows[i] = (f, row with { Why = Unticked.SameFloor, Over = under.LevelName });
        }
        return rows.Select(t => t.Row).ToList();
    }

    // ---- the list's words ---------------------------------------------------------------------------------------

    /// <summary>What the dialog says above the list.</summary>
    public static string Intro(int areas, string? phase) =>
        $"Revit finds {Count(areas, "enclosed area")} with no Room. Gordium places a Room in each one you tick" +
        (phase is null ? "" : $", in the phase {phase} (the one Gordium checks)") + ", named as shown: change any name, " +
        "or leave it blank for Revit's own. Nothing is written until you click Place, and one Ctrl+Z takes it all back.";

    /// <summary>What the dialog says about the readings (always shown: the rule the list keeps).</summary>
    public const string ReadingsMeans = "A group, area or occupant count read from a room label is shown for you to check. " +
                                        "Gordium never writes it and never takes it as the room's use: each new Room " +
                                        "is measured by the next check, and its use and sleeping-room marks are still asked.";

    /// <summary>A level's heading in the list: "Level 1: 18 areas".</summary>
    public static string LevelHeading(string level, int n) => $"{level}: {Count(n, "area")}";

    /// <summary>A row's figure, beside the name: "1,712 sq ft".</summary>
    public static string AreaWords(double sqFt) => SqFt(sqFt);

    /// <summary>A row's second line: the label the name came from and what it reads, or the names that disagree, or the
    /// notes inside that name nothing, or that no note is inside.</summary>
    public static string Detail(RoomProposal r)
    {
        ArgumentNullException.ThrowIfNull(r);
        if (r.Others.Count > 0)
            return "Room labels inside name it " + string.Join(" and ", r.Others.Select(n => $"“{n}”")) + ": name it yourself";
        if (r.Note is null)
            return r.NotesInside.Count > 0
                ? "No room label inside (notes inside: " + string.Join(", ", r.NotesInside.Select(n => $"“{Short(n)}”")) +
                  "): Revit's own name unless you type one"
                : "No note inside: Revit's own name unless you type one";
        var read = new List<string>();
        if (r.Label?.Group is { } g)
            read.Add($"Group {g}");
        if (r.Label?.AreaSqFt is { } sf)
            read.Add(SqFt(sf));
        if (r.Label?.Occupants is { } o)
            read.Add(o == 1 ? "1 occupant" : $"{o.ToString("N0", CultureInfo.InvariantCulture)} occupants");
        return $"From the label “{r.Note}”" + (read.Count > 0 ? $"; it reads {string.Join(", ", read)}: to check, never written" : "");
    }

    /// <summary>Why a row starts unticked, in words, or null when it starts ticked.</summary>
    public static string? WhyUnticked(RoomProposal r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return r.Why switch
        {
            Unticked.Sliver => $"Under {SliverSqFt:0} sq ft: most often a wall cavity or chase. Tick it if it is a room " +
                               "(a closet); until it has a Room, or its walls are fixed, the card stays for it.",
            Unticked.StairOrShaft => "A stair or a shaft opening stands in it: tick it only to make it a Room (a stair's " +
                                     "enclosure, named so), never to count a shaft as floor.",
            Unticked.InRoom => $"It lies inside the Room {r.Over}, whose height takes it in: the same space. Tick it only " +
                               "if it is a room of its own.",
            Unticked.NoFloor => $"No floor is drawn under it on {r.LevelName}: most often a roof, a top plate or a " +
                                "reference level, or a space open below. Tick it only if people use it.",
            Unticked.NotAStory => $"{r.LevelName} reads as a roof or reference level: tick it only if people use it; " +
                                  "else mark the level Gordium: No rooms on this level.",
            Unticked.SameFloor => $"The same space as an area on {r.Over}, less than a story apart: one floor drawn on two " +
                                  $"levels, so its Room goes on {r.Over}. Tick it only if this level is a floor of its own.",
            Unticked.OutdoorName => $"Gordium reads a room named “{r.Name}” as outdoors (its area isn't floor area): " +
                                    "tick it only if it is.",
            _ => null,
        };
    }

    /// <summary>The dialog's own button: "Place 14 Rooms" (the rows ticked).</summary>
    public static string PlaceWords(int ticked) => ticked == 1 ? "Place 1 Room" : $"Place {ticked} Rooms";

    /// <summary>What placing writes: a Room in each row shown and ticked (<paramref name="ticked"/>, by area id), each
    /// once, named as the list last showed it (<paramref name="names"/>, blank: Revit's own). Never an area the list
    /// didn't show.</summary>
    public static IReadOnlyList<RoomChosen> Writes(IReadOnlyList<RoomProposal> shown, IEnumerable<string> ticked,
                                                   IReadOnlyDictionary<string, string> names)
    {
        ArgumentNullException.ThrowIfNull(shown);
        ArgumentNullException.ThrowIfNull(ticked);
        ArgumentNullException.ThrowIfNull(names);
        var on = ticked.ToHashSet(StringComparer.Ordinal);
        return shown.Where(r => on.Contains(r.AreaId)).DistinctBy(r => r.AreaId)
                    .Select(r => new RoomChosen(r.AreaId, r.LevelId,
                                                names.TryGetValue(r.AreaId, out var n) && !string.IsNullOrWhiteSpace(n) ? n.Trim() : null))
                    .ToList();
    }

    /// <summary>Said in the list where levels hold areas Revit can't place a Room in, as it has no floor plan ("Cannot
    /// find view for the room": Europa's 2nd Floor and its datum levels): each level and its count, and the fix.</summary>
    public static string NoPlanWords(IReadOnlyList<(string Level, int Areas)> levels)
    {
        ArgumentNullException.ThrowIfNull(levels);
        var named = string.Join(", ", levels.Select(l => $"{l.Level} ({Count(l.Areas, "area")})"));
        return $"Revit places a Room only on a level with a floor plan, so these are left as they are: {named}. If one is a " +
               "floor, make its floor plan (View, Plan Views, Floor Plan), then click Place Rooms for me again.";
    }

    /// <summary>What the pane says when nothing can be placed: Revit's refusal where it gave one, else the levels with no
    /// floor plan, else that the areas weren't found again.</summary>
    public static string NoneFound(IReadOnlyList<(string Level, int Areas)> noPlan, string? refused)
    {
        ArgumentNullException.ThrowIfNull(noPlan);
        return refused ?? (noPlan.Count > 0 ? "No Room can be placed. " + NoPlanWords(noPlan)
            : "Gordium couldn't find the enclosed areas again (the model changed since this check): check again, then click Place Rooms for me.");
    }

    /// <summary>What the pane says when nothing is ticked.</summary>
    public const string NothingTicked = "No Room placed: no area was ticked.";

    /// <summary>What the pane says after placing: how many, the one undo, and any Revit refused.</summary>
    public static string Placed(int placed, IReadOnlyList<string> refused)
    {
        ArgumentNullException.ThrowIfNull(refused);
        var done = placed == 0 ? "No Room placed" : $"Placed {Count(placed, "Room")} (Ctrl+Z undoes it)";
        return refused.Count == 0 ? done + "."
            : $"{done}; Revit refused {refused.Count}: {string.Join("; ", refused)}." + (placed == 0 ? " Nothing was checked." : "");
    }

    /// <summary>Said in the list when some of the card's areas weren't found again: they are left as they are.</summary>
    public static string NotFoundWords(int n) =>
        $"{Count(n, "enclosed area")} of the card couldn't be found again (the model changed since the check): left as " +
        (n == 1 ? "it is" : "they are") + "; check again to see " + (n == 1 ? "it" : "them") + ".";

    /// <summary>Why every level can't be offered where no room is read: what could hold a Room Gordium can't see
    /// (a closed workset, a linked model's Rooms), so a Room placed could be a second one; null when nothing could.</summary>
    public static string? RefusedEveryLevel(IReadOnlyList<string> closedWorksets, IReadOnlyList<string> linksWithRooms)
    {
        ArgumentNullException.ThrowIfNull(closedWorksets);
        ArgumentNullException.ThrowIfNull(linksWithRooms);
        if (closedWorksets.Count == 0 && linksWithRooms.Count == 0)
            return null;
        var what = closedWorksets.Select(w => $"the closed workset “{w}”").Concat(linksWithRooms.Select(l => $"the linked model “{l}”"));
        return "No Room placed: " + string.Join(" and ", what) + " could hold Rooms Gordium can't see, so a Room placed " +
               "could be a second one. Open the workset or bind the link, check again, then click Place Rooms for me.";
    }

    private static string Short(string s) => s.Length <= 40 ? s : s[..39] + "…";

    private static string SqFt(double v) =>
        (v >= 10 ? v.ToString("N0", CultureInfo.InvariantCulture) : v.ToString("0.#", CultureInfo.InvariantCulture)) + " sq ft";

    private static string Count(int n, string one) => n == 1 ? $"1 {one}" : $"{n.ToString("N0", CultureInfo.InvariantCulture)} {one}s";

    private static List<string> Lines(string text) =>
        text.Split(['\r', '\n', '\v', '\u2028'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => l.Length > 0).ToList();

    private static string? Text(JsonElement o, string name) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
        && v.GetString() is { } s && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;
}
