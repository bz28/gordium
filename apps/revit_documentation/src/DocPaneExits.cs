using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Gordium.Revit.Reading;

namespace GordiumDocs;

/// <summary>Step 06, Set room exit limits: the rooms one at a time, each with its path to the first place a person has
/// two ways to go, the table's limit and the architect's ticks. Every figure, verdict and reason is the checker's
/// (documentation_steps/exit_limits.py); the paths are drawn over the plan, never in the model.</summary>
internal sealed partial class DocPane
{
    private string? _exitOpen, _exitFilter;       // the room open; the result shown alone (none: all)
    private bool _pathsShown;                     // whether any path is on the plans now
    private bool _pathsOn = true;                 // the one switch for every path on the plan
    private int _exitAsks, _exitProject = -1;     // checks asked for by the page itself while rooms are still being measured

    private JsonNode? Exits => _answer?["code"] is null ? _answer?["exits"] : null;
    private IExitPlan? Plan6 => _do as IExitPlan;

    /// <summary>The steps built, in order; the one before or after this one (none: 0).</summary>
    private int StepBy(int way)
    {
        var live = Steps().Where(s => s["live"]?.GetValue<bool>() == true).Select(s => s["n"]!.GetValue<int>()).OrderBy(n => n).ToList();
        var at = live.IndexOf(Step) + way;
        return at >= 0 && at < live.Count ? live[at] : 0;
    }

    /// <summary>The rooms listed: those of the level picked; with a result chosen, that result alone, every fail kept.</summary>
    private List<JsonNode> ExitCards() => [.. Arr(Exits?["rooms"]).Where(c => (_level is null || Str(c, "level") == _level)
        && (_exitFilter is null || Str(c, "filter") == _exitFilter || Str(c, "filter") == "fail"))];

    private JsonNode? ExitCard(string? room) => room is null ? null : Arr(Exits?["rooms"]).FirstOrDefault(c => Str(c, "room") == room);

    private static string Feet(JsonNode? n) => Num(n) is { } ft ? $"{Math.Ceiling(Math.Round(ft, 6)):0} ft" : "not measured";

    /// <summary>Step 06 come to: its read holds the walls and doors, so the model is read again.</summary>
    private void ExitEnter()
    {
        _exitAsks = 0;
        if (Exits?["read"]?.GetValue<bool>() != true && !_busy)
            Ask();
    }

