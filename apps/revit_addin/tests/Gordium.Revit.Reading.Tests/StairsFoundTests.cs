using System.Text.Json.Nodes;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>
/// The stairs found (2026-12-08, the live eval on real permit models: no model's stairs were read, every one for want of
/// the architect's tick "these are all the stairs", or beside a shelf, a dispenser or a smoke detector in Generic
/// Models). Revit's own stairs are read flight by flight without the tick (<c>stairs_found</c>), each measured as any;
/// the list of the building's stairs (<c>stairs</c>) is still sent only on the tick with nothing that could hide one, so
/// no rule over every stair passes and nothing reads "no stairs" (never a false pass). Guards stay unread.
/// </summary>
public sealed class StairsFoundTests
{
    private const string Two = "2_two_story_small_window";

    [Fact]
    public void Without_the_tick_the_stairs_drawn_are_read_as_found_never_as_all()
    {
        var ticked = InteriorReader.Read(FakeHouse.Draw(Two).Model());
        var house = FakeHouse.Draw(Two);
        house.ProjectMarks.Remove(Marks.AllStairs.Guid);
        var read = InteriorReader.Read(house.Model());
        Assert.Null(read.Interior["stairs"]);                                     // never the building's stairs
        var found = read.Interior["stairs_found"]!.AsArray();
        // each flight exactly as read with the tick (the same reading, only not known to be all)
        Assert.Equal(ticked.Interior["stairs"]!.ToJsonString(), found.ToJsonString());
        Assert.Equal(1, read.StairsFound);
        var why = Assert.Single(read.StairsNotRead);
        Assert.StartsWith("Gordium: These are all the stairs is not set on Project Information", why, StringComparison.Ordinal);
        Assert.Equal(why, Assert.Single(read.Interior["stairs_not_complete"]!.AsArray())!.GetValue<string>());
        // guards stay on their own tick and the stairs read as all (a railing along a stair found may be one)
        Assert.Null(read.Interior["guards"]);
        Assert.Contains("1 flight found and read, but not known to be every stair", ResultText.InsideWords(read), StringComparison.Ordinal);
    }

    [Fact]
    public void Beside_something_that_may_be_a_stair_the_stairs_drawn_are_found_only()
    {
        var house = FakeHouse.Draw(Two);
        house.StairCandidates.Add(new("gm", "OST_GenericModel", "Shelving", "a loadable family"));
        var read = InteriorReader.Read(house.Model());
        Assert.Null(read.Interior["stairs"]);
        Assert.Single(read.Interior["stairs_found"]!.AsArray());
        Assert.Contains(read.Interior["stairs_not_complete"]!.AsArray(), w => w!.GetValue<string>().Contains("\"Shelving\"", StringComparison.Ordinal));
    }

    [Fact]
    public void With_the_tick_and_nothing_hiding_one_the_stairs_are_all_as_before()
    {
        var read = InteriorReader.Read(FakeHouse.Draw(Two).Model());
        Assert.NotNull(read.Interior["stairs"]);
        Assert.Null(read.Interior["stairs_found"]);
        Assert.Null(read.Interior["stairs_not_complete"]);
        Assert.Equal(0, read.StairsFound);
    }

    [Fact]
    public void No_stair_drawn_sends_nothing_found_never_none()
    {
        var house = FakeHouse.Draw("1_ranch_compliant");
        house.ProjectMarks.Remove(Marks.AllStairs.Guid);
        house.ProjectMarks.Remove(Marks.NoStairs.Guid);                          // not stated as none: nothing drawn
        var read = InteriorReader.Read(house.Model());
        Assert.Null(read.Interior["stairs"]);
        Assert.Null(read.Interior["stairs_found"]);                              // never stairs_found: []
        // review of #572: the reasons are sent all the same, so no "none" of a ramp or a device is taken beside them
        Assert.Equal(read.StairsNotRead, read.Interior["stairs_not_complete"]!.AsArray().Select(w => w!.GetValue<string>()));
        // the stairs not readable at all: nothing found is sent, the reasons are
        var unread = FakeHouse.Draw(Two);
        unread.ProjectMarks.Remove(Marks.AllStairs.Guid);
        var model = unread.Model();
        var none = InteriorReader.Read(model with { Interior = model.Interior! with { Stairs = null } });
        Assert.Null(none.Interior["stairs_found"]);
        Assert.NotEmpty(none.Interior["stairs_not_complete"]!.AsArray());
        // every stair stated drawn and none is (These are all the stairs Yes, no stair): nothing unread, no reason sent,
        // so the architect's "no ramps" stays taken (review round 2 of the #572 fix)
        var flat = FakeHouse.Draw("1_ranch_compliant");
        flat.ProjectMarks.Remove(Marks.NoStairs.Guid);
        flat.ProjectMarks[Marks.AllStairs.Guid] = new(true, 1);
        var allNone = InteriorReader.Read(flat.Model());
        Assert.Null(allNone.Interior["stairs"]);
        Assert.Null(allNone.Interior["stairs_not_complete"]);
    }

