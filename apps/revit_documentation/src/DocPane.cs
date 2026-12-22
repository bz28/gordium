using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Shapes;
using System.Windows.Input;
using System.Windows.Media;
using Gordium.Revit.Reading;

namespace GordiumDocs;

/// <summary>What the pane asks of Revit. Nothing is written but through <see cref="Act"/> and <see cref="Place"/>, each one
/// click and one undo.</summary>
internal interface IDocActions
{
    /// <summary>The rooms on the levels of these floor plans checked, and no others.</summary>
    void Check(IReadOnlyList<string> plans);
    /// <summary>The project's floor plans asked for again (<see cref="DocPane.Plans"/>).</summary>
    void Plans();
    void OpenPlan(string plan);
    void Act(JsonObject action);
    void Show(IReadOnlyList<string> elements, string? level, IReadOnlyList<(double X, double Y)> at);
    void Place(string space);
    void Preview(IReadOnlyList<Shade> shades, bool outlines = false);
    /// <summary>Step 07's routes and door numbers drawn over the plans; none to take them off.</summary>
    void Routes(RouteDrawing drawing);
    /// <summary>The level's plan brought to the front; `any`: only when none of the plans looked at is there already.</summary>
    void Plan(string level, bool any);
    /// <summary>Step 04: one wall's or door's type changed in the model, or a wall of the type placed along a room
    /// separation line; one undo (FirePage, DocJob.Retype).</summary>
    void Retype(string element, string type);
}

/// <summary>A room's shade on the plan: its group's colour, lighter while it is only suggested.</summary>
internal sealed record Shade(string Room, string Level, string Colour, bool Approved, string Group = "");

/// <summary>A floor plan the architect can have looked at: its level, and how many rooms that level has.</summary>
internal sealed record FloorPlan(string Id, string Name, string Level, string LevelName, int Rooms);

/// <summary>The Documentation pane: step 01 (confirm room use), step 02 (occupancy group), step 03 (mixed uses), step 04
/// (fire protection, in FirePage.cs), step 05 (count occupants, in DocPaneOccupants.cs), step 06 (room exit limits, in
/// DocPaneExits.cs) and step 07 (connect rooms, in DocPane.Connect.cs). It shows the checker's answer and decides nothing: every word of a result, count and group is the answer's.</summary>
internal sealed partial class DocPane : UserControl
{
    private readonly IDocActions _do;
    private readonly StackPanel _band = new() { Margin = new Thickness(12, 8, 12, 8) };      // the header: the project, and when
    private readonly StackPanel _top = new() { Margin = new Thickness(12, 0, 12, 4) };
    private readonly Border _foot = new() { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(12, 8, 12, 8) };
    private readonly LazyList _list = new();
    private readonly Dictionary<string, int> _at = [];                  // where each item is in the list
    private JsonObject? _answer;
    private string? _problem, _open, _level, _checked, _acted;
    private bool _busy, _stale, _onPlan = true, _quote;
    private string _project = "";
    private IReadOnlyList<FloorPlan> _plans = [];
    private readonly HashSet<string> _ticked = [];                      // the floor plans to look at
    private HashSet<string> _looked = [];                               // those the answer is of
    private bool _asked;                                                // a check was asked for and has not come back
    private readonly List<(string? Room, JsonObject Action)> _typed = [];      // typed, or clicked while busy, and not yet sent
    private readonly System.Windows.Threading.DispatcherTimer _wait = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private int _projects;                                              // counts the projects shown: a box is of one only
    private bool _picking = true;                                       // the list is the floor plans, not an answer
    private readonly HashSet<string> _math = [];                        // step 03: the approaches whose math is shown, by level and approach

    internal int Step { get; private set; } = 1;
    internal bool Checked => _answer is not null;

    internal DocPane(IDocActions actions)
    {
        _do = actions;
        _wait.Tick += (_, _) => Waited();
        Look.Apply(this);
        var page = new DockPanel();
        page.SetResourceReference(Panel.BackgroundProperty, PanelTokens.BgPane);
        _foot.SetResourceReference(Border.BackgroundProperty, PanelTokens.BgSurface);
        _foot.SetResourceReference(Border.BorderBrushProperty, PanelTokens.Line);
        SetResourceReference(FontFamilyProperty, Look.Body + ".family");
        var band = new Border { Child = _band };
        band.SetResourceReference(Border.BackgroundProperty, PanelTokens.BgHeader);
        DockPanel.SetDock(band, Dock.Top);
        DockPanel.SetDock(_top, Dock.Top);
        DockPanel.SetDock(_foot, Dock.Bottom);
        page.Children.Add(band);
        page.Children.Add(_top);
        page.Children.Add(_foot);
        page.Children.Add(_list);
        Content = page;
        MinWidth = 260;
        Draw();
    }

    // ---- what Revit's side says --------------------------------------------------------------------------------------

    /// <summary>Another project is in front, or none: nothing of the last one stays.</summary>
    internal void Project(string? title)
    {
        (_project, _answer, _problem, _open, _level, _checked, _acted) = (title ?? "", null, null, null, null, null, null);
        _typed.Clear();
        _math.Clear();
        _projects++;
        (_stale, _busy, Step) = (false, false, 1);
        (_plans, _looked, _picking, _asked) = ([], [], true, false);
        _ticked.Clear();
        Draw();
    }

    /// <summary>The project's floor plans, as they are now; `ticked`: those chosen here before, when the project has just come to the front.</summary>
    internal void Plans(IReadOnlyList<FloorPlan> plans, IEnumerable<string>? ticked = null)
    {
        _plans = plans;
        _ticked.UnionWith(ticked ?? []);
        _ticked.IntersectWith(plans.Select(p => p.Id));
        Draw();
    }

    internal bool Picking => _picking;
    internal IReadOnlyList<string> Ticked => [.. _ticked];

    /// <summary>Every floor plan with rooms ticked: for the trial's hands.</summary>
    internal void TickAll() => _ticked.UnionWith(_plans.Where(p => p.Rooms > 0).Select(p => p.Id));

    /// <summary>A check asked for, of the floor plans ticked; with none there is nothing to look at.</summary>
    internal void Ask()
    {
        if (_ticked.Count == 0)
            return;
        Close();
        (_looked, _asked) = ([.. _ticked], true);         // the floor plans stay until the answer is in
        _do.Check([.. _looked]);
    }

    internal void Busy()
    {
        _busy = true;
        Head();
        Foot();
    }

