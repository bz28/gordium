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

/// <summary>One status of the one palette (the pane redesign's "Shared rules", Ben approved 2026-12-19): colour, icon
/// and word always together.</summary>
public enum Hue
{
    /// <summary>Red ✕: a rule Gordium measured and found not to comply.</summary>
    Fail,
    /// <summary>Amber ?: waits on the architect (an answer, a fix in the model, a measure).</summary>
    NeedsInput,
    /// <summary>Blue ✎: the code leaves the call to the architect; a tick never makes it pass.</summary>
    ArchitectReview,
    /// <summary>Green ✓: a rule Gordium measured and found compliant, and nothing else.</summary>
    Pass,
    /// <summary>Grey –: not checked (not applicable, not in Gordium yet).</summary>
    NotChecked,
}

/// <summary>A status's two colours: its ink (its words, its marks, a round icon's disc) and its pale tint (a chip, a
/// banner, a card behind it).</summary>
public readonly record struct StatusHue(Rgb Ink, Rgb Tint);

/// <summary>
/// The pane's look as data: one status palette of five hues per theme (<see cref="Palette"/>), the ground, and the
/// type, spacing and focus tokens (the pane redesign's "Shared rules" and Decision 7, Ben approved 2026-12-19), so each
/// contrast is tested here (WCAG 2.2: text at least 4.5:1 on what it sits on, a mark or a focus ring at least 3:1).
/// Every status token the pane names (status.*, tree.*: the older names kept so no call site changes) is one of the
/// five hues, taken from <see cref="Palette"/>; no status colour is written anywhere else. The add-in builds one WPF
/// ResourceDictionary per theme from these tables and swaps it when Revit's theme changes.
/// </summary>
public static class PanelTokens
{
    public const string BgPane = "bg.pane";
    public const string BgSurface = "bg.surface";
    public const string BgHover = "bg.hover";
    public const string BgSelected = "bg.selected";
    /// <summary>The pane's header band: the brand's sand (Decision 7: sand stays in the header and the buttons).</summary>
    public const string BgHeader = "bg.header";
    /// <summary>A plain button's face, the brand's sand, and its face under the pointer.</summary>
    public const string BgButton = "bg.button";
    public const string BgButtonHover = "bg.button.hover";
    public const string Line = "line";
    public const string Text = "text";
    public const string TextMuted = "text.muted";
    public const string Accent = "accent";
    /// <summary>Text on an accent background (the mockup's <c>--accent-ink</c>).</summary>
    public const string AccentInk = "accent.ink";
    /// <summary>The 2 px ring round the control the keyboard is on (every control's FocusVisualStyle, PanelStyles.xaml):
    /// the accent, held to 3:1 on every ground it can sit on (WCAG 2.4.13).</summary>
    public const string Focus = "focus";
    /// <summary>Fail red (<see cref="Hue.Fail"/>) and its tint.</summary>
    public const string StatusFail = "status.fail";
    public const string StatusFailFill = "status.fail.fill";
    /// <summary>Needs input amber (<see cref="Hue.NeedsInput"/>): what waits on the architect, and its tint. Its name is
    /// the older "review" (needs review), kept so no call site changes; the architect's own review is
    /// <see cref="StatusByHand"/>.</summary>
    public const string StatusReview = "status.review";
    public const string StatusReviewFill = "status.review.fill";
    /// <summary>Architect review blue (<see cref="Hue.ArchitectReview"/>) and its tint: met as stated, check by hand.</summary>
    public const string StatusByHand = "status.byhand";
    public const string StatusByHandFill = "status.byhand.fill";
    /// <summary>Pass green (<see cref="Hue.Pass"/>), a measured pass only, and its tint.</summary>
    public const string StatusPass = "status.pass";
    public const string StatusPassFill = "status.pass.fill";
    /// <summary>Not checked grey (<see cref="Hue.NotChecked"/>) and its tint.</summary>
    public const string StatusNa = "status.na";
    public const string StatusNaFill = "status.na.fill";
    /// <summary>A round icon's glyph on its disc (✕ on the red, ? on the amber...): white in light, a dark ink in dark
    /// (white on the lifted amber is only 1.9:1).</summary>
    public const string StatusOn = "status.on";
    /// <summary>Stale: the muted text colour, never a status hue.</summary>
    public const string StatusStale = "status.stale";
    /// <summary>A bar filled once the results are out of date (a measured bar, a cause card's edge, a row's edge with no
    /// tree mark: <see cref="StatusLook.Bar"/>): a grey clearly apart from the pass green (at least
    /// <see cref="StaleBarFromPass"/>), at least <see cref="StaleMarkContrast"/> on the pane and a card.</summary>
    public const string StatusStaleBar = "status.stale.bar";

