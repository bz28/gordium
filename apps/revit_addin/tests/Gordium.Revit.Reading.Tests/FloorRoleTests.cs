using System.Text.Json.Nodes;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>GOD-14: one rule for what stands on a floor. Every Revit category has exactly one role in one table
/// (<see cref="CategoryRoles"/>), which the interior reader (what stands inside a room) and the route reader (what stands
/// in a route's way) both read; whatever stands on a floor is checked by the same tests whatever its category. Each test
/// names the fix it pins and fails if that fix is undone.</summary>
public sealed class FloorRoleTests
{
    private static JsonObject Room(InteriorReadResult r, string id) => FakeFloor.Part(r, "rooms", id)!;

    /// <summary>Every model category of Revit 2026 and 2027's <c>BuiltInCategory</c> that an element in or over a room
    /// can have: the names read from both versions' RevitAPI.dll (2026.4, 2027.4, 1,221 names), less annotation, views,
    /// sheets, tags, subcategories, layers, analytical members, loads, boundary conditions and the editor's own graphics. Revit 2025's model categories are all
    /// among 2026's. A category Revit adds later isn't here and falls to Unknown (refused).</summary>
    private static readonly string[] ModelCategories =
    [
        "OST_AbutmentFoundations", "OST_AbutmentPiles", "OST_AbutmentWalls", "OST_Alignments", "OST_ApproachSlabs",
        "OST_AreaRein", "OST_Areas", "OST_AudioVisualDevices", "OST_BridgeAbutments", "OST_BridgeBearings",
        "OST_BridgeCables", "OST_BridgeDecks", "OST_BridgeFoundations", "OST_BridgeFraming", "OST_BridgeFramingCrossBracing",
        "OST_BridgeFramingDiaphragms", "OST_BridgeGirders", "OST_BridgePiers", "OST_BridgeTowers", "OST_BuildingPad",
        "OST_CableTray", "OST_CableTrayFitting", "OST_Casework", "OST_Ceilings", "OST_Columns", "OST_CommunicationDevices",
        "OST_Conduit", "OST_ConduitFitting", "OST_Cornices", "OST_Coupler", "OST_CurtaSystem", "OST_CurtainWallMullions",
        "OST_CurtainWallPanels", "OST_DataDevices", "OST_Doors", "OST_DuctAccessory", "OST_DuctCurves", "OST_DuctFitting",
        "OST_DuctInsulations", "OST_DuctLinings", "OST_DuctTerminal", "OST_EdgeSlab", "OST_ElectricalEquipment",
        "OST_ElectricalFixtures", "OST_Entourage", "OST_ExpansionJoints", "OST_FabricAreas", "OST_FabricReinforcement",
        "OST_FabricationContainment", "OST_FabricationDuctwork", "OST_FabricationDuctworkStiffeners", "OST_FabricationHangers",
        "OST_FabricationPipework", "OST_Fascia", "OST_FireAlarmDevices", "OST_FireProtection", "OST_FlexDuctCurves",
        "OST_FlexPipeCurves", "OST_Floors", "OST_FoodServiceEquipment", "OST_Furniture", "OST_FurnitureSystems",
        "OST_GenericModel", "OST_Gutter", "OST_Hardscape", "OST_HostFin", "OST_LightingDevices", "OST_LightingFixtures",
        "OST_Lines", "OST_MEPAncillaryFraming", "OST_MEPSpaces", "OST_Mass", "OST_MechanicalControlDevices",
        "OST_MechanicalEquipment", "OST_MechanicalEquipmentSet", "OST_MedicalEquipment", "OST_NurseCallDevices", "OST_Parking",
        "OST_Parts", "OST_PathRein", "OST_PierCaps", "OST_PierColumns", "OST_PierPiles", "OST_PierWalls", "OST_PipeAccessory",
        "OST_PipeCurves", "OST_PipeFitting", "OST_PipeInsulations", "OST_Planting", "OST_PlumbingEquipment",
        "OST_PlumbingFixtures", "OST_RailingHandRail", "OST_RailingSupport", "OST_RailingSystem", "OST_RailingTermination",
        "OST_RailingTopRail", "OST_Ramps", "OST_Rebar", "OST_Reveals", "OST_Roads", "OST_RoofSoffit", "OST_Roofs",
        "OST_RoomSeparationLines", "OST_Rooms", "OST_RvtLinks", "OST_SecurityDevices", "OST_ShaftOpening", "OST_Signage",
        "OST_Site", "OST_SiteProperty", "OST_SitePropertyLineSegment", "OST_SpecialityEquipment", "OST_Sprinklers",
        "OST_Stairs", "OST_StairsLandings", "OST_StairsRailing", "OST_StairsRailingBaluster", "OST_StairsRailingRail",
        "OST_StairsRuns", "OST_StairsStringerCarriage", "OST_StairsSupports", "OST_StructConnectionAnchors",
        "OST_StructConnectionBolts", "OST_StructConnectionHoles", "OST_StructConnectionPlates", "OST_StructConnectionProfiles",
        "OST_StructConnectionShearStuds", "OST_StructConnectionWelds", "OST_StructConnections", "OST_StructuralColumns",
        "OST_StructuralFoundation", "OST_StructuralFraming", "OST_StructuralStiffener", "OST_StructuralTendons",
        "OST_StructuralTruss", "OST_TelephoneDevices", "OST_TemporaryStructure", "OST_Topography", "OST_Toposolid",
        "OST_ToposolidLink", "OST_Truss", "OST_VerticalCirculation", "OST_VibrationDampers", "OST_VibrationIsolators",
        "OST_VibrationManagement", "OST_Walls", "OST_Windows",
        // model categories with no tags of their own
        "OST_Assemblies", "OST_BridgeArches", "OST_BridgeFramingTrusses", "OST_Coordination_Model", "OST_DecalElement",
        "OST_Girder", "OST_HorizontalBracing", "OST_Joist", "OST_KickerBracing", "OST_MultistoryStairs", "OST_PlaceHolderDucts",
        "OST_PlaceHolderPipes", "OST_Purlin", "OST_Railings", "OST_Sewer", "OST_SiteSurface", "OST_StackedWalls",
        "OST_TopographyLink", "OST_TopographySurface", "OST_VerticalBracing", "OST_ZoningEnvelope",
    ];

    [Fact]
    public void Every_model_category_has_exactly_one_role_in_the_one_table()
    {
        // every model category is decided in the table (a new one can't fall through to a guess), and the table names no
        // category Revit doesn't have (a misspelt row would leave the real one Unknown)
        Assert.Equal([], ModelCategories.Where(c => !CategoryRoles.Table.ContainsKey(c)).ToList());
        Assert.Equal([], CategoryRoles.Table.Keys.Where(c => !ModelCategories.Contains(c)).ToList());
        Assert.Equal(ModelCategories.Length, ModelCategories.Distinct().Count());
        // exactly one role each, and what stands on a floor says how (its kind) and whether it is fixed
        foreach (var c in ModelCategories)
        {
            var role = CategoryRoles.Of(c);
            Assert.Single(Enum.GetValues<FloorRole>(), r => r == role.Floor);
            Assert.Equal(role.Floor == FloorRole.Stands, role.Kind is not null);
            Assert.True(role.Floor == FloorRole.Stands || !role.Open, c);
        }
        // a category not in the table (one newer than Revit 2027) is refused, never walked round
        Assert.Equal(FloorRole.Unknown, CategoryRoles.Of("OST_SomethingRevit2028Adds").Floor);
        Assert.Equal(OverRole.Unread, CategoryRoles.Of("OST_SomethingRevit2028Adds").Over);
        // the route reader's kinds are the table's: every category standing on a floor, none other
        Assert.Equal(CategoryRoles.With(FloorRole.Stands).Order(), RouteReader.ObstructionKinds.Keys.Order());
        Assert.Equal(("equipment", true), RouteReader.ObstructionKinds["OST_MechanicalEquipment"]);
        Assert.Equal(("furniture", false), RouteReader.ObstructionKinds["OST_Furniture"]);
    }

    [Fact]
    public void The_ceiling_lists_the_other_readers_use_are_the_tables_and_unchanged()
    {
        // what is read as a ceiling over a room, and what never is, also decide a stair's and a guard's surroundings:
        // this PR changes neither list (the table holds them, as they were)
        string[] building =
        [
            "OST_Ceilings", "OST_Floors", "OST_Roofs", "OST_RoofSoffit", "OST_Fascia", "OST_Gutter", "OST_EdgeSlab",
            "OST_Walls", "OST_Cornices", "OST_Reveals", "OST_Columns", "OST_StructuralColumns", "OST_StructuralFraming",
            "OST_StructuralFoundation", "OST_GenericModel", "OST_Stairs", "OST_StairsRailing", "OST_Windows", "OST_Doors",
            "OST_CurtainWallPanels", "OST_CurtainWallMullions", "OST_DuctCurves", "OST_DuctFitting", "OST_DuctAccessory",
            "OST_FlexDuctCurves", "OST_DuctTerminal", "OST_PipeCurves", "OST_PipeFitting", "OST_PipeAccessory",
            "OST_FlexPipeCurves", "OST_CableTray", "OST_CableTrayFitting", "OST_Conduit", "OST_ConduitFitting",
            "OST_MechanicalEquipment", "OST_ElectricalEquipment", "OST_StairsRuns", "OST_StairsLandings", "OST_StairsSupports",
            "OST_StairsStringerCarriage", "OST_RailingTopRail", "OST_RailingHandRail", "OST_RailingSupport",
            "OST_RailingTermination", "OST_StairsRailingBaluster", "OST_StairsRailingRail",
        ];
        string[] notBuilding =
        [
            "OST_Furniture", "OST_Casework", "OST_FurnitureSystems", "OST_PlumbingFixtures", "OST_SpecialityEquipment",
            "OST_LightingFixtures", "OST_Rooms", "OST_RoomSeparationLines",
        ];
        Assert.Equal(building.Order(), InteriorReader.Building.Order());
        Assert.Equal(notBuilding.Order(), InteriorReader.NotBuilding.Order());
        Assert.Contains("OST_Hardscape", InteriorReader.WalkedOn);
        Assert.Contains("OST_Floors", InteriorReader.WalkedOn);
    }

    // ---- the records, through both readers ---------------------------------------------------------------------

    /// <summary>Puts an element standing in office A (0..20 by 0..9.5, a desk at 2..6 by 2..4), found by Revit's solid
    /// test when <paramref name="inside"/>, with its geometry over the room.</summary>
    private static FakeFloor With(NearbyElement e, FakeFloor? floor = null, bool inside = true)
    {
        floor ??= new FakeFloor();
        if (inside)
        {
            var i = floor.RoomIndex("A");
            floor.Rooms[i] = floor.Rooms[i] with { Inside = [.. floor.Rooms[i].Inside ?? [], new NearbyElement(e.UniqueId, e.BuiltInCategory, e.Name)] };
        }
        floor.AddOver("A", e);
        return floor;
    }

    private static List<List<P2>> Outlines(JsonObject room) =>
        room["obstructions"]!.AsArray().Where(o => o!["outline"] is not null)
            .Select(o => o!["outline"]!.AsArray().Select(p => new P2(p![0]!.GetValue<double>(), p[1]!.GetValue<double>())).ToList()).ToList();

    private static bool Inside(List<P2> ring, P2 q)
    {
        var inside = false;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
            if ((ring[i].Y > q.Y) != (ring[j].Y > q.Y) && q.X < (ring[j].X - ring[i].X) * (q.Y - ring[i].Y) / (ring[j].Y - ring[i].Y) + ring[i].X)
                inside = !inside;
        return inside;
    }

    /// <summary>Whether every point of a plan rectangle (sampled every 2 in, just inside its edges) lies in some
    /// obstruction's outline: the footprint taken out is never smaller than the element's cut through the band.</summary>
    private static bool TakenOut(JsonObject room, double x0, double y0, double x1, double y1)
    {
        var outlines = Outlines(room);
        const double In = 1e-4;
        for (var x = x0 + In; x <= x1 - In + 1e-12; x += Math.Max((x1 - x0 - 2 * In) / Math.Ceiling((x1 - x0) * 6), 1e-3))
            for (var y = y0 + In; y <= y1 - In + 1e-12; y += Math.Max((y1 - y0 - 2 * In) / Math.Ceiling((y1 - y0) * 6), 1e-3))
                if (!outlines.Any(o => Inside(o, new P2(x, y))))
                    return false;
        return true;
    }

