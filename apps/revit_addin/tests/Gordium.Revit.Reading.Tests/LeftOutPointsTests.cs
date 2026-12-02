using System.Text.Json.Nodes;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>GOD-6: the left-out question sends an object's plan points only where the worker reads them
/// (<see cref="WorkerLeftOut.PointsWhereRead"/>; host_core.left_out reads them only for an object whose box comes near
/// the lot). Through the real worker, every conformance scene's description is the same, character for character, with
/// the points sent only there as with every point sent; and the rule itself, without the worker.</summary>
public sealed class LeftOutPointsTests(RealWorker worker) : IClassFixture<RealWorker>
{
    public static TheoryData<string> Scenes()
    {
        var d = new TheoryData<string>();
        foreach (var s in SceneDrawing.All)
            d.Add(s.Name);
        return d;
    }

    [Theory]
    [MemberData(nameof(Scenes))]
    public async Task A_scene_reads_the_same_with_points_sent_only_where_they_are_read(string name)
    {
        var client = await worker.RunningAsync();
        var scene = SceneDrawing.Named(name);
        foreach (var step in scene.Steps)
            foreach (var turn in new[] { 0, Math.PI / 2 })
            {
                var model = scene.Model(step, turn);
                var all = await SiteReader.DescribeAsync(model, scene.Facts, new WorkerLeftOut(client, allPoints: true));
                var where = await SiteReader.DescribeAsync(model, scene.Facts, new WorkerLeftOut(client));
                Assert.Equal(all.Site.ToJsonString(), where.Site.ToJsonString());
            }
    }

    /// <summary>Round 2: the reach the trim keeps points within is host_core's own: were ON_LOT_REACH raised past
    /// the margin, an object the worker outlines would be sent without points (refused, so every check would fail).</summary>
    [Fact]
    public void The_reach_is_host_cores_own()
    {
        var source = File.ReadAllText(Path.Combine(Env.Repo, "packages", "design_checker", "design_checker", "host_core", "left_out.py"));
        var m = System.Text.RegularExpressions.Regex.Match(source, @"^ON_LOT_REACH = ([0-9.]+)", System.Text.RegularExpressions.RegexOptions.Multiline);
        Assert.True(m.Success, "ON_LOT_REACH not found in left_out.py");
        Assert.Equal(WorkerLeftOut.OnLotReach, double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));
        Assert.True(WorkerLeftOut.PointsMargin > 0);
    }

    private static JsonObject O(string id, double[]? box, bool points = true)
    {
        var o = new JsonObject { ["id"] = id, ["box"] = box is null ? null : new JsonArray(box.Select(v => (JsonNode)v).ToArray()) };
        if (points)
            o["points"] = new JsonArray(new JsonArray(1.0, 2.0), new JsonArray(3.0, 4.0));
        return o;
    }

    [Fact]
    public void Points_are_kept_near_the_lot_dropped_far_from_it_and_dropped_with_no_lot()
    {
        var lot = new JsonObject
        {
            ["ring"] = new JsonArray(new JsonArray(0.0, 0.0), new JsonArray(60.0, 0.0), new JsonArray(60.0, 120.0), new JsonArray(0.0, 120.0)),
            ["box"] = new JsonArray(0.0, 0.0, 60.0, 120.0),
        };
        var objects = new JsonArray(
            O("on", [10, 10, 0, 20, 20, 9]),
            O("just_off", [60.5, 10, 0, 70, 20, 9]),           // 0.5 ft off: within the reach and the margin, kept
            O("far", [80, 10, 0, 90, 20, 9]),
            O("no_box", null),
            O("bad_box", [double.NaN, 0, 0, 1, 1, 1]),
            O("no_points", [80, 10, 0, 90, 20, 9], points: false));
        var sent = WorkerLeftOut.PointsWhereRead(lot, objects);
        bool Has(JsonArray a, string id) => a.Single(o => o!["id"]!.GetValue<string>() == id)!.AsObject().ContainsKey("points");
        Assert.True(Has(sent, "on"));
        Assert.True(Has(sent, "just_off"));
        Assert.False(Has(sent, "far"));
        Assert.True(Has(sent, "no_box"));
        Assert.True(Has(sent, "bad_box"));
        Assert.False(Has(sent, "no_points"));
        // the order, the ids and every other field as sent; the objects asked about untouched
        Assert.Equal(objects.Select(o => o!["id"]!.GetValue<string>()), sent.Select(o => o!["id"]!.GetValue<string>()));
        Assert.Equal(objects[2]!["box"]!.ToJsonString(), sent[2]!["box"]!.ToJsonString());
        Assert.True(objects[2]!.AsObject().ContainsKey("points"));
        // a lot whose ring reaches past its sent box: grown to hold it (as the worker grows it), so "far" is near
        lot["ring"]!.AsArray().Add(new JsonArray(85.0, 15.0));
        Assert.True(Has(WorkerLeftOut.PointsWhereRead(lot, objects), "far"));
        // no lot: nothing is outlined, so no points
        Assert.All(WorkerLeftOut.PointsWhereRead(null, objects), o => Assert.False(o!.AsObject().ContainsKey("points")));
        // a lot that can't be read here: every object keeps its points (the worker decides)
        var odd = new JsonObject { ["ring"] = new JsonArray(), ["box"] = new JsonArray(0.0, 0.0, 1.0, 1.0) };
        Assert.True(Has(WorkerLeftOut.PointsWhereRead(odd, objects), "far"));
    }
}
