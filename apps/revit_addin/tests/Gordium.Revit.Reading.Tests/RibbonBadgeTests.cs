using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Answers made for the badge, selection and summary tests (changes 13 to 15 of the UI design pass).</summary>
internal static class UxAnswers
{
    private static readonly WorkerAbout About = new("1.3", "gordium.site/1", new string('f', 64), new Dictionary<string, string>());

    internal static readonly string Here = Path.Combine(Env.Repo, "apps", "revit_addin", "tests", "Gordium.Revit.Reading.Tests");

    /// <summary>The Children's Odyssey's committed answer (190 rows, 183 need review, 7 comply).</summary>
    internal static CheckResult Odyssey() => Parse(JsonNode.Parse(File.ReadAllText(Path.Combine(Here, "answers", "children_odyssey_check_answer.json"),
                                                                                       Encoding.UTF8))!["result"]!.AsObject());

    internal static CheckResult Parse(JsonObject result) =>
        CheckResult.Parse(new WorkerAnswer(JsonDocument.Parse(result.ToJsonString()).RootElement, About));

    internal static ResultModel Model(CheckResult r) => ResultRows.Build(r, null, [], null);

    /// <summary>Verdicts each of a rule of its own ("#0", "#1"...): a count by rule (RuleCounts) of results with no rule
    /// in common.</summary>
    internal static IReadOnlyList<(Verdict Verdict, string Rule)> Each(params Verdict[] verdicts) =>
        [.. verdicts.Select((v, i) => (v, "#" + i))];

    internal static JsonObject Item(string id, string status, string? name = null, string? reason = "r", string[]? objects = null,
                                    string? proposed = null, string? required = null, string? sign = null, string? quote = null,
                                    string? where = null) => new()
    {
        ["id"] = id, ["name"] = name ?? id, ["group"] = "law", ["status"] = status, ["reason"] = reason,
        ["objects"] = new JsonArray((objects ?? []).Select(o => (JsonNode)o).ToArray()),
        ["proposed"] = proposed, ["required"] = required, ["sign"] = sign,
        ["detail"] = quote is null ? null : new JsonObject
        {
            ["quotes"] = new JsonArray(new JsonObject { ["text"] = quote, ["where"] = where }),
        },
    };

    internal static JsonObject Group(string key, string[] items, params JsonObject[] cards) => new()
    {
        ["key"] = key, ["title"] = key, ["items"] = new JsonArray(items.Select(i => (JsonNode)i).ToArray()),
        ["causes"] = new JsonArray(cards.Select(c => (JsonNode)c).ToArray()),
    };

    /// <summary>An answer of <paramref name="items"/> in one group per status (the worker's zoning keys), its state
    /// <paramref name="state"/>.</summary>
    internal static CheckResult Answer(string state, params JsonObject[] items)
    {
        var groups = items.GroupBy(i => (string)i["status"]! switch { "does_not_comply" => "fails", "complies" or "not_applicable" => "complies", _ => "review" })
                          .Select(g => Group(g.Key, [.. g.Select(i => (string)i["id"]!)]))
                          .ToArray();
        return Parse(new JsonObject
        {
            ["view"] = new JsonObject
            {
                ["items"] = new JsonArray(items.Select(i => (JsonNode)i).ToArray()), ["summary"] = "s", ["state"] = state,
                ["groups"] = new JsonArray(groups.Select(g => (JsonNode)g).ToArray()),
            },
            ["report_error"] = null,
        });
    }
}

/// <summary>Change 13 of the UI design pass, Revit-free: Check project's badge and tooltip. The counts are the pane's
/// own rows; the badge never shows a pass while a row needs review, and a stale answer shows the clock, never its
/// counts as current.</summary>
public sealed class RibbonBadgeTests
{
    private static readonly DateTime At = new(2026, 11, 23, 14, 32, 0);

    private static ResultModel Model(string state, params JsonObject[] items) => UxAnswers.Model(UxAnswers.Answer(state, items));

