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

    /// <summary>Where on the screen an architect would click each of a story's exterior walls (those along the outline its
    /// area was measured inside; with "all", every wall that can be picked), for a script that moves the real mouse. The
    /// first call brings the story's plan to the front; the next, with it in front, zooms to fit and writes the points.</summary>
    private static void Aim(UIDocument ui, string floor, string? to, bool every)
    {
        var doc = ui.Document;
        var level = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().FirstOrDefault(l => l.Name == floor);
        var plan = level is null ? null : DocJob.FloorPlans(doc).Where(v => v.GenLevel?.Id == level.Id).OrderBy(v => v.GetPrimaryViewId() != ElementId.InvalidElementId).ThenBy(v => v.Name != floor).FirstOrDefault();
        if (level is null || plan is null)
        {
            Said.Add($"aim: no plan of {floor}");
            return;
        }
        if (ui.ActiveView.Id != plan.Id)
        {
            ui.ActiveView = plan;
            return;
        }
        var window = ui.GetOpenUIViews().First(v => v.ViewId == plan.Id);
        var walls = RoomRead.CutWalls(doc, level, RoomRead.PhaseOf(doc));
        if (to is null)                     // without "to": the walls zoomed to, so they are big enough to click; the points come next step
        {
            var ends = walls.SelectMany(w => new[] { ((LocationCurve)w.Location).Curve.GetEndPoint(0), ((LocationCurve)w.Location).Curve.GetEndPoint(1) }).ToList();
            if (ends.Count > 0)
            {
                var pad = 0.15 * Math.Max(ends.Max(q => q.X) - ends.Min(q => q.X), ends.Max(q => q.Y) - ends.Min(q => q.Y)) + 4;    // clear of the view's own bars
                window.ZoomAndCenterRectangle(new XYZ(ends.Min(q => q.X) - pad, ends.Min(q => q.Y) - pad, 0), new XYZ(ends.Max(q => q.X) + pad, ends.Max(q => q.Y) + pad, 0));
            }
            return;
        }
        List<List<XYZ>> outline;
        lock (RoomRead.Outlines)
            outline = RoomRead.Outlines.GetValueOrDefault(level.UniqueId) ?? [];
        double Off(XYZ q) => outline.Count == 0 ? double.MaxValue : outline.Min(loop => loop.Select((a, i) =>
        {
            var b = loop[(i + 1) % loop.Count];
            var d = b - a;
            var t = d.GetLength() < 1e-9 ? 0 : Math.Clamp((q - a).DotProduct(d) / d.DotProduct(d), 0, 1);
            return new XYZ(q.X, q.Y, 0).DistanceTo(new XYZ(a.X + d.X * t, a.Y + d.Y * t, 0));
        }).Min());
        var (r, up) = (plan.RightDirection, plan.UpDirection);
        var corners = window.GetZoomCorners();
        var box = window.GetWindowRectangle();
        var (u0, u1, v0, v1) = (corners[0].DotProduct(r), corners[1].DotProduct(r), corners[0].DotProduct(up), corners[1].DotProduct(up));
        var points = new JsonArray();
        var feet = RoomRead.Footprints(walls, 0);
        var covered = new HashSet<long>();              // one click for a wall built in layers: the tool picks its layers with it
        foreach (var w in walls)
        {
            if (covered.Contains(w.Id.Value))
                continue;
            var c = ((LocationCurve)w.Location).Curve;
            var doors = w.FindInserts(true, false, false, false).Select(doc.GetElement).Select(e => (e?.Location as LocationPoint)?.Point).OfType<XYZ>().ToList();
            var at = new[] { 0.5, 0.3, 0.7, 0.15, 0.85 }.Select(t => c.Evaluate(t, true))       // clear of its doors and windows
                .FirstOrDefault(q => doors.All(d => new XYZ(d.X - q.X, d.Y - q.Y, 0).GetLength() > 3.5)) ?? c.Evaluate(0.5, true);
            if (!every && (!feet.TryGetValue(w.Id.Value, out var ring) || ring.Min(Off) > 1.0))
                continue;                               // exterior: some of its footprint on the outline the area was measured inside
            covered.UnionWith(RoomRead.Layers(walls, w.Id.Value));
            var x = box.Left + (at.DotProduct(r) - u0) / (u1 - u0) * (box.Right - box.Left);
            var y = box.Bottom - (at.DotProduct(up) - v0) / (v1 - v0) * (box.Bottom - box.Top);
            points.Add(new JsonObject { ["wall"] = w.Id.Value, ["x"] = Math.Round(x), ["y"] = Math.Round(y) });
        }
        File.WriteAllText(to, new JsonObject { ["level"] = floor, ["points"] = points }.ToJsonString());
        Said.Add($"aim {floor}: {points.Count} of {walls.Count} walls");
    }

    /// <summary>A story's walls as seen from above, the walls picked for its outline and the outline measured: for a picture
    /// of where an outline is open.</summary>
    private static void Dump(Document doc, string floor, string to)
    {
        var level = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().First(l => l.Name == floor);
        var walls = RoomRead.CutWalls(doc, level, RoomRead.PhaseOf(doc));
        static JsonArray Ring(IEnumerable<XYZ> ring) => new([.. ring.Select(q => (JsonNode)new JsonArray(Math.Round(q.X, 3), Math.Round(q.Y, 3)))]);
        List<List<XYZ>> outline;
        lock (RoomRead.Outlines)
            outline = RoomRead.Outlines.GetValueOrDefault(level.UniqueId) ?? [];
        var picked = RoomRead.DrawnWalls(doc, level) ?? [];
        File.WriteAllText(to, new JsonObject
        {
            ["walls"] = new JsonObject(RoomRead.Footprints(walls, 0).Select(kv => KeyValuePair.Create(kv.Key.ToString(), (JsonNode?)Ring(kv.Value)))),
            ["kinds"] = new JsonObject(walls.Select(w => KeyValuePair.Create(w.Id.Value.ToString(), (JsonNode?)$"{w.WallType.Kind} {w.WallType.Name} {w.Width:0.###}"))),
            ["picked"] = new JsonArray([.. picked.Select(i => (JsonNode)i)]),
            ["outline"] = new JsonArray([.. outline.Select(l => (JsonNode)Ring(l))]),
            ["found"] = new JsonArray([.. (RoomRead.Found.GetValueOrDefault(level.UniqueId) ?? []).Select(l => (JsonNode)Ring(l))]),
            ["rooms"] = new JsonArray([.. new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Rooms).Cast<Autodesk.Revit.DB.Architecture.Room>()
                .Where(r => r.LevelId == level.Id && r.Area > 0 && r.Location is LocationPoint)
                .Select(r => (JsonNode)new JsonObject { ["name"] = r.Name, ["area"] = Math.Round(r.Area), ["at"] = Ring([((LocationPoint)r.Location).Point]) })]),
        }.ToJsonString());
        Said.Add($"dump {floor}: {walls.Count} walls, {picked.Count} picked");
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
        if (Of("aim") is { } floor && app.ActiveUIDocument is { } seen)
            Aim(seen, floor, Of("to"), s["all"] is not null);
        if (s["quit"] is not null)                                       // Revit closed, its models not saved
        {
            _quitting = true;
            File.WriteAllLines(Path.Combine(Work, "trial_result.txt"), [.. Said, "quitting", "done"]);
            app.PostCommand(RevitCommandId.LookupPostableCommandId(PostableCommand.ExitRevit));
        }
        if (Of("dump") is { } story && app.ActiveUIDocument?.Document is { } model)
            Dump(model, story, Of("to")!);
        if (s["state"] is not null)
            Said.Add($"{app.ActiveUIDocument?.Document.Title}; view {app.ActiveUIDocument?.ActiveView?.Name}; selected {app.ActiveUIDocument?.Selection.GetElementIds().Count}");
    }
}
