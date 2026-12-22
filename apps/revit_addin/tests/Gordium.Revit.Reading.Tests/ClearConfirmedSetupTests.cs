using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>GOD-74: Setup says a window or door type's clear opening is confirmed only as the check reads it, by its stamp
/// holding for the type's values now (ClearStamp.Why), never by any stamp at all. Before, a stamp for another size, a
/// copied type or a test stamp read "confirmed" in Setup while the check said the clear opening needs review.</summary>
public sealed class ClearConfirmedSetupTests
{
    private static MarkedElement Window(Func<string, string?>? stampFor = null, string type = "tw", double width = 3, string clearWidth = "2.9")
    {
        var values = new ClearValues("tw", 3, 5, "Casement", 2.9, 4.5, 2.0, "the maker's catalogue");
        var stamp = stampFor is null ? ClearStamp.Make(values, "An Architect", "2026-12-21") : stampFor(ClearStamp.Make(values, "An Architect", "2026-12-21"));
        var marks = new Dictionary<Guid, MarkValue>
        {
            [Marks.Operation.Guid] = new(true, Text: "Casement"), [Marks.ClearWidth.Guid] = new(true, Number: double.Parse(clearWidth, System.Globalization.CultureInfo.InvariantCulture)),
            [Marks.ClearHeight.Guid] = new(true, Number: 4.5), [Marks.ClearOffset.Guid] = new(true, Number: 2.0),
            [Marks.ClearSource.Guid] = new(true, Text: "the maker's catalogue"),
        };
        if (stamp is not null)
            marks[Marks.ClearConfirmed.Guid] = new(true, Text: stamp);
        return new MarkedElement
        {
            UniqueId = "w1", BuiltInCategory = Marks.Windows, Name = "36 x 60", Family = "Casement", TypeUniqueId = type,
            TypeWidth = width, TypeHeight = 5, Type = marks,
        };
    }

    [Fact]
    public void A_stamp_that_holds_for_the_type_now_is_confirmed()
    {
        Assert.True(SetupFacts.ClearConfirmedNow(Window()));
    }

    [Theory]
    [InlineData("no stamp")]
    [InlineData("a copied type")]
    [InlineData("a resized type")]
    [InlineData("a clear width typed over")]
    [InlineData("a stamp typed over")]
    public void Any_other_stamp_is_not_confirmed_as_the_check_reads_it(string how)
    {
        var e = how switch
        {
            "no stamp" => Window(_ => null),
            "a copied type" => Window(type: "tw-copy"),
            "a resized type" => Window(width: 3.5),
            "a clear width typed over" => Window(clearWidth: "2.5"),
            _ => Window(_ => "confirmed by hand"),
        };
        Assert.False(SetupFacts.ClearConfirmedNow(e));
    }

    [Fact]
    public void Setups_clear_opening_line_counts_only_types_the_check_takes_as_confirmed()
    {
        // the issue's case: a type whose stamp was made for another (copied) type read "confirmed" in Setup
        RevitModel Model(MarkedElement w) => new() { Document = "x.rvt", Marked = [w], ProjectMarks = TestPlaces.Placed(null), ProjectAddress = TestPlaces.IthacaAddress };
        int? Set(MarkedElement w) => SetupScreen.Build(Model(w), [], null).Lines.SingleOrDefault(l => l.Key == "clear_opening")?.Set;
        Assert.Equal(1, Set(Window()));
        Assert.Equal(0, Set(Window(type: "tw-copy")));
        // and the line says why that type's stamp no longer holds (review round 1)
        var notes = SetupScreen.Build(Model(Window(type: "tw-copy")), [], null).Lines.Single(l => l.Key == "clear_opening").Notes;
        Assert.Contains(notes, n => n.Contains("another type", StringComparison.Ordinal));
        // a stamp that holds gets no reason, only its source (GOD-74's agreed fix: each confirmed type shows its source)
        Assert.Equal(["Casement: 36 x 60: confirmed, Clear source “the maker's catalogue”"],
                     SetupScreen.Build(Model(Window()), [], null).Lines.Single(l => l.Key == "clear_opening").Notes);
    }

    // GOD-74's own case: the trial's Record houses stamp each door type in its own scene, the stamp valid for the type's
    // values, its Clear source saying the size is made up (recordings.py's door "clear" source; HouseDraw's stamp)
    private const string MadeUp = "the maker's clear opening (made up: the less favourable of house.yaml's drawn and stated clear opening, as the measuring code works it out)";