    /// <summary>An answer is in: while rooms are still being measured, the page asks again by itself.</summary>
    private void ExitAnswered()
    {
        if (_exitProject != _projects)
            (_exitProject, _exitOpen, _exitFilter, _exitAsks) = (_projects, null, null, 0);
        if (Step != 6 || _picking || Exits?["more"]?.GetValue<bool>() != true || _exitAsks++ > 5000)
            return;
        Dispatcher.BeginInvoke(() => { if (Step == 6 && !_busy && !_picking && !_stale) { if (Plan6 is { } plan) plan.Again(); else Ask(); } }, System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>The paths on the plan: every room's faint, the open room's strong; none off this step or with the switch off.</summary>
    private void ExitPaths()
    {
        if (Step != 6)
            _exitOpen = null;
        var lines = new List<PathLine>();
        if (Step == 6 && !_picking && _pathsOn && !_stale && Exits is not null)
            foreach (var c in Arr(Exits["rooms"]))
            {
                var open = Str(c, "room") == _exitOpen;
                foreach (var (l, n) in Arr(c["lines"]).Select((l, n) => (l, n)))
                    if ((open || n == 0) && Str(c, "level") is { } level)
                        lines.Add(new PathLine(level, [.. Arr(l["line"]).Select(P)], l["from"] is JsonArray f ? P(f) : null, l["stop"] is JsonArray s ? P(s) : null,
                            [.. Arr(l["ways"]).Select(w => (IReadOnlyList<(double, double)>)[.. Arr(w).Select(P)])], open && n == 0));
            }
        if (lines.Count == 0 && !_pathsShown)
            return;                              // nothing drawn and nothing to draw: the other steps cost Revit no redraw
        _pathsShown = lines.Count > 0;
        Plan6?.Paths(lines);
    }

    private static (double X, double Y) P(JsonNode p) => (p[0]!.GetValue<double>(), p[1]!.GetValue<double>());

    /// <summary>A room picked in Revit opens its card here.</summary>
    private bool ExitPicked(string room)
    {
        if (Step != 6 || _busy || ExitCard(room) is not { } card || _exitOpen == room)
            return Step == 6;
        if (!ExitCards().Contains(card))
            (_level, _exitFilter) = (null, null);
        _exitOpen = room;
        Head();
        Rows();
        Foot();
        ExitPaths();
        ExitTo(room);
        return true;
    }

    /// <summary>A click in the plan, come back from Revit: the room's point.</summary>
    internal void ExitPoint(string room, double x, double y) =>
        Act([], new JsonObject { ["do"] = "exit", ["room"] = room, ["key"] = "point", ["value"] = new JsonArray(x, y) });

    private void ExitSet(JsonNode card, string key, JsonNode? value) =>
        Act([], new JsonObject { ["do"] = "exit", ["room"] = Str(card, "room"), ["key"] = key, ["value"] = value });

    /// <summary>A room opened: picked out on its plan, and the view moved to the room and its way to the corridor.</summary>
    private void ExitOpen(JsonNode? card)
    {
        _exitOpen = card is null ? null : Str(card, "room");
        Rows();
        Foot();
        ExitPaths();
        if (card is null)
        {
            _do.Show([], null, []);
            return;
        }
        ExitTo(_exitOpen!);
        _do.Show([_exitOpen!], Str(card, "level"), []);
        if (card["box"] is JsonArray box && Str(card, "level") is { } level)
        {
            var points = Arr(card["lines"]).SelectMany(l => Arr(l["line"])).Select(P).Concat([P(new JsonArray(box[0]!.DeepClone(), box[1]!.DeepClone())), P(new JsonArray(box[2]!.DeepClone(), box[3]!.DeepClone()))]).ToList();
            var (x0, y0, x1, y1) = (points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X), points.Max(p => p.Y));
            var pad = Math.Max(Math.Max(x1 - x0, y1 - y0) * 0.2, 6);
            Plan6?.Zoom(level, x0 - pad, y0 - pad, x1 + pad, y1 + pad);
        }
    }

    private void ExitTo(string room)
    {
        if (_at.TryGetValue("exit:" + room, out var at))
            _list.To(at);
    }

    private void ExitRows(List<Func<UIElement>> rows)
    {
        if (Exits is not { } exits)
            return;
        rows.Add(() => ExitTop(exits));
        rows.Add(() => ExitChips(exits));
        foreach (var c in ExitCards())
        {
            _at[Id(c)] = rows.Count;
            rows.Add(() => ExitRoom(c));
        }
        if (Str(exits, "stands_on") is { } under)           // the step this one stands on isn't done: why Next is off
            rows.Add(() => Look.Words(under, Look.Caption, Mark("needs_input").Ink, 1));
        if (Str(exits, "left_out") is { } left)
            rows.Add(() => Look.Muted(left, 8));
    }

    /// <summary>What every room turns on, and the one switch for the paths.</summary>
    private Border ExitTop(JsonNode exits)
    {
        var body = new StackPanel();
        if (exits["sprinkler"] is { } f)
        {
            if (Str(f, "setup") is { } setup)
            {
                var row = Look.Row(Str(f, "label")!, Look.Words(Str(f, "value") ?? ""), 0);
                row.ToolTip = $"From Gordium Setup ({setup}); change it there";
                body.Children.Add(row);
            }
            else
                body.Children.Add(Fact(f, null));
        }
        if (Str(exits, "setup_problem") is { } wrong)
            body.Children.Add(Look.Words(wrong, Look.Caption, PanelTokens.StatusReview, 4));
        if (Arr(exits["ways"]).ToList() is { Count: > 0 } ways)          // doors with nothing known beyond them: a way out only once ticked
        {
            body.Children.Add(Look.Words(Str(exits, "ways_ask") ?? "", Look.Caption, PanelTokens.TextMuted, 8));
            foreach (var w in ways)
            {
                var (door, on) = (Str(w, "id")!, w["confirmed"]?.GetValue<bool>() == true);
                var words = $"{Str(w, "name")}, from {Str(w, "from")}" + (Str(w, "says") is { } says ? $": {says}" : "") + (ways.Select(x => Str(x, "level")).Distinct().Count() > 1 ? $" ({Str(w, "level_name")})" : "");
                var tick = new CheckBox { Content = Look.Words(words), IsChecked = on, Margin = new Thickness(0, 4, 0, 0) };
                AutomationProperties.SetName(tick, $"Leads to an exit: {words}");
                tick.Click += (_, _) => Act([], new JsonObject { ["do"] = "exit", ["key"] = "way", ["door"] = door, ["value"] = !on });
                body.Children.Add(tick);
            }
        }
        var paths = Switch(_pathsOn, true, "Paths on the plan", () =>
        {
            _pathsOn = !_pathsOn;
            Rows();
            ExitPaths();
        });
        DockPanel.SetDock(paths, Dock.Right);
        body.Children.Add(new DockPanel { Margin = new Thickness(0, 8, 0, 0), Children = { paths, Look.Words("Paths on the plan", ink: PanelTokens.TextMuted) } });
        if (exits["read"]?.GetValue<bool>() != true)
            body.Children.Add(Look.Words("The walls and doors aren't read yet: Check again.", Look.Caption, PanelTokens.StatusReview, 4));
        else if (exits["more"]?.GetValue<bool>() == true)
            body.Children.Add(Look.Muted("Still measuring the rooms…", 4));
        if (Str(exits, "handed") is { } handed)
            body.Children.Add(Look.Words(handed, Look.Caption, PanelTokens.Text, 6));
        if (Str(exits, "reading") is { } reading)
            body.Children.Add(Look.Muted(reading, 6));
        if (Str(exits, "not_read") is { } notRead)
            body.Children.Add(Look.Muted(notRead, 6));
        return Look.Card(body);
    }

    /// <summary>The results as buttons, in the look of Gordium Check's (ResultsList.cs, FilterBarView): a press shows that
    /// result alone, every fail kept; pressed again, or All, shows everything.</summary>
    private WrapPanel ExitChips(JsonNode exits)
    {
        var bar = new WrapPanel { Margin = new Thickness(0, 8, 0, 2) };
        foreach (var (key, label) in new (string?, string)[] { ("fail", "Fail"), ("needs_input", "Needs input"), ("pass", "Pass"), (null, "All") })
        {
            var count = exits["counts"]?[key ?? "all"]?.GetValue<int>() ?? 0;
            var chosen = _exitFilter == key;
            var (mark, edge, ink) = key is null ? ("", PanelTokens.Accent, PanelTokens.Text) : Mark(key);
            var words = Look.Words($"{(mark.Length > 0 ? mark + " " : "")}{label} {count}", Look.Caption, chosen ? key is null ? PanelTokens.AccentInk : PanelTokens.TreeOn : ink, wrap: false);
            words.ToolTip = null;
            var face = new Border { Child = words, Padding = new Thickness(8, 1, 8, 1), CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1) };
            face.SetResourceReference(Border.BorderBrushProperty, edge);
            face.SetResourceReference(Border.BackgroundProperty, chosen ? edge : PanelTokens.BgSurface);
            var chip = new ToggleButton
            {
                Content = face, IsChecked = chosen, Template = Plain.Value, Margin = new Thickness(0, 2, 6, 2), Cursor = Cursors.Hand,
                ToolTip = key is null ? "Show everything" : $"Show only {label.ToLowerInvariant()} (every fail stays shown)",
            };
            AutomationProperties.SetName(chip, $"{label}, {count}{(chosen ? ", shown" : "")}");
            chip.Click += (_, _) =>
            {
                _exitFilter = chosen ? null : key;
                if (_exitOpen is not null && !ExitCards().Any(c => Str(c, "room") == _exitOpen))
                    _exitOpen = null;
                Rows();
                Foot();
                ExitPaths();
            };
            bar.Children.Add(chip);
        }
        return bar;
    }

