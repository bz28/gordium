using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>GOD-126 PR 4 (Ben's review of Dec 21: More facts' wording and layout). GOD-56: an unfamiliar question's
/// "What's this?" fold, its advice matching the checker. GOD-57: each summary row opens its step from the whole row.
/// GOD-58 (its scroll part): each page keeps its scroll position. GOD-60: "Unanswered only", counts following what is
/// shown. GOD-61: the search reads the law and the words an architect uses ("B&amp;B", "lodging", "alteration").</summary>
public sealed class SetupWordingTests
{
    private static string Src(string file) =>
        File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", file)).Replace("\r\n", "\n", StringComparison.Ordinal);

    private static RevitModel Model(Dictionary<Guid, MarkValue>? project = null) =>
        new() { Document = "x.rvt", Marked = [], ProjectMarks = TestPlaces.Placed(project), ProjectAddress = TestPlaces.IthacaAddress };

    private static SetupField Field(MarkDefinition m, SetupDraft? draft = null) =>
        SetupScreen.Build(Model(), [], null, draft).Fields.Single(f => f.Mark == m);

    [Fact]
    public void Occupant_load_increased_explains_itself_as_the_checker_reads_a_blank()
    {
        var help = FactHelp.Of(Marks.OccupantLoadIncreased);
        Assert.NotNull(help);
        // Ben's review: "Answer No if you design to Table 1004.5's count", never "leave blank if no increase"
        Assert.Contains("Answer No if you design to Table 1004.5's count", help!.Answer, StringComparison.Ordinal);
        Assert.DoesNotContain("leave it blank", help.Answer, StringComparison.OrdinalIgnoreCase);
        // a blank is read as Yes, as the mark itself says the checker reads it
        Assert.Contains("Left blank, Gordium reads it as Yes", help.Answer, StringComparison.Ordinal);
        Assert.Contains("Yes or blank:", Marks.OccupantLoadIncreased.Description, StringComparison.Ordinal);
        // the example's numbers: Table 1004.5, Residential 200 gross; 1,000 / 200 = 5
        Assert.Contains("5 occupants at Table 1004.5's 200 sq ft gross per occupant", help.Example, StringComparison.Ordinal);
        Assert.Contains("one occupant per 7 sq ft", help.Asks, StringComparison.Ordinal);
        Assert.Equal("BCNYS 1004.5 and 1004.5.1", help.Law);
        Assert.Null(FactHelp.Of(Marks.CornerLot));                 // a familiar question needs none
        var step = Src("MoreFactsStep.cs");
        Assert.Contains("if (FactHelp.Of(f.Mark) is not { } help)", step, StringComparison.Ordinal);
        Assert.Contains("fold.Expanded += SetupControls.OwnFold(fold, () => _open.Add(key));", step, StringComparison.Ordinal);
    }

    [Fact]
    public void The_search_reads_the_law_and_the_architects_own_words()
    {
        var bnb = Field(Marks.BedAndBreakfast);
        var title = SetupSteps.Question(bnb) ?? bnb.Label;
        foreach (var word in new[] { "B&B", "bnb", "lodging", "inn" })
            Assert.True(FactTopics.MatchesText(FactTopics.SearchText(bnb, title), word), word);
        // a section number finds the question its law cites
        var load = Field(Marks.OccupantLoadIncreased);
        Assert.True(FactTopics.MatchesText(FactTopics.SearchText(load, SetupSteps.Question(load) ?? load.Label), "1004.5.1"));
        // every word typed must match, as before
        Assert.False(FactTopics.MatchesText(FactTopics.SearchText(bnb, title), "lodging ramp"));
        Assert.True(FactTopics.MatchesText("anything", "  "));
    }