    private static bool Has(byte[] rgba, Rgb c)
    {
        for (var i = 0; i < rgba.Length; i += 4)
            if (rgba[i] == c.R && rgba[i + 1] == c.G && rgba[i + 2] == c.B && rgba[i + 3] == 255)
                return true;
        return false;
    }

    private static Rgb Token(string token, PanelTheme theme = PanelTheme.Light) => PanelTokens.Colours(theme)[token];

    [Fact]
    public void The_odyssey_badge_counts_its_183_rows_that_need_review()
    {
        var badge = RibbonBadge.Of(UxAnswers.Model(UxAnswers.Odyssey()), At);
        Assert.Equal(BadgeKind.Counts, badge.Kind);
        Assert.Equal(0, badge.Fails);
        // counted by rule (decision 5): its 183 rows in review are 60 rules, its 7 complying rows 1 rule that complies
        // everywhere (counted by hand from the answer: each item's rule, or its id, at its worst status)
        Assert.Equal(60, badge.Review);
        // one sentence (UI polish change 42): by hand and not checked yet are the pane's to say, not the tooltip's
        Assert.Equal("Last check 14:32: needs review. 60 rules need review; 1 complies. Click to check again.", badge.ToolTip);
    }

    /// <summary>Review round 9 of PR 1: the ribbon counts rules as the pane beside it does, never "3 fails" over one rule
    /// failing at 3 doors. Counted by hand: rule "door" fails at d1, d2, d3; rule "stair" needs review at s1 and s2.</summary>
    [Fact]
    public void The_ribbon_counts_rules_with_their_places()
    {
        static JsonObject Of(string rule, JsonObject item)
        {
            item["rule"] = rule;
            return item;
        }
        var badge = RibbonBadge.Of(Model("does_not_comply", Of("door", UxAnswers.Item("d1", "does_not_comply")), Of("door", UxAnswers.Item("d2", "does_not_comply")),
                                         Of("door", UxAnswers.Item("d3", "does_not_comply")), Of("stair", UxAnswers.Item("s1", "needs_review")),
                                         Of("stair", UxAnswers.Item("s2", "needs_review"))), At);
        Assert.Equal((BadgeKind.Counts, 1, 1), (badge.Kind, badge.Fails, badge.Review));
        Assert.Equal("Last check 14:32: does not comply. 1 rule fails (3 places); 1 needs review. Click to check again.", badge.ToolTip);
    }

    /// <summary>Review round 10 of PR 1: a rule complying in one place and met as stated in another is met as stated on
    /// the ribbon, as in the pane (met rests on the architect's word, never kinder than that place). Counted by hand: rule
    /// "r" complies at a, is met as stated at b; nothing complies everywhere, so the plain "complies" badge isn't drawn.</summary>
    [Fact]
    public void A_rule_met_as_stated_anywhere_is_never_called_complying()
    {
        var item = UxAnswers.Item("a", "complies");
        item["rule"] = "r";
        var met = UxAnswers.Item("b", "met_as_stated");
        met["rule"] = "r";
        var badge = RibbonBadge.Of(Model("complies", item, met), At);
        Assert.StartsWith("Last check 14:32: needs review. 1 rule met (as you stated); the checker says", badge.ToolTip, StringComparison.Ordinal);
        Assert.Equal(BadgeKind.Unclear, badge.Kind);
    }

