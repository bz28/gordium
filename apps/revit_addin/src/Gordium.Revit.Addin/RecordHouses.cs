using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Gordium.Revit.Reading;
using Gordium.Worker;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;
using RevitApplication = Autodesk.Revit.ApplicationServices.Application;

namespace Gordium.Revit.Addin;

/// <summary>
/// Interior conformance in Revit (docs/revit/revit_interior_reading_design.md, section 6; section 7, steps 3 and 4): each
/// hand-worked house of the step drawn in a new Revit project by <see cref="HouseDraw"/>, read exactly as a check would
/// read it (<see cref="RevitInterior"/>, then <see cref="InteriorReader"/>), recorded to
/// test_data/interior_houses/recorded/revit/&lt;house&gt;.json, and judged by the same rules CI applies
/// (<c>python -m model_measurement.interior.recordings check</c>). Which houses: those named in
/// %LOCALAPPDATA%\Gordium\trial\interior_request.json (<c>{"houses": [...]}</c>), else every house of the step. The
/// earlier recording of a house is deleted before it is drawn, so a run that fails leaves no recording CI could take
/// for this one's. Asked for by the button, or by that file appearing while Revit is idle (App.OnIdling).
/// </summary>
[Transaction(TransactionMode.Manual)]
public sealed class RecordHousesCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        try
        {
            var lines = Run(commandData.Application.Application, Requested(RequestPath));
            TaskDialog.Show("Gordium: record interior houses", string.Join("\n", lines) + $"\n\nLogged to {Trial.LogPath()}");
            return Result.Succeeded;
        }
        catch (Exception e)
        {
            Trial.Log("record_houses", new Dictionary<string, object?> { ["error"] = $"{e.GetType().Name}: {e.Message}" });
            TaskDialog.Show("Gordium: record interior houses", $"Failed: {e.GetType().Name}\n{e.Message}");
            message = e.Message;
            return Result.Failed;
        }
    }

    /// <summary>The request file: <c>{"houses": ["1_ranch_compliant", ...]}</c>, or <c>{}</c> for every house of the
    /// step. Written by whoever runs the trial; taken (renamed) by App.OnIdling before it runs, so it runs once.</summary>
    internal static string RequestPath => Path.Combine(Path.GetDirectoryName(Trial.LogPath())!, "interior_request.json");

    internal static HashSet<string>? Requested(string path) =>
        File.Exists(path) && JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8))?["houses"] is JsonArray houses
            ? houses.Select(h => h!.GetValue<string>()).ToHashSet()
            : null;

    /// <summary>Records the houses named (every house of the step for null): one line each, every result logged.</summary>
    internal static List<string> Run(RevitApplication app, HashSet<string>? wanted)
    {
        var clone = Trial.Clone();
        var python = Trial.Python(clone);
        var drawings = PythonOnce.Run(python, clone, ["-m", "model_measurement.interior.recordings", "draw"], TimeSpan.FromMinutes(2), Trial.PythonEnvironment(clone))
            .Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonNode.Parse(l)!.AsObject()).ToList();
        if (wanted is not null && wanted.Except(drawings.Select(d => d["house"]!.GetValue<string>())).ToList() is { Count: > 0 } unknown)
            throw new InvalidOperationException("not a house of this step: " + string.Join(", ", unknown));
        var lines = new List<string>();
        foreach (var house in drawings)
        {
            if (wanted is null || wanted.Contains(house["house"]!.GetValue<string>()))
                lines.Add(Record(app, clone, python, house));
        }
        Trial.Log("record_houses_done", new Dictionary<string, object?> { ["houses"] = lines });
        return lines;
    }

    private static string Record(RevitApplication app, string clone, string python, JsonObject house)
    {
        var name = house["house"]!.GetValue<string>();
        var log = new Dictionary<string, object?> { ["house"] = name, ["not_drawn"] = house["not_drawn"]?.ToJsonString() };
        var path = Path.Combine(clone, "test_data", "interior_houses", "recorded", "revit", name + ".json");
        Document? doc = null;
        try
        {
            if (File.Exists(path))
                File.Delete(path);                            // never an earlier run's recording left as this one's
            var sw = Stopwatch.StartNew();
            doc = app.NewProjectDocument(UnitSystem.Imperial);
            var drawn = new List<string>();
            log["drawing_notes"] = house["notes"]?.ToJsonString();
            log["drawn"] = drawn;
            var ids = HouseDraw.Draw(app, doc, house, drawn);
            log["draw_s"] = sw.Elapsed.TotalSeconds;
            sw.Restart();
            // where the read's time went (the log's read_steps; never in the recording)
            var steps = new ReadSteps();
            RevitModel model;
            InteriorReadResult read;
            using (ReadSteps.Begin(steps))
            {
                try
                {
                    model = ReadSteps.Time("inside", () => RevitInterior.Model(doc));
                    read = ReadSteps.Time("interior_reader", () => InteriorReader.Read(model));
                }
                finally
                {
                    log["read_steps"] = steps.ToLog();
                }
            }
            log["read_s"] = sw.Elapsed.TotalSeconds;
            var recording = new JsonObject
            {
                ["host"] = "revit",
                ["house"] = name,
                ["step"] = house["step"]!.GetValue<int>(),
                ["recorded"] = new JsonObject
                {
                    ["by"] = "Gordium add-in, Record interior houses (Windows trial)",
                    ["date"] = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    ["tool"] = $"{app.VersionName} ({app.SubVersionNumber}), Gordium add-in (trial)",
                },
                ["ids"] = new JsonObject(ids.Select(p => KeyValuePair.Create(p.Key, (JsonNode?)p.Value))),
                ["interior"] = read.Interior.DeepClone(),
                ["rooms_not_read"] = new JsonArray(read.RoomsNotRead.Select(w => (JsonNode?)w).ToArray()),
                ["openings_not_read"] = new JsonArray(read.OpeningsNotRead.Select(w => (JsonNode?)w).ToArray()),
                ["stairs_not_read"] = new JsonArray(read.StairsNotRead.Select(w => (JsonNode?)w).ToArray()),
                ["doors_not_read"] = new JsonArray(read.DoorsNotRead.Select(w => (JsonNode?)w).ToArray()),
                ["guards_not_read"] = new JsonArray(read.GuardsNotRead.Select(w => (JsonNode?)w).ToArray()),
                ["drawing_notes"] = house["notes"]?.DeepClone(),
                ["drawn"] = new JsonArray(drawn.Select(w => (JsonNode?)w).ToArray()),
                ["notes"] = new JsonArray(read.Notes.Select(n => (JsonNode)new JsonObject
                {
                    ["part"] = n.Part, ["field"] = n.Field, ["why"] = n.Why,
                }).ToArray()),
                ["evidence"] = read.Evidence.DeepClone(),
                ["revit_layer"] = new JsonArray(model.Interior!.Diagnostics.Select(d => (JsonNode?)d).ToArray()),
            };
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, recording.ToJsonString(new JsonSerializerOptions { WriteIndented = true, NewLine = "\n" }) + "\n",
                              new UTF8Encoding(false));
            sw.Restart();
            var problems = JsonNode.Parse(PythonOnce.Run(python, clone,
                ["-m", "model_measurement.interior.recordings", "check", path], TimeSpan.FromMinutes(2), Trial.PythonEnvironment(clone)))!.AsArray();
            log["check_s"] = sw.Elapsed.TotalSeconds;
            log["problems"] = problems.Select(p => p!.GetValue<string>()).ToList();
            log["notes"] = read.Notes.Select(n => $"{n.Part} {n.Field}: {n.Why}").ToList();
            log["rooms_not_read"] = read.RoomsNotRead;
            log["unknown_spaces"] = read.UnknownSpaces;
            log["level_conflicts"] = read.LevelConflicts;
            log["not_a_stair_conflicts"] = read.NotAStairConflicts;
            log["not_a_stair"] = read.NotAStair;
            log["openings_not_read"] = read.OpeningsNotRead;
            log["stairs_not_read"] = read.StairsNotRead;
            log["doors_not_read"] = read.DoorsNotRead;
            log["guards_not_read"] = read.GuardsNotRead;
            log["has_none"] = read.Ticks.Where(t => t.Ticked is not null).Select(t => t.Sent ? $"{t.Kind.Kind}: sent" : $"{t.Kind.Kind}: " + string.Join("; ", t.WhyNot)).ToList();
            log["evidence"] = read.Evidence.ToJsonString();
            log["revit_layer"] = model.Interior!.Diagnostics;
            log["railings"] = (model.Interior!.Railings ?? []).SelectMany(r => r.Diagnostics).ToList();
            Trial.Log("record_house", log);
            return problems.Count == 0 ? $"{name}: OK" : $"{name}: {problems.Count} problem(s): {problems[0]}";
        }
        catch (Exception e)
        {
            log["error"] = $"{e.GetType().Name}: {e.Message}";
            log["where"] = e.StackTrace?.Split('\n').Take(6).Select(l => l.Trim()).ToList();
            Trial.Log("record_house", log);
            return $"{name}: failed ({e.GetType().Name}: {e.Message})";
        }
        finally
        {
            doc?.Close(false);
        }
    }
}

