namespace Gordium.Revit.Reading;

/// <summary>
/// Where "Show in model" looks before it selects and zooms (GOD-21 walkthrough, 2026-12-19, 50_show: Revit asked "There
/// is no open view that shows any of the highlighted elements… Continue?" and searched its closed views for about 7 s).
/// The active view is kept when it shows one of the elements; otherwise a view that shows them is opened first: a floor
/// plan of the elements' level, else a 3D view. This only orders the views to try; the add-in opens the first one that
/// shows an element (ResultsPane.OpenViewShowing), and only then selects and zooms.
/// </summary>
public static class ShowView
{
    /// <summary>A view the add-in could open: its id, what kind it is, the level a floor plan is of, its name, and whether
    /// it is a perspective 3D view (never chosen: a camera's view zooms badly).</summary>
    public sealed record ViewCandidate(long Id, ViewKind Kind, long? Level, string Name, bool Perspective = false);

    /// <summary>A floor plan, a 3D view, or another view (never opened by Show).</summary>
    public enum ViewKind
    {
        FloorPlan,
        ThreeD,
        Other,
    }

    /// <summary>Revit's own default 3D view's name, tried first among the 3D views.</summary>
    public const string Default3D = "{3D}";

    /// <summary>The level most of the elements are on (<paramref name="levels"/>: each element's level, null where it has
    /// none), the lowest id on a tie so the choice never depends on the order; null when none has a level.</summary>
    public static long? LevelOf(IEnumerable<long?> levels)
    {
        ArgumentNullException.ThrowIfNull(levels);
        return levels.OfType<long>().GroupBy(l => l).OrderByDescending(g => g.Count()).ThenBy(g => g.Key)
                     .Select(g => (long?)g.Key).FirstOrDefault();
    }

    /// <summary>The plan the rooms' Show opens (GOD-236): the active plan when it draws them, else the first of
    /// <paramref name="plans"/> (in <see cref="Order"/>'s order) that does, else the active plan, else the first; null
    /// when there is none. A plan that may not draw them is still opened: the rooms are still selected, and the line says
    /// so.</summary>
    public static T? Pick<T>(T? active, IReadOnlyList<T> plans, Func<T, bool> draws) where T : class
    {
        ArgumentNullException.ThrowIfNull(plans);
        ArgumentNullException.ThrowIfNull(draws);
        return (active is not null && draws(active) ? active : null) ?? plans.FirstOrDefault(draws) ?? active ?? plans.FirstOrDefault();
    }

    /// <summary>How much wider than the box asked for a zoom may be, on the box's tighter side, and still be the box: Revit
    /// fits the box to the view's shape, so one side matches it and the other may be far wider (GOD-236).</summary>
    public const double ZoomSlack = 1.5;

    /// <summary>How far (ft) the zoom's corners may fall inside the box asked for and still hold it (Revit rounds them).</summary>
    public const double ZoomTolerance = 1.0;

    /// <summary>Whether a view zoomed to corners (<paramref name="zx0"/>, <paramref name="zy0"/>)-(<paramref name="zx1"/>,
    /// <paramref name="zy1"/>) shows the box (<paramref name="x0"/>, <paramref name="y0"/>)-(<paramref name="x1"/>,
    /// <paramref name="y1"/>) asked for: it holds the whole box, and on the box's tighter side it is no more than
    /// <see cref="ZoomSlack"/> times as wide. A plan opened in the same call as the zoom takes its own saved zoom after it
    /// (live eval of #719, 2026-12-25): its corners then hold far more than the box, and the line never says zoomed.</summary>
    public static bool ZoomHolds(double x0, double y0, double x1, double y1, double zx0, double zy0, double zx1, double zy1)
    {
        double[] all = [x0, y0, x1, y1, zx0, zy0, zx1, zy1];
        if (all.Any(v => !double.IsFinite(v)))
            return false;
        var (bx0, bx1, by0, by1) = (Math.Min(x0, x1), Math.Max(x0, x1), Math.Min(y0, y1), Math.Max(y0, y1));
        var (vx0, vx1, vy0, vy1) = (Math.Min(zx0, zx1), Math.Max(zx0, zx1), Math.Min(zy0, zy1), Math.Max(zy0, zy1));
        var holds = vx0 <= bx0 + ZoomTolerance && vy0 <= by0 + ZoomTolerance && vx1 >= bx1 - ZoomTolerance && vy1 >= by1 - ZoomTolerance;
        var tight = Math.Min((vx1 - vx0) / Math.Max(bx1 - bx0, ZoomTolerance), (vy1 - vy0) / Math.Max(by1 - by0, ZoomTolerance));
        return holds && tight <= ZoomSlack;
    }