    /// <summary>GOD-30 (the pane design pass, ribbon): the badge leads with the fails, a red "✕ 1", and the count waiting
    /// on the architect is the tooltip's, in words (a bare "99+" read like unread mail): no amber pill beside the red.</summary>
    [Fact]
    public void A_failure_is_a_red_cross_count_and_the_reviews_are_said_in_words()
    {
        var badge = RibbonBadge.Of(Model("does_not_comply", UxAnswers.Item("a", "does_not_comply"), UxAnswers.Item("b", "needs_review"),
                                         UxAnswers.Item("c", "needs_review"), UxAnswers.Item("d", "complies")), At);
        Assert.Equal((BadgeKind.Counts, 1, 2), (badge.Kind, badge.Fails, badge.Review));
        Assert.Equal("Last check 14:32: does not comply. 1 rule fails; 2 need review; 1 complies. Click to check again.", badge.ToolTip);
        Assert.Equal("✕1", RibbonBadge.FailPill(badge.Fails));
        foreach (var theme in new[] { PanelTheme.Light, PanelTheme.Dark })
        {
            var px = RibbonBadge.Pixels(badge, 32, theme);
            Assert.True(Has(px, Token(PanelTokens.StatusFail, theme)));
            Assert.False(Has(px, Token(PanelTokens.StatusReview, theme)));         // the waiting count only in the tooltip
            Assert.False(Has(px, Token(PanelTokens.StatusPass, theme)));
            Assert.True(Has(RibbonBadge.Pixels(badge, 16, theme), Token(PanelTokens.StatusFail, theme)));
            // the same pixels whatever the review count: no number of it is drawn
            Assert.Equal(px, RibbonBadge.Pixels(badge with { Review = 300 }, 32, theme));
        }
    }

    /// <summary>Nothing fails but rules wait on the architect: an amber "?" (never a count, never the pass colour), the
    /// count said in the tooltip.</summary>
    [Fact]
    public void Reviews_alone_are_an_amber_question_mark_never_a_number()
    {
        var badge = RibbonBadge.Of(Model("needs_review", UxAnswers.Item("b", "needs_review"), UxAnswers.Item("c", "needs_review")), At);
        Assert.Equal((BadgeKind.Counts, 0, 2), (badge.Kind, badge.Fails, badge.Review));
        Assert.Equal("Last check 14:32: needs review. 2 rules need review. Click to check again.", badge.ToolTip);
        foreach (var theme in new[] { PanelTheme.Light, PanelTheme.Dark })
        {
            var px = RibbonBadge.Pixels(badge, 32, theme);
            Assert.Equal(RibbonBadge.Pixels(new BadgeState(BadgeKind.Unclear, 0, 0, ""), 32, theme), px);
            Assert.True(Has(px, Token(PanelTokens.StatusReview, theme)));
            Assert.False(Has(px, Token(PanelTokens.StatusFail, theme)));
            Assert.False(Has(px, Token(PanelTokens.StatusPass, theme)));
        }
    }

    /// <summary>The pin: a state of "complies" while one row needs review (or is not checked, or has a word the add-in
    /// doesn't know) gets counts, never the pass tick; no pixel of the badge is the pass colour. (The worker reader
    /// already refuses such an answer, CheckResult.CheckComplies; the badge doesn't rely on it.)</summary>
    [Theory]
    [InlineData("needs_review")]
    [InlineData("not_checked")]
    [InlineData("maybe")]
    public void The_badge_never_shows_a_pass_while_any_row_needs_review(string word)
    {
        var model = Model("needs_review", UxAnswers.Item("a", "complies"), UxAnswers.Item("b", "complies"), UxAnswers.Item("c", word))
                    with { State = Verdict.Complies };
        var badge = RibbonBadge.Of(model, At);
        Assert.Equal(BadgeKind.Counts, badge.Kind);
        Assert.Equal(1, badge.Review);
        Assert.Equal(PanelStatus.Review, RibbonBadge.Dot(badge));
        foreach (var theme in new[] { PanelTheme.Light, PanelTheme.Dark })
            foreach (var size in new[] { 16, 32 })
                Assert.False(Has(RibbonBadge.Pixels(badge, size, theme), Token(PanelTokens.StatusPass, theme)));
    }

