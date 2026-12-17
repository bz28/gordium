using System.Text;
using System.Text.Json;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>"For you to check against the code's words" (plan A5, Ben approved 2026-12-15): the rules left to the architect's own
/// check against the code's words leave the pane's line and the filter buttons, and are listed once, folded at the
/// list's foot, by chapter in the code's order, one line per section with "Done, I checked it". Held on the real answers
/// the pane tests read. Each test fails when its part is taken out.</summary>
public sealed class NotCheckedYetTests
{
    private static readonly WorkerAbout About = new("1.3", "gordium.site/1", new string('f', 64), new Dictionary<string, string>());
    private static readonly string Answers = Path.Combine(Env.Repo, "apps", "revit_addin", "tests", "Gordium.Revit.Reading.Tests", "answers");
    private static readonly DateTime At = new(2026, 12, 15, 9, 0, 0);

    private static IEnumerable<(string Name, ResultModel Model)> Real()
    {
        foreach (var (name, file) in new[] { ("four-unit", "four_unit_apartment_check_answer.json"), ("twelve-unit", "twelve_unit_apartment_check_answer.json") })
        {
            var path = Path.Combine(Answers, file);
            if (!File.Exists(path))
                continue;
            var r = CheckResult.Parse(new WorkerAnswer(JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8)).RootElement.GetProperty("result").Clone(), About));
            yield return (name, ResultRows.Build(r, "New Construction", [], null) with { Views = ResultViews.Build(r, CheckSetChoice.All) });
        }
    }

    private static IReadOnlyList<ListEntry> Layout(ResultModel m, IReadOnlySet<string> open, HandChecks? checks = null) =>
        CalmPane.Layout(m.Views!, ResultList.Place(m), open, null, null, false, null, null, checks)!;

    /// <summary>Every rule to check by hand with no call to make is in exactly one section line; with the calls (things
    /// to do) they are every rule RuleWork counts to check by hand; none fails, waits on you or passes.</summary>
    [Fact]
    public void Every_rule_is_in_exactly_one_line_and_the_lines_and_calls_are_RuleWorks_by_hand_rules()
    {
        Assert.NotEmpty(Real());
        foreach (var (name, m) in Real())
        {
            var v = m.Views!;
            var jobs = PaneJobs.Of(v);
            var rules = NotCheckedYet.Rules(v);
            var sections = NotCheckedYet.Sections(v);
            var listed = sections.SelectMany(s => s.Rules).ToList();
            Assert.Equal(listed.Count, listed.Distinct().Count());                          // each rule in one line
            Assert.True(rules.SetEquals(listed), $"{name}: {rules.Count} rules, {listed.Count} listed");
            Assert.All(listed, r => Assert.True(v.Work.ByHand.Contains(r) && !v.Work.Fails.Contains(r) && !v.Work.FromYou.Contains(r), r));
            var calls = v.Code.SelectMany(RowsUnder).Where(r => jobs.Asks(r.Id, Job.YourCall)).Select(r => r.RuleKey).ToHashSet();
            Assert.True(v.Work.ByHand.SetEquals(rules.Union(calls.Where(v.Work.ByHand.Contains))), $"{name}: by hand = these + the calls");
            // each line's places are its rules' open places, every one
            Assert.All(sections, s => Assert.Equal(s.Rules.Sum(r => v.Work.ByHandPlaces[r].Count), s.Places.Count));
            // by chapter in the code's order: a chapter's lines together, never split
            var chapters = sections.Select(s => s.Book + "|" + s.Chapter).ToList();
            Assert.Equal(chapters.Distinct().Count(), chapters.Where((c, i) => i == 0 || chapters[i - 1] != c).Count());
            Console.WriteLine($"{name}: {rules.Count} rules in {sections.Count} lines");
        }
    }

    /// <summary>The fold at the foot, folded at first, whatever the filter; opened, each chapter's heading and each line;
    /// no button for them; the pane's line no longer counts them (the verdict the same everywhere).</summary>
    [Fact]
    public void They_leave_the_line_and_the_buttons_and_fold_at_the_foot()
    {
        Assert.DoesNotContain(PaneFilter.ByHand, PaneTree.Filters);
        Assert.DoesNotContain(PaneFilter.ByHand, PaneTree.Keyed);
        foreach (var (name, m) in Real())
        {
            var v = m.Views!;
            var sections = NotCheckedYet.Sections(v);
            foreach (var f in PaneTree.Filters)
            {
                var open = new HashSet<string>();
                PaneTree.Choose(open, f);
                var entries = Layout(m, open);
                var fold = Assert.Single(entries.OfType<NotCheckedYetEntry>());
                Assert.False(fold.Open);
                Assert.Equal((sections.Count, sections.Sum(s => s.Rules.Count)), (fold.Sections, fold.Rules));
                Assert.IsType<DetailsEntry>(entries[entries.ToList().IndexOf(fold) + 1]);    // at the foot, before Details
                Assert.Empty(entries.OfType<HandSectionEntry>());
            }
            var opened = Layout(m, new HashSet<string> { NotCheckedYet.Key });
            Assert.Equal(sections.Select(s => s.Key), opened.OfType<HandSectionEntry>().Select(e => e.Section.Key));
            var pane = CalmPane.Verdict(m, At, jobs: true);
            Assert.DoesNotContain("check by hand", pane.Line, StringComparison.Ordinal);
            Assert.Equal(CalmPane.Verdict(m, At).Title, pane.Title);
            Assert.Contains($"{v.Work.ByHand.Count} to check by hand", CalmPane.Verdict(m, At).Line, StringComparison.Ordinal);   // the Summary's, as before
        }
    }

    /// <summary>A line's tick ticks every open place of its rules: the line is done, its rules done (the fold says how
    /// many); the verdict never moves and nothing passes.</summary>
    [Fact]
    public void A_lines_tick_ticks_every_place_of_its_rules_and_never_a_pass()
    {
        foreach (var (name, m) in Real())
        {
            var v = m.Views!;
            var s = NotCheckedYet.Sections(v).First();
            var checks = HandChecks.None.WithAll(s.Places, true);
            Assert.True(NotCheckedYet.Done(s, checks));
            Assert.True(s.Rules.All(HandChecks.DoneRules(v.Work, checks).Contains), name);
            var fold = Layout(m, new HashSet<string> { NotCheckedYet.Key }, checks).OfType<NotCheckedYetEntry>().Single();
            Assert.Equal(s.Rules.Count, fold.Done);
            // the line ticked done, in the fold's "Checked by you" (GOD-12 item 2b): listed there once it is opened
            Assert.True(Assert.Single(Layout(m, new HashSet<string> { NotCheckedYet.Key, CheckedByYou.KeyOf(NotCheckedYet.Key) }, checks)
                                      .OfType<HandSectionEntry>(), e => e.Section.Key == s.Key).Done);
            Assert.Equal((CalmPane.Verdict(m, At).Title, CalmPane.Verdict(m, At).Status), (CalmPane.Verdict(m, At, checks, jobs: true).Title, CalmPane.Verdict(m, At, checks, jobs: true).Status));
            Assert.Equal(PaneTree.Count(v).Total.Pass, PaneTree.Count(v, checks).Total.Pass);
            Assert.False(NotCheckedYet.Done(s, HandChecks.None.WithAll(s.Places.Skip(1), true)));      // one place left: not done
            Assert.False(NotCheckedYet.Done(s, HandChecks.None.WithAll(s.Places, true).WithAll(s.Places, false)));
        }
    }

    /// <summary>Review round 1: a section's save not kept puts each place back as Project Information keeps it; when
    /// Revit never ran it, only that click's change is taken back, so a row ticked on its own before keeps its tick.</summary>
    [Fact]
    public void A_refused_section_tick_puts_back_each_place_as_the_project_keeps_it()
    {
        var (_, m) = Real().First();
        var s = NotCheckedYet.Sections(m.Views!).First(x => x.Places.Count >= 2);
        var a = s.Places[0];
        var b = s.Places[1];
        var before = HandChecks.None.With(a, true);                                  // A ticked on its own, kept
        var clicked = before.WithAll(s.Places, true);                                // the section ticked
        // the project keeps A alone: A stays, B goes
        var kept = clicked.RefusedAll(s.Places, true, new HashSet<string> { HandChecks.KeyOf(a) }, before);
        Assert.True(kept.Has(a));
        Assert.False(kept.Has(b));
        // Revit never ran it: the click taken back, A's own tick kept
        var busy = clicked.RefusedAll(s.Places, true, null, before);
        Assert.Equal(before.Words(), busy.Words());
    }

    /// <summary>Review round 2: the pane's own wiring of round 1's fixes, pinned on its words as the row tick's are
    /// (HandChecksTests): a refused section save restores each place through RefusedAll, only the places no later click
    /// touched, saved in one write; the keyboard back on the section's box.</summary>
    [Fact]
    public void The_panes_section_tick_restores_through_RefusedAll_and_keeps_the_keyboard()
    {
        var addin = Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin");
        var view = File.ReadAllText(Path.Combine(addin, "ResultsView.cs"), Encoding.UTF8);
        Assert.Contains("var mine = rows.Where(r => _tickClicks.GetValueOrDefault(HandChecks.KeyOf(r)) == clicks[HandChecks.KeyOf(r)]).ToList();", view, StringComparison.Ordinal);
        Assert.Contains("var back = now.Ticks.RefusedAll(mine, done, kept, before);", view, StringComparison.Ordinal);
        Assert.DoesNotContain("WithAll(rows, kept ?? !done)", view, StringComparison.Ordinal);
        Assert.Matches(@"if \(keyboard && section is not null\)\s*FocusSectionTick\(section\);", view);
        Assert.Contains("SaveTickSet(keys, done, kept =>", view, StringComparison.Ordinal);
        var pane = File.ReadAllText(Path.Combine(addin, "ResultsPane.cs"), Encoding.UTF8);
        Assert.Contains("why = HandChecksMark.Write(doc, ui.Application, string.Join(\" \", keys), done);", pane, StringComparison.Ordinal);
        Assert.Matches(@"catch\s*\{\s*refused\(KeptOf\(doc, keys\)\);\s*throw;\s*\}", pane);
    }

    /// <summary>Review round 1: with only the rules at the foot open, the line says them done once ticked.</summary>
    [Fact]
    public void The_line_says_the_rules_at_the_foot_done()
    {
        var work = new RuleWork(new HashSet<string>(), 0, new HashSet<string>(), new HashSet<string> { "r1", "r2" }, new HashSet<string>(),
                                [new RuleTally(Verdict.Complies, 11, 11)]);
        Assert.Equal("2 rules for you to check below", PaneJobs.Line(work, JobCounts.Zero with { Pass = 11 }, handOnly: 2));
        Assert.Equal("1 rule left for you to check below (1 done)", PaneJobs.Line(work, JobCounts.Zero with { Pass = 11 }, handOnly: 2, handDone: 1));
        Assert.Equal("2 rules for you to check below, all 2 done by you", PaneJobs.Line(work, JobCounts.Zero with { Pass = 11 }, handOnly: 2, handDone: 2));
    }

    /// <summary>The live Revit eval of 2026-12-15 (finding U11): the fold is named for what it holds, rules Gordium has and
    /// leaves to the architect to compare with the code's words, never in the words of "8 not checked yet" (rules with
    /// nothing to check them by) or By code's "Not checked by Gordium yet: Chapters…", which mean something else.</summary>
    [Fact]
    public void The_fold_is_named_for_the_architects_own_check_never_not_checked()
    {
        var words = NotCheckedYet.Words(new NotCheckedYetEntry(NotCheckedYet.Key, false, 36, 237, 0));
        Assert.Equal("For you to check against the code's words · 36 sections, 237 rules", words);
        Assert.Equal("For you to check against the code's words · 1 section, 1 rule · 1 done",
                     NotCheckedYet.Words(new NotCheckedYetEntry(NotCheckedYet.Key, false, 1, 1, 1)));
        foreach (var said in new[] { words, NotCheckedYet.Sub })
        {
            Assert.DoesNotContain("not checked", said, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("check these yet", said, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("pass", said.Replace("never makes a rule pass", "", StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase);
        }
    }

    private static IEnumerable<ResultRow> RowsUnder(CodeNode n) => n.Rows.Concat(n.Children.SelectMany(RowsUnder));

    /// <summary>GOD-12 item 2b: a section's line ticked done leaves the fold's list for its "Checked by you (1)", folded, at
    /// the fold's end (before Details); opened, the line is listed there, ticked. The fold's counts never move.</summary>
    [Fact]
    public void A_section_ticked_done_gathers_folded_at_the_folds_end()
    {
        Assert.NotEmpty(Real());
        foreach (var (name, m) in Real())
        {
            var v = m.Views!;
            var sections = NotCheckedYet.Sections(v);
            var s = sections.First();
            var checks = HandChecks.None.WithAll(s.Places, true);
            var plain = Layout(m, new HashSet<string> { NotCheckedYet.Key }).ToList();
            var folded = Layout(m, new HashSet<string> { NotCheckedYet.Key }, checks).ToList();
            Assert.Empty(plain.OfType<CheckedByYouEntry>());
            Assert.DoesNotContain(folded.OfType<HandSectionEntry>(), e => e.Section.Key == s.Key);
            var group = Assert.Single(folded.OfType<CheckedByYouEntry>());
            Assert.Equal((CheckedByYou.KeyOf(NotCheckedYet.Key), 1, false, "section"), (group.Key, group.Lines, group.Open, group.Noun));
            Assert.Equal([s.Key], group.Holds);
            Assert.IsType<DetailsEntry>(folded[folded.IndexOf(group) + 1]);
            Assert.Equal(sections.Skip(1).Select(x => x.Key), folded.OfType<HandSectionEntry>().Select(e => e.Section.Key));
            var (a, b) = (plain.OfType<NotCheckedYetEntry>().Single(), folded.OfType<NotCheckedYetEntry>().Single());
            Assert.Equal((a.Sections, a.Rules), (b.Sections, b.Rules));
            var opened = Layout(m, new HashSet<string> { NotCheckedYet.Key, group.Key }, checks).ToList();
            var og = opened.OfType<CheckedByYouEntry>().Single();
            var line = opened.OfType<HandSectionEntry>().Single(e => e.Section.Key == s.Key);
            Assert.True(line.Done, name);
            Assert.True(opened.IndexOf(line) > opened.IndexOf(og));
            Assert.All(opened.OfType<HandSectionEntry>().Where(e => e.Section.Key != s.Key), e => Assert.True(opened.IndexOf(e) < opened.IndexOf(og) && !e.Done));
        }
    }
}
