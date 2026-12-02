using System.Text.Json.Nodes;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>A stair sketched the old way (Revit's legacy Stair by Sketch, the real permit models' 8 stairs: Revit's layer
/// gives a plain element in Stairs, its runs, landings and stringers one element's geometry, its numbers its own
/// parameters). It is read as one straight flight where its own geometry shows exactly one: the path from its tread
/// tops, every tread a rectangle square to it, the tread count Revit's risers less one, every riser and tread agreeing
/// with Revit's actual riser height and tread depth. Anything else is sent as a flight with every field left out and
/// its reason, never a guess; either way it is a stair Gordium knows, which no longer stops the others being read, and
/// whose footprint stands in its room.</summary>
public sealed class SketchStairTests
{
    private const string Two = "2_two_story_small_window";
    private const string Three = "3_tall_riser";

    private static InteriorReadResult Read(FakeHouse h) => InteriorReader.Read(h.Model());

    private static JsonObject? Flight(InteriorReadResult r, string runId) =>
        r.Interior["stairs"]?.AsArray().Select(x => x!.AsObject()).FirstOrDefault(x => x["id"]!.GetValue<string>() == runId);

    private static string? Note(InteriorReadResult r, string runId, string field) =>
        r.Notes.FirstOrDefault(n => n.Part == runId && n.Field == field)?.Why;

    /// <summary>House <paramref name="houseId"/>'s component stair redrawn as the add-in records a sketched one: the
    /// stair element is its own one run (one id), Revit's run style, path, tread count and riser ends not given (the
    /// reader works them out), nothing listed as its railings (a legacy stair lists none: its railings name it as their
    /// host), the element itself not among what is around it.</summary>
    internal static string Sketch(FakeHouse h, string houseId, Func<RunRecord, RunRecord>? change = null)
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
        h.Stairs[i] = s with { UniqueId = id, IsByComponent = false, Sketched = true, Railings = [], Runs = [change is null ? raw : change(raw)] };
        if (h.Railings is { } rails)
            for (var k = 0; k < rails.Count; k++)
                if (rails[k].Host == s.UniqueId || s.Railings.Contains(rails[k].UniqueId))
                    rails[k] = rails[k] with { Host = id };
        return id;
    }

    /// <summary>The same JSON, every number within a billionth (the flight's frame starts elsewhere along its path).</summary>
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
                var value = want.AsValue();
                if (value.TryGetValue<double>(out var d))
                    Assert.True(Math.Abs(d - got!.GetValue<double>()) < 1e-9, $"{where}: {d} != {got}");
                else
                    Assert.Equal(want.ToJsonString(), got!.ToJsonString());
                break;
        }
    }

    // ---- one straight flight: read as a component run is -----------------------------------------------------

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
            foreach (var field in new[] { "nosings", "bottom_elevation", "sides", "handrails", "overhead" })
                Same(component[field], flight[field], field);
            Assert.False(flight["spiral"]!.GetValue<bool>());
            Assert.True(read.Evidence["stairs"]![id]!["sketched"]!.GetValue<bool>());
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
    public void Its_handrail_is_read_by_the_railing_naming_it_as_host()
    {
        var house = FakeHouse.Draw(Two);
        var id = Sketch(house, "s1");
        var rail = Flight(Read(house), id)!["handrails"]!.AsArray().Single()!;
        Assert.Equal("right", rail["side"]!.GetValue<string>());
        Assert.Equal(3.5 / 12, rail["inner_edge"]![0]![1]!.GetValue<double>(), 9);
    }

    // ---- what isn't one straight flight, or doesn't agree with Revit's numbers: never guessed --------------------

    [Fact]
    public void A_sketched_stair_turning_at_a_landing_is_sent_with_every_field_left_out()
    {
        var house = FakeHouse.Draw(Two);
        var st = house.StairDrawing("s1");
        double b = st["base"]!.GetValue<double>(), r = st["riser"]!.GetValue<double>(), t = st["tread"]!.GetValue<double>(), w = st["width"]!.GetValue<double>();
        var n = st["risers"]!.GetValue<int>();
        // its upper treads 4 ft to the left of its lower: two flights side by side, a U turned at the top of the first
        var faces = new List<SurfaceRecord>();
        for (var k = 1; k < n; k++)
        {
            var shift = k > n / 2 ? 4.0 : 0.0;
            faces.AddRange(house.StairBox(st, (k - 1) * t, k * t, -w / 2 + shift, w / 2 + shift, b + k * r - 1.0 / 12, b + k * r));
        }
        var id = Sketch(house, "s1", run => run with { Faces = faces });
        var read = Read(house);
        var flight = Flight(read, id)!;                                         // still sent: a stair Gordium knows
        Assert.Null(flight["nosings"]);
        foreach (var field in new[] { "spiral", "bottom_elevation", "nosings", "sides", "handrails", "overhead" })
            Assert.Contains("don't lie along one straight line", Note(read, id, field));
        Assert.Contains(InteriorTests.Problems(house, read), p => p.Contains("s1 stair_riser_height not measured"));
        // and it doesn't stop the other stairs being read: no blocker
        Assert.Empty(read.StairsNotRead);
        Assert.DoesNotContain(StairReader.Blockers(house.Model()), w => w.Contains("isn't made of runs and landings"));
    }

    [Fact]
    public void Its_tread_tops_must_number_revits_risers_less_one()
    {
        var house = FakeHouse.Draw(Two);
        var id = Sketch(house, "s1", run => run with { RisersNumber = run.RisersNumber + 1 });
        var read = Read(house);
        Assert.Null(Flight(read, id)!["nosings"]);
        Assert.Contains("tread tops, but the run says it has", Note(read, id, "nosings"));
    }

    [Fact]
    public void Its_risers_must_agree_with_revits_actual_riser_height()
    {
        var house = FakeHouse.Draw(Two);
        var id = Sketch(house, "s1");
        var i = house.Stairs.FindIndex(s => s.UniqueId == id);
        house.Stairs[i] = house.Stairs[i] with { ActualRiserHeight = house.Stairs[i].ActualRiserHeight + 1.0 / 12 };
        var read = Read(house);
        Assert.Null(Flight(read, id)!["nosings"]);
        Assert.Contains("but the stair's Actual Riser Height is", Note(read, id, "nosings"));
        // and its top: a top level one riser too high leaves the top riser disagreeing
        house = FakeHouse.Draw(Two);
        id = Sketch(house, "s1", run => run with { TopElevation = run.TopElevation + 0.5 });
        read = Read(house);
        Assert.Null(Flight(read, id)!["nosings"]);
    }

    public static TheoryData<string, string> Unread() => new()
    {
        { "multistory", "repeated up to Level 3 (its Multistory Top Level)" },
        { "curved", "with a curved face" },
        { "geometry", "whose geometry couldn't be read exactly" },
        { "risers", "actual number of risers couldn't be read" },
        { "top", "base and top levels" },
        { "one tread", "its geometry shows 1 tread tops" },
    };

    [Theory]
    [MemberData(nameof(Unread))]
    public void What_a_sketched_stair_doesnt_show_for_certain_leaves_its_fields_out(string what, string words)
    {
        var house = FakeHouse.Draw(Two);
        var id = Sketch(house, "s1", run => what switch
        {
            "curved" => run with { Faces = [.. run.Faces!, new SurfaceRecord(false, new Xyz(0, 0, 0), [], [new Xyz(0, 0, 0)])] },
            "geometry" => run with { Faces = null, GeometryFailed = true },
            "risers" => run with { RisersNumber = null },
            "top" => run with { TopElevation = null },
            "one tread" => run with { Faces = run.Faces!.Where(f => f.Points.Max(p => p.Z) <= run.Faces!.SelectMany(g => g.Points).Min(p => p.Z) + 1.0 / 12 + 1e-9).ToList() },
            _ => run,
        });
        if (what == "multistory")
        {
            var i = house.Stairs.FindIndex(s => s.UniqueId == id);
            house.Stairs[i] = house.Stairs[i] with { MultistoryTopLevel = "Level 3" };
        }
        var read = Read(house);
        var flight = Flight(read, id)!;
        Assert.Null(flight["nosings"]);
        Assert.Null(flight["sides"]);
        Assert.Null(flight["overhead"]);
        Assert.Contains(words, Note(read, id, "nosings"));
        Assert.Contains(words, Note(read, id, "overhead"));
        Assert.Contains(InteriorTests.Problems(house, read), p => p.Contains("s1 stair_riser_height not measured"));
    }

    [Fact]
    public void A_stair_neither_made_of_components_nor_read_as_sketched_still_stops_the_stairs()
    {
        var house = FakeHouse.Draw(Two);
        Sketch(house, "s1");
        house.Stairs[0] = house.Stairs[0] with { Sketched = false };
        var read = Read(house);
        Assert.Null(read.Interior["stairs"]);
        Assert.Contains(read.StairsNotRead, w => w.Contains("isn't made of runs and landings"));
    }
}
