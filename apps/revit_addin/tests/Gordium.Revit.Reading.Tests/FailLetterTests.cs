using System.Text;
using System.Text.Json;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The Results tab's top (GOD-28; Ben, 2026-12-20): the verdict as one line that always says its counts and what
/// isn't checked, "N to do" the two job buttons added, the fails as a numbered comment letter (FailLetter), a grey line
/// for each book a filter hides, and the Export menu saying the check it exports. Held on hand-made code trees and on the
/// real answers the pane tests read (the four-unit apartment, the house at 106, and the twelve-unit).
/// Each test fails when its part is taken out.</summary>
public sealed class FailLetterTests
{
    private static readonly WorkerAbout About = new("1.3", "gordium.site/1", new string('f', 64), new Dictionary<string, string>());
    private static readonly string Answers = Path.Combine(Env.Repo, "apps", "revit_addin", "tests", "Gordium.Revit.Reading.Tests", "answers");
    private static readonly DateTime At = new(2026, 12, 20, 21, 24, 0);

    private static ResultModel? Load(string file)
    {
        var path = Path.Combine(Answers, file);
        if (!File.Exists(MadeAnswers.Need(path)))
            return null;
        var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
        var r = CheckResult.Parse(new WorkerAnswer(doc.RootElement.GetProperty("result").Clone(), About));
        return ResultRows.Build(r, "New Construction", [], null) with { Views = ResultViews.Build(r, CheckSetChoice.All) };
    }

    /// <summary>The answers held: the four-unit (always made before the C# tests), the house at 106 (committed, one fail),
    /// and the twelve-unit (made before the C# tests too; missing, the test fails: MadeAnswers).</summary>
    private static IEnumerable<(string Name, ResultModel Model)> Real()
    {
        foreach (var file in new[] { "four_unit_apartment_check_answer.json", "ithaca_106_house_check_answer.json", "ithaca_106_house_after_check_answer.json",
                                     "twelve_unit_apartment_check_answer.json" })
            if (Load(file) is { } m)
            {
                // a made answer with no views is a failure, never one quietly left out (review round 2 of #578)
                Assert.True(m.Views is not null || !MadeAnswers.Made.ContainsKey(file), $"{file}: no views");
                if (m.Views is not null)
                    yield return (file, m);
            }
    }

    private static ResultRow Row(string id, string name, Verdict verdict, string? rule = null, string? section = null, RowFigure? figure = null,
                                 string? howFar = null, params string[] elements) =>
        new(id, name, verdict, verdict == Verdict.DoesNotComply ? "DOES NOT COMPLY" : "complies", verdict == Verdict.DoesNotComply ? Tone.Fails : Tone.Complies,
            null, howFar, null, section, [], elements) { Rule = rule, Figure = figure };

    private static CodeNode Node(CodeLevel level, string? number, string title, IReadOnlyList<CodeNode>? children = null, IReadOnlyList<ResultRow>? rows = null) =>
        new(level, number, title, null, CodeState.Review, "", false, children ?? [], rows ?? []);

    private static RowFigure Fig(double measured, double limit, string sign, string words) => new(measured, limit, "in", sign, 1, words);

    private static ResultViewsModel Model(params CodeNode[] books) => new("", "", [], books);

    // ---- the letter ------------------------------------------------------------------------------------------