    /// <summary>The checker's answer; `check`: to a check asked for, not to a click's own writing or its undo.</summary>
    internal void Answer(JsonObject answer, bool check = false)
    {
        var (acted, was) = (_acted, _open);
        var turned = answer["code"] is not null && _answer is not null && _answer["code"] is null;        // to the Residential Code, from a room's card
        (_answer, _problem, _busy, _stale, _acted, _asked) = (answer, null, false, false, null, false);
        _picking &= !check;
        _checked = DateTime.Now.ToString("HH:mm");
        if (_level is not null && (answer["code"] is not null || !Arr(answer["levels"]).Any(l => Str(l, "id") == _level)))
            _level = null;
        // what was open is settled by the click: the next one to settle opens
        var moved = acted is not null && _open == acted && (Find(acted) is not { } it || Str(it, "filter") == "pass");
        if (moved)
            _open = After(acted, true) is { } next ? Id(next) : null;
        if (_open is not null && Find(_open) is null)
            _open = null;
        Draw();
        if (turned)
            _list.ToTop();
        if (check)                                      // from whatever view was in front: both steps are read on a floor plan
            OnAPlan();
        Shades();
        ExitAnswered();                                 // step 06: rooms still being measured are asked for again
        ToOpen();
        if (moved && _open is not null)
            ShowItem(Find(_open)!);
        else if (was is not null && _open is null)      // nothing left to settle: nothing stays picked out on the plan
            _do.Show([], null, []);
    }

    internal void Problem(string words)
    {
        (_problem, _busy, _acted) = (words, false, null);
        if (_asked)                                     // the last answer may be of other floor plans than those now chosen
            (_answer, _asked) = (null, false);
        _picking |= _answer is null;
        if (_answer is null)
            Shades();                                   // nothing of the last answer stays drawn on the plans
        Draw();
    }

    /// <summary>The same project in front again: a notice about what was in front has done its work.</summary>
    internal void Back()
    {
        if (_problem is null || !_problem.StartsWith("a family", StringComparison.Ordinal))
            return;
        _problem = null;
        Head();
    }

    internal void Stale()
    {
        if (_answer is null || _stale || _busy)
            return;
        _stale = true;
        if (Keyboard.FocusedElement is TextBox box && IsAncestorOf(box))
            Head();                             // the row being typed in stays as it is
        else
            Draw();
    }

    /// <summary>A room picked in Revit opens its row here, if this step lists it.</summary>
    internal void Picked(string room)
    {
        if (_answer is not null && !_picking && ExitPicked(room))      // step 06 lists its own rooms
            return;
        if (_answer is null || _picking || _busy || Items().FirstOrDefault(i => Str(i, "room") == room) is not { } it || _open == Id(it))
            return;
        if (_level is not null && Level(it) != _level)
            _level = Level(it);
        (_open, _quote) = (Id(it), false);
        Draw();
        ToOpen();
    }

    // ---- the answer --------------------------------------------------------------------------------------------------

