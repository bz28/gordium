using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Gordium.Revit.Reading;

namespace GordiumDocs;

/// <summary>Step 04, Map fire protection: the pane's page. A list of boundaries (a wall or floor between two rooms the code
/// treats differently), each with why it needs protection, what is required, and the wall, floor and door types now there.
/// A wall's or door's type is changed from its drop-down: that one wall or door in the model, as one undo. Nothing is drawn
/// on the plan. Every verdict, reason and number is the checker's (fire_protection.py); nothing is decided here.</summary>
internal sealed partial class DocPane
{
    private string? _fireOpen;                                          // the boundary whose card is open
    private readonly HashSet<string> _fireWords = [];                   // the boundaries whose code words are shown
    private bool _fireRooms;                                            // every room listed to mark, not only those marked or hinted at
    private (JsonObject? Of, string Words) _fireNote;                   // what the last pick did to the model, said until the next answer

    private JsonNode? Fire => _answer?["fire"];

    /// <summary>What a change to the model did, said on the page (DocJob.Retype), after the answer that read it back.</summary>
    internal void FireNote(string words)
    {
        _fireNote = (_answer, words);
        if (Step == 4 && !_picking)
            Rows();
    }

    private static JsonObject FireSays(string key, string? value, params string[] rooms)
    {
        var action = new JsonObject { ["do"] = "fire", ["key"] = key, ["value"] = value };
        if (rooms.Length == 1)
            action["room"] = rooms[0];
        else
            action["rooms"] = new JsonArray([.. rooms.Select(r => (JsonNode)r)]);
        return action;
    }

    private bool OnLevel(JsonNode n, string key) => _level is null || (n[key] is JsonArray ? Strs(n[key]).Contains(_level) : Str(n, key) == _level);

    private IEnumerable<Func<UIElement>> FireRows()
    {
        if (Fire is not { } fire)
        {
            yield return () => Look.Banner("This answer has no fire protection in it: check again", 8);
            yield break;
        }
        if (_fireNote.Of is not null && ReferenceEquals(_fireNote.Of, _answer))
            yield return () => Look.Card(Look.Words(_fireNote.Words), 8);
        if (Strs(fire["fails"]).Concat(Strs(fire["blockers"])).Any())
            yield return () => Stops(fire);
        yield return () => Hazards(fire);
        var cards = Arr(fire["boundaries"]).Where(c => OnLevel(c, "levels")).ToList();
        if (cards.Count == 0)
            yield return () => Look.Card(Look.Words(Arr(fire["boundaries"]).Any() ? "No boundaries on this level"
                : "No wall or floor here stands between rooms the code treats differently", ink: PanelTokens.TextMuted));
        string? on = null;
        foreach (var c in cards)
        {
            if (_level is null && Strs(c["levels"]).FirstOrDefault() is { } level && level != on)
            {
                on = level;
                yield return () => Look.Words(LevelName(level), "type.overline", PanelTokens.TextMuted, 12);
            }
            yield return () => Boundary(fire, c);
        }
        yield return () => LeftOut(fire);
    }

    /// <summary>What stands in the way of the whole page: said first, each with its mark.</summary>
    private Border Stops(JsonNode fire)
    {
        var body = new StackPanel { Children = { Look.Words("Before this step is done", Look.Title) } };
        void Line(string words, string filter)
        {
            var (mark, edge, _) = Mark(filter);
            var m = Look.Mark(mark, edge);
            m.Margin = new Thickness(0, 0, 8, 0);
            m.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(m, Dock.Left);
            body.Children.Add(new DockPanel { Margin = new Thickness(0, 6, 0, 0), Children = { m, Look.Words(words) } });
        }
        foreach (var f in Strs(fire["fails"]))
            Line(f, "fail");
        foreach (var b in Strs(fire["blockers"]))
            Line(b, "needs_input");
        if (Strs(fire["fails"]).Any())
            foreach (var c in Arr(fire["code"]?["sprinklers"]))
                body.Children.Add(Cited(c));
        return Look.Card(body);
    }

