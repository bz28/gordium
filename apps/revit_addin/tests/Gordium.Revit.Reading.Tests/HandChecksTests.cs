using System.Text;
using System.Text.Json.Nodes;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>"Done, I checked it" on the Check-by-hand rows (Ben, 2026-12-14: PR 2 of the one-tree pane; HandChecks). Its
/// four rules, each pinned here: a tick never makes a row pass; the verdict says Complies only with nothing failing,
/// nothing waiting on you and every rule to check by hand ticked, and then says the hand checks are the architect's own;
/// the counts stay one set (the pane's "left" plus "done" is the by-hand count the badge, the Summary and Excel say); a
/// tick on one result never ticks another.</summary>
public sealed class HandChecksTests
{
    private static readonly DateTime At = new(2026, 12, 14, 9, 0, 0);
    private const string Bc = "2025 Building Code of New York State";

    private static JsonObject In(string chapter, string rule, JsonObject item, string? ask = null)
    {
        item["rule"] = rule;
        item["check_set"] = "egress";
        item["in_code"] = new JsonObject { ["document"] = Bc, ["chapter"] = chapter, ["chapter_title"] = "Chapter " + chapter };
        if (ask == "q")
            item["asks"] = new JsonArray(new JsonObject
            {
                ["kind"] = "mark", ["key"] = "field:building.q", ["headline"] = "Does the front door swing out?", ["why"] = "w",
                ["elements"] = new JsonArray(), ["field"] = "building.q",
            });
        else if (ask == "confirm")
            item["asks"] = new JsonArray(new JsonObject
            {
                ["kind"] = "confirm", ["key"] = "confirm:" + item["id"], ["headline"] = "Confirm " + item["id"], ["why"] = "w",
                ["elements"] = new JsonArray(),
            });
        return item;
    }

    private static CheckResult Answer(string state, params JsonObject[] items) => Answer(state, null, items);

    /// <summary>An answer with the laws it lists (view.sections: key and state each), or none.</summary>
    private static CheckResult Answer(string state, (string Key, string State)[]? laws, params JsonObject[] items)
    {
        var groups = items.GroupBy(i => (string)i["status"]! switch { "does_not_comply" => "fails", "complies" or "not_applicable" or "met_as_stated" => "complies", _ => "review" })
                          .Select(g => UxAnswers.Group(g.Key, [.. g.Select(i => (string)i["id"]!)])).ToArray();
        return UxAnswers.Parse(new JsonObject
        {
            ["view"] = new JsonObject
            {
                ["items"] = new JsonArray(items.Select(i => (JsonNode)i).ToArray()), ["summary"] = "s", ["state"] = state,
                ["groups"] = new JsonArray(groups.Select(g => (JsonNode)g).ToArray()),
                ["check_sets"] = new JsonObject
                {
                    ["sets"] = new JsonArray(new JsonObject { ["key"] = "egress", ["name"] = "Egress", ["covers"] = "Egress." }),
                    ["presets"] = new JsonArray(),
                },
                ["sections"] = laws is null ? null : new JsonArray(laws.Select(l => (JsonNode)new JsonObject
                {
                    ["key"] = l.Key, ["title"] = l.Key, ["state"] = l.State, ["summary"] = "s",
                }).ToArray()),
            },
            ["report_error"] = null,
        });
    }

    private static ResultModel Model(CheckResult r) => UxAnswers.Model(r) with { Views = ResultViews.Build(r, CheckSetChoice.All) };

    /// <summary>A rule that passes (W); a lock to check by hand at two doors (L: two places); a handrail to check by hand
    /// at one (H); and, with <paramref name="question"/>, a question (S); with <paramref name="fail"/>, a door too low (D).</summary>
    private static ResultModel Small(bool question = false, bool fail = false, string state = "needs_review")
    {
        var items = new List<JsonObject>
        {
            In("10", "W", UxAnswers.Item("general.w@-/d1", "complies", "Front door clear width", proposed: "34 in", required: "32 in")),
            In("10", "L", UxAnswers.Item("general.l@-/d1", "needs_review", "Locks and latches · Front door", quote: "readily openable from the egress side"), "confirm"),
            In("10", "L", UxAnswers.Item("general.l@-/d2", "needs_review", "Locks and latches · Back door", quote: "readily openable from the egress side"), "confirm"),
            In("11", "H", UxAnswers.Item("general.h@-/s1", "needs_review", "Handrail grip size", quote: "not less than 1-1/4 inches"), "confirm"),
        };
        if (question)
            items.Add(In("10", "S", UxAnswers.Item("general.s@-/d1", "needs_review", "Door swing"), "q"));
        if (fail)
            items.Add(In("10", "D", UxAnswers.Item("general.d@-/d1", "does_not_comply", "Front door clear height", proposed: "74 in", required: "80 in")));
        return Model(Answer(fail ? "does_not_comply" : state, [.. items]));
    }

