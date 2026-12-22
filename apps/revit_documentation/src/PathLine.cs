namespace GordiumDocs;

/// <summary>Step 06: one room's path as the pane hands it over, in feet: the walk from its point to the decision point,
/// the first stretch of each way on, and whether it is the open room's (drawn strong) or one of the rest (faint).</summary>
internal sealed record PathLine(string Level, IReadOnlyList<(double X, double Y)> Line, (double X, double Y)? From, (double X, double Y)? Stop,
                                IReadOnlyList<IReadOnlyList<(double X, double Y)>> Ways, bool Strong);

/// <summary>What step 06's page asks of Revit beyond the other steps: paths drawn over the plan, the view moved to a
/// room, and a click in the plan handed back as a point. None of it changes the model.</summary>
internal interface IExitPlan
{
    /// <summary>The paths to draw over the plans; none takes them away.</summary>
    void Paths(IReadOnlyList<PathLine> lines);
    /// <summary>The level's plan brought to the front and moved to this place.</summary>
    void Zoom(string level, double x0, double y0, double x1, double y1);
    /// <summary>The architect clicks in the plan; the point comes back through <see cref="DocPane.ExitPoint"/>.</summary>
    void PickPoint(string room, string level);
    /// <summary>The checker asked again with the read it has (rooms still being measured): the model isn't read again.</summary>
    void Again();
}