    private static string? Str(JsonNode n, string key) => n[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    private static IEnumerable<JsonNode> Arr(JsonNode? n) => n is JsonArray a ? a.Where(x => x is not null).Select(x => x!) : [];
    private static IEnumerable<string> Strs(JsonNode? n) => Arr(n).Select(x => x.GetValue<string>());
    private static string Id(JsonNode i) => Str(i, "id")!;
    private static string? Level(JsonNode i) => Strs(i["level"]).FirstOrDefault();
    private static string? Use(JsonNode i) => Str(i, "use");

    private IEnumerable<JsonNode> Items() => _answer?["code"] is { } code ? Arr(code["rooms"])
        : Step == 5 ? Arr(_answer?["occupants"]?["items"])
        : Step == 7 ? Arr(_answer?["connect"]?["items"])                // step 07's rows are its own (DocPane.Connect.cs)
        : Arr(_answer?["view"]?["items"]).Where(i => i["step"]!.GetValue<int>() == Step);
    private JsonNode? Find(string id) => Items().FirstOrDefault(i => Id(i) == id);
    /// <summary>The level picked, and what belongs to no one level: rooms not placed, say, stay to be settled.</summary>
    private IEnumerable<JsonNode> Shown() => Items().Where(i => _level is null || Strs(i["level"]) is var on && (!on.Any() || on.Contains(_level)));
    /// <summary>Something the architect still has to fill in: a room given its group (approved) with no question left
    /// unanswered is filled, even when the checker can't pass it (its row still says why: never shown as a pass).</summary>
    private static bool Left(JsonNode i) => Str(i, "filter") is var f && f != "pass"
        && !(Str(i, "approved") is not null && f != "needs_input") && i["settled"] is null;       // step 05: stated, a person's check

    /// <summary>The next thing left to settle below a row, round to the top; below none, the first.</summary>
    private JsonNode? After(string? id, bool rooms)
    {
        var all = Shown().ToList();
        var at = all.FindIndex(i => Id(i) == id);
        return all.Skip(at + 1).Concat(all.Take(at + 1)).FirstOrDefault(i => Left(i) && (!rooms || Str(i, "room") is not null));
    }

    private void Next()
    {
        if (After(_open, false) is not { } next)
            return;
        (_open, _quote) = (Id(next), false);
        Foot();
        Rows();
        ToOpen();
        ShowItem(next);
    }

    /// <summary>One use proposed and not confirmed: the rooms a single click confirms.</summary>
    private static bool Proposed(JsonNode i) => Str(i, "rule") == "room_use" && Str(i, "filter") == "architect_review" && Use(i) is not null;

    /// <summary>One group given by the code and nothing left to say: the rooms a single click approves.</summary>
    private static bool Suggested(JsonNode i) => Str(i, "room") is not null && Str(i, "approved") is null && Arr(i["suggested"]).Count() == 1
        && Arr(i["asks"]).FirstOrDefault() is { } a && Str(a, "kind") == "confirm";

    private IEnumerable<JsonNode> Groups => Arr(_answer?["groups"]);
    private string Colour(string group) => Str(Groups.First(g => Str(g, "value") == group), "colour")!;

    // ---- the page ----------------------------------------------------------------------------------------------------

    private void Draw()
    {
        Head();
        Foot();
        Rows();
    }

    private void Head()
    {
        _band.Children.Clear();
        _top.Children.Clear();
        var name = new DockPanel();
        if (!_picking)
        {
            var check = Look.Button("Check again", true, Ask);
            check.IsEnabled = !_busy;
            check.VerticalAlignment = VerticalAlignment.Top;
            check.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(check, Dock.Right);
            name.Children.Add(check);
        }
        name.Children.Add(Look.Words(_project.Length > 0 ? _project : "No project open", Look.Title, wrap: false));
        _band.Children.Add(name);
        var when = _busy ? "Checking…" : _picking ? null : $"Checked {_checked}" + (Str(_answer!, "phase") is { } p ? $" · {p}" : "");
        if (when is not null)
            _band.Children.Add(Look.Muted(when, 4));
        if (_problem is not null)
            _top.Children.Add(Look.Banner(char.ToUpperInvariant(_problem[0]) + _problem[1..], 8));
        _list.IsHitTestVisible = _foot.IsHitTestVisible = !_busy;
        if (_project.Length == 0)
            return;
        if (_picking)
        {
            var title = Look.Words(_plans.Count > 0 ? "Floor plans to check" : "No floor plans in this project", Look.Question);
            title.Margin = new Thickness(0, 12, 0, 0);
            _top.Children.Add(title);
            return;
        }
        if (_stale && !_busy)
            _band.Children.Add(Look.Strip("Model changed after " + _checked));
        if (_answer!["code"] is not null)
            return;
        var step = Steps().First(s => s["n"]!.GetValue<int>() == Step);
        var line = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        var levels = Arr(_answer["levels"]).ToList();
        if (levels.Count > 0)
        {
            var at = Controls.TickList("Level", "All levels",
                [new("", "All levels", ""), .. levels.Select(l => new Choice(Str(l, "id")!, Str(l, "name")!, "Levels", Note: l["rooms"]!.ToString()))], _level ?? "", v =>
                {
                    Close();
                    _level = v is "" ? null : v;
                    Draw();
                    if (_level is not null)
                        _do.Plan(_level, false);
                });
            at.Width = 140;
            DockPanel.SetDock(at, Dock.Right);
            line.Children.Add(at);
        }
        line.Children.Add(Look.Words(Str(step, "title")!, Look.Question));
        _top.Children.Add(line);
    }

    /// <summary>Back to the floor plans, those the answer is of ticked.</summary>
    private void Pick()
    {
        Close();
        (_picking, Step, _problem) = (true, 1, null);
        _ticked.Clear();
        _ticked.UnionWith(_looked);
        Shades();                           // step 03's outline and the groups' shading off the plans while plans are picked
        Draw();
        _list.ToTop();
        _do.Plans();
    }

    /// <summary>A floor plan to tick; its name clicked brings it up in Revit. Its level is said when its name doesn't.</summary>
    private Border PlanRow(FloorPlan p)
    {
        var tick = new CheckBox { IsChecked = _ticked.Contains(p.Id), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(tick, "Look at " + p.Name);
        tick.Click += (_, _) =>
        {
            if (tick.IsChecked == true) _ticked.Add(p.Id); else _ticked.Remove(p.Id);
            Foot();
        };
        var rooms = Look.Muted(p.Rooms == 0 ? "No rooms" : p.Rooms == 1 ? "1 room" : $"{p.Rooms} rooms");
        rooms.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(rooms, Dock.Right);
        var body = new StackPanel { Children = { new DockPanel { Children = { tick, rooms, Look.Words(p.Name).Bold() } } } };
        if (!p.Name.Contains(p.LevelName, StringComparison.CurrentCultureIgnoreCase))
        {
            var level = Look.Muted("Level: " + p.LevelName, 1);
            level.Margin = new Thickness(Beside, 1, 0, 0);
            body.Children.Add(level);
        }
        var card = Look.Card(body);
        AutomationProperties.SetName(card, p.Name);
        Clickable(card, () => _do.OpenPlan(p.Id));
        return card;
    }

    private IEnumerable<JsonNode> Steps() => Arr(_answer!["tree"]).SelectMany(s => Arr(s["steps"]));

    /// <summary>A filter's mark and colours; once the model has changed, none: never a pass's green over what may not hold now.</summary>
    private (string Mark, string Edge, string Ink) Mark(string filter) =>
        Look.Filter(filter) is var f && _stale ? (f.Mark, PanelTokens.StatusNa, PanelTokens.TextMuted) : f;

    private static void Clickable(Border card, Action click)
    {
        card.Cursor = Cursors.Hand;
        card.Focusable = true;
        card.SetResourceReference(FocusVisualStyleProperty, "focus.ring.inside");
        card.MouseLeftButtonUp += (_, e) => { if (!e.Handled) { e.Handled = true; click(); } };
        card.KeyDown += (_, e) => { if (e.Key == Key.Enter && e.OriginalSource == card) { e.Handled = true; click(); } };
    }

    internal void GoTo(int step, string? open = null)
    {
        Close();
        if (step != Step)
            _problem = null;                // what went wrong in a step is said in that step
        (Step, _open, _quote) = (step, open, false);
        if (open is not null && Find(open) is { } it && _level is not null && !Strs(it["level"]).Contains(_level))
            _level = Level(it);
        Draw();
        if (step is 2 or 3 or 5 or 6 or 7)
            OnAPlan();
        Shades();
        if (step == 6)
            ExitEnter();
        if (open is null)
            _list.ToTop();
        else
            ToOpen();
    }

    private void Foot()
    {
        _foot.Visibility = _picking && _plans.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (_foot.Visibility != Visibility.Visible)
            return;
        var line = new DockPanel { LastChildFill = false };
        void Right(Button b)
        {
            DockPanel.SetDock(b, Dock.Right);
            b.Margin = new Thickness(8, 0, 0, 0);
            line.Children.Add(b);
        }
        _foot.Child = line;
        if (_picking)
        {
            var next = Look.Button("Next", true, Ask);
            next.IsEnabled = !_busy && _ticked.Count > 0;
            Right(next);
            return;
        }
        var code = _answer!["code"] is not null;
        line.Children.Add(Look.Button("Back", false, () => { if (code || Step == 1) Pick(); else GoTo(Live(-1)); }));
        if (code)
            return;
        if (Step == 6)
        {
            ExitFoot(line, Right);              // DocPaneExits.cs
            return;
        }
        if (Step is >= 3 and < 7)
        {
            LaterFoot(line, Right);             // DocPaneOccupants.cs
            return;
        }
        if (Shown().Count(Left) is > 0 and var left)
        {
            var next = Look.Link($"{left} left", "Next one left", Next);
            next.Margin = new Thickness(8, 0, 0, 0);
            line.Children.Add(next);
        }
        if (Step == 7)
        {
            Right(Look.Button("Next room", true, NextRoom));
            return;
        }
        var on = _open is null ? null : Find(_open);
        // the open room's own button, and beside it the one for every room ready
        void Ready(Func<JsonNode, bool> ready, string does, string what, string one, Action<List<JsonNode>> act)
        {
            var mine = on is not null && ready(on);
            if (mine)
            {
                var b = Look.Button(one, true, () => act([on!]));
                (b.Content, b.ToolTip) = (one.Split(' ')[0] is var word && Step == 2 ? word : one, one);     // step 02 has Next beside it: its first word fits
                Right(b);
            }
            if (Shown().Where(ready).ToList() is not { Count: > 0 } many || mine && many.Count == 1)
                return;
            var says = $"{does} {many.Count} suggested {what}{(many.Count == 1 ? "" : "s")}";
            var all = Look.Button(mine ? $"All {many.Count}" : $"{does} all {many.Count}", !mine, () => act(many));
            all.ToolTip = says;
            AutomationProperties.SetName(all, says);
            Right(all);
        }
        if (Step == 1)
        {
            Ready(Proposed, "Confirm", "use", "Confirm use", r => ConfirmUse(r));
            Right(Look.Button("Next", _answer!["steps"]!["1"]!["done"]!.GetValue<bool>(), () => GoTo(2)));
        }
        else
        {
            Ready(Suggested, "Approve", "group", "Approve group", r => Approve(r));
            Right(Look.Button("Next", _answer!["steps"]?["2"]?["done"]?.GetValue<bool>() == true, () => GoTo(3)));
        }
    }

    private void Rows()
    {
        var rows = new List<Func<UIElement>>();
        if (_picking)
            rows.AddRange(_plans.Select(p => (Func<UIElement>)(() => PlanRow(p))));
        else if (_answer is not null)
        {
            var code = _answer["code"];
            if (code is not null)
                rows.Add(() => Code(code));
            if (code is null && Step == 2 && Planned().Count > 0)
                rows.Add(Legend);
            string? on = null;
            _at.Clear();
            if (code is null && Step == 3)
            {
                if (Arr(_answer["mixed"]?["building"]).Any())
                    rows.Add(Building);
                rows.AddRange(Arr(_answer["mixed"]?["levels"]).Where(l => _level is null || Str(l, "id") == _level || l["other_phase"] is not null).Select(l => (Func<UIElement>)(() => Story(l))));
            }
            if (code is null && Step == 4)
                rows.AddRange(FireRows());
            if (code is null && Step == 5)
                OccupantRows(rows);
            if (code is null && Step == 6)
                ExitRows(rows);
            if (code is null && Step == 7)
            {
                if (_open is not null && Filtered().All(i => Id(i) != _open))
                    _only = null;       // a row opened from "N left", a pick in Revit or an answer is always listed
                rows.AddRange(ConnectTop());
            }
            foreach (var i in Step == 7 && code is null ? Filtered() : Step >= 3 ? [] : Shown())
            {
                // a heading where a level's rooms begin, while every level is listed
                if (_level is null && i["level"] is JsonArray { Count: 1 } && Str(i, "id") != "spaces:bare" && Level(i) is { } level && level != on)
                {
                    on = level;
                    rows.Add(() => Look.Words(LevelName(level), "type.overline", PanelTokens.TextMuted, 12));
                }
                _at[Id(i)] = rows.Count;
                rows.Add(() => code is null ? Row(i) : Under(i));
            }
        }
        _list.Fill(rows);
        Routed();                                   // step 07's routes follow what is listed and open
    }

    // ---- a row and its card ------------------------------------------------------------------------------------------

    private Border Row(JsonNode i)
    {
        if (Step == 7)
            return ConnectRow(i);
        var open = _open == Id(i);
        var (mark, edge, ink) = Mark(Str(i, "filter")!);
        var line = new DockPanel();
        if (Tick(i) is { } tick)
            line.Children.Add(tick);
        var m = Look.Mark(mark, edge);
        m.Margin = new Thickness(8, 0, 0, 0);
        m.ToolTip = Str(i, "filter") switch { "pass" => "Done", "needs_input" => "Needs an answer", "architect_review" => Proposed(i) ? "Confirm its use" : Suggested(i) ? "Approve its group" : "Yours to decide", _ => "Not allowed" };
        DockPanel.SetDock(m, Dock.Right);
        line.Children.Add(m);
        if (Step == 2 && Given(i) is { } group)
        {
            var g = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 0, 0),
                                     Children = { Look.Swatch(Colour(group), Str(i, "approved") is not null), Look.Words(Short(group)).Bold() } };
            DockPanel.SetDock(g, Dock.Right);
            line.Children.Add(g);
        }
        line.Children.Add(Look.Words(Str(i, "name")!, Look.Body).Bold());
        var body = new StackPanel { Children = { line } };
        TextBlock In(TextBlock t)                // under the name, not under its tick
        {
            if (Str(i, "room") is not null && line.Children[0] is CheckBox)
                t.Margin = new Thickness(Beside, t.Margin.Top, 0, 0);
            return t;
        }
        var under = string.Join(" · ", new[] { Str(i, "use_label") is { } use ? (Proposed(i) ? "Suggested: " : "") + use : (Str(i, "room") is null ? null : "Unconfirmed"), Value(i, "Measured area") }.Where(x => x is not null));
        if (under.Length > 0)
            body.Children.Add(In(Look.Muted(under, 1)));
        // a use proposed or a group suggested is said by its words and its tick
        if (!Proposed(i) && !Suggested(i) && (Str(i, "reason") ?? (Arr(i["asks"]).FirstOrDefault() is { } ask ? OfBuilding(ask) ? "Needs an answer" : Str(ask, "headline") : null)) is { } says)
            body.Children.Add(In(Look.Words(says, Look.Caption, ink, 1)));
        if (open)
            foreach (var part in Step == 1 ? Card1(i) : Card2(i))
                body.Children.Add(part);
        var card = Look.Card(body);
        if (open)
            card.SetResourceReference(Border.BorderBrushProperty, PanelTokens.Accent);
        AutomationProperties.SetName(card, Str(i, "name")!);
        Clickable(card, () => Click(i));
        return card;
    }

