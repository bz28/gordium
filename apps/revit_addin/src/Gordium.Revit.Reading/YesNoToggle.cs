namespace Gordium.Revit.Reading;

// The Yes / No toggle (design pass section 5 and Decision 5, Ben 2026-12-20): one switch per yes/no fact that starts
// blank, its knob in the middle and its outline dashed, "Not answered" beside it; a click on its right half answers Yes,
// on its left half No; once answered a click flips it; "Clear answer" (right-click, or Delete) takes the architect's
// unsaved answer back. Never a switch that starts at No: a blank is never a No, and a No the architect never gave can
// turn a fail into a pass. There is no "Not sure": a blank already means not answered and keeps its rules at needs
// review. A question with any other answers than one Yes and one No uses the "Choose… ▾" menu (ChooseMenu) instead.
// Revit-free, so every state is tested; the Revit layer (AnswerSwitch) only draws what this says and passes the click on.

/// <summary>What the toggle shows: blank (knob in the middle, dashed), on (Yes) or off (No).</summary>
public enum ToggleFace { Blank, Yes, No }

/// <summary>What a click (or a key) on the toggle does.</summary>
/// <param name="Tap">Choose the value, forget the architect's unsaved answer, or keep what is shown.</param>
/// <param name="Value">The value chosen (<see cref="YesNoTap.Choose"/> only), else null.</param>
public sealed record ToggleTap(YesNoTap Tap, string? Value)
{
    /// <summary>Nothing changes.</summary>
    public static ToggleTap Keep { get; } = new(YesNoTap.Keep, null);
}

/// <summary>The toggle's rules, from its two choices, the architect's choice not saved yet and what the mark holds.</summary>
public static class YesNoToggle
{
    /// <summary>The side's word that turns the toggle on.</summary>
    public const string YesLabel = "Yes";

    /// <summary>The side's word that turns the toggle off.</summary>
    public const string NoLabel = "No";

    /// <summary>The words beside a blank toggle.</summary>
    public const string NotAnswered = "Not answered";

    /// <summary>The menu item that takes an unsaved answer back.</summary>
    public const string ClearAnswer = "Clear answer";

    /// <summary>Whether the choices are one Yes and one No (by their words: a "has none" mark's Yes side writes the mark's
    /// No value, and the words are what the architect reads), so the toggle fits; any other list takes the menu.</summary>
    public static bool Fits(IReadOnlyList<FieldChoice> choices)
    {
        ArgumentNullException.ThrowIfNull(choices);
        return choices.Count == 2 && choices.Count(c => c.Label == YesLabel) == 1 && choices.Count(c => c.Label == NoLabel) == 1;
    }

    /// <summary>The value the Yes (true) or No (false) side writes.</summary>
    public static string Value(IReadOnlyList<FieldChoice> choices, bool yes)
    {
        if (!Fits(choices))
            throw new ArgumentException("The toggle needs one Yes and one No choice.", nameof(choices));
        return choices.First(c => c.Label == (yes ? YesLabel : NoLabel)).Value;
    }

    /// <summary>What the toggle shows: the architect's choice, else what is saved, else blank. A value held that is
    /// neither side (words Revit holds that aren't one of the choices) shows blank: never read as Yes or No.</summary>
    public static ToggleFace Face(IReadOnlyList<FieldChoice> choices, string? chosen, string? held)
    {
        var shown = YesNoAnswer.Selected(chosen, held);
        if (shown is null || !Fits(choices))
            return ToggleFace.Blank;
        return shown == Value(choices, true) ? ToggleFace.Yes : shown == Value(choices, false) ? ToggleFace.No : ToggleFace.Blank;
    }

    /// <summary>A click: on a blank toggle, the half clicked answers (<paramref name="rightHalf"/> true Yes, false No;
    /// null, a key with no side, changes nothing: never an answer the architect didn't pick); on an answered one, it
    /// flips. Flipping back to what Project Information holds forgets the unsaved choice rather than choosing it again.</summary>
    public static ToggleTap Click(IReadOnlyList<FieldChoice> choices, string? chosen, string? held, bool? rightHalf)
    {
        var face = Face(choices, chosen, held);
        bool? yes = face switch
        {
            ToggleFace.Yes => false,
            ToggleFace.No => true,
            _ => rightHalf,
        };
        return yes is { } y ? To(choices, chosen, held, Value(choices, y)) : ToggleTap.Keep;
    }