    /// <summary>The least contrast between <see cref="StatusStaleBar"/> and the pass green, in both themes.</summary>
    public const double StaleBarFromPass = 1.5;
    /// <summary>A fact the architect marked (a confirmed mark, the checklist's tick box): the brand's sand, never a status.</summary>
    public const string Marked = "marked";
    public const string MarkedFill = "marked.fill";
    /// <summary>A status glyph's ink: since the one palette, its hue itself (older names, kept for their call sites).</summary>
    public const string StatusFailGlyph = "status.fail.glyph";
    public const string StatusReviewGlyph = "status.review.glyph";
    public const string StatusPassGlyph = "status.pass.glyph";
    /// <summary>The one tree's status colours (Ben's design of 2026-12-14): Fail, Needs you, Architect review, Pass, each a
    /// mark (an edge, a filled button: <c>tree.*</c>) and its words' ink (<c>tree.*.ink</c>), a filled button's words
    /// <see cref="TreeOn"/>. Since the one palette each is its hue's ink (<see cref="Palette"/>): older names, kept for
    /// their call sites.</summary>
    public const string TreeFail = "tree.fail";
    public const string TreeFailInk = "tree.fail.ink";
    public const string TreeNeeds = "tree.needs";
    public const string TreeNeedsInk = "tree.needs.ink";
    public const string TreeByHand = "tree.byhand";
    public const string TreeByHandInk = "tree.byhand.ink";
    public const string TreePass = "tree.pass";
    public const string TreePassInk = "tree.pass.ink";
    public const string TreeOn = "tree.on";
    /// <summary>The Fail, Needs you and Architect review edges once the results are out of date (GOD-12 item 5): each
    /// hue mixed a quarter of the way to the pane (<see cref="StaleMix"/>), so the edge reads as "as it was". Held to
    /// <see cref="StaleMarkContrast"/> on the pane and a card, not 3:1: the row's "◷ … last check:" words carry the
    /// meaning (an out-of-date edge is never the only signal). No pass edge is dimmed: a stale pass is the stale grey.</summary>
    public const string TreeFailStale = "tree.fail.stale";
    public const string TreeNeedsStale = "tree.needs.stale";
    public const string TreeByHandStale = "tree.byhand.stale";

    /// <summary>How far an out-of-date edge is mixed toward the pane: a quarter.</summary>
    public const double StaleMix = 0.25;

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

    // The one status palette: the redesign's own hexes (Shared rules, "Status: colour, icon and word, always together";
    // Dark theme: "the five statuses lift for dark"). Light: each ink 5.4 to 5.9:1 on a white card; dark: 5.9 to 7.6:1
    // on the dark card. Tints: the mock-ups' own (--ff, --nf, --af, --pf, --xf).
    private static readonly IReadOnlyDictionary<Hue, StatusHue> LightPalette = new Dictionary<Hue, StatusHue>
    {
        [Hue.Fail] = new(Rgb.Parse("#C0362C"), Rgb.Parse("#FDECEA")),
        [Hue.NeedsInput] = new(Rgb.Parse("#9A5B00"), Rgb.Parse("#FFF3DF")),
        [Hue.ArchitectReview] = new(Rgb.Parse("#2D5BD3"), Rgb.Parse("#EAF0FE")),
        [Hue.Pass] = new(Rgb.Parse("#187A35"), Rgb.Parse("#E7F4EA")),
        [Hue.NotChecked] = new(Rgb.Parse("#646C6F"), Rgb.Parse("#EEEEEC")),
    };

