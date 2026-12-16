using System.Reflection;
using System.Text.Json;
using Gordium.Revit.Reading;
using Gordium.Worker;

// The architect's first run on each test apartment, measured with the pane's own Revit-free code (the architect-experience
// redesign of 2026-12-06: every PR reports these before and after). Usage, from apps/revit_addin:
//
//   dotnet run -c Release --project tools/flow_metrics                       (this checkout's pane code)
//   dotnet run -c Release --project tools/flow_metrics -p:GordiumSrc=<other checkout>/apps/revit_addin/src   (before)
//
// The answers are the checker's own (python apps/revit_addin/tools/evals/make_apartment_answer.py, and again with
// twelve_unit); the Setup form is the unmarked four-unit model's records (tools/pane_renders/fixtures/setup_apartment.json,
// the same file the pane renders draw) with the place's options, for both buildings (the twelve-unit has no Setup fixture
// of its own: its form asks the same steps, an apartment in R-3a). What is counted, step by step, is printed, so each
// number can be checked by hand:
//
// - Clicks to the first fail on screen: each Setup step still to set (a list to choose from: 2, open and pick; Yes/No or
//   two buttons: 1; the street edge: 3, Pick on plan, the edge, Use this edge; marks in the model: 3, Select, the value in
//   Properties, Apply; a suggestion's Accept: 1), Save and check (1), the first card's Show results (1), then the openers
//   clicked in the default results view until a fail is listed (0 when one is listed as the results open): a row that
//   fails, or, where the code lists one line per rule, a rule's line that fails (its failing places folded under it).
// - Distinct questions: the questions card's and Setup's optional facts not stated, each fact once (question_counts' rule).
// - Questions at once: where the topics ask their questions (TopicAsks), the most questions about the project inside one
//   open topic before its "N more questions" (a mark or a survey asked there is not a question, and is not counted; two
//   topics left open show both topics' at once, and What to fix's card still shows up to ProjectQuestions.ShownAtFirst);
//   in a checkout without them, the questions card's own (not those folded).
// - Lines listed: the result lines the default view lists as the results open (nothing clicked): a row each, or, where
//   the code lists one line per rule (PR 6), one line for a rule's places. Measured on a parent branch without rule lines
//   it is its rows, so a comparison across the two sets rows before against lines after, as intended.
// Reflection reads what one checkout has and another may not, so the same file measures the parent branch too.

var about = new WorkerAbout("1.3", "gordium.site/1", new string('f', 64), new Dictionary<string, string>());
var here = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));     // apps/revit_addin
var answers = Path.Combine(here, "tests/Gordium.Revit.Reading.Tests/answers");
var fixtures = Path.Combine(here, "tools/pane_renders/fixtures");
var options = Options(Path.Combine(fixtures, "setup_options.json"));
var table = new List<string>
{
    "| Building | Clicks to the results | Clicks to first fail | Setup steps (clicks) | Distinct questions | Questions at once | Lines listed (rows, or one per rule) |",
    "|---|---|---|---|---|---|---|",
};
// the recorded requests (no building fact stated), and the same buildings with the five facts the Setup form now requires
// before a check (make_five_facts_answers.py; measured where made)
foreach (var (name, file) in new[] { ("four-unit", "four_unit_apartment_check_answer.json"), ("twelve-unit", "twelve_unit_apartment_check_answer.json"),
                                     ("four-unit, 5 facts stated", "four_unit_apartment_five_facts_check_answer.json"),
                                     ("twelve-unit, 5 facts stated", "twelve_unit_apartment_five_facts_check_answer.json") })
{
    var path = Path.Combine(answers, file);
    if (!File.Exists(path) && name.Contains("5 facts", StringComparison.Ordinal))
    {
        Console.WriteLine($"{name}: no answer (make it: python apps/revit_addin/tools/evals/make_five_facts_answers.py)");
        continue;
    }
    if (!File.Exists(path))
    {
        Console.WriteLine($"{name}: no answer at {path} (make it: python apps/revit_addin/tools/evals/make_apartment_answer.py{(name == "twelve-unit" ? " twelve_unit" : "")})");
        continue;
    }
    var m = Measure(name, path);
    table.Add($"| {name} | {m.ToResults} | {(m.Clicks == -1 ? "no rule fails" : m.Clicks == -2 ? "deeper than two openers" : m.Clicks)} | {m.SetupSteps} ({m.SetupClicks}) | {m.Distinct} | {m.AtOnce} | {m.Rows} |");
}
Console.WriteLine();
foreach (var row in table)
    Console.WriteLine(row);
