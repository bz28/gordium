using Gordium.Revit.Reading;
using Gordium.Worker;
using static Gordium.Revit.Addin.SetupControls;
using static Gordium.Revit.Addin.SetupView;
using W = System.Windows;
using C = System.Windows.Controls;
using M = System.Windows.Media;
using S = System.Windows.Shapes;

namespace Gordium.Revit.Addin;

/// <summary>
/// Step 2, Code books, "Which codes apply" (Linear GOD-21, Ben approved 2026-12-19). Every book Gordium checks at the
/// place, a tick each, ticked from the building's facts on step 1 with a one-line reason (<see cref="CodeBookRows"/>: the
/// worker's own words for which buildings each law runs for, and the code that governs as GoverningCode says it); then the
/// books in force Gordium doesn't check yet, in grey; then the edition. The architect may untick a book that applies: it is
/// left out (Gordium: Code books) and its rules say "left out by you, not checked", never pass. The one book ticked by
/// hand is the Building Code for a house the Residential Code covers (R101.2's exception: Gordium: Follows the Building
/// Code). Every choice is the draft's until the last screen saves. Replaces the old Codes tab; the "Checks against" card
/// (<see cref="GoverningCard"/>) is kept for the form that still draws it until the step frame replaces it.
/// </summary>
internal sealed class CodeBooksStep : ISetupStep
{
    private readonly SetupControls _c;
    private readonly SetupScreen _screen;
    private readonly SetupDraft _draft;
    private readonly SetupHandlers _do;
    private readonly HashSet<string> _open;
    private readonly C.StackPanel _body = new();
    private bool _drawn;

    internal CodeBooksStep(SetupControls controls)
    {
        _c = controls;
        _screen = controls.Screen;
        _draft = controls.Draft;
        _do = controls.Do;
        _open = controls.Open;
    }

    /// <summary>The tags the renders find the parts by.</summary>
    internal const string RowTag = "setup.book";
    internal const string TickTag = "setup.book_tick";
    internal const string LeftOutTag = "setup.book_left_out";
    internal const string NotYetTag = "setup.book_not_yet";
    internal const string OverrideTag = "setup.book_override";
    internal const string ReasonTag = "setup.book_reason";

    public string Name => SetupPages.Name(SetupPage.CodeBooks);

    public string Question => SetupPages.Question(SetupPage.CodeBooks);

    /// <summary>The books as the screen ticks them ("Checks Zoning and BCNYS · left out by you: EBCNYS"): never a book
    /// that doesn't apply, as the books chosen would say (a new R-2 building's Residential Code); with no book listed yet,
    /// why.</summary>
    public string SummaryLine => CodeBookRows.Of(_screen, _draft) is { Count: > 0 } rows ? CodeBookRows.Summary(rows) : SetupSummary.BooksLine(_screen, _draft);

    public bool NeedsConfirm => SetupSummary.BooksNeedConfirm(_screen, _draft, _open);

    W.UIElement ISetupStep.Body()
    {
        if (!_drawn)
        {
            _drawn = true;
            Books();
        }
        return _body;
    }

    private C.UIElementCollection Children => _body.Children;

    // ---- the books -------------------------------------------------------------------------------------------------

