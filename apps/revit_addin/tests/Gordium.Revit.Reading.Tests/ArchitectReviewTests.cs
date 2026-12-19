using System.Text;
using System.Text.Json;
using Gordium.Worker;
using Xunit;
using Xunit.Abstractions;

namespace Gordium.Revit.Reading.Tests;

/// <summary>GOD-20 (Luke's Linear issue; Ben approved 2026-12-18): the filters are Fail, Needs input, Architect review,
/// Pass (and All), and "For you to check against the code's words" is gone, its rules under Architect review. Its safety
/// rule, held on the real answers the pane tests read and on every answer in the folder GORDIUM_GROUP_EVAL names (the
/// live Revit models' answers, never committed): nothing is hidden. Every result the tree lists is listed under All;
/// every fail under Fail, every pass under Pass; every result waiting on the architect (Needs you, Check by hand) under
/// Needs input or Architect review; and every open place of every rule to check by hand, the rules the removed section
/// listed, under Architect review. Only labels and grouping change: each result's status is its verdict's, whatever the
/// filter. Under Architect review, the rules to check by hand are grouped by their law section, each section with one
/// "I checked this section" tick and counted once (Gordium's default, chosen while working autonomously at Ben's request, 2026-12-19); a section
/// tick marks exactly its rules, and a tick never covers a result that has changed since. Each test fails when its part is
/// taken out.</summary>
public sealed class ArchitectReviewTests(ITestOutputHelper output)
{
    private static readonly WorkerAbout About = new("1.3", "gordium.site/1", new string('f', 64), new Dictionary<string, string>());
    private static readonly string Answers = Path.Combine(Env.Repo, "apps", "revit_addin", "tests", "Gordium.Revit.Reading.Tests", "answers");
    private static readonly DateTime At = new(2026, 12, 18, 9, 0, 0);

    private static ResultModel? Load(string path)
    {
        if (!File.Exists(path))
            return null;
        var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
        var r = CheckResult.Parse(new WorkerAnswer(doc.RootElement.GetProperty("result").Clone(), About));
        return ResultRows.Build(r, "New Construction", [], null) with { Views = ResultViews.Build(r, CheckSetChoice.All) };
    }

    /// <summary>The four-unit and twelve-unit apartments' answers, and every answer in GORDIUM_GROUP_EVAL's folder.</summary>
    private static IEnumerable<(string Name, ResultModel Model)> Buildings()
    {
        var files = new List<string> { Path.Combine(Answers, "four_unit_apartment_check_answer.json"), Path.Combine(Answers, "twelve_unit_apartment_check_answer.json") };
        if (Environment.GetEnvironmentVariable("GORDIUM_GROUP_EVAL") is { Length: > 0 } more && Directory.Exists(more))
            files.AddRange(Directory.GetFiles(more, "*.json").Order(StringComparer.Ordinal));
        foreach (var file in files)
            if (Load(file) is { } m)
                yield return (Path.GetFileNameWithoutExtension(file), m);
    }

    private static IReadOnlyList<ListEntry> Lay(ResultModel m, IReadOnlySet<string> open, HandChecks? checks = null) =>
        CalmPane.Layout(m.Views!, ResultList.Place(m), open, null, null, false, null, null, checks)!;

    /// <summary>The list under <paramref name="filter"/> with every book, chapter, section, rule line, issue group and
    /// "Checked by you" opened: every result the filter can reach.</summary>
    private static IReadOnlyList<ListEntry> Opened(ResultModel m, PaneFilter filter, HandChecks? checks = null)
    {
        var open = new HashSet<string>(StringComparer.Ordinal);
        PaneTree.Choose(open, filter);
        for (var i = 0; i < 12; i++)
        {
            var before = open.Count;
            foreach (var e in Lay(m, open, checks))
                if (e is CheckedByYouEntry y)
                    open.Add(y.Key);
                else if (e is CodeNodeEntry or RuleLineEntry or IssueGroupEntry && ResultViewList.KeyToggles(e, "Right") is { } k)
                    open.Add(k);
            if (open.Count == before)
                break;
        }
        return Lay(m, open, checks);
    }

    private static IEnumerable<ResultRow> RowsUnder(CodeNode n) => n.Rows.Concat(n.Children.SelectMany(RowsUnder));