return 0;

(int ToResults, int Clicks, int SetupSteps, int SetupClicks, int Distinct, int AtOnce, int Rows) Measure(string name, string file)
{
    Console.WriteLine($"== {name}");
    var answer = JsonDocument.Parse(File.ReadAllText(file)).RootElement.GetProperty("result");
    var result = (CheckResult)typeof(CheckResult).GetMethod("Parse", BindingFlags.NonPublic | BindingFlags.Static)!
        .Invoke(null, [new WorkerAnswer(answer, about)])!;

    // ---- Setup: the steps as the form shows them once the district and the use are chosen (the steps the use adds,
    // the Building Code's two facts, counted too)
    var (model, sides) = Fixture(Path.Combine(fixtures, "setup_apartment.json"));
    var draft = new SetupDraft();
    draft.Choose(Marks.Zone, "R-3a");
    draft.Choose(Marks.Use, "multiple_family");
    if (name.Contains("5 facts", StringComparison.Ordinal))
    {
        // the facts the answer was made with (make_five_facts_answers.py): stated, so never counted as questions
        draft.Choose(Marks.OccupancyGroups, "R-2");
        draft.Choose(Marks.StoriesAboveGradePlane, name.StartsWith("four", StringComparison.Ordinal) ? "2" : "3");
        draft.Choose(Marks.SprinklerSystem, "None");
        draft.Choose(Marks.ProjectWork, "New building");
    }
    var screen = SetupScreen.Build(model, sides, options, draft);
    // the clicks are counted on the form as the architect meets it (only the district and use chosen so far)
    var asMet = new SetupDraft();
    asMet.Choose(Marks.Zone, "R-3a");
    asMet.Choose(Marks.Use, "multiple_family");
    var met = SetupScreen.Build(model, sides, options, asMet);
    var setupClicks = 0;
    var steps = 0;
    // the five facts' suggestions (where the code makes them): one Accept for all, or one each
    var suggestions = (typeof(SetupScreen).GetProperty("Suggestions")?.GetValue(met) as System.Collections.IEnumerable)?.Cast<object>().ToList() ?? [];
    var suggested = suggestions.Select(x => (MarkDefinition)x.GetType().GetProperty("Mark")!.GetValue(x)!).ToHashSet();
    if (suggestions.Count > 0)
    {
        setupClicks += 1;
        Console.WriteLine($"   setup: Accept {suggestions.Count} suggestion(s) 1");
    }
    int FieldClicks(SetupField f) => suggested.Contains(f.Mark) ? 0
        : f.Kind switch { FieldKind.Choice => 2, FieldKind.YesNo => 1, FieldKind.StreetPick => 3, _ => 2 } is var c
          && SetupSteps.Choices(f).Count == 2 && f.Kind != FieldKind.Choice ? 1 : c;
    foreach (var step in met.Steps)
    {
        // a step with two answers (the sprinklers and new or existing: one step, two fields)
        if (typeof(SetupTask).GetProperty("Second")?.GetValue(step) is SetupField second)
        {
            var both = FieldClicks(step.Field!) + FieldClicks(second);
            steps++;
            setupClicks += both;
            Console.WriteLine($"   setup: {step.Title} (two answers) {both}");
            continue;
        }
        if (step.Field is { } sf && suggested.Contains(sf.Mark))
        {
            steps++;
            Console.WriteLine($"   setup: {step.Title} (suggested, accepted above) 0");
            continue;
        }
        var c = step.Line is not null ? 3
            : step.Field!.Kind switch
            {
                FieldKind.Choice => 2,
                FieldKind.YesNo => 1,
                FieldKind.StreetPick => 3,
                FieldKind.Number or FieldKind.Feet or FieldKind.Text => 2,
                _ => 2,
            };
        // two buttons (the property line's Survey / Tax map): one click
        if (step.Field is { } f && SetupSteps.Choices(f).Count == 2 && f.Kind != FieldKind.Choice)
            c = 1;
        steps++;
        setupClicks += c;
        Console.WriteLine($"   setup: {step.Title} ({(step.Line is not null ? "marks" : step.Field!.Kind.ToString())}) {c}");
    }
    setupClicks += 1;
    Console.WriteLine("   setup: Save and check 1");

    // ---- the first card: Show results, the phase it starts on kept
    var catalog = CheckSetCatalog.Of(result.Raw);
    var choice = catalog is null ? CheckSetChoice.All : CheckFirst.FirstChoice(catalog);
    var cardClicks = catalog is null ? 0 : 1;
    // the phase picked on the topics card while the check runs (where the code shows one: SetupScreen.Preview), or Show
    // results on the first card after it
    var during = typeof(SetupScreen).GetProperty("Preview") is not null;
    Console.WriteLine($"   first card: {(cardClicks == 0 ? "none" : during ? "the phase, picked while it checks (no idle wait) 1" : "Show results, after the check 1")}");

    // ---- the results as they open
    var views = ResultViews.Build(result, choice);
    var rows = ResultRows.Build(result, null, [], null) with { Views = views };
    var placed = ResultList.Place(rows);
    var view = ResultViewList.Shown(catalog is null ? ResultsViewKind.Chapters : ResultsViewKind.Topics, views.Sets is not null);
    var open = ResultViewList.OpenAtFirst(views).ToHashSet(StringComparer.Ordinal);
    // the filter the pane opens on (#481: Fail when anything fails), where the code has one (found by name, so an older
    // checkout still builds)
    var tree = Type.GetType("Gordium.Revit.Reading.PaneTree, Gordium.Revit.Reading");
    if (tree?.GetMethod("OpensOn", [typeof(ResultViewsModel)]) is { } opensOn && tree.GetMethod("Choose") is { } choose)
        choose.Invoke(null, [open, opensOn.Invoke(null, [views])]);
    var questions = views.Fix.Where(g => g.Kind == FixKind.Answer).SelectMany(g => ProjectQuestions.Of(g, screen.Fields)).ToList();
    // the list the pane draws: the calm pane's (its filter buttons, the one tree on the filter it opens on: review round
    // 1 of #483, the plain layout reads no filter) where the code has one and the answer sends check sets, else the view's
    var calmLayout = Type.GetType("Gordium.Revit.Reading.CalmPane, Gordium.Revit.Reading")?.GetMethod("Layout");
    Func<IReadOnlySet<string>, IReadOnlyList<ListEntry>> lay = o =>
        calmLayout is not null && view == ResultsViewKind.Topics && views.Sets is not null
        && calmLayout.Invoke(null, [views, placed, o, null, null, false, screen.Fields, draft,
                                    .. Enumerable.Repeat<object?>(null, calmLayout.GetParameters().Length - 8)]) is IReadOnlyList<ListEntry> calm
            ? calm : ResultViewList.Layout(views, placed, view, o, null, null, false, screen.Fields, draft);
    var layout = lay(open);
    // the result lines listed: a row each, or one line per rule where the code draws one
    var listed = layout.Where(e => e is ListRowEntry || e.GetType().Name == "RuleLineEntry").ToList();
    // a fail on screen: a failing row, or a rule's one line that fails (where the code lists one line per rule)
    static bool Fails(IEnumerable<ListEntry> l) => l.Any(e => e is ListRowEntry r && r.Row.Row.Verdict == Verdict.DoesNotComply
                                                              || e.GetType().Name == "RuleLineEntry" && Equals(e.GetType().GetProperty("Verdict")!.GetValue(e), Verdict.DoesNotComply));
    // the openers clicked until a failing row is listed: none, one, or two (a topic, then its fold); deeper is said so,
    // never as "no rule fails" (review round 1)
    var toFail = Fails(layout) ? 0 : -1;
    if (toFail == 0)
        Console.WriteLine($"   results ({view}): a fail is listed as they open 0");
    else
    {
        // breadth first: every single opener before any pair
        var firsts = Openers(layout).Where(k => !open.Contains(k)).ToList();
        foreach (var key in firsts)
            if (Fails(lay(new HashSet<string>(open, StringComparer.Ordinal) { key })))
            {
                toFail = 1;
                Console.WriteLine($"   results ({view}): open {key} 1");
                break;
            }
        if (toFail < 0)
            foreach (var key in firsts)
            {
                var one = new HashSet<string>(open, StringComparer.Ordinal) { key };
                var l1 = lay(one);
                if (Openers(l1).Where(k => !one.Contains(k)).FirstOrDefault(inner =>
                        Fails(lay(new HashSet<string>(one, StringComparer.Ordinal) { inner }))) is { } found)
                {
                    toFail = 2;
                    Console.WriteLine($"   results ({view}): open {key}, then {found} 2");
                    break;
                }
            }
    }
    var anyFail = result.Items.Any(i => i.Status == Verdict.DoesNotComply);
    if (anyFail && toFail < 0)
        Console.WriteLine($"   results ({view}): a fail exists but isn't reached within two openers");
    // -1: no rule fails; -2: a fail deeper than two openers
    var clicks = !anyFail ? -1 : toFail < 0 ? -2 : setupClicks + cardClicks + toFail;

    // ---- the questions, each fact once (question_counts' rule)
    var setupAsked = SetupSteps.MoreFields(screen).Where(f => !f.IsSet).Select(f => f.Mark.Name);
    var folded = views.OffAnswers is { } off ? ProjectQuestions.Folded(views.Fix.FirstOrDefault(g => g.Kind == FixKind.Answer), off, screen.Fields).ToList() : [];
    static IEnumerable<string> Keys(IEnumerable<ProjectQuestion> qs) => qs.Select(q => q.Field?.Mark.Name ?? "ask:" + q.Card.Key);
    var distinct = Keys(questions).Concat(Keys(folded)).Concat(setupAsked).ToHashSet(StringComparer.Ordinal).Count;
    // the questions inside each topic, where the code asks them there (TopicAsks): the most in front of the architect at
    // once is the most questions one open topic shows before its "N more questions" (its marks and surveys aren't questions)
    var topicAsks = Type.GetType("Gordium.Revit.Reading.TopicAsks, Gordium.Revit.Reading");
    var atOnce = questions.Count;
    if (topicAsks is not null && TopicView.Of(views, screen.Fields, draft) is { } tv)
    {
        var of = topicAsks.GetMethod("Of")!;
        var shownPerTopic = tv.Topics.Where(b => b.On).Select(b => of.Invoke(null, [views, b, screen.Fields, draft])!)
                                 .Select(l => ((System.Collections.IEnumerable)l.GetType().GetProperty("First")!.GetValue(l)!).Cast<object>()
                                                  .Count(a => a.GetType().GetProperty("Question")!.GetValue(a) is not null)).ToList();
        atOnce = shownPerTopic.Count == 0 ? 0 : shownPerTopic.Max();
        Console.WriteLine($"   questions inside topics: at most {atOnce} at once in one topic ({string.Join(", ", shownPerTopic)})");
    }
    Console.WriteLine($"   questions: card {questions.Count}, folded {folded.Count}, distinct with Setup's optional facts {distinct}");
    Console.WriteLine($"   lines listed as the results open: {listed.Count} (of {result.Items.Count} results)");
    // the line under the verdict and the filter buttons, as the pane says them (plan A4 counts jobs: the verdict's
    // jobs overload where the code has one, found by its parameters, so an older checkout still builds)
    var verdictOf = typeof(CalmPane).GetMethods().Where(x => x.Name == "Verdict").OrderByDescending(x => x.GetParameters().Length).First();
    var at = new DateTime(2026, 12, 15, 9, 30, 0);
    var said = verdictOf.Invoke(null, verdictOf.GetParameters().Length == 4 ? [rows, at, null, true] : [rows, at, null])!;
    Console.WriteLine($"   verdict line: {said.GetType().GetProperty("Line")!.GetValue(said)}");
    if (layout.FirstOrDefault(e => e.GetType().Name == "FilterBarEntry") is { } bar)
        Console.WriteLine($"   filter buttons: {ResultViewList.Spoken(bar)}");
    return (setupClicks + cardClicks, clicks, steps, setupClicks, distinct, atOnce, listed.Count);
}

