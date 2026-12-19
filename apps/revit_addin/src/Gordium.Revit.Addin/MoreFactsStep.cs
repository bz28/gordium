using Gordium.Revit.Reading;
using Gordium.Worker;
using static Gordium.Revit.Addin.SetupControls;
using static Gordium.Revit.Addin.SetupView;
using W = System.Windows;
using C = System.Windows.Controls;
using M = System.Windows.Media;
using S = System.Windows.Shapes;

namespace Gordium.Revit.Addin;

/// <summary>Step 4, More facts (GOD-21): the building checklist, every optional fact, and the facts only topics turned off
/// use. Today's cards and folds inside the step frame until GOD-21's third pull request redesigns them. Drawn through
/// <see cref="SetupControls"/>; Gordium.Revit.Reading decides everything.</summary>
internal sealed class MoreFactsStep : ISetupStep
{
    private readonly SetupControls _c;
    private readonly SetupScreen _screen;
    private readonly SetupDraft _draft;
    private readonly SetupHandlers _do;
    private readonly HashSet<string> _open;
    private readonly C.StackPanel _body = new();
    private bool _drawn;

    internal MoreFactsStep(SetupControls controls)
    {
        _c = controls;
        _screen = controls.Screen;
        _draft = controls.Draft;
        _do = controls.Do;
        _open = controls.Open;
    }

    public string Name => SetupPages.Name(SetupPage.MoreFacts);

    public string Question => SetupPages.Question(SetupPage.MoreFacts);

    public string SummaryLine => SetupSummary.MoreLine(_screen, _draft);

    public bool NeedsConfirm => false;

    W.UIElement ISetupStep.Body()
    {
        if (!_drawn)
        {
            _drawn = true;
            More();
            Checklist();
            OffTopicFacts();
        }
        return _body;
    }

    private C.UIElementCollection Children => _body.Children;

    // ---- the building checklist (plan A1) ---------------------------------------------------------------------

