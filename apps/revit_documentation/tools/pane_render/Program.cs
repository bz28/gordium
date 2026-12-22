using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using GordiumDocs;

// script: {"read": <file>, "width": 326, "height": 900, "steps": [{"check": 1}, {"press": "Classroom (101)"}, {"pick": "r3"}, {"shot": "name"}]}
// The room marks an answer writes are kept in the read itself: Revit is stood in for.
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // args: <script.json> <out dir> <repo> [python.exe]; the Python given, else GORDIUM_PYTHON, else the repo's .venv
        var (script, outDir, repo) = (JsonNode.Parse(File.ReadAllText(args[0]))!, args[1], args[2]);
        var python = args.Length > 3 ? args[3]
            : Environment.GetEnvironmentVariable("GORDIUM_PYTHON") is { Length: > 0 } p ? p
            : Path.Combine(repo, ".venv", "Scripts", "python.exe");
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "settings.json"), new JsonObject
        {
            ["python"] = python,
            ["folder"] = Path.Combine(repo, "packages", "documentation_steps"),
        }.ToJsonString());
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var host = new Host { Read = (JsonObject)JsonNode.Parse(File.ReadAllText(script["read"]!.GetValue<string>()))! };
        var pane = new DocPane(host);
        host.Pane = pane;
        new Window
        {
            Content = pane, Width = script["width"]?.GetValue<double>() ?? 326, Height = script["height"]?.GetValue<double>() ?? 900,
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Left = -4000, Top = 0,
        }.Show();
        pane.Project(host.Read["project"]?.GetValue<string>());
        host.Plans();
        var bad = 0;
        foreach (var s in script["steps"]!.AsArray().Select(s => s!))
        {
            string? Of(string key) => s[key]?.GetValue<string>();
            if (s["check"] is not null) { if (pane.Ticked.Count == 0) pane.TickAll(); pane.Ask(); }
            if (Of("press") is { } name && !PaneHands.Press(pane, name)) { Console.WriteLine("not found: " + name); bad++; }
            if (Of("type") is { } box && !PaneHands.Type(pane, box, Of("text")!)) { Console.WriteLine("not found: " + box); bad++; }
            if (s["goto"]?.GetValue<int>() is { } step) pane.GoTo(step);            // a step come to without finishing the ones before
            if (Of("pick") is { } room) pane.Picked(room);
            if (Of("problem") is { } words) pane.Problem(words);
            if (s["busy"] is not null) pane.Busy();
            if (s["stale"] is not null) pane.Stale();
            if (s["scroll"]?.GetValue<double>() is { } to) PaneHands.Scroll(pane, to);
            PaneHands.Settle(pane);
            if (Of("shot") is { } shot) PaneHands.Shot(pane, Path.Combine(outDir, shot + ".png"));
        }
        Checker.Instance.Stop();
        Console.WriteLine(string.Join("\n", host.Said));
        return bad;
    }

    private sealed class Host : IDocActions, IExitPlan
    {
        public required JsonObject Read;
        public DocPane? Pane;
        public readonly List<string> Said = [];

        public void Check(IReadOnlyList<string> plans)
        {
            Said.Add("look at " + string.Join(", ", plans));
            Check(true);
        }

        public void OpenPlan(string plan) => Said.Add("open " + plan);

        public void Plans()
        {
            var rooms = Read["rooms"]!.AsArray().Select(r => r!["level"]?.GetValue<string>()).OfType<string>().CountBy(l => l).ToDictionary();
            Pane!.Plans([.. Read["levels"]!.AsArray().Select(l => (Id: l!["id"]!.GetValue<string>(), Name: l["name"]!.GetValue<string>()))
                .Select(l => new FloorPlan(l.Id, l.Name, l.Id, l.Name, rooms.GetValueOrDefault(l.Id)))]);
        }

        private void Check(bool asked) => Ask(new JsonObject { ["read"] = Read.DeepClone() }, a => Pane!.Answer(a, asked));

        private void Ask(JsonObject question, Action<JsonObject> then)
        {
            JsonObject answer;
            try { answer = Task.Run(() => Checker.Instance.Ask(question)).Result; }
            catch (AggregateException x)
            {
                Said.Add("problem: " + x.InnerException!.Message);
                Pane!.Problem(x.InnerException.Message);
                return;
            }
            then(answer);
        }

        public void Act(JsonObject action)
        {
            Said.Add(action.ToJsonString());
            Ask(new JsonObject { ["read"] = Read.DeepClone(), ["action"] = action.DeepClone() }, w =>
            {
                foreach (var one in w["writes"]!.AsArray().Select(x => x!))
                {
                    var (element, mark) = (one["element"]!.GetValue<string>(), one["mark"]!.GetValue<string>());
                    var on = mark == "connect" ? Read["connect"]!["doors"]!.AsArray().Concat(Read["connect"]!["rooms"]!.AsArray()).First(e => e!["id"]!.GetValue<string>() == element)!
                        : element == "project" ? Read["building"]! : Read["rooms"]!.AsArray().First(r => r!["id"]!.GetValue<string>() == element)!;
                    var text = one["text"]!.GetValue<string>();
                    if (mark == "occupant_schedule")           // step 05: Gordium's schedule made, as Occupants.cs would read it back
                        Read["occupant_schedule"] = new JsonObject { ["name"] = text, ["ours"] = true, ["count"] = "parameter", ["field"] = "Result" };
                    else if (mark is "occupant_function" or "occupant_factor" or "occupant_load" or "schedule_count")
                        (on["occupants"] ??= new JsonObject())[mark == "schedule_count" ? "schedule" : mark["occupant_".Length..]] = text.Length > 0 ? text : null;
                    else
                        on[mark] = text;
                }
                Check(false);
            });
        }

        public void Show(IReadOnlyList<string> elements, string? level, IReadOnlyList<(double X, double Y)> at) => Said.Add($"show {string.Join(",", elements)}");
        public void Place(string space) => Said.Add("place " + space);
        public void Plan(string level, bool any) => Said.Add($"plan {level}{(any ? " if none" : "")}");
        public void Routes(RouteDrawing drawing) => Said.Add($"routes {drawing.Routes.Count} ({string.Join(", ", drawing.Routes.GroupBy(r => r.State).Select(g => $"{g.Count()} {g.Key}"))}), doors {drawing.Doors.Count}");
        public void Paths(IReadOnlyList<PathLine> lines) => Said.Add($"paths {lines.Count}");
        public void Zoom(string level, double x0, double y0, double x1, double y1) => Said.Add($"zoom {x0:0},{y0:0} {x1:0},{y1:0}");
        public void Again() => Check(false);
        public void PickPoint(string room, string level) => Said.Add("pick a point in " + room);
        public void Preview(IReadOnlyList<Shade> shades, bool outlines = false) => Said.Add($"preview {shades.Count}{(outlines ? " with outlines" : "")}");

        /// <summary>Step 04's pick, with Revit stood in for: the wall or door in the read takes the type's name and rating;
        /// a room separation line becomes a wall of it.</summary>
        public void Retype(string element, string type)
        {
            Said.Add($"retype {element} {type}");
            var fire = Read["fire"]!;
            foreach (var (list, types) in new[] { ("walls", "wall_types"), ("doors", "door_types") })
                if (fire[list]!.AsArray().FirstOrDefault(e => e!["id"]!.GetValue<string>() == element) is { } e
                    && fire[types]!.AsArray().FirstOrDefault(t => t!["id"]!.GetValue<string>() == type) is { } t)
                {
                    var line = e["kind"]?.GetValue<string>() == "line";
                    (e["kind"], e["type"], e["type_id"], e["rating"]) = (list == "walls" ? "wall" : e["kind"]?.DeepClone(), t["name"]!.DeepClone(), type, t["rating"]?.DeepClone());
                    var name = t["name"]!.GetValue<string>();
                    Ask(new JsonObject { ["read"] = Read.DeepClone() }, a =>
                    {
                        Pane!.Answer(a);
                        Pane.FireNote(line ? $"Wall placed in the model as {name}, where the room separation line was. Ctrl+Z in Revit undoes it."
                            : $"{(list == "walls" ? "Wall" : "Door")} changed in the model to {name}. Ctrl+Z in Revit undoes it.");
                    });
                }
        }
    }
}
