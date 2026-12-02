using Gordium.Revit.Reading;
using W = System.Windows;
using C = System.Windows.Controls;
using I = System.Windows.Input;
using M = System.Windows.Media;
using S = System.Windows.Shapes;

namespace Gordium.Revit.Addin;

// The results by chapter as the pane draws them (Ben's GOD-5 and GOD-6, 2026-12-01; the entries and every decision in
// them are ChapterView's and ResultViewList's, tested in Gordium.Revit.Reading.Tests): a code's heading, a box per
// chapter with its counts (a click on it opens its clauses), each clause's number, heading and glyph on its right (a
// click opens its detail: the plain description, the code's words with where they are, what settles it; its rows
// follow as the list's own rows), the chapters not checked, and the Gordium logo at the foot. Every colour a token,
// every status its glyph and its words.

/// <summary>A code's heading in the chapters view.</summary>
internal sealed class CodeBookItem(IListHost host, CodeBookEntry entry) : ListItem(host)
{
    internal CodeBookEntry Entry { get; } = entry;

    internal override string? Spoken => ResultViewList.Spoken(Entry);
}

/// <summary>A chapter's box.</summary>
internal sealed class ChapterItem(IListHost host, ChapterEntry entry) : ListItem(host)
{
    internal ChapterEntry Entry { get; } = entry;

    internal override string? Spoken => ResultViewList.Spoken(Entry);
}

/// <summary>One clause of an open chapter.</summary>
internal sealed class ClauseItem(IListHost host, ClauseEntry entry) : ListItem(host)
{
    internal ClauseEntry Entry { get; } = entry;

    internal override string? Spoken => ResultViewList.Spoken(Entry);

    internal override string? Tip => ResultViewList.Tip(Entry);
}

/// <summary>An open clause's detail.</summary>
internal sealed class ClauseDetailItem(IListHost host, ClauseDetailEntry entry) : ListItem(host)
{
    internal ClauseDetailEntry Entry { get; } = entry;

    internal override string? Spoken => ResultViewList.Spoken(Entry);
}

/// <summary>"Show all N results" under an open clause.</summary>
internal sealed class ClauseMoreItem(IListHost host, ClauseMoreEntry entry) : ListItem(host)
{
    internal ClauseMoreEntry Entry { get; } = entry;

    internal override string? Spoken => ResultViewList.Spoken(Entry);
}

/// <summary>The foot of an open chapter (its parts not checked).</summary>
internal sealed class ChapterEndItem(IListHost host, ChapterEndEntry entry) : ListItem(host)
{
    internal ChapterEndEntry Entry { get; } = entry;

    internal override string? Spoken => ResultViewList.Spoken(Entry);
}

/// <summary>A code's chapters not checked by Gordium yet.</summary>
internal sealed class NotCheckedItem(IListHost host, NotCheckedEntry entry) : ListItem(host)
{
    internal NotCheckedEntry Entry { get; } = entry;

    internal override string? Spoken => ResultViewList.Spoken(Entry);
}

/// <summary>The Gordium logo at the foot of the chapters.</summary>
internal sealed class LogoItem(IListHost host) : ListItem(host);

internal static class ChapterEntries
{
    private const string Body = "type.body";
    private const string Caption = "type.caption";

    /// <summary>The logo's tag (the renders leave it out of their colour checks: the logo's slate is the brand's, not a
    /// verdict's).</summary>
    internal const string LogoTag = "pane.logo";

    /// <summary>The tag of a chapter's box (the renders find them by it).</summary>
    internal const string ChapterTag = "pane.chapter";

    /// <summary>The tag of a clause's line (the renders find them by it).</summary>
    internal const string ClauseTag = "pane.clause";

    /// <summary>The tag of an open clause's detail (the renders find it by it).</summary>
    internal const string ClauseDetailTag = "pane.clause.detail";

    /// <summary>The tag of a code's quiet lines (chapters not checked, chapters in sets turned off).</summary>
    internal const string NotCheckedTag = "pane.not_checked";

