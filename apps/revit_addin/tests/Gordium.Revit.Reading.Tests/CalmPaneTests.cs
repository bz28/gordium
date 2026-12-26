using System.Text;
using System.Text.Json.Nodes;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The calm results pane (docs/decisions/2026-12-07_calm_pane.md), as one tree since 2026-12-14 (PaneTree): the
/// verdict and one count line over every rule, the filter buttons, the one tree by code book (a book with a fail open down
/// to it), Details folded. Its four safety rules are pinned here, each on a small answer counted by hand and on the
/// four-unit apartment's real answer: 1. the verdict counts every rule (topics ticked or not, books folded or open) and
/// always says the check-by-hand count; 2. no pass word while anything is open; 3. a fail is never hidden; 4. the badge
/// says the verdict's counts. The tree's own rules (counts adding up, filters, passes, questions) are PaneTreeTests'.</summary>
public sealed class CalmPaneTests
{
    private static readonly DateTime At = new(2026, 12, 7, 13, 11, 0);

    private static JsonObject Catalog() => new()
    {
        ["sets"] = new JsonArray(Set("zoning", "Zoning"), Set("stairs_ramps_and_doors", "Stairs, ramps and doors"),
                                 Set("escape_windows", "Escape windows")),
        ["presets"] = new JsonArray(Preset("schematic_design", "Schematic design", "zoning"),
                                    Preset("design_development", "Design development", "stairs_ramps_and_doors", "escape_windows")),
    };

    private static JsonObject Set(string key, string name) => new() { ["key"] = key, ["name"] = name, ["covers"] = name + "." };

    private static JsonObject Preset(string key, string name, params string[] sets) =>
        new() { ["key"] = key, ["name"] = name, ["sets"] = new JsonArray(sets.Select(s => (JsonNode)s).ToArray()) };

    /// <summary>An item of <paramref name="set"/>, of rule <paramref name="rule"/> (its own id when null), asking
    /// <paramref name="ask"/> ("mark" of a building fact: a question for you; "confirm": to check by hand).</summary>
    internal static JsonObject In(string? set, JsonObject item, string? ask = null, string? rule = null)
    {
        if (set is not null)
            item["check_set"] = set;
        if (rule is not null)
            item["rule"] = rule;
        if (ask == "mark")
            item["asks"] = new JsonArray(new JsonObject
            {
                ["kind"] = "mark", ["key"] = "field:building.q_" + item["id"], ["headline"] = "Say q " + item["id"], ["why"] = "w",
                ["elements"] = new JsonArray(), ["field"] = "building.q_" + item["id"],
            });
        else if (ask == "confirm")
            item["asks"] = new JsonArray(new JsonObject
            {
                ["kind"] = "confirm", ["key"] = "confirm:" + item["id"], ["headline"] = "Confirm " + item["id"], ["why"] = "w",
                ["elements"] = new JsonArray(),
            });
        return item;
    }

    internal static CheckResult Answer(string state, params JsonObject[] items)
    {
        var groups = items.GroupBy(i => (string)i["status"]! switch { "does_not_comply" => "fails", "complies" or "not_applicable" => "complies", _ => "review" })
                          .Select(g => UxAnswers.Group(g.Key, [.. g.Select(i => (string)i["id"]!)])).ToArray();
        return UxAnswers.Parse(new JsonObject
        {
            ["view"] = new JsonObject
            {
                ["items"] = new JsonArray(items.Select(i => (JsonNode)i).ToArray()), ["summary"] = "s", ["state"] = state,
                ["groups"] = new JsonArray(groups.Select(g => (JsonNode)g).ToArray()), ["check_sets"] = Catalog(),
            },
            ["report_error"] = null,
        });
    }

    internal static ResultModel Model(CheckResult r, CheckSetChoice choice) => UxAnswers.Model(r) with { Views = ResultViews.Build(r, choice) };

    private static CheckSetChoice DesignDevelopment => CheckSetChoice.All.Pick("design_development");

    private static IEnumerable<CheckSetChoice> Choices(CheckResult r)
    {
        var cat = CheckSetCatalog.Of(r.Raw)!;
        yield return CheckSetChoice.All;
        foreach (var p in cat.Presets)
            yield return CheckSetChoice.All.Pick(p.Key);
        foreach (var s in cat.Sets)
            yield return CheckSetChoice.All.Toggle(s.Key, false, cat);
    }

    /// <summary>The calm list as a new check opens it (<see cref="ResultViewList.OpenAtFirst"/>: a book with a fail open
    /// down to it), or with <paramref name="open"/>.</summary>
    private static IReadOnlyList<ListEntry> Layout(ResultModel m, IReadOnlySet<string>? open = null) =>
        CalmPane.Layout(m.Views!, ResultList.Place(m), open ?? ResultViewList.OpenAtFirst(m.Views!).ToHashSet(), null, null, m.Stale is not null)!;

    /// <summary>Every key the calm list can open: Details, every book, chapter, section, rule line and ask (under
    /// <paramref name="filter"/>: All, else its key too).</summary>
    private static IReadOnlySet<string> AllOpen(ResultModel m, PaneFilter filter = PaneFilter.All)
    {
        var open = new HashSet<string> { CalmPane.DetailsKey };
        PaneTree.Choose(open, filter);
        for (var i = 0; i < 6; i++)
            foreach (var e in Layout(m, open))
                if (ResultViewList.KeyToggles(e, "Right") is { } k)
                    open.Add(k);
        return open;
    }

    /// <summary>The results the list shows as rows of the tree with <paramref name="status"/>.</summary>
    // (a fail is shown as its row in the tree or in the numbered letter: under the Fail filter, the letter alone, GOD-28)
    private static List<string> Shown(IReadOnlyList<ListEntry> entries, RowStatus status) =>
        [.. entries.OfType<ListRowEntry>().Where(e => e.Mark?.Status == status).Select(e => e.Row.Row.Id)
                   .Concat(status == RowStatus.Fail ? entries.OfType<FailItemEntry>().SelectMany(f => f.Fail.Rows).Select(r => r.Id) : [])
                   .Distinct(StringComparer.Ordinal)];

    // a fail in zoning (turned off in design development) beside a question and many rules to check by hand
    private static CheckResult Mixed(int byHand = 40) => Answer("does_not_comply",
    [
        In("zoning", UxAnswers.Item("z1", "does_not_comply")),
        In("zoning", UxAnswers.Item("z2", "complies")),
        In("stairs_ramps_and_doors", UxAnswers.Item("s1", "needs_review"), "mark"),
        In("stairs_ramps_and_doors", UxAnswers.Item("s2", "complies")),
        .. Enumerable.Range(0, byHand).Select(i => In(i % 2 == 0 ? "escape_windows" : "zoning", UxAnswers.Item("h" + i, "needs_review"), "confirm")),
    ]);

    // ---- safety rule 1 and 3: a fail in a topic turned off, beside many rules to check by hand -----------------------

    [Fact]
    public void A_fail_in_a_topic_turned_off_is_the_verdict_and_listed_first_open_under_every_phase_and_tick()
    {
        var r = Mixed();
        foreach (var choice in Choices(r))
        {
            var m = Model(r, choice);
            var v = CalmPane.Verdict(m, At);
            Assert.Equal(CalmPane.DoesNotComply, v.Title);
            Assert.Equal(PanelStatus.Fails, v.Status);
            // over every rule, whatever the ticks: 1 fail, 1 waits on you, 40 to check by hand (20 of them in zoning)
            Assert.Equal("1 rule fails · 1 needs input · 40 for architect review", v.Line);
            var entries = Layout(m);
            // the first entry is the filter buttons, counting what the verdict line counts; the fail's book opens down
            // to it at first, and every filter shows it
            var bar = Assert.IsType<FilterBarEntry>(entries[0]);
            Assert.Equal((new StatusCounts(1, 1, 40, 2), PaneFilter.All), (bar.Counts, bar.Filter));
            Assert.Equal(["z1"], Shown(entries, RowStatus.Fail));
            foreach (var f in PaneTree.Filters)
            {
                var open = ResultViewList.OpenAtFirst(m.Views!).ToHashSet();
                PaneTree.Choose(open, f);
                Assert.Equal(["z1"], Shown(Layout(m, open), RowStatus.Fail));
            }
            // opening everything never folds it, and lists it once
            var all = Layout(m, AllOpen(m));
            Assert.Equal(["z1"], Shown(all, RowStatus.Fail));
            Assert.DoesNotContain(all, e => e is PinnedFailsEntry);
        }
    }