/// <summary>"Read inside": what the interior reader would send for the open project, and why anything is left out,
/// shown and logged (the description itself in the log). A reading only: nothing is sent to the checker yet, and the
/// one transaction it opens (Revit works out enclosed areas only in a document it can change) is rolled back.</summary>
[Transaction(TransactionMode.Manual)]
public sealed class ReadInteriorCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var doc = commandData.Application.ActiveUIDocument?.Document;
        if (doc is null || doc.IsFamilyDocument)
        {
            TaskDialog.Show("Gordium: read inside", "Open a project (not a family) to read its inside.");
            return Result.Cancelled;
        }
        var log = new Dictionary<string, object?> { ["document"] = doc.Title };
        try
        {
            var (shown, _) = Read(doc, log);
            TaskDialog.Show("Gordium: read inside", shown + $"\n\nLogged to {Trial.LogPath()}");
            return Result.Succeeded;
        }
        catch (Exception e)
        {
            TaskDialog.Show("Gordium: read inside", $"Failed: {e.GetType().Name}\n{e.Message}");
            message = e.Message;
            return Result.Failed;
        }
    }

    /// <summary>A real model read by request file while Revit is idle, no clicks (read_inside_request.json:
    /// <c>{"model": "&lt;path&gt;.rvt"}</c>): opened, read as Read inside reads it, logged, closed unsaved.</summary>
    internal static string RequestPath => Path.Combine(Path.GetDirectoryName(Trial.LogPath())!, "read_inside_request.json");

    internal static void RunRequest(Autodesk.Revit.ApplicationServices.Application app, string requestFile)
    {
        var path = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(requestFile, System.Text.Encoding.UTF8))!["model"]!.GetValue<string>();
        var doc = app.OpenDocumentFile(path);
        try
        {
            var log = new Dictionary<string, object?> { ["document"] = doc.Title, ["file"] = path };
            try
            {
                Read(doc, log);
            }
            catch (Exception)
            {
                // logged by Read
            }
        }
        finally
        {
            doc.Close(false);
        }
    }

    /// <summary>Reads the open project's inside, logs everything (an error with where it happened), and gives the
    /// dialog's words.</summary>
    private static (string Shown, InteriorReadResult Read) Read(Document doc, Dictionary<string, object?> log)
    {
        try
        {
            var sw = Stopwatch.StartNew();
            // where the read's time went (the log's read_steps)
            var steps = new ReadSteps();
            RevitModel model;
            InteriorReadResult read;
            using (ReadSteps.Begin(steps))
            {
                try
                {
                    model = ReadSteps.Time("inside", () => RevitInterior.Model(doc));
                    read = ReadSteps.Time("interior_reader", () => InteriorReader.Read(model));
                }
                finally
                {
                    log["read_steps"] = steps.ToLog();
                }
            }
            log["read_s"] = sw.Elapsed.TotalSeconds;
            log["rooms_not_read"] = read.RoomsNotRead;
            log["unknown_spaces"] = read.UnknownSpaces;
            log["level_conflicts"] = read.LevelConflicts;
            log["not_a_stair_conflicts"] = read.NotAStairConflicts;
            log["not_a_stair"] = read.NotAStair;
            log["openings_not_read"] = read.OpeningsNotRead;
            log["stairs_not_read"] = read.StairsNotRead;
            log["doors_not_read"] = read.DoorsNotRead;
            log["guards_not_read"] = read.GuardsNotRead;
            log["has_none"] = read.Ticks.Select(t => t.Sent ? $"{t.Kind.Kind}: sent" : $"{t.Kind.Kind}: " + string.Join("; ", t.WhyNot)).ToList();
            log["notes"] = read.Notes.Select(n => $"{n.Part} {n.Field}: {n.Why}").ToList();
            log["route_notes"] = read.RouteNotes.Select(n => $"{n.Part} {n.Field}: {n.Why}").ToList();
            log["evidence"] = read.Evidence.ToJsonString();
            log["routes"] = RouteReader.Summary(read);       // the escape routes' fields, counted (section 10)
            log["revit_layer"] = model.Interior!.Diagnostics;
            // every element that could be a stair, by id (the dialog and the marking list count them by type)
            var asked = StairReader.NotAStairSuggestions(model).DistinctBy(x => x.Id).ToDictionary(x => x.Id, x => x.Says, StringComparer.Ordinal);
            log["stair_candidates"] = model.Interior.StairCandidates.Select(c =>
                $"{c.UniqueId} {c.BuiltInCategory.Replace("OST_", "")} \"{c.Name}\": {c.Kind}" +
                (c.NestedIn is { Count: > 0 } up ? " nested in " + string.Join(" in ", up.Select(h => $"{h.BuiltInCategory.Replace("OST_", "")} {h.UniqueId}")) : "") +
                (StairReader.InsideWindowOrDoor(c) ? " (inside its window or door: not a stair)" : "") +
                (StairReader.ClearedByArchitect(c) ? $" (marked {Marks.NotAStair.Quoted} Yes: cleared by the architect)" : "") +
                (asked.TryGetValue(c.UniqueId, out var says) ? $" ({says}: only suggested no stair, asked in the pane, not cleared)" : "")).ToList();
            log["interior"] = read.Interior.ToJsonString();
            // the trial's own look at every stair's flights, read whatever stops them being sent (the tick, a blocker):
            // what each would read, with its notes and evidence, for the log only (never sent to the checker)
            try
            {
                var anywayNotes = new List<InteriorNote>();
                var anywayEvidence = new JsonObject();
                log["stair_flights_anyway"] = StairReader.Flights(model, anywayNotes, anywayEvidence).ToJsonString();
                log["stair_flights_anyway_notes"] = anywayNotes.Select(n => $"{n.Part} {n.Field}: {n.Why}").ToList();
                log["stair_flights_anyway_evidence"] = anywayEvidence.ToJsonString();
            }
            catch (Exception x)
            {
                log["stair_flights_anyway_error"] = $"{x.GetType().Name}: {x.Message}";    // the log's own look only: never the read's
            }
            Trial.Log("read_interior", log);
            var rooms = (read.Interior["rooms"] is JsonArray r ? $"{r.Count} rooms read" : "Rooms not read: " + string.Join("; ", read.RoomsNotRead.Take(5))) +
                        (read.UnknownSpaces.Count > 0 ? $"; {read.UnknownSpaces.Count} enclosed areas with no Room sent as spaces whose use isn't known " +
                                                        "(every sleeping-room rule needs review)" : "") +
                        (read.LevelConflicts.Count > 0 ? "\nConflict: " + string.Join("\nConflict: ", read.LevelConflicts) : "");
            var openings = read.Interior["openings"] is JsonArray o ? $"{o.Count} windows and doors read" : "Openings not read: " + string.Join("; ", read.OpeningsNotRead.Take(5));
            var stairs = (read.Interior["stairs"] is JsonArray s ? $"{s.Count} stair flights read" : "Stairs not read: " + string.Join("; ", read.StairsNotRead.Take(5))) +
                         string.Concat(read.NotAStairConflicts.Select(c => "\nConflict: " + c)) + string.Concat(read.NotAStair.Select(c => "\n" + c));
            var doors = read.Interior["doors"] is JsonArray d ? $"{d.Count} doors read" : "Doors not read: " + string.Join("; ", read.DoorsNotRead.Take(5));
            var guards = read.Interior["guards"] is JsonArray g ? $"{g.Count} guards read" : "Guards not read: " + string.Join("; ", read.GuardsNotRead.Take(5));
            var none = read.Ticks.Where(t => t.Sent).Select(t => t.Kind.Words).ToList() is { Count: > 0 } sent
                ? "Read as none (ticked): " + string.Join(", ", sent) : "Nothing read as none";
            var notes = string.Join("\n", read.Notes.Take(20).Select(n => $"- {n.Field}: {n.Why}"));
            return ($"{rooms}\n{openings}\n{stairs}\n{doors}\n{guards}\n{none}\nEscape routes: " + string.Join("; ", RouteReader.Summary(read)) +
                    $"\n\n{read.Notes.Count} values left out" +
                    (notes.Length > 0 ? ":\n" + notes : ""), read);
        }
        catch (Exception e)
        {
            log["error"] = $"{e.GetType().Name}: {e.Message}";
            log["where"] = e.StackTrace?.Split('\n').Take(8).Select(l => l.Trim()).ToList();
            Trial.Log("read_interior", log);
            throw;
        }
    }
}
