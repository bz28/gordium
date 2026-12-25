using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Answering in place (Linear GOD-29; design pass sections 5, 10 and 12, Decisions 5 and 6, Ben 2026-12-20): the
/// No | Yes switch with both sides empty until answered (GOD-54: it replaced the Yes / No toggle), the "Choose… ▾" menu, the pane foot's one Save, and step 4 by topic. Each test fails
/// if a blank is ever drawn or saved as an answer, if a click answers a side the architect didn't pick, or if an answer
/// given in place would save anything other than what the Setup form's Save writes for the same choice: a No nobody gave
/// can turn a fail into a pass.</summary>
public sealed class AnswerInPlaceTests
{
    private static RevitModel Model(Dictionary<Guid, MarkValue>? project = null) =>
        new() { Document = "x.rvt", Marked = [], ProjectMarks = TestPlaces.Placed(project), ProjectAddress = TestPlaces.IthacaAddress };

    private static SetupScreen Screen(RevitModel model, SetupDraft? draft = null) => SetupScreen.Build(model, [], null, draft);

    private static SetupField Field(RevitModel model, MarkDefinition mark) => Screen(model).Fields.Single(f => f.Mark == mark);

    /// <summary>A tap's choice put in the draft as the pane does it (EntryView.LiveAnswer, SetupControls.Answer).</summary>
    private static void Apply(SetupDraft draft, MarkDefinition mark, AnswerTap tap)
    {
        if (tap.Tap == YesNoTap.Choose)
            draft.Choose(mark, tap.Value!);
        else if (tap.Tap == YesNoTap.Forget)
            draft.Forget(mark);
    }

    /// <summary>A click on a switch's side worth <paramref name="value"/>, as YesNoSwitch passes it on.</summary>
    private static void Click(SetupDraft draft, MarkDefinition mark, string? held, string value)
    {
        switch (YesNoAnswer.Tap(draft.Chosen(mark), held, value))
        {
            case YesNoTap.Choose:
                draft.Choose(mark, value);
                break;
            case YesNoTap.Forget:
                draft.Forget(mark);
                break;
        }
    }

    /// <summary>GOD-54: on a blank model every yes/no question's switch has neither side selected and says "Not
    /// answered"; nothing is chosen until a side is clicked, and no undo arrow shows. (On main the toggle drew blank and No
    /// alike, and these questions took the toggle.)</summary>
    [Fact]
    public void Every_yes_no_switch_on_a_blank_model_has_neither_side_selected()
    {
        var fields = Screen(Model()).Fields.Where(f => f.Kind == FieldKind.YesNo && YesNoSwitchState.Fits(f.Choices)).ToList();
        Assert.NotEmpty(fields);
        Assert.All(fields, f =>
        {
            var held = ChooseMenu.Held(f);
            Assert.All(YesNoSwitchState.Sides(f.Choices), side => Assert.False(YesNoSwitchState.IsSelected(null, held, side.Value)));
            Assert.Equal(ChooseMenu.NotAnswered, YesNoSwitchState.Status(f.Choices, null, held));
            Assert.False(YesNoSwitchState.CanUndo(null, held));
        });
    }

    /// <summary>GOD-54: a click fills a side; clicking the selected side again drops the unsaved choice (back to not
    /// answered); the other side changes it; the undo arrow drops it and writes nothing.</summary>
    [Fact]
    public void A_click_fills_a_side_the_selected_side_again_forgets_it_and_the_undo_arrow_forgets_it()
    {
        var model = Model();
        var f = Field(model, Marks.CornerLot);
        var draft = new SetupDraft();
        var held = ChooseMenu.Held(f);
        Assert.Null(held);
        Click(draft, f.Mark, held, "Yes");
        Assert.Equal("Yes", draft.Chosen(f.Mark));
        Assert.True(YesNoSwitchState.IsSelected(draft.Chosen(f.Mark), held, "Yes"));
        Assert.False(YesNoSwitchState.IsSelected(draft.Chosen(f.Mark), held, "No"));
        Assert.Equal("Yes", YesNoSwitchState.Status(f.Choices, draft.Chosen(f.Mark), held));
        Assert.True(YesNoSwitchState.CanUndo(draft.Chosen(f.Mark), held));
        // the selected side again: forgotten, neither side selected (never a No nobody gave)
        Click(draft, f.Mark, held, "Yes");
        Assert.Null(draft.Chosen(f.Mark));
        Assert.Equal(ChooseMenu.NotAnswered, YesNoSwitchState.Status(f.Choices, draft.Chosen(f.Mark), held));
        // the other side changes it
        Click(draft, f.Mark, held, "No");
        Click(draft, f.Mark, held, "Yes");
        Assert.Equal("Yes", draft.Chosen(f.Mark));
        // the undo arrow (SetupDraft.Forget, as YesNoSwitch.Answer passes it on): back to not answered, nothing to save
        Assert.Contains("back to not answered", YesNoSwitchState.UndoWords(held, v => v), StringComparison.Ordinal);
        draft.Forget(f.Mark);
        Assert.Null(draft.Chosen(f.Mark));
        Assert.False(YesNoSwitchState.CanUndo(draft.Chosen(f.Mark), held));
        Assert.Empty(draft.Writes(Screen(model, draft).Fields).Writes);
    }

