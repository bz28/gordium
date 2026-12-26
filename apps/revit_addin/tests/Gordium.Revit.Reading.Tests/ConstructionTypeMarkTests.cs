using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The type of construction (docs/decisions/2026-12-15_ny_building_chapters_5_6.md, B2): a word on Project
/// Information (<c>Gordium: Construction type</c>), one of BCNYS 602's types as the book writes them, sent as
/// <c>building.construction_type</c> only when set. Optional: blank sends nothing (never a type), it is never required,
/// and the Setup form always shows it under "Building code".</summary>
public sealed class ConstructionTypeMarkTests
{
    private static RevitModel Model(Dictionary<Guid, MarkValue> marks) => new() { Document = "b.rvt", ProjectMarks = marks };

    private static readonly string[] Book = ["IA", "IB", "IIA", "IIB", "IIIA", "IIIB", "IV-A", "IV-B", "IV-C", "IV-HT", "VA", "VB"];

    public static TheoryData<string> Types => [.. Book];

    [Theory]
    [MemberData(nameof(Types))]
    public void Each_type_is_sent_as_the_book_writes_it(string type)
    {
        var m = Marks.ConstructionType;
        Assert.Equal("{\"construction_type\":\"" + type + "\"}",
                     BuildingFacts.Read(Model(new() { [m.Guid] = new(true, Text: type) })).Building!.ToJsonString());
        Assert.Contains(type, ConstructionTypeWords.Table.Words);
    }

    [Fact]
    public void A_type_typed_in_another_case_is_the_same_type_in_the_check_and_the_form()
    {
        // review round 2: the add-in reads any capitalisation ("vb" is VB), and the form shows it as that choice
        var m = Marks.ConstructionType;
        var model = Model(new() { [m.Guid] = new(true, Text: " iv-ht ") });
        Assert.Equal("{\"construction_type\":\"IV-HT\"}", BuildingFacts.Read(model).Building!.ToJsonString());
        var field = SetupScreen.Build(model, [], null, null).Fields.Single(f => f.Mark == m);
        Assert.Null(field.Problem);
        Assert.Equal("IV-HT", field.CurrentChoice!.Value);
    }

    [Fact]
    public void Its_words_are_the_twelve_types_in_the_books_order_then_more_than_one()
    {
        Assert.Equal([.. Book, ConstructionTypeWords.MoreThanOne], ConstructionTypeWords.Table.Words);
    }

    [Fact]
    public void More_than_one_type_is_sent_as_mixed_never_as_a_type()
    {
        // #493's live-eval to-do: a building of two types (fire walls, 503.1) is an answer of its own, so every rule
        // reading the type is a person's check (Chapters 5 and 6's B3)
        var m = Marks.ConstructionType;
        Assert.Equal("{\"construction_type\":\"mixed\"}",
                     BuildingFacts.Read(Model(new() { [m.Guid] = new(true, Text: "More than one type") })).Building!.ToJsonString());
        Assert.Contains(ConstructionTypeWords.MoreThanOne, m.Description, StringComparison.Ordinal);
    }

    [Fact]
    public void Blank_sends_nothing_and_a_word_not_listed_is_asked_again()
    {
        var m = Marks.ConstructionType;
        Assert.Contains(m, Marks.All);
        Assert.Equal((MarkValueKind.Text, MarkBinding.Instance, "building.construction_type"), (m.Kind, m.Binding, m.Feeds));
        Assert.Equal([Marks.ProjectInformation], m.Categories);
        foreach (var blank in new MarkValue?[] { null, new(false) })
        {
            var marks = new Dictionary<Guid, MarkValue>();
            if (blank is { } b)
                marks[m.Guid] = b;
            var read = BuildingFacts.Read(Model(marks));
            Assert.Null(read.Building);                                       // blank: not stated, never a type
            Assert.Empty(read.NotRead);
        }
        var held = BuildingFacts.Read(Model(new() { [m.Guid] = new(true, Text: "Type 5B") }));
        Assert.Equal([m], held.NotRead);                                      // never read as the type nearest it
        Assert.Equal("{\"construction_type\":\"Type 5B\"}", held.Building!.ToJsonString());
        Assert.Contains(held.Missing, w => w.StartsWith(m.Quoted, StringComparison.Ordinal) && w.Contains("IV-HT", StringComparison.Ordinal));
    }

