using Gordium.Revit.Reading;
using W = System.Windows;
using C = System.Windows.Controls;
using I = System.Windows.Input;
using S = System.Windows.Shapes;

namespace Gordium.Revit.Addin;

/// <summary>What a list entry asks of the panel that shows it (the ResultsView): fold a place, zoom to a row's
/// elements, and a fold after the rows opened or closed. (A row's detail is its own view: DetailView.)</summary>
internal interface IListHost
{
    void Toggle(ListSection section);
    void ShowRow(RowItem row);

    /// <summary>A numbered fail's Show: every element of its failing results (the pane redesign, 2026-12-20).</summary>
    void ShowFail(FailItem fail);
    void FoldChanged(FoldItem fold);

    /// <summary>Whether a row is ticked "looked at" (the architect's note, never a verdict).</summary>
    bool IsLooked(string id);

    /// <summary>A row's "looked at" tick changed.</summary>
    void TickRow(ListRow row, bool ticked);

    /// <summary>A "What to fix" group or card, or a "By code" node, opened or folded (UI polish PR 3).</summary>
    void ToggleOpen(string key);

    /// <summary>The questions card's answers, chosen and not saved (UI polish changes 22, 23).</summary>
    SetupDraft Answers { get; }

    /// <summary>A question answered in the draft (<paramref name="answered"/>, its mark): the pane foot's Save words follow.</summary>
    void Answered(MarkDefinition answered);

    /// <summary>Open Project Information (Revit's own dialog).</summary>
    void OpenProjectInformation();

    /// <summary>The check sets chosen (a preset, a set turned on or off, a phase renamed): the list made again and
    /// the choice kept on Project Information.</summary>
    void PickSets(CheckSetChoice choice);

    /// <summary>The check sets the list is showing (the toggles read the choice they change from it), or null.</summary>
    CheckSetsShown? Sets { get; }

    /// <summary>"Next topic": the next topic opened (nothing closed, nothing cleared), the keyboard on it.</summary>
    void NextTopic(string from, string to);

    /// <summary>"Reorder or change topics": "What should Gordium check first?" again, from the choice shown.</summary>
    void ChooseTopics();

    /// <summary>"Reviewed" ticked or not on an Architect review row: the list made again and the ticks kept on
    /// Project Information (HandChecks). Never a pass.</summary>
    void TickHandCheck(ResultRow row, bool done);

    /// <summary>A section's "I checked the by-hand rules here" under Architect review (GOD-20): every open place of its rules to
    /// check by hand ticked or not, together, kept in one save. Never a pass.</summary>
    void TickHandChecks(IReadOnlyList<ResultRow> rows, bool done);

    /// <summary>An issue group's "Select all N in model" (GOD-17): every element its results name, selected together in
    /// Revit and zoomed to.</summary>
    void SelectAll(IssueGroup group);

    /// <summary>A type group's "Edit type" (GOD-17): Revit's Type Properties for its type (every instance of it changes).</summary>
    void EditType(IssueGroup group);
}

/// <summary>One item of the list's ItemsSource: what <see cref="EntryView"/> draws.</summary>
internal abstract class ListItem
{
    protected ListItem(IListHost host) => Host = host;

    internal IListHost Host { get; }

    /// <summary>What a screen reader says for this item and its tooltip, set on its list item (the container the
    /// keyboard focuses) by <see cref="EntryStyles"/>; null: the item's own words inside say it.</summary>
    internal virtual string? Spoken => null;

    internal virtual string? Tip => null;
}

internal sealed class HeadingItem(IListHost host, ListHeading heading) : ListItem(host)
{
    internal ListHeading Heading { get; } = heading;
}

internal sealed class SubItem(IListHost host, ListSubheading sub) : ListItem(host)
{
    internal ListSubheading Sub { get; } = sub;
}

/// <summary>A row (Enter or a double click opens its detail, DetailView, in place of the list).</summary>
internal sealed class RowItem(IListHost host, ListRow row, TreeMark? mark = null) : ListItem(host)
{
    internal ListRow Row { get; } = row;

    /// <summary>In the one tree: its status, what it needs and its depth (PaneTree); null elsewhere.</summary>
    internal TreeMark? Mark { get; } = mark;
}

/// <summary>A "What to fix" group's heading (UI polish PR 3).</summary>
internal sealed class FixGroupItem(IListHost host, FixGroupEntry entry) : ListItem(host)
{
    internal FixGroupEntry Entry { get; } = entry;

    internal override string? Spoken => ResultViewList.Spoken(Entry);
}

/// <summary>One card of an open "What to fix" group.</summary>
internal sealed class FixCardItem(IListHost host, FixCardEntry entry) : ListItem(host)
{
    internal FixCardEntry Entry { get; } = entry;

    internal override string? Spoken => ResultViewList.Spoken(Entry);

    internal override string? Tip => ResultViewList.Tip(Entry);
}

/// <summary>One node of "By code".</summary>
internal sealed class CodeNodeItem(IListHost host, CodeNodeEntry entry) : ListItem(host)
{
    internal CodeNodeEntry Entry { get; } = entry;

    internal override string? Spoken => ResultViewList.Spoken(Entry);

    internal override string? Tip => Entry.Counts is not null ? ResultViewList.TreeTip(Entry) : ResultViewList.Tip(Entry);
}

/// <summary>One question of the questions card (UI polish changes 22, 23).</summary>
internal sealed class QuestionItem(IListHost host, QuestionEntry entry) : ListItem(host)
{
    internal QuestionEntry Entry { get; } = entry;

    internal override string? Spoken => ResultViewList.Spoken(Entry);

    internal override string? Tip => Entry.Question.Card.Why is { } why ? $"{Entry.Question.Card.Headline}\n\nWhy: {why}" : null;
}

/// <summary>A typed answer's box (its Tag): the field it answers, and whether the pane is setting it to the answer typed
/// in the same question shown elsewhere (two open topics: review round 1), which is never the architect's own choice.</summary>
internal sealed class TypedAnswer(SetupField field)
{
    internal SetupField Field { get; } = field;

    internal bool Syncing { get; set; }
}

/// <summary>"+ N more questions".</summary>
internal sealed class MoreQuestionsItem(IListHost host, MoreQuestionsEntry entry) : ListItem(host)
{
    internal MoreQuestionsEntry Entry { get; } = entry;

    internal override string? Spoken => ResultViewList.Spoken(Entry);
}

/// <summary>One line per rule (its places when opened: RuleLineEntry).</summary>
internal sealed class RuleLineItem(IListHost host, RuleLineEntry entry) : ListItem(host)
{
    internal RuleLineEntry Entry { get; } = entry;

    internal override string? Spoken => ResultViewList.Spoken(Entry);
}

/// <summary>"Fails, every topic · 2 rules (3 places)", the head of the fails pinned at the top of Topics (never selected).</summary>
internal sealed class PinnedFailsItem(IListHost host, PinnedFailsEntry entry) : ListItem(host)
{
    internal PinnedFailsEntry Entry { get; } = entry;

    internal override string? Spoken => Entry.Words;
}

/// <summary>"10 topics not shown": the topics turned off, folded into one line (opened by click or the keyboard).</summary>
internal sealed class OffTopicsItem(IListHost host, OffTopicsEntry entry) : ListItem(host)
{
    internal OffTopicsEntry Entry { get; } = entry;

    internal override string? Spoken => ResultViewList.Spoken(Entry);
}

/// <summary>"3 answers settle 14 of 18 rules here" over a topic's asks (TopicAsks): reached by the keyboard, as the topics
/// view's other lines of words are (review round 1).</summary>
internal sealed class TopicAskItem(IListHost host, TopicAskEntry entry) : ListItem(host)
{
    internal TopicAskEntry Entry { get; } = entry;

    internal override string? Spoken => Entry.Asks.Words;
}

/// <summary>"3 more for topics that are off" under the questions (docs/decisions/2026-12-04_check_first_topics.md).</summary>
internal sealed class OffQuestionsItem(IListHost host, OffQuestionsEntry entry) : ListItem(host)
{
    internal OffQuestionsEntry Entry { get; } = entry;

    internal override string? Spoken => ResultViewList.Spoken(Entry);
}

/// <summary>The topics view's first line (PR 3).</summary>
internal sealed class TopicsStripItem(IListHost host, TopicsStripEntry entry) : ListItem(host)
{
    internal TopicsStripEntry Entry { get; } = entry;

    internal override string? Spoken => ResultViewList.Spoken(Entry);
}

/// <summary>One topic's heading in the topics view.</summary>
internal sealed class TopicItem(IListHost host, TopicEntry entry) : ListItem(host)
{
    internal TopicEntry Entry { get; } = entry;

    internal override string? Spoken => ResultViewList.Spoken(Entry);

    internal override string? Tip => Entry.Box.Set?.Covers;
}

/// <summary>"+ N more comply" under an open topic.</summary>
internal sealed class TopicMoreItem(IListHost host, TopicMoreEntry entry) : ListItem(host)
{
    internal TopicMoreEntry Entry { get; } = entry;

    internal override string? Spoken => ResultViewList.Spoken(Entry);
}

/// <summary>"Next topic" at the foot of an open topic.</summary>
internal sealed class TopicNextItem(IListHost host, TopicNextEntry entry) : ListItem(host)
{
    internal TopicNextEntry Entry { get; } = entry;

    internal override string? Spoken => ResultViewList.Spoken(Entry);
}

/// <summary>"Still open: …" at the foot of the topics.</summary>
internal sealed class StillOpenItem(IListHost host, StillOpenEntry entry) : ListItem(host)
{
    internal StillOpenEntry Entry { get; } = entry;

    internal override string? Spoken => ResultViewList.Spoken(Entry);
}

/// <summary>The questions card's foot: the scope note, Save and check again, Open Project Information.</summary>
internal sealed class AnswerFootItem(IListHost host, AnswerFootEntry entry) : ListItem(host)
{
    internal AnswerFootEntry Entry { get; } = entry;

    internal override string? Spoken => ResultViewList.Spoken(Entry);
}

/// <summary>The check sets' fold (what is chosen; open: each set's toggle).</summary>
internal sealed class CheckSetsItem(IListHost host, CheckSetsEntry entry) : ListItem(host)
{
    internal CheckSetsEntry Entry { get; } = entry;

    internal override string? Spoken => ResultViewList.Spoken(Entry);

    internal override string? Tip => ResultViewList.Tip(Entry);
}

/// <summary>One set's toggle.</summary>
internal sealed class SetToggleItem(IListHost host, SetToggleEntry entry) : ListItem(host)
{
    internal SetToggleEntry Entry { get; } = entry;

    internal override string? Spoken => ResultViewList.Spoken(Entry);

    internal override string? Tip => ResultViewList.Tip(Entry);
}

/// <summary>The phases' names, editable.</summary>
internal sealed class PhaseNamesItem(IListHost host, PhaseNamesEntry entry) : ListItem(host)
{
    internal PhaseNamesEntry Entry { get; } = entry;

    internal override string? Spoken => ResultViewList.Spoken(Entry);
}

/// <summary>The line of the fails in sets turned off, with Show.</summary>
internal sealed class OffFailsItem(IListHost host, OffFailsEntry entry) : ListItem(host)
{
    internal OffFailsEntry Entry { get; } = entry;

    internal override string? Spoken => ResultViewList.Spoken(Entry);
}

// ---- the calm pane's entries (2026-12-07: CalmPane) --------------------------------------------------------------

/// <summary>The filter buttons under the verdict (the one tree, 2026-12-14: PaneTree).</summary>
internal sealed class FilterBarItem(IListHost host, FilterBarEntry entry) : ListItem(host)
{
    internal FilterBarEntry Entry { get; } = entry;

    internal override string? Spoken => ResultViewList.Spoken(Entry);
}

/// <summary>A section's "Reviewed by you (N)", folded (GOD-12 item 2b).</summary>
internal sealed class CheckedByYouItem(IListHost host, CheckedByYouEntry entry) : ListItem(host)
{
    internal CheckedByYouEntry Entry { get; } = entry;

    internal override string? Spoken => ResultViewList.Spoken(Entry);
}

/// <summary>A section's "I checked the by-hand rules here" under Architect review (GOD-20).</summary>
internal sealed class HandSectionTickItem(IListHost host, HandSectionTickEntry entry) : ListItem(host)
{
    internal HandSectionTickEntry Entry { get; } = entry;

    internal override string? Spoken => ResultViewList.Spoken(Entry);
}

/// <summary>The Architect review filter's first line: what the list is, and that Reviewed never makes a rule pass (GOD-30).</summary>
internal sealed class ReviewIntroItem(IListHost host, ReviewIntroEntry entry) : ListItem(host)
{
    internal ReviewIntroEntry Entry { get; } = entry;

    internal override string? Spoken => ReviewIntroEntry.Words;
}

/// <summary>A rule's repeated results with one cause, as one row (GOD-17: IssueGroupEntry).</summary>
internal sealed class IssueGroupItem(IListHost host, IssueGroupEntry entry) : ListItem(host)
{
    internal IssueGroupEntry Entry { get; } = entry;

    internal override string? Spoken => ResultViewList.Spoken(Entry);

    internal override string? Tip => IssueGroups.Tip;
}

/// <summary>One blocker at the tree's top (GOD-18: BlockerEntry), opening the filter that lists it.</summary>
internal sealed class BlockerItem(IListHost host, BlockerEntry entry) : ListItem(host)
{
    internal BlockerEntry Entry { get; } = entry;

    internal override string? Spoken => ResultViewList.Spoken(Entry);

    internal override string? Tip => Entry.Blocker.Owner is { } o ? Blockers.OwnerTip(o) : null;
}

/// <summary>"What holds most results back", over the blockers (GOD-18).</summary>
internal sealed class BlockersHeadItem(IListHost host, BlockersHeadEntry entry) : ListItem(host)
{
    internal BlockersHeadEntry Entry { get; } = entry;