    private static TextBlock Cited(JsonNode cite) => Look.Words($"2025 BCNYS {(Str(cite, "section")!.StartsWith("Table") ? "" : "§")}{Str(cite, "section")} “{Str(cite, "quote")}”", Look.Caption, PanelTokens.TextMuted, 6);

    /// <summary>The rooms of Table 509.1, as the architect marks them: a room's name may hint at one, and never marks it.</summary>
    private Border Hazards(JsonNode fire)
    {
        var title = Look.Words("Rooms with added hazards", Look.Title);
        title.ToolTip = string.Join("\n\n", Arr(fire["code"]?["incidental"]).Select(c => $"§{Str(c, "section")} “{Str(c, "quote")}”"));
        var body = new StackPanel { Children = { title, Look.Muted("Mark each boiler, furnace, laundry or other room of Table 509.1 with its row. Not one inside a dwelling unit that serves only it (509.1).", 2) } };
        var rooms = Arr(fire["rooms"]).Where(r => OnLevel(r, "level")).ToList();
        var first = rooms.Where(r => Str(r, "row") is not null || r["hint"]?.GetValue<bool>() == true).ToList();
        var rows = Arr(fire["rows"]).Select(r => new Choice(Str(r, "id")!, Str(r, "label")!, "Table 509.1", Note: null)).ToList();
        foreach (var r in _fireRooms ? rooms : first)
        {
            var (id, name, row) = (Id(r), Str(r, "name")!, Str(r, "row"));
            var pick = Controls.TickList($"Table 509.1 row: {name}", "Not one of these", rows, row, v => Act([], FireSays("incidental", v, id)));
            pick.Margin = new Thickness(0, 2, 0, 0);
            var label = Look.Words(name, ink: row is null ? PanelTokens.TextMuted : PanelTokens.Text);
            if (row is not null)
                label.Bold();
            body.Children.Add(new StackPanel { Margin = new Thickness(0, 8, 0, 0), Children = { label, pick } });
            if (Str(r, "protection") is { } protection)
                body.Children.Add(Look.Muted($"Table 509.1: {protection}", 2));
            if (r["sprinklers"]?["ask"]?.GetValue<bool>() == true)
            {
                var toggle = Controls.Toggle($"Sprinklers in {name}", "No", "Yes", Str(r["sprinklers"]!, "value"), v => Act([], FireSays("sprinklers", v, id)));
                var asks = Look.Words("Sprinklers in this room?", ink: PanelTokens.TextMuted);
                asks.Margin = new Thickness(0, 0, 8, 0);
                DockPanel.SetDock(toggle, Dock.Right);
                body.Children.Add(new DockPanel { Margin = new Thickness(0, 4, 0, 0), Children = { toggle, asks } });
            }
        }
        if (rooms.Count > first.Count || _fireRooms)
        {
            var more = Look.Link(_fireRooms ? "Show only the rooms marked ▴" : $"Mark another room ({rooms.Count - first.Count}) ▾", "Mark another room", () =>
            {
                _fireRooms = !_fireRooms;
                Rows();
            });
            more.Margin = new Thickness(0, 8, 0, 0);
            more.HorizontalAlignment = HorizontalAlignment.Left;
            body.Children.Add(more);
        }
        var card = Look.Card(body);
        AutomationProperties.SetName(card, "Rooms with added hazards");
        return card;
    }

    /// <summary>The checker's four verdicts: no rating needed is a pass said in the quiet colour.</summary>
    private (string Mark, string Edge, string Ink) Verdict(string status) => status == "none" ? ("✓", PanelTokens.StatusNa, PanelTokens.TextMuted) : Mark(status);