    private static IEnumerable<ResultRow> RowsUnder(CodeNode n) => n.Rows.Concat(n.Children.SelectMany(RowsUnder));

    private static ResultRow Row(ResultModel m, string id) => m.Views!.Code.SelectMany(RowsUnder).First(r => r.Id == id);

    /// <summary>Every result that offers the tick, ticked.</summary>
    internal static HandChecks TickAll(ResultViewsModel views)
    {
        var tally = PaneTree.Count(views);
        var checks = HandChecks.None;
        foreach (var r in views.Code.SelectMany(RowsUnder))
            if (tally.Marks.TryGetValue(r.Id, out var mark) && HandChecks.Offered(r, mark, views.Work))
                checks = checks.With(r, true);
        return checks;
    }

    private static IReadOnlyList<ListEntry> Layout(ResultModel m, HandChecks? checks, PaneFilter filter = PaneFilter.All)
    {
        var open = new HashSet<string>();
        PaneTree.Choose(open, filter);
        for (var i = 0; i < 8; i++)
            foreach (var e in CalmPane.Layout(m.Views!, ResultList.Place(m), open, null, null, false, null, null, checks)!)
                if (e is CodeNodeEntry or RuleLineEntry && ResultViewList.KeyToggles(e, "Right") is { } k)
                    open.Add(k);
        return CalmPane.Layout(m.Views!, ResultList.Place(m), open, null, null, false, null, null, checks)!;
    }

    // ---- rule 1: a tick never makes a row pass -------------------------------------------------------------------

    [Fact]
    public void A_ticked_row_stays_check_by_hand_and_the_pass_count_never_moves()
    {
        var m = Small();
        var all = TickAll(m.Views!);
        Assert.Equal(3, all.Keys.Count);                                      // L at two doors, H at one
        var before = PaneTree.Count(m.Views!);
        var after = PaneTree.Count(m.Views!, all);
        foreach (var (id, mark) in after.Marks)
        {
            Assert.Equal(before.Marks[id].Status, mark.Status);               // the status is never the tick's
            if (mark.Done == true)
                Assert.Equal(RowStatus.ByHand, mark.Status);
        }
        Assert.Equal(before.Total.Pass, after.Total.Pass);
        Assert.Equal(1, after.Total.Pass);
        // drawn: each ticked row says "✎ Check by hand" and is offered the tick, never "✓ Pass"
        var rows = Layout(m, all).OfType<ListRowEntry>().ToList();
        Assert.Equal(3, rows.Count(r => r.Mark?.Done == true));
        foreach (var r in rows.Where(r => r.Mark?.Done == true))
        {
            Assert.Equal("✎ Check by hand", PaneTree.StatusText(r.Mark!, stale: false));
            Assert.StartsWith("Check by hand, done: you checked it: ", PaneTree.RowName(r.Mark!, false, r.Row.Row.Name), StringComparison.Ordinal);
        }
        // the Pass filter shows no ticked row
        Assert.DoesNotContain(Layout(m, all, PaneFilter.Pass).OfType<ListRowEntry>(), r => r.Mark?.Done == true);
        // a row that passes, fails or waits on you is never offered the tick
        var withMore = Small(question: true, fail: true);
        var t = PaneTree.Count(withMore.Views!, TickAll(withMore.Views!));
        foreach (var id in new[] { "general.w@-/d1", "general.d@-/d1", "general.s@-/d1" })
            Assert.Null(t.Marks[id].Done);
    }

    // ---- rule 2: the verdict ------------------------------------------------------------------------------------