    [Fact]
    public void The_count_line_always_says_the_rules_to_check_by_hand_and_counts_each_rule_once()
    {
        // 3 places of one rule to check by hand, 2 of one failing rule: each rule once
        var r = Answer("does_not_comply",
            In("zoning", UxAnswers.Item("f1", "does_not_comply"), rule: "F"),
            In("escape_windows", UxAnswers.Item("f2", "does_not_comply"), rule: "F"),
            In("escape_windows", UxAnswers.Item("q1", "needs_review"), "mark"),
            In("zoning", UxAnswers.Item("h1", "needs_review"), "confirm", rule: "H"),
            In("zoning", UxAnswers.Item("h2", "needs_review"), "confirm", rule: "H"),
            In("escape_windows", UxAnswers.Item("h3", "needs_review"), "confirm", rule: "H"),
            In("escape_windows", UxAnswers.Item("n1", "not_checked")));
        var m = Model(r, DesignDevelopment);
        Assert.Equal("1 rule fails · 1 needs input · 1 for architect review · 1 not checked yet", CalmPane.Verdict(m, At).Line);
        Assert.Equal(2, m.Views!.Work.FailPlaces);
        // the failing rule's two places, each its row, never folded; the rule counted once on the Fail button
        Assert.Equal(["f1", "f2"], Shown(Layout(m), RowStatus.Fail).Order(StringComparer.Ordinal));
        Assert.Equal(1, Layout(m).OfType<FilterBarEntry>().Single().Counts.Fail);
    }

    // ---- safety rule 2: no pass word while anything is open ------------------------------------------------------------

    private static void NoPassWord(string? words, string where)
    {
        if (words is null)
            return;
        foreach (var w in CalmPane.PassWords)
            Assert.False(words.Contains(w, StringComparison.Ordinal), $"\"{w}\" said in {where}: {words}");
    }

    /// <summary>Every design-level sentence of the calm pane: the verdict, the stacks' heads, the Details sentence and
    /// counts, the topics' strip, their badges and what is still open (a rule's own row may say it complies: that is
    /// the rule's verdict, never the design's).</summary>
    private static void NoPassWordAnywhere(ResultModel m)
    {
        var v = CalmPane.Verdict(m, At);
        Assert.NotEqual(CalmPane.ComplyTitle, v.Title);
        NoPassWord(v.Title, "the verdict");
        NoPassWord(v.Line, "the count line");
        NoPassWord(CalmPane.DetailsSentence(m, null, null, At), "Details' sentence");
        NoPassWord(CalmPane.DetailsCounts(m, PaneWords.SummaryLine(m), At), "Details' counts");
        foreach (var e in Layout(m, AllOpen(m)))
            switch (e)
            {
                case FilterBarEntry or DetailsEntry or TopicsStripEntry or TopicEntry:
                    NoPassWord(ResultViewList.Spoken(e), e.GetType().Name);
                    break;
                case StillOpenEntry s:
                    NoPassWord(s.Words, "Still open");
                    break;
            }
    }

    [Fact]
    public void Only_rules_to_check_by_hand_left_is_needs_review_with_no_pass_word_anywhere()
    {
        // (the checker says needs review: an answer saying it complies over a result in review is refused, WorkerProtocol)
        var r = Answer("needs_review",
            In("zoning", UxAnswers.Item("c1", "complies")),
            In("stairs_ramps_and_doors", UxAnswers.Item("c2", "complies")),
            In("escape_windows", UxAnswers.Item("c3", "complies")),
            In("escape_windows", UxAnswers.Item("h1", "needs_review"), "confirm"),
            In("zoning", UxAnswers.Item("h2", "needs_review"), "confirm"));
        foreach (var choice in Choices(r))
        {
            var m = Model(r, choice);
            var v = CalmPane.Verdict(m, At);
            Assert.Equal(CalmPane.NeedsReview, v.Title);
            Assert.Equal("2 rules for architect review", v.Line);
            Assert.Empty(Shown(Layout(m), RowStatus.Fail));
            NoPassWordAnywhere(m);
        }
    }

    [Fact]
    public void A_fail_beside_many_rules_to_check_by_hand_never_says_a_pass_word()
    {
        var r = Mixed(200);
        foreach (var choice in Choices(r))
            NoPassWordAnywhere(Model(r, choice));
    }

    /// <summary>The coordinator's final pass (2026-12-08): a zoning-only check with rules open said only the counts (over
    /// every rule) at the top, nothing of the list being zoning's alone. "Showing zoning only" is said under the count
    /// line, which is never changed (the calm pane's safety rule 4: the same counts as the badge and the exports).</summary>
    [Fact]
    public void A_zoning_only_check_says_showing_zoning_only_under_its_count_line_which_is_unchanged()
    {
        var whole = Answer("needs_review",
            In("zoning", UxAnswers.Item("z1", "needs_review"), "confirm"),
            In("stairs_ramps_and_doors", UxAnswers.Item("s1", "needs_review"), "confirm"),
            In("escape_windows", UxAnswers.Item("c1", "complies")));
        var all = Model(whole, CheckSetChoice.All);
        var only = Model(whole, CheckSetChoice.All.Only(FiveFacts.ZoningSet, all.Views!.Sets!.Catalog));
        var (vAll, vOnly) = (CalmPane.Verdict(all, At), CalmPane.Verdict(only, At));
        Assert.Equal(vAll.Line, vOnly.Line);
        Assert.Equal("2 rules for architect review", vOnly.Line);
        Assert.Null(CalmPane.Showing(all, vAll));
        Assert.Equal(CalmPane.ShowingZoningOnly, CalmPane.Showing(only, vOnly));
        // nothing open: the verdict's own line already says how to finish, never said twice
        var done = Answer("complies", In("zoning", UxAnswers.Item("z2", "complies")), In("escape_windows", UxAnswers.Item("c2", "complies")));
        var doneOnly = Model(done, CheckSetChoice.All.Only(FiveFacts.ZoningSet, Model(done, CheckSetChoice.All).Views!.Sets!.Catalog));
        var vDone = CalmPane.Verdict(doneOnly, At);
        Assert.Equal(CalmPane.ZoningOnlyWords, vDone.Line);
        Assert.Null(CalmPane.Showing(doneOnly, vDone));
        // said on the verdict's one line (Ben, 2026-12-20), after its counts, which stay as they are, and to a screen
        // reader with it
        Assert.Equal($"{vOnly.Title} · {vOnly.Line} · {CalmPane.ShowingZoningOnly}", CalmPane.OneLine(vOnly, CalmPane.Showing(only, vOnly)));
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsView.cs"), Encoding.UTF8);
        Assert.Contains("var showing = CalmPane.Showing(model, verdict);", view, StringComparison.Ordinal);
        Assert.Contains("var said = CalmPane.OneLine(verdict, showing);", view, StringComparison.Ordinal);
        Assert.Contains("W.Automation.AutomationProperties.SetName(box, VerdictSpoken(said));", view, StringComparison.Ordinal);
        Assert.Contains("private string VerdictSpoken(string said) => _content?.Coverage is { } c ? $\"{said}. {c}\" : said;", view, StringComparison.Ordinal);
    }