    /// <summary>One boundary: its two rooms and its verdict; open, why, what is required, and each wall, floor and door.</summary>
    private Border Boundary(JsonNode fire, JsonNode c)
    {
        var (id, name, status) = (Id(c), Str(c, "name")!, Str(c, "status")!);
        var (mark, edge, ink) = Verdict(status);
        var m = Look.Mark(mark, edge);
        m.Margin = new Thickness(8, 0, 0, 0);
        m.ToolTip = Str(c, "verdict");
        DockPanel.SetDock(m, Dock.Right);
        var floor = Str(c, "kind") == "floor";
        var body = new StackPanel { Children = { new DockPanel { Children = { m, Look.Words(name).Bold() } } } };
        var required = Str(c["required"]!, "text")!;
        body.Children.Add(Look.Words(Str(c, "reason") ?? (status == "none" ? "No rating needed" : $"Passes: {required}"), Look.Caption, status is "pass" or "none" ? PanelTokens.TextMuted : ink, 1));
        var card = Look.Card(body);
        AutomationProperties.SetName(card, name);
        Clickable(card, () =>
        {
            _fireOpen = _fireOpen == id ? null : id;
            Rows();
            // the walls, floors and doors picked out in Revit; nothing is drawn
            _do.Show(_fireOpen is null ? [] : [.. Arr(c["walls"]).Concat(Arr(c["floors"])).Concat(Arr(c["doors"])).Select(e => Str(e, "id")).OfType<string>()], null, []);
        });
        if (_fireOpen != id)
            return card;

        var why = Strs(c["why"]).ToList();
        if (why.Count > 0)
            body.Children.Add(Look.Row("Why", Look.Words(string.Join("\n", why)), 8));
        body.Children.Add(Look.Row("Required", Look.Words(required).Bold(), 4));
        foreach (var ask in Arr(c["asks"]))
        {
            var rooms = Strs(ask["rooms"]).ToArray();
            var key = Str(ask, "key")!;
            // a question with its own answers (the garage one has three) is a list; the rest are No or Yes
            var options = Arr(ask["options"]).Select(o => new Choice(Str(o, "value")!, Str(o, "label")!, "")).ToList();
            var toggle = options.Count > 0
                ? Controls.TickList($"{Str(ask, "ask")} {name}", "Choose", options, Str(ask, "value"), v => Act([], FireSays(key, v, rooms)))
                : Controls.Toggle($"{Str(ask, "ask")} {name}", "No", "Yes", Str(ask, "value"), v => Act([], FireSays(key, v, rooms)));
            var asks = Look.Words(Str(ask, "ask")!);
            asks.ToolTip = Str(ask, "tip");
            body.Children.Add(new StackPanel { Margin = new Thickness(0, 8, 0, 0), Children = { asks, toggle } });
        }
        var hi = Num(c["required"]?["hi"]);
        var shown = Arr(c[floor ? "floors" : "walls"]).ToList();
        foreach (var (e, n) in shown.Select((e, n) => (e, n)))
            body.Children.Add(floor ? Fixed("Floor type", e, Str(c, "reason")) : TypeOf(fire, e, "Wall type" + (shown.Count > 1 ? $" {n + 1}" : ""), "wall_types", hi, Ok(c, "wall_types_ok"), name, Str(c, "reason")));
        if (c["door_required"] is JsonObject door)
        {
            body.Children.Add(Look.Row("Door required", Look.Words(Str(door, "text")!).Bold(), 8));
            var doors = Arr(c["doors"]).ToList();
            foreach (var (e, n) in doors.Select((e, n) => (e, n)))
                body.Children.Add(TypeOf(fire, e, "Door type" + (doors.Count > 1 ? $" {n + 1}" : ""), "door_types", Num(door["hi"]), Ok(c, "door_types_ok"), name, Str(c, "reason")));
        }
        foreach (var note in Strs(c["notes"]))
            body.Children.Add(Look.Muted(note, 6));
        var code = Arr(c["code"]).ToList();
        if (code.Count > 0)
        {
            var open = _fireWords.Contains(id);
            var link = Look.Link($"The code's words {(open ? "▴" : "▾")}", $"The code's words: {name}", () =>
            {
                if (!_fireWords.Remove(id))
                    _fireWords.Add(id);
                Rows();
            });
            link.Margin = new Thickness(0, 8, 0, 0);
            link.HorizontalAlignment = HorizontalAlignment.Left;
            body.Children.Add(link);
            if (open)
                foreach (var cite in code)
                    body.Children.Add(Cited(cite));
        }
        return card;
    }