    internal override string? Spoken => Blockers.HeadWords;
}

// ---- the fails' letter and a filter's grey lines (the pane redesign, 2026-12-20: FailLetter) -------------------

/// <summary>One numbered fail, with Show.</summary>
internal sealed class FailItemItem(IListHost host, FailItemEntry entry) : ListItem(host)
{
    internal FailItemEntry Entry { get; } = entry;

    internal override string? Spoken => ResultViewList.Spoken(Entry);
}

/// <summary>A book's heading over its fails, where two books fail.</summary>
internal sealed class FailHeadItem(IListHost host, FailHeadEntry entry) : ListItem(host)
{
    internal FailHeadEntry Entry { get; } = entry;

    internal override string? Spoken => ResultViewList.Spoken(Entry);
}

/// <summary>"No rules fail.".</summary>
internal sealed class NoFailsItem(IListHost host, NoFailsEntry entry) : ListItem(host)
{
    internal NoFailsEntry Entry { get; } = entry;

    internal override string? Spoken => ResultViewList.Spoken(Entry);
}

/// <summary>An overline: "Fails, in section order", "By code book · counts are rules".</summary>
internal sealed class OverlineItem(IListHost host, OverlineEntry entry) : ListItem(host)
{
    internal OverlineEntry Entry { get; } = entry;

    internal override string? Spoken => ResultViewList.Spoken(Entry);
}

/// <summary>A book the filter shows nothing of, its grey line.</summary>
internal sealed class HiddenBookItem(IListHost host, HiddenBookEntry entry) : ListItem(host)
{
    internal HiddenBookEntry Entry { get; } = entry;

    internal override string? Spoken => ResultViewList.Spoken(Entry);
}

/// <summary>"› Details: counts and facts".</summary>
internal sealed class DetailsItem(IListHost host, DetailsEntry entry) : ListItem(host)
{
    internal DetailsEntry Entry { get; } = entry;

    internal override string? Spoken => ResultViewList.Spoken(Entry);
}

/// <summary>The top of the open Details (the code menu, Search, the facts, the full counts), made by the pane afresh
/// each time it scrolls into view.</summary>
internal sealed class DetailsTopItem(IListHost host, Func<W.UIElement> build) : ListItem(host)
{
    internal Func<W.UIElement> Build { get; } = build;

    internal override string? Spoken => DetailsTopEntry.Spoken;
}


/// <summary>The list's first entry: the worker's state and counts, made afresh each time it scrolls into view.</summary>
internal sealed class SummaryItem(IListHost host, Func<W.UIElement> build) : ListItem(host)
{
    internal Func<W.UIElement> Build { get; } = build;
}

/// <summary>The "Fix these first" cause cards (CauseCardsView), made afresh each time they scroll into view.</summary>
internal sealed class CausesItem(IListHost host, Func<W.UIElement> build) : ListItem(host)
{
    internal Func<W.UIElement> Build { get; } = build;
}

/// <summary>A fold after the rows (what wasn't read from the model, the details), its open state kept here so a
/// virtualized container made again shows it as the architect left it.</summary>
internal sealed class FoldItem(IListHost host, string title, Func<W.UIElement> build) : ListItem(host)
{
    internal string Title { get; } = title;

    internal Func<W.UIElement> Build { get; } = build;

    internal bool Open { get; set; }
}

/// <summary>Chooses each container's style from the panel's dictionary: a row is a card that can be selected
/// (list.row); a heading, a sub-heading or a fold is plain, never selected or focused (list.heading).</summary>
internal sealed class EntryStyles : C.StyleSelector
{
    public override W.Style SelectStyle(object item, W.DependencyObject container)
    {
        var c = (W.FrameworkElement)container;
        // the words on the list item itself, the element the keyboard focuses and a screen reader reads (review round
        // 5); set every time, so a container reused for another item never keeps the last one's words
        if (item is ListItem { Spoken: { } spoken } li)
        {
            W.Automation.AutomationProperties.SetName(c, spoken);
            c.ToolTip = li.Tip;
        }
        else
        {
            c.ClearValue(W.Automation.AutomationProperties.NameProperty);
            c.ClearValue(W.FrameworkElement.ToolTipProperty);
        }
        return (W.Style)c.FindResource(item switch
        {
            RowItem => "list.row",
            CheckSetsItem or OffFailsItem or SetToggleItem => "list.opener",       // the check sets: reached by the keyboard too
            FixGroupItem or FixCardItem or CodeNodeItem or QuestionItem or MoreQuestionsItem or OffQuestionsItem or AnswerFootItem => "list.opener",   // reached and opened by the keyboard too
            ChapterItem or ClauseItem or ClauseMoreItem => "list.opener",                    // the chapters view's openers too
            TopicsStripItem or TopicItem or TopicMoreItem or TopicNextItem or StillOpenItem or TopicAskItem or OffTopicsItem
                or RuleLineItem => "list.opener",   // the topics view's (PR 3, PR 4, PR 5, PR 6)
            FilterBarItem or DetailsItem or DetailsTopItem => "list.opener",       // the calm pane's: the filter buttons and Details
            CheckedByYouItem => "list.opener",                                     // a section's "Reviewed by you (N)" (GOD-12 item 2b)
            HandSectionTickItem => "list.opener",                                  // a section's "I checked the by-hand rules here" (GOD-20)
            IssueGroupItem => "list.opener",                                       // a rule's repeated results, one row (GOD-17)
            BlockerItem => "list.opener",                                          // a blocker, opening its filter (GOD-18)
            FailItemItem or NoFailsItem or HiddenBookItem => "list.opener",       // the fails' letter, a filter's grey lines
            ReviewIntroItem => "list.opener",                                      // Architect review's explainer: its words reached (GOD-30)
            // and its words a keyboard and a screen reader must reach: a clause's detail, a chapter's parts not checked,
            // a code's chapters not checked (never a chapter read as passed for want of them)
            ClauseDetailItem or ChapterEndItem { Entry.Gaps: not null } or NotCheckedItem or CodeBookItem => "list.opener",
            _ => "list.heading",
        });
    }
}

/// <summary>
/// One entry of the results list, drawn in code from its item (the DataTemplate's only element: the list is a
/// virtualized ListBox, so an entry is made only when it scrolls into view, and a container is reused for another
/// item, when this redraws). Every colour is a token (SetResourceReference), every status its glyph and its words.
/// </summary>
public sealed class EntryView : C.Border
{
    public EntryView() => DataContextChanged += (_, _) => Draw();

    /// <summary>The list's one item template: an EntryView, which draws whatever item it is given.</summary>
    internal static W.DataTemplate Template()
    {
        var t = new W.DataTemplate { VisualTree = new W.FrameworkElementFactory(typeof(EntryView)) };
        t.Seal();
        return t;
    }

    private void Draw()
    {
        Child = DataContext switch
        {
            HeadingItem h => Heading(h),
            SubItem s => Sub(s),
            RowItem r => Row(r),
            FoldItem f => Fold(f),
            SummaryItem m => Summary(m),
            CausesItem c => Causes(c),
            FixGroupItem g => FixGroupView(g),
            FixCardItem c => FixCardView(c),
            CodeNodeItem n => CodeNodeView(n),
            QuestionItem q => QuestionView(q),
            MoreQuestionsItem m => MoreQuestionsView(m),
            TopicAskItem a => TopicAskView(a),
            PinnedFailsItem pf => PinnedFailsView(pf),
            RuleLineItem rl => RuleLineView(rl),
            OffTopicsItem ot => OffTopicsView(ot),
            OffQuestionsItem o => OffQuestionsView(o),
            TopicsStripItem t => TopicsStripView(t),
            TopicItem t => TopicView_(t),
            TopicMoreItem m => TopicMoreView(m),
            TopicNextItem n => TopicNextView(n),
            StillOpenItem o => StillOpenView(o),
            AnswerFootItem f => AnswerFootView(f),
            CheckSetsItem s => CheckSetsView(s),
            SetToggleItem s => SetToggleView(s),
            PhaseNamesItem n => PhaseNamesView(n),
            OffFailsItem f => OffFailsView(f),
            FilterBarItem f => FilterBarView(f),
            DetailsItem d => DetailsView(d),
            CheckedByYouItem y => CheckedByYouView(y),
            HandSectionTickItem h => HandSectionTickView(h),
            ReviewIntroItem r => ReviewIntroView(r),
            IssueGroupItem g => IssueGroupView(g),
            BlockerItem b => BlockerView(b),
            BlockersHeadItem h => BlockersHeadView(h),
            DetailsTopItem t => DetailsTopView(t),
            FailItemItem f => FailItemView(f),
            FailHeadItem h => FailHeadView(h),
            NoFailsItem n => NoFailsView(n),
            OverlineItem o => OverlineView(o),
            HiddenBookItem h => HiddenBookView(h),
            CodeBookItem b => ChapterEntries.Book(b),
            ChapterItem c => ChapterEntries.Chapter(c),
            ClauseItem c => ChapterEntries.Clause(c),
            ClauseDetailItem d => ChapterEntries.Detail(d),
            ClauseMoreItem m => ChapterEntries.More(m),
            ChapterEndItem e => ChapterEntries.End(e),
            NotCheckedItem n => ChapterEntries.NotChecked(n),
            LogoItem => ChapterEntries.Logo(),
            _ => null,
        };
    }

    // ---- UI polish PR 3: the two views' entries -------------------------------------------------------------