    private static readonly IReadOnlyDictionary<Hue, StatusHue> DarkPalette = new Dictionary<Hue, StatusHue>
    {
        [Hue.Fail] = new(Rgb.Parse("#FF8A80"), Rgb.Parse("#3D2221")),
        [Hue.NeedsInput] = new(Rgb.Parse("#F0B45A"), Rgb.Parse("#3A2F1C")),
        [Hue.ArchitectReview] = new(Rgb.Parse("#8FB0FF"), Rgb.Parse("#22304F")),
        [Hue.Pass] = new(Rgb.Parse("#6FD88A"), Rgb.Parse("#1F3626")),
        [Hue.NotChecked] = new(Rgb.Parse("#A9B0B2"), Rgb.Parse("#2E3537")),
    };

    /// <summary>The one status palette of a theme: each of the five statuses' ink and tint.</summary>
    public static IReadOnlyDictionary<Hue, StatusHue> Palette(PanelTheme theme) => theme switch
    {
        PanelTheme.Light => LightPalette,
        PanelTheme.Dark => DarkPalette,
        _ => throw new ArgumentOutOfRangeException(nameof(theme)),
    };

    /// <summary>Every token naming a hue's ink (words, marks, a disc), its tint, and its out-of-date edge (if it has one).</summary>
    public static IReadOnlyList<(Hue Hue, IReadOnlyList<string> Ink, string Tint, string? Stale)> HueTokens { get; } =
    [
        (Hue.Fail, [StatusFail, StatusFailGlyph, TreeFail, TreeFailInk], StatusFailFill, TreeFailStale),
        (Hue.NeedsInput, [StatusReview, StatusReviewGlyph, TreeNeeds, TreeNeedsInk], StatusReviewFill, TreeNeedsStale),
        (Hue.ArchitectReview, [StatusByHand, TreeByHand, TreeByHandInk], StatusByHandFill, TreeByHandStale),
        (Hue.Pass, [StatusPass, StatusPassGlyph, TreePass, TreePassInk], StatusPassFill, null),
        (Hue.NotChecked, [StatusNa], StatusNaFill, null),
    ];

    // The ground (Decision 7): a pale warm pane with white cards, so every status ink holds 4.5:1 (on the old sand
    // ground every one was about 3.7:1); the sand stays as the brand, in the header band and on plain buttons. Text,
    // muted text, accent and line are the mock-ups' (--p-ink, --p-mut, --p-acc, --p-line); hover and selected are the
    // palest shades that keep every status ink at 4.5:1. Marked is the brand's sand as an ink; the logo's colours are
    // the Gordium ones (Ben's GOD-5 and GOD-6, 2026-12-01).
    private static readonly Dictionary<string, Rgb> LightGround = Table(
        (BgPane, "#F7F4EE"), (BgSurface, "#FFFFFF"), (BgHover, "#F4F0E8"), (BgSelected, "#EEF2F2"),
        (BgHeader, "#E8DFCB"), (BgButton, "#EFE7D6"), (BgButtonHover, "#E8DFCB"), (Line, "#DDD5C5"),
        (Text, "#1E2A2D"), (TextMuted, "#566265"), (Accent, "#2F5560"), (AccentInk, "#FFFFFF"), (Focus, "#2F5560"),
        (StatusOn, "#FFFFFF"), (TreeOn, "#FFFFFF"), (StatusStale, "#566265"), (StatusStaleBar, "#858A8B"),
        (Marked, "#5B4E32"), (MarkedFill, "#EFEAE0"),
        (BrandSlate, "#5D767C"), (BrandSand, "#B8A47D"), (BrandOchre, "#A5875A"));

