using Gordium.Revit.Reading;
using Gordium.Worker;
using static Gordium.Revit.Addin.SetupView;
using W = System.Windows;
using C = System.Windows.Controls;
using M = System.Windows.Media;
using S = System.Windows.Shapes;

namespace Gordium.Revit.Addin;

/// <summary>The controls every Setup screen draws with (GOD-21: the steps share them): a fact's control (a dropdown, a
/// Yes / No, a box, the groups' ticks, Pick on plan), its help and suggestions, a checklist line, a code book's row, a
/// room's row, an optional fact's row, and the small pieces (cards, words, banners). Every choice goes through
/// <see cref="ChooseFrom"/>, so the pane keeps the control used where it was (<see cref="Used"/>); a box typed in tells
/// the form (<see cref="Typed"/>), which redraws its footer without drawing the form again. Plain WPF in the panel's
/// tokens; nothing here decides anything (Gordium.Revit.Reading does).</summary>
internal sealed class SetupControls
{
    private readonly SetupScreen _screen;
    private readonly SetupDraft _draft;
    private readonly SetupHandlers _do;
    private readonly HashSet<string> _open;
    private readonly Action _typed;

    /// <param name="screen">What to show.</param>
    /// <param name="draft">The architect's choices not saved yet.</param>
    /// <param name="handlers">The actions.</param>
    /// <param name="open">The folds the architect opened (kept across every redraw).</param>
    /// <param name="typed">Called after a box is typed in (the form's footer and steps follow it).</param>
    internal SetupControls(SetupScreen screen, SetupDraft draft, SetupHandlers handlers, HashSet<string> open, Action typed)
    {
        _screen = screen;
        _draft = draft;
        _do = handlers;
        _open = open;
        _typed = typed;
    }

    internal SetupScreen Screen => _screen;
    internal SetupDraft Draft => _draft;
    internal SetupHandlers Do => _do;
    internal HashSet<string> Open => _open;

    /// <summary>A box was typed in: the form's footer and steps follow it.</summary>
    internal void Typed() => _typed();

    private void SaveWords() => _typed();

    /// <summary>The control whose choice is drawing the form again (a dropdown, a Yes / No, a box's Enter, the groups'
    /// ticks), set just before the choice is passed on: the pane keeps it, and every row above it, where it was on
    /// screen (ResultsView.SetupAnchor). A dropdown's choice leaves the keyboard and the pointer in its list, outside the
    /// form, so the form can't find it by them (Europa's recording, 2026-12-02: a second click landed on another row).</summary>
    internal W.FrameworkElement? Used { get; private set; }

    /// <summary>The choice passed on, with the control it came from kept first (<see cref="Used"/>).</summary>
    internal void ChooseFrom(W.FrameworkElement control, MarkDefinition mark, string value)
    {
        Used = control;
        _do.Choose(mark, value);
    }

    internal W.UIElement RoomRow(SleepingRoomRow r)
    {
        var box = new C.StackPanel { Margin = new W.Thickness(0, 5, 0, 0), Tag = RoomTag };
        var tick = new ClickTick { IsChecked = r.Ticked, Content = Words(r.Name, Body, semibold: r.Ticked), VerticalContentAlignment = W.VerticalAlignment.Center };
        W.Automation.AutomationProperties.SetName(tick, $"{r.Name}: sleeping room");
        tick.Click += (_, _) => _do.TickRoom(r.Id, tick.IsChecked == true);
        box.Children.Add(tick);
        var why = Muted(r.Why, top: 1);
        why.Margin = new W.Thickness(20, 1, 0, 0);
        box.Children.Add(why);
        return box;
    }

    // ---- a project fact ------------------------------------------------------------------------------------------

