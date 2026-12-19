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
/// Step 2, Code books (Linear GOD-21; Ben's redesign of 2026-12-19): "Codes we'll check", only the books that apply, a
/// tick each (ticked from the building's facts on step 1: <see cref="CodeBookRows"/>), why on each name's hover; then "+ Add
/// another code", every other book Gordium has loaded here and the other editions, code and year as one entry. The
/// architect may untick a book that applies: it moves to the Add list, is left out (Gordium: Code books) and its rules say
/// "left out by you, not checked", never pass. An earlier edition is kept as the edition list kept it (Gordium: Code
/// edition earlier:YYYY): Gordium has no rules for it, so nothing is checked against the wrong edition. What isn't checked
/// is said under the results' verdict (<see cref="CodeBookRows.CoverageLine"/>). Every choice is the draft's until the
/// last screen saves.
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
        // what the address decides, said plainly first (Ben's adjustment 6): no place yet, an address Gordium can't
        // place, no zoning here; never a code shown as checked that isn't
        var where = _draft.Chosen(Marks.Address) ?? _screen.Fields.FirstOrDefault(x => x.Mark == Marks.Address)?.Current ?? _screen.ProjectAddress;
        var said = _screen.Place?.Problem ?? (_screen.Place is { Zoning: false } p ? p.NoZoningWords : null) ?? _screen.Place?.Why;
        if (said is not null)
            Children.Add(Banner(PanelStatus.Review, PanelTokens.StatusReviewFill, PanelTokens.StatusReview,
                                Words(said, Caption, wrap: true), bottom: 0, top: 0));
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
            // an earlier or unreadable edition stays in reach of being taken back with no list (review round 3)
            if (_screen.Governing is { NotCovered: { } early })
            {
                Children.Add(Banner(PanelStatus.Review, PanelTokens.StatusReviewFill, PanelTokens.StatusReview, Words(early, Caption, wrap: true), bottom: 0, top: 8));
                var back = CauseCardsView.Link("Use the edition Gordium checks", () => _do.Edition(""));
                back.HorizontalAlignment = W.HorizontalAlignment.Left;
                back.Margin = new W.Thickness(0, 4, 0, 0);
                back.ToolTip = Tip(CodeBookRows.InForceTip);
                Children.Add(back);
            }
            return;
        }
        var rows = CodeBookRows.Of(_screen, _draft);
        Children.Add(Words(CodeBookRows.WeCheckHeading, Body, semibold: true, top: said is null ? 0 : 12));
        var ticked = rows.Where(r => r.Ticked).ToList();
        if (ticked.Count > 0)
            foreach (var r in ticked)
                Children.Add(Row(rows, r));
        else
            Children.Add(Muted(NoneChecked, top: 6));
        // a blank fact that decides between the two codes and still matters, asked here, before the ticks are trusted
        var blank = CodeBookRows.AskedDeciding(_screen, _draft);
        if (blank.Count > 0)
        {
            var ask = new C.StackPanel { Margin = new W.Thickness(0, 10, 0, 0), Tag = DecidingTag };
            ask.Children.Add(Words(CodeBookRows.DecidingLead(rows), Caption, semibold: true, wrap: true));
            foreach (var f in blank)
                ask.Children.Add(_c.MoreField(f));
            Children.Add(ask);
        }
        // an edition Gordium has no rules for, or words it can't read: said plainly, nothing is checked until one it checks
        if (_screen.Governing?.NotCovered is { } not)
            Children.Add(Banner(PanelStatus.Review, PanelTokens.StatusReviewFill, PanelTokens.StatusReview, Words(not, Caption, wrap: true), bottom: 0, top: 8));
        AddList(rows);
    }

    /// <summary>The tag of the blank facts that decide the code.</summary>
    internal const string DecidingTag = "setup.codes_deciding";

    /// <summary>The tag of a book's "needs an answer".</summary>
    internal const string NeedsAnswerTag = "setup.book_needs_answer";

    /// <summary>The fold's open key and tags.</summary>
    internal const string AddKey = "codes.add";
    internal const string AddTag = "setup.books_add";
    internal const string AddEntryTag = "setup.books_add_entry";

    /// <summary>"+ Add another code": every other book Gordium has loaded here, code and year as one entry (a book that
    /// doesn't apply, or one the architect left out), then the other editions: an earlier edition of each book that
    /// applies (its year typed, kept as Gordium: Code edition earlier:YYYY, as the edition list kept it), or, while an
    /// edition Gordium doesn't check is chosen, the edition it checks back. Ticking a book adds it to the list above
    /// (CodeBookRows.Click, the same choice the tick made); one that doesn't apply can't be ticked and says why.</summary>
    private void AddList(IReadOnlyList<CodeBookRow> rows)
    {
        var inside = new C.StackPanel { Margin = new W.Thickness(0, 2, 0, 0) };
        foreach (var r in rows.Where(r => !r.Ticked))
            inside.Children.Add(Row(rows, r));
        var edition = _screen.Edition;
        var dated = rows.Where(r => r.Ticked && CodeBookRows.HasEdition(r.Book)).ToList();
        if (edition.Blocked)
        {
            foreach (var r in dated)
            {
                var back = Entry(CodeBookRows.Name(r.Book), CodeBookRows.InForceTip);
                back.Click += (_, _) => _do.Edition("");
                inside.Children.Add(back);
            }
        }
        else if (_screen.Governing is { Editions.Count: > 0 } g)
            foreach (var r in dated)
                inside.Children.Add(Earlier(r.Book, g));
        if (inside.Children.Count == 0)
            return;
        var fold = new C.Expander
        {
            Header = Words(CodeBookRows.AddHeading, Body, semibold: true), IsExpanded = _open.Contains(AddKey),
            Content = inside, Margin = new W.Thickness(0, 14, 0, 0), Tag = AddTag,
        };
        fold.Expanded += (_, _) => _open.Add(AddKey);
        fold.Collapsed += (_, _) => _open.Remove(AddKey);
        Children.Add(fold);
    }

    /// <summary>One entry of the Add list that is no book row: an unticked tick and its words.</summary>
    private static C.CheckBox Entry(string words, string tip)
    {
        var tick = new C.CheckBox
        {
            IsChecked = false, Tag = AddEntryTag, Margin = new W.Thickness(0, 6, 0, 0),
            Content = Words(words, Body, wrap: true), ToolTip = Tip(tip),
        };
        W.Automation.AutomationProperties.SetName(tick, words);
        return tick;
    }

    /// <summary>An earlier edition of <paramref name="book"/>: ticked, its year is asked (four digits before every edition
    /// Gordium has, GoverningCode.IsEarlier); Enter keeps it as Gordium: Code edition earlier:YYYY.</summary>
    private W.UIElement Earlier(CodeInForce book, GoverningCode g)
    {
        var box = new C.StackPanel();
        var tick = Entry(CodeBookRows.EarlierEntry(book), CodeBookRows.EarlierTip);
        box.Children.Add(tick);
        var year = new C.TextBox { MaxWidth = 90, HorizontalAlignment = W.HorizontalAlignment.Left, Margin = new W.Thickness(24, 4, 0, 0),
                                   Visibility = W.Visibility.Collapsed };
        W.Automation.AutomationProperties.SetName(year, "The earlier edition's year");
        var problem = Ink(Words("", Caption, wrap: true, top: 2), PanelTokens.StatusReview);
        problem.Margin = new W.Thickness(24, 2, 0, 0);
        tick.Click += (_, _) =>
        {
            year.Visibility = tick.IsChecked == true ? W.Visibility.Visible : W.Visibility.Collapsed;
            if (tick.IsChecked == true)
                year.Focus();
        };
        void Kept()
        {
            var y = year.Text.Trim();
            if (GoverningCode.IsEarlier(y, g.Editions))
                _do.Edition("earlier:" + y);
            else
                problem.Text = $"Type the year of an edition before {g.Editions[^1]} (four digits).";
        }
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

    /// <summary>One book: its tick and name, why on its hover (the law's words too for the code that governs); a book
    /// shown ticked sits in the list above, any other in the Add list; R101.2's exception as a link while the check
    /// decides the code.</summary>
    private W.UIElement Row(IReadOnlyList<CodeBookRow> rows, CodeBookRow r)
    {
        var canClick = r.Ticked ? CodeBookRows.CanUntick(rows, r) : CodeBookRows.CanTick(r);
        // a book that waits on a blank fact never looks decided: its tick drawn half-set, "needs an answer" beside it
        var waits = CodeBookRows.NeedsAnswer(_screen, _draft, r);
        var tick = new C.CheckBox
        {
            IsChecked = waits ? null : r.Ticked, Tag = TickTag, IsEnabled = canClick, Margin = new W.Thickness(0, 2, 8, 0),
            VerticalAlignment = W.VerticalAlignment.Top,
            // a tick that can't be clicked says why on hover, never a click that does nothing
            ToolTip = canClick ? null : Tip(r.Ticked ? CodeBookRows.KeptWords(rows, r) : r.Reason + Environment.NewLine + CodeBookRows.NotApplies),
        };
        C.ToolTipService.SetShowOnDisabled(tick, true);
        W.Automation.AutomationProperties.SetName(tick, CodeTickName(r.Book));
        tick.Click += (_, _) =>
        {
            // a click flips the row's own state (a half-set tick goes to ticked on its own click, never meant as a tick)
            var choices = CodeBookRows.Click(_screen, _draft, r, !r.Ticked);
            if (choices.Count == 0)
            {
                tick.IsChecked = waits ? null : r.Ticked;       // refused: drawn as it is
                return;
            }
            // every choice but the last straight into the draft; the last through the form, which draws it again
            foreach (var (mark, value) in choices.Take(choices.Count - 1))
                _draft.Choose(mark, value);
            _c.ChooseFrom(tick, choices[^1].Mark, choices[^1].Value);
        };
        var words = new C.StackPanel();
        // an edition Gordium doesn't check said in the book's name ("NY Building Code 2020")
        var title = Words(CodeBookRows.Name(r.Book, CodeBookRows.HasEdition(r.Book) ? _screen.Edition.Earlier : null), Body, wrap: true);
        title.Tag = ReasonTag;
        // why it applies or not, on its hover (Ben 2026-12-19: no reason line on screen); the code that governs adds
        // its why and the law's own words
        var tip = new List<string> { r.Reason };
        if (_screen.Governing is { Code: { } gc } gov && gc.Title == r.Book.Title && !r.LeftOut)
        {
            tip.Add(gov.Why);
            tip.AddRange(gov.Law);
            if (gov.Plus is { } plus)
                tip.Add("Plus " + plus + ".");
        }
        if (r.SaysLeftOut)
            tip.Add(CodeBookRows.LeftOutWords);
        title.ToolTip = Tip(string.Join(Environment.NewLine, tip));
        words.Children.Add(title);
        if (waits)
        {
            var need = Ink(Words(CodeBookRows.NeedsAnswerWords, Caption, semibold: true, wrap: true, top: 1), PanelTokens.StatusReview);
            need.Tag = NeedsAnswerTag;
            words.Children.Add(need);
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
        if (r.SaysLeftOut)
            line.Tag = LeftOutTag;
        C.DockPanel.SetDock(tick, C.Dock.Left);
        line.Children.Add(tick);
        line.Children.Add(words);
        return line;
    }
}