    /// <summary>A room while the building is the Residential Code's: that code, set by the one answer; nothing to tick or approve.</summary>
    private Border Under(JsonNode i)
    {
        var tag = Look.Tag(Str(i, "under")!);
        DockPanel.SetDock(tag, Dock.Right);
        var card = Look.Card(new StackPanel { Children = { new DockPanel { Children = { tag, Look.Words(Str(i, "name")!).Bold() } }, Look.Muted(Str(i, "area")!) } });
        if (_open == Id(i))
            card.SetResourceReference(Border.BorderBrushProperty, PanelTokens.Accent);
        AutomationProperties.SetName(card, Str(i, "name")!);
        Clickable(card, () => Click(i));
        return card;
    }

    /// <summary>A question of the whole building: in the card of each room that turns on it, and one answer is every room's;
    /// its words aren't repeated on every row that waits on it.</summary>
    private bool OfBuilding(JsonNode ask) => Str(ask, "field") is { } key && Str(ask, "key") == "fact:" + key;

    private string LevelName(string id) => Arr(_answer!["levels"]).Where(l => Str(l, "id") == id).Select(l => Str(l, "name")).FirstOrDefault() ?? "";

    /// <summary>"Other" groups said short beside a name.</summary>
    private static string Short(string group) => group switch { "none" => "No group needed", _ => group };

    /// <summary>A row clicked opens and shows its room in Revit; clicked again, it closes.</summary>
    private void Click(JsonNode i)
    {
        var was = _open == Id(i);
        (_open, _quote) = (was ? null : Id(i), false);
        Foot();
        Rows();
        if (was)
            _do.Show([], null, []);
        else
        {
            ToOpen();
            ShowItem(i);
        }
    }

    /// <summary>The open row closed, and its room no longer picked out in Revit.</summary>
    private void Close()
    {
        if (_open is not null)
            _do.Show([], null, []);
        _open = null;
    }

    private void ShowItem(JsonNode i, JsonNode? part = null) =>
        _do.Show([.. Strs(i["elements"])], Level(i), [.. Arr((part ?? i)["at"]).Select(p => (p[0]!.GetValue<double>(), p[1]!.GetValue<double>()))]);

    private static string? Value(JsonNode i, string label) => Arr(i["values"]).FirstOrDefault(v => Str(v, "label") == label) is { } v ? Str(v, "value") : null;

    /// <summary>The group a row shows: the one approved, or the one the code gives.</summary>
    private static string? Given(JsonNode i) => Str(i, "approved") ?? (Arr(i["suggested"]).Count() == 1 ? Strs(i["suggested"]).First() : null);

