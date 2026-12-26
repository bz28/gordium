using System.Text.Json.Nodes;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>"Check my project" without Revit (reading design note, section 9): conformance scene 01 (the box house)
/// as the outside and a hand-worked interior house as the inside, both fake Revit records, with the lot facts as
/// Gordium's marks on Project Information, made into one check_site request and checked by the real worker. The
/// outside's rows must be the scene's hand-worked verdicts, the inside's the house's; a fact missing sends nothing; a
/// project with no lot never complies.</summary>
public sealed class ProjectCheckTests(RealWorker worker) : IClassFixture<RealWorker>
{
    private static readonly SceneDrawing Scene = SceneDrawing.Named("01_box_house");

    /// <summary>Scene 01 as the project's outside, with Gordium's finished spot grade markers (or the plain ones,
    /// <paramref name="spot"/>) at the middle of each wall at 0 (the scene states its ground flat at 0 instead, which no
    /// mark sends: the spots give the same ground), in the inside's phases (one document: both reads see the same
    /// phases).</summary>
    internal static RevitModel Outside(RevitModel inside, GordiumMark spot = GordiumMark.FinishedGrade)
    {
        // the finished ground, as Gordium's finished spot grade markers (Ground from: Finished spot grades, the
        // Finished words below): plain spot grades are the ground as it is, so height and stories wait on them (GOD-206)
        var model = Scene.Model(Scene.Steps[0]);
        var f = new FakeRevit(model.InternalToShared);
        var at = new[] { (30.0, 30.0), (45.0, 55.0), (30.0, 80.0), (15.0, 55.0) };
        var spots = at.Select((p, k) => new RevitElement
        {
            UniqueId = $"uid-spot-{k}", BuiltInCategory = "OST_GenericModel", Category = "Generic Models",
            Mark = spot, Location = f.Place(p.Item1, p.Item2, 0),
        });
        // the ground under each marker, at 0: what the reader takes each marker's height from (GOD-218)
        return FakeRevit.WithGrounds(model with { Elements = [.. model.Elements, .. spots], Phases = inside.Phases },
                                     at.Select((p, k) => f.Pad($"ground-{k}", p.Item1, p.Item2, 0)));
    }

    /// <summary>The Ground from word for the finished spot grade markers <see cref="Outside"/> places.</summary>
    internal const string Finished = "Finished spot grades";

    /// <summary>The south lot edge (the scene's street) as Gordium writes it when the architect clicks it.</summary>
    internal static string SouthEdge(RevitModel outside)
    {
        var c = outside.LotLines[0].Curves.Single(c => Math.Abs(c.Start.Y - c.End.Y) < 1e-9 && Math.Min(c.Start.Y, c.End.Y) < 1);
        return StreetEdges.Format([(c.Start, c.End)]);
    }

    /// <summary>The scene's hand-worked zoning verdicts (its <c>egress.waiting</c> row is the one a check with no
    /// inside gives: here the inside is sent).</summary>
    private static IEnumerable<KeyValuePair<string, string>> Outside(SceneDrawing scene) =>
        scene.Verdicts(scene.Steps[0]).Where(p => !p.Key.StartsWith("egress.", StringComparison.Ordinal));

    private static void Mark(FakeHouse house, MarkDefinition m, MarkValue v) => house.ProjectMarks[m.Guid] = v;

    /// <summary>The scene's facts as marks: R-1b, one family detached, surveyed, not a corner, ground from the spots,
    /// the south edge picked.</summary>
    private static (FakeHouse House, RevitModel Outside) Project(string house)
    {
        var h = FakeHouse.Draw(house);
        var outside = Outside(h.Model());
        Mark(h, Marks.Zone, new(true, Text: "R-1b"));
        Mark(h, Marks.Use, new(true, Text: "one_family_detached"));
        Mark(h, Marks.LotSurveyed, new(true, 1));
        Mark(h, Marks.CornerLot, new(true, 0));
        Mark(h, Marks.GroundFrom, new(true, Text: Finished));
        Mark(h, Marks.StreetEdge, new(true, Text: SouthEdge(outside)));
        return (h, outside);
    }

    /// <summary>The place the Setup options decided for the test houses' address (TestPlaces.IthacaAddress): the City of
    /// Ithaca, whose zoning asks for the district (Ben, 2026-12-08: no place is assumed without an address).</summary>
    private static readonly PlaceInfo Here = PlaceInfo.Ithaca with { Address = TestPlaces.IthacaAddress };

    private async Task<(ProjectPrepared Prepared, CheckResult Result)> Check(FakeHouse house, RevitModel outside)
    {
        var client = await worker.RunningAsync();
        var prepared = await ProjectCheck.PrepareAsync(outside, house.Model(), new WorkerLeftOut(client), place: Here);
        Assert.Empty(prepared.Missing);
        return (prepared, await ProjectCheck.SendAsync(client, prepared.Request!));
    }

    /// <summary>GOD-244: a Toposolid covering the lot, read as its ground, is carried from the reader to the check
    /// prepared, so Details says it; none without one.</summary>
    [Fact]
    public async Task The_ground_read_from_a_toposolid_is_carried_to_the_check()
    {
        var (house, outside) = Project("1_ranch_compliant");
        var client = await worker.RunningAsync();
        var plain = await ProjectCheck.PrepareAsync(outside, house.Model(), new WorkerLeftOut(client), place: Here);
        Assert.Null(plain.Ground);
        var f = new FakeRevit(outside.InternalToShared);
        var topo = new RevitElement
        {
            UniqueId = "uid-topo", BuiltInCategory = "OST_Toposolid", Category = "Toposolid", Kind = ElementKind.Toposolid,
            Name = "Finished grade", Geometry = [f.Prism([(-5, -5), (65, -5), (65, 125), (-5, 125)], -3, 0)],
        };
        topo = topo with { BoundingBox = FakeRevit.BoxOf(topo.Geometry!) };
        var read = await ProjectCheck.PrepareAsync(outside with { Elements = [.. outside.Elements, topo] }, house.Model(),
                                                   new WorkerLeftOut(client), place: Here);
        Assert.Empty(read.Missing);
        Assert.Equal(new GroundRead("uid-topo", true, "Finished grade"), read.Ground);
    }

