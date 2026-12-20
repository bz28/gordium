namespace Gordium.Revit.Reading;

/// <summary>What the panel draws for a verdict, a group or a count: its shape and word as well as its colour (colour
/// is never the only sign). Stale is its own: results the model changed after are never drawn as any verdict's
/// colour, least of all a pass's.</summary>
public enum PanelStatus { Fails, Review, Complies, MetAsStated, NotApplicable, Stale, NotChecked, Stopped }

/// <summary>One status glyph (16 by 16, WPF path markup): its outline, drawn in the status colour and filled with
/// <see cref="Fill"/> when it has one, and its mark inside, stroked in <see cref="MarkInk"/> (the status colour when
/// null).</summary>
/// <param name="Outline">The shape: a disc, a rounded square, an open or dashed circle.</param>
/// <param name="Mark">What is drawn in it: ✕, ?, ✎, ✓, a dash, a clock's hands.</param>
/// <param name="Fill">The colour token filling the outline, or null (drawn open).</param>
/// <param name="MarkInk">The colour token the mark is stroked in, or null for the status colour: a round icon's
/// glyph on its disc (<see cref="PanelTokens.StatusOn"/>).</param>
public sealed record Glyph(string Outline, string Mark, string? Fill, string? MarkInk = null);

/// <summary>
/// Each status's look (the pane redesign's Shared rules, Ben approved 2026-12-19: "colour, icon and word, always
/// together"): its colour token, its glyph and its word. Red ✕ does not comply, amber ? needs review, blue ✎ met as
/// stated (the architect's own call), green ✓ complies, grey – not applicable or not checked. Pure decisions, tested
/// in Gordium.Revit.Reading.Tests: every status a different glyph and a different word; green only for what the worker
/// said complies, and never once the results are stale.
/// </summary>
public static class StatusLook
{
    /// <summary>A tone's status: stale results are <see cref="PanelStatus.Stale"/> whatever their tone (never green);
    /// else red, amber, green or grey as the tone, which is green only for the worker's "complies"
    /// (<see cref="ResultRows.ToneOf"/>).</summary>
    public static PanelStatus Of(Tone tone, bool stale) => stale ? PanelStatus.Stale : tone switch
    {
        Tone.Fails => PanelStatus.Fails,
        Tone.Complies => PanelStatus.Complies,
        Tone.Met => PanelStatus.MetAsStated,
        Tone.Neutral => PanelStatus.NotApplicable,
        _ => PanelStatus.Review,
    };

    /// <summary>The status in words, said with its glyph (its tooltip and the name a screen reader reads).</summary>
    public static string Word(PanelStatus s) => s switch
    {
        PanelStatus.Fails => "Does not comply",
        PanelStatus.Review => "Needs review",
        PanelStatus.Complies => "Complies",
        PanelStatus.MetAsStated => PaneWords.MetAsStated,
        PanelStatus.NotApplicable => "Not applicable",
        PanelStatus.Stale => "Stale: these results may not hold for the model now",   // why: the banner (PaneWords.StaleTitle)
        PanelStatus.NotChecked => "Not checked by Gordium yet",
        PanelStatus.Stopped => "Stopped: nothing was checked",                      // an error is not a result (never the "?")
        _ => throw new ArgumentOutOfRangeException(nameof(s)),
    };

    /// <summary>A filled bar's colour token (a measured bar, a cause card's edge, a row's edge, a summary segment): the
    /// status's colour, and once out of date the stale bar grey, clearly apart from the pass slate (GOD-12 item 5:
    /// no hatching; the "◷ … last check:" words beside it say it is out of date).</summary>
    public static string Bar(PanelStatus s) => s == PanelStatus.Stale ? PanelTokens.StatusStaleBar : Colour(s);

    /// <summary>The status's colour token.</summary>
    public static string Colour(PanelStatus s) => s switch
    {
        PanelStatus.Fails => PanelTokens.StatusFail,
        PanelStatus.Review => PanelTokens.StatusReview,
        PanelStatus.Complies => PanelTokens.StatusPass,
        PanelStatus.MetAsStated => PanelTokens.StatusByHand,        // the architect's own call: architect review blue, never the pass green
        PanelStatus.NotApplicable => PanelTokens.StatusNa,
        PanelStatus.Stale => PanelTokens.StatusStale,
        PanelStatus.NotChecked => PanelTokens.StatusNa,
        PanelStatus.Stopped => PanelTokens.StatusNa,                // grey: a check that stopped says nothing passes or fails
        _ => throw new ArgumentOutOfRangeException(nameof(s)),
    };

