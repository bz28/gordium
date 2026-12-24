namespace Gordium.Revit.Reading;

// Step 3's per-room chips answered directly (Linear GOD-76): Sleeping rooms, Locked rooms and Rooms you pass through.
// A plain click gives Yes and a second click clears it again; a No only ever comes from the chip's own "Mark No" (or a
// right-click on the chip, which does the same). A plain click never makes a No: before GOD-76 the chips were tick boxes,
// so a double click on a blank bedroom saved "not a sleeping room" and dropped its escape-window rule.
//   A saved answer can't be written back to blank (Revit's mark holds Yes or No once set), so:
//   - a saved Yes is left as it is by a click, which only says how to change it (Mark No, or clear the mark in Revit);
//   - a saved No clicked gives an unsaved Yes, and a second click takes that back (the saved No again, nothing written).
// Gordium's own pre-tick of a sleeping room (its name, a bed, its room data: Save writes it Yes) is an unsaved Yes too: a
// click clears it to blank (never written, its rules in review), a second click makes it the architect's own Yes.
// Revit-free: decided and tested here; the add-in draws the chips and passes every press through Press.

/// <summary>The architect's own answer for a chip, in the draft (not saved yet).</summary>
public enum ChipChoice
{
    /// <summary>None: the chip shows what the model holds, else Gordium's pre-tick or the statement, else blank.</summary>
    None,

    /// <summary>Yes, chosen by a click.</summary>
    Yes,

    /// <summary>No, chosen by Mark No only.</summary>
    No,

    /// <summary>Left blank over Gordium's pre-tick (a sleeping room's): never written.</summary>
    Blank,
}

/// <summary>What the architect did to a chip.</summary>
public enum ChipAction
{
    /// <summary>A plain click (or Space): Yes, or clears an unsaved answer. Never a No.</summary>
    Click,

    /// <summary>The chip's Mark No (or a right-click on the chip).</summary>
    MarkNo,
}

/// <summary>What a press did.</summary>
public enum ChipResult
{
    /// <summary>The draft changed.</summary>
    Changed,

    /// <summary>Nothing to change (Mark No on a saved No).</summary>
    Unchanged,

    /// <summary>A click on a saved Yes: nothing changed; the page says how to change it.</summary>
    HeldYes,
}

/// <summary>A chip's own answer in the draft just before a press (<see cref="RoomChips.Capture"/>): the architect's
/// choice and whether their statement ("The unticked ones are No") covered it. A double click's second press puts it
/// back (<see cref="RoomChips.Restore"/>).</summary>
public readonly record struct ChipBefore(ChipChoice Choice, bool Stated);

public static class RoomChips
{
    /// <summary>What a chip shows: the architect's own answer first; else what the model holds; else (blank in the model)
    /// Gordium's pre-tick, then their statement's No (never over a pre-tick); else blank. A Blank choice stands only while the model is blank.</summary>
    public static TickAnswer Shown(bool? held, bool preTicked, bool stated, ChipChoice choice) => choice switch
    {
        ChipChoice.Yes => TickAnswer.Yes,
        ChipChoice.No => TickAnswer.No,
        ChipChoice.Blank when held is null => TickAnswer.Blank,
        _ => held switch
        {
            true => TickAnswer.Yes,
            false => TickAnswer.No,
            null when preTicked => TickAnswer.Yes,     // as the row: the statement never covers a pre-tick (SleepingRooms.Uncovered)
            null when stated => TickAnswer.No,
            null => TickAnswer.Blank,
        },
    };

