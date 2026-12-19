using System.Text;
using System.Text.Json;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Count tasks, not rules (plan A4, Ben approved 2026-12-15): the filter buttons and the pane's line under the
/// verdict count jobs (Fail, Checklist, Questions, Fixes by cause, Your call, Pass), each from the checker's own asks and
/// verdicts, and each job's button still filters the same code-book tree. Held on the real answers the pane tests read
/// (the four-unit apartment; the twelve-unit where it is made) and on hand-made asks. Each test fails when its part is
/// taken out.</summary>
public sealed class PaneJobsTests
{
    private static readonly WorkerAbout About = new("1.3", "gordium.site/1", new string('f', 64), new Dictionary<string, string>());
    private static readonly string Answers = Path.Combine(Env.Repo, "apps", "revit_addin", "tests", "Gordium.Revit.Reading.Tests", "answers");

    private static ResultModel? Load(string file)
    {
        var path = Path.Combine(Answers, file);
        if (!File.Exists(path))
            return null;
        var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
        var r = CheckResult.Parse(new WorkerAnswer(doc.RootElement.GetProperty("result").Clone(), About));
        return ResultRows.Build(r, "New Construction", [], null) with { Views = ResultViews.Build(r, CheckSetChoice.All) };
    }

    /// <summary>The answers held: the four-unit (always made before the C# tests), and the twelve-unit where it is made.</summary>
    private static IEnumerable<(string Name, ResultModel Model)> Real()
    {
        foreach (var (name, file) in new[] { ("four-unit", "four_unit_apartment_check_answer.json"), ("twelve-unit", "twelve_unit_apartment_check_answer.json") })
            if (Load(file) is { } m)
                yield return (name, m);
    }

    private static IReadOnlyList<ListEntry> Layout(ResultModel m, IReadOnlySet<string> open) =>
        CalmPane.Layout(m.Views!, ResultList.Place(m), open, null, null, false)!;

    /// <summary>Every key the list opens under <paramref name="filter"/>: every book, chapter, section and rule line.</summary>
    private static HashSet<string> AllOpen(ResultModel m, PaneFilter filter)
    {
        var open = new HashSet<string>();
        PaneTree.Choose(open, filter);
        for (var i = 0; i < 8; i++)
            foreach (var e in Layout(m, open))
                if (e is CodeNodeEntry or RuleLineEntry or IssueGroupEntry && ResultViewList.KeyToggles(e, "Right") is { } k)
                    open.Add(k);
        return open;
    }