    private static readonly Dictionary<string, Rgb> DarkGround = Table(
        (BgPane, "#1F2628"), (BgSurface, "#283033"), (BgHover, "#303A3D"), (BgSelected, "#34403F"),
        (BgHeader, "#33302A"), (BgButton, "#3A3528"), (BgButtonHover, "#474032"), (Line, "#3D4A4D"),
        (Text, "#EEE8DA"), (TextMuted, "#B9B3A5"), (Accent, "#9CC3CC"), (AccentInk, "#10191B"), (Focus, "#9CC3CC"),
        (StatusOn, "#10191B"), (TreeOn, "#10191B"), (StatusStale, "#B9B3A5"), (StatusStaleBar, "#858A8B"),
        (Marked, "#E0CFA6"), (MarkedFill, "#3A3426"),
        (BrandSlate, "#9CBEC5"), (BrandSand, "#B8A47D"), (BrandOchre, "#D9B27A"));

    private static readonly Dictionary<string, Rgb> LightColours = Build(LightGround, LightPalette);
    private static readonly Dictionary<string, Rgb> DarkColours = Build(DarkGround, DarkPalette);

    /// <summary>A theme's every colour token: its ground, then each hue's tokens from the palette.</summary>
    private static Dictionary<string, Rgb> Build(Dictionary<string, Rgb> ground, IReadOnlyDictionary<Hue, StatusHue> palette)
    {
        var all = new Dictionary<string, Rgb>(ground, StringComparer.Ordinal);
        foreach (var (hue, inks, tint, stale) in HueTokens)
        {
            var h = palette[hue];
            foreach (var ink in inks)
                all.Add(ink, h.Ink);
            all.Add(tint, h.Tint);
            if (stale is not null)
                all.Add(stale, Mix(h.Ink, ground[BgPane], StaleMix));
        }
        return all;
    }

    /// <summary><paramref name="a"/> mixed <paramref name="t"/> of the way to <paramref name="b"/>, each byte rounded.</summary>
    public static Rgb Mix(Rgb a, Rgb b, double t)
    {
        byte M(byte x, byte y) => (byte)Math.Round(x * (1 - t) + y * t, MidpointRounding.AwayFromZero);
        return new Rgb(M(a.R, b.R), M(a.G, b.G), M(a.B, b.B));
    }

    private static Dictionary<string, Rgb> Table(params (string Name, string Hex)[] rows) =>
        rows.ToDictionary(r => r.Name, r => Rgb.Parse(r.Hex), StringComparer.Ordinal);

    /// <summary>Every colour token's name.</summary>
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
    private static readonly string[] Fills = [StatusFailFill, StatusReviewFill, StatusByHandFill, StatusPassFill, StatusNaFill, MarkedFill];
    /// <summary>The sand the brand keeps (Decision 7): the header band and a plain button, at rest and under the pointer.</summary>
    private static readonly string[] Sand = [BgHeader, BgButton, BgButtonHover];

    /// <summary>What the one tree's marks (edges) are held to 3:1 on: the pane and a card (declared before the tables
    /// that name it).</summary>
    private static readonly string[] TreeGrounds = [BgPane, BgSurface];

    /// <summary>The grounds a status's words and marks sit on: the pane, a card, a hovered or selected row, and the
    /// status's own tint (a chip, a banner, a group's heading).</summary>
    public static IReadOnlyList<string> StatusGrounds(Hue hue) => [.. Backgrounds, HueTokens.Single(h => h.Hue == hue).Tint];