    [Fact]
    public void Stated_none_beside_a_stair_drawn_sends_nothing_found()
    {
        // "This house has no stairs" Yes with a stair drawn: the two disagree, so neither is taken (as before)
        var house = FakeHouse.Draw(Two);
        house.ProjectMarks[Marks.NoStairs.Guid] = new(true, 1);
        var read = InteriorReader.Read(house.Model());
        Assert.Null(read.Interior["stairs"]);
        Assert.Null(read.Interior["stairs_found"]);
    }

    // ---- what a generic family's own family says (the live eval's real permit models, 2026-12-08) -----------------

    private static StairCandidate Generic(string name, FamilyEvidence family, string kind = "a loadable family",
                                         string category = "OST_GenericModel") =>
        new("gm-" + name, category, name, kind, Family: family);

    private static FamilyEvidence Fam(string family, double xIn, double yIn, double zIn, string? omni = null, bool nothingSolid = false) =>
        new(family, "OneLevelBasedHosted", "OST_Walls", omni, null, nothingSolid ? null : new Xyz(xIn / 12, yIn / 12, zIn / 12), nothingSolid);

    [Theory]
    // only what its own geometry shows clears it: too small to stand on, or nothing solid (ST-16: never its name)
    [InlineData("Bracket_1123", 4, 5.5, 3, false, "it is 4 by 5.5 by 3 in, too small to stand on")]
    [InlineData("Arched", 0, 0, 0, true, "nothing in it is solid")]
    // a fixture's name in a family its geometry clears anyway: cleared by the geometry, never asked
    [InlineData("Smoke_Detector_Tiny", 5, 5, 2, false, "it is 5 by 5 by 2 in, too small to stand on")]
    public void A_generic_family_its_own_geometry_shows_is_no_stair_is_cleared_and_says_why(
        string family, double x, double y, double z, bool nothingSolid, string why)
    {
        var c = Generic(family, Fam(family, x, y, z, null, nothingSolid));
        Assert.Contains(why, StairReader.NotAStairByItsFamily(c), StringComparison.Ordinal);
        Assert.Null(StairReader.NameSays(c));                                    // cleared, so never asked as well
        // with the tick and nothing else: the stairs are all read, and the clearing is listed, traceable
        var house = FakeHouse.Draw(Two);
        house.StairCandidates.Add(c);
        var read = InteriorReader.Read(house.Model());
        Assert.NotNull(read.Interior["stairs"]);
        Assert.Contains(read.NotAStair, l => l.StartsWith("Not a stair (its family): GenericModel", StringComparison.Ordinal) && l.Contains(why, StringComparison.Ordinal));
        Assert.Empty(read.NotAStairSuggested);
    }

