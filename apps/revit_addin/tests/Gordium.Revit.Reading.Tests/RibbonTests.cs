using System.Buffers.Binary;
using System.IO.Compression;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The Gordium tab (RibbonPlan, RibbonIcons; design pass section 2.2; UI polish change 48): an architect's
/// build shows exactly Project details and Check (two large buttons, in work order), the Export pull-down's Summary
/// (print or save as PDF) and Excel workbook, and About (small) (the GOD-21 ribbon, Ben 2026-12-19; GOD-6's Set up left
/// of Check project, 2026-11-30, kept; no Show pane button: both buttons open the pane), the trial's test tools only with the trial
/// switch and then in one Trial pull-down; every button has a one-line tooltip and at most three short lines more;
/// every icon is a real PNG at 16 and 32 px in both themes.</summary>
public sealed class RibbonTests
{
    private static readonly string[] Architect = ["Project details", "Check", "Summary (print or save as PDF)", "Excel workbook", "About"];
    private static readonly string[] TestTools = ["Check box house", "Record scenes", "Read inside", "Record houses"];

    [Fact]
    public void Trial_off_shows_exactly_the_architect_s_buttons()
    {
        var panels = RibbonPlan.Panels(trial: false);
        Assert.Equal(["Gordium", "Help"], panels.Select(p => p.Name));
        Assert.Equal(Architect, RibbonPlan.Buttons(trial: false).Select(b => b.Name));
        // Gordium (GOD-30: one panel in work order): Project details and Check, two large buttons; no Show pane (both
        // open the pane); then one Export pull-down (the summary named for what it is until a real PDF exists)
        Assert.Equal(["Project details", "Check"], panels[0].Buttons.Select(b => b.Name));
        Assert.Empty(panels[0].Small);
        Assert.DoesNotContain(RibbonPlan.Buttons(true), b => b.Id == RibbonPlan.Panel);
        Assert.Equal("Export", panels[0].Pulldown!.Text);
        Assert.Equal(RibbonPlan.ExportMenu, panels[0].Pulldown!.Id);
        Assert.Equal([RibbonPlan.Summary, RibbonPlan.ExportExcel], panels[0].Pulldown!.Buttons.Select(b => b.Id));
        Assert.Equal(["Summary (print or save as PDF)", "Excel workbook"], panels[0].Pulldown!.Buttons.Select(b => b.Name));
        Assert.Equal(RibbonIcons.Export, panels[0].Pulldown!.Icon);
        Assert.Contains(RibbonIcons.Export, RibbonIcons.Shapes.Keys);
        // Help: About small, alone
        Assert.Empty(panels[1].Buttons);
        Assert.Equal(["About"], panels[1].Small.Select(b => b.Name));
        Assert.Null(panels[1].Pulldown);
        Assert.DoesNotContain(RibbonPlan.Buttons(false), b => TestTools.Contains(b.Name) || b.ToolTip.StartsWith("Trial", StringComparison.Ordinal));
    }

    /// <summary>The trial's test tools are one "Trial" pull-down on the Help panel (UI polish change 48: product
    /// buttons an architect understands; trial tools out of the way), never a panel of their own.</summary>
    [Fact]
    public void Trial_on_adds_the_test_tools_in_one_trial_pull_down()
    {
        var panels = RibbonPlan.Panels(trial: true);
        Assert.Equal(["Gordium", "Help"], panels.Select(p => p.Name));
        Assert.Equal(["About"], panels[1].Small.Select(b => b.Name));
        Assert.Equal("Trial", panels[1].Pulldown!.Text);
        Assert.Equal(RibbonPlan.TrialMenu, panels[1].Pulldown!.Id);
        Assert.Equal(TestTools, panels[1].Pulldown!.Buttons.Select(b => b.Name));
        Assert.Equal(RibbonPlan.ExportMenu, panels[0].Pulldown!.Id);
        Assert.Equal([.. Architect, .. TestTools], RibbonPlan.Buttons(true).Select(b => b.Name));
        // the ids stay stable (Revit names a Quick Access Toolbar copy or shortcut by tab, panel and name, so a button
        // that moves panel loses those once: The_panel_of_every_button_is_pinned)
        Assert.Equal(["gordium_mark_for_egress", "gordium_check_project", "gordium_summary",
                      "gordium_export_excel", "gordium_about",
                      "gordium_check_box_house", "gordium_record_scenes", "gordium_read_interior", "gordium_record_houses"],
                     RibbonPlan.Buttons(true).Select(b => b.Id));
    }

