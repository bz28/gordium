using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Gordium.Revit.Reading;

namespace GordiumDocs;

/// <summary>What step 07 draws over a plan, never in the model: each way out as straight legs from the room's point through
/// its doors to the exit (a diagram of which doors it uses: no length is measured), a cross where a way is ruled out, and
/// every door's number.</summary>
internal sealed record RouteDrawing(IReadOnlyList<Route> Routes, IReadOnlyList<DoorBadge> Doors)
{
    internal static readonly RouteDrawing None = new([], []);

    /// <summary>All of it in words: the same words, the same drawing.</summary>
    internal string Key()
    {
        var s = new StringBuilder();
        static string P(IEnumerable<(double X, double Y)> points) => string.Join(" ", points.Select(p => FormattableString.Invariant($"{p.X:0.###},{p.Y:0.###}")));
        foreach (var r in Routes)
            s.Append(CultureInfo.InvariantCulture, $"{r.Level}:{r.State}:{r.Faint}:{P(r.Points)}:{P(r.Stops)}|");
        foreach (var d in Doors)
            s.Append(CultureInfo.InvariantCulture, $"#{d.Level}:{d.N}:{d.Access}:{d.X:0.###},{d.Y:0.###}");
        return s.ToString();
    }
}

/// <summary>One way out. `State`: ok (it counts), ask or hold (something isn't answered), cut (ruled out). `Faint`: one of
/// the whole floor's, drawn lighter than an open room's own.</summary>
internal sealed record Route(string Level, IReadOnlyList<(double X, double Y)> Points, string State, bool Faint, IReadOnlyList<(double X, double Y)> Stops);

/// <summary>A door's number on the plan, coloured by who can pass it.</summary>
internal sealed record DoorBadge(string Level, double X, double Y, int N, string? Access);

/// <summary>Step 07, Connect rooms: the page. Every word of a verdict, a reason and a question is the checker's
/// (documentation_steps/connect_rooms.py); a click here only asks it what to write on the Door or the Room.</summary>
internal sealed partial class DocPane
{
    private bool _routes = true;                    // the routes drawn on the plan
    private string? _only;                          // the one result listed (every fail stays listed)
    private string _drawn = "";                     // what was last sent to be drawn

    private JsonNode? Connect => _answer?["code"] is null ? _answer?["connect"] : null;
    private IEnumerable<JsonNode> ConnectLevels() => Arr(Connect?["levels"]).Where(l => _level is null || Str(l, "id") == _level);
    private IEnumerable<int> Live() => Steps().Where(s => s["live"]?.GetValue<bool>() == true).Select(s => s["n"]!.GetValue<int>());

    /// <summary>The step before one, and the step after it, of those built.</summary>
    private int StepBefore(int step) => Live().Where(n => n < step).DefaultIfEmpty(1).Max();
    private int? StepAfter(int step) => Live().Where(n => n > step).Select(n => (int?)n).Min();

    /// <summary>The rooms listed: all, or one result and every fail.</summary>
    private IEnumerable<JsonNode> Filtered() => Shown().Where(i => _only is null || Str(i, "filter") == _only || Str(i, "filter") == "fail");

    private void Say(string element, string key, string? value, IEnumerable<string>? rooms = null, string? to = null)
    {
        var action = new JsonObject { ["do"] = "connect", ["element"] = element, ["key"] = key, ["value"] = value };
        if (to is not null)             // an exit answer is kept with what the door led to when it was given
            action["to"] = to;
        if (rooms is not null)          // "a way out may pass through it": the rooms the question named, which is all the answer is for
            action["for"] = new JsonArray([.. rooms.Select(r => (JsonNode)r)]);
        Act([], action);
    }

    private List<string> Answers(string scope, string key) => [.. Strs(Connect?["answers"]?[scope]?[key]?["answers"])];

    private static IReadOnlyList<(double X, double Y)> Points(JsonNode? n) =>
        [.. Arr(n).Where(p => p is JsonArray { Count: 2 }).Select(p => (p[0]!.GetValue<double>(), p[1]!.GetValue<double>()))];

