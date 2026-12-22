namespace Gordium.Revit.Reading;

// The "Choose… ▾" menu (design pass sections 5 and 12, Decision 5, Ben 2026-12-20): a single question whose answers
// aren't one Yes and one No (the lot's survey's Survey / Tax map, the construction type). A yes/no question uses the
// No | Yes switch instead (YesNoSwitchState, GOD-54). Revit-free, so every state is tested; the Revit layer
// (AnswerSwitch.Menu) only draws what this says and passes the pick on.

/// <summary>What a pick (or a click on a switch's side) does.</summary>
/// <param name="Tap">Choose the value, forget the architect's unsaved answer, or keep what is shown.</param>
/// <param name="Value">The value chosen (<see cref="YesNoTap.Choose"/> only), else null.</param>
public sealed record AnswerTap(YesNoTap Tap, string? Value)
{
    /// <summary>Nothing changes.</summary>
    public static AnswerTap Keep { get; } = new(YesNoTap.Keep, null);
}

/// <summary>The "Choose… ▾" menu's rules: a single question with more than two answers (or answers other than Yes and
/// No). Blank says "Choose…"; every choice is listed, then "Clear answer", which takes the architect's unsaved answer
/// back (one saved in Project Information stays: Revit can't empty it from here). No "Not sure".</summary>
public static class ChooseMenu
{
    /// <summary>The menu's words while nothing is chosen or held.</summary>
    public const string Blank = "Choose…";

    /// <summary>What a screen reader hears as the state of a question nothing answers.</summary>
    public const string NotAnswered = "Not answered";

    /// <summary>The menu item that takes an unsaved answer back.</summary>
    public const string ClearAnswer = "Clear answer";

    /// <summary>What a field holds, as the switch and the menu compare it: the choice the check reads the mark as
    /// (SetupField.CurrentChoice, as SetupField.SelectedIndex reads it), never its raw text. Words Revit holds that are
    /// none of the choices (a "(leave blank)" typed in Revit beside its problem) show blank, so choosing that choice is
    /// a change Save writes, never a click that does nothing (review round 2 of #493's eval fixes).</summary>
    public static string? Held(SetupField field)
    {
        ArgumentNullException.ThrowIfNull(field);
        return field.CurrentChoice?.Value;
    }

    /// <summary>The words on the menu's button: the answer shown (chosen, else saved), else <see cref="Blank"/>. A held
    /// value that is none of the choices is said as it is held, never dropped.</summary>
    public static string Words(IReadOnlyList<FieldChoice> choices, string? chosen, string? held)
    {
        ArgumentNullException.ThrowIfNull(choices);
        return YesNoAnswer.Selected(chosen, held) is not { } shown ? Blank : choices.FirstOrDefault(c => c.Value == shown)?.Label ?? shown;
    }

    /// <summary>A choice picked: chosen, or, picking what Project Information holds, the unsaved choice forgotten.</summary>
    public static AnswerTap Pick(string? chosen, string? held, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value == held ? chosen is null ? AnswerTap.Keep : new(YesNoTap.Forget, null)
            : value == chosen ? AnswerTap.Keep : new(YesNoTap.Choose, value);
    }

    /// <summary>Whether "Clear answer" can do anything: only an answer chosen here and not saved. One saved in Project
    /// Information stays (Revit's writer can't empty a saved answer: SetupDraft.EmptiedWords), said on the item.</summary>
    public static bool CanClear(string? chosen) => chosen is not null;

    /// <summary>"Clear answer"'s hover words.</summary>
    public static string ClearWords(string? chosen, string? held) =>
        chosen is not null
            ? held is null ? "Back to not answered: the rules that need it say needs review." : "Back to the answer saved in Project Information."
            : held is null ? "Not answered yet." : "Saved in Project Information: change it there to empty it.";
}