    private static MarkedElement Door(string by)
    {
        var values = new ClearValues("td", 3, 6.75, "Side-hinged", 2.667, 6.5, null, MadeUp, Door: true);
        return new MarkedElement
        {
            UniqueId = "d1", BuiltInCategory = Marks.Doors, Name = "36 x 81", Family = "Single-Flush", TypeUniqueId = "td",
            TypeWidth = 3, TypeHeight = 6.75,
            Type = new Dictionary<Guid, MarkValue>
            {
                [Marks.Operation.Guid] = new(true, Text: "Side-hinged"), [Marks.ClearWidth.Guid] = new(true, Number: 2.667),
                [Marks.ClearHeight.Guid] = new(true, Number: 6.5), [Marks.ClearSource.Guid] = new(true, Text: MadeUp),
                [Marks.ClearConfirmed.Guid] = new(true, Text: ClearStamp.Make(values, by, "2026-12-21")),
            },
        };
    }

    private static RevitModel Model(MarkedElement e) =>
        new() { Document = "x.rvt", Marked = [e], ProjectMarks = TestPlaces.Placed(null), ProjectAddress = TestPlaces.IthacaAddress };

    [Fact]
    public void A_Record_houses_test_stamp_is_never_confirmed_though_the_check_would_take_it()
    {
        var door = Door(ClearStamp.TestBy);
        // the stamp itself holds for the type's values (the checker's own test): only its author makes it a test stamp
        Assert.Null(ClearStamp.Why(Marks.Text(door.Type[Marks.ClearConfirmed.Guid]),
                                   new ClearValues("td", 3, 6.75, "Side-hinged", 2.667, 6.5, null, MadeUp, Door: true), new Dictionary<string, double>()));
        Assert.True(ClearStamp.IsTest(Marks.Text(door.Type[Marks.ClearConfirmed.Guid])));
        Assert.False(SetupFacts.ClearConfirmedNow(door));
        var line = SetupScreen.Build(Model(door), [], null).Lines.Single(l => l.Key == "clear_opening");
        Assert.Equal(0, line.Set);
        Assert.Equal(["Single-Flush: 36 x 81 (1)"], line.UnsetNames);
        // named a test stamp, with the made-up source it carries
        var note = Assert.Single(line.Notes);
        Assert.StartsWith("Single-Flush: 36 x 81: test stamp", note, StringComparison.Ordinal);
        Assert.Contains($"Clear source “{MadeUp}”", note, StringComparison.Ordinal);
    }

    [Fact]
    public void The_same_door_stamped_by_an_architect_is_confirmed_and_shows_its_source()
    {
        // the author alone decides a test stamp: the same values confirmed by an architect count, their source shown
        var line = SetupScreen.Build(Model(Door("An Architect")), [], null).Lines.Single(l => l.Key == "clear_opening");
        Assert.Equal(1, line.Set);
        Assert.Equal([$"Single-Flush: 36 x 81: confirmed, Clear source “{MadeUp}”"], line.Notes);
    }

    [Theory]
    [InlineData("architect", "Confirmed")]
    [InlineData("test", "Test stamp")]
    [InlineData("copied", "Not confirmed now")]
    public void The_lines_saved_tag_says_Confirmed_only_where_the_stamp_holds(string how, string words)
    {
        var e = how switch
        {
            "architect" => Door("An Architect"),
            "test" => Door(ClearStamp.TestBy),
            _ => Door("An Architect") with { TypeUniqueId = "td-copy" },
        };
        var line = SetupScreen.Build(Model(e), [], null).Lines.Single(l => l.Key == "clear_opening");
        Assert.Equal([(words, 1)], line.Saved);
    }

    [Fact]
    public void Only_the_Record_houses_author_is_a_test_stamp()
    {
        Assert.Equal("Gordium add-in, Record houses (the trial's drawing of a hand-worked house)", ClearStamp.TestBy);
        Assert.False(ClearStamp.IsTest(null));
        Assert.False(ClearStamp.IsTest("not json"));
        Assert.False(ClearStamp.IsTest(ClearStamp.Make(new ClearValues("t", 3, 5, "Casement", 2, 4, 2, "s"), "Record houses", "2026-12-21")));
    }
}
