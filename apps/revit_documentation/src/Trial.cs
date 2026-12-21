using System.IO;
using System.Text.Json.Nodes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;

namespace GordiumDocs;

/// <summary>Hands-free trial runs, only on a computer whose settings.json says "trial": true. A file work/trial.json holds
/// steps ({"open": copy}, {"check": 1}, {"press": name}, {"pick": room id}, {"shot": file}...); each is done once Revit is
/// idle and the checker has answered. What went wrong, if anything, is written to work/trial_result.txt.</summary>
internal static class Trial
{
    private static readonly string Work = Path.Combine(Settings.Here, "work");
    private static readonly string Asked = Path.Combine(Work, "trial.json");
    private static readonly Queue<JsonNode> Steps = new();
    private static readonly List<string> Said = [];
    private static DateTime _next, _since;
    private static bool _running, _opening, _quitting;
    private static Timer? _wake;

    internal static void Start(UIControlledApplication app)
    {
        if (!Settings.Trial)
            return;
        app.Idling += (s, e) => Tick((UIApplication)s!, e);
        // Revit says it is idle only after something reached its window: a message that means nothing does
        var window = app.MainWindowHandle;
        _wake = new Timer(_ => { if (_running || File.Exists(Asked)) Screen.Wake(window); }, null, 1000, 250);
        app.DialogBoxShowing += (_, e) =>
        {
            if (_quitting && e is TaskDialogShowingEventArgs)             // closing after a trial: the trial copy is never saved
            {
                Settings.Log($"trial quit: {e.DialogId} answered No");
                e.OverrideResult((int)TaskDialogResult.No);
                return;
            }
            if (!_running)
                return;
            Said.Add($"dialog: {e.DialogId} {(e as TaskDialogShowingEventArgs)?.Message}");
            e.OverrideResult(e is TaskDialogShowingEventArgs ? (int)TaskDialogResult.Close : 1);
        };
    }

    private static void Tick(UIApplication app, IdlingEventArgs e)
    {
        if (!_running)
        {
            if (File.Exists(Asked))
            {
                Take();
                e.SetRaiseWithoutDelay();
            }
            return;
        }
        e.SetRaiseWithoutDelay();
        if (_opening || DateTime.Now < _next || DocJob.Instance.Working && DateTime.Now - _since < TimeSpan.FromSeconds(60))
        {
            Thread.Sleep(20);
            return;
        }
        if (!Steps.TryDequeue(out var step))
        {
            _running = false;
            File.WriteAllLines(Path.Combine(Work, "trial_result.txt"), [.. Said, "done"]);
            return;
        }
        (_since, _next) = (DateTime.Now, DateTime.Now.AddMilliseconds(300));
        try { Run(app, step); }
        catch (Exception x) { Said.Add($"{step.ToJsonString()}: {x.GetType().Name} {x.Message}"); }
    }

    private static void Take()
    {
        try
        {
            var text = File.ReadAllText(Asked);
            File.Delete(Asked);
            foreach (var s in JsonNode.Parse(text)!.AsArray())
                Steps.Enqueue(s!);
            Said.Clear();
            (_running, _since) = (true, DateTime.Now);
        }
        catch (Exception x) when (x is IOException or System.Text.Json.JsonException) { Settings.Log("trial: " + x.Message); }
    }

    private static void Open(UIApplication app, string path, bool keep)
    {
        Checker.Instance.Stop();                                         // the rules as they are now, not as Revit started with
        var before = app.ActiveUIDocument?.Document;
        app.OpenAndActivateDocument(path);
        if (!keep && before is { IsValidObject: true } && !before.Equals(app.ActiveUIDocument?.Document) && before.PathName.Contains("GordiumDocs"))
            before.Close(false);                                         // the last trial's own copy, never saved
        // the copy opens on the views its file was saved with, often 3D: to a floor plan, and the rest closed (the pane itself closes nobody's views)
        if (app.ActiveUIDocument is { } ui && DocJob.FloorPlans(ui.Document).OrderBy(v => Math.Abs(v.GenLevel?.Elevation ?? 1e6)).FirstOrDefault() is { } plan)
        {
            if (ui.ActiveView is not ViewPlan { ViewType: ViewType.FloorPlan })
                ui.ActiveView = plan;
            foreach (var v in ui.GetOpenUIViews().Where(v => ui.Document.GetElement(v.ViewId) is not ViewPlan { ViewType: ViewType.FloorPlan }))
                v.Close();
        }
        app.GetDockablePane(App.PaneId).Show();
        DocJob.Instance.Seen(app.ActiveUIDocument?.Document);
    }