    [Fact]
    public void The_verdict_says_complies_only_once_every_hand_check_is_ticked_and_nothing_else_is_open()
    {
        var m = Small();
        // no ticks: as before
        var none = CalmPane.Verdict(m, At);
        Assert.Equal((CalmPane.NeedsReview, "2 rules to check by hand"), (none.Title, none.Line));
        Assert.Equal(none, CalmPane.Verdict(m, At, HandChecks.None));
        // one rule of two done (H): still needs review, one left
        var h = HandChecks.None.With(Row(m, "general.h@-/s1"), true);
        Assert.Equal((CalmPane.NeedsReview, "1 rule left to check by hand (1 done)"), (CalmPane.Verdict(m, At, h).Title, CalmPane.Verdict(m, At, h).Line));
        // L ticked at one door of two: L is not done
        var half = h.With(Row(m, "general.l@-/d1"), true);
        Assert.Equal(CalmPane.NeedsReview, CalmPane.Verdict(m, At, half).Title);
        Assert.Equal(new[] { "H" }, HandChecks.DoneRules(m.Views!.Work, half));
        // every one ticked: complies, said as the architect's own checks
        var all = TickAll(m.Views!);
        var v = CalmPane.Verdict(m, At, all);
        Assert.Equal(CalmPane.ComplyByHandTitle, v.Title);
        Assert.Equal(PanelStatus.Complies, v.Status);
        Assert.Equal("1 rule complies · 2 rules you checked by hand. Those 2 are your own checks: Gordium didn't decide them. " +
                     "The Summary, Excel and the ribbon badge still list them to check by hand. " + CalmPane.ComplyCaveat, v.Line);
        Assert.NotEqual(CalmPane.ComplyTitle, v.Title);                          // never the plain "Complies" of Gordium's own
        // what the Summary, Excel and the badge say never takes the ticks: still needs review
        Assert.Equal(CalmPane.NeedsReview, CalmPane.Verdict(m, At).Title);
        Assert.DoesNotContain(CalmPane.ComplyByHandTitle, ComplianceSummary.Html(m, "p", At, At), StringComparison.Ordinal);
    }

