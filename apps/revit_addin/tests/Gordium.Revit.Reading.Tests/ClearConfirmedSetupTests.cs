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
        var held = SetupScreen.Build(Model(Window()), [], null).Lines.Single(l => l.Key == "clear_opening");
        Assert.Empty(held.Notes);
        // on the page, never in the card's tooltip (Notes): one line a type (review round 2)
        Assert.Equal(["Casement: 36 x 60: confirmed by An Architect on 2026-12-21, Clear source “the maker's catalogue”"], held.Sources);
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
    public void A_Record_houses_test_stamp_is_never_confirmed_and_never_taken_by_the_check()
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
        // the check refuses a test stamp's size (InteriorReader.TestStamped; GOD-74 live re-check): the page says so, and
        // never that the check takes it
        Assert.Contains("the check takes no size from it, so this type's size rules need review", note, StringComparison.Ordinal);
        Assert.DoesNotContain("take", line.IfBlank.Replace("takes no clear opening", "", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Equal(SetupFacts.TestStampTag, Assert.Single(line.UnsetTags));
    }

    [Theory]
    [InlineData("resized")]
    [InlineData("copied")]
    public void A_test_stamp_that_no_longer_holds_never_says_the_check_takes_its_size(string how)
    {
        // the checker drops a stamp that no longer holds, test stamp or not (review round 2)
        var door = how == "resized" ? Door(ClearStamp.TestBy) with { TypeWidth = 3.5 } : Door(ClearStamp.TestBy) with { TypeUniqueId = "td-copy" };
        var line = SetupScreen.Build(Model(door), [], null).Lines.Single(l => l.Key == "clear_opening");
        Assert.Equal(0, line.Set);
        var note = Assert.Single(line.Notes);
        Assert.Contains("test stamp", note, StringComparison.Ordinal);
        Assert.Contains(how == "resized" ? "changed since it was set" : "made on another type", note, StringComparison.Ordinal);
        Assert.DoesNotContain("again", note, StringComparison.Ordinal);                     // no architect confirmed it (round 4)
        Assert.DoesNotContain("was confirmed", note, StringComparison.Ordinal);
        Assert.DoesNotContain("takes this size", note, StringComparison.Ordinal);
        Assert.DoesNotContain("Except", line.IfBlank, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("eval assumption (Gordium standing in for a careful architect)")]
    [InlineData("eval")]
    [InlineData("Eval: the twelve-unit sample")]
    public void An_eval_stamp_is_to_confirm_never_confirmed_and_its_note_says_who_wrote_it(string eval)
    {
        // MarksRequest writes the request's own "by" (tools/evals/make_twelve_unit_building.py): set on an assumption the
        // list names, To confirm, never Done (docs/revit/ui_design_pass.md, "The marking checklist"; GOD-74 live re-check)
        var door = Door(eval);
        Assert.True(ClearStamp.IsAssumption(Marks.Text(door.Type[Marks.ClearConfirmed.Guid])));
        Assert.False(SetupFacts.ClearConfirmedNow(door));
        var line = SetupScreen.Build(Model(door), [], null).Lines.Single(l => l.Key == "clear_opening");
        Assert.Equal(0, line.Set);
        Assert.Empty(line.Sources);
        var note = Assert.Single(line.Notes);
        Assert.StartsWith($"Single-Flush: 36 x 81: to confirm: set by {eval} on 2026-12-21, not confirmed by an architect", note, StringComparison.Ordinal);
        Assert.Contains("the check takes this size", note, StringComparison.Ordinal);
        // the check takes it, so the blank's words never say none is taken without the exception (review round 1)
        Assert.Contains("Except one set on an assumption (To confirm): the check takes its size", line.IfBlank, StringComparison.Ordinal);
        Assert.Equal(SetupFacts.ToConfirmTag, Assert.Single(line.UnsetTags));
    }

    [Theory]
    [InlineData("An Architect")]
    [InlineData("Evan Smith")]
    [InlineData("Evaluation team, Smith Architects")]
    [InlineData("J. Smith (no assumptions)")]
    public void An_architects_stamp_is_never_taken_for_an_eval_assumption(string by)
    {
        // "eval" as its own word only: an architect named Evan, or a firm's evaluation team, confirms
        Assert.False(ClearStamp.IsAssumption(Marks.Text(Door(by).Type[Marks.ClearConfirmed.Guid])));
        Assert.True(SetupFacts.ClearConfirmedNow(Door(by)));
    }

    [Theory]
    [InlineData("test", SetupFacts.TestStampTag)]
    [InlineData("eval", SetupFacts.ToConfirmTag)]
    [InlineData("eval resized", SetupFacts.NotConfirmedTag)]
    [InlineData("copied", SetupFacts.NotConfirmedTag)]
    public void Each_unconfirmed_types_tag_stands_beside_its_name_on_the_page(string how, string tag)
    {
        // the tags stood only on a done line, which a type holding any of them never is (GOD-74 live re-check)
        var door = how switch
        {
            "test" => Door(ClearStamp.TestBy),
            "eval" => Door("eval assumption (x)"),
            "eval resized" => Door("eval assumption (x)") with { TypeWidth = 3.5 },
            _ => Door("An Architect") with { TypeUniqueId = "td-copy" },
        };
        var line = SetupScreen.Build(Model(door), [], null).Lines.Single(l => l.Key == "clear_opening");
        Assert.False(line.Done);
        Assert.Single(line.UnsetNames);
        Assert.Equal(tag, Assert.Single(line.UnsetTags));
        // a type with no stamp has no tag: it is simply not set
        var bare = Door("An Architect") with { Type = door.Type.Where(kv => kv.Key != Marks.ClearConfirmed.Guid).ToDictionary() };
        Assert.Equal([null], SetupScreen.Build(Model(bare), [], null).Lines.Single(l => l.Key == "clear_opening").UnsetTags);
    }

    [Fact]
    public void Two_types_of_one_name_never_take_each_others_tag()
    {
        // review rounds 1 and 2: the tags were keyed by the line's name, so two types of one name and count shared one,
        // and a type with no stamp read "Test stamp"; now each row keeps its own, by position
        const string eval = "eval assumption (x)";
        var test = Door(ClearStamp.TestBy);
        var assumed = Door(eval) with { UniqueId = "d2", TypeUniqueId = "td2", Type = Restamp(Door(eval), "td2", eval) };
        var bare = Door("An Architect") with
        {
            UniqueId = "d3", TypeUniqueId = "td3", Type = Door("An Architect").Type.Where(kv => kv.Key != Marks.ClearConfirmed.Guid).ToDictionary(),
        };
        var line = SetupScreen.Build(Model(test) with { Marked = [test, assumed, bare] }, [], null).Lines.Single(l => l.Key == "clear_opening");
        Assert.Equal(["Single-Flush: 36 x 81 (1)", "Single-Flush: 36 x 81 (1)", "Single-Flush: 36 x 81 (1)"], line.UnsetNames);
        Assert.Equal(new string?[] { SetupFacts.TestStampTag, SetupFacts.ToConfirmTag, null }.Order(), line.UnsetTags.Order());
        // and each tag beside its own type's name (review round 3: distinct names, never sorted)
        var a = test with { Family = "A-Door" };
        var b = assumed with { Family = "B-Door" };
        var c = bare with { Family = "C-Door" };
        var distinct = SetupScreen.Build(Model(a) with { Marked = [c, b, a] }, [], null).Lines.Single(l => l.Key == "clear_opening");
        var pairs = distinct.UnsetNames.Zip(distinct.UnsetTags).ToDictionary(p => p.First, p => p.Second);
        Assert.Equal(SetupFacts.TestStampTag, pairs["A-Door: 36 x 81 (1)"]);
        Assert.Equal(SetupFacts.ToConfirmTag, pairs["B-Door: 36 x 81 (1)"]);
        Assert.Null(pairs["C-Door: 36 x 81 (1)"]);
    }

    [Theory]
    [InlineData("resized")]
    [InlineData("copied")]
    public void An_eval_stamp_no_longer_holding_is_never_said_to_confirm_nor_confirmed(string how)
    {
        // review round 2: its tag said "Not confirmed now" while its note began "to confirm", and "since … was confirmed"
        const string eval = "eval assumption (x)";
        var door = how == "resized" ? Door(eval) with { TypeWidth = 3.5 } : Door(eval) with { TypeUniqueId = "td-copy" };
        var line = SetupScreen.Build(Model(door), [], null).Lines.Single(l => l.Key == "clear_opening");
        Assert.Equal(SetupFacts.NotConfirmedTag, Assert.Single(line.UnsetTags));
        var note = Assert.Single(line.Notes);
        Assert.StartsWith($"Single-Flush: 36 x 81: set by {eval} on 2026-12-21 on an assumption, not by an architect", note, StringComparison.Ordinal);
        Assert.DoesNotContain("to confirm:", note, StringComparison.Ordinal);
        Assert.DoesNotContain("was confirmed", note, StringComparison.Ordinal);
        Assert.DoesNotContain("again", note, StringComparison.Ordinal);                 // never "confirm it again" (round 3)
    }

    [Fact]
    public void An_eval_stamp_against_a_makers_parameter_is_never_said_confirmed()
    {
        // review round 3: "set … on an assumption, not by an architect …; confirmed against the maker's parameter"
        const string eval = "eval assumption (x)";
        var values = new ClearValues("tw", 3, 5, "Casement", 2.9, 4.5, 2.0, "the maker's catalogue", MappedName: "Rough Width", MappedValue: 2.9);
        var w = Window() with
        {
            Type = new Dictionary<Guid, MarkValue>(Window().Type) { [Marks.ClearConfirmed.Guid] = new(true, Text: ClearStamp.Make(values, eval, "2026-12-21")) },
        };
        var line = SetupScreen.Build(Model(w), [], null).Lines.Single(l => l.Key == "clear_opening");
        Assert.Equal(SetupFacts.CheckDecidesTag, Assert.Single(line.UnsetTags));
        var note = Assert.Single(line.Notes);
        Assert.Contains("set against the maker's parameter Rough Width", note, StringComparison.Ordinal);
        Assert.DoesNotContain("confirmed against", note, StringComparison.Ordinal);
        Assert.DoesNotContain("to confirm:", note, StringComparison.Ordinal);
    }

    [Fact]
    public void The_page_draws_each_unset_types_tag()
    {
        Assert.Contains("named.Children.Add(TypeTag(said));", Env.SetupUi, StringComparison.Ordinal);
    }

    [Fact]
    public void A_stamp_against_a_makers_parameter_says_the_check_decides_on_the_line_too()
    {
        var values = new ClearValues("tw", 3, 5, "Casement", 2.9, 4.5, 2.0, "the maker's catalogue", MappedName: "Rough Width", MappedValue: 2.9);
        var w = new MarkedElement
        {
            UniqueId = "w1", BuiltInCategory = Marks.Windows, Name = "36 x 60", Family = "Casement", TypeUniqueId = "tw", TypeWidth = 3, TypeHeight = 5,
            Type = new Dictionary<Guid, MarkValue>
            {
                [Marks.Operation.Guid] = new(true, Text: "Casement"), [Marks.ClearWidth.Guid] = new(true, Number: 2.9),
                [Marks.ClearHeight.Guid] = new(true, Number: 4.5), [Marks.ClearOffset.Guid] = new(true, Number: 2.0),
                [Marks.ClearSource.Guid] = new(true, Text: "the maker's catalogue"),
                [Marks.ClearConfirmed.Guid] = new(true, Text: ClearStamp.Make(values, "An Architect", "2026-12-21")),
            },
        };
        var line = SetupScreen.Build(Model(w), [], null).Lines.Single(l => l.Key == "clear_opening");
        Assert.Equal(0, line.Set);
        Assert.EndsWith("A stamp against a maker's parameter: the check decides.", line.IfBlank, StringComparison.Ordinal);
        Assert.Equal([("The check decides", 1)], line.Saved);         // its tag as its note, never "Not confirmed now" (review round 4)
        Assert.DoesNotContain("test stamp", line.IfBlank, StringComparison.Ordinal);
    }

    [Fact]
    public void The_notes_list_the_stamps_that_dont_hold_first_then_the_confirmed_each_by_type_name()
    {
        var confirmedB = Door("An Architect") with { UniqueId = "d2", Family = "B-Door" };
        var confirmedA = Door("An Architect") with { UniqueId = "d3", Family = "A-Door", TypeUniqueId = "td" };
        // three types: a test-stamped Z-Door, and two architect-confirmed types named A and B
        var b = confirmedB with { TypeUniqueId = "tb", Type = Restamp(confirmedB, "tb") };
        var z = Door(ClearStamp.TestBy) with { UniqueId = "d1", Family = "Z-Door", TypeUniqueId = "tz", Type = Restamp(Door(ClearStamp.TestBy), "tz", ClearStamp.TestBy) };
        var model = Model(z) with { Marked = [z, b, confirmedA] };
        var built = SetupScreen.Build(model, [], null).Lines.Single(l => l.Key == "clear_opening");
        var notes = built.Notes.Concat(built.Sources).ToList();          // as the page lists them
        Assert.Equal(3, notes.Count);
        Assert.StartsWith("Z-Door: 36 x 81: test stamp", notes[0], StringComparison.Ordinal);
        Assert.StartsWith("A-Door: 36 x 81: confirmed", notes[1], StringComparison.Ordinal);
        Assert.StartsWith("B-Door: 36 x 81: confirmed", notes[2], StringComparison.Ordinal);
    }

    private static Dictionary<Guid, MarkValue> Restamp(MarkedElement e, string type, string by = "An Architect") =>
        new(e.Type)
        {
            [Marks.ClearConfirmed.Guid] = new(true, Text: ClearStamp.Make(new ClearValues(type, 3, 6.75, "Side-hinged", 2.667, 6.5, null, MadeUp, Door: true), by, "2026-12-21")),
        };

    [Fact]
    public void The_same_door_stamped_by_an_architect_is_confirmed_and_shows_its_source()
    {
        // the author alone decides a test stamp: the same values confirmed by an architect count, their source shown
        var line = SetupScreen.Build(Model(Door("An Architect")), [], null).Lines.Single(l => l.Key == "clear_opening");
        Assert.Equal(1, line.Set);
        Assert.Equal([$"Single-Flush: 36 x 81: confirmed by An Architect on 2026-12-21, Clear source “{MadeUp}”"], line.Sources);
        Assert.Equal("Not confirmed: the check takes no clear opening, so the opening's size rules need review.", line.IfBlank);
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
        // a stamp already in a recorded model stays a test stamp if the author's words after the prefix are ever edited
        Assert.True(ClearStamp.IsTest(ClearStamp.Make(new ClearValues("t", 3, 5, "Casement", 2, 4, 2, "s"), "Gordium add-in, Record houses (older words)", "2026-12-21")));
        Assert.StartsWith(ClearStamp.TestByPrefix, ClearStamp.TestBy, StringComparison.Ordinal);
    }
}