    [Fact]
    public void One_book_numbers_each_failing_rule_once_in_section_order_with_no_letter_or_heading()
    {
        var narrow = Row("d47", "Level 3 › Door D47 · Door clear width", Verdict.DoesNotComply, "door_width", "BCNYS 1010.1.1",
                         Fig(29.5, 32, "≥", "29.5 in measured · ≥ 32 in needed"), "2.5 in short", "e47");
        var riserA = Row("s1", "Stair 1 · Stair riser height", Verdict.DoesNotComply, "riser", "BCNYS 1011.5.2",
                         Fig(7.25, 7, "≤", "7.25 in measured · ≤ 7 in allowed"), "0.25 in over", "e1");
        var riserB = Row("s2", "Stair 2 · Stair riser height", Verdict.DoesNotComply, "riser", "BCNYS 1011.5.2",
                         Fig(7.5, 7, "≤", "7.5 in measured · ≤ 7 in allowed"), "0.5 in over", "e2", "e1");
        var passes = Row("d1", "Level 1 › Door D1 · Door clear width", Verdict.Complies, "door_width", "BCNYS 1010.1.1");
        var book = Node(CodeLevel.Document, null, "2025 Building Code of New York State (BCNYS)", [
            Node(CodeLevel.Chapter, "10", "Means of egress", [
                Node(CodeLevel.Section, "1010", "Doors", rows: [narrow, passes]),
                Node(CodeLevel.Section, "1011", "Stairways", rows: [riserA, riserB]),
            ]),
        ]);
        var letter = FailLetter.Of(Model(book));
        Assert.Equal(["1", "2"], letter.Select(f => f.Number));
        Assert.False(FailLetter.Headed(letter));
        Assert.Equal("BCNYS", letter[0].Book);
        Assert.Equal("Door clear width", letter[0].Name);
        Assert.Equal("29.5 in measured · ≥ 32 in needed · 2.5 in short", letter[0].Figure!.Words);
        Assert.Equal(("29.5 in", " measured · ≥ 32 in needed"), (letter[0].Figure!.Measured, letter[0].Figure!.Rest));
        Assert.Equal("BCNYS 1010.1.1 · Level 3 › Door D47", letter[0].Where);
        // the section said once: left off the place line where the rule's name says it
        var named = FailLetter.Of(Model(Node(CodeLevel.Document, null, "B", [Node(CodeLevel.Section, "1", "S", rows: [
            narrow with { Name = "Level 3 › Door D47 · Door clear width (BCNYS 1010.1.1)", Section = "1010.1.1" }])])));
        Assert.Equal("Level 3 › Door D47", named.Single().Where);
        Assert.Equal("Show", letter[0].ShowWords);
        // a rule failing in two places is one item: its worst place (the least room) said "worst", Show selects both
        Assert.Equal("worst 7.5 in measured · ≤ 7 in allowed · 0.5 in over", letter[1].Figure!.Words);
        Assert.Equal("Show 2", letter[1].ShowWords);
        Assert.Equal(["e1", "e2"], letter[1].Elements);            // each element once
        Assert.Equal(2, letter[1].Rows.Count);
    }

    [Fact]
    public void Two_failing_books_head_their_fails_and_letter_their_numbers_never_two_books_one_letter()
    {
        CodeNode Book(string title, string id) => Node(CodeLevel.Document, null, title,
            [Node(CodeLevel.Section, "1", "S", rows: [Row(id, "Lot · " + id, Verdict.DoesNotComply, id)])]);
        var letter = FailLetter.Of(Model(Book("City of Ithaca Code, Chapter 325 Zoning", "z"), Book("2025 Building Code of New York State (BCNYS)", "b")));
        Assert.True(FailLetter.Headed(letter));
        Assert.Equal(["Z1", "B2"], letter.Select(f => f.Number));
        // two books of one kind: lettered by their place, never the same letter twice
        var same = FailLetter.Of(Model(Book("2025 Building Code of New York State (BCNYS)", "b1"), Book("2020 Building Code of Maine (MBC)", "b2")));
        Assert.Equal(["A1", "B2"], same.Select(f => f.Number));
        // a book with no fail: no heading, no letter for the other
        var one = FailLetter.Of(Model(Book("City of Ithaca Code, Chapter 325 Zoning", "z"),
                                      Node(CodeLevel.Document, null, "2025 Building Code of New York State (BCNYS)", [Node(CodeLevel.Section, "1", "S",
                                          rows: [Row("p", "p", Verdict.Complies)])])));
        Assert.Equal(["1"], one.Select(f => f.Number));
        Assert.False(FailLetter.Headed(one));
    }