    /// <summary>The rules "For you to check against the code's words" listed before GOD-20, by its own definition (plan A5,
    /// frozen here as it was: NotCheckedYet.Rules): the rules to check by hand less those with a decision on a place in
    /// review (those were "Your call").</summary>
    private static HashSet<string> SectionRules(ResultViewsModel v)
    {
        var work = v.Work;
        var calls = (v.WholeFix ?? v.Fix).SelectMany(g => g.Cards).Where(c => c.Kind == FixKind.Decide)
                        .SelectMany(c => c.Rows).Where(r => r.Verdict == Verdict.NeedsReview && !work.LawsDown.Contains(r.RuleKey))
                        .Select(r => r.RuleKey).Where(work.ByHand.Contains).ToHashSet(StringComparer.Ordinal);
        return work.Told ? work.ByHand.Where(r => !calls.Contains(r)).ToHashSet(StringComparer.Ordinal) : [];
    }

    /// <summary>The coverage proof (GOD-20's safety rule): rule by rule, every open place of every rule the removed section
    /// listed is reachable under Architect review; and every result stays reachable: under All every one, under Fail every
    /// fail, under Pass every pass, and every result waiting on the architect under Needs input or Architect review.
    /// Each result's status is the same under every filter.</summary>
    [Fact]
    public void Nothing_is_hidden_and_every_rule_the_section_listed_is_under_Architect_review()
    {
        var seen = 0;
        foreach (var (name, m) in Buildings())
        {
            var v = m.Views!;
            if (Lay(m, new HashSet<string>()) is null)
                continue;
            seen++;
            var tree = v.Code.SelectMany(RowsUnder).DistinctBy(r => r.Id).ToList();
            var tally = PaneTree.Count(v);
            var listed = new Dictionary<PaneFilter, HashSet<string>>();
            foreach (var f in PaneTree.Filters)
            {
                var rows = Opened(m, f).OfType<ListRowEntry>().ToList();
                listed[f] = rows.Select(e => e.Row.Row.Id).ToHashSet(StringComparer.Ordinal);
                // only labels and grouping change: a result's status under any filter is its own (its verdict's)
                Assert.All(rows, e => Assert.Equal(tally.Marks[e.Row.Row.Id].Status, e.Mark!.Status));
                // only a row waiting on the architect says "Architect review"; a place not checked yet keeps its word
                // (review round 1)
                Assert.All(rows.Where(e => e.Mark!.Status is not (RowStatus.NeedsYou or RowStatus.ByHand)),
                           e => Assert.NotEqual(PaneTree.ReviewWord, PaneTree.RowWord(e.Mark!)));
            }
            string Missing(IEnumerable<ResultRow> rows, PaneFilter f) =>
                string.Join(", ", rows.Where(r => !listed[f].Contains(r.Id)).Take(5).Select(r => r.Id));
            var status = tree.ToDictionary(r => r.Id, r => tally.Marks[r.Id].Status);
            // every result under All
            Assert.True(tree.All(r => listed[PaneFilter.All].Contains(r.Id)), $"{name}: under All, missing {Missing(tree, PaneFilter.All)}");
            // every fail under Fail (and under every filter: safety rule 2), every pass under Pass
            var fails = tree.Where(r => status[r.Id] == RowStatus.Fail).ToList();
            foreach (var f in PaneTree.Filters)
                Assert.True(fails.All(r => listed[f].Contains(r.Id)), $"{name}: a fail hidden under {f}: {Missing(fails, f)}");
            var passes = tree.Where(r => status[r.Id] == RowStatus.Pass).ToList();
            Assert.True(passes.All(r => listed[PaneFilter.Pass].Contains(r.Id)), $"{name}: under Pass, missing {Missing(passes, PaneFilter.Pass)}");
            // every result waiting on the architect under Needs input or Architect review
            var waiting = tree.Where(r => status[r.Id] is RowStatus.NeedsYou or RowStatus.ByHand).ToList();
            var asked = listed[PaneFilter.NeedsInput].Union(listed[PaneFilter.Review]).ToHashSet(StringComparer.Ordinal);
            Assert.True(waiting.All(r => asked.Contains(r.Id)),
                        $"{name}: waiting on the architect, under neither job filter: {string.Join(", ", waiting.Where(r => !asked.Contains(r.Id)).Take(5).Select(r => r.Id))}");
            // the removed section's rules, rule by rule: every open place of each, in the tree, under Architect review
            var section = SectionRules(v);
            var inTree = tree.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
            var places = section.SelectMany(r => v.Work.ByHandPlaces[r]).ToList();
            Assert.True(places.All(r => inTree.Contains(r.Id)), $"{name}: a place of the section's rules not in the tree");
            var notCovered = section.Where(rule => !v.Work.ByHandPlaces[rule].All(p => listed[PaneFilter.Review].Contains(p.Id))).ToList();
            Assert.True(notCovered.Count == 0, $"{name}: {notCovered.Count} of the section's rules not under Architect review: {string.Join(", ", notCovered.Take(5))}");
            // and every rule to check by hand at all (with a decision or not)
            Assert.All(v.Work.ByHand, rule => Assert.All(v.Work.ByHandPlaces[rule], p => Assert.Contains(p.Id, listed[PaneFilter.Review])));
            // the eval's numbers
            var jobs = PaneJobs.Of(v).Counts;
            output.WriteLine($"{name}: section rules {section.Count} ({places.Count} places), all under Architect review; "
                             + $"buttons Fail {v.Work.Fails.Count} · Needs input {jobs.NeedsInput} · Architect review {jobs.Review} · Pass {v.Work.Complies}; "
                             + string.Join(" · ", PaneTree.Filters.Select(f => $"{f} lists {listed[f].Count}")) + $" of {tree.Count} results");
        }
        Assert.True(seen >= 1, $"{seen} buildings");
    }