    [Fact]
    public void Setup_always_shows_it_under_building_code_and_never_requires_it()
    {
        var m = Marks.ConstructionType;
        Assert.DoesNotContain(m, SetupFacts.Required);
        // review round 1: always shown, but never one of the facts that open every other fact or are asked first
        Assert.DoesNotContain(m, SetupFacts.AlwaysAsked);
        Assert.Contains(m, SetupFacts.AlwaysShown);
        var field = SetupScreen.Build(Model([]), [], null, null).Fields.Single(f => f.Mark == m);
        Assert.Equal((SetupFacts.CodeGroup, false), (field.Group, field.Required));
        // review round 1: a choice of the twelve types, never a free text box (a word not listed is said to correct);
        // then not stated (live eval of #493: optional, so blank is a correction too)
        Assert.Equal([.. Book, ConstructionTypeWords.MoreThanOne, SetupFacts.LeaveBlank], field.Choices.Select(c => c.Value));
        Assert.NotEqual(FieldKind.Text, field.Kind);
        // shown even where the last check said no row reads it yet (no rule reads it before B3)
        Assert.True(SetupFacts.Shown(m, new HashSet<string>(), required: false, held: null, chosen: null));
        var card = new CauseCard("field:building.construction_type", CauseKind.Mark, "Set", [], ["r"], null, "review") { Fields = ["building.construction_type"] };
        Assert.Equal([m], CauseCards.MarksOf(card));
        foreach (var each in new[] { "602.1", "Blank: optional", "never works it out from the model", "Table 601" })
            Assert.Contains(each, m.Description, StringComparison.Ordinal);
        // live eval of #493 (L2): the description says what reads it today (Tables 504.4 and 506.2, B3), never more
        Assert.Contains("Tables 504.4 (the stories above grade plane allowed) and 506.2", m.Description, StringComparison.Ordinal);
        Assert.DoesNotContain("It decides the allowable", m.Description, StringComparison.Ordinal);
        Assert.Contains("more than one type", m.Description, StringComparison.Ordinal);
    }

    /// <summary>Live eval of #493 (L1): "Type 5B" typed in Project Information holds the check, and the correction offers
    /// the twelve types and not stated: chosen, Save clears the mark (its rules need review), never a type guessed.</summary>
    [Fact]
    public void A_word_not_listed_holds_the_check_and_can_be_corrected_to_not_stated()
    {
        var m = Marks.ConstructionType;
        var model = new RevitModel { Document = "b.rvt", Marked = [], ProjectMarks = new Dictionary<Guid, MarkValue> { [m.Guid] = new(true, Text: "Type 5B") } };
        var field = SetupScreen.Build(model, [], null, null).Fields.Single(f => f.Mark == m);
        Assert.Equal("“Type 5B” isn't a construction type the code lists (IA to VB). Choose one, More than one type, or leave it not stated.", field.Problem);
        Assert.Contains(m.Name, SetupGate.Needed(model, [field], []));             // held until the architect chooses
        Assert.Null(field.CurrentChoice);                                          // never shown as a type
        Assert.Equal(SetupFacts.LeaveBlankWords, field.Choices[^1].Label);
        var draft = new SetupDraft();
        draft.Choose(m, SetupFacts.LeaveBlank);
        Assert.True(draft.Changes(field));
        var (writes, problems) = draft.Writes([field]);
        Assert.Empty(problems);
        var write = Assert.Single(writes);
        Assert.Equal((m, ""), (write.Mark, write.Value.Text));                     // cleared, never a type
        Assert.Null(Marks.Text(write.Value));
        Assert.True(SetupSteps.Done(field, draft));
        // typed in Revit, the choice's own value is a word to correct like any other, never read as blank or a type
        Assert.False(SetupFacts.Reads(m, SetupFacts.LeaveBlank, field.Choices));
        // blank over blank is no change
        var blank = SetupScreen.Build(Model([]), [], null, null).Fields.Single(f => f.Mark == m);
        var again = new SetupDraft();
        again.Choose(m, SetupFacts.LeaveBlank);
        Assert.False(again.Changes(blank));
    }

    /// <summary>Review round 1 of #493's eval fixes: "(leave blank)" typed in Project Information is a word to correct,
    /// said as any other type not listed, never "typed in another case".</summary>
    [Fact]
    public void The_not_stated_choices_own_value_typed_in_revit_is_a_word_to_correct()
    {
        var m = Marks.ConstructionType;
        foreach (var typed in new[] { SetupFacts.LeaveBlank, SetupFacts.LeaveBlank.ToUpperInvariant() })
        {
            var model = Model(new() { [m.Guid] = new(true, Text: typed) });
            var field = SetupScreen.Build(model, [], null, null).Fields.Single(f => f.Mark == m);
            Assert.Equal($"“{typed}” isn't a construction type the code lists (IA to VB). Choose one, More than one type, or leave it not stated.", field.Problem);
        }
    }

