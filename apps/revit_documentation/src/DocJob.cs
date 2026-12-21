using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;

namespace GordiumDocs;

/// <summary>Revit's side of the pane. A click asks for work; Revit runs it when it is free (an external event); the checker
/// is asked off Revit's thread, so Revit never waits on it.</summary>
internal sealed class DocJob : IExternalEventHandler, IDocActions
{
    internal static readonly DocJob Instance = new();
    private readonly ConcurrentQueue<Action<UIApplication>> _todo = new();
    private ExternalEvent _event = null!;
    private DocPane? _pane;
    private Document? _doc;
    private IReadOnlyList<string> _plans = [];     // the floor plans the architect said to look at
    private bool _changed;                  // the model changed since it was last read
    private bool _unseen;                   // the model changed (ours or the architect's) since the answer drawn was read
    private bool _ours;                     // Revit's selection or model is being changed by us, not the architect

    internal DocPane Pane => _pane ??= new DocPane(this);
    internal bool Working { get; private set; }
    internal bool Open => _doc is { IsValidObject: true };
    internal JsonObject? Last { get; private set; }

    internal void Start() => _event = ExternalEvent.Create(this);

    public string GetName() => "Gordium Documentation";

    internal void Do(Action<UIApplication> work)
    {
        _todo.Enqueue(work);
        _event.Raise();
    }

    public void Execute(UIApplication app)
    {
        for (var n = _todo.Count; n > 0 && _todo.TryDequeue(out var work); n--)     // what these ask for waits for Revit's next turn
            Guard(() => work(app));
    }

    internal void Guard(Action work)
    {
        try { work(); }
        catch (Exception x)
        {
            Settings.Log(x.ToString());
            Wrong(x.Message);
        }
    }

    /// <summary>Work that ended without an answer: the answer drawn stays, marked if the model changed since it was read
    /// (by the architect, by an undo, or by our own write) and no answer read since has been drawn.</summary>
    private void Wrong(string words)
    {
        Working = false;
        Pane.Problem(words);
        if (_unseen)
            Pane.Stale();
    }

    // ---- what Revit tells us ------------------------------------------------------------------------------------------

    /// <summary>The project in front. Another one: the pane starts again on it. A family in front leaves the pane as it is.</summary>
    internal void Seen(Document? doc)
    {
        if (doc is { IsFamilyDocument: true })
            return;
        if (doc is null ? _doc is null : Open && doc.Equals(_doc))
        {
            Pane.Back();
            if (Pane.Picking && doc is not null && !Working)
                Plans();                    // a plan just made, or rooms just placed
            if (_shades.Count > 0 && doc is not null)
                On(ui => PlanBadges.Show(ui, _shades));      // another view of it may be in front
            return;
        }
        _doc = doc;
        Working = false;
        PlanPreview.Instance.Clear();
        PlanBadges.Clear();
        _shades = [];
        _plans = [];
        Pane.Project(doc?.Title);
        if (doc is not null)
            On(ui => Told(ui.Document, Kept(ui.Document)));
    }

    internal void Changed(Document doc, bool undone, IEnumerable<string> names)
    {
        if (_ours || !Open || !doc.Equals(_doc))
            return;
        _changed = true;
        _unseen = true;
        if (Working || !Pane.Checked)       // said once the answer being worked out is in
            return;
        if (undone && names.Any(n => n.StartsWith("Gordium: ", StringComparison.Ordinal)))
            Check(false);                   // a click of the pane's taken back: the pane follows
        else
            Pane.Stale();
    }

    internal void Picked(Document doc, ISet<ElementId> picked)
    {
        if (!_ours && picked.Count == 1 && Open && doc.Equals(_doc) && doc.GetElement(picked.First()) is { } e
            && (e as Room ?? (e as RoomTag)?.Room) is { } room)
        {
            Pane.Picked(room.UniqueId);
            On(ui => PlanPreview.Instance.Open(ui, [room]));
        }
    }

    // ---- what the pane asks -------------------------------------------------------------------------------------------