    /// <summary>Overlapping walls and the like, let be: the script the mock model comes from does the same.</summary>
    private sealed class NoWarnings : Autodesk.Revit.DB.IFailuresPreprocessor
    {
        public Autodesk.Revit.DB.FailureProcessingResult PreprocessFailures(Autodesk.Revit.DB.FailuresAccessor a)
        {
            foreach (var f in a.GetFailureMessages())
                if (f.GetSeverity() == Autodesk.Revit.DB.FailureSeverity.Warning)
                    a.DeleteWarning(f);
                else
                    Said.Add("build: " + f.GetDescriptionText());
            return Autodesk.Revit.DB.FailureProcessingResult.Continue;
        }
    }

    /// <summary>A project made from the mock model's own walls and rooms (Test Models/Mock_Revit_Model), which is a script, not a file.</summary>
    private static void Built(UIApplication app, JsonNode plans, string template, string file)
    {
        var doc = app.Application.NewProjectDocument(template);
        using (var t = new Autodesk.Revit.DB.Transaction(doc, "Mock model"))
        {
            t.Start();
            t.SetFailureHandlingOptions(t.GetFailureHandlingOptions().SetFailuresPreprocessor(new NoWarnings()));
            double At(JsonNode p, int n) => p[n]!.GetValue<double>();
            var level = new Autodesk.Revit.DB.FilteredElementCollector(doc).OfClass(typeof(Autodesk.Revit.DB.Level)).Cast<Autodesk.Revit.DB.Level>().OrderBy(l => Math.Abs(l.Elevation)).First();
            var type = doc.GetDefaultElementTypeId(Autodesk.Revit.DB.ElementTypeGroup.WallType);
            foreach (var w in plans["walls"]!.AsArray().Select(w => w!))
            {
                var wall = Autodesk.Revit.DB.Wall.Create(doc, Autodesk.Revit.DB.Line.CreateBound(new(At(w["start"]!, 0), At(w["start"]!, 1), 0), new(At(w["end"]!, 0), At(w["end"]!, 1), 0)),
                    type, level.Id, w["height_ft"]!.GetValue<double>(), 0, false, false);
                if (w["status"]!.GetValue<string>() == "Existing" && doc.Phases.Size > 1)
                    wall.CreatedPhaseId = doc.Phases.get_Item(0).Id;
            }
            doc.Regenerate();
            // the script's own call puts its rooms in the first phase, where its new partitions don't stand: here, in the last
            var phase = doc.Phases.get_Item(doc.Phases.Size - 1);
            var circuits = doc.get_PlanTopology(level, phase).Circuits.Cast<Autodesk.Revit.DB.PlanCircuit>().Where(c => !c.IsRoomLocated).ToList();
            foreach (var r in plans["rooms"]!.AsArray().Select(r => r!).OrderByDescending(r => r["area_sf"]!.GetValue<double>()))
            {
                var (x, y, area) = (At(r["tag_point"]!, 0), At(r["tag_point"]!, 1), r["area_sf"]!.GetValue<double>());
                double Off(Autodesk.Revit.DB.PlanCircuit c) => c.GetPointInside() is var p ? Math.Sqrt(Math.Pow(p.U - x, 2) + Math.Pow(p.V - y, 2)) + Math.Abs(c.Area - area) / 10 : 0;
                if (circuits.MinBy(Off) is not { } at)
                    continue;
                circuits.Remove(at);
                var room = RoomRead.Placed(doc, phase, at);
                room.Name = r["name"]!.GetValue<string>().ToUpperInvariant();
                room.Number = r["number"]!.GetValue<string>();
            }
            Said.Add("built: " + t.Commit());
        }
        doc.SaveAs(file, new Autodesk.Revit.DB.SaveAsOptions { OverwriteExistingFile = true });
        doc.Close(false);
    }

