using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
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
/// "I checked the by-hand rules here" tick and counted once (Gordium's default, chosen while working autonomously at Ben's request, 2026-12-19); a section
/// tick marks exactly its rules, and a tick never covers a result that has changed since. Each test fails when its part is
/// taken out.</summary>
public sealed class ArchitectReviewTests(ITestOutputHelper output)
{
    private static readonly WorkerAbout About = new("1.3", "gordium.site/1", new string('f', 64), new Dictionary<string, string>());
    private static readonly string Answers = Path.Combine(Env.Repo, "apps", "revit_addin", "tests", "Gordium.Revit.Reading.Tests", "answers");
    private static readonly DateTime At = new(2026, 12, 18, 9, 0, 0);

    private static ResultModel? Load(string path)
    {
        if (!File.Exists(MadeAnswers.Need(path)))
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
    /// "Reviewed by you" opened: every result the filter can reach.</summary>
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
            {
                // a made answer the tree doesn't draw is a failure, never a building quietly left out (review round 2)
                Assert.False(MadeAnswers.Made.ContainsKey(name + ".json"), $"{name}: the tree draws nothing");
                continue;
            }
            seen++;
            var tree = v.Code.SelectMany(RowsUnder).DistinctBy(r => r.Id).ToList();
            var tally = PaneTree.Count(v);
            var listed = new Dictionary<PaneFilter, HashSet<string>>();
            foreach (var f in PaneTree.Filters)
            {
                var opened = Opened(m, f);
                var rows = opened.OfType<ListRowEntry>().ToList();
                // what the filter lists: its rows, and the fails letter's items (the Fail filter's list since GOD-28, its
                // fails numbered there, never as rows: FailLetter.cs), each item every failing result of its rule
                var lettered = opened.OfType<FailItemEntry>().SelectMany(i => i.Fail.Rows).ToList();
                listed[f] = rows.Select(e => e.Row.Row.Id).Concat(lettered.Select(r => r.Id)).ToHashSet(StringComparer.Ordinal);
                // the letter holds fails only
                Assert.All(lettered, r => Assert.Equal(RowStatus.Fail, tally.Marks[r.Id].Status));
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
            // (the places of the rules that pass: GOD-121, Pass lists its own rules; a complying place of a rule still open
            // is under All, its open places under its rule's filter)
            var passes = tree.Where(r => status[r.Id] == RowStatus.Pass && v.Work.Passes.Contains(r.RuleKey)).ToList();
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
                             + $"buttons Fail {v.Work.Fails.Count} · Needs input {v.Work.NeedsInput.Count} · Architect review {v.Work.ForReview.Count} · Pass {v.Work.Complies}; "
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
            var pane = CalmPane.Verdict(m, At);
            // GOD-121: the line says Architect review's rules, its button's count (the sections are its ticks, not a count)
            Assert.Matches($@"(^| · )({v.Work.ByHand.Count}|{RuleCounts.RulesWords(v.Work.ByHand.Count)}) for architect review( · |$)", pane.Line);
            Assert.DoesNotContain(" to do", pane.Line, StringComparison.Ordinal);
            Assert.DoesNotContain("below", pane.Line, StringComparison.Ordinal);
            Assert.Equal(CalmPane.Verdict(m, At).Title, pane.Title);
            Assert.Equal(CalmPane.Verdict(m, At).Status, pane.Status);
            Assert.Equal(CalmPane.CountLine(v.Work), CalmPane.Verdict(m, At).Line);   // the Summary's: the same line (GOD-121)
            output.WriteLine($"{name}: {pane.Line}");
        }
    }