    /// <summary>The architect's answer after <paramref name="action"/> on a chip now showing <see cref="Shown"/> of the
    /// same inputs, and what the press did. A plain click never gives a No that was not already saved: from blank it
    /// gives Yes; from an unsaved Yes or No it clears to blank (or back to the saved answer); a saved No gives Yes; a
    /// saved Yes stays (<see cref="ChipResult.HeldYes"/>). Mark No gives No (over a saved No, nothing). The statement over
    /// the chip is always dropped by a press (<see cref="Press"/>): the architect's own answer replaces it.</summary>
    public static (ChipChoice Choice, ChipResult Result) Next(bool? held, bool preTicked, bool stated, ChipChoice now, ChipAction action)
    {
        var shown = Shown(held, preTicked, stated, now);
        // what the chip shows with no answer of the architect's and no statement: a clear lands here, or on Blank over a pre-tick
        var cleared = held is null && preTicked ? ChipChoice.Blank : ChipChoice.None;
        if (action == ChipAction.MarkNo)
        {
            if (held == false)                                  // saved No already: any answer of the architect's taken back
                return (ChipChoice.None, now == ChipChoice.None ? ChipResult.Unchanged : ChipResult.Changed);
            return now == ChipChoice.No ? (ChipChoice.No, ChipResult.Unchanged) : (ChipChoice.No, ChipResult.Changed);
        }
        return shown switch
        {
            // a saved Yes: never cleared by a click (blank can't be written), nothing changed
            TickAnswer.Yes when held == true => (ChipChoice.None, now == ChipChoice.None ? ChipResult.HeldYes : ChipResult.Changed),
            // an unsaved Yes (the architect's, or Gordium's pre-tick): cleared (over a saved No: the saved No again)
            TickAnswer.Yes => (cleared, ChipResult.Changed),
            // a saved No: Yes
            TickAnswer.No when held == false && now != ChipChoice.No => (ChipChoice.Yes, ChipResult.Changed),
            // an unsaved No (Mark No, or the statement): cleared to blank (over a saved Yes: the saved Yes again)
            TickAnswer.No => (cleared, ChipResult.Changed),
            // blank: Yes
            _ => (ChipChoice.Yes, ChipResult.Changed),
        };
    }