    /// <summary>What stands above the rooms: the doors found and the switch, the exits to confirm, and the filter buttons.</summary>
    private IEnumerable<Func<UIElement>> ConnectTop()
    {
        if (Connect?["read"]?.GetValue<bool>() != true)
        {
            yield return () => Look.Banner("The doors weren't read: check again.", 4);
            yield break;
        }
        yield return DoorsCard;
        yield return ExitsCard;
        yield return Chips;
    }

    private Border DoorsCard()
    {
        var levels = ConnectLevels().ToList();
        var (doors, joins) = (levels.Sum(l => l["doors"]!.GetValue<int>()), levels.Sum(l => l["joins"]!.GetValue<int>()));
        var body = new StackPanel();
        body.Children.Add(Look.Row("Doors found", Look.Words(doors == 0 ? "None" : $"{doors}, each recorded once"), 0));
        if (joins > 0)
            body.Children.Add(Look.Row("Rooms joined with no door", Look.Words(joins.ToString(CultureInfo.CurrentCulture))));
        // an opening cut in a wall, with no door in it: reported, since no way out is followed through one yet
        var cut = levels.Sum(l => l["wall_openings"] is JsonValue v && v.TryGetValue<int>(out var n) ? n : 0);
        if (cut > 0)
        {
            body.Children.Add(Look.Row("Wall openings with no door", Look.Words(cut.ToString(CultureInfo.CurrentCulture))));
            body.Children.Add(Look.Muted("No way out is followed through a wall opening yet: a room that leaves only by one stays \"needs input\".", 2));
        }
        body.Children.Add(Look.Row("Routes on the plan", Switch(_routes, true, "Routes on the plan", () =>
        {
            _routes = !_routes;
            if (_routes)
                OnAPlan();
            Rows();
        }), 6));
        var whole = Look.Button("Whole floor", false, () =>
        {
            Close();
            Foot();
            Rows();
        });
        whole.IsEnabled = _open is not null;
        whole.ToolTip = "Every room's routes at once";
        DockPanel.SetDock(whole, Dock.Right);
        var open = _open is null ? null : Find(_open);
        var drawn = Look.Muted(!_routes ? "Routes are hidden." : open is null ? "Every room's routes that count. Open a room to see its own." : $"{Str(open, "name")}: its ways to the exits.");
        body.Children.Add(new DockPanel { Margin = new Thickness(0, 6, 0, 0), Children = { whole, drawn } });
        var blank = levels.Sum(l => Arr(l["unanswered"]).Count());
        if (blank > 0)
        {
            var (_, _, ink) = Mark("needs_input");
            body.Children.Add(Look.Words(blank == 1 ? "Who can pass 1 door isn't answered." : $"Who can pass {blank} doors isn't answered.", Look.Caption, ink, 8));
            var all = Look.Button("All public, none lockable", true, () => Act([], new JsonObject
            {
                ["do"] = "connect", ["all_public"] = true, ["levels"] = new JsonArray([.. levels.Select(l => (JsonNode)Id(l))]),
            }));
            all.ToolTip = "Answers every door not answered yet as Public. Then change the ones that are staff only or can be locked.";
            all.HorizontalAlignment = HorizontalAlignment.Left;
            all.Margin = new Thickness(0, 4, 0, 0);
            body.Children.Add(all);
        }
        if (Str(Connect!, "note") is { } note)
            body.Children.Add(Look.Muted(note, 8));
        return Look.Card(body);
    }