    private Border ExitRoom(JsonNode c)
    {
        var room = Str(c, "room")!;
        var open = _exitOpen == room;
        var (mark, edge, ink) = Mark(Str(c, "filter")!);
        var m = Look.Mark(mark, edge);
        m.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(m, Dock.Right);
        var body = new StackPanel { Children = { new DockPanel { Children = { m, Look.Words(Str(c, "name")!).Bold() } } } };
        body.Children.Add(Look.Words(Str(c, "title")!, Look.Caption, ink, 1));
        var people = c["people"] is JsonValue pv && pv.TryGetValue<int>(out var n) ? n == 1 ? "1 person" : $"{n:N0} people" : "people not counted";
        if (!open)
            body.Children.Add(Look.Muted(string.Join(" · ", new[] { Str(c, "group") ?? "no group", people, Num(c["used_ft"]) is null ? null : Feet(c["used_ft"]) }.Where(x => x is not null)), 1));
        else
        {
            body.Children.Add(Look.Row("Group and people", Look.Words($"{Str(c, "group") ?? "No group"} · {people}"), 8));
            if (Str(c["limit"] ?? new JsonObject(), "words") is { } limit)
                body.Children.Add(Look.Row("Limit for one way out", Look.Words(limit)));
            var mine = Str(c, "start") == "mine";
            var start = new StackPanel { Orientation = Orientation.Horizontal };
            start.Children.Add(Look.Words(mine ? "Your point" : "Farthest point"));
            if (mine)
                start.Children.Add(Look.Link("Use farthest", $"Use the farthest point: {Str(c, "name")}", () => ExitSet(c, "point", null)));
            body.Children.Add(Look.Row("Starts at", start));
            if (Num(c["used_ft"]) is not null)
            {
                body.Children.Add(Look.Row("Path to the decision point", Look.Words(Feet(c["used_ft"]))));      // the longer one: what the verdict stands on
                if (mine)
                {
                    var far = Num(c["far_ft"]) >= Num(c["mine_ft"]);
                    body.Children.Add(Look.Row("From your point", Look.Words(Feet(c["mine_ft"]) + (far ? "" : " · decides"))));
                    body.Children.Add(Look.Row("From the farthest point", Look.Words(Feet(c["far_ft"]) + (far ? " · decides" : ""))));
                }
            }
            if (Str(c, "stops_at") is { } at)
            {
                body.Children.Add(Look.Words("Stops at", ink: PanelTokens.TextMuted, top: 4));
                body.Children.Add(Look.Words(at, top: 1));
            }
            if (c["box"] is not null && Str(c, "level") is { } level)
            {
                var place = Look.Button("Place the point", false, () => Plan6?.PickPoint(room, level));
                place.ToolTip = "Then click in the room on the plan. The verdict still uses the farthest point when its path is longer";
                AutomationProperties.SetName(place, $"Place the point: {Str(c, "name")}");
                place.HorizontalAlignment = HorizontalAlignment.Left;
                place.Margin = new Thickness(0, 8, 0, 0);
                body.Children.Add(place);
            }
            if (c["mechanical"]?.GetValue<bool>() == true)
                body.Children.Add(ExitTick(c, "unoccupied", "Unoccupied mechanical room or penthouse (not an electrical room)", true));
            if (c["can_confirm"]?.GetValue<bool>() == true)
                body.Children.Add(ExitTick(c, "confirmed", "Each way leads to a different exit", true));
        }
        if (Str(c, "why") is { } why && (open || Str(c, "filter") != "pass"))
            body.Children.Add(Look.Words(why, Look.Caption, open ? PanelTokens.Text : PanelTokens.TextMuted, open ? 8 : 1));
        if (open && Str(c, "note") is { } note)
            body.Children.Add(Look.Muted(note, 4));
        var card = Look.Card(body);
        if (open)
            card.SetResourceReference(Border.BorderBrushProperty, PanelTokens.Accent);
        AutomationProperties.SetName(card, Str(c, "name")!);
        Clickable(card, () => ExitOpen(open ? null : c));
        return card;
    }

