namespace Gordium.Revit.Reading;

// The No | Yes switch for every yes/no question (GOD-54, Ben 2026-12-22; it replaces the small Yes / No toggle of
// GOD-29, in which a blank and a No looked alike and one click on a blank answered it): two sides, both empty until the
// architect clicks one, so not answered, No and Yes never look alike. A click on a side chooses it; the side selected,
// clicked again, drops the architect's unsaved choice (YesNoAnswer.Tap). An answer only saved in Project Information,
// clicked again, changes nothing: Revit can't empty a saved Yes / No from here, and the switch never shows a blank the
// model doesn't hold; its side says so on hover. An undo arrow beside a changed answer (one chosen here, not saved)
// drops it too; it never writes anything (a saved answer is undone with Revit's Ctrl+Z). Revit-free, so every state is
// tested; the Revit layer (YesNoSwitch) only draws what this says and passes the click on.

/// <summary>The No | Yes switch's state: which questions take it, its sides in order, what each side and the undo arrow
/// say, and when the arrow shows. What a click does is <see cref="YesNoAnswer.Tap"/>.</summary>
public static class YesNoSwitchState
{
    /// <summary>The Yes side's words.</summary>
    public const string YesLabel = "Yes";

    /// <summary>The No side's words.</summary>
    public const string NoLabel = "No";

    /// <summary>Whether the choices are one Yes and one No (by their words: a "has none" line's Yes side writes the mark's
    /// No value, and the words are what the architect reads), so the switch fits; any other list takes the menu.</summary>
    public static bool Fits(IReadOnlyList<FieldChoice> choices)
    {
        ArgumentNullException.ThrowIfNull(choices);
        return choices.Count == 2 && choices.Count(c => c.Label == YesLabel) == 1 && choices.Count(c => c.Label == NoLabel) == 1;
    }

    /// <summary>The sides, left to right: No, then Yes (Ben, 2026-12-22), each the value it writes.</summary>
    public static IReadOnlyList<FieldChoice> Sides(IReadOnlyList<FieldChoice> choices)
    {
        if (!Fits(choices))
            throw new ArgumentException("The switch needs one Yes and one No choice.", nameof(choices));
        return [choices.First(c => c.Label == NoLabel), choices.First(c => c.Label == YesLabel)];
    }

    /// <summary>Whether the side worth <paramref name="value"/> shows selected: the architect's choice, else what is
    /// saved. Neither side when nothing is, nor when Revit holds words that are neither side's value.</summary>
    public static bool IsSelected(string? chosen, string? held, string value) => YesNoAnswer.Selected(chosen, held) == value;

    /// <summary>The switch's state as a screen reader says it: the selected side's words, else "Not answered".</summary>
    public static string Status(IReadOnlyList<FieldChoice> choices, string? chosen, string? held)
    {
        ArgumentNullException.ThrowIfNull(choices);
        return YesNoAnswer.Selected(chosen, held) is { } shown && choices.FirstOrDefault(c => c.Value == shown) is { } side
            ? side.Label : ChooseMenu.NotAnswered;
    }

    /// <summary>Whether the undo arrow shows: only beside an answer chosen here, not saved, and other than what Project
    /// Information holds (a choice equal to it changes nothing, so Save wouldn't count it: review of GOD-54).</summary>
    public static bool CanUndo(string? chosen, string? held) => chosen is not null && chosen != held;

    /// <summary>What Project Information holds as one of the switch's sides, else null: words Revit holds that are
    /// neither side's value read as not answered, as <see cref="Status"/> says them (review of GOD-54).</summary>
    public static string? HeldSide(IReadOnlyList<FieldChoice> choices, string? held)
    {
        ArgumentNullException.ThrowIfNull(choices);
        return held is not null && choices.Any(c => c.Value == held) ? held : null;
    }

    /// <summary>The undo arrow's name, as a screen reader says it.</summary>
    public static string UndoName(string question) => $"Undo the unsaved answer: {question}";

    /// <summary>The undo arrow's hover words: what it goes back to.</summary>
    public static string UndoWords(string? held, Func<string, string> labelOf)
    {
        ArgumentNullException.ThrowIfNull(labelOf);
        return held is null
            ? "Undo: back to not answered (the rules that need it say needs review). Nothing is written."
            : $"Undo: back to {labelOf(held)}, as saved in Project Information. Nothing is written.";
    }

    /// <summary>A side's hover words: what a click on it does now.</summary>
    public static string SideWords(string? chosen, string? held, string value, Func<string, string> labelOf)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(labelOf);
        var label = labelOf(value);
        if (!IsSelected(chosen, held, value))
            return YesNoAnswer.Selected(chosen, held) is null
                ? $"Not answered: the rules that need it say needs review. Click to answer {label}."
                : value == held
                    ? $"Click to go back to {label}, as saved in Project Information."
                    : $"Click to change the answer to {label} (saved when you click Save).";
        if (chosen is null)
            return $"{label}, saved in Project Information. Clicking it again changes nothing: to empty it, change it in Project Information.";
        if (held == chosen)
            return $"{label}, as saved in Project Information.";
        return held is null
            ? $"{label}, saved when you click Save. Click {label} again to leave it unanswered."
            : $"{label}, saved when you click Save (saved now: {labelOf(held)}). Click {label} again to keep {labelOf(held)}.";
    }
}