    /// <summary>Work on the project the click was made in. With another one in front by the time Revit is free, nothing is
    /// done: the pane has started again on that one.</summary>
    private void On(Action<UIDocument> work)
    {
        var asked = _doc;
        Do(app =>
        {
            var ui = app.ActiveUIDocument;
            if (ui?.Document.IsFamilyDocument == true)
                throw new InvalidOperationException("a family is in front: go back to the project");
            if (ui is null ? _doc is not null : !Open || !ui.Document.Equals(_doc))     // the same one: nothing to see, or this would ask for itself for ever
                Seen(ui?.Document);
            if (ui is null)
                throw new InvalidOperationException("open a project first");
            if (asked is null || asked.IsValidObject && asked.Equals(_doc))
                work(ui);
        });
    }

    public void Check(IReadOnlyList<string> plans)
    {
        _plans = plans;
        On(ui => Keep(ui.Document, plans));
        Check(true);
    }

    public void Plans() => On(ui => Told(ui.Document));

    private void Told(Document doc, IEnumerable<string>? kept = null)
    {
        var rooms = RoomRead.PerLevel(doc);
        Pane.Plans([.. FloorPlans(doc).Where(v => v.GenLevel is not null && v.GetPrimaryViewId() == ElementId.InvalidElementId)
            .OrderBy(v => v.GenLevel.Elevation).ThenBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(v => new FloorPlan(v.UniqueId, v.Name, v.GenLevel.UniqueId, v.GenLevel.Name, rooms.GetValueOrDefault(v.GenLevel.UniqueId)))], kept);
    }

    public void OpenPlan(string plan) => On(ui =>
    {
        if (ui.Document.GetElement(plan) is ViewPlan on && on.Id != Front(ui)?.Id)
            ui.ActiveView = on;
    });

    // the floor plans ticked for each file, kept on this computer and never in the model
    private static readonly string Ticks = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GordiumDocs", "floor_plans.json");