    private static C.TextBlock Typed(C.TextBlock t, string token) => EntryView.Typed(t, token);

    private static C.TextBlock Ink(C.TextBlock t, string token) => EntryView.Ink(t, token);

    private static C.TextBlock Muted(string text, double top = 0, double bottom = 0) => EntryView.Muted(text, top, bottom);

    /// <summary>A click anywhere on <paramref name="e"/> opens or folds <paramref name="key"/>.</summary>
    private static void Opens(W.FrameworkElement e, IListHost host, string key)
    {
        e.Cursor = I.Cursors.Hand;
        e.MouseLeftButtonDown += (_, a) =>
        {
            a.Handled = true;
            host.ToggleOpen(key);
        };
    }

    private static S.Path Chevron(bool open)
    {
        var chevron = new S.Path
        {
            Width = 10, Height = 10, Margin = new W.Thickness(0, 4, 6, 0), VerticalAlignment = W.VerticalAlignment.Top,
            Data = M.Geometry.Parse(open ? "M 2,3.5 L 5,6.5 L 8,3.5" : "M 3.5,2 L 6.5,5 L 3.5,8"),
            StrokeThickness = 1.5, StrokeStartLineCap = M.PenLineCap.Round, StrokeEndLineCap = M.PenLineCap.Round,
        };
        chevron.SetResourceReference(S.Shape.StrokeProperty, PanelTokens.TextMuted);
        C.DockPanel.SetDock(chevron, C.Dock.Left);
        return chevron;
    }

    /// <summary>A code's name, and which code governs and why (the law's quoted words on hover).</summary>
    internal static W.UIElement Book(CodeBookItem item)
    {
        var b = item.Entry.Book;
        var box = new C.StackPanel { Margin = new W.Thickness(0, 12, 0, 2) };
        box.Children.Add(Typed(new C.TextBlock { Text = b.Document, TextWrapping = W.TextWrapping.Wrap }, "type.title"));
        if (b.Note is { } note)
            box.Children.Add(Muted(note, top: 2));
        return box;
    }