    /// <summary>A step's field: its control, its problem; its help on the step title's hover.</summary>
    internal void FieldBody(C.StackPanel box, SetupField f)
    {
        var chosen = _draft.Chosen(f.Mark);
        var shown = chosen ?? f.CurrentChoice?.Value ?? f.Current;
        var control = Control(f, shown, chosen);
        box.Children.Add(control);
        foreach (var g in _screen.Suggestions.Where(x => x.Mark == f.Mark))
            box.Children.Add(Suggested(g));
        // the stories: how Gordium counts them from the levels, each level said against R202 (a suggestion only when every
        // level is told and the ground is known: Ben's tweak), folded under the field
        if (f.Mark == Marks.StoriesAboveGradePlane && _screen.Stories is { Lines.Count: > 0 } stories && stories.Suggested is null)
            box.Children.Add(StoriesWorking(stories));
        // a consequence that weakens the check is never only in the hover: traced from the tax map, lot area and coverage need
        // review (review round 1 of PR B)
        if (f.Mark == Marks.LotSurveyed && shown == "No" && SetupSteps.Help(f, shown) is { } weaker)
            box.Children.Add(Muted(weaker, top: 3, wrap: true));
        // the groups held for another use (or none kept): said in amber with the groups still shown, and one click keeps
        // them for the use now (GOD-64); ticking them again confirms them too
        // (Keep keeps the groups shown: those ticked here, else those the project holds: review round 2)
        if (f.Mark == Marks.OccupancyGroups && GroupsFollowUse.Stale(_screen, _draft) is { } stale
            && (_draft.Chosen(f.Mark) ?? f.Current) is { Length: > 0 } held)
        {
            box.Children.Add(Ink(Words(stale, Caption, wrap: true, top: 3), PanelTokens.StatusReview));
            var keep = Button(GroupsFollowUse.KeepWords, primary: false, "Confirms the groups ticked for this use; written only when you click Save");
            keep.HorizontalAlignment = W.HorizontalAlignment.Left;
            keep.Margin = new W.Thickness(0, 4, 0, 0);
            keep.Click += (_, _) => ChooseFrom(keep, f.Mark, held);
            box.Children.Add(keep);
        }
        // stated facts contradicting the groups (GOD-264): the checker's own words, what checking as stated means, its two
        // answers; once confirmed, who and when (the card stays, so the confirmation is never out of sight)
        if (f.Mark == Marks.OccupancyGroups && _screen.Contradiction is { } contradiction)
            box.Children.Add(ContradictionCard(contradiction, control));
        if (f.Problem is not null && (chosen is null || !_draft.Changes(f)))      // shown until a choice writes over it
            box.Children.Add(Ink(Words(f.Problem, Caption, wrap: true, top: 3), PanelTokens.StatusReview));
    }

    /// <summary>The card where stated facts contradict the stated occupancy groups (GOD-264, <see cref="GroupsContradiction"/>):
    /// each conflict in the checker's words, the line saying what "Check as stated" means, and its two buttons; confirmed,
    /// the line saying who confirmed it and when. Its words are all the checker's but the buttons' and the confirmed line.</summary>
    internal W.UIElement ContradictionCard(GroupsContradiction c, W.DependencyObject groups)
    {
        var card = new C.StackPanel { Margin = new W.Thickness(0, 6, 0, 0), Tag = ContradictionTag };
        var open = GroupsContradiction.Open(_screen, _draft);
        card.Children.Add(Ink(Words(c.Confirmed ? c.Title : c.Headline, Caption, semibold: true, wrap: true),
                              c.Confirmed ? PanelTokens.TextMuted : PanelTokens.StatusReview));
        foreach (var x in c.Conflicts)
            card.Children.Add(Muted(Sentence(x.Why), top: 2));
        if (c.Confirmed)
        {
            card.Children.Add(Words(c.ConfirmedLine!, Caption, wrap: true, top: 4));
            if (GroupsContradiction.Unsaved(_draft))            // a fact it reads chosen anew: Save asks again
                card.Children.Add(Muted(GroupsContradiction.AfterSave, top: 4));
            return card;
        }
        if (c.StampLapsed)
            card.Children.Add(Muted(GroupsContradiction.Lapsed, top: 4));
        if (!open)
        {
            // a fact it reads chosen anew and not saved: the card answers the facts saved, so Save asks again
            card.Children.Add(Muted(GroupsContradiction.AfterSave, top: 4));
            return card;
        }
        if (!c.Confirmable || c.Risk is null)
        {
            card.Children.Add(Muted(GroupsContradiction.NotConfirmable, top: 4));
            return card;
        }
        if (!c.Conflicts.Any(x => x.Sure))
            card.Children.Add(Muted(GroupsContradiction.OnStories, top: 4));
        card.Children.Add(Words(c.Risk, Caption, wrap: true, top: 4));
        var row = new C.WrapPanel { Margin = new W.Thickness(0, 4, 0, 0) };
        var fix = Button(GroupsContradiction.FixWords, primary: false, GroupsContradiction.FixTip(c));
        fix.Margin = new W.Thickness(0, 0, 8, 0);
        fix.Click += (_, _) => OpenGroups(groups);
        row.Children.Add(fix);
        var confirm = Button(GroupsContradiction.CheckWords, primary: false, GroupsContradiction.CheckTip);
        confirm.Click += (_, _) => { Used = confirm; _do.ConfirmGroups(); };
        row.Children.Add(confirm);
        card.Children.Add(row);
        return card;
    }

    /// <summary>The contradiction card's tag (renders and tests find it by it).</summary>
    internal const string ContradictionTag = "groups_contradiction";

    private static string Sentence(string why) =>
        why.Length == 0 ? why : char.ToUpperInvariant(why[0]) + why[1..] + (why.EndsWith('.') ? "" : ".");

