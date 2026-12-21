// Gordium Documentation: a side panel of its own beside Gordium's, and its button on the Gordium tab. It changes nothing of
// Gordium's own add-in. What it shows is decided by the Python checker (documentation_steps); this side reads the model, writes what the
// architect clicks, and draws.
using System.IO;
using System.Reflection;
using System.Windows.Media.Imaging;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using Gordium.Revit.Reading;

namespace GordiumDocs;

public sealed class App : IExternalApplication
{
    internal static readonly DockablePaneId PaneId = new(new Guid("d27c4e90-15f8-4b3a-a6c2-9e0b71f4538d"));

    public Result OnStartup(UIControlledApplication app)
    {
        try
        {
            var job = DocJob.Instance;
            job.Start();
            app.RegisterDockablePane(PaneId, "Gordium File", new Provider());
            try { app.CreateRibbonTab("Gordium"); }
            catch (Autodesk.Revit.Exceptions.ArgumentException) { }      // Gordium's own add-in made the tab
            var button = (PushButton)app.CreateRibbonPanel("Gordium", "Gordium File").AddItem(
                new PushButtonData("GordiumDocsShow", "File", Assembly.GetExecutingAssembly().Location, typeof(ShowPane).FullName)
                { ToolTip = "Confirm each room's use and its occupancy group" });
            button.Image = Icon(16);
            button.LargeImage = Icon(32);
            app.ViewActivated += (_, e) => job.Guard(() => job.Seen(e.Document));
            app.SelectionChanged += (_, e) => job.Guard(() => job.Picked(e.GetDocument(), e.GetSelectedElements()));
            app.ControlledApplication.DocumentChanged += (_, e) => job.Guard(() =>
                job.Changed(e.GetDocument(), e.Operation is UndoOperation.TransactionUndone or UndoOperation.TransactionRedone, e.GetTransactionNames()));
            app.ControlledApplication.DocumentClosed += (_, _) => job.Guard(() => { if (!job.Open) job.Seen(null); });
            PlanPreview.Register();
            RoutePreview.Register();
            Trial.Start(app);
        }
        catch (Exception x) { Settings.Log("startup: " + x); }
        return Result.Succeeded;                                         // never in the way of Revit starting
    }

    public Result OnShutdown(UIControlledApplication app)
    {
        Checker.Instance.Stop();
        return Result.Succeeded;
    }

    /// <summary>The Gordium File logo, drawn by hand at the two sizes Revit's ribbon shows (src/icons).</summary>
    private static BitmapFrame Icon(int size)
    {
        using var png = Assembly.GetExecutingAssembly().GetManifestResourceStream($"GordiumDocs.gordium_file_{size}.png")!;
        var i = BitmapFrame.Create(png, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        i.Freeze();
        return i;
    }

    private sealed class Provider : IDockablePaneProvider
    {
        public void SetupDockablePane(DockablePaneProviderData data)
        {
            data.FrameworkElement = DocJob.Instance.Pane;
            data.VisibleByDefault = false;
            data.InitialState = new DockablePaneState { DockPosition = DockPosition.Right, MinimumWidth = 326 };
        }
    }
}

[Transaction(TransactionMode.Manual)]
public sealed class ShowPane : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
    {
        data.Application.GetDockablePane(App.PaneId).Show();
        DocJob.Instance.Seen(data.Application.ActiveUIDocument?.Document);
        return Result.Succeeded;
    }
}
