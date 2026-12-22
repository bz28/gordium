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
        Assert.Empty(SetupScreen.Build(Model(Window()), [], null).Lines.Single(l => l.Key == "clear_opening").Notes);
    }
}