    [Fact]
    public void Every_hand_check_ticked_never_says_complies_while_anything_else_is_open()
    {
        // a question waiting on you
        var q = Small(question: true);
        Assert.Equal(CalmPane.NeedsReview, CalmPane.Verdict(q, At, TickAll(q.Views!)).Title);
        Assert.Equal("1 rule waits on you · 2 checked by hand: all done", CalmPane.Verdict(q, At, TickAll(q.Views!)).Line);
        // a fail
        var f = Small(fail: true);
        Assert.Equal(CalmPane.DoesNotComply, CalmPane.Verdict(f, At, TickAll(f.Views!)).Title);
        // the checker's own "does not comply", with no row failing
        var dnc = Small(state: "does_not_comply");
        Assert.Equal(CalmPane.DoesNotComply, CalmPane.Verdict(dnc, At, TickAll(dnc.Views!)).Title);
        // ... said as the checker's own, never as "all done" (review round 2)
        Assert.Equal(CalmPane.CheckerFails, CalmPane.Verdict(dnc, At, TickAll(dnc.Views!)).Line);
        // stale: the model changed since the check
        var m = Small();
        var stale = ResultRows.Stale(m, At);
        Assert.DoesNotContain("Complies", CalmPane.Verdict(stale, At, TickAll(m.Views!)).Title, StringComparison.Ordinal);
        // a check of zoning only (part of the code)
        var r = Answer("needs_review", In("10", "W", UxAnswers.Item("general.w@-/d1", "complies", "W")),
                       In("10", "H", UxAnswers.Item("general.h@-/s1", "needs_review", "H"), "confirm"));
        var part = UxAnswers.Model(r) with { Views = ResultViews.Build(r, CheckSetChoice.Read("off=egress")) };
        Assert.False(part.Views!.Sets!.IsAll);
        Assert.NotEqual(CalmPane.ComplyByHandTitle, CalmPane.Verdict(part, At, TickAll(part.Views!)).Title);
        // a use detail still to answer, to check by hand and ticked: the checker's "needs review" is never settled by a
        // tick (review round 1: the test a check said to comply is put through, Gordium.Worker's CheckComplies)
        var useItem = UxAnswers.Item("general.u@-/r1", "needs_review", "Use detail: is the attic a habitable space?");
        useItem["use_detail"] = true;
        var use = Model(Answer("needs_review", In("10", "W", UxAnswers.Item("general.w@-/d1", "complies", "W")), In("10", "U", useItem, "confirm")));
        Assert.Contains("U", use.Views!.Work.ByHand);
        Assert.Equal(new[] { "U" }, HandChecks.DoneRules(use.Views.Work, TickAll(use.Views)));
        Assert.Equal(CalmPane.NeedsReview, CalmPane.Verdict(use, At, TickAll(use.Views)).Title);
        // a status word the add-in doesn't know (read as needs review, offered the tick): never settled by a tick
        var odd = Model(Answer("needs_review", In("10", "W", UxAnswers.Item("general.w@-/d1", "complies", "W")),
                               In("11", "H", UxAnswers.Item("general.h@-/s1", "needs_review", "H"), "confirm"),
                               In("11", "X", UxAnswers.Item("general.x@-/s1", "deferred_by_city", "X"), "confirm")));
        Assert.Equal(new[] { "H", "X" }, HandChecks.DoneRules(odd.Views!.Work, TickAll(odd.Views)).Order(StringComparer.Ordinal));
        Assert.Equal(CalmPane.NeedsReview, CalmPane.Verdict(odd, At, TickAll(odd.Views)).Title);
        // a law whose rows all don't apply holds the checker at "needs review" (present.state counts nothing in it): a tick
        // on another law's rule never settles it (review round 1); the same answer without that law does
        JsonObject Of(string law, JsonObject item) { item["law_key"] = law; return item; }
        CheckResult Laws(bool empty, bool listed = true)
        {
            var items = new List<JsonObject>
            {
                Of("a", In("10", "W", UxAnswers.Item("general.w@-/d1", "complies", "W"))),
                Of("a", In("11", "H", UxAnswers.Item("general.h@-/s1", "needs_review", "H"), "confirm")),
            };
            var laws = new List<(string, string)> { ("a", "needs_review") };
            if (empty)
            {
                items.Add(Of("b", In("12", "N", UxAnswers.Item("general.n@-/x", "not_applicable", "N", reason: "No fire escapes"))));
                laws.Add(("b", "needs_review"));
            }
            return Answer("needs_review", listed ? [.. laws] : null, [.. items]);
        }
        var emptyLaw = Model(Laws(empty: true));
        Assert.Equal(CalmPane.NeedsReview, CalmPane.Verdict(emptyLaw, At, TickAll(emptyLaw.Views!)).Title);
        var oneLaw = Model(Laws(empty: false));
        Assert.Equal(CalmPane.ComplyByHandTitle, CalmPane.Verdict(oneLaw, At, TickAll(oneLaw.Views!)).Title);
        // the same with no laws listed (an answer without view.sections): the law with nothing counted still holds it
        var emptyUnlisted = Model(Laws(empty: true, listed: false));
        Assert.Equal(CalmPane.NeedsReview, CalmPane.Verdict(emptyUnlisted, At, TickAll(emptyUnlisted.Views!)).Title);
        var oneUnlisted = Model(Laws(empty: false, listed: false));
        Assert.Equal(CalmPane.ComplyByHandTitle, CalmPane.Verdict(oneUnlisted, At, TickAll(oneUnlisted.Views!)).Title);
        // zoning's rows carry no law_key: the checker lists them as the law "zoning" (review round 2: every real zoning and
        // egress answer was never settled); zoning with no row counted holds it
        CheckResult WithZoning(bool zoningCounts)
        {
            var zoning = UxAnswers.Item("R-1b.height", zoningCounts ? "complies" : "not_applicable", "Height", reason: "No height limit here");
            zoning["group"] = "building";
            return Answer("needs_review", [("zoning", zoningCounts ? "complies" : "needs_review"), ("a", "needs_review")],
                          zoning, Of("a", In("10", "W", UxAnswers.Item("general.w@-/d1", "complies", "W"))),
                          Of("a", In("11", "H", UxAnswers.Item("general.h@-/s1", "needs_review", "H"), "confirm")));
        }
        var both = Model(WithZoning(zoningCounts: true));
        Assert.Equal(CalmPane.ComplyByHandTitle, CalmPane.Verdict(both, At, TickAll(both.Views!)).Title);
        var zoningEmpty = Model(WithZoning(zoningCounts: false));
        Assert.Equal(CalmPane.NeedsReview, CalmPane.Verdict(zoningEmpty, At, TickAll(zoningEmpty.Views!)).Title);
        // a row of a law the answer doesn't list: never settled
        var unlisted = Model(Answer("needs_review", [("a", "needs_review")], Of("a", In("10", "W", UxAnswers.Item("general.w@-/d1", "complies", "W"))),
                                    Of("a", In("11", "H", UxAnswers.Item("general.h@-/s1", "needs_review", "H"), "confirm")),
                                    Of("c", In("12", "C", UxAnswers.Item("general.c@-/x", "complies", "C")))));
        Assert.Equal(CalmPane.NeedsReview, CalmPane.Verdict(unlisted, At, TickAll(unlisted.Views!)).Title);
        // nothing that complies: never complies on ticks alone
        var onlyHand = Model(Answer("needs_review", In("11", "H", UxAnswers.Item("general.h@-/s1", "needs_review", "H"), "confirm")));
        Assert.Equal(CalmPane.NeedsReview, CalmPane.Verdict(onlyHand, At, TickAll(onlyHand.Views!)).Title);
    }