    private void Books()
    {
        Children.Add(Muted(CodeBookRows.Lead(_screen), top: 0));
        // what the address decides, said plainly first (Ben's adjustment 6): no place yet, an address Gordium can't
        // place, no zoning here; never a code shown as checked that isn't
        var where = _draft.Chosen(Marks.Address) ?? _screen.Fields.FirstOrDefault(x => x.Mark == Marks.Address)?.Current ?? _screen.ProjectAddress;
        var said = _screen.Place?.Problem ?? (_screen.Place is { Zoning: false } p ? p.NoZoningWords : null) ?? _screen.Place?.Why;
        if (said is not null)
            Children.Add(Banner(PanelStatus.Review, PanelTokens.StatusReviewFill, PanelTokens.StatusReview,
                                Words(said, Caption, wrap: true), bottom: 0, top: 8));
        if (_screen.Lookup is { Finding: { OutsidePlace: true } outside } looked && SetupFacts.LookupFor(looked, where)
            && _screen.Place is not { Zoning: false })
            Children.Add(Banner(PanelStatus.Review, PanelTokens.StatusReviewFill, PanelTokens.StatusReview,
                                Words(outside.Message, Caption, wrap: true), bottom: 0, top: 8));
        if (_screen.Codes is null)
        {
            // the banner above already says why (the address needed, or one Gordium can't place): never twice
            if (_screen.CodesProblem is not { } shown || shown != said)
                Children.Add(Muted(_screen.CodesProblem is { } problem
                    ? "The list couldn't be made: " + problem
                    : "The list comes from Gordium's checker: it shows once the checker has started.", top: 10));
            return;
        }
        var rows = CodeBookRows.Of(_screen, _draft);
        if (rows.Count > 0)
        {
            Children.Add(Overline(CodeBookRows.CheckedHeading, top: 12));
            foreach (var r in rows)
                Children.Add(Row(rows, r));
        }
        else
            Children.Add(Muted(NoneChecked, top: 10));
        var notYet = CodeBookRows.NotYet(_screen);
        if (notYet.Count > 0)
        {
            Children.Add(Overline(CodeBookRows.NotYetHeading, top: 14));
            foreach (var c in notYet)
            {
                var line = Muted(c.Title, top: 1);
                line.Tag = NotYetTag;
                line.ToolTip = Tip(c.Covers);
                Children.Add(line);
            }
        }
        if (_screen.Governing is { } g)
        {
            Children.Add(Overline("EDITION", top: 14));
            if (g.Code?.Said is { } edition)
                Children.Add(Muted(edition, top: 0));
            if (g.NotCovered is { } not)
                Children.Add(Banner(PanelStatus.Review, PanelTokens.StatusReviewFill, PanelTokens.StatusReview, Words(not, Caption, wrap: true), bottom: 0, top: 4));
            Children.Add(EditionChoice(g));
        }
        if (rows.Count > 1)
            Children.Add(Muted(CodeBookRows.UntickNote, top: 12));
    }

    /// <summary>One book: its tick, title, reason; "Left out by you, not checked" when the architect left out a book that
    /// applies; R101.2's exception as a link while the check decides the code.</summary>
    private W.UIElement Row(IReadOnlyList<CodeBookRow> rows, CodeBookRow r)
    {
        var canClick = r.Ticked ? CodeBookRows.CanUntick(rows, r) : CodeBookRows.CanTick(r);
        var tick = new C.CheckBox
        {
            IsChecked = r.Ticked, Tag = TickTag, IsEnabled = canClick, Margin = new W.Thickness(0, 2, 8, 0),
            VerticalAlignment = W.VerticalAlignment.Top,
            // a tick that can't be clicked says why on hover, never a click that does nothing
            ToolTip = canClick ? null : Tip(r.Ticked ? CodeBookRows.LastOne : CodeBookRows.NotApplies),
        };
        C.ToolTipService.SetShowOnDisabled(tick, true);
        W.Automation.AutomationProperties.SetName(tick, CodeTickName(r.Book));
        tick.Click += (_, _) =>
        {
            var choices = CodeBookRows.Click(_screen, _draft, r, tick.IsChecked == true);
            if (choices.Count == 0)
            {
                tick.IsChecked = r.Ticked;                      // refused: drawn as it is
                return;
            }
            // every choice but the last straight into the draft; the last through the form, which draws it again
            foreach (var (mark, value) in choices.Take(choices.Count - 1))
                _draft.Choose(mark, value);
            _c.ChooseFrom(tick, choices[^1].Mark, choices[^1].Value);
        };
        var words = new C.StackPanel();
        var title = Words(r.Book.Title, Body, semibold: true, wrap: true);
        if (r.Book.Url is { } url)
            title.ToolTip = url;
        words.Children.Add(title);
        var reason = Muted(r.Reason, top: 1);
        reason.Tag = ReasonTag;
        words.Children.Add(reason);
        if (r.SaysLeftOut)
        {
            var off = Ink(Words(CodeBookRows.LeftOutWords, Caption, semibold: true, wrap: true, top: 1), PanelTokens.StatusReview);
            off.Tag = LeftOutTag;
            words.Children.Add(off);
        }
        if (r.Applies == BookApplies.No && !r.Override)
            title.Opacity = CodeBookTicks.Faded;            // a book that doesn't apply reads as out at a glance
        if (CodeBookRows.OffersOverride(_screen, r))
        {
            var over = CauseCardsView.Link(CodeBookRows.OverrideLink, () => _c.ChooseFrom(tick, Marks.FollowsBuildingCode, "Yes"));
            over.Tag = OverrideTag;
            over.HorizontalAlignment = W.HorizontalAlignment.Left;
            over.Margin = new W.Thickness(0, 2, 0, 0);
            over.ToolTip = Tip(CodeBookRows.OverrideTip);
            words.Children.Add(over);
        }
        var line = new C.DockPanel { LastChildFill = true, Margin = new W.Thickness(0, 6, 0, 0), Tag = RowTag };
        C.DockPanel.SetDock(tick, C.Dock.Left);
        line.Children.Add(tick);
        line.Children.Add(words);
        return line;
    }

