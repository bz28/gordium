using System.Text.Json.Nodes;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>GOD-6 follow-up: an object near the lot is sent to the worker's left-out question as its outline's corners
/// (<see cref="WorkerLeftOut.Outline"/>), not its every point. host_core reads the points only as their convex hull
/// (<c>left_out._hull</c>), so the worker's hull of the corners must be its hull of every point, to the bit: shown here by
/// the worker's own <c>_hull</c>, on clouds made to be hard (duplicates, collinear runs, points a hair inside an edge,
/// far-off coordinates, a circle, a 50,000-point face sampling); and <see cref="WorkerLeftOut.Hull"/> shown to be
/// <c>_hull</c> step for step. That every scene's description is unchanged is LeftOutPointsTests'.</summary>
public sealed class LeftOutOutlineTests
{
    private static JsonArray Points(IEnumerable<(double X, double Y)> points) =>
        new(points.Select(p => (JsonNode)new JsonArray(p.X, p.Y)).ToArray());

    private static List<(double X, double Y)> Read(JsonArray a) =>
        a.Select(p => (p![0]!.GetValue<double>(), p[1]!.GetValue<double>())).ToList();

    /// <summary>Review round 1: four points whose hull, run again on its own corners, is another hull (a corner
    /// twice): host_core's <c>_hull</c> gives 3 corners for them, and 4 for those 3.</summary>
    private static readonly (double X, double Y)[] Unstable = [(0.5, 1.5), (1.3, 3.9), (4.5, 13.5), (1.4000000000000001, 4.2)];

    /// <summary>Clouds made to trip a hull: each is (name, points).</summary>
    private static List<(string Name, List<(double X, double Y)> Points)> Clouds()
    {
        var random = new Random(20261202);
        var clouds = new List<(string, List<(double, double)>)>();
        // a box with its edges sampled (collinear runs), its inside filled, and every point twice
        var box = new List<(double, double)>();
        for (var i = 0; i <= 40; i++)
            box.AddRange([(i * 0.25, 0.0), (i * 0.25, 7.5), (0.0, i * 0.1875), (10.0, i * 0.1875)]);
        for (var i = 0; i < 2000; i++)
            box.Add((random.NextDouble() * 10, random.NextDouble() * 7.5));
        clouds.Add(("box", [.. box, .. box]));
        // the same box far from the origin (survey-sized coordinates) and turned 30 degrees
        var (c, s) = (Math.Cos(Math.PI / 6), Math.Sin(Math.PI / 6));
        clouds.Add(("box turned, far off", box.Select(p => (847668.07 + p.Item1 * c - p.Item2 * s, 888312.48 + p.Item1 * s + p.Item2 * c)).ToList()));
        // points a hair inside an edge, where a turn's sign is decided by rounding
        var hair = new List<(double, double)> { (0, 0), (100, 0), (100, 100), (0, 100) };
        for (var i = 1; i < 500; i++)
            hair.Add((i * 0.2, 1e-13 * random.NextDouble()));
        for (var i = 1; i < 500; i++)
            hair.Add((100 - 1e-12 * random.NextDouble(), i * 0.2));
        clouds.Add(("a hair inside", hair));
        // a circle (every point a corner) and a disc
        clouds.Add(("circle", Enumerable.Range(0, 720).Select(i => (5 * Math.Cos(i * Math.PI / 360), 5 * Math.Sin(i * Math.PI / 360))).ToList()));
        clouds.Add(("disc", Enumerable.Range(0, 5000).Select(_ =>
        {
            var (r, t) = (Math.Sqrt(random.NextDouble()) * 12, random.NextDouble() * 2 * Math.PI);
            return (r * Math.Cos(t), r * Math.Sin(t));
        }).ToList()));
        // all on one line, and two points: no outline of 3 corners (the worker then uses the box)
        clouds.Add(("a line", Enumerable.Range(0, 100).Select(i => (i * 0.5, i * 0.25)).ToList()));
        // review round 1: points nearly on one line (a thin wall's), where the hull of the hull may not be the hull
        clouds.Add(("not stable", [.. Unstable]));
        clouds.Add(("near a line", Enumerable.Range(0, 400).Select(_ =>
        {
            var t = random.Next(0, 60);
            return (t * 0.1, t * 0.3);
        }).ToList()));
        // a face sampled the way the reader samples one, 50,000 points
        clouds.Add(("50,000 points", Enumerable.Range(0, 50_000).Select(i => (Math.Round(random.NextDouble() * 60, 3), Math.Round(random.NextDouble() * 30, 3))).ToList()));
        return clouds;
    }

