namespace Gordium.Revit.Reading;

// Setup's step 3 card for the rooms the model has that Gordium can't read (Linear GOD-221; the live check of #681 on
// 2026-12-24: a bedroom whose facade wall was turned off Room Bounding read "not enclosed" and vanished from Setup with no
// card). The same rooms the checker is sent with no floor (MarkReading.RoomBlockers and UnplacedMaybeSleeping), each with
// its level and what to do in plain words: never a pass, never a question Setup can answer. Revit-free: decided and
// tested here.

/// <summary>A room the model has that Gordium can't read.</summary>
/// <param name="Id">Its UniqueId (Show in model selects it, unless it isn't placed).</param>
/// <param name="Name">Its name and number as the lists name rooms ("Bedroom 2 204").</param>
/// <param name="Level">Its level's name, or null where Revit gives none.</param>
/// <param name="Placement">Why it can't be read: not enclosed, redundant, or not placed; null where Revit gave none.</param>
public sealed record RoomNotRead(string Id, string Name, string? Level, RoomPlacement? Placement)
{
    /// <summary>What is wrong and what to do, in plain words (<see cref="RoomsNotRead.Line"/>).</summary>
    public string Line => RoomsNotRead.Line(Placement);

    /// <summary>What it leaves in the results until it is fixed (<see cref="RoomsNotRead.Leaves"/>).</summary>
    public string Leaves => RoomsNotRead.Leaves(Placement);

    /// <summary>Whether Revit can select it in a view: a room not placed is on no plan.</summary>
    public bool Selectable => Placement != RoomPlacement.Unplaced;
}

/// <summary>What Show in model did for the rooms Gordium can't read (GOD-236).</summary>
/// <param name="Selected">How many rooms were found and selected.</param>
/// <param name="OnLevel">How many of them are on the level whose plan was opened and zoomed to (the level most are on).</param>
/// <param name="Tagged">How many of those have a room tag in that plan (selected with them).</param>
/// <param name="Level">That level's name, or null where Revit gives none.</param>
/// <param name="Opened">Whether a plan of that level was opened (or was the active view).</param>
/// <param name="Zoomed">Whether Revit zoomed that plan to them.</param>
/// <param name="PropertiesOpened">Whether Properties was opened to show them (it was closed).</param>
/// <param name="Drawn">Whether the plan opened draws any of them (one of another phase draws none).</param>
public sealed record RoomsShown(int Selected, int OnLevel, int Tagged, string? Level, bool Opened, bool Zoomed, bool PropertiesOpened,
                                bool Drawn);

public static class RoomsNotRead
{
    /// <summary>The key of step 3's card and page.</summary>
    public const string Key = "rooms_not_read";

    /// <summary>The card's and page's name.</summary>
    public const string Name = "Rooms Gordium can't read";

    /// <summary>The card's hover: what the list is.</summary>
    public const string Tip = "Rooms in the model that Gordium can't read: their rules need review until each is fixed in Revit.";

    /// <summary>The rooms the model has that Gordium can't read, in the model's order: every room on the plan it can't
    /// read there (not enclosed, redundant: <see cref="MarkReading.RoomBlockers"/>), then every room not placed that is or
    /// may be a sleeping room (<see cref="MarkReading.UnplacedMaybeSleeping"/>): exactly the rooms the checker is sent with
    /// no floor, so each one's rules need review.</summary>
    public static IReadOnlyList<RoomNotRead> Of(RevitModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return MarkReading.RoomBlockers(model).Concat(MarkReading.UnplacedMaybeSleeping(model))
            .Select(e => new RoomNotRead(e.UniqueId, ElementNames.Of("Rooms", e.Name, e.Number, null, 0),
                                         string.IsNullOrWhiteSpace(e.LevelName) ? null : e.LevelName.Trim(), e.Placement))
            .ToList();
    }

    /// <summary>How many other rooms are only in schedules (not placed, and nothing says anyone sleeps there): not read,
    /// and none of their rules is checked, so they are counted on the page, never listed.</summary>
    public static int OthersUnplaced(RevitModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return MarkReading.UnplacedRooms(model).Count - MarkReading.UnplacedMaybeSleeping(model).Count;
    }

    /// <summary>What is wrong with a room and what to do.</summary>
    public static string Line(RoomPlacement? placement) => placement switch
    {
        RoomPlacement.NotEnclosed => "Not enclosed: check its walls are Room Bounding, or close the gap with a room separation line.",
        RoomPlacement.Redundant => "In the same area as another room: delete one.",
        // marking it Sleeping room No settles it too (MarkReading.UnplacedMaybeSleeping), as step 1's banner says
        RoomPlacement.Unplaced => "Not placed (only in a schedule): place it in its area, mark it Sleeping room No, or delete it.",
        _ => "Its placement couldn't be read: check it is placed in an enclosed area, or delete it.",
    };