    /// <summary>GOD-12 item 4: a house use with Group A-1 (the two disagree, so no book is decided) is asked again on
    /// every check; the checker's headline says to correct one ("Correct the use or the occupancy group: they disagree"),
    /// and with the field already set the question shows the checker's reason under it. Asking again is right: it is
    /// never hidden or taken as answered.</summary>
    [Fact]
    public async Task A_house_use_with_group_a1_asks_to_correct_one_and_says_why_under_the_question()
    {
        var (house, outside) = Project("1_ranch_compliant");
        Mark(house, Marks.OccupancyGroups, new(true, Text: "A-1"));
        var (_, result) = await Check(house, outside);
        var m = ResultRows.Build(result, "New Construction", [], null);
        var cards = m.Groups.SelectMany(g => g.AllRows).SelectMany(r => ResultViews.CardsOf(m.Views!, r.Id))
                     .Where(c => c.Field is { } f && (f.EndsWith(".use", StringComparison.Ordinal) || f.EndsWith(".occupancy_groups", StringComparison.Ordinal)))
                     .ToList();
        Assert.NotEmpty(cards);
        Assert.Contains(cards, c => c.Field!.EndsWith(".use", StringComparison.Ordinal));
        Assert.All(cards, c => Assert.Equal("Correct the use or the occupancy group: they disagree", c.Headline));
        Assert.All(cards, c => Assert.Contains("occupancy groups stated (A-1)", c.Why, StringComparison.Ordinal));
        // the field holds the use: the question says why it is still asked, the checker's own words
        var card = cards.First(c => c.Field!.EndsWith(".use", StringComparison.Ordinal));
        var use = new SetupField(Marks.Use, "Use", FieldKind.Choice, SetupFacts.NeededGroup, true, [], "one_family_detached", "law", null);
        var q = new ProjectQuestion(card, use);
        Assert.Equal(ProjectQuestions.StillAskedLead + card.Why!.Trim(), ProjectQuestions.StillAsked(q, changed: false, stale: false));
        Assert.StartsWith("Asked again because ", ProjectQuestions.StillAsked(q, changed: false, stale: false), StringComparison.Ordinal);
        Assert.Null(ProjectQuestions.StillAsked(q, changed: true, stale: false));                    // a new choice in the card
        Assert.Null(ProjectQuestions.StillAsked(q, changed: false, stale: true));                    // out of date: the last check's reason
        Assert.Null(ProjectQuestions.StillAsked(q with { Field = use with { Current = null } }, changed: false, stale: false));   // blank: just asked
        Assert.Null(ProjectQuestions.StillAsked(q with { Field = use with { Problem = "not a use" } }, changed: false, stale: false));  // its problem says why
        Assert.Null(ProjectQuestions.StillAsked(q with { Field = null }, changed: false, stale: false));
        // the pane draws it under the question's control, never in place of the question
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsList.cs"));
        Assert.Contains("if (ProjectQuestions.StillAsked(q, changed: chosen is not null && answers.Changes(f), stale: stale) is { } still)", view, StringComparison.Ordinal);
    }

    /// <summary>The read's timings (the log's <c>read_steps</c>) never reach the worker: the same project prepared with
    /// the steps kept, as Check project keeps them (begun on this thread, the prepare waited for on it), and without,
    /// gives the same request, byte for byte, and no step's name is in it.</summary>
    [Fact]
    public async Task The_request_is_byte_for_byte_the_same_with_the_read_steps_kept_or_not()
    {
        var (house, outside) = Project("1_ranch_compliant");
        var client = await worker.RunningAsync();
        static string Sent(ProjectRequest r) => new JsonObject
        {
            ["site"] = r.Site.DeepClone(), ["facts"] = r.Facts.DeepClone(), ["interior"] = r.Interior.DeepClone(),
        }.ToJsonString();
        var plain = Sent((await ProjectCheck.PrepareAsync(outside, house.Model(), new WorkerLeftOut(client))).Request!);
        var steps = new ReadSteps();
        string kept;
        using (ReadSteps.Begin(steps))
        {
            ReadSteps.Count("outside.elements", 7);
            ReadSteps.Link("Structure.rvt", 1, 0.5, 3);
            // its two readers timed as the add-in times them (GOD-6)
            kept = ReadSteps.Time("prepare", () => Sent(ProjectCheck.PrepareAsync(outside, house.Model(), new WorkerLeftOut(client),
                                                                                  timed: name => ReadSteps.Step(name))
                                                      .GetAwaiter().GetResult().Request!));
        }
        Assert.Equal(plain, kept);
        foreach (var name in new[] { "read_steps", "outside.elements", "Structure.rvt", "\"seconds\"", "\"calls\"", "interior_reader", "site_reader" })
            Assert.DoesNotContain(name, kept, StringComparison.Ordinal);
        var timed = Assert.IsType<Dictionary<string, object>>(steps.ToLog()["steps"]).Keys;
        foreach (var name in new[] { "prepare", "prepare.interior_reader", "prepare.site_reader" })
            Assert.Contains(name, timed);
    }

    /// <summary>GOD-6 PR 2: the pane's check makes the request on a pool thread from what the read copied; made there it
    /// is byte-for-byte the request made on the read's own thread (as the check by file still makes it), for the
    /// recorded houses the project checks read.</summary>
    [Theory]
    [InlineData("1_ranch_compliant")]
    [InlineData("5_basement_window_well")]
    public async Task The_request_made_off_the_reads_thread_is_byte_for_byte_the_one_made_on_it(string name)
    {
        var (house, outside) = Project(name);
        var client = await worker.RunningAsync();
        static string Sent(ProjectPrepared p) => new JsonObject
        {
            ["site"] = p.Request!.Site.DeepClone(), ["facts"] = p.Request.Facts.DeepClone(), ["interior"] = p.Request.Interior.DeepClone(),
        }.ToJsonString();
        var here = Sent(await ProjectCheck.PrepareAsync(outside, house.Model(), new WorkerLeftOut(client)));
        var off = await Task.Run(async () => Sent(await ProjectCheck.PrepareAsync(outside, house.Model(), new WorkerLeftOut(client))));
        Assert.Equal(here, off);
    }

