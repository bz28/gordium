using System.Globalization;

namespace Gordium.Revit.Reading;

/// <summary>Revit's own light or dark theme, which the results panel follows (UIThemeManager.CurrentTheme).</summary>
public enum PanelTheme { Light, Dark }

/// <summary>A colour as its red, green and blue bytes ("#1D2229").</summary>
public readonly record struct Rgb(byte R, byte G, byte B)
{
    /// <summary>A colour from "#RRGGBB".</summary>
    public static Rgb Parse(string hex)
    {
        ArgumentNullException.ThrowIfNull(hex);
        if (hex.Length != 7 || hex[0] != '#' || !int.TryParse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v))
            throw new FormatException($"not a #RRGGBB colour: \"{hex}\"");
        return new Rgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
    }

    public override string ToString() => $"#{R:X2}{G:X2}{B:X2}";

    /// <summary>The colour's relative luminance, WCAG 2.2's definition (sRGB, 0 for black to 1 for white).</summary>
    public double Luminance => 0.2126 * Linear(R) + 0.7152 * Linear(G) + 0.0722 * Linear(B);

    private static double Linear(byte c)
    {
        var s = c / 255.0;
        return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
    }
}

/// <summary>One type token (design pass section 2.5): its size in WPF device-independent pixels, weight, family,
/// and whether its figures line up (tabular numerals).</summary>
/// <param name="Name">"type.body".</param>
/// <param name="Size">The size, in device-independent pixels.</param>
/// <param name="SemiBold">SemiBold (600) when true, else Regular (400).</param>
/// <param name="Family">The font family (a WPF fallback list).</param>
/// <param name="Tabular">Whether numerals are tabular (figures aligned).</param>
public sealed record TypeToken(string Name, double Size, bool SemiBold, string Family, bool Tabular = false);

/// <summary>
/// The results panel's look as data (docs/revit/ui_design_pass.md section 2.5): the colour tokens of each theme,
/// the type tokens, and where each text and mark sits, so its contrast is tested here (WCAG 2.2: text at least
/// 4.5:1 on what it sits on, a status mark at least 3:1). The add-in builds one WPF ResourceDictionary per theme
/// from these tables and swaps it when Revit's theme changes; no colour is written anywhere else.
/// </summary>
public static class PanelTokens
{
    public const string BgPane = "bg.pane";
    public const string BgSurface = "bg.surface";
    public const string BgHover = "bg.hover";
    public const string BgSelected = "bg.selected";
    public const string Line = "line";
    public const string Text = "text";
    public const string TextMuted = "text.muted";
    public const string Accent = "accent";
    /// <summary>Text on an accent background (the mockup's <c>--accent-ink</c>).</summary>
    public const string AccentInk = "accent.ink";
    public const string StatusFail = "status.fail";
    public const string StatusFailFill = "status.fail.fill";
    public const string StatusReview = "status.review";
    public const string StatusReviewFill = "status.review.fill";
    public const string StatusPass = "status.pass";
    public const string StatusPassFill = "status.pass.fill";
    public const string StatusNa = "status.na";
    /// <summary>Stale: the muted text colour, never a status hue.</summary>
    public const string StatusStale = "status.stale";
    /// <summary>A bar filled once the results are out of date (a measured bar, a cause card's edge, a row's edge with no
    /// tree mark: <see cref="StatusLook.Bar"/>): a grey clearly apart from the pass slate (at least
    /// <see cref="StaleBarFromPass"/>; <see cref="StatusStale"/>, a text ink, is 1.06:1 from it and read as a pass once
    /// the hatching went, GOD-12 item 5 review round 1), at least <see cref="StaleMarkContrast"/> on the pane and a card.</summary>
    public const string StatusStaleBar = "status.stale.bar";