    [Fact]
    public void A_range_is_walked_round_and_its_rooms_floor_is_kept()
    {
        // GOD-14 (a): a kitchen range drawn as Mechanical Equipment, found standing in the room by Revit's solid test.
        // The route reader walked round it; the interior reader didn't allow the category, so the room's floor was
        // dropped ("something stands inside its outline without bounding it"). Fails if the interior reader's allowed
        // categories aren't the table's
        foreach (var category in new[] { "OST_MechanicalEquipment", "OST_ElectricalEquipment" })
        {
            var floor = With(new NearbyElement("range", category, "Range", Faces: new FakeFloor().Prism([(14, 1), (16.5, 1), (16.5, 3.17), (14, 3.17)], 0, 3)));
            var read = InteriorReader.Read(floor.Model());
            Assert.NotNull(Room(read, "A")["floor"]);
            Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
            Assert.Contains(Room(read, "A")["obstructions"]!.AsArray(), o => o!["kind"]?.GetValue<string>() == "equipment" && o["fixed"]!.GetValue<bool>());
            Assert.True(TakenOut(Room(read, "A"), 14, 1, 16.5, 3.17), category);
        }
    }

    [Fact]
    public void Revits_newer_categories_stand_on_the_floor_or_are_walked_on()
    {
        // GOD-14 (b): Revit 2023 to 2027's newer categories dropped the room's floor (the interior reader) or left the
        // room unread (the route reader: "only casework, furniture, equipment and fixtures are read"). Standing on the
        // floor, each is walked round; paving and an escalator are floor of their own. Fails if the table loses them
        foreach (var category in new[]
                 {
                     "OST_PlumbingEquipment", "OST_AudioVisualDevices", "OST_FireProtection", "OST_MechanicalControlDevices",
                     "OST_DataDevices", "OST_SecurityDevices", "OST_CommunicationDevices", "OST_FireAlarmDevices",
                     "OST_TemporaryStructure", "OST_Planting", "OST_Entourage", "OST_FoodServiceEquipment", "OST_MedicalEquipment",
                 })
        {
            var floor = With(new NearbyElement("thing", category, "Thing", Faces: new FakeFloor().Prism([(14, 1), (15, 1), (15, 2), (14, 2)], 0, 3)));
            var read = InteriorReader.Read(floor.Model());
            Assert.True(Room(read, "A")["floor"] is not null, category);
            Assert.True(FakeFloor.Note(read, "A", "obstructions") is null, category + ": " + FakeFloor.Note(read, "A", "obstructions"));
            Assert.True(TakenOut(Room(read, "A"), 14, 1, 15, 2), category);
        }
        foreach (var category in new[] { "OST_Hardscape", "OST_VerticalCirculation" })
        {
            var floor = With(new NearbyElement("paving", category, "Paving", Faces: new FakeFloor().Prism([(12, 1), (18, 1), (18, 6), (12, 6)], 0, 0.5)));
            var read = InteriorReader.Read(floor.Model());
            Assert.Null(Room(read, "A")["floor"]);
            Assert.Contains("people may stand on", FakeFloor.Note(read, "A", "floor"));
        }
    }

    [Fact]
    public void A_solid_box_with_a_high_top_is_walked_round_as_gordiums_reading()
    {
        // RT-28: a solid box standing in a room, its flat top higher than 4 ft and 24 in or more across both ways (a loft
        // or a storage deck drawn as one generic model, reached by a stair), was walked round with nothing said: its top,
        // where the story's most remote point may lie, is never measured (BCNYS 1017.3, 1006.2.1). Now the room says so
        // (`high_top_reading`), and every figure on its story is to confirm. Not the worked example alone: a 6 by 5 ft
        // generic model 6 ft tall, a 3 by 2.5 ft electrical fixture 9 ft tall. Fails on revert (no reading sent)
        foreach (var (category, plan, high) in new[]
                 {
                     ("OST_GenericModel", new List<(double X, double Y)> { (12, 1), (18, 1), (18, 6), (12, 6) }, 6.0),
                     ("OST_ElectricalFixtures", [(14, 1), (17, 1), (17, 3.5), (14, 3.5)], 9.0),
                 })
        {
            var read = InteriorReader.Read(With(new NearbyElement("box", category, "Storage loft", Faces: new FakeFloor().Prism(plan, 0, high))).Model());
            Assert.True(FakeFloor.Note(read, "A", "obstructions") is null, category + ": " + FakeFloor.Note(read, "A", "obstructions"));
            Assert.True(TakenOut(Room(read, "A"), plan[0].X, plan[0].Y, plan[2].X, plan[2].Y), category);   // walked round, as before
            var said = Room(read, "A")["high_top_reading"]?.GetValue<string>();
            Assert.True(said is not null, category);
            Assert.Contains($"has a flat top {high * 12:0} in above its floor, 24 in or more across, walked round", said);
            Assert.Null(Room(read, "B")["high_top_reading"]);
        }
        // under 24 in one way (a tall shelf 18 in deep), no higher than 4 ft (StandingProblem's own platform test), or a
        // closed category's (a wardrobe: a furnishing's top, never floor): nothing said
        foreach (var (category, plan, high) in new[]
                 {
                     ("OST_GenericModel", new List<(double X, double Y)> { (12, 1), (18, 1), (18, 2.5), (12, 2.5) }, 7.0),
                     ("OST_Furniture", [(12, 1), (15, 1), (15, 3.5), (12, 3.5)], 7.0),
                 })
        {
            var read = InteriorReader.Read(With(new NearbyElement("box", category, "Tall piece", Faces: new FakeFloor().Prism(plan, 0, high))).Model());
            Assert.True(Room(read, "A")["obstructions"] is not null, category);
            Assert.True(Room(read, "A")["high_top_reading"] is null, category);
        }
        // a top within 24 in of the story over the room (a column or a chase box to the floor above: a level 10 ft up
        // whose room stands over all of office A, and a slab at it over A): no room over it to stand
        FakeFloor Chase(bool slab)
        {
            var below = With(new NearbyElement("box", "OST_GenericModel", "Chase", Faces: new FakeFloor().Prism([(12, 1), (15, 1), (15, 4), (12, 4)], 0, 9)));
            below.Levels = [.. below.Levels!, new LevelRecord("level-2", "Level 2", below.Fake.Place(0, 0, 10).Z)];
            var i = below.RoomIndex("A");
            var a = below.Rooms[i];
            below.Rooms.Add(a with { UniqueId = "uid-A2", LevelId = "level-2", Over = [], Inside = [] });
            if (slab)
                below.Rooms[i] = a with { Over = [.. a.Over ?? [], new NearbyElement("slab-up", "OST_Floors", "Floor above",
                    Faces: below.Prism([(-1, -1), (51, -1), (51, 27), (-1, 27)], 9.6, 10)) { Banded = [] }] };
            return below;
        }
        var chase = Room(InteriorReader.Read(Chase(slab: true).Model()), "A");
        Assert.NotNull(chase["obstructions"]);
        Assert.Null(chase["high_top_reading"]);
        // round 2 of its review: Level 2's room drawn over a double-height void (no floor at 10 ft over A: Revit's rooms
        // don't see a floor's openings) is no story over it: the 9 ft top may be a loft's deck, so it is said
        Assert.NotNull(Room(InteriorReader.Read(Chase(slab: false).Model()), "A")["high_top_reading"]);
        // round 1 of its review: a helper level holding no Room (a loft's own level at its deck, a top of plate) is no
        // story over it: the 6 ft box with a level at its top still says so
        var helper = With(new NearbyElement("box", "OST_GenericModel", "Storage loft", Faces: new FakeFloor().Prism([(12, 1), (18, 1), (18, 6), (12, 6)], 0, 6)));
        helper.Levels = [.. helper.Levels!, new LevelRecord("level-loft", "Loft", helper.Fake.Place(0, 0, 6).Z)];
        Assert.NotNull(Room(InteriorReader.Read(helper.Model()), "A")["high_top_reading"]);
    }

    // ---- GOD-14 C: sleeping rooms --------------------------------------------------------------------------------

    /// <summary>Office A marked a sleeping room, with an element standing in it (found by Revit's solid test).</summary>
    private static InteriorReadResult Bedroom(NearbyElement e, FakeFloor? floor = null)
    {
        floor = With(e, floor);
        floor.SetMark("A", Marks.SleepingRoom, new(true, 1));
        return InteriorReader.Read(floor.Model());
    }