    [Fact]
    public void A_figure_is_only_the_checkers_own_numbers_never_one_made_up()
    {
        // no figure, no proposed and required with a sign: no figure line (a yes/no rule)
        Assert.Null(FailLetter.Figure(Row("x", "x", Verdict.DoesNotComply)));
        var zoning = Row("z", "Lot coverage", Verdict.DoesNotComply, howFar: "3.3 points over") with
        { FigureLines = [new FigureLine(null, "28.3%", "measured", "≤ 25%")] };
        Assert.Equal("28.3% measured · ≤ 25% allowed · 3.3 points over", FailLetter.Figure(zoning)!.Words);
        // the measure's name said first where the checker names it (review round 2)
        Assert.Equal("Front yard: 18 ft measured · ≥ 25 ft needed",
            FailLetter.Figure(Row("y", "Yards", Verdict.DoesNotComply) with { FigureLines = [new FigureLine("Front yard", "18 ft", "measured", "≥ 25 ft")] })!.Words);
        // a limit with no sign ("permitted") says no figure
        Assert.Null(FailLetter.Figure(zoning with { FigureLines = [new FigureLine(null, "Two-family", "proposed", "permitted")] }));
        // places with no numbers to pick the worst by, saying different things: none said as the rule's
        var a = Row("a", "A · r", Verdict.DoesNotComply, "r") with { FigureLines = [new FigureLine(null, "28%", "measured", "≤ 25%")] };
        var b = Row("b", "B · r", Verdict.DoesNotComply, "r") with { FigureLines = [new FigureLine(null, "30%", "measured", "≤ 25%")] };
        var letter = FailLetter.Of(Model(Node(CodeLevel.Document, null, "Zoning", [Node(CodeLevel.Section, "1", "S", rows: [a, b])])));
        Assert.Null(letter.Single().Figure);
        // nor the checker's own figure words of one place said as the rule's (review round 1: the first place's were,
        // maybe not its worst); said once only where every place says the same
        var (a2, b2) = (a with { Figures = "28% · ≤ 25%" }, b with { Figures = "30% · ≤ 25%" });
        Assert.Null(FailLetter.Of(Model(Node(CodeLevel.Document, null, "Zoning", [Node(CodeLevel.Section, "1", "S", rows: [a2, b2])]))).Single().Figures);
        Assert.Equal("28% · ≤ 25%", FailLetter.Of(Model(Node(CodeLevel.Document, null, "Zoning", [Node(CodeLevel.Section, "1", "S",
            rows: [a2, b2 with { Figures = "28% · ≤ 25%" }])]))).Single().Figures);
    }

    [Fact]
    public void The_workers_figure_is_read_only_when_whole()
    {
        RowFigure? Of(string json) => RowFigure.Of(JsonDocument.Parse(json).RootElement);
        var f = Of("""{"figure": {"measured": 33.5, "limit": 32, "unit": "in", "sign": "≥", "readings": 3, "words": "worst 33.5 in measured · ≥ 32 in needed"}}""");
        Assert.Equal((33.5, 32.0, "≥", 3), (f!.Measured, f.Limit, f.Sign, f.Readings));
        Assert.Equal(1.5, f.Margin);
        Assert.Equal(-0.5, (f with { Sign = "≤", Measured = 32.5 }).Margin);
        Assert.Null(Of("""{"figure": {"measured": "33.5", "limit": 32, "sign": "≥", "words": "w"}}"""));
        Assert.Null(Of("""{"figure": {"measured": 33.5, "limit": 32, "sign": "=", "words": "w"}}"""));
        Assert.Null(Of("""{"figure": {"measured": 33.5, "limit": 32, "sign": "≥"}}"""));
        Assert.Null(Of("""{"how_far": "1.5 in to spare"}"""));
    }