    /// <summary>The section is gone: no filter's list holds it, nor any line saying "check against the code's words"; the
    /// pane's line counts the rules to check by hand as to do (Architect review's), and the Summary's rule line is as
    /// before; the verdict is the same everywhere.</summary>
    [Fact]
    public void The_section_is_gone_and_its_rules_are_counted_under_Architect_review()
    {
        Assert.DoesNotContain(PaneFilter.ByHand, PaneTree.Filters);
        Assert.Equal(PaneFilter.Review, PaneTree.Filters[2]);
        foreach (var (name, m) in Buildings().Take(2))
        {
            var v = m.Views!;
            foreach (var f in PaneTree.Filters)
            {
                var entries = Opened(m, f);
                Assert.IsType<DetailsEntry>(entries[^1]);
                Assert.DoesNotContain(entries, e => ResultViewList.Spoken(e) is { } said && said.Contains("check against the code's words", StringComparison.Ordinal));
            }
            var jobs = PaneJobs.Of(v).Counts;
            var review = PaneJobs.Of(v).RowJobs.Where(kv => kv.Value.Contains(Job.Review)).Select(kv => kv.Key).ToHashSet();
            var reviewRules = v.Code.SelectMany(RowsUnder).Where(r => review.Contains(r.Id)).Select(r => r.RuleKey).ToHashSet();
            Assert.True(SectionRules(v).IsSubsetOf(reviewRules), name);
            Assert.True(v.Work.ByHand.IsSubsetOf(reviewRules), name);
            // the rules to check by hand counted once per law section, every other rule under review once
            Assert.Equal(SectionRules(v), HandSections.Rules(v).ToHashSet());
            var hand = HandSections.Of(v);
            var sections = reviewRules.Where(hand.ByRule.ContainsKey).Select(r => hand.ByRule[r].Key).ToHashSet();
            Assert.True(sections.Count > 0, name);
            Assert.True(sections.Count < SectionRules(v).Count, name);         // fewer sections than rules: grouped
            Assert.Equal(sections.Count, jobs.Sections);
            Assert.Equal(reviewRules.Count(r => !hand.ByRule.ContainsKey(r)) + sections.Count, jobs.Review);
            var pane = CalmPane.Verdict(m, At, jobs: true);
            Assert.Contains($"{jobs.NeedsInput + jobs.Review - jobs.Sections} to do · {jobs.Sections} sections to check by hand", pane.Line, StringComparison.Ordinal);
            Assert.DoesNotContain("below", pane.Line, StringComparison.Ordinal);
            Assert.Equal(CalmPane.Verdict(m, At).Title, pane.Title);
            Assert.Equal(CalmPane.Verdict(m, At).Status, pane.Status);
            Assert.Contains($"{v.Work.ByHand.Count} to check by hand", CalmPane.Verdict(m, At).Line, StringComparison.Ordinal);   // the Summary's, as before
            output.WriteLine($"{name}: {pane.Line}");
        }
    }

