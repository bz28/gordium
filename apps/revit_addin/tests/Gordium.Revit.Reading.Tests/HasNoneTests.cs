using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>What the house has none of, step 6 (docs/revit/revit_interior_reading_design.md, sections 2 and 4): the
/// architect's ticks on Project Information, read into the description only when ticked Yes, nothing of the kind is
/// drawn and nothing could hide one. Pinned on the hand-worked houses drawn as fake Revit records, one change at a
/// time: an unset tick is not stated (never No), a tick against what is drawn is never sent and is listed first, and
/// anything that could hide one holds it back.</summary>
public sealed class HasNoneTests
{
    private static readonly MarkValue Yes = new(true, 1);
    private static readonly MarkValue No = new(true, 0);
    private static readonly MarkValue Unset = new(false, 0);           // never set: Revit's AsInteger() gives 0

    private static NoneTick Tick(InteriorReadResult read, NoneKind kind) => read.Ticks.Single(t => t.Kind == kind);

    private static NoneKind Claim(string kind) => HasNone.Claims.Single(k => k.Kind == kind);

    [Fact]
    public void The_kinds_are_exactly_the_formats()
    {
        // the has_none kinds and the lists the measuring code reads, from its own tables (never retyped)
        var json = Env.RunCode(
            "import json; from model_measurement.interior import has_none as h; " +
            "print(json.dumps({'kinds': list(h.KINDS), 'listed': h.LISTED}))");
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(doc.RootElement.GetProperty("kinds").EnumerateArray().Select(e => e.GetString()), HasNone.Claims.Select(k => k.Kind));
        var listed = doc.RootElement.GetProperty("listed").EnumerateObject().Select(p => p.Value.GetString()).ToHashSet();
        Assert.All(HasNone.All.Where(k => k.IsList), k => Assert.Contains(k.Kind, listed));
        Assert.DoesNotContain("rooms", HasNone.All.Select(k => k.Kind));        // rooms: [] is a house not drawn, never none
        Assert.Equal(HasNone.All.Select(k => k.Mark), Marks.All.Where(m => m.Name.StartsWith("Gordium: This house has no", StringComparison.Ordinal)));
        Assert.All(HasNone.All, k => Assert.Equal([Marks.ProjectInformation], k.Mark.Categories));
    }

    [Fact]
    public void A_tick_sends_the_empty_list_only_when_yes()
    {
        // house 1: no stairs, no guards, ticked so by the drawing
        var house = FakeHouse.Draw("1_ranch_compliant");
        var read = InteriorReader.Read(house.Model());
        Assert.Empty(read.Interior["stairs"]!.AsArray());
        Assert.Empty(read.Interior["guards"]!.AsArray());
        Assert.Empty(read.StairsNotRead);
        foreach (var value in new[] { Unset, No })
        {
            house.ProjectMarks[Marks.NoStairs.Guid] = value;
            house.ProjectMarks[Marks.NoGuards.Guid] = value;
            read = InteriorReader.Read(house.Model());
            Assert.Null(read.Interior["stairs"]);                         // nothing found is never "none"
            Assert.Null(read.Interior["guards"]);
            Assert.False(Tick(read, HasNone.Stairs).Sent);
        }
        Assert.True(Tick(read, HasNone.Stairs).Ticked is false);           // No reads as No (and unset as null, below)
        house.ProjectMarks.Remove(Marks.NoStairs.Guid);                   // not on Project Information at all
        Assert.Null(InteriorReader.Read(house.Model()).Interior["stairs"]);
        Assert.Null(Tick(InteriorReader.Read(house.Model()), HasNone.Stairs).Ticked);
    }

    [Fact]
    public void A_tick_against_what_is_drawn_is_never_sent_and_is_listed_first()
    {
        // house 2 has a stair: ticked "no stairs", its stair isn't read either (the two disagree)
        var house = FakeHouse.Draw("2_two_story_small_window");
        house.ProjectMarks[Marks.NoStairs.Guid] = Yes;
        var read = InteriorReader.Read(house.Model());
        Assert.Null(read.Interior["stairs"]);
        Assert.Contains(read.StairsNotRead, w => w.StartsWith("Gordium: This house has no stairs is Yes, but stair", StringComparison.Ordinal));
        var list = MarkingList.Build(house.Model());
        Assert.Single(list.HasNoneConflicts);
        Assert.StartsWith("Conflict: Gordium: This house has no stairs is Yes, but stair", MarkingList.Text(list));
        Assert.Equal(MarkingListResult.NotAllMarked, list.Headline);
        Assert.Contains(list.HasNoneLines, l => l.StartsWith("Gordium: This house has no stairs: Yes, but it disagrees", StringComparison.Ordinal));

        // house 1 has doors: "no doors" ticked is a conflict, its doors not read
        house = FakeHouse.Draw("1_ranch_compliant");
        house.ProjectMarks[Marks.NoDoors.Guid] = Yes;
        read = InteriorReader.Read(house.Model());
        Assert.Null(read.Interior["doors"]);
        Assert.Equal(2, Tick(read, HasNone.Doors).Conflicts.Count);

        // house 4's loft guard is a railing on no stair
        house = FakeHouse.Draw("4_loft");
        house.ProjectMarks[Marks.NoGuards.Guid] = Yes;
        read = InteriorReader.Read(house.Model());
        Assert.Null(read.Interior["guards"]);
        Assert.Contains("is drawn on no stair (a guard)", Assert.Single(Tick(read, HasNone.Guards).Conflicts));

        // "these are all the stairs: No" says a stair isn't drawn as one: against "no stairs"
        house = FakeHouse.Draw("1_ranch_compliant");
        house.ProjectMarks[Marks.AllStairs.Guid] = No;
        read = InteriorReader.Read(house.Model());
        Assert.Null(read.Interior["stairs"]);
        Assert.Contains("These are all the stairs is No", Assert.Single(Tick(read, HasNone.Stairs).Conflicts));
        // "all the guards and handrails: No" likewise against "no guards"
        house = FakeHouse.Draw("1_ranch_compliant");
        house.ProjectMarks[Marks.AllGuards.Guid] = No;
        Assert.Null(InteriorReader.Read(house.Model()).Interior["guards"]);
    }