    /// <summary>"Fix it": the groups' box under <paramref name="root"/> scrolled into view and its list opened, the keyboard
    /// on its first tick (live session 19: the focus was sent into the closed list's ticks, so nothing visible happened).</summary>
    internal static void OpenGroups(W.DependencyObject root)
    {
        if (GroupsBox(root) is not { } box)
            return;
        box.BringIntoView();
        box.Focus();
        if (box.IsChecked != true)
            box.Press();                                    // as its click: fitted, then the list open (GroupTicks)
    }

    private static ClickToggle? GroupsBox(W.DependencyObject root)
    {
        if (root is ClickToggle { Tag: GroupsTag } box)
            return box;
        foreach (var child in W.LogicalTreeHelper.GetChildren(root).OfType<W.DependencyObject>())
            if (GroupsBox(child) is { } found)
                return found;
        return null;
    }

    /// <summary>A fact's help as its title's hover says it: the one help sentence, then the law's whole words.</summary>
    internal string HelpOf(SetupField f)
    {
        var shown = _draft.Chosen(f.Mark) ?? f.CurrentChoice?.Value ?? f.Current;
        return SetupSteps.Help(f, shown) is { Length: > 0 } help ? help + "\n\n" + f.Law : f.Law;
    }

    /// <summary>A suggestion with its source on hover, chosen only by Accept (still written only on Save).</summary>
    internal W.UIElement Suggested(FactSuggestion g)
    {
        var row = new C.WrapPanel { Margin = new W.Thickness(0, 4, 0, 0), Tag = SuggestionTag };
        var words = Muted(g.Words);
        words.VerticalAlignment = W.VerticalAlignment.Center;
        words.Margin = new W.Thickness(0, 0, 8, 0);
        row.Children.Add(words);
        // where it comes from, before it is accepted too ("From the model's levels", "From the use": Ben's walkthrough)
        var chip = SetupFrame.Chip(g.Source);
        chip.Margin = new W.Thickness(0, 0, 8, 0);
        chip.VerticalAlignment = W.VerticalAlignment.Center;
        row.Children.Add(chip);
        var accept = Button($"Accept {g.Value}", primary: false, "Chooses it here; it is written only when you click Save");
        accept.Click += (_, _) => _do.AcceptFacts([g]);
        row.Children.Add(accept);
        var why = CauseCardsView.Link("Why?", () => { });
        why.ToolTip = Tip(g.Basis);
        why.Margin = new W.Thickness(8, 0, 0, 0);
        why.VerticalAlignment = W.VerticalAlignment.Center;
        row.Children.Add(why);
        return row;
    }