    /// <summary>A rule to check by hand whose every place is ticked done stays under Architect review (in its section's
    /// "Checked by you"), leaves its count, and never passes: the verdict and the Pass count never move.</summary>
    [Fact]
    public void A_ticked_rule_stays_under_Architect_review_and_never_passes()
    {
        foreach (var (name, m) in Buildings().Take(2))
        {
            var v = m.Views!;
            var rule = SectionRules(v).First(r => v.Work.ByHandPlaces[r].Count > 0);
            var checks = HandChecks.None;
            foreach (var p in v.Work.ByHandPlaces[rule])
                checks = checks.With(p, true);
            Assert.Contains(rule, HandChecks.DoneRules(v.Work, checks));
            var listed = Opened(m, PaneFilter.Review, checks).OfType<ListRowEntry>().ToList();
            Assert.All(v.Work.ByHandPlaces[rule], p => Assert.Contains(listed, e => e.Row.Row.Id == p.Id && e.Mark!.Done == true));
            // its section leaves the count only once every rule of it is done (a section is counted once)
            var alone = HandSections.Of(v).ByRule[rule].Rules.Count == 1 ? 1 : 0;
            Assert.Equal(PaneJobs.Of(v).Counts.Review - alone, PaneJobs.Of(v, checks).Counts.Review);
            Assert.Equal(PaneJobs.Of(v).Counts.Sections - alone, PaneJobs.Of(v, checks).Counts.Sections);
            Assert.Equal(PaneTree.Count(v).Total.Pass, PaneTree.Count(v, checks).Total.Pass);
            Assert.Equal((CalmPane.Verdict(m, At).Title, CalmPane.Verdict(m, At).Status),
                         (CalmPane.Verdict(m, At, checks, jobs: true).Title, CalmPane.Verdict(m, At, checks, jobs: true).Status));
            Assert.Contains("1 rule checked by you", CalmPane.Verdict(m, At, checks, jobs: true).Line, StringComparison.Ordinal);
            output.WriteLine($"{name}: {rule} ticked, {v.Work.ByHandPlaces[rule].Count} place(s)");
        }
    }

    /// <summary>Every rule to check by hand is in exactly one law section, each section's places are exactly its rules'
    /// open places, and under Architect review every section holding one has its "I checked this section" at the head of
    /// its opened section in the tree, never under another filter.</summary>
    [Fact]
    public void Each_rule_to_check_by_hand_is_in_one_section_and_each_section_has_its_tick_under_Architect_review()
    {
        foreach (var (name, m) in Buildings())
        {
            var v = m.Views!;
            if (Lay(m, new HashSet<string>()) is null || !v.Work.Told)
                continue;
            var hand = HandSections.Of(v);
            Assert.Null(hand.Other);            // every rule's rows sit under a code-book node (review round 3): none untickable
            var all = hand.All;
            Assert.Equal(HandSections.Rules(v).Order(StringComparer.Ordinal), all.SelectMany(s => s.Rules).Order(StringComparer.Ordinal));
            Assert.Equal(all.Sum(s => s.Rules.Count), all.SelectMany(s => s.Rules).Distinct().Count());     // each rule once
            Assert.All(all, s => Assert.Equal(s.Rules.SelectMany(r => v.Work.ByHandPlaces[r]).Select(p => p.Id), s.Places.Select(p => p.Id)));
            // its rows sit in its section: every rule of a section has a row under that section's node
            foreach (var (node, s) in hand.ByNode)
            {
                var here = node.Rows.Concat(node.Children.Where(c => c.Level == CodeLevel.Rule).SelectMany(c => c.Rows)).Select(r => r.RuleKey).ToHashSet();
                Assert.True(s.Rules.All(here.Contains), $"{name}: {s.Title}");
            }
            var ticks = Opened(m, PaneFilter.Review).OfType<HandSectionTickEntry>().ToList();
            Assert.Equal(hand.ByNode.Values.Where(s => s.Places.Count > 0).Select(s => s.Key).Order(StringComparer.Ordinal),
                         ticks.Select(t => t.Section.Key).Order(StringComparer.Ordinal));
            Assert.All(ticks, t => Assert.False(t.Done));
            Assert.Equal(ticks.Count, ticks.Select(t => t.Key).Distinct().Count());
            foreach (var f in PaneTree.Filters.Where(f => f != PaneFilter.Review))
                Assert.DoesNotContain(Opened(m, f), e => e is HandSectionTickEntry);
            Assert.All(ticks, t => Assert.StartsWith(HandSections.TickWords + ": ", ResultViewList.Spoken(t), StringComparison.Ordinal));
            Assert.All(ticks, t => Assert.True(ResultList.Stops(t)));
            output.WriteLine($"{name}: {SectionRules(v).Count} rules to check by hand in {all.Count} sections; {ticks.Count} ticks under Architect review; "
                             + CalmPane.Verdict(m, At, jobs: true).Line);
        }
    }