    /// <summary>The counts are the checker's own: fails and passes are RuleWork's; the rules the checklist, the questions
    /// and the fixes are asked by are exactly RuleWork's rules waiting on you (never one more, never one less); every
    /// fix card is in one cause; and each job is each ask once.</summary>
    [Fact]
    public void The_jobs_are_the_checkers_own_asks_and_the_rules_add_up_to_RuleWork()
    {
        Assert.NotEmpty(Real());
        foreach (var (name, m) in Real())
        {
            var v = m.Views!;
            var work = v.Work;
            var jobs = PaneJobs.Of(v);
            Assert.Equal(work.Fails.Count, jobs.Counts.Fail);
            Assert.Equal(work.Complies, jobs.Counts.Pass);
            var rows = (v.WholeFix ?? v.Fix).SelectMany(g => g.Cards).SelectMany(c => c.Rows).DistinctBy(r => r.Id).ToDictionary(r => r.Id);
            var youRules = jobs.RowJobs.Where(kv => kv.Value.Overlaps([Job.Checklist, Job.Question, Job.Fix]))
                               .Select(kv => rows[kv.Key].RuleKey).Where(r => !work.Fails.Contains(r)).ToHashSet(StringComparer.Ordinal);
            Assert.True(youRules.SetEquals(work.FromYou), $"{name}: {youRules.Count} rules asked a job, RuleWork's waiting on you {work.FromYou.Count}");
            // a call left to the architect is never a rule waiting on something else of them, nor a pass
            var calls = jobs.RowJobs.Where(kv => kv.Value.Contains(Job.YourCall)).Select(kv => rows[kv.Key].RuleKey).ToHashSet(StringComparer.Ordinal);
            Assert.All(calls, r => Assert.True(work.Fails.Contains(r) || work.FromYou.Contains(r) || work.ByHand.Contains(r), $"{name}: {r}"));
            // each ask once: the fixes are no more than the fix cards, the others exactly their distinct asks
            var cards = (v.WholeFix ?? v.Fix).SelectMany(g => g.Cards).Where(c => PaneJobs.JobOf(c) is not null
                            && c.Rows.Any(r => r.Verdict == Verdict.NeedsReview && !work.LawsDown.Contains(r.RuleKey)))
                            .DistinctBy(c => c.Kind + "|" + c.Key).ToList();
            var fixCards = cards.Where(c => PaneJobs.JobOf(c) == Job.Fix).ToList();
            Assert.Equal(fixCards.Select(PaneJobs.CauseOf).Distinct().Count(), jobs.Counts.Fixes);
            Assert.True(jobs.Counts.Fixes <= fixCards.Count);
            // a call is one per rule (the checker keys a decide ask per place: the live eval's U9)
            Assert.Equal(cards.Where(c => PaneJobs.JobOf(c) == Job.YourCall)
                              .SelectMany(c => c.Rows.Where(r => r.Verdict == Verdict.NeedsReview && !work.LawsDown.Contains(r.RuleKey)))
                              .Select(r => r.RuleKey).Distinct().Count(), jobs.Counts.YourCall);
            Assert.Equal(cards.Where(c => PaneJobs.JobOf(c) == Job.Question).Select(c => c.Key).Distinct().Count(), jobs.Counts.Questions);
        }
    }

    /// <summary>The buttons are one row, in the plan's order, counting jobs; each job's button shows exactly the results
    /// asking that job, every fail too (safety rule 2); the tree's lines keep their rule counts.</summary>
    [Fact]
    public void Each_jobs_button_filters_the_same_tree_to_its_own_results_and_every_fail()
    {
        // (Check by hand left the buttons in plan A5: NotCheckedYetTests)
        Assert.Equal([PaneFilter.Fail, PaneFilter.Checklist, PaneFilter.Questions, PaneFilter.Fixes, PaneFilter.YourCall,
                      PaneFilter.Pass, PaneFilter.All], PaneTree.Filters);
        foreach (var (name, m) in Real())
        {
            var jobs = PaneJobs.Of(m.Views!);
            var bar = Layout(m, new HashSet<string>()).OfType<FilterBarEntry>().Single();
            Assert.Equal(jobs.Counts, bar.Jobs);
            Assert.Equal($"Fixes {jobs.Counts.Fixes}", PaneTree.ChipWords(PaneFilter.Fixes, bar.Counts, bar.Jobs));
            var fails = m.Views!.Code.SelectMany(RowsUnder).Where(r => r.Verdict == Verdict.DoesNotComply).Select(r => r.Id).ToHashSet();
            foreach (var f in PaneTree.Filters.Where(f => PaneTree.JobOf(f) is not null))
            {
                var job = PaneTree.JobOf(f)!.Value;
                var shown = Layout(m, AllOpen(m, f)).OfType<ListRowEntry>().Select(e => e.Row.Row.Id).ToHashSet();
                Assert.All(shown, id => Assert.True(fails.Contains(id) || jobs.Asks(id, job), $"{name} {f}: {id}"));
                Assert.True(fails.IsSubsetOf(shown), $"{name} {f}: a fail hidden");
                var asking = jobs.RowJobs.Where(kv => kv.Value.Contains(job)).Select(kv => kv.Key)
                                 .Where(id => m.Views.Code.SelectMany(RowsUnder).Any(r => r.Id == id)).ToHashSet();
                Assert.True(asking.IsSubsetOf(shown), $"{name} {f}: {asking.Except(shown).Count()} results asking it not shown");
                Assert.Equal(jobs.Counts.Of(job) > 0, asking.Count > 0);
            }
        }
    }

