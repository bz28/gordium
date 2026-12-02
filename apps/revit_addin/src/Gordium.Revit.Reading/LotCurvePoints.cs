namespace Gordium.Revit.Reading;

/// <summary>
/// A curved lot line's points worked out during the read, on Revit's thread, so that nothing after the read calls
/// back into Revit (docs/decisions/2026-12-01_read_without_freezing.md, decision 1: the request is made off Revit's
/// thread). <see cref="LotCurve.PointAt"/> is asked only at the parameters <see cref="LotReader.Points"/> cuts a
/// curve at (k of n, n from its length) and at its halfway point (the street pick and the Setup form); each is worked
/// out here with the same expression, so the point given is the one Revit would give then, to the bit.
/// </summary>
public static class LotCurvePoints
{
    /// <summary>Every parameter a reader asks a curve of <paramref name="length"/> for: <see cref="LotReader.Points"/>'s
    /// (none when the length isn't a positive number: it refuses such a curve before asking), and the halfway point.</summary>
    public static IReadOnlyList<double> Parameters(double length)
    {
        var at = new List<double>();
        if (double.IsFinite(length) && length > 0)
        {
            var n = LotReader.Pieces(length);
            for (var k = 1; k < n; k++)
                at.Add(LotReader.Parameter(k, n));
        }
        at.Add(0.5);
        return at;
    }

    /// <summary><paramref name="evaluate"/> (Revit's <c>Curve.Evaluate(t, true)</c>) asked now at every one of
    /// <see cref="Parameters"/>, and the answers kept: what <see cref="LotCurve.PointAt"/> gives from then on. A
    /// parameter not kept is worked out by <paramref name="evaluate"/> only on the thread that made these (Revit's);
    /// on any other thread it is refused (an <see cref="InvalidOperationException"/>, so the check fails and says so),
    /// never asked of Revit off its thread.</summary>
    public static Func<double, Xyz> Ready(double length, Func<double, Xyz> evaluate)
    {
        ArgumentNullException.ThrowIfNull(evaluate);
        var kept = new Dictionary<double, Xyz>();
        foreach (var t in Parameters(length))
            kept[t] = evaluate(t);
        var thread = Environment.CurrentManagedThreadId;
        return t =>
        {
            if (kept.TryGetValue(t, out var p))
                return p;
            if (Environment.CurrentManagedThreadId == thread)
                return evaluate(t);
            throw new InvalidOperationException(
                $"a curved lot line's point at {t} wasn't worked out during the read, and Revit can't be asked for it now");
        };
    }
}
