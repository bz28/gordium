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
        Assert.Equal("4 placed", SpotGrades.State(SpotKind.Finished, new SpotCounts(0, 4)));
        // the plain markers placed under Finished spot grades are said, and said not read (never mixed: SiteReader.Grade)
        Assert.Equal("None placed yet: height and stories need review until there is one at each wall. 4 spot grades also placed, not read with Finished spot grades",
                     SpotGrades.State(SpotKind.Finished, new SpotCounts(4, 0)));
        Assert.Equal("3 placed" + SpotGrades.PlainNote + ". 1 finished spot grade also placed, not read with Spot grades",
                     SpotGrades.State(SpotKind.Plain, new SpotCounts(3, 1)));
    }

    /// <summary>Review round 1: plain spot grades are the ground as it is, so height and stories need review however
    /// many are placed (measure.ground_not_finished's spots_not_finished): the row never says a count settles it.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(12)]
    public void Plain_spot_grades_never_say_placing_them_settles_height(int n)
    {
        var said = SpotGrades.State(SpotKind.Plain, new SpotCounts(n, 0));
        Assert.Contains("height and stories need review", said, StringComparison.Ordinal);
        Assert.Contains("Finished spot grades", said, StringComparison.Ordinal);
        Assert.DoesNotContain("until there is one at each wall", said, StringComparison.Ordinal);
    }

    /// <summary>Review round 1: the picking card's link ends placing and keeps the markers placed, so it says Done,
    /// and the card says they stay; the street pick's still says Cancel (nothing is kept there).</summary>
    [Fact]
    public void The_picking_card_never_says_cancel_for_markers_it_keeps()
    {
        var card = SpotGrades.PickCard(SpotKind.Finished);
        Assert.Equal("Done", card.Stop);
        Assert.Contains("stay", card.Esc, StringComparison.Ordinal);
        Assert.Contains("Undo", card.Esc, StringComparison.Ordinal);
        Assert.Equal("Cancel", PaneWords.StreetPick.Stop);
        Assert.DoesNotContain("section", card.Words, StringComparison.Ordinal);
        Assert.DoesNotContain("patio or walk floor", SpotGrades.Prompt(SpotKind.Plain), StringComparison.Ordinal);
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

    private static Box3 Box(double x0, double y0, double x1, double y1, double z0 = 0, double z1 = 1) =>
        new(new Xyz(x0, y0, z0), new Xyz(x1, y1, z1));

    /// <summary>Review rounds 1 and 2 (could be a false pass): a click on a floor beside a wall put the ground at the
    /// floor's height, the building measured low: the Level 1 slab, a deck against the wall's face, even a patio. Only
    /// the ground itself is clicked. And a click on the ground under the building (up to 2 ft inside a wall, read as that
    /// wall's ground) is refused: the building's own floors (by SiteSlabs' rule) are the ones a click is tested under.</summary>
    [Fact]
    public void A_click_under_the_building_is_never_the_ground()
    {
        var house = new[] { Box(0, 0, 40, 0.7), Box(0, 0, 0.7, 30), Box(-2, -2, 42, 32, 9, 20) };   // two walls, a roof over them
        var floors = new[] { Box(0, 0, 40, 30), Box(43, 5, 53, 15), Box(40, 5, 42, 15, 3, 3.5) };  // Level 1; a patio past the eaves; a deck under them
        Assert.Equal([0], SpotGrades.FloorsOver(new Xyz(1.5, 10, 0), floors, house, 0.003));       // 1.5 ft inside the wall
        Assert.Equal([0], SpotGrades.FloorsOver(new Xyz(39.5, 10, 0), floors, house, 0.003));      // half a foot in from its east edge
        Assert.Empty(SpotGrades.FloorsOver(new Xyz(-1, 10, 0), floors, house, 0.003));              // 1 ft outside the wall
        Assert.Empty(SpotGrades.FloorsOver(new Xyz(45, 10, 0), floors, house, 0.003));              // under the patio: not the building's
        Assert.Equal([2], SpotGrades.FloorsOver(new Xyz(41, 10, 0), floors, house, 0.003));        // under the deck under the eaves
    }

    /// <summary>Review round 1: Revit's point is on the face clicked; a side, a section's cut face or an underside is
    /// below the ground's top, and is refused. Graded ground, however steep, is taken.</summary>
    [Theory]
    [InlineData(1.0, true)]          // level
    [InlineData(0.707, true)]        // a 1:1 slope
    [InlineData(0.1, true)]          // about 84 degrees: the steepest taken
    [InlineData(0.05, false)]
    [InlineData(0.0, false)]         // a vertical side, a section's cut face
    [InlineData(-1.0, false)]        // an underside
    public void Only_the_grounds_top_face_is_taken(double normalZ, bool taken) =>
        Assert.Equal(taken, SpotGrades.IsTop(normalZ));

    /// <summary>Review round 1: the row counts only the markers the check reads (SiteReader.InDesignChecked): never
    /// one demolished, nor one in a design option the check doesn't look at.</summary>
    [Fact]
    public void The_row_counts_only_the_markers_the_check_reads()
    {
        var model = new RevitModel
        {
            Document = "h",
            Phases = ["p1", "p2"],
            OptionSets = [new OptionSet("s", "Porch", [new DesignOptionRecord("a", "Main", true), new DesignOptionRecord("b", "Wide", false)])],
        };
        var markers = new (SpotKind, string?, string?)[]
        {
            (SpotKind.Finished, null, null), (SpotKind.Finished, null, "a"), (SpotKind.Finished, null, "b"),
            (SpotKind.Finished, "p2", null), (SpotKind.Plain, null, null), (SpotKind.Plain, null, "b"),
        };
        Assert.Equal(new SpotCounts(1, 2), SpotGrades.Count(model, markers));
        // editing option b: it is read instead of the primary
        Assert.Equal(new SpotCounts(2, 2), SpotGrades.Count(model with { ActiveOption = "b" }, markers));
    }

    [Fact]
    public void A_click_lands_only_on_the_ground()
    {
        Assert.Equal(["OST_Topography", "OST_Toposolid"], SpotGrades.Ground.Order(StringComparer.Ordinal));
        Assert.DoesNotContain("OST_Floors", SpotGrades.Ground);          // review rounds 1 and 2: never a floor, a deck, a patio
        Assert.DoesNotContain("OST_Walls", SpotGrades.Ground);
        Assert.DoesNotContain("OST_Roofs", SpotGrades.Ground);
        Assert.DoesNotContain(Marks.GenericModels, SpotGrades.Ground);   // never on another marker or a generic model
    }
}