    /// <summary>The least contrast between <see cref="StatusStaleBar"/> and the pass slate, in both themes.</summary>
    public const double StaleBarFromPass = 1.5;
    /// <summary>A fact the architect marked (a confirmed mark, the checklist, met as stated): sand, never the pass slate.</summary>
    public const string Marked = "marked";
    public const string MarkedFill = "marked.fill";
    /// <summary>A status glyph's own ink (the ✓, ! and ? and their outlines): the Gordium colour itself where it holds
    /// 3:1 as a mark (the slate), else the nearest shade of it that does (the ochre, the sage); the status's text ink
    /// (<see cref="StatusFail"/>...) is darker still, for 4.5:1 as words.</summary>
    public const string StatusFailGlyph = "status.fail.glyph";
    public const string StatusReviewGlyph = "status.review.glyph";
    public const string StatusPassGlyph = "status.pass.glyph";
    /// <summary>The one tree's status colours (Ben's design of 2026-12-14, "one tree by code book"): Fail red, Needs you
    /// amber, Check by hand blue, Pass green (not checked stays <see cref="StatusNa"/>), each a mark (an edge, a filled
    /// button: <c>tree.*</c>) and its words' ink (<c>tree.*.ink</c>); a filled button's words <see cref="TreeOn"/>. The
    /// dark theme is the design's own hexes, its words a little lighter (to hold 4.5:1 on a hovered or selected row:
    /// colour review); the light theme the nearest shades holding 4.5:1 as words on every background and 3:1 as marks on
    /// the pane and a card.</summary>
    public const string TreeFail = "tree.fail";
    public const string TreeFailInk = "tree.fail.ink";
    public const string TreeNeeds = "tree.needs";
    public const string TreeNeedsInk = "tree.needs.ink";
    public const string TreeByHand = "tree.byhand";
    public const string TreeByHandInk = "tree.byhand.ink";
    public const string TreePass = "tree.pass";
    public const string TreePassInk = "tree.pass.ink";
    public const string TreeOn = "tree.on";
    /// <summary>The Fail, Needs you and Check by hand edges once the results are out of date (GOD-12 item 5): each
    /// hue mixed a quarter of the way to the pane, so the edge reads as "as it was" (PaneTree.StaleColour). Held to
    /// <see cref="StaleMarkContrast"/> on the pane and a card, not 3:1: the row's "◷ … last check:" words carry the
    /// meaning (an out-of-date edge is never the only signal). No pass edge is dimmed: a stale pass is the stale grey.</summary>
    public const string TreeFailStale = "tree.fail.stale";
    public const string TreeNeedsStale = "tree.needs.stale";
    public const string TreeByHandStale = "tree.byhand.stale";

    /// <summary>The least contrast an out-of-date edge (<see cref="StaleMarks"/>) keeps on the pane and a card.</summary>
    public const double StaleMarkContrast = 2.0;

    /// <summary>The out-of-date edges, each on what it sits on (the pane and a card).</summary>
    public static IReadOnlyList<(string Mark, IReadOnlyList<string> On)> StaleMarks { get; } =
        [(TreeFailStale, [BgPane, BgSurface]), (TreeNeedsStale, [BgPane, BgSurface]), (TreeByHandStale, [BgPane, BgSurface]),
         (StatusStaleBar, [BgPane, BgSurface])];

    /// <summary>The Gordium colours themselves, for the logo only (never a status, a word or a line).</summary>
    public const string BrandSlate = "brand.slate";
    public const string BrandSand = "brand.sand";
    public const string BrandOchre = "brand.ochre";

