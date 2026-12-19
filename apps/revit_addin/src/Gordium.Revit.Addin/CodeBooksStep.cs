using Gordium.Revit.Reading;
using Gordium.Worker;
using W = System.Windows;
using C = System.Windows.Controls;
using static Gordium.Revit.Addin.StepBits;

namespace Gordium.Revit.Addin;

/// <summary>
/// Setup's screen 2, "Which codes apply" (Linear GOD-21, Ben approved 2026-12-19). Every book Gordium checks at the place,
/// a tick each, ticked from the building's facts on screen 1 with a one-line reason (<see cref="CodeBookRows"/>: the
/// worker's own words for which buildings each law runs for, and the code that governs as GoverningCode says it); then the
/// books in force Gordium doesn't check yet, in grey. The architect may untick a book that applies: it is left out
/// (Gordium: Code books), and its rules say "left out by you, not checked", never pass. The one book ticked by hand is the
/// Building Code for a house the Residential Code covers (R101.2's exception, Gordium: Follows the Building Code). Every
/// choice is the draft's until the last screen saves. Replaces the old "Checks against" line, its Why / Change fold and
/// the Codes tab; the edition's choice moves here with it.
/// </summary>
internal sealed class CodeBooksStep(SetupScreen screen, SetupDraft draft, SetupHandlers handlers) : ISetupStep
{
    /// <summary>The tags the renders find the parts by.</summary>
    internal const string RowTag = "setup.book";
    internal const string TickTag = "setup.book_tick";
    internal const string LeftOutTag = "setup.book_left_out";
    internal const string NotYetTag = "setup.book_not_yet";
    internal const string OverrideTag = "setup.book_override";
    internal const string ReasonTag = "setup.book_reason";

    public string Name => "Code books";

    public string Question => CodeBookRows.Question;

    public string SummaryLine => CodeBookRows.Summary(CodeBookRows.Of(screen, draft));

    /// <summary>A book that applies left out by the architect: the summary asks for it to be looked at again before the
    /// next check (the design holds at needs review while it is out).</summary>
    public bool NeedsConfirm => CodeBookRows.Of(screen, draft).Any(r => r.SaysLeftOut);

    /// <summary>The control a click came from, kept so the form drawn again anchors on it (as SetupView.Used).</summary>
    internal W.FrameworkElement? Used { get; private set; }

    public W.UIElement Body()
    {
        var body = new C.StackPanel();
        body.Children.Add(Muted(CodeBookRows.Lead(screen), top: 0));
        // what the address decides, said plainly first: no place yet, an address Gordium can't place, no zoning here
        var said = screen.Place?.Problem ?? (screen.Place is { Zoning: false } p ? p.NoZoningWords : null) ?? screen.Place?.Why;
        if (said is not null)
            body.Children.Add(Banner(said, top: 8));
        if (screen.Codes is null)
        {
            if (screen.CodesProblem is not { } shown || shown != said)
                body.Children.Add(Muted(screen.CodesProblem is { } problem
                    ? "The list couldn't be made: " + problem
                    : "The list comes from Gordium's checker: it shows once the checker has started.", top: 10));
            return body;
        }
        var rows = CodeBookRows.Of(screen, draft);
        if (rows.Count > 0)
        {
            body.Children.Add(Overline(CodeBookRows.CheckedHeading, top: 12));
            foreach (var r in rows)
                body.Children.Add(Row(rows, r));
        }
        else
            body.Children.Add(Muted("Gordium checks none of the codes here yet: check them yourself.", top: 10));
        var notYet = CodeBookRows.NotYet(screen);
        if (notYet.Count > 0)
        {
            body.Children.Add(Overline(CodeBookRows.NotYetHeading, top: 14));
            foreach (var c in notYet)
            {
                var line = Muted(c.Title, top: 1);
                line.Tag = NotYetTag;
                line.ToolTip = Tip(c.Covers);
                body.Children.Add(line);
            }
        }
        if (screen.Governing is { } g)
            Edition(body, g);
        if (rows.Count > 1)
            body.Children.Add(Muted(CodeBookRows.UntickNote, top: 12));
        return body;
    }