    /// <summary>A section's tick marks exactly the rules of that section done, and nothing else: every open place of its
    /// rules ticked, no other result's; its count leaves Architect review once; each result's status, the Pass count and
    /// the verdict never move; and unticked, everything is as before.</summary>
    [Fact]
    public void A_section_tick_marks_exactly_its_rules_and_nothing_else()
    {
        foreach (var (name, m) in Buildings().Take(2))
        {
            var v = m.Views!;
            var hand = HandSections.Of(v);
            var section = hand.ByNode.Values.Where(s => s.Places.Count > 0).OrderByDescending(s => s.Rules.Count).First();
            Assert.True(section.Rules.Count >= 2, $"{name}: a section of {section.Rules.Count} rule(s)");
            var checks = HandChecks.None.WithAll(section.Places, true);
            Assert.Equal(section.Rules.Order(StringComparer.Ordinal), HandChecks.DoneRules(v.Work, checks).Order(StringComparer.Ordinal));
            var mine = section.Places.Select(p => p.Id).ToHashSet();
            Assert.All(v.Code.SelectMany(RowsUnder), r => Assert.Equal(mine.Contains(r.Id), checks.Has(r)));
            Assert.Equal(PaneJobs.Of(v).Counts.Sections - 1, PaneJobs.Of(v, checks).Counts.Sections);
            Assert.Equal(PaneJobs.Of(v).Counts.Review - 1, PaneJobs.Of(v, checks).Counts.Review);
            Assert.Equal(PaneJobs.Of(v).Counts.NeedsInput, PaneJobs.Of(v, checks).Counts.NeedsInput);
            var before = PaneTree.Count(v);
            var after = PaneTree.Count(v, checks);
            Assert.All(after.Marks, kv => Assert.Equal(before.Marks[kv.Key].Status, kv.Value.Status));
            // the rule counts never move; only the rules done, which stay to check by hand (ByHand), are said done
            Assert.Equal(0, before.Total.Done);
            Assert.Equal(section.Rules.Count, after.Total.Done);
            Assert.Equal(before.Total with { Done = section.Rules.Count }, after.Total);
            Assert.Equal((CalmPane.Verdict(m, At).Title, CalmPane.Verdict(m, At).Status),
                         (CalmPane.Verdict(m, At, checks, jobs: true).Title, CalmPane.Verdict(m, At, checks, jobs: true).Status));
            Assert.Contains($"{RuleCounts.RulesWords(section.Rules.Count)} checked by you", CalmPane.Verdict(m, At, checks, jobs: true).Line, StringComparison.Ordinal);
            // drawn: its tick done, every other section's not; its places still listed under Architect review, ticked
            var opened = Opened(m, PaneFilter.Review, checks);
            Assert.All(opened.OfType<HandSectionTickEntry>(), t => Assert.Equal(t.Section.Key == section.Key, t.Done));
            Assert.All(section.Places, p => Assert.Contains(opened.OfType<ListRowEntry>(), e => e.Row.Row.Id == p.Id && e.Mark!.Done == true));
            // unticked: as before
            Assert.Equal(HandChecks.None.Words(), checks.WithAll(section.Places, false).Words());
            output.WriteLine($"{name}: {section.Title} ({section.Rules.Count} rules, {section.Places.Count} places) ticked");
        }
    }

    /// <summary>A tick never covers a result that has changed since (each place's own fingerprint: HandChecks rule 4): a
    /// place of a ticked section whose result later fails, or says other words, is no longer ticked, and a rule no longer
    /// to check by hand (it fails now) is never done by an old tick.</summary>
    [Fact]
    public void A_section_tick_never_covers_a_result_that_changed_since()
    {
        var (name, m) = Buildings().First();
        var v = m.Views!;
        var section = HandSections.Of(v).ByNode.Values.Where(s => s.Places.Count > 0).OrderByDescending(s => s.Rules.Count).First();
        var checks = HandChecks.None.WithAll(section.Places, true);
        var place = section.Places[0];
        Assert.True(checks.Has(place));
        Assert.False(checks.Has(place with { Verdict = Verdict.DoesNotComply, VerdictWords = "Does not comply" }), name);
        Assert.False(checks.Has(place with { Reason = place.Reason + " (changed)" }), name);
        // the section's tick: done with every place as ticked, never once one of them has changed since
        Assert.True(HandSections.Done(section, checks));
        var changed = section with { Places = [place with { Verdict = Verdict.DoesNotComply, VerdictWords = "Does not comply" }, .. section.Places.Skip(1)] };
        Assert.False(HandSections.Done(changed, checks), name);
        var rule = place.RuleKey;
        var failsNow = v.Work with { ByHand = v.Work.ByHand.Where(r => r != rule).ToHashSet(), Fails = v.Work.Fails.Append(rule).ToHashSet() };
        Assert.DoesNotContain(rule, HandChecks.DoneRules(failsNow, checks));
    }
}