    // The Gordium colours (Ben's GOD-5 and GOD-6, 2026-12-01: the logo's, as in the decks and artifacts): cream
    // #E0D4B8 the background, slate blue #5D767C the main colour, sage #858B74, sand #B8A47D, ochre #A5875A. The cream
    // is the pane, the cards a lighter cream, sand the lines; does not comply is ochre, needs review sage, complies
    // slate, met as stated sand. Words need 4.5:1 on what they sit on and a mark 3:1 (TextOn, MarksOn): the slate holds
    // 3:1 on the cream, so the complies glyph is the slate itself; the ochre and the sage don't, so their glyphs are the
    // nearest shades that do (status.*.glyph), and every word is a deeper shade of its colour (the text a deep slate).
    // Revit's dark theme keeps the same colours, light on a deep slate.
    private static readonly Dictionary<string, Rgb> LightColours = Table(
        (BgPane, "#E0D4B8"), (BgSurface, "#FCF9F2"), (BgHover, "#F0E8D6"), (BgSelected, "#D8E1E2"), (Line, "#B8A47D"),
        (Text, "#2C3D41"), (TextMuted, "#465659"), (Accent, "#3B5A62"), (AccentInk, "#FFFFFF"),
        (StatusFail, "#6F5122"), (StatusFailFill, "#F3E9D6"), (StatusReview, "#4E5440"), (StatusReviewFill, "#E9ECDF"),
        (StatusPass, "#35545B"), (StatusPassFill, "#E1EAEC"), (StatusNa, "#4F5A5C"), (StatusStale, "#465659"), (StatusStaleBar, "#857F72"),
        (Marked, "#5B4E32"), (MarkedFill, "#E6E2D6"),
        (StatusFailGlyph, "#8C7046"), (StatusReviewGlyph, "#737962"), (StatusPassGlyph, "#5D767C"),
        (BrandSlate, "#5D767C"), (BrandSand, "#B8A47D"), (BrandOchre, "#A5875A"),
        (TreeFail, "#CF222E"), (TreeFailInk, "#A40E26"), (TreeNeeds, "#9A6700"), (TreeNeedsInk, "#7D4E00"),
        (TreeByHand, "#0969DA"), (TreeByHandInk, "#0550AE"), (TreePass, "#1A7F37"), (TreePassInk, "#116329"), (TreeOn, "#FFFFFF"),
        (TreeFailStale, "#D34E50"), (TreeNeedsStale, "#AC822E"), (TreeByHandStale, "#3F84D2"));

    private static readonly Dictionary<string, Rgb> DarkColours = Table(
        (BgPane, "#232D30"), (BgSurface, "#2D3A3D"), (BgHover, "#36464A"), (BgSelected, "#3A5157"), (Line, "#6B5F47"),
        (Text, "#F1EADB"), (TextMuted, "#CCC4B2"), (Accent, "#A9CCD4"), (AccentInk, "#10191B"),
        (StatusFail, "#E3C08A"), (StatusFailFill, "#4A3D28"), (StatusReview, "#C6CCAF"), (StatusReviewFill, "#3B4033"),
        (StatusPass, "#A6C7CE"), (StatusPassFill, "#2A4046"), (StatusNa, "#D2CBBB"), (StatusStale, "#CCC4B2"), (StatusStaleBar, "#7F7A6F"),
        (Marked, "#E0CFA6"), (MarkedFill, "#463D2B"),
        (StatusFailGlyph, "#D9B27A"), (StatusReviewGlyph, "#B9C09F"), (StatusPassGlyph, "#9CBEC5"),
        (BrandSlate, "#9CBEC5"), (BrandSand, "#B8A47D"), (BrandOchre, "#D9B27A"),
        (TreeFail, "#E5534B"), (TreeFailInk, "#FFA8A2"), (TreeNeeds, "#D29922"), (TreeNeedsInk, "#E5B950"),
        (TreeByHand, "#4C9AFF"), (TreeByHandInk, "#8DC3FF"), (TreePass, "#3FB950"), (TreePassInk, "#62D66F"), (TreeOn, "#10191B"),
        (TreeFailStale, "#B44A44"), (TreeNeedsStale, "#A67E26"), (TreeByHandStale, "#427FCB"));

    private static Dictionary<string, Rgb> Table(params (string Name, string Hex)[] rows) =>
        rows.ToDictionary(r => r.Name, r => Rgb.Parse(r.Hex), StringComparer.Ordinal);

    /// <summary>Every colour token's name, in the order of section 2.5.</summary>
    public static IReadOnlyList<string> Names { get; } = [.. LightColours.Keys];

    /// <summary>A theme's colour tokens, by name.</summary>
    public static IReadOnlyDictionary<string, Rgb> Colours(PanelTheme theme) => theme switch
    {
        PanelTheme.Light => LightColours,
        PanelTheme.Dark => DarkColours,
        _ => throw new ArgumentOutOfRangeException(nameof(theme)),
    };

    /// <summary>The contrast ratio of two colours, WCAG 2.2's (1 to 21).</summary>
    public static double Contrast(Rgb a, Rgb b)
    {
        var (hi, lo) = a.Luminance >= b.Luminance ? (a.Luminance, b.Luminance) : (b.Luminance, a.Luminance);
        return (hi + 0.05) / (lo + 0.05);
    }

    private static readonly string[] Backgrounds = [BgPane, BgSurface, BgHover, BgSelected];
    private static readonly string[] Fills = [StatusFailFill, StatusReviewFill, StatusPassFill, MarkedFill];