    /// <summary>Every text colour and each background the panel puts it on (WCAG 1.4.3: at least 4.5:1): text and
    /// muted text on the pane, a card, a hovered or selected row, every tint and the sand; a link (accent) on the pane,
    /// a row in any state and the sand; a primary button's text on the accent; each status ink on its grounds
    /// (<see cref="StatusGrounds"/>); a round icon's glyph on every disc; stale's grey on the stale banner (the needs
    /// input tint) too.</summary>
    public static IReadOnlyList<(string Text, IReadOnlyList<string> On)> TextOn { get; } =
    [
        (Text, [.. Backgrounds, .. Fills, .. Sand]),
        (TextMuted, [.. Backgrounds, .. Fills, .. Sand]),
        (Accent, [.. Backgrounds, .. Sand]),
        (AccentInk, [Accent]),
        .. HueTokens.SelectMany(h => h.Ink.Select(ink => (ink, StatusGrounds(h.Hue)))),
        (StatusStale, [.. Backgrounds, StatusReviewFill]),
        (Marked, [.. Backgrounds, MarkedFill]),
        (StatusOn, [StatusFail, StatusReview, StatusByHand, StatusPass, StatusNa]),
        (TreeOn, [TreeFail, TreeNeeds, TreeByHand, TreePass]),
    ];


    /// <summary>Every status colour and each background its glyph or bar sits on (WCAG 1.4.11: at least 3:1; each
    /// also passes 4.5:1 as text, <see cref="TextOn"/>), the selected row's accent outline, and the focus ring on every
    /// ground a control can sit on.</summary>
    public static IReadOnlyList<(string Mark, IReadOnlyList<string> On)> MarksOn { get; } =
    [
        .. HueTokens.SelectMany(h => h.Ink.Select(ink => (ink, StatusGrounds(h.Hue)))),
        (StatusStale, [.. Backgrounds, StatusReviewFill]),
        (Marked, [.. Backgrounds, MarkedFill]),
        (Accent, [BgSelected]),
        (Focus, [.. Backgrounds, .. Fills, .. Sand]),
        (TreeFail, TreeGrounds), (TreeNeeds, TreeGrounds), (TreeByHand, TreeGrounds), (TreePass, TreeGrounds),
    ];

    /// <summary>The type scale (Shared rules: "four sizes: verdict 18, titles 13 (15 for a step's question), body 12,
    /// captions 11"): <c>type.verdict</c> 18 semibold, <c>type.question</c> 15 semibold, <c>type.title</c> 13 semibold,
    /// <c>type.body</c> 12 (the law's words and figures too), <c>type.caption</c> 11 and the overline at 11 semibold.
    /// Segoe UI, Revit's own; the law's words in Georgia, so they read as the law's. Every Segoe UI token has tabular
    /// figures, so a count never shifts as it changes (Shared rules: "counts in tabular figures").</summary>
    public static IReadOnlyList<TypeToken> Type { get; } =
    [
        new("type.verdict", 18, true, Sans, Tabular: true),
        new("type.question", 15, true, Sans, Tabular: true),
        new("type.title", 13, true, Sans, Tabular: true),
        new("type.body", 12, false, Sans, Tabular: true),
        new("type.caption", 11, false, Sans, Tabular: true),
        new("type.overline", 11, true, Sans, Tabular: true),
        new("type.quote", 12, false, "Georgia, Cambria, Times New Roman"),
        new("type.figure", 12, true, Sans, Tabular: true),
    ];

    /// <summary>The spacing scale (Shared rules: "4 px steps (4, 8, 12, 16)"): every padding and margin of the shared
    /// control styles (PanelStyles.xaml) is a multiple of <see cref="SpaceStep"/>.</summary>
    public const double SpaceStep = 4;

    /// <summary>The scale's named steps, smallest first.</summary>
    public static IReadOnlyList<double> Space { get; } = [4, 8, 12, 16];

    /// <summary>The focus ring's width (Shared rules: "a 2 px focus ring on every control").</summary>
    public const double FocusRing = 2;

    private const string Sans = "Segoe UI";

    /// <summary>A type token by name.</summary>
    public static TypeToken TypeOf(string name) =>
        Type.FirstOrDefault(t => t.Name == name) ?? throw new ArgumentOutOfRangeException(nameof(name), name, "no such type token");
}