    /// <summary>The live Revit eval of 2026-12-15 (finding U9): on Europa the checker asked 317 calls ("decide", keyed per
    /// place: reason:{row id}) over 70 rules, and Your call said 317. A call is one per rule: however many places' asks
    /// (here each decide ask split into one card per place, and each again in two), Your call is the rules they are on.</summary>
    [Fact]
    public void Your_call_counts_rules_never_each_places_ask()
    {
        foreach (var (name, m) in Real())
        {
            var v = m.Views!;
            var whole = v.WholeFix ?? v.Fix;
            var callRules = whole.SelectMany(g => g.Cards).Where(c => c.Kind == FixKind.Decide)
                                 .SelectMany(c => c.Rows.Where(r => r.Verdict == Verdict.NeedsReview && !v.Work.LawsDown.Contains(r.RuleKey)))
                                 .Select(r => r.RuleKey).ToHashSet(StringComparer.Ordinal);
            Assert.NotEmpty(callRules);
            // Europa's shape: every place its own decide ask, and twice over
            var split = whole.Select(g => g with
            {
                Cards = [.. g.Cards.SelectMany(c => c.Kind != FixKind.Decide ? (IEnumerable<FixCard>)new[] { c }
                    : c.Rows.SelectMany(r => new[] { c with { Key = "reason:" + r.Id, Rows = [r] }, c with { Key = "reason:" + r.Id + "#2", Rows = [r] } }))],
            }).ToList();
            var asks = split.SelectMany(g => g.Cards).Count(c => c.Kind == FixKind.Decide);
            Assert.True(asks > callRules.Count, $"{name}: {asks} asks over {callRules.Count} rules");
            var jobs = PaneJobs.Of(v with { WholeFix = split });
            Assert.Equal(callRules.Count, jobs.Counts.YourCall);
            Assert.Equal(PaneJobs.Of(v).Counts, jobs.Counts);
        }
    }