    private CheckBox? Tick(JsonNode i)
    {
        if (Str(i, "room") is null)
            return null;
        var on = Step == 1 ? Str(i, "filter") == "pass" : Str(i, "approved") is not null;
        var can = on || (Step == 1 ? Proposed(i) : Suggested(i));
        var t = new CheckBox { IsChecked = on, IsEnabled = can, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Opacity = can ? 1 : 0.45 };
        AutomationProperties.SetName(t, (Step == 1 ? "Confirm " : "Approve ") + Str(i, "name"));
        t.Click += (_, _) =>
        {
            if (Step == 1)
                ConfirmUse([i], on);
            else
                Approve([i], on);
        };
        return t;
    }

    private void ConfirmUse(List<JsonNode> items, bool clear = false) => Act(items, new JsonObject
    {
        ["do"] = "use", ["rooms"] = Rooms(items), ["uses"] = new JsonArray([.. items.Select(i => clear ? null : (JsonNode)Use(i)!)]),
    });

    private void Approve(List<JsonNode> items, bool clear = false) => Act(items, new JsonObject
    {
        ["do"] = "group", ["rooms"] = Rooms(items), ["groups"] = new JsonArray([.. items.Select(i => clear ? null : (JsonNode)Strs(i["suggested"]).First())]),
    });

    private static JsonArray Rooms(List<JsonNode> items) => new([.. items.Select(i => (JsonNode)Str(i, "room")!)]);

    private void Act(List<JsonNode> items, JsonObject action)
    {
        if (Keyboard.FocusedElement is TextBox { IsKeyboardFocused: true } box && IsAncestorOf(box))
            Keyboard.ClearFocus();                  // what is typed there comes before this click
        _typed.Add((items.Count == 1 ? Id(items[0]) : null, action));
        SendTyped();
    }

    /// <summary>Text typed in a box just left. It waits for the click that took the keyboard away, so that both are written
    /// together, and for the next box to be left too: nothing is redrawn under the architect's hands.</summary>
    private void Typed(List<JsonNode> items, JsonObject action, int project, bool now)
    {
        if (project != _projects)                   // of a project no longer in front
            return;
        _typed.Add((items.Count == 1 ? Id(items[0]) : null, action));
        if (now)
            SendTyped();
        else
            _wait.Start();
    }

    /// <summary>All that waits, as one write and one undo; while another is being worked out it goes on waiting.</summary>
    internal void SendTyped()
    {
        _wait.Stop();
        if (_typed.Count == 0)
            return;
        if (_busy)
        {
            _wait.Start();
            return;
        }
        var all = _typed.ToList();
        _typed.Clear();
        _acted = all[^1].Room;
        _do.Act(all.Count == 1 ? all[0].Action : new JsonObject { ["do"] = "several", ["actions"] = new JsonArray([.. all.Select(a => (JsonNode)a.Action)]) });
    }

    private void Waited()
    {
        if (Mouse.LeftButton != MouseButtonState.Pressed && !(Keyboard.FocusedElement is TextBox box && IsAncestorOf(box)))
            SendTyped();
    }

    private IEnumerable<UIElement> Card1(JsonNode i)
    {
        if (Str(i, "rule") == "room_use" && Str(i, "room") is not null)
        {
            yield return Look.Row("Plan label", Look.Words(Value(i, "Plan label")!, wrap: false), 8);
            yield return Look.Row("Measured area", Look.Words(Value(i, "Measured area")!));
            yield return Uses([i], "Activity");
            yield break;
        }
        var rooms = Strs(i["rooms"]).ToList();
        foreach (var r in rooms.Take(Listed))
            yield return Look.Words(r, top: 4, wrap: false);
        if (rooms.Count > Listed)
            yield return Look.Muted($"{rooms.Count - Listed} more", 4);
        foreach (var part in Arr(i["parts"]))
        {
            var line = Space(i, part, Str(part, "label")!);
            var show = Look.Link(Str(part, "label")!, $"Show {Str(part, "label")}", () => ShowItem(i, part));
            line.Children.Insert(0, show);
            yield return line;
        }
        if (Strs(i["spaces"]).Any())
            yield return Space(i, i, Arr(i["parts"]).Any() ? "all" : "");
    }

