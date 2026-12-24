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
/// Step 2, Code books (Linear GOD-21; Ben's redesign of 2026-12-19): no heading (the step label says it), only the books that apply, a
/// tick each (ticked from the building's facts on step 1: <see cref="CodeBookRows"/>), why it applies in a line under
/// each name (design pass section 3, Ben 2026-12-20); then "+ Add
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
    internal const string OverrideTag = "setup.book_override";
    internal const string ReasonTag = "setup.book_reason";
    internal const string WhyTag = "setup.book_why";

    public string Name => SetupPages.Name(SetupPage.CodeBooks);

    public string Question => SetupPages.Question(SetupPage.CodeBooks);

    /// <summary>The books that apply, as this step's rows say them (<see cref="SetupSummary.BooksLine"/>, read from
    /// <see cref="CodeBookRows"/>): never a book that doesn't apply (a new R-2 building's Residential Code).</summary>
    public string SummaryLine => SetupSummary.BooksLine(_screen, _draft);

    public bool Done => SetupSummary.BooksDone(_screen, _draft) && !NeedsConfirm;   // a row to confirm is never done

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
        // zoning off (GOD-109, ZoningSwitch): the one zoning line, never the place's "look it up" words
        var said = _screen.Place?.Problem ?? (_screen.Place is { Zoning: false } p ? ZoningSwitch.On ? p.NoZoningWords : ZoningSwitch.NotChecked + ". " + ZoningSwitch.Why : null)
                   ?? _screen.Place?.Why;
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
            EditionBlocked();
            return;
        }
        var rows = CodeBookRows.Of(_screen, _draft);
        // no heading over the books (the design pass, screen 3: "No heading: the step label says it"; Ben, 2026-12-20:
        // the setup question headings removed), only a little room under a banner
        if (said is not null)
            Children.Add(new C.Border { Height = 6 });
        // an edition Gordium has no rules for: its books are said not checked on the edition's line, never listed ticked
        var ticked = rows.Where(r => (r.Ticked || Added(r)) && !(_screen.Edition.Blocked && CodeBookRows.HasEdition(r.Book))).ToList();
        if (ticked.Count > 0)
            foreach (var r in ticked)
                Children.Add(Row(rows, r));
        else
            Children.Add(Muted(NoneChecked, top: 6));
        // every fact that decides between the two codes for this project, answered or blank, asked here, before the ticks
        // are trusted (CodeBookRows.AskedDeciding)
        var asked = CodeBookRows.AskedDeciding(_screen, _draft);
        if (asked.Count > 0)
        {
            var ask = new C.StackPanel { Margin = new W.Thickness(0, 10, 0, 0), Tag = DecidingTag };
            ask.Children.Add(Words(CodeBookRows.DecidingLead(rows), Caption, semibold: true, wrap: true));
            foreach (var f in asked)
                ask.Children.Add(_c.MoreField(f));
            Children.Add(ask);
        }
        EditionBlocked();
        AddList(rows);
    }

    /// <summary>The tag of the facts that decide the code, asked under the books.</summary>
    internal const string DecidingTag = "setup.codes_deciding";

    /// <summary>The tag of a book's "needs an answer".</summary>
    internal const string NeedsAnswerTag = "setup.book_needs_answer";

    /// <summary>The fold's open key and tags.</summary>
    internal const string AddKey = "codes.add";
    internal const string AddTag = "setup.books_add";
    internal const string EditionTag = "setup.books_edition";
    internal const string AddedTag = "setup.book_added";

    /// <summary>"+ Add another code": every other book Gordium has loaded here, code and year as one entry (a book that
    /// doesn't apply, or one the architect left out), then the other editions: an earlier edition of each book that
    /// applies (its year typed, kept as Gordium: Code edition earlier:YYYY, as the edition list kept it), or, while an
    /// edition Gordium doesn't check is chosen, the edition it checks back. Ticking a book adds it to the list above
    /// (CodeBookRows.Click, the same choice the tick made); one that doesn't apply can't be ticked and says why.</summary>
    private void AddList(IReadOnlyList<CodeBookRow> rows)
    {
        var inside = new C.StackPanel { Margin = new W.Thickness(0, 2, 0, 0) };
        foreach (var r in rows.Where(r => !r.Ticked && !Added(r) && !(_screen.Edition.Blocked && CodeBookRows.HasEdition(r.Book))))
            inside.Children.Add(Row(rows, r));
        if (inside.Children.Count == 0)
            return;
        var fold = new C.Expander
        {
            Header = Words(CodeBookRows.AddHeading, Body, semibold: true), IsExpanded = _open.Contains(AddKey),
            Content = inside, Margin = new W.Thickness(0, 14, 0, 0), Tag = AddTag,
        };
        fold.Expanded += SetupControls.OwnFold(fold, () => _open.Add(AddKey));
        fold.Collapsed += SetupControls.OwnFold(fold, () => _open.Remove(AddKey));
        Children.Add(fold);
    }

    /// <summary>A book the architect added by hand on this screen though the facts rule it out (kept in the form's open
    /// set: no mark holds it, and the check runs only the codes the facts decide).</summary>
    private bool Added(CodeBookRow r) =>
        r.Book.Key is { } k && !r.Ticked && !r.SaysLeftOut && !r.Override && _open.Contains(CodeBookRows.AddedKey(k));

    /// <summary>A project kept under an edition Gordium has no rules for (earlier:YYYY, or words it can't read): one line
    /// saying nothing is checked, and the button that takes the edition Gordium checks back. Never offered to choose.</summary>
    private void EditionBlocked()
    {
        if (!_screen.Edition.Blocked)
            return;
        var line = new C.DockPanel { LastChildFill = true, Margin = new W.Thickness(0, 10, 0, 0), Tag = EditionTag };
        var use = Button(CodeBookRows.UseEdition(_screen.Governing?.Editions ?? []), primary: false, CodeBookRows.InForceTip);
        use.Click += (_, _) => _do.Edition("");
        use.VerticalAlignment = W.VerticalAlignment.Center;
        C.DockPanel.SetDock(use, C.Dock.Right);
        line.Children.Add(use);
        var said = Ink(Words(CodeBookRows.EditionLine(_screen.Edition), Caption, semibold: true, wrap: true), PanelTokens.StatusReview);
        // the books it holds back, named on its hover (they are listed nowhere else while it stands)
        // by the project's edition, as the rows name them (review round 2: the titles carry Gordium's own edition)
        var held = CodeBookTicks.Books(_screen).Where(CodeBookRows.HasEdition).Select(b => CodeBookRows.Name(b, _screen.Edition.Earlier)).ToList();
        if (held.Count > 0)
            said.ToolTip = Tip("Not checked: " + string.Join(", ", held) + ". " + (_screen.Governing?.NotCovered ?? ""));
        line.Children.Add(said);
        Children.Add(line);
    }

    /// <summary>One book: its tick and name, why on its hover (the law's words too for the code that governs); a book
    /// shown ticked sits in the list above, any other in the Add list; R101.2's exception as a link while the check
    /// decides the code.</summary>
    private W.UIElement Row(IReadOnlyList<CodeBookRow> rows, CodeBookRow r)
    {
        var added = Added(r);
        // every book in the Add list can be ticked (Ben, 2026-12-19: the architect has full control); one the facts
        // rule out is added by hand, said under it, and never checked
        var canClick = added || (r.Ticked ? CodeBookRows.CanUntick(rows, r) : true);
        // a book that waits on a blank fact never looks decided: its tick drawn half-set, "needs an answer" beside it
        var waits = CodeBookRows.NeedsAnswer(_screen, _draft, r);
        var tick = new C.CheckBox
        {
            IsChecked = waits ? null : r.Ticked || added, Tag = TickTag, IsEnabled = canClick, Margin = new W.Thickness(0, 2, 8, 0),
            VerticalAlignment = W.VerticalAlignment.Top,
            // a tick that can't be clicked says why on hover, never a click that does nothing
            ToolTip = canClick ? null : Tip(CodeBookRows.KeptWords(rows, r)),
        };
        C.ToolTipService.SetShowOnDisabled(tick, true);
        W.Automation.AutomationProperties.SetName(tick, CodeTickName(r.Book));
        tick.Click += (_, _) =>
        {
            // a book the facts rule out, added or taken off by hand: the form's own state, no mark written
            if (added || !r.Ticked && !CodeBookRows.CanTick(r))
            {
                _c.Toggle(CodeBookRows.AddedKey(r.Book.Key!));
                return;
            }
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
        // a book the architect left out: in the Add list, its hover says so (the renders find it by the tag)
        var words = new C.StackPanel { Tag = r.SaysLeftOut ? LeftOutTag : null };
        // an edition Gordium doesn't check said in the book's name ("NY Building Code 2020")
        var title = Words(CodeBookRows.Name(r.Book, CodeBookRows.HasEdition(r.Book) ? _screen.Edition.Earlier : null), Body, wrap: true);
        title.Tag = ReasonTag;
        // why it applies or not, on screen under its name and on its hover; the code that governs adds its why and the
        // law's own words on the hover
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
        // why it applies, in one line on screen (design pass section 3, Ben 2026-12-20: was on hover only)
        if (r.Reason.Length > 0 && !added)            // an added book says it in its own line below
        {
            var reason = Muted(r.Reason, top: 1, wrap: true);
            reason.Tag = WhyTag;
            words.Children.Add(reason);
        }
        if (r.Override && !r.Ticked)
        {
            // R101.2's exception from the Add list: said, never read as a second code added (review round 1)
            var swap = Muted(CodeBookRows.OverrideAddWords, top: 1, wrap: true);
            swap.ToolTip = Tip(CodeBookRows.OverrideTip);
            words.Children.Add(swap);
            tick.ToolTip = Tip(CodeBookRows.OverrideTip);
        }
        if (added)
        {
            var why = Muted(CodeBookRows.AddedWords(r), top: 1, wrap: true);
            why.Tag = AddedTag;
            words.Children.Add(why);
        }
        if (waits)
        {
            var need = Ink(Words(CodeBookRows.NeedsAnswerWords, Caption, semibold: true, wrap: true, top: 1), PanelTokens.StatusReview);
            need.Tag = NeedsAnswerTag;
            words.Children.Add(need);
        }
        if (r.Applies == BookApplies.No && !r.Override && !added)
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
}