    /// <summary>UI design change 20, through the real worker: the house's own facts left blank keep their rules at needs
    /// review (never read as No or 0); set on Project Information, the same rules are decided from them.</summary>
    [Fact]
    public async Task The_house_facts_blank_keep_their_rules_at_needs_review_and_set_decide_them()
    {
        string[] rules = ["R-1b.stream_setback", "R-1b.occupancy_one_family", "R-1b.private_garage"];
        var (house, outside) = Project("1_ranch_compliant");
        var (_, blank) = await Check(house, outside);
        foreach (var id in rules)
            Assert.Equal(Verdict.NeedsReview, Assert.Single(blank.Items, i => i.Id == id).Status);
        Mark(house, Marks.StreamNearLot, new(true, 0));
        Mark(house, Marks.UnrelatedPersons, new(true, 0));
        Mark(house, Marks.OwnerOccupied, new(true, 1));
        Mark(house, Marks.FunctionalFamilyUnit, new(true, 0));
        Mark(house, Marks.AccessoryDwellingUnit, new(true, 0));
        Mark(house, Marks.GarageCars, new(true, 2));
        var (prepared, set) = await Check(house, outside);
        Assert.Equal((false, 0, true, false, 2), (prepared.Request!.Facts["stream_near_lot"]!.GetValue<bool>(),
            prepared.Request.Facts["unrelated_persons"]!.GetValue<int>(), prepared.Request.Facts["owner_occupied"]!.GetValue<bool>(),
            prepared.Request.Facts["functional_family_unit"]!.GetValue<bool>(), prepared.Request.Facts["garage_cars"]!.GetValue<int>()));
        foreach (var id in rules)
            Assert.Equal(Verdict.Complies, Assert.Single(set.Items, i => i.Id == id).Status);
        // too many cars: the garage rule fails, said as the worker's own verdict
        Mark(house, Marks.GarageCars, new(true, 4));
        Mark(house, Marks.PrivateGarages, new(true, 1));
        var (_, over) = await Check(house, outside);
        Assert.Equal(Verdict.DoesNotComply, Assert.Single(over.Items, i => i.Id == "R-1b.private_garage").Status);
    }