    private W.UIElement Row(IReadOnlyList<CodeBookRow> rows, CodeBookRow r)
    {
        var canClick = r.Ticked ? CodeBookRows.CanUntick(rows, r) : CodeBookRows.CanTick(r);
        var tick = new C.CheckBox
        {
            IsChecked = r.Ticked, Tag = TickTag, IsEnabled = canClick, Margin = new W.Thickness(0, 2, 8, 0),
            VerticalAlignment = W.VerticalAlignment.Top,
            ToolTip = canClick ? null : Tip(r.Ticked ? CodeBookRows.LastOne : "Doesn't apply to this building: the check won't run it."),
        };
        C.ToolTipService.SetShowOnDisabled(tick, true);
        W.Automation.AutomationProperties.SetName(tick, "Check code book: " + r.Book.Title);
        tick.Click += (_, _) =>
        {
            var choices = CodeBookRows.Click(screen, draft, r, tick.IsChecked == true);
            if (choices.Count == 0)
            {
                tick.IsChecked = r.Ticked;                      // refused: drawn as it is
                return;
            }
            Used = tick;
            foreach (var (mark, value) in choices)
                handlers.Choose(mark, value);
        };
        var words = new C.StackPanel();
        var title = Words(r.Book.Title, StepBits.BodyType, semibold: true, wrap: true);
        if (r.Book.Url is { } url)
            title.ToolTip = url;
        words.Children.Add(title);
        var reason = Muted(r.Reason, top: 1);
        reason.Tag = ReasonTag;
        words.Children.Add(reason);
        if (r.SaysLeftOut)
        {
            var off = EntryView.Ink(Words(CodeBookRows.LeftOutWords, StepBits.Caption, semibold: true, wrap: true, top: 1), PanelTokens.StatusReview);
            off.Tag = LeftOutTag;
            words.Children.Add(off);
        }
        if (r.Applies == BookApplies.No && !r.Override)
            title.Opacity = CodeBookTicks.Faded;            // a book that doesn't apply reads as out at a glance
        if (CodeBookRows.OffersOverride(screen, r))
        {
            var over = Link(CodeBookRows.OverrideLink, () => handlers.Choose(Marks.FollowsBuildingCode, "Yes"), OverrideTag);
            over.Margin = new W.Thickness(0, 2, 0, 0);
            over.ToolTip = Tip("RCNYS R101.2 exception: a house the Residential Code covers may be built to the Building Code, provided all its provisions are applied.");
            words.Children.Add(over);
        }
        var line = new C.DockPanel { LastChildFill = true, Margin = new W.Thickness(0, 6, 0, 0), Tag = RowTag };
        C.DockPanel.SetDock(tick, C.Dock.Left);
        line.Children.Add(tick);
        line.Children.Add(words);
        return line;
    }

    /// <summary>The edition, one line, and its list (the editions Gordium has here, or an earlier one, which is said
    /// plainly not covered: nothing is checked against the wrong edition). Moved here from the old Why / Change fold.</summary>
    private void Edition(C.StackPanel body, GoverningCode g)
    {
        body.Children.Add(Overline("EDITION", top: 14));
        if (g.Code?.Said is { } said)
            body.Children.Add(Muted(said, top: 0));
        if (g.NotCovered is { } not)
            body.Children.Add(Banner(not, top: 4));
        var combo = new C.ComboBox { Margin = new W.Thickness(0, 4, 0, 0), IsEditable = false, IsTextSearchEnabled = true, MaxWidth = 320,
                                     HorizontalAlignment = W.HorizontalAlignment.Left };
        W.Automation.AutomationProperties.SetName(combo, "Code edition");
        foreach (var (words, tag) in GoverningCode.EditionItems(g.Editions))
            combo.Items.Add(new C.ComboBoxItem { Content = words, Tag = tag });
        // words Gordium can't read select nothing (the architect chooses)
        combo.SelectedIndex = screen.Edition.Earlier is not null ? combo.Items.Count - 1 : screen.Edition.Unreadable is not null ? -1 : 0;
        body.Children.Add(combo);
        var year = new C.TextBox { Text = screen.Edition.Earlier ?? "", MaxWidth = 90, HorizontalAlignment = W.HorizontalAlignment.Left,
                                   Margin = new W.Thickness(0, 4, 0, 0), Visibility = screen.Edition.Earlier is null ? W.Visibility.Collapsed : W.Visibility.Visible };
        W.Automation.AutomationProperties.SetName(year, "The earlier edition's year");
        var problem = EntryView.Ink(Words("", StepBits.Caption, wrap: true, top: 2), PanelTokens.StatusReview);
        void Kept()
        {
            var y = year.Text.Trim();
            if (y == screen.Edition.Earlier)
                return;
            if (GoverningCode.IsEarlier(y, g.Editions))
                handlers.Edition("earlier:" + y);
            else
                problem.Text = g.Editions.Count == 0
                    ? "Gordium couldn't list the editions it checks here, so an earlier one can't be set until a check loads the codes list."
                    : $"Type the year of an edition before {g.Editions[^1]} (four digits).";
        }
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is C.ComboBoxItem { Tag: "" })
                handlers.Edition("");
            else if (combo.SelectedItem is C.ComboBoxItem { Tag: "earlier" })
                year.Visibility = W.Visibility.Visible;
        };
        year.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter)
                Kept();
        };
        year.LostFocus += (_, _) =>
        {
            if (year.Text.Trim().Length > 0)
                Kept();
        };
        body.Children.Add(year);
        body.Children.Add(problem);
    }
}
