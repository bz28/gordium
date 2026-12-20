using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Met (as you stated) in the pane (docs/decisions/2026-11-30_met_as_stated.md): a requirement a fact the
/// architect states meets is its own verdict, read from the worker's "met_as_stated" only with the statement it quotes,
/// drawn as a ticked box in the marked colour (never the pass green), named apart from what complies wherever results are
/// counted or placed, never the row that makes a check comply, and in the Summary with the statement it rests on.</summary>
public sealed class MetAsStatedTests
{
    private const string Said = "Met (as you stated). You stated: Manual fire alarm system = Yes. Gordium doesn't check this; it rests on your statement.";

    private static ResultRow Row(string id, Verdict v, string? reason = null) =>
        new(id, "NY Building Code · Group R-2's manual fire alarm system (BCNYS 907.2.9.1)", v,
            ResultText.RowWords(new CheckItem(id, id, "law", v, reason, default, Verdicts.Word(v), false)),
            ResultRows.ToneOf(v, Verdicts.Word(v)), null, null, reason, "907.2.9.1", [], []);

    [Fact]
    public void The_word_is_read_only_with_its_statement()
    {
        Assert.Equal("met_as_stated", Verdicts.Word(Verdict.MetAsStated));
        Assert.True(Verdicts.IsKnown("met_as_stated"));
        Assert.Equal(Verdict.MetAsStated, Verdicts.Parse("met_as_stated"));
        Assert.Equal(Verdict.MetAsStated, Verdicts.OfRow("met_as_stated", Said));
        // met with nothing quoted: a person's check, never a silent "met"
        Assert.Equal(Verdict.NeedsReview, Verdicts.OfRow("met_as_stated", null));
        Assert.Equal(Verdict.NeedsReview, Verdicts.OfRow("met_as_stated", "  "));
        // never kinder than what Gordium checked: before complies in caution, after what is unsettled
        Assert.True(Verdicts.Caution(Verdict.MetAsStated) < Verdicts.Caution(Verdict.Complies));
        Assert.True(Verdicts.Caution(Verdict.MetAsStated) > Verdicts.Caution(Verdict.NotChecked));
    }

    [Fact]
    public void Its_look_is_its_own_and_never_green()
    {
        var tone = ResultRows.ToneOf(Verdict.MetAsStated, "met_as_stated");
        Assert.Equal(Tone.Met, tone);
        var status = StatusLook.Of(tone, stale: false);
        Assert.Equal(PanelStatus.MetAsStated, status);
        Assert.Equal("Met (as you stated)", StatusLook.Word(status));
        Assert.Equal(PanelTokens.StatusByHand, StatusLook.Colour(status));       // the architect's own call: blue, never green
        Assert.NotEqual(StatusLook.GlyphOf(PanelStatus.Complies).Outline, StatusLook.GlyphOf(status).Outline);
        Assert.Equal(PanelStatus.Stale, StatusLook.Of(tone, stale: true));
        Assert.Equal(PanelStatus.MetAsStated, PaneWords.ChangeStatus(new RowChange("a", "a", Verdict.NeedsReview, Verdict.MetAsStated, "a"), false));
    }

    [Fact]
    public void It_is_counted_and_placed_apart_from_what_complies()
    {
        Assert.Equal("1 rule needs review · 2 comply · 1 met (as you stated)",
                     ResultViews.Summary(UxAnswers.Each([Verdict.Complies, Verdict.MetAsStated, Verdict.Complies, Verdict.NeedsReview])));
        Assert.Equal("1 rule was met (as you stated)", ResultViews.SummaryPast(UxAnswers.Each([Verdict.MetAsStated])));
        Assert.Equal(ListSection.Complies, ResultList.SectionOf(Verdict.MetAsStated, inByHandTier: false));
        Assert.Equal("Complies", ResultList.SettledTitle([Verdict.Complies]));
        Assert.Equal("Met (as you stated)", ResultList.SettledTitle([Verdict.MetAsStated]));
        Assert.Equal("Complies or not applicable", ResultList.SettledTitle([Verdict.NotApplicable, Verdict.Complies]));
        Assert.Equal("Complies, met (as you stated) or not applicable",
                     ResultList.SettledTitle([Verdict.NotApplicable, Verdict.MetAsStated, Verdict.Complies]));
        // a by-code node holding one: never green
        Assert.Equal(CodeState.MetAsStated, ResultViews.StateOf([Verdict.Complies, Verdict.MetAsStated], anythingUnchecked: false));
        Assert.Equal(PanelStatus.MetAsStated, ResultViewList.StatusOf(CodeState.MetAsStated, stale: false));
        Assert.Equal(CodeState.Review, ResultViews.StateOf([Verdict.MetAsStated, Verdict.NeedsReview], anythingUnchecked: false));
        // the folded group: green only when every row complies
        Assert.Equal(PanelStatus.MetAsStated, ResultViewList.StatusOf(FixKind.Done, [Row("a", Verdict.Complies), Row("b", Verdict.MetAsStated, Said)], false));
        // the count bar: its own segment, never drawn as complies
        Assert.Equal([(PanelStatus.MetAsStated, 1), (PanelStatus.Complies, 1)],
                     ProportionBar.Segments(RuleCounts.Of(UxAnswers.Each([Verdict.Complies, Verdict.MetAsStated])), stale: false).Select(b => (b.Status, b.Count)));
    }

    [Fact]
    public void The_summary_shows_the_statement_it_rests_on()
    {
        var row = Row("bc.907", Verdict.MetAsStated, Said);
        var model = new ResultModel(Verdict.Complies, "h", "c", [],
            [new ResultGroup("egress:complies", "Complies or met (as you stated)", 1, true, Tone.Met, [row], [])], "");
        var html = ComplianceSummary.Html(model, "Four-unit apartment", new DateTime(2026, 11, 30, 9, 0, 0), new DateTime(2026, 11, 30, 9, 5, 0));
        Assert.Contains("data-status=\"metasstated\"", html, StringComparison.Ordinal);
        Assert.Contains("Met (as you stated)", html, StringComparison.Ordinal);
        Assert.Contains("You stated: Manual fire alarm system = Yes.", html, StringComparison.Ordinal);
    }

    [Fact]
    public void The_checkers_count_of_it_is_never_green()
    {
        var chips = ResultRows.Chips("4 need review · 2 comply · 1 met (as you stated)");
        Assert.Equal(Tone.Met, Assert.Single(chips, c => c.Words == "1 met (as you stated)").Tone);
        Assert.Equal(Tone.Complies, Assert.Single(chips, c => c.Words == "2 comply").Tone);
    }
}