    [Fact]
    public void Complies_only_when_nothing_is_open_every_topic_is_on_and_a_rule_complies()
    {
        var whole = Answer("complies",
            In("zoning", UxAnswers.Item("c1", "complies")),
            In("stairs_ramps_and_doors", UxAnswers.Item("c2", "complies")),
            In("escape_windows", UxAnswers.Item("a1", "not_applicable")));
        var all = CalmPane.Verdict(Model(whole, CheckSetChoice.All), At);
        Assert.Equal(CalmPane.ComplyTitle, all.Title);
        Assert.Equal(PanelStatus.Complies, all.Status);
        Assert.EndsWith(CalmPane.ComplyCaveat, all.Line, StringComparison.Ordinal);       // review round 1: the caveat with it
        // a topic off: never complies (what isn't shown isn't said to pass)
        var off = CalmPane.Verdict(Model(whole, DesignDevelopment), At);
        Assert.Equal(CalmPane.NeedsReview, off.Title);
        // round 3 of GOD-7: how to finish it, never "turn every topic on under Details" (Details has no topics now)
        Assert.Equal("Part of the code was left out of this check: run the check again to check all of it.", off.Line);
        Assert.DoesNotContain("topic", RibbonBadge.Of(Model(whole, DesignDevelopment), At).ToolTip, StringComparison.Ordinal);
        var only = CheckSetChoice.All.Only(FiveFacts.ZoningSet, Model(whole, CheckSetChoice.All).Views!.Sets!.Catalog);
        var zoningOnly = CalmPane.Verdict(Model(whole, only), At);
        Assert.Equal((CalmPane.NeedsReview, CalmPane.ZoningOnlyWords), (zoningOnly.Title, zoningOnly.Line));
        Assert.Contains(CalmPane.ZoningOnlyWords.TrimEnd('.'),
                        RibbonBadge.Of(Model(whole, only), At).ToolTip, StringComparison.Ordinal);
        // review round 2 (safety rule 4): the badge says what the verdict says, never Complies with a topic off
        Assert.Equal(BadgeKind.Complies, RibbonBadge.Of(Model(whole, CheckSetChoice.All), At).Kind);
        Assert.Equal(BadgeKind.Unclear, RibbonBadge.Of(Model(whole, DesignDevelopment), At).Kind);
        // GOD-30 review round 2: part of the code checked and the checker's "does not comply" with no failing row the
        // add-in shows: the tooltip says the pane's own word, never "needs review"
        var dncPart = Answer("does_not_comply",
            In("zoning", UxAnswers.Item("c1", "complies")),
            In("stairs_ramps_and_doors", UxAnswers.Item("c2", "complies")));
        Assert.Equal(CalmPane.DoesNotComply, CalmPane.Verdict(Model(dncPart, DesignDevelopment), At).Title);
        var dncTip = RibbonBadge.Of(Model(dncPart, DesignDevelopment), At).ToolTip;
        Assert.Contains(": does not comply. ", dncTip, StringComparison.Ordinal);
        // the part-of-the-code branch itself (its own words), never the last branch alone (review round 3)
        Assert.Contains(CalmPane.PartWords(Model(dncPart, DesignDevelopment).Views!.Sets!).TrimEnd('.'), dncTip, StringComparison.Ordinal);
        // the checker not saying the design complies
        var checker = Answer("needs_review", In("zoning", UxAnswers.Item("c1", "complies")));
        Assert.Equal(CalmPane.NeedsReview, CalmPane.Verdict(Model(checker, CheckSetChoice.All), At).Title);
        // nothing complying (only met as stated or doesn't apply): never complies (review of the plan, P0); an answer with
        // no rows at all is refused before it is shown (WorkerProtocol), and with no views the verdict is the headline's
        Assert.Equal(CalmPane.NeedsReview, CalmPane.Verdict(UxAnswers.Model(Answer("complies", In("zoning", UxAnswers.Item("c1", "complies")))) with { Views = null }, At).Title);
        // the worker refuses such an answer before the pane sees it; the pane's own guard holds if one ever got through
        Assert.Throws<WorkerProtocolException>(() => Answer("complies", In("zoning", UxAnswers.Item("a1", "not_applicable")),
                                                            In("escape_windows", UxAnswers.Item("a2", "not_applicable"))));
        var aside = Answer("needs_review", In("zoning", UxAnswers.Item("a1", "not_applicable")), In("escape_windows", UxAnswers.Item("a2", "not_applicable")));
        var asideModel = Model(aside, CheckSetChoice.All) with { State = Gordium.Worker.Verdict.Complies };
        Assert.Equal(CalmPane.NeedsReview, CalmPane.Verdict(asideModel, At).Title);
        Assert.Equal(CalmPane.NotWhole, CalmPane.Verdict(asideModel, At).Line);
        // a rule not checked yet, or a law that didn't run, is open
        var notChecked = Answer("needs_review", In("zoning", UxAnswers.Item("c1", "complies")), In("zoning", UxAnswers.Item("n1", "not_checked")));
        Assert.Equal("1 rule not checked yet", CalmPane.Verdict(Model(notChecked, CheckSetChoice.All), At).Line);
        var waiting = UxAnswers.Item("egress.waiting", "needs_review");
        waiting["law_key"] = "egress";
        var down = Answer("needs_review", In("zoning", UxAnswers.Item("c1", "complies")), waiting);

        var downV = CalmPane.Verdict(Model(down, CheckSetChoice.All), At);
        Assert.Equal(CalmPane.NeedsReview, downV.Title);
        Assert.Equal("1 law didn't run", downV.Line);
    }

    /// <summary>GOD-121 review round 3: the sentence's "for architect review" is the button's count, a law that didn't run
    /// said apart (it counted among those to confirm: "2 rules are for architect review" beside the button's 1); and
    /// Details' first count names rules where the verdict's line names none (a book not checked, a law that didn't run).</summary>
    [Fact]
    public void The_sentence_says_the_buttons_numbers_and_details_names_rules_once()
    {
        var waiting = UxAnswers.Item("egress.waiting", "needs_review");
        waiting["law_key"] = "egress";
        var r = Answer("needs_review", In("zoning", UxAnswers.Item("c1", "complies")), In("zoning", UxAnswers.Item("q1", "needs_review"), "mark"),
                       In("zoning", UxAnswers.Item("h1", "needs_review"), "confirm"), waiting);
        var m = Model(r, CheckSetChoice.All);
        Assert.Equal("1 rule needs input · 1 for architect review · 1 law didn't run", CalmPane.Verdict(m, At).Line);
        var sentence = CalmPane.DetailsSentence(m, null, null, At);
        Assert.Contains("1 rule needs input, 1 rule is for architect review and 1 rule is of a law that didn't run", sentence, StringComparison.Ordinal);
        // the Summary says the same, its counts line Details' own
        var html = ComplianceSummary.Html(m, "House", At, At);
        Assert.Contains(System.Net.WebUtility.HtmlEncode("1 rule is for architect review and 1 rule is of a law that didn't run"), html, StringComparison.Ordinal);
        Assert.Contains("<p id=\"counts\" class=\"muted\">" + System.Net.WebUtility.HtmlEncode(CalmPane.Calmed(CalmPane.DetailsLine(m), false)) + "</p>", html, StringComparison.Ordinal);
        // review round 4: nothing asked of the architect, a law down among the rules in review; none for architect review
        var byHand = Model(Answer("needs_review", In("zoning", UxAnswers.Item("c1", "complies")), In("zoning", UxAnswers.Item("h1", "needs_review"), "confirm"), (System.Text.Json.Nodes.JsonObject)waiting.DeepClone()), CheckSetChoice.All);
        Assert.Equal("1 rule for architect review · 1 law didn't run", CalmPane.Verdict(byHand, At).Line);
        Assert.Contains("2 rules need review: 1 rule is for architect review and 1 rule is of a law that didn't run", CalmPane.DetailsSentence(byHand, null, null, At), StringComparison.Ordinal);
        // (its rule at two places: the places said in brackets, the split still said: focused review of round 4)
        var twoPlaces = Model(Answer("needs_review", In("zoning", UxAnswers.Item("c1", "complies")), In("zoning", UxAnswers.Item("h1", "needs_review", "H"), "confirm", rule: "H"),
                                     In("zoning", UxAnswers.Item("h2", "needs_review", "H"), "confirm", rule: "H"), (System.Text.Json.Nodes.JsonObject)waiting.DeepClone()), CheckSetChoice.All);
        Assert.Contains("2 rules (3 places) need review: 1 rule is for architect review and 1 rule is of a law that didn't run", CalmPane.DetailsSentence(twoPlaces, null, null, At), StringComparison.Ordinal);
        var onlyDown = Model(Answer("needs_review", In("zoning", UxAnswers.Item("c1", "complies")), (System.Text.Json.Nodes.JsonObject)waiting.DeepClone()), CheckSetChoice.All);
        Assert.DoesNotContain("for architect review", CalmPane.DetailsSentence(onlyDown, null, null, At), StringComparison.Ordinal);
        var noReview = Model(Answer("needs_review", In("zoning", UxAnswers.Item("c1", "complies")), In("zoning", UxAnswers.Item("q1", "needs_review"), "mark"), (System.Text.Json.Nodes.JsonObject)waiting.DeepClone()), CheckSetChoice.All);
        var said = CalmPane.DetailsSentence(noReview, null, null, At);
        Assert.Contains("1 rule needs input and 1 rule is of a law that didn't run", said, StringComparison.Ordinal);
        Assert.DoesNotContain("0 rules", said, StringComparison.Ordinal);
        // a book not checked alone before the settled rules: those name rules
        var zoning = In("zoning", UxAnswers.Item("zoning.not_checked", "not_checked", name: "Local zoning: not checked"));
        zoning["code_not_checked"] = true;
        zoning["reason"] = "no zoning rulebook here";
        zoning["rule"] = "—";
        var calm = Model(Answer("needs_review", zoning, In("escape_windows", UxAnswers.Item("c1", "complies")), In("escape_windows", UxAnswers.Item("c2", "complies"))), CheckSetChoice.All);
        Assert.Equal("Local zoning: not checked · 2 rules comply", CalmPane.DetailsLine(calm));
    }

