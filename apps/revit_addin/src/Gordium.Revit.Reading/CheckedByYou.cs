namespace Gordium.Revit.Reading;

/// <summary>A section's "Checked by you (N)" (GOD-12 item 2b): its lines ticked "Done, I checked it" gathered, folded, at
/// the section's end, in the tree and in "For you to check against the code's words".</summary>
/// <param name="Key">The group's key in the list (its section's key and <see cref="CheckedByYou.Suffix"/>): opened by it.</param>
/// <param name="Lines">How many it holds, counted as <paramref name="Noun"/> says: the results in the tree (a rule line of
/// three places ticked is 3, review round 2), the sections in the foot; always <paramref name="Holds"/>' count.</param>
/// <param name="Holds">What it holds: the results' ids (the tree) or the sections' keys (the foot), so the keyboard
/// follows a line ticked into it.</param>
/// <param name="Open">Opened: its lines listed under it.</param>
/// <param name="Depth">How deep it sits in the tree (its lines' depth).</param>
/// <param name="Stale">The results are out of date (drawn dimmed, as every by-hand mark then).</param>
/// <param name="Noun">What its lines are: "result" or "section".</param>
public sealed record CheckedByYouEntry(string Key, int Lines, IReadOnlySet<string> Holds, bool Open, int Depth, bool Stale, string Noun) : ListEntry;

/// <summary>
/// "Checked by you (N)" (GOD-12 item 2b, Ben 2026-12-15): what the architect ticked "Done, I checked it" leaves the
/// section's list for a folded group at its end, so what is left to check stands out. It is drawn in the by-hand blue
/// with a tick and "done by you", never green and never with the passes: a tick is the architect's own check, still
/// "Check by hand" (<see cref="HandChecks"/> rule 1). Only where the lines go changes: every verdict, count and filter
/// is as before.
/// </summary>
public static class CheckedByYou
{
    /// <summary>The end of a group's key: its section's key and this.</summary>
    public const string Suffix = "|byyou";

    /// <summary>The group's key in a section.</summary>
    public static string KeyOf(string sectionKey) => (sectionKey ?? throw new ArgumentNullException(nameof(sectionKey))) + Suffix;

    /// <summary>Its words: "Checked by you (3)".</summary>
    public static string Words(CheckedByYouEntry e) => $"Checked by you ({(e ?? throw new ArgumentNullException(nameof(e))).Lines})";

    /// <summary>Its tag beside the words, by its tick mark.</summary>
    public const string Done = "done by you";

    /// <summary>Its tick mark (in the by-hand blue: never the pass's green).</summary>
    public const string Mark = "✓";

    /// <summary>Its hover.</summary>
    public const string Tip = "Your own checks, gathered at the end of this section. Each is still to check by hand: a tick never makes a rule pass.";

    /// <summary>What a screen reader says: "Checked by you, 3 results, done by you (still to check by hand, never a pass), folded".</summary>
    public static string Spoken(CheckedByYouEntry e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return $"Checked by you, {e.Lines} {e.Noun}{(e.Lines == 1 ? "" : "s")}, {Done} (still to check by hand, never a pass)"
               + (e.Open ? ", open" : ", folded");
    }
}