    private static Dictionary<string, List<string>> AllKept()
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, List<string>>>(File.ReadAllText(Ticks)) ?? []; }
        catch (Exception x) when (x is IOException or JsonException or UnauthorizedAccessException) { return []; }
    }

    private static List<string> Kept(Document doc) => doc.PathName is { Length: > 0 } path ? AllKept().GetValueOrDefault(path) ?? [] : [];

    private static void Keep(Document doc, IReadOnlyList<string> plans)
    {
        if (doc.PathName is not { Length: > 0 } path)
            return;
        var all = AllKept();
        all[path] = [.. plans];
        try { File.WriteAllText(Ticks, JsonSerializer.Serialize(all)); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { Settings.Log(x.ToString()); }       // asked again next time
    }

    /// <summary>The levels of the floor plans ticked that are still in the model.</summary>
    private HashSet<string> Levels(Document doc)
    {
        var on = _plans.Select(doc.GetElement).OfType<ViewPlan>().Select(v => v.GenLevel?.UniqueId).OfType<string>().ToHashSet();
        return on.Count > 0 ? on : throw new InvalidOperationException("those floor plans aren't in the project any more: choose again");
    }

    private void Check(bool asked)
    {
        Pane.Busy();
        Working = true;
        On(ui => CheckNow(ui.Document, asked: asked));
    }

    private void CheckNow(Document doc, string? notice = null, bool asked = false) => Ask(doc, new JsonObject { ["read"] = Read(doc) }, answer =>
    {
        Pane.Answer(answer, asked);
        if (notice is not null)
            Pane.Problem(notice);
    });

    private JsonObject Read(Document doc)
    {
        _ours = true;                       // reading the enclosed areas opens a transaction that is rolled back
        try
        {
            Last = RoomRead.Read(doc, Levels(doc));
            _changed = false;               // only a read that worked has seen the changes
        }
        finally { _ours = false; }
        return (JsonObject)Last.DeepClone();
    }

    private async void Ask(Document doc, JsonObject question, Action<JsonObject> then)
    {
        Working = true;
        JsonObject? answer = null;
        var wrong = "";
        try { answer = await Task.Run(() => Checker.Instance.Ask(question)); }
        catch (Exception x)
        {
            Settings.Log(x.ToString());
            wrong = x.Message;
        }
        if (!Open || !doc.IsValidObject || !doc.Equals(_doc))
            return;                         // another project came to the front meanwhile
        Working = false;
        if (answer is null)
            Wrong(wrong);
        else
            Guard(() =>
            {
                then(answer);
                if (!Working)
                    _unseen = _changed;     // what the answer just drawn hasn't seen: changes since its read
                if (_changed && !Working)
                    Pane.Stale();
            });
    }

    /// <summary>What a click writes is worked out from the model as it is now, not as it was when last checked; then it is
    /// written in one undo, read back and checked.</summary>
    public void Act(JsonObject action)
    {
        Pane.Busy();
        Working = true;
        On(ui =>
        {
            var doc = ui.Document;
            if (doc.IsReadOnly)
                throw new InvalidOperationException("this project is read-only: save a copy to confirm in");
            Ask(doc, new JsonObject { ["read"] = Read(doc), ["action"] = action }, writes =>
            {
                Working = true;
                On(_ =>
                {
                    if (_changed)
                        throw new InvalidOperationException("the model changed meanwhile: nothing was written");
                    var held = TakenBy(doc, writes);
                    var unsaid = Write(doc, writes, held);
                    CheckNow(doc, held.Count == 0
                        ? unsaid == 0 ? null : $"Occupancy not filled in for {unsaid} {(unsaid == 1 ? "room" : "rooms")}: in a Revit group or key schedule"
                        : $"{held.Count} {(held.Count == 1 ? "room was" : "rooms were")} not changed: checked out by {string.Join(", ", held.Values.Distinct())}");
                });
            });
        });
    }

    /// <summary>In a shared model, the elements someone else has checked out, and who: left as they are, the rest written.</summary>
    private static Dictionary<string, string> TakenBy(Document doc, JsonObject writes)
    {
        var held = new Dictionary<string, string>();
        if (!doc.IsWorkshared)
            return held;
        var all = writes["writes"]!.AsArray().Select(w => w!["element"]!.GetValue<string>()).Distinct().ToList();
        foreach (var id in all)
            if ((id == "project" ? doc.ProjectInformation : doc.GetElement(id)) is { } e
                && WorksharingUtils.GetCheckoutStatus(doc, e.Id, out var owner) == CheckoutStatus.OwnedByOtherUser)
                held[id] = owner;
        if (held.Count == all.Count && all.Count > 0)
            throw new InvalidOperationException($"checked out by {string.Join(", ", held.Values.Distinct())}: nothing was changed");
        return held;
    }

    private static bool InCopies(Document doc, Element e) => doc.GetElement(e.GroupId) is Group { GroupType.Groups.Size: > 1 };

    /// <summary>Written in one undo; how many rooms' own Occupancy couldn't be.</summary>
    private int Write(Document doc, JsonObject writes, Dictionary<string, string> held)
    {
        var unsaid = 0;
        InOneUndo(doc, "Gordium: " + writes["undo"], () =>
        {
            DocMarks.Bind(doc);
            doc.Regenerate();
            foreach (var w in writes["writes"]!.AsArray().Select(w => w!))
            {
                var (element, mark, text) = (w["element"]!.GetValue<string>(), w["mark"]!.GetValue<string>(), w["text"]!.GetValue<string>());
                if (held.ContainsKey(element))
                    continue;
                var on = element == "project" ? doc.ProjectInformation : doc.GetElement(element);
                var p = mark switch
                {
                    "use" => on?.get_Parameter(DocMarks.Use.Guid),
                    "facts" => on?.get_Parameter(DocMarks.Answers.Guid),
                    "group" => on?.get_Parameter(DocMarks.OccupancyGroup.Guid),
                    "not_rooms" => on?.get_Parameter(DocMarks.NotRooms.Guid),
                    "mixed_use" => on?.get_Parameter(DocMarks.MixedUse.Guid),
                    "occupancy" => on?.get_Parameter(BuiltInParameter.ROOM_OCCUPANCY),
                    _ => throw new InvalidOperationException("the checker named a mark this add-in doesn't know: " + mark),
                };
                if (mark == "occupancy" && (p is null or { IsReadOnly: true } || InCopies(doc, on!)))
                {
                    if ((p?.AsString() ?? "") != text)
                        unsaid++;               // a key schedule sets it, or Revit keeps it alike in every copy of a group
                    continue;                   // the approval is kept all the same
                }
                if (p is null || p.IsReadOnly)
                    throw new InvalidOperationException("Revit didn't let a mark be written: nothing was changed");
                p.Set(text);
                if ((p.AsString() ?? "") != text)
                    throw new InvalidOperationException("a mark didn't read back as written: nothing was changed");
            }
        });
        return unsaid;
    }

    private void InOneUndo(Document doc, string name, Action work)
    {
        _ours = true;
        try
        {
            using var t = new Transaction(doc, name);
            t.Start();
            work();
            if (t.Commit() != TransactionStatus.Committed)
                throw new InvalidOperationException("Revit didn't keep the change: nothing was changed");
            _unseen = true;
        }
        finally { _ours = false; }
    }

    public void Place(string space)
    {
        Pane.Busy();
        Working = true;
        On(ui =>
        {
            var doc = ui.Document;
            if (doc.IsReadOnly)
                throw new InvalidOperationException("this project is read-only: save a copy to place rooms in");
            var placed = "";
            InOneUndo(doc, "Gordium: Place room", () => placed = RoomRead.Place(doc, space).UniqueId);
            Ask(doc, new JsonObject { ["read"] = Read(doc) }, answer =>
            {
                Pane.Answer(answer);
                Pane.Picked(placed);
            });
        });
    }

    public void Plan(string level, bool any) => On(ui =>
    {
        var front = Front(ui);
        if (any && front is not null && _plans.Contains(front.UniqueId))
            return;
        if (ui.Document.GetElement(level) is Level on && PlanOf(ui, on) is { } plan && plan.Id != front?.Id)
            ui.ActiveView = plan;
    });

    /// <summary>Step 03: the architect draws a story's outline. Its plan comes to the front with every wall a plan cuts lit up;
    /// each wall clicked joins the orange outline (Shift+click takes it off), redrawn at once; Esc ends it, and the walls
    /// picked are saved, as any other answer is, in one undo. None picked: the outline drawn is taken back.</summary>
    public void DrawOutline(string level) => On(ui =>
    {
        if (ui.Document.IsReadOnly)
            throw new InvalidOperationException("this project is read-only: save a copy to draw in");
        if (ui.Document.GetElement(level) is not Level on)
            throw new InvalidOperationException("that level isn't in the model any more: check again");
        if (PlanOf(ui, on) is not { } plan)
            throw new InvalidOperationException($"{on.Name} has no floor plan to draw on");
        if (Front(ui)?.Id != plan.Id)
            ui.ActiveView = plan;
        On(front => Trace(front, on));      // once Revit has the plan in front
    });

    private void Trace(UIDocument ui, Level level)
    {
        var doc = ui.Document;
        var walls = RoomRead.CutWalls(doc, level, RoomRead.PhaseOf(doc));
        var can = walls.Select(w => w.Id.Value).ToHashSet();
        var lit = RoomRead.Footprints(walls, level.ProjectElevation);
        var before = RoomRead.DrawnWalls(doc, level) ?? [];
        var picked = before.Where(can.Contains).ToList();
        void Show() => PlanPreview.Instance.Tracing(ui, level.UniqueId, [.. lit.Values],
            picked.Count == 0 ? [] : RoomRead.Enclosed(doc, level, picked, walls).Loops);
        Pane.Drawing(level.Name);
        Settings.Log($"tracing {level.Name}: {can.Count} walls lit");
        try
        {
            Show();
            while (true)
            {
                Reference got;
                try
                {
                    got = ui.Selection.PickObject(Autodesk.Revit.UI.Selection.ObjectType.Element, new Walls(can),
                        "Gordium: click each wall around the area (Shift+click takes one off); Esc when done");
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException) { break; }
                // a wall built in layers (a core and its finish, each its own wall) is picked or left out as one
                var layers = RoomRead.Layers(walls, got.ElementId.Value);
                if ((GetKeyState(0x10) & 0x8000) != 0)          // Shift+click takes off, as in Revit's own selection
                    picked.RemoveAll(layers.Contains);
                else
                    picked.AddRange(layers.Where(i => !picked.Contains(i)));
                Show();
            }
        }
        finally
        {
            PlanPreview.Instance.Tracing(ui, null, null, null);
            Pane.Drawing(null);
        }
        if (string.Join("/", picked) != string.Join("/", before))
            Act(new JsonObject { ["do"] = "mixed", ["level"] = level.UniqueId, ["key"] = "walls", ["value"] = picked.Count == 0 ? null : string.Join("/", picked) });
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern short GetKeyState(int key);

    /// <summary>Only the walls lit up can be picked.</summary>
    private sealed class Walls(HashSet<long> can) : Autodesk.Revit.UI.Selection.ISelectionFilter
    {
        public bool AllowElement(Element e) => e is Wall && can.Contains(e.Id.Value);
        public bool AllowReference(Reference r, XYZ p) => false;
    }

    private IReadOnlyList<Shade> _shades = [];

    public void Preview(IReadOnlyList<Shade> shades, bool outlines = false) => Do(app =>
    {
        if (app.ActiveUIDocument is { } ui && Open && ui.Document.Equals(_doc))
        {
            _shades = shades;
            PlanPreview.Instance.Set(ui, shades);
            lock (RoomRead.Outlines)
                PlanPreview.Instance.Outline(ui, outlines ? new(RoomRead.Outlines) : []);
            PlanBadges.Show(ui, shades);
        }
    });

    public void Show(IReadOnlyList<string> elements, string? level, IReadOnlyList<(double X, double Y)> at) => On(ui =>
    {
        var found = elements.Select(ui.Document.GetElement).OfType<Element>().ToList();
        Select(ui, found);
        var rooms = found.OfType<Room>().Where(r => r.Location is not null).ToList();
        PlanPreview.Instance.Open(ui, rooms);
        var on = rooms.FirstOrDefault()?.Level ?? (level is null ? null : ui.Document.GetElement(level) as Level);
        if (on is null || rooms.Count + at.Count == 0 || PlanOf(ui, on) is not { } plan)
            return;
        if (ui.ActiveView.Id != plan.Id)
            ui.ActiveView = plan;
        if (rooms.Count > 0)
            return;                         // shaded where they are: the architect's view is never moved for a room
        var corners = at.SelectMany(p => new XYZ[] { new(p.X - 5, p.Y - 5, 0), new(p.X + 5, p.Y + 5, 0) }).ToList();     // a space with no Room has nothing to shade
        if (corners.Count > 0)
            On(front =>                     // after Revit has laid out a plan just opened
            {
                if (front.GetOpenUIViews().FirstOrDefault(v => v.ViewId == plan.Id) is { } window)
                    Bring(window, corners.Min(c => c.X), corners.Min(c => c.Y), corners.Max(c => c.X), corners.Max(c => c.Y));
            });
    });

    private void Select(UIDocument ui, IEnumerable<Element> elements)
    {
        _ours = true;
        try { ui.Selection.SetElementIds([.. elements.Select(e => e.Id)]); }
        finally { _ours = false; }
    }

    /// <summary>The window moved to a place, only when it isn't already in plain sight.</summary>
    private static void Bring(UIView window, double x0, double y0, double x1, double y1)
    {
        var seen = window.GetZoomCorners();
        if (seen[0].X < x0 && seen[0].Y < y0 && seen[1].X > x1 && seen[1].Y > y1 && (x1 - x0) * 6 > seen[1].X - seen[0].X)
            return;
        var pad = Math.Max(Math.Max(x1 - x0, y1 - y0), 10);
        window.ZoomAndCenterRectangle(new XYZ(x0 - pad, y0 - pad, 0), new XYZ(x1 + pad, y1 + pad, 0));
    }

    /// <summary>The view in front; with the Project Browser clicked, Revit calls that the active view.</summary>
    private static View? Front(UIDocument ui) =>
        ui.ActiveView is { ViewType: ViewType.ProjectBrowser or ViewType.SystemBrowser } ? ui.ActiveGraphicalView : ui.ActiveView;

    internal static IEnumerable<ViewPlan> FloorPlans(Document doc) => new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>()
        .Where(v => !v.IsTemplate && v.ViewType == ViewType.FloorPlan);

    /// <summary>The plan to show a level on: the one in front when it is that level's, else the one ticked.</summary>
    private ViewPlan? PlanOf(UIDocument ui, Level level) =>
        Front(ui) is ViewPlan { IsTemplate: false, ViewType: ViewType.FloorPlan } front && front.GenLevel?.Id == level.Id ? front
        : FloorPlans(ui.Document).Where(v => v.GenLevel?.Id == level.Id).OrderBy(v => !_plans.Contains(v.UniqueId)).ThenBy(v => v.GetPrimaryViewId() != ElementId.InvalidElementId).ThenBy(v => v.Name != v.GenLevel?.Name).ThenBy(v => v.Id.Value).FirstOrDefault();
}
