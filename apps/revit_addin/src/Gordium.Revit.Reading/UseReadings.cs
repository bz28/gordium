using System.Text.Json;

namespace Gordium.Revit.Reading;

/// <summary>One room's use Gordium read from its Function (the worker's <c>view.room_use_readings[]</c>:
/// model_measurement/routes/room_use.py), as the confirm shows it and writes it.</summary>
/// <param name="Id">The room's UniqueId.</param>
/// <param name="Name">The room's name, as the worker says it.</param>
/// <param name="Use">The use read, in Gordium: Use's own word ("Kitchen", "Accessory storage", "Other").</param>
/// <param name="Function">The Function it was read from, in Gordium: Function's word ("Commercial kitchen").</param>
public sealed record UseReading(string Id, string Name, string Use, string Function);

/// <summary>
/// "Confirm the readings" on each page of a result waiting on the Gordium: Use card (the coordinator's item 5, 2026-12-02;
/// on the result's page, not the card, since the calm pane lists no cards), Revit-free so it is tested:
/// the rooms whose use the checker read from their Function, shown before anything is written (room, the use read, the
/// Function it came from), each ticked; confirming writes each ticked room's use into its Gordium: Use as a stated mark,
/// through the pane's one writer (RevitMarks.Write), then checks again, so the rows decide as if the architect had set
/// it. Only what the list shows is ever written: a room the worker left out of it (a Use already stated, Pass through
/// Yes, a Function no use is read from: a warehouse, a vestibule) is never, and an entry whose use isn't one of
/// Gordium: Use's words is left out of the list, never guessed. Until confirmed, the readings decide nothing (the
/// checker holds every row on them).
/// </summary>
public static class UseReadings
{
    /// <summary>The field the worker's ask names for these cards (panel_data.USE_FIELD).</summary>
    public const string Field = "rooms[].use";

    /// <summary>The one transaction the confirm writes in (one Ctrl+Z takes it all back).</summary>
    public const string Transaction = "Gordium: confirm the room uses read from their Functions";

    /// <summary>What the confirm says above the list.</summary>
    public const string Intro = "Gordium read each room's use from its Function. Confirming writes it into the room's " +
                                "\"Gordium: Use\", as if you had set it, and checks again. Untick a room to set its use yourself.";