    /// <summary>The house measuring's sleeping room A, run on the description the reader sends: why its floor area isn't
    /// measured (null when it is).</summary>
    private static string? AreaNotMeasured(InteriorReadResult read)
    {
        var path = Path.Combine(Path.GetTempPath(), $"gordium_bedroom_{Guid.NewGuid():N}.json");
        File.WriteAllText(path, read.Interior.ToJsonString());
        try
        {
            const string Code = "import json, sys\nfrom model_measurement.interior import measure\n" +
                                "d = json.load(open(sys.argv[1], encoding='utf-8'))\n" +
                                "p = [p for p in measure(d)['parts']['sleeping_room'] if p['id'] == sys.argv[2]][0]\n" +
                                "print(json.dumps({'m': p['measures'], 'not': p['not_measured']}))";
            var got = JsonNode.Parse(Env.RunCode(Code, path, FakeFloor.Uid("A")))!;
            Assert.Null(got["m"]!["sleeping_room_floor_area"]);
            return got["not"]!["sleeping_room_floor_area"]?.GetValue<string>();
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void What_stands_in_a_bedroom_is_walked_round_as_in_any_room_and_its_floor_kept()
    {
        // GOD-14 C (Ben: "bedrooms drop their floor if anything stands in them"): a range, a column, a wardrobe drawn as a
        // generic model (22 in deep, 7 ft tall) or a shower seat drawn as a Floor, standing in a bedroom, passes the same
        // tests as in any room (CategoryRoles, the standing tests, the low built-in test), so the floor is kept and
        // walked round. Before, any of them left the bedroom's floor out ("something stands inside its outline"), so its
        // routes always needed review. Fails if a sleeping room drops its floor for them again
        var probe = new FakeFloor();
        foreach (var (e, at) in new (NearbyElement, (double X0, double Y0, double X1, double Y1))[]
                 {
                     (new("range", "OST_MechanicalEquipment", "Range", Faces: probe.Prism([(14, 1), (16.5, 1), (16.5, 3.17), (14, 3.17)], 0, 3)), (14, 1, 16.5, 3.17)),
                     (new("col-x", "OST_Columns", "Column", Faces: probe.Prism([(12, 5), (13, 5), (13, 6), (12, 6)], 0, 10)), (12, 5, 13, 6)),
                     (new("wardrobe", "OST_GenericModel", "Wardrobe", Faces: probe.Prism([(12, 0), (16, 0), (16, 22.0 / 12), (12, 22.0 / 12)], 0, 7)), (12, 0, 16, 22.0 / 12)),
                     (new("built", "OST_Floors", "Shower seat", Faces: probe.Prism([(17, 0), (20, 0), (20, 1.25), (17, 1.25)], 0, 1.5)), (17, 0, 20, 1.25)),
                 })
        {
            var read = Bedroom(e);
            Assert.True(Room(read, "A")["floor"] is not null, e.Name + ": " + FakeFloor.Note(read, "A", "floor"));
            Assert.Null(FakeFloor.Note(read, "A", "floor"));
            Assert.True(FakeFloor.Note(read, "A", "obstructions") is null, e.Name + ": " + FakeFloor.Note(read, "A", "obstructions"));
            Assert.True(TakenOut(Room(read, "A"), at.X0, at.Y0, at.X1, at.Y1), e.Name);
            Assert.True(Room(read, "A")["sleeping"]!.GetValue<bool>());
        }
    }

    [Fact]
    public void A_bedrooms_floor_area_is_never_read_round_what_stands_in_it()
    {
        // never a false pass: the house's floor area (R312.1, 70 sq ft) reads the floor outline alone, which would count
        // the column's floor. The floor is sent with why its area isn't the outline's (`floor_area_not_read`), and the
        // measuring then gives no floor area. Fails if the field isn't sent, or the measuring reads the outline anyway
        var read = Bedroom(new NearbyElement("col-x", "OST_Columns", "Column", Faces: new FakeFloor().Prism([(12, 5), (13, 5), (13, 6), (12, 6)], 0, 10)));
        var why = Room(read, "A")["floor_area_not_read"]!.GetValue<string>();
        Assert.Equal("what stands on its floor (Columns \"Column\") may not count as floor area, and how much of its floor does isn't measured yet", why);
        Assert.Equal("the room's floor area isn't measured from its floor outline: " + why, AreaNotMeasured(read));
        // a room that isn't a sleeping room: no such field (its floor area, the occupant load's, counts the outline)
        var office = InteriorReader.Read(With(new NearbyElement("col-x", "OST_Columns", "Column", Faces: new FakeFloor().Prism([(12, 5), (13, 5), (13, 6), (12, 6)], 0, 10))).Model());
        Assert.Null(Room(office, "A")["floor_area_not_read"]);
        // furniture in a bedroom stands on floor area (a bed, a dresser): nothing said, as before
        var bed = Bedroom(new NearbyElement("bed", "OST_Furniture", "Bed", Faces: new FakeFloor().Prism([(12, 1), (18.5, 1), (18.5, 4.25), (12, 4.25)], 0, 2)));
        Assert.NotNull(Room(bed, "A")["floor"]);
        Assert.Null(Room(bed, "A")["floor_area_not_read"]);
    }

    [Fact]
    public void A_loft_beds_curved_front_is_read_by_its_arc_never_its_chord()
    {
        // #508 review round 1 (P2): a loft bed 6.5 ft wide, 20 in deep to the chord of its curved front, the front bulging
        // 10 in more (30 in deep), 5 ft up over its own solid body. Its top's arc was read by its ends alone (20 in: under
        // 24, walked round in a bedroom). Read by the points along it, it is 30 in deep: a top a person may lie on, the
        // floor left out; an arc sent with no points along it isn't read exactly, the floor left out too. Fails if a
        // top's arcs are read by their chords again
        const double y1 = 1 + 20.0 / 12, bulge = 10.0 / 12;
        foreach (var along in new[] { true, false })
        {
            var floor = new FakeFloor();
            Xyz At(double x, double y) => floor.Fake.Place(x, y, 5);
            var faces = floor.Prism([(12, 1), (18.5, 1), (18.5, y1), (12, y1)], 0, 5);
            List<Xyz> arc = [.. Enumerable.Range(1, 7).Select(k => k * Math.PI / 8).Select(a => At(15.25 + 3.25 * Math.Cos(a), y1 + bulge * Math.Sin(a)))];
            faces[0] = faces[0] with
            {
                Loops = [[new LoopCurve(At(12, 1), true), new LoopCurve(At(18.5, 1), true),
                          new LoopCurve(At(18.5, y1), false, along ? arc : null), new LoopCurve(At(12, y1), true)]],
                Points = [At(12, 1), At(18.5, 1), At(18.5, y1), .. arc, At(12, y1)],
            };
            var read = Bedroom(new NearbyElement("bunk", "OST_GenericModel", "Loft bed", Faces: faces), floor);
            Assert.Null(Room(read, "A")["floor"]);
            Assert.Contains(along ? "its tops span 24 in or more both ways" : "a top of it isn't read exactly", FakeFloor.Note(read, "A", "floor"));
        }
    }

    [Fact]
    public void A_loft_bed_drawn_as_strips_is_judged_as_one_top_in_a_bedroom()
    {
        // #508 review round 2 (P1): a loft bed 78 by 40 in, 5 ft up over its own solid body, drawn as two 20 in strips
        // (two generic models, or a generic model and a Floor). Each is under 24 in one way alone, and 5 ft is over the
        // 4 ft platform test, so each was walked round and the bedroom kept its floor. Grouped (tops at one level, under
        // 24 in apart, 24 in or more across both ways together), they may be a bed or a loft: the floor left out and a
        // person checks it. Fails if a bedroom judges each strip alone again
        const double w = 78.0 / 12, d = 20.0 / 12;
        foreach (var second in new[] { "OST_GenericModel", "OST_Floors" })
        {
            var floor = new FakeFloor();
            floor = With(new NearbyElement("strip-1", "OST_GenericModel", "Loft bed strip", Faces: floor.Prism([(12, 1), (12 + w, 1), (12 + w, 1 + d), (12, 1 + d)], 0, 5)), floor);
            floor = With(new NearbyElement("strip-2", second, "Loft bed strip", Faces: floor.Prism([(12, 1 + d), (12 + w, 1 + d), (12 + w, 1 + 2 * d), (12, 1 + 2 * d)], 0, 5)), floor);
            floor.SetMark("A", Marks.SleepingRoom, new(true, 1));
            var read = InteriorReader.Read(floor.Model());
            Assert.True(Room(read, "A")["floor"] is null, second);
            Assert.Contains("may together be a bed or a loft", FakeFloor.Note(read, "A", "floor"));
            Assert.Contains("Gordium can't tell from the model, so a person checks it", FakeFloor.Note(read, "A", "floor"));
        }
        // #508 review rounds 5 and 7 (P0): the same loft bed drawn as two 19 in strips 2 in apart, or 14 in apart, 5 ft
        // up, or splayed 3 degrees each way from 1 in apart at one end: grouped (under 24 in apart, 24 in or more across
        // both ways together), so the floor is left out. Fails if a gap or a splay between a deck's strips keeps them apart
        foreach (var (gap, splay) in new[] { (2.0 / 12, 0.0), (14.0 / 12, 0.0), (1.0 / 12, 3.0) })
        {
            const double s = 19.0 / 12;
            double cx = w * Math.Cos(splay * Math.PI / 180), dy = w * Math.Sin(splay * Math.PI / 180);
            var floor = new FakeFloor();
            floor = With(new NearbyElement("strip-1", "OST_GenericModel", "Loft bed strip",
                                           Faces: floor.Prism([(12, 1), (12 + cx, 1 - dy), (12 + cx, 1 + s - dy), (12, 1 + s)], 0, 5)), floor);
            floor = With(new NearbyElement("strip-2", "OST_GenericModel", "Loft bed strip",
                                           Faces: floor.Prism([(12, 1 + s + gap), (12 + cx, 1 + s + gap + dy), (12 + cx, 1 + 2 * s + gap + dy), (12, 1 + 2 * s + gap)], 0, 5)), floor);
            floor.SetMark("A", Marks.SleepingRoom, new(true, 1));
            var read = InteriorReader.Read(floor.Model());
            Assert.True(Room(read, "A")["floor"] is null, $"{gap * 12} in, {splay} deg: {FakeFloor.Note(read, "A", "floor")}");
            Assert.Contains("may together be a bed or a loft", FakeFloor.Note(read, "A", "floor"));
            Assert.Contains("Gordium can't tell from the model, so a person checks it", FakeFloor.Note(read, "A", "floor"));
        }
        // the control: one 20 in strip alone, 5 ft up, is no bed (a deep shelf, a wardrobe's top): walked round
        var one = new FakeFloor();
        var alone = Bedroom(new NearbyElement("strip-1", "OST_GenericModel", "Shelf", Faces: one.Prism([(12, 1), (12 + w, 1), (12 + w, 1 + d), (12, 1 + d)], 0, 5)), one);
        Assert.True(Room(alone, "A")["floor"] is not null, FakeFloor.Note(alone, "A", "floor"));
    }

    [Fact]
    public void A_bunk_bed_drawn_as_one_element_leaves_a_bedrooms_floor_out_its_lower_bunk_covered_or_not()
    {
        // #508 review round 3: a bunk bed drawn as one generic model, two decks 38 by 75 in on four posts, the lower deck's
        // top 15 in up and the upper one's underside 30 in (or 20 in) over it. One element alone is judged by its own tops
        // (SleepingTopProblem): they span 24 in or more both ways, so the floor is left out either way. Fails if a bedroom
        // walks round a bunk drawn as one element (the bunk drawn as two elements: the next test)
        const double w = 38.0 / 12, l = 75.0 / 12, lower = 15.0 / 12, deck = 2.0 / 12;
        foreach (var clear in new[] { 30.0 / 12, 20.0 / 12 })
        {
            var floor = new FakeFloor();
            List<(double X, double Y)> plan = [(12, 1), (12 + w, 1), (12 + w, 1 + l), (12, 1 + l)];
            var upper = lower + clear;
            var faces = new List<SurfaceRecord>();
            faces.AddRange(floor.Prism(plan, lower - deck, lower));                       // the lower bunk
            faces.AddRange(floor.Prism(plan, upper, upper + deck));                       // the upper bunk
            foreach (var (x, y) in plan)                                                  // four posts, 2 in square, inside the corners
            {
                var px = x > 12 ? x - 2.0 / 12 : x;
                var py = y > 1 ? y - 2.0 / 12 : y;
                faces.AddRange(floor.Prism([(px, py), (px + 2.0 / 12, py), (px + 2.0 / 12, py + 2.0 / 12), (px, py + 2.0 / 12)], 0, upper + deck));
            }
            var e = new NearbyElement("bunk", "OST_GenericModel", "Bunk bed", Faces: faces) { Banded = faces };            // all of it within 80 in: as Revit's cut gives it
            var read = Bedroom(e, floor);
            Assert.True(Room(read, "A")["floor"] is null, $"{clear * 12} in: {FakeFloor.Note(read, "A", "floor")}");
            Assert.Contains("something a person may sleep on stands in this sleeping room", FakeFloor.Note(read, "A", "floor"));
        }
    }

    [Fact]
    public void A_bunk_bed_drawn_as_two_halves_is_judged_as_one_top_its_lower_bunk_covered()
    {
        // #508 review round 4 (P3): a bunk bed 38 by 75 in drawn as two generic models, each a 19 in wide half of both
        // decks, the lower deck's top 28 in up and the upper's 50 in (its underside 20 in over the lower deck). Each half
        // is under 24 in one way, so each alone is walked round; the route reader's open tops drop the lower deck (the
        // upper covers it within 24 in) and the upper (over 4 ft). Judged together in a bedroom (every top, covered or
        // not, at any height), each deck's halves are grouped and may be a bed: the floor left out. Fails if a bedroom reads only
        // the open tops
        const double w = 19.0 / 12, l = 75.0 / 12, deck = 2.0 / 12, lower = 28.0 / 12, upper = 50.0 / 12;
        var floor = new FakeFloor();
        foreach (var (id, x) in new[] { ("bunk-left", 12.0), ("bunk-right", 12 + w) })
        {
            List<(double X, double Y)> half = [(x, 1), (x + w, 1), (x + w, 1 + l), (x, 1 + l)];
            floor = With(new NearbyElement(id, "OST_GenericModel", "Bunk bed half",
                                           Faces: [.. floor.Prism(half, lower - deck, lower), .. floor.Prism(half, upper - deck, upper)]), floor);
        }
        floor.SetMark("A", Marks.SleepingRoom, new(true, 1));
        var read = InteriorReader.Read(floor.Model());
        Assert.True(Room(read, "A")["floor"] is null, FakeFloor.Note(read, "A", "floor"));
        Assert.Contains("may together be a bed or a loft (GenericModel \"Bunk bed half\"", FakeFloor.Note(read, "A", "floor"));
    }

    [Fact]
    public void Wardrobes_in_a_bedroom_are_kept_unless_open_ended_tops_at_one_level_may_make_a_bed()
    {
        // #508 review rounds 3 to 7: what a bedroom's grouped tops are kept or checked by a person for. A wardrobe drawn
        // as a generic model, 22 in deep and 7 ft tall, alone, or with a column to the ceiling 14 in from it (its top at
        // another height: not grouped), keeps the floor; two casework wardrobes in an L too (a furnishing, never read as a
        // top). Two generic-model wardrobes in an L at one height are grouped (under 24 in apart, 24 in or more across both
        // ways): Gordium can't tell them from a bed or a loft, so the floor is left out and a person checks it, the cost
        // of never passing a loft drawn in parts. Fails if tops at other heights are grouped, if casework is read as a
        // top, or if the L is kept
        const double d = 22.0 / 12;
        NearbyElement Piece(string id, string category, List<(double X, double Y)> at, double high) =>
            new(id, category, "Wardrobe", Faces: new FakeFloor().Prism(at, 0, high));
        var kept = new (string Name, NearbyElement[] All)[]
        {
            ("a wardrobe alone", [Piece("wardrobe", "OST_GenericModel", [(12, 0), (16, 0), (16, d), (12, d)], 7)]),
            ("a wardrobe and a column to the ceiling", [Piece("wardrobe", "OST_GenericModel", [(12, 0), (16, 0), (16, d), (12, d)], 7),
                new("col-x", "OST_Columns", "Column", Faces: new FakeFloor().Prism([(12, d + 14.0 / 12), (13, d + 14.0 / 12), (13, d + 26.0 / 12), (12, d + 26.0 / 12)], 0, 10))]),
            ("two casework wardrobes in an L", [Piece("wardrobe-1", "OST_Casework", [(12, 0), (12 + d, 0), (12 + d, 5), (12, 5)], 7),
                Piece("wardrobe-2", "OST_Casework", [(12 + d, 0), (17, 0), (17, d), (12 + d, d)], 7)]),
        };
        foreach (var (name, all) in kept)
        {
            var floor = new FakeFloor();
            foreach (var e in all)
                floor = With(e, floor);
            floor.SetMark("A", Marks.SleepingRoom, new(true, 1));
            var read = InteriorReader.Read(floor.Model());
            Assert.True(Room(read, "A")["floor"] is not null, name + ": " + FakeFloor.Note(read, "A", "floor"));
            Assert.Null(FakeFloor.Note(read, "A", "floor"));
        }
        var l = With(Piece("wardrobe-2", "OST_GenericModel", [(12 + d, 0), (17, 0), (17, d), (12 + d, d)], 7),
                     With(Piece("wardrobe-1", "OST_GenericModel", [(12, 0), (12 + d, 0), (12 + d, 5), (12, 5)], 7)));
        l.SetMark("A", Marks.SleepingRoom, new(true, 1));
        var checkedRead = InteriorReader.Read(l.Model());
        Assert.Null(Room(checkedRead, "A")["floor"]);
        Assert.Equal("what stands in this sleeping room may together be a bed or a loft (GenericModel \"Wardrobe\": tops within 3 in of one height, " +
                     "under 24 in apart, 24 in or more across both ways together); Gordium can't tell from the model, so a person checks it, " +
                     "and its floor isn't walked as this room's", FakeFloor.Note(checkedRead, "A", "floor"));
    }

    /// <summary>Bedroom A with these elements standing in it, each a prism of its plan from 0 up to its height.</summary>
    private static InteriorReadResult BedroomWith(params (string Id, string Category, List<(double X, double Y)> At, double High)[] all)
    {
        var floor = new FakeFloor();
        foreach (var (id, category, at, high) in all)
            With(new NearbyElement(id, category, id, Faces: floor.Prism(at, 0, high)), floor);
        floor.SetMark("A", Marks.SleepingRoom, new(true, 1));
        return InteriorReader.Read(floor.Model());
    }

    [Fact]
    public void A_bedroom_runs_the_joined_standing_test_as_any_room_does()
    {
        // #508 review round 4 (P0, a false pass): the bedroom's own lie-on test replaced the joined standing test every
        // room runs, so riser tiers (Floors 22 in deep, tops at 16, 32 and 48 in), generic-model tiers (20 in deep, tops
        // at 12 and 24 in) or an L of Floor strips 22 in deep, 12 in up, were walked round in a bedroom and refused in an
        // office. A bedroom runs the same test, the lie-on test on top: the floor left out. Fails if a bedroom skips it
        const double d = 22.0 / 12, g = 20.0 / 12;
        var tiers = BedroomWith(("tier-1", "OST_Floors", [(10, 1), (16, 1), (16, 1 + d), (10, 1 + d)], 16.0 / 12),
                                ("tier-2", "OST_Floors", [(10, 1 + d), (16, 1 + d), (16, 1 + 2 * d), (10, 1 + 2 * d)], 32.0 / 12),
                                ("tier-3", "OST_Floors", [(10, 1 + 2 * d), (16, 1 + 2 * d), (16, 1 + 3 * d), (10, 1 + 3 * d)], 4.0));
        Assert.Null(Room(tiers, "A")["floor"]);
        Assert.Contains("something people may stand on stands inside it", FakeFloor.Note(tiers, "A", "floor"));
        var steps = BedroomWith(("step-1", "OST_GenericModel", [(10, 1), (16, 1), (16, 1 + g), (10, 1 + g)], 1.0),
                                ("step-2", "OST_GenericModel", [(10, 1 + g), (16, 1 + g), (16, 1 + 2 * g), (10, 1 + 2 * g)], 2.0));
        Assert.Null(Room(steps, "A")["floor"]);
        Assert.Contains("makes together a surface a person may stand on", FakeFloor.Note(steps, "A", "floor"));
        var l = BedroomWith(("strip-1", "OST_Floors", [(12, 0), (12 + d, 0), (12 + d, 5), (12, 5)], 1.0),
                            ("strip-2", "OST_Floors", [(12 + d, 0), (17, 0), (17, d), (12 + d, d)], 1.0));
        Assert.Null(Room(l, "A")["floor"]);
        Assert.Contains("something people may stand on stands inside it", FakeFloor.Note(l, "A", "floor"));
    }

    [Fact]
    public void A_column_bounding_a_bedroom_is_a_hole_walked_round_its_floor_area_not_read()
    {
        // a column that bounds the room (its second boundary loop, as Revit gives a room-bounding column) in a bedroom:
        // before, "a floor with a hole isn't read yet for a sleeping room", so the floor was left out. Now the floor and
        // the hole are sent (routes walked round it), its floor area not read. Fails if the hole drops the floor again,
        // or the field isn't sent with it
        var floor = new FakeFloor();
        floor.SetMark("B", Marks.SleepingRoom, new(true, 1));
        var read = InteriorReader.Read(floor.Model());
        Assert.NotNull(Room(read, "B")["floor"]);
        Assert.Single(Room(read, "B")["holes"]!.AsArray());
        Assert.Null(FakeFloor.Note(read, "B", "floor"));
        Assert.Equal("a column or a chase inside it (a hole in its outline) isn't taken off its floor area yet",
                     FakeFloor.Part(read, "rooms", "B")!["floor_area_not_read"]!.GetValue<string>());
        // the same room not marked a sleeping room: its holes as before, nothing said
        Assert.Null(Room(InteriorReader.Read(new FakeFloor().Model()), "B")["floor_area_not_read"]);
    }

    [Fact]
    public void Anything_a_person_may_stand_or_sleep_on_still_leaves_a_bedrooms_floor_out()
    {
        // never a false pass. A platform, a loft or a 5 ft landing drawn as a Floor: people stand on it, the floor left out
        // as in any room (now with that reason). Fails if a sleeping room walks round them
        var probe = new FakeFloor();
        foreach (var (name, at, z0, z1) in new[]
                 {
                     ("Platform", new List<(double X, double Y)> { (12, 1), (14.5, 1), (14.5, 3.5), (12, 3.5) }, 0.0, 1.0),
                     ("Sleeping loft", new List<(double X, double Y)> { (12, 1), (18, 1), (18, 7), (12, 7) }, 7.0, 7.5),
                     ("Landing", new List<(double X, double Y)> { (16, 0), (19, 0), (19, 3), (16, 3) }, 0.0, 5.0),
                 })
        {
            var read = Bedroom(new NearbyElement("built", "OST_Floors", name, Faces: probe.Prism(at, z0, z1)));
            Assert.Null(Room(read, "A")["floor"]);
            Assert.Contains("something people may stand on stands inside it", FakeFloor.Note(read, "A", "floor"));
        }
        // stricter in a bedroom: a generic model with a top a person may lie on, 5 ft up over its own solid body (a loft
        // bed, a top bunk), which the 4 ft platform test doesn't see, so it is walked round in an office. Fails if a
        // sleeping room walks round it
        var bunk = new NearbyElement("bunk", "OST_GenericModel", "Loft bed", Faces: probe.Prism([(12, 1), (15.25, 1), (15.25, 7.5), (12, 7.5)], 0, 5));
        var office = InteriorReader.Read(With(bunk).Model());
        Assert.NotNull(Room(office, "A")["floor"]);
        Assert.Null(FakeFloor.Note(office, "A", "obstructions"));
        var bedroom = Bedroom(bunk);
        Assert.Null(Room(bedroom, "A")["floor"]);
        Assert.Equal("something a person may sleep on stands in this sleeping room: GenericModel \"Loft bed\": its tops span 24 in or more both ways, " +
                     "a top a person may lie on (a bunk, a loft bed or a sleeping platform isn't walked round)", FakeFloor.Note(bedroom, "A", "floor"));
        // the same at 7 ft, wholly above the band's 80 in (a loft bed over a desk drawn as one solid): refused too
        Assert.Null(Room(Bedroom(bunk with { Faces = probe.Prism([(12, 1), (15.25, 1), (15.25, 7.5), (12, 7.5)], 0, 7) }), "A")["floor"]);
        // a generic model drawn in plan alone (no 3D faces): how high it is isn't known, so refused in a bedroom
        var flat = new FakeFloor();
        var planOnly = Bedroom(new NearbyElement("gm-2d", "OST_GenericModel", "Box-2D", Faces: [], Box: new RevitBox(flat.Fake.Place(12, 1, 0), flat.Fake.Place(14, 3, 3))), flat);
        Assert.Null(Room(planOnly, "A")["floor"]);
        Assert.Contains("whether a person may sleep on it isn't known", FakeFloor.Note(planOnly, "A", "floor"));
        // a wall standing in a bedroom (it may make two bedrooms) still leaves the floor out, as before
        var wall = Bedroom(new NearbyElement("wall-in", "OST_Walls", "Partition", Faces: probe.Prism([(8, 5), (14, 5), (14, 6), (8, 6)], 0, 10)));
        Assert.Null(Room(wall, "A")["floor"]);
        Assert.Contains("something stands inside its outline without bounding it (Walls \"Partition\"", FakeFloor.Note(wall, "A", "floor"));
    }

    [Fact]
    public void Only_what_leaves_the_floor_out_is_named()
    {
        // the live eval of GOD-14 (P3): a kitchen's floor was left out for a door standing in it, and the note named the
        // range beside it too, which is walked round. Only what leaves the floor out is named. Fails if all that stands
        // in it is named again
        var floor = With(new NearbyElement("range", "OST_MechanicalEquipment", "Range", Faces: new FakeFloor().Prism([(14, 1), (16.5, 1), (16.5, 3.17), (14, 3.17)], 0, 3)));
        With(new NearbyElement("door-x", "OST_Doors", "Door", Faces: floor.Prism([(8, 5), (11, 5), (11, 5.2), (8, 5.2)], 0, 7)), floor);
        var read = InteriorReader.Read(floor.Model());
        Assert.Null(Room(read, "A")["floor"]);
        var note = FakeFloor.Note(read, "A", "floor");
        Assert.Contains("something stands inside its outline without bounding it (Doors \"Door\")", note);
        Assert.DoesNotContain("Range", note);
    }

    [Fact]
    public void Whatever_stands_on_a_floor_drawn_in_plan_alone_is_never_walked_through()
    {
        // GOD-14 (c), a false-pass risk: a generic model, a column, an electrical fixture or a sign drawn in plan alone
        // (no 3D faces) was skipped as nothing drawn, so routes walked through it and could come out shorter than they
        // are. Now it is read by its plan drawing like any other, and refused when that isn't read. Fails if plan-only
        // elements of these categories are skipped again
        foreach (var category in new[] { "OST_GenericModel", "OST_Columns", "OST_ElectricalFixtures", "OST_Signage", "OST_StructuralColumns" })
        {
            var floor = new FakeFloor();
            floor.AddOver("A", new NearbyElement("plan-only", category, "Box-2D", Faces: [],
                                                 Box: new RevitBox(floor.Fake.Place(12, 1, 0), floor.Fake.Place(14, 3, 3))));
            // its drawing not read: refused, never walked through
            var read = InteriorReader.Read(floor.Model());
            Assert.Null(Room(read, "A")["obstructions"]);
            Assert.Contains("its plan lines weren't read", FakeFloor.Note(read, "A", "obstructions"));
            // its drawing read: sent with it, the route code working its outline out
            List<(double X, double Y)> box = [(12, 1), (14, 1), (14, 3), (12, 3)];
            floor.PlanSymbols = new()
            {
                ["plan-only"] = new PlanSymbol(box.Select((p, k) => new PlanLine([floor.Fake.Place(p.X, p.Y, 0), floor.Fake.Place(box[(k + 1) % 4].X, box[(k + 1) % 4].Y, 0)],
                                                                                  "Generic Models", true)).ToList(), []),
            };
            read = InteriorReader.Read(floor.Model());
            var drawn = Assert.Single(Room(read, "A")["obstructions"]!.AsArray(), o => o!["plan_lines"] is not null)!;
            Assert.Equal(4, drawn["plan_lines"]!.AsArray().Count);
            Assert.Equal([], RouteTests.Routes(read)["stories"]!.AsObject().SelectMany(x => x.Value!.AsArray()).Select(x => x!.GetValue<string>()));
        }
    }

    [Fact]
    public void A_refrigerator_drawn_in_plan_as_a_box_with_an_x_is_read_as_that_box()
    {
        // GOD-14 (e), Ben: "Gordium doesn't know a refrigerator is a refrigerator, it thinks it's a hole in the ground".
        // A refrigerator drawn in plan alone, 3 by 2.5 ft, with an X corner to corner: sent as equipment with its
        // drawing, and the route code reads it as the box (floor._symbol's appliance X), so the story is measured.
        // Fails if the route code refuses it as maybe floor again
        var floor = new FakeFloor();
        floor.AddOver("A", new NearbyElement("fridge", "OST_SpecialityEquipment", "Refrigerator-2D", Faces: [],
                                             Box: new RevitBox(floor.Fake.Place(12, 1, 0), floor.Fake.Place(15, 3.5, 6))));
        List<(double X, double Y)> box = [(12, 1), (15, 1), (15, 3.5), (12, 3.5)];
        PlanLine Line((double X, double Y) a, (double X, double Y) b) =>
            new([floor.Fake.Place(a.X, a.Y, 0), floor.Fake.Place(b.X, b.Y, 0)], "Specialty Equipment", true);
        floor.PlanSymbols = new()
        {
            ["fridge"] = new PlanSymbol([.. box.Select((p, k) => Line(p, box[(k + 1) % 4])), Line(box[0], box[2]), Line(box[1], box[3])], []),
        };
        var read = InteriorReader.Read(floor.Model());
        var fridge = Assert.Single(Room(read, "A")["obstructions"]!.AsArray(), o => o!["plan_lines"] is not null)!;
        Assert.Equal("equipment", fridge["kind"]!.GetValue<string>());
        Assert.Equal([], RouteTests.Routes(read)["stories"]!.AsObject().SelectMany(x => x.Value!.AsArray()).Select(x => x!.GetValue<string>()));
    }

    [Fact]
    public void A_refrigerator_with_a_rounded_top_over_the_hole_its_faces_leave_is_walked_round()
    {
        // GOD-14 (e), cause 1: a refrigerator drawn in 3D as a shell (its inside hollow), its top's corners rounded with
        // curves the add-in sends by their starts alone (an imported family). Cut through the band, its bottom is a ring
        // round a 30 by 26 in hole; its top covers the hole, but a top with curves not read exactly counted as covering
        // nothing, so the room was refused ("a hole a person may stand in"). Now the top covers by its triangles' union,
        // the hole at least half the longest chord inside it. Fails if such a top covers nothing again
        var floor = new FakeFloor();
        var read = InteriorReader.Read(Fridge(floor, westInset: 3.0 / 12).Model());
        Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
        Assert.True(TakenOut(Room(read, "A"), 14, 1, 17, 3 + 8.0 / 12));             // the whole refrigerator, hole too
        // Revit's triangles in single precision, their corners 1e-5 ft off the top's straight sides: those sides are
        // still straight, never chords (with a 1e-6 ft test, a whole side counted as a chord, its half the margin)
        floor = new FakeFloor();
        read = InteriorReader.Read(Fridge(floor, westInset: 3.0 / 12, jitter: 1e-5).Model());
        Assert.Null(FakeFloor.Note(read, "A", "obstructions"));

        // never taken larger than the top: a hole reaching within 1/4 in of the top's outline (less than half its longest
        // chord, 0.39 in, which an arc bending in may lie inside its chord by) isn't taken as covered: refused
        floor = new FakeFloor();
        read = InteriorReader.Read(Fridge(floor, westInset: 0.25 / 12).Model());
        Assert.Contains("has a hole a person may stand in", FakeFloor.Note(read, "A", "obstructions"));
    }

    /// <summary>The top's corner radius (ft): 2 in.</summary>
    private const double RoundR = 2.0 / 12;

    /// <summary>A refrigerator 3 by 2 2/3 ft at x 14 to 17, y 1 to 3 2/3, 5.5 ft tall, as Revit cuts it to the band: its
    /// bottom a ring round a hole 3 in in from its sides (<paramref name="westInset"/> from its west side), its top's
    /// corners rounded (curves sent by their starts, with the top's triangles).</summary>
    private static FakeFloor Fridge(FakeFloor floor, double westInset, double jitter = 0)
    {
        Xyz At(double x, double y, double z) => floor.Fake.Place(x, y, z);
        const double x0 = 14, y0 = 1, x1 = 17, y1 = 3 + 8.0 / 12, top = 5.5, r = RoundR;
        List<(double X, double Y)> outer = [(x0, y0), (x1, y0), (x1, y1), (x0, y1)];
        const double In = 3.0 / 12;
        List<(double X, double Y)> hole = [(x0 + westInset, y0 + In), (x0 + westInset, y1 - In), (x1 - In, y1 - In), (x1 - In, y0 + In)];
        var bottom = new SurfaceRecord(true, At(0, 0, -1) - At(0, 0, 0),
            [outer.Select(q => new LoopCurve(At(q.X, q.Y, InteriorReader.Sixteenth), true)).ToList(),
             hole.Select(q => new LoopCurve(At(q.X, q.Y, InteriorReader.Sixteenth), true)).ToList()],
            [.. outer.Concat(hole).Select(q => At(q.X, q.Y, InteriorReader.Sixteenth))]);
        // the top's outline: four lines and four quarter circles (each sent by its start alone), and Revit's triangles,
        // a fan from its middle over the outline with each corner in 4 chords
        (double X, double Y)[] centres = [(x1 - r, y0 + r), (x1 - r, y1 - r), (x0 + r, y1 - r), (x0 + r, y0 + r)];
        var rim = new List<(double X, double Y)>();
        var loop = new List<LoopCurve>();
        for (var c = 0; c < 4; c++)
        {
            var a0 = -Math.PI / 2 + c * Math.PI / 2;
            var arc = Enumerable.Range(0, 5).Select(i => (X: centres[c].X + r * Math.Cos(a0 + Math.PI / 2 * i / 4), Y: centres[c].Y + r * Math.Sin(a0 + Math.PI / 2 * i / 4))).ToList();
            loop.Add(new LoopCurve(At(arc[0].X, arc[0].Y, top), false));             // the corner's arc
            loop.Add(new LoopCurve(At(arc[4].X, arc[4].Y, top), true));              // the side after it
            rim.AddRange(arc);
        }
        var mid = ((x0 + x1) / 2, (y0 + y1) / 2);
        Xyz Off(double x, double y) => At(x + jitter, y - jitter, top);
        var tris = rim.Select((p, i) => new[] { Off(mid.Item1, mid.Item2), Off(p.X, p.Y), Off(rim[(i + 1) % rim.Count].X, rim[(i + 1) % rim.Count].Y) })
                      .Where(t => !(Math.Abs(t[1].X - t[2].X) < 1e-12 && Math.Abs(t[1].Y - t[2].Y) < 1e-12)).ToList();
        var lid = new SurfaceRecord(true, At(0, 0, 1) - At(0, 0, 0), [loop], loop.Select(c => c.Start).ToList(), tris);
        floor.AddOver("A", new NearbyElement("fridge", "OST_SpecialityEquipment", "Refrigerator", Faces: [bottom, lid]) { Banded = [bottom, lid] });
        return floor;
    }

    /// <summary>The obstructions of a room sent for one hung element (its id), and their area in plan (each outline's
    /// less its holes').</summary>
    private static (int Count, double Area) Hung(JsonObject room, string id)
    {
        static List<P2> Ring(JsonNode? r) => r!.AsArray().Select(p => new P2(p![0]!.GetValue<double>(), p[1]!.GetValue<double>())).ToList();
        var got = room["obstructions"]!.AsArray().Where(o => o!["hung"]?.GetValue<string>() == id).ToList();
        return (got.Count, got.Sum(o => PlanGeometry.Area(Ring(o!["outline"])) - (o["holes"]?.AsArray().Sum(h => PlanGeometry.Area(Ring(h))) ?? 0)));
    }

    private static List<string> Stops(InteriorReadResult read) =>
        RouteTests.Routes(read)["stories"]!.AsObject().SelectMany(x => x.Value!.AsArray()).Select(x => x!.GetValue<string>()).ToList();

    [Fact]
    public void What_stands_off_the_floor_over_bare_floor_is_measured_both_ways_never_refused()
    {
        // GOD-14 (d), a false-pass risk: casework and equipment hung off the floor were taken out of the floor unchecked,
        // so floor a person may be under went unmeasured (the most remote point missed by up to a cabinet's depth). Review
        // round 1: refusing the room for it hid most bathrooms and kitchens (a wall-hung lavatory, a grab bar). Now its
        // footprint over bare floor is sent `hung`: walked round, and measured taken as floor too (the route code's
        // pieces measured both ways). Fails if hung casework is refused again, or sent as a plain obstruction (no `hung`)
        // a vanity hung 12 in above the floor, over bare floor: read, its whole footprint sent hung
        var floor = new FakeFloor();
        floor.AddOver("A", new NearbyElement("vanity", "OST_Casework", "Wall-hung vanity", Faces: floor.Prism([(12, 0), (16, 0), (16, 2), (12, 2)], 1, 3)));
        var read = InteriorReader.Read(floor.Model());
        Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
        Assert.Equal(8, Hung(Room(read, "A"), "vanity").Area, 9);
        Assert.True(TakenOut(Room(read, "A"), 12, 0, 16, 2));
        Assert.Equal([], Stops(read));
        // so is hung equipment (a wall-hung water heater), and a pendant light 6 ft up over bare floor
        foreach (var (category, z0) in new[] { ("OST_MechanicalEquipment", 3.0), ("OST_LightingFixtures", 6.0) })
        {
            floor = new FakeFloor();
            floor.AddOver("A", new NearbyElement("hung", category, "Hung", Faces: floor.Prism([(12, 0), (13.5, 0), (13.5, 1.5), (12, 1.5)], z0, z0 + 0.5)));
            read = InteriorReader.Read(floor.Model());
            Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
            Assert.Equal(2.25, Hung(Room(read, "A"), "hung").Area, 9);
        }
        // a wall cabinet over a base cabinet, a lamp on the desk: each stands over what reaches the floor, walked round,
        // nothing of them sent hung (the floor under them is the base's and the desk's)
        floor = new FakeFloor();
        floor.AddOver("A", new NearbyElement("upper", "OST_Casework", "Wall cabinet", Faces: floor.Prism([(12, 0), (16, 0), (16, 1), (12, 1)], 4.5, 7)));
        floor.AddOver("A", new NearbyElement("base", "OST_Casework", "Base cabinet", Faces: floor.Prism([(12, 0), (16, 0), (16, 2), (12, 2)], 0, 3)));
        floor.AddOver("A", new NearbyElement("lamp", "OST_LightingFixtures", "Desk lamp", Faces: floor.Prism([(3, 2.5), (3.5, 2.5), (3.5, 3), (3, 3)], 2.5, 4)));
        read = InteriorReader.Read(floor.Model());
        Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
        Assert.True(TakenOut(Room(read, "A"), 12, 0, 16, 2));
        Assert.DoesNotContain(Room(read, "A")["obstructions"]!.AsArray(), o => o!["hung"] is not null);
        // the wall cabinet 2 in wider than the base: the strip under it alone is bare floor, sent hung
        floor = new FakeFloor();
        floor.AddOver("A", new NearbyElement("upper", "OST_Casework", "Wall cabinet", Faces: floor.Prism([(12, 0), (16 + 2.0 / 12, 0), (16 + 2.0 / 12, 1), (12, 1)], 4.5, 7)));
        floor.AddOver("A", new NearbyElement("base", "OST_Casework", "Base cabinet", Faces: floor.Prism([(12, 0), (16, 0), (16, 2), (12, 2)], 0, 3)));
        read = InteriorReader.Read(floor.Model());
        Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
        Assert.Equal(2.0 / 12, Hung(Room(read, "A"), "upper").Area, 9);
        Assert.True(TakenOut(Room(read, "A"), 12, 0, 16 + 2.0 / 12, 1));
        // a countertop 1 in deeper than its base cabinet (its own element, 34.8 to 36 in up): read, the 1-in strip hung
        floor = new FakeFloor();
        floor.AddOver("A", new NearbyElement("base", "OST_Casework", "Base cabinet", Faces: floor.Prism([(12, 0), (16, 0), (16, 2), (12, 2)], 0, 2.9)));
        floor.AddOver("A", new NearbyElement("top", "OST_Casework", "Countertop", Faces: floor.Prism([(12, 0), (16, 0), (16, 2 + 1.0 / 12), (12, 2 + 1.0 / 12)], 2.9, 3)));
        read = InteriorReader.Read(floor.Model());
        Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
        Assert.Equal(4.0 / 12, Hung(Room(read, "A"), "top").Area, 9);
        Assert.True(TakenOut(Room(read, "A"), 12, 0, 16, 2 + 1.0 / 12));
        Assert.Equal([], Stops(read));
        // a wall cabinet over a base cabinet drawn in plan alone: read, the cabinet sent hung (the base's outline is the
        // route code's to work out from its drawing), the base with its drawing
        floor = new FakeFloor();
        floor.AddOver("A", new NearbyElement("upper", "OST_Casework", "Wall cabinet", Faces: floor.Prism([(12, 0), (16, 0), (16, 1), (12, 1)], 4.5, 7)));
        floor.AddOver("A", new NearbyElement("base-2d", "OST_Casework", "Base cabinet-2D", Faces: [],
                                             Box: new RevitBox(floor.Fake.Place(12, 0, 0), floor.Fake.Place(16, 2, 3))));
        List<(double X, double Y)> box = [(12, 0), (16, 0), (16, 2), (12, 2)];
        floor.PlanSymbols = new()
        {
            ["base-2d"] = new PlanSymbol(box.Select((q, k) => new PlanLine([floor.Fake.Place(q.X, q.Y, 0), floor.Fake.Place(box[(k + 1) % 4].X, box[(k + 1) % 4].Y, 0)],
                                                                            "Casework", true)).ToList(), []),
        };
        read = InteriorReader.Read(floor.Model());
        Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
        Assert.Equal(4, Hung(Room(read, "A"), "upper").Area, 9);
        Assert.Single(Room(read, "A")["obstructions"]!.AsArray(), o => o!["plan_lines"] is not null);
        Assert.Equal([], Stops(read));
    }

    [Fact]
    public void A_wall_hung_lavatory_and_grab_bar_are_read_and_the_floor_under_them_is_measured()
    {
        // review round 1's room: a wall-hung lavatory 30 in up and a grab bar beside it, over bare floor in office A's
        // corner. Read (never "stands off its floor"), and the travel figure covers a point under the lavatory: at least
        // the route from it with the lavatory taken as floor (nothing hides it). Fails if hung pieces refuse the room
        // again, or are sent solid alone (the point under the lavatory never sampled)
        var floor = new FakeFloor();
        floor.AddOver("A", new NearbyElement("lav", "OST_PlumbingFixtures", "Wall-hung lavatory", Faces: floor.Prism([(16, 0), (20, 0), (20, 2.5), (16, 2.5)], 2.5, 3)));
        floor.AddOver("A", new NearbyElement("bar", "OST_SpecialityEquipment", "Grab bar", Faces: floor.Prism([(13, 0), (15.5, 0), (15.5, 0.125), (13, 0.125)], 2.75, 2.9)));
        var read = InteriorReader.Read(floor.Model());
        Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
        Assert.Equal(10, Hung(Room(read, "A"), "lav").Area, 9);
        // the grab bar, 1.5 in out of the wall, is sent solid, no piece measured again (the live eval's P2: a thing on a
        // wall standing out of it 4 in or less; it still narrows the measured width, Gordium's cautious reading)
        Assert.Equal(0, Hung(Room(read, "A"), "bar").Count);
        Assert.Contains(Room(read, "A")["obstructions"]!.AsArray(), o => o!["hung"] is null && o["outline"]!.AsArray().Any(q => Math.Abs(q![0]!.GetValue<double>() - 13) < 1e-9));
        const string code = """
            import json, sys
            from model_measurement.routes import floor, paths, remote
            from model_measurement.routes.stops import Stop
            with open(sys.argv[1], encoding="utf-8") as f:
                d = json.load(f)
            got = floor.read(d)
            out = {}
            for k, s in got.stories.items():
                try:
                    r = remote.farthest(paths.StoryRoutes(s))
                    out[k] = {"figure": r.figure, "part": r.part,
                              "pieces": sorted(n for x in s.rooms.values() if x is not None for n, _ in x.plan_pieces)}
                except Stop as e:
                    out[k] = {"stop": e.reason}
            print(json.dumps(out))
            """;
        var path = Path.Combine(Path.GetTempPath(), $"gordium_hung_{Guid.NewGuid():N}.json");
        File.WriteAllText(path, read.Interior.ToJsonString());
        JsonObject story;
        try
        {
            story = Assert.Single(JsonNode.Parse(Env.RunCode(code, path))!.AsObject()).Value!.AsObject();
        }
        finally
        {
            File.Delete(path);
        }
        Assert.Null(story["stop"]);
        var pieces = story["pieces"]!.AsArray().Select(x => x!.GetValue<string>()).ToList();
        var piece = Assert.Single(pieces);              // one piece an element, measured taken as floor (the bar: none)
        Assert.EndsWith(" hung over its floor", piece, StringComparison.Ordinal);
        Assert.Contains("Wall-hung lavatory", piece, StringComparison.Ordinal);
        // the route from a point under the lavatory, with the lavatory taken as floor (the room with nothing hung)
        var plain = InteriorReader.Read(new FakeFloor().Model());
        var under = RouteTests.Routes(plain, new() { ["under"] = (19.5, 0.5) })["routes"]!["under"]!["length"]!.GetValue<double>();
        Assert.True(story["figure"]!.GetValue<double>() >= under - 1e-9, $"{story["figure"]} < {under}");
    }

    [Fact]
    public void A_column_standing_in_a_room_is_walked_round_by_both_readers()
    {
        // a column that doesn't bound the room, found standing in it: the floor kept, its footprint taken out whole
        var floor = With(new NearbyElement("col-x", "OST_Columns", "Column", Faces: new FakeFloor().Prism([(12, 5), (13, 5), (13, 6), (12, 6)], 0, 10)));
        var read = InteriorReader.Read(floor.Model());
        Assert.NotNull(Room(read, "A")["floor"]);
        Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
        Assert.True(TakenOut(Room(read, "A"), 12, 5, 13, 6));
    }

    [Fact]
    public void The_category_decides_never_the_name()
    {
        // a generic model named "Refrigerator", a box 4 by 4 ft and 18 in high: what a generic model is isn't known, so
        // its open top is a platform a person may stand on whatever it is called: refused
        var floor = With(new NearbyElement("gm", "OST_GenericModel", "Refrigerator", Faces: new FakeFloor().Prism([(12, 1), (16, 1), (16, 5), (12, 5)], 0, 1.5)));
        Assert.Contains("a platform or steps a person may stand on", FakeFloor.Note(InteriorReader.Read(floor.Model()), "A", "obstructions"));
        // and a column named "Not a column, ignore" is still walked round as a column
        floor = With(new NearbyElement("col", "OST_Columns", "Not a column, ignore", Faces: new FakeFloor().Prism([(12, 5), (13, 5), (13, 6), (12, 6)], 0, 10)));
        Assert.True(TakenOut(Room(InteriorReader.Read(floor.Model()), "A"), 12, 5, 13, 6));
    }

    [Fact]
    public void An_obstacle_only_makes_a_route_longer_never_shorter()
    {
        // the safety invariant: what stands on a floor only takes floor away or blocks a route, never adds floor or clears
        // one. A range across the way from the room's far corner to its door: the route round it is no shorter than the
        // route with nothing there
        var plain = InteriorReader.Read(new FakeFloor().Model());
        var floor = With(new NearbyElement("range", "OST_MechanicalEquipment", "Range", Faces: new FakeFloor().Prism([(12, 3.5), (16.5, 3.5), (16.5, 6), (12, 6)], 0, 3)));
        var blocked = InteriorReader.Read(floor.Model());
        Assert.True(TakenOut(Room(blocked, "A"), 12, 3.5, 16.5, 6));
        var from = new Dictionary<string, (double X, double Y)> { ["far corner"] = (18, 2) };
        var before = RouteTests.Routes(plain, from)["routes"]!["far corner"]!["length"]!.GetValue<double>();
        var after = RouteTests.Routes(blocked, from)["routes"]!["far corner"]!["length"]!.GetValue<double>();
        Assert.True(after >= before - 1e-9, $"{after} < {before}");
        Assert.True(after > before + 1, $"the range should lengthen the route: {after} vs {before}");
    }

    // ---- GOD-14 B: low built-ins drawn as Floors ------------------------------------------------------------------

    /// <summary>Office A with a Floor element standing in it (found by Revit's solid test), a prism of this plan from
    /// <paramref name="z0"/> to <paramref name="z1"/> ft over its floor.</summary>
    private static InteriorReadResult Built(string name, List<(double X, double Y)> at, double z0, double z1)
    {
        var floor = new FakeFloor();
        return InteriorReader.Read(With(new NearbyElement("built", "OST_Floors", name, Faces: floor.Prism(at, z0, z1)), floor).Model());
    }

    [Fact]
    public void A_low_built_in_drawn_as_a_floor_is_walked_round_and_its_rooms_floor_kept()
    {
        // GOD-14 B: a shower seat or a plant shelf drawn as a Floor was read as floor people stand on, so the room's floor
        // was left out ("something people may stand on stands inside it"). One with no top a person may stand on (under
        // 24 in across one way) stands in the room as shelving does: its floor kept, walked round. Fails if a Floor is
        // never allowed to stand in a room again, or if the route reader doesn't read it (no obstruction)
        foreach (var (name, at, high) in new[]
                 {
                     ("Shower seat", new List<(double X, double Y)> { (17, 0), (20, 0), (20, 1.25), (17, 1.25) }, 1.5),   // 15 in deep, 18 in up
                     ("Plant shelf", new List<(double X, double Y)> { (12, 0), (18, 0), (18, 1), (12, 1) }, 2.5),          // 12 in deep, 30 in up
                 })
        {
            var read = Built(name, at, 0, high);
            Assert.NotNull(Room(read, "A")["floor"]);
            Assert.Null(FakeFloor.Note(read, "A", "floor"));
            Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
            Assert.True(TakenOut(Room(read, "A"), at[0].X, at[0].Y, at[2].X, at[2].Y), name);
            Assert.Equal([], Stops(read));
        }
    }

    [Fact]
    public void A_floor_element_a_person_may_stand_on_still_leaves_the_rooms_floor_out()
    {
        // never a false pass: anything a person could stand on is never taken out of the floor walked. Each of these is
        // floor people stand on, so the room's floor is left out as before. Fails if a Floor is walked round on its
        // footprint alone (the platform, the stage), its low tops alone (the 5 ft landing: no low top, its top a deck
        // 3 ft across both ways), or its being in the band at all (the loft)
        foreach (var (name, at, z0, z1) in new[]
                 {
                     ("Platform", new List<(double X, double Y)> { (12, 1), (14.5, 1), (14.5, 3.5), (12, 3.5) }, 0.0, 1.0),   // 30 by 30 in, 1 ft up
                     ("Stage", new List<(double X, double Y)> { (8, 1), (18, 1), (18, 7), (8, 7) }, 0.0, 2.0),                 // 10 by 6 ft, 2 ft up
                     ("Landing", new List<(double X, double Y)> { (16, 0), (19, 0), (19, 3), (16, 3) }, 0.0, 5.0),            // 3 by 3 ft, 5 ft up, solid
                     ("Loft", new List<(double X, double Y)> { (12, 1), (18, 1), (18, 7), (12, 7) }, 7.0, 7.5),               // 6 by 6 ft, 7 ft up
                 })
        {
            var read = Built(name, at, z0, z1);
            Assert.Null(Room(read, "A")["floor"]);
            Assert.Contains("something people may stand on stands inside it", FakeFloor.Note(read, "A", "floor"));
        }
    }

    [Fact]
    public void A_floor_covering_the_whole_room_inches_up_is_still_the_rooms_floor_never_walked_round()
    {
        // the restaurant model's Furnace room: a Floor covering the whole room 6.25 in up (220 rows) is the floor people
        // stand on, its room's Base Offset likely wrong: never walked round as a built-in. What it gives: the floor left
        // out, with what to fix. Fails if the whole-room slab is read as a built-in
        var read = Built("Generic 6\"", [(-1, -1), (21, -1), (21, 10.5), (-1, 10.5)], -1, 6.25 / 12);
        Assert.Null(Room(read, "A")["floor"]);
        Assert.Contains("covers the whole room 6.25 in above the floor its level and offset give: if it is this room's floor, set the Room's Base Offset",
                        FakeFloor.Note(read, "A", "floor"));
    }

    [Fact]
    public void A_floating_built_in_drawn_as_a_floor_is_measured_under_both_ways()
    {
        // a seat 15 in deep hung on the wall, 18 to 20 in up, nothing under it: walked round as any hung thing is, the
        // floor under it measured both ways (sent hung), never refused and never hidden. Fails if it is refused, or sent
        // as a plain obstruction
        var read = Built("Bench", [(17, 0), (20, 0), (20, 1.25), (17, 1.25)], 1.5, 1.67);
        Assert.NotNull(Room(read, "A")["floor"]);
        Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
        Assert.Equal(3 * 1.25, Hung(Room(read, "A"), "built").Area, 9);
        Assert.Equal([], Stops(read));
    }

    /// <summary>Office A with these Floor elements standing in it, each a prism of its plan from 0 up to its height.</summary>
    private static InteriorReadResult Builts(params (string Id, List<(double X, double Y)> At, double High)[] all)
    {
        var floor = new FakeFloor();
        foreach (var (id, at, high) in all)
            With(new NearbyElement(id, "OST_Floors", id, Faces: floor.Prism(at, 0, high)), floor);
        return InteriorReader.Read(floor.Model());
    }

    [Fact]
    public void Floors_that_make_a_surface_together_are_judged_together()
    {
        // #505 review round 1, a false pass: a platform drawn as two Floor strips side by side (20 in by 6 ft each, 12 in
        // up: 40 in by 6 ft together), or riser tiers one Floor each (22 in deep, each 16 in higher), passed one by one, so
        // the surface they make was taken out of the floor walked. Floors whose tops come nearer each other than 24 in are
        // judged together: these leave the room's floor out. Fails if each Floor is judged alone again
        var strips = Builts(("strip-1", [(12, 1), (13.67, 1), (13.67, 7), (12, 7)], 1.0),
                            ("strip-2", [(13.67, 1), (15.33, 1), (15.33, 7), (13.67, 7)], 1.0));
        Assert.Null(Room(strips, "A")["floor"]);
        Assert.Contains("something people may stand on stands inside it", FakeFloor.Note(strips, "A", "floor"));
        var tiers = Builts(("tier-1", [(10, 1), (16, 1), (16, 1 + 22.0 / 12), (10, 1 + 22.0 / 12)], 16.0 / 12),
                           ("tier-2", [(10, 1 + 22.0 / 12), (16, 1 + 22.0 / 12), (16, 1 + 44.0 / 12), (10, 1 + 44.0 / 12)], 32.0 / 12),
                           ("tier-3", [(10, 1 + 44.0 / 12), (16, 1 + 44.0 / 12), (16, 1 + 66.0 / 12), (10, 1 + 66.0 / 12)], 4.0));
        Assert.Null(Room(tiers, "A")["floor"]);
        Assert.Contains("something people may stand on stands inside it", FakeFloor.Note(tiers, "A", "floor"));
    }

    [Fact]
    public void Shower_seats_apart_or_in_a_row_too_narrow_to_stand_on_are_still_walked_round()
    {
        // the control: two shower seats 4.5 ft apart or more (never joined), and two in a row along a wall with a 6 in
        // gap between their ends (joined, under 24 in apart, but 15 in deep together, 6.5 ft long): nothing a person may
        // stand on, so each is walked round and the room's floor kept. Fails if Floors are joined whatever their
        // distance, or refused whenever there are two
        foreach (var read in new[]
                 {
                     Builts(("seat-1", [(17, 0), (20, 0), (20, 1.25), (17, 1.25)], 1.5), ("seat-2", [(8, 8.25), (11, 8.25), (11, 9.5), (8, 9.5)], 1.5)),
                     Builts(("seat-1", [(17, 0), (20, 0), (20, 1.25), (17, 1.25)], 1.5), ("seat-2", [(13.5, 0), (16.5, 0), (16.5, 1.25), (13.5, 1.25)], 1.5)),
                 })
        {
            Assert.NotNull(Room(read, "A")["floor"]);
            Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
            Assert.True(TakenOut(Room(read, "A"), 17, 0, 20, 1.25));
        }
    }

    /// <summary>Office A with these elements standing in it, each a prism of its plan from 0 up to its height.</summary>
    private static InteriorReadResult Standing(params (string Id, string Category, List<(double X, double Y)> At, double High)[] all)
    {
        var floor = new FakeFloor();
        foreach (var (id, category, at, high) in all)
            With(new NearbyElement(id, category, id, Faces: floor.Prism(at, 0, high)), floor);
        return InteriorReader.Read(floor.Model());
    }

    private static List<(double X, double Y)> Strip(double x0, double x1) => [(x0, 1), (x1, 1), (x1, 7), (x0, 7)];

    [Fact]
    public void Tops_nearer_than_24_in_are_one_surface_farther_are_not()
    {
        // #505 review round 2: the join distance is the route reader's own 24 in (a slot under 24 in in one top is one
        // surface, RouteReader.Stand). Two 20 in by 6 ft strips 12 in up, 23 in apart: one platform, the floor left out;
        // 25 in apart: two strips, each walked round. Fails if the distance goes back to 12 in (23 in kept) or grows past
        // 24 in (25 in refused)
        var near = Standing(("strip-1", "OST_Floors", Strip(10, 10 + 20.0 / 12), 1.0),
                            ("strip-2", "OST_Floors", Strip(10 + 43.0 / 12, 10 + 63.0 / 12), 1.0));
        Assert.Null(Room(near, "A")["floor"]);
        var far = Standing(("strip-1", "OST_Floors", Strip(10, 10 + 20.0 / 12), 1.0),
                           ("strip-2", "OST_Floors", Strip(10 + 45.0 / 12, 10 + 65.0 / 12), 1.0));
        Assert.NotNull(Room(far, "A")["floor"]);
        Assert.Null(FakeFloor.Note(far, "A", "obstructions"));
    }

    [Fact]
    public void A_floor_beside_a_generic_model_is_judged_with_it()
    {
        // #505 review round 2, a false pass: a Floor strip beside a Generic Model strip (20 in by 6 ft each, 12 in up)
        // passed piece by piece, a platform together. Open-ended things' low tops join Floors' (and each other's): the
        // floor is left out, saying why. Fails if only Floors are joined
        foreach (var other in new[] { "OST_GenericModel", "OST_Floors" })
        {
            var read = Standing(("strip-1", "OST_GenericModel", Strip(12, 12 + 20.0 / 12), 1.0),
                                ("strip-2", other, Strip(12 + 20.0 / 12, 12 + 40.0 / 12), 1.0));
            Assert.Null(Room(read, "A")["floor"]);
            Assert.Contains("a surface a person may stand on", FakeFloor.Note(read, "A", "floor"));
        }
        // two generic models 18 in deep, 5.5 ft apart (two benches across the room): never joined, each walked round
        var benches = Standing(("bench-1", "OST_GenericModel", [(12, 0), (16, 0), (16, 1.5), (12, 1.5)], 1.5),
                               ("bench-2", "OST_GenericModel", [(12, 7), (16, 7), (16, 8.5), (12, 8.5)], 1.5));
        Assert.NotNull(Room(benches, "A")["floor"]);
        Assert.Null(FakeFloor.Note(benches, "A", "obstructions"));
        Assert.True(TakenOut(Room(benches, "A"), 12, 0, 16, 1.5));
    }

    /// <summary>A generic model over this plan rectangle whose top is curved (not planar: a shallow dome, its triangles
    /// 12 in up at the edges, 13 in at the middle), on a flat underside at the band's foot, as Revit's cut gives it.</summary>
    private static NearbyElement CurvedTop(FakeFloor floor, string id, double x0, double x1)
    {
        const double y0 = 1, y1 = 7;
        double Z(double x, double y) => 1 + (1.0 / 12) * Math.Sin(Math.PI * (x - x0) / (x1 - x0)) * Math.Sin(Math.PI * (y - y0) / (y1 - y0));
        var tris = new List<Xyz[]>();
        for (var a = 0; a < 4; a++)
            for (var b = 0; b < 4; b++)
            {
                double xa = x0 + a * (x1 - x0) / 4, xb = x0 + (a + 1) * (x1 - x0) / 4, ya = y0 + b * (y1 - y0) / 4, yb = y0 + (b + 1) * (y1 - y0) / 4;
                tris.Add([floor.Fake.Place(xa, ya, Z(xa, ya)), floor.Fake.Place(xb, ya, Z(xb, ya)), floor.Fake.Place(xb, yb, Z(xb, yb))]);
                tris.Add([floor.Fake.Place(xa, ya, Z(xa, ya)), floor.Fake.Place(xb, yb, Z(xb, yb)), floor.Fake.Place(xa, yb, Z(xa, yb))]);
            }
        var top = new SurfaceRecord(false, floor.Fake.Place(0, 0, 1) - floor.Fake.Place(0, 0, 0), [], tris.SelectMany(t => t).Distinct().ToList(), tris);
        List<SurfaceRecord> faces = [top, floor.Face(new(0, 0, -1), [(x0, y0, InteriorReader.Sixteenth), (x1, y0, InteriorReader.Sixteenth),
                                                                    (x1, y1, InteriorReader.Sixteenth), (x0, y1, InteriorReader.Sixteenth)])];
        return new NearbyElement(id, "OST_GenericModel", id, Faces: faces) { Banded = faces };
    }

    [Fact]
    public void A_curved_top_is_joined_with_the_tops_beside_it_and_alone_still_walked_round()
    {
        // #505 review round 4, a false pass: the joined test read flat open tops alone (RouteReader.OpenTops), so a curved
        // top, which the platform test judges by its hull, joined nothing: a Floor strip beside a curved-top generic model,
        // or two curved-top generic models, 20 in by 6 ft each, 12 in up (40 in by 6 ft together), were walked round piece
        // by piece. Low curved tops (RouteReader.CurvedTops, the platform test's own reading) are joined too: these leave
        // the room's floor out. Fails if curved tops are left out of the joined test again
        var floor = new FakeFloor();
        With(new NearbyElement("strip", "OST_Floors", "strip", Faces: floor.Prism([(12, 1), (13.67, 1), (13.67, 7), (12, 7)], 0, 1.0)), floor);
        With(CurvedTop(floor, "dome", 13.67, 15.33), floor);
        var read = InteriorReader.Read(floor.Model());
        Assert.Null(Room(read, "A")["floor"]);
        Assert.Contains("a surface a person may stand on", FakeFloor.Note(read, "A", "floor"));

        floor = new FakeFloor();
        With(CurvedTop(floor, "dome-1", 12, 13.67), floor);
        With(CurvedTop(floor, "dome-2", 13.67, 15.33), floor);
        read = InteriorReader.Read(floor.Model());
        Assert.Null(Room(read, "A")["floor"]);
        Assert.Contains("a surface a person may stand on", FakeFloor.Note(read, "A", "floor"));

        // the control: one alone, 20 in across, is under 24 in one way, walked round by both readers (the platform test's
        // own curved reading unchanged: RouteReader.StandingProblem says nothing of it). Fails if a lone curved top is refused
        floor = new FakeFloor();
        With(CurvedTop(floor, "dome", 12, 13.67), floor);
        read = InteriorReader.Read(floor.Model());
        Assert.NotNull(Room(read, "A")["floor"]);
        Assert.Null(FakeFloor.Note(read, "A", "floor"));
        Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
        var room = new List<P2> { new(0, 0), new(20, 0), new(20, 9.5), new(0, 9.5) };
        Assert.Null(RouteReader.StandingProblem(floor.Model(), CurvedTop(floor, "dome", 12, 13.67), 0, room, new P2(0, 0)));
        // and 30 in across alone it is still refused by the platform test, as before
        floor = new FakeFloor();
        Assert.Contains("has a curved top", RouteReader.StandingProblem(floor.Model(), CurvedTop(floor, "dome", 12, 14.5), 0, room, new P2(0, 0)));
    }

    [Fact]
    public void A_hung_elements_bare_floor_is_sent_as_one_region_with_holes_never_one_piece_a_triangle()
    {
        // the live eval of GOD-14 (P1): an element's floor over bare floor went out one record per convex piece cut round
        // whatever reaches the floor under it (a restaurant bench: 100,449 pieces, a 98 MB request, Revit's read 141 s).
        // Its pieces are joined and sent one record a region, with holes where what reaches the floor stands inside
        // it: a counter 8 by 2 ft, 3 ft up, over two pedestals standing clear inside its footprint, is one record with
        // two holes, its area exactly the bare floor. Fails if the pieces go out one by one again (Subtract cuts round
        // each pedestal: 7 pieces)
        var floor = new FakeFloor();
        floor.AddOver("A", new NearbyElement("counter", "OST_Casework", "Counter", Faces: floor.Prism([(10, 3), (18, 3), (18, 5), (10, 5)], 3, 3.2)));
        foreach (var (id, x) in new[] { ("ped-1", 11.0), ("ped-2", 16.0) })
            floor.AddOver("A", new NearbyElement(id, "OST_Casework", "Pedestal", Faces: floor.Prism([(x, 3.5), (x + 1, 3.5), (x + 1, 4.5), (x, 4.5)], 0, 3)));
        var read = InteriorReader.Read(floor.Model());
        Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
        var (count, area) = Hung(Room(read, "A"), "counter");
        Assert.Equal(1, count);
        Assert.Equal(16 - 2, area, 9);
        var sent = Room(read, "A")["obstructions"]!.AsArray().Single(o => o!["hung"]?.GetValue<string>() == "counter")!;
        Assert.Equal(2, sent["holes"]!.AsArray().Count);
        Assert.Equal([], Stops(read));
    }

    [Fact]
    public void A_hung_element_whose_pieces_cant_be_joined_is_sent_solid_and_the_room_keeps_its_obstructions()
    {
        // the live re-run of #497: a grab bar's pieces over open floor in a restaurant's men's room couldn't be joined
        // (Overlay null), and the whole room was refused: its 141 obstructions and the story's routes lost. Now that
        // element's footprints are sent solid (the cautious side: nobody walks under it, so routes only lengthen and
        // widths only narrow, never a false pass), and the room keeps the rest. The counter over two pedestals, its
        // join made to fail: no stop, the counter sent solid (its whole 8 by 2 ft footprint, no `hung` record), the
        // pedestals and the desk still sent. Fails if the room is refused again
        var floor = new FakeFloor();
        floor.AddOver("A", new NearbyElement("counter", "OST_Casework", "Counter", Faces: floor.Prism([(10, 3), (18, 3), (18, 5), (10, 5)], 3, 3.2)));
        foreach (var (id, x) in new[] { ("ped-1", 11.0), ("ped-2", 16.0) })
            floor.AddOver("A", new NearbyElement(id, "OST_Casework", "Pedestal", Faces: floor.Prism([(x, 3.5), (x + 1, 3.5), (x + 1, 4.5), (x, 4.5)], 0, 3)));
        InteriorReadResult read;
        RouteReader.JoinOverride.Value = _ => null;
        try
        {
            read = InteriorReader.Read(floor.Model());
        }
        finally
        {
            RouteReader.JoinOverride.Value = null;
        }
        Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
        var obstructions = Room(read, "A")["obstructions"]!.AsArray();
        Assert.DoesNotContain(obstructions, o => o!["hung"] is not null);
        static double Area(JsonNode? o) => PlanGeometry.Area(o!["outline"]!.AsArray().Select(q => new P2(q![0]!.GetValue<double>(), q[1]!.GetValue<double>())).ToList());
        Assert.Contains(obstructions, o => Math.Abs(Area(o) - 16) < 1e-9);                      // the counter, solid
        Assert.Equal(2, obstructions.Count(o => Math.Abs(Area(o) - 1) < 1e-9));                  // the pedestals
        Assert.Equal(1 + 2 + 1, obstructions.Count);                                              // the desk too
        Assert.Equal([], Stops(read));
    }

    [Fact]
    public void A_thing_on_a_wall_standing_out_4_in_or_less_is_sent_solid_never_a_piece_measured_again()
    {
        // the live eval of GOD-14 (P2): switches, outlets and panels (about 1/4 in deep) were each sent as a hung piece,
        // and a room with many of them stopped (plan_piece_many). A thing on a wall standing out of it 4 in or less (every
        // corner within 4 in of one wall edge) is sent solid: walked round, never a piece measured again taken as floor.
        // Never dropped (#497 round 5, P0): it narrows the measured width (Gordium's cautious reading of BCNYS 1005.7.3
        // and 1003.3.4, 1005.7.2's trim allowance not applied). Fails if they are
        // sent hung again (8 outlets: more sets than the 6 measured) or dropped (the panel gone)
        var floor = new FakeFloor();
        for (var i = 0; i < 8; i++)
            With(new NearbyElement($"outlet-{i}", "OST_ElectricalFixtures", "Outlet", Faces: floor.Prism([(1 + 2 * i, 0), (1.3 + 2 * i, 0), (1.3 + 2 * i, 0.25 / 12), (1 + 2 * i, 0.25 / 12)], 1.5, 1.75)), floor);
        floor.AddOver("A", new NearbyElement("panel", "OST_ElectricalEquipment", "Panel", Faces: floor.Prism([(0, 4), (4.0 / 12, 4), (4.0 / 12, 6), (0, 6)], 3, 6)));
        var read = InteriorReader.Read(floor.Model());
        Assert.Null(FakeFloor.Note(read, "A", "obstructions"));
        var obstructions = Room(read, "A")["obstructions"]!.AsArray();
        Assert.DoesNotContain(obstructions, o => o!["hung"] is not null);
        Assert.Contains(obstructions, o => Math.Abs(PlanGeometry.Area(o!["outline"]!.AsArray().Select(q => new P2(q![0]!.GetValue<double>(), q[1]!.GetValue<double>())).ToList()) - 2 * 4.0 / 12) < 1e-9);
        Assert.Equal(1 + 8 + 1, obstructions.Count);                 // the desk, the outlets and the panel
        Assert.Equal([], Stops(read));
        // the controls: 5 in out of the wall, or 1/4 in deep standing clear of any wall, it is a piece as before
        floor = new FakeFloor();
        With(new NearbyElement("shelf", "OST_GenericModel", "Shelf", Faces: floor.Prism([(0, 4), (5.0 / 12, 4), (5.0 / 12, 6), (0, 6)], 3, 3.1)), floor);
        With(new NearbyElement("sign", "OST_ElectricalFixtures", "Sign", Faces: floor.Prism([(8, 4), (10, 4), (10, 4 + 0.25 / 12), (8, 4 + 0.25 / 12)], 6, 6.5)), floor);
        read = InteriorReader.Read(floor.Model());
        Assert.Equal(1, Hung(Room(read, "A"), "shelf").Count);
        Assert.Equal(1, Hung(Room(read, "A"), "sign").Count);
        // across a room separation line (the corridor and the lobby, sep-1 at y 16), 4 in from it each way: no wall, so
        // a piece of both rooms (#497 round 5, P1: it was dropped from both). Fails if a separation line counts as a wall
        floor = new FakeFloor();
        foreach (var at in new[] { "C", "L" })
        {
            var i = floor.RoomIndex(at);                     // found standing in both by Revit's solid test
            floor.Rooms[i] = floor.Rooms[i] with { Inside = [.. floor.Rooms[i].Inside ?? [], new NearbyElement("sign", "OST_ElectricalFixtures", "Hanging sign")] };
            floor.AddOver(at, new NearbyElement("sign", "OST_ElectricalFixtures", "Hanging sign", Faces: floor.Prism([(20, 15.8), (22, 15.8), (22, 16.2), (20, 16.2)], 6, 6.5)));
        }
        read = InteriorReader.Read(floor.Model());
        Assert.Equal(1, Hung(Room(read, "C"), "sign").Count);
        Assert.Equal(1, Hung(Room(read, "L"), "sign").Count);
    }

    [Fact]
    public void A_panel_on_a_corridor_wall_narrows_its_measured_width()
    {
        // #497 round 5, P0: a panel 4 in out of a corridor's wall, 3 to 6 ft up, was dropped, so the corridor measured its
        // full width and could pass where it fails (Gordium's cautious reading: BCNYS 1005.7.3 brings in 1003.3.4,
        // "Protruding objects shall not reduce the minimum clear width of accessible routes").
        // Sent solid, through the Python bridge the corridor's width is wall to wall less 4 in. Fails if it is dropped
        const string code = """
            import json, sys
            from model_measurement.routes import measure
            with open(sys.argv[1], encoding="utf-8") as f:
                d = json.load(f)
            out = measure(d)
            print(json.dumps([p["measures"]["corridor_width"] for ps in out["parts"].values() for p in ps
                              if "corridor_width" in p.get("measures", {})]))
            """;
        double Width(InteriorReadResult r)
        {
            var path = Path.Combine(Path.GetTempPath(), $"gordium_panel_{Guid.NewGuid():N}.json");
            File.WriteAllText(path, r.Interior.ToJsonString());
            try
            {
                return JsonNode.Parse(Env.RunCode(code, path))!.AsArray().Select(x => x!.GetValue<double>()).Min();
            }
            finally
            {
                File.Delete(path);
            }
        }
        var floor = new FakeFloor();
        floor.AddOver("C", new NearbyElement("panel", "OST_ElectricalEquipment", "Panel", Faces: floor.Prism([(14, 10), (16, 10), (16, 10 + 4.0 / 12), (14, 10 + 4.0 / 12)], 3, 6)));
        var read = InteriorReader.Read(floor.Model());
        Assert.Contains(Room(read, "C")["obstructions"]!.AsArray(), o => o!["hung"] is null && o["outline"]!.AsArray().Any(q => Math.Abs(q![0]!.GetValue<double>() - 14) < 1e-9));
        var plain = Width(InteriorReader.Read(new FakeFloor().Model()));
        Assert.Equal(plain - 4, Width(read), 6);
    }
}