    private CheckBox ExitTick(JsonNode c, string key, string words, bool can)
    {
        var on = c[key]?.GetValue<bool>() == true;
        var tick = new CheckBox { Content = Look.Words(words), IsChecked = on, IsEnabled = can, Margin = new Thickness(0, 8, 0, 0) };
        AutomationProperties.SetName(tick, $"{words}: {Str(c, "name")}");
        tick.Click += (_, e) =>
        {
            e.Handled = true;
            ExitSet(c, key, !on);
        };
        return tick;
    }

    /// <summary>The foot of step 03 onward: on to the next step built; in step 06, on to the next room.</summary>
    private void ExitFoot(DockPanel line, Action<Button> right)
    {
        if (Step == 6)
        {
            var cards = ExitCards();
            var left = cards.Count(c => Str(c, "filter") == "needs_input");
            if (left > 0)
            {
                var says = Look.Muted($"{left} left");
                says.Margin = new Thickness(8, 0, 0, 0);
                line.Children.Add(says);
            }
            var next = Look.Button("Next room", true, () =>
            {
                var at = cards.FindIndex(c => Str(c, "room") == _exitOpen);
                if (cards.Count > 0)
                    ExitOpen(cards[(at + 1) % cards.Count]);
            });
            next.IsEnabled = cards.Count > 0;
            right(next);
        }
        if (StepBy(1) is > 0 and var after)
            right(Look.Button("Next", _answer!["steps"]?[$"{Step}"]?["done"]?.GetValue<bool>() == true, () => GoTo(after)));
    }
}
