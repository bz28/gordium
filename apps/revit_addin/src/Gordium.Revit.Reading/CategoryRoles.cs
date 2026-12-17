namespace Gordium.Revit.Reading;

/// <summary>What an element of a Revit category is when Revit's solid test finds it inside a room, or its cut through the
/// room's band (floor to 80 in) meets the room's floor (GOD-14: one rule for what stands on a floor).</summary>
public enum FloorRole
{
    /// <summary>It stands on the floor (casework, furniture, equipment, fixtures, a column, a shelf drawn as a generic
    /// model): walked round, its footprint taken out of the floor, after the same geometric tests whatever its category
    /// (it reaches the floor or stands on something that does; it shuts in no floor a person may stand in; drawn in plan
    /// alone, its plan drawing read; an open-ended category's has no top a person may stand on).</summary>
    Stands,

    /// <summary>People walk or stand on it (a slab, a ramp, a stair not a Revit stair's, ground, paving): floor of its
    /// own, so a room it stands in above the floor isn't read (its floor's most remote point would go unmeasured).</summary>
    WalkedOn,

    /// <summary>The building or its services (a beam, a duct, a ceiling, a window): standing inside a room it leaves the
    /// floor not read; within the band over the floor it leaves the room's obstructions not read.</summary>
    Building,

    /// <summary>Not a thing that stands anywhere (a room, its separation lines, a space, a model line).</summary>
    NotAThing,

    /// <summary>A category Gordium doesn't read (a mass, parts, a link, a category newer than this table): refused, never
    /// walked round or over.</summary>
    Unknown,
}

/// <summary>What an element is over a room, for the room's ceilings (and a stair's or guard's surroundings): read as
/// its ceiling (the building or its services), not a ceiling (what stands on floors, the room itself), or not read
/// (anything over a room in such a category leaves its ceilings out).</summary>
public enum OverRole
{
    /// <summary>Read as the room's ceiling (its downward faces, the lowest counting).</summary>
    Ceiling,

    /// <summary>Never a ceiling: what stands on floors, and the room and its separation lines.</summary>
    NotCeiling,

    /// <summary>Not read: anything over a room in this category leaves its ceilings out.</summary>
    Unread,
}

/// <summary>One category's row: its role on a room's floor, its role over a room, and, for what stands on the floor, the
/// description's obstruction kind (casework, furniture, equipment, fixture), whether it is fixed in place (Revit can't
/// tell a movable piece from a fixed one, so the category says it once), and whether the category is open-ended
/// (<paramref name="Open"/>: anything can be drawn in it, a platform or a loft too, so what of it a person may stand on
/// is checked; a closed category's tops are a furnishing's, a counter's, an appliance's, a table's).</summary>
public sealed record CategoryRole(FloorRole Floor, OverRole Over, string? Kind = null, bool Fixed = true, bool Open = false);

/// <summary>The one table from a Revit category (<c>BuiltInCategory</c>'s name) to its role (GOD-14). The interior reader
/// (what stands inside a room) and the route reader (what stands in a route's way) both read it, so they can't disagree
/// again: before, six lists did, and a kitchen range (Mechanical Equipment) was walked round by one and dropped the
/// room's floor in the other. Category decides, never a family's name (a name is only shown in the words). A category
/// not in the table (one newer than Revit 2027) is <see cref="FloorRole.Unknown"/>: refused, never walked round.</summary>
public static class CategoryRoles
{
    private static CategoryRole Stand(string kind, bool @fixed = true, bool open = false, OverRole over = OverRole.Unread) =>
        new(FloorRole.Stands, over, kind, @fixed, open);

    /// <summary>An open-ended category standing on the floor: a fixed fixture (equipment where its name says so), every
    /// standing test made.</summary>
    private static CategoryRole Open(OverRole over = OverRole.Unread) => Stand("fixture", open: true, over: over);

