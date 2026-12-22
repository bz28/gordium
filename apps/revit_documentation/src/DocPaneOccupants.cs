using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Gordium.Revit.Reading;

namespace GordiumDocs;

/// <summary>Step 05, Count occupants: the occupant load schedule's card, a row for each room (its count, and opened its
/// area, function, factor and calculation), and each floor's total. Every figure and word is the checker's
/// (documentation_steps/occupant_count.py): nothing is worked out here.</summary>
internal sealed partial class DocPane
{
    /// <summary>The steps built so far, in order: the one before or after this one (this one, at either end).</summary>
    private int Live(int by)
    {
        var live = Steps().Where(s => s["live"]?.GetValue<bool>() == true).Select(s => s["n"]!.GetValue<int>()).Order().ToList();
        var at = live.IndexOf(Step) + by;
        return at >= 0 && at < live.Count && live.Contains(Step) ? live[at] : Step;
    }

    /// <summary>The foot of step 03 and later: how many rooms are left to settle, and Next when a later step is built.</summary>
    private void LaterFoot(DockPanel line, Action<Button> right)
    {
        if (Step == 5 && Shown().Count(Left) is > 0 and var left)
        {
            var next = Look.Link($"{left} left", "Next one left", Next);
            next.Margin = new Thickness(8, 0, 0, 0);
            line.Children.Add(next);
        }
        if (Live(1) is var after && after != Step)
            right(Look.Button("Next", _answer!["steps"]?[Step.ToString()]?["done"]?.GetValue<bool>() == true, () => GoTo(after)));
    }

    private void OccupantRows(List<Func<UIElement>> rows)
    {
        if (_answer!["occupants"] is not { } occ)
            return;
        if (occ["schedule"] is { } schedule)
            rows.Add(() => ScheduleCard(schedule));
        var floors = Arr(occ["floors"]).ToDictionary(f => Str(f, "level")!);
        string? on = null;
        void Total()
        {
            if (on is not null && floors.TryGetValue(on, out var floor))
                rows.Add(() => FloorTotal(floor));
        }
        foreach (var i in Shown())
        {
            if (Level(i) is { } level && level != on)
            {
                Total();
                on = level;
                if (_level is null)
                    rows.Add(() => Look.Words(LevelName(level), "type.overline", PanelTokens.TextMuted, 12));
            }
            _at[Id(i)] = rows.Count;
            rows.Add(() => OccupantRow(i));
        }
        Total();
        foreach (var f in floors.Values.Where(f => f["rooms"]?.GetValue<int>() == 0 && (_level is null || _level == Str(f, "level"))))
            rows.Add(() => FloorTotal(f));          // a ticked floor with no room, and a space with none: said, never left out
        if (Str(occ, "stands_on") is { } under)             // the steps this one stands on aren't done: why Next is off
            rows.Add(() => Look.Words(under, Look.Caption, Mark("needs_input").Ink, 1));
        if (Str(occ, "not_counted") is { } left)          // rooms in no count: on floors not ticked, or of another phase
            rows.Add(() => Look.Words(left, Look.Caption, Mark("architect_review").Ink, 1));
        if (Str(occ, "reading") is { } reading)
            rows.Add(() => Look.Muted(reading, 12));
    }

    /// <summary>The project's occupant load schedule: none (one click makes it), or how it compares with the counts.</summary>
    private Border ScheduleCard(JsonNode s)
    {
        var head = new DockPanel();
        if (Str(s, "filter") is { } filter)
        {
            var (mark, edge, _) = Mark(filter);
            var m = Look.Mark(mark, edge);
            m.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(m, Dock.Right);
            head.Children.Add(m);
        }
        head.Children.Add(Look.Words(Str(s, "title")!).Bold());
        var body = new StackPanel { Children = { head } };
        if (Str(s, "says") is { } says)
            body.Children.Add(Look.Muted(says, 2));
        if (Str(s, "also") is { } also)
            body.Children.Add(Look.Muted(also, 2));
        if (Str(s, "button") is { } does)
        {
            var b = Look.Button(does, true, () => Act([], new JsonObject { ["do"] = "occupants" }));
            b.HorizontalAlignment = HorizontalAlignment.Left;
            b.Margin = new Thickness(0, 8, 0, 0);
            b.IsEnabled = !_stale;                  // the counts are of the model as it was checked
            body.Children.Add(b);
        }
        var card = Look.Card(body);
        AutomationProperties.SetName(card, "Occupant load schedule");
        return card;
    }