    /// <summary>What a room not read leaves in the results until it is fixed.</summary>
    public static string Leaves(RoomPlacement? placement) => placement == RoomPlacement.Unplaced
        ? "Until then, its sleeping-room rules need review."
        : "Until then, its own rules and its story's escape routes need review.";

    /// <summary>The card's line: how many to review, then why by kind ("2 rooms to review · 1 not enclosed · 1 not
    /// placed").</summary>
    public static string CardLine(IReadOnlyList<RoomNotRead> rooms)
    {
        ArgumentNullException.ThrowIfNull(rooms);
        var parts = new List<string> { Rooms(rooms.Count) + " to review" };
        foreach (var (p, words) in Kinds)
            if (rooms.Count(r => r.Placement == p) is > 0 and var n)
                parts.Add($"{n} {words}");
        return string.Join(" · ", parts);
    }

    private static readonly (RoomPlacement?, string)[] Kinds =
        [(RoomPlacement.NotEnclosed, "not enclosed"), (RoomPlacement.Redundant, "in the same area as another"), (RoomPlacement.Unplaced, "not placed"),
         (null, "placement not read")];

    /// <summary>The page's line under its list for the other rooms only in schedules, or null for none.</summary>
    public static string? OthersLine(int n) => n <= 0 ? null
        : n == 1 ? "1 other room is only in a schedule (not placed, and not a sleeping room by its mark, name, Occupancy or Department): it isn't read."
        : $"{n} other rooms are only in schedules (not placed, and not sleeping rooms by their marks, names, Occupancy or Department): they aren't read.";

    /// <summary>The Sleeping rooms page's line when rooms aren't on its list because Gordium can't read them, or null.</summary>
    public static string? SleepingNote(int n) => n <= 0 ? null
        : $"{(n == 1 ? "1 room isn't" : $"{n} rooms aren't")} listed here: Gordium can't read {(n == 1 ? "it" : "them")} (see {Name}).";

    /// <summary>The page's line after Show in model: how many it selected, and how many it couldn't (not placed: on no
    /// plan).</summary>
    public static string SelectedLine(int selected, int notPlaced)
    {
        var said = selected == 0 ? RoomsMarks.NoneFound : selected == 1 ? "Selected 1 room." : $"Selected {selected} rooms.";
        return notPlaced <= 0 ? said
            : said + (notPlaced == 1 ? " 1 isn't placed, so Revit can't show it." : $" {notPlaced} aren't placed, so Revit can't show them.");
    }

