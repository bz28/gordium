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
    public void A_sleeping_rooms_floor_is_still_left_out_for_what_stands_in_it()
    {
        // GOD-14 leaves the sleeping room's rule (a later PR): a range, or anything else the solid test finds standing in
        // a sleeping room that isn't furniture or casework, still leaves its floor out
        var floor = With(new NearbyElement("range", "OST_MechanicalEquipment", "Range", Faces: new FakeFloor().Prism([(14, 1), (16.5, 1), (16.5, 3.17), (14, 3.17)], 0, 3)));
        floor.SetMark("A", Marks.SleepingRoom, new(true, 1));
        var read = InteriorReader.Read(floor.Model());
        Assert.Null(Room(read, "A")["floor"]);
        Assert.Contains("something stands inside its outline", FakeFloor.Note(read, "A", "floor"));
        Assert.Contains("Range", FakeFloor.Note(read, "A", "floor"));      // in a sleeping room, all of it is named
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