    /// <summary>A chapter's box: the chevron, its name and title, its counts on the right as glyphs and numbers (stale:
    /// the counts in words, the past tense, no verdict's glyph); a click opens or folds its clauses.</summary>
    internal static W.UIElement Chapter(ChapterItem item)
    {
        var e = item.Entry;
        var ch = e.Chapter;
        var card = new C.Border
        {
            BorderThickness = new W.Thickness(1), CornerRadius = new W.CornerRadius(6), Padding = new W.Thickness(8, 8, 10, 8),
            Margin = new W.Thickness(0, 6, 0, 0), Tag = ChapterTag,
        };
        card.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgSurface);
        card.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.Line);
        var line = new C.DockPanel();
        line.Children.Add(Chevron(e.Open));
        if (!e.Stale)
        {
            var counts = new C.StackPanel { Orientation = C.Orientation.Horizontal, VerticalAlignment = W.VerticalAlignment.Top, Margin = new W.Thickness(8, 2, 0, 0) };
            foreach (var (status, n) in ch.Glyphs)
            {
                var g = PanelLook.Glyph(status, 13);
                g.Margin = new W.Thickness(counts.Children.Count == 0 ? 0 : 8, 0, 3, 0);
                counts.Children.Add(g);
                counts.Children.Add(Typed(new C.TextBlock { Text = n.ToString(System.Globalization.CultureInfo.InvariantCulture), VerticalAlignment = W.VerticalAlignment.Center }, "type.figure"));
            }
            if (counts.Children.Count == 0)                         // every clause in it doesn't apply: said quietly
                counts.Children.Add(Muted("Doesn't apply"));
            counts.ToolTip = ch.CountWords(stale: false);
            C.DockPanel.SetDock(counts, C.Dock.Right);
            line.Children.Add(counts);
        }
        var words = new C.StackPanel();
        words.Children.Add(Typed(new C.TextBlock { Text = ch.Name, TextWrapping = W.TextWrapping.Wrap }, "type.title"));
        if (ch.Sub is { } sub)
            words.Children.Add(Ink(Typed(new C.TextBlock { Text = sub, TextTrimming = W.TextTrimming.CharacterEllipsis, ToolTip = sub }, Caption), PanelTokens.TextMuted));
        if (e.Stale)
            words.Children.Add(Muted(ch.CountWords(stale: true), top: 2));
        if (ch.Note is { } boxNote)                                // never read as the whole chapter checked
            words.Children.Add(Muted(boxNote, top: 2));
        line.Children.Add(words);
        card.Child = line;
        Opens(card, item.Host, e.Key);
        return card;
    }

    /// <summary>A clause: its number and the code's heading, its glyph on the right (met as stated and doesn't apply
    /// said under it too); a click opens or folds its detail.</summary>
    internal static W.UIElement Clause(ClauseItem item)
    {
        var e = item.Entry;
        var c = e.Clause;
        var line = new C.DockPanel { Margin = new W.Thickness(14, 0, 0, 0), Tag = ClauseTag };
        line.SetResourceReference(C.Panel.BackgroundProperty, PanelTokens.BgPane);     // the whole line takes the click
        var rule = new C.Border { Width = 2, Margin = new W.Thickness(0, 0, 8, 0) };    // the chapter's clauses, one beside the other
        rule.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.Line);
        C.DockPanel.SetDock(rule, C.Dock.Left);
        line.Children.Add(rule);
        var glyph = PanelLook.Glyph(e.Status, 14);
        glyph.Margin = new W.Thickness(8, 6, 2, 0);
        glyph.VerticalAlignment = W.VerticalAlignment.Top;
        glyph.ToolTip = ResultViewList.ClauseWords(c, e.Status);
        C.DockPanel.SetDock(glyph, C.Dock.Right);
        line.Children.Add(glyph);
        line.Children.Add(Chevron(e.Open));
        var words = new C.StackPanel { Margin = new W.Thickness(0, 4, 0, 4) };
        var title = new C.TextBlock { TextWrapping = W.TextWrapping.Wrap };
        if (c.Number is { } number)
            title.Inlines.Add(new W.Documents.Run(number + " ") { FontWeight = W.FontWeights.SemiBold });
        title.Inlines.Add(new W.Documents.Run(c.Heading));
        words.Children.Add(Typed(title, Body));
        if (e.Status is PanelStatus.MetAsStated or PanelStatus.NotApplicable)
            words.Children.Add(Muted(ResultViewList.ClauseWords(c, e.Status)));
        line.Children.Add(words);
        Opens(line, item.Host, e.Key);
        return line;
    }

    /// <summary>An open clause's detail: the short plain description, the code's exact words with where they are (the
    /// source is a PDF: no link), and what settles it when it needs review; the clause's rows follow (what the design
    /// did, each as the list's own row: its figures against the limit, its Show and its detail).</summary>
    internal static W.UIElement Detail(ClauseDetailItem item)
    {
        var c = item.Entry.Clause;
        var card = new C.Border
        {
            BorderThickness = new W.Thickness(1), CornerRadius = new W.CornerRadius(4), Padding = new W.Thickness(10, 8, 10, 8),
            Margin = new W.Thickness(24, 2, 0, 6), Tag = ClauseDetailTag,
        };
        card.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgSurface);
        card.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.Line);
        var box = new C.StackPanel();
        foreach (var about in c.About)
            box.Children.Add(Typed(new C.TextBlock { Text = about, TextWrapping = W.TextWrapping.Wrap, Margin = new W.Thickness(0, 0, 0, 2) }, Body));
        foreach (var q in c.Quotes)
        {
            box.Children.Add(Typed(new C.TextBlock
            {
                Text = $"“{q.Text}”", TextWrapping = W.TextWrapping.Wrap, FontStyle = W.FontStyles.Italic, Margin = new W.Thickness(0, 6, 0, 0),
            }, "type.quote"));
            if (q.Where is { } where)
                box.Children.Add(Muted(where, top: 2));
        }
        if (c.Settles is { } settles)
        {
            box.Children.Add(Ink(Typed(new C.TextBlock { Text = "WHAT SETTLES IT", Margin = new W.Thickness(0, 10, 0, 0) }, "type.overline"), PanelTokens.TextMuted));
            box.Children.Add(Typed(new C.TextBlock { Text = settles, TextWrapping = W.TextWrapping.Wrap, Margin = new W.Thickness(0, 2, 0, 0) }, Body));
        }
        var rows = c.Rows.Count;
        box.Children.Add(Ink(Typed(new C.TextBlock
        {
            Text = rows == 1 ? "WHAT THE DESIGN DID" : $"WHAT THE DESIGN DID · {rows} RESULTS", Margin = new W.Thickness(0, 10, 0, 0),
        }, "type.overline"), PanelTokens.TextMuted));
        card.Child = box;
        return card;
    }

    /// <summary>"Show all 60 results" or "Show fewer".</summary>
    internal static W.UIElement More(ClauseMoreItem item)
    {
        var e = item.Entry;
        var link = CauseCardsView.Link(e.Open ? "Show fewer" : $"Show {e.Hidden} more {(e.Hidden == 1 ? "result" : "results")}",
                                       () => item.Host.ToggleOpen(e.Key));
        link.Margin = new W.Thickness(24, 0, 0, 6);
        link.Focusable = false;                                    // the list item is the keyboard's stop
        return link;
    }

    /// <summary>The foot of an open chapter: the parts of it Gordium has no rules for yet, or a little space.</summary>
    internal static W.UIElement End(ChapterEndItem item)
    {
        if (item.Entry.Gaps is not { } gaps)
            return new C.Border { Height = 4 };
        var words = Muted(gaps, top: 4, bottom: 4);
        words.Margin = new W.Thickness(24, 4, 0, 4);
        words.TextWrapping = W.TextWrapping.Wrap;
        return words;
    }

    /// <summary>A code's chapters not checked by Gordium yet: one quiet line, so nobody takes them for passed.</summary>
    internal static W.UIElement NotChecked(NotCheckedItem item)
    {
        var words = Muted(item.Entry.Words);
        words.Tag = NotCheckedTag;
        words.Margin = new W.Thickness(2, 10, 0, 2);
        words.TextWrapping = W.TextWrapping.Wrap;
        return words;
    }

    /// <summary>The Gordium logo: the knot of two squares (slate and sand, the ochre where they cross) and the name.</summary>
    internal static W.UIElement Logo()
    {
        var mark = new C.Canvas { Width = 44, Height = 44 };
        void Square(double x, double y, string token)
        {
            var r = new S.Rectangle { Width = 26, Height = 26, StrokeThickness = 5, RadiusX = 1, RadiusY = 1 };
            r.SetResourceReference(S.Shape.StrokeProperty, token);
            C.Canvas.SetLeft(r, x);
            C.Canvas.SetTop(r, y);
            mark.Children.Add(r);
        }
        Square(4, 4, PanelTokens.BrandSand);
        Square(14, 14, PanelTokens.BrandSlate);
        // the knot: where the sand square passes over the slate one, a short ochre stroke
        var cross = new S.Rectangle { Width = 5, Height = 9 };
        cross.SetResourceReference(S.Shape.FillProperty, PanelTokens.BrandOchre);
        C.Canvas.SetLeft(cross, 25);
        C.Canvas.SetTop(cross, 16);
        mark.Children.Add(cross);
        var box = new C.StackPanel { HorizontalAlignment = W.HorizontalAlignment.Center, Margin = new W.Thickness(0, 24, 0, 16), Tag = LogoTag };
        box.Children.Add(mark);
        var name = Typed(new C.TextBlock { Text = "G O R D I U M", HorizontalAlignment = W.HorizontalAlignment.Center, Margin = new W.Thickness(0, 6, 0, 0) }, "type.overline");
        Ink(name, PanelTokens.BrandSlate);
        box.Children.Add(name);
        box.IsHitTestVisible = false;
        W.Automation.AutomationProperties.SetName(box, "Gordium");
        return box;
    }
}