    /// <summary>The doors that lead outside or into a stair: Gordium suggests them, and only the architect's Yes makes one an exit.</summary>
    private Border ExitsCard()
    {
        var exits = ConnectLevels().SelectMany(l => Arr(l["exits"])).ToList();
        var body = new StackPanel { Children = { Look.Words("Exits", Look.Title) } };
        body.Children.Add(Look.Muted(exits.Count == 0 ? "No door here leads outside or into a stair."
            : "Gordium suggests the doors that lead outside or into a stair. Say which are exits.", 2));
        var answers = Answers("door", "exit");
        foreach (var d in exits.Where(_ => answers.Count == 2))
        {
            var name = Str(d, "label")!;
            var toggle = Controls.Toggle($"{name} is an exit", answers[0], answers[1], Str(d["exit"]!, "value"), v => Say(Id(d), "exit", v, to: Str(d["exit"]!, "leads")));
            DockPanel.SetDock(toggle, Dock.Right);
            var show = Look.Link(name, $"Show {name}", () => ShowDoor(d));
            show.HorizontalAlignment = HorizontalAlignment.Left;
            var words = new StackPanel { Margin = new Thickness(0, 0, 8, 0), Children = { show, Look.Muted(Str(d["exit"]!, "to")!, 1) } };
            body.Children.Add(new DockPanel { Margin = new Thickness(0, 8, 0, 0), Children = { toggle, words } });
        }
        // a corridor inside one tenant's space or one dwelling is that tenant's (1016.2.1): crossed freely only once it is said to be shared
        var corridors = ConnectLevels().SelectMany(l => Arr(l["corridors"])).ToList();
        if (corridors.Count > 0)
            body.Children.Add(Look.Muted("Corridors. Say which are shared by every room that opens onto them.", 12));
        foreach (var c in corridors)
        {
            var name = Str(c, "name")!;
            var toggle = Controls.Toggle($"{name} is shared by every room that opens onto it", "Yes", "No", Str(c, "value"), v => Say(Id(c), "shared", v));
            DockPanel.SetDock(toggle, Dock.Right);
            body.Children.Add(new DockPanel { Margin = new Thickness(0, 8, 0, 0), Children = { toggle, new StackPanel { Margin = new Thickness(0, 0, 8, 0), Children = { Look.Words(name) } } } });
        }
        // rooms that share a room separation line: Revit can't tell that no wall stands along it, so nothing crosses until it is said
        var openings = ConnectLevels().SelectMany(l => Arr(l["openings"])).ToList();
        if (openings.Count > 0)
            body.Children.Add(Look.Muted("Rooms joined with no door. Say which are open to each other, with no wall between them.", 12));
        foreach (var o in openings)
        {
            var name = Str(o, "joins")!;
            var toggle = Controls.Toggle($"{name} are open to each other", "Yes", "No", Str(o, "value"), v => Say(Str(o, "element")!, Str(o, "key")!, v));
            DockPanel.SetDock(toggle, Dock.Right);
            body.Children.Add(new DockPanel { Margin = new Thickness(0, 8, 0, 0), Children = { toggle, new StackPanel { Margin = new Thickness(0, 0, 8, 0), Children = { Look.Words(name) } } } });
        }
        return Look.Card(body);
    }

    private void ShowDoor(JsonNode d) =>
        _do.Show([Id(d)], Str(d, "level"), Points(d["at"] is { } at ? new JsonArray(at.DeepClone()) : null));