    /// <summary>GOD-54: an answer only saved in Project Information shows its side; clicking that side again changes
    /// nothing (Revit can't empty a saved Yes / No from here, and the switch never shows a blank the model holds an answer
    /// for), and its hover says so; the other side is a choice, which the undo arrow takes back to what is saved.</summary>
    [Fact]
    public void A_saved_answer_shows_its_side_clicking_it_again_changes_nothing_and_undo_goes_back_to_it()
    {
        var f = Field(Model(new() { [Marks.CornerLot.Guid] = new(true, 1) }), Marks.CornerLot);
        var held = ChooseMenu.Held(f);
        Assert.Equal("Yes", held);
        Assert.True(YesNoSwitchState.IsSelected(null, held, "Yes"));
        Assert.Equal(YesNoTap.Keep, YesNoAnswer.Tap(null, held, "Yes"));
        Assert.Contains("Clicking Yes again changes nothing: click the other side", YesNoSwitchState.SideWords(null, held, "Yes", v => v), StringComparison.Ordinal);
        Assert.False(YesNoSwitchState.CanUndo(null, held));                         // no arrow: nothing of the architect's
        var draft = new SetupDraft();
        Click(draft, f.Mark, held, "No");
        Assert.Equal("No", draft.Chosen(f.Mark));
        Assert.True(YesNoSwitchState.CanUndo(draft.Chosen(f.Mark), held));
        Assert.Contains("back to Yes, as saved", YesNoSwitchState.UndoWords(held, v => v), StringComparison.Ordinal);
        // the selected unsaved side again: forgotten, the saved Yes shown again
        Click(draft, f.Mark, held, "No");
        Assert.Null(draft.Chosen(f.Mark));
        Assert.Equal("Yes", YesNoSwitchState.Status(f.Choices, draft.Chosen(f.Mark), held));
    }

    /// <summary>Review of GOD-54: the model holds Yes; No clicked, then Yes: that is the saved answer again, so the
    /// unsaved No is dropped (as the menu's pick of the saved answer does), never kept as a "change" to Yes beside an undo
    /// arrow saying "back to Yes" while Save counts nothing. (Fails without the fix: Yes was chosen into the draft and the
    /// arrow showed.)</summary>
    [Fact]
    public void Clicking_back_to_the_saved_side_drops_the_unsaved_choice_and_no_undo_arrow_shows()
    {
        var model = Model(new() { [Marks.CornerLot.Guid] = new(true, 1) });
        var f = Field(model, Marks.CornerLot);
        var held = ChooseMenu.Held(f);
        Assert.Equal("Yes", held);
        var draft = new SetupDraft();
        Click(draft, f.Mark, held, "No");
        Assert.Equal("No", draft.Chosen(f.Mark));
        Assert.Contains("go back to Yes, as saved", YesNoSwitchState.SideWords(draft.Chosen(f.Mark), held, "Yes", v => v), StringComparison.Ordinal);
        Assert.Equal(YesNoTap.Forget, YesNoAnswer.Tap(draft.Chosen(f.Mark), held, "Yes"));
        Click(draft, f.Mark, held, "Yes");
        Assert.Null(draft.Chosen(f.Mark));
        Assert.Equal("Yes", YesNoSwitchState.Status(f.Choices, draft.Chosen(f.Mark), held));
        Assert.False(YesNoSwitchState.CanUndo(draft.Chosen(f.Mark), held));
        Assert.Empty(draft.Writes(Screen(model, draft).Fields).Writes);
        // a draft that holds the saved value however it got there (saved since): no arrow beside it
        Assert.False(YesNoSwitchState.CanUndo("Yes", "Yes"));
        Assert.True(YesNoSwitchState.CanUndo("No", "Yes"));
    }

