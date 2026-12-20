using Xunit;
using Xunit.Abstractions;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The results panel's look (PanelTokens, StatusLook; design pass section 2.5): every text readable on every
/// background it sits on in both of Revit's themes (WCAG 2.2: 4.5:1), every status mark at least 3:1, and every
/// status told apart by its shape and its word, never by colour alone; green only for what complies, never stale.</summary>
public sealed class PanelThemeTests(ITestOutputHelper output)
{
    public static TheoryData<PanelTheme> Themes => new() { PanelTheme.Light, PanelTheme.Dark };

    [Fact]
    public void Contrast_is_wcag_s_own()
    {
        // WCAG's anchors: black on white is 21:1, a colour on itself 1:1; #767676 on white is the 4.5:1 grey
        Assert.Equal(21.0, PanelTokens.Contrast(Rgb.Parse("#000000"), Rgb.Parse("#FFFFFF")), 6);
        Assert.Equal(1.0, PanelTokens.Contrast(Rgb.Parse("#5B6470"), Rgb.Parse("#5B6470")), 6);
        Assert.Equal(4.54, PanelTokens.Contrast(Rgb.Parse("#767676"), Rgb.Parse("#FFFFFF")), 2);
        Assert.Equal(PanelTokens.Contrast(Rgb.Parse("#0B65CF"), Rgb.Parse("#DCE9FA")),
                     PanelTokens.Contrast(Rgb.Parse("#DCE9FA"), Rgb.Parse("#0B65CF")), 12);
    }

