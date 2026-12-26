using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Gordium.Worker;
using Xunit;
using Xunit.Abstractions;

namespace Gordium.Revit.Reading.Tests;

/// <summary>GOD-121 (Ben, 2026-12-21): one count per filter, the same everywhere. Each filter (Fail, Needs input, Architect
/// review, Pass) counts rules, each rule once (<see cref="PaneTree.FilterRules"/>): its button, the tree's lines under it,
/// the rules it lists, the verdict line, the saved Summary and Excel say one number. Before, on the twelve-unit apartment,
/// Needs input said 121 on its button (jobs), ?244 in the tree (rules) and listed 91 rows. Run on the apartments' real
/// answers (both made before the C# tests, as CI makes them: MadeAnswers.Need, a missing one failing and saying how to make it);
/// each test fails if any one of the six places counts something else. Also pinned here: a row the checker decided
/// ("doesn't apply", "met as you stated") says so, never "Not checked", and what Gordium checks is said from what the
/// check covered, never typed in.</summary>
public sealed class OneCountPerFilterTests(ITestOutputHelper output)
{
    private static readonly DateTime At = new(2026, 12, 21, 9, 30, 0);
    private static readonly WorkerAbout About = new("1.3", "gordium.site/1", new string('f', 64), new Dictionary<string, string>());
    private static readonly string Answers = Path.Combine(Env.Repo, "apps", "revit_addin", "tests", "Gordium.Revit.Reading.Tests", "answers");

    private static IEnumerable<(string Name, string File, ResultModel Model)> Apartments()
    {
        foreach (var (name, file) in new[] { ("four-unit", "four_unit_apartment_check_answer.json"), ("twelve-unit", "twelve_unit_apartment_check_answer.json") })
        {
            // a made answer, held to exist (#578: never a test skipping quietly; missing, it says how to make it)
            var path = MadeAnswers.Need(Path.Combine(Answers, file));
            var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
            var r = CheckResult.Parse(new WorkerAnswer(doc.RootElement.GetProperty("result").Clone(), About));
            yield return (name, path, ResultRows.Build(r, "New Construction", [], null) with { Views = ResultViews.Build(r, CheckSetChoice.All) });
        }
    }

    private static IReadOnlyList<ListEntry> Layout(ResultModel m, IReadOnlySet<string> open) =>
        CalmPane.Layout(m.Views!, ResultList.Place(m), open, null, null, false)!;

    /// <summary>Every key the list opens under <paramref name="filter"/>: every book, chapter, section, rule line and group.</summary>
    private static HashSet<string> AllOpen(ResultModel m, PaneFilter filter)
    {
        var open = new HashSet<string>();
        PaneTree.Choose(open, filter);
        for (var i = 0; i < 10; i++)
            foreach (var e in Layout(m, open))
                if (e is CodeNodeEntry or RuleLineEntry or IssueGroupEntry && ResultViewList.KeyToggles(e, "Right") is { } k)
                    open.Add(k);
        return open;
    }

