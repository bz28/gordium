using System.Text;
using System.Text.Json;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The real blocker and whose fix it is (GOD-18, Ben approved 2026-12-17): what many results wait on is said once
/// at the tree's top with its reach, labelled "Your fix" or "Gordium can't measure this yet" from the checker's reviewed
/// table, and opens the filter that lists it; a Gordium limit is never said as a fix; no count, job or verdict moves.</summary>
public sealed class BlockersTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly WorkerAbout About = new("1.3", "gordium.site/1", new string('f', 64), new Dictionary<string, string>());
    private static readonly string Answers = Path.Combine(Env.Repo, "apps", "revit_addin", "tests", "Gordium.Revit.Reading.Tests", "answers");

    private static ResultModel? Load(string file)
    {
        var path = Path.Combine(Answers, file);
        if (!File.Exists(MadeAnswers.Need(path)))
            return null;
        var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
        var r = CheckResult.Parse(new WorkerAnswer(doc.RootElement.GetProperty("result").Clone(), About));
        return ResultRows.Build(r, "New Construction", [], null) with { Views = ResultViews.Build(r, CheckSetChoice.All) };
    }

    private static IReadOnlyList<ListEntry> Lay(ResultModel m, IReadOnlySet<string> open) =>
        CalmPane.Layout(m.Views!, ResultList.Place(m), open, null, null, false)!;

    [Theory]
    [InlineData("you", BlockerOwner.You)]
    [InlineData("gordium", BlockerOwner.Gordium)]
    [InlineData("model", null)]
    [InlineData(null, null)]
    public void The_checkers_owner_word_is_read_and_nothing_else_is_guessed(string? word, BlockerOwner? owner) =>
        Assert.Equal(owner, Blockers.OwnerOf(word));

    /// <summary>The twelve-unit building: its biggest blockers are said once at the top under All, each with its owner,
    /// reach and the filter it opens; its biggest limit of Gordium's own, the exit count ("stair_room_exit_unknown":
    /// STAIR 2 isn't traced to an exit), is Gordium's, never "Your fix"; no blocker of Gordium's says "Fix the model";
    /// every count is the same with the blockers drawn. (Until GOD-19, 2026-12-17, the brief's 57 doors waited on
    /// "door_load_other_levels"; each door's load is now worked out, from another story's too, as two readings, so no
    /// door waits on it here: the exit count stands in as the limit.)</summary>
    [Fact]
    public void The_twelve_units_biggest_limit_is_one_line_and_gordiums_limit_never_a_fix()
    {
        var m = Load("twelve_unit_apartment_check_answer.json")!;     // missing, Load throws (MadeAnswers)
        var v = m.Views!;
        var all = Blockers.Of(v);
        Assert.NotEmpty(all);
        foreach (var b in all)                                   // the eval's numbers, in the PR
            output.WriteLine($"{b.Owner}\t{b.Job}\t{b.Waiting.Count}\t{b.Settles}\t{b.ElementWords}\t{b.Card.Headline}");
        Assert.All(all, b => Assert.True(b.Waiting.Count >= Blockers.MinReach));
        Assert.Equal(all.Select(b => b.Waiting.Count).OrderByDescending(n => n), all.Select(b => b.Waiting.Count));
        // the exit count: the checker's reviewed table says it is Gordium's (stair_room_exit_unknown)
        var limit = Assert.Single(all, b => b.Card.Why?.StartsWith("exit count: ", StringComparison.Ordinal) == true
                                            && b.Card.Why.Contains("aren't traced", StringComparison.Ordinal));
        Assert.Equal(BlockerOwner.Gordium, limit.Owner);
        Assert.True(limit.Waiting.Count >= 25, $"{limit.Waiting.Count}");
        Assert.DoesNotContain("Fix the model", limit.Card.Headline, StringComparison.Ordinal);
        Assert.StartsWith("Gordium can't measure this yet", limit.Card.Headline, StringComparison.Ordinal);
        // and no limit of Gordium's is ever said as the architect's fix
        Assert.All(all.Where(b => b.Owner == BlockerOwner.Gordium),
                   b => Assert.DoesNotContain("Fix the model", b.Card.Headline, StringComparison.Ordinal));
        Assert.Contains(all, b => b.Owner == BlockerOwner.You);
        // drawn once, at the top, under All only: a head and the biggest few, each opening its filter
        var open = new HashSet<string>(StringComparer.Ordinal);
        PaneTree.Choose(open, PaneFilter.All);
        var tree = Lay(m, open);
        var head = Assert.Single(tree.OfType<BlockersHeadEntry>());
        var lines = tree.OfType<BlockerEntry>().ToList();
        Assert.Equal(Math.Min(Blockers.Shown, all.Count), lines.Count);
        Assert.Equal(tree.ToList().IndexOf(head) + 1, tree.ToList().IndexOf(lines[0]));
        Assert.IsType<FilterBarEntry>(tree[0]);
        Assert.Equal(PaneTree.FilterKey(Blockers.FilterOf(lines[0].Blocker.Job)), ResultViewList.KeyToggles(lines[0], "Enter"));
        Assert.Null(ResultViewList.KeyToggles(lines[0], "Right"));
        Assert.True(ResultList.Stops(lines[0]));                 // the keyboard reaches it
        Assert.False(ResultList.Stops(head));
        foreach (var f in PaneTree.Filters.Where(f => f != PaneFilter.All))
        {
            var o = new HashSet<string>(StringComparer.Ordinal);
            PaneTree.Choose(o, f);
            Assert.Empty(Lay(m, o).OfType<BlockerEntry>());
        }
        // the counts and the jobs, the same as the checker's own (nothing here counts a blocker)
        Assert.Equal(PaneJobs.Of(v).Counts, Assert.IsType<FilterBarEntry>(tree[0]).Jobs);
        // a row waiting on it alone says "Gordium can't measure this yet", never "Your fix"
        var jobs = PaneJobs.Of(v);
        Assert.All(limit.Waiting.Where(r => PaneTree.AskOf(jobs, r.Id) == Job.Fix), r => Assert.Contains(r.Id, jobs.GordiumFix));
        Assert.Equal(Blockers.GordiumLimit, PaneTree.RowWord(new TreeMark(RowStatus.NeedsYou, null, 0) { Ask = Job.Fix, Limit = true }));
        Assert.Equal(Blockers.YourFix, PaneTree.RowWord(new TreeMark(RowStatus.NeedsYou, null, 0) { Ask = Job.Fix }));
        var gordium = lines.First(l => l.Blocker.Owner == BlockerOwner.Gordium);
        var spoken = Blockers.Spoken(gordium);
        // said once: the label, then the headline without it (review round 2)
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(spoken, "Gordium can't measure this yet"));
        Assert.Equal("Exit count: review it", Blockers.LineWords(new BlockerEntry(limit, false).Blocker));
    }

    /// <summary>The live eval of #518: a row of a Gordium limit carries no "Fix model" tag; a measure-by-hand blocker's
    /// line never says the limit twice.</summary>
    [Fact]
    public void A_gordium_limit_carries_no_fix_tag_and_its_measure_line_says_the_limit_once()
    {
        var limit = new TreeMark(RowStatus.NeedsYou, NeedsTag.FixModel, 0) { Ask = Job.Fix, Limit = true };
        Assert.Null(PaneTree.ShownTag(limit));
        Assert.DoesNotContain("Fix model", PaneTree.RowName(limit, false, "D01"), StringComparison.Ordinal);
        Assert.Equal(NeedsTag.FixModel, PaneTree.ShownTag(limit with { Limit = false }));
        Assert.Contains("(Fix model)", PaneTree.RowName(limit with { Limit = false }, false, "D01"), StringComparison.Ordinal);
        var rows = Enumerable.Range(0, 6).Select(i => new ResultRow($"r{i}", "n", Verdict.NeedsReview, "", Tone.Review, null, null, null, null, [], [])).ToList();
        var card = new FixCard("k", FixKind.Measure, "Measure the serves sleeping loft by hand: Gordium doesn't measure it yet", null, null, [], rows);
        var b = new Blocker("k", Job.Fix, card, BlockerOwner.Gordium, rows, 0, []);
        Assert.Equal("Serves sleeping loft: measure it by hand", Blockers.LineWords(b));
        var said = Blockers.Spoken(new BlockerEntry(b, false));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(said, "can't measure"));
        Assert.DoesNotContain("doesn't measure", said, StringComparison.Ordinal);
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsList.cs"), Encoding.UTF8);
        Assert.Contains("if (PaneTree.ShownTag(mark) is { } tag)", view, StringComparison.Ordinal);
        var tree = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Reading", "PaneTree.cs"), Encoding.UTF8).ReplaceLineEndings("\n");
        Assert.Contains("its tag, its rule.</summary>\n    public static string RowName(", tree, StringComparison.Ordinal);
    }

    [Fact]
    public void A_reach_says_how_many_wait_and_how_many_it_alone_holds_back()
    {
        var rows = Enumerable.Range(0, 6).Select(i => new ResultRow($"r{i}", "n", Verdict.NeedsReview, "", Tone.Review, null, null, null, null, [], [])).ToList();
        var card = new FixCard("k", FixKind.FixModel, "h", null, null, [], rows);
        Assert.Equal("6 results wait on this · settles all 6", Blockers.ReachWords(new Blocker("k", Job.Fix, card, null, rows, 6, [])));
        Assert.Equal("6 results wait on this · settles 2", Blockers.ReachWords(new Blocker("k", Job.Fix, card, null, rows, 2, [])));
        Assert.Equal("6 results wait on this", Blockers.ReachWords(new Blocker("k", Job.Fix, card, null, rows, 0, [])));
        // GOD-20: a question, a checklist line or a fix opens Needs input; an open question about the law Architect review
        Assert.Equal("Open in Needs input", Blockers.OpenWords(new Blocker("k", Job.Question, card, null, rows, 0, [])));
        Assert.Equal("Open in Needs input", Blockers.OpenWords(new Blocker("k", Job.Fix, card, null, rows, 0, [])));
        Assert.Equal("Open in Architect review", Blockers.OpenWords(new Blocker("k", Job.Review, card, null, rows, 0, [])));
    }
}
