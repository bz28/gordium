using Gordium.Revit.Reading;
using W = System.Windows;
using C = System.Windows.Controls;

namespace Gordium.Revit.Addin;

/// <summary>The small pieces the code books and Rooms &amp; marks screens draw with (GOD-21), in the panel's tokens: the
/// same look as the Setup form's own (words, muted lines, overlines, a source chip), kept here so those screens touch
/// no shared file.</summary>
internal static class StepBits
{
    internal const string BodyType = "type.body";
    internal const string Caption = "type.caption";

    internal static C.TextBlock Words(string text, string token, bool semibold = false, bool wrap = false, double top = 0)
    {
        var t = EntryView.Typed(new C.TextBlock { Text = text, Margin = new W.Thickness(0, top, 0, 0) }, token);
        if (semibold)
            t.FontWeight = W.FontWeights.SemiBold;
        if (wrap)
            t.TextWrapping = W.TextWrapping.Wrap;
        return t;
    }

    internal static C.TextBlock Muted(string text, double top = 0, double bottom = 0, bool wrap = true)
    {
        var t = EntryView.Muted(text, top, bottom);
        t.TextWrapping = wrap ? W.TextWrapping.Wrap : W.TextWrapping.NoWrap;
        return t;
    }

    internal static C.TextBlock Overline(string text, double top)
    {
        var t = EntryView.Ink(Words(text, "type.overline", top: top), PanelTokens.TextMuted);
        t.Margin = new W.Thickness(0, top, 0, 2);
        return t;
    }

    internal static C.TextBlock Tip(string words) => new() { Text = words, TextWrapping = W.TextWrapping.Wrap, MaxWidth = 360 };

    internal static C.Button Button(string words, bool primary, string tip)
    {
        var b = new C.Button { Content = words, Padding = new W.Thickness(10, 2, 10, 2), ToolTip = tip, Margin = new W.Thickness(0, 2, 0, 2) };
        if (primary)
            b.SetResourceReference(W.FrameworkElement.StyleProperty, "button.primary");
        W.Automation.AutomationProperties.SetName(b, words);
        return b;
    }

    /// <summary>A small grey pill saying where an answer came from ("bed drawn", "room name").</summary>
    internal static C.Border Chip(string words, string tag)
    {
        var t = Words(words, Caption);
        EntryView.Ink(t, PanelTokens.TextMuted);
        var b = new C.Border
        {
            Child = t, CornerRadius = new W.CornerRadius(8), BorderThickness = new W.Thickness(1),
            Padding = new W.Thickness(7, 0, 7, 1), VerticalAlignment = W.VerticalAlignment.Center, Tag = tag,
        };
        b.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgHover);
        b.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.Line);
        W.Automation.AutomationProperties.SetName(b, words);
        return b;
    }

    /// <summary>A review-coloured banner with its glyph (a fact said plainly, never a pass colour).</summary>
    internal static C.Border Banner(string words, double top)
    {
        var glyph = PanelLook.Glyph(PanelStatus.Review, 16);
        glyph.Margin = new W.Thickness(0, 1, 6, 0);
        glyph.VerticalAlignment = W.VerticalAlignment.Top;
        var line = new C.DockPanel { LastChildFill = true };
        C.DockPanel.SetDock(glyph, C.Dock.Left);
        line.Children.Add(glyph);
        line.Children.Add(Words(words, Caption, wrap: true));
        var b = new C.Border
        {
            Child = line, BorderThickness = new W.Thickness(1), CornerRadius = new W.CornerRadius(4),
            Padding = new W.Thickness(8, 5, 8, 5), Margin = new W.Thickness(0, top, 0, 0),
        };
        b.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.StatusReviewFill);
        b.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.StatusReview);
        return b;
    }

    /// <summary>A link in the accent colour (a plain button with no chrome).</summary>
    internal static C.TextBlock Link(string words, Action click, string tag)
    {
        var link = new W.Documents.Hyperlink(new W.Documents.Run(words));
        link.SetResourceReference(W.Documents.TextElement.ForegroundProperty, PanelTokens.Accent);
        link.Click += (_, _) => click();
        var t = EntryView.Typed(new C.TextBlock { Tag = tag, TextWrapping = W.TextWrapping.Wrap }, BodyType);
        t.Inlines.Add(link);
        W.Automation.AutomationProperties.SetName(t, words);
        return t;
    }
}