    /// <summary>A wall or door: its type in a drop-down of the model's types, those used in the project first, each with
    /// the rating typed on it and whether that meets what is required. A pick changes this one wall or door in the model
    /// (a room separation line: a wall of that type placed along it), as one undo.</summary>
    /// <summary>The types the checker says would meet what a card asks.</summary>
    private static HashSet<string> Ok(JsonNode card, string key) => [.. Arr(card[key]).Select(t => t?.GetValue<string>() ?? "")];

    private StackPanel TypeOf(JsonNode fire, JsonNode e, string label, string types, double? required, HashSet<string> ok, string of, string? above)
    {
        var (id, kind, status) = (Str(e, "id"), Str(e, "kind"), Str(e, "status"));
        var line = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        if (kind == "other" || id is null)
        {
            line.Children.Add(Look.Row(label, Look.Words(Str(e, "says") ?? "Not read"), 0));
        }
        else
        {
            var choices = Arr(fire[types]).Select(t =>
            {
                var minutes = Num(t["minutes"]);
                var meets = required is null or <= 0 || minutes is null ? "" : ok.Contains(Id(t) ?? "") ? " ✓" : " ✕";
                var used = t["used"]?.GetValue<int>() ?? 0;
                return new Choice(Id(t), Str(t, "name")!, used > 0 ? "Used in this project" : types == "wall_types" ? "Other wall types in the model" : "Other door types in the model",
                    Note: Str(t, "says") + meets + (used > 0 ? $" · on {used}" : ""));
            }).ToList();
            var now = Str(e, "type_id");
            var pick = Controls.TickList($"{label}: {of}", kind == "line" ? "No wall: pick a type to place one" : "Choose", choices, now, v =>
            {
                if (v is not null && v != now)
                    _do.Retype(id, v);
            });
            pick.Margin = new Thickness(0, 2, 0, 0);
            var said = Look.Muted(kind == "line" ? "Room separation line" : Str(e, "says") ?? "");
            said.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(said, Dock.Right);
            line.Children.Add(new DockPanel { Children = { said, Look.Words(label, ink: PanelTokens.TextMuted) } });
            line.Children.Add(pick);
        }
        if (status is not null and not "pass" && Str(e, "reason") is { } reason && reason != above)         // said once: the card's own reason is above
            line.Children.Add(Look.Words(reason, Look.Caption, Mark(status).Ink, 2));
        return line;
    }

    /// <summary>A floor: its type and rating as typed, changed in Revit itself (a floor's type isn't picked here).</summary>
    private StackPanel Fixed(string label, JsonNode e, string? above)
    {
        var line = new StackPanel { Margin = new Thickness(0, 8, 0, 0), Children = { Look.Row(label, Look.Words($"{Str(e, "type") ?? "Not read"} · {Str(e, "says")}"), 0) } };
        if (Str(e, "status") is { } status and not "pass" && Str(e, "reason") is { } reason && reason != above)
            line.Children.Add(Look.Words(reason, Look.Caption, Mark(status).Ink, 2));
        return line;
    }

    /// <summary>What this step doesn't check, said on the page.</summary>
    private Border LeftOut(JsonNode fire)
    {
        var body = new StackPanel { Children = { Look.Words("Not checked here", Look.Title) } };
        foreach (var words in Strs(fire["not_checked"]))
            body.Children.Add(Look.Muted("· " + words, 4));
        if (Str(fire, "column") is { } column)
            body.Children.Add(Look.Muted(column, 8));
        var card = Look.Card(body, 12);
        AutomationProperties.SetName(card, "Not checked here");
        return card;
    }
}
