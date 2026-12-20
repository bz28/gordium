using System.Text;
using System.Text.Json;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Count tasks, not rules (plan A4, Ben approved 2026-12-15; GOD-20's names, Ben approved 2026-12-18): the filter
/// buttons and the pane's line under the verdict count jobs (Fail; Needs input: the checklist, the questions about the
/// project, the fixes by cause; Architect review, one per rule; Pass), each from the checker's own asks and verdicts, and
/// each job's button still filters the same code-book tree. Held on the real answers the pane tests read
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
            // architect review is never a pass: each rule of it fails, waits on the architect or is to check by hand; and
            // every rule to check by hand is architect review, at every place of it (GOD-20: where the removed "For you to
            // check against the code's words" listed them)
            var all = v.Code.SelectMany(RowsUnder).Concat(rows.Values).DistinctBy(r => r.Id).ToDictionary(r => r.Id);
            var review = jobs.RowJobs.Where(kv => kv.Value.Contains(Job.Review)).Select(kv => all[kv.Key].RuleKey).ToHashSet(StringComparer.Ordinal);
            Assert.All(review, r => Assert.True(work.Fails.Contains(r) || work.FromYou.Contains(r) || work.ByHand.Contains(r), $"{name}: {r}"));
            Assert.True(work.ByHand.IsSubsetOf(review), $"{name}: {work.ByHand.Except(review).Count()} rules to check by hand not under Architect review");
            Assert.All(work.ByHandPlaces.Values.SelectMany(p => p), r => Assert.Equal([Job.Review], jobs.RowJobs[r.Id]));
            // each ask once: the fixes are no more than the fix cards, the others exactly their distinct asks
            var cards = (v.WholeFix ?? v.Fix).SelectMany(g => g.Cards).Where(c => PaneJobs.JobOf(c) is not null
                            && c.Rows.Any(r => r.Verdict == Verdict.NeedsReview && !work.LawsDown.Contains(r.RuleKey)))
                            .DistinctBy(c => c.Kind + "|" + c.Key).ToList();
            var fixCards = cards.Where(c => PaneJobs.JobOf(c) == Job.Fix).ToList();
            Assert.Equal(fixCards.Select(PaneJobs.CauseOf).Distinct().Count(), jobs.Counts.Fixes);
            Assert.True(jobs.Counts.Fixes <= fixCards.Count);
            // architect review counts a call or an open question one per rule (the checker keys a decide ask per place: the
            // live eval's U9), and the rules to check by hand one per law section (GOD-20: HandSections), each section once
            var hand = HandSections.Of(v);
            var sections = review.Where(hand.ByRule.ContainsKey).Select(r => hand.ByRule[r].Key).ToHashSet(StringComparer.Ordinal);
            Assert.Equal(sections.Count, jobs.Counts.Sections);
            Assert.Equal(review.Count(r => !hand.ByRule.ContainsKey(r)) + sections.Count, jobs.Counts.Review);
            // every section of rules to check by hand with an open place is counted, none twice
            Assert.Equal(hand.All.Count(s => s.Places.Count > 0), jobs.Counts.Sections);
            Assert.Equal(jobs.Counts.Checklist + jobs.Counts.Questions + jobs.Counts.Fixes, jobs.Counts.NeedsInput);
            Assert.Equal(jobs.Counts.NeedsInput + jobs.Counts.Review, jobs.Counts.ToDo);
            Assert.Equal(cards.Where(c => PaneJobs.JobOf(c) == Job.Question).Select(c => c.Key).Distinct().Count(), jobs.Counts.Questions);
        }
    }

    /// <summary>The buttons are one row, in GOD-20's order (Fail, Needs input, Architect review, Pass, then All), counting
    /// jobs; each job's button shows exactly the results asking one of its jobs, every fail too (safety rule 2); the old
    /// names are gone.</summary>
    [Fact]
    public void Each_jobs_button_filters_the_same_tree_to_its_own_results_and_every_fail()
    {
        Assert.Equal([PaneFilter.Fail, PaneFilter.NeedsInput, PaneFilter.Review, PaneFilter.Pass, PaneFilter.All], PaneTree.Filters);
        Assert.Equal([Job.Checklist, Job.Question, Job.Fix], PaneTree.JobsOf(PaneFilter.NeedsInput));
        Assert.Equal([Job.Review], PaneTree.JobsOf(PaneFilter.Review));
        // its hover says what it holds: the calls, the open questions about the law and the rules to check by hand, by section
        foreach (var held in new[] { "leaves the decision to you", "questions where the law reads more than one way", "by section" })
            Assert.Contains(held, PaneTree.FilterTip(PaneFilter.Review), StringComparison.Ordinal);
        foreach (var (name, m) in Real())
        {
            var jobs = PaneJobs.Of(m.Views!);
            var bar = Layout(m, new HashSet<string>()).OfType<FilterBarEntry>().Single();
            Assert.Equal(jobs.Counts, bar.Jobs);
            Assert.Equal($"Needs input {jobs.Counts.NeedsInput}", PaneTree.ChipWords(PaneFilter.NeedsInput, bar.Counts, bar.Jobs));
            Assert.Equal($"Architect review {jobs.Counts.Review}", PaneTree.ChipWords(PaneFilter.Review, bar.Counts, bar.Jobs));
            var said = string.Join(" | ", PaneTree.Filters.Select(f => PaneTree.ChipWords(f, bar.Counts, bar.Jobs)));
            foreach (var old in new[] { "Fixes", "Your call", "Questions", "Checklist", "Check by hand" })
                Assert.DoesNotContain(old, said, StringComparison.Ordinal);
            var fails = m.Views!.Code.SelectMany(RowsUnder).Where(r => r.Verdict == Verdict.DoesNotComply).Select(r => r.Id).ToHashSet();
            foreach (var f in PaneTree.Filters.Where(f => PaneTree.JobsOf(f) is not null))
            {
                var mine = PaneTree.JobsOf(f)!;
                var shown = Layout(m, AllOpen(m, f)).OfType<ListRowEntry>().Select(e => e.Row.Row.Id).ToHashSet();
                Assert.All(shown, id => Assert.True(fails.Contains(id) || jobs.AsksAny(id, mine), $"{name} {f}: {id}"));
                Assert.True(fails.IsSubsetOf(shown), $"{name} {f}: a fail hidden");
                var asking = jobs.RowJobs.Where(kv => kv.Value.Overlaps(mine)).Select(kv => kv.Key)
                                 .Where(id => m.Views.Code.SelectMany(RowsUnder).Any(r => r.Id == id)).ToHashSet();
                Assert.True(asking.IsSubsetOf(shown), $"{name} {f}: {asking.Except(shown).Count()} results asking it not shown");
                Assert.Equal(PaneTree.JobCount(f, jobs.Counts) > 0, asking.Count > 0);
            }
        }
    }

    /// <summary>The live Revit eval of 2026-12-15 (finding U9): on Europa the checker asked 317 calls ("decide", keyed per
    /// place: reason:{row id}) over 70 rules, and Your call said 317. Architect review (GOD-20, was Your call) is one per
    /// rule: however many places' asks (here each decide ask split into one card per place, and each again in two), it is
    /// the rules they are on.</summary>
    [Fact]
    public void Architect_review_counts_rules_never_each_places_ask()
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
            Assert.True(callRules.IsSubsetOf(jobs.RowJobs.Where(kv => kv.Value.Contains(Job.Review))
                                                 .Select(kv => v.Code.SelectMany(RowsUnder).First(r => r.Id == kv.Key).RuleKey)), name);
            Assert.Equal(PaneJobs.Of(v).Counts, jobs.Counts);
        }
    }

    /// <summary>The live eval's U9: a row says what it asks. A row asking a job says the job ("Your fix", "Architect
    /// review": a call's row said "Check by hand"), never "Needs you", a button gone since A4; its status, colour and icon
    /// are unchanged; a row asking none says its status.</summary>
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
                    Assert.EndsWith(Said(j, mark.Limit), text, StringComparison.Ordinal);
                    Assert.Equal(j == Job.Fix && jobs.GordiumFix.Contains(e.Row.Row.Id), mark.Limit);
                }
                else
                    Assert.Equal($"{PaneTree.Icon(mark.Status)} {(mark.Status == RowStatus.NeedsYou ? PaneTree.ToDoWord : PaneTree.Word(mark.Status))}", text);
            }
            // a call's row says "Architect review", never "Check by hand" or "Your call"
            Assert.Contains(Job.Review, said);
            Assert.All(rows.Where(e => e.Mark!.Ask == Job.Review), e => Assert.EndsWith("Architect review", PaneTree.StatusText(e.Mark!, false), StringComparison.Ordinal));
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
                var word = Said(j, l.Mark.Limit);
                Assert.EndsWith(word, PaneTree.StatusText(l.Mark, false), StringComparison.Ordinal);
                Assert.StartsWith(word + ": ", PaneTree.RowName(l.Mark, false, l.Name), StringComparison.Ordinal);
            }
            linesSaid.UnionWith(lineSaid);
            // Europa's shape, which the held answers lack (their folded lines' places ask a question or a fix first): a
            // rule of many places whose places ask only a call. Its line says "Architect review", never "✎ Check by hand"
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
            Assert.All(line.Places, r => Assert.Equal(Job.Review, PaneTree.AskOf(PaneJobs.Of(cm.Views!), r.Id)));
            var called = Assert.Single(Layout(cm, AllOpen(cm, PaneFilter.All)).OfType<RuleLineEntry>(), e => e.Key == line.Key);
            Assert.Equal(Job.Review, called.Mark!.Ask);
            Assert.EndsWith("Architect review", PaneTree.StatusText(called.Mark, false), StringComparison.Ordinal);
            Assert.StartsWith("Architect review: ", PaneTree.RowName(called.Mark, false, called.Name), StringComparison.Ordinal);
            linesSaid.Add(Job.Review);
            Console.WriteLine($"{name}: rule line words {string.Join(", ", lineSaid)}");
            Console.WriteLine($"{name}: row words {string.Join(", ", said)}");
        }
        // a folded call rule's line says "Architect review", never "Check by hand"; a question's or fix's line its job, never "To do"
        Assert.Contains(Job.Review, linesSaid);
        Assert.True(linesSaid.Overlaps([Job.Question, Job.Fix, Job.Checklist]), string.Join(", ", linesSaid));
    }

    /// <summary>A row's word for a job: "Checklist", "Question", whose fix (GOD-18), "Architect review" (GOD-20).</summary>
    private static string Said(Job j, bool limit) => j switch
    {
        Job.Checklist => "Checklist",
        Job.Question => "Question",
        Job.Fix => limit ? Blockers.GordiumLimit : Blockers.YourFix,
        _ => "Architect review",
    };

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
        // GOD-20 (Ben's default): what the model can be given is Needs input; what it can't answer is Architect review
        Assert.Equal(Job.Fix, PaneJobs.JobOf(Card("mark:door:exit", FixKind.Mark)));
        Assert.Equal(Job.Fix, PaneJobs.JobOf(Card("survey", FixKind.Survey)));
        Assert.Equal(Job.Fix, PaneJobs.JobOf(Card("measure:x", FixKind.Measure)));
        Assert.Equal(Job.Review, PaneJobs.JobOf(Card("flag", FixKind.Decide)));
        Assert.Equal(Job.Review, PaneJobs.JobOf(Card("open:x", FixKind.OpenQuestion)));
        Assert.Equal(Job.Review, PaneJobs.JobOf(Card("confirm:x", FixKind.Confirm)));
        Assert.Null(PaneJobs.JobOf(Card("x", FixKind.NotChecked)));
        Assert.Null(PaneJobs.JobOf(Card("x", FixKind.Fails)));
        Assert.Equal(PaneFilter.NeedsInput, PaneTree.FilterOf(Job.Question));
        Assert.Equal(PaneFilter.NeedsInput, PaneTree.FilterOf(Job.Checklist));
        Assert.Equal(PaneFilter.NeedsInput, PaneTree.FilterOf(Job.Fix));
        Assert.Equal(PaneFilter.Review, PaneTree.FilterOf(Job.Review));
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
            // the counts add up on screen (Ben, 2026-12-20): "N to do" is exactly Needs input's and Architect review's
            // buttons added, the law sections of rules to check by hand among them, never said apart
            Assert.Contains($"{jobs.NeedsInput + jobs.Review} to do", pane.Line, StringComparison.Ordinal);
            Assert.DoesNotContain("sections to check by hand", pane.Line, StringComparison.Ordinal);
            if (m.Views.Work.Fails.Count > 0)
                Assert.StartsWith($"{m.Views.Work.Fails.Count} fail", pane.Line, StringComparison.Ordinal);
            Assert.DoesNotContain("wait on you", pane.Line, StringComparison.Ordinal);
            Console.WriteLine($"{name}: {pane.Line} | buttons {jobs}");
        }
    }

    /// <summary>Review round 1 of A4, kept by GOD-20: a rule is counted once under Architect review, however many places
    /// and asks; once every place of it is ticked done it leaves the count, yet its results stay under the filter (in their
    /// section's "Checked by you"), and the line says it ("N rules checked by you"), never left out of it.</summary>
    [Fact]
    public void A_rule_ticked_done_leaves_the_count_and_stays_listed_and_said()
    {
        foreach (var (name, m) in Real())
        {
            var v = m.Views!;
            Assert.NotEmpty(v.Work.ByHand);
            var checks = HandChecks.None;
            foreach (var r in v.Work.ByHand.SelectMany(k => v.Work.ByHandPlaces[k]))
                checks = checks.With(r, true);
            var before = PaneJobs.Of(v);
            var after = PaneJobs.Of(v, checks);
            var done = HandChecks.DoneRules(v.Work, checks);
            Assert.True(done.SetEquals(v.Work.ByHand), name);
            // the rules done leave the count (GOD-20: a call rule one by one, and each law section of rules to check by hand
            // once all of its rules are done): what is left is exactly the rules under review that aren't to check by hand;
            // nothing else moves, and every result keeps its jobs
            var rows = v.Code.SelectMany(RowsUnder).Concat((v.WholeFix ?? v.Fix).SelectMany(g => g.Cards).SelectMany(c => c.Rows))
                        .DistinctBy(r => r.Id).ToDictionary(r => r.Id, r => r.RuleKey);
            var reviewRules = before.RowJobs.Where(kv => kv.Value.Contains(Job.Review)).Select(kv => rows[kv.Key]).ToHashSet(StringComparer.Ordinal);
            Assert.True(before.Counts.Sections > 0, name);
            Assert.Equal(0, after.Counts.Sections);
            Assert.Equal(reviewRules.Count(r => !v.Work.ByHand.Contains(r)), after.Counts.Review);
            Assert.True(after.Counts.Review < before.Counts.Review, name);
            Assert.Equal(before.Counts with { Review = after.Counts.Review, Sections = 0 }, after.Counts);
            Assert.Equal(before.RowJobs.OrderBy(kv => kv.Key).Select(kv => (kv.Key, string.Join(",", kv.Value.Order()))),
                         after.RowJobs.OrderBy(kv => kv.Key).Select(kv => (kv.Key, string.Join(",", kv.Value.Order()))));
            var ticked = CalmPane.Verdict(m, new DateTime(2026, 12, 15, 9, 0, 0), checks, jobs: true);
            Assert.Equal(CalmPane.Verdict(m, new DateTime(2026, 12, 15, 9, 0, 0)).Title, ticked.Title);
            Assert.Contains($"{RuleCounts.RulesWords(done.Count)} checked by you", ticked.Line, StringComparison.Ordinal);
            // under Architect review, opened, every place ticked is still listed (in "Checked by you")
            var open = AllOpen(m, PaneFilter.Review);
            var lay = CalmPane.Layout(m.Views!, ResultList.Place(m), open, null, null, false, null, null, checks)!;
            foreach (var y in lay.OfType<CheckedByYouEntry>())
                open.Add(y.Key);
            var listed = CalmPane.Layout(m.Views!, ResultList.Place(m), open, null, null, false, null, null, checks)!
                                 .OfType<ListRowEntry>().Select(e => e.Row.Row.Id).ToHashSet();
            var inTree = v.Code.SelectMany(RowsUnder).Select(r => r.Id).ToHashSet();
            Assert.All(v.Work.ByHandPlaces.Values.SelectMany(p => p).Where(r => inTree.Contains(r.Id)), r => Assert.Contains(r.Id, listed));
            Console.WriteLine($"{name}: {before.Counts.Review} -> {after.Counts.Review} for review; {ticked.Line}");
        }
    }

    /// <summary>Review round 2 of A4: with only ticked rules open, the line still says them, never a Needs review explained
    /// by its passes alone.</summary>
    [Fact]
    public void Rules_ticked_done_but_open_are_always_said()
    {
        var work = new RuleWork(new HashSet<string>(), 0, new HashSet<string>(), new HashSet<string> { "r1", "r2" }, new HashSet<string>(),
                                [new RuleTally(Verdict.Complies, 11, 11)]);
        Assert.Equal("2 rules checked by you", PaneJobs.Line(work, JobCounts.Zero with { Pass = 11 }, reviewDone: 2));
        Assert.Equal("1 rule checked by you", PaneJobs.Line(work, JobCounts.Zero with { Pass = 11 }, reviewDone: 1));
        // one left to review and one done: both said
        Assert.Equal("1 to do · 1 rule checked by you", PaneJobs.Line(work, JobCounts.Zero with { Review = 1, Pass = 11 }, reviewDone: 1));
    }

    /// <summary>The counts add up on screen (Ben, 2026-12-20; it replaces GOD-20's "N to do · M sections to check by
    /// hand"): "N to do" is exactly the Needs input and Architect review buttons' counts added, the law sections of rules
    /// to check by hand among them, each once, never said apart, counted twice or left out.</summary>
    [Fact]
    public void The_lines_to_do_is_the_two_job_buttons_added()
    {
        var work = new RuleWork(new HashSet<string>(), 0, new HashSet<string>(), new HashSet<string> { "r1", "r2", "r3" }, new HashSet<string>(),
                                [new RuleTally(Verdict.Complies, 11, 11)]);
        Assert.Equal("5 to do", PaneJobs.Line(work, JobCounts.Zero with { Fixes = 1, Review = 4, Pass = 11, Sections = 3 }));
        Assert.Equal("1 to do", PaneJobs.Line(work, JobCounts.Zero with { Review = 1, Pass = 11, Sections = 1 }));
        Assert.Equal("1 to do", PaneJobs.Line(work, JobCounts.Zero with { Review = 1, Pass = 11 }));
        Assert.Equal("2 to do · 1 rule checked by you",
                     PaneJobs.Line(work, JobCounts.Zero with { Review = 2, Pass = 11, Sections = 2 }, reviewDone: 1));
        var buttons = JobCounts.Zero with { Checklist = 2, Questions = 3, Fixes = 4, Review = 9, Sections = 5 };
        Assert.Equal($"{PaneTree.JobCount(PaneFilter.NeedsInput, buttons) + PaneTree.JobCount(PaneFilter.Review, buttons)} to do",
                     PaneJobs.Line(work, buttons));
        var counts = JobCounts.Zero with { Checklist = 1, Questions = 2, Fixes = 3, Review = 9, Sections = 5 };
        Assert.Equal(counts.ToDo, counts.Items + counts.Sections);
        Assert.Equal(10, counts.Items);
    }

    /// <summary>An answer that tells nothing apart (an older checker) asks nothing to put in the model; review round 1 of
    /// GOD-20: each of its results in review is architect review, one per rule (they were reachable under All alone),
    /// and its line still says its rules in review.</summary>
    [Fact]
    public void An_answer_that_tells_nothing_apart_has_each_result_in_review_under_architect_review()
    {
        var m = Real().First().Model;
        var v = m.Views! with { Work = m.Views!.Work with { Told = false } };
        var jobs = PaneJobs.Of(v);
        var waiting = v.Code.SelectMany(RowsUnder).Where(r => r.Verdict == Verdict.NeedsReview && !v.Work.LawsDown.Contains(r.RuleKey)).ToList();
        Assert.NotEmpty(waiting);
        Assert.Equal(waiting.Select(r => r.Id).ToHashSet(), jobs.RowJobs.Keys.ToHashSet());
        Assert.All(jobs.RowJobs.Values, j => Assert.Equal([Job.Review], j));
        Assert.Equal(0, jobs.Counts.NeedsInput);
        Assert.Equal(waiting.Select(r => r.RuleKey).Distinct().Count(), jobs.Counts.Review);
        Assert.Contains("need review", PaneJobs.Line(v.Work, jobs.Counts), StringComparison.Ordinal);
        Assert.DoesNotContain("to do", PaneJobs.Line(v.Work, jobs.Counts), StringComparison.Ordinal);
    }

    private static IEnumerable<ResultRow> RowsUnder(CodeNode n) => n.Rows.Concat(n.Children.SelectMany(RowsUnder));
}