    /// <summary>GOD-30 review round 1: the tooltip's verdict word is the pane's own. The checker's "does not comply"
    /// with no failing row the add-in can show says "does not comply", as the pane does, never "needs review"; and an
    /// answer the pane won't call complying (no views) is never the plain Complies icon.</summary>
    [Fact]
    public void The_tooltip_says_the_panes_verdict_word()
    {
        var dnc = Model("does_not_comply", UxAnswers.Item("a", "complies"));
        var badge = RibbonBadge.Of(dnc, At);
        Assert.Equal(CalmPane.DoesNotComply, CalmPane.Verdict(dnc, At).Title);
        Assert.StartsWith("Last check 14:32: does not comply. ", badge.ToolTip, StringComparison.Ordinal);
        var pass = Model("complies", UxAnswers.Item("a", "complies"));
        var old = pass with { Views = null };
        Assert.Equal(CalmPane.NeedsReview, CalmPane.Verdict(old, At).Title);
        Assert.NotEqual(BadgeKind.Complies, RibbonBadge.Of(old, At).Kind);
        Assert.StartsWith("Last check 14:32: needs review. ", RibbonBadge.Of(old, At).ToolTip, StringComparison.Ordinal);
        Assert.Equal(BadgeKind.Complies, RibbonBadge.Of(pass, At).Kind);
    }

    /// <summary>Never a green badge (UI polish change 42): a check the checker says complies, with nothing to review,
    /// is the plain icon at both sizes and in both themes (a glance can't say what Gordium didn't check: "all comply"
    /// is the pane's to say, beside it), its tooltip saying the counts.</summary>
    [Fact]
    public void A_complying_check_is_the_plain_icon_never_green()
    {
        var pass = RibbonBadge.Of(Model("complies", UxAnswers.Item("a", "complies"), UxAnswers.Item("b", "not_applicable")), At);
        Assert.Equal(BadgeKind.Complies, pass.Kind);
        Assert.Equal("Last check 14:32: complies with the rules Gordium checks. 1 rule complies; 1 not applicable. Click to check again.", pass.ToolTip);
        Assert.Null(RibbonBadge.Dot(pass));
        foreach (var theme in new[] { PanelTheme.Light, PanelTheme.Dark })
            foreach (var size in new[] { 16, 32 })
            {
                Assert.Equal(RibbonIcons.Pixels(RibbonIcons.CheckProject, size, theme), RibbonBadge.Pixels(pass, size, theme));
                Assert.False(Has(RibbonBadge.Pixels(pass, size, theme), Token(PanelTokens.StatusPass, theme)));
            }
        // every rule set aside, or a state that isn't "complies": an amber "?", never the pass colour
        foreach (var unclear in new[]
                 {
                     RibbonBadge.Of(Model("needs_review", UxAnswers.Item("a", "not_applicable")), At),
                     RibbonBadge.Of(Model("needs_review", UxAnswers.Item("a", "complies")), At),
                     RibbonBadge.Of(Model("needs_review", UxAnswers.Item("a", "not_applicable")) with { State = Verdict.Complies }, At),
                 })
        {
            Assert.Equal(BadgeKind.Unclear, unclear.Kind);
            Assert.False(Has(RibbonBadge.Pixels(unclear, 32, PanelTheme.Light), Token(PanelTokens.StatusPass)));
            Assert.True(Has(RibbonBadge.Pixels(unclear, 32, PanelTheme.Light), Token(PanelTokens.StatusReview)));
        }
    }

    /// <summary>The pin: once the model changed, the clock alone (the same pixels whatever the counts were), and the
    /// tooltip says no count, only that the results may not hold.</summary>
    [Fact]
    public void A_stale_answer_shows_the_clock_never_the_counts_as_current()
    {
        var model = Model("does_not_comply", UxAnswers.Item("a", "does_not_comply"), UxAnswers.Item("b", "needs_review"), UxAnswers.Item("c", "needs_review"));
        Assert.Equal(BadgeKind.Counts, RibbonBadge.Of(model, At).Kind);
        var stale = RibbonBadge.Of(ResultRows.Stale(model, At), At);
        Assert.Equal((BadgeKind.Stale, 0, 0), (stale.Kind, stale.Fails, stale.Review));
        Assert.Equal("The model changed after the 14:32 check. Click to check again.", stale.ToolTip);
        var passStale = RibbonBadge.Of(ResultRows.Stale(Model("complies", UxAnswers.Item("a", "complies")), At), At);
        foreach (var theme in new[] { PanelTheme.Light, PanelTheme.Dark })
        {
            var px = RibbonBadge.Pixels(stale, 32, theme);
            Assert.Equal(px, RibbonBadge.Pixels(passStale, 32, theme));
            Assert.True(Has(px, Token(PanelTokens.StatusStale, theme)));
            foreach (var verdict in new[] { PanelTokens.StatusFail, PanelTokens.StatusReview, PanelTokens.StatusPass })
                Assert.False(Has(px, Token(verdict, theme)));
        }
    }