    /// <summary>The readings the answer sends, in its order, each room once; an entry without an id, a name, a use word
    /// of Gordium: Use's or a Function is left out (never shown, so never written).</summary>
    public static IReadOnlyList<UseReading> Read(JsonElement raw)
    {
        var list = new List<UseReading>();
        if (raw.ValueKind != JsonValueKind.Object || !raw.TryGetProperty("view", out var view) || view.ValueKind != JsonValueKind.Object
            || !view.TryGetProperty("room_use_readings", out var readings) || readings.ValueKind != JsonValueKind.Array)
            return list;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in readings.EnumerateArray())
        {
            if (Text(r, "id") is not { } id || Text(r, "name") is not { } name || Text(r, "use") is not { } use
                || Text(r, "function") is not { } function || RoomUses.Table.Of(use) is null || !seen.Add(id))
                continue;
            list.Add(new UseReading(id, name, use, function));
        }
        return list;
    }

    /// <summary>Whether a card offers the confirm: it asks for Gordium: Use (<see cref="Field"/>) and the answer sends
    /// readings to confirm.</summary>
    public static bool Offered(string? field, IReadOnlyList<UseReading> readings) =>
        field == Field && readings.Count > 0;

    /// <summary>How many room uses a result's page offers to confirm: all the check's readings where one of the result's
    /// own asks is the Gordium: Use card's (<see cref="Offered"/>), else 0. The calm pane (an answer with check sets)
    /// lists no cards, so the confirm is on the results' pages, as "Is this a stair?" is (<see
    /// cref="NotAStairReadings.AskedOn"/>), and nowhere else.</summary>
    public static int AskedOn(ResultViewsModel views, string rowId, IReadOnlyList<UseReading> readings)
    {
        ArgumentNullException.ThrowIfNull(views);
        ArgumentNullException.ThrowIfNull(readings);
        return readings.Count > 0 && ResultViews.CardsOf(views, rowId).Any(c => Offered(c.Field, readings)) ? readings.Count : 0;
    }

    /// <summary>The button's tag (the renders find it by it).</summary>
    public const string ButtonTag = "pane.confirm_use_readings";

    /// <summary>The button on a result's page: "Confirm the 14 readings…".</summary>
    public static string ButtonWords(int n) => n == 1 ? "Confirm the reading…" : $"Confirm the {n} readings…";

    /// <summary>One line of the list: "Commercial Kitchen (7): Kitchen, from its Function Commercial kitchen".</summary>
    public static string Line(UseReading r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return $"{r.Name}: {r.Use}, from its Function {r.Function}";
    }

    /// <summary>The confirm's own button: "Confirm 12" (the rooms ticked).</summary>
    public static string ConfirmWords(int ticked) => ticked == 1 ? "Confirm 1 room" : $"Confirm {ticked} rooms";

    /// <summary>What the confirm writes: Gordium: Use, the use word as shown, on each room shown and not unticked
    /// (<paramref name="leftOut"/>, by id), each once. Never a room the list didn't show.</summary>
    public static IReadOnlyList<MarkWrite> Writes(IReadOnlyList<UseReading> shown, IEnumerable<string> leftOut)
    {
        ArgumentNullException.ThrowIfNull(shown);
        ArgumentNullException.ThrowIfNull(leftOut);
        var skip = leftOut.ToHashSet(StringComparer.Ordinal);
        return shown.Where(r => !skip.Contains(r.Id) && RoomUses.Table.Of(r.Use) is not null)
                    .DistinctBy(r => r.Id)
                    .Select(r => new MarkWrite(r.Id, false, Marks.Use, new MarkValue(true, Text: r.Use), $"Room {r.Name}"))
                    .ToList();
    }

    /// <summary>What the pane says when nothing is ticked.</summary>
    public const string NothingTicked = "Nothing confirmed: no room was ticked.";

    /// <summary>Above the rooms read Other or Day care (<see cref="MayBeCrossed"/>): what confirming them says, which
    /// is what the reading held back on (the cold review's finding 2, 2026-12-02: confirmed, a room's corridor and door
    /// rows can pass).</summary>
    public const string OtherMeans = "Confirming Other or Day care says the room is not a corridor or lobby: untick any " +
                                     "room people walk through to reach an exit, and set its use yourself.";

    /// <summary>Above the rooms read Kitchen or Accessory storage: no escape route passes through them, read or confirmed.</summary>
    public const string EndOnlyMeans = "A kitchen or a storeroom: no escape route passes through it, confirmed or not.";

    /// <summary>Said where a room was read Accessory storage from Accessory storage or mechanical equipment room
    /// (Table 1004.5's one row for both): confirmed, it counts in the story's storage area (BCNYS 508.2.3).</summary>
    public const string MechanicalMeans = "Accessory storage or mechanical equipment room is one row for both: confirming " +
                                          "Accessory storage counts the room in the story's storage area (508.2.3). " +
                                          "Untick a mechanical room (a furnace or boiler room) and mark its \"Gordium: Use\" Workroom.";

    /// <summary>Gordium: Function's word for the row that names storerooms and mechanical rooms alike.</summary>
    public const string MechanicalFunction = "Accessory storage or mechanical equipment room";

    /// <summary>The readings a route may cross once confirmed (Other, Day care: a corridor or lobby is what the reading
    /// couldn't rule out), shown apart from the end-only ones, under <see cref="OtherMeans"/>.</summary>
    public static IReadOnlyList<UseReading> MayBeCrossed(IReadOnlyList<UseReading> readings)
    {
        ArgumentNullException.ThrowIfNull(readings);
        return readings.Where(r => RoomUses.Table.Of(r.Use) is "other" or "day_care").ToList();
    }

    /// <summary>The readings no route crosses (Kitchen, Accessory storage), shown first, under <see cref="EndOnlyMeans"/>.</summary>
    public static IReadOnlyList<UseReading> EndOnly(IReadOnlyList<UseReading> readings)
    {
        ArgumentNullException.ThrowIfNull(readings);
        return readings.Where(r => RoomUses.Table.Of(r.Use) is not ("other" or "day_care")).ToList();
    }

    /// <summary>Whether <see cref="MechanicalMeans"/> is said: a room read from that row is in the list.</summary>
    public static bool SaysMechanical(IReadOnlyList<UseReading> readings)
    {
        ArgumentNullException.ThrowIfNull(readings);
        return readings.Any(r => r.Function == MechanicalFunction);
    }

    /// <summary>RevitMarks.Write's words for a write on an element that has no such parameter (the mark not bound
    /// to its category in this project).</summary>
    public const string NoParameter = "(the element has no such parameter)";

    /// <summary>What the pane says when Revit didn't take every write (the cold review's finding 3: the questions
    /// card's words spoke of Project Information and Save): what was confirmed, if anything (one Ctrl+Z undoes it),
    /// what wasn't and the likely reason (Gordium: Use not on Rooms in this project), and that nothing was checked.</summary>
    public static string NotWritten(IReadOnlyList<string> refused, int applied, string status)
    {
        ArgumentNullException.ThrowIfNull(refused);
        var done = applied > 0 && status == "Committed";
        var why = refused.Count > 0 ? string.Join("; ", refused) : $"Revit didn't take the change ({status})";
        // the advice only where a room has no Gordium: Use to write (RevitMarks.Write's own words), never where Revit
        // refused a write it had (the cold review's round 2, finding 2)
        var fix = refused.Any(r => r.Contains(NoParameter, StringComparison.Ordinal))
            ? " \"Gordium: Use\" isn't on those rooms in this project: click Mark for egress, then confirm again." : "";
        return done
            ? $"Confirmed {applied} room use{(applied == 1 ? "" : "s")} (Ctrl+Z undoes it); these weren't written: {why}. Nothing was checked.{fix}"
            : $"No room use was confirmed, so nothing was checked: {why}.{fix}";
    }

    private static string? Text(JsonElement o, string name) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
        && v.GetString() is { } s && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;
}
