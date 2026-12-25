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
}
