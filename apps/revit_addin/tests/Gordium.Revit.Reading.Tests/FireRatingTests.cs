using System.Text.Json.Nodes;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Fire ratings read from what Revit already holds (the building facts' marks, PR D,
/// docs/decisions/2026-11-28_revit_marks_building_facts.md): a door type's Fire Rating sent as typed
/// (<c>doors[].fire_rating</c>), and, for a room a door marked an exit enclosure or exit passageway touches, the Fire
/// Rating of each piece of its boundary (<c>rooms[].boundary_ratings</c>): the wall type's as typed, or null where the
/// piece isn't a wall of this model with one. Nothing is read as a duration here; the checker does that
/// (model_measurement/fire_rating.py), and takes an enclosure's rating only where every piece reads.</summary>
public sealed class FireRatingTests
{
    private static JsonObject Room(InteriorReadResult r, string id) => FakeFloor.Part(r, "rooms", id)!;

    private static JsonObject Door(InteriorReadResult r, string id) => FakeFloor.Part(r, "doors", id)!;

    // the stair S's boundary in FakeFloor: wall-c2, wall-sl, wall-n, wall-w
    private const double Top = 20;                      // every fake wall reaches past the fake rooms' 9 ft
    private const double Bottom = -100;                 // and stands on their floor

    private static Dictionary<string, WallRating> Rated(string rating = "2 HR") => new(StringComparer.Ordinal)
    {
        ["wall-c2"] = new(rating, false, Top, Bottom), ["wall-sl"] = new(rating, false, Top, Bottom), ["wall-n"] = new(rating, false, Top, Bottom),
        ["wall-w"] = new(rating, false, Top, Bottom), ["wall-s"] = new(null, false, Top, Bottom), ["wall-ab"] = new(null, false, Top, Bottom),
        ["wall-c1"] = new("1 hr", false, Top, Bottom), ["wall-e"] = new(null, false, Top, Bottom),
    };

    // a floor with a story 10 ft up holding rooms over its own (each drawn again there): what a wall must reach
    private static FakeFloor Floor(Dictionary<string, WallRating> walls)
    {
        var floor = new FakeFloor { WallRatings = walls };
        var at = floor.Levels![0].Elevation;
        floor.Levels.Add(new LevelRecord("level-up", "Level 2", at + 10));
        foreach (var r in floor.Rooms.ToList())        // every room drawn again over itself, a story up
            floor.Rooms.Add(r with { UniqueId = r.UniqueId + "-up", LevelId = "level-up", LevelElevation = at + 10 });
        Cap(floor, 10);
        return floor;
    }

    // the floor above drawn over every room on Level 1: a slab 5 in deep under a level `up` ft over it, clear of the
    // rooms' 9 ft ceilings (PR E)
    private static void Cap(FakeFloor floor, double up, List<(double X, double Y)>? plan = null)
    {
        var slab = new NearbyElement("slab-up", "OST_Floors", "Floor above",
                                     Faces: floor.Prism(plan ?? [(-1, -1), (51, -1), (51, 27), (-1, 27)], up - 0.4, up))
        { Banded = [] };                                // none of it within 80 in of the room's floor
        for (var i = 0; i < floor.Rooms.Count; i++)
            if (floor.Rooms[i].LevelId == FakeFloor.Level)
                floor.Rooms[i] = floor.Rooms[i] with { Over = [.. floor.Rooms[i].Over ?? [], slab] };
    }

    private static string[] Ratings(JsonObject room) =>
        [.. room["boundary_ratings"]!.AsArray().Select(x => x is null ? "(none)" : x.GetValue<string>())];

    [Fact]
    public void An_exit_enclosures_room_sends_each_boundary_pieces_rating_as_typed()
    {
        var floor = Floor(Rated());
        var read = InteriorReader.Read(floor.Model());
        Assert.Equal(["2 HR", "2 HR", "2 HR", "2 HR"], Ratings(Room(read, "S")));
        // only rooms a door marked an exit enclosure or exit passageway touches: the corridor (dS's other side) too,
        // never an office or the lobby (its exit door is an exterior door at discharge)
        Assert.NotNull(Room(read, "C")["boundary_ratings"]);
        foreach (var other in new[] { "A", "B", "L" })
            Assert.Null(Room(read, other)["boundary_ratings"]);
    }

    [Fact]
    public void A_piece_that_isnt_a_rated_wall_of_this_model_is_null_never_dropped()
    {
        var walls = Rated();
        walls["wall-sl"] = new("2 HR", true, Top, Bottom);     // a curtain wall: its rating never read
        walls["wall-n"] = new(null, false, Top, Bottom);       // a blank Fire Rating
        walls.Remove("wall-w");                        // a wall in a linked model, or nothing Revit names
        var read = InteriorReader.Read(Floor(walls).Model());
        Assert.Equal(["2 HR", "(none)", "(none)", "(none)"], Ratings(Room(read, "S")));
    }

    [Fact]
    public void A_room_taller_than_its_story_or_of_no_height_sends_no_ratings()
    {
        // review round 1 of PR D: a stair drawn as one room up the building has its walls read on its own level only
        var floor = Floor(Rated());
        floor.Levels!.Add(new LevelRecord("level-2", "Level 2", floor.Levels[0].Elevation + 10));
        var i = floor.RoomIndex("S");
        floor.Rooms[i] = floor.Rooms[i] with { UnboundedHeight = 20 };
        var read = InteriorReader.Read(floor.Model());
        Assert.Null(Room(read, "S")["boundary_ratings"]);
        Assert.Contains(read.RouteNotes, n => n.Field == "boundary_ratings" && n.Part == FakeFloor.Uid("S"));
        floor.Rooms[i] = floor.Rooms[i] with { UnboundedHeight = null };
        Assert.Null(Room(InteriorReader.Read(floor.Model()), "S")["boundary_ratings"]);
        floor.Rooms[i] = floor.Rooms[i] with { UnboundedHeight = 9 };
        Assert.NotNull(Room(InteriorReader.Read(floor.Model()), "S")["boundary_ratings"]);
    }

    [Fact]
    public void A_doors_wall_rating_is_its_host_walls_never_a_curtain_walls()
    {
        var floor = Floor(Rated());
        var i = floor.OpeningIndex("dS");
        floor.Openings[i] = floor.Openings[i] with { Host = "wall-c2" };
        Assert.Equal("2 HR", Door(InteriorReader.Read(floor.Model()), "dS")["wall_fire_rating"]!.GetValue<string>());
        floor.WallRatings!["wall-c2"] = new("2 HR", true, Top, Bottom);
        Assert.Null(Door(InteriorReader.Read(floor.Model()), "dS")["wall_fire_rating"]);
        floor.Openings[i] = floor.Openings[i] with { Host = "a-wall-not-listed" };
        Assert.Null(Door(InteriorReader.Read(floor.Model()), "dS")["wall_fire_rating"]);
    }

    [Fact]
    public void A_wall_stopping_below_the_rooms_top_is_no_enclosure_there()
    {
        // review round 2 of PR D: a knee wall, or a wall to the ceiling only, typed 2 hr encloses nothing above it
        var walls = Rated();
        walls["wall-n"] = walls["wall-n"] with { Top = 4 };
        walls["wall-w"] = walls["wall-w"] with { Top = null };
        var read = InteriorReader.Read(Floor(walls).Model());
        Assert.Equal(["2 HR", "2 HR", "(none)", "(none)"], Ratings(Room(read, "S")));
    }

    [Fact]
    public void A_wall_stopping_below_the_next_level_is_no_enclosure_though_it_passes_the_rooms_top()
    {
        // review round 4 of PR D: a room drawn 8 or 9 ft tall under a level 10 ft up; a wall to a 9.5 ft ceiling
        // reaches the room's top but not the floor above, so it encloses nothing there
        var walls = Rated();
        var floor = Floor(walls);
        var at = floor.Levels![0].Elevation;
        walls["wall-n"] = walls["wall-n"] with { Top = at + 9.5 };
        walls["wall-w"] = walls["wall-w"] with { Top = at + 10 };
        Assert.Equal(["2 HR", "2 HR", "(none)", "2 HR"], Ratings(Room(InteriorReader.Read(floor.Model()), "S")));
        // a datum between (a "T.O. Ceiling" level at 9 ft, no rooms on it): the wall to it still stops short of the roof
        floor.Levels.Add(new LevelRecord("ceiling", "T.O. Ceiling", at + 9));
        walls["wall-n"] = walls["wall-n"] with { Top = at + 9 };
        Assert.Equal(["2 HR", "2 HR", "(none)", "2 HR"], Ratings(Room(InteriorReader.Read(floor.Model()), "S")));
    }

    [Fact]
    public void No_story_above_the_room_sends_no_ratings_and_says_so()
    {
        var read = InteriorReader.Read(new FakeFloor { WallRatings = Rated() }.Model());     // Level 1 alone
        Assert.Null(Room(read, "S")["boundary_ratings"]);
        Assert.Contains(read.RouteNotes, n => n.Field == "boundary_ratings" && n.Why.Contains("no story above"));
        // the skeptics' check of PR D: the top story under a level holding no rooms (a roof, or a ceiling's datum: which
        // isn't told) sends nothing, never walls to the ceiling read as enclosing it
        var floor = new FakeFloor { WallRatings = Rated() };
        floor.Levels!.Add(new LevelRecord("datum", "T.O. Ceiling", floor.Levels[0].Elevation + 9.5));
        Assert.Null(Room(InteriorReader.Read(floor.Model()), "S")["boundary_ratings"]);
    }

    [Fact]
    public void A_mezzanine_holding_rooms_elsewhere_is_never_the_stairs_floor_above()
    {
        // the second skeptics' check of PR D: a mezzanine 10 ft up holds an office away from the stair; the story over
        // the stair is 18 ft up, and the stair's walls stopping at the mezzanine stop short of it
        var walls = Rated();
        var floor = new FakeFloor { WallRatings = walls };
        var at = floor.Levels![0].Elevation;
        floor.Levels.Add(new LevelRecord("mezz", "Mezzanine", at + 10));
        floor.Levels.Add(new LevelRecord("level-up", "Level 2", at + 18));
        floor.Rooms.Add(floor.Rooms[floor.RoomIndex("A")] with { UniqueId = "room-mezz", LevelId = "mezz", LevelElevation = at + 10 });
        floor.Rooms.Add(floor.Rooms[floor.RoomIndex("S")] with { UniqueId = "room-up", LevelId = "level-up", LevelElevation = at + 18 });
        walls["wall-n"] = walls["wall-n"] with { Top = at + 10 };
        Assert.Equal(["2 HR", "2 HR", "(none)", "2 HR"], Ratings(Room(InteriorReader.Read(floor.Model()), "S")));
    }

    [Fact]
    public void A_room_above_counts_only_over_the_whole_room_and_in_its_own_phase_and_option()
    {
        // the final skeptics' check of PR E: the room above by its outline, never a rectangle round it; in the
        // enclosure's phase, and in the main model or its own design option
        var walls = Rated();
        var floor = new FakeFloor { WallRatings = walls };
        var at = floor.Levels![0].Elevation;
        floor.Levels.Add(new LevelRecord("level-up", "Level 2", at + 10));
        var s = floor.Rooms[floor.RoomIndex("S")];
        floor.Rooms.Add(s with { UniqueId = "up-other-phase", LevelId = "level-up", LevelElevation = at + 10, Phase = "demolished" });
        floor.Rooms.Add(s with { UniqueId = "up-other-option", LevelId = "level-up", LevelElevation = at + 10, Option = "option-b" });
        Assert.Null(Room(InteriorReader.Read(floor.Model()), "S")["boundary_walls_complete"]);
        // a ring round the stair, its hole the stair's own plan (a room wrapping the shaft one story up): not over it
        var ring = s.Boundary![0].Select(g => g with { Start = g.Start with { X = g.Start.X + (g.Start.X > Center(s).X ? 5 : -5),
                                                                                Y = g.Start.Y + (g.Start.Y > Center(s).Y ? 5 : -5) },
                                                          End = g.End with { X = g.End.X + (g.End.X > Center(s).X ? 5 : -5),
                                                                              Y = g.End.Y + (g.End.Y > Center(s).Y ? 5 : -5) } }).ToList();
        floor.Rooms.Add(s with { UniqueId = "up-ring", LevelId = "level-up", LevelElevation = at + 10, Boundary = [ring, s.Boundary[0]] });
        Assert.Null(Room(InteriorReader.Read(floor.Model()), "S")["boundary_walls_complete"]);
        floor.Rooms.Add(s with { UniqueId = "up-same", LevelId = "level-up", LevelElevation = at + 10 });
        Cap(floor, 10);
        Assert.True(Room(InteriorReader.Read(floor.Model()), "S")["boundary_walls_complete"]!.GetValue<bool>());
    }

    private static Xyz Center(RoomRecord r) =>
        new(r.Boundary![0].Average(g => g.Start.X), r.Boundary[0].Average(g => g.Start.Y), 0);

    [Fact]
    public void A_wall_raised_off_the_rooms_floor_is_no_enclosure_below_it()
    {
        // the second skeptics' check of PR D: a 2 hr wall whose base is 3 ft up leaves the stair open under it
        var walls = Rated();
        var floor = Floor(walls);
        walls["wall-n"] = walls["wall-n"] with { Bottom = floor.Levels![0].Elevation + 3 };
        walls["wall-w"] = walls["wall-w"] with { Bottom = null };
        Assert.Equal(["2 HR", "2 HR", "(none)", "(none)"], Ratings(Room(InteriorReader.Read(floor.Model()), "S")));
    }

    [Fact]
    public void The_walls_are_said_complete_only_where_every_piece_is_a_wall_from_floor_to_floor_above()
    {
        // PR E: the proof the walls rule's pass rests on (checked in Revit on the four-unit apartment, the Children's
        // Odyssey and made cases: a gap, a wide opening, a room separation line, a wall stopping short)
        var read = InteriorReader.Read(Floor(Rated()).Model());
        Assert.True(Room(read, "S")["boundary_walls_complete"]!.GetValue<bool>());
        // its ratings aren't the proof: a blank rating still encloses (the rating rule asks it, not this one)
        var blank = Rated();
        blank["wall-n"] = new(null, false, Top, Bottom);
        Assert.True(Room(InteriorReader.Read(Floor(blank).Model()), "S")["boundary_walls_complete"]!.GetValue<bool>());
        // each piece that doesn't enclose the story there leaves it unsaid, never false, with why in a note
        foreach (var (what, change) in new (string, Func<WallRating, WallRating>)[]
                 {
                     ("a curtain wall", w => w with { Curtain = true }),
                     ("a wall stops below the floor above", w => w with { Top = Top - 15 }),
                     ("its profile is edited", w => w with { Top = null }),
                     ("a wall is raised off the room's floor", w => w with { Bottom = 5 }),
                     ("an opening is cut through a wall", w => w with { Cut = true }),
                 })
        {
            var walls = Rated();
            walls["wall-n"] = change(walls["wall-n"]);
            var got = InteriorReader.Read(Floor(walls).Model());
            Assert.Null(Room(got, "S")["boundary_walls_complete"]);
            Assert.Contains(got.RouteNotes, n => n.Field == "boundary_walls_complete" && n.Part == FakeFloor.Uid("S")
                                                 && n.Why.Contains(what.Split(' ')[^1], StringComparison.Ordinal));
        }
        // a piece that is no wall of this model (a room separation line, a linked wall): unsaid
        var missing = Rated();
        missing.Remove("wall-n");
        Assert.Null(Room(InteriorReader.Read(Floor(missing).Model()), "S")["boundary_walls_complete"]);
        // the top story, or a room taller than its story: never said
        Assert.Null(Room(InteriorReader.Read(new FakeFloor { WallRatings = Rated() }.Model()), "S")["boundary_walls_complete"]);
    }

    [Fact]
    public void A_room_above_isnt_a_floor_above_without_a_floor_drawn_over_it_all()
    {
        // the repeat skeptics' check of PR E: Revit's rooms don't see a floor's openings (an open-to-below void, a
        // ramp coming up through it), so the floor itself must be drawn over the whole room, its openings cut out
        var floor = Floor(Rated());
        for (var i = 0; i < floor.Rooms.Count; i++)                     // no floor over it: a room above only
            floor.Rooms[i] = floor.Rooms[i] with { Over = floor.Rooms[i].Over?.Where(e => e.UniqueId != "slab-up").ToList() };
        var got = InteriorReader.Read(floor.Model());
        Assert.Null(Room(got, "S")["boundary_walls_complete"]);
        Assert.NotNull(Room(got, "S")["boundary_ratings"]);              // its ratings are still sent
        Assert.Contains(got.RouteNotes, n => n.Field == "boundary_walls_complete" && n.Why.Contains("no floor or roof", StringComparison.Ordinal));
        // a slab over only part of it (an opening over the rest): not capped
        var part = Floor(Rated());
        for (var i = 0; i < part.Rooms.Count; i++)
            part.Rooms[i] = part.Rooms[i] with { Over = part.Rooms[i].Over?.Where(e => e.UniqueId != "slab-up").ToList() };
        Cap(part, 10, [(5, -1), (51, -1), (51, 27), (5, 27)]);         // the stair's west half uncapped
        Assert.Null(Room(InteriorReader.Read(part.Model()), "S")["boundary_walls_complete"]);
        // a room raised off its level: the floor under its walls isn't known
        var raised = Floor(Rated());
        var s = raised.RoomIndex("S");
        raised.Rooms[s] = raised.Rooms[s] with { BaseOffset = 1 };
        Assert.Null(Room(InteriorReader.Read(raised.Model()), "S")["boundary_walls_complete"]);
    }

    [Fact]
    public void The_floor_above_must_cover_the_whole_room_at_the_level_never_a_few_points()
    {
        // the floor-above check's skeptics (PR E): a hole of any size over the room (a stair well with a ledge left at
        // its walls, a light well), a gap between two slabs, a landing drawn as a floor inside the band but under the
        // level, a floor divided into parts, a room on a level between over part of it: never capped
        static FakeFloor Uncapped()
        {
            var f = Floor(Rated());
            for (var i = 0; i < f.Rooms.Count; i++)
                f.Rooms[i] = f.Rooms[i] with { Over = f.Rooms[i].Over?.Where(e => e.UniqueId != "slab-up").ToList() };
            return f;
        }
        void Over(FakeFloor f, NearbyElement slab)
        {
            for (var i = 0; i < f.Rooms.Count; i++)
                if (f.Rooms[i].LevelId == FakeFloor.Level)
                    f.Rooms[i] = f.Rooms[i] with { Over = [.. f.Rooms[i].Over ?? [], slab] };
        }
        bool? Complete(FakeFloor f) => Room(InteriorReader.Read(f.Model()), "S")["boundary_walls_complete"]?.GetValue<bool>();
        // the stair S stands at x 0..10, y 16.5..26: a slab over all of it but a 4 ft hole in its middle
        var holed = Uncapped();
        var outer = holed.Face(new(0, 0, 1), new (double, double, double)[] { (-1, -1, 10), (51, -1, 10), (51, 27, 10), (-1, 27, 10) });
        var hole = holed.Face(new(0, 0, 1), new (double, double, double)[] { (3, 19, 10), (7, 19, 10), (7, 23, 10), (3, 23, 10) });
        Over(holed, new NearbyElement("slab-holed", "OST_Floors", "Floor above",
                                      Faces: [new SurfaceRecord(true, outer.Normal, [outer.Loops[0], hole.Loops[0]], [.. outer.Points, .. hole.Points])]) { Banded = [] });
        Assert.Null(Complete(holed));
        // two slabs with a 1 ft gap across the stair
        var gap = Uncapped();
        Over(gap, new NearbyElement("slab-a", "OST_Floors", "A", Faces: gap.Prism([(-1, -1), (51, -1), (51, 20), (-1, 20)], 9.6, 10)) { Banded = [] });
        Over(gap, new NearbyElement("slab-b", "OST_Floors", "B", Faces: gap.Prism([(-1, 21), (51, 21), (51, 27), (-1, 27)], 9.6, 10)) { Banded = [] });
        Assert.Null(Complete(gap));
        // a landing drawn as a floor 2.5 ft under the level: not the floor above
        var landing = Uncapped();
        Over(landing, new NearbyElement("landing", "OST_Floors", "Landing", Faces: landing.Prism([(-1, -1), (51, -1), (51, 27), (-1, 27)], 7, 7.5)) { Banded = [] });
        Assert.Null(Complete(landing));
        // a floor divided into parts
        var parts = Uncapped();
        Over(parts, new NearbyElement("slab-parts", "OST_Floors", "Parts", Faces: parts.Prism([(-1, -1), (51, -1), (51, 27), (-1, 27)], 9.6, 10)) { Banded = [], HasParts = true });
        Assert.Null(Complete(parts));
        // a room on a level between over part of the stair (a loft open to it)
        var loft = Floor(Rated());
        var at = loft.Levels![0].Elevation;
        loft.Levels.Add(new LevelRecord("level-loft", "Loft", at + 5));
        var s = loft.Rooms[loft.RoomIndex("S")];
        Xyz P(double x, double y) => loft.Fake.Place(x, y, 5);
        loft.Rooms.Add(s with { UniqueId = "loft", LevelId = "level-loft", LevelElevation = at + 5, UnboundedHeight = 4,
                                Boundary = [[new(P(0, 16.5), P(10, 16.5), true, "x"), new(P(10, 16.5), P(10, 19), true, "x"),
                                             new(P(10, 19), P(0, 19), true, "x"), new(P(0, 19), P(0, 16.5), true, "x")]] });
        var got = InteriorReader.Read(loft.Model());
        Assert.Null(Room(got, "S")["boundary_walls_complete"]);
        // and the whole slab, as drawn, still covers it
        Assert.True(Complete(Floor(Rated())));
    }

    [Fact]
    public void A_shaft_opening_over_it_or_any_design_option_refuses_it_explicitly()
    {
        // the coordinator's last check of PR E: never left to how the floor's faces read
        var shaft = Floor(Rated());
        var at = shaft.Levels![0].Elevation;
        shaft.ShaftOpenings = [new RevitBox(shaft.Fake.Place(2, 18, 0), shaft.Fake.Place(6, 22, 12))];
        var got = InteriorReader.Read(shaft.Model());
        Assert.Null(Room(got, "S")["boundary_walls_complete"]);
        Assert.Contains(got.RouteNotes, n => n.Field == "boundary_walls_complete" && n.Why.Contains("shaft opening", StringComparison.Ordinal));
        var away = Floor(Rated());                                       // a shaft elsewhere: no matter
        away.ShaftOpenings = [new RevitBox(away.Fake.Place(30, 2, 0), away.Fake.Place(34, 6, 12))];
        Assert.True(Room(InteriorReader.Read(away.Model()), "S")["boundary_walls_complete"]!.GetValue<bool>());
        foreach (bool? options in new bool?[] { true, null })
        {
            var opt = Floor(Rated());
            opt.HasDesignOptions = options;
            Assert.Null(Room(InteriorReader.Read(opt.Model()), "S")["boundary_walls_complete"]);
        }
        var unlisted = Floor(Rated());
        unlisted.ShaftOpenings = null;
        Assert.Null(Room(InteriorReader.Read(unlisted.Model()), "S")["boundary_walls_complete"]);
        _ = at;
    }

    [Fact]
    public void A_boundary_whose_pieces_dont_meet_all_round_is_never_complete()
    {
        var floor = Floor(Rated());
        var i = floor.RoomIndex("S");
        var loop = floor.Rooms[i].Boundary![0].ToList();
        loop[1] = loop[1] with { Start = loop[1].Start with { X = loop[1].Start.X + 1 } };   // a gap between two pieces
        floor.Rooms[i] = floor.Rooms[i] with { Boundary = [loop] };
        var up = floor.Rooms.FindIndex(r => r.UniqueId == FakeFloor.Uid("S") + "-up");   // the room above, drawn the same
        floor.Rooms[up] = floor.Rooms[up] with { Boundary = [loop] };
        var got = InteriorReader.Read(floor.Model());
        Assert.Null(Room(got, "S")["boundary_walls_complete"]);
        Assert.Contains(got.RouteNotes, n => n.Field == "boundary_walls_complete" && n.Why.Contains("meet all round", StringComparison.Ordinal));
    }

    [Fact]
    public void Every_rooms_pieces_are_kept_as_evidence_sent_or_not()
    {
        var read = InteriorReader.Read(Floor(Rated()).Model());
        var seen = read.Evidence["room_boundaries"]!.AsObject();
        Assert.True(seen[FakeFloor.Uid("S")]!["complete"]!.GetValue<bool>());
        Assert.NotNull(seen[FakeFloor.Uid("A")]);                        // an office: kept, though nothing is sent
        Assert.Null(Room(read, "A")["boundary_walls_complete"]);
    }

    [Fact]
    public void Walls_not_read_send_no_ratings_and_say_so()
    {
        var read = InteriorReader.Read(new FakeFloor().Model());        // WallRatings null
        Assert.Null(Room(read, "S")["boundary_ratings"]);
        Assert.Contains(read.RouteNotes, n => n.Field == "boundary_ratings");
    }

    [Fact]
    public void A_door_types_fire_rating_is_sent_as_typed_and_blank_is_left_out()
    {
        var floor = Floor(Rated());
        var i = floor.OpeningIndex("dS");
        floor.Openings[i] = floor.Openings[i] with { TypeFireRating = "90 MIN" };
        var read = InteriorReader.Read(floor.Model());
        Assert.Equal("90 MIN", Door(read, "dS")["fire_rating"]!.GetValue<string>());
        Assert.Null(Door(read, "dA")["fire_rating"]);
    }

    [Fact]
    public void The_route_code_reads_the_enclosures_least_rating_and_the_doors_own()
    {
        var walls = Rated();
        walls["wall-n"] = new("1 hr", false, Top, Bottom);
        var floor = Floor(walls);
        var i = floor.OpeningIndex("dS");
        floor.Openings[i] = floor.Openings[i] with { TypeFireRating = "1 HR", Host = "wall-c2" };
        var read = InteriorReader.Read(floor.Model());
        const string code = """
            import json, sys
            from model_measurement.routes import measure
            with open(sys.argv[1], encoding="utf-8") as f:
                got = measure(json.load(f))["parts"]
            space = {p["id"]: p for p in got["space"]}
            door = {p["id"]: p for p in got["means_of_egress_door"]}
            print(json.dumps({"enclosure": space[sys.argv[2]]["measures"].get("space_enclosure_rating_hours"),
                              "door": door[sys.argv[3]]["measures"].get("moe_door_fire_rating_hours"),
                              "in": door[sys.argv[3]]["measures"].get("moe_door_in_exit_enclosure"),
                              "wall": door[sys.argv[3]]["measures"].get("moe_door_wall_rating_hours")}))
            """;
        var path = Path.Combine(Path.GetTempPath(), $"gordium_ratings_{Guid.NewGuid():N}.json");
        File.WriteAllText(path, read.Interior.ToJsonString());
        try
        {
            var got = JsonNode.Parse(Env.RunCode(code, path, FakeFloor.Uid("S"), FakeFloor.Uid("dS")))!.AsObject();
            Assert.Equal(1.0, got["enclosure"]!.GetValue<double>());
            Assert.Equal(1.0, got["door"]!.GetValue<double>());
            Assert.True(got["in"]!.GetValue<bool>());
            Assert.Equal(2.0, got["wall"]!.GetValue<double>());     // the wall it is in, not the enclosure's weakest
        }
        finally
        {
            File.Delete(path);
        }
    }
}
