using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Gordium.Revit.Reading;

namespace Gordium.Revit.PaneRenders;

/// <summary>
/// The Gordium tab as an architect sees it (GOD-30, the pane design pass's ribbon), drawn off Revit: its panels from
/// <see cref="RibbonPlan"/> in order, each button's 32 px icon, and Check's badge in each state (<see cref="RibbonBadge"/>)
/// with the tooltip it carries. Revit draws the real ribbon; this picture is for the PR's before and after and checks
/// what the plan and the badge say: one Gordium panel in work order (Project details, Check, Export), the badge leading
/// with the fails, never a review count as a bare number, never the pass green.
/// </summary>
internal static class RibbonRender
{
    private static readonly DateTime At = new(2026, 12, 20, 21, 24, 0);

    /// <summary>The badge's states drawn, with the tooltip each says: a fail, reviews alone, a stale check, a pass.</summary>
    private static IEnumerable<(string Name, BadgeState Badge)> States()
    {
        var fails = RibbonBadge.Of(Model(("door", "does_not_comply"), ("stair", "does_not_comply"), ("exit", "needs_review"), ("sign", "needs_review"),
                                         ("rail", "needs_review"), ("guard", "complies")), At);
        var reviews = RibbonBadge.Of(Model(("exit", "needs_review"), ("sign", "needs_review"), ("guard", "complies")), At);
        var stale = RibbonBadge.Of(ResultRows.Stale(Model(("door", "does_not_comply")), At), At);
        var pass = RibbonBadge.Of(Model(("guard", "complies"), ("ramp", "not_applicable")), At);
        yield return ("Fails", fails);
        yield return ("Only reviews", reviews);
        yield return ("Model changed", stale);
        yield return ("Nothing open", pass);
    }