    // ---- Code that governs (Ben's tweak of 2026-12-06: never an unexplained assumption) ---------------------------

    /// <summary>The code, its edition and basis, why, the law's words; under Why / Change the facts that decide it (each a
    /// field) and the one legal choice, R101.2's exception (offered only where it can only make the code stronger); the
    /// edition's list (the editions Gordium has here, or an earlier one, which is said plainly not covered).</summary>
    internal W.UIElement? GoverningCard()
    {
        if (_screen.Governing is not { } g)
            return null;
        // the calm Setup (docs/decisions/2026-12-07_calm_pane.md): one line naming the code, "Checks against: 2025 Building
        // Code of New York State (BCNYS) ›", opening the card as it was; an edition Gordium doesn't cover is said always
        var card = new C.StackPanel { Tag = GoverningTag };
        var whole = new C.StackPanel { Margin = new W.Thickness(0, 4, 0, 0) };
        whole.Children.Add(Words(g.Headline, Body, semibold: true, wrap: true));
        whole.Children.Add(Muted(g.Why, top: 2, wrap: true));
        foreach (var law in g.Law)
            whole.Children.Add(Muted(law, top: 2, wrap: true));
        if (g.Plus is { } plus)
            whole.Children.Add(Muted("Plus " + plus + ".", top: 2, wrap: true));
        // an edition Gordium doesn't check opens it, and it stays open once the edition is taken back (review round 2 of
        // PR B: opened only while blocked, it snapped shut on the very choice made in it)
        if (_screen.Edition.Blocked)
        {
            _open.Add(ChecksAgainstKey);
            _open.Add(GoverningKey);          // and Why / Change, where the edition's list is (review round 3 of PR B)
        }
        var line = new C.Expander
        {
            Header = Words(g.ChecksAgainst, Body, wrap: true), IsExpanded = _open.Contains(ChecksAgainstKey), Content = whole, Tag = ChecksAgainstTag,
        };
        // an edition Gordium doesn't check opens it, so the edition's list (under Why / Change) is in sight to take it back
        // (review round 1 of PR B)
        line.Expanded += (_, _) => _open.Add(ChecksAgainstKey);
        line.Collapsed += (_, _) => _open.Remove(ChecksAgainstKey);
        card.Children.Add(line);
        if (g.NotCovered is { } not)
            card.Children.Add(Banner(PanelStatus.Review, PanelTokens.StatusReviewFill, PanelTokens.StatusReview, Words(not, Caption, wrap: true), bottom: 0, top: 6));
        var inside = new C.StackPanel { Margin = new W.Thickness(0, 4, 0, 0) };
        // the edition in the architect's words, from the list's fields; never the source's provenance note (eval of the
        // UX stack: it read "sibling folder new_york_state/" and "README")
        if (g.Code?.Said is { } said)
            inside.Children.Add(Muted("Edition: " + said, top: 2, wrap: true));
        inside.Children.Add(Overline("THE FACTS THAT DECIDE IT", top: 8));
        foreach (var m in g.Deciding.Where(m => m != Marks.FollowsBuildingCode || g.ExceptionOffered))
            if (_screen.Fields.FirstOrDefault(f => f.Mark == m) is { } f && !_screen.Steps.Any(s => s.Field?.Mark == m))
                inside.Children.Add(_c.MoreField(f));
        if (!g.ExceptionOffered)
            inside.Children.Add(Muted("The use already puts it under the Building Code: no weaker code can be chosen.", top: 4, wrap: true));
        inside.Children.Add(Overline("EDITION", top: 8));
        inside.Children.Add(EditionChoice(g));
        var head = Words("Why / Change", Caption, semibold: true);
        var fold = new C.Expander { Header = head, IsExpanded = _open.Contains(GoverningKey), Content = inside, Margin = new W.Thickness(0, 4, 0, 0) };
        fold.Expanded += (_, _) => _open.Add(GoverningKey);
        fold.Collapsed += (_, _) => _open.Remove(GoverningKey);
        whole.Children.Add(fold);
        return Card(card, top: 12);
    }