    [Theory]
    // each as the Revit layer read it in a real permit model (the live eval, 2026-12-08), big enough to stand on: its
    // name or OmniClass only suggests it is no stair, so it still keeps the stairs from being all until the architect
    // confirms (ST-16, Ben 2026-12-17: a name never silently takes anything out of checking)
    [InlineData("Bobrick_Toilet_Paper_Dispenser_B-2888_748", 6.06, 6, 11, null, "named a dispenser")]
    [InlineData("Trench_Drain_3936", 24, 5, 4, null, "named a drain")]
    [InlineData("Shower_and_Eyewash_Science_Lab_8958", 16.19, 41.22, 92.33, null, "named an eyewash")]
    [InlineData("Glass_block_window_6063", 32.02, 9.5, 32.02, null, "named a window")]
    [InlineData("Global_Industries-Industrial_Shelving_10022", 36, 18, 65, null, "named shelving")]
    [InlineData("Cast_Iron_Radiator_8182", 41.62, 9.62, 36.81, null, "named a radiator")]
    [InlineData("umbrella", 89.58, 89.58, 99.68, null, "named an umbrella")]
    [InlineData("Grab_Bar_-_L-Shaped_Piece_3355", 33, 29, 1.95, null, "named a grab bar")]
    [InlineData("Smoke_Detector_2458", 10, 10, 2.76, null, "named a detector")]
    [InlineData("Bosch Cooktops NGMP055UC", 31.02, 21.26, 4.17, null, "named a cooktop")]
    [InlineData("Canopy_Range_Hood_2309", 36, 19.25, 31.5, null, "named a hood")]
    [InlineData("Wall_Shelf_Unit", 48, 12, 40, null, "named a shelf")]
    [InlineData("Cased", 41.5, 6, 87, "23.30.10.00", "classed a door (OmniClass 23.30.10.00)")]
    [InlineData("Fixed_Unit", 36, 6, 48, "23.30.20.17", "classed a window (OmniClass 23.30.20.17)")]
    public void A_generic_family_only_its_name_says_is_no_stair_is_never_cleared_by_it_but_asked(
        string family, double x, double y, double z, string? omni, string says)
    {
        var c = Generic(family, Fam(family, x, y, z, omni));
        Assert.Null(StairReader.NotAStairByItsFamily(c));                        // never cleared by its name
        Assert.Equal(says, StairReader.NameSays(c));                             // only suggested
        // with the tick: the stairs are found only, never all (their rules need review), the element named as a blocker
        // with what its name suggests, and asked of in the pane, "not a stair" pre-filled
        var house = FakeHouse.Draw(Two);
        house.StairCandidates.Add(c);
        var read = InteriorReader.Read(house.Model());
        Assert.Null(read.Interior["stairs"]);
        Assert.NotNull(read.Interior["stairs_found"]);
        var line = Assert.Single(StairReader.Blockers(house.Model()));
        Assert.Contains($"is {says}, so it may be no stair, but a name never clears one", line, StringComparison.Ordinal);
        Assert.Contains(line, read.Interior["stairs_not_complete"]!.AsArray().Select(n => n!.GetValue<string>()));
        Assert.DoesNotContain(read.NotAStair, l => l.Contains(family, StringComparison.Ordinal));
        var asked = Assert.Single(read.NotAStairSuggested);
        Assert.Equal((c.UniqueId, says), (asked.Id, asked.Says));
        // the "this house has no stairs" tick can't be sent beside it either (a stair could be hiding in it)
        Assert.Contains(HasNone.Read(house.Model(), HasNone.Stairs).Blockers, w => w.Contains(says, StringComparison.Ordinal));
        // the architect's confirm (Gordium: Not a stair Yes, what the pane writes): cleared, listed as theirs, the stairs all
        house.StairCandidates[^1] = c with { InstanceMarks = new Dictionary<Guid, MarkValue> { [Marks.NotAStair.Guid] = new(true, 1) } };
        var confirmed = InteriorReader.Read(house.Model());
        Assert.NotNull(confirmed.Interior["stairs"]);
        Assert.Empty(confirmed.NotAStairSuggested);
        Assert.Contains(confirmed.NotAStair, l => l.StartsWith("Not a stair (architect): GenericModel", StringComparison.Ordinal));
        // a No, or the mark left blank: never cleared
        house.StairCandidates[^1] = c with { InstanceMarks = new Dictionary<Guid, MarkValue> { [Marks.NotAStair.Guid] = new(true, 0) } };
        Assert.Null(InteriorReader.Read(house.Model()).Interior["stairs"]);
    }

