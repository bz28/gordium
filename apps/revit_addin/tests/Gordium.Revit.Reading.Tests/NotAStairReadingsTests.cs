using System.Text;
using System.Text.Json;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>"Is this a stair?" on each stair result's page (ST-16, Ben's rule of 2026-12-17): the elements only their names (or
/// OmniClass) say are no stair, read by the check itself (InteriorReadResult.NotAStairSuggested), listed "not a stair"
/// pre-ticked; confirming writes Gordium: Not a stair Yes on exactly the ones shown and ticked, never a
/// No, never one the list didn't show.</summary>
public sealed class NotAStairReadingsTests
{
    private static readonly WorkerAbout About = new("1.3", "gordium.site/1", new string('f', 64), new Dictionary<string, string>());

    private static readonly NotAStairSuggestion Drain = new("d1", "OST_GenericModel", "6\" Wide", "Trench_Drain_3936", "named a drain");
    private static readonly NotAStairSuggestion Hood = new("h1", "OST_GenericModel", "Canopy_Range_Hood_2309", "Canopy_Range_Hood_2309", "named a hood");
    private static readonly NotAStairSuggestion Cased = new("c1", "OST_GenericModel", "Cased", null, "classed a door (OmniClass 23.30.10.00)");

    [Fact]
    public void Confirming_writes_not_a_stair_yes_on_each_shown_and_ticked_never_a_no()
    {
        IReadOnlyList<NotAStairSuggestion> shown = [Drain, Hood, Cased, Drain];
        var all = NotAStairReadings.Writes(shown, []);
        Assert.Equal(["d1", "h1", "c1"], all.Select(w => w.Element));           // each once
        Assert.All(all, w =>
        {
            Assert.Equal(Marks.NotAStair, w.Mark);
            Assert.False(w.OnType);                                             // the instance's own mark
            Assert.Equal(true, Marks.YesNo(w.Value));                           // Yes, never No
        });
        // unticked: left blank (still a blocker), and an id the list never showed is never written
        Assert.Equal(["c1"], NotAStairReadings.Writes(shown, ["d1", "h1", "not-shown"]).Select(w => w.Element));
        Assert.Empty(NotAStairReadings.Writes(shown, ["d1", "h1", "c1"]));
        Assert.Empty(NotAStairReadings.Writes([], []));
    }

    [Fact]
    public void Each_line_says_the_element_and_what_its_name_suggests()
    {
        Assert.Equal("6\" Wide (family Trench_Drain_3936): named a drain", NotAStairReadings.Line(Drain));
        Assert.Equal("Canopy_Range_Hood_2309: named a hood", NotAStairReadings.Line(Hood));
        Assert.Equal("Cased: classed a door (OmniClass 23.30.10.00)", NotAStairReadings.Line(Cased));
        // review round 1: the many alike told apart and found by Revit's id (from the UniqueId's last 8 hex digits)
        var drain = Drain with { Id = "462e4f8b-65b0-401f-9d57-049536f7f2dc-0005b7cc" };
        Assert.Equal("6\" Wide (family Trench_Drain_3936): named a drain; Revit id 374732", NotAStairReadings.Line(drain));
        Assert.Equal(374732L, NotAStairReadings.RevitId(drain.Id));
        Assert.Null(NotAStairReadings.RevitId("gm-drain"));
        Assert.Null(NotAStairReadings.RevitId("462e4f8b-65b0-401f-9d57-049536f7f2dc-0005b7cZ"));
        Assert.Null(NotAStairReadings.RevitId("zzzzzzzz-65b0-401f-9d57-049536f7f2dc-0005b7cc"));   // 45 long, no GUID (round 2)
        Assert.Null(NotAStairReadings.RevitId("462e4f8b-65b0-401f-9d57-049536f7f2dc_0005b7cc"));
        Assert.Equal("Is this a stair?…", NotAStairReadings.ButtonWords(1));
        Assert.Equal("Is this a stair? (3 elements)…", NotAStairReadings.ButtonWords(3));
        // the words the blocker lines send the architect to are the button's (review round 3)
        Assert.Contains("Is this a stair?", StairReader.SuggestionAsk, StringComparison.Ordinal);
        Assert.Contains("Is this a stair?", StairReader.SuggestionAskMany, StringComparison.Ordinal);
        Assert.StartsWith("Is this a stair?", NotAStairReadings.ButtonWords(14), StringComparison.Ordinal);
        Assert.Equal("Confirm 2 are not stairs", NotAStairReadings.ConfirmWords(2));
    }

    [Fact]
    public void What_the_pane_says_after_a_confirm_is_plain_and_says_nothing_was_checked_when_a_write_is_refused()
    {
        Assert.Equal("Confirmed 1 element is not a stair (Ctrl+Z undoes it).", NotAStairReadings.Done(1));
        Assert.Equal("Confirmed 3 elements are not stairs (Ctrl+Z undoes it).", NotAStairReadings.Done(3));
        Assert.Equal("Confirmed 3 elements are not stairs (Ctrl+Z undoes it); these weren't written: GenericModel 6\" Wide " +
                     UseReadings.NoParameter + ". Nothing was checked. \"Gordium: Not a stair\" isn't on those elements in this project: " +
                     "click Mark for egress, then confirm again.",
                     NotAStairReadings.NotWritten(["GenericModel 6\" Wide " + UseReadings.NoParameter], 3, "Committed"));
        Assert.Equal("Nothing was confirmed not a stair, so nothing was checked: Revit didn't take the change (RolledBack).",
                     NotAStairReadings.NotWritten([], 0, "RolledBack"));
    }

    [Theory]
    [InlineData("drawing:stairs_found", null, true)]                                         // the stairs found only
    [InlineData("field:stairs", "stairs", true)]                                              // the tick asked
    [InlineData("drawing:the stairs aren't in the interior drawing (no `stairs` list)", null, true)]
    [InlineData("field:doors[].exit", "doors[].exit", false)]
    [InlineData("drawing:the rooms aren't in the interior drawing", null, false)]
    [InlineData("model:stair:riser_height:x", null, false)]
    public void Offered_only_on_the_stairs_card_and_only_with_something_to_ask(string key, string? field, bool offered)
    {
        Assert.Equal(offered, NotAStairReadings.Offered(key, field, [Drain]));
        Assert.False(NotAStairReadings.Offered(key, field, []));                // nothing to ask: no button
    }

    [Fact]
    public void The_check_carries_its_own_read_suggestions_to_a_stairs_card_that_offers_them()
    {
        // the four-unit apartment's real answer (its stairs not read: the tick and the stairs card asked); the check's own
        // read holding a drain
        var file = Path.Combine(Env.Repo, "apps", "revit_addin", "tests", "Gordium.Revit.Reading.Tests", "answers", "four_unit_apartment_check_answer.json");
        var doc = JsonDocument.Parse(File.ReadAllText(file, Encoding.UTF8));
        var result = CheckResult.Parse(new WorkerAnswer(doc.RootElement.GetProperty("result").Clone(), About));
        var inside = new InteriorReadResult(new System.Text.Json.Nodes.JsonObject(), [], [], [], new System.Text.Json.Nodes.JsonObject())
        {
            NotAStairSuggested = [Drain],
        };
        var model = ResultRows.Build(result, "New Construction", [], inside);
        Assert.Equal([Drain], model.NotAStairReadings);
        var cards = model.Views!.Fix.SelectMany(g => g.Cards).Where(c => NotAStairReadings.Offered(c.Key, c.Field, model.NotAStairReadings)).ToList();
        // the tick's card (field stairs) and the stairs not sent: each offers it; no stair measure's own card does
        Assert.Contains(cards, c => c.Field == "stairs");
        Assert.Contains(cards, c => c.Key == "drawing:the stairs weren't sent from the model");
        Assert.All(cards, c => Assert.Contains("stairs", c.Key, StringComparison.Ordinal));
        Assert.DoesNotContain(cards, c => c.Key.StartsWith("model:", StringComparison.Ordinal));
        // the calm pane's way (review round 2): a result waiting on the stairs card asks it on its page; one that doesn't, not
        var views = model.Views!;
        var all = model.Groups.SelectMany(g => g.AllRows).ToList();
        var stair = all.Where(r => NotAStairReadings.AskedOn(views, r.Id, model.NotAStairReadings) > 0).ToList();
        Assert.NotEmpty(stair);
        Assert.All(stair, r => Assert.Contains(ResultViews.CardsOf(views, r.Id), c => cards.Contains(c)));
        Assert.Equal(1, NotAStairReadings.AskedOn(views, stair[0].Id, model.NotAStairReadings));
        Assert.Contains(all, r => NotAStairReadings.AskedOn(views, r.Id, model.NotAStairReadings) == 0);
        Assert.Equal(0, NotAStairReadings.AskedOn(views, stair[0].Id, []));
        // without the read (a model made without one): nothing offered
        Assert.Empty(ResultRows.Build(result, "New Construction", [], null).NotAStairReadings);
    }
}