    /// <summary>The page's line after Show in model (GOD-236): what was selected and zoomed to, and where to see each
    /// room. A room Gordium can't read may have no outline in Revit (one not enclosed has none; a redundant one has no
    /// area), so selecting it may highlight nothing; its tag, where it has one, is selected with it and shows where it
    /// is, and the plan is centred on it either way. With tags selected too, Properties lists them apart from the rooms, so
    /// "see the rest" says under Rooms. The rooms not placed are counted as before.</summary>
    public static string ShownLine(RoomsShown shown, int notPlaced)
    {
        ArgumentNullException.ThrowIfNull(shown);
        if (shown.Selected == 0)
            return SelectedLine(0, notPlaced);
        var all = shown.Selected == 1 ? "it" : "them";
        var one = shown.OnLevel == 1;
        var where = shown.Level is { Length: > 0 } level ? $"on {level}" : one ? "on its plan" : "on their plan";
        var rest = shown.Selected - shown.OnLevel;
        var count = one ? "one" : shown.OnLevel.ToString(System.Globalization.CultureInfo.InvariantCulture);
        // where Revit couldn't zoom or the plan doesn't draw them: the rooms on the plan named plainly ("the 2 on Level 1",
        // "2 of them" where the level has no name), the ones on other levels in a sentence of their own, so no pronoun
        // points at the wrong rooms (wording skeptics of #719)
        var named = shown.Level is { Length: > 0 };
        var plan = named ? $"the plan on {shown.Level}" : rest <= 0 ? $"the plan of {(one ? "its" : "their")} level"
            : $"a plan of the level where {(one ? "one of them is" : $"{count} of them are")}";
        // counted, never "the other": after a sentence about some of the plan's rooms, "the other" read as one of them
        var elsewhere = rest <= 0 ? "" : rest == 1 ? " 1 room is on another level." : $" {rest} rooms are on other levels.";
        var others = rest <= 0 ? "" : rest == 1 ? "; the other is on another level" : $"; the other {rest} are on other levels";
        string said;
        if (!shown.Opened || shown.OnLevel == 0)
            said = $"Selected {Rooms(shown.Selected)}; no plan of {(shown.Selected == 1 ? "its" : "their")} level could be opened. See {all} in Properties.";
        else
        {
            var to = shown.Selected == shown.OnLevel ? (one ? "it" : "them") : $"the {count}";
            var it = one ? "it" : "them";
            if (!shown.Zoomed)
                // the plan is open and the tags selected: said so, never only Properties (cold review of #719)
                said = $"Selected {Rooms(shown.Selected)} and opened {plan}, but Revit couldn't zoom to " +
                       $"{(rest <= 0 ? it : named ? $"the {count} on {shown.Level}" : one ? "that one" : $"those {count}")}." +
                       // the tags of the plan's rooms, then the rooms on other levels, then one place to see the rest
                       (shown.Tagged >= shown.OnLevel ? (one ? " Its tag is selected with it." : " Their tags are selected with them.")
                        : shown.Tagged == 0 ? ""
                        : $" {shown.Tagged} {(shown.Tagged == 1 ? "has its tag" : "have their tags")} selected with {(shown.Tagged == 1 ? "it" : "them")}.") +
                       elsewhere +
                       // with tags selected too, Properties shows the rooms under Rooms; both groups named where both need it
                       (shown.Tagged >= shown.OnLevel ? (rest <= 0 ? "" : $" See {(rest == 1 ? "it" : "them")} in Properties, under Rooms.")
                        : shown.Tagged == 0 ? $" See {(rest <= 0 ? all : shown.Selected == 2 ? "both" : $"all {shown.Selected}")} in Properties."
                        : rest <= 0 ? " See the rest in Properties, under Rooms."
                        : $" See the {shown.OnLevel - shown.Tagged} without a tag and the {rest} on {(rest == 1 ? "another level" : "other levels")} in Properties, under Rooms.");
            else if (!shown.Drawn)
                // no plan of the level draws them (another phase): zoomed to where they are placed, said so
            {
                // "the one on Level 1 is placed": the level says which; all of them in Properties, those on the plan too
                var they = rest <= 0 ? (one ? "it is" : "they are") : named ? $"the {count} on {shown.Level} {(one ? "is" : "are")}"
                    : one ? "one of them is" : $"{count} of them are";
                said = $"Selected {Rooms(shown.Selected)} and zoomed to where {they} placed{(named && rest <= 0 ? " " + where : "")}, but the plan opened doesn't draw {it} " +
                       $"({(one ? "its" : "their")} phase may differ).{elsewhere} See {(rest <= 0 ? all : shown.Selected == 2 ? "both" : $"all {shown.Selected}")} in Properties.";
            }
            else
            {
                var see = shown.Tagged >= shown.OnLevel ? (one ? "its tag shows where it is." : "their tags show where they are.")
                    : shown.Tagged == 0 ? (one ? "see it in Properties." : "see them in Properties.")
                    : $"{shown.Tagged} {(shown.Tagged == 1 ? "has a tag showing where it is" : "have tags showing where they are")}; see the rest in Properties, under Rooms.";
                said = $"Selected {Rooms(shown.Selected)} and zoomed to {to} {where}{others}. Revit may draw no outline for {it}, so {see}";
            }
        }
        return notPlaced <= 0 ? said
            : said + (notPlaced == 1 ? " 1 isn't placed, so Revit can't show it." : $" {notPlaced} aren't placed, so Revit can't show them.");
    }

    /// <summary>The hover of that line: where Properties is (as SetupSteps.SelectedWords says for the marks).</summary>
    public static string ShownTip(bool propertiesOpened) =>
        (propertiesOpened ? "Properties was opened. " : "") + "Where Properties shares this form's dock, it is the tab beside it.";

    /// <summary>The page's line in place of Show in model when no room of it is on a plan: none can be selected.</summary>
    public static string NoneSelectable(int notPlaced) =>
        notPlaced == 1 ? "It isn't placed, so Revit can't show it: find it in a room schedule." : "They aren't placed, so Revit can't show them: find them in a room schedule.";

    /// <summary>The Sleeping rooms card's line when every room is one Gordium can't read (never "no rooms drawn yet").</summary>
    public const string NoneReadable = "no room Gordium can read yet";

    /// <summary>The Sleeping rooms page's count line with no room to tick (none drawn, or none Gordium can read): never
    /// "All answered"; the page under it says why.</summary>
    public const string NothingToAnswer = "Nothing to answer here yet";

    /// <summary>"1 room", "3 rooms".</summary>
    private static string Rooms(int n) => n == 1 ? "1 room" : $"{n} rooms";
}