    /// <summary>Review of GOD-54: Setup's required switch is given what Revit holds even when it is neither side's value
    /// (SetupControls.Segmented); its status says "Not answered", so each side's hover says the same, never "Click to change
    /// the answer to Yes" over a switch with nothing selected. (Fails without the fix: the raw words counted as an answer.)</summary>
    [Fact]
    public void Words_revit_holds_that_are_neither_side_read_as_not_answered_on_every_side()
    {
        IReadOnlyList<FieldChoice> choices = [new("No", "No"), new("Yes", "Yes")];
        const string raw = "maybe";
        Assert.Equal(ChooseMenu.NotAnswered, YesNoSwitchState.Status(choices, null, raw));
        Assert.Null(YesNoSwitchState.HeldSide(choices, raw));
        Assert.Equal("Yes", YesNoSwitchState.HeldSide(choices, "Yes"));
        Assert.Null(YesNoSwitchState.HeldSide(choices, null));
        Assert.All(choices, c => Assert.StartsWith("Not answered", YesNoSwitchState.SideWords(null, YesNoSwitchState.HeldSide(choices, raw), c.Value, v => v),
                                                   StringComparison.Ordinal));
        // the drawn switch gives each side these words (YesNoSwitch.Make)
        var yesNo = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "YesNoSwitch.cs"));
        Assert.Contains("var sideHeld = YesNoSwitchState.HeldSide(choices, held);", yesNo, StringComparison.Ordinal);
        Assert.Contains("ToolTip = YesNoSwitchState.SideWords(chosen, sideHeld, c.Value, LabelOf),", yesNo, StringComparison.Ordinal);
    }

    /// <summary>GOD-54: the sides read No, then Yes, left to right, each writing its own value (by words, never by
    /// position), and the drawn switch never uses the pass colour or a tick.</summary>
    [Fact]
    public void The_sides_read_no_then_yes_and_never_look_like_a_pass()
    {
        var corner = Field(Model(), Marks.CornerLot);
        Assert.Equal(["No", "Yes"], YesNoSwitchState.Sides(corner.Choices).Select(c => c.Label));
        Assert.Equal(["No", "Yes"], YesNoSwitchState.Sides(corner.Choices).Select(c => c.Value));
        Assert.Equal(["No", "Yes"], YesNoSwitchState.Sides([new("Yes", "Yes"), new("No", "No")]).Select(c => c.Label));
        foreach (var file in new[] { "YesNoSwitch.cs", "AnswerSwitch.cs" })
        {
            var addin = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", file));
            Assert.DoesNotContain("StatusPass", addin, StringComparison.Ordinal);
            Assert.DoesNotContain("✓", addin, StringComparison.Ordinal);
        }
    }

    /// <summary>GOD-54: Setup's optional facts and the results pane's questions draw a yes/no question as the No | Yes
    /// switch with its undo arrow, any other single answer as the menu; the old toggle is gone. (Fails on main, where
    /// both drew AnswerSwitch.Toggle.)</summary>
    [Fact]
    public void Setup_and_the_questions_card_draw_yes_no_as_the_switch()
    {
        string Addin(string file) => File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", file)).Replace("\r\n", "\n", StringComparison.Ordinal);
        var setup = Addin("SetupControls.cs");
        // a switch drawn again in the click, and More facts' rows' switch, whose tap shows in place first (GOD-52): the
        // same choose and forget either way
        Assert.Contains("""
        if (!inPlace && YesNoSwitchState.Fits(choices))
            return YesNoSwitch.Answer(name, choices, chosen, held, (c, v) => ChooseFrom(c, f.Mark, v), c => ForgetFrom(c, f.Mark));
        return YesNoSwitchState.Fits(choices)
            ? YesNoSwitch.Answer(name, choices, chosen, held, (c, v) => Tapped(() => ChooseFrom(c, f.Mark, v)), c => Tapped(() => ForgetFrom(c, f.Mark)),
""", setup, StringComparison.Ordinal);
        var results = Addin("ResultsList.cs");
        Assert.Contains("""
            W.FrameworkElement control = f.Kind == FieldKind.YesNo && YesNoSwitchState.Fits(f.Choices)
                ? YesNoSwitch.Answer(name, f.Choices, chosen, held, Choose, Forget)
""", results, StringComparison.Ordinal);
        var yesNo = Addin("YesNoSwitch.cs");
        Assert.Contains("var (frame, set) = Built(name, YesNoSwitchState.Sides(choices), chosen, held, choose, forget, stretch: false, current, Changed);", yesNo, StringComparison.Ordinal);
        Assert.Contains("var canUndo = YesNoSwitchState.CanUndo(chosen, held);", yesNo, StringComparison.Ordinal);
        Assert.Contains("Visibility = canUndo ? W.Visibility.Visible : W.Visibility.Hidden,", yesNo, StringComparison.Ordinal);
        Assert.Contains("            if (!canUndo)\n                return;", yesNo, StringComparison.Ordinal);
        Assert.Contains("            forget(side);", yesNo, StringComparison.Ordinal);
        // the arrow only forgets: it never chooses
        var arrow = yesNo[yesNo.IndexOf("undo.Click += (_, _) =>", StringComparison.Ordinal)..yesNo.IndexOf("row.Children.Add(frame);", StringComparison.Ordinal)];
        Assert.DoesNotContain("choose(", arrow, StringComparison.Ordinal);
        foreach (var file in Directory.GetFiles(Path.Combine(Env.Repo, "apps", "revit_addin", "src"), "*.cs", SearchOption.AllDirectories))
        {
            var code = File.ReadAllText(file);
            Assert.DoesNotContain("AnswerSwitch.Toggle", code, StringComparison.Ordinal);
            Assert.DoesNotContain("YesNoToggle", code, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_has_none_line_asks_has_it_so_no_writes_yes_to_its_mark()
    {
        // Ramps is the "has none" mark NoRamps: the switch asks "has it?", so its No side writes Yes ("has none") and its
        // Yes side writes No, by the line's own choices (never read by position)
        var model = Model();
        var item = BuildingChecklist.Items(Screen(model)).Single(i => i.Mark == Marks.NoRamps);
        Assert.True(YesNoSwitchState.Fits(item.Choices));
        var sides = YesNoSwitchState.Sides(item.Choices);
        Assert.Equal(["No", "Yes"], sides.Select(c => c.Label));
        Assert.Equal(["Yes", "No"], sides.Select(c => c.Value));
        var draft = new SetupDraft();
        Click(draft, item.Mark, ChooseMenu.Held(item.Field), sides[0].Value);       // "No ramps"
        var write = Assert.Single(draft.Writes(Screen(model, draft).Fields).Writes);
        Assert.Equal(Marks.NoRamps, write.Mark);
        Assert.Equal(new MarkValue(true, 1), write.Value);
        Assert.Equal("No", YesNoSwitchState.Status(item.Choices, draft.Chosen(item.Mark), ChooseMenu.Held(item.Field)));
    }

    [Fact]
    public void Words_revit_holds_that_are_neither_side_show_neither_side_selected()
    {
        // a list that is not one Yes and one No takes the menu, never the switch
        Assert.False(YesNoSwitchState.Fits([new("Survey", "Yes"), new("Tax map", "No"), new("x", "Maybe")]));
        IReadOnlyList<FieldChoice> yesNo = [new("Yes", "Yes"), new("No", "No")];
        Assert.All(yesNo, c => Assert.False(YesNoSwitchState.IsSelected(null, "maybe", c.Value)));
        Assert.Equal(ChooseMenu.NotAnswered, YesNoSwitchState.Status(yesNo, null, "maybe"));
        Assert.Throws<ArgumentException>(() => YesNoSwitchState.Sides([new("A", "A"), new("B", "B")]));
    }

    [Fact]
    public void The_menu_says_choose_until_answered_and_lists_every_choice()
    {
        var f = Field(Model(), Marks.ConstructionType);
        Assert.Equal(ChooseMenu.Blank, ChooseMenu.Words(f.Choices, null, ChooseMenu.Held(f)));
        var first = f.Choices[0];
        Assert.Equal(new AnswerTap(YesNoTap.Choose, first.Value), ChooseMenu.Pick(null, null, first.Value));
        Assert.Equal(first.Label, ChooseMenu.Words(f.Choices, first.Value, null));
        Assert.Equal(AnswerTap.Keep, ChooseMenu.Pick(first.Value, null, first.Value));
        // picking what is saved forgets the unsaved choice
        Assert.Equal(new AnswerTap(YesNoTap.Forget, null), ChooseMenu.Pick(f.Choices[1].Value, first.Value, first.Value));
        Assert.Equal(AnswerTap.Keep, ChooseMenu.Pick(null, first.Value, first.Value));
    }

    /// <summary>Safety: an answer given in place saves exactly what the Setup form's Save writes for the same choice
    /// (SetupFacts.SaveWrites, its Project Information part), one write per answer, nothing for an untouched field.</summary>
    [Fact]
    public void An_answer_given_in_place_saves_exactly_as_the_setup_form_would()
    {
        var model = Model();
        var screen = Screen(model);
        var corner = screen.Fields.Single(f => f.Mark == Marks.CornerLot);
        var type = screen.Fields.Single(f => f.Mark == Marks.ConstructionType);
        var pane = new SetupDraft();
        Click(pane, corner.Mark, ChooseMenu.Held(corner), "No");
        Apply(pane, type.Mark, ChooseMenu.Pick(null, ChooseMenu.Held(type), type.Choices[0].Value));
        var form = new SetupDraft();
        form.Choose(corner.Mark, "No");
        form.Choose(type.Mark, type.Choices[0].Value);
        var inPlace = pane.Writes(screen.Fields);
        var (fromForm, _) = SetupFacts.SaveWrites(model, form, Screen(model, form));
        Assert.Empty(inPlace.Problems);
        Assert.Equal(2, inPlace.Writes.Count);
        foreach (var w in inPlace.Writes)
            Assert.Equal(w, fromForm.Single(x => x.Mark == w.Mark));
        Assert.Equal(2, ProjectQuestions.PendingCount(screen.Fields, pane));
        // a field listed twice is counted once
        Assert.Equal(2, ProjectQuestions.PendingCount([.. screen.Fields, corner], pane));
        Assert.Equal("Save 2 answers and check", ProjectQuestions.SaveWords(ProjectQuestions.PendingCount(screen.Fields, pane)));
        Assert.Equal("Save 1 answer and check", ProjectQuestions.SaveWords(1));
    }

    [Fact]
    public void Step_four_puts_every_fact_in_exactly_one_topic_and_never_says_0_of()
    {
        var model = Model();
        var draft = new SetupDraft();
        var facts = MoreFacts.Items(Screen(model, draft), draft);
        Assert.NotEmpty(facts);
        var topics = FactTopics.Group(facts);
        Assert.Equal(facts.Count, topics.Sum(t => t.Facts.Count));
        Assert.Equal(facts.Select(f => f.Field.Mark).OrderBy(m => m.Name), topics.SelectMany(t => t.Facts).Select(f => f.Field.Mark).OrderBy(m => m.Name));
        Assert.DoesNotContain(topics, t => t.Name == FactTopics.Building);          // the checklist's own topic
        Assert.Equal(topics.Select(t => t.Name), FactTopics.Order.Where(o => topics.Any(t => t.Name == o)));
        Assert.Equal("14", FactTopics.CountWords(0, 14));
        Assert.Equal("2 answered", FactTopics.CountWords(2, 14));
        Assert.True(FactTopics.Matches("Is it a corner lot?", "corner LOT"));
        Assert.False(FactTopics.Matches("Is it a corner lot?", "corner ramp"));
        Assert.True(FactTopics.Matches("Anything", "  "));
        // a blank is not answered; a saved or chosen answer is
        var corner = Screen(model).Fields.Single(f => f.Mark == Marks.CornerLot);
        Assert.False(FactTopics.Answered(corner, draft));
        draft.Choose(corner.Mark, "No");
        Assert.True(FactTopics.Answered(corner, draft));
        // review round 1: words Revit holds that match no choice are not an answer, as the menu beside them says
        // ("Choose…"); a choice it holds, in any capitalisation, is
        var odd = Field(Model(new() { [Marks.ConstructionType.Guid] = new(true, Text: "(leave blank)") }), Marks.ConstructionType);
        Assert.Null(ChooseMenu.Held(odd));
        Assert.False(FactTopics.Answered(odd, new SetupDraft()));
        var vb = Field(Model(new() { [Marks.ConstructionType.Guid] = new(true, Text: "vb") }), Marks.ConstructionType);
        Assert.True(FactTopics.Answered(vb, new SetupDraft()));
    }

    [Fact]
    public void Project_details_has_no_question_headings_and_one_check_button()
    {
        var frame = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "SetupFrame.cs"));
        // decision 3 (Ben, 2026-12-20): none of the four screens draws its question heading
        Assert.DoesNotContain("step.Question", frame, StringComparison.Ordinal);
        Assert.DoesNotContain("\"type.question\"", frame, StringComparison.Ordinal);
        // decision 2: Code books draws no grey "in force, not checked" list
        var books = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "CodeBooksStep.cs"));
        Assert.DoesNotContain("NotYet", books, StringComparison.Ordinal);
        Assert.False(PaneWords.HeaderCheckAgain(PaneShows.Setup, everShownResults: true));
    }
}