    // ---- stale -----------------------------------------------------------------------------------------------------

    [Fact]
    public void A_stale_check_never_complies_and_its_fails_stay_first_and_open()
    {
        var whole = Answer("complies", In("zoning", UxAnswers.Item("c1", "complies")));
        var stale = ResultRows.Stale(Model(whole, CheckSetChoice.All), At);
        var v = CalmPane.Verdict(stale, At);
        Assert.StartsWith(CalmPane.NeedsReview, v.Title, StringComparison.Ordinal);
        Assert.Contains("13:11", v.Title, StringComparison.Ordinal);
        Assert.Equal(PanelStatus.Stale, v.Status);
        NoPassWordAnywhere(stale);
        var failing = ResultRows.Stale(Model(Mixed(), DesignDevelopment), At);
        var fv = CalmPane.Verdict(failing, At);
        Assert.StartsWith(CalmPane.DoesNotComply, fv.Title, StringComparison.Ordinal);
        Assert.Contains("40 for architect review", fv.Line, StringComparison.Ordinal);
        // the last check's counts, said so (review round 1: never read as current under the stamped title)
        Assert.StartsWith("Before the model changed: 1 rule fails", fv.Line, StringComparison.Ordinal);
        var entries = Layout(failing);
        Assert.Equal(["z1"], Shown(entries, RowStatus.Fail));
        Assert.All(entries.OfType<ListRowEntry>(), e => Assert.Equal(PanelStatus.Stale, e.Row.Status));     // never green once stale
    }

    // ---- the "Needs you" filter: each question once, the most rules first -------------------------------------------

    [Fact]
    public void The_needs_you_list_asks_each_question_once_from_every_topic_ranked_by_the_rules_each_holds()
    {
        // q_big holds 3 rules (in zoning, turned off in design development), q_mid 2, the rest 1 each
        JsonObject Asking(string set, string id, string field, string rule)
        {
            var i = In(set, UxAnswers.Item(id, "needs_review"), rule: rule);
            i["asks"] = new JsonArray(new JsonObject
            {
                ["kind"] = "mark", ["key"] = "field:" + field, ["headline"] = "Say " + field, ["why"] = "w", ["elements"] = new JsonArray(), ["field"] = field,
            });
            return i;
        }
        var r = Answer("needs_review",
            Asking("escape_windows", "a", "building.one", "A"),
            Asking("zoning", "b1", "building.big", "B1"), Asking("zoning", "b2", "building.big", "B2"), Asking("zoning", "b3", "building.big", "B3"),
            Asking("stairs_ramps_and_doors", "m1", "building.mid", "M1"), Asking("escape_windows", "m2", "building.mid", "M2"),
            Asking("stairs_ramps_and_doors", "c", "building.two", "C"));
        var m = Model(r, DesignDevelopment);
        var asks = CalmPane.Asks(m.Views!, null, null);
        Assert.Equal(4, asks.Count);
        Assert.Equal([3, 2, 1, 1], asks.Select(a => a.Rules));
        // GOD-12 item 7: no "Needs you" view (its key names nothing now) and no flat list of asks: the tree, by book and
        // chapter; opened, every result waiting on a question is in it, from every topic
        var open = new HashSet<string> { PaneTree.FilterKey(PaneFilter.NeedsYou) };
        Assert.Equal(PaneFilter.All, PaneTree.FilterOf(open));
        var entries = Layout(m, open);
        Assert.DoesNotContain(entries, e => e is ListSubheading h && h.Key.StartsWith("needs:", StringComparison.Ordinal));
        Assert.DoesNotContain(entries, e => e is FixCardEntry or QuestionEntry or AnswerFootEntry);
        Assert.Contains(entries, e => e is CodeNodeEntry);
        var opened = Layout(m, AllOpen(m));
        Assert.Equal(["a", "b1", "b2", "b3", "c", "m1", "m2"], opened.OfType<ListRowEntry>().Select(e => e.Row.Row.Id).Order(StringComparer.Ordinal));
    }

    /// <summary>The client-model eval of 2026-12-08: "More questions (213)" held 34 questions, the rest marks to set,
    /// fixes in the model and things to measure by hand; and the number beside a question ("affects 67 rules") read as what
    /// answering it settles, where 65 of them also waited on something else. Counted by hand here: 5 questions (the top 3
    /// and 2 more), 1 mark of an element, 1 fix in the model asked by 3 rules, a measure and a survey; each fold named for
    /// what it holds and counting it, every ask once; the number beside a question the rules asking it, and the ranking by
    /// that number.</summary>
    [Fact]
    public void The_needs_you_list_asks_questions_first_then_fixes_and_measures_by_code_book()
    {
        JsonObject Asking(string id, string kind, string key, string? field = null, string? rule = null)
        {
            var i = In("stairs_ramps_and_doors", UxAnswers.Item(id, "needs_review"), rule: rule);
            var ask = new JsonObject { ["kind"] = kind, ["key"] = key, ["headline"] = "Do " + key, ["why"] = "w", ["elements"] = new JsonArray() };
            if (field is not null)
                ask["field"] = field;
            i["asks"] = new JsonArray(ask);
            return i;
        }
        var r = Answer("needs_review",
            // a question asked by 2 rules over 3 places, 3 asked by 1 rule each
            Asking("q1a", "mark", "field:building.big", "building.big", "B"), Asking("q1b", "mark", "field:building.big", "building.big", "B"),
            Asking("q1c", "mark", "field:building.big", "building.big", "B2"),
            Asking("q2", "mark", "field:building.two", "building.two"), Asking("q3", "open_question", "open:three"),
            Asking("q4", "mark", "field:facts.four", "facts.four"), Asking("q5", "mark", "field:building.five", "building.five"),
            Asking("k1", "mark", "mark:door_hardware", "door_hardware"),
            // a fix asked by more rules than any question: never in the questions stack, never ahead of a question there
            Asking("x1", "fix_model", "fix:room", rule: "X1"), Asking("x2", "fix_model", "fix:room", rule: "X2"),
            Asking("x3", "fix_model", "fix:room", rule: "X3"),
            Asking("u1", "measure", "measure:sill"), Asking("u2", "survey", "survey:lot"));
        var m = Model(r, CheckSetChoice.All);
        // GOD-12 item 7: no flat list of the 9 asks (5 questions, then marks, fixes and measures by code book): the tree
        var entries = Layout(m, new HashSet<string> { PaneTree.FilterKey(PaneFilter.NeedsInput) });
        Assert.DoesNotContain(entries, e => e is FixCardEntry or ListSubheading);
        var cards = CalmPane.Asks(m.Views!, null, null).Select(a => a.Card).ToList();
        Assert.Equal(9, cards.Count);                                             // 9 asks (q1's 3 rows one, the fix's 3 one)
        // the number beside a question: the rules asking it, each once ("Asked by 2 rules", never its 3 places), and the stack is
        // ranked by that number
        var asks = CalmPane.Asks(m.Views!, null, null).Where(a => CalmPane.IsQuestion(a.Card.Kind)).ToList();
        Assert.Equal(["q1a", "q1b", "q1c"], asks[0].Card.Rows.Select(x => x.Id).Order(StringComparer.Ordinal));
        Assert.Equal("Asked by 2 rules", ProjectQuestions.AskedByWords(asks[0].Card.Rows));
        Assert.All(asks, a => Assert.Equal(RuleCounts.Rules(a.Card.Rows), a.Rules));
        Assert.Equal(asks.Select(a => a.Rules).OrderDescending(), asks.Select(a => a.Rules));
        // GOD-12 item 7: a result's "Answer N questions" opens the Needs input filter's tree (GOD-20: was Questions) down
        // to the result, the keyboard on it; a fix asks no question
        var way = CalmPane.AnswerWay(m.Views!, "q5", null, null)!.Value;
        Assert.Equal([PaneTree.FilterKey(PaneFilter.NeedsInput), .. CalmPane.PathTo(m.Views!, "q5")], way.Keys);
        Assert.Equal("q5", way.Focus);
        var there = Layout(m, way.Keys.ToHashSet());
        Assert.Equal(PaneFilter.NeedsInput, PaneTree.FilterOf(way.Keys.ToHashSet()));
        var at = CalmPane.AnswerFocus(there, "q5");
        Assert.True(at >= 0 && there[at] is ListRowEntry { Row.Row.Id: "q5" });
        // GOD-20 (Ben's default): the open question about the law, which the model can't answer, is Architect review's,
        // pruned away from Needs input; the fixes are Needs input's
        Assert.DoesNotContain(there.OfType<ListRowEntry>(), e => e.Row.Row.Id == "q3");
        Assert.Equal(PaneFilter.Review, PaneTree.FilterOf(PaneJobs.JobOf(cards.Single(c => c.Kind == FixKind.OpenQuestion))!.Value));
        Assert.Contains(Layout(m, AllOpen(m, PaneFilter.Review)).OfType<ListRowEntry>(), e => e.Row.Row.Id == "q3");
        Assert.Null(CalmPane.AnswerWay(m.Views!, "x1", null, null));
    }

