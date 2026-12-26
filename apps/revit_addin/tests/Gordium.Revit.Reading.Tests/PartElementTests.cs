using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>GOD-230: the Building Code check names a window's part "&lt;uid&gt; (window)", an escape opening's
/// "&lt;uid&gt; (escape opening)" and a sleeping room's "&lt;uid&gt; (sleeping room)" (design_checker/egress.py: one part id
/// per kind). None of those is a Revit UniqueId, so on the twelve-unit model "Select all" and "Show in model" said the
/// windows weren't in the model and selecting a window said no result mentions it. A row, a cause card and an ask name
/// the element itself; a corridor's further dead end ("&lt;uid&gt; (dead end 2)" and on) is its corridor; an id that is no element ("&lt;level&gt; (no rooms)") stays as it is.</summary>
public sealed class PartElementTests
{
    private const string Uid = "ccd45226-f844-430b-ba26-e2353358b810-0005b88f";

    public static TheoryData<string> Named => new() { $"{Uid} (window)", $"{Uid} (escape opening)", $"{Uid} (sleeping room)", $"{Uid} (dead end 2)", $"{Uid}:run2", Uid };

    [Theory]
    [MemberData(nameof(Named))]
    public void A_rows_element_is_its_parts_own_revit_element(string partId)
    {
        using var doc = JsonDocument.Parse(new JsonObject { ["part"] = new JsonObject { ["id"] = partId } }.ToJsonString());
        Assert.Equal([Uid], ResultText.Elements(doc.RootElement));
    }

    [Fact]
    public void An_id_that_is_no_element_stays_as_it_is()
    {
        using var doc = JsonDocument.Parse("""{"part": {"id": "lvl-1 (no rooms)"}}""");
        Assert.Equal(["lvl-1 (no rooms)"], ResultText.Elements(doc.RootElement));
    }

    /// <summary>The pane's own pieces, over one answer: the window's two rows (its 1015.8 row and its escape-opening
    /// row) are listed when the window is selected, their cause card shows it, and their asks name it, once.</summary>
    [Fact]
    public void Selecting_a_window_lists_its_rows_and_its_card_and_asks_name_the_window()
    {
        var window = UxAnswers.Item("w", "needs_review", "Window fall prevention");
        window["part"] = new JsonObject { ["id"] = $"{Uid} (window)", ["part"] = "window" };
        var escape = UxAnswers.Item("e", "needs_review", "Escape opening area");
        escape["part"] = new JsonObject { ["id"] = $"{Uid} (escape opening)", ["part"] = "emergency_escape_opening" };
        foreach (var i in new[] { window, escape })
            i["asks"] = new JsonArray(new JsonObject
            {
                ["key"] = "fix:wn01", ["kind"] = "fix_model", ["headline"] = "Draw the window's sill",
                ["elements"] = new JsonArray($"{Uid} (window)", $"{Uid} (escape opening)"),
            });
        var model = UxAnswers.Model(UxAnswers.Parse(new JsonObject
        {
            ["view"] = new JsonObject
            {
                ["items"] = new JsonArray(window, escape), ["summary"] = "s", ["state"] = "needs_review",
                ["groups"] = new JsonArray(UxAnswers.Group("review", ["w", "e"], new JsonObject
                {
                    ["key"] = "fix:wn01", ["kind"] = "fix_model", ["words"] = "Draw the window's sill", ["items"] = new JsonArray("w", "e"),
                    ["elements"] = new JsonArray($"{Uid} (window)", $"{Uid} (escape opening)"),
                })),
            },
            ["report_error"] = null,
        }));
        var rows = model.Groups.SelectMany(g => g.AllRows).ToList();
        Assert.All(rows, r => Assert.Equal([Uid], r.Elements));

        var answer = SelectionMap.Of(model, new DateTime(2026, 12, 25, 10, 0, 0)).Answer([Uid], _ => "Window WN01");
        Assert.Equal(["e", "w"], answer.Rows.Select(r => r.Row.Id).OrderBy(i => i, StringComparer.Ordinal));
        Assert.StartsWith("2 results mention it", answer.Line, StringComparison.Ordinal);

        var card = model.Causes.Single();
        Assert.Equal([Uid], card.Elements);
        var labels = new Dictionary<string, string> { [Uid] = "Window WN01" };
        Assert.Equal([Uid], CauseCards.ShowIds(card, labels));
        Assert.Equal(CardAction.Show, CauseCards.Action(card, labels));

        foreach (var i in new[] { window, escape })
        {
            using var raw = JsonDocument.Parse(i.ToJsonString());
            Assert.Equal([Uid], ResultViews.Asks(raw.RootElement).Single().Elements);
        }
    }
}