    /// <summary>Safety rule 1 of the letter: on every real answer each failing rule is one item, each once, so the letter's
    /// count is the verdict's "N fail".</summary>
    [Fact]
    public void On_the_real_answers_the_letter_holds_every_failing_rule_once()
    {
        var failing = 0;
        foreach (var (name, m) in Real())
        {
            var letter = FailLetter.Of(m.Views!);
            var rules = letter.Select(f => f.Rows[0].RuleKey).ToList();
            Assert.True(rules.Distinct(StringComparer.Ordinal).Count() == rules.Count, name);
            Assert.True(m.Views!.Work.Fails.SetEquals(rules), $"{name}: {string.Join(", ", rules)} vs {string.Join(", ", m.Views.Work.Fails)}");
            Assert.All(letter, f => Assert.All(f.Rows, r => Assert.Equal(Verdict.DoesNotComply, r.Verdict)));
            if (m.Views.Work.Fails.Count > 0)
                Assert.StartsWith(m.Views.Work.Fails.Count == 1 ? "1 rule fails" : $"{m.Views.Work.Fails.Count} rules fail", CalmPane.Verdict(m, At).Line, StringComparison.Ordinal);
            failing += letter.Count;
        }
        Assert.True(failing > 0, "no real answer with a fail");
    }

    /// <summary>The letter sits above the tree under All and is the Fail filter's whole list, each book with no fail said
    /// in a grey line (a filter never hides a book silently); with nothing failing, the Fail filter says "No rules fail.".</summary>
    [Fact]
    public void The_letter_is_the_fail_filters_list_and_a_hidden_book_is_said()
    {
        var seen = 0;
        foreach (var (name, m) in Real())
        {
            var v = m.Views!;
            var placed = ResultList.Place(m);
            var fail = new HashSet<string>();
            PaneTree.Choose(fail, PaneFilter.Fail);
            // (an answer the calm pane doesn't draw, with no check sets: the older views, no letter)
            if (CalmPane.Layout(v, placed, fail, null, null, false) is not { } underFail)
            {
                MadeAnswers.NotLeftOut(name, "the calm pane draws nothing of it");
                continue;
            }
            var letter = FailLetter.Of(v);
            Assert.Equal(letter.Select(f => f.Number), underFail.OfType<FailItemEntry>().Select(e => e.Fail.Number));
            Assert.Empty(underFail.OfType<ListRowEntry>());                    // no tree rows: the letter lists them
            Assert.Equal(letter.Count == 0, underFail.OfType<NoFailsEntry>().Any());
            var tally = PaneTree.Count(v);
            var hidden = v.Code.Where(b => !tally.Holds(b, RowStatus.Fail) || b.Greyed).Select(b => FailLetter.BookName(b.Title)).ToList();
            Assert.Equal(hidden, underFail.OfType<HiddenBookEntry>().Select(h => h.Book));
            Assert.All(underFail.OfType<HiddenBookEntry>(), h => Assert.StartsWith(h.Book + ": no fails · ", h.Words, StringComparison.Ordinal));
            var underAll = CalmPane.Layout(v, placed, new HashSet<string>(), null, null, false)!;
            Assert.Equal(letter.Count, underAll.OfType<FailItemEntry>().Count());
            Assert.Contains(underAll.OfType<OverlineEntry>(), o => o.Words == OverlineEntry.TreeWords);
            Assert.Empty(underAll.OfType<HiddenBookEntry>());                  // All hides nothing
            Assert.Empty(underAll.OfType<NoFailsEntry>());
            Output($"{name}: {letter.Count} fails, hidden under Fail: {string.Join(" | ", underFail.OfType<HiddenBookEntry>().Select(h => h.Words))}");
            seen++;
        }
        Assert.True(seen > 0);
    }

    private static void Output(string line) => Console.WriteLine(line);