    /// <summary>The edition: a list of the editions Gordium has rulebooks for here (typing a letter jumps to it), and "An
    /// earlier edition", whose year is typed (said plainly not covered; nothing is checked against the wrong edition).
    /// Never an editable box: the pane's dropdown draws the choice WPF puts in SelectionBoxItem, which it fills only for a
    /// box that isn't editable, so an editable one showed blank with 2025 chosen (eval of the UX stack, live in Revit).</summary>
    private W.UIElement EditionChoice(GoverningCode g)
    {
        var box = new C.StackPanel();
        var combo = new C.ComboBox { Margin = new W.Thickness(0, 4, 0, 0), IsEditable = false, IsTextSearchEnabled = true };
        W.Automation.AutomationProperties.SetName(combo, "Code edition");
        foreach (var (words, tag) in GoverningCode.EditionItems(g.Editions))
            combo.Items.Add(new C.ComboBoxItem { Content = words, Tag = tag });
        // words Gordium can't read select nothing (the architect chooses: review round 2)
        combo.SelectedIndex = _screen.Edition.Earlier is not null ? combo.Items.Count - 1
            : _screen.Edition.Unreadable is not null ? -1 : 0;
        box.Children.Add(combo);
        var year = new C.TextBox { Text = _screen.Edition.Earlier ?? "", MaxWidth = 90, HorizontalAlignment = W.HorizontalAlignment.Left,
                                   Margin = new W.Thickness(0, 4, 0, 0), Visibility = _screen.Edition.Earlier is null ? W.Visibility.Collapsed : W.Visibility.Visible };
        W.Automation.AutomationProperties.SetName(year, "The earlier edition's year");
        var problem = Ink(Words("", Caption, wrap: true, top: 2), PanelTokens.StatusReview);
        void Kept()
        {
            var y = year.Text.Trim();
            if (y == _screen.Edition.Earlier)
                return;                                     // the year kept already (round 2: no codes list said it can't be set)
            if (GoverningCode.IsEarlier(y, g.Editions))
                _do.Edition("earlier:" + y);
            else
                problem.Text = g.Editions.Count == 0
                    ? "Gordium couldn't list the editions it checks here, so an earlier one can't be set until a check loads the codes list."
                    : $"Type the year of an edition before {g.Editions[^1]} (four digits).";
        }
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is C.ComboBoxItem { Tag: "" })
                _do.Edition("");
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
        box.Children.Add(year);
        box.Children.Add(problem);
        return box;
    }
}