    /// <summary>The filter buttons, in the look of Gordium Check's (ResultsList.cs, FilterBarView): each result with its count in
    /// its colour, the chosen one filled, All last. A press lists that result alone, every fail kept; pressed again, or All,
    /// lists everything.</summary>
    private UIElement Chips()
    {
        var chips = new WrapPanel { Margin = new Thickness(0, 6, 0, 2) };
        foreach (var (key, words) in new (string?, string)[] { ("fail", "✕ Fail"), ("needs_input", "? Needs input"), ("pass", "✓ Pass"), (null, "All") })
        {
            var n = Shown().Count(i => Str(i, "filter") == key);
            var chosen = _only == key;
            var (_, edge, ink) = key is null ? ("", PanelTokens.Accent, PanelTokens.Text) : Mark(key);
            var text = Look.Words(key is null ? words : $"{words} {n}", Look.Caption, _stale ? PanelTokens.TextMuted : chosen ? key is null ? PanelTokens.AccentInk : PanelTokens.TreeOn : ink, wrap: false);
            text.ToolTip = null;
            var face = new Border { Child = text, Padding = new Thickness(8, 1, 8, 1), CornerRadius = new CornerRadius(3) };
            var chip = new ToggleButton
            {
                Content = face, IsChecked = chosen, Padding = new Thickness(1), Margin = new Thickness(0, 2, 6, 2), Cursor = Cursors.Hand,
                ToolTip = key is null ? "Show everything" : "Show only these (every fail stays shown)",
            };
            if (chosen && !_stale)
            {
                face.SetResourceReference(Border.BackgroundProperty, edge);
                face.SetResourceReference(Border.BorderBrushProperty, edge);
                (face.BorderThickness, face.Padding) = (new Thickness(2), new Thickness(6, 0, 6, 0));
                (chip.Padding, chip.BorderThickness) = (new Thickness(0), new Thickness(0));
            }
            else if (!_stale && key is not null)
                chip.SetResourceReference(BorderBrushProperty, edge);
            AutomationProperties.SetName(chip, key is null ? "All" : $"{words[2..]} {n}");
            chip.Click += (_, _) =>
            {
                _only = key is null || _only == key ? null : key;
                if (_open is not null && Filtered().All(i => Id(i) != _open))
                    Close();                        // the open room is no longer listed
                Rows();
            };
            chips.Children.Add(chip);
        }
        return chips;
    }

    /// <summary>A room: its verdict, and when open who uses it, the exits it reaches, what its ways out cross, the questions
    /// for the rooms they cross and for the doors they use, and why.</summary>
    private Border ConnectRow(JsonNode i)
    {
        var open = _open == Id(i);
        var (mark, edge, ink) = Mark(Str(i, "filter")!);
        var m = Look.Mark(mark, edge);
        m.Margin = new Thickness(8, 0, 0, 0);
        m.ToolTip = Str(i, "filter") switch { "pass" => "Connects", "needs_input" => "Needs an answer", _ => "Not allowed" };
        DockPanel.SetDock(m, Dock.Right);
        var body = new StackPanel
        {
            Children = { new DockPanel { Children = { m, Look.Words(Str(i, "name")!, Look.Body).Bold() } }, Look.Words(Str(i, "verdict")!, Look.Caption, ink, 1) },
        };
        if (open)
            foreach (var part in ConnectCard(i, ink))
                body.Children.Add(part);
        else if (Str(i, "filter") != "pass" && Str(i, "reason") is { } why)
            body.Children.Add(Look.Muted(why, 1));
        var card = Look.Card(body);
        if (open)
            card.SetResourceReference(Border.BorderBrushProperty, PanelTokens.Accent);
        AutomationProperties.SetName(card, Str(i, "name")!);
        Clickable(card, () => Click(i));
        return card;
    }

