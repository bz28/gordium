using System.Text.Json.Nodes;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>A stair sketched the old way (Revit's legacy Stair by Sketch, the real permit models' 8 stairs; the live probe,
/// Revit 2027.4, 2026-12-02): Revit's layer gives a plain element in Stairs, its treads, risers, stringers and landings
/// one element's geometry, its numbers its own parameters, and its sketch's run, riser and landing center lines. Each
/// run of its sketch is read as a flight: its nosings on its riser lines (the riser's face the type's nosing length
/// behind), at the base plus Revit's riser height per riser, checked against Revit's numbers and against its own
/// geometry; then read as any
/// component run is. Anything that doesn't hold is sent as a flight with every field left out and its reason, never a
/// guess; either way it is a stair Gordium knows, which no longer stops the others being read.</summary>
public sealed class SketchStairTests
{
    private const string Two = "2_two_story_small_window";
    private const string Three = "3_tall_riser";

    private static InteriorReadResult Read(FakeHouse h) => InteriorReader.Read(h.Model());

    private static JsonObject? Flight(InteriorReadResult r, string runId) =>
        r.Interior["stairs"]?.AsArray().Select(x => x!.AsObject()).FirstOrDefault(x => x["id"]!.GetValue<string>() == runId);

    private static string? Note(InteriorReadResult r, string runId, string field) =>
        r.Notes.FirstOrDefault(n => n.Part == runId && n.Field == field)?.Why;

    private static double D(JsonNode? n) => n!.GetValue<double>();

    /// <summary>The sketch of house <paramref name="houseId"/>'s stair as Revit would give it: its run line along its path
    /// from the first riser to the last, and a riser line across its width at each riser (its treads have no nosing).</summary>
    private static List<SketchLine> SketchOf(FakeHouse h, JsonObject st)
    {
        double b = D(st["base"]), t = D(st["tread"]), w = D(st["width"]);
        var n = st["risers"]!.GetValue<int>();
        Xyz At(double s, double a)
        {
            var (x, y) = FakeHouse.StairAt(st, s, a);
            return h.Fake.Place(x, y, b);
        }
        var lines = new List<SketchLine> { new(SketchLine.Run, At(0, 0), At((n - 1) * t, 0)) };
        for (var k = 0; k < n; k++)
            lines.Add(new(SketchLine.Riser, At(k * t, -w / 2), At(k * t, w / 2)));
        lines.Add(new(SketchLine.Boundary, At(0, -w / 2), At((n - 1) * t, -w / 2)));
        lines.Add(new(SketchLine.Boundary, At(0, w / 2), At((n - 1) * t, w / 2)));
        return lines;
    }

    /// <summary>House <paramref name="houseId"/>'s component stair redrawn as the add-in records a sketched one: the
    /// stair element is its own one run (one id), Revit's run style, path, tread count and riser ends not given, its
    /// sketch and nosing length (none) given, nothing listed as its railings (a legacy stair lists none: its railings name
    /// it as their host), the element itself not among what is around it.</summary>
    internal static string Sketch(FakeHouse h, string houseId, Func<RunRecord, RunRecord>? change = null, Func<List<SketchLine>, List<SketchLine>>? sketch = null)
    {
        var i = h.StairIndex(houseId);
        var s = h.Stairs[i];
        var run = s.Runs[0];
        var id = run.UniqueId;
        var raw = run with
        {
            Style = StairReader.LegacySketch, Path = [], TreadsNumber = null, BeginsWithRiser = false, EndsWithRiser = false,
            Near = run.Near!.Where(e => e.UniqueId != id).ToList(),
        };
        var lines = SketchOf(h, h.StairDrawing(houseId));
        h.Stairs[i] = s with
        {
            UniqueId = id, IsByComponent = false, Sketched = true, Railings = [], Runs = [change is null ? raw : change(raw)],
            SketchLines = sketch is null ? lines : sketch(lines), NosingLength = 0,
        };
        if (h.Railings is { } rails)
            for (var k = 0; k < rails.Count; k++)
                if (rails[k].Host == s.UniqueId || s.Railings.Contains(rails[k].UniqueId))
                    rails[k] = rails[k] with { Host = id };
        return id;
    }

    private static int Index(FakeHouse h, string id) => h.Stairs.FindIndex(s => s.UniqueId == id);

    /// <summary>House 2's faces with its top riser board moved <paramref name="by"/> up the run: a legacy stair's riser
    /// face stands its nosing length behind its riser line (Europa's basement stair, Revit 2027.4); the house draws it on
    /// the line (no nosing), which with a nosing length would stand on the last tread (review round 4).</summary>
    private static List<SurfaceRecord> RiserBoardBack(FakeHouse h, JsonObject st, IEnumerable<SurfaceRecord> faces, double by)
    {
        double b = D(st["base"]), r = D(st["riser"]), t = D(st["tread"]), w = D(st["width"]);
        var n = st["risers"]!.GetValue<int>();
        var (x0, _) = FakeHouse.StairAt(st, (n - 1) * t, 0);
        var kept = faces.Where(f => !(f.Points.All(p => p.X >= h.Fake.Place(x0, 0, 0).X - 1e-9) && f.Points.Max(p => p.Z) > b + (n - 1) * r + 1e-9)).ToList();
        kept.AddRange(h.StairBox(st, (n - 1) * t + by, (n - 1) * t + by + 0.5 / 12, -w / 2, w / 2, b + (n - 1) * r, b + n * r - 3.0 / 12));
        return kept;
    }

    /// <summary>The same JSON, every number within a billionth.</summary>
    private static void Same(JsonNode? want, JsonNode? got, string where)
    {
        switch (want)
        {
            case null:
                Assert.True(got is null, $"{where}: expected nothing, got {got?.ToJsonString()}");
                break;
            case JsonArray a:
                var b = Assert.IsType<JsonArray>(got);
                Assert.True(a.Count == b.Count, $"{where}: {a.Count} items, got {b.Count}");
                for (var i = 0; i < a.Count; i++)
                    Same(a[i], b[i], $"{where}[{i}]");
                break;
            case JsonObject o:
                var p = Assert.IsType<JsonObject>(got);
                Assert.Equal(o.Select(x => x.Key).Order(StringComparer.Ordinal), p.Select(x => x.Key).Order(StringComparer.Ordinal));
                foreach (var (k, v) in o)
                    Same(v, p[k], $"{where}.{k}");
                break;
            default:
                if (want.AsValue().TryGetValue<double>(out var d))
                    Assert.True(Math.Abs(d - got!.GetValue<double>()) < 1e-9, $"{where}: {d} != {got}");
                else
                    Assert.Equal(want.ToJsonString(), got!.ToJsonString());
                break;
        }
    }

    // ---- one straight run: read as the same stair drawn with components ------------------------------------

    [Fact]
    public void A_sketched_straight_stair_reads_as_the_same_stair_drawn_with_components()
    {
        foreach (var (name, houseId) in new[] { (Two, "s1"), (Three, "s") })
        {
            var drawn = Read(FakeHouse.Draw(name));
            var house = FakeHouse.Draw(name);
            var id = Sketch(house, houseId);
            var read = Read(house);
            Assert.Empty(read.StairsNotRead);
            var flight = Flight(read, id)!;
            var component = Flight(drawn, id)!;
            foreach (var field in new[] { "spiral", "nosings", "bottom_elevation", "sides", "handrails", "overhead" })
                Same(component[field], flight[field], field);
            Assert.True(read.Evidence["stairs"]![id]!["sketch"]!["sketched"]!.GetValue<bool>());
            Assert.Equal([], InteriorTests.Problems(house, read));                     // measured as worked by hand
        }
    }

    [Fact]
    public void Under_turned_and_moved_shared_coordinates_a_sketched_stair_measures_the_same()
    {
        var turn = Transform3.TurnThenMove(Math.PI / 6, new Xyz(875_000.25, -12_345.5, 400.0));
        var house = FakeHouse.Draw(Two, turn);
        Sketch(house, "s1");
        Assert.Equal([], InteriorTests.Problems(house, Read(house)));
    }

    [Fact]
    public void Its_riser_lines_are_its_nosings_and_its_risers_faces_stand_the_nosing_length_behind()
    {
        // house 2 with its type's nosing length 1 in: its riser lines are still its treads' fronts (a legacy stair's riser
        // line is the tread's nosing: Europa's basement stair, Revit 2027.4), the last riser's face 1 in past the last
        // line, and the upper floor's edge on that line read where it is drawn (reaching back over the last tread): the
        // same nosings as the stair drawn with components
        var want = Flight(Read(FakeHouse.Draw(Two)), "run-s1")!["nosings"];
        var house = FakeHouse.Draw(Two);
        var id = Sketch(house, "s1", run => run with { Faces = RiserBoardBack(house, house.StairDrawing("s1"), run.Faces!, 1.0 / 12) });
        house.Stairs[Index(house, id)] = house.Stairs[Index(house, id)] with { NosingLength = 1.0 / 12 };
        var read = Read(house);
        Same(want, Flight(read, id)!["nosings"], "nosings");
        // its riser lines sketched 1 in up the run of its treads' fronts: the geometry disagrees, not read
        house = FakeHouse.Draw(Two);
        var st = house.StairDrawing("s1");
        var (x0, y0) = (D(st["path"]![0]![0]), D(st["path"]![0]![1]));
        var (x1, y1) = (D(st["path"]![1]![0]), D(st["path"]![1]![1]));
        var len = Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
        var up = house.Fake.Place((x1 - x0) / len / 12, (y1 - y0) / len / 12, 0) - house.Fake.Place(0, 0, 0);
        id = Sketch(house, "s1", sketch: lines => [.. lines.Select(l => l.Kind == SketchLine.Riser ? l with { Start = l.Start + up, End = l.End + up } : l)]);
        read = Read(house);
        Assert.Null(Flight(read, id)!["nosings"]);
        Assert.Contains("tread 1's front is drawn 1 in in front of its riser line", Note(read, id, "nosings"));
    }

    [Fact]
    public void A_riser_line_past_its_run_lines_end_is_its_runs()
    {
        // Europa's L stair (Revit 2027.4): its second run's last riser line a tread past the end of its run line
        var house = FakeHouse.Draw(Two);
        var st = house.StairDrawing("s1");
        var t = D(st["tread"]);
        var id = Sketch(house, "s1", sketch: lines => [.. lines.Select(l => l.Kind == SketchLine.Run ? l with { End = l.Start + (1 - 2 * t / 12.5) * (l.End - l.Start) } : l)]);
        Assert.Equal([], InteriorTests.Problems(house, Read(house)));
        _ = id;
    }

    [Fact]
    public void Its_handrail_is_read_by_the_railing_naming_it_as_host()
    {
        var house = FakeHouse.Draw(Two);
        var id = Sketch(house, "s1");
        var rail = Flight(Read(house), id)!["handrails"]!.AsArray().Single()!;
        Assert.Equal("right", rail["side"]!.GetValue<string>());
        Assert.Equal(3.5 / 12, rail["inner_edge"]![0]![1]!.GetValue<double>(), 9);
    }

    /// <summary>A curved face as Revit's layer gives one: no normal, no loops, its points its triangulation's (here only
    /// at its ends across the run, as Linwood's rounded nosings were, Revit 2027.4).</summary>
    private static SurfaceRecord Curved(FakeHouse h, JsonObject st, double s0, double s1, double a0, double a1, double z0, double z1)
    {
        Xyz At(double s, double a, double z)
        {
            var (x, y) = FakeHouse.StairAt(st, s, a);
            return h.Fake.Place(x, y, z);
        }
        return new SurfaceRecord(false, new Xyz(0, 0, 0), [], [At(s0, a0, z1), At(s0, a1, z1), At(s1, a0, z0), At(s1, a1, z0), At(s1, a0, z1), At(s1, a1, z1)]);
    }

    [Fact]
    public void Rounded_nosings_and_their_returns_read_as_the_treads_fronts()
    {
        // each tread of house 2 given a rounded nosing (a curved face from its riser line 1/2 in back, 1 in down, its points
        // only at the tread's ends) and a return past each end: read as the stair drawn with components
        var want = Flight(Read(FakeHouse.Draw(Two)), "run-s1")!["nosings"];
        var house = FakeHouse.Draw(Two);
        var st = house.StairDrawing("s1");
        double b = D(st["base"]), r = D(st["riser"]), t = D(st["tread"]), w = D(st["width"]);
        var n = st["risers"]!.GetValue<int>();
        // each tread's flat block 1/2 in behind its riser line: only its rounded nosing reaches the line, and that curved
        // face's points lie at the tread's ends alone (review round 1: without them the front reads 1/2 in behind)
        var faces = new List<SurfaceRecord>();
        for (var k = 1; k < n; k++)
        {
            double s = (k - 1) * t, z = b + k * r;
            faces.AddRange(house.StairBox(st, s + 0.5 / 12, k * t, -w / 2, w / 2, z - 1.0 / 12, z));
            faces.Add(Curved(house, st, s, s + 0.5 / 12, -w / 2, w / 2, z - 1.0 / 12, z));
            faces.Add(Curved(house, st, s, s + t, -w / 2 - 0.5 / 12, -w / 2, z - 1.0 / 12, z));
            faces.Add(Curved(house, st, s, s + t, w / 2, w / 2 + 0.5 / 12, z - 1.0 / 12, z));
        }
        faces.AddRange(house.StairBox(st, (n - 1) * t + 1.0 / 12, (n - 1) * t + 1.5 / 12, -w / 2, w / 2, b + (n - 1) * r, b + n * r - 3.0 / 12));
        var id = Sketch(house, "s1", run => run with { Faces = faces });
        house.Stairs[Index(house, id)] = house.Stairs[Index(house, id)] with { NosingLength = 1.0 / 12 };
        var read = Read(house);
        Same(want, Flight(read, id)!["nosings"], "nosings");
        Assert.NotNull(Flight(read, id)!["sides"]);
        // a curved face under the treads spanning two of them (a carriage's rounded edge, no point over the tread above
        // it): under the walking surface, let be (Linwood's rounded landing edges, Revit 2027.4)
        house = FakeHouse.Draw(Two);
        id = Sketch(house, "s1", run => run with { Faces = [.. run.Faces!, Curved(house, st, t + 0.1, 3 * t - 0.1, -0.5, 0.5, b + r - 0.5, b + r)] });
        Same(want, Flight(Read(house), id)!["nosings"], "nosings under a carriage");
        // a curved face over the treads anywhere else (3 in over tread 3's top): not read exactly, nothing read
        house = FakeHouse.Draw(Two);
        id = Sketch(house, "s1", run => run with { Faces = [.. run.Faces!, Curved(house, st, 2 * t + 0.2, 2 * t + 0.4, -0.5, 0.5, b + 3 * r + 0.25, b + 3 * r + 0.3)] });
        read = Read(house);
        Assert.Null(Flight(read, id)!["nosings"]);
        Assert.Contains("a curved face of the sketched stair's own geometry stands over its treads", Note(read, id, "nosings"));
    }

    [Fact]
    public void A_front_off_its_riser_line_at_either_end_is_never_read()
    {
        // review round 2: a rounded nosing whose points lie 1/2 in behind the line (its tip unseen), and a tread whose
        // front is on the line at its right end but 1 in back at its left: neither read on the line
        var house = FakeHouse.Draw(Two);
        var st = house.StairDrawing("s1");
        double b = D(st["base"]), r = D(st["riser"]), t = D(st["tread"]), w = D(st["width"]);
        var n = st["risers"]!.GetValue<int>();
        var faces = new List<SurfaceRecord>();
        for (var k = 1; k < n; k++)
        {
            double s = (k - 1) * t, z = b + k * r;
            faces.AddRange(house.StairBox(st, s + 1.0 / 12, k * t, -w / 2, w / 2, z - 1.0 / 12, z));
            faces.Add(Curved(house, st, s + 0.5 / 12, s + 1.0 / 12, -w / 2, w / 2, z - 1.0 / 12, z));
        }
        var id = Sketch(house, "s1", run => run with { Faces = faces });
        house.Stairs[Index(house, id)] = house.Stairs[Index(house, id)] with { NosingLength = 1.0 / 12 };
        var read = Read(house);
        Assert.Null(Flight(read, id)!["nosings"]);
        Assert.Contains("tread 1's front is drawn 0.5 in behind its riser line", Note(read, id, "nosings"));
        // tread 3 recessed 1 in at its left end only, a nosing length of 1 in (its tops still cover from the riser's face,
        // so only the front's two ends tell: review round 3)
        house = FakeHouse.Draw(Two);
        id = Sketch(house, "s1", run => run with
        {
            Faces = [.. run.Faces!.Where(f => !f.Points.All(p => p.Z >= b + 3 * r - 1.0 / 12 - 1e-9 && p.Z <= b + 3 * r + 1e-9)),     // all but tread 3
                     .. house.StairBox(st, 2 * t, 3 * t, -w / 2, 0, b + 3 * r - 1.0 / 12, b + 3 * r),
                     .. house.StairBox(st, 2 * t + 1.0 / 12, 3 * t, 0, w / 2, b + 3 * r - 1.0 / 12, b + 3 * r)],
        });
        house.Stairs[Index(house, id)] = house.Stairs[Index(house, id)] with { NosingLength = 1.0 / 12 };
        read = Read(house);
        Assert.Null(Flight(read, id)!["nosings"]);
        Assert.Contains("tread 3's front is drawn 1 in behind its riser line", Note(read, id, "nosings"));
        // a lip of its own in the middle of tread 3, 1 in ahead of its line and under the line of nosings: not read
        house = FakeHouse.Draw(Two);
        id = Sketch(house, "s1", run => run with
        {
            Faces = [.. run.Faces!, .. house.StairBox(st, 2 * t - 1.0 / 12, 2 * t, -0.5, 0.5, b + 3 * r - 1.0 / 12, b + 3 * r - 0.75 / 12)],
        });
        read = Read(house);
        Assert.Null(Flight(read, id)!["nosings"]);
        Assert.Contains("tread 3's front is drawn 1 in in front of its riser line", Note(read, id, "nosings"));
    }

    [Fact]
    public void Its_own_geometry_standing_on_a_tread_is_never_read_but_a_stringer_housing_the_treads_is_let_be()
    {
        // a block of its own 2 in high on the middle of tread 5, under the line of nosings: a step the flight doesn't
        // count (a component run's extra tread top refuses so too: review round 3)
        var house = FakeHouse.Draw(Two);
        var st = house.StairDrawing("s1");
        double b = D(st["base"]), r = D(st["riser"]), t = D(st["tread"]), w = D(st["width"]);
        var id = Sketch(house, "s1", run => run with
        {
            Faces = [.. run.Faces!, .. house.StairBox(st, 4 * t + 0.4, 4 * t + 0.7, -0.5, 0.5, b + 5 * r, b + 5 * r + 2.0 / 12)],
        });
        var read = Read(house);
        Assert.Null(Flight(read, id)!["nosings"]);
        Assert.Contains("stands on its treads", Note(read, id, "nosings"));
        // the same 3 in high within 3/4 in of its left tread ends (a stringer housing the treads, under the line): let be
        house = FakeHouse.Draw(Two);
        id = Sketch(house, "s1", run => run with
        {
            Faces = [.. run.Faces!, .. house.StairBox(st, 4 * t + 0.5, 4 * t + 0.8, w / 2 - 0.75 / 12, w / 2, b + 5 * r, b + 5 * r + 3.0 / 12)],
        });
        Assert.NotNull(Flight(Read(house), id)!["nosings"]);
    }

    // ---- two runs and a landing ---------------------------------------------------------------------------

    /// <summary>House 2's stair redrawn as two runs on one line with a 3 ft landing between, 8 risers each: the first
    /// run's treads, the landing at 8 risers up, the second run's treads, the floor at the head past its last riser.</summary>
    private static (FakeHouse House, string Id) TwoRuns(double landingTop = 0, double nosing = 0, int risers2 = 8)
    {
        var house = FakeHouse.Draw(Two);
        var st = house.StairDrawing("s1");
        double b = D(st["base"]), r = D(st["riser"]), t = D(st["tread"]), w = D(st["width"]);
        const double L = 3.0;
        var faces = new List<SurfaceRecord>();
        for (var k = 1; k < 8; k++)
            faces.AddRange(house.StairBox(st, (k - 1) * t, k * t, -w / 2, w / 2, b + k * r - 1.0 / 12, b + k * r));
        var land = 7 * t;
        faces.AddRange(house.StairBox(st, land + nosing, land + L, -w / 2, w / 2, b + 8 * r - 1.0 / 12 + landingTop, b + 8 * r + landingTop));
        for (var k = 1; k < risers2; k++)
            faces.AddRange(house.StairBox(st, land + L + (k - 1) * t, land + L + k * t, -w / 2, w / 2, b + (8 + k) * r - 1.0 / 12, b + (8 + k) * r));
        var end = land + L + (risers2 - 1) * t;
        Xyz At(double s, double a)
        {
            var (x, y) = FakeHouse.StairAt(st, s, a);
            return house.Fake.Place(x, y, b);
        }
        var id = Sketch(house, "s1", run => run with
        {
            Faces = faces, RisersNumber = 8 + risers2, TopElevation = (8 + risers2) * r,
            Near = [.. run.Near!.Where(e => e.UniqueId == "foot-s1"),
                    FakeHouse.Boxed(new NearbyElement("top-floor", "OST_Floors", "Floor at the head", Faces: house.StairBox(st, end, end + 3, -w / 2 - 1, w / 2 + 1, b + (8 + risers2) * r - 1, b + (8 + risers2) * r)))],
        }, sketch: _ =>
        {
            var lines = new List<SketchLine>
            {
                new(SketchLine.Run, At(0, 0), At(land, 0)),
                new(SketchLine.Landing, At(land, 0), At(land + L, 0)),
                new(SketchLine.Run, At(land + L, 0), At(end, 0)),
            };
            for (var k = 0; k < 8; k++)
                lines.Add(new(SketchLine.Riser, At(k * t, -w / 2), At(k * t, w / 2)));
            for (var k = 0; k < risers2; k++)
                lines.Add(new(SketchLine.Riser, At(land + L + k * t, -w / 2), At(land + L + k * t, w / 2)));
            return lines;
        });
        house.Stairs[Index(house, id)] = house.Stairs[Index(house, id)] with { NosingLength = nosing };
        return (house, id);
    }

    [Fact]
    public void A_sketched_stair_with_a_landing_is_read_as_one_flight_per_run()
    {
        var (house, id) = TwoRuns();
        var read = Read(house);
        var one = Flight(read, id + ":run1")!;
        var two = Flight(read, id + ":run2")!;
        Assert.Null(Flight(read, id));
        Assert.Equal("Main stair (run 1 of 2)", one["name"]!.GetValue<string>());
        // run 1: its floor at the foot, 7 treads, its head the landing at 8 risers (5 ft)
        Assert.Equal(0.0, D(one["bottom_elevation"]), 9);
        var n1 = one["nosings"]!.AsArray();
        Assert.Equal(8, n1.Count);
        Assert.Equal(5.0, D(n1[7]![0]![2]), 9);
        // run 2: its foot the landing (5 ft), 7 treads, its head the floor at 10 ft
        Assert.Equal(5.0, D(two["bottom_elevation"]), 9);
        var n2 = two["nosings"]!.AsArray();
        Assert.Equal(8, n2.Count);
        Assert.Equal(5.625, D(n2[0]![0]![2]), 9);
        Assert.Equal(10.0, D(n2[7]![0]![2]), 9);
        Assert.Equal(3.0 + 7 * D(house.StairDrawing("s1")["tread"]), D(n2[0]![0]![0]) - D(n1[0]![0]![0]), 9);   // 3 ft landing between
        // its footprint is one stair: both flights the same element's, no blocker
        Assert.Empty(read.StairsNotRead);
    }

    [Fact]
    public void A_landing_not_drawn_at_its_riser_height_reads_neither_run()
    {
        // the landing drawn 1 in high: the geometry disagrees with Revit's risers at the head of run 1 and the foot of run 2
        var (house, id) = TwoRuns(landingTop: 1.0 / 12);
        var read = Read(house);
        var flight = Flight(read, id)!;
        Assert.Null(flight["nosings"]);
        Assert.Contains("its own landing's top isn't drawn at its head's height", Note(read, id, "nosings"));
    }

    [Fact]
    public void Runs_that_dont_chain_through_their_landings_arent_read()
    {
        var (house, id) = TwoRuns();
        var i = Index(house, id);
        house.Stairs[i] = house.Stairs[i] with { SketchLines = house.Stairs[i].SketchLines!.Where(l => l.Kind != SketchLine.Landing).ToList() };
        var read = Read(house);
        Assert.Contains("runs don't chain from its foot to its head", Note(read, id, "nosings"));
    }

    // ---- what isn't read exactly, or doesn't agree with Revit's numbers or its geometry: never guessed ----------

    public static TheoryData<string, string> Unread() => new()
    {
        { "geometry", "whose geometry couldn't be read exactly" },
        { "risers", "actual number of risers, riser height or tread depth couldn't be read" },
        { "sketch", "whose sketch or nosing length couldn't be read" },
        { "too high", "(more or fewer risers sketched than its levels call for)" },
        { "riser count", "its sketch has 15 riser lines, but Revit counts 16 risers" },
        { "curved", "a curved line in its sketch" },
        { "winder", "crosses no run line square to it" },
        { "tapered", "narrows or widens along it" },
        { "tread depth", "but Revit's actual tread depth is" },
        { "no run", "no run line to tell which way it rises" },
        { "reversed", "tread 1's front is drawn nowhere near its riser line" },
        { "treads high", "its own geometry has no flat top at tread 1's height" },
    };

    [Theory]
    [MemberData(nameof(Unread))]
    public void What_a_sketched_stair_doesnt_show_for_certain_leaves_its_fields_out(string what, string words)
    {
        var house = FakeHouse.Draw(Two);
        var id = Sketch(house, "s1", run => what switch
        {
            "geometry" => run with { Faces = null, GeometryFailed = true },
            "risers" => run with { RisersNumber = null },
            "too high" => run with { TopElevation = run.TopElevation + 0.5 },
            "treads high" => run with { Faces = run.Faces!.Select(f => f with { Points = f.Points.Select(p => p + new Xyz(0, 0, 1.0 / 12)).ToList(),
                Loops = f.Loops.Select(l => (IReadOnlyList<LoopCurve>)l.Select(c => c with { Start = c.Start + new Xyz(0, 0, 1.0 / 12) }).ToList()).ToList() }).ToList() },
            _ => run,
        }, sketch: lines => what switch
        {
            "riser count" => [.. lines.Where(l => l.Kind != SketchLine.Riser), .. lines.Where(l => l.Kind == SketchLine.Riser).Skip(1)],
            "curved" => [.. lines.Select((l, k) => k == 0 ? l with { IsLine = false } : l)],
            "winder" => [.. lines.Select((l, k) => l.Kind == SketchLine.Riser && k == 5 ? l with { End = l.End + new Xyz(0.5, 0.5, 0) } : l)],
            "tapered" => [.. lines.Select((l, k) => l.Kind == SketchLine.Riser && k == 5 ? l with { End = l.End + 0.1 * (l.End - l.Start) } : l)],
            "no run" => [.. lines.Where(l => l.Kind != SketchLine.Run)],
            "reversed" => [.. lines.Select(l => l.Kind == SketchLine.Run ? l with { Start = l.End, End = l.Start } : l)],
            _ => lines,
        });
        var i = Index(house, id);
        house.Stairs[i] = what switch
        {
            "sketch" => house.Stairs[i] with { SketchLines = null },
            "tread depth" => house.Stairs[i] with { ActualTreadDepth = house.Stairs[i].ActualTreadDepth + 1.0 / 12 },
            _ => house.Stairs[i],
        };
        var read = Read(house);
        var flight = Flight(read, id)!;                                         // still sent: a stair Gordium knows
        foreach (var field in new[] { "spiral", "bottom_elevation", "nosings", "sides", "handrails", "overhead" })
        {
            Assert.Null(flight[field]);
            Assert.Contains(words, Note(read, id, field));
        }
        Assert.Contains(InteriorTests.Problems(house, read), p => p.Contains("s1 stair_riser_height not measured"));
        Assert.Empty(read.StairsNotRead);                                       // and it stops no other stair being read
    }

    // ---- its own stringers --------------------------------------------------------------------------------

    [Fact]
    public void Its_own_geometry_rising_over_its_treads_leaves_the_flight_unread()
    {
        // a stringer sketched with it standing 2 in inside its right tread ends, 3 in over the nosings: in its width
        var house = FakeHouse.Draw(Two);
        var st = house.StairDrawing("s1");
        double r = D(st["riser"]), t = D(st["tread"]), w = D(st["width"]);
        var id = Sketch(house, "s1", run => run with
        {
            Faces = [.. run.Faces!, .. house.StairBox(st, 2 * t, 3 * t, -w / 2, -w / 2 + 2.0 / 12, 3 * r - 1.0 / 12, 3 * r + 0.25)],
        });
        var read = Read(house);
        Assert.Null(Flight(read, id)!["nosings"]);
        Assert.Contains("rises 3 in over its line of nosings over its treads", Note(read, id, "overhead"));
    }

    [Fact]
    public void Its_own_stringer_beside_its_treads_is_judged_as_a_support()
    {
        // 1 1/2 in outside its right tread ends: 6 in over the nosings, the side read (a support under 34 in); 36 in, not
        var house = FakeHouse.Draw(Two);
        var st = house.StairDrawing("s1");
        double r = D(st["riser"]), t = D(st["tread"]), w = D(st["width"]);
        var id = Sketch(house, "s1", run => run with
        {
            Faces = [.. run.Faces!, .. house.StairBox(st, 2 * t, 3 * t, -w / 2 - 1.5 / 12, -w / 2, 3 * r - 1.0 / 12, 3 * r + 0.5)],
        });
        var read = Read(house);
        Assert.NotNull(Flight(read, id)!["nosings"]);
        Assert.NotNull(Flight(read, id)!["sides"]);
        house = FakeHouse.Draw(Two);
        id = Sketch(house, "s1", run => run with
        {
            Faces = [.. run.Faces!, .. house.StairBox(st, 2 * t, 3 * t, -w / 2 - 1.5 / 12, -w / 2, 3 * r - 1.0 / 12, 3 * r + 3)],
        });
        read = Read(house);
        Assert.NotNull(Flight(read, id)!["nosings"]);
        Assert.Null(Flight(read, id)!["sides"]);
        Assert.Contains("beside its treads on the right", Note(read, id, "sides"));
    }

    [Fact]
    public void A_sketched_stair_repeated_up_the_building_stops_the_stairs_as_a_multistory_one_does()
    {
        // its copies on the levels between aren't read: the list isn't sent as every stair (review round 1)
        var house = FakeHouse.Draw(Two);
        var id = Sketch(house, "s1");
        house.Stairs[Index(house, id)] = house.Stairs[Index(house, id)] with { MultistoryTopLevel = "Level 3" };
        var read = Read(house);
        Assert.Null(read.Interior["stairs"]);
        Assert.Contains(read.StairsNotRead, w => w.Contains("repeated up to Level 3 (its Multistory Top Level)"));
    }

    [Fact]
    public void A_runs_rows_name_the_stair_element_it_is_one_run_of()
    {
        // a row about run 2 of a sketched stair selects and labels the stair itself in Revit (review round 1, finding 4)
        using var doc = System.Text.Json.JsonDocument.Parse("{\"part\": {\"id\": \"abc-123-0001:run2\"}}");
        Assert.Equal(["abc-123-0001"], ResultText.Elements(doc.RootElement));
        Assert.Equal("abc-123-0001", StairReader.ElementOf("abc-123-0001"));
        Assert.Equal("abc:runway", StairReader.ElementOf("abc:runway"));
    }

    [Fact]
    public void A_row_about_a_part_that_names_no_element_has_no_element_to_show()
    {
        // the escape openings the model may leave out (GOD-214 live eval): no "Show in model" on its row
        using var none = System.Text.Json.JsonDocument.Parse(
            "{\"part\": {\"id\": \"escape openings the model may leave out\", \"no_element\": true}}");
        Assert.Empty(ResultText.Elements(none.RootElement));
        using var some = System.Text.Json.JsonDocument.Parse("{\"part\": {\"id\": \"abc-123\", \"no_element\": false}}");
        Assert.Equal(["abc-123"], ResultText.Elements(some.RootElement));
    }

    [Fact]
    public void A_finish_floor_laid_on_its_own_landing_leaves_the_run_below_unread()
    {
        // a floor 1 in thick laid over the landing between the runs: run 1's last riser rises to it, 1 in taller than
        // Revit's; never read as the landing's own top (review round 1, finding 1)
        var (house, id) = TwoRuns();
        var st = house.StairDrawing("s1");
        double r = D(st["riser"]), t = D(st["tread"]), w = D(st["width"]);
        var i = Index(house, id);
        var run = house.Stairs[i].Runs[0];
        house.Stairs[i] = house.Stairs[i] with
        {
            Runs = [run with { Near = [.. run.Near!, FakeHouse.Boxed(new NearbyElement("finish", "OST_Floors", "Finish",
                Faces: house.StairBox(st, 7 * t, 7 * t + 3, -w / 2, w / 2, 8 * r, 8 * r + 1.0 / 12)))] }],
        };
        var read = Read(house);
        Assert.Null(Flight(read, id + ":run1")!["nosings"]);
        Assert.Contains("different heights", Note(read, id + ":run1", "nosings"));
        Assert.Null(Flight(read, id + ":run2")!["bottom_elevation"]);
    }

    [Fact]
    public void Its_own_geometry_in_front_of_its_first_riser_is_judged_as_anything_there_is()
    {
        // a block of its own 4 in high on the floor 2 ft in front of its first riser (a step sketched with it): a riser
        // the flight doesn't count, never read (review round 1, finding 5); 3 ft in front and 2 ft high, within the
        // farthest the headroom past the bottom riser can reach (here 3 ft 1 in: review round 2): higher than the first
        // tread over its width, not read either
        foreach (var (s0, s1, top, words) in new[] { (-2.0, -1.5, 4.0 / 12, "stands on its landing in front of its first riser"),
                                                     (-3.05, -3.02, 2.0, "stands in front of its first riser higher than its first tread") })
        {
            var house = FakeHouse.Draw(Two);
            var st = house.StairDrawing("s1");
            var w = D(st["width"]);
            var id = Sketch(house, "s1", run => run with { Faces = [.. run.Faces!, .. house.StairBox(st, s0, s1, -w / 4, w / 4, 0, top)] });
            var read = Read(house);
            Assert.Null(Flight(read, id)!["nosings"]);
            Assert.Contains(read.Notes, n => n.Part == id && n.Why.Contains(words));
        }
        // 6 ft in front, beyond any headroom it has: none of the flight's (the room's obstruction, with the stair)
        var far = FakeHouse.Draw(Two);
        var fst = far.StairDrawing("s1");
        var fw = D(fst["width"]);
        var fid = Sketch(far, "s1", run => run with { Faces = [.. run.Faces!, .. far.StairBox(fst, -6.0, -5.5, -fw / 4, fw / 4, 0, 2.0)] });
        Assert.NotNull(Flight(Read(far), fid)!["nosings"]);
    }

    [Fact]
    public void A_rounded_landing_edge_off_its_riser_line_is_never_read()
    {
        // review round 2: the landing's edge a curved face whose points lie on the riser's face, 1 in behind the line (its
        // tip forward of them, unseen): its edge isn't read there, run 1 not read
        var (house, id) = TwoRuns(nosing: 1.0 / 12);
        var st = house.StairDrawing("s1");
        double r = D(st["riser"]), t = D(st["tread"]), w = D(st["width"]);
        var i = Index(house, id);
        var run = house.Stairs[i].Runs[0];
        house.Stairs[i] = house.Stairs[i] with
        {
            Runs = [run with { Faces = [.. run.Faces!, Curved(house, st, 7 * t + 1.0 / 12, 7 * t + 1.5 / 12, -w / 2, w / 2, 8 * r - 1.0 / 12, 8 * r)] }],
        };
        var read = Read(house);
        Assert.Contains("its own landing's edge isn't drawn on its last riser line or the riser's face", Note(read, id, "nosings"));
    }

    [Fact]
    public void A_landings_edge_on_its_risers_face_is_read_there()
    {
        // the two-run stair with a 1 in nosing length: its treads' fronts on their riser lines, the landing's edge on the
        // last riser's face 1 in behind the line (no nosing of its own): run 1's head there, its last tread 1 in deeper
        var (house, id) = TwoRuns(nosing: 1.0 / 12);
        var read = Read(house);
        var one = Flight(read, id + ":run1")!["nosings"]!.AsArray();
        var t = D(house.StairDrawing("s1")["tread"]);
        Assert.Equal(7 * t + 1.0 / 12, D(one[7]![0]![0]) - D(one[0]![0]![0]), 9);
        Assert.Equal(t, D(one[1]![0]![0]) - D(one[0]![0]![0]), 9);
    }

    [Fact]
    public void Review_round_4_pins()
    {
        var house = FakeHouse.Draw(Two);
        var st = house.StairDrawing("s1");
        double b = D(st["base"]), r = D(st["riser"]), t = D(st["tread"]), w = D(st["width"]);
        // 1: a block of its own across the whole of tread 5, 2 in high, under the line: a step, never let be as a stringer
        var id = Sketch(house, "s1", run => run with
        {
            Faces = [.. run.Faces!, .. house.StairBox(st, 4 * t + 0.4, 4 * t + 0.7, -w / 2, w / 2, b + 5 * r, b + 5 * r + 2.0 / 12)],
        });
        var read = Read(house);
        Assert.Null(Flight(read, id)!["nosings"]);
        Assert.Contains("stands on its treads", Note(read, id, "nosings"));
        // 3: a stringer of its own housing the treads 3/4 in inside their left ends, over every tread under the line: each
        // nosing's left end is the stringer's inner face (the width at the treads read to it)
        house = FakeHouse.Draw(Two);
        var n = st["risers"]!.GetValue<int>();
        var stringer = new List<SurfaceRecord>();
        for (var k = 1; k < n; k++)
            stringer.AddRange(house.StairBox(st, (k - 1) * t + 0.5, k * t, w / 2 - 0.75 / 12, w / 2, b + k * r, b + k * r + 3.0 / 12));
        id = Sketch(house, "s1", run => run with { Faces = [.. run.Faces!, .. stringer] });
        var nosings = Flight(Read(house), id)!["nosings"]!.AsArray();
        var (_, yLeft) = FakeHouse.StairAt(st, 0, w / 2 - 0.75 / 12);
        Assert.All(nosings, ns => Assert.Equal(yLeft, D(ns![1]![1]), 9));
        // 4: the same stringer standing 3 in in front of each nosing, 4 1/2 in over the tread below (under the line, in the
        // next tread's front window): a stringer, never read as that tread's front (verify pass of round 4)
        house = FakeHouse.Draw(Two);
        stringer = [];
        for (var k = 1; k < n - 1; k++)
            stringer.AddRange(house.StairBox(st, k * t - 0.25, k * t, w / 2 - 0.75 / 12, w / 2, b + k * r, b + k * r + 4.5 / 12));
        id = Sketch(house, "s1", run => run with { Faces = [.. run.Faces!, .. stringer] });
        Assert.NotNull(Flight(Read(house), id)!["nosings"]);
        // 6: a front recessed 1 in at one end, behind its riser's face (no nosing length): nowhere near its line
        house = FakeHouse.Draw(Two);
        id = Sketch(house, "s1", run => run with
        {
            Faces = [.. run.Faces!.Where(f => !f.Points.All(p => p.Z >= b + 3 * r - 1.0 / 12 - 1e-9 && p.Z <= b + 3 * r + 1e-9)),
                     .. house.StairBox(st, 2 * t, 3 * t, -w / 2, 0, b + 3 * r - 1.0 / 12, b + 3 * r),
                     .. house.StairBox(st, 2 * t + 1.0 / 12, 3 * t, 0, w / 2, b + 3 * r - 1.0 / 12, b + 3 * r)],
        });
        Assert.Contains("tread 3's front is drawn nowhere near its riser line", Note(Read(house), id, "nosings"));
    }

    [Fact]
    public void A_landing_edge_ahead_of_its_line_across_its_width_is_never_read()
    {
        // review round 4: a lip at the landing's height in the middle of its edge, 1 in ahead of the last riser line
        var (house, id) = TwoRuns();
        var st = house.StairDrawing("s1");
        double r = D(st["riser"]), t = D(st["tread"]);
        var i = Index(house, id);
        var run = house.Stairs[i].Runs[0];
        house.Stairs[i] = house.Stairs[i] with
        {
            Runs = [run with { Faces = [.. run.Faces!, .. house.StairBox(st, 7 * t - 1.0 / 12, 7 * t, -0.5, 0.5, 8 * r - 1.0 / 12, 8 * r - 0.5 / 12)] }],
        };
        Assert.Contains("its own landing's edge isn't drawn on its last riser line", Note(Read(house), id, "nosings"));
    }

    // ---- exactly 1/16 in ahead of a nosing: the lower step's, in every judge alike (review round 5) ------------

    /// <summary>1/16 in, the reader's tolerance, as placed ahead of a line here (ft): exactly, to within floating-point
    /// noise, on the side a plain comparison would take as on the line (a ten-billionth of a foot short of it; drawn
    /// exactly, the point's s, back from the plan, can fall either side of it, and a hair ahead its edges cross the cut
    /// and are judged there anyway).</summary>
    private const double SixteenthAhead = 1.0 / 192 - 1e-10;

    /// <summary>House 2's stair sketched, tread 3 (its nosing on the riser line at 2 treads up) replaced by
    /// <paramref name="tread"/>'s faces: the rest of its own geometry as drawn.</summary>
    private static (InteriorReadResult Read, string Id) TreadThree(Func<FakeHouse, JsonObject, IEnumerable<SurfaceRecord>> tread)
    {
        var house = FakeHouse.Draw(Two);
        var st = house.StairDrawing("s1");
        double b = D(st["base"]), r = D(st["riser"]);
        var id = Sketch(house, "s1", run => run with
        {
            Faces = [.. run.Faces!.Where(f => !f.Points.All(p => p.Z >= b + 3 * r - 1.0 / 12 - 1e-9 && p.Z <= b + 3 * r + 1e-9)), .. tread(house, st)],
        });
        return (Read(house), id);
    }

    [Fact]
    public void A_tread_front_drawn_exactly_a_sixteenth_ahead_of_its_line_is_never_read()
    {
        // tread 3 drawn from 1/16 in ahead of its riser line, flat: its front isn't on its line (FrontOf), never read on
        // it and then refused as standing on the tread below (OverWalked, as the line's peers judged it before round 5)
        var (read, id) = TreadThree((h, st) =>
        {
            double b = D(st["base"]), r = D(st["riser"]), t = D(st["tread"]), w = D(st["width"]);
            return h.StairBox(st, 2 * t - SixteenthAhead, 3 * t, -w / 2, w / 2, b + 3 * r - 1.0 / 12, b + 3 * r);
        });
        Assert.Null(Flight(read, id)!["nosings"]);
        Assert.Matches(@"tread 3's front is drawn 0\.06\d* in in front of its riser line", Note(read, id, "nosings"));
        // the same with a rounded nosing whose tip is there: not on its line either (never read on it and then refused as
        // a curved face over the tread below: Walked)
        (read, id) = TreadThree((h, st) =>
        {
            double b = D(st["base"]), r = D(st["riser"]), t = D(st["tread"]), w = D(st["width"]);
            return [.. h.StairBox(st, 2 * t + 0.5 / 12, 3 * t, -w / 2, w / 2, b + 3 * r - 1.0 / 12, b + 3 * r),
                    Curved(h, st, 2 * t - SixteenthAhead, 2 * t + 0.5 / 12, -w / 2, w / 2, b + 3 * r - 1.0 / 12, b + 3 * r)];
        });
        Assert.Null(Flight(read, id)!["nosings"]);
        Assert.Matches(@"tread 3's front is drawn 0\.06\d* in in front of its riser line", Note(read, id, "nosings"));
        // the landing's edge drawn 1/16 in ahead of the last riser line across its width: not on its line
        Assert.Contains("its own landing's edge isn't drawn on its last riser line", Landing((h, two, b2, r2, t2, w2) =>
            h.StairBox(two, 7 * t2 - SixteenthAhead, 7 * t2, -w2 / 2, w2 / 2, b2 + 8 * r2 - 1.0 / 12, b2 + 8 * r2)));
        // only in the middle of its width, on the line at both ends: across it, not on its line either (NotAhead: review
        // round 6)
        Assert.Contains("its own landing's edge isn't drawn on its last riser line", Landing((h, two, b2, r2, t2, w2) =>
            h.StairBox(two, 7 * t2 - SixteenthAhead, 7 * t2, -0.5, 0.5, b2 + 8 * r2 - 1.0 / 12, b2 + 8 * r2)));
        // only at its right end, a rounded edge's point there on the tread's end (in that end's band alone, none across
        // it), the rest of the face on the line and reaching past a stringer's 1 1/2 in: that end isn't on its line (On:
        // review round 6)
        Assert.Contains("its own landing's edge isn't drawn on its last riser line", Landing((h, two, b2, r2, t2, w2) =>
        {
            Xyz At(double s, double a, double z)
            {
                var (x, y) = FakeHouse.StairAt(two, s, a);
                return h.Fake.Place(x, y, z);
            }
            double top = b2 + 8 * r2, line = 7 * t2;
            return [new SurfaceRecord(false, new Xyz(0, 0, 0), [],
                [At(line - SixteenthAhead, -w2 / 2, top), At(line, -w2 / 2, top - 1.0 / 12), At(line, -w2 / 2 + 0.5, top), At(line, -w2 / 2 + 0.5, top - 1.0 / 12)])];
        }));
        // a lip in the middle of its width 0.55 ft ahead of the line, past the front's 6 in window, at the landing's
        // height: over the line of nosings, refused by the run's own reading (review round 7)
        Assert.Contains("over its line of nosings", Landing((h, two, b2, r2, t2, w2) =>
            h.StairBox(two, 7 * t2 - 0.6, 7 * t2 - 0.55, -0.5, 0.5, b2 + 8 * r2 - 1.0 / 12, b2 + 8 * r2)));
    }

    /// <summary>Why <see cref="TwoRuns"/>' stair, with <paramref name="faces"/> added to its own geometry (given the
    /// house, the stair's drawing, and its base, riser, tread and width), isn't read: the stair's note when its sketch
    /// refuses (filed under its id), else its first run's when that flight's own geometry refuses (filed under
    /// <c>id:run1</c>: SketchedOwn), else null (review round 7).</summary>
    private static string? Landing(Func<FakeHouse, JsonObject, double, double, double, double, IEnumerable<SurfaceRecord>> faces)
    {
        var (house, id) = TwoRuns();
        var st = house.StairDrawing("s1");
        var i = Index(house, id);
        var run = house.Stairs[i].Runs[0];
        house.Stairs[i] = house.Stairs[i] with
        {
            Runs = [run with { Faces = [.. run.Faces!, .. faces(house, st, D(st["base"]), D(st["riser"]), D(st["tread"]), D(st["width"]))] }],
        };
        var read = Read(house);
        return Note(read, id, "nosings") ?? Note(read, id + ":run1", "nosings");
    }

    [Fact]
    public void A_block_whose_front_is_exactly_a_sixteenth_ahead_of_a_nosing_stands_on_the_tread_below()
    {
        // a flat block on tread 4, its front exactly 1/16 in ahead of tread 5's nosing, reaching back under tread 5, its
        // top 3 in over tread 4 (under tread 5's front window, 3 3/4 in, so only OverWalked judges it): it stands on
        // tread 4, never let be as under tread 5
        var house = FakeHouse.Draw(Two);
        var st = house.StairDrawing("s1");
        double b = D(st["base"]), r = D(st["riser"]), t = D(st["tread"]);
        var id = Sketch(house, "s1", run => run with
        {
            Faces = [.. run.Faces!, .. house.StairBox(st, 4 * t - SixteenthAhead, 4 * t + 0.3, -0.5, 0.5, b + 4 * r, b + 4 * r + 3.0 / 12)],
        });
        var read = Read(house);
        Assert.Null(Flight(read, id)!["nosings"]);
        Assert.Contains("stands on its treads", Note(read, id, "nosings"));
        // 4 in over tread 4: in tread 5's front window too, refused there or as standing on tread 4, never read
        house = FakeHouse.Draw(Two);
        id = Sketch(house, "s1", run => run with
        {
            Faces = [.. run.Faces!, .. house.StairBox(st, 4 * t - SixteenthAhead, 4 * t + 0.3, -0.5, 0.5, b + 4 * r, b + 4 * r + 4.0 / 12)],
        });
        Assert.Null(Flight(Read(house), id)!["nosings"]);
    }

    [Fact]
    public void A_curved_face_exactly_a_sixteenth_ahead_of_a_step_is_judged_over_the_step_below()
    {
        // a curved face of its own from exactly 1/16 in ahead of tread 3's nosing back under it, 1 to 2 in over tread 2
        // (under tread 3's front window): over tread 2, not under tread 3, so not let be (Walked)
        var house = FakeHouse.Draw(Two);
        var st = house.StairDrawing("s1");
        double b = D(st["base"]), r = D(st["riser"]), t = D(st["tread"]);
        var n = st["risers"]!.GetValue<int>();
        var id = Sketch(house, "s1", run => run with
        {
            Faces = [.. run.Faces!, Curved(house, st, 2 * t - SixteenthAhead, 2 * t + 0.3, -0.5, 0.5, b + 2 * r + 1.0 / 12, b + 2 * r + 2.0 / 12)],
        });
        var read = Read(house);
        Assert.Null(Flight(read, id)!["nosings"]);
        Assert.Contains("a curved face of the sketched stair's own geometry stands over its treads", Note(read, id, "nosings"));
        // and exactly 1/16 in ahead of the riser line at the head, 1 to 2 in over the last tread: over the last tread,
        // not under the head
        house = FakeHouse.Draw(Two);
        id = Sketch(house, "s1", run => run with
        {
            Faces = [.. run.Faces!, Curved(house, st, (n - 1) * t - SixteenthAhead, (n - 1) * t + 0.3, -0.5, 0.5, b + (n - 1) * r + 1.0 / 12, b + (n - 1) * r + 2.0 / 12)],
        });
        read = Read(house);
        Assert.Null(Flight(read, id)!["nosings"]);
        Assert.Contains("a curved face of the sketched stair's own geometry stands over its treads", Note(read, id, "nosings"));
    }

    [Fact]
    public void A_flight_of_one_tread_judges_its_own_geometry_in_front_however_far()
    {
        // review rounds 3 and 4: run 2 of two (2 risers, one tread) takes its first slope to the head, not yet read; its own
        // geometry 4 1/2 ft in front, over its width and higher than its first tread, is judged (a landing's depth and more)
        var (house, id) = TwoRuns(risers2: 2);
        var st = house.StairDrawing("s1");
        double r = D(st["riser"]), t = D(st["tread"]), w = D(st["width"]);
        var i = Index(house, id);
        var run = house.Stairs[i].Runs[0];
        var at2 = 7 * t + 3.0;                                              // run 2's first nosing
        house.Stairs[i] = house.Stairs[i] with
        {
            Runs = [run with { Faces = [.. run.Faces!, .. house.StairBox(st, at2 - 4.6, at2 - 4.4, -w / 4, w / 4, 9 * r + 0.1, 9 * r + 0.2)] }],
        };
        var read = Read(house);
        Assert.Contains("stands in front of its first riser higher than its first tread", Note(read, id + ":run2", "nosings"));
    }

    [Fact]
    public void A_stair_neither_made_of_components_nor_read_as_sketched_still_stops_the_stairs()
    {
        var house = FakeHouse.Draw(Two);
        var id = Sketch(house, "s1");
        house.Stairs[Index(house, id)] = house.Stairs[Index(house, id)] with { Sketched = false };
        var read = Read(house);
        Assert.Null(read.Interior["stairs"]);
        Assert.Contains(read.StairsNotRead, w => w.Contains("isn't made of runs and landings"));
    }

    [Fact]
    public void A_room_holding_a_sketched_stair_is_read_with_its_footprint_as_an_obstruction()
    {
        // StairRoomTests' room S, its stair a sketched one: the element is its own run, its footprint the room's obstruction
        var floor = new FakeFloor();
        var i = floor.RoomIndex("S");
        floor.Rooms[i] = floor.Rooms[i] with { Inside = [new("stair-1", "OST_Stairs", "Stair")] };
        List<(double X, double Y)> plan = [(3, 18), (7, 18), (7, 24), (3, 24)];
        floor.AddOver("S", new NearbyElement("stair-1", "OST_Stairs", "Stair", Faces: floor.Prism(plan, 0, 9)));
        var model = floor.Model();
        var stair = new StairRecord
        {
            UniqueId = "stair-1", Name = "Stair", Sketched = true, SketchLines = [], NosingLength = 0,
            Runs = [new RunRecord { UniqueId = "stair-1", Style = StairReader.LegacySketch, Faces = floor.Prism(plan, 0, 9) }],
        };
        var read = InteriorReader.Read(model with { Interior = model.Interior! with { Stairs = [stair], Railings = [] } });
        var s = FakeFloor.Part(read, "rooms", "S")!;
        Assert.NotNull(s["floor"]);
        Assert.Contains(s["obstructions"]!.AsArray(), o => o!["kind"]!.GetValue<string>() == "fixture");
        // drawn as a generic model instead: something unknown standing in it, its floor left out (as before)
        model = floor.Model();
        read = InteriorReader.Read(model with { Interior = model.Interior! with { Stairs = [], Railings = [] } });
        Assert.Null(FakeFloor.Part(read, "rooms", "S")!["floor"]);
    }
}
