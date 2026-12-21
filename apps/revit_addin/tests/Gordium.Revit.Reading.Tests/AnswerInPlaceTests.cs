using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Answering in place (Linear GOD-29; design pass sections 5, 10 and 12, Decisions 5 and 6, Ben 2026-12-20): the
/// Yes / No toggle that starts blank, the "Choose… ▾" menu, the pane foot's one Save, and step 4 by topic. Each test fails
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
    private static void Apply(SetupDraft draft, MarkDefinition mark, ToggleTap tap)
    {
        if (tap.Tap == YesNoTap.Choose)
            draft.Choose(mark, tap.Value!);
        else if (tap.Tap == YesNoTap.Forget)
            draft.Forget(mark);
    }

    [Fact]
    public void Every_yes_no_toggle_on_a_blank_model_starts_blank_and_a_click_with_no_side_answers_nothing()
    {
        var fields = Screen(Model()).Fields.Where(f => f.Kind == FieldKind.YesNo && YesNoToggle.Fits(f.Choices)).ToList();
        Assert.NotEmpty(fields);
        Assert.All(fields, f =>
        {
            Assert.Equal(ToggleFace.Blank, YesNoToggle.Face(f.Choices, null, ChooseMenu.Held(f)));
            Assert.Equal(YesNoToggle.NotAnswered, YesNoToggle.Words(YesNoToggle.Face(f.Choices, null, ChooseMenu.Held(f))));
            // Space or Enter on a blank toggle has no half: nothing is chosen (never a side the architect didn't pick)
            Assert.Equal(ToggleTap.Keep, YesNoToggle.Click(f.Choices, null, ChooseMenu.Held(f), rightHalf: null));
            Assert.False(YesNoToggle.CanClear(null));
        });
    }

    [Fact]
    public void The_right_half_answers_yes_the_left_no_then_a_click_flips_and_clear_takes_it_back()
    {
        var f = Field(Model(), Marks.CornerLot);
        var draft = new SetupDraft();
        string? Held() => ChooseMenu.Held(f);
        Apply(draft, f.Mark, YesNoToggle.Click(f.Choices, draft.Chosen(f.Mark), Held(), rightHalf: true));
        Assert.Equal("Yes", draft.Chosen(f.Mark));
        Assert.Equal(ToggleFace.Yes, YesNoToggle.Face(f.Choices, draft.Chosen(f.Mark), Held()));
        // answered: a click flips it, wherever it lands
        Apply(draft, f.Mark, YesNoToggle.Click(f.Choices, draft.Chosen(f.Mark), Held(), rightHalf: true));
        Assert.Equal("No", draft.Chosen(f.Mark));
        Assert.True(YesNoToggle.CanClear(draft.Chosen(f.Mark)));
        draft.Forget(f.Mark);                                                // Clear answer
        Assert.Equal(ToggleFace.Blank, YesNoToggle.Face(f.Choices, draft.Chosen(f.Mark), Held()));
        // the left half of a blank toggle answers No; the keys say their side
        Assert.Equal(new ToggleTap(YesNoTap.Choose, "No"), YesNoToggle.Click(f.Choices, null, Held(), rightHalf: false));
        Assert.Equal(new ToggleTap(YesNoTap.Choose, "Yes"), YesNoToggle.Set(f.Choices, null, Held(), yes: true));
        Assert.Equal(ToggleTap.Keep, YesNoToggle.Set(f.Choices, "No", Held(), yes: false));
    }

    [Fact]
    public void A_saved_answer_shows_its_side_flipping_back_to_it_forgets_the_choice_and_it_is_never_drawn_as_a_pass()
    {
        var f = Field(Model(new() { [Marks.CornerLot.Guid] = new(true, 1) }), Marks.CornerLot);
        var held = ChooseMenu.Held(f);
        Assert.Equal("Yes", held);
        Assert.Equal(ToggleFace.Yes, YesNoToggle.Face(f.Choices, null, held));
        Assert.Equal(new ToggleTap(YesNoTap.Choose, "No"), YesNoToggle.Click(f.Choices, null, held, rightHalf: null));
        // back to what Project Information holds: the unsaved choice forgotten, nothing for Save to write
        Assert.Equal(new ToggleTap(YesNoTap.Forget, null), YesNoToggle.Click(f.Choices, "No", held, rightHalf: null));
        // a saved answer can't be cleared from here (Revit can't empty a Yes / No), and says so
        Assert.False(YesNoToggle.CanClear(null));
        Assert.Contains("change it there", YesNoToggle.ClearWords(null, held), StringComparison.Ordinal);
        // the drawn control never uses the pass colour or a tick
        var addin = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "AnswerSwitch.cs"));
        Assert.DoesNotContain("StatusPass", addin, StringComparison.Ordinal);
        Assert.DoesNotContain("✓", addin, StringComparison.Ordinal);
        // the half comes only from the release that makes the click (ToggleRelease), never the pointer read at the click
        Assert.Contains("button.Click += (_, _) => Apply(YesNoToggle.Click(choices, chosen, held, release.Take()));", addin, StringComparison.Ordinal);
        Assert.Contains("button.PreviewMouseLeftButtonUp += (_, e) => release.Released(e.GetPosition(button).X, button.ActualWidth, button.IsPressed);", addin, StringComparison.Ordinal);
        Assert.Contains("release.Clear()), handledEventsToo: true);", addin, StringComparison.Ordinal);
        Assert.DoesNotContain("Mouse.GetPosition", addin, StringComparison.Ordinal);
        Assert.DoesNotContain("MostRecentInputDevice", addin, StringComparison.Ordinal);
        // without a mouse (the keyboard, a screen reader on the keyboard) each side is one exact key: Y or Right is Yes,
        // N or Left is No, never a guess; and the toggle's help says so (coordinator, round 2)
        Assert.Contains("I.Key.Y or I.Key.Right => true,", addin, StringComparison.Ordinal);
        Assert.Contains("I.Key.N or I.Key.Left => false,", addin, StringComparison.Ordinal);
        Assert.Contains("Apply(YesNoToggle.Set(choices, chosen, held, y));", addin, StringComparison.Ordinal);
        var corner = Field(Model(), Marks.CornerLot);
        Assert.Contains("press Y or N", YesNoToggle.Help(corner.Choices, null, null), StringComparison.Ordinal);
        Assert.Equal(new ToggleTap(YesNoTap.Choose, "Yes"), YesNoToggle.Set(corner.Choices, null, null, yes: true));
        Assert.Equal(new ToggleTap(YesNoTap.Choose, "No"), YesNoToggle.Set(corner.Choices, null, null, yes: false));
    }

    /// <summary>Review round 1 of GOD-29 (a false pass's way in): the toggle read the pointer's position whenever the
    /// mouse was the last device, so a screen reader's or voice control's invoke of a blank toggle, after a click
    /// elsewhere, answered Yes or No by wherever the pointer was. A half now comes only from a left button released on
    /// the toggle while pressed, for that one click.</summary>
    [Fact]
    public void Only_a_mouse_release_on_the_toggle_gives_its_click_a_half()
    {
        var blank = Field(Model(), Marks.CornerLot).Choices;
        var r = new ToggleRelease();
        // an invoke (or Space, Enter) with no release: no half, so a blank toggle answers nothing
        Assert.Null(r.Take());
        Assert.Equal(YesNoTap.Keep, YesNoToggle.Click(blank, null, null, r.Take()).Tap);
        // a release on the right half while pressed: Yes, for that click only
        r.Released(30, 40, pressed: true);
        Assert.Equal("Yes", YesNoToggle.Click(blank, null, null, r.Take()).Value);
        Assert.Null(r.Take());                                         // a later invoke has none
        r.Released(5, 40, pressed: true);
        Assert.Equal("No", YesNoToggle.Click(blank, null, null, r.Take()).Value);
        // a release not ending a press on the toggle (pressed elsewhere, dragged over): no half
        r.Released(30, 40, pressed: false);
        Assert.Null(r.Take());
        // a release whose click didn't come (Clear, after the mouse-up): dropped, never used by a later invoke
        r.Released(30, 40, pressed: true);
        r.Clear();
        Assert.Null(r.Take());
        // a toggle not laid out: no half
        r.Released(0, 0, pressed: true);
        Assert.Null(r.Take());
    }

    [Fact]
    public void A_has_none_line_asks_has_it_so_no_writes_yes_to_its_mark()
    {
        // Ramps is the "has none" mark NoRamps: the toggle asks "has it?", so its No side writes Yes ("has none") and its
        // Yes side writes No, by the line's own choices (never read by position)
        var model = Model();
        var item = BuildingChecklist.Items(Screen(model)).Single(i => i.Mark == Marks.NoRamps);
        Assert.True(YesNoToggle.Fits(item.Choices));
        Assert.Equal("Yes", YesNoToggle.Value(item.Choices, yes: false));
        Assert.Equal("No", YesNoToggle.Value(item.Choices, yes: true));
        var draft = new SetupDraft();
        Apply(draft, item.Mark, YesNoToggle.Click(item.Choices, null, ChooseMenu.Held(item.Field), rightHalf: false));   // "No ramps"
        var write = Assert.Single(draft.Writes(Screen(model, draft).Fields).Writes);
        Assert.Equal(Marks.NoRamps, write.Mark);
        Assert.Equal(new MarkValue(true, 1), write.Value);
        Assert.Equal(ToggleFace.No, YesNoToggle.Face(item.Choices, draft.Chosen(item.Mark), ChooseMenu.Held(item.Field)));
    }

    [Fact]
    public void Words_revit_holds_that_are_neither_side_show_blank_never_yes_or_no()
    {
        // a list that is not one Yes and one No takes the menu, never the toggle
        Assert.False(YesNoToggle.Fits([new("Survey", "Yes"), new("Tax map", "No"), new("x", "Maybe")]));
        IReadOnlyList<FieldChoice> yesNo = [new("Yes", "Yes"), new("No", "No")];
        Assert.Equal(ToggleFace.Blank, YesNoToggle.Face(yesNo, null, "maybe"));
        Assert.Throws<ArgumentException>(() => YesNoToggle.Value([new("A", "A"), new("B", "B")], true));
    }

    [Fact]
    public void The_menu_says_choose_until_answered_and_lists_every_choice()
    {
        var f = Field(Model(), Marks.ConstructionType);
        Assert.Equal(ChooseMenu.Blank, ChooseMenu.Words(f.Choices, null, ChooseMenu.Held(f)));
        var first = f.Choices[0];
        Assert.Equal(new ToggleTap(YesNoTap.Choose, first.Value), ChooseMenu.Pick(null, null, first.Value));
        Assert.Equal(first.Label, ChooseMenu.Words(f.Choices, first.Value, null));
        Assert.Equal(ToggleTap.Keep, ChooseMenu.Pick(first.Value, null, first.Value));
        // picking what is saved forgets the unsaved choice
        Assert.Equal(new ToggleTap(YesNoTap.Forget, null), ChooseMenu.Pick(f.Choices[1].Value, first.Value, first.Value));
        Assert.Equal(ToggleTap.Keep, ChooseMenu.Pick(null, first.Value, first.Value));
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
        Apply(pane, corner.Mark, YesNoToggle.Click(corner.Choices, null, ChooseMenu.Held(corner), rightHalf: false));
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
