using System.Text.Json.Nodes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace GordiumDocs;

/// <summary>Revit's side of step 06's page (IExitPlan): none of it changes the model.</summary>
internal sealed partial class DocJob
{
    public void Paths(IReadOnlyList<PathLine> lines) => Do(app =>
    {
        if (app.ActiveUIDocument is { } ui && Open && ui.Document.Equals(_doc))
            PlanPreview.Instance.Paths(ui, lines);
    });

    /// <summary>The level's plan in front, then what Revit does once it has laid the plan out.</summary>
    private void OnPlan(string level, Action<UIDocument, ViewPlan> then) => On(ui =>
    {
        if (ui.Document.GetElement(level) is not Level on || PlanOf(ui, on) is not { } plan)
            return;
        if (ui.ActiveView.Id != plan.Id)
            ui.ActiveView = plan;
        On(front => then(front, plan));
    });

    public void Again() => On(ui =>
    {
        if (Last is null)
            CheckNow(ui.Document);
        else
            Ask(ui.Document, new JsonObject { ["read"] = Last.DeepClone() }, answer => Pane.Answer(answer, false));
    });

    public void Zoom(string level, double x0, double y0, double x1, double y1) => OnPlan(level, (front, plan) =>
    {
        if (front.GetOpenUIViews().FirstOrDefault(v => v.ViewId == plan.Id) is { } window)
            window.ZoomAndCenterRectangle(new XYZ(x0, y0, 0), new XYZ(x1, y1, 0));
    });

    public void PickPoint(string room, string level) => OnPlan(level, (front, _) =>
    {
        XYZ at;
        _ours = true;
        try { at = front.Selection.PickPoint(ObjectSnapTypes.None, "Click in the room to place its point (Esc to leave it where it is)"); }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return; }
        finally { _ours = false; }
        Pane.ExitPoint(room, at.X, at.Y);
    });
}