    // the number a line says before its words ("253 need input", "2 rules fail"), 0 where it says none
    private static int Said(string line, string words) =>
        Regex.Match(line, @"(\d+) (?:rules? )?(?:" + words + ")") is { Success: true } x ? int.Parse(x.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;

    private static string WordsOf(PaneFilter f) => f switch
    {
        PaneFilter.Fail => "fails?",
        PaneFilter.NeedsInput => "needs? input",
        PaneFilter.Review => "for architect review",
        _ => "(?:comply|complies|meets? the code)",
    };

    // Excel's line: the checker's own copy of the pane's verdict line (present.export_line), on every tab that gives the
    // check's count (the Check tab's title, the zoning worksheet's line, Codes summary)
    private const string ExcelLine = """
import json, sys
from design_checker import present
view = json.load(open(sys.argv[1], encoding="utf-8"))["result"]["view"]
sys.stdout.write(present.export_line(view))
""";

    [Fact]
    public void Each_filter_says_one_count_on_its_button_tree_list_line_summary_and_excel()
    {
        var seen = 0;
        foreach (var (name, file, m) in Apartments())
        {
            seen++;
            var v = m.Views!;
            var work = v.Work;
            var buttons = PaneTree.Buttons(work);
            var tally = PaneTree.Count(v);
            var verdict = CalmPane.Verdict(m, At);
            var html = ComplianceSummary.Html(m, name, At, At);
            var excel = Env.RunCode(ExcelLine, file).Trim();
            // the Summary and Excel say the pane's verdict line, word for word
            Assert.Contains("<p id=\"verdict-counts\">" + WebUtility.HtmlEncode(CalmPane.Printed(verdict.Line)) + "</p>", html, StringComparison.Ordinal);
            Assert.Equal($"{verdict.Title}: {CalmPane.Printed(verdict.Line).Replace("the code books below show", "the Codes summary tab shows", StringComparison.Ordinal)}", excel);
            var summaryCounts = Regex.Match(html, "<p id=\"counts\" class=\"muted\">([^<]*)</p>").Groups[1].Value;
            var said = new List<string>();
            foreach (var f in PaneTree.Filters.Where(f => f != PaneFilter.All))
            {
                var button = PaneTree.FilterCount(f, buttons);
                var status = PaneTree.StatusOfRules(f)!.Value;
                // the button: its rules, each once
                Assert.Equal(PaneTree.FilterRules(f, work)!.Count, button);
                Assert.EndsWith($" {button}", PaneTree.ChipWords(f, buttons), StringComparison.Ordinal);
                // the tree: its books' lines add up to it, under All and under the filter itself
                Assert.Equal(button, tally.Total.Of(status));
                var open = AllOpen(m, f);
                var lay = Layout(m, open);
                if (f == PaneFilter.Fail)
                {
                    // the Fail filter's list is the fails' letter: one item per failing rule
                    Assert.Equal(button, lay.OfType<FailItemEntry>().Count());
                }
                else
                {
                    var books = lay.OfType<CodeNodeEntry>().Where(e => e.Depth == 0).ToList();
                    Assert.Equal(button, books.Sum(b => b.Counts!.Of(status)));
                    // and every line under the filter counts its filter's rules alone (and the fails, always shown)
                    Assert.All(lay.OfType<CodeNodeEntry>(), e => Assert.Equal(PaneTree.Shown(e.Counts!, f), e.Counts));
                    // the list: the rules it lists, the fails' rules set apart (every fail stays shown: safety rule 2)
                    var listed = lay.OfType<ListRowEntry>().Select(e => e.Row.Row.RuleKey)
                                    .Concat(lay.OfType<IssueGroupEntry>().SelectMany(g => g.Group.Rows.Select(r => r.RuleKey)))
                                    .Concat(lay.OfType<RuleLineEntry>().Select(l => l.Rule))
                                    .Where(r => !work.Fails.Contains(r)).Distinct(StringComparer.Ordinal).ToList();
                    Assert.True(button == listed.Count, $"{name} {f}: button {button}, {listed.Count} rules listed");
                    Assert.All(listed, r => Assert.Contains(r, PaneTree.FilterRules(f, work)!));
                }
                // the verdict line (the Summary's and Excel's, above) says it, the passes said in the Summary's counts
                if (f == PaneFilter.Pass)
                    Assert.Equal(button, Said(summaryCounts, WordsOf(f)));
                else
                    Assert.Equal(button, Said(verdict.Line, WordsOf(f)));
                said.Add($"{f} {button}");
            }
            output.WriteLine($"{name}: {string.Join(" · ", said)} | {verdict.Title} · {verdict.Line} | Excel: {excel}");
        }
        Assert.True(seen >= 1, "no apartment answer made (make_apartment_answer.py)");
    }

    /// <summary>A rule's places in review split between the two job filters exactly: each rule in review is under Needs
    /// input or Architect review, never both, never neither (an open question about the law is Architect review's, as
    /// GOD-20 filed it); the checker's ask kinds decide it (<see cref="ResultViews.NeedsInput(FixKind)"/>, the same test
    /// <see cref="PaneJobs.JobOf"/> files a job under Needs input by).</summary>
    [Fact]
    public void The_rules_in_review_split_once_between_needs_input_and_architect_review()
    {
        foreach (var kind in Enum.GetValues<FixKind>())
        {
            var card = new FixCard("k", kind, "h", null, null, [], []);
            if (PaneJobs.JobOf(card) is { } job)
                Assert.Equal(ResultViews.NeedsInput(kind), job != Job.Review);
        }
        Assert.False(ResultViews.NeedsInput(FixKind.OpenQuestion));
        foreach (var (name, _, m) in Apartments())
        {
            var work = m.Views!.Work;
            var input = PaneTree.FilterRules(PaneFilter.NeedsInput, work)!;
            var review = PaneTree.FilterRules(PaneFilter.Review, work)!;
            Assert.False(input.Overlaps(review), name);
            Assert.Equal(work.FromYou.Count + work.ByHand.Count, input.Count + review.Count);
            Assert.False(input.Overlaps(work.Fails) || review.Overlaps(work.Fails) || work.Passes.Overlaps(input) || work.Passes.Overlaps(review), name);
        }
    }

    /// <summary>A row the checker decided isn't one Gordium left unchecked: "○ Doesn't apply" and "= Met as you stated",
    /// grouped apart from what isn't checked, never headed "– Not checked" (PaneTree.cs before GOD-121); "–" means only that
    /// Gordium didn't check it.</summary>
    [Fact]
    public void A_row_that_doesnt_apply_or_is_met_as_stated_says_so_never_not_checked()
    {
        var na = new TreeMark(RowStatus.NotChecked, null, 0, PaneTree.NotApplicableWhy);
        var met = new TreeMark(RowStatus.NotChecked, null, 0, PaneTree.MetAsStatedWhy);
        var not = new TreeMark(RowStatus.NotChecked, null, 0);
        Assert.Equal("○ Doesn't apply", PaneTree.StatusText(na, false));
        Assert.Equal("= Met as you stated", PaneTree.StatusText(met, false));
        Assert.Equal("– Not checked", PaneTree.StatusText(not, false));
        Assert.Null(PaneTree.WhyWords(na));                    // its word says it: no second line saying it again
        Assert.Equal(PaneTree.MetAsStatedWhy, PaneTree.WhyWords(met));
        var seen = 0;
        foreach (var (name, _, m) in Apartments())
        {
            var lay = Layout(m, AllOpen(m, PaneFilter.All));
            foreach (var e in lay.OfType<ListRowEntry>().Where(e => e.Row.Row.Verdict is Verdict.NotApplicable or Verdict.MetAsStated))
            {
                seen++;
                Assert.DoesNotContain("Not checked", PaneTree.StatusText(e.Mark!, false), StringComparison.Ordinal);
            }
            // a group of them says the same (it was headed "– Not checked")
            foreach (var g in lay.OfType<IssueGroupEntry>().Where(g => g.Group.Rows.All(r => r.Verdict is Verdict.NotApplicable or Verdict.MetAsStated)))
                Assert.DoesNotContain("Not checked", IssueGroups.Head(g.Group, false), StringComparison.Ordinal);
            output.WriteLine($"{name}: {seen} rows that don't apply or are met as stated");
        }
        Assert.True(seen > 0);
        // a group of places that don't apply (three of one rule, one reason) is headed so too (review round 1: its head
        // was made without its why and said "– Not checked")
        var (_, _, four) = Apartments().First();
        var naRow = four.Views!.Code.SelectMany(Rows).First(r => r.Verdict == Verdict.NotApplicable);
        var three = new[] { naRow with { Id = "na1", Rule = "na", FixedOn = null }, naRow with { Id = "na2", Rule = "na", FixedOn = null }, naRow with { Id = "na3", Rule = "na", FixedOn = null } };
        var grouped = IssueGroups.Of(three, r => new TreeMark(RowStatus.NotChecked, null, 0, PaneTree.NotApplicableWhy), "/0");
        var group = Assert.Single(grouped).Group!;
        Assert.StartsWith("○ Doesn't apply · 3 ", IssueGroups.Head(group, false), StringComparison.Ordinal);
    }

    /// <summary>What Gordium checks is said from what the check covered (Ben, 2026-12-21: never typed in): the code books'
    /// chapters and articles holding rules, by name, runs of numbers joined; a chapter brought in (Luke's Chapter 29,
    /// GOD-104) is named by itself.</summary>
    [Fact]
    public void What_gordium_checks_is_said_from_what_the_check_covered_and_a_chapter_brought_in_changes_it()
    {
        Assert.Equal("Building Code", CalmPane.ShortBookName("2025 Building Code of New York State (BCNYS)"));
        Assert.Equal("Zoning", CalmPane.ShortBookName("City of Ithaca Code, Chapter 325 Zoning (full text)"));
        Assert.Equal("Residential Code", CalmPane.ShortBookName("2025 Residential Code of New York State (RCNYS)"));
        foreach (var (name, _, m) in Apartments())
        {
            var v = m.Views!;
            var line = CalmPane.ScopeLine(v);
            Assert.NotNull(line);
            output.WriteLine($"{name}: {line}");
            Assert.EndsWith(" The rest of each code book is not part of this check.", line, StringComparison.Ordinal);
            // each chapter or article holding a result Gordium decided or flagged is named
            foreach (var book in v.Code.Where(b => !b.Greyed))
                foreach (var c in book.Children.Where(c => c.Level == CodeLevel.Chapter && c.Number is { Length: > 0 } && !c.Greyed
                                                           && Rows(c).Any(r => r.Verdict != Verdict.NotChecked)))
                    Assert.Matches($@"\b{Regex.Escape(c.Number!)}\b|\d+–\d+", line);
            // a chapter brought in (Chapter 29 of the Building Code: rules of its own) is named, the rest unchanged
            var bc = v.Code.First(b => b.Title.Contains("Building Code", StringComparison.Ordinal) && !b.Greyed);
            var ten = bc.Children.ToList().FindLastIndex(c => c.Number == "10");
            if (ten < 0)
                continue;
            var row = bc.Children[ten].Children.SelectMany(Rows).First();
            var ch29 = new CodeNode(CodeLevel.Chapter, "29", "PLUMBING SYSTEMS", null, CodeState.Review, "1 rule needs review", false, [], [row])
            { Kind = "chapter" };
            var more = v with { Code = [.. v.Code.Select(b => ReferenceEquals(b, bc) ? b with { Children = [.. bc.Children.Take(ten + 1), ch29, .. bc.Children.Skip(ten + 1)] } : b)] };
            var after = CalmPane.ScopeLine(more)!;
            Assert.NotEqual(line, after);
            Assert.Contains("chapters 3–10 and 29", after, StringComparison.Ordinal);
            Assert.Equal(line, after.Replace("chapters 3–10 and 29", "chapters 3–10", StringComparison.Ordinal));
            if (name == "twelve-unit")
                Assert.Equal("Gordium checks rules from Zoning articles II and V, and Building Code chapters 3–10. "
                             + "The rest of each code book is not part of this check.", line);
            // a book Gordium has no contents for (its rules in no numbered part) is named alone, never left out (review
            // round 1); a book whose rules are only of a law that didn't run is not said checked (GOD-31)
            var loose = new CodeNode(CodeLevel.Document, null, "2025 Existing Building Code of New York State (EBCNYS)", null, CodeState.Review,
                                     "1 rule needs review", false, [], [row]);
            Assert.EndsWith(", and Existing Building Code. The rest of each code book is not part of this check.",
                            CalmPane.ScopeLine(v with { Code = [.. v.Code, loose] }), StringComparison.Ordinal);
            var down = v with { Work = v.Work with { LawsDown = v.Work.LawsDown.Concat(bc.Children.SelectMany(Rows).Select(r => r.RuleKey)).ToHashSet(StringComparer.Ordinal) } };
            Assert.DoesNotContain("Building Code", CalmPane.ScopeLine(down) ?? "", StringComparison.Ordinal);
            // "Other results" (results of no book listed) is no code book: never named (review round 2)
            var other = loose with { Title = ResultViews.Unplaced };
            Assert.Equal(line, CalmPane.ScopeLine(v with { Code = [.. v.Code, other] }));
            // an answer that names no code book that ran (an older checker): nothing said, as the pane's line says nothing
            Assert.Null(CalmPane.ScopeLine(v with { Sets = v.Sets! with { Books = [] } }));
        }
        // nothing covered: nothing said
        Assert.Null(CalmPane.ScopeLine(new ResultViewsModel("", "", [], [])));
    }

    /// <summary>Review round 2: the sentence under Details and in the Summary says the split in the filters' words only of
    /// the whole check, whose counts are the buttons'; of part of it (some check sets off) in words of its own.</summary>
    [Fact]
    public void The_sentence_says_the_filters_words_only_with_the_buttons_numbers()
    {
        const string said = "Nothing fails yet. 970 rules need review: 421 need something from you and 549 are for you to confirm against the code.";
        Assert.Contains("421 rules need input and 549 rules are for architect review", CalmPane.Calmed(said, false), StringComparison.Ordinal);
        Assert.Contains("421 rules need something from you and 549 rules are for architect review", CalmPane.Calmed(said, false, whole: false), StringComparison.Ordinal);
        Assert.DoesNotContain("input", CalmPane.Calmed(said, false, whole: false), StringComparison.Ordinal);
        foreach (var (name, _, m) in Apartments())
        {
            Assert.True(CalmPane.Whole(m.Views!), name);
            var part = ResultViews.Filtered(m.Views!, CheckSetChoice.All.Toggle(m.Views!.Sets!.Catalog.Sets[0].Key, false, m.Views.Sets.Catalog));
            if (part.Sets is { IsAll: false })
                Assert.False(CalmPane.Whole(part), name);
        }
    }

    /// <summary>GOD-121 (Ben, 2026-12-21: count rules everywhere; "–" means only not checked): Details says the rules,
    /// the buttons' numbers, never the checker's parts ("Egress: 626 parts need review") or the results beside them; and a
    /// book a filter hides is "Hidden by this filter", never the not-checked mark.</summary>
    [Fact]
    public void Details_counts_rules_as_the_buttons_and_a_hidden_book_has_its_own_word()
    {
        foreach (var (name, _, m) in Apartments())
        {
            var work = m.Views!.Work;
            var line = CalmPane.DetailsLine(m);
            Assert.DoesNotContain("parts", line, StringComparison.Ordinal);
            Assert.DoesNotContain("results", line, StringComparison.Ordinal);
            Assert.StartsWith(CalmPane.CountLine(work), line, StringComparison.Ordinal);
            var buttons = PaneTree.Buttons(work);
            foreach (var f in new[] { PaneFilter.Fail, PaneFilter.NeedsInput, PaneFilter.Review })
                Assert.Equal(PaneTree.FilterCount(f, buttons), Said(line, WordsOf(f)));
            Assert.Equal(PaneTree.FilterCount(PaneFilter.Pass, buttons), Said(line, WordsOf(PaneFilter.Pass)));
            output.WriteLine($"{name}: {line}");
        }
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsView.cs"), Encoding.UTF8);
        Assert.Contains("CalmPane.DetailsCounts(model, CalmPane.DetailsLine(model), _content.When)", view, StringComparison.Ordinal);
        var list = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsList.cs"), Encoding.UTF8);
        Assert.Contains("Text = FailLetter.Chip(item.Entry),", list, StringComparison.Ordinal);     // HiddenWord, or a law down's "Not checked" (GOD-213)
        Assert.DoesNotContain("NotCheckedMark + \" Hidden\"", list, StringComparison.Ordinal);
        Assert.DoesNotContain(PaneTree.NotCheckedMark, PaneTree.HiddenWord, StringComparison.Ordinal);
    }

    private static IEnumerable<ResultRow> Rows(CodeNode n) => n.Rows.Concat(n.Children.SelectMany(Rows));

    [Fact]
    public void The_verdict_line_hover_says_its_counts_are_rules()
    {
        // orchestrator round 3, F5: the verdict line counts rules, so its hover says rules, never the old parts and results
        var pane = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsView.cs"))
            .Replace("\r\n", "\n", StringComparison.Ordinal);
        var at = pane.IndexOf("W.UIElement CalmSummary(", StringComparison.Ordinal);
        Assert.True(at >= 0);
        var body = pane[at..];
        body = body[..body.IndexOf("\n    }\n", StringComparison.Ordinal)];
        Assert.Contains("words.ToolTip = verdict.Mean;", body, StringComparison.Ordinal);
        Assert.DoesNotContain("PaneWords.CountsMean", body, StringComparison.Ordinal);
        Assert.Contains("counted.ToolTip = CalmPane.DetailsMeanOf(model, _content.When);", pane, StringComparison.Ordinal);
        Assert.StartsWith("Rules, each counted once", CalmPane.VerdictMean, StringComparison.Ordinal);
        foreach (var mean in new[] { CalmPane.VerdictMean, CalmPane.SettledMean, CalmPane.DetailsMean, CalmPane.PartDetailsMean, CalmPane.SettledDetailsMean, CalmPane.PartSettledDetailsMean })
            Assert.False(Regex.IsMatch(mean, @"\bparts?\b|\bresults\b|A result is"), mean);
        // round 4, F7: the verdict line's hover never says Details has its counts (they differ with sets off, or stale)
        Assert.DoesNotContain("Details", CalmPane.VerdictMean, StringComparison.Ordinal);
    }

    /// <summary>Orchestrator round 4, F7: each line gets the hover that is true of it. A count line (fresh or stale, every set
    /// on or zoning only) says the buttons' counts over the whole check; a line with no counts (the model changed, part of the
    /// check, no results) says nothing; Complies says the rules settled. Details says the buttons' counts only for the whole
    /// check; with sets off, the topics shown's.</summary>
    [Fact]
    public void Each_line_says_only_what_its_counts_are()
    {
        var at = new DateTime(2026, 12, 21, 9, 30, 0);
        foreach (var (name, _, m) in Apartments())
        {
            var fresh = CalmPane.Verdict(m, at);
            Assert.True(m.Views!.Work.Open > 0 || m.Views.Work.Fails.Count > 0, name);
            Assert.Equal(CalmPane.VerdictMean, fresh.Mean);
            Assert.Equal(CalmPane.DetailsMean, CalmPane.DetailsMeanOf(m, at));
            // round 5, F8: "not checked yet" has no button, so where the line says it, the hover says it is said apart
            if (fresh.Line.Contains("not checked yet", StringComparison.Ordinal))
                Assert.Contains("rules not checked yet", fresh.Mean!, StringComparison.Ordinal);
            // stale: the count line in the past still counts the buttons' rules; Details (said in the past) has no hover
            var stale = CalmPane.Verdict(ResultRows.Stale(m, at), at);
            Assert.StartsWith("Before the model changed: ", stale.Line, StringComparison.Ordinal);
            Assert.Equal(CalmPane.VerdictMean, stale.Mean);
            // zoning only: the verdict line still counts every rule (the buttons'); Details the topics shown
            var only = ResultViews.Filtered(m.Views, CheckSetChoice.All.Only(FiveFacts.ZoningSet, m.Views.Sets!.Catalog));
            if (only.Sets is { IsAll: false })
            {
                var part = m with { Views = only };
                Assert.Equal(CalmPane.PartDetailsMean, CalmPane.DetailsMeanOf(part, at));
                var said = CalmPane.Verdict(part, at);
                Assert.Equal(said.Line.Contains(" rule", StringComparison.Ordinal) ? CalmPane.VerdictMean : null, said.Mean);
            }
        }
        // a line with no counts gets no hover: nothing open, the model changed; and part of the check; Complies its own
        var calm = Apartments().First().Model;
        var none = calm with { Views = calm.Views! with { Work = RuleWork.None } };
        Assert.Null(CalmPane.Verdict(ResultRows.Stale(none, at), at).Mean);
        Assert.Null(CalmPane.Verdict(none, at).Mean);
        // round 5, F8: the words name what has no button: rules not checked yet, a law that didn't run, a book not checked
        foreach (var mean in new[] { CalmPane.VerdictMean, CalmPane.DetailsMean })
            Assert.Contains("rules not checked yet, a law that didn't run and a book not checked are said apart", mean, StringComparison.Ordinal);
        Assert.DoesNotContain("the same counts as the filter buttons", CalmPane.VerdictMean, StringComparison.Ordinal);
        // round 5, F10: each branch with its exact hover. Complies (nothing open, a rule complies): the rules settled, and
        // Details beside it never says the verdict line's counts (F9)
        var complies = calm with
        {
            State = Verdict.Complies,
            Views = calm.Views with { Work = RuleWork.None with { Settled = [new RuleTally(Verdict.Complies, 3, 3)] } },
        };
        var comply = CalmPane.Verdict(complies, at);
        Assert.Equal(CalmPane.ComplyTitle, comply.Title);
        Assert.Equal(CalmPane.SettledMean, comply.Mean);
        Assert.Equal(CalmPane.SettledDetailsMean, CalmPane.DetailsMeanOf(complies, at));
        // the checker's does not comply with nothing open: a sentence, no hover; Details the settled one
        var failsNone = calm with { State = Verdict.DoesNotComply, Views = calm.Views with { Work = RuleWork.None } };
        var checkerFails = CalmPane.Verdict(failsNone, at);
        Assert.Equal(CalmPane.CheckerFails, checkerFails.Line);
        Assert.Null(checkerFails.Mean);
        Assert.Equal(CalmPane.SettledDetailsMean, CalmPane.DetailsMeanOf(failsNone, at));
        Assert.Equal(CalmPane.SettledDetailsMean, CalmPane.DetailsMeanOf(none, at));
        // zoning only with nothing open: what part of the check shows, no hover
        var zoning = ResultViews.Filtered(calm.Views, CheckSetChoice.All.Only(FiveFacts.ZoningSet, calm.Views.Sets!.Catalog));
        Assert.False(CalmPane.Whole(zoning));
        var partNone = calm with { Views = zoning with { Work = RuleWork.None } };
        var partSaid = CalmPane.Verdict(partNone, at);
        Assert.Equal(CalmPane.NeedsReview, partSaid.Title);
        Assert.Null(partSaid.Mean);
        // round 6, F12: Details beside it never says the verdict line counts (it has none); F13: nor anything not checked
        Assert.Equal(CalmPane.PartSettledDetailsMean, CalmPane.DetailsMeanOf(partNone, at));
        Assert.DoesNotContain("verdict line", CalmPane.PartSettledDetailsMean, StringComparison.Ordinal);
        var partFails = partNone with { State = Verdict.DoesNotComply };
        Assert.Equal(CalmPane.CheckerFails, CalmPane.Verdict(partFails, at).Line);
        Assert.Equal(CalmPane.PartSettledDetailsMean, CalmPane.DetailsMeanOf(partFails, at));
        foreach (var settled in new[] { CalmPane.SettledDetailsMean, CalmPane.PartSettledDetailsMean })
            Assert.DoesNotContain("not checked", settled, StringComparison.Ordinal);
    }
}