    /// <summary>A key that names its side (Y, N, or the arrows: right Yes, left No): that side, whatever is shown.</summary>
    public static ToggleTap Set(IReadOnlyList<FieldChoice> choices, string? chosen, string? held, bool yes) =>
        Face(choices, chosen, held) == (yes ? ToggleFace.Yes : ToggleFace.No) ? ToggleTap.Keep : To(choices, chosen, held, Value(choices, yes));

    private static ToggleTap To(IReadOnlyList<FieldChoice> choices, string? chosen, string? held, string value) =>
        value == held && chosen is not null ? new(YesNoTap.Forget, null)
        : value == YesNoAnswer.Selected(chosen, held) ? ToggleTap.Keep
        : new(YesNoTap.Choose, value);

    /// <summary>Whether "Clear answer" can do anything: only an answer chosen here and not saved. One saved in Project
    /// Information stays (Revit's writer can't empty a saved Yes / No: SetupDraft.EmptiedWords), said on the item.</summary>
    public static bool CanClear(string? chosen) => chosen is not null;

    /// <summary>"Clear answer"'s hover words.</summary>
    public static string ClearWords(string? chosen, string? held) =>
        chosen is not null
            ? held is null ? "Back to not answered: the rules that need it say needs review." : "Back to the answer saved in Project Information."
            : held is null ? "Not answered yet." : "Saved in Project Information: change it there to empty it.";

    /// <summary>The words beside the toggle: "Yes", "No", or "Not answered".</summary>
    public static string Words(ToggleFace face) => face switch
    {
        ToggleFace.Yes => YesLabel,
        ToggleFace.No => NoLabel,
        _ => NotAnswered,
    };

    /// <summary>What a screen reader hears and the hover says: the state, what is saved, and how to answer.</summary>
    public static string Help(IReadOnlyList<FieldChoice> choices, string? chosen, string? held)
    {
        var face = Face(choices, chosen, held);
        if (face == ToggleFace.Blank)
            return "Not answered: the rules that need it say needs review. Click the right half for Yes, the left half for No (or press Y or N).";
        var side = Words(face);
        if (chosen is null)
            return $"{side}, saved in Project Information. Click to change it.";
        return held is null || held == chosen
            ? $"{side}, saved when you save. Click to change it; right-click for {ClearAnswer}."
            : $"{side}, saved when you save (saved now: {Words(face == ToggleFace.Yes ? ToggleFace.No : ToggleFace.Yes)}). Right-click for {ClearAnswer}.";
    }
}

/// <summary>The "Choose… ▾" menu's rules: a single question with more than two answers (or answers other than Yes and
/// No). Blank says "Choose…"; every choice is listed, then "Clear answer", which takes the architect's unsaved answer
/// back (one saved in Project Information stays: Revit can't empty it from here). No "Not sure".</summary>
/// <summary>The half of a toggle a mouse click answers (review round 1 of GOD-29): taken only from a left button
/// released on the toggle while it is pressed (the release that makes WPF's click), and used by that one click. A click
/// with no such release (Space, Enter, a screen reader's or voice control's invoke) has no half, so on a blank toggle
/// it answers nothing, never a side read from wherever the pointer last was.</summary>
public sealed class ToggleRelease
{
    private bool? _right;

    /// <summary>A left button released over the toggle at <paramref name="x"/> of its <paramref name="width"/>; only a
    /// release while the toggle is pressed (the press began on it) gives a half.</summary>
    public void Released(double x, double width, bool pressed) => _right = pressed && width > 0 ? x >= width / 2 : null;

    /// <summary>The half the release gave, for the click it makes; any later click has none.</summary>
    public bool? Take()
    {
        var right = _right;
        _right = null;
        return right;
    }

    /// <summary>The release handled (its click made, or none): a half not taken is dropped.</summary>
    public void Clear() => _right = null;
}

public static class ChooseMenu
{
    /// <summary>The menu's words while nothing is chosen or held.</summary>
    public const string Blank = "Choose…";

    /// <summary>What a field holds, as the toggle and the menu compare it: the choice the check reads the mark as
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
    public static ToggleTap Pick(string? chosen, string? held, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value == held ? chosen is null ? ToggleTap.Keep : new(YesNoTap.Forget, null)
            : value == chosen ? ToggleTap.Keep : new(YesNoTap.Choose, value);
    }
}
