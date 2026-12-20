using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using Gordium.Revit.Reading;

namespace GordiumDocs;

/// <summary>Gordium's own look (its colour and type tokens and its restyled controls, copied in gordium_look/) and the small
/// pieces the pane is made of. Light only (Luke, 2026-12-19). No colour or font is written here but by its token.</summary>
internal static class Look
{
    internal const string Body = "type.body", Caption = "type.caption", Title = "type.title", Question = "type.question";

    internal static void Apply(FrameworkElement root)
    {
        var colours = new ResourceDictionary();
        foreach (var (name, rgb) in PanelTokens.Colours(PanelTheme.Light))
            colours[name] = Brush(Color.FromRgb(rgb.R, rgb.G, rgb.B));
        var type = new ResourceDictionary();
        foreach (var t in PanelTokens.Type)
        {
            var style = new Style(typeof(TextBlock));
            style.Setters.Add(new Setter(TextBlock.FontSizeProperty, t.Size));
            style.Setters.Add(new Setter(TextBlock.FontWeightProperty, t.SemiBold ? FontWeights.SemiBold : FontWeights.Normal));
            style.Setters.Add(new Setter(TextBlock.FontFamilyProperty, new FontFamily(t.Family)));
            type[t.Name] = style;
            type[t.Name + ".family"] = new FontFamily(t.Family);
            type[t.Name + ".size"] = t.Size;
        }
        using var s = typeof(Look).Assembly.GetManifestResourceStream("GordiumDocs.PanelStyles.xaml")
                      ?? throw new InvalidOperationException("PanelStyles.xaml isn't built in");
        var merged = root.Resources.MergedDictionaries;
        merged.Clear();
        merged.Add(colours);
        merged.Add(type);
        merged.Add((ResourceDictionary)XamlReader.Load(s));
        TextOptions.SetTextFormattingMode(root, TextFormattingMode.Display);
    }

    internal static SolidColorBrush Brush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    internal static string Hex(string token) => PanelTokens.Colours(PanelTheme.Light)[token] is var c ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : "";

    internal static TextBlock Words(string text, string token = Body, string ink = PanelTokens.Text, double top = 0, bool wrap = true)
    {
        var t = new TextBlock
        {
            Text = text, Margin = new Thickness(0, top, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
        };
        t.SetResourceReference(FrameworkElement.StyleProperty, token);
        t.SetResourceReference(TextBlock.ForegroundProperty, ink);
        if (!wrap)
            t.ToolTip = text;
        return t;
    }

    internal static TextBlock Muted(string text, double top = 0, bool wrap = true) => Words(text, Caption, PanelTokens.TextMuted, top, wrap);

    internal static TextBlock Bold(this TextBlock t)
    {
        t.FontWeight = FontWeights.SemiBold;
        return t;
    }

    /// <summary>A status's mark. The pencil is drawn at its own weight: bold, it fills in.</summary>
    internal static TextBlock Mark(string mark, string ink)
    {
        var t = Words(mark, Body, ink);
        if (mark != "✎")
            return t.Bold();
        (t.FontFamily, t.FontSize, t.FontWeight) = (new FontFamily("Segoe UI Symbol"), 15, FontWeights.Normal);
        TextOptions.SetTextFormattingMode(t, TextFormattingMode.Ideal);
        return t;
    }

    internal static Border Card(UIElement content, double top = 4)
    {
        var b = new Border
        {
            Child = content, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, top, 0, 0),
        };
        b.SetResourceReference(Border.BackgroundProperty, PanelTokens.BgSurface);
        b.SetResourceReference(Border.BorderBrushProperty, PanelTokens.Line);
        return b;
    }