    /// <summary>A line the whole of which opens or folds <paramref name="key"/> (a chevron when it can), its glyph
    /// and words; never selected.</summary>
    private static C.DockPanel Opener(IListHost host, string key, bool canOpen, bool open, PanelStatus status, double glyph,
                                      W.Thickness margin)
    {
        var line = new C.DockPanel { Margin = margin };
        line.SetResourceReference(C.Panel.BackgroundProperty, PanelTokens.BgPane);   // the whole line takes the click
        var chevron = new S.Path
        {
            Width = 10, Height = 10, Margin = new W.Thickness(0, 0, 4, 0), VerticalAlignment = W.VerticalAlignment.Top,
            Data = W.Media.Geometry.Parse(open ? "M 2,3.5 L 5,6.5 L 8,3.5" : "M 3.5,2 L 6.5,5 L 3.5,8"),
            StrokeThickness = 1.5, StrokeStartLineCap = W.Media.PenLineCap.Round, StrokeEndLineCap = W.Media.PenLineCap.Round,
            Visibility = canOpen ? W.Visibility.Visible : W.Visibility.Hidden,
        };
        chevron.SetResourceReference(S.Shape.StrokeProperty, PanelTokens.TextMuted);
        C.DockPanel.SetDock(chevron, C.Dock.Left);
        line.Children.Add(chevron);
        var g = PanelLook.Glyph(status, glyph);
        g.Margin = new W.Thickness(0, 0, 6, 0);
        g.VerticalAlignment = W.VerticalAlignment.Top;
        g.ToolTip = StatusLook.Word(status);
        C.DockPanel.SetDock(g, C.Dock.Left);
        line.Children.Add(g);
        if (canOpen)
        {
            line.Cursor = I.Cursors.Hand;
            line.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                host.ToggleOpen(key);
            };
        }
        return line;
    }

    private static W.UIElement FixGroupView(FixGroupItem item)
    {
        var e = item.Entry;
        var line = Opener(item.Host, e.Key, canOpen: true, e.Open, e.Status, 14, new W.Thickness(0, 16, 0, 4));   // 16 between sections (change 44)
        var see = Typed(new C.TextBlock { Text = e.Open ? "Hide" : e.Group.SeeWords, Margin = new W.Thickness(8, 0, 0, 0) }, "type.caption");
        Ink(see, PanelTokens.Accent);
        C.DockPanel.SetDock(see, C.Dock.Right);
        line.Children.Add(see);
        // the kind of work, as its icon (change 46), in the text's colour: never a status colour
        if (ResultViewList.IconOf(e.Group.Kind) is { } kind)
        {
            var icon = PanelLook.Icon(kind, 14);
            icon.Margin = new W.Thickness(0, 1, 6, 0);
            icon.VerticalAlignment = W.VerticalAlignment.Top;
            C.DockPanel.SetDock(icon, C.Dock.Left);
            line.Children.Add(icon);
        }
        var words = new C.StackPanel();
        words.Children.Add(Ink(Typed(new C.TextBlock { Text = e.Group.Title, TextWrapping = W.TextWrapping.Wrap, FontWeight = W.FontWeights.SemiBold }, "type.body"),
                               e.Status == PanelStatus.NotChecked ? PanelTokens.TextMuted : PanelTokens.Text));
        if (e.Group.Sub is { } sub)
            words.Children.Add(Ink(Typed(new C.TextBlock { Text = sub, TextWrapping = W.TextWrapping.Wrap }, "type.caption"), PanelTokens.TextMuted));
        line.Children.Add(words);
        // its words for a screen reader are on its list item (EntryStyles: ResultViewList.Spoken)
        return line;
    }

    private static W.UIElement FixCardView(FixCardItem item)
    {
        var e = item.Entry;
        var line = Opener(item.Host, e.Key, canOpen: true, e.Open, e.Status, 11, new W.Thickness(14, 2, 0, 2));
        var count = Typed(new C.TextBlock { Text = PaneWords.RulesAndPlaces(e.Card.Rows), Margin = new W.Thickness(8, 0, 0, 0) }, "type.caption");   // by rule (decision 5)
        Ink(count, PanelTokens.TextMuted);
        C.DockPanel.SetDock(count, C.Dock.Right);
        line.Children.Add(count);
        // the headline on one line (change 25), the checker's words behind it on hover ("Why?")
        var head = Typed(new C.TextBlock { Text = e.Card.Title, TextTrimming = W.TextTrimming.CharacterEllipsis }, "type.body");
        line.ToolTip = ResultViewList.Tip(e);
        line.Children.Add(head);
        // its words for a screen reader are on its list item (EntryStyles: ResultViewList.Spoken)
        return line;
    }

    private static W.UIElement CodeNodeView(CodeNodeItem item)
    {
        var e = item.Entry;
        var n = e.Node;
        var top = e.Depth == 0 ? 10 : 2;
        var line = Opener(item.Host, e.Key, e.CanOpen, e.Open, e.Status, e.Depth == 0 ? 14 : 11,
                          new W.Thickness(14 * e.Depth, top, 0, 2));
        var words = new C.StackPanel();
        var title = ResultViewList.Title(n);
        var tree = e.Counts is not null;
        // the one tree's compact lines (2026-12-14): a book, chapter or section is ONE line, its name and its coloured
        // counts; its words (which code governs, what its rules came to, what isn't checked yet) are said by a screen
        // reader and on hover, and each book's under Details (CalmPane.Coverage)
        words.Children.Add(Ink(Typed(new C.TextBlock
        {
            Text = title, TextWrapping = tree ? W.TextWrapping.NoWrap : W.TextWrapping.Wrap,
            TextTrimming = tree ? W.TextTrimming.CharacterEllipsis : W.TextTrimming.None, Tag = tree ? TreeLineTag : null,
            FontWeight = e.Depth == 0 ? W.FontWeights.SemiBold : W.FontWeights.Normal,
        }, "type.body"), n.Greyed ? PanelTokens.TextMuted : PanelTokens.Text));
        if (!tree && n.Note is { } note)                         // which code governs, the law's quoted words on hover
            words.Children.Add(Ink(Typed(new C.TextBlock { Text = note, TextWrapping = W.TextWrapping.Wrap, ToolTip = n.NoteTooltip }, "type.caption"), PanelTokens.TextMuted));
        if (!tree)
            words.Children.Add(Ink(Typed(new C.TextBlock { Text = n.Line, TextWrapping = W.TextWrapping.Wrap }, "type.caption"), PanelTokens.TextMuted));
        if (n.Scope is { } scope)                                // the scope note, once, under the book it is said of: a warning,
                                                                 // kept in the tree (render 14s)
        {
            var scopeNote = ScopeNote(scope);
            scopeNote.Margin = new W.Thickness(0, 4, 0, 2);
            words.Children.Add(scopeNote);
        }
        if (tree)
        {
            line.Children[1].Visibility = W.Visibility.Collapsed;            // the edge and the counts say its status
            var counts = TreeCounts(e.Counts!, e.Status == PanelStatus.Stale);
            if (PaneTree.Aside(n) is { } aside)                  // a greyed line's words, or the grey mark of a part not checked
                counts.Children.Add(Ink(Typed(new C.TextBlock
                {
                    Text = aside, Tag = TreeAsideTag, Margin = new W.Thickness(counts.Children.Count == 0 ? 0 : 8, 0, 0, 0),
                    ToolTip = PaneTree.AsideTip(n),                     // the mark's words on hover (GOD-12 item 6)
                }, Caption), PanelTokens.TextMuted));
            C.DockPanel.SetDock(counts, C.Dock.Right);
            line.Children.Add(counts);
        }
        line.Children.Add(words);
        // which code governs and the law's words: said and shown on its list item (EntryStyles: ResultViewList.Spoken,
        // Tip, review round 5), and on hover here; a tree line's own words too
        line.ToolTip = tree ? ResultViewList.TreeTip(e) : ResultViewList.Tip(e);
        if (!tree)
            return line;
        line.Margin = new W.Thickness(4 + 14 * e.Depth, top, 0, 2);
        return Edged(line, e.Edge ?? RowStatus.NotChecked, e.Status == PanelStatus.Stale);
    }

    // ---- UI polish changes 22 to 24: the questions asked in the card --------------------------------------------

    /// <summary>One question: its words, "N results" (opens to them), and its field's control (a dropdown, Yes / No, a
    /// box) or why there is none. A choice goes to the draft only: nothing is written until Save.</summary>
    private static W.UIElement QuestionView(QuestionItem item)
    {
        var e = item.Entry;
        var q = e.Question;
        var box = new C.StackPanel { Margin = new W.Thickness(28, 8, 4, 2) };
        var head = new C.DockPanel();
        var count = Typed(new C.TextBlock
        {
            // counted by rule, the places in brackets (Ben's decision 5 of 2026-12-06)
            // "Asked by 67 rules": what asks it, never what answering it alone settles (client-model eval of 2026-12-08)
            Text = ProjectQuestions.AskedByWords(q.Card.Rows) + (e.Books > 1 ? $" · in {e.Books} books" : ""), Margin = new W.Thickness(8, 0, 0, 0),
            Cursor = e.OnRow ? null : I.Cursors.Hand,
            ToolTip = e.OnRow ? null : e.Open ? "Hide the results that ask it" : $"See the {PaneWords.RulesAndPlaces(q.Card.Rows)} that ask it",
        }, "type.caption");
        Ink(count, e.OnRow ? PanelTokens.TextMuted : PanelTokens.Accent);
        // on its row in the one tree, the results that ask it are the tree's own: nothing more to open
        if (!e.OnRow)
            count.MouseLeftButtonDown += (_, a) =>
            {
                a.Handled = true;
                item.Host.ToggleOpen(e.Key);
            };
        C.DockPanel.SetDock(count, C.Dock.Right);
        head.Children.Add(count);
        head.Children.Add(Typed(new C.TextBlock { Text = q.Card.Headline, TextWrapping = W.TextWrapping.Wrap }, Body));
        box.Children.Add(head);
        if (q.Field is { } f)
        {
            var chosen = item.Host.Answers.Chosen(f.Mark);
            box.Children.Add(AnswerControl(q.Card.Headline, f, chosen ?? f.CurrentChoice?.Value ?? f.Current, item.Host.Answers, () => item.Host.Answered(f.Mark)));
            foreach (var note in QuestionNotes(q, f, item.Host.Answers, stale: e.Status == PanelStatus.Stale))
                box.Children.Add(note);
        }
        else
            box.Children.Add(Muted(ProjectQuestions.NoField, top: 2));
        return box;
    }

    /// <summary>The lines under a question's control, on its card and on its result's page alike: the problem its field
    /// holds (until an answer chosen changes it), and, when the field already holds a value and the checker still asks,
    /// why (GOD-12 item 4).</summary>
    internal static IEnumerable<W.UIElement> QuestionNotes(ProjectQuestion q, SetupField f, SetupDraft answers, bool stale)
    {
        var chosen = answers.Chosen(f.Mark);
        if (f.Problem is not null && (chosen is null || !answers.Changes(f)))
            yield return Ink(Typed(new C.TextBlock { Text = f.Problem, TextWrapping = W.TextWrapping.Wrap, Margin = new W.Thickness(0, 3, 0, 0) }, Caption), PanelTokens.StatusReview);
        if (ProjectQuestions.StillAsked(q, changed: chosen is not null && answers.Changes(f), stale: stale) is { } still)
            yield return Ink(Typed(new C.TextBlock { Text = still, TextWrapping = W.TextWrapping.Wrap, Margin = new W.Thickness(0, 3, 0, 0), Tag = StillAskedTag }, Caption), PanelTokens.TextMuted);
    }

    /// <summary>A question's control, as the Setup form's (the same field, the same allowed values), on its card and on its
    /// result's page alike: every choice goes to <paramref name="answers"/> (the pane's draft), then
    /// <paramref name="answered"/> is told; nothing is written until the pane foot's Save.</summary>
    internal static W.UIElement AnswerControl(string name, SetupField f, string? shown, SetupDraft answers, Action answered)
    {
        switch (f.Kind)
        {
            case FieldKind.Choice when f.Many:
                // the occupancy groups, ticked as in the Setup form (a list of groups, never one chosen for them all)
                return SetupControls.GroupTicks(name, f.Choices, shown, (_, value) =>
                {
                    answers.Choose(f.Mark, value);
                    answered();                             // #447: the question's other copies (another open topic) redrawn
                });
            case FieldKind.Choice:
            case FieldKind.YesNo:
                // answered in place (Decision 6): a No | Yes switch with both sides empty, or "Choose… ▾" with "Clear answer"
                // for any other answers; drawn again from the draft after each click, nothing written until Save
                return LiveAnswer(name, f, answers, answered);
            default:
            {
                var number = f.Kind is FieldKind.Number or FieldKind.Feet;
                var text = new C.TextBox
                {
                    Text = shown ?? "", Tag = new TypedAnswer(f), Margin = new W.Thickness(0, 4, 0, 0), MinWidth = number ? 90 : 0, MaxWidth = number ? 120 : double.PositiveInfinity,
                    HorizontalAlignment = number ? W.HorizontalAlignment.Left : W.HorizontalAlignment.Stretch,
                };
                // a length (or an area, #193) is typed in the project's unit, said beside the box as the Setup form's label
                // says it (review round 1: "20" in a metric project is 20 m), and feet (square feet) when Gordium can't read it
                var unit = f.Kind == FieldKind.Feet ? f.LengthUnit : null;
                W.Automation.AutomationProperties.SetName(text, unit is null ? name : $"{name}, in {unit.Words}");
                // the draft follows every keystroke (an emptied box chooses nothing), Save's words with it
                text.TextChanged += (_, _) =>
                {
                    if (text.Tag is TypedAnswer { Syncing: true })
                        return;                                  // kept in step with the same question elsewhere: no choice
                    if (text.Text.Trim().Length == 0)
                        answers.Forget(f.Mark);
                    else
                        answers.Choose(f.Mark, text.Text);
                    answered();
                };
                if (unit is null)
                    return text;
                var row = new C.StackPanel { Orientation = C.Orientation.Horizontal };
                row.Children.Add(text);
                var symbol = Muted(ProjectQuestions.UnitWords(unit));
                symbol.Margin = new W.Thickness(6, 6, 0, 0);
                row.Children.Add(symbol);
                return row;
            }
        }
    }

    /// <summary>A question's answer control drawn in place (Decision 6, Ben 2026-12-20): a yes/no question's No | Yes
    /// switch, both sides empty until answered, with an undo arrow beside a changed answer (<see cref="YesNoSwitch.Answer"/>,
    /// GOD-54), else the "Choose… ▾" menu (<see cref="AnswerSwitch.Menu"/>); a click chooses into <paramref name="answers"/>
    /// (the pane's draft: nothing is written until "Save N answers and check"), then <paramref name="answered"/> is told
    /// and the control is drawn again from the draft, the keyboard kept on the part clicked (the side, the menu).
    /// Used on the question cards and on a result's detail page alike.</summary>
    internal static W.UIElement LiveAnswer(string name, SetupField f, SetupDraft answers, Action answered)
    {
        var box = new C.ContentControl { Focusable = false, Margin = new W.Thickness(0, 4, 0, 0), HorizontalAlignment = W.HorizontalAlignment.Left };
        void Draw(W.FrameworkElement? used)
        {
            var chosen = answers.Chosen(f.Mark);
            var held = ChooseMenu.Held(f);
            void Choose(W.FrameworkElement control, string value)
            {
                answers.Choose(f.Mark, value);
                answered();
                Draw(control);
            }
            void Forget(W.FrameworkElement control)
            {
                answers.Forget(f.Mark);
                answered();
                Draw(control);
            }
            W.FrameworkElement control = f.Kind == FieldKind.YesNo && YesNoSwitchState.Fits(f.Choices)
                ? YesNoSwitch.Answer(name, f.Choices, chosen, held, Choose, Forget)
                : AnswerSwitch.Menu(name, f.Choices, chosen, held, Choose, Forget);
            box.Content = control;
            if (used is not null)
            {
                // the same part in the control drawn again, by its accessible name (a side is "<question>: Yes")
                var usedName = W.Automation.AutomationProperties.GetName(used);
                control.Dispatcher.BeginInvoke(() =>
                {
                    W.UIElement? target = AnswerSwitch.Box(control)
                        ?? (W.UIElement?)YesNoSwitch.Sides(control).FirstOrDefault(s => W.Automation.AutomationProperties.GetName(s) == usedName)
                        ?? YesNoSwitch.Sides(control).FirstOrDefault();
                    target?.Focus();
                }, W.Threading.DispatcherPriority.Loaded);      // as the pane's steps (ResultsPane.StepPriority): never Input
            }
        }
        Draw(null);
        box.Tag = new LiveAnswerBox(f.Mark, () => Draw(null));
        return box;
    }

    /// <summary>A control drawn by <see cref="LiveAnswer"/>: its question's mark, and how to draw it again from the draft
    /// (the same question answered in another copy, on a result's page or in another open topic, shows the same answer).</summary>
    internal sealed record LiveAnswerBox(MarkDefinition Mark, Action Redraw);

    // ---- check sets (docs/decisions/2026-11-29_check_sets.md) --------------------------------------------------

    /// <summary>"Check sets: Schematic design · 6 of 15 sets on", opening to the toggles; the next phase suggested
    /// under it (a link, never required).</summary>
    private static W.UIElement CheckSetsView(CheckSetsItem item)
    {
        var e = item.Entry;
        var box = new C.StackPanel { Margin = new W.Thickness(0, 6, 0, 2), Tag = CheckSetsTag };
        var line = Opener(item.Host, e.Key, canOpen: true, e.Open, PanelStatus.NotApplicable, 12, new W.Thickness(0));
        line.Children[1].Visibility = W.Visibility.Collapsed;              // a choice, not a status: no glyph
        var hide = Typed(new C.TextBlock { Text = e.Open ? "Hide" : "Choose", Margin = new W.Thickness(8, 0, 0, 0) }, Caption);
        Ink(hide, PanelTokens.Accent);
        C.DockPanel.SetDock(hide, C.Dock.Right);
        line.Children.Add(hide);
        line.Children.Add(Typed(new C.TextBlock { Text = "Check sets: " + e.Words, TextWrapping = W.TextWrapping.Wrap, FontWeight = W.FontWeights.SemiBold }, Body));
        box.Children.Add(line);
        if (e.NextWords is { } next && e.Sets.Next is { } preset)
        {
            var go = CauseCardsView.Link(next, () => item.Host.PickSets(e.Sets.Choice.Pick(preset.Key)));
            go.Margin = new W.Thickness(28, 4, 0, 0);
            box.Children.Add(go);
        }
        return box;
    }

    /// <summary>The check sets' fold's tag (the renders find it by it).</summary>
    internal const string CheckSetsTag = "pane.check_sets";

    /// <summary>One set: a box to tick (on: listed), its name, its counts; what it covers on hover.</summary>
    private static W.UIElement SetToggleView(SetToggleItem item)
    {
        var c = item.Entry.Count;
        var box = new ClickTick { IsChecked = c.On, Margin = new W.Thickness(28, 3, 0, 3), VerticalContentAlignment = W.VerticalAlignment.Top };
        var words = new C.StackPanel();
        words.Children.Add(Typed(new C.TextBlock { Text = c.Set.Name, TextWrapping = W.TextWrapping.Wrap }, Body));
        words.Children.Add(Muted(c.Words));
        box.Content = words;
        W.Automation.AutomationProperties.SetName(box, $"{c.Set.Name}, {c.Words}");
        box.Click += (_, a) =>
        {
            a.Handled = true;
            if (item.Host.Sets is { } sets)
                item.Host.PickSets(sets.Choice.Toggle(c.Set.Key, box.IsChecked == true, sets.Catalog));
        };
        return box;
    }

    /// <summary>The phases' names: one box each (blank: the name Gordium gives), and Save names.</summary>
    private static W.UIElement PhaseNamesView(PhaseNamesItem item)
    {
        var sets = item.Entry.Sets;
        var box = new C.StackPanel { Margin = new W.Thickness(28, 8, 4, 6) };
        box.Children.Add(Muted("Your firm's names for the phases (blank: Gordium's):"));
        var fields = new List<(PhasePreset Preset, C.TextBox Box)>();
        foreach (var p in sets.Catalog.Presets)
        {
            var row = new C.DockPanel { Margin = new W.Thickness(0, 4, 0, 0) };
            var label = Muted(p.Name);
            label.Width = 140;
            C.DockPanel.SetDock(label, C.Dock.Left);
            row.Children.Add(label);
            var text = new C.TextBox
            {
                Text = sets.Choice.Names.TryGetValue(p.Key, out var n) ? n : "", MaxLength = CheckSetChoice.NameMax, MinWidth = 90,
            };
            W.Automation.AutomationProperties.SetName(text, $"Name for {p.Name}");
            row.Children.Add(text);
            box.Children.Add(row);
            fields.Add((p, text));
        }
        var save = new C.Button { Content = "Save names", Padding = new W.Thickness(10, 2, 10, 2), Margin = new W.Thickness(0, 6, 0, 0), HorizontalAlignment = W.HorizontalAlignment.Left };
        save.Click += (_, a) =>
        {
            a.Handled = true;
            var choice = sets.Choice;
            foreach (var (p, text) in fields)
                choice = choice.Rename(p.Key, text.Text);
            item.Host.PickSets(choice);
        };
        box.Children.Add(save);
        box.MouseLeftButtonDown += (_, a) => a.Handled = true;              // never selected
        return box;
    }

    /// <summary>"2 rules fail in sets you've turned off" with the fails' glyph, and Show (Hide).</summary>
    private static W.UIElement OffFailsView(OffFailsItem item)
    {
        var e = item.Entry;
        var line = Opener(item.Host, e.Key, canOpen: true, e.Open, e.Status, 14, new W.Thickness(0, 8, 0, 4));
        var show = Typed(new C.TextBlock { Text = e.Open ? "Hide" : "Show", Margin = new W.Thickness(8, 0, 0, 0) }, Caption);
        Ink(show, PanelTokens.Accent);
        C.DockPanel.SetDock(show, C.Dock.Right);
        line.Children.Add(show);
        line.Children.Add(Typed(new C.TextBlock { Text = e.Words, TextWrapping = W.TextWrapping.Wrap, FontWeight = W.FontWeights.SemiBold }, Body));
        line.Tag = OffFailsTag;
        return line;
    }

    /// <summary>The off fails' line's tag (the renders find it by it).</summary>
    internal const string OffFailsTag = "pane.off_fails";

    /// <summary>The fold of the questions for topics that are off: "› 3 more for topics that are off" with Show (Hide),
    /// and what leaving them blank does.</summary>
    private static W.UIElement OffQuestionsView(OffQuestionsItem item)
    {
        var e = item.Entry;
        var box = new C.StackPanel { Margin = new W.Thickness(0, 6, 0, 2), Tag = OffQuestionsTag };
        var line = Opener(item.Host, e.Key, canOpen: true, e.Open, PanelStatus.NotApplicable, 12, new W.Thickness(28, 0, 0, 0));
        line.Children[1].Visibility = W.Visibility.Collapsed;              // a fold, not a status: no glyph
        var show = Typed(new C.TextBlock { Text = e.Open ? "Hide" : "Show", Margin = new W.Thickness(8, 0, 0, 0) }, Caption);
        Ink(show, PanelTokens.Accent);
        C.DockPanel.SetDock(show, C.Dock.Right);
        line.Children.Add(show);
        line.Children.Add(Typed(new C.TextBlock { Text = e.Words, TextWrapping = W.TextWrapping.Wrap, FontWeight = W.FontWeights.SemiBold }, Body));
        box.Children.Add(line);
        var blank = Muted(ProjectQuestions.OffBlank, top: 2);
        blank.Margin = new W.Thickness(56, 2, 0, 0);
        box.Children.Add(blank);
        return box;
    }

    // ---- the topics, in the architect's order (docs/decisions/2026-12-04_check_first_topics.md, PR 3) --------------

    /// <summary>The topics' tags (the renders find them by them).</summary>
    internal const string TopicTag = "pane.topic";
    internal const string TopicOffTag = "pane.topic_off";
    internal const string TopicNextTag = "pane.topic_next";
    internal const string StillOpenTag = "pane.still_open";
    internal const string ChooseTopicsTag = "pane.choose_topics";

    /// <summary>A strip of the topics on (one bar each, coloured by its glyph's status), "1 topic needs review · 1 has a
    /// fail · 1 all clear", and "Reorder or change topics".</summary>
    private static W.UIElement TopicsStripView(TopicsStripItem item)
    {
        var v = item.Entry.View;
        var stale = item.Entry.Stale;
        var box = new C.StackPanel { Margin = new W.Thickness(0, 6, 0, 4) };
        var bars = new C.Primitives.UniformGrid { Rows = 1, Height = 5, Margin = new W.Thickness(0, 0, 0, 6) };
        foreach (var t in v.On)
        {
            var bar = new C.Border { CornerRadius = new W.CornerRadius(2), Margin = new W.Thickness(0, 0, 3, 0), ToolTip = $"{t.Title}: {t.Left(stale)}" };   // what is left, never a pass word (the calm pane's rule 2)

            bar.SetResourceReference(C.Border.BackgroundProperty, StatusLook.Bar(t.Status(stale)));
            bars.Children.Add(bar);
        }
        if (v.On.Count > 0)
            box.Children.Add(bars);
        box.Children.Add(Muted(v.Strip(stale)));
        var choose = CauseCardsView.Link("Reorder or change topics", () => item.Host.ChooseTopics());
        choose.Tag = ChooseTopicsTag;
        choose.Margin = new W.Thickness(0, 4, 0, 0);
        box.Children.Add(choose);
        return box;
    }

    /// <summary>A topic's heading: open or folded, its status glyph, its number and name, its badge on the right.</summary>
    private static W.UIElement TopicView_(TopicItem item)
    {
        var e = item.Entry;
        var line = Opener(item.Host, e.Key, canOpen: true, e.Open, e.Status, 14, new W.Thickness(0, 10, 0, 4));
        line.Tag = TopicTag;
        // a topic turned off with nothing failing: no status glyph and a plain badge ("Off: 25 not shown"), never drawn
        // as a verdict (UX audit of 2026-12-06); its fails, when it has some, keep their glyph and colour
        var plain = !e.Box.On && e.Box.Set is not null && e.Box.Fails == 0;
        if (plain)
            line.Children[1].Visibility = W.Visibility.Hidden;
        var badge = new C.Border { BorderThickness = new W.Thickness(1), CornerRadius = new W.CornerRadius(3), Padding = new W.Thickness(6, 0, 6, 1),
                                   Margin = new W.Thickness(8, 0, 0, 0), VerticalAlignment = W.VerticalAlignment.Top, Tag = plain ? TopicOffTag : null };
        badge.SetResourceReference(C.Border.BorderBrushProperty, plain ? PanelTokens.Line : StatusLook.Colour(e.Status));
        badge.Child = plain ? Muted(e.Badge) : Typed(new C.TextBlock { Text = e.Badge }, Caption);
        C.DockPanel.SetDock(badge, C.Dock.Right);
        line.Children.Add(badge);
        var title = Typed(new C.TextBlock { Text = e.Box.Title, TextWrapping = W.TextWrapping.Wrap, FontWeight = W.FontWeights.SemiBold }, Body);
        if (!e.Box.On)
            Ink(title, PanelTokens.TextMuted);
        line.Children.Add(title);
        return line;
    }

    private static W.UIElement TopicMoreView(TopicMoreItem item)
    {
        var e = item.Entry;
        var t = Typed(new C.TextBlock { Text = e.Words, Margin = new W.Thickness(28, 4, 0, 2), Cursor = I.Cursors.Hand }, Caption);
        Ink(t, PanelTokens.Accent);
        t.MouseLeftButtonDown += (_, a) =>
        {
            a.Handled = true;
            item.Host.ToggleOpen(e.Key);
        };
        return t;
    }

    /// <summary>"Next topic →" (the last topic says so): opens the next, closing nothing; a topic is never a gate.</summary>
    private static W.UIElement TopicNextView(TopicNextItem item)
    {
        var e = item.Entry;
        var box = new C.StackPanel { Margin = new W.Thickness(28, 6, 0, 6), Tag = TopicNextTag };
        if (e.Next is { } next)
        {
            var go = CauseCardsView.Primary("Next topic →", () => item.Host.NextTopic(e.From.Key, next.Key));
            go.HorizontalAlignment = W.HorizontalAlignment.Left;
            go.ToolTip = $"Opens {next.Title}. This topic stays as it is: its badge stays until it is fixed.";
            box.Children.Add(go);
        }
        else
            box.Children.Add(Muted("The last topic turned on."));
        return box;
    }

    /// <summary>"Still open: 1 failing rule, 18 rules in review, 3 questions to answer", and that moving on never clears them.</summary>
    private static W.UIElement StillOpenView(StillOpenItem item)
    {
        var box = new C.StackPanel { Margin = new W.Thickness(0, 12, 0, 8), Tag = StillOpenTag };
        box.Children.Add(Typed(new C.TextBlock { Text = item.Entry.Words, TextWrapping = W.TextWrapping.Wrap, FontWeight = W.FontWeights.SemiBold }, Body));
        box.Children.Add(Muted(TopicView.StillOpenWords, top: 2));
        var frame = new C.Border { Child = box, BorderThickness = new W.Thickness(1), CornerRadius = new W.CornerRadius(4), Padding = new W.Thickness(10, 8, 10, 8) };
        frame.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.StatusReview);
        return frame;
    }

    /// <summary>The off questions' fold's tag (the renders find it by it).</summary>
    internal const string OffQuestionsTag = "pane.off_questions";

    /// <summary>A rule's line tag (render 13s finds the line drawn by it).</summary>
    internal const string RuleLineTag = "pane.rule_line";

    /// <summary>One line per rule: its glyph, its name, how many places (and how many have its verdict); its places under
    /// it when opened, each its row as before (Show, Looked at, its detail).</summary>
    private static W.UIElement RuleLineView(RuleLineItem item)
    {
        var e = item.Entry;
        var line = Opener(item.Host, e.Key, canOpen: true, e.Open, e.Status, 14, new W.Thickness(0, 4, 0, 2));
        line.Tag = RuleLineTag;
        var places = Muted(e.PlacesWords);
        places.Margin = new W.Thickness(8, 1, 0, 0);
        places.VerticalAlignment = W.VerticalAlignment.Top;
        C.DockPanel.SetDock(places, C.Dock.Right);
        line.Children.Add(places);
        if (e.Mark is not { } mark)
        {
            line.Children.Add(Typed(new C.TextBlock { Text = e.Name, TextWrapping = W.TextWrapping.Wrap, FontWeight = W.FontWeights.SemiBold }, Body));
            return line;
        }
        // the one tree (2026-12-14): its status in words above its name, indented as deep as it sits, its colour's edge
        var stale = e.Status == PanelStatus.Stale;
        line.Children[1].Visibility = W.Visibility.Collapsed;
        line.Margin = new W.Thickness(8 + 14 * mark.Depth, 6, 8, 6);
        var words = new C.StackPanel();
        words.Children.Add(StatusWords(mark, stale));
        words.Children.Add(Typed(new C.TextBlock { Text = e.Name, TextWrapping = W.TextWrapping.Wrap, FontWeight = W.FontWeights.SemiBold }, Body));
        line.Children.Add(words);
        return Edged(line, mark.Status, stale);
    }

    /// <summary>The tags of the pinned fails' head and the topics-off line (renders 40 and 13o find them by them).</summary>
    internal const string PinnedFailsTag = "pane.pinned_fails";
    internal const string OffTopicsTag = "pane.topics_off";

    /// <summary>The head of the fails pinned at the top (decision 4): an overline with the fails' glyph, never a pill.</summary>
    private static W.UIElement PinnedFailsView(PinnedFailsItem item)
    {
        var e = item.Entry;
        var t = Typed(new C.TextBlock { Text = e.Words.ToUpperInvariant(), TextWrapping = W.TextWrapping.Wrap }, "type.overline");
        Ink(t, e.Stale ? PanelTokens.TextMuted : PanelTokens.StatusFail);
        var line = new C.DockPanel { Margin = new W.Thickness(0, 10, 0, 4) };
        var glyph = PanelLook.Glyph(e.Stale ? PanelStatus.Stale : PanelStatus.Fails, 12);
        glyph.Margin = new W.Thickness(0, 1, 6, 0);
        glyph.VerticalAlignment = W.VerticalAlignment.Top;
        C.DockPanel.SetDock(glyph, C.Dock.Left);
        line.Children.Add(glyph);
        line.Children.Add(t);
        line.Tag = PinnedFailsTag;
        line.MouseLeftButtonDown += (_, a) => a.Handled = true;          // a heading, never selected
        return line;
    }

    /// <summary>"10 topics not shown" with "Not reviewed here: …" under it, muted, never a status pill (UX audit
    /// of 2026-12-06: "Off · Nothing fails" read as "zoning is fine"); a click opens the topics, each as before.</summary>
    private static W.UIElement OffTopicsView(OffTopicsItem item)
    {
        var e = item.Entry;
        var line = Opener(item.Host, e.Key, canOpen: true, e.Open, PanelStatus.NotApplicable, 12, new W.Thickness(0, 12, 0, 4));
        line.Children[1].Visibility = W.Visibility.Hidden;               // no status glyph: nothing is said of what isn't shown
        var words = new C.StackPanel();
        var title = Typed(new C.TextBlock { Text = e.Words, TextWrapping = W.TextWrapping.Wrap, FontWeight = W.FontWeights.SemiBold }, Body);
        Ink(title, PanelTokens.TextMuted);
        words.Children.Add(title);
        words.Children.Add(Muted(e.Sub));
        var frame = new C.Border { Child = words, BorderThickness = new W.Thickness(1), CornerRadius = new W.CornerRadius(4),
                                   Padding = new W.Thickness(8, 4, 8, 4), Tag = OffTopicsTag };
        frame.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.Line);
        line.Children.Add(frame);
        return line;
    }

    /// <summary>The tag of a topic's asks line (the renders find it by it).</summary>
    internal const string TopicAskTag = "pane.topic_asks";

    /// <summary>A topic's asks, said over them: how many rules the ones shown settle here.</summary>
    private static W.UIElement TopicAskView(TopicAskItem item)
    {
        var t = Typed(new C.TextBlock { Text = item.Entry.Asks.Words, TextWrapping = W.TextWrapping.Wrap, FontWeight = W.FontWeights.SemiBold,
                                        Margin = new W.Thickness(28, 6, 0, 2), Tag = TopicAskTag }, Body);
        t.MouseLeftButtonDown += (_, e) => e.Handled = true;              // a line of words, never selected
        return t;
    }

    private static W.UIElement MoreQuestionsView(MoreQuestionsItem item)
    {
        var e = item.Entry;
        var t = Typed(new C.TextBlock { Text = ProjectQuestions.MoreWords(e.Hidden, e.Open), Margin = new W.Thickness(28, 6, 0, 2), Cursor = I.Cursors.Hand }, Caption);
        Ink(t, PanelTokens.Accent);
        t.MouseLeftButtonDown += (_, a) =>
        {
            a.Handled = true;
            item.Host.ToggleOpen(e.Key);
        };
        return t;
    }

    /// <summary>The scope note (change 24), what Save does, Open Project Information. Save itself is the pane foot's
    /// one button (Decision 6, Ben 2026-12-20).</summary>
    private static W.UIElement AnswerFootView(AnswerFootItem item)
    {
        var e = item.Entry;
        var box = new C.StackPanel { Margin = new W.Thickness(28, 10, 4, 8) };
        // an answer chosen on a row (the one tree): what it applies to, in every row and book that asks it
        if (e.Note is { } note)
        {
            var said = Typed(new C.TextBlock { Text = note, TextWrapping = W.TextWrapping.Wrap }, Body);
            var frame = new C.Border
            {
                Child = said, BorderThickness = new W.Thickness(1), CornerRadius = new W.CornerRadius(4), Padding = new W.Thickness(8, 6, 8, 6),
                Margin = new W.Thickness(0, 0, 0, 6), Tag = AnswerNoteTag,
            };
            frame.SetResourceReference(BorderBrushProperty, PanelTokens.Accent);
            box.Children.Add(frame);
        }
        if (e.Scope is { } scope)
            box.Children.Add(ScopeNote(scope));
        box.Children.Add(Muted(ProjectQuestions.NothingSaved, top: e.Scope is null ? 0 : 8));
        // the one Save is the pane foot's ("Save N answers and check", Decision 6): none in the list
        var pi = CauseCardsView.Link("Open Project Information", item.Host.OpenProjectInformation);
        pi.HorizontalAlignment = W.HorizontalAlignment.Left;
        pi.Margin = new W.Thickness(0, 6, 0, 0);
        box.Children.Add(pi);
        box.MouseLeftButtonDown += (_, a) => a.Handled = true;              // never selected
        return box;
    }

    // ---- the calm pane (2026-12-07: CalmPane) -----------------------------------------------------------------

    /// <summary>The calm pane's tags (the renders find them by them).</summary>
    internal const string FilterBarTag = "pane.filter_bar";
    internal const string FilterChipTag = "pane.filter:";
    /// <summary>A tree line's one line of words (render 40 finds it: one line, never wrapped).</summary>
    internal const string TreeLineTag = "pane.tree_line";
    /// <summary>Each code book's coverage under Details (render 40c finds it).</summary>
    internal const string CoverageTag = "pane.coverage";
    /// <summary>A tree line's grey words beside its counts (PaneTree.Aside).</summary>
    internal const string TreeAsideTag = "pane.tree_aside";
    /// <summary>A filter button's face: filled with its status's colour when chosen (render 40f samples it).</summary>
    internal const string FilterFaceTag = "pane.filter_face";
    internal const string TreeCountsTag = "pane.tree_counts";
    internal const string RowStatusTag = "pane.row_status";
    internal const string AnswerNoteTag = "pane.answer_note";
    /// <summary>Why the checker still asks a question already answered (GOD-12 item 4; render 16c finds it).</summary>
    internal const string StillAskedTag = "pane.still_asked";
    internal const string DetailsTag = "pane.details";
    internal const string DetailsTopTag = "pane.details_top";

    /// <summary>The filter buttons (the one tree, 2026-12-14): ✕ Fail, ? Needs you, ✎ Check by hand, ✓ Pass, each with its
    /// count in its colour, wrapping in a narrow pane, and All at the right. A press shows that status alone (fails
    /// always kept: PaneTree); pressed again, or All, shows everything.</summary>
    private static W.UIElement FilterBarView(FilterBarItem item)
    {
        var e = item.Entry;
        var bar = new C.DockPanel { Margin = new W.Thickness(0, 4, 0, 6), Tag = FilterBarTag };
        var chips = new C.WrapPanel();
        foreach (var f in PaneTree.Filters)
        {
            var status = PaneTree.ColourOf(f);
            var words = Typed(new C.TextBlock { Text = PaneTree.ChipWords(f, e.Counts) }, Caption);
            var chosen = e.Filter == f;
            // the chosen button filled with its status's colour, its words on it; the others in their colour, words and
            // frame (the design of 2026-12-14). Once stale, muted: never the pass green (nor any status colour) over
            // results that may not hold now
            var fill = chosen && !e.Stale ? status is { } sf ? PaneTree.Colour(sf) : PanelTokens.Accent : null;
            Ink(words, e.Stale ? PanelTokens.TextMuted
                : fill is not null ? status is null ? PanelTokens.AccentInk : PanelTokens.TreeOn
                : status is { } st ? PaneTree.Ink(st) : PanelTokens.Text);
            var face = new C.Border { Child = words, Padding = new W.Thickness(8, 1, 8, 1), CornerRadius = new W.CornerRadius(3), Tag = FilterFaceTag };
            if (fill is not null)
            {
                face.SetResourceReference(BackgroundProperty, fill);
                // the keyboard's ring is the shared 2 px focus ring outside the button (PanelStyles.xaml focus.ring),
                // never covered by the fill: no second ring of its own
                face.BorderThickness = new W.Thickness(2);
                face.Padding = new W.Thickness(6, 0, 6, 0);
                face.SetResourceReference(C.Border.BorderBrushProperty, fill);      // the fill to its edge, unfocused
            }
            var chip = new ClickToggle
            {
                Content = face, IsChecked = chosen, Padding = new W.Thickness(1), Margin = new W.Thickness(0, 2, 6, 2),
                Tag = FilterChipTag + f.ToString().ToLowerInvariant(), Cursor = I.Cursors.Hand,
                ToolTip = PaneTree.FilterTip(f) is { } jt ? jt
                    : status is { } s2 ? $"Show only what is {PaneTree.Word(s2)} (every fail stays shown)" : "Show everything",
            };
            if (!e.Stale && status is { } sb)
                chip.SetResourceReference(BorderBrushProperty, PaneTree.Colour(sb));
            // filled: the face is the whole button, never inside the chosen style's slate frame (colour review)
            if (fill is not null)
            {
                chip.Padding = new W.Thickness(0);
                chip.BorderThickness = new W.Thickness(0);
            }
            W.Automation.AutomationProperties.SetName(chip, PaneTree.ChipName(f, e.Counts, e.Stale, chosen));
            var pressed = f;
            chip.Click += (_, a) =>
            {
                a.Handled = true;
                item.Host.ToggleOpen(PaneTree.FilterKey(pressed));
            };
            // All last, in the buttons' own order: the keyboard's first button is Fail (review round 2: All, docked
            // right and so first in the bar's children, took the keyboard first)
            chips.Children.Add(chip);
        }
        bar.Children.Add(chips);
        bar.MouseLeftButtonDown += (_, a) => a.Handled = true;              // a bar of buttons, never selected
        return bar;
    }

    /// <summary>A status said in its icon and word, in its colour ("✕ Fail"; a stale one muted), and the "Needs you"
    /// tag beside it (Answer, Fix model, Measure).</summary>
    private static C.StackPanel StatusWords(TreeMark mark, bool stale)
    {
        var line = new C.StackPanel { Orientation = C.Orientation.Horizontal, Tag = RowStatusTag };
        var word = Typed(new C.TextBlock { Text = PaneTree.StatusText(mark, stale), FontWeight = W.FontWeights.SemiBold }, Caption);
        // a row ticked Reviewed (GOD-30): "✎ Reviewed by you · still open" in grey, never a status colour and never a ✓
        Ink(word, stale || mark.Done == true ? PanelTokens.TextMuted : PaneTree.Ink(mark.Status));
        line.Children.Add(word);
        if (PaneTree.ShownTag(mark) is { } tag)
        {
            var t = Typed(new C.TextBlock { Text = PaneTree.TagWord(tag), Padding = new W.Thickness(4, 0, 4, 0) }, Caption);
            Ink(t, stale ? PanelTokens.TextMuted : PaneTree.Ink(mark.Status));
            line.Children.Add(new C.Border
            {
                Child = t, BorderThickness = new W.Thickness(1), CornerRadius = new W.CornerRadius(3), Margin = new W.Thickness(6, 0, 0, 0),
                VerticalAlignment = W.VerticalAlignment.Center,
            });
            ((C.Border)line.Children[1]).SetResourceReference(BorderBrushProperty, stale ? PanelTokens.Line : PaneTree.Colour(mark.Status));
        }
        return line;
    }

    /// <summary>A book's, chapter's or section's counts at its right: "✕ 1  ? 12  ✎ 88  ✓ 140", each in its colour.</summary>
    private static C.StackPanel TreeCounts(StatusCounts counts, bool stale)
    {
        var line = new C.StackPanel { Orientation = C.Orientation.Horizontal, Tag = TreeCountsTag, Margin = new W.Thickness(8, 1, 0, 0),
                                      VerticalAlignment = W.VerticalAlignment.Top };
        foreach (var st in PaneTree.Counted.Where(st => counts.Of(st) > 0))
        {
            // Architect review with some ticked Reviewed: "✎ 88 · 6 reviewed" (HandChecks; GOD-30: the count stays whole)
            var t = Typed(new C.TextBlock { Text = $"{PaneTree.Icon(st)} {PaneTree.CountShort(st, counts)}", Margin = new W.Thickness(line.Children.Count == 0 ? 0 : 8, 0, 0, 0) }, Caption);
            Ink(t, stale ? PanelTokens.TextMuted : PaneTree.Ink(st));
            line.Children.Add(t);
        }
        return line;
    }

    /// <summary>The tick of an Architect review row: "Reviewed", in the row's own words, its click the box's alone
    /// (never the row's: a click on the row opens it).</summary>
    private static C.CheckBox DoneTick(ListItem item, ResultRow row, bool done, bool stale)
    {
        var box = new ClickTick
        {
            Content = Typed(new C.TextBlock { Text = HandChecks.TickWords }, Caption), IsChecked = done, IsEnabled = !stale,
            Margin = new W.Thickness(0, 2, 0, 2), Tag = DoneTickTag, Cursor = I.Cursors.Hand, HorizontalAlignment = W.HorizontalAlignment.Left,
            ToolTip = stale ? HandChecks.TickStaleTip : HandChecks.TickTip,
        };
        Ink((C.TextBlock)box.Content, stale ? PanelTokens.TextMuted : PanelTokens.Text);
        C.ToolTipService.SetShowOnDisabled(box, true);              // why it can't be ticked, said while stale too
        W.Automation.AutomationProperties.SetName(box, $"{HandChecks.TickWords}: {row.Name}");
        box.Click += (_, a) =>
        {
            a.Handled = true;
            item.Host.TickHandCheck(row, box.IsChecked == true);
        };
        box.MouseLeftButtonDown += (_, a) => a.Handled = true;
        return box;
    }

    internal const string DoneTickTag = "pane.done_tick";

    /// <summary>A section's "I checked the N by-hand rules here" under Architect review (GOD-20): one tick for every open
    /// place of the section's rules to check by hand (its calls and open questions stay open), as plan A5's section line
    /// had. Each rule keeps its own tick; never a pass; not while stale.</summary>
    private static W.UIElement HandSectionTickView(HandSectionTickItem item)
    {
        var e = item.Entry;
        var tick = new ClickTick
        {
            Content = Typed(new C.TextBlock { Text = HandSections.Words(e.Section) }, Caption), IsChecked = e.Done, IsEnabled = !e.Stale,
            Margin = new W.Thickness(0, 2, 0, 2), Tag = DoneTickTag, Cursor = I.Cursors.Hand, HorizontalAlignment = W.HorizontalAlignment.Left,
            ToolTip = e.Stale ? HandChecks.TickStaleTip : HandSections.Tip(e.Section),
        };
        Ink((C.TextBlock)tick.Content, e.Stale ? PanelTokens.TextMuted : PanelTokens.Text);
        C.ToolTipService.SetShowOnDisabled(tick, true);
        W.Automation.AutomationProperties.SetName(tick, HandSections.Name(e.Section));   // its count too (review round 5)
        tick.Click += (_, a) =>
        {
            a.Handled = true;
            item.Host.TickHandChecks(e.Section.Places, tick.IsChecked == true);
        };
        tick.MouseLeftButtonDown += (_, a) => a.Handled = true;
        var box = new C.Border { Padding = new W.Thickness(12 + 16 * e.Depth, 2, 0, 2), Child = tick };
        box.MouseLeftButtonDown += (_, a) => a.Handled = true;             // a line with a tick, never selected
        return Edged(box, RowStatus.ByHand, e.Stale);
    }

    /// <summary>The tag of the Architect review filter's first line (the renders find it by it).</summary>
    internal const string ReviewIntroTag = "pane.review_intro";

    /// <summary>The Architect review filter's first line (GOD-30): one sentence, in body text with the review blue's edge
    /// (the filter's own colour and its rows'); a keyboard stop the list keeps selected (GOD-30 review round 1), a click on
    /// it swallowed; muted once stale.</summary>
    private static W.UIElement ReviewIntroView(ReviewIntroItem item)
    {
        var t = Typed(new C.TextBlock { Text = ReviewIntroEntry.Words, TextWrapping = W.TextWrapping.Wrap, Margin = new W.Thickness(8, 4, 8, 4) }, Body);
        Ink(t, item.Entry.Stale ? PanelTokens.TextMuted : PanelTokens.Text);
        var line = Edged(t, RowStatus.ByHand, item.Entry.Stale);
        line.Tag = ReviewIntroTag;
        line.Margin = new W.Thickness(0, 4, 0, 6);
        line.MouseLeftButtonDown += (_, a) => a.Handled = true;            // a sentence, never selected
        return line;
    }

    /// <summary>A line with its status's edge at its left (the one tree: a red edge always leads to a fail).</summary>
    private static C.DockPanel Edged(W.UIElement content, RowStatus edge, bool stale)
    {
        var bar = new S.Rectangle { Width = 3 };
        // out of date (GOD-12 item 5): a fail, needs-you or by-hand edge dimmed, a pass grey (never green), no stripes
        bar.SetResourceReference(S.Shape.FillProperty, stale ? PaneTree.StaleColour(edge) : PaneTree.Colour(edge));
        var dock = new C.DockPanel();
        C.DockPanel.SetDock(bar, C.Dock.Left);
        dock.Children.Add(bar);
        dock.Children.Add(content);
        return dock;
    }

    /// <summary>A folded stack's one line: a chevron, its words, a frame (the check-by-hand stack on the surface's tint).</summary>
    private static W.UIElement Folded(IListHost host, string key, bool open, string words, string? sub, object tag)
    {
        var line = Opener(host, key, canOpen: true, open, PanelStatus.NotApplicable, 12, new W.Thickness(0));
        line.Children[1].Visibility = W.Visibility.Collapsed;              // a fold, not a status: no glyph
        var text = new C.StackPanel();
        text.Children.Add(Typed(new C.TextBlock { Text = words, TextWrapping = W.TextWrapping.Wrap }, Body));
        if (sub is not null)
            text.Children.Add(Muted(sub, top: 2));
        line.Children.Add(text);
        var frame = new C.Border
        {
            Child = line, BorderThickness = new W.Thickness(1), CornerRadius = new W.CornerRadius(6), Padding = new W.Thickness(8, 8, 8, 8),
            Margin = new W.Thickness(0, 10, 0, 2), Tag = tag,
        };
        frame.SetResourceReference(BorderBrushProperty, PanelTokens.Line);
        return frame;
    }

    /// <summary>The tag of a section's "Reviewed by you (N)" line (render 40i finds it).</summary>
    internal const string CheckedByYouTag = "pane.checked_by_you";

    /// <summary>A section's "Reviewed by you (N)" (GOD-12 item 2b): a fold at the section's end, in the by-hand blue, with a
    /// tick: never green, never a pass (the tick is the architect's own check). No "done by you" after it: "Checked by
    /// you" says so (the Revit spot-check of GOD-12).</summary>
    private static W.UIElement CheckedByYouView(CheckedByYouItem item)
    {
        var e = item.Entry;
        var line = Opener(item.Host, e.Key, canOpen: true, e.Open, PanelStatus.NotApplicable, 12, new W.Thickness(8 + 14 * e.Depth, 6, 8, 6));
        line.Children[1].Visibility = W.Visibility.Collapsed;              // its own ✎ mark below, in the by-hand blue
        line.Tag = CheckedByYouTag;
        line.ToolTip = CheckedByYou.Tip;
        var ink = e.Stale ? PanelTokens.TextMuted : PanelTokens.TreeByHandInk;
        var words = new C.StackPanel { Orientation = C.Orientation.Horizontal };
        var mark = Typed(new C.TextBlock { Text = CheckedByYou.Mark, FontWeight = W.FontWeights.SemiBold, Margin = new W.Thickness(0, 0, 6, 0) }, Body);
        Ink(mark, ink);
        words.Children.Add(mark);
        var name = Typed(new C.TextBlock { Text = CheckedByYou.Words(e), FontWeight = W.FontWeights.SemiBold }, Body);
        Ink(name, ink);
        words.Children.Add(name);
        line.Children.Add(words);
        return Edged(line, RowStatus.ByHand, e.Stale);
    }

    /// <summary>The tags of a blocker's line, its owner chip and its button (the renders find them by them).</summary>
    internal const string BlockerTag = "pane.blocker";
    internal const string BlockerOwnerTag = "pane.blocker_owner";
    internal const string BlockerOpenTag = "pane.blocker_open";

    // ---- the fails' letter and a filter's grey lines (the pane redesign, 2026-12-20: FailLetter) ---------------

    /// <summary>The tags of a numbered fail's card, its number, its figure, its Show and a filter's grey line (the renders
    /// find them by them).</summary>
    internal const string FailCardTag = "pane.fail_card";
    internal const string FailNumberTag = "pane.fail_number";
    internal const string FailFigureTag = "pane.fail_figure";
    internal const string FailShowTag = "pane.fail_show";
    internal const string HiddenBookTag = "pane.hidden_book";
    internal const string OverlineTag = "pane.overline";

    /// <summary>One numbered fail, as a plan reviewer's comment letter says it: its number, the rule, Show; the figure
    /// first, measured · allowed · how far off with the measured value and how far off in bold; then its section and
    /// place. A red edge (a fail); once stale, muted and its words "Last check", never current.</summary>
    private static W.UIElement FailItemView(FailItemItem item)
    {
        var f = item.Entry.Fail;
        var stale = item.Entry.Stale;
        var text = new C.StackPanel { Margin = new W.Thickness(8, 6, 8, 6), Tag = FailCardTag };
        var head = new C.DockPanel();
        var number = Typed(new C.TextBlock { Text = f.Number, Tag = FailNumberTag, FontWeight = W.FontWeights.SemiBold, Margin = new W.Thickness(0, 0, 8, 0),
                                             VerticalAlignment = W.VerticalAlignment.Center }, Caption);
        Ink(number, PanelTokens.TextMuted);
        C.DockPanel.SetDock(number, C.Dock.Left);
        head.Children.Add(number);
        var show = new C.Button
        {
            Content = f.ShowWords, Padding = new W.Thickness(8, 0, 8, 0), Margin = new W.Thickness(8, 0, 0, 0), Tag = FailShowTag, Focusable = false,
            VerticalAlignment = W.VerticalAlignment.Top, IsEnabled = f.Elements.Count > 0,
            ToolTip = f.Elements.Count > 0 ? (f.Rows.Count > 1 ? $"Select the {f.Place} in the model and zoom to them" : "Select it in the model and zoom to it")
                                           : "This names no element in the model to show",
        };
        C.ToolTipService.SetShowOnDisabled(show, true);
        W.Automation.AutomationProperties.SetName(show, $"{f.ShowWords}: fail {f.Number}, {f.Name}");
        show.Click += (_, a) =>
        {
            a.Handled = true;
            item.Host.ShowFail(f);
        };
        C.DockPanel.SetDock(show, C.Dock.Right);
        head.Children.Add(show);
        head.Children.Add(Typed(new C.TextBlock { Text = (stale ? PaneTree.StaleIcon + " Last check: " : "") + f.Name, FontWeight = W.FontWeights.SemiBold,
                                                   TextWrapping = W.TextWrapping.Wrap }, Body));
        text.Children.Add(head);
        if (f.Figure is { } fig)
        {
            var line = Typed(new C.TextBlock { TextWrapping = W.TextWrapping.Wrap, Margin = new W.Thickness(0, 2, 0, 0), Tag = FailFigureTag }, Body);
            var strong = stale ? PanelTokens.TextMuted : PaneTree.Ink(RowStatus.Fail);
            line.Inlines.Add(new W.Documents.Run(fig.Lead));
            var got = new W.Documents.Run(fig.Measured) { FontWeight = W.FontWeights.SemiBold };
            got.SetResourceReference(W.Documents.TextElement.ForegroundProperty, strong);
            line.Inlines.Add(got);
            line.Inlines.Add(new W.Documents.Run(fig.Rest));
            if (fig.HowFar is { } far)
            {
                line.Inlines.Add(new W.Documents.Run(" · "));
                var off = new W.Documents.Run(far) { FontWeight = W.FontWeights.SemiBold };
                off.SetResourceReference(W.Documents.TextElement.ForegroundProperty, strong);
                line.Inlines.Add(off);
            }
            text.Children.Add(line);
        }
        else if (f.Figures is { Length: > 0 } said)
            text.Children.Add(Typed(new C.TextBlock { Text = said, TextWrapping = W.TextWrapping.Wrap, Margin = new W.Thickness(0, 2, 0, 0), Tag = FailFigureTag }, Body));
        if (f.Where.Length > 0)
        {
            var where = Muted(f.Where, top: 2);
            where.TextTrimming = W.TextTrimming.CharacterEllipsis;
            where.TextWrapping = W.TextWrapping.NoWrap;
            where.ToolTip = f.Where;
            text.Children.Add(where);
        }
        var card = Edged(text, RowStatus.Fail, stale);
        card.SetResourceReference(C.Panel.BackgroundProperty, PanelTokens.BgSurface);
        card.Margin = new W.Thickness(0, 2, 0, 2);
        // the card is never selected (its Show acts); Space on it shows it, as a row's
        card.MouseLeftButtonDown += (_, a) => a.Handled = true;
        return card;
    }

    /// <summary>A book's heading over its fails (two books fail): its name and count, in the fail red.</summary>
    private static W.UIElement FailHeadView(FailHeadItem item)
    {
        var line = new C.DockPanel { Margin = new W.Thickness(0, 8, 0, 2) };
        var count = Typed(new C.TextBlock { Text = item.Entry.Count == 1 ? "1 fail" : $"{item.Entry.Count} fail", FontWeight = W.FontWeights.SemiBold }, Caption);
        Ink(count, item.Entry.Stale ? PanelTokens.TextMuted : PaneTree.Ink(RowStatus.Fail));
        C.DockPanel.SetDock(count, C.Dock.Right);
        line.Children.Add(count);
        line.Children.Add(Ink(Typed(new C.TextBlock { Text = item.Entry.Book, FontWeight = W.FontWeights.SemiBold, TextTrimming = W.TextTrimming.CharacterEllipsis }, Caption),
                              PanelTokens.TextMuted));
        line.MouseLeftButtonDown += (_, a) => a.Handled = true;
        return line;
    }

    /// <summary>"No rules fail.": the Fail filter's one line where nothing fails (plain: never the pass green).</summary>
    private static W.UIElement NoFailsView(NoFailsItem item)
    {
        var t = Typed(new C.TextBlock { Text = item.Entry.Words, TextWrapping = W.TextWrapping.Wrap, Margin = new W.Thickness(8, 6, 8, 6) }, Body);
        Ink(t, PanelTokens.Text);
        t.MouseLeftButtonDown += (_, a) => a.Handled = true;
        return t;
    }

    /// <summary>An overline ("Fails, in section order", "By code book · counts are rules"), never selected.</summary>
    private static W.UIElement OverlineView(OverlineItem item)
    {
        var t = Typed(new C.TextBlock { Text = item.Entry.Words.ToUpperInvariant(), TextWrapping = W.TextWrapping.Wrap, Tag = OverlineTag,
                                        Margin = new W.Thickness(0, 10, 8, 2) }, "type.overline");
        Ink(t, PanelTokens.TextMuted);
        t.MouseLeftButtonDown += (_, a) => a.Handled = true;
        return t;
    }

    /// <summary>A book the filter shows nothing of: "Hidden by this filter" (no mark: "–" means only not checked, GOD-121) and its grey line ("City of Ithaca Zoning: no fails · 14
    /// rules under other filters"), in the not-checked grey (never a status colour: it says nothing passes or fails).</summary>
    private static W.UIElement HiddenBookView(HiddenBookItem item)
    {
        var line = new C.DockPanel { Margin = new W.Thickness(0, 4, 0, 2), Tag = HiddenBookTag };
        if (item.Entry is { ZoningOff: true })
        {
            // zoning off (GOD-109): its one plain line, no "Hidden" chip (nothing of it was checked, nothing is hidden)
            line.Children.Add(Ink(Typed(new C.TextBlock { Text = item.Entry.Words, TextWrapping = W.TextWrapping.Wrap }, Caption), PanelTokens.TextMuted));
            var plain = new C.Border { Child = line, Padding = new W.Thickness(8, 6, 8, 6), Margin = new W.Thickness(0, 4, 0, 2) };
            plain.MouseLeftButtonDown += (_, a) => a.Handled = true;
            return plain;
        }
        // a book whose law didn't run, nothing of it checked (GOD-213): "– Not checked"; any other book a filter shows
        // nothing of: "Hidden by this filter" (GOD-121), one source with its words (FailLetter.Chip)
        var chip = Typed(new C.TextBlock { Text = FailLetter.Chip(item.Entry), FontWeight = W.FontWeights.SemiBold, Padding = new W.Thickness(6, 0, 6, 0) }, Caption);
        Ink(chip, PanelTokens.StatusNa);
        var face = new C.Border { Child = chip, CornerRadius = new W.CornerRadius(8), Margin = new W.Thickness(0, 0, 8, 0), VerticalAlignment = W.VerticalAlignment.Top };
        face.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgHover);
        C.DockPanel.SetDock(face, C.Dock.Left);
        line.Children.Add(face);
        line.Children.Add(Ink(Typed(new C.TextBlock { Text = FailLetter.DrawnWords(item.Entry), TextWrapping = W.TextWrapping.Wrap }, Caption), PanelTokens.TextMuted));
        var box = new C.Border { Child = line, Padding = new W.Thickness(8, 6, 8, 6), BorderThickness = new W.Thickness(1), CornerRadius = new W.CornerRadius(4),
                                 Margin = new W.Thickness(0, 4, 0, 2) };
        box.SetResourceReference(C.Border.BackgroundProperty, PanelTokens.BgPane);
        box.SetResourceReference(C.Border.BorderBrushProperty, PanelTokens.Line);
        box.MouseLeftButtonDown += (_, a) => a.Handled = true;
        return box;
    }

    /// <summary>"What holds most results back": an overline over the blockers, never selected.</summary>
    private static W.UIElement BlockersHeadView(BlockersHeadItem item)
    {
        var t = Typed(new C.TextBlock { Text = Blockers.HeadWords.ToUpperInvariant(), TextWrapping = W.TextWrapping.Wrap,
                                        Margin = new W.Thickness(8, 10, 8, 2) }, "type.overline");
        Ink(t, PanelTokens.TextMuted);
        t.MouseLeftButtonDown += (_, a) => a.Handled = true;
        return t;
    }

    /// <summary>One blocker (GOD-18): whose fix it is ("Your fix" in the Needs you amber; "Gordium can't measure this yet"
    /// muted, never a fix asked of the architect), its headline, the elements it names and its reach ("57 results wait on
    /// this · settles all 57"), and "Open in Needs input", which presses that filter. Said once here, not on every row.</summary>
    private static W.UIElement BlockerView(BlockerItem item)
    {
        var b = item.Entry.Blocker;
        var stale = item.Entry.Stale;
        var text = new C.StackPanel { Margin = new W.Thickness(8, 4, 8, 4), Tag = BlockerTag };
        if (b.Owner is { } owner)
        {
            var chip = Typed(new C.TextBlock { Text = Blockers.Words(owner), FontWeight = W.FontWeights.SemiBold, Tag = BlockerOwnerTag,
                                               ToolTip = Blockers.OwnerTip(owner) }, Caption);
            Ink(chip, stale || owner == BlockerOwner.Gordium ? PanelTokens.TextMuted : PaneTree.Ink(RowStatus.NeedsYou));
            text.Children.Add(chip);
        }
        text.Children.Add(Typed(new C.TextBlock { Text = Blockers.LineWords(b), FontWeight = W.FontWeights.SemiBold, TextWrapping = W.TextWrapping.Wrap,
                                                   Margin = new W.Thickness(0, 2, 0, 0) }, Body));
        text.Children.Add(Muted((b.ElementWords is { } el ? el + " · " : "") + Blockers.ReachWords(b), top: 1));
        var open = new C.Button
        {
            Content = Blockers.OpenWords(b), Padding = new W.Thickness(8, 0, 8, 0), Margin = new W.Thickness(0, 4, 0, 0),
            HorizontalAlignment = W.HorizontalAlignment.Right, Focusable = false, Tag = BlockerOpenTag,
            ToolTip = $"Show the results that wait on this under {PaneTree.FilterWord(b.Filter)}",
        };
        open.Click += (_, a) =>
        {
            a.Handled = true;
            item.Host.ToggleOpen(item.Entry.Key);
        };
        text.Children.Add(open);
        var line = Edged(text, b.Owner == BlockerOwner.Gordium ? RowStatus.NotChecked : RowStatus.NeedsYou, stale);
        line.SetResourceReference(C.Panel.BackgroundProperty, PanelTokens.BgPane);
        line.MouseLeftButtonDown += (_, a) => a.Handled = true;              // its button opens it; the line is never selected
        W.Automation.AutomationProperties.SetName(line, Blockers.Spoken(item.Entry));
        return line;
    }

    /// <summary>The tags of an issue group's line and its two buttons (the renders find them by them).</summary>
    internal const string IssueGroupTag = "pane.issue_group";
    internal const string IssueShowTag = "pane.issue_show";
    internal const string IssueSelectTag = "pane.issue_select_all";
    internal const string IssueEditTypeTag = "pane.issue_edit_type";

    /// <summary>A rule's repeated results with one cause, as one row (GOD-17, the mockup "GOD-17 · Group repeats"): its
    /// status and count ("✕ Fail · 2 stair runs") in its colour, the rule once, the cause once (a fail's worst case), the
    /// code's words once, then "▸ Show N" (its results listed under it, each with its own Show in model) and "Select all N
    /// in model". Its edge is its status's colour: a group never mixes statuses, so a red edge always holds fails only.</summary>
    private static W.UIElement IssueGroupView(IssueGroupItem item)
    {
        var e = item.Entry;
        var g = e.Group;
        var stale = e.Status == PanelStatus.Stale;
        var text = new C.StackPanel { Margin = new W.Thickness(8 + 14 * e.Mark.Depth, 6, 8, 6), Tag = IssueGroupTag };
        var head = Typed(new C.TextBlock { Text = IssueGroups.Head(g, stale), FontWeight = W.FontWeights.SemiBold, TextWrapping = W.TextWrapping.Wrap }, Caption);
        Ink(head, stale ? PanelTokens.TextMuted : PaneTree.Ink(g.Status));
        text.Children.Add(head);
        text.Children.Add(Typed(new C.TextBlock { Text = g.RuleName, FontWeight = W.FontWeights.SemiBold, TextWrapping = W.TextWrapping.Wrap,
                                                   Margin = new W.Thickness(0, 2, 0, 0) }, Body));
        if (g.Cause is { Length: > 0 } cause)
        {
            var c = Typed(new C.TextBlock { Text = cause, TextWrapping = W.TextWrapping.Wrap, Margin = new W.Thickness(0, 2, 0, 0) },
                          g.Status == RowStatus.Fail ? "type.figure" : Caption);
            if (g.Status != RowStatus.Fail)
            {
                Ink(c, PanelTokens.TextMuted);
                c.TextTrimming = W.TextTrimming.CharacterEllipsis;
                c.MaxHeight = 3 * 1.4 * PanelTokens.TypeOf(Caption).Size;
                c.ToolTip = cause;
            }
            text.Children.Add(c);
        }
        // a group split by Revit type (its rule fixed on the type): the type, and how far an edit to it reaches
        if (IssueGroups.TypeWords(g) is { } type)
        {
            var t = Typed(new C.TextBlock { Text = type, TextWrapping = W.TextWrapping.Wrap, Margin = new W.Thickness(0, 2, 0, 0) }, Caption);
            Ink(t, PanelTokens.Text);
            text.Children.Add(t);
            if (IssueGroups.ReachWords(g) is { } reach)
                text.Children.Add(Muted(reach, top: 1));
        }
        // the code's own words, once for the group (a fail's, as its row shows them)
        if (g.Status == RowStatus.Fail && g.Rows[0].Quotes.FirstOrDefault()?.Text is { Length: > 0 } quote)
        {
            var q = Muted("“" + (quote.Length > QuoteLength ? quote[..QuoteLength].TrimEnd() + "…" : quote) + "”", top: 2);
            q.FontStyle = W.FontStyles.Italic;
            q.ToolTip = quote;
            text.Children.Add(q);
        }
        // its buttons wrap onto a second line in a narrow pane, never cut (Show, Select all and Edit type side by side
        // ran past a 340 px pane's edge: the pane renders of PR 516)
        var buttons = new C.WrapPanel { Orientation = C.Orientation.Horizontal, HorizontalAlignment = W.HorizontalAlignment.Right,
                                        Margin = new W.Thickness(-8, 4, 0, 0) };
        var show = new C.Button
        {
            Content = (e.Open ? "▾ " : "▸ ") + IssueGroups.ShowWords(g, e.Open), Padding = new W.Thickness(8, 0, 8, 0),
            Focusable = false, Tag = IssueShowTag,
            ToolTip = e.Open ? "Fold the list (Left)" : $"List the {g.CountWords}, each with its own Show in model (Right)",
        };
        show.Click += (_, a) =>
        {
            a.Handled = true;
            item.Host.ToggleOpen(e.Key);
        };
        buttons.Children.Add(show);
        if (g.Elements.Count > 0)
        {
            var all = new C.Button
            {
                Content = IssueGroups.SelectWords(g), Padding = new W.Thickness(8, 0, 8, 0),
                Focusable = false, Tag = IssueSelectTag, ToolTip = "Select them together in Revit and zoom to them",
            };
            all.Click += (_, a) =>
            {
                a.Handled = true;
                item.Host.SelectAll(g);
            };
            buttons.Children.Add(all);
        }
        if (g.Split is { By: SplitBy.Type, Element: not null })
        {
            var edit = new C.Button
            {
                Content = IssueGroups.EditTypeWords, Padding = new W.Thickness(8, 0, 8, 0),
                Focusable = false, Tag = IssueEditTypeTag, ToolTip = IssueGroups.EditTypeTip(g),
            };
            edit.Click += (_, a) =>
            {
                a.Handled = true;
                item.Host.EditType(g);
            };
            buttons.Children.Add(edit);
        }
        // 8 px before each and 4 below, the panel pulled back by the same 8: every wrapped line starts flush, the line
        // ends flush right, and no trailing gap wraps a button early (focused reviews of the wrap)
        foreach (W.FrameworkElement b in buttons.Children)
            b.Margin = new W.Thickness(8, 0, 0, 4);
        text.Children.Add(buttons);
        var line = Edged(text, g.Status, stale);
        line.SetResourceReference(C.Panel.BackgroundProperty, PanelTokens.BgPane);   // the whole line takes the click
        line.Cursor = I.Cursors.Hand;
        line.MouseLeftButtonDown += (_, a) =>
        {
            a.Handled = true;
            item.Host.ToggleOpen(e.Key);
        };
        W.Automation.AutomationProperties.SetName(line, IssueGroups.Spoken(e));
        return line;
    }

    private static W.UIElement DetailsView(DetailsItem item) =>
        Folded(item.Host, item.Entry.Key, item.Entry.Open, DetailsEntry.Words, null, DetailsTag);

    private static W.UIElement DetailsTopView(DetailsTopItem item)
    {
        var box = new C.Border { Child = item.Build(), Tag = DetailsTopTag, Margin = new W.Thickness(0, 6, 0, 0) };
        box.SetResourceReference(BackgroundProperty, PanelTokens.BgPane);
        box.MouseLeftButtonDown += (_, e) => e.Handled = true;              // never selected
        return box;
    }

    /// <summary>The scope note: an information box (the accent's selection fill, never a status colour), its icon.</summary>
    internal static C.Border ScopeNote(string words)
    {
        var line = new C.DockPanel();
        var icon = Typed(new C.TextBlock { Text = "ⓘ" }, Body);
        icon.Margin = new W.Thickness(0, 0, 8, 0);
        icon.VerticalAlignment = W.VerticalAlignment.Top;
        C.DockPanel.SetDock(icon, C.Dock.Left);
        line.Children.Add(icon);
        line.Children.Add(Typed(new C.TextBlock { Text = words, TextWrapping = W.TextWrapping.Wrap }, Caption));
        var b = new C.Border { Child = line, BorderThickness = new W.Thickness(1), CornerRadius = new W.CornerRadius(4), Padding = new W.Thickness(8, 6, 8, 6), Tag = ScopeTag };
        b.SetResourceReference(BackgroundProperty, PanelTokens.BgSelected);
        b.SetResourceReference(BorderBrushProperty, PanelTokens.Accent);
        W.Automation.AutomationProperties.SetName(b, words);
        return b;
    }

    /// <summary>The scope note's tag (the renders find it by it).</summary>
    internal const string ScopeTag = "pane.scope";

    private static W.UIElement Heading(HeadingItem item)
    {
        var h = item.Heading;
        var line = new C.DockPanel { Margin = new W.Thickness(0, 10, 0, 4) };
        line.SetResourceReference(C.Panel.BackgroundProperty, PanelTokens.BgPane);   // the whole line takes the click
        if (h.Foldable)
        {
            var chevron = new S.Path
            {
                Width = 10, Height = 10, Margin = new W.Thickness(0, 0, 4, 0), VerticalAlignment = W.VerticalAlignment.Center,
                Data = W.Media.Geometry.Parse(h.Folded ? "M 3.5,2 L 6.5,5 L 3.5,8" : "M 2,3.5 L 5,6.5 L 8,3.5"),
                StrokeThickness = 1.5, StrokeStartLineCap = W.Media.PenLineCap.Round, StrokeEndLineCap = W.Media.PenLineCap.Round,
            };
            chevron.SetResourceReference(S.Shape.StrokeProperty, PanelTokens.TextMuted);
            C.DockPanel.SetDock(chevron, C.Dock.Left);
            line.Children.Add(chevron);
            line.Cursor = I.Cursors.Hand;
            line.ToolTip = h.Folded ? "Click to show these results" : "Click to fold these results";
            line.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;                                                  // a heading is never selected
                item.Host.Toggle(h.Section);
            };
        }
        var glyph = PanelLook.Glyph(h.Status, 14);
        glyph.Margin = new W.Thickness(0, 0, 6, 0);
        C.DockPanel.SetDock(glyph, C.Dock.Left);
        line.Children.Add(glyph);
        line.Children.Add(Ink(Typed(new C.TextBlock
        {
            Text = $"{h.Title.ToUpperInvariant()} · {PaneWords.Results(h.Rows)}", TextWrapping = W.TextWrapping.Wrap,
            VerticalAlignment = W.VerticalAlignment.Center,
        }, "type.overline"), StatusLook.Colour(h.Status)));
        if (!h.Foldable)
            line.MouseLeftButtonDown += (_, e) => e.Handled = true;
        return line;
    }

    private static W.UIElement Sub(SubItem item)
    {
        var line = new C.DockPanel { Margin = new W.Thickness(4, 6, 0, 3) };
        line.SetResourceReference(C.Panel.BackgroundProperty, PanelTokens.BgPane);
        var glyph = PanelLook.Glyph(item.Sub.Status, 11);                   // its place's glyph (the clock once stale)
        glyph.Margin = new W.Thickness(0, 1, 6, 0);
        glyph.VerticalAlignment = W.VerticalAlignment.Top;
        C.DockPanel.SetDock(glyph, C.Dock.Left);
        line.Children.Add(glyph);
        var t = Muted(item.Sub.Title);
        t.FontWeight = W.FontWeights.SemiBold;
        line.Children.Add(t);
        line.MouseLeftButtonDown += (_, e) => e.Handled = true;            // a sub-heading is never selected
        return line;
    }

    private static W.UIElement Row(RowItem item)
    {
        var p = item.Row;
        var r = p.Row;
        var mark = item.Mark;
        var stale = p.Status == PanelStatus.Stale;
        var text = new C.StackPanel { Margin = new W.Thickness(8 + 14 * (mark?.Depth ?? 0), 6, 8, 6) };
        // the one tree (2026-12-14): the status first, in its icon, word and colour, and what a "Needs you" row needs
        if (mark is not null)
            text.Children.Add(StatusWords(mark, stale));
        // "Reviewed" on an Architect review row (HandChecks): the architect's own check, kept in the project; the
        // row stays under "Architect review" (never a pass); while stale it can't change (the result may not hold now)
        if (mark?.Done is { } done)
            text.Children.Add(DoneTick(item, r, done, stale));

        // line 1: the glyph and the rule's name, the name with the row's whole width (nothing beside it: Revit trial,
        // a section in a column beside it squeezed the name to a word a line)
        var first = new C.DockPanel();
        var glyph = PanelLook.Glyph(p.Status, 14);
        glyph.Margin = new W.Thickness(0, 1, 6, 0);
        glyph.VerticalAlignment = W.VerticalAlignment.Top;
        C.DockPanel.SetDock(glyph, C.Dock.Left);
        first.Children.Add(glyph);
        if (mark is not null)
            glyph.Visibility = W.Visibility.Collapsed;          // the status words above say it
        // a result under its issue group (GOD-17): its place alone ("Level 1 › Door D47"), the rule said once above
        var named = mark is { InGroup: true } && IssueGroups.PlaceOf(r) is { Length: > 0 } place ? place : r.Name;
        first.Children.Add(Typed(new C.TextBlock { Text = named, FontWeight = W.FontWeights.SemiBold, TextWrapping = W.TextWrapping.Wrap }, Body));
        text.Children.Add(first);

        // line 2: what the heading doesn't say, then the figures in full (never cut: the limit and how far off are a
        // failure's most important words), wrapped; a cause alone at most two lines (the whole in its detail)
        var words = ResultList.SecondLine(r, mark?.Ask);           // a Question says its answer comes first (GOD-21 walkthrough)
        if (words.Length > 0)
        {
            var figures = r.Figures is not null || r.HowFar is not null || r.Figure is not null;
            var cause = Typed(new C.TextBlock { Text = words, TextWrapping = W.TextWrapping.Wrap, Margin = new W.Thickness(mark is null ? 20 : 0, 2, 0, 0) },
                              figures ? "type.figure" : Caption);
            if (!figures)
            {
                Ink(cause, PanelTokens.TextMuted);
                cause.TextTrimming = W.TextTrimming.CharacterEllipsis;
                cause.MaxHeight = 2 * 1.4 * PanelTokens.TypeOf(Caption).Size;
                cause.ToolTip = words;
            }
            text.Children.Add(cause);
        }
        // a fail's short quote of the code's own words, and an architect review row's (GOD-30: judging the rule means
        // reading them, so they are on its card); a row not checked says why where its own words don't
        if (mark is { InGroup: false } && PaneTree.QuotesTheCode(mark) && r.Quotes.FirstOrDefault()?.Text is { Length: > 0 } quote)
        {
            var q = Muted("“" + (quote.Length > QuoteLength ? quote[..QuoteLength].TrimEnd() + "…" : quote) + "”", top: 2);
            q.FontStyle = W.FontStyles.Italic;
            q.ToolTip = quote;
            text.Children.Add(q);
        }
        if (mark is not null && PaneTree.WhyWords(mark) is { } why)
            text.Children.Add(Muted(why, top: 2));

        // line 3: the section on its own line (muted, trimmed, the whole on hover), Show at its right, and before it
        // the "looked at" tick of a row in review or to check by hand (the architect's note: never a verdict)
        // a row with the Done tick has no "Looked at" box beside it: one checkbox a row (Ben, 2026-12-14); nor a question's
        // row: its answer is its own progress (design pass section 10, Ben 2026-12-20)
        var tickable = LookedAt.Offered(p, mark);
        var section = ResultList.SectionShown(r);                  // never the section the name already says
        if (section is not null || r.Elements.Count > 0 || tickable)
        {
            var third = new C.DockPanel { Margin = new W.Thickness(mark is null ? 20 : 0, 3, 0, 0) };
            if (r.Elements.Count > 0)
            {
                var show = new C.Button
                {
                    Content = mark is null ? "Show" : "Show in model", Padding = new W.Thickness(8, 0, 8, 0), Margin = new W.Thickness(8, 0, 0, 0),
                    VerticalAlignment = W.VerticalAlignment.Center, Focusable = false,
                    ToolTip = "Zoom to " + (r.Elements.Count == 1 ? "it" : $"its {r.Elements.Count} elements") + " in the model (Space)",
                };
                show.Click += (_, e) =>
                {
                    e.Handled = true;
                    item.Host.ShowRow(item);
                };
                C.DockPanel.SetDock(show, C.Dock.Right);
                third.Children.Add(show);
            }
            if (tickable)
            {
                var tick = CauseCardsView.Tick(new CauseCardsView.TickTag(false, r.Id), item.Host.IsLooked(r.Id), t => item.Host.TickRow(p, t));
                tick.Margin = new W.Thickness(8, 0, 0, 0);
                tick.Focusable = false;                                            // the row's keys stay the list's
                W.Automation.AutomationProperties.SetName(tick, "Looked at: " + r.Name);
                C.DockPanel.SetDock(tick, C.Dock.Right);
                third.Children.Add(tick);
            }
            var sec = Muted(section ?? "");
            sec.TextWrapping = W.TextWrapping.NoWrap;
            sec.TextTrimming = W.TextTrimming.CharacterEllipsis;
            sec.VerticalAlignment = W.VerticalAlignment.Center;
            sec.ToolTip = r.Section;
            third.Children.Add(sec);
            text.Children.Add(third);
        }

        // the bar: the status colour, or the stale grey once stale (never a verdict's colour on a stale row)
        var bar = new S.Rectangle { Width = 4 };
        bar.SetResourceReference(S.Shape.FillProperty, StatusLook.Bar(p.Status));
        // in the one tree, its status's colour: green only for a pass (the checker's "complies", measured), never stale;
        // once stale (GOD-12 item 5) a fail, needs-you or by-hand edge dimmed and a pass grey, the row's words saying so
        if (mark is not null)
            bar.SetResourceReference(S.Shape.FillProperty, stale ? PaneTree.StaleColour(mark.Status) : PaneTree.Colour(mark.Status));
        var dock = new C.DockPanel();
        C.DockPanel.SetDock(bar, C.Dock.Left);
        dock.Children.Add(bar);
        dock.Children.Add(text);
        W.Automation.AutomationProperties.SetName(dock, mark is null ? $"{StatusLook.Word(p.Status)}: {r.Name}" : PaneTree.RowName(mark, stale, r.Name));
        return dock;
    }

    private static W.UIElement Summary(SummaryItem item)
    {
        var box = new C.Border { Child = item.Build() };
        box.SetResourceReference(BackgroundProperty, PanelTokens.BgPane);
        box.MouseLeftButtonDown += (_, e) => e.Handled = true;              // never selected
        // the list item a screen reader reaches is named with what the entry draws, in its order (GOD-122 live eval and
        // rounds 7-8: its Borders and panels have no automation peer, so their names were never heard and it read its class
        // name; a second list of the words kept by hand left lines out): once it is in its container, and again when the
        // headline changes in place (ResultsView.Answered)
        box.Loaded += (_, _) => NameSummary(box);
        return box;
    }

    /// <summary>Names the summary entry's list item with the words it draws (<see cref="DrawnWords"/>), from any element in
    /// it or the item itself.</summary>
    internal static void NameSummary(W.DependencyObject inside)
    {
        var item = inside as C.ListBoxItem ?? Up<C.ListBoxItem>(inside);
        if (item is not null && DrawnWords(item) is { Length: > 0 } words)
            W.Automation.AutomationProperties.SetName(item, words);
    }

    /// <summary>The words an element draws, in their order: each shown text block's text (its runs together, read from its
    /// content where Text is empty: render 40n on c4d71cdfb heard no verdict), the text of
    /// what is collapsed or hidden left out, and a button's words too (its content); ". " between them.</summary>
    internal static string DrawnWords(W.DependencyObject root)
    {
        var said = new List<string>();
        void Walk(W.DependencyObject e)
        {
            if (e is W.UIElement { Visibility: not W.Visibility.Visible })
                return;
            // a text block built from runs (the verdict's title and counts) says nothing in Text: its content is read
            if (e is C.TextBlock t && (t.Text is { Length: > 0 } x ? x : new W.Documents.TextRange(t.ContentStart, t.ContentEnd).Text).Trim() is { Length: > 0 } text)
                said.Add(text.TrimEnd('.'));
            for (var i = 0; i < W.Media.VisualTreeHelper.GetChildrenCount(e); i++)
                Walk(W.Media.VisualTreeHelper.GetChild(e, i));
        }
        Walk(root);
        return string.Join(". ", said);
    }

    private static T? Up<T>(W.DependencyObject? e) where T : W.DependencyObject
    {
        while (e is not null and not T)
            e = W.Media.VisualTreeHelper.GetParent(e) ?? (e as W.FrameworkElement)?.Parent;
        return e as T;
    }

    private static W.UIElement Causes(CausesItem item)
    {
        var box = new C.Border { Child = item.Build() };
        box.SetResourceReference(BackgroundProperty, PanelTokens.BgPane);
        box.MouseLeftButtonDown += (_, e) => e.Handled = true;              // never selected
        return box;
    }

    private static W.UIElement Fold(FoldItem item)
    {
        var e = new C.Expander { Header = item.Title, IsExpanded = item.Open, Margin = new W.Thickness(0, 10, 0, 0) };
        void Fill()
        {
            e.Content ??= item.Build();
        }
        if (item.Open)
            Fill();
        e.Expanded += (_, _) =>
        {
            item.Open = true;
            item.Host.FoldChanged(item);
            Fill();
        };
        e.Collapsed += (_, _) =>
        {
            item.Open = false;
            item.Host.FoldChanged(item);
        };
        return e;
    }

    // ---- small pieces (as ResultsView's) --------------------------------------------------------------------

    private const string Body = "type.body";

    /// <summary>The characters of a fail's quote shown on its row (the whole on hover and in its detail).</summary>
    private const int QuoteLength = 140;
    private const string Caption = "type.caption";

    internal static C.TextBlock Typed(C.TextBlock t, string token)
    {
        t.SetResourceReference(StyleProperty, token);
        return t;
    }

    internal static C.TextBlock Ink(C.TextBlock t, string token)
    {
        t.SetResourceReference(C.TextBlock.ForegroundProperty, token);
        return t;
    }

    internal static C.TextBlock Muted(string text, double top = 0, double bottom = 0) =>
        Ink(Typed(new C.TextBlock { Text = text, TextWrapping = W.TextWrapping.Wrap, Margin = new W.Thickness(0, top, 0, bottom) }, Caption),
            PanelTokens.TextMuted);
}