    /// <summary>A floor's people, its rooms added; floors are never added together (1004.2.3).</summary>
    private Border FloorTotal(JsonNode f)
    {
        var missing = f["missing"]?.GetValue<int>() ?? 0;
        var gap = Str(f, "gap");               // an enclosed space on the floor with no room: its people are in no count
        var people = Look.Words($"{f["people"]!.GetValue<int>():N0}" + (missing > 0 || gap is not null ? " so far" : "")).Bold();
        var body = new StackPanel { Children = { Look.Row($"{Str(f, "name")} total", people, 0) } };
        if (missing > 0)
            body.Children.Add(Look.Words(missing == 1 ? "1 room has no count yet" : $"{missing} rooms have no count yet", Look.Caption, Mark("needs_input").Ink, 1));
        if (gap is not null)
            body.Children.Add(Look.Words(gap, Look.Caption, Mark("needs_input").Ink, 1));
        if (Str(f, "note") is { } note)
            body.Children.Add(Look.Words(note, Look.Caption, Mark("architect_review").Ink, 1));
        var card = Look.Card(body);
        AutomationProperties.SetName(card, $"{Str(f, "name")} total");
        return card;
    }

    private Border OccupantRow(JsonNode i)
    {
        var open = _open == Id(i);
        var (mark, edge, ink) = Mark(Str(i, "filter")!);
        var line = new DockPanel();
        var m = Look.Mark(mark, edge);
        m.Margin = new Thickness(8, 0, 0, 0);
        m.ToolTip = Str(i, "filter") switch { "pass" => "Counted", "needs_input" => "Needs an answer", "architect_review" => "A person's check", _ => "Not allowed" };
        DockPanel.SetDock(m, Dock.Right);
        line.Children.Add(m);
        if (Str(i, "says") is { } people)
        {
            var n = Look.Words(people, wrap: false).Bold();
            n.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(n, Dock.Right);
            line.Children.Add(n);
        }
        line.Children.Add(Look.Words(Str(i, "name")!, Look.Body).Bold());
        var body = new StackPanel { Children = { line } };
        var under = string.Join(" · ", new[] { Str(i, "room") is null ? null : Str(i, "use_label") ?? "Unconfirmed", Str(i, "room") is null ? null : Value(i, "Area") }.Where(x => x is not null));
        if (under.Length > 0)
            body.Children.Add(Look.Muted(under, 1));
        var ask = Arr(i["asks"]).FirstOrDefault();
        if ((Str(i, "reason") ?? (ask is null ? null : Str(ask, "headline"))) is { } says)
            body.Children.Add(Look.Words(says, Look.Caption, ink, 1));
        if (open)
            foreach (var part in OccupantCard(i, ask))
                body.Children.Add(part);
        var card = Look.Card(body);
        if (open)
            card.SetResourceReference(Border.BorderBrushProperty, PanelTokens.Accent);
        AutomationProperties.SetName(card, Str(i, "name")!);
        Clickable(card, () => Click(i));
        return card;
    }

    private IEnumerable<UIElement> OccupantCard(JsonNode i, JsonNode? ask)
    {
        var first = true;
        foreach (var v in Arr(i["values"]))
        {
            var words = Look.Words(Str(v, "value")!);
            words.TextAlignment = TextAlignment.Right;
            yield return Look.Row(Str(v, "label")!, words, first ? 8 : 4);
            first = false;
        }
        foreach (var f in Arr(i["facts"]))
            yield return Str(f, "key") == "load_function" ? FunctionOf(i, f) : Fact(f, Str(f, "scope") == "room" ? [i] : null);
        if (ask?["goto"]?.GetValue<int>() is { } step)          // settled in an earlier step
        {
            var go = Look.Button(step == 1 ? Str(ask, "headline")! : $"Go to step {step:00}", false, () => GoTo(step, step == 1 ? "use:" + Str(i, "room") : null));
            go.HorizontalAlignment = HorizontalAlignment.Left;
            go.Margin = new Thickness(0, 8, 0, 0);
            yield return go;
        }
        foreach (var note in Strs(i["notes"]))
            yield return Look.Muted(note, 4);
        yield return Look.Row("Code", Look.Link($"2025 BCNYS §{Str(i["code"]!, "section")} {(_quote ? "▴" : "▾")}", "Code", () => { _quote = !_quote; Rows(); }));
        if (_quote)
            yield return Look.Words("“" + Str(i["code"]!, "quote") + "”", Look.Caption, PanelTokens.TextMuted, 4);
    }

    /// <summary>The rows of Table 1004.5 to choose from, under the table's own headings, where the room's use doesn't settle it.</summary>
    private FrameworkElement FunctionOf(JsonNode i, JsonNode f)
    {
        var choices = Strs(f["answers"]).Select(a => a.Split(": ", 2) is [var heading, var row] ? new Choice(a, row, heading) : new Choice(a, a, "")).ToList();
        var name = $"Function: {Str(i, "name")}";
        return Field("Function", Controls.TickList(name, "Choose", choices, Str(f, "value"),
            v => Act([i], new JsonObject { ["do"] = "fact", ["key"] = "load_function", ["value"] = v, ["rooms"] = Rooms([i]) })));
    }
}