    [Theory]
    // never cleared nor suggested: a name of something walked up, an in-place family or a DirectShape (a stair modelled
    // by hand), a railing or stair category, a family with no evidence read, or one big enough with an unknown name;
    // a loadable family in Generic Models named shelving: suggested only, never cleared
    [InlineData("Stair_window", "a loadable family", "OST_GenericModel", false)]
    [InlineData("Step_shelf", "a loadable family", "OST_GenericModel", false)]
    [InlineData("Shelving", "an in-place family", "OST_GenericModel", false)]
    [InlineData("Shelving", "a DirectShape", "OST_GenericModel", false)]
    [InlineData("Shelving", "an in-place family", "OST_StairsRailing", false)]
    [InlineData("Shelving", "a loadable family", "OST_GenericModel", true)]
    [InlineData("36\" x 84\"", "a loadable family", "OST_GenericModel", false)]
    public void Anything_that_may_be_walked_up_is_never_cleared_by_its_family(string name, string kind, string category, bool suggested)
    {
        var c = Generic(name, Fam(name, 36, 18, 65), kind, category);
        Assert.Null(StairReader.NotAStairByItsFamily(c));                        // big enough to stand on: never cleared
        Assert.Equal(suggested, StairReader.NameSays(c) is not null);
        // no family evidence read at all (an element that isn't a family instance): never cleared, never suggested
        Assert.Null(StairReader.NotAStairByItsFamily(c with { Family = null }));
        Assert.Null(StairReader.NameSays(c with { Family = null }));
        // its size not read (Revit refused its geometry): not "too small"
        Assert.Null(StairReader.NotAStairByItsFamily(Generic("Box", new FamilyEvidence("Box", null, null, null, null, null))));
        // 6 in across one way, 4 the other: wide enough for a foot along one, so not too small; nor a loose block of an
        // alternating tread device's tread, 8 by 11 in (review round 2: 12 in cleared it)
        Assert.Null(StairReader.NotAStairByItsFamily(Generic("Box", Fam("Box", 6, 4, 7))));
        Assert.Null(StairReader.NotAStairByItsFamily(Generic("Block", Fam("Block", 8, 11, 2))));
        // a pull-down attic stair named an opening: never cleared nor suggested (review round 2)
        var attic = Generic("Attic Access Opening", Fam("Attic_Access_Opening", 30, 54, 8));
        Assert.Null(StairReader.NotAStairByItsFamily(attic));
        Assert.Null(StairReader.NameSays(attic));
        // a stair inside a structure named a fixture: never cleared nor suggested by the name (review round 3)
        foreach (var n in new[] { "Multi-Tier Shelving", "Wide Span Shelving Mezzanine", "Catwalk Shelving", "Shelving Mezz",
                                  "Gallery Shelving", "Spiral Shelving", "Rung Shelving", "Climbing Shelving", "Balcony Shelving", "Bridge Shelving" })
        {
            Assert.Null(StairReader.NotAStairByItsFamily(Generic(n, Fam(n, 36, 18, 65))));
            Assert.Null(StairReader.NameSays(Generic(n, Fam(n, 36, 18, 65))));
        }
        // 5 by 1.5 in in its own X and Y, 30 in along its own Z: a tread on a wall's face, never too small (round 3)
        Assert.Null(StairReader.NotAStairByItsFamily(Generic("Wall plank", Fam("Wall_Plank", 5, 1.5, 30))));
    }

    [Fact]
    public void A_real_stair_whose_name_holds_a_fixture_word_is_never_dropped()
    {
        // ST-16: a stair drawn as a Generic Model family whose name happens to hold a fixture word (a library stair kit
        // named for its shelving, a stair under a range hood's vendor name, a door-classed stair kit) stays a blocker:
        // the stairs found are never sent as all, so no rule over every stair passes on them
        foreach (var (name, omni) in new[] { ("Library_Shelving_Kit_4410", (string?)null), ("Shelf_Library_Unit", null),
                                             ("Hood_Industries_Model_88", null), ("Drain_Co_Assembly_12", null),
                                             ("Steel_Assembly_Kit", "23.30.10.00"), ("Opening_Assembly", null) })
        {
            var house = FakeHouse.Draw(Two);
            house.StairCandidates.Add(Generic(name, Fam(name, 42, 120, 108, omni)));
            var read = InteriorReader.Read(house.Model());
            Assert.Null(read.Interior["stairs"]);
            Assert.NotNull(read.Interior["stairs_not_complete"]);
            Assert.Single(StairReader.Blockers(house.Model()));
            Assert.Empty(read.NotAStair);                                        // nothing cleared on its name
        }
    }

