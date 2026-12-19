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
/// Code). Every choice is the draft's until the last screen saves. Replaces the old Codes tab and step 1's "Checks against"
/// card: the code's law words on its reason's hover, the facts that decide it in a fold, the edition last.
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
    internal const string CheckedPartTag = "setup.book_checks";
    internal const string OthersTag = "setup.books_others";

    public string Name => SetupPages.Name(SetupPage.CodeBooks);

    public string Question => SetupPages.Question(SetupPage.CodeBooks);

    /// <summary>The books that apply, as this step's rows say them (<see cref="SetupSummary.BooksLine"/>, read from
    /// <see cref="CodeBookRows"/>): never a book that doesn't apply (a new R-2 building's Residential Code).</summary>
    public string SummaryLine => SetupSummary.BooksLine(_screen, _draft);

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
            // the edition stays in reach with no list (review round 3: an earlier or unreadable edition is taken back here)
            if (_screen.Governing is { } early)
            {
                Deciding(early);
                Edition(early);
            }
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
        // never a list read as everything that applies (GOD-7): others may apply too (with none checked, NoneChecked
        // above already says to check them yourself)
        if (rows.Count > 0)
        {
            var others = Muted(SetupWords.OthersMayApply, top: 8, wrap: true);
            others.Tag = OthersTag;
            Children.Add(others);
        }
        if (_screen.Governing is { } g)
        {
            Deciding(g);
            Edition(g);
        }
        if (rows.Count > 1)
            Children.Add(Muted(CodeBookRows.UntickNote, top: 12));
    }

    /// <summary>The edition: in force since when, said plainly not covered when it isn't, and its list.</summary>
    private void Edition(GoverningCode g)
    {
        Children.Add(Overline("EDITION", top: 14));
        if (g.Code?.Said is { } edition)
            Children.Add(Muted(edition, top: 0));
        if (g.NotCovered is { } not)
            Children.Add(Banner(PanelStatus.Review, PanelTokens.StatusReviewFill, PanelTokens.StatusReview, Words(not, Caption, wrap: true), bottom: 0, top: 4));
        Children.Add(EditionChoice(g));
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
            ToolTip = canClick ? null : Tip(r.Ticked ? CodeBookRows.KeptWords(rows, r) : CodeBookRows.NotApplies),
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
        // Gordium checks part of each book: which part, under its title (the worker's line: codes_in_force.py)
        var part = Words(CodeBookRows.ChecksWords(r.Book), Caption, wrap: true, top: 1);
        part.Tag = CheckedPartTag;
        words.Children.Add(part);
        var reason = Muted(r.Reason, top: 1);
        reason.Tag = ReasonTag;
        // the code that governs: why, and the law's own words, on its reason's hover (what step 1's card said)
        if (_screen.Governing is { Code: { } gc } gov && gc.Title == r.Book.Title && !r.LeftOut)
        {
            var law = new List<string> { gov.Why };
            law.AddRange(gov.Law);
            if (gov.Plus is { } plus)
                law.Add("Plus " + plus + ".");
            reason.ToolTip = Tip(string.Join(Environment.NewLine, law));
        }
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
            // the link is the tick's own click: a Building Code left out is put back with the choice (review round 1)
            var over = CauseCardsView.Link(CodeBookRows.OverrideLink, () =>
            {
                var choices = CodeBookRows.BuildingCode(_screen, _draft, r);
                foreach (var (mark, value) in choices.Take(choices.Count - 1))
                    _draft.Choose(mark, value);
                _c.ChooseFrom(tick, choices[^1].Mark, choices[^1].Value);
            });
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

    // ---- the facts that decide the code (Ben's tweak of 2026-12-06: never an unexplained assumption) -------------

    /// <summary>The fold's open key and tag.</summary>
    internal const string DecidingKey = "codes.deciding";
    internal const string DecidingTag = "setup.codes_deciding";

    /// <summary>The facts R101.2 and 101.2 decide the code by that step 1 doesn't ask (dwelling units, a separate means
    /// of egress, townhouse units, a care facility, a bed and breakfast), each a field, in a fold: the "Checks against"
    /// card that held them on step 1 is gone (GOD-21), and More facts leaves them out (<see cref="GoverningCode.Deciding"/>),
    /// so this is their one place. R101.2's exception is the Building Code's row, never a field here.</summary>
    private void Deciding(GoverningCode g)
    {
        var fields = g.Deciding.Where(m => m != Marks.FollowsBuildingCode)
                              .Select(m => _screen.Fields.FirstOrDefault(f => f.Mark == m))
                              .OfType<SetupField>()
                              .Where(f => !_screen.Steps.Any(s => s.Field?.Mark == f.Mark))
                              .ToList();
        if (fields.Count == 0)
            return;
        var inside = new C.StackPanel { Margin = new W.Thickness(0, 2, 0, 0) };
        foreach (var f in fields)
            inside.Children.Add(_c.MoreField(f));
        var fold = new C.Expander
        {
            Header = Overline(CodeBookRows.DecidingHeading(fields.Count), top: 0), IsExpanded = _open.Contains(DecidingKey),
            Content = inside, Margin = new W.Thickness(0, 14, 0, 0), Tag = DecidingTag,
        };
        fold.Expanded += (_, _) => _open.Add(DecidingKey);
        fold.Collapsed += (_, _) => _open.Remove(DecidingKey);
        Children.Add(fold);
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
