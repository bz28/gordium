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
        Assert.StartsWith("None placed yet: building height and the zoning story count (\"Stories\", typed or not) need review", SpotGrades.State(SpotKind.Finished, SpotCounts.None));
        // review round 4: never "one at each wall", which the live Building Code height doesn't read (it needs the
        // ground round the building, 6 ft out: building_height._sides_bare)
        Assert.DoesNotContain("each wall", SpotGrades.State(SpotKind.Finished, SpotCounts.None), StringComparison.Ordinal);
        Assert.Contains("6 ft out", SpotGrades.PickWords, StringComparison.Ordinal);
        // the 2 ft markers are the Building Code stories' (story_place._bare_walls, GOD-258: a marker near each end of
        // every wall, but an upper wall's stretches over a lower story or on its wall's line), never promised as Ithaca
        // zoning's: zoning is off in Revit (GOD-235) and refuses its grade plane with the corner markers beside them
        // (GOD-253, which adds its clause when zoning turns on). The walls under an overhang keep theirs, under it, and
        // a cantilever's walls need their own (story_place: outside each story's own outline)
        Assert.Contains("one just outside every corner of the outside walls, within 2 ft of it in plan, and one 1 ft outside the " +
                        "middle of every wall. Along a curved wall, one every 3 ft, starting at each end, 1 ft out; along a long " +
                        "wall, more where the " +
                        "ground slopes. An upper story's corners and walls need their own only where it reaches past the story " +
                        "below, over the ground or on it (outside them, and under an overhang beside the walls below too).",
                        SpotGrades.PickWords, StringComparison.Ordinal);
        // a corner and a wall's middle both, what every reader accepts: the stories' reading takes a corner spot for both
        // walls meeting there, but Ithaca zoning's gives each spot to its nearest wall alone (measure._grade_from_points,
        // GOD-253), so a corner-only set leaves its height and stories unexplained; never "serves both walls" until then.
        // The bare-walls reasons (routes/stops.py) ask the same, and test_routes_story_place's
        // test_the_cards_placement_satisfies_the_stories_and_zonings_spot_reading puts this placement into both readers
        Assert.DoesNotContain("serves both walls", SpotGrades.PickWords, StringComparison.Ordinal);
        // never one marker per wall (GOD-251: one spot along a long wall leaves its far end's ground unknown), nor every
        // wall of every story (GOD-258: a set-back upper floor's walls stand on no ground)
        Assert.DoesNotContain("of every wall of every story", SpotGrades.PickWords, StringComparison.Ordinal);
        // never "click outside the building": the ground under an overhang is the walls below's own
        Assert.Contains("click the ground outside the walls.", SpotGrades.PickWords, StringComparison.Ordinal);
        Assert.DoesNotContain("click outside the building", SpotGrades.PickWords, StringComparison.Ordinal);
        Assert.DoesNotContain("zoning", SpotGrades.PickWords, StringComparison.Ordinal);
        // review round 5: the status bar and the title never send the architect to one spot beside each wall, and the 6 ft
        // is from the building's outermost edge (_sides_bare widens every part sent, eaves and balconies included)
        Assert.Contains("outermost edge, roof overhangs and balconies included", SpotGrades.PickWords, StringComparison.Ordinal);
        foreach (var k in new[] { SpotKind.Plain, SpotKind.Finished })
            foreach (var said in new[] { SpotGrades.Prompt(k), SpotGrades.PickTitle(k) })
            {
                Assert.DoesNotContain("just outside a wall", said, StringComparison.Ordinal);
                Assert.DoesNotContain("at each wall", said, StringComparison.Ordinal);
                Assert.Contains("around the building", said, StringComparison.Ordinal);
            }
        Assert.DoesNotContain("Tab", SpotGrades.NotChecked, StringComparison.Ordinal);
        Assert.Equal("4 placed", SpotGrades.State(SpotKind.Finished, new SpotCounts(0, 4)));
        // the plain markers placed under Finished spot grades are said, and said not read (never mixed: SiteReader.Grade)
        Assert.Equal("None placed yet: building height and the zoning story count (\"Stories\", typed or not) need review until they surround the building. A count typed in \"Stories above grade plane\" still stands for the State's codes. 4 spot grades also placed, not read with Finished spot grades",
                     SpotGrades.State(SpotKind.Finished, new SpotCounts(4, 0)));
        Assert.Equal("3 placed" + SpotGrades.PlainNote + ". 1 finished spot grade also placed, not read with Spot grades",
                     SpotGrades.State(SpotKind.Plain, new SpotCounts(3, 1)));
    }

    /// <summary>GOD-260: the plain set's note in the checker's words: each control named whole in quotes, "regrading" only
    /// inside the question's own name (test_building_words' rule), the finished ground near the building.</summary>
    [Fact]
    public void ThePlainNoteSaysTheCheckersWords()
    {
        Assert.Equal(": the ground as it is, so building height and the zoning story count (\"Stories\", typed or not) need review until you answer \"Spot grades are the " +
                     "finished ground (no regrading near the house)\" Yes, or choose \"Finished spot grades\" for " +
                     "\"Ground from\" and place them (\"Place finished spot grades\") on the finished ground near the " +
                     "building, as it will be when the work is done, or as it is where nothing changes. A count typed in \"Stories above grade plane\" still stands for the State's codes", SpotGrades.PlainNote);
        var outside = System.Text.RegularExpressions.Regex.Replace(SpotGrades.PlainNote, "\"[^\"]*\"", "");
        Assert.DoesNotContain("regrad", outside, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("regrad", Marks.ToposolidFinished.Description, StringComparison.OrdinalIgnoreCase);
        // which count waits, said exactly (GOD-260): the zoning count "Gordium: Stories", typed or not (measure.py
        // _stories_whole returns missing on no grade before it reads a typed count; ground_not_finished replaces a typed
        // value), never "stories worked out from the ground" (a typed one waits too); the State's "Gordium: Stories
        // above grade plane" still stands (code_scope.stories_bound takes it as stated)
        foreach (var said in new[] { SpotGrades.PlainNote, SpotGrades.ExistingNote, SpotGrades.State(SpotKind.Finished, SpotCounts.None),
                                     Marks.GroundFrom.Description, Marks.SpotGradesFinished.Description })
        {
            Assert.Contains("the zoning story count", said, StringComparison.Ordinal);
            Assert.Contains("typed or not", said, StringComparison.Ordinal);
            Assert.Contains("Stories above grade plane", said, StringComparison.Ordinal);
            Assert.Contains("still stands for the State's codes", said, StringComparison.Ordinal);
            Assert.DoesNotContain("height and stories need review", said, StringComparison.Ordinal);
            Assert.DoesNotContain("worked out from the ground", said, StringComparison.Ordinal);
        }
        // round 2: the State's count is said after the Toposolid's note, never before it (it never waits on the Toposolid)
        foreach (bool? topo in new bool?[] { null, false })
            Assert.EndsWith(SpotGrades.Stands, SpotGrades.State(SpotKind.Plain, SpotCounts.None, plainFinished: true, toposolidFinished: topo));
        Assert.EndsWith(SpotGrades.Stands, SpotGrades.State(SpotKind.Finished, SpotCounts.None));
        // the notes name the fields as the form shows them; the tooltips name the Revit parameters
        Assert.DoesNotContain("Gordium: Stories", SpotGrades.PlainNote, StringComparison.Ordinal);
        Assert.Contains("“Gordium: Stories above grade plane”", Marks.GroundFrom.Description, StringComparison.Ordinal);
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
        Assert.Contains("building height and the zoning story count (\"Stories\", typed or not) need review", said, StringComparison.Ordinal);
        Assert.Contains("Finished spot grades", said, StringComparison.Ordinal);
        Assert.DoesNotContain("until there is one at each wall", said, StringComparison.Ordinal);
        // a way on for a lot not being regraded too (§325-3B: the natural surface is the finished grade where nothing
        // changes it; GOD-241's skeptic), never only "where the ground will be graded"
        Assert.Contains("on the finished ground near the building, as it will be when the work is done, or as it is where " +
                        "nothing changes", said, StringComparison.Ordinal);
        Assert.DoesNotContain("where the ground will be graded", said, StringComparison.Ordinal);
    }

    /// <summary>Review round 1: the picking card's link ends placing and keeps the markers placed, so it says Done,
    /// and the card says they stay; the street pick's still says Cancel (nothing is kept there).</summary>
    [Fact]
    public void The_picking_card_never_says_cancel_for_markers_it_keeps()
    {
        var card = SpotGrades.PickCard(SpotKind.Finished);
        // Ben's call, default chosen: placing finished spot grades is the architect's declaration, said first, before any
        // click; never on the plain set's card (the ground as it is)
        Assert.StartsWith("Placing finished spot grades declares that the ground you click is the finished ground: " +
                          "Gordium measures height and stories from it and doesn't check it further.", card.Words, StringComparison.Ordinal);
        Assert.DoesNotContain("declares", SpotGrades.PickCard(SpotKind.Plain).Words, StringComparison.Ordinal);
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

    /// <summary>Live check 2026-12-25 (every click on the twelve-unit's Toposolid was refused, the clicked face not
    /// found from Revit's reference): the marker's elevation is the top of the clicked ground's own triangles over the
    /// plan point clicked, never the click's Z (a plan view's cut height; a side, cut face or underside, below the
    /// top: review round 1).</summary>
    [Fact]
    public void A_marker_sits_on_the_top_of_the_ground_clicked()
    {
        // a Toposolid 2 ft thick, top sloping from 100 at x = -50 to 110 at x = 50, its underside flat at 98
        static Xyz T(double x, double y) => new(x, y, 105 + x / 10);
        var tri = new List<GroundTriangle>
        {
            new(T(-50, -50), T(50, -50), T(50, 50)), new(T(-50, -50), T(50, 50), T(-50, 50)),           // top
            new(new Xyz(-50, -50, 98), new Xyz(50, 50, 98), new Xyz(50, -50, 98)),                      // underside
            new(new Xyz(-50, -50, 98), new Xyz(-50, 50, 98), new Xyz(50, 50, 98)),
            new(new Xyz(50, -50, 98), new Xyz(50, 50, 98), T(50, 50)),                                  // a side: no plan area
        };
        var ground = new GroundRecord("topo", "Toposolid", "Grassland - 16\"", tri);
        var model = new RevitModel { Document = "h", Phases = ["existing", "new"] };
        double? At(IReadOnlyList<GroundRecord>? g, double x, double y) => SpotGrades.GroundAt(model, g, x, y, out _);
        Assert.Equal(105.0, At([ground], 0, 0)!.Value, 6);                   // the top, whatever the click's Z
        Assert.Equal(109.0, At([ground], 40, -10)!.Value, 6);
        Assert.Null(At([ground], 60, 0));                                     // past its edge
        Assert.Contains("past the Toposolid's edge", Said([ground], 60, 0), StringComparison.Ordinal);
        Assert.Null(At([ground with { Triangles = null }], 0, 0));           // its shape not read
        Assert.Contains("couldn't be read", Said([ground with { Triangles = null }], 0, 0), StringComparison.Ordinal);
        Assert.Null(At(null, 0, 0));                                          // the grounds not listed
        // skeptic after the live check: a click on the host under a pad subdivided on it (6 in higher) is placed at
        // the pad's top, the ground the reader reads there, never the host's own lower top
        static Xyz P(double x, double y) => new(x, y, 105.5);
        var pad = new GroundRecord("pad", "Toposolid", "pad", [new GroundTriangle(P(-10, -10), P(10, -10), P(0, 10))], Host: "topo");
        Assert.Equal(105.5, At([ground, pad], 0, 0)!.Value, 6);
        // skeptics on bdbf10340: a subdivision drawn up to 1/16 in under its host (Top lets it through) is placed at the
        // lower, never above any ground drawn there
        static Xyz Q(double x, double y) => new(x, y, 105 - 1.0 / 32 / 12);
        var under = new GroundRecord("under", "Toposolid", "under", [new GroundTriangle(Q(-10, -10), Q(10, -10), Q(0, 10))], Host: "topo");
        Assert.Equal(105 - 1.0 / 32 / 12, At([ground, under], 0, 0)!.Value, 9);
        // ground in a linked model isn't read: a link over the click (or with no box), or a coordination model, refuses
        var site = new InteriorLink("l", "Civil site", true, new RevitBox(new Xyz(-20, -20, 90), new Xyz(20, 20, 120)), 0, 0, false);
        Assert.Null(SpotGrades.GroundAt(model, [ground], 0, 0, out var linked, [site]));
        Assert.Contains("the linked model \"Civil site\" reaches over where you clicked", linked, StringComparison.Ordinal);
        Assert.Equal(109.0, SpotGrades.GroundAt(model, [ground], 40, -10, out _, [site])!.Value, 6);   // beyond the link
        Assert.Null(SpotGrades.GroundAt(model, [ground], 40, -10, out _, [site with { Box = null }]));
        Assert.Null(SpotGrades.GroundAt(model, [ground], 40, -10, out _, [], 1));
        string Said(IReadOnlyList<GroundRecord>? g, double x, double y) { SpotGrades.GroundAt(model, g, x, y, out var why); return why!; }
    }

    /// <summary>The pick's wiring (needs Revit, so pinned on its source): the marker is placed at GroundAt, never at the
    /// click's own point, and no face is looked up from Revit's reference.</summary>
    [Fact]
    public void The_pick_places_at_the_grounds_top_not_the_click()
    {
        var marks = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "GradeMarkers.cs"));
        var pick = marks[marks.IndexOf("PlaceByPicks(", StringComparison.Ordinal)..marks.IndexOf("class GroundOnly", StringComparison.Ordinal)];
        Assert.Contains("SpotGrades.GroundAt(checkedModel, grounds, at.X, at.Y, out var why, links, coordination.Value)", pick, StringComparison.Ordinal);
        Assert.Contains("Place(doc, spot, kind)", pick, StringComparison.Ordinal);
        Assert.DoesNotContain("Place(doc, at, kind)", pick, StringComparison.Ordinal);
        Assert.DoesNotContain("GetGeometryObjectFromReference", marks, StringComparison.Ordinal);
        Assert.Contains("log[\"clicks_refused\"]", pick, StringComparison.Ordinal);
    }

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

    /// <summary>Review round 4 (could be a false pass): a view showing demolished elements lets a click land on the
    /// existing Toposolid a regrading replaced (GroundReader's own layout), higher than the finished ground where the site
    /// is cut. Only ground the check reads is clicked: never demolished, never in an option the check leaves out.</summary>
    [Fact]
    public void Ground_a_regrading_demolished_is_never_clicked()
    {
        var model = new RevitModel
        {
            Document = "h",
            Phases = ["existing", "new"],
            OptionSets = [new OptionSet("s", "Site", [new DesignOptionRecord("a", "Cut", true), new DesignOptionRecord("b", "Fill", false)])],
        };
        Assert.True(SpotGrades.Clickable(model, null, null));          // the finished Toposolid
        Assert.False(SpotGrades.Clickable(model, "new", null));        // the existing one, demolished in New Construction
        Assert.True(SpotGrades.Clickable(model, null, "a"));           // the primary option
        Assert.False(SpotGrades.Clickable(model, null, "b"));
        Assert.True(SpotGrades.Clickable(model with { ActiveOption = "b" }, null, "b"));
    }

    /// <summary>Review round 5 (could be a false pass): a survey Toposolid kept in the design under a regrade is higher
    /// where the site is cut, and a click on it would put the finished ground too high. Where two grounds of the design
    /// lie (a subdivision on its own host aside) the click is refused, by the openings' reader's own rule (GroundReader.Top).</summary>
    [Fact]
    public void A_click_where_two_grounds_lie_is_refused()
    {
        // refused (the words why) or placed (null): the two-grounds rule, as the pick applies it
        static string? Two(RevitModel m, IReadOnlyList<GroundRecord>? g, double x, double y) =>
            SpotGrades.GroundAt(m, g, x, y, out var why) is null ? why : null;
        static GroundRecord Flat(string id, double z, string? demolished = null, string? host = null) =>
            new(id, "Toposolid", id, [new GroundTriangle(new Xyz(-100, -100, z), new Xyz(100, -100, z), new Xyz(0, 100, z))],
                PhaseDemolished: demolished, Host: host);
        var model = new RevitModel { Document = "h", Phases = ["existing", "new"] };
        var survey = Flat("survey", 104);
        var regrade = Flat("regrade", 100);
        Assert.Null(Two(model, [regrade], 0, 0));                                 // one ground
        var two = Two(model, [survey, regrade], 0, 0);
        Assert.NotNull(two);
        Assert.Contains("two grounds are drawn where you clicked", two, StringComparison.Ordinal);
        Assert.Null(Two(model, [Flat("survey", 104, demolished: "new"), regrade], 0, 0)); // demolished
        Assert.Contains("no ground is drawn where you clicked", Two(model, [survey, regrade], 500, 500), StringComparison.Ordinal); // neither lies there
        Assert.Null(Two(model, [Flat("host", 100), Flat("pad", 101, host: "host")], 0, 0)); // a subdivision
        Assert.NotNull(Two(model, [regrade, new GroundRecord("x", "Toposolid", "x", null)], 0, 0)); // unread
        Assert.NotNull(Two(model, null, 0, 0));
        // round 6: a pad laid level on the terrain, not a subdivision, is refused too (which is finished isn't known), and
        // the words then say how to make it one; a subdivision lying lower than its host is refused
        Assert.Contains("subdivision", Two(model, [Flat("terrain", 100), Flat("drive", 100)], 0, 0), StringComparison.Ordinal);
        Assert.NotNull(Two(model, [Flat("host", 100), Flat("pad", 99, host: "host")], 0, 0));
        var options = model with { OptionSets = [new OptionSet("s", "Site", [new DesignOptionRecord("a", "Cut", true), new DesignOptionRecord("b", "Fill", false)])] };
        Assert.Null(Two(options, [regrade, survey with { DesignOption = "b" }], 0, 0)); // an option left out
        Assert.NotNull(Two(options, [regrade, survey with { DesignOption = "a" }], 0, 0));
    }

    /// <summary>Review round 5: the Revit layer's wiring (needs Revit, so pinned on its source): the pick's filter and the
    /// check after it apply the reader's rule, placing waits while an option is edited, the two-grounds refusal runs, and
    /// a marker never moves the phase checked.</summary>
    [Fact]
    public void The_pick_applies_the_readers_rules()
    {
        var addin = Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin");
        var marks = File.ReadAllText(Path.Combine(addin, "GradeMarkers.cs"));
        var filter = marks[marks.IndexOf("class GroundOnly", StringComparison.Ordinal)..];
        Assert.Contains("SpotGrades.Clickable(checkedModel", filter, StringComparison.Ordinal);
        var pick = marks[marks.IndexOf("PlaceByPicks(", StringComparison.Ordinal)..marks.IndexOf("class GroundOnly", StringComparison.Ordinal)];
        Assert.Contains("SpotGrades.NotChecked", pick, StringComparison.Ordinal);
        Assert.True(pick.IndexOf("SpotGrades.GroundAt(", StringComparison.Ordinal) < pick.IndexOf("Place(doc, spot, kind)", StringComparison.Ordinal));
        Assert.Contains("SpotGrades.InOption", File.ReadAllText(Path.Combine(addin, "SetupFlow.cs")), StringComparison.Ordinal);
        Assert.Contains("!GradeMarkers.Is(e)", File.ReadAllText(Path.Combine(addin, "RevitPhases.cs")), StringComparison.Ordinal);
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