    public static TheoryData<string> Hiding() => ["closed workset", "unloaded link", "nested link", "coordination model",
                                                 "generic model", "multistory stair", "stairs not read", "inside not read"];

    [Theory]
    [MemberData(nameof(Hiding))]
    public void Anything_that_could_hide_one_holds_the_tick_back(string what)
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        var model = house.Model();
        switch (what)
        {
            case "closed workset": house.Worksets.Add(new WorksetRecord("w9", "Stair core", false)); break;
            case "unloaded link": house.Links.Add(new InteriorLink("l", "Core.rvt", false, null, 0, 0, false)); break;
            case "nested link": house.Links.Add(new InteriorLink("l", "Core.rvt", true, null, 0, 0, true)); break;
            case "coordination model": house.CoordinationModels = 1; break;
            case "generic model": house.StairCandidates.Add(new("gm", "OST_GenericModel", "Ladder", "an in-place family")); break;
            case "multistory stair": house.StairCandidates.Add(new("ms", "OST_MultistoryStairs", "Core", "a multistory stair")); break;
        }
        model = what switch
        {
            "stairs not read" => house.Model() with { Interior = house.Model().Interior! with { Stairs = null } },
            "inside not read" => house.Model() with { Interior = null },
            _ => house.Model(),
        };
        var read = InteriorReader.Read(model);
        Assert.Null(read.Interior["stairs"]);
        Assert.Null(read.Interior["guards"]);                              // the guards' blockers are the stairs' too
        var tick = Tick(read, HasNone.Stairs);
        Assert.True(tick.Ticked);
        Assert.NotEmpty(tick.Blockers);
        Assert.False(tick.Sent);
        Assert.All(read.StairsNotRead, w => Assert.StartsWith("Gordium: This house has no stairs is Yes, but isn't sent", w));
        if (what != "inside not read")                                   // then the list says it isn't checked yet
            Assert.Contains(MarkingList.Build(model).HasNoneLines, l => l.StartsWith("Gordium: This house has no stairs: Yes, but not read as none while", StringComparison.Ordinal));
    }

    [Fact]
    public void No_guards_needs_every_railing_on_a_stair_read_as_a_handrail()
    {
        // house 2: its handrail is a railing on its stair, read as a handrail beside a wall: "no guards" sent
        var house = FakeHouse.Draw("2_two_story_small_window");
        Assert.Empty(InteriorReader.Read(house.Model()).Interior["guards"]!.AsArray());
        // with the stairs not read, whether that railing is a handrail or a guard along the stair isn't known
        house.ProjectMarks.Remove(Marks.AllStairs.Guid);
        var read = InteriorReader.Read(house.Model());
        Assert.Null(read.Interior["guards"]);
        Assert.Contains(Tick(read, HasNone.Guards).Blockers, b => b.Contains("the stairs aren't read"));
    }

    [Fact]
    public void A_claim_is_sent_with_its_source_and_the_checker_takes_it()
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        house.ProjectMarks[Marks.NoRamps.Guid] = Yes;
        house.ProjectMarks[Marks.NoPatioCovers.Guid] = Yes;
        house.ProjectMarks[Marks.NoShipLadders.Guid] = No;                // No: no claim, never "none"
        var read = InteriorReader.Read(house.Model());
        var entries = read.Interior["has_none"]!.AsArray().Select(e => e!.AsObject()).ToList();
        Assert.Equal(["ramp", "patio_cover"], entries.Select(e => e["kind"]!.GetValue<string>()));
        Assert.Equal("ticked by the architect (Gordium: This house has no ramps: Yes, on Project Information); no Ramp elements in the model",
                     entries[0]["source"]!.GetValue<string>());
        Assert.Equal("ticked by the architect (Gordium: This house has no patio covers: Yes, on Project Information)",
                     entries[1]["source"]!.GetValue<string>());
        Assert.True(read.Evidence["has_none"]!["ramp"]!["sent"]!.GetValue<bool>());

        // the measuring code takes both: ramps none, every escape opening not into a patio cover
        var path = Path.Combine(Path.GetTempPath(), $"gordium_has_none_{Guid.NewGuid():N}.json");
        File.WriteAllText(path, read.Interior.ToJsonString());
        try
        {
            var got = JsonNode.Parse(Env.RunCode(
                "import json, sys; from model_measurement.interior import measure; m = measure(json.load(open(sys.argv[1]))); " +
                "print(json.dumps({'has_none': sorted(m['has_none']), 'ramp': m['parts']['ramp'], " +
                "'into': [p['measures'].get('opening_into_patio_cover') for p in m['parts']['emergency_escape_opening']]}))", path))!;
            Assert.Equal(["patio_cover", "ramp"], got["has_none"]!.AsArray().Select(n => n!.GetValue<string>()));
            Assert.Empty(got["ramp"]!.AsArray());
            Assert.All(got["into"]!.AsArray(), n => Assert.False(n!.GetValue<bool>()));
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>GOD-231: "Gordium: Not a stair" Yes says an element is no stair, never that it is no ramp or ladder, so it
    /// clears the stairs tick alone. A generic model "Ramp Box" marked so used to clear "no ramps" too: the claim was sent and
    /// the Building Code's ramp rules (1012) set aside as not applicable. Now the ramp, alternating tread device and ship's
    /// ladder ticks are held back, each saying why; an element its own geometry clears (too small to stand on) still clears
    /// every tick.</summary>
    [Fact]
    public void Not_a_stair_clears_the_stairs_tick_alone_never_the_ramp_or_ladder_ticks()
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        house.ProjectMarks[Marks.NoRamps.Guid] = Yes;
        house.ProjectMarks[Marks.NoAlternatingTreadDevices.Guid] = Yes;
        house.ProjectMarks[Marks.NoShipLadders.Guid] = Yes;
        var notAStair = new Dictionary<Guid, MarkValue> { [Marks.NotAStair.Guid] = Yes };
        house.StairCandidates.Add(new("gm-1", "OST_GenericModel", "Ramp Box", "an in-place family", InstanceMarks: notAStair));
        var read = InteriorReader.Read(house.Model());
        Assert.NotNull(read.Interior["stairs"]);                         // the stairs: cleared, as the mark says
        Assert.Empty(Tick(read, HasNone.Stairs).Blockers);
        Assert.Null(read.Interior["has_none"]);                          // no claim sent: nothing set aside on it
        Assert.Equal(["GenericModel \"Ramp Box\" is marked \"Gordium: Not a stair\" Yes, which says it isn't a stair, not that " +
                      "it isn't a ramp, so Gordium can't tell there's no ramp"], Tick(read, Claim("ramp")).Blockers);
        Assert.Equal(["GenericModel \"Ramp Box\" is marked \"Gordium: Not a stair\" Yes, which says it isn't a stair, not that " +
                      "it isn't an alternating tread device, so Gordium can't tell there's no alternating tread device"],
                     Tick(read, Claim("alternating_tread_device")).Blockers);
        Assert.Equal(["GenericModel \"Ramp Box\" is marked \"Gordium: Not a stair\" Yes, which says it isn't a stair, not that " +
                      "it isn't a ship's ladder, so Gordium can't tell there's no ship's ladder"], Tick(read, Claim("ships_ladder")).Blockers);

        // and the Setup form never offers "the model shows none" for a tick it would then hold back (skeptics of GOD-231:
        // every stair is sent beside a cleared element, so the worker reads no ramps): a reading is offered only where
        // its tick has no conflict or blocker, here the stairs' (ticks not read: none offered)
        var offered = new Dictionary<Guid, string>
        {
            [Marks.NoRamps.Guid] = "r", [Marks.NoAlternatingTreadDevices.Guid] = "a", [Marks.NoShipLadders.Guid] = "s", [Marks.NoStairs.Guid] = "x",
        };
        Assert.Equal([Marks.NoStairs.Guid], NoneReadings.Takeable(offered, read.Ticks).Keys);
        Assert.Empty(NoneReadings.Takeable(offered, null));
        var check = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "CheckProject.cs"));
        Assert.Contains("NoneReadings.Takeable(run.Model.NoneReadings, run.Prepared.Inside?.Ticks)", check, StringComparison.Ordinal);

        // several alike: one line, counted
        house.StairCandidates.Add(new("gm-2", "OST_GenericModel", "Ramp Box", "an in-place family", InstanceMarks: notAStair));
        Assert.Equal(["GenericModel \"Ramp Box\" x 2 are marked \"Gordium: Not a stair\" Yes, which says they aren't stairs, not " +
                      "that they aren't ramps, so Gordium can't tell there's no ramp"], Tick(InteriorReader.Read(house.Model()), Claim("ramp")).Blockers);

        // too small to stand on, by its own family: no stair, ramp or ladder, so every tick is sent beside it
        house.StairCandidates.Clear();
        var bracket = new FamilyEvidence("Bracket", "OneLevelBased", null, null, null, new Xyz(0.3, 0.4, 0.2));
        house.StairCandidates.Add(new("gm-3", "OST_GenericModel", "Bracket", "a loadable family", InstanceMarks: notAStair, Family: bracket));
        var small = InteriorReader.Read(house.Model());
        Assert.Equal(["ramp", "alternating_tread_device", "ships_ladder"],
                     small.Interior["has_none"]!.AsArray().Select(e => e!["kind"]!.GetValue<string>()));
        Assert.Equal(offered.Keys.Order(), NoneReadings.Takeable(offered, small.Ticks).Keys.Order());

        // nested in a window, or a grade marker: no stair, ramp or ladder either, so the mark sets nothing apart
        house.StairCandidates.Clear();
        var window = new RevitBox(new(10, 0, 3), new(13, 0.5, 8));
        house.StairCandidates.Add(new("muntin", "OST_GenericModel", "Muntin", "a loadable family", Box: new(new(11, 0.1, 4), new(12, 0.4, 7)),
                                      NestedIn: [new("w-1", "OST_Windows", window)], InstanceMarks: notAStair));
        house.StairCandidates.Add(new("spot", "OST_GenericModel", null, "a DirectShape", InstanceMarks: notAStair, GradeMarker: true));
        Assert.Equal(["ramp", "alternating_tread_device", "ships_ladder"],
                     InteriorReader.Read(house.Model()).Interior["has_none"]!.AsArray().Select(e => e!["kind"]!.GetValue<string>()));

        // named as something no one walks up, unmarked: the stairs tick asks to confirm it isn't a stair; a ramp or ladder
        // tick says that confirm settles the stairs, not it (cold review of #703: never a fix that can't work)
        house.StairCandidates.Clear();
        house.StairCandidates.Add(new("gm-d", "OST_GenericModel", "Smoke_Detector_2458", "a loadable family",
                                      Family: new("Smoke_Detector_2458", "OneLevelBasedHosted", "OST_Walls", null, null, new Xyz(10.0 / 12, 10.0 / 12, 2.76 / 12))));
        var named = InteriorReader.Read(house.Model());
        Assert.EndsWith(StairReader.SuggestionAsk, Assert.Single(StairReader.Blockers(house.Model())), StringComparison.Ordinal);
        foreach (var (kind, what) in new[] { ("ramp", "a ramp"), ("alternating_tread_device", "an alternating tread device"), ("ships_ladder", "a ship's ladder") })
        {
            var line = Assert.Single(Tick(named, Claim(kind)).Blockers);
            Assert.StartsWith("GenericModel \"Smoke_Detector_2458\" is named a detector, so it may be no stair, but a name never clears one: ", line, StringComparison.Ordinal);
            Assert.EndsWith("settles the stairs, not this tick: that says it isn't a stair, not that it isn't " + what +
                            ", so Gordium can't tell there's no " + what[(what.IndexOf(' ') + 1)..], line, StringComparison.Ordinal);
            Assert.DoesNotContain("until then", line, StringComparison.Ordinal);
        }
        house.StairCandidates.Add(new("gm-c", "OST_GenericModel", "Bosch_Cooktops_NGMP055UC", "a loadable family",
                                      Family: new("Bosch Cooktops NGMP055UC", "OneLevelBasedHosted", "OST_Walls", null, null, new Xyz(31.02 / 12, 21.26 / 12, 4.17 / 12))));
        var many = Assert.Single(Tick(InteriorReader.Read(house.Model()), Claim("ramp")).Blockers);
        Assert.StartsWith("2 GenericModel elements are named or classed", many, StringComparison.Ordinal);
        Assert.EndsWith("confirming they aren't stairs (Is this a stair? in the pane, or Gordium: Not a stair Yes) settles the " +
                        "stairs, not this tick: that says they aren't stairs, not that they aren't ramps, so Gordium can't tell there's no ramp",
                        many, StringComparison.Ordinal);
        Assert.EndsWith("not that they aren't ship's ladders, so Gordium can't tell there's no ship's ladder",
                        Assert.Single(Tick(InteriorReader.Read(house.Model()), Claim("ships_ladder")).Blockers), StringComparison.Ordinal);

        // the ramp tick unset: the marking list proposes it only where it would be taken (round 3 of #703: never beside
        // a line that holds it back), as the Setup form does; the stairs tick, clear of them all, is still proposed
        house.ProjectMarks.Remove(Marks.NoRamps.Guid);
        house.StairCandidates.Clear();
        house.StairCandidates.Add(new("gm-1", "OST_GenericModel", "Ramp Box", "an in-place family", InstanceMarks: notAStair));
        var rampLine = Assert.Single(MarkingList.Build(house.Model()).HasNoneLines, l => l.StartsWith(Marks.NoRamps.Name, StringComparison.Ordinal));
        Assert.DoesNotContain("tick Yes", rampLine, StringComparison.Ordinal);
        Assert.Contains("Gordium found no Ramp elements in the model, but doesn't suggest ticking Yes while 1 thing could hide one: GenericModel " +
                        "\"Ramp Box\" is marked \"Gordium: Not a stair\" Yes", rampLine, StringComparison.Ordinal);
        house.StairCandidates.Clear();
        Assert.Contains("tick Yes if the house has none", Assert.Single(MarkingList.Build(house.Model()).HasNoneLines,
                        l => l.StartsWith(Marks.NoRamps.Name, StringComparison.Ordinal)), StringComparison.Ordinal);

        // an in-place family, unmarked: on the ramp tick it says a ramp drawn so isn't read (not "every stair")
        house.StairCandidates.Add(new("gm-1", "OST_GenericModel", "Ramp Box", "an in-place family"));
        Assert.Contains("GenericModel \"Ramp Box\" is an in-place family: a ramp drawn this way isn't read, so Gordium can't tell there's no ramp",
                        Tick(InteriorReader.Read(house.Model()), Claim("ramp")).Blockers);
        Assert.Contains("GenericModel \"Ramp Box\" is an in-place family: an alternating tread device drawn this way isn't read, so " +
                        "Gordium can't tell there's no alternating tread device", Tick(InteriorReader.Read(house.Model()), Claim("alternating_tread_device")).Blockers);
        Assert.Contains("GenericModel \"Ramp Box\" is an in-place family: a ship's ladder drawn this way isn't read, so Gordium can't tell " +
                        "there's no ship's ladder", Tick(InteriorReader.Read(house.Model()), Claim("ships_ladder")).Blockers);
        Assert.Contains(StairReader.Blockers(house.Model()), l => l.EndsWith("can't tell every stair is read", StringComparison.Ordinal));
        house.ProjectMarks[Marks.NoRamps.Guid] = Yes;

        // blank or No on the mark: a blocker of the stairs' own, as before (never cleared)
        house.StairCandidates.Clear();
        house.StairCandidates.Add(new("gm-1", "OST_GenericModel", "Ramp Box", "an in-place family"));
        Assert.Null(InteriorReader.Read(house.Model()).Interior["has_none"]);
        Assert.DoesNotContain(Tick(InteriorReader.Read(house.Model()), Claim("ramp")).Blockers, b => b.Contains("Not a stair\" Yes", StringComparison.Ordinal));
    }

    [Fact]
    public void A_ramp_drawn_or_unread_holds_no_ramps_back()
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        house.ProjectMarks[Marks.NoRamps.Guid] = Yes;
        house.Ramps!.Add(new RampRecord("ramp-1", "Ramp 1:12"));
        var read = InteriorReader.Read(house.Model());
        Assert.Null(read.Interior["has_none"]);
        Assert.Equal(["ramp \"Ramp 1:12\" is drawn"], Tick(read, Claim("ramp")).Conflicts);
        Assert.Contains(MarkingList.Build(house.Model()).HasNoneConflicts, c => c.Contains("ramp \"Ramp 1:12\" is drawn"));

        house.Ramps[0] = house.Ramps[0] with { PhaseDemolished = FakeHouse.LastPhase };   // demolished by the last phase
        Assert.NotNull(InteriorReader.Read(house.Model()).Interior["has_none"]);

        house.Ramps = null;                                                 // the Revit layer couldn't list them
        Assert.Null(InteriorReader.Read(house.Model()).Interior["has_none"]);
        house.Ramps = [];
        house.Links.Add(new InteriorLink("l", "Site.rvt", true, null, 0, 0, false, Ramps: 1));
        Assert.Contains("holds 1 ramp(s)", Assert.Single(Tick(InteriorReader.Read(house.Model()), Claim("ramp")).Blockers));
    }

    /// <summary>GOD-233: a ramp family placed in Vertical Circulation ("Entrance Ramp", what the building checklist already
    /// reads as a ramp drawn) is a ramp drawn for "no ramps" too, as an element in Ramps is: listed with the Ramps (and
    /// counted in a link's), so the tick is never sent beside it, the Building Code's ramp rules never set aside, and no
    /// reading of none offered (NoneReadings.Takeable). The Revit layer is pinned by its words: its reading of the ramp
    /// family is the checklist's own (an elevator or lift named a ramp is neither).</summary>
    [Fact]
    public void A_ramp_family_in_vertical_circulation_is_a_ramp_drawn_for_no_ramps()
    {
        Assert.True(ChecklistFromModel.IsRampInstance(ChecklistFromModel.VerticalCirculation, "Entrance Ramp", "1:12"));
        Assert.False(ChecklistFromModel.IsRampInstance(ChecklistFromModel.VerticalCirculation, "Ramp Lift", "Platform lift"));
        Assert.False(ChecklistFromModel.IsRampInstance("OST_GenericModel", "Entrance Ramp", "1:12"));
        var revit = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "RevitInterior.cs"));
        Assert.Contains("ChecklistFromModel.IsRampInstance(ChecklistFromModel.VerticalCirculation, fi.Symbol?.Family?.Name, fi.Symbol?.Name)", revit, StringComparison.Ordinal);
        Assert.Contains("Models(doc, BuiltInCategory.OST_VerticalCirculation).OfType<FamilyInstance>()", revit, StringComparison.Ordinal);
        Assert.Contains("return [.. ramps, .. families];", revit, StringComparison.Ordinal);
        Assert.Contains("Count(BuiltInCategory.OST_Ramps) + (linked is null ? 0 : RampFamilies(linked).Count)", revit, StringComparison.Ordinal);

        // read so, it is a conflict: never sent, the rules not set aside, no reading of none offered
        var house = FakeHouse.Draw("1_ranch_compliant");
        house.ProjectMarks[Marks.NoRamps.Guid] = Yes;
        house.Ramps!.Add(new RampRecord("vc-1", "Entrance Ramp : 1:12"));
        var read = InteriorReader.Read(house.Model());
        Assert.Null(read.Interior["has_none"]);
        Assert.Equal(["ramp \"Entrance Ramp : 1:12\" is drawn"], Tick(read, Claim("ramp")).Conflicts);
        Assert.Empty(NoneReadings.Takeable(new Dictionary<Guid, string> { [Marks.NoRamps.Guid] = "r" }, read.Ticks));
    }

    /// <summary>Revit eval 2026-12-15 (U2): a room on a floor more than 4 ft below the door out (Europa's Basement Floor,
    /// 7'-4 1/2" down, no ground given) may stand below the ground: "no basements" isn't sent beside it, and the tick's
    /// why says so. The ranch as drawn (one floor) still sends it; a room only a step down does too.</summary>
    [Fact]
    public void No_basements_is_held_back_beside_a_floor_of_rooms_below_the_door_out()
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        house.ProjectMarks[Claim("basement").Mark.Guid] = Yes;
        Assert.Null(HasNone.BelowEntrance(house.Model()));
        Assert.True(Tick(InteriorReader.Read(house.Model()), Claim("basement")).Sent);
        var i = house.RoomIndex("living");
        var floor = house.Rooms[i].LevelElevation!.Value;
        house.Rooms[i] = house.Rooms[i] with { LevelElevation = floor - 0.9, Level = "Mercantile" };      // a step down
        Assert.Null(HasNone.BelowEntrance(house.Model()));
        house.Rooms[i] = house.Rooms[i] with { LevelElevation = floor - 7.375, Level = "Basement Floor" };
        var low = HasNone.BelowEntrance(house.Model());
        Assert.NotNull(low);
        // the ranch's doors aren't placed in their walls (no side faces drawn), so the description sends no door to the
        // outside: what the checker reads too (review of #487, F2), and it refuses the claim the same way
        Assert.Contains("level \"Basement Floor\" is more than 4 ft below other rooms' floors, and no door to the outside shows which floor is at the ground",
                        low, StringComparison.Ordinal);
        var tick = Tick(InteriorReader.Read(house.Model()), Claim("basement"));
        Assert.False(tick.Sent);
        Assert.Contains(low, tick.Blockers);
        Assert.Contains(low!, HasNone.NotUsed([tick], null)[Marks.NoBasements.Guid], StringComparison.Ordinal);
        // Revit eval of #491 (Europa): beside a room whose floor isn't read too, the floor below the door out leads, the
        // plainest reason, and the rest is counted, never listed (it was a page of rooms and areas, the floor last)
        var bed = house.MarkedIndex("bed1");
        var was = house.Marked[bed];
        house.Marked[bed] = was with { Placement = RoomPlacement.NotEnclosed };
        var both = Tick(InteriorReader.Read(house.Model()), Claim("basement"));
        Assert.Equal(2, both.Blockers.Count);
        Assert.Equal(low, both.Blockers[0]);
        Assert.Equal(low + "; and 1 more reason", HasNone.NotUsed([both], null)[Marks.NoBasements.Guid]);
        Assert.Equal("a; and 2 more reasons", HasNone.NotUsed([new NoneTick(Claim("basement"), true, ["a"], ["b", "c"], null)], null)[Marks.NoBasements.Guid]);
        house.Marked[bed] = was;
        // the other space claims aren't held back by it
        house.ProjectMarks[Claim("habitable_attic").Mark.Guid] = Yes;
        Assert.DoesNotContain(low, Tick(InteriorReader.Read(house.Model()), Claim("habitable_attic")).Blockers);
    }

    /// <summary>Review of #487 (F2): the add-in holds "no basements" back exactly where the checker refuses it, over
    /// what the description sends. The small commercial floor (FakeFloor: its doors placed in their walls, dE and dS2
    /// to the outside), "no basements" ticked.</summary>
    private static (FakeFloor Floor, Func<RevitModel> Model) BasementTicked()
    {
        var floor = new FakeFloor();
        return (floor, () => floor.Model() with
        {
            ProjectMarks = new Dictionary<Guid, MarkValue> { [Marks.NoBasements.Guid] = Yes },
        });
    }

    private static void Lift(FakeFloor floor, string room, double up, params string[] doors)
    {
        var i = floor.RoomIndex(room);
        floor.Rooms[i] = floor.Rooms[i] with { LevelElevation = floor.Rooms[i].LevelElevation + up, Level = "Level 2" };
        foreach (var d in doors)
        {
            var j = floor.OpeningIndex(d);
            floor.Openings[j] = floor.Openings[j] with { LevelElevation = floor.Openings[j].LevelElevation + up };
        }
    }

    [Fact]
    public void An_upstairs_door_into_a_space_with_no_room_holds_no_basements_back_no_more()
    {
        var (floor, model) = BasementTicked();
        Assert.Null(HasNone.BelowEntrance(model()));
        Assert.True(Tick(InteriorReader.Read(model()), Claim("basement")).Sent);
        // office A on a second floor 9 ft up, its door dA into a space with no Room (a closet, an attic, a stair hall):
        // a Room on one side only, but the description doesn't send it as a door to the outside (the corridor's floor
        // is drawn beyond it), so it isn't one; the floors below are the way in, nothing is below them
        Lift(floor, "A", 9, "dA");
        var i = floor.OpeningIndex("dA");
        floor.Openings[i] = floor.Openings[i] with { ToRoom = null };
        var read = InteriorReader.Read(model());
        Assert.DoesNotContain(RouteReader.Outside, FakeFloor.Part(read, "doors", "dA")!["sides"]?.AsArray().Select(x => x!.GetValue<string>()) ?? Enumerable.Empty<string>());
        Assert.Null(HasNone.BelowEntrance(model()));
        Assert.True(Tick(read, Claim("basement")).Sent);
    }

    [Fact]
    public void An_upstairs_door_out_leaves_the_ground_floor_alone()
    {
        var (floor, model) = BasementTicked();
        // the stair room and its door out dS2 on a floor 10 ft up (a balcony, a deck, a second unit's door at the top of
        // an exterior stair): the lowest door out (dE, the lobby's) is the way in, the ground floor isn't below it
        Lift(floor, "S", 10, "dS2");
        var read = InteriorReader.Read(model());
        Assert.Contains(RouteReader.Outside, FakeFloor.Part(read, "doors", "dS2")!["sides"]!.AsArray().Select(x => x!.GetValue<string>()));
        Assert.Null(HasNone.BelowEntrance(model()));
        Assert.True(Tick(read, Claim("basement")).Sent);
        // a floor of rooms more than 4 ft below the lowest door out is still held back
        var b = floor.RoomIndex("B");
        floor.Rooms[b] = floor.Rooms[b] with { LevelElevation = floor.Rooms[b].LevelElevation - 7.375, Level = "Basement Floor" };
        var low = HasNone.BelowEntrance(model());
        Assert.Contains("level \"Basement Floor\" is 7'-4 1/2\" below a door to the outside", low, StringComparison.Ordinal);
        Assert.False(Tick(InteriorReader.Read(model()), Claim("basement")).Sent);
    }

    [Fact]
    public void A_demolished_room_below_holds_no_basements_back_no_more()
    {
        var (floor, model) = BasementTicked();
        // office B 7'-4 1/2" down, but demolished by the phase checked: not a room of the design the description sends
        var b = floor.RoomIndex("B");
        floor.Rooms[b] = floor.Rooms[b] with { LevelElevation = floor.Rooms[b].LevelElevation - 7.375, Level = "Basement Floor" };
        Assert.NotNull(HasNone.BelowEntrance(model()));                    // in the design: held back
        var m = floor.MarkedIndex("B");
        floor.Marked[m] = floor.Marked[m] with { PhaseDemolished = FakeFloor.Phase };
        Assert.Null(FakeFloor.Part(InteriorReader.Read(model()), "rooms", "B"));
        Assert.Null(HasNone.BelowEntrance(model()));
        Assert.True(Tick(InteriorReader.Read(model()), Claim("basement")).Sent);
    }

    [Fact]
    public void A_space_claim_needs_every_room_read()
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        foreach (var k in new[] { "basement", "habitable_attic", "sleeping_loft" })
            house.ProjectMarks[Claim(k).Mark.Guid] = Yes;
        Assert.Equal(3, InteriorReader.Read(house.Model()).Interior["has_none"]!.AsArray().Count);
        var i = house.MarkedIndex("living");
        house.Marked[i] = house.Marked[i] with { Placement = RoomPlacement.NotEnclosed };   // a room whose floor isn't read
        var read = InteriorReader.Read(house.Model());
        Assert.Null(read.Interior["has_none"]);
        Assert.Contains("the Room isn't enclosed", Assert.Single(Tick(read, Claim("basement")).Blockers));
        // an unplaced Room (in a schedule only) may still be the basement, attic or loft: the claim waits, as before
        // (review round 1 of the unplaced Rooms PR), though the other rooms are read now
        house.Marked[i] = house.Marked[i] with { Placement = RoomPlacement.Unplaced };
        read = InteriorReader.Read(house.Model());
        Assert.Null(read.Interior["has_none"]);
        Assert.NotNull(read.Interior["rooms"]);
        Assert.Contains("isn't placed (in a schedule only)", Assert.Single(Tick(read, Claim("basement")).Blockers));
        house.Marked[i] = house.Marked[i] with { Placement = RoomPlacement.NotEnclosed };
        // a patio cover isn't a room: only what could hide anything holds it back
        house.ProjectMarks[Marks.NoPatioCovers.Guid] = Yes;
        Assert.Equal("patio_cover", Assert.Single(InteriorReader.Read(house.Model()).Interior["has_none"]!.AsArray())!["kind"]!.GetValue<string>());
    }

    [Fact]
    public void The_marking_list_says_each_tick_and_proposes_only()
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        var list = MarkingList.Build(house.Model());
        Assert.Empty(list.HasNoneConflicts);
        Assert.Equal(HasNone.All.Count, list.HasNoneLines.Count);
        Assert.Equal("Gordium: This house has no stairs: Yes (on Project Information): read as a house with none.", list.HasNoneLines[0]);
        Assert.Equal("Gordium: This house has no ramps: not set on Project Information: not stated, never read as none. Gordium found " +
                     "no Ramp elements in the model: tick Yes if the house has none (Gordium never ticks it for you).",
                     list.HasNoneLines.Single(l => l.StartsWith("Gordium: This house has no ramps", StringComparison.Ordinal)));
        Assert.Equal("Gordium: This house has no basements: not set on Project Information: not stated, never read as none.",
                     list.HasNoneLines.Single(l => l.StartsWith("Gordium: This house has no basements", StringComparison.Ordinal)));
        house.ProjectMarks[Marks.NoBasements.Guid] = No;
        Assert.Contains("Gordium: This house has no basements: No (on Project Information): not stated as none, so the rules for basements need review.",
                        MarkingList.Build(house.Model()).HasNoneLines);
        Assert.Contains("Gordium: This house has no", MarkingList.Text(list));
        // the proposal is shown, never sent
        Assert.Null(InteriorReader.Read(house.Model()).Interior["has_none"]);
    }

    [Fact]
    public void A_list_ticked_no_says_read_as_drawn_only_when_that_kind_is_read()
    {
        // review round 1: house 1, "no stairs" No and "these are all the stairs" not set: no stair is read at all
        var house = FakeHouse.Draw("1_ranch_compliant");
        house.ProjectMarks[Marks.NoStairs.Guid] = No;
        house.ProjectMarks.Remove(Marks.AllStairs.Guid);
        var line = MarkingList.Build(house.Model()).HasNoneLines[0];
        Assert.DoesNotContain("read as drawn", line);
        Assert.StartsWith("Gordium: This house has no stairs: No (on Project Information): not stated as none, so no stairs are " +
                          "read for egress (Gordium: These are all the stairs is not set", line);
        // house 2 with its stair read: "read as drawn" is true
        house = FakeHouse.Draw("2_two_story_small_window");
        house.ProjectMarks[Marks.NoStairs.Guid] = No;
        Assert.EndsWith("the stairs are read as drawn.", MarkingList.Build(house.Model()).HasNoneLines[0]);
    }

    [Fact]
    public void A_list_ticked_no_names_every_reason_that_kind_is_not_read()
    {
        // review round 2: the reasons were cut to 3 without a word; the architect fixing those 3 would think the guards read
        var house = FakeHouse.Draw("4_loft");
        house.ProjectMarks[Marks.NoGuards.Guid] = No;
        house.ProjectMarks.Remove(Marks.AllGuards.Guid);
        house.ProjectMarks.Remove(Marks.AllStairs.Guid);
        house.Worksets.Add(new WorksetRecord("w9", "Stair core", false));
        house.CoordinationModels = 1;
        var model = house.Model();
        var reasons = InteriorReader.Read(model).GuardsNotRead;
        Assert.True(reasons.Count > 3, $"the house must give more than 3 reasons, gave {reasons.Count}");
        var line = MarkingList.Build(model).HasNoneLines.Single(l => l.StartsWith("Gordium: This house has no guards", StringComparison.Ordinal));
        Assert.All(reasons, r => Assert.Contains(r, line));
    }

    [Fact]
    public void The_add_in_builds_the_marking_list_from_the_model_with_its_inside_read()
    {
        // review round 1: built from the marks alone, every Yes tick read "the model's inside wasn't read", no conflict
        // was listed and no proposal shown. The command builds it from RevitInterior.Model (the reader's own model)
        var command = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "RevitMarks.cs"));
        Assert.Contains("var model = RevitInterior.Model(doc);", command);    // read once: the list and the log's ids
        Assert.Contains("MarkingList.Build(model, plan, clearWriteFailed: failed)", command);   // (and a failed clear-opening write)
        Assert.DoesNotContain("MarkingList.Build(RevitMarks.Model(doc)", command);
        // and through that model a conflict is listed first (the Reading-layer seam the command calls)
        var house = FakeHouse.Draw("2_two_story_small_window");
        house.ProjectMarks[Marks.NoStairs.Guid] = Yes;
        Assert.StartsWith("Conflict: ", MarkingList.Text(MarkingList.Build(house.Model())));
        // without the inside read (any other caller), a tick isn't called held back: it says it isn't checked yet
        var bare = MarkingList.Build(house.Model() with { Interior = null });
        Assert.Empty(bare.HasNoneConflicts);
        Assert.Equal("Gordium: This house has no stairs: Yes on Project Information (not yet checked against the model: Project " +
                     "details checks it, reading the model's inside).", bare.HasNoneLines[0]);
        Assert.All(bare.HasNoneLines, l => Assert.DoesNotContain("wasn't read", l));
    }
}