    [Fact]
    public async Task The_box_house_with_a_compliant_ranch_inside_gives_the_scenes_verdicts_and_egress_rows()
    {
        var (house, outside) = Project("1_ranch_compliant");
        var (prepared, result) = await Check(house, outside);

        // one request: the site, the facts as the marks state them (the street the lot's own south edge), the inside
        var facts = prepared.Request!.Facts;
        Assert.Equal(ProjectFacts.Jurisdiction, facts["jurisdiction"]!.GetValue<string>());
        Assert.Equal("R-1b", facts["zone"]!.GetValue<string>());
        Assert.Equal("finished_spots", facts["grade_from"]!.GetValue<string>());
        Assert.Equal("[[[0,0],[60,0]]]", facts["street_line"]!.ToJsonString());
        Assert.Equal("gordium.interior/1", prepared.Request.Interior["format"]!.GetValue<string>());
        Assert.Equal(FakeHouse.LastPhase, prepared.PhaseChecked);
        // the street the check was sent with, named in every result (review round 1)
        Assert.Equal("the 60.0 ft lot edge from (0.0, 0.0) to (60.0, 0.0)", prepared.Street);
        Assert.Contains("; street line: the 60.0 ft lot edge from (0.0, 0.0) to (60.0, 0.0).",
                        ResultText.Format(result, "phase 2", prepared.OptionsChecked, prepared.Inside, street: prepared.Street).Checked,
                        StringComparison.Ordinal);

        var got = result.Items.ToDictionary(i => i.Id, i => i.StatusWord);
        foreach (var (id, word) in Outside(Scene))
            Assert.True(got.TryGetValue(id, out var mine) && mine == word, $"{id}: the scene says {word}, the check {(mine ?? "no row")}");
        Assert.DoesNotContain("egress.waiting", got.Keys);          // the inside went with it: egress isn't waiting
        // the inside was checked too: the ranch's escape windows' clear width complies (26 and 30 in wide, 20 needed)
        var widths = result.Items.Where(i => i.Id.StartsWith("general.r319_2_2_escape_opening_min_net_clear_width@", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, widths.Count);
        Assert.All(widths, i => Assert.Equal(Verdict.Complies, i.Status));
        Assert.DoesNotContain(result.Items, i => i.Status == Verdict.DoesNotComply);
        Assert.NotEqual(Verdict.Complies, result.State);        // the use details and the egress still to review
    }

    [Fact]
    public async Task A_basement_window_too_small_fails_in_the_same_check()
    {
        var (house, outside) = Project("5_basement_window_well");
        var (_, result) = await Check(house, outside);
        Assert.Equal(Verdict.DoesNotComply, result.State);
        var area = result.Items.Where(i => i.Id.StartsWith("general.r319_2_1_escape_opening_min_net_clear_area@", StringComparison.Ordinal)).ToList();
        Assert.Contains(area, i => i.Status == Verdict.DoesNotComply);
        // and the outside's rows are still the scene's
        var got = result.Items.ToDictionary(i => i.Id, i => i.StatusWord);
        foreach (var (id, word) in Outside(Scene))
            Assert.Equal(word, got[id]);
    }

    /// <summary>GOD-206: the same ground as plain Spot grades (the ground as it is: Revit can't say they are finished)
    /// never passes height or stories; they need review, saying what Gordium can't tell. The finished markers
    /// the other tests use give the scene's passes.</summary>
    [Fact]
    public async Task On_plain_spot_grades_height_and_stories_need_review_never_pass()
    {
        var h = FakeHouse.Draw("1_ranch_compliant");
        var outside = Outside(h.Model(), GordiumMark.SpotGrade);
        Mark(h, Marks.Zone, new(true, Text: "R-1b"));
        Mark(h, Marks.Use, new(true, Text: "one_family_detached"));
        Mark(h, Marks.LotSurveyed, new(true, 1));
        Mark(h, Marks.CornerLot, new(true, 0));
        Mark(h, Marks.GroundFrom, new(true, Text: "Spot grades"));
        Mark(h, Marks.StreetEdge, new(true, Text: SouthEdge(outside)));
        var (_, result) = await Check(h, outside);
        foreach (var id in new[] { "R-1b.height", "R-1b.stories" })
        {
            var row = result.Items.Single(i => i.Id == id);
            Assert.Equal(Verdict.NeedsReview, row.Status);
            Assert.Contains("answer \"Spot grades are the finished ground (no regrading near the house)\" Yes", row.Reason, StringComparison.Ordinal);
        }
        var (fh, fo) = Project("1_ranch_compliant");
        var (_, finished) = await Check(fh, fo);
        Assert.Equal(Verdict.Complies, finished.Items.Single(i => i.Id == "R-1b.height").Status);
    }

    /// <summary>GOD-218 (skeptics, 2026-12-25): the outside read never fills the grounds, so the site is read with the
    /// inside's, which each marker's height is taken from; with neither, the read is refused, never the markers' own
    /// heights sent.</summary>
    [Fact]
    public async Task The_markers_heights_come_from_the_insides_grounds()
    {
        var (h, outside) = Project("1_ranch_compliant");
        h.Grounds = [.. outside.Interior!.Grounds!];         // the pads under the markers, read with the inside, as live
        var (_, result) = await Check(h, outside with { Interior = null });
        Assert.Equal(Verdict.Complies, result.Items.Single(i => i.Id == "R-1b.height").Status);
        var (bare, o2) = Project("1_ranch_compliant");
        var client = await worker.RunningAsync();
        // the Toposolid stated not the finished ground: finished markers on it can't be read (a cut lot's survey is higher)
        var (no, o3) = Project("1_ranch_compliant");
        Mark(no, Marks.ToposolidFinished, new(true, 0));
        var said = await Assert.ThrowsAsync<ReadRefusedException>(() => ProjectCheck.PrepareAsync(o3, no.Model(), new WorkerLeftOut(client), place: Here));
        Assert.Contains("\"Gordium: Toposolid is finished ground\" is No", said.Message, StringComparison.Ordinal);
        // the way on, in controls the add-in reads: the mark No refuses whatever is drawn and two grounds kept are refused,
        // so the survey's goes and the mark is changed; no claim about surveys to misread (wording rounds, 2026-12-25)
        Assert.EndsWith("is No on Project Information, so neither the Toposolid nor the spot grades on it count as the finished " +
                        "ground. If the Toposolid is the finished ground, set the mark Yes. If not, edit it to the finished ground, " +
                        "or draw the finished ground as a new Toposolid and set the survey's Phase Demolished (or delete it), then " +
                        "set the mark Yes.", said.Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<ReadRefusedException>(() => ProjectCheck.PrepareAsync(o2 with { Interior = null }, bare.Model(), new WorkerLeftOut(client), place: Here));
    }

    /// <summary>GOD-218 (skeptics, 2026-12-25), through the check as live, the outside and inside read apart: plain spot
    /// grades stated finished are read where "Gordium: Toposolid is finished ground" is Yes on the inside's Project
    /// Information (the outside's marks are never read), refused where it is No; stated existing ground, the check runs
    /// with no heights sent, and height and stories wait on the existing-ground stop, never refused whole.</summary>
    [Fact]
    public async Task Plain_spot_grades_stated_finished_go_by_the_insides_toposolid_mark()
    {
        FakeHouse Plain(bool? spotsFinished, bool? toposolid, out RevitModel outside)
        {
            var h = FakeHouse.Draw("1_ranch_compliant");
            outside = Outside(h.Model(), GordiumMark.SpotGrade);
            h.Grounds = [.. outside.Interior!.Grounds!];
            outside = outside with { Interior = null };
            Mark(h, Marks.Zone, new(true, Text: "R-1b"));
            Mark(h, Marks.Use, new(true, Text: "one_family_detached"));
            Mark(h, Marks.LotSurveyed, new(true, 1));
            Mark(h, Marks.CornerLot, new(true, 0));
            Mark(h, Marks.GroundFrom, new(true, Text: "Spot grades"));
            Mark(h, Marks.StreetEdge, new(true, Text: SouthEdge(outside)));
            if (spotsFinished is { } s)
                Mark(h, Marks.SpotGradesFinished, new(true, s ? 1 : 0));
            if (toposolid is { } t)
                Mark(h, Marks.ToposolidFinished, new(true, t ? 1 : 0));
            return h;
        }
        var yes = Plain(true, true, out var o1);
        var (_, result) = await Check(yes, o1);
        Assert.Equal(Verdict.Complies, result.Items.Single(i => i.Id == "R-1b.height").Status);
        var client = await worker.RunningAsync();
        foreach (var topo in new bool?[] { false, null })
        {
            var h = Plain(true, topo, out var o);
            var said = await Assert.ThrowsAsync<ReadRefusedException>(() => ProjectCheck.PrepareAsync(o, h.Model(), new WorkerLeftOut(client), place: Here));
            Assert.Contains("\"Gordium: Spot grades are finished ground\" is Yes, but Gordium: Toposolid is finished ground", said.Message, StringComparison.Ordinal);
        }
        var no = Plain(false, true, out var o2);
        var (prepared, existing) = await Check(no, o2);
        Assert.Empty(prepared.Request!.Site["grade"]!["points"]!.AsArray());
        foreach (var id in new[] { "R-1b.height", "R-1b.stories" })
        {
            // the existing-ground stop's words, never "the ground level isn't given" (skeptics, 2026-12-25)
            var row = existing.Items.Single(i => i.Id == id);
            Assert.Equal(Verdict.NeedsReview, row.Status);
            Assert.Contains("not measured: the spot grades are taken as the existing ground", row.Reason, StringComparison.Ordinal);
            Assert.DoesNotContain("ground level isn't given", row.Reason, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task With_no_lot_nothing_complies()
    {
        var (house, outside) = Project("1_ranch_compliant");
        var client = await worker.RunningAsync();
        var prepared = await ProjectCheck.PrepareAsync(outside with { LotLines = [] }, house.Model(), new WorkerLeftOut(client));
        Assert.Empty(prepared.Missing);                         // sent: the check says why there is no lot
        Assert.Null(prepared.Request!.Site["lot"]);
        var result = await ProjectCheck.SendAsync(client, prepared.Request);
        Assert.NotEqual(Verdict.Complies, result.State);
        // only what needs no lot may comply: the use, and the building's own height and stories (from the ground)
        Assert.Equal(["R-1b.height", "R-1b.stories", "R-1b.use"],
                     result.Items.Where(i => i.Group is "site" or "building" && i.Status == Verdict.Complies).Select(i => i.Id).Order(StringComparer.Ordinal));
        foreach (var id in new[] { "R-1b.lot_area_one_family_detached", "R-1b.front_yard", "R-1b.rear_yard", "R-1b.lot_coverage" })
            Assert.Contains(result.Items, i => i.Id == id && i.Status == Verdict.NeedsReview);
    }

    /// <summary>An asker that fails the test if asked: nothing may be read or sent.</summary>
    private sealed class NeverAsked : ILeftOutAsker
    {
        public Task<IReadOnlyList<LeftOutDecision>> AskAsync(JsonObject? lot, JsonArray objects, JsonArray buildings,
                                                             JsonObject definitions, CancellationToken cancel = default) =>
            throw new InvalidOperationException("the worker was asked although a fact is missing");
    }

    [Theory]
    [InlineData("zone", "Gordium: Zone")]
    [InlineData("use", "Gordium: Use")]
    [InlineData("lot_surveyed", "Gordium: Lot surveyed")]
    [InlineData("street_line", "Gordium: Street edge")]
    public async Task A_required_fact_missing_sends_nothing_and_says_what_to_fill_in(string fact, string mark)
    {
        var (house, outside) = Project("1_ranch_compliant");
        var m = Marks.All.Single(x => x.Name == mark);
        Assert.Contains(fact, m.Feeds);
        house.ProjectMarks[m.Guid] = m.Kind == MarkValueKind.YesNo ? new MarkValue(false, 0) : new MarkValue(true, Text: "  ");   // never set; blank
        var prepared = await ProjectCheck.PrepareAsync(outside, house.Model(), new NeverAsked(), place: Here);
        Assert.Null(prepared.Request);
        Assert.StartsWith("\"" + mark + "\":", Assert.Single(prepared.Missing), StringComparison.Ordinal);
    }

    /// <summary>The Setup form's "Check now anyway": sent with what is stated, each required fact not set (here the use
    /// and the street edge) left out of the facts and listed, never filled in; the worker then says the rules they decide
    /// need review, never a pass: the use rule and the front yard need review, and nothing that complies with every
    /// fact stated (the same project, all stated) complies here that didn't there.</summary>
    [Fact]
    public async Task Check_now_anyway_sends_what_is_stated_and_every_missing_fact_is_needs_review()
    {
        var (house, outside) = Project("1_ranch_compliant");
        var client = await worker.RunningAsync();
        var full = await ProjectCheck.PrepareAsync(outside, house.Model(), new WorkerLeftOut(client));
        var all = await ProjectCheck.SendAsync(client, full.Request!);
        house.ProjectMarks.Remove(Marks.Use.Guid);
        house.ProjectMarks.Remove(Marks.StreetEdge.Guid);
        // without anyway: nothing is sent, as before
        Assert.Null((await ProjectCheck.PrepareAsync(outside, house.Model(), new WorkerLeftOut(client))).Request);
        var prepared = await ProjectCheck.PrepareAsync(outside, house.Model(), new WorkerLeftOut(client), anyway: true);
        Assert.NotNull(prepared.Request);
        Assert.Null(prepared.Request.Facts["use"]);
        Assert.Null(prepared.Request.Facts["street_line"]);
        Assert.Equal([Marks.Use, Marks.StreetEdge], prepared.NotStated);
        var result = await ProjectCheck.SendAsync(client, prepared.Request);
        Assert.NotEqual(Verdict.Complies, result.State);
        var rows = result.Items.ToDictionary(i => i.Id);
        Assert.Equal(Verdict.NeedsReview, rows["R-1b.use"].Status);
        Assert.Equal(Verdict.NeedsReview, rows["R-1b.front_yard"].Status);
        var before = all.Items.ToDictionary(i => i.Id);
        Assert.DoesNotContain(result.Items, i => i.Status == Verdict.Complies
                                                 && !(before.TryGetValue(i.Id, out var b) && b.Status == Verdict.Complies));
        // R2 #4: a kept street edge no longer on the lot is set, not missing: anyway never leaves it out, it is asked
        // for again (nothing sent, the re-pick's refusal), so a street edge is never dropped without asking
        Mark(house, Marks.Use, new(true, Text: "one_family_detached"));
        Mark(house, Marks.StreetEdge, new(true, Text: StreetEdges.Format([(new Xyz(0, 0, 0), new Xyz(30, 0, 0))])));
        var moved = await ProjectCheck.PrepareAsync(outside, house.Model(), new WorkerLeftOut(client), anyway: true);
        Assert.Null(moved.Request);
        Assert.Equal(StreetRefusal.NoLongerAnEdge, moved.StreetRefused);
        Assert.True(StreetEdges.NeedsNewPick(moved));
    }

    /// <summary>The zone chooses the rules: without it nothing is sent, even anyway (the form then says why).</summary>
    [Fact]
    public async Task Check_now_anyway_never_sends_without_the_zone()
    {
        var (house, outside) = Project("1_ranch_compliant");
        house.ProjectMarks.Remove(Marks.Zone.Guid);
        var prepared = await ProjectCheck.PrepareAsync(outside, house.Model(), new NeverAsked(), anyway: true, place: Here);
        Assert.Null(prepared.Request);
        Assert.StartsWith("\"Gordium: Zone\":", Assert.Single(prepared.Missing), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Marks_never_added_list_every_required_fact()
    {
        var (house, outside) = Project("1_ranch_compliant");
        foreach (var m in new[] { Marks.Zone, Marks.Use, Marks.LotSurveyed, Marks.CornerLot, Marks.StreetEdge, Marks.GroundFrom })
            house.ProjectMarks.Remove(m.Guid);
        var prepared = await ProjectCheck.PrepareAsync(outside, house.Model(), new NeverAsked(), place: Here);
        Assert.Null(prepared.Request);
        Assert.Equal(["\"Gordium: Zone\"", "\"Gordium: Use\"", "\"Gordium: Lot surveyed\"", "\"Gordium: Street edge\""],
                     prepared.Missing.Select(w => w[..w.IndexOf(':', "Gordium: ".Length)]));
    }

    /// <summary>The architect's count of stories (Gordium: Stories, optional): sent as <c>facts.stories</c> only when
    /// stated; blank (Revit's unset Integer reads 0 with HasValue false) is never sent as 0; a count under 1 is asked
    /// again, never sent.</summary>
    [Fact]
    public void A_stories_count_is_sent_only_when_stated_and_one_or_more()
    {
        var (house, _) = Project("1_ranch_compliant");
        Assert.False(ProjectFacts.Read(house.Model()).Facts.ContainsKey("stories"));      // never marked: not sent
        Mark(house, Marks.Stories, new(false, 0));                                          // unset: AsInteger() 0
        var unset = ProjectFacts.Read(house.Model());
        Assert.False(unset.Facts.ContainsKey("stories"));
        Assert.DoesNotContain(unset.Missing, w => w.StartsWith(Marks.Stories.Quoted, StringComparison.Ordinal));  // never required
        Mark(house, Marks.Stories, new(true, 3));
        var three = ProjectFacts.Read(house.Model());
        Assert.Equal(3, three.Facts["stories"]!.GetValue<int>());
        Assert.DoesNotContain(three.Missing, w => w.StartsWith(Marks.Stories.Quoted, StringComparison.Ordinal));
        foreach (var n in new[] { 0, -2 })
        {
            Mark(house, Marks.Stories, new(true, n));
            var bad = ProjectFacts.Read(house.Model());
            Assert.False(bad.Facts.ContainsKey("stories"));
            Assert.Contains($"{Marks.Stories.Quoted} is {n}: type the number of stories, 1 or more, or leave it blank",
                            Assert.Single(bad.Missing, w => w.StartsWith(Marks.Stories.Quoted, StringComparison.Ordinal)),
                            StringComparison.Ordinal);
        }
    }

    /// <summary>The count reaches the check as the architect's statement, kept only within what the drawing allows:
    /// the box house is drawn as two floor blocks (its stories read, 2: complies with R-1b's 3), so a count of 2 agrees
    /// and still complies, and a count of 1, fewer than the floors drawn, is refused by the measuring ("the stories
    /// typed (1) are fewer than the floor blocks drawn (2)"), never a pass on it.</summary>
    [Fact]
    public async Task A_stated_stories_count_reaches_the_check_and_is_kept_only_within_the_drawing()
    {
        var (house, outside) = Project("1_ranch_compliant");
        var (_, before) = await Check(house, outside);
        Assert.Equal(Verdict.Complies, Assert.Single(before.Items, i => i.Id == "R-1b.stories").Status);
        Mark(house, Marks.Stories, new(true, 2));
        var (prepared, agrees) = await Check(house, outside);
        Assert.Equal(2, prepared.Request!.Facts["stories"]!.GetValue<int>());
        Assert.Equal(Verdict.Complies, Assert.Single(agrees.Items, i => i.Id == "R-1b.stories").Status);
        Mark(house, Marks.Stories, new(true, 1));
        var (_, refused) = await Check(house, outside);
        var row = Assert.Single(refused.Items, i => i.Id == "R-1b.stories");
        Assert.Equal(Verdict.NeedsReview, row.Status);
        Assert.Contains("the stories typed (1) are fewer than the floor blocks drawn (2)", row.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_ground_word_not_known_is_asked_never_read_as_no_ground()
    {
        var (house, outside) = Project("1_ranch_compliant");
        Mark(house, Marks.GroundFrom, new(true, Text: "Toposolid"));
        var prepared = await ProjectCheck.PrepareAsync(outside, house.Model(), new NeverAsked());
        Assert.Null(prepared.Request);
        Assert.Contains("\"Toposolid\"", Assert.Single(prepared.Missing), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_street_edge_the_lot_no_longer_has_is_asked_again_never_sent()
    {
        var (house, outside) = Project("1_ranch_compliant");
        Mark(house, Marks.StreetEdge, new(true, Text: StreetEdges.Format([(new Xyz(0, 0, 0), new Xyz(30, 0, 0))])));   // half the edge
        var client = await worker.RunningAsync();
        var prepared = await ProjectCheck.PrepareAsync(outside, house.Model(), new WorkerLeftOut(client));
        Assert.Null(prepared.Request);
        Assert.StartsWith("\"Gordium: Street edge\": the street edge picked is no longer an edge of the lot", Assert.Single(prepared.Missing), StringComparison.Ordinal);
        // and text Gordium didn't write is asked for again too
        Mark(house, Marks.StreetEdge, new(true, Text: "the front"));
        prepared = await ProjectCheck.PrepareAsync(outside, house.Model(), new NeverAsked());
        Assert.Contains("isn't an edge Gordium wrote", Assert.Single(prepared.Missing), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_outside_and_inside_read_in_different_designs_are_refused()
    {
        var (house, outside) = Project("1_ranch_compliant");
        await Assert.ThrowsAsync<ReadRefusedException>(() => ProjectCheck.PrepareAsync(outside with { Phases = ["phase-1"] }, house.Model(), new NeverAsked()));
        await Assert.ThrowsAsync<ReadRefusedException>(() => ProjectCheck.PrepareAsync(outside with { ActiveOption = "opt-2" }, house.Model(), new NeverAsked()));
        var sets = new[] { new OptionSet("set-1", "Porch", [new DesignOptionRecord("opt-1", "Deep", true), new DesignOptionRecord("opt-2", "Shallow", false)]) };
        await Assert.ThrowsAsync<ReadRefusedException>(() => ProjectCheck.PrepareAsync(outside with { OptionSets = sets }, house.Model(), new NeverAsked()));
    }

    // ---- the street edge picked --------------------------------------------------------------------------------

    [Fact]
    public void A_click_on_an_edge_keeps_that_edge_and_a_click_at_a_corner_or_off_the_line_keeps_none()
    {
        var line = Scene.Model(Scene.Steps[0]).LotLines[0];
        var (edge, why) = StreetEdges.Nearest(line, new Xyz(20, 0.2, 0));
        Assert.Null(why);
        var kept = StreetEdges.Parse(StreetEdges.Format([new KeptEdge(edge!.A, edge.B, edge.IsLine, edge.Mid)]))!;
        Assert.Equal(new KeptEdge(edge.A, edge.B, true, new Xyz(30, 0, 0)), Assert.Single(kept));      // its kind and middle kept
        Assert.Equal(new KeptEdge(edge.A, edge.B), Assert.Single(StreetEdges.Parse(StreetEdges.Format([(edge.A, edge.B)]))!));   // an older mark still reads
        Assert.Equal(0, edge.A.Y + edge.B.Y);
        Assert.Equal(60, Math.Abs(edge.A.X - edge.B.X));
        Assert.Contains("corner", StreetEdges.Nearest(line, new Xyz(0, 0, 0)).Why, StringComparison.Ordinal);
        // review round 1: a click just past the corner, nearer the side edge, or on the street edge within 2 ft of the
        // corner, could keep either edge: refused (the old 0.01 ft band kept the side edge and the street edge)
        Assert.Contains("corner", StreetEdges.Nearest(line, new Xyz(0.05, 0.3, 0)).Why, StringComparison.Ordinal);
        Assert.Contains("corner", StreetEdges.Nearest(line, new Xyz(1.5, 0, 0)).Why, StringComparison.Ordinal);
        Assert.Contains("corner", StreetEdges.Nearest(line, new Xyz(58.7, 0.1, 0)).Why, StringComparison.Ordinal);
        Assert.Equal(edge, StreetEdges.Nearest(line, new Xyz(3, 0, 0)).Edge);                    // past the corner band
        // said back to the architect before it is kept
        Assert.Equal("the 60.0 ft lot edge from (0.0, 0.0) to (60.0, 0.0)", StreetEdges.Describe(edge, Transform3.Identity));
        Assert.Contains("wasn't on an edge", StreetEdges.Nearest(line, new Xyz(30, 60, 0)).Why, StringComparison.Ordinal);
        // a property line holding a curve with no ends (a full circle): its lot is never read, so no edge of it is
        // kept, even a click right on one of its straight edges
        var (none, noEnds) = StreetEdges.Nearest(line with { Unbound = 1 }, new Xyz(20, 0.2, 0));
        Assert.Null(none);
        Assert.Contains("a curve with no ends", noEnds, StringComparison.Ordinal);
    }

    /// <summary>Review round 2: a curved street edge is said by its length along the curve (47.1 ft), never its
    /// chord (40 ft), when it is confirmed and when the result names it.</summary>
    [Fact]
    public void A_curved_street_edge_is_said_by_its_length_along_the_curve()
    {
        // an arc from (0, 0) to (40, 0), 47.1 ft along, bulging south; the lot closed by three straight lines
        const double len = 47.1;
        double lo = 20.01, hi = 1000;                                      // the radius whose 47.1 ft arc spans a 40 ft chord
        for (var k = 0; k < 200; k++)
        {
            var mid = (lo + hi) / 2;
            if (2 * mid * Math.Sin(len / (2 * mid)) < 40) lo = mid; else hi = mid;
        }
        var r = (lo + hi) / 2;
        double half = len / (2 * r), h = r * Math.Cos(half);              // the centre (20, h), north of the chord
        Xyz At(double t)
        {
            var ang = -Math.PI / 2 - half + 2 * half * t;
            return new Xyz(20 + r * Math.Cos(ang), h + r * Math.Sin(ang), 0);
        }
        Assert.Equal(0, At(0).DistanceTo(new Xyz(0, 0, 0)), 9);
        Assert.Equal(0, At(1).DistanceTo(new Xyz(40, 0, 0)), 9);
        var arc = new LotCurve(new Xyz(0, 0, 0), new Xyz(40, 0, 0), false, len, At);
        var line = new LotLineElement("pl-arc", true,
            [arc, new LotCurve(new Xyz(40, 0, 0), new Xyz(40, 100, 0), true), new LotCurve(new Xyz(40, 100, 0), new Xyz(0, 100, 0), true),
             new LotCurve(new Xyz(0, 100, 0), new Xyz(0, 0, 0), true)]);
        var (edge, why) = StreetEdges.Nearest(line, At(0.5));
        Assert.Null(why);
        Assert.False(edge!.IsLine);
        Assert.Equal("the curved 47.1 ft lot edge from (0.0, 0.0) to (40.0, 0.0)", StreetEdges.Describe(edge, Transform3.Identity));
        // the result's words, from the lot's own points along the arc
        var lot = new JsonObject
        {
            ["edges"] = new JsonArray(new JsonObject
            {
                ["curved"] = true,
                ["points"] = new JsonArray(Enumerable.Range(0, 201).Select(k => At(k / 200.0)).Select(p => (JsonNode)new JsonArray(p.X, p.Y)).ToArray()),
            }),
        };
        // the arc as the mark keeps it: its ends, its kind and its middle (review round 4)
        var arcKept = Assert.Single(StreetEdges.Parse(StreetEdges.Format([new KeptEdge(edge.A, edge.B, edge.IsLine, edge.Mid)]))!);
        Assert.Equal(false, arcKept.IsLine);
        var match = StreetEdges.Match([arcKept], lot, Transform3.Identity);
        Assert.Equal("the curved 47.1 ft lot edge from (0.0, 0.0) to (40.0, 0.0)", match.Words);

        // review round 3: with no lot read, no length is said (the chord would contradict the 47.1 ft confirmed)
        Assert.Equal("the street edge from (0.0, 0.0) to (40.0, 0.0), not matched to a lot (none was read)",
                     StreetEdges.Match([arcKept], null, Transform3.Identity).Words);

        // review round 4: a lot bounded by the arc and its chord (two edges with the same ends, the chord run back from
        // (40, 0) to (0, 0)). The arc kept sends the arc, its own way round; the chord kept, the chord; never each other
        lot["edges"]!.AsArray().Add(new JsonObject { ["points"] = new JsonArray(new JsonArray(40.0, 0.0), new JsonArray(0.0, 0.0)) });
        match = StreetEdges.Match([arcKept], lot, Transform3.Identity);
        Assert.Equal("[[[0,0],[40,0]]]", Rounded(match.StreetLine!));
        Assert.Equal("the curved 47.1 ft lot edge from (0.0, 0.0) to (40.0, 0.0)", match.Words);
        var chordKept = new KeptEdge(new Xyz(0, 0, 0), new Xyz(40, 0, 0), true, new Xyz(20, 0, 0));
        match = StreetEdges.Match([chordKept], lot, Transform3.Identity);
        Assert.Equal("[[[40,0],[0,0]]]", Rounded(match.StreetLine!));
        Assert.Equal("the 40.0 ft lot edge from (40.0, 0.0) to (0.0, 0.0)", match.Words);
        // each test on its own: the kind, for an arc so flat its middle is within 0.25 ft of the chord's; the middle,
        // for two arcs on the same ends bulging either way
        JsonObject Curved(Func<double, Xyz> at) => new()
        {
            ["curved"] = true,
            ["points"] = new JsonArray(Enumerable.Range(0, 201).Select(k => at(k / 200.0)).Select(p => (JsonNode)new JsonArray(p.X, p.Y)).ToArray()),
        };
        var flat = new JsonObject { ["edges"] = new JsonArray(Curved(t => new Xyz(40 * t, -0.4 * t * (1 - t), 0)),
            new JsonObject { ["points"] = new JsonArray(new JsonArray(40.0, 0.0), new JsonArray(0.0, 0.0)) }) };
        Assert.Equal("[[[40,0],[0,0]]]", Rounded(StreetEdges.Match([chordKept], flat, Transform3.Identity).StreetLine!));
        var twoArcs = new JsonObject { ["edges"] = new JsonArray(Curved(At), Curved(t => At(t) with { Y = -At(t).Y })) };
        match = StreetEdges.Match([arcKept], twoArcs, Transform3.Identity);
        Assert.Equal(StreetRefusal.None, match.Reason);
        Assert.Equal(-1, Math.Sign(arcKept.Mid!.Value.Y));                                   // the arc kept bulges south
        // an older mark, its ends alone: which was meant can't be told, so nothing is sent, and its typed reason is
        // one the button asks a new pick for (never read from the words)
        var (both, why2) = StreetEdges.Match([(edge.A, edge.B)], lot, Transform3.Identity);
        Assert.Null(both);
        Assert.Contains("Check asks you to click the lot edge along the street again", why2, StringComparison.Ordinal);
        Assert.Equal(StreetRefusal.Ambiguous, StreetEdges.Match([(edge.A, edge.B)], lot, Transform3.Identity).Reason);
        var prepared = new ProjectPrepared(null, [why2!], null, [], null, StreetRefused: StreetRefusal.Ambiguous);
        Assert.True(StreetEdges.NeedsNewPick(prepared));
        Assert.True(StreetEdges.NeedsNewPick(prepared with { StreetRefused = StreetRefusal.NoLongerAnEdge }));
        Assert.False(StreetEdges.NeedsNewPick(prepared with { StreetRefused = StreetRefusal.None }));
    }

    /// <summary>A street line with each coordinate to a millionth of a foot (an arc's end a hair off 0 reads 0).</summary>
    private static string Rounded(JsonArray line) =>
        "[" + string.Join(",", line.Select(e => "[" + string.Join(",", e!.AsArray().Select(p =>
            "[" + string.Join(",", p!.AsArray().Select(v => (Math.Round(v!.GetValue<double>(), 6) + 0.0)
                .ToString(System.Globalization.CultureInfo.InvariantCulture))) + "]")) + "]")) + "]";

    /// <summary>Review round 2: every mark write goes through one helper; a Set Revit refuses throws naming the mark,
    /// and the street edge is never logged as kept.</summary>
    [Fact]
    public void A_street_edge_revit_wont_set_throws_naming_the_mark_and_logs_nothing()
    {
        var edge = new PickedEdge(new Xyz(0, 0, 0), new Xyz(60, 0, 0), true, 60);
        var log = new Dictionary<string, object?>();
        string? given = null;
        var e = Assert.Throws<InvalidOperationException>(() => StreetEdges.Keep([edge], t => { given = t; return false; }, log));
        Assert.StartsWith("Revit didn't set \"Gordium: Street edge\" to ", e.Message, StringComparison.Ordinal);
        Assert.Equal("0 0 60 0", given);
        Assert.False(log.ContainsKey("street_edge"));
        StreetEdges.Keep([edge], _ => true, log);
        Assert.Equal("0 0 60 0", log["street_edge"]);
        Assert.Throws<InvalidOperationException>(() => ProjectFacts.Write(Marks.Zone, "\"R-1b\"", () => false));
    }

    /// <summary>Review round 1: a request file's mark is set by the mark's own kind; another kind is refused naming
    /// the mark (it was set as text, or Revit's Set refused it unseen, and the check ran on a mark not meant).</summary>
    [Fact]
    public void A_request_files_mark_of_the_wrong_kind_is_refused_naming_the_mark()
    {
        Assert.Equal((1, null), ProjectFacts.RequestValue(Marks.LotSurveyed, JsonValue.Create(true)));
        Assert.Equal((0, null), ProjectFacts.RequestValue(Marks.CornerLot, JsonNode.Parse("false")));
        Assert.Equal((null, "R-1b"), ProjectFacts.RequestValue(Marks.Zone, JsonNode.Parse("\"R-1b\"")));
        Assert.Equal((3, null), ProjectFacts.RequestValue(Marks.Stories, JsonNode.Parse("3")));      // set as Revit's Integer
        foreach (var (m, v) in new (MarkDefinition, string)[] { (Marks.LotSurveyed, "\"yes\""), (Marks.LotSurveyed, "1"), (Marks.Zone, "true"),
                                                                 (Marks.Use, "null"), (Marks.ClearWidth, "3.0"),
                                                                 (Marks.Stories, "\"3\""), (Marks.Stories, "true"), (Marks.Stories, "3.5") })
        {
            var e = Assert.Throws<InvalidOperationException>(() => ProjectFacts.RequestValue(m, JsonNode.Parse(v)));
            Assert.StartsWith(m.Quoted + " is a ", e.Message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("1 2 3")]
    [InlineData("1 2 3 x")]
    [InlineData("1 2 1 2")]
    [InlineData("1 2 3 NaN")]
    [InlineData("1 2 3 4;")]
    public void Text_gordium_didnt_write_is_no_street_edge(string text) => Assert.Null(StreetEdges.Parse(text));

    [Fact]
    public void A_kept_edge_is_sent_as_the_lots_own_points_in_shared_coordinates()
    {
        var lot = JsonNode.Parse("""{"edges": [{"points": [[100, 200], [160, 200]]}, {"points": [[160, 200], [160, 320]]}]}""")!.AsObject();
        var toShared = Transform3.Translation(new Xyz(100, 200, 0));
        // kept reversed, a hair off: sent as the lot's own edge, its own way round
        var (line, why) = StreetEdges.Match([(new Xyz(60.004, 0, 0), new Xyz(0, 0.003, 0))], lot, toShared);
        Assert.Null(why);
        Assert.Equal("[[[100,200],[160,200]]]", line!.ToJsonString());
        Assert.NotNull(StreetEdges.Match([(new Xyz(60.02, 0, 0), new Xyz(0, 0, 0))], lot, toShared).Why);
    }
}
