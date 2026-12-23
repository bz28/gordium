namespace Gordium.Revit.Reading;

// The Yes / No switch's rules (GOD-21, the setup redesign Ben approved 2026-12-19): a two-part [ Yes | No ] control in
// which neither side is selected until the architect taps one. Never a toggle that starts at No: a toggle has no "not
// answered" state, and a No the architect never gave can turn a fail into a pass. Revit-free, so every state is tested;
// the Revit layer (YesNoSwitch) only draws what this says and passes the tap on.

/// <summary>What a tap on one side of the switch does.</summary>
public enum YesNoTap
{
    /// <summary>The side tapped becomes the architect's choice (in the draft: written only on Save).</summary>
    Choose,

    /// <summary>The architect's own choice, not saved yet, is taken back (<see cref="SetupDraft.Forget"/>): the switch
    /// shows what Project Information holds again, unanswered where it holds nothing.</summary>
    Forget,

    /// <summary>Nothing changes: the side tapped is the answer already saved in Project Information, and Revit's writer
    /// can't empty a Yes / No once saved (as it can't a number: SetupDraft.EmptiedWords). The switch keeps showing it,
    /// never a blank the model doesn't hold.</summary>
    Keep,
}

/// <summary>The Yes / No switch's state and taps, from the architect's choice not saved yet and what the mark holds.</summary>
public static class YesNoAnswer
{
    /// <summary>The value the switch shows selected: the architect's choice, else what is saved, else null (neither
    /// side selected: not answered).</summary>
    public static string? Selected(string? chosen, string? held) => chosen ?? held;

    /// <summary>What a tap on the side worth <paramref name="tapped"/> does. The side Project Information holds, while
    /// the architect has chosen another: their unsaved choice taken back, never chosen again as a "change" to what is
    /// already saved (as the menu's <see cref="ChooseMenu.Pick"/>; review of GOD-54). Another side than the one selected:
    /// chosen. The side selected again: the architect's unsaved choice taken back (unanswered, where nothing is saved),
    /// or, for an answer only saved, kept (never shown blank while the model holds it).</summary>
    public static YesNoTap Tap(string? chosen, string? held, string tapped)
    {
        ArgumentNullException.ThrowIfNull(tapped);
        if (chosen is not null && tapped == held)
            return YesNoTap.Forget;
        if (Selected(chosen, held) != tapped)
            return YesNoTap.Choose;
        return chosen is not null ? YesNoTap.Forget : YesNoTap.Keep;
    }

    /// <summary>The switch's hover words: what it holds now and what a tap on the selected side does.
    /// <paramref name="labelOf"/> turns a value into its side's words ("Yes"; a "has none" line's "No" is its "Yes" value).</summary>
    public static string Words(string? chosen, string? held, Func<string, string> labelOf)
    {
        ArgumentNullException.ThrowIfNull(labelOf);
        if (Selected(chosen, held) is not { } shown)
            return NotAnswered;
        var side = labelOf(shown);
        if (chosen is null)
            return $"Saved as {side} in Project Information. Clicking {side} again changes nothing: click the other side to change it, or empty it in Project Information.";
        if (held is null || held == chosen)
            return held is null
                ? $"{side}, saved when you click Save. Click {side} again to leave it unanswered."
                : $"{side}, as saved in Project Information.";
        return $"{side}, saved when you click Save (saved now: {labelOf(held)}). Click {side} again to keep {labelOf(held)}.";
    }

    /// <summary>The words of a switch with neither side selected.</summary>
    public const string NotAnswered = "Not answered: the rules that need it say needs review. Click one side to answer.";
}
