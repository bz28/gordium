using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Placing Gordium's spot-grade markers from the Ground row (SpotGrades.cs, GOD-218): the button places only
/// the set Ground from names, the row says the markers of that set and the other set's apart, the two sets are drawn
/// apart, and a click lands only on the ground.</summary>
public sealed class SpotGradesTests
{
    [Theory]
    [InlineData("Spot grades", SpotKind.Plain)]
    [InlineData("spot grades", SpotKind.Plain)]                     // in any case, as ProjectFacts.Read reads it
    [InlineData("Finished spot grades", SpotKind.Finished)]
    [InlineData(" FINISHED SPOT GRADES ", SpotKind.Finished)]
    public void The_button_places_the_set_ground_from_names(string word, SpotKind kind) =>
        Assert.Equal(kind, SpotGrades.KindFor(word));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Toposolid")]
    [InlineData("Finished")]
    public void With_no_set_named_nothing_is_placed_and_the_choice_is_asked(string? word) =>
        Assert.Null(SpotGrades.KindFor(word));

    [Fact]
    public void Each_ground_word_names_its_own_set_the_one_the_check_reads()
    {
        // the words and grade_from are the add-in's own (Marks.GroundWords): spot is the plain set, finished_spots the
        // finished one; a word added there without a set here would be asked, never placed as the wrong set
        foreach (var (word, from) in Marks.GroundWords)
            Assert.Equal(from == "finished_spots" ? SpotKind.Finished : SpotKind.Plain, SpotGrades.KindFor(word));
        Assert.Equal(2, Marks.GroundWords.Count);
    }

    [Fact]
    public void The_row_says_the_set_read_and_the_other_sets_markers_apart()
    {
        Assert.Equal("Place spot grades", SpotGrades.Button(SpotKind.Plain, SpotCounts.None));
        Assert.Equal("Place finished spot grades", SpotGrades.Button(SpotKind.Finished, new SpotCounts(4, 0)));
        Assert.Equal("Place more", SpotGrades.Button(SpotKind.Finished, new SpotCounts(0, 3)));
        Assert.StartsWith("None placed yet: height and stories need review", SpotGrades.State(SpotKind.Finished, SpotCounts.None));
        Assert.Equal("4 placed", SpotGrades.State(SpotKind.Plain, new SpotCounts(4, 0)));
        // the plain markers placed under Finished spot grades are said, and said not read (never mixed: SiteReader.Grade)
        Assert.Equal("None placed yet: height and stories need review until there is one at each wall. 4 spot grades also placed, not read with Finished spot grades",
                     SpotGrades.State(SpotKind.Finished, new SpotCounts(4, 0)));
        Assert.Equal("3 placed. 1 finished spot grade also placed, not read with Spot grades", SpotGrades.State(SpotKind.Plain, new SpotCounts(3, 1)));
    }

    [Fact]
    public void One_placing_session_is_one_undo_step_named_for_what_it_placed()
    {
        Assert.Equal("Gordium: place 4 finished spot grades", SpotGrades.UndoName(SpotKind.Finished, 4));
        Assert.Equal("Gordium: place 1 spot grade", SpotGrades.UndoName(SpotKind.Plain, 1));
        Assert.Equal("Placed 2 spot grades. One Undo in Revit removes them.", SpotGrades.Done(SpotKind.Plain, 2));
        Assert.Equal("No spot grade placed.", SpotGrades.Done(SpotKind.Finished, 0));
    }

    [Fact]
    public void The_two_sets_are_drawn_apart_with_lines_only_round_their_point()
    {
        var plain = SpotGrades.Shape(SpotKind.Plain);
        var finished = SpotGrades.Shape(SpotKind.Finished);
        Assert.Equal(2, plain.Count);                                   // a cross
        Assert.Equal(6, finished.Count);                                // a cross in a diamond
        Assert.All(plain, l => Assert.Contains(l, finished));
        // every line within its arm of the point, none of no length (Revit refuses a line shorter than its tolerance)
        Assert.All(finished, l =>
        {
            Assert.True(Math.Max(Math.Max(Math.Abs(l.A.X), Math.Abs(l.A.Y)), Math.Max(Math.Abs(l.B.X), Math.Abs(l.B.Y))) <= SpotGrades.Arm);
            Assert.True(Math.Abs(l.A.X - l.B.X) + Math.Abs(l.A.Y - l.B.Y) > 0.1);
        });
        Assert.NotEqual(SpotGrades.MarkerName(SpotKind.Plain), SpotGrades.MarkerName(SpotKind.Finished));
    }

    [Fact]
    public void A_click_lands_only_on_the_ground()
    {
        Assert.Equal(["OST_Floors", "OST_Topography", "OST_Toposolid"], SpotGrades.Ground.Order(StringComparer.Ordinal));
        Assert.DoesNotContain("OST_Walls", SpotGrades.Ground);
        Assert.DoesNotContain("OST_Roofs", SpotGrades.Ground);
        Assert.DoesNotContain(Marks.GenericModels, SpotGrades.Ground);   // never on another marker or a generic model
    }
}
