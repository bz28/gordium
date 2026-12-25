using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>A result's detail (Details, PR 4 of docs/revit/ui_design_pass.md section 4): snapshots of every row's
/// detail on the box house's real answer and the Children's Odyssey's; every figure shown is one the worker sent;
/// what to do never makes a pass (a stale detail is never green and says so first; Check again is the last step of
/// anything not complying); the law's links are the worker's; elements by the names architects use.</summary>
public sealed class DetailTests(RealWorker worker) : IClassFixture<RealWorker>
{
    private static readonly WorkerAbout About = new("1.2", "gordium.site/1", new string('f', 64),
                                                    new Dictionary<string, string> { ["maine/maine_state"] = new('a', 64) });

    private static readonly string Here = Path.Combine(Env.Repo, "apps", "revit_addin", "tests", "Gordium.Revit.Reading.Tests");

    /// <summary>The Children's Odyssey's answer (answers/children_odyssey_check_answer.json, made by
    /// tools/evals/make_odyssey_answer.py from the add-in's read of the marked model).</summary>
    private static CheckResult Odyssey()
    {
        var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Here, "answers", "children_odyssey_check_answer.json"), Encoding.UTF8));
        return CheckResult.Parse(new WorkerAnswer(doc.RootElement.GetProperty("result"), About));
    }

    /// <summary>The box house's real answer (the basement house inside), as ResultRowsTests checks it.</summary>
    private async Task<CheckResult> BoxHouse()
    {
        var h = FakeHouse.Draw("5_basement_window_well");
        var scene = SceneDrawing.Named("01_box_house");
        var outside = scene.Model(scene.Steps[0]) with { Phases = h.Model().Phases };
        var edge = outside.LotLines[0].Curves.Single(c => Math.Abs(c.Start.Y) < 1e-9 && Math.Abs(c.End.Y) < 1e-9);
        h.ProjectMarks[Marks.Zone.Guid] = new(true, Text: "R-1b");
        h.ProjectMarks[Marks.Use.Guid] = new(true, Text: "one_family_detached");
        h.ProjectMarks[Marks.LotSurveyed.Guid] = new(true, 1);
        h.ProjectMarks[Marks.StreetEdge.Guid] = new(true, Text: StreetEdges.Format([(edge.Start, edge.End)]));
        // a house of a basement and one story: no ground is marked, so its stories above grade plane are stated for
        // the Residential Code to govern (code_scope.py; else both of New York's books run)
        h.ProjectMarks[Marks.StoriesAboveGradePlane.Guid] = new(true, 2);
        // a new house, as Setup asks every project (Gordium: Project work): where the work isn't stated, the house
        // guard (PR #358) holds the passes Appendix BO can make stricter at needs review and asks the question
        h.ProjectMarks[Marks.ProjectWork.Guid] = new(true, Text: "New building");
        var client = await worker.RunningAsync();
        var prepared = await ProjectCheck.PrepareAsync(outside, h.Model(), new WorkerLeftOut(client));
        return await ProjectCheck.SendAsync(client, prepared.Request!);
    }

    /// <summary>Every element a name, by first appearance ("Element 1"...), the last one left out (not in the model now).</summary>
    private static Dictionary<string, string> Labels(IReadOnlyList<ListRow> placed)
    {
        var uids = placed.SelectMany(p => p.Row.Elements).Distinct(StringComparer.Ordinal).ToList();
        return uids.Take(Math.Max(0, uids.Count - 1)).Select((u, i) => (u, i)).ToDictionary(x => x.u, x => $"Element {x.i + 1}");
    }

    /// <summary>Every row's detail, in the list's order (its position among all rows).</summary>
    private static List<(ListRow Row, ResultDetail Detail, JsonElement Raw)> All(CheckResult result, bool stale = false)
    {
        var model = ResultRows.Build(result, "New Construction", [], null);
        if (stale)
            model = ResultRows.Stale(model, new DateTime(2026, 11, 22, 14, 32, 0));
        var placed = ResultList.Place(model);
        var labels = Labels(placed);
        var entries = ResultList.Layout(placed, ListFilter.All, null, labels, stale, new HashSet<ListSection>(Enum.GetValues<ListSection>()));
        var (rows, _) = Details.Among(entries, "");
        var raw = result.Items.ToDictionary(i => i.Id, i => i.Raw, StringComparer.Ordinal);
        return rows.Select((r, i) => (r, Details.Of(r, i, rows.Count, labels, stale ? new DateTime(2026, 11, 22, 14, 32, 0) : null),
                                      raw[r.Row.Id])).ToList();
    }

    /// <summary>The snapshot of <paramref name="name"/>: every row's detail as text; GORDIUM_UPDATE_SNAPSHOTS=1 writes it.</summary>
    private static void Snapshot(string name, IEnumerable<ResultDetail> details)
    {
        var text = string.Join("\n\n", details.Select(d => d.Text())) + "\n";
        var file = Path.Combine(Here, "snapshots", name);
        if (Environment.GetEnvironmentVariable("GORDIUM_UPDATE_SNAPSHOTS") == "1")
            File.WriteAllText(file, text, new UTF8Encoding(false));
        Assert.True(File.Exists(file), $"no snapshot {file}: run with GORDIUM_UPDATE_SNAPSHOTS=1 and read it");
        Assert.Equal(File.ReadAllText(file, Encoding.UTF8).ReplaceLineEndings("\n"), text);
    }

    /// <summary>GOD-230: a corridor's further dead ends ("&lt;corridor&gt; (dead end 2)") are its corridor, so with every
    /// element the check named in the model each of those rows lists the corridor to Show (the snapshots leave their
    /// last element out to show "not in this model now", which is the corridor there: this pins the dead ends apart).</summary>
    [Fact]
    public void A_corridors_further_dead_ends_show_the_corridor()
    {
        var result = Odyssey();
        var model = ResultRows.Build(result, "New Construction", [], null);
        var placed = ResultList.Place(model);
        var labels = placed.SelectMany(p => p.Row.Elements).Distinct(StringComparer.Ordinal).ToDictionary(u => u, u => $"E {u}");
        var entries = ResultList.Layout(placed, ListFilter.All, null, labels, false, new HashSet<ListSection>(Enum.GetValues<ListSection>()));
        var (rows, _) = Details.Among(entries, "");
        var raw = result.Items.ToDictionary(i => i.Id, i => i.Raw, StringComparer.Ordinal);
        var deadEnds = rows.Select((r, i) => (r, i))
            .Where(x => raw[x.r.Row.Id].TryGetProperty("part", out var p) && p.ValueKind == JsonValueKind.Object
                        && p.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String
                        && id.GetString()!.Contains(" (dead end ", StringComparison.Ordinal))
            .ToList();
        Assert.NotEmpty(deadEnds);
        foreach (var (r, i) in deadEnds)
        {
            var corridor = raw[r.Row.Id].GetProperty("part").GetProperty("id").GetString()!.Split(" (dead end ")[0];
            Assert.Equal([corridor], r.Row.Elements);
            var d = Details.Of(r, i, rows.Count, labels, null);
            Assert.True(Assert.Single(d.Elements).InModel);            // its Elements list's Show
            if (r.Section != ListSection.Complies)                     // a settled row lists no steps
                Assert.Contains(d.Steps, s => s.Action == DetailAction.ShowElements);
        }
    }

    [Fact]
    public void Every_row_of_the_odyssey_answer_has_its_detail_as_snapshotted() =>
        Snapshot("children_odyssey_details.txt", All(Odyssey()).Select(x => x.Detail));

    [Fact]
    public async Task Every_row_of_the_box_house_has_its_detail_as_snapshotted() =>
        Snapshot("box_house_details.txt", All(await BoxHouse()).Select(x => x.Detail));

    private static readonly Regex Number = new(@"[0-9]+(?:[.,][0-9]+)*", RegexOptions.CultureInvariant);

    /// <summary>Every number a detail says (its reason, steps, figures, how far, the law's words and links, element
    /// names) is in the worker's item for the row, or in an element's name; a step's count of elements is the count of
    /// its elements in the model; the position is the row's place in the list. No figure is made in the add-in.</summary>
    private static void EveryFigureIsTheWorkers(List<(ListRow Row, ResultDetail Detail, JsonElement Raw)> all)
    {
        Assert.NotEmpty(all);
        for (var n = 0; n < all.Count; n++)
        {
            var (row, d, raw) = all[n];
            Assert.Equal($"{n + 1} of {all.Count}", d.Position);
            var sent = string.Join('\n', [raw.GetRawText(), Unescaped(raw), .. d.Elements.Select(e => e.Name)]);
            var said = new List<string?> { d.Why, d.HowFar, d.Name, d.Section };
            said.AddRange(d.Figures.SelectMany(f => new[] { f.What, f.Measured, f.Limit }));
            said.AddRange(d.Quotes.SelectMany(q => new[] { q.Text, q.Where }));
            said.AddRange(d.Links.SelectMany(l => new[] { l.Citation, l.Url }));
            foreach (var step in d.Steps)
            {
                var count = d.Elements.Count(e => e.InModel).ToString(System.Globalization.CultureInfo.InvariantCulture);
                said.Add(step.Action == DetailAction.ShowElements ? step.Words.Replace($"its {count} elements", "its elements", StringComparison.Ordinal) : step.Words);
            }
            foreach (var words in said.Where(w => w is not null))
                foreach (Match m in Number.Matches(words!))
                    Assert.True(sent.Contains(m.Value, StringComparison.Ordinal),
                                $"row {row.Row.Id}: \"{m.Value}\" in \"{words}\" is not the worker's");
        }
    }

    private static string Unescaped(JsonElement raw) => JsonSerializer.Serialize(raw, new JsonSerializerOptions
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });

    [Fact]
    public void Every_figure_of_the_odyssey_details_is_one_the_worker_sent() => EveryFigureIsTheWorkers(All(Odyssey()));

    [Fact]
    public async Task Every_figure_of_the_box_house_details_is_one_the_worker_sent() => EveryFigureIsTheWorkers(All(await BoxHouse()));

    /// <summary>The check the figure test makes catches a figure the add-in made (a test of the test).</summary>
    [Fact]
    public void A_figure_made_in_the_add_in_is_caught()
    {
        var all = All(Odyssey());
        var at = all.FindIndex(x => x.Detail.Why is not null);
        all[at] = all[at] with { Detail = all[at].Detail with { HowFar = "9876.5 ft over" } };
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => EveryFigureIsTheWorkers(all));
    }

    // ---- what to do, and never a false pass ------------------------------------------------------------------

    private static ResultRow Row(Verdict v, string? hint = null, string[]? elements = null, LawLink[]? links = null,
                                 string? reason = "the reason") =>
        new("r", "Front yard", v, v switch
        {
            Verdict.DoesNotComply => "DOES NOT COMPLY",
            Verdict.Complies => "complies",
            Verdict.NotChecked => "not checked",
            _ => "needs review",
        }, ResultRows.ToneOf(v, Verdicts.Word(v)), null, null, reason, "§325-8", [], elements ?? [])
        { Hint = hint, Links = links ?? [] };

    private static ListRow Placed(ResultRow r, bool byHand = false) =>
        new(r, ResultList.SectionOf(r.Verdict, byHand), StatusLook.Of(r.Tone, false), "s", "k", 1, false);

    [Fact]
    public void A_failure_says_the_workers_advice_first_and_ends_with_check_again()
    {
        var d = Details.Of(Placed(Row(Verdict.DoesNotComply, hint: "To comply: reduce the footprint by at least 213 sf.",
                                      elements: ["a"], links: [new("§325-8A, p.25", "https://x/y.pdf#page=25")])), 0, 1,
                           new Dictionary<string, string> { ["a"] = "Building: Box" }, null);
        Assert.Equal("To comply: reduce the footprint by at least 213 sf.", d.Steps[0].Words);
        Assert.Equal([DetailAction.None, DetailAction.None, DetailAction.ShowElements, DetailAction.OpenLaw, DetailAction.CheckAgain],
                     d.Steps.Select(s => s.Action));
        Assert.Equal("Show Building: Box in the model.", d.Steps[2].Words);
        Assert.DoesNotContain(d.Steps, s => s.Words.Contains("compl", StringComparison.OrdinalIgnoreCase) && s != d.Steps[0]);
    }

    [Fact]
    public void A_row_that_complies_has_nothing_to_do_until_the_model_changes_and_then_is_never_green()
    {
        var row = Placed(Row(Verdict.Complies, reason: null));
        Assert.Empty(Details.Of(row, 0, 1, null, null).Steps);
        var stale = Details.Of(row with { Status = StatusLook.Of(Tone.Complies, true) }, 0, 1, null, new DateTime(2026, 11, 22, 14, 32, 0));
        Assert.Equal(PanelStatus.Stale, stale.Status);
        Assert.StartsWith("The model changed after this check (14:32)", stale.Stale);
        Assert.Equal([DetailAction.CheckAgain], stale.Steps.Select(s => s.Action));
    }

    [Fact]
    public void A_stale_odyssey_has_no_green_detail_and_every_detail_says_why_first()
    {
        foreach (var (_, d, _) in All(Odyssey(), stale: true))
        {
            Assert.Equal(PanelStatus.Stale, d.Status);
            Assert.NotNull(d.Stale);
            Assert.Contains("STALE:", d.Text().Split('\n')[1], StringComparison.Ordinal);
            Assert.Equal(DetailAction.CheckAgain, d.Steps[^1].Action);
            Assert.StartsWith(CheckWords.RunAgainStart, d.Steps[^1].Words, StringComparison.Ordinal);     // never the header's word (round 5)
        }
    }

    /// <summary>Review round 5 of GOD-12 PR 5: the header button has two names (Check, Check again: never "Update" since the
    /// redesign) and an edit
    /// in the model changes it under any words that name it, so no words but its own label name it. Every step that sends
    /// the architect to it says CheckWords.RunAgain, true whatever the button shows: a fix card's notes, Properties' note,
    /// Show's refusals, a refused check (a first check's too, under "Check"), the checker stopping, a check the model
    /// changed under. None of them takes the pane's state.</summary>
    [Fact]
    public void Words_that_send_the_architect_to_the_header_button_never_name_it()
    {
        const string top = "run the check again (the button at the top of the pane)";
        Assert.Equal(top, CheckWords.RunAgain + CheckWords.AtTop);
        // the button's own labels, as they were
        var state = new CheckAgainState();
        Assert.Equal("Check", state.Button(everShownResults: false));
        Assert.Equal("Check again", state.Button(everShownResults: true));
        // a fix card's notes (the "pi" note, Show's) and Properties' note: the same words fresh or stale (none takes a state)
        Assert.Equal($"In Manage › Project Information, set the facts, then {top}.", Fixes.Note(new Fix("pi", "Set the facts", CardAction.Show, [], 0, 0)));
        Assert.Equal($"Fix the model where Show takes you, then {top}.", Fixes.Note(new Fix("show", "Fix the stairs", CardAction.Show, [], 0, 0)));
        var addin = Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin");
        string Src(string file) => File.ReadAllText(Path.Combine(addin, file));
        Assert.Contains("Fixes.Note(fix)", Src("DetailView.cs"), StringComparison.Ordinal);
        Assert.Contains("Fixes.Note(group)", Src("ResultsView.cs"), StringComparison.Ordinal);
        Assert.Contains("Fixes.Note(g)", Src("CauseCardsView.cs"), StringComparison.Ordinal);
        // Show's refusals: elements no longer in the model (a deletion makes the results stale), the project closed
        Assert.EndsWith($"read from the walls): {top}.", PaneWords.NotInModelNow(), StringComparison.Ordinal);
        var pane = Src("ResultsPane.cs");
        Assert.Contains("Say(PaneWords.NotInModelNow());", pane, StringComparison.Ordinal);
        Assert.Contains("Say(CauseCards.AfterProperties(request.Card, selected));", pane, StringComparison.Ordinal);
        Assert.Contains("$\"The project checked is closed: open it and {CheckWords.RunAgain}.\"", pane, StringComparison.Ordinal);
        // the form's write, the project closed: the form opens before any check too (GOD-21's first-time screen), so
        // "run a check", never "again" (review round 1 of PR #540)
        var flow = Src("SetupFlow.cs");
        Assert.Contains("$\"The project is closed: open it and {CheckWords.RunFirst}.\"", flow, StringComparison.Ordinal);
        Assert.DoesNotContain("The project is closed: open it and {CheckWords.RunAgain}", flow, StringComparison.Ordinal);
        // a click Revit refused names the button as it was clicked, never by a guess at its state
        Assert.Contains("var words = View().AgainWords;", pane, StringComparison.Ordinal);
        Assert.Contains("Post(words, ui =>", pane, StringComparison.Ordinal);
        // a refused check, a first check's too (the header says "Check" then), and the checker stopping
        var refused = CheckFailures.Of(new WorkerRefusedException("check_site", "facts: zone is missing", null), "details");
        Assert.Equal($"Fix what it says, then {top}.", refused.Next);
        Assert.EndsWith($"nothing was checked. Run the check again (the button at the top of the pane).", CheckWords.CheckerStopped("x"), StringComparison.Ordinal);
        // a check the model changed under, a cancelled one
        var at = new DateTime(2026, 11, 22, 14, 32, 0);
        Assert.EndsWith("these results may not hold: run the check again", CheckWords.ChangedWhileChecking(at), StringComparison.Ordinal);
        Assert.EndsWith("the model may have changed since: run the check again", CheckWords.CancelledStale(at), StringComparison.Ordinal);
        // the Setup list's street edge
        Assert.Contains($"then {top}: it asks you to click the lot edge", StreetEdges.OpenAPlan, StringComparison.Ordinal);
        Assert.EndsWith($"and {top}.", StreetEdges.SwitchToIt, StringComparison.Ordinal);
    }

    /// <summary>Review rounds 4 and 5 of GOD-12 PR 5: no words in the pane name the header button ("click Check again",
    /// "then Update", "click Check", "stale: update"...): they say CheckWords.RunAgain ("run the check again"). Only the
    /// button's own label (CheckWords' constants, CheckAgainState, the header's and the page's buttons, its
    /// screen-reader name), the Save button's ("Save and check again"), the ribbon's command ("Check project") and the
    /// ribbon itself (its badge and its plan, outside the pane) say a name.</summary>
    [Fact]
    public void No_words_name_the_header_button()
    {
        var src = Path.Combine(Env.Repo, "apps", "revit_addin", "src");
        // inside the quotes: "check again" or "update" (but "the check again" of RunAgain), "click Check" (but the ribbon's
        // "Check project")
        var said = new Regex(@"(?<!the )\b(check again|update)\b|\bclick Check\b(?! project)", RegexOptions.IgnoreCase);
        string[] allowed = ["public const string CheckAgain = \"Check again\";", "and check again", "Click to check again",
                            // the out-of-date banner's button's screen-reader name: its label, then why (CheckWords.StaleName)
                            "$\"Check again: these are from the {at} check, ", "$\"Check again: the model changed after the {at} check\""];
        // in the code: the button's names used anywhere but its own label
        var named = new Regex(@"\bCheckWords\.(Check|CheckAgain|Update)\b|\bButtonName\b|\{(Check|CheckAgain|Update)\}");
        string[] labels = ["_again = new C.Button { Content = CheckWords.Check,", "public string AgainWords => _again.Content as string ?? CheckWords.Check;",
                           "DetailAction.CheckAgain => Button(CheckWords.CheckAgain, ",
                           // the out-of-date banner's one button and its screen-reader name (the redesign: one banner, one button)
                           "_staleAgain = CauseCardsView.Primary(CheckWords.CheckAgain, () => _checkAgain());",
                           ];
        var found = new List<string>();
        foreach (var file in Directory.GetFiles(Path.Combine(src, "Gordium.Revit.Reading"), "*.cs")
                     .Concat(Directory.GetFiles(Path.Combine(src, "Gordium.Revit.Addin"), "*.cs")))
        {
            var name = Path.GetFileName(file);
            if (name is "RibbonBadge.cs" or "RibbonPlan.cs")
                continue;
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = Code(lines[i]);
                var parts = line.Replace("\\\"", "", StringComparison.Ordinal).Split('"');
                for (var k = 1; k < parts.Length; k += 2)                 // inside the quotes
                    if (said.IsMatch(parts[k]) && !allowed.Any(a => lines[i].Contains(a, StringComparison.Ordinal)))
                        found.Add($"{name}:{i + 1}: {lines[i].Trim()}");
                if (named.IsMatch(line) && name != "CheckAgainState.cs" && !labels.Any(l => line.Contains(l, StringComparison.Ordinal)))
                    found.Add($"{name}:{i + 1}: {lines[i].Trim()}");
            }
        }
        Assert.True(found.Count == 0, "say CheckWords.RunAgain, never the header button's name:\n" + string.Join("\n", found));
        Assert.All(labels, l => Assert.Contains(Directory.GetFiles(Path.Combine(src, "Gordium.Revit.Addin"), "*.cs"),
                                                f => File.ReadAllText(f).Contains(l, StringComparison.Ordinal)));   // none stale

        // a line without its comment: from a // outside the quotes
        static string Code(string line)
        {
            var quotes = 0;
            for (var j = 0; j < line.Length - 1; j++)
            {
                if (line[j] == '\\') { j++; continue; }
                if (line[j] == '"') quotes++;
                else if (line[j] == '/' && line[j + 1] == '/' && quotes % 2 == 0)
                    return line[..j];
            }
            return line;
        }
    }

    /// <summary>GOD-12 item 5, review round 2: while the results are out of date the banner's button says Check again (the
    /// redesign; GOD-12 had "Update"), and the
    /// words that send the architect to it (the detail, its step, a tick's tooltip, the banner, the topics) never say
    /// "check again" for it; since review round 5 they name no button at all (CheckWords.RunAgain); the page's own button
    /// says Check again. Nothing says the results "stay greyed", which they no longer are.</summary>
    [Theory]
    [InlineData(StaleReason.ModelChanged)]
    [InlineData(StaleReason.Cancelled)]
    public void Out_of_date_words_name_no_button_and_never_say_greyed(StaleReason why)
    {
        var at = new DateTime(2026, 11, 22, 14, 32, 0);
        // review round 3: the verdict's line under the title of a stale check with nothing open, by both reasons
        var settled = CalmPaneTests.Answer("complies", CalmPaneTests.In("zoning", UxAnswers.Item("c1", "complies")));
        var verdict = CalmPane.Verdict(ResultRows.Stale(CalmPaneTests.Model(settled, CheckSetChoice.All), at, reason: why), at);
        var words = new[] { PaneWords.StaleDetail(at, why), PaneWords.StaleStep(why), PaneWords.StaleWords(why, at),
                            PaneWords.StaleTopic, PaneWords.StaleStillOpen, PaneWords.StaleMore(1), PaneWords.StaleMore(2),
                            PaneWords.StaleSelection("2 results mentioned it", "14:32", why), verdict.Line,
                            ResultRows.Stale(CalmPaneTests.Model(settled, CheckSetChoice.All), at).Stale! };
        foreach (var w in words)
        {
            Assert.DoesNotMatch(@"(?<!the )\b[Cc]heck again\b|\bUpdate\b", w);
            Assert.DoesNotContain("greyed", w, StringComparison.OrdinalIgnoreCase);
        }
        Assert.EndsWith("Run the check again before acting on it.", PaneWords.StaleDetail(at, why), StringComparison.Ordinal);
        Assert.StartsWith("Run the check again: ", PaneWords.StaleStep(why), StringComparison.Ordinal);
        Assert.EndsWith("They stay marked out of date until you run the check again.", PaneWords.StaleWords(why, at), StringComparison.Ordinal);
        Assert.Equal(why == StaleReason.Cancelled ? "A later check was cancelled (14:32): run the check again." : "The model changed since this check (14:32): run the check again.",
                     verdict.Line);
        // the room-use readings' confirm, refused while stale (review round 3)
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsView.cs"));
        Assert.Contains("$\"The model changed since this check: {CheckWords.RunAgain}{CheckWords.AtTop} first.\"", view, StringComparison.Ordinal);
        Assert.DoesNotContain("check again first", view, StringComparison.OrdinalIgnoreCase);
        var addin = Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin");
        var list = File.ReadAllText(Path.Combine(addin, "ResultsList.cs"));
        Assert.DoesNotContain("Check again before ticking", list, StringComparison.Ordinal);
        Assert.Equal("Run the check again before ticking: the model changed since this check", HandChecks.TickStaleTip);   // the page's tick: never the button's name (round 5)
        Assert.EndsWith("then run the check again.", DetailPages.Several(3, questionsOnly: false), StringComparison.Ordinal);   // the page's "these N things"
        Assert.Contains("ToolTip = stale ? HandChecks.TickStaleTip : HandChecks.TickTip,", list, StringComparison.Ordinal);
        Assert.Contains("DetailAction.CheckAgain => Button(CheckWords.CheckAgain, ", File.ReadAllText(Path.Combine(addin, "DetailView.cs")), StringComparison.Ordinal);   // the page's button: its label
    }

    [Theory]
    [InlineData(Verdict.NeedsReview, false, "Resolve what the reason above says")]
    [InlineData(Verdict.NeedsReview, true, "Review it against the law's words below")]
    [InlineData(Verdict.NotChecked, false, "Give what the check needs")]
    public void A_needs_review_says_how_it_is_resolved_by_its_place(Verdict v, bool byHand, string first)
    {
        var d = Details.Of(Placed(Row(v), byHand), 0, 1, null, null);
        Assert.StartsWith(first, d.Steps[0].Words, StringComparison.Ordinal);
        Assert.Equal(DetailAction.CheckAgain, d.Steps[^1].Action);
    }

    [Fact]
    public void Elements_are_named_as_the_project_names_them_and_one_not_in_the_model_is_said_and_not_shown()
    {
        var d = Details.Of(Placed(Row(Verdict.NeedsReview, elements: ["a", "b", "gone"])), 0, 1,
                           new Dictionary<string, string> { ["a"] = "CLOSET (40)", ["b"] = "Door D06" }, null);
        Assert.Equal(["CLOSET (40)", "Door D06", Details.NotInModel], d.Elements.Select(e => e.Name));
        Assert.Equal([true, true, false], d.Elements.Select(e => e.InModel));
        Assert.Contains(d.Steps, s => s is { Action: DetailAction.ShowElements, Words: "Show its 2 elements in the model." });
        Assert.DoesNotContain(d.Elements, e => e.Name.Contains("gone", StringComparison.Ordinal));     // never the UniqueId
    }

    /// <summary>Review round 1: Revit's id goes with each element apart from its name, and Show's tooltip says it.</summary>
    [Fact]
    public void Each_elements_show_tooltip_gives_its_revit_id_for_select_by_id()
    {
        var d = Details.Of(Placed(Row(Verdict.NeedsReview, elements: ["a", "b", "gone"])), 0, 1,
                           new Dictionary<string, string> { ["a"] = "CLOSET (40)", ["b"] = "Door D06" }, null,
                           new Dictionary<string, long> { ["a"] = 341207, ["gone"] = 9 });
        Assert.Equal([341207L, null, null], d.Elements.Select(e => e.RevitId));            // one not in the model: none
        Assert.Equal("Zoom to CLOSET (40) in the model. Revit id 341207, for Select by ID", d.Elements[0].ShowTip);
        Assert.Equal("Zoom to Door D06 in the model", d.Elements[1].ShowTip);
        Assert.DoesNotContain("341207", d.Elements[0].Name, StringComparison.Ordinal);
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "DetailView.cs"));
        Assert.Contains("var show = Button(\"Show\", e.ShowTip, () => host.ShowElements(e.Uid));", view, StringComparison.Ordinal);
        var results = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsView.cs"));
        Assert.Contains("Details.Of(rows[index], index, rows.Count, _content?.Labels, stale, _content?.Ids, _content?.Model?.StaleKind ?? StaleReason.ModelChanged);", results, StringComparison.Ordinal);
    }

    [Fact]
    public void No_show_step_when_no_element_is_in_the_model_and_no_open_law_step_without_a_link()
    {
        var d = Details.Of(Placed(Row(Verdict.NeedsReview, elements: ["gone"])), 0, 1, null, null);
        Assert.DoesNotContain(d.Steps, s => s.Action is DetailAction.ShowElements or DetailAction.OpenLaw);
    }

    [Fact]
    public void The_reason_is_why_unless_it_only_restates_the_figures_or_the_advice()
    {
        Assert.Equal("the reason", Details.Of(Placed(Row(Verdict.NeedsReview)), 0, 1, null, null).Why);
        Assert.Null(Details.Of(Placed(Row(Verdict.NotChecked, hint: "the reason")), 0, 1, null, null).Why);
        var figures = Row(Verdict.NeedsReview, reason: "allowed 20'-0\"") with { Figures = "allowed 20'-0\"" };
        Assert.Null(Details.Of(Placed(figures), 0, 1, null, null).Why);
    }

    [Fact]
    public void No_quote_is_said_with_where_to_look()
    {
        var d = Details.Of(Placed(Row(Verdict.NeedsReview)), 0, 1, null, null);
        Assert.Equal("The checker sent no quote with this row: see §325-8.", d.NoQuote);
    }

    [Fact]
    public void Among_is_the_rows_shown_in_order_headings_skipped()
    {
        var a = Placed(Row(Verdict.DoesNotComply) with { Id = "a" });
        var b = Placed(Row(Verdict.NeedsReview) with { Id = "b" });
        var entries = ResultList.Layout([a, b], ListFilter.All, null, null, false);
        var (rows, index) = Details.Among(ResultList.WithSummary(entries), "b");
        Assert.Equal(["a", "b"], rows.Select(r => r.Row.Id));
        Assert.Equal(1, index);
        Assert.Equal(-1, Details.Among(entries, "nope").Index);
    }

    // ---- what the worker sends, read for the detail -----------------------------------------------------------

    private static ResultRow One(string json) =>
        ResultRows.Row(CheckResult.Parse(new WorkerAnswer(JsonDocument.Parse(
            "{\"view\":{\"items\":[" + json + "],\"groups\":[{\"key\":\"review\",\"title\":\"t\",\"items\":[\"r\"]}],\"summary\":\"s\",\"state\":\"needs_review\"},\"report_error\":null}").RootElement, About)).Items[0]);

    [Fact]
    public void An_egress_rows_figures_are_split_into_measure_figure_and_need_in_its_own_words()
    {
        var r = One("{\"id\":\"r\",\"name\":\"Window 5 · Sill\",\"group\":\"law\",\"status\":\"needs_review\"," +
                    "\"reason\":\"net clear height 20 in, needs ≥ 24 in; sill height 48 in, needs ≤ 44 in\"}");
        Assert.Equal([new FigureLine("net clear height", "20 in", "measured", "≥ 24 in"), new FigureLine("sill height", "48 in", "measured", "≤ 44 in")],
                     r.FigureLines);
        Assert.Equal(r.Figures, string.Join("; ", r.FigureLines.Select(f => $"{f.What} {f.Measured}, needs {f.Limit}")));
    }

    [Fact]
    public void A_measure_named_with_its_words_in_brackets_keeps_its_figures_in_the_detail()
    {
        // 1007.1.1's remoteness, as the worker writes it, with the law's own fraction (cold review round 3: the list
        // showed the figures, the detail neither them nor the reason)
        var r = One("{\"id\":\"r\",\"name\":\"Story 1 · Exit remoteness\",\"group\":\"law\",\"status\":\"does_not_comply\"," +
                    "\"reason\":\"Story 1: exit remoteness (the exits' distance apart over the diagonal) 0.3, needs ≥ 1/3\"}");
        Assert.Equal([new FigureLine("exit remoteness (the exits' distance apart over the diagonal)", "0.3", "measured", "≥ 1/3")],
                     r.FigureLines);
    }

    [Fact]
    public void A_zoning_rows_figures_are_its_proposed_and_required_with_its_sign()
    {
        var r = One("{\"id\":\"r\",\"name\":\"Lot coverage\",\"group\":\"building\",\"reason\":null,\"status\":\"needs_review\",\"proposed\":\"28.3%\"," +
                    "\"required\":\"25%\",\"sign\":\"≤\",\"hint\":\"To comply: reduce the footprint by at least 213 sf.\"}");
        Assert.Equal([new FigureLine(null, "28.3%", "measured", "≤ 25%")], r.FigureLines);
        Assert.Equal("To comply: reduce the footprint by at least 213 sf.", r.Hint);
        var limit = One("{\"id\":\"r\",\"name\":\"Stream\",\"group\":\"building\",\"reason\":null,\"status\":\"needs_review\",\"proposed\":\"—\",\"required\":\"20'-0\\\"\",\"sign\":\"≥\"}");
        Assert.Equal([new FigureLine(null, null, "not measured", "≥ 20'-0\"")], limit.FigureLines);
    }

    [Fact]
    public void The_laws_links_are_the_workers_cited_each_once_and_only_web_or_file_addresses()
    {
        var r = One("{\"id\":\"r\",\"name\":\"n\",\"group\":\"building\",\"reason\":null,\"status\":\"needs_review\",\"detail\":{\"cited\":[" +
                    "{\"citation\":\"§325-26, p.67\",\"link\":\"https://example.org/c.pdf#page=67\"}," +
                    "{\"citation\":\"again\",\"link\":\"https://example.org/c.pdf#page=67\"}," +
                    "{\"citation\":\"bad\",\"link\":\"javascript:alert(1)\"},{\"citation\":\"none\",\"link\":\"\"}]}}");
        Assert.Equal([new LawLink("§325-26, p.67", "https://example.org/c.pdf#page=67")], r.Links);
    }
}