    /// <summary>The building checklist's card (BuildingChecklist): each "does the building have it?" line with its
    /// answers, the first few shown and the rest folded, then "None of the others", the architect's own statement for
    /// the lines left blank. Nothing is answered for them: a blank line stays blank.</summary>
    private void Checklist()
    {
        var items = BuildingChecklist.Items(_screen);
        if (items.Count == 0)
            return;
        var card = new C.StackPanel { Tag = ChecklistTag };
        card.Children.Add(Words(BuildingChecklist.Heading, Caption, semibold: true));
        card.Children.Add(Muted(BuildingChecklist.Intro, top: 2, wrap: true));
        // no counts held (none checked yet, Revit restarted, or the use or a core fact changed since): said, never a
        // card order that looks ranked (U7)
        if (BuildingChecklist.CountsLaterWords(_screen, items) is { } later)
        {
            var note = Muted(later, top: 2, wrap: true);
            note.Tag = ChecklistCountsLaterTag;
            card.Children.Add(note);
        }
        // what the model shows, taken only with this click (plan A2): each drawn line still blank, its suggestion
        var fromModel = ChecklistFromModel.Suggested(items, _draft);
        if (fromModel.Count > 0)
        {
            var use = Button(ChecklistFromModel.UseWords(fromModel.Count), primary: false,
                             "Answers Yes on each line the model draws one on (it says what it found). Nothing is saved until Save.");
            use.Tag = UseModelTag;
            use.HorizontalAlignment = W.HorizontalAlignment.Left;
            use.Margin = new W.Thickness(0, 6, 0, 0);
            use.Click += (_, _) => _do.UseModel(fromModel);
            card.Children.Add(use);
        }
        foreach (var i in items.Take(BuildingChecklist.Shown))
            card.Children.Add(ChecklistRow(i));
        if (items.Count > BuildingChecklist.Shown)
        {
            var rest = new C.StackPanel();
            foreach (var i in items.Skip(BuildingChecklist.Shown))
                rest.Children.Add(ChecklistRow(i));
            var more = items.Count - BuildingChecklist.Shown;
            var fold = new C.Expander
            {
                Header = Words($"{more} more", Body), IsExpanded = _open.Contains(ChecklistMoreKey), Content = rest,
                Margin = new W.Thickness(0, 6, 0, 0),
            };
            // drawn again on open or close: what "None of the others" covers, and its count, are the lines on screen
            fold.Expanded += (_, _) => { if (_open.Add(ChecklistMoreKey)) _do.Redraw(); };
            fold.Collapsed += (_, _) => { if (_open.Remove(ChecklistMoreKey)) _do.Redraw(); };
            card.Children.Add(fold);
        }
        // ticked while the statement still answers a line (its choices pending: unticking takes them back); with no
        // blank line on screen and none of its choices pending there is nothing for it to state. It covers only the
        // lines on screen: those folded under a closed "N more" are never stated unseen (Revit eval 2026-12-15)
        var foldOpen = _open.Contains(ChecklistMoreKey);
        // (a line the model shows one of, Basements on a floor below the way in, is never covered: U2)
        var blank = BuildingChecklist.Coverable(BuildingChecklist.OnScreen(items, foldOpen), _draft).Count;
        var folded = BuildingChecklist.Coverable(items, _draft).Count - blank;
        var stated = _draft.NoneOfTheOthersCount;
        if (blank > 0 || stated > 0)
        {
            var words = BuildingChecklist.NoneWords(stated > 0 ? stated : blank);
            var box = new C.CheckBox
            {
                IsChecked = stated > 0, Margin = new W.Thickness(0, 10, 0, 0), Tag = NoneOfTheOthersTag,
                Content = Words(BuildingChecklist.NoneOfTheOthers, Body, semibold: true), ToolTip = Tip(words),
            };
            W.Automation.AutomationProperties.SetName(box, BuildingChecklist.NoneOfTheOthers);
            W.Automation.AutomationProperties.SetHelpText(box, words);
            box.Click += (_, _) => _do.NoneOfTheOthers(box.IsChecked == true);
            card.Children.Add(box);
            var said = Muted(words, top: 2, wrap: true);
            said.Margin = new W.Thickness(20, 2, 0, 0);
            card.Children.Add(said);
            if (stated > 0 && blank > 0)
                card.Children.Add(Muted($"{blank} more blank since (shown or changed after the tick): untick and tick again to cover them too.", top: 2));
        }
        else if (folded == 0 && BuildingChecklist.AllAnsweredWords(items, _draft) is { } answered)
            card.Children.Add(Muted(answered, top: 8));
        if (BuildingChecklist.DrawnLeftWords(items, _draft) is { } left)
        {
            var said = Muted(left, top: 4, wrap: true);
            said.Tag = DrawnLeftTag;
            card.Children.Add(said);
        }
        if (folded > 0)
            card.Children.Add(Muted(BuildingChecklist.FoldedBlankWords(folded, items.Count - BuildingChecklist.Shown), top: 4, wrap: true));
        Children.Add(Card(card, top: 18));
    }

    /// <summary>A checklist line: its title (the law on hover) and its answers; none chosen is blank.</summary>
    private W.UIElement ChecklistRow(ChecklistItem i)
    {
        var line = ChecklistLine(i);
        if (HintRow(i) is not { } hint)
            return line;
        var box = new C.StackPanel();
        box.Children.Add(line);
        box.Children.Add(hint);
        return box;
    }

    private W.UIElement ChecklistLine(ChecklistItem i)
    {
        var row = new C.DockPanel { Margin = new W.Thickness(0, 6, 0, 0), Tag = ChecklistRowTag };
        var control = _c.Segmented(i.Field, i.Choices, stretch: false, name: i.Title);
        ((W.FrameworkElement)control).Margin = new W.Thickness(8, 0, 0, 0);
        C.DockPanel.SetDock(control, C.Dock.Right);
        row.Children.Add(control);
        // what its answer can settle, beside its answers (plan A3: the biggest first; C6: alone, and with which others)
        if (BuildingChecklist.RulesWords(i) is { } count)
        {
            var settles = Muted(count);
            settles.Margin = new W.Thickness(8, 0, 0, 0);
            settles.VerticalAlignment = W.VerticalAlignment.Center;
            settles.MaxWidth = 190;                       // "9 rules; 13 more with Shafts or floor openings" wraps
            settles.TextAlignment = W.TextAlignment.Right;
            settles.Tag = ChecklistRulesTag;
            C.DockPanel.SetDock(settles, C.Dock.Right);
            row.Children.Add(settles);
        }
        var words = Words(i.Title, Body, wrap: true);
        words.VerticalAlignment = W.VerticalAlignment.Center;
        words.ToolTip = Tip(i.Field.Law);
        if (i.Shows is { } shows)
        {
            // what the model shows of it (U2: a floor of rooms below the way in), said under the title
            var both = new C.StackPanel { VerticalAlignment = W.VerticalAlignment.Center };
            both.Children.Add(words);
            both.Children.Add(Muted(shows, top: 2, wrap: true));
            row.Children.Add(both);
        }
        else
            row.Children.Add(words);
        W.Automation.AutomationProperties.SetName(row, BuildingChecklist.RowName(i, _draft));
        if (i.Shows is not null)
            W.Automation.AutomationProperties.SetHelpText(row, i.Shows);
        return row;
    }