    /// <summary>The live eval's U9: a row says what its button says. A row asking a job says the job ("Fix", "Your call":
    /// a call's row said "Check by hand"), never "Needs you", a button gone since A4; its status, colour and icon are
    /// unchanged; a row asking none says its status.</summary>
    [Fact]
    public void A_rows_word_is_its_jobs_as_the_buttons_say_it()
    {
        var linesSaid = new HashSet<Job>();
        foreach (var (name, m) in Real())
        {
            var jobs = PaneJobs.Of(m.Views!);
            var rows = Layout(m, AllOpen(m, PaneFilter.All)).OfType<ListRowEntry>().Where(e => e.Mark is not null).ToList();
            Assert.NotEmpty(rows);
            var said = new HashSet<Job>();
            foreach (var e in rows)
            {
                var mark = e.Mark!;
                Assert.Equal(PaneTree.AskOf(jobs, e.Row.Row.Id), mark.Ask);
                var text = PaneTree.StatusText(mark, false);
                Assert.DoesNotContain(PaneTree.Word(RowStatus.NeedsYou), text, StringComparison.Ordinal);
                Assert.StartsWith(PaneTree.Icon(mark.Status) + " ", text, StringComparison.Ordinal);
                if (mark.Ask is { } j)
                {
                    said.Add(j);
                    // a fix says whose (GOD-18): "Your fix", or "Gordium can't measure this yet" where every fix it asks is Gordium's limit
                    Assert.EndsWith(j == Job.Question ? "Question" : j == Job.Fix ? (mark.Limit ? Blockers.GordiumLimit : Blockers.YourFix) : PaneTree.JobWord(j), text, StringComparison.Ordinal);
                    Assert.Equal(j == Job.Fix && jobs.GordiumFix.Contains(e.Row.Row.Id), mark.Limit);
                }
                else
                    Assert.Equal($"{PaneTree.Icon(mark.Status)} {(mark.Status == RowStatus.NeedsYou ? PaneTree.ToDoWord : PaneTree.Word(mark.Status))}", text);
            }
            // a call's row says "Your call", never "Check by hand"
            Assert.Contains(Job.YourCall, said);
            Assert.All(rows.Where(e => e.Mark!.Ask == Job.YourCall), e => Assert.EndsWith("Your call", PaneTree.StatusText(e.Mark!, false), StringComparison.Ordinal));
            // a rule of many places, folded under All, says the job its places say (review round: a call rule's line
            // said "✎ Check by hand", a question's or fix's "To do", over opened rows saying the job), and its spoken
            // name too
            var lines = Layout(m, AllOpen(m, PaneFilter.All)).OfType<RuleLineEntry>().Where(e => e.Mark is not null).ToList();
            Assert.NotEmpty(lines);
            var lineSaid = new HashSet<Job>();
            foreach (var l in lines)
            {
                var ask = PaneTree.AskOf(jobs, l.Places.Select(r => r.Id));
                Assert.Equal(ask, l.Mark!.Ask);
                var placesAsk = l.Places.Select(r => PaneTree.AskOf(jobs, r.Id)).OfType<Job>().ToList();
                Assert.Equal(placesAsk.Count > 0 ? placesAsk.Min() : (Job?)null, ask);
                if (ask is not { } j)
                    continue;
                lineSaid.Add(j);
                var word = j == Job.Question ? "Question" : j == Job.Fix ? (l.Mark.Limit ? Blockers.GordiumLimit : Blockers.YourFix) : PaneTree.JobWord(j);
                Assert.EndsWith(word, PaneTree.StatusText(l.Mark, false), StringComparison.Ordinal);
                Assert.StartsWith(word + ": ", PaneTree.RowName(l.Mark, false, l.Name), StringComparison.Ordinal);
            }
            linesSaid.UnionWith(lineSaid);
            // Europa's shape, which the held answers lack (their folded lines' places ask a question or a fix first): a
            // rule of many places whose places ask only a call. Its line says "Your call", never "✎ Check by hand"
            var v = m.Views!;
            var whole = v.WholeFix ?? v.Fix;
            var decide = whole.SelectMany(g => g.Cards).First(c => c.Kind == FixKind.Decide);
            var line = lines.FirstOrDefault(l => l.Places.All(r => r.Verdict == Verdict.NeedsReview && !v.Work.LawsDown.Contains(r.RuleKey)));
            if (line is null)
                continue;
            var ids = line.Places.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
            var callOnly = whole.Select((g, i) => g with
            {
                Cards = [.. g.Cards.Select(c => PaneJobs.JobOf(c) is Job.Checklist or Job.Question or Job.Fix
                                                 ? c with { Rows = [.. c.Rows.Where(r => !ids.Contains(r.Id))] } : c)
                                   .Where(c => c.Rows.Count > 0),
                         .. (i == 0 ? new[] { decide with { Key = "reason:folded", Rows = [.. line.Places] } } : Array.Empty<FixCard>())],
            }).ToList();
            var cm = m with { Views = v with { WholeFix = callOnly } };
            Assert.All(line.Places, r => Assert.Equal(Job.YourCall, PaneTree.AskOf(PaneJobs.Of(cm.Views!), r.Id)));
            var called = Assert.Single(Layout(cm, AllOpen(cm, PaneFilter.All)).OfType<RuleLineEntry>(), e => e.Key == line.Key);
            Assert.Equal(Job.YourCall, called.Mark!.Ask);
            Assert.EndsWith("Your call", PaneTree.StatusText(called.Mark, false), StringComparison.Ordinal);
            Assert.StartsWith("Your call: ", PaneTree.RowName(called.Mark, false, called.Name), StringComparison.Ordinal);
            linesSaid.Add(Job.YourCall);
            Console.WriteLine($"{name}: rule line words {string.Join(", ", lineSaid)}");
            Console.WriteLine($"{name}: row words {string.Join(", ", said)}");
        }
        // a folded call rule's line says "Your call", never "Check by hand"; a question's or fix's line its job, never "To do"
        Assert.Contains(Job.YourCall, linesSaid);
        Assert.True(linesSaid.Overlaps([Job.Question, Job.Fix, Job.Checklist]), string.Join(", ", linesSaid));
    }