    private IEnumerable<UIElement> ConnectCard(JsonNode i, string ink)
    {
        yield return Look.Row("Used by", Look.Words(Str(i, "used_by") ?? ""), 8);
        var reaches = Strs(i["reaches"]).ToList();
        yield return Look.Row("Reaches", Look.Words(reaches.Count > 0 ? string.Join(" · ", reaches) : "No exit yet"));
        var crossed = Arr(i["crossed"]).ToList();
        if (Arr(i["ways"]).Any())
        {
            var rooms = crossed.Where(c => c["corridor"]?.GetValue<bool>() != true).Select(c => Str(c, "name")!).ToList();
            yield return Look.Row("Crosses", Look.Words(rooms.Count > 0 ? string.Join(", ", rooms) : crossed.Count > 0 ? "Corridors only" : "No other space"));
        }
        // asked only of the rooms a way out crosses: the two answers a way through one turns on
        foreach (var c in crossed.Where(c => c["asked"]?.GetValue<bool>() == true))
        {
            var (room, name) = (Str(c, "room")!, Str(c, "name")!);
            yield return Asked($"{name} can be locked", Answers("room", "lockable"), Str(c, "lockable"), v => Say(room, "lockable", v));
            yield return Asked(Str(c, "ask_pass") ?? $"A way out may pass through {name}", Answers("room", "pass_through"), Str(c, "pass_through"),
                v => Say(room, "pass_through", v, Strs(c["for"])));
        }
        var access = Answers("door", "access").Select(a => new Choice(a, a, "")).ToList();
        var listed = ConnectLevels().SelectMany(l => Arr(l["marks"])).GroupBy(Id).ToDictionary(g => g.Key, g => g.First());     // each door is listed once, in its level
        foreach (var d in Strs(i["doors"]).Where(listed.ContainsKey).Select(id => listed[id]))
        {
            var (door, name) = (Id(d), Str(d, "label")!);
            var list = Controls.TickList($"Who can pass {name}", "Not answered", access, Str(d, "access"), v => Say(door, "access", v));
            var show = Look.Link(name, $"Show {name}", () => ShowDoor(d));
            show.Margin = new Thickness(0, 0, 6, 0);
            var label = new DockPanel { Children = { show, Look.Muted(Str(d, "joins") ?? "", wrap: false) } };
            list.Margin = new Thickness(0, 4, 0, 0);
            yield return new StackPanel { Margin = new Thickness(0, 8, 0, 0), Children = { label, list } };
        }
        if (Str(i, "reason") is { } why)
            yield return Look.Words(why, Look.Caption, ink, 8);
        yield return Look.Row("Code", Look.Link($"2025 BCNYS §{Str(i["code"]!, "section")} {(_quote ? "▴" : "▾")}", "Code", () => { _quote = !_quote; Rows(); }));
        if (_quote)
            yield return Look.Words("“" + Str(i["code"]!, "quote") + "”", Look.Caption, PanelTokens.TextMuted, 4);
    }

    /// <summary>A question with two answers: its words, and the switch under them.</summary>
    private static FrameworkElement Asked(string words, List<string> answers, string? value, Action<string?> say)
    {
        var label = Look.Words(words, ink: value is null ? PanelTokens.Text : PanelTokens.TextMuted);
        if (answers.Count != 2)
            return label;
        var toggle = Controls.Toggle(words, answers[0], answers[1], value, say);
        toggle.Margin = new Thickness(0, 4, 0, 0);
        return new StackPanel { Margin = new Thickness(0, 8, 0, 0), Children = { label, toggle } };
    }

    /// <summary>Step 07's foot: the next room of those listed, round to the first.</summary>
    private void NextRoom()
    {
        var all = Filtered().ToList();
        if (all.Count == 0)
            return;
        var next = all[(all.FindIndex(i => Id(i) == _open) + 1) % all.Count];
        (_open, _quote) = (Id(next), false);
        Foot();
        Rows();
        ToOpen();
        ShowItem(next);
    }

    /// <summary>The routes and the doors' numbers on the plan: an open room's own ways, each in its state's colour; with none
    /// open, every room's ways that count, lighter. Off the plan on any other step. Sent only when it has changed.</summary>
    private void Routed()
    {
        var drawing = RouteDrawing.None;
        if (Step == 7 && !_picking && Connect?["read"]?.GetValue<bool>() == true)
        {
            var on = ConnectLevels().Select(Id).ToHashSet();
            var routes = new List<Route>();
            if (_routes)
                foreach (var i in Items().Where(i => (_open is null || Id(i) == _open) && Level(i) is { } level && on.Contains(level)))
                    foreach (var w in Arr(i["ways"]).Where(w => _open is not null || Str(w, "state") == "ok"))
                        routes.Add(new Route(Level(i)!, Points(w["points"]), Str(w, "state")!, _open is null, Points(w["stops"])));
            drawing = new(routes, [.. ConnectLevels().SelectMany(l => Arr(l["marks"])).Where(d => d["at"] is not null).Where(d => Points(new JsonArray(d["at"]!.DeepClone())).Count == 1)
                .Select(d => new DoorBadge(Str(d, "level")!, d["at"]![0]!.GetValue<double>(), d["at"]![1]!.GetValue<double>(), d["n"]!.GetValue<int>(), Str(d, "access")))]);
        }
        var key = drawing.Key();
        if (key == _drawn)
            return;
        _drawn = key;
        _do.Routes(drawing);
    }
}