    [Fact]
    public void The_workers_hull_of_the_corners_sent_is_its_hull_of_every_point_to_the_bit()
    {
        var cases = new JsonArray();
        foreach (var (name, points) in Clouds())
        {
            var all = Points(points);
            var sent = WorkerLeftOut.Outline(all) ?? all;
            cases.Add(new JsonObject { ["name"] = name, ["all"] = all, ["sent"] = sent.DeepClone(), ["ours"] = Points(WorkerLeftOut.Hull(points)) });
        }
        var file = Path.Combine(Path.GetTempPath(), $"gordium_outline_{Environment.ProcessId}.json");
        File.WriteAllText(file, cases.ToJsonString());
        try
        {
            // the worker's own _hull, on every point, on what is sent, and ours compared with it: by repr, to the bit
            var said = Env.RunCode(
                "import json, sys\n" +
                "from design_checker.host_core.left_out import _hull\n" +
                "def h(ps): return [[repr(float(x)), repr(float(y))] for x, y in _hull([(p[0], p[1]) for p in ps])]\n" +
                "out = []\n" +
                "for c in json.load(open(sys.argv[1], encoding='utf-8')):\n" +
                "    full, sent, ours = h(c['all']), h(c['sent']), [[repr(float(x)), repr(float(y))] for x, y in c['ours']]\n" +
                "    out.append({'name': c['name'], 'same': full == sent, 'mirror': full == ours, 'all': len(c['all']), 'sent': len(c['sent'])})\n" +
                "print(json.dumps(out))\n", file);
            var results = JsonNode.Parse(said)!.AsArray();
            Assert.Equal(cases.Count, results.Count);
            foreach (var r in results)
            {
                var name = r!["name"]!.GetValue<string>();
                Assert.True(r["same"]!.GetValue<bool>(), $"{name}: the worker's hull of what is sent differs from its hull of every point");
                Assert.True(r["mirror"]!.GetValue<bool>(), $"{name}: WorkerLeftOut.Hull differs from host_core's _hull");
            }
            // not vacuous: the big clouds are sent as a handful of corners
            var big = results.Single(r => r!["name"]!.GetValue<string>() == "50,000 points")!;
            Assert.Equal(50_000, big["all"]!.GetValue<int>());
            Assert.InRange(big["sent"]!.GetValue<int>(), 3, 200);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void Only_an_outline_the_worker_gets_exactly_is_sent_else_every_point()
    {
        // a square with its inside: its 4 corners, in the hull's order
        var square = Points([(0, 0), (4, 0), (4, 3), (0, 3), (2, 1), (1, 2), (3, 2.5), (2, 0)]);
        Assert.Equal([(0.0, 0.0), (4.0, 0.0), (4.0, 3.0), (0.0, 3.0)], Read(WorkerLeftOut.Outline(square)!));
        // review round 1: corners whose own hull isn't theirs (nearly on one line): every point sent, never the corners
        Assert.Equal(3, WorkerLeftOut.Hull(Unstable).Count);
        Assert.NotEqual(WorkerLeftOut.Hull(Unstable), WorkerLeftOut.Hull(WorkerLeftOut.Hull(Unstable)));
        Assert.Null(WorkerLeftOut.Outline(Points(Unstable)));
        // already only corners, too few points, or a point that isn't two finite numbers: every point sent (null)
        Assert.Null(WorkerLeftOut.Outline(Points([(0, 0), (4, 0), (4, 3), (0, 3)])));
        Assert.Null(WorkerLeftOut.Outline(Points([(0, 0), (4, 0), (4, 3)])));
        Assert.Null(WorkerLeftOut.Outline(Points([(0, 0), (4, 0), (4, 3), (0, 3), (double.NaN, 1)])));
        Assert.Null(WorkerLeftOut.Outline(new JsonArray(new JsonArray(0.0, 0.0), new JsonArray(1.0), new JsonArray(4.0, 3.0), new JsonArray(0.0, 3.0), new JsonArray(1.0, 1.0))));
        // in the question: an object near the lot sent as its corners, one far from it without points, its other
        // fields as they were
        var lot = new JsonObject
        {
            ["ring"] = new JsonArray(new JsonArray(0.0, 0.0), new JsonArray(60.0, 0.0), new JsonArray(60.0, 120.0), new JsonArray(0.0, 120.0)),
            ["box"] = new JsonArray(0.0, 0.0, 60.0, 120.0),
        };
        var near = new JsonObject { ["id"] = "near", ["box"] = new JsonArray(0.0, 0.0, 0.0, 4.0, 3.0, 9.0), ["points"] = square.DeepClone() };
        var far = new JsonObject { ["id"] = "far", ["box"] = new JsonArray(80.0, 0.0, 0.0, 84.0, 3.0, 9.0), ["points"] = square.DeepClone() };
        var sent = WorkerLeftOut.PointsWhereRead(lot, new JsonArray(near, far));
        Assert.Equal(4, sent[0]!["points"]!.AsArray().Count);
        Assert.Equal(near["box"]!.ToJsonString(), sent[0]!["box"]!.ToJsonString());
        Assert.False(sent[1]!.AsObject().ContainsKey("points"));
        Assert.Equal(8, near["points"]!.AsArray().Count);                       // what was asked about, untouched
    }
}