    [Fact]
    public void Both_themes_define_every_token_and_parse_back()
    {
        foreach (var theme in new[] { PanelTheme.Light, PanelTheme.Dark })
        {
            var c = PanelTokens.Colours(theme);
            Assert.Equal(PanelTokens.Names.OrderBy(n => n, StringComparer.Ordinal), c.Keys.OrderBy(n => n, StringComparer.Ordinal));
            foreach (var (name, rgb) in c)
                Assert.Equal(rgb, Rgb.Parse(rgb.ToString()));
        }
        // section 2.5's tokens all there
        foreach (var name in new[] { "bg.pane", "bg.surface", "bg.hover", "bg.selected", "bg.header", "bg.button", "bg.button.hover",
                                     "line", "text", "text.muted", "accent", "focus", "status.on",
                                     "status.fail", "status.review", "status.byhand", "status.pass", "status.na", "status.stale",
                                     "status.fail.fill", "status.review.fill", "status.byhand.fill", "status.pass.fill", "status.na.fill" })
            Assert.Contains(name, PanelTokens.Names);
        Assert.Throws<FormatException>(() => Rgb.Parse("1D2229"));
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void Every_text_is_at_least_4_5_to_1_on_every_background_it_sits_on(PanelTheme theme)
    {
        var c = PanelTokens.Colours(theme);
        var failed = new List<string>();
        foreach (var (text, on) in PanelTokens.TextOn)
            foreach (var bg in on)
            {
                var ratio = PanelTokens.Contrast(c[text], c[bg]);
                output.WriteLine($"{theme} {text} {c[text]} on {bg} {c[bg]}: {ratio:0.00}:1");
                if (ratio < 4.5)
                    failed.Add($"{text} on {bg} {ratio:0.00}");
            }
        Assert.Empty(failed);
        // text.muted is tested, on every background
        Assert.Contains(PanelTokens.TextOn, p => p.Text == PanelTokens.TextMuted && p.On.Contains(PanelTokens.BgSelected));
    }

    /// <summary>GOD-12 item 5, review round 1: with the hatching gone, a bar filled once out of date (a measured bar, a
    /// cause card's edge, a row's edge with no tree mark, a summary segment) is the stale bar grey, at least 1.5:1 from
    /// the pass slate in both themes (the stale text ink was 1.06:1 light, 1.04:1 dark: it read as a pass), and every
    /// such bar takes it through StatusLook.Bar, none the stale text ink.</summary>
    [Theory]
    [MemberData(nameof(Themes))]
    public void A_stale_bar_is_clearly_apart_from_the_pass_colour(PanelTheme theme)
    {
        var c = PanelTokens.Colours(theme);
        var ratio = PanelTokens.Contrast(c[PanelTokens.StatusStaleBar], c[PanelTokens.StatusPass]);
        output.WriteLine($"{theme} stale bar {c[PanelTokens.StatusStaleBar]} vs pass {c[PanelTokens.StatusPass]}: {ratio:0.00}:1");
        Assert.True(ratio >= PanelTokens.StaleBarFromPass, $"{ratio:0.00}:1");
        Assert.Equal(PanelTokens.StatusStaleBar, StatusLook.Bar(PanelStatus.Stale));
        Assert.Equal(PanelTokens.StatusPass, StatusLook.Bar(PanelStatus.Complies));
        Assert.Equal(PanelTokens.StatusStaleBar, PaneTree.StaleColour(RowStatus.Pass));      // a tree edge too (review round 2)
        var addin = Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin");
        foreach (var file in Directory.GetFiles(addin, "*.cs"))
            Assert.DoesNotMatch(@"PanelStatus\.Stale\s*\?\s*PanelTokens\.StatusStale\b", File.ReadAllText(file));
        foreach (var (file, call) in new[] { ("DetailView.cs", "StatusLook.Bar(status)"), ("CauseCardsView.cs", "StatusLook.Bar(status)"),
                                              ("ResultsList.cs", "StatusLook.Bar(p.Status)"), ("ResultsView.cs", "StatusLook.Bar(segments[i].Status)"),
                                              ("ResultsList.cs", "StatusLook.Bar(t.Status(stale))") })   // the topics strip's bars (round 2)
            Assert.Contains(call, File.ReadAllText(Path.Combine(addin, file)), StringComparison.Ordinal);
        foreach (var file in Directory.GetFiles(addin, "*.cs"))      // no bar filled with a status that can be stale through Colour
            Assert.DoesNotMatch(@"BackgroundProperty,\s*StatusLook\.Colour\(\w+\.Status\(stale\)\)", File.ReadAllText(file));
    }

    /// <summary>GOD-12 item 5: an out-of-date edge (a fail, needs-you or by-hand edge dimmed) keeps at least 2:1 on the
    /// pane and a card, and stays apart from its current colour; its row's "◷ … last check:" words carry the meaning.</summary>
    [Theory]
    [MemberData(nameof(Themes))]
    public void Every_out_of_date_edge_keeps_2_to_1_and_is_dimmer_than_its_current_edge(PanelTheme theme)
    {
        var c = PanelTokens.Colours(theme);
        Assert.Equal(4, PanelTokens.StaleMarks.Count);
        var failed = new List<string>();
        foreach (var (mark, on) in PanelTokens.StaleMarks)
            foreach (var bg in on)
            {
                var ratio = PanelTokens.Contrast(c[mark], c[bg]);
                output.WriteLine($"{theme} {mark} {c[mark]} on {bg} {c[bg]}: {ratio:0.00}:1");
                if (ratio < PanelTokens.StaleMarkContrast)
                    failed.Add($"{mark} on {bg} {ratio:0.00}");
            }
        Assert.Empty(failed);
        foreach (var (stale, current) in new[] { (PanelTokens.TreeFailStale, PanelTokens.TreeFail), (PanelTokens.TreeNeedsStale, PanelTokens.TreeNeeds),
                                                 (PanelTokens.TreeByHandStale, PanelTokens.TreeByHand) })
            Assert.True(PanelTokens.Contrast(c[stale], c[PanelTokens.BgPane]) < PanelTokens.Contrast(c[current], c[PanelTokens.BgPane]), $"{stale} is dimmer than {current}");
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void Every_status_mark_is_at_least_3_to_1_on_every_background_it_sits_on(PanelTheme theme)
    {
        var c = PanelTokens.Colours(theme);
        var failed = new List<string>();
        foreach (var (mark, on) in PanelTokens.MarksOn)
            foreach (var bg in on)
            {
                var ratio = PanelTokens.Contrast(c[mark], c[bg]);
                output.WriteLine($"{theme} {mark} {c[mark]} on {bg} {c[bg]}: {ratio:0.00}:1");
                if (ratio < 3.0)
                    failed.Add($"{mark} on {bg} {ratio:0.00}");
            }
        Assert.Empty(failed);
        // every status's colour is one of the marks tested, on its chip's background too
        foreach (var s in StatusLook.All)
            Assert.Contains(PanelTokens.MarksOn, p => p.Mark == StatusLook.Colour(s) && p.On.Contains(PanelTokens.BgPane)
                                                      && p.On.Contains(StatusLook.ChipBackground(s)));
    }

    [Fact]
    public void Every_status_has_its_own_glyph_and_its_own_word()
    {
        var all = StatusLook.All;
        Assert.Equal(8, all.Count);   // not checked yet joined (UI polish PR 3: a dashed circle); met as stated (a ticked box); stopped (an error, the redesign)
        Assert.Equal(all.Count, all.Select(StatusLook.Word).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        // a glyph is its outline and its mark together: no two alike, and none empty
        Assert.Equal(all.Count, all.Select(s => StatusLook.GlyphOf(s).Outline + "|" + StatusLook.GlyphOf(s).Mark).Distinct().Count());
        // and no two the same mark inside (the shape inside tells them apart even where outlines are alike)
        Assert.Equal(all.Count, all.Select(s => StatusLook.GlyphOf(s).Mark).Distinct().Count());
        foreach (var s in all)
        {
            Assert.False(string.IsNullOrWhiteSpace(StatusLook.GlyphOf(s).Outline));
            Assert.False(string.IsNullOrWhiteSpace(StatusLook.GlyphOf(s).Mark));
            Assert.False(string.IsNullOrWhiteSpace(StatusLook.Word(s)));
        }
        // the three verdicts are round icons (the redesign's Shared rules): one disc, each its own glyph on it (✕, ?, ✓)
        // in status.on; met as stated, the architect's own call, a rounded square with ✎, never the disc
        var three = new[] { PanelStatus.Fails, PanelStatus.Review, PanelStatus.Complies }.Select(StatusLook.GlyphOf).ToList();
        Assert.Single(three.Select(g => g.Outline).Distinct());
        Assert.Equal(3, three.Select(g => g.Mark).Distinct().Count());
        Assert.All(three, g => Assert.Equal(PanelTokens.StatusOn, g.MarkInk));
        Assert.NotEqual(three[0].Outline, StatusLook.GlyphOf(PanelStatus.MetAsStated).Outline);
        foreach (var s in new[] { PanelStatus.Fails, PanelStatus.Review, PanelStatus.Complies, PanelStatus.MetAsStated })
            Assert.Equal(StatusLook.Colour(s), StatusLook.GlyphOf(s).Fill);       // a disc in the status's own hue
        foreach (var s in new[] { PanelStatus.NotApplicable, PanelStatus.Stale, PanelStatus.NotChecked })
            Assert.Null(StatusLook.GlyphOf(s).Fill);                               // drawn open, never a disc
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void Every_status_has_its_own_colour_and_stale_is_never_green(PanelTheme theme)
    {
        var c = PanelTokens.Colours(theme);
        // the three verdict hues and not applicable's grey each their own; stale is muted text's grey (told from not
        // applicable by its clock), and the pass green is no other status's colour, nor any text's
        var verdicts = new[] { PanelStatus.Fails, PanelStatus.Review, PanelStatus.Complies, PanelStatus.MetAsStated, PanelStatus.NotApplicable }
            .Select(s => c[StatusLook.Colour(s)]).ToList();
        Assert.Equal(verdicts.Count, verdicts.Distinct().Count());
        Assert.Equal(c[PanelTokens.TextMuted], c[StatusLook.Colour(PanelStatus.Stale)]);
        foreach (var s in StatusLook.All.Where(s => s != PanelStatus.Complies))
        {
            Assert.NotEqual(PanelTokens.StatusPass, StatusLook.Colour(s));
            Assert.NotEqual(c[PanelTokens.StatusPass], c[StatusLook.Colour(s)]);
            Assert.NotEqual(PanelTokens.StatusPassFill, StatusLook.GlyphOf(s).Fill);
            Assert.NotEqual(PanelTokens.StatusPass, StatusLook.GlyphOf(s).Fill);
            Assert.NotEqual(PanelTokens.StatusPassFill, StatusLook.ChipBackground(s));
        }
        foreach (var other in new[] { PanelTokens.Text, PanelTokens.TextMuted, PanelTokens.Accent, PanelTokens.Focus, PanelTokens.Line, PanelTokens.Marked,
                                      PanelTokens.MarkedFill, PanelTokens.BgHeader, PanelTokens.BgButton, PanelTokens.BgButtonHover, PanelTokens.StatusOn })
            Assert.NotEqual(c[PanelTokens.StatusPass], c[other]);
        Assert.Null(StatusLook.GlyphOf(PanelStatus.Stale).Fill);                   // a stale glyph is drawn open, never pass-filled
    }

    [Fact]
    public void Green_only_for_complies_and_never_once_stale()
    {
        foreach (var tone in Enum.GetValues<Tone>())
        {
            Assert.Equal(PanelStatus.Stale, StatusLook.Of(tone, stale: true));
            Assert.Equal(tone == Tone.Complies, StatusLook.Of(tone, stale: false) == PanelStatus.Complies);
        }
        Assert.Equal(PanelStatus.Fails, StatusLook.Of(Tone.Fails, false));
        Assert.Equal(PanelStatus.Review, StatusLook.Of(Tone.Review, false));
        Assert.Equal(PanelStatus.NotApplicable, StatusLook.Of(Tone.Neutral, false));
    }

    /// <summary>The type scale (the redesign's Shared rules): verdict 18, a step's question 15, titles 13, body 12,
    /// captions 11, nothing else; counts in tabular figures (every Segoe UI token).</summary>
    [Fact]
    public void Type_tokens_are_the_redesign_s_four_sizes_with_tabular_figures()
    {
        Assert.Equal(18, PanelTokens.TypeOf("type.verdict").Size);
        Assert.True(PanelTokens.TypeOf("type.verdict").SemiBold);
        Assert.Equal(15, PanelTokens.TypeOf("type.question").Size);
        Assert.Equal(13, PanelTokens.TypeOf("type.title").Size);
        Assert.True(PanelTokens.TypeOf("type.title").SemiBold);
        Assert.Equal(12, PanelTokens.TypeOf("type.body").Size);
        Assert.False(PanelTokens.TypeOf("type.body").SemiBold);
        Assert.Equal(11, PanelTokens.TypeOf("type.caption").Size);
        Assert.Equal(11, PanelTokens.TypeOf("type.overline").Size);
        Assert.Equal([11, 12, 13, 15, 18], PanelTokens.Type.Select(t => t.Size).Distinct().Order());
        Assert.All(PanelTokens.Type.Where(t => t.Family == "Segoe UI"), t => Assert.True(t.Tabular, t.Name));
        Assert.StartsWith("Georgia", PanelTokens.TypeOf("type.quote").Family, StringComparison.Ordinal);
        Assert.All(PanelTokens.Type.Where(t => t.Name != "type.quote"), t => Assert.Equal("Segoe UI", t.Family));
        Assert.Throws<ArgumentOutOfRangeException>(() => PanelTokens.TypeOf("type.none"));
        Assert.Throws<ArgumentOutOfRangeException>(() => PanelTokens.TypeOf("type.state"));     // the old 15 title, gone
        // and every type token the add-in names is one of them
        var named = Directory.GetFiles(AddinDir(), "*.cs").SelectMany(f => System.Text.RegularExpressions.Regex
                .Matches(File.ReadAllText(f), @"""(type\.[a-z]+)""").Select(m => m.Groups[1].Value)).Distinct().ToList();
        Assert.NotEmpty(named);
        Assert.All(named, n => Assert.Contains(PanelTokens.Type, t => t.Name == n));
    }

    [Fact]
    public void The_results_view_has_no_fixed_colour()
    {
        // every colour in the panel comes from the token dictionaries (so it follows Revit's theme): none written
        // into the view itself
        foreach (var file in new[] { "ResultsView.cs", "ResultsList.cs", "DetailView.cs", "CauseCardsView.cs", "ChaptersView.cs" })   // the panel, its list's entries (PR 3), the detail (PR 4), the cause cards (PR 6), the chapters (GOD-5)
        {
            var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", file));
            foreach (var fixedColour in new[] { "Color.FromRgb", "Color.FromArgb", "Brushes.", "SystemColors.", "ColorOf", "Opacity =" })
                Assert.DoesNotContain(fixedColour, view, StringComparison.Ordinal);
        }
    }

    private static string AddinDir() => Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin");

    private static string Styles() =>
        File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "PanelStyles.xaml"));

    /// <summary>Every value PanelStyles.xaml gives <paramref name="properties"/>, as an attribute
    /// (<c>Background="..."</c>) or a Setter (<c>Property="Background" Value="..."</c>), with its line.</summary>
    private static List<(string Property, string Value, int Line)> Values(string xaml, string properties)
    {
        var found = new List<(string, string, int)>();
        int LineOf(int at) => xaml.AsSpan(0, at).Count('\n') + 1;
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(xaml, $@"\b({properties})=""([^""]*)"""))
            found.Add((m.Groups[1].Value, m.Groups[2].Value, LineOf(m.Index)));
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(
                     xaml, $@"Property=""({properties})""\s+Value=""([^""]*)"""))
            found.Add((m.Groups[1].Value, m.Groups[2].Value, LineOf(m.Index)));
        return found;
    }