    /// <summary>The ink a status's glyph is drawn in: its colour (since the one palette, a glyph is its hue itself).</summary>
    public static string Ink(PanelStatus s) => Colour(s);

    /// <summary>The background a count chip or a banner of this status sits on: its hue's pale tint, or bg.hover (stale).</summary>
    public static string ChipBackground(PanelStatus s) => s switch
    {
        PanelStatus.Fails => PanelTokens.StatusFailFill,
        PanelStatus.Review => PanelTokens.StatusReviewFill,
        PanelStatus.Complies => PanelTokens.StatusPassFill,
        PanelStatus.MetAsStated => PanelTokens.StatusByHandFill,
        PanelStatus.NotApplicable or PanelStatus.NotChecked or PanelStatus.Stopped => PanelTokens.StatusNaFill,
        PanelStatus.Stale => PanelTokens.BgHover,
        _ => throw new ArgumentOutOfRangeException(nameof(s)),
    };

    // the mockup's glyphs (ui_mockup/index.html, ICONS), in WPF's path markup (a circle as two arcs)
    private const string Circle = "M 1.6,8 A 6.4,6.4 0 1 1 14.4,8 A 6.4,6.4 0 1 1 1.6,8 Z";

    // not checked yet (UI polish change 45): a dashed circle, eight arcs of 6.4 around (8,8) with gaps between, and a
    // short dash: never filled, never green
    private const string DashedCircle =
        "M 14.4,8 A 6.4,6.4 0 0 1 13.91,10.45 M 12.53,12.53 A 6.4,6.4 0 0 1 10.45,13.91 M 8,14.4 A 6.4,6.4 0 0 1 5.55,13.91 " +
        "M 3.47,12.53 A 6.4,6.4 0 0 1 2.09,10.45 M 1.6,8 A 6.4,6.4 0 0 1 2.09,5.55 M 3.47,3.47 A 6.4,6.4 0 0 1 5.55,2.09 " +
        "M 8,1.6 A 6.4,6.4 0 0 1 10.45,2.09 M 12.53,3.47 A 6.4,6.4 0 0 1 13.91,5.55";

    /// <summary>The status's glyph (the redesign's Shared rules: red ✕, amber ?, blue ✎, green ✓, grey –): does not
    /// comply, needs review and complies a round icon, a disc in the status colour with its glyph on it in
    /// <see cref="PanelTokens.StatusOn"/> (white in light, dark in dark); met as stated a rounded square with ✎ (a call
    /// the architect made: never the disc of what Gordium measured); not applicable an open circle with a dash; stale an
    /// open circle with a clock's hands; not checked yet a dashed circle with a short dash: never filled, never green;
    /// stopped (a check that ended in an error: the redesign's "Errors and empty states") an open circle with a stop
    /// square, grey, never the "?" of needs review.
    /// Every one a different outline and mark.</summary>
    public static Glyph GlyphOf(PanelStatus s) => s switch
    {
        PanelStatus.Fails => new(Circle, "M 5.6,5.6 L 10.4,10.4 M 10.4,5.6 L 5.6,10.4", PanelTokens.StatusFail, PanelTokens.StatusOn),
        PanelStatus.Review => new(Circle, "M 6.3,6.4 A 1.75,1.75 0 1 1 9.3,7.6 C 8.7,8.1 8,8.4 8,9.4 M 8,11.2 V 11.3",
                                  PanelTokens.StatusReview, PanelTokens.StatusOn),
        PanelStatus.Complies => new(Circle, "M 5,8.2 L 7,10.2 L 11,5.8", PanelTokens.StatusPass, PanelTokens.StatusOn),
        PanelStatus.MetAsStated => new("M 4,2 H 12 Q 14,2 14,4 V 12 Q 14,14 12,14 H 4 Q 2,14 2,12 V 4 Q 2,2 4,2 Z",
                                       "M 5,11 L 5.6,9 L 9.6,5 L 11,6.4 L 7,10.4 Z", PanelTokens.StatusByHand, PanelTokens.StatusOn),
        PanelStatus.NotApplicable => new(Circle, "M 5,8 H 11", null),
        PanelStatus.Stale => new(Circle, "M 8,4.5 V 8 L 10.4,9.6", null),
        PanelStatus.NotChecked => new(DashedCircle, "M 6.2,8 H 9.8", null),
        PanelStatus.Stopped => new(Circle, "M 6,6 H 10 V 10 H 6 Z", null),
        _ => throw new ArgumentOutOfRangeException(nameof(s)),
    };

    /// <summary>Every status, in the panel's order (the most cautious first, stale last).</summary>
    public static IReadOnlyList<PanelStatus> All { get; } = Enum.GetValues<PanelStatus>();
}