    /// <summary>Review round 2 of GOD-12 PR 7: a result whose only question is on the building checklist ("Elevators or
    /// lifts", Marks.ElevatorsOrLifts, a building.* fact: a question) opens the Needs input filter's tree (GOD-20: the
    /// Checklist filter's before), down to its row with its question drawn under it, and the keyboard lands on that
    /// question. The checklist's "no ramps" tick (Marks.NoRamps, a has_none mark) asks no question:
    /// it is set on Project Information, so it has no Answer way at all.</summary>
    [Fact]
    public void A_checklist_only_result_opens_the_needs_input_filter_on_its_question()
    {
        JsonObject Asking(string id, MarkDefinition mark)
        {
            var item = In("stairs_ramps_and_doors", UxAnswers.Item(id, "needs_review"));
            item["asks"] = new JsonArray(new JsonObject
            {
                ["kind"] = "mark", ["key"] = "field:" + mark.Feeds, ["field"] = mark.Feeds,
                ["headline"] = "Say whether it has " + mark.Name, ["why"] = "not stated", ["elements"] = new JsonArray(),
            });
            return item;
        }
        var m = Model(Answer("needs_review", Asking("r1", Marks.ElevatorsOrLifts), Asking("r2", Marks.NoRamps)), CheckSetChoice.All);
        var ask = CalmPane.Asks(m.Views!, null, null).Single(a => a.Card.Rows.Any(r => r.Id == "r1"));
        Assert.Equal(Job.Checklist, PaneJobs.JobOf(ask.Card));
        Assert.NotNull(ask.Question);
        Assert.Equal(Job.Checklist, PaneJobs.JobOf(CalmPane.Asks(m.Views!, null, null).Single(a => a.Card.Rows.Any(r => r.Id == "r2")).Card));
        Assert.Null(CalmPane.AnswerWay(m.Views!, "r2", null, null));          // a has_none tick: a mark, no question to answer
        // the pane's own fields (a question is drawn on its row only with them, as in Revit)
        var fields = SetupScreen.Build(new RevitModel { Document = "apartment.rvt", Marked = [], ProjectMarks = new Dictionary<Guid, MarkValue>() }, [], null).Fields;
        var way = CalmPane.AnswerWay(m.Views!, "r1", fields, null)!.Value;
        Assert.Equal(PaneTree.FilterKey(PaneFilter.NeedsInput), way.Keys[0]);
        Assert.Equal([PaneTree.FilterKey(PaneFilter.NeedsInput), .. CalmPane.PathTo(m.Views!, "r1", fields, null)], way.Keys);
        Assert.Equal("r1", way.Focus);
        var there = CalmPane.Layout(m.Views!, ResultList.Place(m), way.Keys.ToHashSet(), null, null, false, fields, null)!;
        Assert.Equal(PaneFilter.NeedsInput, PaneTree.FilterOf(way.Keys.ToHashSet()));
        var row = there.ToList().FindIndex(e => e is ListRowEntry { Row.Row.Id: "r1" });
        var question = there.ToList().FindIndex(e => e is QuestionEntry { Key: var k } && k.StartsWith(CalmPane.OnRowPrefix("r1"), StringComparison.Ordinal));
        Assert.True(row >= 0, "the row is in the Needs input filter's tree");
        Assert.True(question > row, "its question is drawn under it");
        Assert.Equal(question, CalmPane.AnswerFocus(there, "r1"));
    }

    /// <summary>The client-model eval of 2026-12-08: the verdict said "1 not checked yet" for the local zoning of a place
    /// Gordium has no rulebook for. A whole code book not checked is said by its name, never counted as a rule.</summary>
    [Fact]
    public void A_whole_code_book_not_checked_is_named_in_the_verdict_never_counted_as_a_rule()
    {
        var zoning = In("zoning", UxAnswers.Item("zoning.not_checked", "not_checked", name: "Local zoning: not checked"));
        zoning["code_not_checked"] = true;
        zoning["reason"] = "Gordium has no zoning rulebook for this address's town or city";
        zoning["rule"] = "—";
        var r = Answer("needs_review", zoning, In("escape_windows", UxAnswers.Item("q1", "needs_review"), "mark"),
                       In("escape_windows", UxAnswers.Item("n1", "not_checked")));
        var m = Model(r, CheckSetChoice.All);
        Assert.Equal("1 rule needs input · 1 not checked yet · Local zoning: not checked", CalmPane.Verdict(m, At).Line);
        Assert.Equal(["Local zoning: not checked"], m.Views!.Work.NotCheckedBooks);
        // still open, so never a pass (principle 4), and the badge counts it as one open thing
        Assert.Equal(3, RibbonBadge.Of(m, At).Review);
        // the place's line under its own book, "Local zoning", never "Other results"
        Assert.Equal(ResultViews.LocalZoningTitle, CalmPane.BookOf(m.Views)["zoning.not_checked"]);
        // its book's line says why, never "1 rule not checked yet" (review round 1)
        Assert.Equal("Gordium has no zoning rulebook for this address's town or city",
                     Assert.Single(m.Views.Code, n => n.Title == ResultViews.LocalZoningTitle).Line);
        // out of date, Details' book lines under the count line say the same, never "1 rule not checked yet" (#723:
        // the count line names the book, so the line under it does too)
        var stale = ResultRows.Stale(m, At);
        var lines = CalmPane.Coverage(stale.Views!);
        Assert.Contains($"{ResultViews.LocalZoningTitle}: Gordium has no zoning rulebook for this address's town or city", lines);
        Assert.DoesNotContain(lines, l => l.StartsWith(ResultViews.LocalZoningTitle, StringComparison.Ordinal)
                                          && (l.Contains("1 rule", StringComparison.Ordinal) || l.Contains("not checked yet", StringComparison.Ordinal)));
    }