    [Fact]
    public void An_element_the_architect_marked_no_is_never_suggested_no_stair_again()
    {
        // review round 1: Gordium: Not a stair No is the architect's "it may be a stair": never pre-ticked "not a stair"
        // to be overwritten by one click, still a blocker (the plain kind), its stairs found only
        foreach (var name in new[] { "Canopy_Range_Hood_2309", "Trench_Drain_3936" })
        {
            var c = Generic(name, Fam(name, 36, 19.25, 31.5)) with
            {
                InstanceMarks = new Dictionary<Guid, MarkValue> { [Marks.NotAStair.Guid] = new(true, 0) },
            };
            Assert.NotNull(StairReader.NameSays(c));                             // its name still says so
            Assert.Null(StairReader.Suggested(c));                               // but it isn't asked again
            var house = FakeHouse.Draw(Two);
            house.StairCandidates.Add(c);
            var read = InteriorReader.Read(house.Model());
            Assert.Empty(read.NotAStairSuggested);
            Assert.Null(read.Interior["stairs"]);
            var line = Assert.Single(StairReader.Blockers(house.Model()));
            Assert.Contains("is a loadable family: a stair or its railing drawn this way isn't read", line, StringComparison.Ordinal);
            // blank: asked
            house.StairCandidates[^1] = c with { InstanceMarks = null };
            Assert.Single(InteriorReader.Read(house.Model()).NotAStairSuggested);
        }
    }

    [Fact]
    public void Fixtures_named_so_keep_the_stairs_from_being_all_until_the_architect_confirms()
    {
        // the live eval's Rhode Island pattern: the stairs ticked, only fixtures in Generic Models beside them. Before ST-16
        // their names cleared them; now each is asked, one line per category naming each type and what its name says
        var house = FakeHouse.Draw(Two);
        house.StairCandidates.Add(Generic("Smoke_Detector_2458", Fam("Smoke_Detector_2458", 10, 10, 2.76)));
        house.StairCandidates.Add(Generic("Bosch_Cooktops_NGMP055UC", Fam("Bosch Cooktops NGMP055UC", 31.02, 21.26, 4.17)));
        var read = InteriorReader.Read(house.Model());
        Assert.Null(read.Interior["stairs"]);
        Assert.NotNull(read.Interior["stairs_found"]);
        var line = Assert.Single(StairReader.Blockers(house.Model()));
        Assert.StartsWith("2 GenericModel elements are named or classed as something no one walks up (2 types: ", line, StringComparison.Ordinal);
        Assert.Contains("Smoke_Detector_2458 (named a detector) x1", line, StringComparison.Ordinal);
        Assert.Contains("Bosch_Cooktops_NGMP055UC (named a cooktop) x1", line, StringComparison.Ordinal);
        Assert.EndsWith(StairReader.SuggestionAskMany, line, StringComparison.Ordinal);
        Assert.Equal(["gm-Smoke_Detector_2458", "gm-Bosch_Cooktops_NGMP055UC"], read.NotAStairSuggested.Select(s => s.Id));
        // both confirmed: the stairs all
        for (var i = house.StairCandidates.Count - 2; i < house.StairCandidates.Count; i++)
            house.StairCandidates[i] = house.StairCandidates[i] with { InstanceMarks = new Dictionary<Guid, MarkValue> { [Marks.NotAStair.Guid] = new(true, 1) } };
        Assert.NotNull(InteriorReader.Read(house.Model()).Interior["stairs"]);
        Assert.Empty(StairReader.Blockers(house.Model()));
        // one it can't clear nor suggest keeps them found only
        house.StairCandidates.Add(Generic("36\" x 84\"", Fam("Panel", 36, 2, 84)));
        Assert.Null(InteriorReader.Read(house.Model()).Interior["stairs"]);
    }

