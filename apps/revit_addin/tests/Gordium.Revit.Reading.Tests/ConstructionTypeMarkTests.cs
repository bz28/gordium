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
    public void Its_words_are_the_twelve_types_in_the_books_order()
    {
        Assert.Equal(Book, ConstructionTypeWords.Table.Words);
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
        Assert.Contains(held.Missing, w => w.StartsWith(m.Name, StringComparison.Ordinal) && w.Contains("IV-HT", StringComparison.Ordinal));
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
        // review round 1: a choice of the twelve types, never a free text box (a word not listed is said to correct)
        Assert.Equal(Book, field.Choices.Select(c => c.Value));
        Assert.NotEqual(FieldKind.Text, field.Kind);
        // shown even where the last check said no row reads it yet (no rule reads it before B3)
        Assert.True(SetupFacts.Shown(m, new HashSet<string>(), required: false, held: null, chosen: null));
        var card = new CauseCard("field:building.construction_type", CauseKind.Mark, "Set", [], ["r"], null, "review") { Fields = ["building.construction_type"] };
        Assert.Equal([m], CauseCards.MarksOf(card));
        foreach (var each in new[] { "602.1", "Blank: optional", "never works it out from the model", "Table 601" })
            Assert.Contains(each, m.Description, StringComparison.Ordinal);
    }
}