    /// <summary>The views to try, in order, when the active view shows none of the elements: the floor plans of
    /// <paramref name="level"/> (none when it is null), then the 3D views that aren't perspective, Revit's own
    /// <see cref="Default3D"/> first, each kind by name then id. Every other view is left out.</summary>
    public static IReadOnlyList<long> Order(IEnumerable<ViewCandidate> views, long? level)
    {
        ArgumentNullException.ThrowIfNull(views);
        var all = views.ToList();
        var plans = all.Where(v => level is not null && v.Kind == ViewKind.FloorPlan && v.Level == level)
                       .OrderBy(v => v.Name, StringComparer.Ordinal).ThenBy(v => v.Id);
        var threeD = all.Where(v => v.Kind == ViewKind.ThreeD && !v.Perspective)
                        .OrderBy(v => v.Name == Default3D ? 0 : 1).ThenBy(v => v.Name, StringComparer.Ordinal).ThenBy(v => v.Id);
        return [.. plans.Select(v => v.Id), .. threeD.Select(v => v.Id)];
    }

    /// <summary>Said when Show ends with no view showing what it was asked to show (the element stays selected). It names
    /// nothing as tried (orchestrator check of #659: Gordium tries only some views, of the most common level, and Revit's
    /// search may have been cancelled), only what to do next; Revit's prompt's buttons are OK and Cancel (live eval of #659,
    /// session 13).</summary>
    public const string NoViewShows = "Selected, but Gordium found no view that shows it. If Revit asked to search its closed views and you chose Cancel, Show again and choose OK. Otherwise it may be hidden in every view (for example by Visibility/Graphics, its phase or the view range), or there's no plan of its level or 3D view yet.";

    /// <summary>The same, when its level wasn't read: that, said too, is what differs.</summary>
    public const string NoViewShowsNoLevel = "Selected, but Gordium found no view that shows it, and couldn't read its level. If Revit asked to search its closed views and you chose Cancel, Show again and choose OK. Otherwise it may be hidden in every view (for example by Visibility/Graphics, its phase or the view range), or there's no plan of its level or 3D view yet.";

    /// <summary>Said when Revit's own Show fails outright.</summary>
    public const string RevitShowedNone = "Selected; Revit found no view that shows them.";

    /// <summary>Every line a Show says when nothing ended up shown: a later Show that shows it clears them.</summary>
    public static readonly IReadOnlyList<string> NothingShownLines = [NoViewShows, NoViewShowsNoLevel, RevitShowedNone];

    /// <summary>The pane's line <paramref name="line"/> without the one of <paramref name="lines"/> it starts with: what
    /// followed it (Save's warning, which the pane adds after a line, so a Show that worked keeps it: focused review of
    /// #659's live eval 13 fix), or "" when nothing did. Null when the line isn't one of them, so any other line stays.</summary>
    public static string? Without(string? line, IEnumerable<string> lines) =>
        line is { Length: > 0 } && lines.FirstOrDefault(l => l.Length > 0 && line.StartsWith(l, StringComparison.Ordinal)) is { } said
            ? line[said.Length..].Trim()
            : null;

    /// <summary>The first view in <paramref name="order"/> that <paramref name="open"/> opens (true: it shows the elements
    /// and is now the active view), each tried on its own: one that throws an exception <paramref name="skips"/> names (a
    /// view Revit won't open from here) is passed over, and the next tried (orchestrator check of #659: one view's
    /// exception stopped every view after it). Null when none opens; an exception skips doesn't name is thrown.</summary>
    public static long? FirstOpened(IEnumerable<long> order, Func<long, bool> open, Func<Exception, bool> skips)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(skips);
        foreach (var id in order)
        {
            try
            {
                if (open(id))
                    return id;
            }
            catch (Exception e) when (skips(e))
            {
                // passed over: the next view is tried
            }
        }
        return null;
    }
}
