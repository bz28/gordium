using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Group repeated results (GOD-17, Ben approved 2026-12-17: "one row per problem, not per object"): a rule's
/// results with one status, one job and one cause, their own place set aside, are one row in the tree; each result is
/// still listed once, with its own status, under its group. Its rules, each pinned here: a fail is never folded behind
/// anything else; no count, filter or verdict moves; every result is one click away. The eval: the four test buildings'
/// trees list the same results, with the same marks, grouped and not, under every filter.</summary>
public sealed class IssueGroupsTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly WorkerAbout About = new("1.3", "gordium.site/1", new string('f', 64), new Dictionary<string, string>());
    private static readonly string Answers = Path.Combine(Env.Repo, "apps", "revit_addin", "tests", "Gordium.Revit.Reading.Tests", "answers");
    private const string Bc = "2025 Building Code of New York State";

    // ---- the cause: a result's words, its own place set aside -------------------------------------------------------

    private static ResultRow R(string id, string name, string? reason, Verdict v = Verdict.NeedsReview, string? figures = null, string rule = "general.r") =>
        new(id, name, v, "Needs review", Tone.Review, figures, null, reason, null, [], []) { Rule = rule, Part = "means_of_egress_door" };

    [Fact]
    public void A_cause_sets_aside_the_results_own_place_its_ids_and_its_numbers()
    {
        var d1 = R("a", "Level 1 › Door 36\" x 84\" (D01) · Door swing (BCNYS 1010.1.2.1)",
                   "Level 1 › Door 36\" x 84\" (D01): door occupant load not measured: another story's occupants may pass through the door "
                   + "Door 36\" x 84\" (D01) (a stair may stand in 7c40392f-02f3-40e2-b590-04a828ceea02-0005bafa, 7c40392f-02f3-40e2-b590-04a828ceea02-0005bafd), so its story's rooms alone don't give its occupant load");
        var d2 = R("b", "Level 3 › Door 32\" x 84\" (D47) · Door swing (BCNYS 1010.1.2.1)",
                   "Level 3 › Door 32\" x 84\" (D47): door occupant load not measured: another story's occupants may pass through the door "
                   + "Door 32\" x 84\" (D47) (a stair may stand in 7c40392f-02f3-40e2-b590-04a828ceea02-0005bb15), so its story's rooms alone don't give its occupant load");
        var other = R("c", "Level 1 › Door 36\" x 84\" (D02) · Door swing (BCNYS 1010.1.2.1)",
                      "Level 1 › Door 36\" x 84\" (D02): door swings with egress not measured: which way egress travel goes isn't worked out");
        Assert.Equal(IssueGroups.CauseKey(d1), IssueGroups.CauseKey(d2));
        Assert.NotEqual(IssueGroups.CauseKey(d1), IssueGroups.CauseKey(other));
        Assert.Equal("Level 1 › Door 36\" x 84\" (D01)", IssueGroups.PlaceOf(d1));
        // said once for the group: what wasn't measured, never one door's name or ids
        Assert.Equal("door occupant load not measured", IssueGroups.CauseWords(d1));
        var why = IssueGroups.CauseWords(R("d", "Level 1 › Door (D01) · Door swing", "Level 1 › Door (D01): the door Door (D01) swings into a room of 7c40392f-02f3-40e2-b590-04a828ceea02-0005bafa, a person checks."))!;
        Assert.Equal("the door this door swings into a room of …, a person checks.", why);
    }

    [Fact]
    public void A_fail_groups_by_its_figures_with_its_numbers_set_aside_and_says_its_worst()
    {
        var bar1 = new MeasureBar(7.5, 7, "in", LimitSide.AtMost, "");
        var bar2 = new MeasureBar(7.75, 7, "in", LimitSide.AtMost, "");
        var s1 = R("s1", "Stair (run 1 of 2) · Riser height (BCNYS 1011.5.2)", null, Verdict.DoesNotComply, "riser height 7.5 in, needs ≤ 7 in") with { Bar = bar1 };
        var s2 = R("s2", "Stair (run 2 of 2) · Riser height (BCNYS 1011.5.2)", null, Verdict.DoesNotComply, "riser height 7.75 in, needs ≤ 7 in") with { Bar = bar2, Part = "stair" };
        s1 = s1 with { Part = "stair" };
        Assert.Equal(IssueGroups.CauseKey(s1), IssueGroups.CauseKey(s2));
        var g = new IssueGroup("k", RowStatus.Fail, null, [s1, s2]);
        Assert.Same(s2, g.Worst);
        Assert.Equal("worst 7.75 in, needs ≤ 7 in", g.Cause);
        Assert.Equal("2 stair runs", g.CountWords);
        Assert.Equal("✕ Fail · 2 stair runs", IssueGroups.Head(g, stale: false));
        Assert.Equal(("Show 2", "Hide", "Select all 2 in model"), (IssueGroups.ShowWords(g, false), IssueGroups.ShowWords(g, true), IssueGroups.SelectWords(g)));
    }

    /// <summary>The live eval of #518: a group of a rule for each story counts the model's levels, never "stories" (a
    /// two-story restaurant read "16 stories"); a fail with no figures whose reason is the rule's own words says it once.</summary>
    [Fact]
    public void A_story_rules_group_counts_levels_and_a_cause_never_repeats_the_rule()
    {
        Assert.Equal("16 levels", IssueGroups.Count(16, "story"));
        var name = "Sprinkler system required: Group R (BCNYS 903.2.8)";
        static ResultRow Level(string id, string reason) =>
            new(id, $"{id} · Sprinkler system required: Group R (BCNYS 903.2.8)", Verdict.DoesNotComply, "Fails", Tone.Fails, null, null, reason, null, [], []) { Part = "story" };
        var g = new IssueGroup("k", RowStatus.Fail, null, [Level("Level 1", name), Level("Level 2", name)]);
        Assert.Equal(name, g.RuleName);
        Assert.Null(g.Cause);
        Assert.Equal("✕ Fail · 2 levels", IssueGroups.Head(g, false));
        // a cause that says more is kept
        Assert.Equal("riser height 7.5 in", IssueGroups.SaysMore("riser height 7.5 in", name));
    }

    /// <summary>The live eval of #726 (2026-12-26, L1): 14 passing doors, each with its own figures under every reading
    /// (D03 3.3 to 9.1 occupants, D04 3.8 to 9.7), are one group, and its line said the first door's figures for all of
    /// them. The group's line says none; each result keeps its own.</summary>
    [Fact]
    public void A_groups_line_never_says_one_results_figures_under_every_reading()
    {
        const string rule = "Door swings with egress travel at 50 or more, or Group H (BCNYS 1010.1.2.1)";
        static ResultRow Door(string id, string range) =>
            new(id, $"Level 1 › Door ({id}) · {rule}", Verdict.Complies, "Complies", Tone.Complies, null, null,
                $"Level 1 › Door ({id}): {rule}: complies under every reading: {range} occupants", null, [], [])
            { Rule = "general.bc_1010_1_2_1_direction_of_swing", Part = "means_of_egress_door" };
        var d03 = Door("D03", "3.3 to 9.1");
        var d04 = Door("D04", "3.8 to 9.7");
        Assert.Equal(IssueGroups.CauseKey(d03), IssueGroups.CauseKey(d04));     // one group, as before
        var g = new IssueGroup("k", RowStatus.Pass, null, [d03, d04]);
        Assert.Equal($"{rule}: complies under every reading", g.Cause);
        Assert.DoesNotContain("3.3", g.Cause!, StringComparison.Ordinal);
        Assert.Contains("3.3 to 9.1 occupants", d03.Reason!, StringComparison.Ordinal);   // each result keeps its own
        // a note after the figures is kept; other words as they are
        Assert.Equal("complies under every reading (Gordium's reading, to confirm: x)",
                     IssueGroups.WithoutSpan("complies under every reading: occupant load 3.4 to 98.6 (Gordium's reading, to confirm: x)"));
        Assert.Equal("worst 7.75 in, needs ≤ 7 in", IssueGroups.WithoutSpan("worst 7.75 in, needs ≤ 7 in"));
        // a pass the existing-building guard turned to review says its figures after a bare ":": the whole phrase goes,
        // never a line ending "…: under every reading" (the narrow check of 47eb3044e)
        Assert.Equal($"Why. Door: {rule}", IssueGroups.WithoutSpan($"Why. Door: {rule}: under every reading: 4.04 to 9.8 occupants"));
        Assert.Equal($"{rule} (Gordium's reading, to confirm: x)",
                     IssueGroups.WithoutSpan($"{rule}: under every reading: 4.04 to 9.8 occupants (Gordium's reading, to confirm: x)"));
    }

    [Fact]
    public void Every_result_is_in_exactly_one_item_and_a_group_never_mixes_status_job_or_cause()
    {
        var a = R("a", "L1 › D1 · Swing", "L1 › D1: x not measured: y");
        var b = R("b", "L1 › D2 · Swing", "L1 › D2: x not measured: y");
        var c = R("c", "L2 › D3 · Swing", "L2 › D3: x not measured: y");
        var f = R("f", "L2 › D4 · Swing", "L2 › D4: x not measured: y", Verdict.DoesNotComply);
        var q = R("q", "L2 › D5 · Swing", "L2 › D5: x not measured: y");
        var t = R("t", "L2 › D6 · Swing", "L2 › D6: x not measured: y");
        var marks = new Dictionary<string, TreeMark>
        {
            ["a"] = new(RowStatus.NeedsYou, null, 0) { Ask = Job.Fix },
            ["b"] = new(RowStatus.NeedsYou, null, 0) { Ask = Job.Fix },
            ["c"] = new(RowStatus.NeedsYou, null, 0) { Ask = Job.Fix },
            ["f"] = new(RowStatus.Fail, null, 0),
            ["q"] = new(RowStatus.NeedsYou, null, 0) { Ask = Job.Question },
            ["t"] = new(RowStatus.NeedsYou, null, 0) { Ask = Job.Fix, Done = true },
        };
        var items = IssueGroups.Of([a, f, b, q, c, t], r => marks[r.Id], "s");
        // a, b and c one group (at a's place); the fail, the question and the ticked one each its own row
        Assert.Equal(["group:a,b,c", "row:f", "row:q", "row:t"],
                     items.Select(i => i.Group is { } g ? "group:" + string.Join(",", g.Rows.Select(r => r.Id)) : "row:" + i.Row!.Id));
        Assert.Equal(RowStatus.NeedsYou, items[0].Group!.Status);
        Assert.Equal(Job.Fix, items[0].Group!.Ask);
        Assert.StartsWith("s" + IssueGroups.Prefix, items[0].Group!.Key, StringComparison.Ordinal);
        // the same group, the same key on every layout (it stays open while it is the same group)
        Assert.Equal(items[0].Group!.Key, IssueGroups.Of([c, b, a], r => marks[r.Id], "s").Single().Group!.Key);
    }

    // ---- the split: by Revit type for a rule fixed on the type, by level for one fixed where it is placed ------------

    private static ResultRow D(string id, string level, string fixedOn, params string[] elements) =>
        R(id, $"{level} › Door ({id}) · Door rule", $"{level} › Door ({id}): x not measured: y") with { FixedOn = fixedOn, Elements = elements };

    [Fact]
    public void A_type_rule_splits_by_revit_type_and_says_how_far_an_edit_reaches()
    {
        var facts = new Dictionary<string, ElementFacts>
        {
            ["e1"] = new("t36", "Single-Flush: 36\" x 84\"", 40, "Level 1"),
            ["e2"] = new("t36", "Single-Flush: 36\" x 84\"", 40, "Level 2"),
            ["e3"] = new("t32", "Single-Flush: 32\" x 84\"", 6, "Level 1"),
            ["e4"] = new("t32", "Single-Flush: 32\" x 84\"", 6, "Level 3"),
        };
        var rows = new[] { D("a", "Level 1", "type", "e1"), D("b", "Level 2", "type", "e2"), D("c", "Level 1", "type", "e3"), D("d", "Level 3", "type", "e4") };
        var mark = new TreeMark(RowStatus.NeedsYou, null, 0) { Ask = Job.Fix };
        var groups = IssueGroups.Of(rows, _ => mark, "s", facts).Select(i => i.Group!).ToList();
        Assert.Equal([["a", "b"], ["c", "d"]], groups.Select(g => g.Rows.Select(r => r.Id).ToArray()));
        var g36 = groups[0];
        Assert.Equal((SplitBy.Type, "Single-Flush: 36\" x 84\"", 40, "e1"), (g36.Split!.By, g36.Split.Name, g36.Split.TypeCount, g36.Split.Element));
        Assert.Equal("Type: Single-Flush: 36\" x 84\"", IssueGroups.TypeWords(g36));
        Assert.Equal("this type: 40 doors · 2 here", IssueGroups.ReachWords(g36));
        Assert.Contains("every instance of it in the model (40 doors), not only the 2 here", IssueGroups.EditTypeTip(g36), StringComparison.Ordinal);
        Assert.NotEqual(groups[0].Key, groups[1].Key);
        // a type not read (no facts): not split, one group of the four
        Assert.Null(Assert.Single(IssueGroups.Of(rows, _ => mark, "s")).Group!.Split);
        // two types of one name are two splits (told apart by their identity)
        var same = new Dictionary<string, ElementFacts>(facts) { ["e3"] = facts["e3"] with { TypeName = facts["e1"].TypeName }, ["e4"] = facts["e4"] with { TypeName = facts["e1"].TypeName } };
        Assert.Equal(2, IssueGroups.Of(rows, _ => mark, "s", same).Count);
    }

    [Fact]
    public void A_window_or_stair_run_is_found_by_its_own_element_and_edit_type_opens_the_type_named()
    {
        // the checker names a window's part "<uid> (window)", an escape opening's "<uid> (escape opening)" (review round 1)
        Assert.Equal("u1", ElementFacts.UidOf("u1 (window)"));
        Assert.Equal("u1", ElementFacts.UidOf("u1 (escape opening)"));
        Assert.Equal("u1", ElementFacts.UidOf("u1 (sleeping room)"));
        Assert.Equal("u1", ElementFacts.UidOf("u1:run2"));
        Assert.Equal("u1", ElementFacts.UidOf("u1"));
        var facts = new Dictionary<string, ElementFacts>
        {
            ["w1"] = new("tw", "Fixed: 36 x 60", 9, "Level 1"),
            ["w2"] = new("tw", "Fixed: 36 x 60", 9, "Level 2"),
            // a stair run's type is its stair's: Edit type selects the stair (review round 1)
            ["r1"] = new("ts", "Assembled Stair: 7 x 11", 4, "Level 1") { TypeElement = "s1" },
            ["r2"] = new("ts", "Assembled Stair: 7 x 11", 4, "Level 1") { TypeElement = "s1" },
        };
        var mark = new TreeMark(RowStatus.NeedsYou, null, 0) { Ask = Job.Fix };
        var windows = IssueGroups.Of([D("a", "Level 1", "type", "w1 (window)"), D("b", "Level 2", "type", "w2 (window)")], _ => mark, "s", facts);
        var w = Assert.Single(windows).Group!;
        Assert.Equal(("Fixed: 36 x 60", "w1"), (w.Split!.Name, w.Split.Element));
        var runs = IssueGroups.Of([D("c", "Level 1", "type", "r1"), D("d", "Level 1", "type", "r2")], _ => mark, "s", facts);
        var s1 = Assert.Single(runs).Group!;
        Assert.Equal("s1", s1.Split!.Element);
        // Edit type is said, with its key
        var entry = new IssueGroupEntry(s1, false, PanelStatus.Review) { Mark = mark };
        Assert.Contains(". E: Edit type", IssueGroups.Spoken(entry), StringComparison.Ordinal);
        var view = Source("ResultsView.cs");
        Assert.Contains("            case I.Key.E when !ctrl && _list.SelectedItem is IssueGroupItem { Entry.Group.Split.By: SplitBy.Type } typed:   // Edit type", view, StringComparison.Ordinal);
        // each its own summary (review round 1: a method inserted under another's)
        Assert.Contains("Revit's Type Properties for its type.</summary>\n    public void EditType(IssueGroup group)", view, StringComparison.Ordinal);
        Assert.Contains("as one row's Show does.</summary>\n    public void SelectAll(IssueGroup group)", view, StringComparison.Ordinal);
        var check = Source("CheckProject.cs");
        Assert.Contains("one not in the model.</summary>\n    internal static string? Label(Document doc, string uid)", check, StringComparison.Ordinal);
        Assert.Contains("foreach (var uid in uids.Select(ElementFacts.UidOf).Distinct(StringComparer.Ordinal))", check, StringComparison.Ordinal);
        // Edit type never posts Type Properties unless the element is what Revit holds selected (live eval of #518:
        // with the element off the active view it opened the view's own type)
        var pane = Source("ResultsPane.cs");
        var edit = pane[pane.IndexOf("private static void EditType(", StringComparison.Ordinal)..];
        var held = edit.IndexOf("!uidoc.Selection.GetElementIds().Contains(wanted) || !Shows(doc, uidoc.ActiveView, wanted)", StringComparison.Ordinal);
        Assert.Contains("view is { IsTemplate: false } && doc.GetElement(id) is { } e && !e.IsHidden(view)\n        && new FilteredElementCollector(doc, view.Id).WhereElementIsNotElementType().WherePasses(new ElementIdSetFilter([id])).Any()", pane.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Contains("active view not showing it (EditTypeNotInView", pane, StringComparison.Ordinal);
        Assert.True(held > 0 && held < edit.IndexOf("ui.PostCommand(id);", StringComparison.Ordinal), "the selection checked before Type Properties is posted");
        Assert.Contains("x is Autodesk.Revit.DB.Architecture.Stairs st ? Math.Max(1, st.GetStairsRuns().Count) : 1", check, StringComparison.Ordinal);
        // a type holding a stair sketched the old way is left uncounted, so no reach is said (review rounds 2 and 3)
        Assert.Contains(".ToDictionary(g => g.Key, g => g.Any(IsSketchedStair) ? 0 : g.Sum(RunsOf));", check, StringComparison.Ordinal);
        Assert.Contains("x.GetType() == typeof(Element) && x.Category?.BuiltInCategory == BuiltInCategory.OST_Stairs;", check, StringComparison.Ordinal);
        var uncounted = s1 with { Split = s1.Split with { TypeCount = 0 } };
        Assert.Null(IssueGroups.ReachWords(uncounted));
        Assert.EndsWith(", not only these.", IssueGroups.EditTypeTip(uncounted), StringComparison.Ordinal);
    }

    /// <summary>What render 41b holds the twelve-unit building to (review round 2): under All, every line opened, a group
    /// split by level is drawn (its rooms' egress, fixed where they are), by the level its results' names start with.</summary>
    [Fact]
    public void The_twelve_unit_tree_under_all_draws_a_group_split_by_level()
    {
        var m = Load("twelve_unit_apartment_check_answer.json")!;     // missing, Load throws (MadeAnswers)
        var (all, _) = Opened(m, PaneFilter.All, grouped: true, groups: false);
        Assert.Contains(all.OfType<IssueGroupEntry>(), g => g.Group.Split?.By == SplitBy.Level);
    }

    [Fact]
    public void A_placement_rule_splits_by_level_and_an_untagged_rule_never_splits()
    {
        var facts = new Dictionary<string, ElementFacts> { ["e1"] = new(null, null, 0, "Level 1"), ["e2"] = new(null, null, 0, "Level 1") };
        var mark = new TreeMark(RowStatus.NeedsYou, null, 0) { Ask = Job.Fix };
        // its element's level where read, else its place's first part ("Level 2 › …")
        var rows = new[] { D("a", "Level 1", "placement", "e1"), D("b", "Level 1", "placement", "e2"), D("c", "Level 2", "placement"), D("d", "Level 2", "placement") };
        var items = IssueGroups.Of(rows, _ => mark, "s", facts);
        Assert.Equal(["Level 1", "Level 2"], items.Select(i => i.Group!.Split!.Name));
        Assert.All(items, i => Assert.Equal(SplitBy.Level, i.Group!.Split!.By));
        Assert.EndsWith("· 2 doors · Level 2", IssueGroups.Head(items[1].Group!, false), StringComparison.Ordinal);
        Assert.Null(IssueGroups.TypeWords(items[1].Group!));
        // no tag: one group across the levels
        var untagged = rows.Select(r => r with { FixedOn = null }).ToArray();
        Assert.Null(Assert.Single(IssueGroups.Of(untagged, _ => mark, "s", facts)).Group!.Split);
    }

    // ---- the tree: the four test buildings, grouped and not ---------------------------------------------------------

    private static ResultModel? Load(string file)
    {
        var path = Path.Combine(Answers, file);
        if (!File.Exists(MadeAnswers.Need(path)))
            return null;
        var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
        var r = CheckResult.Parse(new WorkerAnswer(doc.RootElement.GetProperty("result").Clone(), About));
        return ResultRows.Build(r, "New Construction", [], null) with { Views = ResultViews.Build(r, CheckSetChoice.All) };
    }

    /// <summary>The buildings' answers the tree draws: the four-unit and twelve-unit apartments (made before the C# tests),
    /// and every answer in the folder GORDIUM_GROUP_EVAL names (the GOD-17 eval: the four permit models' answers, made by
    /// the checker from test_data/permit_models' requests; never committed, a client's).</summary>
    private static IEnumerable<(string Name, ResultModel Model)> Buildings()
    {
        var files = new List<string> { Path.Combine(Answers, "four_unit_apartment_check_answer.json"), Path.Combine(Answers, "twelve_unit_apartment_check_answer.json") };
        if (Environment.GetEnvironmentVariable("GORDIUM_GROUP_EVAL") is { Length: > 0 } more && Directory.Exists(more))
            files.AddRange(Directory.GetFiles(more, "*.json").Order(StringComparer.Ordinal));
        foreach (var file in files)
            if (Load(file) is { } m)
                yield return (Path.GetFileNameWithoutExtension(file), m);
    }

    private static IReadOnlyList<ListEntry> Lay(ResultModel m, IReadOnlySet<string> open, bool grouped) =>
        CalmPane.Layout(m.Views!, ResultList.Place(m), open, null, null, false, grouped: grouped)!;

    /// <summary>The tree under <paramref name="filter"/> with every book, chapter, section and rule line opened, and with
    /// <paramref name="groups"/> every issue group too.</summary>
    private static (IReadOnlyList<ListEntry> Entries, HashSet<string> Open) Opened(ResultModel m, PaneFilter filter, bool grouped, bool groups)
    {
        var open = new HashSet<string>(StringComparer.Ordinal);
        PaneTree.Choose(open, filter);
        for (var i = 0; i < 10; i++)
            foreach (var e in Lay(m, open, grouped))
                if ((e is CodeNodeEntry or RuleLineEntry || groups && e is IssueGroupEntry) && ResultViewList.KeyToggles(e, "Right") is { } k)
                    open.Add(k);
        return (Lay(m, open, grouped), open);
    }

    private static string Said(ListRowEntry e) => $"{e.Row.Row.Id}|{e.Mark!.Status}|{e.Mark.Ask}|{e.Mark.Done}";

    /// <summary>The eval (GOD-17: "prove it: same rows before/after on the four test buildings"): under every filter, the
    /// tree opened everywhere lists exactly the results it listed before grouping, each with its own status, job and tick;
    /// every count (the buttons', each book's, chapter's and section's) is the same; folded, each result is its row or in
    /// exactly one group; no group mixes statuses, so no fail is ever folded behind anything else.</summary>
    [Fact]
    public void The_four_buildings_list_the_same_results_grouped_and_not_under_every_filter()
    {
        var seen = 0;
        foreach (var (name, m) in Buildings())
        {
            if (CalmPane.Layout(m.Views!, ResultList.Place(m), new HashSet<string>(), null, null, false) is null)
            {
                // an answer the tree doesn't draw (no check sets): never a made one, quietly left out (review round 2)
                Assert.False(MadeAnswers.Made.ContainsKey(name + ".json"), $"{name}: the tree draws nothing");
                continue;
            }
            seen++;
            foreach (var filter in PaneTree.Filters)
            {
                var (before, open) = Opened(m, filter, grouped: false, groups: false);
                var (after, _) = Opened(m, filter, grouped: true, groups: true);
                Assert.Equal(before.OfType<ListRowEntry>().Select(Said).Order(StringComparer.Ordinal),
                             after.OfType<ListRowEntry>().Select(Said).Order(StringComparer.Ordinal));
                Assert.Equal(Assert.IsType<FilterBarEntry>(before[0]), Assert.IsType<FilterBarEntry>(after[0]));
                Assert.Equal(before.OfType<CodeNodeEntry>().Select(n => (n.Key, n.Counts, n.Edge)),
                             after.OfType<CodeNodeEntry>().Select(n => (n.Key, n.Counts, n.Edge)));
                // folded: each result its own row or in one group, once
                var folded = Lay(m, open, grouped: true);
                var listed = folded.OfType<ListRowEntry>().Select(e => e.Row.Row.Id)
                                   .Concat(folded.OfType<IssueGroupEntry>().SelectMany(g => g.Group.Rows.Select(r => r.Id))).ToList();
                Assert.Equal(before.OfType<ListRowEntry>().Where(e => !e.Mark!.InGroup).Select(e => e.Row.Row.Id).Order(StringComparer.Ordinal),
                             listed.Order(StringComparer.Ordinal));
                var tally = PaneTree.Count(m.Views!);
                // the eval's numbers: the results listed before, the lines drawn with each group folded
                output.WriteLine($"{name} {filter}: {before.Count(e => e is ListRowEntry)} rows before, "
                                 + $"{folded.Count(e => e is ListRowEntry or IssueGroupEntry)} lines grouped ({folded.Count(e => e is IssueGroupEntry)} groups), "
                                 + $"same {after.Count(e => e is ListRowEntry)} results opened");
                foreach (var g in folded.OfType<IssueGroupEntry>())
                {
                    Assert.True(g.Group.Rows.Count >= 2, $"{name} {filter}: {g.Key}");
                    Assert.All(g.Group.Rows, r => Assert.Equal(g.Group.Status, tally.Marks[r.Id].Status));
                    Assert.Single(g.Group.Rows.Select(r => r.RuleKey).Distinct());
                    Assert.Single(g.Group.Rows.Select(IssueGroups.CauseKey).Distinct());
                    Assert.Equal(g.Group.Status, g.Mark.Status);
                }
            }
        }
        Assert.True(seen >= 1, $"{seen} buildings");
    }

    /// <summary>What grouping does on the twelve-unit building (GOD-17's numbers): the two riser fails one line, red.
    /// Under Fail it is the fails letter's one numbered item (the Fail filter's list since GOD-28: FailLetter.cs), "worst"
    /// of its 2 stair runs, the door its own item; in the tree (All, every line opened) one red group ("✕ Fail · 2 stair
    /// runs"), the door its own red row; under Needs input everything opened, far fewer lines than results.</summary>
    [Fact]
    public void The_twelve_units_repeats_fold_and_its_riser_fails_are_one_red_row()
    {
        var m = Load("twelve_unit_apartment_check_answer.json")!;     // missing, Load throws (MadeAnswers)
        static bool Risers(ResultRow r) => r.RuleKey.EndsWith("riser_height", StringComparison.Ordinal);
        var (letter, _) = Opened(m, PaneFilter.Fail, grouped: true, groups: false);
        var item = Assert.Single(letter.OfType<FailItemEntry>(), i => i.Fail.Rows.Any(Risers));
        Assert.Equal(2, item.Fail.Rows.Count);
        Assert.All(item.Fail.Rows, r => Assert.True(Risers(r)));
        Assert.Equal("2 stair runs", item.Fail.Place);
        Assert.StartsWith("worst ", item.Fail.Figure?.Lead, StringComparison.Ordinal);
        // the door that fails stays its own item; the letter draws no rows and no groups
        Assert.Contains(letter.OfType<FailItemEntry>(), i => i.Fail.Rows.Count == 1 && !i.Fail.Rows.Any(Risers));
        Assert.DoesNotContain(letter, e => e is ListRowEntry or IssueGroupEntry);
        var (_, open) = Opened(m, PaneFilter.All, grouped: true, groups: false);
        var tree = Lay(m, open, grouped: true);
        var risers = Assert.Single(tree.OfType<IssueGroupEntry>(), g => g.Group.Status == RowStatus.Fail && Risers(g.Group.Rows[0]));
        Assert.Equal((RowStatus.Fail, 2), (risers.Group.Status, risers.Group.Rows.Count));
        Assert.StartsWith("✕ Fail · 2 ", IssueGroups.Head(risers.Group, false), StringComparison.Ordinal);
        Assert.StartsWith("worst ", risers.Group.Cause, StringComparison.Ordinal);
        // the door that fails stays its own row, red
        Assert.Contains(tree.OfType<ListRowEntry>(), e => e.Mark!.Status == RowStatus.Fail);
        // under Needs input (GOD-20; was Fixes), opened everywhere but the groups: the lines drawn against the results they hold
        var (before, _) = Opened(m, PaneFilter.NeedsInput, grouped: false, groups: false);
        var (after, _) = Opened(m, PaneFilter.NeedsInput, grouped: true, groups: false);
        var rowsBefore = before.Count(e => e is ListRowEntry);
        var linesAfter = after.Count(e => e is ListRowEntry or IssueGroupEntry);
        Assert.True(linesAfter * 3 < rowsBefore * 2, $"{rowsBefore} rows, {linesAfter} lines grouped");
    }

    /// <summary>Opened, a group lists its results right under it, each a row of its own (its own Show in model), drawn by
    /// its place; folded again, they go; its key opens with Right and folds with Left, as every opener's.</summary>
    [Fact]
    public void A_group_opens_to_its_results_each_its_own_row()
    {
        var m = Load("twelve_unit_apartment_check_answer.json")!;     // missing, Load throws (MadeAnswers)
        // the tree's red group (the two riser fails; under Fail the letter draws no groups: GOD-28)
        var (folded, open) = Opened(m, PaneFilter.All, grouped: true, groups: false);
        var g = folded.OfType<IssueGroupEntry>().First(x => x.Group.Status == RowStatus.Fail);
        Assert.Equal(g.Key, ResultViewList.KeyToggles(g, "Right"));
        Assert.Null(ResultViewList.KeyToggles(g, "Left"));
        Assert.StartsWith(PaneTree.StatusText(g.Mark, false) + ", 2 ", ResultViewList.Spoken(g), StringComparison.Ordinal);
        Assert.Contains(", folded", ResultViewList.Spoken(g), StringComparison.Ordinal);
        open.Add(g.Key);
        var opened = Lay(m, open, grouped: true);
        var og = opened.OfType<IssueGroupEntry>().Single(x => x.Key == g.Key);
        Assert.True(og.Open);
        var at = opened.ToList().IndexOf(og);
        var under = opened.Skip(at + 1).Take(g.Group.Rows.Count).Cast<ListRowEntry>().ToList();
        Assert.Equal(g.Group.Rows.Select(r => r.Id), under.Select(e => e.Row.Row.Id));
        Assert.All(under, e => Assert.True(e.Mark!.InGroup && e.Mark.Depth == g.Mark.Depth + 1));
        Assert.Equal(g.Key, ResultViewList.KeyToggles(og, "Left"));
    }

    // ---- a small answer: the line, its questions, and the rule line of one cause -----------------------------------

    private static JsonObject In(string chapter, string rule, JsonObject item, string? ask = null)
    {
        item["rule"] = rule;
        item["part"] = new JsonObject { ["part"] = "means_of_egress_door", ["id"] = item["id"]!.GetValue<string>(), ["name"] = item["name"]!.GetValue<string>() };
        item["check_set"] = "egress";
        item["in_code"] = new JsonObject { ["document"] = Bc, ["chapter"] = chapter, ["chapter_title"] = "Chapter " + chapter };
        if (ask == "confirm")
            item["asks"] = new JsonArray(new JsonObject
            {
                ["kind"] = "confirm", ["key"] = "confirm:" + item["id"], ["headline"] = "Confirm " + item["id"], ["why"] = "w",
                ["elements"] = new JsonArray(),
            });
        if (ask == "q")
            item["asks"] = new JsonArray(new JsonObject
            {
                ["kind"] = "mark", ["key"] = "field:building.q", ["headline"] = "Does the front door swing out?", ["why"] = "w",
                ["elements"] = new JsonArray(), ["field"] = "building.q",
            });
        return item;
    }

    /// <summary>A door swing asking one question at three doors (one cause), a fourth door with another cause, a fail at two.</summary>
    private static ResultModel Small()
    {
        static JsonObject Door(string id, string level, string reason, string status = "needs_review") =>
            UxAnswers.Item("general.s@-/" + id, status, $"{level} › Door ({id}) · Door swing", $"{level} › Door ({id}): {reason}", objects: [id]);
        return CalmPaneTests.Model(CalmPaneTests.Answer("does_not_comply",
            In("10", "S", Door("d1", "Level 1", "swing not measured: the way isn't known"), "q"),
            In("10", "S", Door("d2", "Level 2", "swing not measured: the way isn't known"), "q"),
            In("10", "S", Door("d3", "Level 2", "swing not measured: the way isn't known"), "q"),
            In("10", "S", Door("d4", "Level 2", "it swings into a stair"), "q"),
            In("10", "W", Door("w1", "Level 1", "width 30 in, needs ≥ 32 in", "does_not_comply")),
            In("10", "W", Door("w2", "Level 2", "width 29 in, needs ≥ 32 in", "does_not_comply"))), CheckSetChoice.All);
    }

    [Fact]
    public void A_group_says_its_job_and_count_and_select_all_names_every_element()
    {
        var m = Small();
        var (folded, _) = Opened(m, PaneFilter.NeedsInput, grouped: true, groups: false);
        var groups = folded.OfType<IssueGroupEntry>().ToList();
        // the three doors of one cause, one line; the fourth, another cause, its own row; the two fails, one red line
        var swing = Assert.Single(groups, g => g.Group.Status == RowStatus.NeedsYou);
        Assert.Equal(["general.s@-/d1", "general.s@-/d2", "general.s@-/d3"], swing.Group.Rows.Select(r => r.Id));
        // every element its results name, each once, in order (Select all selects them together)
        Assert.Equal(swing.Group.Rows.SelectMany(r => r.Elements).Distinct(), swing.Group.Elements);
        Assert.Subset(swing.Group.Elements.ToHashSet(), new HashSet<string> { "d1", "d2", "d3" });
        Assert.Equal("3 doors", swing.Group.CountWords);
        Assert.Contains(folded.OfType<ListRowEntry>(), e => e.Row.Row.Id == "general.s@-/d4");
        var fail = Assert.Single(groups, g => g.Group.Status == RowStatus.Fail);
        Assert.Equal("worst 29 in, needs ≥ 32 in", fail.Group.Cause);
        // the line says the job its results ask, as each of their rows does
        Assert.Equal(Job.Question, swing.Group.Ask);
        Assert.StartsWith("? Question · 3 doors", IssueGroups.Head(swing.Group, false), StringComparison.Ordinal);
    }

    [Fact]
    public void A_rule_line_of_one_cause_opens_to_its_places_as_before()
    {
        var m = Small();
        // unfiltered, a rule of several places and no fail is one line; one cause, so opened it lists its places, never a
        // second fold; of two causes, opened it lists the group and the other place
        var (all, _) = Opened(m, PaneFilter.All, grouped: true, groups: false);
        var line = Assert.Single(all.OfType<RuleLineEntry>());
        Assert.Equal("S", line.Rule);
        var depth = line.Mark!.Depth;
        var under = all.SkipWhile(e => !ReferenceEquals(e, line)).Skip(1)
                       .TakeWhile(e => e is QuestionEntry or AnswerFootEntry || e is ListRowEntry { Mark.Depth: var d } && d > depth
                                       || e is IssueGroupEntry { Mark.Depth: var gd } && gd > depth).ToList();
        Assert.Equal(["general.s@-/d1", "general.s@-/d2", "general.s@-/d3"], Assert.Single(under.OfType<IssueGroupEntry>()).Group.Rows.Select(r => r.Id));
        Assert.Equal("general.s@-/d4", Assert.Single(under.OfType<ListRowEntry>()).Row.Row.Id);
    }

    // ---- review round 1: the keyboard, the way to a result, a ticked place, Select all -----------------------------

    private static string Source(string file) =>
        File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", file), Encoding.UTF8).ReplaceLineEndings("\n");

    [Fact]
    public void The_keyboard_stops_on_every_group_line_and_space_selects_all()
    {
        var m = Load("twelve_unit_apartment_check_answer.json")!;     // missing, Load throws (MadeAnswers)
        var (folded, _) = Opened(m, PaneFilter.NeedsInput, grouped: true, groups: false);
        var groups = folded.Select((e, i) => (e, i)).Where(x => x.e is IssueGroupEntry).Select(x => x.i).ToList();
        Assert.NotEmpty(groups);
        Assert.All(groups, i => Assert.True(ResultList.Stops(folded[i])));
        var visited = new HashSet<int>();
        for (var at = ResultList.Next(folded, -1, 1); at >= 0 && visited.Add(at); at = ResultList.Next(folded, at, 1)) { }
        Assert.Subset(visited, groups.ToHashSet());
        // Space selects all (the line's Select all), never folds it; Enter, Right and Left open and fold
        var g = (IssueGroupEntry)folded[groups[0]];
        Assert.Null(ResultViewList.KeyToggles(g, "Space"));
        Assert.Equal(g.Key, ResultViewList.KeyToggles(g, "Enter"));
        Assert.Contains(". Space: Select all ", ResultViewList.Spoken(g), StringComparison.Ordinal);
        var view = Source("ResultsView.cs");
        Assert.Contains("            case I.Key.Space when !ctrl && _list.SelectedItem is IssueGroupItem group:   // Select all N in model (GOD-17)\n" +
                        "                SelectAll(group.Entry.Group);", view, StringComparison.Ordinal);
        // ShowRow keeps its own summary (SelectAll's sits above SelectAll)
        Assert.Contains("    /// <summary>Show (or Space): the row selected and its elements zoomed to.</summary>\n    public void ShowRow(RowItem row)", view, StringComparison.Ordinal);
    }

    [Fact]
    public void A_folded_fail_opened_from_elsewhere_opens_its_group_before_any_filter_is_let_go()
    {
        var view = Source("ResultsView.cs");
        var open = view[view.IndexOf("    internal void OpenResult(", StringComparison.Ordinal)..];
        var fail = open.IndexOf("_openView.UnionWith(failWay);", StringComparison.Ordinal);
        var group = open.IndexOf("if (OpenByYouHolding(id, _entries) is { } failGroup)", StringComparison.Ordinal);
        var letGo = open.IndexOf("PaneTree.Choose(_openView, PaneFilter.All);", StringComparison.Ordinal);
        Assert.True(fail > 0 && group > fail && letGo > group, $"{fail} {group} {letGo}");
        Assert.Contains("?? entries.OfType<IssueGroupEntry>().FirstOrDefault(g => !g.Open && g.Group.Holds.Contains(id))?.Key", view, StringComparison.Ordinal);
    }

    [Fact]
    public void Answer_n_questions_puts_the_keyboard_on_the_group_holding_a_folded_result()
    {
        var m = Small();
        var (folded, _) = Opened(m, PaneFilter.NeedsInput, grouped: true, groups: false);
        var g = folded.OfType<IssueGroupEntry>().Single(x => x.Group.Status == RowStatus.NeedsYou);
        Assert.Equal(folded.ToList().IndexOf(g), CalmPane.AnswerFocus(folded, "general.s@-/d2"));
    }

    [Fact]
    public void A_rule_line_with_a_place_ticked_done_still_opens_to_its_places_never_a_second_fold()
    {
        static JsonObject Lock(string id) =>
            In("10", "L", UxAnswers.Item("general.l@-/" + id, "needs_review", $"Level 1 › Door ({id}) · Locks", $"Level 1 › Door ({id}): check by hand", objects: [id]), "confirm");
        var m = CalmPaneTests.Model(CalmPaneTests.Answer("needs_review", Lock("a"), Lock("b"), Lock("c")), CheckSetChoice.All);
        var c = m.Views!.Code.SelectMany(Under).First(r => r.Id == "general.l@-/c");
        var checks = HandChecks.None.With(c, true);
        var open = new HashSet<string>(StringComparer.Ordinal);
        PaneTree.Choose(open, PaneFilter.All);
        for (var i = 0; i < 8; i++)
            foreach (var e in CalmPane.Layout(m.Views!, ResultList.Place(m), open, null, null, false, null, null, checks)!)
                if (e is CodeNodeEntry or RuleLineEntry && ResultViewList.KeyToggles(e, "Right") is { } k)
                    open.Add(k);
        var tree = CalmPane.Layout(m.Views!, ResultList.Place(m), open, null, null, false, null, null, checks)!;
        Assert.Single(tree.OfType<RuleLineEntry>());
        Assert.Empty(tree.OfType<IssueGroupEntry>());
        Assert.Equal(3, tree.OfType<ListRowEntry>().Count(e => e.Row.Row.RuleKey == "L"));
    }

    private static IEnumerable<ResultRow> Under(CodeNode n) => n.Rows.Concat(n.Children.SelectMany(Under));
}