    /// <summary>A fix's cause: the doors whose reason differs only in the elements it lists are one fix; a reason left
    /// empty is one per part kind; a reason with something else in it, or a mark, is its own.</summary>
    [Fact]
    public void Fixes_are_grouped_by_cause_never_across_reasons()
    {
        static FixCard Card(string key, FixKind kind = FixKind.FixModel) => new(key, kind, "h", null, null, [], []);
        const string Id1 = "7c40392f-02f3-40e2-b590-04a828ceea02-0005bafa";
        const string Id2 = "7c40392f-02f3-40e2-b590-04a828ceea02-0005bb05";
        Assert.Equal(PaneJobs.CauseOf(Card($"model:door:occupant_load:a stair may stand in {Id1}, {Id2}, or discharge")),
                     PaneJobs.CauseOf(Card($"model:door:occupant_load:a stair may stand in {Id2}, or discharge")));
        Assert.Equal(PaneJobs.CauseOf(Card("model:window:sill_above_floor:")), PaneJobs.CauseOf(Card("model:window:operable:")));
        Assert.NotEqual(PaneJobs.CauseOf(Card("model:window:sill:the frame isn't given")), PaneJobs.CauseOf(Card("model:window:sill:")));
        Assert.NotEqual(PaneJobs.CauseOf(Card("model:door:a:the frame isn't given")), PaneJobs.CauseOf(Card("model:window:a:the frame isn't given")));
        Assert.Equal("mark:door:exit", PaneJobs.CauseOf(Card("mark:door:exit", FixKind.Mark)));
        Assert.Equal("stop:open_solid:LS New 6\"", PaneJobs.CauseOf(Card("stop:open_solid:LS New 6\"")));
        // a checklist fact's question is a checklist line, whatever kind it came as; another question a question
        Assert.Equal(Job.Checklist, PaneJobs.JobOf(new FixCard("k", FixKind.Answer, "h", null, "building.elevators", [], [])));
        Assert.Equal(Job.Checklist, PaneJobs.JobOf(new FixCard("k", FixKind.Mark, "h", null, "has_none: ramp", [], [])));
        Assert.Equal(Job.Question, PaneJobs.JobOf(new FixCard("k", FixKind.Answer, "h", null, "building.occupancy_groups", [], [])));
        Assert.Equal(Job.YourCall, PaneJobs.JobOf(Card("flag", FixKind.Decide)));
        Assert.Null(PaneJobs.JobOf(Card("confirm:x", FixKind.Confirm)));
    }

    /// <summary>The pane's line counts jobs and keeps what isn't checked; the Summary's (no jobs) is the rule line as before.</summary>
    [Fact]
    public void The_panes_line_counts_jobs_and_the_summarys_keeps_rules()
    {
        foreach (var (name, m) in Real())
        {
            var jobs = PaneJobs.Of(m.Views!).Counts;
            var pane = CalmPane.Verdict(m, new DateTime(2026, 12, 15, 9, 0, 0), jobs: true);
            var summary = CalmPane.Verdict(m, new DateTime(2026, 12, 15, 9, 0, 0));
            Assert.Equal(summary.Title, pane.Title);
            Assert.Equal(summary.Status, pane.Status);
            Assert.Equal(CalmPane.CountLine(m.Views!.Work), summary.Line);
            Assert.Contains($"{jobs.ToDo} to do", pane.Line, StringComparison.Ordinal);
            if (m.Views.Work.Fails.Count > 0)
                Assert.StartsWith($"{m.Views.Work.Fails.Count} fail", pane.Line, StringComparison.Ordinal);
            Assert.DoesNotContain("wait on you", pane.Line, StringComparison.Ordinal);
            Console.WriteLine($"{name}: {pane.Line} | buttons {jobs}");
        }
    }

