using System.Text;
using System.Text.Json.Nodes;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>"Reviewed" on the Architect review rows (Ben, 2026-12-14: PR 2 of the one-tree pane; HandChecks). Its
/// four rules, each pinned here: a tick never makes a row pass; a tick never changes the verdict (its word and status
/// are the Summary's, Excel's and the badge's: the line under it alone says how many are done);
/// the counts stay one set (the pane's "left" plus "done" is the by-hand count the badge, the Summary and Excel say); a
/// tick on one result never ticks another.</summary>
public sealed class HandChecksTests
{
    private static readonly DateTime At = new(2026, 12, 14, 9, 0, 0);
    private const string Bc = "2025 Building Code of New York State";

    internal static JsonObject In(string chapter, string rule, JsonObject item, string? ask = null)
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

    internal static CheckResult Answer(string state, params JsonObject[] items) => Answer(state, null, items);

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

    internal static ResultModel Model(CheckResult r) => UxAnswers.Model(r) with { Views = ResultViews.Build(r, CheckSetChoice.All) };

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
                // and each section's "Reviewed by you" (GOD-12 item 2b), where the ticked rows are listed
                if (e is CodeNodeEntry or RuleLineEntry or CheckedByYouEntry or IssueGroupEntry && ResultViewList.KeyToggles(e, "Right") is { } k)
                    open.Add(k);
        return CalmPane.Layout(m.Views!, ResultList.Place(m), open, null, null, false, null, null, checks)!;
    }

    // ---- the fingerprint itself: ticks projects keep go on matching ---------------------------------------------

    /// <summary>Two fingerprints pinned as origin/main's KeyOf made them (review round 6 of GOD-20), so the ticks
    /// projects keep on Project Information go on matching: a confirm-only result and a place not checked yet. The
    /// values were worked out apart from this code, by SHA-256 over main's bytes rebuilt in Python (each field then
    /// U+001F, a missing one "␀" U+2400, UTF-8, elements in ordinal order, the first 8 bytes in lowercase hex), never
    /// by running the code under test. A change to the tag, the fields' order, the separator or the encoding drops
    /// every tick ever kept: it fails here.</summary>
    [Fact]
    public void The_fingerprints_of_a_confirm_and_a_place_not_checked_are_mains_so_kept_ticks_still_match()
    {
        var confirm = new ResultRow("general.l@-/d1", "Front door · Locks and latches", Verdict.NeedsReview, "Needs review", Tone.Review,
                                    null, null, "readily openable from the egress side", "1010.2.4",
                                    [new LawQuote("readily openable from the egress side without the use of a key", "1010.2.4, BCNYS 2025")],
                                    ["b-0002", "a-0001"])
        { Rule = "L", Asks = [new RowAsk("confirm", "confirm:general.l@-/d1")] };
        Assert.Equal("434d1b642177538d", HandChecks.KeyOf(confirm));
        var notChecked = new ResultRow("general.h@-/s1", "Handrail grip size", Verdict.NotChecked, "Not checked", Tone.Neutral,
                                       null, null, null, null, [], []);
        Assert.Equal("907faa1bbb8a71c5", HandChecks.KeyOf(notChecked));
    }

    /// <summary>GOD-34: the checker's words changed from "check ... by hand" to "review". A tick a project kept on a row
    /// in the old words doesn't carry over to the same row in the new words: the row shows unticked once, to review
    /// again, and stays what it was (needs review, never a pass). The tick on the old words still matches the old row,
    /// so it is the words alone that drop it.</summary>
    [Fact]
    public void A_tick_kept_on_the_old_check_by_hand_words_does_not_carry_over_to_the_review_words()
    {
        static ResultRow Line(string tail) =>
            new("egress.not_checked_yet", $"Not checked yet by Gordium: hallway width (R318.6) and 107 more: {tail}",
                Verdict.NeedsReview, "Needs review", Tone.Review, null, null,
                $"Gordium doesn't check these sections of the Residential Code yet. {(tail == "review these" ? "Review each" : "Check each by hand")}: R318.6.",
                null, [], []);
        var before = Line("check these by hand");
        var after = Line("review these");
        var kept = HandChecks.Read(HandChecks.None.With(before, true).Words());   // as Project Information keeps it
        Assert.True(kept.Has(before));
        Assert.False(kept.Has(after));
        Assert.NotEqual(HandChecks.KeyOf(before), HandChecks.KeyOf(after));
        Assert.Equal(Verdict.NeedsReview, after.Verdict);                          // unticked is still never a pass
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
        // drawn: each ticked row keeps the review mark (✎) and says it is reviewed by you and still open (GOD-30), never "✓ Pass"
        var rows = Layout(m, all).OfType<ListRowEntry>().ToList();
        Assert.Equal(3, rows.Count(r => r.Mark?.Done == true));
        foreach (var r in rows.Where(r => r.Mark?.Done == true))
        {
            Assert.Equal(RowStatus.ByHand, r.Mark!.Status);
            Assert.Equal("✎ Reviewed by you · still open", PaneTree.StatusText(r.Mark!, stale: false));
            Assert.StartsWith("Architect review, reviewed by you, still open: ", PaneTree.RowName(r.Mark!, false, r.Row.Row.Name), StringComparison.Ordinal);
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

    /// <summary>The verdict with every hand check ticked: the same word and status as without (the Summary's, Excel's
    /// and the badge's), the ticks said in the line alone.</summary>
    internal static void AssertSameVerdict(ResultModel m, HandChecks checks, string what)
    {
        var plain = CalmPane.Verdict(m, At);
        var ticked = CalmPane.Verdict(m, At, checks);
        Assert.True(plain.Title == ticked.Title, what + ": " + ticked.Title);
        Assert.True(plain.Status == ticked.Status, what + ": " + ticked.Status);
        Assert.DoesNotContain("Complies, with", ticked.Title, StringComparison.Ordinal);
        // the Summary (and Excel, from the same verdict) prints that same word as its verdict; a stale check it refuses
        // (review: Html throws on one)
        if (m.Stale is null)
            Assert.Contains("<p id=\"state\"><b>" + System.Net.WebUtility.HtmlEncode(ticked.Title) + "</b></p>", ComplianceSummary.Html(m, "p", At, At), StringComparison.Ordinal);
        else
            Assert.NotNull(ComplianceSummary.Refusal(m, At));
    }

    [Fact]
    public void No_number_of_ticks_ever_changes_the_verdict_the_line_says_how_many_are_done()
    {
        var m = Small();
        // no ticks: as before
        var none = CalmPane.Verdict(m, At);
        Assert.Equal((CalmPane.NeedsReview, "2 rules for architect review"), (none.Title, none.Line));
        Assert.Equal(none, CalmPane.Verdict(m, At, HandChecks.None));
        // one rule of two done (H): needs review, one left
        var h = HandChecks.None.With(Row(m, "general.h@-/s1"), true);
        Assert.Equal((CalmPane.NeedsReview, "2 rules for architect review (1 reviewed by you)"), (CalmPane.Verdict(m, At, h).Title, CalmPane.Verdict(m, At, h).Line));
        // L ticked at one door of two: L is not done
        var half = h.With(Row(m, "general.l@-/d1"), true);
        Assert.Equal(new[] { "H" }, HandChecks.DoneRules(m.Views!.Work, half));
        Assert.Equal("2 rules for architect review (1 reviewed by you)", CalmPane.Verdict(m, At, half).Line);
        // every one ticked: still "Needs review", the same as the Summary's (Ben, 2026-12-14: never Complies while
        // anything is open, one verdict everywhere); the line says they are all done, by the architect
        var all = TickAll(m.Views!);
        var v = CalmPane.Verdict(m, At, all);
        Assert.Equal((CalmPane.NeedsReview, PanelStatus.Review), (v.Title, v.Status));
        Assert.Equal("2 rules for architect review (2 reviewed by you)", v.Line);
        foreach (var ticks in new[] { HandChecks.None, h, half, all })
            AssertSameVerdict(m, ticks, "small");
        // one rule, ticked: "done by you"
        var one = Model(Answer("needs_review", In("10", "W", UxAnswers.Item("general.w@-/d1", "complies", "W")),
                               In("11", "H", UxAnswers.Item("general.h@-/s1", "needs_review", "H"), "confirm")));
        Assert.Equal("1 rule for architect review (1 reviewed by you)", CalmPane.Verdict(one, At, TickAll(one.Views!)).Line);
    }

    [Fact]
    public void Every_hand_check_ticked_keeps_the_verdict_on_every_edge()
    {
        var cases = new List<(string What, ResultModel Model)>
        {
            ("only hand checks", Small()),
            ("a question waiting on you", Small(question: true)),
            ("a fail", Small(fail: true)),
            ("the checker's does not comply", Small(state: "does_not_comply")),
        };
        // a question: the line says it waits, and the hand checks done
        var q = Small(question: true);
        Assert.Equal("1 rule needs input · 2 for architect review (2 reviewed by you)", CalmPane.Verdict(q, At, TickAll(q.Views!)).Line);
        // the checker's "does not comply" with no failing row: its own words, the hand checks still counted open
        var dnc = Small(state: "does_not_comply");
        Assert.Equal(CalmPane.DoesNotComply, CalmPane.Verdict(dnc, At, TickAll(dnc.Views!)).Title);
        Assert.Contains("2 rules for architect review (2 reviewed by you)", CalmPane.Verdict(dnc, At, TickAll(dnc.Views!)).Line, StringComparison.Ordinal);
        // stale, zoning only, a use detail, an unknown status word, a law with nothing counted, zoning beside a law, a
        // law the answer doesn't list, nothing complying: each the same verdict, ticked or not
        var m = Small();
        cases.Add(("stale", ResultRows.Stale(m, At)));
        var r = Answer("needs_review", In("10", "W", UxAnswers.Item("general.w@-/d1", "complies", "W")),
                       In("10", "H", UxAnswers.Item("general.h@-/s1", "needs_review", "H"), "confirm"));
        var part = UxAnswers.Model(r) with { Views = ResultViews.Build(r, CheckSetChoice.Read("off=egress")) };
        Assert.False(part.Views!.Sets!.IsAll);
        cases.Add(("zoning only", part));
        var useItem = UxAnswers.Item("general.u@-/r1", "needs_review", "Use detail: is the attic a habitable space?");
        useItem["use_detail"] = true;
        cases.Add(("a use detail", Model(Answer("needs_review", In("10", "W", UxAnswers.Item("general.w@-/d1", "complies", "W")), In("10", "U", useItem, "confirm")))));
        cases.Add(("an unknown status word", Model(Answer("needs_review", In("10", "W", UxAnswers.Item("general.w@-/d1", "complies", "W")),
                               In("11", "H", UxAnswers.Item("general.h@-/s1", "needs_review", "H"), "confirm"),
                               In("11", "X", UxAnswers.Item("general.x@-/s1", "deferred_by_city", "X"), "confirm")))));
        JsonObject Of(string law, JsonObject item) { item["law_key"] = law; return item; }
        foreach (var listed in new[] { true, false })
            cases.Add(($"a law with nothing counted (listed: {listed})", Model(Answer("needs_review", listed ? [("a", "needs_review"), ("b", "needs_review")] : null,
                Of("a", In("10", "W", UxAnswers.Item("general.w@-/d1", "complies", "W"))),
                Of("a", In("11", "H", UxAnswers.Item("general.h@-/s1", "needs_review", "H"), "confirm")),
                Of("b", In("12", "N", UxAnswers.Item("general.n@-/x", "not_applicable", "N", reason: "No fire escapes")))))));
        var zoning = UxAnswers.Item("R-1b.height", "complies", "Height");
        zoning["group"] = "building";
        cases.Add(("zoning beside a law", Model(Answer("needs_review", [("zoning", "complies"), ("a", "needs_review")],
                          zoning, Of("a", In("10", "W", UxAnswers.Item("general.w@-/d1", "complies", "W"))),
                          Of("a", In("11", "H", UxAnswers.Item("general.h@-/s1", "needs_review", "H"), "confirm"))))));
        cases.Add(("nothing complying", Model(Answer("needs_review", In("11", "H", UxAnswers.Item("general.h@-/s1", "needs_review", "H"), "confirm")))));
        foreach (var (what, model) in cases)
        {
            var ticks = TickAll((model.Views ?? m.Views)!);
            Assert.True(HandChecks.DoneRules(model.Views!.Work, ticks).Count > 0 || model.Views.Work.ByHand.Count == 0, what);
            AssertSameVerdict(model, ticks, what);
            Assert.DoesNotContain("Complies", CalmPane.Verdict(model, At, ticks).Title, StringComparison.Ordinal);
        }
        // the old "Complies, with your hand checks" is gone from the add-in
        foreach (var dir in new[] { Path.Combine("src", "Gordium.Revit.Reading"), Path.Combine("src", "Gordium.Revit.Addin"), "tools" })
            foreach (var file in Directory.EnumerateFiles(Path.Combine(Env.Repo, "apps", "revit_addin", dir), "*.cs", SearchOption.AllDirectories)
                                          .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                                                      && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)))
                Assert.DoesNotContain("with your hand checks", File.ReadAllText(file, Encoding.UTF8), StringComparison.Ordinal);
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
        Assert.Equal(work.ForReview.Count, Said(printed.Line, "for architect review"));
        // GOD-30: the pane's line keeps the whole count, the ticks said beside it (a tick never changes a count)
        Assert.Equal(work.ForReview.Count, Said(pane.Line, "for architect review"));
        if (buttons.Done > 0)
            Assert.Equal(buttons.Done, int.Parse(System.Text.RegularExpressions.Regex.Match(pane.Line, @"for architect review \((\d+) reviewed by you\)").Groups[1].Value,
                                                 System.Globalization.CultureInfo.InvariantCulture));
        // the verdict never takes the ticks: the word and status the Summary and Excel say
        Assert.Equal((printed.Title, printed.Status), (pane.Title, pane.Status));

    }

    [Fact]
    public void The_buttons_and_every_line_say_the_rules_left_and_done_adding_up_to_the_by_hand_count()
    {
        var m = Small(question: true);
        var h = HandChecks.None.With(Row(m, "general.h@-/s1"), true);
        var tally = PaneTree.Count(m.Views!, h);
        Assert.Equal(new StatusCounts(0, 1, 2, 1) { Done = 1 }, tally.Total);
        Assert.Equal(["✕ Fail 0", "✓ Pass 1", "All"],                       // no Check by hand button since plan A5
                     PaneTree.Filters.Where(f => PaneTree.JobsOf(f) is null).Select(f => PaneTree.ChipWords(f, tally.Total)));
        Assert.Equal("✎ Architect review 2 · 1 reviewed", PaneTree.ChipWords(PaneFilter.ByHand, tally.Total));
        var bc = m.Views!.Code.Single();
        Assert.Equal("? 1 · ✎ 2 · 1 reviewed · ✓ 1", tally.Counts[bc].Short);
        Assert.Equal("1 needs you, 2 to review, 1 reviewed by you, 1 passes", tally.Counts[bc].Spoken);
        // chapter 11 holds H alone: nothing left there
        Assert.Equal("✎ 1 · 1 reviewed", tally.Counts[bc.Children.Single(c => c.Number == "11")].Short);
        // the filter bar the pane draws says the same
        Assert.Equal(tally.Total, Assert.IsType<FilterBarEntry>(Layout(m, h)[0]).Counts);
        // no tick: the words as before
        Assert.Equal("✎ Architect review 2", PaneTree.ChipWords(PaneFilter.ByHand, PaneTree.Count(m.Views!).Total));
        AssertTickedAddsUp(m, h);
        AssertTickedAddsUp(m, TickAll(m.Views!));
        PaneTreeTests.AssertAddsUp(m);
    }

    [Fact]
    public void On_the_real_answers_every_tick_keeps_the_counts_one_set_and_no_row_passes()
    {
        var files = new[] { "four_unit_apartment_check_answer.json", "children_odyssey_check_answer.json", "ithaca_106_house_check_answer.json" }
            .Where(f => File.Exists(MadeAnswers.Need(Path.Combine(UxAnswers.Here, "answers", f)))).ToList();
        var said = 0;
        foreach (var file in files)
        {
            var r = UxAnswers.Parse(JsonNode.Parse(File.ReadAllText(Path.Combine(UxAnswers.Here, "answers", file), Encoding.UTF8))!["result"]!.AsObject());
            if (CheckSetCatalog.Of(r.Raw) is null)
            {
                MadeAnswers.NotLeftOut(file, "it has no check sets");
                continue;
            }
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
        Assert.Contains("if (Within<C.Primitives.ButtonBase>(e.OriginalSource) is not null)\n                return;", view, StringComparison.Ordinal);
        Assert.Contains("if (Within<C.ListBoxItem>(e.OriginalSource)?.DataContext is not RowItem row)\n                return;", view, StringComparison.Ordinal);
        // the button guard comes first, before a numbered fail or a row is opened (review round 15)
        var guard = view.IndexOf("if (Within<C.Primitives.ButtonBase>(e.OriginalSource) is not null)\n                return;", StringComparison.Ordinal);
        Assert.True(guard < view.IndexOf("?.DataContext is FailItemItem fail)", guard, StringComparison.Ordinal)
                    && guard < view.IndexOf("?.DataContext is not RowItem row)\n                return;", guard, StringComparison.Ordinal));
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
        Assert.Contains("var words = Read(doc).WithKeys(key.Split(' ', StringSplitOptions.RemoveEmptyEntries), done).Words();", mark, StringComparison.Ordinal);
        Assert.Contains("SaveTicks(key, done, kept =>", view, StringComparison.Ordinal);
        Assert.Contains("C.ToolTipService.SetShowOnDisabled(box, true);", File.ReadAllText(Path.Combine(addin, "ResultsList.cs"), Encoding.UTF8), StringComparison.Ordinal);
        Assert.Contains("FocusTick(row.Id);", view, StringComparison.Ordinal);
        // review round 3: any save not made takes the tick back (the project closed, Revit refused the write, it threw),
        // so the verdict never rests on a tick the project doesn't keep; and Tab never stops on a box that is disabled
        Assert.Matches(@"\{\s*refused\(null\);\s*Say\(\$?""The project checked is closed", pane);   // its words take CheckWords' (#540)
        Assert.Matches(@"catch\s*\{\s*refused\(Kept\(doc, key\)\);\s*throw;\s*\}", pane);
        Assert.Matches(@"if \(why is not null\)\s*\{\s*refused\(Kept\(doc, key\)\);\s*Say\(why\);\s*\}\s*\}, \(\) => refused\(null\)\);", pane);
        Assert.Contains("c.IsVisible && c.Focusable && c.IsEnabled)];", view, StringComparison.Ordinal);
        // one checkbox a row (Ben, 2026-12-14): a row with the Done tick has no "Looked at" beside it (the render 40g too)
        Assert.Contains("var tickable = LookedAt.Offered(p, mark);", File.ReadAllText(Path.Combine(addin, "ResultsList.cs"), Encoding.UTF8), StringComparison.Ordinal);
        // the Summary and Excel never read them (Ben, 2026-12-14: not printed yet)
        var reading = Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Reading");
        foreach (var f in new[] { "ComplianceSummary.cs", "RibbonBadge.cs" })
            Assert.DoesNotContain("HandChecks", File.ReadAllText(Path.Combine(reading, f), Encoding.UTF8), StringComparison.Ordinal);
        foreach (var f in Directory.GetFiles(addin, "*.cs").Where(f => Path.GetFileName(f).Contains("Excel", StringComparison.Ordinal) || Path.GetFileName(f).Contains("Summary", StringComparison.Ordinal)))
            Assert.DoesNotContain("Ticks", File.ReadAllText(f, Encoding.UTF8), StringComparison.Ordinal);
    }

    // ---- GOD-12 item 2b: what is ticked done gathers in its section's "Reviewed by you (N)" -------------------------

    /// <summary>The tree with every book, chapter, section and rule line opened, and the groups named in
    /// <paramref name="groups"/> (a section's "Reviewed by you" starts folded).</summary>
    private static List<ListEntry> Opened(ResultModel m, HandChecks? checks, params string[] groups)
    {
        var open = new HashSet<string>();
        PaneTree.Choose(open, PaneFilter.All);
        for (var i = 0; i < 8; i++)
            foreach (var e in CalmPane.Layout(m.Views!, ResultList.Place(m), open, null, null, false, null, null, checks)!)
                if (e is CodeNodeEntry or RuleLineEntry or IssueGroupEntry && ResultViewList.KeyToggles(e, "Right") is { } k)
                    open.Add(k);
        open.UnionWith(groups);
        return [.. CalmPane.Layout(m.Views!, ResultList.Place(m), open, null, null, false, null, null, checks)!];
    }

    private static (string Key, int Fail, int NeedsYou, int ByHand, int Pass) Statuses(CodeNodeEntry n) =>
        (n.Key, n.Counts!.Fail, n.Counts.NeedsYou, n.Counts.ByHand, n.Counts.Pass);

    /// <summary>A row ticked "Reviewed" leaves its section's list for the section's "Reviewed by you (1)", folded,
    /// at the section's end; opened, it is listed under it, still Check by hand. Only where it is listed changes: every
    /// count, status and the verdict are as before, it is never under Pass, and unticked it is back in place.</summary>
    [Fact]
    public void A_ticked_row_gathers_folded_at_its_sections_end_and_nothing_else_moves()
    {
        var m = Small();
        var h = Row(m, "general.h@-/s1");
        var checks = HandChecks.None.With(h, true);
        var before = Opened(m, HandChecks.None);
        var after = Opened(m, checks);
        Assert.Contains(before.OfType<ListRowEntry>(), e => e.Row.Row.Id == h.Id);
        Assert.Empty(before.OfType<CheckedByYouEntry>());
        Assert.DoesNotContain(after.OfType<ListRowEntry>(), e => e.Row.Row.Id == h.Id);
        var group = Assert.Single(after.OfType<CheckedByYouEntry>());
        Assert.Equal((1, false, "result"), (group.Lines, group.Open, group.Noun));
        Assert.Equal([h.Id], group.Holds);
        Assert.Equal(CheckedByYou.KeyOf(group.Key[..^CheckedByYou.Suffix.Length]), group.Key);
        Assert.Equal("Reviewed by you (1)", CheckedByYou.Words(group));
        Assert.Equal("Reviewed by you, 1 result (still open, never a pass), folded", ResultViewList.Spoken(group));
        // at its section's end: its section's line above it, nothing of the section after it
        var at = after.IndexOf(group);
        var section = after.Take(at).OfType<CodeNodeEntry>().Last(n => n.Depth < group.Depth);
        Assert.Equal((group.Depth - 1, CheckedByYou.KeyOf(section.Key)), (section.Depth, group.Key));
        var next = after.Skip(at + 1).FirstOrDefault(e => e is ListRowEntry or RuleLineEntry or CodeNodeEntry);
        Assert.True(next is null || next is CodeNodeEntry n && n.Depth <= section.Depth, $"{next}");
        // every status count as before the tick, the group open or folded; the verdict the same
        Assert.Equal(before.OfType<CodeNodeEntry>().Select(Statuses), after.OfType<CodeNodeEntry>().Select(Statuses));
        var opened = Opened(m, checks, group.Key);
        Assert.Equal(after.OfType<CodeNodeEntry>().Select(e => (e.Key, e.Counts)), opened.OfType<CodeNodeEntry>().Select(e => (e.Key, e.Counts)));
        Assert.Equal(Assert.IsType<FilterBarEntry>(before[0]).Counts with { Done = 0 }, Assert.IsType<FilterBarEntry>(after[0]).Counts with { Done = 0 });
        Assert.Equal((CalmPane.Verdict(m, At).Title, CalmPane.Verdict(m, At).Status), (CalmPane.Verdict(m, At, checks).Title, CalmPane.Verdict(m, At, checks).Status));
        // opened: the row right under it, ticked, still Check by hand
        var og = Assert.Single(opened.OfType<CheckedByYouEntry>());
        Assert.True(og.Open);
        var row = opened.OfType<ListRowEntry>().Single(e => e.Row.Row.Id == h.Id);
        Assert.Equal(opened.IndexOf(og) + 1, opened.IndexOf(row));
        Assert.Equal((RowStatus.ByHand, (bool?)true), (row.Mark!.Status, row.Mark.Done));
        // never under Pass; unticked, the row back in its place and no group
        Assert.Empty(Layout(m, checks, PaneFilter.Pass).OfType<CheckedByYouEntry>());
        var undone = Opened(m, checks.With(h, false));
        Assert.Empty(undone.OfType<CheckedByYouEntry>());
        Assert.Equal(before.Select(e => e.GetType().Name + ":" + (e as ListRowEntry)?.Row.Row.Id), undone.Select(e => e.GetType().Name + ":" + (e as ListRowEntry)?.Row.Row.Id));
    }

    /// <summary>A rule of two places goes with its line only when both are ticked; one ticked, its line stays (the place
    /// ticked under it). Its "Reviewed by you (2)" counts the two results.</summary>
    [Fact]
    public void A_rule_of_two_places_gathers_with_its_line_only_when_both_are_ticked()
    {
        var m = Small();
        var (d1, d2) = (Row(m, "general.l@-/d1"), Row(m, "general.l@-/d2"));
        var half = Opened(m, HandChecks.None.With(d1, true));
        Assert.Empty(half.OfType<CheckedByYouEntry>());
        var line = Assert.Single(half.OfType<RuleLineEntry>(), e => e.Places.Any(r => r.Id == d1.Id));
        Assert.True(half.IndexOf(half.OfType<ListRowEntry>().Single(e => e.Row.Row.Id == d1.Id)) > half.IndexOf(line));
        var both = HandChecks.None.With(d1, true).With(d2, true);
        var folded = Opened(m, both);
        var group = Assert.Single(folded.OfType<CheckedByYouEntry>());
        // review round 2: it counts the results it holds, as its noun says ("2 results"), never the one rule line
        Assert.Equal((2, "result"), (group.Lines, group.Noun));
        Assert.Equal(group.Holds.Count, group.Lines);
        Assert.Equal("Reviewed by you (2)", CheckedByYou.Words(group));
        Assert.StartsWith("Reviewed by you, 2 results (still", CheckedByYou.Spoken(group), StringComparison.Ordinal);
        Assert.Equal([d1.Id, d2.Id], group.Holds.Order(StringComparer.Ordinal));
        Assert.DoesNotContain(folded.OfType<RuleLineEntry>(), e => e.Places.Any(r => r.Id == d1.Id));
        var opened = Opened(m, both, group.Key);
        var og = opened.OfType<CheckedByYouEntry>().Single();
        Assert.Equal(opened.IndexOf(og) + 1, opened.IndexOf(opened.OfType<RuleLineEntry>().Single(e => e.Places.Any(r => r.Id == d1.Id))));
    }

    /// <summary>Drawn in the by-hand blue with a tick, never "done by you" after "Reviewed by you" (the Revit spot-check of
    /// GOD-12), never a pass's green, no pass token; opened by
    /// the keyboard, and the keyboard follows a line ticked into a folded group onto the group's line.</summary>
    [Fact]
    public void Checked_by_you_is_drawn_in_the_by_hand_blue_and_never_green()
    {
        var addin = Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin");
        var list = File.ReadAllText(Path.Combine(addin, "ResultsList.cs"), Encoding.UTF8).Replace("\r\n", "\n", StringComparison.Ordinal);
        var from = list.IndexOf("    private static W.UIElement CheckedByYouView(", StringComparison.Ordinal);
        Assert.True(from >= 0);
        var view = list[from..list.IndexOf("\n    }\n", from, StringComparison.Ordinal)];
        Assert.Contains("PanelTokens.TreeByHandInk", view, StringComparison.Ordinal);
        Assert.Contains("return Edged(line, RowStatus.ByHand, e.Stale);", view, StringComparison.Ordinal);
        Assert.Contains("CheckedByYou.Mark", view, StringComparison.Ordinal);
        Assert.DoesNotContain("CheckedByYou.Done", view, StringComparison.Ordinal);
        Assert.DoesNotContain("done by you", CheckedByYou.Spoken(new CheckedByYouEntry("k|byyou", 1, new HashSet<string>(), false, 1, false, "result")), StringComparison.Ordinal);
        Assert.DoesNotContain("Pass", view, StringComparison.Ordinal);
        Assert.Contains("CheckedByYouItem y => CheckedByYouView(y),", list, StringComparison.Ordinal);
        Assert.Equal(PanelTokens.TreeByHand, PaneTree.Colour(RowStatus.ByHand));
        Assert.Equal(PanelTokens.TreeByHandInk, PaneTree.Ink(RowStatus.ByHand));
        Assert.True(ResultList.Stops(new CheckedByYouEntry("k|byyou", 1, new HashSet<string>(), false, 1, false, "result")));
        Assert.Equal("k|byyou", ResultViewList.KeyToggles(new CheckedByYouEntry("k|byyou", 1, new HashSet<string>(), false, 1, false, "result"), "Right"));
        var results = File.ReadAllText(Path.Combine(addin, "ResultsView.cs"), Encoding.UTF8);
        Assert.Contains("FocusEntry(_items.FindIndex(i => i is CheckedByYouItem y && y.Entry.Holds.Contains(id)));", results, StringComparison.Ordinal);
        // a result opened from elsewhere (the selection strip) while ticked, or ticked on its open page: its group opened
        // to it (review round 1 of PR 6: ticked on the page, the row left the list and the page lost it)
        var flat = results.Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Contains(": entries.OfType<CheckedByYouEntry>().FirstOrDefault(y => !y.Open && y.Holds.Contains(id))?.Key", flat, StringComparison.Ordinal);
        Assert.Contains("if (OpenByYouHolding(id, _entries) is { } byYou)\n        {\n            _openView.Add(byYou);", flat, StringComparison.Ordinal);
        // review round 2: opened first, before a fallback resets the filter or clears the search it is shown under
        var open = flat[flat.IndexOf("    internal void OpenResult(string id)", StringComparison.Ordinal)..];
        open = open[..open.IndexOf("\n    }\n", StringComparison.Ordinal)];
        var first = open.IndexOf("if (OpenByYouHolding(id, _entries) is { } byYou)", StringComparison.Ordinal);
        Assert.True(first > 0 && first < open.IndexOf("PaneTree.Choose(_openView, PaneFilter.All);", StringComparison.Ordinal)
                    && first < open.IndexOf("_search.Text = \"\";", StringComparison.Ordinal)
                    && first < open.IndexOf("_filter = ListFilter.All;", StringComparison.Ordinal), "OpenByYouHolding runs first in OpenResult");
        // and the helper sits above LayoutNow's doc comment, not between it and LayoutNow
        Assert.Contains("/// <summary>The list's entries as the view shown lays them out (the calm pane's in Topics).</summary>\n    private IReadOnlyList<ListEntry> LayoutNow()",
                        flat, StringComparison.Ordinal);
        var relayout = flat[flat.IndexOf("    private void Relayout()", StringComparison.Ordinal)..];
        Assert.Contains("if (OpenByYouHolding(_detailId, layout) is { } byYou)\n        {\n            _openView.Add(byYou);\n            layout = LayoutNow();",
                        relayout[..relayout.IndexOf("_entries = ", StringComparison.Ordinal)], StringComparison.Ordinal);
    }
}