    /// <summary>Review round 1: with nothing to list, the Fail filter never says "No rules fail." under "Does not comply"
    /// (the checker's own) nor while fails sit in parts not shown; said as the last check's once stale.</summary>
    [Fact]
    public void With_no_fail_to_list_the_fail_filter_never_reassures_wrongly()
    {
        Assert.Equal(NoFailsEntry.NoneWords, NoFailsEntry.WordsFor(false, null));
        Assert.Equal(NoFailsEntry.CheckerWords, NoFailsEntry.WordsFor(true, null));
        Assert.DoesNotContain("No rules fail", NoFailsEntry.CheckerWords, StringComparison.Ordinal);
        Assert.Equal("No failing rule shown here. 2 rules fail in sets you've turned off", NoFailsEntry.WordsFor(false, "2 rules fail in sets you've turned off"));
        Assert.Equal("Last check: No rules fail.", ResultViewList.Spoken(new NoFailsEntry(NoFailsEntry.NoneWords, true)));
        Assert.Equal("Last check: BCNYS · 2 fail", ResultViewList.Spoken(new FailHeadEntry("BCNYS", 2, true)));
        // a lettered fail says its book, the heading not being a stop of its own (review round 2)
        var lettered = FailLetter.Of(Model(
            Node(CodeLevel.Document, null, "Zoning", [Node(CodeLevel.Section, "1", "S", rows: [Row("z", "Z · r", Verdict.DoesNotComply, "r")])]),
            Node(CodeLevel.Document, null, "BCNYS", [Node(CodeLevel.Section, "2", "T", rows: [Row("b", "B · q", Verdict.DoesNotComply, "q")])])));
        foreach (var f in lettered)
            Assert.StartsWith($"Fail {f.Number}, {f.Book}: ", ResultViewList.Spoken(new FailItemEntry(f, false)), StringComparison.Ordinal);
        // the pane passes the checker's own verdict in
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsView.cs"), Encoding.UTF8);
        Assert.Contains("checkerFails: _content?.Model?.State == Gordium.Worker.Verdict.DoesNotComply", view, StringComparison.Ordinal);
        foreach (var (name, m) in Real().Where(r => r.Model.Views!.Work.Fails.Count == 0))
        {
            var fail = new HashSet<string>();
            PaneTree.Choose(fail, PaneFilter.Fail);
            if (CalmPane.Layout(m.Views!, ResultList.Place(m), fail, null, null, false, checkerFails: true) is not { } laid)
            {
                MadeAnswers.NotLeftOut(name, "the calm pane draws nothing of it");
                continue;
            }
            var said = laid.OfType<NoFailsEntry>().Single();
            Assert.Equal(NoFailsEntry.CheckerWords, said.Words);
            Output($"{name}: {said.Words}");
        }
    }