    /// <summary>A fold's own Expanded or Collapsed handler (GOD-49): WPF raises both as bubbling events, so a fold inside
    /// another (the checklist's "N more", "Not found in model", a found list, inside a topic) also reached its parent's
    /// handler, which then kept the parent as closed: the next redraw drew the whole topic shut. Only the fold's own
    /// event runs <paramref name="act"/>; one passed up from a fold inside it never does.</summary>
    internal static W.RoutedEventHandler OwnFold(C.Expander fold, Action act)
    {
        ArgumentNullException.ThrowIfNull(fold);
        ArgumentNullException.ThrowIfNull(act);
        return (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, fold))
                act();
        };
    }

    /// <summary>The stories' working, folded: each level counted, not counted or not told, and why; what is asked.</summary>
    internal W.UIElement StoriesWorking(StoryCount stories)
    {
        var inside = new C.StackPanel { Margin = new W.Thickness(0, 2, 0, 0) };
        foreach (var l in stories.Lines)
            inside.Children.Add(Muted("• " + l.Words, top: 1, wrap: true));
        if (stories.Ask is { } ask)
            inside.Children.Add(Muted(ask, top: 4, wrap: true));
        var fold = new C.Expander
        {
            Header = Words("How Gordium counts them", Caption, semibold: true), Content = inside, IsExpanded = _open.Contains(StoriesKey),
            Margin = new W.Thickness(0, 4, 0, 0), ToolTip = Tip(StoryCount.Law), Tag = StoriesTag,
        };
        fold.Expanded += SetupControls.OwnFold(fold, () => _open.Add(StoriesKey));
        fold.Collapsed += SetupControls.OwnFold(fold, () => _open.Remove(StoriesKey));
        return fold;
    }

    /// <summary>The field's control: a dropdown, a two-way switch (Yes / No, Survey / Tax map), a box, or Pick on plan.</summary>
    internal W.UIElement Control(SetupField f, string? shown, string? chosen)
    {
        switch (f.Kind)
        {
            case FieldKind.Choice when f.Mark == Marks.ProjectWork:
                // New | Existing, nothing pressed until clicked (Ben's walkthrough, 2026-12-19: was an unlabelled dropdown)
                // (each button writes the mark's own word, "New building" or "Existing building work")
                return Segmented(f, [.. f.Choices.Select(c => c with { Label = SetupSteps.ProjectWorkShort(c.Value) ?? c.Label })],
                                 stretch: true, name: SetupSteps.ProjectWorkLabel);
            case FieldKind.Choice when f.Many:
                // the occupancy groups: one tick each, a mixed building ticking several (Europa: A-2, F-1 and S-2)
                return GroupTicks(SetupSteps.Title(f.Mark, f.Label), f.Choices, shown, (box, value) => ChooseFrom(box, f.Mark, value));
            case FieldKind.Choice:
            {
                var combo = new C.ComboBox { Margin = new W.Thickness(0, 4, 0, 0), MaxDropDownHeight = SetupFacts.DropDownHeight(f.Choices.Count), IsEditable = false };
                W.Automation.AutomationProperties.SetName(combo, f.Mark == Marks.SprinklerSystem ? SetupSteps.SprinklersLabel : SetupSteps.Title(f.Mark, f.Label));
                foreach (var c in f.Choices)
                    combo.Items.Add(new C.ComboBoxItem { Content = c.Label, Tag = c.Value });
                var at = f.SelectedIndex(chosen);
                combo.SelectedIndex = at;
                // only the architect's own pick in the open list is a choice: setting the shown value above is not, and
                // neither is a key or the wheel on the closed list (GOD-208: Setup's one dropdown rule, AnswerSwitch.PickOnly)
                AnswerSwitch.PickOnly(combo, () =>
                {
                    if (combo.SelectedItem is C.ComboBoxItem { Tag: string value })
                        ChooseFrom(combo, f.Mark, value);
                });
                // nothing chosen: says so in the box (never a value shown that isn't the mark's or the architect's)
                var hint = Muted(f.Mark == Marks.Zone ? "Choose the district" : f.Mark == Marks.Use ? "Choose the use"
                                 : f.Mark == Marks.SprinklerSystem ? "Choose the system" : "Choose one");
                hint.IsHitTestVisible = false;
                hint.Margin = new W.Thickness(8, 9, 24, 0);
                hint.Visibility = at < 0 ? W.Visibility.Visible : W.Visibility.Collapsed;
                var grid = new C.Grid();
                grid.Children.Add(combo);
                grid.Children.Add(hint);
                return grid;
            }
            case FieldKind.YesNo:
                return Segmented(f, SetupSteps.Choices(f), stretch: f.Required);
            case FieldKind.StreetPick:
            {
                var row = new C.WrapPanel { Margin = new W.Thickness(0, 4, 0, 0) };
                var pick = Button(f.Current is null && chosen is null ? "Pick on plan" : "Pick again", primary: false,
                                  "Click the lot edge along the street in a site or floor plan that shows the property line");
                pick.Click += (_, _) => _do.PickStreet();
                pick.Margin = new W.Thickness(0, 0, 10, 0);
                row.Children.Add(pick);
                var state = Words(SetupSteps.StreetState(f, _draft, _screen.StreetWords), Body);
                state.VerticalAlignment = W.VerticalAlignment.Center;
                row.Children.Add(f.Problem is not null && chosen is null ? Ink(state, PanelTokens.StatusReview) : state);
                return row;
            }
            case FieldKind.Number:
            case FieldKind.Feet:
            case FieldKind.Text:
            default:
            {
                var number = f.Kind is FieldKind.Number or FieldKind.Feet;
                var text = new C.TextBox
                {
                    // a number box as wide as a number field reads (Ben's walkthrough, 2026-12-19: an empty one was a square)
                    Text = shown ?? "", Margin = new W.Thickness(0, 4, 0, 0), MaxWidth = number ? 90 : double.PositiveInfinity,
                    MinWidth = number ? 90 : 0,
                    HorizontalAlignment = number ? W.HorizontalAlignment.Left : W.HorizontalAlignment.Stretch,
                };
                W.Automation.AutomationProperties.SetName(text, f.Label);
                // the draft follows every keystroke, with no redraw (Save's words follow): a click on Save right after
                // typing writes what was typed; Enter draws the form again
                text.TextChanged += (_, _) =>
                {
                    _do.Type(f.Mark, text.Text);
                    SaveWords();
                };
                text.KeyDown += (_, e) =>
                {
                    if (e.Key == System.Windows.Input.Key.Enter && text.Text.Trim().Length > 0)
                        ChooseFrom(text, f.Mark, text.Text);
                };
                return text;
            }
        }
    }

    /// <summary>The style of a box that opens a list as a dropdown does (the groups' ticks): the ComboBox's frame and
    /// chevron (PanelStyles.xaml).</summary>
    internal const string MenuBoxStyle = "menu.box";

    /// <summary>The occupancy groups as ticks (a mixed building has several: Europa, a restaurant, is A-2, F-1 and S-2;
    /// 2026-12-02): a box the width of a dropdown saying the groups ticked ("A-2, F-1, S-2") that opens a list of every
    /// group, a tick each. The ticks are passed on once the list closes (<paramref name="choose"/>: the mark's whole
    /// text, the groups in the book's order, OccupancyGroupWords.Join; "" for none ticked, not stated), only when they
    /// changed; so ticking three groups draws the form again once, and nothing moves while ticking. The same control in
    /// the Setup form and on the results' questions card (the same field, the same values). It is Setup's one dropdown
    /// in its many-answer mode (GOD-55): the same box, the list kept open while ticking, Escape back on the field.</summary>
    internal static C.Grid GroupTicks(string name, IReadOnlyList<FieldChoice> choices, string? shown, Action<C.Control, string> choose)
    {
        ArgumentNullException.ThrowIfNull(choices);
        ArgumentNullException.ThrowIfNull(choose);
        var ticked = new HashSet<string>(OccupancyGroupWords.Set(shown), StringComparer.Ordinal);
        var start = OccupancyGroupWords.Join(ticked);
        var said = new C.TextBlock { TextTrimming = W.TextTrimming.CharacterEllipsis, VerticalAlignment = W.VerticalAlignment.Center };
        // Setup's one dropdown look (GOD-55): the ComboBox's own frame and chevron (PanelStyles.xaml, menu.box), the words
        // at its left, so the groups' box reads as every other menu of the form; a screen reader's Toggle is a click (GOD-182)
        var box = new ClickToggle
        {
            Content = said, HorizontalContentAlignment = W.HorizontalAlignment.Left, Padding = new W.Thickness(8, 4, 24, 4),
            Margin = new W.Thickness(0, 4, 0, 0), Tag = GroupsTag,
        };
        box.SetResourceReference(W.FrameworkElement.StyleProperty, MenuBoxStyle);
        W.Automation.AutomationProperties.SetName(box, name);         // the same name in the form drawn again
        void Say()
        {
            var words = OccupancyGroupWords.Join(ticked);
            said.Text = words.Length == 0 ? NoGroups : words;
            // as the dropdowns say "Choose the use": left, regular, muted (Ben's walkthrough, 2026-12-19: was centred italic)
            said.FontStyle = W.FontStyles.Normal;
            said.Opacity = words.Length == 0 ? 0.7 : 1;
            box.ToolTip = words.Length == 0 ? "None ticked: not stated, so the rules that turn on the group need review" : words;
        }
        Say();
        var list = new C.Primitives.UniformGrid { Columns = 4, Margin = new W.Thickness(8, 6, 8, 6) };
        foreach (var c in choices)
        {
            var tick = new ClickTick
            {
                Content = c.Label, IsChecked = ticked.Contains(c.Value), Tag = GroupTag, Margin = new W.Thickness(0, 3, 6, 3),
                VerticalContentAlignment = W.VerticalAlignment.Center,
            };
            W.Automation.AutomationProperties.SetName(tick, $"{name}: {c.Label}");
            var value = c.Value;
            tick.Click += (_, _) =>
            {
                if (tick.IsChecked == true)
                    ticked.Add(value);
                else
                    ticked.Remove(value);
                Say();
            };
            list.Children.Add(tick);
        }
        // the list scrolls inside itself, as every menu's does (GOD-55), the page under it still
        var frame = new C.Border
        {
            Child = new C.ScrollViewer { Content = list, VerticalScrollBarVisibility = C.ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = C.ScrollBarVisibility.Disabled },
            BorderThickness = new W.Thickness(1), CornerRadius = new W.CornerRadius(4), MaxHeight = SetupFacts.DropDownHeight(choices.Count / 4 + 1),
        };
        frame.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgSurface);
        frame.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.Line);
        var popup = new C.Primitives.Popup
        {
            Child = frame, PlacementTarget = box, Placement = C.Primitives.PlacementMode.Bottom, StaysOpen = false,
            AllowsTransparency = false,
        };
        // a click on the box while the list is open closes it (the click outside the list), never opens it again
        popup.Opened += (_, _) =>
        {
            frame.MinWidth = box.ActualWidth;
            box.IsHitTestVisible = false;
            // the keyboard into the list (Space ticks, Tab moves, Escape or Enter closes it)
            if ((list.Children.OfType<C.CheckBox>().FirstOrDefault(t => t.IsChecked == true) ?? list.Children.OfType<C.CheckBox>().FirstOrDefault()) is { } first)
                first.Focus();
        };
        popup.Closed += (_, _) =>
        {
            box.IsChecked = false;
            box.IsHitTestVisible = true;
            var now = OccupancyGroupWords.Join(ticked);
            if (now != start)
            {
                start = now;
                choose(box, now);
            }
        };
        box.Click += (_, _) =>
        {
            // fitted before it opens, toward the side with room (orchestrator review round 5 of #666: it opened down
            // past a short pane); its rows: four ticks a row
            if (box.IsChecked == true)
                AnswerSwitch.FitPopup(box, popup, frame, (choices.Count + 3) / 4);
            popup.IsOpen = box.IsChecked == true;
        };
        // seen before the ticks (a tick takes Enter as a click and marks it handled)
        frame.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is System.Windows.Input.Key.Escape or System.Windows.Input.Key.Enter)
            {
                // the keyboard back on the field first, as a dropdown's Escape leaves it (GOD-55): the box then holds it as
                // the list's Closed draws the form again, so the new box takes it (review round 1 of PR 3)
                box.Focus();
                popup.IsOpen = false;
                e.Handled = true;
            }
        };
        var grid = new C.Grid();
        grid.Children.Add(box);
        grid.Children.Add(popup);
        // the form drawn again under an open list (the place's options arriving): the list closes, its ticks passed on
        grid.Unloaded += (_, _) => popup.IsOpen = false;
        return grid;
    }

    /// <summary>A yes/no fact's switch (<see cref="YesNoSwitch"/>, GOD-21): neither side selected until the architect
    /// taps one, the selected side tapped again takes their unsaved choice back; never a side the draft or the model
    /// doesn't hold.</summary>
    internal W.UIElement Segmented(SetupField f, IReadOnlyList<FieldChoice> choices, bool stretch, string? name = null) =>
        YesNoSwitch.Make(name ?? SetupSteps.Title(f.Mark, f.Label), choices, _draft.Chosen(f.Mark), f.CurrentChoice?.Value ?? f.Current,
                         (control, value) => ChooseFrom(control, f.Mark, value), control => ForgetFrom(control, f.Mark), stretch);

    /// <summary>An optional fact's answer control: a yes/no fact's No | Yes switch, both sides empty until answered, with
    /// an undo arrow beside a changed answer (<see cref="YesNoSwitch.Answer"/>, GOD-54), else the "Choose… ▾" menu with
    /// "Clear answer" (Decision 5); no "Not sure". Its choice goes to the draft through the form, which draws it again
    /// with the control kept where it was (<see cref="Used"/>).</summary>
    /// <remarks>With <paramref name="inPlace"/> (the facts under More facts' topics and the checklist lines; not the off-topic fold's), a Yes / No tap shows at once (GOD-52, Iwo: the switch took long enough to answer that the click seemed
    /// lost): the draft changes as any choice does, then the switch, its undo arrow, the caller's count
    /// (<paramref name="changed"/>: the topic's "N answered") and the footer change in place, and the form is drawn again
    /// whole only once the pane has shown them (<see cref="InPlace"/>; ResultsView.RedrawSetup), before any other click
    /// is taken. What the draft holds, and what Save writes, are as before.</remarks>
    /// <param name="f">The fact.</param>
    /// <param name="choices">Its answers.</param>
    /// <param name="name">Its question, as a screen reader says it.</param>
    /// <param name="inPlace">A Yes / No tap shown at once, the form drawn whole after the paint (GOD-52: More facts' topic
    /// rows, the ones the pane renders pin, InstantTaps.cs); else drawn again in the click, as before.</param>
    /// <param name="changed">With <paramref name="inPlace"/>: called after a tap, once the switch shows it (the topic's count).</param>
    internal W.UIElement Answer(SetupField f, IReadOnlyList<FieldChoice> choices, string name, bool inPlace = false, Action? changed = null)
    {
        var chosen = _draft.Chosen(f.Mark);
        var held = ChooseMenu.Held(f);
        if (!inPlace && YesNoSwitchState.Fits(choices))
            return YesNoSwitch.Answer(name, choices, chosen, held, (c, v) => ChooseFrom(c, f.Mark, v), c => ForgetFrom(c, f.Mark));
        return YesNoSwitchState.Fits(choices)
            ? YesNoSwitch.Answer(name, choices, chosen, held, (c, v) => Tapped(() => ChooseFrom(c, f.Mark, v)), c => Tapped(() => ForgetFrom(c, f.Mark)),
                                 () => _draft.Chosen(f.Mark), () =>
                                 {
                                     changed?.Invoke();
                                     _typed();                     // the footer (Save's words, Undo changes) follows the draft
                                 })
            : AnswerSwitch.Menu(name, choices, chosen, held, (c, v) => ChooseFrom(c, f.Mark, v), c => ForgetFrom(c, f.Mark));
    }

    /// <summary>A Yes / No tap being passed on (GOD-52): the form it asks to be drawn again is drawn once the pane has
    /// shown the tap in place (ResultsView.RedrawSetup reads it), never in the click itself.</summary>
    internal bool InPlace { get; private set; }

    private void Tapped(Action pass)
    {
        InPlace = true;
        try
        {
            pass();
        }
        finally
        {
            InPlace = false;
        }
    }

    /// <summary>The architect's unsaved choice taken back, with the control it came from kept first (<see cref="Used"/>).</summary>
    internal void ForgetFrom(W.FrameworkElement control, MarkDefinition mark)
    {
        Used = control;
        _do.Forget(mark);
    }

    // ---- a fact inside the building ------------------------------------------------------------------------------

    internal void LineBody(C.StackPanel box, ChecklistLine l)
    {
        var actions = new C.WrapPanel { Margin = new W.Thickness(0, 4, 0, 0) };
        if (l.Key == SetupSteps.SleepingRoomsKey)
        {
            // the rooms ticked one by one in their own tab, each with why it is ticked (GOD-6)
            var tick = Button("Tick them", primary: false, "Opens the Sleeping rooms tab: every room, ticked where its name or a bed says sleeping");
            tick.Click += (_, _) => _do.Tab(RoomsTab);
            tick.Margin = new W.Thickness(0, 0, 8, 0);
            actions.Children.Add(tick);
        }
        if (l.Unset.Count > 0)
        {
            var select = Button($"Select {l.Unset.Count}", primary: false,
                                l.PerType ? "Selects every element of the types not set: set it once per type with Edit Type in Properties"
                                          : "Selects them in Revit: set them together in Properties");
            select.Click += (_, _) => _do.Select(l.Unset);
            select.Margin = new W.Thickness(0, 0, 8, 0);
            actions.Children.Add(select);
        }
        if (l.Suggestions.Count > 0)
        {
            var all = Button($"Accept {l.Suggestions.Count} {(l.Suggestions.Count == 1 ? "suggestion" : "suggestions")}", primary: false,
                             (SetupSteps.SuggestsLine(l) is { } what ? what + " " : "") + "Writes every suggestion as one undo step: Why? lists what each is based on");
            all.Click += (_, _) => _do.Accept(l.Suggestions);
            all.Margin = new W.Thickness(0, 0, 8, 0);
            actions.Children.Add(all);
        }
        if (actions.Children.Count > 0)
            box.Children.Add(actions);
        // the count and "Why?" at its end, on one line where it fits (every numbered step above the fold of a docked
        // pane): what Gordium suggests is on Accept's hover and first under Why?, with each suggestion's basis
        box.Children.Add(WhyLine(l, SetupSteps.LineCount(l)));
        if (WhyBody(l) is { } more)
            box.Children.Add(more);
    }

    /// <summary>A line's open key for its "Why?" fold.</summary>
    internal static string WhyKey(ChecklistLine l) => "why:" + l.Key;

    /// <summary><paramref name="countWords"/> and "Why?" (or "Hide why") at its end, which opens the line's fold.</summary>
    internal C.TextBlock WhyLine(ChecklistLine l, string countWords)
    {
        var whyKey = WhyKey(l);
        var count = Muted(countWords + " ", top: 3, wrap: true);
        var why = new W.Documents.Hyperlink(new W.Documents.Run(_open.Contains(whyKey) ? "Hide why" : "Why?"));
        why.SetResourceReference(W.Documents.TextElement.ForegroundProperty, PanelTokens.Accent);
        why.Click += (_, _) => Toggle(whyKey);
        count.Inlines.Add(why);
        return count;
    }

    /// <summary>The line's "Why?" fold when open (null when folded): why it is asked, what blank means, what Gordium
    /// suggests and each suggestion with its basis and its own Accept, then its notes.</summary>
    internal C.StackPanel? WhyBody(ChecklistLine l)
    {
        if (!_open.Contains(WhyKey(l)))
            return null;
        var more = new C.StackPanel { Margin = new W.Thickness(0, 4, 0, 0) };
        more.Children.Add(Muted(l.WhyAsked, wrap: true));
        if (!l.Done)
            more.Children.Add(Muted(l.IfBlank, top: 3, wrap: true));
        if (SetupSteps.SuggestsLine(l) is { } suggests)
            more.Children.Add(Muted(suggests, top: 3, wrap: true));
        foreach (var sug in l.Suggestions)
            more.Children.Add(SuggestionRow(sug));
        foreach (var n in l.Notes.Concat(l.Sources))      // each set one's source after the notes (GOD-74)
            more.Children.Add(Muted(n, top: 3, wrap: true));
        return more;
    }

    internal void Toggle(string key)
    {
        if (!_open.Remove(key))
            _open.Add(key);
        _do.Redraw();
    }

    internal W.UIElement SuggestionRow(Suggestion s)
    {
        var row = new C.DockPanel { Margin = new W.Thickness(0, 5, 0, 0) };
        var accept = Button("Accept", primary: false, $"Writes {s.Mark.Name} = {s.Words} on {s.Label} (one undo step)");
        accept.Padding = new W.Thickness(8, 1, 8, 1);
        accept.VerticalAlignment = W.VerticalAlignment.Top;
        C.DockPanel.SetDock(accept, C.Dock.Right);
        accept.Click += (_, _) => _do.Accept([s]);
        row.Children.Add(accept);
        var words = new C.StackPanel { Margin = new W.Thickness(0, 0, 6, 0) };
        words.Children.Add(Words($"{s.Label}: {s.Words}", Caption, semibold: true, wrap: true));
        words.Children.Add(Muted("Based on: " + s.Basis, wrap: true));
        row.Children.Add(words);
        return row;
    }

    /// <summary>An optional fact on one line where it fits (a question and its Yes / No), else its label over its control.</summary>
    internal W.UIElement MoreField(SetupField f)
    {
        var chosen = _draft.Chosen(f.Mark);
        var shown = chosen ?? f.CurrentChoice?.Value ?? f.Current;
        var box = new C.StackPanel { Margin = new W.Thickness(0, 6, 0, 0) };
        var label = SetupSteps.Question(f) ?? f.Label;
        if (f.Kind is FieldKind.YesNo or FieldKind.Number or FieldKind.Feet)
        {
            var row = new C.DockPanel();
            var control = f.Kind == FieldKind.YesNo ? Answer(f, f.Choices, label) : Control(f, shown, chosen);
            if (control is C.TextBox box1)
            {
                box1.Width = 70;
                box1.MinWidth = 0;                       // the form's 90 px number field is the step's; here the row's 70 (review)
                box1.Margin = new W.Thickness(0);
                box1.VerticalAlignment = W.VerticalAlignment.Center;
            }
            ((W.FrameworkElement)control).Margin = new W.Thickness(8, 0, 0, 0);
            C.DockPanel.SetDock(control, C.Dock.Right);
            row.Children.Add(control);
            var words = Words(label, Body, wrap: true);
            words.VerticalAlignment = W.VerticalAlignment.Center;
            words.ToolTip = Tip(f.Law);
            row.Children.Add(words);
            box.Children.Add(row);
        }
        else
        {
            var words = Words(label, Body, wrap: true);
            words.ToolTip = Tip(f.Law);
            box.Children.Add(words);
            box.Children.Add(Control(f, shown, chosen));
        }
        if (f.Problem is not null && (chosen is null || !_draft.Changes(f)))
            box.Children.Add(Ink(Words(f.Problem, Caption, wrap: true, top: 2), PanelTokens.StatusReview));
        return box;
    }

    // ---- small pieces --------------------------------------------------------------------------------------------

    internal static C.Border Card(W.UIElement content, double top)
    {
        var b = new C.Border
        {
            Child = content, BorderThickness = new W.Thickness(1), CornerRadius = new W.CornerRadius(6),
            Padding = new W.Thickness(12, 8, 12, 10), Margin = new W.Thickness(0, top, 0, 0),
        };
        b.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgSurface);
        b.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.Line);
        return b;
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

    internal static C.TextBlock Words(string text, string token, bool semibold = false, bool wrap = false, double top = 0)
    {
        var t = EntryView.Typed(new C.TextBlock { Text = text, Margin = new W.Thickness(0, top, 0, 0) }, token);
        if (semibold)
            t.FontWeight = W.FontWeights.SemiBold;
        if (wrap)
            t.TextWrapping = W.TextWrapping.Wrap;
        return t;
    }

    internal static C.TextBlock Ink(C.TextBlock t, string token) => EntryView.Ink(t, token);

    internal static C.TextBlock Muted(string text, double top = 0, double bottom = 0, bool wrap = true)
    {
        var t = EntryView.Muted(text, top, bottom);
        t.TextWrapping = wrap ? W.TextWrapping.Wrap : W.TextWrapping.NoWrap;
        return t;
    }

    internal static C.TextBlock Overline(string text, double top)
    {
        var t = Ink(Words(text, "type.overline", top: top), PanelTokens.TextMuted);
        t.Margin = new W.Thickness(0, top, 0, 2);
        return t;
    }

    internal static C.DockPanel WithGlyph(PanelStatus status, W.UIElement words, double size)
    {
        var glyph = PanelLook.Glyph(status, size);
        glyph.Margin = new W.Thickness(0, 1, 6, 0);
        glyph.VerticalAlignment = W.VerticalAlignment.Top;
        var line = new C.DockPanel { LastChildFill = true };
        C.DockPanel.SetDock(glyph, C.Dock.Left);
        line.Children.Add(glyph);
        line.Children.Add(words);
        return line;
    }

    internal static C.Border Banner(PanelStatus status, string fill, string outline, W.UIElement words, double bottom, double top = 0)
    {
        var b = new C.Border
        {
            Child = WithGlyph(status, words, 16), BorderThickness = new W.Thickness(1), CornerRadius = new W.CornerRadius(4),
            Padding = new W.Thickness(8, 5, 8, 5), Margin = new W.Thickness(0, top, 0, bottom),
        };
        b.SetResourceReference(C.Border.BackgroundProperty, fill);
        b.SetResourceReference(C.Border.BorderBrushProperty, outline);
        return b;
    }
}