    [Fact]
    public void Nothing_checked_a_fact_to_set_or_a_failed_check_is_the_plain_icon()
    {
        var plain = RibbonIcons.Pixels(RibbonIcons.CheckProject, 32, PanelTheme.Light);
        var none = RibbonBadge.Of(null, At);
        Assert.Equal((BadgeKind.NotChecked, RibbonBadge.NotCheckedTip), (none.Kind, none.ToolTip));
        Assert.Equal(RibbonBadge.NotCheckedTip, RibbonPlan.Buttons(false).Single(b => b.Id == RibbonPlan.CheckProject).ToolTip);
        var missing = RibbonBadge.Of(null, At, missing: 3);
        Assert.Equal("Not checked yet: 3 things to set first. Click to set them.", missing.ToolTip);
        Assert.Equal("Not checked yet: 1 thing to set first. Click to set it.", RibbonBadge.Of(null, At, missing: 1).ToolTip);
        var failed = RibbonBadge.Of(Model("does_not_comply", UxAnswers.Item("a", "does_not_comply")), At, failed: true);
        Assert.Equal(BadgeKind.NotChecked, failed.Kind);
        Assert.Equal("The last check didn't finish. Click to check again.", failed.ToolTip);
        foreach (var b in new[] { none, missing, failed })
            Assert.Equal(plain, RibbonBadge.Pixels(b, 32, PanelTheme.Light));
    }

    [Fact]
    public void Fails_over_99_say_99_plus_in_one_pill_at_the_top_that_fits_the_icon()
    {
        Assert.Equal("7", RibbonBadge.Pill(7));
        Assert.Equal("99", RibbonBadge.Pill(99));
        Assert.Equal("99+", RibbonBadge.Pill(100));
        Assert.Equal("✕99+", RibbonBadge.FailPill(120));
        static bool RowHas(byte[] px, int y, Rgb c) => Enumerable.Range(0, 32).Any(x =>
            px[(y * 32 + x) * 4] == c.R && px[(y * 32 + x) * 4 + 1] == c.G && px[(y * 32 + x) * 4 + 2] == c.B);
        var fail = Token(PanelTokens.StatusFail);
        foreach (var n in new[] { 1, 12, 120 })
        {
            // the widest pill ("✕99+") fits the 32 px icon, drawn in the top rows, the icon's lower part left clear
            Assert.True(RibbonBadge.PillWidth(RibbonBadge.FailPill(n)) <= 32, $"{n}");
            var px = RibbonBadge.Pixels(new BadgeState(BadgeKind.Counts, n, 300, ""), 32, PanelTheme.Light);
            Assert.True(RowHas(px, 5, fail), $"{n}");
            Assert.False(RowHas(px, 15, fail) || RowHas(px, 26, fail), $"{n}");
        }
    }

    [Fact]
    public void The_badge_is_a_png_of_the_size_revit_takes()
    {
        var png = RibbonBadge.Png(new BadgeState(BadgeKind.Counts, 1, 77, ""), 32, PanelTheme.Dark);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, png[..4]);
        Assert.Equal(32, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)));
        Assert.Throws<ArgumentOutOfRangeException>(() => RibbonBadge.Pixels(new BadgeState(BadgeKind.Counts, 1, 0, ""), 24, PanelTheme.Light));
    }
}