// every opener the layout lists, by its key (a topic, a group of work, a chapter)
static IEnumerable<string> Openers(IReadOnlyList<ListEntry> layout)
{
    foreach (var e in layout)
    {
        var key = e.GetType().GetProperty("Key")?.GetValue(e) as string;
        if (key is not null && e.GetType().GetProperty("Open") is not null)
            yield return key;
    }
}

static PlaceOptions Options(string file)
{
    var j = JsonDocument.Parse(File.ReadAllText(file)).RootElement;
    var uses = j.GetProperty("uses").EnumerateObject().Select(p => (p.Name, p.Value.GetString()!)).ToList();
    var district = j.GetProperty("district_uses").EnumerateObject().ToDictionary(d => d.Name, d => (IReadOnlyList<UseChoice>)d.Value.EnumerateArray()
        .Select(u => new UseChoice(u.GetProperty("id").GetString()!, u.GetProperty("name").GetString()!,
                                   u.GetProperty("permitted").ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null },
                                   u.GetProperty("note").ValueKind == JsonValueKind.String ? u.GetProperty("note").GetString() : null)).ToList());
    return new PlaceOptions(j.GetProperty("zones").EnumerateArray().Select(z => z.GetString()!).ToList(), uses, district)
    {
        BuildingCodeUses = j.TryGetProperty("building_code_uses", out var bc) ? bc.EnumerateArray().Select(u => u.GetString()!).ToList() : [],
    };
}