    [Fact]
    public void A_hidden_books_line_says_what_the_filter_hides()
    {
        Assert.Equal("Zoning: no fails · 14 rules under other filters", FailLetter.HiddenWords("Zoning", PaneFilter.Fail, 14));
        Assert.Equal("Zoning: nothing needs input · 1 rule under other filters", FailLetter.HiddenWords("Zoning", PaneFilter.NeedsInput, 1));
        // a book never checked says so, never "no fails" (review round 2)
        Assert.Equal("BCNYS: not checked", FailLetter.HiddenWords("BCNYS", PaneFilter.Pass, 0));
        Assert.Equal("BCNYS: not checked", FailLetter.HiddenWords("BCNYS", PaneFilter.Fail, 0));
        // a book whose law didn't run says why (GOD-213), else that its law didn't run; a book partly checked as before
        Assert.Equal("BCNYS: not checked · its rules are being re-validated", FailLetter.HiddenWords("BCNYS", PaneFilter.Fail, 0, 0, 1, "its rules are being re-validated"));
        Assert.Equal("BCNYS: not checked · its rules didn't run on this check", FailLetter.HiddenWords("BCNYS", PaneFilter.Fail, 0, 0, 1));
        // drawn beside its "Not checked" chip, never said twice (wording review); any other line drawn as said
        Assert.Equal("BCNYS · why", FailLetter.DrawnWords(new HiddenBookEntry("BCNYS", "BCNYS: not checked · why", false) { LawDown = true }));
        // its chip on the same test as its words: "– Not checked" only where the words drop their own (one source)
        Assert.Equal("– Not checked", FailLetter.Chip(new HiddenBookEntry("BCNYS", "BCNYS: not checked · why", false) { LawDown = true }));
        Assert.Equal(PaneTree.HiddenWord, FailLetter.Chip(new HiddenBookEntry("Zoning", "Zoning: no fails · 14 rules under other filters", false)));
        Assert.Equal(PaneTree.HiddenWord, FailLetter.Chip(new HiddenBookEntry("BCNYS", "BCNYS: no fails · 3 rules", false) { LawDown = true }));
        Assert.Equal("BCNYS: not checked", FailLetter.DrawnWords(new HiddenBookEntry("BCNYS", "BCNYS: not checked", false)));
        Assert.Equal("BCNYS: no fails · 3 rules under other filters · 1 law didn't run", FailLetter.HiddenWords("BCNYS", PaneFilter.Fail, 3, 0, 1, "why"));
        // a book partly checked says its rules not checked too: no filter shows them (review round 4)
        Assert.Equal("BCNYS: no fails · 3 rules under other filters · 40 not checked", FailLetter.HiddenWords("BCNYS", PaneFilter.Fail, 3, 40));
        Assert.Equal("BCNYS: no fails · 3 rules under other filters · 1 law didn't run", FailLetter.HiddenWords("BCNYS", PaneFilter.Fail, 3, 0, 1));
        // and the tree passes them in: on the real answers, each hidden book's line says its rules not checked
        var said = 0;
        foreach (var (name, m) in Real())
        {
            var tally = PaneTree.Count(m.Views!);
            // the books' not checked are the verdict's, each once (review round 5: rules that don't apply were counted)
            IEnumerable<ResultRow> RowsOf(CodeNode n) => n.Rows.Concat(n.Children.SelectMany(RowsOf));
            var inTree = m.Views!.Code.SelectMany(RowsOf).Select(r => r.RuleKey).Where(m.Views.Work.NotChecked.Contains).Distinct().Count();
            Assert.Equal(inTree, m.Views.Code.Sum(b => tally.NotChecked[b]));
            var fail = new HashSet<string>();
            PaneTree.Choose(fail, PaneFilter.Fail);
            if (CalmPane.Layout(m.Views!, ResultList.Place(m), fail, null, null, false) is not { } laid)
            {
                MadeAnswers.NotLeftOut(name, "the calm pane draws nothing of it");
                continue;
            }
            foreach (var book in m.Views!.Code.Where(b => tally.NotChecked[b] > 0 && !tally.Counts[b].IsZero))
                if (laid.OfType<HiddenBookEntry>().FirstOrDefault(h => h.Book == FailLetter.BookName(book.Title)) is { } line)
                {
                    Assert.EndsWith($" · {tally.NotChecked[book]} not checked", line.Words, StringComparison.Ordinal);
                    said++;
                    Output($"{name}: {line.Words}");
                }
        }
        Output($"{said} hidden books' lines say their rules not checked");
        Assert.True(said > 0, "no hidden book with rules not checked on the real answers: the test checked nothing");
        Assert.Equal("BCNYS", FailLetter.BookName("2025 Building Code of New York State (BCNYS)"));
        Assert.Equal("City of Ithaca Code, Chapter 325 Zoning", FailLetter.BookName("City of Ithaca Code, Chapter 325 Zoning"));
    }

    // ---- the one-line verdict --------------------------------------------------------------------------------