    /// <summary>A small answer, one item a rule, its state the worst of them (as the tests' UxAnswers builds one).</summary>
    private static ResultModel Model(params (string Rule, string Status)[] items)
    {
        var rows = items.Select(i => new System.Text.Json.Nodes.JsonObject
        {
            ["id"] = i.Rule, ["rule"] = i.Rule, ["name"] = i.Rule, ["group"] = "law", ["status"] = i.Status, ["reason"] = "r",
            ["objects"] = new System.Text.Json.Nodes.JsonArray(),
        }).ToList();
        var groups = rows.GroupBy(i => (string)i["status"]! switch { "does_not_comply" => "fails", "complies" or "not_applicable" => "complies", _ => "review" })
            .Select(g => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject
            {
                ["key"] = g.Key, ["title"] = g.Key,
                ["items"] = new System.Text.Json.Nodes.JsonArray(g.Select(i => (System.Text.Json.Nodes.JsonNode)(string)i["id"]!).ToArray()),
                ["causes"] = new System.Text.Json.Nodes.JsonArray(),
            }).ToArray();
        var state = items.Any(i => i.Status == "does_not_comply") ? "does_not_comply" : items.Any(i => i.Status == "needs_review") ? "needs_review" : "complies";
        var result = new System.Text.Json.Nodes.JsonObject
        {
            ["view"] = new System.Text.Json.Nodes.JsonObject
            {
                ["items"] = new System.Text.Json.Nodes.JsonArray(rows.Select(r => (System.Text.Json.Nodes.JsonNode)r).ToArray()), ["summary"] = "s", ["state"] = state,
                ["groups"] = new System.Text.Json.Nodes.JsonArray(groups),
            },
            ["report_error"] = null,
        };
        var about = new Gordium.Worker.WorkerAbout("1.3", "gordium.site/1", new string('f', 64), new Dictionary<string, string>());
        // the worker's own reader (internal to it, as Program.Load reaches it)
        var answer = (Gordium.Worker.CheckResult)typeof(Gordium.Worker.CheckResult).GetMethod("Parse", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .Invoke(null, [new Gordium.Worker.WorkerAnswer(System.Text.Json.JsonDocument.Parse(result.ToJsonString()).RootElement, about)])!;
        return ResultRows.Build(answer, null, [], null);
    }

    internal static void Draw(string outDir, bool dark, Action<bool, string> check)
    {
        var theme = dark ? PanelTheme.Dark : PanelTheme.Light;
        var ink = new SolidColorBrush(dark ? Color.FromRgb(0xEE, 0xEE, 0xEE) : Color.FromRgb(0x1E, 0x1E, 0x1E));
        var muted = new SolidColorBrush(dark ? Color.FromRgb(0xB0, 0xB0, 0xB0) : Color.FromRgb(0x66, 0x66, 0x66));
        var root = new StackPanel { Background = new SolidColorBrush(dark ? Color.FromRgb(0x3B, 0x44, 0x53) : Color.FromRgb(0xF3, 0xF3, 0xF3)), Width = 560 };
        var tab = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8) };
        var panels = RibbonPlan.Panels(trial: false);
        check(panels.Select(p => p.Name).SequenceEqual(["Gordium", "Help"]), "ribbon: one Gordium panel, then Help");
        check(panels[0].Buttons.Select(b => b.Id).SequenceEqual([RibbonPlan.MarkFacts, RibbonPlan.CheckProject]) && panels[0].Pulldown?.Id == RibbonPlan.ExportMenu,
              "ribbon: Project details, Check, then Export, in work order on the Gordium panel");
        var first = States().First().Badge;
        foreach (var p in panels)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var b in p.Buttons)
                row.Children.Add(Button(b.Id == RibbonPlan.CheckProject ? RibbonBadge.Png(first, 32, theme) : RibbonIcons.Png(b.Icon, 32, theme), b.Name, ink));
            foreach (var b in p.Small)
                row.Children.Add(Button(RibbonIcons.Png(b.Icon, 16, theme), b.Name, ink, small: true));
            if (p.Pulldown is { } menu)
                row.Children.Add(Button(RibbonIcons.Png(menu.Icon, 32, theme), menu.Text + " ▾", ink));
            var panel = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
            panel.Children.Add(row);
            panel.Children.Add(new TextBlock { Text = p.Name, Foreground = muted, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) });
            tab.Children.Add(new Border { Child = panel, BorderBrush = muted, BorderThickness = new Thickness(0, 0, 1, 0), Margin = new Thickness(0, 0, 12, 0) });
        }
        root.Children.Add(tab);
        root.Children.Add(new TextBlock { Text = "Check's badge and tooltip", FontWeight = FontWeights.SemiBold, Foreground = ink, Margin = new Thickness(8, 8, 8, 4) });
        foreach (var (name, badge) in States())
        {
            var line = new DockPanel { Margin = new Thickness(8, 4, 8, 4) };
            var icon = Image(RibbonBadge.Png(badge, 32, theme), 64);
            DockPanel.SetDock(icon, Dock.Left);
            line.Children.Add(icon);
            var words = new StackPanel { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, Foreground = ink, FontSize = 12 });
            words.Children.Add(new TextBlock { Text = badge.ToolTip, Foreground = ink, FontSize = 12, TextWrapping = TextWrapping.Wrap });
            line.Children.Add(words);
            root.Children.Add(line);
            // never the pass green, never a review count as a number (the tooltip says it)
            var px = RibbonBadge.Pixels(badge, 32, theme);
            var green = PanelTokens.Colours(theme)[PanelTokens.StatusPass];
            check(!Enumerable.Range(0, 32 * 32).Any(i => px[i * 4 + 3] == 255 && new Rgb(px[i * 4], px[i * 4 + 1], px[i * 4 + 2]) == green),
                  $"ribbon {name}: no pass green on the badge");
            check(badge.Kind != BadgeKind.Counts || badge.Fails > 0 || px.SequenceEqual(RibbonBadge.Pixels(new BadgeState(BadgeKind.Unclear, 0, 0, ""), 32, theme)),
                  $"ribbon {name}: reviews alone are an amber ?, never a number");
        }
        check(first.ToolTip.StartsWith("Last check 21:24: does not comply. 2 rules fail;", StringComparison.Ordinal), $"ribbon: the tooltip leads with the verdict and the fails ({first.ToolTip})");
        root.Measure(new Size(560, double.PositiveInfinity));
        root.Arrange(new Rect(root.DesiredSize));
        Program.Render(root, Path.Combine(outDir, $"50_ribbon_badge{(dark ? "_dark" : "")}.png"));
    }

    private static FrameworkElement Button(byte[] png, string words, Brush ink, bool small = false)
    {
        var b = new StackPanel { Width = small ? 64 : 76, Margin = new Thickness(2, 0, 2, 0) };
        b.Children.Add(Image(png, small ? 16 : 32));
        b.Children.Add(new TextBlock { Text = words, Foreground = ink, FontSize = 11, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
        return b;
    }

    private static Image Image(byte[] png, double size)
    {
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.StreamSource = new MemoryStream(png);
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.EndInit();
        var img = new Image { Source = bmp, Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.NearestNeighbor);
        return img;
    }
}