    [Fact]
    public void The_stacks_fold_and_open_and_a_result_opens_where_it_is_listed()
    {
        var r = Mixed(4);
        var m = Model(r, DesignDevelopment);
        var folded = Layout(m);
        Assert.Equal(new DetailsEntry(CalmPane.DetailsKey, false), folded[^1]);
        // GOD-7: no topics anywhere in the calm list, open or folded: the results by code book
        Assert.DoesNotContain(folded, e => e is TopicEntry or TopicsStripEntry or DetailsTopEntry);
        Assert.DoesNotContain(Layout(m, AllOpen(m)), e => e is TopicEntry or TopicsStripEntry or PinnedFailsEntry);
        // the rules to check by hand: no button of their own, every one (zoning's h1, h3 too) under Architect review
        // (GOD-20: the section at the foot is gone); the tree under All still lists them
        Assert.Equal(["h0", "h1", "h2", "h3"], Shown(Layout(m, AllOpen(m)), RowStatus.ByHand).Order(StringComparer.Ordinal));
        var hand = Layout(m, AllOpen(m, PaneFilter.Review));
        Assert.Equal(["h0", "h1", "h2", "h3"], Shown(hand, RowStatus.ByHand).Order(StringComparer.Ordinal));
        Assert.Equal(["z1"], Shown(hand, RowStatus.Fail));
        // Details opened: its top only (the counts and the facts)
        var details = Layout(m, new HashSet<string> { CalmPane.DetailsKey });
        Assert.IsType<DetailsTopEntry>(details[^1]);
        // the way to any result, a fail too: its code book's (the tree's keys)
        foreach (var id in new[] { "z1", "s1", "h1" })
        {
            Assert.Equal(ResultViewList.PathTo(m.Views!, ResultsViewKind.ByCode, id), CalmPane.PathTo(m.Views!, id));
            Assert.NotEmpty(CalmPane.PathTo(m.Views!, id));
            Assert.Contains(Layout(m, CalmPane.PathTo(m.Views!, id).ToHashSet()).OfType<ListRowEntry>(), e => e.Row.Row.Id == id);
        }
    }