    [Fact]
    public void A_rule_to_check_by_hand_with_a_place_not_checked_yet_can_be_ticked_done_but_never_settles_the_verdict()
    {
        // review round 1: its place not checked yet offered no tick, so the rule could never be done
        var m = Model(Answer("needs_review",
            In("10", "W", UxAnswers.Item("general.w@-/d1", "complies", "W")),
            In("11", "H", UxAnswers.Item("general.h@-/s1", "needs_review", "Handrail grip size · Stair 1"), "confirm"),
            In("11", "H", UxAnswers.Item("general.h@-/s2", "not_checked", "Handrail grip size · Stair 2"))));
        Assert.Contains("H", m.Views!.Work.ByHand);
        var all = TickAll(m.Views);
        Assert.Equal(2, all.Keys.Count);
        Assert.Equal(new[] { "H" }, HandChecks.DoneRules(m.Views.Work, all));
        var marks = PaneTree.Count(m.Views, all).Marks;
        Assert.Equal(RowStatus.NotChecked, marks["general.h@-/s2"].Status);        // still not checked: never a pass
        Assert.True(marks["general.h@-/s2"].Done);
        Assert.DoesNotContain("Complies", CalmPane.Verdict(m, At, all).Title, StringComparison.Ordinal);
    }

    // ---- rule 3: one set of counts ---------------------------------------------------------------------------------

