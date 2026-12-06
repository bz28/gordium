using System.Text;
using System.Text.Json.Nodes;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The questions inside each topic (Ben's decision of 2026-12-06): what a topic's results wait on (a question
/// about the project, a mark, a survey) asked inside it, at most 3 shown, ranked by the topic's rules each settles, the rest
/// under "N more questions", never dropped; their rules stay in review, counted. Pinned on the four-unit apartment's real
/// answer, each topic's asks worked out here from the answer's JSON (each item's asks and check set), independently of the
/// pane's code.</summary>
public sealed class TopicAsksTests
{
    private static readonly string Apartment = Path.Combine(UxAnswers.Here, "answers", "four_unit_apartment_check_answer.json");

    private static IReadOnlyList<SetupField> Fields() =>
        SetupScreen.Build(new RevitModel { Document = "apartment.rvt", Marked = [], ProjectMarks = new Dictionary<Guid, MarkValue>() }, [], null).Fields;

    private static (JsonObject Node, ResultViewsModel Views) Load(string preset)
    {
        var node = JsonNode.Parse(File.ReadAllText(Apartment, Encoding.UTF8))!["result"]!.AsObject();
        return (node, ResultViews.Build(UxAnswers.Parse(node), CheckSetChoice.All.Pick(preset)));
    }

    [Fact]
    public void Each_topic_shows_at_most_three_asks_ranked_by_rules_and_folds_the_rest()
    {
        var (node, views) = Load(CheckSetCatalog.All);
        var items = node["view"]!["items"]!.AsArray().Select(i => i!.AsObject()).ToList();
        var any = false;
        foreach (var box in TopicView.Of(views, Fields())!.On)
        {
            var asks = TopicAsks.Of(views, box, Fields(), null);
            Assert.True(asks.First.Count <= TopicAsks.Shown);
            // ranked: never a folded ask settling more of the topic's rules than one shown
            if (asks.More.Count > 0)
                Assert.True(asks.First.Min(a => a.Rules) >= asks.More.Max(a => a.Rules));
            Assert.Equal(asks.First.Select(a => a.Rules).OrderByDescending(r => r), asks.First.Select(a => a.Rules));
            // nothing dropped: the topic's results in review that wait on a question, a mark or a survey are each under
            // an ask shown or folded (the answer's own asks, read here from the JSON)
            var inReview = items.Where(i => (string?)i["check_set"] == box.Set!.Key && (string)i["status"]! == "needs_review"
                                            && i["asks"] is JsonArray a && a.Any(x => (string?)x!["kind"] is "mark" or "survey")).Select(i => (string)i["id"]!).ToHashSet();
            var covered = asks.First.Concat(asks.More).SelectMany(a => a.Card.Rows).Select(r => r.Id).ToHashSet();
            Assert.Empty(inReview.Except(covered));
            any |= asks.First.Count > 0;
        }
        Assert.True(any);
    }

    [Fact]
    public void An_open_topic_lists_its_asks_before_its_results_and_never_twice_the_same_key()
    {
        var (_, views) = Load("design_development");
        var topics = TopicView.Of(views, Fields())!;
        var box = topics.On.First(b => TopicAsks.Of(views, b, Fields(), null).More.Count > 0);
        var asks = TopicAsks.Of(views, box, Fields(), null);
        var entries = ResultViewList.Layout(views, [], ResultsViewKind.Topics, new HashSet<string> { box.Key }, null, null, false, Fields());
        var at = entries.ToList().FindIndex(e => e is TopicEntry t && t.Key == box.Key);
        Assert.IsType<TopicAskEntry>(entries[at + 1]);
        Assert.StartsWith($"{asks.First.Count} answers settle ", ((TopicAskEntry)entries[at + 1]).Asks.Words, StringComparison.Ordinal);
        var shown = entries.Skip(at + 2).TakeWhile(e => e is QuestionEntry or FixCardEntry).ToList();
        Assert.Equal(TopicAsks.Shown, shown.Count);
        var more = Assert.Single(entries.OfType<MoreQuestionsEntry>(), m => m.Key == ResultViewList.TopicAskMoreKey(box));
        Assert.Equal(asks.More.Count, more.Hidden);
        // the rest folded, never dropped: opening it lists every ask
        var opened = ResultViewList.Layout(views, [], ResultsViewKind.Topics, new HashSet<string> { box.Key, more.Key }, null, null, false, Fields());
        var all = opened.Where(e => e is QuestionEntry q && q.Key.StartsWith(ResultViewList.TopicAskKey(box), StringComparison.Ordinal)
                                    || e is FixCardEntry c && c.Key.StartsWith(ResultViewList.TopicAskKey(box), StringComparison.Ordinal)).ToList();
        Assert.Equal(asks.First.Count + asks.More.Count, all.Count);
        // keys are the topic's own: one question in two topics opens apart
        var keys = opened.Select(e => e.GetType().GetProperty("Key")?.GetValue(e) as string).OfType<string>().ToList();
        Assert.Equal(keys.Count, keys.Distinct().Count());
    }
}