    /// <summary>Ben, 2026-12-20: the verdict on one line, its title then its counts; GOD-121: each count the button's, in
    /// rules ("Does not comply · 2 rules fail · 253 need input · 253 for architect review · 8 not checked yet"), and what
    /// isn't checked always said.</summary>
    [Fact]
    public void The_verdict_is_one_line_its_counts_the_buttons_and_its_not_checked_always_said()
    {
        foreach (var (name, m) in Real())
        {
            var verdict = CalmPane.Verdict(m, At);
            var line = CalmPane.OneLine(verdict, CalmPane.Showing(m, verdict));
            Assert.StartsWith(verdict.Title + " · ", line, StringComparison.Ordinal);
            Assert.DoesNotContain("\n", line, StringComparison.Ordinal);
            var work = m.Views!.Work;
            var buttons = PaneTree.Buttons(work);
            if (work.Told && buttons.NeedsYou > 0)
                Assert.Matches($@" ({buttons.NeedsYou}|{RuleCounts.RulesWords(buttons.NeedsYou)}) needs? input", line);
            if (work.Told && buttons.ByHand > 0)
                Assert.Matches($@" ({buttons.ByHand}|{RuleCounts.RulesWords(buttons.ByHand)}) for architect review", line);
            Assert.DoesNotContain(" to do", line, StringComparison.Ordinal);
            var notChecked = work.NotChecked.Count - work.NotCheckedBooks.Count;
            if (notChecked > 0)
                Assert.Contains($"{notChecked} not checked yet", line, StringComparison.Ordinal);
            foreach (var book in work.NotCheckedBooks)
                Assert.Contains(book, line, StringComparison.Ordinal);
            // never Complies while anything is open, unchecked or left out
            if (work.Open > 0 || m.Views.Sets is { IsAll: false })
                Assert.DoesNotContain(CalmPane.ComplyTitle, line, StringComparison.Ordinal);
            Output($"{name}: {line}");
        }
        Assert.Equal("Does not comply · 2 rules fail · 253 need input · 253 for architect review",
                     CalmPane.OneLine(new PaneVerdict(CalmPane.DoesNotComply, "2 rules fail · 253 need input · 253 for architect review", PanelStatus.Fails)));
        Assert.Equal("Needs review · 1 rule needs input · Showing zoning only",
                     CalmPane.OneLine(new PaneVerdict(CalmPane.NeedsReview, "1 rule needs input", PanelStatus.Review), CalmPane.ShowingZoningOnly));
        Assert.Equal("Needs review", CalmPane.OneLine(new PaneVerdict(CalmPane.NeedsReview, "", PanelStatus.Review)));
    }

    /// <summary>A rule not checked keeps the verdict off Complies, and the line says it (never only under Details).</summary>
    [Fact]
    public void A_rule_not_checked_keeps_the_line_off_complies_and_says_it()
    {
        var work = new RuleWork(new HashSet<string>(), 0, new HashSet<string>(), new HashSet<string>(), new HashSet<string> { "n1", "n2", "n3" },
                                [new RuleTally(Verdict.Complies, 11, 11)]);
        Assert.True(work.Open > 0);
        Assert.Equal("3 rules not checked yet", CalmPane.CountLine(work));
        Assert.Equal("1 rule fails · 1 needs input · 2 for architect review · 3 not checked yet",
                     CalmPane.CountLine(work with { Fails = new HashSet<string> { "f" }, FromYou = new HashSet<string> { "q" },
                                                    ByHand = new HashSet<string> { "r1", "r2" } }));
    }

    // ---- the foot --------------------------------------------------------------------------------------------

    [Fact]
    public void The_export_menu_says_the_check_it_exports()
    {
        Assert.Equal("From the check at 21:24 · Does not comply", PaneWords.ExportFrom(At, CalmPane.DoesNotComply, stale: false));
        Assert.Equal("From the check at 21:24, before the model changed", PaneWords.ExportFrom(At, CalmPane.DoesNotComply, stale: true));
        Assert.Equal("From the check at 21:24, before the check you cancelled", PaneWords.ExportFrom(At, CalmPane.DoesNotComply, stale: true, StaleReason.Cancelled));
        // one secondary button in the foot (Check again is the screen's one primary, in the header), greyed while a check runs
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsView.cs"), Encoding.UTF8);
        Assert.Contains("private bool ExportEnabled => PaneWords.ActionsOpen(CheckRuns);", view, StringComparison.Ordinal);
        Assert.DoesNotContain("Content = \"Export to Excel\"", view, StringComparison.Ordinal);
        Assert.DoesNotContain("new C.Button { Content = \"Summary\"", view, StringComparison.Ordinal);
        // review round 1: the menu in the pane's theme (dark too), and which check it exports said on the button
        Assert.Contains("menu.SetResourceReference(C.Control.BackgroundProperty, PanelTokens.BgSurface);", view, StringComparison.Ordinal);
        Assert.Contains("W.Automation.AutomationProperties.SetName(_exportButton, \"Export: \" + words);", view, StringComparison.Ordinal);
    }
}