    /// <summary>What the model shows of a line (plan A2), under it: "Suggested Yes · 2 shafts or floor openings drawn: …", or
    /// "none found: …" with where it looked (words only, never an answer).</summary>
    private W.UIElement? HintRow(ChecklistItem i)
    {
        if (ChecklistFromModel.HintWords(i, _draft) is not { } said)
            return null;
        var t = Muted(said, top: 0, wrap: true);
        t.Tag = ChecklistHintTag;
        t.Margin = new W.Thickness(0, 0, 0, 2);
        return t;
    }

    // ---- More facts (GOD-21) ----------------------------------------------------------------------------------

    /// <summary>The screen's own facts (<see cref="MoreFacts"/>): the note that blank is fine, then every optional fact
    /// with how many rules its answer settles, the most first (the last check's own counts: a fact it gave none for shows
    /// none), a fact filled from a map with its source; the top few shown and the rest under "N more facts". Then the
    /// facts inside the building (moving to Rooms &amp; marks with GOD-21's second pull request).</summary>
    private void More()
    {
        var items = MoreFacts.Items(_screen, _draft);
        var lines = SetupSteps.MoreLines(_screen);
        if (items.Count == 0 && lines.Count == 0)
            return;                                       // nothing to ask: no note promising rules to settle
        var card = new C.StackPanel { Tag = MoreFactsTag };
        var note = new C.Border { CornerRadius = new W.CornerRadius(6), Padding = new W.Thickness(10, 6, 10, 6), Tag = MoreNoteTag };
        note.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgSelected);
        note.Child = Words(MoreFacts.Note, Caption, wrap: true);
        card.Children.Add(note);
        if (MoreFacts.CountsLaterWords(_screen, items) is { } later)
            card.Children.Add(Muted(later, top: 6, wrap: true));
        foreach (var i in items.Take(MoreFacts.Shown))
            card.Children.Add(FactRow(i));
        if (items.Count > MoreFacts.Shown)
        {
            var rest = new C.StackPanel();
            foreach (var i in items.Skip(MoreFacts.Shown))
                rest.Children.Add(FactRow(i));
            var fold = new C.Expander
            {
                Header = Words(MoreFacts.FoldWords(items.Count - MoreFacts.Shown), Body), IsExpanded = _open.Contains(MoreKey),
                Content = rest, Margin = new W.Thickness(0, 10, 0, 0), Tag = MoreFoldTag,
            };
            fold.Header = Ink((C.TextBlock)fold.Header, PanelTokens.Accent);
            fold.Expanded += (_, _) => _open.Add(MoreKey);
            fold.Collapsed += (_, _) => _open.Remove(MoreKey);
            card.Children.Add(fold);
        }
        if (lines.Count > 0)
        {
            card.Children.Add(Overline(SetupSteps.InModel, top: 14));
            foreach (var l in lines)
            {
                var box = new C.StackPanel { Margin = new W.Thickness(0, 6, 0, 0) };
                box.Children.Add(Words(l.Title, Body, semibold: true));
                _c.LineBody(box, l);
                card.Children.Add(box);
            }
        }
        var info = CauseCardsView.Link("Open Project Information", () => _do.ProjectInformation());
        info.Margin = new W.Thickness(0, 12, 0, 0);
        info.HorizontalAlignment = W.HorizontalAlignment.Left;
        card.Children.Add(info);
        Children.Add(Card(card, top: 12));
    }

    /// <summary>One fact: its question (the law on hover) over what it settles and where its answer came from; its answer
    /// on the right (a Yes / No switch, a number box), or under it where it needs the width (a list, a text).</summary>
    private W.UIElement FactRow(MoreFact i)
    {
        var f = i.Field;
        var chosen = _draft.Chosen(f.Mark);
        var shown = chosen ?? f.CurrentChoice?.Value ?? f.Current;
        var row = new C.DockPanel { Margin = new W.Thickness(0, 10, 0, 0), Tag = MoreFactTag };
        var said = new C.StackPanel { VerticalAlignment = W.VerticalAlignment.Center };
        var title = Words(i.Title, Body, semibold: true, wrap: true);
        title.ToolTip = Tip(f.Law);
        said.Children.Add(title);
        var under = new C.WrapPanel { Margin = new W.Thickness(0, 2, 0, 0) };
        if (MoreFacts.RulesWords(i) is { } rules)
        {
            var count = Muted(rules, wrap: false);
            count.Tag = MoreRulesTag;
            count.VerticalAlignment = W.VerticalAlignment.Center;
            count.Margin = new W.Thickness(0, 0, 6, 0);
            under.Children.Add(count);
        }
        if (i.Source is { } source)
            under.Children.Add(SourceChip(MoreFacts.SourceWords(source)));
        if (under.Children.Count > 0)
            said.Children.Add(under);
        var inline = f.Kind is FieldKind.YesNo or FieldKind.Number or FieldKind.Feet;
        if (inline)
        {
            var control = (W.FrameworkElement)(f.Kind == FieldKind.YesNo ? _c.Segmented(f, SetupSteps.Choices(f), stretch: false, name: i.Title) : _c.Control(f, shown, chosen));
            if (control is C.TextBox box)
                box.Width = 64;
            control.Margin = new W.Thickness(8, 0, 0, 0);
            control.VerticalAlignment = W.VerticalAlignment.Center;
            C.DockPanel.SetDock(control, C.Dock.Right);
            row.Children.Add(control);
            row.Children.Add(said);
        }
        else
        {
            var stack = new C.StackPanel();
            stack.Children.Add(said);
            stack.Children.Add(_c.Control(f, shown, chosen));
            row.Children.Add(stack);
        }
        if (f.Problem is null || (chosen is not null && _draft.Changes(f)))
            return row;
        var withProblem = new C.StackPanel();
        withProblem.Children.Add(row);
        withProblem.Children.Add(Ink(Words(f.Problem, Caption, wrap: true, top: 2), PanelTokens.StatusReview));
        return withProblem;
    }

    /// <summary>The small grey chip saying where an answer came from ("from City street centerlines").</summary>
    private static C.Border SourceChip(string words)
    {
        var chip = new C.Border
        {
            CornerRadius = new W.CornerRadius(9), Padding = new W.Thickness(8, 1, 8, 1), BorderThickness = new W.Thickness(1),
            Child = Words(words, Caption), Tag = MoreSourceTag, VerticalAlignment = W.VerticalAlignment.Center,
        };
        chip.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgSelected);
        chip.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.Line);
        return chip;
    }

    /// <summary>The screen's tags (the renders find them by them).</summary>
    internal const string MoreFactsTag = "setup.more_facts";
    internal const string MoreNoteTag = "setup.more_facts.note";
    internal const string MoreFactTag = "setup.more_facts.fact";
    internal const string MoreRulesTag = "setup.more_facts.rules";
    internal const string MoreSourceTag = "setup.more_facts.source";
    internal const string MoreFoldTag = "setup.more_facts.fold";

    /// <summary>The facts that settle only results of topics turned off (SetupSteps.OffTopicFields), folded apart under
    /// "N more for topics that are off" (docs/decisions/2026-12-04_check_first_topics.md): never dropped, answered as
    /// any other; left blank, their results stay Needs review.</summary>
    private void OffTopicFacts()
    {
        var fields = SetupSteps.OffTopicFields(_screen);
        if (fields.Count == 0)
            return;
        var inside = new C.StackPanel { Margin = new W.Thickness(0, 4, 0, 0) };
        inside.Children.Add(Muted(ProjectQuestions.OffBlank, top: 2, wrap: true));
        foreach (var f in fields)
            inside.Children.Add(_c.MoreField(f));
        var head = Words(ProjectQuestions.OffWords(fields.Count), Body, semibold: true);
        head.ToolTip = Tip("Facts only the topics you haven't ticked use. " + ProjectQuestions.OffBlank);
        var offWords = "Facts only the topics you haven't ticked use. " + ProjectQuestions.OffBlank;
        var fold = new C.Expander { Header = head, IsExpanded = _open.Contains(OffTopicKey), Content = inside, Tag = OffTopicTag };
        W.Automation.AutomationProperties.SetHelpText(fold, offWords);                            // review round 2 of PR B
        fold.Expanded += (_, _) => _open.Add(OffTopicKey);
        fold.Collapsed += (_, _) => _open.Remove(OffTopicKey);
        Children.Add(Card(fold, top: 12));
    }
}
