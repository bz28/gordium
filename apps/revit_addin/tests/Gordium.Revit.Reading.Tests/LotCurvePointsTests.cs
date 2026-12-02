using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>A curved lot line's points worked out during the read (<see cref="LotCurvePoints"/>, GOD-6 PR 2): the lot
/// read from them is the lot read asking the curve itself, to the bit; nothing is asked of the curve after the read
/// on another thread.</summary>
public sealed class LotCurvePointsTests
{
    /// <summary>An arc of radius 40 ft about the origin, by normalised parameter: what Revit's Curve.Evaluate gives.</summary>
    private static Xyz Arc(double t, double sweep) => new(40 * Math.Cos(t * sweep), 40 * Math.Sin(t * sweep), 0);

    [Theory]
    [InlineData(0.08)]         // 3.2 ft, shorter than 16 pieces of 0.25 ft: 16 pieces
    [InlineData(Math.PI / 3)]  // 41.9 ft: 168 pieces
    [InlineData(Math.PI)]      // 125.7 ft: 503 pieces
    public void The_lot_lines_points_are_the_ones_the_curve_gives_and_none_is_asked_after_the_read(double sweep)
    {
        var length = 40 * sweep;
        var asked = new List<double>();
        Xyz Evaluate(double t)
        {
            asked.Add(t);
            return Arc(t, sweep);
        }
        var live = new LotCurve(Arc(0, sweep), Arc(1, sweep), false, length, t => Arc(t, sweep));
        var ready = live with { PointAt = LotCurvePoints.Ready(length, Evaluate) };
        var during = asked.Count;
        Assert.Equal(LotReader.Pieces(length) - 1 + 1, during);       // every piece's inner point, and the halfway point
        Assert.Equal(LotReader.Points(live), LotReader.Points(ready));
        Assert.Equal(live.PointAt!(0.5), ready.PointAt!(0.5));          // the street pick's and the Setup form's
        Assert.Equal(during, asked.Count);                              // nothing asked of the curve after the read
    }

    [Fact]
    public void A_parameter_not_worked_out_is_asked_only_on_the_reads_own_thread_and_refused_on_any_other()
    {
        var asked = 0;
        var ready = LotCurvePoints.Ready(10, t => { asked++; return new Xyz(t, 0, 0); });
        var during = asked;
        Assert.Equal(new Xyz(0.123, 0, 0), ready(0.123));              // on this thread (Revit's): asked
        Assert.Equal(during + 1, asked);
        Exception? off = null;
        Xyz kept = default;
        var other = new Thread(() =>
        {
            off = Record.Exception(() => ready(0.321));
            kept = ready(0.5);                                           // a kept one is given on any thread
        });
        other.Start();
        other.Join();
        Assert.IsType<InvalidOperationException>(off);
        Assert.Equal(during + 1, asked);                                 // never asked off its thread
        Assert.Equal(new Xyz(0.5, 0, 0), kept);
    }

    /// <summary>The worker's left-out answer made up without a worker: nothing left out, nothing touching.</summary>
    private sealed class NoneLeftOut : ILeftOutAsker
    {
        public Task<IReadOnlyList<LeftOutDecision>> AskAsync(System.Text.Json.Nodes.JsonObject? lot, System.Text.Json.Nodes.JsonArray objects,
                                                             System.Text.Json.Nodes.JsonArray buildings, System.Text.Json.Nodes.JsonObject definitions,
                                                             CancellationToken cancel) =>
            Task.FromResult<IReadOnlyList<LeftOutDecision>>(objects.Select(o => new LeftOutDecision(o!["id"]!.GetValue<string>(), false, false)).ToList());
    }

    /// <summary>Review round 2: scene 17's curved rear lot line read on another thread from points worked out on this
    /// one (as the pane's check reads it: the request made on a pool thread) gives the description the read asking the
    /// curve itself gives here, to the character; and nothing is asked of the curve there.</summary>
    [Fact]
    public async Task A_curved_lot_read_off_the_reads_thread_from_points_worked_out_on_it_is_the_lot_read_on_it()
    {
        var scene = SceneDrawing.Named("17_curved_rear_lot_line");
        var model = scene.Model(scene.Steps[0]);
        Assert.Contains(model.LotLines.SelectMany(l => l.Curves), c => !c.IsLine);
        var askedOff = 0;
        var mainThread = Environment.CurrentManagedThreadId;
        LotCurve Ready(LotCurve c) => c.IsLine || c.PointAt is not { } live ? c : c with
        {
            PointAt = LotCurvePoints.Ready(c.Length, t =>
            {
                if (Environment.CurrentManagedThreadId != mainThread)
                    askedOff++;
                return live(t);
            }),
        };
        var ready = model with { LotLines = model.LotLines.Select(l => l with { Curves = l.Curves.Select(Ready).ToList() }).ToList() };
        var here = (await SiteReader.DescribeAsync(model, scene.Facts, new NoneLeftOut())).Site.ToJsonString();
        string? off = null;
        Exception? failed = null;
        var other = new Thread(() =>
        {
            try
            {
                off = SiteReader.DescribeAsync(ready, scene.Facts, new NoneLeftOut()).GetAwaiter().GetResult().Site.ToJsonString();
            }
            catch (Exception e)
            {
                failed = e;
            }
        });
        other.Start();
        other.Join();
        Assert.Null(failed);
        Assert.Equal(here, off);
        Assert.Equal(0, askedOff);
        Assert.Contains("\"lot\":{", here, StringComparison.Ordinal);
    }

    [Fact]
    public void A_curve_with_no_length_to_cut_keeps_only_its_halfway_point()
    {
        Assert.Equal([0.5], LotCurvePoints.Parameters(0));
        Assert.Equal([0.5], LotCurvePoints.Parameters(double.NaN));
        var at = LotCurvePoints.Parameters(4.0);                         // 16 pieces
        Assert.Equal(16, at.Count);
        Assert.Equal(Enumerable.Range(1, 15).Select(k => LotReader.Parameter(k, 16)).Append(0.5), at);
    }
}