    /// <summary>Review round 1: a rule with a call is counted once, as a thing to do, never again among the rules to check
    /// by hand; and once every place of it is ticked done, its call is done, neither counted nor listed under Your call.</summary>
    [Fact]
    public void A_call_is_counted_once_and_a_ticked_call_is_done()
    {
        foreach (var (name, m) in Real())
        {
            var v = m.Views!;
            var calls = PaneJobs.CallRules(v);
            Assert.NotEmpty(calls);
            var line = CalmPane.Verdict(m, new DateTime(2026, 12, 15, 9, 0, 0), jobs: true).Line;
            // (since plan A5 the other rules to check by hand are at the foot, never in the line)
            Assert.DoesNotContain("to check by hand", line, StringComparison.Ordinal);
            Assert.Equal(v.Work.ByHand.Count(r => !calls.Contains(r)), NotCheckedYet.Rules(v).Count);
            // tick every place of every call rule: Your call lists none of them (a call left is on a rule that waits on
            // something else of the architect, or fails: a tick never makes that rule done), and fewer calls are counted
            var checks = HandChecks.None.WithAll(calls.SelectMany(r => v.Work.ByHandPlaces[r]), true);
            var before = PaneJobs.Of(v);
            var after = PaneJobs.Of(v, checks);
            var rows = v.Code.SelectMany(RowsUnder).ToDictionary(r => r.Id, r => r.RuleKey);
            Assert.DoesNotContain(after.RowJobs.Where(kv => kv.Value.Contains(Job.YourCall)), kv => calls.Contains(rows[kv.Key]));
            Assert.True(after.Counts.YourCall < before.Counts.YourCall, $"{name}: {before.Counts.YourCall} -> {after.Counts.YourCall}");
            Assert.Equal(before.Counts with { YourCall = after.Counts.YourCall }, after.Counts);
            var ticked = CalmPane.Verdict(m, new DateTime(2026, 12, 15, 9, 0, 0), checks, jobs: true);
            Assert.Equal(CalmPane.Verdict(m, new DateTime(2026, 12, 15, 9, 0, 0)).Title, ticked.Title);
            // review round 2: a ticked call rule, still open, is said in the line as done, never left out of it
            var done = HandChecks.DoneRules(v.Work, checks).Count;
            Assert.True(done >= calls.Count(r => v.Work.ByHandPlaces[r].Count > 0), name);
            var callsDone = HandChecks.DoneRules(v.Work, checks).Count(calls.Contains);
            Assert.Contains(callsDone == 1 ? "1 call you checked" : $"{callsDone} calls you checked", ticked.Line, StringComparison.Ordinal);
            Console.WriteLine($"{name}: {calls.Count} call rules; {line}");
        }
    }

    /// <summary>Review round 2: with only ticked rules open (calls among them), the line still says them, never a Needs
    /// review explained by its passes alone.</summary>
    [Fact]
    public void Rules_ticked_done_but_open_are_always_said()
    {
        var work = new RuleWork(new HashSet<string>(), 0, new HashSet<string>(), new HashSet<string> { "r1", "r2" }, new HashSet<string>(),
                                [new RuleTally(Verdict.Complies, 11, 11)]);
        // (since plan A5: r1 a call ticked done, r2 at the foot, "for you to check below")
        Assert.Equal("1 call you checked · 1 rule for you to check below",
                     PaneJobs.Line(work, JobCounts.Zero with { Pass = 11 }, handOnly: 1, callsDone: 1));
    }

    /// <summary>Review round 1: an answer that tells nothing apart (an older checker) counts no job.</summary>
    [Fact]
    public void An_answer_that_tells_nothing_apart_counts_no_job()
    {
        var m = Real().First().Model;
        var v = m.Views! with { Work = m.Views!.Work with { Told = false } };
        var jobs = PaneJobs.Of(v);
        Assert.Equal(0, jobs.Counts.ToDo);
        Assert.Empty(jobs.RowJobs);
        Assert.Empty(PaneJobs.CallRules(v));
    }

    private static IEnumerable<ResultRow> RowsUnder(CodeNode n) => n.Rows.Concat(n.Children.SelectMany(RowsUnder));
}