    /// <summary>With <paramref name="checks"/>: the buttons, books, chapters and sections still add up; each says the rules
    /// left and done, left + done being the by-hand count the verdict says without ticks (the Summary's and Excel's), and
    /// the badge never moves.</summary>
    internal static void AssertTickedAddsUp(ResultModel m, HandChecks checks)
    {
        var views = m.Views!;
        var work = views.Work;
        var done = HandChecks.DoneRules(work, checks);
        var tally = PaneTree.Count(views, checks);
        var buttons = PaneTree.Buttons(work, done);
        Assert.Equal(buttons, tally.Total);
        Assert.Equal(buttons.Done, views.Code.Sum(b => tally.Counts[b].Done));
        Assert.Equal(done.Count, buttons.Done);
        Assert.True(buttons.Done <= buttons.ByHand);
        // the by-hand count is as before, the ticks said apart
        var plain = PaneTree.Count(views);
        Assert.Equal(plain.Total with { Done = buttons.Done }, tally.Total);
        foreach (var (node, c) in plain.Counts)
        {
            Assert.Equal(c.ByHand, tally.Counts[node].ByHand);
            Assert.True(tally.Counts[node].Done <= c.ByHand);
        }
        Assert.Equal(buttons.ByHand, buttons.ByHandLeft + buttons.Done);
        // the Summary's and Excel's count (the verdict without ticks) is left + done (the badge never reads the ticks:
        // The_ticks_are_never_a_fact_for_the_checker_never_make_the_results_stale_and_never_print)
        int Said(string line, string words) => System.Text.RegularExpressions.Regex.Match(line, @"(\d+) (?:rules? )?" + words) is { Success: true } x
            ? int.Parse(x.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
        var printed = CalmPane.Verdict(m, At);
        var pane = CalmPane.Verdict(m, At, checks);
        Assert.Equal(work.ByHand.Count, Said(printed.Line, "to check by hand"));
        if (buttons.Done > 0 && buttons.ByHandLeft > 0)
            Assert.Equal((buttons.ByHandLeft, buttons.Done), (Said(pane.Line, "left to check by hand"),
                int.Parse(System.Text.RegularExpressions.Regex.Match(pane.Line, @"left to check by hand \((\d+) done\)").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)));
        // never complies while anything but a ticked hand check is open
        if (work.Open - buttons.Done > 0)
            Assert.DoesNotContain("Complies", pane.Title, StringComparison.Ordinal);
    }

    [Fact]
    public void The_buttons_and_every_line_say_the_rules_left_and_done_adding_up_to_the_by_hand_count()
    {
        var m = Small(question: true);
        var h = HandChecks.None.With(Row(m, "general.h@-/s1"), true);
        var tally = PaneTree.Count(m.Views!, h);
        Assert.Equal(new StatusCounts(0, 1, 2, 1) { Done = 1 }, tally.Total);
        Assert.Equal(["✕ Fail 0", "? Needs you 1", "✎ Check by hand 1 left · 1 done", "✓ Pass 1", "All"],
                     PaneTree.Filters.Select(f => PaneTree.ChipWords(f, tally.Total)));
        var bc = m.Views!.Code.Single();
        Assert.Equal("? 1 · ✎ 1 left · 1 done · ✓ 1", tally.Counts[bc].Short);
        Assert.Equal("1 needs you, 1 left to check by hand, 1 done, 1 passes", tally.Counts[bc].Spoken);
        // chapter 11 holds H alone: nothing left there
        Assert.Equal("✎ 0 left · 1 done", tally.Counts[bc.Children.Single(c => c.Number == "11")].Short);
        // the filter bar the pane draws says the same
        Assert.Equal(tally.Total, Assert.IsType<FilterBarEntry>(Layout(m, h)[0]).Counts);
        // no tick: the words as before
        Assert.Equal("✎ Check by hand 2", PaneTree.ChipWords(PaneFilter.ByHand, PaneTree.Count(m.Views!).Total));
        AssertTickedAddsUp(m, h);
        AssertTickedAddsUp(m, TickAll(m.Views!));
        PaneTreeTests.AssertAddsUp(m);
    }

    [Fact]
    public void On_the_real_answers_every_tick_keeps_the_counts_one_set_and_no_row_passes()
    {
        var files = new[] { "four_unit_apartment_check_answer.json", "children_odyssey_check_answer.json", "ithaca_106_house_check_answer.json" }
            .Where(f => File.Exists(Path.Combine(UxAnswers.Here, "answers", f))).ToList();
        var said = 0;
        foreach (var file in files)
        {
            var r = UxAnswers.Parse(JsonNode.Parse(File.ReadAllText(Path.Combine(UxAnswers.Here, "answers", file), Encoding.UTF8))!["result"]!.AsObject());
            if (CheckSetCatalog.Of(r.Raw) is null)
                continue;
            var m = Model(r);
            var all = TickAll(m.Views!);
            var before = PaneTree.Count(m.Views!);
            var after = PaneTree.Count(m.Views!, all);
            Assert.Equal(before.Total.Pass, after.Total.Pass);
            Assert.All(after.Marks, x => Assert.Equal(before.Marks[x.Key].Status, x.Value.Status));
            // every result's fingerprint is its own: no two results of an answer share one
            var rows = m.Views!.Code.SelectMany(RowsUnder).DistinctBy(x => x.Id).ToList();
            Assert.Equal(rows.Count, rows.Select(HandChecks.KeyOf).Distinct().Count());
            AssertTickedAddsUp(m, all);
            if (m.Views.Work.ByHand.Count > 0)
            {
                said++;
                Assert.True(HandChecks.DoneRules(m.Views.Work, all).Count > 0, file);
                // half of them ticked
                var half = HandChecks.None;
                foreach (var k in rows.Where(x => all.Has(x)).Where((_, i) => i % 2 == 0))
                    half = half.With(k, true);
                AssertTickedAddsUp(m, half);
            }
        }
        Assert.True(said > 0, "no real answer with rules to check by hand was read");
    }

    // ---- rule 4: a tick on one result never ticks another ---------------------------------------------------------

    [Fact]
    public void A_tick_on_one_result_never_ticks_another_and_drops_when_the_result_changes()
    {
        var m = Small();
        var d1 = Row(m, "general.l@-/d1");
        var d2 = Row(m, "general.l@-/d2");
        var h = Row(m, "general.h@-/s1");
        var one = HandChecks.None.With(d1, true);
        Assert.True(one.Has(d1));
        Assert.False(one.Has(d2));                                   // the same rule at another door
        Assert.False(one.Has(h));                                    // another rule
        Assert.Single(one.Keys);
        // the same place, another rule; the same rule, its words changed: never ticked
        Assert.False(one.Has(d1 with { Rule = "general.other" }));
        Assert.False(one.Has(d1 with { Name = "Locks and latches · Side door" }));
        Assert.False(one.Has(d1 with { Reason = "another reason" }));
        Assert.False(one.Has(d1 with { Section = "R311.2" }));
        Assert.False(one.Has(d1 with { Quotes = [new LawQuote("other words", null)] }));
        Assert.False(one.Has(d1 with { Id = "general.l@-/d3" }));
        Assert.False(one.Has(d1 with { Figures = "34 in measured, ≥ 32 in allowed" }));
        Assert.False(one.Has(d1 with { VerdictWords = "Does not comply" }));
        // its elements: one added (a porch) or taken away, never ticked; the same elements in another order, still ticked
        // (review round 3: a zoning row's id has no part, its elements alone said what it was about)
        var withPorch = d1 with { Elements = [.. d1.Elements, "porch-uid"] };
        Assert.False(one.Has(withPorch));
        var both = HandChecks.None.With(withPorch with { Elements = ["porch-uid", "a-uid"] }, true);
        Assert.True(both.Has(withPorch with { Elements = ["a-uid", "porch-uid"] }));
        Assert.False(both.Has(withPorch with { Elements = ["a-uid"] }));
        // the same result at the next check: still ticked
        Assert.True(one.Has(Row(Small(), "general.l@-/d1")));
        // review round 4: two saves refused in a row, each taken back alone: neither tick stays, nothing else moves
        var kept = HandChecks.None.With(h, true);
        var afterA = kept.With(d1, true);
        var afterB = afterA.With(d2, true);
        var backA = afterB.Undone(d1, true);
        Assert.False(backA.Has(d1));
        Assert.True(backA.Has(d2));
        var backB = backA.Undone(d2, true);
        Assert.Equal(kept.Words(), backB.Words());
        // an untick taken back ticks it again; a row clicked again since is left as it is now
        Assert.True(kept.With(h, false).Undone(h, false).Has(h));
        Assert.Same(afterA, afterA.Undone(d2, true));
        // ticked then unticked, both saves refused (the project keeps no tick): the latest refusal sets it to what the
        // project keeps, never ticked again (review round 4); unticked then ticked on a project keeping it: ticked
        var clicked = kept.With(d1, true).With(d1, false);
        Assert.False(clicked.Refused(d1, false, kept: false).Has(d1));
        Assert.True(kept.With(h, false).With(h, true).Refused(h, true, kept: true).Has(h));
        Assert.False(kept.With(d1, true).Refused(d1, true, kept: false).Has(d1));
        Assert.True(kept.With(h, false).Refused(h, false, kept: true).Has(h));
        // Revit never ran the save (busy, refused at the click): that click taken back
        Assert.False(kept.With(d1, true).Refused(d1, true, kept: null).Has(d1));
        // unticking takes away that one alone
        var two = one.With(h, true).With(d1, false);
        Assert.False(two.Has(d1));
        Assert.True(two.Has(h));
        // in the tree: only the ticked row says done
        var marks = PaneTree.Count(m.Views!, one).Marks;
        Assert.Equal(new[] { d1.Id }, marks.Where(x => x.Value.Done == true).Select(x => x.Key));
    }

    [Fact]
    public void The_ticks_are_kept_as_fingerprints_alone_and_read_back_the_same()
    {
        var m = Small();
        var all = TickAll(m.Views!);
        var words = all.Words();
        Assert.Matches("^[0-9a-f]{16}( [0-9a-f]{16}){2}$", words);           // no name, no time
        var back = HandChecks.Read(words);
        Assert.Equal(words, back.Words());
        Assert.All(m.Views!.Code.SelectMany(RowsUnder), r => Assert.Equal(all.Has(r), back.Has(r)));
        // anything else in the words is left out; blank is nothing ticked
        Assert.Equal(words, HandChecks.Read("junk " + words + " ABCDEF0123456789 0123").Words());
        Assert.Empty(HandChecks.Read(null).Keys);
        Assert.Empty(HandChecks.Read("  ").Keys);
        Assert.Equal("", HandChecks.None.Words());
        // the one change applied to what the project keeps: another's tick kept, a word that isn't a fingerprint ignored
        var kept = HandChecks.Read(words);
        var other = HandChecks.KeyOf(m.Views!.Code.SelectMany(RowsUnder).First(r => r.Id == "general.w@-/d1"));
        Assert.Equal(4, kept.WithKey(other, true).Keys.Count);
        Assert.Equal(words, kept.WithKey(other, true).WithKey(other, false).Words());
        Assert.Equal(words, kept.WithKey("not a key", true).Words());
    }

    [Fact]
    public void The_ticks_are_never_a_fact_for_the_checker_never_make_the_results_stale_and_never_print()
    {
        Assert.DoesNotContain(Marks.HandChecks, Marks.All);
        Assert.False(ResultRows.ChangesTheCheck([ResultRows.HandChecksTransaction], committed: true));
        Assert.True(ResultRows.ChangesTheCheck([ResultRows.HandChecksTransaction], committed: false));
        var addin = Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin");
        var mark = File.ReadAllText(Path.Combine(addin, "HandChecksMark.cs"), Encoding.UTF8);
        Assert.Contains("internal const string Transaction = ResultRows.HandChecksTransaction;", mark, StringComparison.Ordinal);
        Assert.Contains("RevitMarks.Write(doc, Transaction,", mark, StringComparison.Ordinal);
        // read with every check, passed to the pane's verdict and tree alone
        Assert.Contains("Ticks = HandChecksMark.Read(doc),", File.ReadAllText(Path.Combine(addin, "CheckProject.cs"), Encoding.UTF8), StringComparison.Ordinal);
        var view = File.ReadAllText(Path.Combine(addin, "ResultsView.cs"), Encoding.UTF8);
        Assert.Contains("CalmPane.Verdict(model, _content?.When ?? DateTime.Now, _content?.Ticks)", view, StringComparison.Ordinal);
        // review round 1: a double-click on the box keeps to the box (never opens the row, never ticks twice); Tab reaches
        // the box from its row; a save Revit didn't take puts the tick back, so "click again" ticks it again
        Assert.Contains("if (Within<C.Primitives.ButtonBase>(e.OriginalSource) is not null || Within<C.ListBoxItem>(e.OriginalSource)?.DataContext is not RowItem row)",
                        view, StringComparison.Ordinal);
        Assert.Contains("if (on is RowItem { Mark.Done: not null } && e.Key == I.Key.Tab", view, StringComparison.Ordinal);
        Assert.Contains("var back = now.Ticks.Refused(row, done, kept);", view, StringComparison.Ordinal);
        Assert.Contains("if (_tickClicks.GetValueOrDefault(key) != click)", view, StringComparison.Ordinal);
        Assert.Contains("now.When != shown.When || now.Project != shown.Project || now.Key != shown.Key", view, StringComparison.Ordinal);
        Assert.DoesNotContain("Ticks = before", view, StringComparison.Ordinal);
        var pane = File.ReadAllText(Path.Combine(addin, "ResultsPane.cs"), Encoding.UTF8);
        Assert.Contains("refused(Kept(doc, key));", pane, StringComparison.Ordinal);
        Assert.Contains("}, () => refused(null));", pane, StringComparison.Ordinal);
        Assert.Contains("private static void SaveTicks(string key, bool done, Action<bool?> refused) => Post(\"Save the hand checks\", ui =>", pane, StringComparison.Ordinal);
        // review round 2: the one change saved onto what the project keeps now, never the pane's copy over it
        Assert.Contains("var words = Read(doc).WithKey(key, done).Words();", mark, StringComparison.Ordinal);
        Assert.Contains("SaveTicks(key, done, kept =>", view, StringComparison.Ordinal);
        Assert.Contains("C.ToolTipService.SetShowOnDisabled(box, true);", File.ReadAllText(Path.Combine(addin, "ResultsList.cs"), Encoding.UTF8), StringComparison.Ordinal);
        Assert.Contains("FocusTick(row.Id);", view, StringComparison.Ordinal);
        // review round 3: any save not made takes the tick back (the project closed, Revit refused the write, it threw),
        // so the verdict never rests on a tick the project doesn't keep; and Tab never stops on a box that is disabled
        Assert.Matches(@"\{\s*refused\(null\);\s*Say\(""The project checked is closed", pane);
        Assert.Matches(@"catch\s*\{\s*refused\(Kept\(doc, key\)\);\s*throw;\s*\}", pane);
        Assert.Matches(@"if \(why is not null\)\s*\{\s*refused\(Kept\(doc, key\)\);\s*Say\(why\);\s*\}\s*\}, \(\) => refused\(null\)\);", pane);
        Assert.Contains("c.IsVisible && c.Focusable && c.IsEnabled)];", view, StringComparison.Ordinal);
        // the Summary and Excel never read them (Ben, 2026-12-14: not printed yet)
        var reading = Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Reading");
        foreach (var f in new[] { "ComplianceSummary.cs", "RibbonBadge.cs" })
            Assert.DoesNotContain("HandChecks", File.ReadAllText(Path.Combine(reading, f), Encoding.UTF8), StringComparison.Ordinal);
        foreach (var f in Directory.GetFiles(addin, "*.cs").Where(f => Path.GetFileName(f).Contains("Excel", StringComparison.Ordinal) || Path.GetFileName(f).Contains("Summary", StringComparison.Ordinal)))
            Assert.DoesNotContain("Ticks", File.ReadAllText(f, Encoding.UTF8), StringComparison.Ordinal);
    }
}