    /// <summary>The architect's answer for a chip in the draft now (<see cref="ChipChoice.None"/> with none).</summary>
    public static ChipChoice Choice(SetupDraft? draft, string list, MarkDefinition mark, string id, string name)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(mark);
        if (draft is null)
            return ChipChoice.None;
        if (list == RoomsMarks.SleepingKey)
            return draft.RoomLeftBlank(id) ? ChipChoice.Blank : draft.RoomTick(id) switch { true => ChipChoice.Yes, false => ChipChoice.No, null => ChipChoice.None };
        return draft.MarkTick(mark, id, name) switch { true => ChipChoice.Yes, false => ChipChoice.No, null => ChipChoice.None };
    }

    /// <summary>Whether the architect's statement ("The unticked ones are No") covers the chip now.</summary>
    public static bool Stated(SetupDraft? draft, string list, MarkDefinition mark, string id, string name)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(mark);
        return draft is not null && (list == RoomsMarks.SleepingKey ? draft.StatedNot(id, name) : draft.StatedMarkNo(mark, id, name));
    }

    /// <summary>A press on <paramref name="box"/> of list <paramref name="list"/> (its key; <paramref name="mark"/> its
    /// mark), applied to the draft as it is now (never as the chip was drawn: a double click lands on the chip before it
    /// is drawn again). The model's answer and Gordium's pre-tick come from the box (the draft never changes them).</summary>
    public static ChipResult Press(SetupDraft draft, string list, MarkDefinition mark, TickBox box, ChipAction action)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(mark);
        ArgumentNullException.ThrowIfNull(box);
        var sleeping = list == RoomsMarks.SleepingKey;
        var stated = Stated(draft, list, mark, box.Id, box.Name);
        var preTicked = sleeping && box.PreTicked;
        // a "left blank" kept from a pre-tick no longer there (its bed deleted since) is no answer: the chip reads as the
        // page does (review round 2), never a Yes from a click on a No it shows
        var now = Choice(draft, list, mark, box.Id, box.Name) is var c && c == ChipChoice.Blank && !preTicked ? ChipChoice.None : c;
        var (choice, result) = Next(box.Held, preTicked, stated, now, action);
        if (result != ChipResult.Changed)
            return result;
        if (sleeping)
        {
            draft.UnstateNotSleeping(box.Id);
            switch (choice)
            {
                case ChipChoice.Yes: draft.TickRoom(box.Id, true); break;
                case ChipChoice.No: draft.TickRoom(box.Id, false); break;
                case ChipChoice.Blank: draft.LeaveRoomBlank(box.Id); break;
                default: draft.ForgetRoom(box.Id); break;
            }
        }
        else if (choice is ChipChoice.Yes or ChipChoice.No)
            draft.TickMark(mark, box.Id, box.Name, choice == ChipChoice.Yes);     // ends the statement's claim too
        else
            draft.ForgetMarkTick(mark, box.Id);                                    // and the statement's
        return result;
    }

    /// <summary>The open key that has the page say how to change a saved Yes (a click on it changes nothing).</summary>
    public static string HeldKey(string id) => ListPages.HeldPrefix + id;

    /// <summary>The page's words for a saved Yes clicked: nothing changed, and how to change it.</summary>
    public static string HeldWords(string name) =>
        $"{name} is saved Yes in the model, so a click leaves it. To change it, use its Mark No (saved when you save), or clear the mark in Revit's Properties.";

    /// <summary>A chip page's counts, for its head beside "Hide answered" (GOD-76): "4 Yes · 1 No · 4 not answered".
    /// A suggestion not accepted counts not answered; Gordium's pre-tick (Save writes it) counts Yes.</summary>
    public static string CountWords(TickList list)
    {
        ArgumentNullException.ThrowIfNull(list);
        var blank = list.Boxes.Count(b => b.Answer == TickAnswer.Blank || b.Pending);
        var yes = list.Boxes.Count(b => b.Answer == TickAnswer.Yes && !b.Pending);
        var no = list.Boxes.Count(b => b.Answer == TickAnswer.No && !b.Pending);
        return $"{yes} Yes · {no} No · {blank} not answered";
    }

    /// <summary>The chip's Mark No.</summary>
    public const string MarkNo = "Mark No";

    /// <summary>Mark No's hover.</summary>
    public const string MarkNoTip = "Marks this room No (saved when you save). A click on the room clears an unsaved No again. Right-click the room does the same as Mark No.";

    /// <summary>The draft marker's words (hover and key).</summary>
    public const string DraftWords = "not saved yet";

    /// <summary>The chip's own answer in the draft now, before a press: what a double click's second press puts back.</summary>
    public static ChipBefore Capture(SetupDraft draft, string list, MarkDefinition mark, TickBox box)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(box);
        return new(Choice(draft, list, mark, box.Id, box.Name), Stated(draft, list, mark, box.Id, box.Name));
    }

    /// <summary>A double click's second press: the chip as it was before the first (<paramref name="before"/>, from
    /// <see cref="Capture"/>), the press undone, never pressed again (review round 1 of GOD-76: pressed again, a statement's
    /// or Mark No's unsaved No went No → blank → Yes, and on Rooms you pass through a Yes loosens the route check). Its
    /// choice and the statement's claim on it both put back; nothing else in the draft touched.</summary>
    public static void Restore(SetupDraft draft, string list, MarkDefinition mark, TickBox box, ChipBefore before)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(mark);
        ArgumentNullException.ThrowIfNull(box);
        if (list == RoomsMarks.SleepingKey)
        {
            switch (before.Choice)
            {
                case ChipChoice.Yes: draft.TickRoom(box.Id, true); break;
                case ChipChoice.No: draft.TickRoom(box.Id, false); break;
                case ChipChoice.Blank: draft.LeaveRoomBlank(box.Id); break;
                default: draft.ForgetRoom(box.Id); break;
            }
            draft.UnstateNotSleeping(box.Id);
            if (before.Stated)
                draft.StateNotSleeping([new SleepingRoomRow(box.Id, box.Name, null, false, null, "", false)]);
            return;
        }
        if (before.Choice is ChipChoice.Yes or ChipChoice.No)
            draft.TickMark(mark, box.Id, box.Name, before.Choice == ChipChoice.Yes);
        else
            draft.ForgetMarkTick(mark, box.Id);
        if (before.Stated)
            draft.StateMarksNo(mark, [(box.Id, box.Name)]);
    }

    /// <summary>What is added to the system's double-click time for a chip's second press (ms): room for the chip to be
    /// drawn again between the two presses.</summary>
    public const long DoubleClickMarginMs = 200;

    /// <summary>The longest a double click's second press may follow the first and still undo it (ms): the system's
    /// double-click time (Windows' setting, GetDoubleClickTime: 500 ms by default, up to 5,000) plus
    /// <see cref="DoubleClickMarginMs"/> (review round 1 of GOD-76: a fixed 700 ms lost the second press under a longer
    /// setting).</summary>
    public static long DoubleClickWindow(uint systemMs) => systemMs + DoubleClickMarginMs;

    /// <summary>Whether a second press at <paramref name="now"/> follows a chip click at <paramref name="at"/> within
    /// <paramref name="windowMs"/> (<see cref="DoubleClickWindow"/>; ms, Environment.TickCount64): a later one never
    /// undoes that chip's press.</summary>
    public static bool WithinDoubleClick(long at, long now, long windowMs) => at > 0 && now >= at && now - at <= windowMs;

    /// <summary>The saved Yes chips of one level clicked (the page says how to change each: <see cref="HeldWords"/>):
    /// drawn in that level's block, under its chips, where the architect clicked (the Revit eval of GOD-76: drawn below
    /// every level, the note was screens away from the chip).</summary>
    public static IReadOnlyList<TickBox> HeldIn(IReadOnlyList<TickBox> level, IReadOnlySet<string> open)
    {
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(open);
        return level.Where(b => b.Held == true && b.Answer == TickAnswer.Yes && open.Contains(HeldKey(b.Id))).ToList();
    }
}
