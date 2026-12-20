using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The results pane as one tree by code book (Ben approved the design on 2026-12-14): the filter buttons under the
/// verdict and one tree, code book → chapter → section → rule rows. Its five rules, each pinned here on a small answer
/// counted by hand and on the real answers the reader tests read (the permit models' in SameCountsEverywhereTests):
/// 1. every filter button, book, chapter and section count adds up to the verdict line, the ribbon badge and each book's
///    line in the Summary and Excel (one count, RuleWork's);
/// 2. no filter hides a fail;
/// 3. never a false pass: green only for what the checker measured and found to comply, never once stale;
/// 4. the verdict never says Complies while anything is open;
/// 5. a question answered once is answered for every row that asks it.</summary>
public sealed class PaneTreeTests
{
    private static readonly DateTime At = new(2026, 12, 14, 9, 0, 0);

    private static JsonObject Catalog() => new()
    {
        ["sets"] = new JsonArray(new JsonObject { ["key"] = "egress", ["name"] = "Egress", ["covers"] = "Egress." }),
        ["presets"] = new JsonArray(),
    };

    private const string Bc = "2025 Building Code of New York State";
    private const string Ebc = "2025 Existing Building Code of New York State";

    /// <summary>An item of rule <paramref name="rule"/> in <paramref name="book"/>'s chapter, asking <paramref name="ask"/>
    /// ("q": the question building.q; "confirm": to check by hand).</summary>
    private static JsonObject In(string book, string chapter, string rule, JsonObject item, string? ask = null)
    {
        item["rule"] = rule;
        item["check_set"] = "egress";
        item["in_code"] = new JsonObject { ["document"] = book, ["chapter"] = chapter, ["chapter_title"] = "Chapter " + chapter };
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

    private static CheckResult Answer(string state, params JsonObject[] items)
    {
        var groups = items.GroupBy(i => (string)i["status"]! switch { "does_not_comply" => "fails", "complies" or "not_applicable" or "met_as_stated" => "complies", _ => "review" })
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

    private static ResultModel Model(CheckResult r) => UxAnswers.Model(r) with { Views = ResultViews.Build(r, CheckSetChoice.All) };

    /// <summary>Two books, counted by hand: in the Building Code's chapter 10 a door too low (D), a door wide enough (W), a
    /// question (S), a lock to check by hand (L) and a rule failing here (f1) that complies in chapter 11 (f2); in chapter
    /// 11 a rule passing in two places (P1) and the same question (S2); in the Existing Building Code the same question
    /// again (S3), a rule met as stated (M) and one that doesn't apply (N).</summary>
    private static CheckResult Tree() => Answer("does_not_comply",
        In(Bc, "10", "D", UxAnswers.Item("d1", "does_not_comply", "Front door clear height", proposed: "74 in", required: "80 in",
                                         quote: "shall be not less than 80 inches (2032 mm) in height")),
        In(Bc, "10", "W", UxAnswers.Item("d2", "complies", "Front door clear width", proposed: "34 in", required: "32 in")),
        In(Bc, "10", "S", UxAnswers.Item("d3", "needs_review", "Door swing"), "q"),
        In(Bc, "10", "L", UxAnswers.Item("d4", "needs_review", "Locks and latches"), "confirm"),
        In(Bc, "10", "F", UxAnswers.Item("f1", "does_not_comply", "Landing")),
        In(Bc, "11", "F", UxAnswers.Item("f2", "complies", "Landing")),
        In(Bc, "11", "P1", UxAnswers.Item("s1", "complies", "Level 1 · Riser height")),
        In(Bc, "11", "P1", UxAnswers.Item("s2", "complies", "Level 2 · Riser height")),
        In(Bc, "11", "S2", UxAnswers.Item("s3", "needs_review", "Stair door swing"), "q"),
        In(Ebc, "3", "S3", UxAnswers.Item("e1", "needs_review", "Door swing (existing)"), "q"),
        In(Ebc, "3", "M", UxAnswers.Item("e2", "met_as_stated", "Smoke alarms")),
        In(Ebc, "3", "N", UxAnswers.Item("e3", "not_applicable", "Fire escapes", reason: "No fire escapes")));

    private static IReadOnlyList<ListEntry> Layout(ResultModel m, IReadOnlySet<string>? open = null, IReadOnlyList<SetupField>? fields = null,
                                                   SetupDraft? draft = null) =>
        CalmPane.Layout(m.Views!, ResultList.Place(m), open ?? ResultViewList.OpenAtFirst(m.Views!).ToHashSet(), null, null,
                        m.Stale is not null, fields, draft)!;

    /// <summary>Every key the list opens: every book, chapter, section and rule line.</summary>
    private static HashSet<string> AllOpen(ResultModel m, PaneFilter filter = PaneFilter.All, IReadOnlyList<SetupField>? fields = null)
    {
        var open = new HashSet<string>();
        PaneTree.Choose(open, filter);
        for (var i = 0; i < 8; i++)
            foreach (var e in Layout(m, open, fields))
                if (e is CodeNodeEntry or RuleLineEntry or IssueGroupEntry && ResultViewList.KeyToggles(e, "Right") is { } k)
                    open.Add(k);
        return open;
    }

    private static IEnumerable<ResultRow> RowsUnder(CodeNode n) => n.Rows.Concat(n.Children.SelectMany(RowsUnder));

    private static int Said(string line, string words) =>
        Regex.Match(line, @"(\d+) (?:rules? )?" + words) is { Success: true } x ? int.Parse(x.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;

    // ---- rule 1: one set of counts ----------------------------------------------------------------------------------

    /// <summary>Every count the tree and its buttons say adds up to the verdict line, the badge and each book's line (the
    /// Summary and Excel print that line, SameCountsEverywhereTests): run here on each answer, and on the permit models.</summary>
    internal static void AssertAddsUp(ResultModel m)
    {
        var views = m.Views!;
        var work = views.Work;
        var tally = PaneTree.Count(views);
        var buttons = PaneTree.Buttons(work);
        // the buttons are the books' counts added up
        Assert.Equal(buttons, tally.Total);
        Assert.Equal(buttons, views.Code.Aggregate(StatusCounts.Zero, (a, b) => a.Plus(tally.Counts[b])));
        // each line above the rules is its parts' lines added up; a rule is counted once, at most
        void Node(CodeNode n)
        {
            if (n.Rows.Count == 0)
                Assert.Equal(tally.Counts[n], n.Children.Aggregate(StatusCounts.Zero, (a, c) => a.Plus(tally.Counts[c])));
            else
                Assert.True(PaneTree.Counted.Sum(s => tally.Counts[n].Of(s)) <= n.Rows.Select(r => r.RuleKey).Distinct().Count());
            foreach (var c in n.Children)
                Node(c);
        }
        foreach (var b in views.Code)
            Node(b);
        // the verdict line's counts are the buttons'
        var v = CalmPane.Verdict(m, At);
        Assert.Equal(buttons.Fail, Said(v.Line, "fails?"));
        Assert.Equal(buttons.NeedsYou, work.Told ? Said(v.Line, "waits? on you") : Said(v.Line, "needs? review"));
        Assert.Equal(buttons.ByHand, Said(v.Line, "to check by hand"));
        // the badge: the fails, and every rule open but the fails (what needs you, to check by hand, not checked)
        var badge = RibbonBadge.Of(m, At);
        Assert.Equal(buttons.Fail, badge.Fails);
        Assert.Equal(buttons.NeedsYou + buttons.ByHand + work.NotChecked.Count + work.LawsDown.Count, badge.Review);
        // Pass: the rules that comply everywhere, counted from the rows alone
        var all = views.Code.SelectMany(RowsUnder).ToList();
        Assert.Equal(RuleCounts.ByRule(all.Select(r => (r.Verdict, r.RuleKey))).Count(w => w.Value == Verdict.Complies), buttons.Pass);
        // each book's line (the Summary's and Excel's Codes line): its fails and passes are the book's counts, and what
        // it says needs review is the book's "Needs you" and "Check by hand" (and its laws that didn't run)
        foreach (var b in views.Code.Where(b => !tally.Counts[b].IsZero))
        {
            var c = tally.Counts[b];
            var rules = RowsUnder(b).Select(r => r.RuleKey).ToHashSet(StringComparer.Ordinal);
            Assert.Equal(c.Fail, Said(b.Line, "fails?"));
            Assert.Equal(c.Pass, Said(b.Line, @"compl(?:y|ies)\b"));
            Assert.Equal(c.NeedsYou + c.ByHand + work.LawsDown.Count(rules.Contains), Said(b.Line, "needs? review"));
        }
        // rule 4: never "Complies" while anything is open
        if (work.Open > 0)
            Assert.NotEqual(CalmPane.ComplyTitle, v.Title);
        // "Done, I checked it" on every row that offers it: the counts still one set, left + done the by-hand count
        // (HandChecksTests), here on every answer this is run on, the permit models' too
        HandChecksTests.AssertTickedAddsUp(m, HandChecksTests.TickAll(views));
    }

    [Fact]
    public void Every_button_book_and_chapter_counts_each_rule_once_adding_up_to_the_verdict_line_and_badge()
    {
        var m = Model(Tree());
        var v = CalmPane.Verdict(m, At);
        Assert.Equal((CalmPane.DoesNotComply, "2 fails · 3 rules wait on you · 1 to check by hand"), (v.Title, v.Line));
        var tally = PaneTree.Count(m.Views!);
        // counted by hand: D and F fail; S, S2, S3 wait on you; L to check by hand; W and P1 pass (F fails elsewhere: never
        // a pass); M and N are settled, never counted on a button
        Assert.Equal(new StatusCounts(2, 3, 1, 2), tally.Total);
        var bc = m.Views!.Code.Single(b => b.Title == Bc);
        var ebc = m.Views.Code.Single(b => b.Title == Ebc);
        Assert.Equal(new StatusCounts(2, 2, 1, 2), tally.Counts[bc]);
        Assert.Equal(new StatusCounts(0, 1, 0, 0), tally.Counts[ebc]);
        // F is counted once, where it fails (chapter 10), never again where it complies (chapter 11)
        Assert.Equal(new StatusCounts(2, 1, 1, 1), tally.Counts[bc.Children.Single(c => c.Number == "10")]);
        Assert.Equal(new StatusCounts(0, 1, 0, 1), tally.Counts[bc.Children.Single(c => c.Number == "11")]);
        // the buttons say the verdict line's counts
        // (the rules' counts; since plan A4 the job buttons count jobs: the one question asked by 3 rules is 1; GOD-20:
        // the rule to check by hand is architect review, one per rule)
        var bar = Assert.IsType<FilterBarEntry>(Layout(m)[0]);
        Assert.Equal((new StatusCounts(2, 3, 1, 2), PaneFilter.All), (bar.Counts, bar.Filter));
        Assert.Equal(new JobCounts(2, 0, 1, 0, 1, 2) { Sections = 1 }, bar.Jobs);     // L: its section once (GOD-20)
        Assert.Equal(["✕ Fail 2", "Needs input 1", "Architect review 1", "✓ Pass 2", "All"],
                     PaneTree.Filters.Select(f => PaneTree.ChipWords(f, tally.Total, bar.Jobs)));
        // each book's and chapter's line carries its counts, its edge its worst row
        var lines = Layout(m, AllOpen(m)).OfType<CodeNodeEntry>().ToList();
        Assert.Equal(RowStatus.Fail, lines.Single(l => l.Node.Title == Bc).Edge);
        Assert.Equal(RowStatus.NeedsYou, lines.Single(l => l.Node.Title == Ebc).Edge);
        Assert.Equal(tally.Counts[bc], lines.Single(l => l.Node.Title == Bc).Counts);
        Assert.Equal("✕ 2 · ? 2 · ✎ 1 · ✓ 2", tally.Counts[bc].Short);
        AssertAddsUp(m);
    }

    [Fact]
    public void On_the_real_answers_every_count_adds_up_to_the_verdict_line_the_badge_and_each_books_line()
    {
        foreach (var file in new[] { "four_unit_apartment_check_answer.json", "children_odyssey_check_answer.json" })
        {
            var node = JsonNode.Parse(File.ReadAllText(Path.Combine(UxAnswers.Here, "answers", file), Encoding.UTF8))!["result"]!.AsObject();
            var r = UxAnswers.Parse(node);
            if (CheckSetCatalog.Of(r.Raw) is null)
                continue;
            var m = Model(r);
            AssertAddsUp(m);
            // and no filter hides a fail, nor shows a pass that isn't one
            NoFilterHidesAFail(m);
            NeverAFalsePass(m);
        }
    }

    // ---- rule 2: no filter hides a fail -----------------------------------------------------------------------------

    private static void NoFilterHidesAFail(ResultModel m)
    {
        var fails = m.Views!.Code.SelectMany(RowsUnder).Where(r => r.Verdict == Verdict.DoesNotComply).Select(r => r.Id).Order(StringComparer.Ordinal).ToList();
        foreach (var f in PaneTree.Filters)
        {
            // as a new check opens it (each book with a fail open down to it), with the filter chosen
            var open = ResultViewList.OpenAtFirst(m.Views!).ToHashSet();
            PaneTree.Choose(open, f);
            // its row in the tree, or its item in the numbered letter (the Fail filter's whole list since GOD-28)
            var laid = Layout(m, open);
            var shown = laid.OfType<ListRowEntry>().Where(e => e.Row.Row.Verdict == Verdict.DoesNotComply).Select(e => e.Row.Row.Id)
                            .Concat(laid.OfType<FailItemEntry>().SelectMany(i => i.Fail.Rows).Select(r => r.Id))
                            .Distinct().Order(StringComparer.Ordinal).ToList();
            Assert.True(fails.SequenceEqual(shown), $"{f}: {fails.Count} fails, {shown.Count} shown");
        }
    }

    [Fact]
    public void No_filter_hides_a_fail_and_each_filter_shows_its_own_status_alone()
    {
        var m = Model(Tree());
        NoFilterHidesAFail(m);
        // each status's filter (a job's: PaneJobsTests)
        foreach (var f in PaneTree.Filters.Where(f => f is not PaneFilter.All && PaneTree.JobsOf(f) is null))
        {
            var rows = Layout(m, AllOpen(m, f)).OfType<ListRowEntry>().ToList();
            Assert.All(rows, e => Assert.True(e.Mark!.Status == PaneTree.StatusOf(f) || e.Mark.Status == RowStatus.Fail, $"{f}: {e.Row.Row.Id}"));
            Assert.Contains(rows, e => e.Mark!.Status == PaneTree.StatusOf(f));
        }
        // Check by hand: no button of its own; the lock is under Architect review (GOD-20: the section at the foot is gone)
        Assert.Contains(Layout(m, AllOpen(m, PaneFilter.Review)).OfType<ListRowEntry>(), e => e.Row.Row.RuleKey == "L" && e.Mark!.Status == RowStatus.ByHand);
        // a fail's book opens down to it at first; a book without one starts folded
        var first = Layout(m);
        Assert.True(first.OfType<CodeNodeEntry>().Single(e => e.Node.Title == Bc).Open);
        Assert.False(first.OfType<CodeNodeEntry>().Single(e => e.Node.Title == Ebc).Open);
        Assert.Equal(["d1", "f1"], first.OfType<ListRowEntry>().Where(e => e.Mark!.Status == RowStatus.Fail).Select(e => e.Row.Row.Id).Order(StringComparer.Ordinal));
        // GOD-12 item 7: no "Needs you" view (no control opened it; no key names it now), never a flat list of asks: the
        // Needs input filter (GOD-20; was Questions) is the tree by book and chapter, every fail and every result the
        // question asks (3 rules, in 2 books) in it
        Assert.Null(PaneTree.FilterFromKey(PaneTree.FilterKey(PaneFilter.NeedsYou)));
        Assert.Equal(PaneFilter.All, PaneTree.FilterOf(new HashSet<string> { PaneTree.FilterKey(PaneFilter.NeedsYou) }));
        Assert.DoesNotContain(PaneFilter.NeedsYou, PaneTree.Keyed);
        var questions = Layout(m, new HashSet<string> { PaneTree.FilterKey(PaneFilter.NeedsInput) });
        Assert.DoesNotContain(questions, e => e is ListSubheading or FixCardEntry);
        Assert.IsType<CodeNodeEntry>(questions[1]);
        var asks = CalmPane.Asks(m.Views!, null, null);
        Assert.Equal(3, asks.Single(a => a.Card.Field == "building.q").Rules);
        var questionsOpen = Layout(m, AllOpen(m, PaneFilter.NeedsInput)).OfType<ListRowEntry>().Select(e => e.Row.Row.Id).ToHashSet();
        Assert.Superset(asks.Single(a => a.Card.Field == "building.q").Card.Rows.Select(r => r.Id).Append("d1").Append("f1").ToHashSet(), questionsOpen);
        // a button pressed again lets go; one filter at a time
        Assert.Equal(PaneFilter.All, PaneTree.Pressed(PaneFilter.Fail, PaneFilter.Fail));
        Assert.Equal(PaneFilter.Pass, PaneTree.Pressed(PaneFilter.Fail, PaneFilter.Pass));
        var keys = new HashSet<string>();
        PaneTree.Choose(keys, PaneFilter.Fail);
        PaneTree.Choose(keys, PaneFilter.Pass);
        Assert.Equal([PaneTree.FilterKey(PaneFilter.Pass)], keys);
        Assert.Equal(PaneFilter.Pass, PaneTree.FilterOf(keys));
        Assert.Equal(PaneFilter.Pass, PaneTree.FilterFromKey(PaneTree.FilterKey(PaneFilter.Pass)));
        Assert.Null(PaneTree.FilterFromKey("/0"));
    }

    // ---- rule 3: never a false pass ---------------------------------------------------------------------------------

    private static void NeverAFalsePass(ResultModel m)
    {
        foreach (var e in Layout(m, AllOpen(m)).OfType<ListRowEntry>())
        {
            var r = e.Row.Row;
            Assert.Equal(r.Verdict == Verdict.Complies && r.Tone == Tone.Complies, e.Mark!.Status == RowStatus.Pass);
        }
    }

    [Fact]
    public void A_row_is_a_pass_only_where_the_checker_measured_it_and_it_complies()
    {
        var m = Model(Tree());
        NeverAFalsePass(m);
        var rows = Layout(m, AllOpen(m)).OfType<ListRowEntry>().ToDictionary(e => e.Row.Row.Id, e => e.Mark!);
        Assert.Equal(RowStatus.Pass, rows["d2"].Status);
        Assert.Equal(RowStatus.Pass, rows["f2"].Status);              // this place complies; its rule fails elsewhere
        Assert.Equal(RowStatus.Fail, rows["d1"].Status);
        Assert.Equal((RowStatus.NeedsYou, (NeedsTag?)NeedsTag.Answer), (rows["d3"].Status, rows["d3"].Tag));
        Assert.Equal(RowStatus.ByHand, rows["d4"].Status);
        // met as stated and doesn't apply: grey, saying why, never green
        Assert.Equal((RowStatus.NotChecked, PaneTree.MetAsStatedWhy), (rows["e2"].Status, rows["e2"].Why));
        Assert.Equal((RowStatus.NotChecked, PaneTree.NotApplicableWhy), (rows["e3"].Status, rows["e3"].Why));
        // the verdict of each kind, read alone: green for the checker's "complies" alone
        var work = m.Views!.Work;
        foreach (var verdict in Enum.GetValues<Verdict>())
        {
            var row = new ResultRow("x", "x", verdict, "w", ResultRows.ToneOf(verdict, Verdicts.Word(verdict)), null, null, null, null, [], []);
            Assert.Equal(verdict == Verdict.Complies, PaneTree.MarkOf(row, work, new Dictionary<string, FixKind>(), 0).Status == RowStatus.Pass);
        }
        // a "complies" in a word the add-in doesn't know is amber in the pane: never green here
        var unknown = new ResultRow("x", "x", Verdict.Complies, "complies?", Tone.Review, null, null, null, null, [], []);
        Assert.NotEqual(RowStatus.Pass, PaneTree.MarkOf(unknown, work, new Dictionary<string, FixKind>(), 0).Status);
        // once the model changed, no row is drawn green: its placed status is stale
        var stale = ResultRows.Stale(m, At);
        Assert.All(Layout(stale, AllOpen(stale)).OfType<ListRowEntry>(), e => Assert.Equal(PanelStatus.Stale, e.Row.Status));
        // the add-in colours a row its tree status when current, its stale colour once stale (GOD-12 item 5: never the
        // pass green on a stale row)
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsList.cs"), Encoding.UTF8);
        Assert.Contains("        if (mark is not null)\n            bar.SetResourceReference(S.Shape.FillProperty, stale ? PaneTree.StaleColour(mark.Status) : PaneTree.Colour(mark.Status));",
                        view.Replace("\r\n", "\n"), StringComparison.Ordinal);
    }

    /// <summary>GOD-12 item 5: once the results are out of date, a Fail, Needs you or Check-by-hand edge keeps its hue
    /// dimmed, and a Pass (or Not checked) edge is the stale grey: never green, never a hatch.</summary>
    [Fact]
    public void An_out_of_date_edge_keeps_fail_needs_and_by_hand_dimmed_and_is_never_green()
    {
        Assert.Equal(PanelTokens.TreeFailStale, PaneTree.StaleColour(RowStatus.Fail));
        Assert.Equal(PanelTokens.TreeNeedsStale, PaneTree.StaleColour(RowStatus.NeedsYou));
        Assert.Equal(PanelTokens.TreeByHandStale, PaneTree.StaleColour(RowStatus.ByHand));
        Assert.Equal(PanelTokens.StatusStaleBar, PaneTree.StaleColour(RowStatus.Pass));       // the bar grey, never the text ink
        Assert.Equal(PanelTokens.StatusStaleBar, PaneTree.StaleColour(RowStatus.NotChecked)); // (review round 2)
        foreach (var theme in new[] { PanelTheme.Light, PanelTheme.Dark })
        {
            var c = PanelTokens.Colours(theme);
            var green = new[] { PanelTokens.TreePass, PanelTokens.TreePassInk, PanelTokens.StatusPass, PanelTokens.StatusPassGlyph }.Select(t => c[t]).ToList();
            foreach (var s in Enum.GetValues<RowStatus>())
            {
                var colour = c[PaneTree.StaleColour(s)];
                Assert.DoesNotContain(colour, green);
                Assert.NotEqual(c[PaneTree.Colour(s)], colour);                 // dimmed or grey: never the current edge
            }
            // each dimmed edge keeps its own hue: red stays reddest, blue bluest
            Rgb Of(RowStatus s) => c[PaneTree.StaleColour(s)];
            Assert.True(Of(RowStatus.Fail).R > Of(RowStatus.Fail).G && Of(RowStatus.Fail).R > Of(RowStatus.Fail).B);
            Assert.True(Of(RowStatus.ByHand).B > Of(RowStatus.ByHand).R && Of(RowStatus.ByHand).B > Of(RowStatus.ByHand).G);
            Assert.True(Of(RowStatus.NeedsYou).R > Of(RowStatus.NeedsYou).B && Of(RowStatus.NeedsYou).G > Of(RowStatus.NeedsYou).B);
        }
        // the add-in: the tree line's edge too, and no hatch left anywhere in the pane
        string Addin(string f) => File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", f), Encoding.UTF8).Replace("\r\n", "\n");
        Assert.Contains("bar.SetResourceReference(S.Shape.FillProperty, stale ? PaneTree.StaleColour(edge) : PaneTree.Colour(edge));", Addin("ResultsList.cs"), StringComparison.Ordinal);
        foreach (var f in new[] { "ResultsList.cs", "ResultsView.cs", "CauseCardsView.cs", "DetailView.cs", "PanelLook.cs" })
        {
            Assert.DoesNotContain("StaleHatch", Addin(f), StringComparison.Ordinal);
            Assert.DoesNotContain("LinearGradientBrush", Addin(f), StringComparison.Ordinal);
        }
    }

    // ---- rule 4: never "Complies" while anything is open -------------------------------------------------------------

    [Fact]
    public void The_verdict_never_complies_while_a_button_counts_anything_open()
    {
        // the checker says "needs review" whenever a result is open (it refuses "complies" over one: WorkerProtocolException);
        // the pane's own verdict must never say Complies over them, whatever the counts
        foreach (var r in new[]
                 {
                     Tree(),
                     Answer("needs_review", In(Bc, "10", "W", UxAnswers.Item("d2", "complies")), In(Bc, "10", "L", UxAnswers.Item("d4", "needs_review"), "confirm")),
                     Answer("needs_review", In(Bc, "10", "W", UxAnswers.Item("d2", "complies")), In(Bc, "10", "S", UxAnswers.Item("d3", "needs_review"), "q")),
                 })
        {
            var m = Model(r);
            var b = PaneTree.Buttons(m.Views!.Work);
            Assert.True(b.Fail + b.NeedsYou + b.ByHand > 0);
            Assert.NotEqual(CalmPane.ComplyTitle, CalmPane.Verdict(m, At).Title);
            AssertAddsUp(m);
        }
        // only passes: it may comply
        var pass = Model(Answer("complies", In(Bc, "10", "W", UxAnswers.Item("d2", "complies"))));
        Assert.Equal(new StatusCounts(0, 0, 0, 1), PaneTree.Buttons(pass.Views!.Work));
        Assert.Equal(CalmPane.ComplyTitle, CalmPane.Verdict(pass, At).Title);
    }

    // ---- rule 5: one question, one answer -----------------------------------------------------------------------------

    private static IReadOnlyList<SetupField> Fields() =>
        SetupScreen.Build(new RevitModel { Document = "apartment.rvt", Marked = [], ProjectMarks = new Dictionary<Guid, MarkValue>() }, [], null).Fields;

    /// <summary>Review round 1 of GOD-12 PR 7: a result asking two questions or more has each drawn in the tree
    /// "Answer N questions" opens (the Needs input filter at the result; the Questions filter before GOD-20), each once on its own line, the keyboard on the
    /// first; only its first was drawn, and with the flat list gone the second could be reached nowhere.</summary>
    [Fact]
    public void Every_question_a_result_asks_is_in_the_tree_answer_opens()
    {
        var node = JsonNode.Parse(File.ReadAllText(Path.Combine(UxAnswers.Here, "answers", "four_unit_apartment_check_answer.json"), Encoding.UTF8))!["result"]!.AsObject();
        var m = Model(UxAnswers.Parse(node));
        var fields = Fields();
        var draft = new SetupDraft();
        var byRow = PaneTree.QuestionsByRow(m.Views!, fields, draft);
        var (id, mine) = byRow.Where(kv => kv.Value.Count > 1 && CalmPane.AnswerWay(m.Views!, kv.Key, fields, draft) is not null)
                              .Select(kv => (kv.Key, kv.Value)).First();
        Assert.Equal(mine.Count, mine.Select(q => q.Card.Key).Distinct(StringComparer.Ordinal).Count());
        var way = CalmPane.AnswerWay(m.Views!, id, fields, draft)!.Value;
        var there = Layout(m, way.Keys.ToHashSet(), fields, draft);
        var drawn = there.OfType<QuestionEntry>().Where(q => q.Question.Card.Rows.Any(r => r.Id == id)).Select(q => q.Question.Card.Key).ToList();
        Assert.Superset(mine.Select(q => q.Card.Key).ToHashSet(StringComparer.Ordinal), drawn.ToHashSet(StringComparer.Ordinal));
        // each question its own line: no two lines share a key
        var keys = there.OfType<QuestionEntry>().Select(q => q.Key).ToList();
        Assert.Equal(keys.Count, keys.Distinct(StringComparer.Ordinal).Count());
        // the keyboard on its first question when the result's own row asks it, else on its row
        var at = CalmPane.AnswerFocus(there, id);
        Assert.True(at >= 0 && (there[at] is QuestionEntry q0 && q0.Key.StartsWith(CalmPane.OnRowPrefix(id), StringComparison.Ordinal)
                                || there[at] is ListRowEntry { Row.Row.Id: var rid } && rid == id));
    }

    [Fact]
    public void A_question_answered_on_one_row_is_answered_for_every_row_that_asks_it()
    {
        var node = JsonNode.Parse(File.ReadAllText(Path.Combine(UxAnswers.Here, "answers", "four_unit_apartment_check_answer.json"), Encoding.UTF8))!["result"]!.AsObject();
        var m = Model(UxAnswers.Parse(node));
        var fields = Fields();
        var open = AllOpen(m, PaneFilter.All, fields);
        var before = Layout(m, open, fields, new SetupDraft());
        // a question with a field asked on rows in more than one section
        var onRows = before.OfType<QuestionEntry>().Where(q => q.OnRow && q.Question.Field is not null).ToList();
        var asked = onRows.GroupBy(q => q.Question.Field!.Mark.Guid).Where(g => g.Count() > 1).OrderByDescending(g => g.Count()).FirstOrDefault();
        Assert.NotNull(asked);
        var field = asked.First().Question.Field!;
        var card = asked.First().Question.Card;
        // every copy is the same question (one card, every row that asks it), so one answer is every copy's
        Assert.All(asked, q => Assert.Same(card, q.Question.Card));
        Assert.All(asked, q => Assert.Equal(field.Mark.Guid, q.Question.Field!.Mark.Guid));
        // every row that asks it, wherever it is listed, is under a copy of it (each section asks it once)
        var rowsShown = before.OfType<ListRowEntry>().Select(e => e.Row.Row.Id).ToHashSet(StringComparer.Ordinal);
        Assert.All(card.Rows.Where(r => rowsShown.Contains(r.Id)), r => Assert.Equal(RowStatus.NeedsYou, PaneTree.Count(m.Views!).Marks[r.Id].Status));
        // every copy says what an answer applies to, beside Save, before it is answered too (review round 1: brought in by
        // the first key typed, it drew the list again under the typing and took the keyboard from the box)
        Assert.Equal(asked.Count(), before.OfType<AnswerFootEntry>().Count(f => f.Note is not null && f.Questions.Single().Card == card));
        // answered on one row: every copy shows the answer chosen and says what it applies to, with one Save
        var draft = new SetupDraft();
        draft.Choose(field.Mark, field.Choices.FirstOrDefault()?.Value ?? "12");
        var after = Layout(m, open, fields, draft);
        var notes = after.OfType<AnswerFootEntry>().Where(f => f.Note is not null && f.Questions.Single().Card == card).ToList();
        Assert.Equal(asked.Count(), notes.Count);
        var books = PaneTree.BooksOf(m.Views!, CalmPane.BookOf(m.Views!), card.Rows);
        Assert.All(notes, n => Assert.Equal(PaneTree.AppliesWords(RuleCounts.Rules(card.Rows), books), n.Note));
        Assert.All(notes, n => Assert.Equal(1, ProjectQuestions.Unsaved(n.Saving(draft), draft)));
        Assert.StartsWith($"Your answer applies to all {RuleCounts.Rules(card.Rows)} rules that ask it", notes[0].Note, StringComparison.Ordinal);
        // an answer never changes the list's shape (a box typed in keeps the keyboard), and a pick shown more than once
        // draws the list again so every copy shows it: never one copy left saying "Choose…"
        Assert.False(ResultViewList.QuestionsDiffer(before, after));
        Assert.Equal(field.Kind is FieldKind.Choice or FieldKind.YesNo, ResultViewList.Redraws(before, after, field.Mark));
        // what Save writes is the one answer, once (one Ctrl+Z step: ProjectQuestions' Save)
        Assert.Equal([field.Mark.Guid], notes.SelectMany(n => n.Saving(draft)).Where(q => q.Field is { } f && draft.Changes(f))
                                             .Select(q => q.Field!.Mark.Guid).Distinct());
    }

    [Fact]
    public void A_typed_answer_on_a_row_never_draws_the_list_again_under_the_typing()
    {
        var node = JsonNode.Parse(File.ReadAllText(Path.Combine(UxAnswers.Here, "answers", "four_unit_apartment_check_answer.json"), Encoding.UTF8))!["result"]!.AsObject();
        var m = Model(UxAnswers.Parse(node));
        var fields = Fields();
        var open = AllOpen(m, PaneFilter.All, fields);
        var before = Layout(m, open, fields, new SetupDraft());
        var typed = before.OfType<QuestionEntry>().Select(q => q.Question.Field).OfType<SetupField>()
                          .FirstOrDefault(f => f.Kind is not (FieldKind.Choice or FieldKind.YesNo));
        Assert.NotNull(typed);
        foreach (var keys in new[] { "3", "35", "" })
        {
            var draft = new SetupDraft();
            draft.Choose(typed.Mark, keys);
            Assert.False(ResultViewList.Redraws(before, Layout(m, open, fields, draft), typed.Mark), $"typing \"{keys}\"");
        }
    }

    [Fact]
    public void Each_book_chapter_and_section_is_one_line_its_words_under_details_and_said_the_counts_unchanged()
    {
        var m = Model(Tree());
        var views = m.Views!;
        // every line is one line: in the tree, a node draws its name alone (never wrapped) beside its counts; the
        // words that were under it (which code governs, what its rules came to, what isn't checked yet, the scope note)
        // are drawn only off the tree (the compact lines, 2026-12-14)
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsList.cs"), Encoding.UTF8).ReplaceLineEndings("\n");
        Assert.Contains("Text = title, TextWrapping = tree ? W.TextWrapping.NoWrap : W.TextWrapping.Wrap,", view, StringComparison.Ordinal);
        Assert.Contains("        if (!tree && n.Note is { } note)", view, StringComparison.Ordinal);
        Assert.Contains("        if (!tree)\n            words.Children.Add(Ink(Typed(new C.TextBlock { Text = n.Line,", view, StringComparison.Ordinal);
        Assert.Contains("        if (n.Scope is { } scope)", view, StringComparison.Ordinal);       // a warning: kept under its book
        // the coverage text appears in Details: one line per code book, its title, governing note, counts' words and
        // what isn't checked yet, each word of its old sub-lines kept
        var top = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsView.cs"), Encoding.UTF8);
        Assert.Contains("foreach (var words in CalmPane.Coverage(views))", top, StringComparison.Ordinal);
        var coverage = CalmPane.Coverage(views);
        Assert.Equal(views.Code.Count, coverage.Count);
        foreach (var (b, said) in views.Code.Zip(coverage))
        {
            Assert.StartsWith(ResultViewList.Title(b) + ": ", said, StringComparison.Ordinal);
            foreach (var w in new[] { b.Note, b.Line }.Where(w => !string.IsNullOrWhiteSpace(w)))
                Assert.Contains(w!, said, StringComparison.Ordinal);
        }
        // the screen-reader name keeps the full words of every line
        foreach (var e in Layout(m, PaneTree.FailPaths(views).ToHashSet(StringComparer.Ordinal)).OfType<CodeNodeEntry>())
            foreach (var w in new[] { e.Node.Note, e.Node.Line, e.Node.Scope }.Where(w => !string.IsNullOrWhiteSpace(w)))
                Assert.Contains(w!, ResultViewList.Spoken(e), StringComparison.Ordinal);
        // the counts unchanged: every count still sums (the lines' counts, the buttons, the verdict line)
        AssertAddsUp(m);
    }

    [Fact]
    public void A_one_line_keeps_what_is_not_checked_in_grey_its_full_title_on_hover_and_the_metrics_measure_the_calm_pane()
    {
        // review round 1 of the compact lines, finding 1: a greyed line not checked yet never looks like one with
        // nothing to check, and a line with a part not checked says so beside its counts
        var notChecked = new CodeNode(CodeLevel.Chapter, "11", "ACCESSIBILITY", null, CodeState.NotCheckedYet, "Not checked by Gordium yet", true, [], []);
        var nothing = notChecked with { State = CodeState.NothingToCheck, Line = "Nothing to check here" };
        // GOD-12 item 6: a line not checked yet shows the tree's grey mark (–), its words on hover, never beside it; one
        // with nothing to check keeps its words, so the two never look alike
        Assert.Equal("–", PaneTree.Aside(notChecked));
        Assert.Equal(PaneTree.NotCheckedMark, PaneTree.Icon(RowStatus.NotChecked));              // the tree's own not-checked mark
        Assert.Equal("Not checked by Gordium yet", PaneTree.AsideTip(notChecked));
        Assert.Equal("Nothing to check here", PaneTree.Aside(nothing));
        Assert.Null(PaneTree.AsideTip(nothing));
        Assert.NotEqual(PaneTree.Aside(notChecked), PaneTree.Aside(nothing));
        // the full words stay in the screen-reader name (the line's own words)
        var spoken = ResultViewList.Spoken(new CodeNodeEntry(notChecked, "/0/1", 1, false, false, PanelStatus.NotChecked) { Counts = StatusCounts.Zero });
        Assert.Contains("Not checked by Gordium yet", spoken, StringComparison.Ordinal);
        var partly = notChecked with { Greyed = false, State = CodeState.Review, Line = "3 rules need review · 2 sections not checked yet" };
        Assert.Equal(PaneTree.PartNotChecked, PaneTree.Aside(partly));
        Assert.Equal(PaneTree.PartNotCheckedWords, PaneTree.AsideTip(partly));
        Assert.Null(PaneTree.Aside(partly with { Line = "3 rules need review" }));
        Assert.Null(PaneTree.AsideTip(partly with { Line = "3 rules need review" }));
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsList.cs"), Encoding.UTF8);
        Assert.Contains("if (PaneTree.Aside(n) is { } aside)", view, StringComparison.Ordinal);
        Assert.Contains("ToolTip = PaneTree.AsideTip(n),", view, StringComparison.Ordinal);
        // findings 2 and 4: the full title first in the tooltip, on the line and on its list item (the keyboard's) alike
        var e = new CodeNodeEntry(partly with { Title = "NUMBER OF EXITS AND EXIT ACCESS DOORWAYS AND MORE WORDS" }, "/0/0", 1, false, true, PanelStatus.Review) { Counts = new StatusCounts(0, 3, 0, 0) };
        var tip = ResultViewList.TreeTip(e);
        Assert.StartsWith("11 NUMBER OF EXITS AND EXIT ACCESS DOORWAYS AND MORE WORDS", tip, StringComparison.Ordinal);
        Assert.Contains("2 sections not checked yet", tip, StringComparison.Ordinal);
        Assert.Contains("line.ToolTip = tree ? ResultViewList.TreeTip(e) : ResultViewList.Tip(e);", view, StringComparison.Ordinal);
        Assert.Contains("internal override string? Tip => Entry.Counts is not null ? ResultViewList.TreeTip(Entry) : ResultViewList.Tip(Entry);", view, StringComparison.Ordinal);
        // finding 3: flow_metrics measures the calm pane's list (its filter read), not the plain layout
        var metrics = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "tools", "flow_metrics", "Program.cs"), Encoding.UTF8);
        Assert.Contains("Type.GetType(\"Gordium.Revit.Reading.CalmPane, Gordium.Revit.Reading\")?.GetMethod(\"Layout\")", metrics, StringComparison.Ordinal);
        Assert.Contains("var layout = lay(open);", metrics, StringComparison.Ordinal);
    }

    [Fact]
    public void Stale_results_turn_the_buttons_grey_and_a_lines_parts_not_checked_are_still_said()
    {
        var m = Model(Tree());
        Assert.False(Assert.IsType<FilterBarEntry>(Layout(m)[0]).Stale);
        var stale = ResultRows.Stale(m, At);
        Assert.True(Assert.IsType<FilterBarEntry>(Layout(stale)[0]).Stale);
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsList.cs"), Encoding.UTF8);
        // stale: the words muted, no fill, no status frame
        Assert.Contains("Ink(words, e.Stale ? PanelTokens.TextMuted", view, StringComparison.Ordinal);
        Assert.Contains("var fill = chosen && !e.Stale ? ", view, StringComparison.Ordinal);
        Assert.Contains("if (!e.Stale && status is { } sb)", view, StringComparison.Ordinal);
        // a line's counts count nothing not checked, met as stated or whose law didn't run: its own words are said by a
        // screen reader (review rounds 1 and 4) and, since the compact lines, shown under Details (CalmPane.Coverage)
        var book = m.Views!.Code.Single(b => b.Title == Bc) with { Line = "2 rules fail · 1 met (as you stated) · 3 sections not checked yet" };
        var line = new CodeNodeEntry(book, "/0", 0, false, true, PanelStatus.Fails) { Counts = new StatusCounts(2, 0, 0, 0), Edge = RowStatus.Fail };
        Assert.Contains("1 met (as you stated) · 3 sections not checked yet", ResultViewList.Spoken(line), StringComparison.Ordinal);
        Assert.Contains("1 met (as you stated) · 3 sections not checked yet", CalmPane.Coverage(m.Views with { Code = [book] }).Single(), StringComparison.Ordinal);
        // a question asked on its row opens nothing: no key of it toggled (review round 4)
        var asked = new QuestionEntry(new ProjectQuestion(new FixCard("k", FixKind.Answer, "Does the front door swing out?", null, null, [], []), null), "onrow|x", false, PanelStatus.Review) { OnRow = true };
        Assert.Null(ResultViewList.KeyToggles(asked, "Right"));
        Assert.Null(ResultViewList.KeyToggles(asked, "Enter"));
    }

    [Fact]
    public void Where_the_checker_tells_nothing_apart_needs_you_shows_its_rules_in_the_tree()
    {
        // no result in review asks anything: every rule in review waits on you (RuleWork.Told false), none is an ask
        var m = Model(Answer("needs_review", In(Bc, "10", "A", UxAnswers.Item("a1", "needs_review")), In(Bc, "11", "B", UxAnswers.Item("b1", "needs_review")),
                             In(Bc, "11", "C", UxAnswers.Item("c1", "does_not_comply"))));
        Assert.False(m.Views!.Work.Told);
        Assert.Equal(2, PaneTree.Buttons(m.Views.Work).NeedsYou);
        var needs = Layout(m, AllOpen(m));                      // under All: no Needs you view since GOD-12 item 7
        Assert.Equal(["a1", "b1"], needs.OfType<ListRowEntry>().Where(e => e.Mark!.Status == RowStatus.NeedsYou).Select(e => e.Row.Row.Id).Order(StringComparer.Ordinal));
        Assert.Contains(needs, e => e is ListRowEntry { Mark.Status: RowStatus.Fail });
        // review round 1 of GOD-20: each is under Architect review too (it was reachable under All alone), the fail too
        var review = Layout(m, AllOpen(m, PaneFilter.Review)).OfType<ListRowEntry>().ToList();
        Assert.Equal(["a1", "b1"], review.Where(e => e.Mark!.Status == RowStatus.NeedsYou).Select(e => e.Row.Row.Id).Order(StringComparer.Ordinal));
        Assert.Contains(review, e => e.Mark!.Status == RowStatus.Fail);
        AssertAddsUp(m);
    }

    /// <summary>Review round 1 of GOD-20: a place of a rule to check by hand that isn't checked yet is listed under
    /// Architect review (nothing hidden), yet keeps its own word: only a row itself waiting on the architect says
    /// "Architect review".</summary>
    [Fact]
    public void A_place_not_checked_yet_keeps_its_own_word_under_architect_review()
    {
        Assert.Equal(PaneTree.ReviewWord, PaneTree.RowWord(new TreeMark(RowStatus.ByHand, null, 0) { Ask = Job.Review }));
        Assert.Equal(PaneTree.ReviewWord, PaneTree.RowWord(new TreeMark(RowStatus.NeedsYou, null, 0) { Ask = Job.Review }));
        Assert.Equal(PaneTree.Word(RowStatus.NotChecked), PaneTree.RowWord(new TreeMark(RowStatus.NotChecked, null, 0) { Ask = Job.Review }));
        Assert.Equal(PaneTree.Word(RowStatus.Pass), PaneTree.RowWord(new TreeMark(RowStatus.Pass, null, 0) { Ask = Job.Review }));
    }

    [Fact]
    public void A_stale_row_never_says_its_last_status_as_current()
    {
        var pass = new TreeMark(RowStatus.Pass, null, 0, null);
        Assert.Equal("✓ Pass", PaneTree.StatusText(pass, false));
        var stale = PaneTree.StatusText(pass, true);
        Assert.StartsWith("◷ Stale", stale, StringComparison.Ordinal);
        Assert.DoesNotContain("✓", stale, StringComparison.Ordinal);
        Assert.Equal("Pass: Front door clear width", PaneTree.RowName(pass, false, "Front door clear width"));
        Assert.StartsWith(StatusLook.Word(PanelStatus.Stale), PaneTree.RowName(pass, true, "Front door clear width"), StringComparison.Ordinal);
        // the view draws and names a row by them (review round 2: a stale row read "✓ Pass", named "Pass: …")
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsList.cs"), Encoding.UTF8);
        Assert.Contains("Text = PaneTree.StatusText(mark, stale)", view, StringComparison.Ordinal);
        Assert.Contains("PaneTree.RowName(mark, stale, r.Name)", view, StringComparison.Ordinal);
    }

    [Fact]
    public void Under_a_filter_a_rule_of_several_places_is_never_one_line_saying_pass_for_a_rule_still_open()
    {
        // rule R complies at two places and waits on you at a third: open, counted under Needs you
        var m = Model(Answer("needs_review", In(Bc, "12", "R", UxAnswers.Item("r1", "complies", "Riser 1")),
                             In(Bc, "12", "R", UxAnswers.Item("r2", "complies", "Riser 2")),
                             In(Bc, "12", "R", UxAnswers.Item("r3", "needs_review", "Riser 3"), "q")));
        AssertAddsUp(m);
        Assert.Equal(new StatusCounts(0, 1, 0, 0), PaneTree.Buttons(m.Views!.Work));
        // with no filter: one line for the rule, its status the rule's own
        var all = Layout(m, AllOpen(m, PaneFilter.All));
        Assert.Equal(RowStatus.NeedsYou, Assert.Single(all.OfType<RuleLineEntry>()).Mark!.Status);
        // under Pass: each place its own row, its own status; no line speaking for the rule says Pass
        var passed = Layout(m, AllOpen(m, PaneFilter.Pass));
        Assert.DoesNotContain(passed, e => e is RuleLineEntry);
        Assert.Equal(["r1", "r2"], passed.OfType<ListRowEntry>().Select(e => e.Row.Row.Id).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void The_keyboard_reaches_every_filter_button_from_fail_to_all_and_keeps_the_one_it_pressed()
    {
        Assert.Equal(PaneFilter.Fail, PaneTree.Filters[0]);
        Assert.Equal(PaneFilter.All, PaneTree.Filters[^1]);
        var list = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsList.cs"), Encoding.UTF8);
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsView.cs"), Encoding.UTF8);
        // the buttons in their own order (All last, never put first in the bar), Tab moving between them, and a press
        // giving the keyboard back to the button pressed once the list is drawn again (review round 2)
        Assert.DoesNotContain("bar.Children.Insert(0, chip)", list, StringComparison.Ordinal);
        Assert.Contains("if (on is QuestionItem or FilterBarItem or RowItem && OwnKeys(e.OriginalSource)", view, StringComparison.Ordinal);
        Assert.Contains("            Relayout();\n            // the list drawn again took the button pressed with it: the keyboard back on that button (review round 2)\n            if (keyboard)\n                FocusFilter(pressed);",
                        view.ReplaceLineEndings("\n"), StringComparison.Ordinal);
    }

    [Fact]
    public void A_place_a_rule_doesnt_apply_to_never_greys_the_rule_or_section_counted_a_pass()
    {
        // rule R complies at two places and doesn't apply at a third: counted a pass (the counts rank "doesn't apply"
        // below complies), and so drawn: its line and its section's edge green, said "Pass" (review round 3)
        var m = Model(Answer("complies", In(Bc, "12", "R", UxAnswers.Item("r1", "complies", "Riser 1")),
                             In(Bc, "12", "R", UxAnswers.Item("r2", "complies", "Riser 2")),
                             In(Bc, "12", "R", UxAnswers.Item("r3", "not_applicable", "Riser 3"))));
        AssertAddsUp(m);
        Assert.Equal(new StatusCounts(0, 0, 0, 1), PaneTree.Buttons(m.Views!.Work));
        var all = Layout(m, AllOpen(m, PaneFilter.All));
        var line = Assert.Single(all.OfType<RuleLineEntry>());
        Assert.Equal(RowStatus.Pass, line.Mark!.Status);
        Assert.StartsWith("Pass: ", ResultViewList.Spoken(line), StringComparison.Ordinal);
        Assert.All(all.OfType<CodeNodeEntry>(), n => Assert.Equal(RowStatus.Pass, n.Edge));
        // the place itself stays grey, with why; a rule not applying anywhere is not checked
        Assert.Equal(RowStatus.NotChecked, PaneTree.Count(m.Views).Marks["r3"].Status);
        Assert.Equal(RowStatus.NotChecked, PaneTree.LineStatus([new TreeMark(RowStatus.NotChecked, null, 0, PaneTree.NotApplicableWhy)]));
    }

    [Fact]
    public void Stale_filter_buttons_are_named_as_the_last_checks()
    {
        var c = new StatusCounts(1, 2, 3, 140);
        Assert.Equal("Last check: ✓ Pass 140", PaneTree.ChipName(PaneFilter.Pass, c, stale: true, chosen: false));
        Assert.Equal("✓ Pass 140, chosen", PaneTree.ChipName(PaneFilter.Pass, c, stale: false, chosen: true));
        Assert.StartsWith("Last check: ", ResultViewList.Spoken(new FilterBarEntry(c, PaneFilter.All, Stale: true)), StringComparison.Ordinal);
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsList.cs"), Encoding.UTF8);
        Assert.Contains("SetName(chip, PaneTree.ChipName(f, e.Counts, e.Stale, chosen, e.Jobs));", view, StringComparison.Ordinal);
        Assert.Equal("Last check: Needs input 7", PaneTree.ChipName(PaneFilter.NeedsInput, c, stale: true, chosen: false, new JobCounts(1, 2, 1, 4, 9, 140)));
        Assert.Equal("Architect review 9, chosen", PaneTree.ChipName(PaneFilter.Review, c, stale: false, chosen: true, new JobCounts(1, 2, 1, 4, 9, 140)));
    }

    [Fact]
    public void Each_status_has_its_own_colour_red_amber_blue_green_and_grey()
    {
        // the design of 2026-12-14: Fail red, Needs you amber, Check by hand blue, Pass green, Not checked grey; since the
        // one palette (the redesign's Shared rules, Ben approved 2026-12-19) a status's mark and words are one hue, the
        // design's own hexes, lifted for Revit's dark theme
        var dark = PanelTokens.Colours(PanelTheme.Dark);
        Assert.Equal(("#FF8A80", "#FF8A80"), (dark[PaneTree.Colour(RowStatus.Fail)].ToString(), dark[PaneTree.Ink(RowStatus.Fail)].ToString()));
        Assert.Equal(("#F0B45A", "#F0B45A"), (dark[PaneTree.Colour(RowStatus.NeedsYou)].ToString(), dark[PaneTree.Ink(RowStatus.NeedsYou)].ToString()));
        Assert.Equal(("#8FB0FF", "#8FB0FF"), (dark[PaneTree.Colour(RowStatus.ByHand)].ToString(), dark[PaneTree.Ink(RowStatus.ByHand)].ToString()));
        Assert.Equal(("#6FD88A", "#6FD88A"), (dark[PaneTree.Colour(RowStatus.Pass)].ToString(), dark[PaneTree.Ink(RowStatus.Pass)].ToString()));
        Assert.Contains(PanelTokens.TextOn, t => t.Text == PanelTokens.TreeFailInk && t.On.Contains(PanelTokens.BgSelected) && t.On.Contains(PanelTokens.BgHover));
        Assert.Equal(PanelTokens.StatusNa, PaneTree.Colour(RowStatus.NotChecked));
        // the light theme: the same hues, each status its own
        var light = PanelTokens.Colours(PanelTheme.Light);
        var fail = light[PaneTree.Colour(RowStatus.Fail)];
        var needs = light[PaneTree.Colour(RowStatus.NeedsYou)];
        var hand = light[PaneTree.Colour(RowStatus.ByHand)];
        var pass = light[PaneTree.Colour(RowStatus.Pass)];
        Assert.True(fail.R > fail.G + 60 && fail.R > fail.B + 60, $"fail {fail}");
        Assert.True(needs.R > needs.B + 80 && needs.G > needs.B + 40, $"needs {needs}");
        Assert.True(hand.B > hand.R + 60 && hand.B > hand.G + 20, $"by hand {hand}");
        Assert.True(pass.G > pass.R + 50 && pass.G > pass.B + 30, $"pass {pass}");
        // the words, counts and buttons take them: the view's own lines
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsList.cs"), Encoding.UTF8);
        Assert.Contains("Ink(t, stale ? PanelTokens.TextMuted : PaneTree.Ink(st));", view, StringComparison.Ordinal);
        Assert.Contains("Ink(word, stale ? PanelTokens.TextMuted : PaneTree.Ink(mark.Status));", view, StringComparison.Ordinal);
        Assert.Contains("face.SetResourceReference(BackgroundProperty, fill);", view, StringComparison.Ordinal);
    }

    [Fact]
    public void A_check_with_a_fail_opens_on_the_fail_filter_else_on_all_its_verdict_and_counts_the_same()
    {
        // something fails: the pane opens on Fail (the coordinator's decision, 2026-12-14), the tree pruned to the fails
        var failing = Model(Tree());
        Assert.Equal(PaneFilter.Fail, PaneTree.OpensOn(failing.Views!));
        var verdict = CalmPane.Verdict(failing, At);
        var open = ResultViewList.OpenAtFirst(failing.Views!).ToHashSet(StringComparer.Ordinal);
        PaneTree.Choose(open, PaneTree.OpensOn(failing.Views!));
        var first = Layout(failing, open);
        Assert.Equal(PaneFilter.Fail, Assert.IsType<FilterBarEntry>(first[0]).Filter);
        // the fails as the numbered letter (GOD-28), each failing rule once, no tree rows beside it
        Assert.Equal(["d1", "f1"], first.OfType<FailItemEntry>().SelectMany(i => i.Fail.Rows).Select(r => r.Id).Order(StringComparer.Ordinal));
        Assert.Empty(first.OfType<ListRowEntry>());
        // the verdict and every count as with All
        Assert.Equal(verdict, CalmPane.Verdict(failing, At));
        Assert.Equal(new StatusCounts(2, 3, 1, 2), Assert.IsType<FilterBarEntry>(first[0]).Counts);
        AssertAddsUp(failing);
        // nothing fails: All
        var none = Model(Answer("needs_review", In(Bc, "10", "W", UxAnswers.Item("d2", "complies")), In(Bc, "10", "S", UxAnswers.Item("d3", "needs_review"), "q")));
        Assert.Equal(PaneFilter.All, PaneTree.OpensOn(none.Views!));
        // a check again keeps the architect's filter (Save and check again never takes them off their questions), but
        // Fail with nothing failing any more is All
        Assert.Equal(PaneFilter.NeedsInput, PaneTree.OpensOn(failing.Views!, PaneFilter.NeedsInput));
        Assert.Equal(PaneFilter.All, PaneTree.OpensOn(failing.Views!, PaneFilter.All));
        Assert.Equal(PaneFilter.All, PaneTree.OpensOn(none.Views!, PaneFilter.Fail));
        Assert.Equal(PaneFilter.Fail, PaneTree.OpensOn(failing.Views!, null));
        // the pane chooses it where a new check opens, from the filter on the project's check before
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsView.cs"), Encoding.UTF8);
        Assert.Contains("PaneTree.Choose(_openView, PaneTree.OpensOn(views, filterBefore));", view, StringComparison.Ordinal);
        Assert.Contains("var filterBefore = _shownCheck is { } shownBefore && shownBefore.Project == (content.Key ?? content.Project) ? PaneTree.FilterOf(_openView) : (PaneFilter?)null;", view, StringComparison.Ordinal);
        // the chosen, filled button: filled to its edge; where the keyboard is, the shared 2 px focus ring (no ring of its own)
        var list = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsList.cs"), Encoding.UTF8);
        Assert.DoesNotContain("IsKeyboardFocusWithin", list, StringComparison.Ordinal);
        Assert.Contains("face.SetResourceReference(C.Border.BorderBrushProperty, fill);", list, StringComparison.Ordinal);
    }

    [Fact]
    public void What_an_answer_applies_to_is_said_in_plain_words()
    {
        Assert.Equal("Your answer applies to the 1 rule that asks it, in the " + Bc + ".", PaneTree.AppliesWords(1, [Bc]));
        Assert.Equal($"Your answer applies to all 14 rules that ask it, in 2 code books ({Bc}; {Ebc}).", PaneTree.AppliesWords(14, [Bc, Ebc]));
    }
}