    /// <summary>Review round 2 of #493's eval fixes: a mark holding "(leave blank)" shows no choice selected beside its
    /// problem (never the not-stated choice, which chosen again would change nothing); chosen, it is selected and a
    /// change. Both lists, the Setup form's and the pane's, take the selection from SetupField.SelectedIndex.</summary>
    [Fact]
    public void A_mark_holding_the_not_stated_value_shows_nothing_selected_until_chosen()
    {
        var m = Marks.ConstructionType;
        var model = Model(new() { [m.Guid] = new(true, Text: SetupFacts.LeaveBlank) });
        var field = SetupScreen.Build(model, [], null, null).Fields.Single(f => f.Mark == m);
        Assert.NotNull(field.Problem);
        Assert.Equal(-1, field.SelectedIndex(null));
        // the pane's menu (GOD-29) the same: nothing shown held, so picking the not-stated choice is a choice Save writes
        Assert.Null(ChooseMenu.Held(field));
        Assert.Equal(ChooseMenu.Blank, ChooseMenu.Words(field.Choices, null, ChooseMenu.Held(field)));
        Assert.Equal(new AnswerTap(YesNoTap.Choose, SetupFacts.LeaveBlank), ChooseMenu.Pick(null, ChooseMenu.Held(field), SetupFacts.LeaveBlank));
        var draft = new SetupDraft();
        draft.Choose(m, SetupFacts.LeaveBlank);
        Assert.Equal(field.Choices.Count - 1, field.SelectedIndex(draft.Chosen(m)));
        Assert.True(draft.Changes(field));
        // a type the check reads still shows selected, in any case
        var held = SetupScreen.Build(Model(new() { [m.Guid] = new(true, Text: "vb") }), [], null, null).Fields.Single(f => f.Mark == m);
        Assert.Equal(Book.ToList().IndexOf("VB"), held.SelectedIndex(null));
        // the menu shows it as the choice the check reads (never the raw "vb"), and choosing "(leave blank)" over
        // it is a change
        Assert.Equal("VB", ChooseMenu.Held(held));
        Assert.Equal(YesNoTap.Choose, ChooseMenu.Pick(null, ChooseMenu.Held(held), SetupFacts.LeaveBlank).Tap);
        // both views select through it, never by the raw text
        var addin = Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin");
        foreach (var view in new[] { "SetupView.cs", "ResultsList.cs" })
        {
            var code = view == "SetupView.cs" ? Env.SetupUi : File.ReadAllText(Path.Combine(addin, view));
            // the pane's question cards answer through the menu (GOD-29), which reads what is held the same way
            Assert.Contains(view == "SetupView.cs" ? "f.SelectedIndex(" : "ChooseMenu.Held(f)", code, StringComparison.Ordinal);
            Assert.DoesNotContain("FindIndex(c => c.Value == shown)", code, StringComparison.Ordinal);
        }
    }

    /// <summary>Review round 1 of #493's eval fixes: the not-stated shortcut is only for a list that offers it: a blank
    /// number box given the same text is a change, and Save refuses it.</summary>
    [Fact]
    public void Not_stated_given_to_a_number_box_is_a_change_save_refuses()
    {
        var m = Marks.StoriesAboveGradePlane;
        var model = new RevitModel { Document = "b.rvt", Marked = [], ProjectMarks = new Dictionary<Guid, MarkValue>() };
        var draft = new SetupDraft();
        draft.Choose(m, SetupFacts.LeaveBlank);
        var box = SetupScreen.Build(model, [], null, draft).Fields.Single(f => f.Mark == m);
        Assert.Equal(FieldKind.Number, box.Kind);
        Assert.True(draft.Changes(box));
        var (writes, problems) = draft.Writes([box]);
        Assert.Empty(writes);
        Assert.Contains("isn't a whole number", Assert.Single(problems), StringComparison.Ordinal);
    }

    /// <summary>Live eval of #493 (L8): the list is tall enough for every choice, the twelve types and not stated.</summary>
    [Fact]
    public void Its_list_shows_every_choice()
    {
        var field = SetupScreen.Build(Model([]), [], null, null).Fields.Single(f => f.Mark == Marks.ConstructionType);
        Assert.Equal(14, field.Choices.Count);
        Assert.True(SetupFacts.DropDownHeight(field.Choices.Count) >= 14 * 26);
        Assert.Equal(280, SetupFacts.DropDownHeight(3));                          // a short list as before
    }
}