    private static void Run(UIApplication app, JsonNode s)
    {
        var pane = DocJob.Instance.Pane;
        string? Of(string key) => s[key]?.GetValue<string>();
        if (Of("open") is { } path)
        {
            _opening = true;                                             // Revit switches projects only in an external event
            DocJob.Instance.Do(a =>
            {
                try { Open(a, path, s["keep"] is not null); }
                catch (Exception x)                                      // nothing after it may run on the wrong project
                {
                    Said.Add($"NOT OPENED {path}: {x.Message}");
                    Steps.Clear();
                }
                finally { _opening = false; }
            });
        }
        if (Of("build") is { } plans)
            Built(app, JsonNode.Parse(File.ReadAllText(plans))!, Of("template")!, Of("as")!);
        if (s["check"] is not null)
        {
            if (pane.Ticked.Count == 0 || s["check"]!.GetValue<int>() == 2)           // 2: of every floor plan
                pane.TickAll();
            pane.Ask();
        }
        if (Of("press") is { } name && !PaneHands.Press(pane, name))
            Said.Add("not found: " + name);
        if (Of("type") is { } box && !PaneHands.Type(pane, box, Of("text")!))
            Said.Add("not found: " + box);
        if (Of("pick") is { } room && app.ActiveUIDocument is { } ui)
            ui.Selection.SetElementIds([ui.Document.GetElement(room).Id]);
        if (s["kill"] is not null)
            Checker.Instance.Stop();
        if (Of("rename") is { } other && app.ActiveUIDocument?.Document is { } doc)      // an edit of the architect's own
        {
            using var t = new Autodesk.Revit.DB.Transaction(doc, "Edit room name");
            t.Start();
            doc.GetElement(other).get_Parameter(Autodesk.Revit.DB.BuiltInParameter.ROOM_NAME).Set(Of("to"));
            t.Commit();
        }
        if (s["group"] is JsonArray them && app.ActiveUIDocument?.Document is { } own)   // rooms in a group with their walls, and a copy of it
        {
            using var t = new Autodesk.Revit.DB.Transaction(own, "Group rooms");
            t.Start();
            var rooms = them.Select(x => own.GetElement(x!.GetValue<string>())).Cast<Autodesk.Revit.DB.Architecture.Room>().ToList();
            var ids = rooms.SelectMany(r => r.GetBoundarySegments(new()).SelectMany(b => b).Select(b => b.ElementId)).Where(i => own.GetElement(i) is Autodesk.Revit.DB.Wall)
                .Concat(rooms.Select(r => r.Id)).Distinct().ToList();
            var made = own.Create.NewGroup(ids);
            own.Regenerate();
            var copy = own.GetElement(Autodesk.Revit.DB.ElementTransformUtils.CopyElement(own, made.Id, new(300, 0, 0)).First());
            own.Regenerate();
            string In(Autodesk.Revit.DB.Element g) => string.Join(", ", ((Autodesk.Revit.DB.Group)g).GetMemberIds().Select(own.GetElement).OfType<Autodesk.Revit.DB.Architecture.Room>()
                .Select(r => $"{r.Name} {r.get_Parameter(Autodesk.Revit.DB.BuiltInParameter.ROOM_PHASE)?.AsValueString()} {r.Area:0} {r.UniqueId[^8..]}"));
            Said.Add($"grouped {ids.Count}; {t.Commit()}; {In(made)} / {In(copy)}");
        }
        if (s["scroll"]?.GetValue<double>() is { } to)
            PaneHands.Scroll(pane, to);
        if (s["undo"] is not null)
            app.PostCommand(RevitCommandId.LookupPostableCommandId(PostableCommand.Undo));
        if (s["wait"]?.GetValue<int>() is { } ms)
            _next = DateTime.Now.AddMilliseconds(ms);
        if (Of("shot") is { } file)
            PaneHands.Shot(pane, file);
        if (Of("read") is { } read)
            File.WriteAllText(read, DocJob.Instance.Last?.ToJsonString(new() { WriteIndented = true }) ?? "null");
        if (Of("screen") is { } screen)
            Screen.Shot(app.MainWindowHandle, screen);
        if (s["quit"] is not null)                                       // Revit closed, its models not saved
        {
            _quitting = true;
            File.WriteAllLines(Path.Combine(Work, "trial_result.txt"), [.. Said, "quitting", "done"]);
            app.PostCommand(RevitCommandId.LookupPostableCommandId(PostableCommand.ExitRevit));
        }
        if (s["state"] is not null)
            Said.Add($"{app.ActiveUIDocument?.Document.Title}; view {app.ActiveUIDocument?.ActiveView?.Name}; selected {app.ActiveUIDocument?.Selection.GetElementIds().Count}");
    }
}