    // ---- GOD-7 (Ben, 2026-12-07): no phase, no topics view, the results by code book ----------------------------------

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("design_development")]
    [InlineData("v1;preset=schematic_design")]
    public void No_phase_is_asked_and_every_topic_is_always_on_whatever_the_project_kept(string? words)
    {
        Assert.False(CheckFirst.Asks(words));
        Assert.Same(CheckSetChoice.All, CheckFirst.Kept(words));
        var m = Model(Mixed(4), CheckFirst.Kept(words));
        Assert.True(m.Views!.Sets!.IsAll);
        // the code menu holds no phase and no pick that turns a topic off
        Assert.Equal([CodeMenu.AllWords], CodeMenu.Items(m.Views.Sets).Select(i => i.Words));
        // the one view with check sets is the calm list (By code is its code books)
        Assert.Equal([ResultsViewKind.Topics], ResultViewList.SwitchFor(true));
        Assert.Equal(ResultsViewKind.Topics, ResultViewList.Shown(ResultsViewKind.ByCode, true));
        // the Setup form stays in view while a check runs, on every tab
        Assert.Equal(SetupHolds.Form, CheckPreview.Holds(running: true, card: false, codesTab: false));
        Assert.Equal(SetupHolds.Form, CheckPreview.Holds(running: true, card: false, codesTab: true));
    }

    [Fact]
    public void The_code_books_are_listed_and_a_places_not_checked_lines_are_in_its_own_book_never_other_results()
    {
        JsonObject Placed(JsonObject item, string document)
        {
            item["in_code"] = new JsonObject { ["document"] = document, ["chapter"] = "325", ["chapter_title"] = "Zoning", ["section"] = "325-8" };
            return item;
        }
        var r = Answer("does_not_comply",
            In("zoning", UxAnswers.Item("gap.height_exceptions", "not_checked")), In("zoning", UxAnswers.Item("release.overlays", "not_checked")),
            In("zoning", Placed(UxAnswers.Item("f1", "does_not_comply"), "Ithaca City Code Chapter 325")),
            In("zoning", Placed(UxAnswers.Item("c0", "complies"), "Ithaca City Code Chapter 325")),
            In("escape_windows", Placed(UxAnswers.Item("c2", "complies"), "Building Code of New York State")));
        var m = Model(r, CheckSetChoice.All);
        var books = m.Views!.Code.Select(b => b.Title).ToList();
        Assert.DoesNotContain(ResultViews.Unplaced, books);
        var bookOf = CalmPane.BookOf(m.Views);
        Assert.Equal("Ithaca City Code Chapter 325", bookOf["gap.height_exceptions"]);
        Assert.Equal("Ithaca City Code Chapter 325", bookOf["release.overlays"]);
        // counted in the verdict (safety rule 1), each book one line, folded
        Assert.Equal("1 rule fails · 2 not checked yet", CalmPane.Verdict(m, At).Line);
        var layout = Layout(m, new HashSet<string>());
        Assert.Equal(books, layout.OfType<CodeNodeEntry>().Select(e => e.Node.Title));
        Assert.All(layout.OfType<CodeNodeEntry>(), e => Assert.Equal(0, e.Depth));
        // as a new check opens it, every book folded but the one with the fail, open down to it (the one tree: review
        // round 1 of GOD-7 opened every book; since 2026-12-14 only the fail's)
        var first = Layout(m);
        Assert.Equal(["f1"], Shown(first, RowStatus.Fail));
        Assert.All(first.OfType<CodeNodeEntry>().Where(e => e.Depth == 0), e => Assert.Equal(e.Node.Title == "Ithaca City Code Chapter 325", e.Open));
        // the way to a not-checked line: its book, then its chapter
        Assert.Equal(CalmPane.BookKey(books.IndexOf("Ithaca City Code Chapter 325")), CalmPane.PathTo(m.Views, "gap.height_exceptions")[0]);
    }

    [Fact]
    public void Topics_under_Details_say_what_is_left_never_a_pass_word()
    {
        var r = Mixed(4);
        var v = TopicView.Of(ResultViews.Build(r, CheckSetChoice.All))!;
        // every part of what is left, never only the first (review round 1: "1 to answer" over 200 rules in review)
        Assert.Equal("1 rule fails · 2 in review", v.Topics.Single(t => t.Set?.Key == "zoning").Left(false));
        Assert.Equal("1 to answer · 1 in review", v.Topics.Single(t => t.Set?.Key == "stairs_ramps_and_doors").Left(false));
        Assert.Equal("2 in review", v.Topics.Single(t => t.Set?.Key == "escape_windows").Left(false));
        var clear = TopicView.Of(ResultViews.Build(Answer("complies", In("zoning", UxAnswers.Item("c1", "complies"))), CheckSetChoice.All))!;
        Assert.Equal(TopicBox.NothingOpen, clear.Topics.Single(t => t.Set?.Key == "zoning").Left(false));
    }

    [Fact]
    public void The_checkers_does_not_comply_is_never_softened()
    {
        // review round 1: the checker says it fails though no result the pane lists does: still "Does not comply"
        var r = Answer("does_not_comply", In("zoning", UxAnswers.Item("c1", "complies")));
        var v = CalmPane.Verdict(Model(r, CheckSetChoice.All), At);
        Assert.Equal((CalmPane.DoesNotComply, CalmPane.CheckerFails, PanelStatus.Fails), (v.Title, v.Line, v.Status));
    }

    [Fact]
    public void The_badge_counts_what_the_verdict_counts_even_where_the_workers_groups_say_otherwise()
    {
        // review round 1 (safety rule 4, pinned so reverting the badge to its placed rows fails): a result in review the
        // worker grouped with what complies is counted in review by the verdict and by the badge alike
        var items = new[] { In("zoning", UxAnswers.Item("c1", "complies")), In("zoning", UxAnswers.Item("h1", "needs_review"), "confirm") };
        var r = UxAnswers.Parse(new JsonObject
        {
            ["view"] = new JsonObject
            {
                ["items"] = new JsonArray(items.Select(i => (JsonNode)i).ToArray()), ["summary"] = "s", ["state"] = "needs_review",
                ["groups"] = new JsonArray(UxAnswers.Group("complies", ["c1", "h1"])), ["check_sets"] = Catalog(),
            },
            ["report_error"] = null,
        });
        var m = Model(r, CheckSetChoice.All);
        Assert.Equal(1, m.Views!.Work.Review);
        var badge = RibbonBadge.Of(m, At);
        Assert.Equal((0, 1), (badge.Fails, badge.Review));
        Assert.Equal("1 rule for architect review", CalmPane.Verdict(m, At).Line);
    }

    /// <summary>The client-model eval of 2026-12-07: with Zoning off, zoning's own "not checked yet" lines stood under a
    /// visible "Other results". The checker now puts a place's lines of what it doesn't check yet in the place's topic
    /// (ui_data._check_set, pinned in test_ui_data.py), so with Zoning off they are under Details with Zoning, counted in the
    /// verdict all the same; a fail of Zoning's stays first, in the fails stack.</summary>
    [Fact]
    public void The_folds_at_the_lists_foot_are_never_called_details_beside_the_calm_details()
    {
        // live eval on the four-unit apartment (2026-12-07): "Details: phase, topics, counts, facts" and a second fold
        // called "Details" at the list's foot, two folds the architect couldn't tell apart
        Assert.False(DetailsEntry.HowCheckedWords.StartsWith("Details", StringComparison.Ordinal));
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsView.cs"), Encoding.UTF8);
        Assert.DoesNotContain("new FoldItem(this, \"Details\"", view);
        Assert.Contains("new FoldItem(this, DetailsEntry.HowCheckedWords", view);
    }

    [Fact]
    public void A_laws_own_lines_of_no_rule_are_in_its_book_and_the_pane_never_asks_a_phase_nor_leaves_the_calm_list()
    {
        // GOD-7: the interior drawing and which code governs (a law's own rows, no rule) are in the law's book, under
        // "About this check"; the zoning check's own lines of no law (the objects on the lot not included, live eval of
        // 2026-12-08) are in the zoning book, under "About this check", never a catch-all called Other results
        const string ZoningBook = "City of Ithaca Zoning Ordinance";
        JsonObject Zoned(JsonObject item)
        {
            item["rule"] = "rz";
            item["in_code"] = new JsonObject { ["document"] = ZoningBook, ["chapter"] = "325", ["chapter_title"] = "Zoning", ["section"] = "325-8" };
            return item;
        }
        static JsonObject Lost(JsonObject item)                  // a real zoning rule the contents give no place
        {
            item["rule"] = "rz-lost";
            return item;
        }
        IEnumerable<string> Rows(CodeNode n) => n.Rows.Select(r => r.Id).Concat(n.Children.SelectMany(Rows));
        JsonObject Law(JsonObject item, string? document)
        {
            item["law_key"] = "new_york/new_york_state_building";
            if (document is not null)
                item["in_code"] = new JsonObject { ["document"] = document, ["chapter"] = "10", ["chapter_title"] = "Means of Egress", ["section"] = "1006" };
            return item;
        }
        const string Bc = "2025 Building Code of New York State (BCNYS)";
        var r = Answer("needs_review",
            In(null, Law(UxAnswers.Item("egress.interior#1", "needs_review"), null)), In(null, Law(UxAnswers.Item("e1", "needs_review"), Bc)),
            In(null, Law(UxAnswers.Item("e2", "complies"), Bc)), In(null, UxAnswers.Item("scope.not_included", "needs_review")),
            In("zoning", UxAnswers.Item("release.overlays", "not_checked")), In("zoning", Lost(UxAnswers.Item("zr", "needs_review"))),
            In("zoning", Zoned(UxAnswers.Item("z1", "complies"))));
        var m = Model(r, CheckSetChoice.All);
        var bookOf = CalmPane.BookOf(m.Views!);
        Assert.Equal(Bc, bookOf["egress.interior#1"]);
        Assert.Equal(ZoningBook, bookOf["scope.not_included"]);
        Assert.DoesNotContain(ResultViews.Unplaced, bookOf.Values);
        // each moved line under its own heading, never under the first one's (the final pass's review round: the twelve-unit
        // answer's objects-not-included line came first and the seven not-checked gaps sat under About this check)
        var zoning = m.Views!.Code.Single(b => b.Title == ZoningBook).Children;
        Assert.Equal(["scope.not_included"], zoning.Where(c => c.Title == ResultViews.AboutTitle).SelectMany(Rows));
        Assert.Equal(["release.overlays"], zoning.Where(c => c.Title == ResultViews.NotCheckedYetTitle).SelectMany(Rows));
        Assert.Equal(["zr"], zoning.Where(c => c.Title == ResultViews.OtherRulesTitle).SelectMany(Rows));
        var bc = m.Views!.Code.Single(b => b.Title == Bc);
        Assert.Contains(bc.Children, c => c.Title == ResultViews.AboutTitle && c.Children.Any(x => x.Rows.Any(row => row.Id == "egress.interior#1")));
        // the pane: never the first-check card, whatever the caller says; a result's way found in By code opens in the
        // calm list itself (its tree under By code's keys), never By code's own view
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsView.cs"), Encoding.UTF8);
        Assert.Contains("content = content with { ChooseFirst = false };\n        NewCheck(content);", view.Replace("\r\n", "\n"), StringComparison.Ordinal);
        Assert.Contains("_view = Calm ? ResultsViewKind.Topics : to;", view, StringComparison.Ordinal);
    }

    [Fact]
    public void A_places_not_checked_lines_have_its_topic_and_are_counted()
    {
        var r = Answer("does_not_comply",
            In("zoning", UxAnswers.Item("gap.height_exceptions", "not_checked")), In("zoning", UxAnswers.Item("release.overlays", "not_checked")),
            In("zoning", UxAnswers.Item("f1", "does_not_comply")),
            In("stairs_ramps_and_doors", UxAnswers.Item("c1", "complies")), In("escape_windows", UxAnswers.Item("c2", "complies")));
        var m = Model(r, CheckSetChoice.All);
        var topics = TopicView.Of(m.Views!)!;
        // every line has its topic, Zoning's in Zoning
        Assert.DoesNotContain(topics.Topics, t => t.Set is null);
        // counted in the verdict (safety rule 1), and the fail first (safety rule 3)
        Assert.Equal(2, m.Views!.Work.NotChecked.Count);
        var v = CalmPane.Verdict(m, At);
        Assert.Equal((CalmPane.DoesNotComply, "1 rule fails · 2 not checked yet"), (v.Title, v.Line));
        Assert.Single(Shown(Layout(m), RowStatus.Fail));
    }

    [Fact]
    public void A_laws_waiting_line_with_the_workers_dash_for_a_rule_is_a_law_that_didnt_run()
    {
        // review round 3 of the calm exports: the worker's "—" is no rule, as the row's rule key and the workbook read it
        var waiting = UxAnswers.Item("egress.waiting", "not_checked");
        waiting["law_key"] = "egress";
        waiting["rule"] = "—";
        var r = Answer("needs_review", In(null, waiting), In("zoning", UxAnswers.Item("c1", "complies")));
        var m = Model(r, CheckSetChoice.All);
        Assert.Single(m.Views!.Work.LawsDown);
        Assert.Equal("1 law didn't run", CalmPane.Verdict(m, At).Line);
    }

    /// <summary>Review rounds 6 and 7 of GOD-28: a law that didn't run, in a book a filter hides, is said on its grey
    /// line as the verdict says it, never left out (no filter shows it).</summary>
    [Fact]
    public void A_law_that_didnt_run_is_said_on_its_hidden_books_grey_line()
    {
        const string Bc = "2025 Building Code of New York State (BCNYS)";
        JsonObject Law(JsonObject item, bool placed)
        {
            item["law_key"] = "new_york/new_york_state_building";
            if (placed)
                item["in_code"] = new JsonObject { ["document"] = Bc, ["chapter"] = "10", ["chapter_title"] = "Means of Egress", ["section"] = "1006" };
            return item;
        }
        var waiting = Law(UxAnswers.Item("egress.waiting", "not_checked"), false);
        waiting["rule"] = "—";
        var zoned = UxAnswers.Item("z1", "does_not_comply");
        zoned["in_code"] = new JsonObject { ["document"] = "City of Ithaca Zoning Ordinance", ["chapter"] = "325", ["chapter_title"] = "Zoning", ["section"] = "325-8" };
        var r = Answer("does_not_comply", In(null, waiting), In(null, Law(UxAnswers.Item("e2", "complies"), true)), In("zoning", zoned));
        var m = Model(r, CheckSetChoice.All);
        Assert.Single(m.Views!.Work.LawsDown);
        Assert.Contains("1 law didn't run", CalmPane.Verdict(m, At).Line, StringComparison.Ordinal);
        var fail = new HashSet<string>();
        PaneTree.Choose(fail, PaneFilter.Fail);
        var line = Assert.Single(CalmPane.Layout(m.Views!, ResultList.Place(m), fail, null, null, false)!.OfType<HiddenBookEntry>());
        Assert.Equal("BCNYS: no fails · 1 rule under other filters · 1 law didn't run", line.Words);
    }

    /// <summary>GOD-213 (#657's live check: "– Hidden  gov.ny.building.2025.pdf: not checked" while the law re-validated):
    /// a book whose law didn't run and holds nothing checked is said "Not checked" with why, by its own name, under a
    /// filter; never "Hidden" (nothing of it is hidden), its spoken line never "Hidden by the filter".</summary>
    [Theory]
    [InlineData("down", "its rules are being re-validated, run the check again in a few minutes")]
    [InlineData("waiting", "no rooms drawn yet")]
    [InlineData(null, CodeBookRun.RulesNotUsed)]
    public void A_book_whose_law_didnt_run_is_said_not_checked_with_why_never_hidden(string? field, string why)
    {
        const string Bc = "2025 Building Code of New York State (BCNYS)";
        var rules = UxAnswers.Item("egress.rules", "needs_review");
        rules["law_key"] = "new_york/new_york_state_building";
        rules["rule"] = null;
        if (field is not null)
            rules[field] = why;
        var zoned = UxAnswers.Item("z1", "does_not_comply");
        zoned["in_code"] = new JsonObject { ["document"] = "City of Ithaca Zoning Ordinance", ["chapter"] = "325", ["chapter_title"] = "Zoning", ["section"] = "325-8" };
        var items = new[] { In(null, rules), In("zoning", zoned) };
        var r = UxAnswers.Parse(new JsonObject
        {
            ["view"] = new JsonObject
            {
                ["items"] = new JsonArray(items.Select(i => (JsonNode)i).ToArray()), ["summary"] = "s", ["state"] = "does_not_comply",
                ["groups"] = new JsonArray(UxAnswers.Group("fails", ["z1"]), UxAnswers.Group("review", ["egress.rules"])), ["check_sets"] = Catalog(),
                ["contents"] = new JsonArray(new JsonObject { ["key"] = "new_york/new_york_state_building", ["document"] = Bc,
                                                              ["file"] = "gov.ny.building.2025.pdf", ["chapters"] = new JsonArray() }),
            },
            ["report_error"] = null,
        });
        var m = Model(r, CheckSetChoice.All);
        Assert.Equal(why, Assert.Single(m.Views!.Work.LawsDownWhy).Value);
        var fail = new HashSet<string>();
        PaneTree.Choose(fail, PaneFilter.Fail);
        var line = Assert.Single(CalmPane.Layout(m.Views!, ResultList.Place(m), fail, null, null, false)!.OfType<HiddenBookEntry>());
        Assert.True(line.LawDown);
        Assert.Equal("BCNYS", line.Book);
        Assert.Equal($"BCNYS: not checked · {why}", line.Words);
        Assert.Equal(line.Words, ResultViewList.Spoken(line));
        Assert.Equal($"BCNYS · {why}", FailLetter.DrawnWords(line));       // beside its "Not checked" chip
        // its chip says not checked, as its words, and no filter counts its rules (GOD-121 merged with GOD-213): the row
        // and the buttons say the same; under each filter it is one law-down line, never "Hidden by this filter"
        Assert.Equal(PaneTree.NotCheckedMark + " " + FailLetter.NotCheckedChip, FailLetter.Chip(line));
        var buttons = PaneTree.Buttons(m.Views!.Work);
        Assert.Equal(1, PaneTree.FilterCount(PaneFilter.Fail, buttons));               // z1 alone
        foreach (var f in new[] { PaneFilter.NeedsInput, PaneFilter.Review, PaneFilter.Pass })
        {
            Assert.Equal(0, PaneTree.FilterCount(f, buttons));
            var chosen = new HashSet<string>();
            PaneTree.Choose(chosen, f);
            var under = CalmPane.Layout(m.Views!, ResultList.Place(m), chosen, null, null, false)!.OfType<HiddenBookEntry>()
                .Single(e => e.Book == "BCNYS");
            Assert.True(under.LawDown);
            Assert.Equal(PaneTree.NotCheckedMark + " " + FailLetter.NotCheckedChip, FailLetter.Chip(under));
        }
    }

    /// <summary>GOD-109, Revit check of #626: with zoning off, a filter that shows nothing of zoning says its one plain
    /// line, "Zoning: not checked for now (review it against the local code)", never "~ Hidden   Zoning: not checked".</summary>
    [Fact]
    public void Zoning_off_is_one_plain_line_under_a_filter_never_a_hidden_book()
    {
        var fail = new HashSet<string>();
        PaneTree.Choose(fail, PaneFilter.Fail);
        HiddenBookEntry Line()
        {
            var bc = UxAnswers.Item("e1", "does_not_comply");
            bc["law_key"] = "new_york/new_york_state_building";
            bc["in_code"] = new JsonObject { ["document"] = "2025 Building Code of New York State (BCNYS)", ["chapter"] = "10", ["chapter_title"] = "Means of Egress", ["section"] = "1006" };
            var zoning = UxAnswers.Item("code_books.zoning", "not_checked");
            zoning["code_not_checked"] = true;
            zoning["name"] = "Zoning: not checked";
            var m = Model(Answer("does_not_comply", In(null, bc), In("zoning", zoning)), CheckSetChoice.All);
            return Assert.Single(CalmPane.Layout(m.Views!, ResultList.Place(m), fail, null, null, false)!.OfType<HiddenBookEntry>());
        }
        using (ZoningSwitch.Scoped(false))
        {
            var off = Line();
            Assert.True(off.ZoningOff);
            Assert.Equal(ZoningSwitch.NotCheckedLine, off.Words);
            Assert.Equal(ZoningSwitch.NotCheckedLine, ResultViewList.Spoken(off));
        }
        Assert.False(Line().ZoningOff);                    // zoning on: the book's grey "Hidden" line, as before
    }

    [Fact]
    public void An_older_checker_with_no_asks_says_need_review_never_wait_on_you()
    {
        var r = Answer("needs_review", In("zoning", UxAnswers.Item("x1", "needs_review")), In("zoning", UxAnswers.Item("x2", "needs_review")));
        // (GOD-121: its rules are Architect review's, as its button says)
        Assert.Equal("2 rules for architect review", CalmPane.Verdict(Model(r, CheckSetChoice.All), At).Line);
    }

    // ---- safety rule 4 and the real answer ---------------------------------------------------------------------------

    private static readonly string Apartment = Path.Combine(UxAnswers.Here, "answers", "four_unit_apartment_check_answer.json");

    [Fact]
    public void On_the_apartment_the_verdict_counts_every_rule_as_the_badge_and_the_answer_do()
    {
        var node = JsonNode.Parse(File.ReadAllText(Apartment, Encoding.UTF8))!["result"]!.AsObject();
        var r = UxAnswers.Parse(node);
        // counted independently from the answer's own items: each rule (its rule, else its id) at its worst verdict
        var items = node["view"]!["items"]!.AsArray().Select(i => i!.AsObject()).ToList();
        static int Rank(string s) => s switch { "does_not_comply" => 0, "needs_review" or "not_checked" => 1, _ => 2 };
        var worst = items.GroupBy(i => (string?)i["rule"] ?? (string)i["id"]!).ToDictionary(g => g.Key, g => g.Min(i => Rank((string)i["status"]!)));
        var fails = worst.Count(w => w.Value == 0);
        var open = worst.Count(w => w.Value == 1);
        var cat = CheckSetCatalog.Of(r.Raw)!;
        foreach (var choice in new[] { CheckSetChoice.All }.Concat(cat.Presets.Select(p => CheckSetChoice.All.Pick(p.Key))))
        {
            var m = Model(r, choice);
            var work = m.Views!.Work;
            Assert.Equal(fails, work.Fails.Count);
            Assert.Equal(open, work.Review);
            var badge = RibbonBadge.Of(m, At);
            Assert.Equal(fails, badge.Fails);
            Assert.Equal(open, badge.Review);
            // the verdict's line says every open part, the check-by-hand count among them
            var v = CalmPane.Verdict(m, At);
            Assert.Equal(fails > 0 ? CalmPane.DoesNotComply : CalmPane.NeedsReview, v.Title);
            if (work.ByHand.Count > 0)
                Assert.Contains($"{work.ByHand.Count} for architect review", v.Line, StringComparison.Ordinal);
            NoPassWordAnywhere(m);
        }
        // the badge counts the same without the views' choice (the ribbon's model)
        var plain = RibbonBadge.Of(UxAnswers.Model(r), At);
        Assert.Equal((fails, open), (plain.Fails, plain.Review));
    }
}
