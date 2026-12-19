using Gordium.Revit.Reading;
using Gordium.Worker;
using static Gordium.Revit.Addin.SetupControls;
using static Gordium.Revit.Addin.SetupView;
using W = System.Windows;
using C = System.Windows.Controls;
using M = System.Windows.Media;
using S = System.Windows.Shapes;

namespace Gordium.Revit.Addin;

/// <summary>Step 2, Code books (GOD-21): the codes in force at the address that Gordium checks, a tick each where there
/// is a choice, and the code that governs this building with the facts that decide it. Today's Codes tab and "Checks
/// against" card, inside the step frame until GOD-21's second pull request redesigns them. Drawn through
/// <see cref="SetupControls"/>; Gordium.Revit.Reading decides everything.</summary>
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

    public string Name => SetupPages.Name(SetupPage.CodeBooks);

    public string Question => SetupPages.Question(SetupPage.CodeBooks);

    public string SummaryLine => SetupSummary.BooksLine(_screen, _draft);

    public bool NeedsConfirm => SetupSummary.BooksNeedConfirm(_screen, _draft, _open);

    W.UIElement ISetupStep.Body()
    {
        if (!_drawn)
        {
            _drawn = true;
            CodesPage();
        }
        return _body;
    }

    private C.UIElementCollection Children => _body.Children;

    // ---- the Codes tab (GOD-6) -------------------------------------------------------------------------------

    /// <summary>The codes in force at the address that Gordium checks, from the worker's list (and which part of each);
    /// the ones it doesn't check aren't listed (GOD-7, Ben 2026-12-07), and the heading says other codes and local laws
    /// may apply, to check by hand.</summary>
    private void CodesPage()
    {
        // at the address only when the lookup found that lot in the place; else the place's own list, by its name
        var where = _draft.Chosen(Marks.Address) ?? _screen.Fields.FirstOrDefault(x => x.Mark == Marks.Address)?.Current ?? _screen.ProjectAddress;
        // the place the address is in (the worker's: never the City of Ithaca for an address elsewhere), else the city's own
        var place = _screen.Place?.Name ?? _screen.Codes?.FirstOrDefault(c => c.Part is null)?.By;
        var found = _screen.Lookup is { Finding.Found: true } && SetupFacts.LookupFor(_screen.Lookup, where);
        var head = new C.StackPanel();
        head.Children.Add(Words(found ? "Codes in force at " + where : place is null ? "Codes in force" : "Codes in force in " + place, "type.title", wrap: true));
        // no place known yet: names no state's or city's codes (#456); else only the codes Gordium checks, others may apply
        head.Children.Add(Muted(SetupWords.CodesLead(SetupWords.CodesZoning(_screen.Place, _screen.Codes is not null)), top: 3));
        Children.Add(Card(head, top: 4));
        // what the address decides (Ben's adjustment 6): local zoning not checked where Gordium has none, an address it
        // can't place, or no address yet; each said plainly, never a code shown as checked that isn't
        var said = _screen.Place?.Problem ?? (_screen.Place is { Zoning: false } p ? p.NoZoningWords : null) ?? _screen.Place?.Why;
        if (said is not null)
            Children.Add(Banner(PanelStatus.Review, PanelTokens.StatusReviewFill, PanelTokens.StatusReview,
                                Words(said, Caption, wrap: true), bottom: 0, top: 8));
        if (_screen.Lookup is { Finding: { OutsidePlace: true } outside } looked && SetupFacts.LookupFor(looked, where)
            && _screen.Place is not { Zoning: false })
            Children.Add(Banner(PanelStatus.Review, PanelTokens.StatusReviewFill, PanelTokens.StatusReview,
                                Words(outside.Message, Caption, wrap: true), bottom: 0, top: 8));
        if (_screen.Codes is not { } codes)
        {
            // the banner above already says why (the address needed, or one Gordium can't place): never twice
            if (_screen.CodesProblem is not { } shown || shown != said)
                Children.Add(Muted(_screen.CodesProblem is { } problem
                    ? "The list couldn't be made: " + problem
                    : "The list comes from Gordium's checker: it shows once the checker has started.", top: 10));
            return;
        }
        var checks = codes.Where(c => c.Checks).ToList();
        if (checks.Count == 0)
            Children.Add(Muted(NoneChecked, top: 10));
        else
        {
            Children.Add(Overline("GORDIUM CHECKS", top: 12));
            // a tick per code book Gordium checks here (Linear GOD-7 item 4): all ticked until one is unticked, at least
            // one always; the choice is the draft's until Save writes it (Gordium: Code books)
            // one book alone takes no tick: it can't be unticked, and nothing else could be ticked (review of #457)
            var tickable = CodeBookTicks.Books(_screen) is { Count: > 1 } several ? several : [];
            var ticked = CodeBookTicks.Ticked(_screen, _draft);
            if (tickable.Count > 0)
                Children.Add(Muted(CodeBookTicks.Lead, top: 2));
            foreach (var c in checks)
                Children.Add(_c.CodeRow(c, tickable.Contains(c) ? ticked.Contains(c.Key!) : null, ticked.Count == 1));
            Children.Add(Muted(_screen.BuildingCode
                ? "As set up (its use, or designed to the Building Code), the NY Building Code governs this building's egress."
                : "Which of the Residential and Building Codes governs this building is decided when it is checked (R101.2): its results say which.", top: 6));
        }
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