    /// <summary>What can be said of a space with no room, or of several: not a room, or a room placed in the one.</summary>
    private DockPanel Space(JsonNode i, JsonNode part, string which)
    {
        var spaces = Strs(part["spaces"]).ToList();
        var line = new DockPanel { Margin = new Thickness(0, 8, 0, 0), LastChildFill = false };
        var words = Str(i, "id") == "spaces:bare" ? "No rooms on these levels" : which == "all" ? "None are rooms" : spaces.Count == 1 ? "Not a room" : "Not rooms";
        var not = new CheckBox { Content = Look.Words(words), IsEnabled = Arr(part["at"]).Any(), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(not, which is "" or "all" ? words : $"{words}: {which}");
        not.Click += (_, _) => Act([i], new JsonObject { ["do"] = "not_rooms", ["spaces"] = new JsonArray([.. spaces.Select(s => (JsonNode)s)]) });
        if (spaces.Count == 1)
        {
            var place = Look.Button("Place room", false, () => _do.Place(spaces[0]));
            if (which.Length > 0)
                AutomationProperties.SetName(place, $"Place room: {which}");
            DockPanel.SetDock(place, Dock.Right);
            line.Children.Add(place);
        }
        if (which is not ("" or "all"))
        {
            not.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(not, Dock.Right);
        }
        line.Children.Add(not);
        return line;
    }

    /// <summary>The uses as a tick list.</summary>
    private DockPanel Uses(List<JsonNode> rooms, string name)
    {
        var i = rooms[0];
        var offered = Strs(i["candidates"]).ToHashSet();
        var uses = Arr(_answer!["uses"]).Select(u => new Choice(Str(u, "id")!, Str(u, "label")!, Str(u, "list")!, offered.Contains(Str(u, "id")!))).ToList();
        return Field(name, Controls.TickList(name, Str(i, "use_label") ?? "Choose", uses, Str(i, "filter") == "pass" ? Use(i) : null,
            v => Act(rooms, new JsonObject { ["do"] = "use", ["rooms"] = Rooms(rooms), ["use"] = v })));
    }

    private const int Listed = 12;
    private const double Beside = 26;             // from a card's edge to the name beside its tick

    private static DockPanel Field(string label, FrameworkElement control)
    {
        var l = Look.Words(label, ink: PanelTokens.TextMuted);
        l.Margin = new Thickness(0, 0, 8, 0);
        l.MinWidth = 50;
        if (label.Length > 22)                  // too long to stand beside it
        {
            control.Margin = new Thickness(0, 4, 0, 0);
            DockPanel.SetDock(l, Dock.Top);
        }
        return new DockPanel { Margin = new Thickness(0, 8, 0, 0), Children = { l, control } };
    }

    private IEnumerable<UIElement> Card2(JsonNode i)
    {
        if (Str(i, "room") is not { } room)
            yield break;
        if (i["unconfirmed"] is not null)
        {
            var go = Look.Button(Str(Arr(i["asks"]).First(), "headline")!, false, () => GoTo(1, "use:" + room));
            go.HorizontalAlignment = HorizontalAlignment.Left;
            go.Margin = new Thickness(0, 8, 0, 0);
            yield return go;
            yield break;
        }
        foreach (var v in Arr(i["values"]))
        {
            var label = Str(v, "label")!;
            yield return Look.Row(label == "Use" ? "Activity" : label, Look.Words(Str(v, "value")!), label == "Use" ? 8 : 4);
            if (Str(v, "how") is { } how)
            {
                var sum = Look.Muted($"{how}, §{Str(v, "section")}");
                sum.HorizontalAlignment = HorizontalAlignment.Right;
                yield return sum;
            }
        }
        foreach (var f in Arr(i["facts"]))
            yield return Fact(f, Str(f, "scope") == "room" ? [i] : null);
        var approved = Str(i, "approved");
        yield return Group([i], "Group");
        if (Str(i, "schedule_says") is { } own && own != approved)
            yield return Look.Row("Occupancy in Revit", Look.Words(own, wrap: false));
        yield return Look.Row("Code", Look.Link($"2025 BCNYS §{Str(i["code"]!, "section")} {(_quote ? "▴" : "▾")}", "Code", () => { _quote = !_quote; Rows(); }));
        if (_quote)
            yield return Look.Words("“" + Str(i["code"]!, "quote") + "”", Look.Caption, PanelTokens.TextMuted, 4);
    }

    /// <summary>The groups to choose from, the ones the code gives first; the choice approves it for every room given.</summary>
    private FrameworkElement Group(List<JsonNode> rooms, string name)
    {
        var offered = Strs(rooms[0]["suggested"]).ToHashSet();
        var choices = Groups.Select(g => new Choice(Str(g, "value")!, Str(g, "label")!, Heading(Str(g, "value")!), offered.Contains(Str(g, "value")!), Str(g, "colour"))).ToList();
        return Field(name, Controls.TickList(name, offered.Count == 1 ? choices.First(c => c.First).Label : offered.Count > 1 ? "Choose" : "Not known yet", choices,
            rooms.Count == 1 ? Str(rooms[0], "approved") : null, v => Act(rooms, new JsonObject { ["do"] = "group", ["rooms"] = Rooms(rooms), ["group"] = v })));
    }

    private static string Heading(string group) => group is "none" ? "Other" : group[0] switch
    {
        'A' => "Assembly", 'B' => "Business", 'E' => "Educational", 'F' => "Factory and industrial", 'H' => "High hazard", 'I' => "Institutional",
        'M' => "Mercantile", 'R' => "Residential", 'S' => "Storage", _ => "Utility",
    };

    /// <summary>A fact the group turns on: a toggle for two answers, a tick list for more, a box for a count.</summary>
    private FrameworkElement Fact(JsonNode f, List<JsonNode>? rooms)
    {
        var project = _projects;
        var (key, name, value, kind) = (Str(f, "key")!, Str(f, "ask")!, Str(f, "value"), Str(f, "control"));
        JsonObject Says(string? v)
        {
            var action = new JsonObject { ["do"] = "fact", ["key"] = key, ["value"] = v };
            if (rooms is not null)
                action["rooms"] = Rooms(rooms);
            return action;
        }
        void Say(string? v) => Act(rooms ?? [], Says(v));
        var answers = Strs(f["answers"]).ToList();
        FrameworkElement control = kind switch
        {
            "toggle" => Controls.Toggle(name, answers[0], answers[1], value, Say),
            "number" => Controls.Number(name, value, (v, now) => Typed(rooms ?? [], Says(v), project, now)),
            "groups" => Controls.TickList(name, "Choose", GroupChoices(), value, Say),
            _ => Controls.TickList(name, "Choose", [.. answers.Select(a => new Choice(a, a, ""))], value, Say),
        };
        var label = Look.Words(value is null ? name : Str(f, "label")!, ink: value is null ? PanelTokens.Text : PanelTokens.TextMuted);
        label.ToolTip = $"{name} §{Str(f, "section")}";
        if (Str(f, "note") is { } note)
            label.Text += $" ({note})";
        if (kind == "number" || kind == "toggle" && answers.Sum(a => a.Length) <= 12)
        {
            label.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(control, Dock.Right);
            return new DockPanel { Margin = new Thickness(0, 8, 0, 0), Children = { control, label } };
        }
        control.Margin = new Thickness(0, 4, 0, 0);
        return new StackPanel { Margin = new Thickness(0, 8, 0, 0), Children = { label, control } };
    }

    /// <summary>Before either step: which code the building is built to, and what it means when that is the Residential Code.</summary>
    private Border Code(JsonNode code)
    {
        var body = new StackPanel { Children = { Look.Words("Building", Look.Title), Fact(code["fact"]!, null) } };
        if (Str(code, "says") is { } says)
            body.Children.Add(Look.Words(says, top: 8));
        if (Str(code, "note") is { } note)
            body.Children.Add(Look.Words(note, ink: PanelTokens.StatusReview, top: 4));
        return Look.Card(body);
    }

    private List<Choice> GroupChoices() => [.. Groups.Where(g => Str(g, "value") is not "none")
        .Select(g => new Choice(Str(g, "value")!, Str(g, "label")!, Heading(Str(g, "value")!), Planned().Any(p => Str(p, "group") == Str(g, "value")), Str(g, "colour")))];

    // ---- step 03: the building, and each story's mixed uses -----------------------------------------------------------

    private static double? Num(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var d) ? d : null;

    /// <summary>What the height and area limits turn on: asked here, or shown as Gordium Setup already answers it.</summary>
    private Border Building()
    {
        var body = new StackPanel { Children = { Look.Words("Building", Look.Title) } };
        foreach (var f in Arr(_answer!["mixed"]!["building"]))
        {
            if (Str(f, "setup") is not { } setup)
            {
                body.Children.Add(Fact(f, null));
                continue;
            }
            var row = Look.Row(Str(f, "label")!, Look.Words(Str(f, "value") ?? ""), 8);
            row.ToolTip = $"From Gordium Setup ({setup}); change it there";
            body.Children.Add(row);
        }
        return Look.Card(body);
    }

    /// <summary>A click of step 03 on one story: its approach saved or taken back, its main group, its floor area.</summary>
    private static JsonObject Mixed(JsonNode level, string key, string? value) =>
        new() { ["do"] = "mixed", ["level"] = Id(level), ["key"] = key, ["value"] = value };

    /// <summary>A story: its area, its groups by share of it, and the three approaches of 508 once they are worked out.</summary>
    private Border Story(JsonNode l)
    {
        var project = _projects;
        var name = Str(l, "name")!;
        var (mark, edge, ink) = Mark(Str(l, "filter")!);
        var m = Look.Mark(mark, edge);
        m.Margin = new Thickness(8, 0, 0, 0);
        m.ToolTip = Str(l, "filter") switch { "pass" => "Done", "needs_input" => "Needs an answer", "architect_review" => "Yours to decide", _ => "Not allowed" };
        DockPanel.SetDock(m, Dock.Right);
        var body = new StackPanel { Children = { new DockPanel { Children = { m, Look.Words(name).Bold() } } } };
        if (l["other_phase"] is { } other)
        {
            // rooms only in another phase: one answer, or its rooms added in Revit
            body.Children.Add(Look.Words(Str(l, "reason") ?? "", Look.Caption, ink, 1));
            var none = new CheckBox { IsChecked = other["confirmed"]?.GetValue<bool>() == true, Margin = new Thickness(0, 2, 6, 0), VerticalAlignment = VerticalAlignment.Top };
            AutomationProperties.SetName(none, $"{Str(other, "text")}: {name}");
            none.Click += (_, _) => Act([], Mixed(l, "rooms", none.IsChecked == true ? "none" : null));
            DockPanel.SetDock(none, Dock.Left);
            body.Children.Add(new DockPanel { Margin = new Thickness(0, 6, 0, 0), Children = { none, Look.Words(Str(other, "text")!) } });
            var asked = Look.Card(body);
            AutomationProperties.SetName(asked, name);
            return asked;
        }
        var area = Num(l["area"]?["sf"]);
        body.Children.Add(Look.Words(area is null ? "Floor area not known" : $"{area:N0} sf", top: 1));    // the floor area alone (Luke, 2026-12-20)
        if (Str(l, "reason") is { } reason && !reason.StartsWith("Pick an approach"))    // the switches below say it (Luke, 2026-12-20)
            body.Children.Add(Look.Words(reason, Look.Caption, ink, 1));

        var groups = Arr(l["groups"]).ToList();
        var of = Num(l["area"]?["share_sf"]) ?? area ?? Num(l["area"]?["rooms_sf"]) ?? 0;          // each group's share of the story's floor area, as the math takes it
        foreach (var g in groups)
        {
            var sf = Num(g["sf"]) ?? 0;
            var share = Look.Muted($"{sf:N0} sf" + (of > 0 ? $" · {Share(sf / of)}" : ""));
            share.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(share, Dock.Right);
            body.Children.Add(new DockPanel { Margin = new Thickness(0, 4, 0, 0), Children = { share, Look.Swatch(Str(g, "colour")!, true), Look.Words(Str(g, "label")!, wrap: false) } });
        }
        if (groups.Count > 1)
            body.Children.Add(Field("Main group", Controls.TickList($"Main group: {name}", "Choose",
                [.. groups.Select(g => new Choice(Str(g, "group")!, Str(g, "label")!, "", Colour: Str(g, "colour")))], Str(l, "main"),
                v => Act([], Mixed(l, "main", v)))));
        if (l["story"]?["ask"]?.GetValue<bool>() == true)
        {
            var stated = l["story"]?["stated"]?.GetValue<bool>() == true ? Num(l["story"]?["number"]) : null;
            var box = Controls.Number($"Story above grade plane: {name}", stated is { } n ? $"{n:0}" : null,
                (v, now) => Typed([], Mixed(l, "story", v), project, now));
            var label = Look.Words("Story above grade plane", ink: PanelTokens.TextMuted);
            label.ToolTip = "Which story above grade plane this level is (202). 0 only for a basement, by the tests of 202. Asked when the building has more than one story or level";
            label.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(box, Dock.Right);
            body.Children.Add(new DockPanel { Margin = new Thickness(0, 8, 0, 0), Children = { box, label } });
            if (l["basement"] is { } basement)
                Basement(body, l, basement);
        }
        if (l["area"]?["ask"]?.GetValue<bool>() == true)
        {
            var box = Controls.Number($"Floor area, sf: {name}", Num(l["area"]?["stated_sf"]) is { } stated ? $"{stated:0}" : null,
                (v, now) => Typed([], Mixed(l, "area", v), project, now));
            var label = Look.Words("Floor area, sf", ink: PanelTokens.TextMuted);
            label.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(box, Dock.Right);
            body.Children.Add(new DockPanel { Margin = new Thickness(0, 8, 0, 0), Children = { box, label } });
        }
        foreach (var way in Arr(l["approaches"]))
            body.Children.Add(Approach(l, way));
        var card = Look.Card(body);
        AutomationProperties.SetName(card, name);
        return card;
    }

    /// <summary>Under a story's number: 0 is a basement only by the tests of 202, shown in plain words. A floor given as 0
    /// has a tick for each; the checker takes it as a basement only once all are ticked. Each tick is one click, one undo.</summary>
    private void Basement(StackPanel body, JsonNode l, JsonNode basement)
    {
        var name = Str(l, "name")!;
        body.Children.Add(Look.Muted(Str(basement, "hint") ?? "", 2));         // shown, not only in the tip (Luke, 2026-12-21)
        if (basement["asked"]?.GetValue<bool>() != true)
            return;
        body.Children.Add(Look.Words(Str(basement, "ask") ?? "", top: 6));
        foreach (var t in Arr(basement["tests"]))
        {
            // the box beside its words, which wrap: every word of a test is read before it is ticked
            var tick = new CheckBox { IsChecked = t["confirmed"]?.GetValue<bool>() == true, Margin = new Thickness(0, 2, 6, 0), VerticalAlignment = VerticalAlignment.Top };
            AutomationProperties.SetName(tick, $"{Str(t, "text")}: {name}");
            tick.Click += (_, _) =>
            {
                // this test alone, on or off: the checker takes the other ticks from the model as it is then, not from this pane
                var click = Mixed(l, "basement", Id(t));
                click["on"] = tick.IsChecked == true;
                Act([], click);
            };
            DockPanel.SetDock(tick, Dock.Left);
            body.Children.Add(new DockPanel { Margin = new Thickness(0, 4, 0, 0), Children = { tick, Look.Words(Str(t, "text")!) } });
        }
        if (Str(basement, "grade_plane") is { } plane)
            body.Children.Add(Look.Muted(plane, 6));
        var key = $"{Id(l)}|202";
        var open = _math.Contains(key);
        body.Children.Add(Look.Link($"The code's words {(open ? "▴" : "▾")}", $"The code's words on a basement: {name}", () =>
        {
            if (!_math.Remove(key))
                _math.Add(key);
            Rows();
        }));
        if (open)
            foreach (var q in Arr(basement["quotes"]))
                body.Children.Add(Look.Words($"2025 BCNYS §202, {Str(q, "term")}: “{Str(q, "words")}”", Look.Caption, PanelTokens.TextMuted, 4));
    }

    /// <summary>An on/off switch, drawn as Gordium's other switch is: the track filled when on, the knob to that side.</summary>
    private static ToggleButton Switch(bool on, bool enabled, string name, Action click)
    {
        const double w = 34, h = 18, knob = 12;
        var track = new Rectangle { Width = w, Height = h, RadiusX = h / 2, RadiusY = h / 2, StrokeThickness = 1.2 };
        track.SetResourceReference(Shape.StrokeProperty, on ? PanelTokens.Accent : PanelTokens.TextMuted);
        track.SetResourceReference(Shape.FillProperty, on ? PanelTokens.Accent : PanelTokens.BgSurface);
        var dot = new Ellipse { Width = knob, Height = knob, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                                Margin = new Thickness(on ? w - knob - 3 : 3, 0, 0, 0) };
        dot.SetResourceReference(Shape.FillProperty, on ? PanelTokens.AccentInk : PanelTokens.TextMuted);
        var b = new ToggleButton { Content = new Grid { Width = w, Height = h, Children = { track, dot } }, IsChecked = on, IsEnabled = enabled,
                                   Template = Plain.Value, Cursor = enabled ? Cursors.Hand : Cursors.Arrow, VerticalAlignment = VerticalAlignment.Center,
                                   Opacity = enabled ? 1 : 0.4, ToolTip = enabled ? null : "Fails: it can't be used" };
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => click();
        return b;
    }

    private static readonly Lazy<ControlTemplate> Plain = new(() =>
    {
        var frame = new FrameworkElementFactory(typeof(Border));
        frame.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        frame.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        var template = new ControlTemplate(typeof(ToggleButton)) { VisualTree = frame };
        template.Seal();
        return template;
    });

    /// <summary>One of the three approaches on a story: whether it passes, the click that saves it (or takes it back), and
    /// its math, notes and the code's words, shown when asked for.</summary>
    private Border Approach(JsonNode l, JsonNode way)
    {
        var (id, title, passes) = (Id(way), Str(way, "title")!, way["passes"]?.GetValue<bool>() == true);
        var status = Str(way, "status") ?? (passes ? "pass" : "fail");          // "review": a person checks it; never shown as a pass
        var of = $"{title}, {Str(l, "name")}";
        var (_, edge, ink) = Mark(status switch { "pass" => "pass", "review" => "needs_input", _ => "fail" });
        var verdict = Look.Tag(Str(way, "verdict") ?? (passes ? "Passes" : "Fails"));
        verdict.SetResourceReference(Border.BackgroundProperty, _stale ? PanelTokens.BgSurface
            : status switch { "pass" => PanelTokens.StatusPassFill, "review" => PanelTokens.StatusReviewFill, _ => PanelTokens.StatusFailFill });
        verdict.SetResourceReference(Border.BorderBrushProperty, edge);
        ((TextBlock)verdict.Child).SetResourceReference(TextBlock.ForegroundProperty, ink);
        DockPanel.SetDock(verdict, Dock.Right);
        var body = new StackPanel { Children = { new DockPanel { Children = { verdict, Look.Words(title).Bold() } } } };

        var key = $"{Id(l)}|{id}";
        var open = _math.Contains(key);
        var line = new DockPanel { Margin = new Thickness(0, 6, 0, 0), LastChildFill = false };
        // one switch per approach, one on at a time (Luke, 2026-12-20): on saves it, and the one on before goes off; on again
        // takes it back. An approach that fails can't be switched on.
        var chosen = Str(l, "chosen") == id;
        var toggle = Switch(chosen, chosen || status != "fail", $"Use {of}", () => Act([], Mixed(l, "approach", chosen ? null : id)));
        DockPanel.SetDock(toggle, Dock.Right);
        line.Children.Add(toggle);
        line.Children.Add(Look.Link($"Show the math {(open ? "▴" : "▾")}", $"Show the math: {of}", () =>
        {
            if (!_math.Remove(key))
                _math.Add(key);
            Rows();
        }));
        body.Children.Add(line);
        if (open)
        {
            foreach (var (step, n) in Strs(way["math"]).Select((step, n) => (step, n)))
                body.Children.Add(Look.Words(step, top: n == 0 ? 6 : 2));
            foreach (var note in Strs(way["notes"]))
                body.Children.Add(Look.Muted(note, 4));
            if (Str(way, "section") is { } section)
                body.Children.Add(Look.Words($"2025 BCNYS §{section}" + (Str(way, "quote") is { Length: > 0 } quote ? $" “{quote}”" : ""), Look.Caption, PanelTokens.TextMuted, 6));
        }
        return Look.Card(body, 8);
    }

    // ---- the legend and the plan --------------------------------------------------------------------------------------

    private List<JsonNode> Planned() => [.. Arr(_answer?["plan"]).Where(p => _level is null || Str(p, "level") == _level)];

    /// <summary>Both steps are read on a floor plan: the picked level's, or any when a sheet or a 3D view, say, is in front.</summary>
    private void OnAPlan()
    {
        if ((_level ?? Arr(_answer?["levels"]).OrderBy(l => l["rooms"]!.GetValue<int>() == 0).Select(l => Str(l, "id")).FirstOrDefault()) is { } level)
            _do.Plan(level, _level is null);
    }

    private void Shades()
    {
        _do.Preview(Step is not (2 or 3) || !_onPlan ? [] : [.. Arr(_answer?["plan"]).Where(p => Str(p, "level") is not null && Str(p, "group") != "none")
            .Select(p => new Shade(Str(p, "room")!, Str(p, "level")!, Str(p, "colour")!, p["approved"]!.GetValue<bool>(), Str(p, "group")!))],
            Step == 3 && _answer is not null && _answer["code"] is null);   // what step 03 measured, while its cards speak of it
        ExitPaths();                    // step 06's paths, on that step alone
    }

    private Border Legend()
    {
        var on = new CheckBox { Content = Look.Words("Show on plan", Look.Caption), IsChecked = _onPlan, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(on, "Show on plan");
        on.Click += (_, _) => { _onPlan = on.IsChecked == true; if (_onPlan) OnAPlan(); Shades(); };
        DockPanel.SetDock(on, Dock.Right);
        var body = new StackPanel { Children = { new DockPanel { Children = { on, Look.Words("Legend", Look.Title) } } } };
        foreach (var g in Planned().GroupBy(r => Str(r, "group")!).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var approved = g.Count(r => r["approved"]!.GetValue<bool>());
            var count = Look.Muted($"{approved} of {g.Count()} approved");
            count.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(count, Dock.Right);
            body.Children.Add(new DockPanel
            {
                Margin = new Thickness(0, 4, 0, 0), ToolTip = $"{g.Sum(r => r["area_sf"]?.GetValue<double>() ?? 0):N0} sf",
                Children = { count, Look.Swatch(Colour(g.Key), approved == g.Count()), Look.Words(Str(Groups.First(x => Str(x, "value") == g.Key), "label")!, wrap: false) },
            });
        }
        if (Shown().Count(i => Str(i, "room") is not null) - Planned().Count is > 0 and var left)
        {
            var n = Look.Muted(left == 1 ? "1 room" : $"{left} rooms");
            DockPanel.SetDock(n, Dock.Right);
            body.Children.Add(new DockPanel { Margin = new Thickness(0, 4, 0, 0), Children = { n, Look.Words("No group yet", ink: PanelTokens.TextMuted) } });
        }
        return Look.Card(body);
    }

    private void ToOpen()
    {
        if (_open is not null && _at.TryGetValue(_open, out var at))
            _list.To(at);
    }

    /// <summary>A share to two places, more where two would put it on the other side of 0.10, as the math shows it.</summary>
    private static string Share(double x)
    {
        foreach (var places in new[] { 2, 3, 4, 6 })
        {
            var r = Math.Round(x, places);
            if (r <= 0.10 == x <= 0.10)
                return r.ToString("0." + new string('0', places), System.Globalization.CultureInfo.InvariantCulture);
        }
        return x.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
    }
}