    private static readonly CategoryRole WalkedOnCeiling = new(FloorRole.WalkedOn, OverRole.Ceiling);
    private static readonly CategoryRole WalkedOn = new(FloorRole.WalkedOn, OverRole.Unread);
    private static readonly CategoryRole BuildingCeiling = new(FloorRole.Building, OverRole.Ceiling);
    private static readonly CategoryRole Building = new(FloorRole.Building, OverRole.Unread);
    private static readonly CategoryRole Unknown = new(FloorRole.Unknown, OverRole.Unread);

    /// <summary>Every category Gordium has decided, by its <c>BuiltInCategory</c> name.</summary>
    public static readonly IReadOnlyDictionary<string, CategoryRole> Table = new Dictionary<string, CategoryRole>(StringComparer.Ordinal)
    {
        // ---- stands on the floor, a closed category: a furnishing's, a counter's or an appliance's tops ----
        ["OST_Casework"] = Stand("casework", over: OverRole.NotCeiling),
        ["OST_Furniture"] = Stand("furniture", @fixed: false, over: OverRole.NotCeiling),
        ["OST_FurnitureSystems"] = Stand("furniture", over: OverRole.NotCeiling),
        ["OST_PlumbingFixtures"] = Stand("fixture", over: OverRole.NotCeiling),
        ["OST_LightingFixtures"] = Stand("fixture", over: OverRole.NotCeiling),
        ["OST_SpecialityEquipment"] = Stand("equipment", over: OverRole.NotCeiling),
        // a range, a furnace, a water heater, a panel: walked round in both readers (GOD-14 (a): the interior reader
        // dropped the floor of a room holding one); over a room, read as its ceiling as before (a unit hung up there)
        ["OST_MechanicalEquipment"] = Stand("equipment", over: OverRole.Ceiling),
        ["OST_ElectricalEquipment"] = Stand("equipment", over: OverRole.Ceiling),

        // ---- stands on the floor, open-ended: anything may be drawn in it, so a top a person may stand on is looked for ----
        ["OST_GenericModel"] = Open(OverRole.Ceiling),
        ["OST_Columns"] = Open(OverRole.Ceiling),
        ["OST_StructuralColumns"] = Open(OverRole.Ceiling),
        ["OST_StairsRailing"] = Open(OverRole.Ceiling),                 // a railing standing alone (a stair's: its stair's)
        ["OST_RailingTopRail"] = Open(OverRole.Ceiling),
        ["OST_RailingHandRail"] = Open(OverRole.Ceiling),
        ["OST_RailingSupport"] = Open(OverRole.Ceiling),
        ["OST_RailingTermination"] = Open(OverRole.Ceiling),
        ["OST_StairsRailingBaluster"] = Open(OverRole.Ceiling),
        ["OST_StairsRailingRail"] = Open(OverRole.Ceiling),
        ["OST_RailingSystem"] = Open(),
        ["OST_Railings"] = Open(),
        ["OST_ElectricalFixtures"] = Open(),
        ["OST_FoodServiceEquipment"] = Stand("equipment", open: true),
        ["OST_MedicalEquipment"] = Stand("equipment", open: true),
        ["OST_Signage"] = Open(),
        // Revit 2023 to 2027's newer categories (GOD-14 (b): each dropped the floor or left the room unread)
        ["OST_PlumbingEquipment"] = Stand("equipment", open: true),
        ["OST_AudioVisualDevices"] = Open(),
        ["OST_FireProtection"] = Open(),
        ["OST_MechanicalControlDevices"] = Open(),
        ["OST_DataDevices"] = Open(),
        ["OST_SecurityDevices"] = Open(),
        ["OST_CommunicationDevices"] = Open(),
        ["OST_FireAlarmDevices"] = Open(),
        ["OST_NurseCallDevices"] = Open(),
        ["OST_TelephoneDevices"] = Open(),
        ["OST_LightingDevices"] = Open(),
        ["OST_Sprinklers"] = Open(),
        ["OST_TemporaryStructure"] = Open(),
        ["OST_Planting"] = Open(),
        ["OST_Entourage"] = Open(),

        // ---- walked on: floor of its own ----
        ["OST_Floors"] = WalkedOnCeiling,
        ["OST_StructuralFoundation"] = WalkedOnCeiling,
        ["OST_Roofs"] = WalkedOnCeiling,
        ["OST_Stairs"] = WalkedOnCeiling,
        ["OST_StairsRuns"] = WalkedOnCeiling,
        ["OST_StairsLandings"] = WalkedOnCeiling,
        ["OST_StairsSupports"] = WalkedOnCeiling,
        ["OST_BuildingPad"] = WalkedOn,
        ["OST_Ramps"] = WalkedOn,
        ["OST_Topography"] = WalkedOn,
        ["OST_Toposolid"] = WalkedOn,
        ["OST_ToposolidLink"] = WalkedOn,
        ["OST_Site"] = WalkedOn,
        ["OST_Parking"] = WalkedOn,
        ["OST_Hardscape"] = WalkedOn,                                   // paving, steps, a raised planter's wall
        ["OST_VerticalCirculation"] = WalkedOn,                         // an escalator, a lift platform
        ["OST_Roads"] = WalkedOn,
        ["OST_BridgeDecks"] = WalkedOn,
        ["OST_ApproachSlabs"] = WalkedOn,
        ["OST_MultistoryStairs"] = WalkedOn,
        ["OST_TopographySurface"] = WalkedOn,
        ["OST_TopographyLink"] = WalkedOn,
        ["OST_SiteSurface"] = WalkedOn,

        // ---- the building and its services ----
        ["OST_Ceilings"] = BuildingCeiling,
        ["OST_RoofSoffit"] = BuildingCeiling,
        ["OST_Fascia"] = BuildingCeiling,
        ["OST_Gutter"] = BuildingCeiling,
        ["OST_EdgeSlab"] = BuildingCeiling,
        ["OST_Walls"] = BuildingCeiling,                                // a wall standing in a room: its own rule (StandingWall)
        ["OST_Cornices"] = BuildingCeiling,
        ["OST_Reveals"] = BuildingCeiling,
        ["OST_StructuralFraming"] = BuildingCeiling,
        ["OST_Windows"] = BuildingCeiling,
        ["OST_Doors"] = BuildingCeiling,
        ["OST_CurtainWallPanels"] = BuildingCeiling,
        ["OST_CurtainWallMullions"] = BuildingCeiling,
        ["OST_DuctCurves"] = BuildingCeiling,
        ["OST_DuctFitting"] = BuildingCeiling,
        ["OST_DuctAccessory"] = BuildingCeiling,
        ["OST_FlexDuctCurves"] = BuildingCeiling,
        ["OST_DuctTerminal"] = BuildingCeiling,
        ["OST_PipeCurves"] = BuildingCeiling,
        ["OST_PipeFitting"] = BuildingCeiling,
        ["OST_PipeAccessory"] = BuildingCeiling,
        ["OST_FlexPipeCurves"] = BuildingCeiling,
        ["OST_CableTray"] = BuildingCeiling,
        ["OST_CableTrayFitting"] = BuildingCeiling,
        ["OST_Conduit"] = BuildingCeiling,
        ["OST_ConduitFitting"] = BuildingCeiling,
        ["OST_StairsStringerCarriage"] = BuildingCeiling,
        ["OST_CurtaSystem"] = Building,
        ["OST_StructuralTruss"] = Building,
        ["OST_Truss"] = Building,
        ["OST_StructuralStiffener"] = Building,
        ["OST_StructuralTendons"] = Building,
        ["OST_StructConnections"] = Building,
        ["OST_StructConnectionAnchors"] = Building,
        ["OST_StructConnectionBolts"] = Building,
        ["OST_StructConnectionHoles"] = Building,
        ["OST_StructConnectionPlates"] = Building,
        ["OST_StructConnectionProfiles"] = Building,
        ["OST_StructConnectionShearStuds"] = Building,
        ["OST_StructConnectionWelds"] = Building,
        ["OST_Rebar"] = Building,
        ["OST_AreaRein"] = Building,
        ["OST_PathRein"] = Building,
        ["OST_FabricAreas"] = Building,
        ["OST_FabricReinforcement"] = Building,
        ["OST_Coupler"] = Building,
        ["OST_DuctInsulations"] = Building,
        ["OST_DuctLinings"] = Building,
        ["OST_PipeInsulations"] = Building,
        ["OST_FabricationContainment"] = Building,
        ["OST_FabricationDuctwork"] = Building,
        ["OST_FabricationDuctworkStiffeners"] = Building,
        ["OST_FabricationHangers"] = Building,
        ["OST_FabricationPipework"] = Building,
        ["OST_MEPAncillaryFraming"] = Building,
        ["OST_VibrationDampers"] = Building,
        ["OST_VibrationIsolators"] = Building,
        ["OST_VibrationManagement"] = Building,
        ["OST_ExpansionJoints"] = Building,
        ["OST_AbutmentFoundations"] = Building,
        ["OST_AbutmentPiles"] = Building,
        ["OST_AbutmentWalls"] = Building,
        ["OST_BridgeAbutments"] = Building,
        ["OST_BridgeBearings"] = Building,
        ["OST_BridgeCables"] = Building,
        ["OST_BridgeFoundations"] = Building,
        ["OST_BridgeFraming"] = Building,
        ["OST_BridgeFramingCrossBracing"] = Building,
        ["OST_BridgeFramingDiaphragms"] = Building,
        ["OST_BridgeGirders"] = Building,
        ["OST_BridgePiers"] = Building,
        ["OST_BridgeTowers"] = Building,
        ["OST_PierCaps"] = Building,
        ["OST_PierColumns"] = Building,
        ["OST_PierPiles"] = Building,
        ["OST_PierWalls"] = Building,
        ["OST_StackedWalls"] = Building,
        ["OST_Joist"] = Building,
        ["OST_Purlin"] = Building,
        ["OST_Girder"] = Building,
        ["OST_VerticalBracing"] = Building,
        ["OST_HorizontalBracing"] = Building,
        ["OST_KickerBracing"] = Building,
        ["OST_BridgeArches"] = Building,
        ["OST_BridgeFramingTrusses"] = Building,
        ["OST_PlaceHolderDucts"] = Building,
        ["OST_PlaceHolderPipes"] = Building,

        // ---- not a thing that stands anywhere ----
        ["OST_Rooms"] = new(FloorRole.NotAThing, OverRole.NotCeiling),
        ["OST_RoomSeparationLines"] = new(FloorRole.NotAThing, OverRole.NotCeiling),
        ["OST_MEPSpaces"] = new(FloorRole.NotAThing, OverRole.Unread),
        ["OST_Areas"] = new(FloorRole.NotAThing, OverRole.Unread),
        ["OST_Lines"] = new(FloorRole.NotAThing, OverRole.Unread),

        // ---- read by no rule yet: refused ----
        ["OST_Mass"] = Unknown,
        ["OST_Parts"] = Unknown,
        ["OST_ShaftOpening"] = Unknown,
        ["OST_RvtLinks"] = Unknown,
        ["OST_HostFin"] = Unknown,
        ["OST_MechanicalEquipmentSet"] = Unknown,
        ["OST_Alignments"] = Unknown,
        ["OST_SiteProperty"] = Unknown,
        ["OST_SitePropertyLineSegment"] = Unknown,
        ["OST_Assemblies"] = Unknown,
        ["OST_Coordination_Model"] = Unknown,
        ["OST_ZoningEnvelope"] = Unknown,
        ["OST_DecalElement"] = Unknown,
        ["OST_Sewer"] = Unknown,
    };

    /// <summary>A category's row; one not in the table is <see cref="FloorRole.Unknown"/> (refused) and leaves ceilings
    /// out.</summary>
    public static CategoryRole Of(string category) => Table.TryGetValue(category, out var role) ? role : Unknown;

    /// <summary>The categories whose role is this one.</summary>
    public static IReadOnlySet<string> With(FloorRole role) =>
        Table.Where(x => x.Value.Floor == role).Select(x => x.Key).ToHashSet(StringComparer.Ordinal);

    /// <summary>The categories whose role over a room is this one.</summary>
    public static IReadOnlySet<string> Over(OverRole role) =>
        Table.Where(x => x.Value.Over == role).Select(x => x.Key).ToHashSet(StringComparer.Ordinal);
}