    [Fact]
    public void A_family_with_shared_nested_parts_is_never_cleared_by_its_own_geometry()
    {
        // a maker's steel stair in Generic Models, its stringers and treads shared nested families of their own: its own
        // geometry isn't all of it (review round 1), so neither "nothing solid" nor "too small" clears it
        var parent = new FamilyEvidence("Maker_Steel_Assembly", "OneLevelBased", null, null, null, null, NothingSolid: true, HasSubComponents: true);
        Assert.Null(StairReader.NotAStairByItsFamily(Generic("Maker_Steel_Assembly", parent)));
        Assert.Null(StairReader.NotAStairByItsFamily(Generic("Anchor", Fam("Anchor", 4, 4, 4) with { HasSubComponents = true })));
        // a name of anything walked up comes first: a "Stair" family with nothing solid of its own is never cleared
        Assert.Null(StairReader.NotAStairByItsFamily(Generic("Stair_Kit", Fam("Stair_Kit", 0, 0, 0, nothingSolid: true))));
    }

    [Fact]
    public void The_marking_list_says_the_stairs_found_are_read()
    {
        // "This house has no stairs" No, no tick for all the stairs: the stairs found are read, never "no stairs are read"
        var house = FakeHouse.Draw(Two);
        house.ProjectMarks.Remove(Marks.AllStairs.Guid);
        house.ProjectMarks[Marks.NoStairs.Guid] = new(true, 0);                  // No
        var lines = MarkingList.Build(house.Model()).HasNoneLines;
        Assert.Contains(lines, l => l.StartsWith("Gordium: This house has no stairs: No (on Project Information): not stated as none, so " +
                                                 "1 flight is found and read, not known to be every stair (", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, l => l.Contains("no stairs are read for egress", StringComparison.Ordinal));
    }

    [Fact]
    public void Only_the_finished_phases_stairs_are_found_never_a_demolished_one()
    {
        // the phase rule (#459) with the stairs found (#461), Auburn's pattern: an existing stair taken out in New
        // Construction, an existing one kept, the new one built; the tick not set, so each standing flight is found
        var house = FakeHouse.Draw(Two);
        house.ProjectMarks.Remove(Marks.AllStairs.Guid);
        var built = house.Stairs[0];
        string[] Ids(InteriorReadResult r) =>
            [.. (r.Interior["stairs_found"] as JsonArray ?? []).Select(f => f!["id"]!.GetValue<string>()).Order(StringComparer.Ordinal)];
        var before = InteriorReader.Read(house.Model());
        house.Stairs.Add(built with
        {
            UniqueId = "stair-old", PhaseCreated = "phase-1", PhaseDemolished = FakeHouse.LastPhase,
            Runs = [built.Runs[0] with { UniqueId = "run-old" }],
        });
        house.Stairs.Add(built with { UniqueId = "stair-kept", PhaseCreated = "phase-1", Runs = [built.Runs[0] with { UniqueId = "run-kept" }] });
        // an element that could be a stair, demolished: it keeps nothing from being all, and is listed nowhere
        house.StairCandidates.Add(new("gm-old", "OST_GenericModel", "36\" x 84\"", "a loadable family", PhaseDemolished: FakeHouse.LastPhase,
                                      Family: Fam("Panel", 36, 2, 84)));
        var model = house.Model() with { PhaseChecked = FakeHouse.LastPhase, PhaseBuiltLast = FakeHouse.LastPhase };
        var read = InteriorReader.Read(model);
        Assert.Null(read.Interior["stairs"]);
        Assert.Equal([.. Ids(before).Append("run-kept").Order(StringComparer.Ordinal)], Ids(read));   // never run-old
        Assert.Equal(Ids(before).Length + 1, read.StairsFound);
        Assert.Empty(StairReader.Blockers(model));
        Assert.DoesNotContain(read.NotAStair, l => l.Contains("36\" x 84\"", StringComparison.Ordinal));
        // with the tick: the standing flights are all the stairs, the demolished one still never among them
        house.ProjectMarks[Marks.AllStairs.Guid] = new(true, 1);
        var all = InteriorReader.Read(house.Model() with { PhaseChecked = FakeHouse.LastPhase, PhaseBuiltLast = FakeHouse.LastPhase });
        var ids = (all.Interior["stairs"] as JsonArray)!.Select(f => f!["id"]!.GetValue<string>()).ToList();
        Assert.Contains("run-kept", ids);
        Assert.DoesNotContain("run-old", ids);
    }
}
