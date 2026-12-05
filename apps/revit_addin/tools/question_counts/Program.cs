using System.Reflection;
using System.Text.Json;
using Gordium.Revit.Reading;
using Gordium.Worker;

// How many distinct questions the pane asks of one check's answer (../evals/question_counts.py runs it on each building):
// the questions card's ("Answer N questions about the project", ProjectQuestions.Of over What to fix's Answer group) and
// the Setup form's optional facts not stated (SetupSteps.MoreFields, given the answer's setup_facts), each fact once
// (a question and a Setup fact on the same mark are one question). For a choice of topics: the questions asked, and the
// questions folded under "N more for topics that are off" (where the code being counted folds any). Usage:
//   question_counts <answer.json> <zone> <use> <preset key or "all"> ...
// Reflection reads what one checkout has and another may not (the folds), so the same file counts main too.

var about = new WorkerAbout("1.3", "gordium.site/1", new string('f', 64), new Dictionary<string, string>());
var answer = JsonDocument.Parse(File.ReadAllText(args[0])).RootElement.GetProperty("result");
var result = (CheckResult)typeof(CheckResult).GetMethod("Parse", BindingFlags.NonPublic | BindingFlags.Static)!
    .Invoke(null, [new WorkerAnswer(answer, about)])!;
var model = new RevitModel
{
    Document = Path.GetFileNameWithoutExtension(args[0]),
    ProjectMarks = new Dictionary<Guid, MarkValue>
    {
        [Marks.Zone.Guid] = new(true, Text: args[1]),
        [Marks.Use.Guid] = new(true, Text: args[2]),
        [Marks.LotSurveyed.Guid] = new(true, Integer: 0),
    },
};
var rows = ResultRows.Build(result, null, [], null);
var settles = rows.SetupFacts;
var catalog = CheckSetCatalog.Of(result.Raw);
foreach (var preset in args[3..])
{
    var choice = CheckSetChoice.All.Pick(preset);
    var views = ResultViews.Build(result, choice);
    // the Setup form as the pane builds it after this check (its setup_facts, and where the code folds any, each fact's topics)
    var build = typeof(SetupScreen).GetMethod("Build")!;
    var p = build.GetParameters();
    var call = new object?[p.Length];
    for (var i = 0; i < p.Length; i++)
        call[i] = p[i].Name switch
        {
            "model" => model,
            "settles" => settles,
            "offTopic" => OffTopic(rows, catalog, choice),
            _ => p[i].HasDefaultValue ? p[i].DefaultValue : null,
        };
    var screen = (SetupScreen)build.Invoke(null, call)!;
    var fields = screen.Fields;
    var setupAsked = SetupSteps.MoreFields(screen).Where(f => !f.IsSet).Select(f => f.Mark.Name).ToHashSet(StringComparer.Ordinal);
    var setupFolded = (typeof(SetupSteps).GetMethod("OffTopicFields")?.Invoke(null, [screen]) as IReadOnlyList<SetupField> ?? [])
                      .Where(f => !f.IsSet).Select(f => f.Mark.Name).ToHashSet(StringComparer.Ordinal);
    // the questions card's questions, each by its Setup field's mark (or its own key where Gordium has no field)
    static IEnumerable<string> Keys(IEnumerable<ProjectQuestion> qs) => qs.Select(q => q.Field?.Mark.Name ?? "ask:" + q.Card.Key);
    var card = views.Fix.Where(g => g.Kind == FixKind.Answer).SelectMany(g => ProjectQuestions.Of(g, fields)).ToList();
    var offGroup = typeof(ResultViewsModel).GetProperty("OffAnswers")?.GetValue(views) as FixGroup;
    // the folded questions as the card shows them (arranged beside the asked ones where the code does so)
    var folded_ = typeof(ProjectQuestions).GetMethod("Folded");
    var cardFolded = offGroup is null ? []
        : folded_ is null ? ProjectQuestions.Of(offGroup, fields).ToList()
        : ((IReadOnlyList<ProjectQuestion>)folded_.Invoke(null, [views.Fix.FirstOrDefault(g => g.Kind == FixKind.Answer), offGroup, fields, null])!).ToList();
    var asked = Keys(card).Concat(setupAsked).ToHashSet(StringComparer.Ordinal);
    var folded = Keys(cardFolded).Concat(setupFolded).Where(k => !asked.Contains(k)).ToHashSet(StringComparer.Ordinal);
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        topics = preset, asked = asked.Count, folded = folded.Count, card = card.Count, card_folded = cardFolded.Count,
        setup = setupAsked.Count, setup_folded = setupFolded.Count,
        asked_list = asked.Order(StringComparer.Ordinal), folded_list = folded.Order(StringComparer.Ordinal),
    }));
}

// the facts folded under the topics off, where the code being counted folds any (SetupSettles.OffTopic), else none
static object? OffTopic(ResultModel rows, CheckSetCatalog? catalog, CheckSetChoice choice)
{
    var sets = typeof(ResultModel).GetProperty("SetupFactSets")?.GetValue(rows);
    var off = typeof(SetupSettles).GetMethod("OffTopic");
    return sets is null || off is null ? null : off.Invoke(null, [sets, catalog, choice]);
}