    [Fact]
    public void Unanswered_only_hides_what_is_answered_and_counts_follow_what_is_shown()
    {
        var draft = new SetupDraft();
        var corner = Field(Marks.CornerLot, draft);
        var lot = Field(Marks.LotSurveyed, draft);
        var title = SetupSteps.Question(corner) ?? corner.Label;
        // ticked: what is answered then hides (the snapshot), the rest shows
        draft.Choose(Marks.CornerLot, "No");
        var hidden = FactTopics.AnsweredWhenTicked([corner, lot], draft);
        Assert.Equal([Marks.CornerLot.Guid], hidden);
        Assert.False(FactTopics.Shown(corner, title, null, hiddenByFilter: hidden.Contains(corner.Mark.Guid)));
        // answered after the tick: stays in place (review round 1: a row taken away moved the rows under the pointer)
        draft.Choose(Marks.LotSurveyed, "Yes");
        Assert.DoesNotContain(Marks.LotSurveyed.Guid, hidden);
        Assert.True(FactTopics.Shown(lot, SetupSteps.Question(lot) ?? lot.Label, null, hiddenByFilter: FactTopics.HiddenByFilter(lot, draft, hidden)));
        Assert.True(FactTopics.HiddenByFilter(corner, draft, hidden));
        // one in the snapshot blank again (Undo changes): shown again, never hidden as answered (review round 2)
        var undone = new SetupDraft();
        Assert.False(FactTopics.HiddenByFilter(corner, undone, hidden));
        // no snapshot: any answer hides
        Assert.True(FactTopics.HiddenByFilter(lot, draft, null));
        // blank again, it leaves the snapshot for good: answered again, it stays in place (review round 3)
        var pruned = FactTopics.StillAnswered(hidden, [corner, lot], undone);
        Assert.DoesNotContain(Marks.CornerLot.Guid, pruned);
        undone.Choose(Marks.CornerLot, "Yes");
        Assert.False(FactTopics.HiddenByFilter(corner, undone, pruned));
        Assert.Equal("2 of 5 shown", FactTopics.ShownWords(2, 5));
        // what stands in for "None of the others" says what hides the lines (never "Clear the search" with none typed)
        Assert.Equal("Untick \"Unanswered only\" to use \"None of the others\".", FactTopics.HiddenWords("\"None of the others\"", false, true));
        Assert.Equal(FactTopics.NoneHiddenWords, FactTopics.HiddenWords("\"None of the others\"", true, false));
        Assert.Equal(FactTopics.UseHiddenWords, FactTopics.HiddenWords("what the model shows", true, false));
        Assert.StartsWith("Clear the search and untick", FactTopics.HiddenWords("x", true, true), StringComparison.Ordinal);
        var step = Src("MoreFactsStep.cs");
        Assert.Contains("row.Visibility = FactTopics.Shown(field, title, search, Hidden(field))", step, StringComparison.Ordinal);
        Assert.Contains("UnansweredOnly && FactTopics.HiddenByFilter(f, _draft, _open.Contains(SnapKey)", step, StringComparison.Ordinal);
        Assert.Contains("var still = FactTopics.StillAnswered(snapshot, _rows.Select(r => r.Field), _draft);", step, StringComparison.Ordinal);
        Assert.Contains("_open.Remove(HideKey + g.ToString(\"N\"));", step, StringComparison.Ordinal);
        Assert.Contains("foreach (var g in FactTopics.AnsweredWhenTicked(_rows.Select(r => r.Field), _draft))", step, StringComparison.Ordinal);
        Assert.Contains("count.Text = any ? FactTopics.ShownWords(hits, _rows.Count(r => ReferenceEquals(r.Topic, topic))) : words;", step, StringComparison.Ordinal);
        Assert.Contains("var any = search.Trim().Length > 0 || only;", step, StringComparison.Ordinal);
    }

    [Fact]
    public void Each_page_opens_where_it_was_left_until_the_form_is_opened_afresh()
    {
        var at = new SetupPageScroll();
        var more = SetupPageScroll.Key(SetupPage.MoreFacts, null);
        var rooms = SetupPageScroll.Key(SetupPage.Rooms, null);
        Assert.Equal(0, at.Open(more));                           // never seen: its top
        at.Leave(more, 640);
        at.Leave(rooms, -5);
        Assert.Equal(640, at.Open(more));
        Assert.Equal(0, at.Open(rooms));
        Assert.Equal(0, at.Open(SetupPageScroll.Key(SetupPage.Rooms, "escape")));   // a list page is a page of its own
        at.Forget();
        Assert.Equal(0, at.Open(more));
        var view = Src("ResultsView.cs");
        Assert.Contains("_pageScroll.Leave(SetupPageScroll.Key(tab!.Value, list), PaneScroll.Release(offset, _setupPad));", view, StringComparison.Ordinal);
        Assert.Contains("offset = _pageScroll.Open(SetupPageScroll.Key(_setup.Page, _setup.ListKey));", view, StringComparison.Ordinal);
        Assert.Contains("_pageScroll.Forget();", view, StringComparison.Ordinal);
    }

    [Fact]
    public void Each_summary_row_opens_its_step_from_the_whole_row()
    {
        var frame = Src("SetupFrame.cs");
        Assert.Contains("private static C.Button Row(SetupPage page, ISetupStep step, Action<SetupPage> edit)", frame, StringComparison.Ordinal);
        Assert.Contains("open.Click += (_, _) => edit(page);", frame, StringComparison.Ordinal);
        Assert.DoesNotContain("\"Edit\"", frame, StringComparison.Ordinal);
        Assert.DoesNotContain("confirm ? \"Confirm\"", frame, StringComparison.Ordinal);
        // clickable over its whole area, never only over its words (review round 1)
        Assert.Contains("row.Background = M.Brushes.Transparent;", frame, StringComparison.Ordinal);
        Assert.DoesNotContain("Edit link", Src("../Gordium.Revit.Reading/SetupPages.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain("its link \"Confirm\"", frame, StringComparison.Ordinal);
        foreach (var file in new[] { "SetupView.cs", "SetupFlow.cs", "../Gordium.Revit.Reading/SetupPages.cs", "../Gordium.Revit.Reading/SetupPageScroll.cs" })
            Assert.DoesNotContain("'s Edit", Src(file), StringComparison.Ordinal);
        Assert.DoesNotContain("summary's Edit", File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "tests", "Gordium.Revit.Reading.Tests", "SetupPagesTests.cs")), StringComparison.Ordinal);
        // a row to confirm only opens its step: the click is edit(page), nothing confirmed on the summary
        var row = frame[frame.IndexOf("private static C.Button Row(", StringComparison.Ordinal)..];
        Assert.DoesNotContain("ConfirmBooks", row, StringComparison.Ordinal);
    }
}