// the unmarked model's records, as the pane renders read them (tools/pane_renders/Program.cs, Fixture)
static (RevitModel, List<OpeningSides>) Fixture(string file)
{
    static MarkValue? Yes(JsonElement m, string key) =>
        m.TryGetProperty(key, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? new MarkValue(true, v.GetBoolean() ? 1 : 0) : null;
    static MarkValue? Word(JsonElement m, string key, Func<string, string>? map = null) =>
        m.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? new MarkValue(true, Text: map is null ? v.GetString() : map(v.GetString()!)) : null;
    var j = JsonDocument.Parse(File.ReadAllText(file)).RootElement;
    var marked = new List<MarkedElement>();
    foreach (var e in j.GetProperty("elements").EnumerateArray())
    {
        var m = e.GetProperty("marks");
        var inst = new Dictionary<Guid, MarkValue>();
        void Put(MarkDefinition d, MarkValue? v)
        {
            if (v is not null)
                inst[d.Guid] = v;
        }
        var cat = e.GetProperty("cat").GetString()!;
        if (cat == "OST_Rooms")
        {
            Put(Marks.SleepingRoom, Yes(m, "sleeping"));
            Put(Marks.Use, Word(m, "use"));
            Put(Marks.CanBeLocked, Yes(m, "lockable"));
            Put(Marks.PassThrough, Yes(m, "pass_through"));
        }
        else
            Put(Marks.Exit, Word(m, "exit", k => ExitKinds.Table.WordFor(k)));
        string? S(string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        double? D(string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
        marked.Add(new MarkedElement
        {
            UniqueId = e.GetProperty("id").GetString()!, BuiltInCategory = cat, Name = S("name"), Number = S("number"), Family = S("family"),
            TypeUniqueId = S("type"), TypeWidth = D("w"), TypeHeight = D("h"), Placement = cat == "OST_Rooms" ? RoomPlacement.Placed : null,
            Instance = inst,
        });
    }
    var sides = j.GetProperty("sides").EnumerateArray().Select(s => new OpeningSides(s.GetProperty("id").GetString()!,
        s.GetProperty("from").ValueKind == JsonValueKind.String ? s.GetProperty("from").GetString() : null,
        s.GetProperty("to").ValueKind == JsonValueKind.String ? s.GetProperty("to").GetString() : null, "L1", "Level 1", 0)).ToList();
    return (new RevitModel { Document = file, Marked = marked, ProjectMarks = new Dictionary<Guid, MarkValue>() }, sides);
}
