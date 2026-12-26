using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gordium.Worker;

namespace Gordium.Revit.Reading;

/// <summary>One stated fact against the stated occupancy groups, in the checker's words (code_scope.GROUP_CONFLICTS).</summary>
/// <c>Sure</c>: given whatever the drawn stories turn out to be (the checker counts them, Setup can't: a hold only a tall
/// building gives is shown, never waited on).
public sealed record GroupsConflict(string Headline, string Why, string? Ask, bool Sure = true);

/// <summary>
/// The stated facts that contradict the stated occupancy groups (GOD-264, after GOD-259), asked in Setup before any
/// check: the worker's <c>model_shows</c> answer's <c>contradiction</c> (design_checker/code_scope.py contradiction), the
/// very holds the check gives, in the checker's own words (never a second copy here). Until it is answered, Check
/// project waits (<see cref="SetupScreen.ContradictionKey"/>). "Check as stated" writes
/// <see cref="Marks.GroupsConfirmed"/>: who (Revit's user name), the day, and the checker's fingerprint of exactly
/// what disagrees; the checker reads the groups on it only while that fingerprint still matches (any change lapses it,
/// and the hold comes back). Ben: "check against what they selected".
/// </summary>
public sealed record GroupsContradiction(string Headline, IReadOnlyList<GroupsConflict> Conflicts,
                                         IReadOnlyList<string> Groups, bool Confirmable, string? Risk, string? Key,
                                         string Format, string? ConfirmedBy, string? ConfirmedAt, bool StampLapsed)
{
    /// <summary>The button that confirms the groups as stated.</summary>
    public const string CheckWords = "Check as stated";

    /// <summary>The button that goes to the facts to correct one.</summary>
    public const string FixWords = "Fix it";

    /// <summary>The transaction "Check as stated" writes in (one Ctrl+Z): not one of the pane's own, so the results
    /// checked before it are stale (<see cref="ResultRows.OwnTransactions"/>).</summary>
    public const string Transaction = "Gordium: confirm the occupancy groups";

    /// <summary>Whether a confirmation matches now (the checker said who and when).</summary>
    public bool Confirmed => ConfirmedBy is not null && ConfirmedAt is not null;

    /// <summary>The card's title: the first hold's headline ("Correct the occupancy groups or the dwelling units: they
    /// disagree"), or, once confirmed, the groups as checked.</summary>
    public string Title => Confirmed ? $"Checked as {GroupsWords}, as stated" : Headline;

    /// <summary>"Group R-3", "Groups B and R-3".</summary>
    public string GroupsWords => (Groups.Count == 1 ? "Group " : "Groups ") + Joined(Groups);

    /// <summary>The line said once confirmed: "Checked as Group R-3, as Ben Zhao confirmed on 2026-12-26."</summary>
    public string? ConfirmedLine => Confirmed ? $"Checked as {GroupsWords}, as {ConfirmedBy} confirmed on {ConfirmedAt}." : null;

    /// <summary>Said where no groups are stated (or they can't be read): nothing stated to check it by, so only a
    /// correction settles it.</summary>
    public const string NotConfirmable = "No occupancy groups are stated, so there is nothing to check it by as stated: " +
                                         "correct the facts that disagree.";

    /// <summary>Said where a fact the card reads was chosen in the form and isn't saved yet.</summary>
    public const string AfterSave = "Save to see whether the facts still disagree.";

    /// <summary>"Check as stated"'s hover.</summary>
    public const string CheckTip = "Saves your confirmation on Project Information now (Ctrl+Z undoes it), with your Revit user name " +
                                   "and today's date. Gordium then checks by the groups as stated, until any of these facts changes.";

    /// <summary>"Fix it"'s hover: the field it opens (the occupancy groups' list, just above the card), then the facts to
    /// correct, as the checker names them (live session 19: it said "here" and did nothing visible).</summary>
    public static string FixTip(GroupsContradiction c) =>
        FixOpens + (string.Join("; ", (c ?? throw new ArgumentNullException(nameof(c))).Conflicts
            .Select(x => x.Ask).Where(a => a is { Length: > 0 }).Distinct()) is { Length: > 0 } asks
            ? " What disagrees, as the checker asks it: " + asks + "." : "");

    /// <summary>What "Fix it" does: opens the groups' list.</summary>
    public const string FixOpens = "Opens the occupancy groups' list above (Gordium: Occupancy groups), to correct them.";

    /// <summary>Said where a confirmation was written and no longer matches (a fact it was given against changed, or the
    /// mark was typed over).</summary>
    public const string Lapsed = "The facts changed since the groups were confirmed as stated, so Gordium asks again.";

    /// <summary>The contradiction in a <c>model_shows</c> answer's <c>shown</c> object, or null where it has none, or one
    /// this add-in can't read (then nothing is asked here, and the check still holds on it: the checker reads it again).</summary>
    public static GroupsContradiction? Parse(JsonElement shown)
    {
        if (shown.ValueKind != JsonValueKind.Object || !shown.TryGetProperty("contradiction", out var c) ||
            c.ValueKind != JsonValueKind.Object)
            return null;
        try
        {
            static string? Str(JsonElement o, string name) =>
                o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            var conflicts = c.GetProperty("conflicts").EnumerateArray()
                .Select(x => new GroupsConflict(Str(x, "headline") ?? throw new FormatException("headline"),
                                                Str(x, "why") ?? throw new FormatException("why"), Str(x, "ask"),
                                                !(x.TryGetProperty("sure", out var s) && s.ValueKind == JsonValueKind.False)))
                .ToList();
            var groups = c.TryGetProperty("groups", out var g) && g.ValueKind == JsonValueKind.Array
                ? g.EnumerateArray().Select(x => x.GetString() ?? throw new FormatException("groups")).ToList() : [];
            var confirmable = c.GetProperty("confirmable").GetBoolean();
            var key = Str(c, "key");
            if (conflicts.Count == 0 || confirmable && (key is null || groups.Count == 0))
                return null;
            string? by = null, at = null;
            if (c.TryGetProperty("confirmed", out var done) && done.ValueKind == JsonValueKind.Object)
                (by, at) = (Str(done, "by"), Str(done, "at"));
            return new GroupsContradiction(Str(c, "headline") ?? conflicts[0].Headline, conflicts, groups, confirmable,
                                           Str(c, "risk"), key, Str(c, "format") ?? throw new FormatException("format"),
                                           by, at, c.TryGetProperty("stamp_lapsed", out var l) && l.ValueKind == JsonValueKind.True);
        }
        catch (Exception e) when (e is FormatException or InvalidOperationException or KeyNotFoundException)
        {
            return null;
        }
    }

    /// <summary>What "Check as stated" writes in <see cref="Marks.GroupsConfirmed"/>: the checker's format and key, the
    /// groups, the holds it is given against, who (Revit's user name: a shared login records that login) and the day (YYYY-MM-DD). Null where nothing
    /// can be confirmed (no groups stated).</summary>
    public string? Stamp(string by, string day)
    {
        if (!Confirmable || Key is null || Groups.Count == 0)
            return null;
        var who = string.Join(' ', (by ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var stamp = new JsonObject
        {
            ["format"] = Format, ["key"] = Key, ["groups"] = new JsonArray([.. Groups.Select(x => (JsonNode)x)]),
            // what it is given against: each hold the card showed (the checker reads it only while every hold it then
            // gives is one of these: a hold a fact outside the key unmasks was never confirmed, review round 1 of #750)
            ["against"] = new JsonArray([.. Conflicts.Select(x => x.Headline).Distinct().Order(StringComparer.Ordinal).Select(x => (JsonNode)x)]),
            ["by"] = who.Length > 0 ? who : "a Revit user (no user name set)", ["at"] = day,
        };
        return stamp.ToJsonString();
    }

    /// <summary>The write "Check as stated" makes (one mark on Project Information), or null where nothing can be
    /// confirmed.</summary>
    public MarkWrite? Write(string by, DateTime today) =>
        Stamp(by, today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)) is { } text
            ? new MarkWrite(SetupFacts.ProjectInformation, false, Marks.GroupsConfirmed, new MarkValue(true, Text: text), "Project Information")
            : null;

    /// <summary>The marks the contradiction is read from: one chosen in the form and not saved yet makes the card (worked
    /// out from the facts saved) no longer the facts' answer, so it waits for Save, which asks again.</summary>
    public static readonly IReadOnlyList<MarkDefinition> Reads =
    [
        Marks.OccupancyGroups, Marks.Use, Marks.DwellingUnits, Marks.PrimaryBuildings, Marks.UnitsInAttachedBuilding,
        Marks.AccessoryDwellingUnit, Marks.AduDetached, Marks.AdusOnParcel, Marks.HomeOccupation, Marks.TownhouseUnits,
        Marks.R2SleepingUnits, Marks.FollowsBuildingCode,
    ];

    /// <summary>Whether Check project waits on the card: unanswered (<see cref="Open"/>) and a hold sure whatever the
    /// drawn stories (<see cref="GroupsConflict.Sure"/>); one only a tall building gives is left to the check's own hold.</summary>
    public static bool Waits(SetupScreen screen, SetupDraft? draft) =>
        Open(screen, draft) && screen.Contradiction!.Conflicts.Any(x => x.Sure);

    /// <summary>Said where no hold shown is sure: whether the facts disagree waits for the drawn stories.</summary>
    public const string OnStories = "Whether these disagree depends on the stories above grade plane, which Gordium counts " +
                                    "from the model when it checks, and the check doesn't wait on it.";

    /// <summary>Whether the card stands unanswered on this screen: a contradiction given for the facts saved, not
    /// confirmed, and none of the facts it reads chosen anew in the form (Save asks again).</summary>
    public static bool Open(SetupScreen screen, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        return screen.Contradiction is { Confirmed: false } && !Unsaved(draft);
    }

    /// <summary>Whether a fact the card reads is chosen in the form and not saved: the card, confirmed or not, answers the
    /// facts saved, so it says <see cref="AfterSave"/> (live session 19: a confirmed card said nothing).</summary>
    public static bool Unsaved(SetupDraft? draft) => draft is not null && Reads.Any(m => draft.Chosen(m) is not null);

    private static string Joined(IReadOnlyList<string> words) =>
        words.Count <= 1 ? string.Join("", words) : string.Join(", ", words.Take(words.Count - 1)) + " and " + words[^1];
}

/// <summary>
/// The request Setup sends <c>model_shows</c> with for the contradiction card (GOD-264): the lot facts and the building
/// block exactly as a check sends them (<see cref="ProjectFacts.Read"/>, <see cref="BuildingFacts.Read"/>), and each
/// room's unit, use and function marks with its level (what code_scope.unit_marks reads), all from marks alone: quick,
/// no geometry, so asking it never holds Setup up.
/// </summary>
public static class GroupsShown
{
    /// <summary>The model Setup asks the card on: its marks (RevitMarks.Model), with the worksets and the links read beside
    /// them, never the inside (Setup stays quick), so its rooms stop where the check's do (<see cref="Rooms"/>).</summary>
    public static RevitModel SetupModel(RevitModel marks, IReadOnlyList<WorksetRecord>? worksets, IReadOnlyList<InteriorLink>? links)
    {
        ArgumentNullException.ThrowIfNull(marks);
        return marks with { UserWorksets = worksets ?? [], Interior = new InteriorRecords { Links = [.. links ?? []] } };
    }

    /// <summary>The <c>facts</c> and <c>interior</c> to send.</summary>
    public static (JsonObject Facts, JsonObject Interior) Request(RevitModel model, PlaceInfo? place)
    {
        ArgumentNullException.ThrowIfNull(model);
        var facts = ProjectFacts.Read(model, place).Facts.DeepClone().AsObject();
        var interior = new JsonObject { ["format"] = "gordium.interior/1", ["units"] = "ft" };
        if (BuildingFacts.Read(model).Building is { } building)
            interior["building"] = building.DeepClone();
        interior["rooms"] = Rooms(model);
        return (facts, interior);
    }

    /// <summary>Each room as a check sends its marks (RouteReader.RoomMarks: use, function, unit), with its level as
    /// the check sends it (its UniqueId: RouteReader's room level, from RoomRecord.LevelId, the same Room.Level), so the
    /// key model_shows gives here is the check's own; none where a room can't be read, as a check then sends none.
    /// Setup reads no inside (its model has the marks, the worksets and the links: SetupFlow), so only what Setup can
    /// see stops them here: a closed workset or a link that could hold a room (live session 19: gated on the inside
    /// read, Setup sent no rooms at all, so unit marks never raised the card and a stamp never matched the check).</summary>
    internal static JsonArray Rooms(RevitModel model)
    {
        var rooms = new JsonArray();
        var marks = MarkReading.Rooms(model);
        if (marks is null || InteriorReader.WorksetAndLinkRoomBlockers(model).Count > 0)
            return rooms;
        var marked = MarkReading.InDesign(model).ToDictionary(e => e.UniqueId, StringComparer.Ordinal);
        var notes = new List<InteriorNote>();
        foreach (var r in marks)
        {
            var room = new JsonObject { ["id"] = r.Id, ["name"] = r.Name };
            if (marked.TryGetValue(r.Id, out var e) && e.LevelId is { } level)
                room["level"] = level;
            RouteReader.RoomMarks(r, room, notes);
            rooms.Add(room);
        }
        return rooms;
    }

    /// <summary>Whether Save and check waits before checking (live session 19: on a fresh model it checked before the
    /// card could show): the facts saved (<paramref name="request"/>, their fingerprint) not yet answered
    /// (<paramref name="answeredFor"/>) and not failed (<paramref name="failedFor"/>: the worker couldn't say, so nothing
    /// waits on it; the check still holds on a contradiction, the checker reads it again).</summary>
    public static bool Waiting(string? request, string? answeredFor, string? failedFor) =>
        request is not null && request != answeredFor && request != failedFor;

    /// <summary>Said while Save and check waits for the answer.</summary>
    public const string WaitingWords = "Checking whether the facts saved disagree with the occupancy groups first.";

    /// <summary>The request's fingerprint: asked again only when something it reads changed.</summary>
    public static string Fingerprint(JsonObject facts, JsonObject interior) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(facts.ToJsonString() + "\n" + interior.ToJsonString())));
}