    /// <summary>What the one tree's marks (edges) are held to 3:1 on: the pane and a card (declared before the tables
    /// that name it).</summary>
    private static readonly string[] TreeGrounds = [BgPane, BgSurface];

    /// <summary>Every text colour and each background the panel puts it on (WCAG 1.4.3: at least 4.5:1): text and
    /// muted text on the pane, a card, a hovered or selected row and every fill (a count chip, a banner); a link
    /// (accent) on the pane and a row in any state; a primary button's text on the accent; each status ink and the
    /// marked blue on the pane, a card, a hovered or selected row and its own fill (a group's heading, a chip); stale's
    /// grey on the stale banner (the review fill) too.</summary>
    public static IReadOnlyList<(string Text, IReadOnlyList<string> On)> TextOn { get; } =
    [
        (Text, [.. Backgrounds, .. Fills]),
        (TextMuted, [.. Backgrounds, .. Fills]),
        (Accent, Backgrounds),
        (AccentInk, [Accent]),
        (StatusFail, [.. Backgrounds, StatusFailFill]),
        (StatusReview, [.. Backgrounds, StatusReviewFill]),
        (StatusPass, [.. Backgrounds, StatusPassFill]),
        (StatusNa, Backgrounds),
        (StatusStale, [.. Backgrounds, StatusReviewFill]),
        (Marked, [.. Backgrounds, MarkedFill]),
        (TreeFailInk, Backgrounds), (TreeNeedsInk, Backgrounds), (TreeByHandInk, Backgrounds), (TreePassInk, Backgrounds),
        (TreeOn, [TreeFail, TreeNeeds, TreeByHand, TreePass]),
    ];


    /// <summary>Every status colour and each background its glyph or bar sits on (WCAG 1.4.11: at least 3:1; each
    /// also passes 4.5:1 as text, <see cref="TextOn"/>), the selected row's accent outline, and each glyph's own ink on
    /// what it sits on and its fill.</summary>
    public static IReadOnlyList<(string Mark, IReadOnlyList<string> On)> MarksOn { get; } =
    [
        (StatusFail, [.. Backgrounds, StatusFailFill]),
        (StatusReview, [.. Backgrounds, StatusReviewFill]),
        (StatusPass, [.. Backgrounds, StatusPassFill]),
        (StatusNa, Backgrounds),
        (StatusStale, [.. Backgrounds, StatusReviewFill]),
        (Marked, [.. Backgrounds, MarkedFill]),
        (Accent, [BgSelected]),
        (StatusFailGlyph, [.. Backgrounds, StatusFailFill]),
        (StatusReviewGlyph, [.. Backgrounds, StatusReviewFill]),
        (StatusPassGlyph, [.. Backgrounds, StatusPassFill]),
        (TreeFail, TreeGrounds), (TreeNeeds, TreeGrounds), (TreeByHand, TreeGrounds), (TreePass, TreeGrounds),
    ];

    /// <summary>The type tokens of section 2.5 (Segoe UI, Revit's own; the law's words in a serif, so they read as the
    /// law's), on the UI polish's scale of four sizes (change 43): 15 semibold title (<c>type.state</c>), 12.5
    /// semibold heading (<c>type.title</c>), 12 body (the law's words and figures too), 11 caption, and the overline
    /// at 10.5 in capitals. <c>type.overline</c>'s +4% tracking is not drawn: WPF's TextBlock has no letter spacing.</summary>
    public static IReadOnlyList<TypeToken> Type { get; } =
    [
        new("type.state", 15, true, Sans),
        new("type.title", 12.5, true, Sans),
        new("type.body", 12, false, Sans),
        new("type.caption", 11, false, Sans),
        new("type.overline", 10.5, true, Sans),
        new("type.quote", 12, false, "Georgia, Cambria, Times New Roman"),
        new("type.figure", 12, true, Sans, Tabular: true),
    ];

    private const string Sans = "Segoe UI";

    /// <summary>A type token by name.</summary>
    public static TypeToken TypeOf(string name) =>
        Type.FirstOrDefault(t => t.Name == name) ?? throw new ArgumentOutOfRangeException(nameof(name), name, "no such type token");
}