    /// <summary>A rule to check by hand whose every place is ticked done stays under Architect review (in its section's
    /// "Reviewed by you"), stays in its count (GOD-30), and never passes: the verdict and the Pass count never move.</summary>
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
            // GOD-30 (the pane design pass): a Reviewed tick never changes a count; the rule stays to review
            Assert.Equal(PaneJobs.Of(v).Counts, PaneJobs.Of(v, checks).Counts);
            Assert.Equal(PaneTree.Count(v).Total.Pass, PaneTree.Count(v, checks).Total.Pass);
            Assert.Equal((CalmPane.Verdict(m, At).Title, CalmPane.Verdict(m, At).Status),
                         (CalmPane.Verdict(m, At, checks).Title, CalmPane.Verdict(m, At, checks).Status));
            Assert.Contains("(1 reviewed by you)", CalmPane.Verdict(m, At, checks).Line, StringComparison.Ordinal);
            output.WriteLine($"{name}: {rule} ticked, {v.Work.ByHandPlaces[rule].Count} place(s)");
        }
    }

    /// <summary>Every rule to check by hand is in exactly one law section, each section's places are exactly its rules'
    /// open places, and under Architect review every section holding one has its "I checked the by-hand rules here" at the head of
    /// its opened section in the tree, never under another filter.</summary>
    [Fact]
    public void Each_rule_to_check_by_hand_is_in_one_section_and_each_section_has_its_tick_under_Architect_review()
    {
        foreach (var (name, m) in Buildings())
        {
            var v = m.Views!;
            if (Lay(m, new HashSet<string>()) is null)
                MadeAnswers.NotLeftOut(name, "the tree draws nothing of it");
            if (!v.Work.Told)
                MadeAnswers.NotLeftOut(name, "it tells no work apart (no result in review sends its asks)");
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
            Assert.All(ticks, t => Assert.Equal(HandSections.Name(t.Section), ResultViewList.Spoken(t)));
            Assert.All(ticks, t => Assert.True(ResultList.Stops(t)));
            output.WriteLine($"{name}: {SectionRules(v).Count} rules to check by hand in {all.Count} sections; {ticks.Count} ticks under Architect review; "
                             + CalmPane.Verdict(m, At).Line);
        }
    }

    /// <summary>A section's tick marks exactly the rules of that section done, and nothing else: every open place of its
    /// rules ticked, no other result's; no count moves (GOD-30); each result's status, the Pass count and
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
            // GOD-30: the section's tick never changes a count (its rules stay to review, said reviewed by you)
            Assert.Equal(PaneJobs.Of(v).Counts, PaneJobs.Of(v, checks).Counts);
            var before = PaneTree.Count(v);
            var after = PaneTree.Count(v, checks);
            Assert.All(after.Marks, kv => Assert.Equal(before.Marks[kv.Key].Status, kv.Value.Status));
            // the rule counts never move; only the rules done, which stay to check by hand (ByHand), are said done
            Assert.Equal(0, before.Total.Done);
            Assert.Equal(section.Rules.Count, after.Total.Done);
            Assert.Equal(before.Total with { Done = section.Rules.Count }, after.Total);
            Assert.Equal((CalmPane.Verdict(m, At).Title, CalmPane.Verdict(m, At).Status),
                         (CalmPane.Verdict(m, At, checks).Title, CalmPane.Verdict(m, At, checks).Status));
            Assert.Contains($"({section.Rules.Count} reviewed by you)", CalmPane.Verdict(m, At, checks).Line, StringComparison.Ordinal);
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

    // ---- review round 5: hand-made answers mixing a rule's places --------------------------------------------------

    private const string ReviewWhen = "review_when:the law asks a person to decide here (its review condition holds)";

    /// <summary>A result of rule <paramref name="rule"/> in chapter 10, asking <paramref name="asks"/> (kind, key) each.</summary>
    private static JsonObject Place(string rule, string id, string status, params (string Kind, string Key)[] asks)
    {
        var item = HandChecksTests.In("10", rule, UxAnswers.Item(id, status, $"{rule} · {id}", quote: "the law's words for " + rule));
        if (asks.Length > 0)
            item["asks"] = new JsonArray([.. asks.Select(a => (JsonNode)new JsonObject
            {
                ["kind"] = a.Kind, ["key"] = a.Key, ["headline"] = $"{a.Kind} {a.Key}", ["why"] = "w", ["elements"] = new JsonArray(),
            })]);
        return item;
    }

    /// <summary>Finding A of review round 5: a section ticked, then the same results checked again with a call to make
    /// that came up since on one of them (a review_when that now holds: the checker adds a decide ask, the result's
    /// words all the same). The old tick never covers it: its rule is not done, its call is counted under Architect
    /// review, and its line is not folded into "Reviewed by you". The rule beside it, unchanged, stays done.</summary>
    [Fact]
    public void A_call_that_comes_up_since_a_section_tick_is_never_hidden_by_it()
    {
        ResultModel Run(bool call) => HandChecksTests.Model(HandChecksTests.Answer("needs_review",
            Place("P", "general.p@-/d1", "needs_review", call ? [("confirm", "confirm:p"), ("decide", ReviewWhen)] : [("confirm", "confirm:p")]),
            Place("Q", "general.q@-/d1", "needs_review", ("confirm", "confirm:q"))));
        var first = Run(call: false);
        var section = Assert.Single(HandSections.Of(first.Views!).All);
        Assert.Equal(new[] { "P", "Q" }, section.Rules.Order(StringComparer.Ordinal));
        var checks = HandChecks.None.WithAll(section.Places, true);
        Assert.Equal(new[] { "P", "Q" }, HandChecks.DoneRules(first.Views!.Work, checks).Order(StringComparer.Ordinal));
        Assert.Equal(1, PaneJobs.Of(first.Views!, checks).Counts.Review);     // reviewed, still counted (GOD-30)

        var again = Run(call: true);
        var v = again.Views!;
        var p = v.Code.SelectMany(RowsUnder).Single(r => r.Id == "general.p@-/d1");
        var was = section.Places.Single(r => r.Id == p.Id);
        Assert.Equal(HandChecks.KeyOf(was), HandChecks.KeyOf(p with { Asks = was.Asks }));      // only its asks changed
        Assert.Contains("P", v.Work.ByHand);
        Assert.Contains("P", HandSections.CallRules(v));
        // the rule with the new call is not done; the one beside it is
        Assert.Equal(new[] { "Q" }, HandChecks.DoneRules(v.Work, checks));
        Assert.False(checks.Has(p));
        // its call counted under Architect review, one item, beside Q's section (reviewed, still counted: GOD-30)
        var jobs = PaneJobs.Of(v, checks);
        Assert.Equal(2, jobs.Counts.Review);
        Assert.Equal(1, jobs.Counts.Sections);
        Assert.True(jobs.Asks(p.Id, Job.Review));
        // its line listed under Architect review, not ticked and not folded into "Reviewed by you"
        var opened = Opened(again, PaneFilter.Review, checks);
        Assert.Contains(opened.OfType<ListRowEntry>(), e => e.Row.Row.Id == p.Id && e.Mark!.Done != true);
        Assert.All(opened.OfType<CheckedByYouEntry>(), y => Assert.DoesNotContain(p.Id, y.Holds));
        Assert.Equal(PaneTree.Count(v).Total.Pass, PaneTree.Count(v, checks).Total.Pass);
        Assert.Equal((CalmPane.Verdict(again, At).Title, CalmPane.Verdict(again, At).Status),
                     (CalmPane.Verdict(again, At, checks).Title, CalmPane.Verdict(again, At, checks).Status));
    }

    /// <summary>A result that asks only a confirm keeps the fingerprint it had before review round 5 added asks to it
    /// (the ticks projects keep still match), and every other ask, or none in review, makes another.</summary>
    [Fact]
    public void A_confirm_only_tick_keeps_its_fingerprint_and_any_other_ask_changes_it()
    {
        var m = HandChecksTests.Model(HandChecksTests.Answer("needs_review", Place("P", "general.p@-/d1", "needs_review", ("confirm", "confirm:p"))));
        var p = m.Views!.Code.SelectMany(RowsUnder).Single(r => r.Id == "general.p@-/d1");
        Assert.Equal(new[] { new RowAsk("confirm", "confirm:p") }, p.Asks);
        var key = HandChecks.KeyOf(p);
        Assert.Equal(key, HandChecks.KeyOf(p with { Asks = [new RowAsk("confirm", "confirm:other")] }));
        foreach (var asks in new RowAsk[][]
                 {
                     [new("confirm", "confirm:p"), new("decide", ReviewWhen)], [new("decide", "flag")], [new("open_question", "q")],
                     [new("mark", "field:building.q")], [],
                 })
            Assert.NotEqual(key, HandChecks.KeyOf(p with { Asks = asks }));
        // two calls told apart
        Assert.NotEqual(HandChecks.KeyOf(p with { Asks = [new("decide", "flag")] }), HandChecks.KeyOf(p with { Asks = [new("decide", ReviewWhen)] }));
        // a place not checked yet asks nothing, and keeps its fingerprint
        var n = p with { Verdict = Verdict.NotChecked, Asks = [] };
        Assert.Equal(HandChecks.KeyOf(n), HandChecks.KeyOf(n with { Asks = [new("confirm", "confirm:p")] }));
    }

    /// <summary>Finding B of review round 5 (the false-pass guard): a rule whose confirm place sits beside a place asking
    /// an open question (X), a call (Y) or failing (Z) is never in a law section, so a section's tick never covers it; a
    /// confirm-only rule (W) is. With every section ticked, and then with every result offered a tick ticked too, X, Y and Z
    /// are each still counted, only W (or, ticked place by place, Y) is done, and the verdict never moves.</summary>
    [Fact]
    public void A_rule_mixing_a_confirm_with_a_question_a_call_or_a_fail_is_never_in_a_section()
    {
        var m = HandChecksTests.Model(HandChecksTests.Answer("does_not_comply",
            Place("X", "general.x@-/d1", "needs_review", ("confirm", "confirm:x1")),
            Place("X", "general.x@-/d2", "needs_review", ("open_question", "open:x2")),
            Place("Y", "general.y@-/d1", "needs_review", ("confirm", "confirm:y1")),
            Place("Y", "general.y@-/d2", "needs_review", ("decide", ReviewWhen)),
            Place("Z", "general.z@-/d1", "needs_review", ("confirm", "confirm:z1")),
            Place("Z", "general.z@-/d2", "does_not_comply"),
            Place("W", "general.w@-/d1", "needs_review", ("confirm", "confirm:w1"))));
        var v = m.Views!;
        var work = v.Work;
        Assert.True(work.Told);
        // an open question about the law is Architect review's (GOD-121): X with Y, each its own item, in no section
        Assert.DoesNotContain("X", work.FromYou);
        Assert.Contains("X", work.ByHand);
        Assert.Contains("Y", work.ByHand);
        Assert.Equal(new[] { "X", "Y" }, HandSections.CallRules(v).Order(StringComparer.Ordinal));
        Assert.Contains("Z", work.Fails);
        Assert.DoesNotContain("Z", work.ByHand);
        var hand = HandSections.Of(v);
        var all = hand.All;
        Assert.Equal(new[] { "W" }, all.SelectMany(s => s.Rules));
        Assert.All(new[] { "X", "Y", "Z" }, r => Assert.False(hand.ByRule.ContainsKey(r), r));
        Assert.All(all.SelectMany(s => s.Places), pl => Assert.Equal("W", pl.RuleKey));

        var plain = PaneJobs.Of(v);
        void StillCounted(HandChecks checks, string what)
        {
            var jobs = PaneJobs.Of(v, checks);
            Assert.True(jobs.Asks("general.x@-/d2", Job.Review) || PaneJobs.NeedsInput.Any(j => jobs.Asks("general.x@-/d2", j)), what);
            Assert.True(jobs.Asks("general.y@-/d2", Job.Review), what);
            Assert.Equal(1, jobs.Counts.Fail);
            Assert.Contains("Z", v.Work.Fails);
            var done = HandChecks.DoneRules(v.Work, checks);
            Assert.DoesNotContain("Z", done);
            Assert.Equal((CalmPane.Verdict(m, At).Title, CalmPane.Verdict(m, At).Status),
                         (CalmPane.Verdict(m, At, checks).Title, CalmPane.Verdict(m, At, checks).Status));
            Assert.Equal(PaneTree.Count(v).Total.Pass, PaneTree.Count(v, checks).Total.Pass);
        }
        // every section ticked: W alone done; X's question and Y's call still counted under Architect review, Z a fail
        var sections = all.Aggregate(HandChecks.None, (c, s) => c.WithAll(s.Places, true));
        StillCounted(sections, "every section ticked");
        Assert.Equal(new[] { "W" }, HandChecks.DoneRules(work, sections));
        var jobsTicked = PaneJobs.Of(v, sections);
        Assert.Equal(plain.Counts, jobsTicked.Counts);                           // GOD-30: no tick changes a count
        Assert.True(jobsTicked.Counts.Review >= 2);                               // Y's call and X's question at least
        // every result offered a tick ticked too: Z still never done (X and Y, ticked place by place, may be: its call
        // is a place of its own, ticked on its own)
        StillCounted(HandChecksTests.TickAll(v), "every tick offered");
        // (X, its open question about the law ticked on its own place, may be done as Y is: GOD-121, both Architect review's)
        Assert.True(HandChecks.DoneRules(work, HandChecksTests.TickAll(v)).IsSubsetOf(new[] { "W", "X", "Y" }));
    }

    /// <summary>Review round 5's wording: the section tick says it covers only the section's rules to check by hand,
    /// with their count, in its words, its hover, and what a screen reader says (its calls and open questions stay
    /// open), never "this section" as if it ticked the whole.</summary>
    [Fact]
    public void The_section_tick_says_it_covers_only_the_rules_to_check_by_hand_with_their_count()
    {
        var four = new HandSection("hand:0/0", "1010 Doors, Gates and Turnstiles", ["A", "B", "C", "D"], []);
        var one = four with { Rules = ["A"] };
        Assert.Equal("I reviewed the 4 rules here", HandSections.Words(four));
        Assert.Equal("I reviewed the 1 rule here", HandSections.Words(one));
        Assert.Equal("Ticks only the 4 rules here that you review against the code's words. Calls and open questions in this "
                     + "section stay open. Kept in this Revit project; Reviewed never makes a rule pass.", HandSections.Tip(four));
        Assert.StartsWith("Ticks only the 1 rule here", HandSections.Tip(one), StringComparison.Ordinal);
        Assert.Equal("I reviewed the 4 rules in 1010 Doors, Gates and Turnstiles", HandSections.Name(four));
        Assert.Equal("I reviewed the 4 rules in 1010 Doors, Gates and Turnstiles, reviewed by you, still open",
                     HandSections.Spoken(new HandSectionTickEntry("k", four, 2, true, false)));
        Assert.Equal(HandSections.Name(one), HandSections.Spoken(new HandSectionTickEntry("k", one, 2, false, false)));
        foreach (var said in new[] { HandSections.Words(four), HandSections.Tip(four), HandSections.Name(four), HandSections.TickWords })
            Assert.DoesNotContain("checked this section", said, StringComparison.Ordinal);
        // the add-in names the box for a screen reader by that same name, count included, and hovers that same tip
        var list = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsList.cs"), Encoding.UTF8);
        Assert.Contains("AutomationProperties.SetName(tick, HandSections.Name(e.Section))", list, StringComparison.Ordinal);
        Assert.Contains("HandChecks.TickStaleTip : HandSections.Tip(e.Section)", list, StringComparison.Ordinal);
    }

    /// <summary>GOD-30 review round 1: Architect review opens on one sentence saying a Reviewed tick never makes a rule
    /// pass, right under the filter bar, under that filter alone; a keyboard and a screen reader reach it (a stop, an
    /// opener the list takes keys on, kept as the selection), its words what it says.</summary>
    [Fact]
    public void The_explainer_opens_Architect_review_alone_and_a_keyboard_reaches_it()
    {
        foreach (var (name, m) in Buildings().Take(1))
        {
            var review = Opened(m, PaneFilter.Review);
            var at = review.ToList().FindIndex(e => e is ReviewIntroEntry);
            Assert.True(at > 0 && review[at - 1] is FilterBarEntry, name);
            Assert.True(ResultList.Stops(review[at]));
            Assert.Equal(ReviewIntroEntry.Words, ResultViewList.Spoken(review[at]));
            Assert.Contains("Reviewed never makes a rule pass", ReviewIntroEntry.Words, StringComparison.Ordinal);
            foreach (var other in new[] { PaneFilter.All, PaneFilter.Fail, PaneFilter.NeedsInput, PaneFilter.Pass })
                Assert.DoesNotContain(Opened(m, other), e => e is ReviewIntroEntry);
        }
        var list = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsList.cs"), Encoding.UTF8);
        Assert.Contains("ReviewIntroItem => \"list.opener\"", list, StringComparison.Ordinal);
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsView.cs"), Encoding.UTF8);
        Assert.Contains("or HandSectionTickItem or ReviewIntroItem   // the explainer's words reached (GOD-30)", view, StringComparison.Ordinal);
        Assert.Contains("is not (HandSectionTickItem or ReviewIntroItem)", view, StringComparison.Ordinal);
    }
}