    [Fact]
    public void The_control_styles_have_no_fixed_colour()
    {
        // every colour of the restyled controls is a token (DynamicResource, so it follows Revit's theme), the
        // control's own (TemplateBinding), or Transparent: never a #hex or a named colour
        var xaml = Styles();
        var colours = Values(xaml, "Background|Foreground|BorderBrush|Stroke|Fill");
        Assert.NotEmpty(colours);
        var fixedOnes = colours.Where(c => !(c.Value.StartsWith("{DynamicResource ", StringComparison.Ordinal)
                                             || c.Value.StartsWith("{TemplateBinding ", StringComparison.Ordinal)
                                             || c.Value == "Transparent"))
                               .Select(c => $"line {c.Line}: {c.Property}=\"{c.Value}\"").ToList();
        Assert.Empty(fixedOnes);
        Assert.DoesNotMatch(@"=""#[0-9A-Fa-f]{3,8}""", xaml);
    }

    [Fact]
    public void The_control_styles_take_their_fonts_from_the_type_tokens()
    {
        // no font family or size written in the styles: each is a type token's, published by PanelLook.Shared
        var xaml = Styles();
        var fonts = Values(xaml, "FontFamily|FontSize");
        Assert.NotEmpty(fonts);
        var fromTokens = PanelTokens.Type.SelectMany(t => new[] { t.Name + ".family", t.Name + ".size" }).ToHashSet(StringComparer.Ordinal);
        var literal = fonts.Where(f => !(f.Value.StartsWith("{DynamicResource ", StringComparison.Ordinal)
                                         && fromTokens.Contains(f.Value["{DynamicResource ".Length..^1].Trim())))
                           .Select(f => $"line {f.Line}: {f.Property}=\"{f.Value}\"").ToList();
        Assert.Empty(literal);
        // and every resource the styles name is one PanelLook publishes: a colour token or a type token's font
        var published = PanelTokens.Names.Concat(fromTokens).ToHashSet(StringComparer.Ordinal);
        var unknown = System.Text.RegularExpressions.Regex.Matches(xaml, @"\{DynamicResource ([^}\s]+)\s*\}")
                           .Select(m => m.Groups[1].Value).Where(k => !published.Contains(k)).Distinct().ToList();
        Assert.Empty(unknown);
    }