    [Theory]
    [InlineData(false, null, false)]
    [InlineData(false, "", false)]
    [InlineData(false, "0", false)]
    [InlineData(false, "true", false)]
    [InlineData(false, "11", false)]
    [InlineData(false, "1", true)]
    [InlineData(false, " 1 ", true)]
    [InlineData(true, null, true)]
    [InlineData(true, "0", true)]
    public void The_trial_switch_is_a_trial_build_or_GORDIUM_TRIAL_1(bool build, string? variable, bool on) =>
        Assert.Equal(on, RibbonPlan.TrialOn(build, variable));

    /// <summary>The install script's default is the build an architect gets, with no Trial panel (Ben, 2026-11-23: the
    /// add-in is demoed to architects); only -Dev builds a trial build, and the script and the runbook both say how to
    /// turn the developer tools back on (-Dev, or GORDIUM_TRIAL=1).</summary>
    [Fact]
    public void The_install_hides_the_developer_tools_unless_asked()
    {
        var script = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "install_trial_addin.ps1"));
        Assert.Contains("$trialBuild = if ($Dev) { \"true\" } else { \"false\" }", script, StringComparison.Ordinal);
        Assert.Contains("\"-p:GordiumTrial=$trialBuild\"", script, StringComparison.Ordinal);
        Assert.Contains("GORDIUM_TRIAL=1", script, StringComparison.Ordinal);
        var runbook = File.ReadAllText(Path.Combine(Env.Repo, "docs", "revit", "windows_trial_runbook.md"));
        Assert.Contains("install with `-Dev`", runbook, StringComparison.Ordinal);
        Assert.Contains("`GORDIUM_TRIAL=1`", runbook, StringComparison.Ordinal);
        Assert.False(RibbonPlan.TrialOn(trialBuild: false, null));                       // the default: no Trial panel
    }

    [Fact]
    public void Every_button_has_a_one_line_tooltip_and_at_most_three_short_lines_more()
    {
        foreach (var b in RibbonPlan.Buttons(trial: true))
        {
            Assert.False(string.IsNullOrWhiteSpace(b.ToolTip), b.Id);
            Assert.DoesNotContain('\n', b.ToolTip);
            Assert.True(b.ToolTip.Length <= 80, $"{b.Id}'s tooltip is {b.ToolTip.Length} characters");
            Assert.InRange(b.LongDescription.Count, 1, 3);
            foreach (var line in b.LongDescription)
            {
                Assert.False(string.IsNullOrWhiteSpace(line), b.Id);
                Assert.DoesNotContain('\n', line);
                Assert.True(line.Length <= 110, $"{b.Id}: \"{line}\" is {line.Length} characters");
            }
            Assert.Equal(b.LongDescription.Count, b.LongDescriptionText.Split('\n').Length);
            Assert.True(b.Text.Split('\n').Length <= 2, b.Id);
        }
        Assert.Equal(RibbonPlan.Buttons(true).Count(), RibbonPlan.Buttons(true).Select(b => b.Id).Distinct().Count());
    }

    [Fact]
    public void Check_project_s_long_description_says_what_is_read_where_results_appear_and_what_is_asked_first()
    {
        var check = RibbonPlan.Buttons(false).Single(b => b.Id == RibbonPlan.CheckProject);
        Assert.Equal("Check this design's egress, and zoning where Gordium has it, at its address", check.ToolTip);
        // never one place's law before a project is read (the demo filming: "Ithaca zoning" on a Buffalo house)
        Assert.DoesNotContain("Ithaca", check.ToolTip, StringComparison.Ordinal);
        Assert.DoesNotContain("NY", check.ToolTip, StringComparison.Ordinal);
        // the welcome: true at every address (review round 5: only New York State's codes exist, outside New York City,
        // and the one local rulebook is the City of Ithaca's, never the Town's)
        Assert.DoesNotContain("against Ithaca zoning", PaneWords.WelcomeIntro, StringComparison.Ordinal);
        Assert.Contains("New York State's building codes (outside New York City)", PaneWords.WelcomeIntro, StringComparison.Ordinal);
        // only parts of them (round 6: "against New York State's building codes" read as all of them)
        Assert.Contains("against parts of the codes at the project's address: egress in New York State's", PaneWords.WelcomeIntro, StringComparison.Ordinal);
        Assert.Contains("where Gordium has that city's or town's rulebook (so far, the City of Ithaca)", PaneWords.WelcomeIntro, StringComparison.Ordinal);
        // the fields' help on every project: local zoning's, the City of Ithaca's named as one place's (round 6)
        Assert.Contains("as the local zoning map writes it (City of Ithaca:", Marks.Zone.Description, StringComparison.Ordinal);
        Assert.Contains("as local zoning counts them (not the building code's stories above grade plane; City of Ithaca:",
                        Marks.Stories.Description, StringComparison.Ordinal);
        var export = RibbonPlan.Buttons(false).Single(b => b.Id == RibbonPlan.ExportExcel);
        Assert.DoesNotContain("the City's", export.ToolTip + string.Join(" ", export.LongDescription), StringComparison.Ordinal);
        Assert.Equal("Results open in the Gordium pane.", check.LongDescription[0]);
        Assert.Contains("reads the model", check.LongDescription[1], StringComparison.Ordinal);
        Assert.Contains("the pane asks for it first", check.LongDescription[2], StringComparison.Ordinal);
        // a fact missing (a project never set up among them): Check opens Project details (SetupGate shows the form,
        // before any progress for what Project Information shows: SetupGate.ShowBeforeRead; Save and check runs it)
        Assert.Contains("the pane asks for it first, in Project details.", check.LongDescription[2], StringComparison.Ordinal);
        Assert.Equal("Check", check.Name);
    }

    [Fact]
    public void The_panel_of_every_button_is_pinned()
    {
        // review round 1: a Quick Access Toolbar copy or a keyboard shortcut follows tab + panel + name, so moving a
        // button loses them; Mark facts, About, Read inside and Record houses moved once in the ribbon pass. A future
        // move must show up here (and be said in the README and the trial runbook)
        // the UI polish (change 48) moved the four trial tools into the Help panel's Trial pull-down (trial builds only);
        // the GOD-21 ribbon (Ben 2026-12-19) moved Check and Project details to the Gordium panel (Results left the
        // ribbon: both open the pane), and Summary
        // and the workbook into the Results panel's Export pull-down; GOD-30 moved that pull-down to the Gordium panel,
        // after Check (one panel in work order)
        var panelOf = RibbonPlan.Panels(trial: true).SelectMany(p => p.All.Select(b => (b.Id, p.Name))).ToDictionary(x => x.Id, x => x.Name);
        Assert.Equal(new Dictionary<string, string>
        {
            ["gordium_check_project"] = "Gordium", ["gordium_mark_for_egress"] = "Gordium",
            ["gordium_summary"] = "Gordium", ["gordium_export_excel"] = "Gordium",
            ["gordium_about"] = "Help", ["gordium_check_box_house"] = "Help", ["gordium_record_scenes"] = "Help",
            ["gordium_read_interior"] = "Help", ["gordium_record_houses"] = "Help",
        }, panelOf);
    }

    [Fact]
    public void Project_details_says_what_it_asks_and_that_nothing_is_written_without_a_click()
    {
        // UI polish change 48 (strings.md, Ribbon): the facts Gordium can't read from the model, in the Setup form;
        // the command adds every Gordium mark and fills a window's maker's clear opening as a draft (TryPrefill), as
        // review rounds 1-2 of the ribbon pass required it to say
        var setUp = RibbonPlan.Buttons(false).Single(b => b.Id == RibbonPlan.MarkFacts);
        Assert.Equal("Project details", setUp.Name);
        Assert.Equal(SetupPages.Title, setUp.Name);                     // the button and the screens it opens, one name
        var all = setUp.ToolTip + " " + setUp.LongDescriptionText;
        foreach (var listed in new[] { "address", "lot", "use", "escape openings", "exits", "sleeping rooms", "codes" })
            Assert.Contains(listed, all, StringComparison.Ordinal);
        Assert.Contains("clear opening as a draft", all, StringComparison.Ordinal);
        Assert.Contains("written when you click Save (or Accept)", all, StringComparison.Ordinal);
    }

    [Fact]
    public void Check_project_says_what_it_writes_and_asks()
    {
        // review round 3: CheckProjectCommand adds the marks (AddMarks) and fills drafts (TryPrefill) before it reads,
        // and asks for a missing street edge by a pick in the view (PickStreet)
        var check = RibbonPlan.Buttons(false).Single(b => b.Id == RibbonPlan.CheckProject);
        var all = check.ToolTip + " " + check.LongDescriptionText;
        Assert.Contains("Adds Gordium's fields if missing", all, StringComparison.Ordinal);
        Assert.Contains("clear opening as a draft", all, StringComparison.Ordinal);
        Assert.Contains("If a fact is missing (zone, use…), the pane asks for it first", all, StringComparison.Ordinal);
    }

    [Fact]
    public void The_results_pane_is_titled_gordium()
    {
        // design pass section 2.3: one pane, "Gordium" (the pane and its header both read this; never the old button name)
        Assert.Equal("Gordium", RibbonPlan.PaneTitle);
        // and the add-in (Revit-only, not built here) takes both from it, with no copy of the old name left
        var addin = Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin");
        var pane = File.ReadAllText(Path.Combine(addin, "ResultsPane.cs"));
        var view = File.ReadAllText(Path.Combine(addin, "ResultsView.cs"));
        Assert.Contains("app.RegisterDockablePane(Id, RibbonPlan.PaneTitle, new ResultsPane());", pane, StringComparison.Ordinal);
        // the header shows the project's name once one is known (UI polish change 47), "Gordium" before
        Assert.Contains("new C.TextBlock { Text = PaneWords.HeaderTitle(null),", view, StringComparison.Ordinal);
        Assert.Equal(RibbonPlan.PaneTitle, PaneWords.HeaderTitle(null));
        Assert.Equal("Four-unit apartment", PaneWords.HeaderTitle(" Four-unit apartment "));
        Assert.DoesNotContain("Gordium: Check my project", pane + view, StringComparison.Ordinal);
    }

    [Fact]
    public void Only_about_is_usable_with_no_project_open()
    {
        Assert.Equal(["gordium_about"], RibbonPlan.Buttons(true).Where(b => b.AnyTime).Select(b => b.Id));
    }

    /// <summary>The design pass, screens 7 and 14: nothing exports during a check. The ribbon's Summary and Excel
    /// workbook wait for it (greyed by the add-in's NotWhileChecking, and their commands refuse); nothing else does.</summary>
    [Fact]
    public void The_ribbon_exports_are_greyed_while_a_check_runs()
    {
        Assert.Equal([RibbonPlan.Summary, RibbonPlan.ExportExcel],
                     RibbonPlan.Buttons(true).Where(b => b.WaitsForCheck).Select(b => b.Id));
        var addin = Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin");
        var ribbon = File.ReadAllText(Path.Combine(addin, "Ribbon.cs"));
        Assert.Contains("data.AvailabilityClassName = typeof(NotWhileChecking).FullName;", ribbon, StringComparison.Ordinal);
        Assert.Contains("!ResultsPane.CheckRuns", ribbon, StringComparison.Ordinal);
        var extras = File.ReadAllText(Path.Combine(addin, "PaneExtras.cs"));
        Assert.Contains("state.SummaryRefusal(ResultsPane.CheckRuns)", extras, StringComparison.Ordinal);
        Assert.Contains("ExcelExport.Refusal(check?.Model, check?.When ?? default, ResultsPane.CheckRuns,", extras, StringComparison.Ordinal);
    }

    public static TheoryData<string, int, PanelTheme> EveryIcon()
    {
        var data = new TheoryData<string, int, PanelTheme>();
        // every button's icon and every pull-down's own (review round 1: the Export pull-down's belongs to no button)
        var icons = RibbonPlan.Buttons(trial: true).Select(b => b.Icon)
            .Concat(RibbonPlan.Panels(trial: true).Select(p => p.Pulldown?.Icon).OfType<string>()).Distinct().ToList();
        Assert.Contains(RibbonIcons.Export, icons);
        foreach (var icon in icons)
            foreach (var size in RibbonIcons.Sizes)
                foreach (var theme in new[] { PanelTheme.Light, PanelTheme.Dark })
                    data.Add(icon, size, theme);
        return data;
    }

    [Theory]
    [MemberData(nameof(EveryIcon))]
    public void Every_icon_is_a_png_at_16_and_32_px_in_both_themes(string icon, int size, PanelTheme theme)
    {
        var (w, h, rgba) = Decode(RibbonIcons.Png(icon, size, theme));
        Assert.Equal(size, w);
        Assert.Equal(size, h);
        Assert.Equal(RibbonIcons.Pixels(icon, size, theme), rgba);
        var colours = PanelTokens.Colours(theme);
        // drawn in the outline ink and the accent (each at least half opaque somewhere), every pixel one of the two
        // inks or a blend of them where the accent crosses the outline
        var shown = Enumerable.Range(0, w * h).Where(i => rgba[i * 4 + 3] >= 128).Select(i => new Rgb(rgba[i * 4], rgba[i * 4 + 1], rgba[i * 4 + 2])).ToHashSet();
        Assert.Contains(colours[PanelTokens.Text], shown);
        Assert.Contains(colours[PanelTokens.Accent], shown);
        Assert.All(Enumerable.Range(0, w * h).Where(i => rgba[i * 4 + 3] > 0), i =>
            Assert.True(Between(new Rgb(rgba[i * 4], rgba[i * 4 + 1], rgba[i * 4 + 2]), colours[PanelTokens.Text], colours[PanelTokens.Accent]),
                        $"pixel {i}: neither ink nor a blend of the two"));
        for (var i = 0; i < size; i++)
            foreach (var (x, y) in new[] { (i, 0), (i, size - 1), (0, i), (size - 1, i) })
                Assert.True(rgba[(y * size + x) * 4 + 3] < 128, $"{icon} {size} {theme}: ink at the edge ({x},{y})");
        // most of the square is clear: an icon, not a block (its ink covers under half of it)
        var ink = Enumerable.Range(0, w * h).Sum(i => rgba[i * 4 + 3] / 255.0);
        Assert.True(ink < w * h / 2.0, $"{icon} {size} {theme}: ink covers {ink:0} of {w * h} pixels");
    }

    [Fact]
    public void Light_and_dark_differ_and_never_use_the_pass_green()
    {
        foreach (var icon in RibbonIcons.Shapes.Keys)
            foreach (var size in RibbonIcons.Sizes)
            {
                Assert.NotEqual(RibbonIcons.Pixels(icon, size, PanelTheme.Light), RibbonIcons.Pixels(icon, size, PanelTheme.Dark));
                foreach (var theme in new[] { PanelTheme.Light, PanelTheme.Dark })
                {
                    var green = PanelTokens.Colours(theme)[PanelTokens.StatusPass];
                    var px = RibbonIcons.Pixels(icon, size, theme);
                    Assert.DoesNotContain(Enumerable.Range(0, size * size), i => px[i * 4 + 3] > 0 && new Rgb(px[i * 4], px[i * 4 + 1], px[i * 4 + 2]) == green);
                }
            }
        Assert.All(RibbonIcons.Shapes.Values.SelectMany(s => s.Strokes), s => Assert.Contains(s.Ink, new[] { PanelTokens.Text, PanelTokens.Accent }));
    }

    [Fact]
    public void Every_stroke_stays_on_the_grid_with_a_margin_outlines_at_one_weight_ticks_and_dots_half_again()
    {
        foreach (var shape in RibbonIcons.Shapes.Values)
            foreach (var stroke in shape.Strokes)
            {
                Assert.NotEmpty(stroke.Points);
                Assert.All(stroke.Points, p => { Assert.InRange(p.X, 1.5, 14.5); Assert.InRange(p.Y, 1.5, 14.5); });
                // review round 1: outlines and lines exactly 1; only a tick (the accent check of Check project and Mark
                // facts) or a dot is 1.5
                var tick = stroke.Ink == PanelTokens.Accent && stroke.Points.Count == 3 &&
                           (shape.Name == RibbonIcons.CheckProject || shape.Name == RibbonIcons.MarkFacts);
                var dot = stroke.Points.Count == 1;
                Assert.True(stroke.Weight == (tick || dot ? 1.5 : 1), $"{shape.Name}: a {(tick ? "tick" : dot ? "dot" : "line")} of weight {stroke.Weight}");
            }
        Assert.Equal(1, RibbonIcons.StrokePx(16));
        Assert.Equal(2, RibbonIcons.StrokePx(32));
        Assert.Throws<ArgumentOutOfRangeException>(() => RibbonIcons.StrokePx(24));
        Assert.Throws<ArgumentOutOfRangeException>(() => RibbonIcons.Png("no_such_icon", 16, PanelTheme.Light));
    }

    [Fact]
    public void Every_icon_ink_stands_out_on_revit_s_panels_in_both_themes()
    {
        // WCAG 1.4.11 (a graphic at least 3:1), on the pane and a card, the token surfaces nearest Revit's ribbon
        foreach (var theme in new[] { PanelTheme.Light, PanelTheme.Dark })
        {
            var c = PanelTokens.Colours(theme);
            foreach (var ink in new[] { PanelTokens.Text, PanelTokens.Accent })
                foreach (var on in new[] { PanelTokens.BgPane, PanelTokens.BgSurface })
                    Assert.True(PanelTokens.Contrast(c[ink], c[on]) >= 3, $"{theme} {ink} on {on}");
        }
    }

    [Fact]
    public void The_png_crc_is_iso_3309_s()
    {
        // the standard check value of CRC-32: "123456789" gives CBF43926
        Assert.Equal(0xCBF43926u, RibbonIcons.Crc32("123456789"u8));
    }

    private static bool Between(Rgb c, Rgb a, Rgb b)
    {
        static bool In(byte v, byte x, byte y) => v >= Math.Min(x, y) && v <= Math.Max(x, y);
        return In(c.R, a.R, b.R) && In(c.G, a.G, b.G) && In(c.B, a.B, b.B);
    }

    /// <summary>A PNG read back, checking what a viewer checks: the signature, every chunk's CRC, an RGBA 8-bit header,
    /// rows with no filter.</summary>
    private static (int W, int H, byte[] Rgba) Decode(byte[] png)
    {
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png[..8]);
        int at = 8, w = 0, h = 0;
        using var idat = new MemoryStream();
        var types = new List<string>();
        while (at < png.Length)
        {
            var len = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at));
            var type = System.Text.Encoding.ASCII.GetString(png, at + 4, 4);
            var data = png.AsSpan(at + 8, len);
            Assert.Equal(BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(at + 8 + len)), RibbonIcons.Crc32(png.AsSpan(at + 4, len + 4)));
            types.Add(type);
            if (type == "IHDR")
            {
                w = BinaryPrimitives.ReadInt32BigEndian(data);
                h = BinaryPrimitives.ReadInt32BigEndian(data[4..]);
                Assert.Equal(8, data[8]);
                Assert.Equal(6, data[9]);
            }
            else if (type == "IDAT")
                idat.Write(data);
            at += 12 + len;
        }
        Assert.Equal("IHDR", types[0]);
        Assert.Equal("IEND", types[^1]);
        idat.Position = 0;
        using var z = new ZLibStream(idat, CompressionMode.Decompress);
        using var raw = new MemoryStream();
        z.CopyTo(raw);
        var rows = raw.ToArray();
        Assert.Equal(h * (1 + w * 4), rows.Length);
        var rgba = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
        {
            Assert.Equal(0, rows[y * (1 + w * 4)]);
            Array.Copy(rows, y * (1 + w * 4) + 1, rgba, y * w * 4, w * 4);
        }
        return (w, h, rgba);
    }
}