    /// <summary>A problem said in a box in the review colour, as Set up says one.</summary>
    internal static Border Banner(string words, double top)
    {
        var b = new Border
        {
            Child = Words(words), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, top, 0, 0),
        };
        b.SetResourceReference(Border.BackgroundProperty, PanelTokens.StatusReviewFill);
        b.SetResourceReference(Border.BorderBrushProperty, PanelTokens.StatusReview);
        return b;
    }

    /// <summary>A choice already made, as a chosen side or filter looks: the selected fill, edged in the accent.</summary>
    internal static Border Tag(string words)
    {
        var b = new Border
        {
            Child = Words(words, Caption, wrap: false), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8, 0, 8, 1), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
        };
        b.SetResourceReference(Border.BackgroundProperty, PanelTokens.BgSelected);
        b.SetResourceReference(Border.BorderBrushProperty, PanelTokens.Accent);
        return b;
    }

    /// <summary>The header's one line for an answer out of date: pinned, on the surface, in the text colour (Gordium's stale strip).</summary>
    internal static Border Strip(string words)
    {
        var b = new Border
        {
            Child = Words("◷  " + words, Caption, wrap: false).Bold(), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 4, 0, 0),
        };
        b.SetResourceReference(Border.BackgroundProperty, PanelTokens.BgSurface);
        b.SetResourceReference(Border.BorderBrushProperty, PanelTokens.Line);
        return b;
    }

    internal static Button Button(string words, bool primary, Action click)
    {
        var b = new Button { Content = words, Padding = new Thickness(10, 2, 10, 2) };
        if (primary)
            b.SetResourceReference(FrameworkElement.StyleProperty, "button.primary");
        AutomationProperties.SetName(b, words);
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>Words that act, underlined in the accent ("Show", "Open").</summary>
    internal static Button Link(string words, string name, Action click)
    {
        var t = Words(words, Caption, PanelTokens.Accent);
        t.TextDecorations = TextDecorations.Underline;
        var b = new Button { Content = t, Padding = new Thickness(2, 0, 2, 0), BorderThickness = new Thickness(0), Background = Brushes.Transparent,
                             Cursor = System.Windows.Input.Cursors.Hand, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>A label on the left and what it says on the right, as a row of a card.</summary>
    internal static DockPanel Row(string label, UIElement value, double top = 4)
    {
        var l = Words(label, Body, PanelTokens.TextMuted, wrap: false);
        l.Margin = new Thickness(0, 0, 8, 0);
        var row = new DockPanel { Margin = new Thickness(0, top, 0, 0), LastChildFill = true, MinHeight = 18 };
        DockPanel.SetDock(l, Dock.Left);
        if (value is FrameworkElement v)
            v.HorizontalAlignment = HorizontalAlignment.Right;
        row.Children.Add(l);
        row.Children.Add(value);
        return row;
    }

    /// <summary>A filter's mark, edge and words' ink: Gordium's one status palette (Hue), colour and icon always together.</summary>
    internal static (string Mark, string Edge, string Ink) Filter(string key) => key switch
    {
        "fail" => ("✕", PanelTokens.TreeFail, PanelTokens.TreeFailInk),
        "needs_input" => ("?", PanelTokens.TreeNeeds, PanelTokens.TreeNeedsInk),
        "architect_review" => ("✎", PanelTokens.TreeByHand, PanelTokens.TreeByHandInk),
        "pass" => ("✓", PanelTokens.TreePass, PanelTokens.TreePassInk),
        _ => ("–", PanelTokens.StatusNa, PanelTokens.StatusNa),
    };

    /// <summary>A group's square in its legend colour: filled once approved; outlined in it, lighter, while only suggested.</summary>
    internal static Border Swatch(string hex, bool approved)
    {
        var c = (Color)ColorConverter.ConvertFromString(hex);
        var b = new Border
        {
            Width = 13, Height = 13, CornerRadius = new CornerRadius(3), VerticalAlignment = VerticalAlignment.Center,
            BorderThickness = new Thickness(1.5), Margin = new Thickness(0, 0, 6, 0),
            Background = Brush(approved ? c : Color.FromArgb(0x70, c.R, c.G, c.B)),
            BorderBrush = Brush(Color.FromRgb((byte)(c.R * 0.7), (byte)(c.G * 0.7), (byte)(c.B * 0.7))),
        };
        return b;
    }
}