    [Fact]
    public void The_add_in_never_names_the_pass_green_itself()
    {
        // the pass green is the worker's "complies" only: reached through StatusLook (a Complies tone, not stale),
        // never named by the add-in for anything else (a marked exit, a finished checklist)
        var addin = Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin");
        foreach (var file in Directory.EnumerateFiles(addin, "*.*", SearchOption.AllDirectories)
                                      .Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".xaml", StringComparison.Ordinal))
                                      .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                                               && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
        {
            var text = File.ReadAllText(file);
            foreach (var green in new[] { "StatusPass", "status.pass", "PanelStatus.Complies", "TreePass", "tree.pass" })
                Assert.False(text.Contains(green, StringComparison.Ordinal), $"{Path.GetFileName(file)} names {green}");
        }
    }

    // ---- the one status palette (the pane redesign's Shared rules and Decision 7, Ben approved 2026-12-19) ----

    /// <summary>The palette is the design's own hexes: light from the Status card, dark from the Dark theme card.</summary>
    [Fact]
    public void The_palette_is_the_design_s_own_hexes()
    {
        static string Hexes(PanelTheme t) => string.Join(" ", Enum.GetValues<Hue>().Select(h => $"{PanelTokens.Palette(t)[h].Ink}/{PanelTokens.Palette(t)[h].Tint}"));
        Assert.Equal("#C0362C/#FDECEA #9A5B00/#FFF3DF #2D5BD3/#EAF0FE #187A35/#E7F4EA #646C6F/#EEEEEC", Hexes(PanelTheme.Light));
        Assert.Equal("#FF8A80/#3D2221 #F0B45A/#3A2F1C #8FB0FF/#22304F #6FD88A/#1F3626 #A9B0B2/#2E3537", Hexes(PanelTheme.Dark));
        // the ground of Decision 7: a pale warm pane, white cards, the sand kept for the header band and plain buttons
        var light = PanelTokens.Colours(PanelTheme.Light);
        Assert.Equal("#F7F4EE", light[PanelTokens.BgPane].ToString());
        Assert.Equal("#FFFFFF", light[PanelTokens.BgSurface].ToString());
        foreach (var sand in new[] { PanelTokens.BgHeader, PanelTokens.BgButton })
        {
            var c = light[sand];
            Assert.True(c.R > c.G && c.G > c.B, $"{sand} {c} is a warm sand");               // red over green over blue: sand, not grey
            Assert.True(c.Luminance < light[PanelTokens.BgPane].Luminance, $"{sand} {c} is set apart from the pale pane");
        }
        // a round icon's glyph: white in light, a dark ink in dark (white on the lifted amber is only 1.9:1)
        Assert.Equal("#FFFFFF", light[PanelTokens.StatusOn].ToString());
        Assert.True(PanelTokens.Colours(PanelTheme.Dark)[PanelTokens.StatusOn].Luminance < 0.05);
    }

    /// <summary>The contrast test (item 4 of the Tokens PR): every status colour, as words, at least WCAG AA for small
    /// text (4.5:1) on every ground it sits on (the pane, a card, a hovered or selected row, its own tint), and a round
    /// icon's glyph 4.5:1 on its disc, in light and dark. Taken from the palette itself, so a hue added or changed can't
    /// skip it.</summary>
    [Theory]
    [MemberData(nameof(Themes))]
    public void Every_status_colour_holds_AA_on_every_ground_it_sits_on(PanelTheme theme)
    {
        var c = PanelTokens.Colours(theme);
        var failed = new List<string>();
        foreach (var hue in Enum.GetValues<Hue>())
        {
            var ink = PanelTokens.Palette(theme)[hue].Ink;
            var grounds = PanelTokens.StatusGrounds(hue);
            Assert.Equal(5, grounds.Count);
            foreach (var g in grounds)
            {
                var ratio = PanelTokens.Contrast(ink, c[g]);
                output.WriteLine($"{theme} {hue} {ink} on {g} {c[g]}: {ratio:0.00}:1");
                if (ratio < 4.5)
                    failed.Add($"{hue} on {g} {ratio:0.00}");
            }
            var on = PanelTokens.Contrast(c[PanelTokens.StatusOn], ink);
            output.WriteLine($"{theme} status.on on {hue}: {on:0.00}:1");
            if (on < 4.5)
                failed.Add($"status.on on {hue} {on:0.00}");
        }
        Assert.Empty(failed);
        // the test's grounds are the pane's: the pane, a card, a hovered row, a selected row
        Assert.All(new[] { PanelTokens.BgPane, PanelTokens.BgSurface, PanelTokens.BgHover, PanelTokens.BgSelected },
                   g => Assert.All(Enum.GetValues<Hue>(), h => Assert.Contains(g, PanelTokens.StatusGrounds(h))));
    }

    /// <summary>Contrast test, the guard itself: a status colour below AA on its ground is caught (the old sand ground,
    /// where every status was about 3.7:1, the reason for Decision 7).</summary>
    [Fact]
    public void The_contrast_test_catches_a_status_below_AA()
    {
        var oldSand = Rgb.Parse("#E0D4B8");
        var below = Enum.GetValues<Hue>().Where(h => PanelTokens.Contrast(PanelTokens.Palette(PanelTheme.Light)[h].Ink, oldSand) < 4.5).ToList();
        Assert.Equal(Enum.GetValues<Hue>().Length, below.Count);
    }

    /// <summary>One palette: every status token the pane names (status.*, tree.*, the glyph inks) is one of the five
    /// hues' ink or tint, and no other token takes a hue's ink (a focus ring, a line, the accent never read as a status).</summary>
    [Theory]
    [MemberData(nameof(Themes))]
    public void Every_status_token_is_a_palette_hue_and_no_other_token_is(PanelTheme theme)
    {
        var c = PanelTokens.Colours(theme);
        var palette = PanelTokens.Palette(theme);
        foreach (var (hue, inks, tint, stale) in PanelTokens.HueTokens)
        {
            Assert.All(inks, ink => Assert.Equal(palette[hue].Ink, c[ink]));
            Assert.Equal(palette[hue].Tint, c[tint]);
            if (stale is not null)
                Assert.Equal(PanelTokens.Mix(palette[hue].Ink, c[PanelTokens.BgPane], PanelTokens.StaleMix), c[stale]);
        }
        Assert.Equal(Enum.GetValues<Hue>().Length, PanelTokens.HueTokens.Select(h => h.Hue).Distinct().Count());
        var hueTokens = PanelTokens.HueTokens.SelectMany(h => h.Ink).ToHashSet(StringComparer.Ordinal);
        var inksOfHues = palette.Values.Select(h => h.Ink).ToHashSet();
        var stray = c.Where(kv => !hueTokens.Contains(kv.Key) && inksOfHues.Contains(kv.Value)).Select(kv => kv.Key).ToList();
        Assert.Empty(stray);
        // every status the pane draws is a palette hue's ink (verdict, chips, badges, cards and icons go through StatusLook)
        foreach (var s in StatusLook.All.Where(s => s != PanelStatus.Stale))
            Assert.Contains(c[StatusLook.Colour(s)], inksOfHues);
        foreach (var rs in Enum.GetValues<RowStatus>())
        {
            Assert.Contains(c[PaneTree.Colour(rs)], inksOfHues);
            Assert.Contains(c[PaneTree.Ink(rs)], inksOfHues);
        }
        // the hues each their own: Fail red, Needs input amber, Architect review blue, Pass green, Not checked grey
        Assert.Equal(c[PanelTokens.StatusFail], c[PaneTree.Colour(RowStatus.Fail)]);
        Assert.Equal(c[PanelTokens.StatusReview], c[PaneTree.Colour(RowStatus.NeedsYou)]);
        Assert.Equal(c[PanelTokens.StatusByHand], c[PaneTree.Colour(RowStatus.ByHand)]);
        Assert.Equal(c[PanelTokens.StatusByHand], c[StatusLook.Colour(PanelStatus.MetAsStated)]);   // the architect's own call
        Assert.Equal(c[PanelTokens.StatusPass], c[PaneTree.Colour(RowStatus.Pass)]);
        Assert.Equal(c[PanelTokens.StatusNa], c[PaneTree.Colour(RowStatus.NotChecked)]);
        // a filter button shares its rows' colour: Needs input amber, Architect review blue (two filters shared one amber)
        Assert.Equal(RowStatus.NeedsYou, PaneTree.ColourOf(PaneFilter.NeedsInput));
        Assert.Equal(RowStatus.ByHand, PaneTree.ColourOf(PaneFilter.Review));
        Assert.Equal(RowStatus.Fail, PaneTree.ColourOf(PaneFilter.Fail));
        Assert.Equal(RowStatus.Pass, PaneTree.ColourOf(PaneFilter.Pass));
        Assert.Null(PaneTree.ColourOf(PaneFilter.All));
    }

    /// <summary>The ground (Decision 7) and the focus ring hold their contrast: text, muted text and the accent at
    /// 4.5:1 on the header band and a plain button's sand; the focus ring at 3:1 on every ground (WCAG 2.4.13).</summary>
    [Theory]
    [MemberData(nameof(Themes))]
    public void The_sand_and_the_focus_ring_hold_their_contrast(PanelTheme theme)
    {
        var c = PanelTokens.Colours(theme);
        foreach (var text in new[] { PanelTokens.Text, PanelTokens.TextMuted, PanelTokens.Accent })
            foreach (var sand in new[] { PanelTokens.BgHeader, PanelTokens.BgButton, PanelTokens.BgButtonHover })
            {
                Assert.Contains(PanelTokens.TextOn, p => p.Text == text && p.On.Contains(sand));
                Assert.True(PanelTokens.Contrast(c[text], c[sand]) >= 4.5, $"{theme} {text} on {sand}: {PanelTokens.Contrast(c[text], c[sand]):0.00}");
            }
        foreach (var g in new[] { PanelTokens.BgPane, PanelTokens.BgSurface, PanelTokens.BgHover, PanelTokens.BgSelected, PanelTokens.BgHeader,
                                  PanelTokens.BgButton, PanelTokens.BgButtonHover })
            Assert.True(PanelTokens.Contrast(c[PanelTokens.Focus], c[g]) >= 3, $"{theme} focus on {g}: {PanelTokens.Contrast(c[PanelTokens.Focus], c[g]):0.00}");
    }

    /// <summary>A 2 px focus ring on every control (Shared rules): no style turns the focus visual off, every style of a
    /// control the keyboard can reach sets it to the ring, and the ring is 2 px in the focus token.</summary>
    [Fact]
    public void Every_control_shows_the_2_px_focus_ring()
    {
        var xaml = Styles();
        Assert.DoesNotContain("{x:Null}", xaml, StringComparison.Ordinal);
        var styles = System.Text.RegularExpressions.Regex.Matches(xaml, @"<Style\b([^>]*)>(.*?)</Style>", System.Text.RegularExpressions.RegexOptions.Singleline);
        var focusable = new[] { "Button", "ToggleButton", "CheckBox", "ListBox", "ListBoxItem", "TextBox", "ComboBox", "ComboBoxItem" };
        var checkedStyles = 0;
        foreach (System.Text.RegularExpressions.Match m in styles)
        {
            var head = m.Groups[1].Value;
            var body = m.Groups[2].Value;
            var target = System.Text.RegularExpressions.Regex.Match(head, @"TargetType=""(?:\{x:Type )?(\w+)\}?""").Groups[1].Value;
            if (!focusable.Contains(target))
                continue;
            if (head.Contains("BasedOn", StringComparison.Ordinal))
            {
                // a style built on another keeps its ring (button.primary on Button's): no focus border of its own
                Assert.DoesNotMatch(@"Trigger Property=""IsKeyboardFocus(ed|Within)""", body);
                continue;
            }
            if (body.Contains(@"Property=""Focusable"" Value=""False""", StringComparison.Ordinal))
                continue;                                                          // a heading the keyboard never stops on
            checkedStyles++;
            Assert.Matches(@"Property=""FocusVisualStyle"" Value=""\{StaticResource focus\.ring(\.inside)?\}""", body);
            // the outside ring is the only focus mark: no border recoloured on keyboard focus beside it (review round 2:
            // two outlines on every button, box and field)
            if (body.Contains("{StaticResource focus.ring}", StringComparison.Ordinal))
                Assert.DoesNotMatch(@"Trigger Property=""IsKeyboardFocus(ed|Within)""", body);
        }
        Assert.True(checkedStyles >= 10, $"{checkedStyles} styles checked");
        foreach (var ring in new[] { "focus.ring", "focus.ring.inside" })
        {
            var at = xaml.IndexOf($@"x:Key=""{ring}""", StringComparison.Ordinal);
            Assert.True(at >= 0, ring);
            var style = xaml[at..xaml.IndexOf("</Style>", at, StringComparison.Ordinal)];
            Assert.Contains($@"StrokeThickness=""{PanelTokens.FocusRing}""", style, StringComparison.Ordinal);
            Assert.Contains($@"Stroke=""{{DynamicResource {PanelTokens.Focus}}}""", style, StringComparison.Ordinal);
        }
        // and no view of the add-in turns it off in code, but the Yes / No switch's sides, which draw their own 2 px ring
        foreach (var file in Directory.GetFiles(AddinDir(), "*.cs"))
            Assert.DoesNotMatch(@"FocusVisualStyle\s*=\s*null", File.ReadAllText(file));
        var yesNo = File.ReadAllText(Path.Combine(AddinDir(), "YesNoSwitch.cs"));
        Assert.Contains("FocusVisualStyle = OwnRing,", yesNo, StringComparison.Ordinal);
        Assert.Contains("focus.SetValue(System.Windows.Shapes.Shape.StrokeThicknessProperty, PanelTokens.FocusRing);", yesNo, StringComparison.Ordinal);
        Assert.Single(Directory.GetFiles(AddinDir(), "*.cs"), f => File.ReadAllText(f).Contains("FocusVisualStyle =", StringComparison.Ordinal));
        // nor draws a second ring of its own beside the shared one (review round 1: the chosen filter button's)
        foreach (var file in Directory.GetFiles(AddinDir(), "*.cs"))
            Assert.DoesNotContain("IsKeyboardFocusWithinChanged", File.ReadAllText(file), StringComparison.Ordinal);
    }

    /// <summary>The 4 px spacing scale (Shared rules): every padding and margin the shared control styles write is a
    /// multiple of 4.</summary>
    [Fact]
    public void The_control_styles_space_on_the_4_px_scale()
    {
        var values = Values(Styles(), "Padding|Margin");
        Assert.NotEmpty(values);
        var off = new List<string>();
        foreach (var (property, value, line) in values.Where(v => !v.Value.StartsWith("{", StringComparison.Ordinal)))
            foreach (var part in value.Split(','))
                if (double.Parse(part, System.Globalization.CultureInfo.InvariantCulture) % PanelTokens.SpaceStep != 0)
                    off.Add($"line {line}: {property}=\"{value}\"");
        Assert.Empty(off);
        Assert.Equal([4, 8, 12, 16], PanelTokens.Space);
        Assert.All(PanelTokens.Space, s => Assert.Equal(0, s % PanelTokens.SpaceStep));
    }

    /// <summary>Green ✓ only for a measured pass (Shared rules: "Saved answers, 'in model' and Reviewed ticks are never
    /// green and never use ✓"): no ✓ written in the add-in's code, nor in the reader's words but the tree's Pass icon
    /// (PaneTree.Icon) and the pass glyph (StatusLook, a path, not a character).</summary>
    [Fact]
    public void A_tick_is_a_measured_pass_s_alone()
    {
        static IEnumerable<(string File, int Line, string Text)> TicksInCode(string dir)
        {
            foreach (var file in Directory.GetFiles(dir, "*.cs"))
            {
                var lines = File.ReadAllLines(file);
                for (var i = 0; i < lines.Length; i++)
                {
                    var code = lines[i];
                    var comment = code.IndexOf("//", StringComparison.Ordinal);
                    // a comment's words may name the ✓ (outside a string: "//" in a URL inside quotes is rare here)
                    if (comment >= 0 && code[..comment].Count(ch => ch == '"') % 2 == 0)
                        code = code[..comment];
                    if (code.Contains('✓') || code.Contains("\\u2713", StringComparison.OrdinalIgnoreCase) || code.Contains('✔'))
                        yield return (Path.GetFileName(file), i + 1, lines[i].Trim());
                }
            }
        }
        Assert.Empty(TicksInCode(AddinDir()));
        var reading = Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Reading");
        var found = TicksInCode(reading).ToList();
        Assert.Equal([("PaneTree.cs", "RowStatus.Pass => \"✓\",")], found.Select(f => (f.File, f.Text.Split("//")[0].Trim())));
        Assert.Equal("✓", PaneTree.Icon(RowStatus.Pass));
        Assert.Equal("✎", CheckedByYou.Mark);                                     // the architect's own: blue ✎, never ✓
    }

    /// <summary>Decision 7: the header band is the brand's sand (bg.header), and the cards white on the pale pane.</summary>
    [Fact]
    public void The_header_band_is_the_sand()
    {
        var view = File.ReadAllText(Path.Combine(AddinDir(), "ResultsView.cs"));
        Assert.Contains("band.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgHeader);", view, StringComparison.Ordinal);
        Assert.Contains(@"Property=""Background"" Value=""{DynamicResource bg.button}""", Styles(), StringComparison.Ordinal);
    }
}
